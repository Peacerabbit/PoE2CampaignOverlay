using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using PoE2CampaignOverlay.Models;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using Path = System.IO.Path;

namespace PoE2CampaignOverlay.Services;

public class ZoneMapNode
{
    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = "quest";

    [JsonPropertyName("x")]
    public double X { get; set; }

    [JsonPropertyName("y")]
    public double Y { get; set; }
}

public class ZoneLayoutData
{
    [JsonPropertyName("areaId")]
    public string AreaId { get; set; } = string.Empty;

    [JsonPropertyName("hint")]
    public string Hint { get; set; } = string.Empty;

    [JsonPropertyName("nodes")]
    public List<ZoneMapNode> Nodes { get; set; } = new();

    [JsonPropertyName("links")]
    public List<List<int>> Links { get; set; } = new();
}

public class ZoneMapRenderer
{
    private readonly Dictionary<string, ZoneLayoutData> _layouts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _zoneImages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BitmapImage> _styledBmpCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly MapLayoutMatcherService _matcher = new();

    private string _mapsDir = string.Empty;
    private string _lastAreaId = string.Empty;
    private string? _selectedVariantPrefix;
    private bool _manualSelection;
    private LayoutAutoMatchResult? _lastAutoMatch;
    private readonly HashSet<string> _excludedVariants = new(StringComparer.OrdinalIgnoreCase);
    private bool _showLegend;
    private bool _showZoneClue;
    private int _rotationAngle;
    private bool _flipH;
    private bool _flipV;
    private MapZoomWindow? _zoomWindow;

    private static readonly Brush GridLineBrush = Freeze(Color.FromArgb(0x28, 0x8F, 0x73, 0x47));
    private static readonly Brush RouteLineBrush = Freeze(Color.FromArgb(0xAA, 0xC8, 0xA2, 0x5A));
    private static readonly Brush LabelBgBrush = Freeze(Color.FromArgb(0xCC, 0x10, 0x0E, 0x14));
    private static readonly Brush HintBrush = Freeze(Color.FromRgb(0xC9, 0xBE, 0xA8));

