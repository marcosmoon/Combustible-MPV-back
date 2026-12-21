using System.Net;
using System.Text;

using Combustible.Api.Modules.Fleet.RouteProvider;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Combustible.Api.Tests.Modules.Fleet;

public class GoogleRouteProviderTests
{
    [Fact]
    public async Task Compute_WithAnUnexpectedResponse_ReportsTheProviderAsUnavailable()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [GoogleRouteProvider.ApiKeySetting] = "test" })
            .Build();
        var provider = new GoogleRouteProvider(
            new HttpClient(new StubHandler("{\"routes\":[{}]}")), configuration, NullLogger<GoogleRouteProvider>.Instance);

        var error = await Assert.ThrowsAsync<RouteProviderException>(
            () => provider.ComputeAsync([new GeoPoint(19, -99), new GeoPoint(20, -98)], false, CancellationToken.None));

        Assert.Equal(GoogleRouteProvider.UnavailableMessage, error.Message);
    }

    private sealed class StubHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
    }
}