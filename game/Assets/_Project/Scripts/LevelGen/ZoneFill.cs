using System.Collections.Generic;
using UnityEngine;

namespace EscapeFromWork.LevelGen
{
    /// <summary>
    /// WP4a：区域内部填充（结构优先一期）。
    /// 输入是 WP3c 之后的状态：plan.ZoneRegions 的凸块已经被 ZoneConnect.Carve 扣掉了边界走廊。
    /// 每个区域按"地标大厅 → 环廊 → 区内走廊 → 叶子 → 房间 → 碎片"六步走，全程保持凸：
    /// 切分只用 PolyGeom.SplitByLine（凸减线 = 两凸），裁剪只用 ClipConvex，
    /// 所有多边形先转进区域局部系（绕面积加权质心旋转 -Zone.Yaw）再算，最后转回世界系。
    /// 输出追加 plan.Rooms / plan.Corridors / plan.Landmarks，不清空调用方已有内容。
    ///
    /// 语言约定：RoomType.Riser 是**占位服务间**（不可住、不是玩家可进入的房间），
    /// 只用来把"净宽 &lt; 2.6m 或面积 &lt; 56㎡ 且并不进邻叶"的窄条/楔形填满，避免在区域里留下实心补丁。
    /// 4c/4d 必须显式跳过 Riser：不给它开门、不参与走廊/门/连通性/ROI 统计，也不要当成可居住面积。
    /// </summary>
    public static class ZoneFill
    {
        /// <summary>单个区域的填充统计（测试与排错用）。</summary>
        public struct ZoneFillStats
        {
            public int ZoneIndex;
            public int Rooms;
            public int Corridors;
            /// <summary>房间 + 区内走廊/环廊的几何面积（㎡）。</summary>
            public float CoveredArea;
            /// <summary>该区域输入凸块面积和（㎡），覆盖率的分母来源。</summary>
            public float PieceArea;
            /// <summary>并不进邻块、整块跳过的碎片面积（㎡）。</summary>
            public float SkippedArea;
            /// <summary>其中被降级成服务间（RoomType.Riser）的小叶数量 —— 不计入普通房统计。</summary>
            public int Risers;
            /// <summary>服务间占用的面积（㎡）。cal5 断言 RiserArea / PieceArea ≤ 10%。</summary>
            public float RiserArea;
            /// <summary>本区"带网"切出的区内走廊片数（不含地标环廊）。cal3 断言用它。</summary>
            public int CorridorsPerZone;
            /// <summary>本区至少有一面墙贴着本区走廊片（共享边 ≥1.2m）的普通房间数。</summary>
            public int RoomsWithFrontage;
            /// <summary>临街率 = RoomsWithFrontage / 本区普通房间数；服务间不算。</summary>
            public float FrontageRatio;
            /// <summary>本区主廊条数（cal4 口径），非零时恒为 1。</summary>
            public int MainBands;
            /// <summary>本区平行支廊条数（cal4 口径），与走廊片数无关。</summary>
            public int SubBands;
            /// <summary>本区走廊片在 plan.Corridors 里的起始下标（cal5：测试用它精确圈定"本区走廊"）。</summary>
            public int CorridorFirst;
            /// <summary>本区 Storage 房（临街但不合办公房形状的畸形间）的数量与面积（㎡）。</summary>
            public int Storages;
            public float StorageArea;
            /// <summary>cal6：主街折线段数（2–3）。</summary>
            public int MainSegments;
            /// <summary>cal6：主街最长直线段 / 区域主轴长，应 ≤ 0.7。</summary>
            public float MainLongestShare;
            /// <summary>cal6：主街折点处的最大转角（度），应 ≥ 12。</summary>
            public float MainBendDeg;
            /// <summary>本区房间在 plan.Rooms 里的起始下标（cal6：全层 Riser 兜底吸收用）。</summary>
            public int RoomFirst;
            /// <summary>cal8：本区房间与"任何房间"的重叠对数（重叠面积 &gt; OverlapTol）。</summary>
            public int OverlapPairs;
            /// <summary>cal8：本区房间参与的重叠总面积（㎡）。</summary>
            public float OverlapArea;
            /// <summary>cal8：本区房间参与的最大单对重叠面积（㎡）。</summary>
            public float OverlapMax;
            /// <summary>cal9：本区普通房（RoomType.Normal）面积和（㎡）。</summary>
            public float NormalArea;
            /// <summary>cal9：本区是否被判成服务区（Normal 面积占比 &lt; 0.40），主题已改成 Utilities/Infrastructure。</summary>
            public bool ServiceZone;
        }

        /// <summary>碎片判据：最小净宽（m）与最小面积（㎡），来自规格 4a 第 6 条。</summary>
        public const float MinPieceWidth = 2.5f;
        public const float MinPieceArea = 20f;

        /// <summary>区内走廊与边界走廊"共享边"的判定：容差与最小长度（m）。</summary>
        public const float BoundaryTol = 0.05f;
        public const float BoundaryAttach = 2f;

        /// <summary>地标环廊宽（m）。</summary>
        public const float RingWidth = 3.6f;

        /// <summary>走廊片判据（spec 4a cal3）：片长 ≥3m 且片宽 ≥1.2m 才收进网，其余并回房间。</summary>
        public const float MinCorridorPieceLength = 3f;
        public const float MinCorridorPieceWidth = 1.2f;
        /// <summary>临街面判据：房间某面墙与本区走廊片共享边 ≥1.2m（容差 0.15m）。</summary>
        public const float FrontageTol = 0.15f;
        public const float FrontageMin = 1.2f;

        // cal9：小区域规则（spec「WP4 小区域与服务房」）。小于 SmallZoneArea 的区不出主街，只出 1–2 条 2.7m 带；
        // 小于 TightSmallZoneArea 的区只出 1 条带，且必须贴着该区最长的共享边（就近接边界走廊/过渡带）。
        public const float SmallZoneArea = 2600f;
        public const float TightSmallZoneArea = 1800f;
        /// <summary>服务区判定：普通房面积 / 区域面积低于该值时整区改判为服务区。</summary>
        public const float ServiceZoneNormalShare = 0.40f;

        // cal8：房间轮廓互不重叠的判据。两间房的多边形交面积超过该阈值就算"重叠"（㎡）。
        public const float OverlapTol = 0.5f;
        /// <summary>合并候选（凸包）允许吞进来的"别人的面积"上限（㎡）；超过就放弃这次合并。</summary>
        const float MergeOverlapTol = 0.05f;

        // cal4：区内走廊分级与密度目标。
        /// <summary>每区唯一一条贯穿主廊的宽度（m），Role=ZoneMain、Main=true。</summary>
        public const float ZoneMainWidth = 4.8f;
        /// <summary>平行支廊宽度（m），Role=ZoneSub、Main=false。</summary>
        public const float ZoneSubWidth = 2.7f;
        /// <summary>走廊面积占区域面积的目档：12–18% 之间，超过 20% 减一条、低于 10% 加一条。</summary>
        public const float CorridorShareTarget = 0.15f;
        public const float CorridorShareMax = 0.20f;
        public const float CorridorShareMin = 0.10f;

        // cal4 房间形状：短边 8–18m、长宽比 ≤3、长边 ≤30m（禁止板式长条房）。
        public const float MinRoomShortSide = 8f;
        public const float MaxRoomAspect = 3f;
        public const float MaxRoomLongSide = 30f;
        /// <summary>房间面积至少要占其最小外接矩形面积的这个比例，否则当楔形/三角形处理（不发普通房）。</summary>
        public const float MinRectFill = 0.72f;

        const float MinCorridorArea = 4f;
        const float MinLeafArea = 1.5f;
        const int MaxSplitDepth = 16;
        /// <summary>分裂候选切位的扫描步长（m）：沿长轴在 [0.25, 0.75] 区间里每 0.75m 试一刀。</summary>
        const float SplitScanStep = 0.75f;
        /// <summary>叶子允许超出 grammar Max 的余量：面积 ≤ Max×1.5 就不再切，避免整层被平衡切成一堆 Max/2 的小房。</summary>
        const float SplitHeadroom = 1.5f;

        /// <summary>
        /// 具体余量按 grammar 的 Max 分档：紧凑语法（cubicle/gallery）房间本来就小，
        /// 超出太多会灌满 113–200 档；开敞语法（tilt/grid）要留更大余量才能产出 200–400 档的大房间。
        /// </summary>
        static float HeadroomFor(float maxRoom)
        {
            if (maxRoom <= 110f) return 1.2f;
            if (maxRoom <= 200f) return 1.7f;
            return SplitHeadroom;
        }

        /// <summary>服务间判据：Normal 房间一律 ≥ 56㎡，净宽不足 2.6m 的窄条也只能当服务间。</summary>
        public const float MinNormalRoomArea = 56f;
        public const float MinNormalRoomWidth = 2.6f;

        // 房间尺度三档（WP4a-cal3）：小 56–90 / 中 100–160 / 大 180–400 ㎡。
        // 每个凸块先按 grammar 与随机档位决定目标区间，再递归切到该区间，避免整层都是一样大的格子。
        public const float SmallRoomMax = 90f;
        public const float RoomMidMin = 100f;
        public const float RoomMidMax = 160f;
        public const float GrandRoomMin = 180f;
        public const float GrandRoomMax = 400f;

        /// <summary>cal5：EmitCell 里"先切分再降级"的最大递归层数（3 层 → 最多 8 块）。</summary>
        public const int MaxEmitSplitDepth = 3;

        // 并不掉的薄碎片：面积与净宽都还不算退化时保留成房（否则会留下实心补丁）；
        // 只有真正退化的残渣才计入 SkippedArea。
        const float MinSliverArea = 2f;
        const float MinSliverWidth = 0.5f;

        static readonly List<ZoneFillStats> _lastStats = new List<ZoneFillStats>();
        static readonly List<string> _overlapNotes = new List<string>();

        /// <summary>最近一次 Fill 的逐区域统计（引用会随下次 Fill 重置，测试请自行拷贝）。</summary>
        public static List<ZoneFillStats> LastStats { get { return _lastStats; } }

        /// <summary>cal8：最近一次 Fill 的房间重叠明细（按面积降序，最多 8 条），供测试打到日志里。</summary>
        public static List<string> LastOverlapNotes { get { return _overlapNotes; } }

        // ================================================================ 入口

        /// <summary>
        /// 对 plan.ZoneRegions 的每个区域做内部填充。
        /// plan.ZoneRegions 必须在调用前由 ZonePartition.Split + ZoneConnect.Carve 准备好；
        /// 本方法不修改 ZoneRegions，只追加 Rooms / Corridors / Landmarks。
        /// </summary>
        public static void Fill(FloorPlan plan, FloorSpec spec, System.Random rng)
        {
            _lastStats.Clear();
            _overlapNotes.Clear();
            if (plan == null || plan.ZoneRegions == null) return;
            if (rng == null) rng = new System.Random(0);

            for (int z = 0; z < plan.ZoneRegions.Count; z++)
            {
                ZoneFillStats stats = new ZoneFillStats();
                stats.ZoneIndex = z;
                FillZone(plan, spec, rng, z, ref stats);
                _lastStats.Add(stats);
            }

            AbsorbFloorRisers(plan);
            MeasureOverlaps(plan);
        }

        /// <summary>
        /// cal8：房间轮廓互不重叠是硬约束——每个房间按自己的边发墙，重叠处会冒出交叉墙/双墙。
        /// 这里量一遍全层：两两凸多边形求交（房间都是凸的），记录对数/总面积/最大单对，并留几条明细。
        /// </summary>
        static void MeasureOverlaps(FloorPlan plan)
        {
            int n = plan.Rooms.Count;
            List<float> areas = new List<float>();
            List<string> notes = new List<string>();
            for (int i = 0; i < n; i++)
            {
                Room ri = plan.Rooms[i];
                if (ri.Outline == null || ri.Outline.Length < 3) continue;
                for (int j = i + 1; j < n; j++)
                {
                    Room rj = plan.Rooms[j];
                    if (rj.Outline == null || rj.Outline.Length < 3) continue;
                    float ov = IntersectArea(ri.Outline, rj.Outline);
                    if (ov <= OverlapTol) continue;
                    areas.Add(ov);
                    AttributeOverlap(ri.ZoneIndex, ov);
                    if (rj.ZoneIndex != ri.ZoneIndex) AttributeOverlap(rj.ZoneIndex, ov);
                    notes.Add("[" + i + "(" + ri.ZoneIndex + ")/" + j + "(" + rj.ZoneIndex + ")] " + ov.ToString("F2") + "㎡");
                }
            }

            // 明细按面积降序留前 8 条
            for (int a = 0; a < notes.Count; a++)
            {
                for (int b = a + 1; b < notes.Count; b++)
                {
                    if (areas[b] > areas[a])
                    {
                        float t = areas[a]; areas[a] = areas[b]; areas[b] = t;
                        string s = notes[a]; notes[a] = notes[b]; notes[b] = s;
                    }
                }
            }
            for (int k = 0; k < notes.Count && k < 8; k++) _overlapNotes.Add(notes[k]);

            MeasureRoomCorridor(plan);
        }

        /// <summary>
        /// cal8：房间 ↔ 走廊的重叠按 `CorridorRole` 分组统计（引擎图里的长直线穿房疑似是
        /// PolyDoorPolicy 加的喉道 ZoneSub / Vestibule 压到房间里）。同时报每条走廊的 Role 计数，
        /// 以及每间房"临街"的走廊条数。
        /// </summary>
        static void MeasureRoomCorridor(FloorPlan plan)
        {
            string[] roleNames = { "ZoneMain", "ZoneSub", "Boundary", "LandmarkRing" };
            int[] roleCount = new int[4];
            int[] pairCount = new int[4];
            float[] areaSum = new float[4];
            float[] maxArea = new float[4];
            int[] worstRoom = new int[4];
            for (int k = 0; k < 4; k++) { worstRoom[k] = -1; maxArea[k] = 0f; }

            int vestPairs = 0, svcPairs = 0, hallPairs = 0;
            float vestArea = 0f, svcArea = 0f, hallArea = 0f;
            int subPairsNoVest = 0;
            float subAreaNoVest = 0f;
            float subMaxNoVest = 0f;
            int subWorstNoVest = -1;

            for (int c = 0; c < plan.Corridors.Count; c++)
            {
                Corridor cc = plan.Corridors[c];
                int rk = RoleIndex(cc.Role);
                if (rk >= 0) roleCount[rk]++;
            }

            int adjacency = 0;
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                Vector2[] a = plan.Rooms[i].Outline;
                if (a == null || a.Length < 3) continue;
                int nearCorridors = 0;
                for (int c = 0; c < plan.Corridors.Count; c++)
                {
                    Corridor cc = plan.Corridors[c];
                    if (cc.Outline == null || cc.Outline.Length < 3) continue;
                    if (PolyGeom.FindSharedEdge(a, cc.Outline, FrontageTol, FrontageMin).HasValue) nearCorridors++;
                    float ov = IntersectArea(a, cc.Outline);
                    if (ov <= MergeOverlapTol) continue;
                    int rk = RoleIndex(cc.Role);
                    if (rk >= 0)
                    {
                        pairCount[rk]++;
                        areaSum[rk] += ov;
                        if (ov > maxArea[rk]) { maxArea[rk] = ov; worstRoom[rk] = i; }
                    }
                    if (cc.Vestibule) { vestPairs++; vestArea += ov; }
                    if (cc.Service) { svcPairs++; svcArea += ov; }
                    if (cc.Hall) { hallPairs++; hallArea += ov; }
                    if (cc.Role == CorridorRole.ZoneSub && !cc.Vestibule)
                    {
                        subPairsNoVest++;
                        subAreaNoVest += ov;
                        if (ov > subMaxNoVest) { subMaxNoVest = ov; subWorstNoVest = i; }
                    }
                }
                adjacency += nearCorridors;
            }

            string roleLine = "";
            for (int k = 0; k < 4; k++)
            {
                if (k > 0) roleLine += ",";
                roleLine += roleNames[k] + ":" + roleCount[k];
            }
            _overlapNotes.Add("[corr roles] " + roleLine
                + " | pairs=" + string.Join(",", pairCount)
                + " | total=" + string.Join(",", new string[]
                {
                    areaSum[0].ToString("F2"), areaSum[1].ToString("F2"),
                    areaSum[2].ToString("F2"), areaSum[3].ToString("F2")
                })
                + " | max=" + string.Join(",", new string[]
                {
                    maxArea[0].ToString("F2"), maxArea[1].ToString("F2"),
                    maxArea[2].ToString("F2"), maxArea[3].ToString("F2")
                }));
            _overlapNotes.Add("[corr flags] vestibule pairs=" + vestPairs + " area=" + vestArea.ToString("F2")
                + " | service pairs=" + svcPairs + " area=" + svcArea.ToString("F2")
                + " | hall pairs=" + hallPairs + " area=" + hallArea.ToString("F2")
                + " | ZoneSub-noVest pairs=" + subPairsNoVest + " area=" + subAreaNoVest.ToString("F2")
                + " max=" + subMaxNoVest.ToString("F2") + " worstRoom=" + subWorstNoVest
                + " | roomCorridorAdjacency=" + adjacency);
        }

        static int RoleIndex(CorridorRole role)
        {
            switch (role)
            {
                case CorridorRole.ZoneMain: return 0;
                case CorridorRole.ZoneSub: return 1;
                case CorridorRole.Boundary: return 2;
                case CorridorRole.LandmarkRing: return 3;
                default: return -1;
            }
        }

        static void AttributeOverlap(int zoneIndex, float area)
        {
            for (int z = 0; z < _lastStats.Count; z++)
            {
                if (_lastStats[z].ZoneIndex != zoneIndex) continue;
                ZoneFillStats st = _lastStats[z];
                st.OverlapPairs++;
                st.OverlapArea += area;
                if (area > st.OverlapMax) st.OverlapMax = area;
                _lastStats[z] = st;
                return;
            }
        }

