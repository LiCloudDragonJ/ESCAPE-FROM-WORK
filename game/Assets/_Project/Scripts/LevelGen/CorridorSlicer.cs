using System.Collections.Generic;
using UnityEngine;

namespace EscapeFromWork.LevelGen
{
    /// <summary>
    /// WP4b：多边形走廊切段 —— <see cref="CorridorBreaks"/> 的 <c>Dir</c> 版。
    ///
    /// 与老的轴对齐 <see cref="CorridorBreaks"/> 的差别：
    /// <list type="bullet">
    /// <item>沿走廊自己的 <c>Dir</c> 切，不假设走向是 X/Z 轴；</item>
    /// <item>段 / 门斗全部是世界系 CCW 多边形（<see cref="PolyGeom.OrientedRectPoly"/> 或裁出来的凸块），不再回写 <c>Rect</c> 语义；</item>
    /// <item>横墙门取侧按「站号奇偶」交替到 ±带宽×0.25，删掉老的 floor(line/3)+floor(across) 奇偶；</item>
    /// <item>只处理 <c>Role != CorridorRole.None</c> 的走廊（区域主廊 / 次廊 / 边界廊 / 地标环廊）。老的轴对齐矩形走廊
    /// （<c>Role == None</c>）一条都不动，仍归 <see cref="CorridorBreaks"/> 管。</item>
    /// </list>
    ///
    /// 门斗为什么是「两块 1.5m」而不是「一块 3m」：偏侧横墙门必须落在一道真实存在的墙上，而 3D 墙体是由每个走廊
    /// <c>Outline</c> 的边推出来的（FloorGeometry 对每块矩形的四条边默认实墙，只被门挖洞）。一整块 3m 门斗的
    /// 中部没有边 ⇒ 没有墙 ⇒ 偏侧门是个看不见的洞，长直视线从旁边一穿而过，正好违背它的目的。把门斗沿中线拆成
    /// 两块 1.5m，中线就成了两块共用的真实边，横墙门开在这道墙上。三段加起来仍是 3m 门斗。
    ///
    /// 纯新增：不接进 <see cref="FloorGenerator"/>，开关留给 4d。
    /// </summary>
    public static class CorridorSlicer
    {
        // ── 站距 / 门斗 / 门宽与 CorridorBreaks 同口径：直接引用常量，避免两份数值漂移 ──
        public const float StationSpacing = CorridorBreaks.StationSpacing;   // 28m
        public const float VestibuleLength = CorridorBreaks.VestibuleLength; // 3m
        public const float DoorWidth = CorridorBreaks.MainDoorWidth;         // 1.4m
        public const float MinPiece = CorridorBreaks.MinPiece;               // 2m（碎片下限）

        /// <summary>直段硬上限：正好一个站距，绝不允许超过。</summary>
        public const float MaxSegment = StationSpacing;
        /// <summary>尾段下限。规格 4b 禁止 &lt;6m 的碎段（比 <c>CorridorBreaks.MinTail = 2</c> 严格）。</summary>
        public const float MinTail = 6f;
        /// <summary>尾段短于这个值就并回前一段（末站后移，尾段收到 <see cref="MinTail"/>）。</summary>
        public const float MergeTailBelow = 8f;
        /// <summary>一个门斗沿中线拆成几块（= 2，见类注释：中线横墙需要一道真实的墙）。</summary>
        public const int VestibuleHalves = 2;
        /// <summary>偏侧横墙门的横向偏移 = 局部带宽 × 这个比例（规格 4b 的 ±带宽×0.25）。</summary>
        public const float SideDoorFraction = 0.25f;

        /// <summary>门洞两侧各留的墙垛，避免门贴到门斗边角。</summary>
        const float DoorMargin = 0.1f;
        /// <summary>与房间多边形真正重叠超过这么多面积（m²）才算「切进房间」；贴边 / 共边不算。</summary>
        const float RoomOverlapArea = 0.05f;

