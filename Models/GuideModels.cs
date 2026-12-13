using System.Text.Json.Serialization;

namespace PoE2CampaignOverlay.Models;

public class AreaInfo
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("mapname")]
    public string? MapName { get; set; }

    [JsonPropertyName("lvl")]
    public int? Level { get; set; }

    [JsonPropertyName("recommendation")]
    public string? Recommendation { get; set; }

    [JsonIgnore]
    public int Act { get; set; }
}

public class GuideStepItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("badge")]
    public string Badge { get; set; } = "Quest";

    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("reward")]
    public string Reward { get; set; } = string.Empty;

    [JsonPropertyName("tip")]
    public string Tip { get; set; } = string.Empty;

    [JsonPropertyName("optional")]
    public bool Optional { get; set; }

    [JsonIgnore]
    public List<string> ReferencedAreaIds { get; set; } = new();
}

public class GuidePage
{
    [JsonIgnore]
    public int GlobalIndex { get; set; }

    [JsonPropertyName("act")]
    public int Act { get; set; }

    [JsonPropertyName("pageInAct")]
    public int PageInAct { get; set; }

    [JsonPropertyName("zoneName")]
    public string ZoneName { get; set; } = string.Empty;

    [JsonPropertyName("areaId")]
    public string AreaId { get; set; } = string.Empty;

    [JsonPropertyName("targetAreaId")]
    public string TargetAreaId { get; set; } = string.Empty;

    [JsonPropertyName("steps")]
    public List<GuideStepItem> Steps { get; set; } = new();
}

public class LogState
{
    public string AreaId { get; set; } = string.Empty;
    public int AreaLevel { get; set; }
    public string AreaSeed { get; set; } = string.Empty;
    public int Act { get; set; }
    public string CharacterName { get; set; } = string.Empty;
    public string CharacterClass { get; set; } = string.Empty;
    public int CharacterLevel { get; set; }
}
