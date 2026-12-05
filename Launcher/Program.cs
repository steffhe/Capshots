// Windows-only entry point. The launcher remains alive while Unity runs and applies
// updates only when the game has exited. Player data remains owned by Unity.
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Velopack;
using Velopack.Sources;

namespace Capshots.WindowsLauncher;

internal static class Program
{
    private const int ManagedUpdateExitCode = 42; // Assets/Scripts/Launcher.UpdateCheck.cs
    private const string Repository = "https://github.com/steffhe/Capshots";

    [STAThread]
    private static void Main()
    {
        // Lifecycle hooks must run before any UI. Apply pending updates ourselves,
        // only after acquiring the launcher lock and confirming Unity has exited.
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        using var mutex = new Mutex(false, @"Local\HelgelandGames.Capshots.Launcher");
        bool acquired;
        try { acquired = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) return;

        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Startup += async (_, _) =>
            {
                var window = new UpdateWindow();
                try
                {
                    await RunAsync(window);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Capshots could not start.\n\n" + ex.Message,
                        "Capshots", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally { app.Shutdown(); }
            };
            app.Run();
        }
        finally { mutex.ReleaseMutex(); }
    }

    private static async Task RunAsync(UpdateWindow window)
    {
        string gameDirectory = Path.Combine(AppContext.BaseDirectory, "Game");
        string gameExe = Path.Combine(gameDirectory, "Capshots.exe");
        if (!File.Exists(gameExe))
            throw new FileNotFoundException("The game files are missing. Reinstall Capshots.", gameExe);

        var manager = new UpdateManager(new GithubSource(Repository, null, false));
        bool requested = false;
        do
        {
            // Also guard against a game started directly, or an orphaned game after
            // a launcher crash. Be conservative about locked Unity files.
            var running = Process.GetProcessesByName("Capshots");
            try
            {
                if (running.Length != 0)
                {
                    MessageBox.Show("Close the running Capshots game before opening the launcher.",
                        "Capshots", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
            }
            finally { foreach (var process in running) process.Dispose(); }

            if (manager.IsInstalled)
                await CheckAndUpdateAsync(manager, window, requested);

            window.Hide();
            var start = new ProcessStartInfo(gameExe)
            {
                WorkingDirectory = gameDirectory,
                UseShellExecute = false
            };
            if (manager.IsInstalled) start.ArgumentList.Add("--capshots-managed");
            using var game = Process.Start(start)
                ?? throw new InvalidOperationException("Failed to start the game.");
            await game.WaitForExitAsync();
            requested = manager.IsInstalled && game.ExitCode == ManagedUpdateExitCode;
        } while (requested);
    }

    private static async Task CheckAndUpdateAsync(UpdateManager manager, UpdateWindow window, bool requested)
    {
        while (true)
        {
            try
            {
                if (requested) window.Status("Checking for updates…", "Please wait", null);
                // Do not make an unavailable GitHub service prevent offline practice.
                var update = await manager.CheckForUpdatesAsync().WaitAsync(TimeSpan.FromSeconds(12));
                if (update == null)
                {
                    if (requested)
                        MessageBox.Show("No newer installable version is available yet.",
                            "Capshots", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                window.Status("Updating Capshots", "Preparing download…", 0);
                if (!window.IsVisible) window.Show();
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
                await manager.DownloadUpdatesAsync(update, progress =>
                    window.Dispatcher.Invoke(() => window.Status("Updating Capshots",
                        $"Downloading and verifying · {progress}%", progress)), timeout.Token);
                window.Status("Installing update", "Capshots will restart automatically.", null);
                // Unity is not running. Velopack exits this process and starts the
                // updated launcher, which will then start the updated Unity build.
                manager.ApplyUpdatesAndRestart(update.TargetFullRelease);
                return;
            }
            catch (Exception ex)
            {
                if (!requested && !window.IsVisible) return;
                window.Status("Update unavailable", "Your installed game is still available.", 0);
                var retry = MessageBox.Show("The update could not be completed.\n\n" + ex.Message +
                    "\n\nRetry the update? Choose No to play the installed version.",
                    "Capshots", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (retry != MessageBoxResult.Yes) return;
            }
        }
    }
}

internal sealed class UpdateWindow : Window
{
    private readonly TextBlock heading = new() { FontSize = 25, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock detail = new() { FontSize = 14, Margin = new Thickness(0, 12, 0, 18), TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar progress = new() { Height = 7, Minimum = 0, Maximum = 100 };

    public UpdateWindow()
    {
        Title = "Capshots";
        Width = 480;
        Height = 230;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brush("#101A2A");
        Foreground = Brush("#F1F5FA");
        FontFamily = new FontFamily("Segoe UI");
        heading.Foreground = Foreground;
        detail.Foreground = Brush("#AABCD2");
        progress.Foreground = Brush("#E8BD68");
        progress.Background = Brush("#29394F");
        var layout = new StackPanel { Margin = new Thickness(28) };
        layout.Children.Add(new TextBlock
        {
            Text = "CAPSHOTS  /  HELGELAND GAMES",
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            Foreground = Brush("#E8BD68"),
            Margin = new Thickness(0, 0, 0, 18)
        });
        layout.Children.Add(heading);
        layout.Children.Add(detail);
        layout.Children.Add(progress);
        Content = layout;
        // Do not interrupt package application or leave Unity orphaned by closing
        // the transient progress window. Normal game exit shuts down the app.
        Closing += (_, e) => { if (!Application.Current.Dispatcher.HasShutdownStarted) e.Cancel = true; };
    }

    public void Status(string title, string message, int? percent)
    {
        heading.Text = title;
        detail.Text = message;
        progress.IsIndeterminate = !percent.HasValue;
        progress.Value = Math.Clamp(percent ?? 0, 0, 100);
    }

    private static SolidColorBrush Brush(string hex) =>
        new((Color)ColorConverter.ConvertFromString(hex));
}
