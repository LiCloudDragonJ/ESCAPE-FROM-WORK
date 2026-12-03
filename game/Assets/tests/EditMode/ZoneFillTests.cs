using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using EscapeFromWork.LevelGen;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP4a 区域内部填充的验收测试。
    /// 每个 seed 都走与任务书一致的流程：旧管线先生成一份完整平面（提供 Envelope/Core/Stairs/Columns），
    /// 清空 Rooms/Corridors/Landmarks 后重新 Split + Carve，再交给 ZoneFill.Fill。
    /// </summary>
    public class ZoneFillTests
    {
        static readonly Dictionary<int, FloorPlan> PlanCache = new Dictionary<int, FloorPlan>();
        static readonly Dictionary<int, List<ZoneFill.ZoneFillStats>> StatsCache =
            new Dictionary<int, List<ZoneFill.ZoneFillStats>>();

        // ------------------------------------------------------------ 构造

        static FloorPlan Build(int seed, out List<ZoneFill.ZoneFillStats> stats)
        {
            FloorPlan cached;
            if (PlanCache.TryGetValue(seed, out cached))
            {
                stats = StatsCache[seed];
                return cached;
            }
            FloorPlan fresh = BuildFresh(seed, out stats);
            PlanCache[seed] = fresh;
            StatsCache[seed] = stats;
            return fresh;
        }

        static FloorPlan BuildFresh(int seed, out List<ZoneFill.ZoneFillStats> stats)
        {
            FloorSpec spec = FloorSpec.Default(seed);
            FloorPlan plan = FloorGenerator.Generate(spec);
            plan.Rooms.Clear();
            plan.Corridors.Clear();
            plan.Landmarks.Clear();

            ZonePartition.Split(plan, spec, new System.Random(unchecked(seed * 4517 + 97)), RaidThemePlan.Draw(seed));
            ZoneConnect.Carve(plan, new System.Random(unchecked(seed * 4517 + 97)));
            ZoneFill.Fill(plan, spec, new System.Random(unchecked(seed * 7919 + 11)));

            stats = new List<ZoneFill.ZoneFillStats>(ZoneFill.LastStats);
            return plan;
        }

        static string Tag(int seed)
        {
            return "seed " + seed + ": ";
        }

        // ------------------------------------------------------------ 工具

        static int CountRooms(FloorPlan plan, int zoneIndex)
        {
            int n = 0;
            for (int i = 0; i < plan.Rooms.Count; i++)
                if (plan.Rooms[i].ZoneIndex == zoneIndex) n++;
            return n;
        }

        static bool InAnyPiece(Zone zone, Vector2 p)
        {
            if (zone.Pieces == null) return false;
            for (int i = 0; i < zone.Pieces.Count; i++)
                if (PolyGeom.Contains(zone.Pieces[i], p)) return true;
            return false;
        }

        static Vector2 AveragePoint(Vector2[] outline)
        {
            Vector2 sum = Vector2.zero;
            for (int i = 0; i < outline.Length; i++) sum += outline[i];
            return sum / Mathf.Max(1, outline.Length);
        }

        static int ZoneOfCorridor(FloorPlan plan, Corridor c)
        {
            Vector2 center = AveragePoint(c.Outline);
            for (int z = 0; z < plan.ZoneRegions.Count; z++)
                if (InAnyPiece(plan.ZoneRegions[z], center)) return z;
            return -1;
        }

        static FloorGrammar GrammarOf(Zone zone)
        {
            return GrammarLibrary.Has(zone.Grammar)
                ? GrammarLibrary.Get(zone.Grammar)
                : GrammarLibrary.Get("grid");
        }

        static bool IsZoneCorridor(Corridor c)
        {
            return c.Role == CorridorRole.ZoneMain || c.Role == CorridorRole.ZoneSub;
        }

        static bool AttachesToBoundary(FloorPlan plan, Corridor c)
        {
            for (int i = 0; i < plan.ZoneBoundaries.Count; i++)
            {
                Corridor b = plan.ZoneBoundaries[i];
                if (b.Outline == null || b.Outline.Length < 3) continue;
                if (PolyGeom.FindSharedEdge(c.Outline, b.Outline, 0.05f, 2f).HasValue) return true;
            }
            return false;
        }

        /// <summary>cal6：并查集查找（走廊连通分量用）。</summary>
        static int Find(int[] parent, int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        /// <summary>cal3：带网里被区域凸块切开的走廊片，端头与同一带的其他片首尾相接。</summary>
        static bool JoinsNeighbour(Corridor c, List<Corridor> peers)
        {
            for (int i = 0; i < peers.Count; i++)
            {
                if (peers[i].Outline == c.Outline) continue;
                if (PolyGeom.FindSharedEdge(c.Outline, peers[i].Outline, 0.2f, 1f).HasValue) return true;
            }
            return false;
        }

        /// <summary>cal4：这间房能不能开门——与同区的区内走廊或任一边界走廊共享 ≥1.2m 边。</summary>
        static bool HasAnyFrontage(FloorPlan plan, Room room, List<ZoneFill.ZoneFillStats> stats)
        {
            int z = room.ZoneIndex;
            if (stats != null && z >= 0 && z < stats.Count)
            {
                // cal5：用 ZoneFill 自己记录的走廊下标区间，避免"别的区的走廊恰好落在本区"这种误判。
                int first = stats[z].CorridorFirst;
                int last = Mathf.Min(plan.Corridors.Count, first + stats[z].CorridorsPerZone);
                for (int c = first; c < last; c++)
                {
                    Corridor cor = plan.Corridors[c];
                    if (cor.Outline == null || cor.Outline.Length < 3) continue;
                    if (PolyGeom.FindSharedEdge(room.Outline, cor.Outline, ZoneFill.FrontageTol,
                        ZoneFill.FrontageMin).HasValue) return true;
                }
            }
            for (int b = 0; b < plan.ZoneBoundaries.Count; b++)
            {
                Corridor bc = plan.ZoneBoundaries[b];
                if (bc.Outline == null || bc.Outline.Length < 3) continue;
                if (PolyGeom.FindSharedEdge(room.Outline, bc.Outline, ZoneFill.FrontageTol,
                    ZoneFill.FrontageMin).HasValue) return true;
            }
            return false;
        }

        /// <summary>cal4：区域凸块是否真的贴着某条边界走廊（Carve 的让边残条会留 1–2m 缝）。</summary>
        static bool ZoneTouchesBoundary(FloorPlan plan, Zone zone)
        {
            for (int i = 0; i < plan.ZoneBoundaries.Count; i++)
            {
                Corridor bc = plan.ZoneBoundaries[i];
                if (bc.Outline == null || bc.Outline.Length < 3) continue;
                for (int p = 0; p < zone.Pieces.Count; p++)
                {
                    Vector2[] piece = zone.Pieces[p];
                    if (piece == null || piece.Length < 3) continue;
                    for (int v = 0; v < piece.Length; v++)
                    {
                        if (PolyGeom.DistanceToEdge(bc.Outline, piece[v]) <= 0.5f) return true;
                    }
                }
            }
            return false;
        }

        /// <summary>cal4：走廊片的端头是否真的停在区域凸块边上（下一包的过渡带从这里接进来）。</summary>
        static bool EndsOnPieceEdge(Zone zone, Corridor c)
        {
            if (c.Outline == null || c.Outline.Length < 3) return false;
            Vector2 dir = c.Dir.sqrMagnitude > 1e-6f ? c.Dir.normalized : Vector2.right;
            float min = float.MaxValue;
            float max = float.MinValue;
            for (int i = 0; i < c.Outline.Length; i++)
            {
                float d = Vector2.Dot(c.Outline[i], dir);
                if (d < min) min = d;
                if (d > max) max = d;
            }
            for (int i = 0; i < c.Outline.Length; i++)
            {
                float d = Vector2.Dot(c.Outline[i], dir);
                if (d > min + 0.05f && d < max - 0.05f) continue;
                for (int p = 0; p < zone.Pieces.Count; p++)
                {
                    Vector2[] piece = zone.Pieces[p];
                    if (piece == null || piece.Length < 3) continue;
                    if (PolyGeom.DistanceToEdge(piece, c.Outline[i]) <= 0.25f) return true;
                }
            }
            return false;
        }

        // ------------------------------------------------------------ 1. 每区至少一间房

        [Test]
        public void Fill_EveryZoneHasAtLeastOneRoom([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            Assert.Greater(plan.ZoneRegions.Count, 0, Tag(seed) + "区域数为 0");
            for (int z = 0; z < plan.ZoneRegions.Count; z++)
            {
                Assert.Greater(CountRooms(plan, z), 0, Tag(seed) + "区域 " + z + "（" + plan.ZoneRegions[z].Grammar + "）没有房间");
            }
            Assert.AreEqual(plan.ZoneRegions.Count, stats.Count, Tag(seed) + "LastStats 条数与区域数不一致");
        }

        // ------------------------------------------------------------ 2. 房间落在本区凸块内

        [Test]
        public void Fill_RoomsStayInsideTheirZonePieces([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                Assert.IsTrue(room.ZoneIndex >= 0 && room.ZoneIndex < plan.ZoneRegions.Count,
                    Tag(seed) + "房间 ZoneIndex 越界: " + room.ZoneIndex);
                Zone zone = plan.ZoneRegions[room.ZoneIndex];

                Assert.IsTrue(InAnyPiece(zone, AveragePoint(room.Outline)),
                    Tag(seed) + "房间中心不在区域 " + room.ZoneIndex + " 的凸块内");
                for (int k = 0; k < room.Outline.Length; k++)
                {
                    Assert.IsTrue(InAnyPiece(zone, room.Outline[k]),
                        Tag(seed) + "房间顶点 " + k + "（" + room.Outline[k] + "）不在区域 " + room.ZoneIndex + " 的凸块内");
                }
            }
        }

        // ------------------------------------------------------------ 3. 房间两两不重叠

        [Test]
        public void Fill_RoomsDoNotOverlap([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                for (int j = i + 1; j < plan.Rooms.Count; j++)
                {
                    Vector2[] inter = PolyGeom.IntersectConvex(plan.Rooms[i].Outline, plan.Rooms[j].Outline);
                    if (inter == null || inter.Length < 3) continue;
                    float area = PolyGeom.Area(inter);
                    Assert.Less(area, 1e-2f, Tag(seed) + "房间 " + i + " 与 " + j + " 重叠 " + area + " ㎡");
                }
            }
        }

        // ------------------------------------------------------------ cal8 房间互不重叠

        /// <summary>
        /// cal8：房间轮廓必须互不重叠（每个房间按自己的边发墙，重叠处会冒交叉墙/双墙）。
        /// 重叠对数/总面积/最大单对由 ZoneFill.MeasureOverlaps 记在 LastStats 上，这里独立复算一遍做交叉验证。
        /// </summary>
        [Test]
        public void RoomsNeverOverlapEachOther([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            int pairs = 0;
            float total = 0f;
            float max = 0f;
            int worstI = -1, worstJ = -1;
            int finePairs = 0;      // >0.01㎡：只在日志里报，用来区分"数值残渣"和"真重叠"
            float fineTotal = 0f;

            float roomArea = 0f;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                if (plan.Rooms[i].Outline != null && plan.Rooms[i].Outline.Length >= 3)
                    roomArea += PolyGeom.Area(plan.Rooms[i].Outline);
            }

            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Vector2[] a = plan.Rooms[i].Outline;
                if (a == null || a.Length < 3) continue;
                for (int j = i + 1; j < plan.Rooms.Count; j++)
                {
                    Vector2[] b = plan.Rooms[j].Outline;
                    if (b == null || b.Length < 3) continue;
                    Vector2[] inter = PolyGeom.IntersectConvex(a, b);
                    if (inter == null || inter.Length < 3) continue;
                    float area = PolyGeom.Area(inter);
                    if (area <= 1e-2f) continue;
                    finePairs++;
                    fineTotal += area;
                    if (area <= ZoneFill.OverlapTol) continue;
                    pairs++;
                    total += area;
                    if (area > max)
                    {
                        max = area;
                        worstI = i;
                        worstJ = j;
                    }
                }
            }

            // 房间 + 走廊覆盖：房间并集本身不可能到 95%（走廊占 15% 左右），所以并集口径里把走廊算进来；
            // 房间单独的口径也打在日志里。
            float corridorArea = 0f;
            for (int c = 0; c < plan.Corridors.Count; c++)
            {
                if (plan.Corridors[c].Outline != null && plan.Corridors[c].Outline.Length >= 3)
                    corridorArea += PolyGeom.Area(plan.Corridors[c].Outline);
            }
            float roomCorrOverlap = 0f;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Vector2[] a = plan.Rooms[i].Outline;
                if (a == null || a.Length < 3) continue;
                for (int c = 0; c < plan.Corridors.Count; c++)
                {
                    Vector2[] b = plan.Corridors[c].Outline;
                    if (b == null || b.Length < 3) continue;
                    Vector2[] inter = PolyGeom.IntersectConvex(a, b);
                    if (inter != null && inter.Length >= 3) roomCorrOverlap += PolyGeom.Area(inter);
                }
            }

            float pieceArea = 0f;
            float pieceSkipped = 0f;
            for (int i = 0; i < stats.Count; i++)
            {
                pieceArea += stats[i].PieceArea;
                pieceSkipped += stats[i].SkippedArea;
            }
            float occupied = roomArea + corridorArea - roomCorrOverlap;
            float frontage = 0f;
            for (int i = 0; i < stats.Count; i++) frontage += stats[i].RoomsWithFrontage;

            int statPairs = 0;
            float statTotal = 0f, statMax = 0f;
            for (int i = 0; i < stats.Count; i++)
            {
                statPairs += stats[i].OverlapPairs;
                statTotal += stats[i].OverlapArea;
                if (stats[i].OverlapMax > statMax) statMax = stats[i].OverlapMax;
            }

            Debug.Log("[ZFOVL] seed=" + seed + " rooms=" + plan.Rooms.Count
                + " pairs(>=" + ZoneFill.OverlapTol.ToString("F1") + ")=" + pairs
                + " total=" + total.ToString("F3") + " max=" + max.ToString("F3")
                + " worst=[" + worstI + "/" + worstJ + "]"
                + " fine(>0.01)=" + finePairs + " fineTotal=" + fineTotal.ToString("F3")
                + " | stats pairs=" + statPairs + " total=" + statTotal.ToString("F3")
                + " max=" + statMax.ToString("F3")
                + " | roomArea=" + roomArea.ToString("F1") + " corrArea=" + corridorArea.ToString("F1")
                + " roomCorrOverlap=" + roomCorrOverlap.ToString("F1")
                + " pieces=" + pieceArea.ToString("F1") + " skipped=" + pieceSkipped.ToString("F1")
                + " roomShare=" + (pieceArea > 1f ? (roomArea / pieceArea).ToString("F3") : "n/a")
                + " occupiedShare=" + (pieceArea > 1f ? (occupied / (pieceArea - pieceSkipped)).ToString("F3") : "n/a")
                + " frontage=" + frontage);

            // 房间 ↔ 走廊按角色分组：ZoneFill 里的 LastOverlapNotes 是最后一次 Fill 的（静态、会被别的
            // 测试覆盖），这里独立复算，作为报告用的权威数字。
            string[] roleNames = { "ZoneMain", "ZoneSub", "Boundary", "LandmarkRing" };
            int[] roleCount = new int[4];
            int[] rolePairs = new int[4];
            float[] roleArea = new float[4];
            float[] roleMax = new float[4];
            int[] roleWorstRoom = new int[4];
            for (int k = 0; k < 4; k++) roleWorstRoom[k] = -1;
            int vestPairs = 0, svcPairs = 0, hallPairs = 0;
            float vestArea = 0f, svcArea = 0f, hallArea = 0f;
            int subPairs = 0;
            float subArea = 0f, subMax = 0f;
            int subWorst = -1;

            for (int c = 0; c < plan.Corridors.Count; c++)
            {
                int rk = RoleIdx(plan.Corridors[c].Role);
                if (rk >= 0) roleCount[rk]++;
            }
            int adjacency = 0;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Vector2[] a = plan.Rooms[i].Outline;
                if (a == null || a.Length < 3) continue;
                for (int c = 0; c < plan.Corridors.Count; c++)
                {
                    Vector2[] b = plan.Corridors[c].Outline;
                    if (b == null || b.Length < 3) continue;
                    if (PolyGeom.FindSharedEdge(a, b, ZoneFill.FrontageTol, ZoneFill.FrontageMin).HasValue) adjacency++;
                }
            }
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Vector2[] a = plan.Rooms[i].Outline;
                if (a == null || a.Length < 3) continue;
                for (int c = 0; c < plan.Corridors.Count; c++)
                {
                    Corridor cor = plan.Corridors[c];
                    Vector2[] b = cor.Outline;
                    if (b == null || b.Length < 3) continue;
                    Vector2[] inter2 = PolyGeom.IntersectConvex(a, b);
                    if (inter2 == null || inter2.Length < 3) continue;
                    float ov = PolyGeom.Area(inter2);
                    if (ov <= 0.05f) continue;
                    int rk = RoleIdx(cor.Role);
                    if (rk >= 0)
                    {
                        rolePairs[rk]++;
                        roleArea[rk] += ov;
                        if (ov > roleMax[rk]) { roleMax[rk] = ov; roleWorstRoom[rk] = i; }
                    }
                    if (cor.Vestibule) { vestPairs++; vestArea += ov; }
                    if (cor.Service) { svcPairs++; svcArea += ov; }
                    if (cor.Hall) { hallPairs++; hallArea += ov; }
                    if (cor.Role == CorridorRole.ZoneSub && !cor.Vestibule)
                    {
                        subPairs++;
                        subArea += ov;
                        if (ov > subMax) { subMax = ov; subWorst = i; }
                    }
                }
            }

            Debug.Log("[ZFOVL] seed=" + seed + " corrRoles ZoneMain:" + roleCount[0] + ",ZoneSub:" + roleCount[1]
                + ",Boundary:" + roleCount[2] + ",LandmarkRing:" + roleCount[3]
                + " | roomCorrPairs=" + rolePairs[0] + "," + rolePairs[1] + "," + rolePairs[2] + "," + rolePairs[3]
                + " | roomCorrArea=" + roleArea[0].ToString("F2") + "," + roleArea[1].ToString("F2")
                + "," + roleArea[2].ToString("F2") + "," + roleArea[3].ToString("F2")
                + " | roomCorrMax=" + roleMax[0].ToString("F2") + "," + roleMax[1].ToString("F2")
                + "," + roleMax[2].ToString("F2") + "," + roleMax[3].ToString("F2"));
            Debug.Log("[ZFOVL] seed=" + seed + " corrFlags vestibule=" + vestPairs + "/" + vestArea.ToString("F2")
                + " service=" + svcPairs + "/" + svcArea.ToString("F2")
                + " hall=" + hallPairs + "/" + hallArea.ToString("F2")
                + " | ZoneSub-noVest gaps=" + subPairs + " area=" + subArea.ToString("F2")
                + " max=" + subMax.ToString("F2") + " worstRoom=" + subWorst
                + " | roomCorrAdjacency=" + adjacency);

            // 边界走廊（plan.ZoneBoundaries 不在 plan.Corridors 里，但引擎会按墙发）与房间的重叠。
            int bPairs = 0;
            float bArea = 0f, bMax = 0f;
            int bWorstRoom = -1, bWorstZone = -1;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Vector2[] a = plan.Rooms[i].Outline;
                if (a == null || a.Length < 3) continue;
                for (int b = 0; b < plan.ZoneBoundaries.Count; b++)
                {
                    Vector2[] bo = plan.ZoneBoundaries[b].Outline;
                    if (bo == null || bo.Length < 3) continue;
                    Vector2[] ip = PolyGeom.IntersectConvex(a, bo);
                    if (ip == null || ip.Length < 3) continue;
                    float ov = PolyGeom.Area(ip);
                    if (ov <= 0.05f) continue;
                    bPairs++;
                    bArea += ov;
                    if (ov > bMax) { bMax = ov; bWorstRoom = i; bWorstZone = plan.Rooms[i].ZoneIndex; }
                }
            }

            // 走廊片两两重叠（ZoneConnect 的边界走廊与本区走廊之间也算一次）。
            int cPairs = 0;
            float cArea = 0f, cMax = 0f;
            for (int x = 0; x < plan.Corridors.Count; x++)
            {
                Vector2[] a = plan.Corridors[x].Outline;
                if (a == null || a.Length < 3) continue;
                for (int y = x + 1; y < plan.Corridors.Count; y++)
                {
                    Vector2[] bb = plan.Corridors[y].Outline;
                    if (bb == null || bb.Length < 3) continue;
                    Vector2[] ip = PolyGeom.IntersectConvex(a, bb);
                    if (ip == null || ip.Length < 3) continue;
                    float ov = PolyGeom.Area(ip);
                    if (ov <= 0.05f) continue;
                    cPairs++;
                    cArea += ov;
                    if (ov > cMax) cMax = ov;
                }
            }

            int crossPairs = 0;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Vector2[] a = plan.Rooms[i].Outline;
                if (a == null || a.Length < 3) continue;
                for (int j = i + 1; j < plan.Rooms.Count; j++)
                {
                    if (plan.Rooms[j].ZoneIndex == plan.Rooms[i].ZoneIndex) continue;
                    Vector2[] bb = plan.Rooms[j].Outline;
                    if (bb == null || bb.Length < 3) continue;
                    Vector2[] ip = PolyGeom.IntersectConvex(a, bb);
                    if (ip == null || ip.Length < 3) continue;
                    if (PolyGeom.Area(ip) > 0.05f) crossPairs++;
                }
            }

            Debug.Log("[ZFOVL] seed=" + seed + " boundaryRoom pairs=" + bPairs + " area=" + bArea.ToString("F2")
                + " max=" + bMax.ToString("F2") + " worstRoom=" + bWorstRoom + " zone=" + bWorstZone
                + " | corridorCorridor pairs=" + cPairs + " area=" + cArea.ToString("F2") + " max=" + cMax.ToString("F2")
                + " | crossZoneRoomPairs=" + crossPairs);

            Assert.LessOrEqual(max, ZoneFill.OverlapTol,
                Tag(seed) + "任意两间房的多边形交面积应 ≤ " + ZoneFill.OverlapTol + "㎡；max=" + max
                + "（房间 " + worstI + "/" + worstJ + "），对数 " + pairs);
            Assert.LessOrEqual(total, ZoneFill.OverlapTol * 0.5f,
                Tag(seed) + "重叠总面积应为 0；实际 " + total + "㎡（对数 " + pairs + "）");
            Assert.GreaterOrEqual(occupied / (pieceArea - pieceSkipped), 0.95f,
                Tag(seed) + "房间+走廊的并集面积占区域面积应 ≥95%；实际 " + occupied + "/" + (pieceArea - pieceSkipped));
        }

        // ------------------------------------------------------------ 4. 覆盖率

        [Test]
        public void Fill_ZoneCoverageAtLeast95Percent([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            Build(seed, out stats);

            for (int i = 0; i < stats.Count; i++)
            {
                ZoneFill.ZoneFillStats s = stats[i];
                float denom = s.PieceArea - s.SkippedArea;
                if (denom < 1f) continue;
                float coverage = s.CoveredArea / denom;
                Assert.GreaterOrEqual(coverage, 0.95f,
                    Tag(seed) + "区域 " + s.ZoneIndex + " 覆盖率 " + (coverage * 100f).ToString("F1") + "%（覆盖 "
                    + s.CoveredArea.ToString("F1") + " / " + denom.ToString("F1") + "㎡）");
                Assert.LessOrEqual(s.CoveredArea, s.PieceArea + 0.5f,
                    Tag(seed) + "区域 " + s.ZoneIndex + " 覆盖面积超过凸块面积（重复计数）");
            }
        }

        // ------------------------------------------------------------ 5. 地标大厅

        [Test]
        public void Fill_LandmarkZonesGetTheirHall([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            FloorSpec spec = FloorSpec.Default(seed);
            FacilityKind expectedKind = RaidThemePlan.Draw(seed).FloorLandmark[spec.FloorIndex];
            if (expectedKind == FacilityKind.None)
            {
                Assert.AreEqual(0, plan.Landmarks.Count, Tag(seed) + "无地标楼层不应生成地标登记");
                return;
            }

            int landmarks = 0;
            for (int z = 0; z < plan.ZoneRegions.Count; z++)
            {
                Zone zone = plan.ZoneRegions[z];
                if (!zone.HasLandmark || zone.LandmarkKind == FacilityKind.None) continue;
                landmarks++;

                Vector2 dims = ZoneFill.LandmarkFootprint(zone.LandmarkKind);
                float expected = dims.x * dims.y;

                float hallArea = 0f;
                for (int i = 0; i < plan.Rooms.Count; i++)
                {
                    Room room = plan.Rooms[i];
                    if (room.ZoneIndex != z) continue;
                    if (room.Facility != zone.LandmarkKind) continue;
                    hallArea += RoomShape.OutlineArea(room.Outline);
                }
                Assert.GreaterOrEqual(hallArea, expected * 0.9f - 0.5f,
                    Tag(seed) + "区域 " + z + "（" + zone.LandmarkKind + "）大厅面积 " + hallArea.ToString("F1")
                    + "㎡ < 下限 90%（" + expected.ToString("F1") + "㎡）");

                bool found = false;
                for (int i = 0; i < plan.Landmarks.Count; i++)
                {
                    Landmark lm = plan.Landmarks[i];
                    if (lm.ZoneIndex != z) continue;
                    if (lm.Kind != zone.LandmarkKind) continue;
                    if (lm.Outline == null || lm.Outline.Length < 3) continue;
                    found = true;
                }
                Assert.IsTrue(found, Tag(seed) + "区域 " + z + " 没有登记对应的 Landmark");
            }

            Assert.GreaterOrEqual(landmarks, 1, Tag(seed) + "没有任何带地标的区域可测");
        }

        // ------------------------------------------------------------ 6. 区内走廊接边界走廊

        [Test]
        public void Fill_ZoneCorridorsAttachToBoundaryCorridors([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            Assert.Greater(plan.ZoneBoundaries.Count, 0, Tag(seed) + "没有边界走廊");

            int checkedZones = 0;
            for (int z = 0; z < plan.ZoneRegions.Count; z++)
            {
                Zone zone = plan.ZoneRegions[z];
                if (GrammarOf(zone).CorridorSpacing <= 0f) continue;
                checkedZones++;

                List<Corridor> mine = new List<Corridor>();
                for (int i = 0; i < plan.Corridors.Count; i++)
                {
                    Corridor c = plan.Corridors[i];
                    if (!IsZoneCorridor(c)) continue;
                    if (ZoneOfCorridor(plan, c) != z) continue;
                    mine.Add(c);
                }

                Assert.Greater(mine.Count, 0, Tag(seed) + "区域 " + z + "（" + zone.Grammar + "，spacing "
                    + GrammarOf(zone).CorridorSpacing + "）没有区内走廊");

                // cal3：走廊是"带网"，只有真正贴到区域边界的那几片能接上边界走廊；
                // 内段（被凸块切开）一般和同带的相邻片首尾相接，但 Carve 的让边残条会截断个别的片段，
                // 所以允许少量死胡同（≤25%），要求是：每区至少一片接出去，且大部分片是连通的。
                int attached = 0;
                int onEdge = 0;
                bool[] attachedFlag = new bool[mine.Count];
                bool[] edgeFlag = new bool[mine.Count];
                for (int i = 0; i < mine.Count; i++)
                {
                    attachedFlag[i] = AttachesToBoundary(plan, mine[i]);
                    edgeFlag[i] = !attachedFlag[i] && EndsOnPieceEdge(zone, mine[i]);
                    if (attachedFlag[i]) attached++;
                    else if (edgeFlag[i]) onEdge++;
                }

                // 死胡同按"连通分量"算：同一分量里只要有一片接到边界走廊、或有端头停在区域边界，
                // 整条支廊就是可达的；剩下那些整体悬空的分量才算死胡同。
                int[] parent = new int[mine.Count];
                for (int i = 0; i < parent.Length; i++) parent[i] = i;
                for (int i = 0; i < mine.Count; i++)
                {
                    for (int j = i + 1; j < mine.Count; j++)
                    {
                        if (!PolyGeom.FindSharedEdge(mine[i].Outline, mine[j].Outline, 0.2f, 1f).HasValue) continue;
                        int ri = Find(parent, i);
                        int rj = Find(parent, j);
                        if (ri != rj) parent[ri] = rj;
                    }
                }
                int loose = 0;
                System.Text.StringBuilder looseInfo = new System.Text.StringBuilder();
                for (int i = 0; i < mine.Count; i++)
                {
                    if (Find(parent, i) != i) continue;
                    bool reachable = false;
                    for (int j = 0; j < mine.Count; j++)
                    {
                        if (Find(parent, j) != i) continue;
                        if (attachedFlag[j] || edgeFlag[j]) { reachable = true; break; }
                    }
                    if (reachable) continue;
                    for (int j = 0; j < mine.Count; j++)
                    {
                        if (Find(parent, j) != i) continue;
                        // 短于 8m 的孤立支廊段是"端头收尾"的小舌头，不算死胡同。
                        if (mine[j].Length < 8f) continue;
                        loose++;
                        looseInfo.Append(" [").Append(j)
                            .Append(" ").Append(mine[j].Role)
                            .Append(" L=").Append(mine[j].Length.ToString("F1"))
                            .Append(" W=").Append(mine[j].Width.ToString("F1"))
                            .Append("]");
                    }
                }
                Assert.LessOrEqual(loose, Mathf.CeilToInt(mine.Count * 0.25f),
                    Tag(seed) + "区域 " + z + " 有太多既不接边界也不接邻片的死胡同走廊："
                    + looseInfo);
                // cal4：Carve 的让边残条会让个别区域的凸块离边界走廊有 1–2m 的缝，
                // 这种区没法"贴"边界走廊，只要求它的走廊端头真的停在区域边界（下一包的过渡带会从缝里挖进来）。
                if (ZoneTouchesBoundary(plan, zone))
                {
                    Assert.IsTrue(attached > 0 || onEdge > 0, Tag(seed) + "区域 " + z
                        + " 的走廊网既没接到边界走廊，也没有端头停在区域边界上");
                }
                else
                {
                    Assert.Greater(onEdge, 0, Tag(seed) + "区域 " + z
                        + " 既不接边界走廊，也没有走廊端头停在区域边界上");
                }
            }
            Assert.Greater(checkedZones, 0, Tag(seed) + "没有 CorridorSpacing > 0 的区域可测");
        }

        // ------------------------------------------------------------ 7. 走廊帧

        [Test]
        public void Fill_CorridorsHaveConsistentFrames([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            Assert.Greater(plan.Corridors.Count, 0, Tag(seed) + "没有生成任何区内走廊/环廊");
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                Corridor c = plan.Corridors[i];
                string tag = Tag(seed) + "走廊 " + i + "（" + c.Role + "）";

                Assert.IsTrue(PolyGeom.IsCcw(c.Outline), tag + " Outline 不是 CCW");
                RectF b = PolyGeom.BoundsOf(c.Outline);
                Assert.AreEqual(b.X, c.Rect.X, 1e-2f, tag + " Rect.X 与 Outline 的 AABB 不一致");
                Assert.AreEqual(b.Y, c.Rect.Y, 1e-2f, tag + " Rect.Y 与 Outline 的 AABB 不一致");
                Assert.AreEqual(b.W, c.Rect.W, 1e-2f, tag + " Rect.W 与 Outline 的 AABB 不一致");
                Assert.AreEqual(b.H, c.Rect.H, 1e-2f, tag + " Rect.H 与 Outline 的 AABB 不一致");

                Assert.AreEqual(1f, c.Dir.magnitude, 1e-3f, tag + " Dir 不是单位向量");
                Assert.Greater(c.Length, 0f, tag + " Length 非正");
                Assert.Greater(c.Width, 0f, tag + " Width 非正");
                Assert.GreaterOrEqual(c.Length, c.Width - 1e-2f, tag + " Length < Width（长轴口径不一致）");
                Assert.AreEqual(Mathf.Atan2(c.Dir.y, c.Dir.x), c.Yaw, 1e-3f, tag + " Yaw 与 Dir 不一致");

                if (c.Role == CorridorRole.ZoneMain)
                {
                    Assert.IsTrue(c.Main, tag + " ZoneMain 的 Main 应为 true");
                    Assert.AreEqual(ZoneFill.ZoneMainWidth, c.Width, 1.5f, tag + " ZoneMain 宽度偏离 4.8m 口径");
                }
                else if (c.Role == CorridorRole.ZoneSub)
                {
                    Assert.IsFalse(c.Main, tag + " ZoneSub 的 Main 应为 false");
                    Assert.AreEqual(2.7f, c.Width, 0.8f, tag + " ZoneSub 宽度偏离 2.7m 口径");
                }
                else
                {
                    Assert.AreEqual(CorridorRole.LandmarkRing, c.Role, tag + "出现了非预期角色");
                    Assert.IsFalse(c.Main, tag + " LandmarkRing 的 Main 应为 false");
                }
            }
        }

        // ------------------------------------------------------------ 8. 房间帧

        [Test]
        public void Fill_RoomsHaveConsistentFrames([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            Assert.Greater(plan.Rooms.Count, 0, Tag(seed) + "没有生成任何房间");
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                string tag = Tag(seed) + "房间 " + i;

                Assert.IsTrue(room.Type == RoomType.Normal || room.Type == RoomType.Riser
                        || room.Type == RoomType.Storage,
                    tag + " Type 只能是 Normal / Riser / Storage，实际 " + room.Type);
                if (room.Type == RoomType.Storage)
                {
                    // cal5：Storage = 临街但过不了办公房形状的畸形小间（≥12㎡、内切 ≥2.6m），必须能开门。
                    float storageArea = RoomShape.OutlineArea(room.Outline);
                    Assert.Less(storageArea, 150f + 1e-3f,
                        tag + " Storage 只承接 <150㎡ 的畸形小间，实际 " + storageArea.ToString("F1") + "㎡");
                    Assert.GreaterOrEqual(PolyGeom.InscribedWidth(room.Outline),
                        ZoneFill.MinNormalRoomWidth - 1e-2f, tag + " Storage 内切宽度不足");
                    Assert.AreEqual(FacilityKind.Storage, room.Facility, tag + " Storage 房的 Facility 应为 Storage");
                }
                else if (room.Type == RoomType.Riser)
                {
                    float riserArea = RoomShape.OutlineArea(room.Outline);
                    // cal5：Riser 只允许是小碎块（<150㎡），且必须满足"面积<56 或 形状不过 或 无临街"之一。
                    bool service = riserArea < 150f + 1e-3f
                        && (riserArea < ZoneFill.MinNormalRoomArea - 1e-3f
                            || !ZoneFill.RoomShapeOk(room.Outline)
                            || !HasAnyFrontage(plan, room, stats));
                    Assert.IsTrue(service, tag + " Riser 只允许是 <150㎡ 且开不了门/形状不够的降级房，实际 "
                        + riserArea.ToString("F1") + "㎡ / 内切宽 "
                        + PolyGeom.InscribedWidth(room.Outline).ToString("F2") + "m");
                    Assert.AreEqual(FacilityKind.Riser, room.Facility, tag + " Riser 房的 Facility 应为 Riser");
                }
                else
                {
                    PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(room.Outline);
                    float normalArea = RoomShape.OutlineArea(room.Outline);
                    Assert.GreaterOrEqual(normalArea, ZoneFill.MinNormalRoomArea - 1e-3f,
                        tag + " Normal 房必须 ≥ 56㎡");
                    Assert.AreNotEqual(FacilityKind.None, room.Facility, tag + " Facility 不应为 None");
                    // 地标大厅允许窄长（不受办公房 8m×30m/1:3 的约束），普通办公房必须过完整形状口径。
                    if (room.Facility == FacilityKind.Office || room.Facility == FacilityKind.None)
                    {
                        float inscribed = PolyGeom.InscribedWidth(room.Outline);
                        Assert.GreaterOrEqual(inscribed,
                            ZoneFill.MinRoomShortSideFor(normalArea) - 1e-2f,
                            tag + " Normal 房内切宽度低于可住下限");
                        Assert.IsTrue(ZoneFill.RoomShapeOk(room.Outline),
                            tag + " Normal 办公房形状不合口径（内切宽 " + inscribed.ToString("F2")
                            + "m，长边 " + Mathf.Max(fit.Length, fit.Width).ToString("F2") + "m）");
                    }
                    else
                    {
                        Assert.GreaterOrEqual(Mathf.Min(fit.Length, fit.Width), ZoneFill.MinNormalRoomWidth - 1e-2f,
                            tag + " 地标大厅短边过窄");
                    }
                }
                Assert.IsFalse(float.IsNaN(room.Yaw), tag + " Yaw 是 NaN");
                Assert.IsTrue(PolyGeom.IsCcw(room.Outline), tag + " Outline 不是 CCW");
                Assert.Greater(RoomShape.OutlineArea(room.Outline), 0.5f, tag + " 面积过小");

                RectF b = PolyGeom.BoundsOf(room.Outline);
                Assert.AreEqual(b.X, room.Rect.X, 1e-2f, tag + " Rect.X 与 Outline 的 AABB 不一致");
                Assert.AreEqual(b.Y, room.Rect.Y, 1e-2f, tag + " Rect.Y 与 Outline 的 AABB 不一致");
                Assert.AreEqual(b.W, room.Rect.W, 1e-2f, tag + " Rect.W 与 Outline 的 AABB 不一致");
                Assert.AreEqual(b.H, room.Rect.H, 1e-2f, tag + " Rect.H 与 Outline 的 AABB 不一致");
            }
        }

        // ------------------------------------------------------------ 9. 跳过碎片上限

        [Test]
        public void Fill_SkippedFragmentsAreBounded([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            Build(seed, out stats);

            for (int i = 0; i < stats.Count; i++)
            {
                ZoneFill.ZoneFillStats s = stats[i];
                Assert.GreaterOrEqual(s.SkippedArea, -1e-3f, Tag(seed) + "区域 " + s.ZoneIndex + " SkippedArea 为负");
                if (s.PieceArea < 1f) continue;
                float ratio = s.SkippedArea / s.PieceArea;
                Assert.LessOrEqual(ratio, 0.01f + 1e-4f,
                    Tag(seed) + "区域 " + s.ZoneIndex + " 跳过碎片 " + s.SkippedArea.ToString("F2")
                    + "㎡ / " + s.PieceArea.ToString("F1") + "㎡ = " + (ratio * 100f).ToString("F2") + "% 超过 1%");
            }
        }

        // ------------------------------------------------------------ 10. 确定性

        [Test]
        public void Fill_SameSeedIsDeterministic([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan first = Build(seed, out stats);

            List<ZoneFill.ZoneFillStats> again;
            FloorPlan second = BuildFresh(seed, out again);

            Assert.AreEqual(first.Rooms.Count, second.Rooms.Count, Tag(seed) + "两次 Fill 房间数不同");
            Assert.AreEqual(first.Corridors.Count, second.Corridors.Count, Tag(seed) + "两次 Fill 走廊数不同");
            Assert.AreEqual(first.Landmarks.Count, second.Landmarks.Count, Tag(seed) + "两次 Fill 地标数不同");

            for (int i = 0; i < first.Rooms.Count; i++)
            {
                Room a = first.Rooms[i];
                Room b = second.Rooms[i];
                Assert.AreEqual(a.Outline.Length, b.Outline.Length, Tag(seed) + "房间 " + i + " 顶点数不同");
                for (int k = 0; k < a.Outline.Length; k++)
                {
                    Assert.AreEqual(a.Outline[k].x, b.Outline[k].x, 1e-4f, Tag(seed) + "房间 " + i + " 顶点 " + k + " x 不稳定");
                    Assert.AreEqual(a.Outline[k].y, b.Outline[k].y, 1e-4f, Tag(seed) + "房间 " + i + " 顶点 " + k + " y 不稳定");
                }
                Assert.AreEqual(a.Yaw, b.Yaw, 1e-4f, Tag(seed) + "房间 " + i + " Yaw 不稳定");
                Assert.AreEqual(a.Facility, b.Facility, Tag(seed) + "房间 " + i + " Facility 不稳定");
            }

            for (int i = 0; i < first.Corridors.Count; i++)
            {
                Corridor a = first.Corridors[i];
                Corridor b = second.Corridors[i];
                Assert.AreEqual(a.Role, b.Role, Tag(seed) + "走廊 " + i + " Role 不稳定");
                Assert.AreEqual(a.Outline.Length, b.Outline.Length, Tag(seed) + "走廊 " + i + " 顶点数不同");
                for (int k = 0; k < a.Outline.Length; k++)
                {
                    Assert.AreEqual(a.Outline[k].x, b.Outline[k].x, 1e-4f, Tag(seed) + "走廊 " + i + " 顶点 " + k + " x 不稳定");
                    Assert.AreEqual(a.Outline[k].y, b.Outline[k].y, 1e-4f, Tag(seed) + "走廊 " + i + " 顶点 " + k + " y 不稳定");
                }
            }

            Assert.AreEqual(stats.Count, again.Count, Tag(seed) + "两次 Fill 的统计条数不同");
            for (int i = 0; i < stats.Count && i < again.Count; i++)
            {
                Assert.AreEqual(stats[i].Rooms, again[i].Rooms, Tag(seed) + "区域 " + i + " 房间数不稳定");
                Assert.AreEqual(stats[i].Corridors, again[i].Corridors, Tag(seed) + "区域 " + i + " 走廊数不稳定");
                Assert.AreEqual(stats[i].CoveredArea, again[i].CoveredArea, 1e-2f, Tag(seed) + "区域 " + i + " 覆盖面积不稳定");
            }
        }

        // ------------------------------------------------------------ 11. 统计自洽

        [Test]
        public void Fill_StatsCoverEveryZone([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            Assert.AreEqual(plan.ZoneRegions.Count, stats.Count, Tag(seed) + "统计条数 ≠ 区域数");

            int rooms = 0;
            int corridors = 0;
            for (int i = 0; i < stats.Count; i++)
            {
                rooms += stats[i].Rooms;
                corridors += stats[i].Corridors;

                float pieceArea = 0f;
                Zone zone = plan.ZoneRegions[stats[i].ZoneIndex];
                if (zone.Pieces != null)
                    for (int k = 0; k < zone.Pieces.Count; k++) pieceArea += PolyGeom.Area(zone.Pieces[k]);
                Assert.AreEqual(pieceArea, stats[i].PieceArea, 0.5f,
                    Tag(seed) + "区域 " + i + " 的 PieceArea 统计与 Pieces 实际面积不符");
            }
            Assert.AreEqual(plan.Rooms.Count, rooms, Tag(seed) + "统计房间数之和不等于 plan.Rooms");
            Assert.AreEqual(plan.Corridors.Count, corridors, Tag(seed) + "统计走廊数之和不等于 plan.Corridors");
        }

        // ------------------------------------------------------------ 12. 追加而非清空

        [Test]
        public void Fill_DoesNotClearExistingContent()
        {
            int seed = 7;
            FloorSpec spec = FloorSpec.Default(seed);
            FloorPlan plan = FloorGenerator.Generate(spec);
            plan.Rooms.Clear();
            plan.Corridors.Clear();
            plan.Landmarks.Clear();
            ZonePartition.Split(plan, spec, new System.Random(unchecked(seed * 4517 + 97)), RaidThemePlan.Draw(seed));
            ZoneConnect.Carve(plan, new System.Random(unchecked(seed * 4517 + 97)));

            // 调用方预先放进来的房间/走廊必须原样保留
            Room marker = new Room();
            marker.Outline = PolyGeom.RectPoly(new RectF(-900f, -900f, 2f, 2f));
            marker.Rect = PolyGeom.BoundsOf(marker.Outline);
            marker.ZoneIndex = 0;
            marker.Type = RoomType.Normal;
            marker.Facility = FacilityKind.Office;
            plan.Rooms.Add(marker);

            Corridor pre = new Corridor();
            pre.Outline = PolyGeom.RectPoly(new RectF(-900f, -905f, 2f, 2f));
            pre.Rect = PolyGeom.BoundsOf(pre.Outline);
            pre.Dir = Vector2.right;
            pre.Length = 2f;
            pre.Width = 2f;
            pre.Role = CorridorRole.ZoneSub;
            plan.Corridors.Add(pre);

            ZoneFill.Fill(plan, spec, new System.Random(unchecked(seed * 7919 + 11)));

            Assert.Greater(plan.Rooms.Count, 1, "Fill 之后房间数没有增加");
            Assert.Greater(plan.Corridors.Count, 1, "Fill 之后走廊数没有增加");

            bool roomKept = false;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room r = plan.Rooms[i];
                if (r.Rect.X > -901f && r.Rect.X < -899f && r.Facility == FacilityKind.Office) roomKept = true;
            }
            Assert.IsTrue(roomKept, "Fill 清掉了调用方已有的房间");

            bool corridorKept = false;
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                Corridor c = plan.Corridors[i];
                if (c.Role == CorridorRole.ZoneSub && c.Rect.X > -901f && c.Rect.X < -899f) corridorKept = true;
            }
            Assert.IsTrue(corridorKept, "Fill 清掉了调用方已有的走廊");
        }

        static int RoleIdx(CorridorRole role)
        {
            switch (role)
            {
                case CorridorRole.ZoneMain: return 0;
                case CorridorRole.ZoneSub: return 1;
                case CorridorRole.Boundary: return 2;
                case CorridorRole.LandmarkRing: return 3;
                default: return -1;
            }
        }
    }
}
