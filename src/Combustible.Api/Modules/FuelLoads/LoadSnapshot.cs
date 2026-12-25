using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Vehicles;

namespace Combustible.Api.Modules.FuelLoads;

/// <summary>
/// The client parameters and vehicle data a load was evaluated with. Every later re-evaluation of the load uses them, so
/// changing a parameter or a vehicle only affects the loads captured afterwards.
/// </summary>
public sealed record LoadSnapshot(CompanySettings Settings, VehicleSpecs? Vehicle);