using System;
using System.Globalization;

namespace OYPlay
{
    /// <summary>
    /// SDK 初始化后的状态，与 PROTOCOL.md「三」的判定伪代码一一对应。
    /// </summary>
    public enum LaunchStatus
    {
        /// <summary>游戏不是由 OY-Play 客户端启动（缺少 OY_LAUNCH_CONTEXT_VERSION）。提示玩家从客户端启动以使用平台功能。</summary>
        NotLaunchedByClient = 0,

        /// <summary>启动上下文版本不被本 SDK 支持。提示更新 SDK。</summary>
        Unsupported = 1,

        /// <summary>客户端未登录。提示玩家登录 OY-Play 客户端后重新启动游戏。</summary>
        Unauthenticated = 2,

        /// <summary>平台功能暂不可用（会话换发失败、上下文不匹配等）。游戏应可离线继续。</summary>
        Unavailable = 3,

        /// <summary>就绪，可调用运行时接口。</summary>
        Ready = 4,
    }

    /// <summary>
    /// 从环境变量解析出的 OY-Play 启动上下文（PROTOCOL.md「三」）。
    /// 本类为纯 C# 实现，不依赖 UnityEngine，可在任意 .NET 环境复用与测试。
    /// </summary>
    public sealed class LaunchContext
    {
        /// <summary>启动上下文版本变量；存在即表示游戏由 OY-Play 客户端启动。</summary>
        public const string ContextVersionVariable = "OY_LAUNCH_CONTEXT_VERSION";

        /// <summary>会话状态变量：ok / unauthenticated / 其他（unavailable）。</summary>
        public const string SessionStatusVariable = "OY_SESSION_STATUS";

        /// <summary>游戏会话 token 变量，仅 OY_SESSION_STATUS=ok 时存在。</summary>
        public const string SessionVariable = "OY_SESSION";

        /// <summary>token 过期时间变量（Unix 秒），仅 ok 时存在。</summary>
        public const string SessionExpiresAtVariable = "OY_SESSION_EXPIRES_AT";

        /// <summary>游戏 ID 变量（与开发者中心中的游戏 ID 一致）。</summary>
        public const string GameIdVariable = "OY_GAME_ID";

        /// <summary>平台 API 基址变量，形如 https://api.example.com/api/v1（不带末尾斜杠）。</summary>
        public const string ApiBaseVariable = "OY_API_BASE";

        /// <summary>玩家语言变量，如 zh-CN、en-US。</summary>
        public const string LocaleVariable = "OY_LOCALE";

        /// <summary>本 SDK 支持的启动上下文版本；不在列表中的版本判定为 Unsupported。</summary>
        public static readonly string[] SupportedVersions = { "1" };

        /// <summary>token 剩余有效期不足该秒数（含已过期）时需要续期（协议「4.1」建议 1 小时）。</summary>
        public const long RefreshThresholdSeconds = 3600;

        private LaunchContext(LaunchStatus status, string contextVersion, string sessionStatus,
            string sessionToken, long sessionExpiresAtUnixSeconds, long gameId,
            string apiBase, string locale)
        {
            Status = status;
            ContextVersion = contextVersion;
            SessionStatus = sessionStatus;
            SessionToken = sessionToken;
            SessionExpiresAtUnixSeconds = sessionExpiresAtUnixSeconds;
            GameId = gameId;
            ApiBase = apiBase;
            Locale = locale;
        }

        /// <summary>按「三」的判定伪代码得出的状态。</summary>
        public LaunchStatus Status { get; }

        /// <summary>OY_LAUNCH_CONTEXT_VERSION 原始值（未由客户端启动时为 null）。</summary>
        public string ContextVersion { get; }

        /// <summary>OY_SESSION_STATUS 原始值（可能为 null）。</summary>
        public string SessionStatus { get; }

        /// <summary>会话 token（仅内存使用；未就绪时为 null 或空）。切勿写入文件或日志。</summary>
        public string SessionToken { get; }

