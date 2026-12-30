using NailongFNAF.UI;
using NUnit.Framework;

namespace NailongFNAF.Tests
{
    /// <summary>
    /// 鼠标 → 转头量的映射。
    ///
    /// 2026-12-28 用户定稿：「一旦越过判定线就完全转动，替代之前的跟随机制」，死区宽度定在「五分之三」
    /// （半宽 0.30 → 共 60%，屏幕横向 20%~80%）。
    /// 这个测试盯四件事：
    /// 1. **死区真的不动** —— 屏幕横向 20%~80% 这一段，画面必须纹丝不动
    /// 2. **越线就满转** —— 刚过判定线就是 ±1，没有中间值（旧的比例跟随已删）
    /// 3. **仍然能满转** —— 两侧边角要能转到 ±1，侧门、墙按钮才进得了画面
    /// 4. **死区大小钉死** —— 常量被人顺手改掉会先炸
    /// </summary>
    public class ViewPanMappingTests
    {
        private const float DeadZone = ViewPanMapping.DefaultDeadZone;

        /// <summary>浮点比较容差。</summary>
        private const float Epsilon = 0.0001f;

        [Test]
        public void 中心死区里转头量恒为零()
        {
            // 半宽 0.30 → [0.20, 0.80] 整段；边界值也算死区
            for (float x = 0.5f - DeadZone; x <= 0.5f + DeadZone + Epsilon; x += 0.005f)
            {
                Assert.AreEqual(0f, ViewPanMapping.Map(x, DeadZone), Epsilon,
                    "x=" + x + " 落在死区里，镜头不该动");
            }
        }

        [Test]
        public void 越过判定线就直接满转()
        {
            float leftLine = 0.5f - DeadZone;   // 0.20
            float rightLine = 0.5f + DeadZone;  // 0.80

            Assert.AreEqual(-1f, ViewPanMapping.Map(leftLine - 0.001f, DeadZone), Epsilon, "刚过左线就满左转");
            Assert.AreEqual(1f, ViewPanMapping.Map(rightLine + 0.001f, DeadZone), Epsilon, "刚过右线就满右转");

            // 越线之后一路都是满转，不会再随鼠标位置变（旧的线性跟手段已删）
            for (float x = rightLine + 0.001f; x <= 1.0001f; x += 0.002f)
            {
                Assert.AreEqual(1f, ViewPanMapping.Map(x, DeadZone), Epsilon, "x=" + x + " 越线后应保持满转");
            }

            for (float x = leftLine - 0.001f; x >= -0.0001f; x -= 0.002f)
            {
                Assert.AreEqual(-1f, ViewPanMapping.Map(x, DeadZone), Epsilon, "x=" + x + " 越线后应保持满转");
            }
        }

        [Test]
        public void 映射结果只有负一零正一没有中间值()
        {
            // 旧机制在死区外是「按鼠标位置比例跟随」；现在只有不动 / 满转两端。
            for (float x = -0.1f; x <= 1.1f; x += 0.001f)
            {
                float pan = ViewPanMapping.Map(x, DeadZone);
                float abs = pan < 0f ? -pan : pan;
                Assert.IsTrue(abs == 0f || abs == 1f, "x=" + x + " 处出现了中间值 " + pan);
            }
        }

        [Test]
        public void 推到边角能满转()
        {
            // 满转是硬需求：侧门和墙按钮要转到 ±70° 才进得了画面
            Assert.AreEqual(1f, ViewPanMapping.Map(1f, DeadZone), Epsilon, "屏幕最右要满转");
            Assert.AreEqual(-1f, ViewPanMapping.Map(0f, DeadZone), Epsilon, "屏幕最左要满转");
        }

        [Test]
        public void 左右完全对称()
        {
            for (float offset = 0f; offset <= 0.6f; offset += 0.01f)
            {
                float right = ViewPanMapping.Map(0.5f + offset, DeadZone);
                float left = ViewPanMapping.Map(0.5f - offset, DeadZone);
                Assert.AreEqual(-right, left, Epsilon,
                    "偏 " + offset + " 时左右不对称：" + left + " vs " + right);
            }
        }

        [Test]
        public void 默认档位是半宽零点三死区共占百分之六十()
        {
            // 2026-12-28：用户把死区定在「五分之三」→ 半宽 0.30（共 60%，0.20~0.80），越过判定线直接满转。
            // 常量被人顺手改掉的话这里会先炸：死区再宽会把满转段挤窄，
            // 挤到按钮满转时的屏幕 x（16:9 在 0.944）以外就压不住墙按钮了。
            Assert.AreEqual(0.30f, ViewPanMapping.DefaultDeadZone, Epsilon);
            Assert.AreEqual(0.60f, ViewPanMapping.DefaultDeadZone * 2f, Epsilon, "死区应共占屏幕宽度的 60%");

            float rightLine = 0.5f + ViewPanMapping.DefaultDeadZone;
            Assert.AreEqual(0.80f, rightLine, Epsilon);
            Assert.AreEqual(1f, ViewPanMapping.Map(0.85f), Epsilon, "过了判定线 0.80 就要满转");
        }

