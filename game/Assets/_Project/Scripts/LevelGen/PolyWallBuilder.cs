using System.Collections.Generic;
using UnityEngine;

namespace EscapeFromWork.LevelGen
{
    /// <summary>
    /// 多边形白盒墙体发盒器（WP4e-1）：把 plan 里每个房间/走廊的 Outline 边收成唯一墙线，
    /// 与楼板外廓共线的边交给外壳（<see cref="FloorGeometry.CollectShellBoxes"/>），其余边按门洞切段，
    /// 每段发一个可旋转的 <see cref="BoxSpec"/>。
    ///
    /// 与 <see cref="FloorGeometry.CollectWallBoxes"/> 的分工：后者只认轴对齐墙线（line/span 字典，
    /// 45° 斜墙要靠 CollectChamferBoxes 另外补），这里直接吃多边形轮廓，任意角度的边都能发一段墙。
    /// 本类是纯几何收集器：不建 GameObject、不碰 UnityEngine.Random，结果全部写进调用方的
    /// <see cref="BoxSpec"/> 列表，便于一次性 bake 与分块流式构建共用。
    ///
    /// 默认不接入 Build：由 <see cref="FloorGeometry.UsePolyWalls"/> 开关驱动（默认 false）。
    /// </summary>
    public static class PolyWallBuilder
    {
        /// <summary>最近一次 <see cref="Collect"/> 真正发出了墙盒的唯一墙边数。</summary>
        public static int LastEdges;
        /// <summary>最近一次 <see cref="Collect"/> 切出的门洞数（重叠门洞合并后）。</summary>
        public static int LastDoors;
        /// <summary>最近一次 <see cref="Collect"/> 因贴楼板外廓而跳过、交给外壳的边数。</summary>
        public static int LastSkips;

        /// <summary>短于这个长度的边不是墙，是轮廓简化留下的毛刺。</summary>
        const float MinEdgeLength = 0.2f;
        /// <summary>门中心到墙线的最大垂距：门记录就贴在墙上，超出这个距离说明不是这面墙的门。</summary>
        const float DoorLineTolerance = 0.05f;
        /// <summary>门中心沿墙方向可以略微探出边端点的余量。</summary>
        const float DoorEndTolerance = 0.05f;
        /// <summary>短于这个长度的墙段/门洞直接丢掉，避免退化盒。</summary>
        const float MinWallSegment = 0.05f;
        /// <summary>与外廓边共线且重叠达到该比例的边，视为外墙，跳过不发（外壳会发）。</summary>
        const float EnvelopeCoverage = 0.6f;
        /// <summary>判共线的垂距容差。</summary>
        const float EnvelopeTolerance = 0.06f;
        /// <summary>端点量化到 1 cm 再比较，吸收多边形裁剪带来的浮点抖动。</summary>
        const float Quantise = 100f;

        /// <summary>
        /// 同一条墙被两个相邻空间各报一次时的去重键：两端点各量化到 1 cm，再按字典序排序，
        /// 于是 (a→b) 与 (b→a) 得到同一个键。只按端点对去重——故意不做共线部分重叠的拆分，
        /// 因为生成器的轮廓共享边都是整段共享；部分重叠说明上游轮廓不重合，那是上游的 bug。
        /// </summary>
        struct EdgeKey : System.IEquatable<EdgeKey>
        {
            public int Ax, Ay, Bx, By;

            public EdgeKey(int ax, int ay, int bx, int by)
            {
                Ax = ax; Ay = ay; Bx = bx; By = by;
            }

            public bool Equals(EdgeKey other)
            {
                return Ax == other.Ax && Ay == other.Ay && Bx == other.Bx && By == other.By;
            }

            public override bool Equals(object obj)
            {
                return obj is EdgeKey && Equals((EdgeKey)obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Ax;
                    h = h * 397 + Ay;
                    h = h * 397 + Bx;
                    return h * 397 + By;
                }
            }
        }

