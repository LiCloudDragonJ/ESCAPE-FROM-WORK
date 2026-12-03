using System;
using System.Collections.Generic;
using EscapeFromWork.Rules;
using UnityEngine;

namespace EscapeFromWork.Gameplay
{
    /// <summary>
    /// 黄金 1 号图（方舟大厦 25F–28F）的唯一权威蓝图：
    /// 72m × 56m 四层立体结构，含 F2–F3 挑空中庭、6 条错位实体双跑楼梯、
    /// 4 层对齐中央电梯、玻璃观察隔断、8 撤离点、2 拉闸中控与 48 个容器锚点。
    /// 供场景构建器与 EditMode 单元测试共同消费。
    /// </summary>
    public sealed class GoldMap01Blueprint
    {
        public const float MapWidth = 72f;
        public const float MapDepth = 56f;
        public const int Floors = 4;
        public const float FloorToFloor = 4.2f;
        public const float ClearHeight = 3.4f;
        public const float SlabThickness = 0.8f;
        public const float WallThickness = 0.3f;
        public const float DoorHeight = 2.25f;

        public sealed class SlabDef
        {
            public int FloorIndex;
            public Rect Area;
            public float BottomY;
            public float TopY;
            public string MaterialKey;
            public string CustomTag;
            public bool CastShadows = true;
            public bool HasCollider = true;
            public readonly List<Rect> Cutouts = new List<Rect>();
        }

        public struct WallOpening
        {
            public float OffsetFromStart;
            public float Width;
            public float SillHeight;
            public float Height;
            public bool IsGlass;
        }

        public sealed class WallDef
        {
            public int FloorIndex;
            public Vector2 Start;
            public Vector2 End;
            public float BottomY;
            public float Height;
            public float Thickness;
            public string MaterialKey;
            public readonly List<WallOpening> Openings = new List<WallOpening>();
        }

        public sealed class ArchBoxDef
        {
            public int FloorIndex;
            public Vector3 Center;
            public Vector3 Size;
            public string MaterialKey;
            public bool HasCollider = true;
            public bool CastShadows = true;
        }

        public sealed class StairBuildDef
        {
            public MapStairRecord Record;
            public float BottomY;
            public float TopY;
            public int StepsPerRun;
            public float StepRise;
            public float StepTread;
            public float RunLength;
            public float VestibuleDepth;
            public float MidLandingDepth;
            public Rect UpperCutout;
        }

        public sealed class PropDef
        {
            public int FloorIndex;
            public string PrefabId;
            public Vector3 Position;
            public float Yaw;
            public string Tag;
        }

        public sealed class SignDef
        {
            public int FloorIndex;
            public Vector3 Position;
            public Vector2 Normal;
            public Vector2 Size;
            public string Title;
            public string Subtitle;
            public Color Background;
            public Color Foreground;
        }

        public sealed class LightDef
        {
            public int FloorIndex;
            public Vector3 Position;
            public Color Color;
            public float Range;
            public float Intensity;
            public string PanelMaterialKey;
            public Vector2 PanelSize;
        }

        public readonly List<MapRoomRecord> Rooms = new List<MapRoomRecord>();
        public readonly List<MapCorridorRecord> Corridors = new List<MapCorridorRecord>();
        public readonly List<MapVoidRecord> Voids = new List<MapVoidRecord>();
        public readonly List<MapStairRecord> Stairs = new List<MapStairRecord>();
        public readonly List<MapSpawnRecord> Spawns = new List<MapSpawnRecord>();
        public readonly List<MapExtractionRecord> Extractions = new List<MapExtractionRecord>();
        public readonly List<MapGateRecord> Gates = new List<MapGateRecord>();
        public readonly List<MapContainerAnchor> ContainerAnchors = new List<MapContainerAnchor>();
        public readonly List<MapElevatorStop> ElevatorStops = new List<MapElevatorStop>();

        public readonly List<SlabDef> Slabs = new List<SlabDef>();
        public readonly List<WallDef> Walls = new List<WallDef>();
        public readonly List<ArchBoxDef> ExtraBoxes = new List<ArchBoxDef>();
        public readonly List<StairBuildDef> StairBuilds = new List<StairBuildDef>();
        public readonly List<PropDef> Props = new List<PropDef>();
        public readonly List<SignDef> Signs = new List<SignDef>();
        public readonly List<LightDef> Lights = new List<LightDef>();

        public float PlayableAreaSqm { get; private set; }

        static readonly Rect AtriumVoidRect = new Rect(28f, 22f, 16f, 12f);
        static readonly Rect ElevatorShaftRect = new Rect(33f, 48.6f, 6f, 7.4f);
        static readonly Rect ElevatorLobbyRect = new Rect(33f, 41.2f, 6f, 7.4f);

        public static GoldMap01Blueprint Build()
        {
            var bp = new GoldMap01Blueprint();
            bp.BuildInternal();
            return bp;
        }

        public void ApplyMetadata(HandcraftedMapMetadata meta)
        {
            if (meta == null) return;
            meta.MapId = "gold-01";
            meta.DisplayName = "方舟大厦 · 黄金1号（25F–28F）";
            meta.Width = MapWidth;
            meta.Depth = MapDepth;
            meta.FloorCount = Floors;
            meta.FloorToFloor = FloorToFloor;
            meta.WorldFloors = new[] { 25, 26, 27, 28 };
            meta.FloorThemes = new[]
            {
                "后勤装卸与地下管廊",
                "开放办公与数据中庭",
                "冷链医疗隔离与研发",
                "行政管理与档案天台"
            };
            meta.PlayableAreaSqm = PlayableAreaSqm;

            meta.Rooms = new List<MapRoomRecord>(Rooms);
            meta.Corridors = new List<MapCorridorRecord>(Corridors);
            meta.Voids = new List<MapVoidRecord>(Voids);
            meta.Stairs = new List<MapStairRecord>(Stairs);
            meta.Spawns = new List<MapSpawnRecord>(Spawns);
            meta.Extractions = new List<MapExtractionRecord>(Extractions);
            meta.Gates = new List<MapGateRecord>(Gates);
            meta.ContainerAnchors = new List<MapContainerAnchor>(ContainerAnchors);
            meta.ElevatorStops = new List<MapElevatorStop>(ElevatorStops);
        }

        void BuildInternal()
        {
            BuildElevatorAndVoids();
            BuildStairs();
            BuildCorridors();
            BuildRooms();
            BuildStructuralSlabs();
            BuildWalls();
            BuildSpawnsGatesExtractions();
            BuildProps();
            BuildContainers();
            BuildSignage();
            BuildLighting();
            ComputePlayableArea();
        }

        void BuildElevatorAndVoids()
        {
            for (int f = 0; f < Floors; f++)
            {
                float y = f * FloorToFloor;
                ElevatorStops.Add(new MapElevatorStop
                {
                    FloorIndex = f,
                    Center = new Vector3(36f, y, 52.3f),
                    CabinBounds = new Rect(33.3f, 48.9f, 5.4f, 6.8f),
                    DoorFacingYaw = 180f
                });
            }

            // F3 中庭挑空洞口（向下打通 F2 数据中庭）
            Voids.Add(new MapVoidRecord
            {
                FloorIndex = 2,
                Rect = AtriumVoidRect,
                Name = "中庭挑空洞口（通视 F2）"
            });
        }

        void BuildStairs()
        {
            AddStair("Stair_12_W", 0, 1, new Rect(17.2f, 18.0f, 4.4f, 7.6f), new[] { "South", "East" });
            AddStair("Stair_12_E", 0, 1, new Rect(50.4f, 30.4f, 4.4f, 7.6f), new[] { "South", "West" });

            AddStair("Stair_23_N", 1, 2, new Rect(17.2f, 30.4f, 4.4f, 7.6f), new[] { "South", "East" });
            AddStair("Stair_23_S", 1, 2, new Rect(50.4f, 18.0f, 4.4f, 7.6f), new[] { "South", "West" });

            AddStair("Stair_34_W", 2, 3, new Rect(16.0f, 41.2f, 4.4f, 7.6f), new[] { "South", "West" });
            AddStair("Stair_34_E", 2, 3, new Rect(51.6f, 41.2f, 4.4f, 7.6f), new[] { "South", "East" });
        }

        void AddStair(string id, int fromFloor, int toFloor, Rect fp, string[] doorSides)
        {
            float y0 = fromFloor * FloorToFloor;
            float y1 = toFloor * FloorToFloor;
            const int steps = 12;
            const float rise = 0.175f;
            const float tread = 0.30f;
            const float runLen = steps * tread; // 3.60m
            const float vestDepth = 2.15f;
            const float midDepth = 1.70f;
            float slope = Mathf.Atan(rise / tread) * Mathf.Rad2Deg; // 30.256°

            var cutout = new Rect(fp.xMin + 0.15f, fp.yMin + vestDepth, fp.width - 0.30f, fp.height - vestDepth - 0.15f);
            Voids.Add(new MapVoidRecord
            {
                FloorIndex = toFloor,
                Rect = cutout,
                Name = id + "_Hole"
            });

            var rec = new MapStairRecord
            {
                Id = id,
                FromFloor = fromFloor,
                ToFloor = toFloor,
                Footprint = fp,
                EntryBottom = new Vector3(fp.xMin + 1.15f, y0, fp.yMin + 1.0f),
                EntryTop = new Vector3(fp.xMax - 1.15f, y1, fp.yMin + 1.0f),
                SlopeDegrees = slope,
                DoorSides = doorSides
            };
            Stairs.Add(rec);
            StairBuilds.Add(new StairBuildDef
            {
                Record = rec,
                BottomY = y0,
                TopY = y1,
                StepsPerRun = steps,
                StepRise = rise,
                StepTread = tread,
                RunLength = runLen,
                VestibuleDepth = vestDepth,
                MidLandingDepth = midDepth,
                UpperCutout = cutout
            });

            // 上层洞口南沿西半部分补充 1.1m 高护栏防坠落
            ExtraBoxes.Add(new ArchBoxDef
            {
                FloorIndex = toFloor,
                Center = new Vector3(fp.xMin + 1.175f, y1 + 0.55f, fp.yMin + vestDepth),
                Size = new Vector3(2.05f, 1.1f, 0.12f),
                MaterialKey = "AtriumRailing",
                HasCollider = true
            });
        }

        void BuildCorridors()
        {
            for (int f = 0; f < Floors; f++)
            {
                AddCorridor(f, "内环廊·南", new Rect(21.6f, 14.8f, 28.8f, 3.2f));
                AddCorridor(f, "内环廊·北", new Rect(21.6f, 38.0f, 28.8f, 3.2f));
                AddCorridor(f, "内环廊·西", new Rect(21.6f, 18.0f, 3.2f, 20.0f));
                AddCorridor(f, "内环廊·东", new Rect(47.2f, 18.0f, 3.2f, 20.0f));

                AddCorridor(f, "中央电梯厅", ElevatorLobbyRect);

                AddCorridor(f, "西中横廊", new Rect(8.0f, 25.6f, 13.6f, 4.8f));
                AddCorridor(f, "东中横廊", new Rect(50.4f, 25.6f, 13.6f, 4.8f));
                AddCorridor(f, "西南支廊", new Rect(8.0f, 14.8f, 13.6f, 3.2f));
                AddCorridor(f, "西北支廊", new Rect(8.0f, 38.0f, 13.6f, 3.2f));
                AddCorridor(f, "东南支廊", new Rect(50.4f, 14.8f, 13.6f, 3.2f));
                AddCorridor(f, "东北支廊", new Rect(50.4f, 38.0f, 13.6f, 3.2f));
            }
        }

        void AddCorridor(int floor, string name, Rect rect)
        {
            Corridors.Add(new MapCorridorRecord
            {
                FloorIndex = floor,
                Name = name,
                Rect = rect
            });
        }

