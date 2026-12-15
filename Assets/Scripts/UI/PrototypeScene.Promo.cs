using System.Collections;
using NailongFNAF.Core;
using NailongFNAF.Gameplay;
using UnityEngine;
using UnityEngine.UI;

namespace NailongFNAF.UI
{
    /// <summary>
    /// 拍片模式 —— 宣传片《夜班》的游戏内自动演出。
    ///
    /// 目的：宣传片分镜里那些「转头 / 升监控 / 她抢监控 / 噜噜堵在正门 / 手电闪三次 /
    /// 被她按着监控抓走 / 死亡画面道歉」在游戏里都有现成机制，但要人在键盘上
    /// 一秒不差地掐出来太难。这里把它们编成一段自动演出，**按 F9 开始，录一次屏就够**。
    ///
    /// 用法：
    ///   · 游戏里按 <b>F9</b>（或 F1 调试面板的「拍片模式」按钮）→ 倒计时 3 秒 → 自动演。
    ///   · 每段开头有 1.2 秒黑底字板（TAKE 几 / 这段叫什么 / 几秒），剪的时候
    ///     把黑场当剪辑点扔掉就行。
    ///   · 全程约 90 秒，结束停在死亡画面；再按 F9 可以整个重拍一遍。
    ///
    /// ⚠️ 三个要点（改这段代码之前先看）：
    ///   1. 演出**必须先于 HandleMenu 跑**（见 PrototypeScene.Update）：死亡面板会把
    ///      _menuOpen 打开，那之后 Update 直接 return，收尾的「停 6 秒录道歉、
    ///      再放完成板」只能靠 TickPromoEarly 继续推。
    ///   2. 最后一段必须**先 ForceMonitorGrab() 再 1.2 秒内 DebugTriggerJumpscare()** ——
    ///      死亡画面左下角那句道歉只在「她的锅」5 秒归因窗口内才会出现
    ///      （NaibaoApology.MonitorWindow）。这是全片唯一的人声。
    ///   3. TAKE 1~4 期间每帧把四只敌人按回各自路径起点：拍一遍要八十多秒，
    ///      不按住的话它们会自己在镜头外摸到门口，在录制中途跳杀。
    /// </summary>
    public partial class PrototypeScene
    {
        /// <summary>故事模式第几夜开拍。下标 1 = 第二夜：奶包开始「手欠」，噜噜活动度 3。</summary>
        private const int PromoStoryNight = 1;

        /// <summary>每段开头的黑底字板时长（秒）。</summary>
        private const float PromoBoardSeconds = 1.2f;

        private bool _promoActive;
        private Coroutine _promoRoutine;

        /// <summary>当前拍第几段（TAKE 0~8）。敌人按住逻辑靠它判断阶段。</summary>
        private int _promoTake;

        /// <summary>演出脚本指定的转头目标，由 UpdateView 的 promo 分支取用。</summary>
        private float _promoTargetPan;

        private Image _promoBoard;
        private Text _promoTitle;
        private Text _promoSub;

        /// <summary>命令行给了 -promo 就自动开拍：第一次 TickPromoEarly 时检查一次。</summary>
        private bool _promoAutoChecked;

        // ---------------------------------------------------------------
        // 入口 / 退出
        // ---------------------------------------------------------------

        /// <summary>
        /// 每帧第一件事（在 HandleMenu 之前）：F9 开关拍片模式 + 演出期间按住敌人。
        /// </summary>
        private void TickPromoEarly(GameManager gm)
        {
            // 命令行带 -promo 就直接开拍，不用人去按 F9（录屏时窗口不用抢焦点）。
            if (!_promoAutoChecked && gm != null)
            {
                _promoAutoChecked = true;

                if (PromoRequestedByCommandLine())
                {
                    StartPromo();
                }
            }

            if (Input.GetKeyDown(KeyCode.F9))
            {
                if (_promoActive)
                {
                    StopPromo();
                }
                else
                {
                    StartPromo();
                }

                return;
            }

            // 只在 TAKE 0~4 期间按住敌人：TAKE 5 要靠 DebugTeleport(-1) 把噜噜送到正门，
            // 一直按着会立刻把它拽回起点。
            if (_promoActive && _promoTake <= 4)
            {
                PinPromoEnemies();
            }
        }

