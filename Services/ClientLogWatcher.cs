using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using PoE2CampaignOverlay.Models;

namespace PoE2CampaignOverlay.Services;

public class ClientLogWatcher : IDisposable
{
    private static readonly Regex GeneratingLevelRegex = new(
        @"Generating level (?<lvl>\d+) area ""(?<area>[^""]+)"" with seed (?<seed>\d+)",
        RegexOptions.Compiled);

    private static readonly Regex LevelUpRegex = new(
        @":\s*(?<name>[^\s(:]+)\s*\((?<cls>[^)]+)\)\s+is now level\s+(?<lvl>\d+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SystemMsgRegex = new(
        @"\[INFO Client \d+\]\s*:\s*(?<msg>.+)$",
        RegexOptions.Compiled);

    private static readonly Regex ActPrefixRegex = new(@"^g(?<act>\d+)_", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly System.Threading.Timer _pollTimer;
    private readonly object _lock = new();

    private string? _historyLogPath;
    private string? _tailLogPath;
    private long _tailOffset;
    private bool _disposed;

    public LogState State { get; } = new();
    public string PreviousAreaId { get; private set; } = string.Empty;
    public HashSet<string> VisitedAreas { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string? ActiveLogPath => _tailLogPath ?? _historyLogPath;

    public event Action<string, string, int, string>? AreaEntered; // (prevAreaId, newAreaId, areaLevel, seed)
    public event Action<string, string, int>? CharacterLeveledUp;
    public event Action<string>? SystemMessageReceived;
    public event Action<string>? StatusChanged;

    public ClientLogWatcher()
    {
        _pollTimer = new System.Threading.Timer(PollTick, null, Timeout.Infinite, Timeout.Infinite);
    }

    public bool Attach(string clientTxtPath, string? preferredCharacter = null)
    {
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(clientTxtPath) || !File.Exists(clientTxtPath))
            {
                StatusChanged?.Invoke("Client.txt nincs meg");
                return false;
            }

            _historyLogPath = clientTxtPath;
            string? dir = Path.GetDirectoryName(clientTxtPath);
            string latestPath = string.IsNullOrEmpty(dir) ? string.Empty : Path.Combine(dir, "LatestClient.txt");

            VisitedAreas.Clear();
            ReadInitialHistory(_historyLogPath, preferredCharacter);

            if (!string.IsNullOrEmpty(latestPath) && File.Exists(latestPath))
            {
                _tailLogPath = latestPath;
                ReadInitialHistory(_tailLogPath, preferredCharacter);
            }
            else
            {
                _tailLogPath = _historyLogPath;
            }

            try
            {
                using var fs = new FileStream(_tailLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                _tailOffset = fs.Length;
            }
            catch
            {
                _tailOffset = 0;
            }

            StatusChanged?.Invoke($"Aktív: {Path.GetFileName(_tailLogPath)}");
            _pollTimer.Change(250, 250);
            return true;
        }
    }

    public void Stop() => _pollTimer.Change(Timeout.Infinite, Timeout.Infinite);

    private void ReadInitialHistory(string path, string? preferredCharacter)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            const long maxBytes = 3 * 1024 * 1024;
            long start = Math.Max(0, fs.Length - maxBytes);
            fs.Seek(start, SeekOrigin.Begin);

            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 65536, leaveOpen: true);
            if (start > 0) reader.ReadLine();

            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                ParseLine(line, preferredCharacter);
            }
        }
        catch { }
    }

    private void PollTick(object? state)
    {
        if (_disposed) return;

        var areaEvents = new List<(string prevArea, string areaId, int areaLvl, string seed)>();
        var levelEvents = new List<(string name, string cls, int lvl)>();
        var sysEvents = new List<string>();

        lock (_lock)
        {
            if (string.IsNullOrEmpty(_tailLogPath) || !File.Exists(_tailLogPath))
                return;

            try
            {
                using var fs = new FileStream(_tailLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length < _tailOffset)
                    _tailOffset = 0;

                if (fs.Length == _tailOffset)
                    return;

                fs.Seek(_tailOffset, SeekOrigin.Begin);
                using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 16384, leaveOpen: true);
                string content = reader.ReadToEnd();
                _tailOffset = fs.Position;

                if (string.IsNullOrEmpty(content))
                    return;

                var lines = content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var line in lines)
                {
                    var res = ParseLine(line, preferredCharacter: null);
                    if (res.areaChanged)
                        areaEvents.Add((PreviousAreaId, State.AreaId, State.AreaLevel, State.AreaSeed));
                    if (res.levelChanged)
                        levelEvents.Add((State.CharacterName, State.CharacterClass, State.CharacterLevel));
                    if (!string.IsNullOrEmpty(res.sysMsg))
                        sysEvents.Add(res.sysMsg);
                }
            }
            catch { }
        }

        foreach (var e in areaEvents)
            AreaEntered?.Invoke(e.prevArea, e.areaId, e.areaLvl, e.seed);

        foreach (var e in levelEvents)
            CharacterLeveledUp?.Invoke(e.name, e.cls, e.lvl);

        foreach (var msg in sysEvents)
            SystemMessageReceived?.Invoke(msg);
    }

    private (bool areaChanged, bool levelChanged, string? sysMsg) ParseLine(string line, string? preferredCharacter)
    {
        bool areaChanged = false;
        bool levelChanged = false;
        string? sysMsg = null;

        if (line.Contains("Generating level ", StringComparison.Ordinal))
        {
            var m = GeneratingLevelRegex.Match(line);
            if (m.Success)
            {
                string areaId = m.Groups["area"].Value;
                if (areaId.Equals("c_g2_9_2_", StringComparison.OrdinalIgnoreCase) ||
                    areaId.Equals("c_g3_16_", StringComparison.OrdinalIgnoreCase))
                    areaId = areaId[..^1];

                int.TryParse(m.Groups["lvl"].Value, out int areaLvl);
                string seed = m.Groups["seed"].Value;

                if (!string.IsNullOrEmpty(State.AreaId) &&
                    !State.AreaId.Equals(areaId, StringComparison.OrdinalIgnoreCase))
                {
                    PreviousAreaId = State.AreaId;
                }

                State.AreaId = areaId;
                State.AreaLevel = areaLvl;
                State.AreaSeed = seed;
                VisitedAreas.Add(areaId);

                var actMatch = ActPrefixRegex.Match(areaId);
                if (actMatch.Success && int.TryParse(actMatch.Groups["act"].Value, out int act))
                    State.Act = act;

                areaChanged = true;
            }
        }
        else if (line.Contains("is now level ", StringComparison.OrdinalIgnoreCase))
        {
            var m = LevelUpRegex.Match(line);
            if (m.Success)
            {
                string charName = m.Groups["name"].Value.Trim();
                string charClass = m.Groups["cls"].Value.Trim();
                if (int.TryParse(m.Groups["lvl"].Value, out int lvl))
                {
                    if (string.IsNullOrEmpty(preferredCharacter) ||
                        charName.Equals(preferredCharacter, StringComparison.OrdinalIgnoreCase))
                    {
                        State.CharacterName = charName;
                        State.CharacterClass = charClass;
                        State.CharacterLevel = lvl;
                        levelChanged = true;
                    }
                }
            }
        }
        else if (line.Contains("] : ", StringComparison.Ordinal))
        {
            var sm = SystemMsgRegex.Match(line);
            if (sm.Success)
            {
                string msg = sm.Groups["msg"].Value.Trim();
                if (!msg.Contains("has joined the area", StringComparison.OrdinalIgnoreCase) &&
                    !msg.Contains("has left the area", StringComparison.OrdinalIgnoreCase) &&
                    !msg.Contains("Trade accepted", StringComparison.OrdinalIgnoreCase) &&
                    !msg.Contains("has been slain", StringComparison.OrdinalIgnoreCase))
                {
                    sysMsg = msg;
                }
            }
        }

        return (areaChanged, levelChanged, sysMsg);
    }

    public void Dispose()
    {
        _disposed = true;
        _pollTimer.Dispose();
    }
}
