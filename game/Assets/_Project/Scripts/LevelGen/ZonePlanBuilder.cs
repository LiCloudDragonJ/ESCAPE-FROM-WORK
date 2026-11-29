using UnityEngine;

namespace EscapeFromWork.LevelGen
{
    /// <summary>
    /// WP4f 区域管线入口：一条命令走完「旧管线取外廓/核心筒/楼梯/柱网 → 区域切分 → 边界走廊 →
    /// 区域铺地 → 走廊切段」。
    ///
    /// 管线顺序逐字对齐 Editor 里的 <c>SurveyCapture.CaptureZoneFill</c>（已验证能跑的预览路径），
    /// 只是把收尾的 <see cref="CorridorSlicer"/> 也接上，让运行时与预览共用同一份平面。
    ///
    /// 为什么生成完还要把 Rooms/Corridors 清空：<see cref="FloorGenerator"/> 铺的是旧 BSP 平面，
    /// 区域化之后的房间/走廊由 <see cref="ZoneFill"/> 重新铺；旧数据留在列表里会和区域几何叠在一起
    /// （房间数翻倍、覆盖面积超 100%、门指向错误的走廊下标）。
    ///
    /// 随机流：三步共用一条 <c>new System.Random(seed * 4517 + 97)</c>，与
    /// <see cref="FloorGenerator"/> 里给 <see cref="ZonePartition"/> 的那条流同源；切段另起
    /// <c>seed * 7331 + 53</c>，这样「切段」的随机决策不会把铺地的随机流推着走——
    /// 同一 seed 的平面既能复现，也不受切段参数改动影响。
    /// </summary>
    public static class ZonePlanBuilder
    {
        /// <summary>区域切分 / 边界走廊 / 铺地共用的随机流盐值（与 FloorGenerator 一致）。</summary>
        public const int ZoneSeedSalt = 4517;

        /// <summary>区域随机流的偏置（与 FloorGenerator 一致）。</summary>
        public const int ZoneSeedBias = 97;

        /// <summary>走廊切段随机流的盐值。</summary>
        public const int SliceSeedSalt = 7331;

        /// <summary>走廊切段随机流的偏置。</summary>
        public const int SliceSeedBias = 53;

        /// <summary>
        /// 铺一层区域化平面。纯函数：同一个 seed 两次调用的房间数 / 走廊数 / 区域数完全一致，
        /// 不读写任何静态状态（ZoneFill/CorridorSlicer 的 LastStats 只是诊断投影，不参与生成）。
        /// </summary>
        public static FloorPlan Build(int seed)
        {
            // 1) 旧管线只用来拿外廓、核心筒、楼梯、柱网：这几样与区域划分无关，
            //    而且它们的摆放已经被既有测试锁死，重写一遍没有收益。
            FloorSpec spec = FloorSpec.Default(seed);
            FloorPlan plan = FloorGenerator.Generate(spec);

            // 2) 丢掉旧 BSP 平面（含它自己的区域边界）。
            plan.Rooms.Clear();
            plan.Corridors.Clear();
            plan.ZoneBoundaries.Clear();
            plan.Landmarks.Clear();
            plan.Extractions.Clear();
            plan.ExtractionCandidates.Clear();
            plan.SpawnZones.Clear();
            plan.Props.Clear();
            plan.Signs.Clear();

            // 3) 整局主题预算：调色板 + 地标安排。ZonePartition 按它决定每区的切分力度，
            //    ZoneFill 按它选设施表；不传就会走单层兜底，和整局风格脱节。
            RaidThemePlan themes = RaidThemePlan.Draw(seed);
            spec.RaidThemes = themes;

            // 4) 区域切分 → 边界走廊 → 区域铺地。
            //    Carve 的产物只进 ZoneBoundaries（既有平面逐像素不变），必须手动并进 Corridors，
            //    否则边界走廊在渲染/寻路/门生成里都不存在。
            System.Random rng = new System.Random(unchecked(seed * ZoneSeedSalt + ZoneSeedBias));
            ZonePartition.Split(plan, spec, rng, themes);
            ZoneConnect.Carve(plan, rng);
            plan.Corridors.AddRange(plan.ZoneBoundaries);
            ZoneFill.Fill(plan, spec, rng);

            // 5) 长走廊切段 + 门斗：只切 Role != None 的走廊，房间里的走廊会被跳过。
            CorridorSlicer.Slice(plan, spec,
                new System.Random(unchecked(seed * SliceSeedSalt + SliceSeedBias)));

            plan.Spec = spec;
            spec.ZoneDriven = true;
            return plan;
        }

