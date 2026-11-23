using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Assistent;

internal enum GlobalHotkeyAction
{
    Topmost = 1,
    Close = 2
}

internal sealed class GlobalHotkeyManager : IDisposable
{
    private const int WmHotkey = 0x0312;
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
        RegisterHotkey(GlobalHotkeyAction.Close, 'Q');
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

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

}