        /// <summary>看命令行里有没有 -promo（Unity 会把播放器参数原样放进 GetCommandLineArgs）。</summary>
        private static bool PromoRequestedByCommandLine()
        {
            string[] args = System.Environment.GetCommandLineArgs();

            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "-promo", System.StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private void StartPromo()
        {
            if (_promoActive)
            {
                return;
            }

            if (GameManager.Instance == null)
            {
                return;
            }

            _promoActive = true;
            HideDebugPanel();
            EnsurePromoBoard();
            _promoRoutine = StartCoroutine(RunPromo());
        }

        private void StopPromo()
        {
            if (_promoRoutine != null)
            {
                StopCoroutine(_promoRoutine);
                _promoRoutine = null;
            }

            _promoActive = false;
            _promoTake = 0;
            _promoTargetPan = 0f;
            HidePromoBoard();

            var gm = GameManager.Instance;

            if (gm != null)
            {
                // 中途退出时通话面板可能还开着，别让它留在画面上
                gm.EndNaibaoCall();

                if (gm.Naibao != null)
                {
                    gm.Naibao.SuppressMischief = false;
                }
            }
        }

        /// <summary>F1 调试面板上的「拍片模式」按钮入口。</summary>
        private void DebugStartPromo()
        {
            StartPromo();
        }

        /// <summary>把调试面板收起来 —— 它不该出现在录屏里。</summary>
        private void HideDebugPanel()
        {
            _debugVisible = false;

            if (_debugGroup != null)
            {
                _debugGroup.alpha = 0f;
                _debugGroup.blocksRaycasts = false;
                _debugGroup.interactable = false;
            }
        }

        // ---------------------------------------------------------------
        // 演出脚本
        // ---------------------------------------------------------------

        private IEnumerator RunPromo()
        {
            var gm = GameManager.Instance;
            if (gm == null)
            {
                StopPromo();
                yield break;
            }

            // 开拍倒计时：给录屏的人留几秒切到录制软件。
            yield return PromoCountdown();

            // ── TAKE 0：游戏自己的标题页（片头素材）──
            yield return PromoBoard("TAKE 0 · 标题页", "5 秒 · 片头就用这一屏");
            _promoTake = 0;
            OpenTitle();
            yield return new WaitForSeconds(5f);

            // ── TAKE 1：开场张望 ──
            yield return PromoBoard("TAKE 1 · 张望", "9 秒 · 左右各看一眼");
            _promoTake = 1;
            OnNightClicked(PromoStoryNight);

            // ⚠️ OnNightClicked 会换一个新的 NaibaoDirector，所以这个开关必须在这里设，
            // 不能放在 StartPromo。她的台词/抢监控照旧，只是不再随机自己闹。
            if (gm.Naibao != null)
            {
                gm.Naibao.SuppressMischief = true;
            }

            yield return new WaitForSeconds(1.3f);          // 等入场黑幕淡出
            yield return PromoPanTo(-0.85f, 2.0f);          // 先往左墙
            yield return new WaitForSeconds(0.6f);
            yield return PromoPanTo(0f, 1.2f);
            yield return PromoPanTo(0.90f, 2.0f);           // 再往右墙
            yield return new WaitForSeconds(0.6f);
            yield return PromoPanTo(0f, 1.1f);
            yield return new WaitForSeconds(0.4f);

            // ── TAKE 2：她替他看，什么都没有 ──
            yield return PromoBoard("TAKE 2 · 监控", "9 秒 · 三个空机位");
            _promoTake = 2;
            ToggleMonitor(gm);                              // 监控升起
            yield return new WaitForSeconds(1.2f);
            SelectCamera(gm, 0);                            // CAM 1A SHOW STAGE
            yield return new WaitForSeconds(2.0f);
            SelectCamera(gm, 1);                            // CAM 1B DINING AREA
            yield return new WaitForSeconds(2.0f);
            SelectCamera(gm, 3);                            // CAM 2A
            yield return new WaitForSeconds(1.6f);
            SelectCamera(gm, 6);                            // CAM 4A
            yield return new WaitForSeconds(1.4f);
            ToggleMonitor(gm);                              // 监控落下
            yield return new WaitForSeconds(0.7f);

            // ── TAKE 3：桌上那部手机，她在那儿 ──
            yield return PromoBoard("TAKE 3 · 手机", "9 秒 · 她就在桌上那部手机里");
            _promoTake = 3;
            yield return PromoPanTo(0f, 0.5f);               // 先回正前，手机在视野中间

            int callNight = _enemyDirector != null ? _enemyDirector.NightIndex : 0;
            bool callCustom = _enemyDirector != null && _enemyDirector.CustomActive;
            bool callOpen = gm.StartNaibaoCall(callNight, callCustom);

            yield return new WaitForSeconds(1.4f);          // 等通话面板弹出来

            if (callOpen)
            {
                gm.AdvanceNaibaoCall();                     // 翻一句，画面有变化
            }

            yield return new WaitForSeconds(5.6f);

            if (callOpen)
            {
                gm.EndNaibaoCall();                         // 挂断，回到办公室
            }

            yield return new WaitForSeconds(0.6f);

            // ── TAKE 4：她抢监控 ──
            yield return PromoBoard("TAKE 4 · 她抢监控", "9 秒 · 她自己按住的");
            _promoTake = 4;
            gm.SetCamera(1);                                // 先对到空餐厅
            yield return new WaitForSeconds(0.6f);
            if (gm.Naibao != null)
            {
                gm.Naibao.ForceMonitorGrab();               // 监控自己升起来，2.6 秒后落下
            }


            yield return new WaitForSeconds(8.0f);

            // ── TAKE 5：正门口已经站着人 ──
            yield return PromoBoard("TAKE 5 · 门口", "3 秒 · 监控落下就看见它");
            _promoTake = 5;
            yield return PromoPanTo(0f, 0.5f);

            EnemyBrain lulu = _enemyDirector != null ? _enemyDirector.GetBrain(EnemyId.Lulu) : null;
            if (lulu != null)
            {
                lulu.DebugTeleport(-1);                     // -1 = 直接站在正门口
            }

            yield return new WaitForSeconds(3.0f);

            // ── TAKE 6：手电闪三次（她闪够四次才会走）──
            yield return PromoBoard("TAKE 6 · 手电", "8 秒 · 闪三次，差一次");
            _promoTake = 6;
            yield return PromoPanTo(0f, 0.6f);
            yield return new WaitForSeconds(0.5f);

            for (int i = 0; i < 3; i++)
            {
                gm.SetFlashlight(true);
                yield return new WaitForSeconds(0.4f);
                gm.SetFlashlight(false);
                yield return new WaitForSeconds(i < 2 ? 1.6f : 1.8f);
            }

            // ── TAKE 7：慌乱 ──
            yield return PromoBoard("TAKE 7 · 慌乱", "4 秒 · 来回找它");
            _promoTake = 7;
            yield return PromoPanTo(0.90f, 0.45f);
            yield return PromoPanTo(-0.90f, 0.55f);
            yield return PromoPanTo(0.75f, 0.50f);
            yield return PromoPanTo(-0.60f, 0.50f);
            yield return PromoPanTo(0f, 0.70f);

            // ── TAKE 8：她按住监控的这一下，是最后一次 ──
            yield return PromoBoard("TAKE 8 · 抓", "3.6 秒 · 监控升起的瞬间");
            _promoTake = 8;
            yield return PromoPanTo(0f, 0.3f);
            if (gm.Naibao != null)
            {
                gm.Naibao.ForceMonitorGrab();               // ⚠️ 先记她的锅
            }


            yield return new WaitForSeconds(1.2f);          // ⚠️ 5 秒归因窗口内动手
            DebugTriggerJumpscare(EnemyId.Lulu);
            yield return new WaitForSeconds(2.4f);

            // ── 收尾：死亡画面自己弹出来，停 6 秒把左下角那句道歉录完 ──
            float waited = 0f;
            while (!_endShown && waited < 10f)
            {
                waited += Time.deltaTime;
                yield return null;
            }

            yield return new WaitForSeconds(6f);

            yield return PromoBoard("拍摄完成", "按 F9 可以再拍一遍");
            yield return new WaitForSeconds(6f);

            StopPromo();
        }

        /// <summary>演出里的一次转头：把 _promoTargetPan 缓到目标值（比 SmoothDamp 更慢、更像默片）。</summary>
        private IEnumerator PromoPanTo(float targetPan, float seconds)
        {
            float from = _promoTargetPan;

            if (seconds <= 0f)
            {
                _promoTargetPan = targetPan;
                yield return null;
                yield break;
            }

            float t = 0f;
            while (t < seconds)
            {
                t += Time.deltaTime;
                _promoTargetPan = Mathf.Lerp(from, targetPan, Mathf.Clamp01(t / seconds));
                yield return null;
            }

            _promoTargetPan = targetPan;
        }

        /// <summary>开拍前倒计时。故意慢一点，让录屏的人来得及按开始。</summary>
        private IEnumerator PromoCountdown()
        {
            EnsurePromoBoard();

            _promoTitle.text = "拍片模式";
            _promoSub.text = "请开始录制 · 按 F9 可以随时退出";
            ShowPromoBoard();
            yield return new WaitForSeconds(2.0f);

            string[] steps = { "3", "2", "1" };
            for (int i = 0; i < steps.Length; i++)
            {
                _promoTitle.text = steps[i];
                _promoSub.text = string.Empty;
                ShowPromoBoard();
                yield return new WaitForSeconds(1.0f);
            }

            _promoTitle.text = "开始";
            _promoSub.text = "全程约 90 秒";
            ShowPromoBoard();
            yield return new WaitForSeconds(0.8f);

            HidePromoBoard();
            yield return null;
        }

        /// <summary>黑底字板：段号 + 这段叫什么。剪的时候黑场就是剪辑点。</summary>
        private IEnumerator PromoBoard(string title, string sub)
        {
            EnsurePromoBoard();
            _promoTitle.text = title;
            _promoSub.text = sub;
            ShowPromoBoard();
            yield return new WaitForSeconds(PromoBoardSeconds);
            HidePromoBoard();
            yield return null;   // 空一帧，别让板子挡掉这段的第一帧画面
        }

        // ---------------------------------------------------------------
        // 字板与「按住敌人」
        // ---------------------------------------------------------------

        private void EnsurePromoBoard()
        {
            if (_promoBoard != null)
            {
                return;
            }

            _promoBoard = MakeFullScreenImage("PromoBoard", new Color(0.04f, 0.04f, 0.05f, 1f));
            _promoBoard.gameObject.SetActive(false);

            _promoTitle = MakeText(_promoBoard.transform, "PromoTitle", string.Empty,
                TextAnchor.MiddleCenter, 64, Color.white);
            PlaceRect(_promoTitle.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 46f), new Vector2(1700f, 120f));

            _promoSub = MakeText(_promoBoard.transform, "PromoSub", string.Empty,
                TextAnchor.MiddleCenter, 30, new Color(0.72f, 0.72f, 0.76f));
            PlaceRect(_promoSub.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -46f), new Vector2(1700f, 80f));
        }