        void BuildRooms()
        {
            // ---------- F1 (25F · 后勤装卸与地下管廊，低价值) ----------
            AddRoom("R1_Center", "中央物流集散厅", 0, new Rect(24.8f, 18.0f, 22.4f, 20.0f), "Logistics", 1, false, false, false, true,
                Door("South", 36f, 18f, 2.4f), Door("North", 36f, 38f, 2.4f),
                Door("West", 24.8f, 28f, 2.4f), Door("East", 47.2f, 28f, 2.4f));

            AddRoom("R1_SW_Bay", "西南装卸入口", 0, new Rect(0f, 0f, 8f, 18f), "Logistics", 1, false, false, false, false,
                Door("East", 8f, 16.4f, 2.0f), Door("East", 8f, 8f, 1.8f), Door("North", 4f, 18f, 1.6f));
            AddRoom("R1_S_Dock", "西南月台货场", 0, new Rect(8f, 0f, 16f, 14.8f), "Logistics", 1, false, false, false, false,
                Door("West", 8f, 8f, 1.8f), Door("North", 14f, 14.8f, 2.4f), Door("East", 24f, 7.5f, 1.8f));
            AddRoom("R1_S_Locker", "南翼更衣安保厅", 0, new Rect(24f, 0f, 12f, 14.8f), "Living", 1, false, false, false, false,
                Door("West", 24f, 7.5f, 1.8f), Door("North", 30f, 14.8f, 1.8f), Door("East", 36f, 7.5f, 1.8f));
            AddRoom("R1_S_Pump", "南翼水泵管廊室", 0, new Rect(36f, 0f, 12f, 14.8f), "Utilities", 1, false, false, false, false,
                Door("West", 36f, 7.5f, 1.8f), Door("North", 42f, 14.8f, 1.8f), Door("East", 48f, 7.5f, 1.8f));
            AddRoom("R1_S_Power", "东南主变电室", 0, new Rect(48f, 0f, 16f, 14.8f), "Utilities", 1, false, false, false, false,
                Door("West", 48f, 7.5f, 1.8f), Door("North", 56f, 14.8f, 2.2f), Door("East", 64f, 8f, 1.8f));
            AddRoom("R1_SE_Bay", "东南管廊入口", 0, new Rect(64f, 0f, 8f, 18f), "Utilities", 1, false, false, false, false,
                Door("West", 64f, 8f, 1.8f), Door("West", 64f, 16.4f, 2.0f), Door("North", 68f, 18f, 1.6f));

            AddRoom("R1_W_MidS", "西翼叉车备件库", 0, new Rect(0f, 18f, 8f, 10f), "Storage", 1, false, false, false, false,
                Door("South", 4f, 18f, 1.6f), Door("North", 4f, 28f, 1.6f), Door("East", 8f, 26.8f, 1.8f), Door("East", 8f, 22f, 1.6f));
            AddRoom("R1_W_MidN", "西翼维修车间", 0, new Rect(0f, 28f, 8f, 10f), "Manufacturing", 1, false, false, false, false,
                Door("South", 4f, 28f, 1.6f), Door("East", 8f, 29.2f, 1.8f), Door("East", 8f, 34f, 1.6f), Door("North", 4f, 38f, 1.6f));
            AddRoom("R1_W_Store", "西中周转仓库", 0, new Rect(8f, 18f, 9.2f, 7.6f), "Storage", 1, false, false, false, false,
                Door("South", 12.5f, 18f, 1.8f), Door("North", 12.5f, 25.6f, 1.8f), Door("West", 8f, 22f, 1.6f));
            AddRoom("R1_W_Work", "西上机修间", 0, new Rect(8f, 30.4f, 13.6f, 7.6f), "Manufacturing", 1, false, false, false, false,
                Door("South", 14.5f, 30.4f, 1.8f), Door("North", 14.5f, 38f, 1.8f), Door("East", 21.6f, 34.2f, 1.8f));

            AddRoom("R1_E_Tank", "东下储罐机房", 0, new Rect(50.4f, 18f, 13.6f, 7.6f), "Utilities", 1, false, false, false, false,
                Door("South", 57f, 18f, 1.8f), Door("North", 57f, 25.6f, 1.8f), Door("West", 50.4f, 21.8f, 1.8f));
            AddRoom("R1_E_Valve", "东中管阀控制间", 0, new Rect(54.8f, 30.4f, 9.2f, 7.6f), "Infrastructure", 1, false, false, false, false,
                Door("South", 59f, 30.4f, 1.8f), Door("North", 59f, 38f, 1.8f), Door("East", 64f, 34f, 1.6f));
            AddRoom("R1_E_MidS", "东翼机修平台", 0, new Rect(64f, 18f, 8f, 10f), "Manufacturing", 1, false, false, false, false,
                Door("South", 68f, 18f, 1.6f), Door("West", 64f, 26.8f, 1.8f), Door("North", 68f, 28f, 1.6f));
            AddRoom("R1_E_MidN", "东翼物料间", 0, new Rect(64f, 28f, 8f, 10f), "Storage", 1, false, false, false, false,
                Door("South", 68f, 28f, 1.6f), Door("North", 68f, 38f, 1.6f), Door("West", 64f, 29.2f, 1.8f), Door("West", 64f, 34f, 1.6f));

            AddRoom("R1_NW_Bay", "西北货运通道", 0, new Rect(0f, 38f, 8f, 18f), "Logistics", 1, false, false, false, false,
                Door("South", 4f, 38f, 1.6f), Door("East", 8f, 39.6f, 2.0f), Door("East", 8f, 48f, 1.8f));
            AddRoom("R1_N_Cargo", "北西集装货区", 0, new Rect(8f, 41.2f, 12.4f, 14.8f), "Storage", 1, false, false, false, false,
                Door("West", 8f, 48f, 1.8f), Door("South", 14f, 41.2f, 2.0f), Door("East", 20.4f, 48f, 1.8f));
            AddRoom("R1_N_Dispatch", "北西调度仓", 0, new Rect(20.4f, 41.2f, 12.6f, 14.8f), "Logistics", 1, false, false, false, false,
                Door("West", 20.4f, 48f, 1.8f), Door("South", 26.5f, 41.2f, 2.0f), Door("East", 33f, 45f, 1.8f));
            AddRoom("R1_N_Freight", "北东货梯撤离区", 0, new Rect(39f, 41.2f, 12.6f, 14.8f), "Logistics", 1, false, false, false, false,
                Door("West", 39f, 45f, 1.8f), Door("South", 45.5f, 41.2f, 2.0f), Door("East", 51.6f, 48f, 1.8f));
            AddRoom("R1_N_Rack", "北东重型货架库", 0, new Rect(51.6f, 41.2f, 12.4f, 14.8f), "Storage", 1, false, false, false, false,
                Door("West", 51.6f, 48f, 1.8f), Door("South", 58f, 41.2f, 2.0f), Door("East", 64f, 48f, 1.8f));
            AddRoom("R1_NE_Bay", "东北消防梯出口", 0, new Rect(64f, 38f, 8f, 18f), "Logistics", 1, false, false, false, false,
                Door("South", 68f, 38f, 1.6f), Door("West", 64f, 39.6f, 2.0f), Door("West", 64f, 48f, 1.8f));

            // ---------- F2 (26F · 开放办公与数据中庭，高价值中段 1 + Gate #0) ----------
            AddRoom("R2_Atrium", "中央数据中庭", 1, new Rect(24.8f, 18.0f, 22.4f, 20.0f), "DataCenter", 3, true, false, true, true,
                Door("South", 36f, 18f, 2.6f), Door("North", 36f, 38f, 2.6f),
                Door("West", 24.8f, 28f, 2.6f), Door("East", 47.2f, 28f, 2.6f));

            AddRoom("R2_SW_Basket", "西南擦窗机撤离平台", 1, new Rect(0f, 0f, 8f, 18f), "Office", 2, false, false, false, false,
                Door("East", 8f, 16.4f, 1.8f), Door("East", 8f, 8f, 1.8f), Door("North", 4f, 18f, 1.6f));
            AddRoom("R2_S_OpenOffice", "西南开放工位区", 1, new Rect(8f, 0f, 16f, 14.8f), "Office", 2, true, false, false, false,
                Door("West", 8f, 8f, 1.8f), Door("North", 15f, 14.8f, 2.0f), Door("East", 24f, 7.5f, 1.8f));
            AddRoom("R2_Gate0", "1号拉闸中控室", 1, new Rect(24f, 0f, 12f, 14.8f), "Control", 3, true, true, false, false,
                Door("West", 24f, 7.5f, 1.8f), Door("North", 27.2f, 14.8f, 1.8f), Door("East", 36f, 7.5f, 1.8f));
            AddRoom("R2_S_Pantry", "南翼茶水休息间", 1, new Rect(36f, 0f, 12f, 14.8f), "Living", 2, false, false, false, false,
                Door("West", 36f, 7.5f, 1.8f), Door("North", 42f, 14.8f, 1.8f), Door("East", 48f, 7.5f, 1.8f));
            AddRoom("R2_S_PowerData", "东南精密配电区", 1, new Rect(48f, 0f, 16f, 14.8f), "DataCenter", 3, false, false, false, false,
                Door("West", 48f, 7.5f, 1.8f), Door("North", 56f, 14.8f, 2.0f), Door("East", 64f, 8f, 1.8f));
            AddRoom("R2_SE_Ops", "东南运维值班室", 1, new Rect(64f, 0f, 8f, 18f), "Control", 2, false, false, false, false,
                Door("West", 64f, 8f, 1.8f), Door("West", 64f, 16.4f, 1.8f), Door("North", 68f, 18f, 1.6f));

            AddRoom("R2_W_Print", "西翼文印茶水区", 1, new Rect(0f, 18f, 8f, 10f), "Office", 2, false, false, false, false,
                Door("South", 4f, 18f, 1.6f), Door("North", 4f, 28f, 1.6f), Door("East", 8f, 26.8f, 1.8f), Door("East", 8f, 22f, 1.6f));
            AddRoom("R2_W_Mgr", "西翼玻璃主管室", 1, new Rect(0f, 28f, 8f, 10f), "Office", 3, true, false, false, false,
                Door("South", 4f, 28f, 1.6f), Door("North", 4f, 38f, 1.6f), Door("East", 8f, 29.2f, 1.8f), Door("East", 8f, 34f, 1.6f));
            AddRoom("R2_W_CubicleS", "西中格子间办公区", 1, new Rect(8f, 18f, 9.2f, 7.6f), "Office", 2, true, false, false, false,
                Door("South", 12.5f, 18f, 1.8f), Door("North", 12.5f, 25.6f, 1.8f), Door("West", 8f, 22f, 1.6f));
            AddRoom("R2_W_CubicleN", "西上项目研讨室", 1, new Rect(8f, 30.4f, 9.2f, 7.6f), "Office", 2, true, false, false, false,
                Door("South", 12.5f, 30.4f, 1.8f), Door("North", 12.5f, 38f, 1.8f), Door("West", 8f, 34f, 1.6f));

            AddRoom("R2_E_ServerA", "东下机柜阵列 A", 1, new Rect(54.8f, 18f, 9.2f, 7.6f), "DataCenter", 3, false, false, false, false,
                Door("South", 59f, 18f, 1.8f), Door("North", 59f, 25.6f, 1.8f), Door("East", 64f, 22f, 1.6f));
            AddRoom("R2_E_ServerB", "东上核心机房 B", 1, new Rect(54.8f, 30.4f, 9.2f, 7.6f), "DataCenter", 3, true, false, false, false,
                Door("South", 59f, 30.4f, 1.8f), Door("North", 59f, 38f, 1.8f), Door("East", 64f, 34f, 1.6f));
            AddRoom("R2_E_AC", "东翼精密制冷间", 1, new Rect(64f, 18f, 8f, 10f), "DataCenter", 2, false, false, false, false,
                Door("South", 68f, 18f, 1.6f), Door("North", 68f, 28f, 1.6f), Door("West", 64f, 22f, 1.6f), Door("West", 64f, 26.8f, 1.8f));
            AddRoom("R2_E_ExitHall", "东翼消防梯出口", 1, new Rect(64f, 28f, 8f, 10f), "DataCenter", 2, false, false, false, false,
                Door("South", 68f, 28f, 1.6f), Door("West", 64f, 29.2f, 1.8f), Door("West", 64f, 34f, 1.6f), Door("North", 68f, 38f, 1.6f));

            AddRoom("R2_NW_Office", "西北研发办公厅", 1, new Rect(0f, 38f, 8f, 18f), "Office", 2, false, false, false, false,
                Door("South", 4f, 38f, 1.6f), Door("East", 8f, 39.6f, 1.8f), Door("East", 8f, 48f, 1.8f));
            AddRoom("R2_N_GlassConf", "北西玻璃会议室", 1, new Rect(8f, 41.2f, 12.4f, 14.8f), "Office", 2, true, false, false, false,
                Door("West", 8f, 48f, 1.8f), Door("South", 14f, 41.2f, 1.8f), Door("East", 20.4f, 48f, 1.8f));
            AddRoom("R2_N_NetOps", "北西网络监控室", 1, new Rect(20.4f, 41.2f, 12.6f, 14.8f), "Control", 3, true, false, false, false,
                Door("West", 20.4f, 48f, 1.8f), Door("South", 26.5f, 41.2f, 1.8f), Door("East", 33f, 45f, 1.8f));
            AddRoom("R2_N_ServerHall", "北东核心主机房", 1, new Rect(39f, 41.2f, 12.6f, 14.8f), "DataCenter", 3, false, false, false, false,
                Door("West", 39f, 45f, 1.8f), Door("South", 45.5f, 41.2f, 2.0f), Door("East", 51.6f, 48f, 1.8f));
            AddRoom("R2_N_Patch", "北东配线交换机房", 1, new Rect(51.6f, 41.2f, 12.4f, 14.8f), "DataCenter", 3, false, false, false, false,
                Door("West", 51.6f, 48f, 1.8f), Door("South", 58f, 41.2f, 1.8f), Door("East", 64f, 48f, 1.8f));
            AddRoom("R2_NE_Bay", "东北备份设备室", 1, new Rect(64f, 38f, 8f, 18f), "DataCenter", 2, false, false, false, false,
                Door("West", 64f, 39.6f, 1.8f), Door("West", 64f, 48f, 1.8f), Door("South", 68f, 38f, 1.6f));

            // ---------- F3 (27F · 冷链医疗隔离与研发，高价值中段 2 + 中庭玻璃回廊 + Gate #1) ----------
            AddRoom("R3_Mezzanine", "中庭空中玻璃回廊", 2, new Rect(24.8f, 18.0f, 22.4f, 20.0f), "Medical", 3, true, false, true, true,
                Door("South", 36f, 18f, 2.6f), Door("North", 36f, 38f, 2.6f),
                Door("West", 24.8f, 28f, 2.6f), Door("East", 47.2f, 28f, 2.6f));

            AddRoom("R3_SW_Airlock", "西南风淋消杀间", 2, new Rect(0f, 0f, 8f, 18f), "Medical", 2, false, false, false, false,
                Door("East", 8f, 16.4f, 1.8f), Door("East", 8f, 8f, 1.8f), Door("North", 4f, 18f, 1.6f));
            AddRoom("R3_S_WardA", "西南重症隔离区", 2, new Rect(8f, 0f, 16f, 14.8f), "Medical", 3, true, false, false, false,
                Door("West", 8f, 8f, 1.8f), Door("North", 15f, 14.8f, 2.0f), Door("East", 24f, 7.5f, 1.8f));
            AddRoom("R3_S_BioLab", "南翼生物样本实验室", 2, new Rect(24f, 0f, 24f, 14.8f), "Medical", 3, true, false, false, true,
                Door("West", 24f, 7.5f, 1.8f), Door("North", 36f, 14.8f, 2.4f), Door("East", 48f, 7.5f, 1.8f));
            AddRoom("R3_S_ColdPack", "东南冷链分拣大厅", 2, new Rect(48f, 0f, 16f, 14.8f), "ColdChain", 3, false, false, false, false,
                Door("West", 48f, 7.5f, 1.8f), Door("North", 56f, 14.8f, 2.2f), Door("East", 64f, 8f, 1.8f));
            AddRoom("R3_SE_Freight", "东南专用货梯井", 2, new Rect(64f, 0f, 8f, 18f), "ColdChain", 2, false, false, false, false,
                Door("West", 64f, 8f, 1.8f), Door("West", 64f, 16.4f, 1.8f), Door("North", 68f, 18f, 1.6f));

            AddRoom("R3_W_CleanPrep", "西翼洁净准备室", 2, new Rect(0f, 18f, 8f, 10f), "Medical", 2, false, false, false, false,
                Door("South", 4f, 18f, 1.6f), Door("North", 4f, 28f, 1.6f), Door("East", 8f, 26.8f, 1.8f), Door("East", 8f, 22f, 1.6f));
            AddRoom("R3_W_IsoPod", "西翼隔离观察舱", 2, new Rect(0f, 28f, 8f, 10f), "Medical", 3, true, false, false, false,
                Door("South", 4f, 28f, 1.6f), Door("North", 4f, 38f, 1.6f), Door("East", 8f, 29.2f, 1.8f), Door("East", 8f, 34f, 1.6f));
            AddRoom("R3_W_WardB", "西下洁净病房", 2, new Rect(8f, 18f, 13.6f, 7.6f), "Medical", 3, true, false, false, false,
                Door("South", 14.5f, 18f, 1.8f), Door("North", 14.5f, 25.6f, 1.8f), Door("West", 8f, 22f, 1.6f));
            AddRoom("R3_W_Pharm", "西上药剂配置室", 2, new Rect(8f, 30.4f, 9.2f, 7.6f), "Medical", 3, false, false, false, false,
                Door("South", 12.5f, 30.4f, 1.8f), Door("North", 12.5f, 38f, 1.8f), Door("West", 8f, 34f, 1.6f));

            AddRoom("R3_E_ColdVaultA", "东下深冷冷库 A", 2, new Rect(54.8f, 18f, 9.2f, 7.6f), "ColdChain", 3, false, false, false, false,
                Door("South", 59f, 18f, 1.8f), Door("North", 59f, 25.6f, 1.8f), Door("East", 64f, 22f, 1.6f));
            AddRoom("R3_E_ColdVaultB", "东上超低温冷库 B", 2, new Rect(50.4f, 30.4f, 13.6f, 7.6f), "ColdChain", 3, false, false, false, false,
                Door("South", 57f, 30.4f, 1.8f), Door("North", 57f, 38f, 1.8f), Door("West", 50.4f, 34f, 1.8f));
            AddRoom("R3_E_Chiller", "东翼制冷机组间", 2, new Rect(64f, 18f, 8f, 10f), "ColdChain", 2, false, false, false, false,
                Door("South", 68f, 18f, 1.6f), Door("North", 68f, 28f, 1.6f), Door("West", 64f, 22f, 1.6f), Door("West", 64f, 26.8f, 1.8f));
            AddRoom("R3_E_Cryo", "东翼样本冷冻间", 2, new Rect(64f, 28f, 8f, 10f), "ColdChain", 3, false, false, false, false,
                Door("South", 68f, 28f, 1.6f), Door("West", 64f, 29.2f, 1.8f), Door("North", 68f, 38f, 1.6f));

            AddRoom("R3_NW_Wash", "西北洗消检验间", 2, new Rect(0f, 38f, 8f, 18f), "Medical", 2, false, false, false, false,
                Door("South", 4f, 38f, 1.6f), Door("East", 8f, 39.6f, 1.8f), Door("East", 8f, 45f, 1.8f));
            AddRoom("R3_N_CleanEntry", "北西无菌缓冲区", 2, new Rect(8f, 41.2f, 8f, 7.6f), "Medical", 2, false, false, false, false,
                Door("West", 8f, 45f, 1.8f), Door("South", 12f, 41.2f, 1.8f), Door("North", 12f, 48.8f, 1.6f));
            AddRoom("R3_N_LabN", "北西生物档案室", 2, new Rect(8f, 48.8f, 12.4f, 7.2f), "Medical", 2, false, false, false, false,
                Door("South", 12f, 48.8f, 1.6f), Door("East", 20.4f, 52.4f, 1.6f));
            AddRoom("R3_Gate1", "2号安防拉闸中控", 2, new Rect(20.4f, 41.2f, 12.6f, 14.8f), "Control", 3, true, true, false, false,
                Door("South", 26.5f, 41.2f, 1.8f), Door("East", 33f, 45f, 1.8f), Door("West", 20.4f, 52.4f, 1.6f));
            AddRoom("R3_N_ColdMain", "北东大型冷链库", 2, new Rect(39f, 41.2f, 12.6f, 14.8f), "ColdChain", 3, false, false, false, false,
                Door("West", 39f, 45f, 1.8f), Door("South", 45.5f, 41.2f, 2.0f), Door("East", 51.6f, 52.4f, 1.6f));
            AddRoom("R3_N_ColdCtrl", "北东冷库监控间", 2, new Rect(51.6f, 48.8f, 12.4f, 7.2f), "ColdChain", 2, false, false, false, false,
                Door("West", 51.6f, 52.4f, 1.6f), Door("South", 60f, 48.8f, 1.6f));
            AddRoom("R3_N_Fire", "北东消防梯出口", 2, new Rect(56f, 41.2f, 8f, 7.6f), "ColdChain", 2, false, false, false, false,
                Door("South", 60f, 41.2f, 1.8f), Door("North", 60f, 48.8f, 1.6f), Door("East", 64f, 45f, 1.8f));
            AddRoom("R3_NE_ColdBay", "东北冷链设备室", 2, new Rect(64f, 38f, 8f, 18f), "ColdChain", 2, false, false, false, false,
                Door("West", 64f, 39.6f, 1.8f), Door("West", 64f, 45f, 1.8f), Door("South", 68f, 38f, 1.6f));

            // ---------- F4 (28F · 行政管理与档案天台层，中低价值) ----------
            AddRoom("R4_Skylight", "中央天窗行政大厅", 3, new Rect(24.8f, 18.0f, 22.4f, 20.0f), "Admin", 2, false, false, false, true,
                Door("South", 36f, 18f, 2.6f), Door("North", 36f, 38f, 2.6f),
                Door("West", 24.8f, 28f, 2.6f), Door("East", 47.2f, 28f, 2.6f));

            AddRoom("R4_SW_Rappel", "西南天台索降撤离点", 3, new Rect(0f, 0f, 8f, 18f), "Admin", 1, false, false, false, false,
                Door("East", 8f, 16.4f, 2.0f), Door("East", 8f, 8f, 1.8f), Door("North", 4f, 18f, 1.6f));
            AddRoom("R4_S_Canteen", "西南员工休息厅", 3, new Rect(8f, 0f, 16f, 14.8f), "Living", 1, false, false, false, false,
                Door("West", 8f, 8f, 1.8f), Door("North", 15f, 14.8f, 2.0f), Door("East", 24f, 7.5f, 1.8f));
            AddRoom("R4_S_Basket", "南翼擦窗机撤离区", 3, new Rect(24f, 0f, 12f, 14.8f), "Admin", 2, true, false, false, false,
                Door("West", 24f, 7.5f, 1.8f), Door("North", 30f, 14.8f, 1.8f), Door("East", 36f, 7.5f, 1.8f));
            AddRoom("R4_S_Lounge", "南翼行政茶歇室", 3, new Rect(36f, 0f, 12f, 14.8f), "Living", 2, false, false, false, false,
                Door("West", 36f, 7.5f, 1.8f), Door("North", 42f, 14.8f, 1.8f), Door("East", 48f, 7.5f, 1.8f));
            AddRoom("R4_S_Archive", "东南高密档案库", 3, new Rect(48f, 0f, 16f, 14.8f), "Admin", 2, false, false, false, false,
                Door("West", 48f, 7.5f, 1.8f), Door("North", 56f, 14.8f, 2.0f), Door("East", 64f, 8f, 1.8f));
            AddRoom("R4_SE_Bay", "东南屋面服务入口", 3, new Rect(64f, 0f, 8f, 18f), "Admin", 1, false, false, false, false,
                Door("West", 64f, 8f, 1.8f), Door("West", 64f, 16.4f, 2.0f), Door("North", 68f, 18f, 1.6f));

            AddRoom("R4_W_ExecA", "西翼总助办公室", 3, new Rect(0f, 18f, 8f, 10f), "Admin", 2, false, false, false, false,
                Door("South", 4f, 18f, 1.6f), Door("North", 4f, 28f, 1.6f), Door("East", 8f, 26.8f, 1.8f), Door("East", 8f, 22f, 1.6f));
            AddRoom("R4_W_Toilet", "西翼行政卫生间", 3, new Rect(0f, 28f, 8f, 10f), "Living", 1, false, false, false, false,
                Door("South", 4f, 28f, 1.6f), Door("North", 4f, 38f, 1.6f), Door("East", 8f, 29.2f, 1.8f), Door("East", 8f, 34f, 1.6f));
            AddRoom("R4_W_BoardA", "西下董事大会议室", 3, new Rect(8f, 18f, 13.6f, 7.6f), "Admin", 2, true, false, false, false,
                Door("South", 14.5f, 18f, 2.0f), Door("North", 14.5f, 25.6f, 2.0f), Door("West", 8f, 22f, 1.6f));
            AddRoom("R4_W_BoardB", "西上战略决策室", 3, new Rect(8f, 30.4f, 13.6f, 7.6f), "Admin", 2, true, false, false, false,
                Door("South", 14.5f, 30.4f, 1.8f), Door("North", 14.5f, 38f, 1.8f), Door("West", 8f, 34f, 1.6f));

            AddRoom("R4_E_ArchVaultA", "东下机密档案库", 3, new Rect(50.4f, 18f, 13.6f, 7.6f), "Admin", 2, false, false, false, false,
                Door("South", 57f, 18f, 1.8f), Door("North", 57f, 25.6f, 1.8f), Door("West", 50.4f, 21.8f, 1.8f));
            AddRoom("R4_E_ArchVaultB", "东上阅览档案室", 3, new Rect(50.4f, 30.4f, 13.6f, 7.6f), "Admin", 2, false, false, false, false,
                Door("South", 57f, 30.4f, 1.8f), Door("North", 57f, 38f, 1.8f), Door("West", 50.4f, 34f, 1.8f));
            AddRoom("R4_E_Rest", "东翼值班休息室", 3, new Rect(64f, 18f, 8f, 10f), "Living", 1, false, false, false, false,
                Door("South", 68f, 18f, 1.6f), Door("West", 64f, 26.8f, 1.8f), Door("North", 68f, 28f, 1.6f));
            AddRoom("R4_E_Print", "东翼文印归档间", 3, new Rect(64f, 28f, 8f, 10f), "Admin", 1, false, false, false, false,
                Door("South", 68f, 28f, 1.6f), Door("North", 68f, 38f, 1.6f), Door("West", 64f, 29.2f, 1.8f));

            AddRoom("R4_NW_Bay", "西北消防梯入口", 3, new Rect(0f, 38f, 8f, 18f), "Admin", 1, false, false, false, false,
                Door("South", 4f, 38f, 1.6f), Door("East", 8f, 39.6f, 2.0f), Door("East", 8f, 45f, 1.8f));
            AddRoom("R4_N_Recp", "北西接待前厅", 3, new Rect(8f, 41.2f, 8f, 7.6f), "Admin", 1, false, false, false, false,
                Door("West", 8f, 45f, 1.8f), Door("South", 12f, 41.2f, 1.8f), Door("North", 12f, 48.8f, 1.6f));
            AddRoom("R4_N_Director", "北西董事长套间", 3, new Rect(8f, 48.8f, 12.4f, 7.2f), "Admin", 2, true, false, false, false,
                Door("South", 12f, 48.8f, 1.6f), Door("East", 20.4f, 52.4f, 1.6f));
            AddRoom("R4_N_Legal", "北西法务合规厅", 3, new Rect(20.4f, 41.2f, 12.6f, 14.8f), "Admin", 2, false, false, false, false,
                Door("South", 26.5f, 41.2f, 1.8f), Door("East", 33f, 45f, 1.8f), Door("West", 20.4f, 52.4f, 1.6f));
            AddRoom("R4_N_Finance", "北东财务金库室", 3, new Rect(39f, 41.2f, 12.6f, 14.8f), "Admin", 2, false, false, false, false,
                Door("West", 39f, 45f, 1.8f), Door("South", 45.5f, 41.2f, 1.8f), Door("East", 51.6f, 52.4f, 1.6f));
            AddRoom("R4_N_VaultArch", "北东票据档案室", 3, new Rect(51.6f, 48.8f, 12.4f, 7.2f), "Admin", 2, false, false, false, false,
                Door("West", 51.6f, 52.4f, 1.6f), Door("South", 60f, 48.8f, 1.6f));
            AddRoom("R4_N_Lobby", "北东楼梯前室", 3, new Rect(56f, 41.2f, 8f, 7.6f), "Admin", 1, false, false, false, false,
                Door("South", 60f, 41.2f, 1.8f), Door("North", 60f, 48.8f, 1.6f), Door("East", 64f, 45f, 1.8f));
            AddRoom("R4_NE_Bay", "东北屋面货运入口", 3, new Rect(64f, 38f, 8f, 18f), "Admin", 1, false, false, false, false,
                Door("South", 68f, 38f, 1.6f), Door("West", 64f, 39.6f, 2.0f), Door("West", 64f, 45f, 1.8f));
        }

