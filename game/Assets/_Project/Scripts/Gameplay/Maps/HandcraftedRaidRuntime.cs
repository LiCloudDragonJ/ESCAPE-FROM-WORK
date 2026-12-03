using System;
using System.Collections.Generic;
using EscapeFromWork.Rules;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EscapeFromWork.Gameplay
{
    /// <summary>
    /// 固定黄金标准地图的四层运行时：读取 HandcraftedMapMetadata，按玩家实际步行高度实时同步楼层，
    /// 提供中央对齐电梯乘降，并将撤离点与闸点接入纯 C# Rules / RaidSession。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HandcraftedRaidRuntime : MonoBehaviour
    {
        [Header("Map & Player")]
        public HandcraftedMapMetadata Metadata;
        public Transform Player;
        public SpawnSide LocalSide = SpawnSide.Bottom;
        public int SpawnIndex;
        public int Seed = 101;

        [Header("Elevator")]
        public bool ElevatorRequiresCard;
        public Key ElevatorUpKey = Key.E;
        public Key ElevatorDownKey = Key.Q;

        [Header("HUD")]
        public bool ShowFloorHud = true;

        public RaidSession Session { get; private set; }
        public int ActiveFloor { get; private set; }
        public bool InsideElevator { get; private set; }
        public string ElevatorHint { get; private set; }

        FirstPersonController _controller;
        bool _initialized;
        bool _captureMode;

        void Start()
        {
            _captureMode = HasCommandLineArg("-goldCapture") || HasCommandLineArg("-towerCapture") || Application.isBatchMode;
            if (!_initialized)
            {
                Initialize(Metadata, Player, LocalSide, SpawnIndex, Seed);
            }
        }

        /// <summary>用已装配的场景元数据启动固定地图对局。</summary>
        public void Initialize(HandcraftedMapMetadata metadata, Transform player, SpawnSide side, int spawnIndex, int seed)
        {
            Metadata = metadata != null ? metadata : (GetComponent<HandcraftedMapMetadata>() ?? FindObjectOfType<HandcraftedMapMetadata>());
            if (Metadata == null)
            {
                Debug.LogError("[GoldMap] Missing HandcraftedMapMetadata in scene.");
                return;
            }

            Player = player != null ? player : ResolvePlayer();
            _controller = Player != null ? Player.GetComponent<FirstPersonController>() : null;
            LocalSide = side;
            SpawnIndex = spawnIndex;
            Seed = seed;

            MapSpawnRecord spawn = PickSpawn(side, spawnIndex);
            if (spawn != null)
            {
                ActiveFloor = spawn.FloorIndex;
                PlacePlayer(spawn.Position, spawn.Yaw);
            }
            else if (Player != null)
            {
                ActiveFloor = Metadata.FloorIndexAtY(Player.position.y);
            }

            Session = GetComponent<RaidSession>();
            if (Session == null) Session = FindObjectOfType<RaidSession>();
            if (Session == null) Session = gameObject.AddComponent<RaidSession>();

            Session.FloorIndexProvider = () => ActiveFloor;
            Session.OnRestartRequested = RestartRaid;

            var extractions = new List<ExtractionDescriptor>(Metadata.Extractions.Count);
            var extractionPositions = new List<Vector3>(Metadata.Extractions.Count);
            for (int i = 0; i < Metadata.Extractions.Count; i++)
            {
                MapExtractionRecord e = Metadata.Extractions[i];
                extractions.Add(new ExtractionDescriptor
                {
                    Id = e.Id,
                    FloorIndex = e.FloorIndex,
                    Owner = e.Owner,
                    Gated = e.Gated,
                    GateId = e.GateId,
                    ClosesInFinalThreeMinutes = e.ClosesInFinalThreeMinutes,
                    ChannelSeconds = e.ChannelSeconds,
                    Label = e.Label,
                });
                extractionPositions.Add(e.Position);
            }

            var gates = new List<GateDescriptor>(Metadata.Gates.Count);
            var gatePositions = new List<Vector3>(Metadata.Gates.Count);
            for (int i = 0; i < Metadata.Gates.Count; i++)
            {
                MapGateRecord g = Metadata.Gates[i];
                gates.Add(new GateDescriptor
                {
                    Id = g.Id,
                    FloorIndex = g.FloorIndex,
                    Controls = g.Controls,
                });
                gatePositions.Add(g.Position);
            }

            Session.InitializeFromDescriptors(Seed, LocalSide, extractions, extractionPositions, gates, gatePositions);
            if (Session.Run != null)
            {
                Session.Run.LocalFloor = ActiveFloor;
                Session.Run.VisitFloor(ActiveFloor);
            }

            _initialized = true;
            ElevatorHint = string.Empty;
        }

        /// <summary>按当前玩家实际 Y 坐标同步楼层，并推进电梯检测。</summary>
        public void SyncFloorFromPlayer()
        {
            if (Metadata == null || Player == null) return;
            ActiveFloor = Metadata.FloorIndexAtY(Player.position.y);
            if (Session != null && Session.Run != null)
            {
                Session.Run.LocalFloor = ActiveFloor;
                Session.Run.VisitFloor(ActiveFloor);
            }
        }

        void Update()
        {
            if (!_initialized || Metadata == null || Player == null) return;

            SyncFloorFromPlayer();
            UpdateElevator();
        }

        void UpdateElevator()
        {
            InsideElevator = false;
            ElevatorHint = string.Empty;

            MapElevatorStop currentStop = FindElevatorStop(ActiveFloor);
            if (currentStop == null) return;

            Vector3 p = Player.position;
            bool insideBounds = currentStop.CabinBounds.width > 0f && currentStop.CabinBounds.height > 0f
                ? currentStop.CabinBounds.Contains(new Vector2(p.x, p.z))
                : new Vector2(p.x - currentStop.Center.x, p.z - currentStop.Center.z).magnitude <= 2.4f;
            if (!insideBounds || Mathf.Abs(p.y - currentStop.Center.y) > 1.8f) return;

            InsideElevator = true;
            if (ElevatorRequiresCard && Session != null && Session.Run != null)
            {
                ElevatorHint = string.Format("中央电梯（余卡 {0}）：E 上一层 / Q 下一层", Session.Run.ElevatorCardsRemaining);
            }
            else
            {
                ElevatorHint = "中央电梯：E 上一层 / Q 下一层";
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return;
            bool up = keyboard[ElevatorUpKey].wasPressedThisFrame;
            bool down = keyboard[ElevatorDownKey].wasPressedThisFrame;
            if (!up && !down) return;

            int targetFloor = ActiveFloor + (up ? 1 : -1);
            if (targetFloor < 0 || targetFloor >= Metadata.FloorCount) return;

            if (ElevatorRequiresCard && Session != null && Session.Run != null)
            {
                if (!Session.Run.TryUseElevatorCard(out _))
                {
                    ElevatorHint = "电梯卡已用尽";
                    return;
                }
            }

            MapElevatorStop targetStop = FindElevatorStop(targetFloor);
            if (targetStop == null) return;

            PlacePlayer(targetStop.Center + Vector3.up * 0.1f, targetStop.DoorFacingYaw);
            ActiveFloor = targetFloor;
            if (Session != null && Session.Run != null)
            {
                Session.Run.LocalFloor = ActiveFloor;
                Session.Run.VisitFloor(ActiveFloor);
            }
        }

        void RestartRaid()
        {
            _initialized = false;
            Initialize(Metadata, Player, LocalSide, SpawnIndex, Seed);
        }

        void PlacePlayer(Vector3 position, float yaw)
        {
            if (Player == null) return;
            if (_controller == null) _controller = Player.GetComponent<FirstPersonController>();
            if (_controller != null)
            {
                _controller.Teleport(position, yaw);
            }
            else
            {
                Player.position = position;
                Player.rotation = Quaternion.Euler(0f, yaw, 0f);
            }
        }

        Transform ResolvePlayer()
        {
            FirstPersonController fps = FindObjectOfType<FirstPersonController>();
            return fps != null ? fps.transform : null;
        }

        MapSpawnRecord PickSpawn(SpawnSide side, int index)
        {
            if (Metadata == null || Metadata.Spawns == null || Metadata.Spawns.Count == 0) return null;
            var matches = new List<MapSpawnRecord>(4);
            for (int i = 0; i < Metadata.Spawns.Count; i++)
            {
                if (Metadata.Spawns[i].Side == side) matches.Add(Metadata.Spawns[i]);
            }
            if (matches.Count == 0) return Metadata.Spawns[0];
            return matches[Mathf.Clamp(index, 0, matches.Count - 1)];
        }

        MapElevatorStop FindElevatorStop(int floorIndex)
        {
            if (Metadata == null || Metadata.ElevatorStops == null) return null;
            for (int i = 0; i < Metadata.ElevatorStops.Count; i++)
            {
                if (Metadata.ElevatorStops[i].FloorIndex == floorIndex) return Metadata.ElevatorStops[i];
            }
            return null;
        }

        void OnGUI()
        {
            if (!ShowFloorHud || _captureMode || Metadata == null) return;
            string line = string.Format("{0} ({1}/{2}) · {3}",
                Metadata.FloorLabel(ActiveFloor),
                ActiveFloor + 1,
                Metadata.FloorCount,
                Metadata.FloorTheme(ActiveFloor));
            GUI.color = Color.black;
            GUI.Label(new Rect(17f, 35f, 480f, 24f), line);
            GUI.color = Color.white;
            GUI.Label(new Rect(16f, 34f, 480f, 24f), line);

            if (!string.IsNullOrEmpty(ElevatorHint))
            {
                GUI.color = Color.black;
                GUI.Label(new Rect(17f, 57f, 480f, 24f), ElevatorHint);
                GUI.color = new Color(0.75f, 0.94f, 1f);
                GUI.Label(new Rect(16f, 56f, 480f, 24f), ElevatorHint);
                GUI.color = Color.white;
            }
        }

        static bool HasCommandLineArg(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
