namespace ApiKolossusSankhya.Config;

public sealed class ZipOptions
{
    public int MaxArquivos { get; set; } = 1000;
    public long MaxBytesDescompactados { get; set; } = 2L * 1024L * 1024L * 1024L; // 2 GiB
}
