using System;
using System.Collections.Generic;
using EscapeFromWork.LevelGen;
using NUnit.Framework;
using UnityEngine;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// WP1 多边形几何原语：面积/包含/裁剪/切分/凸分解/邻接/反推。
    /// 全部用固定输入（不碰 UnityEngine.Random），CCW 为正向约定。
    /// </summary>
    public class PolyGeomTests
    {
        const float Deg14 = 14f * Mathf.Deg2Rad;

        static Vector2[] Rect(float x, float y, float w, float h)
        {
            return PolyGeom.RectPoly(new RectF(x, y, w, h));
        }

        static Vector2 Rotated14(Vector2 v)
        {
            float c = Mathf.Cos(Deg14), s = Mathf.Sin(Deg14);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        static float Cross(Vector2 a, Vector2 b)
        {
            return a.x * b.y - a.y * b.x;
        }

        static bool IsConvexCcw(Vector2[] p)
        {
            if (p == null || p.Length < 3) return false;
            if (!PolyGeom.IsCcw(p)) return false;
            for (int i = 0; i < p.Length; i++)
            {
                Vector2 a = p[(i - 1 + p.Length) % p.Length];
                Vector2 b = p[i];
                Vector2 c = p[(i + 1) % p.Length];
                // 允许共线点（叉积为 0），只要没有反号就是凸的
                if (Cross(b - a, c - b) < -1e-3f) return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ 面积

        [Test]
        public void Area_RectAndTriangle()
        {
            Assert.That(PolyGeom.Area(Rect(0f, 0f, 4f, 3f)), Is.EqualTo(12f).Within(1e-3f));
            Assert.That(PolyGeom.Area(Rect(-2f, 5f, 4f, 3f)), Is.EqualTo(12f).Within(1e-3f));

            Vector2[] tri = { new Vector2(0f, 0f), new Vector2(4f, 0f), new Vector2(0f, 3f) };
            Assert.That(PolyGeom.Area(tri), Is.EqualTo(6f).Within(1e-3f));

            // 绝对面积：反向绕序仍是正数
            Array.Reverse(tri);
            Assert.That(PolyGeom.Area(tri), Is.EqualTo(6f).Within(1e-3f));
        }

        [Test]
        public void Area_Degenerate_IsZero()
        {
            Assert.That(PolyGeom.Area(null), Is.EqualTo(0f));
            Assert.That(PolyGeom.Area(Array.Empty<Vector2>()), Is.EqualTo(0f));
            Assert.That(PolyGeom.Area(new[] { new Vector2(1f, 2f) }), Is.EqualTo(0f));
            Assert.That(PolyGeom.Area(new[] { new Vector2(0f, 0f), new Vector2(5f, 0f) }), Is.EqualTo(0f));
        }

        [Test]
        public void IsCcw_PositiveAndNegativeWinding()
        {
            Vector2[] ccw = Rect(0f, 0f, 4f, 3f);
            Assert.That(PolyGeom.IsCcw(ccw), Is.True);

            Vector2[] cw = (Vector2[])ccw.Clone();
            Array.Reverse(cw);
            Assert.That(PolyGeom.IsCcw(cw), Is.False);
        }

        [Test]
        public void Centroid_AreaWeighted_Rect()
        {
            Vector2 c = PolyGeom.Centroid(Rect(10f, 20f, 10f, 6f));
            Assert.That(c.x, Is.EqualTo(15f).Within(1e-3f));
            Assert.That(c.y, Is.EqualTo(23f).Within(1e-3f));
        }

        // ------------------------------------------------------------- 包含 / 矩形

        [Test]
        public void Contains_InsideOutsideAndEdge()
        {
            Vector2[] sq = Rect(0f, 0f, 10f, 10f);
            Assert.That(PolyGeom.Contains(sq, new Vector2(5f, 5f)), Is.True);
            Assert.That(PolyGeom.Contains(sq, new Vector2(-0.5f, 5f)), Is.False);
            Assert.That(PolyGeom.Contains(sq, new Vector2(10.5f, 5f)), Is.False);
            // 边上/角点按包含处理
            Assert.That(PolyGeom.Contains(sq, new Vector2(0f, 5f)), Is.True);
            Assert.That(PolyGeom.Contains(sq, new Vector2(10f, 10f)), Is.True);
        }

        [Test]
        public void RectPoly_AreaAndCcw()
        {
            RectF r = new RectF(2f, 3f, 7f, 4f);
            Vector2[] p = PolyGeom.RectPoly(r);
            Assert.That(p.Length, Is.EqualTo(4));
            Assert.That(PolyGeom.Area(p), Is.EqualTo(28f).Within(1e-3f));
            Assert.That(PolyGeom.IsCcw(p), Is.True);
            Assert.That(PolyGeom.Contains(p, r.Center), Is.True);
        }

        [Test]
        public void OrientedRectPoly_FitOrientedRect_RoundTrip()
        {
            Vector2 center = new Vector2(10f, -4f);
            Vector2 dir = new Vector2(Mathf.Cos(Deg14), Mathf.Sin(Deg14));
            Vector2[] poly = PolyGeom.OrientedRectPoly(center, dir, 40f, 16f);

            Assert.That(PolyGeom.IsCcw(poly), Is.True);
            Assert.That(PolyGeom.Area(poly), Is.EqualTo(640f).Within(1e-3f));

            PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(poly);
            Assert.That(fit.Center.x, Is.EqualTo(center.x).Within(1e-3f));
            Assert.That(fit.Center.y, Is.EqualTo(center.y).Within(1e-3f));
            Assert.That(fit.Length, Is.EqualTo(40f).Within(1e-3f));
            Assert.That(fit.Width, Is.EqualTo(16f).Within(1e-3f));
            // Dir 沿长边；叉积/点积一起判，避免 180° 的符号歧义
            Assert.That(Vector2.Dot(fit.Dir, dir), Is.EqualTo(1f).Within(1e-4f));
        }

        [Test]
        public void FitOrientedRect_WiderThanTall_StillLengthAlongLongAxis()
        {
            Vector2 dir = new Vector2(Mathf.Cos(Deg14), Mathf.Sin(Deg14));
            Vector2[] poly = PolyGeom.OrientedRectPoly(Vector2.zero, dir, 50f, 10f);
            PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(poly);
            Assert.That(fit.Length, Is.EqualTo(50f).Within(1e-3f));
            Assert.That(fit.Width, Is.EqualTo(10f).Within(1e-3f));
            Assert.That(Vector2.Dot(fit.Dir, dir), Is.EqualTo(1f).Within(1e-4f));
        }

        // ------------------------------------------------------------- 内切圆

        [Test]
        public void InscribedCircle_Square_IsHalfSideFromEdge()
        {
            Vector2 center;
            float radius;
            Vector2[] square = Rect(0f, 0f, 20f, 20f);
            Assert.That(PolyGeom.InscribedCircle(square, 32, out center, out radius), Is.True);
            // 20x20 正方形：最大内切圆半径 10，圆心在中心（采样误差 1 个网格 ≈ 0.6m）
            Assert.That(radius, Is.EqualTo(10f).Within(1f));
            Assert.That(center.x, Is.EqualTo(10f).Within(1f));
            Assert.That(center.y, Is.EqualTo(10f).Within(1f));
            Assert.That(PolyGeom.InscribedWidth(square, 32), Is.EqualTo(2f * radius).Within(1e-3f));
        }

        [Test]
        public void InscribedCircle_LShape_IsBoundedByShortLeg()
        {
            // L 形：20x20 的大正方形挖掉右上 12x12，最宽处是左下 20x8 与 8x20 的两条腿
            Vector2[] l = PolyGeom.Simplify(new[]
            {
                new Vector2(0f, 0f), new Vector2(20f, 0f), new Vector2(20f, 8f),
                new Vector2(8f, 8f), new Vector2(8f, 20f), new Vector2(0f, 20f),
            }, 1e-3f);
            Assert.That(PolyGeom.IsCcw(l), Is.True);

            Vector2 center;
            float radius;
            Assert.That(PolyGeom.InscribedCircle(l, 32, out center, out radius), Is.True);
            // 拐角内侧的 8x8 小方块：半径上限 4，圆心应落在 (4,4) 附近
            Assert.That(radius, Is.EqualTo(4f).Within(0.8f));
            Assert.That(center.x, Is.EqualTo(4f).Within(1f));
            Assert.That(center.y, Is.EqualTo(4f).Within(1f));
        }

        [Test]
        public void InscribedCircle_ThinTriangle_CenterNearWideEnd()
        {
            // 细长三角形：底边在 x=0（长 6），顶点在 (60, 0) → 圆心应靠近 x=0 的宽端
            Vector2[] tri = new[]
            {
                new Vector2(0f, -3f), new Vector2(60f, 0f), new Vector2(0f, 3f),
            };
            Assert.That(PolyGeom.IsCcw(tri), Is.True);

            Vector2 center;
            float radius;
            Assert.That(PolyGeom.InscribedCircle(tri, 32, out center, out radius), Is.True);
            Assert.That(radius, Is.GreaterThan(1f));
            // 60x6 的三角形，内切圆贴着底边，圆心 x 最多到 3 左右；绝不能跑到尖的那头
            Assert.That(center.x, Is.LessThan(6f));
        }

        // ------------------------------------------------------------- 裁剪 / 切分

        [Test]
        public void ClipHalfPlane_DiagonalThroughCenter_HalvesArea()
        {
            Vector2[] sq = Rect(0f, 0f, 10f, 10f);
            Vector2[] half = PolyGeom.ClipHalfPlane(sq, new Vector2(5f, 5f), new Vector2(15f, 15f));
            Assert.That(PolyGeom.Area(half), Is.EqualTo(50f).Within(1e-2f));
            // 保留的是 a→b 左侧：y >= x 的三角区
            Assert.That(PolyGeom.Contains(half, new Vector2(1f, 8f)), Is.True);
            Assert.That(PolyGeom.Contains(half, new Vector2(8f, 1f)), Is.False);
        }

        [Test]
        public void ClipHalfPlane_FullyOutside_Empty()
        {
            Vector2[] sq = Rect(0f, 0f, 10f, 10f);
            // a→b 朝上时左侧是 x < -5，整块矩形在右边
            Vector2[] clipped = PolyGeom.ClipHalfPlane(sq, new Vector2(-5f, 0f), new Vector2(-5f, 10f));
            Assert.That(clipped.Length, Is.EqualTo(0));
        }

        [Test]
        public void ClipConvex_OverlappingRects_IntersectionArea()
        {
            Vector2[] a = Rect(0f, 0f, 10f, 10f);
            Vector2[] b = Rect(5f, 5f, 10f, 10f);
            Vector2[] inter = PolyGeom.ClipConvex(a, b);
            Assert.That(PolyGeom.Area(inter), Is.EqualTo(25f).Within(1e-3f));
            Assert.That(PolyGeom.Contains(inter, new Vector2(7.5f, 7.5f)), Is.True);
            Assert.That(PolyGeom.Contains(inter, new Vector2(2f, 2f)), Is.False);

            // IntersectConvex 就是 ClipConvex(a,b)
            Assert.That(PolyGeom.Area(PolyGeom.IntersectConvex(a, b)), Is.EqualTo(25f).Within(1e-3f));
        }

        [Test]
        public void SplitByLine_LeftPlusRight_EqualsOriginalArea()
        {
            Vector2[] sq = Rect(0f, 0f, 10f, 10f);
            (Vector2[] left, Vector2[] right) = PolyGeom.SplitByLine(sq, new Vector2(5f, 5f), new Vector2(1f, 1f));

            Assert.That(PolyGeom.Area(left), Is.EqualTo(50f).Within(1e-2f));
            Assert.That(PolyGeom.Area(right), Is.EqualTo(50f).Within(1e-2f));
            Assert.That(PolyGeom.Area(left) + PolyGeom.Area(right),
                Is.EqualTo(PolyGeom.Area(sq)).Within(1e-3f));
            Assert.That(PolyGeom.Contains(left, new Vector2(1f, 8f)), Is.True);
            Assert.That(PolyGeom.Contains(right, new Vector2(8f, 1f)), Is.True);
        }

        // ------------------------------------------------------------- 凸分解

        [Test]
        public void ConvexDecompose_LShape_ConvexCcwPieces_AreaPreserved()
        {
            Vector2[] l =
            {
                new Vector2(0f, 0f), new Vector2(4f, 0f), new Vector2(4f, 2f),
                new Vector2(2f, 2f), new Vector2(2f, 4f), new Vector2(0f, 4f),
            };
            List<Vector2[]> pieces = PolyGeom.ConvexDecompose(l);

            Assert.That(pieces.Count, Is.GreaterThanOrEqualTo(2));
            float sum = 0f;
            for (int i = 0; i < pieces.Count; i++)
            {
                Assert.That(IsConvexCcw(pieces[i]), Is.True, "第 " + i + " 块不是 CCW 凸多边形");
                sum += PolyGeom.Area(pieces[i]);
            }
            Assert.That(sum, Is.EqualTo(PolyGeom.Area(l)).Within(1e-2f));
            Assert.That(sum, Is.EqualTo(12f).Within(1e-2f));
        }

        [Test]
        public void ConvexDecompose_CwInput_StillWorks()
        {
            Vector2[] l =
            {
                new Vector2(0f, 0f), new Vector2(4f, 0f), new Vector2(4f, 2f),
                new Vector2(2f, 2f), new Vector2(2f, 4f), new Vector2(0f, 4f),
            };
            Array.Reverse(l); // 顺时针输入，内部应先反转
            List<Vector2[]> pieces = PolyGeom.ConvexDecompose(l);
            Assert.That(pieces.Count, Is.GreaterThanOrEqualTo(2));

            float sum = 0f;
            for (int i = 0; i < pieces.Count; i++)
            {
                Assert.That(IsConvexCcw(pieces[i]), Is.True);
                sum += PolyGeom.Area(pieces[i]);
            }
            Assert.That(sum, Is.EqualTo(12f).Within(1e-2f));
        }

        // ------------------------------------------------------------- 邻接

        [Test]
        public void ColinearOverlap_FourCases()
        {
            Vector2 s, e;
            Vector2 a1 = new Vector2(0f, 0f), a2 = new Vector2(10f, 0f);

            // 正向重叠
            Assert.That(PolyGeom.ColinearOverlap(a1, a2, new Vector2(4f, 0f), new Vector2(14f, 0f),
                0.01f, out s, out e), Is.True);
            Assert.That(Vector2.Distance(s, new Vector2(4f, 0f)), Is.LessThan(1e-3f));
            Assert.That(Vector2.Distance(e, new Vector2(10f, 0f)), Is.LessThan(1e-3f));

            // 反向重叠：s,e 仍沿 a1→a2 排序
            Assert.That(PolyGeom.ColinearOverlap(a1, a2, new Vector2(14f, 0f), new Vector2(4f, 0f),
                0.01f, out s, out e), Is.True);
            Assert.That(Vector2.Distance(s, new Vector2(4f, 0f)), Is.LessThan(1e-3f));
            Assert.That(Vector2.Distance(e, new Vector2(10f, 0f)), Is.LessThan(1e-3f));

            // 平行但偏移
            Assert.That(PolyGeom.ColinearOverlap(a1, a2, new Vector2(4f, 1f), new Vector2(14f, 1f),
                0.01f, out s, out e), Is.False);

            // 不重叠
            Assert.That(PolyGeom.ColinearOverlap(a1, a2, new Vector2(11f, 0f), new Vector2(14f, 0f),
                0.01f, out s, out e), Is.False);
        }

        [Test]
        public void FindSharedEdge_AdjacentRects_NormalPointsToQ()
        {
            Vector2[] p = Rect(0f, 0f, 10f, 10f);
            Vector2[] q = Rect(10f, 0f, 10f, 10f);

            PolyGeom.SharedEdge? maybe = PolyGeom.FindSharedEdge(p, q);
            Assert.That(maybe.HasValue, Is.True);
            PolyGeom.SharedEdge edge = maybe.Value;

            Assert.That(edge.Length, Is.EqualTo(10f).Within(1e-2f));
            Assert.That(Vector2.Dot(edge.Normal, Vector2.right), Is.EqualTo(1f).Within(1e-3f));
            Assert.That(edge.Start.x, Is.EqualTo(10f).Within(1e-3f));
            Assert.That(edge.End.x, Is.EqualTo(10f).Within(1e-3f));

            // 法线确实指向 q 的内部
            Vector2 mid = (edge.Start + edge.End) * 0.5f;
            Assert.That(PolyGeom.Contains(q, mid + edge.Normal * 0.1f), Is.True);
            Assert.That(PolyGeom.Contains(p, mid + edge.Normal * 0.1f), Is.False);
        }

        [Test]
        public void FindSharedEdge_NotAdjacent_ReturnsNull()
        {
            Vector2[] p = Rect(0f, 0f, 10f, 10f);
            Assert.That(PolyGeom.FindSharedEdge(p, Rect(30f, 0f, 10f, 10f)).HasValue, Is.False);
            Assert.That(PolyGeom.FindSharedEdge(p, Rect(0f, 25f, 10f, 10f)).HasValue, Is.False);
        }

        [Test]
        public void FindSharedEdge_PartialOverlap_LengthIsOverlap()
        {
            // q 沿 x=10 只覆盖 y∈[2,8]，共享长度 6
            Vector2[] p = Rect(0f, 0f, 10f, 10f);
            Vector2[] q =
            {
                new Vector2(10f, 2f), new Vector2(20f, 2f),
                new Vector2(20f, 8f), new Vector2(10f, 8f),
            };
            PolyGeom.SharedEdge? maybe = PolyGeom.FindSharedEdge(p, q, 0.05f, 1f);
            Assert.That(maybe.HasValue, Is.True);
            Assert.That(maybe.Value.Length, Is.EqualTo(6f).Within(1e-2f));
        }

        // ------------------------------------------------------------- 反推

        [Test]
        public void PrincipalDirection_RotatedRect_AngleMatchesLongAxis()
        {
            Vector2 dir = new Vector2(Mathf.Cos(Deg14), Mathf.Sin(Deg14));
            Vector2[] poly = PolyGeom.OrientedRectPoly(new Vector2(3f, 7f), dir, 40f, 16f);

            Vector2 pd = PolyGeom.PrincipalDirection(poly);
            Assert.That(pd.magnitude, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(Mathf.Abs(Vector2.Angle(pd, dir)), Is.LessThan(1f));
        }

        [Test]
        public void PrincipalDirection_Degenerate_ReturnsRight()
        {
            Assert.That(PolyGeom.PrincipalDirection(Array.Empty<Vector2>()), Is.EqualTo(Vector2.right));
            Vector2[] same = { new Vector2(2f, 2f), new Vector2(2f, 2f), new Vector2(2f, 2f) };
            Assert.That(PolyGeom.PrincipalDirection(same), Is.EqualTo(Vector2.right));
        }

        [Test]
        public void Simplify_RemovesCollinearVertex()
        {
            Vector2[] p =
            {
                new Vector2(0f, 0f), new Vector2(5f, 0f), new Vector2(10f, 0f),
                new Vector2(10f, 10f), new Vector2(0f, 10f),
            };
            Vector2[] s = PolyGeom.Simplify(p, 0.01f);
            Assert.That(s.Length, Is.EqualTo(4));
            Assert.That(PolyGeom.Area(s), Is.EqualTo(100f).Within(1e-3f));
            Assert.That(PolyGeom.Contains(s, new Vector2(5f, 0f)), Is.True); // 边还在
        }

        [Test]
        public void Simplify_RemovesMidpointsOnRotatedEdges()
        {
            Vector2 dir = new Vector2(Mathf.Cos(Deg14), Mathf.Sin(Deg14));
            Vector2[] corners = PolyGeom.OrientedRectPoly(Vector2.zero, dir, 40f, 16f);
            var withMids = new List<Vector2>();
            for (int i = 0; i < corners.Length; i++)
            {
                withMids.Add(corners[i]);
                withMids.Add((corners[i] + corners[(i + 1) % corners.Length]) * 0.5f);
            }
            Vector2[] s = PolyGeom.Simplify(withMids.ToArray(), 1e-3f);
            Assert.That(s.Length, Is.EqualTo(4));
            Assert.That(PolyGeom.Area(s), Is.EqualTo(640f).Within(1e-2f));
        }

        [Test]
        public void DistanceToEdge_InsideBoundaryAndOutside()
        {
            Vector2[] sq = Rect(0f, 0f, 10f, 10f);
            Assert.That(PolyGeom.DistanceToEdge(sq, new Vector2(5f, 5f)), Is.EqualTo(5f).Within(1e-3f));
            Assert.That(PolyGeom.DistanceToEdge(sq, new Vector2(0f, 5f)), Is.EqualTo(0f).Within(1e-3f));
            Assert.That(PolyGeom.DistanceToEdge(sq, new Vector2(13f, 5f)), Is.EqualTo(3f).Within(1e-3f));
        }

        [Test]
        public void BoundsOf_ReturnsAabb()
        {
            Vector2[] p =
            {
                new Vector2(-2f, 3f), new Vector2(7f, -5f),
                new Vector2(4f, 9f), new Vector2(0f, 0f),
            };
            RectF b = PolyGeom.BoundsOf(p);
            Assert.That(b.X, Is.EqualTo(-2f).Within(1e-4f));
            Assert.That(b.Y, Is.EqualTo(-5f).Within(1e-4f));
            Assert.That(b.W, Is.EqualTo(9f).Within(1e-4f));
            Assert.That(b.H, Is.EqualTo(14f).Within(1e-4f));
            Assert.That(b.XMax, Is.EqualTo(7f).Within(1e-4f));
            Assert.That(b.YMax, Is.EqualTo(9f).Within(1e-4f));
        }
    }
}
