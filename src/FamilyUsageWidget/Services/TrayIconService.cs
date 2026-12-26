using System.Runtime.InteropServices;
using WidgetShared;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace FamilyUsageWidget.Services;

/// <summary>
/// 原生 Windows 系统托盘图标与右键菜单。
/// 全项目唯一引用 System.Windows.Forms / System.Drawing 的文件，用别名彻底隔离 WPF 类型冲突。
/// </summary>
public sealed class TrayIconService : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ToolStripMenuItem _pinItem;
    private readonly Forms.ToolStripMenuItem _autoStartItem;
    private readonly Forms.ToolStripMenuItem _themeGlassItem;
    private readonly Forms.ToolStripMenuItem _themeLightItem;
    private readonly Forms.ToolStripMenuItem _themeDarkItem;
    private readonly Drawing.Icon _icon;
    private bool _disposed;

    public event Action? ToggleVisibilityRequested;
    public event Action<bool>? TogglePinTopRequested;
    public event Action? RefreshRequested;
    public event Action? SyncRequested;
    public event Action? OpenWebRequested;
    public event Action<WidgetTheme>? ThemeChangedRequested;
    public event Action<bool>? ToggleAutoStartRequested;
    public event Action? ExitRequested;

    public TrayIconService(bool initialPinTop, WidgetTheme initialTheme, bool initialAutoStart)
    {
        _icon = CreateWidgetIcon();

        var menu = new Forms.ContextMenuStrip();
        var showHideItem = new Forms.ToolStripMenuItem("显示 / 隐藏卡片");
        showHideItem.Click += (_, _) => ToggleVisibilityRequested?.Invoke();

        _pinItem = new Forms.ToolStripMenuItem("置顶悬浮")
        {
            CheckOnClick = false,
            Checked = initialPinTop,
        };
        _pinItem.Click += (_, _) => TogglePinTopRequested?.Invoke(!_pinItem.Checked);

        var refreshItem = new Forms.ToolStripMenuItem("立即刷新");
        refreshItem.Click += (_, _) => RefreshRequested?.Invoke();

        var syncItem = new Forms.ToolStripMenuItem("立即同步本地用量");
        syncItem.Click += (_, _) => SyncRequested?.Invoke();

        var openWebItem = new Forms.ToolStripMenuItem("打开网页看板");
        openWebItem.Click += (_, _) => OpenWebRequested?.Invoke();

        var themeMenu = new Forms.ToolStripMenuItem("主题");
        _themeGlassItem = new Forms.ToolStripMenuItem("透明（液态玻璃）");
        _themeLightItem = new Forms.ToolStripMenuItem("白天");
        _themeDarkItem = new Forms.ToolStripMenuItem("黑夜");
        _themeGlassItem.Click += (_, _) => ThemeChangedRequested?.Invoke(WidgetTheme.Transparent);
        _themeLightItem.Click += (_, _) => ThemeChangedRequested?.Invoke(WidgetTheme.Light);
        _themeDarkItem.Click += (_, _) => ThemeChangedRequested?.Invoke(WidgetTheme.Dark);
        themeMenu.DropDownItems.AddRange([_themeGlassItem, _themeLightItem, _themeDarkItem]);

        _autoStartItem = new Forms.ToolStripMenuItem("开机自动启动")
        {
            CheckOnClick = false,
            Checked = initialAutoStart,
        };
        _autoStartItem.Click += (_, _) => ToggleAutoStartRequested?.Invoke(!_autoStartItem.Checked);

        var exitItem = new Forms.ToolStripMenuItem("退出");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(showHideItem);
        menu.Items.Add(_pinItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(refreshItem);
        menu.Items.Add(syncItem);
        menu.Items.Add(openWebItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(themeMenu);
        menu.Items.Add(_autoStartItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        UpdateThemeChecks(initialTheme);

        _notifyIcon = new Forms.NotifyIcon
        {
            Text = "Antigravity 家庭组用量",
            Icon = _icon,
            ContextMenuStrip = menu,
            Visible = true,
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                ToggleVisibilityRequested?.Invoke();
            }
        };
    }

    public void UpdatePinState(bool isPinnedTop)
    {
        if (_disposed) return;
        _pinItem.Checked = isPinnedTop;
    }

    public void UpdateAutoStartState(bool enabled)
    {
        if (_disposed) return;
        _autoStartItem.Checked = enabled;
    }

    public void UpdateThemeChecks(WidgetTheme theme)
    {
        if (_disposed) return;
        _themeGlassItem.Checked = theme == WidgetTheme.Transparent;
        _themeLightItem.Checked = theme == WidgetTheme.Light;
        _themeDarkItem.Checked = theme == WidgetTheme.Dark;
    }

    private static Drawing.Icon CreateWidgetIcon()
    {
        using var bmp = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);

            using var bgBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(245, 22, 25, 34));
            using var borderPen = new Drawing.Pen(Drawing.Color.FromArgb(140, 148, 163, 184), 1.5f);
            using var path = BuildRoundedRect(new Drawing.RectangleF(2, 2, 28, 28), 7);
            g.FillPath(bgBrush, path);
            g.DrawPath(borderPen, path);

            DrawBar(g, 7, 9, 18, 3.5f, 0.72f, Drawing.Color.FromArgb(255, 56, 189, 248));
            DrawBar(g, 7, 15, 18, 3.5f, 0.45f, Drawing.Color.FromArgb(255, 52, 211, 153));
            DrawBar(g, 7, 21, 18, 3.5f, 0.88f, Drawing.Color.FromArgb(255, 251, 191, 36));
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static void DrawBar(Drawing.Graphics g, float x, float y, float w, float h, float ratio, Drawing.Color color)
    {
        using var trackBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(65, 255, 255, 255));
        using var trackPath = BuildRoundedRect(new Drawing.RectangleF(x, y, w, h), h / 2f);
        g.FillPath(trackBrush, trackPath);

        using var fillBrush = new Drawing.SolidBrush(color);
        using var fillPath = BuildRoundedRect(new Drawing.RectangleF(x, y, w * ratio, h), h / 2f);
        g.FillPath(fillBrush, fillPath);
    }

    private static Drawing.Drawing2D.GraphicsPath BuildRoundedRect(Drawing.RectangleF rect, float radius)
    {
        var path = new Drawing.Drawing2D.GraphicsPath();
        float d = radius * 2f;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _icon.Dispose();
    }
}
