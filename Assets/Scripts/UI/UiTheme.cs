using UnityEngine;

namespace NailongFNAF.UI
{
    /// <summary>
    /// 全局 UI 调色板与字号档 ——「旧监控终端 / CRT」风格（2026-12-15 定）。
    ///
    /// 新写的界面一律从这里取色、取字号，**别再就地 new Color(...)**：
    /// 以前两个 PrototypeScene 文件里散着约 150 处硬编码颜色，冷暖乱搭。
    ///
    /// 用色原则：
    ///   底色近黑；正文磷光米白；奶龙黄只给标题 / 选中态 / 关键数字；
    ///   警示红只给危险操作、失败、低电量。
    /// </summary>
    public static class UiTheme
    {
        // ── 颜色 ──

        /// <summary>菜单底色 #050507。</summary>
        public static readonly Color Background = new Color(0.020f, 0.020f, 0.027f, 1f);

        /// <summary>正文：磷光米白 #E8E4D6。</summary>
        public static readonly Color Text = new Color(0.910f, 0.894f, 0.839f, 1f);

        /// <summary>次要说明 #7A7A82。</summary>
        public static readonly Color TextDim = new Color(0.478f, 0.478f, 0.510f, 1f);

        /// <summary>不可用 / 锁定。</summary>
        public static readonly Color TextDisabled = new Color(0.32f, 0.32f, 0.35f, 1f);

        /// <summary>强调：奶龙黄 #F2C94C。</summary>
        public static readonly Color Accent = new Color(0.949f, 0.788f, 0.298f, 1f);

        /// <summary>强调色的高亮（悬停在主按钮上）。</summary>
        public static readonly Color AccentBright = new Color(1f, 0.93f, 0.62f, 1f);

        /// <summary>警示红 #C8323C。</summary>
        public static readonly Color Danger = new Color(0.784f, 0.196f, 0.235f, 1f);

        /// <summary>警示红的高亮（悬停在危险按钮上）。</summary>
        public static readonly Color DangerBright = new Color(1f, 0.36f, 0.38f, 1f);

        /// <summary>卡片 / 面板底。</summary>
        public static readonly Color Panel = new Color(0.055f, 0.060f, 0.075f, 0.94f);

        /// <summary>卡片描边（淡米白）。</summary>
        public static readonly Color PanelEdge = new Color(0.910f, 0.894f, 0.839f, 0.16f);

        // ── 字号（1920×1080 设计像素）──
        // ⚠️ 最小 24：CanvasScaler 在小窗口里会缩到 0.55 倍左右，再小就糊成一片。

        public const int SizeTitle = 80;
        public const int SizeHeading = 52;
        public const int SizeButton = 34;
        public const int SizeBody = 30;
        public const int SizeSmall = 24;

        /// <summary>按 AI 等级（0~20）给颜色：低 = 米白，中 = 奶龙黄，高 = 警示红。</summary>
        public static Color ForDifficulty(int level)
        {
            if (level >= 13)
            {
                return Danger;
            }

            if (level >= 7)
            {
                return Accent;
            }

            return Text;
        }

        /// <summary>把颜色转成 rich text 用的 #RRGGBB。</summary>
        public static string Hex(Color color)
        {
            return "#" + ColorUtility.ToHtmlStringRGB(color);
        }
    }
}
