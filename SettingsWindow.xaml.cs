using System.Windows;
using System.Windows.Controls;
using PoE2CampaignOverlay.Models;

namespace PoE2CampaignOverlay;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    public event Action<int?>? SettingsApplied;

    public SettingsWindow(AppSettings settings, string? activeLogPath)
    {
        InitializeComponent();
        _settings = settings;

        ClientLogBox.Text = _settings.CustomClientLogPath;
        DetectedPathHint.Text = string.IsNullOrEmpty(activeLogPath)
            ? "Aktív log: nem található (indítsd el a PoE2-t vagy tallózd be a Client.txt fájlt)"
            : $"Aktív log: {activeLogPath}";

        ShowOptionalsCheck.IsChecked = _settings.ShowOptionals;
        ShowBossTipsCheck.IsChecked = _settings.ShowBossTips;
        ShowZoneMapCheck.IsChecked = _settings.ShowZoneMap;
        ShowMilestonesCheck.IsChecked = _settings.ShowLevelMilestones;
        OnlyWhenPoeActiveCheck.IsChecked = _settings.ShowOnlyWhenPoeActive;
        ClickThroughCheck.IsChecked = _settings.ClickThrough;
        ShowTimerCheck.IsChecked = _settings.ShowTimer;

        OpacitySlider.Value = _settings.OverlayOpacity;
        FontSizeSlider.Value = _settings.FontSize;
        UpdateSliderLabels();
    }

    private void Slider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateSliderLabels();

    private void UpdateSliderLabels()
    {
        if (OpacityValText != null)
            OpacityValText.Text = $"{(int)Math.Round(OpacitySlider.Value * 100)}%";
        if (FontSizeValText != null)
            FontSizeValText.Text = $"{(int)FontSizeSlider.Value}px";
    }

    private void BrowseLog_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Válaszd ki a Path of Exile 2 Client.txt fájlját",
            Filter = "Client log (*.txt)|*.txt|Minden fájl (*.*)|*.*",
            FileName = "Client.txt"
        };

        if (dlg.ShowDialog(this) == true)
            ClientLogBox.Text = dlg.FileName;
    }

    private void ResetCompleted_Click(object sender, RoutedEventArgs e)
    {
        _settings.CompletedStepIds.Clear();
        _settings.DismissedMilestoneLevels.Clear();
        _settings.Save();
        ResetCompletedBtn.Content = "✓ Visszaállítva";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _settings.CustomClientLogPath = ClientLogBox.Text.Trim();
        _settings.ShowOptionals = ShowOptionalsCheck.IsChecked == true;
        _settings.ShowBossTips = ShowBossTipsCheck.IsChecked == true;
        _settings.ShowZoneMap = ShowZoneMapCheck.IsChecked == true;
        _settings.ShowLevelMilestones = ShowMilestonesCheck.IsChecked == true;
        _settings.ShowOnlyWhenPoeActive = OnlyWhenPoeActiveCheck.IsChecked == true;
        _settings.ClickThrough = ClickThroughCheck.IsChecked == true;
        _settings.ShowTimer = ShowTimerCheck.IsChecked == true;
        _settings.OverlayOpacity = OpacitySlider.Value;
        _settings.FontSize = FontSizeSlider.Value;

        int? jumpAct = null;
        if (JumpActCombo.SelectedItem is ComboBoxItem item &&
            int.TryParse(item.Tag?.ToString(), out int act) && act > 0)
        {
            jumpAct = act;
        }

        SettingsApplied?.Invoke(jumpAct);
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
