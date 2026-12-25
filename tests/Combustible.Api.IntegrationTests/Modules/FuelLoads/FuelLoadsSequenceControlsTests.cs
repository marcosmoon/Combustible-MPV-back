using System.Net;
using System.Net.Http.Json;

using Combustible.Api.Common.Time;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads;
using Combustible.Api.Modules.FuelLoads.CaptureLoad;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.IntegrationTests.Modules.FuelLoads;

/// <summary>Odometer, real yield, splitting and schedule controls, which depend on the other loads of the vehicle.</summary>
public partial class FuelLoadsTests
{
    private static DateOnly Base => Today.AddDays(-20);

    [Fact]
    public async Task Odometer_FirstLoadOfTheVehicle_IsNotEvaluatedForOdometerAndYield()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");

        var first = await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 40m);

        var odometer = ControlOf(first, LoadControl.OdometerConsistency);
        Assert.Equal(LoadCheckResult.NotEvaluated, odometer.Result);
        Assert.Equal("Es la primera carga del vehículo con odómetro.", odometer.Reason);
        var yield = ControlOf(first, LoadControl.ActualYield);
        Assert.Equal(LoadCheckResult.NotEvaluated, yield.Result);
        Assert.Equal("No se puede calcular sin odómetro coherente.", yield.Reason);
        Assert.Equal(LoadCheckResult.Passed, ControlOf(first, LoadControl.Splitting).Result);
        Assert.Equal(LoadCheckResult.Passed, ControlOf(first, LoadControl.Schedule).Result);
    }

    [Fact]
    public async Task Odometer_GoingUp_PassesAndGoingDownIsACriticalAlertWithItsValues()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 40m);

        var up = await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(2), "10:00", 10_460, 40m);
        var down = await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(4), "10:00", 10_400, 40m);

        var passed = ControlOf(up, LoadControl.OdometerConsistency);
        Assert.Equal(LoadCheckResult.Passed, passed.Result);
        Assert.Equal(
            [
                new LoadCheckValue("Odómetro", 10_460m, "km", LoadCheckValueOrigin.Capture),
                new LoadCheckValue("Odómetro anterior", 10_000m, "km", LoadCheckValueOrigin.PreviousLoad),
                new LoadCheckValue("Recorrido", 460m, "km", LoadCheckValueOrigin.Calculated),
            ],
            passed.Values);
        var alert = ControlOf(down, LoadControl.OdometerConsistency);
        Assert.Equal(LoadCheckResult.Alert, alert.Result);
        Assert.Equal(LoadCheckSeverity.Critical, alert.Severity);
        Assert.Equal(-60m, alert.Values.Single(v => v.Name == "Recorrido").Value);
        Assert.Equal(LoadCheckResult.Alert, down.Evaluation);
        Assert.Equal(LoadCheckResult.NotEvaluated, ControlOf(down, LoadControl.ActualYield).Result);
    }

    [Fact]
    public async Task Yield_BelowTheMinimumAlertsAndTheExpectedYieldPasses()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 40m);

        var poor = await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(2), "10:00", 10_400, 50m);
        var good = await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(4), "10:00", 10_860, 40m);

        var alert = ControlOf(poor, LoadControl.ActualYield);
        Assert.Equal(LoadCheckResult.Alert, alert.Result);
        Assert.Equal(LoadCheckSeverity.Medium, alert.Severity);
        Assert.Equal(
            [
                new LoadCheckValue("km/L reales", 8m, "km/L", LoadCheckValueOrigin.Calculated),
                new LoadCheckValue("km/L esperados", 11.5m, "km/L", LoadCheckValueOrigin.Adjusted),
                new LoadCheckValue("Tolerancia de rendimiento", 20m, "%", LoadCheckValueOrigin.ClientSettings),
                new LoadCheckValue("Mínimo aceptado", 9.2m, "km/L", LoadCheckValueOrigin.Calculated),
            ],
            alert.Values);
        Assert.Equal(LoadCheckResult.Passed, ControlOf(good, LoadControl.ActualYield).Result);
    }

    [Fact]
    public async Task Yield_WithoutDriverOnTheVehicle_StillUsesTheVehicleSpecs()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 40m);

        var second = await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(1), "10:00", 10_460, 40m);

        Assert.Null(second.DriverId);
        Assert.Equal(LoadCheckResult.Passed, ControlOf(second, LoadControl.ActualYield).Result);
    }

    [Fact]
    public async Task Odometer_InsertingALoadInBetween_ReevaluatesTheNextOneAndKeepsOtherVehicles()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        var other = await CreateSequenceVehicleAsync("SEQ-002");
        var first = await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 40m);
        var last = await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(6), "10:00", 10_500, 40m);
        var otherLoad = await CaptureByVehicleAsync(other.Id, Base.AddDays(6), "10:00", 500, 40m);
        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(last.Id, LoadControl.OdometerConsistency)).Result);
        var otherBefore = await StoredCheckAsync(otherLoad.Id, LoadControl.OdometerConsistency);

        var inBetween = await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(3), "10:00", 10_700, 40m);

        Assert.Equal(LoadCheckResult.Passed, ControlOf(inBetween, LoadControl.OdometerConsistency).Result);
        var reevaluated = await StoredCheckAsync(last.Id, LoadControl.OdometerConsistency);
        Assert.Equal(LoadCheckResult.Alert, reevaluated.Result);
        Assert.Equal(LoadCheckSeverity.Critical, reevaluated.Severity);
        Assert.Equal(10_700m, reevaluated.Values!.Single(v => v.Name == "Odómetro anterior").Value);
        Assert.Equal(LoadCheckResult.NotEvaluated, (await StoredCheckAsync(first.Id, LoadControl.OdometerConsistency)).Result);
        var otherAfter = await StoredCheckAsync(otherLoad.Id, LoadControl.OdometerConsistency);
        Assert.Equal((otherBefore.Result, otherBefore.Reason), (otherAfter.Result, otherAfter.Reason));
        Assert.Equal(14, (await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().Where(c => c.FuelLoadId == last.Id).CountAsync())));
    }

    [Fact]
    public async Task Odometer_InsertingALoadBeforeEveryOther_TurnsTheFormerFirstLoadIntoAnEvaluatedOne()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        var formerFirst = await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(4), "10:00", 10_500, 40m);
        Assert.Equal(LoadCheckResult.NotEvaluated, (await StoredCheckAsync(formerFirst.Id, LoadControl.ActualYield)).Result);

        await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 40m);

        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(formerFirst.Id, LoadControl.OdometerConsistency)).Result);
        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(formerFirst.Id, LoadControl.ActualYield)).Result);
    }

    [Fact]
    public async Task Odometer_SameDayLoadsAreOrderedByTime()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        await CaptureByVehicleAsync(vehicle.Id, Base, "08:00", 10_000, 40m);

        var later = await CaptureByVehicleAsync(vehicle.Id, Base, "18:00", 10_300, 40m);
        var earlier = await CaptureByVehicleAsync(vehicle.Id, Base, "13:00", 10_150, 40m);

        Assert.Equal(LoadCheckResult.Passed, ControlOf(earlier, LoadControl.OdometerConsistency).Result);
        Assert.Equal(150m, ControlOf(earlier, LoadControl.OdometerConsistency).Values.Single(v => v.Name == "Recorrido").Value);
        var reevaluated = await StoredCheckAsync(later.Id, LoadControl.OdometerConsistency);
        Assert.Equal(150m, reevaluated.Values!.Single(v => v.Name == "Recorrido").Value);
    }

    [Fact]
    public async Task Odometer_ALegacyLoadWithoutOdometer_IsNotEvaluatedAndIsSkippedAsPreviousLoad()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 40m);
        var legacyId = await InsertLegacyLoadAsync(vehicle.Id, Base.AddDays(2), "10:00");

        var next = await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(4), "10:00", 10_460, 40m);

        Assert.Equal(LoadCheckResult.Passed, ControlOf(next, LoadControl.OdometerConsistency).Result);
        Assert.Equal(10_000m, ControlOf(next, LoadControl.OdometerConsistency).Values.Single(v => v.Name == "Odómetro anterior").Value);

        await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(1), "10:00", 10_100, 40m);

        var legacy = await StoredCheckAsync(legacyId, LoadControl.OdometerConsistency);
        Assert.Equal(LoadCheckResult.NotEvaluated, legacy.Result);
        Assert.Equal("La carga no tiene odómetro.", legacy.Reason);
    }

    [Fact]
    public async Task Splitting_TwoLoads52MinutesApart_AlertBothLoads()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        var first = await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 40m);
        Assert.Equal(LoadCheckResult.Passed, ControlOf(first, LoadControl.Splitting).Result);

        var second = await CaptureByVehicleAsync(vehicle.Id, Base, "10:52", 10_050, 40m);

        var alert = ControlOf(second, LoadControl.Splitting);
        Assert.Equal(LoadCheckResult.Alert, alert.Result);
        Assert.Equal(LoadCheckSeverity.Medium, alert.Severity);
        Assert.Equal(
            [
                new LoadCheckValue("Ventana de fraccionamiento", 2m, "h", LoadCheckValueOrigin.ClientSettings),
                new LoadCheckValue("Diferencia con otra carga", 52m, "min", LoadCheckValueOrigin.OtherLoad),
            ],
            alert.Values);
        var reevaluated = await StoredCheckAsync(first.Id, LoadControl.Splitting);
        Assert.Equal(LoadCheckResult.Alert, reevaluated.Result);
        Assert.Equal(52m, reevaluated.Values!.Single(v => v.Name == "Diferencia con otra carga").Value);
    }

    [Fact]
    public async Task Splitting_ThreeHoursApart_PassesBothLoads()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        var first = await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 40m);

        var second = await CaptureByVehicleAsync(vehicle.Id, Base, "13:00", 10_050, 40m);

        Assert.Equal(LoadCheckResult.Passed, ControlOf(second, LoadControl.Splitting).Result);
        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(first.Id, LoadControl.Splitting)).Result);
    }

    [Fact]
    public async Task Splitting_AcrossMidnightAndWithAnotherVehicle()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        var other = await CreateSequenceVehicleAsync("SEQ-002");
        var first = await CaptureByVehicleAsync(vehicle.Id, Base, "23:30", 10_000, 40m);
        var otherVehicle = await CaptureByVehicleAsync(other.Id, Base, "23:40", 500, 40m);

        var second = await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(1), "00:30", 10_050, 40m);

        Assert.Equal(LoadCheckResult.Passed, ControlOf(otherVehicle, LoadControl.Splitting).Result);
        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(otherVehicle.Id, LoadControl.Splitting)).Result);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(second, LoadControl.Splitting).Result);
        Assert.Equal(LoadCheckResult.Alert, (await StoredCheckAsync(first.Id, LoadControl.Splitting)).Result);
    }

    [Fact]
    public async Task Splitting_UsesTheWindowOfTheClient()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 40m);
        await UpdateSequenceSettingsAsync(companyA.Id, windowHours: 4m);

        var second = await CaptureByVehicleAsync(vehicle.Id, Base, "13:00", 10_050, 40m);

        Assert.Equal(LoadCheckResult.Alert, ControlOf(second, LoadControl.Splitting).Result);
        Assert.Equal(4m, ControlOf(second, LoadControl.Splitting).Values.Single(v => v.Name == "Ventana de fraccionamiento").Value);
    }

    [Fact]
    public async Task Schedule_InsideTheRestrictedHours_IsALowAlertAndOutsideItPasses()
    {
        await UpdateSequenceSettingsAsync(companyA.Id, start: 22, end: 6);
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");

        var night = await CaptureByVehicleAsync(vehicle.Id, Base, "23:40", 10_000, 40m);
        var noon = await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(1), "12:00", 10_100, 40m);
        var start = await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(2), "22:00", 10_200, 40m);
        var end = await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(3), "06:00", 10_300, 40m);

        var alert = ControlOf(night, LoadControl.Schedule);
        Assert.Equal(LoadCheckResult.Alert, alert.Result);
        Assert.Equal(LoadCheckSeverity.Low, alert.Severity);
        Assert.Equal(
            [
                new LoadCheckValue("Hora de la carga", 23m, "h", LoadCheckValueOrigin.Capture),
                new LoadCheckValue("Inicio del horario restringido", 22m, "h", LoadCheckValueOrigin.ClientSettings),
                new LoadCheckValue("Fin del horario restringido", 6m, "h", LoadCheckValueOrigin.ClientSettings),
            ],
            alert.Values);
        Assert.Equal(LoadCheckResult.Alert, night.Evaluation);
        Assert.Equal(LoadCheckResult.Passed, ControlOf(noon, LoadControl.Schedule).Result);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(start, LoadControl.Schedule).Result);
        Assert.Equal(LoadCheckResult.Passed, ControlOf(end, LoadControl.Schedule).Result);
    }

    [Fact]
    public async Task Schedule_WithStartEqualToEnd_HasNoRestriction()
    {
        await UpdateSequenceSettingsAsync(companyA.Id, start: 8, end: 8);
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");

        var load = await CaptureByVehicleAsync(vehicle.Id, Base, "03:00", 10_000, 40m);

        Assert.Equal(LoadCheckResult.Passed, ControlOf(load, LoadControl.Schedule).Result);
    }

    [Fact]
    public async Task Sequence_WithoutVehicle_LeavesTheFourControlsNotEvaluated()
    {
        var created = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-1), 500m, 25m);

        foreach (var control in new[] { LoadControl.OdometerConsistency, LoadControl.ActualYield, LoadControl.Splitting, LoadControl.Schedule })
        {
            var check = ControlOf(created, control);
            Assert.Equal(LoadCheckResult.NotEvaluated, check.Result);
            Assert.Equal("La carga no tiene vehículo.", check.Reason);
        }
    }

    [Fact]
    public async Task Sequence_ReevaluatingAnEarlierLoad_UsesTheValuesItWasCapturedWith()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        await CaptureByVehicleAsync(vehicle.Id, Base.AddDays(-1), "10:00", 9_900, 20m);
        var first = await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 20m);
        var before = await StoredCheckAsync(first.Id, LoadControl.ActualYield);

        // Wider splitting window and a different yield; the next load of the same day re-evaluates the first one.
        await UpdateSequenceSettingsAsync(companyA.Id, windowHours: 10m);
        await UpdateVehicleAsync(vehicle.Id, 200m, 5m, null);
        var second = await CaptureByVehicleAsync(vehicle.Id, Base, "13:00", 10_100, 20m);

        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(first.Id, LoadControl.Splitting)).Result);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(second, LoadControl.Splitting).Result);
        var after = await StoredCheckAsync(first.Id, LoadControl.ActualYield);
        Assert.Equal(before.Result, after.Result);
        Assert.Equal(before.Values, after.Values);
    }

    [Fact]
    public async Task CorrectVehicle_KeepsTheParametersTheLoadWasCapturedWith()
    {
        var wrong = await CreateSequenceVehicleAsync("SEQ-001");
        var right = await CreateSequenceVehicleAsync("SEQ-002");
        var load = await CaptureByVehicleAsync(wrong.Id, Base, "10:00", 10_000, 20m);
        await UpdateSequenceSettingsAsync(companyA.Id, start: 9, end: 11);

        var response = await SendAsync(HttpMethod.Put, $"/api/fuel-loads/{load.Id}/vehicle", companyA.Id, new { vehicleId = right.Id });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(load.Id, LoadControl.Schedule)).Result);
    }

    [Fact]
    public async Task Sequence_ChangingTheSettingsLater_DoesNotAlterSavedChecks()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        var load = await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 40m);
        await UpdateSequenceSettingsAsync(companyA.Id, windowHours: 10m, start: 9, end: 11);

        var stored = await StoredCheckAsync(load.Id, LoadControl.Splitting);

        Assert.Equal(LoadCheckResult.Passed, stored.Result);
        Assert.Equal(2m, stored.Values!.Single().Value);
        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(load.Id, LoadControl.Schedule)).Result);
    }

    [Fact]
    public async Task Sequence_IsIsolatedByCompany()
    {
        var vehicleA = await CreateSequenceVehicleAsync("SEQ-001");
        var vehicleB = (await ReadAsync<VehicleResponse>(await SendAsync(
            HttpMethod.Post, "/api/vehicles", companyB.Id, new { plate = "SEQ-001", vehicleModelId = model.Id })));
        var loadA = await CaptureByVehicleAsync(vehicleA.Id, Base, "10:00", 10_000, 40m);
        var storedBefore = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().CountAsync());

        var loadB = (await ReadAsync<FuelLoadResponse>(await PostLoadAsync(
            "/api/fuel-loads",
            companyB.Id,
            SequenceBody(vehicleB.Id, Base, "10:10", 9_000, 40m))));

        Assert.Equal(LoadCheckResult.Passed, ControlOf(loadB, LoadControl.Splitting).Result);
        Assert.Equal(LoadCheckResult.NotEvaluated, ControlOf(loadB, LoadControl.OdometerConsistency).Result);
        Assert.Equal(storedBefore, await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().CountAsync()));
        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(loadA.Id, LoadControl.Splitting)).Result);
        Assert.Equal(14, await QueryForCompanyAsync(companyB.Id, db => db.Set<LoadCheck>().CountAsync()));
    }

    [Fact]
    public async Task Sequence_Preview_ReturnsTheAlertsAndLeavesNoRowsNorChangesInOtherLoads()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        var existing = await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 40m);
        var checksBefore = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().ToListAsync());

        var preview = await ReadAsync<FuelLoadResponse>(await PostLoadAsync(
            "/api/fuel-loads/preview",
            companyA.Id,
            SequenceBody(vehicle.Id, Base, "10:30", 9_000, 40m)));

        Assert.Equal(LoadCheckResult.Alert, ControlOf(preview, LoadControl.Splitting).Result);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(preview, LoadControl.OdometerConsistency).Result);
        var checksAfter = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().ToListAsync());
        Assert.Equal(
            checksBefore.OrderBy(c => c.Id).Select(c => (c.Id, c.Result, c.Reason)),
            checksAfter.OrderBy(c => c.Id).Select(c => (c.Id, c.Result, c.Reason)));
        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(existing.Id, LoadControl.Splitting)).Result);
        Assert.Equal(1, await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().CountAsync()));
    }

    [Fact]
    public async Task Capture_SimultaneousLoadsOfTheSameVehicle_SeeEachOther()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");

        var captured = await Task.WhenAll(Enumerable.Range(0, 2)
            .Select(i => CaptureByVehicleAsync(vehicle.Id, Base, $"10:0{i}", 10_000 + (i * 10), 5m)));

        foreach (var load in captured)
        {
            Assert.Equal(LoadCheckResult.Alert, (await StoredCheckAsync(load.Id, LoadControl.Splitting)).Result);
        }
    }

    [Fact]
    public async Task CorrectVehicle_ReevaluatesBothVehiclesAndMarksTheLoad()
    {
        var wrong = await CreateSequenceVehicleAsync("SEQ-001");
        var right = await CreateSequenceVehicleAsync("SEQ-002");
        await CaptureByVehicleAsync(right.Id, Base, "09:00", 20_000, 40m);
        var load = await CaptureByVehicleAsync(wrong.Id, Base, "10:00", 10_000, 40m);
        var later = await CaptureByVehicleAsync(wrong.Id, Base, "10:30", 10_010, 5m);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(later, LoadControl.Splitting).Result);

        var response = await SendAsync(HttpMethod.Put, $"/api/fuel-loads/{load.Id}/vehicle", companyA.Id, new { vehicleId = right.Id });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var corrected = await ReadAsync<FuelLoadResponse>(response);
        Assert.Equal(right.Id, corrected.VehicleId);
        Assert.True(corrected.VehicleCorrected);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(corrected, LoadControl.OdometerConsistency).Result);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(corrected, LoadControl.Splitting).Result);
        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(later.Id, LoadControl.Splitting)).Result);
    }

    [Fact]
    public async Task CorrectVehicle_RejectsTheSameVehicleAndUnknownOrForeignIds()
    {
        var vehicle = await CreateSequenceVehicleAsync("SEQ-001");
        var load = await CaptureByVehicleAsync(vehicle.Id, Base, "10:00", 10_000, 40m);
        var url = $"/api/fuel-loads/{load.Id}/vehicle";

        var same = await SendAsync(HttpMethod.Put, url, companyA.Id, new { vehicleId = vehicle.Id });
        var unknown = await SendAsync(HttpMethod.Put, url, companyA.Id, new { vehicleId = Guid.NewGuid() });
        var foreign = await SendAsync(HttpMethod.Put, url, companyB.Id, new { vehicleId = vehicle.Id });

        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    private static LoadCheckResponse ControlOf(FuelLoadResponse load, LoadControl control) =>
        load.Checks.Single(c => c.Control == control);

    private async Task<LoadCheck> StoredCheckAsync(Guid loadId, LoadControl control) =>
        await QueryForCompanyAsync(
            companyA.Id,
            db => db.Set<LoadCheck>().AsNoTracking().SingleAsync(c => c.FuelLoadId == loadId && c.Control == control));

    private async Task<VehicleResponse> CreateSequenceVehicleAsync(string plate)
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, plate);
        await UpdateVehicleAsync(vehicle.Id, 200m, 11.5m, null);
        return vehicle;
    }

    private Dictionary<string, object?> SequenceBody(Guid vehicleId, DateOnly day, string time, int odometer, decimal liters) => new()
    {
        ["vehicleId"] = vehicleId,
        ["fuelStationId"] = station.Id,
        ["loadDate"] = day,
        ["loadTime"] = time,
        ["liters"] = liters,
        ["pricePerLiter"] = 25m,
        ["odometer"] = odometer,
    };

    private async Task<FuelLoadResponse> CaptureByVehicleAsync(Guid vehicleId, DateOnly day, string time, int odometer, decimal liters)
    {
        var response = await PostLoadAsync("/api/fuel-loads", companyA.Id, SequenceBody(vehicleId, day, time, odometer, liters));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<FuelLoadResponse>(response);
    }

    private async Task UpdateSequenceSettingsAsync(Guid clientId, decimal windowHours = 2m, int start = 0, int end = 0) =>
        (await superadmin.PutAsJsonAsync(
            $"/api/clients/{clientId}/settings",
            new
            {
                performanceTolerancePercent = 20m,
                priceTolerancePercent = 5m,
                defaultKmPerDay = 120m,
                splittingWindowHours = windowHours,
                restrictedHoursStart = start,
                restrictedHoursEnd = end,
                capMarginPercent = 15m,
                defaultDistanceKm = 9999.99m,
                ticketDeadlineDays = 5,
                ticketAmountTolerancePercent = 1m,
                identityMode = "Blocking",
                amountCapMode = "Blocking",
                gpsMode = "Informative",
                odometerPhotoMode = "Informative",
            })).EnsureSuccessStatusCode();

    /// <summary>A load saved before the odometer was required: no odometer and no checks of its own.</summary>
    private async Task<Guid> InsertLegacyLoadAsync(Guid vehicleId, DateOnly day, string time)
    {
        var id = Guid.NewGuid();
        await QueryForCompanyAsync(companyA.Id, async db =>
        {
            db.Add(new FuelLoad
            {
                Id = id,
                CompanyId = companyA.Id,
                VehicleId = vehicleId,
                FuelStationId = station.Id,
                LoadDate = day,
                LoadTime = TimeOnly.Parse(time),
                Amount = 1000m,
                PricePerLiter = 25m,
                Liters = 40m,
                CreatedAt = MexicoTime.EndOfDay(day),
                CreatedBy = "legacy",
            });
            await db.SaveChangesAsync();
            return 0;
        });
        return id;
    }
}