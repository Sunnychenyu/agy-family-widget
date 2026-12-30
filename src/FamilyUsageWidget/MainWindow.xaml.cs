using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FamilyUsageWidget.Models;
using FamilyUsageWidget.Services;
using WidgetShared;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Orientation = System.Windows.Controls.Orientation;

namespace FamilyUsageWidget;

public partial class MainWindow : Window
{
    private static readonly (string Id, string Label)[] PeriodOptions =
    [
        ("today", "今日"),
        ("7d", "近7天"),
        ("cycle", "本周期"),
        ("30d", "近30天"),
    ];

    private readonly SettingsService _settingsService;
    private readonly WidgetSettings _settings;
    private readonly UsageBridgeService _bridge = new();
    private readonly DispatcherTimer _refreshTimer;

    private UsagePayload? _currentPayload;
    private bool _isLoading;
    private bool _isSyncing;
    private bool _isExiting;
    private bool _isDetailMode;
    private bool _isContextMenuOpen;
    private string? _selectedUnitId;
    private double _preDetailTop;
    private int _transitionSeq;
    private DateTime _lastFetchUtc = DateTime.MinValue;

    public event Action<bool>? PinStateChanged;
    public event Action<WidgetTheme>? ThemeChanged;
    public event Action<bool>? AutoStartChanged;
    public event Action? ExitRequested;

    public MainWindow(SettingsService settingsService, WidgetSettings settings)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _settings = settings;

        BuildPeriodTabs();
        ApplyInitialPosition();

