using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Keldoryx.ShellMenu.Core.Logging;

namespace Keldoryx.ShellMenu.Core.Operations;

/// <summary>Uygulama ve yükseltilmiş yardımcı arasında taşınan işlem isteği (JSON).</summary>
public sealed class OperationRequest
{
    public string Operation { get; set; } = "";
    public List<string> Paths { get; set; } = [];
    public Dictionary<string, string> Args { get; set; } = [];
    /// <summary>Yedeklerin yazılacağı kullanıcı veri klasörü (yükseltilmiş işlem farklı profilde çalışabilir).</summary>
    public string? DataDir { get; set; }

    public string Arg(string key, string fallback = "") => Args.TryGetValue(key, out var v) ? v : fallback;
    public bool Flag(string key) => Args.TryGetValue(key, out var v) && bool.TryParse(v, out bool b) && b;
    public bool? Tri(string key) => Args.TryGetValue(key, out var v) && bool.TryParse(v, out bool b) ? b : null;

    public string ToJson() => JsonSerializer.Serialize(this, CoreJsonContext.Default.OperationRequest);

    public static OperationRequest FromJson(string json)
        => JsonSerializer.Deserialize(json, CoreJsonContext.Default.OperationRequest) ?? throw new InvalidDataException("Geçersiz istek.");

    /// <summary>İstek dosyasının UAC onayı sonrası değiştirilmediğini doğrulamak için içerik özeti.</summary>
    public static string Digest(string json) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
}

public sealed class OperationResult
{
    public bool Success { get; set; }
    /// <summary>Erişim reddedildi: yönetici olarak yeniden denenebilir.</summary>
    public bool NeedsElevation { get; set; }
    public bool Cancelled { get; set; }
    public string Message { get; set; } = "";
    public List<string> Errors { get; set; } = [];
    public List<OperationRecord> Records { get; set; } = [];
    public DeleteResultPayload? Delete { get; set; }

    public string ToJson() => JsonSerializer.Serialize(this, CoreJsonContext.Default.OperationResult);
    public static OperationResult FromJson(string json)
        => JsonSerializer.Deserialize(json, CoreJsonContext.Default.OperationResult) ?? new OperationResult { Message = "Boş yanıt." };

    public static OperationResult Fail(string message, bool needsElevation = false)
        => new() { Success = false, Message = message, NeedsElevation = needsElevation };
}

/// <summary>Silme sonucunun JSON'a uygun özeti.</summary>
public sealed class DeleteResultPayload
{
    public List<Services.DeleteItemResult> Items { get; set; } = [];
}

public static class Ops
{
    public const string Delete = "delete";
    public const string IconSet = "icon.set";
    public const string IconClear = "icon.clear";
    public const string AclTakeOwnership = "acl.takeown";
    public const string AclGrant = "acl.grant";
    public const string AclRemove = "acl.remove";
    public const string AclInheritance = "acl.inheritance";
    public const string AclReset = "acl.reset";
    public const string AclRestore = "acl.restore";
    public const string AttributesSet = "attributes.set";
    public const string LinkSymbolic = "link.symlink";
    public const string LinkJunction = "link.junction";
    public const string LinkHard = "link.hardlink";
    public const string LinkRemove = "link.remove";
    public const string RenameBatch = "rename.batch";
    public const string SecureDelete = "delete.secure";
    public const string DatesSet = "dates.set";
    public const string TextConvert = "text.convert";
    public const string FolderComment = "folder.comment";
    public const string Undo = "undo";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        Delete, IconSet, IconClear, AclTakeOwnership, AclGrant, AclRemove, AclInheritance, AclReset, AclRestore,
        AttributesSet, LinkSymbolic, LinkJunction, LinkHard, LinkRemove, RenameBatch, SecureDelete, DatesSet, TextConvert, FolderComment, Undo,
    };

    public static string Display(string op) => op switch
    {
        Delete => "Silmeye zorla",
        IconSet => "Klasör simgesi ayarla",
        IconClear => "Klasör simgesini kaldır",
        AclTakeOwnership => "Sahiplik al",
        AclGrant => "İzin ekle",
        AclRemove => "İzinleri kaldır",
        AclInheritance => "Kalıtım değiştir",
        AclReset => "İzinleri sıfırla",
        AclRestore => "ACL yedeğini geri yükle",
        AttributesSet => "Öznitelikleri değiştir",
        LinkSymbolic => "Sembolik bağlantı oluştur",
        LinkJunction => "Junction oluştur",
        LinkHard => "Hard link oluştur",
        LinkRemove => "Bağlantıyı kaldır",
        RenameBatch => "Toplu yeniden adlandır",
        SecureDelete => "Güvenli sil",
        DatesSet => "Dosya tarihlerini değiştir",
        TextConvert => "Metin kodlamasını dönüştür",
        FolderComment => "Klasör açıklaması",
        Undo => "Geri al",
        _ => op,
    };
}
