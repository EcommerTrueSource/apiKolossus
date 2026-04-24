using System.Net;
using System.Net.Http.Json;
using ApiKolossusSankhya.Tests.TestFixtures;
using Xunit;

namespace ApiKolossusSankhya.Tests;

public class HealthEndpointTests
{
    [Fact]
    public async Task Health_retorna_ok_sem_autorizacao()
    {
        using var fixture = new ApiFixture();
        using var client = fixture.CreateClient();

        var resp = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.NotNull(body);
        Assert.Equal("ok", body!.status);
        Assert.Equal("ok", body.destinos["PROD"]);
        Assert.Equal("ok", body.destinos["HMLG"]);
    }

    [Fact]
    public async Task Health_retorna_degraded_quando_destino_quebrado()
    {
        using var fixture = new ApiFixture().ComHmlgQuebrado();
        using var client = fixture.CreateClient();

        var resp = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.NotNull(body);
        Assert.Equal("degraded", body!.status);
        Assert.Equal("ok", body.destinos["PROD"]);
        Assert.StartsWith("erro:", body.destinos["HMLG"]);
    }

    private sealed record HealthResponse(string status, string versao, Dictionary<string, string> destinos);
}
