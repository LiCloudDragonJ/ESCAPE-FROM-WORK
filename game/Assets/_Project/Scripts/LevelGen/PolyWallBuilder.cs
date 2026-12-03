using System.Collections.Generic;
using UnityEngine;

namespace EscapeFromWork.LevelGen
{
    /// <summary>
    /// 多边形白盒墙体发盒器（WP4e-3：墙网重建）。
    ///
    /// 输入墙网来自每个空间的轮廓环（<see cref="Room.Outline"/> / <see cref="Corridor.Outline"/>，
    /// 缺失时退回 <see cref="RectF"/>）。算法分四步：
    ///
    /// 1) 共线聚类：所有边按方向角与法向偏移做容差贪心聚类，只有
    ///    垂距 ≤ <see cref="MergePerpendicular"/>、|cross| ≤ <see cref="MergeParallel"/>、
    ///    切向重叠 ≥ <see cref="MergeOverlap"/> 的边才并进同一面墙；聚类后再做若干轮
    ///    <see cref="MergePass"/> 收口（贪心阶段用首成员方向比较，可能与加权中线对不齐）。
    ///    一面物理墙因此只得到一个 <see cref="WallSegment"/>，位置取各成员边的长度加权中线 ——
    ///    两侧内缩量不同、端点差几厘米，也不会再各发一片平行的墙。合并后按切向区间并集发射，
    ///    不允许总长变长。
    ///
    /// 2) 楼板外廓：与 <see cref="FloorPlan.Envelope"/>（缺失时用 <see cref="FloorPlan.Bounds"/>）
    ///    共线重叠 ≥ 60% 的墙段整段跳过，交给 <c>CollectShellBoxes</c> 的外壳；只被盖住一部分的
    ///    把盖住的那截剪掉，避免和外墙壳叠一层。
    ///
    /// 3) 门洞一次切：同一面墙上的所有门（<see cref="Room.Door"/>、<see cref="Room.ExtraDoors"/>、
    ///    <see cref="FloorPlan.LoopDoors"/>、<see cref="FloorPlan.CorridorOpenings"/>）投影到墙的
    ///    切向坐标后排序、合并重叠，一次切完；每个门洞只发一块门楣（洞口上沿 2.10 m 到层高），
    ///    不会每个门各发一段门楣再叠。
    ///
    /// 4) keep-out：<see cref="FloorPlan.Stairs"/> / <see cref="FloorPlan.Core"/> 与墙带的多边形
    ///    交面积 &gt; 0.05 ㎡ 的切向区间整高墙剪掉（楼梯自己会发壳）；门楣不受 keep-out 影响，
    ///    楼梯口因此只留门洞那一小块。
    ///
    /// 纯几何实现：只用 <see cref="Vector2"/> / <see cref="Vector3"/> / <see cref="Mathf"/> /
    /// <see cref="PolyGeom"/>，不创建任何 Unity 对象，也不消耗随机数。
    /// </summary>
    public static class PolyWallBuilder
    {
        /// <summary>合并后真正发出过整高盒的连续墙段数（一面墙 = 一条共线聚类里的一段连续区间）。</summary>
        public static int LastEdges;
        /// <summary>切出的门洞数（相邻/重叠的门合并成一个洞之后计数，与门楣数相等）。</summary>
        public static int LastDoors;
        /// <summary>整段被楼板外廓吃掉、交给外壳的墙段数。</summary>
        public static int LastSkips;

