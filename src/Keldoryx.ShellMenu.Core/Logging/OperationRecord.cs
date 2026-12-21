namespace Keldoryx.ShellMenu.Core.Logging;

/// <summary>İşlem günlüğündeki tek kayıt. Geri alınabilir işlemler <see cref="Undo"/> taşır.</summary>
public sealed class OperationRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset Time { get; set; } = DateTimeOffset.Now;
    public string Operation { get; set; } = "";
    public List<string> Targets { get; set; } = [];
    public bool Success { get; set; }
    public string? Message { get; set; }
    public bool Elevated { get; set; }
    public UndoAction? Undo { get; set; }

    /// <summary>"undo" kayıtlarında geri alınan kaydın kimliği.</summary>
    public string? RefId { get; set; }

    /// <summary>Okuma sırasında hesaplanır; dosyaya yazılmaz.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsUndone { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanUndo => Success && Undo is not null && !IsUndone && Operation != UndoKinds.UndoOperation;
}

public sealed class UndoAction
{
    public string Kind { get; set; } = "";
    public List<UndoItem> Items { get; set; } = [];
}

public sealed class UndoItem
{
    public string Path { get; set; } = "";
    public Dictionary<string, string> Values { get; set; } = [];
}

public static class UndoKinds
{
    public const string UndoOperation = "undo";
    public const string AclRestore = "acl.restore";
    public const string IconRestore = "icon.restore";
    public const string AttributesRestore = "attributes.restore";
    public const string LinkRemove = "link.remove";
    public const string RenameRestore = "rename.restore";
    public const string DatesRestore = "dates.restore";
    public const string FileRestore = "file.restore";
}