        /// <summary>
        /// 预留：区域化平面 + 门。第一版先等价于 <see cref="Build"/>——门策略（<c>PolyDoorPolicy</c>）
        /// 的接入由 lead 负责，这里只保证调用点已经存在，将来在 Fill 之后插一步即可，
        /// 不需要再改所有调用方。
        /// </summary>
        public static FloorPlan BuildWithDoors(int seed)
        {
            return Build(seed);
        }

        // ---- WP4d-1：区域几何的「点在空间内」判定 ---------------------------------
        //
        // 旧骨架的房间是 Rect、走廊是 Rect，下游（出生区、撤离点、掩体过滤）全用 Rect.Contains 判可走。
        // 区域方案里房间/走廊是真实多边形，Rect 只是包围盒：L 形房间的包围盒会把房间外面那一块也算进去，
        // 出生点和撤离点就会落在墙里（症状是「点位合法但根本走不到」）。所以这里统一按 Outline 判，
        // 只有没有 Outline 的走廊（门喉）才退回包围盒。

        /// <summary>点是否落在某个房间/走廊内部（没有 Outline 的空间退回包围盒）。</summary>
        public static bool InsideSpace(FloorPlan plan, Vector2 p)
        {
            if (plan == null) return false;
            for (int i = 0; i < plan.Rooms.Count; i++)
                if (RoomContains(plan.Rooms[i], p)) return true;
            for (int i = 0; i < plan.Corridors.Count; i++)
                if (CorridorContains(plan.Corridors[i], p)) return true;
            return false;
        }

        /// <summary>房间包含判定：先包围盒粗筛（几百个房间逐点做多边形测试太慢），再按 Outline 精确判。</summary>
        public static bool RoomContains(Room room, Vector2 p)
        {
            if (!room.Rect.Contains(p)) return false;
            if (room.Outline == null || room.Outline.Length < 3) return true;
            return PolyGeom.Contains(room.Outline, p);
        }

        /// <summary>走廊包含判定，同 <see cref="RoomContains"/>。</summary>
        public static bool CorridorContains(Corridor corridor, Vector2 p)
        {
            if (!corridor.Rect.Contains(p)) return false;
            if (corridor.Outline == null || corridor.Outline.Length < 3) return true;
            return PolyGeom.Contains(corridor.Outline, p);
        }

        /// <summary>
        /// 房间内部点：优先用 Outline 质心；凹多边形的质心可能落在房间外面，那就按包围盒网格采样。
        /// 没有 Outline 的房间（理论上只有旧骨架）直接返回包围盒中心。
        /// </summary>
        public static bool RoomInterior(Room room, out Vector2 point)
        {
            point = room.Rect.Center;
            if (room.Outline == null || room.Outline.Length < 3) return true;
            return InteriorOf(room.Outline, room.Rect, ref point);
        }

        /// <summary>走廊内部点，同 <see cref="RoomInterior"/>。</summary>
        public static bool CorridorInterior(Corridor corridor, out Vector2 point)
        {
            point = corridor.Rect.Center;
            if (corridor.Outline == null || corridor.Outline.Length < 3) return true;
            return InteriorOf(corridor.Outline, corridor.Rect, ref point);
        }

        /// <summary>多边形内部一点：质心 → 5×5 包围盒采样；找不到返回 false（point 留在包围盒中心）。</summary>
        static bool InteriorOf(Vector2[] outline, RectF bounds, ref Vector2 point)
        {
            Vector2 c = PolyGeom.Centroid(outline);
            if (PolyGeom.Contains(outline, c)) { point = c; return true; }

            for (int iy = 1; iy <= 4; iy++)
            for (int ix = 1; ix <= 4; ix++)
            {
                Vector2 q = new Vector2(bounds.X + bounds.W * ix / 5f, bounds.Y + bounds.H * iy / 5f);
                if (PolyGeom.Contains(outline, q)) { point = q; return true; }
            }
            return false;
        }
    }
}
