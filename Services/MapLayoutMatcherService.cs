using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace PoE2CampaignOverlay.Services;

public class LayoutTemplateInfo
{
    public string FilePath { get; set; } = string.Empty;
    public string Variant { get; set; } = string.Empty;
    public double EntranceX { get; set; } = 0.5;
    public double EntranceY { get; set; } = 0.5;
    public bool HasEntrance { get; set; }
    public double ExitX { get; set; } = 0.5;
    public double ExitY { get; set; } = 0.5;
    public bool HasExit { get; set; }
    public string EntranceCorner { get; set; } = "";
    public string ExitDirectionArrow { get; set; } = "";
    public string ExitDirectionName { get; set; } = "";
    public float[] BlurredWallGrid { get; set; } = Array.Empty<float>(); // 64x64
    public float WallEnergy { get; set; }
}

public class LayoutAutoMatchResult
{
    public string BestVariant { get; set; } = string.Empty;
    public int ConfidencePercent { get; set; }
    public bool IsLocked { get; set; }
    public LayoutTemplateInfo? BestTemplate { get; set; }
}

public class MapLayoutMatcherService
{
    private const int GridSize = 64;
    private const int PatchSize = 24;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    private readonly Dictionary<string, LayoutTemplateInfo> _templateCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _cumulativeVotes = new(StringComparer.OrdinalIgnoreCase);
    private string _activeAreaKey = string.Empty;
    private int _scanCount;

    public void ResetZoneVotes(string areaKey)
    {
        if (!areaKey.Equals(_activeAreaKey, StringComparison.OrdinalIgnoreCase))
        {
            _activeAreaKey = areaKey;
            _cumulativeVotes.Clear();
            _scanCount = 0;
        }
    }

    public void ForceResetVotes()
    {
        _cumulativeVotes.Clear();
        _scanCount = 0;
    }

    public LayoutTemplateInfo GetOrAnalyzeTemplate(string filePath)
    {
        if (_templateCache.TryGetValue(filePath, out var cached))
            return cached;

        var info = AnalyzeTemplate(filePath);
        _templateCache[filePath] = info;
        return info;
    }

    /// <summary>
    /// Captures PoE2's top-right corner minimap, extracts the pale-blue/white wall outline mask,
    /// and matches it against the current zone's layout templates using blurred wall-edge correlation.
    /// </summary>
    public LayoutAutoMatchResult? MatchLiveMinimap(string areaKey, List<string> candidateFiles)
    {
        if (candidateFiles.Count < 2)
            return null;

        ResetZoneVotes(areaKey);

        float[]? livePatch = CaptureCornerMinimapWallPatch();
        if (livePatch == null)
            return null;

        // Check if minimap has enough wall pixels to be meaningful (skip loading screens / blank frames)
        float liveSum = 0;
        for (int i = 0; i < livePatch.Length; i++) liveSum += livePatch[i];
        if (liveSum < 12f)
            return null;

        var templates = candidateFiles.Select(GetOrAnalyzeTemplate).ToList();
        var frameScores = new List<(LayoutTemplateInfo tpl, double score)>();

        foreach (var tpl in templates)
        {
            if (tpl.BlurredWallGrid.Length != GridSize * GridSize || tpl.WallEnergy < 1f)
            {
                frameScores.Add((tpl, 0));
                continue;
            }

            double score = ComputeBestPatchCorrelation(tpl, livePatch);
            frameScores.Add((tpl, score));
        }

        frameScores.Sort((a, b) => b.score.CompareTo(a.score));
        if (frameScores.Count == 0 || frameScores[0].score <= 0.05)
            return null;

        _scanCount++;

        // Accumulate normalized votes across scans so transient combat/effects never cause jitter
        double maxFrameScore = frameScores[0].score;
        foreach (var (tpl, sc) in frameScores)
        {
            double norm = maxFrameScore > 0 ? sc / maxFrameScore : 0;
            _cumulativeVotes[tpl.Variant] = (_cumulativeVotes.TryGetValue(tpl.Variant, out double cur) ? cur : 0) + norm;
        }

        var orderedVotes = templates
            .Select(t => (tpl: t, votes: _cumulativeVotes.TryGetValue(t.Variant, out double v) ? v : 0))
            .OrderByDescending(x => x.votes)
            .ToList();

        double topVotes = orderedVotes[0].votes;
        double secondVotes = orderedVotes.Count > 1 ? orderedVotes[1].votes : 0;
        double margin = topVotes > 0 ? (topVotes - secondVotes) / topVotes : 0;

        int confidence = (int)Math.Clamp(Math.Round(55 + margin * 180 + Math.Min(_scanCount, 4) * 5), 40, 98);
        bool locked = (_scanCount >= 2 && margin >= 0.07) || (_scanCount >= 4 && margin >= 0.04);

        return new LayoutAutoMatchResult
        {
            BestVariant = orderedVotes[0].tpl.Variant,
            BestTemplate = orderedVotes[0].tpl,
            ConfidencePercent = confidence,
            IsLocked = locked
        };
    }

