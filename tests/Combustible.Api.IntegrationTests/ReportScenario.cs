using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads;
using Combustible.Api.Modules.StationsAndPrices.States;
using Combustible.Api.Modules.StationsAndPrices.Stations;
using Combustible.Api.Modules.VehicleReference.FuelTypes;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests;

/// <summary>Two companies, a station and a vehicle model, plus helpers that seed loads and checks directly for the report endpoints.</summary>
public sealed class ReportScenario(ApiFactory factory)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static readonly DateOnly Today = DateOnly.FromDateTime(MexicoTime.ToLocal(DateTimeOffset.UtcNow));

    public HttpClient Superadmin { get; private set; } = null!;

    public ClientResponse CompanyA { get; private set; } = null!;

    public ClientResponse CompanyB { get; private set; } = null!;

    public Guid StationId { get; private set; }

    private VehicleModelResponse model = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetImportedDataAsync();
        await factory.ResetClientDataAsync();
        Superadmin = factory.CreateClient();
        CompanyA = await ActivateAsync("empresa-a", "Empresa A");
        CompanyB = await ActivateAsync("empresa-b", "Empresa B");
        var stateId = await QueryAsync(db => db.Set<State>().Where(s => s.CveEnt == "22").Select(s => s.Id).SingleAsync());
        var station = await ReadAsync<FuelStationResponse>(await Send(Superadmin, HttpMethod.Post, "/api/fuel-stations", null, new { name = "ESTACION PRUEBA", stateId }));
        StationId = station.Id;
        model = await ReadAsync<VehicleModelResponse>(await Superadmin.PostAsJsonAsync("/api/vehicle-models", new
        {
            brand = "Nissan",
            model = "Versa",
            year = 2024,
            fuelTypeId = FuelType.MagnaId,
            combinedKmPerLiter = 15m,
            tankLiters = 41m,
        }));
        await SeedReferencePriceAsync();
        foreach (var company in new[] { CompanyA, CompanyB })
        {
            // A very long default distance keeps the amount cap out of the way of loads captured through the API.
            (await Superadmin.PutAsJsonAsync($"/api/clients/{company.Id}/settings", new { performanceTolerancePercent = 20m, priceTolerancePercent = 20m, defaultKmPerDay = 120m, splittingWindowHours = 2m, restrictedHoursStart = 0, restrictedHoursEnd = 0, capMarginPercent = 15m, defaultDistanceKm = 9999.99m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" }))
                .EnsureSuccessStatusCode();
        }
    }

    /// <summary>A dispatcher of the company: created through the API, so the client resolves it from CompanyUsers.</summary>
    public async Task<HttpClient> DispatcherOfAsync(ClientResponse company, string email)
    {
        (await Superadmin.PostAsJsonAsync($"/api/clients/{company.Id}/users", new { email, firstName = "Ana", lastName = "López" })).EnsureSuccessStatusCode();
        return factory.CreateDispatcherClient($"kc-{email}");
    }

    public async Task<VehicleResponse> CreateVehicleAsync(ClientResponse company, string plate, bool active = true)
    {
        var vehicle = await ReadAsync<VehicleResponse>(await Send(Superadmin, HttpMethod.Post, "/api/vehicles", company.Id, new { plate, vehicleModelId = model.Id }));
        if (!active)
        {
            (await Send(Superadmin, HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", company.Id, new { active = false })).EnsureSuccessStatusCode();
        }

        return vehicle;
    }

    public async Task<Guid> CreateDriverAsync(ClientResponse company, string name, Guid vehicleId, string? cardNumber = null)
    {
        var corporateId = $"corp-{Guid.NewGuid():N}";
        factory.CorporateDirectory.Users[company.ExternalId] = [new CorporateUser(corporateId, name, null)];
        if (cardNumber is not null)
        {
            factory.CorporateDirectory.Cards[company.ExternalId] = [new CorporateCard(corporateId, cardNumber)];
        }
        var driver = await ReadAsync<DriverResponse>(await Send(Superadmin, HttpMethod.Post, "/api/drivers", company.Id, new { corporateUserId = corporateId }));
        (await Send(Superadmin, HttpMethod.Put, $"/api/drivers/{driver.Id}/assignment", company.Id, new { vehicleId, cardNumber })).EnsureSuccessStatusCode();
        return driver.Id;
    }

    /// <summary>Saves a load straight into the database with the given checks (every other control is left out).</summary>
    public async Task<FuelLoad> SeedLoadAsync(
        ClientResponse company,
        Guid? vehicleId,
        DateOnly date,
        decimal amount = 500m,
        decimal liters = 20m,
        int? odometer = null,
        bool authorized = true,
        string? ticketUuid = null,
        TimeOnly? time = null,
        Guid? driverId = null,
        params SeedCheck[] checks)
    {
        var load = new FuelLoad
        {
            Id = Guid.NewGuid(),
            CompanyId = company.Id,
            VehicleId = vehicleId,
            DriverId = driverId,
            FuelStationId = StationId,
            LoadDate = date,
            LoadTime = time ?? new TimeOnly(12, 0),
            Amount = amount,
            Liters = liters,
            PricePerLiter = Math.Round(amount / liters, 3),
            Odometer = odometer,
            TicketUuid = ticketUuid,
            FaceMatch = true,
            GpsOnStation = true,
            OdometerPhoto = true,
            Authorization = authorized ? LoadAuthorization.Authorized : LoadAuthorization.Unauthorized,
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedBy = "seed",
        };
        await QueryAsync(async db =>
        {
            db.Add(load);
            foreach (var seed in checks)
            {
                var check = new LoadCheck
                {
                    Id = seed.Id ?? Guid.NewGuid(),
                    CompanyId = company.Id,
                    FuelLoadId = load.Id,
                    Control = seed.Control,
                    Result = seed.Result,
                    Severity = seed.Result == LoadCheckResult.Alert ? seed.Severity : null,
                    Reason = seed.Result == LoadCheckResult.NotEvaluated ? "Sin datos." : null,
                    Formula = "fórmula de prueba",
                    Values = seed.Values?.Select(v => new LoadCheckValue(v.Name, v.Value, "u", LoadCheckValueOrigin.Calculated)).ToList()
                        ?? [new LoadCheckValue("Valor", 1m, "u", LoadCheckValueOrigin.Calculated)],
                    CreatedAt = load.CreatedAt,
                };
                if (seed.Reviewed)
                {
                    check.MarkReviewed(AlertReviewReason.Justified, "Justificada por el cliente", "seed", DateTimeOffset.UtcNow);
                }

                db.Add(check);
            }

            await db.SaveChangesAsync();
            return 0;
        });
        return load;
    }

    public Task<LoadCheck> StoredCheckAsync(Guid companyId, Guid checkId) =>
        QueryForCompanyAsync(companyId, db => db.Set<LoadCheck>().AsNoTracking().SingleAsync(c => c.Id == checkId));

    public Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, Guid? companyId, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (companyId is { } id)
        {
            request.Headers.Add(CurrentCompany.HeaderName, id.ToString());
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return client.SendAsync(request);
    }

    public async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public async Task<T> QueryForCompanyAsync<T>(Guid companyId, Func<AppDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CompanyScope>().Use(companyId);
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), Json)!;
    }

    public static async Task<T> ReadAnyAsync<T>(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), Json)!;

    private async Task<ClientResponse> ActivateAsync(string externalId, string name)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany(externalId, name));
        return await ReadAsync<ClientResponse>(await Superadmin.PostAsJsonAsync("/api/clients", new { externalId }));
    }

    private Task SeedReferencePriceAsync() =>
        QueryAsync(async db =>
        {
            db.Add(new FuelPrice
            {
                Id = Guid.NewGuid(),
                FuelStationId = StationId,
                FuelTypeId = FuelType.MagnaId,
                Price = 25m,
                EffectiveAt = MexicoTime.EndOfDay(Today.AddDays(-400)),
            });
            await db.SaveChangesAsync();
            return 0;
        });
}

/// <summary>A check to seed on a load; <c>Severity</c> only applies to alerts.</summary>
public record SeedCheck(LoadControl Control, LoadCheckResult Result, LoadCheckSeverity? Severity = null, bool Reviewed = false, Guid? Id = null, (string Name, decimal Value)[]? Values = null)
{
    public static SeedCheck Alert(LoadControl control, LoadCheckSeverity severity, bool reviewed = false, Guid? id = null) =>
        new(control, LoadCheckResult.Alert, severity, reviewed, id);

    public static SeedCheck Passed(LoadControl control) => new(control, LoadCheckResult.Passed);
}