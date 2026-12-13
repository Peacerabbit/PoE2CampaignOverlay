using System.IO;
using System.Windows;
using PoE2CampaignOverlay.Services;

namespace PoE2CampaignOverlay;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args ?? Array.Empty<string>();
        bool isUninstall = args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase));
        bool forceInstall = args.Any(a => a.Equals("--install", StringComparison.OrdinalIgnoreCase));

        if (isUninstall)
        {
            var res = System.Windows.MessageBox.Show(
                "Biztosan eltávolítod a PoE2 Campaign Overlay alkalmazást?",
                "Eltávolítás",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (res == MessageBoxResult.Yes)
            {
                InstallerService.Uninstall();
                System.Windows.MessageBox.Show(
                    "A PoE2 Campaign Overlay sikeresen eltávolítva.",
                    "Eltávolítás kész",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            Shutdown();
            return;
        }

        string exeFileName = Path.GetFileName(Environment.ProcessPath ?? string.Empty);
        bool isSetupExe = forceInstall || exeFileName.Contains("Setup", StringComparison.OrdinalIgnoreCase);

        if (isSetupExe)
        {
            var installer = new InstallerWindow();
            MainWindow = installer;
            installer.Show();
            return;
        }

        // Ensure embedded guide JSONs and icon are available next to the exe
        InstallerService.EnsureAssetsExtracted(AppContext.BaseDirectory);

        var main = new MainWindow();
        MainWindow = main;
        main.Show();
    }
}
