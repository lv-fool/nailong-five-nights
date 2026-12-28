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
            LoadSettings();
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }

            DetachLayer();
        }

        private void LateUpdate()
        {
            if (_enabled)
            {
                EnsureLayer();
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

            var assets = Resources.Load<ArtPostFxAssets>(AssetsResourcePath);
            if (assets != null)
            {
                _resources = assets.resources;
                _profile = assets.profile;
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
            volume.weight = 1f;
            volume.sharedProfile = _profile;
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
