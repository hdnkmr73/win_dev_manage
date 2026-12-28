using System.Text.Json;

namespace WinDevManage.Core;

public interface IDeviceOperations
{
    bool IsElevated { get; }
    int RemoveDevice(string instanceId);
    int ExportDriver(string publishedInf, string targetDirectory);
    int DeleteDriver(string publishedInf);
    int AddDriver(string infPath);
    int ScanDevices();
    long GetFreeBytes(string path);
    IReadOnlyList<string> ListBackupFiles(string folder);
    string HashFile(string path);
}

public sealed class MutationService
{
    private readonly LedgerStore _store;
    private readonly SharedProtectionStore _shared;
    private readonly IDeviceInventory _inventory;
    private readonly IDeviceOperations _operations;
    private readonly ScanEngine _scanEngine;

    public MutationService(
        LedgerStore store,
        SharedProtectionStore shared,
        IDeviceInventory inventory,
        IDeviceOperations operations,
        ScanEngine scanEngine)
    {
        _store = store;
        _shared = shared;
        _inventory = inventory;
        _operations = operations;
        _scanEngine = scanEngine;
    }

    public bool SharedLedgerReadable => _shared.TryRead(out _, out _);

    public ApprovalPlan? BuildPlan(ActionKind kind, string targetId, string? backupFolder, out string? error)
    {
        error = null;
        var snapshot = Refresh();
        if (!snapshot.InvestigationComplete)
        {
            error = "調査未完了のため操作できない";
            return null;
        }

        if (!_shared.TryRead(out var shared, out var sharedError))
        {
            error = "共通台帳を読めないため変更を止める: " + sharedError;
            return null;
        }

        var devices = _store.GetDevices();
        if (kind is ActionKind.RemoveRegistration)
        {
            var device = devices.FirstOrDefault(d => string.Equals(d.InstanceId, targetId, StringComparison.OrdinalIgnoreCase));
            if (device is null)
            {
                error = "対象が見つからない";
                return null;
            }

            var pkg = FindPackage(device.LastInf);
            var siblings = devices.Where(d => d.GroupKey == device.GroupKey).ToList();
            var reasons = ProtectionPolicy.Reasons(device, pkg, shared, siblings);
            if (reasons.Count > 0)
            {
                error = "保護対象: " + string.Join("、", reasons);
                return null;
            }

            if (device.LastPresent)
            {
                error = "接続あり";
                return null;
            }

            if (ProtectionPolicy.HasChildren(device))
            {
                error = "子機能あり";
                return null;
            }

            if (device.Disposition is not (UserDisposition.Discarded or UserDisposition.WillNotUse))
            {
                error = "廃棄済みまたは今後使用しないの明示指定がない";
                return null;
            }

            if (!device.IdentityConfirmed && SimilarDeviceMatcher.HoldBecauseProtectedModel(device, devices))
            {
                error = "保護機と型番が一致するため確認まで操作を保留する";
                return null;
            }

            var users = ShareIndex.UsersOf(device.LastInf, devices);
            return new ApprovalPlan
            {
                ActionId = Guid.NewGuid().ToString("N"),
                Kind = kind,
                TargetId = device.InstanceId,
                PublishedInf = device.LastInf,
                DriverVersion = pkg?.Version,
                SharedInstanceIds = users,
                LostFunctions = [device.FriendlyName ?? device.InstanceId],
                BackupFolder = backupFolder,
                ReinstallMethod = "再接続による再検出。必要なら退避済みパッケージを再登録する。",
                PlannedUtc = DateTimeOffset.UtcNow,
                Fingerprint = Fingerprints.ForPlan(device.InstanceId, device.LastInf, pkg?.Version, device.LastPresent, device.UserProtected)
            };
        }

        var published = InfNames.NormalizeInf(targetId);
        var package = FindPackage(published);
        var refs = ShareIndex.UsersOf(published, devices);
        if (kind is ActionKind.DeletePackage)
        {
            if (package is null)
            {
                error = "調査不足";
                return null;
            }

            if (package.InBox)
            {
                error = "標準搭載";
                return null;
            }

            if (package.BootCritical)
            {
                error = "起動必須";
                return null;
            }

            if (package.IsExtensionOrFilter)
            {
                error = "依存関係不明";
                return null;
            }

            if (refs.Count > 0)
            {
                error = "参照あり";
                return null;
            }

            var backups = _store.GetBackups().Where(b =>
                string.Equals(b.PublishedInf, published, StringComparison.OrdinalIgnoreCase) && b.Verified).ToList();
            if (backups.Count == 0)
            {
                error = "復旧手段なし";
                return null;
            }
        }

        if (kind is ActionKind.ExportBackup)
        {
            if (!InfNames.IsPublishedInf(published) && package?.InBox == true)
            {
                error = "外部提供パッケージではない";
                return null;
            }
        }

        return new ApprovalPlan
        {
            ActionId = Guid.NewGuid().ToString("N"),
            Kind = kind,
            TargetId = published,
            PublishedInf = published,
            DriverVersion = package?.Version,
            SharedInstanceIds = refs,
            LostFunctions = refs,
            BackupFolder = backupFolder,
            ReinstallMethod = "退避ファイルを照合し、承認後に /add-driver で再登録して再検出する。",
            PlannedUtc = DateTimeOffset.UtcNow,
            Fingerprint = Fingerprints.ForPlan(published, published, package?.Version, false, false)
        };
    }

