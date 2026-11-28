using System.Collections.Generic;
using UnityEngine;

namespace EscapeFromWork.LevelGen
{
    /// <summary>
    /// WP4c：多边形平面的门策略（纯新增，开关关闭；4d 才按 <see cref="FloorSpec.ZoneDriven"/> 分流）。
    ///
    /// 与旧 <see cref="RoomDoorPolicy"/> 的区别：一律按 <c>Outline</c> 求共享边，不认 AABB；
    /// 房间被斜切/楔形也能开门。规则沿用旧策略（角距 [0.15,0.5]∪[0.9,1.2]、同边间距 ≥ w+0.20、
    /// 对面错位 ≥ 1.10、双面门、大厅端部门），只是把切向从 Rect 边换成多边形边的切向坐标 s。
    ///
    /// 只依赖 UnityEngine.Vector2/Mathf 与 <see cref="PolyGeom"/>：不碰场景、不用 UnityEngine.Random、
    /// 不自己造时间种子（System.Random 由调用方传入；门位本身完全由几何决定，rng 当前不消耗）。
    /// </summary>
    public static class PolyDoorPolicy
    {
        /// <summary>只做统计，方便报告/预览日志；不改判定。</summary>
        public class DoorReport
        {
            /// <summary>写进房间的门总数（主门 + ExtraDoors）。</summary>
            public int Doors;
            /// <summary>ExtraDoors 里的门数。</summary>
            public int ExtraDoors;
            /// <summary>房对房门（写进 plan.LoopDoors 且 OtherRoom ≥ 0）数。</summary>
            public int LoopDoors;
            /// <summary>新建的喉道走廊数。</summary>
            public int Throats;
            /// <summary>跳过的 Riser 房数（不进门、不进邻接图、不计无门房统计）。</summary>
            public int RisersSkipped;
            /// <summary>最终仍不足两扇门 / 两个目标 / 两个面的房间下标。</summary>
            public readonly List<int> UnreachableRooms = new List<int>();

            // 以下是给报告用的细分统计（不影响判定）。
            /// <summary>普通房数（不含 Riser）。</summary>
            public int NormalRooms;
            /// <summary>最终 ≥3 扇门的普通房。</summary>
            public int ThreeDoorRooms;
            /// <summary>最终恰好 2 扇门的普通房。</summary>
            public int TwoDoorRooms;
            /// <summary>最终只有 1 扇门的普通房。</summary>
            public int OneDoorRooms;
            /// <summary>门目标直接是走廊的门数。</summary>
            public int DoorToCorridor;
            /// <summary>门目标是"层数 ≤1 的邻房"的门数。</summary>
            public int DoorToLinkedRoom;
            /// <summary>门目标是任意邻房（层数 &gt;1 或不可达）的门数。</summary>
            public int DoorToOtherRoom;
            /// <summary>最终仍是同面双门的房间下标（几何上无第二个面可开门）。</summary>
            public readonly List<int> SameFaceRooms = new List<int>();
            /// <summary>本层喉道预算 = ceil(普通房数 * 15%)。</summary>
            public int ThroatBudget;
        }

        // ---------------------------------------------------------------- 规则常量

        const float MinSharedLength = 0.9f;      // 共线重叠下限（米）
        const float ColinearTol = 0.05f;         // 两端点垂距容差
        const float MinDoorWidth = 0.9f;
        const float MaxDoorWidth = 1.9f;
        const float PreferredWidth = 1.10f;      // 无共享段/喉道端门用默认宽度
        const float WidthShareOfShared = 0.45f;  // w = clamp(shared*0.45, 0.9, 1.9)
        const float CornerNearMin = 0.15f;       // 门边距角点（近角档）
        const float CornerNearMax = 0.50f;
        const float CornerFarMin = 0.90f;        // 门边距角点（远角档）
        const float CornerFarMax = 1.20f;
        const float SameSideGap = 0.20f;         // 同边两门间距 = w + 0.20
        const float MinOppositeStagger = 1.10f;  // 对面两门沿共享轴投影差
        const float DifferentFaceDot = 0.72f;    // |dot(n1,n2)| < 0.72（夹角 >43°）就算不同面
        const float OppositeDot = 0.90f;         // dot(n1,n2) < -0.90 才算"正面相对"（错位规则只约束这种）
        // 放宽后的"贴着的墙"判定（规格 4c 的严格共线只是其中一种特例）。
        const float ParallelCrossTol = 0.02f;    // 夹角 ≤1.1° 视为平行
        const float ParallelGapMax = 0.45f;      // 平行但错开：两线垂距 ≤0.45（一层墙厚）
        const float ParallelOverlapMin = 1.00f;  // 平行错开时沿向重叠下限
        const float CornerJointDistance = 0.30f; // 小角度相接：两线段最近距 ≤0.30
        const float CornerJointOverlapMin = 1.10f;
        const float ThroatExtraWidth = 0.30f;    // 喉道宽 = w + 0.30
        const float ThroatOverlapBudget = 0.5f;  // 喉道压别人 > 0.5㎡ 就放弃该出口
        const float HallEndBand = 1.20f;         // 大厅两扇必须在长边两端各 1.2m 内
        const float BigRoomArea = 400f;
        const float ThreeDoorArea = 100f;
        const float ProbeDistance = 0.10f;       // 外法线探针距离
        const float MaxThroatLength = 24f;
        const float LoopDoorDedupe = 0.25f;
        const float ThroatShareOfNormalRooms = 0.15f; // 喉道预算 = 普通房数 * 15%
        const int CorridorTargetBase = 100000;   // 目标键：走廊
        const int RoomTargetBase = 200000;       // 目标键：房间

        // ---------------------------------------------------------------- 数据类型

        /// <summary>一个候选：房间边 (A→B) 与走廊/房间的共享段。</summary>
        class Candidate
        {
            public int Corridor = -1;
            public int Room = -1;
            public int EdgeIndex;
            public Vector2 A;
            public Vector2 B;
            public Vector2 Tangent;
            public Vector2 Normal;
            public float EdgeLength;
            public float SharedStart;
            public float SharedEnd;
            public float SharedLength;
            public float Width;

            public bool IsCorridor { get { return Corridor >= 0; } }

            public int TargetKey
            {
                get { return IsCorridor ? CorridorTargetBase + Corridor : RoomTargetBase + Room; }
            }
        }

        /// <summary>房间级上下文：一次 SolveRoom 内复用。</summary>
        class RoomCtx
        {
            public int Index;
            public Room Room;
            public Vector2[] Outline;
            public float Area;
            public PolyGeom.OrientedRect Fit;
            public List<Candidate> Candidates = new List<Candidate>();
            public List<Door> Doors = new List<Door>();
            public List<int> UsedTargets = new List<int>();
        }

        // ---------------------------------------------------------------- 入口