        private void ShowPromoBoard()
        {
            if (_promoBoard == null)
            {
                return;
            }

            _promoBoard.gameObject.SetActive(true);

            // 菜单 / 死亡面板也会置顶自己，所以每次显示都再压到最上层
            _promoBoard.transform.SetAsLastSibling();
        }

        private void HidePromoBoard()
        {
            if (_promoBoard != null)
            {
                _promoBoard.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// 把四只敌人按回各自路径起点（它们一动就拽回来）。
        /// 不是「设为不能动」，只是每帧把 Stage 打回 0 —— 比改 AI 参数安全，
        /// 也不会影响后面 TAKE 4 手动把噜噜送到门口。
        /// </summary>
        private void PinPromoEnemies()
        {
            if (_enemyDirector == null)
            {
                return;
            }

            PinPromoEnemy(EnemyId.Niulai, 0);    // 牛来：CAM 1A 起步
            PinPromoEnemy(EnemyId.Daishu, 0);    // 袋鼠：CAM 1A 起步
            PinPromoEnemy(EnemyId.Lulu, 2);      // 噜噜：CAM 1C 起步
            PinPromoEnemy(EnemyId.Nailong, 1);   // 奶龙：CAM 1B 起步
        }

        private void PinPromoEnemy(EnemyId id, int pathStartCamera)
        {
            EnemyBrain brain = _enemyDirector.GetBrain(id);
            if (brain != null)
            {
                brain.DebugTeleport(pathStartCamera);
            }
        }
    }
}
