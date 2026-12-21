using System.Net;
using System.Net.Http.Json;

using Combustible.Api.Modules.FuelLoads;
using Combustible.Api.Modules.FuelLoads.ImportLoads;
using Combustible.Api.Modules.StationsAndPrices.Stations;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.IntegrationTests.Modules.FuelLoads;

/// <summary><c>POST /api/fuel-loads/batch</c>: the capture row by row, without duplicating what is already saved.</summary>
[Collection(IntegrationCollection.Name)]
public class FuelLoadImportTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Url = "/api/fuel-loads/batch";

    private readonly ReportScenario scenario = new(factory);

    private static DateOnly Base => ReportScenario.Today.AddDays(-30);

    public Task InitializeAsync() => scenario.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private object Row(
        string? plate = null,
        string? card = null,
        string? station = "ESTACION PRUEBA",
        DateOnly? date = null,
        string? time = "10:00",
        decimal? liters = 20m,
        decimal? amount = null,
        decimal? price = 25m,
        int? odometer = 10_000) =>
        new { card, plate, station, loadDate = date ?? Base, loadTime = time, liters, amount, pricePerLiter = price, odometer };

    private async Task<ImportFuelLoadsResponse> ImportAsync(HttpClient client, Guid? companyId, params object[] rows) =>
        await ReportScenario.ReadAsync<ImportFuelLoadsResponse>(await scenario.Send(client, HttpMethod.Post, Url, companyId, new { rows }));

    private Task<ImportFuelLoadsResponse> ImportAsync(params object[] rows) => ImportAsync(scenario.Superadmin, scenario.CompanyA.Id, rows);

    private Task<List<FuelLoad>> LoadsOfAsync(Guid companyId) =>
        scenario.QueryForCompanyAsync(companyId, db => db.Set<FuelLoad>().AsNoTracking().OrderBy(l => l.LoadDate).ThenBy(l => l.LoadTime).ToListAsync());

    private Task<List<LoadCheck>> ChecksOfAsync(Guid companyId, Guid loadId) =>
        scenario.QueryForCompanyAsync(companyId, db => db.Set<LoadCheck>().AsNoTracking().Where(c => c.FuelLoadId == loadId).ToListAsync());

    [Fact]
    public async Task Import_ByPlateAndByCard_SavesEveryLoad()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");

        var response = await ImportAsync(
            Row(plate: "abc-123", date: Base, odometer: 10_000),
            Row(card: "QR0001", date: Base.AddDays(1), amount: 500m, liters: null, odometer: 20_000));

        Assert.Equal((2, 0, 0), (response.Imported, response.Duplicates, response.Errors.Count));
        var loads = await LoadsOfAsync(scenario.CompanyA.Id);
        Assert.Equal(2, loads.Count);
        Assert.Equal((vehicle.Id, null), (loads[0].VehicleId, loads[0].CardNumber));
        Assert.Equal(("QR0001", 500m, 20m), (loads[1].CardNumber, loads[1].Amount, loads[1].Liters));
        Assert.All(loads, l => Assert.Equal(scenario.CompanyA.Id, l.CompanyId));
    }

    [Fact]
    public async Task Import_TheSameFileAgain_DuplicatesNothingAndCountsTheDuplicates()
    {
        await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        object[] file =
        [
            Row(plate: "ABC-123", date: Base, time: "10:00", odometer: 10_000),
            Row(card: "QR0001", date: Base, time: "10:00", amount: 500m, liters: null, odometer: 20_000),
        ];
        await ImportAsync(file);

        var second = await ImportAsync(file);

        Assert.Equal((0, 2, 0), (second.Imported, second.Duplicates, second.Errors.Count));
        Assert.Equal(2, (await LoadsOfAsync(scenario.CompanyA.Id)).Count);
    }

    [Fact]
    public async Task Import_ARepeatedRowInsideTheFile_LeavesOneLoad()
    {
        await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");

        var response = await ImportAsync(
            Row(plate: "ABC-123", time: "10:00:10"),
            Row(plate: "ABC-123", time: "10:00:50"));

        Assert.Equal((1, 1), (response.Imported, response.Duplicates));
        Assert.Single(await LoadsOfAsync(scenario.CompanyA.Id));
    }

    [Fact]
    public async Task Import_ADuplicateIsDetectedWithTheAmountDerivedFromLitersOrGivenDirectly()
    {
        await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await ImportAsync(Row(plate: "ABC-123", liters: 33.33m, price: 25.5m));

        var sameByAmount = await ImportAsync(Row(plate: "ABC-123", liters: null, amount: 849.92m, price: 25.5m));
        var anotherAmount = await ImportAsync(Row(plate: "ABC-123", liters: null, amount: 850m, price: 25.5m, odometer: 10_100));
        var anotherMinute = await ImportAsync(Row(plate: "ABC-123", time: "10:01", liters: 33.33m, price: 25.5m, odometer: 10_200));

        Assert.Equal((0, 1), (sameByAmount.Imported, sameByAmount.Duplicates));
        Assert.Equal((1, 0), (anotherAmount.Imported, anotherAmount.Duplicates));
        Assert.Equal((1, 0), (anotherMinute.Imported, anotherMinute.Duplicates));
    }

    [Fact]
    public async Task Import_ALoadCapturedWithTheVehicleThenCorrectedIsStillRecognizedByItsOriginalVehicle()
    {
        var original = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var other = await scenario.CreateVehicleAsync(scenario.CompanyA, "XYZ-789");
        await ImportAsync(Row(plate: "ABC-123"));
        var load = Assert.Single(await LoadsOfAsync(scenario.CompanyA.Id));
        (await scenario.Send(scenario.Superadmin, HttpMethod.Put, $"/api/fuel-loads/{load.Id}/vehicle", scenario.CompanyA.Id, new { vehicleId = other.Id })).EnsureSuccessStatusCode();

        var again = await ImportAsync(Row(plate: "ABC-123"));

        Assert.Equal((0, 1), (again.Imported, again.Duplicates));
        Assert.Equal(original.Id, (await LoadsOfAsync(scenario.CompanyA.Id)).Single().OriginalVehicleId);
    }

    [Fact]
    public async Task Import_RowsWithErrors_ReportTheirRowAndDoNotBlockTheValidOnes()
    {
        await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");

        var response = await ImportAsync(
            Row(plate: "ABC-123", odometer: 10_000),
            Row(plate: "NOPE-000"),
            Row(plate: "ABC-123", station: "NO EXISTE"),
            Row(plate: "ABC-123", date: ReportScenario.Today.AddDays(1)),
            Row(plate: "ABC-123", liters: null, amount: null),
            Row(plate: "ABC-123", card: "QR0001"),
            Row(),
            Row(plate: "ABC-123", date: Base.AddDays(2), odometer: 10_200));

        Assert.Equal(2, response.Imported);
        Assert.Equal([2, 3, 4, 5, 6, 7], response.Errors.Select(e => e.Row));
        Assert.Contains("NOPE-000", response.Errors[0].Message);
        Assert.Contains("NO EXISTE", response.Errors[1].Message);
        Assert.Contains("futura", response.Errors[2].Message);
        Assert.Contains("litros o el importe", response.Errors[3].Message);
        Assert.Contains("no ambas", response.Errors[4].Message);
        Assert.Contains("Falta la placa o la tarjeta", response.Errors[5].Message);
        Assert.Equal(2, (await LoadsOfAsync(scenario.CompanyA.Id)).Count);
    }

    [Fact]
    public async Task Import_AnInactiveVehicle_IsAnErrorOfThatRow()
    {
        await scenario.CreateVehicleAsync(scenario.CompanyA, "OFF-001", active: false);

        var response = await ImportAsync(Row(plate: "OFF-001"));

        Assert.Equal(0, response.Imported);
        Assert.Equal("El vehículo está dado de baja.", Assert.Single(response.Errors).Message);
    }

    [Fact]
    public async Task Import_FindsTheStationByCrePermitAndFallsBackToTheNameAndRejectsAmbiguousNames()
    {
        await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await scenario.QueryAsync(async db =>
        {
            var existing = await db.Set<FuelStation>().SingleAsync(s => s.Id == scenario.StationId);
            existing.CreId = "PL/1/EXP/ES/2015";
            db.Add(new FuelStation { Id = Guid.NewGuid(), Name = "GEMELA", Origin = FuelStationOrigin.Manual, CreatedAt = DateTimeOffset.UtcNow, CreatedBy = "seed" });
            db.Add(new FuelStation { Id = Guid.NewGuid(), Name = "gemela", Origin = FuelStationOrigin.Manual, CreatedAt = DateTimeOffset.UtcNow, CreatedBy = "seed" });
            await db.SaveChangesAsync();
            return 0;
        });

        var response = await ImportAsync(
            Row(plate: "ABC-123", station: "PL/1/EXP/ES/2015", odometer: 10_000),
            Row(plate: "ABC-123", station: "estacion prueba", date: Base.AddDays(1), odometer: 10_100),
            Row(plate: "ABC-123", station: "GEMELA", date: Base.AddDays(2)),
            Row(plate: "ABC-123", station: "  ", date: Base.AddDays(3)));

        Assert.Equal(2, response.Imported);
        Assert.Equal([3, 4], response.Errors.Select(e => e.Row));
        Assert.Contains("más de una estación", response.Errors[0].Message);
        Assert.Equal("Falta la estación.", response.Errors[1].Message);
        Assert.All(await LoadsOfAsync(scenario.CompanyA.Id), l => Assert.Equal(scenario.StationId, l.FuelStationId));
    }

    [Fact]
    public async Task Import_AppliesTheCaptureControls_LitersAboveTheTankLeaveAnAlert()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await scenario.CreateDriverAsync(scenario.CompanyA, "Ana", vehicle.Id);
        await UpdateSettingsAsync(amountCapMode: "Informative");

        var response = await ImportAsync(Row(plate: "ABC-123", liters: 60m));

        Assert.Equal(1, response.Imported);
        var load = Assert.Single(await LoadsOfAsync(scenario.CompanyA.Id));
        var tank = (await ChecksOfAsync(scenario.CompanyA.Id, load.Id)).Single(c => c.Control == LoadControl.TankCapacity);
        Assert.Equal(LoadCheckResult.Alert, tank.Result);
        Assert.Equal(14, (await ChecksOfAsync(scenario.CompanyA.Id, load.Id)).Count);
    }

    [Fact]
    public async Task Import_ALoadTheCaptureLeavesUnauthorized_StillCountsAsImportedWithItsAlert()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await scenario.CreateDriverAsync(scenario.CompanyA, "Ana", vehicle.Id);
        await UpdateSettingsAsync(amountCapMode: "Blocking", defaultDistanceKm: 1m);

        var response = await ImportAsync(Row(plate: "ABC-123", liters: 40m));

        Assert.Equal((1, 0), (response.Imported, response.Errors.Count));
        var load = Assert.Single(await LoadsOfAsync(scenario.CompanyA.Id));
        Assert.Equal(LoadAuthorization.Unauthorized, load.Authorization);
        Assert.Contains(await ChecksOfAsync(scenario.CompanyA.Id, load.Id), c => c.Result == LoadCheckResult.Alert);
    }

    [Fact]
    public async Task Import_AnEarlierLoadReevaluatesTheSequenceControlsOfTheExistingOne()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await ImportAsync(Row(plate: "ABC-123", date: Base.AddDays(6), odometer: 10_500));
        var later = Assert.Single(await LoadsOfAsync(scenario.CompanyA.Id));
        var before = (await ChecksOfAsync(scenario.CompanyA.Id, later.Id)).Single(c => c.Control == LoadControl.OdometerConsistency);
        Assert.Equal(LoadCheckResult.NotEvaluated, before.Result);

        await ImportAsync(Row(plate: "ABC-123", date: Base, odometer: 10_000));

        var after = (await ChecksOfAsync(scenario.CompanyA.Id, later.Id)).Single(c => c.Control == LoadControl.OdometerConsistency);
        Assert.Equal(LoadCheckResult.Passed, after.Result);
        Assert.Equal(10_000m, after.Values!.Single(v => v.Name == "Odómetro anterior").Value);
        Assert.Equal(2, (await LoadsOfAsync(scenario.CompanyA.Id)).Count(l => l.VehicleId == vehicle.Id));
    }

    [Fact]
    public async Task Import_WithoutRowsOrWithTooManyRows_IsRejectedOnRows()
    {
        var empty = await scenario.Send(scenario.Superadmin, HttpMethod.Post, Url, scenario.CompanyA.Id, new { rows = Array.Empty<object>() });
        var missing = await scenario.Send(scenario.Superadmin, HttpMethod.Post, Url, scenario.CompanyA.Id, new { });
        var tooMany = await scenario.Send(
            scenario.Superadmin,
            HttpMethod.Post,
            Url,
            scenario.CompanyA.Id,
            new { rows = Enumerable.Range(0, FuelLoadImportService.MaxRows + 1).Select(_ => Row(plate: "ABC-123")).ToList() });

        foreach (var response in new[] { empty, missing, tooMany })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var problem = await ReportScenario.ReadAnyAsync<ProblemResponse>(response);
            Assert.Equal(["rows"], problem.Errors.Keys);
        }

        Assert.Empty(await LoadsOfAsync(scenario.CompanyA.Id));
    }

    [Fact]
    public async Task Import_Exactly500Rows_IsAccepted()
    {
        var rows = Enumerable.Range(0, FuelLoadImportService.MaxRows).Select(_ => Row(plate: "NOPE-000")).ToArray();

        var response = await ImportAsync(rows);

        Assert.Equal(FuelLoadImportService.MaxRows, response.Errors.Count);
    }

    [Fact]
    public async Task Import_IsIsolatedByCompany()
    {
        await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await scenario.CreateVehicleAsync(scenario.CompanyB, "ABC-123");
        await scenario.CreateVehicleAsync(scenario.CompanyB, "ONLY-B1");
        await ImportAsync(Row(plate: "ABC-123"), Row(card: "QR0001", odometer: 20_000));

        var fromB = await ImportAsync(
            scenario.Superadmin,
            scenario.CompanyB.Id,
            Row(plate: "ABC-123"),
            Row(card: "QR0001", odometer: 20_000),
            Row(plate: "ONLY-B1", odometer: 30_000));
        var plateOfBFromA = await ImportAsync(Row(plate: "ONLY-B1", odometer: 30_000));

        Assert.Equal((3, 0, 0), (fromB.Imported, fromB.Duplicates, fromB.Errors.Count));
        Assert.Equal(0, plateOfBFromA.Imported);
        Assert.Contains("ONLY-B1", Assert.Single(plateOfBFromA.Errors).Message);
        Assert.Equal(2, (await LoadsOfAsync(scenario.CompanyA.Id)).Count);
        Assert.Equal(3, (await LoadsOfAsync(scenario.CompanyB.Id)).Count);
    }

    [Fact]
    public async Task Import_ADispatcherUsesItsOwnCompanyAndCannotImportIntoAnother()
    {
        await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await scenario.CreateVehicleAsync(scenario.CompanyB, "ABC-123");
        using var dispatcherA = await scenario.DispatcherOfAsync(scenario.CompanyA, "ana@empresa-a.mx");

        var response = await ImportAsync(dispatcherA, scenario.CompanyB.Id, Row(plate: "ABC-123"));

        Assert.Equal(1, response.Imported);
        Assert.Single(await LoadsOfAsync(scenario.CompanyA.Id));
        Assert.Empty(await LoadsOfAsync(scenario.CompanyB.Id));
    }

    [Fact]
    public async Task Import_WithoutACompany_AnswersTheSameAsTheCapture()
    {
        using var unlinked = factory.CreateDispatcherClient("kc-nadie");
        var row = Row(plate: "ABC-123");

        var superadminBatch = await scenario.Send(scenario.Superadmin, HttpMethod.Post, Url, null, new { rows = new[] { row } });
        var superadminCapture = await scenario.Send(scenario.Superadmin, HttpMethod.Post, "/api/fuel-loads", null, row);
        var unlinkedBatch = await scenario.Send(unlinked, HttpMethod.Post, Url, null, new { rows = new[] { row } });
        var unlinkedCapture = await scenario.Send(unlinked, HttpMethod.Post, "/api/fuel-loads", null, row);
        using var anonymous = factory.CreateAnonymousClient();
        var anonymousBatch = await scenario.Send(anonymous, HttpMethod.Post, Url, null, new { rows = new[] { row } });

        Assert.Equal(HttpStatusCode.Forbidden, superadminCapture.StatusCode);
        Assert.Equal(superadminCapture.StatusCode, superadminBatch.StatusCode);
        Assert.Equal(unlinkedCapture.StatusCode, unlinkedBatch.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousBatch.StatusCode);
    }

    private async Task UpdateSettingsAsync(string amountCapMode, decimal defaultDistanceKm = 9999.99m) =>
        (await scenario.Superadmin.PutAsJsonAsync($"/api/clients/{scenario.CompanyA.Id}/settings", new { performanceTolerancePercent = 20m, priceTolerancePercent = 20m, defaultKmPerDay = 120m, splittingWindowHours = 2m, restrictedHoursStart = 0, restrictedHoursEnd = 0, capMarginPercent = 15m, defaultDistanceKm, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode, gpsMode = "Informative", odometerPhotoMode = "Informative" }))
            .EnsureSuccessStatusCode();

    private sealed record ProblemResponse(Dictionary<string, string[]> Errors);
}