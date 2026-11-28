using System.Collections.Generic;
using EscapeFromWork.LevelGen;
using NUnit.Framework;
using UnityEngine;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP4e-2：<c>UsePolyWalls</c> 打开后，实心腔体（void）必须按空间的多边形轮廓判"可走"，
    /// 而不是按房间的轴对齐 <c>Rect</c>。合成平面 = 60×40 矩形外廓 + 一个 45° 旋转的 20×12 房间
    /// （四周留 4m 以上空隙、没有别的空间）：房间 AABB 的四角就是"轮廓外、Rect 内"的四个三角区。
    /// 老口径把整个 AABB 当可走，那四块三角区既没有墙也没有实心（墙后藏着一条能走进去的死角）；
    /// 新口径必须用实心盒盖住四角，同时一块实心都不许探进房间轮廓。
    /// </summary>
    public class PolyVoidTests
    {
        FloorPlan _plan;
        Vector2[] _roomRing;

        [SetUp]
        public void SetUp()
        {
            // 静态全局开关：先复位，绝不让上一根测试留下的 true 影响这里。
            FloorGeometry.UsePolyWalls = false;
            _plan = BuildPlan(out _roomRing);
        }

        [TearDown]
        public void TearDown()
        {
            // 这个开关是过程级静态量，泄漏出去会把别的测试的墙体/腔体口径全部改掉。
            FloorGeometry.UsePolyWalls = false;
        }

        // ---------------------------------------------------------------- 合成平面

        static FloorPlan BuildPlan(out Vector2[] ring)
        {
            FloorPlan plan = new FloorPlan();
            plan.Spec = FloorSpec.Default(11);
            plan.Bounds = new RectF(0f, 0f, 60f, 40f);
            plan.Envelope = RectEnvelope(60f, 40f);

            // 20×12 的矩形绕 +Z 转 45°：中心 (30,20)，长轴沿 (1,1)。
            ring = PolyGeom.OrientedRectPoly(new Vector2(30f, 20f), new Vector2(1f, 1f), 20f, 12f);

            Room room = new Room();
            room.Rect = PolyGeom.BoundsOf(ring);
            room.Outline = ring;
            room.Yaw = Mathf.PI * 0.25f;
            plan.Rooms.Add(room);
            return plan;
        }

        /// <summary>矩形外廓（不走 FloorEnvelope.Build）：需要的是一条确定的、无缺口的边界。</summary>
        static EnvelopeShape RectEnvelope(float width, float height)
        {
            EnvelopeShape shape = new EnvelopeShape();
            shape.Outline = new[]
            {
                new Vector2(0f, 0f), new Vector2(width, 0f),
                new Vector2(width, height), new Vector2(0f, height),
            };
            shape.Pieces = new List<Vector2[]> { shape.Outline };
            shape.Area = width * height;
            shape.NotchCount = 0;
            shape.Bounds = new RectF(0f, 0f, width, height);
            return shape;
        }

        static List<BoxSpec> CollectVoid(FloorPlan plan)
        {
            List<BoxSpec> boxes = new List<BoxSpec>();
            FloorGeometry.CollectVoidBoxes(plan, boxes);
            return boxes;
        }

        // ---------------------------------------------------------------- ①轮廓不被吃掉

        [Test]
        public void PolyVoidMass_NeverEntersTheRoomOutline()
        {
            FloorGeometry.UsePolyWalls = true;
            List<BoxSpec> boxes = CollectVoid(_plan);

            Assert.Greater(boxes.Count, 0, "多边口径下实心腔体不该是空的");

            float overlap = 0f;
            for (int i = 0; i < boxes.Count; i++)
            {
                Vector2[] clipped = PolyGeom.ClipConvex(FootprintQuad(boxes[i]), _roomRing);
                if (clipped.Length >= 3) overlap += PolyGeom.Area(clipped);
            }
            // 0.2m 格子 + 半格让位的数值残差，量级 1e-3㎡；1e-2 是给"一格宽"留的余量。
            Assert.LessOrEqual(overlap, 0.01f, "实心盒与房间轮廓的交叠面积应≈0，实际 " + overlap.ToString("F4") + " ㎡");
        }

        // ---------------------------------------------------------------- ②四角被盖住

        [Test]
        public void PolyVoidMass_FillsTheFourAabbCornersOutsideTheRoom()
        {
            FloorGeometry.UsePolyWalls = true;
            List<BoxSpec> boxes = CollectVoid(_plan);
            AssertCornersCovered(boxes, true);
        }

        // ---------------------------------------------------------------- ③旧路径逐字节不变

        [Test]
        public void RectPath_IsUntouched_AndLeavesTheCornersEmpty()
        {
            FloorGeometry.UsePolyWalls = false;
            List<BoxSpec> first = CollectVoid(_plan);
            List<BoxSpec> second = CollectVoid(_plan);

            Assert.AreEqual(first.Count, second.Count, "同一平面两次调用的盒数必须相同");
            for (int i = 0; i < first.Count; i++)
            {
                Assert.AreEqual(first[i].Center.x, second[i].Center.x, 1e-6f, "盒 " + i + " 的中心 x 不稳定");
                Assert.AreEqual(first[i].Center.y, second[i].Center.y, 1e-6f, "盒 " + i + " 的中心 y 不稳定");
                Assert.AreEqual(first[i].Center.z, second[i].Center.z, 1e-6f, "盒 " + i + " 的中心 z 不稳定");
                Assert.AreEqual(first[i].Size.x, second[i].Size.x, 1e-6f, "盒 " + i + " 的尺寸 x 不稳定");
                Assert.AreEqual(first[i].Size.y, second[i].Size.y, 1e-6f, "盒 " + i + " 的尺寸 y 不稳定");
                Assert.AreEqual(first[i].Size.z, second[i].Size.z, 1e-6f, "盒 " + i + " 的尺寸 z 不稳定");
                Assert.AreEqual(first[i].Yaw, second[i].Yaw, 1e-6f, "盒 " + i + " 的朝向不稳定");
            }

            // 旧口径把房间 Rect 整块当可走：四个三角区不可能有实心盒。
            AssertCornersCovered(first, false);
        }

        // ---------------------------------------------------------------- ④诊断

        [Test]
        public void PolyVoidProbe_SeesWalkableAndSolidCells()
        {
            int walkCells, solidCells;
            FloorGeometry.CollectPolyVoidProbe(_plan, out walkCells, out solidCells);

            // 房间 20×12 = 240㎡ ⇒ 240 / 0.2² ≈ 6000 格可走；外廓内剩下的都该是实心。
            Assert.Greater(walkCells, 5000, "多边形可走格数偏少：" + walkCells);
            Assert.Greater(solidCells, 5000, "多边形实心格数偏少：" + solidCells);
            Assert.Less(walkCells, solidCells, "这个合成平面里实心面积应远大于房间面积");

            FloorGeometry.CollectPolyVoidProbe(null, out int emptyWalk, out int emptySolid);
            Assert.AreEqual(0, emptyWalk, "空 plan 不该有可走格");
            Assert.AreEqual(0, emptySolid, "空 plan 不该有实心格");
        }

        // ---------------------------------------------------------------- 断言工具

        /// <summary>房间 AABB 的四个角：各往里收 0.7m 采样（那里离轮廓 > 4m，是纯实心区）。</summary>
        void AssertCornersCovered(List<BoxSpec> boxes, bool shouldBeCovered)
        {
            RectF bounds = PolyGeom.BoundsOf(_roomRing);
            Vector2 center = bounds.Center;
            Vector2[] corners =
            {
                new Vector2(bounds.X, bounds.Y),
                new Vector2(bounds.XMax, bounds.Y),
                new Vector2(bounds.XMax, bounds.YMax),
                new Vector2(bounds.X, bounds.YMax),
            };

            for (int i = 0; i < corners.Length; i++)
            {
                Vector2 inward = (center - corners[i]).normalized;
                Vector2 sample = corners[i] + inward * 0.7f;
                Assert.IsFalse(PolyGeom.Contains(_roomRing, sample), "采样点必须落在房间轮廓外（角 " + i + "）");

                bool hit = false;
                for (int b = 0; b < boxes.Count && !hit; b++) hit = FootprintContains(boxes[b], sample);
                if (shouldBeCovered)
                    Assert.IsTrue(hit, "AABB 角 " + i + " 应被实心盒盖住（采样 " + sample.x.ToString("F2") + ", " + sample.y.ToString("F2") + "）");
                else
                    Assert.IsFalse(hit, "旧口径下 AABB 角 " + i + " 整块是可走的，不该有实心盒");
            }
        }

        /// <summary>盒在 XZ 平面上的四个角（CCW，BoxSpec 约定：局部 +X → (cos, −sin)）。</summary>
        static Vector2[] FootprintQuad(BoxSpec box)
        {
            Vector2 c = new Vector2(box.Center.x, box.Center.z);
            Vector2 d = new Vector2(Mathf.Cos(box.Yaw), -Mathf.Sin(box.Yaw)) * (box.Size.x * 0.5f);
            Vector2 p = new Vector2(Mathf.Sin(box.Yaw), Mathf.Cos(box.Yaw)) * (box.Size.z * 0.5f);
            return new[] { c - d - p, c + d - p, c + d + p, c - d + p };
        }

        static bool FootprintContains(BoxSpec box, Vector2 point)
        {
            float cos = Mathf.Cos(box.Yaw), sin = Mathf.Sin(box.Yaw);
            float u = point.x - box.Center.x;
            float v = point.y - box.Center.z;
            float localX = u * cos - v * sin;
            float localZ = u * sin + v * cos;
            return Mathf.Abs(localX) <= box.Size.x * 0.5f + 1e-3f
                && Mathf.Abs(localZ) <= box.Size.z * 0.5f + 1e-3f;
        }
    }
}
