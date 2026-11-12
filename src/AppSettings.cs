namespace Assistent;

public sealed record AppSettings(
    bool AlwaysOnTop,
    bool ClickThrough,
    double Opacity,
    bool EditMode,
    double WindowWidth,
    double WindowHeight)
{
    public static AppSettings Default { get; } = new(
        AlwaysOnTop: true,
        ClickThrough: false,
        Opacity: 0.94,
        EditMode: false,
        WindowWidth: 1160,
        WindowHeight: 520);
}
