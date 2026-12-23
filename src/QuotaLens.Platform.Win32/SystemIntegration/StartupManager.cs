// 开机自启注册表管理模块，写入 HKCU Run 键，无需管理员权限。
using Microsoft.Win32;

namespace QuotaLens.Platform.Win32.SystemIntegration;

/// <summary>
/// 控制当前用户的 Windows 登录自启配置。
/// </summary>
public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "QuotaLens";

    /// <summary>
    /// 按开关状态写入或移除开机自启项。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// enabled : bool
    ///     是否启用随登录自启。
    /// </remarks>
    public static void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                return;
            }

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(ValueName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // 受限策略下注册表不可写时静默忽略
        }
    }
}