    public OperationResult Execute(ApprovalPlan plan, bool userApproved, ReleasePolicy policy)
    {
        if (!userApproved)
        {
            return Abort(plan, "承認されていない");
        }

        var deviceClass = ResolveClass(plan);
        if (!policy.MutationsAllowedFor(deviceClass))
        {
            return Abort(plan, "変更機能は機器クラスごとの復旧試験通過後に有効。現在は読み取り専用。");
        }

        var action = new ActionRecord
        {
            ActionId = plan.ActionId,
            Kind = plan.Kind,
            Target = plan.TargetId,
            ApprovedUtc = DateTimeOffset.UtcNow,
            Status = ActionStatus.Approved,
            PlanJson = JsonSerializer.Serialize(plan)
        };
        _store.InsertAction(action);

        var recheck = Refresh();
        if (!recheck.InvestigationComplete)
        {
            return Finish(action, ActionStatus.Aborted, "調査不足", null);
        }

        if (!_shared.TryRead(out var shared, out _))
        {
            return Finish(action, ActionStatus.Aborted, "共通台帳を読めない", null);
        }

        if (!MatchesPlan(plan, shared, out var mismatch))
        {
            return Finish(action, ActionStatus.Aborted, mismatch ?? "状態変更", null);
        }

        if (!_operations.IsElevated)
        {
            return Finish(action, ActionStatus.Aborted, "昇格拒否", null);
        }

        action.StartedUtc = DateTimeOffset.UtcNow;
        action.Status = ActionStatus.Running;
        _store.UpdateAction(action);

        try
        {
            return plan.Kind switch
            {
                ActionKind.RemoveRegistration => ExecuteRemove(action, plan),
                ActionKind.ExportBackup => ExecuteExport(action, plan),
                ActionKind.DeletePackage => ExecuteDelete(action, plan),
                ActionKind.RestorePackage => ExecuteRestore(action, plan),
                ActionKind.Rediscover => ExecuteRediscover(action, plan),
                _ => Finish(action, ActionStatus.Aborted, "未対応の操作", null)
            };
        }
        catch (Exception ex)
        {
            return Finish(action, ActionStatus.AwaitingRecheck, ex.Message, null);
        }
    }

    public void RecordDeviceCheck(string actionId, string notes, string? appliedVersion, uint? problemCode)
    {
        var action = _store.GetActions().FirstOrDefault(a => a.ActionId == actionId);
        if (action is null)
        {
            return;
        }

        action.DeviceCheckNotes = notes;
        action.AppliedVersion = appliedVersion;
        action.ProblemCodeAfter = problemCode;
        _store.UpdateAction(action);
    }

    private OperationResult ExecuteRemove(ActionRecord action, ApprovalPlan plan)
    {
        if (!InfNames.IsSafeInstanceId(plan.TargetId))
        {
            return Finish(action, ActionStatus.Aborted, "対象IDが不正", null);
        }

        var exit = _operations.RemoveDevice(plan.TargetId);
        Refresh();
        if (exit != 0 || DeviceStillRegistered(plan.TargetId))
        {
            return Finish(action, ActionStatus.Incomplete, "対象が残れば未完了", exit);
        }

        return Finish(action, ActionStatus.Succeeded, "登録を解除した。次の操作への同意には使わない。", exit);
    }

    private OperationResult ExecuteExport(ActionRecord action, ApprovalPlan plan)
    {
        if (string.IsNullOrWhiteSpace(plan.BackupFolder))
        {
            return Finish(action, ActionStatus.Aborted, "退避先不足", null);
        }

        if (!InfNames.IsPublishedInf(plan.PublishedInf))
        {
            return Finish(action, ActionStatus.Aborted, "INF不一致", null);
        }

        Directory.CreateDirectory(plan.BackupFolder);
        var exit = _operations.ExportDriver(plan.PublishedInf!, plan.BackupFolder);
        if (exit != 0)
        {
            return Finish(action, ActionStatus.Aborted, "退避失敗", exit);
        }

        var files = _operations.ListBackupFiles(plan.BackupFolder);
        if (files.Count == 0 || files.All(f => !f.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)))
        {
            return Finish(action, ActionStatus.Aborted, "欠落", exit);
        }