        /// <summary>逐条源走廊的诊断（测试与验收报告用，不参与生成行为）。</summary>
        public struct SliceStat
        {
            /// <summary>源走廊在调用前 <c>plan.Corridors</c> 里的下标。</summary>
            public int SourceIndex;
            public CorridorRole Role;
            /// <summary>源走廊沿 Dir 的长度。</summary>
            public float Length;
            /// <summary>站数（= 门斗组数）。</summary>
            public int Stations;
            /// <summary>这条源走廊在结果里占了几块（未切 = 1；切了 = 段数 + 站数×<see cref="VestibuleHalves"/>）。</summary>
            public int Pieces;
            public bool Sliced;
        }

        /// <summary>最近一次 <see cref="Slice"/> 的逐条统计，顺序与调用前的 <c>plan.Corridors</c> 一致。</summary>
        public static readonly List<SliceStat> LastStats = new List<SliceStat>();
        /// <summary>最近一次切开的走廊条数（= 返回值）。</summary>
        public static int LastSlicedCount;
        /// <summary>最近一次产出的门斗块数（每站 <see cref="VestibuleHalves"/> 块）。</summary>
        public static int LastVestibulePieces;
        /// <summary>最近一次产出的偏侧横墙门数。</summary>
        public static int LastSideDoors;

        // ──────────────────────────────────────────────────────────────────────
        // 入口
        // ──────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 沿 <c>Dir</c> 把区域走廊切成 ≤<see cref="MaxSegment"/> 的直段，每 28m 插 3m 门斗 + 横墙门，
        /// 每个站点再补一道偏侧横墙门（站号奇偶交替到 ±带宽×0.25）。
        /// </summary>
        /// <returns>被切开的走廊条数。同一 plan 连调两次，第二次返回 0 且不改动任何列表。</returns>
        public static int Slice(FloorPlan plan, FloorSpec spec, System.Random rng)
        {
            LastStats.Clear();
            LastSlicedCount = 0;
            LastVestibulePieces = 0;
            LastSideDoors = 0;
            if (plan == null || plan.Corridors == null || plan.Corridors.Count == 0) return 0;

            List<Corridor> src = new List<Corridor>(plan.Corridors);

            // 先探一遍：没有任何「够长、可切」的区域走廊就直接返回。
            // 幂等的一半靠这里：第二次调用所有块都 ≤28m（或本身是门斗），结构上不动 plan。
            bool any = false;
            for (int i = 0; i < src.Count; i++)
            {
                Vector2 dir;
                if (!Eligible(src[i]) || !Frame(src[i], out dir)) continue;
                float t0, t1;
                ProjectRange(src[i].Outline, dir, out t0, out t1);
                if (t1 - t0 > MaxSegment + 0.05f) { any = true; break; }
            }
            if (!any) return 0;

            // 旧下标 → 结果块下标；旧下标 → 每块沿 Dir 的 [t0,t1]（门重映射用）
            List<int>[] newIndex = new List<int>[src.Count];
            List<Vector2>[] spans = new List<Vector2>[src.Count];
            for (int i = 0; i < src.Count; i++)
            {
                newIndex[i] = new List<int>(1);
                spans[i] = new List<Vector2>(1);
            }

            List<Corridor> result = new List<Corridor>(plan.Corridors.Count + 8);
            List<Door> newDoors = new List<Door>(8);
            int sliced = 0;

            for (int i = 0; i < src.Count; i++)
            {
                Corridor c = src[i];
                Vector2 dir;
                bool hasFrame = Frame(c, out dir);
                float t0 = -1e9f, t1 = 1e9f;
                if (hasFrame) ProjectRange(c.Outline, dir, out t0, out t1);

                SliceStat stat = new SliceStat();
                stat.SourceIndex = i;
                stat.Role = c.Role;
                stat.Length = hasFrame ? t1 - t0 : 0f;
                stat.Pieces = 1;

                bool done = false;
                if (hasFrame && Eligible(c) && t1 - t0 > MaxSegment + 0.05f)
                {
                    List<Corridor> pieces;
                    List<Door> cut;
                    int stations;
                    if (TryBuild(plan, c, dir, t0, t1, out pieces, out cut, out stations))
                    {
                        for (int k = 0; k < pieces.Count; k++)
                        {
                            newIndex[i].Add(result.Count);
                            spans[i].Add(TempSpan[k]);
                            result.Add(pieces[k]);
                        }
                        newDoors.AddRange(cut);
                        stat.Sliced = true;
                        stat.Stations = stations;
                        stat.Pieces = pieces.Count;
                        sliced++;
                        LastVestibulePieces += stations * VestibuleHalves;
                        LastSideDoors += stations;
                        done = true;
                    }
                    else
                    {
                        Debug.LogWarning("[CorridorSlicer] 跳过走廊 " + i + "（" + c.Role + " " + c.Rect +
                                         "）：切段与房间相交或几何退化，保持原样。");
                    }
                }

                if (!done)
                {
                    newIndex[i].Add(result.Count);
                    spans[i].Add(new Vector2(t0, t1));
                    result.Add(c);
                }
                LastStats.Add(stat);
            }

            plan.Corridors.Clear();
            plan.Corridors.AddRange(result);
            // 先重映射既有门，再追加新门（新门的 Corridor 已经是 -1，不需要映射）
            RemapDoors(plan, src, newIndex, spans);
            plan.CorridorOpenings.AddRange(newDoors);

            LastSlicedCount = sliced;
            return sliced;
        }

