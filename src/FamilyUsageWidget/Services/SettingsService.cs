using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace FamilyUsageWidget.Services;

/// <summary>
/// 用户偏好持久化（位置、置顶状态、周期、透明度与开机自启）。
/// </summary>
public sealed class WidgetSettings
{
    public double? Left { get; set; }
    public double? Top { get; set; }
    public bool IsPinnedTop { get; set; } = false;
    public string Period { get; set; } = "today";
    public string Theme { get; set; } = "dark";
    public int RefreshIntervalMinutes { get; set; } = 3;
}

public sealed class SettingsService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "FamilyUsageWidget";

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
    };

    private readonly string _settingsFile;

    public SettingsService()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FamilyUsageWidget");
        _settingsFile = Path.Combine(dir, "settings.json");
    }

    public WidgetSettings Load()
    {
        try
        {
            if (File.Exists(_settingsFile))
            {
                var json = File.ReadAllText(_settingsFile);
                var s = JsonSerializer.Deserialize<WidgetSettings>(json);
                if (s is not null)
                {
                    s.RefreshIntervalMinutes = Math.Clamp(s.RefreshIntervalMinutes, 1, 60);
                    s.Period = s.Period is "today" or "7d" or "cycle" or "30d" ? s.Period : "today";
                    s.Theme = WidgetShared.ThemeManager.ToKey(WidgetShared.ThemeManager.Parse(s.Theme));
                    return s;
                }
            }
        }
        catch
        {
            // 配置损坏时回退默认值。
        }
        return new WidgetSettings();
    }

    public void Save(WidgetSettings settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(_settingsFile);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            var json = JsonSerializer.Serialize(settings, WriteOptions);
            File.WriteAllText(_settingsFile, json);
        }
        catch
        {
            // 忽略非关键持久化失败。
        }
    }

    public bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var val = key?.GetValue(RunValueName) as string;
            return !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public void SetAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null) return;

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(RunValueName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // 忽略无权限写入。
        }
    }
}
