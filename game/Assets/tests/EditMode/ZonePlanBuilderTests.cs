using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using EscapeFromWork.LevelGen;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP4f 区域管线入口：<see cref="ZonePlanBuilder.Build"/> 必须产出
    /// 「5–9 个区域 / 100+ 房间 / 20+ 走廊 / ≥3 个过渡带」，同 seed 两次完全一致，
    /// 房间轮廓非空且 CCW，房间+走廊铺满楼板 ≥98%（允许重叠，不扣重叠面积）。
    ///
    /// 这些门槛是「区域化平面真的铺出来了」的体检，不是精细审美指标：
    /// 数量不对说明 ZoneFill 某一段整段没跑（比如 Spec 没下发主题、Random 流撞车），
    /// 覆盖率不够说明外廓里有整块没被任何房间/走廊吃掉。
    /// </summary>
    public class ZonePlanBuilderTests
    {
        const float CoverageThreshold = 0.98f;

        static readonly Dictionary<int, FloorPlan> Cache = new Dictionary<int, FloorPlan>();

        static FloorPlan Plan(int seed)
        {
            FloorPlan plan;
            if (Cache.TryGetValue(seed, out plan)) return plan;
            plan = ZonePlanBuilder.Build(seed);
            Cache[seed] = plan;
            return plan;
        }

        static string Tag(int seed)
        {
            return "seed " + seed + ": ";
        }

        static float CorridorArea(Corridor c)
        {
            if (c.Outline != null && c.Outline.Length >= 3) return PolyGeom.Area(c.Outline);
            return c.Rect.Area;
        }

        // ------------------------------------------------------------------ ① 区域数

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        public void Build_ZoneCountIsFiveToNine(int seed)
        {
            FloorPlan plan = Plan(seed);
            Assert.GreaterOrEqual(plan.ZoneRegions.Count, 5,
                Tag(seed) + "only " + plan.ZoneRegions.Count + " zones");
            Assert.LessOrEqual(plan.ZoneRegions.Count, 9,
                Tag(seed) + "too many zones: " + plan.ZoneRegions.Count);
        }

        // ------------------------------------------------------- ②③ 房间数 / 走廊数

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        public void Build_HasRoomsAndCorridors(int seed)
        {
            FloorPlan plan = Plan(seed);
            Assert.Greater(plan.Rooms.Count, 100,
                Tag(seed) + "only " + plan.Rooms.Count + " rooms");
            Assert.Greater(plan.Corridors.Count, 20,
                Tag(seed) + "only " + plan.Corridors.Count + " corridors");
        }

        // ------------------------------------------------------------- ④ 过渡带

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        public void Build_HasTransitions(int seed)
        {
            FloorPlan plan = Plan(seed);
            Assert.GreaterOrEqual(plan.Transitions.Count, ZoneConnect.MinTransitions,
                Tag(seed) + "only " + plan.Transitions.Count + " transitions");
        }

        // --------------------------------------------------------------- ⑤ 确定性

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        public void Build_IsDeterministic(int seed)
        {
            FloorPlan a = Plan(seed);
            FloorPlan b = ZonePlanBuilder.Build(seed);

            Assert.AreEqual(a.Rooms.Count, b.Rooms.Count,
                Tag(seed) + "room count changed between two builds");
            Assert.AreEqual(a.Corridors.Count, b.Corridors.Count,
                Tag(seed) + "corridor count changed between two builds");
            Assert.AreEqual(a.ZoneRegions.Count, b.ZoneRegions.Count,
                Tag(seed) + "zone count changed between two builds");
            Assert.AreEqual(a.Transitions.Count, b.Transitions.Count,
                Tag(seed) + "transition count changed between two builds");
        }

        // -------------------------------------------------- ⑥ 房间轮廓非空且 CCW

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        public void Build_RoomOutlinesAreNonEmptyCcw(int seed)
        {
            FloorPlan plan = Plan(seed);
            Assert.Greater(plan.Rooms.Count, 0, Tag(seed) + "no rooms");
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                Assert.IsNotNull(room.Outline, Tag(seed) + "room " + i + " has no outline");
                Assert.GreaterOrEqual(room.Outline.Length, 3,
                    Tag(seed) + "room " + i + " outline has " + room.Outline.Length + " points");
                Assert.IsTrue(PolyGeom.IsCcw(room.Outline),
                    Tag(seed) + "room " + i + " outline is not CCW");
            }
        }

        // ------------------------------------------------------- ⑦ 铺地覆盖率

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        public void Build_CoversMostOfTheFloor(int seed)
        {
            FloorPlan plan = Plan(seed);
            float floorArea = plan.Envelope != null && plan.Envelope.Area > 1f
                ? plan.Envelope.Area
                : plan.Bounds.Area;
            Assert.Greater(floorArea, 1f, Tag(seed) + "floor area is degenerate");

            float covered = 0f;

            // 房间：RoomShape.AreaOf 带 Rect 兜底（Outline 缺失时退回矩形面积）。
            for (int i = 0; i < plan.Rooms.Count; i++) covered += RoomShape.AreaOf(plan.Rooms[i]);

            // 走廊：轮廓面积，缺轮廓时退回矩形面积。
            for (int i = 0; i < plan.Corridors.Count; i++) covered += CorridorArea(plan.Corridors[i]);

            // 过渡带：从两个区域各挖掉一半、既是可走地面又不计入房间/走廊，
            // 所以覆盖率必须把它算进来，否则每层 3–10 个过渡带会稳定拉低 2–4 个百分点。
            for (int i = 0; i < plan.Transitions.Count; i++)
            {
                Vector2[] poly = plan.Transitions[i].Poly;
                if (poly != null && poly.Length >= 3) covered += PolyGeom.Area(poly);
            }

            float ratio = covered / floorArea;
            Assert.GreaterOrEqual(ratio, CoverageThreshold,
                Tag(seed) + "covered " + (ratio * 100f).ToString("F1") + "% of the floor ("
                + covered.ToString("F0") + "/" + floorArea.ToString("F0") + " m²)");
        }

        // ------------------------------------------------------------ 附加：标记位

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        public void Build_MarksSpecZoneDriven(int seed)
        {
            FloorPlan plan = Plan(seed);
            Assert.IsNotNull(plan.Spec, Tag(seed) + "plan has no spec");
            Assert.IsTrue(plan.Spec.ZoneDriven,
                Tag(seed) + "spec.ZoneDriven must be true after Build");
        }
    }
}
