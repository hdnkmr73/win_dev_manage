namespace WinDevManage.Core;

public interface IDeviceInventory
{
    ScanSnapshot Capture(bool includePackages);
}

public interface ISecretProtector
{
    string Protect(string plain);
    string Unprotect(string protectedValue);
}

public sealed class PassthroughProtector : ISecretProtector
{
    public string Protect(string plain) => plain;
    public string Unprotect(string protectedValue) => protectedValue;
}

public sealed class ScanApplyResult
{
    public required bool BindingsCommitted { get; init; }
    public required bool InvestigationComplete { get; init; }
    public required string StatusText { get; init; }
    public long? ScanId { get; init; }
}

public sealed class ScanEngine
{
    private readonly LedgerStore _store;
    private readonly ISecretProtector _protector;

    public ScanEngine(LedgerStore store, ISecretProtector protector)
    {
        _store = store;
        _protector = protector;
    }

    public ScanApplyResult Apply(ScanSnapshot snapshot)
    {
        if (!snapshot.AllDevicesSucceeded)
        {
            _store.InsertScan(new ScanRecord
            {
                StartedUtc = snapshot.StartedUtc,
                FinishedUtc = snapshot.FinishedUtc,
                Success = false,
                Complete = false,
                IncompleteReason = snapshot.IncompleteReason ?? "全件取得に失敗したため差分を確定しない"
            }, []);

            return new ScanApplyResult
            {
                BindingsCommitted = false,
                InvestigationComplete = false,
                StatusText = "調査未完了"
            };
        }

        var now = snapshot.FinishedUtc;
        var existing = _store.GetDevices().ToDictionary(d => d.InstanceId, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var bindings = new List<BindingRecord>();
        var incomplete = !snapshot.IsComplete;
        var reason = snapshot.IncompleteReason;

        foreach (var fn in snapshot.Functions)
        {
            if (string.IsNullOrWhiteSpace(fn.InstanceId))
            {
                incomplete = true;
                reason ??= "対象の情報が欠けた";
                continue;
            }

            seen.Add(fn.InstanceId);
            existing.TryGetValue(fn.InstanceId, out var current);
            var inf = InfNames.NormalizeInf(fn.DriverInfPath);
            var infUnknown = string.IsNullOrWhiteSpace(inf);
            var record = current ?? new DeviceRecord
            {
                InstanceId = fn.InstanceId,
                GroupKey = ContainerGrouping.GroupKey(fn.InstanceId, fn.ContainerId),
                FirstRegisteredUtc = now
            };

            if (current is null)
            {
                var related = SimilarDeviceMatcher.FindPossibleMatch(ToProbe(fn, record), existing.Values);
                record.PossibleRelatedInstanceId = related;
                record.IdentityConfirmed = related is null;
            }

            record.ContainerId = fn.ContainerId;
            record.GroupKey = ContainerGrouping.GroupKey(fn.InstanceId, fn.ContainerId);
            record.ClassName = fn.ClassName;
            record.ClassGuid = fn.ClassGuid;
            record.FriendlyName = fn.FriendlyName;
            record.Description = fn.Description;
            record.Manufacturer = fn.Manufacturer;
            record.HardwareIds = string.Join('|', fn.HardwareIds);
            record.Enumerator = fn.Enumerator;
            record.ParentId = fn.ParentId;
            record.ChildIds = string.Join('|', fn.ChildIds);
            record.LastPresent = fn.Present;
            record.StillRegistered = true;
            record.LastInf = infUnknown ? null : inf;
            record.LastInfUnknown = infUnknown;
            record.LastProblemFetchOk = fn.StatusFetchSucceeded;
            record.LastProblemCode = ProblemCatalog.TryInterpret(fn.StatusFetchSucceeded, fn.HasProblem, fn.ProblemCode, out var code)
                ? code
                : null;

            if (!string.IsNullOrWhiteSpace(fn.Serial))
            {
                record.SerialProtected = _protector.Protect(fn.Serial);
            }

            if (fn.Present)
            {
                record.EverSeenPresent = true;
                record.LastSeenPresentUtc = now;
            }
            else if (record.FirstSeenAbsentUtc is null)
            {
                record.FirstSeenAbsentUtc = now;
            }

            if (!fn.StatusFetchSucceeded)
            {
                incomplete = true;
                reason ??= "対象の情報が欠けた";
            }

            _store.UpsertDevice(record);
            bindings.Add(new BindingRecord
            {
                InstanceId = fn.InstanceId,
                Present = fn.Present,
                InfName = infUnknown ? null : inf,
                InfUnknown = infUnknown,
                ProblemCode = record.LastProblemCode,
                ProblemFetchOk = fn.StatusFetchSucceeded
            });
        }

        foreach (var leftover in existing.Values.Where(d => !seen.Contains(d.InstanceId)))
        {
            leftover.LastPresent = false;
            leftover.StillRegistered = false;
            leftover.FirstSeenAbsentUtc ??= now;
            _store.UpsertDevice(leftover);
            bindings.Add(new BindingRecord
            {
                InstanceId = leftover.InstanceId,
                Present = false,
                InfName = leftover.LastInf,
                InfUnknown = leftover.LastInfUnknown,
                ProblemCode = leftover.LastProblemCode,
                ProblemFetchOk = leftover.LastProblemFetchOk
            });
        }

        if (snapshot.PackageEnumerationAttempted && snapshot.PackageEnumerationSucceeded)
        {
            ApplyPackages(snapshot.Packages, now);
        }
        else if (snapshot.PackageEnumerationAttempted)
        {
            incomplete = true;
            reason ??= "DISMが使えない";
        }

        var complete = !incomplete && snapshot.PresentDevicesSucceeded && !snapshot.HotplugDetected;
        var scanId = _store.InsertScan(new ScanRecord
        {
            StartedUtc = snapshot.StartedUtc,
            FinishedUtc = snapshot.FinishedUtc,
            Success = snapshot.AllDevicesSucceeded && snapshot.PresentDevicesSucceeded,
            Complete = complete,
            IncompleteReason = complete ? null : reason ?? "調査未完了"
        }, bindings);

        _store.PurgeHistory(now);

        return new ScanApplyResult
        {
            BindingsCommitted = true,
            InvestigationComplete = complete,
            StatusText = complete ? "走査完了" : "調査未完了",
            ScanId = scanId
        };
    }

    private void ApplyPackages(IReadOnlyList<DriverPackageInfo> packages, DateTimeOffset now)
    {
        foreach (var pkg in packages)
        {
            var latest = _store.LatestPackage(pkg.PublishedInf);
            var generation = 1;
            if (latest is not null)
            {
                var same = string.Equals(latest.Version, pkg.Version, StringComparison.OrdinalIgnoreCase)
                           && string.Equals(latest.ProviderName, pkg.ProviderName, StringComparison.OrdinalIgnoreCase)
                           && string.Equals(latest.OriginalFileName, pkg.OriginalFileName, StringComparison.OrdinalIgnoreCase);
                generation = same ? latest.Generation : latest.Generation + 1;
            }

            _store.UpsertPackage(new PackageRecord
            {
                PublishedInf = pkg.PublishedInf,
                Generation = generation,
                OriginalFileName = pkg.OriginalFileName,
                ProviderName = pkg.ProviderName,
                Version = pkg.Version,
                ContentHash = pkg.ContentHash,
                InBox = pkg.InBox,
                BootCritical = pkg.BootCritical,
                ClassName = pkg.ClassName,
                FirstSeenUtc = latest is not null && generation == latest.Generation ? latest.FirstSeenUtc : now,
                LastSeenUtc = now
            });
        }
    }

    private static DeviceRecord ToProbe(EnumeratedFunction fn, DeviceRecord record)
    {
        record.FriendlyName = fn.FriendlyName;
        record.Description = fn.Description;
        record.HardwareIds = string.Join('|', fn.HardwareIds);
        return record;
    }
}

public sealed class LedgerQuery
{
    private readonly LedgerStore _store;
    private readonly SharedProtectionStore _shared;