        /// <summary>短于这个长度的轮廓边直接丢掉（量化噪声）。</summary>
        const float MinEdgeLength = 0.2f;
        /// <summary>两条边并成一面墙允许的法向距离；墙厚 0.4 m 正好能同时盖住两条线。</summary>
        const float MergePerpendicular = 0.30f;
        /// <summary>两条边方向平行度：|cross| 上限。</summary>
        const float MergeParallel = 0.01f;
        /// <summary>两条边并成一面墙所需的切向重叠。</summary>
        const float MergeOverlap = 0.30f;
        /// <summary>门心到墙线的垂距上限。要盖住"两侧内缩不同、墙线落在中线"的情形。</summary>
        const float DoorLineTolerance = 0.35f;
        /// <summary>门心沿墙方向的投影允许探出墙段两端的距离。</summary>
        const float DoorEndTolerance = 0.05f;
        /// <summary>短于这个长度的墙段/门洞不发。</summary>
        const float MinWallSegment = 0.05f;
        /// <summary>墙段被楼板外廓盖住多少比例就整段交给外壳。</summary>
        const float EnvelopeCoverageRatio = 0.6f;
        /// <summary>与楼板外廓"共线"的容差。</summary>
        const float EnvelopeTolerance = 0.06f;
        /// <summary>与楼梯/核心筒的交面积超过这个值就不发墙。</summary>
        const float KeepOutArea = 0.05f;
        /// <summary>端点/切向坐标的量化倍数（1 cm）。</summary>
        const float Quantise = 100f;

        /// <summary>一条空间轮廓边（方向已规范化到 [0, π)）。S0/S1/Offset 是聚类时的临时投影。</summary>
        sealed class RawEdge
        {
            public Vector2 A;
            public Vector2 B;
            public float Length;
            public Vector2 Dir;
            public float Offset;
            public float S0;
            public float S1;
        }

        /// <summary>一面物理墙：方向相近、法向相近、切向重叠的一组边。</summary>
        sealed class WallSegment
        {
            public Vector2 Origin;
            public Vector2 Dir;
            public Vector2 Normal;
            /// <summary>成员边的长度加权中线（共享边因此落在两侧轮廓之间）。</summary>
            public float Offset;
            public float Weight;
            public float OffsetSum;
            public readonly List<RawEdge> Members = new List<RawEdge>();
            /// <summary>成员边的切向区间（未合并）。</summary>
            public readonly List<Vector2> Spans = new List<Vector2>();

            public void Add(RawEdge edge)
            {
                Members.Add(edge);
                Spans.Add(new Vector2(edge.S0, edge.S1));
                OffsetSum += edge.Offset * edge.Length;
                Weight += edge.Length;
                if (Weight > 1e-4f) Offset = OffsetSum / Weight;
            }
        }

        // ------------------------------------------------------------------ 入口

        /// <summary>
        /// 收集整层的多边形墙体盒。可重复调用；<see cref="LastEdges"/> / <see cref="LastDoors"/> /
        /// <see cref="LastSkips"/> 每次调用都会重算。
        /// </summary>
        public static void Collect(FloorPlan plan, List<BoxSpec> boxes)
        {
            LastEdges = 0;
            LastDoors = 0;
            LastSkips = 0;
            if (plan == null || boxes == null) return;

            float body = plan.Spec != null
                ? FloorGeometry.WallBodyThickness(plan)
                : FloorGeometry.WallThickness;

            List<RawEdge> edges = new List<RawEdge>();
            if (plan.Rooms != null)
            {
                for (int i = 0; i < plan.Rooms.Count; i++)
                {
                    Room room = plan.Rooms[i];
                    AddRing(room.Outline, room.Rect, edges);
                }
            }
            if (plan.Corridors != null)
            {
                // 区域口径的边界走廊在 FloorGenerator / ZonePlanBuilder 里已经并进 plan.Corridors，
                // 这里不再单独读 ZoneBoundaries，否则同一条走廊会被算两遍。
                for (int i = 0; i < plan.Corridors.Count; i++)
                {
                    Corridor corridor = plan.Corridors[i];
                    AddRing(corridor.Outline, corridor.Rect, edges);
                }
            }
            if (edges.Count == 0) return;

            List<Door> doors = CollectDoors(plan);
            List<WallSegment> walls = BuildClusters(edges);
            for (int i = 0; i < walls.Count; i++) EmitWall(plan, walls[i], doors, body, boxes);
        }

        // -------------------------------------------------------------- 边的收集

