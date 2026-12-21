namespace Keldoryx.ShellMenu.Core.Tests;

/// <summary>Test başına izole geçici klasör; kilitli/salt okunur içerikle bile temizlenir.</summary>
public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "KeldoryxTests", Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public string File(string name, string content = "x")
    {
        string p = Combine(name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllText(p, content);
        return p;
    }

    public string Dir(string name) => Directory.CreateDirectory(Combine(name)).FullName;

    public void Dispose()
    {
        try
        {
            string lp = PathUtil.ToLongPath(Path);
            if (!Directory.Exists(lp)) return;
            new Services.DeleteService().Delete([Path], new Services.DeleteOptions());
        }
        catch (Exception)
        {
            // Temizlik en iyi çaba ile yapılır.
        }
    }
}
