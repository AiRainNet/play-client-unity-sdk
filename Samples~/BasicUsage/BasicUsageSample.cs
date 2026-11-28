using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using OYPlay;
using UnityEngine;

namespace OYPlay.Samples
{
    /// <summary>
    /// OYPlaySDK 基本用法示例：初始化、状态处理、会话查询与云存档。
    /// 挂到任意 GameObject 上即可运行；未从 OY-Play 客户端启动时自动单机降级。
    /// 需要「未从客户端启动也能登录」时，见 README「SDK 登录」：Login.RestoreAsync() → Login.InteractiveAsync()。
    /// </summary>
    public class BasicUsageSample : MonoBehaviour
    {
        /// <summary>与开发者中心一致的游戏 ID，用于校验启动上下文未被其他游戏误用。</summary>
        private const long ExpectedGameId = 42;

        private IEnumerator Start()
        {
            OYPlaySDK.Initialize(ExpectedGameId);

            switch (OYPlaySDK.Status)
            {
                case LaunchStatus.NotLaunchedByClient:
                    // 示例保持单机模式。要启用 SDK 登录，可在这里改为：
                    //   LoginResult restored = await OYPlaySDK.Login.RestoreAsync();
                    //   if (!restored.Success) await OYPlaySDK.Login.InteractiveAsync();
                    Debug.Log("[OYPlay] 未从 OY-Play 客户端启动，继续单机模式。");
                    yield break;
                case LaunchStatus.Unsupported:
                    Debug.LogWarning("[OYPlay] 启动上下文版本不受支持，请更新 OY-Play SDK。");
                    yield break;
                case LaunchStatus.Unauthenticated:
                    Debug.Log("[OYPlay] 请先登录 OY-Play 客户端后重新启动游戏。");
                    yield break;
                case LaunchStatus.Unavailable:
                    Debug.Log("[OYPlay] 平台功能暂不可用，游戏离线继续。");
                    yield break;
            }

            // 1. 会话信息（每次请求前 SDK 会自动续期 token）
            Task<SessionInfo> sessionTask = OYPlaySDK.GetSessionAsync();
            yield return new WaitUntil(() => sessionTask.IsCompleted);
            SessionInfo session = AwaitResult(sessionTask, "获取会话");
            if (session == null)
            {
                yield break;
            }
            Debug.Log("[OYPlay] 玩家 " + session.Player.Nickname + "（" + session.Player.Id + "），会话类型 " + session.Kind);

            // 2. 启动时拉取云存档
            Task<BootstrapResult> bootstrapTask = OYPlaySDK.CloudStorage.LoadAsync();
            yield return new WaitUntil(() => bootstrapTask.IsCompleted);
            BootstrapResult bootstrap = AwaitResult(bootstrapTask, "读取云存档");
            if (bootstrap == null)
            {
                yield break;
            }
            if (bootstrap.Save != null)
            {
                string level = bootstrap.Save.Data != null && bootstrap.Save.Data.TryGetValue("level", out string value) ? value : "(无)";
                Debug.Log("[OYPlay] 云存档 version=" + bootstrap.Save.Version + "，level=" + level);
            }
            else
            {
                Debug.Log("[OYPlay] 暂无云存档，将从本地/初始存档开始。");
            }
            if (bootstrap.Mode != "auto")
            {
                Debug.Log("[OYPlay] 玩家已关闭云同步（mode=" + bootstrap.Mode + "），不再自动上传。");
            }
        }

        private void Update()
        {
            // 示例：按 S 保存一次云存档
            if (OYPlaySDK.Status != LaunchStatus.Ready || !Input.GetKeyDown(KeyCode.S))
            {
                return;
            }
            Dictionary<string, string> data = new Dictionary<string, string> { { "level", "3" } };
            SyncSave(data);
        }

        private void SyncSave(Dictionary<string, string> data)
        {
            _ = SyncSaveAsync(data);
        }

        private async Task SyncSaveAsync(Dictionary<string, string> data)
        {
            // 3. 保存时上传本地存档，以返回值覆盖本地
            CloudSave save = await OYPlaySDK.CloudStorage.SyncAsync(data);
            Debug.Log("[OYPlay] 同步完成，服务端最终 version=" + save.Version + "，recorded_at_ms=" + save.RecordedAtMs);
        }

        /// <summary>统一打印任务异常并返回结果（异常时为 null）。</summary>
        private static T AwaitResult<T>(Task<T> task, string what) where T : class
        {
            if (task.Exception != null)
            {
                Debug.LogWarning("[OYPlay] " + what + "失败: " + task.Exception.GetBaseException().Message);
                return null;
            }
            return task.Result;
        }
    }
}