        /// <summary>两个凸多边形的交面积（㎡）；包围盒不交时直接 0。</summary>
        static float IntersectArea(Vector2[] a, Vector2[] b)
        {
            if (a == null || b == null || a.Length < 3 || b.Length < 3) return 0f;
            RectF ra = PolyGeom.BoundsOf(a);
            RectF rb = PolyGeom.BoundsOf(b);
            if (ra.XMax <= rb.X || rb.XMax <= ra.X || ra.YMax <= rb.Y || rb.YMax <= ra.Y) return 0f;
            Vector2[] inter = PolyGeom.IntersectConvex(a, b);
            return inter != null && inter.Length >= 3 ? PolyGeom.Area(inter) : 0f;
        }

        /// <summary>合并候选不能吞别的叶子：任何一块的面积交超过 MergeOverlapTol 就否决。</summary>
        static bool StealsFromLeaves(Vector2[] candidate, List<Vector2[]> leaves, int skipA, int skipB)
        {
            for (int k = 0; k < leaves.Count; k++)
            {
                if (k == skipA || k == skipB) continue;
                if (IntersectArea(candidate, leaves[k]) > MergeOverlapTol) return true;
            }
            return false;
        }

        /// <summary>世界系：合并候选不能吞别的房间或走廊。</summary>
        static bool StealsFromRooms(FloorPlan plan, Vector2[] candidate, int skipA, int skipB, int corridorSkip)
        {
            for (int k = 0; k < plan.Rooms.Count; k++)
            {
                if (k == skipA || k == skipB) continue;
                if (IntersectArea(candidate, plan.Rooms[k].Outline) > MergeOverlapTol) return true;
            }
            for (int c = 0; c < plan.Corridors.Count; c++)
            {
                if (c == corridorSkip) continue;
                if (IntersectArea(candidate, plan.Corridors[c].Outline) > MergeOverlapTol) return true;
            }
            return false;
        }

        /// <summary>
        /// cal6 全层兜底：单区 10% 的 Riser 上限只能在本区走廊还有预算时才吸得动，
        /// 小区域（走廊已快顶到 20%）会留一堆紫色补丁。这里按全层口径再吸一轮：
        /// 总 Riser 面积超过总凸块面积 10% 时，从走廊预算还有余量的区里继续并。
        /// </summary>
        static void AbsorbFloorRisers(FloorPlan plan)
        {
            float totalRiser = 0f, totalPiece = 0f;
            for (int z = 0; z < _lastStats.Count; z++)
            {
                totalRiser += _lastStats[z].RiserArea;
                totalPiece += _lastStats[z].PieceArea;
            }
            float cap = 0.10f * Mathf.Max(1f, totalPiece);
            float excess = totalRiser - cap;
            if (excess <= 0f) return;

            for (int z = 0; z < _lastStats.Count && excess > 0f; z++)
            {
                ZoneFillStats st = _lastStats[z];
                if (st.Risers <= 0 || st.PieceArea < 1f) continue;

                int corrFirst = st.CorridorFirst;
                int corrEnd = corrFirst + st.CorridorsPerZone;
                float corrArea = 0f;
                for (int c = corrFirst; c < corrEnd && c < plan.Corridors.Count; c++)
                {
                    Corridor cc = plan.Corridors[c];
                    if (cc.Outline != null && cc.Outline.Length >= 3) corrArea += PolyGeom.Area(cc.Outline);
                }
                float budget = CorridorShareMax * Mathf.Max(1f, st.PieceArea);
                if (budget <= corrArea + 1f) continue;

                float need = Mathf.Min(excess, budget - corrArea);
                float absorbed = AbsorbRisers(plan, st.RoomFirst, corrFirst, corrEnd, need, budget,
                    ref st.Risers, ref st.Rooms);
                if (absorbed > 0f)
                {
                    st.RiserArea = Mathf.Max(0f, st.RiserArea - absorbed);
                    _lastStats[z] = st;
                    excess -= absorbed;
                }
            }
        }

        /// <summary>
        /// 规格 4a 的厅堂尺寸表：x = 短边，y = 长边（m）。
        /// Atrium / Lobby 在 FacilityKind 里没有对应值，落到默认尺寸。
        /// </summary>
        public static Vector2 LandmarkFootprint(FacilityKind kind)
        {
            switch (kind)
            {
                case FacilityKind.ServerHall: return new Vector2(24f, 36f);
                case FacilityKind.Workshop: return new Vector2(20f, 40f);
                case FacilityKind.ColdRoom: return new Vector2(18f, 24f);
                case FacilityKind.LoadingDock: return new Vector2(16f, 32f);
                case FacilityKind.ControlRoom: return new Vector2(16f, 26f);
                case FacilityKind.Meeting: return new Vector2(14f, 22f);
                case FacilityKind.IsolationRoom: return new Vector2(14f, 20f);
                case FacilityKind.PipeGallery: return new Vector2(14f, 30f);
                case FacilityKind.Substation: return new Vector2(16f, 24f);
                case FacilityKind.ServerRoom: return new Vector2(16f, 26f);
                case FacilityKind.Archive: return new Vector2(16f, 24f);
                case FacilityKind.Storage: return new Vector2(16f, 30f);
                case FacilityKind.TankRoom: return new Vector2(16f, 24f);
                case FacilityKind.CleanRoom: return new Vector2(16f, 24f);
                case FacilityKind.LivingPod: return new Vector2(14f, 22f);
                default: return new Vector2(16f, 24f);
            }
        }

        // ================================================================ 单区

        /// <summary>
        /// cal9：按本区房间的最终类型重扫统计。合并/降级/服务区切值班室都会改房间数与类型，
        /// 增量计数会漏，所以每道兜底之后都从 plan.Rooms 重算一次。
        /// </summary>
        static void ClassifyZoneRooms(FloorPlan plan, int roomsStart, int corridorStart,
            out int normalRooms, out float normalSum, out int riserRooms, out float riserSum,
            out int storageRooms, out float storageSum, out int withFrontage)
        {
            normalRooms = 0;
            normalSum = 0f;
            riserRooms = 0;
            riserSum = 0f;
            storageRooms = 0;
            storageSum = 0f;
            withFrontage = 0;
            for (int i = roomsStart; i < plan.Rooms.Count; i++)
            {
                Room room = plan.Rooms[i];
                float area = PolyGeom.Area(room.Outline);
                if (room.Type == RoomType.Riser)
                {
                    riserRooms++;
                    riserSum += area;
                    continue;
                }
                if (room.Type == RoomType.Storage)
                {
                    storageRooms++;
                    storageSum += area;
                    continue;
                }
                if (room.Type != RoomType.Normal) continue;
                normalRooms++;
                normalSum += area;
                if (HasFrontage(plan, room.Outline, corridorStart)) withFrontage++;
            }
        }

        /// <summary>
        /// cal9：服务区必须留一间值班室/控制室（60–90㎡ 的 RoomType.Normal）。
        /// 做法：从本区最大的一间 Storage/Riser 里沿长轴切一刀，取满足普通房形状的那半间改成 Normal，
        /// 剩下那半仍保留原类型（服务空间还在）。切不出来就整间就地改判（也必须过普通房形状）。
        /// </summary>
        static void EnsureDutyRoom(FloorPlan plan, int roomsStart, ref int rooms)
        {
            int best = -1;
            float bestArea = 0f;
            for (int i = roomsStart; i < plan.Rooms.Count; i++)
            {
                Room r = plan.Rooms[i];
                if (r.Type == RoomType.Normal) return;   // 已经有普通房，不用补
                float a = PolyGeom.Area(r.Outline);
                if (a > bestArea) { bestArea = a; best = i; }
            }
            if (best < 0 || bestArea < 56f) return;

            Room room = plan.Rooms[best];
            Vector2[] outline = room.Outline;
            if (outline == null || outline.Length < 3) return;

            PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(outline);
            Vector2 dir = fit.Dir.sqrMagnitude > 1e-6f ? fit.Dir.normalized : Vector2.right;
            Vector2 perp = new Vector2(-dir.y, dir.x);
            float lo, hi;
            ProjectOne(outline, dir, out lo, out hi);
            float span = hi - lo;
            float cross = Mathf.Clamp(Mathf.Min(fit.Length, fit.Width), 1f, 400f);
            Vector2 center = PolyGeom.Centroid(outline);
            float alongPerp = Vector2.Dot(center, perp);

            for (int attempt = 0; attempt < 6; attempt++)
            {
                float want = 74f - attempt * 4f;      // 74/70/66/62/58/54 → 取 56–90 的第一块
                if (want < 56f) break;
                float cutLen = want / cross;
                if (cutLen > span - 6f) continue;
                Vector2 origin = dir * (lo + cutLen) + perp * alongPerp;
                var cut = PolyGeom.SplitByLine(outline, origin, dir);
                Vector2[] head = cut.left;
                Vector2[] tail = cut.right;
                if (head == null || head.Length < 3 || tail == null || tail.Length < 3) continue;
                float headArea = PolyGeom.Area(head);
                if (headArea < 56f || headArea > 90f) continue;
                if (!RoomShapeOk(head)) continue;

                Room duty = new Room();
                duty.Outline = EnsureCcw(head);
                duty.Rect = PolyGeom.BoundsOf(duty.Outline);
                duty.ZoneIndex = room.ZoneIndex;
                duty.Type = RoomType.Normal;
                duty.Facility = FacilityKind.Office;
                duty.Yaw = room.Yaw;
                duty.HasDoor = false;
                duty.CorridorIndex = -1;
                duty.DoorToCorridor = false;
                duty.ExtraDoors = null;
                duty.Cuts = null;
                plan.Rooms.Add(duty);

                room.Outline = EnsureCcw(tail);
                room.Rect = PolyGeom.BoundsOf(room.Outline);
                plan.Rooms[best] = room;
                rooms++;
                return;
            }

            // 退路：整间就地改判（仍要过普通房形状，否则宁可留作服务空间）。
            if (bestArea >= 56f && RoomShapeOk(outline))
            {
                room.Type = RoomType.Normal;
                room.Facility = FacilityKind.Office;
                plan.Rooms[best] = room;
            }
        }

        static void FillZone(FloorPlan plan, FloorSpec spec, System.Random rng, int zoneIndex, ref ZoneFillStats stats)
        {
            Zone zone = plan.ZoneRegions[zoneIndex];
            if (zone.Pieces == null || zone.Pieces.Count == 0)
            {
                stats.RoomFirst = plan.Rooms.Count;
                stats.CorridorFirst = plan.Corridors.Count;
                return;
            }

            // ---- 1. 局部坐标系：面积加权质心 + 绕 +Y 旋转 -Zone.Yaw ----
            float pieceArea = 0f;
            Vector2 weighted = Vector2.zero;
            for (int i = 0; i < zone.Pieces.Count; i++)
            {
                Vector2[] p = zone.Pieces[i];
                if (p == null || p.Length < 3) continue;
                float a = PolyGeom.Area(p);
                if (a < 1e-3f) continue;
                pieceArea += a;
                weighted += PolyGeom.Centroid(p) * a;
            }
            stats.PieceArea = pieceArea;
            if (pieceArea < 1e-3f) return;

            Frame frame = new Frame(weighted / pieceArea, zone.Yaw);

            List<Vector2[]> pieces = new List<Vector2[]>();
            for (int i = 0; i < zone.Pieces.Count; i++)
            {
                Vector2[] lp = TransformPoly(zone.Pieces[i], frame, true);
                if (lp == null || lp.Length < 3) continue;
                lp = EnsureCcw(lp);
                if (PolyGeom.Area(lp) < 1e-3f) continue;
                pieces.Add(lp);
            }
            if (pieces.Count == 0) return;

            // 本区发射的起点：后面的临街面统计只看自己产的房间/走廊。
            int roomsStart = plan.Rooms.Count;
            int corridorStart = plan.Corridors.Count;

            // 边界走廊轮廓（局部系）：地标大厅沿它们贴边摆、环廊开口朝它们。
            List<Vector2[]> boundaries = new List<Vector2[]>();
            if (plan.ZoneBoundaries != null)
            {
                for (int i = 0; i < plan.ZoneBoundaries.Count; i++)
                {
                    Corridor c = plan.ZoneBoundaries[i];
                    if (c.Outline == null || c.Outline.Length < 3) continue;
                    boundaries.Add(EnsureCcw(TransformPoly(c.Outline, frame, true)));
                }
            }

            float skipped = 0f;
            pieces = MergeFragments(pieces, 0f, ref skipped);

            float covered = 0f;
            int rooms = 0;
            int corridors = 0;
            int risers = 0;
            float riserArea = 0f;

            // ---- 2. 地标大厅 + 环廊 ----
            int ringIndex = -1;
            List<AnchorEdge> anchors = FindAnchors(pieces, boundaries);
            if (zone.HasLandmark && zone.LandmarkKind != FacilityKind.None && pieces.Count > 0)
            {
                HallPlacement hall;
                bool hallOk = TryPlaceHall(pieces, anchors, zone.LandmarkKind, out hall);
                if (hallOk)
                {
                    if (hall.FullyInside)
                    {
                        AddRoom(plan, frame, hall.Outline, hall.Dir, zoneIndex, zone.LandmarkKind, RoomType.Normal, zone.Yaw);
                        covered += PolyGeom.Area(hall.Outline);
                        rooms++;
                    }
                    else
                    {
                        // 兜底：大厅压到区域边上时按凸块裁成若干片（面积仍然计入地标）
                        for (int i = 0; i < pieces.Count; i++)
                        {
                            Vector2[] frag = PolyGeom.ClipConvex(pieces[i], hall.Outline);
                            if (frag == null || frag.Length < 3) continue;
                            float fa = PolyGeom.Area(frag);
                            if (fa < MinCorridorArea) continue;
                            // 被切碎的小残片按服务间发（cal4：Normal 房必须 ≥56㎡ 且短边够），否则会拉低房间尺度。
                            // 大厅只按面积/短边降级（大厅可以窄长，不受办公房的 8m×30m/1:3 形状约束）。
                            PolyGeom.OrientedRect hallFit = PolyGeom.FitOrientedRect(frag);
                            bool svc = fa < MinNormalRoomArea
                                || Mathf.Min(hallFit.Length, hallFit.Width) < MinNormalRoomWidth + 2.9f
                                || PolyGeom.InscribedWidth(frag) < MinRoomShortSideFor(fa);
                            AddRoom(plan, frame, frag, hall.Dir, zoneIndex,
                                svc ? FacilityKind.Riser : zone.LandmarkKind,
                                svc ? RoomType.Riser : RoomType.Normal, zone.Yaw);
                            covered += fa;
                            rooms++;
                            if (svc)
                            {
                                risers++;
                                riserArea += fa;
                            }
                        }
                    }

                    pieces = SubtractAll(pieces, hall.Outline);

                    // 短边 > 20m 的大厅加 3.6m 环廊，开口朝边界走廊。
                    if (hall.FullyInside && Mathf.Min(hall.ShortSide, hall.LongSide) > 20f && hall.HasOpen)
                    {
                        int firstRing;
                        pieces = AddRing(plan, frame, pieces, hall, ref covered, ref corridors, out firstRing);
                        ringIndex = firstRing;
                    }

                    Vector2 hallWorldDir = frame.DirToWorld(hall.Dir);
                    float hallYaw = Mathf.Atan2(hallWorldDir.y, hallWorldDir.x);
                    UpdateLandmark(plan, zoneIndex, zone.LandmarkKind, TransformPoly(hall.Outline, frame, false), hallYaw, ringIndex);
                }
            }

            // ---- 3. 区内走廊：折线主街 + 子块各自的平行支廊（cal6） ----
            // cal3：只要片长 ≥3m、片宽 ≥1.2m 就收；不再要求"两端都真落在区域边界上"，否则斜区一条带都留不住。
            FloorGrammar gram = GrammarLibrary.Has(zone.Grammar)
                ? GrammarLibrary.Get(zone.Grammar)
                : GrammarLibrary.Get("grid");

            int zoneCorridors = 0;
            int mainBands = 0;
            int subBands = 0;
            int mainSegments = 0;
            float mainLongestShare = 0f;
            float mainBendDeg = 0f;
            if (pieces.Count > 0)
            {
                // cal6：主街做成 2–3 段折线（12°–35° 转折、折点 5×5 节点），
                // 支廊按主街切出来的子块各自铺（每块自己的最长边方向、间距 20–26m）。
                pieces = AddCorridorNet(plan, frame, pieces, boundaries, anchors, rng, gram.CorridorSpacing, ZoneSubWidth, ZoneMainWidth,
                    ref covered, ref corridors, ref zoneCorridors, out mainBands, out subBands,
                    out mainSegments, out mainLongestShare, out mainBendDeg);
            }

            // 局部系里所有"可临街"的面：本区刚挖出来的区内走廊 + 区域边界走廊轮廓。
            List<Vector2[]> frontageLines = new List<Vector2[]>();
            for (int c = corridorStart; c < plan.Corridors.Count; c++)
            {
                Vector2[] outline = plan.Corridors[c].Outline;
                if (outline == null || outline.Length < 3) continue;
                frontageLines.Add(TransformPoly(outline, frame, true));
            }
            for (int b = 0; b < boundaries.Count; b++)
            {
                if (boundaries[b] != null && boundaries[b].Length >= 3) frontageLines.Add(boundaries[b]);
            }

            // ---- 4. 叶子：先按"大/中/小"三档定目标区间，再递归切 ----
            // 用户口径（WP4a-cal3）：不要一整片同样大小的格子，平面里要能读出 56–113 / 100–160 / 180–400 三层。
            float minRoom = Mathf.Max(gram.MinRoomArea, 6f);
            float maxRoom = Mathf.Max(gram.MaxRoomArea, minRoom + 1f);
            bool coarse = gram.Id == "strip" || gram.Id == "span" || gram.Id == "hall";
            List<Vector2[]> cells = MergeFragments(pieces, minRoom, ref skipped);
            List<Vector2[]> leaves = new List<Vector2[]>();
            for (int i = 0; i < cells.Count; i++)
            {
                Vector2[] cell = cells[i];
                int roll = rng.Next(100);
                float minArea;
                float targetMax;
                if (coarse)
                {
                    // strip/span/hall 直接产大房：整块成房，或切成 180–400㎡ 的大房。
                    minArea = GrandRoomMin;
                    targetMax = GrandRoomMax;
                }
                else if (roll < 32)
                {
                    minArea = GrandRoomMin;      // 大房 180–400㎡
                    targetMax = GrandRoomMax;
                }
                else if (roll < 85)
                {
                    minArea = RoomMidMin;        // 中房 100–160㎡
                    targetMax = RoomMidMax;
                }
                else
                {
                    minArea = MinNormalRoomArea; // 小房 56–90㎡
                    targetMax = SmallRoomMax;
                }
                SplitCell(leaves, cell, frontageLines, minArea, targetMax, 0, rng, ref skipped);
            }
            ShapeTrim(leaves);
            leaves = MergeSmallLeaves(leaves, maxRoom);
            // cal4：临街率要 ≥0.95。被走廊围住的"内部"叶（四面都是别的房）没法开门，
            // 优先并进相邻的临街叶（凸且守形状才并），并够不着才留给下面的服务间兜底。
            leaves = MergeNonFronting(leaves, frontageLines);
            for (int i = 0; i < leaves.Count; i++)
            {
                EmitCell(plan, frame, zone, zoneIndex, leaves[i], frontageLines, 0, ref covered, ref rooms, ref risers, ref riserArea);
            }

            // 发成房之后再兜一道：把仍然开不了门的普通房并进相邻的临街普通房（世界系里合并轮廓），
            // 并完还不行就把这间降级成服务间（Riser）。
            int merged = MergeRoomsForFrontage(plan, frame, roomsStart, corridorStart, boundaries, ref risers, ref riserArea);
            rooms -= merged;

            // ---- 5. 临街面 & 服务空间统计：直接从本区产出的房间算，避免增量计数漏掉合并/降级 ----
            int withFrontage;
            int normalRooms;
            int riserRooms;
            int storageRooms;
            float riserSum;
            float storageSum;
            float normalSum;
            ClassifyZoneRooms(plan, roomsStart, corridorStart,
                out normalRooms, out normalSum, out riserRooms, out riserSum,
                out storageRooms, out storageSum, out withFrontage);

            // cal5 兜底：Storage（临街畸形间）太多时，把最大的几间并回相邻走廊，压到 ≤20%。
            // 但并回走廊会抬高 corridorShare，所以按"走廊预算"再卡一道：并完不许超过 CorridorShareMax。
            if (storageSum > 0.20f * Mathf.Max(1f, stats.PieceArea) && storageRooms > 0)
            {
                float cap = 0.20f * Mathf.Max(1f, stats.PieceArea);
                float corrArea = 0f;
                for (int c = corridorStart; c < plan.Corridors.Count; c++)
                {
                    Corridor cc = plan.Corridors[c];
                    if (cc.Outline != null && cc.Outline.Length >= 3) corrArea += PolyGeom.Area(cc.Outline);
                }
                float corrBudget = Mathf.Max(0f, CorridorShareMax * Mathf.Max(1f, stats.PieceArea));
                float need = storageSum - cap;
                if (need > 0f && corrBudget > corrArea)
                {
                    storageSum -= AbsorbStorages(plan, roomsStart, corridorStart, need,
                        corrBudget, ref storageRooms, ref rooms);
                }
            }

            // cal6 兜底：Riser 面积还超 10% 时，把最大的几块并回相邻走廊（走廊占比仍卡 20%）。
            float riserCap = 0.10f * Mathf.Max(1f, stats.PieceArea);
            if (riserSum > riserCap && riserRooms > 0)
            {
                float corrArea = 0f;
                for (int c = corridorStart; c < plan.Corridors.Count; c++)
                {
                    Corridor cc = plan.Corridors[c];
                    if (cc.Outline != null && cc.Outline.Length >= 3) corrArea += PolyGeom.Area(cc.Outline);
                }
                float corrBudget = Mathf.Max(0f, CorridorShareMax * Mathf.Max(1f, stats.PieceArea));
                if (corrBudget > corrArea)
                {
                    riserSum -= AbsorbRisers(plan, roomsStart, corridorStart, plan.Corridors.Count,
                        riserSum - riserCap, corrBudget, ref riserRooms, ref rooms);
                }
            }

            // cal9：服务区判定（spec「WP4 小区域与服务房」第 3/4 条）——
            // 普通房面积占比 < 40% 的区不再假装是办公区：主题改 Utilities/Infrastructure（地面/墙裙/光温跟着换），
            // 语法改 gallery/cubicle，允许 Storage 占比高；但必须留至少一间值班室（60–90㎡ 的 Normal）。
            float zonePieceArea = Mathf.Max(1f, stats.PieceArea);
            if (normalSum / zonePieceArea < ServiceZoneNormalShare)
            {
                Zone z0 = plan.ZoneRegions[zoneIndex];
                z0.Theme = rng.Next(2) == 0 ? FloorTheme.Utilities : FloorTheme.Infrastructure;
                z0.Grammar = rng.Next(2) == 0 ? "gallery" : "cubicle";
                plan.ZoneRegions[zoneIndex] = z0;
                stats.ServiceZone = true;
                EnsureDutyRoom(plan, roomsStart, ref rooms);
                ClassifyZoneRooms(plan, roomsStart, corridorStart,
                    out normalRooms, out normalSum, out riserRooms, out riserSum,
                    out storageRooms, out storageSum, out withFrontage);
            }

            stats.Rooms = rooms;
            stats.Corridors = corridors;
            stats.CoveredArea = covered;
            stats.SkippedArea = skipped;
            stats.Risers = riserRooms;
            stats.RiserArea = riserSum;
            stats.Storages = storageRooms;
            stats.StorageArea = storageSum;
            stats.NormalArea = normalSum;
            stats.CorridorsPerZone = zoneCorridors;
            stats.RoomsWithFrontage = withFrontage;
            stats.FrontageRatio = normalRooms > 0 ? withFrontage / (float)normalRooms : 0f;
            stats.MainBands = mainBands;
            stats.SubBands = subBands;
            stats.MainSegments = mainSegments;
            stats.MainLongestShare = mainLongestShare;
            stats.MainBendDeg = mainBendDeg;
            stats.CorridorFirst = corridorStart;
            stats.RoomFirst = roomsStart;
        }

