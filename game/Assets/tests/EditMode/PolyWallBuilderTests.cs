using System.Collections.Generic;
using EscapeFromWork.LevelGen;
using NUnit.Framework;
using UnityEngine;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// PolyWallBuilder（WP4e-3：墙网重建）的几何契约：
    /// 共线聚合成一面墙（两侧内缩/端点差几厘米也只发一片）、贴楼板外廓的边交给外壳、
    /// 同一面墙上的门一次切完（每洞一块门楣）、楼梯/核心筒范围内不发墙、合并后总长不许变长。
    ///
    /// 平面都是合成的（直接 new FloorPlan，不走 FloorGenerator），断言值对着实现公式手写。
    /// </summary>
    public class PolyWallBuilderTests
    {
        const float CeilH = FloorGeometry.CeilingY;
        const float DoorH = FloorGeometry.DoorHeight;
        /// <summary>FloorSpec.Default 的 WallInset = 0.2 → WallBodyThickness = max(0.2, 0.4) = 0.4。</summary>
        const float Body = 0.4f;
        const float LineTolerance = 0.06f;

        /// <summary>合成平面的关键几何：测试断言直接引用这些点，避免各处再抄一遍坐标。</summary>
        sealed class Fixture
        {
            public FloorPlan Plan;
            /// <summary>矩形房 R1 与走廊 C1 共用的墙（R1 的南墙，z = 14）。</summary>
            public Vector2 SharedA, SharedB;
            /// <summary>45° 房 R2 与斜走廊 C2 共用的斜墙。</summary>
            public Vector2 DiagonalA, DiagonalB;
            /// <summary>斜墙上的门（门洞中心）。</summary>
            public Vector2 DiagonalDoor;
            /// <summary>矩形房 R1 的轮廓环（CCW）。</summary>
            public Vector2[] RectRing;
            /// <summary>全部空间轮廓，用于"盒朝向必须平行于某条轮廓边"与"角部对接"判定。</summary>
            public readonly List<Vector2[]> Rings = new List<Vector2[]>();
        }

        // ------------------------------------------------------------------ 合成平面

        static Fixture Build()
        {
            Fixture f = new Fixture();
            f.Plan = new FloorPlan();
            f.Plan.Spec = FloorSpec.Default(4);
            f.Plan.Bounds = new RectF(0f, 0f, 60f, 40f);
            f.Plan.Envelope = RectEnvelope(60f, 40f);

            // R1：轴对齐矩形房 6..26 × 14..28。
            f.RectRing = new[]
            {
                new Vector2(6f, 14f), new Vector2(26f, 14f),
                new Vector2(26f, 28f), new Vector2(6f, 28f),
            };
            f.SharedA = f.RectRing[0];
            f.SharedB = f.RectRing[1];

            // C1：轴对齐走廊 6..26 × 8..14，北墙就是 R1 的南墙（端点完全相同 → 必须聚成一面墙）。
            Vector2[] corridorRing =
            {
                new Vector2(6f, 8f), new Vector2(26f, 8f),
                new Vector2(26f, 14f), new Vector2(6f, 14f),
            };

            // R2：45° 旋转的矩形房，以 (38,10)→(52,24) 为一边、向左法线方向进深 8 m。
            // C2：45° 斜走廊，复用同一对端点、向反方向展宽 4 m —— 两面墙完全共线共段。
            Vector2 u = new Vector2(1f, 1f).normalized;      // 斜墙方向
            Vector2 n = new Vector2(-u.y, u.x);              // 左法线（CCW 内侧）
            f.DiagonalA = new Vector2(38f, 10f);
            f.DiagonalB = new Vector2(52f, 24f);
            Vector2 a = f.DiagonalA, b = f.DiagonalB;
            const float roomDepth = 8f;
            const float corridorWidth = 4f;
            Vector2[] diagonalRoomRing = { a, b, b + n * roomDepth, a + n * roomDepth };
            Vector2[] diagonalCorridorRing = { b, a, a - n * corridorWidth, b - n * corridorWidth };
            f.DiagonalDoor = (a + b) * 0.5f;

            // R3：贴外廓西墙的房间（x = 0 那条边与楼板外廓共线 → 必须跳过，交给外壳）。
            Vector2[] edgeRing =
            {
                new Vector2(0f, 30f), new Vector2(16f, 30f),
                new Vector2(16f, 38f), new Vector2(0f, 38f),
            };

            Room r1 = new Room();
            r1.Rect = new RectF(6f, 14f, 20f, 14f);
            r1.Outline = f.RectRing;

            Room r2 = new Room();
            r2.Rect = PolyGeom.BoundsOf(diagonalRoomRing);
            r2.Outline = diagonalRoomRing;
            r2.HasDoor = true;
            r2.Door = new Door { Center = f.DiagonalDoor, Side = DoorSide.North, Width = 1.4f };

            Room r3 = new Room();
            r3.Rect = new RectF(0f, 30f, 16f, 8f);
            r3.Outline = edgeRing;
            r3.HasDoor = true;
            r3.Door = new Door { Center = new Vector2(8f, 30f), Side = DoorSide.South, Width = 1.6f };

            f.Plan.Rooms.Add(r1);
            f.Plan.Rooms.Add(r2);
            f.Plan.Rooms.Add(r3);

            Corridor c1 = new Corridor();
            c1.Rect = new RectF(6f, 8f, 20f, 6f);
            c1.Outline = corridorRing;
            c1.Main = true;
            c1.Role = CorridorRole.ZoneMain;

            Corridor c2 = new Corridor();
            c2.Rect = PolyGeom.BoundsOf(diagonalCorridorRing);
            c2.Outline = diagonalCorridorRing;
            c2.Role = CorridorRole.ZoneSub;

            f.Plan.Corridors.Add(c1);
            f.Plan.Corridors.Add(c2);

            f.Rings.Add(f.RectRing);
            f.Rings.Add(corridorRing);
            f.Rings.Add(diagonalRoomRing);
            f.Rings.Add(diagonalCorridorRing);
            f.Rings.Add(edgeRing);
            return f;
        }

        /// <summary>矩形外廓（不走 FloorEnvelope.Build）：外墙跳过的断言需要一条确定的边界线。</summary>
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

        /// <summary>两间房共用一条边界、但两条边在法向上错开 0.2 m（都在 0.30 m 合并容差内）。</summary>
        static FloorPlan OffsetSharedPlan()
        {
            FloorPlan plan = new FloorPlan();
            plan.Spec = FloorSpec.Default(7);
            plan.Bounds = new RectF(0f, 0f, 60f, 40f);
            plan.Envelope = RectEnvelope(60f, 40f);

            Room lower = new Room();
            lower.Rect = new RectF(10f, 2f, 20f, 8f);        // 10..30 × 2..10
            Room upper = new Room();
            upper.Rect = new RectF(10f, 10.2f, 20f, 8f);     // 10..30 × 10.2..18.2

            plan.Rooms.Add(lower);
            plan.Rooms.Add(upper);
            return plan;
        }

        static FloorPlan SingleRoomPlan(float x, float y, float width, float height)
        {
            FloorPlan plan = new FloorPlan();
            plan.Spec = FloorSpec.Default(6);
            plan.Bounds = new RectF(0f, 0f, 60f, 40f);
            plan.Envelope = RectEnvelope(60f, 40f);
            Room room = new Room();
            room.Rect = new RectF(x, y, width, height);
            plan.Rooms.Add(room);
            return plan;
        }

        static List<BoxSpec> Collect(FloorPlan plan)
        {
            List<BoxSpec> boxes = new List<BoxSpec>();
            PolyWallBuilder.Collect(plan, boxes);
            return boxes;
        }

        // ---------------------------------------------------------------- 盒的几何工具

        /// <summary>盒的局部 +X 在世界 XZ 平面上的方向（BoxSpec 约定：x → (cos, −sin)）。</summary>
        static Vector2 Dir(BoxSpec box) { return new Vector2(Mathf.Cos(box.Yaw), -Mathf.Sin(box.Yaw)); }

        /// <summary>盒的局部 +Z（墙厚方向）在世界 XZ 平面上的方向。</summary>
        static Vector2 Perp(BoxSpec box) { return new Vector2(Mathf.Sin(box.Yaw), Mathf.Cos(box.Yaw)); }

        static Vector2 Center2D(BoxSpec box) { return new Vector2(box.Center.x, box.Center.z); }

        static float PerpDistance(Vector2 a, Vector2 b, Vector2 p)
        {
            Vector2 d = b - a;
            float length = d.magnitude;
            if (length < 1e-6f) return (p - a).magnitude;
            return Mathf.Abs(d.x * (p.y - a.y) - d.y * (p.x - a.x)) / length;
        }

        static float Along(Vector2 a, Vector2 b, Vector2 p)
        {
            return Vector2.Dot(p - a, (b - a).normalized);
        }

        /// <summary>盒中心是否落在 a→b 这条墙线上（垂距容差 6 cm）。</summary>
        static bool CenterOnLine(BoxSpec box, Vector2 a, Vector2 b)
        {
            return PerpDistance(a, b, Center2D(box)) <= LineTolerance;
        }

        /// <summary>盒中心在墙线方向上的投影是否落在 [−0.1, L+0.1]（排掉同一延长线上的别的墙）。</summary>
        static bool ProjectionOnSpan(BoxSpec box, Vector2 a, Vector2 b)
        {
            float s = Along(a, b, Center2D(box));
            return s >= -0.1f && s <= (b - a).magnitude + 0.1f;
        }

        static bool IsFullHeight(BoxSpec box)
        {
            return Mathf.Abs(box.Center.y - CeilH * 0.5f) <= 0.02f && Mathf.Abs(box.Size.y - CeilH) <= 0.02f;
        }

        static bool IsLintel(BoxSpec box)
        {
            return Mathf.Abs(box.Center.y - (DoorH + CeilH) * 0.5f) <= 0.02f
                && Mathf.Abs(box.Size.y - (CeilH - DoorH)) <= 0.02f;
        }

        /// <summary>落在 a→b 这条墙线上（且投影在区间内）的盒；fullHeightOnly 时只留整高墙段。</summary>
        static List<BoxSpec> OnLine(List<BoxSpec> boxes, Vector2 a, Vector2 b, bool fullHeightOnly)
        {
            List<BoxSpec> result = new List<BoxSpec>();
            for (int i = 0; i < boxes.Count; i++)
            {
                if (!CenterOnLine(boxes[i], a, b)) continue;
                if (!ProjectionOnSpan(boxes[i], a, b)) continue;
                if (fullHeightOnly && !IsFullHeight(boxes[i])) continue;
                result.Add(boxes[i]);
            }
            return result;
        }

        /// <summary>点在（可旋转）盒的 XZ footprint 里；inflate 给边界点留余量。</summary>
        static bool FootprintContains(BoxSpec box, Vector2 p, float inflate)
        {
            Vector2 rel = new Vector2(p.x - box.Center.x, p.y - box.Center.z);
            float dx = Vector2.Dot(rel, Dir(box));
            float dz = Vector2.Dot(rel, Perp(box));
            return Mathf.Abs(dx) <= box.Size.x * 0.5f + inflate
                && Mathf.Abs(dz) <= box.Size.z * 0.5f + inflate;
        }

        /// <summary>盒在给定轴上的投影区间（轴是 XZ 平面内的单位向量）。</summary>
        static void Project(BoxSpec box, Vector2 axis, out float min, out float max)
        {
            Vector2 center = Center2D(box);
            float c = center.x * axis.x + center.y * axis.y;
            float half = Mathf.Abs(axis.x * Dir(box).x + axis.y * Dir(box).y) * box.Size.x * 0.5f
                       + Mathf.Abs(axis.x * Perp(box).x + axis.y * Perp(box).y) * box.Size.z * 0.5f;
            min = c - half;
            max = c + half;
        }

        /// <summary>两盒的 XZ footprint 是否相交（分离轴定理；只接触不算相交）。</summary>
        static bool FootprintsOverlap(BoxSpec a, BoxSpec b)
        {
            Vector2[] axes = { Dir(a), Perp(a), Dir(b), Perp(b) };
            for (int i = 0; i < axes.Length; i++)
            {
                float amin, amax, bmin, bmax;
                Project(a, axes[i], out amin, out amax);
                Project(b, axes[i], out bmin, out bmax);
                if (amax <= bmin + 1e-3f || bmax <= amin + 1e-3f) return false;
            }
            return true;
        }

        static bool Overlap3D(BoxSpec a, BoxSpec b)
        {
            float top = Mathf.Min(a.Center.y + a.Size.y * 0.5f, b.Center.y + b.Size.y * 0.5f);
            float bottom = Mathf.Max(a.Center.y - a.Size.y * 0.5f, b.Center.y - b.Size.y * 0.5f);
            if (top - bottom <= 1e-3f) return false;
            return FootprintsOverlap(a, b);
        }

        /// <summary>两盒是否平行（yaw 差 0 或 π 都算平行）。</summary>
        static bool Parallel(BoxSpec a, BoxSpec b)
        {
            return Mathf.Abs(Mathf.Sin(a.Yaw - b.Yaw)) < 1e-3f;
        }

        /// <summary>平行两盒的墙线距离（沿 a 的墙厚方向量的中心距）。</summary>
        static float LineDistance(BoxSpec a, BoxSpec b)
        {
            Vector2 pa = Perp(a);
            return Mathf.Abs((b.Center.x - a.Center.x) * pa.x + (b.Center.z - a.Center.z) * pa.y);
        }

        /// <summary>盒沿给定轴的投影区间（平行两盒比较沿墙方向的重叠时用同一根轴）。</summary>
        static void SpanOn(BoxSpec box, Vector2 axis, out float lo, out float hi)
        {
            Project(box, axis, out lo, out hi);
        }

        /// <summary>所有轮廓边上"唯一"边的总长（端点量化到 1 cm、无序去重）。</summary>
        static float UniqueEdgeLength(List<Vector2[]> rings)
        {
            HashSet<string> seen = new HashSet<string>();
            float total = 0f;
            for (int r = 0; r < rings.Count; r++)
            {
                Vector2[] ring = rings[r];
                for (int i = 0; i < ring.Length; i++)
                {
                    Vector2 a = ring[i];
                    Vector2 b = ring[(i + 1) % ring.Length];
                    float length = (b - a).magnitude;
                    if (length < 1e-3f) continue;

                    int ax = Mathf.RoundToInt(a.x * 100f), ay = Mathf.RoundToInt(a.y * 100f);
                    int bx = Mathf.RoundToInt(b.x * 100f), by = Mathf.RoundToInt(b.y * 100f);
                    bool forward = ax < bx || (ax == bx && ay <= by);
                    string key = forward
                        ? ax + "," + ay + "|" + bx + "," + by
                        : bx + "," + by + "|" + ax + "," + ay;
                    if (seen.Add(key)) total += length;
                }
            }
            return total;
        }

        // -------------------------------------------------------------------- 基本契约

        /// <summary>①两个空间共用的同一面墙只发一次：盒中心落在该边中点上的盒恰好 1 个。</summary>
        [Test]
        public void SharedWallBetweenTwoSpaces_IsEmittedOnce()
        {
            Fixture f = Build();
            List<BoxSpec> boxes = Collect(f.Plan);
            Vector2 mid = (f.SharedA + f.SharedB) * 0.5f;

            int atMidpoint = 0;
            int onLine = 0;
            for (int i = 0; i < boxes.Count; i++)
            {
                if (Mathf.Abs(boxes[i].Center.x - mid.x) <= 0.05f && Mathf.Abs(boxes[i].Center.z - mid.y) <= 0.05f)
                    atMidpoint++;
                if (CenterOnLine(boxes[i], f.SharedA, f.SharedB) && ProjectionOnSpan(boxes[i], f.SharedA, f.SharedB))
                    onLine++;
            }

            Assert.AreEqual(1, atMidpoint, "共用墙在边中点处只该有一个盒，实际 " + atMidpoint);
            Assert.AreEqual(1, onLine, "共用墙整条线上只该有一段墙，实际 " + onLine);
            Assert.Greater(boxes.Count, 15, "合成平面应该发出十几段以上的墙，实际 " + boxes.Count);
        }

        /// <summary>②矩形房四条边各发一段墙；贴楼板外廓的那条边跳过、交给外壳。</summary>
        [Test]
        public void RectangleRoom_EmitsOneWallPerEdge_AndEnvelopeEdgesAreSkipped()
        {
            Fixture f = Build();
            List<BoxSpec> boxes = Collect(f.Plan);

            for (int i = 0; i < f.RectRing.Length; i++)
            {
                Vector2 a = f.RectRing[i];
                Vector2 b = f.RectRing[(i + 1) % f.RectRing.Length];
                List<BoxSpec> segments = OnLine(boxes, a, b, true);
                Assert.AreEqual(1, segments.Count, "矩形房第 " + i + " 条边应恰好一段整高墙，实际 " + segments.Count);
            }

            // R3 的西墙整段贴在楼板外廓 x = 0 上：必须计一次 skip，且没有盒落在边界线上。
            Assert.AreEqual(1, PolyWallBuilder.LastSkips, "只有 R3 的西墙贴外廓，应为 1 条 skip");

            for (int i = 0; i < boxes.Count; i++)
            {
                Assert.Greater(Mathf.Abs(boxes[i].Center.x), 0.05f, "贴外廓 x=0 的边不该发墙");
                Assert.Greater(Mathf.Abs(boxes[i].Center.z), 0.05f, "贴外廓 z=0 的边不该发墙");
                Assert.Less(boxes[i].Center.x, 59.95f, "贴外廓 x=W 的边不该发墙");
                Assert.Less(boxes[i].Center.z, 39.95f, "贴外廓 z=H 的边不该发墙");
            }
        }

        /// <summary>③门洞两侧各有一段墙，门洞正上方有门楣（高度 = ceilH − 2.1，中心在两者之间）。</summary>
        [Test]
        public void DoorOpening_LeavesWallOnBothSides_AndALintelAbove()
        {
            Fixture f = Build();
            List<BoxSpec> boxes = Collect(f.Plan);

            Vector2 a = f.DiagonalA;
            Vector2 b = f.DiagonalB;
            float length = (b - a).magnitude;
            float sDoor = Along(a, b, f.DiagonalDoor);

            int left = 0, right = 0, lintels = 0;
            for (int i = 0; i < boxes.Count; i++)
            {
                BoxSpec box = boxes[i];
                if (!CenterOnLine(box, a, b)) continue;
                if (!ProjectionOnSpan(box, a, b)) continue;
                float s = Along(a, b, Center2D(box));

                if (IsLintel(box))
                {
                    lintels++;
                    Assert.AreEqual(CeilH - DoorH, box.Size.y, 0.02f, "门楣高度应是 ceilH − 2.1");
                    Assert.AreEqual((DoorH + CeilH) * 0.5f, box.Center.y, 0.02f, "门楣中心应在 (2.1 + ceilH)/2");
                    Assert.AreEqual(1.4f, box.Size.x, 0.05f, "门楣宽度应等于门洞宽");
                    Assert.AreEqual(Body, box.Size.z, 0.02f, "门楣厚度应等于墙厚");
                    Assert.Less(Mathf.Abs(s - sDoor), 0.05f, "门楣应正对门洞中心");
                    continue;
                }

                Assert.IsTrue(IsFullHeight(box), "墙线上的非门楣盒应是整高墙段");
                if (s < sDoor) left++;
                else right++;
            }

            Assert.AreEqual(1, left, "门洞左侧应恰好一段墙");
            Assert.AreEqual(1, right, "门洞右侧应恰好一段墙");
            Assert.AreEqual(1, lintels, "门洞上方应恰好一个门楣");
            Assert.Greater(length, 10f, "斜墙应足够长，门洞两侧才都有墙");
        }

        /// <summary>④所有盒的朝向都与某条多边形边平行（45° 斜墙不能被发成轴对齐盒）。</summary>
        [Test]
        public void EveryBoxIsParallelToAnOutlineEdge()
        {
            Fixture f = Build();
            List<float> edgeYaws = new List<float>();
            for (int r = 0; r < f.Rings.Count; r++)
            {
                Vector2[] ring = f.Rings[r];
                for (int i = 0; i < ring.Length; i++)
                {
                    Vector2 a = ring[i];
                    Vector2 b = ring[(i + 1) % ring.Length];
                    if ((b - a).sqrMagnitude < 0.0001f) continue;
                    edgeYaws.Add(Mathf.Atan2(-(b.y - a.y), b.x - a.x));
                }
            }

            List<BoxSpec> boxes = Collect(f.Plan);
            Assert.Greater(boxes.Count, 0);
            for (int i = 0; i < boxes.Count; i++)
            {
                bool parallel = false;
                for (int k = 0; k < edgeYaws.Count && !parallel; k++)
                    parallel = Mathf.Abs(Mathf.Sin(boxes[i].Yaw - edgeYaws[k])) < 1e-3f;
                Assert.IsTrue(parallel, "盒 " + i + " yaw=" + boxes[i].Yaw + " 不平行于任何轮廓边");
            }
        }

        /// <summary>
        /// ⑤同一面墙上不许叠两层（重复发墙 / 门洞两侧的分段互相重叠都会在这里暴露）。
        /// 互相垂直的两根墙在角部必然共占 body²/4 × ceilH 的方块——这是"每段一个整段盒"的公式本身
        /// 带来的对接重叠，不是重复发墙，所以平行墙体做严格重叠检查；垂直/斜交的只在
        /// "重叠区域不含任何轮廓顶点"（即不是角部对接）时判失败。
        /// </summary>
        [Test]
        public void Boxes_NeverStackTwoLayersOnTheSameWallLine()
        {
            Fixture f = Build();
            List<BoxSpec> boxes = Collect(f.Plan);
            Assert.Greater(boxes.Count, 15);

            for (int i = 0; i < boxes.Count; i++)
            {
                for (int j = i + 1; j < boxes.Count; j++)
                {
                    BoxSpec a = boxes[i], b = boxes[j];

                    // 完全重合 = 同一条边被发了两次。
                    bool coincident = Mathf.Abs(a.Center.x - b.Center.x) < 0.01f
                        && Mathf.Abs(a.Center.z - b.Center.z) < 0.01f
                        && Mathf.Abs(a.Center.y - b.Center.y) < 0.01f
                        && Mathf.Abs(a.Size.x - b.Size.x) < 0.01f
                        && Mathf.Abs(a.Size.z - b.Size.z) < 0.01f
                        && Parallel(a, b);
                    Assert.IsFalse(coincident, "盒 " + i + " 与 " + j + " 完全重合：同一条墙发了两次");

                    if (!Parallel(a, b)) continue;
                    if (LineDistance(a, b) > 0.02f) continue;

                    float a0, a1, b0, b1;
                    SpanOn(a, Dir(a), out a0, out a1);
                    SpanOn(b, Dir(a), out b0, out b1);
                    float overlap = Mathf.Min(a1, b1) - Mathf.Max(a0, b0);
                    Assert.LessOrEqual(overlap, 1e-3f,
                        "同一面墙（线距 " + LineDistance(a, b) + "）上叠了两段墙：overlap=" + overlap);
                }
            }

            // 非平行盒：只有在轮廓顶点处对接才允许相交。
            for (int i = 0; i < boxes.Count; i++)
            {
                for (int j = i + 1; j < boxes.Count; j++)
                {
                    if (Parallel(boxes[i], boxes[j])) continue;
                    if (!Overlap3D(boxes[i], boxes[j])) continue;

                    bool atVertex = false;
                    for (int r = 0; r < f.Rings.Count && !atVertex; r++)
                    {
                        Vector2[] ring = f.Rings[r];
                        for (int k = 0; k < ring.Length && !atVertex; k++)
                        {
                            atVertex = FootprintContains(boxes[i], ring[k], 0.01f)
                                    && FootprintContains(boxes[j], ring[k], 0.01f);
                        }
                    }
                    Assert.IsTrue(atVertex, "盒 " + i + " 与 " + j + " 在非角部处相交（两层墙互相穿过）");
                }
            }
        }

        /// <summary>⑥空 plan / 单房间 plan 不抛异常（单房间走 Rect 兜底，没有 Outline）。</summary>
        [Test]
        public void DegeneratePlans_DoNotThrow()
        {
            List<BoxSpec> boxes = new List<BoxSpec>();
            Assert.DoesNotThrow(delegate { PolyWallBuilder.Collect(null, boxes); });
            Assert.AreEqual(0, boxes.Count);

            FloorPlan empty = new FloorPlan();
            empty.Spec = FloorSpec.Default(1);
            empty.Bounds = new RectF(0f, 0f, 40f, 30f);
            Assert.DoesNotThrow(delegate { PolyWallBuilder.Collect(empty, boxes); });
            Assert.AreEqual(0, boxes.Count, "空 plan 不该发墙");
            Assert.AreEqual(0, PolyWallBuilder.LastEdges);
            Assert.AreEqual(0, PolyWallBuilder.LastDoors);
            Assert.AreEqual(0, PolyWallBuilder.LastSkips);

            FloorPlan single = SingleRoomPlan(20f, 14f, 12f, 8f);
            Assert.DoesNotThrow(delegate { PolyWallBuilder.Collect(single, boxes); });
            Assert.AreEqual(4, boxes.Count, "单个矩形房应有 4 段墙（Outline 为 null 时退回 Rect）");

            // 带缺口的 FloorEnvelope 轮廓（真实外廓路径）也不许炸。
            FloorPlan notched = SingleRoomPlan(20f, 14f, 12f, 8f);
            notched.Envelope = FloorEnvelope.Build(60f, 40f, new System.Random(3), new List<RectF>());
            List<BoxSpec> notchedBoxes = new List<BoxSpec>();
            Assert.DoesNotThrow(delegate { PolyWallBuilder.Collect(notched, notchedBoxes); });
        }

        // ------------------------------------------------------------------- 4e-3 契约

        /// <summary>⑦两间房共用一条边、但两条边错开 0.2 m → 只发一片墙（旧实现会发两片平行墙 + 黑缝）。</summary>
        [Test]
        public void OffsetSharedEdge_MergesIntoASingleWall()
        {
            FloorPlan plan = OffsetSharedPlan();
            List<BoxSpec> boxes = Collect(plan);

            Vector2 lineA = new Vector2(10f, 10.1f);
            Vector2 lineB = new Vector2(30f, 10.1f);
            List<BoxSpec> merged = OnLine(boxes, lineA, lineB, true);
            Assert.AreEqual(1, merged.Count, "0.2 m 错位的共用边应该只发一片墙，实际 " + merged.Count);
            Assert.AreEqual(20f, merged[0].Size.x, 0.05f, "合并后的墙应覆盖整条 20 m 边");
            Assert.AreEqual(Body, merged[0].Size.z, 0.02f, "墙厚应是 WallBodyThickness");
            Assert.AreEqual(10.1f, merged[0].Center.z, 0.02f, "合并后的墙线应落在两侧轮廓的中线 z = 10.1");

            int parallelNearby = 0;
            for (int i = 0; i < boxes.Count; i++)
            {
                if (!IsFullHeight(boxes[i])) continue;
                if (boxes[i].Center.z > 9.5f && boxes[i].Center.z < 10.7f) parallelNearby++;
            }
            Assert.AreEqual(1, parallelNearby, "错位边不该再各发一片平行墙，实际 " + parallelNearby + " 片");

            Assert.AreEqual(7, boxes.Count, "两间房 8 条边、合并 1 对，应恰好 7 段墙，实际 " + boxes.Count);
        }

        /// <summary>⑧同一面墙上两扇门 → 一次切完：三段墙，门与门之间只剩一段，两个门楣。</summary>
        [Test]
        public void TwoDoorsOnOneWall_LeaveASingleMiddleWall()
        {
            FloorPlan plan = SingleRoomPlan(10f, 10f, 20f, 10f);
            Room room = plan.Rooms[0];
            room.ExtraDoors = new List<Door>();
            room.ExtraDoors.Add(new Door { Center = new Vector2(13f, 20f), Width = 1.4f });
            room.ExtraDoors.Add(new Door { Center = new Vector2(17f, 20f), Width = 1.4f });
            plan.Rooms[0] = room;

            List<BoxSpec> boxes = Collect(plan);
            Vector2 a = new Vector2(10f, 20f);
            Vector2 b = new Vector2(30f, 20f);

            List<BoxSpec> segments = OnLine(boxes, a, b, true);
            Assert.AreEqual(3, segments.Count, "两个门洞把 20 m 墙切成 3 段，实际 " + segments.Count);

            BoxSpec middle = segments[0];
            for (int i = 1; i < segments.Count; i++)
                if (Mathf.Abs(segments[i].Center.x - 15f) < Mathf.Abs(middle.Center.x - 15f)) middle = segments[i];
            Assert.AreEqual(15f, middle.Center.x, 0.02f, "两洞之间那段墙的中心应在 x = 15");
            Assert.AreEqual(2.6f, middle.Size.x, 0.02f, "两洞之间那段墙应长 2.6 m（3.7 → 6.3）");

            int lintels = 0;
            List<BoxSpec> all = OnLine(boxes, a, b, false);
            for (int i = 0; i < all.Count; i++) if (IsLintel(all[i])) lintels++;
            Assert.AreEqual(2, lintels, "两个门洞各一块门楣，不许叠发");
            Assert.AreEqual(2, PolyWallBuilder.LastDoors, "切出的门洞数应为 2");
        }

        /// <summary>⑨贴着楼梯的房间：楼梯占掉的那一段墙不发（楼梯自己会发壳）。</summary>
        [Test]
        public void StairwellIsKeptClearOfWalls()
        {
            FloorPlan plan = SingleRoomPlan(10f, 10f, 20f, 10f);
            plan.Stairs.Add(new RectF(15f, 18f, 8f, 4f));    // 15..23 × 18..22，跨过北墙 z = 20

            List<BoxSpec> boxes = Collect(plan);
            Vector2 a = new Vector2(10f, 20f);
            Vector2 b = new Vector2(30f, 20f);

            List<BoxSpec> segments = OnLine(boxes, a, b, true);
            Assert.AreEqual(2, segments.Count, "楼梯把北墙切成 2 段，实际 " + segments.Count);

            float total = 0f;
            for (int i = 0; i < segments.Count; i++)
            {
                total += segments[i].Size.x;
                Assert.IsFalse(segments[i].Center.x > 15.05f && segments[i].Center.x < 22.95f,
                    "楼梯范围内不该有墙，实际在 x = " + segments[i].Center.x);
            }
            Assert.AreEqual(12f, total, 0.05f, "北墙剩下 5 + 7 = 12 m");

            for (int i = 0; i < boxes.Count; i++)
            {
                if (!IsFullHeight(boxes[i])) continue;
                bool inside = boxes[i].Center.x > 15.05f && boxes[i].Center.x < 22.95f
                    && boxes[i].Center.z > 18.05f && boxes[i].Center.z < 21.95f;
                Assert.IsFalse(inside, "楼梯柜里有墙盒：(" + boxes[i].Center.x + ", " + boxes[i].Center.z + ")");
            }
        }

        /// <summary>⑩合并后墙总长度 ≤ 合并前（既不许重复发，也不许被拉长）。</summary>
        [Test]
        public void MergedWallLength_NeverGrows()
        {
            // 0.2 m 错位的一对共用边：合并前 2 × 20 m，合并后必须只有 20 m。
            List<BoxSpec> offsetBoxes = Collect(OffsetSharedPlan());
            Vector2 lineA = new Vector2(10f, 10.1f);
            Vector2 lineB = new Vector2(30f, 10.1f);
            List<BoxSpec> merged = OnLine(offsetBoxes, lineA, lineB, true);
            float mergedLength = 0f;
            for (int i = 0; i < merged.Count; i++) mergedLength += merged[i].Size.x;
            Assert.AreEqual(20f, mergedLength, 0.05f, "合并后墙长应是 20 m，不该变成 40 m");

            // 完整平面：发出来的整高墙总长不许超过唯一轮廓边的长度和。
            Fixture f = Build();
            List<BoxSpec> boxes = Collect(f.Plan);
            float emitted = 0f;
            for (int i = 0; i < boxes.Count; i++) if (IsFullHeight(boxes[i])) emitted += boxes[i].Size.x;
            float available = UniqueEdgeLength(f.Rings);
            Assert.LessOrEqual(emitted, available + 0.01f,
                "墙总长 " + emitted + " 超过唯一轮廓边长和 " + available);
        }

        /// <summary>⑪门楣数量 = 门洞数量（一面墙多个门也只每洞一块，不在同一洞口叠发）。</summary>
        [Test]
        public void OneLintelPerOpening()
        {
            Fixture f = Build();
            List<BoxSpec> boxes = Collect(f.Plan);

            int lintels = 0;
            for (int i = 0; i < boxes.Count; i++) if (IsLintel(boxes[i])) lintels++;
            Assert.AreEqual(PolyWallBuilder.LastDoors, lintels, "门楣数必须等于门洞数");
            Assert.AreEqual(2, lintels, "合成平面只有两扇门，实际门楣 " + lintels);
        }

        // ------------------------------------------------------------- 变换 sanity

        /// <summary>
        /// ⑫轴对齐单房间：墙盒中心必须压在对应的边上（这条最能抓位置漂移 —— 参考系算错时会整体平移），
        /// 盒长等于边长，四个角都在"边线 ± body/2"这条带子里、切向不越过两端太多。
        /// </summary>
        [Test]
        public void AxisAlignedRoom_WallBoxesSitExactlyOnTheEdges()
        {
            FloorPlan plan = SingleRoomPlan(20f, 14f, 12f, 8f);
            List<BoxSpec> boxes = Collect(plan);
            Vector2[] edges = { new Vector2(20f, 14f), new Vector2(32f, 14f), new Vector2(32f, 22f), new Vector2(20f, 22f) };

            Assert.AreEqual(4, boxes.Count, "四边房应发 4 片墙，实际 " + boxes.Count);

            for (int e = 0; e < edges.Length; e++)
            {
                Vector2 a = edges[e];
                Vector2 b = edges[(e + 1) % edges.Length];
                float edgeLength = (b - a).magnitude;

                int found = 0;
                for (int i = 0; i < boxes.Count; i++)
                {
                    BoxSpec box = boxes[i];
                    if (PerpDistance(a, b, Center2D(box)) > 0.02f) continue;
                    if (!ProjectionOnSpan(box, a, b)) continue;
                    found++;

                    Assert.AreEqual(edgeLength, box.Size.x, 0.02f, "第 " + e + " 条边上的墙盒长度应等于边长");
                    Assert.AreEqual(CeilH, box.Size.y, 0.02f);
                    Assert.AreEqual(Body, box.Size.z, 0.02f);

                    // 四个角：到边线的法向距离必须正好是墙厚的一半（不许漂），切向不越界超过半厚。
                    Vector2 dir = Dir(box);
                    Vector2 perp = Perp(box);
                    float half = box.Size.x * 0.5f;
                    for (int c = 0; c < 4; c++)
                    {
                        Vector2 corner = Center2D(box)
                            + dir * (c < 2 ? half : -half)
                            + perp * (c % 2 == 0 ? Body * 0.5f : -Body * 0.5f);
                        Assert.AreEqual(Body * 0.5f, PerpDistance(a, b, corner), 0.02f,
                            "盒角点到第 " + e + " 条边线的距离应恰为 body/2（墙盒厚度压在边线上）");
                        float s = Along(a, b, corner);
                        Assert.Greater(s, -Body * 0.5f - 0.05f, "盒角点不该越过边起点 " + (Body * 0.5f));
                        Assert.Less(s, edgeLength + Body * 0.5f + 0.05f, "盒角点不该越过边终点");
                    }
                }
                Assert.AreEqual(1, found, "第 " + e + " 条边上应恰好一片墙盒，实际 " + found);
            }
        }

        /// <summary>
        /// ⑬45° 房间 + 一扇门：墙盒跟着斜边转（yaw 平行、中心压在斜边线上、长度不超边），
        /// 洞口把一条边切成两段、上面一块门楣 ⇒ 4 边 5 段 + 1 门楣 = 6 盒。
        /// </summary>
        [Test]
        public void RotatedRoom_WallBoxesFollowTheOutline()
        {
            FloorPlan plan = new FloorPlan();
            plan.Spec = FloorSpec.Default(8);
            plan.Bounds = new RectF(0f, 0f, 60f, 40f);
            plan.Envelope = RectEnvelope(60f, 40f);

            Vector2[] ring = PolyGeom.OrientedRectPoly(new Vector2(30f, 20f), new Vector2(1f, 1f), 20f, 12f);
            Room room = new Room();
            room.Rect = PolyGeom.BoundsOf(ring);
            room.Outline = ring;
            Vector2 doorCenter = (ring[0] + ring[1]) * 0.5f;
            room.HasDoor = true;
            room.Door = new Door { Center = doorCenter, Width = 1.4f };
            plan.Rooms.Add(room);

            List<BoxSpec> boxes = Collect(plan);

            int segments = 0, lintels = 0;
            for (int i = 0; i < boxes.Count; i++)
            {
                if (IsLintel(boxes[i])) lintels++;
                else if (IsFullHeight(boxes[i])) segments++;
            }
            Assert.AreEqual(5, segments, "4 条边 + 1 个门洞 = 5 段整高墙，实际 " + segments);
            Assert.AreEqual(1, lintels, "1 个门洞 = 1 块门楣，实际 " + lintels);
            Assert.AreEqual(6, boxes.Count, "4 边 5 段 + 1 门楣 = 6 盒，实际 " + boxes.Count);

            for (int i = 0; i < boxes.Count; i++)
            {
                BoxSpec box = boxes[i];
                Vector2 center = Center2D(box);

                // 找它所属的轮廓边（法向距离最近的那条），再把几何全部对齐到这条边上核。
                int best = -1;
                float bestDistance = float.MaxValue;
                for (int e = 0; e < ring.Length; e++)
                {
                    float d = PerpDistance(ring[e], ring[(e + 1) % ring.Length], center);
                    if (d < bestDistance) { bestDistance = d; best = e; }
                }
                Vector2 a = ring[best];
                Vector2 b = ring[(best + 1) % ring.Length];
                float edgeLength = (b - a).magnitude;

                Assert.LessOrEqual(bestDistance, 0.02f, "盒中心偏离轮廓边 " + bestDistance + " m（参考系/位置错了）");
                Assert.LessOrEqual(box.Size.x, edgeLength + 0.01f, "墙盒长度不许超过边长");

                float sin = Mathf.Abs(Mathf.Sin(box.Yaw - Mathf.Atan2(-(b.y - a.y), b.x - a.x)));
                Assert.Less(sin, 1e-3f, "墙盒 yaw 必须与所属边平行");

                if (IsLintel(box))
                {
                    Assert.AreEqual(1.4f, box.Size.x, 0.05f, "门楣宽应等于门洞宽");
                    Assert.AreEqual(CeilH - DoorH, box.Size.y, 0.02f);
                }
                else
                {
                    // 45° 斜墙的角点：法向仍应恰为 body/2，切向不越界。
                    float s = Along(a, b, center);
                    Assert.Greater(s, 0.3f, "整高墙段不该退化成零长");
                    Assert.Less(s, edgeLength - 0.3f + 1e-3f, "整高墙段中心应落在边内");
                    Assert.AreEqual(Body * 0.5f, PerpDistance(a, b, center + Perp(box) * (Body * 0.5f)), 0.02f,
                        "斜墙墙盒厚度应压在边线两侧各 body/2");
                }
            }
        }
        /// <summary>
        /// ⑭ 近共线（差 0.4°）且法向错开 0.2 m 的共享边：方向硬分桶（0.5°）会把它拆到相邻桶、
        /// 发成两片几乎重合的墙；按容差贪心聚类只能出一片。这是 0.5° 分桶时代的双墙复现。
        /// </summary>
        [Test]
        public void NearCollinearSharedEdge_MergesIntoASingleWall()
        {
            FloorPlan plan = new FloorPlan();
            plan.Spec = FloorSpec.Default(9);
            plan.Bounds = new RectF(0f, 0f, 60f, 40f);
            plan.Envelope = RectEnvelope(60f, 40f);

            // 下面一间轴对齐矩形房：上沿 z = 20，x 从 10 到 30（方向角 0°、落在 0 号桶）。
            Room lower = new Room();
            lower.Rect = new RectF(10f, 10f, 20f, 10f);   // 10..30 × 10..20

            // 上面一间：下沿从 (10, 20.2) 到 (30, 20.34)，方向角约 0.4°、法向错开 0.2 m。
            Room upper = new Room();
            upper.Outline = new Vector2[]
            {
                new Vector2(10f, 20.2f),
                new Vector2(30f, 20.34f),
                new Vector2(30f, 30f),
                new Vector2(10f, 30f)
            };
            upper.Rect = PolyGeom.BoundsOf(upper.Outline);

            plan.Rooms.Add(lower);
            plan.Rooms.Add(upper);

            List<BoxSpec> boxes = Collect(plan);

            int segments = 0, onShared = 0;
            float sharedZ = 0f;
            for (int i = 0; i < boxes.Count; i++)
            {
                BoxSpec box = boxes[i];
                if (!IsFullHeight(box)) continue;
                segments++;

                Vector2 center = Center2D(box);
                if (center.x > 11f && center.x < 29f && center.y > 19.8f && center.y < 20.9f)
                {
                    onShared++;
                    sharedZ = center.y;
                }
            }

            Assert.AreEqual(7, segments, "8 条轮廓边并掉共享的一对 = 7 片整高墙，实际 " + segments);
            Assert.AreEqual(1, onShared, "近共线共享边只能出 1 片墙，实际 " + onShared);
            Assert.Greater(sharedZ, 20.05f, "墙线应落在两侧轮廓之间，而不是贴在下沿上");
            Assert.Less(sharedZ, 20.5f, "墙线应落在两侧轮廓之间，而不是贴上沿上");
        }

        /// <summary>⑮ 同一条近共线共享墙上开一扇门：只切一个洞、只发一块门楣（不再两片墙各切一次）。</summary>
        [Test]
        public void NearCollinearSharedDoor_EmitsASingleOpening()
        {
            FloorPlan plan = new FloorPlan();
            plan.Spec = FloorSpec.Default(10);
            plan.Bounds = new RectF(0f, 0f, 60f, 40f);
            plan.Envelope = RectEnvelope(60f, 40f);

            Room lower = new Room();
            lower.Rect = new RectF(10f, 10f, 20f, 10f);
            lower.HasDoor = true;
            lower.Door = new Door { Center = new Vector2(20f, 20f), Width = 1.4f };

            Room upper = new Room();
            upper.Outline = new Vector2[]
            {
                new Vector2(10f, 20.2f),
                new Vector2(30f, 20.34f),
                new Vector2(30f, 30f),
                new Vector2(10f, 30f)
            };
            upper.Rect = PolyGeom.BoundsOf(upper.Outline);

            plan.Rooms.Add(lower);
            plan.Rooms.Add(upper);

            List<BoxSpec> boxes = Collect(plan);

            int segments = 0, lintels = 0, onShared = 0;
            for (int i = 0; i < boxes.Count; i++)
            {
                BoxSpec box = boxes[i];
                Vector2 center = Center2D(box);
                bool nearShared = center.x > 19f && center.x < 21f && center.y > 19.8f && center.y < 20.9f;

                if (IsLintel(box))
                {
                    lintels++;
                    if (nearShared) onShared++;
                }
                else if (IsFullHeight(box))
                {
                    segments++;
                }
            }

            Assert.AreEqual(1, PolyWallBuilder.LastDoors, "整层只该有 1 个门洞，实际 " + PolyWallBuilder.LastDoors);
            Assert.AreEqual(8, segments, "7 片墙被 1 个门洞切成 8 段，实际 " + segments);
            Assert.AreEqual(1, lintels, "1 个门洞 = 1 块门楣（不许两片墙各发一块），实际 " + lintels);
            Assert.AreEqual(1, onShared, "门楣应压在共享墙线上，实际 " + onShared);
        }
    }
}
