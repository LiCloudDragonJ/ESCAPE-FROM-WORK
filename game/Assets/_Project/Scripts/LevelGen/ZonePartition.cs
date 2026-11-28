using System.Collections.Generic;
using UnityEngine;

namespace EscapeFromWork.LevelGen
{
    /// <summary>
    /// WP3b 区域切分：把楼板凸块集合（FloorEnvelope.Pieces）递归切成 5–9 个区域，
    /// 每个区域是若干 CCW 凸块（便于以后按块铺栅格），并分配主题 / 语法 / 朝向 / 地标。
    ///
    /// 纯新增：不改 plan.Zones（旧四象限）、ZoneIndexAt、FacilityGrammar.Assign/ThemeAt、
    /// FloorGenerator.Build/SplitNode/Emit。随机源是独立的 System.Random 流，
    /// 不碰既有生成器的 rng，所以同一 seed 的旧平面逐像素不变。
    /// </summary>
    public static class ZonePartition
    {
        /// <summary>区域最小面积（㎡）。太小会切出不能站人的碎片。</summary>
        public const float MinZoneArea = 1800f;
        /// <summary>切分严格档的最小面积：让边之后还要 ≥ MinZoneArea，所以切的时候多留 400㎡。</summary>
        public const float StrictGrowArea = 2200f;
        /// <summary>区域最大凸块的长宽比上限。</summary>
        public const float MaxAspect = 3.5f;
        /// <summary>20 次正常角度试满后的放宽上限。</summary>
        public const float RelaxMaxAspect = 4.5f;

        /// <summary>初始区域：外廓凸块里面积 ≥ 这个值的一块一个区域。</summary>
        const float MinSeedPieceArea = 400f;
        /// <summary>切出来的小片小于这个面积就丢掉（避免 0 面积碎屑）。</summary>
        const float SliverArea = 1f;
        /// <summary>丢掉的碎屑总面积超过这个值就判定这次切不合法（保证铺满误差 &lt; 0.5㎡）。</summary>
        const float SliverTolerance = 0.01f;
        const int MaxIterations = 200;
        const int RelaxIterations = 100;
        /// <summary>每个目标最多试 20 个角度 + 放宽后再 10 个。</summary>
        const int AngleAttempts = 30;
        const int StrictAngleAttempts = 20;
        /// <summary>切缝与核心筒/楼梯的最小净距（= 边界走廊半宽 2.4 + 余量）。</summary>
        const float KeepOutClearance = 2.5f;
        /// <summary>
        /// 切出来的区域最小宽度。两侧各让掉一条边界走廊（最宽 4.8m）后
        /// 还要剩下能站人的宽度，否则会出现 2m 宽的楼层残片。
        /// </summary>
        const float MinZoneWidth = 16f;
        const int MinZoneCount = 5;

        class Region
        {
            public List<Vector2[]> Pieces = new List<Vector2[]>();
            public float Area;
            public Vector2 Centroid;
        }

        /// <summary>
        /// 切分并填充 plan.ZoneRegions / plan.Landmarks。返回同一个列表。
        /// 不会 throw：数据不足以分区时返回空列表，让上游图照画、测试暴露。
        /// </summary>
        public static List<Zone> Split(FloorPlan plan, FloorSpec spec, System.Random rng, RaidThemePlan themes)
        {
            if (plan == null || spec == null) return new List<Zone>();
            plan.ZoneRegions = new List<Zone>();
            if (rng == null) rng = new System.Random(unchecked(spec.Seed * 4517 + 97));
            if (themes == null) themes = RaidThemePlan.Draw(spec.Seed);

            // 幂等：重复调用（测试/工具）不会叠上一轮的邻接与地标。
            plan.Adjacencies.Clear();
            plan.ZoneBoundaries.Clear();
            plan.Landmarks.Clear();
            plan.Transitions.Clear();

            List<Region> regions = BuildInitial(plan);
            if (regions.Count == 0) return plan.ZoneRegions;
            // 楼板凸块的分界如果离核心筒/楼梯不足净距，先跨缝合区：
            // 否则之后沿这条缝生成的边界走廊必然切进块里（贴墙楼梯尤甚）。
            MergeAcrossSeams(plan, regions);
            MergeSlivers(regions);
            MergeOverflow(regions);
            // 楼板凸块的分界偶尔会穿过核心筒/楼梯（贴墙楼梯尤其常见）。
            // 先把这些凸块合成同一区域，否则任何沿凸块边界的边界走廊都会压到核心筒/楼梯。
            MergeAroundBlocks(plan, regions);

            int target = MinZoneCount + rng.Next(5); // 5..9
            Grow(plan, regions, rng, target, StrictGrowArea, MaxAspect, AngleAttempts, MaxIterations);

            // 硬约束：至少 5 块。用 0.8×最小面积 + 放宽长宽比再走一遍，仍不足就按现状返回。
            if (regions.Count < MinZoneCount)
            {
                Grow(plan, regions, rng, target, MinZoneArea, RelaxMaxAspect,
                    AngleAttempts, RelaxIterations);
            }

            regions.Sort(delegate (Region a, Region b)
            {
                int c = b.Area.CompareTo(a.Area);
                if (c != 0) return c;
                return a.Centroid.x.CompareTo(b.Centroid.x);
            });

            plan.ZoneRegions = Assemble(plan, spec, rng, themes, regions);
            return plan.ZoneRegions;
        }

