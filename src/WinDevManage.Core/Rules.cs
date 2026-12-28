using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WinDevManage.Core;

public static class ContainerGrouping
{
    private static readonly HashSet<string> Special = new(StringComparer.OrdinalIgnoreCase)
    {
        "",
        Guid.Empty.ToString(),
        "00000000-0000-0000-0000-000000000000",
        "ffffffff-ffff-ffff-ffff-ffffffffffff",
        "00000000-0000-0000-ffff-ffffffffffff"
    };

    public static bool IsUsable(string? containerId)
    {
        if (string.IsNullOrWhiteSpace(containerId))
        {
            return false;
        }

        var normalized = containerId.Trim().Trim('{', '}');
        return !Special.Contains(normalized);
    }

    public static string GroupKey(string instanceId, string? containerId) =>
        IsUsable(containerId)
            ? "container:" + containerId!.Trim().Trim('{', '}').ToLowerInvariant()
            : "function:" + instanceId;
}

public static class ObservationDisplay
{
    public static string PresenceText(PresenceState state) => state switch
    {
        PresenceState.Present => "接続中",
        PresenceState.Absent => "未接続",
        _ => "状態不明"
    };

    public static PresenceState GroupPresence(IEnumerable<DeviceRecord> functions, bool investigationComplete)
    {
        if (!investigationComplete)
        {
            return PresenceState.Unknown;
        }

        var list = functions.ToList();
        if (list.Count == 0)
        {
            return PresenceState.Unknown;
        }

        if (list.Any(f => f.LastPresent))
        {
            return PresenceState.Present;
        }

        return PresenceState.Absent;
    }

    public static string LastObservedText(DeviceRecord device)
    {
        if (device.EverSeenPresent && device.LastSeenPresentUtc is { } seen)
        {
            return seen.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        if (!device.EverSeenPresent)
        {
            return "観測開始から未接続";
        }

        return "不明";
    }

    public static string FirstObservedText(DeviceRecord device) =>
        device.FirstRegisteredUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public static string PreInstallLastConnectionText() => "不明";
}

public static class ProblemCatalog
{
    public const string FetchFailedText = "問題状態を取得できなかった";
    public const string NoRelatedLog = "関連ログなし";

    public static bool TryInterpret(bool statusFetchSucceeded, bool hasProblem, uint? problemCode, out uint code)
    {
        code = 0;
        if (!statusFetchSucceeded || !hasProblem || problemCode is null)
        {
            return false;
        }

        code = problemCode.Value;
        return true;
    }

    public static string DisplayText(bool statusFetchSucceeded, bool hasProblem, uint? problemCode)
    {
        if (!statusFetchSucceeded)
        {
            return FetchFailedText;
        }

        if (!TryInterpret(statusFetchSucceeded, hasProblem, problemCode, out var code))
        {
            return "問題なし（取得成功）";
        }

        return code switch
        {
            12 => "リソース競合の疑い",
            10 or 43 => "起動失敗／機器が問題を報告",
            28 => "ドライバー導入未完了",
            22 => "無効",
            45 => "現在未接続",
            _ => $"問題コード {code}"
        };
    }

    public static string FirstCheck(uint? code) => code switch
    {
        12 => "デバイスマネージャーで対象と資源を確認し、直前の機器追加と照合する。",
        10 or 43 => "ケーブル、電源、直前の版変更、メーカーの診断情報を確認する。",
        28 => "機器の型番と提供元が一致する配布元を確認する。削除操作は案内しない。",
        22 or 45 => "意図した無効化や取り外しの可能性を示し、障害通知と区別する。",
        _ => "デバイスマネージャーで対象の状態を確認する。"
    };

    public static bool SuggestsRemoval(uint? code) => code != 28;

