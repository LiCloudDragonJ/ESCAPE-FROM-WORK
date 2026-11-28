using System.Collections.Generic;
using EscapeFromWork.LevelGen;
using NUnit.Framework;
using UnityEngine;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP2a 空间归一化：走廊多边形轮廓、走廊长轴框（Dir/Length/Width/Role）、房间 yaw、门洞法线。
    /// 全部断言真实 FloorGenerator 输出（固定 seed），不 mock 几何；每一步先证明集合非空，防真空通过。
    /// </summary>
    public class SpaceFrameTests
    {
        static readonly int[] Seeds = { 1, 7, 42 };

        static Vector2 ExpectedNormal(DoorSide s)
        {
            switch (s)
            {
                case DoorSide.North: return new Vector2(0f, 1f);
                case DoorSide.West: return new Vector2(-1f, 0f);
                case DoorSide.East: return new Vector2(1f, 0f);
                default: return new Vector2(0f, -1f);
            }
        }

        static void AssertCorridorOutlines(FloorPlan plan)
        {
            Assert.Greater(plan.Corridors.Count, 0, "走廊集合为空，轮廓断言会真空通过");
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                Corridor c = plan.Corridors[i];
                Assert.IsNotNull(c.Outline, "走廊 #" + i + " 的 Outline 仍为 null");
                Assert.GreaterOrEqual(c.Outline.Length, 3, "走廊 #" + i + " 的轮廓顶点少于 3");
                Assert.That(PolyGeom.Area(c.Outline), Is.EqualTo(c.Rect.Area).Within(1e-2f),
                    "走廊 #" + i + " 的轮廓面积与包围盒面积不一致");
            }
        }

        static void AssertCorridorFrames(FloorPlan plan)
        {
            Assert.Greater(plan.Corridors.Count, 0, "走廊集合为空，朝向断言会真空通过");
            for (int i = 0; i < plan.Corridors.Count; i++)
            {
                Corridor c = plan.Corridors[i];
                bool vertical = c.Vertical || c.Rect.H >= c.Rect.W;
                Vector2 axis = vertical ? Vector2.up : Vector2.right;
                Assert.That(c.Dir.magnitude, Is.EqualTo(1f).Within(1e-4f), "走廊 #" + i + " 的 Dir 不是单位向量");
                Assert.That(Vector2.Dot(c.Dir, axis), Is.GreaterThan(0.9999f), "走廊 #" + i + " 的 Dir 与期望轴不符");
                Assert.That(c.Length, Is.EqualTo(Mathf.Max(c.Rect.W, c.Rect.H)).Within(1e-3f), "走廊 #" + i + " 的 Length 错");
                Assert.That(c.Width, Is.EqualTo(Mathf.Min(c.Rect.W, c.Rect.H)).Within(1e-3f), "走廊 #" + i + " 的 Width 错");
                Assert.That(c.Role, Is.EqualTo(c.Main ? CorridorRole.ZoneMain : CorridorRole.ZoneSub),
                    "走廊 #" + i + " 的 Role 与 Main 不符");
            }
        }

        static void AssertDoorsNormalized(FloorPlan plan)
        {
            var doors = new List<Door>();
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Room r = plan.Rooms[i];
                if (r.HasDoor) doors.Add(r.Door);
                if (r.ExtraDoors != null) doors.AddRange(r.ExtraDoors);
            }
            doors.AddRange(plan.LoopDoors);
            doors.AddRange(plan.CorridorOpenings);

            Assert.Greater(doors.Count, 0, "门集合为空，法线断言会真空通过");
            for (int i = 0; i < doors.Count; i++)
            {
                Door d = doors[i];
                Assert.That(d.Normal.magnitude, Is.EqualTo(1f).Within(1e-4f), "门 #" + i + " 的 Normal 不是单位向量");
                Assert.That((d.Normal - ExpectedNormal(d.Side)).magnitude, Is.LessThan(1e-4f),
                    "门 #" + i + " 的 Normal 与 Side=" + d.Side + " 不一致");
            }
        }

        static void AssertRoomsZeroYaw(FloorPlan plan)
        {
            Assert.Greater(plan.Rooms.Count, 0, "房间集合为空，yaw 断言会真空通过");
            for (int i = 0; i < plan.Rooms.Count; i++)
                Assert.That(plan.Rooms[i].Yaw, Is.EqualTo(0f), "房间 #" + i + " 的 yaw 不是 0");
        }

        [Test]
        public void Corridors_HavePolygonOutlines_OnEverySeed()
        {
            for (int s = 0; s < Seeds.Length; s++)
            {
                FloorPlan plan = FloorGenerator.Generate(FloorSpec.Default(Seeds[s]));
                AssertCorridorOutlines(plan);
            }
        }

        [Test]
        public void CorridorFrames_MatchAxis()
        {
            for (int s = 0; s < Seeds.Length; s++)
            {
                FloorPlan plan = FloorGenerator.Generate(FloorSpec.Default(Seeds[s]));
                AssertCorridorFrames(plan);
            }
        }

        [Test]
        public void Doors_HaveUnitNormals_ConsistentWithSide()
        {
            for (int s = 0; s < Seeds.Length; s++)
            {
                FloorPlan plan = FloorGenerator.Generate(FloorSpec.Default(Seeds[s]));
                Assert.Greater(plan.Rooms.Count, 0, "房间集合为空，门的遍历会真空通过");
                AssertDoorsNormalized(plan);
            }
        }

        [Test]
        public void Rooms_HaveZeroYaw()
        {
            for (int s = 0; s < Seeds.Length; s++)
            {
                FloorPlan plan = FloorGenerator.Generate(FloorSpec.Default(Seeds[s]));
                AssertRoomsZeroYaw(plan);
            }
        }

        [Test]
        public void RaidPlans_AreNormalizedToo()
        {
            RaidPlan raid = SlicePlanner.Generate(1);
            Assert.Greater(raid.Floors.Count, 0, "切片计划没有楼层");
            for (int i = 0; i < raid.Floors.Count; i++)
            {
                FloorPlan plan = raid.Floors[i].Plan;
                Assert.IsNotNull(plan, "楼层 #" + i + " 没有 plan");
                AssertCorridorOutlines(plan);
                AssertCorridorFrames(plan);
                Assert.Greater(plan.Rooms.Count, 0, "楼层 #" + i + " 的房间集合为空");
                AssertDoorsNormalized(plan);
                AssertRoomsZeroYaw(plan);
            }
        }
    }
}
