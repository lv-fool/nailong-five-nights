using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace NailongFNAF.UI
{
    /// <summary>
    /// Resources 里的引用包：把 PPSv2 的运行时资源（着色器 / 贴图）与调色 profile
    /// 一起带进包体。PPSv2 的 PostProcessResources.asset 在包里、不在 Resources 下，
    /// 运行时必须靠这份资产引用它，否则打包会被裁掉。
    /// </summary>
    public class ArtPostFxAssets : ScriptableObject
    {
        public PostProcessResources resources;
        public PostProcessProfile profile;
    }
}
