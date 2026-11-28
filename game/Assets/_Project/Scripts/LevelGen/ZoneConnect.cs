using System.Collections.Generic;
using UnityEngine;

namespace EscapeFromWork.LevelGen
{
    /// <summary>
    /// WP3b 区域连接：在区域之间按共享边生成"边界走廊"（CorridorRole.Boundary），
    /// 用邻接图的介数决定主/次宽度（4.8m / 3.6m），再把走廊占地从两侧区域里切掉。
    ///
    /// 几何只写进 plan.ZoneBoundaries / plan.Adjacencies，不碰 plan.Corridors
    /// （既有平面逐像素不变）。
    /// </summary>
    public static class ZoneConnect
    {
        public const float MainWidth = 4.8f;
        public const float SecondaryWidth = 3.6f;
        /// <summary>短于这个长度的共享边不建邻接（太窄的接触点不能开走廊）。</summary>
        public const float MinAdjacencyLength = 6f;
        public const float MaxCorridorLength = 36f;
        /// <summary>走廊两端各外延，避免门洞贴在区域角上。</summary>
        public const float EndExtension = 1.5f;
        const float CarveOverlapThreshold = 0.5f;
        const float KeepArea = 1e-3f;
        /// <summary>边界走廊避让核心筒/楼梯时每次缩短的长度。</summary>
        const float FitStep = 1.5f;
        /// <summary>避让后允许的最短边界走廊。</summary>
        const float MinFitLength = 6f;
        /// <summary>与核心筒/楼梯相交面积小于这个值就算让开了。</summary>
        const float BlockClearThreshold = 0.5f;
        /// <summary>走廊 footprint 允许压到"第三块区域"的最大面积（超过就说明这条边是假的）。</summary>
        const float MaxForeignOverlap = 1f;
        /// <summary>上一次 Carve 里因为 footprint 校验不过而丢弃的邻接条数（诊断/报告用）。</summary>
        public static int LastDroppedAdjacencies;

        public static void Carve(FloorPlan plan, System.Random rng)
        {
            if (plan == null) return;
            if (rng == null) rng = new System.Random(1);
            if (plan.ZoneRegions == null) return;

            // 幂等：重复调用不叠加上一轮的边界。
            plan.Adjacencies.Clear();
            plan.ZoneBoundaries.Clear();
            LastDroppedAdjacencies = 0;

            int n = plan.ZoneRegions.Count;
            if (n < 2) return;

            List<ZoneAdjacency> adjacencies = BuildAdjacency(plan);
            EnsureConnected(plan, adjacencies);
            // 走廊 footprint 必须整体在楼板内、且不压"第三块"区域；不过的边是假邻接
            // （典型来源：EnsureConnected 用最近点补的边），直接丢掉。
            List<ZoneAdjacency> dropped = new List<ZoneAdjacency>();
            PruneInvalidFootprints(plan, adjacencies, dropped);
            LastDroppedAdjacencies = dropped.Count;
            RestoreConnectivity(plan, adjacencies, dropped);
            plan.Adjacencies.AddRange(adjacencies);

            int[] usage = new int[plan.Adjacencies.Count];
            ComputeBetweenness(n, plan.Adjacencies, usage);
            MarkMain(plan.Adjacencies, usage);

            for (int i = 0; i < plan.Adjacencies.Count; i++)
            {
                Corridor corridor = MakeCorridor(plan, plan.Adjacencies[i]);
                FitCorridor(plan, ref corridor);
                plan.ZoneBoundaries.Add(corridor);
                ZoneAdjacency a = plan.Adjacencies[i];
                a.CorridorIndex = plan.ZoneBoundaries.Count - 1;
                plan.Adjacencies[i] = a;
            }

            // 让边之前先留一份，极端情况下某块被切空就恢复它，保证区域仍有几何。
            List<List<Vector2[]>> backup = new List<List<Vector2[]>>(n);
            for (int i = 0; i < n; i++) backup.Add(new List<Vector2[]>(plan.ZoneRegions[i].Pieces));

            // 让边 = 从凸块里减去走廊矩形覆盖的那部分（只减走廊实际占地，
            // 不再沿整条缝切半平面 —— 走廊最长 36m 而缝可以 160m，那样会在
            // 区域和走廊之间留下一条谁都不属于的底板空洞）。
            for (int i = 0; i < plan.Adjacencies.Count; i++)
            {
                ZoneAdjacency a = plan.Adjacencies[i];
                Corridor c = plan.ZoneBoundaries[a.CorridorIndex];
                Vector2[] footprint = c.Outline;
                if (footprint == null || footprint.Length < 3)
                    footprint = PolyGeom.OrientedRectPoly(c.Rect.Center, c.Dir.normalized, c.Length, c.Width);

                CarveZone(plan, a.A, footprint);
                CarveZone(plan, a.B, footprint);
            }

            for (int i = 0; i < n; i++)
            {
                if (plan.ZoneRegions[i].Pieces == null || plan.ZoneRegions[i].Pieces.Count == 0)
                    ApplyZone(plan, i, backup[i]);
                else
                    ApplyZone(plan, i, plan.ZoneRegions[i].Pieces);
            }
        }

