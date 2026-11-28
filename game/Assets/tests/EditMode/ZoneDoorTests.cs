using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using EscapeFromWork.LevelGen;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP4c 验收：多边形门策略 PolyDoorPolicy。
    /// 链路与 ZoneFillCorridorNetworkTests 一致：
    /// Generate -> ZonePartition.Split -> ZoneConnect.Carve -> ZoneFill.Fill -> PolyDoorPolicy.Apply。
    /// 全部判定按房间/走廊的 Outline（多边形），不看 AABB。
    /// </summary>
    [TestFixture]
    public class ZoneDoorTests
    {
        static readonly Dictionary<int, FloorPlan> PlanCache = new Dictionary<int, FloorPlan>();
        static readonly Dictionary<int, PolyDoorPolicy.DoorReport> ReportCache =
            new Dictionary<int, PolyDoorPolicy.DoorReport>();
        static readonly Dictionary<int, HashSet<int>> NetworkCache = new Dictionary<int, HashSet<int>>();

        const float BoundaryTol = 0.05f;
        const float MinDoorWidth = 0.9f;
        const float MaxDoorWidth = 1.9f;
        const float CornerTol = 0.03f;
        const float DifferentFaceDot = 0.72f;
        const float OppositeDot = 0.90f;
        const float MinStagger = 1.10f;
        const float StaggerTol = 0.02f;
        const float TouchGap = 0.45f;
        const float FaceShareMin = 0.90f;
        const float DoorProbe = 0.20f;
        const float TargetReach = 0.60f;

        static readonly int[] Seeds = { 1, 7, 42 };

        // ───────────────────────────── 链路 ─────────────────────────────

        static string Tag(int seed) { return "seed " + seed + ": "; }

        static FloorPlan Build(int seed)
        {
            FloorPlan cached;
            if (PlanCache.TryGetValue(seed, out cached) && cached != null) return cached;
            return BuildFresh(seed);
        }

        static FloorPlan BuildFresh(int seed)
        {
            FloorSpec spec = FloorSpec.Default(seed);
            FloorPlan plan = FloorGenerator.Generate(spec);
            plan.Rooms.Clear();
            plan.Corridors.Clear();
            plan.Landmarks.Clear();

            RaidThemePlan themes = RaidThemePlan.Draw(seed);
            spec.RaidThemes = themes;

            ZonePartition.Split(plan, spec, new System.Random(unchecked(seed * 4517 + 97)), themes);
            ZoneConnect.Carve(plan, new System.Random(unchecked(seed * 4517 + 97)));
            ZoneFill.Fill(plan, spec, new System.Random(unchecked(seed * 7919 + 11)));

            PolyDoorPolicy.DoorReport report =
                PolyDoorPolicy.Apply(plan, spec, new System.Random(unchecked(seed * 941 + 37)));

            PlanCache[seed] = plan;
            ReportCache[seed] = report;
            NetworkCache.Remove(seed);
            return plan;
        }

        static PolyDoorPolicy.DoorReport Report(int seed)
        {
            Build(seed);
            PolyDoorPolicy.DoorReport report;
            if (ReportCache.TryGetValue(seed, out report) && report != null) return report;
            return new PolyDoorPolicy.DoorReport();
        }

        // ───────────────────────────── 小工具 ─────────────────────────────

        static List<Door> DoorsOf(Room room)
        {
            List<Door> doors = new List<Door>();
            if (room.HasDoor) doors.Add(room.Door);
            if (room.ExtraDoors != null)
            {
                for (int i = 0; i < room.ExtraDoors.Count; i++) doors.Add(room.ExtraDoors[i]);
            }
            return doors;
        }

        static float AreaOf(Room room) { return RoomShape.AreaOf(room); }

        static int TargetKey(Door door)
        {
            if (door.Corridor >= 0) return 100000 + door.Corridor;
            if (door.OtherRoom >= 0) return 200000 + door.OtherRoom;
            return -1;
        }

        static Vector2 Tangent(Vector2 normal) { return new Vector2(-normal.y, normal.x); }

        static int CountTargets(List<Door> doors)
        {
            List<int> keys = new List<int>();
            for (int i = 0; i < doors.Count; i++)
            {
                int key = TargetKey(doors[i]);
                if (!keys.Contains(key)) keys.Add(key);
            }
            return keys.Count;
        }

        static bool HasTwoFaces(List<Door> doors)
        {
            for (int i = 0; i < doors.Count; i++)
            {
                for (int j = i + 1; j < doors.Count; j++)
                {
                    if (Mathf.Abs(Vector2.Dot(doors[i].Normal, doors[j].Normal)) < DifferentFaceDot) return true;
                }
            }
            return false;
        }

        static float StaggerBetween(Door a, Door b)
        {
            Vector2 diff = b.Center - a.Center;
            float ta = Mathf.Abs(Vector2.Dot(diff, Tangent(a.Normal)));
            float tb = Mathf.Abs(Vector2.Dot(diff, Tangent(b.Normal)));
            return Mathf.Min(ta, tb);
        }

        static bool BadStagger(List<Door> doors)
        {
            for (int i = 0; i < doors.Count; i++)
            {
                for (int j = i + 1; j < doors.Count; j++)
                {
                    if (Vector2.Dot(doors[i].Normal, doors[j].Normal) >= -OppositeDot) continue;
                    if (StaggerBetween(doors[i], doors[j]) < MinStagger - StaggerTol) return true;
                }
            }
            return false;
        }

        static float PointSegmentDistance(Vector2 p, Vector2 a, Vector2 b, out float t)
        {
            Vector2 ab = b - a;
            float len2 = ab.sqrMagnitude;
            if (len2 <= 1e-8f) { t = 0f; return Vector2.Distance(p, a); }
            t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>门心投影到房间轮廓上最近的那条边，返回沿边起点距离 s 与边长。</summary>
        static void ProjectToEdge(Room room, Door door, out float s, out float length, out float edgeDistance)
        {
            s = 0f;
            length = 0f;
            edgeDistance = float.MaxValue;
            Vector2[] outline = room.Outline;
            if (outline == null || outline.Length < 3) return;
            for (int i = 0; i < outline.Length; i++)
            {
                Vector2 a = outline[i];
                Vector2 b = outline[(i + 1) % outline.Length];
                float t;
                float dist = PointSegmentDistance(door.Center, a, b, out t);
                if (dist >= edgeDistance) continue;
                edgeDistance = dist;
                float len = Vector2.Distance(a, b);
                s = t * len;
                length = len;
            }
        }

        static bool MaybeTouch(Vector2[] a, Vector2[] b, float pad)
        {
            if (a == null || b == null || a.Length == 0 || b.Length == 0) return false;
            float minAx = float.MaxValue, maxAx = float.MinValue, minAy = float.MaxValue, maxAy = float.MinValue;
            float minBx = float.MaxValue, maxBx = float.MinValue, minBy = float.MaxValue, maxBy = float.MinValue;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i].x < minAx) minAx = a[i].x;
                if (a[i].x > maxAx) maxAx = a[i].x;
                if (a[i].y < minAy) minAy = a[i].y;
                if (a[i].y > maxAy) maxAy = a[i].y;
            }
            for (int i = 0; i < b.Length; i++)
            {
                if (b[i].x < minBx) minBx = b[i].x;
                if (b[i].x > maxBx) maxBx = b[i].x;
                if (b[i].y < minBy) minBy = b[i].y;
                if (b[i].y > maxBy) maxBy = b[i].y;
            }
            return minAx <= maxBx + pad && maxAx >= minBx - pad && minAy <= maxBy + pad && maxAy >= minBy - pad;
        }

        /// <summary>沿 p 的每条边按 0.25m 采样，连续 4 个采样点离 q 不超过 TouchGap 即算贴墙。</summary>
        static bool Touches(Vector2[] p, Vector2[] q)
        {
            if (p == null || q == null || p.Length < 3 || q.Length < 3) return false;
            for (int i = 0; i < p.Length; i++)
            {
                Vector2 a = p[i];
                Vector2 b = p[(i + 1) % p.Length];
                float len = Vector2.Distance(a, b);
                if (len < 0.5f) continue;
                int steps = Mathf.Max(2, Mathf.CeilToInt(len / 0.25f));
                int run = 0;
                for (int k = 0; k <= steps; k++)
                {
                    Vector2 pt = a + (b - a) * ((float)k / steps);
                    if (PolyGeom.DistanceToEdge(q, pt) <= TouchGap)
                    {
                        run++;
                        if (run >= 4) return true;
                    }
                    else
                    {
                        run = 0;
                    }
                }
            }
            return false;
        }

        static bool ShareEdge(Vector2[] a, Vector2[] b)
        {
            if (!MaybeTouch(a, b, 0.6f)) return false;
            return Touches(a, b) || Touches(b, a);
        }

        static List<Vector2[]> AllCorridorOutlines(FloorPlan plan)
        {
            List<Vector2[]> list = new List<Vector2[]>();
            for (int i = 0; i < plan.Corridors.Count; i++) AddUnique(list, plan.Corridors[i].Outline);
            for (int i = 0; i < plan.ZoneBoundaries.Count; i++) AddUnique(list, plan.ZoneBoundaries[i].Outline);
            return list;
        }

        static void AddUnique(List<Vector2[]> list, Vector2[] outline)
        {
            if (outline == null || outline.Length < 3) return;
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], outline)) return;
            }
            list.Add(outline);
        }

        static bool TouchesAnyCorridor(FloorPlan plan, Vector2[] outline)
        {
            List<Vector2[]> corridors = AllCorridorOutlines(plan);
            for (int i = 0; i < corridors.Count; i++)
            {
                if (ShareEdge(outline, corridors[i])) return true;
            }
            return false;
        }

        /// <summary>走廊/房间的可通行网络（走廊-走廊、走廊-房、房-房贴墙），从边界走廊 BFS。</summary>
        static HashSet<int> Network(FloorPlan plan)
        {
            HashSet<int> cached;
            int seed = plan.Spec != null ? plan.Spec.Seed : 0;
            if (NetworkCache.TryGetValue(seed, out cached) && cached != null) return cached;

            List<Vector2[]> corridors = AllCorridorOutlines(plan);
            int nc = corridors.Count;
            int nr = plan.Rooms.Count;
            int n = nc + nr;

            List<int>[] adj = new List<int>[n];
            for (int i = 0; i < n; i++) adj[i] = new List<int>();

            for (int i = 0; i < nc; i++)
            {
                for (int j = i + 1; j < nc; j++)
                {
                    if (!ShareEdge(corridors[i], corridors[j])) continue;
                    adj[i].Add(j);
                    adj[j].Add(i);
                }
            }

            for (int i = 0; i < nc; i++)
            {
                for (int r = 0; r < nr; r++)
                {
                    Room room = plan.Rooms[r];
                    if (room.Type == RoomType.Riser) continue;
                    if (!ShareEdge(corridors[i], room.Outline)) continue;
                    adj[i].Add(nc + r);
                    adj[nc + r].Add(i);
                }
            }

            for (int a = 0; a < nr; a++)
            {
                if (plan.Rooms[a].Type == RoomType.Riser) continue;
                for (int b = a + 1; b < nr; b++)
                {
                    if (plan.Rooms[b].Type == RoomType.Riser) continue;
                    if (!ShareEdge(plan.Rooms[a].Outline, plan.Rooms[b].Outline)) continue;
                    adj[nc + a].Add(nc + b);
                    adj[nc + b].Add(nc + a);
                }
            }

            List<int> roots = new List<int>();
            for (int i = 0; i < plan.Corridors.Count && i < nc; i++)
            {
                if (plan.Corridors[i].Role == CorridorRole.Boundary) roots.Add(i);
            }
            if (roots.Count == 0)
            {
                for (int i = 0; i < nc; i++) roots.Add(i);
            }

            HashSet<int> seen = new HashSet<int>();
            Queue<int> queue = new Queue<int>();
            for (int i = 0; i < roots.Count; i++)
            {
                if (seen.Add(roots[i])) queue.Enqueue(roots[i]);
            }
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                List<int> next = adj[cur];
                for (int i = 0; i < next.Count; i++)
                {
                    if (seen.Add(next[i])) queue.Enqueue(next[i]);
                }
            }
            NetworkCache[seed] = seen;
            return seen;
        }

        static string Signature(FloorPlan plan, int index)
        {
            StringBuilder sb = new StringBuilder();
            Room room = plan.Rooms[index];
            List<Door> doors = DoorsOf(room);
            sb.Append(room.Type).Append('|');
            sb.Append(room.HasDoor ? 1 : 0).Append('|');
            sb.Append(room.CorridorIndex).Append('|');
            sb.Append(room.DoorToCorridor ? 1 : 0).Append('|');
            for (int i = 0; i < doors.Count; i++)
            {
                Door d = doors[i];
                sb.Append('(').Append(d.Center.x.ToString("F4")).Append(',').Append(d.Center.y.ToString("F4")).Append(',');
                sb.Append(d.Side).Append(',').Append(d.Width.ToString("F4")).Append(',');
                sb.Append(d.Corridor).Append(',').Append(d.OtherRoom).Append(')');
            }
            return sb.ToString();
        }

        // ───────────────────────────── ①②③④⑤ ─────────────────────────────

        [Test]
        public void EveryNormalRoomHasTwoDoorsOnTwoFaces([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Build(seed);
            int checkedRooms = 0;
            int twoFaceRooms = 0;
            List<string> hard = new List<string>();
            List<string> singleFace = new List<string>();

            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                if (room.Type != RoomType.Normal) continue;
                checkedRooms++;
                List<Door> doors = DoorsOf(room);
                if (doors.Count < 2) hard.Add("room " + i + " has " + doors.Count + " door(s)");
                if (CountTargets(doors) < 2) hard.Add("room " + i + " has " + CountTargets(doors) + " door target(s)");
                if (HasTwoFaces(doors)) twoFaceRooms++;
                else singleFace.Add("room " + i + " area " + AreaOf(room).ToString("F1"));
            }

            Assert.Greater(checkedRooms, 0, Tag(seed) + "no normal room generated");
            Assert.IsEmpty(hard, Tag(seed) + string.Join("; ", hard.ToArray()));

            float share = twoFaceRooms / (float)checkedRooms;
            Assert.GreaterOrEqual(share, FaceShareMin,
                Tag(seed) + "two-face share " + share.ToString("F3") + " below " + FaceShareMin.ToString("F2") +
                " single-face: " + string.Join("; ", singleFace.ToArray()));
        }

        [Test]
        public void DoorsSitOnRoomBoundaryWithOutwardNormal([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Build(seed);
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                List<Door> doors = DoorsOf(room);
                for (int k = 0; k < doors.Count; k++)
                {
                    Door door = doors[k];
                    float edge = PolyGeom.DistanceToEdge(room.Outline, door.Center);
                    Assert.LessOrEqual(edge, BoundaryTol,
                        Tag(seed) + "room " + i + " door " + k + " is " + edge.ToString("F3") + " off the room outline");
                    Vector2 probe = door.Center + door.Normal * 0.05f;
                    Assert.IsFalse(PolyGeom.Contains(room.Outline, probe),
                        Tag(seed) + "room " + i + " door " + k + " normal points into the room");
                }
            }
        }

        [Test]
        public void DoorWidthsWithinBand([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Build(seed);
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                List<Door> doors = DoorsOf(plan.Rooms[i]);
                for (int k = 0; k < doors.Count; k++)
                {
                    float w = doors[k].Width;
                    Assert.GreaterOrEqual(w, MinDoorWidth - 1e-3f, Tag(seed) + "room " + i + " door " + k + " too narrow");
                    Assert.LessOrEqual(w, MaxDoorWidth + 1e-3f, Tag(seed) + "room " + i + " door " + k + " too wide");
                }
            }
        }

        [Test]
        public void DoorCornerDistancesCompliant([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Build(seed);
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                List<Door> doors = DoorsOf(room);
                for (int k = 0; k < doors.Count; k++)
                {
                    Door door = doors[k];
                    float s, len, edgeDist;
                    ProjectToEdge(room, door, out s, out len, out edgeDist);
                    Assert.LessOrEqual(edgeDist, BoundaryTol,
                        Tag(seed) + "room " + i + " door " + k + " not on any edge");
                    float half = door.Width * 0.5f;
                    float nearest = Mathf.Min(s - half, len - s - half);
                    bool nearBand = nearest >= 0.15f - CornerTol && nearest <= 0.50f + CornerTol;
                    bool farBand = nearest >= 0.90f - CornerTol && nearest <= 1.20f + CornerTol;
                    Assert.IsTrue(nearBand || farBand,
                        Tag(seed) + "room " + i + " door " + k + " corner distance " + nearest.ToString("F3") +
                        " (s=" + s.ToString("F3") + " len=" + len.ToString("F3") + " w=" + door.Width.ToString("F2") + ")");
                }
            }
        }

        [Test]
        public void OppositeDoorsStaggered([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Build(seed);
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                List<Door> doors = DoorsOf(plan.Rooms[i]);
                for (int a = 0; a < doors.Count; a++)
                {
                    for (int b = a + 1; b < doors.Count; b++)
                    {
                        if (Vector2.Dot(doors[a].Normal, doors[b].Normal) >= -OppositeDot) continue;
                        float stagger = StaggerBetween(doors[a], doors[b]);
                        Assert.GreaterOrEqual(stagger, MinStagger - StaggerTol,
                            Tag(seed) + "room " + i + " opposite doors " + a + "/" + b +
                            " stagger " + stagger.ToString("F3"));
                    }
                }
            }
        }

        // ───────────────────────────── ⑥⑦⑧⑨⑩ ─────────────────────────────

        [Test]
        public void BigRoomsHaveThreeDoors()
        {
            int big = 0;
            for (int s = 0; s < Seeds.Length; s++)
            {
                int seed = Seeds[s];
                FloorPlan plan = Build(seed);
                for (int i = 0; i < plan.Rooms.Count; i++)
                {
                    Room room = plan.Rooms[i];
                    if (room.Type != RoomType.Normal) continue;
                    if (AreaOf(room) <= 400f) continue;
                    big++;
                    int count = DoorsOf(room).Count;
                    Assert.GreaterOrEqual(count, 3,
                        Tag(seed) + "room " + i + " area " + AreaOf(room).ToString("F1") + " has only " + count + " door(s)");
                }
            }
            Assert.Greater(big, 0, "no room over 400 m2 across seeds");
        }

        [Test]
        public void RisersHaveNoDoors([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Build(seed);
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                if (room.Type != RoomType.Riser) continue;
                Assert.IsFalse(room.HasDoor, Tag(seed) + "riser " + i + " has a main door");
                Assert.IsTrue(room.ExtraDoors == null || room.ExtraDoors.Count == 0,
                    Tag(seed) + "riser " + i + " has extra doors");
                Assert.AreEqual(-1, room.CorridorIndex, Tag(seed) + "riser " + i + " claims a corridor");
            }
        }

        [Test]
        public void DoorTargetsResolve([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Build(seed);
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                List<Door> doors = DoorsOf(plan.Rooms[i]);
                for (int k = 0; k < doors.Count; k++)
                {
                    Door door = doors[k];
                    Vector2[] target = null;
                    if (door.Corridor >= 0 && door.Corridor < plan.Corridors.Count)
                    {
                        target = plan.Corridors[door.Corridor].Outline;
                    }
                    else if (door.OtherRoom >= 0 && door.OtherRoom < plan.Rooms.Count)
                    {
                        target = plan.Rooms[door.OtherRoom].Outline;
                    }
                    Assert.IsNotNull(target,
                        Tag(seed) + "room " + i + " door " + k + " has no resolvable target");
                    Vector2 probe = door.Center + door.Normal * DoorProbe;
                    bool inside = PolyGeom.Contains(target, probe);
                    float edge = PolyGeom.DistanceToEdge(target, probe);
                    Assert.IsTrue(inside || edge <= TargetReach,
                        Tag(seed) + "room " + i + " door " + k + " probe misses target by " + edge.ToString("F3"));
                }
            }
        }

        [Test]
        public void ApplyIsDeterministic([Values(1, 7, 42)] int seed)
        {
            FloorPlan first = BuildFresh(seed);
            PolyDoorPolicy.DoorReport firstReport = ReportCache[seed];
            List<int> firstUnreachable = new List<int>(firstReport.UnreachableRooms);
            List<string> firstSig = new List<string>();
            for (int i = 0; i < first.Rooms.Count; i++) firstSig.Add(Signature(first, i));

            FloorPlan second = BuildFresh(seed);
            PolyDoorPolicy.DoorReport secondReport = ReportCache[seed];

            Assert.AreEqual(first.Rooms.Count, second.Rooms.Count, Tag(seed) + "room count changed");
            for (int i = 0; i < second.Rooms.Count; i++)
            {
                Assert.AreEqual(firstSig[i], Signature(second, i), Tag(seed) + "room " + i + " differs between runs");
            }
            Assert.AreEqual(firstReport.Doors, secondReport.Doors, Tag(seed) + "Doors differs");
            Assert.AreEqual(firstReport.ExtraDoors, secondReport.ExtraDoors, Tag(seed) + "ExtraDoors differs");
            Assert.AreEqual(firstReport.LoopDoors, secondReport.LoopDoors, Tag(seed) + "LoopDoors differs");
            Assert.AreEqual(firstReport.Throats, secondReport.Throats, Tag(seed) + "Throats differs");
            Assert.AreEqual(firstReport.RisersSkipped, secondReport.RisersSkipped, Tag(seed) + "RisersSkipped differs");
            CollectionAssert.AreEqual(firstUnreachable, secondReport.UnreachableRooms, Tag(seed) + "Unreachable differs");
        }

        [Test]
        public void NoSingleRouteNormalRooms([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Build(seed);
            HashSet<int> network = Network(plan);
            int nc = AllCorridorOutlines(plan).Count;

            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                if (room.Type != RoomType.Normal) continue;
                List<Door> doors = DoorsOf(room);
                Assert.GreaterOrEqual(CountTargets(doors), 2, Tag(seed) + "room " + i + " has one route");

                bool directNet = false;
                for (int k = 0; k < doors.Count; k++)
                {
                    Door door = doors[k];
                    if (door.Corridor >= 0) { directNet = true; break; }
                    if (door.OtherRoom >= 0 && door.OtherRoom < plan.Rooms.Count &&
                        TouchesAnyCorridor(plan, plan.Rooms[door.OtherRoom].Outline))
                    {
                        directNet = true;
                        break;
                    }
                }
                Assert.IsTrue(directNet, Tag(seed) + "room " + i + " has no door onto the corridor network");
                Assert.IsTrue(network.Contains(nc + i),
                    Tag(seed) + "room " + i + " is outside the corridor network component");
            }
        }

        [Test]
        public void ReportNumbersAreExposed()
        {
            for (int s = 0; s < Seeds.Length; s++)
            {
                int seed = Seeds[s];
                PolyDoorPolicy.DoorReport report = Report(seed);
                string line =
                    "[report] seed=" + seed + " normal=" + report.NormalRooms + " three=" + report.ThreeDoorRooms +
                    " two=" + report.TwoDoorRooms + " one=" + report.OneDoorRooms + " doors=" + report.Doors +
                    " extra=" + report.ExtraDoors + " loop=" + report.LoopDoors + " throats=" + report.Throats +
                    "/" + report.ThroatBudget + " risers=" + report.RisersSkipped +
                    " toCorridor=" + report.DoorToCorridor + " toLinkedRoom=" + report.DoorToLinkedRoom +
                    " toOtherRoom=" + report.DoorToOtherRoom + " sameFace=" + report.SameFaceRooms.Count +
                    " unreachable=" + report.UnreachableRooms.Count;
                TestContext.Progress.WriteLine(line);
                Debug.Log(line);
                Assert.GreaterOrEqual(report.Doors, 0);
            }
        }
    }
}