        // ──────────────────────────────────────────────────────────────────────
        // 能不能切
        // ──────────────────────────────────────────────────────────────────────

        /// <summary>只切「区域走廊」：老式轴对齐走廊（Role == None）与已生成的门斗不碰。</summary>
        static bool Eligible(Corridor c)
        {
            if (c.Role == CorridorRole.None) return false;  // 老走廊：仍归 CorridorBreaks
            if (c.Vestibule) return false;                  // 已经是门斗（幂等：第二次调用不再切）
            if (c.Hall || c.Service) return false;          // 大厅 / 服务廊不是区域走廊
            if (c.Outline == null || c.Outline.Length < 3) return false;
            return true;
        }

        /// <summary>取走廊沿轴（单位向量）。Dir 缺失/退化则不可切。</summary>
        static bool Frame(Corridor c, out Vector2 dir)
        {
            dir = c.Dir;
            if (dir.sqrMagnitude < 0.25f) return false;
            dir = dir.normalized;
            return true;
        }

        // ──────────────────────────────────────────────────────────────────────
        // 切段主流程
        // ──────────────────────────────────────────────────────────────────────

        // 最近一次 TryBuild 里每块的 along 区间（与 pieces 平行；静态因为要跟着 out 参数一起出来，
        // 只有一个线程在跑生成，够用且避免了临时元组分配）
        static readonly List<Vector2> TempSpan = new List<Vector2>(16);

