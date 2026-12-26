using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace WidgetShared;

/// <summary>
/// 窗口层级与桌面贴合辅助（事件驱动、零轮询、防 Win+D 被桌面 WorkerW 覆盖）。
/// 贴桌面模式绝不使用 HWND_BOTTOM 或跨进程 GWLP_HWNDPARENT，而是紧贴含 SHELLDLL_DefView 的桌面窗口正上方。
/// </summary>
public static class DesktopWindowHelper
{
    private const int GWL_EXSTYLE = -20;
    private const int GWLP_HWNDPARENT = -8;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    private const uint GW_HWNDNEXT = 2;
    private const uint GW_HWNDPREV = 3;

    private const int SW_SHOWNOACTIVATE = 4;

    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const int WM_SYSCOMMAND = 0x0112;
    private const int SC_MINIMIZE = 0xF020;

    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_MBUTTONDOWN = 0x0207;

    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
    private const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;

    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);

    private static readonly Dictionary<IntPtr, bool> PinStates = [];
    private static readonly Dictionary<IntPtr, WeakReference<Window>> TrackedWindows = [];
    private static readonly HashSet<IntPtr> HookedWindows = [];

    private static readonly uint CurrentProcessId = (uint)Environment.ProcessId;

    // 静态持有委托引用，防止被 GC 回收导致非托管回调崩溃。
    private static readonly WinEventDelegate ForegroundCallback = OnWinEvent;
    private static readonly WinEventDelegate MinimizeCallback = OnWinEvent;
    private static readonly LowLevelMouseProc MouseHookCallback = OnLowLevelMouseEvent;

    private static IntPtr _foregroundEventHook = IntPtr.Zero;
    private static IntPtr _minimizeEventHook = IntPtr.Zero;
    private static IntPtr _mouseHook = IntPtr.Zero;
    private static WeakReference<Window>? _outsideWatchWindow;
    private static IntPtr _outsideWatchHwnd = IntPtr.Zero;
    private static Action? _outsideClickHandler;
    private static bool _isAdjustingZOrder;

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(
        IntPtr hwndParent,
        IntPtr hwndChildAfter,
        string lpszClass,
        string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    /// <summary>
    /// 按需启动全局外部鼠标点击监听（仅在详情态挂载，返回主视图立即卸载）。
    /// </summary>
    public static void StartOutsideClickWatch(Window window, Action onOutsideClick)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        _outsideWatchWindow = new WeakReference<Window>(window);
        _outsideWatchHwnd = hwnd;
        _outsideClickHandler = onOutsideClick;

        if (_mouseHook == IntPtr.Zero)
        {
            _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, MouseHookCallback, GetModuleHandle(null), 0);
        }
    }

    /// <summary>
    /// 卸载全局外部鼠标点击监听，恢复平时零开销。
    /// </summary>
    public static void StopOutsideClickWatch()
    {
        _outsideWatchWindow = null;
        _outsideWatchHwnd = IntPtr.Zero;
        _outsideClickHandler = null;

        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
    }

    private static IntPtr OnLowLevelMouseEvent(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && lParam != IntPtr.Zero)
        {
            int msg = wParam.ToInt32();
            if (msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN)
            {
                var hwnd = _outsideWatchHwnd;
                var handler = _outsideClickHandler;
                if (hwnd != IntPtr.Zero
                    && handler is not null
                    && _outsideWatchWindow is not null
                    && _outsideWatchWindow.TryGetTarget(out var win))
                {
                    var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    if (GetWindowRect(hwnd, out var rect))
                    {
                        bool inside = info.pt.x >= rect.left
                            && info.pt.x <= rect.right
                            && info.pt.y >= rect.top
                            && info.pt.y <= rect.bottom;
                        if (!inside)
                        {
                            win.Dispatcher.BeginInvoke(DispatcherPriority.Normal, handler);
                        }
                    }
                }
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    /// <summary>
    /// 添加 WS_EX_TOOLWINDOW，防止小组件出现在任务栏与 Alt+Tab 列表中，并天然豁免 Win+D 最小化。
    /// </summary>
    public static void ApplyToolWindowStyle(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW);
    }

    /// <summary>
    /// 在“贴桌面”与“置顶悬浮”模式之间安全切换。
    /// </summary>
    public static void SetDesktopMode(Window window, bool pinTop)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        PinStates[hwnd] = pinTop;
        TrackedWindows[hwnd] = new WeakReference<Window>(window);
        EnsureHook(hwnd);
        EnsureWinEventHooks();

        // 统一清空跨进程 Owner 指针，避免 Win10 桌面抬升冲突或无法置顶。
        SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, IntPtr.Zero);

        if (pinTop)
        {
            _isAdjustingZOrder = true;
            try
            {
                window.Topmost = true;
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
            finally
            {
                _isAdjustingZOrder = false;
            }
        }
        else
        {
            _isAdjustingZOrder = true;
            try
            {
                window.Topmost = false;
                SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            finally
            {
                _isAdjustingZOrder = false;
            }
            EnsureDesktopZOrder(hwnd);
        }
    }

    /// <summary>
    /// 窗口退出时释放钩子与跟踪引用。
    /// </summary>
    public static void Cleanup(Window window)
    {
        StopOutsideClickWatch();
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
        {
            PinStates.Remove(hwnd);
            TrackedWindows.Remove(hwnd);
            if (HookedWindows.Remove(hwnd))
            {
                var source = HwndSource.FromHwnd(hwnd);
                source?.RemoveHook(WndProcHook);
            }
        }

        if (TrackedWindows.Count == 0)
        {
            if (_foregroundEventHook != IntPtr.Zero)
            {
                UnhookWinEvent(_foregroundEventHook);
                _foregroundEventHook = IntPtr.Zero;
            }
            if (_minimizeEventHook != IntPtr.Zero)
            {
                UnhookWinEvent(_minimizeEventHook);
                _minimizeEventHook = IntPtr.Zero;
            }
        }
    }

    private static void EnsureWinEventHooks()
    {
        if (_foregroundEventHook == IntPtr.Zero)
        {
            _foregroundEventHook = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND,
                EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                ForegroundCallback,
                0,
                0,
                WINEVENT_OUTOFCONTEXT);
        }
        if (_minimizeEventHook == IntPtr.Zero)
        {
            _minimizeEventHook = SetWinEventHook(
                EVENT_SYSTEM_MINIMIZESTART,
                EVENT_SYSTEM_MINIMIZEEND,
                IntPtr.Zero,
                MinimizeCallback,
                0,
                0,
                WINEVENT_OUTOFCONTEXT);
        }
    }

    private static void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (TrackedWindows.Count == 0) return;

        bool isDesktopRelated = eventType == EVENT_SYSTEM_MINIMIZESTART
            || IsDesktopClass(hwnd)
            || string.Equals(GetWindowClassName(hwnd), "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase);

        foreach (var kv in TrackedWindows.ToArray())
        {
            var widgetHwnd = kv.Key;
            if (!kv.Value.TryGetTarget(out var win))
            {
                TrackedWindows.Remove(widgetHwnd);
                PinStates.Remove(widgetHwnd);
                continue;
            }

            if (PinStates.TryGetValue(widgetHwnd, out var pinTop) && pinTop) continue;

            win.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                if (!win.IsVisible) return;
                EnsureDesktopZOrder(widgetHwnd);
                if (isDesktopRelated)
                {
                    ScheduleRecheck(win, widgetHwnd, 60);
                    ScheduleRecheck(win, widgetHwnd, 180);
                }
            });
        }
    }

    private static void ScheduleRecheck(Window win, IntPtr hwnd, int delayMs)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, win.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(delayMs),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!win.IsVisible) return;
            if (PinStates.TryGetValue(hwnd, out var pinTop) && pinTop) return;
            EnsureDesktopZOrder(hwnd);
        };
        timer.Start();
    }

    private static void EnsureDesktopZOrder(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || _isAdjustingZOrder) return;
        if (PinStates.TryGetValue(hwnd, out var pinTop) && pinTop) return;
        if (!IsWindowVisible(hwnd) && !IsIconic(hwnd)) return;

        var desktopHost = FindDesktopShellHost();
        if (IsDesktopForeground() || (desktopHost != IntPtr.Zero && IsWindowBelow(hwnd, desktopHost)))
        {
            BringAboveDesktop(hwnd);
            return;
        }

        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero)
        {
            GetWindowThreadProcessId(fg, out uint fgPid);
            if (fgPid != CurrentProcessId && !IsDesktopClass(fg))
            {
                PlaceJustAboveDesktop(hwnd, desktopHost);
            }
        }
    }

    private static void BringAboveDesktop(IntPtr hwnd)
    {
        _isAdjustingZOrder = true;
        try
        {
            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, SW_SHOWNOACTIVATE);
            }
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
        finally
        {
            _isAdjustingZOrder = false;
        }
    }

    private static void PlaceJustAboveDesktop(IntPtr hwnd, IntPtr desktopHost)
    {
        if (desktopHost == IntPtr.Zero) return;
        var insertAfter = GetInsertAfterJustAboveDesktop(hwnd, desktopHost);

        _isAdjustingZOrder = true;
        try
        {
            SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        finally
        {
            _isAdjustingZOrder = false;
        }
    }

    private static IntPtr GetInsertAfterJustAboveDesktop(IntPtr hwnd, IntPtr desktopHost)
    {
        var cur = GetWindow(desktopHost, GW_HWNDPREV);
        int guard = 0;
        while (cur != IntPtr.Zero && guard < 1024)
        {
            if (cur != hwnd)
            {
                return cur;
            }
            cur = GetWindow(cur, GW_HWNDPREV);
            guard++;
        }
        return HWND_TOP;
    }

    private static bool IsWindowBelow(IntPtr hwnd, IntPtr desktopHost)
    {
        var cur = GetWindow(desktopHost, GW_HWNDNEXT);
        int guard = 0;
        while (cur != IntPtr.Zero && guard < 1024)
        {
            if (cur == hwnd) return true;
            cur = GetWindow(cur, GW_HWNDNEXT);
            guard++;
        }
        return false;
    }

    private static bool IsDesktopForeground()
    {
        var fg = GetForegroundWindow();
        return fg != IntPtr.Zero && IsDesktopClass(fg);
    }

    private static bool IsDesktopClass(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        var cls = GetWindowClassName(hwnd);
        return cls is "Progman" or "WorkerW" or "SHELLDLL_DefView" or "SysListView32";
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return string.Empty;
        var sb = new StringBuilder(64);
        int len = GetClassName(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    private static IntPtr FindDesktopShellHost()
    {
        var progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
        {
            var defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                return progman;
            }
        }

        IntPtr foundHost = IntPtr.Zero;
        EnumWindows((topHwnd, _) =>
        {
            var defView = FindWindowEx(topHwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                foundHost = topHwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        return foundHost != IntPtr.Zero ? foundHost : progman;
    }

    private static void EnsureHook(IntPtr hwnd)
    {
        if (!HookedWindows.Add(hwnd)) return;
        var source = HwndSource.FromHwnd(hwnd);
        source?.AddHook(WndProcHook);
    }

    private static IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        bool pinTop = PinStates.TryGetValue(hwnd, out var val) && val;
        if (!pinTop && !_isAdjustingZOrder)
        {
            if (msg == WM_SYSCOMMAND && (wParam.ToInt64() & 0xFFF0) == SC_MINIMIZE)
            {
                handled = true;
            }
            else if (msg == WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero)
            {
                var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                if ((pos.flags & SWP_NOZORDER) == 0)
                {
                    var desktopHost = FindDesktopShellHost();
                    if (desktopHost != IntPtr.Zero
                        && !IsDesktopForeground()
                        && !IsWindowBelow(hwnd, desktopHost))
                    {
                        pos.hwndInsertAfter = GetInsertAfterJustAboveDesktop(hwnd, desktopHost);
                        Marshal.StructureToPtr(pos, lParam, fDeleteOld: false);
                    }
                }
            }
        }
        return IntPtr.Zero;
    }

    private static void SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
    {
        if (IntPtr.Size == 8)
        {
            SetWindowLongPtr64(hWnd, nIndex, dwNewLong);
        }
        else
        {
            SetWindowLong(hWnd, nIndex, dwNewLong.ToInt32());
        }
    }

    public static void ClampToWorkArea(Window window)
    {
        double width = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
        double height = window.ActualHeight > 0 ? window.ActualHeight : 320;
        var workArea = SystemParameters.WorkArea;

        double vx = SystemParameters.VirtualScreenLeft;
        double vy = SystemParameters.VirtualScreenTop;
        double vw = SystemParameters.VirtualScreenWidth;
        double vh = SystemParameters.VirtualScreenHeight;

        double left = window.Left;
        double top = window.Top;

        bool outOfBounds = double.IsNaN(left) || double.IsNaN(top)
            || left + width < vx + 40
            || left > vx + vw - 40
            || top + 40 < vy
            || top > vy + vh - 40;

        if (outOfBounds)
        {
            window.Left = workArea.Right - width - 20;
            window.Top = workArea.Top + 28;
            return;
        }

        if (double.IsNaN(width) || width <= 0) return;
        window.Left = Math.Clamp(left, vx, Math.Max(vx, vx + vw - width));
        window.Top = Math.Clamp(top, vy, Math.Max(vy, vy + vh - Math.Min(height, vh)));
    }
}
