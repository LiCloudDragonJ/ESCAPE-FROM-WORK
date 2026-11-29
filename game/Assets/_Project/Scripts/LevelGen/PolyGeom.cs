using System;
using System.Collections.Generic;
using UnityEngine;

namespace EscapeFromWork.LevelGen
{
    /// <summary>
    /// 二维多边形几何原语：面积、包含、裁剪、切分、凸分解、邻接与反推。
    /// 全部是纯函数，单位米、CCW 为正；只用 UnityEngine.Vector2/Mathf，不碰场景与全局状态。
    /// 楼层重构后房间/外廓都是 Vector2[] 轮廓，这里作为唯一的几何口径，避免各处再抄鞋带公式。
    /// </summary>
    public static class PolyGeom
    {
        /// <summary>全库统一的几何容差（米 / 面积）。</summary>
        public const float Eps = 1e-4f;

        /// <summary>一条共线重叠边：Start→End 沿 p 的边走，Normal 由 p 指向 q。</summary>
        public struct SharedEdge { public Vector2 Start, End, Normal; public float Length; }

        /// <summary>有向包围盒：Center + 长边方向 Dir + 长/宽（Length ≥ Width）。</summary>
        public struct OrientedRect { public Vector2 Center, Dir; public float Length, Width; }

        // ------------------------------------------------------------------ 基本

        public static float Area(Vector2[] p)
        {
            return Mathf.Abs(SignedArea(p));
        }

        public static bool IsCcw(Vector2[] p)
        {
            return SignedArea(p) > 0f;
        }

        public static Vector2 Centroid(Vector2[] p)
        {
            if (p == null || p.Length == 0) return Vector2.zero;

            float a = SignedArea(p);
            if (Mathf.Abs(a) < Eps)
            {
                // 退化多边形（共线/重合点）没有有向面积，退回顶点平均
                Vector2 avg = Vector2.zero;
                for (int i = 0; i < p.Length; i++) avg += p[i];
                return avg / p.Length;
            }

            float cx = 0f, cy = 0f;
            for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
            {
                float cr = Cross(p[j], p[i]);
                cx += (p[j].x + p[i].x) * cr;
                cy += (p[j].y + p[i].y) * cr;
            }
            return new Vector2(cx / (6f * a), cy / (6f * a));
        }

        public static bool Contains(Vector2[] p, Vector2 q)
        {
            if (p == null || p.Length < 3) return false;

            // 射线法对边界点会给出不稳定结果，先把“在边上”单独判掉
            if (DistanceToEdge(p, q) < 1e-3f) return true;

            bool inside = false;
            for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
            {
                Vector2 pi = p[i], pj = p[j];
                if ((pi.y > q.y) != (pj.y > q.y))
                {
                    float x = (pj.x - pi.x) * (q.y - pi.y) / (pj.y - pi.y) + pi.x;
                    if (q.x < x) inside = !inside;
                }
            }
            return inside;
        }

        public static Vector2[] RectPoly(RectF r)
        {
            return new[]
            {
                new Vector2(r.X, r.Y),
                new Vector2(r.XMax, r.Y),
                new Vector2(r.XMax, r.YMax),
                new Vector2(r.X, r.YMax),
            };
        }

        public static Vector2[] OrientedRectPoly(Vector2 center, Vector2 dir, float length, float width)
        {
            Vector2 d = dir.sqrMagnitude < Eps * Eps ? Vector2.right : dir.normalized;
            Vector2 n = new Vector2(-d.y, d.x); // 左法线，保证四角是 CCW
            Vector2 hl = d * (length * 0.5f);
            Vector2 hw = n * (width * 0.5f);
            return new[]
            {
                center - hl - hw,
                center + hl - hw,
                center + hl + hw,
                center - hl + hw,
            };
        }

