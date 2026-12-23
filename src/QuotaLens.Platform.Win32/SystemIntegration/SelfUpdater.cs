// Windows 安全自我替换更新器：生成临时脚本等待旧进程退出后覆盖并重启。
using System.Diagnostics;
using System.IO;
using System.Text;

namespace QuotaLens.Platform.Win32.SystemIntegration;

/// <summary>
/// 识别当前分发包类型并在退出后接力完成无感原地更新。
/// </summary>
public static class SelfUpdater
{
    /// <summary>
    /// 获取当前真实运行的可执行文件路径（兼容单文件自解压场景）。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// string?
    ///     可执行文件完整路径。
    /// </remarks>
    public static string? GetCurrentExecutablePath() => Environment.ProcessPath;

    /// <summary>
    /// 判断当前运行的是否为独立单文件便携版（portable）。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// bool
    ///     为 true 表示 portable 独立单文件版，为 false 表示 fdd 框架依赖版。
    /// </remarks>
    public static bool IsPortableBuild()
    {
        var exePath = GetCurrentExecutablePath();
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return true;
        }

        var dir = Path.GetDirectoryName(exePath);
        if (string.IsNullOrWhiteSpace(dir))
        {
            return true;
        }

        // 依赖框架版目录必定随附 runtimeconfig.json 与 Core 程序集
        return !(File.Exists(Path.Combine(dir, "QuotaLens.runtimeconfig.json"))
            && File.Exists(Path.Combine(dir, "QuotaLens.Core.dll")));
    }

    /// <summary>
    /// 探测当前程序所在目录是否允许直接写入替换文件。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// bool
    ///     当前用户拥有写权限时返回 true。
    /// </remarks>
    public static bool IsInstallDirectoryWritable()
    {
        var exePath = GetCurrentExecutablePath();
        var dir = string.IsNullOrWhiteSpace(exePath) ? null : Path.GetDirectoryName(exePath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return false;
        }

        var probePath = Path.Combine(dir, $".quotalens-write-test-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(probePath, "ok");
            File.Delete(probePath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 生成并启动临时更新批处理脚本；调用方应立即优雅退出当前进程。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// stagedDir : string
    ///     已完成 SHA-256 校验并解压的新版本目录。
    /// isPortable : bool
    ///     是否为独立单文件便携版（仅替换主 exe，绝不清理同目录用户文件）。
    ///
    /// Returns
    /// -------
    /// bool
    ///     成功启动更新脚本返回 true，否则返回 false。
    /// </remarks>
    public static bool LaunchApplyScript(string stagedDir, bool isPortable)
    {
        var exePath = GetCurrentExecutablePath();
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return false;
        }

        var targetDir = Path.GetDirectoryName(exePath);
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            return false;
        }

        var parentTemp = Path.GetDirectoryName(stagedDir.TrimEnd(Path.DirectorySeparatorChar)) ?? Path.GetTempPath();
        var scriptPath = Path.Combine(parentTemp, "apply-update.cmd");
        var scriptContent = BuildScript(
            Environment.ProcessId,
            stagedDir.TrimEnd(Path.DirectorySeparatorChar),
            targetDir.TrimEnd(Path.DirectorySeparatorChar),
            exePath,
            isPortable);

        File.WriteAllText(scriptPath, scriptContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/d /c \"\"{scriptPath}\"\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        return Process.Start(psi) is not null;
    }

    /// <summary>
    /// 生成零执行策略限制的 Windows 接力覆盖脚本内容。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// pid : int
    ///     当前运行进程 ID。
    /// stagedDir : string
    ///     新版本解压目录（无尾反斜杠）。
    /// targetDir : string
    ///     原程序安装目录（无尾反斜杠）。
    /// exePath : string
    ///     更新完成后要重启的主程序路径。
    /// isPortable : bool
    ///     是否仅替换单一可执行文件。
    ///
    /// Returns
    /// -------
    /// string
    ///     批处理脚本文本。
    /// </remarks>
    public static string BuildScript(int pid, string stagedDir, string targetDir, string exePath, bool isPortable)
    {
        // 严禁使用 /MIR 或 /PURGE，避免用户将便携 exe 放在桌面/下载目录时误删个人文件
        var copyCommand = isPortable
            ? $"copy /Y \"{stagedDir}\\QuotaLens.exe\" \"{exePath}\" >nul"
            : $"robocopy \"{stagedDir}\" \"{targetDir}\" /E /IS /IT /R:5 /W:1 /NFL /NDL /NJH /NJS /NC /NS >nul";

        var cleanupDir = Path.GetDirectoryName(stagedDir) ?? stagedDir;
        return $"""
@echo off
chcp 65001 >nul
setlocal
set "PID={pid}"
set /a TRIES=0
:wait_loop
tasklist /FI "PID eq %PID%" /FO CSV /NH 2>nul | find "\"%PID%\"" >nul
if errorlevel 1 goto do_copy
set /a TRIES+=1
if %TRIES% GEQ 40 goto do_copy
ping -n 1 -w 500 127.0.0.1 >nul
goto wait_loop

:do_copy
{copyCommand}
start "" "{exePath}"
ping -n 2 -w 500 127.0.0.1 >nul
rmdir /S /Q "{cleanupDir}" >nul 2>&1
endlocal
""";
    }
}
