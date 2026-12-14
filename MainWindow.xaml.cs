using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Color = System.Windows.Media.Color;
using PoE2CampaignOverlay.Models;
using PoE2CampaignOverlay.Services;
using Forms = System.Windows.Forms;

namespace PoE2CampaignOverlay;

public partial class MainWindow : Window
{
    private const int HOTKEY_TOGGLE = 9001; // F2
    private const int HOTKEY_PREV = 9002;   // F3
    private const int HOTKEY_NEXT = 9003;   // F4
    private const int HOTKEY_SYNC = 9004;   // F5
    private const int HOTKEY_LOCK = 9005;   // F6
    private const int HOTKEY_MAP = 9006;    // F7

    private const uint VK_F2 = 0x71;
    private const uint VK_F3 = 0x72;
    private const uint VK_F4 = 0x73;
    private const uint VK_F5 = 0x74;
    private const uint VK_F6 = 0x75;
    private const uint VK_F7 = 0x76;

    private readonly AppSettings _settings;
    private readonly CampaignGuideService _guide;
    private readonly LineRenderer _renderer;
    private readonly ZoneMapRenderer _zoneMapRenderer;
    private readonly MilestoneService _milestoneService;
    private readonly ClientLogWatcher _logWatcher;

    private readonly DispatcherTimer _uiTimer;
    private readonly DispatcherTimer _poeDetectTimer;
    private readonly DispatcherTimer _updateCheckTimer;
    private readonly DispatcherTimer _autoMapMatchTimer;

    private Forms.NotifyIcon? _trayIcon;
    private IntPtr _hwnd;
    private SettingsWindow? _settingsWindow;

    private DateTime _lastManualNav = DateTime.MinValue;
    private bool _userHidden;
    private bool _timerPaused;
    private UpdateInfo? _pendingUpdate;
    private LevelMilestone? _activeMilestone;
    private bool _isUpdating;
    private bool _isMatchingMap;

    public MainWindow()
    {
        InitializeComponent();

        _settings = AppSettings.Load();
        _guide = new CampaignGuideService();

        string assetsDir = Path.Combine(AppContext.BaseDirectory, "Assets");
        string dataDir = Path.Combine(assetsDir, "data");
        _guide.Load(dataDir);
        _renderer = new LineRenderer();
        _zoneMapRenderer = new ZoneMapRenderer();
        _zoneMapRenderer.Load(dataDir, Path.Combine(assetsDir, "zone_maps"));
        _milestoneService = new MilestoneService();
        _milestoneService.Load(dataDir);

        _logWatcher = new ClientLogWatcher();
        _logWatcher.AreaEntered += OnAreaEntered;
        _logWatcher.CharacterLeveledUp += OnCharacterLeveledUp;
        _logWatcher.SystemMessageReceived += OnSystemMessageReceived;
        _logWatcher.StatusChanged += OnLogStatusChanged;

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _uiTimer.Tick += UiTimer_Tick;

        _poeDetectTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _poeDetectTimer.Tick += PoeDetectTimer_Tick;

        _updateCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
        _updateCheckTimer.Tick += async (_, _) => await CheckForUpdatesAsync(manual: false);

        _autoMapMatchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        _autoMapMatchTimer.Tick += async (_, _) => await AutoMapMatchTickAsync();

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);

        RegisterHotkeys();
        SetupTrayIcon();

