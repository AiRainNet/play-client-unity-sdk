using System.Collections.Generic;
using Newtonsoft.Json;

namespace OYPlay
{
    /// <summary>平台玩家信息。</summary>
    public sealed class PlayerInfo
    {
        /// <summary>OY-Play 平台用户 ID。</summary>
        [JsonProperty("id")]
        public long Id { get; set; }

        /// <summary>玩家在 OY-Play 上的昵称。</summary>
        [JsonProperty("nickname")]
        public string Nickname { get; set; }
    }

    /// <summary>当前会话信息（GET session，协议「4.1」）。</summary>
    public sealed class SessionInfo
    {
        /// <summary>游戏 ID。</summary>
        [JsonProperty("game_id")]
        public long GameId { get; set; }

        /// <summary>玩家信息。</summary>
        [JsonProperty("player")]
        public PlayerInfo Player { get; set; }

        /// <summary>会话类型：local（桌面游戏）或 deployment（平台部署的网页游戏）。</summary>
        [JsonProperty("kind")]
        public string Kind { get; set; }

        /// <summary>会话绝对过期时间（Unix 秒），仅 local 会话返回；可能为 null。</summary>
        [JsonProperty("session_expires_at")]
        public long? SessionExpiresAtUnixSeconds { get; set; }
    }

    /// <summary>云存档快照（协议「4.2」）。</summary>
    public sealed class CloudSave
    {
        /// <summary>存档槽位，当前固定为 default。</summary>
        [JsonProperty("slot_name")]
        public string SlotName { get; set; }

        /// <summary>存档键值数据。</summary>
        [JsonProperty("data")]
        public Dictionary<string, string> Data { get; set; }

        /// <summary>云端版本号；客户端应以它作为下次同步的基准。</summary>
        [JsonProperty("version")]
        public long Version { get; set; }

        /// <summary>胜出数据记录时间（Unix 毫秒）。</summary>
        [JsonProperty("recorded_at_ms")]
        public long RecordedAtMs { get; set; }
    }

    /// <summary>启动引导结果（GET bootstrap，协议「4.2」）。</summary>
    public sealed class BootstrapResult
    {
        /// <summary>游戏 ID。</summary>
        [JsonProperty("game_id")]
        public long GameId { get; set; }

        /// <summary>云存档模式：auto（同步开启）或 disable（玩家关闭了云同步）。</summary>
        [JsonProperty("mode")]
        public string Mode { get; set; }

        /// <summary>当前云存档；尚无存档时为 null。</summary>
        [JsonProperty("save")]
        public CloudSave Save { get; set; }

        /// <summary>玩家信息。</summary>
        [JsonProperty("player")]
        public PlayerInfo Player { get; set; }
    }

    /// <summary>续期后的新会话 token（POST session/refresh，协议「4.1」）。</summary>
    public sealed class RefreshedSession
    {
        /// <summary>新 token；仅内存使用，切勿写盘或输出日志。</summary>
        [JsonProperty("session_token")]
        public string SessionToken { get; set; }

        /// <summary>新 token 过期时间（Unix 秒）。</summary>
        [JsonProperty("expires_at")]
        public long ExpiresAtUnixSeconds { get; set; }

        /// <summary>会话绝对过期时间（Unix 秒）；新 token 不会晚于它。</summary>
        [JsonProperty("session_expires_at")]
        public long SessionExpiresAtUnixSeconds { get; set; }

        /// <summary>游戏 ID。</summary>
        [JsonProperty("game_id")]
        public long GameId { get; set; }
    }

    /// <summary>通用响应信封（协议「二」）：code==1 才表示成功。</summary>
    internal sealed class Envelope<T>
    {
        [JsonProperty("code")]
        public int Code { get; set; }

        [JsonProperty("message")]
        public string Message { get; set; }

        [JsonProperty("error_code")]
        public string ErrorCode { get; set; }

        [JsonProperty("data")]
        public T Data { get; set; }
    }

    /// <summary>云存档同步请求体（协议「4.2」）。</summary>
    internal sealed class SyncRequest
    {
        [JsonProperty("data")]
        public Dictionary<string, string> Data { get; set; }

        /// <summary>客户端已知的云端版本基准。</summary>
        [JsonProperty("version")]
        public long Version { get; set; }

        /// <summary>本地数据记录时间（Unix 毫秒）。</summary>
        [JsonProperty("recorded_at_ms")]
        public long RecordedAtMs { get; set; }
    }

