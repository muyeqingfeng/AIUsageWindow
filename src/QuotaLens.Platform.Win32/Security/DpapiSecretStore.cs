// 基于 Windows DPAPI 的本地凭据加密存储，保证落盘文件仅当前 Windows 用户可解。
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QuotaLens.Core.Abstractions;

namespace QuotaLens.Platform.Win32.Security;

/// <summary>
/// 使用 CurrentUser 作用域 DPAPI 加密保存 API Key 或访问令牌。
/// </summary>
public sealed class DpapiSecretStore : ISecretStore
{
    private readonly string _filePath;
    private readonly byte[] _entropy;
    private readonly object _sync = new();

    /// <summary>
    /// 初始化 DPAPI 凭据存储。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// filePath : string?
    ///     自定义加密文件路径；为空时使用 %LOCALAPPDATA%\QuotaLens\secrets.bin。
    /// </remarks>
    public DpapiSecretStore(string? filePath = null)
    {
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            _filePath = filePath;
        }
        else
        {
            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _filePath = Path.Combine(baseDir, "QuotaLens", "secrets.bin");
        }

        // 附加应用专属熵值避免与同用户其他 DPAPI 数据混淆
        _entropy = Encoding.UTF8.GetBytes("QuotaLens.DPAPI.v1");
    }

    /// <summary>
    /// 读取并解密指定键的凭据。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// key : string
    ///     凭据逻辑键名。
    ///
    /// Returns
    /// -------
    /// string?
    ///     解密后的凭据明文；不存在或解密失败时返回 null。
    /// </remarks>
    public string? GetSecret(string key)
    {
        lock (_sync)
        {
            var map = LoadMapUnsafe();
            return map.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val : null;
        }
    }

    /// <summary>
    /// 更新指定键的凭据并重新加密原子落盘。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// key : string
    ///     凭据逻辑键名。
    /// value : string?
    ///     新凭据值；传入 null 或空白字符串将移除该键。
    /// </remarks>
    public void SetSecret(string key, string? value)
    {
        lock (_sync)
        {
            var map = LoadMapUnsafe();
            if (string.IsNullOrWhiteSpace(value))
            {
                map.Remove(key);
            }
            else
            {
                map[key] = value;
            }

            SaveMapUnsafe(map);
        }
    }

    /// <summary>
    /// 判断指定键是否存在有效凭据。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// key : string
    ///     凭据逻辑键名。
    ///
    /// Returns
    /// -------
    /// bool
    ///     存在非空凭据时返回 true。
    /// </remarks>
    public bool HasSecret(string key) => GetSecret(key) is not null;

    private Dictionary<string, string> LoadMapUnsafe()
    {
        if (!File.Exists(_filePath))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        try
        {
            var encrypted = File.ReadAllBytes(_filePath);
            var decrypted = ProtectedData.Unprotect(encrypted, _entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(decrypted)
                ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private void SaveMapUnsafe(Dictionary<string, string> map)
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var plainBytes = JsonSerializer.SerializeToUtf8Bytes(map);
        var encrypted = ProtectedData.Protect(plainBytes, _entropy, DataProtectionScope.CurrentUser);
        var tempPath = _filePath + ".tmp";
        File.WriteAllBytes(tempPath, encrypted);
        File.Move(tempPath, _filePath, overwrite: true);
    }
}
