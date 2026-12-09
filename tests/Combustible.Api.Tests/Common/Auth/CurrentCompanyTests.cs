using System.Security.Claims;

using Combustible.Api.Common.Auth;
using Combustible.Api.Data;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Tests.Common.Auth;

public class CurrentCompanyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ResolveAsync_WithoutTheHeader_ReturnsMissing(string? header)
    {
        var resolution = await ResolveAsync(header);

        Assert.Equal(CurrentCompanyStatus.Missing, resolution.Status);
    }

    [Theory]
    [InlineData("no-es-un-guid")]
    [InlineData("1234")]
    public async Task ResolveAsync_WithAMalformedHeader_ReturnsMalformed(string header)
    {
        var resolution = await ResolveAsync(header);

        Assert.Equal(CurrentCompanyStatus.Malformed, resolution.Status);
    }

    [Fact]
    public async Task ResolveAsync_ForAUserWithoutAFuelRole_ReturnsNotLinked()
    {
        var resolution = await ResolveAsync(Guid.NewGuid().ToString(), role: null);

        Assert.Equal(CurrentCompanyStatus.NotLinked, resolution.Status);
    }

    [Fact]
    public async Task ResolveAsync_ForADispatcherWithoutSubject_ReturnsNotLinked()
    {
        var resolution = await ResolveAsync(Guid.NewGuid().ToString(), Roles.Dispatcher);

        Assert.Equal(CurrentCompanyStatus.NotLinked, resolution.Status);
    }

    private static Task<CurrentCompanyResolution> ResolveAsync(string? header, string? role = Roles.Superadmin)
    {
        // The connection is never opened: these cases return before touching the database.
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=.;Database=NeverOpened")
            .Options;
        using var db = new AppDbContext(options, new CompanyScope());

        var claims = role is null ? [] : new[] { new Claim(ClaimTypes.Role, role) };
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")),
        };
        if (header is not null)
        {
            httpContext.Request.Headers[CurrentCompany.HeaderName] = header;
        }

        var currentCompany = new CurrentCompany(db, new HttpContextAccessor { HttpContext = httpContext });
        return currentCompany.ResolveAsync(CancellationToken.None);
    }
}