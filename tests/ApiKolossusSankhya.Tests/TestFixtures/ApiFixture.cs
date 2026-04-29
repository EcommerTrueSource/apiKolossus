using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace ApiKolossusSankhya.Tests.TestFixtures;

public sealed class ApiFixture : WebApplicationFactory<Program>, IDisposable
{
    public string TempRoot { get; }
    public string PastaProd { get; }
    public string PastaHmlg { get; }
    public string PastaStaging { get; }
    public const string Token = "token-de-teste-xyz";

    private bool _hmlgQuebrado;

    public ApiFixture()
    {
        TempRoot = Path.Combine(Path.GetTempPath(), $"kolossus-tests-{Guid.NewGuid():N}");
        PastaProd = Path.Combine(TempRoot, "prod");
        PastaHmlg = Path.Combine(TempRoot, "hmlg");
        PastaStaging = Path.Combine(TempRoot, "_staging");
        Directory.CreateDirectory(PastaProd);
        Directory.CreateDirectory(PastaHmlg);
        Directory.CreateDirectory(PastaStaging);
    }

    public ApiFixture ComHmlgQuebrado()
    {
        _hmlgQuebrado = true;
        return this;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var pastaHmlg = _hmlgQuebrado
                ? Path.Combine("/", "proc", "kolossus-hmlg-invalido-" + Guid.NewGuid().ToString("N"))
                : PastaHmlg;

            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Api:Token"] = Token,
                ["Api:Storage:DestinoPadrao"] = "PROD",
                ["Api:Storage:Destinos:PROD"] = PastaProd,
                ["Api:Storage:Destinos:HMLG"] = pastaHmlg,
                ["Api:Storage:MaxFileSizeMB"] = "1",
                ["Api:Storage:ExtensoesPermitidas:0"] = ".xml",
                ["Api:Storage:ExtensoesPermitidas:1"] = ".zip",
                ["Api:Storage:PastaIntermediaria"] = PastaStaging,
                ["Api:Storage:Zip:MaxArquivos"] = "1000",
                ["Api:Storage:Zip:MaxBytesDescompactados"] = (10L * 1024L * 1024L).ToString(),
                ["Api:Logging:Path"] = Path.Combine(TempRoot, "logs")
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(TempRoot))
        {
            try { Directory.Delete(TempRoot, recursive: true); } catch { /* best effort */ }
        }
    }
}
