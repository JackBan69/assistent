using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Assistent;

internal enum GlobalHotkeyAction
{
    Topmost = 1,
    ClickThrough = 2,
    Opacity = 3,
    Close = 4
}

internal sealed class GlobalHotkeyManager : IDisposable
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WmHotkey = 0x0312;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpFrameChanged = 0x0020;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;

    private readonly Dictionary<int, GlobalHotkeyAction> _registeredActions = [];
    private readonly List<string> _unavailableHotkeys = [];
    private IntPtr _windowHandle;
    private HwndSource? _windowSource;
    private bool _isDisposed;

    public IReadOnlyList<string> UnavailableHotkeys => _unavailableHotkeys;

    public event Action<GlobalHotkeyAction>? HotkeyPressed;

    public void Initialize(Window window)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (_windowHandle != IntPtr.Zero)
        {
            return;
        }

        _windowHandle = new WindowInteropHelper(window).Handle;
        _windowSource = HwndSource.FromHwnd(_windowHandle);
        _windowSource?.AddHook(WindowProcedure);

        RegisterHotkey(GlobalHotkeyAction.Topmost, 'T');
        RegisterHotkey(GlobalHotkeyAction.ClickThrough, 'I');
        RegisterHotkey(GlobalHotkeyAction.Opacity, 'P');
        RegisterHotkey(GlobalHotkeyAction.Close, 'Q');
    }

    public void SetClickThrough(bool value)
    {
        if (_windowHandle == IntPtr.Zero)
        {
            return;
        }

        var extendedStyle = GetWindowLongPtr(_windowHandle, GwlExStyle).ToInt64();
        if (value)
        {
            extendedStyle |= WsExTransparent;
        }
        else
        {
            extendedStyle &= ~((long)WsExTransparent);
        }

        SetWindowLongPtr(_windowHandle, GwlExStyle, new IntPtr(extendedStyle));
        SetWindowPos(_windowHandle, IntPtr.Zero, 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoZOrder | SwpFrameChanged);
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        if (_windowHandle != IntPtr.Zero)
        {
            foreach (var hotkeyId in _registeredActions.Keys)
            {
                UnregisterHotKey(_windowHandle, hotkeyId);
            }
        }

        _registeredActions.Clear();
        _windowSource?.RemoveHook(WindowProcedure);
        _windowSource = null;
        _windowHandle = IntPtr.Zero;
        HotkeyPressed = null;
        _isDisposed = true;
    }

    private void RegisterHotkey(GlobalHotkeyAction action, char key)
    {
        var id = (int)action;
        if (RegisterHotKey(_windowHandle, id, ModControl | ModAlt | ModNoRepeat, (uint)key))
        {
            _registeredActions.Add(id, action);
        }
        else
        {
            _unavailableHotkeys.Add($"Ctrl+Alt+{key}");
        }
    }

    private IntPtr WindowProcedure(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmHotkey || !_registeredActions.TryGetValue(wParam.ToInt32(), out var action))
        {
            return IntPtr.Zero;
        }

        handled = true;
        HotkeyPressed?.Invoke(action);
        return IntPtr.Zero;
    }

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int index) =>
        IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, index)
            : new IntPtr(GetWindowLong32(hWnd, index));

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr newValue) =>
        IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, index, newValue)
            : new IntPtr(SetWindowLong32(hWnd, index, newValue.ToInt32()));

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int index, IntPtr newValue);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int index, int newValue);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter,
        int x, int y, int width, int height, uint flags);
}
