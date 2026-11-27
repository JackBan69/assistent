using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Assistent;

internal enum GlobalHotkeyAction
{
    Topmost = 1,
    MinimizeRestore = 2
}

internal sealed class GlobalHotkeyManager : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int ErrorHotkeyAlreadyRegistered = 1409;
    private const uint ModNoRepeat = 0x4000;

    private readonly Dictionary<int, GlobalHotkeyAction> _registeredActions = [];
    private readonly Dictionary<GlobalHotkeyAction, HotkeyShortcut> _configuredShortcuts = [];
    private readonly Dictionary<GlobalHotkeyAction, string> _registrationErrors = [];
    private IntPtr _windowHandle;
    private HwndSource? _windowSource;
    private bool _isDisposed;

    public IReadOnlyCollection<string> StatusMessages => _registrationErrors.Values.ToArray();

    public event Action<GlobalHotkeyAction>? HotkeyPressed;

    public void Initialize(Window window, string topmostShortcut, string minimizeRestoreShortcut)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (_windowHandle != IntPtr.Zero)
        {
            return;
        }

        _windowHandle = new WindowInteropHelper(window).Handle;
        _windowSource = HwndSource.FromHwnd(_windowHandle);
        _windowSource?.AddHook(WindowProcedure);

        RegisterInitialHotkey(
            GlobalHotkeyAction.Topmost,
            topmostShortcut,
            HotkeyShortcut.DefaultTopmost);
        RegisterInitialHotkey(
            GlobalHotkeyAction.MinimizeRestore,
            minimizeRestoreShortcut,
            HotkeyShortcut.DefaultMinimizeRestore);
    }

    public string GetShortcutDisplay(GlobalHotkeyAction action)
    {
        return _configuredShortcuts.TryGetValue(action, out var shortcut)
            ? shortcut.ToDisplayString()
            : "Не назначено";
    }

    public string GetShortcutStorageValue(GlobalHotkeyAction action)
    {
        return _configuredShortcuts.TryGetValue(action, out var shortcut)
            ? shortcut.ToStorageString()
            : string.Empty;
    }

    public void BeginCapture()
    {
        if (_windowHandle == IntPtr.Zero)
        {
            return;
        }

        foreach (var hotkeyId in _registeredActions.Keys.ToArray())
        {
            UnregisterHotKey(_windowHandle, hotkeyId);
        }

        _registeredActions.Clear();
    }

    public void EndCapture()
    {
        var registeredShortcuts = new HashSet<HotkeyShortcut>();
        foreach (var (action, shortcut) in _configuredShortcuts)
        {
            var hotkeyId = (int)action;
            if (_registeredActions.ContainsKey(hotkeyId))
            {
                continue;
            }

            if (!registeredShortcuts.Add(shortcut))
            {
                _registrationErrors[action] = $"Сочетание {shortcut.ToDisplayString()} уже назначено другой команде.";
                continue;
            }

            if (!TryRegisterHotkey(action, shortcut, out var errorCode))
            {
                _registrationErrors[action] = DescribeRegistrationError(shortcut, errorCode);
            }
        }
    }

    public bool TrySetHotkey(GlobalHotkeyAction action, HotkeyShortcut shortcut, out string errorMessage)
    {
        if (_windowHandle == IntPtr.Zero)
        {
            errorMessage = "Горячие клавиши ещё не инициализированы.";
            return false;
        }

        if (_configuredShortcuts.Any(pair => pair.Key != action && pair.Value == shortcut))
        {
            errorMessage = "Это сочетание уже назначено другой команде.";
            return false;
        }

        var hotkeyId = (int)action;
        var wasRegistered = _registeredActions.Remove(hotkeyId);
        var hadPreviousShortcut = _configuredShortcuts.TryGetValue(action, out var previousShortcut);
        if (wasRegistered)
        {
            UnregisterHotKey(_windowHandle, hotkeyId);
        }

        if (TryRegisterHotkey(action, shortcut, out var errorCode))
        {
            _configuredShortcuts[action] = shortcut;
            _registrationErrors.Remove(action);
            errorMessage = string.Empty;
            return true;
        }

        errorMessage = DescribeRegistrationError(shortcut, errorCode);
        if (wasRegistered && hadPreviousShortcut &&
            !TryRegisterHotkey(action, previousShortcut, out var restoreError))
        {
            _registrationErrors[action] = DescribeRegistrationError(previousShortcut, restoreError);
        }

        return false;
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
        _configuredShortcuts.Clear();
        _registrationErrors.Clear();
        _windowSource?.RemoveHook(WindowProcedure);
        _windowSource = null;
        _windowHandle = IntPtr.Zero;
        HotkeyPressed = null;
        _isDisposed = true;
    }

    private void RegisterInitialHotkey(
        GlobalHotkeyAction action,
        string configuredValue,
        HotkeyShortcut defaultShortcut)
    {
        var shortcut = HotkeyShortcut.TryParse(configuredValue, out var parsedShortcut)
            ? parsedShortcut
            : defaultShortcut;
        _configuredShortcuts[action] = shortcut;
        if (_configuredShortcuts.Any(pair => pair.Key != action && pair.Value == shortcut))
        {
            _registrationErrors[action] = $"Сочетание {shortcut.ToDisplayString()} уже назначено другой команде.";
            return;
        }

        if (!TryRegisterHotkey(action, shortcut, out var errorCode))
        {
            _registrationErrors[action] = DescribeRegistrationError(shortcut, errorCode);
        }
    }

    private bool TryRegisterHotkey(GlobalHotkeyAction action, HotkeyShortcut shortcut, out int errorCode)
    {
        var id = (int)action;
        if (RegisterHotKey(_windowHandle, id, shortcut.NativeModifiers | ModNoRepeat, shortcut.VirtualKey))
        {
            _registeredActions[id] = action;
            _registrationErrors.Remove(action);
            errorCode = 0;
            return true;
        }

        errorCode = Marshal.GetLastWin32Error();
        return false;
    }

    private static string DescribeRegistrationError(HotkeyShortcut shortcut, int errorCode)
    {
        return errorCode == ErrorHotkeyAlreadyRegistered
            ? $"Сочетание {shortcut.ToDisplayString()} уже занято другим приложением."
            : $"Не удалось зарегистрировать {shortcut.ToDisplayString()} (ошибка Windows {errorCode}).";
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
