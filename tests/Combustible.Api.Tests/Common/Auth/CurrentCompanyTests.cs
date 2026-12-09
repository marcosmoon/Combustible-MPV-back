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

    private static Task<CurrentCompanyResolution> ResolveAsync(string? header)
    {
        // The connection is never opened: Missing and Malformed return before touching the database.
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=.;Database=NeverOpened")
            .Options;
        using var db = new AppDbContext(options);

        var httpContext = new DefaultHttpContext();
        if (header is not null)
        {
            httpContext.Request.Headers[CurrentCompany.HeaderName] = header;
        }

        var currentCompany = new CurrentCompany(db, new HttpContextAccessor { HttpContext = httpContext });
        return currentCompany.ResolveAsync(CancellationToken.None);
    }
}