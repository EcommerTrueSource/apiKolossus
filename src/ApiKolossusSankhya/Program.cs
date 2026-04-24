var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.MapGet("/", () => "API Kolossus Sankhya");
app.Run();

public partial class Program { }