        /// <summary>一条唯一墙边：A→B 是边的走向（同时是墙盒的局部 +X），Doors 是落在它上面的门。</summary>
        sealed class Edge
        {
            public Vector2 A;
            public Vector2 B;
            public float Length;
            public readonly List<Door> Doors = new List<Door>();
        }

        /// <summary>
        /// 收集全楼层的多边形墙盒。只追加，不清空 <paramref name="boxes"/>；统计写进
        /// <see cref="LastEdges"/> / <see cref="LastDoors"/> / <see cref="LastSkips"/>。
        /// </summary>
        public static void Collect(FloorPlan plan, List<BoxSpec> boxes)
        {
            LastEdges = 0;
            LastDoors = 0;
            LastSkips = 0;
            if (plan == null || boxes == null) return;

            // 合成 plan 可能没塞 Spec；WallBodyThickness 会读 Spec.WallInset，这里退到默认墙厚。
            float body = plan.Spec != null ? FloorGeometry.WallBodyThickness(plan) : FloorGeometry.WallThickness;

            Dictionary<EdgeKey, Edge> unique = new Dictionary<EdgeKey, Edge>();
            List<Edge> edges = new List<Edge>();

            if (plan.Rooms != null)
            {
                for (int i = 0; i < plan.Rooms.Count; i++)
                    AddRing(unique, edges, RoomOutline(plan.Rooms[i]));
            }
            if (plan.Corridors != null)
            {
                for (int i = 0; i < plan.Corridors.Count; i++)
                    AddRing(unique, edges, CorridorOutline(plan.Corridors[i]));
            }

            List<Door> doors = CollectDoors(plan);
            for (int i = 0; i < edges.Count; i++) AttachDoors(edges[i], doors);

            for (int i = 0; i < edges.Count; i++)
            {
                Edge edge = edges[i];
                if (TouchesEnvelope(plan, edge)) { LastSkips++; continue; }
                EmitEdge(edge, body, boxes);
            }
        }

        // ---------------------------------------------------------------- 空间轮廓

        /// <summary>房间以 Outline 为准（贴着外廓裁出来的可能是梯形/五边形/L 形），没有就退回包围盒。</summary>
        static Vector2[] RoomOutline(Room room)
        {
            if (room.Outline != null && room.Outline.Length >= 3) return room.Outline;
            return PolyGeom.RectPoly(room.Rect);
        }

        /// <summary>走廊同理：Outline 是权威轮廓，None/未归一化时退回矩形四角。</summary>
        static Vector2[] CorridorOutline(Corridor corridor)
        {
            if (corridor.Outline != null && corridor.Outline.Length >= 3) return corridor.Outline;
            return PolyGeom.RectPoly(corridor.Rect);
        }

        /// <summary>把一个空间的轮廓环收成边：长度不足的丢掉，端点键已存在的整条跳过。</summary>
        static void AddRing(Dictionary<EdgeKey, Edge> unique, List<Edge> edges, Vector2[] outline)
        {
            if (outline == null || outline.Length < 3) return;
            for (int i = 0; i < outline.Length; i++)
            {
                Vector2 a = outline[i];
                Vector2 b = outline[(i + 1) % outline.Length];
                float length = Vector2.Distance(a, b);
                if (length < MinEdgeLength) continue;

                EdgeKey key = KeyOf(a, b);
                if (unique.ContainsKey(key)) continue;
                Edge edge = new Edge();
                edge.A = a;
                edge.B = b;
                edge.Length = length;
                unique.Add(key, edge);
                edges.Add(edge);
            }
        }

        static EdgeKey KeyOf(Vector2 a, Vector2 b)
        {
            int ax = Mathf.RoundToInt(a.x * Quantise);
            int ay = Mathf.RoundToInt(a.y * Quantise);
            int bx = Mathf.RoundToInt(b.x * Quantise);
            int by = Mathf.RoundToInt(b.y * Quantise);
            bool flip = bx < ax || (bx == ax && by < ay);
            return flip ? new EdgeKey(bx, by, ax, ay) : new EdgeKey(ax, ay, bx, by);
        }

