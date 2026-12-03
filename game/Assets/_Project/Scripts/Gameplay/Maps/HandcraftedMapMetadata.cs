using System;
using System.Collections.Generic;
using EscapeFromWork.Rules;
using UnityEngine;

namespace EscapeFromWork.Gameplay
{
    [Serializable]
    public struct MapDoorRecord
    {
        public string Side;
        public Vector2 Center;
        public float Width;
    }

    [Serializable]
    public class MapRoomRecord
    {
        public string Id;
        public string Name;
        public int FloorIndex;
        public Rect Rect;
        public string Theme;
        public int ValueTier;
        public int DoorCount;
        public bool HasGlassWall;
        public bool IsGateRoom;
        public bool IsAtrium;
        public bool IsLandmark;
        public List<MapDoorRecord> WallDoors = new List<MapDoorRecord>();
    }

    [Serializable]
    public class MapCorridorRecord
    {
        public int FloorIndex;
        public Rect Rect;
        public string Name;
    }

    [Serializable]
    public class MapVoidRecord
    {
        public int FloorIndex;
        public Rect Rect;
        public string Name;
    }

    [Serializable]
    public class MapStairRecord
    {
        public string Id;
        public int FromFloor;
        public int ToFloor;
        public Rect Footprint;
        public Vector3 EntryBottom;
        public Vector3 EntryTop;
        public float SlopeDegrees;
        public string[] DoorSides;
    }

    [Serializable]
    public class MapSpawnRecord
    {
        public string Id;
        public int FloorIndex;
        public SpawnSide Side;
        public Vector3 Position;
        public float Yaw;
    }

    [Serializable]
    public class MapExtractionRecord
    {
        public string Id;
        public int FloorIndex;
        public SpawnSide Owner;
        public bool Gated;
        public int GateId;
        public bool ClosesInFinalThreeMinutes;
        public float ChannelSeconds;
        public string Label;
        public Vector3 Position;
    }

    [Serializable]
    public class MapGateRecord
    {
        public int Id;
        public int FloorIndex;
        public SpawnSide Controls;
        public string RoomName;
        public Vector3 Position;
    }

    [Serializable]
    public class MapContainerAnchor
    {
        public string Id;
        public int FloorIndex;
        public string Category;
        public int ValueTier;
        public Vector3 Position;
        public float Yaw;
    }

    [Serializable]
    public class MapElevatorStop
    {
        public int FloorIndex;
        public Vector3 Center;
        public Rect CabinBounds;
        public float DoorFacingYaw;
    }

    /// <summary>
    /// 固定黄金标准地图的序列化元数据：供运行时对局、4 层战术地图 HUD 与自动校验共同消费，
    /// 彻底脱离随机生成器。
    /// </summary>
    public sealed class HandcraftedMapMetadata : MonoBehaviour
    {
        public string MapId = "gold-01";
        public string DisplayName = "方舟大厦 · 黄金1号（25F–28F）";
        public float Width = 72f;
        public float Depth = 56f;
        public int FloorCount = 4;
        public float FloorToFloor = 4.2f;
        public int[] WorldFloors = { 25, 26, 27, 28 };
        public string[] FloorThemes =
        {
            "后勤装卸与地下管廊",
            "开放办公与数据中庭",
            "冷链医疗隔离与研发",
            "行政管理与档案天台"
        };
        public float PlayableAreaSqm;

        public List<MapRoomRecord> Rooms = new List<MapRoomRecord>();
        public List<MapCorridorRecord> Corridors = new List<MapCorridorRecord>();
        public List<MapVoidRecord> Voids = new List<MapVoidRecord>();
        public List<MapStairRecord> Stairs = new List<MapStairRecord>();
        public List<MapSpawnRecord> Spawns = new List<MapSpawnRecord>();
        public List<MapExtractionRecord> Extractions = new List<MapExtractionRecord>();
        public List<MapGateRecord> Gates = new List<MapGateRecord>();
        public List<MapContainerAnchor> ContainerAnchors = new List<MapContainerAnchor>();
        public List<MapElevatorStop> ElevatorStops = new List<MapElevatorStop>();

        /// <summary>按玩家脚底 Y 坐标反推当前所处楼层下标（0 = 最底层）。</summary>
        public int FloorIndexAtY(float y)
        {
            if (FloorCount <= 1) return 0;
            float step = Mathf.Max(0.1f, FloorToFloor);
            return Mathf.Clamp(Mathf.FloorToInt((y + 0.5f) / step), 0, FloorCount - 1);
        }

        /// <summary>楼层真实编号文案（如 25F）。</summary>
        public string FloorLabel(int index)
        {
            if (WorldFloors != null && index >= 0 && index < WorldFloors.Length)
            {
                return WorldFloors[index] + "F";
            }
            return "F" + (index + 1);
        }

        /// <summary>楼层主题名称。</summary>
        public string FloorTheme(int index)
        {
            if (FloorThemes != null && index >= 0 && index < FloorThemes.Length)
            {
                return FloorThemes[index];
            }
            return string.Empty;
        }
    }
}