        /// <summary>token 过期时间（Unix 秒）；未知时为 0。</summary>
        public long SessionExpiresAtUnixSeconds { get; }

        /// <summary>OY_GAME_ID；缺失或无法解析时为 0。</summary>
        public long GameId { get; }

        /// <summary>OY_API_BASE（协议保证不带末尾斜杠）；缺失时为 null。</summary>
        public string ApiBase { get; }

        /// <summary>OY_LOCALE；缺失时为 null。</summary>
        public string Locale { get; }

        /// <summary>
        /// 从环境变量解析启动上下文。可注入 getVariable 以便测试（默认 Environment.GetEnvironmentVariable）。
        /// </summary>
        /// <param name="expectedGameId">
        /// 游戏内置的游戏 ID；大于 0 时要求与 OY_GAME_ID 一致（防止误用其他游戏的上下文），
        /// 不一致判定为 Unavailable。小于等于 0 表示不校验（仅供工具与测试使用）。
        /// </param>
        public static LaunchContext FromEnvironment(long expectedGameId, Func<string, string> getVariable = null)
        {
            Func<string, string> get = getVariable ?? Environment.GetEnvironmentVariable;
            string contextVersion = Trimmed(get, ContextVersionVariable);
            string sessionStatus = Trimmed(get, SessionStatusVariable);
            string sessionToken = Trimmed(get, SessionVariable);
            long? sessionExpiresAt = ParseInt64(Trimmed(get, SessionExpiresAtVariable));
            long? gameId = ParseInt64(Trimmed(get, GameIdVariable));
            string apiBase = Trimmed(get, ApiBaseVariable);
            string locale = Trimmed(get, LocaleVariable);

            LaunchStatus status;
            if (string.IsNullOrEmpty(contextVersion))
            {
                // 没有 OY_LAUNCH_CONTEXT_VERSION：不是由 OY-Play 客户端启动。
                status = LaunchStatus.NotLaunchedByClient;
            }
            else if (!IsSupportedVersion(contextVersion))
            {
                // 上下文版本不兼容：需升级 SDK。
                status = LaunchStatus.Unsupported;
            }
            else if (sessionStatus == "unauthenticated")
            {
                // 客户端未登录。
                status = LaunchStatus.Unauthenticated;
            }
            else if (sessionStatus != "ok" || string.IsNullOrEmpty(sessionToken))
            {
                // 会话换发失败（网络异常、站点未就绪等）或缺少 token。
                status = LaunchStatus.Unavailable;
            }
            else if (!gameId.HasValue || (expectedGameId > 0 && gameId.Value != expectedGameId))
            {
                // OY_GAME_ID 缺失/非法（运行时接口路径需要它），或与内置游戏 ID 不一致（防误用其他游戏的上下文）。
                status = LaunchStatus.Unavailable;
            }
            else
            {
                status = LaunchStatus.Ready;
            }

            return new LaunchContext(status, contextVersion, sessionStatus, sessionToken,
                sessionExpiresAt ?? 0, gameId ?? 0, apiBase, locale);
        }

        /// <summary>
        /// 纯函数：token 剩余有效期是否不足 1 小时（含已过期），需要续期。
        /// 注意续期本身必须持未过期的 token；已过期时续期会得到 401，应提示玩家从客户端重新启动游戏。
        /// </summary>
        public static bool NeedsRefresh(long expiresAtUnixSeconds, long nowUnixSeconds)
        {
            return expiresAtUnixSeconds - nowUnixSeconds < RefreshThresholdSeconds;
        }

        private static bool IsSupportedVersion(string version)
        {
            return Array.IndexOf(SupportedVersions, version) >= 0;
        }

        private static string Trimmed(Func<string, string> get, string name)
        {
            string value = get(name);
            return value == null ? null : value.Trim();
        }

        private static long? ParseInt64(string value)
        {
            if (value != null && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed))
            {
                return parsed;
            }
            return null;
        }
    }
}