        // ================================================================ 地标大厅

        static bool TryPlaceHall(List<Vector2[]> pieces, List<AnchorEdge> anchors, FacilityKind kind, out HallPlacement placement)
        {
            placement = default;
            if (pieces == null || pieces.Count == 0) return false;

            Vector2 dims = LandmarkFootprint(kind);

            // A. 完整落在一块凸块内：沿最长共享边（边界走廊）以内侧 2m 步长滑动。
            float[] scales = { 1f, 0.95f, 0.92f };
            for (int s = 0; s < scales.Length; s++)
            {
                float shortSide = dims.x * scales[s];
                float longSide = dims.y * scales[s];
                HallPlacement full;
                if (TryAnchoredFull(pieces, anchors, shortSide, longSide, out full))
                {
                    placement = full;
                    return true;
                }
            }

            // B. 没有可贴的边界走廊时，放区域重心。
            Vector2 center = WeightedCenter(pieces);
            for (int rot = 0; rot < 2; rot++)
            {
                Vector2 dir = rot == 0 ? Vector2.right : Vector2.up;
                Vector2[] outline = PolyGeom.OrientedRectPoly(center, dir, dims.y, dims.x);
                if (ContainingPiece(pieces, outline) >= 0)
                {
                    placement = MakePlacement(outline, dir, Vector2.zero, true, dims.x, dims.y);
                    return true;
                }
            }

            // B2. 区域里没有可贴的边界走廊、重心又落在让边残条上时，按 2m 网格扫一遍 bbox 找完整落点。
            for (int s = 0; s < scales.Length; s++)
            {
                float shortSide = dims.x * scales[s];
                float longSide = dims.y * scales[s];
                HallPlacement scan;
                if (TryScanFull(pieces, shortSide, longSide, out scan))
                {
                    placement = scan;
                    return true;
                }
            }

            // C. 兜底：挑"落在区内面积最大"的位置，之后按凸块裁成碎片。
            HallPlacement partial = default;
            float bestCover = 0f;
            for (int s = 0; s < scales.Length; s++)
            {
                float shortSide = dims.x * scales[s];
                float longSide = dims.y * scales[s];
                for (int ai = 0; ai < anchors.Count; ai++)
                {
                    AnchorEdge e = anchors[ai];
                    if (e.Length < 1e-3f) continue;
                    Vector2 u = (e.B - e.A) / e.Length;
                    Vector2 mid = (e.A + e.B) * 0.5f;
                    for (int rot = 0; rot < 2; rot++)
                    {
                        float along = rot == 0 ? longSide : shortSide;
                        float depth = rot == 0 ? shortSide : longSide;
                        float maxT = Mathf.Max(0f, e.Length * 0.5f - along * 0.5f);
                        for (int ti = 0; ti < 3; ti++)
                        {
                            float t = ti == 0 ? 0f : (ti == 1 ? maxT : -maxT);
                            Vector2 c = mid + u * t + e.Inward * (depth * 0.5f);
                            Vector2 dir = rot == 0 ? u : e.Inward;
                            Vector2[] outline = PolyGeom.OrientedRectPoly(c, dir, longSide, shortSide);
                            float cover = InsideArea(pieces, outline) / Mathf.Max(1f, PolyGeom.Area(outline));
                            if (cover > bestCover)
                            {
                                bestCover = cover;
                                partial = MakePlacement(outline, dir, -e.Inward, false, shortSide, longSide);
                            }
                        }
                    }
                }
                for (int rot = 0; rot < 2; rot++)
                {
                    Vector2 dir = rot == 0 ? Vector2.right : Vector2.up;
                    Vector2[] outline = PolyGeom.OrientedRectPoly(center, dir, longSide, shortSide);
                    float cover = InsideArea(pieces, outline) / Mathf.Max(1f, PolyGeom.Area(outline));
                    if (cover > bestCover)
                    {
                        bestCover = cover;
                        partial = MakePlacement(outline, dir, Vector2.zero, false, shortSide, longSide);
                    }
                }
            }
            if (bestCover > 0.05f)
            {
                partial.FullyInside = false;
                placement = partial;
                return true;
            }
            return false;
        }