        // ---------------------------------------------------------------- 初始区域

        static List<Region> BuildInitial(FloorPlan plan)
        {
            List<Region> regions = new List<Region>();
            if (plan.Envelope == null || plan.Envelope.Pieces == null) return regions;

            List<Vector2[]> small = new List<Vector2[]>();
            for (int i = 0; i < plan.Envelope.Pieces.Count; i++)
            {
                Vector2[] piece = plan.Envelope.Pieces[i];
                if (piece == null || piece.Length < 3) continue;
                float area = PolyGeom.Area(piece);
                if (area < SliverArea) continue;
                if (area >= MinSeedPieceArea) regions.Add(MakeRegion(piece));
                else small.Add(piece);
            }

            // 小于门槛的凸块并进最近的初始区域，保证"区域面积和 = 楼板面积"。
            if (regions.Count == 0)
            {
                for (int i = 0; i < small.Count; i++) regions.Add(MakeRegion(small[i]));
                return regions;
            }

            for (int i = 0; i < small.Count; i++)
            {
                Vector2 c = PolyGeom.Centroid(small[i]);
                int best = 0;
                float bestD = float.MaxValue;
                for (int k = 0; k < regions.Count; k++)
                {
                    float d = Vector2.SqrMagnitude(regions[k].Centroid - c);
                    if (d < bestD) { bestD = d; best = k; }
                }
                regions[best].Pieces.Add(small[i]);
                Recompute(regions[best]);
            }

            // 每块内部按面积从大到小，最大凸块 = Pieces[0]。
            for (int i = 0; i < regions.Count; i++) SortPieces(regions[i]);
            return regions;
        }

        /// <summary>
        /// 外廓凸块本身可能多于 9 块（多缺口/多切角），先把最小的并进最长共边的邻居，
        /// 保证最终区域数落在 5..9 的规格区间；合并只会让区域更大，不影响后续切分。
        /// </summary>
        static void MergeOverflow(List<Region> regions)
        {
            while (regions.Count > 9)
            {
                int small = 0;
                for (int i = 1; i < regions.Count; i++)
                    if (regions[i].Area < regions[small].Area) small = i;

                int partner = -1;
                float best = -1f;
                for (int j = 0; j < regions.Count; j++)
                {
                    if (j == small) continue;
                    float shared = SharedLength(regions[small], regions[j]);
                    if (shared > best) { best = shared; partner = j; }
                }
                if (partner < 0) break;

                int lo = Mathf.Min(small, partner);
                int hi = Mathf.Max(small, partner);
                Region dst = regions[lo];
                dst.Pieces.AddRange(regions[hi].Pieces);
                SortPieces(dst);
                Recompute(dst);
                regions.RemoveAt(hi);
            }
        }

        /// <summary>
        /// 极窄的楼板凸块不单独成区：外墙切角/缺口常留下 7–14m 宽、160m 长的条状凸块，
        /// 这种区域只能有一条邻边，边界走廊拿不出像样的切面，还会逼出跨区的兜底邻接。
        /// 面积不足 MinZoneArea 且长宽比超过 MaxAspect 的初始区域并入共边最长的邻居，
        /// 但至少保留 4 块，剩下的交给切分补到 5–9 块。
        /// </summary>
        static void MergeSlivers(List<Region> regions)
        {
            while (regions.Count > 2)
            {
                int pick = -1;
                float pickArea = float.MaxValue;
                for (int i = 0; i < regions.Count; i++)
                {
                    if (regions[i].Area >= MinZoneArea) continue;
                    if (AspectOf(regions[i]) <= MaxAspect) continue;
                    if (regions[i].Area < pickArea) { pickArea = regions[i].Area; pick = i; }
                }
                if (pick < 0) break;

                int partner = -1;
                float best = -1f;
                for (int j = 0; j < regions.Count; j++)
                {
                    if (j == pick) continue;
                    float shared = SharedLength(regions[pick], regions[j]);
                    if (shared > best) { best = shared; partner = j; }
                }
                if (partner < 0) break;

                int lo = Mathf.Min(pick, partner);
                int hi = Mathf.Max(pick, partner);
                Region dst = regions[lo];
                dst.Pieces.AddRange(regions[hi].Pieces);
                SortPieces(dst);
                Recompute(dst);
                regions.RemoveAt(hi);
            }
        }

