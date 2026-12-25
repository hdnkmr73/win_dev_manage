using WinDevManage.Core;

namespace WinDevManage.Tests;

public class AcceptanceTests
{
    [Fact]
    public void T01_CompositeDevice_GroupsThreeFunctions_AndUpdatesLastSeen()
    {
        using var store = new LedgerStore(Fixtures.TempDb());
        var engine = new ScanEngine(store, new PassthroughProtector());
        var query = new LedgerQuery(store, new SharedProtectionStore(Fixtures.TempDb() + ".shared"));
        var container = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
        var t1 = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var connected = new[]
        {
            Fixtures.Fn(@"USB\VID_1234&PID_0001\A", true, container, name: "計測器"),
            Fixtures.Fn(@"USB\VID_1234&PID_0001\B", true, container, name: "計測器"),
            Fixtures.Fn(@"USB\VID_1234&PID_0001\C", true, container, name: "計測器")
        };

        engine.Apply(Fixtures.Snap(connected, at: t1));
        var ledger = query.GetLedger(true);
        Assert.Single(ledger);
        Assert.Equal(3, ledger[0].FunctionCount);

        var disconnected = connected.Select(f => Fixtures.Fn(f.InstanceId, false, container, name: "計測器")).ToArray();
        engine.Apply(Fixtures.Snap(disconnected, at: t1.AddHours(1)));
        var t3 = t1.AddHours(2);
        engine.Apply(Fixtures.Snap(connected, at: t3));

        ledger = query.GetLedger(true);
        Assert.Single(ledger);
        Assert.Equal(3, ledger[0].FunctionCount);
        Assert.Equal(3, store.GetDevices().Count);
        Assert.All(store.GetDevices(), d => Assert.Equal(t3, d.LastSeenPresentUtc));
    }

    [Fact]
    public void T02_OnlyCode12_IsResourceConflict_AndFetchFailureIsNotHealthy()
    {
        Assert.Equal("リソース競合の疑い", ProblemCatalog.DisplayText(true, true, 12));
        Assert.NotEqual("リソース競合の疑い", ProblemCatalog.DisplayText(true, true, 10));
        Assert.NotEqual("リソース競合の疑い", ProblemCatalog.DisplayText(true, true, 43));
        Assert.NotEqual("リソース競合の疑い", ProblemCatalog.DisplayText(true, true, 28));
        Assert.NotEqual("リソース競合の疑い", ProblemCatalog.DisplayText(true, true, 22));
        Assert.NotEqual("リソース競合の疑い", ProblemCatalog.DisplayText(true, true, 45));
        Assert.Equal(ProblemCatalog.FetchFailedText, ProblemCatalog.DisplayText(false, false, null));
        Assert.DoesNotContain("正常", ProblemCatalog.DisplayText(false, false, null));
        Assert.False(ProblemCatalog.SuggestsRemoval(28));
    }

    [Fact]
    public void T03_ScanDays29And30_ThenProtectionBlocksBoth()
    {
        using var store = new LedgerStore(Fixtures.TempDb());
        var engine = new ScanEngine(store, new PassthroughProtector());
        var shared = new SharedProtectionStore(Fixtures.TempDb() + ".shared");
        var start = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var id = @"USB\VID_0001&PID_0001\OLD";
        engine.Apply(Fixtures.Snap([Fixtures.Fn(id, false, name: "変換器")], at: start));

        SeedSuccessfulAbsentDays(engine, id, start, 28);
        var device = store.GetDevice(id)!;
        var scans = store.GetScans();
        var bindings = store.GetBindings();
        var view29 = CleanupEvaluator.Evaluate(device, scans, bindings, store.GetDevices(), Fixtures.Pkg("oem10.inf"), [], start.AddDays(180), true);
        Assert.Equal(29, scans.Where(s => s.Complete).Select(s => s.FinishedUtc.UtcDateTime.Date).Distinct().Count());
        Assert.Equal(CleanupReadiness.ObservationInsufficient, view29.Readiness);

        engine.Apply(Fixtures.Snap([Fixtures.Fn(id, false, name: "変換器")], at: start.AddDays(29)));
        device = store.GetDevice(id)!;
        var view30 = CleanupEvaluator.Evaluate(device, store.GetScans(), store.GetBindings(), store.GetDevices(), Fixtures.Pkg("oem10.inf"), [], start.AddDays(180), true);
        Assert.Equal(CleanupReadiness.LongAbsent, view30.Readiness);

        device.UserProtected = true;
        store.UpsertDevice(device);
        var blocked29 = CleanupEvaluator.Evaluate(store.GetDevice(id)!, store.GetScans(), store.GetBindings(), store.GetDevices(), Fixtures.Pkg("oem10.inf"), [], start.AddDays(180), true);
        Assert.True(blocked29.Protected);
        Assert.False(blocked29.CanReviewRemoval);
        Assert.False(blocked29.CanDeletePackage);
    }