        /// <summary>
        /// 给 <paramref name="plan"/> 里的房间开门（只写 Rooms/LoopDoors/Corridors，不碰别的）。
        /// 幂等：进入时清掉所有房间的旧门状态；喉道只补自身缺的门。
        /// </summary>
        public static DoorReport Apply(FloorPlan plan, FloorSpec spec, System.Random rng)
        {
            DoorReport report = new DoorReport();
            if (plan == null || plan.Rooms == null) return report;

            int roomCount = plan.Rooms.Count;
            if (roomCount == 0) return report;

            // 0) 清旧门（4d 切换时可能从旧管线带门进来；重复 Apply 也要稳定）。
            for (int i = 0; i < roomCount; i++)
            {
                Room room = plan.Rooms[i];
                room.HasDoor = false;
                room.Door = default(Door);
                room.ExtraDoors = null;
                room.CorridorIndex = -1;
                room.DoorToCorridor = false;
                plan.Rooms[i] = room;
            }

            // 0.5) 边界走廊（ZoneBoundaries）物理上也是可通行空间：并进 Corridors，
            //      Door.Corridor 才能指向真实下标（按 Outline 引用去重，CaptureZoneDoors 里先 AddRange 过的不重复）。
            for (int b = 0; b < plan.ZoneBoundaries.Count; b++)
            {
                Corridor bc = plan.ZoneBoundaries[b];
                if (bc.Outline == null || bc.Outline.Length < 3) continue;
                if (IsAlreadyInCorridors(plan, bc.Outline)) continue;
                plan.Corridors.Add(bc);
            }

            // 1) 房间邻接图 + 到走廊层数（一次性算好，后面选第二/第三扇门直接用）。
            int[][] adjacency;
            int[] levels = BuildAdjacency(plan, out adjacency);

            // 喉道预算：本层普通房数的 15%（超出说明候选判定仍然太严，不再硬造）。
            int normalRooms = 0;
            for (int i = 0; i < roomCount; i++)
                if (plan.Rooms[i].Type != RoomType.Riser) normalRooms++;
            report.NormalRooms = normalRooms;
            report.ThroatBudget = Mathf.Max(1, Mathf.CeilToInt(normalRooms * ThroatShareOfNormalRooms));

            // 2) 逐房间开门。房对房门由本策略重新推导，先把旧的 LoopDoors 清掉（否则会混进 Generate 阶段的残门）。
            plan.LoopDoors.Clear();
            List<Door> loopDoors = new List<Door>();
            for (int i = 0; i < roomCount; i++)
            {
                SolveRoom(plan, i, levels, adjacency, report, loopDoors);
            }

            // 3) 房对房门进 plan.LoopDoors（按门心 0.25m 去重，重复 Apply 不翻倍）。
            for (int i = 0; i < loopDoors.Count; i++)
            {
                Door d = loopDoors[i];
                if (HasDoorNear(plan.LoopDoors, d.Center)) continue;
                plan.LoopDoors.Add(d);
                report.LoopDoors++;
            }

            return report;
        }

        // ---------------------------------------------------------------- 邻接图

        /// <summary>
        /// 房间邻接图（只收非 Riser）+ 每间房"到走廊的层数"：
        /// 0 = 本房与某条走廊共享 ≥0.9m；其余按房邻接 BFS；不可达 = int.MaxValue。
        /// </summary>
        static int[] BuildAdjacency(FloorPlan plan, out int[][] adjacency)
        {
            int n = plan.Rooms.Count;
            adjacency = new int[n][];
            List<int>[] lists = new List<int>[n];
            for (int i = 0; i < n; i++) lists[i] = new List<int>();

            bool[] corridorFacing = new bool[n];
            for (int i = 0; i < n; i++)
            {
                Room room = plan.Rooms[i];
                if (room.Type == RoomType.Riser || room.Outline == null || room.Outline.Length < 3) continue;

                for (int c = 0; c < plan.Corridors.Count; c++)
                {
                    Corridor cor = plan.Corridors[c];
                    if (cor.Outline == null || cor.Outline.Length < 3) continue;
                    if (PolyGeom.FindSharedEdge(room.Outline, cor.Outline, ParallelGapMax, MinSharedLength).HasValue)
                    {
                        corridorFacing[i] = true;
                        break;
                    }
                }

                for (int j = 0; j < i; j++)
                {
                    Room other = plan.Rooms[j];
                    if (other.Type == RoomType.Riser || other.Outline == null || other.Outline.Length < 3) continue;
                    if (!PolyGeom.FindSharedEdge(room.Outline, other.Outline, ParallelGapMax, MinSharedLength).HasValue)
                        continue;
                    lists[i].Add(j);
                    lists[j].Add(i);
                }
            }

            adjacency = new int[n][];
            for (int i = 0; i < n; i++) adjacency[i] = lists[i].ToArray();

            int[] levels = new int[n];
            for (int i = 0; i < n; i++) levels[i] = int.MaxValue;

            Queue<int> queue = new Queue<int>();
            for (int i = 0; i < n; i++)
            {
                if (!corridorFacing[i]) continue;
                levels[i] = 0;
                queue.Enqueue(i);
            }
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                int next = levels[cur] + 1;
                for (int k = 0; k < adjacency[cur].Length; k++)
                {
                    int nb = adjacency[cur][k];
                    if (levels[nb] <= next) continue;
                    levels[nb] = next;
                    queue.Enqueue(nb);
                }
            }
            return levels;
        }

        // ---------------------------------------------------------------- 单房间求解

        static void SolveRoom(FloorPlan plan, int roomIndex, int[] levels, int[][] adjacency,
            DoorReport report, List<Door> loopDoors)
        {
            RoomCtx ctx = new RoomCtx();
            ctx.Index = roomIndex;
            ctx.Room = plan.Rooms[roomIndex];
            ctx.Outline = ctx.Room.Outline;

            if (ctx.Room.Type == RoomType.Riser)
            {
                // Riser：不进门、不进邻接图、不计无门房统计。
                report.RisersSkipped++;
                return;
            }
            if (ctx.Outline == null || ctx.Outline.Length < 3)
            {
                report.UnreachableRooms.Add(roomIndex);
                return;
            }

            ctx.Area = PolyGeom.Area(ctx.Outline);
            ctx.Fit = PolyGeom.FitOrientedRect(ctx.Outline);
            ctx.Candidates = BuildCandidates(plan, roomIndex, ctx.Outline);

            int target = ctx.Area >= ThreeDoorArea ? 3 : 2;
            FillDoors(ctx, levels, target);

            // 大厅端部规则：area > 400 且两条长边都有候选时，两扇门要落在长边两端各 1.2m 内。
            if (ctx.Area > BigRoomArea) EnsureHallEnds(ctx, levels);

            // 不足两扇 / 两个目标 / 两个面 / 一扇门都没通向走廊网络 → 造喉道补。
            int guard = 0;
            while (guard++ < 3)
            {
                bool needDoor = ctx.Doors.Count < 2;
                bool needTarget = CountTargets(ctx.Doors) < 2;
                bool needFace = !HasTwoFaces(ctx.Doors);
                bool needNetwork = !HasNetworkDoor(ctx, levels);
                if (!needDoor && !needTarget && !needFace && !needNetwork) break;
                if (!TryThroat(plan, ctx, needFace && !needDoor, levels, loopDoors, report)) break;
            }

            // 写回。
            WriteBack(plan, ctx, report);

            bool ok = ctx.Doors.Count >= 2 && CountTargets(ctx.Doors) >= 2 && HasTwoFaces(ctx.Doors)
                && HasNetworkDoor(ctx, levels);
            if (!ok) report.UnreachableRooms.Add(roomIndex);
            if (ctx.Doors.Count >= 2 && !HasTwoFaces(ctx.Doors)) report.SameFaceRooms.Add(roomIndex);

            if (ctx.Doors.Count >= 3) report.ThreeDoorRooms++;
            else if (ctx.Doors.Count == 2) report.TwoDoorRooms++;
            else if (ctx.Doors.Count == 1) report.OneDoorRooms++;

            report.Doors += ctx.Doors.Count;
            report.ExtraDoors += Mathf.Max(0, ctx.Doors.Count - 1);
            for (int i = 0; i < ctx.Doors.Count; i++)
            {
                Door d = ctx.Doors[i];
                if (d.Corridor >= 0) report.DoorToCorridor++;
                else if (d.OtherRoom >= 0)
                {
                    if (levels[d.OtherRoom] <= 1) report.DoorToLinkedRoom++;
                    else report.DoorToOtherRoom++;
                }
                if (d.OtherRoom >= 0) loopDoors.Add(d);
            }
        }