    public static bool IsResourceConflictDisplay(string text) => text == "リソース競合の疑い";
}

public static class ProtectionPolicy
{
    private static readonly HashSet<string> ProtectedClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Computer", "Processor", "Firmware", "Volume", "VolumeSnapshot",
        "DiskDrive", "SCSIAdapter", "HDC", "hdc", "SCSIAdapter",
        "Net", "NetClient", "NetService", "NetTrans",
        "Keyboard", "Mouse", "HIDClass",
        "Display", "Monitor",
        "SecurityDevices", "SmartCardReader", "Biometric", "SoftwareComponent",
        "SoftwareDevice"
    };

    private static readonly HashSet<string> ProtectedGuids = new(StringComparer.OrdinalIgnoreCase)
    {
        "4d36e97d-e325-11ce-bfc1-08002be10318", // System
        "4d36e966-e325-11ce-bfc1-08002be10318", // Computer
        "50127dc3-0f36-415e-a6cc-4cb3be910b65", // Processor
        "f2e7dd72-6468-4e36-b6f1-6488f42c1b52", // Firmware
        "71a27cdd-812a-11d0-bec7-08002be2092f", // Volume
        "4d36e967-e325-11ce-bfc1-08002be10318", // DiskDrive
        "4d36e97b-e325-11ce-bfc1-08002be10318", // SCSIAdapter
        "4d36e96a-e325-11ce-bfc1-08002be10318", // HDC
        "4d36e972-e325-11ce-bfc1-08002be10318", // Net
        "4d36e96b-e325-11ce-bfc1-08002be10318", // Keyboard
        "4d36e96f-e325-11ce-bfc1-08002be10318", // Mouse
        "745a17a0-74d3-11d0-b6fe-00a0c90f57da", // HIDClass
        "4d36e968-e325-11ce-bfc1-08002be10318", // Display
        "4d36e96e-e325-11ce-bfc1-08002be10318", // Monitor
        "d94ee5d8-d189-4994-83d2-f68d7d41b0e6", // SecurityDevices
        "50dd5230-ba8a-11d1-bf5d-0000f805f530", // SmartCardReader
        "53d29ef7-377c-4d14-864b-eb3a85769359", // Biometric
    };

    public static IReadOnlyList<string> Reasons(
        DeviceRecord device,
        DriverPackageInfo? package,
        IReadOnlyCollection<SharedProtectionEntry> shared,
        IReadOnlyList<DeviceRecord> containerSiblings)
    {
        var reasons = new List<string>();
        if (device.UserProtected)
        {
            reasons.Add("利用者指定");
        }

        if (shared.Any(s => string.Equals(s.InstanceId, device.InstanceId, StringComparison.OrdinalIgnoreCase)))
        {
            reasons.Add("共通台帳の保護");
        }

        if (package?.BootCritical == true)
        {
            reasons.Add("起動必須");
        }

        if (IsProtectedClass(device.ClassName, device.ClassGuid))
        {
            reasons.Add(ClassReason(device.ClassName));
        }

        if (LooksVirtual(device))
        {
            reasons.Add("仮想基盤");
        }

        if (containerSiblings.Any(s =>
                !string.Equals(s.InstanceId, device.InstanceId, StringComparison.OrdinalIgnoreCase)
                && s.LastPresent))
        {
            reasons.Add("複合機器の一部が接続中");
        }

        if (HasChildren(device))
        {
            reasons.Add("子機能あり");
        }

        return reasons.Distinct().ToList();
    }

    public static bool IsProtected(
        DeviceRecord device,
        DriverPackageInfo? package,
        IReadOnlyCollection<SharedProtectionEntry> shared,
        IReadOnlyList<DeviceRecord> containerSiblings) =>
        Reasons(device, package, shared, containerSiblings).Count > 0;

    public static bool IsProtectedClass(string? className, string? classGuid)
    {
        if (!string.IsNullOrWhiteSpace(className) && ProtectedClasses.Contains(className))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(classGuid))
        {
            var g = classGuid.Trim().Trim('{', '}');
            return ProtectedGuids.Contains(g);
        }

