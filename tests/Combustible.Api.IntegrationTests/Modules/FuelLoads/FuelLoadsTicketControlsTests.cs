using System.Net;
using System.Net.Http.Json;

using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.FuelLoads;
using Combustible.Api.Modules.FuelLoads.CaptureLoad;
using Combustible.Api.Modules.FuelLoads.TicketControls;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Combustible.Api.IntegrationTests.Modules.FuelLoads;

/// <summary>The ticket controls (duplicate, amount, deadline), attaching a ticket after the load and the deadline sweep.</summary>
public partial class FuelLoadsTests
{
    private const string TicketUuid = "3fa85f64-5717-4562-b3fc-2c963f66afa6";
    private static readonly DateOnly Yesterday = Today.AddDays(-1);
    private static readonly DateOnly LongAgo = Today.AddDays(-20);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task Ticket_CaptureWithoutTicketInsideTheDeadline_IsPendingAndTheOthersAreNotEvaluated()
    {
        var load = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 868.36m, null);

        Assert.False(load.HasTicket);
        foreach (var control in new[] { LoadControl.TicketDuplicate, LoadControl.TicketAmount })
        {
            var check = ControlOf(load, control);
            Assert.Equal(LoadCheckResult.NotEvaluated, check.Result);
            Assert.Equal("La carga no tiene ticket.", check.Reason);
        }

