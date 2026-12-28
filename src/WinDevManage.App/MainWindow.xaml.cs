using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using WinDevManage.Core;
using WinDevManage.Windows;

namespace WinDevManage.App;

public partial class MainWindow : Window
{
    private readonly LedgerStore _store;
    private readonly SharedProtectionStore _shared;
    private readonly ScanEngine _scan;
    private readonly LedgerQuery _query;
    private readonly DispatcherTimer _periodic;
    private DeviceChangeWatcher? _watcher;
    private bool _investigationComplete;
    private bool _ledgerScanComplete;
    private string? _setupLog;
    private LedgerDeviceView? _selectedLedger;
    private CleanupCandidateView? _selectedCleanup;
    private string? _lastActionId;
    private CapacitySummary? _capacity;

    public MainWindow()
    {
        InitializeComponent();
        AppPaths.EnsureUserDirectories();
        _store = new LedgerStore(AppPaths.UserDatabase);
        _store.MarkInterruptedActions();
        _shared = new SharedProtectionStore(AppPaths.SharedDatabase);
        _scan = new ScanEngine(_store, new DpapiProtector());
        _query = new LedgerQuery(_store, _shared);
        _periodic = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
        _periodic.Tick += (_, _) => RunScan(elevated: false, reason: "定期照合");
        Loaded += OnLoaded;
        Closed += OnClosed;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!OsGuard.IsSupportedTarget(out var osMessage))
        {
            BannerText.Text = osMessage;
        }
        else
        {
            BannerText.Text = osMessage + " " + BannerText.Text;
        }

        _watcher = new DeviceChangeWatcher(() => Dispatcher.Invoke(() => RunScan(false, "機器変更通知")));
        if (!_watcher.Start(out var error))
        {
            StatusText.Text = error;
        }

