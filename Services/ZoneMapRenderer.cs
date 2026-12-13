using System.IO;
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
    private readonly Dictionary<string, BitmapImage> _bmpCache = new(StringComparer.OrdinalIgnoreCase);

    private string _mapsDir = string.Empty;
    private string _lastAreaId = string.Empty;
    private string? _selectedVariantPrefix;
    private readonly HashSet<string> _excludedVariants = new(StringComparer.OrdinalIgnoreCase);
    private bool _showLegend;
    private bool _showZoneClue;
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

    public UIElement RenderZoneMap(GuidePage page, string activeClientAreaId, double panelWidth, Action onRefreshRequested)
    {
        // Prefer the actual live Client.txt zone if it has real layout images (e.g. Mausoleum g1_8 / Tomb g1_9)
        string areaKey = (!string.IsNullOrEmpty(activeClientAreaId) && _zoneImages.ContainsKey(activeClientAreaId))
            ? activeClientAreaId
            : page.AreaId;

        if (!areaKey.Equals(_lastAreaId, StringComparison.OrdinalIgnoreCase))
        {
            _lastAreaId = areaKey;
            _selectedVariantPrefix = null;
            _excludedVariants.Clear();
            _showLegend = false;
            _showZoneClue = false;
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
            displayFiles = allFiles.Where(f =>
            {
                string variant = GetVariantPart(f);
                return !variant.Contains('_') &&
                       !variant.Equals("x", StringComparison.OrdinalIgnoreCase) &&
                       !_excludedVariants.Contains(variant);
            }).ToList();

            if (displayFiles.Count == 0)
            {
                _excludedVariants.Clear();
                displayFiles = allFiles.Where(f => !GetVariantPart(f).Contains('_') && !GetVariantPart(f).Equals("x", StringComparison.OrdinalIgnoreCase)).ToList();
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

            if (subVariants.Count > 0)
            {
                displayFiles = subVariants;
            }
            else
            {
                displayFiles = allFiles.Where(f =>
                    GetVariantPart(f).Equals(_selectedVariantPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
                if (displayFiles.Count == 0) displayFiles = allFiles.Take(3).ToList();
            }
        }

        // Top mini toolbar: Zoom + Legend + Zone Clue + Reset
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };

        var zoomBtn = MakeSmallBtn("🔍 Nagyítás", () =>
        {
            string hintText = _layouts.TryGetValue(areaKey, out var h) ? h.Hint : string.Empty;
            if (_zoomWindow != null)
            {
                try { _zoomWindow.Close(); } catch { }
            }
            _zoomWindow = new MapZoomWindow(zoneTitle, allFiles, _mapsDir, hintText, _selectedVariantPrefix);
            _zoomWindow.Closed += (_, _) => _zoomWindow = null;
            _zoomWindow.Show();
        });
        zoomBtn.Margin = new Thickness(4, 0, 0, 0);
        DockPanel.SetDock(zoomBtn, Dock.Right);
        header.Children.Add(zoomBtn);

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
            clueBtn.ToolTip = "Zóna-specifikus jelmagyarázat";
            clueBtn.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(clueBtn, Dock.Right);
            header.Children.Add(clueBtn);
        }

        if (!string.IsNullOrEmpty(_selectedVariantPrefix) || _excludedVariants.Count > 0)
        {
            var resetBtn = MakeSmallBtn("↺ Összes", () =>
            {
                _selectedVariantPrefix = null;
                _excludedVariants.Clear();
                onRefreshRequested();
            });
            resetBtn.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(resetBtn, Dock.Right);
            header.Children.Add(resetBtn);
        }

        header.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(_selectedVariantPrefix)
                ? $"🗺 Layoutok ({displayFiles.Count}) • Bal: nagyít • Jobb: kizár"
                : $"🗺 Layout #{_selectedVariantPrefix} (Jobb klikk = kizárás)",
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
            var specialBmp = LoadBitmap(imgPath);
            if (specialBmp != null)
            {
                outer.Children.Add(new Border
                {
                    BorderBrush = Freeze(Color.FromRgb(0x5E, 0x4B, 0x30)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(3),
                    Child = new Image
                    {
                        Source = specialBmp,
                        MaxHeight = 200,
                        Stretch = Stretch.Uniform
                    }
                });
            }
        }
        else
        {
            double availW = Math.Max(260, panelWidth - 52);
            int cols = displayFiles.Count == 1 ? 1 : (displayFiles.Count == 2 ? 2 : 3);
            double tileW = displayFiles.Count == 1 ? Math.Min(320, availW) : Math.Floor((availW - (cols - 1) * 6) / cols);
            double tileH = displayFiles.Count == 1 ? 265 : 150;

            var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var file in displayFiles.Take(6))
            {
                var bmp = LoadBitmap(file);
                if (bmp == null) continue;

                string variant = GetVariantPart(file);
                var img = new Image
                {
                    Source = bmp,
                    Width = tileW - 4,
                    Height = tileH - 4,
                    Stretch = Stretch.Uniform
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

                var tile = new Border
                {
                    Width = tileW,
                    Height = tileH,
                    Margin = new Thickness(3),
                    Background = Freeze(Color.FromRgb(0x09, 0x08, 0x0C)),
                    BorderBrush = Freeze(Color.FromRgb(0x6B, 0x56, 0x36)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(3),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = $"Layout #{variant} • Bal klikk: kiválasztás/nagyítás • Jobb klikk: kizárás",
                    Child = img
                };

                tile.MouseLeftButtonDown += (_, _) =>
                {
                    _selectedVariantPrefix = (_selectedVariantPrefix == variant) ? null : variant;
                    onRefreshRequested();
                };
                tile.MouseRightButtonDown += (_, _) =>
                {
                    _excludedVariants.Add(variant);
                    if (_selectedVariantPrefix == variant) _selectedVariantPrefix = null;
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
            Background = Freeze(Color.FromArgb(0x66, 0x15, 0x12, 0x1A)),
            BorderBrush = Freeze(Color.FromRgb(0x5E, 0x4B, 0x30)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6),
            Margin = new Thickness(0, 2, 0, 7),
            Child = outer
        };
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
            Width = canvasW,
            Height = canvasH,
            ClipToBounds = true,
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
            double px = node.X * canvasW;
            double py = node.Y * canvasH;
            var (fill, textBrush, symbol) = GetNodeVisual(node.Type);

            var dot = new Border
            {
                Width = 16, Height = 16,
                CornerRadius = new CornerRadius(8),
                Background = fill,
                BorderBrush = Freeze(Color.FromRgb(0xF5, 0xEE, 0xDC)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = symbol,
                    Foreground = Freeze(Color.FromRgb(0x0D, 0x0B, 0x10)),
                    FontSize = 9, FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            Canvas.SetLeft(dot, px - 8);
            Canvas.SetTop(dot, py - 8);
            canvas.Children.Add(dot);

            var lbl = new Border
            {
                Background = LabelBgBrush,
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(4, 1, 4, 1),
                Child = new TextBlock { Text = node.Label, Foreground = textBrush, FontSize = 10, FontWeight = FontWeights.SemiBold }
            };
            double lblX = node.X > 0.72 ? px - 92 : (node.X < 0.22 ? px + 10 : px - 34);
            double lblY = node.Y > 0.74 ? py - 24 : py + 10;
            Canvas.SetLeft(lbl, Math.Clamp(lblX, 4, canvasW - 108));
            Canvas.SetTop(lbl, Math.Clamp(lblY, 4, canvasH - 18));
            canvas.Children.Add(lbl);
        }

        outerStack.Children.Add(new Border
        {
            BorderBrush = Freeze(Color.FromRgb(0x5E, 0x4B, 0x30)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            ClipToBounds = true,
            Child = canvas
        });

        if (!string.IsNullOrWhiteSpace(layout.Hint))
        {
            outerStack.Children.Add(new TextBlock
            {
                Text = $"💡 {layout.Hint}",
                Foreground = HintBrush,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 4, 2, 0)
            });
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

    private BitmapImage? LoadBitmap(string filePath)
    {
        if (!File.Exists(filePath)) return null;
        if (_bmpCache.TryGetValue(filePath, out var cached)) return cached;

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(filePath, UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            _bmpCache[filePath] = bmp;
            return bmp;
        }
        catch
        {
            return null;
        }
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