        /// <summary>
        /// 核心筒/楼梯必须整个落在一个区域里。楼板凸块边界偶尔会横穿它们
        /// （贴墙楼梯、顶部核心筒最容易中招），这里把跨界的凸块合成一个区域。
        /// </summary>
        static void MergeAroundBlocks(FloorPlan plan, List<Region> regions)
        {
            if (plan == null) return;
            for (int pass = 0; pass < 8; pass++)
            {
                bool changed = MergeForBlock(plan.Core, regions);
                if (plan.Stairs != null)
                {
                    for (int i = 0; i < plan.Stairs.Count; i++)
                        if (MergeForBlock(plan.Stairs[i], regions)) changed = true;
                }
                if (!changed) break;
            }
        }

        static bool MergeForBlock(RectF block, List<Region> regions)
        {            if (block.W <= 0f || block.H <= 0f) return false;
            Vector2[] corners = PolyGeom.RectPoly(block);
            List<int> owners = new List<int>();
            for (int r = 0; r < regions.Count; r++)
            {
                bool hit = RegionContains(regions[r], block.Center);
                for (int i = 0; i < corners.Length && !hit; i++)
                    hit = RegionContains(regions[r], corners[i]);
                if (hit) owners.Add(r);
            }
            if (owners.Count < 2) return false;

            int keep = owners[0];
            for (int i = owners.Count - 1; i >= 1; i--)
            {
                Region src = regions[owners[i]];
                regions[keep].Pieces.AddRange(src.Pieces);
                regions.RemoveAt(owners[i]);
                if (owners[i] < keep) keep--;
            }
            SortPieces(regions[keep]);
            Recompute(regions[keep]);
            return true;
        }

        /// <summary>
        /// 把"离核心筒/楼梯不足净距"的凸块分界两侧合成一个区域。
        /// 不是所有分界都会成为区域边界，但先合掉这些缝可以保证后面无论怎么切，
        /// 都不会沿一条贴着块的缝生成边界走廊。
        /// </summary>
        static void MergeAcrossSeams(FloorPlan plan, List<Region> regions)
        {
            for (int pass = 0; pass < 4 && regions.Count > 1; pass++)
            {
                bool changed = false;
                for (int i = 0; i < regions.Count && !changed; i++)
                {
                    for (int j = i + 1; j < regions.Count; j++)
                    {
                        Vector2 start, end;
                        if (!SharedEdgeSpan(regions[i], regions[j], out start, out end)) continue;
                        if (!SeamNearBlock(plan, start, end)) continue;

                        regions[i].Pieces.AddRange(regions[j].Pieces);
                        SortPieces(regions[i]);
                        Recompute(regions[i]);
                        regions.RemoveAt(j);
                        changed = true;
                        break;
                    }
                }
                if (!changed) break;
            }
        }

        static bool SharedEdgeSpan(Region a, Region b, out Vector2 start, out Vector2 end)
        {
            start = Vector2.zero;
            end = Vector2.zero;
            float best = 0f;
            for (int i = 0; i < a.Pieces.Count; i++)
            {
                for (int j = 0; j < b.Pieces.Count; j++)
                {
                    var edge = PolyGeom.FindSharedEdge(a.Pieces[i], b.Pieces[j], 0.05f, 1.0f);
                    if (edge.HasValue && edge.Value.Length > best)
                    {
                        best = edge.Value.Length;
                        start = edge.Value.Start;
                        end = edge.Value.End;
                    }
                }
            }
            return best > 0f;
        }

        static bool SeamNearBlock(FloorPlan plan, Vector2 start, Vector2 end)
        {
            if (plan == null) return false;
            if (SegmentNearBlock(plan.Core, start, end)) return true;
            if (plan.Stairs != null)
            {
                for (int i = 0; i < plan.Stairs.Count; i++)
                    if (SegmentNearBlock(plan.Stairs[i], start, end)) return true;
            }
            return false;
        }

