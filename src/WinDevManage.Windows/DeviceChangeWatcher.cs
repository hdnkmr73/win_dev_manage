using System.Runtime.InteropServices;

namespace WinDevManage.Windows;

public sealed class DeviceChangeWatcher : IDisposable
{
    private readonly NativeMethods.CmNotifyCallback _callback;
    private readonly Action _onChanged;
    private IntPtr _notify;
    private readonly Timer _debounce;
    private readonly object _gate = new();
    private bool _pending;

    public DeviceChangeWatcher(Action onChanged)
    {
        _onChanged = onChanged;
        _callback = OnNotify;
        _debounce = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public bool Start(out string? error)
    {
        error = null;
        var filter = new NativeMethods.CmNotifyFilter
        {
            CbSize = Marshal.SizeOf<NativeMethods.CmNotifyFilter>(),
            Flags = NativeMethods.CmNotifyFilterFlagAllDeviceInstances,
            FilterType = NativeMethods.CmNotifyFilterTypeDeviceInstance,
            Reserved = 0,
            InstanceId = string.Empty
        };

        var cr = NativeMethods.CM_Register_Notification(ref filter, IntPtr.Zero, _callback, out _notify);
        if (cr != NativeMethods.CrSuccess)
        {
            error = $"CM_Register_Notification に失敗した ({cr})";
            return false;
        }

        return true;
    }

    public void Dispose()
    {
        _debounce.Dispose();
        if (_notify != IntPtr.Zero)
        {
            NativeMethods.CM_Unregister_Notification(_notify);
            _notify = IntPtr.Zero;
        }
    }

    private uint OnNotify(IntPtr notify, IntPtr context, int action, IntPtr eventData, int eventDataSize)
    {
        lock (_gate)
        {
            _pending = true;
            _debounce.Change(TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
        }

        return 0;
    }

    private void Flush()
    {
        lock (_gate)
        {
            if (!_pending)
            {
                return;
            }

            _pending = false;
        }

        _onChanged();
    }
}