        /// <summary>把一条区域走廊切成段 + 门斗块 + 三道横墙门/站。任何一块切到房间里就整条放弃。</summary>
        static bool TryBuild(FloorPlan plan, Corridor src, Vector2 dir, float t0, float t1,
            out List<Corridor> pieces, out List<Door> doors, out int stations)
        {
            pieces = new List<Corridor>(8);
            doors = new List<Door>(8);
            stations = 0;
            TempSpan.Clear();

            Vector2 perp = new Vector2(-dir.y, dir.x);
            Vector2[] outline = EnsureCcw(src.Outline);
            float half = VestibuleLength * 0.5f;

            // ── 站位：与 CorridorBreaks 同构（段首 +28m 起，每个站距一站），但尾段守 6m 下限 ──
            List<float> stationList = new List<float>(4);
            for (float s = t0 + StationSpacing; t1 - (s + half) > MinTail; s += StationSpacing)
                stationList.Add(s);
            if (stationList.Count == 0)
            {
                // 28m < L ≤ 35.5m：+28m 处放站会让尾段不足 6m，把唯一的站后移到「尾段 = MinTail」
                stationList.Add(t1 - MinTail - half);
            }
            else
            {
                float last = stationList[stationList.Count - 1];
                float tail = t1 - (last + half);
                if (tail > StationSpacing)
                {
                    // 尾段自己就超 28m：再补一站（前一段因站距 28 仍 ≤28m）
                    stationList.Add(t1 - MinTail - half);
                }
                else if (tail < MergeTailBelow)
                {
                    // 尾段 <8m：并回前一段 —— 末站后移，尾段收到 6m，多出来的长度给前一段
                    stationList[stationList.Count - 1] = t1 - MinTail - half;
                }
            }
            stations = stationList.Count;

            float prev = t0;
            for (int k = 0; k < stationList.Count; k++)
            {
                float s = stationList[k];
                float a = s - half;
                float b = s + half;

                if (a - prev > 0.05f && !AddPiece(plan, outline, dir, perp, src, prev, a, false, pieces))
                    return false;
                // 门斗 = 两块 1.5m，中线 s 是一道真实的横墙
                if (!AddPiece(plan, outline, dir, perp, src, a, s, true, pieces)) return false;
                if (!AddPiece(plan, outline, dir, perp, src, s, b, true, pieces)) return false;

                Vector2 midA, midB, midS;
                float wA, wB, wS;
                if (!Face(outline, dir, perp, a, out midA, out wA) ||
                    !Face(outline, dir, perp, b, out midB, out wB) ||
                    !Face(outline, dir, perp, s, out midS, out wS))
                {
                    Debug.LogWarning("[CorridorSlicer] 端面求交失败（站 " + k + "，走廊 " + src.Rect + "），跳过该走廊。");
                    return false;
                }

                // 门斗两端的横墙门：居中
                doors.Add(MakeDoor(midA, dir, DoorAt(wA)));
                doors.Add(MakeDoor(midB, dir, DoorAt(wB)));

                // 站上的偏侧横墙门：站号奇偶交替（第 1 站在 +perp 侧），横向偏移 ±带宽×0.25
                float side = (k % 2 == 0) ? 1f : -1f;
                float doorW = DoorAt(wS);
                float maxOff = wS * 0.5f - doorW * 0.5f - DoorMargin;
                float off = Mathf.Min(wS * SideDoorFraction, Mathf.Max(0.05f, maxOff));
                doors.Add(MakeDoor(midS + perp * (off * side), dir, doorW));

                prev = b;
            }

            if (t1 - prev > 0.05f && !AddPiece(plan, outline, dir, perp, src, prev, t1, false, pieces))
                return false;

            return pieces.Count > 0;
        }

        /// <summary>把源多边形沿 [t0,t1] 裁一块出来，做校验后加进 pieces。</summary>
        static bool AddPiece(FloorPlan plan, Vector2[] outline, Vector2 dir, Vector2 perp, Corridor src,
            float t0, float t1, bool vestibule, List<Corridor> pieces)
        {
            if (t1 - t0 < 0.05f) return true; // 退化薄片：直接跳过（不产生 0 长度块）

            Vector2 lo = dir * t0;
            Vector2 hi = dir * t1;
            Vector2[] poly = PolyGeom.ClipHalfPlane(outline, lo, lo - perp);   // 保留 along ≥ t0
            if (poly == null || poly.Length < 3) return false;
            poly = PolyGeom.ClipHalfPlane(poly, hi, hi + perp);                // 保留 along ≤ t1
            if (poly == null || poly.Length < 3) return false;
            if (!PolyGeom.IsCcw(poly)) poly = Reverse(poly);

            float area = PolyGeom.Area(poly);
            if (area <= 0.02f) return false;
            // ② 不许切进房间：宁可整条不动，也不要在房间内部切断
            if (HitsRoom(plan, poly)) return false;

            Corridor c = new Corridor();
            c.Outline = poly;
            c.Dir = dir;
            c.Yaw = Mathf.Atan2(dir.y, dir.x);
            c.Length = t1 - t0;
            c.Width = Extent(poly, perp);
            c.Rect = PolyGeom.BoundsOf(poly);
            c.Vertical = Mathf.Abs(dir.x) < 0.5f;
            c.Main = src.Main;
            c.Service = src.Service;
            c.Vestibule = vestibule;
            c.Hall = false;
            c.Role = src.Role;

            pieces.Add(c);
            TempSpan.Add(new Vector2(t0, t1));
            return true;
        }

