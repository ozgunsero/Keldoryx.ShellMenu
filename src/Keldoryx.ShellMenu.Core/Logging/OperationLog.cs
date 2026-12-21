using System.Text;
using System.Text.Json;

namespace Keldoryx.ShellMenu.Core.Logging;

public interface IOperationLog
{
    void Append(OperationRecord record);
    IReadOnlyList<OperationRecord> ReadAll();
    string FilePath { get; }
}

/// <summary>JSON Lines (bir satır = bir kayıt) biçiminde ekleme-yalnız işlem günlüğü.</summary>
public sealed class JsonlOperationLog(string filePath) : IOperationLog
{
    private static readonly Lock Gate = new();

    public string FilePath { get; } = filePath;

    public void Append(OperationRecord record)
    {
        string line = ToJsonLine(record) + "\n";
        lock (Gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // Başka bir örnek aynı anda yazıyorsa kısa süre yeniden dene.
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using var fs = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.Read);
                    byte[] bytes = Encoding.UTF8.GetBytes(line);
                    fs.Write(bytes);
                    return;
                }
                catch (IOException) when (attempt < 10)
                {
                    Thread.Sleep(25);
                }
            }
        }
    }

    /// <summary>Kaydı tek satırlık (girintisiz) JSON olarak yazar.</summary>
    public static string ToJsonLine(OperationRecord record)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = false }))
            JsonSerializer.Serialize(writer, record, CoreJsonContext.Default.OperationRecord);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>Kayıtları en yeniden en eskiye döndürür; geri alınmış kayıtları işaretler.</summary>
    public IReadOnlyList<OperationRecord> ReadAll()
    {
        if (!File.Exists(FilePath)) return [];
        var records = new List<OperationRecord>();
        using (var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var reader = new StreamReader(fs, Encoding.UTF8))
        {
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    if (JsonSerializer.Deserialize(line, CoreJsonContext.Default.OperationRecord) is { } r) records.Add(r);
                }
                catch (JsonException)
                {
                    // Bozuk satırı atla; günlüğün geri kalanı okunabilir kalsın.
                }
            }
        }

        var undone = records.Where(r => r.Operation == UndoKinds.UndoOperation && r.Success && r.RefId is not null)
                            .Select(r => r.RefId!).ToHashSet();
        foreach (var r in records) r.IsUndone = undone.Contains(r.Id);
        records.Reverse();
        return records;
    }
}