        if (_settings.WindowLeft >= 0 && _settings.WindowTop >= 0)
        {
            Left = _settings.WindowLeft;
            Top = _settings.WindowTop;
        }
        else
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - Width - 24;
            Top = area.Top + 28;
        }

        ApplySettingsToWindow();
        AttachClientLog();

        // On first launch (step 0), auto-sync to the player's current zone from Client.txt history!
        if (_settings.CurrentStepIndex == 0 && !string.IsNullOrEmpty(_logWatcher.State.AreaId))
        {
            int? synced = _guide.FindBestSyncIndex(_logWatcher.State.AreaId, _logWatcher.VisitedAreas, 0);
            if (synced.HasValue)
                _settings.CurrentStepIndex = synced.Value;
        }

        _settings.CurrentStepIndex = _guide.ClampIndex(_settings.CurrentStepIndex);
        RenderCurrentStep();

        _uiTimer.Start();
        _poeDetectTimer.Start();
        _updateCheckTimer.Start();
        _autoMapMatchTimer.Start();
        _ = CheckForUpdatesAsync(manual: false);
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _uiTimer.Stop();
        _poeDetectTimer.Stop();
        _updateCheckTimer.Stop();
        _autoMapMatchTimer.Stop();
        UnregisterHotkeys();
        _logWatcher.Dispose();

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }

        SaveWindowPosition();
        _settings.Save();
    }

    private void SetupTrayIcon()
    {
        System.Drawing.Icon trayIco = System.Drawing.SystemIcons.Shield;
        try
        {
            string icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (File.Exists(icoPath))
                trayIco = new System.Drawing.Icon(icoPath);
        }
        catch { }

        _trayIcon = new Forms.NotifyIcon
        {
            Text = "PoE2 Campaign Overlay",
            Visible = true,
            Icon = trayIco
        };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Megjelenítés / Elrejtés (F2)", null, (_, _) => Dispatcher.Invoke(ToggleOverlayVisibility));
        menu.Items.Add("Átkattintható mód ki/be (F6)", null, (_, _) => Dispatcher.Invoke(ToggleClickThrough));
        menu.Items.Add("Szinkronizálás zónához (F5)", null, (_, _) => Dispatcher.Invoke(SyncToCurrentZone));
        menu.Items.Add("Zóna térkép ki/be (F7)", null, (_, _) => Dispatcher.Invoke(ToggleZoneMap));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Beállítások...", null, (_, _) => Dispatcher.Invoke(OpenSettings));
        menu.Items.Add("Kilépés", null, (_, _) => Dispatcher.Invoke(Close));

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ToggleOverlayVisibility);
    }

    private void RegisterHotkeys()
    {
        PoeWindowService.RegisterHotKey(_hwnd, HOTKEY_TOGGLE, 0, VK_F2);
        PoeWindowService.RegisterHotKey(_hwnd, HOTKEY_PREV, 0, VK_F3);
        PoeWindowService.RegisterHotKey(_hwnd, HOTKEY_NEXT, 0, VK_F4);
        PoeWindowService.RegisterHotKey(_hwnd, HOTKEY_SYNC, 0, VK_F5);
        PoeWindowService.RegisterHotKey(_hwnd, HOTKEY_LOCK, 0, VK_F6);
        PoeWindowService.RegisterHotKey(_hwnd, HOTKEY_MAP, 0, VK_F7);
    }

    private void UnregisterHotkeys()
    {
        if (_hwnd == IntPtr.Zero) return;
        PoeWindowService.UnregisterHotKey(_hwnd, HOTKEY_TOGGLE);
        PoeWindowService.UnregisterHotKey(_hwnd, HOTKEY_PREV);
        PoeWindowService.UnregisterHotKey(_hwnd, HOTKEY_NEXT);
        PoeWindowService.UnregisterHotKey(_hwnd, HOTKEY_SYNC);
        PoeWindowService.UnregisterHotKey(_hwnd, HOTKEY_LOCK);
        PoeWindowService.UnregisterHotKey(_hwnd, HOTKEY_MAP);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == PoeWindowService.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            switch (id)
            {
                case HOTKEY_TOGGLE:
                    ToggleOverlayVisibility();
                    handled = true;
                    break;
                case HOTKEY_PREV:
                    StepPrevious();
                    handled = true;
                    break;
                case HOTKEY_NEXT:
                    StepNext(manual: true);
                    handled = true;
                    break;
                case HOTKEY_SYNC:
                    SyncToCurrentZone();
                    handled = true;
                    break;
                case HOTKEY_LOCK:
                    ToggleClickThrough();
                    handled = true;
                    break;
                case HOTKEY_MAP:
                    ToggleZoneMap();
                    handled = true;
                    break;
            }
        }
        return IntPtr.Zero;
    }

    private void AttachClientLog()
    {
        string? logPath = !string.IsNullOrWhiteSpace(_settings.CustomClientLogPath) && File.Exists(_settings.CustomClientLogPath)
            ? _settings.CustomClientLogPath
            : PoeWindowService.TryAutoDiscoverClientLog();

        if (!string.IsNullOrEmpty(logPath))
        {
            _logWatcher.Attach(logPath, string.IsNullOrWhiteSpace(_settings.CharacterName) ? null : _settings.CharacterName);
            UpdateZoneAndXpBadges();
        }
        else
        {
            LogStatusText.Text = "● Client.txt nincs meg (Beállítások)";
            LogStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x59));
        }
    }

    private void OnAreaEntered(string prevAreaId, string areaId, int areaLevel, string seed)
    {
        Dispatcher.Invoke(() =>
        {
            bool changed = false;
            bool graceElapsed = (DateTime.UtcNow - _lastManualNav).TotalMilliseconds >= 1500;

            if (graceElapsed)
            {
                var (newPageIdx, completedIds) = _guide.EvaluateZoneTransition(
                    _settings.CurrentStepIndex, prevAreaId, areaId, _settings.CompletedStepIds);

                foreach (var id in completedIds)
                {
                    if (_settings.CompletedStepIds.Add(id))
                        changed = true;
                }

                if (newPageIdx.HasValue && newPageIdx.Value != _settings.CurrentStepIndex)
                {
                    _settings.CurrentStepIndex = newPageIdx.Value;
                    changed = true;
                }
            }

            if (changed) _settings.Save();
            RenderCurrentStep();
        });
    }

    private void OnSystemMessageReceived(string message)
    {
        Dispatcher.Invoke(() =>
        {
            if (_guide.Pages.Count == 0) return;
            var page = _guide.Pages[_guide.ClampIndex(_settings.CurrentStepIndex)];
            var newlyDone = _guide.FindStepsCompletedBySystemMessage(page, message, _settings.CompletedStepIds);
            if (newlyDone.Count > 0)
            {
                foreach (var id in newlyDone) _settings.CompletedStepIds.Add(id);
                _settings.Save();
                RenderCurrentStep();
            }
        });
    }

    private void OnCharacterLeveledUp(string charName, string charClass, int level)
    {
        Dispatcher.Invoke(() =>
        {
            if (string.IsNullOrWhiteSpace(_settings.CharacterName))
                _settings.CharacterName = charName;
            UpdateZoneAndXpBadges();
            if (_guide.Pages.Count > 0)
                UpdateMilestoneBanner(_guide.Pages[_guide.ClampIndex(_settings.CurrentStepIndex)]);
        });
    }

    private void OnLogStatusChanged(string status)
    {
        Dispatcher.Invoke(() =>
        {
            bool ok = status.StartsWith("Aktív", StringComparison.OrdinalIgnoreCase);
            LogStatusText.Text = $"● {status}";
            LogStatusText.Foreground = new SolidColorBrush(ok
                ? Color.FromRgb(0x6B, 0xCB, 0x77)
                : Color.FromRgb(0xFF, 0x7A, 0x59));
        });
    }

    private void PoeDetectTimer_Tick(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(_logWatcher.ActiveLogPath))
        {
            string? runningLog = PoeWindowService.TryDetectClientLogFromRunningProcess();
            if (!string.IsNullOrEmpty(runningLog))
            {
                _logWatcher.Attach(runningLog, string.IsNullOrWhiteSpace(_settings.CharacterName) ? null : _settings.CharacterName);
                RenderCurrentStep();
            }
        }

        if (_userHidden)
        {
            if (Visibility == Visibility.Visible) Visibility = Visibility.Hidden;
            return;
        }

        if (_settings.ShowOnlyWhenPoeActive)
        {
            IntPtr? settingsHwnd = _settingsWindow != null ? new WindowInteropHelper(_settingsWindow).Handle : null;
            bool shouldShow = PoeWindowService.IsPoeOrOverlayForeground(_hwnd, settingsHwnd);
            Visibility = shouldShow ? Visibility.Visible : Visibility.Hidden;
        }
        else
        {
            if (Visibility != Visibility.Visible) Visibility = Visibility.Visible;
        }
    }

    private void UiTimer_Tick(object? sender, EventArgs e)
    {
        if (_settings.ShowTimer && !_timerPaused && PoeWindowService.IsPoeRunning())
        {
            _settings.ElapsedSeconds++;
        }
        UpdateTimerText();
    }

    private void RenderCurrentStep()
    {
        if (_guide.Pages.Count == 0) return;

        int idx = _guide.ClampIndex(_settings.CurrentStepIndex);
        _settings.CurrentStepIndex = idx;
        var page = _guide.Pages[idx];

        int actTotal = _guide.ActPageCounts.TryGetValue(page.Act, out int total) ? total : 1;
        ActBadgeText.Text = $"ACT {page.Act} • {page.PageInAct}/{actTotal}";

        double ratio = Math.Clamp((double)page.PageInAct / Math.Max(1, actTotal), 0.04, 1.0);
        double trackWidth = Math.Max(100, Width - 50);
        ProgressFill.Width = trackWidth * ratio;

        // Prominent Route Bar: Current quest map vs live player zone + Next destination
        string liveAreaId = _logWatcher.State.AreaId;
        bool isOnRightMap = string.IsNullOrEmpty(liveAreaId) ||
                            liveAreaId.Equals(page.AreaId, StringComparison.OrdinalIgnoreCase) ||
                            page.Steps.Any(s => s.ReferencedAreaIds.Contains(liveAreaId, StringComparer.OrdinalIgnoreCase));

        if (isOnRightMap)
        {
            RouteCurrentText.Text = $"📍 Feladat map: {page.ZoneName}";
            RouteCurrentText.Foreground = new SolidColorBrush(Color.FromRgb(0x9B, 0xF6, 0xB5));
        }
        else
        {
            string liveName = _guide.GetAreaDisplayName(liveAreaId);
            RouteCurrentText.Text = $"⚠ Menj ide: {page.ZoneName} (most: {liveName})";
            RouteCurrentText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x47));
        }

        if (!string.IsNullOrEmpty(page.TargetAreaId) && idx + 1 < _guide.Pages.Count)
        {
            var nextPage = _guide.Pages[idx + 1];
            string actPrefix = nextPage.Act != page.Act ? $"Act {nextPage.Act}: " : "";
            RouteNextText.Text = $"➡ Következő: {actPrefix}{nextPage.ZoneName}";
            NextTargetText.Text = $"Auto-továbblépés: {actPrefix}{nextPage.ZoneName}";
        }
        else
        {
            RouteNextText.Text = "➡ Endgame Atlas";
            NextTargetText.Text = "Kampány vége – irány az Endgame Atlas!";
        }

        // Render toggleable zone layout mini-map
        if (_settings.ShowZoneMap)
        {
            ZoneMapHost.Content = _zoneMapRenderer.RenderZoneMap(page, _logWatcher.State.AreaId, Width, RenderCurrentStep);
            ZoneMapHost.Visibility = Visibility.Visible;
            MapToggleBtn.Content = "Map ✓";
        }
        else
        {
            ZoneMapHost.Content = null;
            ZoneMapHost.Visibility = Visibility.Collapsed;
            MapToggleBtn.Content = "Map (F7)";
        }

        // Update leveling milestone banner (Weapon tiers, Gems, Flasks)
        UpdateMilestoneBanner(page);

        StepsContainer.Children.Clear();
        var visibleSteps = _guide.GetVisibleSteps(page, _settings.ShowOptionals)
            .Where(s => !_settings.CompletedStepIds.Contains(s.Id))
            .ToList();

        string activeAreaId = _logWatcher.State.AreaId;

        if (visibleSteps.Count == 0)
        {
            var doneRow = new System.Windows.Controls.DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var restoreBtn = new System.Windows.Controls.Button
            {
                Content = "Visszaállítás",
                Style = (Style)FindResource("PoeButtonStyle"),
                Padding = new Thickness(8, 2, 8, 2),
                FontSize = 11
            };
            restoreBtn.Click += (_, _) =>
            {
                foreach (var s in page.Steps) _settings.CompletedStepIds.Remove(s.Id);
                _settings.Save();
                RenderCurrentStep();
            };
            System.Windows.Controls.DockPanel.SetDock(restoreBtn, System.Windows.Controls.Dock.Right);
            doneRow.Children.Add(restoreBtn);

            doneRow.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = "✓ Minden feladat teljesítve ebben a zónában!",
                Foreground = new SolidColorBrush(Color.FromRgb(0x76, 0xE8, 0x9C)),
                FontSize = _settings.FontSize,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            StepsContainer.Children.Add(doneRow);
        }
        else
        {
            for (int i = 0; i < visibleSteps.Count; i++)
            {
                var step = visibleSteps[i];
                bool isActiveSubZone = !string.IsNullOrEmpty(activeAreaId) &&
                                       step.ReferencedAreaIds.Contains(activeAreaId, StringComparer.OrdinalIgnoreCase);

                string stepMapName = step.ReferencedAreaIds.Count > 0
                    ? _guide.GetAreaDisplayName(step.ReferencedAreaIds[0])
                    : page.ZoneName;

                StepsContainer.Children.Add(_renderer.RenderStep(
                    step,
                    stepNumber: i + 1,
                    stepMapName: stepMapName,
                    fontSize: _settings.FontSize,
                    showBossTips: _settings.ShowBossTips,
                    isActiveSubZone: isActiveSubZone,
                    onComplete: MarkStepCompleted));
            }
        }

        // Show subtle preview of the next zone in the poe2source progression order
        if (idx + 1 < _guide.Pages.Count)
        {
            StepsContainer.Children.Add(_renderer.RenderNextZonePreview(_guide.Pages[idx + 1], _settings.FontSize));
        }

        UpdateZoneAndXpBadges();
        UpdateTimerText();
    }

    private void MarkStepCompleted(GuideStepItem step)
    {
        if (_settings.CompletedStepIds.Add(step.Id))
        {
            _settings.Save();
            RenderCurrentStep();
        }
    }

    private void UpdateZoneAndXpBadges()
    {
        var st = _logWatcher.State;
        var page = _guide.Pages.Count > 0 ? _guide.Pages[_guide.ClampIndex(_settings.CurrentStepIndex)] : null;

        if (page != null)
        {
            string lvlPart = string.Empty;
            if (!string.IsNullOrEmpty(st.AreaId) &&
                st.AreaId.Equals(page.AreaId, StringComparison.OrdinalIgnoreCase) &&
                st.AreaLevel > 0)
            {
                lvlPart = $" • Lv {st.AreaLevel}";
            }
            else if (_guide.AreasById.TryGetValue(page.AreaId, out var areaInfo) && areaInfo.Level.HasValue)
            {
                lvlPart = $" • Lv {areaInfo.Level.Value}";
            }

            CurrentZoneText.Text = $"{page.ZoneName}{lvlPart}";
        }

        if (st.CharacterLevel > 0)
        {
            var (pct, diff, isPenalty) = _guide.CalculateXpEfficiency(st.CharacterLevel, st.AreaLevel, st.AreaId);
            string diffStr = diff != 0 ? $" ({(diff > 0 ? "+" : "")}{diff})" : "";
            XpBadgeText.Text = $"Lv {st.CharacterLevel} • {pct}% XP{diffStr}";
            XpBadgeText.Foreground = new SolidColorBrush(isPenalty
                ? Color.FromRgb(0xFF, 0x9F, 0x43)
                : Color.FromRgb(0x7D, 0xFF, 0x7D));
        }
        else
        {
            XpBadgeText.Text = "Lv -- • XP";
            XpBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xAF, 0x9E));
        }
    }

    private void UpdateTimerText()
    {
        TimerText.Visibility = _settings.ShowTimer ? Visibility.Visible : Visibility.Collapsed;
        var ts = TimeSpan.FromSeconds(_settings.ElapsedSeconds);
        TimerText.Text = $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}";
        TimerText.Foreground = new SolidColorBrush(_timerPaused
            ? Color.FromRgb(0x77, 0x70, 0x65)
            : Color.FromRgb(0xD8, 0xC8, 0xA8));
    }

    private void ApplySettingsToWindow()
    {
        Opacity = Math.Clamp(_settings.OverlayOpacity, 0.35, 1.0);
        if (_hwnd != IntPtr.Zero)
            PoeWindowService.ConfigureOverlayStyles(_hwnd, _settings.ClickThrough);

        LockIconBtn.Content = _settings.ClickThrough ? "🔒" : "🔓";
        LockIconBtn.ToolTip = _settings.ClickThrough
            ? "Átkattintható mód AKTÍV (F6 a feloldáshoz)"
            : "Átkattintható mód kikapcsolva (F6 a zároláshoz)";
    }

    private void StepNext(bool manual)
    {
        int next = _guide.GetNextStepIndex(_settings.CurrentStepIndex);
        if (next != _settings.CurrentStepIndex)
        {
            _settings.CurrentStepIndex = next;
            if (manual) _lastManualNav = DateTime.UtcNow;
            _settings.Save();
            RenderCurrentStep();
        }
    }

    private void StepPrevious()
    {
        int prev = _guide.GetPrevStepIndex(_settings.CurrentStepIndex);
        if (prev != _settings.CurrentStepIndex)
        {
            _settings.CurrentStepIndex = prev;
            _lastManualNav = DateTime.UtcNow;
            _settings.Save();
            RenderCurrentStep();
        }
    }

    private void SyncToCurrentZone()
    {
        string areaId = _logWatcher.State.AreaId;
        if (string.IsNullOrEmpty(areaId)) return;

        int? matched = _guide.FindBestSyncIndex(areaId, _logWatcher.VisitedAreas, _settings.CurrentStepIndex);
        if (matched.HasValue)
        {
            _settings.CurrentStepIndex = matched.Value;
            _lastManualNav = DateTime.UtcNow.AddSeconds(-10);
            _settings.Save();
            RenderCurrentStep();
        }
    }

    private void ToggleOverlayVisibility()
    {
        _userHidden = !_userHidden;
        Visibility = _userHidden ? Visibility.Hidden : Visibility.Visible;
    }

    private void ToggleClickThrough()
    {
        _settings.ClickThrough = !_settings.ClickThrough;
        _settings.Save();
        ApplySettingsToWindow();
    }

    private void OpenSettings()
    {
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settings, _logWatcher.ActiveLogPath);
        _settingsWindow.SettingsApplied += (jumpAct) =>
        {
            if (jumpAct.HasValue && _guide.ActFirstGlobalIndex.TryGetValue(jumpAct.Value, out int actStart))
                _settings.CurrentStepIndex = _guide.ClampIndex(actStart);
            else
                _settings.CurrentStepIndex = _guide.ClampIndex(_settings.CurrentStepIndex);

            _settings.Save();
            ApplySettingsToWindow();
            AttachClientLog();
            RenderCurrentStep();
        };
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    private void SaveWindowPosition()
    {
        _settings.WindowLeft = Left;
        _settings.WindowTop = Top;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && !_settings.ClickThrough)
        {
            DragMove();
            SaveWindowPosition();
            _settings.Save();
        }
    }

    private void PrevButton_Click(object sender, RoutedEventArgs e) => StepPrevious();
    private void NextButton_Click(object sender, RoutedEventArgs e) => StepNext(manual: true);
    private void SyncButton_Click(object sender, RoutedEventArgs e) => SyncToCurrentZone();
    private void CheckUpdateButton_Click(object sender, RoutedEventArgs e) => _ = CheckForUpdatesAsync(manual: true);
    private void MapToggleButton_Click(object sender, RoutedEventArgs e) => ToggleZoneMap();
    private void LockButton_Click(object sender, RoutedEventArgs e) => ToggleClickThrough();

    private void ToggleZoneMap()
    {
        _settings.ShowZoneMap = !_settings.ShowZoneMap;
        _settings.Save();
        RenderCurrentStep();
    }

    private void UpdateMilestoneBanner(GuidePage page)
    {
        if (!_settings.ShowLevelMilestones)
        {
            MilestoneBanner.Visibility = Visibility.Collapsed;
            _activeMilestone = null;
            return;
        }

        int effectiveLevel = _logWatcher.State.CharacterLevel;
        if (effectiveLevel <= 0)
        {
            effectiveLevel = _logWatcher.State.AreaLevel;
            if (effectiveLevel <= 0 && _guide.AreasById.TryGetValue(page.AreaId, out var aInfo) && aInfo.Level.HasValue)
                effectiveLevel = aInfo.Level.Value;
        }

        var milestone = _milestoneService.GetActiveMilestone(effectiveLevel, _settings.DismissedMilestoneLevels);
        _activeMilestone = milestone;

        if (milestone == null)
        {
            MilestoneBanner.Visibility = Visibility.Collapsed;
            return;
        }

        MilestoneTitleText.Text = $"⚡ {milestone.Title}";
        MilestoneWeaponText.Text = $"⚔ Fegyver: {milestone.Weapon}";
        MilestoneGemsText.Text = $"💎 Gemek: {milestone.Gems}";
        MilestoneGearText.Text = $"🧪 Gear / Flask: {milestone.Gear}";
        MilestoneBanner.Visibility = Visibility.Visible;
    }

    private void DismissMilestoneButton_Click(object sender, RoutedEventArgs e)
    {
        if (_activeMilestone != null)
        {
            _settings.DismissedMilestoneLevels.Add(_activeMilestone.Level);
            _settings.Save();
        }
        MilestoneBanner.Visibility = Visibility.Collapsed;
    }
    private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettings();
    private void HideButton_Click(object sender, RoutedEventArgs e) => ToggleOverlayVisibility();
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void TimerText_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _timerPaused = !_timerPaused;
        UpdateTimerText();
    }

    private void TimerText_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        _settings.ElapsedSeconds = 0;
        _settings.Save();
        UpdateTimerText();
    }

    private async Task AutoMapMatchTickAsync()
    {
        if (!_settings.ShowZoneMap || _isMatchingMap) return;
        if (!PoeWindowService.IsPoeRunning()) return;
        if (!PoeWindowService.IsPoeOrOverlayForeground(_hwnd)) return;
        if (_guide.Pages.Count == 0) return;

        var page = _guide.Pages[_guide.ClampIndex(_settings.CurrentStepIndex)];
        string areaKey = (!string.IsNullOrEmpty(_logWatcher.State.AreaId) && _zoneMapRenderer.HasMultipleLayoutsForArea(_logWatcher.State.AreaId))
            ? _logWatcher.State.AreaId
            : page.AreaId;

        if (!_zoneMapRenderer.HasMultipleLayoutsForArea(areaKey)) return;

        _isMatchingMap = true;
        try
        {
            bool changed = await Task.Run(() => _zoneMapRenderer.TryRunAutoLayoutMatch(areaKey));
            if (changed) RenderCurrentStep();
        }
        finally
        {
            _isMatchingMap = false;
        }
    }

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (manual)
        {
            LogStatusText.Text = "● Frissítés ellenőrzése...";
            LogStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xE6, 0xC8, 0x8B));
        }

        var update = await UpdateService.CheckForUpdateAsync();
        if (update == null)
        {
            if (manual)
            {
                LogStatusText.Text = $"● Naprakész (v{UpdateService.GetCurrentVersion()})";
                LogStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0xCB, 0x77));
            }
            return;
        }

        _pendingUpdate = update;
        UpdateBannerText.Text = $"⬆ Új frissítés elérhető: {update.TagName} (jelenlegi: v{UpdateService.GetCurrentVersion()})";
        UpdateBanner.Visibility = Visibility.Visible;
        if (manual)
        {
            LogStatusText.Text = $"● Új verzió: {update.TagName}";
            LogStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x9B, 0xF6, 0xB5));
        }
    }

    private async void UpdateNowButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate == null || _isUpdating) return;
        _isUpdating = true;
        UpdateNowBtn.IsEnabled = false;
        UpdateBannerText.Text = $"Letöltés ({_pendingUpdate.TagName})... 0%";

        try
        {
            bool applied = await UpdateService.DownloadAndApplyUpdateAsync(_pendingUpdate, pct =>
            {
                Dispatcher.Invoke(() => UpdateBannerText.Text = $"Letöltés ({_pendingUpdate.TagName})... {pct}%");
            });

            if (applied)
            {
                UpdateBannerText.Text = "Frissítés telepítése és újraindítás...";
                Close();
                System.Windows.Application.Current.Shutdown();
            }
            else
            {
                UpdateNowBtn.IsEnabled = true;
                _isUpdating = false;
            }
        }
        catch (Exception ex)
        {
            UpdateBannerText.Text = $"Frissítési hiba: {ex.Message}";
            UpdateNowBtn.IsEnabled = true;
            _isUpdating = false;
        }
    }

    private void DismissUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        UpdateBanner.Visibility = Visibility.Collapsed;
    }
}
