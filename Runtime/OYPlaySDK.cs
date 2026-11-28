using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;

namespace OYPlay
{
    /// <summary>
    /// OY-Play 桌面游戏 SDK 入口（PROTOCOL.md「三」「四」）。
    ///
    /// - 初始化时按「三」的判定伪代码从环境变量解析启动上下文；由 OY-Play 客户端启动是第一优先级；
    /// - 未由客户端启动时，可经 <see cref="Login"/> 发起 SDK 登录取得会话（协议「3.1」）；
    /// - 就绪后可调用「四」的运行时接口（会话、云存档）；
    /// - 每次请求前自动续期（token 剩余不足 1 小时时调用 session/refresh 并替换内存 token）；
    /// - 会话 token 只保存在内存，不写文件、不输出日志；SDK 登录凭证是唯一落盘的凭据（见 Login）；
    /// - 401/403 后停止调用平台接口：客户端启动的会话降级为 Unavailable，SDK 登录的会话回到未登录状态；
    /// - 内部使用 UnityWebRequest，请在 Unity 主线程调用各异步方法。
    /// </summary>
    public static partial class OYPlaySDK
    {
        private const string SessionHeader = "X-OY-Game-Session";
        private const string LoginHeader = "X-OY-Game-Login";
        private const int RequestTimeoutSeconds = 15;

        /// <summary>本 SDK 的版本号，独立于协议版本；上报平台时写作 unity-版本号。</summary>
        public const string Version = "0.2.0";

        private static readonly object Gate = new object();

        /// <summary>当前会话的来源：客户端启动注入，或 SDK 登录换发。</summary>
        private enum SessionSource
        {
            None,
            LaunchContext,
            SdkLogin,
        }

        // 以下状态仅在主线程（或 Initialize 时）读写，锁用于防御性同步。
        private static string _apiBase = string.Empty;
        private static long _gameId;
        private static string _sessionToken = string.Empty; // 仅内存，不落盘、不打日志
        private static long _tokenExpiresAtUnixSeconds;
        private static long _sessionAbsoluteExpiresAtUnixSeconds;
        private static long _saveBaselineVersion;
        private static SessionSource _sessionSource;

        // SDK 登录配置：游戏内置的游戏 ID，以及未由客户端启动时使用的平台端点（见 Login）。
        private static long _expectedGameId;
        private static string _loginApiBase = string.Empty;
        private static string _siteBase = string.Empty;

        /// <summary>SDK 当前状态；Initialize 之前为 NotLaunchedByClient。</summary>
        public static LaunchStatus Status { get; private set; } = LaunchStatus.NotLaunchedByClient;

        /// <summary>玩家在平台选择的语言（如 zh-CN）；未提供时为空字符串（SDK 登录时按系统语言回落）。</summary>
        public static string Locale { get; private set; } = string.Empty;

        /// <summary>
        /// 从环境变量解析启动上下文并初始化 SDK。重复调用会重置全部内存状态。
        /// </summary>
        /// <param name="expectedGameId">游戏内置的游戏 ID（与开发者中心一致），用于校验启动上下文没有被其他游戏误用；未由客户端启动时 SDK 登录也使用它。</param>
        /// <param name="options">
        /// 未由客户端启动、走 SDK 登录时使用的平台端点，默认指向线上平台（见 OYPlayEndpoints）；
        /// 联调本地环境时传入。由客户端启动时启动上下文的 OY_API_BASE 始终优先，本参数不生效。
        /// </param>
        public static void Initialize(long expectedGameId, OYPlayOptions options = null)
        {
            LaunchContext context = LaunchContext.FromEnvironment(expectedGameId);
            lock (Gate)
            {
                ClearSessionLocked();
                Locale = context.Locale ?? string.Empty;
                Status = context.Status;
                _expectedGameId = expectedGameId;
                _loginApiBase = FirstNonEmpty(options == null ? null : options.ApiBase, OYPlayEndpoints.DefaultApiBase).TrimEnd('/');
                _siteBase = FirstNonEmpty(options == null ? null : options.SiteBase, OYPlayEndpoints.DefaultSiteBase).TrimEnd('/');

                if (context.Status == LaunchStatus.Ready && string.IsNullOrEmpty(context.ApiBase))
                {
                    // 协议未覆盖的防御性降级：缺少 OY_API_BASE 时无法调用运行时接口。
                    Status = LaunchStatus.Unavailable;
                    return;
                }
                if (context.Status != LaunchStatus.Ready)
                {
                    return;
                }
                _apiBase = context.ApiBase.TrimEnd('/');
                _gameId = context.GameId;
                _sessionToken = context.SessionToken;
                _tokenExpiresAtUnixSeconds = context.SessionExpiresAtUnixSeconds;
                _sessionSource = SessionSource.LaunchContext;
            }
        }

