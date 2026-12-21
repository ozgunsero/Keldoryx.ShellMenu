using System.Security.AccessControl;
using System.Text.Json;
using Keldoryx.ShellMenu.Core.Interop;
using Keldoryx.ShellMenu.Core.Logging;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.Core.Operations;

/// <summary>
/// Değişiklik yapan tüm işlemlerin tek yürütücüsü. Uygulama işlemi önce normal yetkiyle çalıştırır;
/// <see cref="OperationResult.NeedsElevation"/> dönerse aynı isteği yükseltilmiş yardımcıya gönderir.
/// Böylece iki taraf da aynı kodu ve aynı geri alma kayıtlarını kullanır.
/// </summary>
public sealed class OperationRunner
{
    private readonly DeleteService _delete = new();
    private readonly FolderIconService _icon = new();
    private readonly PermissionService _acl = new();
    private readonly AttributeService _attrs = new();
    private readonly LinkService _links = new();
    private readonly BulkRenameService _rename = new();
    private readonly SecureDeleteService _secure = new();
    private readonly FileDateService _dates = new();
    private readonly TextConvertService _text = new();

    public OperationResult Execute(OperationRequest req)
    {
        if (!Ops.All.Contains(req.Operation)) return OperationResult.Fail($"Bilinmeyen işlem: {req.Operation}");
        var paths = new AppPaths(req.DataDir ?? AppPaths.Default.Root);
        bool elevated = Privileges.IsElevated;
        OperationResult result;
        try
        {
            result = req.Operation switch
            {
                Ops.Delete => Delete(req),
                Ops.IconSet or Ops.IconClear => Icon(req, paths),
                Ops.AclTakeOwnership or Ops.AclGrant or Ops.AclRemove or Ops.AclInheritance or Ops.AclReset => Acl(req, paths),
                Ops.AclRestore => AclRestore(req),
                Ops.AttributesSet => Attributes(req),
                Ops.LinkSymbolic or Ops.LinkJunction or Ops.LinkHard => Link(req),
                Ops.LinkRemove => RemoveLinks(req),
                Ops.RenameBatch => Rename(req),
                Ops.SecureDelete => SecureDelete(req),
                Ops.DatesSet => Dates(req),
                Ops.TextConvert => TextConvert(req, paths),
                Ops.FolderComment => FolderComment(req, paths),
                Ops.Undo => Undo(req, paths),
                _ => OperationResult.Fail("Desteklenmiyor."),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PrivilegeNotHeldException
                                       or System.ComponentModel.Win32Exception or ArgumentException or InvalidOperationException
                                       or NotSupportedException or System.Security.Principal.IdentityNotMappedException)
        {
            result = OperationResult.Fail(ex.Message, ErrorClassifier.IsAccessProblem(ex));
        }

        if (result.NeedsElevation && elevated) result.NeedsElevation = false;   // zaten yönetici: tekrar önermenin anlamı yok
        foreach (var r in result.Records) r.Elevated = elevated;
        if (result.Records.Count == 0 && !result.NeedsElevation && !result.Cancelled)
        {
            result.Records.Add(new OperationRecord
            {
                Operation = req.Operation, Targets = req.Paths.ToList(), Success = result.Success,
                Message = result.Message, Elevated = elevated,
            });
        }
        return result;
    }

    // ---------------- Silme ----------------

    private OperationResult Delete(OperationRequest req)
    {
        var res = _delete.Delete(req.Paths, new DeleteOptions
        {
            UseRecycleBin = req.Flag("recycle"),
            CloseLockingProcesses = req.Flag("closeLockers"),
            ScheduleOnReboot = req.Flag("scheduleOnReboot"),
            TakeOwnershipOnDenied = req.Flag("takeOwnership"),
        });
        int ok = res.Items.Count(i => i.Status is DeleteStatus.Deleted or DeleteStatus.Recycled or DeleteStatus.NotFound);
        int sched = res.Items.Count(i => i.Status == DeleteStatus.ScheduledOnReboot);
        int fail = res.Items.Count(i => i.Status == DeleteStatus.Failed);
        string msg = $"{ok} öğe {(req.Flag("recycle") ? "Geri Dönüşüm Kutusu'na taşındı" : "silindi")}" +
                     (sched > 0 ? $", {sched} öğe yeniden başlatmada silinecek" : "") +
                     (fail > 0 ? $", {fail} öğe başarısız" : "") + ".";
        return new OperationResult
        {
            Success = res.AllSucceeded,
            NeedsElevation = res.AnyAccessDenied || (req.Flag("scheduleOnReboot") && fail > 0 && !Privileges.IsElevated),
            Message = msg,
            Errors = res.Items.Where(i => i.Error is not null).Select(i => $"{i.Path}: {i.Error}").ToList(),
            Delete = new DeleteResultPayload { Items = res.Items },
            Records =
            [
                new OperationRecord
                {
                    Operation = Ops.Delete, Targets = req.Paths.ToList(), Success = res.AllSucceeded, Message = msg,
                },
            ],
        };
    }

    // ---------------- Klasör simgesi ----------------

    private OperationResult Icon(OperationRequest req, AppPaths paths)
    {
        var undo = new UndoAction { Kind = UndoKinds.IconRestore };
        var errors = new List<string>();
        bool access = false;
        foreach (string folder in req.Paths)
        {
            try
            {
                undo.Items.Add(req.Operation == Ops.IconSet
                    ? _icon.Set(folder, req.Arg("iconFile"), int.TryParse(req.Arg("iconIndex", "0"), out int i) ? i : 0, paths.IconBackupDir)
                    : _icon.Clear(folder, paths.IconBackupDir));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                errors.Add($"{folder}: {ex.Message}");
                access |= ErrorClassifier.IsAccessProblem(ex);
            }
        }
        if (req.Flag("deepRefresh")) FolderIconService.RefreshIconCache();
        return Finish(req, undo.Items.Count > 0 ? undo : null, errors, access,
            req.Operation == Ops.IconSet ? $"{undo.Items.Count} klasörün simgesi değiştirildi." : $"{undo.Items.Count} klasörün simgesi kaldırıldı.");
    }

    // ---------------- İzinler ----------------

    private OperationResult Acl(OperationRequest req, AppPaths paths)
    {
        bool recursive = req.Flag("recursive");
        if (req.Operation == Ops.AclTakeOwnership && !Privileges.TryEnable(Privileges.TakeOwnership))
            return OperationResult.Fail("Sahiplik almak yönetici yetkisi gerektirir.", needsElevation: true);

        // Her değişiklikten önce yedek: geri alma = yedeği geri yüklemek.
        string backup = _acl.Backup(req.Paths, paths.AclBackupDir, recursive, Ops.Display(req.Operation));
        var errors = new List<string>();
        bool access = false;
        int changed = 0;
        foreach (string p in req.Paths)
        {
            try
            {
                switch (req.Operation)
                {
                    case Ops.AclTakeOwnership:
                        errors.AddRange(_acl.TakeOwnership(p, recursive, req.Flag("grantFullControl")));
                        break;
                    case Ops.AclGrant:
                        _acl.AddRule(p, req.Arg("identity"), Enum.Parse<FileSystemRights>(req.Arg("rights", nameof(FileSystemRights.FullControl))),
                            req.Arg("type", "Allow") == "Deny" ? AccessControlType.Deny : AccessControlType.Allow, req.Flag("inherit"));
                        break;
                    case Ops.AclRemove:
                        _acl.RemoveRules(p, req.Arg("identity"));
                        break;
                    case Ops.AclInheritance:
                        _acl.SetInheritance(p, req.Flag("enabled"), req.Flag("preserve"));
                        break;
                    case Ops.AclReset:
                        errors.AddRange(_acl.ResetToInherited(p, recursive));
                        break;
                }
                changed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PrivilegeNotHeldException
                                           or System.Security.Principal.IdentityNotMappedException or ArgumentException)
            {
                errors.Add($"{p}: {ex.Message}");
                access |= ErrorClassifier.IsAccessProblem(ex);
            }
        }

        var undo = changed > 0
            ? new UndoAction { Kind = UndoKinds.AclRestore, Items = [new UndoItem { Path = backup }] }
            : null;
        if (changed == 0) TryDelete(backup);
        return Finish(req, undo, errors, access, $"{Ops.Display(req.Operation)}: {changed}/{req.Paths.Count} öğe güncellendi.");
    }

    private OperationResult AclRestore(OperationRequest req)
    {
        string file = req.Arg("backupFile");
        var errors = _acl.Restore(file).ToList();
        return Finish(req, null, errors, errors.Any(e => e.Contains("denied", StringComparison.OrdinalIgnoreCase) || e.Contains("reddedildi", StringComparison.OrdinalIgnoreCase)),
            "ACL yedeği geri yüklendi.");
    }

    // ---------------- Öznitelikler ----------------

    private OperationResult Attributes(OperationRequest req)
    {
        var change = new AttributeChange(req.Tri("hidden"), req.Tri("system"), req.Tri("readOnly"));
        var errors = new List<string>();
        var results = _attrs.Apply(req.Paths, change, req.Flag("recursive"), errors);
        return Finish(req, results.Count > 0 ? AttributeService.ToUndo(results) : null, errors,
            errors.Any(e => e.Contains("denied", StringComparison.OrdinalIgnoreCase) || e.Contains("reddedildi", StringComparison.OrdinalIgnoreCase)),
            $"{results.Count} öğenin öznitelikleri değiştirildi.");
    }

    // ---------------- Bağlantılar ----------------

    private OperationResult Link(OperationRequest req)
    {
        string link = req.Arg("link"), target = req.Arg("target");
        switch (req.Operation)
        {
            case Ops.LinkSymbolic: _links.CreateSymbolicLink(link, target, req.Flag("relative")); break;
            case Ops.LinkJunction: _links.CreateJunction(link, target); break;
            case Ops.LinkHard: _links.CreateHardLink(link, target); break;
        }
        var undo = new UndoAction { Kind = UndoKinds.LinkRemove, Items = [new UndoItem { Path = link, Values = { ["target"] = target } }] };
        return new OperationResult
        {
            Success = true,
            Message = $"{Ops.Display(req.Operation)}: {link} → {target}",
            Records = [new OperationRecord { Operation = req.Operation, Targets = [link, target], Success = true, Message = $"{link} → {target}", Undo = undo }],
        };
    }

    private OperationResult RemoveLinks(OperationRequest req)
    {
        var errors = new List<string>();
        bool access = false;
        foreach (string p in req.Paths)
        {
            try { _links.RemoveLink(p); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                errors.Add($"{p}: {ex.Message}");
                access |= ErrorClassifier.IsAccessProblem(ex);
            }
        }
        return Finish(req, null, errors, access, $"{req.Paths.Count - errors.Count} bağlantı kaldırıldı (hedeflere dokunulmadı).");
    }

    // ---------------- Toplu yeniden adlandırma ----------------

    /// <summary>Paths: kaynaklar; Args["names"]: aynı sırada yeni adlar ('\n' ile ayrılmış).</summary>
    private OperationResult Rename(OperationRequest req)
    {
        var names = req.Arg("names").Split('\n');
        if (names.Length != req.Paths.Count) return OperationResult.Fail("Ad listesi seçimle eşleşmiyor.");
        var pairs = new List<(string, string)>();
        for (int i = 0; i < names.Length; i++)
        {
            if (BulkRenameService.Validate(names[i]) is { } invalid) return OperationResult.Fail($"{names[i]}: {invalid}");
            pairs.Add((req.Paths[i], Path.Combine(Path.GetDirectoryName(req.Paths[i].TrimEnd('\\'))!, names[i])));
        }
        var errors = new List<string>();
        var done = _rename.Apply(pairs, errors);
        return Finish(req, done.Count > 0 ? BulkRenameService.ToUndo(done) : null, errors,
            errors.Any(e => e.Contains("denied", StringComparison.OrdinalIgnoreCase) || e.Contains("reddedildi", StringComparison.OrdinalIgnoreCase)),
            $"{done.Count} öğe yeniden adlandırıldı.");
    }

    // ---------------- Güvenli silme ----------------

    private OperationResult SecureDelete(OperationRequest req)
    {
        int passes = int.TryParse(req.Arg("passes", "1"), out int p) ? p : 1;
        var res = _secure.Delete(req.Paths, passes);
        string msg = $"Güvenli silme: {res.ItemsDeleted} öğe silindi ({res.FilesWiped} dosyanın üzerine {Math.Clamp(passes, 1, 7)} kez yazıldı).";
        return Finish(req, null, res.Errors, res.AccessDenied, msg);
    }

    // ---------------- Dosya tarihleri ----------------

    private OperationResult Dates(OperationRequest req)
    {
        static DateTime? Parse(string v) => string.IsNullOrEmpty(v) ? null
            : DateTime.Parse(v, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
        var change = new DateChange(Parse(req.Arg("created")), Parse(req.Arg("modified")), Parse(req.Arg("accessed")));
        if (change.IsEmpty) return OperationResult.Fail("Değiştirilecek tarih seçilmedi.");
        var errors = new List<string>();
        var undo = _dates.Apply(req.Paths, change, req.Flag("recursive"), errors);
        return Finish(req, undo.Count > 0 ? FileDateService.ToUndo(undo) : null, errors,
            errors.Any(e => e.Contains("denied", StringComparison.OrdinalIgnoreCase) || e.Contains("reddedildi", StringComparison.OrdinalIgnoreCase)),
            $"{undo.Count} öğenin tarihleri değiştirildi.");
    }

    // ---------------- Metin dönüştürme ----------------

    /// <summary>Args: encoding (TextEncodingChoice), lineEnding (LineEndingChoice).</summary>
    private OperationResult TextConvert(OperationRequest req, AppPaths paths)
    {
        var enc = Enum.TryParse<TextEncodingChoice>(req.Arg("encoding"), out var e) ? e : TextEncodingChoice.Keep;
        var le = Enum.TryParse<LineEndingChoice>(req.Arg("lineEnding"), out var l) ? l : LineEndingChoice.Keep;
        if (enc == TextEncodingChoice.Keep && le == LineEndingChoice.Keep) return OperationResult.Fail("Dönüştürme seçilmedi.");
        var errors = new List<string>();
        var undo = _text.Apply(req.Paths, enc, le, paths.TextBackupDir, errors, out int unchanged);
        return Finish(req, undo.Count > 0 ? TextConvertService.ToUndo(undo) : null, errors,
            errors.Any(x => x.Contains("denied", StringComparison.OrdinalIgnoreCase) || x.Contains("reddedildi", StringComparison.OrdinalIgnoreCase)),
            $"{undo.Count} dosya dönüştürüldü, {unchanged} dosya zaten uygundu.");
    }

    // ---------------- Klasör açıklaması (InfoTip) ----------------

    private OperationResult FolderComment(OperationRequest req, AppPaths paths)
    {
        var undo = new UndoAction { Kind = UndoKinds.IconRestore };
        var errors = new List<string>();
        bool access = false;
        foreach (string folder in req.Paths)
        {
            try { undo.Items.Add(_icon.SetInfoTip(folder, req.Arg("comment"), paths.IconBackupDir)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                errors.Add($"{folder}: {ex.Message}");
                access |= ErrorClassifier.IsAccessProblem(ex);
            }
        }
        return Finish(req, undo.Items.Count > 0 ? undo : null, errors, access, $"{undo.Items.Count} klasörün açıklaması değiştirildi.");
    }

    // ---------------- Geri alma ----------------

    private OperationResult Undo(OperationRequest req, AppPaths paths)
    {
        var record = JsonSerializer.Deserialize(req.Arg("record"), CoreJsonContext.Default.OperationRecord)
                     ?? throw new ArgumentException("Geri alınacak kayıt okunamadı.");
        if (record.Undo is null) return OperationResult.Fail("Bu işlem geri alınamaz.");
        var errors = new List<string>();
        switch (record.Undo.Kind)
        {
            case UndoKinds.AclRestore:
                foreach (var item in record.Undo.Items) errors.AddRange(_acl.Restore(item.Path));
                break;
            case UndoKinds.IconRestore:
                foreach (var item in record.Undo.Items)
                {
                    try { _icon.Restore(item); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add($"{item.Path}: {ex.Message}"); }
                }
                break;
            case UndoKinds.AttributesRestore:
                _attrs.Restore(record.Undo.Items, errors);
                break;
            case UndoKinds.RenameRestore:
                _rename.Restore(record.Undo.Items, errors);
                break;
            case UndoKinds.DatesRestore:
                _dates.Restore(record.Undo.Items, errors);
                break;
            case UndoKinds.FileRestore:
                _text.Restore(record.Undo.Items, errors);
                break;
            case UndoKinds.LinkRemove:
                foreach (var item in record.Undo.Items)
                {
                    try { _links.RemoveLink(item.Path); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { errors.Add($"{item.Path}: {ex.Message}"); }
                }
                break;
            default:
                return OperationResult.Fail($"Bilinmeyen geri alma türü: {record.Undo.Kind}");
        }

        bool ok = errors.Count == 0;
        return new OperationResult
        {
            Success = ok,
            NeedsElevation = !ok && errors.Any(e => e.Contains("denied", StringComparison.OrdinalIgnoreCase) || e.Contains("reddedildi", StringComparison.OrdinalIgnoreCase)),
            Errors = errors,
            Message = ok ? $"Geri alındı: {Ops.Display(record.Operation)}" : $"Geri alma kısmen başarısız ({errors.Count} hata).",
            Records = [new OperationRecord { Operation = Ops.Undo, RefId = record.Id, Targets = record.Targets, Success = ok, Message = $"Geri alındı: {Ops.Display(record.Operation)}" }],
        };
    }

    private static OperationResult Finish(OperationRequest req, UndoAction? undo, List<string> errors, bool access, string message)
    {
        bool ok = errors.Count == 0;
        return new OperationResult
        {
            Success = ok,
            NeedsElevation = !ok && access,
            Errors = errors,
            Message = ok ? message : $"{message} {errors.Count} hata.",
            Records =
            [
                new OperationRecord
                {
                    Operation = req.Operation, Targets = req.Paths.ToList(), Success = ok || undo is not null,
                    Message = ok ? message : $"{message} İlk hata: {errors[0]}", Undo = undo,
                },
            ],
        };
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