        static void AddRing(Vector2[] outline, RectF fallback, List<RawEdge> edges)
        {
            Vector2[] ring = outline != null && outline.Length >= 3 ? outline : PolyGeom.RectPoly(fallback);
            if (ring == null || ring.Length < 3) return;

            for (int i = 0; i < ring.Length; i++)
            {
                Vector2 a = ring[i];
                Vector2 b = ring[(i + 1) % ring.Length];
                Vector2 delta = b - a;
                float length = delta.magnitude;
                if (length < MinEdgeLength || float.IsNaN(length) || float.IsInfinity(length)) continue;

                Vector2 dir = Canonical(delta / length);

                RawEdge edge = new RawEdge();
                edge.A = a;
                edge.B = b;
                edge.Length = length;
                edge.Dir = dir;
                // Offset / S0 / S1 在 BuildClusters 里按所属墙的参考系算。
                edges.Add(edge);
            }
        }

        /// <summary>把方向翻到上半圈，让角度落在 [0, π)：同一条直线的两个朝向得到同一个方向。</summary>
        static Vector2 Canonical(Vector2 dir)
        {
            if (dir.y < -1e-6f) return -dir;
            if (Mathf.Abs(dir.y) <= 1e-6f && dir.x < 0f) return -dir;
            return dir;
        }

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

        // ------------------------------------------------------------ 共线聚类

        /// <summary>
        /// 共线聚类：不按方向硬分桶（0.5° 分桶会把差 0.25°–0.57° 的近共线边拆到相邻桶，
        /// 同一条线上于是出现两片几乎重合的墙、门被各切一次），改成逐边与已有墙比较三条容差。
        /// </summary>
        static List<WallSegment> BuildClusters(List<RawEdge> edges)
        {
            List<WallSegment> walls = new List<WallSegment>();

            for (int i = 0; i < edges.Count; i++)
            {
                RawEdge edge = edges[i];
                WallSegment target = null;

                for (int w = 0; w < walls.Count; w++)
                {
                    WallSegment wall = walls[w];
                    float cross = Mathf.Abs(edge.Dir.x * wall.Dir.y - edge.Dir.y * wall.Dir.x);
                    if (cross > MergeParallel) continue;

                    Vector2 mid = (edge.A + edge.B) * 0.5f;
                    if (Mathf.Abs(Vector2.Dot(mid - wall.Origin, wall.Normal) - wall.Offset) > MergePerpendicular) continue;

                    float s0 = Vector2.Dot(edge.A - wall.Origin, wall.Dir);
                    float s1 = Vector2.Dot(edge.B - wall.Origin, wall.Dir);
                    if (s0 > s1)
                    {
                        float swap = s0;
                        s0 = s1;
                        s1 = swap;
                    }
                    if (!Overlaps(wall.Spans, s0, s1, MergeOverlap)) continue;

                    edge.Offset = Vector2.Dot(mid - wall.Origin, wall.Normal);
                    edge.S0 = s0;
                    edge.S1 = s1;
                    target = wall;
                    break;
                }

                if (target == null)
                {
                    // 新墙以这条边的中点为原点、边方向为墙方向，法向偏移 0。
                    target = new WallSegment();
                    target.Origin = (edge.A + edge.B) * 0.5f;
                    target.Dir = edge.Dir;
                    target.Normal = new Vector2(-edge.Dir.y, edge.Dir.x);
                    target.Offset = 0f;
                    edge.Offset = 0f;
                    edge.S0 = -edge.Length * 0.5f;
                    edge.S1 = edge.Length * 0.5f;
                    walls.Add(target);
                }

                target.Add(edge);
            }

            // 第二遍收口：贪心阶段拿"首成员方向"比较，可能漏掉与加权中线才对得齐的墙。
            for (int pass = 0; pass < 4; pass++)
            {
                int before = walls.Count;
                walls = MergePass(walls);
                if (walls.Count == before) break;
            }

            // 定稿：方向取成员边长度加权平均，再按定稿的框架重算偏移与切向区间。
            for (int w = 0; w < walls.Count; w++) Finalise(walls[w]);
            return walls;
        }

