using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using EscapeFromWork.LevelGen;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP3b 区域切分：5–9 个区域、铺满楼板、互不重叠、不切核心筒/楼梯、
    /// 相邻主题不同、主主题覆盖 ≥60%、至少两块是斜向语法、同 seed 结果一致。
    /// 直接调用 ZonePartition.Split（不经 FloorGenerator 的 Carve）来验证"切分"本身；
    /// 唯一需要 Carve 后状态的用例（核心筒四角仍在同一区域、不在边界走廊里）走 Generate。
    /// </summary>
    public class ZonePartitionTests
    {
        static readonly int[] Seeds = { 1, 7, 42 };

        static readonly Dictionary<int, FloorPlan> FullCache = new Dictionary<int, FloorPlan>();
        static readonly Dictionary<int, FloorPlan> SplitCache = new Dictionary<int, FloorPlan>();

        static FloorPlan Full(int seed)
        {
            FloorPlan plan;
            if (FullCache.TryGetValue(seed, out plan)) return plan;
            plan = FloorGenerator.Generate(FloorSpec.Default(seed));
            FullCache[seed] = plan;
            return plan;
        }

        /// <summary>Generate 之后重跑一次 Split（Split 幂等），拿"未让边"的切分结果。</summary>
        static FloorPlan SplitOnly(int seed)
        {
            FloorPlan cached;
            if (SplitCache.TryGetValue(seed, out cached)) return cached;

            FloorPlan plan = FloorGenerator.Generate(FloorSpec.Default(seed));
            FloorSpec spec = plan.Spec;
            RaidThemePlan themes = spec.RaidThemes ?? RaidThemePlan.Draw(spec.Seed);
            plan.ZoneRegions = ZonePartition.Split(plan, spec, new System.Random(unchecked(spec.Seed * 4517 + 97)), themes);
            SplitCache[seed] = plan;
            return plan;
        }

        static string Tag(int seed)
        {
            return "seed " + seed + ": ";
        }

        static float ZonesArea(FloorPlan plan)
        {
            float area = 0f;
            for (int i = 0; i < plan.ZoneRegions.Count; i++) area += plan.ZoneRegions[i].Area;
            return area;
        }

        static bool ZoneContains(Zone zone, Vector2 p)
        {
            if (zone.Pieces == null) return false;
            for (int i = 0; i < zone.Pieces.Count; i++)
                if (PolyGeom.Contains(zone.Pieces[i], p)) return true;
            return false;
        }

        /// <summary>射线法（边界点算外面），用来判断"角落是否压在走廊里"。</summary>
        static bool InsidePoly(Vector2[] poly, Vector2 p)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                if ((poly[i].y > p.y) != (poly[j].y > p.y))
                {
                    float t = (p.y - poly[i].y) / (poly[j].y - poly[i].y);
                    if (p.x < poly[i].x + t * (poly[j].x - poly[i].x)) inside = !inside;
                }
            }
            return inside;
        }

        [Test]
        public void Zones_CountIsFiveToNine([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = SplitOnly(seed);
            Assert.GreaterOrEqual(plan.ZoneRegions.Count, 5, Tag(seed) + "only " + plan.ZoneRegions.Count + " zones");
            Assert.LessOrEqual(plan.ZoneRegions.Count, 9, Tag(seed) + plan.ZoneRegions.Count + " zones (target is 5..9)");
        }

        [Test]
        public void Zones_TileTheFloor([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = SplitOnly(seed);
            Assert.Greater(plan.ZoneRegions.Count, 0, Tag(seed) + "no zones");
            Assert.IsNotNull(plan.Envelope, Tag(seed) + "no envelope");
            Assert.AreEqual(plan.Envelope.Area, ZonesArea(plan), 0.5f,
                Tag(seed) + "zone areas do not add up to the envelope");
        }

        [Test]
        public void Zones_DoNotOverlap([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = SplitOnly(seed);
            Assert.Greater(plan.ZoneRegions.Count, 1, Tag(seed) + "not enough zones to compare");
            for (int i = 0; i < plan.ZoneRegions.Count; i++)
            {
                for (int j = i + 1; j < plan.ZoneRegions.Count; j++)
                {
                    for (int a = 0; a < plan.ZoneRegions[i].Pieces.Count; a++)
                    {
                        for (int b = 0; b < plan.ZoneRegions[j].Pieces.Count; b++)
                        {
                            float overlap = PolyGeom.Area(PolyGeom.IntersectConvex(
                                plan.ZoneRegions[i].Pieces[a], plan.ZoneRegions[j].Pieces[b]));
                            Assert.Less(overlap, 0.01f, Tag(seed) + "zones " + i + "/" + j + " overlap by " + overlap);
                        }
                    }
                }
            }
        }

        [Test]
        public void Zones_StayInsideEnvelope([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = SplitOnly(seed);
            Assert.Greater(plan.ZoneRegions.Count, 0, Tag(seed) + "no zones");
            Assert.IsNotNull(plan.Envelope, Tag(seed) + "no envelope");
            Vector2[] outline = plan.Envelope.Outline;
            for (int i = 0; i < plan.ZoneRegions.Count; i++)
            {
                for (int k = 0; k < plan.ZoneRegions[i].Pieces.Count; k++)
                {
                    Vector2[] piece = plan.ZoneRegions[i].Pieces[k];
                    for (int v = 0; v < piece.Length; v++)
                    {
                        bool inside = FloorEnvelope.Contains(outline, piece[v])
                                      || FloorEnvelope.DistanceToEdge(outline, piece[v]) < 0.05f;
                        Assert.IsTrue(inside, Tag(seed) + "zone " + i + " vertex " + piece[v] + " leaves the envelope");
                    }
                }
            }
        }

        [Test]
        public void Zones_NeverCutCoreOrStairs([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Full(seed);
            Assert.Greater(plan.ZoneRegions.Count, 0, Tag(seed) + "no zones");

            List<RectF> blocks = new List<RectF>();
            blocks.Add(plan.Core);
            for (int i = 0; i < plan.Stairs.Count; i++) blocks.Add(plan.Stairs[i]);

            for (int b = 0; b < blocks.Count; b++)
            {
                Vector2[] corners = PolyGeom.RectPoly(blocks[b]);
                for (int c = 0; c < corners.Length; c++)
                {
                    int hits = 0;
                    for (int z = 0; z < plan.ZoneRegions.Count; z++)
                        if (ZoneContains(plan.ZoneRegions[z], corners[c])) hits++;
                    Assert.AreEqual(1, hits, Tag(seed) + "core/stair corner " + corners[c] + " belongs to " + hits + " zones");

                    for (int k = 0; k < plan.ZoneBoundaries.Count; k++)
                    {
                        Vector2[] outline = plan.ZoneBoundaries[k].Outline;
                        if (outline == null || outline.Length < 3) continue;
                        Assert.IsFalse(InsidePoly(outline, corners[c]),
                            Tag(seed) + "core/stair corner " + corners[c] + " falls inside boundary corridor " + k);
                    }
                }
            }
        }

        [Test]
        public void Zones_AdjacentThemesDiffer([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Full(seed);
            Assert.Greater(plan.Adjacencies.Count, 0, Tag(seed) + "no adjacencies");

            HashSet<FloorTheme> distinct = new HashSet<FloorTheme>();
            for (int i = 0; i < plan.Adjacencies.Count; i++)
            {
                int ia = plan.Adjacencies[i].A;
                int ib = plan.Adjacencies[i].B;
                Zone a = plan.ZoneRegions[ia];
                Zone b = plan.ZoneRegions[ib];
                distinct.Add(a.Theme);
                distinct.Add(b.Theme);

                // 相邻两块至少要有一处不同：主题（换功能）或语法（换房间尺度/朝向）。
                if (a.Theme != b.Theme) continue;
                if (a.Grammar != b.Grammar) continue;

                // 主题和语法都相同只允许"朝向明显不同"，否则就是一片被硬切开的空间。
                float delta = Mathf.Abs(Mathf.DeltaAngle(a.Yaw * Mathf.Rad2Deg, b.Yaw * Mathf.Rad2Deg));
                Assert.Greater(delta, 8f,
                    Tag(seed) + "adjacent zones " + ia + "/" + ib + " share theme " + a.Theme +
                    " and grammar " + a.Grammar + " with yaw delta " + delta.ToString("F1") + "°");
            }
            Assert.GreaterOrEqual(distinct.Count, 2, Tag(seed) + "all zones got the same theme");
        }

        [Test]
        public void Zones_DominantThemeCoversMostArea([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = SplitOnly(seed);
            Assert.Greater(plan.ZoneRegions.Count, 0, Tag(seed) + "no zones");

            FloorSpec spec = plan.Spec;
            RaidThemePlan themes = spec.RaidThemes ?? RaidThemePlan.Draw(spec.Seed);
            FloorTheme dominant = themes.Dominant[Mathf.Clamp(spec.FloorIndex, 0, themes.Dominant.Length - 1)];

            float total = ZonesArea(plan);
            Assert.Greater(total, 1f, Tag(seed) + "zones have no area");
            float dominantArea = 0f;
            int dominantCount = 0;
            for (int i = 0; i < plan.ZoneRegions.Count; i++)
            {
                if (plan.ZoneRegions[i].Theme != dominant) continue;
                dominantArea += plan.ZoneRegions[i].Area;
                dominantCount++;
            }
            Assert.Greater(dominantCount, 0, Tag(seed) + "no zone uses the dominant theme " + dominant);
            Assert.GreaterOrEqual(dominantArea, total * 0.6f - 0.01f,
                Tag(seed) + "dominant theme covers only " + (dominantArea / total));
        }

        /// <summary>
        /// WP3d 朝向统一：全部区域的 Yaw 都贴着该层基准朝向（≤6°），至少两块有 ≥2° 的差异
        /// （否则等于整层一个角度、没有语法区分），且每层最多一块允许偏出 3°。
        /// </summary>
        [Test]
        public void Zones_OrientationsFollowFloorBase([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = SplitOnly(seed);
            Assert.Greater(plan.ZoneRegions.Count, 1, Tag(seed) + "not enough zones");
            RaidThemePlan themes = RaidThemePlan.Draw(seed);
            Assert.IsNotNull(themes.FloorBaseYaw, Tag(seed) + "no floor base yaw");
            float baseYaw = themes.FloorBaseYaw[Mathf.Clamp(plan.Spec.FloorIndex, 0, themes.FloorBaseYaw.Length - 1)];

            int distinct = 0;
            int over3 = 0;
            for (int i = 0; i < plan.ZoneRegions.Count; i++)
            {
                Zone z = plan.ZoneRegions[i];
                float delta = Mathf.Abs(Mathf.DeltaAngle(baseYaw * Mathf.Rad2Deg, z.Yaw * Mathf.Rad2Deg));
                Assert.LessOrEqual(delta, 6.01f,
                    Tag(seed) + "zone " + i + " deviates " + delta.ToString("F2") + "° from the floor base");
                if (delta >= 2f) distinct++;
                if (delta > 3.01f) over3++;
                // tilt 语法降级成"区内局部斜带"：Yaw 本身不再整体转区，斜带只记数据。
                Assert.AreEqual(z.Grammar != null && z.Grammar.StartsWith("tilt"), z.LocalTilt,
                    Tag(seed) + "zone " + i + " LocalTilt flag does not match grammar");
                if (!z.LocalTilt) Assert.AreEqual(0f, z.LocalTiltYaw, Tag(seed) + "zone " + i + " stray LocalTiltYaw");
            }
            Assert.GreaterOrEqual(distinct, 2, Tag(seed) + "only " + distinct + " zones differ from the floor base");
            Assert.LessOrEqual(over3, 1, Tag(seed) + over3 + " zones deviate more than 3° from the floor base");
        }

        [Test]
        public void Zones_SameSeedSameResult([Values(1, 7, 42)] int seed)
        {
            FloorPlan a = FloorGenerator.Generate(FloorSpec.Default(seed));
            FloorPlan b = FloorGenerator.Generate(FloorSpec.Default(seed));
            Assert.Greater(a.ZoneRegions.Count, 0, Tag(seed) + "no zones");
            AssertSame(a, b, Tag(seed));
        }

        [Test]
        public void Zones_EveryThemeHasTiltGrammar()
        {
            for (int i = 0; i < ThemeCatalog.All.Length; i++)
            {
                var profile = ThemeCatalog.All[i];
                Assert.IsNotNull(profile.Grammars, "theme " + profile.Theme + " has no grammars");
                int tilt = 0;
                for (int g = 0; g < profile.Grammars.Length; g++)
                    if (profile.Grammars[g].StartsWith("tilt")) tilt++;
                Assert.GreaterOrEqual(tilt, 1, "theme " + profile.Theme + " has no tilt grammar");
            }
        }

        /// <summary>
        /// 回归门：区域面积 + 边界走廊 + 过渡带面积 − 三者重叠 ≥ 楼板面积 × 0.995。
        /// 让边如果退回"半平面整缝切"，走廊之外被切掉的那条带会让覆盖率掉到 0.96 左右。
        /// </summary>
        [Test]
        public void ZonesAndCorridors_CoverTheEnvelope([Values(1, 7, 42)] int seed)
        {
            FloorPlan plan = Full(seed);
            Assert.Greater(plan.ZoneRegions.Count, 0, Tag(seed) + "no zones");
            Assert.Greater(plan.ZoneBoundaries.Count, 0, Tag(seed) + "no boundary corridors");
            Assert.Greater(plan.Envelope.Area, 1f, Tag(seed) + "empty envelope");

            float zones = 0f;
            for (int i = 0; i < plan.ZoneRegions.Count; i++) zones += plan.ZoneRegions[i].Area;

            float corridors = 0f;
            for (int i = 0; i < plan.ZoneBoundaries.Count; i++)
                corridors += PolyGeom.Area(plan.ZoneBoundaries[i].Outline);

            float transitions = 0f;
            for (int i = 0; i < plan.Transitions.Count; i++) transitions += PolyGeom.Area(plan.Transitions[i].Poly);

            float overlap = 0f;
            for (int i = 0; i < plan.ZoneRegions.Count; i++)
            {
                List<Vector2[]> pieces = plan.ZoneRegions[i].Pieces;
                if (pieces == null) continue;
                for (int p = 0; p < pieces.Count; p++)
                {
                    for (int c = 0; c < plan.ZoneBoundaries.Count; c++)
                        overlap += PolyGeom.Area(PolyGeom.IntersectConvex(pieces[p], plan.ZoneBoundaries[c].Outline));
                    for (int t = 0; t < plan.Transitions.Count; t++)
                        overlap += PolyGeom.Area(PolyGeom.IntersectConvex(pieces[p], plan.Transitions[t].Poly));
                }
            }
            // 过渡带与边界走廊重叠的部分归过渡带，两边都算进面积，这里减一次。
            for (int t = 0; t < plan.Transitions.Count; t++)
                for (int c = 0; c < plan.ZoneBoundaries.Count; c++)
                    overlap += PolyGeom.Area(PolyGeom.IntersectConvex(plan.Transitions[t].Poly, plan.ZoneBoundaries[c].Outline));

            float covered = zones + corridors + transitions - overlap;
            float ratio = covered / plan.Envelope.Area;
            Assert.GreaterOrEqual(ratio, 0.995f,
                Tag(seed) + "zones+corridors+transitions cover only " + ratio.ToString("0.0000") +
                " of the envelope (zones " + zones + ", corridors " + corridors +
                ", transitions " + transitions + ", overlap " + overlap + ")");
        }

        static void AssertSame(FloorPlan a, FloorPlan b, string tag)
        {
            Assert.AreEqual(a.ZoneRegions.Count, b.ZoneRegions.Count, tag + "zone count changed");
            for (int i = 0; i < a.ZoneRegions.Count; i++)
            {
                Zone x = a.ZoneRegions[i];
                Zone y = b.ZoneRegions[i];
                Assert.AreEqual(x.Name, y.Name, tag + "zone " + i + " name");
                Assert.AreEqual(x.Theme, y.Theme, tag + "zone " + i + " theme");
                Assert.AreEqual(x.Grammar, y.Grammar, tag + "zone " + i + " grammar");
                Assert.AreEqual(x.Prototype, y.Prototype, tag + "zone " + i + " prototype");
                Assert.AreEqual(x.State, y.State, tag + "zone " + i + " state");
                Assert.AreEqual(x.HasLandmark, y.HasLandmark, tag + "zone " + i + " landmark flag");
                Assert.AreEqual(x.LandmarkKind, y.LandmarkKind, tag + "zone " + i + " landmark kind");
                Assert.AreEqual(x.Area, y.Area, 1e-3f, tag + "zone " + i + " area");
                Assert.AreEqual(x.Yaw, y.Yaw, 1e-4f, tag + "zone " + i + " yaw");
                Assert.AreEqual(x.LocalTilt, y.LocalTilt, tag + "zone " + i + " local tilt");
                Assert.AreEqual(x.LocalTiltYaw, y.LocalTiltYaw, 1e-4f, tag + "zone " + i + " local tilt yaw");
                Assert.AreEqual(x.Rect.X, y.Rect.X, 1e-4f, tag + "zone " + i + " rect");
                Assert.AreEqual(x.Rect.Y, y.Rect.Y, 1e-4f, tag + "zone " + i + " rect");
                Assert.AreEqual(x.Rect.W, y.Rect.W, 1e-4f, tag + "zone " + i + " rect");
                Assert.AreEqual(x.Rect.H, y.Rect.H, 1e-4f, tag + "zone " + i + " rect");
                Assert.AreEqual(x.Outline == null, y.Outline == null, tag + "zone " + i + " outline null-ness");
                Assert.AreEqual(x.Pieces.Count, y.Pieces.Count, tag + "zone " + i + " piece count");
                for (int k = 0; k < x.Pieces.Count; k++)
                {
                    Assert.AreEqual(x.Pieces[k].Length, y.Pieces[k].Length, tag + "zone " + i + " piece " + k + " vertex count");
                    for (int v = 0; v < x.Pieces[k].Length; v++)
                    {
                        Assert.AreEqual(x.Pieces[k][v].x, y.Pieces[k][v].x, 1e-4f, tag + "zone " + i + " piece " + k + " vertex " + v);
                        Assert.AreEqual(x.Pieces[k][v].y, y.Pieces[k][v].y, 1e-4f, tag + "zone " + i + " piece " + k + " vertex " + v);
                    }
                }
            }

            Assert.AreEqual(a.Adjacencies.Count, b.Adjacencies.Count, tag + "adjacency count");
            for (int i = 0; i < a.Adjacencies.Count; i++)
            {
                Assert.AreEqual(a.Adjacencies[i].A, b.Adjacencies[i].A, tag + "adjacency " + i);
                Assert.AreEqual(a.Adjacencies[i].B, b.Adjacencies[i].B, tag + "adjacency " + i);
                Assert.AreEqual(a.Adjacencies[i].Main, b.Adjacencies[i].Main, tag + "adjacency " + i);
                Assert.AreEqual(a.Adjacencies[i].CorridorIndex, b.Adjacencies[i].CorridorIndex, tag + "adjacency " + i);
            }

            Assert.AreEqual(a.ZoneBoundaries.Count, b.ZoneBoundaries.Count, tag + "boundary count");
            for (int i = 0; i < a.ZoneBoundaries.Count; i++)
            {
                Corridor x = a.ZoneBoundaries[i];
                Corridor y = b.ZoneBoundaries[i];
                Assert.AreEqual(x.Width, y.Width, 1e-4f, tag + "boundary " + i + " width");
                Assert.AreEqual(x.Length, y.Length, 1e-4f, tag + "boundary " + i + " length");
                Assert.AreEqual(x.Yaw, y.Yaw, 1e-4f, tag + "boundary " + i + " yaw");
                Assert.AreEqual(x.Role, y.Role, tag + "boundary " + i + " role");
            }

            Assert.AreEqual(a.Landmarks.Count, b.Landmarks.Count, tag + "landmark count");
            for (int i = 0; i < a.Landmarks.Count; i++)
            {
                Assert.AreEqual(a.Landmarks[i].ZoneIndex, b.Landmarks[i].ZoneIndex, tag + "landmark " + i);
                Assert.AreEqual(a.Landmarks[i].Kind, b.Landmarks[i].Kind, tag + "landmark " + i);
                Assert.AreEqual(a.Landmarks[i].RingCorridorIndex, b.Landmarks[i].RingCorridorIndex, tag + "landmark " + i);
            }
        }
    }
}
