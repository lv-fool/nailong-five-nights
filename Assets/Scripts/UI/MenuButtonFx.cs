using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NailongFNAF.UI
{
    /// <summary>菜单按钮的角色：决定常态 / 悬停的配色。</summary>
    public enum MenuButtonRole
    {
        Normal,
        Primary,
        Danger
    }

    /// <summary>
    /// FNAF 式文字菜单按钮的悬停效果：文字变亮 + 两侧出现闪烁的 &gt;&gt; &lt;&lt; 光标 + 底板微亮。
    ///
    /// 取代旧的灰紫胶囊按钮（Button 的 ColorTint 过渡）。由
    /// <c>PrototypeScene.MakeMenuButton</c> 挂上并填好引用，不在场景里手配。
    ///
    /// ⚠️ 计时用 <c>Time.unscaledDeltaTime</c>：暂停面板开着时 timeScale = 0。
    /// ⚠️ 只认指针进出，不认 Select：点完按钮 EventSystem 会一直「选中」它，
    ///    认 Select 的话鼠标挪走了光标还挂着。
    /// </summary>
    [DisallowMultipleComponent]
    public class MenuButtonFx : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public Button Button;
        public Image Plate;
        public Text Label;
        public Text CursorLeft;
        public Text CursorRight;
        public MenuButtonRole Role;

        /// <summary>true = 文字居中，光标贴着文字两侧；false = 左对齐，只有左光标。</summary>
        public bool Centered = true;

        private bool _hovered;
        private float _heat;
        private string _measuredText;
        private float _measuredHalfWidth;

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovered = false;
        }

        private void OnEnable()
        {
            Apply();
        }

        private void OnDisable()
        {
            // 视图切走时复位，免得下次打开还亮着
            _hovered = false;
            _heat = 0f;
            Apply();
        }

        private void Update()
        {
            bool live = Button == null || Button.interactable;
            float target = _hovered && live ? 1f : 0f;
            _heat = Mathf.MoveTowards(_heat, target, Time.unscaledDeltaTime * 9f);
            Apply();
        }

        private void Apply()
        {
            bool live = Button == null || Button.interactable;

            Color baseText = Role == MenuButtonRole.Primary ? UiTheme.Accent : UiTheme.Text;
            Color hotText;
            switch (Role)
            {
                case MenuButtonRole.Primary:
                    hotText = UiTheme.AccentBright;
                    break;
                case MenuButtonRole.Danger:
                    hotText = UiTheme.DangerBright;
                    break;
                default:
                    hotText = UiTheme.Accent;
                    break;
            }

            if (Label != null)
            {
                Label.color = live ? Color.Lerp(baseText, hotText, _heat) : UiTheme.TextDisabled;
            }

            // 光标：跟着热度淡入，再叠一点电压不稳似的闪
            float flicker = 0.78f + 0.22f * Mathf.Sin(Time.unscaledTime * 21f);
            float cursorAlpha = _heat * flicker;
            float slide = (1f - _heat) * 14f;

            if (Centered && Label != null && _measuredText != Label.text)
            {
                _measuredText = Label.text;
                _measuredHalfWidth = Label.preferredWidth * 0.5f;
            }

            if (CursorLeft != null)
            {
                CursorLeft.color = new Color(hotText.r, hotText.g, hotText.b, cursorAlpha);
                if (Centered)
                {
                    CursorLeft.rectTransform.anchoredPosition =
                        new Vector2(-_measuredHalfWidth - 26f - slide, 0f);
                }
                else
                {
                    CursorLeft.rectTransform.anchoredPosition = new Vector2(6f - slide, 0f);
                }
            }

            if (CursorRight != null)
            {
                CursorRight.color = new Color(hotText.r, hotText.g, hotText.b, cursorAlpha);
                CursorRight.rectTransform.anchoredPosition =
                    new Vector2(_measuredHalfWidth + 26f + slide, 0f);
            }

            if (Plate != null)
            {
                Color plate;
                float alpha;
                switch (Role)
                {
                    case MenuButtonRole.Primary:
                        plate = UiTheme.Accent;
                        alpha = live ? 0.10f + 0.10f * _heat : 0.03f;
                        break;
                    case MenuButtonRole.Danger:
                        plate = UiTheme.Danger;
                        alpha = live ? 0.16f * _heat : 0f;
                        break;
                    default:
                        plate = UiTheme.Text;
                        alpha = live ? 0.08f * _heat : 0f;
                        break;
                }

                // 透明也照样接收点击（Image 默认不做 alpha 命中测试）
                Plate.color = new Color(plate.r, plate.g, plate.b, alpha);
            }
        }
    }
}
