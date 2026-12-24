using System.Data.Common;

using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.ClientsAndAccess;

[Collection(IntegrationCollection.Name)]
public class TarjetasCorporateDirectoryTests(ApiFactory factory)
{
    [Fact]
    public async Task ListCompanies_WithTransientSqlError_ThrowsUnavailable()
    {
        var options = new DbContextOptionsBuilder<CorporateDbContext>()
            .UseSqlServer(ApiFactory.ConnectionString)
            .AddInterceptors(new TransientFailureInterceptor())
            .Options;
        await using var corporate = new CorporateDbContext(options);

        await Assert.ThrowsAsync<CorporateDirectoryUnavailableException>(
            () => new TarjetasCorporateDirectory(corporate).ListCompaniesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ListCompanies_ReturnsOnlyActiveCustomers()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var activeId = Guid.NewGuid();
        var inactiveId = Guid.NewGuid();
        var mexico = Guid.NewGuid();

        // Stand-in for the corporate table, only with the columns the directory reads.
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE dbo.Customers (Id uniqueidentifier NOT NULL, Name varchar(250) NOT NULL, RFC varchar(20) NULL, Active bit NOT NULL, IdNationality uniqueidentifier NULL); " +
            "CREATE TABLE dbo.CatNationalities (Id uniqueidentifier NOT NULL, CountryCode varchar(10) NULL)");
        try
        {
            await db.Database.ExecuteSqlAsync($"INSERT INTO dbo.CatNationalities VALUES ({mexico}, 'MX')");
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO dbo.Customers VALUES ({activeId}, 'Activa ', 'AAA010101AAA', 1, {mexico}), ({inactiveId}, 'Inactiva', NULL, 0, NULL)");

            var options = new DbContextOptionsBuilder<CorporateDbContext>().UseSqlServer(ApiFactory.ConnectionString).Options;
            await using var corporate = new CorporateDbContext(options);
            var companies = await new TarjetasCorporateDirectory(corporate).ListCompaniesAsync(CancellationToken.None);

            var company = Assert.Single(companies);
            Assert.Equal(activeId.ToString(), company.ExternalId);
            Assert.Equal("Activa", company.Name);
            Assert.Equal("AAA010101AAA", company.Rfc);
            Assert.Equal("MX", company.CountryCode);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.Customers; DROP TABLE dbo.CatNationalities");
        }
    }

    [Fact]
    public async Task ListUsersAndCards_ReturnsOnlyActiveCompanyUsersAndCorporateCards()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var companyId = Guid.NewGuid();
        var otherCompanyId = Guid.NewGuid();
        var admin = Guid.NewGuid();
        var user = Guid.NewGuid();
        var inactive = Guid.NewGuid();
        var superadmin = Guid.NewGuid();
        var otherCompanyUser = Guid.NewGuid();
        var corporateCard = Guid.NewGuid();
        var otherUseCard = Guid.NewGuid();
        var inactiveCard = Guid.NewGuid();
        var otherCompanyCard = Guid.NewGuid();
        var adminRole = CorporateIds.AdministratorRoleId;
        var userRole = CorporateIds.UserRoleId;
        var saRole = Guid.Parse("87E86FC9-A77D-4B9D-AA7C-1A65C6AB55EE");
        var corporateUse = CorporateIds.CorporateCardUseId;
        var otherUse = Guid.NewGuid();

        // Stand-ins for the corporate tables, only with the columns the directory reads.
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE dbo.Users (Id uniqueidentifier NOT NULL, Name varchar(250) NOT NULL, Email varchar(250) NULL, Active bit NOT NULL, IdRol uniqueidentifier NOT NULL, IdCustomer uniqueidentifier NULL);
            CREATE TABLE dbo.Cards (Id uniqueidentifier NOT NULL, CardNumber varchar(16) NOT NULL, Active bit NOT NULL, IdCardUse uniqueidentifier NOT NULL);
            CREATE TABLE dbo.AssignedCards (Id uniqueidentifier NOT NULL, IdCard uniqueidentifier NOT NULL, IdUser uniqueidentifier NULL, Active bit NOT NULL);
            """);
        try
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO dbo.Users VALUES
                ({admin}, 'Admin ', 'admin@x.mx', 1, {adminRole}, {companyId}),
                ({user}, 'Usuario', NULL, 1, {userRole}, {companyId}),
                ({inactive}, 'Inactivo', NULL, 0, {userRole}, {companyId}),
                ({superadmin}, 'SA', NULL, 1, {saRole}, {companyId}),
                ({otherCompanyUser}, 'Otro', NULL, 1, {userRole}, {otherCompanyId});
                INSERT INTO dbo.Cards VALUES
                ({corporateCard}, 'QR0001', 1, {corporateUse}),
                ({otherUseCard}, 'QR0002', 1, {otherUse}),
                ({inactiveCard}, 'QR0003', 0, {corporateUse}),
                ({otherCompanyCard}, 'QR0004', 1, {corporateUse});
                INSERT INTO dbo.AssignedCards VALUES
                ({Guid.NewGuid()}, {corporateCard}, {user}, 1),
                ({Guid.NewGuid()}, {otherUseCard}, {user}, 1),
                ({Guid.NewGuid()}, {inactiveCard}, {user}, 1),
                ({Guid.NewGuid()}, {otherCompanyCard}, {otherCompanyUser}, 1)
                """);

            var options = new DbContextOptionsBuilder<CorporateDbContext>().UseSqlServer(ApiFactory.ConnectionString).Options;
            await using var corporate = new CorporateDbContext(options);
            var directory = new TarjetasCorporateDirectory(corporate);

            var users = await directory.ListUsersAsync(companyId.ToString(), CancellationToken.None);
            var cards = await directory.ListCardsAsync(companyId.ToString(), CancellationToken.None);

            Assert.Equal(new[] { admin.ToString(), user.ToString() }.Order(), users.Select(u => u.ExternalId).Order());
            Assert.Contains(users, u => u.Name == "Admin" && u.Email == "admin@x.mx");
            var card = Assert.Single(cards);
            Assert.Equal(user.ToString(), card.UserExternalId);
            Assert.Equal("QR0001", card.CardNumber);
            Assert.Empty(await directory.ListUsersAsync("not-a-guid", CancellationToken.None));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.AssignedCards; DROP TABLE dbo.Cards; DROP TABLE dbo.Users");
        }
    }

    // Same shape EF produces for a transient SqlException, which cannot be constructed in a test.
    private sealed class TransientFailureInterceptor : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Transient failure.", new FakeDbException());
    }

    private sealed class FakeDbException : DbException;
}