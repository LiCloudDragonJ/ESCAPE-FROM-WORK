using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using EscapeFromWork.LevelGen;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP4d-1：`FloorSpec.ZoneDriven == true` 时整局走区域管线（ZonePlanBuilder → ZoneFill → PolyDoorPolicy）。
    /// 这里锁的是「下游能不能直接吃」的四件事：外壳没丢、出生区/免费撤离点真在可走几何里、
    /// 每扇门的目标都能解析、以及同 seed 的确定性。数值口径全部用现有 API，不新造规则。
    /// </summary>
    public class ZoneDrivenFloorTests
    {
        static readonly Dictionary<int, FloorPlan> FloorCache = new Dictionary<int, FloorPlan>();
        static readonly Dictionary<int, RaidPlan> RaidCache = new Dictionary<int, RaidPlan>();

        static FloorPlan Floor(int seed)
        {
            FloorPlan plan;
            if (FloorCache.TryGetValue(seed, out plan) && plan != null) return plan;
            FloorSpec spec = FloorSpec.Default(seed);
            spec.ZoneDriven = true;
            plan = FloorGenerator.Generate(spec);
            FloorCache[seed] = plan;
            return plan;
        }

        static RaidPlan Raid(int seed)
        {
            RaidPlan raid;
            if (RaidCache.TryGetValue(seed, out raid) && raid != null) return raid;
            raid = SlicePlanner.Generate(seed, true);
            RaidCache[seed] = raid;
            return raid;
        }

        static string Tag(int seed)
        {
            return "seed " + seed + ": ";
        }

        [Test]
        public void ZonePlanKeepsShell([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Floor(seed);
            Assert.IsNotNull(plan, Tag(seed) + "plan");
            Assert.IsNotNull(plan.Envelope, Tag(seed) + "envelope 不应丢");
            Assert.IsNotNull(plan.Envelope.Outline, Tag(seed) + "envelope.Outline");
            Assert.GreaterOrEqual(plan.Envelope.Outline.Length, 4, Tag(seed) + "外墙轮廓");
            Assert.Greater(plan.Core.Area, 1f, Tag(seed) + "核心筒");
            Assert.GreaterOrEqual(plan.Stairs.Count, 2, Tag(seed) + "楼梯");
            Assert.IsNotNull(plan.Spec, Tag(seed) + "plan.Spec");
            Assert.IsTrue(plan.Spec.ZoneDriven, Tag(seed) + "Spec.ZoneDriven 应保持 true");
            Assert.Greater(plan.ZoneRegions.Count, 4, Tag(seed) + "区域数应 > 4（区域管线产物）");
            Assert.Greater(plan.Rooms.Count, 0, Tag(seed) + "房间");
            Debug.Log("[ZoneDrivenFloor] seed=" + seed
                + " rooms=" + plan.Rooms.Count
                + " corridors=" + plan.Corridors.Count
                + " zones=" + plan.ZoneRegions.Count
                + " transitions=" + plan.Transitions.Count
                + " spawns=" + plan.SpawnZones.Count
                + " extractions=" + plan.Extractions.Count
                + " corridorOpenings=" + plan.CorridorOpenings.Count
                + " props=" + plan.Props.Count
                + " envelopeArea=" + plan.Envelope.Area.ToString("F1"));
        }

        [Test]
        public void SpawnZonesSitInsideWalkableSpace([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Floor(seed);
            Assert.GreaterOrEqual(plan.SpawnZones.Count, 4, Tag(seed) + "出生区至少 4 个");
            for (int i = 0; i < plan.SpawnZones.Count; i++)
            {
                RectF zone = plan.SpawnZones[i];
                Assert.IsTrue(ZonePlanBuilder.InsideSpace(plan, zone.Center),
                    Tag(seed) + "出生区 " + i + " 的中心 " + zone.Center + " 不在任何房间/走廊 Outline 内");
                Assert.LessOrEqual(zone.W, 10.5f, Tag(seed) + "出生区 " + i + " 边长应 ≤10m");
                Assert.LessOrEqual(zone.H, 10.5f, Tag(seed) + "出生区 " + i + " 边长应 ≤10m");
            }
        }

        [Test]
        public void ExtractionPointsAreInsideSpaceAndFree([Values(1, 7, 42)] int seed)
        {
            RaidPlan raid = Raid(seed);
            Assert.IsNotNull(raid.Extraction, Tag(seed) + "raid.Extraction");

            int freeChecked = 0;
            for (int f = 0; f < raid.Floors.Count; f++)
            {
                FloorPlan plan = raid.Floors[f].Plan;
                List<PlannedExtraction> points = raid.Extraction.ForFloor(f);
                Assert.AreEqual(ExtractionPlan.PointsPerFloor, points.Count,
                    Tag(seed) + "F" + (f + 1) + " 撤离点数量");

                for (int i = 0; i < points.Count; i++)
                {
                    PlannedExtraction point = points[i];
                    Assert.IsNotNull(point, Tag(seed) + "F" + (f + 1) + " 撤离点 " + i);
                    Vector2 c = point.Point.Center;
                    Assert.IsTrue(ZonePlanBuilder.InsideSpace(plan, c),
                        Tag(seed) + "F" + (f + 1) + " 撤离点 " + i + " 中心 " + c + " 不在地板内");

                    if (!point.InitiallyOpen) continue;
                    freeChecked++;
                    Assert.IsTrue(ExtractionPlan.IsFreePointSafe(raid, point),
                        Tag(seed) + "F" + (f + 1) + " 免费撤离点 " + i + " 未通过 IsFreePointSafe");
                }
            }

            Assert.AreEqual(4, freeChecked, Tag(seed) + "应有 4 个免费撤离点（两端各 2 个）");
        }

        [Test]
        public void DoorsResolveToRealTargets([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Floor(seed);
            List<Door> doors = new List<Door>();
            List<string> labels = new List<string>();

            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                if (room.HasDoor)
                {
                    doors.Add(room.Door);
                    labels.Add("room " + i);
                }
                if (room.ExtraDoors == null) continue;
                for (int d = 0; d < room.ExtraDoors.Count; d++)
                {
                    doors.Add(room.ExtraDoors[d]);
                    labels.Add("room " + i + " extra " + d);
                }
            }

            Assert.Greater(doors.Count, 0, Tag(seed) + "应至少有一扇门");
            for (int i = 0; i < doors.Count; i++)
            {
                Door door = doors[i];
                bool toCorridor = door.Corridor >= 0 && door.Corridor < plan.Corridors.Count;
                bool toRoom = door.OtherRoom >= 0 && door.OtherRoom < plan.Rooms.Count;
                Assert.IsTrue(toCorridor || toRoom,
                    Tag(seed) + labels[i] + " 的门目标无法解析（corridor=" + door.Corridor +
                    " rooms=" + plan.Rooms.Count + " otherRoom=" + door.OtherRoom +
                    " corridors=" + plan.Corridors.Count + "）");
            }
        }

        [Test]
        public void RoomsDoNotOverlapCorridors([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Floor(seed);
            float roomArea = 0f;
            for (int i = 0; i < plan.Rooms.Count; i++) roomArea += RoomShape.AreaOf(plan.Rooms[i]);

            const float cell = 1f;
            float overlap = 0f;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                RectF b = room.Rect;
                int x0 = Mathf.FloorToInt(b.X);
                int x1 = Mathf.CeilToInt(b.X + b.W);
                int y0 = Mathf.FloorToInt(b.Y);
                int y1 = Mathf.CeilToInt(b.Y + b.H);
                for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                    if (!ZonePlanBuilder.RoomContains(room, p)) continue;
                    if (CorridorAt(plan, p) < 0) continue;
                    overlap += cell * cell;
                }
            }

            float ratio = roomArea > 1f ? overlap / roomArea : 0f;
            Debug.Log("[ZoneDrivenFloor] seed=" + seed + " roomArea=" + roomArea.ToString("F0") +
                      " overlap=" + overlap.ToString("F1") + " ratio=" + ratio.ToString("P2"));
            Assert.LessOrEqual(ratio, 0.01f,
                Tag(seed) + "房间与走廊面积重叠 " + ratio.ToString("P2") + " 应 ≤1%");
        }

        [Test]
        public void ZonePlanIsDeterministic([Values(1, 7, 42)] int seed)
        {
            FloorPlan a = Floor(seed);

            FloorSpec spec = FloorSpec.Default(seed);
            spec.ZoneDriven = true;
            FloorPlan b = FloorGenerator.Generate(spec);

            Assert.AreEqual(a.Rooms.Count, b.Rooms.Count, Tag(seed) + "房间数");
            Assert.AreEqual(a.Corridors.Count, b.Corridors.Count, Tag(seed) + "走廊数");
            Assert.AreEqual(a.ZoneRegions.Count, b.ZoneRegions.Count, Tag(seed) + "区域数");
            Assert.AreEqual(a.Transitions.Count, b.Transitions.Count, Tag(seed) + "过渡带数");
            Assert.AreEqual(Signature(a), Signature(b), Tag(seed) + "房间签名（位置/区域/类型）");
        }

        [Test]
        public void AuditRunsWithoutNaN([Values(1, 7, 42)] int seed)
        {
            RaidPlan raid = Raid(seed);
            for (int f = 0; f < raid.Floors.Count; f++)
            {
                LevelAudit.FloorReport report = LevelAudit.AuditFloor(raid.Floors[f].Plan);
                Assert.IsNotNull(report, Tag(seed) + "F" + (f + 1) + " 审计报告");
                Assert.IsFalse(float.IsNaN(report.LongestCorridor), Tag(seed) + "F" + (f + 1) + " LongestCorridor 是 NaN");
                Assert.IsFalse(float.IsNaN(report.RoomAttachmentRate), Tag(seed) + "F" + (f + 1) + " RoomAttachmentRate 是 NaN");
                Assert.IsFalse(float.IsNaN(report.DeadEndRoomRatio), Tag(seed) + "F" + (f + 1) + " DeadEndRoomRatio 是 NaN");
                Assert.IsFalse(float.IsNaN(report.MaxLateralExitGap), Tag(seed) + "F" + (f + 1) + " MaxLateralExitGap 是 NaN");
                Debug.Log("[ZoneDrivenFloor] seed=" + seed + " F" + (f + 1) +
                          " rooms=" + report.RoomCount +
                          " longest=" + report.LongestCorridor.ToString("F1") +
                          " overlong=" + report.OverlongCorridors +
                          " missingSide=" + report.MissingSideExits +
                          " deadEnd=" + report.DeadEndCorridors +
                          " unattached=" + report.UnattachedRooms +
                          " cycles=" + report.CycleRank + "/" + report.TargetCycles +
                          " violations=" + report.StructuralViolationCount);
            }
        }

        static int CorridorAt(FloorPlan plan, Vector2 p)
        {
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                Corridor c = plan.Corridors[i];
                RectF r = c.Rect;
                if (p.x < r.X || p.x > r.X + r.W || p.y < r.Y || p.y > r.Y + r.H) continue;
                if (ZonePlanBuilder.CorridorContains(c, p)) return i;
            }
            return -1;
        }

        static string Signature(FloorPlan plan)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(plan.Rooms.Count * 42);
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room r = plan.Rooms[i];
                sb.Append(r.Rect.X.ToString("F2")).Append(',')
                  .Append(r.Rect.Y.ToString("F2")).Append(',')
                  .Append(r.Rect.W.ToString("F2")).Append(',')
                  .Append(r.Rect.H.ToString("F2")).Append(',')
                  .Append(r.ZoneIndex).Append(',')
                  .Append((int)r.Type).Append(';');
            }
            return sb.ToString();
        }

        /// <summary>
        /// WP4d-2 第一步探针（只记录、不设门槛）：整局 4 层切片 × 区域平面在 seeds 1..20 上能不能跑通。
        /// 免费撤离点的「离对端出生区 ≥80m 可步行」是设计硬约束，解不出来就如实记下是哪 seed / 哪层 / 哪条约束，
        /// 不允许为了让管线不抛异常去放宽它。
        /// </summary>
        [Test]
        public void WholeRaidPipelineProbe()
        {
            int ok = 0;
            List<string> failures = new List<string>();
            for (int seed = 1; seed <= 20; seed++)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                try
                {
                    RaidPlan raid = SlicePlanner.Generate(seed, true);
                    int rooms = 0;
                    int corridors = 0;
                    int spawns = 0;
                    int extractions = 0;
                    for (int i = 0; i < raid.Floors.Count; i++)
                    {
                        FloorPlan floor = raid.Floors[i].Plan;
                        rooms += floor.Rooms.Count;
                        corridors += floor.Corridors.Count;
                        spawns += floor.SpawnZones.Count;
                        extractions += floor.Extractions.Count;
                    }
                    double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0
                        / System.Diagnostics.Stopwatch.Frequency;
                    ok++;
                    Debug.Log("[ZoneDrivenRaid] seed=" + seed + " ok ms=" + ms.ToString("F0")
                        + " rooms=" + rooms + " corridors=" + corridors
                        + " spawns=" + spawns + " extractions=" + extractions);
                }
                catch (System.Exception error)
                {
                    string head = error.Message ?? string.Empty;
                    int cut = head.IndexOf('\n');
                    if (cut > 0) head = head.Substring(0, cut);
                    if (head.Length > 260) head = head.Substring(0, 260);
                    string line = "seed=" + seed + " " + error.GetType().Name + ": " + head;
                    failures.Add(line);
                    Debug.Log("[ZoneDrivenRaid] seed=" + seed + " THROW " + line);
                }
            }

            for (int i = 0; i < failures.Count; i++) Debug.Log("[ZoneDrivenRaid] FAIL " + failures[i]);
            Debug.Log("[ZoneDrivenRaid] summary ok=" + ok + "/20 failed=" + failures.Count);
            // 探针本身不设门槛：抛异常由上面的日志上报，是否阻塞由人工判断。
            Assert.IsNotNull(failures, "failures");
        }
    }
}