        void AddRoom(
            string id,
            string name,
            int floorIndex,
            Rect rect,
            string theme,
            int valueTier,
            bool hasGlass,
            bool isGate,
            bool isAtrium,
            bool isLandmark,
            params MapDoorRecord[] doors)
        {
            var r = new MapRoomRecord
            {
                Id = id,
                Name = name,
                FloorIndex = floorIndex,
                Rect = rect,
                Theme = theme,
                ValueTier = valueTier,
                HasGlassWall = hasGlass,
                IsGateRoom = isGate,
                IsAtrium = isAtrium,
                IsLandmark = isLandmark,
                WallDoors = new List<MapDoorRecord>(doors ?? Array.Empty<MapDoorRecord>())
            };
            r.DoorCount = r.WallDoors.Count;
            Rooms.Add(r);
        }

        static MapDoorRecord Door(string side, float x, float z, float width)
        {
            return new MapDoorRecord
            {
                Side = side,
                Center = new Vector2(x, z),
                Width = width
            };
        }

        void BuildStructuralSlabs()
        {
            // F1 底层结构地面 [-0.4, -0.02]
            Slabs.Add(new SlabDef
            {
                FloorIndex = 0,
                Area = new Rect(0f, 0f, MapWidth, MapDepth),
                BottomY = -0.4f,
                TopY = -0.02f,
                MaterialKey = "ConcreteWall"
            });

            // 夹层结构楼板（[3.42, 4.18], [7.62, 8.38], [11.82, 12.58]）— 精确减去上层楼梯洞口与 F3 中庭洞口
            for (int f = 1; f < Floors; f++)
            {
                float topY = f * FloorToFloor - 0.02f;
                float botY = (f - 1) * FloorToFloor + ClearHeight + 0.02f;
                var slab = new SlabDef
                {
                    FloorIndex = f,
                    Area = new Rect(0f, 0f, MapWidth, MapDepth),
                    BottomY = botY,
                    TopY = topY,
                    MaterialKey = "ConcreteWall"
                };
                for (int v = 0; v < Voids.Count; v++)
                {
                    if (Voids[v].FloorIndex == f) slab.Cutouts.Add(Voids[v].Rect);
                }
                Slabs.Add(slab);

                // 吊顶面层薄板
                var ceil = new SlabDef
                {
                    FloorIndex = f - 1,
                    Area = new Rect(0f, 0f, MapWidth, MapDepth),
                    BottomY = (f - 1) * FloorToFloor + ClearHeight,
                    TopY = (f - 1) * FloorToFloor + ClearHeight + 0.02f,
                    MaterialKey = f - 1 == 0 ? "ConcreteWall" : "Ceiling",
                    HasCollider = false,
                    CustomTag = "Ceiling"
                };
                for (int v = 0; v < Voids.Count; v++)
                {
                    if (Voids[v].FloorIndex == f) ceil.Cutouts.Add(Voids[v].Rect);
                }
                Slabs.Add(ceil);
            }

            // F4 顶层吊顶与屋顶结构板
            float f4Ceil = 3 * FloorToFloor + ClearHeight;
            Slabs.Add(new SlabDef
            {
                FloorIndex = 3,
                Area = new Rect(0f, 0f, MapWidth, MapDepth),
                BottomY = f4Ceil,
                TopY = f4Ceil + 0.02f,
                MaterialKey = "Ceiling",
                HasCollider = false
            });
            Slabs.Add(new SlabDef
            {
                FloorIndex = 3,
                Area = new Rect(0f, 0f, MapWidth, MapDepth),
                BottomY = f4Ceil + 0.02f,
                TopY = f4Ceil + 0.60f,
                MaterialKey = "ConcreteWall",
                CustomTag = "Roof"
            });

            // 房间与走廊的面层地板薄板（[floorY - 0.02, floorY]），确保各区材质视觉可辨且零 Z-fighting
            for (int i = 0; i < Corridors.Count; i++)
            {
                MapCorridorRecord c = Corridors[i];
                float y = c.FloorIndex * FloorToFloor;
                Slabs.Add(new SlabDef
                {
                    FloorIndex = c.FloorIndex,
                    Area = c.Rect,
                    BottomY = y - 0.02f,
                    TopY = y,
                    MaterialKey = c.FloorIndex == 0 ? "ConcreteFloor"
                        : c.FloorIndex == 1 ? "CarpetTile"
                        : c.FloorIndex == 2 ? "VinylFloor" : "VenueCarpet",
                    HasCollider = false
                });
            }

            for (int i = 0; i < Rooms.Count; i++)
            {
                MapRoomRecord r = Rooms[i];
                float y = r.FloorIndex * FloorToFloor;
                var finish = new SlabDef
                {
                    FloorIndex = r.FloorIndex,
                    Area = r.Rect,
                    BottomY = y - 0.02f,
                    TopY = y,
                    MaterialKey = FloorMaterialForRoom(r),
                    HasCollider = false
                };
                for (int v = 0; v < Voids.Count; v++)
                {
                    if (Voids[v].FloorIndex == r.FloorIndex && finish.Area.Overlaps(Voids[v].Rect))
                    {
                        finish.Cutouts.Add(Voids[v].Rect);
                    }
                }
                Slabs.Add(finish);
            }
        }