    public LedgerQuery(LedgerStore store, SharedProtectionStore shared)
    {
        _store = store;
        _shared = shared;
    }

    public IReadOnlyList<LedgerDeviceView> GetLedger(bool investigationComplete)
    {
        var devices = _store.GetDevices();
        var tags = devices.ToDictionary(d => d.InstanceId, d => _store.GetTags(d.InstanceId), StringComparer.OrdinalIgnoreCase);
        return devices
            .GroupBy(d => d.GroupKey)
            .Select(g =>
            {
                var functions = g.ToList();
                var presence = ObservationDisplay.GroupPresence(functions, investigationComplete);
                var first = functions.Min(f => f.FirstRegisteredUtc);
                var lastPresent = functions.Where(f => f.LastSeenPresentUtc is not null).Select(f => f.LastSeenPresentUtc!.Value).DefaultIfEmpty().Max();
                var anySeen = functions.Any(f => f.EverSeenPresent);
                var purpose = string.Join("、", functions.SelectMany(f => tags[f.InstanceId]).Concat(functions.Select(f => f.Purpose).Where(p => !string.IsNullOrWhiteSpace(p))!).Distinct());
                var isProtected = functions.Any(f => f.UserProtected) || functions.Any(f => !string.IsNullOrWhiteSpace(f.ProtectionReasons));
                var relation = functions.Select(f => f.PossibleRelatedInstanceId).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x) && functions.Any(fn => !fn.IdentityConfirmed));
                var display = functions.Select(f => f.FriendlyName ?? f.Description).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? functions[0].InstanceId;
                var model = functions.Select(f => f.Description ?? f.FriendlyName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? display;
                var lastText = anySeen && lastPresent != default
                    ? lastPresent.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                    : functions.All(f => !f.EverSeenPresent) ? "観測開始から未接続" : "不明";

                return new LedgerDeviceView
                {
                    GroupKey = g.Key,
                    DisplayName = display!,
                    Model = model!,
                    Presence = presence,
                    PresenceText = ObservationDisplay.PresenceText(presence),
                    FirstObservedText = first.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                    LastObservedText = lastText,
                    PurposeText = string.IsNullOrWhiteSpace(purpose) ? "未設定" : purpose,
                    ProtectionText = isProtected ? "保護" : "なし",
                    Protected = isProtected,
                    FunctionCount = functions.Count,
                    Functions = functions,
                    PossibleRelationText = relation is null ? null : "関連の可能性"
                };
            })
            .OrderBy(v => v.DisplayName)
            .ToList();
    }