        static bool TryAnchoredFull(List<Vector2[]> pieces, List<AnchorEdge> anchors,
            float shortSide, float longSide, out HallPlacement placement)
        {
            placement = default;
            for (int ai = 0; ai < anchors.Count; ai++)
            {
                AnchorEdge e = anchors[ai];
                if (e.Length < BoundaryAttach) continue;
                Vector2 u = (e.B - e.A) / e.Length;
                Vector2 mid = (e.A + e.B) * 0.5f;

                for (int rot = 0; rot < 2; rot++)
                {
                    float along = rot == 0 ? longSide : shortSide;
                    float depth = rot == 0 ? shortSide : longSide;
                    if (along > e.Length + 0.01f) continue;

                    float maxT = Mathf.Max(0f, e.Length * 0.5f - along * 0.5f);
                    int steps = Mathf.CeilToInt(maxT / 2f);
                    for (int k = 0; k <= steps; k++)
                    {
                        for (int sign = 0; sign <= 1; sign++)
                        {
                            if (k == 0 && sign == 1) continue;
                            float t = sign == 0 ? k * 2f : -k * 2f;
                            if (Mathf.Abs(t) > maxT + 0.01f) continue;

                            Vector2 center = mid + u * t + e.Inward * (depth * 0.5f);
                            Vector2 dir = rot == 0 ? u : e.Inward;
                            Vector2[] outline = PolyGeom.OrientedRectPoly(center, dir, longSide, shortSide);
                            if (ContainingPiece(pieces, outline) < 0) continue;

                            placement = MakePlacement(outline, dir, -e.Inward, true, shortSide, longSide);
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        static HallPlacement MakePlacement(Vector2[] outline, Vector2 dir, Vector2 open, bool fullyInside,
            float shortSide, float longSide)
        {
            HallPlacement hp = default;
            hp.Outline = outline;
            hp.Dir = dir;
            hp.Open = open;
            hp.HasOpen = open.sqrMagnitude > 0.25f;
            hp.FullyInside = fullyInside;
            hp.ShortSide = shortSide;
            hp.LongSide = longSide;
            return hp;
        }

        /// <summary>在区域 bbox 里按 2m 网格扫"完整落在一块凸块内"的大厅位置，取离凸块边最远的那一个。</summary>
        static bool TryScanFull(List<Vector2[]> pieces, float shortSide, float longSide, out HallPlacement placement)
        {
            placement = default;
            if (pieces == null || pieces.Count == 0) return false;
            RectF b = PolyGeom.BoundsOf(pieces[0]);
            for (int i = 1; i < pieces.Count; i++)
            {
                RectF p = PolyGeom.BoundsOf(pieces[i]);
                float x0 = Mathf.Min(b.X, p.X);
                float y0 = Mathf.Min(b.Y, p.Y);
                b = new RectF(x0, y0, Mathf.Max(b.XMax, p.XMax) - x0, Mathf.Max(b.YMax, p.YMax) - y0);
            }

            bool found = false;
            float bestClear = -1f;
            Vector2 bestCenter = Vector2.zero;
            Vector2 bestDir = Vector2.right;
            float bestAlong = longSide;
            float bestPerp = shortSide;
            for (int rot = 0; rot < 2; rot++)
            {
                float sx = rot == 0 ? longSide : shortSide;
                float sy = rot == 0 ? shortSide : longSide;
                Vector2 dir = rot == 0 ? Vector2.right : Vector2.up;
                for (float x = b.X + sx * 0.5f; x <= b.XMax - sx * 0.5f; x += 2f)
                {
                    for (float y = b.Y + sy * 0.5f; y <= b.YMax - sy * 0.5f; y += 2f)
                    {
                        Vector2 center = new Vector2(x, y);
                        Vector2[] outline = PolyGeom.OrientedRectPoly(center, dir, sx, sy);
                        int idx = ContainingPiece(pieces, outline);
                        if (idx < 0) continue;
                        float clear = float.MaxValue;
                        for (int v = 0; v < outline.Length; v++)
                        {
                            float d = PolyGeom.DistanceToEdge(pieces[idx], outline[v]);
                            if (d < clear) clear = d;
                        }
                        if (!found || clear > bestClear)
                        {
                            found = true;
                            bestClear = clear;
                            bestCenter = center;
                            bestDir = dir;
                            bestAlong = sx;
                            bestPerp = sy;
                        }
                    }
                }
            }
            if (!found) return false;
            Vector2[] final = PolyGeom.OrientedRectPoly(bestCenter, bestDir, bestAlong, bestPerp);
            placement = MakePlacement(final, bestDir, Vector2.zero, true,
                Mathf.Min(bestAlong, bestPerp), Mathf.Max(bestAlong, bestPerp));
            return true;
        }

        static int ContainingPiece(List<Vector2[]> pieces, Vector2[] rect)
        {
            if (rect == null || rect.Length < 3) return -1;
            Vector2 center = PolyGeom.Centroid(rect);
            for (int i = 0; i < pieces.Count; i++)
            {
                Vector2[] p = pieces[i];
                bool all = PolyGeom.Contains(p, center);
                for (int k = 0; k < rect.Length && all; k++)
                    if (!PolyGeom.Contains(p, rect[k])) all = false;
                if (all) return i;
            }
            return -1;
        }

        /// <summary>短边 &gt; 20m 的大厅加 U 形环廊（3.6m），开口朝那条边界走廊。</summary>
        static List<Vector2[]> AddRing(FloorPlan plan, Frame frame, List<Vector2[]> pieces, HallPlacement hall,
            ref float covered, ref int corridors, out int firstRingIndex)
        {
            firstRingIndex = -1;
            List<Vector2[]> result = pieces;
            Vector2 open = hall.Open;
            if (open.sqrMagnitude < 0.25f) return result;
            open = open.normalized;
            Vector2 away = -open;

            Vector2 u = hall.Dir.sqrMagnitude > 1e-8f ? hall.Dir.normalized : Vector2.right;
            Vector2 v = new Vector2(-u.y, u.x);

            float halfLong = hall.LongSide * 0.5f;
            float halfShort = hall.ShortSide * 0.5f;
            Vector2 center = PolyGeom.Centroid(hall.Outline);

            List<Vector2[]> strips = new List<Vector2[]>();
            if (Mathf.Abs(Vector2.Dot(u, away)) > 0.5f)
            {
                // 长轴朝着边界：开口是短边，环廊包"远端短边 + 两条长边"。
                strips.Add(PolyGeom.OrientedRectPoly(center + away * (halfLong + RingWidth * 0.5f), v,
                    hall.ShortSide + RingWidth * 2f, RingWidth));
                strips.Add(PolyGeom.OrientedRectPoly(center + v * (halfShort + RingWidth * 0.5f), u,
                    hall.LongSide, RingWidth));
                strips.Add(PolyGeom.OrientedRectPoly(center - v * (halfShort + RingWidth * 0.5f), u,
                    hall.LongSide, RingWidth));
            }
            else
            {
                // 长边朝着边界：开口是长边，环廊包"远端长边 + 两条短边"。
                strips.Add(PolyGeom.OrientedRectPoly(center + away * (halfShort + RingWidth * 0.5f), u,
                    hall.LongSide + RingWidth * 2f, RingWidth));
                strips.Add(PolyGeom.OrientedRectPoly(center + u * (halfLong + RingWidth * 0.5f), v,
                    hall.ShortSide, RingWidth));
                strips.Add(PolyGeom.OrientedRectPoly(center - u * (halfLong + RingWidth * 0.5f), v,
                    hall.ShortSide, RingWidth));
            }

            for (int si = 0; si < strips.Count; si++)
            {
                Vector2[] strip = EnsureCcw(strips[si]);
                List<Vector2[]> frags = new List<Vector2[]>();
                for (int i = 0; i < result.Count; i++)
                {
                    Vector2[] f = PolyGeom.ClipConvex(result[i], strip);
                    if (f == null || f.Length < 3) continue;
                    if (PolyGeom.Area(f) < MinCorridorArea) continue;
                    frags.Add(f);
                }
                if (frags.Count == 0) continue;

                result = SubtractAll(result, strip);
                for (int i = 0; i < frags.Count; i++)
                {
                    if (firstRingIndex < 0) firstRingIndex = plan.Corridors.Count;
                    Vector2 localDir = Mathf.Abs(Vector2.Dot(u, strip[1] - strip[0])) >= Mathf.Abs(Vector2.Dot(v, strip[1] - strip[0]))
                        ? u : v;
                    Vector2 worldDir = frame.DirToWorld(localDir);
                    AddCorridor(plan, TransformPoly(frags[i], frame, false), worldDir, CorridorRole.LandmarkRing, false);
                    covered += PolyGeom.Area(frags[i]);
                    corridors++;
                }
            }
            return result;
        }

        // ================================================================ 区内走廊（带网）

        /// <summary>一条待提交的走廊片（局部系轮廓 + 方向 + 等级）。</summary>
        struct CorridorCarve
        {
            public Vector2[] Outline;
            public Vector2 Dir;
            public CorridorRole Role;
            public bool Main;
        }

        /// <summary>折点节点的方边长（m）：两段折线在这里并成一个 5×5 的节点，保证连通、无破面。</summary>
        public const float MainNodeSize = 5f;

        /// <summary>
        /// cal6：主街改成**折线**（2–3 段，折点带 5×5m 节点，段间夹角 12°–35°），
        /// 平行支廊改成"主街切出来的子块各自铺"——每个子块用自己的最长边方向、间距 20–26m，
        /// 不再全区统一网格、也不再有一套垂直带贯穿全区。
        /// 主街首末段各沿自身方向外伸 6m 穿过区域边界，保证真正接到边界走廊/过渡带上；
        /// 每一段（以及每个节点、每条支廊）都单独裁到"剩余凸块"，所以走廊片天然互不重叠。
        /// </summary>
        static List<Vector2[]> AddCorridorNet(FloorPlan plan, Frame frame, List<Vector2[]> pieces,
            List<Vector2[]> boundaries, List<AnchorEdge> anchors, System.Random rng, float spacing, float subWidth, float mainWidth,
            ref float covered, ref int corridors, ref int zoneCorridors,
            out int mainBands, out int subBands, out int mainSegments, out float mainLongestShare, out float mainBendDeg)
        {
            mainBands = 0;
            subBands = 0;
            mainSegments = 0;
            mainLongestShare = 0f;
            mainBendDeg = 0f;
            if (pieces == null || pieces.Count == 0) return pieces;
            RectF bounds = UnionBounds(pieces);
            if (bounds.W < 1e-3f || bounds.H < 1e-3f) return pieces;

            float area = 0f;
            for (int i = 0; i < pieces.Count; i++) area += PolyGeom.Area(pieces[i]);
            if (area < 1f) return pieces;

            // 主轴 = 局部 bbox 长轴（frame 已按 Zone.Yaw 对齐，所以它就是区域主轴）。
            Vector2 axisDir = bounds.W >= bounds.H ? Vector2.right : Vector2.up;
            Vector2 axisPerp = new Vector2(-axisDir.y, axisDir.x);
            float axisLen = Mathf.Max(bounds.W, bounds.H);
            float crossSpan = Mathf.Min(bounds.W, bounds.H);
            Vector2 center = bounds.Center;

            // cal9：小区域（<2600㎡）不出主街 —— 主街 + 带网同时切会把剩余形状全啃成楔形
            // （cal6 的 seed1 z4 只剩 1 间普通房）。这里只沿"该区最长的共享边"铺 1–2 条 2.7m 带。
            if (area < SmallZoneArea)
            {
                List<CorridorCarve> smallCarves = new List<CorridorCarve>();
                float smallCarved = 0f;
                List<Vector2[]> smallWork = CarveSmallZoneBands(smallCarves, pieces, boundaries, axisDir,
                    spacing, subWidth, area, ref smallCarved);
                subBands = smallCarves.Count;
                for (int i = 0; i < smallCarves.Count; i++)
                {
                    CorridorCarve c = smallCarves[i];
                    AddCorridor(plan, TransformPoly(c.Outline, frame, false), frame.DirToWorld(c.Dir), c.Role, c.Main);
                    covered += PolyGeom.Area(c.Outline);
                    corridors++;
                    zoneCorridors++;
                }
                return smallWork;
            }

            // cal6：小区域（<2600㎡）里 4.8m 主街会把整区切碎成斜条，宽度收到 3.6m（仍在 ZoneMain 帧口径 ±1.5 内）。
            float mainW = mainWidth;
            float nodeSize = MainNodeSize * 1.4f;
            List<CorridorCarve> carves = new List<CorridorCarve>();
            float carvedArea = 0f;
            List<Vector2[]> work = pieces;

            // ---- 1. 主街：2 或 3 段折线，折点在区内偏中心、横向偏移 15–25% 区宽 ----
            // 折点横移量由"目标转角"反算：单段偏移 o 与半轴长 h 满足 转角 = 2·atan(o/h)，
            // 所以先取 12°–34° 的目标角，再夹到"15–25% 区宽"范围内（薄区里夹角会略小，测试按实测值断言）。
            float halfSpan = axisLen * 0.5f;
            float offsetCap = Mathf.Min(Mathf.Max(crossSpan * 0.42f, halfSpan * 0.12f), halfSpan * 0.55f);
            if (offsetCap < 2.5f) offsetCap = 2.5f;
            int segCount = 2 + rng.Next(2);
            List<Vector2> pts = BuildMainPath(center, axisDir, axisPerp, axisLen, halfSpan, offsetCap, rng, segCount);

            // 首末段各外伸 6m（这段在区域外，被裁剪吃掉），保证折线真的顶到区域边界上。
            Vector2 firstDir = (pts[1] - pts[0]).sqrMagnitude > 1e-8f ? (pts[1] - pts[0]).normalized : axisDir;
            pts[0] -= firstDir * 6f;
            int lastIdx = pts.Count - 1;
            Vector2 endDir = (pts[lastIdx] - pts[lastIdx - 1]).sqrMagnitude > 1e-8f
                ? (pts[lastIdx] - pts[lastIdx - 1]).normalized
                : axisDir;
            pts[lastIdx] += endDir * 6f;

            // 几何指标：段长扣掉外伸的 6m；转折角取相邻段夹角的最大值。
            float longestSeg = 0f;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                float len = Vector2.Distance(pts[i], pts[i + 1]);
                if (i == 0) len -= 6f;
                if (i + 2 == pts.Count) len -= 6f;
                len = Mathf.Max(1f, len);
                if (len > longestSeg) longestSeg = len;
            }
            for (int i = 1; i + 1 < pts.Count; i++)
            {
                Vector2 d0 = (pts[i] - pts[i - 1]).normalized;
                Vector2 d1 = (pts[i + 1] - pts[i]).normalized;
                float bend = Mathf.Acos(Mathf.Clamp(Vector2.Dot(d0, d1), -1f, 1f)) * Mathf.Rad2Deg;
                if (bend > mainBendDeg) mainBendDeg = bend;
            }
            mainLongestShare = axisLen > 1e-3f ? longestSeg / axisLen : 0f;
            mainSegments = pts.Count - 1;

            for (int i = 0; i + 1 < pts.Count; i++)
            {
                Vector2 a = pts[i];
                Vector2 b = pts[i + 1];
                Vector2 dir = b - a;
                float len = dir.magnitude;
                if (len < 1e-3f) continue;
                dir /= len;
                Vector2 node = (a + b) * 0.5f;
                work = CarveShapeTo(carves, work,
                    EnsureCcw(PolyGeom.OrientedRectPoly(node, dir, len, mainW)),
                    dir, mainW, CorridorRole.ZoneMain, true, ref carvedArea);
            }

            // 折点节点：沿两段夹角的角平分线放一个 5×5m 的方节点，补上折角处的缺口，
            // 保证两段主街是"边对边相接"而不是只有角点相碰（4c 开门要靠这条边）。
            for (int i = 1; i + 1 < pts.Count; i++)
            {
                Vector2 d0 = (pts[i] - pts[i - 1]).sqrMagnitude > 1e-8f ? (pts[i] - pts[i - 1]).normalized : axisDir;
                Vector2 d1 = (pts[i + 1] - pts[i]).sqrMagnitude > 1e-8f ? (pts[i + 1] - pts[i]).normalized : axisDir;
                Vector2 bis = d0 + d1;
                bis = bis.sqrMagnitude > 1e-6f ? bis.normalized : axisDir;
                work = CarveShapeTo(carves, work,
                    EnsureCcw(PolyGeom.OrientedRectPoly(pts[i], bis, nodeSize, nodeSize)),
                    bis, mainW, CorridorRole.ZoneMain, true, ref carvedArea);
            }

            int mainPieces = 0;
            for (int i = 0; i < carves.Count; i++) if (carves[i].Main) mainPieces++;
            mainBands = mainPieces > 0 ? 1 : 0;
            if (mainPieces == 0)
            {
                // 极端情况（区域被斜切得几乎没有主街空间）：退回一条过中心的轴向主廊，保证分级永远成立。
                Vector2 fbDir = axisDir;
                float aMin, aMax;
                ProjectRange(pieces, fbDir, out aMin, out aMax);
                Vector2 fbCenter = fbDir * ((aMin + aMax) * 0.5f) + axisPerp * Vector2.Dot(center, axisPerp);
                work = CarveShapeTo(carves, work,
                    EnsureCcw(PolyGeom.OrientedRectPoly(fbCenter, fbDir, (aMax - aMin) + 8f, mainW)),
                    fbDir, mainW, CorridorRole.ZoneMain, true, ref carvedArea);
                mainBands = HasMain(carves) ? 1 : 0;
            }

            // ---- 2. 支廊：主街切出来的子块各用自己的最长边方向铺带，间距 20–26m ----
            float bandSpacing = Mathf.Clamp(spacing > 0.01f ? spacing : 22f, 20f, 26f);
            float budget = area * CorridorShareMax * 0.95f;
            List<Vector2[]> blocks = new List<Vector2[]>(work);
            blocks.Sort((p, q) => PolyGeom.Area(q).CompareTo(PolyGeom.Area(p)));
            int bandCount = 0;
            for (int bi = 0; bi < blocks.Count; bi++)
            {
                Vector2[] block = blocks[bi];
                if (block == null || block.Length < 3) continue;
                if (PolyGeom.Area(block) < 60f) continue;
                PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(block);
                Vector2 bdir = fit.Dir.sqrMagnitude > 1e-6f ? fit.Dir.normalized : axisDir;
                // cal6：每个子块的带方向在自身最长边基础上再偏 -6°..+6°（确定性随机），
                // 这样不同子块产出的房间朝向会分成几簇，不会整层都跟区主轴平行。
                float jitterDeg = (float)(rng.NextDouble() * 12.0 - 6.0);
                float jitterRad = jitterDeg * Mathf.Deg2Rad;
                float jc = Mathf.Cos(jitterRad), js = Mathf.Sin(jitterRad);
                bdir = new Vector2(bdir.x * jc - bdir.y * js, bdir.x * js + bdir.y * jc).normalized;
                Vector2 bperp = new Vector2(-bdir.y, bdir.x);
                float along = Mathf.Max(fit.Length, fit.Width);
                float cross = Mathf.Min(fit.Length, fit.Width);
                // cal6：间距固定 20–26m（每子块自己的局部轴），子块太窄就不铺带。
                int k = Mathf.FloorToInt(cross / bandSpacing);
                // 内部子块（四周全是别的地块、没有任何一条走廊贴边）至少给一条带，
                // 否则它的房间全都开不了门，只能整片降级成服务间。
                if (k < 1 && cross >= 14f && !TouchesCorridor(block, carves)) k = 1;
                if (k < 1) continue;
                for (int j = 0; j < k; j++)
                {
                    if (carvedArea + subWidth * (along + 2f) > budget) break;
                    // cal6：相邻两条带再各偏 ±7°（一正一负），同区里就会出现两个朝向不同的房间簇，
                    // 平面读起来不再是"一张网格纸"。
                    float bandJitter = (j % 2 == 0 ? 1f : -1f) * 7f * Mathf.Deg2Rad;
                    float bc = Mathf.Cos(bandJitter), bs = Mathf.Sin(bandJitter);
                    Vector2 bdirJ = new Vector2(bdir.x * bc - bdir.y * bs, bdir.x * bs + bdir.y * bc).normalized;
                    Vector2 bperpJ = new Vector2(-bdirJ.y, bdirJ.x);
                    Vector2 c = fit.Center + bperpJ * ((j + 0.5f) * bandSpacing - cross * 0.5f);
                    work = CarveShapeTo(carves, work,
                        EnsureCcw(PolyGeom.OrientedRectPoly(c, bdirJ, along + 2f, subWidth)),
                        bdirJ, subWidth, CorridorRole.ZoneSub, false, ref carvedArea);
                    bandCount++;
                }
            }
            // cal6：还有"离任何走廊都很远"的子块时，补一条穿心的带——否则它内部的房间四面不临街，
            // 只能成片降级成 Riser（紫色补丁）。预算仍按 20% 走廊占比封顶。
            for (int bi = 0; bi < blocks.Count; bi++)
            {
                Vector2[] block = blocks[bi];
                if (block == null || block.Length < 3) continue;
                if (PolyGeom.Area(block) < 120f) continue;
                if (FarFromCorridors(block, carves) <= bandSpacing * 1.0f) continue;
                PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(block);
                Vector2 bdir = fit.Dir.sqrMagnitude > 1e-6f ? fit.Dir.normalized : axisDir;
                Vector2 bdir2 = new Vector2(-bdir.y, bdir.x);
                float along = Mathf.Max(fit.Length, fit.Width);
                float cross = Mathf.Min(fit.Length, fit.Width);
                int j = Mathf.Max(0, Mathf.FloorToInt(cross / bandSpacing) / 2);
                if (cross > bandSpacing * 2f) j = 1;
                Vector2 c = fit.Center + bdir2 * ((j + 0.5f) * bandSpacing - cross * 0.5f);
                if (carvedArea + subWidth * (along + 2f) > budget) continue;
                work = CarveShapeTo(carves, work,
                    EnsureCcw(PolyGeom.OrientedRectPoly(c, bdir, along + 2f, subWidth)),
                    bdir, subWidth, CorridorRole.ZoneSub, false, ref carvedArea);
                bandCount++;
            }

            // cal6：走廊占比低于下限（lead 口径 <10% 加一条带）时，在还有余量的最大子块里补一条。
            if (carvedArea < CorridorShareMin * Mathf.Max(1f, area))
            {
                for (int bi = 0; bi < blocks.Count; bi++)
                {
                    Vector2[] block = blocks[bi];
                    if (block == null || block.Length < 3) continue;
                    if (PolyGeom.Area(block) < 60f) continue;
                    PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(block);
                    Vector2 bdir = fit.Dir.sqrMagnitude > 1e-6f ? fit.Dir.normalized : axisDir;
                    Vector2 bperp = new Vector2(-bdir.y, bdir.x);
                    float along = Mathf.Max(fit.Length, fit.Width);
                    if (carvedArea + subWidth * (along + 2f) > budget) continue;
                    work = CarveShapeTo(carves, work,
                        EnsureCcw(PolyGeom.OrientedRectPoly(fit.Center, bdir, along + 2f, subWidth)),
                        bdir, subWidth, CorridorRole.ZoneSub, false, ref carvedArea);
                    bandCount++;
                    if (carvedArea >= CorridorShareMin * Mathf.Max(1f, area)) break;
                }
            }

            // cal6：还有"一块走廊都不贴"的大子块时，从块心往最近的走廊片开一条 2.7m 的支廊，
            // 否则这块地长出来的房间全都四面被夹、只能整片降级成 Riser。
            // 小区域不放支廊：那点走廊预算要留给主街，否则走廊占比会顶破 20%。
            if (area >= 2600f)
            {
                for (int bi = 0; bi < blocks.Count; bi++)
                {
                    Vector2[] block = blocks[bi];
                    if (block == null || block.Length < 3) continue;
                    if (PolyGeom.Area(block) < 200f) continue;
                    if (TouchesCorridor(block, carves)) continue;
                Vector2 from = PolyGeom.Centroid(block);
                Vector2 to = from;
                float bestDist = float.MaxValue;
                for (int c = 0; c < carves.Count; c++)
                {
                    Vector2[] outline = carves[c].Outline;
                    for (int v = 0; v < outline.Length; v++)
                    {
                        float d = (outline[v] - from).sqrMagnitude;
                        if (d < bestDist) { bestDist = d; to = outline[v]; }
                    }
                }
                if (bestDist > 1e8f) continue;
                Vector2 dir = to - from;
                float len = dir.magnitude;
                if (len < 1f) continue;
                dir /= len;
                if (carvedArea + subWidth * (len + 3f) > budget) continue;
                work = CarveShapeTo(carves, work,
                    EnsureCcw(PolyGeom.OrientedRectPoly(from + dir * (len * 0.5f + 1.5f), dir, len + 3f, subWidth)),
                    dir, subWidth, CorridorRole.ZoneSub, false, ref carvedArea);
                    bandCount++;
                }
            }

            subBands = bandCount;

            for (int i = 0; i < carves.Count; i++)
            {
                CorridorCarve c = carves[i];
                AddCorridor(plan, TransformPoly(c.Outline, frame, false), frame.DirToWorld(c.Dir), c.Role, c.Main);
                covered += PolyGeom.Area(c.Outline);
                corridors++;
                zoneCorridors++;
            }
            return work;
        }

        /// <summary>
        /// cal9：小区域（&lt;2600㎡）的带网。不出主街，只沿"该区最长的共享边"（区域凸块 ↔ 边界走廊）铺
        /// 1–2 条 2.7m 带：带的外侧边正好落在那条共享边上，与边界走廊边对边相接（就近接过渡带）。
        /// 区域 &lt;1800㎡ 时只出 1 条；1800–2600㎡ 允许第 2 条（平行、往里挪一个间距）。
        /// </summary>
        static List<Vector2[]> CarveSmallZoneBands(List<CorridorCarve> carves, List<Vector2[]> pieces,
            List<Vector2[]> boundaries, Vector2 fallbackDir, float spacing, float width, float area, ref float carvedArea)
        {
            List<Vector2[]> work = pieces;
            if (work == null || work.Count == 0) return work;
            if (width < 0.5f) width = ZoneSubWidth;

            // 1. 最长共享边（区域凸块 ↔ 边界走廊）。找不到就退回"过区域中心的轴向带"。
            Vector2 dirT = fallbackDir.sqrMagnitude > 1e-6f ? fallbackDir.normalized : Vector2.right;
            Vector2 anchor = UnionBounds(work).Center;
            Vector2 inward = Vector2.zero;
            float bestLen = 0f;
            if (boundaries != null)
            {
                for (int i = 0; i < work.Count; i++)
                {
                    for (int b = 0; b < boundaries.Count; b++)
                    {
                        PolyGeom.SharedEdge? se = PolyGeom.FindSharedEdge(work[i], boundaries[b], BoundaryTol, 1f);
                        if (!se.HasValue) continue;
                        PolyGeom.SharedEdge e = se.Value;
                        if (e.Length <= bestLen) continue;
                        Vector2 d = e.End - e.Start;
                        if (d.sqrMagnitude < 1e-6f) continue;
                        Vector2 dir = d.normalized;
                        Vector2 mid = (e.Start + e.End) * 0.5f;
                        Vector2 n = new Vector2(-dir.y, dir.x);
                        if (!PolyGeom.Contains(work[i], mid + n)) n = -n;
                        if (!PolyGeom.Contains(work[i], mid + n)) continue;
                        bestLen = e.Length;
                        dirT = dir;
                        anchor = mid;
                        inward = n;
                    }
                }
            }
            bool edgeHug = bestLen > 0f && inward.sqrMagnitude > 1e-6f;
            if (!edgeHug) inward = new Vector2(-dirT.y, dirT.x);

            float lo, hi;
            ProjectRange(work, dirT, out lo, out hi);
            float length = Mathf.Max(3f, hi - lo) + 2f;
            float budget = area * CorridorShareMax * 0.95f;
            int bands = area < TightSmallZoneArea ? 1 : 2;
            float spacingEff = Mathf.Clamp(spacing > 0.01f ? spacing : 22f, 20f, 26f);

            for (int k = 0; k < bands; k++)
            {
                Vector2 bandCenter;
                if (edgeHug)
                {
                    // 外侧边贴在共享边上；第 2 条往里挪 spacingEff，仍与区域边界平行。
                    bandCenter = anchor + inward * (width * 0.5f + k * spacingEff);
                }
                else
                {
                    bandCenter = anchor + inward * (k * spacingEff - (bands - 1) * spacingEff * 0.5f);
                }
                if (carvedArea + width * length > budget) break;
                int before = carves.Count;
                work = CarveShapeTo(carves, work,
                    EnsureCcw(PolyGeom.OrientedRectPoly(bandCenter, dirT, length, width)),
                    dirT, width, CorridorRole.ZoneSub, false, ref carvedArea);
                if (carves.Count == before) continue;
            }
            return work;
        }

        /// <summary>子块顶点到最近走廊片的最大距离：判断这块地是否"离走廊太远"（内部房会全都不临街）。</summary>
        static float FarFromCorridors(Vector2[] block, List<CorridorCarve> carves)
        {
            if (carves == null || carves.Count == 0) return float.MaxValue;
            float worst = 0f;
            for (int v = 0; v < block.Length; v++)
            {
                float best = float.MaxValue;
                for (int c = 0; c < carves.Count; c++)
                {
                    Vector2[] outline = carves[c].Outline;
                    if (outline == null || outline.Length < 3) continue;
                    float d = PolyGeom.DistanceToEdge(outline, block[v]);
                    if (d < best) best = d;
                }
                if (best > worst) worst = best;
            }
            return worst;
        }

        /// <summary>
        /// cal6：生成主街折线（局部系，含首末各 6m 外伸）。2 段时转角 = 2·atan(o/h)；
        /// 3 段时按"相邻折点之间的水平跨度"反算两个折点的横移量，再实测转角，
        /// 越界（<12° 或 >35°）就退回 2 段，保证"至少一处 12°–35° 的转折"这条硬指标。
        /// </summary>
        static List<Vector2> BuildMainPath(Vector2 center, Vector2 axisDir, Vector2 axisPerp, float axisLen,
            float halfSpan, float offsetCap, System.Random rng, int segCount)
        {
            if (segCount >= 3)
            {
                List<Vector2> three = MakePathPoints(center, axisDir, axisPerp, axisLen, halfSpan, offsetCap, rng, 3);
                float bend = MaxBendDeg(three);
                if (bend >= 12f - 0.5f && bend <= 35f + 0.5f) return three;
            }
            return MakePathPoints(center, axisDir, axisPerp, axisLen, halfSpan, offsetCap, rng, 2);
        }

        static List<Vector2> MakePathPoints(Vector2 center, Vector2 axisDir, Vector2 axisPerp, float axisLen,
            float halfSpan, float offsetCap, System.Random rng, int n)
        {
            float bend1 = 12f + 22f * (float)rng.NextDouble();
            float bend2 = 12f + 22f * (float)rng.NextDouble();
            List<Vector2> pts = new List<Vector2>(4);
            if (n <= 2)
            {
                float offset1 = Mathf.Clamp(halfSpan * Mathf.Tan(bend1 * 0.5f * Mathf.Deg2Rad), 2.5f, offsetCap);
                if (rng.Next(2) == 0) offset1 = -offset1;
                pts.Add(center - axisDir * halfSpan);
                pts.Add(center + axisPerp * offset1);
                pts.Add(center + axisDir * halfSpan);
            }
            else
            {
                float third = axisLen / 3f;
                float run = Mathf.Max(1f, third);
                float offset1 = Mathf.Clamp(run * Mathf.Tan(bend1 * 0.5f * Mathf.Deg2Rad), 2.5f, offsetCap);
                float offset2 = offset1 + run * Mathf.Tan(bend2 * 0.5f * Mathf.Deg2Rad);
                offset2 = Mathf.Clamp(offset2, -offsetCap, offsetCap);
                if (rng.Next(2) == 0) offset1 = -offset1;
                if (rng.Next(2) == 0) offset2 = -offset2;
                pts.Add(center - axisDir * halfSpan);
                pts.Add(center - axisDir * (halfSpan - third) + axisPerp * offset1);
                pts.Add(center + axisDir * (halfSpan - third) + axisPerp * offset2);
                pts.Add(center + axisDir * halfSpan);
            }
            // 首末段各外伸 6m（落在区域外，被裁剪吃掉），保证折线真的顶到区域边界上。
            Vector2 firstDir = (pts[1] - pts[0]).sqrMagnitude > 1e-8f ? (pts[1] - pts[0]).normalized : axisDir;
            pts[0] -= firstDir * 6f;
            int last = pts.Count - 1;
            Vector2 endDir = (pts[last] - pts[last - 1]).sqrMagnitude > 1e-8f
                ? (pts[last] - pts[last - 1]).normalized
                : axisDir;
            pts[last] += endDir * 6f;
            return pts;
        }

        static float MaxBendDeg(List<Vector2> pts)
        {
            float best = 0f;
            for (int i = 1; i + 1 < pts.Count; i++)
            {
                Vector2 d0 = (pts[i] - pts[i - 1]).normalized;
                Vector2 d1 = (pts[i + 1] - pts[i]).normalized;
                float bend = Mathf.Acos(Mathf.Clamp(Vector2.Dot(d0, d1), -1f, 1f)) * Mathf.Rad2Deg;
                if (bend > best) best = bend;
            }
            return best;
        }

        /// <summary>所有凸块顶点在 dir 上的投影区间（局部系），用于算带长与带排布范围。</summary>
        static void ProjectRange(List<Vector2[]> pieces, Vector2 dir, out float min, out float max)
        {
            min = float.MaxValue;
            max = float.MinValue;
            for (int i = 0; i < pieces.Count; i++)
            {
                Vector2[] p = pieces[i];
                if (p == null) continue;
                for (int v = 0; v < p.Length; v++)
                {
                    float d = Vector2.Dot(p[v], dir);
                    if (d < min) min = d;
                    if (d > max) max = d;
                }
            }
            if (min > max)
            {
                min = 0f;
                max = 0f;
            }
        }

        /// <summary>局部系：这块地是否已经贴着某条走廊片（贴着就有临街面，不用再加带）。</summary>
        static bool TouchesCorridor(Vector2[] block, List<CorridorCarve> carves)
        {
            for (int i = 0; i < carves.Count; i++)
            {
                Vector2[] outline = carves[i].Outline;
                if (outline == null || outline.Length < 3) continue;
                if (PolyGeom.FindSharedEdge(block, outline, 0.05f, 1f).HasValue) return true;
            }
            return false;
        }

        /// <summary>剩余凸块里"短边够做房间（≥7.2m）"的面积占全区的比例，用来惩罚把地切成窄条的走廊方案。</summary>
        static float UsableShare(List<Vector2[]> pieces)
        {
            float total = 0f;
            float usable = 0f;
            for (int i = 0; i < pieces.Count; i++)
            {
                Vector2[] p = pieces[i];
                if (p == null || p.Length < 3) continue;
                float a = PolyGeom.Area(p);
                total += a;
                PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(p);
                if (Mathf.Min(fit.Length, fit.Width) >= MinRoomShortSide * 0.9f) usable += a;
            }
            return total > 1f ? usable / total : 0f;
        }

        /// <summary>剩余凸块里贴着走廊片（≥1.2m 共边）的面积占比：这些块切出来的房才有临街面。</summary>
        static float ServedShare(List<Vector2[]> pieces, List<CorridorCarve> carves)
        {
            if (carves == null || carves.Count == 0) return 0f;
            float total = 0f;
            float served = 0f;
            for (int i = 0; i < pieces.Count; i++)
            {
                Vector2[] p = pieces[i];
                if (p == null || p.Length < 3) continue;
                float a = PolyGeom.Area(p);
                if (a <= 0f) continue;
                total += a;
                for (int c = 0; c < carves.Count; c++)
                {
                    if (!PolyGeom.FindSharedEdge(p, carves[c].Outline, FrontageTol, FrontageMin).HasValue) continue;
                    served += a;
                    break;
                }
            }
            return total > 1f ? served / total : 0f;
        }

        /// <summary>走廊片里是否至少有一段是主廊。</summary>
        static bool HasMain(List<CorridorCarve> carves)
        {
            if (carves == null) return false;
            for (int i = 0; i < carves.Count; i++)
            {
                if (carves[i].Main) return true;
            }
            return false;
        }

        /// <summary>走廊片里有多少段贴在边界走廊轮廓上（≥2m 共边），用来给主廊方向候选打分。</summary>
        static int AttachedCount(List<CorridorCarve> carves, List<Vector2[]> boundaries)
        {
            if (carves == null || carves.Count == 0 || boundaries == null || boundaries.Count == 0) return 0;
            int n = 0;
            for (int i = 0; i < carves.Count; i++)
            {
                for (int b = 0; b < boundaries.Count; b++)
                {
                    if (boundaries[b] == null) continue;
                    if (!PolyGeom.FindSharedEdge(carves[i].Outline, boundaries[b], BoundaryTol, BoundaryAttach).HasValue) continue;
                    n++;
                    break;
                }
            }
            return n;
        }

        /// <summary>沿"排带轴"的 count 条带中心坐标（起点偏移 (k+0.5)×step，与 cal3 口径一致）。</summary>
        static List<float> BandCenters(RectF bounds, bool alongX, int count)
        {
            List<float> centers = new List<float>();
            if (count <= 0) return centers;
            float span = alongX ? bounds.H : bounds.W;
            if (span < 1e-3f) return centers;
            float step = span / count;
            float origin = alongX ? bounds.Y : bounds.X;
            for (int k = 0; k < count; k++) centers.Add(origin + (k + 0.5f) * step);
            return centers;
        }

        /// <summary>把一条带裁到区域内并记进 carves（不直接写 plan）：逐块求交、收下走廊片，再从凸块里扣掉这条带。</summary>
        static List<Vector2[]> CarveBandTo(List<CorridorCarve> carves, List<Vector2[]> pieces,
            Vector2 dir, Vector2 center, float length, float width, CorridorRole role, bool main,
            ref float carvedArea)
        {
            if (pieces.Count == 0) return pieces;
            Vector2[] bandPoly = EnsureCcw(PolyGeom.OrientedRectPoly(center, dir, length, width));
            if (bandPoly == null || bandPoly.Length < 3) return pieces;

            List<Vector2[]> next = new List<Vector2[]>(pieces.Count + 2);
            bool carved = false;

            for (int i = 0; i < pieces.Count; i++)
            {
                Vector2[] frag = PolyGeom.ClipConvex(pieces[i], bandPoly);
                if (!IsCorridorPiece(frag, dir, width))
                {
                    next.Add(pieces[i]);
                    continue;
                }

                CorridorCarve c;
                c.Outline = frag;
                c.Dir = dir;
                c.Role = role;
                c.Main = main;
                carves.Add(c);
                carvedArea += PolyGeom.Area(frag);
                carved = true;

                List<Vector2[]> rest = SubtractPoly(pieces[i], bandPoly);
                for (int r = 0; r < rest.Count; r++)
                {
                    Vector2[] piece = rest[r];
                    if (piece == null || piece.Length < 3) continue;
                    if (PolyGeom.Area(piece) < MinLeafArea) continue;
                    piece = EnsureCcw(piece);
                    // SplitByLine 出来的片本来都凸；这里仍按规格兜一层，非凸就拆成凸片。
                    if (IsConvexCcw(piece)) next.Add(piece);
                    else next.AddRange(PolyGeom.ConvexDecompose(piece));
                }
            }
            return carved ? next : pieces;
        }

        /// <summary>
        /// cal6：把任意凸形（带、折线段、节点方块）裁到区域剩余凸块上，收下走廊片，并从凸块里扣掉它。
        /// 每次只裁当前剩余凸块，所以走廊片之间天然不重叠。
        /// </summary>
        static List<Vector2[]> CarveShapeTo(List<CorridorCarve> carves, List<Vector2[]> pieces, Vector2[] shape,
            Vector2 dir, float nominalWidth, CorridorRole role, bool main, ref float carvedArea)
        {
            if (pieces == null || pieces.Count == 0) return pieces;
            if (shape == null || shape.Length < 3) return pieces;

            List<Vector2[]> next = new List<Vector2[]>(pieces.Count + 2);
            bool carved = false;

            for (int i = 0; i < pieces.Count; i++)
            {
                Vector2[] frag = PolyGeom.ClipConvex(pieces[i], shape);
                if (!IsCorridorPiece(frag, dir, nominalWidth))
                {
                    next.Add(pieces[i]);
                    continue;
                }

                CorridorCarve c;
                c.Outline = frag;
                c.Dir = dir;
                c.Role = role;
                c.Main = main;
                carves.Add(c);
                carvedArea += PolyGeom.Area(frag);
                carved = true;

                List<Vector2[]> rest = SubtractPoly(pieces[i], shape);
                for (int r = 0; r < rest.Count; r++)
                {
                    Vector2[] piece = rest[r];
                    if (piece == null || piece.Length < 3) continue;
                    if (PolyGeom.Area(piece) < MinLeafArea) continue;
                    piece = EnsureCcw(piece);
                    if (IsConvexCcw(piece)) next.Add(piece);
                    else next.AddRange(PolyGeom.ConvexDecompose(piece));
                }
            }
            return carved ? next : pieces;
        }

        /// <summary>走廊片判据：片长 ≥3m、片宽 ≥1.2m，且净宽至少到名义宽的 80%（斜切楔形挡在这里）。</summary>
        static bool IsCorridorPiece(Vector2[] poly, Vector2 dir, float nominalWidth)
        {
            if (poly == null || poly.Length < 3) return false;
            if (PolyGeom.Area(poly) < MinCorridorArea) return false;
            Vector2 perp = new Vector2(-dir.y, dir.x);
            float minWidth = Mathf.Max(MinCorridorPieceWidth, nominalWidth * 0.8f);
            // cal4：长度必须 ≥ 名义宽，否则 AddCorridor 会把 Dir 换成短边，ZoneMain 的宽度口径就不对了。
            float minLength = Mathf.Max(MinCorridorPieceLength, nominalWidth);
            return Extent(poly, dir) >= minLength
                && Extent(poly, perp) >= minWidth;
        }

        static bool IsConvexCcw(Vector2[] poly)
        {
            if (poly == null || poly.Length < 3) return false;
            float sign = 0f;
            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % poly.Length];
                Vector2 c = poly[(i + 2) % poly.Length];
                float cr = Cross(b - a, c - b);
                if (Mathf.Abs(cr) < 1e-6f) continue;
                if (sign == 0f) sign = cr;
                else if (cr * sign < 0f) return false;
            }
            return true;
        }

        // ================================================================ 房间

        static void SplitCell(List<Vector2[]> leaves, Vector2[] cell, List<Vector2[]> lines,
            float minArea, float targetMax, int depth, System.Random rng, ref float skipped)
        {
            float area = PolyGeom.Area(cell);
            if (area < MinLeafArea)
            {
                skipped += area;
                return;
            }

            if ((area <= targetMax && RoomShapeOk(cell)) || depth >= MaxSplitDepth)
            {
                leaves.Add(cell);
                return;
            }

            // cal4：贴着走廊的叶优先"垂直走廊"切（切完两半都还留着临街边），
            // 否则退回到"沿长轴最平衡切"，切出来的内排房会没有门。
            Vector2 fOrigin;
            Vector2 fDir;
            Vector2 bestOrigin;
            Vector2 dir;
            bool found;
            if (depth == 0 && TryFindFrontageCut(cell, minArea, lines, out fOrigin, out fDir))
            {
                found = true;
                bestOrigin = fOrigin;
                dir = fDir;
            }
            else
            {
                RectF b = PolyGeom.BoundsOf(cell);
                bool alongX = b.W >= b.H;
                float extent = alongX ? b.W : b.H;
                dir = alongX ? new Vector2(0f, 1f) : new Vector2(1f, 0f);
                float origin = alongX ? b.X : b.Y;
                float coord;
                found = TryFindCut(cell, minArea, false, out coord)
                    || TryFindCut(cell, minArea, true, out coord);
                bestOrigin = alongX ? new Vector2(coord, b.Y) : new Vector2(b.X, coord);
            }

            if (!found)
            {
                // 切不动就停：允许这间留着（比在叶子内部硬切出一堆小房好），尺寸不合格的由发房规则兜底。
                leaves.Add(cell);
                return;
            }

            var chosen = PolyGeom.SplitByLine(cell, bestOrigin, dir);
            if (chosen.left.Length < 3 || chosen.right.Length < 3
                || PolyGeom.Area(chosen.left) < MinLeafArea || PolyGeom.Area(chosen.right) < MinLeafArea)
            {
                leaves.Add(cell);
                return;
            }

            SplitCell(leaves, chosen.left, lines, minArea, targetMax, depth + 1, rng, ref skipped);
            SplitCell(leaves, chosen.right, lines, minArea, targetMax, depth + 1, rng, ref skipped);
        }

        /// <summary>
        /// 找一条"垂直于某条临街边"的切线：切完的两半各保留一段临街边，都能开门。
        /// 临街边 = 叶与某条走廊片/边界走廊轮廓的 ≥1.2m 共边；没有临街边的叶返回 false。
        /// </summary>
        static bool TryFindFrontageCut(Vector2[] cell, float minArea, List<Vector2[]> lines,
            out Vector2 origin, out Vector2 cutDir)
        {
            origin = Vector2.zero;
            cutDir = Vector2.right;
            if (lines == null || lines.Count == 0) return false;

            float bestLen = 0f;
            Vector2 edgeDir = Vector2.right;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i] == null || lines[i].Length < 3) continue;
                PolyGeom.SharedEdge? se = PolyGeom.FindSharedEdge(cell, lines[i], FrontageTol, FrontageMin);
                if (!se.HasValue) continue;
                Vector2 d = se.Value.End - se.Value.Start;
                if (d.sqrMagnitude < 1e-8f) continue;
                if (se.Value.Length <= bestLen) continue;
                bestLen = se.Value.Length;
                edgeDir = d.normalized;
            }
            if (bestLen < FrontageMin) return false;