        /// <summary>把已经是同一面墙的两片合并（线距 ≤ 0.30、切向重叠 ≥ 0.30、方向 |cross| ≤ 0.01）。</summary>
        static List<WallSegment> MergePass(List<WallSegment> walls)
        {
            bool[] dead = new bool[walls.Count];
            for (int i = 0; i < walls.Count; i++)
            {
                if (dead[i]) continue;
                WallSegment target = walls[i];
                for (int j = i + 1; j < walls.Count; j++)
                {
                    if (dead[j]) continue;
                    if (!CanMerge(target, walls[j])) continue;

                    for (int m = 0; m < walls[j].Members.Count; m++) target.Members.Add(walls[j].Members[m]);
                    Rebuild(target);
                    dead[j] = true;
                }
            }

            List<WallSegment> result = new List<WallSegment>(walls.Count);
            for (int i = 0; i < walls.Count; i++)
            {
                if (!dead[i]) result.Add(walls[i]);
            }
            return result;
        }

        static bool CanMerge(WallSegment a, WallSegment b)
        {
            float cross = Mathf.Abs(a.Dir.x * b.Dir.y - a.Dir.y * b.Dir.x);
            if (cross > MergeParallel) return false;

            Vector2 pa = PointAt(a, 0f);
            Vector2 pb = PointAt(b, 0f);
            if (Mathf.Abs(Vector2.Dot(pb - pa, a.Normal)) > MergePerpendicular) return false;

            float shift = Vector2.Dot(pb - pa, a.Dir);
            List<Vector2> spansA = Union(a.Spans);
            List<Vector2> spansB = Union(b.Spans);
            for (int i = 0; i < spansA.Count; i++)
            {
                for (int j = 0; j < spansB.Count; j++)
                {
                    float lo = Mathf.Max(spansA[i].x, spansB[j].x + shift);
                    float hi = Mathf.Min(spansA[i].y, spansB[j].y + shift);
                    if (hi - lo >= MergeOverlap) return true;
                }
            }
            return false;
        }

        /// <summary>按当前框架（Origin/Dir/Normal）重算成员边的切向区间与加权中线。</summary>
        static void Rebuild(WallSegment wall)
        {
            wall.Spans.Clear();
            wall.OffsetSum = 0f;
            wall.Weight = 0f;
            for (int i = 0; i < wall.Members.Count; i++)
            {
                RawEdge member = wall.Members[i];
                float s0 = Vector2.Dot(member.A - wall.Origin, wall.Dir);
                float s1 = Vector2.Dot(member.B - wall.Origin, wall.Dir);
                if (s0 > s1)
                {
                    float swap = s0;
                    s0 = s1;
                    s1 = swap;
                }
                wall.Spans.Add(new Vector2(s0, s1));

                float offset = Vector2.Dot((member.A + member.B) * 0.5f - wall.Origin, wall.Normal);
                wall.OffsetSum += offset * member.Length;
                wall.Weight += member.Length;
            }
            wall.Offset = wall.Weight > 1e-4f ? wall.OffsetSum / wall.Weight : 0f;
        }

        /// <summary>定稿一面墙：方向取成员边长度加权平均，再按定稿框架重算偏移与切向区间。</summary>
        static void Finalise(WallSegment wall)
        {
            Vector2 dirSum = Vector2.zero;
            for (int i = 0; i < wall.Members.Count; i++)
            {
                RawEdge member = wall.Members[i];
                dirSum += member.Dir * member.Length;
            }
            if (dirSum.sqrMagnitude > 1e-8f) wall.Dir = dirSum.normalized;
            wall.Normal = new Vector2(-wall.Dir.y, wall.Dir.x);
            Rebuild(wall);
        }

        static bool Overlaps(List<Vector2> spans, float lo, float hi, float minOverlap)
        {
            for (int i = 0; i < spans.Count; i++)
            {
                float a = Mathf.Max(spans[i].x, lo);
                float b = Mathf.Min(spans[i].y, hi);
                if (b - a >= minOverlap) return true;
            }
            return false;
        }

        // ------------------------------------------------------------ 发一面墙

