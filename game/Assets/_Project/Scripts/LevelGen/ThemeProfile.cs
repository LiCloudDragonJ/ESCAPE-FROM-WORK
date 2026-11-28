using UnityEngine;

namespace EscapeFromWork.LevelGen
{
    /// <summary>
    /// 区域主题的"签名"：跨局稳定，玩家学的是这套观感语言，不是某一局的平面图。
    /// 这里只放数据，不参与生成；WP3b 才会拿它去定区域语法与材质。
    /// </summary>
    public struct ThemeProfile
    {
        /// <summary>主题枚举值；T（ThemeCatalog）表的下标必须与它一致。</summary>
        public FloorTheme Theme;
        /// <summary>中文名（审查图/标识用）。</summary>
        public string Name;
        /// <summary>主色，审查图按主题上色用；12 个要能一眼区分。</summary>
        public Color32 Accent;
        /// <summary>色温 2700..6500：同样的灯，机房偏冷白、生活区偏暖黄。</summary>
        public float LightKelvin;
        /// <summary>地面材质槽，必须取自 FacilityProfile 里已出现的字符串。</summary>
        public string FloorMaterial;
        /// <summary>墙面材质槽，同上。</summary>
        public string WallMaterial;
        /// <summary>墙裙高度（m）：洁净/工业设施做到接近吊顶，办公类只做 1.02m 踢脚墙裙。</summary>
        public float WallBandHeight;
        /// <summary>价值档 0..1：第一版只算不消费（决定容器里的东西值多少钱）。</summary>
        public float ValueTier;
        /// <summary>每 100 ㎡ 容器数 0.15..0.8。</summary>
        public float PropDensity;
        /// <summary>该主题可出的大厅（1..3 个）。</summary>
        public FacilityKind[] LandmarkKinds;
        /// <summary>合法语法 id（≥3，必须存在于 GrammarLibrary）。</summary>
        public string[] Grammars;
        /// <summary>签名设施（跨局稳定，2..4 个）：看到它就知道这片是什么区域。</summary>
        public FacilityKind[] SignatureKinds;
    }

