using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Point = System.Windows.Point;

namespace WidgetShared;

public enum WidgetTheme
{
    Transparent,
    Light,
    Dark,
}

/// <summary>
/// 两张桌面卡片共用的三套主题引擎（透明-苹果液态玻璃 / 白天 / 黑夜）。
/// 通过更新 Application.Resources 中的 DynamicResource 键实现零闪烁实时切换。
/// </summary>
public static class ThemeManager
{
    public static WidgetTheme Parse(string? key) => (key ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "transparent" or "glass" or "liquid" => WidgetTheme.Transparent,
        "light" or "day" => WidgetTheme.Light,
        _ => WidgetTheme.Dark,
    };

    public static string ToKey(WidgetTheme theme) => theme switch
    {
        WidgetTheme.Transparent => "transparent",
        WidgetTheme.Light => "light",
        _ => "dark",
    };

    public static string ToDisplayName(WidgetTheme theme) => theme switch
    {
        WidgetTheme.Transparent => "透明（液态玻璃）",
        WidgetTheme.Light => "白天",
        _ => "黑夜",
    };

    public static void ApplyTheme(ResourceDictionary resources, WidgetTheme theme)
    {
        switch (theme)
        {
            case WidgetTheme.Transparent:
                ApplyLiquidGlassTheme(resources);
                break;
            case WidgetTheme.Light:
                ApplyLightTheme(resources);
                break;
            default:
                ApplyDarkTheme(resources);
                break;
        }
    }

    private static void ApplyLiquidGlassTheme(ResourceDictionary r)
    {
        // 主卡片：苹果液态玻璃质感，兼顾通透光影与扎实高可读性（60%–71% 不透明度）。
        r["CardSurfaceBrush"] = CreateLinear(
            new Point(0, 0),
            new Point(1, 1),
            (0.0, "#B4151E30"),
            (0.5, "#980F1726"),
            (1.0, "#AE141D2E"));

        // 苹果液态玻璃标志性的对角镜面高光折射边框。
        r["CardBorderBrush"] = CreateLinear(
            new Point(0, 0),
            new Point(1, 1),
            (0.0, "#D0FFFFFF"),
            (0.28, "#42FFFFFF"),
            (0.65, "#2893C5FD"),
            (1.0, "#90FFFFFF"));

        // 弧面高光反光层（叠加于圆角卡片内部，不拦截鼠标事件）。
        r["GlassSheenBrush"] = CreateLinear(
            new Point(0.5, 0),
            new Point(0.5, 1),
            (0.0, "#38FFFFFF"),
            (0.22, "#12FFFFFF"),
            (0.48, "#00FFFFFF"),
            (0.86, "#00FFFFFF"),
            (1.0, "#1AFFFFFF"));
        r["GlassInnerRimBrush"] = Solid("#30FFFFFF");
        r["GlassSheenVisibility"] = Visibility.Visible;
        r["CardShadowOpacity"] = 0.36;

        // 内层胶囊面板：冰晶半透渐变 + 细白亮边。
        r["SubtleSurfaceBrush"] = CreateLinear(
            new Point(0, 0),
            new Point(0, 1),
            (0.0, "#2CFFFFFF"),
            (1.0, "#18FFFFFF"));
        r["SubtleBorderBrush"] = Solid("#42FFFFFF");
        r["SubtleHoverBrush"] = Solid("#36FFFFFF");
        r["SelfHighlightBrush"] = CreateLinear(
            new Point(0, 0),
            new Point(1, 1),
            (0.0, "#3638BDF8"),
            (1.0, "#1C38BDF8"));
        r["SelfBorderBrush"] = Solid("#787DD3FC");
        r["OverHighlightBrush"] = Solid("#2EF87171");
        r["OverBorderBrush"] = Solid("#78FCA5A5");
        r["ChildRowBgBrush"] = Solid("#20FFFFFF");

        r["DividerBrush"] = Solid("#2EFFFFFF");
        r["TrackBrush"] = Solid("#36FFFFFF");

        r["TextPrimaryBrush"] = Solid("#FFFFFF");
        r["TextSecondaryBrush"] = Solid("#E2ECFA");
        r["TextMutedBrush"] = Solid("#B6C7E0");

        r["GoodBrush"] = Solid("#4ADE80");
        r["InfoBrush"] = Solid("#5CD1FF");
        r["WarnBrush"] = Solid("#FCD34D");
        r["DangerBrush"] = Solid("#FB7185");

        r["GroupBadgeBgBrush"] = Solid("#3A5CD1FF");
        r["SelfBadgeBgBrush"] = Solid("#3A4ADE80");
        r["WarnBadgeBgBrush"] = Solid("#36FCD34D");
        r["DangerBadgeBgBrush"] = Solid("#3CFB7185");
        r["TierBadgeBgBrush"] = Solid("#3CA78BFA");
        r["TierBadgeFgBrush"] = Solid("#EDE9FE");

        r["IconHoverBrush"] = Solid("#2EFFFFFF");
        r["IconPressedBrush"] = Solid("#42FFFFFF");
        r["PinActiveBgBrush"] = Solid("#3C5CD1FF");
        r["TabActiveBgBrush"] = Solid("#4A5CD1FF");
        r["InactiveDotBrush"] = Solid("#90DCE7F7");

        r["ActionBgBrush"] = Solid("#28FFFFFF");
        r["ActionBorderBrush"] = Solid("#48FFFFFF");
        r["ActionHoverBrush"] = Solid("#3CFFFFFF");
        r["PrimaryActionBgBrush"] = Solid("#4238BDF8");
        r["PrimaryActionBorderBrush"] = Solid("#887DD3FC");
        r["PrimaryActionFgBrush"] = Solid("#F0F9FF");

        r["MenuSurfaceBrush"] = Solid("#D8182236");
        r["MenuBorderBrush"] = Solid("#52FFFFFF");
        r["MenuHoverBrush"] = Solid("#2EFFFFFF");
        r["InputBgBrush"] = Solid("#2AFFFFFF");
        r["InputBorderBrush"] = Solid("#4EFFFFFF");
    }

