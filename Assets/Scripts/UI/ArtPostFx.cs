using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace NailongFNAF.UI
{
    /// <summary>
    /// 全局氛围后处理（Post Processing Stack v2，Built-in 管线）。
    ///
    /// 只作用于主相机（Camera.main）：办公室全景 / 门 / 敌人立绘会被套上
    /// Color Grading（LDR）+ Vignette + Grain；监控、HUD、菜单是
    /// Screen Space Overlay，不会被它影响（它们有自己的 MonitorCRT / MonitorStatic）。
    ///
    /// ⚠️ 监控升起时另有一台 _blurCam（1/6 分辨率渲到 RT），千万不要给它挂
    /// PostProcessLayer —— 一层就够贵了。
    ///
    /// 资源在 Assets/Resources/ArtPostFxAssets.asset（包内 PostProcessResources + profile）。
    /// 调色参数在 Assets/Resources/ArtPostFx.asset，改完重跑菜单「奶龙 / 美术 / 重建后处理资源」。
    /// </summary>
    public class ArtPostFx : MonoBehaviour
    {
        public const string AssetsResourcePath = "ArtPostFxAssets";

        private static ArtPostFx _instance;

        private PostProcessLayer _layer;
        private PostProcessResources _resources;
        private PostProcessProfile _profile;
        private bool _settingsLoaded;
        private bool _enabled = true;
        private bool _warnedMissing;

        /// <summary>设置页「氛围后处理」开关（PlayerPrefs，默认开）。</summary>
        public const string EnabledKey = "nailong.postFxEnabled";

        /// <summary>设置页「后处理强度」存档键（0 ~ 1，默认 0.85）。</summary>
        public const string IntensityKey = "nailong.postFxIntensity";

        /// <summary>设置页「画质」存档键（QualitySettings 档位 0 ~ 5）。</summary>
        public const string QualityKey = "nailong.quality";

        /// <summary>默认强度：和资源里配的调色 / 颗粒 / 暗角叠起来正好是「略有电影感」。</summary>
        public const float DefaultIntensity = 0.85f;

        /// <summary>强度乘在暗角上时的基准值（ArtPostFx.asset 里 Vignette.intensity = 0.18）。</summary>
        private const float VignetteBase = 0.18f;

        /// <summary>强度乘在颗粒上时的基准值（ArtPostFx.asset 里 Grain.intensity = 0.18）。</summary>
        private const float GrainBase = 0.18f;

        private float _userIntensity = DefaultIntensity;
        private bool _userEnabled = true;
        private Vignette _vignette;
        private Grain _grain;
        private float _vignetteApplied = -1f;
        private float _grainApplied = -1f;

        /// <summary>后处理当前是否启用（默认启用）。</summary>
        public bool Enabled { get { return _enabled; } }

        public static ArtPostFx Instance { get { return _instance; } }

        /// <summary>取全局实例；没有就新建。由 PrototypeScene.Awake 在 EnsureRoom 之后调用。</summary>
        public static ArtPostFx Ensure()
        {
            if (_instance != null)
            {
                return _instance;
            }

            // ⚠️ 别 DontDestroyOnLoad：PPSv2 在编辑器里只认「和相机同一场景」的 Volume
            //（StageUtility.IsGameObjectRenderedByCamera），跨场景后处理会整个不生效。
            var go = new GameObject("ArtPostFx");
            var fx = go.AddComponent<ArtPostFx>();
            _instance = fx;
            return fx;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            LoadPreferences();
            LoadSettings();
        }

        /// <summary>
        /// 读回设置页存档。画质档也在这里补一刀：ProjectSettings 默认是 Ultra(5)，
        /// 玩家存过「低 / 中 / 高」就以存档为准。
        /// </summary>
        private void LoadPreferences()
        {
            _userEnabled = PlayerPrefs.GetInt(EnabledKey, 1) != 0;
            _userIntensity = ScreenPostPolicy.Clamp01(PlayerPrefs.GetFloat(IntensityKey, DefaultIntensity));

            ApplySavedQuality();
        }

        /// <summary>读存档里的画质档（1 低 / 2 中 / 3 高）；没存过就保持工程默认。</summary>
        private static void ApplySavedQuality()
        {
            int quality = PlayerPrefs.GetInt(QualityKey, -1);
            if (quality >= 1 && quality <= 3)
            {
                QualitySettings.SetQualityLevel(quality, true);
            }
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }

            DetachLayer();

            if (_profile != null)
            {
                Destroy(_profile);
                _profile = null;
            }
        }

        private void LateUpdate()
        {
            if (_enabled)
            {
                EnsureLayer();
            }
        }

        /// <summary>设置页：氛围后处理开关（关掉 = 整层后处理不跑）。</summary>
        public bool UserEnabled
        {
            get { return _userEnabled; }
            set
            {
                _userEnabled = value;
                ApplyIntensity();
            }
        }

        /// <summary>设置页：后处理强度 0 ~ 1（默认 0.85）。</summary>
        public float UserIntensity
        {
            get { return _userIntensity; }
            set
            {
                _userIntensity = ScreenPostPolicy.Clamp01(value);
                ApplyIntensity();
            }
        }

        /// <summary>找当前场景里的全局后处理；没有就返回 null（菜单用，不硬依赖）。</summary>
        public static ArtPostFx Find()
        {
            if (_instance != null)
            {
                return _instance;
            }

            return FindObjectOfType<ArtPostFx>();
        }

        /// <summary>
        /// 把「开关 + 强度」落到 PPS 上：关掉 → 整个 Volume 不激活；
        /// 开着 → 权重 = 强度，并把暗角 / 颗粒按强度缩放（强度 0 = 什么都看不见）。
        /// </summary>
        private void ApplyIntensity()
        {
            float effective = _userEnabled ? ScreenPostPolicy.Clamp01(_userIntensity) : 0f;
            float weight = _userEnabled ? 1f : 0f;

            var volume = GetComponentInChildren<PostProcessVolume>(true);
            if (volume != null)
            {
                volume.weight = weight;
            }

            if (_profile == null)
            {
                return;
            }

            if (_vignette == null)
            {
                _profile.TryGetSettings(out _vignette);
            }

            if (_grain == null)
            {
                _profile.TryGetSettings(out _grain);
            }

            // 默认强度 0.85 时正好还原 ArtPostFx.asset 里配的基准值（0.18 / 0.18）；
            // 往上调更强，往下调更淡，0 = 全关。
            float scale = effective / DefaultIntensity;

            if (_vignette != null && Mathf.Abs(_vignetteApplied - effective) > 0.001f)
            {
                _vignette.intensity.Override(scale * VignetteBase);
                _vignetteApplied = effective;
            }

            if (_grain != null && Mathf.Abs(_grainApplied - effective) > 0.001f)
            {
                _grain.intensity.Override(scale * GrainBase);
                _grainApplied = effective;
            }
        }

        /// <summary>打开 / 关掉后处理（给设置页或性能回退用）。</summary>
        public void SetEnabled(bool on)
        {
            _enabled = on;
            if (_layer != null)
            {
                _layer.enabled = on;
            }
        }

        private void LoadSettings()
        {
            if (_settingsLoaded)
            {
                return;
            }

            _settingsLoaded = true;

            // 画质档要先于后处理读取：存档里选过「中 / 高」才轮到 Bloom 类重效果
            ApplySavedQuality();

            var assets = Resources.Load<ArtPostFxAssets>(AssetsResourcePath);
            if (assets != null)
            {
                _resources = assets.resources;
                // ⚠️ 克隆一份运行时 profile：设置页会改 Vignette/Grain 的强度，
                // 直接改 Resources 里的共享资产在编辑器里会把改动写回 .asset。
                _profile = assets.profile != null ? Instantiate(assets.profile) : null;
                if (_profile != null)
                {
                    _profile.hideFlags = HideFlags.DontSave;
                }
            }

            if (_resources == null || _profile == null)
            {
                _enabled = false;
                if (!_warnedMissing)
                {
                    _warnedMissing = true;
                    Debug.LogWarning("[奶龙] 后处理资源缺失（Resources/ArtPostFxAssets）。" +
                                     "跑一次「奶龙 / 美术 / 重建后处理资源」；这次先不启用后处理。");
                }
            }
        }

        private void EnsureLayer()
        {
            if (_layer != null || _resources == null || _profile == null)
            {
                return;
            }

            Camera cam = Camera.main;
            if (cam == null)
            {
                return;
            }

            _layer = cam.gameObject.GetComponent<PostProcessLayer>();
            if (_layer == null)
            {
                _layer = cam.gameObject.AddComponent<PostProcessLayer>();
            }

            // ⚠️ AddComponent 那一刻 OnEnable 已经用 null 跑过一次 Init；
            // 必须在之后把 Resources 资产补进去，否则渲染时 resources 为空。
            _layer.Init(_resources);
            EnsureBundlesInitialized(_layer);
            // 我们的相机没有会产出 NaN 的 HDR 效果，关掉 NaN 清洗省一次全屏 blit；
            // finalBlitToCameraTarget 把最后一次拷贝省掉（本工程相机没有别的 OnRenderImage 效果）。
            _layer.stopNaNPropagation = false;
            _layer.finalBlitToCameraTarget = true;
            _layer.volumeTrigger = cam.transform;
            _layer.volumeLayer = ~0;       // 全局 Volume 在 Default 层（见 EnsureVolume）
            _layer.antialiasingMode = PostProcessLayer.Antialiasing.None;
            _layer.enabled = _enabled;

            EnsureVolume();
        }

        /// <summary>
        /// PPSv2 的 OnEnable 在 AddComponent 那一刻就会调 InitBundles()。但编辑器刚进 Play
        /// 时 UnityEditor.TypeCache 可能还没把包内的后处理效果类型给全，m_Bundles 会被建成
        /// 空表并置 haveBundlesBeenInited=true，之后不再重试 —— 表现就是「后处理完全看不出
        /// 效果、也没报错」。发现空表时把标记清掉再 InitBundles 一次即可。
        /// 玩家包走 AppDomain.GetAssemblies()，一次就满，这段不会产生额外操作。
        /// </summary>
        private static void EnsureBundlesInitialized(PostProcessLayer layer)
        {
            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

            FieldInfo bundlesField = typeof(PostProcessLayer).GetField("m_Bundles", Flags);
            FieldInfo initedField = typeof(PostProcessLayer).GetField("<haveBundlesBeenInited>k__BackingField", Flags);
            if (bundlesField == null || initedField == null)
            {
                return;     // PPS 升级改了私有字段名：别炸，沿用原状
            }

            var bundles = bundlesField.GetValue(layer) as IDictionary;
            if (bundles != null && bundles.Count > 0)
            {
                return;
            }

            initedField.SetValue(layer, false);
            layer.InitBundles();
        }

        private void EnsureVolume()
        {
            PostProcessVolume volume = GetComponentInChildren<PostProcessVolume>(true);
            if (volume == null)
            {
                var go = new GameObject("ArtPostFxVolume");
                go.transform.SetParent(transform, false);
                go.layer = 0;
                volume = go.AddComponent<PostProcessVolume>();
            }

            volume.isGlobal = true;
            volume.priority = 10f;
            volume.weight = _userEnabled ? 1f : 0f;
            volume.sharedProfile = _profile;
            ApplyIntensity();
        }

        private void DetachLayer()
        {
            if (_layer != null)
            {
                Destroy(_layer);
                _layer = null;
            }
        }
    }
}