        static void EmitWall(FloorPlan plan, WallSegment wall, List<Door> doors, float body, List<BoxSpec> boxes)
        {
            float ceilH = FloorGeometry.CeilingY;
            float doorH = FloorGeometry.DoorHeight;
            float yaw = Mathf.Atan2(-wall.Dir.y, wall.Dir.x);

            List<Vector2> spans = Union(wall.Spans);
            List<Vector2> matched = MatchedDoors(wall, doors);

            for (int i = 0; i < spans.Count; i++)
            {
                float lo = spans[i].x;
                float hi = spans[i].y;
                if (hi - lo < MinWallSegment) continue;

                List<Vector2> covered = EnvelopeCoverage(plan, wall, lo, hi);
                if (TotalLength(covered) >= EnvelopeCoverageRatio * (hi - lo) - 1e-3f)
                {
                    LastSkips++;
                    continue;
                }

                List<Vector2> baseSpan = new List<Vector2>(1);
                baseSpan.Add(new Vector2(lo, hi));
                List<Vector2> pieces = covered.Count > 0 ? Subtract(baseSpan, covered) : baseSpan;

                for (int p = 0; p < pieces.Count; p++)
                {
                    float start = pieces[p].x;
                    float end = pieces[p].y;
                    if (end - start < MinWallSegment) continue;

                    List<Vector2> openings = OpeningsOn(matched, start, end);
                    List<Vector2> keepOut = KeepOutOn(plan, wall, body, start, end);

                    List<Vector2> solid = Subtract(new List<Vector2>(1) { new Vector2(start, end) }, openings);
                    solid = Subtract(solid, keepOut);

                    int before = boxes.Count;
                    for (int s = 0; s < solid.Count; s++)
                        EmitSegment(wall, solid[s].x, solid[s].y, body, yaw, boxes);
                    if (boxes.Count > before) LastEdges++;

                    LastDoors += openings.Count;
                    for (int g = 0; g < openings.Count; g++)
                        EmitLintel(wall, openings[g].x, openings[g].y, body, doorH, ceilH, yaw, boxes);
                }
            }
        }

        /// <summary>
        /// 把落在本墙线上的门投影到切向坐标。垂距用 <see cref="DoorLineTolerance"/>：共享边合并后
        /// 墙线落在两侧轮廓的中线上，门心可能在任一侧 0.15–0.2 m 处。
        /// </summary>
        static List<Vector2> MatchedDoors(WallSegment wall, List<Door> doors)
        {
            List<Vector2> result = new List<Vector2>();
            if (doors == null || doors.Count == 0) return result;

            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < doors.Count; i++)
            {
                Door door = doors[i];
                if (door.Width <= 0.01f) continue;

                Vector2 rel = door.Center - wall.Origin;
                float offset = Vector2.Dot(rel, wall.Normal);
                if (Mathf.Abs(offset - wall.Offset) > DoorLineTolerance) continue;

                float s = Vector2.Dot(rel, wall.Dir);
                bool near = false;
                for (int k = 0; k < wall.Spans.Count && !near; k++)
                {
                    Vector2 span = wall.Spans[k];
                    near = s >= span.x - DoorEndTolerance && s <= span.y + DoorEndTolerance;
                }
                if (!near) continue;

                int key = Mathf.RoundToInt(s * Quantise) * 100000 + Mathf.RoundToInt(door.Width * Quantise);
                if (!seen.Add(key)) continue;
                result.Add(new Vector2(s, door.Width));
            }
            return result;
        }

        /// <summary>把本墙线上的门切成门洞区间：夹到墙段内、排序、合并重叠，一个洞只留一条记录。</summary>
        static List<Vector2> OpeningsOn(List<Vector2> matched, float lo, float hi)
        {
            List<Vector2> result = new List<Vector2>();
            for (int i = 0; i < matched.Count; i++)
            {
                float s = matched[i].x;
                float half = matched[i].y * 0.5f;
                float a = s - half;
                float b = s + half;
                if (b <= lo + 1e-3f || a >= hi - 1e-3f) continue;
                a = Mathf.Max(a, lo);
                b = Mathf.Min(b, hi);
                if (b - a < MinWallSegment) continue;
                result.Add(new Vector2(a, b));
            }
            return Union(result);
        }

