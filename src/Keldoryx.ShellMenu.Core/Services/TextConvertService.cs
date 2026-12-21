using System.Text;
using Keldoryx.ShellMenu.Core.Logging;

namespace Keldoryx.ShellMenu.Core.Services;

public enum TextEncodingChoice { Keep, Utf8, Utf8Bom, Utf16Le, Windows1254 }

public enum LineEndingChoice { Keep, CrLf, Lf }

/// <summary>
/// Metin dosyalarının kodlamasını ve satır sonlarını değiştirir. Özgün dosya önce yedeklenir; işlem
/// Günlük sayfasından geri alınabilir. İkili (binary) görünen dosyalara dokunulmaz.
/// </summary>
public sealed class TextConvertService
{
    static TextConvertService() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public const long MaxSize = 64L * 1024 * 1024;

    public sealed record Detected(Encoding Encoding, bool HasBom, string Name, string LineEnding);

    /// <summary>BOM'a, yoksa geçerli UTF-8 olup olmadığına bakar; değilse Windows-1254 (Türkçe) varsayar.</summary>
    public static Detected Detect(byte[] bytes)
    {
        Encoding enc;
        bool bom = false;
        string name;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) { enc = new UTF8Encoding(true); bom = true; name = "UTF-8 (BOM)"; }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) { enc = Encoding.Unicode; bom = true; name = "UTF-16 LE"; }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) { enc = Encoding.BigEndianUnicode; bom = true; name = "UTF-16 BE"; }
        else if (IsValidUtf8(bytes)) { enc = new UTF8Encoding(false); name = "UTF-8"; }
        else { enc = Encoding.GetEncoding(1254); name = "Windows-1254"; }

        string text = enc.GetString(bytes);
        int crlf = 0, lf = 0;
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\n') { if (i > 0 && text[i - 1] == '\r') crlf++; else lf++; }
        string le = crlf == 0 && lf == 0 ? "—" : crlf > 0 && lf > 0 ? "Karışık" : crlf > 0 ? "CRLF" : "LF";
        return new Detected(enc, bom, name, le);
    }

    public static bool IsValidUtf8(byte[] bytes)
    {
        try { new UTF8Encoding(false, true).GetCharCount(bytes); return true; }
        catch (DecoderFallbackException) { return false; }
    }

    /// <summary>İlk 8 KB'de NUL baytı varsa (ve UTF-16 BOM'u yoksa) dosya ikili sayılır.</summary>
    public static bool LooksBinary(byte[] bytes)
    {
        if (bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF))) return false;
        int n = Math.Min(bytes.Length, 8192);
        for (int i = 0; i < n; i++) if (bytes[i] == 0) return true;
        return false;
    }

    public static Encoding Target(TextEncodingChoice choice, Detected current) => choice switch
    {
        TextEncodingChoice.Utf8 => new UTF8Encoding(false),
        TextEncodingChoice.Utf8Bom => new UTF8Encoding(true),
        TextEncodingChoice.Utf16Le => new UnicodeEncoding(false, true),
        TextEncodingChoice.Windows1254 => Encoding.GetEncoding(1254, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback),
        _ => current.HasBom ? current.Encoding : current.Encoding is UTF8Encoding ? new UTF8Encoding(false) : current.Encoding,
    };

    public static string ConvertLineEndings(string text, LineEndingChoice choice) => choice switch
    {
        LineEndingChoice.CrLf => text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n"),
        LineEndingChoice.Lf => text.Replace("\r\n", "\n").Replace('\r', '\n'),
        _ => text,
    };

    /// <summary>Dönüştürülmüş baytları üretir; değişiklik yoksa null döner.</summary>
    public static byte[]? Convert(byte[] bytes, TextEncodingChoice encoding, LineEndingChoice endings)
    {
        var d = Detect(bytes);
        int skip = d.HasBom ? d.Encoding.GetPreamble().Length : 0;
        string text = d.Encoding.GetString(bytes, skip, bytes.Length - skip);
        text = ConvertLineEndings(text, endings);
        var target = Target(encoding, d);
        byte[] body;
        try { body = target.GetBytes(text); }
        catch (EncoderFallbackException) { throw new InvalidDataException("Metin seçilen kodlamada gösterilemeyen karakterler içeriyor."); }
        byte[] result = [.. target.GetPreamble(), .. body];
        return result.AsSpan().SequenceEqual(bytes) ? null : result;
    }

    /// <summary>Dosyaları dönüştürür; değişen her dosyanın yedeğini <paramref name="backupDir"/> altına alır.</summary>
    public List<UndoItem> Apply(IEnumerable<string> files, TextEncodingChoice encoding, LineEndingChoice endings,
        string backupDir, List<string> errors, out int unchanged)
    {
        var undo = new List<UndoItem>();
        unchanged = 0;
        string batchDir = Path.Combine(backupDir, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}");
        foreach (var file in files)
        {
            try
            {
                string lp = PathUtil.ToLongPath(file);
                var info = new FileInfo(lp);
                if (!info.Exists) throw new FileNotFoundException("Dosya bulunamadı.");
                if (info.Length > MaxSize) throw new InvalidDataException("Dosya çok büyük (en fazla 64 MB).");
                byte[] bytes = File.ReadAllBytes(lp);
                if (LooksBinary(bytes)) throw new InvalidDataException("Metin dosyası değil (ikili içerik).");
                var converted = Convert(bytes, encoding, endings);
                if (converted is null) { unchanged++; continue; }

                Directory.CreateDirectory(batchDir);
                string backup = Path.Combine(batchDir, $"{undo.Count:0000}-{Path.GetFileName(file)}");
                File.WriteAllBytes(backup, bytes);
                var lastWrite = info.LastWriteTimeUtc;
                File.WriteAllBytes(lp, converted);
                undo.Add(new UndoItem { Path = file, Values = { ["backup"] = backup, ["lastWrite"] = lastWrite.Ticks.ToString() } });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                errors.Add($"{file}: {ex.Message}");
            }
        }
        return undo;
    }

    public static UndoAction ToUndo(List<UndoItem> items) => new() { Kind = UndoKinds.FileRestore, Items = items };

    /// <summary>Yedekten özgün içeriği geri yazar.</summary>
    public void Restore(IEnumerable<UndoItem> items, List<string> errors)
    {
        foreach (var item in items)
        {
            try
            {
                string backup = item.Values.GetValueOrDefault("backup", "");
                if (!File.Exists(backup)) throw new FileNotFoundException("Yedek dosyası bulunamadı.");
                string lp = PathUtil.ToLongPath(item.Path);
                File.Copy(backup, lp, overwrite: true);
                if (long.TryParse(item.Values.GetValueOrDefault("lastWrite"), out long ticks))
                    File.SetLastWriteTimeUtc(lp, new DateTime(ticks, DateTimeKind.Utc));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{item.Path}: {ex.Message}");
            }
        }
    }
}