        static bool SegmentNearBlock(RectF block, Vector2 start, Vector2 end)
        {
            if (block.W <= 0f || block.H <= 0f) return false;
            RectF zone = block.Inflate(KeepOutClearance);
            float len = (end - start).magnitude;
            int steps = Mathf.Max(1, Mathf.CeilToInt(len / 0.5f));
            for (int i = 0; i <= steps; i++)
            {
                Vector2 p = i == steps ? end : Vector2.Lerp(start, end, i / (float)steps);
                if (p.x >= zone.X && p.x <= zone.XMax && p.y >= zone.Y && p.y <= zone.YMax)
                    return true;
            }
            return false;
        }

        static Region MakeRegion(Vector2[] piece)
        {
            Region r = new Region();
            r.Pieces.Add(piece);
            Recompute(r);
            return r;
        }

        static void Recompute(Region r)
        {
            float area = 0f;
            Vector2 weighted = Vector2.zero;
            for (int i = 0; i < r.Pieces.Count; i++)
            {
                float a = PolyGeom.Area(r.Pieces[i]);
                area += a;
                weighted += PolyGeom.Centroid(r.Pieces[i]) * a;
            }
            r.Area = area;
            if (area > 1e-4f) r.Centroid = weighted / area;
            else if (r.Pieces.Count > 0) r.Centroid = PolyGeom.Centroid(r.Pieces[0]);
            else r.Centroid = Vector2.zero;
        }

        static void SortPieces(Region r)
        {
            r.Pieces.Sort(delegate (Vector2[] a, Vector2[] b)
            {
                return PolyGeom.Area(b).CompareTo(PolyGeom.Area(a));
            });
        }

        // ---------------------------------------------------------------- 递归切分

        static void Grow(FloorPlan plan, List<Region> regions, System.Random rng, int target,
                         float minArea, float strictAspect, int attempts, int maxIterations)
        {
            for (int iter = 0; iter < maxIterations && regions.Count < target; iter++)
            {
                List<int> order = SortedIndices(regions);
                bool didSplit = false;
                for (int k = 0; k < order.Count; k++)
                {
                    List<Region> parts = TrySplit(plan, regions[order[k]], rng, minArea, strictAspect, attempts);
                    if (parts == null) continue;
                    regions.RemoveAt(order[k]);
                    regions.AddRange(parts);
                    didSplit = true;
                    break;
                }
                if (!didSplit) break;
            }
        }

        static List<int> SortedIndices(List<Region> regions)
        {
            List<int> order = new List<int>(regions.Count);
            for (int i = 0; i < regions.Count; i++) order.Add(i);
            order.Sort(delegate (int x, int y)
            {
                int c = regions[y].Area.CompareTo(regions[x].Area);
                return c != 0 ? c : x.CompareTo(y);
            });
            return order;
        }

        /// <summary>对一个区域试切；不合法返回 null。每次调用最多 attempts 个角度、每个角度 1 个切点。</summary>
        static List<Region> TrySplit(FloorPlan plan, Region target, System.Random rng,
                                     float minArea, float strictAspect, int attempts)
        {
            if (target == null || target.Pieces.Count == 0) return null;
            Vector2 baseDir = PolyGeom.PrincipalDirection(target.Pieces[0]);
            if (baseDir.sqrMagnitude < 1e-6f) baseDir = Vector2.right;
            float root = Mathf.Sqrt(Mathf.Max(1f, target.Area));
            float maxOffset = 0.25f * root;

            for (int a = 0; a < attempts; a++)
            {
                float sign = rng.Next(2) == 0 ? -1f : 1f;
                float degrees = 15f + (float)rng.NextDouble() * 30f;
                Vector2 dir = Rotate(baseDir, sign * degrees * Mathf.Deg2Rad);

                Vector2 offset = new Vector2(
                    Gauss(rng) * 0.15f * root,
                    Gauss(rng) * 0.15f * root);
                if (offset.sqrMagnitude > maxOffset * maxOffset && offset.sqrMagnitude > 1e-6f)
                    offset = offset.normalized * maxOffset;
                Vector2 point = target.Centroid + offset;

                List<Vector2[]> left = new List<Vector2[]>();
                List<Vector2[]> right = new List<Vector2[]>();
                float sliver = 0f;
                for (int p = 0; p < target.Pieces.Count; p++)
                {
                    var split = PolyGeom.SplitByLine(target.Pieces[p], point, dir);
                    AddPiece(left, split.left, ref sliver);
                    AddPiece(right, split.right, ref sliver);
                }
                if (left.Count == 0 || right.Count == 0) continue;
                if (sliver > SliverTolerance) continue;

                List<Region> parts = new List<Region>();
                parts.AddRange(BuildComponents(left));
                parts.AddRange(BuildComponents(right));
                if (parts.Count < 2) continue;

                float aspectLimit = a < StrictAngleAttempts ? strictAspect : RelaxMaxAspect;
                bool ok = true;
                for (int i = 0; i < parts.Count && ok; i++)
                {
                    if (parts[i].Area < minArea) ok = false;
                    else if (AspectOf(parts[i]) > aspectLimit) ok = false;
                    else if (WidthOf(parts[i]) < MinZoneWidth) ok = false;
                    else if (!KeepsOutIntact(plan, parts[i], point, dir)) ok = false;
                }
                if (ok) return parts;
            }
            return null;
        }