    private static double ComputeBestPatchCorrelation(LayoutTemplateInfo tpl, float[] livePatch)
    {
        float[] grid = tpl.BlurredWallGrid;

        // Search primarily around the entrance region (where player spawns & explores first),
        // with a wider stride over the full map in case they walked deeper into the zone.
        int centerX = tpl.HasEntrance ? (int)Math.Round(tpl.EntranceX * GridSize) : GridSize / 2;
        int centerY = tpl.HasEntrance ? (int)Math.Round(tpl.EntranceY * GridSize) : GridSize / 2;

        int minOx = Math.Clamp(centerX - PatchSize / 2 - 14, 0, GridSize - PatchSize);
        int maxOx = Math.Clamp(centerX - PatchSize / 2 + 14, 0, GridSize - PatchSize);
        int minOy = Math.Clamp(centerY - PatchSize / 2 - 14, 0, GridSize - PatchSize);
        int maxOy = Math.Clamp(centerY - PatchSize / 2 + 14, 0, GridSize - PatchSize);

        double bestScore = 0;
        for (int oy = minOy; oy <= maxOy; oy += 2)
        {
            for (int ox = minOx; ox <= maxOx; ox += 2)
            {
                double dot = 0;
                double patchEnergy = 0;
                double gridEnergy = 0;

                for (int py = 0; py < PatchSize; py++)
                {
                    int gRow = (oy + py) * GridSize + ox;
                    int pRow = py * PatchSize;
                    for (int px = 0; px < PatchSize; px++)
                    {
                        float pv = livePatch[pRow + px];
                        float gv = grid[gRow + px];
                        dot += pv * gv;
                        patchEnergy += pv * pv;
                        gridEnergy += gv * gv;
                    }
                }

                if (patchEnergy > 1e-3 && gridEnergy > 1e-3)
                {
                    double ncc = dot / Math.Sqrt(patchEnergy * gridEnergy);
                    if (ncc > bestScore) bestScore = ncc;
                }
            }
        }

        return bestScore;
    }