    public IReadOnlyList<ProblemView> GetProblems(string? setupApiLog)
    {
        var devices = _store.GetDevices();
        var scans = _store.GetScans();
        var bindings = _store.GetBindings();
        var views = new List<ProblemView>();

        foreach (var device in devices)
        {
            var interpreted = ProblemCatalog.TryInterpret(device.LastProblemFetchOk, device.LastProblemCode is not null, device.LastProblemCode, out var code);
            var failed = !device.LastProblemFetchOk;
            if (!interpreted && !failed)
            {
                continue;
            }

            var timeline = new List<TimelineEvent>();
            foreach (var binding in bindings.Where(b => string.Equals(b.InstanceId, device.InstanceId, StringComparison.OrdinalIgnoreCase)))
            {
                var scan = scans.FirstOrDefault(s => s.ScanId == binding.ScanId);
                if (scan is null)
                {
                    continue;
                }

                timeline.Add(new TimelineEvent
                {
                    AtUtc = scan.FinishedUtc,
                    Kind = "構成変更",
                    Detail = $"接続={(binding.Present ? "あり" : "なし")} INF={(binding.InfUnknown ? "参照不明" : binding.InfName)} 問題={(binding.ProblemFetchOk ? binding.ProblemCode?.ToString() ?? "なし" : "取得失敗")}",
                    CauseConfirmed = false
                });
            }

            var logEvents = SetupApiLogParser.FindSections(setupApiLog ?? "", device.InstanceId);
            if (logEvents.Count == 0)
            {
                timeline.Add(new TimelineEvent
                {
                    AtUtc = DateTimeOffset.UtcNow,
                    Kind = "インストール記録",
                    Detail = ProblemCatalog.NoRelatedLog,
                    CauseConfirmed = false
                });
            }
            else
            {
                timeline.AddRange(logEvents);
            }

            timeline = timeline.OrderBy(t => t.AtUtc).ToList();
            views.Add(new ProblemView
            {
                InstanceId = device.InstanceId,
                DisplayName = device.FriendlyName ?? device.Description ?? device.InstanceId,
                Present = device.LastPresent,
                ProblemText = failed
                    ? ProblemCatalog.FetchFailedText
                    : ProblemCatalog.DisplayText(true, true, code),
                FirstCheck = failed ? "取得失敗を正常と扱わない。再走査する。" : ProblemCatalog.FirstCheck(code),
                StatusFetchFailed = failed,
                ProblemCode = failed ? null : code,
                Timeline = timeline,
                SuggestsRemoval = !failed && ProblemCatalog.SuggestsRemoval(code)
            });
        }

        return views
            .OrderByDescending(v => v.Present)
            .ThenBy(v => v.DisplayName)
            .ToList();
    }

    public IReadOnlyList<CleanupCandidateView> GetCleanupCandidates(bool investigationComplete, DateTimeOffset nowUtc)
    {
        if (!_shared.TryRead(out var shared, out _))
        {
            shared = [];
            investigationComplete = false;
        }

        var devices = _store.GetDevices();
        var scans = _store.GetScans();
        var bindings = _store.GetBindings();
        var packages = _store.GetPackages();

        return devices.Select(device =>
        {
            var pkg = string.IsNullOrWhiteSpace(device.LastInf)
                ? null
                : packages.Where(p => string.Equals(p.PublishedInf, device.LastInf, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(p => p.Generation)
                    .Select(p => new DriverPackageInfo
                    {
                        PublishedInf = p.PublishedInf,
                        OriginalFileName = p.OriginalFileName,
                        ProviderName = p.ProviderName,
                        Version = p.Version,
                        ClassName = p.ClassName,
                        InBox = p.InBox,
                        BootCritical = p.BootCritical,
                        ContentHash = p.ContentHash
                    })
                    .FirstOrDefault();

            return CleanupEvaluator.Evaluate(device, scans, bindings, devices, pkg, shared, nowUtc, investigationComplete);
        }).ToList();
    }
}
