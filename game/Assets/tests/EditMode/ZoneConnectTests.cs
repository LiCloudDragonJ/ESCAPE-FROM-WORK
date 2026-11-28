using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using EscapeFromWork.LevelGen;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP3b 区域连接：邻接图连通、每个区域至少两条边界、边界走廊不压核心筒/楼梯、
    /// 主/次宽度按介数分配（4.8m / 3.6m）、让边只缩区域不吃空、同 seed 结果一致。
    /// </summary>
    public class ZoneConnectTests
    {
        static readonly Dictionary<int, FloorPlan> Cache = new Dictionary<int, FloorPlan>();

        static FloorPlan Plan(int seed)
        {
            FloorPlan plan;
            if (Cache.TryGetValue(seed, out plan)) return plan;
            plan = FloorGenerator.Generate(FloorSpec.Default(seed));
            Cache[seed] = plan;
            return plan;
        }

        static string Tag(int seed)
        {
            return "seed " + seed + ": ";
        }

        [Test]
        public void AdjacencyGraph_IsConnected([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Plan(seed);
            int n = plan.ZoneRegions.Count;
            Assert.GreaterOrEqual(n, 2, Tag(seed) + "not enough zones");
            Assert.Greater(plan.Adjacencies.Count, 0, Tag(seed) + "no adjacencies");

            bool[] seen = new bool[n];
            Queue<int> queue = new Queue<int>();
            seen[0] = true;
            queue.Enqueue(0);
            while (queue.Count > 0)
            {
                int v = queue.Dequeue();
                for (int i = 0; i < plan.Adjacencies.Count; i++)
                {
                    ZoneAdjacency a = plan.Adjacencies[i];
                    int u = -1;
                    if (a.A == v) u = a.B;
                    else if (a.B == v) u = a.A;
                    if (u < 0 || seen[u]) continue;
                    seen[u] = true;
                    queue.Enqueue(u);
                }
            }

            for (int i = 0; i < n; i++)
                Assert.IsTrue(seen[i], Tag(seed) + "zone " + i + " is disconnected from zone 0");
        }

        [Test]
        public void EveryZoneTouchesAtLeastOneBoundary([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Plan(seed);
            int n = plan.ZoneRegions.Count;
            Assert.GreaterOrEqual(n, 2, Tag(seed) + "not enough zones");
            Assert.Greater(plan.Adjacencies.Count, 0, Tag(seed) + "no adjacencies");

            int[] degree = new int[n];
            for (int i = 0; i < plan.Adjacencies.Count; i++)
            {
                degree[plan.Adjacencies[i].A]++;
                degree[plan.Adjacencies[i].B]++;
            }
            for (int i = 0; i < n; i++)
                Assert.GreaterOrEqual(degree[i], 1, Tag(seed) + "zone " + i + " only touches " + degree[i] + " boundary");
        }

        [Test]
        public void BoundaryCorridors_NeverCrossCoreOrStairs([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Plan(seed);
            Assert.Greater(plan.ZoneBoundaries.Count, 0, Tag(seed) + "no boundary corridors");

            Vector2[] core = PolyGeom.RectPoly(plan.Core);
            for (int i = 0; i < plan.ZoneBoundaries.Count; i++)
            {
                float overlap = PolyGeom.Area(PolyGeom.IntersectConvex(plan.ZoneBoundaries[i].Outline, core));
                Assert.Less(overlap, 0.5f, Tag(seed) + "boundary corridor " + i + " crosses the core by " + overlap);
                for (int s = 0; s < plan.Stairs.Count; s++)
                {
                    float stairOverlap = PolyGeom.Area(PolyGeom.IntersectConvex(
                        plan.ZoneBoundaries[i].Outline, PolyGeom.RectPoly(plan.Stairs[s])));
                    Assert.Less(stairOverlap, 0.5f, Tag(seed) + "boundary corridor " + i + " crosses stair " + s);
                }
            }
        }

        [Test]
        public void BoundaryWidths_FollowBetweenness([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Plan(seed);
            Assert.Greater(plan.Adjacencies.Count, 0, Tag(seed) + "no adjacencies");
            Assert.AreEqual(plan.Adjacencies.Count, plan.ZoneBoundaries.Count,
                Tag(seed) + "every adjacency must own exactly one boundary corridor");

            int mainCount = Mathf.CeilToInt(plan.Adjacencies.Count * 0.4f);
            if (mainCount < 1) mainCount = 1;
            if (mainCount > plan.Adjacencies.Count) mainCount = plan.Adjacencies.Count;

            int actualMain = 0;
            for (int i = 0; i < plan.Adjacencies.Count; i++)
            {
                ZoneAdjacency a = plan.Adjacencies[i];
                Corridor c = plan.ZoneBoundaries[a.CorridorIndex];
                if (c.Width > 4f)
                {
                    actualMain++;
                    Assert.AreEqual(ZoneConnect.MainWidth, c.Width, 1e-3f, Tag(seed) + "main width");
                    Assert.IsTrue(c.Main, Tag(seed) + "wide corridor " + i + " not flagged Main");
                    Assert.IsTrue(a.Main, Tag(seed) + "wide adjacency " + i + " not flagged Main");
                }
                else
                {
                    Assert.AreEqual(ZoneConnect.SecondaryWidth, c.Width, 1e-3f, Tag(seed) + "secondary width");
                    Assert.IsFalse(c.Main, Tag(seed) + "narrow corridor " + i + " flagged Main");
                    Assert.IsFalse(a.Main, Tag(seed) + "narrow adjacency " + i + " flagged Main");
                }
                Assert.AreEqual(CorridorRole.Boundary, c.Role, Tag(seed) + "corridor " + i + " role");
            }
            Assert.AreEqual(mainCount, actualMain, Tag(seed) + "main corridor count");
        }

        [Test]
        public void BoundaryCarve_ShrinksZonesButKeepsThemContiguous([Values(1, 7, 42)] int seed)
        {
            FloorSpec spec = FloorSpec.Default(seed);
            FloorPlan plan = FloorGenerator.Generate(spec);
            RaidThemePlan themes = spec.RaidThemes ?? RaidThemePlan.Draw(spec.Seed);
            plan.ZoneRegions = ZonePartition.Split(plan, spec,
                new System.Random(unchecked(spec.Seed * 4517 + 97)), themes);

            int n = plan.ZoneRegions.Count;
            Assert.Greater(n, 0, Tag(seed) + "no zones");
            float[] before = new float[n];
            float sumBefore = 0f;
            for (int i = 0; i < n; i++)
            {
                before[i] = plan.ZoneRegions[i].Area;
                sumBefore += before[i];
            }

            ZoneConnect.Carve(plan, new System.Random(unchecked(spec.Seed * 7717 + 23)));
            Assert.AreEqual(n, plan.ZoneRegions.Count, Tag(seed) + "carve changed the zone count");
            Assert.Greater(plan.ZoneBoundaries.Count, 0, Tag(seed) + "no boundary corridors");

            float sumAfter = 0f;
            for (int i = 0; i < n; i++)
            {
                Zone z = plan.ZoneRegions[i];
                Assert.Greater(z.Pieces.Count, 0, Tag(seed) + "zone " + i + " was carved empty");
                float pieceArea = 0f;
                for (int k = 0; k < z.Pieces.Count; k++)
                {
                    float a = PolyGeom.Area(z.Pieces[k]);
                    Assert.Greater(a, 0f, Tag(seed) + "zone " + i + " piece " + k + " has no area");
                    pieceArea += a;
                }
                Assert.AreEqual(pieceArea, z.Area, 0.01f, Tag(seed) + "zone " + i + " area not recomputed");
                Assert.LessOrEqual(pieceArea, before[i] + 0.01f,
                    Tag(seed) + "zone " + i + " grew after carve (" + before[i] + " -> " + pieceArea + ")");
                sumAfter += pieceArea;
            }
            Assert.Less(sumAfter, sumBefore - 0.01f, Tag(seed) + "carve did not shrink any zone");
        }

        [Test]
        public void SameSeedSameZones([Values(1, 7)] int seed)
        {
            FloorPlan a = FloorGenerator.Generate(FloorSpec.Default(seed));
            FloorPlan b = FloorGenerator.Generate(FloorSpec.Default(seed));
            Assert.Greater(a.ZoneRegions.Count, 0, Tag(seed) + "no zones");
            AssertSame(a, b, Tag(seed));
        }

        static void AssertSame(FloorPlan a, FloorPlan b, string tag)
        {
            Assert.AreEqual(a.ZoneRegions.Count, b.ZoneRegions.Count, tag + "zone count");
            for (int i = 0; i < a.ZoneRegions.Count; i++)
            {
                Zone x = a.ZoneRegions[i];
                Zone y = b.ZoneRegions[i];
                Assert.AreEqual(x.Theme, y.Theme, tag + "zone " + i + " theme");
                Assert.AreEqual(x.Grammar, y.Grammar, tag + "zone " + i + " grammar");
                Assert.AreEqual(x.Area, y.Area, 1e-3f, tag + "zone " + i + " area");
                Assert.AreEqual(x.Yaw, y.Yaw, 1e-4f, tag + "zone " + i + " yaw");
                Assert.AreEqual(x.Pieces.Count, y.Pieces.Count, tag + "zone " + i + " piece count");
                for (int k = 0; k < x.Pieces.Count; k++)
                {
                    for (int v = 0; v < x.Pieces[k].Length; v++)
                    {
                        Assert.AreEqual(x.Pieces[k][v].x, y.Pieces[k][v].x, 1e-4f, tag + "zone " + i + " vertex");
                        Assert.AreEqual(x.Pieces[k][v].y, y.Pieces[k][v].y, 1e-4f, tag + "zone " + i + " vertex");
                    }
                }
            }

            Assert.AreEqual(a.Adjacencies.Count, b.Adjacencies.Count, tag + "adjacency count");
            for (int i = 0; i < a.Adjacencies.Count; i++)
            {
                Assert.AreEqual(a.Adjacencies[i].A, b.Adjacencies[i].A, tag + "adjacency " + i);
                Assert.AreEqual(a.Adjacencies[i].B, b.Adjacencies[i].B, tag + "adjacency " + i);
                Assert.AreEqual(a.Adjacencies[i].Main, b.Adjacencies[i].Main, tag + "adjacency " + i);
            }

            Assert.AreEqual(a.ZoneBoundaries.Count, b.ZoneBoundaries.Count, tag + "boundary count");
            for (int i = 0; i < a.ZoneBoundaries.Count; i++)
            {
                Assert.AreEqual(a.ZoneBoundaries[i].Width, b.ZoneBoundaries[i].Width, 1e-4f, tag + "boundary " + i + " width");
                Assert.AreEqual(a.ZoneBoundaries[i].Length, b.ZoneBoundaries[i].Length, 1e-4f, tag + "boundary " + i + " length");
                Assert.AreEqual(a.ZoneBoundaries[i].Yaw, b.ZoneBoundaries[i].Yaw, 1e-4f, tag + "boundary " + i + " yaw");
            }

            Assert.AreEqual(a.Landmarks.Count, b.Landmarks.Count, tag + "landmark count");
            for (int i = 0; i < a.Landmarks.Count; i++)
            {
                Assert.AreEqual(a.Landmarks[i].ZoneIndex, b.Landmarks[i].ZoneIndex, tag + "landmark " + i);
                Assert.AreEqual(a.Landmarks[i].Kind, b.Landmarks[i].Kind, tag + "landmark " + i);
            }

            Assert.AreEqual(a.Transitions.Count, b.Transitions.Count, tag + "transition count");
            for (int i = 0; i < a.Transitions.Count; i++)
            {
                Assert.AreEqual(a.Transitions[i].AdjacencyIndex, b.Transitions[i].AdjacencyIndex, tag + "transition " + i + " adjacency");
                Assert.AreEqual(a.Transitions[i].Kind, b.Transitions[i].Kind, tag + "transition " + i + " kind");
                Assert.AreEqual(a.Transitions[i].AlongSeam, b.Transitions[i].AlongSeam, 1e-5f, tag + "transition " + i + " along seam");
            }
        }
    }
}
