using System.Runtime.InteropServices;
using WinDevManage.Core;

namespace WinDevManage.Windows;

public sealed class DismDriverEnumerator
{
    public (bool Ok, List<DriverPackageInfo> Packages, string? Error) Enumerate()
    {
        var init = NativeMethods.DismInitialize(1, null, null);
        if (init < 0)
        {
            return (false, [], $"DismInitialize 0x{init:X8}");
        }

        uint session = 0;
        var opened = false;
        try
        {
            var open = NativeMethods.DismOpenSession(NativeMethods.DismOnlineImage, null, null, out session);
            if (open < 0)
            {
                return (false, [], $"DismOpenSession 0x{open:X8}");
            }

            opened = true;
            var hr = NativeMethods.DismGetDrivers(session, true, out var ptr, out var count);
            if (hr < 0)
            {
                return (false, [], $"DismGetDrivers 0x{hr:X8}");
            }

            var packages = new List<DriverPackageInfo>();
            var size = Marshal.SizeOf<NativeMethods.DismDriverPackage>();
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<NativeMethods.DismDriverPackage>(ptr + (i * size));
                var published = Marshal.PtrToStringUni(item.PublishedName) ?? "";
                if (string.IsNullOrWhiteSpace(published))
                {
                    continue;
                }

                packages.Add(new DriverPackageInfo
                {
                    PublishedInf = InfNames.NormalizeInf(published),
                    OriginalFileName = Marshal.PtrToStringUni(item.OriginalFileName),
                    ProviderName = Marshal.PtrToStringUni(item.ProviderName),
                    ClassName = Marshal.PtrToStringUni(item.ClassName),
                    Version = $"{item.MajorVersion}.{item.MinorVersion}.{item.Build}.{item.Revision}",
                    InBox = item.InBox != 0,
                    BootCritical = item.BootCritical != 0
                });
            }

            NativeMethods.DismDelete(ptr);
            return (true, packages, null);
        }
        finally
        {
            if (opened)
            {
                NativeMethods.DismCloseSession(session);
            }

            NativeMethods.DismShutdown();
        }
    }
}