    private static float[]? CaptureCornerMinimapWallPatch()
    {
        IntPtr poeHwnd = FindWindow("POEWindowClass", null);
        if (poeHwnd == IntPtr.Zero || !GetWindowRect(poeHwnd, out RECT r))
            return null;

        int winW = r.Right - r.Left;
        int winH = r.Bottom - r.Top;
        if (winW < 800 || winH < 600) return null;

        // PoE2 top-right corner minimap bounding box
        int capX = r.Left + (int)(winW * 0.80);
        int capY = r.Top + (int)(winH * 0.03);
        int capW = (int)(winW * 0.18);
        int capH = (int)(winH * 0.24);
        if (capW < 40 || capH < 40) return null;

        using var raw = new Bitmap(capW, capH, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(raw))
        {
            g.CopyFromScreen(capX, capY, 0, 0, raw.Size, CopyPixelOperation.SourceCopy);
        }

        // Downsample & isolate bright pale-blue / white PoE2 minimap wall outlines
        var patch = new float[PatchSize * PatchSize];
        var rect = new Rectangle(0, 0, capW, capH);
        var data = raw.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int bytes = Math.Abs(data.Stride) * capH;
            byte[] buf = new byte[bytes];
            Marshal.Copy(data.Scan0, buf, 0, bytes);

            for (int y = 2; y < capH - 2; y++)
            {
                int rowOff = y * data.Stride;
                int py = y * PatchSize / capH;
                for (int x = 2; x < capW - 2; x++)
                {
                    int off = rowOff + x * 4;
                    byte b = buf[off];
                    byte gVal = buf[off + 1];
                    byte rVal = buf[off + 2];

                    // PoE2 minimap wall lines are bright cool-blue/cyan-white strokes
                    bool isMinimapWall = b >= 145 && gVal >= 120 && rVal >= 95 &&
                                         (b >= rVal - 10) &&
                                         (b + gVal + rVal) >= 380;

                    if (isMinimapWall)
                    {
                        int px = x * PatchSize / capW;
                        patch[py * PatchSize + px] += 1f;
                    }
                }
            }
        }
        finally
        {
            raw.UnlockBits(data);
        }

        // Normalize patch values to 0..1
        float maxVal = 0;
        for (int i = 0; i < patch.Length; i++)
            if (patch[i] > maxVal) maxVal = patch[i];

        if (maxVal > 0)
        {
            for (int i = 0; i < patch.Length; i++)
                patch[i] = Math.Min(1f, patch[i] / (maxVal * 0.55f));
        }

