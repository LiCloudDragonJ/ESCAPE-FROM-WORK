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
        const float FrontageTarget = 0.65f;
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

            for (int z = 0; z < stats.Count; z++)
            {
                ZoneFill.ZoneFillStats s = stats[z];
                Zone zone = plan.ZoneRegions[s.ZoneIndex];

                float corrArea = 0f;
                int corridorPieces = 0;
                int endsOnEdge = 0;
                for (int i = 0; i < plan.Corridors.Count; i++)
                {
                    Corridor c = plan.Corridors[i];
                    if (c.Outline == null || c.Outline.Length < 3) continue;
                    if (ZoneOfCorridor(plan, c) != s.ZoneIndex) continue;
                    corrArea += PolyGeom.Area(c.Outline);
                    corridorPieces++;
                    endsOnEdge += EndsOnPieceEdge(zone, c);
                }

                totalCorrArea += corrArea;
                totalPieceArea += s.PieceArea;
                totalEndsOnEdge += endsOnEdge;
                totalZoneCorridors += corridorPieces;

                Debug.Log("[ZFCAL3] seed=" + seed + " zone=" + s.ZoneIndex + " gram=" + zone.Grammar
                    + " area=" + s.PieceArea.ToString("F1")
                    + " rooms=" + s.Rooms + " normal=" + NormalRoomsOf(plan, s.ZoneIndex)
                    + " risers=" + s.Risers + " corridors=" + s.Corridors
                    + " bandPieces=" + s.CorridorsPerZone
                    + " corrPieces=" + corridorPieces
                    + " corrArea=" + corrArea.ToString("F1")
                    + " corrShare=" + (s.PieceArea > 1f ? (corrArea / s.PieceArea).ToString("F3") : "n/a")
                    + " endsOnEdge=" + endsOnEdge
                    + " frontage=" + s.RoomsWithFrontage
                    + " ratio=" + s.FrontageRatio.ToString("F3")
                    + " covered=" + s.CoveredArea.ToString("F1")
                    + " skipped=" + s.SkippedArea.ToString("F2"));
            }
            Debug.Log("[ZFCAL3] seed=" + seed + " zones=" + stats.Count + " normalRooms=" + rooms
                + " frontaged=" + frontaged
                + " floorRatio=" + (rooms > 0 ? (frontaged / (float)rooms).ToString("F3") : "n/a")
                + " corridorPieces=" + plan.Corridors.Count
                + " zoneCorridorPieces=" + totalZoneCorridors
                + " corridorArea=" + totalCorrArea.ToString("F1")
                + " corridorShare=" + (totalPieceArea > 1f ? (totalCorrArea / totalPieceArea).ToString("F3") : "n/a")
                + " endsOnEdge=" + totalEndsOnEdge + "/" + (totalZoneCorridors * 2));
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
    }
}