        // -------------------------------------------------------------------- 门

        /// <summary>本层所有门：房间主门/额外门（含套间门）+ 环路边 + 走廊内部开口。</summary>
        static List<Door> CollectDoors(FloorPlan plan)
        {
            List<Door> doors = new List<Door>();
            if (plan.Rooms != null)
            {
                for (int i = 0; i < plan.Rooms.Count; i++)
                {
                    Room room = plan.Rooms[i];
                    if (room.HasDoor) doors.Add(room.Door);
                    if (room.ExtraDoors != null) doors.AddRange(room.ExtraDoors);
                }
            }
            if (plan.LoopDoors != null) doors.AddRange(plan.LoopDoors);
            if (plan.CorridorOpenings != null) doors.AddRange(plan.CorridorOpenings);
            return doors;
        }

        /// <summary>
        /// 把落在墙线上的门挂到边上。同一条墙可能被两个空间各扫一遍，重复登记的同位置门洞
        /// （沿向位置 + 宽度都相同）只留一份，避免把一个洞切成两个叠着的洞。
        /// </summary>
        static void AttachDoors(Edge edge, List<Door> doors)
        {
            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < doors.Count; i++)
            {
                Door door = doors[i];
                if (door.Width <= 0.01f) continue;
                float s;
                if (!Project(edge, door, out s)) continue;
                int key = Mathf.RoundToInt(s * 100f) * 100000 + Mathf.RoundToInt(door.Width * 100f);
                if (!seen.Add(key)) continue;
                edge.Doors.Add(door);
            }
        }

        /// <summary>
        /// 门中心投影到墙边上：垂距 ≤ 5 cm 且沿向投影落在 [−5 cm, L+5 cm] 才算这面墙的门。
        /// 输出 <paramref name="along"/> 是夹到 [0, L] 的门洞中心位置。
        /// </summary>
        static bool Project(Edge edge, Door door, out float along)
        {
            along = 0f;
            if (edge.Length < 1e-4f) return false;
            Vector2 dir = (edge.B - edge.A) / edge.Length;
            Vector2 rel = door.Center - edge.A;
            float perpendicular = Mathf.Abs(rel.x * dir.y - rel.y * dir.x);
            if (perpendicular > DoorLineTolerance) return false;
            float t = rel.x * dir.x + rel.y * dir.y;
            if (t < -DoorEndTolerance || t > edge.Length + DoorEndTolerance) return false;
            along = Mathf.Clamp(t, 0f, edge.Length);
            return true;
        }

        /// <summary>门洞区间：按中心与宽度取 [s−w/2, s+w/2]，夹到边内，再排序合并重叠。</summary>
        static List<Vector2> GapsOf(Edge edge)
        {
            List<Vector2> gaps = new List<Vector2>(edge.Doors.Count);
            for (int i = 0; i < edge.Doors.Count; i++)
            {
                Door door = edge.Doors[i];
                float s;
                if (!Project(edge, door, out s)) continue;
                float half = door.Width * 0.5f;
                float a = Mathf.Max(0f, s - half);
                float b = Mathf.Min(edge.Length, s + half);
                if (b - a < MinWallSegment) continue;
                gaps.Add(new Vector2(a, b));
            }
            gaps.Sort(delegate (Vector2 x, Vector2 y) { return x.x.CompareTo(y.x); });

            List<Vector2> merged = new List<Vector2>(gaps.Count);
            for (int i = 0; i < gaps.Count; i++)
            {
                if (merged.Count == 0) { merged.Add(gaps[i]); continue; }
                Vector2 last = merged[merged.Count - 1];
                if (gaps[i].x <= last.y + 0.001f)
                {
                    last.y = Mathf.Max(last.y, gaps[i].y);
                    merged[merged.Count - 1] = last;
                }
                else
                {
                    merged.Add(gaps[i]);
                }
            }
            return merged;
        }

        // ------------------------------------------------------------------ 外廓