        /// <summary>按优先级补门，直到达到目标数或没有可放的候选。</summary>
        static void FillDoors(RoomCtx ctx, int[] levels, int target)
        {
            int guard = 0;
            // 数量与“两个不同面”一起满足才停；但只为补面而加门时只接受真能开出新面的候选 ——
            // 否则单墙/窄楔形房会被无脑塞成一串同面门（法线全落在同一轴上）。
            while (guard++ < 12)
            {
                bool needCount = ctx.Doors.Count < target;
                bool needFace = !HasTwoFaces(ctx.Doors);
                if (!needCount && !needFace) break;

                Candidate best = null;
                Door bestDoor = default(Door);
                float bestScore = float.NegativeInfinity;

                for (int i = 0; i < ctx.Candidates.Count; i++)
                {
                    Candidate cand = ctx.Candidates[i];
                    if (!needCount && !AddsNewFace(ctx, cand.Normal)) continue;
                    if (ctx.UsedTargets.Contains(cand.TargetKey))
                    {
                        // 已经有两个不同出口之后，允许再补一扇"换一面、同一目标"的门：
                        // 有些房间只有一条墙临着两条走廊（或一条墙 + 一个邻房），几何上没有第二个
                        // 不同目标，补一扇不同面的门才不至于变成"单面房"；出口路线本身就已有两条。
                        if (ctx.UsedTargets.Count < 2) continue;
                        if (!AddsNewFace(ctx, cand.Normal)) continue;
                    }
                    Door door;
                    if (!TryPlace(ctx, cand, out door)) continue;
                    float score = Rank(ctx, cand, levels);
                    if (score <= bestScore) continue;
                    // 同分时按"共享段长 → 走廊优先 → 下标小"稳定选，保证确定性。
                    if (Mathf.Abs(score - bestScore) < 1e-4f && best != null) continue;
                    bestScore = score;
                    best = cand;
                    bestDoor = door;
                }

                if (best == null) break;
                ctx.Doors.Add(bestDoor);
                if (!ctx.UsedTargets.Contains(best.TargetKey)) ctx.UsedTargets.Add(best.TargetKey);
            }
        }

        /// <summary>至少一扇门通向“能走到走廊”的空间：走廊门，或层数有限的房间门。</summary>
        static bool HasNetworkDoor(RoomCtx ctx, int[] levels)
        {
            for (int i = 0; i < ctx.Doors.Count; i++)
            {
                Door d = ctx.Doors[i];
                if (d.Corridor >= 0) return true;
                if (d.OtherRoom >= 0 && d.OtherRoom < levels.Length && levels[d.OtherRoom] < int.MaxValue) return true;
            }
            return false;
        }

        /// <summary>这个法线是不是“新的一面”（与某扇已放的门不同面，|dot| &lt; DifferentFaceDot）。</summary>
        static bool AddsNewFace(RoomCtx ctx, Vector2 normal)
        {
            for (int i = 0; i < ctx.Doors.Count; i++)
                if (Mathf.Abs(Vector2.Dot(ctx.Doors[i].Normal, normal)) < DifferentFaceDot) return true;
            return false;
        }

        /// <summary>候选排序分：不同面 &gt; 另一条走廊 &gt; 邻接且层数 ≤1 的房间 &gt; 任意邻接房 &gt; 共享段长。</summary>
        static float Rank(RoomCtx ctx, Candidate cand, int[] levels)
        {
            float score = 0f;

            if (ctx.Doors.Count > 0)
            {
                bool allDifferent = true;
                bool anyDifferent = false;
                for (int i = 0; i < ctx.Doors.Count; i++)
                {
                    float dot = Mathf.Abs(Vector2.Dot(ctx.Doors[i].Normal, cand.Normal));
                    if (dot < DifferentFaceDot) anyDifferent = true;
                    else allDifferent = false;
                }
                if (allDifferent) score += 700f;
                else if (anyDifferent) score += 250f;
            }

            if (cand.IsCorridor) score += 400f;                      // ① 另一条走廊
            else if (levels[cand.Room] == 0) score += 320f;           // ② 直接临走廊的邻房
            else if (levels[cand.Room] <= 2) score += 200f;           // ② 已能通到走廊的邻房
            else score += 60f;                                        // ③ 任意邻房

            score += cand.SharedLength * 8f;

            // 大厅端部：长边上的候选再加一点分，让 FillDoors 先把它挑出来。
            if (ctx.Area > BigRoomArea && IsLongSide(ctx, cand)) score += 60f;
            return score;
        }

        /// <summary>在候选上找一个合规门位；不合规返回 false。</summary>
        static bool TryPlace(RoomCtx ctx, Candidate cand, out Door door)
        {
            door = default(Door);
            float half = cand.Width * 0.5f;
            float lo = cand.SharedStart + half;
            float hi = cand.SharedEnd - half;
            if (hi < lo - 1e-4f) return false;

            float[] lows = { CornerNearMin + half, CornerFarMin + half, cand.EdgeLength - CornerFarMax - half, cand.EdgeLength - CornerNearMax - half };
            float[] highs = { CornerNearMax + half, CornerFarMax + half, cand.EdgeLength - CornerFarMin - half, cand.EdgeLength - CornerNearMin - half };

            bool found = false;
            float bestScore = float.NegativeInfinity;
            float bestS = 0f;

            for (int k = 0; k < lows.Length; k++)
            {
                float l = Mathf.Max(lows[k], lo);
                float h = Mathf.Min(highs[k], hi);
                if (h < l) continue;
                float mid = (l + h) * 0.5f;
                for (int q = 0; q < 3; q++)
                {
                    float s = q == 0 ? l : (q == 1 ? h : mid);
                    if (!PlacementOk(ctx, cand, s)) continue;
                    float score = PlacementScore(ctx, cand, s);
                    if (found && score <= bestScore) continue;
                    found = true;
                    bestScore = score;
                    bestS = s;
                }
            }
            if (!found) return false;

            Vector2 center = cand.A + cand.Tangent * bestS;
            door = MakeDoor(center, cand.Normal, cand.Width,
                cand.IsCorridor ? cand.Corridor : -1,
                cand.IsCorridor ? -1 : cand.Room);
            return true;
        }

