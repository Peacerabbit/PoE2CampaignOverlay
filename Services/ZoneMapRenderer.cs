using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PoE2CampaignOverlay.Models;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Path = System.IO.Path;

namespace PoE2CampaignOverlay.Services;

public class ZoneMapNode
{
    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = "quest"; // entry, wp, boss, quest, exit, opt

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

    private static readonly Brush GridLineBrush = Freeze(Color.FromArgb(0x28, 0x8F, 0x73, 0x47));
    private static readonly Brush RouteLineBrush = Freeze(Color.FromArgb(0xAA, 0xC8, 0xA2, 0x5A));
    private static readonly Brush LabelBgBrush = Freeze(Color.FromArgb(0xCC, 0x10, 0x0E, 0x14));
    private static readonly Brush HintBrush = Freeze(Color.FromRgb(0xC9, 0xBE, 0xA8));

    public void Load(string dataDir)
    {
        _layouts.Clear();
        string path = Path.Combine(dataDir, "zone_layouts_poe2.json");
        if (!File.Exists(path)) return;

        try
        {
            var json = File.ReadAllText(path);
            var list = JsonSerializer.Deserialize<List<ZoneLayoutData>>(json);
            if (list == null) return;
            foreach (var item in list)
            {
                if (!string.IsNullOrWhiteSpace(item.AreaId))
                    _layouts[item.AreaId] = item;
            }
        }
        catch { }
    }