        return false;
    }

    public static bool LooksVirtual(DeviceRecord device)
    {
        var hay = string.Join(' ', device.InstanceId, device.Enumerator, device.ClassName, device.FriendlyName, device.Description);
        return hay.Contains("VMBUS", StringComparison.OrdinalIgnoreCase)
               || hay.Contains("HYPERV", StringComparison.OrdinalIgnoreCase)
               || hay.Contains("VIRTUAL", StringComparison.OrdinalIgnoreCase)
               || string.Equals(device.Enumerator, "ROOT", StringComparison.OrdinalIgnoreCase)
                  && (device.InstanceId.Contains("VID", StringComparison.OrdinalIgnoreCase) == false)
                  && (device.ClassName?.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ?? false);
    }

    public static bool HasChildren(DeviceRecord device) =>
        !string.IsNullOrWhiteSpace(device.ChildIds);

    private static string ClassReason(string? className) => className switch
    {
        "Net" or "NetClient" or "NetService" or "NetTrans" => "ネットワーク",
        "DiskDrive" or "SCSIAdapter" or "HDC" or "Volume" or "VolumeSnapshot" => "ストレージ",
        "Keyboard" or "Mouse" or "HIDClass" => "入力",
        "Display" or "Monitor" => "表示",
        "SecurityDevices" or "SmartCardReader" or "Biometric" => "セキュリティ",
        _ => "システム"
    };
}

public static class CleanupEvaluator
{
    public const int LongAbsenceDays = 180;
    public const int RequiredSuccessfulScanDays = 30;

