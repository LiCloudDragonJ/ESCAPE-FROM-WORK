using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using EscapeFromWork.LevelGen;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP4b：多边形走廊切段（<see cref="CorridorSlicer"/>）的验收测试。
    ///
    /// 平面构造与 WP4a 的 ZoneFill 测试一致（Generate → 清空新管线字段 → ZonePartition.Split →
    /// ZoneConnect.Carve），但**不引用 ZoneFill**：4b 只吃 plan.Corridors，所以把 ZoneBoundaries
    /// 拷进 Corridors 就能独立验收。另外补两条合成走廊，保证每个 seed 都一定有切段：
    /// <list type="bullet">
    /// <item>100m × 4.8m、Role = Boundary 的合成主廊（放在楼层外，不与真实几何/房间重叠）；</item>
    /// <item>40m × 4.8m、Role = None 的老式轴对齐走廊（Slice 必须一条都不动）。</item>
    /// </list>
    /// </summary>
    public class CorridorSlicerTests
    {
        /// <summary>合成走廊放在楼层外，避开真实边界廊与房间（floor 的 y 大约在 ±80 内）。</summary>
        const float FarY = -400f;

        static readonly Dictionary<int, FloorPlan> BaseCache = new Dictionary<int, FloorPlan>();

        // ──────────────────────────────────────────────────────────────────
        // 夹具
        // ──────────────────────────────────────────────────────────────────

        static FloorPlan Base(int seed)
        {
            FloorPlan cached;
            if (BaseCache.TryGetValue(seed, out cached)) return cached;

            FloorSpec spec = FloorSpec.Default(seed);
            FloorPlan plan = FloorGenerator.Generate(spec);
            plan.Rooms.Clear();
            plan.Corridors.Clear();
            plan.Landmarks.Clear();
            ZonePartition.Split(plan, spec, new System.Random(unchecked(seed * 4517 + 97)), RaidThemePlan.Draw(seed));
            ZoneConnect.Carve(plan, new System.Random(unchecked(seed * 4517 + 97)));
            BaseCache[seed] = plan;
            return plan;
        }

        /// <summary>新鲜的可切平面：ZoneBoundaries 副本 + 合成 100m 主廊 + 合成 40m 老走廊。</summary>
        static FloorPlan BuildFixture(int seed, out List<Corridor> sources, out int syntheticIndex, out int legacyIndex)
        {
            FloorPlan basePlan = Base(seed);
            FloorPlan plan = new FloorPlan();
            plan.Spec = basePlan.Spec;
            plan.Bounds = basePlan.Bounds;
            plan.Envelope = basePlan.Envelope;
            plan.Core = basePlan.Core;
            plan.Stairs = new List<RectF>(basePlan.Stairs);
            plan.Columns = new List<Vector2>(basePlan.Columns);

            for (int i = 0; i < basePlan.ZoneBoundaries.Count; i++)
                plan.Corridors.Add(Copy(basePlan.ZoneBoundaries[i]));

            syntheticIndex = plan.Corridors.Count;
            plan.Corridors.Add(MakeSynthetic(new Vector2(0f, FarY), new Vector2(1f, 0f), 100f, 4.8f, CorridorRole.Boundary));

            legacyIndex = plan.Corridors.Count;
            plan.Corridors.Add(MakeSynthetic(new Vector2(0f, FarY - 20f), new Vector2(1f, 0f), 40f, 4.8f, CorridorRole.None));

            sources = new List<Corridor>(plan.Corridors);
            return plan;
        }

        static Corridor Copy(Corridor c)
        {
            if (c.Outline != null) c.Outline = (Vector2[])c.Outline.Clone();
            return c;
        }

        static Corridor MakeSynthetic(Vector2 center, Vector2 dir, float length, float width, CorridorRole role)
        {
            Corridor c = new Corridor();
            c.Outline = PolyGeom.OrientedRectPoly(center, dir, length, width);
            c.Dir = dir;
            c.Yaw = Mathf.Atan2(dir.y, dir.x);
            c.Length = length;
            c.Width = width;
            c.Rect = PolyGeom.BoundsOf(c.Outline);
            c.Main = width >= 4f;
            c.Vertical = Mathf.Abs(dir.x) < 0.5f;
            c.Vestibule = false;
            c.Service = false;
            c.Hall = false;
            c.Role = role;
            return c;
        }

        static System.Random Rng(int seed) { return new System.Random(unchecked(seed * 7919 + 11)); }

        /// <summary>LastStats 的第 statIndex 条对应结果列表里的哪一段（Slice 按源顺序拼接）。</summary>
        static void StatPieceRange(int statIndex, out int offset, out int count)
        {
            offset = 0;
            for (int i = 0; i < statIndex; i++) offset += CorridorSlicer.LastStats[i].Pieces;
            count = CorridorSlicer.LastStats[statIndex].Pieces;
        }

        static float Along(Corridor c, Vector2 p) { return Vector2.Dot(p, c.Dir.normalized); }

        static void Range(Vector2[] poly, Vector2 axis, out float lo, out float hi)
        {
            lo = float.MaxValue;
            hi = float.MinValue;
            for (int i = 0; i < poly.Length; i++)
            {
                float v = Vector2.Dot(poly[i], axis);
                if (v < lo) lo = v;
                if (v > hi) hi = v;
            }
        }

        static string Snapshot(FloorPlan plan)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                Corridor c = plan.Corridors[i];
                sb.Append(i).Append('|').Append(c.Rect.X.ToString("0.###")).Append(',')
                  .Append(c.Rect.Y.ToString("0.###")).Append(',')
                  .Append(c.Rect.W.ToString("0.###")).Append(',')
                  .Append(c.Rect.H.ToString("0.###")).Append('|')
                  .Append(c.Dir.x.ToString("0.####")).Append(',').Append(c.Dir.y.ToString("0.####")).Append('|')
                  .Append(c.Length.ToString("0.###")).Append('|').Append(c.Width.ToString("0.###")).Append('|')
                  .Append(c.Yaw.ToString("0.####")).Append('|')
                  .Append(c.Vestibule ? 1 : 0).Append(c.Main ? 1 : 0).Append(c.Service ? 1 : 0)
                  .Append(c.Hall ? 1 : 0).Append(c.Vertical ? 1 : 0).Append('|')
                  .Append((int)c.Role).Append('|')
                  .Append(c.Outline == null ? 0 : c.Outline.Length).Append('|');
                if (c.Outline != null)
                {
                    for (int k = 0; k < c.Outline.Length; k++)
                        sb.Append(c.Outline[k].x.ToString("0.###")).Append(',').Append(c.Outline[k].y.ToString("0.###")).Append(';');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        // ──────────────────────────────────────────────────────────────────
        // 1. 只切区域走廊，老走廊不动 + 至少切到东西
        // ──────────────────────────────────────────────────────────────────

        [Test]
        public void Slice_OnlyTouchesRoleTaggedCorridors([Values(1, 7, 42)] int seed)
        {
            List<Corridor> sources;
            int syntheticIndex, legacyIndex;
            FloorPlan plan = BuildFixture(seed, out sources, out syntheticIndex, out legacyIndex);

            int noneBefore = 0;
            for (int i = 0; i < plan.Corridors.Count; i++)
                if (plan.Corridors[i].Role == CorridorRole.None) noneBefore++;

            int sliced = CorridorSlicer.Slice(plan, plan.Spec, Rng(seed));

            Assert.Greater(sliced, 0, Tag(seed) + "合成 100m 主廊必须被切开");
            Assert.AreEqual(sliced, CorridorSlicer.LastSlicedCount, Tag(seed) + "返回值与 LastSlicedCount 一致");

            // 老式轴对齐走廊：数量与内容都不许变
            int noneAfter = 0;
            for (int i = 0; i < plan.Corridors.Count; i++)
                if (plan.Corridors[i].Role == CorridorRole.None) noneAfter++;
            Assert.AreEqual(noneBefore, noneAfter, Tag(seed) + "Role=None 走廊数量必须不变");

            // 合成老走廊还在（40m 一条，未切）
            bool found = false;
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                Corridor c = plan.Corridors[i];
                if (c.Role != CorridorRole.None) continue;
                if (Mathf.Abs(c.Rect.Center.y - (FarY - 20f)) > 0.5f) continue;
                Assert.AreEqual(40f, c.Length, 0.01f, Tag(seed) + "老走廊不许被切");
                found = true;
            }
            Assert.IsTrue(found, Tag(seed) + "合成老走廊不见了");
        }

        // ──────────────────────────────────────────────────────────────────
        // 2. 每段 ≤28m，尾段 ≥6m，门斗是 1.5m 半段
        // ──────────────────────────────────────────────────────────────────

        [Test]
        public void Slice_SegmentsRespectSpacingAndMinTail([Values(1, 7, 42)] int seed)
        {
            List<Corridor> sources;
            int syntheticIndex, legacyIndex;
            FloorPlan plan = BuildFixture(seed, out sources, out syntheticIndex, out legacyIndex);
            CorridorSlicer.Slice(plan, plan.Spec, Rng(seed));

            int segs = 0, vests = 0;
            int segTotal = 0, vestTotal = 0;
            for (int s = 0; s < CorridorSlicer.LastStats.Count; s++)
            {
                if (!CorridorSlicer.LastStats[s].Sliced) continue;
                int offset, count;
                StatPieceRange(s, out offset, out count);
                segs = 0; vests = 0;
                for (int k = 0; k < count; k++)
                {
                    Corridor c = plan.Corridors[offset + k];
                    Assert.LessOrEqual(c.Length, 28.001f, Tag(seed) + "段长超过 28m");
                    Assert.Greater(c.Length, 0.05f, Tag(seed) + "出现零长段");
                    if (c.Vestibule)
                    {
                        vests++;
                        Assert.LessOrEqual(c.Length, CorridorSlicer.VestibuleLength * 0.5f + 0.01f,
                            Tag(seed) + "门斗半段长度超过 1.5m");
                    }
                    else
                    {
                        segs++;
                        Assert.GreaterOrEqual(c.Length, 6f - 0.01f, Tag(seed) + "直段出现 <6m 碎段");
                    }
                }
                Assert.GreaterOrEqual(segs, 1, Tag(seed) + "切完至少要有 1 个直段");
                Assert.GreaterOrEqual(vests, 2, Tag(seed) + "至少一个门斗（两块半段）");
                segTotal += segs;
                vestTotal += vests;
            }
            Assert.Greater(segTotal, 0, Tag(seed) + "没有切出任何段");
            Assert.Greater(vestTotal, 0, Tag(seed) + "没有切出任何门斗");
        }

        // ──────────────────────────────────────────────────────────────────
        // 3. 每个门斗的两个端面都各有一道横墙门
        // ──────────────────────────────────────────────────────────────────

        [Test]
        public void Slice_EveryVestibuleEndFaceHasDoor([Values(1, 7, 42)] int seed)
        {
            List<Corridor> sources;
            int syntheticIndex, legacyIndex;
            FloorPlan plan = BuildFixture(seed, out sources, out syntheticIndex, out legacyIndex);
            CorridorSlicer.Slice(plan, plan.Spec, Rng(seed));

            int checkedFaces = 0;
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                Corridor c = plan.Corridors[i];
                if (!c.Vestibule) continue;
                Vector2 dir = c.Dir.normalized;
                Vector2 perp = new Vector2(-dir.y, dir.x);
                float lo, hi;
                Range(c.Outline, dir, out lo, out hi);

                Assert.IsTrue(HasDoorAt(plan, dir, perp, c.Outline, lo), Tag(seed) + "门斗起点端面没有门");
                Assert.IsTrue(HasDoorAt(plan, dir, perp, c.Outline, hi), Tag(seed) + "门斗终点端面没有门");
                checkedFaces += 2;
            }
            Assert.Greater(checkedFaces, 0, Tag(seed) + "没有任何门斗端面被检查到");
        }

        /// <summary>在 along == t 的平面上、走廊带宽范围内找一道门（±0.2m）。</summary>
        static bool HasDoorAt(FloorPlan plan, Vector2 dir, Vector2 perp, Vector2[] outline, float t)
        {
            float lo, hi;
            Range(outline, perp, out lo, out hi);
            for (int i = 0; i < plan.CorridorOpenings.Count; i++)
            {
                Door d = plan.CorridorOpenings[i];
                if (Mathf.Abs(Vector2.Dot(d.Center, dir) - t) > 0.2f) continue;
                float across = Vector2.Dot(d.Center, perp);
                if (across < lo - 0.3f || across > hi + 0.3f) continue;
                if (Mathf.Abs(d.Width - 1.4f) > 0.6f) continue;
                return true;
            }
            return false;
        }

        // ──────────────────────────────────────────────────────────────────
        // 4. 偏侧横墙门按站号奇偶交替（合成 100m 主廊，带宽 4.8m → 偏移 ±1.2m）
        // ──────────────────────────────────────────────────────────────────

        [Test]
        public void Slice_SideDoorsAlternateLeftRightByStation([Values(1, 7, 42)] int seed)
        {
            List<Corridor> sources;
            int syntheticIndex, legacyIndex;
            FloorPlan plan = BuildFixture(seed, out sources, out syntheticIndex, out legacyIndex);

            Corridor source = plan.Corridors[syntheticIndex];
            Vector2 dir = source.Dir.normalized;
            Vector2 perp = new Vector2(-dir.y, dir.x);
            float bandMid = Vector2.Dot(source.Rect.Center, perp);
            Assert.AreEqual(4.8f, source.Width, 0.01f, Tag(seed) + "合成主廊带宽应为 4.8m");

            CorridorSlicer.Slice(plan, plan.Spec, Rng(seed));

            int offset, count;
            StatPieceRange(syntheticIndex, out offset, out count);
            int stations = CorridorSlicer.LastStats[syntheticIndex].Stations;
            Assert.GreaterOrEqual(stations, 2, Tag(seed) + "100m 主廊至少 2 站才谈得上交替");
            Assert.AreEqual(stations * CorridorSlicer.VestibuleHalves + (stations + 1), count,
                Tag(seed) + "100m = 4 段 + 每站两块门斗");

            float prevSign = 0f;
            for (int j = 0; j < stations; j++)
            {
                // 块的排列是 [段0][站0门斗a][站0门斗b][段1][站1门斗a][站1门斗b]…，
                // 每站占 3 块（1 段 + 2 门斗半段），所以站 j 的两块从 offset + 1 + 3j 起。
                Corridor half1 = plan.Corridors[offset + 1 + 3 * j];
                Corridor half2 = plan.Corridors[offset + 2 + 3 * j];
                Assert.IsTrue(half1.Vestibule && half2.Vestibule, Tag(seed) + "站 " + j + " 的两块都应是门斗");

                // 站的中线 = 第二块门斗的起点（b 半段的 along 下界）
                float lo, hi;
                Range(half2.Outline, dir, out lo, out hi);
                float plane = lo;

                float doorAcross = float.NaN;
                for (int i = 0; i < plan.CorridorOpenings.Count; i++)
                {
                    Door d = plan.CorridorOpenings[i];
                    if (Mathf.Abs(Vector2.Dot(d.Center, dir) - plane) > 0.2f) continue;
                    float across = Vector2.Dot(d.Center, perp);
                    if (Mathf.Abs(across - bandMid) < 0.05f) continue; // 只要偏侧的那道，不要居中的端门
                    doorAcross = across;
                    break;
                }
                Assert.IsFalse(float.IsNaN(doorAcross), Tag(seed) + "站 " + j + " 的中线没有偏侧横墙门");

                float off = doorAcross - bandMid;
                Assert.Greater(Mathf.Abs(off), 0.4f, Tag(seed) + "站 " + j + " 的横墙门没有偏侧");
                Assert.AreEqual(1.2f, Mathf.Abs(off), 0.02f, Tag(seed) + "4.8m 带宽的偏侧量应为 1.2m");
                float sign = Mathf.Sign(off);
                if (j > 0) Assert.AreNotEqual(prevSign, sign, Tag(seed) + "相邻两站的偏侧门必须在走廊 Dir 的两侧");
                prevSign = sign;
            }
        }

        // ──────────────────────────────────────────────────────────────────
        // 5. 站数 ≈ floor((Length-8)/28)，且尾段 ≥6m
        // ──────────────────────────────────────────────────────────────────

        [Test]
        public void Slice_StationCountMatchesFormula([Values(1, 7, 42)] int seed)
        {
            List<Corridor> sources;
            int syntheticIndex, legacyIndex;
            FloorPlan plan = BuildFixture(seed, out sources, out syntheticIndex, out legacyIndex);
            CorridorSlicer.Slice(plan, plan.Spec, Rng(seed));

            int slicedCount = 0;
            for (int s = 0; s < CorridorSlicer.LastStats.Count; s++)
            {
                CorridorSlicer.SliceStat stat = CorridorSlicer.LastStats[s];
                if (!stat.Sliced)
                {
                    // 未切：要么本来就不超 28m，要么是 Role=None 的老走廊（4b 明确不动它）
                    if (stat.Length > CorridorSlicer.MaxSegment + 0.06f)
                        Assert.AreEqual(CorridorRole.None, sources[s].Role,
                            Tag(seed) + "超过 28m 却没切，且不是 Role=None 的老走廊");
                    continue;
                }
                slicedCount++;
                int expected = Mathf.FloorToInt((stat.Length - 8f) / CorridorSlicer.StationSpacing);
                Assert.GreaterOrEqual(stat.Stations, 1, Tag(seed) + "切开了却没有站");
                Assert.LessOrEqual(Mathf.Abs(stat.Stations - expected), 1,
                    Tag(seed) + "站数 " + stat.Stations + " 偏离公式 " + expected + "（Length=" + stat.Length + "）");

                int offset, count;
                StatPieceRange(s, out offset, out count);
                Assert.AreEqual(stat.Stations * CorridorSlicer.VestibuleHalves + (stat.Stations + 1), count,
                    Tag(seed) + "块数 = 段数(站数+1) + 门斗半段(站数×2)");

                // 尾段 ≥6m
                Corridor tail = plan.Corridors[offset + count - 1];
                Assert.IsFalse(tail.Vestibule, Tag(seed) + "最后一块不该是门斗");
                Assert.GreaterOrEqual(tail.Length, 6f - 0.01f, Tag(seed) + "尾段不足 6m");
            }
            Assert.Greater(slicedCount, 0, Tag(seed) + "一个都没切");
        }

        // ──────────────────────────────────────────────────────────────────
        // 6. 切段前后总面积守恒（≤2%）
        // ──────────────────────────────────────────────────────────────────

        [Test]
        public void Slice_PreservesCorridorArea([Values(1, 7, 42)] int seed)
        {
            List<Corridor> sources;
            int syntheticIndex, legacyIndex;
            FloorPlan plan = BuildFixture(seed, out sources, out syntheticIndex, out legacyIndex);
            CorridorSlicer.Slice(plan, plan.Spec, Rng(seed));

            for (int s = 0; s < CorridorSlicer.LastStats.Count; s++)
            {
                if (!CorridorSlicer.LastStats[s].Sliced) continue;
                int offset, count;
                StatPieceRange(s, out offset, out count);
                float before = PolyGeom.Area(sources[s].Outline);
                float after = 0f;
                for (int k = 0; k < count; k++) after += PolyGeom.Area(plan.Corridors[offset + k].Outline);
                Assert.AreEqual(before, after, before * 0.02f,
                    Tag(seed) + "走廊 " + s + " 切段前后面积变化超过 2%（" + before + " → " + after + "）");
            }
        }

        // ──────────────────────────────────────────────────────────────────
        // 7. 幂等：第二次返回 0，plan 原样
        // ──────────────────────────────────────────────────────────────────

        [Test]
        public void Slice_IsIdempotent([Values(1, 7, 42)] int seed)
        {
            List<Corridor> sources;
            int syntheticIndex, legacyIndex;
            FloorPlan plan = BuildFixture(seed, out sources, out syntheticIndex, out legacyIndex);

            Assert.Greater(CorridorSlicer.Slice(plan, plan.Spec, Rng(seed)), 0, Tag(seed) + "第一次必须切到东西");
            string first = Snapshot(plan);
            int openings = plan.CorridorOpenings.Count;

            int second = CorridorSlicer.Slice(plan, plan.Spec, Rng(seed));

            Assert.AreEqual(0, second, Tag(seed) + "第二次调用必须返回 0");
            Assert.AreEqual(0, CorridorSlicer.LastSlicedCount, Tag(seed) + "第二次调用不该再切");
            Assert.AreEqual(first, Snapshot(plan), Tag(seed) + "第二次调用不许改动 plan.Corridors");
            Assert.AreEqual(openings, plan.CorridorOpenings.Count, Tag(seed) + "第二次调用不许再加门");
        }

        // ──────────────────────────────────────────────────────────────────
        // 8. 每块的空间帧自洽（CCW / 单位 Dir / Yaw / Rect / Length / Width）
        // ──────────────────────────────────────────────────────────────────

        [Test]
        public void Slice_PieceFramesAreConsistent([Values(1, 7, 42)] int seed)
        {
            List<Corridor> sources;
            int syntheticIndex, legacyIndex;
            FloorPlan plan = BuildFixture(seed, out sources, out syntheticIndex, out legacyIndex);
            CorridorSlicer.Slice(plan, plan.Spec, Rng(seed));

            for (int s = 0; s < CorridorSlicer.LastStats.Count; s++)
            {
                if (!CorridorSlicer.LastStats[s].Sliced) continue;
                int offset, count;
                StatPieceRange(s, out offset, out count);
                Vector2 srcDir = sources[s].Dir.normalized;
                for (int k = 0; k < count; k++)
                {
                    Corridor c = plan.Corridors[offset + k];
                    Assert.IsTrue(PolyGeom.IsCcw(c.Outline), Tag(seed) + "块不是世界系 CCW");
                    Assert.AreEqual(1f, c.Dir.magnitude, 1e-3f, Tag(seed) + "Dir 不是单位向量");
                    Assert.AreEqual(0f, Mathf.Abs(Vector2.Dot(c.Dir, srcDir)) - 1f, 1e-3f, Tag(seed) + "块 Dir 与源 Dir 不一致");
                    Assert.AreEqual(Mathf.Atan2(c.Dir.y, c.Dir.x), c.Yaw, 1e-4f, Tag(seed) + "Yaw 与 Dir 不一致");

                    RectF box = PolyGeom.BoundsOf(c.Outline);
                    Assert.AreEqual(box.X, c.Rect.X, 1e-2f, Tag(seed) + "Rect.X 与 Outline 不符");
                    Assert.AreEqual(box.Y, c.Rect.Y, 1e-2f, Tag(seed) + "Rect.Y 与 Outline 不符");
                    Assert.AreEqual(box.W, c.Rect.W, 1e-2f, Tag(seed) + "Rect.W 与 Outline 不符");
                    Assert.AreEqual(box.H, c.Rect.H, 1e-2f, Tag(seed) + "Rect.H 与 Outline 不符");

                    Vector2 perp = new Vector2(-srcDir.y, srcDir.x);
                    float lo, hi;
                    Range(c.Outline, srcDir, out lo, out hi);
                    Assert.AreEqual(hi - lo, c.Length, 1e-2f, Tag(seed) + "Length 与沿向跨度不符");
                    Range(c.Outline, perp, out lo, out hi);
                    Assert.AreEqual(hi - lo, c.Width, 1e-2f, Tag(seed) + "Width 与横向跨度不符");
                    Assert.AreEqual(c.Role, sources[s].Role, Tag(seed) + "Role 应沿用源走廊");
                }
            }
        }

        // ──────────────────────────────────────────────────────────────────
        // 9. 切到房间里就整条跳过（并把走廊原样留下）
        // ──────────────────────────────────────────────────────────────────

        [Test]
        public void Slice_SkipsCorridorThatWouldCutThroughRoom()
        {
            FloorPlan plan = new FloorPlan();
            plan.Spec = FloorSpec.Default(1);
            Corridor c = MakeSynthetic(new Vector2(0f, -600f), new Vector2(1f, 0f), 60f, 4.8f, CorridorRole.Boundary);
            plan.Corridors.Add(c);

            // 横跨走廊中段的房间（x∈[10,16]，y 覆盖整条带宽）
            Room room = new Room();
            room.Rect = new RectF(10f, -602.4f, 6f, 4.8f);
            room.Outline = PolyGeom.RectPoly(room.Rect);
            plan.Rooms.Add(room);

            string before = Snapshot(plan);
            Assert.AreEqual(0, CorridorSlicer.Slice(plan, plan.Spec, new System.Random(3)), "切到房间里的走廊必须被跳过");
            Assert.AreEqual(1, plan.Corridors.Count, "被跳过的走廊要原样留下");
            Assert.AreEqual(before, Snapshot(plan), "跳过时不许改动走廊");
            Assert.AreEqual(0, plan.CorridorOpenings.Count, "跳过时不许生成门");

            // 对照：把房间拿掉，同一条走廊就该被切开
            plan.Rooms.Clear();
            Assert.AreEqual(1, CorridorSlicer.Slice(plan, plan.Spec, new System.Random(3)), "没有房间阻挡时必须能切开");
        }

        // ──────────────────────────────────────────────────────────────────
        // 10. 切出来的每一块都还在源走廊多边形里
        // ──────────────────────────────────────────────────────────────────

        [Test]
        public void Slice_PiecesStayInsideSourceOutline([Values(1, 7, 42)] int seed)
        {
            List<Corridor> sources;
            int syntheticIndex, legacyIndex;
            FloorPlan plan = BuildFixture(seed, out sources, out syntheticIndex, out legacyIndex);
            CorridorSlicer.Slice(plan, plan.Spec, Rng(seed));

            int checkedPieces = 0;
            for (int s = 0; s < CorridorSlicer.LastStats.Count; s++)
            {
                if (!CorridorSlicer.LastStats[s].Sliced) continue;
                int offset, count;
                StatPieceRange(s, out offset, out count);
                Vector2[] srcOutline = sources[s].Outline;
                for (int k = 0; k < count; k++)
                {
                    Vector2 centroid = PolyGeom.Centroid(plan.Corridors[offset + k].Outline);
                    Assert.IsTrue(PolyGeom.Contains(srcOutline, centroid),
                        Tag(seed) + "块 " + (offset + k) + " 的质心跑到源走廊外面了");
                    checkedPieces++;
                }
            }
            Assert.Greater(checkedPieces, 0, Tag(seed) + "没有检查到任何块");
        }

        // ──────────────────────────────────────────────────────────────────
        // 11. 计数（兼给验收报告出数）
        // ──────────────────────────────────────────────────────────────────

        [Test]
        public void Slice_ReportsCounts([Values(1, 7, 42)] int seed)
        {
            List<Corridor> sources;
            int syntheticIndex, legacyIndex;
            FloorPlan plan = BuildFixture(seed, out sources, out syntheticIndex, out legacyIndex);
            int corridorsBefore = plan.Corridors.Count;
            int openingsBefore = plan.CorridorOpenings.Count;

            int sliced = CorridorSlicer.Slice(plan, plan.Spec, Rng(seed));

            int stations = 0;
            for (int i = 0; i < CorridorSlicer.LastStats.Count; i++)
                if (CorridorSlicer.LastStats[i].Sliced) stations += CorridorSlicer.LastStats[i].Stations;

            int expectedOpenings = openingsBefore + stations * 3;
            TestContext.WriteLine(Tag(seed) + "切段 " + sliced + " 条 / 站 " + stations + " / 门斗块 " +
                                  CorridorSlicer.LastVestibulePieces + " / 偏侧门 " + CorridorSlicer.LastSideDoors +
                                  " / 走廊 " + corridorsBefore + " → " + plan.Corridors.Count +
                                  " / 开口 " + openingsBefore + " → " + plan.CorridorOpenings.Count);

            Assert.Greater(sliced, 0, Tag(seed) + "必须有切段");
            Assert.Greater(CorridorSlicer.LastVestibulePieces, 0, Tag(seed) + "必须有门斗块");
            Assert.Greater(CorridorSlicer.LastSideDoors, 0, Tag(seed) + "必须有偏侧门");
            Assert.AreEqual(stations * CorridorSlicer.VestibuleHalves, CorridorSlicer.LastVestibulePieces,
                Tag(seed) + "门斗块数 = 站数 × 2");
            Assert.AreEqual(stations, CorridorSlicer.LastSideDoors, Tag(seed) + "偏侧门数 = 站数");
            Assert.AreEqual(expectedOpenings, plan.CorridorOpenings.Count,
                Tag(seed) + "每站应新增 3 道横墙门（两端居中 + 中线偏侧）");
        }

        static string Tag(int seed) { return "seed " + seed + ": "; }
    }
}