        /// <summary>GET /runtime/games/{gameId}/session：当前会话信息（玩家、会话类型、会话绝对过期时间）。</summary>
        /// <exception cref="OYPlayHttpException">HTTP 非 2xx 或信封 code != 1。</exception>
        /// <exception cref="OYPlayException">SDK 未就绪或续期响应异常。</exception>
        public static async Task<SessionInfo> GetSessionAsync()
        {
            Envelope<SessionInfo> envelope = await RequestAsync<SessionInfo>("GET", RuntimePath("/session"), null);
            long? absolute = envelope.Data != null ? envelope.Data.SessionExpiresAtUnixSeconds : null;
            if (absolute.HasValue)
            {
                lock (Gate)
                {
                    _sessionAbsoluteExpiresAtUnixSeconds = absolute.Value;
                }
            }
            return envelope.Data;
        }

        /// <summary>云存档接口（PROTOCOL.md「4.2」）。</summary>
        public static class CloudStorage
        {
            /// <summary>GET /runtime/games/{gameId}/bootstrap：读取玩家信息、云存档模式与当前存档（尚无存档时 Save 为 null）。</summary>
            public static async Task<BootstrapResult> LoadAsync()
            {
                Envelope<BootstrapResult> envelope = await RequestAsync<BootstrapResult>("GET", RuntimePath("/bootstrap"), null);
                CloudSave save = envelope.Data != null ? envelope.Data.Save : null;
                lock (Gate)
                {
                    _saveBaselineVersion = save != null ? save.Version : 0;
                }
                return envelope.Data;
            }

            /// <summary>
            /// POST /runtime/games/{gameId}/sync：上传本地存档，返回服务端最终采用的存档。
            /// SDK 以最近一次已知的服务端 version 作为冲突比较基准（首次为 0），成功后自动更新基准；
            /// 调用方必须以返回值覆盖本地存档（服务端胜时数据会被替换）。
            /// mode=disable 时服务端返回 409。
            /// </summary>
            public static async Task<CloudSave> SyncAsync(Dictionary<string, string> data)
            {
                if (data == null)
                {
                    throw new ArgumentNullException(nameof(data));
                }
                long baseline;
                lock (Gate)
                {
                    baseline = _saveBaselineVersion;
                }
                SyncRequest payload = new SyncRequest
                {
                    Data = data,
                    Version = baseline,
                    RecordedAtMs = NowUnixMilliseconds(),
                };
                Envelope<CloudSave> envelope = await RequestAsync<CloudSave>("POST", RuntimePath("/sync"), JsonConvert.SerializeObject(payload));
                if (envelope.Data != null)
                {
                    lock (Gate)
                    {
                        _saveBaselineVersion = envelope.Data.Version;
                    }
                }
                return envelope.Data;
            }

            /// <summary>PUT /runtime/games/{gameId}/mode：设置云存档模式（auto / disable），返回最终生效的模式。</summary>
            public static async Task<string> SetModeAsync(string mode)
            {
                if (mode != "auto" && mode != "disable")
                {
                    throw new OYPlayException("云存档模式必须是 auto 或 disable");
                }
                Envelope<ModeResult> envelope = await RequestAsync<ModeResult>("PUT", RuntimePath("/mode"), JsonConvert.SerializeObject(new ModeRequest { Mode = mode }));
                return envelope.Data != null && !string.IsNullOrEmpty(envelope.Data.Mode) ? envelope.Data.Mode : mode;
            }
        }