        [Test]
        public void 满转段里压得住十六比九的墙按钮()
        {
            // 墙按钮满转时投影 x = 0.5 + 0.7892 / 宽高比（见 PrototypeScene.BuildWallButtons）。
            // 16:9 → 0.944，落在满转段 [0.80, 1] 里，鼠标能压住、点得到。
            float button = 0.5f + 0.7892f / (16f / 9f);
            Assert.Greater(button, 0.5f + ViewPanMapping.DefaultDeadZone + 0.01f);
            Assert.AreEqual(1f, ViewPanMapping.Map(button, DeadZone), Epsilon);
        }

        [Test]
        public void 取消死区后除了正中心都立刻满转()
        {
            // 死区设 0 只剩鼠标正中心是 0
            Assert.AreEqual(0f, ViewPanMapping.Map(0.5f, 0f), Epsilon);
            Assert.AreEqual(1f, ViewPanMapping.Map(0.6f, 0f), Epsilon);
            Assert.AreEqual(-1f, ViewPanMapping.Map(0.4f, 0f), Epsilon);
        }

        [Test]
        public void 参数退化时不会炸()
        {
            // 负死区当 0 处理
            Assert.AreEqual(ViewPanMapping.Map(0.9f, 0f), ViewPanMapping.Map(0.9f, -0.5f), Epsilon);

            // 输入超出 0~1 也要钳住，不能转过头
            Assert.AreEqual(1f, ViewPanMapping.Map(2f, 0.05f), Epsilon);
            Assert.AreEqual(-1f, ViewPanMapping.Map(-1f, 0.05f), Epsilon);

            // 死区大到吃满半边（0.5）→ 永远正前方，不除零不 NaN
            Assert.AreEqual(0f, ViewPanMapping.Map(0.9f, 0.5f), Epsilon);
            Assert.AreEqual(0f, ViewPanMapping.Map(0f, 0.5f), Epsilon);
        }
        // ── 设置页的鼠标灵敏度（2026-12-30 从 occluder-v2 移植回来）──
        // 主线映射只有「死区 / 满转」两段，灵敏度调的是判定线离中心多远：
        //   EffectiveDeadZone(0.30, s) = 0.30 / s（夹到最大 0.45）。
        // 三个必须守住的性质：默认 1.0 手感不变；越灵敏越早满转；鼠标推到边永远转得动。

        [Test]
        public void 灵敏度一保持原死区()
        {
            Assert.AreEqual(DeadZone, ViewPanMapping.EffectiveDeadZone(DeadZone, 1f), Epsilon);
            Assert.AreEqual(ViewPanMapping.Map(0.85f, DeadZone),
                ViewPanMapping.Map(0.85f, DeadZone, 1f), Epsilon);
        }

        [Test]
        public void 调高灵敏度判定线更靠中间()
        {
            float normal = ViewPanMapping.EffectiveDeadZone(DeadZone, 1f);
            float fast = ViewPanMapping.EffectiveDeadZone(DeadZone, 1.5f);
            float fastest = ViewPanMapping.EffectiveDeadZone(DeadZone, 2f);

            Assert.Less(fast, normal);
            Assert.Less(fastest, fast);
            Assert.AreEqual(0.20f, fast, Epsilon);
            Assert.AreEqual(0.15f, fastest, Epsilon);
        }

        [Test]
        public void 调低灵敏度判定线更靠边但推到底仍能满转()
        {
            float slow = ViewPanMapping.EffectiveDeadZone(DeadZone, 0.5f);
            Assert.Greater(slow, DeadZone);
            Assert.AreEqual(0.45f, slow, Epsilon);

            // 判定线外移之后，原来刚过 0.30 的位置不再转头……
            Assert.AreEqual(0f, ViewPanMapping.Map(0.5f + 0.31f, DeadZone, 0.5f), Epsilon);
            // ……但推到屏幕最边上还是必须满转（墙按钮 / 门按钮都在边上）
            Assert.AreEqual(1f, ViewPanMapping.Map(1f, DeadZone, 0.5f), Epsilon);
            Assert.AreEqual(-1f, ViewPanMapping.Map(0f, DeadZone, 0.5f), Epsilon);
        }

        [Test]
        public void 灵敏度越界被夹回合法范围()
        {
            Assert.AreEqual(ViewPanMapping.EffectiveDeadZone(DeadZone, 2f),
                ViewPanMapping.EffectiveDeadZone(DeadZone, 99f), Epsilon);
            Assert.AreEqual(ViewPanMapping.EffectiveDeadZone(DeadZone, 0.5f),
                ViewPanMapping.EffectiveDeadZone(DeadZone, -5f), Epsilon);
        }

        [Test]
        public void 任何灵敏度下映射仍只有负一零正一()
        {
            foreach (float sensitivity in new[] { 0.5f, 0.8f, 1f, 1.5f, 2f })
            {
                for (float x = 0f; x <= 1.0001f; x += 0.01f)
                {
                    float pan = ViewPanMapping.Map(x, DeadZone, sensitivity);
                    float abs = pan < 0f ? -pan : pan;
                    Assert.IsTrue(abs == 0f || abs == 1f,
                        "s=" + sensitivity + " x=" + x + " pan=" + pan);
                }
            }
        }
    }
}
