using System.Diagnostics;
using System.Text;
using Keldoryx.ShellMenu.Core.Interop;
using Keldoryx.ShellMenu.Core.Logging;

namespace Keldoryx.ShellMenu.Core.Services;

public sealed record FolderIconInfo(string Folder, bool HasDesktopIni, string? IconResource);

/// <summary>"Klasör Simgesini Değiştir": desktop.ini yazma/temizleme ve Explorer simge önbelleği yenileme.</summary>
public sealed class FolderIconService
{
    private const string Section = ".ShellClassInfo";
    private static readonly string[] IconKeys = ["IconResource", "IconFile", "IconIndex"];

    static FolderIconService() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public FolderIconInfo Get(string folder)
    {
        string ini = IniPath(folder);
        if (!File.Exists(ini)) return new FolderIconInfo(folder, false, null);
        var doc = IniDocument.Load(ini);
        string? res = doc.Get(Section, "IconResource");
        if (res is null && doc.Get(Section, "IconFile") is { } file)
            res = $"{file},{doc.Get(Section, "IconIndex") ?? "0"}";
        return new FolderIconInfo(folder, true, res);
    }

    /// <summary>Klasöre simge atar ve geri alma bilgisini döndürür.</summary>
    public UndoItem Set(string folder, string iconFile, int iconIndex, string backupDir)
    {
        string dir = PathUtil.ToLongPath(folder);
        if (!Directory.Exists(dir)) throw new DirectoryNotFoundException($"Klasör bulunamadı: {folder}");
        if (string.IsNullOrWhiteSpace(iconFile)) throw new ArgumentException("Simge dosyası seçilmedi.", nameof(iconFile));

        var undo = Backup(folder, backupDir);
        string ini = IniPath(folder);
        var doc = File.Exists(ini) ? IniDocument.Load(ini) : new IniDocument();
        foreach (var k in IconKeys) doc.Remove(Section, k);
        doc.Set(Section, "IconResource", $"{iconFile},{iconIndex}");
        WriteIni(ini, doc);

        // Explorer desktop.ini'yi yalnızca ReadOnly veya System öznitelikli klasörlerde okur.
        var attrs = File.GetAttributes(dir);
        if ((attrs & (FileAttributes.ReadOnly | FileAttributes.System)) == 0)
            File.SetAttributes(dir, attrs | FileAttributes.ReadOnly);

        Refresh(folder);
        return undo;
    }

    /// <summary>Klasörün açıklamasını (Explorer ipucu, InfoTip) yazar; boş metin açıklamayı kaldırır.</summary>
    public UndoItem SetInfoTip(string folder, string comment, string backupDir)
    {
        string dir = PathUtil.ToLongPath(folder);
        if (!Directory.Exists(dir)) throw new DirectoryNotFoundException($"Klasör bulunamadı: {folder}");
        comment = comment.Replace("\r", " ").Replace('\n', ' ').Trim();
        var undo = Backup(folder, backupDir);
        string ini = IniPath(folder);
        var doc = File.Exists(ini) ? IniDocument.Load(ini) : new IniDocument();
        if (comment.Length == 0) doc.Remove(Section, "InfoTip");
        else doc.Set(Section, "InfoTip", comment);
        if (doc.IsEmpty)
        {
            if (File.Exists(ini)) { File.SetAttributes(ini, FileAttributes.Normal); File.Delete(ini); }
        }
        else
        {
            WriteIni(ini, doc);
            var attrs = File.GetAttributes(dir);
            if ((attrs & (FileAttributes.ReadOnly | FileAttributes.System)) == 0)
                File.SetAttributes(dir, attrs | FileAttributes.ReadOnly);
        }
        Refresh(folder);
        return undo;
    }

    public static string? GetInfoTip(string folder)
    {
        string ini = IniPath(folder);
        return File.Exists(ini) ? IniDocument.Load(ini).Get(Section, "InfoTip") : null;
    }

    /// <summary>Özel simgeyi kaldırır; desktop.ini'de başka ayar yoksa dosyayı siler.</summary>
    public UndoItem Clear(string folder, string backupDir)
    {
        var undo = Backup(folder, backupDir);
        string ini = IniPath(folder);
        if (File.Exists(ini))
        {
            var doc = IniDocument.Load(ini);
            foreach (var k in IconKeys) doc.Remove(Section, k);
            if (doc.IsEmpty)
            {
                File.SetAttributes(ini, FileAttributes.Normal);
                File.Delete(ini);
                string dir = PathUtil.ToLongPath(folder);
                File.SetAttributes(dir, File.GetAttributes(dir) & ~FileAttributes.ReadOnly);
            }
            else
            {
                WriteIni(ini, doc);
            }
        }
        Refresh(folder);
        return undo;
    }

    /// <summary>Önceki desktop.ini içeriğini ve klasör özniteliklerini geri yükler.</summary>
    public void Restore(UndoItem item)
    {
        string folder = item.Path;
        string ini = IniPath(folder);
        string backup = item.Values.GetValueOrDefault("iniBackup", "");
        if (File.Exists(ini)) File.SetAttributes(ini, FileAttributes.Normal);

        if (backup.Length == 0)
        {
            if (File.Exists(ini)) File.Delete(ini);
        }
        else
        {
            File.WriteAllBytes(ini, File.ReadAllBytes(backup));
            File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System);
        }