        var deadline = ControlOf(load, LoadControl.TicketDeadline);
        Assert.Equal(LoadCheckResult.NotEvaluated, deadline.Result);
        Assert.Equal($"Pendiente de comprobar. Vence el {Yesterday.AddDays(5):dd/MM/yyyy}.", deadline.Reason);
    }

    [Fact]
    public async Task Ticket_CaptureWithoutTicketPastTheDeadline_IsAMediumAlert()
    {
        var load = await CaptureTicketLoadAsync(companyA.Id, LongAgo, 868.36m, null);

        var deadline = ControlOf(load, LoadControl.TicketDeadline);
        Assert.Equal(LoadCheckResult.Alert, deadline.Result);
        Assert.Equal(LoadCheckSeverity.Medium, deadline.Severity);
        Assert.Null(deadline.Reason);
        Assert.Equal("Venció el plazo de comprobación (5 días)", deadline.Formula);
        Assert.Equal(LoadCheckResult.Alert, load.Evaluation);
        Assert.Contains(ListedIds(await ListAsync(companyA.Id, "?onlyAlerts=true")), id => id == load.Id);
    }

    [Fact]
    public async Task Ticket_CaptureWithTicket_PassesTheThreeControlsEvenWhenOld()
    {
        var load = await CaptureTicketLoadAsync(companyA.Id, LongAgo, 868.36m, TicketUuid);

        Assert.True(load.HasTicket);
        Assert.Equal(TicketUuid.ToUpperInvariant(), load.TicketUuid);
        foreach (var control in new[] { LoadControl.TicketDuplicate, LoadControl.TicketAmount, LoadControl.TicketDeadline })
        {
            Assert.Equal(LoadCheckResult.Passed, ControlOf(load, control).Result);
        }

        Assert.Equal(14, load.Checks.Count);
    }

    [Theory]
    [InlineData(868.36, LoadCheckResult.Passed, 0)]
    [InlineData(875.00, LoadCheckResult.Passed, 0.76)]
    [InlineData(880.00, LoadCheckResult.Alert, 1.34)]
    public async Task Ticket_AmountTolerance_FollowsTheWorkedExamples(double ticketAmount, LoadCheckResult expected, double difference)
    {
        var load = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 868.36m, TicketUuid, (decimal)ticketAmount);

        var check = ControlOf(load, LoadControl.TicketAmount);
        Assert.Equal(expected, check.Result);
        Assert.Equal(Math.Round((decimal)difference, 2), check.Values.Single(v => v.Name == "Diferencia").Value);
        Assert.Equal(1m, check.Values.Single(v => v.Name == "Tolerancia").Value);
    }

    [Fact]
    public async Task Ticket_AmountToleranceFromTheSettings_IsUsedAtTheBoundary()
    {
        await UpdateTicketSettingsAsync(companyA.Id, deadlineDays: 5, tolerance: 2m);

        var inside = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 100m, TicketUuid, 102m);
        var outside = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 100m, Guid.NewGuid().ToString(), 102.01m);

        Assert.Equal(LoadCheckResult.Passed, ControlOf(inside, LoadControl.TicketAmount).Result);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(outside, LoadControl.TicketAmount).Result);
        Assert.Equal(LoadCheckSeverity.Medium, ControlOf(outside, LoadControl.TicketAmount).Severity);
    }

    [Fact]
    public async Task Ticket_DeadlineFromTheSettings_MovesTheDueDate()
    {
        await UpdateTicketSettingsAsync(companyA.Id, deadlineDays: 1, tolerance: 1m);

        var pending = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 100m, null);
        var overdue = await CaptureTicketLoadAsync(companyA.Id, Today.AddDays(-2), 100m, null);

        Assert.Equal(LoadCheckResult.NotEvaluated, ControlOf(pending, LoadControl.TicketDeadline).Result);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(overdue, LoadControl.TicketDeadline).Result);
    }

    [Fact]
    public async Task Ticket_DuplicateUuid_FlagsBothLoadsEvenOnAnotherVehicleAndCase()
    {
        var first = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 500m, TicketUuid);
        Assert.Equal(LoadCheckResult.Passed, ControlOf(first, LoadControl.TicketDuplicate).Result);

        var second = await CaptureTicketLoadAsync(companyA.Id, Today.AddDays(-2), 300m, TicketUuid.ToUpperInvariant(), card: "QR0002");

        var duplicate = ControlOf(second, LoadControl.TicketDuplicate);
        Assert.Equal(LoadCheckResult.Alert, duplicate.Result);
        Assert.Equal(LoadCheckSeverity.Critical, duplicate.Severity);
        Assert.Equal(2m, duplicate.Values.Single().Value);
        var older = await StoredCheckAsync(companyA.Id, first.Id, LoadControl.TicketDuplicate);
        Assert.Equal(LoadCheckResult.Alert, older.Result);
        Assert.Equal(LoadCheckSeverity.Critical, older.Severity);
        Assert.Null(older.Reason);

        var third = await CaptureTicketLoadAsync(companyA.Id, Today.AddDays(-3), 300m, TicketUuid, card: "QR0003");

        Assert.Equal(3m, ControlOf(third, LoadControl.TicketDuplicate).Values.Single().Value);
        Assert.Equal(3m, (await StoredCheckAsync(companyA.Id, first.Id, LoadControl.TicketDuplicate)).Values!.Single().Value);
    }

    [Fact]
    public async Task Ticket_DuplicateUuidInAnotherCompany_IsNotADuplicate()
    {
        var ofA = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 500m, TicketUuid);

        var ofB = await CaptureTicketLoadAsync(companyB.Id, Yesterday, 500m, TicketUuid);

        Assert.Equal(LoadCheckResult.Passed, ControlOf(ofB, LoadControl.TicketDuplicate).Result);
        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(companyA.Id, ofA.Id, LoadControl.TicketDuplicate)).Result);
    }

    [Fact]
    public async Task Ticket_UnauthorizedLoad_HasTheThreeControlsNotEvaluatedAndIsOutsideTheDuplicates()
    {
        var unauthorized = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 500m, TicketUuid, faceMatch: false);

        Assert.Equal(LoadAuthorization.Unauthorized, unauthorized.Authorization);
        foreach (var control in LoadCheckRules.TicketControls)
        {
            var check = ControlOf(unauthorized, control);
            Assert.Equal(LoadCheckResult.NotEvaluated, check.Result);
            Assert.Equal("Carga no autorizada.", check.Reason);
        }

        var authorized = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 500m, TicketUuid, card: "QR0002");

        Assert.Equal(LoadCheckResult.Passed, ControlOf(authorized, LoadControl.TicketDuplicate).Result);
        Assert.Equal(LoadCheckResult.NotEvaluated, (await StoredCheckAsync(companyA.Id, unauthorized.Id, LoadControl.TicketDuplicate)).Result);
    }

    [Fact]
    public async Task Ticket_Preview_ShowsTheDuplicateButSavesNothingAndKeepsTheOlderLoad()
    {
        var older = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 500m, TicketUuid);
        var checksBefore = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().CountAsync());

        var preview = await ReadAsync<FuelLoadResponse>(await SendAsync(
            HttpMethod.Post,
            "/api/fuel-loads/preview",
            companyA.Id,
            TicketBody("QR0002", Yesterday, 500m, TicketUuid, null)));

        Assert.Equal(LoadCheckResult.Alert, ControlOf(preview, LoadControl.TicketDuplicate).Result);
        Assert.Equal(1, await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().CountAsync()));
        Assert.Equal(checksBefore, await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().CountAsync()));
        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(companyA.Id, older.Id, LoadControl.TicketDuplicate)).Result);
    }

    [Fact]
    public async Task Attach_ToALoadWithoutTicket_SavesItAndFlipsTheDeadlineFromAlertToPassed()
    {
        var load = await CaptureTicketLoadAsync(companyA.Id, LongAgo, 868.36m, null);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(load, LoadControl.TicketDeadline).Result);

        var response = await AttachAsync(load.Id, companyA.Id, new { ticketUuid = $" {TicketUuid} " });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var attached = await ReadAsync<FuelLoadResponse>(response);
        Assert.Equal(load.Id, attached.Id);
        Assert.True(attached.HasTicket);
        Assert.Equal(TicketUuid.ToUpperInvariant(), attached.TicketUuid);
        Assert.Equal(868.36m, attached.TicketAmount);
        Assert.Equal(14, attached.Checks.Count);
        foreach (var control in LoadCheckRules.TicketControls)
        {
            var check = ControlOf(attached, control);
            Assert.Equal(LoadCheckResult.Passed, check.Result);
            Assert.Null(check.Reason);
            Assert.Null(check.Severity);
        }

        var stored = await StoredLoadForAsync(companyA.Id, load.Id);
        Assert.Equal((TicketUuid.ToUpperInvariant(), 868.36m), (stored.TicketUuid, stored.TicketAmount));
        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(companyA.Id, load.Id, LoadControl.TicketDeadline)).Result);
    }

    [Fact]
    public async Task Attach_WithADifferentAmount_AlertsTheAmountControl()
    {
        var load = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 868.36m, null);

        var attached = await ReadAsync<FuelLoadResponse>(await AttachAsync(load.Id, companyA.Id, new { ticketUuid = TicketUuid, ticketAmount = 880m }));

        Assert.Equal(880m, attached.TicketAmount);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(attached, LoadControl.TicketAmount).Result);
        Assert.Equal(LoadCheckResult.Passed, ControlOf(attached, LoadControl.TicketDeadline).Result);
    }

    [Fact]
    public async Task Attach_WithAUuidOfAnotherLoad_FlagsBothLoads()
    {
        var existing = await CaptureTicketLoadAsync(companyA.Id, Today.AddDays(-3), 500m, TicketUuid);
        var load = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 300m, null, card: "QR0002");

        var attached = await ReadAsync<FuelLoadResponse>(await AttachAsync(load.Id, companyA.Id, new { ticketUuid = TicketUuid }));

        Assert.Equal(LoadCheckResult.Alert, ControlOf(attached, LoadControl.TicketDuplicate).Result);
        Assert.Equal(LoadCheckResult.Alert, (await StoredCheckAsync(companyA.Id, existing.Id, LoadControl.TicketDuplicate)).Result);
    }

    [Fact]
    public async Task Attach_ToAnUnauthorizedLoad_SavesTheTicketAndKeepsTheChecksNotEvaluated()
    {
        var load = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 500m, null, faceMatch: false);

        var attached = await ReadAsync<FuelLoadResponse>(await AttachAsync(load.Id, companyA.Id, new { ticketUuid = TicketUuid }));

        Assert.True(attached.HasTicket);
        foreach (var control in LoadCheckRules.TicketControls)
        {
            Assert.Equal("Carga no autorizada.", ControlOf(attached, control).Reason);
        }
    }

    [Fact]
    public async Task Attach_ToALoadThatAlreadyHasATicket_ReturnsAFieldErrorAndKeepsIt()
    {
        var load = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 500m, TicketUuid);

        var response = await AttachAsync(load.Id, companyA.Id, new { ticketUuid = Guid.NewGuid().ToString() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadAsync<ProblemResponse>(response, ensureSuccess: false);
        Assert.Equal("La carga ya tiene ticket.", Assert.Single(problem.Errors["ticketUuid"]));
        Assert.Equal(TicketUuid.ToUpperInvariant(), (await StoredLoadForAsync(companyA.Id, load.Id)).TicketUuid);
    }

    [Theory]
    [InlineData(null, null, "ticketUuid", "El UUID del CFDI es obligatorio.")]
    [InlineData("   ", null, "ticketUuid", "El UUID del CFDI es obligatorio.")]
    [InlineData("not-a-uuid", null, "ticketUuid", "El UUID del CFDI no tiene un formato válido.")]
    [InlineData(TicketUuid, 0.0, "ticketAmount", "El monto del CFDI debe ser mayor que cero.")]
    [InlineData(TicketUuid, 100_000_000.0, "ticketAmount", "El monto del CFDI no puede exceder 99,999,999.99.")]
    public async Task Attach_WithInvalidData_ReturnsFieldErrorsAndSavesNothing(string? uuid, double? amount, string field, string message)
    {
        var load = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 500m, null);

        var response = await AttachAsync(load.Id, companyA.Id, new { ticketUuid = uuid, ticketAmount = (decimal?)amount });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadAsync<ProblemResponse>(response, ensureSuccess: false);
        Assert.Equal(message, Assert.Single(problem.Errors[field]));
        Assert.Null((await StoredLoadForAsync(companyA.Id, load.Id)).TicketUuid);
    }

    [Fact]
    public async Task Attach_ToAnUnknownLoad_ReturnsNotFound()
    {
        var response = await AttachAsync(Guid.NewGuid(), companyA.Id, new { ticketUuid = TicketUuid });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Attach_ToALoadOfAnotherCompany_ReturnsNotFoundAndChangesNothing()
    {
        var ofA = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 500m, null);

        var response = await AttachAsync(ofA.Id, companyB.Id, new { ticketUuid = TicketUuid });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null((await StoredLoadForAsync(companyA.Id, ofA.Id)).TicketUuid);
        Assert.Equal(LoadCheckResult.NotEvaluated, (await StoredCheckAsync(companyA.Id, ofA.Id, LoadControl.TicketDeadline)).Result);
    }

    [Fact]
    public async Task Attach_AsADispatcher_UsesItsOwnCompany()
    {
        (await superadmin.PostAsJsonAsync(
            $"/api/clients/{companyA.Id}/users",
            new { email = "ana@empresa-a.mx", firstName = "Ana", lastName = "López" })).EnsureSuccessStatusCode();
        var load = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 500m, null);
        var dispatcher = factory.CreateDispatcherClient("kc-ana@empresa-a.mx");

        var response = await dispatcher.PutAsJsonAsync($"/api/fuel-loads/{load.Id}/ticket", new { ticketUuid = TicketUuid });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await ReadAsync<FuelLoadResponse>(response)).HasTicket);
    }

    [Fact]
    public async Task Attach_WithoutACompany_IsRejected()
    {
        var load = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 500m, null);

        var response = await AttachAsync(load.Id, null, new { ticketUuid = TicketUuid });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Sweep_TurnsOverdueLoadsIntoAnAlertAndIsIdempotent()
    {
        var overdue = await CaptureTicketLoadAsync(companyA.Id, Today.AddDays(-3), 500m, null);
        var overdueOfB = await CaptureTicketLoadAsync(companyB.Id, Today.AddDays(-3), 500m, null);
        var withTicket = await CaptureTicketLoadAsync(companyA.Id, Today.AddDays(-3), 500m, TicketUuid, card: "QR0002");
        var unauthorized = await CaptureTicketLoadAsync(companyA.Id, Today.AddDays(-3), 500m, null, faceMatch: false, card: "QR0003");
        Assert.Equal(LoadCheckResult.NotEvaluated, ControlOf(overdue, LoadControl.TicketDeadline).Result);
        var sweeper = SweeperAt(Today.AddDays(3));

        var first = await sweeper.SweepAsync(CancellationToken.None);
        var second = await sweeper.SweepAsync(CancellationToken.None);

        Assert.Equal(2, first);
        Assert.Equal(0, second);
        foreach (var (company, load) in new[] { (companyA.Id, overdue.Id), (companyB.Id, overdueOfB.Id) })
        {
            var check = await StoredCheckAsync(company, load, LoadControl.TicketDeadline);
            Assert.Equal(LoadCheckResult.Alert, check.Result);
            Assert.Equal(LoadCheckSeverity.Medium, check.Severity);
            Assert.Null(check.Reason);
            Assert.Equal("Venció el plazo de comprobación (5 días)", check.Formula);
            Assert.Equal(1m, check.Values!.Single(v => v.Name == "Días de atraso").Value);
        }

        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(companyA.Id, withTicket.Id, LoadControl.TicketDeadline)).Result);
        Assert.Equal("Carga no autorizada.", (await StoredCheckAsync(companyA.Id, unauthorized.Id, LoadControl.TicketDeadline)).Reason);
    }

    [Fact]
    public async Task Sweep_ItDoesNotTouchLoadsInsideTheirDeadline()
    {
        var load = await CaptureTicketLoadAsync(companyA.Id, Yesterday, 500m, null);

        var alerted = await SweeperAt(Yesterday.AddDays(5)).SweepAsync(CancellationToken.None);

        Assert.Equal(0, alerted);
        Assert.Equal(LoadCheckResult.NotEvaluated, (await StoredCheckAsync(companyA.Id, load.Id, LoadControl.TicketDeadline)).Result);
        Assert.Equal(1, await SweeperAt(Yesterday.AddDays(6)).SweepAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Sweep_UsesTheDeadlineOfEachCompany()
    {
        await UpdateTicketSettingsAsync(companyB.Id, deadlineDays: 30, tolerance: 1m);
        var ofA = await CaptureTicketLoadAsync(companyA.Id, Today.AddDays(-3), 500m, null);
        var ofB = await CaptureTicketLoadAsync(companyB.Id, Today.AddDays(-3), 500m, null);

        await SweeperAt(Today.AddDays(10)).SweepAsync(CancellationToken.None);

        Assert.Equal(LoadCheckResult.Alert, (await StoredCheckAsync(companyA.Id, ofA.Id, LoadControl.TicketDeadline)).Result);
        Assert.Equal(LoadCheckResult.NotEvaluated, (await StoredCheckAsync(companyB.Id, ofB.Id, LoadControl.TicketDeadline)).Result);
    }

    [Fact]
    public async Task Sweep_ThenAttach_FlipsTheAlertBackToPassed()
    {
        var load = await CaptureTicketLoadAsync(companyA.Id, Today.AddDays(-3), 500m, null);
        await SweeperAt(Today.AddDays(10)).SweepAsync(CancellationToken.None);
        Assert.Equal(LoadCheckResult.Alert, (await StoredCheckAsync(companyA.Id, load.Id, LoadControl.TicketDeadline)).Result);

        var attached = await ReadAsync<FuelLoadResponse>(await AttachAsync(load.Id, companyA.Id, new { ticketUuid = TicketUuid }));

        Assert.Equal(LoadCheckResult.Passed, ControlOf(attached, LoadControl.TicketDeadline).Result);
    }

    [Fact]
    public async Task Sweep_FromTheRegisteredService_UsesTheSystemClockAndTheDeadlineOfTheCapture()
    {
        var load = await CaptureTicketLoadAsync(companyA.Id, Today.AddDays(-3), 500m, null);
        Assert.Equal(LoadCheckResult.NotEvaluated, ControlOf(load, LoadControl.TicketDeadline).Result);
        await UpdateTicketSettingsAsync(companyA.Id, deadlineDays: 1, tolerance: 1m);
        var sweeper = factory.Services.GetRequiredService<TicketDeadlineSweeper>();

        // Shortening the deadline later does not alert a load captured with the longer one.
        Assert.Equal(0, await sweeper.SweepAsync(CancellationToken.None));

        // It still alerts once its own five days are over.
        Assert.Equal(1, await SweeperAt(Today.AddDays(3)).SweepAsync(CancellationToken.None));
        Assert.Equal(LoadCheckResult.Alert, (await StoredCheckAsync(companyA.Id, load.Id, LoadControl.TicketDeadline)).Result);
    }

    private TicketDeadlineSweeper SweeperAt(DateOnly today) => new(
        factory.Services.GetRequiredService<IServiceScopeFactory>(),
        new FixedTimeProvider(new DateTimeOffset(today.ToDateTime(new TimeOnly(18, 0)), TimeSpan.Zero)),
        NullLogger<TicketDeadlineSweeper>.Instance);

    private static IEnumerable<Guid> ListedIds(Combustible.Api.Common.Paging.PagedResponse<FuelLoadResponse> page) => page.Items.Select(i => i.Id);

    private Task<HttpResponseMessage> AttachAsync(Guid loadId, Guid? companyId, object body) =>
        SendAsync(HttpMethod.Put, $"/api/fuel-loads/{loadId}/ticket", companyId, body);

    /// <summary>Card-only capture: no vehicle, so the amount cap and the sequence controls stay out of the way of the ticket controls.</summary>
    private async Task<FuelLoadResponse> CaptureTicketLoadAsync(
        Guid companyId,
        DateOnly day,
        decimal amount,
        string? uuid,
        decimal? ticketAmount = null,
        bool faceMatch = true,
        string card = "QR0001")
    {
        var body = TicketBody(card, day, amount, uuid, ticketAmount);
        body["faceMatch"] = faceMatch;
        var response = await SendAsync(HttpMethod.Post, "/api/fuel-loads", companyId, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<FuelLoadResponse>(response);
    }

    private Dictionary<string, object?> TicketBody(string card, DateOnly day, decimal amount, string? uuid, decimal? ticketAmount) => new()
    {
        ["cardNumber"] = card,
        ["fuelStationId"] = station.Id,
        ["loadDate"] = day,
        ["loadTime"] = Noon,
        ["odometer"] = OdometerOf(day),
        ["amount"] = amount,
        ["pricePerLiter"] = 25m,
        ["ticketUuid"] = uuid,
        ["ticketAmount"] = ticketAmount,
    };

    private async Task<LoadCheck> StoredCheckAsync(Guid companyId, Guid loadId, LoadControl control) =>
        await QueryForCompanyAsync(
            companyId,
            db => db.Set<LoadCheck>().AsNoTracking().SingleAsync(c => c.FuelLoadId == loadId && c.Control == control));

    private async Task<FuelLoad> StoredLoadForAsync(Guid companyId, Guid loadId) =>
        await QueryForCompanyAsync(companyId, db => db.Set<FuelLoad>().AsNoTracking().SingleAsync(l => l.Id == loadId));

    private async Task UpdateTicketSettingsAsync(Guid clientId, int deadlineDays, decimal tolerance) =>
        (await superadmin.PutAsJsonAsync(
            $"/api/clients/{clientId}/settings",
            new
            {
                performanceTolerancePercent = 20m,
                priceTolerancePercent = 5m,
                defaultKmPerDay = 120m,
                splittingWindowHours = 2m,
                restrictedHoursStart = 0,
                restrictedHoursEnd = 0,
                capMarginPercent = 15m,
                defaultDistanceKm = 9999.99m,
                ticketDeadlineDays = deadlineDays,
                ticketAmountTolerancePercent = tolerance,
                identityMode = "Blocking",
                amountCapMode = "Blocking",
                gpsMode = "Informative",
                odometerPhotoMode = "Informative",
            })).EnsureSuccessStatusCode();
}