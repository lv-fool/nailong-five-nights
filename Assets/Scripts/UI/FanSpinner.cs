using UnityEngine;

namespace NailongFNAF.UI
{
    /// <summary>
    /// 让办公室桌上那台小风扇的扇叶转起来。挂在 Office3DModel/SmallParts/Fan 上，
    /// 运行时由 OfficeRoom 在实例化预制体后自动 AddComponent（不改预制体）。
    /// 绕本地 Z 轴旋转 FanBlades（扇叶面朝 -z，朝玩家），关机时停转。
    /// </summary>
    public class FanSpinner : MonoBehaviour
    {
        [Tooltip("度/秒。正数 = 逆时针（从玩家这边看）。")]
        public float DegreesPerSecond = 1500f;

        private Transform _blades;

        private void Start()
        {
            _blades = transform.Find("FanBlades");
        }

        private void Update()
        {
            if (_blades == null)
            {
                _blades = transform.Find("FanBlades");
                if (_blades == null)
                {
                    return;
                }
            }

            var gm = NailongFNAF.Core.GameManager.Instance;
            bool powered = gm == null || !gm.HasPowerOut;
            if (!powered)
            {
                return;
            }

            float speed = DegreesPerSecond;
            // 监控升起时也照转；被抓住 / 结算后停下
            if (gm != null && (gm.HasBeenCaught || gm.HasSurvived))
            {
                return;
            }

            _blades.Rotate(0f, 0f, speed * Time.deltaTime, Space.Self);
        }
    }
}