        if (item.Values.TryGetValue("folderAttributes", out var a) && int.TryParse(a, out int attrs))
            File.SetAttributes(PathUtil.ToLongPath(folder), (FileAttributes)attrs);
        Refresh(folder);
    }

    private static UndoItem Backup(string folder, string backupDir)
    {
        string ini = IniPath(folder);
        string backupFile = "";
        if (File.Exists(ini))
        {
            Directory.CreateDirectory(backupDir);
            backupFile = Path.Combine(backupDir, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.ini");
            File.Copy(ini, backupFile);
            File.SetAttributes(backupFile, FileAttributes.Normal);
        }
        return new UndoItem
        {
            Path = folder,
            Values =
            {
                ["iniBackup"] = backupFile,
                ["folderAttributes"] = ((int)File.GetAttributes(PathUtil.ToLongPath(folder))).ToString(),
            },
        };
    }

    private static string IniPath(string folder) => Path.Combine(PathUtil.ToLongPath(folder), "desktop.ini");

    private static void WriteIni(string ini, IniDocument doc)
    {
        // Gizli/sistem dosyasının üzerine yazmak için önce öznitelikleri kaldır.
        if (File.Exists(ini)) File.SetAttributes(ini, FileAttributes.Normal);
        // UTF-16 LE (BOM'lu): Explorer Türkçe karakterli yolları doğru okur.
        File.WriteAllText(ini, doc.ToString(), Encoding.Unicode);
        File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System);
    }

    /// <summary>Explorer'a klasörün değiştiğini bildirir.</summary>
    public static void Refresh(string folder)
    {
        string p = PathUtil.StripLongPrefix(folder);
        NativeMethods.SHChangeNotify(NativeMethods.SHCNE_UPDATEITEM, NativeMethods.SHCNF_PATHW | NativeMethods.SHCNF_FLUSH, p, null);
        if (Path.GetDirectoryName(p) is { } parent)
            NativeMethods.SHChangeNotify(NativeMethods.SHCNE_UPDATEDIR, NativeMethods.SHCNF_PATHW | NativeMethods.SHCNF_FLUSH, parent, null);
    }

    /// <summary>Simge önbelleğini derin yeniler: ilişkilendirme bildirimi + ie4uinit -show.</summary>
    public static void RefreshIconCache()
    {
        NativeMethods.SHChangeNotifyPtr(NativeMethods.SHCNE_ASSOCCHANGED, NativeMethods.SHCNF_IDLIST, 0, 0);
        string ie4 = Path.Combine(Environment.SystemDirectory, "ie4uinit.exe");
        if (!File.Exists(ie4)) return;
        using var p = Process.Start(new ProcessStartInfo(ie4, "-show") { UseShellExecute = false, CreateNoWindow = true });
        p?.WaitForExit(10_000);
    }

    /// <summary>ICO/DLL/EXE içindeki simge sayısı.</summary>
    public static int CountIcons(string file)
        => File.Exists(file) ? (int)NativeMethods.ExtractIconEx(file, -1, null, null, 0) : 0;
}

/// <summary>Yorumları ve bilinmeyen bölümleri koruyan minimal INI belgesi.</summary>
internal sealed class IniDocument
{
    private readonly List<string> _lines = [];

    public static IniDocument Load(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        var doc = new IniDocument();
        doc._lines.AddRange(Decode(bytes).Replace("\r\n", "\n").Split('\n'));
        while (doc._lines.Count > 0 && doc._lines[^1].Length == 0) doc._lines.RemoveAt(doc._lines.Count - 1);
        return doc;
    }

    private static string Decode(byte[] b)
    {
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
        try { return new UTF8Encoding(false, true).GetString(b); }
        catch (DecoderFallbackException) { return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage).GetString(b); }
    }

    public bool IsEmpty => _lines.All(l => l.Trim().Length == 0 || IsSectionHeader(l.Trim(), out _))
                           && !_lines.Any(l => l.TrimStart().StartsWith(';'));

    public string? Get(string section, string key)
    {
        int i = FindKey(section, key);
        return i < 0 ? null : _lines[i][(_lines[i].IndexOf('=') + 1)..].Trim();
    }

    public void Set(string section, string key, string value)
    {
        int i = FindKey(section, key);
        if (i >= 0) { _lines[i] = $"{key}={value}"; return; }
        int s = FindSection(section);
        if (s < 0)
        {
            if (_lines.Count > 0 && _lines[^1].Trim().Length > 0) _lines.Add("");
            _lines.Add($"[{section}]");
            _lines.Add($"{key}={value}");
            return;
        }
        int insert = s + 1;
        while (insert < _lines.Count && !IsSectionHeader(_lines[insert].Trim(), out _)) insert++;
        while (insert > s + 1 && _lines[insert - 1].Trim().Length == 0) insert--;
        _lines.Insert(insert, $"{key}={value}");
    }

    public void Remove(string section, string key)
    {
        int i;
        while ((i = FindKey(section, key)) >= 0) _lines.RemoveAt(i);
        int s = FindSection(section);
        if (s < 0) return;
        int next = s + 1;
        while (next < _lines.Count && _lines[next].Trim().Length == 0) next++;
        // Bölüm tamamen boş kaldıysa başlığı da kaldır.
        if (next >= _lines.Count || IsSectionHeader(_lines[next].Trim(), out _))
            _lines.RemoveRange(s, next - s);
    }

    public override string ToString() => string.Join("\r\n", _lines) + "\r\n";

    private int FindSection(string section)
    {
        for (int i = 0; i < _lines.Count; i++)
            if (IsSectionHeader(_lines[i].Trim(), out var name) && name.Equals(section, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private int FindKey(string section, string key)
    {
        int s = FindSection(section);
        if (s < 0) return -1;
        for (int i = s + 1; i < _lines.Count; i++)
        {
            string t = _lines[i].Trim();
            if (IsSectionHeader(t, out _)) break;
            int eq = t.IndexOf('=');
            if (eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    private static bool IsSectionHeader(string t, out string name)
    {
        name = "";
        if (t.Length < 2 || t[0] != '[' || t[^1] != ']') return false;
        name = t[1..^1].Trim();
        return true;
    }
}