        static string FloorMaterialForRoom(MapRoomRecord r)
        {
            if (r.IsGateRoom) return "EpoxyFloor";
            switch (r.Theme)
            {
                case "Logistics":
                case "Storage":
                case "Manufacturing": return "ConcreteFloor";
                case "Utilities":
                case "Infrastructure": return "DiamondPlate";
                case "DataCenter": return "EpoxyFloor";
                case "ColdChain": return "DiamondPlate";
                case "Medical": return "TileFloor";
                case "Control": return "RubberFloor";
                case "Living": return "VinylFloor";
                case "Admin": return r.IsLandmark ? "WoodFloor" : "VenueCarpet";
                default: return "CarpetTile";
            }
        }

        static string WallMaterialForFloor(int floorIndex, string zoneHint = null)
        {
            if (!string.IsNullOrEmpty(zoneHint)) return zoneHint;
            switch (floorIndex)
            {
                case 0: return "ConcreteWall";
                case 1: return "PaintedWall";
                case 2: return "CleanPanel";
                default: return "WoodPanel";
            }
        }

        void BuildWalls()
        {
            for (int f = 0; f < Floors; f++)
            {
                float y = f * FloorToFloor;
                float h = ClearHeight + 0.02f;
                string baseWall = WallMaterialForFloor(f);

                // 外墙四边
                AddWall(f, new Vector2(0f, 0f), new Vector2(MapWidth, 0f), y, h, baseWall);
                AddWall(f, new Vector2(0f, MapDepth), new Vector2(MapWidth, MapDepth), y, h, baseWall);
                AddWall(f, new Vector2(0f, 0f), new Vector2(0f, MapDepth), y, h, baseWall);
                AddWall(f, new Vector2(MapWidth, 0f), new Vector2(MapWidth, MapDepth), y, h, baseWall);

                // 电梯井（四层完全对齐，南 wall Z=48.6 开 2.4m 双开门）
                AddWall(f, new Vector2(33f, 48.6f), new Vector2(39f, 48.6f), y, h, "Core",
                    DoorOpen(3.0f, 2.4f));
                AddWall(f, new Vector2(33f, 48.6f), new Vector2(33f, 56f), y, h, "Core");
                AddWall(f, new Vector2(39f, 48.6f), new Vector2(39f, 56f), y, h, "Core");

                // 走廊东西翼分段墙（防 56m 贯通直视线，带错位防火门洞）
                AddWall(f, new Vector2(21.6f, 14.8f), new Vector2(21.6f, 18.0f), y, h, baseWall, DoorOpen(1.2f, 1.8f));
                AddWall(f, new Vector2(50.4f, 14.8f), new Vector2(50.4f, 18.0f), y, h, baseWall, DoorOpen(2.0f, 1.8f));
                AddWall(f, new Vector2(21.6f, 38.0f), new Vector2(21.6f, 41.2f), y, h, baseWall, DoorOpen(2.0f, 1.8f));
                AddWall(f, new Vector2(50.4f, 38.0f), new Vector2(50.4f, 41.2f), y, h, baseWall, DoorOpen(1.2f, 1.8f));

                // 东西外侧 X=8 / X=64 主分割线（0..56）
                BuildVerticalDividerLine(f, 8f, y, h, baseWall);
                BuildVerticalDividerLine(f, 64f, y, h, baseWall);

                // 南条与内环底线 Z=14.8（8..64）
                BuildSouthLine(f, y, h, baseWall);
                // 北条与内环顶线 Z=41.2（8..64）
                BuildNorthLine(f, y, h, baseWall);

                // 中央区四面围墙（X=24.8, X=47.2, Z=18.0, Z=38.0）
                BuildCentralCoreWalls(f, y, h);

                // 左右翼内部分隔（按楼层定制）
                BuildWingInteriorWalls(f, y, h);
            }

            // F3 中庭挑空护栏（1.1m 高矮墙 + 玻璃栏板）
            float y3 = 2 * FloorToFloor;
            AddWall(2, new Vector2(28f, 22f), new Vector2(44f, 22f), y3, 1.1f, "AtriumRailing",
                GlassOpen(2.5f, 4.5f, 0.45f, 0.55f), GlassOpen(8.0f, 4.5f, 0.45f, 0.55f), GlassOpen(13.5f, 4.5f, 0.45f, 0.55f));
            AddWall(2, new Vector2(28f, 34f), new Vector2(44f, 34f), y3, 1.1f, "AtriumRailing",
                GlassOpen(2.5f, 4.5f, 0.45f, 0.55f), GlassOpen(8.0f, 4.5f, 0.45f, 0.55f), GlassOpen(13.5f, 4.5f, 0.45f, 0.55f));
            AddWall(2, new Vector2(28f, 22f), new Vector2(28f, 34f), y3, 1.1f, "AtriumRailing",
                GlassOpen(3.0f, 4.5f, 0.45f, 0.55f), GlassOpen(9.0f, 4.5f, 0.45f, 0.55f));
            AddWall(2, new Vector2(44f, 22f), new Vector2(44f, 34f), y3, 1.1f, "AtriumRailing",
                GlassOpen(3.0f, 4.5f, 0.45f, 0.55f), GlassOpen(9.0f, 4.5f, 0.45f, 0.55f));

            // 6 条楼梯间封闭围墙（同时建在上下两层，保证每条楼梯双面门且安全围合）
            for (int i = 0; i < StairBuilds.Count; i++)
            {
                BuildStairEnclosure(StairBuilds[i]);
            }
        }

        void BuildVerticalDividerLine(int f, float x, float y, float h, string wallMat)
        {
            bool west = x < 36f;
            // Z ∈ [0, 14.8]：房间对房间门
            AddWall(f, new Vector2(x, 0f), new Vector2(x, 14.8f), y, h, wallMat, DoorOpen(8.0f, 1.8f));
            // Z ∈ [14.8, 18.0]：支廊入口门
            AddWall(f, new Vector2(x, 14.8f), new Vector2(x, 18.0f), y, h, wallMat, DoorOpen(1.6f, 2.0f));
            // Z ∈ [18.0, 25.6]
            if (west)
                AddWall(f, new Vector2(x, 18.0f), new Vector2(x, 25.6f), y, h, f == 2 ? "CleanPanel" : wallMat, DoorOpen(4.0f, 1.6f));
            else if (f == 0)
                AddWall(f, new Vector2(x, 18.0f), new Vector2(x, 25.6f), y, h, wallMat);
            else
                AddWall(f, new Vector2(x, 18.0f), new Vector2(x, 25.6f), y, h, f == 1 ? "ServerPanel" : wallMat, DoorOpen(4.0f, 1.6f));
            // Z ∈ [25.6, 30.4]：中横廊入口（分成 [25.6,28] 与 [28,30.4] 两个房间的门）
            AddWall(f, new Vector2(x, 25.6f), new Vector2(x, 28.0f), y, h, wallMat, DoorOpen(1.2f, 1.8f));
            AddWall(f, new Vector2(x, 28.0f), new Vector2(x, 30.4f), y, h, wallMat, DoorOpen(1.2f, 1.8f));
            // Z ∈ [30.4, 38.0]
            bool eastDoorAt34 = west || f != 3;
            if (eastDoorAt34)
                AddWall(f, new Vector2(x, 30.4f), new Vector2(x, 38.0f), y, h, f == 1 ? "ServerPanel" : wallMat, DoorOpen(3.6f, 1.6f));
            else
                AddWall(f, new Vector2(x, 30.4f), new Vector2(x, 38.0f), y, h, wallMat);
            // Z ∈ [38.0, 41.2]：北支廊入口门
            AddWall(f, new Vector2(x, 38.0f), new Vector2(x, 41.2f), y, h, wallMat, DoorOpen(1.6f, 2.0f));
            // Z ∈ [41.2, 56.0]：北角房间门
            AddWall(f, new Vector2(x, 41.2f), new Vector2(x, 56.0f), y, h, wallMat,
                f >= 2 ? DoorOpen(3.8f, 1.8f) : DoorOpen(6.8f, 1.8f));

            // Z=18, Z=28, Z=38 位于外侧区 [0..8] 和 [64..72] 的横隔墙（全楼层保持外环打通，消除单面墙房间）
            float sx0 = west ? 0f : 64f;
            float sx1 = sx0 + 8f;
            AddWall(f, new Vector2(sx0, 18f), new Vector2(sx1, 18f), y, h, wallMat, DoorOpen(4f, 1.6f));
            AddWall(f, new Vector2(sx0, 28f), new Vector2(sx1, 28f), y, h, wallMat, DoorOpen(4f, 1.6f));
            AddWall(f, new Vector2(sx0, 38f), new Vector2(sx1, 38f), y, h, wallMat, DoorOpen(4f, 1.6f));
        }

