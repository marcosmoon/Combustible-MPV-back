using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Combustible.Api.Data;
using Combustible.Api.Modules.Alerts.ListAlerts;
using Combustible.Api.Modules.AuditLog;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;
using Combustible.Api.Modules.ClientsAndAccess.ReportPeriods;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.IntegrationTests.Modules.AuditLog;

/// <summary>The audited writes of vehicles, company users, alert reviews, vehicle corrections and report periods leave exactly one change log entry, or none when the change is rejected.</summary>
[Collection(IntegrationCollection.Name)]
public class AuditWritersTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Superadmin = "test-superadmin";

    private readonly ReportScenario scenario = new(factory);

    private static DateOnly Today => ReportScenario.Today;

    public async Task InitializeAsync()
    {
        await scenario.InitializeAsync();
        await ClearEntriesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // Vehicles

    [Fact]
    public async Task CreatingAVehicle_RecordsItWithItsBasicData()
    {
        var response = await Send(HttpMethod.Post, "/api/vehicles", CompanyA, new { plate = " abc-123 ", vehicleModelId = await ModelIdAsync() });

        var vehicle = await ReportScenario.ReadAsync<VehicleResponse>(response);
        var entry = Assert.Single(await EntriesAsync());
        AssertEntry(entry, CompanyA, AuditAction.Created, "Vehicle", vehicle.Id, "Dio de alta el vehículo ABC-123");
        Assert.Null(entry.Before);
        using var after = JsonDocument.Parse(entry.After!);
        Assert.Equal("ABC-123", after.RootElement.GetProperty("plate").GetString());
        Assert.Equal(41m, after.RootElement.GetProperty("tankLiters").GetDecimal());
        Assert.Equal(15m, after.RootElement.GetProperty("combinedKmPerLiter").GetDecimal());
        Assert.Equal(vehicle.VehicleModelId, after.RootElement.GetProperty("vehicleModelId").GetGuid());
    }

    [Fact]
    public async Task CreatingAnInvalidOrDuplicateVehicle_DoesNotRecordTheRejectedOne()
    {
        var modelId = await ModelIdAsync();
        await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await ClearEntriesAsync();

        var empty = await Send(HttpMethod.Post, "/api/vehicles", CompanyA, new { plate = " ", vehicleModelId = modelId });
        var noModel = await Send(HttpMethod.Post, "/api/vehicles", CompanyA, new { plate = "XYZ-999", vehicleModelId = Guid.NewGuid() });
        var duplicate = await Send(HttpMethod.Post, "/api/vehicles", CompanyA, new { plate = "abc-123", vehicleModelId = modelId });

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noModel.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task UpdatingTheSpecs_RecordsOnlyTheChangedFields()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await ClearEntriesAsync();

        var response = await Send(HttpMethod.Put, $"/api/vehicles/{vehicle.Id}", CompanyA, new { tankLiters = 50m, combinedKmPerLiter = 15m, kmPerDay = (decimal?)null });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single(await EntriesAsync());
        AssertEntry(entry, CompanyA, AuditAction.Updated, "Vehicle", vehicle.Id, "Cambió las especificaciones del vehículo ABC-123");
        using var before = JsonDocument.Parse(entry.Before!);
        using var after = JsonDocument.Parse(entry.After!);
        Assert.Equal(["tankLiters", "tankLitersAdjusted"], Names(before));
        Assert.Equal(["tankLiters", "tankLitersAdjusted"], Names(after));
        Assert.Equal(41m, before.RootElement.GetProperty("tankLiters").GetDecimal());
        Assert.Equal(50m, after.RootElement.GetProperty("tankLiters").GetDecimal());
        Assert.False(before.RootElement.GetProperty("tankLitersAdjusted").GetBoolean());
        Assert.True(after.RootElement.GetProperty("tankLitersAdjusted").GetBoolean());
    }

    [Fact]
    public async Task UpdatingTheSpecsWithNothingNewOrInvalid_DoesNotRecordAnything()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var inactive = await scenario.CreateVehicleAsync(scenario.CompanyA, "OFF-001", active: false);
        await ClearEntriesAsync();

        var same = await Send(HttpMethod.Put, $"/api/vehicles/{vehicle.Id}", CompanyA, new { tankLiters = 41m, combinedKmPerLiter = 15m, kmPerDay = (decimal?)null });
        var invalid = await Send(HttpMethod.Put, $"/api/vehicles/{vehicle.Id}", CompanyA, new { tankLiters = -1m, combinedKmPerLiter = 15m, kmPerDay = (decimal?)null });
        var switchedOff = await Send(HttpMethod.Put, $"/api/vehicles/{inactive.Id}", CompanyA, new { tankLiters = 50m, combinedKmPerLiter = 15m, kmPerDay = (decimal?)null });
        var foreign = await Send(HttpMethod.Put, $"/api/vehicles/{vehicle.Id}", CompanyB, new { tankLiters = 50m, combinedKmPerLiter = 15m, kmPerDay = (decimal?)null });

        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, switchedOff.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task ChangingTheStatus_RecordsTheDeactivationAndTheReactivation()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyB, "BBB-222");
        await ClearEntriesAsync();

        (await Send(HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", CompanyB, new { active = false })).EnsureSuccessStatusCode();
        (await Send(HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", CompanyB, new { active = true })).EnsureSuccessStatusCode();

        var entries = await EntriesAsync();
        Assert.Equal(2, entries.Count);
        AssertEntry(entries[0], CompanyB, AuditAction.StatusChanged, "Vehicle", vehicle.Id, "Dio de baja el vehículo BBB-222");
        AssertEntry(entries[1], CompanyB, AuditAction.StatusChanged, "Vehicle", vehicle.Id, "Reactivó el vehículo BBB-222");
        Assert.Equal("""{"isActive":true}""", entries[0].Before);
        Assert.Equal("""{"isActive":false}""", entries[0].After);
        Assert.Equal("""{"isActive":false}""", entries[1].Before);
        Assert.Equal("""{"isActive":true}""", entries[1].After);
    }

    [Fact]
    public async Task ChangingTheStatusToTheSameOneOrWithBadInput_DoesNotRecordAnything()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await ClearEntriesAsync();

        var same = await Send(HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", CompanyA, new { active = true });
        var missing = await Send(HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", CompanyA, new { });
        var foreign = await Send(HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", CompanyB, new { active = false });

        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task ImportPreview_LeavesNoEntriesAndNothingIsSavedLater()
    {
        var response = await ImportAsync(CompanyA, apply: false, Row("AAA-111", tank: 45m), Row("BBB-222"));

        Assert.Equal((false, 2, 0, 0), (response.Applied, response.Created, response.Updated, response.Errors.Count));
        Assert.Empty(await EntriesAsync());
        Assert.Empty(await VehicleRowsAsync());
        // A later request on the same server must not flush anything left over from the preview.
        await scenario.CreateVehicleAsync(scenario.CompanyB, "CCC-333");
        Assert.Equal(["CCC-333"], (await EntriesAsync()).Select(PlateOf));
    }

    [Fact]
    public async Task ImportApply_RecordsEachSavedRowAndNothingOfTheRejectedOnes()
    {
        // Row 1 is created and then gets its specs; row 2 is created and then rejected, so its savepoint rolls it back with its entries.
        var response = await ImportAsync(CompanyA, apply: true, Row("AAA-111", tank: 45m), Row("BBB-222", tank: -5m), Row("CCC-333"));

        Assert.Equal((true, 2, 0), (response.Applied, response.Created, response.Updated));
        Assert.Equal(2, Assert.Single(response.Errors).Row);
        Assert.Equal(["AAA-111", "CCC-333"], (await VehicleRowsAsync()).Order());
        var entries = await EntriesAsync();
        Assert.Equal(3, entries.Count);
        Assert.All(entries, e => Assert.Equal(CompanyA, e.CompanyId));
        Assert.Equal([AuditAction.Created, AuditAction.Updated, AuditAction.Created], entries.Select(e => e.Action));
        Assert.Equal("Dio de alta el vehículo AAA-111", entries[0].Summary);
        Assert.Equal("Cambió las especificaciones del vehículo AAA-111", entries[1].Summary);
        Assert.Equal("Dio de alta el vehículo CCC-333", entries[2].Summary);
        Assert.DoesNotContain(entries, e => e.Summary.Contains("BBB-222") || e.After?.Contains("BBB-222") == true);
    }

    // Company users

    [Fact]
    public async Task CreatingAUser_RecordsNameEmailAndRoleButNeverSecrets()
    {
        var response = await factory.CreateClient().PostAsJsonAsync($"/api/clients/{CompanyA}/users", new { email = "Ana@Empresa-A.mx", firstName = "Ana", lastName = "López" });

        var created = await ReportScenario.ReadAsync<CreatedCompanyUserResponse>(response);
        var entry = Assert.Single(await EntriesAsync());
        AssertEntry(entry, CompanyA, AuditAction.Created, "CompanyUser", created.Id, "Dio de alta al usuario ana@empresa-a.mx");
        Assert.Null(entry.Before);
        using var after = JsonDocument.Parse(entry.After!);
        Assert.Equal(["email", "name", "role"], Names(after));
        Assert.Equal("Ana López", after.RootElement.GetProperty("name").GetString());
        Assert.Equal("ana@empresa-a.mx", after.RootElement.GetProperty("email").GetString());
        Assert.DoesNotContain(created.TemporaryPassword, entry.After);
        Assert.DoesNotContain("kc-", entry.After);
    }

    [Fact]
    public async Task CreatingAUserThatFails_DoesNotRecordAnything()
    {
        var client = factory.CreateClient();
        await client.PostAsJsonAsync($"/api/clients/{CompanyA}/users", new { email = "ana@prueba.mx", firstName = "Ana", lastName = "López" });
        await ClearEntriesAsync();
        factory.IdentityProvider.TakenEmails.Add("ya@existe.mx");

        var invalid = await client.PostAsJsonAsync($"/api/clients/{CompanyA}/users", new { email = "no-es-correo", firstName = "Ana", lastName = "López" });
        var duplicate = await client.PostAsJsonAsync($"/api/clients/{CompanyB}/users", new { email = "ana@prueba.mx", firstName = "Ana", lastName = "López" });
        var takenInKeycloak = await client.PostAsJsonAsync($"/api/clients/{CompanyA}/users", new { email = "ya@existe.mx", firstName = "Ya", lastName = "Existe" });
        var unknownClient = await client.PostAsJsonAsync($"/api/clients/{Guid.NewGuid()}/users", new { email = "otra@prueba.mx", firstName = "Otra", lastName = "Persona" });
        factory.IdentityProvider.Unavailable = true;
        var keycloakDown = await client.PostAsJsonAsync($"/api/clients/{CompanyA}/users", new { email = "caido@prueba.mx", firstName = "Caído", lastName = "Prueba" });

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, takenInKeycloak.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownClient.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, keycloakDown.StatusCode);
        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task RemovingAUser_KeepsTheTraceAfterThePhysicalDelete()
    {
        var client = factory.CreateClient();
        var created = await ReportScenario.ReadAsync<CreatedCompanyUserResponse>(
            await client.PostAsJsonAsync($"/api/clients/{CompanyB}/users", new { email = "luis@empresa-b.mx", firstName = "Luis", lastName = "Pérez" }));
        await ClearEntriesAsync();

        var response = await client.DeleteAsync($"/api/clients/{CompanyB}/users/{created.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var entry = Assert.Single(await EntriesAsync());
        AssertEntry(entry, CompanyB, AuditAction.Removed, "CompanyUser", created.Id, "Quitó al usuario luis@empresa-b.mx");
        Assert.Null(entry.After);
        using var before = JsonDocument.Parse(entry.Before!);
        Assert.Equal(["email", "name", "role"], Names(before));
        Assert.Equal("Luis Pérez", before.RootElement.GetProperty("name").GetString());
        Assert.DoesNotContain("kc-", entry.Before);
        Assert.Empty(await client.GetFromJsonAsync<List<CompanyUserResponse>>($"/api/clients/{CompanyB}/users", ReportScenario.Json) ?? []);
    }

    [Fact]
    public async Task RemovingAUserThatDoesNotApplyOrKeycloakFails_DoesNotRecordAnything()
    {
        var client = factory.CreateClient();
        var created = await ReportScenario.ReadAsync<CreatedCompanyUserResponse>(
            await client.PostAsJsonAsync($"/api/clients/{CompanyA}/users", new { email = "ana@empresa-a.mx", firstName = "Ana", lastName = "López" }));
        await ClearEntriesAsync();

        var unknown = await client.DeleteAsync($"/api/clients/{CompanyA}/users/{Guid.NewGuid()}");
        var otherCompany = await client.DeleteAsync($"/api/clients/{CompanyB}/users/{created.Id}");
        factory.IdentityProvider.Unavailable = true;
        var keycloakDown = await client.DeleteAsync($"/api/clients/{CompanyA}/users/{created.Id}");

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, otherCompany.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, keycloakDown.StatusCode);
        Assert.Empty(await EntriesAsync());
        factory.IdentityProvider.Unavailable = false;
        Assert.Single(await client.GetFromJsonAsync<List<CompanyUserResponse>>($"/api/clients/{CompanyA}/users", ReportScenario.Json) ?? []);
    }

    // Alert reviews

    [Fact]
    public async Task ReviewingAnAlert_RecordsTheReasonAndTheNoteWithTheCompanyOfTheAlert()
    {
        var checkId = await SeedAlertAsync(scenario.CompanyB);

        var response = await ReviewAsync(scenario.Superadmin, CompanyB, checkId, "Se verificó con el chofer", "ConfirmedDeviation");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single(await EntriesAsync());
        AssertEntry(entry, CompanyB, AuditAction.Reviewed, "LoadCheck", checkId, "Revisó la alerta (desviación confirmada)");
        using var before = JsonDocument.Parse(entry.Before!);
        using var after = JsonDocument.Parse(entry.After!);
        Assert.Equal("Open", before.RootElement.GetProperty("reviewStatus").GetString());
        Assert.Equal("Reviewed", after.RootElement.GetProperty("reviewStatus").GetString());
        Assert.Equal("ConfirmedDeviation", after.RootElement.GetProperty("reviewReason").GetString());
        Assert.Equal("Se verificó con el chofer", after.RootElement.GetProperty("reviewNote").GetString());
    }

    [Fact]
    public async Task ReviewingAsADispatcher_RecordsTheDispatcherAsTheUser()
    {
        var dispatcher = await scenario.DispatcherOfAsync(scenario.CompanyA, "ana@empresa-a.mx");
        var checkId = await SeedAlertAsync(scenario.CompanyA);
        await ClearEntriesAsync();

        var response = await ReviewAsync(dispatcher, null, checkId, "Justificada por ruta", "Justified");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single(await EntriesAsync());
        Assert.Equal("kc-ana@empresa-a.mx", entry.UserName);
        Assert.Equal(CompanyA, entry.CompanyId);
        Assert.Equal("Revisó la alerta (justificada)", entry.Summary);
    }

    [Fact]
    public async Task ReopeningAnAlert_RecordsItOnlyWhenItWasReviewed()
    {
        var checkId = await SeedAlertAsync(scenario.CompanyA);
        (await ReviewAsync(scenario.Superadmin, CompanyA, checkId, "Dato mal capturado", "DataError")).EnsureSuccessStatusCode();
        await ClearEntriesAsync();

        (await Send(HttpMethod.Put, $"/api/alerts/{checkId}/reopen", CompanyA)).EnsureSuccessStatusCode();
        (await Send(HttpMethod.Put, $"/api/alerts/{checkId}/reopen", CompanyA)).EnsureSuccessStatusCode();

        var entry = Assert.Single(await EntriesAsync());
        AssertEntry(entry, CompanyA, AuditAction.Reopened, "LoadCheck", checkId, "Reabrió la alerta");
        using var before = JsonDocument.Parse(entry.Before!);
        using var after = JsonDocument.Parse(entry.After!);
        Assert.Equal("Reviewed", before.RootElement.GetProperty("reviewStatus").GetString());
        Assert.Equal("DataError", before.RootElement.GetProperty("reviewReason").GetString());
        Assert.Equal("Open", after.RootElement.GetProperty("reviewStatus").GetString());
        Assert.Equal(JsonValueKind.Null, after.RootElement.GetProperty("reviewReason").ValueKind);
    }

    [Fact]
    public async Task ReviewingWithInvalidDataOrAnAlertOfAnotherCompany_DoesNotRecordAnything()
    {
        var alertA = await SeedAlertAsync(scenario.CompanyA);
        var alertB = await SeedAlertAsync(scenario.CompanyB);
        var dispatcherA = await scenario.DispatcherOfAsync(scenario.CompanyA, "ana@empresa-a.mx");
        await ClearEntriesAsync();

        var longNote = await ReviewAsync(scenario.Superadmin, CompanyA, alertA, new string('x', 141), "Justified");
        var noReason = await ReviewAsync(scenario.Superadmin, CompanyA, alertA, "Nota", null);
        var foreign = await ReviewAsync(dispatcherA, null, alertB, "Intento", "Justified");
        var foreignReopen = await Send(dispatcherA, HttpMethod.Put, $"/api/alerts/{alertB}/reopen", null);
        var unknown = await ReviewAsync(scenario.Superadmin, CompanyA, Guid.NewGuid(), "Nota", "Justified");

        Assert.Equal(HttpStatusCode.BadRequest, longNote.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignReopen.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Empty(await EntriesAsync());
    }

    // Vehicle correction of a load

    [Fact]
    public async Task CorrectingTheVehicleOfALoad_RecordsTheOldAndTheNewVehicle()
    {
        var wrong = await scenario.CreateVehicleAsync(scenario.CompanyA, "WRG-001");
        var right = await scenario.CreateVehicleAsync(scenario.CompanyA, "RGT-002");
        var load = await scenario.SeedLoadAsync(scenario.CompanyA, wrong.Id, Today);
        await ClearEntriesAsync();

        var response = await Send(HttpMethod.Put, $"/api/fuel-loads/{load.Id}/vehicle", CompanyA, new { vehicleId = right.Id });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single(await EntriesAsync());
        AssertEntry(entry, CompanyA, AuditAction.Corrected, "FuelLoad", load.Id, "Corrigió el vehículo de la carga");
        using var before = JsonDocument.Parse(entry.Before!);
        using var after = JsonDocument.Parse(entry.After!);
        Assert.Equal(wrong.Id, before.RootElement.GetProperty("vehicleId").GetGuid());
        Assert.Equal("WRG-001", before.RootElement.GetProperty("vehiclePlate").GetString());
        Assert.Equal(right.Id, after.RootElement.GetProperty("vehicleId").GetGuid());
        Assert.Equal("RGT-002", after.RootElement.GetProperty("vehiclePlate").GetString());
    }

    [Fact]
    public async Task CorrectingTheVehicleWithInvalidDataOrAnotherCompany_DoesNotRecordAnything()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "WRG-001");
        var inactive = await scenario.CreateVehicleAsync(scenario.CompanyA, "OFF-001", active: false);
        var load = await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today);
        await ClearEntriesAsync();
        var url = $"/api/fuel-loads/{load.Id}/vehicle";

        var missing = await Send(HttpMethod.Put, url, CompanyA, new { });
        var same = await Send(HttpMethod.Put, url, CompanyA, new { vehicleId = vehicle.Id });
        var off = await Send(HttpMethod.Put, url, CompanyA, new { vehicleId = inactive.Id });
        var unknown = await Send(HttpMethod.Put, url, CompanyA, new { vehicleId = Guid.NewGuid() });
        var foreign = await Send(HttpMethod.Put, url, CompanyB, new { vehicleId = vehicle.Id });

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, off.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Empty(await EntriesAsync());
    }

    // Report periods

    [Fact]
    public async Task CreatingUpdatingAndRemovingAPeriod_RecordsEachChangeWithDaysAndReport()
    {
        var created = await ReportScenario.ReadAsync<ReportPeriodResponse>(
            await Send(HttpMethod.Post, "/api/report-periods", CompanyB, new { scope = "Dashboard", days = 15, isDefault = false }));
        var updated = await Send(HttpMethod.Put, $"/api/report-periods/{created.Id}", CompanyB, new { days = 20, isDefault = false });
        var removed = await Send(HttpMethod.Delete, $"/api/report-periods/{created.Id}", CompanyB);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        var entries = await EntriesAsync();
        Assert.Equal(3, entries.Count);

        AssertEntry(entries[0], CompanyB, AuditAction.Created, "ReportPeriod", created.Id, "Agregó el periodo de reporte de 15 días (tablero)");
        Assert.Null(entries[0].Before);
        Assert.Equal("""{"scope":"Dashboard","days":15,"isDefault":false}""", entries[0].After);

        AssertEntry(entries[1], CompanyB, AuditAction.Updated, "ReportPeriod", created.Id, "Cambió el periodo de reporte de 15 a 20 días (tablero)");
        Assert.Equal("""{"scope":"Dashboard","days":15,"isDefault":false}""", entries[1].Before);
        Assert.Equal("""{"scope":"Dashboard","days":20,"isDefault":false}""", entries[1].After);

        AssertEntry(entries[2], CompanyB, AuditAction.Removed, "ReportPeriod", created.Id, "Quitó el periodo de reporte de 20 días (tablero)");
        Assert.Equal("""{"scope":"Dashboard","days":20,"isDefault":false}""", entries[2].Before);
        Assert.Null(entries[2].After);
    }

    [Fact]
    public async Task RejectedOrUnchangedPeriodChanges_DoNotRecordAnything()
    {
        var periods = await ReportScenario.ReadAsync<List<ReportPeriodResponse>>(await Send(HttpMethod.Get, "/api/report-periods?scope=Dashboard", CompanyA));
        var thirty = periods.Single(p => p.Days == 30);
        var seven = periods.Single(p => p.Days == 7);

        var invalidDays = await Send(HttpMethod.Post, "/api/report-periods", CompanyA, new { scope = "Dashboard", days = 500, isDefault = false });
        var invalidScope = await Send(HttpMethod.Post, "/api/report-periods", CompanyA, new { scope = "Nope", days = 10, isDefault = false });
        var duplicate = await Send(HttpMethod.Post, "/api/report-periods", CompanyA, new { scope = "Dashboard", days = 30, isDefault = false });
        var duplicateUpdate = await Send(HttpMethod.Put, $"/api/report-periods/{seven.Id}", CompanyA, new { days = 30, isDefault = false });
        var noDefault = await Send(HttpMethod.Put, $"/api/report-periods/{thirty.Id}", CompanyA, new { days = 30, isDefault = false });
        var unchanged = await Send(HttpMethod.Put, $"/api/report-periods/{seven.Id}", CompanyA, new { days = 7, isDefault = false });
        var foreignUpdate = await Send(HttpMethod.Put, $"/api/report-periods/{seven.Id}", CompanyB, new { days = 8, isDefault = false });
        var foreignDelete = await Send(HttpMethod.Delete, $"/api/report-periods/{seven.Id}", CompanyB);

        Assert.Equal(HttpStatusCode.BadRequest, invalidDays.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalidScope.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, duplicateUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noDefault.StatusCode);
        Assert.Equal(HttpStatusCode.OK, unchanged.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignDelete.StatusCode);
        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task RemovingTheDefaultPeriod_RecordsOneEntryForTheRemovedPeriod()
    {
        var periods = await ReportScenario.ReadAsync<List<ReportPeriodResponse>>(await Send(HttpMethod.Get, "/api/report-periods?scope=Dashboard", CompanyA));
        var defaultPeriod = periods.Single(p => p.IsDefault);

        var response = await Send(HttpMethod.Delete, $"/api/report-periods/{defaultPeriod.Id}", CompanyA);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var entry = Assert.Single(await EntriesAsync());
        AssertEntry(entry, CompanyA, AuditAction.Removed, "ReportPeriod", defaultPeriod.Id, "Quitó el periodo de reporte de 30 días (tablero)");
        Assert.Equal("""{"scope":"Dashboard","days":30,"isDefault":true}""", entry.Before);
    }

    // Helpers

    private Guid CompanyA => scenario.CompanyA.Id;

    private Guid CompanyB => scenario.CompanyB.Id;

    private static object Row(string plate, decimal? tank = null) =>
        new { plate, brand = "Nissan", model = "Versa", year = 2024, fuelType = (string?)null, tankLiters = tank, kmPerLiter = (decimal?)null, kmPerDay = (decimal?)null };

    private static List<string> Names(JsonDocument document) =>
        [.. document.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    private static string PlateOf(AuditEntry entry) => JsonDocument.Parse(entry.After!).RootElement.GetProperty("plate").GetString()!;

    private static void AssertEntry(AuditEntry entry, Guid companyId, AuditAction action, string entityType, Guid entityId, string summary)
    {
        Assert.Equal(companyId, entry.CompanyId);
        Assert.Equal(Superadmin, entry.UserName);
        Assert.Equal(action, entry.Action);
        Assert.Equal(entityType, entry.EntityType);
        Assert.Equal(entityId, entry.EntityId);
        Assert.Equal(summary, entry.Summary);
        Assert.True(DateTimeOffset.UtcNow - entry.OccurredAt < TimeSpan.FromMinutes(5));
    }

    private Task<HttpResponseMessage> Send(HttpMethod method, string url, Guid companyId, object? body = null) =>
        scenario.Send(scenario.Superadmin, method, url, companyId, body);

    private Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, Guid? companyId, object? body = null) =>
        scenario.Send(client, method, url, companyId, body);

    private Task<HttpResponseMessage> ReviewAsync(HttpClient client, Guid? companyId, Guid checkId, string? note, string? reason) =>
        scenario.Send(client, HttpMethod.Put, $"/api/alerts/{checkId}/review", companyId, new { reason, note });

    private async Task<ImportVehiclesResponse> ImportAsync(Guid companyId, bool apply, params object[] rows) =>
        await ReportScenario.ReadAsync<ImportVehiclesResponse>(await Send(HttpMethod.Post, "/api/vehicles/batch", companyId, new { rows, apply }));

    private async Task<Guid> SeedAlertAsync(ClientResponse company)
    {
        var vehicle = await scenario.CreateVehicleAsync(company, $"AL{Random.Shared.Next(1000, 9999)}");
        var checkId = Guid.NewGuid();
        await scenario.SeedLoadAsync(company, vehicle.Id, Today, checks: [SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical, id: checkId)]);
        await ClearEntriesAsync();
        return checkId;
    }

    private Task<Guid> ModelIdAsync() =>
        scenario.QueryAsync(db => db.Set<VehicleModel>().Select(m => m.Id).SingleAsync());

    private Task<List<string>> VehicleRowsAsync() =>
        scenario.QueryAsync(db => db.Set<Vehicle>().IgnoreQueryFilters().Select(v => v.Plate).ToListAsync());

    private Task<int> ClearEntriesAsync() =>
        scenario.QueryAsync(db => db.Set<AuditEntry>().ExecuteDeleteAsync());

    private Task<List<AuditEntry>> EntriesAsync() =>
        scenario.QueryAsync(db => db.Set<AuditEntry>().AsNoTracking().OrderBy(e => e.OccurredAt).ThenBy(e => e.Id).ToListAsync());
}