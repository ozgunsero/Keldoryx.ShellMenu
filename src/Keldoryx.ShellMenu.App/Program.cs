using Keldoryx.ShellMenu.App.Infrastructure;

namespace Keldoryx.ShellMenu.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Core.Localization.Loc.SetLanguage(AppHost.Settings.Language);

        // Güncelleme: hazırlık klasöründen başlatılan yeni sürüm dosyaları uygular ve çıkar (tek örnek kilidine girmez).
        if (Updater.IsApplyMode(args)) return Updater.RunApplyMode(args);

        // Kurulum paketi: menü kaydı / kaydı kaldırma (pencere açmaz, tek örnek kilidine girmez).
        if (RegistrationCommands.IsRequested(args)) return RegistrationCommands.Run(args);

        // Tek örnek: ikinci başlatma seçimini çalışan örneğe iletir ve hemen çıkar
        // (Explorer'da art arda sağ tık > Özel Özellikler aynı pencereyi günceller).
        using var instance = new SingleInstance("Keldoryx.ShellMenu.App");
        if (!instance.IsPrimary)
        {
            return instance.ForwardToPrimary(args) ? 0 : 1;
        }

        var app = new App();
        app.InitializeComponent();
        instance.ArgumentsReceived += forwarded => app.Dispatcher.BeginInvoke(() => app.OnForwardedArguments(forwarded));
        instance.StartListening();
        app.StartupArgs = args;
        return app.Run();
    }
}
