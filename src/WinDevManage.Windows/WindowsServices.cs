using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using WinDevManage.Core;

namespace WinDevManage.Windows;

public sealed class DpapiProtector : ISecretProtector
{
    public string Protect(string plain)
    {
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), optionalEntropy: null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(bytes);
    }

    public string Unprotect(string protectedValue)
    {
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(protectedValue), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return "";
        }
    }
}

public static class AppPaths
{
    public static string UserRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinDevManage");

    public static string UserDatabase => Path.Combine(UserRoot, "ledger.db");

    public static string SharedRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WinDevManage");

    public static string SharedDatabase => Path.Combine(SharedRoot, "shared.db");

    public static string BackupRoot => Path.Combine(UserRoot, "backups");

    public static string SetupApiLog
    {
        get
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return Path.Combine(windows, "inf", "SetupAPI.dev.log");
        }
    }

    public static string HelperPath =>
        Path.Combine(AppContext.BaseDirectory, "WinDevManage.Helper.exe");

    public static void EnsureUserDirectories()
    {
        Directory.CreateDirectory(UserRoot);
        Directory.CreateDirectory(BackupRoot);
    }

    public static void EnsureSharedDirectoryAcl()
    {
        Directory.CreateDirectory(SharedRoot);
        try
        {
            var info = new DirectoryInfo(SharedRoot);
            var security = info.GetAccessControl();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.ReadAndExecute,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            info.SetAccessControl(security);
        }
        catch
        {
            // ACL 設定は昇格時のみ成功する。読めなければ変更側が停止する。
        }
    }
}

public sealed class WindowsDeviceOperations : IDeviceOperations
{
    private readonly PnpUtilClient _pnputil = new();

    public bool IsElevated { get; }

    public WindowsDeviceOperations(bool elevated)
    {
        IsElevated = elevated;
    }

    public int RemoveDevice(string instanceId)
    {
        if (!InfNames.IsSafeInstanceId(instanceId))
        {
            throw new InvalidOperationException("単一のインスタンスID以外は受け付けない");
        }

        return _pnputil.Run("/remove-device", instanceId).ExitCode;
    }

    public int ExportDriver(string publishedInf, string targetDirectory)
    {
        if (!InfNames.IsPublishedInf(publishedInf))
        {
            throw new InvalidOperationException("公開INF名以外は受け付けない");
        }

        return _pnputil.Run("/export-driver", publishedInf, targetDirectory).ExitCode;
    }

    public int DeleteDriver(string publishedInf)
    {
        if (!InfNames.IsPublishedInf(publishedInf))
        {
            throw new InvalidOperationException("公開INF名以外は受け付けない");
        }

        return _pnputil.Run("/delete-driver", publishedInf).ExitCode;
    }

    public int AddDriver(string infPath) => _pnputil.Run("/add-driver", infPath).ExitCode;

    public int ScanDevices() => _pnputil.Run("/scan-devices").ExitCode;

    public long GetFreeBytes(string path) => PnpUtilClient.GetFreeBytes(path);

    public IReadOnlyList<string> ListBackupFiles(string folder) =>
        Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            : [];

    public string HashFile(string path) => PnpUtilClient.HashFile(path);
}

public static class SetupApiLogReader
{
    public static string? TryRead()
    {
        try
        {
            return File.Exists(AppPaths.SetupApiLog) ? File.ReadAllText(AppPaths.SetupApiLog) : null;
        }
        catch
        {
            return null;
        }
    }
}

public static class OsGuard
{
    public static string Describe()
    {
        var version = Environment.OSVersion.Version;
        var arch = Environment.Is64BitOperatingSystem ? "x64" : "x86";
        return $"Windows {version} {arch}";
    }

    public static bool IsSupportedTarget(out string message)
    {
        if (!OperatingSystem.IsWindows())
        {
            message = "このアプリは Windows 上で実行する。";
            return false;
        }

        if (!Environment.Is64BitOperatingSystem)
        {
            message = "x64 以外は対象外。";
            return false;
        }

        if (Environment.OSVersion.Version.Build < 22000)
        {
            message = "対象は Windows 11 Pro x64 のサポート期間内ビルド。容量調査の /enum-drivers /files は Windows 11 22H2 以降。";
            return false;
        }

        message = "Windows 11 x64。仕様の対象は Windows 11 Pro。";
        return true;
    }
}
