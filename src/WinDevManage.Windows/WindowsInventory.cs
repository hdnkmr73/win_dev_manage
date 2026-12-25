using WinDevManage.Core;

namespace WinDevManage.Windows;

public sealed class WindowsInventory : IDeviceInventory
{
    private readonly SetupApiEnumerator _setup = new();
    private readonly DismDriverEnumerator _dism = new();
    private readonly bool _elevatedPackages;

    public WindowsInventory(bool elevatedPackages)
    {
        _elevatedPackages = elevatedPackages;
    }

    public ScanSnapshot Capture(bool includePackages)
    {
        var started = DateTimeOffset.UtcNow;
        var all = _setup.Enumerate(presentOnly: false);
        var present = _setup.Enumerate(presentOnly: true);
        var hotplug = false;
        string? reason = null;

        if (!all.Ok)
        {
            return new ScanSnapshot
            {
                StartedUtc = started,
                FinishedUtc = DateTimeOffset.UtcNow,
                AllDevicesSucceeded = false,
                PresentDevicesSucceeded = present.Ok,
                HotplugDetected = false,
                PackageEnumerationAttempted = false,
                PackageEnumerationSucceeded = false,
                Functions = [],
                Packages = [],
                IncompleteReason = all.Error
            };
        }

        var presentIds = present.Ok
            ? present.Functions.Select(f => f.InstanceId).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : [];

        if (present.Ok)
        {
            var again = _setup.PresentIds();
            hotplug = !again.SetEquals(presentIds);
            if (hotplug)
            {
                reason = "列挙中に抜き差しされた";
            }
        }
        else
        {
            reason = present.Error;
        }

        var functions = all.Functions.Select(f => new EnumeratedFunction
        {
            InstanceId = f.InstanceId,
            ContainerId = f.ContainerId,
            ClassName = f.ClassName,
            ClassGuid = f.ClassGuid,
            FriendlyName = f.FriendlyName,
            Description = f.Description,
            Manufacturer = f.Manufacturer,
            HardwareIds = f.HardwareIds,
            Enumerator = f.Enumerator,
            ParentId = f.ParentId,
            ChildIds = f.ChildIds,
            DriverInfPath = f.DriverInfPath,
            DriverVersion = f.DriverVersion,
            Present = presentIds.Contains(f.InstanceId),
            StatusFetchSucceeded = f.StatusFetchSucceeded,
            HasProblem = f.HasProblem,
            ProblemCode = f.ProblemCode,
            Serial = f.Serial
        }).ToList();

        var packages = new List<DriverPackageInfo>();
        var pkgAttempted = includePackages && _elevatedPackages;
        var pkgOk = false;
        if (pkgAttempted)
        {
            var dism = _dism.Enumerate();
            pkgOk = dism.Ok;
            packages = dism.Packages;
            if (!pkgOk)
            {
                reason ??= dism.Error ?? "DISMが使えない";
            }
        }

        return new ScanSnapshot
        {
            StartedUtc = started,
            FinishedUtc = DateTimeOffset.UtcNow,
            AllDevicesSucceeded = true,
            PresentDevicesSucceeded = present.Ok,
            HotplugDetected = hotplug,
            PackageEnumerationAttempted = pkgAttempted,
            PackageEnumerationSucceeded = pkgOk,
            Functions = functions,
            Packages = packages,
            IncompleteReason = reason
        };
    }
}
