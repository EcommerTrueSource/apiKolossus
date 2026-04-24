using ApiKolossusSankhya.Auth;
using ApiKolossusSankhya.Config;
using ApiKolossusSankhya.Endpoints;
using ApiKolossusSankhya.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ApiOptions>(builder.Configuration.GetSection(ApiOptions.SectionName));
builder.Services.AddSingleton<NomeadorArquivo>();
builder.Services.AddSingleton<ArmazenamentoArquivos>();

var app = builder.Build();

app.UseBearerToken();
app.MapHealth();

app.Run();

public partial class Program { }