        public static Vector2[] Simplify(Vector2[] p, float tol)
        {
            if (p == null || p.Length == 0) return Array.Empty<Vector2>();
            Vector2[] original = (Vector2[])p.Clone();
            if (p.Length < 3) return original;

            // 1) 去相邻重合点（含首尾）
            var list = new List<Vector2>(p.Length);
            for (int i = 0; i < p.Length; i++) AddPoint(list, p[i], tol);
            while (list.Count > 1 && Near(list[0], list[list.Count - 1], tol)) list.RemoveAt(list.Count - 1);
            if (list.Count < 3) return original;

            // 2) 反复去共线点：删点可能让相邻点变成新的共线点，所以从删点处回退重查
            bool changed = true;
            while (changed && list.Count >= 3)
            {
                changed = false;
                for (int i = 0; i < list.Count && list.Count >= 3; )
                {
                    Vector2 prev = list[(i - 1 + list.Count) % list.Count];
                    Vector2 next = list[(i + 1) % list.Count];
                    if (PerpDistanceToLine(prev, next, list[i]) < tol)
                    {
                        list.RemoveAt(i);
                        changed = true;
                        if (i > 0) i--;
                    }
                    else
                    {
                        i++;
                    }
                }
            }

            return list.Count < 3 ? original : list.ToArray();
        }

        public static RectF BoundsOf(Vector2[] p)
        {
            if (p == null || p.Length == 0) return new RectF(0f, 0f, 0f, 0f);

            float minX = p[0].x, maxX = p[0].x, minY = p[0].y, maxY = p[0].y;
            for (int i = 1; i < p.Length; i++)
            {
                if (p[i].x < minX) minX = p[i].x;
                if (p[i].x > maxX) maxX = p[i].x;
                if (p[i].y < minY) minY = p[i].y;
                if (p[i].y > maxY) maxY = p[i].y;
            }
            return new RectF(minX, minY, maxX - minX, maxY - minY);
        }

        // ------------------------------------------------------------- 裁剪 / 切分

        public static Vector2[] ClipHalfPlane(Vector2[] subject, Vector2 a, Vector2 b)
        {
            if (subject == null || subject.Length == 0) return Array.Empty<Vector2>();

            Vector2 ab = b - a;
            if (ab.sqrMagnitude < Eps * Eps)
            {
                // a==b 时左侧没有定义，视为不裁剪（返回副本，保持纯函数不被调用方改到）
                return (Vector2[])subject.Clone();
            }

            var output = new List<Vector2>(subject.Length + 2);
            int n = subject.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 s = subject[i];
                Vector2 e = subject[(i + 1) % n];
                float ds = Cross(ab, s - a);
                float de = Cross(ab, e - a);
                bool sIn = ds >= -Eps;
                bool eIn = de >= -Eps;

                if (sIn && eIn)
                {
                    AddPoint(output, e, Eps);
                }
                else if (sIn && !eIn)
                {
                    AddPoint(output, IntersectSegmentLine(s, e, ds, de), Eps);
                }
                else if (!sIn && eIn)
                {
                    AddPoint(output, IntersectSegmentLine(s, e, ds, de), Eps);
                    AddPoint(output, e, Eps);
                }
            }

            if (output.Count > 1 && Near(output[0], output[output.Count - 1], Eps))
                output.RemoveAt(output.Count - 1);

            return output.Count == 0 ? Array.Empty<Vector2>() : output.ToArray();
        }

        public static Vector2[] ClipConvex(Vector2[] subject, Vector2[] convexClip)
        {
            if (subject == null || subject.Length == 0) return Array.Empty<Vector2>();
            if (convexClip == null || convexClip.Length < 3) return Array.Empty<Vector2>();

            Vector2[] clip = convexClip;
            if (SignedArea(clip) < 0f)
            {
                // 容忍 CW 输入：统一成 CCW 才能用“左侧”语义
                clip = (Vector2[])clip.Clone();
                Array.Reverse(clip);
            }

            Vector2[] cur = subject;
            for (int i = 0; i < clip.Length; i++)
            {
                cur = ClipHalfPlane(cur, clip[i], clip[(i + 1) % clip.Length]);
                if (cur.Length == 0) return Array.Empty<Vector2>();
            }
            return cur;
        }

        public static Vector2[] IntersectConvex(Vector2[] a, Vector2[] b)
        {
            return ClipConvex(a, b);
        }

        public static (Vector2[] left, Vector2[] right) SplitByLine(Vector2[] p, Vector2 o, Vector2 dir)
        {
            if (p == null || p.Length == 0)
                return (Array.Empty<Vector2>(), Array.Empty<Vector2>());

            if (dir.sqrMagnitude < Eps * Eps)
            {
                // 退化方向没有左右之分：整体当左侧，右侧为空
                return ((Vector2[])p.Clone(), Array.Empty<Vector2>());
            }

            // 左 = o→o+dir 的左侧；右 = 反向边的左侧
            Vector2[] left = ClipHalfPlane(p, o, o + dir);
            Vector2[] right = ClipHalfPlane(p, o, o - dir);
            return (left, right);
        }

