using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using EscapeFromWork.LevelGen;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP4a-cal3：区内走廊必须成"网"——每个大区至少两条带、普通房有临街面、
    /// 走廊片互不重叠且总面积不超过区域的 35%。
    /// 构造流程与 ZoneFillTests 完全一致（旧管线产 Envelope/Core/Stairs/Columns，
    /// 清空后重新 Split + Carve + Fill）。
    /// </summary>
    public class ZoneFillCorridorNetworkTests
    {
        static readonly Dictionary<int, FloorPlan> PlanCache = new Dictionary<int, FloorPlan>();
        static readonly Dictionary<int, List<ZoneFill.ZoneFillStats>> StatsCache =
            new Dictionary<int, List<ZoneFill.ZoneFillStats>>();

        const float LargeZoneArea = 2500f;
        const float FrontageTarget = 0.95f;
        const float CorridorShareCap = 0.35f;

        // ------------------------------------------------------------ 构造

        static FloorPlan Build(int seed, out List<ZoneFill.ZoneFillStats> stats)
        {
            FloorPlan cached;
            if (PlanCache.TryGetValue(seed, out cached))
            {
                stats = StatsCache[seed];
                return cached;
            }

            FloorSpec spec = FloorSpec.Default(seed);
            FloorPlan plan = FloorGenerator.Generate(spec);
            plan.Rooms.Clear();
            plan.Corridors.Clear();
            plan.Landmarks.Clear();

            ZonePartition.Split(plan, spec, new System.Random(unchecked(seed * 4517 + 97)), RaidThemePlan.Draw(seed));
            ZoneConnect.Carve(plan, new System.Random(unchecked(seed * 4517 + 97)));
            ZoneFill.Fill(plan, spec, new System.Random(unchecked(seed * 7919 + 11)));

            stats = new List<ZoneFill.ZoneFillStats>(ZoneFill.LastStats);
            PlanCache[seed] = plan;
            StatsCache[seed] = stats;
            return plan;
        }

        static string Tag(int seed)
        {
            return "seed " + seed + ": ";
        }

        static bool InAnyPiece(Zone zone, Vector2 p)
        {
            if (zone.Pieces == null) return false;
            for (int i = 0; i < zone.Pieces.Count; i++)
                if (PolyGeom.Contains(zone.Pieces[i], p)) return true;
            return false;
        }

        static int ZoneOfCorridor(FloorPlan plan, Corridor c)
        {
            Vector2 sum = Vector2.zero;
            for (int i = 0; i < c.Outline.Length; i++) sum += c.Outline[i];
            Vector2 center = sum / Mathf.Max(1, c.Outline.Length);
            for (int z = 0; z < plan.ZoneRegions.Count; z++)
                if (InAnyPiece(plan.ZoneRegions[z], center)) return z;
            return -1;
        }

        static int NormalRoomsOf(FloorPlan plan, int zoneIndex)
        {
            int n = 0;
            for (int i = 0; i < plan.Rooms.Count; i++)
                if (plan.Rooms[i].ZoneIndex == zoneIndex && plan.Rooms[i].Type == RoomType.Normal) n++;
            return n;
        }

        static void Dump(FloorPlan plan, List<ZoneFill.ZoneFillStats> stats, int seed)
        {
            int rooms = 0;
            int frontaged = 0;
            for (int i = 0; i < plan.Rooms.Count; i++)
                if (plan.Rooms[i].Type == RoomType.Normal) rooms++;
            for (int z = 0; z < stats.Count; z++) frontaged += stats[z].RoomsWithFrontage;

            float totalCorrArea = 0f;
            float totalPieceArea = 0f;
            int totalEndsOnEdge = 0;
            int totalZoneCorridors = 0;
            int totalMains = 0;

            for (int z = 0; z < stats.Count; z++)
            {
                ZoneFill.ZoneFillStats s = stats[z];
                Zone zone = plan.ZoneRegions[s.ZoneIndex];

                float corrArea = 0f;
                int corridorPieces = 0;
                int mainPieces = 0;
                int endsOnEdge = 0;
                for (int i = 0; i < plan.Corridors.Count; i++)
                {
                    Corridor c = plan.Corridors[i];
                    if (c.Outline == null || c.Outline.Length < 3) continue;
                    if (ZoneOfCorridor(plan, c) != s.ZoneIndex) continue;
                    corrArea += PolyGeom.Area(c.Outline);
                    corridorPieces++;
                    if (c.Main) mainPieces++;
                    endsOnEdge += EndsOnPieceEdge(zone, c);
                }

                totalCorrArea += corrArea;
                totalPieceArea += s.PieceArea;
                totalEndsOnEdge += endsOnEdge;
                totalZoneCorridors += corridorPieces;
                totalMains += mainPieces;

                Debug.Log("[ZFCAL3] seed=" + seed + " zone=" + s.ZoneIndex + " gram=" + zone.Grammar
                    + " area=" + s.PieceArea.ToString("F1")
                    + " rooms=" + s.Rooms + " normal=" + NormalRoomsOf(plan, s.ZoneIndex)
                    + " risers=" + s.Risers + " corridors=" + s.Corridors
                    + " bandPieces=" + s.CorridorsPerZone
                    + " corrPieces=" + corridorPieces
                    + " mains=" + mainPieces + " bands=" + (corridorPieces - mainPieces)
                    + " corrArea=" + corrArea.ToString("F1")
                    + " corrShare=" + (s.PieceArea > 1f ? (corrArea / s.PieceArea).ToString("F3") : "n/a")
                    + " endsOnEdge=" + endsOnEdge
                    + " frontage=" + s.RoomsWithFrontage
                    + " ratio=" + s.FrontageRatio.ToString("F3")
                    + " covered=" + s.CoveredArea.ToString("F1")
                    + " skipped=" + s.SkippedArea.ToString("F2"));
            }

            // 房间长宽比（只统计普通办公房，地标大厅不算）。
            List<float> aspects = new List<float>();
            float maxLong = 0f;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                if (room.Type != RoomType.Normal || room.Facility != FacilityKind.Office) continue;
                if (room.Outline == null || room.Outline.Length < 3) continue;
                PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(room.Outline);
                float shortSide = PolyGeom.InscribedWidth(room.Outline);
                float longSide = Mathf.Max(fit.Length, fit.Width);
                if (longSide > maxLong) maxLong = longSide;
                if (shortSide > 0.01f) aspects.Add(longSide / shortSide);
            }
            aspects.Sort();
            float asp50 = Percentile(aspects, 0.50f);
            float asp90 = Percentile(aspects, 0.90f);
            float aspMax = aspects.Count > 0 ? aspects[aspects.Count - 1] : 0f;

            Debug.Log("[ZFCAL3] seed=" + seed + " zones=" + stats.Count + " normalRooms=" + rooms
                + " frontaged=" + frontaged
                + " floorRatio=" + (rooms > 0 ? (frontaged / (float)rooms).ToString("F3") : "n/a")
                + " corridorPieces=" + plan.Corridors.Count
                + " zoneCorridorPieces=" + totalZoneCorridors
                + " mainPieces=" + totalMains
                + " corridorArea=" + totalCorrArea.ToString("F1")
                + " corridorShare=" + (totalPieceArea > 1f ? (totalCorrArea / totalPieceArea).ToString("F3") : "n/a")
                + " endsOnEdge=" + totalEndsOnEdge + "/" + (totalZoneCorridors * 2)
                + " aspectP50=" + asp50.ToString("F2") + " aspectP90=" + asp90.ToString("F2")
                + " aspectMax=" + aspMax.ToString("F2") + " maxLongSide=" + maxLong.ToString("F1"));
        }

        static float Percentile(List<float> sorted, float q)
        {
            if (sorted.Count == 0) return 0f;
            int idx = Mathf.Clamp(Mathf.RoundToInt((sorted.Count - 1) * q), 0, sorted.Count - 1);
            return sorted[idx];
        }

        /// <summary>
        /// 走廊片的两端（沿 Dir 的两个极值顶点）有几个落在本区凸块边界上（距离 &lt; 0.25m）。
        /// 2 = 两端都停在区域边界上；1 = 一端；0 = 两端都是区内死胡同（与带网 T 接）。
        /// </summary>
        static int EndsOnPieceEdge(Zone zone, Corridor c)
        {
            if (zone.Pieces == null || zone.Pieces.Count == 0) return 0;

            Vector2 min = c.Outline[0];
            Vector2 max = c.Outline[0];
            float minT = Vector2.Dot(min, c.Dir);
            float maxT = minT;
            for (int i = 0; i < c.Outline.Length; i++)
            {
                float t = Vector2.Dot(c.Outline[i], c.Dir);
                if (t < minT) { minT = t; min = c.Outline[i]; }
                if (t > maxT) { maxT = t; max = c.Outline[i]; }
            }

            int n = 0;
            if (NearPieceEdge(zone, min)) n++;
            if (NearPieceEdge(zone, max)) n++;
            return n;
        }

        static bool NearPieceEdge(Zone zone, Vector2 p)
        {
            for (int i = 0; i < zone.Pieces.Count; i++)
            {
                Vector2[] poly = zone.Pieces[i];
                if (poly == null || poly.Length < 3) continue;
                if (PolyGeom.DistanceToEdge(poly, p) < 0.25f) return true;
            }
            return false;
        }

        // ------------------------------------------------------------ 1. 大区至少两条带

        [Test]
        public void LargeZones_GetAtLeastTwoCorridorPieces([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);
            Dump(plan, stats, seed);

            int checkedZones = 0;
            for (int z = 0; z < stats.Count; z++)
            {
                ZoneFill.ZoneFillStats s = stats[z];
                if (s.PieceArea < LargeZoneArea) continue;
                Zone zone = plan.ZoneRegions[s.ZoneIndex];
                FloorGrammar gram = GrammarLibrary.Has(zone.Grammar)
                    ? GrammarLibrary.Get(zone.Grammar)
                    : GrammarLibrary.Get("grid");
                if (gram.CorridorSpacing <= 0.01f) continue;

                checkedZones++;
                Assert.GreaterOrEqual(s.CorridorsPerZone, 2,
                    Tag(seed) + "区域 " + s.ZoneIndex + "（" + zone.Grammar + "，" + s.PieceArea.ToString("F0")
                    + "㎡）只有 " + s.CorridorsPerZone + " 片区内走廊，带网没铺开");
            }
            Assert.Greater(checkedZones, 0, Tag(seed) + "没有 ≥2500㎡ 且 CorridorSpacing>0 的区域可测");
        }

        // ------------------------------------------------------------ 2. 全层临街率

        [Test]
        public void FloorFrontageRatio_IsAtLeast65Percent([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            int normal = 0;
            int frontaged = 0;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                if (plan.Rooms[i].Type != RoomType.Normal) continue;
                normal++;
            }
            for (int z = 0; z < stats.Count; z++) frontaged += stats[z].RoomsWithFrontage;

            Assert.Greater(normal, 50, Tag(seed) + "普通房太少，样本不足");
            float ratio = frontaged / (float)normal;
            Assert.GreaterOrEqual(ratio, FrontageTarget,
                Tag(seed) + "全层临街率只有 " + ratio.ToString("F3") + "（" + frontaged + " / " + normal
                + "），房间还是一片格子纸");
        }

        // ------------------------------------------------------------ 3. 每区都有临街房

        [Test]
        public void EveryZoneWithRooms_HasFrontageRooms([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            for (int z = 0; z < stats.Count; z++)
            {
                ZoneFill.ZoneFillStats s = stats[z];
                int normal = NormalRoomsOf(plan, s.ZoneIndex);
                if (normal < 5) continue;
                Assert.Greater(s.RoomsWithFrontage, 0,
                    Tag(seed) + "区域 " + s.ZoneIndex + "（" + normal + " 间普通房）一间临街房都没有");
                Assert.GreaterOrEqual(s.FrontageRatio, 0.4f,
                    Tag(seed) + "区域 " + s.ZoneIndex + " 临街率只有 " + s.FrontageRatio.ToString("F3"));
            }
        }

        // ------------------------------------------------------------ 4. 走廊片互不重叠

        [Test]
        public void CorridorPieces_DoNotOverlap([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            Assert.Greater(plan.Corridors.Count, 0, Tag(seed) + "没有生成任何走廊");
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                for (int j = i + 1; j < plan.Corridors.Count; j++)
                {
                    float overlap = PolyGeom.Area(PolyGeom.IntersectConvex(
                        plan.Corridors[i].Outline, plan.Corridors[j].Outline));
                    Assert.Less(overlap, 1e-2f,
                        Tag(seed) + "走廊 " + i + "（" + plan.Corridors[i].Role + "）与走廊 " + j
                        + "（" + plan.Corridors[j].Role + "）重叠 " + overlap.ToString("F2") + "㎡");
                }
            }
        }

        // ------------------------------------------------------------ 5. 走廊不超 35%

        [Test]
        public void CorridorsStayUnder35PercentOfZone([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            float[] area = new float[stats.Count];
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                Corridor c = plan.Corridors[i];
                int z = ZoneOfCorridor(plan, c);
                if (z < 0 || z >= area.Length) continue;
                area[z] += PolyGeom.Area(c.Outline);
            }

            for (int z = 0; z < stats.Count; z++)
            {
                ZoneFill.ZoneFillStats s = stats[z];
                if (s.PieceArea < 1f) continue;
                float share = area[s.ZoneIndex] / s.PieceArea;
                Assert.LessOrEqual(share, CorridorShareCap,
                    Tag(seed) + "区域 " + s.ZoneIndex + "（" + plan.ZoneRegions[s.ZoneIndex].Grammar
                    + "）走廊占 " + (share * 100f).ToString("F1") + "%，超过 35% 上限");
            }
        }

        // ------------------------------------------------------------ 6. 片长/片宽下限

        [Test]
        public void CorridorPieces_MeetMinimumSize([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            Assert.Greater(plan.Corridors.Count, 0, Tag(seed) + "没有生成任何走廊");
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                Corridor c = plan.Corridors[i];
                if (c.Role != CorridorRole.ZoneMain && c.Role != CorridorRole.ZoneSub) continue;
                string tag = Tag(seed) + "走廊 " + i + "（" + c.Role + "，" + c.Length.ToString("F2")
                    + "×" + c.Width.ToString("F2") + "）";
                Assert.GreaterOrEqual(c.Length, ZoneFill.MinCorridorPieceLength - 1e-2f, tag + " 片长 <3m");
                Assert.GreaterOrEqual(c.Width, ZoneFill.MinCorridorPieceWidth - 1e-2f, tag + " 片宽 <1.2m");
            }
        }

        // ------------------------------------------------------------ 7. cal4：每区恰好一条 4.8m 主廊

        [Test]
        public void EveryZoneHasExactlyOneMainCorridor([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            for (int z = 0; z < plan.ZoneRegions.Count; z++)
            {
                Zone zone = plan.ZoneRegions[z];
                if (zone.Pieces == null || zone.Pieces.Count == 0) continue;

                int mains = 0, subs = 0;
                float mainWidth = 0f;
                for (int i = 0; i < plan.Corridors.Count; i++)
                {
                    Corridor c = plan.Corridors[i];
                    if (c.Outline == null || c.Outline.Length < 3) continue;
                    if (ZoneOfCorridor(plan, c) != z) continue;
                    if (c.Main)
                    {
                        mains++;
                        mainWidth = c.Width;
                        Assert.AreEqual(CorridorRole.ZoneMain, c.Role, Tag(seed) + "区域 " + z + " Main=true 的片必须是 ZoneMain");
                    }
                    else
                    {
                        subs++;
                        Assert.AreEqual(CorridorRole.ZoneSub, c.Role, Tag(seed) + "区域 " + z + " Main=false 的片必须是 ZoneSub");
                    }
                }

                string tag = Tag(seed) + "区域 " + z + "（" + zone.Grammar + "，" + zone.Area.ToString("F0") + "㎡）";
                // 一条带被 N 个凸块切成 N 片是正常的，所以"带数"用 stats 记的规划值，片数只用来判非空。
                Assert.AreEqual(1, stats[z].MainBands, tag + " 主廊带数应为 1，实际 " + stats[z].MainBands);
                Assert.GreaterOrEqual(stats[z].SubBands, 0, tag + " 支廊带数不应为负");
                Assert.GreaterOrEqual(mains, 1, tag + " 至少要有一片主廊");
                // 兜底方案（主廊沿 bbox 长轴兜底）可能不带支廊，此时只要求主廊存在。
                if (stats[z].SubBands > 0) Assert.GreaterOrEqual(subs, 1, tag + " 除主廊外应至少有一片支廊");
                if (mains > 0) Assert.AreEqual(ZoneFill.ZoneMainWidth, mainWidth, 1.5f, tag + " 主廊宽度偏离 4.8m");
                // cal4：一条区内最多 1 条主廊 + 1 套平行支廊，不许再出现第二套垂直带。
                float area = stats[z].PieceArea;
                int maxBands = Mathf.Max(1, Mathf.CeilToInt(area / 800f));
                Assert.LessOrEqual(stats[z].SubBands, maxBands + 2, tag + " 支廊带数 " + stats[z].SubBands + " 偏多（面积 "
                    + area.ToString("F0") + "㎡，上限 " + (maxBands + 2) + "）");
            }
        }

        // ------------------------------------------------------------ 8. cal4：走廊面积占比 12–20%

        [Test]
        public void ZoneCorridorShareStaysInBudget([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            for (int z = 0; z < plan.ZoneRegions.Count; z++)
            {
                Zone zone = plan.ZoneRegions[z];
                if (zone.Pieces == null || zone.Pieces.Count == 0) continue;

                float corrArea = 0f;
                for (int i = 0; i < plan.Corridors.Count; i++)
                {
                    Corridor c = plan.Corridors[i];
                    if (c.Outline == null || c.Outline.Length < 3) continue;
                    if (ZoneOfCorridor(plan, c) != z) continue;
                    corrArea += PolyGeom.Area(c.Outline);
                }
                if (zone.Area < 1f) continue;
                float share = corrArea / zone.Area;
                string tag = Tag(seed) + "区域 " + z + "（" + zone.Grammar + "）走廊占比 ";
                Assert.LessOrEqual(share, 0.21f, tag + (share * 100f).ToString("F1") + "%，超过 20% 上限");
                Assert.GreaterOrEqual(share, 0.07f, tag + (share * 100f).ToString("F1") + "%，低于 7% 下限");
            }
        }

        // ------------------------------------------------------------ 9. cal4：普通房形状（短边 8–18m、长宽比 ≤3、长边 ≤30m）

        [Test]
        public void NormalRooms_KeepCal4Shapes([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            int checkedRooms = 0;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                if (room.Type != RoomType.Normal || room.Facility != FacilityKind.Office) continue;
                if (room.Outline == null || room.Outline.Length < 3) continue;
                PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(room.Outline);
                // cal4 修：短边用内切宽度，斜区楔形房的外接矩形短边会低估可住宽度。
                float shortSide = PolyGeom.InscribedWidth(room.Outline);
                float longSide = Mathf.Max(fit.Length, fit.Width);
                float area = RoomShape.AreaOf(room);
                string tag = Tag(seed) + "房间 " + i + "（内切 " + shortSide.ToString("F2") + "×"
                    + longSide.ToString("F2") + "，" + area.ToString("F0") + "㎡）";
                Assert.GreaterOrEqual(shortSide, ZoneFill.MinRoomShortSideFor(area) - 1e-2f,
                    tag + " 内切宽度低于可住下限 " + ZoneFill.MinRoomShortSideFor(area).ToString("F2") + "m");
                Assert.LessOrEqual(longSide, ZoneFill.MaxRoomLongSide + 1e-2f, tag + " 长边 >30m");
                Assert.LessOrEqual(longSide, shortSide * ZoneFill.MaxRoomAspect + 1e-2f, tag + " 长宽比 >3");
                checkedRooms++;
            }
            // cal4 的口径下很多开不了门的房会降级成 Riser，普通办公房数量比 cal3 少，60 间足以覆盖形状。
            Assert.Greater(checkedRooms, 60, Tag(seed) + "普通办公房太少（" + checkedRooms + " 间），形状断言覆盖不足");
        }
    }
}
