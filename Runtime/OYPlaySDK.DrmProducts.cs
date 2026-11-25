using System;
using System.Threading.Tasks;

namespace OYPlay
{
    /// <summary>
    /// OYPlaySDK 的商品与 DRM 模块（协议「4.4 商品与权益」「4.5 DRM 许可证」）。
    /// 与主类同文件分部实现：复用主类的请求通道（自动续期、401/403 降级）。
    /// </summary>
    public static partial class OYPlaySDK
    {
        /// <summary>游戏 DRM 未开启（404 drm_disabled）：游戏不应做任何门控。</summary>
        public sealed class OYPlayDRMDisabledException : OYPlayException
        {
            public OYPlayDRMDisabledException() : base("DRM is not enabled for this game") { }
        }

        /// <summary>游戏内商品与玩家权益（协议「4.4」）。兑换在站点侧完成，游戏侧只读与核销。</summary>
        public static class Products
        {
            /// <summary>本游戏已上架商品列表（含 durable/dlc 的 owned 标记）。</summary>
            public static async Task<GameProduct[]> ListAsync()
            {
                Envelope<ProductListData> envelope = await RequestAsync<ProductListData>("GET", RuntimePath("/products"), null);
                return envelope.Data != null && envelope.Data.Products != null ? envelope.Data.Products : new GameProduct[0];
            }

            /// <summary>当前玩家的有效权益（消耗型为待核销条目，每条对应一次兑换）。</summary>
            public static async Task<EntitlementItem[]> MyEntitlementsAsync()
            {
                Envelope<EntitlementListData> envelope = await RequestAsync<EntitlementListData>("GET", RuntimePath("/entitlements"), null);
                return envelope.Data != null && envelope.Data.Entitlements != null ? envelope.Data.Entitlements : new EntitlementItem[0];
            }

            /// <summary>
            /// 核销一件消耗型权益（服务端权威：游戏发放道具后调用）。
            /// 无待核销权益时平台返回 409（entitlement_not_available），以 OYPlayHttpException 抛出。
            /// </summary>
            public static async Task ConsumeAsync(long productId)
            {
                await RequestAsync<object>("POST", RuntimePath("/entitlements/" + productId + "/consume"), "{}");
            }

            /// <summary>
            /// 获取 DLC 内容包的短时效签名下载地址（协议「4.4」，需持有该 DLC 有效权益）。
            /// 未持有权益返回 403（dlc_not_entitled）。OY-Play 客户端统一下载管理上线前，
            /// 桌面游戏可用本地址自行下载；平台不接触任何内容密钥。
            /// </summary>
            public static async Task<string> GetDLCPackageURLAsync(long productId)
            {
                Envelope<DLCPackageData> envelope = await RequestAsync<DLCPackageData>("GET", RuntimePath("/products/" + productId + "/dlc/download"), null);
                return envelope.Data != null ? envelope.Data.URL : string.Empty;
            }
        }

        /// <summary>
        /// 平台 DRM 许可证（协议「4.5」）：只含权益清单，不含任何内容密钥；在线换发、
        /// 有效期内可离线复用（offline_allowed=true 时）、过期前 1 小时自动重新换发。
        /// 游戏未开启 DRM 时抛 OYPlayDRMDisabledException。
        /// </summary>
        public static class DRM
        {
            // 最近一次许可证（仅内存，不写盘；只含权益清单，不含任何内容密钥）
            private static LicensePayload _license;

            /// <summary>换发许可证。forceRefresh=false 时未过期的缓存直接复用；过期前 1 小时自动换新。</summary>
            public static async Task<LicensePayload> GetLicenseAsync(bool forceRefresh = false)
            {
                long now = NowUnixSeconds();
                if (!forceRefresh && _license != null && now < _license.ExpiresAtUnixSeconds - 3600)
                {
                    return _license;
                }
                Envelope<LicenseData> envelope;
                try
                {
                    envelope = await RequestAsync<LicenseData>("GET", RuntimePath("/license"), null);
                }
                catch (OYPlayHttpException error)
                {
                    if (error.StatusCode == 404 && error.ErrorCode == "drm_disabled")
                    {
                        _license = null;
                        throw new OYPlayDRMDisabledException();
                    }
                    throw;
                }
                _license = envelope.Data != null ? envelope.Data.License : null;
                return _license;
            }

            /// <summary>基于最近一次许可证同步查询：玩家是否拥有指定 sku 的权益（无许可证时 false）。</summary>
            public static bool HasProduct(string sku)
            {
                if (_license == null || _license.Products == null) return false;
                foreach (LicenseProduct product in _license.Products)
                {
                    if (product.SKU == sku) return true;
                }
                return false;
            }
        }
    }
}
