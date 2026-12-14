using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Image = System.Windows.Controls.Image;
using Path = System.IO.Path;

namespace PoE2CampaignOverlay;

public partial class MapZoomWindow : Window
{
    private readonly string _zoneTitle;
    private readonly List<string> _allFiles;
    private readonly string _mapsDir;
    private readonly string _hint;
    private readonly Func<string, BitmapImage?>? _styledLoader;
    private readonly Action<string?, HashSet<string>, int, bool, bool>? _onStateChanged;

    private readonly HashSet<string> _excludedVariants;
    private string? _selectedVariant;
    private bool _showLegend;
    private int _rotationAngle;
    private bool _flipH;
    private bool _flipV;

    public MapZoomWindow(
        string zoneTitle,
        List<string> allFiles,
        string mapsDir,
        string hint,
        string? initialSelectedVariant = null,
        Func<string, BitmapImage?>? styledLoader = null,
        HashSet<string>? initialExcluded = null,
        int initialRotation = 0,
        bool initialFlipH = false,
        bool initialFlipV = false,
        Action<string?, HashSet<string>, int, bool, bool>? onStateChanged = null)
    {
        InitializeComponent();
        _zoneTitle = zoneTitle;
        _allFiles = allFiles;
        _mapsDir = mapsDir;
        _hint = hint;
        _selectedVariant = initialSelectedVariant;
        _styledLoader = styledLoader;
        _excludedVariants = initialExcluded != null
            ? new HashSet<string>(initialExcluded, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _rotationAngle = initialRotation;
        _flipH = initialFlipH;
        _flipV = initialFlipV;
        _onStateChanged = onStateChanged;

        TitleText.Text = $"🗺 {zoneTitle} – Nagyított térkép";
        HintText.Text = string.IsNullOrWhiteSpace(hint)
            ? "💡 Bal klikk = kiválasztás/nagyítás  •  Jobb klikk = rossz layout kizárása  •  ESC = bezárás"
            : $"💡 {hint}   (Bal klikk = nagyítás • Jobb klikk = kizárás • ESC = bezárás)";

        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        RenderView();
    }

    private void RenderView()
    {
        VariantBar.Children.Clear();
        MapsWrap.Children.Clear();

        var topVariants = _allFiles
            .Where(f => !GetVariant(f).Contains('_') && !GetVariant(f).Equals("x", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (topVariants.Count == 0) topVariants = _allFiles.Take(6).ToList();

        // Variant quick-pick buttons
        var allBtn = MakePillBtn("Összes", string.IsNullOrEmpty(_selectedVariant) && !_showLegend);
        allBtn.Click += (_, _) => { _selectedVariant = null; _showLegend = false; _excludedVariants.Clear(); NotifyAndRender(); };
        VariantBar.Children.Add(allBtn);

        foreach (var f in topVariants)
        {
            string v = GetVariant(f);
            bool isExcluded = _excludedVariants.Contains(v);
            var btn = MakePillBtn(isExcluded ? $"✕ #{v}" : $"Layout #{v}", _selectedVariant == v && !_showLegend);
            if (isExcluded) btn.Opacity = 0.45;
            btn.Click += (_, _) =>
            {
                _excludedVariants.Remove(v);
                _selectedVariant = (_selectedVariant == v) ? null : v;
                _showLegend = false;
                NotifyAndRender();
            };
            VariantBar.Children.Add(btn);
        }

        // Zone-specific x.jpg clue image button if available
        string? zoneClueFile = _allFiles.FirstOrDefault(f => GetVariant(f).StartsWith("x", StringComparison.OrdinalIgnoreCase));
        if (zoneClueFile != null)
        {
            var clueBtn = MakePillBtn("★ Zóna jelek", _selectedVariant == "__CLUE__");
            clueBtn.Click += (_, _) =>
            {
                _selectedVariant = (_selectedVariant == "__CLUE__") ? null : "__CLUE__";
                _showLegend = false;
                RenderView();
            };
            VariantBar.Children.Add(clueBtn);
        }

        if (_showLegend)
        {
            string legendPath = Path.Combine(_mapsDir, "explanation.jpg");
            AddImageTile(legendPath, "Jelmagyarázat", 640, 440, allowTransform: false);
            return;
        }

        if (_selectedVariant == "__CLUE__" && zoneClueFile != null)
        {
            AddImageTile(zoneClueFile, "Zóna jelek", 500, 440, allowTransform: false);
            return;
        }

        List<string> toShow;
        if (string.IsNullOrEmpty(_selectedVariant))
        {
            toShow = topVariants.Where(f => !_excludedVariants.Contains(GetVariant(f))).ToList();
            if (toShow.Count == 0) toShow = topVariants;
        }
        else
        {
            var subs = _allFiles.Where(f =>
            {
                string v = GetVariant(f);
                return v.StartsWith(_selectedVariant + "_", StringComparison.OrdinalIgnoreCase) &&
                       !v[(_selectedVariant.Length + 1)..].Contains('_') &&
                       !_excludedVariants.Contains(v);
            }).ToList();

            toShow = subs.Count > 0
                ? subs
                : _allFiles.Where(f => GetVariant(f).Equals(_selectedVariant, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        double tileW = toShow.Count == 1 ? 540 : (toShow.Count == 2 ? 330 : 225);
        double tileH = toShow.Count == 1 ? 470 : (toShow.Count == 2 ? 330 : 225);

        foreach (var file in toShow.Take(6))
        {
            AddImageTile(file, GetVariant(file), tileW, tileH, allowTransform: true);
        }
    }

    private void AddImageTile(string filePath, string variant, double w, double h, bool allowTransform)
    {
        if (!File.Exists(filePath)) return;
        BitmapImage? bmp = allowTransform && _styledLoader != null ? _styledLoader(filePath) : null;
        if (bmp == null)
        {
            bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(filePath, UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
        }

        var img = new Image
        {
            Source = bmp,
            Width = w - 8,
            Height = h - 8,
            Stretch = Stretch.Uniform,
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5)
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

        if (allowTransform && (_rotationAngle != 0 || _flipH || _flipV))
        {
            var tg = new TransformGroup();
            tg.Children.Add(new ScaleTransform(_flipH ? -1 : 1, _flipV ? -1 : 1));
            tg.Children.Add(new RotateTransform(_rotationAngle));
            img.RenderTransform = tg;
        }

        var tile = new Border
        {
            Width = w,
            Height = h,
            Margin = new Thickness(5),
            Background = Freeze(Color.FromRgb(0x09, 0x08, 0x0C)),
            BorderBrush = Freeze(Color.FromRgb(0x7A, 0x61, 0x3B)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = $"Layout #{variant} • Bal klikk = kiválasztás/nagyítás • Jobb klikk = kizárás",
            Child = img
        };

        if (allowTransform)
        {
            tile.MouseLeftButtonDown += (_, _) =>
            {
                _selectedVariant = (_selectedVariant == variant) ? null : variant;
                NotifyAndRender();
            };
            tile.MouseRightButtonDown += (_, _) =>
            {
                _excludedVariants.Add(variant);
                if (_selectedVariant == variant) _selectedVariant = null;
                NotifyAndRender();
            };
        }

        MapsWrap.Children.Add(tile);
    }

    private static string GetVariant(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        int sp = name.IndexOf(' ');
        return sp >= 0 ? name[(sp + 1)..].Trim() : name;
    }

    private static Button MakePillBtn(string text, bool active)
    {
        return new Button
        {
            Content = text,
            Padding = new Thickness(9, 3, 9, 3),
            Margin = new Thickness(0, 0, 5, 4),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Freeze(active ? Color.FromRgb(0x14, 0x12, 0x18) : Color.FromRgb(0xE6, 0xC8, 0x8B)),
            Background = Freeze(active ? Color.FromRgb(0xD6, 0xAF, 0x66) : Color.FromRgb(0x1E, 0x1A, 0x16)),
            BorderBrush = Freeze(Color.FromRgb(0x7A, 0x61, 0x3B)),
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand
        };
    }

    private static Brush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void NotifyAndRender()
    {
        string? syncVariant = _selectedVariant == "__CLUE__" ? null : _selectedVariant;
        _onStateChanged?.Invoke(syncVariant, new HashSet<string>(_excludedVariants, StringComparer.OrdinalIgnoreCase), _rotationAngle, _flipH, _flipV);
        RenderView();
    }

    private void RotateRight_Click(object sender, RoutedEventArgs e) { _rotationAngle = (_rotationAngle + 90) % 360; NotifyAndRender(); }
    private void FlipH_Click(object sender, RoutedEventArgs e) { _flipH = !_flipH; NotifyAndRender(); }
    private void FlipV_Click(object sender, RoutedEventArgs e) { _flipV = !_flipV; NotifyAndRender(); }
    private void ResetTransform_Click(object sender, RoutedEventArgs e)
    {
        _rotationAngle = 0; _flipH = false; _flipV = false;
        _selectedVariant = null; _showLegend = false; _excludedVariants.Clear();
        NotifyAndRender();
    }
    private void ToggleLegend_Click(object sender, RoutedEventArgs e) { _showLegend = !_showLegend; RenderView(); }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
