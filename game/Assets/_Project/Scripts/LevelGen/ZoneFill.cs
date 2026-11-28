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
            /// <summary>本区"带网"切出的区内走廊片数（不含地标环廊）。cal3 断言用它。</summary>
            public int CorridorsPerZone;
            /// <summary>本区至少有一面墙贴着本区走廊片（共享边 ≥1.2m）的普通房间数。</summary>
            public int RoomsWithFrontage;
            /// <summary>临街率 = RoomsWithFrontage / 本区普通房间数；服务间不算。</summary>
            public float FrontageRatio;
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

        // 并不掉的薄碎片：面积与净宽都还不算退化时保留成房（否则会留下实心补丁）；
        // 只有真正退化的残渣才计入 SkippedArea。
        const float MinSliverArea = 2f;
        const float MinSliverWidth = 0.5f;

        static readonly List<ZoneFillStats> _lastStats = new List<ZoneFillStats>();

        /// <summary>最近一次 Fill 的逐区域统计（引用会随下次 Fill 重置，测试请自行拷贝）。</summary>
        public static List<ZoneFillStats> LastStats { get { return _lastStats; } }

        // ================================================================ 入口

        /// <summary>
        /// 对 plan.ZoneRegions 的每个区域做内部填充。
        /// plan.ZoneRegions 必须在调用前由 ZonePartition.Split + ZoneConnect.Carve 准备好；
        /// 本方法不修改 ZoneRegions，只追加 Rooms / Corridors / Landmarks。
        /// </summary>
        public static void Fill(FloorPlan plan, FloorSpec spec, System.Random rng)
        {
            _lastStats.Clear();
            if (plan == null || plan.ZoneRegions == null) return;
            if (rng == null) rng = new System.Random(0);

            for (int z = 0; z < plan.ZoneRegions.Count; z++)
            {
                ZoneFillStats stats = new ZoneFillStats();
                stats.ZoneIndex = z;
                FillZone(plan, spec, rng, z, ref stats);
                _lastStats.Add(stats);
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

        static void FillZone(FloorPlan plan, FloorSpec spec, System.Random rng, int zoneIndex, ref ZoneFillStats stats)
        {
            Zone zone = plan.ZoneRegions[zoneIndex];
            if (zone.Pieces == null || zone.Pieces.Count == 0) return;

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

            // ---- 2. 地标大厅 + 环廊 ----
            int ringIndex = -1;
            if (zone.HasLandmark && zone.LandmarkKind != FacilityKind.None && pieces.Count > 0)
            {
                List<AnchorEdge> anchors = FindAnchors(pieces, boundaries);
                HallPlacement hall;
                if (TryPlaceHall(pieces, anchors, zone.LandmarkKind, out hall))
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
                            AddRoom(plan, frame, frag, hall.Dir, zoneIndex, zone.LandmarkKind, RoomType.Normal, zone.Yaw);
                            covered += fa;
                            rooms++;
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

            // ---- 3. 区内走廊：按 spacing 铺"带网"，每条带裁到区域内 ----
            // cal3：只要片长 ≥3m、片宽 ≥1.2m 就收；不再要求"两端都真落在区域边界上"，否则斜区一条带都留不住。
            FloorGrammar gram = GrammarLibrary.Has(zone.Grammar)
                ? GrammarLibrary.Get(zone.Grammar)
                : GrammarLibrary.Get("grid");

            int zoneCorridors = 0;
            if (gram.CorridorSpacing > 0.01f)
            {
                float width = Mathf.Clamp(gram.CorridorWidth, 2.4f, 3.6f);
                CorridorRole role = width > 3.1f ? CorridorRole.ZoneMain : CorridorRole.ZoneSub;
                bool main = role == CorridorRole.ZoneMain;

                // 先把出口短廊接出去：这一步必须在铺带之前，带会绕开短廊、与它边对边相接。
                pieces = AddConnectors(plan, frame, pieces, FindAnchors(pieces, boundaries), width,
                    role, main, ref covered, ref corridors, ref zoneCorridors);

                pieces = AddBandNetwork(plan, frame, pieces, gram.CorridorSpacing, width, role, main,
                    ref covered, ref corridors, ref zoneCorridors);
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
                else if (roll < 25)
                {
                    minArea = GrandRoomMin;      // 大房 180–400㎡
                    targetMax = GrandRoomMax;
                }
                else if (roll < 80)
                {
                    minArea = RoomMidMin;        // 中房 100–160㎡
                    targetMax = RoomMidMax;
                }
                else
                {
                    minArea = MinNormalRoomArea; // 小房 56–90㎡
                    targetMax = SmallRoomMax;
                }
                SplitCell(leaves, cell, minArea, targetMax, 0, rng, ref skipped);
            }
            leaves = MergeSmallLeaves(leaves, maxRoom);
            for (int i = 0; i < leaves.Count; i++)
            {
                EmitCell(plan, frame, zone, zoneIndex, leaves[i], ref covered, ref rooms, ref risers);
            }

            // ---- 5. 临街面：普通房的某面墙是否贴着本区的走廊片（共享边 ≥1.2m） ----
            int withFrontage = 0;
            int normalRooms = 0;
            for (int i = roomsStart; i < plan.Rooms.Count; i++)
            {
                if (plan.Rooms[i].Type != RoomType.Normal) continue;
                normalRooms++;
                for (int c = corridorStart; c < plan.Corridors.Count; c++)
                {
                    if (PolyGeom.FindSharedEdge(plan.Rooms[i].Outline, plan.Corridors[c].Outline,
                        FrontageTol, FrontageMin).HasValue)
                    {
                        withFrontage++;
                        break;
                    }
                }
            }

            stats.Rooms = rooms;
            stats.Corridors = corridors;
            stats.CoveredArea = covered;
            stats.SkippedArea = skipped;
            stats.Risers = risers;
            stats.CorridorsPerZone = zoneCorridors;
            stats.RoomsWithFrontage = withFrontage;
            stats.FrontageRatio = normalRooms > 0 ? withFrontage / (float)normalRooms : 0f;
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

        /// <summary>
        /// 规格 4a 第 2 条的 cal3 版：带不再"接不上边界就整条丢"，而是裁到区域里、按片收下。
        /// 带沿区域局部长轴铺、沿短轴按 spacing 排（起点偏移 (k+0.5)×step，保留原口径），
        /// 带长 = 该轴 bbox 跨度 + 两端各 1m 余量，确保能切穿整个区域。
        /// 最后再补一条垂直于主带的脊，把平行带连成网。
        /// </summary>
        static List<Vector2[]> AddBandNetwork(FloorPlan plan, Frame frame, List<Vector2[]> pieces,
            float spacing, float width, CorridorRole role, bool main,
            ref float covered, ref int corridors, ref int zoneCorridors)
        {
            if (pieces.Count == 0 || width <= 0.1f) return pieces;
            RectF bounds = UnionBounds(pieces);
            if (bounds.W < 1e-3f || bounds.H < 1e-3f) return pieces;

            // 带沿区域局部短轴铺、沿长轴排：排带轴越长、带越多，大区不会只剩一条主动脉。
            bool alongX = bounds.W < bounds.H;
            Vector2 dir = alongX ? Vector2.right : Vector2.up;
            float span = alongX ? bounds.H : bounds.W;
            float length = (alongX ? bounds.W : bounds.H) + 2f;
            List<float> centers = BandCenters(bounds, alongX, span, spacing);

            List<Vector2[]> current = pieces;
            for (int k = 0; k < centers.Count; k++)
            {
                Vector2 center = alongX
                    ? new Vector2(bounds.Center.x, centers[k])
                    : new Vector2(centers[k], bounds.Center.y);
                current = CarveBand(plan, frame, current, dir, center, length, width, role, main,
                    ref covered, ref corridors, ref zoneCorridors);
            }

            // 脊：垂直于主带、过区域 bbox 中心。主带已经从 pieces 里扣掉，所以脊不会和它们重叠，
            // 只会被主带留出的空缺切成首尾相接的若干段。
            Vector2 spineDir = alongX ? Vector2.up : Vector2.right;
            float spineLength = (alongX ? bounds.H : bounds.W) + 2f;
            current = CarveBand(plan, frame, current, spineDir, bounds.Center, spineLength, width, role, main,
                ref covered, ref corridors, ref zoneCorridors);

            return current;
        }

        /// <summary>沿"排带轴"的每条带中心坐标。</summary>
        static List<float> BandCenters(RectF bounds, bool alongX, float span, float spacing)
        {
            List<float> centers = new List<float>();
            if (span < 1e-3f) return centers;
            int count = Mathf.Max(1, Mathf.FloorToInt(span / Mathf.Max(1f, spacing)));
            float step = span / count;
            float origin = alongX ? bounds.Y : bounds.X;
            for (int k = 0; k < count; k++) centers.Add(origin + (k + 0.5f) * step);
            return centers;
        }

        /// <summary>把一条带裁到区域内：逐块求交、收下走廊片，再从凸块里扣掉这条带。</summary>
        static List<Vector2[]> CarveBand(FloorPlan plan, Frame frame, List<Vector2[]> pieces,
            Vector2 dir, Vector2 center, float length, float width, CorridorRole role, bool main,
            ref float covered, ref int corridors, ref int zoneCorridors)
        {
            if (pieces.Count == 0) return pieces;
            Vector2[] bandPoly = EnsureCcw(PolyGeom.OrientedRectPoly(center, dir, length, width));
            if (bandPoly == null || bandPoly.Length < 3) return pieces;

            Vector2 worldDir = frame.DirToWorld(dir);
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

                AddCorridor(plan, TransformPoly(frag, frame, false), worldDir, role, main);
                covered += PolyGeom.Area(frag);
                corridors++;
                zoneCorridors++;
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

        /// <summary>走廊片判据：片长 ≥3m、片宽 ≥1.2m，且净宽至少到名义宽的 80%（斜切楔形挡在这里）。</summary>
        static bool IsCorridorPiece(Vector2[] poly, Vector2 dir, float nominalWidth)
        {
            if (poly == null || poly.Length < 3) return false;
            if (PolyGeom.Area(poly) < MinCorridorArea) return false;
            Vector2 perp = new Vector2(-dir.y, dir.x);
            float minWidth = Mathf.Max(MinCorridorPieceWidth, nominalWidth * 0.8f);
            return Extent(poly, dir) >= MinCorridorPieceLength
                && Extent(poly, perp) >= minWidth;
        }

        /// <summary>
        /// 出口短廊：从区域的"锚边"（凸块上贴着边界走廊的那条边）往区内伸出几条短廊，
        /// 把带网接到边界走廊上。锚边本来就和边界走廊共线，短廊与它天然共享 ≥2m 边；
        /// 没有这一步，斜区的带网会整片悬在区域内部、没有对外出口。
        /// 同一方向上最多 4 条，互相重叠的跳过。
        /// </summary>
        static List<Vector2[]> AddConnectors(FloorPlan plan, Frame frame, List<Vector2[]> pieces,
            List<AnchorEdge> anchors, float width, CorridorRole role, bool main,
            ref float covered, ref int corridors, ref int zoneCorridors)
        {
            if (pieces == null || pieces.Count == 0 || anchors == null || anchors.Count == 0 || width <= 0.1f)
                return pieces;

            const float SpurDepth = 14f;
            const int MaxSpurs = 4;

            List<Vector2[]> spurs = new List<Vector2[]>();
            List<Vector2> spurDirs = new List<Vector2>();
            for (int i = 0; i < anchors.Count && spurs.Count < MaxSpurs; i++)
            {
                AnchorEdge e = anchors[i];
                if (e.Length < BoundaryAttach) continue;

                Vector2 mid = (e.A + e.B) * 0.5f;
                Vector2 center = mid + e.Inward * (SpurDepth * 0.5f);
                Vector2[] spur = EnsureCcw(PolyGeom.OrientedRectPoly(center, e.Inward, SpurDepth, width));
                if (spur == null || spur.Length < 3) continue;

                bool clash = false;
                for (int k = 0; k < spurs.Count && !clash; k++)
                {
                    Vector2[] ov = PolyGeom.IntersectConvex(spur, spurs[k]);
                    if (ov != null && ov.Length >= 3 && PolyGeom.Area(ov) > 1f) clash = true;
                }
                if (clash) continue;

                bool usable = false;
                for (int p = 0; p < pieces.Count && !usable; p++)
                {
                    Vector2[] frag = PolyGeom.ClipConvex(pieces[p], spur);
                    usable = IsCorridorPiece(frag, e.Inward, width);
                }
                if (!usable) continue;

                spurs.Add(spur);
                spurDirs.Add(e.Inward);
            }

            List<Vector2[]> current = pieces;
            for (int s = 0; s < spurs.Count; s++)
            {
                Vector2 dir = spurDirs[s];
                Vector2 worldDir = frame.DirToWorld(dir);
                List<Vector2[]> next = new List<Vector2[]>(current.Count + 2);
                for (int i = 0; i < current.Count; i++)
                {
                    Vector2[] frag = PolyGeom.ClipConvex(current[i], spurs[s]);
                    if (!IsCorridorPiece(frag, dir, width))
                    {
                        next.Add(current[i]);
                        continue;
                    }

                    AddCorridor(plan, TransformPoly(frag, frame, false), worldDir, role, main);
                    covered += PolyGeom.Area(frag);
                    corridors++;
                    zoneCorridors++;

                    List<Vector2[]> rest = SubtractPoly(current[i], spurs[s]);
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
                current = next;
            }

            return current;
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

        static void SplitCell(List<Vector2[]> leaves, Vector2[] cell,
            float minArea, float targetMax, int depth, System.Random rng, ref float skipped)
        {
            float area = PolyGeom.Area(cell);
            if (area < MinLeafArea)
            {
                skipped += area;
                return;
            }

            if (area <= targetMax || depth >= MaxSplitDepth)
            {
                leaves.Add(cell);
                return;
            }

            RectF b = PolyGeom.BoundsOf(cell);
            bool alongX = b.W >= b.H;
            float extent = alongX ? b.W : b.H;
            Vector2 dir = alongX ? new Vector2(0f, 1f) : new Vector2(1f, 0f);
            float origin = alongX ? b.X : b.Y;
            float lo = origin + extent * 0.25f;
            float hi = origin + extent * 0.75f;

            // 候选切位：0.75m 步长扫 [0.25, 0.75]，只留"两侧都够大"的；取两侧面积最接近的那个。
            float bestCoord = 0f;
            float bestBalance = float.MaxValue;
            bool found = false;
            int steps = Mathf.Max(1, Mathf.FloorToInt((hi - lo) / SplitScanStep));
            for (int s = 0; s <= steps; s++)
            {
                float coord = lo + s * SplitScanStep;
                if (coord > hi) break;
                Vector2 o = alongX ? new Vector2(coord, b.Y) : new Vector2(b.X, coord);
                var cut = PolyGeom.SplitByLine(cell, o, dir);
                if (!CanBeRoom(cut.left, minArea) || !CanBeRoom(cut.right, minArea)) continue;
                float balance = Mathf.Abs(PolyGeom.Area(cut.left) - PolyGeom.Area(cut.right));
                if (balance >= bestBalance) continue;
                bestBalance = balance;
                bestCoord = coord;
                found = true;
            }

            if (!found)
            {
                // 切不动就停：允许这间超过 grammar 的 Max（最大到 2×Max），别在叶子内部硬切出一堆小房。
                leaves.Add(cell);
                return;
            }

            Vector2 bestOrigin = alongX ? new Vector2(bestCoord, b.Y) : new Vector2(b.X, bestCoord);
            var chosen = PolyGeom.SplitByLine(cell, bestOrigin, dir);
            if (!CanBeRoom(chosen.left, minArea) || !CanBeRoom(chosen.right, minArea))
            {
                leaves.Add(cell);
                return;
            }

            SplitCell(leaves, chosen.left, minArea, targetMax, depth + 1, rng, ref skipped);
            SplitCell(leaves, chosen.right, minArea, targetMax, depth + 1, rng, ref skipped);
        }

        /// <summary>
        /// 候选房间的合法性：面积 ≥ 档位下限（不低于 56㎡）且短边 ≥ 2.6m。分裂只在"两侧都合法"的切位上允许，
        /// 这样叶子一开始就落在可住尺度上，不再靠最后的兜底降级。
        /// </summary>
        static bool CanBeRoom(Vector2[] poly, float minArea)
        {
            if (poly == null || poly.Length < 3) return false;
            float floor = Mathf.Max(minArea, MinNormalRoomArea);
            if (PolyGeom.Area(poly) < floor) return false;
            PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(poly);
            return Mathf.Min(fit.Length, fit.Width) >= MinNormalRoomWidth;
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
                        if (PolyGeom.Area(m) > maxRoom * 2f) continue;   // 并完超过 2×Max 就找下一个邻叶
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

        /// <summary>服务间判据：面积 &lt; 56㎡ 或净宽 &lt; 2.6m。</summary>
        static bool IsServiceLeaf(Vector2[] poly)
        {
            if (PolyGeom.Area(poly) < MinNormalRoomArea) return true;
            PolyGeom.OrientedRect fit = PolyGeom.FitOrientedRect(poly);
            return Mathf.Min(fit.Length, fit.Width) < MinNormalRoomWidth;
        }

        static void EmitCell(FloorPlan plan, Frame frame, Zone zone, int zoneIndex, Vector2[] cell,
            ref float covered, ref int rooms, ref int risers)
        {
            float area = PolyGeom.Area(cell);
            if (area < MinLeafArea) return;

            bool service = IsServiceLeaf(cell);
            Vector2 zoneDir = new Vector2(Mathf.Cos(zone.Yaw), Mathf.Sin(zone.Yaw));
            AddRoom(plan, frame, cell, zoneDir, zoneIndex,
                service ? FacilityKind.Riser : FacilityKind.Office,
                service ? RoomType.Riser : RoomType.Normal, zone.Yaw);
            covered += area;
            rooms++;
            if (service) risers++;
        }

        static void AddRoom(FloorPlan plan, Frame frame, Vector2[] localOutline, Vector2 localDir,
            int zoneIndex, FacilityKind facility, RoomType type, float zoneYaw)
        {
            if (localOutline == null || localOutline.Length < 3) return;
            Vector2[] world = EnsureCcw(TransformPoly(localOutline, frame, false));
            if (world.Length < 3) return;

            Room room = new Room();
            room.Outline = world;
            room.Rect = PolyGeom.BoundsOf(world);
            room.ZoneIndex = zoneIndex;
            room.Type = type;
            room.Facility = facility;
            room.Yaw = YawFor(world, frame.DirToWorld(localDir), zoneYaw);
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