    private static void ApplyLightTheme(ResourceDictionary r)
    {
        r["CardSurfaceBrush"] = Solid("#EFF6F8FC");
        r["CardBorderBrush"] = Solid("#280F172A");
        r["GlassSheenBrush"] = Brushes.Transparent;
        r["GlassInnerRimBrush"] = Brushes.Transparent;
        r["GlassSheenVisibility"] = Visibility.Collapsed;
        r["CardShadowOpacity"] = 0.18;

        r["SubtleSurfaceBrush"] = Solid("#CCFFFFFF");
        r["SubtleBorderBrush"] = Solid("#180F172A");
        r["SubtleHoverBrush"] = Solid("#F2FFFFFF");
        r["SelfHighlightBrush"] = Solid("#1A0284C7");
        r["SelfBorderBrush"] = Solid("#520284C7");
        r["OverHighlightBrush"] = Solid("#16DC2626");
        r["OverBorderBrush"] = Solid("#55DC2626");
        r["ChildRowBgBrush"] = Solid("#0C0F172A");

        r["DividerBrush"] = Solid("#180F172A");
        r["TrackBrush"] = Solid("#1A0F172A");

        r["TextPrimaryBrush"] = Solid("#0F172A");
        r["TextSecondaryBrush"] = Solid("#475569");
        r["TextMutedBrush"] = Solid("#64748B");

        r["GoodBrush"] = Solid("#059669");
        r["InfoBrush"] = Solid("#0284C7");
        r["WarnBrush"] = Solid("#D97706");
        r["DangerBrush"] = Solid("#DC2626");

        r["GroupBadgeBgBrush"] = Solid("#1E0284C7");
        r["SelfBadgeBgBrush"] = Solid("#1E059669");
        r["WarnBadgeBgBrush"] = Solid("#22D97706");
        r["DangerBadgeBgBrush"] = Solid("#1EDC2626");
        r["TierBadgeBgBrush"] = Solid("#1C7C3AED");
        r["TierBadgeFgBrush"] = Solid("#6D28D9");

        r["IconHoverBrush"] = Solid("#140F172A");
        r["IconPressedBrush"] = Solid("#220F172A");
        r["PinActiveBgBrush"] = Solid("#1E0284C7");
        r["TabActiveBgBrush"] = Solid("#240284C7");
        r["InactiveDotBrush"] = Solid("#6664748B");

        r["ActionBgBrush"] = Solid("#E6FFFFFF");
        r["ActionBorderBrush"] = Solid("#220F172A");
        r["ActionHoverBrush"] = Solid("#F8FFFFFF");
        r["PrimaryActionBgBrush"] = Solid("#200284C7");
        r["PrimaryActionBorderBrush"] = Solid("#5C0284C7");
        r["PrimaryActionFgBrush"] = Solid("#0369A1");

        r["MenuSurfaceBrush"] = Solid("#F5FFFFFF");
        r["MenuBorderBrush"] = Solid("#240F172A");
        r["MenuHoverBrush"] = Solid("#140F172A");
        r["InputBgBrush"] = Solid("#FFFFFFFF");
        r["InputBorderBrush"] = Solid("#2A0F172A");
    }

