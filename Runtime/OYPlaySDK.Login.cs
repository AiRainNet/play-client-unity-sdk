using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;

namespace OYPlay
{
    /// <summary>
    /// 浏览器授权提示：SDK 已向平台申请配对码并开始轮询，游戏把它交给界面展示。
    /// 玩家在浏览器完成授权后 Completion 完成；关闭界面时调用 Cancel。
    /// </summary>
    public sealed class BrowserLoginPrompt
    {
        private readonly CancellationTokenSource _cancellation = new CancellationTokenSource();
        private readonly string _pollUrl = string.Empty;
        private readonly string _pollBody = string.Empty;
        private readonly long _deadlineUnixSeconds;

        internal BrowserLoginPrompt(long gameId, string apiBase, LoginCreateData data, string siteBase, string deviceId, string deviceName)
        {
            GameId = gameId;
            ApiBase = apiBase;
            DeviceId = deviceId;
            DeviceName = deviceName;
            _pollUrl = apiBase + "/sdk/games/" + gameId + "/login/poll";
            _pollBody = JsonConvert.SerializeObject(new LoginPollRequest { RequestToken = data.RequestToken });
            UserCode = data.UserCode;
            VerificationUrl = OYPlayLoginUrls.BuildVerificationUrl(siteBase, data.VerificationPath, data.UserCode);
            ManualUrl = OYPlayLoginUrls.StripQuery(VerificationUrl);
            ExpiresAtUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + Math.Max(1, data.ExpiresInSeconds);
            _deadlineUnixSeconds = ExpiresAtUnixSeconds;
            // 下限 1 秒：平台若下发 0 会让轮询变成死循环
            PollIntervalSeconds = Math.Max(1, data.IntervalSeconds > 0 ? data.IntervalSeconds : OYPlaySDK.Login.DefaultPollIntervalSeconds);
        }

        private BrowserLoginPrompt(LoginResult notStarted)
        {
            IsStarted = false;
            Completion = Task.FromResult(notStarted);
        }

        /// <summary>本次配对是否已向平台发起。为 false 表示当前不能登录（例如已经登录），Completion 已直接给出结果。</summary>
        public bool IsStarted { get; private set; } = true;

        /// <summary>展示给玩家的配对码，形如 ABCD-EFGH。</summary>
        public string UserCode { get; private set; }

        /// <summary>授权确认页地址（已带配对码），用 OpenBrowser 打开。</summary>
        public string VerificationUrl { get; private set; }

        /// <summary>不带配对码的站点地址：浏览器无法自动打开时，请玩家手动访问并输入配对码。</summary>
        public string ManualUrl { get; private set; }

        /// <summary>配对码过期时间（Unix 秒）。</summary>
        public long ExpiresAtUnixSeconds { get; private set; }

        /// <summary>平台建议的轮询间隔（秒）。</summary>
        public int PollIntervalSeconds { get; private set; }

        /// <summary>登录结果：玩家授权成功、拒绝、配对过期、请求失败或玩家取消时完成（不抛异常）。</summary>
        public Task<LoginResult> Completion { get; private set; }

        internal long GameId { get; }
        internal string ApiBase { get; }
        internal string DeviceId { get; }
        internal string DeviceName { get; }

        /// <summary>在系统默认浏览器中打开授权确认页。</summary>
        public void OpenBrowser()
        {
            if (IsStarted && !string.IsNullOrEmpty(VerificationUrl))
            {
                Application.OpenURL(VerificationUrl);
            }
        }

        /// <summary>玩家关闭了登录界面：停止轮询，Completion 以「已取消」完成。</summary>
        public void Cancel()
        {
            _cancellation.Cancel();
        }

        /// <summary>当前不能登录：返回一个未发起配对的提示，界面照常 await Completion 即可。</summary>
        internal static BrowserLoginPrompt NotStarted(LoginResult result)
        {
            return new BrowserLoginPrompt(result);
        }

        internal void Start()
        {
            Completion = PollUntilCompleteAsync();
        }