    /// <summary>
    /// 12 条区域主题的签名表。顺序与 <see cref="FloorTheme"/> 一致（下标即枚举值），
    /// 所以整局主题预算（RaidThemePlan）可以直接用枚举值当下标抽取。
    /// </summary>
    public static class ThemeCatalog
    {
        public static readonly ThemeProfile[] All =
        {
            T(FloorTheme.Office, "办公", 0x35505F, 4200f, "CarpetTile", "WoodPanel", 1.02f, 0.35f, 0.45f,
                new[] { FacilityKind.Meeting },
                new[] { "grid", "cubicle", "tilt+14", "tilt-9" },
                new[] { FacilityKind.Office, FacilityKind.Meeting }),

            T(FloorTheme.Admin, "行政", 0x5A4A6B, 3600f, "VenueCarpet", "WoodPanel", 1.20f, 0.55f, 0.35f,
                new[] { FacilityKind.Meeting, FacilityKind.ControlRoom },
                new[] { "hall", "grid", "cubicle", "tilt+14" },
                new[] { FacilityKind.Office, FacilityKind.Meeting, FacilityKind.Archive }),

            T(FloorTheme.DataCenter, "数据机房", 0x2E7A6A, 5000f, "CleanPanel", "ServerPanel", 2.60f, 0.80f, 0.60f,
                new[] { FacilityKind.ServerHall },
                new[] { "span", "grid", "gallery", "tilt+14" },
                new[] { FacilityKind.ServerRoom, FacilityKind.ServerHall, FacilityKind.Riser }),

            T(FloorTheme.ColdChain, "冷链", 0x6BA8E0, 5200f, "EpoxyFloor", "CleanPanel", 2.60f, 0.60f, 0.55f,
                new[] { FacilityKind.ColdRoom },
                new[] { "strip", "gallery", "grid", "tilt+14" },
                new[] { FacilityKind.ColdRoom, FacilityKind.Riser }),

            T(FloorTheme.Manufacturing, "制造", 0x6B5A3A, 4500f, "DiamondPlate", "IndustrialPaint", 1.60f, 0.50f, 0.40f,
                new[] { FacilityKind.Workshop },
                new[] { "strip", "span", "gallery", "tilt+14" },
                new[] { FacilityKind.Workshop, FacilityKind.PipeGallery }),

            T(FloorTheme.Medical, "医疗", 0x94A0A8, 5600f, "TileFloor", "CleanPanel", 2.60f, 0.75f, 0.70f,
                new[] { FacilityKind.IsolationRoom },
                new[] { "cubicle", "grid", "gallery", "tilt+14" },
                new[] { FacilityKind.IsolationRoom, FacilityKind.Toilet }),

            T(FloorTheme.Storage, "仓储", 0x7A6A3A, 3800f, "ConcreteFloor", "IndustrialPaint", 1.20f, 0.45f, 0.35f,
                new[] { FacilityKind.LoadingDock },
                new[] { "strip", "gallery", "cubicle", "tilt+14" },
                new[] { FacilityKind.Storage, FacilityKind.LoadingDock }),

            T(FloorTheme.Logistics, "装卸物流", 0xA08757, 4300f, "ConcreteFloor", "IndustrialPaint", 1.20f, 0.55f, 0.30f,
                new[] { FacilityKind.LoadingDock },
                new[] { "strip", "gallery", "grid", "tilt+14" },
                new[] { FacilityKind.LoadingDock, FacilityKind.Storage }),

            T(FloorTheme.Utilities, "变电储罐", 0xA85A3A, 3400f, "RubberStair", "IndustrialPaint", 1.40f, 0.50f, 0.35f,
                new[] { FacilityKind.Substation },
                new[] { "grid", "gallery", "cubicle", "tilt+14" },
                new[] { FacilityKind.Substation, FacilityKind.TankRoom, FacilityKind.PipeGallery }),

            T(FloorTheme.Control, "中控安防", 0x8A5AA8, 4700f, "TileFloor", "CleanPanel", 2.60f, 0.85f, 0.65f,
                new[] { FacilityKind.ControlRoom },
                new[] { "grid", "cubicle", "hall", "tilt+14" },
                new[] { FacilityKind.ControlRoom, FacilityKind.ServerRoom, FacilityKind.Archive }),

            T(FloorTheme.Infrastructure, "管廊管井", 0x4A6A5A, 3200f, "ConcreteFloor", "IndustrialPaint", 1.80f, 0.30f, 0.25f,
                new[] { FacilityKind.PipeGallery },
                new[] { "gallery", "cubicle", "grid", "tilt+14" },
                new[] { FacilityKind.PipeGallery, FacilityKind.Riser }),

            T(FloorTheme.Living, "生活区", 0xC08A6A, 3000f, "CarpetTile", "WoodPanel", 1.02f, 0.40f, 0.50f,
                new[] { FacilityKind.IsolationRoom },
                new[] { "cubicle", "grid", "gallery", "tilt+14" },
                new[] { FacilityKind.LivingPod, FacilityKind.Toilet }),
        };

        static ThemeProfile T(FloorTheme theme, string name, int accentHex, float kelvin,
            string floorMaterial, string wallMaterial, float wallBandHeight,
            float valueTier, float propDensity,
            FacilityKind[] landmarkKinds, string[] grammars, FacilityKind[] signatureKinds)
        {
            ThemeProfile p;
            p.Theme = theme;
            p.Name = name;
            p.Accent = new Color32((byte)((accentHex >> 16) & 0xFF), (byte)((accentHex >> 8) & 0xFF),
                (byte)(accentHex & 0xFF), 255);
            p.LightKelvin = kelvin;
            p.FloorMaterial = floorMaterial;
            p.WallMaterial = wallMaterial;
            p.WallBandHeight = wallBandHeight;
            p.ValueTier = valueTier;
            p.PropDensity = propDensity;
            p.LandmarkKinds = landmarkKinds;
            p.Grammars = grammars;
            p.SignatureKinds = signatureKinds;
            return p;
        }

        /// <summary>主题的签名；未知枚举值退回办公（纯数据查询，不为一个坏值让生成失败）。</summary>
        public static ThemeProfile Get(FloorTheme t)
        {
            int i = IndexOf(t);
            return i >= 0 ? All[i] : All[0];
        }

        /// <summary>枚举值 → 表下标；未知返回 -1。</summary>
        public static int IndexOf(FloorTheme t)
        {
            for (int i = 0; i < All.Length; i++) if (All[i].Theme == t) return i;
            return -1;
        }
    }
}