        static bool PlacementOk(RoomCtx ctx, Candidate cand, float s)
        {
            float half = cand.Width * 0.5f;
            float nearest = Mathf.Min(s - half, cand.EdgeLength - s - half);
            if (nearest < CornerNearMin - 1e-3f) return false;
            if (nearest > CornerNearMax + 1e-3f && nearest < CornerFarMin - 1e-3f) return false;
            if (nearest > CornerFarMax + 1e-3f) return false;
            if (s - half < cand.SharedStart - 1e-3f) return false;
            if (s + half > cand.SharedEnd + 1e-3f) return false;

            Vector2 center = cand.A + cand.Tangent * s;
            for (int i = 0; i < ctx.Doors.Count; i++)
            {
                Door other = ctx.Doors[i];
                float dot = Vector2.Dot(other.Normal, cand.Normal);
                Vector2 diff = center - other.Center;

                if (dot > 0.99f)
                {
                    // 同一面墙：间距 ≥ 新门宽 + 0.20。
                    float perp = Mathf.Abs(Vector2.Dot(diff, cand.Normal));
                    if (perp > 0.05f) continue;
                    if (Mathf.Abs(Vector2.Dot(diff, cand.Tangent)) < cand.Width + SameSideGap - 1e-3f) return false;
                }
                if (dot < -OppositeDot)
                {
                    // 真正对面：两扇门各自的切向都要错位 ≥1.10（斜墙两面各算一次取小）。
                    if (OppositeStagger(diff, cand.Tangent, other.Normal) < MinOppositeStagger - 1e-3f) return false;
                }
            }
            return true;
        }

        static float PlacementScore(RoomCtx ctx, Candidate cand, float s)
        {
            float half = cand.Width * 0.5f;
            float nearest = Mathf.Min(s - half, cand.EdgeLength - s - half);
            float preferred = nearest < 0.6f ? 0.32f : 1.05f;
            float score = -Mathf.Abs(nearest - preferred) * 20f;

            Vector2 center = cand.A + cand.Tangent * s;
            for (int i = 0; i < ctx.Doors.Count; i++)
            {
                Door other = ctx.Doors[i];
                float dot = Vector2.Dot(other.Normal, cand.Normal);
                Vector2 diff = center - other.Center;
                if (dot < -OppositeDot)
                    score += Mathf.Min(OppositeStagger(diff, cand.Tangent, other.Normal), MinOppositeStagger) * 10f;
                else if (dot > 0.99f)
                    score += Mathf.Min(Mathf.Abs(Vector2.Dot(diff, cand.Tangent)), cand.Width + SameSideGap) * 2f;
            }
            return score;
        }

        /// <summary>大厅端部：长边两端各 1.2m 内至少一扇门，缺哪端补哪端。</summary>
        static void EnsureHallEnds(RoomCtx ctx, int[] levels)
        {
            Vector2 axis = ctx.Fit.Dir.sqrMagnitude > 1e-6f ? ctx.Fit.Dir.normalized : Vector2.right;
            float minProj = float.PositiveInfinity, maxProj = float.NegativeInfinity;
            for (int i = 0; i < ctx.Outline.Length; i++)
            {
                float p = Vector2.Dot(ctx.Outline[i], axis);
                if (p < minProj) minProj = p;
                if (p > maxProj) maxProj = p;
            }
            bool hasMin = false, hasMax = false;
            for (int i = 0; i < ctx.Doors.Count; i++)
            {
                float p = Vector2.Dot(ctx.Doors[i].Center, axis);
                if (p - minProj <= HallEndBand) hasMin = true;
                if (maxProj - p <= HallEndBand) hasMax = true;
            }
            if (hasMin && hasMax) return;

            // 两条长边都有候选时才强制（否则按普通房处理）。
            bool hasLongSide = false;
            for (int i = 0; i < ctx.Candidates.Count; i++)
                if (IsLongSide(ctx, ctx.Candidates[i])) { hasLongSide = true; break; }
            if (!hasLongSide) return;

            for (int pass = 0; pass < 2; pass++)
            {
                bool wantMin = pass == 0 && !hasMin;
                bool wantMax = pass == 1 && !hasMax;
                if (!wantMin && !wantMax) continue;

                float bestDelta = float.PositiveInfinity;
                Candidate best = null;
                Door bestDoor = default(Door);
                float bestScore = float.NegativeInfinity;

                for (int i = 0; i < ctx.Candidates.Count; i++)
                {
                    Candidate cand = ctx.Candidates[i];
                    if (!IsLongSide(ctx, cand)) continue;
                    if (ctx.UsedTargets.Contains(cand.TargetKey)) continue;
                    Door door;
                    if (!TryPlace(ctx, cand, out door)) continue;
                    float proj = Vector2.Dot(door.Center, axis);
                    float delta = wantMin ? proj - minProj : maxProj - proj;
                    if (delta > HallEndBand) continue;
                    float score = Rank(ctx, cand, levels) - Mathf.Max(0f, delta);
                    if (score <= bestScore) continue;
                    bestScore = score;
                    best = cand;
                    bestDoor = door;
                    bestDelta = delta;
                }

                if (best == null) continue;
                if (bestDelta < -1e-3f) continue;
                if (ctx.Doors.Count >= 5) break;
                ctx.Doors.Add(bestDoor);
                ctx.UsedTargets.Add(best.TargetKey);
                if (wantMin) hasMin = true;
                if (wantMax) hasMax = true;
            }
        }

        static bool IsLongSide(RoomCtx ctx, Candidate cand)
        {
            Vector2 axis = ctx.Fit.Dir.sqrMagnitude > 1e-6f ? ctx.Fit.Dir.normalized : Vector2.right;
            return Mathf.Abs(Vector2.Dot(cand.Normal, axis)) > 0.7f;
        }

        // ---------------------------------------------------------------- 喉道