        void BuildSouthLine(int f, float y, float h, string baseWall)
        {
            // Z=14.8 横贯 8..64
            AddWall(f, new Vector2(8f, 14.8f), new Vector2(24f, 14.8f), y, h, baseWall,
                f == 1
                    ? new[] { DoorOpen(7f, 2.0f), GlassOpen(12f, 4.0f, 0.95f, 1.35f) }
                    : new[] { DoorOpen(7f, 2.2f) });

            if (f == 2)
            {
                // F3 南侧为整间 24..48 BioLab（带玻璃观察窗）
                AddWall(f, new Vector2(24f, 14.8f), new Vector2(48f, 14.8f), y, h, "CleanPanel",
                    DoorOpen(12f, 2.4f), GlassOpen(5.5f, 5.0f, 0.95f, 1.35f), GlassOpen(18.5f, 5.0f, 0.95f, 1.35f));
            }
            else
            {
                string leftMat = f == 1 ? "IndustrialPaint" : baseWall;
                if (f == 1)
                {
                    AddWall(f, new Vector2(24f, 14.8f), new Vector2(36f, 14.8f), y, h, leftMat,
                        DoorOpen(3.2f, 1.8f), GlassOpen(8.0f, 4.5f, 0.95f, 1.35f));
                }
                else
                {
                    AddWall(f, new Vector2(24f, 14.8f), new Vector2(36f, 14.8f), y, h, leftMat,
                        DoorOpen(6.0f, 1.8f));
                }
                AddWall(f, new Vector2(36f, 14.8f), new Vector2(48f, 14.8f), y, h, baseWall, DoorOpen(6.0f, 1.8f));
                AddWall(f, new Vector2(36f, 0f), new Vector2(36f, 14.8f), y, h, baseWall, DoorOpen(7.5f, 1.8f));
            }

            AddWall(f, new Vector2(48f, 14.8f), new Vector2(64f, 14.8f), y, h, f == 2 ? "ColdMetal" : baseWall,
                DoorOpen(8.0f, 2.2f));

            // 南条纵向隔墙 X=24, X=48
            AddWall(f, new Vector2(24f, 0f), new Vector2(24f, 14.8f), y, h, baseWall, DoorOpen(7.5f, 1.8f));
            AddWall(f, new Vector2(48f, 0f), new Vector2(48f, 14.8f), y, h, baseWall, DoorOpen(7.5f, 1.8f));
        }

        void BuildNorthLine(int f, float y, float h, string baseWall)
        {
            // Z=41.2 横贯 8..33 与 39..64（33..39 是电梯厅口，不砌墙）
            if (f <= 1)
            {
                // F1 / F2 没有 Stair_34
                AddWall(f, new Vector2(8f, 41.2f), new Vector2(20.4f, 41.2f), y, h, baseWall,
                    f == 1
                        ? new[] { DoorOpen(6f, 1.8f), GlassOpen(10f, 3.0f, 0.95f, 1.35f) }
                        : new[] { DoorOpen(6f, 2.0f) });
                AddWall(f, new Vector2(20.4f, 41.2f), new Vector2(33f, 41.2f), y, h, f == 1 ? "ServerPanel" : baseWall,
                    f == 1
                        ? new[] { DoorOpen(6.1f, 1.8f), GlassOpen(2.5f, 3.2f, 0.95f, 1.35f) }
                        : new[] { DoorOpen(6.1f, 2.0f) });
                AddWall(f, new Vector2(39f, 41.2f), new Vector2(51.6f, 41.2f), y, h, f == 1 ? "ServerPanel" : baseWall,
                    DoorOpen(6.5f, 2.0f));
                AddWall(f, new Vector2(51.6f, 41.2f), new Vector2(64f, 41.2f), y, h, f == 1 ? "ServerPanel" : baseWall,
                    DoorOpen(6.4f, 2.0f));

                AddWall(f, new Vector2(20.4f, 41.2f), new Vector2(20.4f, 56f), y, h, baseWall, DoorOpen(6.8f, 1.8f));
                AddWall(f, new Vector2(51.6f, 41.2f), new Vector2(51.6f, 56f), y, h, baseWall, DoorOpen(6.8f, 1.8f));
            }
            else
            {
                // F3 / F4 有 Stair_34_W ([16.0, 20.4] × [41.2, 48.8]) 与 Stair_34_E ([51.6, 56.0] × [41.2, 48.8])
                AddWall(f, new Vector2(8f, 41.2f), new Vector2(16f, 41.2f), y, h, baseWall, DoorOpen(4.0f, 1.8f));
                AddWall(f, new Vector2(20.4f, 41.2f), new Vector2(33f, 41.2f), y, h, f == 2 ? "IndustrialPaint" : baseWall,
                    f == 2
                        ? new[] { DoorOpen(6.1f, 1.8f), GlassOpen(10.0f, 3.2f, 0.95f, 1.35f) }
                        : new[] { DoorOpen(6.1f, 1.8f) });
                AddWall(f, new Vector2(39f, 41.2f), new Vector2(51.6f, 41.2f), y, h, f == 2 ? "ColdMetal" : baseWall,
                    DoorOpen(6.5f, 2.0f));
                AddWall(f, new Vector2(56f, 41.2f), new Vector2(64f, 41.2f), y, h, f == 2 ? "ColdMetal" : baseWall,
                    DoorOpen(4.0f, 1.8f));

                // Z=48.8 与 X=20.4/51.6(48.8..56) 分隔墙
                AddWall(f, new Vector2(8f, 48.8f), new Vector2(16f, 48.8f), y, h, baseWall, DoorOpen(4.0f, 1.6f));
                AddWall(f, new Vector2(56f, 48.8f), new Vector2(64f, 48.8f), y, h, baseWall, DoorOpen(4.0f, 1.6f));
                AddWall(f, new Vector2(20.4f, 48.8f), new Vector2(20.4f, 56f), y, h, baseWall, DoorOpen(3.6f, 1.6f));
                AddWall(f, new Vector2(51.6f, 48.8f), new Vector2(51.6f, 56f), y, h, baseWall, DoorOpen(3.6f, 1.6f));
            }

            // 电梯厅两侧进房间门（X=33, X=39, Z∈[41.2, 48.6]）
            AddWall(f, new Vector2(33f, 41.2f), new Vector2(33f, 48.6f), y, h, baseWall, DoorOpen(3.8f, 1.8f));
            AddWall(f, new Vector2(39f, 41.2f), new Vector2(39f, 48.6f), y, h, baseWall, DoorOpen(3.8f, 1.8f));
        }

        void BuildCentralCoreWalls(int f, float y, float h)
        {
            string mat = f == 0 ? "ConcreteWall"
                : f == 1 ? "ServerPanel"
                : f == 2 ? "CleanPanel" : "WoodPanel";

            // F2 (1) 与 F3 (2) 中庭四面带大玻璃采光观察窗！
            if (f == 1 || f == 2)
            {
                AddWall(f, new Vector2(24.8f, 18f), new Vector2(47.2f, 18f), y, h, mat,
                    DoorOpen(11.2f, 2.6f), GlassOpen(5.0f, 5.2f, 0.90f, 1.45f), GlassOpen(17.4f, 5.2f, 0.90f, 1.45f));
                AddWall(f, new Vector2(24.8f, 38f), new Vector2(47.2f, 38f), y, h, mat,
                    DoorOpen(11.2f, 2.6f), GlassOpen(5.0f, 5.2f, 0.90f, 1.45f), GlassOpen(17.4f, 5.2f, 0.90f, 1.45f));
                AddWall(f, new Vector2(24.8f, 18f), new Vector2(24.8f, 38f), y, h, mat,
                    DoorOpen(10.0f, 2.6f), GlassOpen(4.5f, 4.4f, 0.90f, 1.45f), GlassOpen(15.5f, 4.4f, 0.90f, 1.45f));
                AddWall(f, new Vector2(47.2f, 18f), new Vector2(47.2f, 38f), y, h, mat,
                    DoorOpen(10.0f, 2.6f), GlassOpen(4.5f, 4.4f, 0.90f, 1.45f), GlassOpen(15.5f, 4.4f, 0.90f, 1.45f));
            }
            else
            {
                AddWall(f, new Vector2(24.8f, 18f), new Vector2(47.2f, 18f), y, h, mat, DoorOpen(11.2f, 2.6f));
                AddWall(f, new Vector2(24.8f, 38f), new Vector2(47.2f, 38f), y, h, mat, DoorOpen(11.2f, 2.6f));
                AddWall(f, new Vector2(24.8f, 18f), new Vector2(24.8f, 38f), y, h, mat, DoorOpen(10.0f, 2.6f));
                AddWall(f, new Vector2(47.2f, 18f), new Vector2(47.2f, 38f), y, h, mat, DoorOpen(10.0f, 2.6f));
            }
        }

        void BuildWingInteriorWalls(int f, float y, float h)
        {
            string baseWall = WallMaterialForFloor(f);

            // 西翼：Z=18, Z=25.6, Z=30.4, Z=38（跳过已由 Stair_12_W 或 Stair_23_N 占用的区间）
            bool hasWBottomStair = f == 0 || f == 1;
            bool hasWTopStair = f == 1 || f == 2;
            float wBotEnd = hasWBottomStair ? 17.2f : 21.6f;
            float wTopEnd = hasWTopStair ? 17.2f : 21.6f;

            // Z=18 (8..wBotEnd)
            AddWall(f, new Vector2(8f, 18f), new Vector2(wBotEnd, 18f), y, h, f == 2 ? "CleanPanel" : baseWall,
                f == 1 ? new[] { DoorOpen(4.5f, 1.8f), GlassOpen(7.5f, 2.4f, 0.95f, 1.35f) } : new[] { DoorOpen(wBotEnd - 8f > 10f ? 6.5f : 4.5f, 1.8f) });
            // Z=25.6 (8..wBotEnd)
            AddWall(f, new Vector2(8f, 25.6f), new Vector2(wBotEnd, 25.6f), y, h, f == 2 ? "CleanPanel" : baseWall,
                DoorOpen(wBotEnd - 8f > 10f ? 6.5f : 4.5f, 1.8f));
            // Z=30.4 (8..wTopEnd)
            AddWall(f, new Vector2(8f, 30.4f), new Vector2(wTopEnd, 30.4f), y, h, f == 2 ? "CleanPanel" : baseWall,
                DoorOpen(wTopEnd - 8f > 10f ? 6.5f : 4.5f, 1.8f));
            // Z=38 (8..wTopEnd)
            AddWall(f, new Vector2(8f, 38f), new Vector2(wTopEnd, 38f), y, h, f == 2 ? "CleanPanel" : baseWall,
                f == 1 || f == 3
                    ? new[] { DoorOpen(wTopEnd - 8f > 10f ? 6.5f : 4.5f, 1.8f), GlassOpen(2.2f, 2.6f, 0.95f, 1.35f) }
                    : new[] { DoorOpen(wTopEnd - 8f > 10f ? 6.5f : 4.5f, 1.8f) });

            // X=21.6 上未占用的走廊隔墙
            if (!hasWBottomStair)
                AddWall(f, new Vector2(21.6f, 18f), new Vector2(21.6f, 25.6f), y, h, baseWall, DoorOpen(3.8f, 1.8f));
            if (!hasWTopStair)
                AddWall(f, new Vector2(21.6f, 30.4f), new Vector2(21.6f, 38f), y, h, baseWall, DoorOpen(3.8f, 1.8f));

            // 东翼：Z=18, Z=25.6, Z=30.4, Z=38
            bool hasEBottomStair = f == 1 || f == 2;
            bool hasETopStair = f == 0 || f == 1;
            float eBotStart = hasEBottomStair ? 54.8f : 50.4f;
            float eTopStart = hasETopStair ? 54.8f : 50.4f;

            string eMat = f == 1 ? "ServerPanel" : f == 2 ? "ColdMetal" : baseWall;
            AddWall(f, new Vector2(eBotStart, 18f), new Vector2(64f, 18f), y, h, eMat, DoorOpen((64f - eBotStart) * 0.5f, 1.8f));
            AddWall(f, new Vector2(eBotStart, 25.6f), new Vector2(64f, 25.6f), y, h, eMat, DoorOpen((64f - eBotStart) * 0.5f, 1.8f));
            AddWall(f, new Vector2(eTopStart, 30.4f), new Vector2(64f, 30.4f), y, h, eMat, DoorOpen((64f - eTopStart) * 0.5f, 1.8f));
            AddWall(f, new Vector2(eTopStart, 38f), new Vector2(64f, 38f), y, h, eMat, DoorOpen((64f - eTopStart) * 0.5f, 1.8f));

            if (!hasEBottomStair)
                AddWall(f, new Vector2(50.4f, 18f), new Vector2(50.4f, 25.6f), y, h, eMat, DoorOpen(3.8f, 1.8f));
            if (!hasETopStair)
                AddWall(f, new Vector2(50.4f, 30.4f), new Vector2(50.4f, 38f), y, h, eMat, DoorOpen(3.8f, 1.8f));
        }

