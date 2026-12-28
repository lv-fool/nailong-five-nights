using System.IO;
using NailongFNAF.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace NailongFNAF.EditorTools
{
    /// <summary>
    /// 一键创建 / 重建美术后处理资源。菜单：奶龙 / 美术 / 重建后处理资源。
    /// 资源全部放 Resources，运行时由 ArtPostFx 按名字加载。
    ///
    /// ⚠️ 重建会覆盖资源里的参数；要手调参数的话改本文件的初值再重跑，
    /// 别在 Inspector 里改了之后忘了同步 —— 下次重建会被盖掉。
    /// </summary>
    public static class ArtPostFxSetup
    {
        private const string ResourcesDir = "Assets/Resources";
        private const string ProfilePath = "Assets/Resources/ArtPostFx.asset";
        private const string WrapperPath = "Assets/Resources/ArtPostFxAssets.asset";
        private const string PpsResourcesPath = "Packages/com.unity.postprocessing/PostProcessing/PostProcessResources.asset";

        [MenuItem("奶龙/美术/重建后处理资源")]
        public static void Rebuild()
        {
            Directory.CreateDirectory(ResourcesDir);

            // 1) profile：先删后建，保证参数与代码一致、不残留旧子资产
            if (File.Exists(ProfilePath))
            {
                AssetDatabase.DeleteAsset(ProfilePath);
            }

            var profile = ScriptableObject.CreateInstance<PostProcessProfile>();
            profile.name = "ArtPostFx";
            AssetDatabase.CreateAsset(profile, ProfilePath);

            var color = profile.AddSettings<ColorGrading>();
            color.gradingMode.overrideState = true;
            // LDR 模式：本游戏的画面全是 Unlit 的 8 位贴图，用 LDR 的 2D LUT 就够；
            // HDR 模式每帧还要 dispatch 一次 33³ 的 3D LUT，在这台核显上实测更贵。
            color.gradingMode.value = GradingMode.LowDefinitionRange;
            color.tonemapper.overrideState = true;
            color.tonemapper.value = Tonemapper.None;
            color.temperature.overrideState = true;
            color.temperature.value = -4f;
            color.tint.overrideState = true;
            color.tint.value = -2f;
            color.contrast.overrideState = true;
            color.contrast.value = 4f;
            color.saturation.overrideState = true;
            color.saturation.value = -4f;
            color.brightness.overrideState = true;
            // 办公室本来就暗；+5 把 contrast 压下去的那点亮度补回来，
            // 这样暗角/对比只吃边角，不把画面中间一起压黑。
            color.brightness.value = 5f;
            AssetDatabase.AddObjectToAsset(color, profile);

            var vignette = profile.AddSettings<Vignette>();
            vignette.mode.overrideState = true;
            vignette.mode.value = VignetteMode.Classic;
            vignette.color.overrideState = true;
            vignette.color.value = Color.black;
            vignette.center.overrideState = true;
            vignette.center.value = new Vector2(0.5f, 0.5f);
            vignette.intensity.overrideState = true;
            vignette.intensity.value = 0.18f;
            vignette.smoothness.overrideState = true;
            vignette.smoothness.value = 0.5f;
            vignette.roundness.overrideState = true;
            vignette.roundness.value = 1f;
            vignette.rounded.overrideState = true;
            vignette.rounded.value = false;
            AssetDatabase.AddObjectToAsset(vignette, profile);

            var grain = profile.AddSettings<Grain>();
            grain.colored.overrideState = true;
            grain.colored.value = false;
            grain.intensity.overrideState = true;
            grain.intensity.value = 0.18f;
            grain.size.overrideState = true;
            grain.size.value = 1.0f;
            grain.lumContrib.overrideState = true;
            grain.lumContrib.value = 0.6f;
            AssetDatabase.AddObjectToAsset(grain, profile);

            // 不加 Bloom：本场景是 LDR Unlit，几乎没有高过阈值的高光，而 Bloom 要多跑
            // 好几次降采样/升采样 —— 实测这台核显办公桌 109 → 91fps，不值。
            EditorUtility.SetDirty(profile);

            // 2) wrapper asset：引用包内 PostProcessResources + profile
            var resources = AssetDatabase.LoadAssetAtPath<PostProcessResources>(PpsResourcesPath);
            if (resources == null)
            {
                Debug.LogError("[ArtPostFxSetup] 找不到 " + PpsResourcesPath + "，后处理资源未生成");
                return;
            }

            var wrapper = AssetDatabase.LoadAssetAtPath<ArtPostFxAssets>(WrapperPath);
            if (wrapper == null)
            {
                wrapper = ScriptableObject.CreateInstance<ArtPostFxAssets>();
                wrapper.name = "ArtPostFxAssets";
                AssetDatabase.CreateAsset(wrapper, WrapperPath);
            }

            wrapper.resources = resources;
            wrapper.profile = profile;
            EditorUtility.SetDirty(wrapper);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[ArtPostFxSetup] 已生成 " + ProfilePath + " 和 " + WrapperPath);
        }
    }
}
