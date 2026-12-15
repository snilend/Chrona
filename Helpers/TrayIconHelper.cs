// Modified for Chrona.
using static ScreenTimeTracker.Helpers.Win32Interop;

namespace ScreenTimeTracker.Helpers;

public sealed class TrayIconHelper : IDisposable
{
    private const uint WM_TRAYICON_MSG = 0x0401;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_RBUTTONUP = 0x0205;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;

    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x0010;
    private const uint LR_DEFAULTSIZE = 0x0040;
    private const uint LR_SHARED = 0x8000;

    private readonly IntPtr _hWnd;
    private readonly IntPtr _hIcon;
    private readonly uint _taskbarCreatedMessage;
    private bool _isIconAdded;
    private bool _disposed;
    private NOTIFYICONDATA _notifyIconData;

    public event EventHandler? ShowClicked;
    public event EventHandler? ActionsClicked;

    public TrayIconHelper(IntPtr ownerHwnd)
    {
        if (ownerHwnd == IntPtr.Zero)
            throw new ArgumentException("Owner window handle cannot be zero.", nameof(ownerHwnd));

        _hWnd = ownerHwnd;
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");

        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "ChronaIcon.ico");
        if (File.Exists(iconPath))
            _hIcon = LoadImage(IntPtr.Zero, iconPath, IMAGE_ICON, 0, 0, LR_LOADFROMFILE | LR_DEFAULTSIZE | LR_SHARED);

    }

    public void AddIcon(string tip = "Chrona")
    {
        if (_disposed || _hIcon == IntPtr.Zero || _hWnd == IntPtr.Zero) return;

        _notifyIconData = new NOTIFYICONDATA
        {
            cbSize = NotifyIconDataSize,
            hWnd = _hWnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON_MSG,
            hIcon = _hIcon,
            szTip = tip
        };
        RegisterIcon();
    }

    private void RegisterIcon()
    {
        if (Shell_NotifyIcon(NIM_ADD, ref _notifyIconData) || Shell_NotifyIcon(NIM_MODIFY, ref _notifyIconData))
            _isIconAdded = true;
    }

    public void RemoveIcon()
    {
        if (_isIconAdded && Shell_NotifyIcon(NIM_DELETE, ref _notifyIconData))
            _isIconAdded = false;
    }

    public void HandleWindowMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (_disposed) return;

        if (_taskbarCreatedMessage != 0 && msg == _taskbarCreatedMessage)
        {
            if (_notifyIconData.cbSize != 0) RegisterIcon();
            return;
        }

        if (msg != WM_TRAYICON_MSG) return;
        if ((uint)lParam == WM_RBUTTONUP) ActionsClicked?.Invoke(this, EventArgs.Empty);
        else if ((uint)lParam == WM_LBUTTONUP) ShowClicked?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RemoveIcon();
    }
}