        static void AddPiece(List<Vector2[]> dst, Vector2[] piece, ref float sliver)
        {
            if (piece == null || piece.Length < 3) return;
            float area = PolyGeom.Area(piece);
            if (area < SliverArea) { sliver += area; return; }
            dst.Add(piece);
        }

        /// <summary>把同一侧的凸块按共边连成连通片组；每组一个区域。</summary>
        static List<Region> BuildComponents(List<Vector2[]> pieces)
        {
            List<Region> result = new List<Region>();
            if (pieces.Count == 0) return result;

            int n = pieces.Count;
            int[] parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (PolyGeom.FindSharedEdge(pieces[i], pieces[j], 0.05f, 0.5f).HasValue)
                        Union(parent, i, j);
                }
            }

            Dictionary<int, Region> byRoot = new Dictionary<int, Region>();
            List<int> roots = new List<int>();
            for (int i = 0; i < n; i++)
            {
                int root = Find(parent, i);
                Region r;
                if (!byRoot.TryGetValue(root, out r))
                {
                    r = new Region();
                    byRoot[root] = r;
                    roots.Add(root);
                }
                r.Pieces.Add(pieces[i]);
            }
            for (int i = 0; i < roots.Count; i++)
            {
                Region r = byRoot[roots[i]];
                SortPieces(r);
                Recompute(r);
                result.Add(r);
            }
            return result;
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

        static float AspectOf(Region r)
        {
            if (r.Pieces.Count == 0) return float.MaxValue;
            PolyGeom.OrientedRect o = PolyGeom.FitOrientedRect(r.Pieces[0]);
            if (o.Width < 1e-3f) return float.MaxValue;
            return o.Length / o.Width;
        }

        /// <summary>区域最大凸块的短边宽度（㎡），用来挡掉切完只剩 2m 宽的残片。</summary>
        static float WidthOf(Region r)
        {
            if (r.Pieces.Count == 0) return 0f;
            return PolyGeom.FitOrientedRect(r.Pieces[0]).Width;
        }

        /// <summary>
        /// 核心筒/楼梯保护：切缝必须与核心筒/楼梯保持 Clearance 的距离，
        /// 这样之后沿这条缝生成的边界走廊不会压到它们。
        /// 只按"切缝到矩形的距离"判断（不是整圈外扩），因为楼梯常贴楼板外轮廓，
        /// 整圈外扩会越出楼板、永远无法满足。
        /// </summary>
        static bool KeepsOutIntact(FloorPlan plan, Region region, Vector2 point, Vector2 dir)
        {
            if (plan == null) return true;
            if (!BlockClear(plan.Core, region, point, dir)) return false;
            if (plan.Stairs != null)
            {
                for (int i = 0; i < plan.Stairs.Count; i++)
                    if (!BlockClear(plan.Stairs[i], region, point, dir)) return false;
            }
            return true;
        }

        static bool BlockClear(RectF block, Region region, Vector2 point, Vector2 dir)
        {
            if (block.W <= 0f || block.H <= 0f) return true;
            if (!RegionContains(region, block.Center)) return true;
            Vector2 n = new Vector2(-dir.y, dir.x);
            Vector2[] corners = PolyGeom.RectPoly(block);
            float dmin = float.MaxValue;
            float dmax = float.MinValue;
            for (int i = 0; i < corners.Length; i++)
            {
                float d = Vector2.Dot(corners[i] - point, n);
                if (d < dmin) dmin = d;
                if (d > dmax) dmax = d;
            }
            float dist = dmin > 0f ? dmin : (dmax < 0f ? -dmax : 0f);
            return dist >= KeepOutClearance;
        }

        static bool RegionContains(Region region, Vector2 p)
        {
            for (int i = 0; i < region.Pieces.Count; i++)
                if (PolyGeom.Contains(region.Pieces[i], p)) return true;
            return false;
        }

