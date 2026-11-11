namespace Assistent;

public sealed record AppSettings(
    bool AlwaysOnTop,
    bool ClickThrough,
    double Opacity,
    bool EditMode)
{
    public static AppSettings Default { get; } = new(
        AlwaysOnTop: true,
        ClickThrough: false,
        Opacity: 0.94,
        EditMode: false);
}
