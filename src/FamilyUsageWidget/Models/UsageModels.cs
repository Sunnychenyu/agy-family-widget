using System.Text.Json.Serialization;

namespace FamilyUsageWidget.Models;

/// <summary>
/// usage-bridge.mjs 返回的顶层用量快照。
/// </summary>
public sealed class UsagePayload
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("error")]
    public string Error { get; set; } = string.Empty;

    [JsonPropertyName("fetchedAt")]
    public string FetchedAt { get; set; } = string.Empty;

    [JsonPropertyName("period")]
    public string Period { get; set; } = "today";

    [JsonPropertyName("boardTitle")]
    public string BoardTitle { get; set; } = "家庭组用量";

    [JsonPropertyName("onlineCount")]
    public int OnlineCount { get; set; }

    [JsonPropertyName("memberCount")]
    public int MemberCount { get; set; }

    [JsonPropertyName("maxMembers")]
    public int MaxMembers { get; set; } = 6;

    [JsonPropertyName("quotaResetCountdown")]
    public string QuotaResetCountdown { get; set; } = string.Empty;

    [JsonPropertyName("poolUsedPct")]
    public double? PoolUsedPct { get; set; }

    [JsonPropertyName("overQuotaCount")]
    public int OverQuotaCount { get; set; }

    [JsonPropertyName("syncMessage")]
    public string SyncMessage { get; set; } = string.Empty;

    [JsonPropertyName("masterQuota")]
    public MasterQuotaInfo MasterQuota { get; set; } = new();

    [JsonPropertyName("units")]
    public List<QuotaUnitInfo> Units { get; set; } = [];
}

/// <summary>
/// 主号总余量快照（Gemini 与 Claude）。
/// </summary>
public sealed class MasterQuotaInfo
{
    [JsonPropertyName("configured")]
    public bool Configured { get; set; }

    [JsonPropertyName("planTier")]
    public string PlanTier { get; set; } = string.Empty;

    [JsonPropertyName("gemini")]
    public QuotaSlotInfo Gemini { get; set; } = new();

    [JsonPropertyName("thirdParty")]
    public QuotaSlotInfo ThirdParty { get; set; } = new();
}

/// <summary>
/// 单个模型家族的 5 小时和周余量槽位。
/// </summary>
public sealed class QuotaSlotInfo
{
    [JsonPropertyName("fiveHourPct")]
    public double? FiveHourPct { get; set; }

    [JsonPropertyName("fiveHourCountdown")]
    public string FiveHourCountdown { get; set; } = string.Empty;

    [JsonPropertyName("weeklyPct")]
    public double? WeeklyPct { get; set; }

    [JsonPropertyName("weeklyCountdown")]
    public string WeeklyCountdown { get; set; } = string.Empty;
}

/// <summary>
/// 配额单元（单成员或双号合并绑定组）。
/// </summary>
public sealed class QuotaUnitInfo
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "member";

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("color")]
    public string Color { get; set; } = "#38BDF8";

    [JsonPropertyName("isSelf")]
    public bool IsSelf { get; set; }

    [JsonPropertyName("isMaster")]
    public bool IsMaster { get; set; }

    [JsonPropertyName("online")]
    public bool Online { get; set; }

    [JsonPropertyName("onlineCount")]
    public int OnlineCount { get; set; }

    [JsonPropertyName("memberCount")]
    public int MemberCount { get; set; } = 1;

    [JsonPropertyName("quotaPct")]
    public double QuotaPct { get; set; } = 25;

    [JsonPropertyName("limitingPool")]
    public string LimitingPool { get; set; } = "gemini";

    [JsonPropertyName("limitingUsedPct")]
    public double LimitingUsedPct { get; set; }

    [JsonPropertyName("limitingQuotaUsedPct")]
    public double LimitingQuotaUsedPct { get; set; }

    [JsonPropertyName("quotaStatus")]
    public string QuotaStatus { get; set; } = "ok";

    [JsonPropertyName("overPct")]
    public double OverPct { get; set; }

    [JsonPropertyName("gemini")]
    public PoolUsageInfo Gemini { get; set; } = new();

    [JsonPropertyName("claude")]
    public PoolUsageInfo Claude { get; set; } = new();

    [JsonPropertyName("sharePct")]
    public double SharePct { get; set; }

    [JsonPropertyName("usedTokens")]
    public long UsedTokens { get; set; }

    [JsonPropertyName("steps")]
    public int Steps { get; set; }

    [JsonPropertyName("usedUsd")]
    public double UsedUsd { get; set; }

    [JsonPropertyName("cacheHitPct")]
    public double CacheHitPct { get; set; }

    [JsonPropertyName("desktopPct")]
    public double DesktopPct { get; set; }

    [JsonPropertyName("cliPct")]
    public double CliPct { get; set; }

    [JsonPropertyName("orcaPct")]
    public double OrcaPct { get; set; }

    [JsonPropertyName("t3codePct")]
    public double T3CodePct { get; set; }

    [JsonPropertyName("acpPct")]
    public double AcpPct { get; set; }

    [JsonPropertyName("topModels")]
    public List<TopModelInfo> TopModels { get; set; } = [];

    [JsonPropertyName("lastSeenText")]
    public string LastSeenText { get; set; } = string.Empty;

    [JsonPropertyName("emailHint")]
    public string EmailHint { get; set; } = string.Empty;

    [JsonPropertyName("devices")]
    public List<DeviceInfo> Devices { get; set; } = [];

    [JsonPropertyName("children")]
    public List<ChildMemberInfo> Children { get; set; } = [];

    [JsonIgnore]
    public bool IsGroup => string.Equals(Kind, "group", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public string QuotaCapText => IsGroup ? $"共用 {QuotaPct:0}%" : $"限额 {QuotaPct:0}%";

    [JsonIgnore]
    public string OverSummaryText => OverPct > 0 ? $"超 +{OverPct:0.0}%" : QuotaCapText;

    [JsonIgnore]
    public string QuotaText =>
        OverPct > 0
            ? $"{LimitingUsedPct:0.0}% / {QuotaPct:0}% (+{OverPct:0.0}%)"
            : $"{LimitingUsedPct:0.0}% / {QuotaPct:0}%";

    [JsonIgnore]
    public double ProgressPct => ClampProgress(LimitingQuotaUsedPct);

    [JsonIgnore]
    public string FormattedTokens => UsageFormatters.FormatTokens(UsedTokens);

    [JsonIgnore]
    public string FormattedUsd => UsageFormatters.FormatUsd(UsedUsd);

    [JsonIgnore]
    public string LimitingPoolLabel => LimitingPool == "claude" ? "Claude" : "Gemini";

    private static double ClampProgress(double pct)
    {
        if (pct <= 0) return 0;
        if (pct >= 100) return 100;
        return Math.Max(3.0, pct);
    }
}

