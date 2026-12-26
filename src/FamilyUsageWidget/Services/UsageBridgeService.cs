using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using FamilyUsageWidget.Models;

namespace FamilyUsageWidget.Services;

/// <summary>
/// 调用本地 Node 数据桥（usage-bridge.mjs），复用全局 agy-family 凭证与口径。
/// </summary>
public sealed class UsageBridgeService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _bridgePath;
    private readonly string _nodeExecutable;

    public UsageBridgeService()
    {
        _bridgePath = ResolveBridgeScriptPath();
        _nodeExecutable = ResolveNodeExecutable();
    }

    public async Task<UsagePayload> FetchAsync(string period = "today", CancellationToken ct = default)
    {
        var args = new[] { _bridgePath, "fetch", "--period", NormalizePeriod(period) };
        var (json, _) = await RunNodeAsync(args, TimeSpan.FromSeconds(15), ct);
        return ParseUsagePayload(json);
    }

    public async Task<UsagePayload> SyncAsync(string period = "today", CancellationToken ct = default)
    {
        var args = new[] { _bridgePath, "sync", "--period", NormalizePeriod(period) };
        var (json, _) = await RunNodeAsync(args, TimeSpan.FromSeconds(30), ct);
        return ParseUsagePayload(json);
    }

    public async Task<OpenUrlResult> GetWebUrlAsync(CancellationToken ct = default)
    {
        var args = new[] { _bridgePath, "open-url" };
        var (json, stderr) = await RunNodeAsync(args, TimeSpan.FromSeconds(15), ct);
        try
        {
            var result = JsonSerializer.Deserialize<OpenUrlResult>(json, JsonOptions);
            if (result is not null)
            {
                return result;
            }
        }
        catch
        {
            // 转下方统一错误信息。
        }
        return new OpenUrlResult
        {
            Ok = false,
            Error = FirstNonEmpty(stderr, "未获取到网页看板链接"),
        };
    }

    private static UsagePayload ParseUsagePayload(string rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return new UsagePayload { Ok = false, Error = "数据桥未返回内容" };
        }

        try
        {
            var payload = JsonSerializer.Deserialize<UsagePayload>(rawJson, JsonOptions);
            if (payload is null)
            {
                return new UsagePayload { Ok = false, Error = "解析用量数据失败" };
            }
            return payload;
        }
        catch (Exception ex)
        {
            return new UsagePayload { Ok = false, Error = $"数据格式异常: {ex.Message}" };
        }
    }

    private async Task<(string stdout, string stderr)> RunNodeAsync(
        string[] arguments,
        TimeSpan timeout,
        CancellationToken ct)
    {
        if (!File.Exists(_bridgePath))
        {
            return ($"{{\"ok\":false,\"error\":\"缺少数据桥脚本: {EscapeJson(_bridgePath)}\"}}", string.Empty);
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(timeout);

        var psi = new ProcessStartInfo
        {
            FileName = _nodeExecutable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return ("{\"ok\":false,\"error\":\"无法启动 Node 进程\"}", string.Empty);
            }

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(linkedCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(linkedCts.Token);

            await proc.WaitForExitAsync(linkedCts.Token);
            var stdout = (await stdoutTask).Trim();
            var stderr = (await stderrTask).Trim();

            if (string.IsNullOrEmpty(stdout) && proc.ExitCode != 0)
            {
                var err = FirstNonEmpty(stderr, $"数据桥退出异常 (code {proc.ExitCode})");
                return ($"{{\"ok\":false,\"error\":\"{EscapeJson(err)}\"}}", stderr);
            }

            // 兼容极端情况下前置警告输出，仅取最后一行 JSON。
            var lastLine = stdout
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .LastOrDefault() ?? string.Empty;

            return (lastLine, stderr);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return ("{\"ok\":false,\"error\":\"请求超时，请检查网络\"}", string.Empty);
        }
        catch (Exception ex)
        {
            return ($"{{\"ok\":false,\"error\":\"调用数据桥失败: {EscapeJson(ex.Message)}\"}}", ex.Message);
        }
    }

    private static string ResolveBridgeScriptPath()
    {
        var direct = Path.Combine(AppContext.BaseDirectory, "bridge", "usage-bridge.mjs");
        if (File.Exists(direct))
        {
            return direct;
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 6 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "bridge", "usage-bridge.mjs");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        return direct;
    }

    private static string ResolveNodeExecutable()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "nodejs", "node.exe"),
        };

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var entry in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var p = Path.Combine(entry.Trim(), "node.exe");
            if (File.Exists(p))
            {
                return p;
            }
        }

        foreach (var c in candidates)
        {
            if (File.Exists(c))
            {
                return c;
            }
        }

        return "node";
    }

    private static string NormalizePeriod(string? period) => period switch
    {
        "today" or "7d" or "cycle" or "30d" => period,
        _ => "today",
    };

    private static string FirstNonEmpty(string a, string b) =>
        string.IsNullOrWhiteSpace(a) ? b : a.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[0].Trim();

    private static string EscapeJson(string s) =>
        JsonSerializer.Serialize(s).Trim('"');
}