    [Fact]
    public void T04_SharedInf_AllowsRemovingConverterRegistration_ButRefusesPackageDelete()
    {
        using var store = new LedgerStore(Fixtures.TempDb());
        var engine = new ScanEngine(store, new PassthroughProtector());
        var converter = @"USB\VID_0001&PID_0002\CONV";
        var meter = @"USB\VID_0001&PID_0003\METER";
        engine.Apply(Fixtures.Snap(
        [
            Fixtures.Fn(converter, false, inf: "oem20.inf", name: "変換器"),
            Fixtures.Fn(meter, false, inf: "oem20.inf", name: "計測器")
        ], [Fixtures.Pkg("oem20.inf")]));

        var meterRec = store.GetDevice(meter)!;
        meterRec.UserProtected = true;
        meterRec.Purpose = "研究用・保護";
        store.UpsertDevice(meterRec);

        var conv = store.GetDevice(converter)!;
        conv.Disposition = UserDisposition.Discarded;
        store.UpsertDevice(conv);

        var shared = new SharedProtectionStore(Fixtures.TempDb() + ".shared");
        var inventory = new FakeInventory
        {
            Next = Fixtures.Snap(
            [
                Fixtures.Fn(converter, false, inf: "oem20.inf", name: "変換器"),
                Fixtures.Fn(meter, false, inf: "oem20.inf", name: "計測器")
            ], [Fixtures.Pkg("oem20.inf")])
        };
        var ops = new FakeOperations();
        ops.Registered.Add(converter);
        ops.Registered.Add(meter);
        var mutations = new MutationService(store, shared, inventory, ops, engine);

        var removePlan = mutations.BuildPlan(ActionKind.RemoveRegistration, converter, null, out var removeError);
        Assert.Null(removeError);
        Assert.NotNull(removePlan);

        var deletePlan = mutations.BuildPlan(ActionKind.DeletePackage, "oem20.inf", null, out var deleteError);
        Assert.Null(deletePlan);
        Assert.Equal("参照あり", deleteError);
    }

    [Fact]
    public void T05_SharedCapacity_DedupesTo160Mib_AndRefusesWhenIdsMissing()
    {
        const long mib = 1024 * 1024;
        var files = new List<PackageFileRecord>();
        for (var i = 0; i < 40; i++)
        {
            files.Add(File("oem1.inf", "shared-" + i, 2 * mib, 1, "S" + i));
            files.Add(File("oem2.inf", "shared-" + i, 2 * mib, 1, "S" + i));
        }

        for (var i = 0; i < 20; i++)
        {
            files.Add(File("oem1.inf", "a-" + i, 2 * mib, 1, "A" + i));
            files.Add(File("oem2.inf", "b-" + i, 2 * mib, 1, "B" + i));
        }

        var summary = CapacityAggregator.Aggregate(files, ["oem1.inf", "oem2.inf"], 100, 100, false);
        Assert.Equal(CapacityCertainty.Confirmed, summary.Certainty);
        Assert.Equal("160 MiB", summary.GrandTotalText);
        Assert.Contains("単独で参照する分40 MiB", summary.Rows[0].TotalText);
        Assert.Contains("共有80 MiB", summary.Rows[0].TotalText);

        var broken = files.Select(f => new PackageFileRecord
        {
            PublishedInf = f.PublishedInf,
            Path = f.Path,
            LogicalSize = f.LogicalSize,
            VolumeSerial = null,
            FileId = null,
            IsRegularFile = true
        }).ToList();
        var unavailable = CapacityAggregator.Aggregate(broken, ["oem1.inf", "oem2.inf"], 100, 100, false);
        Assert.Equal(CapacityCertainty.Unavailable, unavailable.Certainty);
        Assert.Equal("算出不可", unavailable.GrandTotalText);
    }