        return patch;
    }

    private static LayoutTemplateInfo AnalyzeTemplate(string filePath)
    {
        var info = new LayoutTemplateInfo
        {
            FilePath = filePath,
            Variant = GetVariantName(filePath)
        };

        if (!File.Exists(filePath)) return info;

        try
        {
            using var src = new Bitmap(filePath);
            int w = src.Width;
            int h = src.Height;
            int border = Math.Max(4, Math.Min(w, h) / 60);

            var rawGrid = new float[GridSize * GridSize];
            double entSumX = 0, entSumY = 0;
            int entCount = 0;
            double exitSumX = 0, exitSumY = 0;
            int exitCount = 0;

            var rect = new Rectangle(0, 0, w, h);
            var data = src.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int bytes = Math.Abs(data.Stride) * h;
                byte[] buf = new byte[bytes];
                Marshal.Copy(data.Scan0, buf, 0, bytes);

                for (int y = border; y < h - border; y++)
                {
                    int row = y * data.Stride;
                    int gy = (y - border) * GridSize / Math.Max(1, h - 2 * border);
                    gy = Math.Clamp(gy, 0, GridSize - 1);

                    for (int x = border; x < w - border; x++)
                    {
                        int off = row + x * 4;
                        byte b = buf[off];
                        byte g = buf[off + 1];
                        byte r = buf[off + 2];

                        // 1. Detect purple entrance square (Exile-UI dark violet fill ~ RGB(60, 12, 65))
                        if (r >= 40 && r <= 95 && g <= 32 && b >= 45 && b <= 105 && (r + b) > g * 4 + 60)
                        {
                            entSumX += (double)(x - border) / Math.Max(1, w - 2 * border);
                            entSumY += (double)(y - border) / Math.Max(1, h - 2 * border);
                            entCount++;
                        }
                        // 2. Detect green exit arrow (bright green arrow on exit doorway icon)
                        else if (g >= 180 && r <= 95 && b <= 80)
                        {
                            exitSumX += (double)(x - border) / Math.Max(1, w - 2 * border);
                            exitSumY += (double)(y - border) / Math.Max(1, h - 2 * border);
                            exitCount++;
                        }
                        // 3. Detect pure white minimap wall outline pixels
                        else if (r >= 200 && g >= 200 && b >= 200)
                        {
                            int gx = (x - border) * GridSize / Math.Max(1, w - 2 * border);
                            gx = Math.Clamp(gx, 0, GridSize - 1);
                            rawGrid[gy * GridSize + gx] = 1f;
                        }
                    }
                }
            }
            finally
            {
                src.UnlockBits(data);
            }

            if (entCount >= 25)
            {
                info.HasEntrance = true;
                info.EntranceX = entSumX / entCount;
                info.EntranceY = entSumY / entCount;
                info.EntranceCorner = ToCornerArrow(info.EntranceX, info.EntranceY);
            }

            if (exitCount >= 10)
            {
                info.HasExit = true;
                info.ExitX = exitSumX / exitCount;
                info.ExitY = exitSumY / exitCount;
                double fromX = info.HasEntrance ? info.EntranceX : 0.5;
                double fromY = info.HasEntrance ? info.EntranceY : 0.5;
                var (arrow, name) = ToDirection(info.ExitX - fromX, info.ExitY - fromY);
                info.ExitDirectionArrow = arrow;
                info.ExitDirectionName = name;
            }

            // Apply 3x3 box blur twice to create a smooth Chamfer-like wall correlation field
            var blurred = BlurGrid(BlurGrid(rawGrid, GridSize), GridSize);
            float energy = 0;
            for (int i = 0; i < blurred.Length; i++) energy += blurred[i] * blurred[i];
            info.BlurredWallGrid = blurred;
            info.WallEnergy = energy;
        }
        catch { }

        return info;
    }

    private static float[] BlurGrid(float[] src, int size)
    {
        var dst = new float[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float sum = 0;
                int cnt = 0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int ny = y + dy;
                    if (ny < 0 || ny >= size) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx;
                        if (nx < 0 || nx >= size) continue;
                        sum += src[ny * size + nx];
                        cnt++;
                    }
                }
                dst[y * size + x] = sum / cnt;
            }
        }
        return dst;
    }

    private static string GetVariantName(string filePath)
    {
        string name = Path.GetFileNameWithoutExtension(filePath);
        int sp = name.IndexOf(' ');
        return sp >= 0 ? name[(sp + 1)..].Trim() : name;
    }

    private static string ToCornerArrow(double x, double y)
    {
        if (x < 0.40 && y < 0.40) return "↖ Bal-fent";
        if (x > 0.60 && y < 0.40) return "↗ Jobb-fent";
        if (x < 0.40 && y > 0.60) return "↙ Bal-lent";
        if (x > 0.60 && y > 0.60) return "↘ Jobb-lent";
        if (y < 0.35) return "↑ Fent";
        if (y > 0.65) return "↓ Lent";
        if (x < 0.35) return "← Bal";
        if (x > 0.65) return "→ Jobb";
        return "● Közép";
    }

    private static (string arrow, string name) ToDirection(double dx, double dy)
    {
        double angle = Math.Atan2(dy, dx) * 180.0 / Math.PI; // -180..180, 0 = right, -90 = up
        if (angle >= -22.5 && angle < 22.5) return ("→", "Kelet");
        if (angle >= 22.5 && angle < 67.5) return ("↘", "Délkelet");
        if (angle >= 67.5 && angle < 112.5) return ("↓", "Dél");
        if (angle >= 112.5 && angle < 157.5) return ("↙", "Délnyugat");
        if (angle >= -67.5 && angle < -22.5) return ("↗", "Északkelet");
        if (angle >= -112.5 && angle < -67.5) return ("↑", "Észak");
        if (angle >= -157.5 && angle < -112.5) return ("↖", "Északnyugat");
        return ("←", "Nyugat");
    }
}