        void BuildStairEnclosure(StairBuildDef sb)
        {
            Rect fp = sb.Record.Footprint;
            float y0 = sb.BottomY;
            float y1 = sb.TopY;
            float h = ClearHeight + 0.02f;
            float doorZ = 1.15f; // 落在 [0.15, 2.15] 平台中点，双层无遮挡

            bool hasSouth = HasSide(sb.Record.DoorSides, "South");
            bool hasWest = HasSide(sb.Record.DoorSides, "West");
            bool hasEast = HasSide(sb.Record.DoorSides, "East");

            int[] floors = { sb.Record.FromFloor, sb.Record.ToFloor };
            for (int k = 0; k < floors.Length; k++)
            {
                int fl = floors[k];
                float fy = fl * FloorToFloor;
                string mat = WallMaterialForFloor(fl, "ConcreteWall");

                if (hasSouth)
                    AddWall(fl, new Vector2(fp.xMin, fp.yMin), new Vector2(fp.xMax, fp.yMin), fy, h, mat, DoorOpen(fp.width * 0.5f, 1.6f));
                else
                    AddWall(fl, new Vector2(fp.xMin, fp.yMin), new Vector2(fp.xMax, fp.yMin), fy, h, mat);

                AddWall(fl, new Vector2(fp.xMin, fp.yMax), new Vector2(fp.xMax, fp.yMax), fy, h, mat);

                if (hasWest)
                    AddWall(fl, new Vector2(fp.xMin, fp.yMin), new Vector2(fp.xMin, fp.yMax), fy, h, mat, DoorOpen(doorZ, 1.5f));
                else
                    AddWall(fl, new Vector2(fp.xMin, fp.yMin), new Vector2(fp.xMin, fp.yMax), fy, h, mat);

                if (hasEast)
                    AddWall(fl, new Vector2(fp.xMax, fp.yMin), new Vector2(fp.xMax, fp.yMax), fy, h, mat, DoorOpen(doorZ, 1.5f));
                else
                    AddWall(fl, new Vector2(fp.xMax, fp.yMin), new Vector2(fp.xMax, fp.yMax), fy, h, mat);
            }

            // 中段楼梯楼板补齐：上层 [0.15, 2.15] 到达平台（下层上方头顶预留 3.4m 净高）
            Slabs.Add(new SlabDef
            {
                FloorIndex = sb.Record.ToFloor,
                Area = new Rect(fp.xMin + 0.15f, fp.yMin + 0.15f, fp.width - 0.30f, sb.VestibuleDepth - 0.15f),
                BottomY = y1 - SlabThickness,
                TopY = y1,
                MaterialKey = "RubberStair"
            });

            // 中转平台（+2.1m，覆盖整间楼梯间宽度）
            float midY = y0 + sb.StepsPerRun * sb.StepRise;
            ExtraBoxes.Add(new ArchBoxDef
            {
                FloorIndex = sb.Record.FromFloor,
                Center = new Vector3(fp.center.x, midY - 0.10f, fp.yMin + sb.VestibuleDepth + sb.RunLength + sb.MidLandingDepth * 0.5f),
                Size = new Vector3(fp.width - 0.30f, 0.20f, sb.MidLandingDepth),
                MaterialKey = "RubberStair",
                HasCollider = true
            });
            // unused parameter y1 suppression not needed
        }