        // ------------------------------------------------------------ 楼板外廓

        static List<Vector2> EnvelopeCoverage(FloorPlan plan, WallSegment wall, float lo, float hi)
        {
            List<Vector2> result = new List<Vector2>();
            Vector2 a = PointAt(wall, lo);
            Vector2 b = PointAt(wall, hi);

            if (plan.Envelope != null && plan.Envelope.Outline != null && plan.Envelope.Outline.Length >= 3)
            {
                Vector2[] outline = plan.Envelope.Outline;
                for (int i = 0; i < outline.Length; i++)
                    AddCoverage(a, b, outline[i], outline[(i + 1) % outline.Length], wall, result);
            }
            else if (plan.Bounds.W > 1e-3f && plan.Bounds.H > 1e-3f)
            {
                RectF bounds = plan.Bounds;
                Vector2 bl = new Vector2(bounds.X, bounds.Y);
                Vector2 br = new Vector2(bounds.XMax, bounds.Y);
                Vector2 tr = new Vector2(bounds.XMax, bounds.YMax);
                Vector2 tl = new Vector2(bounds.X, bounds.YMax);
                AddCoverage(a, b, bl, br, wall, result);
                AddCoverage(a, b, br, tr, wall, result);
                AddCoverage(a, b, tr, tl, wall, result);
                AddCoverage(a, b, tl, bl, wall, result);
            }

            return Union(result);
        }

        static void AddCoverage(Vector2 a, Vector2 b, Vector2 envelopeA, Vector2 envelopeB,
            WallSegment wall, List<Vector2> result)
        {
            Vector2 start, end;
            if (!PolyGeom.ColinearOverlap(a, b, envelopeA, envelopeB, EnvelopeTolerance, out start, out end)) return;

            float t0 = Tangential(wall, start);
            float t1 = Tangential(wall, end);
            if (t0 > t1)
            {
                float swap = t0;
                t0 = t1;
                t1 = swap;
            }
            if (t1 - t0 > 1e-4f) result.Add(new Vector2(t0, t1));
        }

        // --------------------------------------------------------------- keep-out

        static List<Vector2> KeepOutOn(FloorPlan plan, WallSegment wall, float body, float lo, float hi)
        {
            List<Vector2> result = new List<Vector2>();
            Vector2[] strip = StripPolygon(wall, body, lo, hi);
            if (plan.Stairs != null)
            {
                for (int i = 0; i < plan.Stairs.Count; i++) AddKeepOut(strip, plan.Stairs[i], wall, result);
            }
            AddKeepOut(strip, plan.Core, wall, result);
            return Union(result);
        }

        /// <summary>墙带（整段 × 墙厚）与一个矩形 keep-out 的多边形交；交面积够大就把切向区间剪掉。</summary>
        static void AddKeepOut(Vector2[] strip, RectF box, WallSegment wall, List<Vector2> result)
        {
            if (box.W <= 0.01f || box.H <= 0.01f) return;
            Vector2[] cut = PolyGeom.IntersectConvex(strip, PolyGeom.RectPoly(box));
            if (cut == null || cut.Length < 3) return;
            if (PolyGeom.Area(cut) <= KeepOutArea) return;

            float lo = float.MaxValue;
            float hi = float.MinValue;
            for (int i = 0; i < cut.Length; i++)
            {
                float t = Tangential(wall, cut[i]);
                if (t < lo) lo = t;
                if (t > hi) hi = t;
            }
            if (hi - lo > 1e-4f) result.Add(new Vector2(lo, hi));
        }

        static Vector2[] StripPolygon(WallSegment wall, float body, float lo, float hi)
        {
            float half = body * 0.5f;
            Vector2 near = wall.Origin + wall.Normal * (wall.Offset - half);
            Vector2 far = wall.Origin + wall.Normal * (wall.Offset + half);
            Vector2[] strip = new Vector2[4];
            strip[0] = near + wall.Dir * lo;
            strip[1] = near + wall.Dir * hi;
            strip[2] = far + wall.Dir * hi;
            strip[3] = far + wall.Dir * lo;
            return strip;
        }