        /// <summary>
        /// 从房间某条边的一个合规门位沿外法线打一条喉道，直到撞上第一条目标轮廓（走廊/房间）。
        /// 命中的是障碍（核心筒/楼梯/别的房间/别的走廊）时放弃该出口；喉道压别人 &gt;0.5㎡ 也放弃。
        /// </summary>
        static bool TryThroat(FloorPlan plan, RoomCtx ctx, bool requireDifferentFace, int[] levels, List<Door> loopDoors, DoorReport report)
        {
            Vector2[] outline = ctx.Outline;
            int m = outline.Length;
            float width = PreferredWidth;
            float half = width * 0.5f;
            if (report.Throats >= report.ThroatBudget) return false; // 预算用完：说明候选判定仍然太严，不再硬造

            for (int e = 0; e < m; e++)
            {
                Vector2 a = outline[e];
                Vector2 b = outline[(e + 1) % m];
                Vector2 d = b - a;
                float len = d.magnitude;
                if (len < 0.6f) continue;
                Vector2 t = d / len;
                Vector2 n = new Vector2(t.y, -t.x);
                if (PolyGeom.Contains(outline, a + n * ProbeDistance)) n = -n;

                if (requireDifferentFace && ctx.Doors.Count > 0)
                {
                    bool different = false;
                    for (int i = 0; i < ctx.Doors.Count; i++)
                        if (Mathf.Abs(Vector2.Dot(ctx.Doors[i].Normal, n)) < DifferentFaceDot) { different = true; break; }
                    if (!different) continue;
                }

                float[] lows = { CornerNearMin + half, CornerFarMin + half, len - CornerFarMax - half, len - CornerNearMax - half };
                float[] highs = { CornerNearMax + half, CornerFarMax + half, len - CornerFarMin - half, len - CornerNearMin - half };
                for (int k = 0; k < lows.Length; k++)
                {
                    float l = Mathf.Max(lows[k], half);
                    float h = Mathf.Min(highs[k], len - half);
                    if (h < l) continue;
                    float mid = (l + h) * 0.5f;
                    for (int q = 0; q < 3; q++)
                    {
                        float s = q == 0 ? l : (q == 1 ? h : mid);
                        Vector2 start = a + t * s;
                        if (!CheckThroatSpacing(ctx, start, n, width, s, len)) continue;

                        int hitKind;
                        int hitIndex;
                        float dist;
                        if (!RayFirstHit(plan, ctx.Index, start, n, out hitKind, out hitIndex, out dist)) continue;
                        if (hitKind == 0) continue; // 先撞障碍
                        if (hitKind == 2 && levels != null && hitIndex < levels.Length && levels[hitIndex] > 0) continue; // 远端房不直接临走廊：喉道接进去也到不了走廊网
                        if (dist < 0.60f || dist > MaxThroatLength) continue;

                        float throatLength = dist + 0.02f;
                        Vector2 end = start + n * throatLength;
                        Vector2 center = (start + end) * 0.5f;
                        Vector2[] poly = PolyGeom.OrientedRectPoly(center, n, throatLength, width + ThroatExtraWidth);
                        if (!ThroatClear(plan, ctx.Index, hitKind, hitIndex, poly)) continue;

                        Corridor throat = MakeThroat(plan, poly, n, throatLength, width + ThroatExtraWidth);
                        int throatIndex = plan.Corridors.Count - 1;

                        ctx.Doors.Add(MakeDoor(start, n, width, throatIndex, -1));
                        // 远端门指向真正被撞到的空间：走廊 → Corridor，房间 → OtherRoom（喉道自身只是通道）。
                        Door far = MakeDoor(end, n, width,
                            hitKind == 1 ? hitIndex : -1,
                            hitKind == 2 ? hitIndex : -1);
                        if (!HasDoorNear(loopDoors, far.Center)) loopDoors.Add(far);
                        report.Throats++;
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>喉道门位与已有门的同边/对面约束。</summary>
        static bool CheckThroatSpacing(RoomCtx ctx, Vector2 center, Vector2 normal, float width, float s, float len)
        {
            float half = width * 0.5f;
            float nearest = Mathf.Min(s - half, len - s - half);
            if (nearest < CornerNearMin - 1e-3f) return false;
            if (nearest > CornerNearMax + 1e-3f && nearest < CornerFarMin - 1e-3f) return false;
            if (nearest > CornerFarMax + 1e-3f) return false;

            Vector2 t = new Vector2(-normal.y, normal.x);
            for (int i = 0; i < ctx.Doors.Count; i++)
            {
                Door other = ctx.Doors[i];
                float dot = Vector2.Dot(other.Normal, normal);
                Vector2 diff = center - other.Center;
                if (dot > 0.99f && Mathf.Abs(Vector2.Dot(diff, normal)) < 0.05f
                    && Mathf.Abs(Vector2.Dot(diff, t)) < width + SameSideGap - 1e-3f) return false;
                if (dot < -OppositeDot && OppositeStagger(diff, t, other.Normal) < MinOppositeStagger - 1e-3f) return false;
            }
            return true;
        }

        static Corridor MakeThroat(FloorPlan plan, Vector2[] poly, Vector2 dir, float length, float width)
        {
            Corridor c = new Corridor();
            c.Outline = poly;
            c.Rect = PolyGeom.BoundsOf(poly);
            c.Dir = dir;
            c.Length = length;
            c.Width = width;
            c.Yaw = Mathf.Atan2(dir.y, dir.x);
            c.Main = false;
            c.Service = false;
            c.Vestibule = false;
            c.Hall = false;
            c.Vertical = Mathf.Abs(dir.x) < 0.5f;
            c.Role = CorridorRole.ZoneSub;
            plan.Corridors.Add(c);
            return c;
        }

        /// <summary>沿 dir 射线找第一条命中：kind 1=走廊、2=房间、0=障碍（核心筒/楼梯/其它）。</summary>
        static bool RayFirstHit(FloorPlan plan, int selfRoom, Vector2 origin, Vector2 dir,
            out int kind, out int index, out float dist)
        {
            kind = -1;
            index = -1;
            dist = float.PositiveInfinity;
            bool found = false;

            // 走廊（含边界走廊：它们物理上也是可通行空间，但下标不写回 Door.Corridor）。
            for (int c = 0; c < plan.Corridors.Count; c++)
            {
                Corridor cor = plan.Corridors[c];
                if (cor.Outline == null || cor.Outline.Length < 3) continue;
                float t;
                if (!RayPoly(origin, dir, cor.Outline, out t)) continue;
                if (t < dist) { dist = t; kind = 1; index = c; found = true; }
            }
            for (int b = 0; b < plan.ZoneBoundaries.Count; b++)
            {
                Corridor cor = plan.ZoneBoundaries[b];
                if (cor.Outline == null || cor.Outline.Length < 3) continue;
                float t;
                if (!RayPoly(origin, dir, cor.Outline, out t)) continue;
                if (t < dist) { dist = t; kind = 1; index = -1; found = true; }
            }
            for (int r = 0; r < plan.Rooms.Count; r++)
            {
                if (r == selfRoom) continue;
                Room room = plan.Rooms[r];
                if (room.Outline == null || room.Outline.Length < 3) continue;
                float t;
                if (!RayPoly(origin, dir, room.Outline, out t)) continue;
                if (t < dist)
                {
                    dist = t;
                    found = true;
                    kind = room.Type == RoomType.Riser ? 0 : 2;
                    index = room.Type == RoomType.Riser ? -1 : r;
                }
            }
            // 核心筒 / 楼梯：硬障碍。
            float tc;
            if (RayPoly(origin, dir, PolyGeom.RectPoly(plan.Core), out tc) && tc < dist)
            {
                dist = tc; kind = 0; index = -1; found = true;
            }
            for (int s = 0; s < plan.Stairs.Count; s++)
            {
                float ts;
                if (!RayPoly(origin, dir, PolyGeom.RectPoly(plan.Stairs[s]), out ts)) continue;
                if (ts < dist) { dist = ts; kind = 0; index = -1; found = true; }
            }
            return found;
        }

        static bool RayPoly(Vector2 origin, Vector2 dir, Vector2[] poly, out float best)
        {
            best = float.PositiveInfinity;
            if (poly == null || poly.Length < 3) return false;
            for (int i = 0; i < poly.Length; i++)
            {
                float t;
                if (!RaySegment(origin, dir, poly[i], poly[(i + 1) % poly.Length], out t)) continue;
                if (t < best) best = t;
            }
            return best < float.PositiveInfinity;
        }

        static bool RaySegment(Vector2 o, Vector2 d, Vector2 a, Vector2 b, out float t)
        {
            t = 0f;
            Vector2 ab = b - a;
            float denom = d.x * ab.y - d.y * ab.x;
            if (Mathf.Abs(denom) < 1e-9f) return false;
            Vector2 oa = a - o;
            t = (oa.x * ab.y - oa.y * ab.x) / denom;
            float u = (oa.x * d.y - oa.y * d.x) / denom;
            return t > 1e-3f && u >= -1e-4f && u <= 1f + 1e-4f;
        }

        /// <summary>喉道不得压核心筒/楼梯/其它房间/其它走廊（相交面积 &gt;0.5㎡ 放弃）。</summary>
        static bool ThroatClear(FloorPlan plan, int selfRoom, int hitKind, int hitIndex, Vector2[] poly)
        {
            if (OverlapArea(poly, PolyGeom.RectPoly(plan.Core)) > ThroatOverlapBudget) return false;
            for (int s = 0; s < plan.Stairs.Count; s++)
                if (OverlapArea(poly, PolyGeom.RectPoly(plan.Stairs[s])) > ThroatOverlapBudget) return false;

            for (int r = 0; r < plan.Rooms.Count; r++)
            {
                if (r == selfRoom) continue;
                if (hitKind == 2 && r == hitIndex) continue;
                Room room = plan.Rooms[r];
                if (room.Outline == null || room.Outline.Length < 3) continue;
                if (OverlapArea(poly, room.Outline) > ThroatOverlapBudget) return false;
            }
            for (int c = 0; c < plan.Corridors.Count; c++)
            {
                if (hitKind == 1 && c == hitIndex) continue;
                Corridor cor = plan.Corridors[c];
                if (cor.Outline == null || cor.Outline.Length < 3) continue;
                if (OverlapArea(poly, cor.Outline) > ThroatOverlapBudget) return false;
            }
            for (int b = 0; b < plan.ZoneBoundaries.Count; b++)
            {
                Corridor cor = plan.ZoneBoundaries[b];
                if (cor.Outline == null || cor.Outline.Length < 3) continue;
                if (IsAlreadyInCorridors(plan, cor.Outline)) continue;
                if (OverlapArea(poly, cor.Outline) > ThroatOverlapBudget) return false;
            }
            return true;
        }

        static bool IsAlreadyInCorridors(FloorPlan plan, Vector2[] outline)
        {
            for (int c = 0; c < plan.Corridors.Count; c++)
                if (ReferenceEquals(plan.Corridors[c].Outline, outline)) return true;
            return false;
        }

        static float OverlapArea(Vector2[] a, Vector2[] b)
        {
            if (a == null || b == null || a.Length < 3 || b.Length < 3) return 0f;
            return PolyGeom.Area(PolyGeom.IntersectConvex(a, b));
        }

        // ---------------------------------------------------------------- 候选

        static List<Candidate> BuildCandidates(FloorPlan plan, int roomIndex, Vector2[] outline)
        {
            List<Candidate> list = new List<Candidate>();
            int m = outline.Length;
            RectF roomBounds = PolyGeom.BoundsOf(outline);

            for (int e = 0; e < m; e++)
            {
                Vector2 a = outline[e];
                Vector2 b = outline[(e + 1) % m];
                Vector2 d = b - a;
                float len = d.magnitude;
                if (len < 0.30f) continue;
                Vector2 t = d / len;
                Vector2 n = new Vector2(t.y, -t.x);
                if (PolyGeom.Contains(outline, a + n * ProbeDistance)) n = -n;

                float minX = Mathf.Min(a.x, b.x) - ColinearTol;
                float maxX = Mathf.Max(a.x, b.x) + ColinearTol;
                float minY = Mathf.Min(a.y, b.y) - ColinearTol;
                float maxY = Mathf.Max(a.y, b.y) + ColinearTol;

                for (int c = 0; c < plan.Corridors.Count; c++)
                {
                    Corridor cor = plan.Corridors[c];
                    if (cor.Outline == null || cor.Outline.Length < 3) continue;
                    RectF cb = cor.Rect;
                    if (cb.XMax + ParallelGapMax < minX || cb.X - ParallelGapMax > maxX) continue;
                    if (cb.YMax + ParallelGapMax < minY || cb.Y - ParallelGapMax > maxY) continue;
                    CollectTouching(list, cor.Outline, c, -1, e, a, b, t, n, len);
                }

                for (int r = 0; r < plan.Rooms.Count; r++)
                {
                    if (r == roomIndex) continue;
                    Room other = plan.Rooms[r];
                    if (other.Type == RoomType.Riser) continue;
                    if (other.Outline == null || other.Outline.Length < 3) continue;
                    RectF ob = other.Rect;
                    if (ob.XMax + ParallelGapMax < minX || ob.X - ParallelGapMax > maxX) continue;
                    if (ob.YMax + ParallelGapMax < minY || ob.Y - ParallelGapMax > maxY) continue;
                    CollectTouching(list, other.Outline, -1, r, e, a, b, t, n, len);
                }
            }

            // 同一对 (房间边, 目标) 可能因为目标被切成多段 / 共线与放宽两条通道各给一次：
            // 先按共享段长降序，再按 (边, 目标, 区间重叠) 去重。
            list.Sort(delegate (Candidate x, Candidate y)
            {
                if (!Mathf.Approximately(x.SharedLength, y.SharedLength)) return y.SharedLength.CompareTo(x.SharedLength);
                if (x.TargetKey != y.TargetKey) return x.TargetKey.CompareTo(y.TargetKey);
                if (x.EdgeIndex != y.EdgeIndex) return x.EdgeIndex.CompareTo(y.EdgeIndex);
                return x.SharedStart.CompareTo(y.SharedStart);
            });

            List<Candidate> unique = new List<Candidate>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                Candidate c = list[i];
                bool dup = false;
                for (int j = 0; j < unique.Count; j++)
                {
                    Candidate u = unique[j];
                    if (u.EdgeIndex != c.EdgeIndex || u.TargetKey != c.TargetKey) continue;
                    if (Mathf.Abs(u.SharedStart - c.SharedStart) > 0.35f) continue;
                    if (Mathf.Abs(u.SharedEnd - c.SharedEnd) > 0.60f) continue;
                    dup = true;
                    break;
                }
                if (!dup) unique.Add(c);
            }
            return unique;
        }

        /// <summary>
        /// “贴着的墙”候选：沿房间边按 0.1m 采样，把门往墙外推 0.10m 看落点——
        /// 落在目标轮廓里、或离目标轮廓 ≤0.38m（一层墙厚内错开）就算这一小段贴着目标；
        /// 取最长连续段作为共享段。这样共线、平行错开、斜接、角部相接都用同一把尺子量，
        /// 不会因为目标边的朝向给出假的重叠（正交墙角投影出来的假长条）。
        /// </summary>
        static void CollectTouching(List<Candidate> list, Vector2[] target, int corridorIndex, int roomIndex,
            int edgeIndex, Vector2 a, Vector2 b, Vector2 t, Vector2 n, float edgeLen)
        {
            if (target == null || target.Length < 3) return;
            RectF tb = PolyGeom.BoundsOf(target);
            if (tb.XMax + 0.9f < Mathf.Min(a.x, b.x) || tb.X - 0.9f > Mathf.Max(a.x, b.x)) return;
            if (tb.YMax + 0.9f < Mathf.Min(a.y, b.y) || tb.Y - 0.9f > Mathf.Max(a.y, b.y)) return;

            int steps = Mathf.Clamp(Mathf.CeilToInt(edgeLen / 0.10f), 8, 96);
            float best = 0f;
            float bestStart = 0f;
            float runStart = -1f;
            for (int k = 0; k <= steps; k++)
            {
                float s = edgeLen * k / steps;
                Vector2 probe = a + t * s + n * 0.10f;
                bool touch = PolyGeom.Contains(target, probe) || PolyGeom.DistanceToEdge(target, probe) <= 0.38f;
                if (touch)
                {
                    if (runStart < 0f) runStart = s;
                    continue;
                }
                if (runStart >= 0f && s - runStart > best)
                {
                    best = s - runStart;
                    bestStart = runStart;
                }
                runStart = -1f;
            }
            if (runStart >= 0f && edgeLen - runStart > best)
            {
                best = edgeLen - runStart;
                bestStart = runStart;
            }
            if (best < MinSharedLength - 1e-3f) return;

            Candidate cand = new Candidate();
            cand.Corridor = corridorIndex;
            cand.Room = roomIndex;
            cand.EdgeIndex = edgeIndex;
            cand.A = a;
            cand.B = b;
            cand.Tangent = t;
            cand.Normal = n;
            cand.EdgeLength = edgeLen;
            cand.SharedStart = bestStart;
            cand.SharedEnd = bestStart + best;
            cand.SharedLength = best;
            cand.Width = Mathf.Clamp(best * WidthShareOfShared, MinDoorWidth, MaxDoorWidth);
            list.Add(cand);
        }

        /// <summary>
        /// 放宽后的"贴着的墙"候选：平行但错开（垂距 ≤0.45、重叠 ≥1.0），
        /// 或小角度相接（线段最近距 ≤0.30、重叠 ≥1.1）。门仍开在房间边上。
        /// </summary>
        static void CollectNear(List<Candidate> list, Vector2[] target, int corridorIndex, int roomIndex,
            int edgeIndex, Vector2 a, Vector2 b, Vector2 t, Vector2 n, float edgeLen)
        {
            for (int j = 0; j < target.Length; j++)
            {
                Vector2 u = target[j];
                Vector2 v = target[(j + 1) % target.Length];
                Vector2 dv = v - u;
                float tlen = dv.magnitude;
                if (tlen < 0.30f) continue;
                Vector2 t2 = dv / tlen;
                float cross = Mathf.Abs(t.x * t2.y - t.y * t2.x);
                float s0, s1;

                if (cross <= ParallelCrossTol)
                {
                    // 平行但错开：判据用"目标边上离房间边中点最近的点"，
                    // 而不是目标边自己的中点 —— 目标边常常横跨墙线，它自己的中点会落进房间一侧。
                    Vector2 closest = ClosestOnSegment((a + b) * 0.5f, u, v);
                    if (Vector2.Dot(closest - a, n) < -0.05f) continue;
                    float gap = Mathf.Abs(t2.x * (u - a).y - t2.y * (u - a).x);
                    if (gap > ParallelGapMax) continue;
                    float p0 = Vector2.Dot(u - a, t);
                    float p1 = Vector2.Dot(v - a, t);
                    s0 = Mathf.Max(0f, Mathf.Min(p0, p1));
                    s1 = Mathf.Min(edgeLen, Mathf.Max(p0, p1));
                    if (s1 - s0 < ParallelOverlapMin - 1e-3f) continue;
                }
                else
                {
                    // 小角度相接：共享区间必须用"房间边上离目标 ≤0.30 的那一段"来量，
                    // 不能用投影重叠 —— 目标边与房间边近垂直时投影会给出假的很长重叠
                    // （例如两条正交的走廊墙在角点相交），那样会把门开到根本没有目标的位置。
                    if (SegmentDistance(a, b, u, v) > CornerJointDistance) continue;
                    if (!NearSpanOnEdge(a, b, t, edgeLen, u, v, CornerJointDistance, out s0, out s1)) continue;
                    if (s1 - s0 < CornerJointOverlapMin - 1e-3f) continue;
                    // 房间边中点的外侧探针必须真的落在目标里（或贴着目标边），门才算开向它。
                    Vector2 midSpan = a + t * ((s0 + s1) * 0.5f);
                    Vector2 probe = midSpan + n * 0.18f;
                    if (!PolyGeom.Contains(target, probe) && PolyGeom.DistanceToEdge(target, probe) > 0.45f) continue;
                }
                if (s1 - s0 < MinSharedLength - 1e-3f) continue;

                Candidate cand = new Candidate();
                cand.Corridor = corridorIndex;
                cand.Room = roomIndex;
                cand.EdgeIndex = edgeIndex;
                cand.A = a;
                cand.B = b;
                cand.Tangent = t;
                cand.Normal = n;
                cand.EdgeLength = edgeLen;
                cand.SharedStart = s0;
                cand.SharedEnd = s1;
                cand.SharedLength = s1 - s0;
                cand.Width = Mathf.Clamp(cand.SharedLength * WidthShareOfShared, MinDoorWidth, MaxDoorWidth);
                list.Add(cand);
            }
        }

        static float SegmentDistance(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float best = PointSegmentDistance(a, c, d);
            best = Mathf.Min(best, PointSegmentDistance(b, c, d));
            best = Mathf.Min(best, PointSegmentDistance(c, a, b));
            best = Mathf.Min(best, PointSegmentDistance(d, a, b));
            return best;
        }

        static float PointSegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float l2 = ab.sqrMagnitude;
            if (l2 < 1e-9f) return Vector2.Distance(p, a);
            float tt = Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
            return Vector2.Distance(p, a + ab * tt);
        }

        static Vector2 ClosestOnSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float l2 = ab.sqrMagnitude;
            if (l2 < 1e-9f) return a;
            float tt = Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
            return a + ab * tt;
        }

        /// <summary>房间边上"离目标线段 ≤tol"的最长连续段（按 ≤0.10m 步长采样），用于小角度相接。</summary>
        static bool NearSpanOnEdge(Vector2 a, Vector2 b, Vector2 t, float edgeLen, Vector2 u, Vector2 v, float tol,
            out float s0, out float s1)
        {
            s0 = 0f;
            s1 = 0f;
            int steps = Mathf.Clamp(Mathf.CeilToInt(edgeLen / 0.10f), 8, 96);
            float best = 0f;
            float bestStart = 0f;
            float runStart = -1f;
            for (int k = 0; k <= steps; k++)
            {
                float s = edgeLen * k / steps;
                Vector2 p = a + t * s;
                if (PointSegmentDistance(p, u, v) <= tol)
                {
                    if (runStart < 0f) runStart = s;
                    continue;
                }
                if (runStart >= 0f && s - runStart > best)
                {
                    best = s - runStart;
                    bestStart = runStart;
                }
                runStart = -1f;
            }
            if (runStart >= 0f && edgeLen - runStart > best)
            {
                best = edgeLen - runStart;
                bestStart = runStart;
            }
            if (best <= 0f) return false;
            s0 = bestStart;
            s1 = bestStart + best;
            return true;
        }

        static void CollectCollinear(List<Candidate> list, Vector2[] target, int corridorIndex, int roomIndex,
            int edgeIndex, Vector2 a, Vector2 b, Vector2 t, Vector2 n, float edgeLen)
        {
            for (int j = 0; j < target.Length; j++)
            {
                Vector2 s, e;
                if (!PolyGeom.ColinearOverlap(a, b, target[j], target[(j + 1) % target.Length], ColinearTol, out s, out e))
                    continue;
                float shared = Vector2.Distance(s, e);
                if (shared < MinSharedLength - 1e-3f) continue;

                float s0 = Vector2.Dot(s - a, t);
                float s1 = Vector2.Dot(e - a, t);
                if (s0 > s1) { float tmp = s0; s0 = s1; s1 = tmp; }
                s0 = Mathf.Clamp(s0, 0f, edgeLen);
                s1 = Mathf.Clamp(s1, 0f, edgeLen);
                if (s1 - s0 < MinSharedLength - 1e-3f) continue;

                Candidate cand = new Candidate();
                cand.Corridor = corridorIndex;
                cand.Room = roomIndex;
                cand.EdgeIndex = edgeIndex;
                cand.A = a;
                cand.B = b;
                cand.Tangent = t;
                cand.Normal = n;
                cand.EdgeLength = edgeLen;
                cand.SharedStart = s0;
                cand.SharedEnd = s1;
                cand.SharedLength = s1 - s0;
                cand.Width = Mathf.Clamp(cand.SharedLength * WidthShareOfShared, MinDoorWidth, MaxDoorWidth);
                list.Add(cand);
            }
        }

        // ---------------------------------------------------------------- 写回 / 工具

        static void WriteBack(FloorPlan plan, RoomCtx ctx, DoorReport report)
        {
            Room room = plan.Rooms[ctx.Index];
            if (ctx.Doors.Count == 0)
            {
                room.HasDoor = false;
                room.Door = default(Door);
                room.ExtraDoors = null;
                room.CorridorIndex = -1;
                room.DoorToCorridor = false;
                plan.Rooms[ctx.Index] = room;
                return;
            }

            int primary = 0;
            for (int i = 0; i < ctx.Doors.Count; i++)
                if (ctx.Doors[i].Corridor >= 0) { primary = i; break; }

            room.Door = ctx.Doors[primary];
            room.HasDoor = true;
            room.CorridorIndex = ctx.Doors[primary].Corridor;
            room.DoorToCorridor = ctx.Doors[primary].Corridor >= 0;

            List<Door> extras = null;
            for (int i = 0; i < ctx.Doors.Count; i++)
            {
                if (i == primary) continue;
                if (extras == null) extras = new List<Door>(ctx.Doors.Count - 1);
                extras.Add(ctx.Doors[i]);
            }
            room.ExtraDoors = extras;
            plan.Rooms[ctx.Index] = room;
        }

        static int CountTargets(List<Door> doors)
        {
            List<int> keys = new List<int>();
            for (int i = 0; i < doors.Count; i++)
            {
                int key = TargetKeyOf(doors[i]);
                if (!keys.Contains(key)) keys.Add(key);
            }
            return keys.Count;
        }

        static int TargetKeyOf(Door door)
        {
            if (door.Corridor >= 0) return CorridorTargetBase + door.Corridor;
            if (door.OtherRoom >= 0) return RoomTargetBase + door.OtherRoom;
            return -1;
        }

        static bool HasTwoFaces(List<Door> doors)
        {
            for (int i = 0; i < doors.Count; i++)
                for (int j = i + 1; j < doors.Count; j++)
                    if (Mathf.Abs(Vector2.Dot(doors[i].Normal, doors[j].Normal)) < DifferentFaceDot) return true;
            return false;
        }

        static bool HasDoorNear(List<Door> doors, Vector2 center)
        {
            for (int i = 0; i < doors.Count; i++)
                if (Vector2.Distance(doors[i].Center, center) < LoopDoorDedupe) return true;
            return false;
        }

        /// <summary>
        /// 对面两门的错位量：同时投影到两扇门各自的切向，取小值。
        /// 斜区里两面差几度，只看一扇门的切向会虚高，所以两帧都要满足。
        /// </summary>
        static float OppositeStagger(Vector2 diff, Vector2 candTangent, Vector2 otherNormal)
        {
            Vector2 otherTangent = new Vector2(-otherNormal.y, otherNormal.x);
            float st1 = Mathf.Abs(Vector2.Dot(diff, candTangent));
            float st2 = Mathf.Abs(Vector2.Dot(diff, otherTangent));
            return Mathf.Min(st1, st2);
        }

        static Door MakeDoor(Vector2 center, Vector2 normal, float width, int corridor, int otherRoom)
        {
            Door d = new Door();
            d.Center = center;
            d.Normal = normal;
            d.Width = width;
            d.Corridor = corridor;
            d.OtherRoom = otherRoom;
            d.Side = SideOf(normal);
            return d;
        }

        /// <summary>法线取最接近的轴：|n.x| &gt; |n.y| → East/West，否则 North/South（斜门只作 3D 占位）。</summary>
        static DoorSide SideOf(Vector2 normal)
        {
            if (Mathf.Abs(normal.x) > Mathf.Abs(normal.y))
                return normal.x > 0f ? DoorSide.East : DoorSide.West;
            return normal.y >= 0f ? DoorSide.North : DoorSide.South;
        }
    }
}