            cutDir = new Vector2(-edgeDir.y, edgeDir.x);
            float min = float.MaxValue;
            float max = float.MinValue;
            for (int i = 0; i < cell.Length; i++)
            {
                float s = Vector2.Dot(cell[i], edgeDir);
                if (s < min) min = s;
                if (s > max) max = s;
            }

            float inset = Mathf.Min(3f, bestLen * 0.5f);
            float lo = min + inset;
            float hi = max - inset;
            float bestBalance = float.MaxValue;
            bool found = false;
            for (float s = lo; s <= hi; s += SplitScanStep)
            {
                Vector2 o = edgeDir * s;
                var cut = PolyGeom.SplitByLine(cell, o, cutDir);
                if (!(CanSplitInto(cut.left, minArea) && CanSplitInto(cut.right, minArea))) continue;
                float balance = Mathf.Abs(PolyGeom.Area(cut.left) - PolyGeom.Area(cut.right));
                if (balance >= bestBalance) continue;
                bestBalance = balance;
                origin = o;
                found = true;
            }
            return found;
        }

        /// <summary>
        /// 在长边 [0.25,0.75] 区间按 0.75m 步长找最平衡的合法切位。relaxed=true 时放宽到"两侧面积 ≥40㎡ 且短边 ≥2.6m"，
        /// 用来把"长边 >30m 但按严格口径切不动"的大块先切出两半，再让子块自己满足形状。
        /// </summary>
        static bool TryFindCut(Vector2[] cell, float minArea, bool relaxed, out float coord)
        {
            coord = 0f;
            RectF b = PolyGeom.BoundsOf(cell);
            bool alongX = b.W >= b.H;
            float extent = alongX ? b.W : b.H;
            Vector2 dir = alongX ? new Vector2(0f, 1f) : new Vector2(1f, 0f);
            float baseCoord = alongX ? b.X : b.Y;
            float lo = baseCoord + extent * 0.25f;
            float hi = baseCoord + extent * 0.75f;

            float bestBalance = float.MaxValue;
            bool found = false;
            int steps = Mathf.Max(1, Mathf.FloorToInt((hi - lo) / SplitScanStep));
            for (int s = 0; s <= steps; s++)
            {
                float c = lo + s * SplitScanStep;
                if (c > hi) break;
                Vector2 o = alongX ? new Vector2(c, b.Y) : new Vector2(b.X, c);
                var cut = PolyGeom.SplitByLine(cell, o, dir);
                bool ok = relaxed
                    ? (CanSplitIntoRelaxed(cut.left, minArea) && CanSplitIntoRelaxed(cut.right, minArea))
                    : (CanSplitInto(cut.left, minArea) && CanSplitInto(cut.right, minArea));
                if (!ok) continue;
                float balance = Mathf.Abs(PolyGeom.Area(cut.left) - PolyGeom.Area(cut.right));
                if (balance >= bestBalance) continue;
                bestBalance = balance;
                coord = c;
                found = true;
            }
            return found;
        }

        /// <summary>
        /// cal4 收尾：形状不合格的叶子（长边 >30m、长宽比 >3、短边不到可住下限）再切一刀。
        /// 允许 [0.05,0.95] 的偏切，把切下来的窄条按服务间（Riser）发；优先保住大的一侧。
        /// </summary>
        static void ShapeTrim(List<Vector2[]> leaves)
        {
            if (leaves == null || leaves.Count == 0) return;
            for (int pass = 0; pass < 2; pass++)
            {
                bool changed = false;
                List<Vector2[]> next = new List<Vector2[]>(leaves.Count + 4);
                for (int i = 0; i < leaves.Count; i++)
                {
                    Vector2[] cell = leaves[i];
                    if (cell == null || cell.Length < 3) continue;
                    float area = PolyGeom.Area(cell);
                    if (area < MinLeafArea)
                    {
                        next.Add(cell);
                        continue;
                    }
                    if (area < MinNormalRoomArea || RoomShapeOk(cell))
                    {
                        next.Add(cell);
                        continue;
                    }

                    PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(cell);
                    Vector2 dir = fit.Dir.sqrMagnitude > 1e-6f ? fit.Dir.normalized : Vector2.right;

                    Vector2[] bestRoom = null;
                    Vector2[] bestRest = null;
                    float bestRoomArea = 0f;
                    for (int axis = 0; axis < 2; axis++)
                    {
                        Vector2 axisDir = axis == 0 ? dir : new Vector2(-dir.y, dir.x);
                        float min, max;
                        ProjectOne(cell, axisDir, out min, out max);
                        float extent = max - min;
                        if (extent < 3f) continue;

                        for (float t = 0.05f; t <= 0.95f + 1e-4f; t += 0.02f)
                        {
                            float coord = min + extent * t;
                            Vector2 o = axisDir * coord;
                            Vector2[] left = PolyGeom.ClipHalfPlane(cell, o, o + axisDir);
                            Vector2[] right = PolyGeom.ClipHalfPlane(cell, o, o - axisDir);
                            if (left == null || right == null || left.Length < 3 || right.Length < 3) continue;

                            for (int side = 0; side < 2; side++)
                            {
                                Vector2[] room = EnsureCcw(side == 0 ? left : right);
                                Vector2[] rest = EnsureCcw(side == 0 ? right : left);
                                float ra = PolyGeom.Area(room);
                                float sa = PolyGeom.Area(rest);
                                if (ra < MinNormalRoomArea || sa < MinLeafArea) continue;
                                if (!RoomShapeOk(room)) continue;
                                if (!IsServiceLeaf(rest) && !RoomShapeOk(rest)) continue;
                                if (ra <= bestRoomArea) continue;
                                bestRoomArea = ra;
                                bestRoom = room;
                                bestRest = rest;
                            }
                        }
                    }

                    if (bestRoom == null)
                    {
                        next.Add(cell);
                        continue;
                    }
                    next.Add(bestRoom);
                    next.Add(bestRest);
                    changed = true;
                }
                leaves.Clear();
                leaves.AddRange(next);
                if (!changed) break;
            }
        }

        /// <summary>单个多边形的投影区间。</summary>
        static void ProjectOne(Vector2[] poly, Vector2 dir, out float min, out float max)
        {
            min = float.MaxValue;
            max = float.MinValue;
            if (poly != null)
            {
                for (int i = 0; i < poly.Length; i++)
                {
                    float d = Vector2.Dot(poly[i], dir);
                    if (d < min) min = d;
                    if (d > max) max = d;
                }
            }
            if (min > max)
            {
                min = 0f;
                max = 0f;
            }
        }

        static bool CanSplitIntoRelaxed(Vector2[] poly, float minArea)
        {
            if (poly == null || poly.Length < 3) return false;
            float floor = Mathf.Max(Mathf.Min(minArea, MinNormalRoomArea * 0.75f), 40f);
            if (PolyGeom.Area(poly) < floor) return false;
            PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(poly);
            return Mathf.Min(fit.Length, fit.Width) >= MinNormalRoomWidth;
        }

        /// <summary>
        /// 候选房间的合法性（cal4）：面积 ≥ 档位下限（不低于 56㎡）、短边 ≥ 8m、长边 ≤ 30m、长宽比 ≤ 3。
        /// 分裂只在"两侧都合法"的切位上允许，这样叶子一开始就落在可住尺度上，不再靠最后的兜底降级。
        /// </summary>
        static bool CanBeRoom(Vector2[] poly, float minArea)
        {
            if (poly == null || poly.Length < 3) return false;
            float floor = Mathf.Max(minArea, MinNormalRoomArea);
            if (PolyGeom.Area(poly) < floor) return false;
            return RoomShapeOk(poly);
        }

        /// <summary>切分候选的放宽判据：只要求"两侧面积够、短边 ≥2.6m"，形状由递归继续修。</summary>
        static bool CanSplitInto(Vector2[] poly, float minArea)
        {
            if (poly == null || poly.Length < 3) return false;
            float floor = Mathf.Max(minArea, MinNormalRoomArea);
            if (PolyGeom.Area(poly) < floor) return false;
            PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(poly);
            return Mathf.Min(fit.Length, fit.Width) >= MinNormalRoomWidth;
        }

        /// <summary>
        /// 房间形状是否达标（cal4）：长边 ≤30m、长宽比 ≤3，短边不小于该面积允许的下限
        /// （面积 ≥64㎡ 时就是 lead 要的 8m，小面积房间按长宽比折算，避免 56–64㎡ 的房间永远不可能合格）。
        /// </summary>
        public static bool RoomShapeOk(Vector2[] poly)
        {
            if (poly == null || poly.Length < 3) return false;
            float area = PolyGeom.Area(poly);
            if (area < MinNormalRoomArea) return false;
            PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(poly);
            // cal5：短边用内切宽度、长边/长宽比按面积三档（大房容忍更细长）。
            float shortSide = PolyGeom.InscribedWidth(poly);
            float longSide = Mathf.Max(fit.Length, fit.Width);
            if (shortSide < MinRoomShortSideFor(area) - 1e-3f) return false;
            if (longSide > MaxRoomLongSideFor(area) + 1e-3f) return false;
            return longSide <= shortSide * MaxRoomAspectFor(area) + 1e-3f;
        }

        /// <summary>
        /// 叶子兜底：净宽 &lt; 2.6m 或面积 &lt; 56㎡ 的叶子先并进相邻叶（凸包并，合并后不超区间上限）；
        /// 并不掉的保留下来，由 EmitCell 发成服务间。丢弃会留下实心补丁，比一间窄房更糟。
        /// </summary>
        static List<Vector2[]> MergeSmallLeaves(List<Vector2[]> leaves, float maxRoom)
        {
            List<Vector2[]> work = new List<Vector2[]>(leaves);
            int guard = work.Count + 8;
            bool changed = true;
            while (changed && guard-- > 0)
            {
                changed = false;
                for (int i = 0; i < work.Count; i++)
                {
                    if (!IsServiceLeaf(work[i])) continue;

                    int best = -1;
                    Vector2[] merged = null;
                    float bestLen = -1f;
                    for (int j = 0; j < work.Count; j++)
                    {
                        if (i == j) continue;
                        PolyGeom.SharedEdge? se = PolyGeom.FindSharedEdge(work[i], work[j], BoundaryTol, 0.5f);
                        if (!se.HasValue) continue;
                        if (se.Value.Length <= bestLen) continue;
                        Vector2[] m = TryMergeConvex(work[i], work[j], se.Value.Length);
                        if (m == null) continue;
                        if (PolyGeom.Area(m) > maxRoom * 1.2f) continue;   // 并完超过 1.2×Max 就找下一个邻叶
                        if (!RoomShapeOk(m)) continue;                     // cal4：并完必须还是可住的形状
                        if (StealsFromLeaves(m, work, i, j)) continue;      // cal8：凸包不能吞掉第三块叶子的面积
                        bestLen = se.Value.Length;
                        best = j;
                        merged = m;
                    }
                    if (best < 0) continue;

                    work[i] = merged;
                    work.RemoveAt(best);
                    changed = true;
                    break;
                }
            }
            return work;
        }

        /// <summary>叶子至少有一条边贴着某条走廊/边界走廊（≥1.2m 共边），也就是能开门。</summary>
        static bool HasFrontage(Vector2[] leaf, List<Vector2[]> lines)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (PolyGeom.FindSharedEdge(leaf, lines[i], FrontageTol, FrontageMin).HasValue) return true;
            }
            return false;
        }

        /// <summary>
        /// cal4：把"四面被别的房围住、开不了门"的叶并进相邻的临街叶（凸且守形状才并，面积上限 2×Max）。
        /// 这样临街率靠结构解决，而不是放宽统计口径。
        /// </summary>
        static List<Vector2[]> MergeNonFronting(List<Vector2[]> leaves, List<Vector2[]> lines)
        {
            if (lines.Count == 0) return leaves;
            List<Vector2[]> work = new List<Vector2[]>(leaves);
            float cap = GrandRoomMax * 2f;
            int guard = work.Count + 8;
            bool changed = true;
            while (changed && guard-- > 0)
            {
                changed = false;
                for (int i = 0; i < work.Count; i++)
                {
                    if (HasFrontage(work[i], lines)) continue;

                    int best = -1;
                    Vector2[] merged = null;
                    float bestScore = -1f;
                    for (int j = 0; j < work.Count; j++)
                    {
                        if (i == j) continue;
                        PolyGeom.SharedEdge? se = PolyGeom.FindSharedEdge(work[i], work[j], FrontageTol, FrontageMin);
                        if (!se.HasValue) continue;
                        Vector2[] m = TryMergeConvex(work[i], work[j], se.Value.Length);
                        if (m == null) continue;
                        if (PolyGeom.Area(m) > cap) continue;
                        if (!RoomShapeOk(m)) continue;
                        if (StealsFromLeaves(m, work, i, j)) continue;      // cal8：不许凸包吞第三块叶
                        // 优先并进临街叶（一步到位）；实在没有临街邻居时，退而并入另一个内部叶，
                        // 让"内部的内部"逐圈并到外圈，最终由外圈带回临街面。
                        float score = se.Value.Length + (HasFrontage(work[j], lines) ? 100f : 0f);
                        if (score <= bestScore) continue;
                        bestScore = score;
                        best = j;
                        merged = m;
                    }
                    if (best < 0) continue;

                    work[best] = merged;
                    work.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
            // cal5：并完仍开不了门、面积又小的叶，优先塞进任意相邻叶（哪怕邻居也开不了门）——
            // 链式合并最终会并到某个临街大房里，比留一堆紫色小碎块好。上限 400㎡，防止并出巨无霸。
            changed = true;
            guard = work.Count + 8;
            while (changed && guard-- > 0)
            {
                changed = false;
                for (int i = 0; i < work.Count; i++)
                {
                    if (HasFrontage(work[i], lines)) continue;
                    if (PolyGeom.Area(work[i]) >= 150f) continue;

                    int best = -1;
                    Vector2[] merged = null;
                    float bestLen = 0f;
                    for (int j = 0; j < work.Count; j++)
                    {
                        if (i == j) continue;
                        PolyGeom.SharedEdge? se = PolyGeom.FindSharedEdge(work[i], work[j], FrontageTol, FrontageMin);
                        if (!se.HasValue) continue;
                        if (se.Value.Length <= bestLen) continue;
                        Vector2[] m = TryMergeConvex(work[i], work[j], se.Value.Length);
                        if (m == null) continue;
                        if (PolyGeom.Area(m) > GrandRoomMax) continue;
                        if (!RoomShapeOk(m)) continue;
                        if (StealsFromLeaves(m, work, i, j)) continue;      // cal8
                        bestLen = se.Value.Length;
                        best = j;
                        merged = m;
                    }
                    if (best < 0) continue;

                    work[best] = merged;
                    work.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
            return work;
        }

        /// <summary>
        /// 发房之后的最后一道临街兜底：把仍然开不了门的普通房并进相邻的临街普通房。
        /// 房间轮廓都是世界系凸多边形，直接凸包并（`TryMergeConvex` 保证并出来还是凸的）。
        /// </summary>
        static int MergeRoomsForFrontage(FloorPlan plan, Frame frame, int roomsStart, int corridorStart,
            List<Vector2[]> boundaries, ref int risers, ref float riserArea)
        {
            List<Vector2[]> lines = WorldFrontageLines(plan, frame, corridorStart, boundaries);
            int mergedCount = 0;
            int guard = plan.Rooms.Count - roomsStart + 8;
            bool changed = true;
            while (changed && guard-- > 0)
            {
                changed = false;
                for (int i = roomsStart; i < plan.Rooms.Count; i++)
                {
                    if (plan.Rooms[i].Type != RoomType.Normal) continue;
                    if (HasFrontage(plan.Rooms[i].Outline, lines)) continue;
                    int best = -1;
                    Vector2[] merged = null;
                    float bestScore = 0f;
                    for (int j = roomsStart; j < plan.Rooms.Count; j++)
                    {
                        if (i == j) continue;
                        if (plan.Rooms[j].Type != RoomType.Normal) continue;
                        if (plan.Rooms[j].Facility != FacilityKind.Office) continue;
                        PolyGeom.SharedEdge? se = PolyGeom.FindSharedEdge(plan.Rooms[i].Outline,
                            plan.Rooms[j].Outline, FrontageTol, FrontageMin);
                        if (!se.HasValue) continue;
                        // 临街的邻房优先（并完这间就有门可开），其次看共边长。
                        float score = se.Value.Length + (HasFrontage(plan.Rooms[j].Outline, lines) ? 100f : 0f);
                        if (score <= bestScore) continue;
                        Vector2[] m = TryMergeConvex(plan.Rooms[i].Outline, plan.Rooms[j].Outline, se.Value.Length);
                        if (m == null) continue;
                        if (PolyGeom.Area(m) > GrandRoomMax * 2f) continue;
                        if (!RoomShapeOk(m)) continue;
                        if (StealsFromRooms(plan, m, i, j, -1)) continue;   // cal8：不许凸包吞邻房/走廊
                        bestScore = score;
                        best = j;
                        merged = m;
                    }
                    if (best < 0) continue;

                    Room room = plan.Rooms[i];
                    room.Outline = merged;
                    room.Rect = PolyGeom.BoundsOf(merged);
                    plan.Rooms[i] = room;
                    plan.Rooms.RemoveAt(best);
                    mergedCount++;
                    changed = true;
                    break;
                }
            }

            // 小设备井并进邻房：cal6 的折线主街会切出一些 20–60㎡ 的斜条，直接留成 Riser
            // 会让紫色块面积超标；只要并完还是凸的、放进 [56, 400] 的形状区间，就并进邻房。
            bool absorbed = true;
            int absorbGuard = plan.Rooms.Count - roomsStart + 8;
            while (absorbed && absorbGuard-- > 0)
            {
                absorbed = false;
                for (int i = roomsStart; i < plan.Rooms.Count; i++)
                {
                    if (plan.Rooms[i].Type != RoomType.Riser) continue;
                    float small = PolyGeom.Area(plan.Rooms[i].Outline);
                    if (small > 220f) continue;
                    int best = -1;
                    Vector2[] merged = null;
                    float bestLen = 0f;
                    for (int j = roomsStart; j < plan.Rooms.Count; j++)
                    {
                        if (i == j) continue;
                        // cal6：Riser 也允许并进 Storage（杂物间本来就不止一间，并完仍是可用面积，
                        // 比留一块紫色补丁好），其余必须是普通办公房。
                        if (plan.Rooms[j].Type != RoomType.Normal && plan.Rooms[j].Type != RoomType.Storage) continue;
                        if (plan.Rooms[j].Type == RoomType.Normal && plan.Rooms[j].Facility != FacilityKind.Office) continue;
                        PolyGeom.SharedEdge? se = PolyGeom.FindSharedEdge(plan.Rooms[i].Outline,
                            plan.Rooms[j].Outline, FrontageTol, FrontageMin);
                        if (!se.HasValue) continue;
                        if (se.Value.Length <= bestLen) continue;
                        Vector2[] m = TryMergeConvex(plan.Rooms[i].Outline, plan.Rooms[j].Outline, se.Value.Length);
                        if (m == null) continue;
                        float area = PolyGeom.Area(m);
                        if (area > GrandRoomMax * 2f) continue;
                        // 并进 Storage 时不卡办公房形状（杂物间本来就是畸形边角），但面积仍要保持在 150㎡ 以内；
                        // 并进普通房则必须形状合格。
                        if (plan.Rooms[j].Type == RoomType.Storage)
                        {
                            if (area > 150f) continue;
                        }
                        else if (!RoomShapeOk(m)) continue;
                        if (StealsFromRooms(plan, m, i, j, -1)) continue;   // cal8
                        bestLen = se.Value.Length;
                        best = j;
                        merged = m;
                    }
                    if (best < 0) continue;
                    Room host = plan.Rooms[best];
                    host.Outline = merged;
                    host.Rect = PolyGeom.BoundsOf(merged);
                    plan.Rooms[best] = host;
                    plan.Rooms.RemoveAt(i);
                    risers--;
                    riserArea -= small;
                    mergedCount++;
                    absorbed = true;
                    break;
                }
            }

            // 收尾：还开不了门的普通房（四面被别的房夹住、凸包并不掉）分流。
            // cal5：大房（≥150㎡）不降级——留一间进不去的正常房，也比整层一片紫色补丁好；
            // 有临街面、又不是纯碎条的畸形小间降成 Storage（杂物间，4c 当正常房开门）；
            // 只有 <12㎡ 或内切 <2.6m 的碎条才降成 Riser（设备井）。
            for (int i = roomsStart; i < plan.Rooms.Count; i++)
            {
                Room r = plan.Rooms[i];
                if (r.Type != RoomType.Normal) continue;
                if (r.Facility != FacilityKind.Office) continue;    // 地标大厅不降级
                if (HasFrontage(r.Outline, lines)) continue;
                float area = PolyGeom.Area(r.Outline);
                if (area >= 150f) continue;
                // 这条路径处理的是"开不了门"的尾房；Storage 只收有临街面的畸形间，
                // 所以开不了门的只能降级成占位服务间（4c 不给它开门）。
                r.Type = RoomType.Riser;
                r.Facility = FacilityKind.Riser;
                plan.Rooms[i] = r;
                risers++;
                riserArea += area;
            }
            return mergedCount;
        }

        /// <summary>世界系：房间轮廓是否贴着本区走廊片或任一边界走廊（≥1.2m 共边）。</summary>
        static bool HasFrontage(FloorPlan plan, Vector2[] outline, int corridorStart)
        {
            for (int c = corridorStart; c < plan.Corridors.Count; c++)
            {
                Corridor cor = plan.Corridors[c];
                if (cor.Outline == null || cor.Outline.Length < 3) continue;
                if (PolyGeom.FindSharedEdge(outline, cor.Outline, FrontageTol, FrontageMin).HasValue) return true;
            }
            if (plan.ZoneBoundaries != null)
            {
                for (int b = 0; b < plan.ZoneBoundaries.Count; b++)
                {
                    Corridor bc = plan.ZoneBoundaries[b];
                    if (bc.Outline == null || bc.Outline.Length < 3) continue;
                    if (PolyGeom.FindSharedEdge(outline, bc.Outline, FrontageTol, FrontageMin).HasValue) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// cal5 兜底：Storage 面积超预算时，把最大的几间并回相邻走廊片（凸包并得下才并），
        /// 返回被吸收掉的面积（供调用方从 StorageArea 里扣）。
        /// </summary>
        static float AbsorbStorages(FloorPlan plan, int roomsStart, int corridorStart, float need,
            float corridorAreaCap, ref int storageRooms, ref int rooms)
        {
            float absorbed = 0f;
            float corrArea = 0f;
            for (int c = corridorStart; c < plan.Corridors.Count; c++)
            {
                Corridor cc = plan.Corridors[c];
                if (cc.Outline != null && cc.Outline.Length >= 3) corrArea += PolyGeom.Area(cc.Outline);
            }
            int guard = 64;
            while (absorbed < need && guard-- > 0)
            {
                int pick = -1;
                float best = 0f;
                for (int i = roomsStart; i < plan.Rooms.Count; i++)
                {
                    if (plan.Rooms[i].Type != RoomType.Storage) continue;
                    float a = PolyGeom.Area(plan.Rooms[i].Outline);
                    if (a <= best) continue;
                    best = a;
                    pick = i;
                }
                if (pick < 0) break;

                Vector2[] storage = plan.Rooms[pick].Outline;
                int bestCorridor = -1;
                Vector2[] merged = null;
                float mergedArea = 0f;
                for (int c = corridorStart; c < plan.Corridors.Count; c++)
                {
                    Corridor cor = plan.Corridors[c];
                    if (cor.Outline == null || cor.Outline.Length < 3) continue;
                    PolyGeom.SharedEdge? se = PolyGeom.FindSharedEdge(storage, cor.Outline, FrontageTol, FrontageMin);
                    if (!se.HasValue) continue;
                    Vector2[] m = TryMergeConvex(cor.Outline, storage, se.Value.Length);
                    if (m == null) continue;
                    float mA = PolyGeom.Area(m);
                    // 并回走廊会吃掉走廊预算：超了就不并（否则走廊占比会冲破 20%）。
                    if (corrArea - PolyGeom.Area(cor.Outline) + mA > corridorAreaCap) continue;
                    if (OverlapsOthers(plan, m, pick, c)) continue;
                    bestCorridor = c;
                    merged = m;
                    mergedArea = mA;
                    break;
                }
                if (bestCorridor < 0) break;

                Corridor owner = plan.Corridors[bestCorridor];
                corrArea += mergedArea - PolyGeom.Area(owner.Outline);
                owner.Outline = merged;
                owner.Rect = PolyGeom.BoundsOf(merged);
                plan.Corridors[bestCorridor] = owner;
                plan.Rooms.RemoveAt(pick);
                rooms--;
                storageRooms--;
                absorbed += best;
            }
            return absorbed;
        }

        /// <summary>
        /// cal6 兜底：Riser 面积超标时，把最大的几块并回相邻走廊片（凸包并得下、且走廊占比不破 20% 才并），
        /// 返回被吸收掉的面积。走廊吸收后那一段会变宽，但仍是一条走廊、不产生重叠。
        /// </summary>
        static float AbsorbRisers(FloorPlan plan, int roomsStart, int corridorStart, int corridorEnd, float need,
            float corridorAreaCap, ref int risers, ref int rooms)
        {
            float absorbed = 0f;
            float corrArea = 0f;
            for (int c = corridorStart; c < corridorEnd; c++)
            {
                Corridor cc = plan.Corridors[c];
                if (cc.Outline != null && cc.Outline.Length >= 3) corrArea += PolyGeom.Area(cc.Outline);
            }
            int guard = 64;
            while (absorbed < need && guard-- > 0)
            {
                int pick = -1;
                float best = 0f;
                for (int i = roomsStart; i < plan.Rooms.Count; i++)
                {
                    if (plan.Rooms[i].Type != RoomType.Riser) continue;
                    float a = PolyGeom.Area(plan.Rooms[i].Outline);
                    if (a <= best) continue;
                    best = a;
                    pick = i;
                }
                if (pick < 0) break;

                Vector2[] riser = plan.Rooms[pick].Outline;
                int bestCorridor = -1;
                Vector2[] merged = null;
                float mergedArea = 0f;
                for (int c = corridorStart; c < corridorEnd; c++)
                {
                    Corridor cor = plan.Corridors[c];
                    if (cor.Outline == null || cor.Outline.Length < 3) continue;
                    PolyGeom.SharedEdge? se = PolyGeom.FindSharedEdge(riser, cor.Outline, FrontageTol, FrontageMin);
                    if (!se.HasValue) continue;
                    Vector2[] m = TryMergeConvex(cor.Outline, riser, se.Value.Length);
                    if (m == null) continue;
                    float mA = PolyGeom.Area(m);
                    if (corrArea - PolyGeom.Area(cor.Outline) + mA > corridorAreaCap) continue;
                    if (OverlapsOthers(plan, m, pick, c)) continue;
                    bestCorridor = c;
                    merged = m;
                    mergedArea = mA;
                    break;
                }
                if (bestCorridor < 0) break;

                Corridor owner = plan.Corridors[bestCorridor];
                corrArea += mergedArea - PolyGeom.Area(owner.Outline);
                owner.Outline = merged;
                owner.Rect = PolyGeom.BoundsOf(merged);
                plan.Corridors[bestCorridor] = owner;
                plan.Rooms.RemoveAt(pick);
                rooms--;
                risers--;
                absorbed += best;
            }
            return absorbed;
        }

        /// <summary>并出来的走廊凸包是否压到了别的房或别的走廊（避免制造重叠）。</summary>
        static bool OverlapsOthers(FloorPlan plan, Vector2[] candidate, int skipRoom, int skipCorridor)
        {
            for (int i = 0; i < plan.Rooms.Count; i++)
            {
                if (i == skipRoom) continue;
                if (PolyGeom.Area(PolyGeom.IntersectConvex(candidate, plan.Rooms[i].Outline)) > 1f) return true;
            }
            for (int c = 0; c < plan.Corridors.Count; c++)
            {
                if (c == skipCorridor) continue;
                if (PolyGeom.Area(PolyGeom.IntersectConvex(candidate, plan.Corridors[c].Outline)) > 1f) return true;
            }
            return false;
        }

        static List<Vector2[]> WorldFrontageLines(FloorPlan plan, Frame frame, int corridorStart, List<Vector2[]> boundaries)
        {
            List<Vector2[]> lines = new List<Vector2[]>();
            for (int c = corridorStart; c < plan.Corridors.Count; c++)
            {
                Vector2[] outline = plan.Corridors[c].Outline;
                if (outline != null && outline.Length >= 3) lines.Add(outline);
            }
            if (boundaries != null)
            {
                // boundaries 是局部系（为了大厅贴边方便），这里转回世界系再跟房间轮廓比。
                for (int b = 0; b < boundaries.Count; b++)
                {
                    if (boundaries[b] == null || boundaries[b].Length < 3) continue;
                    lines.Add(TransformPoly(boundaries[b], frame, false));
                }
            }
            return lines;
        }

        /// <summary>服务间判据（cal5）：面积 &lt; 56㎡，或形状过不了面积分档的可住口径。</summary>
        static bool IsServiceLeaf(Vector2[] poly)
        {
            float area = PolyGeom.Area(poly);
            if (area < MinNormalRoomArea) return true;
            return !RoomShapeOk(poly);
        }

        /// <summary>
        /// 某个面积下允许的最小短边（= 内切宽度）：按面积三档，大房间容忍更细长的形状。
        /// 60–150：6.0m；150–400：7.0m；≥400：8.0m。测试也用它。
        /// </summary>
        public static float MinRoomShortSideFor(float area)
        {
            if (area >= 400f) return MinRoomShortSide;
            if (area >= 150f) return 7f;
            return 6f;
        }

        /// <summary>面积分档的长宽比上限：小房 3.0、中房 4.0、大房 5.0。</summary>
        public static float MaxRoomAspectFor(float area)
        {
            if (area >= 400f) return 5f;
            if (area >= 150f) return 4f;
            return MaxRoomAspect;
        }

        /// <summary>面积分档的长边上限：小房 30m、中房 40m、大房 60m。</summary>
        public static float MaxRoomLongSideFor(float area)
        {
            if (area >= 400f) return 60f;
            if (area >= 150f) return 40f;
            return MaxRoomLongSide;
        }

        static void EmitCell(FloorPlan plan, Frame frame, Zone zone, int zoneIndex, Vector2[] cell,
            List<Vector2[]> lines, int depth,
            ref float covered, ref int rooms, ref int risers, ref float riserArea)
        {
            float area = PolyGeom.Area(cell);
            if (area < MinLeafArea) return;
            Vector2 zoneDir = new Vector2(Mathf.Cos(zone.Yaw), Mathf.Sin(zone.Yaw));
            Vector2[] worldCell = EnsureCcw(TransformPoly(cell, frame, false));
            Vector2 worldDir = frame.DirToWorld(zoneDir);

            // cal5：先切分再降级。形状能过就直接发房（cal6：局部系与世界系都要过，
            // 因为两者的最小外接矩形在斜切边上会给出不同的长边）。
            if (RoomShapeOk(cell) && RoomShapeOk(worldCell))
            {
                AddRoomWorld(plan, worldCell, worldDir, zoneIndex, FacilityKind.Office, RoomType.Normal, zone.Yaw);
                covered += area;
                rooms++;
                return;
            }

            // 面积够大：过内切圆圆心、垂直于长轴切一刀，两块都够住就递归（最多 3 层 → 8 块）。
            if (area >= 2f * MinNormalRoomArea && depth < MaxEmitSplitDepth)
            {
                Vector2 c;
                float r;
                if (PolyGeom.InscribedCircle(cell, 16, out c, out r) && r > 0f)
                {
                    PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(cell);
                    Vector2 longAxis = fit.Length >= fit.Width
                        ? fit.Dir
                        : new Vector2(-fit.Dir.y, fit.Dir.x);
                    // Perp(长轴)：切成"短边变宽"的两块（楔形/斜条正是长轴方向被拉长）。
                    Vector2 cutDir = new Vector2(-longAxis.y, longAxis.x);
                    var cut = PolyGeom.SplitByLine(cell, c, cutDir);
                    Vector2[] left = cut.left;
                    Vector2[] right = cut.right;
                    if (left != null && right != null && left.Length >= 3 && right.Length >= 3)
                    {
                        float la = PolyGeom.Area(left);
                        float ra = PolyGeom.Area(right);
                        bool bothRooms = la >= MinNormalRoomArea && ra >= MinNormalRoomArea
                            && PolyGeom.InscribedWidth(left) >= MinNormalRoomWidth - 1e-3f
                            && PolyGeom.InscribedWidth(right) >= MinNormalRoomWidth - 1e-3f;
                        if (bothRooms)
                        {
                            EmitCell(plan, frame, zone, zoneIndex, left, lines, depth + 1, ref covered, ref rooms, ref risers, ref riserArea);
                            EmitCell(plan, frame, zone, zoneIndex, right, lines, depth + 1, ref covered, ref rooms, ref risers, ref riserArea);
                            return;
                        }
                    }
                }
            }

            // cal5：切不动的小块按"有没有玩法价值"分流——临街且不是纯碎条 → Storage（杂物间，4c 当正常房）；
            // 面积 <12㎡ 或内切 <2.6m 的纯碎条 → Riser（设备井，紫色）。
            float inset = PolyGeom.InscribedWidth(cell);
            bool frontage = lines != null && HasFrontage(cell, lines);
            bool storage = !(area < 12f || inset < MinNormalRoomWidth - 1e-3f) && frontage;
            bool service = !storage && area < 150f;
            AddRoom(plan, frame, cell, zoneDir, zoneIndex,
                storage ? FacilityKind.Storage : (service ? FacilityKind.Riser : FacilityKind.Office),
                storage ? RoomType.Storage : (service ? RoomType.Riser : RoomType.Normal), zone.Yaw);
            covered += area;
            rooms++;
            if (service)
            {
                risers++;
                riserArea += area;
            }
        }

        static void AddRoom(FloorPlan plan, Frame frame, Vector2[] localOutline, Vector2 localDir,
            int zoneIndex, FacilityKind facility, RoomType type, float zoneYaw)
        {
            if (localOutline == null || localOutline.Length < 3) return;
            Vector2[] world = EnsureCcw(TransformPoly(localOutline, frame, false));
            AddRoomWorld(plan, world, frame.DirToWorld(localDir), zoneIndex, facility, type, zoneYaw);
        }

        /// <summary>
        /// cal6：房间一律先把轮廓转到世界系再落库、并按世界系轮廓复核形状——局部系/世界系之间
        /// FitOrientedRect 会因候选边集合的数值差异给出不同的最小外接矩形（实测长边能差 2m），
        /// 所以"能不能发成普通房"必须在与测试/下游一致的坐标系里判定。
        /// </summary>
        static void AddRoomWorld(FloorPlan plan, Vector2[] worldOutline, Vector2 worldDir,
            int zoneIndex, FacilityKind facility, RoomType type, float zoneYaw)
        {
            if (worldOutline == null || worldOutline.Length < 3) return;
            Vector2[] world = EnsureCcw(worldOutline);
            if (world.Length < 3) return;

            Room room = new Room();
            room.Outline = world;
            room.Rect = PolyGeom.BoundsOf(world);
            room.ZoneIndex = zoneIndex;
            room.Type = type;
            room.Facility = facility;
            room.Yaw = YawFor(world, worldDir, zoneYaw);
            room.HasDoor = false;
            room.CorridorIndex = -1;
            room.DoorToCorridor = false;
            room.ExtraDoors = null;
            room.Cuts = null;
            plan.Rooms.Add(room);
        }


        static float YawFor(Vector2[] worldOutline, Vector2 worldDir, float zoneYaw)
        {
            if (worldDir.sqrMagnitude > 0.25f)
            {
                Vector2 d = worldDir.normalized;
                return Mathf.Atan2(d.y, d.x);
            }
            // 被斜切的叶再反推一次最小外接矩形；轴对齐/正交的叶仍用区域 Yaw。
            PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(worldOutline);
            Vector2 basis = new Vector2(Mathf.Cos(zoneYaw), Mathf.Sin(zoneYaw));
            float cross = basis.x * fit.Dir.y - basis.y * fit.Dir.x;
            float dot = Vector2.Dot(basis, fit.Dir);
            float angle = Mathf.Abs(Mathf.Atan2(cross, dot));
            if (angle > Mathf.PI * 0.5f) angle = Mathf.PI - angle;
            if (angle > 0.06f && angle < Mathf.PI * 0.5f - 0.06f)
                return Mathf.Atan2(fit.Dir.y, fit.Dir.x);
            return Mathf.Atan2(basis.y, basis.x);
        }

        // ================================================================ 走廊对象

        static void AddCorridor(FloorPlan plan, Vector2[] worldOutline, Vector2 worldDir, CorridorRole role, bool main)
        {
            if (worldOutline == null || worldOutline.Length < 3) return;
            Vector2[] outline = EnsureCcw(worldOutline);
            if (outline.Length < 3) return;

            Vector2 dir = worldDir.sqrMagnitude > 1e-8f ? worldDir.normalized : Vector2.right;
            Vector2 perp = new Vector2(-dir.y, dir.x);
            float length = Extent(outline, dir);
            float width = Extent(outline, perp);
            if (width > length)
            {
                float t = length;
                length = width;
                width = t;
                dir = perp;
            }

            Corridor c = new Corridor();
            c.Outline = outline;
            c.Dir = dir;
            c.Length = length;
            c.Width = width;
            c.Yaw = Mathf.Atan2(dir.y, dir.x);
            c.Rect = PolyGeom.BoundsOf(outline);
            c.Main = main;
            c.Vertical = Mathf.Abs(dir.x) < 0.5f;
            c.Role = role;
            c.Service = false;
            c.Vestibule = false;
            c.Hall = false;
            plan.Corridors.Add(c);
        }

        // ================================================================ 碎片

        /// <summary>
        /// 把"净宽 &lt; 2.5m 或面积 &lt; 20㎡"（传入 minArea&gt;0 时还包括面积 &lt; minArea）的碎片
        /// 并进相邻凸块；并完还是碎片的整块跳过。并块用凸包，只有凸包面积≈两块之和才接受。
        /// </summary>
        static List<Vector2[]> MergeFragments(List<Vector2[]> input, float minArea, ref float skipped)
        {
            List<Vector2[]> work = new List<Vector2[]>(input);
            int guard = input.Count + 8;
            bool changed = true;
            while (changed && guard-- > 0)
            {
                changed = false;
                for (int i = 0; i < work.Count; i++)
                {
                    if (!IsFragment(work[i], minArea)) continue;

                    int best = -1;
                    Vector2[] merged = null;
                    float bestLen = -1f;
                    for (int j = 0; j < work.Count; j++)
                    {
                        if (i == j) continue;
                        PolyGeom.SharedEdge? se = PolyGeom.FindSharedEdge(work[i], work[j], BoundaryTol, 0.5f);
                        if (!se.HasValue) continue;
                        if (se.Value.Length <= bestLen) continue;
                        Vector2[] m = TryMergeConvex(work[i], work[j], se.Value.Length);
                        if (m == null) continue;
                        bestLen = se.Value.Length;
                        best = j;
                        merged = m;
                    }
                    if (best < 0) continue;

                    work[i] = merged;
                    work.RemoveAt(best);
                    changed = true;
                    break;
                }
            }

            List<Vector2[]> result = new List<Vector2[]>(work.Count);
            for (int i = 0; i < work.Count; i++)
            {
                if (IsThin(work[i]) && !KeepSliver(work[i]))
                {
                    skipped += PolyGeom.Area(work[i]);
                    continue;
                }
                result.Add(work[i]);
            }
            return result;
        }

        static bool IsThin(Vector2[] poly)
        {
            float a = PolyGeom.Area(poly);
            if (a < MinPieceArea) return true;
            PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(poly);
            return Mathf.Min(fit.Length, fit.Width) < MinPieceWidth;
        }

        static bool IsFragment(Vector2[] poly, float minArea)
        {
            if (IsThin(poly)) return true;
            return minArea > 0f && PolyGeom.Area(poly) < minArea;
        }

        /// <summary>
        /// 薄碎片（宽 &lt; 2.5m / 面积 &lt; 20㎡）并不进邻块时的兜底：
        /// 只要还不是退化残渣，就保留成房。丢弃会留下实心补丁，比一间窄房更糟。
        /// </summary>
        static bool KeepSliver(Vector2[] poly)
        {
            float area = PolyGeom.Area(poly);
            if (area < MinSliverArea) return false;
            PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(poly);
            return Mathf.Min(fit.Length, fit.Width) >= MinSliverWidth;
        }

        static Vector2[] TryMergeConvex(Vector2[] a, Vector2[] b, float sharedLength)
        {
            if (a == null || b == null || a.Length < 3 || b.Length < 3) return null;
            List<Vector2> points = new List<Vector2>(a.Length + b.Length);
            points.AddRange(a);
            points.AddRange(b);
            Vector2[] hull = ConvexHull(points);
            if (hull == null || hull.Length < 3) return null;

            float hullArea = PolyGeom.Area(hull);
            float sum = PolyGeom.Area(a) + PolyGeom.Area(b);
            if (hullArea - sum > 0.01f + 1e-3f * sharedLength) return null;

            // 凸包边不能穿过两块之间的缝（T 形接缝会让房间跑出区域）。
            for (int i = 0; i < hull.Length; i++)
            {
                Vector2 p0 = hull[i];
                Vector2 p1 = hull[(i + 1) % hull.Length];
                Vector2 mid = (p0 + p1) * 0.5f;
                if (!PolyGeom.Contains(a, mid) && !PolyGeom.Contains(b, mid)) return null;
            }
            return EnsureCcw(hull);
        }

        static Vector2[] ConvexHull(List<Vector2> points)
        {
            if (points == null || points.Count < 3) return null;
            List<Vector2> sorted = new List<Vector2>(points);
            sorted.Sort(delegate (Vector2 x, Vector2 y)
            {
                if (x.x < y.x) return -1;
                if (x.x > y.x) return 1;
                if (x.y < y.y) return -1;
                if (x.y > y.y) return 1;
                return 0;
            });

            List<Vector2> unique = new List<Vector2>(sorted.Count);
            for (int i = 0; i < sorted.Count; i++)
            {
                if (unique.Count > 0 && (unique[unique.Count - 1] - sorted[i]).sqrMagnitude < 1e-10f) continue;
                unique.Add(sorted[i]);
            }
            if (unique.Count < 3) return null;

            Vector2[] hull = new Vector2[unique.Count * 2];
            int n = 0;
            for (int i = 0; i < unique.Count; i++)
            {
                while (n >= 2 && Cross(hull[n - 1] - hull[n - 2], unique[i] - hull[n - 2]) <= 1e-9f) n--;
                hull[n++] = unique[i];
            }
            int lower = n + 1;
            for (int i = unique.Count - 2; i >= 0; i--)
            {
                while (n >= lower && Cross(hull[n - 1] - hull[n - 2], unique[i] - hull[n - 2]) <= 1e-9f) n--;
                hull[n++] = unique[i];
            }
            n--;
            if (n < 3) return null;
            Vector2[] result = new Vector2[n];
            System.Array.Copy(hull, result, n);
            return result;
        }

        // ================================================================ 邻接 / 切分

        static List<AnchorEdge> FindAnchors(List<Vector2[]> pieces, List<Vector2[]> boundaries)
        {
            List<AnchorEdge> anchors = new List<AnchorEdge>();
            if (boundaries == null) return anchors;
            for (int pi = 0; pi < pieces.Count; pi++)
            {
                for (int bi = 0; bi < boundaries.Count; bi++)
                {
                    PolyGeom.SharedEdge? se = PolyGeom.FindSharedEdge(pieces[pi], boundaries[bi], BoundaryTol, BoundaryAttach);
                    if (!se.HasValue) continue;
                    Vector2 a = se.Value.Start;
                    Vector2 b = se.Value.End;
                    float len = (b - a).magnitude;
                    if (len < BoundaryAttach) continue;

                    Vector2 u = (b - a) / len;
                    Vector2 n1 = new Vector2(-u.y, u.x);
                    Vector2 n2 = new Vector2(u.y, -u.x);
                    Vector2 mid = (a + b) * 0.5f;
                    Vector2 inward = PolyGeom.Contains(pieces[pi], mid + n1 * 0.5f) ? n1 : n2;

                    AnchorEdge e;
                    e.A = a;
                    e.B = b;
                    e.Inward = inward;
                    e.Length = len;
                    anchors.Add(e);
                }
            }
            anchors.Sort(delegate (AnchorEdge x, AnchorEdge y) { return y.Length.CompareTo(x.Length); });
            return anchors;
        }

        /// <summary>从凸多块里扣掉一个凸多边形；返回外侧若干凸片。</summary>
        static List<Vector2[]> SubtractAll(List<Vector2[]> pieces, Vector2[] cut)
        {
            List<Vector2[]> result = new List<Vector2[]>();
            if (pieces == null || pieces.Count == 0) return result;
            Vector2[] polygon = EnsureCcw(cut);
            if (polygon == null || polygon.Length < 3) return new List<Vector2[]>(pieces);
            for (int i = 0; i < pieces.Count; i++) result.AddRange(SubtractPoly(pieces[i], polygon));
            return result;
        }

        static List<Vector2[]> SubtractPoly(Vector2[] subject, Vector2[] cut)
        {
            List<Vector2[]> outside = new List<Vector2[]>();
            if (subject == null || subject.Length < 3 || cut == null || cut.Length < 3) return outside;
            Vector2[] remaining = subject;
            for (int i = 0; i < cut.Length; i++)
            {
                if (remaining == null || remaining.Length < 3) return outside;
                Vector2 a = cut[i];
                Vector2 b = cut[(i + 1) % cut.Length];
                var split = PolyGeom.SplitByLine(remaining, a, b - a);
                Vector2[] left = split.left;
                Vector2[] right = split.right;
                if (right != null && right.Length >= 3 && PolyGeom.Area(right) > 1e-4f) outside.Add(right);
                if (left == null || left.Length < 3 || PolyGeom.Area(left) <= 1e-4f) return outside;
                remaining = left;
            }
            return outside;
        }

        // ================================================================ 几何工具

        struct Frame
        {
            public Vector2 Origin;
            public float Cos;
            public float Sin;

            public Frame(Vector2 origin, float yaw)
            {
                Origin = origin;
                Cos = Mathf.Cos(yaw);
                Sin = Mathf.Sin(yaw);
            }

            public Vector2 ToLocal(Vector2 p)
            {
                Vector2 d = p - Origin;
                return new Vector2(d.x * Cos + d.y * Sin, -d.x * Sin + d.y * Cos);
            }

            public Vector2 ToWorld(Vector2 p)
            {
                return new Vector2(p.x * Cos - p.y * Sin, p.x * Sin + p.y * Cos) + Origin;
            }

            public Vector2 DirToWorld(Vector2 d)
            {
                return new Vector2(d.x * Cos - d.y * Sin, d.x * Sin + d.y * Cos);
            }
        }

        struct AnchorEdge
        {
            public Vector2 A;
            public Vector2 B;
            public Vector2 Inward;
            public float Length;
        }

        struct HallPlacement
        {
            public Vector2[] Outline;
            public Vector2 Dir;
            public Vector2 Open;
            public bool HasOpen;
            public bool FullyInside;
            public float ShortSide;
            public float LongSide;
        }

        static Vector2[] TransformPoly(Vector2[] poly, Frame frame, bool toLocal)
        {
            if (poly == null) return null;
            Vector2[] result = new Vector2[poly.Length];
            for (int i = 0; i < poly.Length; i++)
                result[i] = toLocal ? frame.ToLocal(poly[i]) : frame.ToWorld(poly[i]);
            return result;
        }

        static Vector2[] EnsureCcw(Vector2[] poly)
        {
            if (poly == null || poly.Length < 3) return poly;
            if (PolyGeom.IsCcw(poly)) return poly;
            Vector2[] copy = (Vector2[])poly.Clone();
            System.Array.Reverse(copy);
            return copy;
        }

        static float Cross(Vector2 a, Vector2 b)
        {
            return a.x * b.y - a.y * b.x;
        }

        static float Extent(Vector2[] poly, Vector2 dir)
        {
            float lo = float.MaxValue;
            float hi = float.MinValue;
            for (int i = 0; i < poly.Length; i++)
            {
                float d = Vector2.Dot(poly[i], dir);
                if (d < lo) lo = d;
                if (d > hi) hi = d;
            }
            return hi - lo;
        }

        static RectF UnionBounds(List<Vector2[]> polys)
        {
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < polys.Count; i++)
            {
                Vector2[] p = polys[i];
                if (p == null) continue;
                for (int k = 0; k < p.Length; k++)
                {
                    if (p[k].x < minX) minX = p[k].x;
                    if (p[k].y < minY) minY = p[k].y;
                    if (p[k].x > maxX) maxX = p[k].x;
                    if (p[k].y > maxY) maxY = p[k].y;
                }
            }
            if (minX > maxX) return new RectF(0f, 0f, 0f, 0f);
            return new RectF(minX, minY, maxX - minX, maxY - minY);
        }

        static Vector2 WeightedCenter(List<Vector2[]> pieces)
        {
            Vector2 sum = Vector2.zero;
            float total = 0f;
            for (int i = 0; i < pieces.Count; i++)
            {
                float a = PolyGeom.Area(pieces[i]);
                if (a < 1e-4f) continue;
                sum += PolyGeom.Centroid(pieces[i]) * a;
                total += a;
            }
            return total > 1e-4f ? sum / total : Vector2.zero;
        }

        static float InsideArea(List<Vector2[]> pieces, Vector2[] outline)
        {
            float total = 0f;
            for (int i = 0; i < pieces.Count; i++)
            {
                Vector2[] f = PolyGeom.ClipConvex(pieces[i], outline);
                if (f != null && f.Length >= 3) total += PolyGeom.Area(f);
            }
            return total;
        }

        static void UpdateLandmark(FloorPlan plan, int zoneIndex, FacilityKind kind, Vector2[] worldOutline,
            float yaw, int ringIndex)
        {
            if (plan.Landmarks == null || worldOutline == null || worldOutline.Length < 3) return;
            bool found = false;
            for (int i = 0; i < plan.Landmarks.Count; i++)
            {
                Landmark lm = plan.Landmarks[i];
                if (lm.ZoneIndex != zoneIndex) continue;
                lm.Kind = kind;
                lm.Outline = worldOutline;
                lm.Rect = PolyGeom.BoundsOf(worldOutline);
                lm.RingCorridorIndex = ringIndex;
                lm.Yaw = yaw;
                plan.Landmarks[i] = lm;
                found = true;
            }
            if (found) return;

            Landmark added = new Landmark();
            added.ZoneIndex = zoneIndex;
            added.Kind = kind;
            added.Outline = worldOutline;
            added.Rect = PolyGeom.BoundsOf(worldOutline);
            added.RingCorridorIndex = ringIndex;
            added.Yaw = yaw;
            plan.Landmarks.Add(added);
        }
    }
}
