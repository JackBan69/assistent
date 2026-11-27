namespace Assistent;

public sealed record AppSettings(
    bool AlwaysOnTop,
    double Opacity,
    bool EditMode,
    double WindowWidth,
    double WindowHeight,
    double? WindowLeft,
    double? WindowTop,
    string TopmostHotkey,
    string MinimizeRestoreHotkey)
{
    public static AppSettings Default { get; } = new(
        AlwaysOnTop: true,
        Opacity: 0.94,
        EditMode: false,
        WindowWidth: 1160,
        WindowHeight: 520,
        WindowLeft: null,
        WindowTop: null,
        TopmostHotkey: "Ctrl+Alt+T",
        MinimizeRestoreHotkey: "Ctrl+Alt+M");
}
