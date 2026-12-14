using Microsoft.Win32.SafeHandles;
using ScreenTimeTracker.Models;
using System.Runtime.InteropServices;

namespace ScreenTimeTracker.Services;

// Keep a limited-query handle to each observed process object. The object
// survives exit, so we can recover its exit timestamp even after PID reuse.
internal sealed class ProcessInventory : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Entry
    {
        internal uint Session, Pid;
        internal IntPtr Name, Sid;
    }

    [DllImport("wtsapi32.dll", EntryPoint = "WTSEnumerateProcessesExW", SetLastError = true)]
    private static extern bool Enumerate(IntPtr server, ref int level, int session, out IntPtr entries, out int count);
    [DllImport("wtsapi32.dll", EntryPoint = "WTSFreeMemoryExW")]
    private static extern bool Free(int type, IntPtr entries, int count);
    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(int access, bool inherit, uint pid);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);
    [DllImport("kernel32.dll")]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long created,
        out long exited, out long kernel, out long user);

    private sealed record Instance(string App, SafeProcessHandle Handle, long Created);
    private readonly Dictionary<uint, Instance> _live = [];
    private readonly int _session = System.Diagnostics.Process.GetCurrentProcess().SessionId;

    internal void Scan(ActivityBatch batch, DateTimeOffset from, DateTimeOffset now)
    {
        foreach (var (pid, instance) in _live)
        {
            const uint WaitTimeout = 258;
            if (WaitForSingleObject(instance.Handle, 0) == WaitTimeout) continue;
            if (GetProcessTimes(instance.Handle, out long birth, out long exit, out _, out _)
                && birth == instance.Created && exit > 0) Record(instance, exit);
            instance.Handle.Dispose();
            _live.Remove(pid);
        }

        int level = 0;
        if (!Enumerate(IntPtr.Zero, ref level, _session, out var entries, out int count))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            int size = Marshal.SizeOf<Entry>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<Entry>(entries + i * size);
                if (item.Session != _session || _live.ContainsKey(item.Pid)) continue;
                var name = Path.GetFileNameWithoutExtension(Marshal.PtrToStringUni(item.Name));
                if (string.IsNullOrEmpty(name) || ProcessFilter.ShouldIgnoreProcess(name)) continue;
                const int QueryLimitedAndSynchronize = 0x1000 | 0x100000;
                var handle = OpenProcess(QueryLimitedAndSynchronize, false, item.Pid);
                if (handle.IsInvalid || !GetProcessTimes(handle, out long created, out _, out _, out _))
                {
                    handle.Dispose();
                    continue;
                }
                // Resolve on the opened object in case the snapshot PID has been reused.
                var resolved = Path.GetFileNameWithoutExtension(
                    Helpers.Win32Interop.QueryProcessImagePath(handle.DangerousGetHandle()));
                if (string.IsNullOrEmpty(resolved) || ProcessFilter.ShouldIgnoreProcess(resolved))
                {
                    handle.Dispose();
                    continue;
                }
                _live.Add(item.Pid, new(resolved, handle, created));
            }
        }
        finally { Free(0, entries, count); }

        foreach (var instance in _live.Values) Record(instance, 0);

        void Record(Instance instance, long exit)
        {
            var start = DateTimeOffset.FromFileTime(instance.Created);
            var end = exit == 0 ? now : DateTimeOffset.FromFileTime(exit);
            if (start < from) start = from;
            if (end > now) end = now;
            if (end > start) batch.Add(instance.App, start.ToOffset(from.Offset), end);
        }
    }

    public void Dispose()
    {
        foreach (var instance in _live.Values) instance.Handle.Dispose();
        _live.Clear();
    }
}
