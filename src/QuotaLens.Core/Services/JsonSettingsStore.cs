// 基于本地 JSON 文件的应用配置持久化实现，采用原子替换避免配置文件损坏。
using System.Text.Json;
using System.Text.Json.Serialization;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;

namespace QuotaLens.Core.Services;

/// <summary>
/// 将非敏感应用设置保存为本地 JSON 文件。
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _filePath;
    private readonly object _sync = new();

    /// <summary>
    /// 初始化 JSON 设置存储。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// filePath : string?
    ///     自定义配置文件路径；为空时默认使用 %LOCALAPPDATA%\QuotaLens\settings.json。
    /// </remarks>
    public JsonSettingsStore(string? filePath = null)
    {
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            _filePath = filePath;
        }
        else
        {
            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _filePath = Path.Combine(baseDir, "QuotaLens", "settings.json");
        }
    }

    /// <summary>
    /// 读取并归一化应用设置。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// AppSettings
    ///     有效的应用设置实例；文件不存在或损坏时返回默认值。
    /// </remarks>
    public AppSettings Load()
    {
        lock (_sync)
        {
            try
            {
                if (!File.Exists(_filePath))
                {
                    var defaults = new AppSettings();
                    defaults.Normalize();
                    return defaults;
                }

                var json = File.ReadAllText(_filePath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions) ?? new AppSettings();
                settings.Normalize();
                return settings;
            }
            catch
            {
                var fallback = new AppSettings();
                fallback.Normalize();
                return fallback;
            }
        }
    }

    /// <summary>
    /// 以临时文件加原子覆盖方式写入应用设置。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// settings : AppSettings
    ///     待保存的配置对象。
    /// </remarks>
    public void Save(AppSettings settings)
    {
        lock (_sync)
        {
            settings.Normalize();
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tempPath = _filePath + ".tmp";
            var json = JsonSerializer.Serialize(settings, SerializerOptions);
            File.WriteAllText(tempPath, json);
            // 原子替换避免异常退出产生半截 JSON
            File.Move(tempPath, _filePath, overwrite: true);
        }
    }
}
