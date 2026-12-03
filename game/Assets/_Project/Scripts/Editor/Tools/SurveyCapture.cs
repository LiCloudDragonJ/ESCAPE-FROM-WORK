using System.Collections.Generic;
using EscapeFromWork.LevelGen;
using UnityEditor;
using UnityEngine;

namespace EscapeFromWork.EditorTools
{
    /// <summary>
    /// 出"效果图"用：当前生成器的平面图（全层 + 走廊断点特写 + 小地图外观），
    /// 加上 3D 场景截图（由 M1FloorScene 负责）。这里只画图，不改生成器。
    ///
    /// 颜色约定（对图纸说话的图例，别随便改）：
    ///   房间 Normal  #35505F   服务间 Storage #6B5A3A / Toilet #3F6B5A / Riser #5A4A6B
    ///   走廊 主廊   #5C6674   服务廊 #2E7A6A   门斗 #D9A441
    ///   核心筒      #262C34   楼梯 #1B2026   门（含门斗开口） #F2F5F8
    ///   撤离点      #6BE08A   出生区 #6BA8E0
    /// </summary>
    public static class SurveyCapture
    {
        const string Dir = "docs/3d-rebuild/screenshots/";

        static readonly Color32 Bg = new Color32(15, 18, 23, 255);
        static readonly Color32 Floor = new Color32(28, 33, 40, 255);
        static readonly Color32 Wall = new Color32(214, 222, 232, 255);
        static readonly Color32 RoomNormal = new Color32(0x24, 0x37, 0x42, 255);
        static readonly Color32 RoomStorage = new Color32(0x6B, 0x5A, 0x3A, 255);
        static readonly Color32 RoomToilet = new Color32(0x3F, 0x6B, 0x5A, 255);
        static readonly Color32 RoomRiser = new Color32(0x5A, 0x4A, 0x6B, 255);
        static readonly Color32 CorrMain = new Color32(0x6E, 0x79, 0x8A, 255);
        static readonly Color32 CorrService = new Color32(0x2E, 0x8B, 0x77, 255);
        static readonly Color32 CorrVest = new Color32(0xE8, 0xA9, 0x3F, 255);
        static readonly Color32 CoreCol = new Color32(0x26, 0x2C, 0x34, 255);
        static readonly Color32 StairCol = new Color32(0x1B, 0x20, 0x26, 255);
        static readonly Color32 DoorCol = new Color32(0xF2, 0xF5, 0xF8, 255);
        static readonly Color32 ExtractionCol = new Color32(0x6B, 0xE0, 0x8A, 255);
        static readonly Color32 SpawnCol = new Color32(0x6B, 0xA8, 0xE0, 255);
        /// <summary>WP3d 区域过渡带（金）。</summary>
        static readonly Color32 TransitionFill = new Color32(0xC9, 0xA2, 0x27, 255);

        [MenuItem("Escape From Work/Survey/Capture Plans And Maps")]
        public static void CapturePlans()
        {
            System.IO.Directory.CreateDirectory(Path());
            int[] seeds = { 1, 7 };
            for (int i = 0; i < seeds.Length; i++)
            {
                FloorPlan plan = FloorGenerator.Generate(FloorSpec.Default(seeds[i]));
                Save(Path() + "plan-" + seeds[i] + ".png", RenderPlan(plan, 2400, 1920));
                Save(Path() + "plan-" + seeds[i] + "-map.png", RenderMapMock(plan, 900, 720));
                Save(Path() + "plan-" + seeds[i] + "-corridor.png", RenderCorridorCloseUp(plan, 1200, 700));
                // WP3b：区域分区图（新文件，不影响既有三张图）
                Save(Path() + "plan-" + seeds[i] + "-zones.png", RenderZones(plan, 2400, 1920));
                // WP3d：过渡带专图（新文件）
                Save(Path() + "plan-" + seeds[i] + "-transition.png", RenderTransitions(plan, 2400, 1920));
                Debug.Log(string.Format("[Survey] seed={0} rooms={1} corridors={2} openings={3} extractions={4}",
                    seeds[i], plan.Rooms.Count, plan.Corridors.Count, plan.CorridorOpenings.Count, plan.Extractions.Count));
            }
            Debug.Log("[Survey] plans written to " + Path());
        }

        /// <summary>
        /// WP4 预览：区域先行管线（Split → Carve → Fill）的平面图。
        /// 只为了看"区域+区内走廊+房间"的形状，不代表最终生成结果（还没有门/连通/撤离）。
        /// </summary>
        [MenuItem("Escape From Work/Survey/Capture Zone Fill Preview")]
        public static void CaptureZoneFill()
        {
            System.IO.Directory.CreateDirectory(Path());
            int[] seeds = { 1, 7, 42 };
            for (int i = 0; i < seeds.Length; i++)
            {
                int seed = seeds[i];
                FloorSpec spec = FloorSpec.Default(seed);
                FloorPlan plan = FloorGenerator.Generate(spec);
                // 丢掉旧管线的房间/走廊，只保留外廓/核心筒/楼梯/柱网，再走区域先行管线
                plan.Rooms.Clear();
                plan.Corridors.Clear();
                plan.Landmarks.Clear();
                plan.Extractions.Clear();
                plan.ExtractionCandidates.Clear();
                plan.SpawnZones.Clear();
                plan.Props.Clear();
                plan.Signs.Clear();

                RaidThemePlan themes = RaidThemePlan.Draw(seed);
                spec.RaidThemes = themes;
                ZonePartition.Split(plan, spec, new System.Random(seed * 4517 + 97), themes);
                ZoneConnect.Carve(plan, new System.Random(seed * 4517 + 97));
                // 边界走廊平时只进 ZoneBoundaries（保旧图逐像素不变）；预览要画出来，所以并进 Corridors
                plan.Corridors.AddRange(plan.ZoneBoundaries);
                ZoneFill.Fill(plan, spec, new System.Random(seed * 4517 + 97));

                Save(Path() + "plan-" + seed + "-zonefill.png", RenderPlan(plan, 2400, 1920, true));
                Save(Path() + "plan-" + seed + "-zonefill-zones.png", RenderZones(plan, 2400, 1920));
                Save(Path() + "plan-" + seed + "-transition.png", RenderTransitions(plan, 2400, 1920));
                ZoneFill.ZoneFillStats st = default(ZoneFill.ZoneFillStats);
                List<ZoneFill.ZoneFillStats> stats = ZoneFill.LastStats;
                for (int s = 0; s < stats.Count; s++)
                {
                    st.Rooms += stats[s].Rooms;
                    st.Corridors += stats[s].Corridors;
                    st.CoveredArea += stats[s].CoveredArea;
                    st.SkippedArea += stats[s].SkippedArea;
                }
                Debug.Log(string.Format(
                    "[SurveyZoneFill] seed={0} zones={1} rooms={2} corridors={3} landmark={4} covered={5:0.0} skipped={6:0.00}",
                    seed, plan.ZoneRegions.Count, plan.Rooms.Count, plan.Corridors.Count,
                    plan.Landmarks.Count > 0 ? plan.Landmarks[0].Kind.ToString() : "none",
                    st.CoveredArea, st.SkippedArea));
            }
        }