        // ──────────────────────────────────────────────────────────────────────
        // 几何小工具
        // ──────────────────────────────────────────────────────────────────────

        /// <summary>垂直于 Dir 的横墙所在平面：返回该平面上走廊截面的中点与带宽。</summary>
        static bool Face(Vector2[] poly, Vector2 dir, Vector2 perp, float t, out Vector2 mid, out float width)
        {
            float lo = float.MaxValue;
            float hi = float.MinValue;
            int hits = 0;
            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 p = poly[i];
                Vector2 q = poly[(i + 1) % poly.Length];
                float dp = Vector2.Dot(p, dir) - t;
                float dq = Vector2.Dot(q, dir) - t;
                if (Mathf.Abs(dp) <= 1e-4f)
                {
                    float a = Vector2.Dot(p, perp);
                    if (a < lo) lo = a;
                    if (a > hi) hi = a;
                    hits++;
                }
                if (Mathf.Abs(dq) <= 1e-4f)
                {
                    float a = Vector2.Dot(q, perp);
                    if (a < lo) lo = a;
                    if (a > hi) hi = a;
                    hits++;
                }
                if ((dp < -1e-4f && dq > 1e-4f) || (dp > 1e-4f && dq < -1e-4f))
                {
                    Vector2 x = p + (q - p) * (dp / (dp - dq));
                    float a = Vector2.Dot(x, perp);
                    if (a < lo) lo = a;
                    if (a > hi) hi = a;
                    hits++;
                }
            }
            mid = dir * t;
            width = 0f;
            if (hits < 2 || hi - lo < 0.1f) return false;
            width = hi - lo;
            mid = dir * t + perp * ((lo + hi) * 0.5f);
            return true;
        }

        static void ProjectRange(Vector2[] poly, Vector2 axis, out float lo, out float hi)
        {
            lo = float.MaxValue;
            hi = float.MinValue;
            if (poly != null)
            {
                for (int i = 0; i < poly.Length; i++)
                {
                    float v = Vector2.Dot(poly[i], axis);
                    if (v < lo) lo = v;
                    if (v > hi) hi = v;
                }
            }
            if (lo > hi) { lo = 0f; hi = 0f; }
        }

        static float Extent(Vector2[] poly, Vector2 axis)
        {
            float lo, hi;
            ProjectRange(poly, axis, out lo, out hi);
            return hi - lo;
        }

        static Vector2[] EnsureCcw(Vector2[] poly)
        {
            if (poly == null) return new Vector2[0];
            return PolyGeom.IsCcw(poly) ? poly : Reverse(poly);
        }

        static Vector2[] Reverse(Vector2[] poly)
        {
            Vector2[] r = new Vector2[poly.Length];
            for (int i = 0; i < poly.Length; i++) r[i] = poly[poly.Length - 1 - i];
            return r;
        }

