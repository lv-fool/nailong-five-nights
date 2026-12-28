using System.Collections.Generic;
using UnityEngine;

namespace NailongFNAF.EditorTools
{
    /// <summary>
    /// 程序生成「揉皱的纸团」网格：细分正二十面体 → 顶点随机径向凹凸 → 每个三角面独立顶点 + 面法线
    /// （硬折面）。用光滑的 ProBuilder 球贴纸色只会像个白球，所以桌上那两团纸用这个。
    /// </summary>
    public static class PaperBallMeshBuilder
    {
        /// <summary>
        /// 造一个纸团网格。radius 是标称半径，shape 用来压扁（原球大约是 x:1 / y:0.875 / z:0.95）。
        /// 同样的 seed 生成同样的形状；frequency 越大折面越密（5 → 500 个三角面）。
        /// </summary>
        public static Mesh Build(float radius, int seed, Vector3 shape, int frequency = 5)
        {
            // ---------- 1. 正二十面体基础 ----------
            float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            Vector3[] ico =
            {
                new Vector3(-1f, t, 0f), new Vector3(1f, t, 0f), new Vector3(-1f, -t, 0f), new Vector3(1f, -t, 0f),
                new Vector3(0f, -1f, t), new Vector3(0f, 1f, t), new Vector3(0f, -1f, -t), new Vector3(0f, 1f, -t),
                new Vector3(t, 0f, -1f), new Vector3(t, 0f, 1f), new Vector3(-t, 0f, -1f), new Vector3(-t, 0f, 1f)
            };
            for (int i = 0; i < ico.Length; i++) ico[i] = ico[i].normalized;

            int[] icoFaces =
            {
                0, 11, 5,  0, 5, 1,  0, 1, 7,  0, 7, 10,  0, 10, 11,
                1, 5, 9,  5, 11, 4,  11, 10, 2,  10, 7, 6,  7, 1, 8,
                3, 9, 4,  3, 4, 2,  3, 2, 6,  3, 6, 8,  3, 8, 9,
                4, 9, 5,  2, 4, 11,  6, 2, 10,  8, 6, 7,  9, 8, 1
            };

            // ---------- 2. 细分，共用顶点去重 ----------
            var unit = new List<Vector3>();
            var lookup = new Dictionary<string, int>();
            var tris = new List<int>();

            for (int f = 0; f < icoFaces.Length; f += 3)
            {
                Vector3 a = ico[icoFaces[f]];
                Vector3 b = ico[icoFaces[f + 1]];
                Vector3 c = ico[icoFaces[f + 2]];

                for (int i = 0; i < frequency; i++)
                {
                    for (int j = 0; j < frequency - i; j++)
                    {
                        int k = frequency - i - j;

                        int v00 = Vertex(unit, lookup, a, b, c, i, j, frequency);
                        int v10 = Vertex(unit, lookup, a, b, c, i + 1, j, frequency);
                        int v01 = Vertex(unit, lookup, a, b, c, i, j + 1, frequency);
                        tris.Add(v00); tris.Add(v10); tris.Add(v01);

                        if (k > 1)
                        {
                            int v11 = Vertex(unit, lookup, a, b, c, i + 1, j + 1, frequency);
                            tris.Add(v10); tris.Add(v11); tris.Add(v01);
                        }
                    }
                }
            }

            // ---------- 3. 径向随机凹凸：每个顶点沿法线推出去/压进来 ----------
            var rng = new System.Random(seed);
            var deformed = new List<Vector3>(unit.Count);
            for (int i = 0; i < unit.Count; i++)
            {
                float u = (float)rng.NextDouble();
                float f = 0.80f + 0.34f * u;           // 0.80 ~ 1.14，多数是浅浅的折面
                if (u > 0.94f) f += 0.10f;             // 少数鼓出来的纸角
                Vector3 p = unit[i] * (radius * f);
                deformed.Add(new Vector3(p.x * shape.x, p.y * shape.y, p.z * shape.z));
            }

            // ---------- 4. 每个三角面独立顶点（flat shading） ----------
            var verts = new List<Vector3>(tris.Count);
            var norms = new List<Vector3>(tris.Count);
            var uvs = new List<Vector2>(tris.Count);
            var outTris = new List<int>(tris.Count);

            for (int i = 0; i < tris.Count; i += 3)
            {
                Vector3 p0 = deformed[tris[i]];
                Vector3 p1 = deformed[tris[i + 1]];
                Vector3 p2 = deformed[tris[i + 2]];
                Vector3 n = Vector3.Cross(p1 - p0, p2 - p0).normalized;

                // 绕序统一朝外（光从外面来，面朝内会被背面剔除）
                Vector3 center = (p0 + p1 + p2) / 3f;
                if (Vector3.Dot(n, center) < 0f)
                {
                    Vector3 tmp = p1; p1 = p2; p2 = tmp;
                    n = -n;
                }

                int b = verts.Count;
                verts.Add(p0); verts.Add(p1); verts.Add(p2);
                norms.Add(n); norms.Add(n); norms.Add(n);
                uvs.Add(UvFor(unit[tris[i]], n));
                uvs.Add(UvFor(unit[tris[i + 1]], n));
                uvs.Add(UvFor(unit[tris[i + 2]], n));
                outTris.Add(b); outTris.Add(b + 1); outTris.Add(b + 2);
            }

            var mesh = new Mesh();
            mesh.name = "PaperBallCrumpled";
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(outTris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static int Vertex(List<Vector3> unit, Dictionary<string, int> lookup,
            Vector3 a, Vector3 b, Vector3 c, int i, int j, int frequency)
        {
            Vector3 p = (a * i + b * j + c * (frequency - i - j)).normalized;
            // 量化后做 key：同一个格点在相邻三角面里算出来可能有末位误差，不量化会去重失败
            string key = Mathf.RoundToInt(p.x * 20000f) + "," + Mathf.RoundToInt(p.y * 20000f) + "," +
                         Mathf.RoundToInt(p.z * 20000f);
            int id;
            if (lookup.TryGetValue(key, out id)) return id;
            id = unit.Count;
            lookup[key] = id;
            unit.Add(p);
            return id;
        }

        /// <summary>按面法线的主轴选一个平面投影做 UV（纸纹是随机折面，不怕接缝）。</summary>
        private static Vector2 UvFor(Vector3 p, Vector3 n)
        {
            float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
            if (ax >= ay && ax >= az) return new Vector2(p.y, p.z) * 0.5f + new Vector2(0.5f, 0.5f);
            if (ay >= ax && ay >= az) return new Vector2(p.x, p.z) * 0.5f + new Vector2(0.5f, 0.5f);
            return new Vector2(p.x, p.y) * 0.5f + new Vector2(0.5f, 0.5f);
        }
    }
}