        /// <summary>
        /// WP4c 预览：区域先行管线（Split → Carve → Fill）之后跑多边形门策略，平面图上白点就是门。
        /// 只加新图（plan-N-doors.png），既有预览图/渲染路径不改。
        /// </summary>
        [MenuItem("Escape From Work/Survey/Capture Zone Doors")]
        public static void CaptureZoneDoors()
        {
            System.IO.Directory.CreateDirectory(Path());
            int[] seeds = { 1, 7, 42 };
            for (int i = 0; i < seeds.Length; i++)
            {
                int seed = seeds[i];
                FloorSpec spec = FloorSpec.Default(seed);
                FloorPlan plan = FloorGenerator.Generate(spec);
                plan.Rooms.Clear();
                plan.Corridors.Clear();
                plan.Landmarks.Clear();
                plan.Extractions.Clear();
                plan.ExtractionCandidates.Clear();
                plan.SpawnZones.Clear();
                plan.Props.Clear();
                plan.Signs.Clear();

                RaidThemePlan themes = RaidThemePlan.Draw(seed);
                spec.RaidThemes = themes;
                ZonePartition.Split(plan, spec, new System.Random(seed * 4517 + 97), themes);
                ZoneConnect.Carve(plan, new System.Random(seed * 4517 + 97));
                plan.Corridors.AddRange(plan.ZoneBoundaries);
                ZoneFill.Fill(plan, spec, new System.Random(seed * 4517 + 97));

                PolyDoorPolicy.DoorReport rep = PolyDoorPolicy.Apply(
                    plan, plan.Spec, new System.Random(plan.Spec.Seed * 941 + 37));

                Save(Path() + "plan-" + seed + "-doors.png", RenderPlan(plan, 2400, 1920));
                Debug.Log(string.Format(
                    "[SurveyZoneDoor] seed={0} rooms={1} corridors={2} doors={3} extra={4} loop={5} throats={6} risers={7} unreachable={8}",
                    seed, plan.Rooms.Count, plan.Corridors.Count, rep.Doors, rep.ExtraDoors,
                    rep.LoopDoors, rep.Throats, rep.RisersSkipped, rep.UnreachableRooms.Count));
            }
        }

        static string Path()
        {
            return System.IO.Path.GetFullPath(
                System.IO.Path.Combine(Application.dataPath, "../../" + Dir));
        }