    public void Load(string dataDir, string mapsDir)
    {
        _layouts.Clear();
        _zoneImages.Clear();
        _mapsDir = mapsDir;

        string path = Path.Combine(dataDir, "zone_layouts_poe2.json");
        if (File.Exists(path))
        {
            try
            {
                var json = File.ReadAllText(path);
                var list = JsonSerializer.Deserialize<List<ZoneLayoutData>>(json);
                if (list != null)
                {
                    foreach (var item in list)
                    {
                        if (!string.IsNullOrWhiteSpace(item.AreaId))
                            _layouts[item.AreaId] = item;
                    }
                }
            }
            catch { }
        }

        if (Directory.Exists(_mapsDir))
        {
            foreach (var file in Directory.EnumerateFiles(_mapsDir, "*.jpg"))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                int space = name.IndexOf(' ');
                if (space <= 0) continue;

                string areaId = name[..space];
                if (!_zoneImages.TryGetValue(areaId, out var list))
                {
                    list = new List<string>();
                    _zoneImages[areaId] = list;
                }
                list.Add(file);
            }

            foreach (var list in _zoneImages.Values)
                list.Sort(StringComparer.OrdinalIgnoreCase);
        }
    }

    public bool HasMultipleLayoutsForArea(string areaKey)
    {
        if (string.IsNullOrEmpty(areaKey) || !_zoneImages.TryGetValue(areaKey, out var files))
            return false;
        return GetTopLevelVariants(files).Count >= 2;
    }

    /// <summary>
    /// Runs live corner-minimap wall-edge matching against the current zone's layouts.
    /// Returns true if the UI should refresh (new best match or lock-in achieved).
    /// </summary>
    public bool TryRunAutoLayoutMatch(string areaKey, bool forceRescan = false)
    {
        if (string.IsNullOrEmpty(areaKey) || !_zoneImages.TryGetValue(areaKey, out var allFiles))
            return false;

        if (_manualSelection && !forceRescan)
            return false;

        if (forceRescan)
        {
            _manualSelection = false;
            _selectedVariantPrefix = null;
            _matcher.ForceResetVotes();
        }

        var candidates = GetTopLevelVariants(allFiles)
            .Where(f => !_excludedVariants.Contains(GetVariantPart(f)))
            .ToList();

        if (candidates.Count < 2)
            return false;

        var res = _matcher.MatchLiveMinimap(areaKey, candidates);
        if (res == null)
            return false;

        bool changed = _lastAutoMatch?.BestVariant != res.BestVariant ||
                       _lastAutoMatch?.IsLocked != res.IsLocked ||
                       Math.Abs((_lastAutoMatch?.ConfidencePercent ?? 0) - res.ConfidencePercent) >= 5;

        _lastAutoMatch = res;
        if (res.IsLocked && string.IsNullOrEmpty(_selectedVariantPrefix))
        {
            _selectedVariantPrefix = res.BestVariant;
            changed = true;
        }

        return changed;
    }

    public UIElement RenderZoneMap(GuidePage page, string activeClientAreaId, double panelWidth, Action onRefreshRequested)
    {
        string areaKey = (!string.IsNullOrEmpty(activeClientAreaId) && _zoneImages.ContainsKey(activeClientAreaId))
            ? activeClientAreaId
            : page.AreaId;

        if (!areaKey.Equals(_lastAreaId, StringComparison.OrdinalIgnoreCase))
        {
            _lastAreaId = areaKey;
            _selectedVariantPrefix = null;
            _manualSelection = false;
            _lastAutoMatch = null;
            _excludedVariants.Clear();
            _showLegend = false;
            _showZoneClue = false;
            _rotationAngle = 0;
            _flipH = false;
            _flipV = false;
            _matcher.ResetZoneVotes(areaKey);
        }

        if (_zoneImages.TryGetValue(areaKey, out var allFiles) && allFiles.Count > 0)
        {
            return RenderRealMinimapLayouts(page.ZoneName, areaKey, allFiles, panelWidth, onRefreshRequested);
        }

        return RenderSchematicFallback(page, areaKey, panelWidth);
    }

    private UIElement RenderRealMinimapLayouts(string zoneTitle, string areaKey, List<string> allFiles, double panelWidth, Action onRefreshRequested)
    {
        var outer = new StackPanel();
        string? zoneClueFile = allFiles.FirstOrDefault(f => GetVariantPart(f).StartsWith("x", StringComparison.OrdinalIgnoreCase));

        List<string> displayFiles;
        if (string.IsNullOrEmpty(_selectedVariantPrefix))
        {
            displayFiles = GetTopLevelVariants(allFiles)
                .Where(f => !_excludedVariants.Contains(GetVariantPart(f)))
                .ToList();

            if (displayFiles.Count == 0)
            {
                _excludedVariants.Clear();
                displayFiles = GetTopLevelVariants(allFiles);
                if (displayFiles.Count == 0) displayFiles = allFiles.Take(4).ToList();
            }
        }
        else
        {
            var subVariants = allFiles.Where(f =>
            {
                string v = GetVariantPart(f);
                return v.StartsWith(_selectedVariantPrefix + "_", StringComparison.OrdinalIgnoreCase) &&
                       !v[(_selectedVariantPrefix.Length + 1)..].Contains('_') &&
                       !_excludedVariants.Contains(v);
            }).ToList();

            displayFiles = subVariants.Count > 0
                ? subVariants
                : allFiles.Where(f => GetVariantPart(f).Equals(_selectedVariantPrefix, StringComparison.OrdinalIgnoreCase)).ToList();

            if (displayFiles.Count == 0) displayFiles = allFiles.Take(3).ToList();
        }

        // Compass Direction Banner when a single layout is locked/selected OR auto-match has a leading candidate
        LayoutTemplateInfo? activeTpl = null;
        if (displayFiles.Count == 1)
            activeTpl = _matcher.GetOrAnalyzeTemplate(displayFiles[0]);
        else if (_lastAutoMatch?.BestTemplate != null)
            activeTpl = _lastAutoMatch.BestTemplate;

        if (activeTpl != null && (activeTpl.HasEntrance || activeTpl.HasExit))
        {
            string autoTag = _lastAutoMatch != null && _lastAutoMatch.BestVariant == activeTpl.Variant
                ? (_lastAutoMatch.IsLocked ? $"Auto {_lastAutoMatch.ConfidencePercent}% ✓" : $"Tipp {_lastAutoMatch.ConfidencePercent}%")
                : $"Layout #{activeTpl.Variant}";

            string entStr = activeTpl.HasEntrance ? $"Bejárat: {activeTpl.EntranceCorner}" : "";
            string dirStr = activeTpl.HasExit ? $"Irány: {activeTpl.ExitDirectionArrow} {activeTpl.ExitDirectionName}" : "";
            string summary = string.Join("  •  ", new[] { autoTag, entStr, dirStr }.Where(s => !string.IsNullOrEmpty(s)));

            outer.Children.Add(new Border
            {
                Background = Freeze(Color.FromArgb(0xCC, 0x16, 0x26, 0x2E)),
                BorderBrush = Freeze(Color.FromRgb(0x4A, 0xA8, 0xC8)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 0, 5),
                Child = new TextBlock
                {
                    Text = $"🧭 {summary}",
                    Foreground = Freeze(Color.FromRgb(0xB8, 0xF0, 0xFF)),
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold,
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            });
        }

        // Top mini toolbar: Auto Scan + Zoom + Legend + Zone Clue + Reset
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };

        var zoomBtn = MakeSmallBtn("🔍 Nagyítás", () =>
        {
            string hintText = _layouts.TryGetValue(areaKey, out var h) ? h.Hint : string.Empty;
            if (_zoomWindow != null) { try { _zoomWindow.Close(); } catch { } }
            _zoomWindow = new MapZoomWindow(
                zoneTitle,
                allFiles,
                _mapsDir,
                hintText,
                _selectedVariantPrefix,
                LoadStyledTacticalBitmap,
                _excludedVariants,
                _rotationAngle,
                _flipH,
                _flipV,
                (sel, excl, rot, fh, fv) =>
                {
                    _selectedVariantPrefix = sel;
                    _manualSelection = !string.IsNullOrEmpty(sel) || excl.Count > 0;
                    _excludedVariants.Clear();
                    foreach (var ex in excl) _excludedVariants.Add(ex);
                    _rotationAngle = rot;
                    _flipH = fh;
                    _flipV = fv;
                    onRefreshRequested();
                });
            _zoomWindow.Closed += (_, _) => _zoomWindow = null;
            _zoomWindow.Show();
        });
        zoomBtn.Margin = new Thickness(4, 0, 0, 0);
        DockPanel.SetDock(zoomBtn, Dock.Right);
        header.Children.Add(zoomBtn);

        if (GetTopLevelVariants(allFiles).Count >= 2)
        {
            var autoBtn = MakeSmallBtn("⚡ Auto", () =>
            {
                TryRunAutoLayoutMatch(areaKey, forceRescan: true);
                onRefreshRequested();
            });
            autoBtn.ToolTip = "Automatikus layout felismerés a PoE2 minimap alapján";
            autoBtn.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(autoBtn, Dock.Right);
            header.Children.Add(autoBtn);
        }

        var legendBtn = MakeSmallBtn(_showLegend ? "Térkép" : "?", () =>
        {
            _showLegend = !_showLegend;
            _showZoneClue = false;
            onRefreshRequested();
        });
        legendBtn.ToolTip = "Jelmagyarázat";
        legendBtn.Margin = new Thickness(4, 0, 0, 0);
        DockPanel.SetDock(legendBtn, Dock.Right);
        header.Children.Add(legendBtn);

        if (zoneClueFile != null)
        {
            var clueBtn = MakeSmallBtn(_showZoneClue ? "Térkép" : "★ Jelek", () =>
            {
                _showZoneClue = !_showZoneClue;
                _showLegend = false;
                onRefreshRequested();
            });
            clueBtn.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(clueBtn, Dock.Right);
            header.Children.Add(clueBtn);
        }

        if (!string.IsNullOrEmpty(_selectedVariantPrefix) || _excludedVariants.Count > 0 || _rotationAngle != 0 || _flipH || _flipV)
        {
            var resetBtn = MakeSmallBtn("↺", () =>
            {
                _selectedVariantPrefix = null;
                _manualSelection = false;
                _excludedVariants.Clear();
                _rotationAngle = 0;
                _flipH = false;
                _flipV = false;
                _matcher.ForceResetVotes();
                onRefreshRequested();
            });
            resetBtn.ToolTip = "Összes layout visszaállítása";
            resetBtn.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(resetBtn, Dock.Right);
            header.Children.Add(resetBtn);
        }

        header.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(_selectedVariantPrefix)
                ? $"🗺 Layoutok ({displayFiles.Count}) • Bal: nagyít • Jobb: kizár"
                : $"🗺 Layout #{_selectedVariantPrefix}",
            Foreground = Freeze(Color.FromRgb(0xE6, 0xC8, 0x8B)),
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        outer.Children.Add(header);

        if (_showLegend || (_showZoneClue && zoneClueFile != null))
        {
            string imgPath = _showZoneClue && zoneClueFile != null
                ? zoneClueFile
                : Path.Combine(_mapsDir, "explanation.jpg");
            var specialBmp = LoadRawBitmap(imgPath);
            if (specialBmp != null)
            {
                outer.Children.Add(new Border
                {
                    BorderBrush = Freeze(Color.FromRgb(0x5E, 0x4B, 0x30)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(3),
                    Child = new Image { Source = specialBmp, MaxHeight = 200, Stretch = Stretch.Uniform }
                });
            }
        }
        else
        {
            double availW = Math.Max(260, panelWidth - 52);
            int cols = displayFiles.Count == 1 ? 1 : (displayFiles.Count == 2 ? 2 : 3);
            double tileW = displayFiles.Count == 1 ? Math.Min(330, availW) : Math.Floor((availW - (cols - 1) * 6) / cols);
            double tileH = displayFiles.Count == 1 ? 265 : 162;

            var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var file in displayFiles.Take(6))
            {
                var bmp = LoadStyledTacticalBitmap(file);
                if (bmp == null) continue;

                string variant = GetVariantPart(file);
                var tpl = _matcher.GetOrAnalyzeTemplate(file);
                bool isBestAuto = _lastAutoMatch != null && _lastAutoMatch.BestVariant.Equals(variant, StringComparison.OrdinalIgnoreCase);

                var tileGrid = new Grid();
                tileGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                tileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var img = new Image
                {
                    Source = bmp,
                    Stretch = Stretch.Uniform,
                    Margin = new Thickness(3),
                    RenderTransformOrigin = new System.Windows.Point(0.5, 0.5)
                };
                if (_rotationAngle != 0 || _flipH || _flipV)
                {
                    var tg = new TransformGroup();
                    tg.Children.Add(new ScaleTransform(_flipH ? -1 : 1, _flipV ? -1 : 1));
                    tg.Children.Add(new RotateTransform(_rotationAngle));
                    img.RenderTransform = tg;
                }
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                Grid.SetRow(img, 0);
                tileGrid.Children.Add(img);

                // Clean tactical caption bar at bottom of each map card
                string cap = $"#{variant}";
                if (tpl.HasEntrance) cap += $" • {tpl.EntranceCorner.Split(' ')[0]}";
                if (tpl.HasExit) cap += $" → {tpl.ExitDirectionArrow}";
                if (isBestAuto && displayFiles.Count > 1) cap += $" ({_lastAutoMatch!.ConfidencePercent}%)";

                var captionBar = new Border
                {
                    Background = Freeze(isBestAuto ? Color.FromRgb(0x1B, 0x35, 0x40) : Color.FromRgb(0x18, 0x15, 0x1E)),
                    Padding = new Thickness(4, 2, 4, 2),
                    Child = new TextBlock
                    {
                        Text = cap,
                        Foreground = Freeze(isBestAuto ? Color.FromRgb(0x9E, 0xF0, 0xFF) : Color.FromRgb(0xD8, 0xC8, 0xA8)),
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                };
                Grid.SetRow(captionBar, 1);
                tileGrid.Children.Add(captionBar);

                var tile = new Border
                {
                    Width = tileW,
                    Height = tileH,
                    Margin = new Thickness(3),
                    Background = Freeze(Color.FromRgb(0x11, 0x0F, 0x17)),
                    BorderBrush = Freeze(isBestAuto ? Color.FromRgb(0x4A, 0xC8, 0xE8) : Color.FromRgb(0x6B, 0x56, 0x36)),
                    BorderThickness = new Thickness(isBestAuto ? 1.5 : 1),
                    CornerRadius = new CornerRadius(4),
                    ClipToBounds = true,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = $"Layout #{variant} • Bal klikk: kiválasztás • Jobb klikk: kizárás",
                    Child = tileGrid
                };

                tile.MouseLeftButtonDown += (_, _) =>
                {
                    _manualSelection = true;
                    _selectedVariantPrefix = (_selectedVariantPrefix == variant) ? null : variant;
                    if (_selectedVariantPrefix == null) _manualSelection = false;
                    onRefreshRequested();
                };
                tile.MouseRightButtonDown += (_, _) =>
                {
                    _excludedVariants.Add(variant);
                    if (_selectedVariantPrefix == variant) { _selectedVariantPrefix = null; _manualSelection = false; }
                    onRefreshRequested();
                };

                wrap.Children.Add(tile);
            }
            outer.Children.Add(wrap);
        }

        if (_layouts.TryGetValue(areaKey, out var info) && !string.IsNullOrWhiteSpace(info.Hint))
        {
            outer.Children.Add(new TextBlock
            {
                Text = $"💡 {info.Hint}",
                Foreground = HintBrush,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 5, 2, 0)
            });
        }

        return new Border
        {
            Background = Freeze(Color.FromArgb(0x70, 0x14, 0x11, 0x19)),
            BorderBrush = Freeze(Color.FromRgb(0x6B, 0x56, 0x36)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6),
            Margin = new Thickness(0, 2, 0, 7),
            Child = outer
        };
    }

    /// <summary>
    /// Crops off the harsh orange outer border and restyles the raw black/white JPG into a sleek
    /// dark-obsidian tactical map with glowing cyan-ivory walls while keeping POI icons vivid.
    /// </summary>
    public BitmapImage? LoadStyledTacticalBitmap(string filePath)
    {
        if (!File.Exists(filePath)) return null;
        if (_styledBmpCache.TryGetValue(filePath, out var cached)) return cached;

        try
        {
            using var orig = new Bitmap(filePath);
            int crop = Math.Max(5, Math.Min(orig.Width, orig.Height) / 55);
            int cw = Math.Max(16, orig.Width - crop * 2);
            int ch = Math.Max(16, orig.Height - crop * 2);

            using var styled = new Bitmap(cw, ch, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(styled))
            {
                g.DrawImage(orig, new System.Drawing.Rectangle(0, 0, cw, ch), new System.Drawing.Rectangle(crop, crop, cw, ch), GraphicsUnit.Pixel);
            }

            var rect = new System.Drawing.Rectangle(0, 0, cw, ch);
            var data = styled.LockBits(rect, ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                int bytes = Math.Abs(data.Stride) * ch;
                byte[] buf = new byte[bytes];
                Marshal.Copy(data.Scan0, buf, 0, bytes);

                for (int i = 0; i < bytes; i += 4)
                {
                    byte b = buf[i];
                    byte gVal = buf[i + 1];
                    byte r = buf[i + 2];

                    // Deep obsidian background instead of flat pitch black
                    if (r < 14 && gVal < 14 && b < 14)
                    {
                        buf[i] = 0x19;     // B
                        buf[i + 1] = 0x11; // G
                        buf[i + 2] = 0x14; // R
                    }
                    // Tactical cyan-ivory glow on pure white minimap wall outlines
                    else if (r > 205 && gVal > 205 && b > 205)
                    {
                        buf[i] = 0xFF;     // B
                        buf[i + 1] = 0xEC; // G
                        buf[i + 2] = 0xBD; // R
                    }
                }

                Marshal.Copy(buf, 0, data.Scan0, bytes);
            }
            finally
            {
                styled.UnlockBits(data);
            }

            using var ms = new MemoryStream();
            styled.Save(ms, ImageFormat.Png);
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = ms;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();

            _styledBmpCache[filePath] = bmp;
            return bmp;
        }
        catch
        {
            return LoadRawBitmap(filePath);
        }
    }

    private static BitmapImage? LoadRawBitmap(string filePath)
    {
        if (!File.Exists(filePath)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(filePath, UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private static List<string> GetTopLevelVariants(List<string> allFiles)
    {
        var list = allFiles.Where(f =>
        {
            string v = GetVariantPart(f);
            return !v.Contains('_') && !v.Equals("x", StringComparison.OrdinalIgnoreCase);
        }).ToList();
        return list.Count > 0 ? list : allFiles.Take(4).ToList();
    }

    private UIElement RenderSchematicFallback(GuidePage page, string areaKey, double panelWidth)
    {
        double canvasW = Math.Max(260, panelWidth - 54);
        const double canvasH = 122;

        ZoneLayoutData layout = _layouts.TryGetValue(areaKey, out var found)
            ? found
            : BuildDynamicFallbackLayout(page);

        var outerStack = new StackPanel();
        var canvas = new Canvas
        {
            Width = canvasW, Height = canvasH, ClipToBounds = true,
            Background = Freeze(Color.FromRgb(0x11, 0x0F, 0x16))
        };

        for (int i = 1; i < 6; i++)
            canvas.Children.Add(new Line { X1 = canvasW * i / 6.0, Y1 = 0, X2 = canvasW * i / 6.0, Y2 = canvasH, Stroke = GridLineBrush, StrokeThickness = 1 });
        for (int i = 1; i < 4; i++)
            canvas.Children.Add(new Line { X1 = 0, Y1 = canvasH * i / 4.0, X2 = canvasW, Y2 = canvasH * i / 4.0, Stroke = GridLineBrush, StrokeThickness = 1 });

        foreach (var link in layout.Links)
        {
            if (link.Count < 2) continue;
            int a = link[0], b = link[1];
            if (a < 0 || b < 0 || a >= layout.Nodes.Count || b >= layout.Nodes.Count) continue;
            var na = layout.Nodes[a];
            var nb = layout.Nodes[b];
            canvas.Children.Add(new Line
            {
                X1 = na.X * canvasW, Y1 = na.Y * canvasH,
                X2 = nb.X * canvasW, Y2 = nb.Y * canvasH,
                Stroke = RouteLineBrush, StrokeThickness = 1.6,
                StrokeDashArray = new DoubleCollection { 4, 3 }
            });
        }

        foreach (var node in layout.Nodes)
        {
            double px = node.X * canvasW, py = node.Y * canvasH;
            var (fill, textBrush, symbol) = GetNodeVisual(node.Type);

            var dot = new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(8),
                Background = fill, BorderBrush = Freeze(Color.FromRgb(0xF5, 0xEE, 0xDC)), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = symbol, Foreground = Freeze(Color.FromRgb(0x0D, 0x0B, 0x10)), FontSize = 9, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            Canvas.SetLeft(dot, px - 8); Canvas.SetTop(dot, py - 8);
            canvas.Children.Add(dot);

            var lbl = new Border
            {
                Background = LabelBgBrush, CornerRadius = new CornerRadius(2), Padding = new Thickness(4, 1, 4, 1),
                Child = new TextBlock { Text = node.Label, Foreground = textBrush, FontSize = 10, FontWeight = FontWeights.SemiBold }
            };
            Canvas.SetLeft(lbl, Math.Clamp(node.X > 0.72 ? px - 92 : (node.X < 0.22 ? px + 10 : px - 34), 4, canvasW - 108));
            Canvas.SetTop(lbl, Math.Clamp(node.Y > 0.74 ? py - 24 : py + 10, 4, canvasH - 18));
            canvas.Children.Add(lbl);
        }

        outerStack.Children.Add(new Border { BorderBrush = Freeze(Color.FromRgb(0x5E, 0x4B, 0x30)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), ClipToBounds = true, Child = canvas });

        if (!string.IsNullOrWhiteSpace(layout.Hint))
        {
            outerStack.Children.Add(new TextBlock { Text = $"💡 {layout.Hint}", Foreground = HintBrush, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 2, 0) });
        }

        return new Border
        {
            Background = Freeze(Color.FromArgb(0x55, 0x18, 0x15, 0x1E)),
            BorderBrush = Freeze(Color.FromRgb(0x4A, 0x3B, 0x26)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6),
            Margin = new Thickness(0, 2, 0, 7),
            Child = outerStack
        };
    }

    private static string GetVariantPart(string filePath)
    {
        string name = Path.GetFileNameWithoutExtension(filePath);
        int sp = name.IndexOf(' ');
        return sp >= 0 ? name[(sp + 1)..].Trim() : name;
    }

    private static Button MakeSmallBtn(string text, Action onClick)
    {
        var btn = new Button
        {
            Content = text,
            Padding = new Thickness(6, 1, 6, 1),
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Freeze(Color.FromRgb(0xE6, 0xC8, 0x8B)),
            Background = Freeze(Color.FromRgb(0x1E, 0x1A, 0x16)),
            BorderBrush = Freeze(Color.FromRgb(0x6B, 0x56, 0x36)),
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static ZoneLayoutData BuildDynamicFallbackLayout(GuidePage page)
    {
        bool isTown = page.AreaId.Contains("_town", StringComparison.OrdinalIgnoreCase);
        if (isTown)
        {
            return new ZoneLayoutData
            {
                AreaId = page.AreaId,
                Hint = $"{page.ZoneName} (Város): add le a küldetéseket, ellenőrizd a vendorokat, majd irány tovább!",
                Nodes = new List<ZoneMapNode>
                {
                    new() { Label = "Waypoint", Type = "wp", X = 0.20, Y = 0.55 },
                    new() { Label = "NPC / Vendor", Type = "quest", X = 0.52, Y = 0.42 },
                    new() { Label = "Következő zóna", Type = "exit", X = 0.84, Y = 0.50 }
                },
                Links = new List<List<int>> { new() { 0, 1 }, new() { 1, 2 } }
            };
        }

        return new ZoneLayoutData
        {
            AreaId = page.AreaId,
            Hint = $"{page.ZoneName}: haladj a főútvonalon / pálya szélén a célpontok felé.",
            Nodes = new List<ZoneMapNode>
            {
                new() { Label = "Bejárat / WP", Type = "wp", X = 0.14, Y = 0.72 },
                new() { Label = "Célpont", Type = "quest", X = 0.50, Y = 0.46 },
                new() { Label = "Kijárat →", Type = "exit", X = 0.86, Y = 0.26 }
            },
            Links = new List<List<int>> { new() { 0, 1 }, new() { 1, 2 } }
        };
    }

    private static (Brush fill, Brush textBrush, string symbol) GetNodeVisual(string type) => type.ToLowerInvariant() switch
    {
        "wp" => (Freeze(Color.FromRgb(0x38, 0xBD, 0xF8)), Freeze(Color.FromRgb(0x7D, 0xD3, 0xFC)), "W"),
        "boss" => (Freeze(Color.FromRgb(0xF9, 0x73, 0x16)), Freeze(Color.FromRgb(0xFF, 0xA8, 0x57)), "!"),
        "quest" => (Freeze(Color.FromRgb(0x4A, 0xDE, 0x80)), Freeze(Color.FromRgb(0x86, 0xEF, 0xAC)), "★"),
        "exit" => (Freeze(Color.FromRgb(0xE6, 0xC8, 0x8B)), Freeze(Color.FromRgb(0xFE, 0xDC, 0x97)), "→"),
        "opt" => (Freeze(Color.FromRgb(0xC0, 0x84, 0xFC)), Freeze(Color.FromRgb(0xD8, 0xB4, 0xFE)), "+"),
        _ => (Freeze(Color.FromRgb(0xD6, 0xD3, 0xD1)), Freeze(Color.FromRgb(0xE7, 0xE5, 0xE4)), "E")
    };

    private static Brush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