        // ---------------------------------------------------------------- footprint 校验

        /// <summary>
        /// 逐条邻接验证走廊 footprint：4 个角点都在楼板内，且与除 A/B 之外的任何区域相交 ≤ 1㎡。
        /// 宽度由介数决定，而丢边会改变介数，所以最多迭代 4 轮直到没有边再被丢。
        /// </summary>
        static void PruneInvalidFootprints(FloorPlan plan, List<ZoneAdjacency> edges, List<ZoneAdjacency> dropped)
        {
            for (int pass = 0; pass < 4; pass++)
            {
                int[] usage = new int[edges.Count];
                ComputeBetweenness(plan.ZoneRegions.Count, edges, usage);
                MarkMain(edges, usage);

                bool changed = false;
                for (int i = edges.Count - 1; i >= 0; i--)
                {
                    Corridor c = MakeCorridor(plan, edges[i]);
                    FitCorridor(plan, ref c);
                    if (FootprintValid(plan, edges[i], c.Outline)) continue;
                    dropped.Add(edges[i]);
                    edges.RemoveAt(i);
                    changed = true;
                }
                if (!changed) return;
            }
        }

        static bool FootprintValid(FloorPlan plan, ZoneAdjacency edge, Vector2[] outline)
        {
            if (outline == null || outline.Length < 3) return false;
            for (int i = 0; i < outline.Length; i++)
                if (!InsideFloor(plan, outline[i])) return false;

            for (int k = 0; k < plan.ZoneRegions.Count; k++)
            {
                if (k == edge.A || k == edge.B) continue;
                List<Vector2[]> pieces = plan.ZoneRegions[k].Pieces;
                if (pieces == null) continue;
                float overlap = 0f;
                for (int p = 0; p < pieces.Count; p++)
                    overlap += PolyGeom.Area(PolyGeom.IntersectConvex(pieces[p], outline));
                if (overlap > MaxForeignOverlap) return false;
            }
            return true;
        }

        static bool InsideFloor(FloorPlan plan, Vector2 p)
        {
            if (plan.Envelope == null || plan.Envelope.Pieces == null) return true;
            for (int i = 0; i < plan.Envelope.Pieces.Count; i++)
                if (PolyGeom.Contains(plan.Envelope.Pieces[i], p)) return true;
            return false;
        }

        /// <summary>丢边后如果邻接图不连通，把被丢边里共享边最长、且能连通两个分量的一条加回来。</summary>
        static void RestoreConnectivity(FloorPlan plan, List<ZoneAdjacency> edges, List<ZoneAdjacency> dropped)
        {
            int n = plan.ZoneRegions.Count;
            while (dropped.Count > 0 && !IsConnected(n, edges))
            {
                int best = -1;
                float bestLength = -1f;
                for (int i = 0; i < dropped.Count; i++)
                {
                    float length = Vector2.Distance(dropped[i].Start, dropped[i].End);
                    if (length <= bestLength) continue;
                    if (!SeparatedBy(n, edges, dropped[i].A, dropped[i].B)) continue;
                    bestLength = length;
                    best = i;
                }
                if (best < 0) break;
                edges.Add(dropped[best]);
                dropped.RemoveAt(best);
            }
        }