    public static CleanupCandidateView Evaluate(
        DeviceRecord device,
        IReadOnlyList<ScanRecord> scans,
        IReadOnlyList<BindingRecord> bindings,
        IReadOnlyList<DeviceRecord> allDevices,
        DriverPackageInfo? package,
        IReadOnlyCollection<SharedProtectionEntry> shared,
        DateTimeOffset nowUtc,
        bool investigationComplete)
    {
        var siblings = allDevices.Where(d => d.GroupKey == device.GroupKey).ToList();
        var reasons = ProtectionPolicy.Reasons(device, package, shared, siblings);
        var isProtected = reasons.Count > 0;
        var sharedWith = ShareIndex.UsersOf(device.LastInf, allDevices)
            .Where(id => !string.Equals(id, device.InstanceId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var first = device.FirstRegisteredUtc;
        var windowStart = nowUtc.AddDays(-LongAbsenceDays);
        var successfulDays = scans
            .Where(s => s.Complete && s.Success && s.FinishedUtc >= windowStart)
            .Select(s => DateOnly.FromDateTime(s.FinishedUtc.UtcDateTime))
            .Distinct()
            .ToList();

        var scanIds = scans
            .Where(s => s.Complete && s.Success && s.FinishedUtc >= windowStart)
            .Select(s => s.ScanId)
            .ToHashSet();

        var deviceBindings = bindings.Where(b =>
            scanIds.Contains(b.ScanId)
            && string.Equals(b.InstanceId, device.InstanceId, StringComparison.OrdinalIgnoreCase)).ToList();

        var absentOnAll = deviceBindings.Count > 0 && deviceBindings.All(b => !b.Present);
        var ageOk = nowUtc - first >= TimeSpan.FromDays(LongAbsenceDays);
        var daysOk = successfulDays.Count >= RequiredSuccessfulScanDays;

        CleanupReadiness readiness;
        string text;
        string evidence;

        if (isProtected)
        {
            readiness = CleanupReadiness.Protected;
            text = "保護対象";
            evidence = string.Join("、", reasons);
        }
        else if (!investigationComplete)
        {
            readiness = CleanupReadiness.NotEligible;
            text = "調査未完了";
            evidence = "全件走査または詳細調査が完了していないため、削除操作に進めない。";
        }
        else if (!ageOk || !daysOk)
        {
            readiness = CleanupReadiness.ObservationInsufficient;
            text = "観測不足";
            evidence = $"初回登録から{LongAbsenceDays}日、直近{LongAbsenceDays}日の正常な全件走査日が{RequiredSuccessfulScanDays}日必要。現在の走査日数は{successfulDays.Count}日。";
        }
        else if (absentOnAll && !device.LastPresent)
        {
            readiness = CleanupReadiness.LongAbsent;
            text = "長期未接続";
            evidence = $"初回登録から{LongAbsenceDays}日以上経過し、直近の正常な全件走査{successfulDays.Count}日すべてで未接続。";
        }
        else
        {
            readiness = CleanupReadiness.NotEligible;
            text = "整理候補ではない";
            evidence = "接続履歴または期間条件を満たさない。";
        }

        var dispositionReady = device.Disposition is UserDisposition.Discarded or UserDisposition.WillNotUse;
        if (!isProtected && dispositionReady && investigationComplete && readiness != CleanupReadiness.Protected)
        {
            if (readiness is CleanupReadiness.ObservationInsufficient or CleanupReadiness.NotEligible)
            {
                readiness = CleanupReadiness.ReadyForReview;
                text = "明示指定により審査対象";
                evidence += " 期間条件を満たさなくても、廃棄済みまたは今後使用しないの明示指定は審査に進める。保護・接続・参照の再確認は省略しない。";
            }
            else if (readiness == CleanupReadiness.LongAbsent)
            {
                readiness = CleanupReadiness.ReadyForReview;
                text = "登録解除の審査対象";
            }
        }
        else if (!isProtected && !dispositionReady && readiness == CleanupReadiness.LongAbsent)
        {
            text = "長期未接続（明示指定待ち）";
        }

        var canReview = !isProtected
                        && investigationComplete
                        && dispositionReady
                        && !device.LastPresent
                        && readiness == CleanupReadiness.ReadyForReview;

        var remainingRefs = sharedWith.Count;
        var dependencyUnknown = device.LastInfUnknown || package is null || package.IsExtensionOrFilter;
        var canDeletePackage = canReview
                               && remainingRefs == 0
                               && !dependencyUnknown
                               && package is { InBox: false, BootCritical: false };

        return new CleanupCandidateView
        {
            InstanceId = device.InstanceId,
            DisplayName = device.FriendlyName ?? device.Description ?? device.InstanceId,
            Readiness = readiness,
            ReadinessText = text,
            Evidence = evidence,
            ObservationGapNote = SpecNotes.MonitoringGap,
            Protected = isProtected,
            SharedWith = sharedWith,
            CanReviewRemoval = canReview,
            CanDeletePackage = canDeletePackage
        };
    }
}

public static class ShareIndex
{
    public static Dictionary<string, List<string>> Build(IEnumerable<DeviceRecord> devices)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices)
        {
            if (string.IsNullOrWhiteSpace(device.LastInf) || device.LastInfUnknown)
            {
                continue;
            }

            if (!map.TryGetValue(device.LastInf, out var list))
            {
                list = [];
                map[device.LastInf] = list;
            }

            list.Add(device.InstanceId);
        }

        return map;
    }

    public static IReadOnlyList<string> UsersOf(string? inf, IEnumerable<DeviceRecord> devices)
    {
        if (string.IsNullOrWhiteSpace(inf))
        {
            return [];
        }

        return devices
            .Where(d => d.StillRegistered && !d.LastInfUnknown && string.Equals(d.LastInf, inf, StringComparison.OrdinalIgnoreCase))
            .Select(d => d.InstanceId)
            .ToList();
    }
}