    [Fact]
    public void T06_BackupFail_ElevationDenied_AndReconnect_AbortAndRecord()
    {
        using var store = new LedgerStore(Fixtures.TempDb());
        var engine = new ScanEngine(store, new PassthroughProtector());
        var id = @"USB\VID_0001&PID_0009\X";
        engine.Apply(Fixtures.Snap([Fixtures.Fn(id, false, inf: "oem30.inf", name: "変換器")], [Fixtures.Pkg("oem30.inf")]));
        var device = store.GetDevice(id)!;
        device.Disposition = UserDisposition.Discarded;
        store.UpsertDevice(device);

        var shared = new SharedProtectionStore(Fixtures.TempDb() + ".shared");
        var inventory = new FakeInventory { Next = Fixtures.Snap([Fixtures.Fn(id, false, inf: "oem30.inf", name: "変換器")], [Fixtures.Pkg("oem30.inf")]) };
        var ops = new FakeOperations { FailExport = true };
        ops.Registered.Add(id);
        var mutations = new MutationService(store, shared, inventory, ops, engine);
        var policy = AllowUsb();

        var exportPlan = mutations.BuildPlan(ActionKind.ExportBackup, "oem30.inf", ops.BackupRoot, out _)!;
        var exportResult = mutations.Execute(exportPlan, true, policy);
        Assert.False(exportResult.Succeeded);
        Assert.Contains(store.GetActions(), a => a.Reason != null && a.Reason.Contains("退避失敗") && a.Target.Contains("oem30"));

        ops.FailExport = false;
        ops.IsElevated = false;
        var removePlan = mutations.BuildPlan(ActionKind.RemoveRegistration, id, null, out _)!;
        var elev = mutations.Execute(removePlan, true, policy);
        Assert.False(elev.Succeeded);
        Assert.Contains(store.GetActions(), a => a.Reason == "昇格拒否" && a.Target == id);

        ops.IsElevated = true;
        var plan = mutations.BuildPlan(ActionKind.RemoveRegistration, id, null, out _)!;
        inventory.Next = Fixtures.Snap([Fixtures.Fn(id, true, inf: "oem30.inf", name: "変換器")], [Fixtures.Pkg("oem30.inf")]);
        var reconnect = mutations.Execute(plan, true, policy);
        Assert.False(reconnect.Succeeded);
        Assert.Contains(store.GetActions(), a => a.Target == id && (a.Reason ?? "").Contains("再接続"));
    }

