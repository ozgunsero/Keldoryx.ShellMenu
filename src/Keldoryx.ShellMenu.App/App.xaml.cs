using System.Windows;
using System.Windows.Threading;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core;

namespace Keldoryx.ShellMenu.App;

public partial class App : Application
{
    public string[] StartupArgs { get; set; } = [];

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        ThemeManager.Apply(AppHost.Settings);

        var window = new MainWindow();
        MainWindow = window;
        window.LoadSelection(SelectionPayload.FromArgs(StartupArgs));
        if (PageArg(StartupArgs) is { } page) window.Navigate(page);
        window.Show();

        Updater.AvailableChanged += () => Dispatcher.BeginInvoke(() => window.ShowUpdateBadge(Updater.Available));
        if (Updater.PostUpdateMessage(StartupArgs) is { } updated)
            window.SetStatus(updated, StatusKind.Success);
        else
            _ = Updater.CheckOnStartupAsync();
        Updater.CleanupInBackground();
    }

    public void OnForwardedArguments(string[] args)
    {
        if (MainWindow is not MainWindow w) return;
        w.LoadSelection(SelectionPayload.FromArgs(args));
        if (PageArg(args) is { } page) w.Navigate(page);
        w.BringToFront();
    }

    /// <summary>--page &lt;delete|icon|acl|path|hash|links|attrs|tools|log|settings&gt;</summary>
    private static string? PageArg(string[] args)
    {
        int i = Array.FindIndex(args, a => a.Equals("--page", StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "Keldoryx — beklenmeyen hata", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
