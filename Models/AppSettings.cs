using System.IO;
using System.Text.Json;

namespace PoE2CampaignOverlay.Models;

public class AppSettings
{
    public int CurrentStepIndex { get; set; } = 0;
    public bool ShowOptionals { get; set; } = true;
    public bool ShowBossTips { get; set; } = true;
    public bool ShowZoneMap { get; set; } = false;
    public bool ShowLevelMilestones { get; set; } = true;
    public bool ShowOnlyWhenPoeActive { get; set; } = false;
    public bool ClickThrough { get; set; } = false;
    public bool ShowTimer { get; set; } = true;
    public double OverlayOpacity { get; set; } = 0.88;
    public double FontSize { get; set; } = 13.5;
    public double WindowLeft { get; set; } = -1;
    public double WindowTop { get; set; } = -1;
    public string CustomClientLogPath { get; set; } = string.Empty;
    public string CharacterName { get; set; } = string.Empty;
    public int ElapsedSeconds { get; set; } = 0;

    // Screen OCR Quest Tracker settings (normalized 0..1 relative to PoE2 window)
    public bool AutoOcrEnabled { get; set; } = false;
    public int OcrIntervalSeconds { get; set; } = 4;
    public double OcrLeft { get; set; } = 0.72;
    public double OcrTop { get; set; } = 0.20;
    public double OcrWidth { get; set; } = 0.28;
    public double OcrHeight { get; set; } = 0.55;

    public HashSet<string> CompletedStepIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<int> DismissedMilestoneLevels { get; set; } = new();

    private static string ConfigPath =>
        Path.Combine(AppContext.BaseDirectory, "config.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch
        {
            // Fall back to defaults if config is corrupted
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ConfigPath, json);
        }
        catch
        {
            // Ignore write errors if directory is read-only
        }
    }
}
