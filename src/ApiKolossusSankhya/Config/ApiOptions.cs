namespace ApiKolossusSankhya.Config;

public sealed class ApiOptions
{
    public const string SectionName = "Api";

    public string Token { get; set; } = "";
    public StorageOptions Storage { get; set; } = new();
    public LoggingOptions Logging { get; set; } = new();
}

public sealed class LoggingOptions
{
    public string Path { get; set; } = "./logs";
}