        // ---------------------------------------------------------------- 主题 / 语法 / 朝向 / 地标

        static List<Zone> Assemble(FloorPlan plan, FloorSpec spec, System.Random rng,
                                   RaidThemePlan themes, List<Region> regions)
        {
            List<Zone> zones = new List<Zone>();
            if (regions.Count == 0) return zones;

            int n = regions.Count;
            float total = 0f;
            for (int i = 0; i < n; i++) total += regions[i].Area;

            List<FloorTheme> palette = PaletteOf(themes, spec.FloorIndex);
            FloorTheme dominant = palette[0];

            // 面积从大到小分配主主题，累积到 ≥60% 为止（至少一块）。
            FloorTheme[] themeOf = new FloorTheme[n];
            bool[] isDominant = new bool[n];
            float dominantAcc = 0f;
            for (int i = 0; i < n; i++)
            {
                if (dominantAcc >= total * 0.6f) break;
                themeOf[i] = dominant;
                isDominant[i] = true;
                dominantAcc += regions[i].Area;
            }

            bool[,] adjacent = AdjacencyMatrix(regions);
            bool[] hasTheme = new bool[n];
            int[] themeCount = new int[ThemeCatalog.All.Length];
            for (int i = 0; i < n; i++)
            {
                if (!isDominant[i]) continue;
                hasTheme[i] = true;
                themeCount[ThemeCatalog.IndexOf(dominant)]++;
            }

            // 其余区域：调色板里除主主题外的两个候选，洗牌后取第一个不冲突的。
            for (int i = 0; i < n; i++)
            {
                if (isDominant[i]) continue;
                List<FloorTheme> candidates = new List<FloorTheme>();
                for (int k = 1; k < palette.Count; k++)
                    if (palette[k] != dominant && !candidates.Contains(palette[k])) candidates.Add(palette[k]);
                Shuffle(candidates, rng);

                FloorTheme picked = dominant;
                bool found = false;
                for (int c = 0; c < candidates.Count; c++)
                {
                    FloorTheme cand = candidates[c];
                    int ci = ThemeCatalog.IndexOf(cand);
                    if (themeCount[ci] >= 2) continue;
                    bool clash = false;
                    for (int j = 0; j < n && !clash; j++)
                    {
                        if (j == i || !hasTheme[j] || !adjacent[i, j]) continue;
                        if (themeOf[j] == cand) clash = true;
                    }
                    if (!clash) { picked = cand; found = true; break; }
                }
                // 两个次主题都被邻居占死（三角相邻只有两种颜色）时退回主主题：
                // 主主题允许相邻同色，而且只会让 60% 覆盖更稳，不会出现"相邻同色但不是主主题"。
                if (!found && candidates.Count > 0) picked = dominant;
                themeOf[i] = picked;
                hasTheme[i] = true;
                themeCount[ThemeCatalog.IndexOf(picked)]++;
            }

            // 语法：先保证至少 2 块用 tilt 语法（优先面积最大的非主主题区），
            // 其余按主题抽，同主题尽量不复用同一套语法。
            string[] grammarOf = new string[n];
            List<string>[] usedByTheme = new List<string>[ThemeCatalog.All.Length];
            for (int i = 0; i < usedByTheme.Length; i++) usedByTheme[i] = new List<string>();

            List<int> tiltOrder = new List<int>();
            for (int i = 0; i < n; i++) if (!isDominant[i]) tiltOrder.Add(i);
            for (int i = 0; i < n; i++) if (isDominant[i]) tiltOrder.Add(i);

            int tiltCount = 0;
            for (int k = 0; k < tiltOrder.Count && tiltCount < 2; k++)
            {
                int i = tiltOrder[k];
                int ti = ThemeCatalog.IndexOf(themeOf[i]);
                string[] ids = ThemeCatalog.Get(themeOf[i]).Grammars;
                List<string> allTilt = new List<string>();
                for (int g = 0; g < ids.Length; g++)
                    if (ids[g].StartsWith("tilt")) allTilt.Add(ids[g]);
                if (allTilt.Count == 0) continue;
                // WP3d：同一层同主题必须用不同语法（否则同语法=同 Yaw，相邻两块分不出界）。
                // 该主题的 tilt 已被占用时不重复用，换下一个区（通常是另一个主题）来承担第二块倾斜。
                List<string> freeTilt = new List<string>();
                for (int g = 0; g < allTilt.Count; g++)
                {
                    if (usedByTheme[ti].Contains(allTilt[g])) continue;
                    if (GrammarClashes(n, i, allTilt[g], themeOf, grammarOf, adjacent)) continue;
                    freeTilt.Add(allTilt[g]);
                }
                if (freeTilt.Count == 0) continue;
                string pick = freeTilt[rng.Next(freeTilt.Count)];
                grammarOf[i] = pick;
                usedByTheme[ti].Add(pick);
                tiltCount++;
            }

            for (int i = 0; i < n; i++)
            {
                if (!string.IsNullOrEmpty(grammarOf[i])) continue;
                int ti = ThemeCatalog.IndexOf(themeOf[i]);
                string[] ids = ThemeCatalog.Get(themeOf[i]).Grammars;
                if (ids == null || ids.Length == 0) { grammarOf[i] = "grid"; continue; }

                List<string> free = new List<string>();
                for (int g = 0; g < ids.Length; g++)
                {
                    if (usedByTheme[ti].Contains(ids[g])) continue;
                    if (GrammarClashes(n, i, ids[g], themeOf, grammarOf, adjacent)) continue;
                    free.Add(ids[g]);
                }
                if (free.Count == 0)
                {
                    // 语法池比该主题的块数少：优先选"不与相邻同主题块重复"的，可以在非相邻块间复用。
                    for (int g = 0; g < ids.Length; g++)
                        if (!GrammarClashes(n, i, ids[g], themeOf, grammarOf, adjacent)) free.Add(ids[g]);
                }
                string pick = free.Count > 0
                    ? free[rng.Next(free.Count)]
                    : ids[rng.Next(ids.Length)];
                grammarOf[i] = pick;
                usedByTheme[ti].Add(pick);
            }

            // WP3d 朝向统一：整层只有一个基准朝向，每区只做 ±6° 内的微调。
            // tilt 语法不再整体旋转区域，而是降级成"区内局部斜带"（LocalTilt/LocalTiltYaw）。
            float baseYaw = FloorBaseYawOf(themes, spec.FloorIndex);
            float[] yawOffset = new float[n];
            int widest = -1;
            float widestAbs = -1f;
            for (int i = 0; i < n; i++)
            {
                float deg = GrammarLibrary.Get(grammarOf[i]).YawJitter * Mathf.Rad2Deg;
                yawOffset[i] = Mathf.Clamp(deg, -6f, 6f);
                if (Mathf.Abs(yawOffset[i]) > widestAbs)
                {
                    widestAbs = Mathf.Abs(yawOffset[i]);
                    widest = i;
                }
            }
            // 每层最多一块允许偏离基准 > 3°（保留偏离最大的那块），其余压到 ±3°：
            // 楼层整体仍是一个朝向，只有一块能明显斜一点。
            for (int i = 0; i < n; i++)
            {
                if (i == widest) continue;
                yawOffset[i] = Mathf.Clamp(yawOffset[i], -3f, 3f);
            }

            // 组装 Zone。
            int landmarkZone = -1;
            for (int i = 0; i < n; i++)
            {
                Region r = regions[i];
                Zone z = new Zone();
                z.Rect = BoundsOf(r);
                z.Name = ThemeCatalog.Get(themeOf[i]).Name + "区";
                z.Prototype = spec.Prototype;
                z.Theme = themeOf[i];
                z.Pieces = new List<Vector2[]>(r.Pieces);
                z.Outline = z.Pieces.Count == 1 ? z.Pieces[0] : null;
                z.Area = r.Area;
                z.State = ZoneState.Normal;
                z.Grammar = grammarOf[i];
                z.Yaw = NormalizeYaw(baseYaw + yawOffset[i] * Mathf.Deg2Rad);
                z.LocalTilt = grammarOf[i].StartsWith("tilt");
                z.LocalTiltYaw = z.LocalTilt ? GrammarLibrary.Get(grammarOf[i]).YawJitter : 0f;
                zones.Add(z);
            }

            // 地标：面积最大的一块（regions 已按面积降序）。
            if (regions.Count > 0 && themes.HasLandmark(spec.FloorIndex))
            {
                landmarkZone = 0;
                Zone z = zones[0];
                z.HasLandmark = true;
                z.LandmarkKind = themes.FloorLandmark[spec.FloorIndex];
                zones[0] = z;

                Landmark lm = new Landmark();
                lm.ZoneIndex = 0;
                lm.Kind = z.LandmarkKind;
                lm.Outline = z.Pieces.Count > 0 ? z.Pieces[0] : z.Outline;
                lm.Rect = lm.Outline != null ? PolyGeom.BoundsOf(lm.Outline) : z.Rect;
                lm.RingCorridorIndex = -1;
                plan.Landmarks.Add(lm);
            }
            // landmarkZone 只用于可读性（0 号块）；保留变量避免以后误改顺序。
            if (landmarkZone > 0) { /* unreachable：分区固定按面积降序 */ }

            return zones;
        }

