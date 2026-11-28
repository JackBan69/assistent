using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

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
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const int VkControl = 0x11;
    private const int VkLeftControl = 0xA2;
    private const int VkRightControl = 0xA3;
    private const int VkShift = 0x10;
    private const int VkLeftShift = 0xA0;
    private const int VkRightShift = 0xA1;
    private const int VkAlt = 0x12;
    private const int VkLeftAlt = 0xA4;
    private const int VkRightAlt = 0xA5;
    private const int VkLeftWindows = 0x5B;
    private const int VkRightWindows = 0x5C;

    private readonly Dictionary<int, GlobalHotkeyAction> _registeredActions = [];
    private readonly Dictionary<GlobalHotkeyAction, HotkeyShortcut> _configuredShortcuts = [];
    private readonly Dictionary<GlobalHotkeyAction, string> _registrationErrors = [];
    private readonly HashSet<uint> _swallowedKeysUntilRelease = [];
    private IntPtr _windowHandle;
    private HwndSource? _windowSource;
    private LowLevelKeyboardProc? _keyboardHookProc;
    private IntPtr _keyboardHook;
    private string? _keyboardHookError;
    private bool _isCapturing;
    private bool _isDisposed;

    public IReadOnlyCollection<string> StatusMessages
    {
        get
        {
            var messages = _registrationErrors.Values.ToList();
            if (_keyboardHookError is not null)
            {
                messages.Add(_keyboardHookError);
            }

            return messages;
        }
    }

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

        _keyboardHookProc = KeyboardHookProcedure;
        _keyboardHook = SetWindowsHookEx(
            WhKeyboardLl,
            _keyboardHookProc,
            GetModuleHandle(null),
            0);
        if (_keyboardHook == IntPtr.Zero)
        {
            var errorCode = Marshal.GetLastWin32Error();
            _keyboardHookProc = null;
            _keyboardHookError = $"Не удалось включить глобальный перехват клавиш (ошибка Windows {errorCode}); занятые сочетания могут быть недоступны.";
        }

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

        _isCapturing = true;
        foreach (var hotkeyId in _registeredActions.Keys.ToArray())
        {
            UnregisterHotKey(_windowHandle, hotkeyId);
        }

        _registeredActions.Clear();
        _swallowedKeysUntilRelease.Clear();
    }

    public void EndCapture()
    {
        _isCapturing = false;
        if (_keyboardHook != IntPtr.Zero)
        {
            return;
        }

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

        if (_keyboardHook != IntPtr.Zero)
        {
            _configuredShortcuts[action] = shortcut;
            _registrationErrors.Remove(action);
            errorMessage = string.Empty;
            return true;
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

        if (_keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
        }

        _registeredActions.Clear();
        _configuredShortcuts.Clear();
        _registrationErrors.Clear();
        _swallowedKeysUntilRelease.Clear();
        _windowSource?.RemoveHook(WindowProcedure);
        _windowSource = null;
        _keyboardHookProc = null;
        _keyboardHook = IntPtr.Zero;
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

        if (_keyboardHook == IntPtr.Zero && !TryRegisterHotkey(action, shortcut, out var errorCode))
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

    private IntPtr KeyboardHookProcedure(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code < 0)
        {
            return CallNextHookEx(_keyboardHook, code, wParam, lParam);
        }

        try
        {
            var message = wParam.ToInt32();
            var keyEvent = Marshal.PtrToStructure<KeyboardHookData>(lParam);
            if (message is WmKeyUp or WmSysKeyUp)
            {
                return _swallowedKeysUntilRelease.Remove(keyEvent.VirtualKey)
                    ? new IntPtr(1)
                    : CallNextHookEx(_keyboardHook, code, wParam, lParam);
            }

            if (message is not (WmKeyDown or WmSysKeyDown) || _isCapturing)
            {
                return CallNextHookEx(_keyboardHook, code, wParam, lParam);
            }

            if (_swallowedKeysUntilRelease.Contains(keyEvent.VirtualKey))
            {
                return new IntPtr(1);
            }

            if (TryGetMatchingAction(keyEvent.VirtualKey, GetCurrentModifiers(), out var action))
            {
                if (_windowSource is null || _windowSource.Dispatcher.HasShutdownStarted ||
                    _windowSource.Dispatcher.HasShutdownFinished)
                {
                    return CallNextHookEx(_keyboardHook, code, wParam, lParam);
                }

                var dispatcher = _windowSource.Dispatcher;
                if (action == GlobalHotkeyAction.MinimizeRestore && dispatcher.CheckAccess())
                {
                    HotkeyPressed?.Invoke(action);
                }
                else
                {
                    dispatcher.BeginInvoke(
                        DispatcherPriority.Normal,
                        new Action(() => HotkeyPressed?.Invoke(action)));
                }

                _swallowedKeysUntilRelease.Add(keyEvent.VirtualKey);
                return new IntPtr(1);
            }
        }
        catch (Exception exception)
        {
            Debug.WriteLine(exception);
        }

        return CallNextHookEx(_keyboardHook, code, wParam, lParam);
    }

    private bool TryGetMatchingAction(uint virtualKey, ModifierKeys modifiers, out GlobalHotkeyAction action)
    {
        foreach (var (candidateAction, shortcut) in _configuredShortcuts)
        {
            if (shortcut.VirtualKey == virtualKey && shortcut.Modifiers == modifiers)
            {
                action = candidateAction;
                return true;
            }
        }

        action = default;
        return false;
    }

    private static ModifierKeys GetCurrentModifiers()
    {
        var modifiers = ModifierKeys.None;
        if (IsKeyDown(VkControl, VkLeftControl, VkRightControl)) modifiers |= ModifierKeys.Control;
        if (IsKeyDown(VkAlt, VkLeftAlt, VkRightAlt)) modifiers |= ModifierKeys.Alt;
        if (IsKeyDown(VkShift, VkLeftShift, VkRightShift)) modifiers |= ModifierKeys.Shift;
        if (IsKeyDown(VkLeftWindows, VkRightWindows)) modifiers |= ModifierKeys.Windows;
        return modifiers;
    }

    private static bool IsKeyDown(int firstVirtualKey, int secondVirtualKey = 0, int thirdVirtualKey = 0)
    {
        return IsKeyDown(firstVirtualKey) ||
               (secondVirtualKey != 0 && IsKeyDown(secondVirtualKey)) ||
               (thirdVirtualKey != 0 && IsKeyDown(thirdVirtualKey));
    }

    private static bool IsKeyDown(int virtualKey)
    {
        return GetAsyncKeyState(virtualKey) < 0;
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
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc callback, IntPtr moduleHandle, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hookHandle);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hookHandle, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private delegate IntPtr LowLevelKeyboardProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardHookData
    {
        public uint VirtualKey;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }
}