        var hashes = files.ToDictionary(f => f, f => _operations.HashFile(f), StringComparer.OrdinalIgnoreCase);
        var exportedInf = files.Select(Path.GetFileName).FirstOrDefault(n => n is not null && n.EndsWith(".inf", StringComparison.OrdinalIgnoreCase));
        if (exportedInf is null)
        {
            return Finish(action, ActionStatus.Aborted, "照合失敗", exit);
        }

        _store.InsertBackup(new BackupRecord
        {
            BackupId = Guid.NewGuid().ToString("N"),
            ActionId = action.ActionId,
            PublishedInf = plan.PublishedInf!,
            Folder = plan.BackupFolder,
            FileListJson = JsonSerializer.Serialize(files),
            HashJson = JsonSerializer.Serialize(hashes),
            Verified = true,
            CreatedUtc = DateTimeOffset.UtcNow
        });

        return Finish(action, ActionStatus.Succeeded, "退避と照合が完了した", exit);
    }

    private OperationResult ExecuteDelete(ActionRecord action, ApprovalPlan plan)
    {
        if (!InfNames.IsPublishedInf(plan.PublishedInf))
        {
            return Finish(action, ActionStatus.Aborted, "INF不一致", null);
        }

        var refs = ShareIndex.UsersOf(plan.PublishedInf, _store.GetDevices());
        if (refs.Count > 0)
        {
            return Finish(action, ActionStatus.Aborted, "参照あり", null);
        }

        var exit = _operations.DeleteDriver(plan.PublishedInf!);
        Refresh();
        if (exit != 0)
        {
            return Finish(action, ActionStatus.Incomplete, "パッケージ削除が完了していない", exit);
        }

        return Finish(action, ActionStatus.Succeeded, "パッケージを削除した", exit);
    }

    private OperationResult ExecuteRestore(ActionRecord action, ApprovalPlan plan)
    {
        var backup = _store.GetBackups().FirstOrDefault(b =>
            string.Equals(b.PublishedInf, plan.PublishedInf, StringComparison.OrdinalIgnoreCase) && b.Verified);
        if (backup is null)
        {
            return Finish(action, ActionStatus.Aborted, "退避ファイルがない", null);
        }

        var files = JsonSerializer.Deserialize<List<string>>(backup.FileListJson ?? "[]") ?? [];
        var hashes = JsonSerializer.Deserialize<Dictionary<string, string>>(backup.HashJson ?? "{}") ?? [];
        foreach (var file in files)
        {
            if (!File.Exists(file) || !hashes.TryGetValue(file, out var expected) || _operations.HashFile(file) != expected)
            {
                return Finish(action, ActionStatus.Aborted, "退避ファイルの照合に失敗した", null);
            }
        }

        var inf = files.First(f => f.EndsWith(".inf", StringComparison.OrdinalIgnoreCase));
        var exit = _operations.AddDriver(inf);
        Refresh();
        if (exit != 0)
        {
            return Finish(action, ActionStatus.Incomplete, "再登録が完了していない。メーカーの手順に移る。", exit);
        }

        return Finish(action, ActionStatus.Succeeded, "再登録した。機器の再接続と再検出を行う。元の版が選ばれない場合や付属ソフトが必要な場合はメーカーの手順に移る。", exit);
    }

    private OperationResult ExecuteRediscover(ActionRecord action, ApprovalPlan plan)
    {
        var exit = _operations.ScanDevices();
        var snap = Refresh();
        var device = _store.GetDevices().FirstOrDefault(d =>
            string.Equals(d.LastInf, plan.PublishedInf, StringComparison.OrdinalIgnoreCase) && d.LastPresent);
        action.AppliedVersion = device is null ? null : FindPackage(device.LastInf)?.Version;
        action.ProblemCodeAfter = device?.LastProblemCode;
        action.Verification = snap.InvestigationComplete ? "再走査済み" : "調査未完了";
        return Finish(action, exit == 0 ? ActionStatus.Succeeded : ActionStatus.Incomplete,
            "適用版と問題コードを再取得した。機器固有の動作確認を行う。", exit);
    }

    private bool MatchesPlan(ApprovalPlan plan, IReadOnlyList<SharedProtectionEntry> shared, out string? mismatch)
    {
        mismatch = null;
        var devices = _store.GetDevices();
        if (plan.Kind == ActionKind.RemoveRegistration)
        {
            var device = devices.FirstOrDefault(d => string.Equals(d.InstanceId, plan.TargetId, StringComparison.OrdinalIgnoreCase));
            if (device is null)
            {
                mismatch = "対象が消えた";
                return false;
            }

            if (device.LastPresent)
            {
                mismatch = "承認直後の再接続";
                return false;
            }

            var pkg = FindPackage(device.LastInf);
            var siblings = devices.Where(d => d.GroupKey == device.GroupKey).ToList();
            if (ProtectionPolicy.Reasons(device, pkg, shared, siblings).Count > 0)
            {
                mismatch = "保護設定";
                return false;
            }

            var fp = Fingerprints.ForPlan(device.InstanceId, device.LastInf, pkg?.Version, device.LastPresent, device.UserProtected);
            if (!string.Equals(fp, plan.Fingerprint, StringComparison.Ordinal))
            {
                mismatch = "状態変更";
                return false;
            }

            var refs = ShareIndex.UsersOf(device.LastInf, devices);
            if (refs.Count > plan.SharedInstanceIds.Count)
            {
                mismatch = "参照の増加";
                return false;
            }
        }
        else if (plan.Kind == ActionKind.DeletePackage)
        {
            var refs = ShareIndex.UsersOf(plan.PublishedInf, devices);
            if (refs.Count > 0)
            {
                mismatch = "参照あり";
                return false;
            }

            if (devices.Any(d => d.LastPresent && string.Equals(d.LastInf, plan.PublishedInf, StringComparison.OrdinalIgnoreCase)))
            {
                mismatch = "再接続";
                return false;
            }
        }

        return true;
    }

    private ScanApplyResult Refresh()
    {
        var snapshot = _inventory.Capture(includePackages: true);
        return _scanEngine.Apply(snapshot);
    }

    private DriverPackageInfo? FindPackage(string? inf)
    {
        if (string.IsNullOrWhiteSpace(inf))
        {
            return null;
        }

        var pkg = _store.LatestPackage(inf);
        if (pkg is null)
        {
            return null;
        }

        return new DriverPackageInfo
        {
            PublishedInf = pkg.PublishedInf,
            OriginalFileName = pkg.OriginalFileName,
            ProviderName = pkg.ProviderName,
            Version = pkg.Version,
            ClassName = pkg.ClassName,
            InBox = pkg.InBox,
            BootCritical = pkg.BootCritical,
            ContentHash = pkg.ContentHash
        };
    }

    private string? ResolveClass(ApprovalPlan plan)
    {
        if (plan.Kind == ActionKind.RemoveRegistration)
        {
            return _store.GetDevice(plan.TargetId)?.ClassName;
        }

        return FindPackage(plan.PublishedInf)?.ClassName
               ?? _store.GetDevices().FirstOrDefault(d => string.Equals(d.LastInf, plan.PublishedInf, StringComparison.OrdinalIgnoreCase))?.ClassName
               ?? "Unknown";
    }

    private bool DeviceStillRegistered(string instanceId)
    {
        var snapshot = _inventory.Capture(includePackages: false);
        return snapshot.Functions.Any(f => string.Equals(f.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));
    }

    private bool _inventoryPresent(string instanceId, bool presentOnly)
    {
        var snapshot = _inventory.Capture(includePackages: false);
        return snapshot.Functions.Any(f =>
            string.Equals(f.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase)
            && (!presentOnly || f.Present));
    }

    private OperationResult Abort(ApprovalPlan plan, string reason)
    {
        var action = new ActionRecord
        {
            ActionId = plan.ActionId,
            Kind = plan.Kind,
            Target = plan.TargetId,
            ApprovedUtc = DateTimeOffset.UtcNow,
            FinishedUtc = DateTimeOffset.UtcNow,
            Status = ActionStatus.Aborted,
            Reason = reason,
            PlanJson = JsonSerializer.Serialize(plan)
        };
        _store.InsertAction(action);
        return new OperationResult { Succeeded = false, Status = ActionStatus.Aborted, Message = reason, ActionId = plan.ActionId };
    }

    private OperationResult Finish(ActionRecord action, ActionStatus status, string reason, int? exit)
    {
        action.Status = status;
        action.Reason = reason;
        action.ExitCode = exit;
        action.FinishedUtc = DateTimeOffset.UtcNow;
        action.Verification ??= status == ActionStatus.Succeeded ? "終了値と再走査で確認" : reason;
        _store.UpdateAction(action);
        return new OperationResult
        {
            Succeeded = status == ActionStatus.Succeeded,
            Status = status,
            Message = reason,
            ExitCode = exit,
            ActionId = action.ActionId
        };
    }
}

public static class BackupVerifier
{
    public static bool Verify(IReadOnlyDictionary<string, string> expectedHashes, Func<string, string> hasher, Func<string, bool> exists)
    {
        foreach (var (path, hash) in expectedHashes)
        {
            if (!exists(path) || !string.Equals(hasher(path), hash, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return expectedHashes.Count > 0;
    }
}
