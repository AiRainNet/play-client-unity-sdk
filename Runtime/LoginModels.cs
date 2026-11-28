using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace OYPlay
{
    /// <summary>
    /// SDK 登录的错误码（协议「3.1」）：SDK 本地产生的错误码与平台 error_code 共用 ErrorCode 字段。
    /// 游戏按 Cancelled 与 ErrorCode 分支即可，提示文案直接用 LoginResult.Message。
    /// </summary>
    public static class LoginErrorCodes
    {
        /// <summary>当前不能发起 SDK 登录：游戏已由客户端启动（以客户端结果为准），或内置游戏 ID 无效。</summary>
        public const string LoginUnavailable = "login_unavailable";

        /// <summary>玩家取消了登录。</summary>
        public const string Cancelled = "cancelled";

        /// <summary>本地没有登录缓存（RestoreAsync 专用：属于正常情况，提示玩家走交互式登录即可）。</summary>
        public const string NoCachedLogin = "no_cached_login";

        /// <summary>配对码已过期，需要重新发起登录。</summary>
        public const string Expired = "expired";

        /// <summary>玩家在授权确认页拒绝了本次登录。</summary>
        public const string Denied = "denied";

        /// <summary>网络请求失败（请求未能发出或无响应）。</summary>
        public const string NetworkError = "network_error";

        /// <summary>平台返回了无法识别的响应。</summary>
        public const string UnexpectedResponse = "unexpected_response";

        // 以下为平台返回的 error_code（PROTOCOL.md「3.1」）。

        /// <summary>登录凭证无效、已过期或已被吊销。</summary>
        public const string LoginInvalid = "login_invalid";

        /// <summary>游戏不在玩家的 OY-Play 游戏库中。</summary>
        public const string GameNotInLibrary = "game_not_in_library";

        /// <summary>该游戏须先兑换 CDKey 才能加入游戏库。</summary>
        public const string CdkeyRequired = "cdkey_required";

        /// <summary>玩家已被封禁。</summary>
        public const string UserBanned = "user_banned";

        /// <summary>游戏已下架或不可用。</summary>
        public const string GameUnavailable = "game_unavailable";

        /// <summary>游戏不存在。</summary>
        public const string GameNotFound = "game_not_found";

        /// <summary>请求过于频繁。</summary>
        public const string RateLimited = "rate_limited";
    }

    /// <summary>SDK 登录流程的结果。</summary>
    public sealed class LoginResult
    {
        private LoginResult()
        {
        }

        /// <summary>是否登录成功（成功时 SDK 已进入 Ready）。</summary>
        public bool Success
        {
            get { return Status == LaunchStatus.Ready; }
        }

        /// <summary>流程结束时 SDK 的状态：成功为 Ready；失败或取消为 NotLaunchedByClient。</summary>
        public LaunchStatus Status { get; private set; }

        /// <summary>错误码（LoginErrorCodes 或平台 error_code）；成功时为 null。</summary>
        public string ErrorCode { get; private set; }

        /// <summary>可直接展示给玩家的提示（语言同 OYPlaySDK.Locale）；成功时为 null。</summary>
        public string Message { get; private set; }

        /// <summary>玩家是否主动取消了登录。</summary>
        public bool Cancelled { get; private set; }

        /// <summary>登录成功的玩家信息；未取得时为 null。</summary>
        public PlayerInfo Player { get; private set; }

        internal static LoginResult Ok(PlayerInfo player)
        {
            return new LoginResult { Status = LaunchStatus.Ready, Player = player };
        }

        internal static LoginResult Fail(string errorCode, string message)
        {
            return new LoginResult { Status = LaunchStatus.NotLaunchedByClient, ErrorCode = errorCode, Message = message };
        }

        /// <summary>构造一个失败结果（游戏用自己的界面实现登录流程时使用）；message 省略时用 SDK 自带提示。</summary>
        public static LoginResult Failed(string errorCode, string message = null)
        {
            return Fail(errorCode, message ?? OYPlayText.ForLoginError(OYPlaySDK.Locale, errorCode));
        }

        /// <summary>玩家取消：仍是未登录状态。</summary>
        internal static LoginResult CancelledResult()
        {
            LoginResult result = Fail(LoginErrorCodes.Cancelled, OYPlayText.ForLoginError(OYPlaySDK.Locale, LoginErrorCodes.Cancelled));
            result.Cancelled = true;
            return result;
        }

        /// <summary>按错误码生成失败结果，文案取 SDK 自带提示。</summary>
        internal static LoginResult FailWithText(string errorCode)
        {
            return Fail(errorCode, OYPlayText.ForLoginError(OYPlaySDK.Locale, errorCode));
        }

        /// <summary>把平台的非成功响应转成登录结果：网络失败记为 NetworkError，其余沿用平台 error_code。</summary>
        internal static LoginResult FromHttpException(OYPlayHttpException error)
        {
            string code = error.StatusCode == 0 ? LoginErrorCodes.NetworkError : error.ErrorCode;
            if (string.IsNullOrEmpty(code))
            {
                code = "http_" + error.StatusCode;
            }
            return Fail(code, OYPlayText.ForLoginError(OYPlaySDK.Locale, code, error.StatusCode) ?? error.Message);
        }
    }

    /// <summary>SDK 自带文案（简体中文 / 英文），登录界面与错误提示共用；纯 C#，不依赖 UnityEngine。</summary>
    public static class OYPlayText
    {
        /// <summary>平台支持的两种界面语言。</summary>
        public const string Chinese = "zh-CN";
        public const string English = "en-US";

        private const string Site = "{site}";
        private const string Message = "{message}";
        private const string Status = "{status}";

        private static readonly Dictionary<string, string> ChineseTexts = new Dictionary<string, string>
        {
            { LoginErrorCodes.LoginUnavailable, "当前无法使用 OY-Play 登录" },
            { LoginErrorCodes.Cancelled, "已取消登录" },
            { LoginErrorCodes.NoCachedLogin, "还没有登录 OY-Play" },
            { LoginErrorCodes.Expired, "配对码已过期，请重新发起登录" },
            { LoginErrorCodes.Denied, "你已在授权页拒绝了本次登录" },
            { LoginErrorCodes.NetworkError, "网络连接失败，请检查网络后重试" },
            { LoginErrorCodes.UnexpectedResponse, "平台返回了无法识别的响应，请稍后重试" },
            { LoginErrorCodes.LoginInvalid, "登录状态已失效，请重新登录" },
            { LoginErrorCodes.GameNotInLibrary, "请先将本游戏加入 OY-Play 游戏库" },
            { LoginErrorCodes.CdkeyRequired, "本游戏需要先在 OY-Play 兑换 CDKey 加入游戏库" },
            { LoginErrorCodes.UserBanned, "你的 OY-Play 账号已被封禁" },
            { LoginErrorCodes.GameUnavailable, "游戏当前不可用" },
            { LoginErrorCodes.GameNotFound, "游戏不存在或已下架" },
            { LoginErrorCodes.RateLimited, "操作过于频繁，请稍后再试" },
            { "http_error", "请求失败（HTTP {status}），请稍后重试" },
            { "login.title", "登录 OY-Play" },
            { "login.hint", "在浏览器中确认授权，即可使用云存档等平台功能" },
            { "login.codeLabel", "配对码" },
            { "login.openBrowser", "打开浏览器并授权" },
            { "login.waiting", "等待你在浏览器中确认…" },
            { "login.manualHint", "浏览器没有打开？访问 {site} 并输入上面的配对码" },
            { "login.cancel", "取消" },
            { "login.retry", "重试" },
            { "login.failed", "登录失败：{message}" },
            { "login.startFailed", "无法发起登录：{message}" },
        };

        private static readonly Dictionary<string, string> EnglishTexts = new Dictionary<string, string>
        {
            { LoginErrorCodes.LoginUnavailable, "OY-Play sign-in is not available right now" },
            { LoginErrorCodes.Cancelled, "Sign-in cancelled" },
            { LoginErrorCodes.NoCachedLogin, "Not signed in to OY-Play yet" },
            { LoginErrorCodes.Expired, "The pairing code expired. Please start again." },
            { LoginErrorCodes.Denied, "You declined this sign-in on the authorization page" },
            { LoginErrorCodes.NetworkError, "Network error. Check your connection and try again." },
            { LoginErrorCodes.UnexpectedResponse, "The platform returned an unexpected response. Please try again later." },
            { LoginErrorCodes.LoginInvalid, "Your sign-in is no longer valid. Please sign in again." },
            { LoginErrorCodes.GameNotInLibrary, "Add this game to your OY-Play library first" },
            { LoginErrorCodes.CdkeyRequired, "This game must be redeemed with a CDKey on OY-Play before signing in" },
            { LoginErrorCodes.UserBanned, "Your OY-Play account has been banned" },
            { LoginErrorCodes.GameUnavailable, "This game is currently unavailable" },
            { LoginErrorCodes.GameNotFound, "Game not found or taken down" },
            { LoginErrorCodes.RateLimited, "Too many requests. Please try again later." },
            { "http_error", "Request failed (HTTP {status}). Please try again later." },
            { "login.title", "Sign in to OY-Play" },
            { "login.hint", "Approve in your browser to enable cloud saves and other platform features" },
            { "login.codeLabel", "Pairing code" },
            { "login.openBrowser", "Open browser and approve" },
            { "login.waiting", "Waiting for approval in your browser…" },
            { "login.manualHint", "Browser didn't open? Visit {site} and enter the pairing code above" },
            { "login.cancel", "Cancel" },
            { "login.retry", "Retry" },
            { "login.failed", "Sign-in failed: {message}" },
            { "login.startFailed", "Couldn't start sign-in: {message}" },
        };

        /// <summary>取文案：locale 为 zh-CN 用中文，其余用英文；未知 key 返回 null。</summary>
        public static string Get(string locale, string key)
        {
            string text;
            return key != null && Table(locale).TryGetValue(key, out text) ? text : null;
        }

        /// <summary>取文案并把第一个占位符换成 value；未知 key 返回 null。</summary>
        public static string Format(string locale, string key, string placeholder, string value)
        {
            string text = Get(locale, key);
            return text == null ? null : text.Replace(placeholder, value ?? string.Empty);
        }

        /// <summary>按错误码取给玩家看的提示（http_状态码 为没有 error_code 的失败）；没有对应文案时返回 null。</summary>
        public static string ForLoginError(string locale, string errorCode, int httpStatusCode = 0)
        {
            if (string.IsNullOrEmpty(errorCode))
            {
                return null;
            }
            if (errorCode.StartsWith("http_", StringComparison.Ordinal))
            {
                return Get(locale, "http_error")?.Replace(Status, httpStatusCode.ToString());
            }
            return Get(locale, errorCode);
        }

        private static Dictionary<string, string> Table(string locale)
        {
            return locale == Chinese ? ChineseTexts : EnglishTexts;
        }
    }

    /// <summary>拼接授权确认页地址。纯函数，便于测试。</summary>
    internal static class OYPlayLoginUrls
    {
        /// <summary>
        /// 优先使用平台下发的站内路径（必须以单个 / 开头，拒绝 //host 这类协议相对地址），
        /// 否则用配对码拼接 SDK 内置的确认页路径。
        /// </summary>
        internal static string BuildVerificationUrl(string siteBase, string verificationPath, string userCode)
        {
            string site = (siteBase ?? string.Empty).TrimEnd('/');
            if (!string.IsNullOrEmpty(verificationPath) && verificationPath.StartsWith("/", StringComparison.Ordinal) && !verificationPath.StartsWith("//", StringComparison.Ordinal))
            {
                return site + verificationPath;
            }
            return site + OYPlayEndpoints.LoginPath + "?code=" + Uri.EscapeDataString(userCode ?? string.Empty);
        }

        /// <summary>去掉地址中的查询串，得到供玩家手动访问的站点地址。</summary>
        internal static string StripQuery(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                return string.Empty;
            }
            int index = url.IndexOf('?');
            return index < 0 ? url : url.Substring(0, index);
        }
    }

    // ── SDK 登录的请求与响应模型（协议「3.1」）──────────────────────────────

    /// <summary>申请配对的请求体：设备信息只用于在授权确认页与授权管理页向玩家展示。</summary>
    internal sealed class LoginCreateRequest
    {
        [JsonProperty("device_id")]
        public string DeviceId { get; set; }

        [JsonProperty("device_name")]
        public string DeviceName { get; set; }

        [JsonProperty("platform")]
        public string Platform { get; set; }

        [JsonProperty("sdk_version")]
        public string SdkVersion { get; set; }
    }

    /// <summary>轮询配对结果的请求体。</summary>
    internal sealed class LoginPollRequest
    {
        [JsonProperty("request_token")]
        public string RequestToken { get; set; }
    }

    /// <summary>凭登录凭证换会话的请求体：上报当前平台与 SDK 版本，写入会话行。</summary>
    internal sealed class LoginSessionRequest
    {
        [JsonProperty("platform")]
        public string Platform { get; set; }

        [JsonProperty("sdk_version")]
        public string SdkVersion { get; set; }
    }

    /// <summary>申请配对的响应 data。</summary>
    internal sealed class LoginCreateData
    {
        [JsonProperty("request_token")]
        public string RequestToken { get; set; }

        [JsonProperty("user_code")]
        public string UserCode { get; set; }

        [JsonProperty("verification_path")]
        public string VerificationPath { get; set; }

        [JsonProperty("expires_in")]
        public long ExpiresInSeconds { get; set; }

        [JsonProperty("interval")]
        public int IntervalSeconds { get; set; }
    }

    /// <summary>游戏登录凭证（协议「3.1」）：限定于本游戏，可落盘缓存。</summary>
    internal sealed class LoginCredentialData
    {
        [JsonProperty("credential")]
        public string Credential { get; set; }

        [JsonProperty("expires_at")]
        public long ExpiresAtUnixSeconds { get; set; }
    }

    /// <summary>轮询配对结果的响应 data：status 为 pending / denied / approved。</summary>
    internal sealed class LoginPollData
    {
        [JsonProperty("status")]
        public string Status { get; set; }

        [JsonProperty("login")]
        public LoginCredentialData Login { get; set; }

        [JsonProperty("session")]
        public RefreshedSession Session { get; set; }

        [JsonProperty("player")]
        public PlayerInfo Player { get; set; }
    }

    /// <summary>凭登录凭证换会话的响应 data。</summary>
    internal sealed class LoginSessionData
    {
        [JsonProperty("session")]
        public RefreshedSession Session { get; set; }

        [JsonProperty("player")]
        public PlayerInfo Player { get; set; }

        [JsonProperty("login")]
        public LoginCredentialData Login { get; set; }
    }

    /// <summary>落盘的登录缓存：只含游戏登录凭证与展示信息，不含会话 token。</summary>
    internal sealed class LoginCacheRecord
    {
        /// <summary>缓存格式版本；不认识的版本按没有缓存处理。</summary>
        internal const int CurrentVersion = 1;

        /// <summary>设备名的长度上限（与平台存储上限一致，超出部分不上报）。</summary>
        internal const int DeviceNameMaxLength = 64;

        [JsonProperty("v")]
        public int Version { get; set; } = CurrentVersion;

        [JsonProperty("game_id")]
        public long GameId { get; set; }

        /// <summary>SDK 首次登录时生成的随机设备标识（不是硬件指纹），用于在授权页与授权管理页区分设备。</summary>
        [JsonProperty("device_id")]
        public string DeviceId { get; set; }

        [JsonProperty("device_name")]
        public string DeviceName { get; set; }

        [JsonProperty("credential")]
        public string Credential { get; set; }

        [JsonProperty("expires_at")]
        public long ExpiresAtUnixSeconds { get; set; }

        [JsonProperty("player")]
        public PlayerInfo Player { get; set; }

        /// <summary>解析并校验缓存内容；内容不是合法缓存时返回 null。纯函数，便于测试。</summary>
        internal static LoginCacheRecord Parse(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return null;
            }
            LoginCacheRecord record;
            try
            {
                record = JsonConvert.DeserializeObject<LoginCacheRecord>(json);
            }
            catch (Exception)
            {
                return null;
            }
            if (record == null || record.Version != CurrentVersion || record.GameId <= 0 || string.IsNullOrEmpty(record.Credential))
            {
                return null;
            }
            return record;
        }
    }
}
