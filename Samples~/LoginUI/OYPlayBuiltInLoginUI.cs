using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OYPlay.Samples
{
    /// <summary>
    /// OY-Play SDK 自带登录界面（LoginUI 示例）：模态面板显示配对码与「打开浏览器并授权」按钮，
    /// 等待玩家在浏览器完成授权。整个界面用代码构建，不需要预制体或场景配置。
    ///
    /// 导入后在运行时自动注册为 OYPlaySDK.Login.UI，游戏只需调用 OYPlaySDK.Login.InteractiveAsync()。
    /// 依赖 uGUI（com.unity.ugui）与 SDK 核心包；不依赖 TextMeshPro，也不强制依赖任何输入系统包。
    /// </summary>
    public sealed class OYPlayBuiltInLoginUI : MonoBehaviour, IOYPlayLoginUI
    {
        private static readonly Color OverlayColor = new Color(0.08f, 0.09f, 0.12f, 0.55f);
        private static readonly Color PanelColor = Color.white;
        private static readonly Color TextColor = new Color(0.12f, 0.14f, 0.19f);
        private static readonly Color MutedColor = new Color(0.49f, 0.51f, 0.58f);
        private static readonly Color PrimaryColor = new Color(0.34f, 0.27f, 0.91f);
        private static readonly Color SecondaryColor = new Color(0.94f, 0.94f, 1f);

        private const float PanelWidth = 560f;
        private const float PanelHeight = 356f;

        private static OYPlayBuiltInLoginUI _registered;

        private GameObject _root;
        private GameObject _eventSystem;
        private Text _title;
        private Text _hint;
        private Text _codeLabel;
        private Text _code;
        private Text _status;
        private Text _manual;
        private Text _primaryLabel;
        private Button _primary;
        private BrowserLoginPrompt _prompt;
        private TaskCompletionSource<bool> _choice;

        /// <summary>进入运行时即注册：游戏无需挂载任何组件。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register()
        {
            // 关闭域重载时静态字段会保留，每次进入运行时都重新注册
            if (_registered != null)
            {
                Destroy(_registered.gameObject);
                _registered = null;
            }
            GameObject host = new GameObject("OYPlayLoginUI");
            DontDestroyOnLoad(host);
            _registered = host.AddComponent<OYPlayBuiltInLoginUI>();
            OYPlaySDK.Login.UI = _registered;
        }

        /// <summary>运行完整的交互式登录：申请配对 → 展示配对码 → 等待授权；失败时可重试，直到成功或玩家取消。</summary>
        public async Task<LoginResult> ShowAsync()
        {
            if (_root == null)
            {
                Build();
            }
            _eventSystem = EnsureEventSystem();
            _root.SetActive(true);
            try
            {
                return await RunFlowAsync();
            }
            finally
            {
                _root.SetActive(false);
                ReleaseEventSystem();
            }
        }

        private async Task<LoginResult> RunFlowAsync()
        {
            while (true)
            {
                BrowserLoginPrompt prompt;
                try
                {
                    ShowProgress();
                    prompt = await OYPlaySDK.Login.BeginBrowserLoginAsync();
                }
                catch (OYPlayException error)
                {
                    // 平台不可达或响应不完整：让玩家重试
                    if (!await AskAsync(Fallback(OYPlayText.Format(Locale, "login.startFailed", "{message}", error.Message))))
                    {
                        return LoginResult.Failed(LoginErrorCodes.NetworkError, error.Message);
                    }
                    continue;
                }
                if (!prompt.IsStarted)
                {
                    // 已经登录或当前不能登录：Completion 已直接给出结果
                    return await prompt.Completion;
                }
                ShowPrompt(prompt);
                LoginResult result = await prompt.Completion;
                if (result.Success || result.Cancelled)
                {
                    return result;
                }
                if (!await AskAsync(Fallback(OYPlayText.Format(Locale, "login.failed", "{message}", result.Message))))
                {
                    return result;
                }
            }
        }

        /// <summary>把面板切换为「一条消息 + 重试/取消」；返回 true 表示玩家选择重试。</summary>
        private async Task<bool> AskAsync(string message)
        {
            ShowMessage(message);
            _choice = new TaskCompletionSource<bool>();
            return await _choice.Task;
        }

        private void OnPrimaryClicked()
        {
            if (_prompt != null && !_prompt.Completion.IsCompleted)
            {
                _prompt.OpenBrowser();
                return;
            }
            ResolveChoice(true);
        }

        private void OnCancelClicked()
        {
            if (_prompt != null && !_prompt.Completion.IsCompleted)
            {
                _prompt.Cancel();
                return;
            }
            ResolveChoice(false);
        }

        private void ResolveChoice(bool retry)
        {
            TaskCompletionSource<bool> choice = _choice;
            _choice = null;
            if (choice != null)
            {
                choice.TrySetResult(retry);
            }
        }

        private void Update()
        {
            if (_prompt == null || _prompt.Completion.IsCompleted)
            {
                return;
            }
            long remaining = _prompt.ExpiresAtUnixSeconds - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (remaining < 0)
            {
                remaining = 0;
            }
            string waiting = OYPlayText.Get(Locale, "login.waiting") ?? string.Empty;
            _status.text = waiting + string.Format(" ({0:00}:{1:00})", remaining / 60, remaining % 60);
        }

        // ── 界面状态 ──────────────────────────────────────────────────────

        private string Locale
        {
            get { return OYPlaySDK.Locale; }
        }

        private string Fallback(string value)
        {
            return value ?? string.Empty;
        }

        private void ShowProgress()
        {
            _prompt = null;
            _hint.text = Fallback(OYPlayText.Get(Locale, "login.hint"));
            _codeLabel.gameObject.SetActive(false);
            _code.gameObject.SetActive(false);
            _manual.gameObject.SetActive(false);
            _status.text = "…";
            _status.gameObject.SetActive(true);
            SetPrimaryLabel(Fallback(OYPlayText.Get(Locale, "login.openBrowser")), interactable: false);
        }

        private void ShowPrompt(BrowserLoginPrompt prompt)
        {
            _prompt = prompt;
            _hint.text = Fallback(OYPlayText.Get(Locale, "login.hint"));
            _codeLabel.gameObject.SetActive(true);
            _code.gameObject.SetActive(true);
            _code.text = prompt.UserCode ?? string.Empty;
            _manual.gameObject.SetActive(true);
            _manual.text = Fallback(OYPlayText.Format(Locale, "login.manualHint", "{site}", prompt.ManualUrl));
            _status.gameObject.SetActive(true);
            SetPrimaryLabel(Fallback(OYPlayText.Get(Locale, "login.openBrowser")), interactable: true);
        }

        private void ShowMessage(string message)
        {
            _prompt = null;
            _hint.text = message;
            _codeLabel.gameObject.SetActive(false);
            _code.gameObject.SetActive(false);
            _manual.gameObject.SetActive(false);
            _status.gameObject.SetActive(false);
            SetPrimaryLabel(Fallback(OYPlayText.Get(Locale, "login.retry")), interactable: true);
        }

        private void SetPrimaryLabel(string label, bool interactable)
        {
            _primaryLabel.text = label ?? string.Empty;
            _primary.interactable = interactable;
        }

        // ── 界面构建（纯代码，无预制体）──────────────────────────────────────

        private void Build()
        {
            Font font = LoadFont();
            Sprite rounded = CreateRoundedSprite(12f);

            _root = new GameObject("OYPlayLoginPanel", typeof(RectTransform));
            _root.transform.SetParent(transform, false);
            SetLayer(_root);
            Canvas canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // 盖在游戏的界面之上（同排序值时后创建的在上）
            canvas.sortingOrder = short.MaxValue - 10;
            CanvasScaler scaler = _root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;
            _root.AddComponent<GraphicRaycaster>();

            // 半透明遮罩：拦截对游戏界面的点击
            Image overlay = _root.AddComponent<Image>();
            overlay.color = OverlayColor;
            overlay.raycastTarget = true;

            GameObject panel = new GameObject("Panel", typeof(RectTransform));
            SetLayer(panel);
            panel.transform.SetParent(_root.transform, false);
            RectTransform panelRect = (RectTransform)panel.transform;
            panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.sizeDelta = new Vector2(PanelWidth, PanelHeight);
            Image panelImage = panel.AddComponent<Image>();
            panelImage.sprite = rounded;
            panelImage.type = Image.Type.Sliced;
            panelImage.color = PanelColor;
            panelImage.raycastTarget = true;

            _title = CreateText(panel.transform, "Title", font, 22, TextAnchor.UpperLeft, TextColor, FontStyle.Bold);
            Place(_title.rectTransform, 32f, 26f, PanelWidth - 64f, 30f);
            _title.text = Fallback(OYPlayText.Get(Locale, "login.title"));

            _hint = CreateText(panel.transform, "Hint", font, 14, TextAnchor.UpperLeft, MutedColor, FontStyle.Normal);
            Place(_hint.rectTransform, 32f, 62f, PanelWidth - 64f, 44f);

            _codeLabel = CreateText(panel.transform, "CodeLabel", font, 12, TextAnchor.MiddleCenter, MutedColor, FontStyle.Normal);
            Place(_codeLabel.rectTransform, 32f, 114f, PanelWidth - 64f, 18f);
            _codeLabel.text = Fallback(OYPlayText.Get(Locale, "login.codeLabel"));

            _code = CreateText(panel.transform, "Code", font, 40, TextAnchor.MiddleCenter, TextColor, FontStyle.Bold);
            Place(_code.rectTransform, 32f, 134f, PanelWidth - 64f, 60f);

            _status = CreateText(panel.transform, "Status", font, 13, TextAnchor.MiddleCenter, MutedColor, FontStyle.Normal);
            Place(_status.rectTransform, 32f, 200f, PanelWidth - 64f, 20f);

            _manual = CreateText(panel.transform, "Manual", font, 12, TextAnchor.MiddleCenter, MutedColor, FontStyle.Normal);
            Place(_manual.rectTransform, 32f, 228f, PanelWidth - 64f, 44f);

            Button cancel = CreateButton(panel.transform, "Cancel", font, rounded, Fallback(OYPlayText.Get(Locale, "login.cancel")), SecondaryColor, TextColor, OnCancelClicked);
            Place(cancel.transform as RectTransform, 32f, 290f, 176f, 40f);
            _primary = CreateButton(panel.transform, "Primary", font, rounded, Fallback(OYPlayText.Get(Locale, "login.openBrowser")), PrimaryColor, Color.white, OnPrimaryClicked);
            Place((RectTransform)_primary.transform, PanelWidth - 32f - 320f, 290f, 320f, 40f);
            _primaryLabel = _primary.GetComponentInChildren<Text>();

            _root.SetActive(false);
        }

        private static Font LoadFont()
        {
            // 2022.2 起内置字体改名为 LegacyRuntime.ttf；中文等非拉丁字符由动态字体回退到系统字体渲染
#if UNITY_2022_2_OR_NEWER
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
            return Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
        }

        private static Text CreateText(Transform parent, string name, Font font, int size, TextAnchor alignment, Color color, FontStyle style)
        {
            GameObject host = new GameObject(name, typeof(RectTransform));
            SetLayer(host);
            host.transform.SetParent(parent, false);
            Text text = host.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.fontStyle = style;
            text.alignment = alignment;
            text.color = color;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }

        private static Button CreateButton(Transform parent, string name, Font font, Sprite rounded, string label, Color background, Color textColor, Action onClick)
        {
            GameObject host = new GameObject(name, typeof(RectTransform));
            SetLayer(host);
            host.transform.SetParent(parent, false);
            Image image = host.AddComponent<Image>();
            image.sprite = rounded;
            image.type = Image.Type.Sliced;
            image.color = background;
            image.raycastTarget = true;
            Button button = host.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => onClick());
            Text text = CreateText(host.transform, "Label", font, 15, TextAnchor.MiddleCenter, textColor, FontStyle.Bold);
            Stretch(text.rectTransform);
            text.text = label ?? string.Empty;
            return button;
        }

        private static void Place(RectTransform rect, float left, float top, float width, float height)
        {
            // 以面板左上角为原点定位
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(left, -top);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
        }

        private static void SetLayer(GameObject target)
        {
            target.layer = LayerMask.NameToLayer("UI");
        }

        /// <summary>生成圆角矩形精灵（九宫格切分用）：白色，圆角以外透明。</summary>
        private static Sprite CreateRoundedSprite(float radius)
        {
            const int Size = 64;
            Texture2D texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.name = "OYPlayRoundedRect";
            Color[] pixels = new Color[Size * Size];
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float px = x + 0.5f;
                    float py = y + 0.5f;
                    float cx = Mathf.Clamp(px, radius, Size - radius);
                    float cy = Mathf.Clamp(py, radius, Size - radius);
                    float dx = px - cx;
                    float dy = py - cy;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy) - radius;
                    pixels[y * Size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - distance));
                }
            }
            texture.SetPixels(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0f, 0f, Size, Size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        }

        // ── 事件系统：界面上的按钮需要它；游戏场景里没有时临时创建，关闭界面后移除 ──

        private static GameObject EnsureEventSystem()
        {
            EventSystem existing = FindEventSystem();
            if (existing != null)
            {
                return null;
            }
            GameObject host = new GameObject("OYPlayLoginEventSystem", typeof(EventSystem));
            // 新旧两套输入系统二选一（Player Settings 的 Active Input Handling）：
            // 启用了旧 Input Manager 用 StandaloneInputModule；只有新 Input System 时经反射添加它的 UI 输入模块，
            // 本示例因此不强制依赖 Input System 包。
#if ENABLE_LEGACY_INPUT_MANAGER
            host.AddComponent<StandaloneInputModule>();
#else
            Type moduleType = Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
            if (moduleType != null)
            {
                host.AddComponent(moduleType);
            }
#endif
            return host;
        }

        private void ReleaseEventSystem()
        {
            if (_eventSystem != null)
            {
                Destroy(_eventSystem);
                _eventSystem = null;
            }
        }

        private static EventSystem FindEventSystem()
        {
#if UNITY_2023_1_OR_NEWER
            return FindFirstObjectByType<EventSystem>();
#else
            return FindObjectOfType<EventSystem>();
#endif
        }
    }
}