        private async Task<LoginResult> PollUntilCompleteAsync()
        {
            try
            {
                while (true)
                {
                    if (_cancellation.IsCancellationRequested)
                    {
                        return LoginResult.CancelledResult();
                    }
                    if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= _deadlineUnixSeconds)
                    {
                        return LoginResult.FailWithText(LoginErrorCodes.Expired);
                    }
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(PollIntervalSeconds), _cancellation.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        return LoginResult.CancelledResult();
                    }
                    LoginPollData data;
                    try
                    {
                        data = (await OYPlaySDK.SendRequestAsync<LoginPollData>("POST", _pollUrl, null, _pollBody, false)).Data;
                    }
                    catch (OYPlayHttpException error)
                    {
                        // 配对失效、已被处理等 4xx 是终态；网络错误、5xx 与限流不是，继续轮询到截止时间。
                        if (error.StatusCode >= 400 && error.StatusCode < 500 && error.StatusCode != 429 && error.StatusCode != 408)
                        {
                            return LoginResult.FromHttpException(error);
                        }
                        continue;
                    }
                    string status = data != null ? data.Status : null;
                    if (status == "pending" || status == null)
                    {
                        continue;
                    }
                    if (status == "denied")
                    {
                        return LoginResult.FailWithText(LoginErrorCodes.Denied);
                    }
                    if (status == "approved")
                    {
                        return OYPlaySDK.CompleteBrowserLogin(this, data);
                    }
                    return LoginResult.FailWithText(LoginErrorCodes.UnexpectedResponse);
                }
            }
            finally
            {
                OYPlaySDK.Login.NotifyFinished();
            }
        }
    }

    /// <summary>SDK 登录的交互界面。LoginUI 示例提供默认实现；游戏也可自行实现并赋给 OYPlaySDK.Login.UI。</summary>
    public interface IOYPlayLoginUI
    {
        /// <summary>
        /// 运行完整的交互式登录并返回结果：用 <see cref="OYPlaySDK.Login.BeginBrowserLoginAsync"/> 取得提示对象并展示，
        /// 玩家关闭界面时调用 <see cref="BrowserLoginPrompt.Cancel"/>。
        /// </summary>
        Task<LoginResult> ShowAsync();
    }

    public static partial class OYPlaySDK
    {
        /// <summary>
        /// SDK 登录（PROTOCOL.md「3.1」）：游戏未由 OY-Play 客户端启动时，经平台接口取得玩家会话。
        /// 客户端启动仍是第一优先级——存在启动上下文时本模块不可用，一切以客户端结果为准。
        ///
        /// 用法：启动时先 <see cref="RestoreAsync"/>（缓存凭证静默换会话，无界面）；未成功再
        /// <see cref="InteractiveAsync"/>（SDK 自带登录界面，或用 <see cref="BeginBrowserLoginAsync"/> 自行绘制）。
        ///
        /// 平台登录凭证不会交给游戏：玩家只在浏览器的平台授权页里登录与确认，SDK 拿到的是限定于本游戏的
        /// 「游戏登录凭证」（服务端可吊销、滑动过期）。它是 SDK 唯一落盘的凭据；会话 token 仍只在内存。
        /// </summary>
        public static class Login
        {
            /// <summary>平台未下发轮询间隔时的默认值（秒）。</summary>
            internal const int DefaultPollIntervalSeconds = 3;

            private static int _inFlight;

            /// <summary>SDK 登录的交互界面。导入 LoginUI 示例后自动注册；游戏也可自行实现并在调用 InteractiveAsync 前赋值。</summary>
            public static IOYPlayLoginUI UI { get; set; }

            /// <summary>当前是否能发起 SDK 登录（未由客户端启动，且内置游戏 ID 有效）。</summary>
            public static bool IsAvailable
            {
                get
                {
                    long gameId;
                    string apiBase;
                    return TryGetLoginContext(out gameId, out apiBase);
                }
            }

            /// <summary>是否有登录流程正在进行（浏览器授权等待玩家确认）。</summary>
            public static bool IsInProgress
            {
                get { return Volatile.Read(ref _inFlight) == 1; }
            }

            /// <summary>本地是否有登录缓存（已登录时同样为 true）。存在不代表仍有效，以 RestoreAsync 的结果为准。</summary>
            public static bool HasCachedLogin
            {
                get
                {
                    long gameId;
                    string apiBase;
                    string siteBase;
                    GetLoginEndpoints(out gameId, out apiBase, out siteBase);
                    return gameId > 0 && LoginCacheStore.Load(gameId) != null;
                }
            }

            /// <summary>
            /// 用缓存的登录凭证静默恢复会话：不显示任何界面。
            /// 没有缓存、凭证已失效（本地缓存随之清除）、游戏不在玩家游戏库或网络异常时返回失败结果，不抛异常。
            /// </summary>
            public static async Task<LoginResult> RestoreAsync()
            {
                LoginResult blocked = CheckCanStartLogin();
                if (blocked != null)
                {
                    return blocked;
                }
                long gameId;
                string apiBase;
                string siteBase;
                GetLoginEndpoints(out gameId, out apiBase, out siteBase);
                LoginCacheRecord cache = LoginCacheStore.Load(gameId);
                if (cache == null)
                {
                    return LoginResult.FailWithText(LoginErrorCodes.NoCachedLogin);
                }
                return await ExchangeLoginSessionAsync(cache, apiBase);
            }

            /// <summary>
            /// 交互式登录：显示 SDK 自带登录界面（需导入 LoginUI 示例，或先把自定义实现赋给 UI）。
            /// 玩家取消、拒绝授权或失败时返回对应的 LoginResult，不抛异常；未注册登录界面时抛 OYPlayException。
            /// </summary>
            public static async Task<LoginResult> InteractiveAsync()
            {
                LoginResult blocked = CheckCanStartLogin();
                if (blocked != null)
                {
                    return blocked;
                }
                IOYPlayLoginUI ui = UI;
                if (ui == null)
                {
                    throw new OYPlayException("未注册 SDK 登录界面：请在 Package Manager 中导入 OYPlay SDK 的 LoginUI 示例，或调用 Login.BeginBrowserLoginAsync 用游戏自己的界面完成登录");
                }
                return await ui.ShowAsync();
            }

            /// <summary>
            /// 发起浏览器授权（供游戏自绘界面）：向平台申请配对码并开始轮询，返回的提示对象用于展示配对码、
            /// 打开授权页与等待结果。同一时间只允许一个登录流程。
            /// 平台不可达时抛 OYPlayHttpException（StatusCode 为 0）；已经登录或当前不能登录时返回 IsStarted 为 false 的提示。
            /// </summary>
            public static async Task<BrowserLoginPrompt> BeginBrowserLoginAsync()
            {
                LoginResult blocked = CheckCanStartLogin();
                if (blocked != null)
                {
                    return BrowserLoginPrompt.NotStarted(blocked);
                }
                if (Interlocked.CompareExchange(ref _inFlight, 1, 0) != 0)
                {
                    throw new OYPlayException("已有一个登录流程正在进行");
                }
                try
                {
                    long gameId;
                    string apiBase;
                    string siteBase;
                    GetLoginEndpoints(out gameId, out apiBase, out siteBase);
                    LoginCreateData data = await CreateLoginRequestAsync(gameId, apiBase);
                    if (data == null || string.IsNullOrEmpty(data.RequestToken) || string.IsNullOrEmpty(data.UserCode))
                    {
                        throw new OYPlayHttpException(0, "平台返回的配对响应不完整", LoginErrorCodes.UnexpectedResponse);
                    }
                    BrowserLoginPrompt prompt = new BrowserLoginPrompt(gameId, apiBase, data, siteBase, ResolveDeviceId(gameId), CurrentDeviceName());
                    prompt.Start();
                    return prompt;
                }
                catch (Exception)
                {
                    NotifyFinished();
                    throw;
                }
            }

            /// <summary>
            /// 注销 SDK 登录：向平台吊销本设备的游戏登录凭证（经它换发的会话随之失效）并清除本地缓存，SDK 回到未登录状态。
            /// 只作用于 SDK 登录——由客户端启动注入的会话由客户端管理，本方法不改动它。
            /// 返回是否处理了一次 SDK 登录。平台不可达时只清除本地缓存，平台侧凭证在过期前仍有效，可在站点的「游戏登录授权」中撤销。
            /// </summary>
            public static async Task<bool> LogoutAsync()
            {
                long gameId;
                string apiBase;
                string siteBase;
                GetLoginEndpoints(out gameId, out apiBase, out siteBase);
                if (gameId <= 0)
                {
                    return false;
                }
                LoginCacheRecord cache = LoginCacheStore.Load(gameId);
                if (cache == null && !IsSessionFromSdkLogin)
                {
                    return false;
                }
                if (cache != null)
                {
                    try
                    {
                        await SendRequestAsync<object>("DELETE", apiBase + "/sdk/games/" + gameId + "/login",
                            new[] { new KeyValuePair<string, string>(LoginHeader, cache.Credential) }, null, false);
                    }
                    catch (OYPlayException)
                    {
                        // 网络异常或凭证已失效：本地缓存照常清除
                    }
                    LoginCacheStore.Delete(gameId);
                }
                EndSdkLoginSession();
                return true;
            }

            internal static void NotifyFinished()
            {
                Interlocked.Exchange(ref _inFlight, 0);
            }
        }

        // ── SDK 登录的内部实现（被 Login 与 BrowserLoginPrompt 调用）──────────────

        /// <summary>读取 SDK 登录使用的端点：游戏内置的游戏 ID、平台 API 基址与站点基址（任何状态下都可读）。</summary>
        internal static void GetLoginEndpoints(out long gameId, out string apiBase, out string siteBase)
        {
            lock (Gate)
            {
                gameId = _expectedGameId;
                apiBase = _loginApiBase;
                siteBase = _siteBase;
            }
        }

        /// <summary>SDK 登录是否可用：仅当游戏未由客户端启动、且内置游戏 ID 有效。</summary>
        internal static bool TryGetLoginContext(out long gameId, out string apiBase)
        {
            lock (Gate)
            {
                gameId = _expectedGameId;
                apiBase = _loginApiBase;
                return Status == LaunchStatus.NotLaunchedByClient && gameId > 0 && !string.IsNullOrEmpty(apiBase);
            }
        }

        /// <summary>当前会话是否来自 SDK 登录。</summary>
        internal static bool IsSessionFromSdkLogin
        {
            get
            {
                lock (Gate)
                {
                    return Status == LaunchStatus.Ready && _sessionSource == SessionSource.SdkLogin;
                }
            }
        }

        /// <summary>登录流程开始前的状态检查：已登录直接返回成功；不能登录的情况返回 login_unavailable；可以开始返回 null。</summary>
        internal static LoginResult CheckCanStartLogin()
        {
            lock (Gate)
            {
                if (Status == LaunchStatus.Ready)
                {
                    return LoginResult.Ok(null);
                }
                if (Status != LaunchStatus.NotLaunchedByClient || _expectedGameId <= 0)
                {
                    return LoginResult.FailWithText(LoginErrorCodes.LoginUnavailable);
                }
                return null;
            }
        }

        /// <summary>结束 SDK 登录的会话并回到未登录状态；会话来自客户端启动时不动。</summary>
        internal static void EndSdkLoginSession()
        {
            lock (Gate)
            {
                if (_sessionSource == SessionSource.SdkLogin)
                {
                    ClearSessionLocked();
                    Status = LaunchStatus.NotLaunchedByClient;
                }
            }
        }

        /// <summary>POST sdk/games/{id}/login/requests：申请配对码（协议「3.1」）。平台不可达时抛 OYPlayHttpException。</summary>
        internal static async Task<LoginCreateData> CreateLoginRequestAsync(long gameId, string apiBase)
        {
            LoginCreateRequest payload = new LoginCreateRequest
            {
                DeviceId = ResolveDeviceId(gameId),
                DeviceName = CurrentDeviceName(),
                Platform = CurrentPlatform(),
                SdkVersion = "unity-" + Version,
            };
            Envelope<LoginCreateData> envelope = await SendRequestAsync<LoginCreateData>("POST", apiBase + "/sdk/games/" + gameId + "/login/requests", null, JsonConvert.SerializeObject(payload), false);
            return envelope.Data;
        }

        /// <summary>POST sdk/games/{id}/session：凭缓存的游戏登录凭证换取会话（协议「3.1」）。</summary>
        internal static async Task<LoginResult> ExchangeLoginSessionAsync(LoginCacheRecord cache, string apiBase)
        {
            string body = JsonConvert.SerializeObject(new LoginSessionRequest { Platform = CurrentPlatform(), SdkVersion = "unity-" + Version });
            try
            {
                Envelope<LoginSessionData> envelope = await SendRequestAsync<LoginSessionData>("POST", apiBase + "/sdk/games/" + cache.GameId + "/session",
                    new[] { new KeyValuePair<string, string>(LoginHeader, cache.Credential) }, body, false);
                LoginSessionData data = envelope.Data;
                if (data == null || data.Session == null || string.IsNullOrEmpty(data.Session.SessionToken))
                {
                    return LoginResult.FailWithText(LoginErrorCodes.UnexpectedResponse);
                }
                lock (Gate)
                {
                    // 换会话期间游戏被重新初始化（例如切换场景后重置了 SDK）：放弃本次结果
                    if (Status != LaunchStatus.NotLaunchedByClient || _expectedGameId != cache.GameId)
                    {
                        return LoginResult.FailWithText(LoginErrorCodes.LoginUnavailable);
                    }
                    EnsureLocaleLocked();
                    ApplySessionLocked(apiBase, cache.GameId, data.Session.SessionToken, data.Session.ExpiresAtUnixSeconds, data.Session.SessionExpiresAtUnixSeconds, SessionSource.SdkLogin);
                }
                if (data.Login != null && data.Login.ExpiresAtUnixSeconds > 0)
                {
                    cache.ExpiresAtUnixSeconds = data.Login.ExpiresAtUnixSeconds;
                }
                cache.Player = data.Player;
                LoginCacheStore.Save(cache);
                return LoginResult.Ok(data.Player);
            }
            catch (OYPlayHttpException error)
            {
                // 401：凭证无效、过期或已被吊销，丢弃缓存（下次走交互式登录）；403（不在库、封禁）时凭证仍有效，保留缓存。
                if (error.StatusCode == 401)
                {
                    LoginCacheStore.Delete(cache.GameId);
                }
                return LoginResult.FromHttpException(error);
            }
        }

        /// <summary>浏览器授权成功：写入会话、缓存登录凭证（协议「3.1」）。</summary>
        internal static LoginResult CompleteBrowserLogin(BrowserLoginPrompt prompt, LoginPollData data)
        {
            if (data == null || data.Login == null || string.IsNullOrEmpty(data.Login.Credential) || data.Session == null || string.IsNullOrEmpty(data.Session.SessionToken))
            {
                return LoginResult.FailWithText(LoginErrorCodes.UnexpectedResponse);
            }
            lock (Gate)
            {
                if (Status != LaunchStatus.NotLaunchedByClient || _expectedGameId != prompt.GameId)
                {
                    return LoginResult.FailWithText(LoginErrorCodes.LoginUnavailable);
                }
                EnsureLocaleLocked();
                ApplySessionLocked(prompt.ApiBase, prompt.GameId, data.Session.SessionToken, data.Session.ExpiresAtUnixSeconds, data.Session.SessionExpiresAtUnixSeconds, SessionSource.SdkLogin);
            }
            LoginCacheStore.Save(new LoginCacheRecord
            {
                GameId = prompt.GameId,
                DeviceId = prompt.DeviceId,
                DeviceName = prompt.DeviceName,
                Credential = data.Login.Credential,
                ExpiresAtUnixSeconds = data.Login.ExpiresAtUnixSeconds,
                Player = data.Player,
            });
            return LoginResult.Ok(data.Player);
        }

        /// <summary>未由客户端启动时没有 OY_LOCALE：按系统语言回落到平台支持的两种语言之一。调用方须持有 Gate。</summary>
        private static void EnsureLocaleLocked()
        {
            if (!string.IsNullOrEmpty(Locale))
            {
                return;
            }
            SystemLanguage language = Application.systemLanguage;
            bool chinese = language == SystemLanguage.Chinese || language == SystemLanguage.ChineseSimplified || language == SystemLanguage.ChineseTraditional;
            Locale = chinese ? OYPlayText.Chinese : OYPlayText.English;
        }

        /// <summary>设备标识：沿用本游戏已有缓存里的随机 ID，没有则新生成。不是硬件指纹，清除缓存即更换。</summary>
        private static string ResolveDeviceId(long gameId)
        {
            LoginCacheRecord existing = LoginCacheStore.Load(gameId);
            if (existing != null && !string.IsNullOrEmpty(existing.DeviceId))
            {
                return existing.DeviceId;
            }
            return Guid.NewGuid().ToString("N");
        }

        /// <summary>设备名（本机名称），展示在平台授权确认页与授权管理页，帮助玩家辨认是哪台设备在登录。</summary>
        private static string CurrentDeviceName()
        {
            string name = SystemInfo.deviceName ?? string.Empty;
            return name.Length > LoginCacheRecord.DeviceNameMaxLength ? name.Substring(0, LoginCacheRecord.DeviceNameMaxLength) : name;
        }

        /// <summary>上报平台的平台标识，与 OY-Play 客户端的取值一致（windows / macos / linux）。</summary>
        private static string CurrentPlatform()
        {
            switch (Application.platform)
            {
                case RuntimePlatform.WindowsPlayer:
                case RuntimePlatform.WindowsEditor:
                    return "windows";
                case RuntimePlatform.OSXPlayer:
                case RuntimePlatform.OSXEditor:
                    return "macos";
                case RuntimePlatform.LinuxPlayer:
                case RuntimePlatform.LinuxEditor:
                    return "linux";
                default:
                    return "unknown";
            }
        }
    }

    /// <summary>
    /// 游戏登录凭证的本地缓存：每个游戏一个文件，位于 Application.persistentDataPath/oyplay。
    /// 只缓存「游戏登录凭证」（协议「3.1」：限定本游戏、服务端可吊销、滑动过期），会话 token 从不落盘。
    /// 文件依赖操作系统对用户目录的访问权限保护；清除它只会让玩家下次重新登录。
    /// </summary>
    internal static class LoginCacheStore
    {
        private static readonly object FileGate = new object();

        private static string DirectoryPath
        {
            get { return Path.Combine(Application.persistentDataPath, "oyplay"); }
        }

        internal static string FilePath(long gameId)
        {
            return Path.Combine(DirectoryPath, "login-" + gameId + ".json");
        }

        /// <summary>读取缓存；文件不存在、无法读取或内容不合法时返回 null。</summary>
        internal static LoginCacheRecord Load(long gameId)
        {
            lock (FileGate)
            {
                try
                {
                    return LoginCacheRecord.Parse(File.ReadAllText(FilePath(gameId)));
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        /// <summary>写入缓存（先写临时文件再替换，避免写入中断留下半截文件）。失败时静默：本次登录只在内存中有效。</summary>
        internal static void Save(LoginCacheRecord record)
        {
            lock (FileGate)
            {
                try
                {
                    string path = FilePath(record.GameId);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    string temporary = path + ".tmp";
                    File.WriteAllText(temporary, JsonConvert.SerializeObject(record));
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                    File.Move(temporary, path);
                }
                catch (Exception)
                {
                    // 磁盘不可写等：不中断游戏
                }
            }
        }

        internal static void Delete(long gameId)
        {
            lock (FileGate)
            {
                try
                {
                    File.Delete(FilePath(gameId));
                }
                catch (Exception)
                {
                    // 文件不存在或无法删除：下次 RestoreAsync 会因凭证无效再次尝试清除
                }
            }
        }
    }
}
