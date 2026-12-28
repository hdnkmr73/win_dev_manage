using System.Runtime.InteropServices;
using System.Text;

namespace WinDevManage.Windows;

internal static class NativeMethods
{
    public const int DigcfPresent = 0x00000002;
    public const int DigcfAllClasses = 0x00000004;
    public static readonly IntPtr InvalidHandleValue = new(-1);

    public const uint DnHasProblem = 0x00000400;
    public const int CmLocatePhantom = 0x00000001;
    public const int CrSuccess = 0;
    public const int MaxDeviceIdLen = 200;

    public const uint DevpropTypeString = 0x00000012;
    public const uint DevpropTypeGuid = 0x0000000D;
    public const uint DevpropTypeStringList = 0x00002012;
    public const uint DevpropTypeUint32 = 0x00000007;

    public const int CmNotifyFilterTypeDeviceInstance = 2;
    public const int CmNotifyFilterFlagAllDeviceInstances = 0x00000002;

    public const int FileIdInfo = 18;

    [StructLayout(LayoutKind.Sequential)]
    public struct SpDevinfoData
    {
        public int CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Devpropkey
    {
        public Guid Fmtid;
        public uint Pid;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct CmNotifyFilter
    {
        public int CbSize;
        public int Flags;
        public int FilterType;
        public int Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = MaxDeviceIdLen)]
        public string InstanceId;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FileId128
    {
        public ulong Low;
        public ulong High;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FileIdInfoStruct
    {
        public ulong VolumeSerialNumber;
        public FileId128 FileId;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SystemTime
    {
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DismDriverPackage
    {
        public IntPtr PublishedName;
        public IntPtr OriginalFileName;
        public int InBox;
        public IntPtr CatalogFile;
        public IntPtr ClassName;
        public IntPtr ClassGuid;
        public IntPtr ClassDescription;
        public int BootCritical;
        public int DriverSignature;
        public IntPtr ProviderName;
        public SystemTime Date;
        public uint MajorVersion;
        public uint MinorVersion;
        public uint Build;
        public uint Revision;
    }

    public delegate uint CmNotifyCallback(IntPtr notify, IntPtr context, int action, IntPtr eventData, int eventDataSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string? enumerator, IntPtr hwndParent, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SpDevinfoData deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetupDiGetDeviceInstanceIdW(IntPtr deviceInfoSet, ref SpDevinfoData deviceInfoData, StringBuilder deviceInstanceId, int deviceInstanceIdSize, out int requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetupDiGetDevicePropertyW(IntPtr deviceInfoSet, ref SpDevinfoData deviceInfoData, ref Devpropkey propertyKey, out uint propertyType, byte[]? propertyBuffer, uint propertyBufferSize, out uint requiredSize, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceId, int ulFlags);

    [DllImport("cfgmgr32.dll")]
    public static extern int CM_Get_DevNode_Status(out uint pulStatus, out uint pulProblemNumber, uint dnDevInst, int ulFlags);

    [DllImport("cfgmgr32.dll")]
    public static extern int CM_Register_Notification(ref CmNotifyFilter pFilter, IntPtr pContext, CmNotifyCallback pCallback, out IntPtr pNotifyContext);

    [DllImport("cfgmgr32.dll")]
    public static extern int CM_Unregister_Notification(IntPtr notifyContext);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool GetDiskFreeSpaceExW(string lpDirectoryName, out ulong lpFreeBytesAvailable, out ulong lpTotalNumberOfBytes, out ulong lpTotalNumberOfFreeBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetFileInformationByHandleEx(IntPtr hFile, int fileInformationClass, out FileIdInfoStruct lpFileInformation, uint dwBufferSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr hObject);

    [DllImport("DismApi.dll", CharSet = CharSet.Unicode)]
    public static extern int DismInitialize(int logLevel, string? logFilePath, string? scratchDirectory);

    [DllImport("DismApi.dll", CharSet = CharSet.Unicode)]
    public static extern int DismOpenSession(string imagePath, string? windowsDirectory, string? systemDrive, out uint session);

    [DllImport("DismApi.dll")]
    public static extern int DismGetDrivers(uint session, bool allDrivers, out IntPtr driverPackage, out uint count);

    [DllImport("DismApi.dll")]
    public static extern int DismCloseSession(uint session);

    [DllImport("DismApi.dll")]
    public static extern int DismShutdown();

    [DllImport("DismApi.dll")]
    public static extern int DismDelete(IntPtr dismStructure);

    public static readonly Devpropkey ContainerId = new() { Fmtid = new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), Pid = 2 };
    public static readonly Devpropkey DriverInfPath = new() { Fmtid = new Guid("a8b865dd-2e3d-4094-ad97-e593a70c75d6"), Pid = 5 };
    public static readonly Devpropkey DriverVersion = new() { Fmtid = new Guid("a8b865dd-2e3d-4094-ad97-e593a70c75d6"), Pid = 3 };
    public static readonly Devpropkey DeviceDesc = new() { Fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 2 };
    public static readonly Devpropkey HardwareIds = new() { Fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 3 };
    public static readonly Devpropkey ClassName = new() { Fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 9 };
    public static readonly Devpropkey ClassGuid = new() { Fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 10 };
    public static readonly Devpropkey Manufacturer = new() { Fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 13 };
    public static readonly Devpropkey FriendlyName = new() { Fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };
    public static readonly Devpropkey EnumeratorName = new() { Fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 24 };
    public static readonly Devpropkey Parent = new() { Fmtid = new Guid("4340a6c5-93fa-4706-972c-7b648008a5a7"), Pid = 8 };
    public static readonly Devpropkey Children = new() { Fmtid = new Guid("4340a6c5-93fa-4706-972c-7b648008a5a7"), Pid = 9 };

    public const string DismOnlineImage = "DISM_{53BFAE52-B167-4E2F-A258-0A37B57FF845}";
}