        /// <summary>
        /// 该边是不是外墙：与外廓任一条边共线且重叠 ≥60% 就跳过（外墙由 CollectShellBoxes 按外廓发，
        /// 这里再发一遍就是同一条线上叠两层）。没有外廓时用 Bounds 四条边兜底。
        /// </summary>
        static bool TouchesEnvelope(FloorPlan plan, Edge edge)
        {
            if (plan.Envelope != null && plan.Envelope.Outline != null && plan.Envelope.Outline.Length >= 3)
            {
                Vector2[] outline = plan.Envelope.Outline;
                for (int i = 0; i < outline.Length; i++)
                {
                    if (Covers(outline[i], outline[(i + 1) % outline.Length], edge)) return true;
                }
                return false;
            }

            RectF b = plan.Bounds;
            if (b.W <= 0.01f || b.H <= 0.01f) return false;
            Vector2 p0 = new Vector2(b.X, b.Y), p1 = new Vector2(b.XMax, b.Y);
            Vector2 p2 = new Vector2(b.XMax, b.YMax), p3 = new Vector2(b.X, b.YMax);
            return Covers(p0, p1, edge) || Covers(p1, p2, edge) || Covers(p2, p3, edge) || Covers(p3, p0, edge);
        }

        static bool Covers(Vector2 from, Vector2 to, Edge edge)
        {
            Vector2 s, e;
            if (!PolyGeom.ColinearOverlap(edge.A, edge.B, from, to, EnvelopeTolerance, out s, out e)) return false;
            return Vector2.Distance(s, e) >= edge.Length * EnvelopeCoverage - 1e-3f;
        }

        // ------------------------------------------------------------------ 发盒

        /// <summary>
        /// 沿一条墙边发盒：门洞把边切成若干段，每段一个整高盒，门洞上方补门楣。
        /// 盒中心落在墙线上（A + t·dir），局部 +X 沿边、局部 Z 为墙厚，yaw 用 atan2(−dz, dx)
        /// ——与 BoxSpec/AddBoxRotated 的约定一致（局部 +X 映射到 (cos yaw, −sin yaw)）。
        /// </summary>
        static void EmitEdge(Edge edge, float body, List<BoxSpec> boxes)
        {
            Vector2 dir = (edge.B - edge.A) / edge.Length;
            float yaw = Mathf.Atan2(-dir.y, dir.x);
            float ceilH = FloorGeometry.CeilingY;
            float doorH = FloorGeometry.DoorHeight;

            List<Vector2> gaps = GapsOf(edge);
            int before = boxes.Count;
            float cursor = 0f;
            for (int i = 0; i < gaps.Count; i++)
            {
                EmitSegment(edge, dir, yaw, body, cursor, gaps[i].x, boxes);

                float width = gaps[i].y - gaps[i].x;
                // 整条边都被门洞吃掉时没有门楣——否则头顶上会悬一片没有支撑的板。
                if (width > MinWallSegment && edge.Length - width > 0.02f)
                {
                    Vector2 mid = edge.A + dir * ((gaps[i].x + gaps[i].y) * 0.5f);
                    boxes.Add(new BoxSpec(new Vector3(mid.x, (doorH + ceilH) * 0.5f, mid.y),
                        new Vector3(width, ceilH - doorH, body), yaw));
                }

                cursor = Mathf.Max(cursor, gaps[i].y);
            }
            EmitSegment(edge, dir, yaw, body, cursor, edge.Length, boxes);

            if (boxes.Count > before)
            {
                LastEdges++;
                LastDoors += gaps.Count;
            }
        }

        static void EmitSegment(Edge edge, Vector2 dir, float yaw, float body, float from, float to, List<BoxSpec> boxes)
        {
            if (to - from < MinWallSegment) return;
            Vector2 mid = edge.A + dir * ((from + to) * 0.5f);
            boxes.Add(new BoxSpec(new Vector3(mid.x, FloorGeometry.CeilingY * 0.5f, mid.y),
                new Vector3(to - from, FloorGeometry.CeilingY, body), yaw));
        }
    }
}
