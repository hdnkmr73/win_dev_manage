using System.Runtime.InteropServices;
using System.Text;
using WinDevManage.Core;

namespace WinDevManage.Windows;

public sealed class SetupApiEnumerator
{
    public (bool Ok, List<EnumeratedFunction> Functions, string? Error) Enumerate(bool presentOnly)
    {
        var flags = NativeMethods.DigcfAllClasses | (presentOnly ? NativeMethods.DigcfPresent : 0);
        var set = NativeMethods.SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, flags);
        if (set == NativeMethods.InvalidHandleValue)
        {
            return (false, [], "SetupDiGetClassDevsW に失敗した");
        }

        try
        {
            var list = new List<EnumeratedFunction>();
            uint index = 0;
            while (true)
            {
                var data = new NativeMethods.SpDevinfoData { CbSize = Marshal.SizeOf<NativeMethods.SpDevinfoData>() };
                if (!NativeMethods.SetupDiEnumDeviceInfo(set, index, ref data))
                {
                    break;
                }

                index++;
                var id = GetInstanceId(set, ref data);
                if (string.IsNullOrWhiteSpace(id))
                {
                    return (false, list, "デバイスインスタンスIDを取得できない");
                }

                var present = presentOnly || IsPresent(id);
                var statusOk = TryStatus(id, out var status, out var problem);
                list.Add(new EnumeratedFunction
                {
                    InstanceId = id,
                    ContainerId = GetGuidProperty(set, ref data, NativeMethods.ContainerId)?.ToString(),
                    ClassName = GetStringProperty(set, ref data, NativeMethods.ClassName),
                    ClassGuid = GetGuidProperty(set, ref data, NativeMethods.ClassGuid)?.ToString(),
                    FriendlyName = GetStringProperty(set, ref data, NativeMethods.FriendlyName),
                    Description = GetStringProperty(set, ref data, NativeMethods.DeviceDesc),
                    Manufacturer = GetStringProperty(set, ref data, NativeMethods.Manufacturer),
                    HardwareIds = GetStringListProperty(set, ref data, NativeMethods.HardwareIds),
                    Enumerator = GetStringProperty(set, ref data, NativeMethods.EnumeratorName),
                    ParentId = GetStringProperty(set, ref data, NativeMethods.Parent),
                    ChildIds = GetStringListProperty(set, ref data, NativeMethods.Children),
                    DriverInfPath = GetStringProperty(set, ref data, NativeMethods.DriverInfPath),
                    DriverVersion = GetStringProperty(set, ref data, NativeMethods.DriverVersion),
                    Present = present,
                    StatusFetchSucceeded = statusOk,
                    HasProblem = statusOk && (status & NativeMethods.DnHasProblem) != 0,
                    ProblemCode = statusOk ? problem : null,
                    Serial = ExtractSerial(id)
                });
            }

            return (true, list, null);
        }
        finally
        {
            NativeMethods.SetupDiDestroyDeviceInfoList(set);
        }
    }

    public HashSet<string> PresentIds()
    {
        var (ok, functions, _) = Enumerate(presentOnly: true);
        return ok
            ? functions.Select(f => f.InstanceId).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : [];
    }

    private static bool IsPresent(string instanceId)
    {
        var cr = NativeMethods.CM_Locate_DevNodeW(out _, instanceId, 0);
        return cr == NativeMethods.CrSuccess;
    }

    private static bool TryStatus(string instanceId, out uint status, out uint problem)
    {
        status = 0;
        problem = 0;
        var flags = NativeMethods.CM_Locate_DevNodeW(out var inst, instanceId, 0) == NativeMethods.CrSuccess
            ? 0
            : NativeMethods.CmLocatePhantom;
        if (NativeMethods.CM_Locate_DevNodeW(out inst, instanceId, flags) != NativeMethods.CrSuccess)
        {
            return false;
        }

        return NativeMethods.CM_Get_DevNode_Status(out status, out problem, inst, 0) == NativeMethods.CrSuccess;
    }

    private static string? GetInstanceId(IntPtr set, ref NativeMethods.SpDevinfoData data)
    {
        var sb = new StringBuilder(NativeMethods.MaxDeviceIdLen);
        return NativeMethods.SetupDiGetDeviceInstanceIdW(set, ref data, sb, sb.Capacity, out _) ? sb.ToString() : null;
    }

    private static string? GetStringProperty(IntPtr set, ref NativeMethods.SpDevinfoData data, NativeMethods.Devpropkey key)
    {
        NativeMethods.SetupDiGetDevicePropertyW(set, ref data, ref key, out var type, null, 0, out var required, 0);
        if (required == 0)
        {
            return null;
        }

        var buffer = new byte[required];
        if (!NativeMethods.SetupDiGetDevicePropertyW(set, ref data, ref key, out type, buffer, required, out _, 0))
        {
            return null;
        }

        if (type != NativeMethods.DevpropTypeString)
        {
            return null;
        }

        return Encoding.Unicode.GetString(buffer).TrimEnd('\0');
    }

    private static Guid? GetGuidProperty(IntPtr set, ref NativeMethods.SpDevinfoData data, NativeMethods.Devpropkey key)
    {
        var buffer = new byte[16];
        if (!NativeMethods.SetupDiGetDevicePropertyW(set, ref data, ref key, out var type, buffer, 16, out _, 0))
        {
            return null;
        }

        return type == NativeMethods.DevpropTypeGuid ? new Guid(buffer) : null;
    }

    private static IReadOnlyList<string> GetStringListProperty(IntPtr set, ref NativeMethods.SpDevinfoData data, NativeMethods.Devpropkey key)
    {
        NativeMethods.SetupDiGetDevicePropertyW(set, ref data, ref key, out var type, null, 0, out var required, 0);
        if (required == 0)
        {
            return [];
        }

        var buffer = new byte[required];
        if (!NativeMethods.SetupDiGetDevicePropertyW(set, ref data, ref key, out type, buffer, required, out _, 0))
        {
            return [];
        }

        var text = Encoding.Unicode.GetString(buffer);
        return text.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static string? ExtractSerial(string instanceId)
    {
        var parts = instanceId.Split('\\');
        return parts.Length >= 3 ? parts[^1] : null;
    }
}
