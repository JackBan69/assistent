using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Assistent;

public partial class ThemedDialogWindow : Window
{
    private readonly MessageBoxButton _buttons;
    private readonly MessageBoxImage _image;

    public ThemedDialogWindow(
        string message,
        string caption,
        MessageBoxButton buttons,
        MessageBoxImage image)
    {
        InitializeComponent();

        _buttons = buttons;
        _image = image;
        Title = caption;
        DialogTitleText.Text = caption;
        DialogMessageText.Text = message;

        SetIcon(image);
        CreateButtons(buttons);
    }

    public MessageBoxResult Result { get; private set; }

    private void CreateButtons(MessageBoxButton buttons)
    {
        var options = buttons switch
        {
            MessageBoxButton.OK => new[] { ("ОК", MessageBoxResult.OK) },
            MessageBoxButton.OKCancel => new[]
            {
                ("ОК", MessageBoxResult.OK),
                ("Отмена", MessageBoxResult.Cancel)
            },
            MessageBoxButton.YesNo => new[]
            {
                ("Да", MessageBoxResult.Yes),
                ("Нет", MessageBoxResult.No)
            },
            MessageBoxButton.YesNoCancel => new[]
            {
                ("Да", MessageBoxResult.Yes),
                ("Нет", MessageBoxResult.No),
                ("Отмена", MessageBoxResult.Cancel)
            },
            _ => new[] { ("ОК", MessageBoxResult.OK) }
        };

        var defaultResult = buttons == MessageBoxButton.YesNo && _image == MessageBoxImage.Warning
            ? MessageBoxResult.No
            : options[0].Item2;
        foreach (var (label, result) in options)
        {
            var styleKey = result == MessageBoxResult.Yes && _image == MessageBoxImage.Warning
                ? "DangerButtonStyle"
                : result is MessageBoxResult.Yes or MessageBoxResult.OK
                    ? "WorkspaceActionButtonStyle"
                    : "HeaderButtonStyle";

            var button = new System.Windows.Controls.Button
            {
                Content = label,
                MinWidth = 82,
                Height = 32,
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(6, 0, 0, 0),
                Style = (Style)FindResource(styleKey),
                IsDefault = result == defaultResult
            };
            button.Click += (_, _) => Finish(result);
            DialogButtonsPanel.Children.Add(button);
        }
    }

    private void SetIcon(MessageBoxImage image)
    {
        string glyph;
        Color background;
        Color foreground;

        if (image == MessageBoxImage.Error || image == MessageBoxImage.Hand || image == MessageBoxImage.Stop)
        {
            glyph = "×";
            background = Color.FromRgb(75, 43, 52);
            foreground = Color.FromRgb(255, 151, 153);
        }
        else if (image == MessageBoxImage.Warning || image == MessageBoxImage.Exclamation)
        {
            glyph = "!";
            background = Color.FromRgb(77, 61, 36);
            foreground = Color.FromRgb(242, 201, 109);
        }
        else if (image == MessageBoxImage.Question)
        {
            glyph = "?";
            background = Color.FromRgb(45, 64, 86);
            foreground = Color.FromRgb(177, 200, 245);
        }
        else if (image == MessageBoxImage.Information || image == MessageBoxImage.Asterisk)
        {
            glyph = "i";
            background = Color.FromRgb(39, 62, 81);
            foreground = Color.FromRgb(139, 200, 243);
        }
        else
        {
            DialogIconBorder.Visibility = Visibility.Collapsed;
            return;
        }

        DialogIconText.Text = glyph;
        DialogIconBorder.Background = new SolidColorBrush(background);
        DialogIconText.Foreground = new SolidColorBrush(foreground);
        DialogIconBorder.Visibility = Visibility.Visible;
    }

    private void Finish(MessageBoxResult result)
    {
        Result = result;
        Close();
    }

    private MessageBoxResult GetDismissResult()
    {
        return _buttons switch
        {
            MessageBoxButton.YesNo => MessageBoxResult.No,
            MessageBoxButton.YesNoCancel or MessageBoxButton.OKCancel => MessageBoxResult.Cancel,
            _ => MessageBoxResult.OK
        };
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Finish(GetDismissResult());
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Finish(GetDismissResult());
            e.Handled = true;
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (Result == MessageBoxResult.None)
        {
            Result = GetDismissResult();
        }

        base.OnClosing(e);
    }
}

public static class DialogService
{
    public static MessageBoxResult Show(
        Window owner,
        string message,
        string caption,
        MessageBoxButton buttons,
        MessageBoxImage image)
    {
        var dialog = new ThemedDialogWindow(message, caption, buttons, image)
        {
            Owner = owner
        };

        dialog.ShowDialog();
        return dialog.Result;
    }
}