        public static List<Vector2[]> ConvexDecompose(Vector2[] p)
        {
            var pieces = new List<Vector2[]>();
            if (p == null || p.Length < 3) return pieces;

            Vector2[] poly = p;
            if (SignedArea(p) < 0f)
            {
                // 后续耳切按 CCW 判凹点，先统一绕向
                poly = (Vector2[])p.Clone();
                Array.Reverse(poly);
            }

            var clean = new List<Vector2>(poly.Length);
            for (int i = 0; i < poly.Length; i++) AddPoint(clean, poly[i], Eps);
            while (clean.Count > 1 && Near(clean[0], clean[clean.Count - 1], Eps))
                clean.RemoveAt(clean.Count - 1);
            if (clean.Count < 3) return pieces;

            List<Vector2[]> tris = Triangulate(clean);
            if (tris.Count == 0) return pieces;

            // Hertel–Mehlhorn：贪心合并仍有公共边的两块，合并后必须还是凸的
            pieces = tris;
            bool mergedAny = true;
            while (mergedAny)
            {
                mergedAny = false;
                for (int i = 0; i < pieces.Count && !mergedAny; i++)
                {
                    for (int j = i + 1; j < pieces.Count; j++)
                    {
                        Vector2[] merged = TryMerge(pieces[i], pieces[j]);
                        if (merged == null) continue;
                        pieces[i] = merged;
                        pieces.RemoveAt(j);
                        mergedAny = true;
                        break;
                    }
                }
            }
            return pieces;
        }

        // ------------------------------------------------------------------ 邻接

        public static bool ColinearOverlap(
            Vector2 a1, Vector2 a2, Vector2 b1, Vector2 b2,
            float tol, out Vector2 s, out Vector2 e)
        {
            s = default;
            e = default;

            Vector2 da = a2 - a1;
            if (da.sqrMagnitude < Eps * Eps) return false;
            Vector2 db = b2 - b1;
            if (db.sqrMagnitude < Eps * Eps) return false;

            Vector2 ua = da / da.magnitude;
            Vector2 ub = db / db.magnitude;
            if (Mathf.Abs(Cross(ua, ub)) > 1e-3f) return false; // 先判方向平行

            // 两端点都在 a1a2 的容差带里，才算共线
            if (PerpDistanceToLine(a1, a2, b1) > tol) return false;
            if (PerpDistanceToLine(a1, a2, b2) > tol) return false;

            float la = da.magnitude;
            float t0 = Vector2.Dot(b1 - a1, ua);
            float t1 = Vector2.Dot(b2 - a1, ua);
            float lo = Mathf.Max(Mathf.Min(t0, t1), 0f);
            float hi = Mathf.Min(Mathf.Max(t0, t1), la);
            if (hi - lo <= tol) return false; // 重叠长度必须大于容差

            s = a1 + ua * lo;
            e = a1 + ua * hi;
            return true;
        }

        public static SharedEdge? FindSharedEdge(Vector2[] p, Vector2[] q, float tol = 0.05f, float minLen = 1.0f)
        {
            if (p == null || q == null || p.Length < 3 || q.Length < 3) return null;

            float bestLen = 0f;
            Vector2 bestStart = default, bestEnd = default;
            for (int i = 0; i < p.Length; i++)
            {
                Vector2 a1 = p[i], a2 = p[(i + 1) % p.Length];
                for (int j = 0; j < q.Length; j++)
                {
                    Vector2 b1 = q[j], b2 = q[(j + 1) % q.Length];
                    Vector2 s, e;
                    if (!ColinearOverlap(a1, a2, b1, b2, tol, out s, out e)) continue;
                    float len = Vector2.Distance(s, e);
                    if (len > bestLen)
                    {
                        bestLen = len;
                        bestStart = s;
                        bestEnd = e;
                    }
                }
            }
            if (bestLen < minLen) return null;

            Vector2 dir = (bestEnd - bestStart).normalized;
            Vector2 mid = (bestStart + bestEnd) * 0.5f;
            Vector2 normal = new Vector2(-dir.y, dir.x); // 先取共享边的左垂线
            Vector2 probe = mid + normal * 0.01f;
            if (!Contains(q, probe))
            {
                // probe 落在 p 一侧 → 法线朝反方向才是 q
                normal = -normal;
            }
            else if (Contains(p, probe))
            {
                // 两侧探针都在内部（面重叠/贴合），用质心方向判歧义
                float dot = Vector2.Dot(normal, Centroid(q) - Centroid(p));
                if (dot < 0f) normal = -normal;
            }

            return new SharedEdge
            {
                Start = bestStart,
                End = bestEnd,
                Normal = normal,
                Length = bestLen,
            };
        }

