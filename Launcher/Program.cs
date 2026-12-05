// Windows-only entry point for the installed game. Shows the launcher window (LauncherWindow):
// checks GitHub Releases for a newer stable package, downloads and applies it (restarting into the
// new launcher), and starts Unity when the player presses PLAY. The launcher stays alive, hidden,
// while Unity runs; the game's UPDATE button (exit code 42) brings it back to update. Updates are
// applied only when the game has exited. Player data remains owned by Unity.
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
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
                try
                {
                    await RunAsync();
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

    private static async Task RunAsync()
    {
        string gameDirectory = Path.Combine(AppContext.BaseDirectory, "Game");
        string gameExe = Path.Combine(gameDirectory, "Capshots.exe");
        if (!File.Exists(gameExe))
            throw new FileNotFoundException("The game files are missing. Reinstall Capshots.", gameExe);

        var manager = new UpdateManager(new GithubSource(Repository, null, false));
        string installed = manager.IsInstalled && manager.CurrentVersion != null
            ? "Version " + manager.CurrentVersion
            : "Development copy (not installed)";
        var window = new LauncherWindow(installed);
        bool requested = false;
        while (true)
        {
            if (!await PrepareAsync(manager, window, requested)) return;

            // Also guard against a game started directly, or an orphaned game after
            // a launcher crash. Be conservative about locked Unity files.
            if (GameRunning())
            {
                window.Ready("Capshots is already running", "Close the running game, then press Play.");
                if (await window.WaitForChoiceAsync() != LauncherChoice.Play) return;
                requested = false;
                continue;
            }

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
            // The home menu's UPDATE button: come back to check and update. Otherwise the session is over.
            requested = manager.IsInstalled && game.ExitCode == ManagedUpdateExitCode;
            if (!requested) return;
        }
    }

    private static bool GameRunning()
    {
        var running = Process.GetProcessesByName("Capshots");
        try { return running.Length != 0; }
        finally { foreach (var process in running) process.Dispose(); }
    }

    // Shows the window until the player picks: true to play, false to quit. An available update
    // is downloaded and applied at once (Velopack then restarts this launcher, already updated).
    private static async Task<bool> PrepareAsync(UpdateManager manager, LauncherWindow window, bool requested)
    {
        if (!manager.IsInstalled)
        {
            window.Ready("Ready to play", "This copy isn't installed, so it can't update itself.");
            return await window.WaitForChoiceAsync() == LauncherChoice.Play;
        }

        while (true)
        {
            window.Busy("Checking for updates…", "You can start playing now; the check stops if you do.", null, playable: true);
            var choice = window.WaitForChoiceAsync();
            // Do not make an unavailable GitHub service prevent offline practice.
            var check = manager.CheckForUpdatesAsync().WaitAsync(TimeSpan.FromSeconds(12));
            if (await Task.WhenAny(check, choice) == choice)
                return await choice == LauncherChoice.Play;

            UpdateInfo? update;
            try { update = await check; }
            catch (Exception ex)
            {
                window.Ready("Ready to play", "Couldn't reach the update server, so the installed version will start. " +
                    "Online matches need the same version as the other players.\n" + ex.Message, canRetry: true);
                var picked = await choice;
                if (picked == LauncherChoice.Retry) continue;
                return picked == LauncherChoice.Play;
            }
            if (update == null)
            {
                window.Ready("Ready to play", requested ? "No newer version is available yet." : "You have the latest version.");
                return await choice == LauncherChoice.Play;
            }

            string target = update.TargetFullRelease.Version.ToString();
            try
            {
                window.Busy("Updating to version " + target, "Preparing download…", 0, playable: false);
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
                await manager.DownloadUpdatesAsync(update, percent =>
                    window.Dispatcher.Invoke(() => window.Busy("Updating to version " + target,
                        $"Downloading and verifying · {percent}%", percent, playable: false)), timeout.Token);
                window.Busy("Installing version " + target, "Capshots will restart automatically.", null, playable: false);
                // Unity is not running. Velopack exits this process and starts the
                // updated launcher, which shows this window again for PLAY.
                manager.ApplyUpdatesAndRestart(update.TargetFullRelease);
                return false;
            }
            catch (Exception ex)
            {
                window.Ready("Update failed", "The installed version still works. Retry the update, or play now.\n" + ex.Message, canRetry: true);
                var picked = await window.WaitForChoiceAsync();
                if (picked == LauncherChoice.Retry) continue;
                return picked == LauncherChoice.Play;
            }
        }
    }
}