        static bool HasSide(string[] sides, string target)
        {
            if (sides == null) return false;
            for (int i = 0; i < sides.Length; i++)
            {
                if (string.Equals(sides[i], target, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        void AddWall(int floor, Vector2 start, Vector2 end, float bottomY, float height, string matKey, params WallOpening[] openings)
        {
            var w = new WallDef
            {
                FloorIndex = floor,
                Start = start,
                End = end,
                BottomY = bottomY,
                Height = height,
                Thickness = WallThickness,
                MaterialKey = matKey
            };
            if (openings != null)
            {
                for (int i = 0; i < openings.Length; i++) w.Openings.Add(openings[i]);
            }
            Walls.Add(w);
        }

        static WallOpening DoorOpen(float offset, float width)
        {
            return new WallOpening
            {
                OffsetFromStart = offset,
                Width = width,
                SillHeight = 0f,
                Height = DoorHeight,
                IsGlass = false
            };
        }

        static WallOpening GlassOpen(float offset, float width, float sill, float height)
        {
            return new WallOpening
            {
                OffsetFromStart = offset,
                Width = width,
                SillHeight = sill,
                Height = height,
                IsGlass = true
            };
        }

        void BuildSpawnsGatesExtractions()
        {
            // Bottom Spawns (F1)
            Spawns.Add(new MapSpawnRecord { Id = "Spawn_F1_SW", FloorIndex = 0, Side = SpawnSide.Bottom, Position = new Vector3(4f, 0.05f, 6f), Yaw = 0f });
            Spawns.Add(new MapSpawnRecord { Id = "Spawn_F1_SE", FloorIndex = 0, Side = SpawnSide.Bottom, Position = new Vector3(68f, 0.05f, 6f), Yaw = 0f });
            Spawns.Add(new MapSpawnRecord { Id = "Spawn_F1_NW", FloorIndex = 0, Side = SpawnSide.Bottom, Position = new Vector3(4f, 0.05f, 49f), Yaw = 180f });

            // Top Spawns (F4)
            Spawns.Add(new MapSpawnRecord { Id = "Spawn_F4_NW", FloorIndex = 3, Side = SpawnSide.Top, Position = new Vector3(4f, 3 * FloorToFloor + 0.05f, 49f), Yaw = 180f });
            Spawns.Add(new MapSpawnRecord { Id = "Spawn_F4_NE", FloorIndex = 3, Side = SpawnSide.Top, Position = new Vector3(68f, 3 * FloorToFloor + 0.05f, 49f), Yaw = 180f });
            Spawns.Add(new MapSpawnRecord { Id = "Spawn_F4_SE", FloorIndex = 3, Side = SpawnSide.Top, Position = new Vector3(68f, 3 * FloorToFloor + 0.05f, 6f), Yaw = 0f });

            // Gates (2)
            Gates.Add(new MapGateRecord
            {
                Id = 0,
                FloorIndex = 1,
                Controls = SpawnSide.Bottom,
                RoomName = "1号拉闸中控室",
                Position = new Vector3(30f, FloorToFloor, 7.5f)
            });
            Gates.Add(new MapGateRecord
            {
                Id = 1,
                FloorIndex = 2,
                Controls = SpawnSide.Top,
                RoomName = "2号安防拉闸中控",
                Position = new Vector3(26.5f, 2 * FloorToFloor, 48.5f)
            });

            // Extractions (8 total: 4 Bottom, 4 Top)
            // F1: Top 免费 ×2（避开 F1 Bottom 出生点）
            Extractions.Add(new MapExtractionRecord
            {
                Id = "F1-FireStair", FloorIndex = 0, Owner = SpawnSide.Top, Gated = false, GateId = -1,
                ClosesInFinalThreeMinutes = true, ChannelSeconds = 20f, Label = "25F 东北消防梯",
                Position = new Vector3(68f, 0f, 49f)
            });
            Extractions.Add(new MapExtractionRecord
            {
                Id = "F1-Freight", FloorIndex = 0, Owner = SpawnSide.Top, Gated = false, GateId = -1,
                ClosesInFinalThreeMinutes = false, ChannelSeconds = 25f, Label = "25F 北东货梯井",
                Position = new Vector3(46f, 0f, 51.5f)
            });

            // F2: Top 拉闸 ×2 (Gate #1)
            Extractions.Add(new MapExtractionRecord
            {
                Id = "F2-FireStair", FloorIndex = 1, Owner = SpawnSide.Top, Gated = true, GateId = 1,
                ClosesInFinalThreeMinutes = false, ChannelSeconds = 20f, Label = "26F 东翼消防梯",
                Position = new Vector3(68f, FloorToFloor, 33f)
            });
            Extractions.Add(new MapExtractionRecord
            {
                Id = "F2-WindowBasket", FloorIndex = 1, Owner = SpawnSide.Top, Gated = true, GateId = 1,
                ClosesInFinalThreeMinutes = false, ChannelSeconds = 25f, Label = "26F 西南擦窗机",
                Position = new Vector3(4f, FloorToFloor, 9f)
            });

            // F3: Bottom 拉闸 ×2 (Gate #0)
            Extractions.Add(new MapExtractionRecord
            {
                Id = "F3-FireStair", FloorIndex = 2, Owner = SpawnSide.Bottom, Gated = true, GateId = 0,
                ClosesInFinalThreeMinutes = false, ChannelSeconds = 20f, Label = "27F 北东消防梯",
                Position = new Vector3(60f, 2 * FloorToFloor, 45f)
            });
            Extractions.Add(new MapExtractionRecord
            {
                Id = "F3-Freight", FloorIndex = 2, Owner = SpawnSide.Bottom, Gated = true, GateId = 0,
                ClosesInFinalThreeMinutes = false, ChannelSeconds = 25f, Label = "27F 东南专用货梯",
                Position = new Vector3(68f, 2 * FloorToFloor, 9f)
            });

            // F4: Bottom 免费 ×2（避开 F4 Top 出生点）
            Extractions.Add(new MapExtractionRecord
            {
                Id = "F4-RoofRappel", FloorIndex = 3, Owner = SpawnSide.Bottom, Gated = false, GateId = -1,
                ClosesInFinalThreeMinutes = true, ChannelSeconds = 30f, Label = "28F 西南天台索降",
                Position = new Vector3(4f, 3 * FloorToFloor, 6f)
            });
            Extractions.Add(new MapExtractionRecord
            {
                Id = "F4-WindowBasket", FloorIndex = 3, Owner = SpawnSide.Bottom, Gated = false, GateId = -1,
                ClosesInFinalThreeMinutes = false, ChannelSeconds = 25f, Label = "28F 南翼擦窗机",
                Position = new Vector3(28f, 3 * FloorToFloor, 4f)
            });

            // 地标发信台底座（撤离金标 / 拉闸青标 / 出生绿标）
            for (int i = 0; i < Extractions.Count; i++)
            {
                MapExtractionRecord e = Extractions[i];
                ExtraBoxes.Add(new ArchBoxDef
                {
                    FloorIndex = e.FloorIndex,
                    Center = new Vector3(e.Position.x, e.Position.y + 0.03f, e.Position.z),
                    Size = new Vector3(2.8f, 0.06f, 2.8f),
                    MaterialKey = "BeaconExtraction",
                    HasCollider = false
                });
            }
            for (int i = 0; i < Gates.Count; i++)
            {
                MapGateRecord g = Gates[i];
                ExtraBoxes.Add(new ArchBoxDef
                {
                    FloorIndex = g.FloorIndex,
                    Center = new Vector3(g.Position.x, g.Position.y + 0.52f, g.Position.z),
                    Size = new Vector3(0.75f, 1.04f, 0.75f),
                    MaterialKey = "BeaconGate",
                    HasCollider = true
                });
            }
            for (int i = 0; i < Spawns.Count; i++)
            {
                MapSpawnRecord s = Spawns[i];
                ExtraBoxes.Add(new ArchBoxDef
                {
                    FloorIndex = s.FloorIndex,
                    Center = new Vector3(s.Position.x, s.FloorIndex * FloorToFloor + 0.02f, s.Position.z),
                    Size = new Vector3(2.4f, 0.04f, 2.4f),
                    MaterialKey = "BeaconSpawn",
                    HasCollider = false
                });
            }
        }

        void BuildProps()
        {
            // ---------- F1 (25F · 后勤装卸与地下管廊) ----------
            float y0 = 0f;
            // 中央物流集散厅 [24.8..47.2] × [18..38]
            AddProp(0, "P_forklift", 28.5f, y0, 22.0f, 35f, "logistics");
            AddProp(0, "P_forklift", 43.0f, y0, 33.5f, 215f, "logistics");
            AddProp(0, "P_pallet_stack", 32.0f, y0, 22.5f, 0f, "cover");
            AddProp(0, "P_wooden_crate", 33.6f, y0, 22.5f, 10f, "cover");
            AddProp(0, "P_pallet_stack", 39.5f, y0, 22.5f, 90f, "cover");
            AddProp(0, "P_crate_stack", 41.2f, y0, 23.0f, 0f, "cover");
            AddProp(0, "P_container", 31.5f, y0, 31.0f, 0f, "cover");
            AddProp(0, "P_container", 40.5f, y0, 31.0f, 180f, "cover");
            AddProp(0, "P_shelf_unit", 27.0f, y0, 35.8f, 0f, "shelf");
            AddProp(0, "P_shelf_unit", 44.5f, y0, 20.0f, 180f, "shelf");
            // 南月台货场 [8..24] × [0..14.8]
            AddProp(0, "P_forklift", 14.0f, y0, 4.5f, 90f, "dock");
            AddProp(0, "P_pallet_stack", 10.5f, y0, 3.0f, 0f, "dock");
            AddProp(0, "P_wooden_crate", 19.5f, y0, 4.0f, 0f, "dock");
            AddProp(0, "P_plastic_crate", 20.6f, y0, 4.0f, 0f, "dock");
            AddProp(0, "P_storage_rack", 11.0f, y0, 11.5f, 0f, "dock");
            // 南翼更衣安保厅 [24..36] × [0..14.8]
            AddProp(0, "P_changing_locker", 26.5f, y0, 2.0f, 0f, "locker");
            AddProp(0, "P_changing_locker", 28.0f, y0, 2.0f, 0f, "locker");
            AddProp(0, "P_changing_locker", 29.5f, y0, 2.0f, 0f, "locker");
            AddProp(0, "P_desk", 32.5f, y0, 10.5f, 180f, "guard");
            AddProp(0, "P_office_chair", 32.5f, y0, 11.5f, 180f, "guard");
            // 东南变电与水泵区 [36..64] × [0..14.8]
            AddProp(0, "P_pump", 39.5f, y0, 4.0f, 0f, "utility");
            AddProp(0, "P_pump", 43.0f, y0, 4.0f, 0f, "utility");
            AddProp(0, "P_valve_group", 45.5f, y0, 11.5f, 180f, "utility");
            AddProp(0, "P_transformer", 52.0f, y0, 4.5f, 0f, "power");
            AddProp(0, "P_transformer", 58.0f, y0, 4.5f, 0f, "power");
            AddProp(0, "P_hv_cabinet", 52.0f, y0, 12.2f, 180f, "power");
            AddProp(0, "P_power_cabinet", 60.5f, y0, 12.2f, 180f, "power");
            AddProp(0, "P_cable_spool", 55.0f, y0, 9.5f, 30f, "power");
            // 东下储罐机房 & 机修
            AddProp(0, "P_tank", 54.0f, y0, 21.5f, 0f, "tank");
            AddProp(0, "P_tank", 60.5f, y0, 21.5f, 0f, "tank");
            AddProp(0, "P_pipe_rack", 57.0f, y0, 36.2f, 180f, "pipe");
            AddProp(0, "P_workbench_v2", 13.0f, y0, 34.5f, 0f, "shop");
            AddProp(0, "P_machine_tool", 17.0f, y0, 34.5f, 180f, "shop");
            AddProp(0, "P_tool_cart", 10.2f, y0, 21.5f, 90f, "shop");
            AddProp(0, "P_barrel", 3.0f, y0, 22.0f, 0f, "barrel");
            AddProp(0, "P_barrel", 3.8f, y0, 22.0f, 0f, "barrel");
            AddProp(0, "P_shelf_unit", 14.0f, y0, 52.0f, 180f, "cargo");
            AddProp(0, "P_pallet", 26.0f, y0, 51.0f, 0f, "cargo");
            AddProp(0, "P_shelf_unit", 57.5f, y0, 52.0f, 180f, "cargo");
            AddProp(0, "P_fire_cabinet", 21.95f, y0, 36.5f, 90f, "safety");
            AddProp(0, "P_extinguisher", 21.95f, y0, 19.2f, 90f, "safety");

            // ---------- F2 (26F · 开放办公与数据中庭) ----------
            float y1 = FloorToFloor;
            // 中央数据中庭 [24.8..47.2] × [18..38]
            AddProp(1, "P_main_console", 36.0f, y1, 28.0f, 180f, "atrium");
            AddProp(1, "P_office_chair", 36.0f, y1, 29.2f, 180f, "atrium");
            AddProp(1, "P_server_rack", 30.0f, y1, 24.5f, 0f, "atrium");
            AddProp(1, "P_server_rack", 31.0f, y1, 24.5f, 0f, "atrium");
            AddProp(1, "P_server_rack", 41.0f, y1, 24.5f, 0f, "atrium");
            AddProp(1, "P_server_rack", 42.0f, y1, 24.5f, 0f, "atrium");
            AddProp(1, "P_server_rack", 30.0f, y1, 31.5f, 180f, "atrium");
            AddProp(1, "P_server_rack", 41.0f, y1, 31.5f, 180f, "atrium");
            AddProp(1, "P_row_header_cabinet", 29.0f, y1, 28.0f, 90f, "atrium");
            AddProp(1, "P_row_header_cabinet", 43.0f, y1, 28.0f, 270f, "atrium");
            // 1号拉闸中控室 [24..36] × [0..14.8]
            AddProp(1, "P_big_screen_wall", 30.0f, y1, 2.0f, 0f, "gate0");
            AddProp(1, "P_control_console", 30.0f, y1, 4.2f, 0f, "gate0");
            AddProp(1, "P_office_chair", 30.0f, y1, 5.2f, 0f, "gate0");
            AddProp(1, "P_patch_panel_rack", 34.5f, y1, 3.0f, 270f, "gate0");
            // 西南开放工位区 [8..24] × [0..14.8]（聚类工位）
            AddProp(1, "P_desk", 12.0f, y1, 4.5f, 0f, "office");
            AddProp(1, "P_office_chair", 12.0f, y1, 3.6f, 0f, "office");
            AddProp(1, "P_desk", 16.0f, y1, 4.5f, 0f, "office");
            AddProp(1, "P_office_chair", 16.0f, y1, 3.6f, 0f, "office");
            AddProp(1, "P_partition", 14.0f, y1, 6.0f, 0f, "office");
            AddProp(1, "P_desk", 12.0f, y1, 9.5f, 180f, "office");
            AddProp(1, "P_desk", 16.0f, y1, 9.5f, 180f, "office");
            AddProp(1, "P_file_cabinet", 20.5f, y1, 2.0f, 0f, "office");
            // 南翼茶水间 [36..48] × [0..14.8]
            AddProp(1, "P_vending_machine", 44.5f, y1, 2.0f, 0f, "pantry");
            AddProp(1, "P_water_cooler_v2", 42.5f, y1, 2.0f, 0f, "pantry");
            AddProp(1, "P_mini_fridge", 40.5f, y1, 2.0f, 0f, "pantry");
            AddProp(1, "P_dining_table", 41.5f, y1, 9.5f, 0f, "pantry");
            // 东翼机房 [54.8..64] × [18..25.6] & [54.8..64] × [30.4..38] & [39..64] × [41.2..56]
            AddProp(1, "P_server_rack", 57.5f, y1, 21.5f, 0f, "server");
            AddProp(1, "P_server_rack", 59.0f, y1, 21.5f, 0f, "server");
            AddProp(1, "P_server_rack", 60.5f, y1, 21.5f, 0f, "server");
            AddProp(1, "P_server_rack", 57.5f, y1, 34.0f, 0f, "server");
            AddProp(1, "P_server_rack", 59.0f, y1, 34.0f, 0f, "server");
            AddProp(1, "P_precision_ac", 67.5f, y1, 21.0f, 270f, "server");
            AddProp(1, "P_server_rack", 43.0f, y1, 50.0f, 0f, "server");
            AddProp(1, "P_server_rack", 45.0f, y1, 50.0f, 0f, "server");
            AddProp(1, "P_server_rack", 47.0f, y1, 50.0f, 0f, "server");
            AddProp(1, "P_patch_panel_rack", 56.5f, y1, 52.0f, 180f, "server");
            AddProp(1, "P_patch_panel_rack", 58.0f, y1, 52.0f, 180f, "server");
            AddProp(1, "P_meeting_table", 14.0f, y1, 49.0f, 0f, "conf");
            AddProp(1, "P_conference_chair", 13.0f, y1, 47.8f, 0f, "conf");
            AddProp(1, "P_conference_chair", 15.0f, y1, 47.8f, 0f, "conf");
            AddProp(1, "P_screen_wall", 26.5f, y1, 54.0f, 180f, "netops");
            AddProp(1, "P_printer_unit", 4.0f, y1, 22.0f, 90f, "print");
            AddProp(1, "P_desk", 3.5f, y1, 33.0f, 90f, "mgr");
            AddProp(1, "P_sofa", 3.5f, y1, 36.2f, 180f, "mgr");

            // ---------- F3 (27F · 冷链医疗隔离与研发) ----------
            float y2 = 2 * FloorToFloor;
            // 中庭回廊周边
            AddProp(2, "P_medical_cart", 26.4f, y2, 24.0f, 90f, "mezz");
            AddProp(2, "P_med_cabinet", 45.8f, y2, 26.0f, 270f, "mezz");
            AddProp(2, "P_insulated_box", 35.5f, y2, 36.4f, 180f, "mezz");
            // 2号安防拉闸中控 [20.4..33] × [41.2..56]
            AddProp(2, "P_big_screen_wall", 26.5f, y2, 54.2f, 180f, "gate1");
            AddProp(2, "P_control_console", 26.5f, y2, 51.8f, 180f, "gate1");
            AddProp(2, "P_office_chair", 26.5f, y2, 50.8f, 180f, "gate1");
            // 西翼医疗隔离区
            AddProp(2, "P_air_shower", 4.0f, y2, 4.0f, 0f, "med");
            AddProp(2, "P_hospital_bed", 12.0f, y2, 4.5f, 0f, "med");
            AddProp(2, "P_iv_stand", 13.0f, y2, 4.5f, 0f, "med");
            AddProp(2, "P_hospital_bed", 18.0f, y2, 4.5f, 0f, "med");
            AddProp(2, "P_med_cabinet", 15.0f, y2, 1.8f, 0f, "med");
            AddProp(2, "P_med_cabinet", 20.5f, y2, 1.8f, 0f, "med");
            AddProp(2, "P_medical_cart", 15.0f, y2, 9.5f, 180f, "med");
            AddProp(2, "P_isolation_pod", 3.5f, y2, 33.0f, 90f, "med");
            AddProp(2, "P_isolation_bed", 13.5f, y2, 21.8f, 0f, "med");
            AddProp(2, "P_clean_bench", 12.0f, y2, 34.5f, 180f, "med");
            AddProp(2, "P_pass_box", 10.5f, y2, 45.5f, 90f, "med");
            // 南翼生物样本实验室（Boss 区域，大柱网+掩体）[24..48] × [0..14.8]
            AddProp(2, "P_clean_bench", 29.0f, y2, 5.0f, 0f, "lab");
            AddProp(2, "P_clean_bench", 36.0f, y2, 5.0f, 0f, "lab");
            AddProp(2, "P_clean_bench", 43.0f, y2, 5.0f, 0f, "lab");
            AddProp(2, "P_isolation_pod", 32.0f, y2, 10.2f, 180f, "lab");
            AddProp(2, "P_isolation_pod", 40.0f, y2, 10.2f, 180f, "lab");
            AddProp(2, "P_med_cabinet", 26.0f, y2, 11.5f, 90f, "lab");
            // 东翼冷链冷库
            AddProp(2, "P_cold_shelf", 52.0f, y2, 4.0f, 0f, "cold");
            AddProp(2, "P_cold_shelf", 57.0f, y2, 4.0f, 0f, "cold");
            AddProp(2, "P_cold_fan", 55.0f, y2, 10.5f, 180f, "cold");
            AddProp(2, "P_insulated_box", 59.0f, y2, 10.5f, 0f, "cold");
            AddProp(2, "P_cold_shelf", 59.0f, y2, 21.8f, 0f, "cold");
            AddProp(2, "P_chiller_unit", 68.0f, y2, 22.5f, 270f, "cold");
            AddProp(2, "P_cold_shelf", 55.0f, y2, 34.5f, 180f, "cold");
            AddProp(2, "P_cold_shelf", 59.0f, y2, 34.5f, 180f, "cold");
            AddProp(2, "P_cold_shelf", 45.0f, y2, 49.5f, 0f, "cold");
            AddProp(2, "P_chiller_unit", 45.0f, y2, 53.5f, 180f, "cold");

            // ---------- F4 (28F · 行政管理与档案天台层) ----------
            float y3 = 3 * FloorToFloor;
            // 中央天窗行政大厅 [24.8..47.2] × [18..38]
            AddProp(3, "P_sofa", 32.5f, y3, 25.5f, 90f, "lounge");
            AddProp(3, "P_coffee_table", 34.2f, y3, 25.5f, 0f, "lounge");
            AddProp(3, "P_sofa", 39.5f, y3, 25.5f, 270f, "lounge");
            AddProp(3, "P_sofa", 36.0f, y3, 31.0f, 180f, "lounge");
            AddProp(3, "P_coffee_table", 36.0f, y3, 29.2f, 0f, "lounge");
            AddProp(3, "P_plant", 27.0f, y3, 20.5f, 0f, "lounge");
            AddProp(3, "P_plant", 45.0f, y3, 20.5f, 0f, "lounge");
            AddProp(3, "P_plant", 27.0f, y3, 35.5f, 0f, "lounge");
            AddProp(3, "P_plant", 45.0f, y3, 35.5f, 0f, "lounge");
            AddProp(3, "P_sign_stand", 36.0f, y3, 21.5f, 180f, "lounge");
            // 董事大会议室 [8..21.6] × [18..25.6] & 战略决策室 [8..21.6] × [30.4..38]
            AddProp(3, "P_meeting_table", 14.5f, y3, 21.8f, 0f, "board");
            AddProp(3, "P_conference_chair", 13.5f, y3, 20.6f, 0f, "board");
            AddProp(3, "P_conference_chair", 15.5f, y3, 20.6f, 0f, "board");
            AddProp(3, "P_conference_chair", 13.5f, y3, 23.0f, 180f, "board");
            AddProp(3, "P_conference_chair", 15.5f, y3, 23.0f, 180f, "board");
            AddProp(3, "P_whiteboard", 10.5f, y3, 21.8f, 90f, "board");
            AddProp(3, "P_meeting_table", 14.5f, y3, 34.2f, 0f, "board");
            AddProp(3, "P_desk", 14.0f, y3, 52.5f, 180f, "director");
            AddProp(3, "P_sofa", 11.0f, y3, 51.0f, 90f, "director");
            // 东翼高密档案库
            AddProp(3, "P_archive_shelf", 54.0f, y3, 20.5f, 0f, "archive");
            AddProp(3, "P_archive_shelf", 58.0f, y3, 20.5f, 0f, "archive");
            AddProp(3, "P_compact_shelf", 54.0f, y3, 23.2f, 180f, "archive");
            AddProp(3, "P_compact_shelf", 58.0f, y3, 23.2f, 180f, "archive");
            AddProp(3, "P_archive_shelf", 54.0f, y3, 34.2f, 0f, "archive");
            AddProp(3, "P_compact_shelf", 58.0f, y3, 34.2f, 180f, "archive");
            AddProp(3, "P_archive_shelf", 52.0f, y3, 4.5f, 0f, "archive");
            AddProp(3, "P_archive_shelf", 56.0f, y3, 4.5f, 0f, "archive");
            AddProp(3, "P_compact_shelf", 60.0f, y3, 4.5f, 0f, "archive");
            // 西南休息厅 & 卫生间
            AddProp(3, "P_dining_table", 14.0f, y3, 5.0f, 0f, "canteen");
            AddProp(3, "P_dining_table", 19.0f, y3, 5.0f, 0f, "canteen");
            AddProp(3, "P_vending_machine", 10.5f, y3, 2.0f, 0f, "canteen");
            AddProp(3, "P_water_cooler_v2", 12.0f, y3, 2.0f, 0f, "canteen");
            AddProp(3, "P_mini_fridge", 21.5f, y3, 2.0f, 0f, "canteen");
            AddProp(3, "P_toilet_stall", 2.0f, y3, 32.0f, 90f, "wc");
            AddProp(3, "P_toilet_stall", 2.0f, y3, 34.5f, 90f, "wc");
            AddProp(3, "P_washbasin", 6.2f, y3, 35.8f, 270f, "wc");
            AddProp(3, "P_cabinet_group", 43.0f, y3, 52.0f, 180f, "finance");
            AddProp(3, "P_desk", 26.5f, y3, 49.0f, 180f, "legal");
        }

        void AddProp(int floor, string prefabId, float x, float y, float z, float yaw, string tag)
        {
            Props.Add(new PropDef
            {
                FloorIndex = floor,
                PrefabId = prefabId,
                Position = new Vector3(x, y, z),
                Yaw = yaw,
                Tag = tag
            });
        }

        void BuildContainers()
        {
            // F1 (低价值 10 个)
            AddContainer("C1_01", 0, "ToolBox", 1, 13.0f, 9.5f, 0f);
            AddContainer("C1_02", 0, "CargoCrate", 1, 30.5f, 25.5f, 0f);
            AddContainer("C1_03", 0, "CargoCrate", 1, 41.5f, 26.5f, 180f);
            AddContainer("C1_04", 0, "Locker", 1, 31.5f, 2.2f, 0f);
            AddContainer("C1_05", 0, "UtilityCabinet", 1, 41.5f, 11.5f, 180f);
            AddContainer("C1_06", 0, "PowerBox", 1, 56.0f, 11.8f, 180f);
            AddContainer("C1_07", 0, "CargoCrate", 1, 12.5f, 21.8f, 90f);
            AddContainer("C1_08", 0, "ToolBox", 1, 15.0f, 34.0f, 0f);
            AddContainer("C1_09", 0, "CargoCrate", 1, 14.5f, 47.0f, 0f);
            AddContainer("C1_10", 0, "CargoCrate", 1, 58.0f, 47.0f, 180f);

            // F2 (高价值 14 个)
            AddContainer("C2_01", 1, "DataSafe", 3, 35.5f, 23.0f, 0f);
            AddContainer("C2_02", 1, "ServerVault", 3, 35.5f, 33.0f, 180f);
            AddContainer("C2_03", 1, "SecurityCase", 3, 27.0f, 5.5f, 90f);
            AddContainer("C2_04", 1, "TechCrate", 3, 58.5f, 19.5f, 0f);
            AddContainer("C2_05", 1, "TechCrate", 3, 58.5f, 36.2f, 180f);
            AddContainer("C2_06", 1, "ServerVault", 3, 45.0f, 45.5f, 0f);
            AddContainer("C2_07", 1, "TechCrate", 2, 57.5f, 46.0f, 0f);
            AddContainer("C2_08", 1, "OfficeSafe", 2, 13.5f, 12.2f, 180f);
            AddContainer("C2_09", 1, "OfficeCase", 2, 4.0f, 31.0f, 90f);
            AddContainer("C2_10", 1, "TechCrate", 2, 26.5f, 49.0f, 0f);
            AddContainer("C2_11", 1, "OfficeCase", 2, 12.5f, 21.5f, 0f);
            AddContainer("C2_12", 1, "OfficeCase", 2, 12.5f, 34.5f, 180f);
            AddContainer("C2_13", 1, "PowerBox", 2, 55.5f, 6.0f, 0f);
            AddContainer("C2_14", 1, "Locker", 2, 41.5f, 5.0f, 90f);

            // F3 (高价值 14 个)
            AddContainer("C3_01", 2, "MedCase", 3, 26.4f, 32.2f, 90f);
            AddContainer("C3_02", 2, "MedCase", 3, 45.6f, 23.8f, 270f);
            AddContainer("C3_03", 2, "BioSafe", 3, 36.0f, 7.8f, 0f);
            AddContainer("C3_04", 2, "BioSafe", 3, 44.0f, 7.8f, 0f);
            AddContainer("C3_05", 2, "MedCase", 3, 14.5f, 7.5f, 0f);
            AddContainer("C3_06", 2, "MedCase", 3, 12.5f, 32.5f, 0f);
            AddContainer("C3_07", 2, "CryoCrate", 3, 59.0f, 20.0f, 0f);
            AddContainer("C3_08", 2, "CryoCrate", 3, 57.0f, 32.2f, 0f);
            AddContainer("C3_09", 2, "CryoVault", 3, 45.5f, 45.5f, 0f);
            AddContainer("C3_10", 2, "SecurityCase", 3, 23.5f, 48.0f, 90f);
            AddContainer("C3_11", 2, "MedCase", 2, 15.0f, 20.0f, 0f);
            AddContainer("C3_12", 2, "CryoCrate", 2, 55.5f, 7.2f, 0f);
            AddContainer("C3_13", 2, "MedCase", 2, 3.8f, 22.0f, 90f);
            AddContainer("C3_14", 2, "CryoCrate", 2, 68.0f, 32.5f, 270f);

            // F4 (中低价值 10 个)
            AddContainer("C4_01", 3, "Briefcase", 2, 36.0f, 27.5f, 0f);
            AddContainer("C4_02", 3, "ArchiveBox", 2, 56.0f, 21.8f, 0f);
            AddContainer("C4_03", 3, "ArchiveBox", 2, 56.0f, 32.2f, 180f);
            AddContainer("C4_04", 3, "FinanceSafe", 2, 46.5f, 48.0f, 270f);
            AddContainer("C4_05", 3, "DirectorSafe", 2, 14.0f, 50.5f, 0f);
            AddContainer("C4_06", 3, "Briefcase", 2, 16.5f, 21.8f, 270f);
            AddContainer("C4_07", 3, "ArchiveBox", 2, 56.0f, 9.5f, 180f);
            AddContainer("C4_08", 3, "OfficeCase", 1, 26.5f, 45.5f, 0f);
            AddContainer("C4_09", 3, "SupplyBag", 1, 16.5f, 9.5f, 180f);
            AddContainer("C4_10", 3, "OfficeCase", 1, 3.8f, 23.0f, 90f);
        }

        void AddContainer(string id, int floor, string cat, int tier, float x, float z, float yaw)
        {
            ContainerAnchors.Add(new MapContainerAnchor
            {
                Id = id,
                FloorIndex = floor,
                Category = cat,
                ValueTier = tier,
                Position = new Vector3(x, floor * FloorToFloor, z),
                Yaw = yaw
            });
        }

        void BuildSignage()
        {
            for (int f = 0; f < Floors; f++)
            {
                float y = f * FloorToFloor;
                int worldFloor = 25 + f;
                // 电梯厅楼层牌
                Signs.Add(new SignDef
                {
                    FloorIndex = f,
                    Position = new Vector3(33.9f, y + 2.0f, 48.42f),
                    Normal = Vector2.down,
                    Size = new Vector2(1.0f, 0.5f),
                    Title = worldFloor + "F ELEVATOR",
                    Subtitle = f == 0 ? "LOGISTICS" : f == 1 ? "DATA ATRIUM" : f == 2 ? "CRYO & MED" : "EXECUTIVE",
                    Background = new Color(0.11f, 0.14f, 0.18f),
                    Foreground = Color.white
                });
            }

            // 楼梯间标识牌
            for (int i = 0; i < StairBuilds.Count; i++)
            {
                MapStairRecord s = StairBuilds[i].Record;
                float y0 = s.FromFloor * FloorToFloor;
                float y1 = s.ToFloor * FloorToFloor;
                Signs.Add(new SignDef
                {
                    FloorIndex = s.FromFloor,
                    Position = new Vector3(s.Footprint.xMin + 1.1f, y0 + 2.0f, s.Footprint.yMin - 0.17f),
                    Normal = Vector2.down,
                    Size = new Vector2(0.85f, 0.42f),
                    Title = "STAIRS ^ " + (25 + s.ToFloor) + "F",
                    Subtitle = s.Id,
                    Background = new Color(0.10f, 0.34f, 0.24f),
                    Foreground = Color.white
                });
                Signs.Add(new SignDef
                {
                    FloorIndex = s.ToFloor,
                    Position = new Vector3(s.Footprint.xMin + 1.1f, y1 + 2.0f, s.Footprint.yMin - 0.17f),
                    Normal = Vector2.down,
                    Size = new Vector2(0.85f, 0.42f),
                    Title = "STAIRS v " + (25 + s.FromFloor) + "F",
                    Subtitle = s.Id,
                    Background = new Color(0.14f, 0.28f, 0.42f),
                    Foreground = Color.white
                });
            }

            // 闸点牌
            Signs.Add(new SignDef
            {
                FloorIndex = 1,
                Position = new Vector3(30f, FloorToFloor + 2.0f, 0.22f),
                Normal = Vector2.up,
                Size = new Vector2(1.2f, 0.55f),
                Title = "GATE #0 POWER",
                Subtitle = "UNLOCKS 27F EXTRACT",
                Background = new Color(0.08f, 0.28f, 0.44f),
                Foreground = new Color(0.75f, 0.96f, 1f)
            });
            Signs.Add(new SignDef
            {
                FloorIndex = 2,
                Position = new Vector3(26.5f, 2 * FloorToFloor + 2.0f, 55.78f),
                Normal = Vector2.down,
                Size = new Vector2(1.2f, 0.55f),
                Title = "GATE #1 SEC",
                Subtitle = "UNLOCKS 26F EXTRACT",
                Background = new Color(0.08f, 0.28f, 0.44f),
                Foreground = new Color(0.75f, 0.96f, 1f)
            });
        }

        void BuildLighting()
        {
            for (int f = 0; f < Floors; f++)
            {
                float y = f * FloorToFloor;
                Color tint = f == 0 ? new Color(0.95f, 0.92f, 0.84f) // 工业微暖
                    : f == 1 ? new Color(0.86f, 0.93f, 1.00f)        // 办公数据偏冷白
                    : f == 2 ? new Color(0.78f, 0.96f, 0.98f)        // 冷链医疗青白
                    : new Color(1.00f, 0.92f, 0.78f);                // 行政暖金
                string panelMat = f == 1 ? "LightPanelCool"
                    : f == 2 ? "LightPanelClinical" : "LightPanelWarm";
                float intensity = f == 0 ? 4.4f : f == 3 ? 5.2f : 4.8f;

                // 每层精选 12 盏分布合理的点光（控制 URP 每物体附加光叠加，同时保证室内明亮清晰）
                Vector2[] pts =
                {
                    new Vector2(4f, 9f), new Vector2(16f, 7.5f), new Vector2(30f, 7.5f), new Vector2(56f, 7.5f),
                    new Vector2(4f, 30f), new Vector2(15f, 28f), new Vector2(57f, 28f), new Vector2(68f, 28f),
                    new Vector2(14f, 48f), new Vector2(36f, 46f), new Vector2(58f, 48f), new Vector2(36f, 28f)
                };

                for (int i = 0; i < pts.Length; i++)
                {
                    // F2 的中庭灯悬在挑空顶（F3 顶），F3 的中庭中心不在脚下放灯盘（已在 F3 挖洞）
                    bool isAtriumCenter = i == 11 && (f == 1 || f == 2);
                    float lightY = (i == 11 && f == 1) ? y + 6.4f : y + 3.05f;
                    float panelY = (i == 11 && f == 1) ? 2 * FloorToFloor + ClearHeight - 0.03f : y + ClearHeight - 0.03f;
                    if (f == 2 && i == 11)
                    {
                        // F3 玻璃回廊南段补一盏走廊顶灯
                        AddLight(f, new Vector3(36f, y + 3.05f, 20f), tint, 15f, intensity, panelMat, new Vector2(2.2f, 0.9f), y + ClearHeight - 0.03f);
                        continue;
                    }
                    AddLight(f, new Vector3(pts[i].x, lightY, pts[i].y), tint, isAtriumCenter ? 22f : 15.5f,
                        isAtriumCenter ? 6.5f : intensity, panelMat, new Vector2(2.2f, 0.9f), panelY);
                }

                // 额外中庭四周回廊 / 环廊视觉灯盘（不全部配实时点光，只做建筑顶面发光几何，省开销且提升空间引导）
                AddPanelOnly(f, new Vector3(23.2f, y + ClearHeight - 0.03f, 28f), panelMat, new Vector2(0.8f, 3.0f));
                AddPanelOnly(f, new Vector3(48.8f, y + ClearHeight - 0.03f, 28f), panelMat, new Vector2(0.8f, 3.0f));
                AddPanelOnly(f, new Vector3(36f, y + ClearHeight - 0.03f, 16.4f), panelMat, new Vector2(3.0f, 0.8f));
                AddPanelOnly(f, new Vector3(36f, y + ClearHeight - 0.03f, 39.6f), panelMat, new Vector2(3.0f, 0.8f));
            }

            // F2 中庭低位补光，避免高挑空悬灯导致 F2 地面偏暗
            AddLight(1, new Vector3(36f, FloorToFloor + 3.2f, 28f), new Color(0.86f, 0.93f, 1.00f), 16f, 4.8f, "LightPanelCool", Vector2.zero, 0f);

            // 楼梯间中间休息平台柔光补亮
            for (int i = 0; i < StairBuilds.Count; i++)
            {
                StairBuildDef sb = StairBuilds[i];
                Rect fp = sb.Record.Footprint;
                AddLight(
                    sb.Record.FromFloor,
                    new Vector3(fp.center.x, sb.BottomY + 3.4f, fp.yMax - 0.9f),
                    new Color(0.92f, 0.96f, 1.00f),
                    9f,
                    2.6f,
                    "LightPanelCool",
                    Vector2.zero,
                    0f);
            }
        }

        void AddLight(int floor, Vector3 pos, Color color, float range, float intensity, string panelMat, Vector2 panelSize, float panelY)
        {
            Lights.Add(new LightDef
            {
                FloorIndex = floor,
                Position = pos,
                Color = color,
                Range = range,
                Intensity = intensity,
                PanelMaterialKey = panelMat,
                PanelSize = panelSize
            });
            if (panelSize.sqrMagnitude > 0.001f)
            {
                AddPanelOnly(floor, new Vector3(pos.x, panelY, pos.z), panelMat, panelSize);
            }
        }

        void AddPanelOnly(int floor, Vector3 center, string panelMat, Vector2 size)
        {
            ExtraBoxes.Add(new ArchBoxDef
            {
                FloorIndex = floor,
                Center = center,
                Size = new Vector3(size.x, 0.05f, size.y),
                MaterialKey = panelMat,
                HasCollider = false,
                CastShadows = false
            });
        }

        void ComputePlayableArea()
        {
            float area = 0f;
            for (int i = 0; i < Rooms.Count; i++)
            {
                area += Rooms[i].Rect.width * Rooms[i].Rect.height;
            }
            for (int i = 0; i < Corridors.Count; i++)
            {
                area += Corridors[i].Rect.width * Corridors[i].Rect.height;
            }
            // 扣除 F3 中庭挑空洞口不可行走面积（192㎡）
            area -= AtriumVoidRect.width * AtriumVoidRect.height;
            PlayableAreaSqm = area;
        }
    }
}
