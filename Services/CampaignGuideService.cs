using System.IO;
using System.Text.Json;
using PoE2CampaignOverlay.Models;

namespace PoE2CampaignOverlay.Services;

public class CampaignGuideService
{
    public List<GuidePage> Pages { get; } = new();
    public Dictionary<string, AreaInfo> AreasById { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<int, int> ActPageCounts { get; } = new();
    public Dictionary<int, int> ActFirstGlobalIndex { get; } = new();

    public void Load(string dataDir)
    {
        Pages.Clear();
        AreasById.Clear();
        ActPageCounts.Clear();
        ActFirstGlobalIndex.Clear();

        LoadAreas(Path.Combine(dataDir, "areas_poe2.json"));
        LoadGuide(Path.Combine(dataDir, "guide_poe2source.json"));
        IndexSubZoneReferences();
    }

    private void LoadAreas(string path)
    {
        if (!File.Exists(path)) return;
        var json = File.ReadAllText(path);
        var acts = JsonSerializer.Deserialize<List<List<AreaInfo>>>(json);
        if (acts == null) return;

        for (int actIdx = 0; actIdx < acts.Count; actIdx++)
        {
            int actNum = actIdx + 1;
            foreach (var area in acts[actIdx])
            {
                if (string.IsNullOrWhiteSpace(area.Id)) continue;
                area.Act = actNum;
                AreasById[area.Id] = area;
            }
        }
    }

    private void LoadGuide(string path)
    {
        if (!File.Exists(path)) return;
        var json = File.ReadAllText(path);
        var loaded = JsonSerializer.Deserialize<List<GuidePage>>(json);
        if (loaded == null) return;

        for (int i = 0; i < loaded.Count; i++)
        {
            var page = loaded[i];
            page.GlobalIndex = i;
            Pages.Add(page);

            if (!ActFirstGlobalIndex.ContainsKey(page.Act))
                ActFirstGlobalIndex[page.Act] = i;

            ActPageCounts[page.Act] = Math.Max(
                ActPageCounts.TryGetValue(page.Act, out int cur) ? cur : 0,
                page.PageInAct);
        }
    }

    /// <summary>
    /// Automatically links sub-zones mentioned inside step text (e.g. Mausoleum of the Praetor -> g1_8,
    /// Tomb of the Consort -> g1_9, Mud Burrow -> g1_3) so entering & leaving them auto-completes those steps!
    /// </summary>
    private void IndexSubZoneReferences()
    {
        var areasList = AreasById.Values
            .Where(a => !a.Id.Contains("_town", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(a.Name))
            .ToList();

        foreach (var page in Pages)
        {
            foreach (var step in page.Steps)
            {
                step.ReferencedAreaIds.Clear();
                string textLower = step.Text.ToLowerInvariant();

                foreach (var area in areasList)
                {
                    if (area.Act != page.Act) continue;
                    if (area.Id.Equals(page.AreaId, StringComparison.OrdinalIgnoreCase)) continue;

                    string cleanName = area.Name.ToLowerInvariant();
                    int paren = cleanName.IndexOf(" (", StringComparison.Ordinal);
                    if (paren > 0) cleanName = cleanName[..paren].Trim();
                    if (cleanName.Length < 5) continue;

                    // Handle "tomb of consort" matching "Tomb of the Consort", etc.
                    string shortCore = cleanName.Replace("the ", "").Replace(" of ", " ");
                    string textCore = textLower.Replace("the ", "").Replace(" of ", " ");

                    if (textLower.Contains(cleanName, StringComparison.Ordinal) ||
                        (shortCore.Length >= 7 && textCore.Contains(shortCore, StringComparison.Ordinal)))
                    {
                        if (!step.ReferencedAreaIds.Contains(area.Id, StringComparer.OrdinalIgnoreCase))
                            step.ReferencedAreaIds.Add(area.Id);
                    }
                }
            }
        }
    }

    public int ClampIndex(int index) =>
        Pages.Count == 0 ? 0 : Math.Clamp(index, 0, Pages.Count - 1);

    public int GetNextStepIndex(int currentIndex) =>
        Pages.Count == 0 ? 0 : Math.Min(currentIndex + 1, Pages.Count - 1);

    public int GetPrevStepIndex(int currentIndex) =>
        Pages.Count == 0 ? 0 : Math.Max(currentIndex - 1, 0);

    public List<GuideStepItem> GetVisibleSteps(GuidePage page, bool showOptionals)
    {
        if (showOptionals)
            return page.Steps;

        var filtered = page.Steps.Where(s => !s.Optional).ToList();
        return filtered.Count > 0 ? filtered : page.Steps;
    }

    /// <summary>
    /// Handles a live zone transition from `prevAreaId` -> `enteredAreaId`:
    /// 1. If leaving a sub-zone referenced by any step on the current page, returns those step IDs to auto-complete.
    /// 2. If entering a sub-zone referenced on the current page, stays on the current page.
    /// 3. If entering the next page's AreaId, advances by 1.
    /// 4. If skipping ahead (e.g. skipped a town visit) to a non-town zone up to 5 pages ahead, jumps directly there!
    /// </summary>
    public (int? newPageIndex, List<string> completedStepIds) EvaluateZoneTransition(
        int currentIndex, string prevAreaId, string enteredAreaId, HashSet<string> alreadyCompleted)
    {
        var completed = new List<string>();
        if (string.IsNullOrWhiteSpace(enteredAreaId) || Pages.Count == 0)
            return (null, completed);

        currentIndex = ClampIndex(currentIndex);
        var current = Pages[currentIndex];

        // 1. Exiting a referenced sub-zone -> auto-complete steps belonging to that sub-zone
        if (!string.IsNullOrEmpty(prevAreaId) &&
            !prevAreaId.Equals(enteredAreaId, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var step in current.Steps)
            {
                if (!alreadyCompleted.Contains(step.Id) &&
                    step.ReferencedAreaIds.Contains(prevAreaId, StringComparer.OrdinalIgnoreCase))
                {
                    completed.Add(step.Id);
                }
            }
        }

        // 2. Entering a referenced sub-zone of the current page -> stay on this page so the user sees its instructions
        bool enteringSubZoneOfCurrent = current.Steps.Any(s =>
            !alreadyCompleted.Contains(s.Id) &&
            s.ReferencedAreaIds.Contains(enteredAreaId, StringComparer.OrdinalIgnoreCase));
        if (enteringSubZoneOfCurrent)
            return (null, completed);

        // 3. Direct next page match (never skips any quest/zone!)
        if (!string.IsNullOrEmpty(current.TargetAreaId) &&
            enteredAreaId.Equals(current.TargetAreaId, StringComparison.OrdinalIgnoreCase))
        {
            return (GetNextStepIndex(currentIndex), completed);
        }

        // 4. Only allow skipping 1 intermediate TOWN page (e.g. player skipped an optional town return
        //    and went straight to the next combat zone). NEVER skip over a combat/quest zone!
        if (currentIndex + 2 < Pages.Count)
        {
            var immediateNext = Pages[currentIndex + 1];
            var afterTown = Pages[currentIndex + 2];
            bool nextIsTown = immediateNext.AreaId.Contains("_town", StringComparison.OrdinalIgnoreCase);
            bool targetIsNonTown = !afterTown.AreaId.Contains("_town", StringComparison.OrdinalIgnoreCase);

            if (nextIsTown && targetIsNonTown &&
                afterTown.AreaId.Equals(enteredAreaId, StringComparison.OrdinalIgnoreCase))
            {
                return (currentIndex + 2, completed);
            }
        }

        return (null, completed);
    }

    /// <summary>
    /// Matches PoE2 Client.txt system messages (e.g. "The Eternal Blood Basin has been revealed.")
    /// against steps on the current page to auto-complete them.
    /// </summary>
    public List<string> FindStepsCompletedBySystemMessage(GuidePage page, string systemMessage, HashSet<string> alreadyCompleted)
    {
        var completed = new List<string>();
        if (string.IsNullOrWhiteSpace(systemMessage)) return completed;

        string msgLower = systemMessage.ToLowerInvariant();
        if (msgLower.Contains("requires ", StringComparison.Ordinal))
            return completed; // e.g. "Opening this gate requires two Memorial Key Pieces" -> not done yet!

        foreach (var step in page.Steps)
        {
            if (alreadyCompleted.Contains(step.Id)) continue;

            // Match key landmark phrases from the step text that appear in a "revealed / unlocked / completed / defeated" system message
            if (msgLower.Contains("blood basin", StringComparison.Ordinal) &&
                step.Text.Contains("Blood Basin", StringComparison.OrdinalIgnoreCase))
            {
                completed.Add(step.Id);
            }
        }

        return completed;
    }

    /// <summary>
    /// Smart Sync using current AreaId + VisitedAreas history from Client.txt, so recurring towns
    /// (like Clearfell Encampment visited 5 times in Act 1) land on the right visit!
    /// </summary>
    public int? FindBestSyncIndex(string currentAreaId, HashSet<string> visitedAreas, int currentIndex)
    {
        if (string.IsNullOrWhiteSpace(currentAreaId) || Pages.Count == 0) return null;

        // First find the furthest non-town page the player has already visited in the same act
        int areaAct = GetAreaAct(currentAreaId);
        int furthestVisitedIdx = -1;
        for (int i = 0; i < Pages.Count; i++)
        {
            var p = Pages[i];
            if (areaAct > 0 && p.Act != areaAct) continue;
            if (!p.AreaId.Contains("_town", StringComparison.OrdinalIgnoreCase) &&
                visitedAreas.Contains(p.AreaId))
            {
                furthestVisitedIdx = i;
            }
        }

        // Look for currentAreaId at or right after furthestVisitedIdx
        int searchStart = furthestVisitedIdx >= 0 ? furthestVisitedIdx : ClampIndex(currentIndex);
        for (int i = searchStart; i < Pages.Count; i++)
        {
            if (Pages[i].AreaId.Equals(currentAreaId, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        // Check if currentAreaId is a sub-zone referenced on a page near searchStart
        for (int i = Math.Max(0, searchStart - 2); i < Pages.Count; i++)
        {
            if (Pages[i].Steps.Any(s => s.ReferencedAreaIds.Contains(currentAreaId, StringComparer.OrdinalIgnoreCase)))
                return i;
        }

        // Fallback: scan whole guide for currentAreaId
        for (int i = 0; i < Pages.Count; i++)
        {
            if (Pages[i].AreaId.Equals(currentAreaId, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return null;
    }

    public int GetAreaAct(string areaId)
    {
        if (AreasById.TryGetValue(areaId, out var info))
            return info.Act;
        if (areaId.Length >= 3 && (areaId[0] == 'g' || areaId[0] == 'G') && char.IsDigit(areaId[1]) && areaId[2] == '_')
            return areaId[1] - '0';
        return 0;
    }

    public string GetAreaDisplayName(string areaId)
    {
        if (AreasById.TryGetValue(areaId, out var info))
        {
            string name = info.Name;
            int paren = name.IndexOf(" (", StringComparison.Ordinal);
            if (paren > 0) name = name[..paren];
            return TitleCase(name);
        }
        return areaId;
    }

    public (int percent, int safeDiff, bool isPenalty) CalculateXpEfficiency(int charLevel, int areaLevel, string areaId)
    {
        if (charLevel <= 0 || areaLevel <= 0)
            return (100, 0, false);

        if (areaId.Contains("_town", StringComparison.OrdinalIgnoreCase) ||
            areaId.StartsWith("hideout", StringComparison.OrdinalIgnoreCase))
            return (100, 0, false);

        bool overleveled = charLevel > areaLevel;
        int safezone = (int)Math.Floor(3.0 + charLevel / 16.0);
        int safeMin = charLevel;
        int safeMax = charLevel + safezone;

        int safeDiff = 0;
        if (areaLevel < safeMin)
            safeDiff = areaLevel - safeMin;
        else if (areaLevel > safeMax)
            safeDiff = areaLevel - safeMax;

        double effDiff = Math.Max(Math.Abs(charLevel - areaLevel) - (overleveled ? 0 : safezone), 0);
        double penaltyTerm = Math.Pow(effDiff, 2.5);
        double expMulti = Math.Pow((charLevel + 5.0) / (charLevel + 5.0 + penaltyTerm), 1.3);
        expMulti = Math.Max(expMulti, 0.01);

        int pct = (int)Math.Round(expMulti * 100.0);
        return (pct, safeDiff, pct < 100);
    }

    private static string TitleCase(string input)
    {
        if (string.IsNullOrEmpty(input)) return input;
        var words = input.Split(' ');
        for (int i = 0; i < words.Length; i++)
        {
            if (words[i].Length > 0)
                words[i] = char.ToUpper(words[i][0]) + words[i][1..];
        }
        return string.Join(" ", words);
    }
}
