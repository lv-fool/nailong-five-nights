using System.Collections.Generic;
using System.IO;
using NailongFNAF.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;
using UnityEngine.SceneManagement;

namespace NailongFNAF.EditorTools
{
    /// <summary>
    /// 用 ProBuilder 搭一个「真实 3D 体块版」的办公室原型场景（独立场景，不动 Main.unity）。
    ///
    /// 尺寸 / 位置 / 贴图色调全部取自 tools/gen_placeholder_art.py 的同一套常量；
    /// 贴图是 tools/art_office3d/bake_office3d_textures.py 用原 handpainted 贴图烘出来的。
    /// 坐标约定一致：y 朝上，玩家朝 +z；相机 (0, 1.30, -1.20)，左右门在 x=±2.6、z∈[-1.8,-0.6]。
    /// 生成物都是 ProBuilder 网格（ProBuilderMesh），可在 Tools → ProBuilder 里继续编辑。
    /// 菜单：奶龙 / 美术 / 生成办公室 3D 场景（ProBuilder）。
    /// </summary>
    public static class Office3DSetup
    {
        public const string ScenePath = "Assets/Scenes/Office3D.unity";
        public const string RuntimePrefabPath = "Assets/Resources/Office3DModel.prefab";
        private const string TexDir = "Assets/Art/Office3D/Textures";
        private const string MatDir = "Assets/Art/Office3D/Materials";
        private const string PrefabDir = "Assets/Art/Office3D/Prefabs";
        private const string MeshDir = "Assets/Art/Office3D/Meshes";

        // 房间（与 gen_placeholder_art.py 的 ROOM_MIN/ROOM_MAX 一致）
        private const float RX0 = -2.60f, RX1 = 2.60f;
        private const float RZ0 = -4.60f, RZ1 = 3.00f;
        private const float RY1 = 2.60f;
        private const float T = 0.10f;      // 墙厚

        // 门洞（米）
        private const float DoorZ0 = -1.80f, DoorZ1 = -0.60f;   // 侧门 z 范围
        private const float DoorH = 2.05f;                       // 侧门高
        private const float FrontX0 = -0.88f, FrontX1 = 0.88f;  // 前门 x 范围
        private const float FrontH = 2.10f;

        /// <summary>
        /// 门框向门洞里多探出的米数。墙在门洞处被切开，切口面和金属门框的内侧面原本
        /// 正好共面 → 转头时 z-fighting 发抖（2026-12-30 用户「还有门框也抖」）。
        /// 让门框内沿比墙切口多探出 3mm，金属就稳稳盖住墙的切口；3mm 对门洞尺寸可忽略。
        /// </summary>
        private const float FrameRecess = 0.003f;

        // 办公桌（DESK_MIN/DESK_MAX）
        private const float DokX0 = -2.00f, DokX1 = 2.00f, DokY1 = 0.80f, DokZ0 = 1.60f, DokZ1 = 2.60f;

        private static Material _matWall, _matFloor, _matCeil, _matDeskSide, _matDeskTop,
            _matMonitor, _matCabinet, _matFrame, _matCorr, _matCorrFloor, _matPaper;
        private static Material _matBladeMetal, _matCup, _matBall, _matLampRed,
            _matLampBulb, _matHandle, _matCrtScreen, _matBtnRed, _matBtnGreen, _matPanel,
            _matCobwebLeft, _matCobwebRight, _matLedGreen;

        [MenuItem("奶龙/美术/生成办公室 3D 场景（ProBuilder）")]
        public static void BuildScene()
        {
            Directory.CreateDirectory("Assets/Scenes");
            EnsureMaterials();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var root = new GameObject("Office3D");
            var room = Child(root, "Room");
            var doors = Child(root, "Doors");
            var furniture = Child(root, "Furniture");
            var props = Child(root, "Props");
            var detail = Child(root, "SmallParts");
            var decor = Child(root, "WallDecor");

            BuildRoom(room.transform);
            BuildDoors(doors.transform);
            BuildDoorFrames(room.transform, doors.transform);
            BuildDesk(furniture.transform);
            BuildProps(props.transform);
            BuildFanDetails(detail.transform);
            BuildDeskClutter(detail.transform);
            BuildWallButtons(detail.transform);
            BuildWallDecor(decor.transform);
            BuildDetailPass(detail.transform, decor.transform, doors.transform);
            BuildCameraAndLights(root.transform);

            BuildPostFxAsset();

            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Office3DSetup] 已生成 " + ScenePath + "（ProBuilder）");
        }

