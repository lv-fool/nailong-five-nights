namespace NailongFNAF.UI
{
    /// <summary>
    /// 鼠标位置 → 转头量（`_pan`）的映射 —— **纯逻辑，不引用 UnityEngine**，可脱机测试。
    ///
    /// ## 2026-12-28 定稿：宽死区 + 越线直接满转
    /// 用户原话：「一旦越过判定线就完全转动，替代之前的跟随机制」，随后把死区宽度定在「五分之三」
    /// （半宽 0.30 → 死区共占 60%，屏幕横向 20%~80%）。
    ///
    /// 现在只有两段：
    ///   · 中心死区 [0.20, 0.80]（1920 宽下正中 1152px）—— 鼠标怎么晃，转头量都是 0；
    ///   · 越过 20% / 80% 这两条判定线 —— **立刻给满转 ±1（±70°）**，不再有「按鼠标位置
    ///     比例线性跟随」的中间段。
    ///
    /// ## 为什么删掉线性跟随
    /// 鼠标位置同时决定「看哪边」和「鼠标在哪」，墙上的按钮又跟着墙走。
    /// 绝对线性映射下墙上的点滑得比鼠标快，永远追不上（推导见 `PrototypeScene.BuildWallButtons`）。
    /// 旧的三段式（死区 → 线性跟手 → 饱和区）就是为了压住墙按钮；现在只剩「不动 / 满转」两端，
    /// 满转段是屏幕两侧各 20%（0.80~1，另一侧对称）。16:9 下墙按钮满转时投影在 x≈0.944，
    /// 落在满转段里 → 仍然压得住、点得到；宽高比到约 2.6:1 都还够。
    /// （满转段变窄了：0.5 + 0.7892 / 宽高比 > 0.80 → 宽高比 < 2.63）
    ///
    /// ## 缓动还在
    /// `Map` 只决定目标值（-1 / 0 / +1）；从正前方转到满转的那 70° 仍由 PrototypeScene 里的
    /// SmoothDamp（`TurnSmoothTime` = 0.10s）过渡，不是一帧瞬移。
    /// </summary>
    public static class ViewPanMapping
    {
        /// <summary>
        /// 中心死区半宽（屏幕宽度的比例）：0.30 → 死区 [0.20, 0.80]，共占 60%，
        /// 1920 宽下正中 1152px 完全不动。越过这条线就直接满转（见 <see cref="Map"/>）。
        ///
        /// 历史：2026-11-03「镜头跟随太晃」加 0.10 → 2026-12-28 0.15 → 0.20（「再宽」）
        /// → 0.30（用户定「五分之三」）。
        /// </summary>
        public const float DefaultDeadZone = 0.30f;

        /// <summary>
        /// 把鼠标横坐标映射成转头量：死区内 0；越过判定线直接 ±1（满转，没有中间值）。
        /// </summary>
        /// <param name="mouseX01">鼠标横坐标，0 = 屏幕最左、1 = 最右</param>
        /// <param name="deadZone">中心死区半宽，&lt;= 0 表示取消死区（只剩鼠标正中心那一点是 0）</param>
        /// <returns>-1 满左、0 正前方、+1 满右</returns>
        public static float Map(float mouseX01, float deadZone)
        {
            if (deadZone < 0f)
            {
                deadZone = 0f;
            }

            float offset = mouseX01 - 0.5f;
            float distance = offset < 0f ? -offset : offset;

            if (distance <= deadZone)
            {
                return 0f;
            }

            return offset < 0f ? -1f : 1f;
        }

        /// <summary>用默认死区映射（项目实际用的那一档）。</summary>
        public static float Map(float mouseX01)
        {
            return Map(mouseX01, DefaultDeadZone);
        }

        /// <summary>灵敏度下限（设置菜单里的最小档）。</summary>
        public const float MinSensitivity = 0.5f;

        /// <summary>灵敏度上限（设置菜单里的最大档）。</summary>
        public const float MaxSensitivity = 2f;

        /// <summary>设置菜单一步加 / 减多少灵敏度。</summary>
        public const float SensitivityStep = 0.1f;

        /// <summary>
        /// 把「设置页的鼠标灵敏度」折成实际生效的死区半宽。
        ///
        /// 主线的映射只有「死区 / 满转」两段（没有线性跟随段可掰弯），
        /// 所以灵敏度调的是**判定线离中心多远**：
        ///   · s &gt; 1 → 判定线更靠中间（0.30 → 0.15 @ 2.0×），轻轻一移就满转，更灵敏；
        ///   · s &lt; 1 → 判定线更靠边（0.30 → 0.45 @ 0.5×），要推到屏幕边缘附近才转，更稳。
        /// 上限 0.45 是为了永远留出屏幕两侧各 5% 的满转段 —— 再大鼠标推到边也转不动了。
        /// 灵敏度 = 1 时原样返回 deadZone，默认手感不变。
        /// </summary>
        public static float EffectiveDeadZone(float deadZone, float sensitivity)
        {
            if (sensitivity < MinSensitivity)
            {
                sensitivity = MinSensitivity;
            }
            else if (sensitivity > MaxSensitivity)
            {
                sensitivity = MaxSensitivity;
            }

            if (deadZone <= 0f || sensitivity == 1f)
            {
                return deadZone;
            }

            float scaled = deadZone / sensitivity;
            const float MaxDeadZone = 0.45f;
            return scaled > MaxDeadZone ? MaxDeadZone : scaled;
        }

        /// <summary>带灵敏度的映射：先按灵敏度折算死区，再走两段式映射。</summary>
        public static float Map(float mouseX01, float deadZone, float sensitivity)
        {
            return Map(mouseX01, EffectiveDeadZone(deadZone, sensitivity));
        }
    }
}