    /// <summary>设置云存档模式的请求体。</summary>
    internal sealed class ModeRequest
    {
        [JsonProperty("mode")]
        public string Mode { get; set; }
    }

    /// <summary>设置云存档模式的响应 data。</summary>
    internal sealed class ModeResult
    {
        [JsonProperty("mode")]
        public string Mode { get; set; }
    }

    /// <summary>会话续期响应 data。</summary>
    internal sealed class RefreshData
    {
        [JsonProperty("session")]
        public RefreshedSession Session { get; set; }
    }

    /// <summary>游戏内商品（协议「4.4」）。</summary>
    public sealed class GameProduct
    {
        [JsonProperty("id")]
        public long Id { get; set; }

        [JsonProperty("game_id")]
        public long GameId { get; set; }

        [JsonProperty("sku")]
        public string SKU { get; set; }

        /// <summary>consumable（可重复兑换）/ durable（永久）/ dlc（永久 + 密钥随许可证下发）。</summary>
        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("name_zh")]
        public string NameZh { get; set; }

        [JsonProperty("name_en")]
        public string NameEn { get; set; }

        [JsonProperty("description")]
        public string Description { get; set; }

        [JsonProperty("price_coins")]
        public long PriceCoins { get; set; }

        /// <summary>durable/dlc 商品当前玩家是否已拥有。</summary>
        [JsonProperty("owned")]
        public bool Owned { get; set; }
    }

    /// <summary>商品列表响应 data（协议「4.4」）。</summary>
    internal sealed class ProductListData
    {
        [JsonProperty("products")]
        public GameProduct[] Products { get; set; }

        [JsonProperty("player")]
        public PlayerInfo Player { get; set; }
    }

    /// <summary>当前玩家的一件有效权益（协议「4.4」）。</summary>
    public sealed class EntitlementItem
    {
        [JsonProperty("id")]
        public long Id { get; set; }

        [JsonProperty("product_id")]
        public long ProductId { get; set; }

        [JsonProperty("sku")]
        public string SKU { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("name_zh")]
        public string NameZh { get; set; }

        [JsonProperty("name_en")]
        public string NameEn { get; set; }
    }

    /// <summary>权益列表响应 data。</summary>
    internal sealed class EntitlementListData
    {
        [JsonProperty("entitlements")]
        public EntitlementItem[] Entitlements { get; set; }
    }

    /// <summary>许可证内的一件权益商品（协议「4.5」）。</summary>
    public sealed class LicenseProduct
    {
        [JsonProperty("sku")]
        public string SKU { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("name_zh")]
        public string NameZh { get; set; }

        [JsonProperty("name_en")]
        public string NameEn { get; set; }

        [JsonProperty("product_id")]
        public long ProductId { get; set; }
    }

    /// <summary>DRM 许可证（协议「4.5」）：只含权益清单，不含任何内容密钥。</summary>
    public sealed class LicensePayload
    {
        /// <summary>production 或 test。</summary>
        [JsonProperty("mode")]
        public string Mode { get; set; }

        /// <summary>测试许可证为 true（全量商品调试权益）。</summary>
        [JsonProperty("test")]
        public bool Test { get; set; }

        [JsonProperty("game_id")]
        public long GameId { get; set; }

        [JsonProperty("user_id")]
        public long UserId { get; set; }

        [JsonProperty("issued_at")]
        public long IssuedAtUnixSeconds { get; set; }

        /// <summary>过期时间（Unix 秒）；过期副本必须丢弃。</summary>
        [JsonProperty("expires_at")]
        public long ExpiresAtUnixSeconds { get; set; }

        /// <summary>false 时不得离线缓存。</summary>
        [JsonProperty("offline_allowed")]
        public bool OfflineAllowed { get; set; }

        [JsonProperty("products")]
        public LicenseProduct[] Products { get; set; }
    }

    /// <summary>许可证响应 data。</summary>
    internal sealed class LicenseData
    {
        [JsonProperty("license")]
        public LicensePayload License { get; set; }

        [JsonProperty("player")]
        public PlayerInfo Player { get; set; }
    }

    /// <summary>DLC 内容包下载地址响应 data（协议「4.4」）。</summary>
    internal sealed class DLCPackageData
    {
        [JsonProperty("url")]
        public string URL { get; set; }

        [JsonProperty("product_id")]
        public long ProductId { get; set; }
    }
}
