using System.Collections.Generic;
using EscapeFromWork.LevelGen;
using UnityEditor;
using UnityEngine;

namespace EscapeFromWork.EditorTools
{
    /// <summary>
    /// WP4f 轴测预览：把区域化平面（ZoneFill 铺出来的 Rooms / Corridors）画成一张轴测图。
    ///
    /// 为什么是软件光栅化而不是「建场景截图」：预览要在 batchmode / 无 GPU 的自动化里出图，
    /// 建场景会把相机、光照、材质、管线状态全拖进来，而且出图时间不可控。这里只做
    /// 「投影 + 画家算法 + 扫描线填充」，2400×1800 一张图 1–2 秒，且同一份 plan 逐像素可复现。
    ///
    /// 投影（世界 XZ + 高度 y → 屏幕）：
    ///   u = (x - z) * cos(35°)
    ///   v = (x + z) * sin(35°) * 0.5 - y * 1.2
    /// 屏幕行号跟着 v 增大，也就是 x+z 越大越靠下 —— 下 = 离相机越近。
    ///
    /// 画法：先收集全部「面」（地板多边形 / 墙的侧面与顶条 / 实体块的侧面与顶面），
    /// 每个面算一个相机空间深度 <c>x + 0.5y + z</c>（越大越近），升序排序后远的先画，
    /// 再逐面扫描线填充。立体的东西只提交朝向相机的那几面（背面剔除），
    /// 所以同一个盒子永远只有「顶面 + 两个侧面」这三个面进队列。
    /// </summary>
    public static class ZoneAxonRender
    {
        // ---- 投影常量 ----

        /// <summary>cos(35°)。</summary>
        const float Cos35 = 0.81915204f;
        /// <summary>sin(35°)。</summary>
        const float Sin35 = 0.57357644f;
        /// <summary>v 里 (x+z) 的纵向压缩：0.5，配合 sin35 得到经典 2:1 轴测。</summary>
        const float VertSquash = 0.5f;
        /// <summary>1m 高度折算多少 v（越高越往上）。1.5 让 1.2–2.4m 的墙在整层图上还能看出是立体的。</summary>
        const float HeightLift = 1.5f;

        // ---- 深度 / 剔除常量 ----

        /// <summary>深度里高度的权重：越大表示高处的面越算「近」（先画地板、后画墙顶）。</summary>
        const float DepthHeight = 0.5f;
        /// <summary>法线朝向判定的容差：正好侧对相机的墙面不提交，省一次退化填充。</summary>
        const float VisEps = 1e-4f;

        // ---- 几何常量 ----

        /// <summary>房间墙高（m）：够读出房间形状，又不至于把后面的房间全挡住。</summary>
        public const float RoomWallHeight = 1.2f;
        /// <summary>主廊墙高（m）：比房间高 0.4m，轴测图里一眼能分出主廊。</summary>
        public const float MainWallHeight = 1.6f;
        /// <summary>薄墙厚度（m）。</summary>
        public const float WallThickness = 0.2f;
        /// <summary>核心筒 / 楼梯的实体块高度（m）。</summary>
        public const float BlockHeight = 2.4f;
        /// <summary>过渡带地板抬起高度（m）：压在房间/走廊地板上方，不会被盖住。</summary>
        public const float TransitionLift = 0.02f;
        /// <summary>墙侧面相对地板色的压暗系数。</summary>
        public const float WallSideScale = 0.78f;
        /// <summary>墙顶面相对地板色的压暗系数：顶面就是玩家看到的地面，压太暗整张图会糊成一块。</summary>
        public const float WallTopScale = 1.02f;
        /// <summary>画布四周留白（px）。</summary>
        public const int Margin = 40;

        // ---- 调色板（与 SurveyCapture 对齐，图例可以交叉比对） ----