/// <summary>
/// 单个模型池（Gemini 或 Claude）的周限额消耗。
/// </summary>
public sealed class PoolUsageInfo
{
    [JsonPropertyName("available")]
    public bool Available { get; set; }

    [JsonPropertyName("usedPct")]
    public double UsedPct { get; set; }

    [JsonPropertyName("quotaPct")]
    public double QuotaPct { get; set; } = 25;

    [JsonPropertyName("quotaUsedPct")]
    public double QuotaUsedPct { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "ok";

    [JsonPropertyName("unlimited")]
    public bool Unlimited { get; set; }

    [JsonIgnore]
    public double ProgressPct => QuotaUsedPct <= 0 ? 0 : Math.Min(100, Math.Max(3.0, QuotaUsedPct));

    [JsonIgnore]
    public string Text => Unlimited
        ? $"{UsedPct:0.0}% (不限)"
        : $"{UsedPct:0.0}% / {QuotaPct:0}%";
}

/// <summary>
/// 双号绑定组内的单个成员贡献明细。
/// </summary>
public sealed class ChildMemberInfo
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("role")]
    public string Role { get; set; } = "member";

    [JsonPropertyName("isSelf")]
    public bool IsSelf { get; set; }

    [JsonPropertyName("online")]
    public bool Online { get; set; }

    [JsonPropertyName("color")]
    public string Color { get; set; } = "#38BDF8";

    [JsonPropertyName("geminiPct")]
    public double GeminiPct { get; set; }

    [JsonPropertyName("claudePct")]
    public double ClaudePct { get; set; }

    [JsonPropertyName("sharePct")]
    public double SharePct { get; set; }

    [JsonPropertyName("usedTokens")]
    public long UsedTokens { get; set; }

    [JsonPropertyName("steps")]
    public int Steps { get; set; }

    [JsonPropertyName("usedUsd")]
    public double UsedUsd { get; set; }

    [JsonPropertyName("cacheHitPct")]
    public double CacheHitPct { get; set; }

    [JsonPropertyName("topModel")]
    public string TopModel { get; set; } = string.Empty;

    [JsonPropertyName("lastSeenText")]
    public string LastSeenText { get; set; } = string.Empty;

    [JsonPropertyName("emailHint")]
    public string EmailHint { get; set; } = string.Empty;

    [JsonIgnore]
    public string FormattedTokens => UsageFormatters.FormatTokens(UsedTokens);

    [JsonIgnore]
    public string FormattedUsd => UsageFormatters.FormatUsd(UsedUsd);
}

public sealed class TopModelInfo
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("sharePct")]
    public double SharePct { get; set; }

    [JsonPropertyName("usd")]
    public double Usd { get; set; }
}

public sealed class DeviceInfo
{
    [JsonPropertyName("tag")]
    public string Tag { get; set; } = string.Empty;

    [JsonPropertyName("usageThroughText")]
    public string UsageThroughText { get; set; } = string.Empty;
}

public sealed class OpenUrlResult
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("error")]
    public string Error { get; set; } = string.Empty;
}

public static class UsageFormatters
{
    public static string FormatTokens(long tokens)
    {
        if (tokens >= 1_000_000_000) return $"{tokens / 1_000_000_000.0:0.00}B";
        if (tokens >= 1_000_000) return $"{tokens / 1_000_000.0:0.0}M";
        if (tokens >= 1_000) return $"{tokens / 1_000.0:0.0}K";
        return tokens.ToString();
    }

    public static string FormatUsd(double usd) => $"${usd:0.00}";

    public static string FormatPeriodLabel(string period) => period switch
    {
        "today" => "今日",
        "7d" => "近7天",
        "cycle" => "本周期",
        "30d" => "近30天",
        _ => "今日",
    };

    public static string FormatFetchedClock(string iso)
    {
        if (DateTimeOffset.TryParse(iso, out var dto))
        {
            return dto.ToLocalTime().ToString("HH:mm");
        }
        return DateTime.Now.ToString("HH:mm");
    }
}