        /// <summary>
        /// 给主游戏（Main.unity 的 OfficeRoom）用的运行时预制体。
        /// 从当前 Office3D 场景的根克隆一份，去掉主游戏自己会接管 / 会重复的东西：
        ///   · Main Camera：主游戏用它自己的 Main Camera（OfficeRoom 控制位置 / 旋转 / FOV）
        ///   · WallPanel_* / *_Button*：主游戏的 UGUI 墙面按钮会按世界点投影，留着会叠出两套
        ///   · Door_Left / Door_Right：主游戏用 3D SpriteRenderer 门板，开门时要能消失
        /// 灯光 LampLight 和环境光由 OfficeRoom 一起带过去。
        /// </summary>
        [MenuItem("奶龙/美术/生成办公室 3D 运行用预制体")]
        public static void BuildRuntimePrefab()
        {
            var root = GameObject.Find("Office3D");
            if (root == null)
            {
                Debug.LogError("[Office3DSetup] 当前场景里没有 Office3D 根物体（先打开 Office3D.unity）");
                return;
            }

            Directory.CreateDirectory("Assets/Resources");
            var clone = UnityEngine.Object.Instantiate(root);
            clone.name = "Office3DModel";
            clone.transform.position = Vector3.zero;
            clone.transform.rotation = Quaternion.identity;
            clone.transform.localScale = Vector3.one;

            string[] drop =
            {
                "Main Camera",
                "WallPanel_Left", "WallPanelFace_Left", "Left_DoorButton", "Left_DoorButtonFace",
                "Left_LightButton", "Left_LightButtonFace",
                "WallPanel_Right", "WallPanelFace_Right", "Right_DoorButton", "Right_DoorButtonFace",
                "Right_LightButton", "Right_LightButtonFace",
                "Door_Left", "Door_Right"
            };
            var doomed = new List<GameObject>();
            foreach (Transform t in clone.GetComponentsInChildren<Transform>(true))
            {
                foreach (string n in drop)
                {
                    if (t.name == n) { doomed.Add(t.gameObject); break; }
                }
            }
            foreach (var go in doomed) UnityEngine.Object.DestroyImmediate(go);

            PrefabUtility.SaveAsPrefabAsset(clone, RuntimePrefabPath);
            UnityEngine.Object.DestroyImmediate(clone);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Office3DSetup] 已生成运行时预制体 " + RuntimePrefabPath +
                      "（去掉 " + doomed.Count + " 个主游戏接管的部件）");
        }

        // ============================================================ 房间

        private static void BuildRoom(Transform parent)
        {
            // 地板 / 天花板：一块薄板，ProBuilder Box。贴图 1 张 = 1 个平铺周期。
            // 周期：地板 0.8m（棋盘 1 格），天花板 2.4m。
            PbBox(parent, "Floor", (RX0 + RX1) * 0.5f, -0.05f, (RZ0 + RZ1) * 0.5f,
                RX1 - RX0, 0.10f, RZ1 - RZ0, _matFloor, 1f / 0.80f, UVMode.WorldXZ);
            PbBox(parent, "Ceiling", (RX0 + RX1) * 0.5f, RY1 + 0.05f, (RZ0 + RZ1) * 0.5f,
                RX1 - RX0, 0.10f, RZ1 - RZ0, _matCeil, 2.4f, UVMode.WorldXZ);

            // 后墙（z=z0 那面）与左/右墙分成几段，留出侧门洞
            // 侧墙：x = ±2.6 的平面；门洞 z∈[-1.8,-0.6]。
            foreach (float sx in new[] { RX0 - T * 0.5f, RX1 + T * 0.5f })
            {
                // 门洞前段（z: RZ1 .. DoorZ1）
                SideWall(parent, sx, (RZ1 + DoorZ1) * 0.5f, RZ1 - DoorZ1, RY1, 0f, "WallSideFront" + sx.ToString("F1"));
                // 门洞后段（z: DoorZ0 .. RZ0）
                SideWall(parent, sx, (DoorZ0 + RZ0) * 0.5f, DoorZ0 - RZ0, RY1, 0f, "WallSideBack" + sx.ToString("F1"));
                // 门楣
                SideWall(parent, sx, (DoorZ0 + DoorZ1) * 0.5f, DoorZ1 - DoorZ0, RY1 - DoorH, DoorH, "WallSideTop" + sx.ToString("F1"));
                // 门洞两侧的金属竖框不在这里建 —— 统一由 BuildDoorFrames 建（内沿要避开墙切口，见 FrameRecess）
            }

            // 后墙整面（z=RZ0-T/2）—— 实际要留出前门洞的话它在前面那面；这是后墙（z=RZ0），
            // 门洞开在 z=RZ1 的前墙（噜噜走正门），所以后墙是整面实墙。
            PbWall(parent, "WallBack", (RX0 + RX1) * 0.5f, RY1 * 0.5f, RZ0 - T * 0.5f,
                RX1 - RX0, RY1, T, _matWall, 2.0f, UVMode.WallXY);

            // 前墙（z=RZ1+T/2），中间留前门洞 x∈[-0.88,0.88]（噜噜走正门）
            float fz = RZ1 + T * 0.5f;
            PbWall(parent, "WallFrontLeft", (RX0 + FrontX0) * 0.5f, RY1 * 0.5f, fz,
                FrontX0 - RX0, RY1, T, _matWall, 2.0f, UVMode.WallXY);
            PbWall(parent, "WallFrontRight", (FrontX1 + RX1) * 0.5f, RY1 * 0.5f, fz,
                RX1 - FrontX1, RY1, T, _matWall, 2.0f, UVMode.WallXY);
            PbWall(parent, "WallFrontTop", (FrontX0 + FrontX1) * 0.5f, FrontH + (RY1 - FrontH) * 0.5f, fz,
                FrontX1 - FrontX0, RY1 - FrontH, T, _matWall, 2.0f, UVMode.WallXY);

            // 走廊：三个方向各一个中空走廊（地面/顶/四壁）。
            // ⚠️ 靠房间的一端必须从墙的**外表面**开始（门洞厚 T=0.1）：之前从内表面
            // （前墙 z=3.0、侧墙 x=±2.6）起建，走廊的端板/顶板与内墙面共面 → z-fighting，
            // 渲染成绕门洞一圈的亮细线（像贴了一圈胶带）。
            CorridorBox(parent, "CorridorLeft", -7.0f, -2.7f, -2.2f, -0.2f, 2.2f, "Left");
            CorridorBox(parent, "CorridorRight", 2.7f, 7.0f, -2.2f, -0.2f, 2.2f, "Right");
            CorridorBox(parent, "CorridorFront", -1.7f, 1.7f, 3.1f, 8.0f, 2.4f, "Front");
        }

        private static void SideWall(Transform parent, float x, float cz, float len, float h, float y0, string name)
        {
            // 侧墙在 x = x, 沿 z 长度 len，从 y0 到 y0+h；UV 用世界平面（z,y），高度不重复
            var go = PbBox(parent, name, x, y0 + h * 0.5f, cz, T, h, len, _matWall, 2.0f, UVMode.WallZY);
        }

        /// <summary>走廊：用几个薄板围出的中空走廊（只建内壁可见面，外面不加壳）。</summary>
        private static void CorridorBox(Transform parent, string name, float x0, float x1, float z0, float z1, float h, string tagItem)
        {
            var root = Child(parent, name);
            float cx = (x0 + x1) * 0.5f, cz = (z0 + z1) * 0.5f;
            float lenX = x1 - x0, lenZ = z1 - z0;
            float tt = 0.05f;
            // 地面
            PbBox(root.transform, "Floor", cx, -tt * 0.5f, cz, lenX, tt, lenZ, _matCorrFloor, 2.4f, UVMode.WorldXZ);
            // 顶
            PbBox(root.transform, "Ceil", cx, h + tt * 0.5f, cz, lenX, tt, lenZ, _matCorr, 2.0f, UVMode.WorldXZ);
            // 两侧墙（沿 x 的两面）+ 两端墙
            WallSlab(root.transform, "SideA", cx, h * 0.5f, z1 + tt * 0.5f, lenX, h, tt, UVMode.WorldXY);
            // 靠房间一端（SideB）不封死：那是走廊的入口，封了就把门洞挡成墙。
            // 只保留靠外侧的端墙 SideA + 两侧 EndX。
            WallSlab(root.transform, "EndX0", x0 - tt * 0.5f, h * 0.5f, cz, tt, h, lenZ, UVMode.WorldZY);
            WallSlab(root.transform, "EndX1", x1 + tt * 0.5f, h * 0.5f, cz, tt, h, lenZ, UVMode.WorldZY);
        }

        private static void WallSlab(Transform parent, string name, float cx, float cy, float cz, float sx, float sy, float sz, UVMode mode)
        {
            PbBox(parent, name, cx, cy, cz, sx, sy, sz, _matCorr, 2.0f, mode);
        }

        // ============================================================ 门

        private static void BuildDoors(Transform parent)
        {
            // 门板：ProBuilder Box，正好填进侧门洞（厚 0.06，放在门洞平面中央）
            foreach (var side in new[] { ("Left", RX0 - T * 0.5f), ("Right", RX1 + T * 0.5f) })
            {
                PbBox(parent, "Door_" + side.Item1, side.Item2, DoorH * 0.5f, (DoorZ0 + DoorZ1) * 0.5f,
                    T * 0.6f, DoorH, DoorZ1 - DoorZ0, _matFrame, 0.55f, UVMode.WorldZY);
                // 门框（上框 + 两侧竖框 + 正门三框）统一由 BuildDoorFrames 建（内沿比墙切口多探出 FrameRecess）。
                // 门框下沿贴地（门洞 v0=0）
                PbBox(parent, "DoorThreshold_" + side.Item1, side.Item2, 0.01f, (DoorZ0 + DoorZ1) * 0.5f,
                    T + 0.04f, 0.02f, DoorZ1 - DoorZ0, _matFrame, 0.55f, UVMode.WorldZY);
            }
            // 正门（前门洞 x∈[-0.88, 0.88]，高 2.10）：**没有门板** —— 跟原版一致，
            // 这里就是一个敞开的门洞，正前方的走廊在洞外，由玩家用手电筒照。
            // 门框见 BuildDoorFrames。
        }

        // ============================================================ 办公桌

        private static void BuildDesk(Transform parent)
        {
            // 桌面 + 桌体（同一块，用不同材质面太复杂：桌面单独一块薄板放上面）
            // 桌体：concrete 侧面
            PbBox(parent, "DeskBody", (DokX0 + DokX1) * 0.5f, (DokY1 - 0.04f) * 0.5f, (DokZ0 + DokZ1) * 0.5f,
                DokX1 - DokX0, DokY1 - 0.04f, DokZ1 - DokZ0, _matDeskSide, 1.4f, UVMode.WorldXY);
            // 桌面：顶上一层薄板（浅色麻点台面）
            PbBox(parent, "DeskTop", (DokX0 + DokX1) * 0.5f, DokY1 - 0.02f, (DokZ0 + DokZ1) * 0.5f,
                DokX1 - DokX0, 0.04f, DokZ1 - DokZ0, _matDeskTop, 1.1f, UVMode.WorldXZ);

            // 两格抽屉：正面板 + 切出来的细缝 + 拉手（见 BuildDeskDrawers）
            BuildDeskDrawers(parent);
        }

        /// <summary>
        /// 两格抽屉（照旧全景里那两格：面板比桌面略暗、四周留一圈亮边缝，中间一根金属拉手）。
        /// 原来只放了两块 3cm 厚的素盒子，看不出是抽屉。
        /// </summary>
        private static void BuildDeskDrawers(Transform parent)
        {
            // 旧全景里的两格抽屉：左右并排、几乎占满桌子正面的左半边。
            // 每格 = 深色内腔（凹进去的暗面）+ 浅色面板（比桌体凸出 2.4cm，四周留出 1cm 的缝露出内腔）
            // + 中间一根金属拉杆。
            foreach (float dx in new[] { -1.25f, -0.55f })
            {
                // 内腔：深色凹槽，比面板大一圈，露出来的边就是抽屉缝（旧全景里缝很细）
                PbBox(parent, "DeskDrawerCavity", dx, 0.42f, DokZ0 - 0.004f, 0.585f, 0.32f, 0.012f, _matCabinet, 1.1f, UVMode.WorldXY);
                // 面板：比内腔略小，正面凸出桌体 2.4cm（外表面 z = DokZ0 - 0.034）
                PbBox(parent, "DeskDrawer", dx, 0.42f, DokZ0 - 0.020f, 0.565f, 0.30f, 0.026f, _matDeskTop, 1.1f, UVMode.WorldXY);
                // 面板四周的浅色细边框：让抽屉边缘读得清楚
                PbBox(parent, "DeskDrawerBevel", dx, 0.42f + 0.15f - 0.008f, DokZ0 - 0.034f, 0.565f, 0.016f, 0.004f, _matDeskSide, 1.1f, UVMode.WorldXY);
            }
        }

        // ============================================================ 桌面道具（盒子，与原来 6 个盒子一一对应）

        private static void BuildProps(Transform parent)
        {
            // 两台 CRT 显示器（原盒子：1.10×0.50×0.45 和 0.42×0.42×0.36）
            PbBox(parent, "CRT_Left", -0.825f, 1.05f, 2.175f, 0.55f, 0.50f, 0.45f, _matMonitor, 0.8f, UVMode.WorldXY);
            PbBox(parent, "CRT_Right", -0.27f, 1.01f, 2.18f, 0.42f, 0.42f, 0.36f, _matMonitor, 0.8f, UVMode.WorldXY);
            // 风扇机身（网罩 / 扇叶以后有机会再加）
            PbBox(parent, "FanBody", 0.46f, 0.93f, 2.125f, 0.32f, 0.26f, 0.35f, _matMonitor, 0.8f, UVMode.WorldXY);
            // 右侧音箱
            PbBox(parent, "Speaker", 1.45f, 1.14f, 2.185f, 0.54f, 0.68f, 0.47f, _matCabinet, 0.9f, UVMode.WorldXY);

            // 吊灯：红色搪瓷灯罩（扁椭球）+ 发亮的灯泡 + 吊杆
            var shade = PbShape(parent, "LampShade", typeof(UnityEngine.ProBuilder.Shapes.Sphere),
                new Vector3(0.60f, 0.30f, 0.60f), _matLampRed);
            shade.transform.position = new Vector3(0f, 2.46f, 1.80f);
            var bulb = PbShape(parent, "LampBulb", typeof(UnityEngine.ProBuilder.Shapes.Sphere),
                new Vector3(0.20f, 0.20f, 0.20f), _matLampBulb);
            bulb.transform.position = new Vector3(0f, 2.335f, 1.80f);
            // ⚠️ 灯泡不能投影：点光源 LampLight 在 (0,2.26,1.80) 正好落在灯泡内部，
            // 会让灯泡自己把全部光线遮死（整屋立刻全黑）。
            bulb.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            PbBox(parent, "LampRod", 0f, 2.54f, 1.80f, 0.04f, 0.12f, 0.04f, _matCabinet, 1.0f, UVMode.WorldXY);
        }

        // ============================================================ 小部件：风扇 / 纸杯 / 纸团 / 抽屉把手 / CRT 屏 / 壁挂按钮

        /// <summary>风扇：三片扇叶（扁椭球）+ 轴心。位置同原渲染器 (0.46,1.00,2.12) 半径 0.28。</summary>
        private static void BuildFanDetails(Transform parent)
        {
            var fan = Child(parent, "Fan");
            float cx = 0.46f, cy = 1.03f, cz = 1.95f;   // 机身前面板 z≈1.95；扇叶面向 -z（朝玩家）

            // 扇叶：3 片扁椭球，绕 z 轴每 120° 一片；椭球中心距扇面轴心 0.11m
            // （用父节点做“绕轴旋转”，每片本体只负责平移 + 压扁）
            var bladesRoot = Child(fan.transform, "FanBlades");
            bladesRoot.transform.position = new Vector3(cx, cy, cz - 0.015f);
            for (int k = 0; k < 3; k++)
            {
                var pivot = Child(bladesRoot.transform, "BladePivot" + k);
                pivot.transform.localPosition = Vector3.zero;
                pivot.transform.localRotation = Quaternion.Euler(0f, 0f, k * 120f);
                var blade = PbShape(pivot.transform, "FanBlade" + k, typeof(UnityEngine.ProBuilder.Shapes.Sphere),
                    new Vector3(0.20f, 0.075f, 0.014f), _matBladeMetal);
                blade.transform.localPosition = new Vector3(0.105f, 0f, 0f);
                blade.transform.localRotation = Quaternion.identity;
            }

            // 轴心帽（朝玩家的圆钮）
            var hub = PbShape(parent, "FanHub", typeof(UnityEngine.ProBuilder.Shapes.Cylinder),
                new Vector3(0.075f, 0.04f, 0.075f), _matFrame);
            hub.transform.position = new Vector3(cx, cy, cz - 0.043f);
            hub.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            hub.transform.SetParent(fan.transform, true);

            // 不再建 FanGuard：原来的网罩是一张不透明的整圆 Disc（fan_guard.png 是 256×256 RGB、
            // 没有 alpha 通道，四周是一块暗色方板），整块盖在扇叶前面把三片扇叶全挡住了。
            // 去掉后只留扇叶 + 轴心帽，由 FanSpinner 驱动 FanBlades 旋转。
        }

        /// <summary>纸杯、两团纸、抽屉把手（水平金属条）、两台 CRT 的屏幕贴片。</summary>
        private static void BuildDeskClutter(Transform parent)
        {
            // 纸杯：ProBuilder 圆柱（红白条纹贴图包一圈）
            var cup = PbShape(parent, "PaperCup", typeof(UnityEngine.ProBuilder.Shapes.Cylinder),
                new Vector3(0.085f, 0.115f, 0.085f), _matCup);
            cup.transform.position = new Vector3(-0.45f, 0.80f + 0.0575f, 1.78f);

            // 两团揉皱的纸：不规则折面 + 褶皱纸贴图（不能是光滑的 ProBuilder 球）
            foreach (var (x, z, r, seed) in new[]
                     {
                         (-0.72f, 1.76f, 0.035f, 101),
                         (0.86f, 1.84f, 0.031f, 202)
                     })
            {
                MakePaperBall(parent, "PaperBall_" + x.ToString("F2"), x, z, r, seed);
            }

            // 抽屉把手：每个抽屉两根小安装柱 + 一根 D 形横拉杆（真实一点，不是一条平贴的亮色块）
            BuildDrawerHandles(parent);

            // CRT 屏幕：两块深色发光贴片（放在显示器正面）
            MakeDecalQuad(parent, "CRT_Screen_Left", new Vector2(-0.825f, 1.06f), 2.175f - 0.45f * 0.5f - 0.004f,
                0.44f, 0.34f, TexDir + "/crt_screen.png", faceNegZ: true, cutout: false);
            MakeDecalQuad(parent, "CRT_Screen_Right", new Vector2(-0.27f, 1.02f), 2.18f - 0.36f * 0.5f - 0.004f,
                0.34f, 0.28f, TexDir + "/crt_screen.png", faceNegZ: true, cutout: false);

        }

        /// <summary>抽屉拉手：两根短安装柱 + 一根 D 形横拉杆。</summary>
        private static void BuildDrawerHandles(Transform parent)
        {
            // 拉杆与安装柱合成一个整体序列号：每次重建前由调用方先按前缀删旧的。
            foreach (float dx in new[] { -1.25f, -0.55f })
            {
                float faceZ = DokZ0 - 0.033f;      // 抽屉面板外表面（z = DokZ0 - 0.020 - 0.013）
                float y = 0.42f;
                // 两根安装柱（从面板正面垂直伸出来）
                foreach (float ox in new[] { -0.15f, 0.15f })
                {
                    PbBox(parent, "DrawerHandle_Post", dx + ox, y, faceZ - 0.014f, 0.022f, 0.022f, 0.028f, _matHandle, 0.4f, UVMode.WorldZY);
                }
                // 横拉杆：离面板 2.8cm 悬空，像真的 D 形拉手
                PbBox(parent, "DrawerHandle", dx, y, faceZ - 0.030f, 0.40f, 0.018f, 0.018f, _matHandle, 0.4f, UVMode.WorldXY);
            }
        }

        /// <summary>桌上的一团纸：程序生成的硬折面网格（见 PaperBallMeshBuilder），网格存成资产复用。</summary>
        private static void MakePaperBall(Transform parent, string name, float x, float z, float r, int seed)
        {
            Directory.CreateDirectory(MeshDir);
            string path = MeshDir + "/" + name + ".asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh == null)
            {
                mesh = PaperBallMeshBuilder.Build(r, seed, new Vector3(1f, 0.875f, 0.95f));
                mesh.name = name;
                AssetDatabase.CreateAsset(mesh, path);
            }

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            // 单独调 RebuildPaperBallsInScene 时 EnsureMaterials 没跑过，_matBall 还是 null，从资产里补上
            mr.sharedMaterial = _matBall != null
                ? _matBall
                : AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/Mat_paper_ball.mat");
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;

            go.transform.rotation = Quaternion.Euler(18f, x * 90f, 12f);
            go.transform.position = new Vector3(x, 0.80f, z);
            // 按转好角度后的真实包围盒落桌（折面纸团不规则，不能按半径拍脑袋）
            go.transform.position += Vector3.up * (0.80f - mr.bounds.min.y);
        }

        /// <summary>只替换场景里桌上的两团纸，不重建整个 Office3D（不动手动调过的其它物体）。</summary>
        public static void RebuildPaperBallsInScene()
        {
            var root = GameObject.Find("Office3D");
            var detail = root != null ? root.transform.Find("SmallParts") : null;
            if (detail == null)
            {
                Debug.LogError("[Office3DSetup] 找不到 Office3D/SmallParts");
                return;
            }

            var old = new List<GameObject>();
            foreach (Transform t in detail)
                if (t.name.StartsWith("PaperBall_")) old.Add(t.gameObject);
            foreach (var go in old) UnityEngine.Object.DestroyImmediate(go);

            MakePaperBall(detail, "PaperBall_-0.72", -0.72f, 1.76f, 0.035f, 101);
            MakePaperBall(detail, "PaperBall_0.86", 0.86f, 1.84f, 0.031f, 202);

            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[Office3DSetup] 已重建两团揉皱的纸");
        }

        // ============================================================ 细节补完：CRT 边框/底座、音箱喇叭、蛛网、门把手

        /// <summary>给现有办公室加细节（不重建整个场景；重复调用只会替换这些细节物体）。</summary>
        public static void RebuildDetailsInScene()
        {
            EnsureMaterials();
            var root = GameObject.Find("Office3D");
            if (root == null)
            {
                Debug.LogError("[Office3DSetup] 找不到 Office3D");
                return;
            }
            var detail = root.transform.Find("SmallParts");
            var decor = root.transform.Find("WallDecor");
            var doors = root.transform.Find("Doors");
            if (detail == null || decor == null || doors == null)
            {
                Debug.LogError("[Office3DSetup] 缺 SmallParts / WallDecor / Doors");
                return;
            }
            string[] prefixes =
            {
                "CRT_Bezel_", "CRT_Base_", "CRT_PowerLed_", "Speaker_Woofer", "Speaker_Tweeter",
                "Cobweb_", "DoorHandle_", "DoorHinge_"
            };
            var old = new List<GameObject>();
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                foreach (string prefix in prefixes)
                {
                    if (t.name.StartsWith(prefix)) { old.Add(t.gameObject); break; }
                }
            }
            // 旧版桌上的手电道具已废弃（手电筒改回 UI 图标），重建时顺手清掉
            var staleFlashlight = root.transform.Find("SmallParts/FlashlightProp");
            if (staleFlashlight != null) old.Add(staleFlashlight.gameObject);

            foreach (var go in old)
            {
                // 只销毁最上层那个根（子孙不重复销毁）
                if (go == null) continue;
                if (old.Contains(go.transform.parent != null ? go.transform.parent.gameObject : null)) continue;
                UnityEngine.Object.DestroyImmediate(go);
            }

            // 两台抽屉的旧结构（DeskDrawer / DeskDrawerGap）与拉手部件：按前缀清掉重建（注意只清子物体，别把 Furniture/SmallParts 本身删了）
            var furniture = root.transform.Find("Furniture");
            if (furniture != null)
            {
                var oldDrawers = new List<GameObject>();
                foreach (Transform t in furniture)
                {
                    if (t.name.StartsWith("DeskDrawer"))
                        oldDrawers.Add(t.gameObject);
                }
                foreach (var g in oldDrawers) UnityEngine.Object.DestroyImmediate(g);
                BuildDeskDrawers(furniture);
            }
            var oldHandles = new List<GameObject>();
            foreach (Transform t in detail)
            {
                if (t.name.StartsWith("DrawerHandle")) oldHandles.Add(t.gameObject);
            }
            foreach (var g in oldHandles) UnityEngine.Object.DestroyImmediate(g);
            BuildDrawerHandles(detail);

            BuildDetailPass(detail, decor, doors);

            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[Office3DSetup] 已补完办公室细节");
        }

        private static void BuildDetailPass(Transform smallParts, Transform wallDecor, Transform doors)
        {
            BuildCrtDetails(smallParts);
            BuildSpeakerDetails(smallParts);
            BuildCobwebs(wallDecor);
            BuildDoorHardware(doors);
        }

        /// <summary>两台 CRT：屏幕四周的凸起边框 + 底座 + 电源指示灯。</summary>
        private static void BuildCrtDetails(Transform parent)
        {
            BuildCrtBezel(parent, "Left", -0.825f, 1.06f, 0.44f, 0.34f, 1.946f);
            BuildCrtBezel(parent, "Right", -0.27f, 1.02f, 0.34f, 0.28f, 1.996f);

            // 底座：比机身略宽、前面探出一点的深色底板（原模型只有光秃秃的方盒）
            PbBox(parent, "CRT_Base_Left", -0.825f, 0.815f, 2.175f, 0.46f, 0.03f, 0.48f, _matCabinet, 0.8f, UVMode.WorldXY);
            PbBox(parent, "CRT_Base_Right", -0.27f, 0.815f, 2.18f, 0.34f, 0.03f, 0.39f, _matCabinet, 0.8f, UVMode.WorldXY);

            // 电源灯：边框下沿上的小绿灯（朝玩家）
            PbBox(parent, "CRT_PowerLed_Left", -0.612f, 0.877f, 1.907f, 0.012f, 0.008f, 0.006f, _matLedGreen, 1f, UVMode.WorldXY);
            PbBox(parent, "CRT_PowerLed_Right", -0.115f, 0.867f, 1.957f, 0.010f, 0.007f, 0.006f, _matLedGreen, 1f, UVMode.WorldXY);
        }

        private static void BuildCrtBezel(Transform parent, string tag, float cx, float cy, float sw, float sh, float screenZ)
        {
            const float border = 0.026f;
            const float depth = 0.030f;
            float z = screenZ - 0.006f - depth * 0.5f;
            float outerW = sw + border * 2f;

            // 上下横框占满外宽，左右竖框夹在它们之间（不重叠、不共面）
            PbBox(parent, "CRT_Bezel_" + tag + "_Top", cx, cy + sh * 0.5f + border * 0.5f, z,
                outerW, border, depth, _matMonitor, 0.8f, UVMode.WorldXY);
            PbBox(parent, "CRT_Bezel_" + tag + "_Bottom", cx, cy - sh * 0.5f - border * 0.5f, z,
                outerW, border, depth, _matMonitor, 0.8f, UVMode.WorldXY);
            PbBox(parent, "CRT_Bezel_" + tag + "_Left", cx - sw * 0.5f - border * 0.5f, cy, z,
                border, sh, depth, _matMonitor, 0.8f, UVMode.WorldXY);
            PbBox(parent, "CRT_Bezel_" + tag + "_Right", cx + sw * 0.5f + border * 0.5f, cy, z,
                border, sh, depth, _matMonitor, 0.8f, UVMode.WorldXY);
        }

        /// <summary>音箱正面的低音 / 高音喇叭单元（圆形贴片，贴图是同心纸盆+折环）。</summary>
        private static void BuildSpeakerDetails(Transform parent)
        {
            MakeDiscQuad(parent, "Speaker_Woofer", new Vector3(1.45f, 1.02f, 1.945f), 0.27f, 0.27f,
                TexDir + "/speaker_driver.png");
            MakeDiscQuad(parent, "Speaker_Tweeter", new Vector3(1.45f, 1.31f, 1.945f), 0.13f, 0.13f,
                TexDir + "/speaker_driver.png");
        }

        /// <summary>天花板两个前角的蛛网（原版办公室就有；贴在天花板下方，锚点在墙角）。</summary>
        private static void BuildCobwebs(Transform parent)
        {
            const float s = 0.72f;
            const float y = RY1 - 0.006f;
            MakeCeilingQuad(parent, "Cobweb_FrontLeft",
                new Vector3(RX0, y, RZ1), new Vector3(RX0 + s, y, RZ1),
                new Vector3(RX0 + s, y, RZ1 - s), new Vector3(RX0, y, RZ1 - s),
                new[] { new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f), new Vector2(0f, 0f) },
                _matCobwebLeft);
            MakeCeilingQuad(parent, "Cobweb_FrontRight",
                new Vector3(RX1, y, RZ1), new Vector3(RX1 - s, y, RZ1),
                new Vector3(RX1 - s, y, RZ1 - s), new Vector3(RX1, y, RZ1 - s),
                new[] { new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(1f, 0f) },
                _matCobwebRight);
        }

        /// <summary>水平 Quad（朝下的天花板贴片）。uv 给 4 个角；绕序自动翻到法线朝下。</summary>
        private static void MakeCeilingQuad(Transform parent, string name, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
            Vector2[] uv, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Vector3 center = (p0 + p1 + p2 + p3) * 0.25f;
            go.transform.position = center;

            var mesh = new Mesh();
            mesh.name = name;
            mesh.vertices = new[] { p0 - center, p1 - center, p2 - center, p3 - center };
            mesh.uv = uv;
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateNormals();
            if (mesh.normals[0].y > 0f)
            {
                mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
                mesh.RecalculateNormals();
            }
            mesh.RecalculateBounds();

            go.AddComponent<MeshFilter>().sharedMesh = PersistQuadMesh(mesh, name);
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        /// <summary>门内侧的金属拉手（背板 + 柄根 + 横柄）和两个合页。</summary>
        private static void BuildDoorHardware(Transform parent)
        {
            foreach (var side in new[] { ("Left", RX0 - T * 0.5f, 1f), ("Right", RX1 + T * 0.5f, -1f) })
            {
                string tag = side.Item1;
                float inward = side.Item3;
                float face = side.Item2 + inward * 0.03f;   // 门板朝室内那面（门板厚 0.06）

                // 原版办公室的门是光滑的金属面板，没有拉手 —— 之前加的把手/横条在门板上很突兀，去掉。
                // 只保留门轴侧贴着门框的合页（细窄一条，贴着门框走，不横在门中间）。
                foreach (float hy in new[] { 0.35f, 1.70f })
                {
                    PbBox(parent, "DoorHinge_" + tag + "_" + hy.ToString("F2"), face + inward * 0.008f, hy, -1.79f,
                        0.016f, 0.11f, 0.024f, _matFrame, 0.55f, UVMode.WorldZY);
                }
            }
        }

        /// <summary>左右墙上的门/灯按钮：底面板 + 红/绿两个方形按钮（原素材贴图，嵌在小凸块上）。</summary>
        private static void BuildWallButtons(Transform parent)
        {
            foreach (var side in new[] { ("Left", RX0, 1f), ("Right", RX1, -1f) })
            {
                string tag = side.Item1;
                float wallX = side.Item2;      // 侧墙内表面（RX0 / RX1）；按钮朝房间内侧凸出
                float inward = side.Item3;     // 向室内的方向
                float panelZ = -2.10f, panelCy = 1.30f;
                // 面板：0.34m 宽 × 0.50m 高的薄板（ProBuilder Box）
                var panel = PbShape(parent, "WallPanel_" + tag, typeof(UnityEngine.ProBuilder.Shapes.Cube),
                    new Vector3(0.018f, 0.50f, 0.34f), _matCabinet);
                panel.transform.position = new Vector3(wallX + inward * 0.010f, panelCy, panelZ);
                // 贴图面板：直接盖在薄板表面，用原 ui_wall_panel 贴图
                MakeWallQuad(parent, "WallPanelFace_" + tag, wallX + inward * 0.021f, panelCy, panelZ,
                    0.34f, 0.50f, TexDir + "/panel_dark.png", inward);

                // 门按钮（红，上方）与灯按钮（绿，下方）
                float doorY = panelCy + 0.13f;
                float lightY = panelCy - 0.13f;
                foreach (var btn in new[] { ("Door", doorY, _matBtnRed, "btn_red.png", 0.16f, 0.10f, 0.026f),
                                            ("Light", lightY, _matBtnGreen, "btn_green.png", 0.16f, 0.10f, 0.026f) })
                {
                    // 按钮本体是略微凸出的薄方块（有厚度）
                    var b = PbShape(parent, tag + "_" + btn.Item1 + "Button", typeof(UnityEngine.ProBuilder.Shapes.Cube),
                        new Vector3(btn.Item7, btn.Item6, btn.Item5), _matCabinet);
                    b.transform.position = new Vector3(wallX + inward * 0.024f, btn.Item2, panelZ);
                    MakeWallQuad(parent, tag + "_" + btn.Item1 + "ButtonFace", wallX + inward * (0.024f + btn.Item7 * 0.5f + 0.0008f), btn.Item2, panelZ,
                        btn.Item5, btn.Item6, TexDir + "/" + btn.Item4, inward, unlit: true);
                }
            }
        }

        /// <summary>
        /// 墙上的画：后墙海报 + 8 张儿童画，外加左右侧墙各 2 张儿童画（共 15 片，只做装饰）。
        ///
        /// 2026-12-29 用户「按照办公室的样子对现在的办公室装修，即改造铁皮一样的墙壁」：
        /// 照旧全景 `gen_placeholder_art.build_decals()` 的排法把整面「画墙」挂回来——
        /// 之前只留了 4 张（0..3），门右侧那一簇和左右侧墙上的 4 张都空了，墙显得像铁皮。
        /// 现在后墙 8 张、两侧墙各 2 张（侧墙贴图复用 4 张不同的儿童画，旧全景也这么复用）。
        /// 坐标取自旧全景 DECALS 的世界坐标（u=x/v=y 或 u=z/v=y，单位米）。
        /// </summary>
        private static void BuildWallDecor(Transform parent)
        {
            // 正门墙（z=RZ1 平面，朝玩家）。原 DECALS 坐标：u=x,v=y；避开正门洞 x∈[-0.99,0.99]、y<2.21
            //
            // ⚠️ 海报下沿（y 1.02..1.12）和下面两张儿童画 Front_0 / Front_1 的上沿是**重叠**的
            // （旧全景里就是海报压在画上面）。以前两者贴片都在 z=2.994 同一个平面上 →
            // 重叠那一条来回闪（z-fighting，转头时深度精度一变就跳）。海报必须比儿童画
            // 更靠近镜头 6mm（lift），保持「海报在前、小画在后」的遮挡关系。2026-12-29 用户报「转头时闪烁」。
            AddWallArtXY(parent, "Poster_Celebrate", -1.955f, 1.75f, 1.17f, 1.46f, "decal_celebrate.png", lift: 0.006f);
            AddWallArtXY(parent, "Drawing_Front_0", -2.31f, 0.85f, 0.46f, 0.46f, "decal_draw_0.png");
            AddWallArtXY(parent, "Drawing_Front_1", -1.77f, 0.89f, 0.46f, 0.46f, "decal_draw_1.png");
            AddWallArtXY(parent, "Drawing_Front_2", -0.14f, 2.42f, 0.36f, 0.36f, "decal_draw_2.png");
            AddWallArtXY(parent, "Drawing_Front_3", 1.37f, 1.95f, 0.50f, 0.50f, "decal_draw_3.png");

            // 门右侧那一簇（旧全景 DECALS 里 x 1.12..2.58 的四张），照旧位置摆
            AddWallArtXY(parent, "Drawing_Front_4", 1.93f, 1.83f, 0.50f, 0.50f, "decal_draw_4.png");
            AddWallArtXY(parent, "Drawing_Front_5", 1.39f, 1.39f, 0.50f, 0.50f, "decal_draw_5.png");
            AddWallArtXY(parent, "Drawing_Front_6", 1.95f, 1.31f, 0.50f, 0.50f, "decal_draw_6.png");
            AddWallArtXY(parent, "Drawing_Front_7", 2.41f, 1.63f, 0.34f, 0.34f, "decal_draw_7.png");

            // 左右侧墙（门洞前面那截，z -0.40..0.76）：各两张，和旧全景一样
            AddWallArtZY(parent, "Drawing_Left_0", -1f, -0.12f, 1.58f, 0.56f, 0.56f, "decal_draw_0.png");
            AddWallArtZY(parent, "Drawing_Left_1", -1f, 0.53f, 1.69f, 0.46f, 0.46f, "decal_draw_2.png");
            AddWallArtZY(parent, "Drawing_Right_0", 1f, -0.12f, 1.58f, 0.56f, 0.56f, "decal_draw_1.png");
            AddWallArtZY(parent, "Drawing_Right_1", 1f, 0.53f, 1.69f, 0.46f, 0.46f, "decal_draw_3.png");
        }

        /// <summary>只重建墙上的画（WallDecor 下所有子物体 + 蛛网），写回场景并重生成运行用预制体。</summary>
        public static void RebuildWallDecorInScene()
        {
            EnsureMaterials();
            var root = GameObject.Find("Office3D");
            if (root == null)
            {
                Debug.LogError("[Office3DSetup] 找不到 Office3D（先打开 Office3D.unity）");
                return;
            }

            var decor = root.transform.Find("WallDecor");
            if (decor == null) { Debug.LogError("[Office3DSetup] 缺 WallDecor"); return; }

            for (int i = decor.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.DestroyImmediate(decor.GetChild(i).gameObject);
            }

            BuildWallDecor(decor);
            BuildCobwebs(decor);

            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            BuildRuntimePrefab();
            Debug.Log("[Office3DSetup] WallDecor 已重建");
        }

        /// <summary>
        /// 只重建门框（正门左右竖框 + 上框、左右侧门的门楣上框 + 门洞两侧竖框），
        /// 写回场景并重生成运行用预制体。
        ///
        /// 2026-12-30 用户「还有门框也抖」：这些门框内侧面原本和墙的门洞切口共面 → z-fighting。
        /// 现在门框内沿比切口多探出 <see cref="FrameRecess"/>（3mm）。侧门的门板 / 门框上框 /
        /// 门槛 / 合页不动 —— 门板是运行时 SpriteRenderer 接管的东西，位置必须留在 ±2.6。
        /// </summary>
        public static void RebuildDoorFramesInScene()
        {
            // ⚠️ 必须先 EnsureMaterials()：_matFrame 等静态材质引用是 EnsureMaterials 填的，
            // 脚本重编译（domain reload）后是 null —— 漏了这句新门框会建成没有材质的空壳（mat=null）。
            EnsureMaterials();
            var root = GameObject.Find("Office3D");
            if (root == null)
            {
                Debug.LogError("[Office3DSetup] 找不到 Office3D（先打开 Office3D.unity）");
                return;
            }
            var room = root.transform.Find("Room");
            var doors = root.transform.Find("Doors");
            if (room == null || doors == null) { Debug.LogError("[Office3DSetup] 缺 Room / Doors"); return; }

            // 收集要删的旧门框（Room 里的侧门竖框、Doors 里的正门框和侧门上框）
            var old = new List<GameObject>();
            foreach (Transform t in room)
            {
                if (t.name.StartsWith("DoorJamb")) old.Add(t.gameObject);
            }
            foreach (Transform t in doors)
            {
                if (t.name.StartsWith("DoorJambFront") || t.name.StartsWith("DoorFrameFrontTop") ||
                    t.name.StartsWith("DoorFrame_Top_"))
                {
                    old.Add(t.gameObject);
                }
            }
            foreach (var go in old) UnityEngine.Object.DestroyImmediate(go);

            BuildDoorFrames(room, doors);

            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            BuildRuntimePrefab();
            Debug.Log("[Office3DSetup] 门框已重建（内沿比墙切口多探出 " + (FrameRecess * 1000f).ToString("F0") + "mm）");
        }

        /// <summary>建门框：Room 里放侧门洞两侧竖框，Doors 里放侧门上框 + 正门三框。内沿一律比墙切口多探出 FrameRecess。</summary>
        private static void BuildDoorFrames(Transform room, Transform doors)
        {
            // 侧门竖框（Room）
            foreach (float sx in new[] { RX0 - T * 0.5f, RX1 + T * 0.5f })
            {
                float jambH = DoorH - FrameRecess;
                foreach (float fz2 in new[] { DoorZ0 - 0.055f, DoorZ1 + 0.055f })
                {
                    float jz = fz2 + (fz2 < (DoorZ0 + DoorZ1) * 0.5f ? FrameRecess : -FrameRecess);
                    PbBox(room, "DoorJamb" + fz2.ToString("F1"), sx, jambH * 0.5f, jz,
                        T + 0.04f, jambH, 0.11f, _matFrame, 0.55f, UVMode.WorldZY);
                }
            }

            // 侧门上框（Doors）
            foreach (var side in new[] { ("Left", RX0 - T * 0.5f), ("Right", RX1 + T * 0.5f) })
            {
                PbBox(doors, "DoorFrame_Top_" + side.Item1, side.Item2, DoorH + 0.055f - FrameRecess, (DoorZ0 + DoorZ1) * 0.5f,
                    T + 0.04f, 0.11f, DoorZ1 - DoorZ0 + 0.22f, _matFrame, 0.55f, UVMode.WorldZY);
            }

            // 正门三框（Doors）
            float frontJambH = FrontH - FrameRecess;
            foreach (float fxj in new[] { FrontX0 - 0.055f, FrontX1 + 0.055f })
            {
                float jx = fxj + (fxj < 0f ? FrameRecess : -FrameRecess);
                PbBox(doors, "DoorJambFront" + fxj.ToString("F1"), jx, frontJambH * 0.5f, RZ1 + T * 0.5f,
                    0.11f, frontJambH, T + 0.04f, _matFrame, 0.55f, UVMode.WorldXY);
            }
            PbBox(doors, "DoorFrameFrontTop", 0f, FrontH + 0.055f - FrameRecess, RZ1 + T * 0.5f,
                FrontX1 - FrontX0 + 0.22f, 0.11f, T + 0.04f, _matFrame, 0.55f, UVMode.WorldXY);
        }

        // ============================================================ 相机 + 灯光

        private static void BuildCameraAndLights(Transform parent)
        {
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 54.49f;   // 16:9 下 85° 水平视场的垂直角（同 OfficeRoom.BaseVFov）
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 60f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.allowHDR = false;
            cam.allowMSAA = true;
            camGo.AddComponent<AudioListener>();
            camGo.transform.position = new Vector3(0f, 1.30f, -1.20f);
            camGo.transform.rotation = Quaternion.Euler(0f, 0f, 0f);
            camGo.transform.SetParent(parent, false);

            // 主光源：暖色点光，位置同渲染器 LIGHT_POS (0,2.26,1.80)，颜色 (1,0.86,0.68)
            var lightGo = new GameObject("LampLight");
            lightGo.transform.SetParent(parent, false);
            lightGo.transform.position = new Vector3(0f, 2.26f, 1.80f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1.00f, 0.86f, 0.68f);
            // 点光的物理平方反比衰减很陡：1.1 的强度在 2 米外只剩几个百分点，整屋几乎全黑。
            // 实测 2.2 强度 + 9m 射程才有一盏吊灯照亮屋子的样子 —— 桌子近光亮、远端角落暗。
            light.intensity = 2.2f;
            light.range = 9f;
            light.shadows = LightShadows.Soft;

            // 环境：压暗的冷色补光（对应渲染器 AMBIENT=0.18），避免背光面死黑
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.16f, 0.17f, 0.22f);
            RenderSettings.fog = false;
            RenderSettings.skybox = null;
        }

        // ============================================================ 后处理资源

        private static void BuildPostFxAsset()
        {
            // 极简：直接复用主工程已有的 ArtPostFx 资源资产；场景里放一个启用中的 PostProcessVolume + Volume 组件。
            const string AssetPath = "Assets/Resources/ArtPostFx.asset";
            var profile = AssetDatabase.LoadAssetAtPath<PostProcessProfile>(AssetPath);
            if (profile == null)
            {
                Debug.LogWarning("[Office3DSetup] 找不到 " + AssetPath + "，场景不加后处理 Volume");
                return;
            }

            var ppGo = new GameObject("PostFx");
            var volume = ppGo.AddComponent<PostProcessVolume>();
            volume.isGlobal = true;
            volume.priority = 10f;
            volume.weight = 1f;
            volume.sharedProfile = profile;

            // 相机上的 PostProcessLayer：Init 需要 PostProcessResources。
            // 复用 ArtPostFxAssets 引用包（Resources/ArtPostFxAssets）。
            var cam = Object.FindObjectOfType<Camera>();
            if (cam == null) return;
            var layer = cam.gameObject.AddComponent<PostProcessLayer>();
            var wrapper = AssetDatabase.LoadAssetAtPath<ArtPostFxAssets>("Assets/Resources/ArtPostFxAssets.asset");
            if (wrapper != null)
            {
                layer.Init(wrapper.resources);
            }
            layer.volumeTrigger = cam.transform;
            layer.volumeLayer = ~0;
            layer.antialiasingMode = PostProcessLayer.Antialiasing.None;
            layer.stopNaNPropagation = false;
            layer.finalBlitToCameraTarget = true;
        }

        // ============================================================ 材质

        private static Material EnsureMat(string name, string texName, bool unlit = false)
        {
            Directory.CreateDirectory(MatDir);
            string path = MatDir + "/" + name + ".mat";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + texName + ".png");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find(unlit ? "Unlit/Texture" : "Standard");
            if (shader == null) shader = Shader.Find("Unlit/Texture");
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = shader;
            }
            mat.mainTexture = tex;
            mat.mainTextureScale = Vector2.one;
            mat.mainTextureOffset = Vector2.zero;
            if (!unlit)
            {
                // Standard：不用光照传递的亮度，靠 Light 打。贴图已带色调，光滑度调低。
                mat.SetFloat("_Metallic", 0f);
                mat.SetFloat("_Glossiness", 0.25f);
                mat.SetColor("_Color", Color.white);
            }

            // 墙：手绘灰泥，哑光。原来 0.25 的光滑度在吊灯下泛着金属高光（加上贴图被纵向拉长
            // 的竖条），整面墙像一块铁皮 —— 2026-12-29 用户「改造铁皮一样的墙壁」。
            // 光滑度压到 0.04（几乎全哑光）；再给一点很弱的自发光，把照不到灯的侧墙从死黑里
            // 托起来一点，但不许托回亮灰（用户要「恐怖游戏那种阴暗的装饰」，所以只有 0.30）。
            // 注意 Unity 的 _EmissionColor 是线性值：0.30 线性 ≈ sRGB 0.58，别调高。
            if (name == "Mat_Wall")
            {
                mat.SetFloat("_Glossiness", 0.04f);
                mat.EnableKeyword("_EMISSION");
                mat.SetTexture("_EmissionMap", tex);
                mat.SetColor("_EmissionColor", new Color(0.30f, 0.30f, 0.31f, 1f));
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }

            // 走廊：办公室的吊灯照不到门外，之前 Standard 材质只吃到环境光 → 门洞里是一片死黑，
            // 手电光晕打上去就成了一块带硬边的暗矩形。给走廊材质加一点自发光，让门洞里能看见
            // 走廊的墙和地面（像旧全景那样是暗蓝灰色的通道）。
            bool isCorridor = name == "Mat_Corridor" || name == "Mat_CorridorFloor";
            if (isCorridor)
            {
                // 只是把走廊从「纯黑」提到「暗蓝灰」：太亮会像一块蓝墙板，反而假。
                Color emit = name == "Mat_CorridorFloor"
                    ? new Color(0.45f, 0.48f, 0.58f, 1f)
                    : new Color(0.62f, 0.68f, 0.82f, 1f);
                mat.EnableKeyword("_EMISSION");
                mat.SetTexture("_EmissionMap", tex);
                mat.SetColor("_EmissionColor", emit);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>透明底贴图用的材质（Unlit/Transparent，蛛网用）。</summary>
        private static Material EnsureTransparentMat(string name, string texName)
        {
            Directory.CreateDirectory(MatDir);
            string path = MatDir + "/" + name + ".mat";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + texName + ".png");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find("Unlit/Transparent");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = shader;
            }
            mat.mainTexture = tex;
            mat.mainTextureScale = Vector2.one;
            mat.mainTextureOffset = Vector2.zero;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>墙上画纸的旧纸色调：偏暖、压暗，别在发霉的旧墙上白得发光。</summary>
        private static readonly Color AgedPaperTint = new Color(0.62f, 0.58f, 0.50f, 1f);

        /// <summary>从已有的贴图（可能是全路径或 TexDir 下的文件名）取材质；相同贴图复用同一个材质。</summary>
        private static Material MatFromTex(string texFile, bool unlit = false, float gloss = 0.2f)
        {
            string full = texFile.Contains("/") ? texFile : TexDir + "/" + texFile;
            string baseName = Path.GetFileNameWithoutExtension(full);
            string matName = "Mat_" + baseName + (unlit ? "_Unlit" : "");
            string path = MatDir + "/" + matName + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool isWallArt = matName.StartsWith("Mat_decal_");
            if (mat != null)
            {
                if (isWallArt)
                {
                    // 墙面压暗成发霉的旧墙后，纯白的画纸会像自己发光一样刺眼 ——
                    // 统一给墙上贴的画压一层「旧纸泛黄」的色调，融进阴暗的屋子（2026-12-29）。
                    mat.SetColor("_Color", AgedPaperTint);
                    EditorUtility.SetDirty(mat);
                }
                return mat;
            }
            Directory.CreateDirectory(MatDir);
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(full);
            if (tex == null)
            {
                Debug.LogWarning("[Office3DSetup] 缺贴图 " + full);
            }
            Shader shader = unlit ? Shader.Find("NailongFNAF/UnlitTexture") : Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Standard");
            mat = new Material(shader);
            mat.name = matName;
            mat.mainTexture = tex;
            mat.mainTextureScale = Vector2.one;
            mat.mainTextureOffset = Vector2.zero;
            if (unlit)
            {
                mat.SetColor("_Color", isWallArt ? AgedPaperTint : Color.white);
            }
            else
            {
                mat.SetFloat("_Metallic", 0f);
                mat.SetFloat("_Glossiness", gloss);
                mat.SetColor("_Color", Color.white);
            }
            AssetDatabase.CreateAsset(mat, path);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void EnsureMaterials()
        {
            // 统一使用 Standard 着色器：让场景里的点光/环境光真的在起作用，
            // 贴图是原 handpainted + 原 tint 烘焙的（见 bake_office3d_textures.py）。
            _matWall = EnsureMat("Mat_Wall", "wall");
            _matFloor = EnsureMat("Mat_Floor", "floor");
            _matCeil = EnsureMat("Mat_Ceiling", "ceiling");
            _matDeskSide = EnsureMat("Mat_DeskSide", "desk_side");
            _matDeskTop = EnsureMat("Mat_DeskTop", "desk_top");
            _matMonitor = EnsureMat("Mat_Monitor", "metal_monitor");
            _matCabinet = EnsureMat("Mat_Cabinet", "metal_cabinet");
            _matFrame = EnsureMat("Mat_Frame", "frame_metal");
            _matCorr = EnsureMat("Mat_Corridor", "corridor");
            _matCorrFloor = EnsureMat("Mat_CorridorFloor", "corridor_floor");
            _matPaper = EnsureMat("Mat_Paper", "paper_prop");
            _matBladeMetal = MatFromTex("blade_metal.png", unlit: false, gloss: 0.35f);
            _matCup = MatFromTex("paper_cup.png", unlit: true);
            _matBall = MatFromTex("paper_ball.png", unlit: false, gloss: 0.05f);
            _matLampRed = MatFromTex("lamp_red.png", unlit: false, gloss: 0.35f);
            _matLampBulb = MatFromTex("lamp_bulb.png", unlit: true);
            _matHandle = MatFromTex("drawer_handle.png", unlit: true);
            _matCrtScreen = MatFromTex("crt_screen.png", unlit: true);
            _matBtnRed = MatFromTex("btn_red.png", unlit: true);
            _matBtnGreen = MatFromTex("btn_green.png", unlit: true);
            _matPanel = MatFromTex("panel_dark.png", unlit: true);
            _matCobwebLeft = EnsureTransparentMat("Mat_cobweb_left", "cobweb_left");
            _matCobwebRight = EnsureTransparentMat("Mat_cobweb_right", "cobweb_right");
            _matLedGreen = MatFromTex("led_green.png", unlit: true);
            AssetDatabase.SaveAssets();
        }

        // ============================================================ ProBuilder 建盒子 + 世界空间 UV

        private enum UVMode
        {
            WorldXY, WorldZY, WorldXZ,
            // 墙面专用：u 按 2m 平铺、v 按整面墙高 2.6m 归一（不平铺）。
            // 否则 v=世界高度/2 会在墙的上半截再卷出一圈墙脚棋盘带（就是看起来像胶带/腰线的东西）。
            WallXY, WallZY
        }

        private static GameObject Child(GameObject parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            return go;
        }

        private static GameObject Child(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        private static void PbWall(Transform parent, string name, float cx, float cy, float cz, float sx, float sy, float sz, Material mat, float tile, UVMode mode)
        {
            PbBox(parent, name, cx, cy, cz, sx, sy, sz, mat, tile, mode);
        }

        /// <summary>
        /// 用 ProBuilder 的 ShapeFactory 造一个 Box，缩放到 (sx,sy,sz) 并摆到 (cx,cy,cz)，
        /// 然后按世界坐标重写 UV（每 tile 米重复一次贴图）。
        /// </summary>
        private static GameObject PbBox(Transform parent, string name, float cx, float cy, float cz,
            float sx, float sy, float sz, Material mat, float tile, UVMode mode, bool skipIfZero = false)
        {
            if (skipIfZero && (sx <= 0f || sy <= 0f || sz <= 0f)) return null;

            var pm = UnityEngine.ProBuilder.ShapeFactory.Instantiate(typeof(UnityEngine.ProBuilder.Shapes.Cube));
            var go = pm.gameObject;
            go.name = name;
            go.transform.SetParent(parent, false);

            // Cube 默认 1×1×1（中心原点）。缩放 + 位置即可得到想要的盒子。
            go.transform.localPosition = new Vector3(cx, cy, cz);
            go.transform.localScale = new Vector3(sx, sy, sz);
            go.transform.localRotation = Quaternion.identity;

            // 重写 UV 到世界平面（要把本地顶点乘上缩放再算，否则比例错）
            var positions = pm.positions;
            var uvs = new Vector2[positions.Count];
            float inv = 1f / Mathf.Max(0.0001f, tile);
            for (int i = 0; i < positions.Count; i++)
            {
                Vector3 w = new Vector3(positions[i].x * sx + cx, positions[i].y * sy + cy, positions[i].z * sz + cz);
                float u = 0f, v = 0f;
                switch (mode)
                {
                    case UVMode.WorldXY: u = w.x; v = w.y; break;
                    case UVMode.WorldZY: u = w.z; v = w.y; break;
                    case UVMode.WorldXZ: u = w.x; v = w.z; break;
                    case UVMode.WallXY: uvs[i] = new Vector2(w.x / 2.0f, w.y / 2.60f); continue;
                    case UVMode.WallZY: uvs[i] = new Vector2(w.z / 2.0f, w.y / 2.60f); continue;
                }
                uvs[i] = new Vector2(u * inv, v * inv);
            }
            // 我们的世界空间 UV 是手算的 —— 必须把每个面标成 manualUV，并把
            // textureGroup 置成无效。否则 Refresh(RefreshMask.UV) 会按自动展开把
            // m_Textures0 整张覆写回默认的 [-0.5,0.5]（实测每块 Box 的 24 个 UV 全是
            // ±0.500，README 里那套世界 UV 完全没生效）。
            pm.textures = uvs;
            var uvFaces = pm.faces;
            for (int fi = 0; fi < uvFaces.Count; fi++)
            {
                uvFaces[fi].manualUV = true;
                uvFaces[fi].textureGroup = -1;
            }

            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;

            // 让 ProBuilder 只重算法线/切线的同时保留手动 UV（RefreshMask 里不含 UV）
            pm.Refresh(UnityEngine.ProBuilder.RefreshMask.Colors
                       | UnityEngine.ProBuilder.RefreshMask.Normals
                       | UnityEngine.ProBuilder.RefreshMask.Tangents
                       | UnityEngine.ProBuilder.RefreshMask.Bounds);
            pm.ToMesh();
            // 保险：Refresh 不碰 m_Textures0 了，这里再显式写一次，确保 mesh.uv 是我们算的
            var mfOut = go.GetComponent<MeshFilter>();
            if (mfOut != null && mfOut.sharedMesh != null) mfOut.sharedMesh.uv = uvs;
            return go;
        }

        /// <summary>
        /// 用 ProBuilder 的 ShapeFactory 造任意形状（Cube / Cylinder / Sphere …），
        /// 再用 ProBuilderShape 的尺寸属性调成目标大小。返回的物体是普通 Transform（缩放为 1），
        /// 位置由调用方设置。
        /// </summary>
        private static GameObject PbShape(Transform parent, string name, System.Type shapeType,
            Vector3 size, Material mat)
        {
            var shape = (UnityEngine.ProBuilder.Shapes.Shape)System.Activator.CreateInstance(shapeType);
            // 低模化：球只当扇叶/纸团用，默认细分 3 级（3840 顶点）太密，降到 2 级；
            // 圆柱（纸杯 / 轴心）默认只有 6 边，加到 24 边才像圆的。
            if (shapeType == typeof(UnityEngine.ProBuilder.Shapes.Sphere))
            {
                var f = shapeType.GetField("m_Subdivisions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (f != null) f.SetValue(shape, 2);
            }
            else if (shapeType == typeof(UnityEngine.ProBuilder.Shapes.Cylinder))
            {
                var f = shapeType.GetField("m_AxisDivisions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (f != null) f.SetValue(shape, 24);
            }
            var pm = UnityEngine.ProBuilder.ShapeFactory.Instantiate(shape, UnityEngine.ProBuilder.PivotLocation.Center);
            var go = pm.gameObject;
            go.name = name;
            go.transform.SetParent(parent, false);

            // ProBuilderShape 是 internal 的类型，用反射设置 size 并调用 Rebuild
            var pbShape = go.GetComponent("ProBuilderShape") as UnityEngine.MonoBehaviour;
            if (pbShape != null)
            {
                var t = pbShape.GetType();
                t.GetProperty("size").SetValue(pbShape, size, null);
                var rebuild = t.GetMethod("UpdateComponent",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (rebuild != null) rebuild.Invoke(pbShape, null);
            }
            else
            {
                // 兜底：没有 ProBuilderShape 时直接改 Transform 缩放（只对 Cube 有效）
                go.transform.localScale = size;
            }

            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;
            return go;
        }

        /// <summary>
        /// 把程序生成的贴片网格（墙上的画 / 海报 / 蛛网 / 喇叭盘）存成 .asset 再挂上。
        ///
        /// ⚠️ 必须存：场景里内嵌的网格在 <see cref="BuildRuntimePrefab"/> 克隆成预制体时会变成
        /// `m_Mesh: {fileID: 0}`（Unity 不能把场景对象引用写进预制体）。主游戏加载的是预制体 →
        /// 一墙的画 / 蛛网 / 喇叭贴片全都不见了（2026-12-28 用户：「我墙上的画没了」）。
        /// ProBuilder 的网格不受影响（它自带 ProBuilderMesh 数据，运行时会重建网格）。
        /// </summary>
        private static Mesh PersistQuadMesh(Mesh mesh, string assetName)
        {
            Directory.CreateDirectory(MeshDir);
            string path = MeshDir + "/Quad_" + assetName + ".asset";

            // 同名旧资产先删掉：重建时尺寸可能变了（例如改过画的大小）
            if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null)
            {
                AssetDatabase.DeleteAsset(path);
            }

            mesh.name = "Quad_" + assetName;
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        /// <summary>
        /// 修复旧场景：把 Office3D 里「还嵌在场景里」的贴片网格逐个存成资产。
        /// 已经存好的（重建之后）自动跳过。跑完要保存场景 + 重新 BuildRuntimePrefab。
        /// </summary>
        public static void PersistGeneratedQuadMeshes()
        {
            var root = GameObject.Find("Office3D");
            if (root == null)
            {
                Debug.LogError("[Office3DSetup] 找不到 Office3D（先打开 Office3D.unity）");
                return;
            }

            int saved = 0;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || EditorUtility.IsPersistent(mf.sharedMesh))
                {
                    continue;
                }

                // ProBuilder 的网格由 ProBuilderMesh 自己管，不用存
                if (mf.GetComponent<UnityEngine.ProBuilder.ProBuilderMesh>() != null)
                {
                    continue;
                }

                mf.sharedMesh = PersistQuadMesh(mf.sharedMesh, mf.gameObject.name);
                saved++;
            }

            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[Office3DSetup] 贴片网格已存成资产：" + saved + " 个");
        }

        /// <summary>生成一张圆形贴图 Quad（法线朝 -z，面向玩家），用于风扇网罩。</summary>
        private static GameObject MakeDiscQuad(Transform parent, string name, Vector3 worldPos, float w, float h, string texFile)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = worldPos;
            go.transform.rotation = Quaternion.Euler(0f, 0f, 0f);

            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mf.sharedMesh = PersistQuadMesh(MakeDiscMesh(w, h, 32), name);
            mr.sharedMaterial = MatFromTex(texFile, unlit: true);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        private static Mesh MakeDiscMesh(float w, float h, int seg)
        {
            var mesh = new Mesh();
            mesh.name = "DiscQuad";
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            Vector3 fwd = Vector3.back;   // 朝 -z
            verts.Add(new Vector3(0f, 0f, 0f)); uvs.Add(new Vector2(0.5f, 0.5f));
            for (int i = 0; i <= seg; i++)
            {
                float a = (i / (float)seg) * Mathf.PI * 2f;
                float c = Mathf.Cos(a), s = Mathf.Sin(a);
                verts.Add(new Vector3(c * w * 0.5f, s * h * 0.5f, 0f));
                uvs.Add(new Vector2(0.5f + c * 0.5f, 0.5f + s * 0.5f));
            }
            for (int i = 1; i <= seg; i++)
            {
                // 面向 -z 的绕序（从 -z 看是顺时针）
                tris.Add(0); tris.Add(i + 1); tris.Add(i);
            }
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// 生成一张竖直的小贴片（法线朝 -z，即朝玩家/朝房间内侧），带材质；用于 CRT 屏幕等。
        /// </summary>
        private static GameObject MakeDecalQuad(Transform parent, string name, Vector2 centerXY, float z, float w, float h,
            string texFile, bool faceNegZ = true, bool cutout = false, bool doubleSided = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(centerXY.x, centerXY.y, z);
            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mf.sharedMesh = PersistQuadMesh(
                MakeRectMesh(w, h, faceNegZ ? Vector3.back : Vector3.forward), name);
            mr.sharedMaterial = MatFromTex(texFile, unlit: true);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        /// <summary>竖直 Quad：宽 w、高 h，方向由 normal 指定（Vector3.back 表示朝 -z）。</summary>
        private static Mesh MakeRectMesh(float w, float h, Vector3 normal)
        {
            var mesh = new Mesh();
            mesh.name = "RectQuad";
            float hw = w * 0.5f, hh = h * 0.5f;
            bool flip = normal.z < 0f;
            if (!flip)
            {
                // 朝 +z：从 +z 看顺时针
                mesh.vertices = new[] { new Vector3(-hw, -hh, 0f), new Vector3(-hw, hh, 0f), new Vector3(hw, hh, 0f), new Vector3(hw, -hh, 0f) };
                mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
                mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            }
            else
            {
                // 朝 -z（镜像绕序保持正面朝 -z，UV 不镜像）
                mesh.vertices = new[] { new Vector3(-hw, -hh, 0f), new Vector3(-hw, hh, 0f), new Vector3(hw, hh, 0f), new Vector3(hw, -hh, 0f) };
                mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
                mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            }
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>贴在侧墙面上的竖直 Quad（法线朝室内），用于墙面板与按钮面。</summary>
        private static GameObject MakeWallQuad(Transform parent, string name, float x, float cy, float cz,
            float w, float h, string texFile, float inward, bool unlit = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(x, cy, cz);
            // 以「朝 -z」的 Quad 为底：inward=+1（左墙）绕 Y -90° → 法线 +x、本地 +x → 世界 +z（玩家看起来不镜像）
            // inward=-1（右墙）绕 Y +90° → 法线 -x、本地 +x → 世界 -z（同样不镜像）
            go.transform.rotation = Quaternion.Euler(0f, inward > 0f ? -90f : 90f, 0f);
            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            // 本地 quad 宽沿本地 x（旋转后沿世界 z），高沿 y
            mf.sharedMesh = PersistQuadMesh(MakeRectMesh(w, h, Vector3.back), name);
            mr.sharedMaterial = MatFromTex(texFile, unlit);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        /// <param name="lift">额外向房间内（朝镜头）抬高的米数；用于让重叠的两张贴画分出前后层，
        /// 否则共面会 z-fighting。默认 0 = 所有画都贴在离墙面 6mm 的同一层。</param>
        private static void AddWallArtXY(Transform parent, string name, float cx, float cy, float w, float h, string texFile,
            float lift = 0f)
        {
            // 原渲染器 DECALS 的「后墙」是带前门的那面（z=RZ1=+3.0，u=x,v=y）。
            // 我们把它贴在 WallFrontLeft/Right/Top 内表面，面向玩家（-z 方向），不镜像。
            // 镜头在房间内（z 更小），所以 z 越小越靠前。
            var go = MakeDecalQuad(parent, name, new Vector2(cx, cy), RZ1 - 0.006f - lift, w, h, TexDir + "/" + texFile, faceNegZ: true);
        }

        /// <summary>侧墙上的画（法线朝室内）。side &lt; 0 = 左墙（x=RX0，法线 +x）；side &gt; 0 = 右墙（x=RX1，法线 -x）。</summary>
        private static void AddWallArtZY(Transform parent, string name, float side, float cz, float cy,
            float w, float h, string texFile)
        {
            float x = side < 0f ? RX0 + 0.006f : RX1 - 0.006f;
            MakeWallQuad(parent, name, x, cy, cz, w, h, TexDir + "/" + texFile, side < 0f ? 1f : -1f);
        }

    }
}
