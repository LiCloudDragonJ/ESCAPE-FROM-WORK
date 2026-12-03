using System;
using System.Collections.Generic;
using EscapeFromWork.LevelGen;
using EscapeFromWork.Rules;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EscapeFromWork.Gameplay
{
    /// <summary>
    /// 把一局的规则状态（Rules 层）接到场景：建代行点与拉闸点、绑玩家状态、每帧推进时钟。
    /// 场景里只需在 TowerRuntime 所在物体上存在本组件；-towerCapture 下不会自动建立。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RaidSession : MonoBehaviour
    {
        [Header("Debug")]
        public bool DebugKeys = true;
        public Key DamageKey = Key.K;
        public Key SelfRescueKey = Key.H;
        public Key GateKey = Key.G;
        public Key RestartKey = Key.R;
        public float DebugDamage = 35f;

        [Header("Run")]
        public SpawnSide LocalSide = SpawnSide.Bottom;

        /// <summary>本帧给 HUD 的一行提示（由代行点/拉闸点写入，RaidSession 每帧清空）。</summary>
        public string Hint;

        public RunState Run { get; private set; }
        public RaidPlan Plan { get; private set; }
        public TowerRuntime Tower { get; private set; }

        public event Action<RaidEvent> RaidEventRaised;

        readonly List<ExtractionChannel> _channels = new List<ExtractionChannel>(8);
        readonly List<GateSwitch> _gates = new List<GateSwitch>(4);

        Transform _player;
        PlayerVitals _vitals;
        bool _captureMode;

        public Func<int> FloorIndexProvider { get; set; }
        public Action OnRestartRequested { get; set; }

        public IReadOnlyList<ExtractionChannel> Channels => _channels;
        public IReadOnlyList<GateSwitch> Gates => _gates;

        public Transform PlayerTransform
        {
            get
            {
                if (_player == null)
                {
                    var controller = FindObjectOfType<FirstPersonController>();
                    if (controller != null) _player = controller.transform;
                }
                return _player;
            }
        }

        void Start()
        {
            _captureMode = HasCommandLineArg("-towerCapture") || HasCommandLineArg("-goldCapture");
            if (GetComponent<HandcraftedRaidRuntime>() != null || FindObjectOfType<HandcraftedRaidRuntime>() != null)
                return;
            if (Tower == null) Tower = FindObjectOfType<TowerRuntime>();
            if (Tower != null && Tower.Raid == null) Tower.Initialize(Tower.Seed);
            if (Run == null && Tower != null && Tower.Raid != null) InitializeFrom(Tower.Raid, LocalSide);
        }

        /// <summary>从一份对局计划建立规则状态，并生成本端的代行点与拉闸点。</summary>
        public void InitializeFrom(RaidPlan raid, SpawnSide side)
        {
            if (raid == null) throw new ArgumentNullException(nameof(raid));
            if (Run != null) return;

            ExtractionPlan plan = raid.Extraction;
            var extractions = new List<ExtractionDescriptor>(plan != null ? plan.Points.Count : 0);
            var extractionPositions = new List<Vector3>(plan != null ? plan.Points.Count : 0);
            var gates = new List<GateDescriptor>(plan != null ? plan.Gates.Count : 0);
            var gatePositions = new List<Vector3>(plan != null ? plan.Gates.Count : 0);
            if (plan != null)
            {
                for (int i = 0; i < plan.Points.Count; i++)
                {
                    PlannedExtraction p = plan.Points[i];
                    extractions.Add(new ExtractionDescriptor
                    {
                        Id = p.Id,
                        FloorIndex = p.FloorIndex,
                        Owner = SideOf(p.OwnerEnd),
                        Gated = p.GateId >= 0,
                        GateId = p.GateId,
                        ClosesInFinalThreeMinutes = p.ClosesInFinalThreeMinutes
                            || (plan.FinalClosureIds != null && plan.FinalClosureIds.Contains(p.Id)),
                        ChannelSeconds = p.Point.ChannelSeconds > 0f
                            ? p.Point.ChannelSeconds
                            : FallbackChannelSeconds(p.Point.Kind),
                        Label = p.Point.Label,
                    });
                    extractionPositions.Add(new Vector3(p.Point.Center.x, FloorY(p.FloorIndex), p.Point.Center.y));
                }
                for (int i = 0; i < plan.Gates.Count; i++)
                {
                    ExtractionGate g = plan.Gates[i];
                    gates.Add(new GateDescriptor
                    {
                        Id = g.Id,
                        FloorIndex = g.FloorIndex,
                        Controls = SideOf(g.ControlsEnd),
                    });
                    gatePositions.Add(new Vector3(g.Center.x, FloorY(g.FloorIndex), g.Center.y));
                }
            }

            InitializeFromDescriptors(raid.Seed, side, extractions, extractionPositions, gates, gatePositions);
            Plan = raid;
        }

        /// <summary>从与生成器无关的撤离点/闸点描述直接初始化对局规则和场景交互点。</summary>
        public void InitializeFromDescriptors(
            int seed,
            SpawnSide side,
            IReadOnlyList<ExtractionDescriptor> extractions,
            IReadOnlyList<Vector3> extractionPositions,
            IReadOnlyList<GateDescriptor> gates,
            IReadOnlyList<Vector3> gatePositions)
        {
            if (Run != null) return;

            LocalSide = side;
            var config = new RunConfig
            {
                LocalSide = side,
                Rng = new System.Random(unchecked(seed * 31 + 7)),
            };
            Run = new RunState(config, extractions, gates);
            Run.Raised += OnRaidEvent;
            Run.AddMember("local", 1);
            Run.Start();

            SpawnProxiesFromDescriptors(extractions, extractionPositions, gates, gatePositions);
            BindPlayer();
        }

        void SpawnProxiesFromDescriptors(
            IReadOnlyList<ExtractionDescriptor> extractions,
            IReadOnlyList<Vector3> extractionPositions,
            IReadOnlyList<GateDescriptor> gates,
            IReadOnlyList<Vector3> gatePositions)
        {
            if (extractions != null)
            {
                for (int i = 0; i < extractions.Count; i++)
                {
                    ExtractionDescriptor p = extractions[i];
                    if (p == null || p.Owner != LocalSide) continue;
                    Vector3 pos = extractionPositions != null && i < extractionPositions.Count
                        ? extractionPositions[i]
                        : Vector3.zero;
                    var go = new GameObject("Extraction_" + p.Id);
                    go.transform.SetParent(transform, false);
                    go.transform.position = pos;
                    ExtractionChannel channel = go.AddComponent<ExtractionChannel>();
                    channel.Init(this, Run, p.Id, pos);
                    _channels.Add(channel);
                }
            }

            // 两个闸点房都建：对端的闸被拉下只会改变对端可用性，但它是世界里真实存在的房间。
            if (gates != null)
            {
                for (int i = 0; i < gates.Count; i++)
                {
                    GateDescriptor g = gates[i];
                    if (g == null) continue;
                    Vector3 pos = gatePositions != null && i < gatePositions.Count
                        ? gatePositions[i]
                        : Vector3.zero;
                    var go = new GameObject("Gate_" + g.Id);
                    go.transform.SetParent(transform, false);
                    go.transform.position = pos;
                    GateSwitch gate = go.AddComponent<GateSwitch>();
                    gate.Init(this, Run, g.Id, pos);
                    _gates.Add(gate);
                }
            }
        }

        void BindPlayer()
        {
            Transform player = PlayerTransform;
            if (player == null) return;
            _vitals = player.GetComponent<PlayerVitals>();
            if (_vitals == null) _vitals = player.gameObject.AddComponent<PlayerVitals>();
            _vitals.Bind(Run, Run.Local);
        }

        void Update()
        {
            Hint = null;
            if (Run == null) return;

            int floor = FloorIndexProvider != null
                ? FloorIndexProvider()
                : (Tower != null ? Tower.ActiveFloor : -1);
            if (floor >= 0)
            {
                Run.LocalFloor = floor;
                Run.VisitFloor(floor);
            }

            Run.Tick(Time.deltaTime);

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !DebugKeys || _captureMode) return;
            if (Run.IsOver)
            {
                if (keyboard[RestartKey].wasPressedThisFrame) Restart();
                return;
            }

            if (keyboard[DamageKey].wasPressedThisFrame)
            {
                Run.DamageTo("local", new DamagePacket(DebugDamage, AmmoTier.T2, HitZone.Thorax));
            }
            if (keyboard[SelfRescueKey].wasPressedThisFrame)
            {
                Run.TrySelfRescue("local");
            }
            if (keyboard[GateKey].wasPressedThisFrame)
            {
                for (int i = 0; i < _gates.Count; i++) Run.PullGate(_gates[i].GateId);
            }
            if (keyboard[RestartKey].wasPressedThisFrame) Restart();
        }

        void Restart()
        {
            for (int i = 0; i < _channels.Count; i++)
            {
                if (_channels[i] != null) Destroy(_channels[i].gameObject);
            }
            for (int i = 0; i < _gates.Count; i++)
            {
                if (_gates[i] != null) Destroy(_gates[i].gameObject);
            }
            _channels.Clear();
            _gates.Clear();

            if (Run != null) Run.Raised -= OnRaidEvent;
            Run = null;
            Plan = null;
            Hint = null;

            if (OnRestartRequested != null)
            {
                OnRestartRequested();
                return;
            }

            if (Tower == null) Tower = FindObjectOfType<TowerRuntime>();
            if (Tower == null) return;
            Tower.Initialize(Tower.Seed);
            if (Tower.Raid != null) InitializeFrom(Tower.Raid, LocalSide);
        }

        void OnRaidEvent(RaidEvent ev)
        {
            Action<RaidEvent> handler = RaidEventRaised;
            if (handler != null) handler(ev);
        }

        float FloorY(int floorIndex)
        {
            return Tower != null ? Tower.LevelY(floorIndex) : floorIndex * FloorGeometry.FloorToFloor;
        }

        static SpawnSide SideOf(SpawnEnd end)
        {
            return end == SpawnEnd.Bottom ? SpawnSide.Bottom : SpawnSide.Top;
        }

        static float FallbackChannelSeconds(ExtractionKind kind)
        {
            switch (kind)
            {
                case ExtractionKind.FireStair: return 20f;
                case ExtractionKind.Freight: return 25f;
                case ExtractionKind.WindowBasket: return 25f;
                case ExtractionKind.RoofRappel: return 30f;
                default: return 20f;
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