        static bool IsConnected(int n, List<ZoneAdjacency> edges)
        {
            int[] parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            for (int i = 0; i < edges.Count; i++) Union(parent, edges[i].A, edges[i].B);
            int root = Find(parent, 0);
            for (int i = 1; i < n; i++)
                if (Find(parent, i) != root) return false;
            return true;
        }

        static bool SeparatedBy(int n, List<ZoneAdjacency> edges, int a, int b)
        {
            int[] parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            for (int i = 0; i < edges.Count; i++) Union(parent, edges[i].A, edges[i].B);
            return Find(parent, a) != Find(parent, b);
        }

        // ---------------------------------------------------------------- 邻接

        static List<ZoneAdjacency> BuildAdjacency(FloorPlan plan)
        {
            int n = plan.ZoneRegions.Count;
            List<ZoneAdjacency> result = new List<ZoneAdjacency>();
            float[,] sharedLength = new float[n, n];
            Vector2[,] start = new Vector2[n, n];
            Vector2[,] end = new Vector2[n, n];
            bool[,] has = new bool[n, n];

            for (int i = 0; i < n; i++)
            {
                List<Vector2[]> pa = plan.ZoneRegions[i].Pieces;
                if (pa == null) continue;
                for (int j = i + 1; j < n; j++)
                {
                    List<Vector2[]> pb = plan.ZoneRegions[j].Pieces;
                    if (pb == null) continue;
                    float best = 0f;
                    Vector2 bs = Vector2.zero, be = Vector2.zero;
                    for (int x = 0; x < pa.Count; x++)
                    {
                        for (int y = 0; y < pb.Count; y++)
                        {
                            var edge = PolyGeom.FindSharedEdge(pa[x], pb[y], 0.05f, 1.0f);
                            if (!edge.HasValue) continue;
                            // 共边可能在楼板外轮廓上（两块在同一侧），那不是真邻接，不能开走廊。
                            if (!FacesAcross(pa[x], pb[y], edge.Value.Start, edge.Value.End)) continue;
                            if (edge.Value.Length > best)
                            {
                                best = edge.Value.Length;
                                bs = edge.Value.Start;
                                be = edge.Value.End;
                            }
                        }
                    }
                    if (best >= MinAdjacencyLength)
                    {
                        sharedLength[i, j] = best;
                        start[i, j] = bs;
                        end[i, j] = be;
                        has[i, j] = true;
                    }
                }
            }

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (!has[i, j]) continue;
                    ZoneAdjacency a = new ZoneAdjacency();
                    a.A = i;
                    a.B = j;
                    a.Start = start[i, j];
                    a.End = end[i, j];
                    a.CorridorIndex = -1;
                    a.Main = false;
                    result.Add(a);
                }
            }
            return result;
        }

        static void EnsureConnected(FloorPlan plan, List<ZoneAdjacency> adjacencies)
        {
            int n = plan.ZoneRegions.Count;
            int[] parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            for (int i = 0; i < adjacencies.Count; i++)
                Union(parent, adjacencies[i].A, adjacencies[i].B);

            // 以最大面积为锚，把剩下每个连通分量用一条补边挂上去。
            int anchor = 0;
            for (int i = 1; i < n; i++)
                if (plan.ZoneRegions[i].Area > plan.ZoneRegions[anchor].Area) anchor = i;

            bool[] handled = new bool[n];
            handled[Find(parent, anchor)] = true;
            List<int> otherRoots = new List<int>();
            for (int i = 0; i < n; i++)
            {
                int root = Find(parent, i);
                if (!handled[root]) { handled[root] = true; otherRoots.Add(root); }
            }

            for (int k = 0; k < otherRoots.Count; k++)
            {
                int root = otherRoots[k];
                int farthest = -1;
                float bestD = -1f;
                for (int i = 0; i < n; i++)
                {
                    if (Find(parent, i) != root) continue;
                    float d = Vector2.SqrMagnitude(plan.ZoneRegions[i].Rect.Center - plan.ZoneRegions[anchor].Rect.Center);
                    if (d > bestD) { bestD = d; farthest = i; }
                }
                if (farthest < 0) continue;

                Vector2 s, e;
                ClosestPoints(plan.ZoneRegions[anchor].Pieces, plan.ZoneRegions[farthest].Pieces, out s, out e);
                ZoneAdjacency a = new ZoneAdjacency();
                a.A = anchor;
                a.B = farthest;
                a.Start = s;
                a.End = e;
                a.CorridorIndex = -1;
                a.Main = false;
                adjacencies.Add(a);
                Union(parent, anchor, farthest);
            }
        }

        /// <summary>两块是否真的在共享边两侧（而不是同侧共线，例如都贴楼板外轮廓）。</summary>
        static bool FacesAcross(Vector2[] p, Vector2[] q, Vector2 start, Vector2 end)
        {
            Vector2 d = end - start;
            if (d.sqrMagnitude < 1e-6f) return false;
            d = d.normalized;
            Vector2 n = new Vector2(-d.y, d.x);
            Vector2 m = (start + end) * 0.5f;
            const float probe = 0.4f;
            Vector2 left = m + n * probe;
            Vector2 right = m - n * probe;
            bool pL = PolyGeom.Contains(p, left);
            bool pR = PolyGeom.Contains(p, right);
            bool qL = PolyGeom.Contains(q, left);
            bool qR = PolyGeom.Contains(q, right);
            return (pL && !pR && qR && !qL) || (pR && !pL && qL && !qR);
        }

        static void ClosestPoints(List<Vector2[]> a, List<Vector2[]> b, out Vector2 sa, out Vector2 sb)
        {
            sa = Vector2.zero;
            sb = Vector2.zero;
            float best = float.MaxValue;
            for (int i = 0; i < a.Count; i++)
            {
                for (int j = 0; j < b.Count; j++)
                {
                    for (int x = 0; x < a[i].Length; x++)
                    {
                        for (int y = 0; y < b[j].Length; y++)
                        {
                            float d = Vector2.SqrMagnitude(a[i][x] - b[j][y]);
                            if (d < best) { best = d; sa = a[i][x]; sb = b[j][y]; }
                        }
                    }
                }
            }
        }

        // ---------------------------------------------------------------- 介数 / 宽度

        static void ComputeBetweenness(int n, List<ZoneAdjacency> edges, int[] usage)
        {
            List<int>[] neighbors = new List<int>[n];
            List<int>[] incident = new List<int>[n];
            for (int i = 0; i < n; i++)
            {
                neighbors[i] = new List<int>();
                incident[i] = new List<int>();
            }
            for (int e = 0; e < edges.Count; e++)
            {
                neighbors[edges[e].A].Add(edges[e].B);
                incident[edges[e].A].Add(e);
                neighbors[edges[e].B].Add(edges[e].A);
                incident[edges[e].B].Add(e);
            }

            int[] dist = new int[n];
            int[] parentEdge = new int[n];
            Queue<int> queue = new Queue<int>();
            for (int s = 0; s < n; s++)
            {
                for (int i = 0; i < n; i++) { dist[i] = -1; parentEdge[i] = -1; }
                dist[s] = 0;
                queue.Clear();
                queue.Enqueue(s);
                while (queue.Count > 0)
                {
                    int v = queue.Dequeue();
                    for (int k = 0; k < incident[v].Count; k++)
                    {
                        int e = incident[v][k];
                        int u = edges[e].A == v ? edges[e].B : edges[e].A;
                        if (dist[u] >= 0) continue;
                        dist[u] = dist[v] + 1;
                        parentEdge[u] = e;
                        queue.Enqueue(u);
                    }
                }
                for (int t = 0; t < n; t++)
                {
                    if (t == s || dist[t] < 0) continue;
                    int cur = t;
                    int guard = 0;
                    while (cur != s && guard++ <= n)
                    {
                        int e = parentEdge[cur];
                        if (e < 0) break;
                        usage[e]++;
                        cur = edges[e].A == cur ? edges[e].B : edges[e].A;
                    }
                }
            }
        }

        static void MarkMain(List<ZoneAdjacency> edges, int[] usage)
        {
            if (edges.Count == 0) return;
            // 校验会多轮调用，先把上一轮的 Main 清掉，避免标记叠加。
            for (int i = 0; i < edges.Count; i++)
            {
                ZoneAdjacency reset = edges[i];
                reset.Main = false;
                edges[i] = reset;
            }
            int mainCount = Mathf.CeilToInt(edges.Count * 0.4f);
            if (mainCount < 1) mainCount = 1;
            if (mainCount > edges.Count) mainCount = edges.Count;

            List<int> order = new List<int>();
            for (int i = 0; i < edges.Count; i++) order.Add(i);
            order.Sort(delegate (int x, int y)
            {
                int c = usage[y].CompareTo(usage[x]);
                return c != 0 ? c : x.CompareTo(y);
            });

            for (int i = 0; i < mainCount; i++)
            {
                ZoneAdjacency a = edges[order[i]];
                a.Main = true;
                edges[order[i]] = a;
            }
        }

        // ---------------------------------------------------------------- 走廊几何

        static Corridor MakeCorridor(FloorPlan plan, ZoneAdjacency a)
        {
            Vector2 delta = a.End - a.Start;
            float shared = delta.magnitude;
            Vector2 dir;
            if (shared > 1e-4f) dir = delta / shared;
            else
            {
                Vector2 between = plan.ZoneRegions[a.B].Rect.Center - plan.ZoneRegions[a.A].Rect.Center;
                dir = between.sqrMagnitude > 1e-6f
                    ? new Vector2(-between.y, between.x).normalized
                    : Vector2.right;
            }

            float length = Mathf.Clamp(shared, MinAdjacencyLength, MaxCorridorLength);
            float total = shared >= MinAdjacencyLength
                ? Mathf.Min(length + EndExtension * 2f, shared + EndExtension * 2f)
                : Mathf.Max(MinAdjacencyLength, shared + EndExtension * 2f);
            float width = a.Main ? MainWidth : SecondaryWidth;

            Vector2 center = (a.Start + a.End) * 0.5f;
            Vector2[] outline = PolyGeom.OrientedRectPoly(center, dir, total, width);

            Corridor c = new Corridor();
            c.Outline = outline;
            c.Dir = dir;
            c.Length = total;
            c.Width = width;
            c.Yaw = Mathf.Atan2(dir.y, dir.x);
            c.Rect = PolyGeom.BoundsOf(outline);
            c.Main = width > 4f;
            c.Vertical = Mathf.Abs(dir.x) < 0.5f;
            c.Role = CorridorRole.Boundary;
            c.Service = false;
            c.Vestibule = false;
            c.Hall = false;
            return c;
        }

        /// <summary>
        /// 边界走廊避让核心筒/楼梯：共享边离块太近时，沿走廊方向对称缩短，直到让开为止。
        /// 只改长度，不改宽度（宽度是介数决定的语义值）。
        /// </summary>
        static void FitCorridor(FloorPlan plan, ref Corridor c)
        {
            Vector2 dir = c.Dir.sqrMagnitude > 1e-6f ? c.Dir.normalized : Vector2.right;
            Vector2 center = c.Rect.Center;
            if (!CrossesBlock(plan, c.Outline)) return;

            float total = c.Length;
            float minTotal = Mathf.Min(MinFitLength, total);
            while (total > minTotal + 1e-3f)
            {
                total = Mathf.Max(minTotal, total - FitStep);
                Vector2[] outline = PolyGeom.OrientedRectPoly(center, dir, total, c.Width);
                c.Outline = outline;
                c.Length = total;
                c.Rect = PolyGeom.BoundsOf(outline);
                if (!CrossesBlock(plan, c.Outline)) return;
            }
        }

        static bool CrossesBlock(FloorPlan plan, Vector2[] outline)
        {
            if (outline == null || outline.Length < 3) return false;
            if (CrossesRect(plan.Core, outline)) return true;
            if (plan.Stairs != null)
            {
                for (int i = 0; i < plan.Stairs.Count; i++)
                    if (CrossesRect(plan.Stairs[i], outline)) return true;
            }
            return false;
        }

        static bool CrossesRect(RectF rect, Vector2[] outline)
        {
            if (rect.Area <= 0f) return false;
            Vector2[] poly = PolyGeom.RectPoly(rect);
            return PolyGeom.Area(PolyGeom.IntersectConvex(outline, poly)) > BlockClearThreshold;
        }

        // ---------------------------------------------------------------- 让边

        /// <summary>
        /// 把一个区域的每个凸块减去走廊矩形覆盖的那部分。
        /// 用"沿矩形 4 条边依次 SplitByLine、保留外侧碎片"的凸减凸算法，
        /// 只减走廊实际占地，不会在走廊之外留下无人认领的底板空洞。
        /// </summary>
        static void CarveZone(FloorPlan plan, int zoneIndex, Vector2[] footprint)
        {
            List<Vector2[]> src = plan.ZoneRegions[zoneIndex].Pieces;
            if (src == null || src.Count == 0) return;

            Vector2[] rect = FootprintCcw(footprint);
            List<Vector2[]> dst = new List<Vector2[]>(src.Count + 2);
            for (int i = 0; i < src.Count; i++)
            {
                Vector2[] piece = src[i];
                float overlap = PolyGeom.Area(PolyGeom.IntersectConvex(piece, rect));
                if (overlap < CarveOverlapThreshold)
                {
                    dst.Add(piece);
                    continue;
                }
                SubtractConvexRect(piece, rect, dst);
            }

            ApplyZone(plan, zoneIndex, dst);
        }

        /// <summary>footprint 的方向必须和 OrientedRectPoly 一致（CCW），否则"外侧"会取反。</summary>
        static Vector2[] FootprintCcw(Vector2[] footprint)
        {
            if (footprint == null || footprint.Length < 3) return footprint;
            if (PolyGeom.IsCcw(footprint)) return footprint;
            Vector2[] reversed = new Vector2[footprint.Length];
            for (int i = 0; i < footprint.Length; i++)
                reversed[i] = footprint[footprint.Length - 1 - i];
            return reversed;
        }

        /// <summary>
        /// 凸多边形减凸矩形：对矩形的 4 条边依次 SplitByLine，
        /// 每条边外侧的碎片收进 dst（它们至少在这条边外，因此不在矩形内），
        /// 内侧残片继续切下一条边；4 条边切完剩的就是 P∩R，丢弃。
        /// </summary>
        static void SubtractConvexRect(Vector2[] subject, Vector2[] rect, List<Vector2[]> dst)
        {
            Vector2[] rest = subject;
            for (int i = 0; i < rect.Length; i++)
            {
                Vector2 a = rect[i];
                Vector2 b = rect[(i + 1) % rect.Length];
                Vector2 d = b - a;
                if (d.sqrMagnitude < 1e-8f) continue;

                // SplitByLine 的 left 是 a→b 左侧；矩形 CCW ⇒ 左侧是矩形内部。
                var split = PolyGeom.SplitByLine(rest, a, d);
                Vector2[] outside = split.right;
                if (outside != null && outside.Length >= 3 && PolyGeom.Area(outside) > KeepArea)
                    dst.Add(outside);

                rest = split.left;
                if (rest == null || rest.Length < 3 || PolyGeom.Area(rest) <= KeepArea) return;
            }
        }

        static void ApplyZone(FloorPlan plan, int index, List<Vector2[]> pieces)
        {
            Zone z = plan.ZoneRegions[index];
            List<Vector2[]> kept = new List<Vector2[]>();
            float area = 0f;
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;

            if (pieces != null)
            {
                for (int i = 0; i < pieces.Count; i++)
                {
                    Vector2[] p = pieces[i];
                    if (p == null || p.Length < 3) continue;
                    float pa = PolyGeom.Area(p);
                    if (pa <= KeepArea) continue;
                    kept.Add(p);
                    area += pa;
                    for (int k = 0; k < p.Length; k++)
                    {
                        if (p[k].x < minX) minX = p[k].x;
                        if (p[k].y < minY) minY = p[k].y;
                        if (p[k].x > maxX) maxX = p[k].x;
                        if (p[k].y > maxY) maxY = p[k].y;
                    }
                }
            }

            z.Pieces = kept;
            z.Area = area;
            z.Rect = kept.Count > 0 ? new RectF(minX, minY, maxX - minX, maxY - minY) : new RectF(0f, 0f, 0f, 0f);
            z.Outline = kept.Count == 1 ? kept[0] : null;
            plan.ZoneRegions[index] = z;
        }

        static int Find(int[] parent, int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        static void Union(int[] parent, int a, int b)
        {
            int ra = Find(parent, a);
            int rb = Find(parent, b);
            if (ra != rb) parent[rb] = ra;
        }
    }
}