    [Fact]
    public void T07_RemoveExportDeleteRestoreRediscover_RecordsVersionAndCheck()
    {
        using var store = new LedgerStore(Fixtures.TempDb());
        var engine = new ScanEngine(store, new PassthroughProtector());
        var id = @"USB\VID_0001&PID_0010\Y";
        var snapAbsent = Fixtures.Snap([Fixtures.Fn(id, false, inf: "oem40.inf", name: "計測器")], [Fixtures.Pkg("oem40.inf", version: "2.0.0.0")]);
        engine.Apply(snapAbsent);
        var device = store.GetDevice(id)!;
        device.Disposition = UserDisposition.WillNotUse;
        store.UpsertDevice(device);

        var shared = new SharedProtectionStore(Fixtures.TempDb() + ".shared");
        var inventory = new FakeInventory { Next = snapAbsent };
        var ops = new FakeOperations();
        ops.Registered.Add(id);
        ops.Packages["oem40.inf"] = "2.0.0.0";
        var mutations = new MutationService(store, shared, inventory, ops, engine);
        var policy = AllowUsb();

        var remove = mutations.BuildPlan(ActionKind.RemoveRegistration, id, null, out var e1);
        Assert.Null(e1);
        inventory.Next = Fixtures.Snap([], [Fixtures.Pkg("oem40.inf", version: "2.0.0.0")]);
        Assert.True(mutations.Execute(remove!, true, policy).Succeeded);

        var export = mutations.BuildPlan(ActionKind.ExportBackup, "oem40.inf", ops.BackupRoot, out _)!;
        Assert.True(mutations.Execute(export, true, policy).Succeeded);

        var delete = mutations.BuildPlan(ActionKind.DeletePackage, "oem40.inf", null, out var e2);
        Assert.Null(e2);
        Assert.True(mutations.Execute(delete!, true, policy).Succeeded);

        var restore = mutations.BuildPlan(ActionKind.RestorePackage, "oem40.inf", ops.BackupRoot, out _)!;
        Assert.True(mutations.Execute(restore, true, policy).Succeeded);

        inventory.Next = Fixtures.Snap([Fixtures.Fn(id, true, inf: "oem40.inf", name: "計測器")], [Fixtures.Pkg("oem40.inf", version: "2.0.0.0")]);
        var rediscover = mutations.BuildPlan(ActionKind.Rediscover, "oem40.inf", ops.BackupRoot, out _)!;
        var rediscoverResult = mutations.Execute(rediscover, true, policy);
        Assert.True(rediscoverResult.Succeeded);
        mutations.RecordDeviceCheck(rediscoverResult.ActionId!, "実機で計測できた", "2.0.0.0", 0);
        var recorded = store.GetActions().First(a => a.ActionId == rediscoverResult.ActionId);
        Assert.Equal("実機で計測できた", recorded.DeviceCheckNotes);
        Assert.Equal("2.0.0.0", recorded.AppliedVersion);
    }

    [Fact]
    public void FailedFullScan_DoesNotCommitBindings()
    {
        using var store = new LedgerStore(Fixtures.TempDb());
        var engine = new ScanEngine(store, new PassthroughProtector());
        var result = engine.Apply(new ScanSnapshot
        {
            StartedUtc = DateTimeOffset.UtcNow,
            FinishedUtc = DateTimeOffset.UtcNow,
            AllDevicesSucceeded = false,
            PresentDevicesSucceeded = false,
            HotplugDetected = false,
            PackageEnumerationAttempted = false,
            PackageEnumerationSucceeded = false,
            Functions = [],
            Packages = [],
            IncompleteReason = "全件取得に失敗"
        });
        Assert.False(result.BindingsCommitted);
        Assert.Empty(store.GetBindings());
    }

    [Fact]
    public void EmptyContainerId_IsNotMerged()
    {
        Assert.False(ContainerGrouping.IsUsable(null));
        Assert.False(ContainerGrouping.IsUsable(Guid.Empty.ToString()));
        Assert.NotEqual(
            ContainerGrouping.GroupKey("A", Guid.Empty.ToString()),
            ContainerGrouping.GroupKey("B", Guid.Empty.ToString()));
    }

    [Fact]
    public void Csv_RedactsSerialByDefault()
    {
        var csv = CsvExport.ExportLedger(
        [
            new DeviceRecord
            {
                InstanceId = @"USB\VID_1234&PID_0001\SERIAL123",
                GroupKey = "function:x",
                FirstRegisteredUtc = DateTimeOffset.UtcNow,
                SerialProtected = "SERIAL123"
            }
        ]);
        Assert.DoesNotContain("SERIAL123", csv);
        Assert.Contains("***", csv);
    }

    private static void SeedSuccessfulAbsentDays(ScanEngine engine, string id, DateTimeOffset start, int extraDays)
    {
        for (var i = 1; i <= extraDays; i++)
        {
            engine.Apply(Fixtures.Snap([Fixtures.Fn(id, false, name: "変換器")], at: start.AddDays(i)));
        }
    }

    private static PackageFileRecord File(string inf, string path, long size, ulong volume, string fileId) => new()
    {
        PublishedInf = inf,
        Path = path,
        LogicalSize = size,
        VolumeSerial = volume,
        FileId = fileId,
        IsRegularFile = true
    };

    private static ReleasePolicy AllowUsb() => new()
    {
        EnabledClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "USB", "Unknown" }
    };
}