public static class SimilarDeviceMatcher
{
    public static string? FindPossibleMatch(DeviceRecord incoming, IEnumerable<DeviceRecord> existing)
    {
        var incomingKey = ModelKey(incoming);
        if (string.IsNullOrWhiteSpace(incomingKey))
        {
            return null;
        }

        foreach (var other in existing)
        {
            if (string.Equals(other.InstanceId, incoming.InstanceId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(ModelKey(other), incomingKey, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(other.InstanceId, incoming.InstanceId, StringComparison.OrdinalIgnoreCase))
            {
                return other.InstanceId;
            }
        }

        return null;
    }

    public static bool HoldBecauseProtectedModel(DeviceRecord incoming, IEnumerable<DeviceRecord> existing)
    {
        var key = ModelKey(incoming);
        return existing.Any(e =>
            e.UserProtected
            && string.Equals(ModelKey(e), key, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(e.InstanceId, incoming.InstanceId, StringComparison.OrdinalIgnoreCase));
    }

    public static string ModelKey(DeviceRecord d)
    {
        if (!string.IsNullOrWhiteSpace(d.HardwareIds))
        {
            return d.HardwareIds.Split('|', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        }

        return (d.FriendlyName ?? d.Description ?? "").Trim();
    }
}

public static class CapacityAggregator
{
    public static CapacitySummary Aggregate(
        IReadOnlyList<PackageFileRecord> files,
        IReadOnlyList<string> packageNames,
        long? freeBefore,
        long? freeAfter,
        bool rebootPending)
    {
        if (files.Count == 0)
        {
            return new CapacitySummary
            {
                Rows = packageNames.Select(p => Unavailable(p, "ファイル一覧が欠けている")).ToList(),
                GrandTotalText = "算出不可",
                Certainty = CapacityCertainty.Unavailable,
                FreeBytesBefore = freeBefore,
                FreeBytesAfter = freeAfter,
                FreeDeltaText = FormatDelta(freeBefore, freeAfter, rebootPending),
                RebootPending = rebootPending
            };
        }

        var missingIds = files.Any(f => f.IsRegularFile && (f.VolumeSerial is null || string.IsNullOrWhiteSpace(f.FileId)));
        if (missingIds)
        {
            return new CapacitySummary
            {
                Rows = packageNames.Select(p => new CapacityRow
                {
                    PublishedInf = p,
                    ExclusiveText = "算出不可",
                    SharedText = "算出不可",
                    TotalText = "算出不可",
                    Certainty = CapacityCertainty.Unavailable,
                    ScopeText = "ボリューム番号またはファイルIDが欠けているため重複を除けない",
                    ReleaseEstimateText = "解放量は未確定",
                    ExclusiveBytes = 0,
                    SharedBytes = 0
                }).ToList(),
                GrandTotalText = "算出不可",
                Certainty = CapacityCertainty.Unavailable,
                FreeBytesBefore = freeBefore,
                FreeBytesAfter = freeAfter,
                FreeDeltaText = FormatDelta(freeBefore, freeAfter, rebootPending),
                RebootPending = rebootPending
            };
        }

        var regular = files.Where(f => f.IsRegularFile).ToList();
        var identityToPackages = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var identitySize = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in regular)
        {
            var id = Identity(file);
            identitySize[id] = file.LogicalSize;
            if (!identityToPackages.TryGetValue(id, out var set))
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                identityToPackages[id] = set;
            }

            set.Add(file.PublishedInf);
        }

        var rows = new List<CapacityRow>();
        foreach (var package in packageNames)
        {
            long exclusive = 0;
            long shared = 0;
            foreach (var file in regular.Where(f => string.Equals(f.PublishedInf, package, StringComparison.OrdinalIgnoreCase)))
            {
                var id = Identity(file);
                var owners = identityToPackages[id];
                if (owners.Count == 1)
                {
                    exclusive += file.LogicalSize;
                }
                else
                {
                    shared += file.LogicalSize;
                }
            }

            var total = exclusive + shared;
            var text = shared > 0
                ? $"単独で参照する分{FormatMib(exclusive)}、共有{FormatMib(shared)}"
                : FormatMib(total);

            rows.Add(new CapacityRow
            {
                PublishedInf = package,
                ExclusiveText = FormatMib(exclusive),
                SharedText = FormatMib(shared),
                TotalText = text,
                Certainty = CapacityCertainty.Confirmed,
                ScopeText = "通常ファイルの論理サイズ。ボリューム番号とファイルIDで重複除去。",
                ReleaseEstimateText = "解放量は未確定",
                ExclusiveBytes = exclusive,
                SharedBytes = shared
            });
        }

        var uniqueTotal = identitySize.Values.Sum();
        return new CapacitySummary
        {
            Rows = rows,
            GrandTotalText = FormatMib(uniqueTotal),
            Certainty = CapacityCertainty.Confirmed,
            FreeBytesBefore = freeBefore,
            FreeBytesAfter = freeAfter,
            FreeDeltaText = FormatDelta(freeBefore, freeAfter, rebootPending),
            RebootPending = rebootPending
        };
    }

    public static string FormatMib(long bytes)
    {
        var mib = bytes / (1024d * 1024d);
        return mib.ToString("0.##", CultureInfo.InvariantCulture) + " MiB";
    }

    private static CapacityRow Unavailable(string package, string scope) => new()
    {
        PublishedInf = package,
        ExclusiveText = "算出不可",
        SharedText = "算出不可",
        TotalText = "算出不可",
        Certainty = CapacityCertainty.Unavailable,
        ScopeText = scope,
        ReleaseEstimateText = "解放量は未確定"
    };

    private static string Identity(PackageFileRecord file) =>
        $"{file.VolumeSerial}:{file.FileId}";

    private static string FormatDelta(long? before, long? after, bool rebootPending)
    {
        if (rebootPending)
        {
            return "再起動待ちのため次回に再測定する";
        }

        if (before is null || after is null)
        {
            return "空き容量差は未取得";
        }

        var delta = after.Value - before.Value;
        return $"実測参考値 {FormatMib(delta)}（退避先や並行処理の影響を含む）";
    }
}

public static class CsvExport
{
    public static string ExportLedger(IEnumerable<DeviceRecord> devices, bool redact = true)
    {
        var sb = new StringBuilder();
        sb.AppendLine("InstanceId,ContainerId,Class,Name,Purpose,Protected,FirstRegistered,LastSeenPresent,Serial");
        foreach (var d in devices)
        {
            var id = redact ? RedactId(d.InstanceId) : d.InstanceId;
            var serial = redact ? "" : d.SerialProtected ?? "";
            sb.AppendLine(string.Join(',',
                Csv(id),
                Csv(d.ContainerId),
                Csv(d.ClassName),
                Csv(d.FriendlyName ?? d.Description),
                Csv(d.Purpose),
                d.UserProtected ? "1" : "0",
                Csv(d.FirstRegisteredUtc.ToString("o")),
                Csv(d.LastSeenPresentUtc?.ToString("o")),
                Csv(serial)));
        }

        return sb.ToString();
    }

    public static string RedactId(string instanceId)
    {
        var parts = instanceId.Split('\\');
        if (parts.Length < 3)
        {
            return instanceId;
        }

        parts[^1] = "***";
        return string.Join('\\', parts);
    }

    public static string RedactPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        return Regex.Replace(path, @"\\Users\\[^\\]+", @"\Users\***", RegexOptions.IgnoreCase);
    }

    private static string Csv(string? value)
    {
        value ??= "";
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n'))
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        return value;
    }
}

public static class Retention
{
    public static readonly TimeSpan ScanHistory = TimeSpan.FromDays(400);
    public static readonly TimeSpan ActionHistory = TimeSpan.FromDays(365 * 2);
}

public static class InfNames
{
    private static readonly Regex Published = new(@"^oem\d+\.inf$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Instance = new(@"^[A-Za-z0-9_\\&ألف.#{}\-]+$".Replace("ألف", ""), RegexOptions.CultureInvariant);

    public static bool IsPublishedInf(string? name) =>
        !string.IsNullOrWhiteSpace(name) && Published.IsMatch(name.Trim());

    public static bool IsSafeInstanceId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 200)
        {
            return false;
        }

        if (id.Contains("..", StringComparison.Ordinal) || id.IndexOfAny(['"', '\'', ';', '|', '<', '>', '\n', '\r']) >= 0)
        {
            return false;
        }

        return id.All(ch => char.IsLetterOrDigit(ch) || ch is '\\' or '&' or '_' or '#' or '{' or '}' or '.' or '-' or '+');
    }