        RunScan(false, "初回走査");
        _periodic.Start();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _periodic.Stop();
        _watcher?.Dispose();
        _store.Dispose();
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            Dispatcher.Invoke(() => RunScan(false, "復帰時の全件照合"));
        }
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => RunScan(false, "手動更新");

    private void OnElevatedScan(object sender, RoutedEventArgs e) => RunScan(true, "詳細調査");

    private void RunScan(bool elevated, string reason)
    {
        HelperClient? helper = null;
        try
        {
            if (elevated)
            {
                helper = new HelperClient();
                if (!helper.TryStart(out var error))
                {
                    StatusText.Text = "調査未完了: " + error;
                    _investigationComplete = false;
                    ReloadViews();
                    return;
                }
            }

            var inventory = new WindowsInventory(elevatedPackages: elevated);
            var snapshot = inventory.Capture(includePackages: elevated);
            if (elevated && helper is not null)
            {
                var drivers = helper.Send(new HelperRequest { Op = "enum-drivers" });
                if (drivers.Ok && drivers.Payload is not null)
                {
                    var packages = JsonSerializer.Deserialize<List<DriverPackageInfo>>(drivers.Payload) ?? [];
                    snapshot = new ScanSnapshot
                    {
                        StartedUtc = snapshot.StartedUtc,
                        FinishedUtc = snapshot.FinishedUtc,
                        AllDevicesSucceeded = snapshot.AllDevicesSucceeded,
                        PresentDevicesSucceeded = snapshot.PresentDevicesSucceeded,
                        HotplugDetected = snapshot.HotplugDetected,
                        PackageEnumerationAttempted = true,
                        PackageEnumerationSucceeded = true,
                        Functions = snapshot.Functions,
                        Packages = packages,
                        IncompleteReason = snapshot.IncompleteReason
                    };
                }
                else
                {
                    snapshot = new ScanSnapshot
                    {
                        StartedUtc = snapshot.StartedUtc,
                        FinishedUtc = snapshot.FinishedUtc,
                        AllDevicesSucceeded = snapshot.AllDevicesSucceeded,
                        PresentDevicesSucceeded = snapshot.PresentDevicesSucceeded,
                        HotplugDetected = snapshot.HotplugDetected,
                        PackageEnumerationAttempted = true,
                        PackageEnumerationSucceeded = false,
                        Functions = snapshot.Functions,
                        Packages = [],
                        IncompleteReason = drivers.Error ?? "DISMが使えない"
                    };
                }
            }

            var result = _scan.Apply(snapshot);
            _ledgerScanComplete = result.BindingsCommitted && result.InvestigationComplete;
            _investigationComplete = _ledgerScanComplete && snapshot.PackageEnumerationSucceeded;

            _setupLog = SetupApiLogReader.TryRead();
            StatusText.Text = $"{reason}: {result.StatusText}  {OsGuard.Describe()}";
            ReloadViews();
        }
        catch (Exception ex)
        {
            _investigationComplete = false;
            StatusText.Text = "調査未完了: " + ex.Message;
        }
        finally
        {
            helper?.Dispose();
        }
    }

    private void ReloadViews()
    {
        LedgerGrid.ItemsSource = _query.GetLedger(_ledgerScanComplete);
        ProblemGrid.ItemsSource = _query.GetProblems(_setupLog);
        CleanupGrid.ItemsSource = _query.GetCleanupCandidates(_investigationComplete, DateTimeOffset.UtcNow);
        HistoryGrid.ItemsSource = _store.GetActions();
    }

    private void OnLedgerSelected(object sender, SelectionChangedEventArgs e)
    {
        _selectedLedger = LedgerGrid.SelectedItem as LedgerDeviceView;
        if (_selectedLedger is null)
        {
            DetailText.Text = "";
            return;
        }

        var devices = _store.GetDevices();
        var sb = new StringBuilder();
        sb.AppendLine($"機器: {_selectedLedger.DisplayName}");
        sb.AppendLine($"台数表示: 機能 {_selectedLedger.FunctionCount} 件");
        if (_selectedLedger.PossibleRelationText is not null)
        {
            sb.AppendLine("関連の可能性。利用者が同一機と確認するまで履歴を統合しない。");
        }

        foreach (var fn in _selectedLedger.Functions)
        {
            var tags = string.Join("、", _store.GetTags(fn.InstanceId));
            var sameInf = ShareIndex.UsersOf(fn.LastInf, devices);
            sb.AppendLine();
            sb.AppendLine($"機能ID: {fn.InstanceId}");
            sb.AppendLine($"適用INF: {(fn.LastInfUnknown ? "参照不明" : fn.LastInf)}");
            sb.AppendLine($"同じINFを使う全登録: {string.Join(", ", sameInf)}");
            sb.AppendLine($"保護理由: {fn.ProtectionReasons ?? (fn.UserProtected ? "利用者指定" : "なし")}");
            sb.AppendLine($"用途: {fn.Purpose} {tags}");
            sb.AppendLine($"導入前の最終接続日: {ObservationDisplay.PreInstallLastConnectionText()}");
        }

        DetailText.Text = sb.ToString();
    }

    private void OnProblemSelected(object sender, SelectionChangedEventArgs e)
    {
        if (ProblemGrid.SelectedItem is not ProblemView view)
        {
            TimelineBox.Text = "";
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine(SpecNotes.TemporalNearnessIsNotCause);
        if (!view.SuggestsRemoval)
        {
            sb.AppendLine("削除操作は案内しない。");
        }

        foreach (var item in view.Timeline)
        {
            sb.AppendLine($"{item.AtUtc.ToLocalTime():yyyy-MM-dd HH:mm} [{item.Kind}] {item.Detail}");
        }

        TimelineBox.Text = sb.ToString();
    }

    private void OnCleanupSelected(object sender, SelectionChangedEventArgs e)
    {
        _selectedCleanup = CleanupGrid.SelectedItem as CleanupCandidateView;
        if (_selectedCleanup is null)
        {
            CleanupDetail.Text = "";
            return;
        }

        CleanupDetail.Text =
            $"{_selectedCleanup.Evidence}\n{_selectedCleanup.ObservationGapNote}\n同じパッケージを使う機器: {string.Join(", ", _selectedCleanup.SharedWith)}";
    }

    private DeviceRecord? SelectedFunction() => _selectedLedger?.Functions.FirstOrDefault();

    private void OnAddTag(object sender, RoutedEventArgs e)
    {
        var device = SelectedFunction();
        var tag = TagBox.Text.Trim();
        if (device is null || string.IsNullOrWhiteSpace(tag))
        {
            return;
        }

        _store.AddTag(device.InstanceId, tag);
        device.Purpose = string.IsNullOrWhiteSpace(device.Purpose) ? tag : device.Purpose;
        _store.UpsertDevice(device);
        ReloadViews();
    }

    private void OnToggleProtect(object sender, RoutedEventArgs e)
    {
        var device = SelectedFunction();
        if (device is null)
        {
            return;
        }

        device.UserProtected = !device.UserProtected;
        device.ProtectionReasons = device.UserProtected ? "利用者指定" : null;
        _store.UpsertDevice(device);
        PersistSharedProtection();
        ReloadViews();
    }

    private void PersistSharedProtection()
    {
        var entries = _store.GetDevices()
            .Where(d => d.UserProtected)
            .Select(d => new SharedProtectionEntry { InstanceId = d.InstanceId, Reason = d.ProtectionReasons ?? "利用者指定" })
            .ToList();

        var helper = new HelperClient();
        if (!helper.TryStart(out var error))
        {
            MessageBox.Show("共通台帳の更新には昇格が必要: " + error);
            helper.Dispose();
            return;
        }

        helper.Send(new HelperRequest { Op = "write-shared", Payload = JsonSerializer.Serialize(entries) });
        helper.Dispose();
    }

    private void OnMarkDiscarded(object sender, RoutedEventArgs e) => SetDisposition(UserDisposition.Discarded);

    private void OnMarkUnused(object sender, RoutedEventArgs e) => SetDisposition(UserDisposition.WillNotUse);

    private void SetDisposition(UserDisposition disposition)
    {
        var device = SelectedFunction();
        if (device is null)
        {
            return;
        }

        device.Disposition = disposition;
        _store.UpsertDevice(device);
        ReloadViews();
    }

    private void OnConfirmIdentity(object sender, RoutedEventArgs e)
    {
        var device = SelectedFunction();
        if (device is null)
        {
            return;
        }

        device.IdentityConfirmed = true;
        _store.UpsertDevice(device);
        ReloadViews();
    }

    private void OnExportCsv(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "devices.csv" };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        File.WriteAllText(dialog.FileName, CsvExport.ExportLedger(_store.GetDevices(), redact: true), Encoding.UTF8);
    }

    private void OnCapacity(object sender, RoutedEventArgs e)
    {
        var helper = new HelperClient();
        if (!helper.TryStart(out var error))
        {
            MessageBox.Show("容量の確認には昇格が必要: " + error);
            helper.Dispose();
            return;
        }

        var filesResponse = helper.Send(new HelperRequest { Op = "enum-driver-files" });
        var freeResponse = helper.Send(new HelperRequest { Op = "free-space", Path = Path.GetPathRoot(Environment.SystemDirectory) });
        helper.Dispose();

        if (!filesResponse.Ok || filesResponse.Payload is null)
        {
            var policy = _shared.ReadPolicy();
            policy = new ReleasePolicy
            {
                ParserUntrusted = true,
                EnabledClasses = policy.EnabledClasses
            };
            TryWritePolicy(policy);
            MessageBox.Show("一覧形式を解釈できないため読み取り専用へ戻す: " + filesResponse.Error);
            return;
        }

        var files = JsonSerializer.Deserialize<List<PackageFileRecord>>(filesResponse.Payload) ?? [];
        var packages = files.Select(f => f.PublishedInf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        long? free = long.TryParse(freeResponse.Payload, out var parsed) ? parsed : null;
        _capacity = CapacityAggregator.Aggregate(files, packages, _capacity?.FreeBytesAfter ?? free, free, rebootPending: false);

        var sb = new StringBuilder();
        sb.AppendLine("参考容量と集計範囲。登録を外しただけでは空き容量は増えたと表示しない。");
        sb.AppendLine("合計: " + _capacity.GrandTotalText);
        sb.AppendLine(_capacity.FreeDeltaText);
        foreach (var row in _capacity.Rows)
        {
            sb.AppendLine($"{row.PublishedInf}: {row.TotalText} / {row.ScopeText} / {row.ReleaseEstimateText}");
        }

        MessageBox.Show(sb.ToString(), "容量の確認");
    }

    private void TryWritePolicy(ReleasePolicy policy)
    {
        var helper = new HelperClient();
        if (helper.TryStart(out _))
        {
            helper.Send(new HelperRequest { Op = "write-policy", Payload = JsonSerializer.Serialize(policy) });
        }

        helper.Dispose();
    }

    private ReleasePolicy CurrentPolicy() => _shared.ReadPolicy();

    private void OnReviewRemove(object sender, RoutedEventArgs e)
    {
        if (_selectedCleanup is null)
        {
            return;
        }

        ExecuteMutation(ActionKind.RemoveRegistration, _selectedCleanup.InstanceId, null);
    }

    private void OnExportPackage(object sender, RoutedEventArgs e)
    {
        var device = _store.GetDevice(_selectedCleanup?.InstanceId ?? "");
        if (device?.LastInf is null)
        {
            MessageBox.Show("適用INFが参照不明");
            return;
        }

        var folder = Path.Combine(AppPaths.BackupRoot, device.LastInf + "-" + DateTime.Now.ToString("yyyyMMddHHmmss"));
        ExecuteMutation(ActionKind.ExportBackup, device.LastInf, folder);
    }

    private void OnReviewDelete(object sender, RoutedEventArgs e)
    {
        var device = _store.GetDevice(_selectedCleanup?.InstanceId ?? "");
        if (device?.LastInf is null)
        {
            return;
        }

        ExecuteMutation(ActionKind.DeletePackage, device.LastInf, null);
    }

    private void OnRestore(object sender, RoutedEventArgs e)
    {
        var backup = _store.GetBackups().FirstOrDefault();
        if (backup is null)
        {
            MessageBox.Show("退避ファイルがない");
            return;
        }

        ExecuteMutation(ActionKind.RestorePackage, backup.PublishedInf, backup.Folder);
    }

    private void OnRediscover(object sender, RoutedEventArgs e)
    {
        var backup = _store.GetBackups().FirstOrDefault();
        ExecuteMutation(ActionKind.Rediscover, backup?.PublishedInf ?? "oem0.inf", backup?.Folder);
    }

    private void OnRecordCheck(object sender, RoutedEventArgs e)
    {
        if (_lastActionId is null)
        {
            return;
        }

        var mutations = CreateMutations(elevated: false, helper: null);
        mutations.service.RecordDeviceCheck(_lastActionId, DeviceCheckBox.Text, null, null);
        ReloadViews();
    }

    private void ExecuteMutation(ActionKind kind, string target, string? backupFolder)
    {
        if (!_investigationComplete)
        {
            MessageBox.Show("調査未完了のため削除操作に進めない");
            return;
        }

        var helper = new HelperClient();
        if (!helper.TryStart(out var error))
        {
            var planFail = new ApprovalPlan
            {
                ActionId = Guid.NewGuid().ToString("N"),
                Kind = kind,
                TargetId = target,
                SharedInstanceIds = [],
                LostFunctions = [],
                ReinstallMethod = "",
                PlannedUtc = DateTimeOffset.UtcNow,
                Fingerprint = ""
            };
            _store.InsertAction(new ActionRecord
            {
                ActionId = planFail.ActionId,
                Kind = kind,
                Target = target,
                ApprovedUtc = DateTimeOffset.UtcNow,
                FinishedUtc = DateTimeOffset.UtcNow,
                Status = ActionStatus.Aborted,
                Reason = "昇格拒否: " + error
            });
            helper.Dispose();
            ReloadViews();
            return;
        }

        var created = CreateMutations(elevated: true, helper);
        var plan = created.service.BuildPlan(kind, target, backupFolder, out var planError);
        if (plan is null)
        {
            MessageBox.Show(planError ?? "計画を作れない");
            helper.Dispose();
            return;
        }

        var confirm =
            $"対象ID: {plan.TargetId}\n共有先: {string.Join(", ", plan.SharedInstanceIds)}\n失われる機能: {string.Join(", ", plan.LostFunctions)}\n退避先: {plan.BackupFolder}\n再導入方法: {plan.ReinstallMethod}\n\n1操作につき1件。承認しますか。";
        if (MessageBox.Show(confirm, "確認", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            helper.Dispose();
            return;
        }

        var result = created.service.Execute(plan, userApproved: true, CurrentPolicy());
        _lastActionId = result.ActionId;
        helper.Dispose();
        MessageBox.Show(result.Message);
        RunScan(true, "操作後の再走査");
    }

    private (MutationService service, HelperOperations ops) CreateMutations(bool elevated, HelperClient? helper)
    {
        var inventory = new WindowsInventory(elevatedPackages: elevated);
        var ops = new HelperOperations(helper, elevated);
        var service = new MutationService(_store, _shared, inventory, ops, _scan);
        return (service, ops);
    }
}

internal sealed class HelperOperations : IDeviceOperations
{
    private readonly HelperClient? _helper;

    public HelperOperations(HelperClient? helper, bool elevated)
    {
        _helper = helper;
        IsElevated = elevated && helper?.IsConnected == true;
    }

    public bool IsElevated { get; }

    public int RemoveDevice(string instanceId) =>
        _helper!.Send(new HelperRequest { Op = "remove-device", InstanceId = instanceId }).ExitCode;

    public int ExportDriver(string publishedInf, string targetDirectory) =>
        _helper!.Send(new HelperRequest { Op = "export-driver", PublishedInf = publishedInf, Path = targetDirectory }).ExitCode;

    public int DeleteDriver(string publishedInf) =>
        _helper!.Send(new HelperRequest { Op = "delete-driver", PublishedInf = publishedInf }).ExitCode;

    public int AddDriver(string infPath) =>
        _helper!.Send(new HelperRequest { Op = "add-driver", Path = infPath }).ExitCode;

    public int ScanDevices() =>
        _helper!.Send(new HelperRequest { Op = "scan-devices" }).ExitCode;

    public long GetFreeBytes(string path)
    {
        var response = _helper!.Send(new HelperRequest { Op = "free-space", Path = path });
        return long.TryParse(response.Payload, out var value) ? value : -1;
    }

    public IReadOnlyList<string> ListBackupFiles(string folder) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : [];

    public string HashFile(string path) => PnpUtilClient.HashFile(path);
}