        _refreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(_settings.RefreshIntervalMinutes),
        };
        _refreshTimer.Tick += (_, _) => _ = RefreshDataAsync(silent: true);

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        Deactivated += MainWindow_Deactivated;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
    }

    private void ApplyInitialPosition()
    {
        if (_settings.Left.HasValue && _settings.Top.HasValue)
        {
            Left = _settings.Left.Value;
            Top = _settings.Top.Value;
        }
        else
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - Width - 20;
            Top = wa.Top + 28;
        }
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        DesktopWindowHelper.ApplyToolWindowStyle(this);
        DesktopWindowHelper.ClampToWorkArea(this);
        ApplyPinVisuals(_settings.IsPinnedTop);
        DesktopWindowHelper.SetDesktopMode(this, _settings.IsPinnedTop);

        _refreshTimer.Start();
        _ = RefreshDataAsync(silent: false);
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            ExitDetailMode(instant: true);
            Hide();
            return;
        }
        _refreshTimer.Stop();
        DesktopWindowHelper.Cleanup(this);
        SaveWindowPosition();
    }

    private void MainWindow_Deactivated(object? sender, EventArgs e)
    {
        if (_isDetailMode && !_isContextMenuOpen)
        {
            ExitDetailMode();
        }
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _isDetailMode)
        {
            e.Handled = true;
            ExitDetailMode();
        }
    }

    public void PrepareForExit()
    {
        _isExiting = true;
        _refreshTimer.Stop();
        DesktopWindowHelper.Cleanup(this);
        SaveWindowPosition();
    }

    public void ToggleVisibility()
    {
        if (IsVisible)
        {
            ExitDetailMode(instant: true);
            Hide();
        }
        else
        {
            Show();
            DesktopWindowHelper.ClampToWorkArea(this);
            DesktopWindowHelper.SetDesktopMode(this, _settings.IsPinnedTop);
        }
    }

    public void SetPinTop(bool pinTop)
    {
        _settings.IsPinnedTop = pinTop;
        _settingsService.Save(_settings);
        ApplyPinVisuals(pinTop);
        DesktopWindowHelper.SetDesktopMode(this, pinTop);
        PinStateChanged?.Invoke(pinTop);
    }

    public void SetTheme(WidgetTheme theme)
    {
        _settings.Theme = ThemeManager.ToKey(theme);
        _settingsService.Save(_settings);
        ThemeManager.ApplyTheme(System.Windows.Application.Current.Resources, theme);
        ApplyPinVisuals(_settings.IsPinnedTop);
        UpdatePeriodTabStyles();
        if (_currentPayload is not null)
        {
            RenderMasterQuota(_currentPayload.MasterQuota);
            RenderUnits(_currentPayload.Units);
            if (_isDetailMode && !string.IsNullOrEmpty(_selectedUnitId))
            {
                var unit = _currentPayload.Units.FirstOrDefault(u => u.Id == _selectedUnitId);
                if (unit is not null)
                {
                    BindDetailView(unit, _currentPayload.Period, _currentPayload.QuotaResetCountdown);
                    ApplyDetailHeader(unit);
                }
            }
            else
            {
                ApplyMainHeader();
            }
        }
        ThemeChanged?.Invoke(theme);
    }

    private void ApplyPinVisuals(bool pinTop)
    {
        if (pinTop)
        {
            PinRotate.Angle = 0;
            PinBtn.SetResourceReference(ForegroundProperty, "InfoBrush");
            PinBtn.SetResourceReference(BackgroundProperty, "PinActiveBgBrush");
            PinBtn.ToolTip = "当前：置顶悬浮（点击切回贴桌面）";
        }
        else
        {
            PinRotate.Angle = 35;
            PinBtn.SetResourceReference(ForegroundProperty, "TextSecondaryBrush");
            PinBtn.Background = Brushes.Transparent;
            PinBtn.ToolTip = "当前：贴桌面（点击切换置顶悬浮）";
        }
    }

    private void SaveWindowPosition()
    {
        _settings.Left = Left;
        _settings.Top = _isDetailMode ? _preDetailTop : Top;
        _settingsService.Save(_settings);
    }

    private void DragHeader_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        DragMove();
        DesktopWindowHelper.ClampToWorkArea(this);
        if (_isDetailMode) _preDetailTop = Top;
        SaveWindowPosition();
    }

    private void DragHeader_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        DesktopWindowHelper.ClampToWorkArea(this);
        if (_isDetailMode) _preDetailTop = Top;
        SaveWindowPosition();
    }

    private void BackBtn_Click(object sender, RoutedEventArgs e) => ExitDetailMode();
    private void RefreshBtn_Click(object sender, RoutedEventArgs e) => _ = RefreshDataAsync(silent: false);
    private void PinBtn_Click(object sender, RoutedEventArgs e) => SetPinTop(!_settings.IsPinnedTop);
    private void QuickSyncBtn_Click(object sender, RoutedEventArgs e) => _ = TriggerSyncAsync();
    private void DetailOpenWebBtn_Click(object sender, RoutedEventArgs e) => _ = OpenWebBoardAsync();

    private void MoreBtn_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        _isContextMenuOpen = true;
        menu.Closed += (_, _) => _isContextMenuOpen = false;

        var currentTheme = ThemeManager.Parse(_settings.Theme);
        var themeMenu = new MenuItem { Header = "主题" };
        foreach (var t in new[] { WidgetTheme.Transparent, WidgetTheme.Light, WidgetTheme.Dark })
        {
            var tItem = new MenuItem
            {
                Header = ThemeManager.ToDisplayName(t),
                IsChecked = currentTheme == t,
            };
            tItem.Click += (_, _) => SetTheme(t);
            themeMenu.Items.Add(tItem);
        }

        var syncItem = new MenuItem { Header = "立即同步本地用量" };
        syncItem.Click += (_, _) => _ = TriggerSyncAsync();

        var openWebItem = new MenuItem { Header = "打开网页看板" };
        openWebItem.Click += (_, _) => _ = OpenWebBoardAsync();

        var periodMenu = new MenuItem { Header = "详情统计周期" };
        foreach (var (id, label) in PeriodOptions)
        {
            var pItem = new MenuItem { Header = label, IsChecked = _settings.Period == id };
            pItem.Click += (_, _) => _ = ChangePeriodAsync(id);
            periodMenu.Items.Add(pItem);
        }

        var refreshMenu = new MenuItem { Header = "刷新频率" };
        foreach (var mins in new[] { 1, 3, 5 })
        {
            var rItem = new MenuItem { Header = $"{mins} 分钟", IsChecked = _settings.RefreshIntervalMinutes == mins };
            rItem.Click += (_, _) => ChangeRefreshInterval(mins);
            refreshMenu.Items.Add(rItem);
        }

        var pinItem = new MenuItem { Header = "置顶悬浮", IsChecked = _settings.IsPinnedTop };
        pinItem.Click += (_, _) => SetPinTop(!_settings.IsPinnedTop);

        var autoStartItem = new MenuItem
        {
            Header = "开机自动启动",
            IsChecked = _settingsService.IsAutoStartEnabled(),
        };
        autoStartItem.Click += (_, _) =>
        {
            bool next = !_settingsService.IsAutoStartEnabled();
            _settingsService.SetAutoStart(next);
            AutoStartChanged?.Invoke(_settingsService.IsAutoStartEnabled());
        };

        var hideItem = new MenuItem { Header = "隐藏到托盘" };
        hideItem.Click += (_, _) =>
        {
            ExitDetailMode(instant: true);
            Hide();
        };

        var exitItem = new MenuItem { Header = "退出" };
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(themeMenu);
        menu.Items.Add(new Separator());
        menu.Items.Add(syncItem);
        menu.Items.Add(openWebItem);
        menu.Items.Add(periodMenu);
        menu.Items.Add(refreshMenu);
        menu.Items.Add(new Separator());
        menu.Items.Add(pinItem);
        menu.Items.Add(autoStartItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(hideItem);
        menu.Items.Add(exitItem);

        menu.PlacementTarget = MoreBtn;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private async Task ChangePeriodAsync(string period)
    {
        if (_settings.Period == period) return;
        _settings.Period = period;
        _settingsService.Save(_settings);
        UpdatePeriodTabStyles();
        await RefreshDataAsync(silent: false);
    }

    private void ChangeRefreshInterval(int minutes)
    {
        minutes = Math.Clamp(minutes, 1, 60);
        if (_settings.RefreshIntervalMinutes == minutes) return;
        _settings.RefreshIntervalMinutes = minutes;
        _settingsService.Save(_settings);
        _refreshTimer.Interval = TimeSpan.FromMinutes(minutes);
    }

    public async Task RefreshDataAsync(bool silent = false)
    {
        if (_isLoading || _isSyncing) return;
        _isLoading = true;
        SetSpinning(true);
        if (!silent)
        {
            FooterStatusText.Text = "正在刷新...";
            FooterStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        }

        try
        {
            var payload = await _bridge.FetchAsync(_settings.Period);
            ApplyPayload(payload);
        }
        finally
        {
            _isLoading = false;
            SetSpinning(false);
        }
    }

    public async Task TriggerSyncAsync()
    {
        if (_isSyncing) return;
        _isSyncing = true;
        QuickSyncBtn.IsEnabled = false;
        QuickSyncBtn.Content = "同步中";
        DetailSyncBtn.IsEnabled = false;
        DetailSyncBtn.Content = "同步中...";
        SetSpinning(true);
        FooterStatusText.Text = "正在同步本地用量...";
        FooterStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        try
        {
            var payload = await _bridge.SyncAsync(_settings.Period);
            ApplyPayload(payload);
            if (!string.IsNullOrWhiteSpace(payload.SyncMessage))
            {
                bool isErr = payload.SyncMessage.Contains("失败");
                FooterStatusText.Text = payload.SyncMessage;
                FooterStatusText.SetResourceReference(TextBlock.ForegroundProperty, isErr ? "WarnBrush" : "GoodBrush");
                ShowDetailToast(payload.SyncMessage, isErr);
            }
        }
        finally
        {
            _isSyncing = false;
            QuickSyncBtn.IsEnabled = true;
            QuickSyncBtn.Content = "同步";
            DetailSyncBtn.IsEnabled = true;
            DetailSyncBtn.Content = "立即同步";
            SetSpinning(false);
        }
    }

    public async Task OpenWebBoardAsync()
    {
        FooterStatusText.Text = "正在生成网页链接...";
        FooterStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        var res = await _bridge.GetWebUrlAsync();
        if (res.Ok && !string.IsNullOrWhiteSpace(res.Url))
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = res.Url, UseShellExecute = true });
                FooterStatusText.Text = "已在浏览器打开看板";
                FooterStatusText.SetResourceReference(TextBlock.ForegroundProperty, "GoodBrush");
                ShowDetailToast("已在浏览器打开看板", isError: false);
            }
            catch (Exception ex)
            {
                FooterStatusText.Text = $"打开浏览器失败: {ex.Message}";
                FooterStatusText.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
                ShowDetailToast(FooterStatusText.Text, isError: true);
            }
        }
        else
        {
            var msg = string.IsNullOrWhiteSpace(res.Error) ? "获取网页链接失败" : res.Error;
            FooterStatusText.Text = msg;
            FooterStatusText.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
            ShowDetailToast(msg, isError: true);
        }
    }

    private void ApplyPayload(UsagePayload payload)
    {
        if (!payload.Ok)
        {
            var errMsg = string.IsNullOrWhiteSpace(payload.Error) ? "数据刷新失败" : payload.Error;
            FooterStatusText.Text = _currentPayload is not null ? $"离线 · {errMsg}" : errMsg;
            FooterStatusText.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
            HeaderOnlineDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "WarnBrush");
            if (_currentPayload is null)
            {
                EmptyStateText.Text = errMsg;
                EmptyStateText.Visibility = Visibility.Visible;
            }
            ShowDetailToast(errMsg, isError: true);
            return;
        }

        _currentPayload = payload;
        _lastFetchUtc = DateTime.UtcNow;
        RenderMasterQuota(payload.MasterQuota);
        RenderUnits(payload.Units);

        var clock = UsageFormatters.FormatFetchedClock(payload.FetchedAt);
        var periodLabel = UsageFormatters.FormatPeriodLabel(payload.Period);
        FooterStatusText.Text = $"更新于 {clock} · {periodLabel}";
        FooterStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        if (_isDetailMode && !string.IsNullOrEmpty(_selectedUnitId))
        {
            var refreshedUnit = payload.Units.FirstOrDefault(u => u.Id == _selectedUnitId);
            if (refreshedUnit is not null)
            {
                BindDetailView(refreshedUnit, payload.Period, payload.QuotaResetCountdown);
                ApplyDetailHeader(refreshedUnit);
            }
        }
        else
        {
            ApplyMainHeader();
        }
    }

    private void ApplyMainHeader()
    {
        BackBtn.Visibility = Visibility.Collapsed;
        DetailBadgesPanel.Visibility = Visibility.Collapsed;
        TitleText.MaxWidth = 156;

        if (_currentPayload is not null)
        {
            HeaderOnlineDot.SetResourceReference(
                System.Windows.Shapes.Shape.FillProperty,
                _currentPayload.OverQuotaCount > 0 ? "DangerBrush" : "GoodBrush");
            TitleText.Text = string.IsNullOrWhiteSpace(_currentPayload.BoardTitle) ? "家庭组用量" : _currentPayload.BoardTitle;
            OnlineBadge.Visibility = Visibility.Visible;
            OnlineBadgeText.Text = $"{_currentPayload.OnlineCount}/{_currentPayload.MemberCount}";
        }
        else
        {
            HeaderOnlineDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "GoodBrush");
            TitleText.Text = "家庭组用量";
            OnlineBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void ApplyDetailHeader(QuotaUnitInfo unit)
    {
        BackBtn.Visibility = Visibility.Visible;
        OnlineBadge.Visibility = Visibility.Collapsed;
        TitleText.MaxWidth = 112;
        TitleText.Text = unit.Name;
        HeaderOnlineDot.SetResourceReference(
            System.Windows.Shapes.Shape.FillProperty,
            unit.Online ? "GoodBrush" : "InactiveDotBrush");

        DetailBadgesPanel.Children.Clear();
        if (unit.IsSelf) DetailBadgesPanel.Children.Add(BuildMiniBadge("我", "SelfBadgeBgBrush", "GoodBrush"));
        if (unit.IsGroup) DetailBadgesPanel.Children.Add(BuildMiniBadge("双号", "GroupBadgeBgBrush", "InfoBrush"));
        if (unit.IsMaster && !unit.IsGroup) DetailBadgesPanel.Children.Add(BuildMiniBadge("主号", "TierBadgeBgBrush", "TierBadgeFgBrush"));
        if (unit.QuotaStatus == "over") DetailBadgesPanel.Children.Add(BuildMiniBadge("超额", "DangerBadgeBgBrush", "DangerBrush"));
        DetailBadgesPanel.Visibility = DetailBadgesPanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void EnterDetailMode(QuotaUnitInfo unit)
    {
        if (_currentPayload is null) return;

        int seq = ++_transitionSeq;
        bool wasDetail = _isDetailMode;
        if (!wasDetail) _preDetailTop = Top;

        _isDetailMode = true;
        _selectedUnitId = unit.Id;

        BindDetailView(unit, _currentPayload.Period, _currentPayload.QuotaResetCountdown);
        ApplyDetailHeader(unit);
        DetailToastText.Visibility = Visibility.Collapsed;

        MainViewPanel.BeginAnimation(OpacityProperty, null);
        MainViewTransform.BeginAnimation(TranslateTransform.XProperty, null);
        DetailViewPanel.BeginAnimation(OpacityProperty, null);
        DetailViewTransform.BeginAnimation(TranslateTransform.XProperty, null);

        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };

        if (!wasDetail)
        {
            var mainFadeOut = new DoubleAnimation(MainViewPanel.Opacity, 0, TimeSpan.FromMilliseconds(130)) { EasingFunction = easeOut };
            var mainSlideOut = new DoubleAnimation(0, -16, TimeSpan.FromMilliseconds(130)) { EasingFunction = easeOut };
            mainFadeOut.Completed += (_, _) =>
            {
                if (seq != _transitionSeq || !_isDetailMode) return;
                MainViewPanel.Visibility = Visibility.Collapsed;
                MainViewTransform.X = 0;

                DetailViewPanel.Opacity = 0;
                DetailViewTransform.X = 20;
                DetailViewPanel.Visibility = Visibility.Visible;

                UpdateLayout();
                DesktopWindowHelper.ClampToWorkArea(this);

                DetailViewPanel.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = easeOut });
                DetailViewTransform.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(20, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = easeOut });
            };

            MainViewPanel.BeginAnimation(OpacityProperty, mainFadeOut);
            MainViewTransform.BeginAnimation(TranslateTransform.XProperty, mainSlideOut);
        }
        else
        {
            DetailViewPanel.Opacity = 0;
            DetailViewTransform.X = 16;
            DetailViewPanel.Visibility = Visibility.Visible;
            DetailViewPanel.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190)) { EasingFunction = easeOut });
            DetailViewTransform.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(190)) { EasingFunction = easeOut });
        }

        Activate();
        DesktopWindowHelper.StartOutsideClickWatch(this, OnOutsideClickDetected);

        if ((DateTime.UtcNow - _lastFetchUtc).TotalSeconds >= 15 && !_isLoading && !_isSyncing)
        {
            _ = RefreshDataAsync(silent: true);
        }
    }

    private void ExitDetailMode(bool instant = false)
    {
        DesktopWindowHelper.StopOutsideClickWatch();
        if (!_isDetailMode) return;

        int seq = ++_transitionSeq;
        _isDetailMode = false;
        _selectedUnitId = null;

        ApplyMainHeader();

        MainViewPanel.BeginAnimation(OpacityProperty, null);
        MainViewTransform.BeginAnimation(TranslateTransform.XProperty, null);
        DetailViewPanel.BeginAnimation(OpacityProperty, null);
        DetailViewTransform.BeginAnimation(TranslateTransform.XProperty, null);

        if (instant)
        {
            DetailViewPanel.Visibility = Visibility.Collapsed;
            DetailViewPanel.Opacity = 0;
            DetailViewTransform.X = 20;
            MainViewPanel.Visibility = Visibility.Visible;
            MainViewPanel.Opacity = 1;
            MainViewTransform.X = 0;
            Top = _preDetailTop;
            DesktopWindowHelper.ClampToWorkArea(this);
            return;
        }

        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        var detailFadeOut = new DoubleAnimation(DetailViewPanel.Opacity, 0, TimeSpan.FromMilliseconds(130)) { EasingFunction = easeOut };
        var detailSlideOut = new DoubleAnimation(0, 18, TimeSpan.FromMilliseconds(130)) { EasingFunction = easeOut };
        detailFadeOut.Completed += (_, _) =>
        {
            if (seq != _transitionSeq || _isDetailMode) return;
            DetailViewPanel.Visibility = Visibility.Collapsed;
            DetailViewTransform.X = 20;

            MainViewPanel.Opacity = 0;
            MainViewTransform.X = -14;
            MainViewPanel.Visibility = Visibility.Visible;

            Top = _preDetailTop;
            UpdateLayout();
            DesktopWindowHelper.ClampToWorkArea(this);

            MainViewPanel.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = easeOut });
            MainViewTransform.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(-14, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = easeOut });
        };

        DetailViewPanel.BeginAnimation(OpacityProperty, detailFadeOut);
        DetailViewTransform.BeginAnimation(TranslateTransform.XProperty, detailSlideOut);
    }

    private void OnOutsideClickDetected()
    {
        if (_isDetailMode && !_isContextMenuOpen) ExitDetailMode();
    }

    private void ShowDetailToast(string message, bool isError)
    {
        if (!_isDetailMode || string.IsNullOrWhiteSpace(message))
        {
            DetailToastText.Visibility = Visibility.Collapsed;
            return;
        }
        DetailToastText.Text = message;
        DetailToastText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "WarnBrush" : "GoodBrush");
        DetailToastText.Visibility = Visibility.Visible;
    }

    private void BuildPeriodTabs()
    {
        PeriodTabsGrid.Children.Clear();
        for (int i = 0; i < PeriodOptions.Length; i++)
        {
            var (id, label) = PeriodOptions[i];
            var btn = new Button
            {
                Content = label,
                Tag = id,
                FontSize = 10.2,
                Padding = new Thickness(0, 3.5, 0, 3.5),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                Template = CreateTabTemplate(),
            };
            btn.Click += (_, _) => _ = ChangePeriodAsync(id);
            Grid.SetColumn(btn, i);
            PeriodTabsGrid.Children.Add(btn);
        }
        UpdatePeriodTabStyles();
    }

    private void UpdatePeriodTabStyles()
    {
        foreach (var child in PeriodTabsGrid.Children.OfType<Button>())
        {
            bool active = string.Equals(child.Tag as string, _settings.Period, StringComparison.Ordinal);
            if (active)
            {
                child.SetResourceReference(BackgroundProperty, "TabActiveBgBrush");
                child.SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
                child.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                child.Background = Brushes.Transparent;
                child.SetResourceReference(ForegroundProperty, "TextMutedBrush");
                child.FontWeight = FontWeights.Normal;
            }
        }
    }

    private static ControlTemplate CreateTabTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Button.Background))
        {
            RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent,
        });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding(nameof(Button.Padding))
        {
            RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent,
        });
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        template.VisualTree = border;
        return template;
    }

    private void BindDetailView(QuotaUnitInfo unit, string period, string resetCountdown)
    {
        UpdatePeriodTabStyles();

        var subParts = new List<string>
        {
            unit.IsGroup ? $"在线 {unit.OnlineCount}/{(unit.MemberCount > 0 ? unit.MemberCount : unit.Children.Count)}" : (unit.Online ? "在线" : "离线"),
        };
        if (!string.IsNullOrWhiteSpace(unit.LastSeenText)) subParts.Add($"最后活跃 {unit.LastSeenText}");
        if (!string.IsNullOrWhiteSpace(unit.EmailHint)) subParts.Add(unit.EmailHint);
        DetailSubIdentText.Text = string.Join(" · ", subParts);

        DetailResetCountdownText.Text = string.IsNullOrWhiteSpace(resetCountdown)
            ? $"组内 {unit.SharePct:0.0}%"
            : $"{resetCountdown} 后重置 · 组内 {unit.SharePct:0.0}%";

        FillDetailPoolBox(DetailGeminiPoolBox, "Gemini 周池", unit.Gemini);
        FillDetailPoolBox(DetailClaudePoolBox, "Claude 周池", unit.Claude);

        if (unit.IsGroup && unit.Children.Count > 0)
        {
            DetailChildrenSection.Visibility = Visibility.Visible;
            DetailChildrenListPanel.Children.Clear();
            foreach (var child in unit.Children)
            {
                DetailChildrenListPanel.Children.Add(BuildChildMemberRow(child));
            }
        }
        else
        {
            DetailChildrenSection.Visibility = Visibility.Collapsed;
        }

        DetailMetricTokens.Text = unit.FormattedTokens;
        DetailMetricSteps.Text = $"{unit.Steps:N0}";
        DetailMetricUsd.Text = unit.FormattedUsd;
        DetailMetricCache.Text = $"{unit.CacheHitPct:0.0}%";

        DetailModelsLineText.Text = unit.TopModels.Count > 0
            ? "主力模型：" + string.Join(" · ", unit.TopModels.Select(m => $"{m.Model} {m.SharePct:0.0}%"))
            : $"主力模型：{UsageFormatters.FormatPeriodLabel(period)}暂无消耗记录";

        var srcParts = new List<string>();
        if (unit.DesktopPct > 0) srcParts.Add($"IDE {unit.DesktopPct:0.#}%");
        if (unit.CliPct > 0) srcParts.Add($"CLI {unit.CliPct:0.#}%");
        if (unit.OrcaPct > 0) srcParts.Add($"Orca {unit.OrcaPct:0.#}%");
        if (unit.T3CodePct > 0) srcParts.Add($"T3 Code {unit.T3CodePct:0.#}%");
        if (unit.AcpPct > 0) srcParts.Add($"ACP {unit.AcpPct:0.#}%");
        DetailSourceLineText.Text = srcParts.Count > 0
            ? $"端侧分布：{string.Join(" / ", srcParts)}"
            : "端侧分布：暂无端侧明细";

        if (unit.Devices.Count > 0)
        {
            DetailDevicesLineText.Text = "同步设备：" + string.Join(" · ", unit.Devices.Select(d =>
                string.IsNullOrWhiteSpace(d.UsageThroughText) ? d.Tag : $"{d.Tag} ({d.UsageThroughText})"));
            DetailDevicesLineText.Visibility = Visibility.Visible;
        }
        else
        {
            DetailDevicesLineText.Visibility = Visibility.Collapsed;
        }
    }

    private void FillDetailPoolBox(StackPanel target, string label, PoolUsageInfo pool)
    {
        target.Children.Clear();
        var meta = new Grid { Margin = new Thickness(0, 0, 0, 3) };
        meta.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        meta.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new TextBlock { Text = label, FontSize = 10.2 };
        left.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");

        var colorKey = ResolveConsumedBrushKey(pool.Status);
        var right = new TextBlock
        {
            Text = pool.Available ? pool.Text : "暂无观测",
            FontSize = 10.2,
            FontWeight = FontWeights.SemiBold,
        };
        right.SetResourceReference(TextBlock.ForegroundProperty, pool.Status == "over" ? colorKey : "TextPrimaryBrush");

        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        meta.Children.Add(left);
        meta.Children.Add(right);
        target.Children.Add(meta);
        target.Children.Add(BuildProgressBar(pool.Available ? pool.ProgressPct : 0, 6, colorKey));
    }

    private Border BuildChildMemberRow(ChildMemberInfo child)
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 5.5, 8, 5.5),
            Margin = new Thickness(0, 0, 0, 4.5),
        };
        border.SetResourceReference(Border.BackgroundProperty, "ChildRowBgBrush");

        var stack = new StackPanel();
        var top = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var nameWrap = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 5,
            Height = 5,
            Margin = new Thickness(0, 0, 4.5, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, child.Online ? "GoodBrush" : "InactiveDotBrush");
        nameWrap.Children.Add(dot);

        var nameBlock = new TextBlock
        {
            Text = child.Name,
            FontSize = 10.2,
            FontWeight = child.IsSelf ? FontWeights.SemiBold : FontWeights.Normal,
            MaxWidth = 112,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        nameBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        nameWrap.Children.Add(nameBlock);
        if (child.IsSelf) nameWrap.Children.Add(BuildMiniBadge("我", "SelfBadgeBgBrush", "GoodBrush"));
        Grid.SetColumn(nameWrap, 0);

        var contrib = new TextBlock
        {
            Text = $"G {child.GeminiPct:0.0}% · C {child.ClaudePct:0.0}%",
            FontSize = 9.6,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        contrib.SetResourceReference(TextBlock.ForegroundProperty, "InfoBrush");
        Grid.SetColumn(contrib, 1);

        top.Children.Add(nameWrap);
        top.Children.Add(contrib);
        stack.Children.Add(top);

        var detailBits = new List<string>
        {
            $"{child.FormattedTokens} tok",
            $"{child.Steps} 轮",
            child.FormattedUsd,
        };
        if (!string.IsNullOrWhiteSpace(child.TopModel)) detailBits.Add(child.TopModel);
        var detailBlock = new TextBlock
        {
            Text = string.Join(" · ", detailBits),
            FontSize = 9.2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        detailBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        stack.Children.Add(detailBlock);

        border.Child = stack;
        return border;
    }

    private void RenderMasterQuota(MasterQuotaInfo mq)
    {
        if (!mq.Configured)
        {
            MasterSlotsGrid.Visibility = Visibility.Collapsed;
            TierBadge.Visibility = Visibility.Collapsed;
            MasterUnconfiguredText.Visibility = Visibility.Visible;
            return;
        }

        MasterUnconfiguredText.Visibility = Visibility.Collapsed;
        MasterSlotsGrid.Visibility = Visibility.Visible;

        if (!string.IsNullOrWhiteSpace(mq.PlanTier))
        {
            TierBadge.Visibility = Visibility.Visible;
            TierBadgeText.Text = mq.PlanTier;
        }
        else
        {
            TierBadge.Visibility = Visibility.Collapsed;
        }

        FillMasterSlot(SlotG5, "Gemini 5h", mq.Gemini.FiveHourPct, mq.Gemini.FiveHourCountdown);
        FillMasterSlot(SlotGw, "Gemini 周", mq.Gemini.WeeklyPct, mq.Gemini.WeeklyCountdown);
        FillMasterSlot(SlotC5, "Claude 5h", mq.ThirdParty.FiveHourPct, mq.ThirdParty.FiveHourCountdown);
        FillMasterSlot(SlotCw, "Claude 周", mq.ThirdParty.WeeklyPct, mq.ThirdParty.WeeklyCountdown);
    }

    private void FillMasterSlot(StackPanel target, string label, double? pct, string countdown)
    {
        target.Children.Clear();

        var meta = new Grid { Margin = new Thickness(0, 0, 0, 3) };
        meta.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        meta.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftText = string.IsNullOrWhiteSpace(countdown) ? label : $"{label} · {countdown}";
        var left = new TextBlock
        {
            Text = leftText,
            FontSize = 9.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        left.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        Grid.SetColumn(left, 0);

        string colorKey = pct.HasValue ? ResolveRemainingBrushKey(pct.Value) : "TextMutedBrush";
        var right = new TextBlock
        {
            Text = pct.HasValue ? $"{pct.Value:0.#}%" : "—",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        right.SetResourceReference(TextBlock.ForegroundProperty, colorKey);
        Grid.SetColumn(right, 1);

        meta.Children.Add(left);
        meta.Children.Add(right);
        target.Children.Add(meta);

        double ratio = pct.HasValue ? Math.Clamp(pct.Value, 0, 100) : 0;
        target.Children.Add(BuildProgressBar(ratio, 5, colorKey));
    }

    private void RenderUnits(List<QuotaUnitInfo> units)
    {
        UnitsPanel.Children.Clear();

        if (units.Count == 0)
        {
            EmptyStateText.Text = "暂无成员用量记录";
            EmptyStateText.Visibility = Visibility.Visible;
            return;
        }
        EmptyStateText.Visibility = Visibility.Collapsed;

        foreach (var unit in units)
        {
            UnitsPanel.Children.Add(BuildUnitRow(unit));
        }
    }

    private Border BuildUnitRow(QuotaUnitInfo unit)
    {
        bool isOver = unit.QuotaStatus == "over";
        string bgKey = isOver ? "OverHighlightBrush" : unit.IsSelf ? "SelfHighlightBrush" : "SubtleSurfaceBrush";
        string borderKey = isOver ? "OverBorderBrush" : unit.IsSelf ? "SelfBorderBrush" : "SubtleBorderBrush";

        var card = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 6.5, 8, 6.5),
            Margin = new Thickness(0, 0, 0, 5),
            Cursor = Cursors.Hand,
            Tag = unit,
        };
        card.SetResourceReference(Border.BackgroundProperty, bgKey);
        card.SetResourceReference(Border.BorderBrushProperty, borderKey);

        var stack = new StackPanel();
        var topRow = new Grid { Margin = new Thickness(0, 0, 0, 4.5) };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 5.5,
            Height = 5.5,
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, unit.Online ? "GoodBrush" : "InactiveDotBrush");
        leftPanel.Children.Add(dot);

        var nameBlock = new TextBlock
        {
            Text = unit.Name,
            FontSize = 11.2,
            FontWeight = unit.IsSelf ? FontWeights.SemiBold : FontWeights.Normal,
            MaxWidth = unit.IsGroup ? 116 : 144,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        nameBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        leftPanel.Children.Add(nameBlock);

        if (unit.IsSelf) leftPanel.Children.Add(BuildMiniBadge("我", "SelfBadgeBgBrush", "GoodBrush"));
        if (unit.IsGroup) leftPanel.Children.Add(BuildMiniBadge("双号", "GroupBadgeBgBrush", "InfoBrush"));
        if (isOver) leftPanel.Children.Add(BuildMiniBadge("超额", "DangerBadgeBgBrush", "DangerBrush"));
        Grid.SetColumn(leftPanel, 0);

        var rightText = new TextBlock
        {
            Text = unit.OverSummaryText,
            FontSize = 9.5,
            FontWeight = unit.OverPct > 0 ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        rightText.SetResourceReference(TextBlock.ForegroundProperty, unit.OverPct > 0 ? "DangerBrush" : "TextMutedBrush");
        Grid.SetColumn(rightText, 1);

        topRow.Children.Add(leftPanel);
        topRow.Children.Add(rightText);
        stack.Children.Add(topRow);

        var bars = new Grid();
        bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var gBar = BuildCompactPoolBar("Gemini", unit.Gemini);
        Grid.SetColumn(gBar, 0);
        var cBar = BuildCompactPoolBar("Claude", unit.Claude);
        Grid.SetColumn(cBar, 2);

        bars.Children.Add(gBar);
        bars.Children.Add(cBar);
        stack.Children.Add(bars);
        card.Child = stack;

        card.MouseEnter += (_, _) => card.SetResourceReference(Border.BackgroundProperty, "SubtleHoverBrush");
        card.MouseLeave += (_, _) => card.SetResourceReference(Border.BackgroundProperty, bgKey);
        card.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            EnterDetailMode(unit);
        };

        return card;
    }

    private static StackPanel BuildCompactPoolBar(string label, PoolUsageInfo pool)
    {
        var panel = new StackPanel
        {
            ToolTip = $"{label} 周池：{(pool.Available ? pool.Text : "暂无观测")}",
        };
        var meta = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        meta.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        meta.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var lTb = new TextBlock { Text = label, FontSize = 9.2 };
        lTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        Grid.SetColumn(lTb, 0);

        string colorKey = ResolveConsumedBrushKey(pool.Status);
        var rTb = new TextBlock
        {
            Text = pool.Available ? $"{pool.UsedPct:0.0}%" : "—",
            FontSize = 9.2,
            FontWeight = FontWeights.SemiBold,
        };
        rTb.SetResourceReference(
            TextBlock.ForegroundProperty,
            pool.Available ? (pool.Status == "ok" ? "TextSecondaryBrush" : colorKey) : "TextMutedBrush");
        Grid.SetColumn(rTb, 1);

        meta.Children.Add(lTb);
        meta.Children.Add(rTb);
        panel.Children.Add(meta);
        panel.Children.Add(BuildProgressBar(pool.Available ? pool.ProgressPct : 0, 4.5, colorKey));
        return panel;
    }

    private static Border BuildMiniBadge(string text, string bgKey, string fgKey)
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(3.5),
            Padding = new Thickness(3.5, 0.5, 3.5, 0.5),
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        border.SetResourceReference(Border.BackgroundProperty, bgKey);
        var tb = new TextBlock
        {
            Text = text,
            FontSize = 9,
            FontWeight = FontWeights.SemiBold,
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        border.Child = tb;
        return border;
    }

    private static Border BuildProgressBar(double percent, double height, string fillBrushKey)
    {
        var track = new Border
        {
            Height = height,
            CornerRadius = new CornerRadius(height / 2.0),
            ClipToBounds = true,
        };
        track.SetResourceReference(Border.BackgroundProperty, "TrackBrush");

        var fillGrid = new Grid();
        fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Clamp(percent, 0, 100), GridUnitType.Star) });
        fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, 100 - Math.Clamp(percent, 0, 100)), GridUnitType.Star) });

        if (percent > 0)
        {
            var fill = new Border
            {
                CornerRadius = new CornerRadius(height / 2.0),
            };
            fill.SetResourceReference(Border.BackgroundProperty, fillBrushKey);
            Grid.SetColumn(fill, 0);
            fillGrid.Children.Add(fill);
        }

        track.Child = fillGrid;
        return track;
    }

    private static string ResolveRemainingBrushKey(double remainingPct)
    {
        if (remainingPct >= 50) return "InfoBrush";
        if (remainingPct >= 20) return "WarnBrush";
        return "DangerBrush";
    }

    private static string ResolveConsumedBrushKey(string status) => status switch
    {
        "over" => "DangerBrush",
        "warn" => "WarnBrush",
        _ => "GoodBrush",
    };

    private void SetSpinning(bool spinning)
    {
        if (spinning)
        {
            var anim = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9))
            {
                RepeatBehavior = RepeatBehavior.Forever,
            };
            RefreshRotate.BeginAnimation(RotateTransform.AngleProperty, anim);
            RefreshBtn.IsEnabled = false;
        }
        else
        {
            RefreshRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            RefreshRotate.Angle = 0;
            RefreshBtn.IsEnabled = true;
        }
    }
}
