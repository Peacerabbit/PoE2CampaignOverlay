using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PoE2CampaignOverlay.Services;

public class LevelMilestone
{
    [JsonPropertyName("level")]
    public int Level { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("weapon")]
    public string Weapon { get; set; } = string.Empty;

    [JsonPropertyName("gems")]
    public string Gems { get; set; } = string.Empty;

    [JsonPropertyName("gear")]
    public string Gear { get; set; } = string.Empty;
}

public class MilestoneService
{
    private readonly List<LevelMilestone> _milestones = new();

    public void Load(string dataDir)
    {
        _milestones.Clear();
        string path = Path.Combine(dataDir, "level_milestones_poe2.json");
        if (!File.Exists(path)) return;

        try
        {
            var json = File.ReadAllText(path);
            var list = JsonSerializer.Deserialize<List<LevelMilestone>>(json);
            if (list != null)
                _milestones.AddRange(list.OrderBy(m => m.Level));
        }
        catch { }
    }

    /// <summary>
    /// Returns the most relevant un-dismissed milestone for `effectiveLevel` (highest milestone <= effectiveLevel
    /// that hasn't been dismissed yet).
    /// </summary>
    public LevelMilestone? GetActiveMilestone(int effectiveLevel, HashSet<int> dismissedLevels)
    {
        if (effectiveLevel <= 0 || _milestones.Count == 0) return null;

        LevelMilestone? latest = null;
        foreach (var m in _milestones)
        {
            if (m.Level <= effectiveLevel)
                latest = m;
            else
                break;
        }

        if (latest != null && !dismissedLevels.Contains(latest.Level))
            return latest;

        return null;
    }
}