    public static string NormalizeInf(string? inf)
    {
        if (string.IsNullOrWhiteSpace(inf))
        {
            return "";
        }

        return Path.GetFileName(inf.Trim());
    }
}

public static class Fingerprints
{
    public static string ForPlan(string target, string? inf, string? version, bool present, bool userProtected)
    {
        var raw = $"{target}|{inf}|{version}|{present}|{userProtected}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }
}

public static class SetupApiLogParser
{
    public static IReadOnlyList<TimelineEvent> FindSections(string logText, string instanceId)
    {
        if (string.IsNullOrWhiteSpace(logText) || string.IsNullOrWhiteSpace(instanceId))
        {
            return [];
        }

        var events = new List<TimelineEvent>();
        var lines = logText.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (!line.Contains(instanceId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!line.Contains(">>>", StringComparison.Ordinal) && !line.Contains("[Device Install", StringComparison.OrdinalIgnoreCase)
                && !line.Contains(instanceId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            DateTimeOffset? stamp = null;
            for (var j = i; j < Math.Min(lines.Length, i + 8); j++)
            {
                stamp ??= TryParseStamp(lines[j]);
            }

            if (stamp is null)
            {
                continue;
            }

            events.Add(new TimelineEvent
            {
                AtUtc = stamp.Value,
                Kind = "インストール記録",
                Detail = line.Trim(),
                CauseConfirmed = false
            });
        }

        return events;
    }

    private static DateTimeOffset? TryParseStamp(string line)
    {
        var marker = "Section start ";
        var idx = line.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return null;
        }

        var raw = line[(idx + marker.Length)..].Trim();
        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dto))
        {
            return dto.ToUniversalTime();
        }

        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt))
        {
            return new DateTimeOffset(dt).ToUniversalTime();
        }

