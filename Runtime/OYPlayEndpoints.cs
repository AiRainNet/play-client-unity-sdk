namespace OYPlay
{
    /// <summary>
    /// SDK 内置的平台标识与端点，集中定义以便平台改名或迁移时一处修改。
    ///
    /// 由 OY-Play 客户端启动时，启动上下文的 OY_API_BASE 始终优先；这里的默认值只用于
    /// 未由客户端启动时的 SDK 登录（协议「3.1」），可经 <see cref="OYPlayOptions"/> 覆盖（联调环境）。
    /// </summary>
    public static class OYPlayEndpoints
    {
        /// <summary>平台展示名称。</summary>
        public const string PlatformName = "OY-Play";

        /// <summary>平台 API 基址（不带末尾斜杠）。</summary>
        public const string DefaultApiBase = "https://play.airain.net/api/v1";

        /// <summary>平台站点基址（不带末尾斜杠）：SDK 登录的授权确认页在站点上。</summary>
        public const string DefaultSiteBase = "https://play.airain.net";

        /// <summary>授权确认页路径；平台未下发 verification_path 时按它拼接配对码。</summary>
        public const string LoginPath = "/sdk-login";
    }

    /// <summary>
    /// SDK 初始化选项（均可省略）。只在游戏未由 OY-Play 客户端启动、走 SDK 登录时生效。
    /// </summary>
    public sealed class OYPlayOptions
    {
        /// <summary>SDK 登录使用的平台 API 基址；默认 <see cref="OYPlayEndpoints.DefaultApiBase"/>。</summary>
        public string ApiBase { get; set; }

        /// <summary>SDK 登录使用的平台站点基址；默认 <see cref="OYPlayEndpoints.DefaultSiteBase"/>。</summary>
        public string SiteBase { get; set; }
    }
}