        /// <summary>③ 不许切进房间：块与任何房间多边形有实质重叠就算命中。</summary>
        static bool HitsRoom(FloorPlan plan, Vector2[] poly)
        {
            if (plan.Rooms == null || plan.Rooms.Count == 0) return false;
            RectF box = PolyGeom.BoundsOf(poly);
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                if (room.Outline == null || room.Outline.Length < 3) continue;
                if (!box.Overlaps(room.Rect)) continue;

                Vector2[] hit = PolyGeom.IntersectConvex(poly, room.Outline);
                if (hit != null && hit.Length >= 3 && PolyGeom.Area(hit) > RoomOverlapArea) return true;
                // 非凸房间的 IntersectConvex 不保真，用顶点包含兜底
                for (int v = 0; v < poly.Length; v++)
                    if (PolyGeom.Contains(room.Outline, poly[v])) return true;
                for (int v = 0; v < room.Outline.Length; v++)
                    if (PolyGeom.Contains(poly, room.Outline[v])) return true;
            }
            return false;
        }

        // ──────────────────────────────────────────────────────────────────────
        // 门
        // ──────────────────────────────────────────────────────────────────────

        /// <summary>横墙门宽：主廊 1.4m，窄廊按带宽收窄（留 0.3m 墙垛）。</summary>
        static float DoorAt(float band)
        {
            return Mathf.Min(DoorWidth, Mathf.Max(0.6f, band - 0.6f));
        }

        static Door MakeDoor(Vector2 center, Vector2 normal, float width)
        {
            Door d = new Door();
            d.Center = center;
            d.Width = width;
            d.Corridor = -1;
            d.OtherRoom = -1;
            d.Normal = normal;
            d.Side = NearestSide(normal);
            return d;
        }

        /// <summary>门所在墙的最近轴向（FloorGeometry 目前只切轴对齐墙，所以 Side 只能取最近轴）。</summary>
        static DoorSide NearestSide(Vector2 n)
        {
            if (Mathf.Abs(n.x) >= Mathf.Abs(n.y)) return n.x >= 0f ? DoorSide.East : DoorSide.West;
            return n.y >= 0f ? DoorSide.North : DoorSide.South;
        }

        // ──────────────────────────────────────────────────────────────────────
        // 旧门重映射（段的索引变了，Room.Door / LoopDoors / CorridorOpenings 里的 Corridor 要跟着走）
        // ──────────────────────────────────────────────────────────────────────

        static void RemapDoors(FloorPlan plan, List<Corridor> src, List<int>[] newIndex, List<Vector2>[] spans)
        {
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                if (room.HasDoor) room.Door = RemapDoor(room.Door, src, newIndex, spans);
                if (room.ExtraDoors != null)
                {
                    for (int k = 0; k < room.ExtraDoors.Count; k++)
                        room.ExtraDoors[k] = RemapDoor(room.ExtraDoors[k], src, newIndex, spans);
                }
                if (room.CorridorIndex >= 0 && room.CorridorIndex < src.Count)
                {
                    Vector2 probe = room.HasDoor ? room.Door.Center : room.Rect.Center;
                    room.CorridorIndex = PickIndex(room.CorridorIndex, probe, src, newIndex, spans);
                    room.DoorToCorridor = room.HasDoor && room.CorridorIndex >= 0;
                }
                plan.Rooms[i] = room;
            }
            for (int i = 0; i < plan.LoopDoors.Count; i++)
                plan.LoopDoors[i] = RemapDoor(plan.LoopDoors[i], src, newIndex, spans);
            for (int i = 0; i < plan.CorridorOpenings.Count; i++)
                plan.CorridorOpenings[i] = RemapDoor(plan.CorridorOpenings[i], src, newIndex, spans);
        }

        static Door RemapDoor(Door d, List<Corridor> src, List<int>[] newIndex, List<Vector2>[] spans)
        {
            if (d.Corridor < 0 || d.Corridor >= src.Count) return d;
            d.Corridor = PickIndex(d.Corridor, d.Center, src, newIndex, spans);
            return d;
        }

        /// <summary>旧走廊下标 + 一个点 → 落在哪一块的新下标（多块取沿向最近的一块）。</summary>
        static int PickIndex(int oldIndex, Vector2 point, List<Corridor> src, List<int>[] newIndex, List<Vector2>[] spans)
        {
            List<int> idx = newIndex[oldIndex];
            if (idx.Count == 0) return -1;
            if (idx.Count == 1) return idx[0];
            Vector2 dir = src[oldIndex].Dir.sqrMagnitude > 0.25f ? src[oldIndex].Dir.normalized : Vector2.right;
            float along = Vector2.Dot(point, dir);
            int best = 0;
            float bestD = float.MaxValue;
            for (int k = 0; k < idx.Count; k++)
            {
                Vector2 sp = spans[oldIndex][k];
                float d = along < sp.x ? sp.x - along : (along > sp.y ? along - sp.y : 0f);
                if (d < bestD) { bestD = d; best = k; }
            }
            return idx[best];
        }
    }
}