        /// <summary>构造运行时接口路径（协议「四」）。</summary>
        private static string RuntimePath(string suffix)
        {
            long gameId;
            lock (Gate)
            {
                gameId = _gameId;
            }
            return "/runtime/games/" + gameId + suffix;
        }

        /// <summary>带自动续期的请求入口。</summary>
        private static async Task<Envelope<T>> RequestAsync<T>(string method, string path, string bodyJson)
        {
            lock (Gate)
            {
                if (Status != LaunchStatus.Ready)
                {
                    throw new OYPlayException("OY-Play SDK 未就绪（当前状态 " + Status + "），无法调用平台接口");
                }
            }
            await RefreshTokenIfNearExpiryAsync();
            return await SendAsync<T>(method, path, bodyJson);
        }

        /// <summary>token 剩余不足 1 小时时续期并替换内存 token（协议「4.1」：必须持未过期 token 续期）。</summary>
        private static async Task RefreshTokenIfNearExpiryAsync()
        {
            bool needRefresh;
            lock (Gate)
            {
                needRefresh = LaunchContext.NeedsRefresh(_tokenExpiresAtUnixSeconds, NowUnixSeconds());
            }
            if (!needRefresh)
            {
                return;
            }
            Envelope<RefreshData> envelope = await SendAsync<RefreshData>("POST", RuntimePath("/session/refresh"), "{}");
            RefreshedSession session = envelope.Data != null ? envelope.Data.Session : null;
            if (session == null || string.IsNullOrEmpty(session.SessionToken))
            {
                throw new OYPlayException("会话续期响应缺少 session 数据");
            }
            lock (Gate)
            {
                _sessionToken = session.SessionToken;
                _tokenExpiresAtUnixSeconds = session.ExpiresAtUnixSeconds;
                _sessionAbsoluteExpiresAtUnixSeconds = session.SessionExpiresAtUnixSeconds;
            }
        }

        /// <summary>发送一次运行时请求并解析信封（不触发自动续期，避免递归）。</summary>
        private static async Task<Envelope<T>> SendAsync<T>(string method, string path, string bodyJson)
        {
            string apiBase;
            string token;
            lock (Gate)
            {
                apiBase = _apiBase;
                token = _sessionToken;
            }
            return await SendRequestAsync<T>(method, apiBase + path,
                string.IsNullOrEmpty(token) ? null : new[] { new KeyValuePair<string, string>(SessionHeader, token) }, bodyJson, true);
        }

        /// <summary>
        /// 发送一次请求并解析信封（不触发自动续期）。downgradeOnAuthFailure 为 true 时，401/403 会结束当前会话
        /// （运行时接口使用）；SDK 登录接口传 false——登录过程中的 401 只表示登录凭证无效，与会话无关。
        /// </summary>
        internal static async Task<Envelope<T>> SendRequestAsync<T>(string method, string url, KeyValuePair<string, string>[] headers, string bodyJson, bool downgradeOnAuthFailure)
        {
            byte[] bodyBytes = bodyJson == null ? null : Encoding.UTF8.GetBytes(bodyJson);
            using (UnityWebRequest request = new UnityWebRequest(url, method))
            {
                if (bodyBytes != null)
                {
                    request.uploadHandler = new UploadHandlerRaw(bodyBytes);
                }
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.SetRequestHeader("Accept", "application/json");
                if (headers != null)
                {
                    foreach (KeyValuePair<string, string> header in headers)
                    {
                        request.SetRequestHeader(header.Key, header.Value);
                    }
                }
                request.timeout = RequestTimeoutSeconds;

                AsyncOperation operation = request.SendWebRequest();
                TaskCompletionSource<bool> completion = new TaskCompletionSource<bool>();
                operation.completed += _ => completion.TrySetResult(true);
                await completion.Task;

                if (request.result == UnityWebRequest.Result.ConnectionError ||
                    request.result == UnityWebRequest.Result.DataProcessingError)
                {
                    // 网络错误（协议「4.6」5xx/网络异常由调用方自行重试）。
                    throw new OYPlayHttpException(0, "网络请求失败: " + request.error);
                }
                return ReadEnvelope<T>(request, downgradeOnAuthFailure);
            }
        }

