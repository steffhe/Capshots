// The launcher's window (Windows only, built in code like the game's UI): the Capshots icon and
// installed version, the update status with a progress bar, and PLAY / RETRY UPDATE / QUIT.
// Program drives it; a choice is awaited with WaitForChoiceAsync. Closing the window quits,
// except while an update is downloading or being installed.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Capshots.WindowsLauncher;

internal enum LauncherChoice
{
    Play,
    Retry,
    Quit
}

internal sealed class LauncherWindow : Window
{
    private static readonly Brush Ink = Brush("#101A2A");
    private static readonly Brush Text = Brush("#F1F5FA");
    private static readonly Brush Muted = Brush("#AABCD2");
    private static readonly Brush Gold = Brush("#E8BD68");
    private static readonly Brush Track = Brush("#29394F");

    private readonly TextBlock version = new() { FontSize = 13, Foreground = Muted, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock heading = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Text };
    private readonly TextBlock detail = new() { FontSize = 13, Foreground = Muted, Margin = new Thickness(0, 6, 0, 14), TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar progress = new() { Height = 6, Minimum = 0, Maximum = 100, Foreground = Gold, Background = Track, BorderThickness = new Thickness(0) };
    private readonly Button play, retry, quit;
    private TaskCompletionSource<LauncherChoice>? choice;
    private bool closable = true;

    public LauncherWindow(string installedVersion)
    {
        Title = "Capshots";
        Width = 640;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ink;
        Foreground = Text;
        FontFamily = new FontFamily("Segoe UI");
        version.Text = installedVersion;

        var logo = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Capshots.png")),
            Width = 112,
            Height = 112,
            Margin = new Thickness(0, 0, 24, 0),
            VerticalAlignment = VerticalAlignment.Top
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "HELGELAND GAMES", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Gold });
        titles.Children.Add(new TextBlock { Text = "CAPSHOTS", FontSize = 40, FontWeight = FontWeights.Bold, Foreground = Text });
        titles.Children.Add(version);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 24) };
        DockPanel.SetDock(logo, Dock.Left);
        header.Children.Add(logo);
        header.Children.Add(titles);

        play = NewButton("PLAY", Gold, Ink, 160);
        play.IsDefault = true;
        play.Click += (_, _) => Choose(LauncherChoice.Play);
        retry = NewButton("RETRY UPDATE", Track, Text, 150);
        retry.Visibility = Visibility.Collapsed;
        retry.Click += (_, _) => Choose(LauncherChoice.Retry);
        quit = NewButton("QUIT", Track, Text, 100);
        quit.Click += (_, _) => Choose(LauncherChoice.Quit);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        buttons.Children.Add(quit);
        buttons.Children.Add(retry);
        buttons.Children.Add(play);

        var layout = new StackPanel { Margin = new Thickness(32, 28, 32, 28) };
        layout.Children.Add(header);
        layout.Children.Add(heading);
        layout.Children.Add(detail);
        layout.Children.Add(progress);
        layout.Children.Add(buttons);
        Content = layout;

        KeyDown += (_, e) => { if (e.Key == Key.Escape && closable) Choose(LauncherChoice.Quit); };
        // Never interrupt a download or package application; otherwise closing means quit.
        Closing += (_, e) =>
        {
            if (Application.Current.Dispatcher.HasShutdownStarted) return;
            e.Cancel = true;
            if (closable) Choose(LauncherChoice.Quit);
        };
    }

    // The next button press (or close). A press made while nothing waits is kept for the next wait.
    public Task<LauncherChoice> WaitForChoiceAsync()
    {
        if (choice == null || choice.Task.IsCompleted) choice = new TaskCompletionSource<LauncherChoice>();
        return choice.Task;
    }

    // Waiting on the player: Play is available; Retry only after a failed update
    public void Ready(string title, string message, bool canRetry = false)
    {
        SetState(title, message, null, playable: true);
        progress.Visibility = Visibility.Collapsed;
        retry.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
    }

    // Working: percent null is indeterminate. Play stays available while only checking.
    public void Busy(string title, string message, int? percent, bool playable)
    {
        SetState(title, message, percent, playable);
        progress.Visibility = Visibility.Visible;
        retry.Visibility = Visibility.Collapsed;
    }

    private void SetState(string title, string message, int? percent, bool playable)
    {
        heading.Text = title;
        detail.Text = message;
        progress.IsIndeterminate = !percent.HasValue;
        progress.Value = Math.Clamp(percent ?? 0, 0, 100);
        play.IsEnabled = playable;
        quit.IsEnabled = playable;
        closable = playable;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (playable) play.Focus();
    }

    private void Choose(LauncherChoice picked)
    {
        if (choice == null || choice.Task.IsCompleted) choice = new TaskCompletionSource<LauncherChoice>();
        choice.TrySetResult(picked);
    }

    private static Button NewButton(string label, Brush background, Brush foreground, double width)
    {
        return new Button
        {
            Content = label,
            Width = width,
            Height = 42,
            Margin = new Thickness(10, 0, 0, 0),
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Background = background,
            Foreground = foreground,
            Cursor = Cursors.Hand,
            Template = ButtonTemplate.Value
        };
    }

    // Flat rounded button: dims on hover, fades when disabled, outlined with keyboard focus
    private static readonly Lazy<ControlTemplate> ButtonTemplate = new(() => (ControlTemplate)XamlReader.Parse(
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
        "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
        "<Border x:Name='Face' Background='{TemplateBinding Background}' CornerRadius='6' BorderBrush='#F1F5FA' BorderThickness='0'>" +
        "<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
        "<ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Face' Property='Opacity' Value='0.85'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Face' Property='BorderThickness' Value='2'/></Trigger>" +
        "<Trigger Property='IsEnabled' Value='False'><Setter TargetName='Face' Property='Opacity' Value='0.35'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>"));

    private static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
