// 核心抽象接口定义：服务商适配器、凭据存储、配置存储与通知输出。
using QuotaLens.Core.Models;

namespace QuotaLens.Core.Abstractions;

/// <summary>
/// 描述一个配额数据采集服务商的元信息。
/// </summary>
/// <remarks>
/// Attributes
/// ----------
/// Id : string
///     全局唯一服务商标识。
/// DisplayName : string
///     默认展示名称。
/// Category : string
///     分类名称（如 Subscription、ApiBalance、Demo）。
/// AccentColorHex : string
///     主题色十六进制字符串。
/// </remarks>
public sealed record ProviderDescriptor(
    string Id,
    string DisplayName,
    string Category,
    string AccentColorHex);

/// <summary>
/// 传递给服务商拉取方法的上下文参数。
/// </summary>
/// <remarks>
/// Attributes
/// ----------
/// Settings : AppSettings
///     当前应用配置快照。
/// SecretStore : ISecretStore
///     用于读取用户加密凭据的存储实例。
/// NowUtc : DateTimeOffset
///     当前 UTC 时间戳，便于测试注入确定时钟。
/// </remarks>
public sealed record ProviderFetchContext(
    AppSettings Settings,
    ISecretStore SecretStore,
    DateTimeOffset NowUtc);

/// <summary>
/// 所有 AI 服务商配额适配器必须实现的统一接口。
/// </summary>
public interface IQuotaProvider
{
    /// <summary>
    /// 获取当前服务商的元信息描述符。
    /// </summary>
    ProviderDescriptor Descriptor { get; }

    /// <summary>
    /// 异步拉取并返回当前服务商的配额快照。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// context : ProviderFetchContext
    ///     拉取上下文（配置、凭据存储与时间）。
    /// cancellationToken : CancellationToken
    ///     取消令牌。
    ///
    /// Returns
    /// -------
    /// Task&lt;QuotaSnapshot&gt;
    ///     标准化后的配额快照；业务错误应封装在 Status 中而非抛出。
    /// </remarks>
    Task<QuotaSnapshot> FetchQuotaAsync(ProviderFetchContext context, CancellationToken cancellationToken);
}

/// <summary>
/// 本地敏感凭据安全存储抽象（Windows 实现基于 DPAPI）。
/// </summary>
public interface ISecretStore
{
    /// <summary>
    /// 读取指定键对应的明文凭据。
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
    ///     存在时返回解密后的凭据字符串，否则返回 null。
    /// </remarks>
    string? GetSecret(string key);

    /// <summary>
    /// 加密并持久化指定的凭据值；传入空值时等价于删除。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// key : string
    ///     凭据逻辑键名。
    /// value : string?
    ///     待加密存储的凭据值。
    /// </remarks>
    void SetSecret(string key, string? value);

    /// <summary>
    /// 判断指定键是否已保存凭据。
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
    bool HasSecret(string key);
}

/// <summary>
/// 非敏感应用配置的读写抽象。
/// </summary>
public interface ISettingsStore
{
    /// <summary>
    /// 从存储加载应用设置，缺失或损坏时返回默认设置。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// AppSettings
    ///     经归一化处理后的有效设置对象。
    /// </remarks>
    AppSettings Load();

    /// <summary>
    /// 将应用设置持久化至存储。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// settings : AppSettings
    ///     待保存的配置对象。
    /// </remarks>
    void Save(AppSettings settings);
}

/// <summary>
/// 提醒通知展示抽象。
/// </summary>
public interface IAlertNotifier
{
    /// <summary>
    /// 向用户展示一条系统提醒。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// title : string
    ///     通知标题。
    /// message : string
    ///     通知正文。
    /// isWarning : bool
    ///     是否为警告级通知。
    /// </remarks>
    void Notify(string title, string message, bool isWarning = false);
}