        // ------------------------------------------------------------------ 反推

        public static OrientedRect FitOrientedRect(Vector2[] p)
        {
            if (p == null || p.Length == 0)
                return new OrientedRect { Center = Vector2.zero, Dir = Vector2.right, Length = 0f, Width = 0f };

            List<Vector2> hull = ConvexHull(p);
            if (hull.Count < 3)
            {
                // 共线/单点：没有“边方向”可枚举，沿主方向量一次包围盒即可
                return DegenerateRect(hull.Count > 0 ? hull : new List<Vector2>(p), PrincipalDirection(p));
            }

            float bestArea = float.PositiveInfinity;
            Vector2 bestCenter = Vector2.zero;
            Vector2 bestDir = Vector2.right;
            float bestLength = 0f, bestWidth = 0f;

            // 最小面积外接矩形必有一条边与凸包某条边共线：枚举边方向 + 投影，
            // 和旋转卡壳等价，但不用维护卡壳指针，浮点上更稳。
            for (int i = 0; i < hull.Count; i++)
            {
                Vector2 edge = hull[(i + 1) % hull.Count] - hull[i];
                if (edge.sqrMagnitude < Eps * Eps) continue;
                Vector2 u = edge.normalized;
                Vector2 v = new Vector2(-u.y, u.x); // 与 u 正交

                float minU = float.PositiveInfinity, maxU = float.NegativeInfinity;
                float minV = float.PositiveInfinity, maxV = float.NegativeInfinity;
                for (int k = 0; k < hull.Count; k++)
                {
                    float pu = Vector2.Dot(hull[k], u);
                    float pv = Vector2.Dot(hull[k], v);
                    if (pu < minU) minU = pu;
                    if (pu > maxU) maxU = pu;
                    if (pv < minV) minV = pv;
                    if (pv > maxV) maxV = pv;
                }

                float lu = maxU - minU;
                float lv = maxV - minV;
                float area = lu * lv;
                if (area >= bestArea) continue;

                bestArea = area;
                bestCenter = u * ((minU + maxU) * 0.5f) + v * ((minV + maxV) * 0.5f);
                if (lu >= lv)
                {
                    bestDir = u;
                    bestLength = lu;
                    bestWidth = lv;
                }
                else
                {
                    bestDir = v;
                    bestLength = lv;
                    bestWidth = lu;
                }
            }

            return new OrientedRect
            {
                Center = bestCenter,
                Dir = CanonicalDir(bestDir),
                Length = bestLength,
                Width = bestWidth,
            };
        }

        public static Vector2 PrincipalDirection(Vector2[] p)
        {
            if (p == null || p.Length < 2) return Vector2.right;

            Vector2 mean = Vector2.zero;
            for (int i = 0; i < p.Length; i++) mean += p[i];
            mean /= p.Length;

            float cxx = 0f, cxy = 0f, cyy = 0f;
            for (int i = 0; i < p.Length; i++)
            {
                Vector2 d = p[i] - mean;
                cxx += d.x * d.x;
                cxy += d.x * d.y;
                cyy += d.y * d.y;
            }
            cxx /= p.Length;
            cxy /= p.Length;
            cyy /= p.Length;

            if (cxx + cyy < Eps * Eps) return Vector2.right; // 所有点重合

            float trace = cxx + cyy;
            float disc = Mathf.Sqrt(Mathf.Max(0f, (cxx - cyy) * (cxx - cyy) + 4f * cxy * cxy));
            float lambda = 0.5f * (trace + disc);

            Vector2 v;
            if (Mathf.Abs(cxy) > 1e-8f)
            {
                // (lambda - cyy, cxy) 是最大特征值的特征向量
                v = new Vector2(lambda - cyy, cxy);
            }
            else
            {
                // 协方差已对角化：直接取方差大的坐标轴
                v = cxx >= cyy ? Vector2.right : Vector2.up;
            }
            return CanonicalDir(v);
        }

