namespace ApiKolossusSankhya.Config;

public sealed class StorageOptions
{
    public Dictionary<string, string> Destinos { get; set; } = new();
    public string DestinoPadrao { get; set; } = "";
    public int MaxFileSizeMB { get; set; } = 500;
    public string[] ExtensoesPermitidas { get; set; } = new[] { ".xml", ".zip" };
    public string PastaIntermediaria { get; set; } = "";
    public ZipOptions Zip { get; set; } = new();

    public long MaxFileSizeBytes => (long)MaxFileSizeMB * 1024L * 1024L;
}
