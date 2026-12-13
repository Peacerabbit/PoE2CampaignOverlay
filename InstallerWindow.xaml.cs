using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using PoE2CampaignOverlay.Services;

namespace PoE2CampaignOverlay;

public partial class InstallerWindow : Window
{
    public InstallerWindow()
    {
        InitializeComponent();
        InstallDirBox.Text = InstallerService.DefaultInstallDir;
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        string targetDir = InstallDirBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            StatusText.Text = "Adj meg egy érvényes telepítési mappát!";
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x59));
            return;
        }

        InstallBtn.IsEnabled = false;
        StatusText.Text = "Telepítés folyamatban...";
        StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xE6, 0xC8, 0x8B));

        bool desktop = DesktopShortcutCheck.IsChecked == true;
        bool startMenu = StartMenuShortcutCheck.IsChecked == true;
        bool launchAfter = LaunchAfterCheck.IsChecked == true;

        try
        {
            string installedExe = await Task.Run(() => InstallerService.Install(targetDir, desktop, startMenu));

            StatusText.Text = "Telepítés sikeres!";
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x76, 0xE8, 0x9C));

            if (launchAfter)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = installedExe,
                    WorkingDirectory = targetDir,
                    UseShellExecute = true
                });
            }
            else
            {
                System.Windows.MessageBox.Show(
                    $"A PoE2 Campaign Overlay sikeresen települt ide:\n{targetDir}",
                    "Telepítés kész",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            Close();
        }
        catch (Exception ex)
        {
            InstallBtn.IsEnabled = true;
            StatusText.Text = $"Telepítési hiba: {ex.Message}";
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x59));
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
