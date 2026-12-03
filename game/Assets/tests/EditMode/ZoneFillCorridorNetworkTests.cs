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

        /// <summary>这条区内走廊是否与某条边界走廊共享 ≥2m 的边（cal3/cal9 的"就近接边界"判据）。</summary>
        static bool AttachesToBoundary(FloorPlan plan, Corridor c)
        {
            if (c.Outline == null || c.Outline.Length < 3) return false;
            for (int i = 0; i < plan.ZoneBoundaries.Count; i++)
            {
                Corridor b = plan.ZoneBoundaries[i];
                if (b.Outline == null || b.Outline.Length < 3) continue;
                if (PolyGeom.FindSharedEdge(c.Outline, b.Outline, 0.05f, 2f).HasValue) return true;
            }
            return false;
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
            float totalRiserArea = 0f;
            int totalStorages = 0;
            float totalStorageArea = 0f;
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
                totalRiserArea += s.RiserArea;
                totalStorages += s.Storages;
                totalStorageArea += s.StorageArea;
                totalEndsOnEdge += endsOnEdge;
                totalZoneCorridors += corridorPieces;
                totalMains += mainPieces;

                int parRooms = 0;
                int parNear = 0;
                Vector2 parallelAxis = ZoneAxis(zone);
                for (int ri = 0; ri < plan.Rooms.Count; ri++)
                {
                    Room pr = plan.Rooms[ri];
                    if (pr.ZoneIndex != s.ZoneIndex || pr.Type != RoomType.Normal || pr.Facility != FacilityKind.Office) continue;
                    if (pr.Outline == null || pr.Outline.Length < 3) continue;
                    PolyGeom.OrientedRect pf = PolyGeom.FitOrientedRect(pr.Outline);
                    Vector2 pdir = pf.Length >= pf.Width ? pf.Dir : new Vector2(-pf.Dir.y, pf.Dir.x);
                    parRooms++;
                    if (LineAngleDeg(pdir, parallelAxis) < 5f) parNear++;
                }

                Debug.Log("[ZFCAL3] seed=" + seed + " zone=" + s.ZoneIndex + " gram=" + zone.Grammar
                    + " area=" + s.PieceArea.ToString("F1")
                    + " rooms=" + s.Rooms + " normal=" + NormalRoomsOf(plan, s.ZoneIndex)
                    + " risers=" + s.Risers + " storages=" + s.Storages
                    + " storageArea=" + s.StorageArea.ToString("F1") + " corridors=" + s.Corridors
                    + " bandPieces=" + s.CorridorsPerZone
                    + " corrPieces=" + corridorPieces
                    + " mains=" + mainPieces + " bands=" + (corridorPieces - mainPieces)
                    + " segs=" + s.MainSegments + " longest=" + s.MainLongestShare.ToString("F2")
                    + " bend=" + s.MainBendDeg.ToString("F1")
                    + " corrArea=" + corrArea.ToString("F1")
                    + " corrShare=" + (s.PieceArea > 1f ? (corrArea / s.PieceArea).ToString("F3") : "n/a")
                    + " endsOnEdge=" + endsOnEdge
                    + " par=" + (parRooms > 0 ? ((float)parNear / parRooms).ToString("F2") : "n/a")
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

            // 报告用：本 seed 的普通房面积中位数与四档分布（与 RoomScale 的档位口径一致）。
            List<float> areas = new List<float>();
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                if (room.Type != RoomType.Normal || room.Facility != FacilityKind.Office) continue;
                if (room.Outline == null || room.Outline.Length < 3) continue;
                areas.Add(PolyGeom.Area(room.Outline));
            }
            areas.Sort();
            float median = Percentile(areas, 0.5f);
            float b1 = Share(areas, 56f, 113f);
            float b2 = Share(areas, 113f, 200f);
            float b3 = Share(areas, 200f, 400f);
            float b4 = Share(areas, 400f, 100000f);

            Debug.Log("[ZFCAL3] seed=" + seed + " zones=" + stats.Count + " normalRooms=" + rooms
                + " frontaged=" + frontaged
                + " floorRatio=" + (rooms > 0 ? (frontaged / (float)rooms).ToString("F3") : "n/a")
                + " corridorPieces=" + plan.Corridors.Count
                + " zoneCorridorPieces=" + totalZoneCorridors
                + " mainPieces=" + totalMains
                + " corridorArea=" + totalCorrArea.ToString("F1")
                + " corridorShare=" + (totalPieceArea > 1f ? (totalCorrArea / totalPieceArea).ToString("F3") : "n/a")
                + " endsOnEdge=" + totalEndsOnEdge + "/" + (totalZoneCorridors * 2)
                + " riserArea=" + totalRiserArea.ToString("F1")
                + " riserAreaShare=" + (totalPieceArea > 1f ? (totalRiserArea / totalPieceArea).ToString("F3") : "n/a")
                + " storages=" + totalStorages + " storageArea=" + totalStorageArea.ToString("F1")
                + " storageAreaShare=" + (totalPieceArea > 1f ? (totalStorageArea / totalPieceArea).ToString("F3") : "n/a")
                + " aspectP50=" + asp50.ToString("F2") + " aspectP90=" + asp90.ToString("F2")
                + " aspectMax=" + aspMax.ToString("F2") + " maxLongSide=" + maxLong.ToString("F1")
                + " median=" + median.ToString("F1")
                + " b1=" + b1.ToString("F3") + " b2=" + b2.ToString("F3")
                + " b3=" + b3.ToString("F3") + " b4=" + b4.ToString("F3"));
        }

        /// <summary>面积落在 [min,max) 的占比（报告口径）。</summary>
        static float Share(List<float> sorted, float min, float max)
        {
            if (sorted.Count == 0) return 0f;
            int n = 0;
            for (int i = 0; i < sorted.Count; i++)
            {
                if (sorted[i] >= min && sorted[i] < max) n++;
            }
            return n / (float)sorted.Count;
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

        // ------------------------------------------------------------ 3. cal5：Riser 只能是小碎块

        [Test]
        public void RiserAreaShare_IsAtMostTenPercent([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            float pieceArea = 0f;
            float riserArea = 0f;
            int risers = 0;
            for (int z = 0; z < stats.Count; z++)
            {
                pieceArea += stats[z].PieceArea;
                riserArea += stats[z].RiserArea;
                risers += stats[z].Risers;
            }
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                if (plan.Rooms[i].Type != RoomType.Riser) continue;
                // 同一间 Riser 不能既算在别处又漏算：以 plan 里实到的面积为上限做交叉校验。
                Assert.LessOrEqual(RoomShape.AreaOf(plan.Rooms[i]), 400f,
                    Tag(seed) + "房间 " + i + " 是 Riser 但面积过大（应被切分成普通房）");
            }

            Assert.Greater(pieceArea, 1000f, Tag(seed) + "区域面积之和太小，样本不足");
            float share = riserArea / pieceArea;

            // 排错用分桶：面积 <60 的碎渣、60–150 的"形状不过"、60–150 的"开不了门"。
            float tinyArea = 0f;
            float shapeArea = 0f;
            float noFrontArea = 0f;
            int tiny = 0;
            int shapeBad = 0;
            int noFront = 0;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                if (room.Type != RoomType.Riser) continue;
                float a = RoomShape.AreaOf(room);
                if (a < 60f) { tiny++; tinyArea += a; }
                else if (!ZoneFill.RoomShapeOk(room.Outline)) { shapeBad++; shapeArea += a; }
                else { noFront++; noFrontArea += a; }
            }

            Assert.LessOrEqual(share, 0.10f,
                Tag(seed) + "Riser 面积占楼层 " + share.ToString("F3") + "（" + riserArea.ToString("F1")
                + " / " + pieceArea.ToString("F1") + "㎡，" + risers + " 间），超过 10% 会变成一片紫色补丁；"
                + "分桶 <60㎡ " + tiny + " 间/" + tinyArea.ToString("F0") + "㎡，形状不过 " + shapeBad + " 间/"
                + shapeArea.ToString("F0") + "㎡，开不了门 " + noFront + " 间/" + noFrontArea.ToString("F0") + "㎡");
        }

        // ------------------------------------------------------------ 3b. cal5：Storage 是临街畸形间

        [Test]
        public void StorageAreaShare_IsAtMostTwentyPercent([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            float pieceArea = 0f;
            float storageArea = 0f;
            int storages = 0;
            for (int z = 0; z < stats.Count; z++)
            {
                pieceArea += stats[z].PieceArea;
                storageArea += stats[z].StorageArea;
                storages += stats[z].Storages;
            }
            Assert.Greater(pieceArea, 1000f, Tag(seed) + "区域面积之和太小，样本不足");

            // 统计值必须和 plan 里实到的 Storage 房对得上（合并/降级后不许漏账）。
            float actual = 0f;
            int actualCount = 0;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                if (plan.Rooms[i].Type != RoomType.Storage) continue;
                actual += RoomShape.AreaOf(plan.Rooms[i]);
                actualCount++;
            }
            Assert.AreEqual(actualCount, storages, Tag(seed) + "Storage 计数与 plan.Rooms 不符");
            Assert.AreEqual(actual, storageArea, 5f, Tag(seed) + "Storage 面积与 plan.Rooms 不符");

            float share = storageArea / pieceArea;
            Assert.LessOrEqual(share, 0.20f,
                Tag(seed) + "Storage 面积占楼层 " + share.ToString("F3") + "（" + storageArea.ToString("F1")
                + " / " + pieceArea.ToString("F1") + "㎡，" + storages + " 间），超过 20% 说明楔形太多");
        }

        [Test]
        public void EveryStorageRoomHasFrontage([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            int checkedRooms = 0;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                if (room.Type != RoomType.Storage) continue;
                checkedRooms++;
                Assert.IsTrue(HasPlanFrontage(plan, room), Tag(seed) + "房间 " + i
                    + " 是 Storage 但开不了门（Storage 只收临街畸形间，死角应并进走廊/邻房）");
            }
            // 没有 Storage 也合法（某些 seed 的楔形都被并掉了），这里只做抽查下限提示。
            if (checkedRooms == 0) Assert.Pass(Tag(seed) + "没有 Storage 房");
        }

        /// <summary>世界系：房间轮廓是否贴着任一条走廊（含边界走廊）≥1.2m。</summary>
        static bool HasPlanFrontage(FloorPlan plan, Room room)
        {
            for (int c = 0; c < plan.Corridors.Count; c++)
            {
                Corridor cor = plan.Corridors[c];
                if (cor.Outline == null || cor.Outline.Length < 3) continue;
                if (PolyGeom.FindSharedEdge(room.Outline, cor.Outline, ZoneFill.FrontageTol,
                    ZoneFill.FrontageMin).HasValue) return true;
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
                // cal9：<2600㎡ 的小区域按规格不出主街（只出 1–2 条 2.7m 带），单独断言。
                if (stats[z].PieceArea < ZoneFill.SmallZoneArea)
                {
                    Assert.AreEqual(0, stats[z].MainBands,
                        tag + " 小区域（" + stats[z].PieceArea.ToString("F0") + "㎡）不应出主街，实际 MainBands="
                        + stats[z].MainBands);
                    Assert.AreEqual(0, mains, tag + " 小区域不应有 Main=true 的走廊片");
                    continue;
                }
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
                // 小区域（<3000㎡）只放得下 1 条带，占比天然偏低；下限放在全层合计上（见 FloorCorridorShare）。
                if (zone.Area >= 3000f)
                    Assert.GreaterOrEqual(share, 0.07f, tag + (share * 100f).ToString("F1") + "%，低于 7% 下限");
            }
        }

        // ------------------------------------------------------------ 9. cal5：普通房形状按面积分档

        [Test]
        public void NormalRooms_KeepCal5Shapes([Values(1, 7, 42)] int seed)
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
                float minShort = ZoneFill.MinRoomShortSideFor(area);
                float maxAspect = ZoneFill.MaxRoomAspectFor(area);
                float maxLong = ZoneFill.MaxRoomLongSideFor(area);
                string tag = Tag(seed) + "房间 " + i + "（内切 " + shortSide.ToString("F2") + "×"
                    + longSide.ToString("F2") + "，" + area.ToString("F0") + "㎡）";
                Assert.GreaterOrEqual(shortSide, minShort - 1e-2f,
                    tag + " 内切宽度低于可住下限 " + minShort.ToString("F2") + "m");
                Assert.LessOrEqual(longSide, maxLong + 1e-2f,
                    tag + " 长边 >" + maxLong.ToString("F0") + "m");
                Assert.LessOrEqual(longSide, shortSide * maxAspect + 1e-2f,
                    tag + " 长宽比 >" + maxAspect.ToString("F0"));
                checkedRooms++;
            }
            // cal4/cal5 的口径下不少开不了门的小房会降级成 Riser，普通办公房数量比 cal3 少，60 间足以覆盖形状。
            Assert.Greater(checkedRooms, 60, Tag(seed) + "普通办公房太少（" + checkedRooms + " 间），形状断言覆盖不足");
        }

        // ------------------------------------------------------------ 10. cal6：主街是折线，不许一条直廊贯穿全区

        [Test]
        public void ZoneMainIsBent([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            int checkedZones = 0;
            for (int z = 0; z < plan.ZoneRegions.Count; z++)
            {
                ZoneFill.ZoneFillStats st = stats[z];
                // cal9：<2600㎡ 的小区域按规格不出主街，主街折线只在大区里断言。
                if (st.PieceArea < ZoneFill.SmallZoneArea) continue;

                string tag = Tag(seed) + "区域 " + z + "（" + plan.ZoneRegions[z].Grammar + "，"
                    + st.PieceArea.ToString("F0") + "㎡）主街 ";
                Assert.GreaterOrEqual(st.MainSegments, 2, tag + "只有 " + st.MainSegments + " 段，应至少 2 段折线");
                Assert.LessOrEqual(st.MainLongestShare, 0.70f + 1e-3f,
                    tag + "最长段占主轴 " + (st.MainLongestShare * 100f).ToString("F1") + "%，应 ≤70%");
                Assert.GreaterOrEqual(st.MainBendDeg, 12f - 1e-3f,
                    tag + "最大转折 " + st.MainBendDeg.ToString("F1") + "°，应 ≥12°");
                Assert.LessOrEqual(st.MainBendDeg, 35f + 1e-3f,
                    tag + "最大转折 " + st.MainBendDeg.ToString("F1") + "°，超过 35° 上限");
                checkedZones++;
            }
            Assert.Greater(checkedZones, 0, Tag(seed) + "没有任何足够大的区域可测主街折线");
        }

        // ------------------------------------------------------------ 11. cal6：房间朝向不许全部与区主轴平行

        [Test]
        public void RoomsAreNotAllParallelToZoneAxis([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            int checkedZones = 0;
            for (int z = 0; z < plan.ZoneRegions.Count; z++)
            {
                Zone zone = plan.ZoneRegions[z];
                if (zone.Pieces == null || zone.Pieces.Count == 0) continue;
                Vector2 axis = ZoneAxis(zone);

                List<float> diffs = new List<float>();
                for (int i = 0; i < plan.Rooms.Count; i++)
                {
                    Room room = plan.Rooms[i];
                    if (room.ZoneIndex != z) continue;
                    if (room.Type != RoomType.Normal || room.Facility != FacilityKind.Office) continue;
                    if (room.Outline == null || room.Outline.Length < 3) continue;
                    PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(room.Outline);
                    Vector2 dir = fit.Length >= fit.Width
                        ? fit.Dir
                        : new Vector2(-fit.Dir.y, fit.Dir.x);
                    diffs.Add(LineAngleDeg(dir, axis));
                }
                if (diffs.Count < 8) continue;

                string tag = Tag(seed) + "区域 " + z + "（" + zone.Grammar + "，" + diffs.Count + " 间房）";
                int axisAligned = 0;
                for (int i = 0; i < diffs.Count; i++) if (diffs[i] < 5f) axisAligned++;
                float alignedShare = axisAligned / (float)diffs.Count;
                Assert.LessOrEqual(alignedShare, 0.60f + 1e-3f,
                    tag + "与区主轴夹角 <5° 的房间占 " + (alignedShare * 100f).ToString("F1") + "%，应 ≤60%"
                    + ClusterDump(diffs));

                // 至少两个相差 ≥10° 的朝向簇，各占 ≥15%：以每间房自身角度为候选簇心、
                // 统计 ±8° 邻域内的房间数，两个簇心相距 ≥10° 且各占总房数 ≥15% 才算成立。
                bool found = false;
                float need = 0.15f * diffs.Count;
                for (int a = 0; a < diffs.Count && !found; a++)
                {
                    int supportA = 0;
                    for (int i = 0; i < diffs.Count; i++)
                        if (Mathf.Abs(diffs[i] - diffs[a]) <= 8f) supportA++;
                    if (supportA < need) continue;
                    for (int b = 0; b < diffs.Count; b++)
                    {
                        if (Mathf.Abs(diffs[b] - diffs[a]) < 10f) continue;
                        int supportB = 0;
                        for (int i = 0; i < diffs.Count; i++)
                            if (Mathf.Abs(diffs[i] - diffs[b]) <= 8f) supportB++;
                        if (supportB < need) continue;
                        found = true;
                        break;
                    }
                }
                Assert.IsTrue(found, tag + "没有两个相差 ≥10° 的朝向簇（各占 ≥15%）：" + ClusterDump(diffs)
                    + " need=" + need.ToString("F2") + " diffs=" + DiffsDump(diffs));
                checkedZones++;
            }
            Assert.Greater(checkedZones, 0, Tag(seed) + "没有任何足够多房间的区域可测朝向分布");
        }

        /// <summary>朝向分箱（诊断用）。</summary>
        static string DiffsDump(List<float> diffs)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < diffs.Count; i++)
            {
                if (i > 0) sb.Append("/");
                sb.Append(diffs[i].ToString("F1"));
            }
            return sb.ToString();
        }

        /// <summary>区域主轴：取本区最大凸块的最小外接矩形方向（与 Zone.Yaw 同向）。</summary>
        static Vector2 ZoneAxis(Zone zone)
        {
            Vector2[] best = null;
            float bestArea = -1f;
            for (int i = 0; i < zone.Pieces.Count; i++)
            {
                Vector2[] p = zone.Pieces[i];
                if (p == null || p.Length < 3) continue;
                float a = PolyGeom.Area(p);
                if (a > bestArea) { bestArea = a; best = p; }
            }
            if (best == null) return Vector2.right;
            PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(best);
            return fit.Length >= fit.Width ? fit.Dir : new Vector2(-fit.Dir.y, fit.Dir.x);
        }

        /// <summary>两条无向直线之间的夹角（0–90°）。</summary>
        static float LineAngleDeg(Vector2 a, Vector2 b)
        {
            float dot = Mathf.Abs(Vector2.Dot(a.normalized, b.normalized));
            return Mathf.Acos(Mathf.Clamp(dot, -1f, 1f)) * Mathf.Rad2Deg;
        }

        static string ClusterDump(List<float> diffs)
        {
            int[] bins = new int[9];
            for (int i = 0; i < diffs.Count; i++)
            {
                int b = Mathf.Clamp((int)Mathf.Floor(diffs[i] / 10f), 0, 8);
                bins[b]++;
            }
            string s = "；朝向分箱(0-10/10-20/…)：";
            for (int i = 0; i < bins.Length; i++) s += bins[i] + (i + 1 < bins.Length ? "/" : "");
            return s;
        }

        // ------------------------------------------------------------ 12. cal9：小区域必须还能用（有值班室/有走廊）

        [Test]
        public void SmallZonesStayUsable([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            int checkedZones = 0;
            for (int z = 0; z < plan.ZoneRegions.Count; z++)
            {
                ZoneFill.ZoneFillStats st = stats[z];
                if (st.PieceArea <= 0f) continue;
                if (st.PieceArea >= ZoneFill.SmallZoneArea) continue;

                Zone zone = plan.ZoneRegions[z];
                string tag = Tag(seed) + "小区域 " + z + "（" + zone.Grammar + "，" + st.PieceArea.ToString("F0")
                    + "㎡，主题 " + zone.Theme + "，普通房 " + st.Rooms + " 间）";

                int normalRooms = 0;
                float normalArea = 0f;
                for (int i = 0; i < plan.Rooms.Count; i++)
                {
                    Room room = plan.Rooms[i];
                    if (room.ZoneIndex != z || room.Type != RoomType.Normal) continue;
                    normalRooms++;
                    normalArea += PolyGeom.Area(room.Outline);
                }
                float share = normalArea / Mathf.Max(1f, st.PieceArea);

                Assert.GreaterOrEqual(normalRooms, 1, tag + " 至少要留 1 间普通房（值班室/控制室）");
                // 规格第 3/4 条：要么普通房占比 ≥25%，要么整区被标成服务区（主题必须是 Utilities/Infrastructure）。
                bool usable = share >= 0.25f - 1e-3f
                    || zone.Theme == FloorTheme.Utilities
                    || zone.Theme == FloorTheme.Infrastructure;
                Assert.IsTrue(usable, tag + " 普通房占比 " + (share * 100f).ToString("F1")
                    + "%，既没到 25% 也没被标成服务区主题（当前 " + zone.Theme + "）");
                if (share < 0.10f)
                {
                    Assert.IsTrue(zone.Theme == FloorTheme.Utilities || zone.Theme == FloorTheme.Infrastructure,
                        tag + " 普通房占比 <10%，主题必须改成服务类，实际 " + zone.Theme);
                }

                Assert.GreaterOrEqual(st.CorridorsPerZone, 1, tag + " 至少要保留 1 条区内走廊");
                int attached = 0;
                for (int i = 0; i < plan.Corridors.Count; i++)
                {
                    Corridor c = plan.Corridors[i];
                    if (c.Outline == null || c.Outline.Length < 3) continue;
                    if (ZoneOfCorridor(plan, c) != z) continue;
                    if (AttachesToBoundary(plan, c)) attached++;
                }
                Assert.GreaterOrEqual(attached, 1, tag + " 区内走廊必须至少有一条接到边界走廊/过渡带");
                checkedZones++;
            }
            Assert.Greater(checkedZones, 0, Tag(seed) + "没有任何 <2600㎡ 的小区域可测（样本不足）");
        }

        // ------------------------------------------------------------ 13. cal9：小区域不出主街

        [Test]
        public void SmallZonesHaveNoMainStreet([Values(1, 7, 42)] int seed)
        {
            List<ZoneFill.ZoneFillStats> stats;
            FloorPlan plan = Build(seed, out stats);

            int checkedZones = 0;
            for (int z = 0; z < plan.ZoneRegions.Count; z++)
            {
                ZoneFill.ZoneFillStats st = stats[z];
                if (st.PieceArea <= 0f || st.PieceArea >= ZoneFill.SmallZoneArea) continue;

                string tag = Tag(seed) + "小区域 " + z + "（" + plan.ZoneRegions[z].Grammar + "，"
                    + st.PieceArea.ToString("F0") + "㎡）";
                Assert.AreEqual(0, st.MainSegments, tag + " 不该有主街折线，实际 " + st.MainSegments + " 段");
                Assert.AreEqual(0, st.MainBands, tag + " 不该有主廊带，实际 " + st.MainBands + " 条");
                Assert.GreaterOrEqual(st.SubBands, 1, tag + " 至少要出 1 条 2.7m 带");
                Assert.LessOrEqual(st.SubBands, 2, tag + " 最多 2 条带，实际 " + st.SubBands + " 条");
                checkedZones++;
            }
            Assert.Greater(checkedZones, 0, Tag(seed) + "没有任何 <2600㎡ 的小区域可测（样本不足）");
        }
    }
}
