using ScreenTimeTracker.Helpers;
using ScreenTimeTracker.Models;
using System.Runtime.InteropServices;

namespace ScreenTimeTracker.Services;

internal sealed class ActivityMonitor : IDisposable
{
    [DllImport("kernel32.dll")]
    private static extern bool QueryUnbiasedInterruptTime(out long ticks);
    [DllImport("kernel32.dll")]
    private static extern uint GetTickCount();
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref Input input);
    [StructLayout(LayoutKind.Sequential)]
    private struct Input { internal uint Size, Tick; }

    private readonly DatabaseService _db;
    private readonly ProcessInventory _inventory = new();
    private readonly object _gate = new();
    private readonly object _writing = new();
    private readonly Queue<ActivityBatch> _queue = [];
    private readonly Timer _timer;
    private ActivityBatch _batch = new();
    private DateTimeOffset _last, _scan, _checkpoint;
    private DateTime _pruned;
    private long _awake;
    private string? _focus;
    private long? _age;
    private bool _running, _interactive, _disposed;
    internal volatile bool Delayed;
    internal volatile bool Incomplete;

    internal ActivityMonitor(DatabaseService db)
    {
        _db = db;
        _timer = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
    }

    internal void SetState(bool running, bool interactive)
    {
        lock (_gate)
        {
            if (_disposed || (_running == running && _interactive == interactive)) return;
            if (_running) Observe(true);
            if (running && !_running)
            {
                _last = _scan = _checkpoint = DateTimeOffset.Now;
                QueryUnbiasedInterruptTime(out _awake);
                Scan(_last);
            }
            _running = running;
            _interactive = interactive && running;
            CaptureFocus();
            if (!running) _inventory.Dispose();
            int period = !running ? Timeout.Infinite : _interactive ? 2000 : 15000;
            _timer.Change(period, period);
        }
        _ = Task.Run(Drain);
    }

    internal void ForegroundChanged()
    {
        try
        {
            lock (_gate)
                if (_interactive && !_disposed) Observe(false);
        }
        catch (Exception ex) { Incomplete = true; App.LogException("Activity focus failed", ex); }
    }

    private void Tick()
    {
        try
        {
            lock (_gate)
            {
                if (!_running || _disposed) return;
                Observe(false);
                if (_queue.Count == 0) return;
            }
            Drain();
        }
        catch (Exception ex) { Incomplete = true; App.LogException("Activity observation failed", ex); }
    }

    private void CaptureFocus()
    {
        _focus = null;
        _age = null;
        if (!_interactive) return;
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero || Win32Interop.GetWindowThreadProcessId(window, out var pid) == 0) return;
        var app = Path.GetFileNameWithoutExtension(Win32Interop.TryGetProcessImagePath((int)pid));
        if (string.IsNullOrEmpty(app) || ProcessFilter.ShouldIgnoreProcess(app) ||
            GetForegroundWindow() != window || Win32Interop.GetWindowThreadProcessId(window, out var check) == 0 ||
            check != pid) return;
        _focus = app;
        var input = new Input { Size = 8 };
        if (GetLastInputInfo(ref input))
            _age = unchecked(GetTickCount() - input.Tick);
    }

    private void Observe(bool flush)
    {
        var now = DateTimeOffset.Now;
        bool valid = QueryUnbiasedInterruptTime(out long awake);
        var elapsed = TimeSpan.FromTicks(awake - _awake);
        var previousFocus = _focus;
        var previousAge = _age;
        CaptureFocus();
        // Reject unobserved sleep and wall-clock jumps even if broadcasts were missed.
        if (!valid || elapsed < TimeSpan.Zero || (now - _last - elapsed).Duration() > TimeSpan.FromSeconds(1)
            || now < _last || now.Offset != _last.Offset)
        {
            Scan(_last);
            _inventory.Dispose();
            _scan = now;
            flush = true;
        }
        else if (previousFocus != null)
            _batch.AddFocus(previousFocus, _last, now, previousAge, previousFocus == _focus ? _age : null);

        _last = now;
        _awake = awake;
        flush |= (now - _checkpoint).TotalSeconds >= 60;
        if (flush || (now - _scan).TotalSeconds >= 15) Scan(now);
        if (!flush) return;
        if (_queue.Count >= 30) { _queue.Dequeue(); Incomplete = true; }
        _queue.Enqueue(_batch);
        _batch = new();
        _checkpoint = now;
    }

    private void Scan(DateTimeOffset now)
    {
        try { _inventory.Scan(_batch, _scan, now); }
        catch (Exception ex) { Incomplete = true; App.LogException("Process enumeration failed", ex); }
        _scan = now;
    }

    internal void Checkpoint()
    {
        lock (_gate)
            if (_running && !_disposed) Observe(true);
        Drain();
    }

    private void Drain()
    {
        lock (_writing)
        {
            try
            {
                lock (_gate) if (_disposed) return;
                while (true)
                {
                    ActivityBatch batch;
                    lock (_gate)
                    {
                        if (_queue.Count == 0) break;
                        batch = _queue.Peek();
                    }
                    _db.SaveActivity(batch);
                    lock (_gate)
                        if (_queue.TryPeek(out var head) && head == batch) _queue.Dequeue();
                }
                if (_pruned != DateTime.Today)
                {
                    int days = _db.Retention();
                    if (days > 0) _db.SetRetention(days, DateTime.Today);
                    _pruned = DateTime.Today;
                }
                Delayed = false;
            }
            catch (Exception ex)
            {
                if (!Delayed) App.LogException("Activity saving delayed", ex);
                Delayed = true;
            }
        }
    }

    internal void ChangeRetention(int days)
    {
        lock (_writing)
        {
            Drain();
            if (Delayed) throw new IOException("Pending activity has not been saved.");
            _db.SetRetention(days, DateTime.Today);
            _pruned = DateTime.Today;
        }
    }

    internal bool Reset(Func<bool> reset)
    {
        lock (_writing)
        {
            if (!reset()) return false;
            lock (_gate) { _queue.Clear(); _batch = new(); Incomplete = Delayed = false; }
            return true;
        }
    }

    public void Dispose()
    {
        SetState(false, false);
        Drain();
        lock (_writing)
        lock (_gate)
        {
            _disposed = true;
            _timer.Dispose();
            _inventory.Dispose();
        }
    }
}