        return null;
    }
}

public static class PnpUtilOutputParser
{
    public static bool TryParseDriverFiles(string output, out List<(string PublishedInf, string Path)> files, out string? error)
    {
        files = [];
        error = null;
        if (string.IsNullOrWhiteSpace(output))
        {
            error = "一覧が空";
            return false;
        }

        string? current = null;
        var publishedHits = 0;
        foreach (var raw in output.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            var infMatch = Regex.Match(line, @"\b(oem\d+\.inf)\b", RegexOptions.IgnoreCase);
            if (infMatch.Success && LooksLikePublishedNameLine(line))
            {
                current = infMatch.Groups[1].Value.ToLowerInvariant();
                publishedHits++;
                continue;
            }

            if (current is null)
            {
                continue;
            }

            if (LooksLikePath(line))
            {
                files.Add((current, line));
            }
        }

        if (publishedHits == 0)
        {
            error = "公開INF名を解釈できない";
            return false;
        }

        return true;
    }

    private static bool LooksLikePublishedNameLine(string line)
    {
        if (LooksLikePath(line))
        {
            return false;
        }

        return line.Contains("oem", StringComparison.OrdinalIgnoreCase)
               && line.Contains(".inf", StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksLikePath(string line) =>
        Regex.IsMatch(line, @"^[A-Za-z]:\\") || line.StartsWith(@"\\", StringComparison.Ordinal);
}

public static class ForbiddenPnpUtil
{
    public static readonly string[] Flags = ["/force", "/uninstall", "/subtree", "/reboot"];

    public static bool ContainsForbidden(IEnumerable<string> args) =>
        args.Any(a => Flags.Contains(a, StringComparer.OrdinalIgnoreCase));
}
