# OY-Play Unity SDK

面向桌面游戏（Windows / macOS / Linux）的 OY-Play 平台 SDK（UPM 包），实现 [OY-Play 游戏接入协议](../PROTOCOL.md)「三、启动上下文」与「四、游戏运行时接口」：

- 从环境变量解析启动上下文，得出五种状态（NotLaunchedByClient / Unsupported / Unauthenticated / Unavailable / Ready）；
- 会话查询与自动续期（token 剩余不足 1 小时时调用 `session/refresh` 并替换内存 token）；
- 云存档 bootstrap / sync / mode，自动维护 `version` 冲突基准；
- 会话 token 只保存在内存，不写文件、不输出日志；
- 401/403 后状态自动降级为 Unavailable，停止调用平台接口。

支持的启动上下文版本：`1`。

## 安装

**方式一：git URL**（需要把本目录托管到你的 Git 仓库）

Unity 编辑器 → Window → Package Manager → `+` → Add package from git URL，填入本包的 git 地址（形如 `https://<你的 Git 服务>/<org>/oyplay-unity-sdk.git`）。

**方式二：本地路径**

Package Manager → `+` → Add package from disk，选择本目录的 `package.json`。

依赖 `com.unity.nuget.newtonsoft-json`（用于 `Dictionary<string,string>` 序列化），UPM 会自动安装。

导入示例：Package Manager 中选中 OY-Play SDK → Samples → BasicUsage → Import。

## 初始化与状态处理

游戏启动时（例如首个场景的 `Awake`/`Start`）调用一次：

```csharp
using OYPlay;

OYPlaySDK.Initialize(expectedGameId: 42); // 游戏内置的游戏 ID，与开发者中心一致
```

之后按 `OYPlaySDK.Status` 降级处理——**不要因平台不可用而阻止游戏启动**：

| 状态 | 含义 | 建议 |
|---|---|---|
| `NotLaunchedByClient` | 不是从 OY-Play 客户端启动 | 单机模式继续；可提示从客户端启动以使用平台功能 |
| `Unsupported` | 启动上下文版本过新 | 提示更新 SDK |
| `Unauthenticated` | 客户端未登录 | 提示玩家登录后重新启动游戏 |
| `Unavailable` | 平台功能暂不可用（会话换发失败、游戏 ID 不匹配、运行中 401/403 降级） | 离线继续 |
| `Ready` | 就绪 | 可调用会话与云存档接口 |

```csharp
if (OYPlaySDK.Status != LaunchStatus.Ready)
{
    // 单机降级：平台功能只在 Ready 状态可用
    return;
}
SessionInfo session = await OYPlaySDK.GetSessionAsync();
Debug.Log($"玩家 {session.Player.Nickname}，会话类型 {session.Kind}");
```

> 所有异步方法请在 Unity 主线程调用（内部使用 UnityWebRequest）。运行时收到 401/403 后，SDK 会把 `Status` 降级为 `Unavailable`，游戏应停止调用平台接口（会话过期需玩家从客户端重新启动游戏）。

## 云存档

```csharp
// 启动时读取（mode 为 disable 表示玩家关闭了云同步，不应再自动上传）
BootstrapResult bootstrap = await OYPlaySDK.CloudStorage.LoadAsync();
if (bootstrap.Save != null)
{
    RestoreFromCloud(bootstrap.Save.Data);   // Dictionary<string,string>
    // bootstrap.Save.Version 是后续冲突比较的基准，SDK 已自动记录
}

// 保存时上传：SDK 自动携带基准 version 与本地时间戳，
// 返回服务端最终采用的存档（服务端胜时数据会被替换，必须以返回值覆盖本地）
CloudSave save = await OYPlaySDK.CloudStorage.SyncAsync(localSaveData);
Debug.Log("云端 version = " + save.Version);

// 切换云存档模式（auto / disable）
await OYPlaySDK.CloudStorage.SetModeAsync("disable");
```

冲突规则由服务端执行（客户端 version 大者胜，相同时 `recorded_at_ms` 新者胜，否则服务端胜），SDK 每次同步成功后自动把返回的 `version` 作为下次基准。`mode=disable` 时 sync 返回 409；存档序列化后超过 5 MiB 返回 413。

## 错误处理

非成功响应抛出 `OYPlayHttpException`，携带 `StatusCode`（HTTP 状态码）与平台 `Message`、`ErrorCode`；SDK 未就绪/续期异常抛出 `OYPlayException`。可按协议「4.3」分类处理（409 可稍后重试，5xx 建议指数退避）。

```csharp
try
{
    await OYPlaySDK.CloudStorage.SyncAsync(data);
}
catch (OYPlayHttpException ex)
{
    Debug.LogWarning($"同步失败 HTTP {ex.StatusCode}: {ex.Message} ({ex.ErrorCode})");
}
```

## 游戏内商品与权益（协议「4.4」）

商品兑换在站点侧完成（网页游戏页或玩家钱包），游戏内只读与核销：

```csharp
// 本游戏已上架商品（含 durable/dlc 的 owned 标记，可在游戏内绘制商店）
GameProduct[] products = await OYPlaySDK.Products.ListAsync();

// 当前玩家的有效权益（消耗型每条对应一次待核销兑换）
EntitlementItem[] entitlements = await OYPlaySDK.Products.MyEntitlementsAsync();

// 发放道具后核销一件消耗型权益（服务端权威）；无待核销权益抛 OYPlayHttpException(409)
await OYPlaySDK.Products.ConsumeAsync(productId);
```

## DRM 许可证（协议「4.5」）

开发者在开发者中心为游戏配置 DRM（off/test/production）后可用；未开启 DRM 时 `GetLicenseAsync` 抛 `OYPlayDRMDisabledException`，游戏不应做任何门控。

```csharp
try
{
    LicensePayload license = await OYPlaySDK.DRM.GetLicenseAsync(); // 未过期缓存复用，剩余<1小时自动换新；只含权益清单
    if (OYPlaySDK.DRM.HasProduct("level_pack_1"))
    {
        // DLC 内容包（需持有权益）：短时效签名下载地址，游戏自行下载加载；平台不接触任何内容密钥
        string url = await OYPlaySDK.Products.GetDLCPackageURLAsync(productId);
    }
}
catch (OYPlayDRMDisabledException) { /* DRM 未开启：跳过门控 */ }
```

- `license.Test == true` 表示测试模式（该游戏全部已上架商品的调试权益）；生产模式为玩家真实权益；许可证不含任何内容密钥（DLC 内容包经 `Products.GetDLCPackageURLAsync` 下载，与许可证解耦）。
- DLC 仅限无网页形态的游戏（平台发布校验限制）。
- `license.OfflineAllowed == false` 时不要缓存到磁盘；过期许可证必须丢弃并重新在线换发。

## 纯 C# 部分

`Runtime/LaunchContext.cs` 是纯 C# 实现（不依赖 UnityEngine，也不依赖 Newtonsoft），可直接复制进任意服务端/工具项目复用启动上下文判定逻辑；`NeedsRefresh(expiresAt, now)` 纯函数对应「token 剩余不足 1 小时需要续期」。

## 其他说明

- API 基址只来自启动上下文的 `OY_API_BASE` 环境变量，SDK 不内置任何域名。
- 创意工坊为协议预留能力，后续版本提供。
- 协议细节以 [PROTOCOL.md](../PROTOCOL.md) 为唯一规范。
