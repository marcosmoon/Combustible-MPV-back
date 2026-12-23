using System.Net;

using Combustible.Api.Modules.AuditLog;
using Combustible.Api.Modules.FuelLoads;
using Combustible.Api.Modules.FuelLoads.CaptureLoad;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.IntegrationTests.Modules.FuelLoads;

/// <summary>Release by hand of an unauthorized load.</summary>
public partial class FuelLoadsTests
{
    [Fact]
    public async Task Release_AuthorizesReconcilesKeepsThePreChecksAndIsLogged()
    {
        // A vehicle with a driver, so the reconciliation controls have what they need.
        var vehicle = await SetUpDriverWithVehicleAsync();
        var blockedBody = VehicleBody(vehicle.Id);
        blockedBody["loadDate"] = Today.AddDays(-2);
        blockedBody["odometer"] = 10_000;
        blockedBody["faceMatch"] = false;
        var blocked = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, blockedBody));
        var nextBody = VehicleBody(vehicle.Id);
        nextBody["loadDate"] = Today.AddDays(-1);
        nextBody["odometer"] = 10_100;
        var next = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, nextBody));
        Assert.Equal(LoadAuthorization.Unauthorized, blocked.Authorization);

        var response = await ReleaseAsync(companyA.Id, blocked.Id, "  Urgencia en carretera  ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var released = await ReadAsync<FuelLoadResponse>(response);
        Assert.Equal(LoadAuthorization.Authorized, released.Authorization);
        Assert.Equal("Urgencia en carretera", released.ReleaseReason);
        Assert.NotNull(released.ReleasedAt);
        Assert.NotNull(released.ReleasedBy);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(released, LoadControl.Identity).Result);
        Assert.All(released.Checks, c => Assert.NotEqual("Carga no autorizada.", c.Reason));
        var odometer = await StoredCheckAsync(next.Id, LoadControl.OdometerConsistency);
        Assert.Equal(10_000m, odometer.Values!.Single(v => v.Name == "Odómetro anterior").Value);
        var entry = await QueryForCompanyAsync(companyA.Id, db => db.Set<AuditEntry>().SingleAsync(e => e.EntityId == blocked.Id));
        Assert.Equal(AuditAction.Released, entry.Action);
        Assert.Contains("Urgencia en carretera", entry.After);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Release_WithoutReason_IsRejected(string reason)
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        var blocked = await CaptureBlockedAsync(vehicle.Id, "08:00", 10_000);

        var response = await ReleaseAsync(companyA.Id, blocked.Id, reason);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(LoadAuthorization.Unauthorized, (await StoredLoadAsync(blocked.Id)).Authorization);
    }

    [Fact]
    public async Task Release_OfAnAuthorizedLoadOrATooLongReason_IsRejected()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        var authorized = await CaptureCapAsync(vehicle.Id, Base, "08:00", 10_000, 20m);
        var blocked = await CaptureBlockedAsync(vehicle.Id, "14:00", 10_100);

        Assert.Equal(HttpStatusCode.BadRequest, (await ReleaseAsync(companyA.Id, authorized.Id, "Motivo")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ReleaseAsync(companyA.Id, blocked.Id, new string('a', 141))).StatusCode);
    }

    [Fact]
    public async Task Release_OfAnotherCompanysLoad_IsNotFound()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        var blocked = await CaptureBlockedAsync(vehicle.Id, "08:00", 10_000);

        var response = await ReleaseAsync(companyB.Id, blocked.Id, "Motivo");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(LoadAuthorization.Unauthorized, (await StoredLoadAsync(blocked.Id)).Authorization);
    }

    [Fact]
    public async Task Release_SurvivesAVehicleCorrection()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        var other = await CreateVehicleAsync(companyA.Id, "CAP-002");
        await UpdateVehicleAsync(other.Id, 80m, 11.5m, null);
        var blocked = await CaptureBlockedAsync(vehicle.Id, "08:00", 10_000);
        (await ReleaseAsync(companyA.Id, blocked.Id, "Motivo")).EnsureSuccessStatusCode();

        var corrected = await ReadAsync<FuelLoadResponse>(
            await SendAsync(HttpMethod.Put, $"/api/fuel-loads/{blocked.Id}/vehicle", companyA.Id, new { vehicleId = other.Id }));

        Assert.Equal(LoadAuthorization.Authorized, corrected.Authorization);
        Assert.All(corrected.Checks, c => Assert.NotEqual("Carga no autorizada.", c.Reason));
    }

    private async Task<FuelLoadResponse> CaptureBlockedAsync(Guid vehicleId, string time, int odometer)
    {
        var body = CapBody(vehicleId, Base, time, odometer, 20m);
        body["faceMatch"] = false;
        var load = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body));
        Assert.Equal(LoadAuthorization.Unauthorized, load.Authorization);
        return load;
    }

    private Task<HttpResponseMessage> ReleaseAsync(Guid companyId, Guid loadId, string reason) =>
        SendAsync(HttpMethod.Put, $"/api/fuel-loads/{loadId}/release", companyId, new { reason });
}