        /// <summary>
        /// 最大内切圆（近似）：在最小外接矩形的坐标系里按 samples×samples 网格采样，
        /// 取"落在轮廓内、离边最远"的样本点作为圆心，radius = 该点到边的距离。
        /// 采样点用 FitOrientedRect 的坐标系而不是世界 bbox，同一形状被旋转过也得到同样的结果。
        /// 空/退化轮廓返回 false、radius = 0。
        /// </summary>
        public static bool InscribedCircle(Vector2[] outline, int samples, out Vector2 center, out float radius)
        {
            center = Vector2.zero;
            radius = 0f;
            if (outline == null || outline.Length < 3) return false;
            // samples 保留在签名里给调用方传"精度档"，实现已改成精确二分，不再用采样网格：
            // 采样会随外接矩形朝向抖动（同一间房在局部系/世界系能差 0.2m），阈值判定跟着抖。
            if (samples < 2) samples = 2;
            RectF b = BoundsOf(outline);
            if (b.W <= 1e-4f || b.H <= 1e-4f) return false;
            OrientedRect fit = FitOrientedRect(outline);
            float hi = Mathf.Max(fit.Length, fit.Width) * 0.5f;
            if (hi <= 1e-4f) return false;

            bool ccw = IsCcw(outline);
            Vector2[] poly = new Vector2[outline.Length];
            for (int i = 0; i < outline.Length; i++)
                poly[i] = ccw ? outline[i] : outline[outline.Length - 1 - i];

            float lo = 0f;
            Vector2[] bestPoly = poly;
            for (int it = 0; it < 40 && hi - lo > 5e-3f; it++)
            {
                float mid = (lo + hi) * 0.5f;
                Vector2[] shrunk = OffsetInward(poly, mid);
                if (shrunk != null && shrunk.Length >= 3 && Area(shrunk) > 1e-4f)
                {
                    lo = mid;
                    bestPoly = shrunk;
                }
                else
                {
                    hi = mid;
                }
            }
            if (lo <= 1e-4f) return false;
            radius = lo;
            center = Centroid(bestPoly);
            return true;
        }