        // ------------------------------------------------------------------ 发射

        static void EmitSegment(WallSegment wall, float lo, float hi, float body, float yaw, List<BoxSpec> boxes)
        {
            if (hi - lo < MinWallSegment) return;
            float ceilH = FloorGeometry.CeilingY;
            Vector2 mid = PointAt(wall, (lo + hi) * 0.5f);
            boxes.Add(new BoxSpec(
                new Vector3(mid.x, ceilH * 0.5f, mid.y),
                new Vector3(hi - lo, ceilH, body),
                yaw));
        }

        static void EmitLintel(WallSegment wall, float lo, float hi, float body,
            float doorH, float ceilH, float yaw, List<BoxSpec> boxes)
        {
            float width = hi - lo;
            if (width < MinWallSegment) return;
            Vector2 mid = PointAt(wall, (lo + hi) * 0.5f);
            boxes.Add(new BoxSpec(
                new Vector3(mid.x, (doorH + ceilH) * 0.5f, mid.y),
                new Vector3(width, ceilH - doorH, body),
                yaw));
        }

        // ------------------------------------------------------------------ 工具

        static Vector2 PointAt(WallSegment wall, float s)
        {
            return wall.Origin + wall.Normal * wall.Offset + wall.Dir * s;
        }

        static float Tangential(WallSegment wall, Vector2 p)
        {
            return Vector2.Dot(p - wall.Origin, wall.Dir);
        }

        static List<Vector2> Union(List<Vector2> spans)
        {
            List<Vector2> result = new List<Vector2>();
            if (spans == null || spans.Count == 0) return result;

            List<Vector2> sorted = new List<Vector2>(spans);
            sorted.Sort(delegate(Vector2 left, Vector2 right)
            {
                if (Mathf.Abs(left.x - right.x) > 1e-5f) return left.x < right.x ? -1 : 1;
                return left.y.CompareTo(right.y);
            });

            Vector2 current = sorted[0];
            for (int i = 1; i < sorted.Count; i++)
            {
                Vector2 next = sorted[i];
                if (next.x <= current.y + 1e-4f)
                {
                    if (next.y > current.y) current.y = next.y;
                }
                else
                {
                    result.Add(current);
                    current = next;
                }
            }
            result.Add(current);
            return result;
        }

        static List<Vector2> Subtract(List<Vector2> spans, List<Vector2> holes)
        {
            if (spans == null || spans.Count == 0) return new List<Vector2>();
            if (holes == null || holes.Count == 0) return new List<Vector2>(spans);

            List<Vector2> merged = Union(holes);
            List<Vector2> result = new List<Vector2>();
            for (int i = 0; i < spans.Count; i++)
            {
                List<Vector2> pieces = new List<Vector2>(1);
                pieces.Add(spans[i]);
                for (int h = 0; h < merged.Count; h++)
                {
                    Vector2 hole = merged[h];
                    List<Vector2> next = new List<Vector2>();
                    for (int p = 0; p < pieces.Count; p++)
                    {
                        Vector2 piece = pieces[p];
                        if (hole.y <= piece.x + 1e-4f || hole.x >= piece.y - 1e-4f)
                        {
                            next.Add(piece);
                            continue;
                        }
                        if (hole.x > piece.x + 1e-4f) next.Add(new Vector2(piece.x, Mathf.Min(hole.x, piece.y)));
                        if (hole.y < piece.y - 1e-4f) next.Add(new Vector2(Mathf.Max(hole.y, piece.x), piece.y));
                    }
                    pieces = next;
                    if (pieces.Count == 0) break;
                }
                result.AddRange(pieces);
            }
            return result;
        }

        static float TotalLength(List<Vector2> spans)
        {
            float total = 0f;
            for (int i = 0; i < spans.Count; i++) total += spans[i].y - spans[i].x;
            return total;
        }
    }
}