        /// <summary>解析信封：HTTP 2xx 且 code==1 才成功。</summary>
        private static Envelope<T> ReadEnvelope<T>(UnityWebRequest request, bool downgradeOnAuthFailure)
        {
            int status = (int)request.responseCode;
            string text = request.downloadHandler != null ? request.downloadHandler.text : string.Empty;

            Envelope<T> envelope = null;
            try
            {
                envelope = JsonConvert.DeserializeObject<Envelope<T>>(text);
            }
            catch (Exception)
            {
                // 非 JSON 响应（如网关错误页）按无信封处理。
                envelope = null;
            }

            bool httpOk = status >= 200 && status < 300;
            if (httpOk && envelope != null && envelope.Code == 1)
            {
                return envelope;
            }

            if (downgradeOnAuthFailure)
            {
                EndSessionIfUnauthorized(status);
            }
            string message = envelope != null && !string.IsNullOrEmpty(envelope.Message)
                ? envelope.Message
                : (status > 0 ? "HTTP " + status : "无 HTTP 响应");
            string errorCode = envelope != null ? envelope.ErrorCode : null;
            throw new OYPlayHttpException(status, message, errorCode);
        }

        /// <summary>
        /// 401（会话无效/过期/被吊销）与 403（游戏不可用）后结束当前会话、停止调用平台接口：
        /// 客户端启动的会话降级为 Unavailable（需从客户端重新启动）；SDK 登录的会话回到未登录状态，
        /// 游戏可再调用 Login.RestoreAsync / Login.InteractiveAsync 重新登录。
        /// </summary>
        private static void EndSessionIfUnauthorized(int status)
        {
            if (status != 401 && status != 403)
            {
                return;
            }
            lock (Gate)
            {
                if (Status != LaunchStatus.Ready)
                {
                    return;
                }
                bool viaSdkLogin = _sessionSource == SessionSource.SdkLogin;
                ClearSessionLocked();
                Status = viaSdkLogin ? LaunchStatus.NotLaunchedByClient : LaunchStatus.Unavailable;
            }
        }

        /// <summary>清空会话相关的内存状态（登录配置不受影响）。调用方须持有 Gate。</summary>
        private static void ClearSessionLocked()
        {
            _apiBase = string.Empty;
            _gameId = 0;
            _sessionToken = string.Empty;
            _tokenExpiresAtUnixSeconds = 0;
            _sessionAbsoluteExpiresAtUnixSeconds = 0;
            _saveBaselineVersion = 0;
            _sessionSource = SessionSource.None;
        }

        /// <summary>把换发得到的会话写入内存并进入就绪状态。调用方须持有 Gate。</summary>
        private static void ApplySessionLocked(string apiBase, long gameId, string sessionToken, long tokenExpiresAtUnixSeconds, long sessionExpiresAtUnixSeconds, SessionSource source)
        {
            _apiBase = apiBase;
            _gameId = gameId;
            _sessionToken = sessionToken;
            _tokenExpiresAtUnixSeconds = tokenExpiresAtUnixSeconds;
            _sessionAbsoluteExpiresAtUnixSeconds = sessionExpiresAtUnixSeconds;
            _saveBaselineVersion = 0;
            _sessionSource = source;
            Status = LaunchStatus.Ready;
        }

        private static string FirstNonEmpty(string value, string fallback)
        {
            return string.IsNullOrEmpty(value) ? fallback : value;
        }

        private static long NowUnixSeconds()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        private static long NowUnixMilliseconds()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }
    }
}