        static List<FloorTheme> PaletteOf(RaidThemePlan themes, int floorIndex)
        {
            List<FloorTheme> palette = new List<FloorTheme>();
            if (themes != null && themes.Palette != null && themes.Palette.Length > 0)
            {
                int f = Mathf.Clamp(floorIndex, 0, themes.Palette.Length - 1);
                if (themes.Palette[f] != null)
                    for (int i = 0; i < themes.Palette[f].Count; i++) palette.Add(themes.Palette[f][i]);
            }
            if (palette.Count == 0)
            {
                FloorTheme d = themes != null && themes.Dominant != null && themes.Dominant.Length > 0
                    ? themes.Dominant[Mathf.Clamp(floorIndex, 0, themes.Dominant.Length - 1)]
                    : FloorTheme.Office;
                palette.Add(d);
                palette.Add(FloorTheme.Admin);
                palette.Add(FloorTheme.Storage);
            }
            return palette;
        }

        static bool[,] AdjacencyMatrix(List<Region> regions)
        {
            int n = regions.Count;
            bool[,] adj = new bool[n, n];
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (SharedLength(regions[i], regions[j]) >= 6f)
                    {
                        adj[i, j] = true;
                        adj[j, i] = true;
                    }
                }
            }
            return adj;
        }

        static float SharedLength(Region a, Region b)
        {
            float best = 0f;
            for (int i = 0; i < a.Pieces.Count; i++)
            {
                for (int j = 0; j < b.Pieces.Count; j++)
                {
                    var edge = PolyGeom.FindSharedEdge(a.Pieces[i], b.Pieces[j], 0.05f, 1.0f);
                    if (edge.HasValue && edge.Value.Length > best) best = edge.Value.Length;
                }
            }
            return best;
        }

        static void Shuffle(List<FloorTheme> list, System.Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                FloorTheme t = list[i];
                list[i] = list[j];
                list[j] = t;
            }
        }

        /// <summary>同主题 + 相邻 + 同语法 = 同 Yaw：WP3d 之后这三条同时成立会让两块分不出界。</summary>
        static bool GrammarClashes(int n, int zone, string candidate, FloorTheme[] themeOf, string[] grammarOf, bool[,] adjacent)
        {
            for (int j = 0; j < n; j++)
            {
                if (j == zone || !adjacent[zone, j]) continue;
                if (themeOf[j] != themeOf[zone]) continue;
                if (grammarOf[j] == candidate) return true;
            }
            return false;
        }

        static float FloorBaseYawOf(RaidThemePlan themes, int floorIndex)
        {
            if (themes == null || themes.FloorBaseYaw == null || themes.FloorBaseYaw.Length == 0) return 0f;
            return themes.FloorBaseYaw[Mathf.Clamp(floorIndex, 0, themes.FloorBaseYaw.Length - 1)];
        }

        static RectF BoundsOf(Region r)
        {
            if (r.Pieces.Count == 0) return new RectF(0f, 0f, 0f, 0f);
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < r.Pieces.Count; i++)
            {
                Vector2[] p = r.Pieces[i];
                for (int k = 0; k < p.Length; k++)
                {
                    if (p[k].x < minX) minX = p[k].x;
                    if (p[k].y < minY) minY = p[k].y;
                    if (p[k].x > maxX) maxX = p[k].x;
                    if (p[k].y > maxY) maxY = p[k].y;
                }
            }
            return new RectF(minX, minY, maxX - minX, maxY - minY);
        }

        static Vector2 Rotate(Vector2 v, float radians)
        {
            float c = Mathf.Cos(radians);
            float s = Mathf.Sin(radians);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        static float NormalizeYaw(float radians)
        {
            while (radians <= -Mathf.PI) radians += 2f * Mathf.PI;
            while (radians > Mathf.PI) radians -= 2f * Mathf.PI;
            return radians;
        }

        /// <summary>标准正态（Box–Muller）；只用 System.Random，保证同 seed 可复现。</summary>
        static float Gauss(System.Random rng)
        {
            double u1 = 1.0 - rng.NextDouble();
            double u2 = rng.NextDouble();
            return (float)(System.Math.Sqrt(-2.0 * System.Math.Log(u1)) *
                           System.Math.Cos(2.0 * System.Math.PI * u2));
        }
    }
}