        static readonly Color32 Bg = new Color32(15, 18, 23, 255);
        static readonly Color32 Floor = new Color32(28, 33, 40, 255);
        static readonly Color32 RoomNormal = new Color32(0x24, 0x37, 0x42, 255);
        static readonly Color32 RoomStorage = new Color32(0x6B, 0x5A, 0x3A, 255);
        static readonly Color32 RoomToilet = new Color32(0x3F, 0x6B, 0x5A, 255);
        static readonly Color32 RoomRiser = new Color32(0x5A, 0x4A, 0x6B, 255);
        static readonly Color32 CorrMain = new Color32(0x6E, 0x79, 0x8A, 255);
        static readonly Color32 CorrService = new Color32(0x2E, 0x8B, 0x77, 255);
        static readonly Color32 CorrVest = new Color32(0xE8, 0xA9, 0x3F, 255);
        static readonly Color32 CoreCol = new Color32(0x26, 0x2C, 0x34, 255);
        static readonly Color32 StairCol = new Color32(0x1B, 0x20, 0x26, 255);
        static readonly Color32 TransitionFill = new Color32(0xC9, 0xA2, 0x27, 255);

        const string Dir = "docs/3d-rebuild/screenshots/";

        // ------------------------------------------------------------------ 入口

        /// <summary>
        /// 把一份平面渲染成 PNG。不建场景、不用相机、不用 RenderTexture，只用 <see cref="Color32"/> 缓冲。
        /// </summary>
        /// <param name="plan">区域化平面（<see cref="ZonePlanBuilder.Build"/> 的产物）。</param>
        /// <param name="path">输出 PNG 绝对路径；目录不存在会自动建。</param>
        /// <param name="width">画布宽（px）。</param>
        /// <param name="height">画布高（px）。</param>
        public static void Render(FloorPlan plan, string path, int width = 2400, int height = 1800)
        {
            if (plan == null)
            {
                Debug.LogError("[ZoneAxon] Render: plan 为空");
                return;
            }
            if (string.IsNullOrEmpty(path))
            {
                Debug.LogError("[ZoneAxon] Render: path 为空");
                return;
            }
            if (width < 64) width = 64;
            if (height < 64) height = 64;

            Painter painter = new Painter(width, height);
            painter.Collect(plan);
            painter.Flush();
            painter.Save(path);
            Debug.Log("[ZoneAxon] " + path + " " + width + "x" + height + " faces=" + painter.FaceCount);
        }

