using ApiKolossusSankhya.Auth;
using ApiKolossusSankhya.Config;
using ApiKolossusSankhya.Endpoints;
using ApiKolossusSankhya.Services;
using Microsoft.AspNetCore.Http.Features;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ApiOptions>(builder.Configuration.GetSection(ApiOptions.SectionName));
builder.Services.AddSingleton<NomeadorArquivo>();
builder.Services.AddSingleton<ArmazenamentoArquivos>();

var maxMb = builder.Configuration.GetValue<int>("Api:Storage:MaxFileSizeMB", 500);
var maxBytes = (long)maxMb * 1024L * 1024L;
// overhead de 1MB pro multipart envelope + outros campos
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

app.UseBearerToken();
app.MapHealth();
app.MapUpload();

app.Run();

public partial class Program { }
