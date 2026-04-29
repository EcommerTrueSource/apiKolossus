using ApiKolossusSankhya.Auth;
using ApiKolossusSankhya.Config;
using ApiKolossusSankhya.Endpoints;
using ApiKolossusSankhya.Services;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseWindowsService(o => o.ServiceName = "ApiKolossus");

var logPath = builder.Configuration.GetValue<string>("Api:Logging:Path") ?? "./logs";
Directory.CreateDirectory(logPath);

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(
        formatter: new Serilog.Formatting.Json.JsonFormatter(renderMessage: true),
        path: Path.Combine(logPath, "api-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 30,
        fileSizeLimitBytes: 50L * 1024L * 1024L,
        rollOnFileSizeLimit: true)
    .CreateLogger();

builder.Host.UseSerilog();

builder.Services.Configure<ApiOptions>(builder.Configuration.GetSection(ApiOptions.SectionName));
builder.Services.AddSingleton<NomeadorArquivo>();
builder.Services.AddSingleton<ArmazenamentoArquivos>();
builder.Services.AddSingleton<ProcessadorZip>();

var maxMb = builder.Configuration.GetValue<int>("Api:Storage:MaxFileSizeMB", 500);
var maxBytes = (long)maxMb * 1024L * 1024L;
var maxBytesComFolga = maxBytes + 1024L * 1024L;

builder.WebHost.ConfigureKestrel(o =>
{
    o.Limits.MaxRequestBodySize = maxBytesComFolga;
});
builder.Services.Configure<FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = maxBytesComFolga;
    o.ValueLengthLimit = int.MaxValue;
});

var app = builder.Build();

// Startup validation: token presente + pelo menos um destino gravavel
try
{
    var opts = app.Services.GetRequiredService<IOptions<ApiOptions>>().Value;
    if (string.IsNullOrWhiteSpace(opts.Token))
    {
        Log.Fatal("Api:Token nao configurado. Abortando startup.");
        Environment.Exit(2);
    }
    if (opts.Storage.Destinos.Count == 0)
    {
        Log.Fatal("Nenhum destino configurado em Api:Storage:Destinos. Abortando startup.");
        Environment.Exit(3);
    }
    if (string.IsNullOrWhiteSpace(opts.Storage.PastaIntermediaria))
    {
        Log.Fatal("Api:Storage:PastaIntermediaria nao configurado. Abortando startup.");
        Environment.Exit(6);
    }
    if (opts.Storage.Zip.MaxArquivos <= 0 || opts.Storage.Zip.MaxBytesDescompactados <= 0)
    {
        Log.Fatal("Api:Storage:Zip limites devem ser maiores que zero. Abortando startup.");
        Environment.Exit(7);
    }

    var stagingNorm = Path.GetFullPath(opts.Storage.PastaIntermediaria);
    foreach (var (chave, pasta) in opts.Storage.Destinos)
    {
        var destNorm = Path.GetFullPath(pasta);
        if (string.Equals(stagingNorm, destNorm, StringComparison.Ordinal))
        {
            Log.Fatal("PastaIntermediaria nao pode coincidir com destino {Chave}: {Pasta}", chave, pasta);
            Environment.Exit(8);
        }
    }

    try
    {
        Directory.CreateDirectory(opts.Storage.PastaIntermediaria);
        var sonda = Path.Combine(opts.Storage.PastaIntermediaria, $".healthcheck-{Guid.NewGuid():N}");
        File.WriteAllBytes(sonda, Array.Empty<byte>());
        File.Delete(sonda);
    }
    catch (Exception stagingEx)
    {
        Log.Fatal(stagingEx, "PastaIntermediaria {Pasta} nao gravavel.", opts.Storage.PastaIntermediaria);
        Environment.Exit(9);
    }

    var armaz = app.Services.GetRequiredService<ArmazenamentoArquivos>();
    var saude = armaz.VerificarSaudeDestinos();
    var ok = saude.Where(kv => kv.Value == "ok").Select(kv => kv.Key).ToList();
    var falhos = saude.Where(kv => kv.Value != "ok").ToList();
    foreach (var f in falhos) Log.Warning("Destino {Chave} falhou health check: {Motivo}", f.Key, f.Value);
    if (ok.Count == 0)
    {
        Log.Fatal("Nenhum destino passou no health check. Abortando startup.");
        Environment.Exit(4);
    }
    Log.Information("Startup OK. Destinos validos: {Destinos}. Porta Kestrel herdada de ASPNETCORE_URLS.", string.Join(",", ok));
}
catch (Exception ex)
{
    Log.Fatal(ex, "Falha na validacao de startup.");
    Environment.Exit(5);
}

app.UseSerilogRequestLogging(opts =>
{
    opts.EnrichDiagnosticContext = (diag, ctx) =>
    {
        diag.Set("RemoteIp", ctx.Connection.RemoteIpAddress?.ToString());
        diag.Set("UserAgent", ctx.Request.Headers.UserAgent.ToString());
    };
});
app.UseBearerToken();
app.MapHealth();
app.MapUpload();

app.Run();

public partial class Program { }