        [MenuItem("Escape From Work/Survey/Capture Zone Axon")]
        public static void CaptureZoneAxon()
        {
            string dir = Path();
            System.IO.Directory.CreateDirectory(dir);

            int[] seeds = { 1, 7, 42 };
            for (int i = 0; i < seeds.Length; i++)
            {
                int seed = seeds[i];
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();

                FloorPlan plan = ZonePlanBuilder.Build(seed);
                string file = dir + "zone-axon-" + seed + ".png";
                Render(plan, file);

                long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                double ms = (t1 - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

                Debug.Log("[ZoneAxon] seed=" + seed
                    + " rooms=" + plan.Rooms.Count
                    + " corridors=" + plan.Corridors.Count
                    + " zones=" + plan.ZoneRegions.Count
                    + " transitions=" + plan.Transitions.Count
                    + " ms=" + ms.ToString("F0")
                    + " -> " + file);
            }
        }

        /// <summary>截图输出目录（与 SurveyCapture 同一处，方便并排看）。</summary>
        static string Path()
        {
            return System.IO.Path.GetFullPath(
                System.IO.Path.Combine(Application.dataPath, "../../" + Dir));
        }

        // ------------------------------------------------------------------ 配色

        static Color32 RoomColor(RoomType type)
        {
            switch (type)
            {
                case RoomType.Storage: return RoomStorage;
                case RoomType.Toilet: return RoomToilet;
                case RoomType.Riser: return RoomRiser;
                default: return RoomNormal;
            }
        }

        static Color32 CorridorColor(Corridor c)
        {
            if (c.Vestibule) return CorrVest;
            if (c.Service) return CorrService;
            if (c.Role == CorridorRole.ZoneMain || c.Main) return CorrMain;
            // 次廊 / 边界走廊：压暗一档，主廊才跳得出来。
            return Shade(CorrMain, 0.78f);
        }

        static Color32 Shade(Color32 c, float k)
        {
            // 全局增益：所有面色统一提亮，避免深色主题（房间 #243742）在深底上糊成一片。
            k *= 1.3f;
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * k), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * k), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * k), 0, 255),
                255);
        }

        /// <summary>朝一个亮色线性插值：房间地板用它提亮，才分得清"房间面"和"走廊带"。</summary>
        static Color32 Lighten(Color32 c, float t)
        {
            Color32 to = new Color32(226, 231, 238, 255);
            return new Color32(
                (byte)Mathf.RoundToInt(Mathf.Lerp(c.r, to.r, t)),
                (byte)Mathf.RoundToInt(Mathf.Lerp(c.g, to.g, t)),
                (byte)Mathf.RoundToInt(Mathf.Lerp(c.b, to.b, t)),
                255);
        }

        // ------------------------------------------------------------------ 光栅化

        /// <summary>一个待填充的面：世界坐标 3D 点 + 深度 + 颜色。</summary>
        sealed class Face
        {
            public Vector3[] Pts;
            public Vector2[] Screen;
            public Color32 Col;
            public float Depth;
            public int Seq;
        }

        sealed class Painter
        {
            readonly int W;
            readonly int H;
            readonly Color32[] pixels;
            readonly List<Face> faces = new List<Face>(8192);
            float[] xs = new float[256];
            int seq;

            public Painter(int w, int h)
            {
                W = w;
                H = h;
                pixels = new Color32[w * h];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = Bg;
            }

            public int FaceCount { get { return faces.Count; } }

            // ---------------------------------------------------------- 收集

            public void Collect(FloorPlan plan)
            {
                // 0) 楼板底：外廓多边形铺一层最暗的地板。它同时充当画家算法的最底层，
                //    强制第一条画（深度给极小值），否则这种"横跨全层"的大面会按质心排序
                //    盖到比它质心更远的房间地板上。
                if (plan.Envelope != null && plan.Envelope.Outline != null
                    && plan.Envelope.Outline.Length >= 3)
                {
                    AddPoly(plan.Envelope.Outline, -0.02f, Floor, -1e9f);
                }

                // 1) 过渡带：金色地板，抬 2cm 压在房间/走廊地板之上。
                if (plan.Transitions != null)
                {
                    for (int i = 0; i < plan.Transitions.Count; i++)
                    {
                        ZoneTransition t = plan.Transitions[i];
                        if (t == null || t.Poly == null) continue;
                        AddPoly(t.Poly, TransitionLift, TransitionFill, float.NaN);
                    }
                }

                // 2) 房间：地板 + 一圈 1.2m 薄墙（门先不挖洞）。
                for (int i = 0; i < plan.Rooms.Count; i++)
                {
                    Room room = plan.Rooms[i];
                    Vector2[] outline = OutlineOf(room.Outline, room.Rect);
                    if (outline == null) continue;
                    // 房间地板提亮到接近纸白：墙是深色的，房间面才看得见；主廊那圈灰带靠对比跳出来。
                    Color32 floorCol = Lighten(RoomColor(room.Type), 0.62f);
                    AddPoly(outline, 0f, floorCol, float.NaN);
                    AddWalls(outline, RoomWallHeight, Shade(floorCol, 0.42f));
                }

                // 3) 走廊：地板 + 薄墙；主廊墙高 1.6m。
                //    ZoneBoundaries 已经并进 plan.Corridors（见 ZonePlanBuilder），这里只画一份。
                for (int i = 0; i < plan.Corridors.Count; i++)
                {
                    Corridor c = plan.Corridors[i];
                    Vector2[] outline = OutlineOf(c.Outline, c.Rect);
                    if (outline == null) continue;
                    Color32 col = CorridorColor(c);
                    AddPoly(outline, 0f, col, float.NaN);
                    float height = c.Role == CorridorRole.ZoneMain ? MainWallHeight : RoomWallHeight;
                    AddWalls(outline, height, col);
                }

                // 4) 核心筒 / 楼梯：灰色实体块（只有顶面 + 两个朝向相机的侧面会进队列）。
                if (plan.Core.W > 0.5f && plan.Core.H > 0.5f)
                {
                    AddBox(plan.Core, BlockHeight, Shade(CoreCol, 1.45f), CoreCol);
                }
                if (plan.Stairs != null)
                {
                    for (int i = 0; i < plan.Stairs.Count; i++)
                    {
                        RectF s = plan.Stairs[i];
                        if (s.W <= 0.5f || s.H <= 0.5f) continue;
                        AddBox(s, BlockHeight, Shade(StairCol, 2.2f), StairCol);
                    }
                }
            }

            // ---------------------------------------------------------- 图元

            /// <summary>地板多边形：轮廓压到 y 高度。</summary>
            void AddPoly(Vector2[] world, float y, Color32 col, float forcedDepth)
            {
                Vector2[] poly = AsCcw(world);
                if (poly == null) return;

                Vector3[] pts = new Vector3[poly.Length];
                float depth = 0f;
                for (int i = 0; i < poly.Length; i++)
                {
                    pts[i] = new Vector3(poly[i].x, y, poly[i].y);
                    depth += Depth(pts[i]);
                }
                depth /= poly.Length;
                if (!float.IsNaN(forcedDepth)) depth = forcedDepth;
                Add(pts, col, depth);
            }

            /// <summary>
            /// 沿轮廓发一圈薄墙：每条边只提交「朝向相机的那一面」侧墙 + 顶面窄条。
            /// 端点沿切向外扩半个墙厚，相邻两面的角自然叠上，不用做斜接也不会露缝。
            /// </summary>
            void AddWalls(Vector2[] world, float height, Color32 baseCol)
            {
                Vector2[] poly = AsCcw(world);
                if (poly == null) return;

                Color32 side = Shade(baseCol, WallSideScale);
                Color32 top = Shade(baseCol, WallTopScale);
                float half = WallThickness * 0.5f;

                for (int i = 0; i < poly.Length; i++)
                {
                    Vector2 a = poly[i];
                    Vector2 b = poly[(i + 1) % poly.Length];
                    float dx = b.x - a.x;
                    float dz = b.y - a.y;
                    float len = Mathf.Sqrt(dx * dx + dz * dz);
                    if (len <= 1e-3f) continue;

                    // CCW 轮廓的外法线 = (dz, -dx) / len（PolyGeom 的正面积约定）。
                    float nx = dz / len;
                    float nz = -dx / len;
                    float tx = dx / len;
                    float tz = dz / len;

                    Vector2 oa = new Vector2(a.x + nx * half - tx * half, a.y + nz * half - tz * half);
                    Vector2 ob = new Vector2(b.x + nx * half + tx * half, b.y + nz * half + tz * half);
                    Vector2 ia = new Vector2(a.x - nx * half - tx * half, a.y - nz * half - tz * half);
                    Vector2 ib = new Vector2(b.x - nx * half + tx * half, b.y - nz * half + tz * half);

                    if (FacesCamera(nx, nz)) AddWallSide(oa, ob, height, side);
                    else if (FacesCamera(-nx, -nz)) AddWallSide(ia, ib, height, side);

                    // 顶面窄条：法线恒为 +Y，必可见。
                    Vector3[] cap = new Vector3[4];
                    cap[0] = new Vector3(oa.x, height, oa.y);
                    cap[1] = new Vector3(ob.x, height, ob.y);
                    cap[2] = new Vector3(ib.x, height, ib.y);
                    cap[3] = new Vector3(ia.x, height, ia.y);
                    Add(cap, top, AverageDepth(cap));
                }
            }

            /// <summary>一面侧墙：底边 a→b，从 y=0 拉到 height。</summary>
            void AddWallSide(Vector2 a, Vector2 b, float height, Color32 col)
            {
                Vector3[] pts = new Vector3[4];
                pts[0] = new Vector3(a.x, 0f, a.y);
                pts[1] = new Vector3(b.x, 0f, b.y);
                pts[2] = new Vector3(b.x, height, b.y);
                pts[3] = new Vector3(a.x, height, a.y);
                Add(pts, col, AverageDepth(pts));
            }

            /// <summary>实体块：四个侧面里只提交朝向相机的（最多两个），顶面恒提交。</summary>
            void AddBox(RectF rect, float height, Color32 topCol, Color32 sideCol)
            {
                Vector2[] poly = PolyGeom.RectPoly(rect);
                for (int i = 0; i < poly.Length; i++)
                {
                    Vector2 a = poly[i];
                    Vector2 b = poly[(i + 1) % poly.Length];
                    float dx = b.x - a.x;
                    float dz = b.y - a.y;
                    float len = Mathf.Sqrt(dx * dx + dz * dz);
                    if (len <= 1e-3f) continue;
                    float nx = dz / len;
                    float nz = -dx / len;
                    if (!FacesCamera(nx, nz)) continue;
                    AddWallSide(a, b, height, sideCol);
                }
                AddPoly(poly, height, topCol, float.NaN);
            }

            void Add(Vector3[] pts, Color32 col, float depth)
            {
                Face f = new Face();
                f.Pts = pts;
                f.Col = col;
                f.Depth = depth;
                f.Seq = seq++;
                faces.Add(f);
            }

            // ---------------------------------------------------------- 输出

            public void Flush()
            {
                int n = faces.Count;
                if (n == 0) return;

                // 1) 由几何本身算包围盒（比 plan.Bounds 稳：边界走廊会沿缝外挑）。
                float uMin = float.MaxValue, uMax = float.MinValue;
                float vMin = float.MaxValue, vMax = float.MinValue;
                for (int i = 0; i < n; i++)
                {
                    Vector3[] pts = faces[i].Pts;
                    for (int j = 0; j < pts.Length; j++)
                    {
                        float u, v;
                        RawProject(pts[j], out u, out v);
                        if (u < uMin) uMin = u;
                        if (u > uMax) uMax = u;
                        if (v < vMin) vMin = v;
                        if (v > vMax) vMax = v;
                    }
                }

                // 2) 等比缩放 + 居中，四周留 Margin。
                float du = Mathf.Max(1e-3f, uMax - uMin);
                float dv = Mathf.Max(1e-3f, vMax - vMin);
                float availW = Mathf.Max(1f, W - Margin * 2);
                float availH = Mathf.Max(1f, H - Margin * 2);
                float scale = Mathf.Min(availW / du, availH / dv);
                float ox = Margin + (availW - du * scale) * 0.5f - uMin * scale;
                float oy = Margin + (availH - dv * scale) * 0.5f - vMin * scale;

                // 3) 投影到像素坐标。
                for (int i = 0; i < n; i++)
                {
                    Face f = faces[i];
                    Vector3[] p3 = f.Pts;
                    Vector2[] p2 = new Vector2[p3.Length];
                    for (int j = 0; j < p3.Length; j++)
                    {
                        float u, v;
                        RawProject(p3[j], out u, out v);
                        p2[j] = new Vector2(u * scale + ox, v * scale + oy);
                    }
                    f.Screen = p2;
                }

                // 4) 画家算法：深度升序（远的先画）。深度相同按收集顺序，保证逐像素可复现。
                faces.Sort(CompareFace);

                // 5) 扫描线填充。
                for (int i = 0; i < n; i++) FillPoly(faces[i].Screen, faces[i].Col);
            }

            static int CompareFace(Face a, Face b)
            {
                if (a.Depth < b.Depth) return -1;
                if (a.Depth > b.Depth) return 1;
                return a.Seq.CompareTo(b.Seq);
            }

            /// <summary>扫描线填充（even-odd）：按行求边交点、排序配对、整段写块。</summary>
            void FillPoly(Vector2[] pts, Color32 col)
            {
                int n = pts.Length;
                if (n < 3) return;

                float minY = float.MaxValue;
                float maxY = float.MinValue;
                for (int i = 0; i < n; i++)
                {
                    if (pts[i].y < minY) minY = pts[i].y;
                    if (pts[i].y > maxY) maxY = pts[i].y;
                }
                int y0 = Mathf.Max(0, Mathf.FloorToInt(minY));
                int y1 = Mathf.Min(H - 1, Mathf.CeilToInt(maxY) - 1);
                if (y1 < y0) return;

                if (xs.Length < n) xs = new float[n * 2];

                for (int y = y0; y <= y1; y++)
                {
                    float cy = y + 0.5f;
                    int cnt = 0;
                    for (int i = 0, j = n - 1; i < n; j = i++)
                    {
                        float ay = pts[j].y;
                        float by = pts[i].y;
                        if ((ay <= cy && by > cy) || (by <= cy && ay > cy))
                        {
                            float t = (cy - ay) / (by - ay);
                            if (cnt < xs.Length) xs[cnt++] = pts[j].x + t * (pts[i].x - pts[j].x);
                        }
                    }
                    if (cnt < 2) continue;

                    // 交点很少（多边形通常 4–20 条边），插入排序比 Array.Sort 的委托开销小。
                    for (int i = 1; i < cnt; i++)
                    {
                        float key = xs[i];
                        int j = i - 1;
                        while (j >= 0 && xs[j] > key)
                        {
                            xs[j + 1] = xs[j];
                            j--;
                        }
                        xs[j + 1] = key;
                    }

                    // 网格坐标 y 向下增长，而 SetPixels32 的行序是「自下而上」（第 0 行 = 图底）。
                    // 这里就地把行翻过来，别等写 PNG 之后再后悔：不翻 = 整张图上下镜像。
                    int row = (H - 1 - y) * W;
                    for (int k = 0; k + 1 < cnt; k += 2)
                    {
                        int xa = Mathf.Max(0, Mathf.CeilToInt(xs[k] - 0.5f));
                        int xb = Mathf.Min(W - 1, Mathf.FloorToInt(xs[k + 1] - 0.5f));
                        for (int x = xa; x <= xb; x++) pixels[row + x] = col;
                    }
                }
            }

            public void Save(string path)
            {
                string dir = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);

                Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.SetPixels32(pixels);
                tex.Apply(false, false);
                byte[] png = tex.EncodeToPNG();
                Object.DestroyImmediate(tex);
                System.IO.File.WriteAllBytes(path, png);
            }
        }

        // ------------------------------------------------------------------ 投影数学

        /// <summary>世界点 → 未缩放的轴测坐标 (u, v)。</summary>
        static void RawProject(Vector3 p, out float u, out float v)
        {
            u = (p.x - p.z) * Cos35;
            v = (p.x + p.z) * Sin35 * VertSquash - p.y * HeightLift;
        }

        /// <summary>相机空间深度：越大越近。x+z 是「离相机多远」，y 抬高一档算近一点。</summary>
        static float Depth(Vector3 p)
        {
            return p.x + DepthHeight * p.y + p.z;
        }

        static float AverageDepth(Vector3[] pts)
        {
            float d = 0f;
            for (int i = 0; i < pts.Length; i++) d += Depth(pts[i]);
            return pts.Length == 0 ? 0f : d / pts.Length;
        }

        /// <summary>
        /// 法线是否朝向相机。相机在 +x/+z 一侧、45° 俯视，所以水平法线点乘 (1, 0, 1)：
        /// 只有两者同号的面才看得见（立方体因此永远只剩「顶 + 两个侧面」）。
        /// </summary>
        static bool FacesCamera(float nx, float nz)
        {
            return nx + nz > VisEps;
        }

        static Vector2[] AsCcw(Vector2[] poly)
        {
            if (poly == null || poly.Length < 3) return null;
            if (PolyGeom.IsCcw(poly)) return poly;
            Vector2[] rev = new Vector2[poly.Length];
            for (int i = 0; i < poly.Length; i++) rev[i] = poly[poly.Length - 1 - i];
            return rev;
        }

        static Vector2[] OutlineOf(Vector2[] outline, RectF rect)
        {
            if (outline != null && outline.Length >= 3) return AsCcw(outline);
            if (rect.W <= 0.01f || rect.H <= 0.01f) return null;
            return PolyGeom.RectPoly(rect);
        }
    }
}