    public UIElement RenderZoneMap(GuidePage page, double panelWidth)
    {
        double canvasW = Math.Max(260, panelWidth - 54);
        const double canvasH = 128;

        ZoneLayoutData layout = _layouts.TryGetValue(page.AreaId, out var found)
            ? found
            : BuildDynamicFallbackLayout(page);

        var outerStack = new StackPanel();

        // Schematic Radar Canvas
        var canvas = new Canvas
        {
            Width = canvasW,
            Height = canvasH,
            ClipToBounds = true,
            Background = Freeze(Color.FromRgb(0x11, 0x0F, 0x16))
        };

        // Subtle tactical grid
        for (int i = 1; i < 6; i++)
        {
            double x = canvasW * i / 6.0;
            canvas.Children.Add(new Line { X1 = x, Y1 = 0, X2 = x, Y2 = canvasH, Stroke = GridLineBrush, StrokeThickness = 1 });
        }
        for (int i = 1; i < 4; i++)
        {
            double y = canvasH * i / 4.0;
            canvas.Children.Add(new Line { X1 = 0, Y1 = y, X2 = canvasW, Y2 = y, Stroke = GridLineBrush, StrokeThickness = 1 });
        }

        // Compass N badge (top-right)
        var compass = new TextBlock
        {
            Text = "N ▲",
            Foreground = Freeze(Color.FromArgb(0xAA, 0xB8, 0x95, 0x5B)),
            FontSize = 9.5,
            FontWeight = FontWeights.Bold
        };
        Canvas.SetRight(compass, 6);
        Canvas.SetTop(compass, 4);
        canvas.Children.Add(compass);

        // Draw dashed route links
        foreach (var link in layout.Links)
        {
            if (link.Count < 2) continue;
            int a = link[0], b = link[1];
            if (a < 0 || b < 0 || a >= layout.Nodes.Count || b >= layout.Nodes.Count) continue;

            var na = layout.Nodes[a];
            var nb = layout.Nodes[b];
            canvas.Children.Add(new Line
            {
                X1 = na.X * canvasW,
                Y1 = na.Y * canvasH,
                X2 = nb.X * canvasW,
                Y2 = nb.Y * canvasH,
                Stroke = RouteLineBrush,
                StrokeThickness = 1.6,
                StrokeDashArray = new DoubleCollection { 4, 3 }
            });
        }

        // Draw POI nodes + labels
        foreach (var node in layout.Nodes)
        {
            double px = node.X * canvasW;
            double py = node.Y * canvasH;
            var (fill, textBrush, symbol) = GetNodeVisual(node.Type);

            var dot = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = node.Type == "entry" ? new CornerRadius(2) : new CornerRadius(8),
                Background = fill,
                BorderBrush = Freeze(Color.FromRgb(0xF5, 0xEE, 0xDC)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = symbol,
                    Foreground = Freeze(Color.FromRgb(0x0D, 0x0B, 0x10)),
                    FontSize = 9,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            Canvas.SetLeft(dot, px - 8);
            Canvas.SetTop(dot, py - 8);
            canvas.Children.Add(dot);

            var labelPill = new Border
            {
                Background = LabelBgBrush,
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(4, 1, 4, 1),
                Child = new TextBlock
                {
                    Text = node.Label,
                    Foreground = textBrush,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold
                }
            };

            // Keep labels comfortably inside canvas bounds
            double lblX = node.X > 0.72 ? px - 92 : (node.X < 0.22 ? px + 10 : px - 34);
            double lblY = node.Y > 0.74 ? py - 24 : py + 10;
            Canvas.SetLeft(labelPill, Math.Clamp(lblX, 4, canvasW - 108));
            Canvas.SetTop(labelPill, Math.Clamp(lblY, 4, canvasH - 18));
            canvas.Children.Add(labelPill);
        }

        var mapFrame = new Border
        {
            BorderBrush = Freeze(Color.FromRgb(0x5E, 0x4B, 0x30)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            ClipToBounds = true,
            Child = canvas
        };
        outerStack.Children.Add(mapFrame);

        if (!string.IsNullOrWhiteSpace(layout.Hint))
        {
            outerStack.Children.Add(new TextBlock
            {
                Text = $"🗺 {layout.Hint}",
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

    private static ZoneLayoutData BuildDynamicFallbackLayout(GuidePage page)
    {
        bool isTown = page.AreaId.Contains("_town", StringComparison.OrdinalIgnoreCase);
        if (isTown)
        {
            return new ZoneLayoutData
            {
                AreaId = page.AreaId,
                Hint = $"{page.ZoneName} (Város): add le a küldetéseket, ellenőrizd a vendorokat (fegyver / MS csizma), majd irány tovább!",
                Nodes = new List<ZoneMapNode>
                {
                    new() { Label = "Waypoint", Type = "wp", X = 0.20, Y = 0.55 },
                    new() { Label = "NPC / Vendor", Type = "quest", X = 0.52, Y = 0.42 },
                    new() { Label = "Következő zóna", Type = "exit", X = 0.84, Y = 0.50 }
                },
                Links = new List<List<int>> { new() { 0, 1 }, new() { 1, 2 } }
            };
        }

        // Auto-generate schematic nodes from the page's own steps (Boss / Quest / Exit)
        var nodes = new List<ZoneMapNode>
        {
            new() { Label = "Bejárat / WP", Type = "wp", X = 0.14, Y = 0.74 }
        };
        var links = new List<List<int>>();

        int midCount = Math.Min(2, page.Steps.Count);
        for (int i = 0; i < midCount; i++)
        {
            var st = page.Steps[i];
            string type = st.Badge.Contains("Boss", StringComparison.OrdinalIgnoreCase) || st.Badge.Contains("Kill", StringComparison.OrdinalIgnoreCase)
                ? "boss"
                : (st.Optional ? "opt" : "quest");
            string lbl = st.Badge;
            double x = midCount == 1 ? 0.50 : (i == 0 ? 0.42 : 0.62);
            double y = midCount == 1 ? 0.44 : (i == 0 ? 0.34 : 0.64);
            nodes.Add(new ZoneMapNode { Label = lbl, Type = type, X = x, Y = y });
            links.Add(new List<int> { i, i + 1 });
        }

        nodes.Add(new ZoneMapNode { Label = "Kijárat →", Type = "exit", X = 0.86, Y = 0.28 });
        links.Add(new List<int> { nodes.Count - 2, nodes.Count - 1 });

        return new ZoneLayoutData
        {
            AreaId = page.AreaId,
            Hint = $"{page.ZoneName}: haladj a főútvonalon / pálya szélén a célpontok felé.",
            Nodes = nodes,
            Links = links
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
