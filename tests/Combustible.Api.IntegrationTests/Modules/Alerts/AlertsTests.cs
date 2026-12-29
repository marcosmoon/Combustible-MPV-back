using System.Net;

using Combustible.Api.Common.Paging;
using Combustible.Api.Modules.Alerts.ListAlerts;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads;
using Combustible.Api.Modules.FuelLoads.CaptureLoad;

namespace Combustible.Api.IntegrationTests.Modules.Alerts;

[Collection(IntegrationCollection.Name)]
public class AlertsTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly ReportScenario scenario = new(factory);

    private static DateOnly Today => ReportScenario.Today;

    public Task InitializeAsync() => scenario.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task List_ReturnsEveryAlertOfAuthorizedLoadsAndOnePerUnauthorizedLoad()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var driverId = await scenario.CreateDriverAsync(scenario.CompanyA, "Ana", vehicle.Id);
        var alertId = Guid.NewGuid();
        var load = await scenario.SeedLoadAsync(
            scenario.CompanyA,
            vehicle.Id,
            Today,
            driverId: driverId,
            checks: [SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical, id: alertId), SeedCheck.Passed(LoadControl.FuelPrice), new SeedCheck(LoadControl.Schedule, LoadCheckResult.NotEvaluated)]);
        var blocked = await scenario.SeedLoadAsync(
            scenario.CompanyA,
            vehicle.Id,
            Today,
            authorized: false,
            checks: [SeedCheck.Alert(LoadControl.AmountCap, LoadCheckSeverity.Critical), SeedCheck.Alert(LoadControl.FuelPrice, LoadCheckSeverity.Medium)]);

        var page = await ListAsync(scenario.CompanyA.Id, "");

        Assert.Equal(2, page.Total);
        var unauthorized = Assert.Single(page.Items, a => a.Unauthorized);
        Assert.Equal(blocked.Id, unauthorized.LoadId);
        Assert.Equal(LoadCheckSeverity.Critical, unauthorized.Severity);
        Assert.Equal([LoadControl.AmountCap, LoadControl.FuelPrice], unauthorized.Reasons);
        var detail = await ReportScenario.ReadAsync<FuelLoadResponse>(await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/fuel-loads/{blocked.Id}", scenario.CompanyA.Id));
        Assert.Equal(unauthorized.CheckId, Assert.Single(detail.Checks, c => c.Reviewable).Id);
        var item = Assert.Single(page.Items, a => !a.Unauthorized);
        Assert.Equal(alertId, item.CheckId);
        Assert.Equal(load.Id, item.LoadId);
        Assert.Equal("ABC-123", item.VehiclePlate);
        Assert.Equal(vehicle.Id, item.VehicleId);
        Assert.Equal("Ana", item.DriverName);
        Assert.Equal(Today, item.LoadDate);
        Assert.Equal(LoadControl.TankCapacity, item.Control);
        Assert.Equal(LoadCheckSeverity.Critical, item.Severity);
        Assert.False(item.Informative);
        Assert.Equal("fórmula de prueba", item.Formula);
        Assert.Equal("Se cargaron más litros de los que caben en el tanque.", item.Description);
        Assert.Equal("Valor", Assert.Single(item.Values).Name);
        Assert.Equal(AlertReviewStatus.Open, item.Status);
        Assert.Null(item.ReviewNote);
    }

    [Fact]
    public async Task List_PreAuthorizationAlertsOfAnAuthorizedLoad_AreInformative()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, checks: [SeedCheck.Alert(LoadControl.Gps, LoadCheckSeverity.Critical)]);

        var item = Assert.Single((await ListAsync(scenario.CompanyA.Id, "")).Items);

        Assert.True(item.Informative);
    }

    [Fact]
    public async Task List_OrdersOpenFirstThenSeverityThenNewest()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var reviewedCritical = await SeedAlertAsync(vehicle.Id, Today, LoadCheckSeverity.Critical, reviewed: true);
        var openLowOld = await SeedAlertAsync(vehicle.Id, Today.AddDays(-5), LoadCheckSeverity.Low);
        var openMediumNew = await SeedAlertAsync(vehicle.Id, Today.AddDays(-1), LoadCheckSeverity.Medium);
        var openMediumOld = await SeedAlertAsync(vehicle.Id, Today.AddDays(-3), LoadCheckSeverity.Medium);
        var openCritical = await SeedAlertAsync(vehicle.Id, Today.AddDays(-9), LoadCheckSeverity.Critical);

        var page = await ListAsync(scenario.CompanyA.Id, "");

        Assert.Equal([openCritical, openMediumNew, openMediumOld, openLowOld, reviewedCritical], page.Items.Select(i => i.CheckId));
    }

    [Fact]
    public async Task List_FiltersByStatusSeverityVehicleAndDates_AndCombinesThem()
    {
        var first = await scenario.CreateVehicleAsync(scenario.CompanyA, "AAA-111");
        var second = await scenario.CreateVehicleAsync(scenario.CompanyA, "BBB-222");
        var openCritical = await SeedAlertAsync(first.Id, Today, LoadCheckSeverity.Critical);
        var reviewedMedium = await SeedAlertAsync(first.Id, Today.AddDays(-10), LoadCheckSeverity.Medium, reviewed: true);
        var openMediumOther = await SeedAlertAsync(second.Id, Today.AddDays(-2), LoadCheckSeverity.Medium);

        Assert.Equal([openCritical, openMediumOther], Ids(await ListAsync(scenario.CompanyA.Id, "?status=Open")));
        Assert.Equal([reviewedMedium], Ids(await ListAsync(scenario.CompanyA.Id, "?status=Reviewed")));
        Assert.Equal([openCritical], Ids(await ListAsync(scenario.CompanyA.Id, "?severity=Critical")));
        Assert.Equal([openMediumOther], Ids(await ListAsync(scenario.CompanyA.Id, $"?vehicleId={second.Id}")));
        Assert.Equal([openMediumOther], Ids(await ListAsync(scenario.CompanyA.Id, $"?from={Today.AddDays(-5):yyyy-MM-dd}&to={Today.AddDays(-1):yyyy-MM-dd}")));
        Assert.Equal([reviewedMedium], Ids(await ListAsync(scenario.CompanyA.Id, $"?status=Reviewed&severity=Medium&vehicleId={first.Id}&to={Today.AddDays(-10):yyyy-MM-dd}")));
        Assert.Empty((await ListAsync(scenario.CompanyA.Id, $"?status=Reviewed&vehicleId={second.Id}")).Items);
    }

    [Fact]
    public async Task List_PagesTheResults_AndClampsThePageSize()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add(await SeedAlertAsync(vehicle.Id, Today.AddDays(-i), LoadCheckSeverity.Medium));
        }

        var first = await ListAsync(scenario.CompanyA.Id, "?page=1&pageSize=2");
        var last = await ListAsync(scenario.CompanyA.Id, "?page=3&pageSize=2");
        var clamped = await ListAsync(scenario.CompanyA.Id, "?pageSize=1000");

        Assert.Equal(ids.Take(2), first.Items.Select(i => i.CheckId));
        Assert.Equal(5, first.Total);
        Assert.Equal(ids.Skip(4), last.Items.Select(i => i.CheckId));
        Assert.Equal(100, clamped.PageSize);
        Assert.Equal(5, clamped.Items.Count);
    }

    [Fact]
    public async Task List_WithAnUnknownVehicle_ReturnsNotFound()
    {
        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/alerts?vehicleId={Guid.NewGuid()}", scenario.CompanyA.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task List_WithAVehicleOfAnotherCompany_ReturnsNotFound()
    {
        var other = await scenario.CreateVehicleAsync(scenario.CompanyB, "BBB-222");

        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/alerts?vehicleId={other.Id}", scenario.CompanyA.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task List_WithAnInvertedRange_ReturnsBadRequestOnFrom()
    {
        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Get, "/api/alerts?from=2026-12-10&to=2026-12-01", scenario.CompanyA.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("from", (await ReportScenario.ReadAnyAsync<ProblemResponse>(response)).Errors.Keys);
    }

    [Theory]
    [InlineData("?status=Closed")]
    [InlineData("?severity=High")]
    public async Task List_WithAnUnknownEnumValue_ReturnsBadRequest(string query)
    {
        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/alerts{query}", scenario.CompanyA.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Maybe")]
    public async Task Review_WithoutAValidReason_ReturnsBadRequest(string? reason)
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var checkId = await SeedAlertAsync(vehicle.Id, Today, LoadCheckSeverity.Critical);

        var response = await ReviewAsync(scenario.Superadmin, scenario.CompanyA.Id, checkId, "Nota", reason);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(AlertReviewStatus.Open, (await scenario.StoredCheckAsync(scenario.CompanyA.Id, checkId)).ReviewStatus);
    }

    [Fact]
    public async Task Review_StoresTheReasonAndReopenClearsIt()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var checkId = await SeedAlertAsync(vehicle.Id, Today, LoadCheckSeverity.Critical);

        var reviewed = await ReportScenario.ReadAsync<AlertResponse>(
            await ReviewAsync(scenario.Superadmin, scenario.CompanyA.Id, checkId, "Era real", "ConfirmedDeviation"));
        Assert.Equal(AlertReviewReason.ConfirmedDeviation, reviewed.ReviewReason);

        var reopened = await ReportScenario.ReadAsync<AlertResponse>(
            await scenario.Send(scenario.Superadmin, HttpMethod.Put, $"/api/alerts/{checkId}/reopen", scenario.CompanyA.Id));
        Assert.Null(reopened.ReviewReason);
    }

    [Fact]
    public async Task Review_MarksTheAlertReviewedWithTheNoteAndTheReviewer()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var checkId = await SeedAlertAsync(vehicle.Id, Today, LoadCheckSeverity.Critical);

        var response = await ReviewAsync(scenario.Superadmin, scenario.CompanyA.Id, checkId, "  Desvío confirmado  ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var alert = await ReportScenario.ReadAsync<AlertResponse>(response);
        Assert.Equal(AlertReviewStatus.Reviewed, alert.Status);
        Assert.Equal("Desvío confirmado", alert.ReviewNote);
        Assert.Equal("test-superadmin", alert.ReviewedBy);
        Assert.NotNull(alert.ReviewedAt);
        var stored = await scenario.StoredCheckAsync(scenario.CompanyA.Id, checkId);
        Assert.Equal((LoadCheckResult.Alert, LoadCheckSeverity.Critical), (stored.Result, stored.Severity));
        Assert.Equal(AlertReviewStatus.Reviewed, stored.ReviewStatus);
        Assert.Equal(AlertReviewStatus.Reviewed, Assert.Single((await ListAsync(scenario.CompanyA.Id, "?status=Reviewed")).Items).Status);
    }

    [Fact]
    public async Task Review_ByADispatcher_RecordsTheDispatcherAsReviewer()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var checkId = await SeedAlertAsync(vehicle.Id, Today, LoadCheckSeverity.Medium);
        using var dispatcher = await scenario.DispatcherOfAsync(scenario.CompanyA, "ana@empresa-a.mx");

        var response = await ReviewAsync(dispatcher, null, checkId, "Justificada");

        Assert.Equal("kc-ana@empresa-a.mx", (await ReportScenario.ReadAsync<AlertResponse>(response)).ReviewedBy);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Review_WithoutANote_IsAccepted_AndStoresNoNote(string? note)
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var checkId = await SeedAlertAsync(vehicle.Id, Today, LoadCheckSeverity.Critical);

        var response = await ReviewAsync(scenario.Superadmin, scenario.CompanyA.Id, checkId, note);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await scenario.StoredCheckAsync(scenario.CompanyA.Id, checkId);
        Assert.Equal((AlertReviewStatus.Reviewed, (string?)null), (stored.ReviewStatus, stored.ReviewNote));
    }

    [Fact]
    public async Task Review_NoteLimit_Is140Characters()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var checkId = await SeedAlertAsync(vehicle.Id, Today, LoadCheckSeverity.Critical);

        var tooLong = await ReviewAsync(scenario.Superadmin, scenario.CompanyA.Id, checkId, new string('x', 141));
        var exact = await ReviewAsync(scenario.Superadmin, scenario.CompanyA.Id, checkId, new string('x', 140));

        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, exact.StatusCode);
    }

    [Fact]
    public async Task Review_AgainReplacesTheNote()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var checkId = await SeedAlertAsync(vehicle.Id, Today, LoadCheckSeverity.Critical);
        await ReviewAsync(scenario.Superadmin, scenario.CompanyA.Id, checkId, "Primero");

        var response = await ReviewAsync(scenario.Superadmin, scenario.CompanyA.Id, checkId, "Segundo");

        Assert.Equal("Segundo", (await ReportScenario.ReadAsync<AlertResponse>(response)).ReviewNote);
    }

    [Fact]
    public async Task Reopen_ReturnsTheAlertToOpenAndClearsTheNote()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var checkId = await SeedAlertAsync(vehicle.Id, Today, LoadCheckSeverity.Critical, reviewed: true);

        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Put, $"/api/alerts/{checkId}/reopen", scenario.CompanyA.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var alert = await ReportScenario.ReadAsync<AlertResponse>(response);
        Assert.Equal(AlertReviewStatus.Open, alert.Status);
        Assert.Null(alert.ReviewNote);
        Assert.Null(alert.ReviewedAt);
        Assert.Null(alert.ReviewedBy);
        var stored = await scenario.StoredCheckAsync(scenario.CompanyA.Id, checkId);
        Assert.Equal((LoadCheckResult.Alert, AlertReviewStatus.Open, (string?)null), (stored.Result, stored.ReviewStatus, stored.ReviewNote));
    }

    [Fact]
    public async Task ReviewAndReopen_OfAnOpenOrNonAlertCheck_BehaveAsExpected()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var passedId = Guid.NewGuid();
        var notEvaluatedId = Guid.NewGuid();
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, checks: [new SeedCheck(LoadControl.FuelPrice, LoadCheckResult.Passed, Id: passedId), new SeedCheck(LoadControl.Schedule, LoadCheckResult.NotEvaluated, Id: notEvaluatedId)]);
        var open = await SeedAlertAsync(vehicle.Id, Today, LoadCheckSeverity.Medium);

        foreach (var id in new[] { passedId, notEvaluatedId, Guid.NewGuid() })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await ReviewAsync(scenario.Superadmin, scenario.CompanyA.Id, id, "Motivo")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await scenario.Send(scenario.Superadmin, HttpMethod.Put, $"/api/alerts/{id}/reopen", scenario.CompanyA.Id)).StatusCode);
        }

        var reopened = await scenario.Send(scenario.Superadmin, HttpMethod.Put, $"/api/alerts/{open}/reopen", scenario.CompanyA.Id);
        Assert.Equal(HttpStatusCode.OK, reopened.StatusCode);
    }

    [Fact]
    public async Task Review_SurvivesAReevaluationWhileTheAlertStays_AndIsClearedWhenItStopsBeingAnAlert()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await scenario.CreateDriverAsync(scenario.CompanyA, "Ana", vehicle.Id, "QR0001");
        const string uuid = "3fa85f64-5717-4562-b3fc-2c963f66afa6";
        var first = await CaptureAsync(vehicle.Id, Today.AddDays(-20), 5_000_000, uuid);
        await CaptureAsync(vehicle.Id, Today.AddDays(-19), 5_000_500, uuid);
        var withoutTicket = await CaptureAsync(vehicle.Id, Today.AddDays(-18), 5_001_000, null);
        var duplicateCheck = first.Checks.Single(c => c.Control == LoadControl.TicketDuplicate);
        var deadlineCheck = withoutTicket.Checks.Single(c => c.Control == LoadControl.TicketDeadline);
        Assert.Equal(LoadCheckResult.Alert, (await scenario.StoredCheckAsync(scenario.CompanyA.Id, duplicateCheck.Id)).Result);
        Assert.Equal(LoadCheckResult.Alert, deadlineCheck.Result);
        await ReviewAsync(scenario.Superadmin, scenario.CompanyA.Id, duplicateCheck.Id, "Ticket repetido aclarado");
        await ReviewAsync(scenario.Superadmin, scenario.CompanyA.Id, deadlineCheck.Id, "Se enviará el ticket");

        // A third load with the same UUID re-evaluates the duplicate check of the first one: it is still an alert, so the review stays.
        await CaptureAsync(vehicle.Id, Today.AddDays(-17), 5_001_500, uuid);
        var kept = await scenario.StoredCheckAsync(scenario.CompanyA.Id, duplicateCheck.Id);
        Assert.Equal((LoadCheckResult.Alert, AlertReviewStatus.Reviewed, "Ticket repetido aclarado"), (kept.Result, kept.ReviewStatus, kept.ReviewNote));

        // Attaching the missing ticket turns the deadline check into Passed: nothing is left to review.
        var attach = await scenario.Send(scenario.Superadmin, HttpMethod.Put, $"/api/fuel-loads/{withoutTicket.Id}/ticket", scenario.CompanyA.Id, new { ticketUuid = Guid.NewGuid().ToString() });
        attach.EnsureSuccessStatusCode();
        var cleared = await scenario.StoredCheckAsync(scenario.CompanyA.Id, deadlineCheck.Id);
        Assert.Equal(LoadCheckResult.Passed, cleared.Result);
        Assert.Equal((AlertReviewStatus.Open, (string?)null, (string?)null), (cleared.ReviewStatus, cleared.ReviewNote, cleared.ReviewedBy));
    }

    [Fact]
    public async Task Isolation_ADispatcherOnlySeesAndReviewsTheAlertsOfTheirCompany()
    {
        var vehicleA = await scenario.CreateVehicleAsync(scenario.CompanyA, "AAA-111");
        var vehicleB = await scenario.CreateVehicleAsync(scenario.CompanyB, "BBB-222");
        var alertA = await SeedAlertAsync(vehicleA.Id, Today, LoadCheckSeverity.Critical);
        var alertB = await SeedAlertAsync(vehicleB.Id, Today, LoadCheckSeverity.Critical, company: scenario.CompanyB);
        using var dispatcherA = await scenario.DispatcherOfAsync(scenario.CompanyA, "ana@empresa-a.mx");

        // The company header of a dispatcher is ignored.
        var list = await ReportScenario.ReadAsync<PagedResponse<AlertResponse>>(await scenario.Send(dispatcherA, HttpMethod.Get, "/api/alerts", scenario.CompanyB.Id));
        var review = await ReviewAsync(dispatcherA, scenario.CompanyB.Id, alertB, "Intento");
        var reopen = await scenario.Send(dispatcherA, HttpMethod.Put, $"/api/alerts/{alertB}/reopen", null);

        Assert.Equal([alertA], list.Items.Select(i => i.CheckId));
        Assert.Equal(HttpStatusCode.NotFound, review.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, reopen.StatusCode);
        Assert.Equal(AlertReviewStatus.Open, (await scenario.StoredCheckAsync(scenario.CompanyB.Id, alertB)).ReviewStatus);
    }

    [Fact]
    public async Task Superadmin_SeesOnlyTheSelectedCompany()
    {
        var vehicleA = await scenario.CreateVehicleAsync(scenario.CompanyA, "AAA-111");
        var vehicleB = await scenario.CreateVehicleAsync(scenario.CompanyB, "BBB-222");
        var alertA = await SeedAlertAsync(vehicleA.Id, Today, LoadCheckSeverity.Critical);
        var alertB = await SeedAlertAsync(vehicleB.Id, Today, LoadCheckSeverity.Critical, company: scenario.CompanyB);

        Assert.Equal([alertA], Ids(await ListAsync(scenario.CompanyA.Id, "")));
        Assert.Equal([alertB], Ids(await ListAsync(scenario.CompanyB.Id, "")));
    }

    [Fact]
    public async Task Access_WithoutCredentialsOrCompany_IsRejected()
    {
        using var anonymous = factory.CreateAnonymousClient();
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var checkId = await SeedAlertAsync(vehicle.Id, Today, LoadCheckSeverity.Critical);
        using var unlinked = factory.CreateDispatcherClient("kc-sin-empresa");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/alerts")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ReviewAsync(anonymous, null, checkId, "Motivo")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unlinked.GetAsync("/api/alerts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await scenario.Superadmin.GetAsync("/api/alerts")).StatusCode);
    }

    private Task<Guid> SeedAlertAsync(
        Guid vehicleId,
        DateOnly date,
        LoadCheckSeverity severity,
        bool reviewed = false,
        Api.Modules.ClientsAndAccess.Clients.ClientResponse? company = null) =>
        SeedAlertCoreAsync(company ?? scenario.CompanyA, vehicleId, date, severity, reviewed);

    private async Task<Guid> SeedAlertCoreAsync(
        Api.Modules.ClientsAndAccess.Clients.ClientResponse company,
        Guid vehicleId,
        DateOnly date,
        LoadCheckSeverity severity,
        bool reviewed)
    {
        var id = Guid.NewGuid();
        await scenario.SeedLoadAsync(company, vehicleId, date, checks: [SeedCheck.Alert(LoadControl.TankCapacity, severity, reviewed, id)]);
        return id;
    }

    private async Task<FuelLoadResponse> CaptureAsync(Guid vehicleId, DateOnly date, int odometer, string? ticketUuid) =>
        await ReportScenario.ReadAsync<FuelLoadResponse>(await scenario.Send(scenario.Superadmin, HttpMethod.Post, "/api/fuel-loads", scenario.CompanyA.Id, new
        {
            cardNumber = "QR0001",
            fuelStationId = scenario.StationId,
            loadDate = date,
            loadTime = "12:00",
            liters = 4m,
            pricePerLiter = 25m,
            odometer,
            ticketUuid,
            faceMatch = true,
            gpsOnStation = true,
            odometerPhoto = true,
        }));

    private Task<HttpResponseMessage> ReviewAsync(HttpClient client, Guid? companyId, Guid checkId, string? note, string? reason = "Justified") =>
        scenario.Send(client, HttpMethod.Put, $"/api/alerts/{checkId}/review", companyId, new { reason, note });

    private async Task<PagedResponse<AlertResponse>> ListAsync(Guid companyId, string query) =>
        await ReportScenario.ReadAsync<PagedResponse<AlertResponse>>(await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/alerts{query}", companyId));

    private static List<Guid> Ids(PagedResponse<AlertResponse> page) => [.. page.Items.Select(i => i.CheckId)];

    private sealed record ProblemResponse(Dictionary<string, string[]> Errors);
}