    private static void ApplyDarkTheme(ResourceDictionary r)
    {
        r["CardSurfaceBrush"] = Solid("#DC161922");
        r["CardBorderBrush"] = Solid("#33FFFFFF");
        r["GlassSheenBrush"] = Brushes.Transparent;
        r["GlassInnerRimBrush"] = Brushes.Transparent;
        r["GlassSheenVisibility"] = Visibility.Collapsed;
        r["CardShadowOpacity"] = 0.48;

        r["SubtleSurfaceBrush"] = Solid("#14FFFFFF");
        r["SubtleBorderBrush"] = Solid("#14FFFFFF");
        r["SubtleHoverBrush"] = Solid("#24FFFFFF");
        r["SelfHighlightBrush"] = Solid("#1F38BDF8");
        r["SelfBorderBrush"] = Solid("#4D38BDF8");
        r["OverHighlightBrush"] = Solid("#1AF87171");
        r["OverBorderBrush"] = Solid("#55F87171");
        r["ChildRowBgBrush"] = Solid("#0EFFFFFF");

        r["DividerBrush"] = Solid("#1AFFFFFF");
        r["TrackBrush"] = Solid("#26FFFFFF");

        r["TextPrimaryBrush"] = Solid("#F1F5F9");
        r["TextSecondaryBrush"] = Solid("#B8C2D4");
        r["TextMutedBrush"] = Solid("#7E8AA0");

        r["GoodBrush"] = Solid("#34D399");
        r["InfoBrush"] = Solid("#38BDF8");
        r["WarnBrush"] = Solid("#FBBF24");
        r["DangerBrush"] = Solid("#F87171");

        r["GroupBadgeBgBrush"] = Solid("#2838BDF8");
        r["SelfBadgeBgBrush"] = Solid("#3034D399");
        r["WarnBadgeBgBrush"] = Solid("#2CFBBF24");
        r["DangerBadgeBgBrush"] = Solid("#30F87171");
        r["TierBadgeBgBrush"] = Solid("#288B5CF6");
        r["TierBadgeFgBrush"] = Solid("#C4B5FD");

        r["IconHoverBrush"] = Solid("#24FFFFFF");
        r["IconPressedBrush"] = Solid("#38FFFFFF");
        r["PinActiveBgBrush"] = Solid("#2E38BDF8");
        r["TabActiveBgBrush"] = Solid("#3E38BDF8");
        r["InactiveDotBrush"] = Solid("#6E94A3B8");

        r["ActionBgBrush"] = Solid("#1EFFFFFF");
        r["ActionBorderBrush"] = Solid("#28FFFFFF");
        r["ActionHoverBrush"] = Solid("#30FFFFFF");
        r["PrimaryActionBgBrush"] = Solid("#3338BDF8");
        r["PrimaryActionBorderBrush"] = Solid("#6638BDF8");
        r["PrimaryActionFgBrush"] = Solid("#E0F2FE");

        r["MenuSurfaceBrush"] = Solid("#F2181C26");
        r["MenuBorderBrush"] = Solid("#38FFFFFF");
        r["MenuHoverBrush"] = Solid("#26FFFFFF");
        r["InputBgBrush"] = Solid("#14FFFFFF");
        r["InputBorderBrush"] = Solid("#2EFFFFFF");
    }

    private static SolidColorBrush Solid(string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateLinear(Point start, Point end, params (double offset, string hex)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var (offset, hex) in stops)
        {
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(hex), offset));
        }
        brush.Freeze();
        return brush;
    }
}
