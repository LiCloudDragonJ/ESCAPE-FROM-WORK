using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using EscapeFromWork.LevelGen;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP3d 区域过渡带：每层 ≥3 个、至少 70% 邻接带过渡带、互不重叠、全在楼板内、
    /// 不压核心筒/楼梯、尺寸/种类/缝上位置合法、同 seed 结果一致。
    /// </summary>
    public class ZoneTransitionTests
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
        public void Transitions_AtLeastThreePerFloor([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Plan(seed);
            Assert.Greater(plan.ZoneRegions.Count, 1, Tag(seed) + "not enough zones");
            Assert.Greater(plan.Adjacencies.Count, 0, Tag(seed) + "no adjacencies");
            Assert.GreaterOrEqual(plan.Transitions.Count, ZoneConnect.MinTransitions,
                Tag(seed) + "only " + plan.Transitions.Count + " transitions");
        }

        [Test]
        public void Transitions_CoverMostAdjacencies([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Plan(seed);
            Assert.Greater(plan.Adjacencies.Count, 0, Tag(seed) + "no adjacencies");
            Assert.Greater(plan.Transitions.Count, 0, Tag(seed) + "no transitions");

            bool[] covered = new bool[plan.Adjacencies.Count];
            for (int i = 0; i < plan.Transitions.Count; i++)
            {
                int a = plan.Transitions[i].AdjacencyIndex;
                Assert.GreaterOrEqual(a, 0, Tag(seed) + "transition " + i + " has no adjacency");
                Assert.Less(a, plan.Adjacencies.Count, Tag(seed) + "transition " + i + " adjacency out of range");
                covered[a] = true;
            }
            int hits = 0;
            for (int i = 0; i < covered.Length; i++) if (covered[i]) hits++;
            float ratio = hits / (float)covered.Length;
            Assert.GreaterOrEqual(ratio, 0.7f,
                Tag(seed) + "only " + hits + "/" + covered.Length + " adjacencies have a transition");
        }

        [Test]
        public void Transitions_DoNotOverlapEachOther([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Plan(seed);
            Assert.Greater(plan.Transitions.Count, 1, Tag(seed) + "not enough transitions to compare");
            for (int i = 0; i < plan.Transitions.Count; i++)
            {
                for (int j = i + 1; j < plan.Transitions.Count; j++)
                {
                    float overlap = PolyGeom.Area(PolyGeom.IntersectConvex(
                        plan.Transitions[i].Poly, plan.Transitions[j].Poly));
                    Assert.Less(overlap, 0.5f,
                        Tag(seed) + "transitions " + i + "/" + j + " overlap by " + overlap);
                }
            }
        }

        [Test]
        public void Transitions_StayInsideFloorAndAvoidBlocks([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Plan(seed);
            Assert.Greater(plan.Transitions.Count, 0, Tag(seed) + "no transitions");
            Assert.IsNotNull(plan.Envelope, Tag(seed) + "no envelope");
            Assert.Greater(plan.Envelope.Area, 1f, Tag(seed) + "empty envelope");

            for (int i = 0; i < plan.Transitions.Count; i++)
            {
                Vector2[] poly = plan.Transitions[i].Poly;
                Assert.IsNotNull(poly, Tag(seed) + "transition " + i + " has no polygon");
                Assert.GreaterOrEqual(poly.Length, 3, Tag(seed) + "transition " + i + " is degenerate");
                for (int v = 0; v < poly.Length; v++)
                {
                    bool inside = false;
                    for (int p = 0; p < plan.Envelope.Pieces.Count && !inside; p++)
                        inside = PolyGeom.Contains(plan.Envelope.Pieces[p], poly[v]);
                    Assert.IsTrue(inside, Tag(seed) + "transition " + i + " vertex " + poly[v] + " leaves the floor");
                }

                float coreOverlap = PolyGeom.Area(PolyGeom.IntersectConvex(poly, PolyGeom.RectPoly(plan.Core)));
                Assert.Less(coreOverlap, 0.5f, Tag(seed) + "transition " + i + " crosses the core by " + coreOverlap);
                for (int s = 0; s < plan.Stairs.Count; s++)
                {
                    float stairOverlap = PolyGeom.Area(PolyGeom.IntersectConvex(poly, PolyGeom.RectPoly(plan.Stairs[s])));
                    Assert.Less(stairOverlap, 0.5f, Tag(seed) + "transition " + i + " crosses stair " + s);
                }
            }
        }

        [Test]
        public void Transitions_MatchSpecSizes([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Plan(seed);
            Assert.Greater(plan.Transitions.Count, 0, Tag(seed) + "no transitions");

            for (int i = 0; i < plan.Transitions.Count; i++)
            {
                ZoneTransition t = plan.Transitions[i];
                Assert.IsTrue(t.Kind == 0 || t.Kind == 1, Tag(seed) + "transition " + i + " kind " + t.Kind);
                Assert.GreaterOrEqual(t.AlongSeam, 0f, Tag(seed) + "transition " + i + " AlongSeam outside the seam");
                Assert.LessOrEqual(t.AlongSeam, 1f, Tag(seed) + "transition " + i + " AlongSeam outside the seam");

                // 凸多边形对齐矩形：最长边是沿缝长度，最短边是垂直缝深度。
                float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                for (int v = 0; v < t.Poly.Length; v++)
                {
                    if (t.Poly[v].x < minX) minX = t.Poly[v].x;
                    if (t.Poly[v].y < minY) minY = t.Poly[v].y;
                    if (t.Poly[v].x > maxX) maxX = t.Poly[v].x;
                    if (t.Poly[v].y > maxY) maxY = t.Poly[v].y;
                }
                PolyGeom.OrientedRect o = PolyGeom.FitOrientedRect(t.Poly);
                Assert.GreaterOrEqual(o.Length, ZoneConnect.TransitionMinLength - 0.01f,
                    Tag(seed) + "transition " + i + " length " + o.Length + " < 12m");
                Assert.LessOrEqual(o.Length, ZoneConnect.TransitionMaxLength + 0.01f,
                    Tag(seed) + "transition " + i + " length " + o.Length + " > 24m");
                Assert.GreaterOrEqual(o.Width, ZoneConnect.TransitionMinDepth - 0.01f,
                    Tag(seed) + "transition " + i + " depth " + o.Width + " < 8m");
                Assert.LessOrEqual(o.Width, ZoneConnect.TransitionMaxDepth + 0.01f,
                    Tag(seed) + "transition " + i + " depth " + o.Width + " > 14m");
                Assert.Greater(maxX - minX, 0f, Tag(seed) + "transition " + i + " has no bounds");
                Assert.Greater(maxY - minY, 0f, Tag(seed) + "transition " + i + " has no bounds");
            }
        }

        [Test]
        public void Transitions_SameSeedSameResult([Values(1, 7, 42)] int seed)
        {
            FloorPlan a = FloorGenerator.Generate(FloorSpec.Default(seed));
            FloorPlan b = FloorGenerator.Generate(FloorSpec.Default(seed));
            Assert.Greater(a.Transitions.Count, 0, Tag(seed) + "no transitions");
            Assert.AreEqual(a.Transitions.Count, b.Transitions.Count, Tag(seed) + "transition count");
            for (int i = 0; i < a.Transitions.Count; i++)
            {
                ZoneTransition x = a.Transitions[i];
                ZoneTransition y = b.Transitions[i];
                Assert.AreEqual(x.Id, y.Id, Tag(seed) + "transition " + i + " id");
                Assert.AreEqual(x.AdjacencyIndex, y.AdjacencyIndex, Tag(seed) + "transition " + i + " adjacency");
                Assert.AreEqual(x.Kind, y.Kind, Tag(seed) + "transition " + i + " kind");
                Assert.AreEqual(x.AlongSeam, y.AlongSeam, 1e-5f, Tag(seed) + "transition " + i + " AlongSeam");
                Assert.AreEqual(x.Poly.Length, y.Poly.Length, Tag(seed) + "transition " + i + " vertex count");
                for (int v = 0; v < x.Poly.Length; v++)
                {
                    Assert.AreEqual(x.Poly[v].x, y.Poly[v].x, 1e-4f, Tag(seed) + "transition " + i + " vertex");
                    Assert.AreEqual(x.Poly[v].y, y.Poly[v].y, 1e-4f, Tag(seed) + "transition " + i + " vertex");
                }
            }
        }
    }
}
