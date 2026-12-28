using WinDevManage.Core;

namespace WinDevManage.Tests;

internal sealed class FakeInventory : IDeviceInventory
{
    public ScanSnapshot Next { get; set; } = Empty();
    public int Captures { get; private set; }

    public ScanSnapshot Capture(bool includePackages)
    {
        Captures++;
        return Next;
    }

    public static ScanSnapshot Empty() => new()
    {
        StartedUtc = DateTimeOffset.UtcNow,
        FinishedUtc = DateTimeOffset.UtcNow,
        AllDevicesSucceeded = true,
        PresentDevicesSucceeded = true,
        HotplugDetected = false,
        PackageEnumerationAttempted = true,
        PackageEnumerationSucceeded = true,
        Functions = [],
        Packages = []
    };
}

internal sealed class FakeOperations : IDeviceOperations
{
    public bool IsElevated { get; set; } = true;
    public HashSet<string> Registered { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Present { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Packages { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool FailExport { get; set; }
    public int RemoveCalls { get; private set; }
    public int DeleteCalls { get; private set; }
    public string BackupRoot { get; } = Path.Combine(Path.GetTempPath(), "wdm-backup-" + Guid.NewGuid().ToString("N"));

    public int RemoveDevice(string instanceId)
    {
        RemoveCalls++;
        Registered.Remove(instanceId);
        Present.Remove(instanceId);
        return 0;
    }

    public int ExportDriver(string publishedInf, string targetDirectory)
    {
        if (FailExport)
        {
            return 1;
        }

        Directory.CreateDirectory(targetDirectory);
        File.WriteAllText(Path.Combine(targetDirectory, publishedInf), "inf");
        File.WriteAllText(Path.Combine(targetDirectory, "driver.sys"), "sys");
        return 0;
    }

    public int DeleteDriver(string publishedInf)
    {
        DeleteCalls++;
        Packages.Remove(publishedInf);
        return 0;
    }

    public int AddDriver(string infPath) => File.Exists(infPath) ? 0 : 1;

    public int ScanDevices() => 0;

    public long GetFreeBytes(string path) => 1_000_000_000;

    public IReadOnlyList<string> ListBackupFiles(string folder) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : [];

    public string HashFile(string path) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
}

internal static class Fixtures
{
    public static string TempDb()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wdm-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "ledger.db");
    }

    public static EnumeratedFunction Fn(
        string id,
        bool present,
        string? container = null,
        string? inf = "oem10.inf",
        string cls = "USB",
        bool statusOk = true,
        bool hasProblem = false,
        uint? problem = null,
        string? name = null,
        IReadOnlyList<string>? children = null) => new()
    {
        InstanceId = id,
        ContainerId = container,
        ClassName = cls,
        FriendlyName = name ?? id,
        Description = name ?? id,
        DriverInfPath = inf,
        Present = present,
        StatusFetchSucceeded = statusOk,
        HasProblem = hasProblem,
        ProblemCode = problem,
        ChildIds = children ?? [],
        HardwareIds = ["USB\\VID_1234&PID_0001"]
    };

    public static DriverPackageInfo Pkg(string inf, bool inbox = false, bool boot = false, string version = "1.0.0.0") => new()
    {
        PublishedInf = inf,
        OriginalFileName = inf,
        ProviderName = "Contoso",
        Version = version,
        ClassName = "USB",
        InBox = inbox,
        BootCritical = boot
    };

    public static ScanSnapshot Snap(IEnumerable<EnumeratedFunction> functions, IEnumerable<DriverPackageInfo>? packages = null, DateTimeOffset? at = null)
    {
        var t = at ?? DateTimeOffset.UtcNow;
        return new ScanSnapshot
        {
            StartedUtc = t,
            FinishedUtc = t,
            AllDevicesSucceeded = true,
            PresentDevicesSucceeded = true,
            HotplugDetected = false,
            PackageEnumerationAttempted = true,
            PackageEnumerationSucceeded = true,
            Functions = functions.ToList(),
            Packages = (packages ?? [Pkg("oem10.inf")]).ToList()
        };
    }
}