        /// <summary>凸多边形各边内缩 d（CCW 输入），退化时返回 null。</summary>
        static Vector2[] OffsetInward(Vector2[] poly, float d)
        {
            Vector2[] cur = poly;
            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % poly.Length];
                Vector2 e = b - a;
                float len = e.magnitude;
                if (len < Eps) continue;
                Vector2 n = new Vector2(-e.y, e.x) / len;
                cur = ClipHalfPlane(cur, a + n * d, b + n * d);
                if (cur == null || cur.Length < 3) return null;
            }
            return cur;
        }

        /// <summary>
        /// 内切宽度（最大内切圆直径）：斜切出来的楔形房，外接矩形长宽比可能很大，
        /// 但内切宽度够就还是能住人。空/退化轮廓返回 0。
        /// </summary>
        public static float InscribedWidth(Vector2[] outline, int samples = 16)
        {
            Vector2 center;
            float radius;
            return InscribedCircle(outline, samples, out center, out radius) ? radius * 2f : 0f;
        }

        public static float DistanceToEdge(Vector2[] p, Vector2 q)
        {
            if (p == null || p.Length == 0) return float.PositiveInfinity;
            if (p.Length == 1) return Vector2.Distance(p[0], q);

            float best = float.PositiveInfinity;
            for (int i = 0; i < p.Length; i++)
            {
                float d = DistancePointSegment(q, p[i], p[(i + 1) % p.Length]);
                if (d < best) best = d;
            }
            return best;
        }

        // -------------------------------------------------------------- 内部工具

        static float Cross(Vector2 a, Vector2 b)
        {
            return a.x * b.y - a.y * b.x;
        }

        static float SignedArea(Vector2[] p)
        {
            if (p == null || p.Length < 3) return 0f;
            float sum = 0f;
            for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
                sum += Cross(p[j], p[i]);
            return sum * 0.5f;
        }

        static bool Near(Vector2 a, Vector2 b, float tol)
        {
            float sqr = (a - b).sqrMagnitude;
            // tol 可能为 0（要求严格去重），此时至少清掉完全重合的点
            return sqr < tol * tol || sqr < 1e-12f;
        }

        static void AddPoint(List<Vector2> list, Vector2 p, float tol)
        {
            if (list.Count > 0 && Near(list[list.Count - 1], p, tol)) return;
            list.Add(p);
        }

        static Vector2 IntersectSegmentLine(Vector2 s, Vector2 e, float ds, float de)
        {
            float denom = ds - de;
            if (Mathf.Abs(denom) < 1e-12f) return s;
            return s + (e - s) * (ds / denom);
        }

        static float PerpDistanceToLine(Vector2 a, Vector2 b, Vector2 p)
        {
            Vector2 ab = b - a;
            float len = ab.magnitude;
            if (len < Eps) return Vector2.Distance(a, p);
            return Mathf.Abs(Cross(ab, p - a)) / len;
        }

        static float DistancePointSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float len2 = ab.sqrMagnitude;
            if (len2 < Eps * Eps) return Vector2.Distance(p, a);
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>方向规范化：x 明显为正才保留，否则翻面；x≈0 时 y≥0。让“长边方向”唯一。</summary>
        static Vector2 CanonicalDir(Vector2 d)
        {
            if (d.sqrMagnitude < Eps * Eps) return Vector2.right;
            d = d.normalized;
            if (d.x > Eps) return d;
            if (d.x < -Eps) return -d;
            return d.y >= 0f ? d : -d;
        }

        /// <summary>Andrew 单调链，返回 CCW 凸包；共线点会被剔除。</summary>
        static List<Vector2> ConvexHull(Vector2[] pts)
        {
            var sorted = new List<Vector2>(pts);
            sorted.Sort(delegate (Vector2 a, Vector2 b)
            {
                if (a.x != b.x) return a.x.CompareTo(b.x);
                return a.y.CompareTo(b.y);
            });

            var unique = new List<Vector2>(sorted.Count);
            for (int i = 0; i < sorted.Count; i++)
                if (unique.Count == 0 || !Near(unique[unique.Count - 1], sorted[i], Eps))
                    unique.Add(sorted[i]);
            if (unique.Count < 3) return unique;

            var lower = new List<Vector2>();
            for (int i = 0; i < unique.Count; i++)
            {
                Vector2 q = unique[i];
                while (lower.Count >= 2 &&
                       Cross(lower[lower.Count - 1] - lower[lower.Count - 2], q - lower[lower.Count - 1]) <= Eps)
                    lower.RemoveAt(lower.Count - 1);
                lower.Add(q);
            }

            var upper = new List<Vector2>();
            for (int i = unique.Count - 1; i >= 0; i--)
            {
                Vector2 q = unique[i];
                while (upper.Count >= 2 &&
                       Cross(upper[upper.Count - 1] - upper[upper.Count - 2], q - upper[upper.Count - 1]) <= Eps)
                    upper.RemoveAt(upper.Count - 1);
                upper.Add(q);
            }

            lower.RemoveAt(lower.Count - 1);
            upper.RemoveAt(upper.Count - 1);
            lower.AddRange(upper);
            return lower;
        }

        static OrientedRect DegenerateRect(List<Vector2> pts, Vector2 dir)
        {
            Vector2 u = CanonicalDir(dir);
            Vector2 v = new Vector2(-u.y, u.x);
            float minU = float.PositiveInfinity, maxU = float.NegativeInfinity;
            float minV = float.PositiveInfinity, maxV = float.NegativeInfinity;
            for (int i = 0; i < pts.Count; i++)
            {
                float pu = Vector2.Dot(pts[i], u);
                float pv = Vector2.Dot(pts[i], v);
                if (pu < minU) minU = pu;
                if (pu > maxU) maxU = pu;
                if (pv < minV) minV = pv;
                if (pv > maxV) maxV = pv;
            }
            if (pts.Count == 0)
                return new OrientedRect { Center = Vector2.zero, Dir = u, Length = 0f, Width = 0f };

            float lu = maxU - minU;
            float lv = maxV - minV;
            Vector2 center = u * ((minU + maxU) * 0.5f) + v * ((minV + maxV) * 0.5f);
            if (lu >= lv)
                return new OrientedRect { Center = center, Dir = u, Length = lu, Width = lv };
            return new OrientedRect { Center = center, Dir = v, Length = lv, Width = lu };
        }

        // ------------------------------------------------------------ 凸分解工具

        /// <summary>耳切三角化。输入 CCW 简单多边形；一边剪耳一边剔除共线点。</summary>
        static List<Vector2[]> Triangulate(List<Vector2> poly)
        {
            var tris = new List<Vector2[]>(Mathf.Max(0, poly.Count - 2));
            var v = new List<Vector2>(poly);
            int guard = v.Count * v.Count + 32;

            while (v.Count > 3 && guard-- > 0)
            {
                bool clipped = false;
                for (int i = 0; i < v.Count; i++)
                {
                    int n = v.Count;
                    int prev = (i - 1 + n) % n;
                    int next = (i + 1) % n;
                    Vector2 a = v[prev], b = v[i], c = v[next];
                    float cross = Cross(b - a, c - b);

                    if (PerpDistanceToLine(a, c, b) <= Eps)
                    {
                        // 共线点不构成面积，直接删；删完面积不变
                        v.RemoveAt(i);
                        clipped = true;
                        break;
                    }
                    if (cross < 0f) continue; // 凹点不能当耳

                    bool blocked = false;
                    for (int k = 0; k < n; k++)
                    {
                        if (k == prev || k == i || k == next) continue;
                        if (PointInTriangle(a, b, c, v[k])) { blocked = true; break; }
                    }
                    if (blocked) continue;

                    tris.Add(new[] { a, b, c });
                    v.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (!clipped) break; // 数值退化或非简单多边形：下面保底扇出
            }

            if (v.Count >= 3)
            {
                for (int i = 1; i < v.Count - 1; i++)
                {
                    float cross = Cross(v[i] - v[0], v[i + 1] - v[0]);
                    if (Mathf.Abs(cross) > Eps)
                        tris.Add(new[] { v[0], v[i], v[i + 1] });
                }
            }
            return tris;
        }

        /// <summary>
        /// 内部或贴边都算阻挡。贴边必须算：否则斜边会恰好穿过某个已有顶点，
        /// 剪完留下自交的退化多边形（L 形的对角线就正好过内凹角）。
        /// </summary>
        static bool PointInTriangle(Vector2 a, Vector2 b, Vector2 c, Vector2 p)
        {
            return Cross(b - a, p - a) >= -Eps
                && Cross(c - b, p - b) >= -Eps
                && Cross(a - c, p - c) >= -Eps;
        }

        /// <summary>两块沿一条反向边拼接；只有拼出来仍是 CCW 凸多边形才接受，否则返回 null。</summary>
        static Vector2[] TryMerge(Vector2[] a, Vector2[] b)
        {
            int n = a.Length, m = b.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 a0 = a[i], a1 = a[(i + 1) % n];
                for (int j = 0; j < m; j++)
                {
                    Vector2 b0 = b[j], b1 = b[(j + 1) % m];
                    // a0→a1 与 b0→b1 方向相反，才是同一条公共边
                    if (!Near(a0, b1, Eps) || !Near(a1, b0, Eps)) continue;

                    var merged = new List<Vector2>(n + m - 2);
                    for (int k = 1; k <= n; k++) AddPoint(merged, a[(i + k) % n], Eps);
                    for (int k = 1; k < m; k++) AddPoint(merged, b[(j + k) % m], Eps);

                    if (merged.Count < 3) continue;
                    if (SignedArea(merged.ToArray()) < 0f) merged.Reverse();
                    if (!IsConvexCcw(merged)) continue;
                    return merged.ToArray();
                }
            }
            return null;
        }

        static bool IsConvexCcw(List<Vector2> v)
        {
            int n = v.Count;
            if (n < 3) return false;
            if (SignedArea(v.ToArray()) <= Eps) return false;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = v[(i - 1 + n) % n], b = v[i], c = v[(i + 1) % n];
                if (Cross(b - a, c - b) < -Eps) return false;
            }
            return true;
        }
    }
}
