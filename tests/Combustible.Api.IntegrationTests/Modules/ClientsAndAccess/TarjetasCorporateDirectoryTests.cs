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

        // Stand-in for the corporate table, only with the columns the directory reads.
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE dbo.Customers (Id uniqueidentifier NOT NULL, Name varchar(250) NOT NULL, RFC varchar(20) NULL, Active bit NOT NULL)");
        try
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO dbo.Customers VALUES ({activeId}, 'Activa ', 'AAA010101AAA', 1), ({inactiveId}, 'Inactiva', NULL, 0)");

            var options = new DbContextOptionsBuilder<CorporateDbContext>().UseSqlServer(ApiFactory.ConnectionString).Options;
            await using var corporate = new CorporateDbContext(options);
            var companies = await new TarjetasCorporateDirectory(corporate).ListCompaniesAsync(CancellationToken.None);

            var company = Assert.Single(companies);
            Assert.Equal(activeId.ToString(), company.ExternalId);
            Assert.Equal("Activa", company.Name);
            Assert.Equal("AAA010101AAA", company.Rfc);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.Customers");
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