        static void Save(string file, Texture2D tex)
        {
            System.IO.File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        // ---------- 全层平面图 ----------

        /// <summary>
        /// 用户要的"走廊间距体检"图：同一份区域方案画两次——
        /// 左：走廊按角色上高对比色（主街橙 / 支廊黄 / 边界蓝 / 过渡带青），房间统一深灰，一眼看出哪两条走廊挨着；
        /// 右：把所有"中间夹不够 2 排房间"的走廊对用红色连杆标出来并编号，日志给出每对的间距与来源。
        /// 只加新图（plan-N-corridorgap.png），既有渲染路径不动。
        /// </summary>
        [MenuItem("Escape From Work/Survey/Capture Corridor Gap")]
        public static void CaptureCorridorGap()
        {
            System.IO.Directory.CreateDirectory(Path());
            int[] seeds = { 1, 7, 42 };
            for (int i = 0; i < seeds.Length; i++)
            {
                int seed = seeds[i];
                FloorSpec spec = FloorSpec.Default(seed);
                FloorPlan plan = FloorGenerator.Generate(spec);
                plan.Rooms.Clear();
                plan.Corridors.Clear();
                plan.Landmarks.Clear();
                plan.Extractions.Clear();
                plan.ExtractionCandidates.Clear();
                plan.SpawnZones.Clear();
                plan.Props.Clear();
                plan.Signs.Clear();

                RaidThemePlan themes = RaidThemePlan.Draw(seed);
                spec.RaidThemes = themes;
                ZonePartition.Split(plan, spec, new System.Random(seed * 4517 + 97), themes);
                ZoneConnect.Carve(plan, new System.Random(seed * 4517 + 97));
                plan.Corridors.AddRange(plan.ZoneBoundaries);
                ZoneFill.Fill(plan, spec, new System.Random(seed * 4517 + 97));

                Save(Path() + "plan-" + seed + "-corridorgap.png", RenderCorridorGap(plan, 2400, 1920));
            }
        }

        static Color32 GapRoom = new Color32(0x3A, 0x40, 0x4A, 255);     // 房间：中性深灰
        static Color32 GapMain = new Color32(0xFF, 0x8A, 0x1F, 255);     // 主街：橙
        static Color32 GapSub = new Color32(0xFF, 0xD4, 0x3A, 255);      // 支廊：黄
        static Color32 GapBoundary = new Color32(0x3A, 0x7B, 0xF0, 255); // 边界走廊：蓝
        static Color32 GapTransition = new Color32(0x2E, 0xC8, 0xB0, 255);// 过渡带：青
        static Color32 GapVest = new Color32(0xE0, 0x7A, 0xC8, 255);     // 门斗/服务：粉
        static Color32 GapBad = new Color32(0xFF, 0x3B, 0x3B, 255);      // 挨太近的走廊对：红

        /// <summary>
        /// 判定"两条走廊挨得太近"：取两条走廊片中心线上各采样若干点，若存在一对点距离 &lt; GapMinDist，
        /// 且两片不是同一条走廊被切开的相邻段（共享端点 &lt;2.5m 视为同一条），就记为"夹不够房间"的坏对。
        /// 间距只看走廊片本身的几何，不看中间到底有没有房间——所以量的是"布局"，不是"结果"。
        /// 两条走廊**相交/相接**（最短距离 &lt; GapTouching）不算坏对：那是路口或接口，不是"挨着"。
        /// </summary>
        public const float GapMinDist = 18f;      // 两条走廊中心线最小距离（≈ 2 排进深 8m 的房间 + 一条 2.4m 走廊）
        public const float GapSameRun = 2.5f;     // 端点相接小于这个值视为同一条走廊的两段，不配对
        public const float GapTouching = 6f;      // 小于这个距离视为相交/相接（路口），不算坏对

        struct GapPair { public int A, B; public float Dist; public Vector2 Pa, Pb; }

        static List<GapPair> FindCloseCorridorPairs(FloorPlan plan)
        {
            List<GapPair> pairs = new List<GapPair>();
            int n = plan.Corridors.Count;
            // 每条走廊片：中心线两端点（按 Dir 投影 Outline 的极值）
            Vector2[] a = new Vector2[n], b = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                Corridor c = plan.Corridors[i];
                Vector2[] o = c.Outline;
                if (o == null || o.Length < 3)
                {
                    a[i] = new Vector2(c.Rect.X, c.Rect.Y);
                    b[i] = a[i];
                    continue;
                }
                Vector2 dir = c.Dir.sqrMagnitude > 1e-6f ? c.Dir.normalized : Vector2.right;
                Vector2 perp = new Vector2(-dir.y, dir.x);
                float sMin = float.MaxValue, sMax = float.MinValue, tSum = 0f;
                for (int v = 0; v < o.Length; v++)
                {
                    float s = Vector2.Dot(o[v], dir);
                    sMin = Mathf.Min(sMin, s);
                    sMax = Mathf.Max(sMax, s);
                    tSum += Vector2.Dot(o[v], perp);
                }
                float tMid = tSum / o.Length;
                a[i] = dir * sMin + perp * tMid;
                b[i] = dir * sMax + perp * tMid;
            }

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    // 端点相接 → 同一条走廊的相邻段，跳过
                    bool joined = false;
                    Vector2[][] ends = { new[] { a[i], b[i] }, new[] { a[j], b[j] } };
                    for (int u = 0; u < 2 && !joined; u++)
                        for (int v = 0; v < 2 && !joined; v++)
                            if (Vector2.Distance(ends[0][u], ends[1][v]) < GapSameRun) joined = true;
                    if (joined) continue;

                    // 线段最短距离（采样 12 点对 12 点足够画图用）
                    float best = float.MaxValue;
                    Vector2 pa = a[i], pb = a[j];
                    const int S = 12;
                    for (int u = 0; u <= S; u++)
                    {
                        Vector2 p = Vector2.Lerp(a[i], b[i], u / (float)S);
                        for (int v = 0; v <= S; v++)
                        {
                            Vector2 q = Vector2.Lerp(a[j], b[j], v / (float)S);
                            float d = Vector2.Distance(p, q);
                            if (d < best) { best = d; pa = p; pb = q; }
                        }
                    }
                    // 相交/路口（中心线几乎碰到）不是坏对
                    if (best < GapTouching) continue;
                    if (best < GapMinDist)
                        pairs.Add(new GapPair { A = i, B = j, Dist = best, Pa = pa, Pb = pb });
                }
            }
            pairs.Sort((p, q) => p.Dist.CompareTo(q.Dist));
            return pairs;
        }

        static string RoleName(Corridor c)
        {
            if (c.Vestibule) return "vestibule";
            if (c.Role == CorridorRole.Boundary) return "boundary";
            if (c.Role == CorridorRole.ZoneMain) return "main";
            if (c.Role == CorridorRole.ZoneSub) return "sub";
            if (c.Role == CorridorRole.LandmarkRing) return "ring";
            return c.Main ? "main?" : "sub?";
        }

        static Texture2D RenderCorridorGap(FloorPlan plan, int W, int H)
        {
            Color32[] px = new Color32[W * H];
            for (int i = 0; i < px.Length; i++) px[i] = Bg;
            float sx = W / plan.Spec.Width;
            float sy = H / plan.Spec.Height;
            FillEnvelope(px, W, H, plan, sx, sy, Floor);

            // 过渡带先铺
            for (int i = 0; i < plan.Transitions.Count; i++)
            {
                ZoneTransition t = plan.Transitions[i];
                if (t.Poly == null || t.Poly.Length < 3) continue;
                FillSpace(px, W, H, PolyGeom.BoundsOf(t.Poly), t.Poly, sx, sy, 0f, 0f, GapTransition);
            }

            // 房间统一中性灰
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room r = plan.Rooms[i];
                FillSpace(px, W, H, r.Rect, r.Outline, sx, sy, 0f, 0f, GapRoom);
            }

            // 走廊按角色上色
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                Corridor c = plan.Corridors[i];
                Color32 col = c.Vestibule ? GapVest
                    : c.Role == CorridorRole.Boundary ? GapBoundary
                    : c.Role == CorridorRole.ZoneMain ? GapMain
                    : GapSub;
                FillSpace(px, W, H, c.Rect, c.Outline, sx, sy, 0f, 0f, col);
            }

            FillRect(px, W, H, plan.Core, sx, sy, CoreCol);
            for (int i = 0; i < plan.Stairs.Count; i++) FillRect(px, W, H, plan.Stairs[i], sx, sy, StairCol);

            // 坏对：红色连杆（只画连杆与两端圆点，不写数字——2400 宽上图上读不清；明细看日志）
            List<GapPair> pairs = FindCloseCorridorPairs(plan);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int byMainSub = 0, bySubSub = 0, byBoundaryAny = 0, byTransition = 0;
            sb.AppendLine(string.Format("[CorridorGap] seed={0} corridors={1} rooms={2} closePairs(6..{3:0}m)={4}",
                plan.Spec.Seed, plan.Corridors.Count, plan.Rooms.Count, GapMinDist, pairs.Count));
            for (int i = 0; i < pairs.Count; i++)
            {
                GapPair p = pairs[i];
                Corridor ca = plan.Corridors[p.A], cb = plan.Corridors[p.B];
                string ra = RoleName(ca), rb = RoleName(cb);
                bool hasBoundary = ra == "boundary" || rb == "boundary";
                bool hasMain = ra == "main" || rb == "main";
                if (hasBoundary) byBoundaryAny++;
                else if (hasMain) byMainSub++;
                else bySubSub++;
                sb.AppendLine(string.Format("  #{0} dist={1:0.0}m  [{2}:{3}] <-> [{4}:{5}]  at ({6:0},{7:0})",
                    i + 1, p.Dist, p.A, ra, p.B, rb, p.Pa.x, p.Pa.y));
                int x0 = Mathf.RoundToInt(p.Pa.x * sx), y0 = Mathf.RoundToInt(H - p.Pa.y * sy);
                int x1 = Mathf.RoundToInt(p.Pb.x * sx), y1 = Mathf.RoundToInt(H - p.Pb.y * sy);
                DrawLineThick(px, W, H, x0, y0, x1, y1, GapBad, 3);
                DrawDisc(px, W, H, x0, y0, 9, GapBad);
                DrawDisc(px, W, H, x1, y1, 9, GapBad);
            }
            sb.AppendLine(string.Format("  summary: sub<->sub={0}  main<->sub={1}  boundary<->any={2}", bySubSub, byMainSub, byBoundaryAny));
            Debug.Log(sb.ToString());
            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.name = "SurveyCorridorGap";
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        static void DrawLineThick(Color32[] px, int W, int H, int x0, int y0, int x1, int y1, Color32 col, int th)
        {
            int steps = Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0)) + 1;
            for (int s = 0; s <= steps; s++)
            {
                float t = steps == 0 ? 0f : s / (float)steps;
                int x = Mathf.RoundToInt(Mathf.Lerp(x0, x1, t));
                int y = Mathf.RoundToInt(Mathf.Lerp(y0, y1, t));
                for (int dy = -th; dy <= th; dy++)
                    for (int dx = -th; dx <= th; dx++)
                    {
                        if (dx * dx + dy * dy > th * th) continue;
                        int xx = x + dx, yy = y + dy;
                        if (xx < 0 || yy < 0 || xx >= W || yy >= H) continue;
                        px[yy * W + xx] = col;
                    }
            }
        }

        static void DrawDisc(Color32[] px, int W, int H, int cx, int cy, int r, Color32 col)
        {
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx * dx + dy * dy > r * r) continue;
                    int xx = cx + dx, yy = cy + dy;
                    if (xx < 0 || yy < 0 || xx >= W || yy >= H) continue;
                    px[yy * W + xx] = col;
                }
        }

        // 3×5 像素数字，够画到 2400 宽的图上读
        static readonly string[] Digits =
        {
            "111101101101111", "010110010010111", "111001111100111", "111001111001111",
            "101101111001001", "111100111001111", "111100111101111", "111001010010010",
            "111101111101111", "111101111001111",
        };

        static void DrawDigit(Color32[] px, int W, int H, int cx, int cy, int value)
        {
            string s = value.ToString();
            int scale = 4;
            int w = 3 * scale, h = 5 * scale, gap = scale;
            int total = s.Length * w + (s.Length - 1) * gap;
            int ox = cx - total / 2, oy = cy - h / 2;
            Color32 fg = new Color32(255, 255, 255, 255);
            for (int k = 0; k < s.Length; k++)
            {
                string m = Digits[s[k] - '0'];
                for (int r = 0; r < 5; r++)
                    for (int c = 0; c < 3; c++)
                    {
                        if (m[r * 3 + c] != '1') continue;
                        for (int dy = 0; dy < scale; dy++)
                            for (int dx = 0; dx < scale; dx++)
                            {
                                int xx = ox + k * (w + gap) + c * scale + dx;
                                int yy = oy + r * scale + dy;
                                if (xx < 0 || yy < 0 || xx >= W || yy >= H) continue;
                                px[yy * W + xx] = fg;
                            }
                    }
            }
        }

        static Texture2D RenderPlan(FloorPlan plan, int W, int H)
        {
            return RenderPlan(plan, W, H, false);
        }

        /// <summary>
        /// drawTransitions 默认关：既有 plan-N.png / -map.png / -corridor.png 的渲染路径必须逐字节不变，
        /// 只有区域先行预览（CaptureZoneFill）才把过渡带画进来。新的 plan-N-transition.png 走 RenderTransitions。
        /// </summary>
        static Texture2D RenderPlan(FloorPlan plan, int W, int H, bool drawTransitions)
        {
            Color32[] px = new Color32[W * H];
            for (int i = 0; i < px.Length; i++) px[i] = Bg;

            float sx = W / plan.Spec.Width;
            float sy = H / plan.Spec.Height;

            // 楼板：外廓多边形
            FillEnvelope(px, W, H, plan, sx, sy, Floor);

            // 走廊先画（房间压在上面边界更干净）
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                Corridor c = plan.Corridors[i];
                Color32 col = c.Vestibule ? CorrVest : (c.Service ? CorrService : CorrMain);
                FillSpace(px, W, H, c.Rect, c.Outline, sx, sy, 0f, 0f, col);
            }

            // 区域过渡带：走廊之后、房间之前（只在预览路径出现）
            if (drawTransitions)
            {
                for (int i = 0; i < plan.Transitions.Count; i++)
                {
                    ZoneTransition t = plan.Transitions[i];
                    if (t.Poly == null || t.Poly.Length < 3) continue;
                    FillSpace(px, W, H, PolyGeom.BoundsOf(t.Poly), t.Poly, sx, sy, 0f, 0f, TransitionFill);
                }
            }

            // 核心筒 / 楼梯
            FillRect(px, W, H, plan.Core, sx, sy, CoreCol);
            for (int i = 0; i < plan.Stairs.Count; i++) FillRect(px, W, H, plan.Stairs[i], sx, sy, StairCol);

            // 房间按用途上色 + 描边
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                FillSpace(px, W, H, room.Rect, room.Outline, sx, sy, 0f, 0f, RoomColor(room.Type));
                OutlineSpace(px, W, H, room.Rect, room.Outline, sx, sy, 0f, 0f, Shade(RoomColor(room.Type), 1.5f), 1);
            }

            // 门（房间门 + 环路门 + 走廊内部开口）
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                if (room.HasDoor) Dot(px, W, H, room.Door.Center, sx, sy, DoorCol, 2);
                if (room.ExtraDoors != null)
                    for (int k = 0; k < room.ExtraDoors.Count; k++)
                        Dot(px, W, H, room.ExtraDoors[k].Center, sx, sy, DoorCol, 2);
            }
            for (int i = 0; i < plan.LoopDoors.Count; i++) Dot(px, W, H, plan.LoopDoors[i].Center, sx, sy, DoorCol, 2);
            for (int i = 0; i < plan.CorridorOpenings.Count; i++) Dot(px, W, H, plan.CorridorOpenings[i].Center, sx, sy, DoorCol, 2);

            // 出生区 / 撤离点
            for (int i = 0; i < plan.SpawnZones.Count; i++)
            {
                RectF z = plan.SpawnZones[i];
                OutlineRect(px, W, H, z, sx, sy, SpawnCol, 2);
                FillRect(px, W, H, new RectF(z.Center.x - 0.6f, z.Center.y - 0.6f, 1.2f, 1.2f), sx, sy, SpawnCol);
            }
            for (int i = 0; i < plan.Extractions.Count; i++)
            {
                ExtractionPoint e = plan.Extractions[i];
                FillRect(px, W, H, e.Rect, sx, sy, ExtractionCol);
                OutlineRect(px, W, H, e.Rect, sx, sy, new Color32(12, 40, 22, 255), 1);
            }

            // 外廓墙线最后画，压在一切上面
            DrawEnvelopeOutline(px, W, H, plan, sx, sy, Wall);

            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.name = "SurveyPlan";
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        static Color32 RoomColor(RoomType t)
        {
            switch (t)
            {
                case RoomType.Storage: return RoomStorage;
                case RoomType.Toilet: return RoomToilet;
                case RoomType.Riser: return RoomRiser;
            }
            return RoomNormal;
        }

        static Color32 Shade(Color32 c, float k)
        {
            return new Color32(
                (byte)Mathf.Min(255f, c.r * k),
                (byte)Mathf.Min(255f, c.g * k),
                (byte)Mathf.Min(255f, c.b * k), 255);
        }

        // ---------- 走廊断点特写 ----------

        /// <summary>
        /// 找一条带门斗、且旁边有服务廊的主廊，画它 ±18m 的范围，8px/m。
        /// 这是 R2 那条规则"任何直线都穿不过两道错位门"的直观证据。
        /// </summary>
        static Texture2D RenderCorridorCloseUp(FloorPlan plan, int W, int H)
        {
            Corridor host = default(Corridor);
            bool found = false;
            for (int i = 0; i < plan.Corridors.Count && !found; i++)
            {
                Corridor c = plan.Corridors[i];
                if (!c.Vestibule || c.Service) continue;
                bool near = false;
                for (int j = 0; j < plan.Corridors.Count && !near; j++)
                {
                    Corridor s = plan.Corridors[j];
                    if (!s.Service) continue;
                    if (s.Rect.Inflate(1.0f).Overlaps(c.Rect)) near = true;
                }
                if (near) { host = c; found = true; }
            }
            if (!found) return RenderPlan(plan, W, H);

            float win = 44f;
            float sx = W / win;
            float sy = H / win;
            float ox = host.Rect.Center.x - win * 0.5f;
            float oy = host.Rect.Center.y - win * 0.5f;

            Color32[] px = new Color32[W * H];
            for (int i = 0; i < px.Length; i++) px[i] = Bg;

            System.Action<RectF, Vector2[], Color32, int> space = delegate(RectF r, Vector2[] outline, Color32 col, int grow)
            {
                // 矩形（或没有 Outline）：保留原来的 grow 与裁剪口径，老图逐像素不变
                if (outline == null || outline.Length < 3 || IsRectOutline(r, outline))
                {
                    int x0 = Mathf.RoundToInt((r.X - ox) * sx) - grow;
                    int x1 = Mathf.RoundToInt((r.XMax - ox) * sx) + grow;
                    int y0 = Mathf.RoundToInt((r.Y - oy) * sy) - grow;
                    int y1 = Mathf.RoundToInt((r.YMax - oy) * sy) + grow;
                    for (int y = Mathf.Max(0, y0); y <= Mathf.Min(H - 1, y1); y++)
                        for (int x = Mathf.Max(0, x0); x <= Mathf.Min(W - 1, x1); x++)
                            px[y * W + x] = col;
                    return;
                }

                // 真多边形：包围盒内按像素中心判 Inside；grow 只对矩形生效
                RectF box = PolyGeom.BoundsOf(outline);
                int px0 = Mathf.Max(0, Mathf.RoundToInt((box.X - ox) * sx));
                int px1 = Mathf.Min(W - 1, Mathf.RoundToInt((box.XMax - ox) * sx));
                int py0 = Mathf.Max(0, Mathf.RoundToInt((box.Y - oy) * sy));
                int py1 = Mathf.Min(H - 1, Mathf.RoundToInt((box.YMax - oy) * sy));
                for (int y = py0; y <= py1; y++)
                {
                    float wy = (y + 0.5f) / sy + oy;
                    int row = y * W;
                    for (int x = px0; x <= px1; x++)
                    {
                        float wx = (x + 0.5f) / sx + ox;
                        if (PointInPoly(outline, wx, wy)) px[row + x] = col;
                    }
                }
            };

            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                if (!room.Rect.Inflate(0.1f).Overlaps(new RectF(ox, oy, win, win))) continue;
                space(room.Rect, room.Outline, Shade(RoomColor(room.Type), 0.85f), 0);
            }
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                Corridor c = plan.Corridors[i];
                if (!c.Rect.Overlaps(new RectF(ox, oy, win, win))) continue;
                space(c.Rect, c.Outline, c.Vestibule ? CorrVest : (c.Service ? CorrService : CorrMain), 0);
            }
            for (int i = 0; i < plan.CorridorOpenings.Count; i++)
            {
                Vector2 p = plan.CorridorOpenings[i].Center;
                if (p.x < ox || p.y < oy || p.x > ox + win || p.y > oy + win) continue;
                int cx = Mathf.RoundToInt((p.x - ox) * sx);
                int cy = Mathf.RoundToInt((p.y - oy) * sy);
                for (int dy = -5; dy <= 5; dy++)
                    for (int dx = -5; dx <= 5; dx++)
                    {
                        int x = cx + dx, y = cy + dy;
                        if (x < 0 || y < 0 || x >= W || y >= H) continue;
                        px[y * W + x] = DoorCol;
                    }
            }

            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.name = "SurveyCorridor";
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        // ---------- 小地图外观（游戏内 MapHud 的 MapRaster 输出） ----------

        static Texture2D RenderMapMock(FloorPlan plan, int W, int H)
        {
            Texture2D raster = EscapeFromWork.UI.MapRaster.Build(plan);
            Color32[] src = raster.GetPixels32();
            int sw = raster.width;
            int sh = raster.height;
            Color32[] px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                int syi = Mathf.Clamp(y * sh / H, 0, sh - 1);
                for (int x = 0; x < W; x++)
                {
                    int sxi = Mathf.Clamp(x * sw / W, 0, sw - 1);
                    px[y * W + x] = src[syi * sw + sxi];
                }
            }
            Object.DestroyImmediate(raster);
            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.name = "SurveyMap";
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        // ---------- 低层绘图 ----------

        /// <summary>Outline 是否就是矩形四角（与 LevelGen.FloorValidator 同口径：容差 1e-3、顺序无关）。</summary>
        static bool IsRectOutline(RectF r, Vector2[] outline)
        {
            if (outline == null || outline.Length != 4) return false;
            Vector2[] corners = PolyGeom.RectPoly(r);
            for (int i = 0; i < 4; i++)
            {
                bool hit = false;
                for (int k = 0; k < 4; k++)
                {
                    if (Mathf.Abs(outline[i].x - corners[k].x) > 1e-3f) continue;
                    if (Mathf.Abs(outline[i].y - corners[k].y) > 1e-3f) continue;
                    hit = true;
                    break;
                }
                if (!hit) return false;
            }
            return true;
        }

        /// <summary>按轮廓铺色。矩形（或没有 Outline）走原 FillRect，保证老图逐像素不变；真多边形按像素中心判 Inside。</summary>
        static void FillSpace(Color32[] px, int W, int H, RectF rect, Vector2[] outline,
                              float sx, float sy, float ox, float oy, Color32 c)
        {
            if (outline == null || outline.Length < 3 || IsRectOutline(rect, outline))
            {
                FillRect(px, W, H, rect, sx, sy, c);
                return;
            }

            // 真多边形：包围盒取整口径与 FillRect 一致（Round + 两端各含），格心判 Inside
            RectF box = PolyGeom.BoundsOf(outline);
            int x0 = Mathf.Clamp(Mathf.RoundToInt((box.X - ox) * sx), 0, W - 1);
            int x1 = Mathf.Clamp(Mathf.RoundToInt((box.XMax - ox) * sx), 0, W - 1);
            int y0 = Mathf.Clamp(Mathf.RoundToInt((box.Y - oy) * sy), 0, H - 1);
            int y1 = Mathf.Clamp(Mathf.RoundToInt((box.YMax - oy) * sy), 0, H - 1);
            for (int y = y0; y <= y1; y++)
            {
                float wy = (y + 0.5f) / sy + oy;
                int row = y * W;
                for (int x = x0; x <= x1; x++)
                {
                    float wx = (x + 0.5f) / sx + ox;
                    if (PointInPoly(outline, wx, wy)) px[row + x] = c;
                }
            }
        }

        /// <summary>按轮廓描边。矩形走原 OutlineRect；真多边形逐边采样画 2×2（同 DrawEnvelopeOutline 的步进与块大小）。</summary>
        static void OutlineSpace(Color32[] px, int W, int H, RectF rect, Vector2[] outline,
                                 float sx, float sy, float ox, float oy, Color32 c, int grow)
        {
            if (outline == null || outline.Length < 3 || IsRectOutline(rect, outline))
            {
                OutlineRect(px, W, H, rect, sx, sy, c, grow);
                return;
            }

            // grow 只对矩形有意义（老图口径），多边形按自身边线走
            for (int i = 0; i < outline.Length; i++)
            {
                Vector2 a = outline[i];
                Vector2 b = outline[(i + 1) % outline.Length];
                int steps = Mathf.CeilToInt(Vector2.Distance(a, b) * Mathf.Max(sx, sy));
                for (int s = 0; s <= steps; s++)
                {
                    Vector2 p = Vector2.Lerp(a, b, steps == 0 ? 0f : (float)s / steps);
                    int x = Mathf.Clamp(Mathf.RoundToInt((p.x - ox) * sx), 0, W - 1);
                    int y = Mathf.Clamp(Mathf.RoundToInt((p.y - oy) * sy), 0, H - 1);
                    for (int dy = 0; dy <= 1; dy++)
                        for (int dx = 0; dx <= 1; dx++)
                        {
                            int xx = Mathf.Clamp(x + dx, 0, W - 1);
                            int yy = Mathf.Clamp(y + dy, 0, H - 1);
                            px[yy * W + xx] = c;
                        }
                }
            }
        }

        static void FillRect(Color32[] px, int W, int H, RectF r, float sx, float sy, Color32 c)
        {
            int x0 = Mathf.Clamp(Mathf.RoundToInt(r.X * sx), 0, W - 1);
            int x1 = Mathf.Clamp(Mathf.RoundToInt(r.XMax * sx), 0, W - 1);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(r.Y * sy), 0, H - 1);
            int y1 = Mathf.Clamp(Mathf.RoundToInt(r.YMax * sy), 0, H - 1);
            for (int y = y0; y <= y1; y++)
            {
                int row = y * W;
                for (int x = x0; x <= x1; x++) px[row + x] = c;
            }
        }

        static void OutlineRect(Color32[] px, int W, int H, RectF r, float sx, float sy, Color32 c, int grow)
        {
            int x0 = Mathf.Clamp(Mathf.RoundToInt(r.X * sx) - grow, 0, W - 1);
            int x1 = Mathf.Clamp(Mathf.RoundToInt(r.XMax * sx) + grow, 0, W - 1);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(r.Y * sy) - grow, 0, H - 1);
            int y1 = Mathf.Clamp(Mathf.RoundToInt(r.YMax * sy) + grow, 0, H - 1);
            for (int x = x0; x <= x1; x++) { px[y0 * W + x] = c; px[y1 * W + x] = c; }
            for (int y = y0; y <= y1; y++) { px[y * W + x0] = c; px[y * W + x1] = c; }
        }

        static void Dot(Color32[] px, int W, int H, Vector2 p, float sx, float sy, Color32 c, int r)
        {
            int cx = Mathf.RoundToInt(p.x * sx);
            int cy = Mathf.RoundToInt(p.y * sy);
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (x < 0 || y < 0 || x >= W || y >= H) continue;
                    px[y * W + x] = c;
                }
        }

        static void FillEnvelope(Color32[] px, int W, int H, FloorPlan plan, float sx, float sy, Color32 c)
        {
            if (plan.Envelope == null || plan.Envelope.Outline == null) return;
            Vector2[] poly = plan.Envelope.Outline;
            for (int y = 0; y < H; y++)
            {
                float wy = (y + 0.5f) / sy;
                for (int x = 0; x < W; x++)
                {
                    float wx = (x + 0.5f) / sx;
                    if (PointInPoly(poly, wx, wy)) px[y * W + x] = c;
                }
            }
        }

        static void DrawEnvelopeOutline(Color32[] px, int W, int H, FloorPlan plan, float sx, float sy, Color32 c)
        {
            if (plan.Envelope == null || plan.Envelope.Outline == null) return;
            Vector2[] poly = plan.Envelope.Outline;
            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % poly.Length];
                int steps = Mathf.CeilToInt(Vector2.Distance(a, b) * Mathf.Max(sx, sy));
                for (int s = 0; s <= steps; s++)
                {
                    Vector2 p = Vector2.Lerp(a, b, steps == 0 ? 0f : (float)s / steps);
                    int x = Mathf.Clamp(Mathf.RoundToInt(p.x * sx), 0, W - 1);
                    int y = Mathf.Clamp(Mathf.RoundToInt(p.y * sy), 0, H - 1);
                    for (int dy = 0; dy <= 1; dy++)
                        for (int dx = 0; dx <= 1; dx++)
                        {
                            int xx = Mathf.Clamp(x + dx, 0, W - 1);
                            int yy = Mathf.Clamp(y + dy, 0, H - 1);
                            px[yy * W + xx] = c;
                        }
                }
            }
        }

        // ---------- 区域分区图（WP3b） ----------

        static readonly Color32 ZoneBoundaryFill = new Color32(235, 239, 244, 255);

        /// <summary>
        /// 分区图：压暗楼板 + 每区主题强调色（提亮 30%）60% 填充 + 区域外轮廓 2px + 边界走廊近白。
        /// 邻接细线已删除：走廊本身就在图上，再画 Start→End 只是噪点。
        /// 新文件，既有 plan-N.png / -map.png / -corridor.png 的渲染路径一个字节都没动。
        /// </summary>
        static Texture2D RenderZones(FloorPlan plan, int W, int H)
        {
            Color32[] px = new Color32[W * H];
            for (int i = 0; i < px.Length; i++) px[i] = Bg;

            float sx = W / plan.Spec.Width;
            float sy = H / plan.Spec.Height;

            Color32 baseFloor = Shade(Floor, 0.6f);
            FillEnvelope(px, W, H, plan, sx, sy, baseFloor);

            // 区域填充：主题强调色先向白色提亮 30%（深色主题在压暗底板上原本几乎分不出），
            // 再按 60% 混到楼板色（不引入 alpha 通道，直接算混合结果）。
            for (int i = 0; i < plan.ZoneRegions.Count; i++)
            {
                Zone z = plan.ZoneRegions[i];
                if (z.Pieces == null) continue;
                Color32 tint = TintAccent(z.Theme);
                Color32 fill = BlendOver(baseFloor, tint, 0.6f);
                for (int k = 0; k < z.Pieces.Count; k++)
                {
                    Vector2[] piece = z.Pieces[k];
                    FillSpace(px, W, H, PolyGeom.BoundsOf(piece), piece, sx, sy, 0f, 0f, fill);
                }
            }

            // 区域边界：只描区域外轮廓，内部共边不描（否则会把凸块接缝画成一堆碎线）。
            for (int i = 0; i < plan.ZoneRegions.Count; i++)
            {
                Zone z = plan.ZoneRegions[i];
                if (z.Pieces == null) continue;
                Color32 accent = TintAccent(z.Theme);
                for (int k = 0; k < z.Pieces.Count; k++)
                {
                    Vector2[] piece = z.Pieces[k];
                    for (int e = 0; e < piece.Length; e++)
                    {
                        Vector2 a = piece[e];
                        Vector2 b = piece[(e + 1) % piece.Length];
                        if (EdgeOnInterior(z.Pieces, k, a, b)) continue;
                        Line2(px, W, H, a, b, sx, sy, accent);
                    }
                }
            }

            // 边界走廊：近白填充（覆盖在区域色上，表示可通行的让边）
            for (int i = 0; i < plan.ZoneBoundaries.Count; i++)
            {
                Corridor c = plan.ZoneBoundaries[i];
                FillSpace(px, W, H, c.Rect, c.Outline, sx, sy, 0f, 0f, ZoneBoundaryFill);
            }

            // WP3d 过渡带：金色半透明覆盖（压在走廊之上：重叠部分归过渡带）
            for (int i = 0; i < plan.Transitions.Count; i++)
            {
                ZoneTransition t = plan.Transitions[i];
                if (t.Poly == null || t.Poly.Length < 3) continue;
                FillSpaceBlend(px, W, H, PolyGeom.BoundsOf(t.Poly), t.Poly, sx, sy, TransitionFill, 0.75f);
            }

            DrawEnvelopeOutline(px, W, H, plan, sx, sy, Wall);

            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.name = "SurveyZones";
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        /// <summary>
        /// WP3d 过渡带专图：只画楼板（压暗）+ 区域轮廓 + 过渡带（金），用来检查过渡带的分布与尺寸。
        /// </summary>
        static Texture2D RenderTransitions(FloorPlan plan, int W, int H)
        {
            Color32[] px = new Color32[W * H];
            for (int i = 0; i < px.Length; i++) px[i] = Bg;

            float sx = W / plan.Spec.Width;
            float sy = H / plan.Spec.Height;

            Color32 baseFloor = Shade(Floor, 0.6f);
            FillEnvelope(px, W, H, plan, sx, sy, baseFloor);

            // 区域轮廓：只要一条细线，能看出过渡带跨在哪条缝上。
            for (int i = 0; i < plan.ZoneRegions.Count; i++)
            {
                Zone z = plan.ZoneRegions[i];
                if (z.Pieces == null) continue;
                Color32 accent = TintAccent(z.Theme);
                for (int k = 0; k < z.Pieces.Count; k++)
                {
                    Vector2[] piece = z.Pieces[k];
                    for (int e = 0; e < piece.Length; e++)
                    {
                        Vector2 a = piece[e];
                        Vector2 b = piece[(e + 1) % piece.Length];
                        if (EdgeOnInterior(z.Pieces, k, a, b)) continue;
                        Line2(px, W, H, a, b, sx, sy, accent);
                    }
                }
            }

            for (int i = 0; i < plan.Transitions.Count; i++)
            {
                ZoneTransition t = plan.Transitions[i];
                if (t.Poly == null || t.Poly.Length < 3) continue;
                FillSpace(px, W, H, PolyGeom.BoundsOf(t.Poly), t.Poly, sx, sy, 0f, 0f, TransitionFill);
            }

            DrawEnvelopeOutline(px, W, H, plan, sx, sy, Wall);

            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.name = "SurveyTransitions";
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        /// <summary>按轮廓半透明铺色：与 FillSpace 同口径的像素中心判定，逐像素 alpha 混合。</summary>
        static void FillSpaceBlend(Color32[] px, int W, int H, RectF rect, Vector2[] outline,
                                   float sx, float sy, Color32 c, float alpha)
        {
            if (outline == null || outline.Length < 3) return;
            RectF box = PolyGeom.BoundsOf(outline);
            int x0 = Mathf.Clamp(Mathf.RoundToInt(box.X * sx), 0, W - 1);
            int x1 = Mathf.Clamp(Mathf.RoundToInt(box.XMax * sx), 0, W - 1);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(box.Y * sy), 0, H - 1);
            int y1 = Mathf.Clamp(Mathf.RoundToInt(box.YMax * sy), 0, H - 1);
            for (int y = y0; y <= y1; y++)
            {
                float wy = (y + 0.5f) / sy;
                int row = y * W;
                for (int x = x0; x <= x1; x++)
                {
                    float wx = (x + 0.5f) / sx;
                    if (!PointInPoly(outline, wx, wy)) continue;
                    px[row + x] = BlendOver(px[row + x], c, alpha);
                }
            }
        }

        /// <summary>主题强调色向白色提亮 30%，让深色主题在压暗底板上也能分辨。</summary>
        static Color32 TintAccent(FloorTheme theme)
        {
            Color32 accent = ThemeCatalog.Get(theme).Accent;
            return Color32.Lerp(accent, new Color32(255, 255, 255, 255), 0.30f);
        }

        static Color32 BlendOver(Color32 under, Color32 over, float alpha)
        {
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(under.r * (1f - alpha) + over.r * alpha), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(under.g * (1f - alpha) + over.g * alpha), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(under.b * (1f - alpha) + over.b * alpha), 0, 255),
                255);
        }

        /// <summary>这条边是否与同一区域里的另一块共边 —— 共边是区域内部接缝，不描边。</summary>
        static bool EdgeOnInterior(List<Vector2[]> pieces, int skip, Vector2 a, Vector2 b)
        {
            float edgeLen = Vector2.Distance(a, b);
            if (edgeLen < 1e-3f) return false;
            for (int i = 0; i < pieces.Count; i++)
            {
                if (i == skip) continue;
                PolyGeom.SharedEdge? shared = PolyGeom.FindSharedEdge(pieces[skip], pieces[i], 0.05f, 0.5f);
                if (!shared.HasValue) continue;
                Vector2 s, e;
                if (!PolyGeom.ColinearOverlap(a, b, shared.Value.Start, shared.Value.End, 0.1f, out s, out e)) continue;
                // 共边完整覆盖这条边才算内部接缝（T 形接头只覆盖一段时仍要描）。
                if (Vector2.Distance(s, e) >= edgeLen * 0.9f) return true;
            }
            return false;
        }

        static void Line2(Color32[] px, int W, int H, Vector2 a, Vector2 b, float sx, float sy, Color32 c)
        {
            int steps = Mathf.CeilToInt(Vector2.Distance(a, b) * Mathf.Max(sx, sy));
            for (int s = 0; s <= steps; s++)
            {
                Vector2 p = Vector2.Lerp(a, b, steps == 0 ? 0f : (float)s / steps);
                int x = Mathf.Clamp(Mathf.RoundToInt(p.x * sx), 0, W - 1);
                int y = Mathf.Clamp(Mathf.RoundToInt(p.y * sy), 0, H - 1);
                for (int dy = 0; dy <= 1; dy++)
                    for (int dx = 0; dx <= 1; dx++)
                    {
                        int xx = Mathf.Clamp(x + dx, 0, W - 1);
                        int yy = Mathf.Clamp(y + dy, 0, H - 1);
                        px[yy * W + xx] = c;
                    }
            }
        }

        static bool PointInPoly(Vector2[] poly, float x, float y)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                if ((poly[i].y > y) != (poly[j].y > y))
                {
                    float t = (y - poly[i].y) / (poly[j].y - poly[i].y);
                    if (x < poly[i].x + t * (poly[j].x - poly[i].x)) inside = !inside;
                }
            }
            return inside;
        }
    }
}
