using System;
using System.Collections.Generic;

namespace EscapeFromWork.Rules
{
    /// <summary>本地玩家所在的出生端。与 LevelGen 的 SpawnEnd 一一对应，但 Rules 不引用 LevelGen。</summary>
    public enum SpawnSide
    {
        Bottom = 0,
        Top = 1,
    }

    /// <summary>对局阶段（06 §2.3 的时间轴）。</summary>
    public enum RaidPhase
    {
        Infiltration = 0,
        Sweep = 1,
        Decision = 2,
        Extraction = 3,
        Closing = 4,
    }

    /// <summary>对局结局。</summary>
    public enum RaidOutcome
    {
        None = 0,
        Extracted = 1,
        Dead = 2,
        Timeout = 3,
    }

    /// <summary>某个撤离点为什么不可用。</summary>
    public enum ExtractionAvailability
    {
        Usable = 0,
        NotYourEnd = 1,
        GateNotPulled = 2,
        ClosedFinal = 3,
        RaidOver = 4,
    }

    /// <summary>某个撤离点在地图上怎么画（06 §8.2 #14 的揭示规则）。</summary>
    public enum ExtractionVisibility
    {
        Hidden = 0,
        VisibleUsable = 1,
        VisibleUnusable = 2,
    }

    /// <summary>对局事件类型。</summary>
    public enum RaidEventKind
    {
        RaidStarted = 0,
        PhaseChanged = 1,
        GatePulled = 2,
        FinalClosure = 3,
        LastWarning = 4,
        ChannelStarted = 5,
        ChannelCancelled = 6,
        ChannelCompleted = 7,
        MemberDowned = 8,
        ReviveStarted = 9,
        ReviveInterrupted = 10,
        MemberRevived = 11,
        MemberDied = 12,
        TeamWiped = 13,
        ElevatorSummoned = 14,
        RaidEnded = 15,
    }

    /// <summary>一个撤离点的规则描述（RaidSession 从 LevelGen 的 PlannedExtraction 翻译过来）。</summary>
    public sealed class ExtractionDescriptor
    {
        /// <summary>唯一 id，形如 F3-FireStair。</summary>
        public string Id;

        /// <summary>所在层（0 = F1）。</summary>
        public int FloorIndex;

        /// <summary>这个点属于哪个出生端。</summary>
        public SpawnSide Owner;

        /// <summary>是否需要拉闸才可用。</summary>
        public bool Gated;

        /// <summary>控制它的闸 id（-1 = 无）。</summary>
        public int GateId;

        /// <summary>是否在最后 3 分钟关闭（免费点专用）。</summary>
        public bool ClosesInFinalThreeMinutes;

        /// <summary>读条秒数。</summary>
        public float ChannelSeconds;

        /// <summary>显示名（HUD 直接用）。</summary>
        public string Label;
    }

    /// <summary>一个闸点的规则描述。</summary>
    public sealed class GateDescriptor
    {
        /// <summary>闸 id。</summary>
        public int Id;

        /// <summary>所在层。</summary>
        public int FloorIndex;

        /// <summary>拉闸后为哪个出生端开门。</summary>
        public SpawnSide Controls;
    }

    /// <summary>对局配置（默认值 = 06 已拍板的口径）。</summary>
    public sealed class RunConfig
    {
        /// <summary>单局时长（分钟）。</summary>
        public float DurationMinutes = 30f;

        /// <summary>最后几分钟关闭免费点。</summary>
        public float FinalClosureMinutes = 3f;

        /// <summary>最后几分钟发警告。</summary>
        public float LastWarningMinutes = 2f;

        /// <summary>Closing 阶段长度（分钟）。</summary>
        public float ClosingPhaseMinutes = 2f;

        /// <summary>电梯卡张数。</summary>
        public int ElevatorCards = 2;

        /// <summary>召唤耗时下限（秒）。</summary>
        public float ElevatorSummonMin = 5f;

        /// <summary>召唤耗时上限（秒）。</summary>
        public float ElevatorSummonMax = 10f;

        /// <summary>本地出生端。</summary>
        public SpawnSide LocalSide = SpawnSide.Bottom;

        /// <summary>随机源（必填，联机重放用同一 seed）。</summary>
        public System.Random Rng;

        /// <summary>倒地流血秒数（占位）。</summary>
        public float DownedBleedSeconds = 60f;

        /// <summary>救援读条秒数。</summary>
        public float ReviveSeconds = 5f;

        /// <summary>救起后恢复的生命比例。</summary>
        public float ReviveHealthFraction = 0.4f;
    }

    /// <summary>一条对局事件（struct：Tick 里 0 分配，文案在构造期预生成）。</summary>
    public struct RaidEvent
    {
        /// <summary>触发时的对局时间（秒）。</summary>
        public float Elapsed;

        /// <summary>事件类型。</summary>
        public RaidEventKind Kind;

        /// <summary>给 HUD 直接显示的中文文案。</summary>
        public string Message;

        /// <summary>相关 id（撤离点 / 成员 / 闸）；不适用时为空。</summary>
        public string SubjectId;
    }

    /// <summary>队伍成员。</summary>
    public sealed class TeamMember
    {
        /// <summary>成员 id。</summary>
        public string Id;

        /// <summary>队伍 id。</summary>
        public int TeamId;

        /// <summary>生命状态。</summary>
        public VitalsModel Vitals;

        /// <summary>正在进行的撤离点 id（null = 没在读条）。</summary>
        public string ChannelId;

        /// <summary>读条进度（秒）。</summary>
        public float ChannelProgress;

        /// <summary>是否已撤离。</summary>
        public bool Extracted;
    }

    /// <summary>
    /// 一局对局的规则总装：时钟与阶段、撤离点可用性/揭示、读条、拉闸、电梯卡、倒地/救援/灭队。
    /// 不含场景、输入与 UI；Tick 内不分配内存（文案全部在构造期预生成）。
    /// </summary>
    public sealed class RunState
    {
        private readonly RunConfig _cfg;
        private readonly ExtractionDescriptor[] _points;
        private readonly Dictionary<string, int> _pointIndexById = new Dictionary<string, int>(32);
        private readonly GateDescriptor[] _gates;
        private readonly Dictionary<int, int> _gateIndexById = new Dictionary<int, int>(8);
        private readonly bool[] _closedFinal;
        private readonly bool[] _gatePulled;
        private readonly List<TeamMember> _members = new List<TeamMember>(16);
        private readonly List<int> _teams = new List<int>(8);
        private readonly List<string> _memberDownedMessages = new List<string>(16);
        private readonly List<string> _memberRevivedMessages = new List<string>(16);
        private readonly List<string> _memberDiedMessages = new List<string>(16);
        private readonly string[] _gateMessages;
        private readonly string[] _gateSubjectIds;
        private readonly string[] _channelStartedMessages;
        private readonly string[] _channelCompletedMessages;
        private readonly string[] _channelCancelledMessages;
        private readonly string[] _phaseMessages =
        {
            "阶段：进楼（0–5 分钟）",
            "阶段：中段搜刮（5–15 分钟）",
            "阶段：决策（15–22 分钟）",
            "阶段：撤离窗口（22–28 分钟）",
            "阶段：最后 2 分钟，免费点正在关闭",
        };

        private readonly string _raidStartedMessage;
        private readonly string _finalClosureMessage;
        private readonly string _lastWarningMessage;
        private readonly string _timeoutMessage;
        private readonly string _extractedMessage;
        private readonly string _deadMessage;
        private readonly string _elevatorMessage;
        private readonly string _reviveStartedMessage;
        private readonly string _reviveInterruptedMessage;
        private readonly string _teamWipedMessage;

        private bool _started;
        private bool _finalClosureDone;
        private bool _lastWarningDone;
        private bool _timeoutDone;
        private ulong _visitedFloors;
        private int _elevatorCardsLeft;
        private int _reviveReviver = -1;
        private int _reviveTarget = -1;
        private float _reviveProgressSeconds;

        /// <summary>装配一局：撤离点与闸都由适配器从 RaidPlan 翻译进来。</summary>
        public RunState(RunConfig cfg, IReadOnlyList<ExtractionDescriptor> extractions, IReadOnlyList<GateDescriptor> gates)
        {
            _cfg = cfg ?? throw new ArgumentNullException(nameof(cfg));
            if (cfg.Rng == null)
            {
                throw new ArgumentException("RunConfig.Rng 必填", nameof(cfg));
            }

            if (extractions == null || extractions.Count == 0)
            {
                throw new ArgumentException("至少需要一个撤离点", nameof(extractions));
            }

            int gateCount = gates != null ? gates.Count : 0;
            _points = new ExtractionDescriptor[extractions.Count];
            _closedFinal = new bool[extractions.Count];
            _gateMessages = new string[gateCount];
            _gateSubjectIds = new string[gateCount];
            _channelStartedMessages = new string[extractions.Count];
            _channelCompletedMessages = new string[extractions.Count];
            _channelCancelledMessages = new string[extractions.Count];

            for (int i = 0; i < extractions.Count; i++)
            {
                ExtractionDescriptor p = extractions[i];
                if (p == null || string.IsNullOrEmpty(p.Id))
                {
                    throw new ArgumentException("撤离点必须有 id", nameof(extractions));
                }

                if (_pointIndexById.ContainsKey(p.Id))
                {
                    throw new ArgumentException("重复的撤离点 id：" + p.Id, nameof(extractions));
                }

                _points[i] = p;
                _pointIndexById.Add(p.Id, i);
                _channelStartedMessages[i] = "读条开始：" + p.Id;
                _channelCompletedMessages[i] = "撤离成功：" + p.Id;
                _channelCancelledMessages[i] = "读条取消：" + p.Id;
            }

            _gates = new GateDescriptor[gateCount];
            _gatePulled = new bool[gateCount];
            _elevatorCardsLeft = cfg.ElevatorCards;
            for (int i = 0; i < gateCount; i++)
            {
                GateDescriptor g = gates[i];
                if (g == null || _gateIndexById.ContainsKey(g.Id))
                {
                    throw new ArgumentException("闸描述为空或 id 重复", nameof(gates));
                }

                _gates[i] = g;
                _gateIndexById.Add(g.Id, i);
                _gateMessages[i] = BuildGateMessage(g);
                _gateSubjectIds[i] = "gate:" + g.Id;
            }

            _raidStartedMessage = "对局开始：" + SideText(cfg.LocalSide) + "出生，"
                                 + cfg.DurationMinutes.ToString("0") + " 分钟";
            _finalClosureMessage = BuildFinalClosureMessage();
            _lastWarningMessage = "最后警告：2 分钟";
            _timeoutMessage = "对局结束：超时未撤离";
            _extractedMessage = "对局结束：已撤离";
            _deadMessage = "对局结束：队伍全灭";
            _elevatorMessage = "电梯已召唤：5–10 秒后到达";
            _reviveStartedMessage = "救援开始：5 秒（可被打断）";
            _reviveInterruptedMessage = "救援被中断";
            _teamWipedMessage = "灭队";
        }

        /// <summary>事件回调（struct，不装箱）。</summary>
        public event Action<RaidEvent> Raised;

        /// <summary>事件积压（HUD 每帧扫新增；容量预分配 64，满了不再追加但仍回调）。</summary>
        public List<RaidEvent> Events { get; } = new List<RaidEvent>(64);

        /// <summary>配置。</summary>
        public RunConfig Config => _cfg;

        /// <summary>已过时间（秒）。</summary>
        public float Elapsed { get; private set; }

        /// <summary>剩余时间（秒）。</summary>
        public float TimeRemaining => Math.Max(0f, _cfg.DurationMinutes * 60f - Elapsed);

        /// <summary>当前阶段。</summary>
        public RaidPhase Phase { get; private set; } = RaidPhase.Infiltration;

        /// <summary>当前结局。</summary>
        public RaidOutcome Outcome { get; private set; } = RaidOutcome.None;

        /// <summary>对局是否结束。</summary>
        public bool IsOver { get; private set; }

        /// <summary>本地玩家所在层（由适配器每帧写入）。</summary>
        public int LocalFloor { get; set; }

        /// <summary>本地成员（第一个 Add 的成员）。</summary>
        public TeamMember Local => _members.Count > 0 ? _members[0] : null;

        /// <summary>成员数。</summary>
        public int MemberCount => _members.Count;

        /// <summary>按序号取成员。</summary>
        public TeamMember MemberAt(int index) => _members[index];

        /// <summary>全部成员（只读）。</summary>
        public IReadOnlyList<TeamMember> Members => _members;

        /// <summary>剩余电梯卡。</summary>
        public int ElevatorCardsRemaining => _elevatorCardsLeft;

        /// <summary>是否有救援在进行。</summary>
        public bool ReviveInProgress => _reviveReviver >= 0;

        /// <summary>救援进度 0–1。</summary>
        public float ReviveProgress
        {
            get
            {
                if (_reviveReviver < 0 || _cfg.ReviveSeconds <= 0f)
                {
                    return 0f;
                }

                float value = _reviveProgressSeconds / _cfg.ReviveSeconds;
                return value > 1f ? 1f : value;
            }
        }

        /// <summary>开始一局（幂等：重复调用直接返回）。</summary>
        public void Start()
        {
            if (_started)
            {
                return;
            }

            _started = true;
            Elapsed = 0f;
            Phase = RaidPhase.Infiltration;
            AssignSelfRescueCharges();
            Raise(RaidEventKind.RaidStarted, _raidStartedMessage, null);
        }

        /// <summary>记录某层已到过（决定本端免费点是否揭示）。</summary>
        public void VisitFloor(int floorIndex)
        {
            if (floorIndex < 0 || floorIndex >= 64)
            {
                return;
            }

            _visitedFloors |= 1UL << floorIndex;
        }

        /// <summary>某层是否到过。</summary>
        public bool HasVisitedFloor(int floorIndex)
        {
            return floorIndex >= 0 && floorIndex < 64 && (_visitedFloors & (1UL << floorIndex)) != 0UL;
        }

        /// <summary>加一个成员；第一个加的即本地成员。</summary>
        public TeamMember AddMember(string id, int teamId)
        {
            if (string.IsNullOrEmpty(id))
            {
                throw new ArgumentException("成员 id 不能为空", nameof(id));
            }

            for (int i = 0; i < _members.Count; i++)
            {
                if (_members[i].Id == id)
                {
                    throw new ArgumentException("重复的成员 id：" + id, nameof(id));
                }
            }

            TeamMember member = new TeamMember
            {
                Id = id,
                TeamId = teamId,
                Vitals = new VitalsModel(),
            };
            _members.Add(member);
            _memberDownedMessages.Add("倒地：" + id);
            _memberRevivedMessages.Add("被救起：" + id);
            _memberDiedMessages.Add("阵亡：" + id);
            if (!_teams.Contains(teamId))
            {
                _teams.Add(teamId);
            }

            if (_started)
            {
                AssignSelfRescueCharges();
            }

            return member;
        }

        /// <summary>推进一局：时钟事件 → 流血 → 救援 → 读条。</summary>
        public void Tick(float dt)
        {
            if (!_started)
            {
                Start();
            }

            if (dt < 0f)
            {
                dt = 0f;
            }

            Elapsed += dt;
            TickClock();
            if (IsOver)
            {
                return;
            }

            TickBleeding(dt);
            if (IsOver)
            {
                return;
            }

            TickRevive(dt);
            TickChannels(dt);
        }

        // ---------- 撤离点 ----------

        /// <summary>该点对本地端是否可用。</summary>
        public bool IsUsable(string id) => Availability(id) == ExtractionAvailability.Usable;

        /// <summary>该点对本地端为什么不可用。</summary>
        public ExtractionAvailability Availability(string id)
        {
            int index = IndexOf(id);
            if (IsOver)
            {
                return ExtractionAvailability.RaidOver;
            }

            ExtractionDescriptor p = _points[index];
            if (p.Owner != _cfg.LocalSide)
            {
                return ExtractionAvailability.NotYourEnd;
            }

            if (p.Gated && !IsGatePulled(p.GateId))
            {
                return ExtractionAvailability.GateNotPulled;
            }

            if (_closedFinal[index])
            {
                return ExtractionAvailability.ClosedFinal;
            }

            return ExtractionAvailability.Usable;
        }

        /// <summary>该点在地图上怎么画（06 §8.2 #14）。</summary>
        public ExtractionVisibility Visibility(string id)
        {
            int index = IndexOf(id);
            ExtractionDescriptor p = _points[index];
            if (p.Owner != _cfg.LocalSide)
            {
                return p.Gated ? ExtractionVisibility.VisibleUnusable : ExtractionVisibility.Hidden;
            }

            if (p.Gated)
            {
                return IsGatePulled(p.GateId) ? ExtractionVisibility.VisibleUsable : ExtractionVisibility.Hidden;
            }

            if (!HasVisitedFloor(p.FloorIndex))
            {
                return ExtractionVisibility.Hidden;
            }

            return _closedFinal[index] ? ExtractionVisibility.VisibleUnusable : ExtractionVisibility.VisibleUsable;
        }

        /// <summary>该点的读条秒数（≤ 0 时回退 20 秒）。</summary>
        public float ChannelDuration(string id)
        {
            ExtractionDescriptor p = _points[IndexOf(id)];
            return p.ChannelSeconds > 0f ? p.ChannelSeconds : 20f;
        }

        /// <summary>开始读条（幂等：同一成员同一个点重复调用直接返回 true）。</summary>
        public bool BeginChannel(string memberId, string id)
        {
            int memberIndex = IndexOfMember(memberId);
            int pointIndex = IndexOf(id);
            TeamMember m = _members[memberIndex];
            if (IsOver || m.Vitals.State != VitalState.Alive || m.Extracted)
            {
                return false;
            }

            if (Availability(id) != ExtractionAvailability.Usable)
            {
                return false;
            }

            if (m.ChannelId == id)
            {
                return true;
            }

            if (m.ChannelId != null)
            {
                CancelChannel(memberId);
            }

            m.ChannelId = id;
            m.ChannelProgress = 0f;
            Raise(RaidEventKind.ChannelStarted, _channelStartedMessages[pointIndex], id);
            return true;
        }

        /// <summary>取消读条（进度清零，必须重来）。</summary>
        public void CancelChannel(string memberId)
        {
            TeamMember m = _members[IndexOfMember(memberId)];
            if (m.ChannelId == null)
            {
                return;
            }

            int pointIndex = IndexOf(m.ChannelId);
            m.ChannelId = null;
            m.ChannelProgress = 0f;
            Raise(RaidEventKind.ChannelCancelled, _channelCancelledMessages[pointIndex], null);
        }

        /// <summary>某成员当前的读条进度（秒）。</summary>
        public float ChannelProgress(string memberId) => _members[IndexOfMember(memberId)].ChannelProgress;

        // ---------- 闸 / 电梯卡 ----------

        /// <summary>拉闸：激活该端所有受控点；重复拉返回 false。</summary>
        public bool PullGate(int gateId)
        {
            if (IsOver || !_gateIndexById.TryGetValue(gateId, out int gateIndex) || _gatePulled[gateIndex])
            {
                return false;
            }

            _gatePulled[gateIndex] = true;
            Raise(RaidEventKind.GatePulled, _gateMessages[gateIndex], _gateSubjectIds[gateIndex]);
            return true;
        }

        /// <summary>闸是否已拉。</summary>
        public bool IsGatePulled(int gateId) => _gateIndexById.TryGetValue(gateId, out int index) && _gatePulled[index];

        /// <summary>用一张电梯卡，输出召唤秒数；无卡返回 false。</summary>
        public bool TryUseElevatorCard(out float summonSeconds)
        {
            summonSeconds = 0f;
            if (IsOver || _elevatorCardsLeft <= 0)
            {
                return false;
            }

            _elevatorCardsLeft--;
            float span = Math.Max(0f, _cfg.ElevatorSummonMax - _cfg.ElevatorSummonMin);
            summonSeconds = _cfg.ElevatorSummonMin + (float)_cfg.Rng.NextDouble() * span;
            Raise(RaidEventKind.ElevatorSummoned, _elevatorMessage, null);
            return true;
        }

        // ---------- 伤害 / 倒地 / 救援 ----------

        /// <summary>对某成员结算一次命中（护甲矩阵 → 生命 → 打断读条/救援 → 灭队检查）。</summary>
        public DamageResult DamageTo(string memberId, DamagePacket packet)
        {
            int index = IndexOfMember(memberId);
            TeamMember m = _members[index];
            if (m.Vitals.State == VitalState.Dead)
            {
                return default;
            }

            DamageResult result = DamageResolver.Resolve(packet, m.Vitals.Armor, _cfg.Rng);
            m.Vitals.ApplyDamage(result);
            if (result.HpDamage > 0f)
            {
                if (m.ChannelId != null)
                {
                    CancelChannel(memberId);
                }

                if (_reviveReviver == index || _reviveTarget == index)
                {
                    InterruptRevive(_reviveInterruptedMessage);
                }
            }

            HandleVitalsTransition(index);
            if (!IsOver)
            {
                CheckTeamWipes();
            }

            return result;
        }

        /// <summary>开始一次救援（单机 v1 同时只允许一个）。</summary>
        public bool BeginRevive(string reviverId, string targetId)
        {
            if (IsOver || ReviveInProgress)
            {
                return false;
            }

            int reviverIndex = IndexOfMember(reviverId);
            int targetIndex = IndexOfMember(targetId);
            if (reviverIndex == targetIndex)
            {
                return false;
            }

            TeamMember reviver = _members[reviverIndex];
            TeamMember target = _members[targetIndex];
            if (reviver.Vitals.State != VitalState.Alive
                || target.Vitals.State != VitalState.Downed
                || reviver.TeamId != target.TeamId)
            {
                return false;
            }

            _reviveReviver = reviverIndex;
            _reviveTarget = targetIndex;
            _reviveProgressSeconds = 0f;
            Raise(RaidEventKind.ReviveStarted, _reviveStartedMessage, targetId);
            return true;
        }

        /// <summary>打断救援（受伤 / 离开 / 手动取消）。</summary>
        public void InterruptRevive(string reason)
        {
            if (!ReviveInProgress)
            {
                return;
            }

            _reviveReviver = -1;
            _reviveTarget = -1;
            _reviveProgressSeconds = 0f;
            Raise(RaidEventKind.ReviveInterrupted, string.IsNullOrEmpty(reason) ? _reviveInterruptedMessage : reason, null);
        }

        /// <summary>单排自救（消耗一支自救针）。</summary>
        public bool TrySelfRescue(string memberId)
        {
            int index = IndexOfMember(memberId);
            TeamMember m = _members[index];
            if (IsOver || !m.Vitals.TrySelfRescue())
            {
                return false;
            }

            Raise(RaidEventKind.MemberRevived, _memberRevivedMessages[index], m.Id);
            return true;
        }

        // ---------- 内部 ----------

        private void TickClock()
        {
            float duration = _cfg.DurationMinutes * 60f;
            float minutes = Elapsed / 60f;

            RaidPhase phase;
            if (minutes < 5f)
            {
                phase = RaidPhase.Infiltration;
            }
            else if (minutes < 15f)
            {
                phase = RaidPhase.Sweep;
            }
            else if (minutes < 22f)
            {
                phase = RaidPhase.Decision;
            }
            else if (minutes < 28f)
            {
                phase = RaidPhase.Extraction;
            }
            else
            {
                phase = RaidPhase.Closing;
            }

            if (phase != Phase)
            {
                Phase = phase;
                Raise(RaidEventKind.PhaseChanged, _phaseMessages[(int)phase], null);
            }

            if (!_finalClosureDone && Elapsed >= duration - _cfg.FinalClosureMinutes * 60f - 1e-4f)
            {
                _finalClosureDone = true;
                for (int i = 0; i < _points.Length; i++)
                {
                    if (_points[i].ClosesInFinalThreeMinutes && !_points[i].Gated)
                    {
                        _closedFinal[i] = true;
                    }
                }

                Raise(RaidEventKind.FinalClosure, _finalClosureMessage, null);
            }

            if (!_lastWarningDone && Elapsed >= duration - _cfg.LastWarningMinutes * 60f - 1e-4f)
            {
                _lastWarningDone = true;
                Raise(RaidEventKind.LastWarning, _lastWarningMessage, null);
            }

            if (!_timeoutDone && Elapsed >= duration - 1e-4f)
            {
                _timeoutDone = true;
                Outcome = RaidOutcome.Timeout;
                IsOver = true;
                Raise(RaidEventKind.RaidEnded, _timeoutMessage, null);
            }
        }

        private void TickBleeding(float dt)
        {
            for (int i = 0; i < _members.Count; i++)
            {
                TeamMember m = _members[i];
                if (m.Vitals.State != VitalState.Downed)
                {
                    continue;
                }

                m.Vitals.Tick(dt);
                if (m.Vitals.State != VitalState.Dead)
                {
                    continue;
                }

                Raise(RaidEventKind.MemberDied, _memberDiedMessages[i], m.Id);
                if (i == 0)
                {
                    EndRaid(RaidOutcome.Dead, _deadMessage);
                    return;
                }
            }

            CheckTeamWipes();
        }

        private void TickRevive(float dt)
        {
            if (!ReviveInProgress)
            {
                return;
            }

            TeamMember reviver = _members[_reviveReviver];
            TeamMember target = _members[_reviveTarget];
            if (reviver.Vitals.State != VitalState.Alive || target.Vitals.State != VitalState.Downed)
            {
                _reviveTarget = -1;
                _reviveReviver = -1;
                _reviveProgressSeconds = 0f;
                Raise(RaidEventKind.ReviveInterrupted, _reviveInterruptedMessage, null);
                return;
            }

            _reviveProgressSeconds += dt;
            if (_reviveProgressSeconds < _cfg.ReviveSeconds)
            {
                return;
            }

            _reviveProgressSeconds = 0f;
            target.Vitals.Revive(_cfg.ReviveHealthFraction);
            _reviveReviver = -1;
            _reviveTarget = -1;
            Raise(RaidEventKind.MemberRevived, _memberRevivedMessages[IndexOfMember(target.Id)], target.Id);
        }

        private void TickChannels(float dt)
        {
            for (int i = 0; i < _members.Count; i++)
            {
                TeamMember m = _members[i];
                if (m.ChannelId == null)
                {
                    continue;
                }

                if (m.Vitals.State != VitalState.Alive || Availability(m.ChannelId) != ExtractionAvailability.Usable)
                {
                    CancelChannel(m.Id);
                    continue;
                }

                m.ChannelProgress += dt;
                if (m.ChannelProgress < ChannelDuration(m.ChannelId))
                {
                    continue;
                }

                m.ChannelProgress = 0f;
                m.Extracted = true;
                string pointId = m.ChannelId;
                m.ChannelId = null;
                Raise(RaidEventKind.ChannelCompleted, _channelCompletedMessages[IndexOf(pointId)], pointId);
                if (i == 0)
                {
                    EndRaid(RaidOutcome.Extracted, _extractedMessage);
                    return;
                }
            }
        }

        private void HandleVitalsTransition(int index)
        {
            TeamMember m = _members[index];
            if (m.Vitals.State == VitalState.Downed)
            {
                m.Vitals.SetBleedSeconds(_cfg.DownedBleedSeconds);
                Raise(RaidEventKind.MemberDowned, _memberDownedMessages[index], m.Id);
                return;
            }

            if (m.Vitals.State != VitalState.Dead)
            {
                return;
            }

            Raise(RaidEventKind.MemberDied, _memberDiedMessages[index], m.Id);
            if (index == 0)
            {
                EndRaid(RaidOutcome.Dead, _deadMessage);
            }
        }

        private void CheckTeamWipes()
        {
            for (int t = 0; t < _teams.Count; t++)
            {
                int teamId = _teams[t];
                int count = 0;
                int downed = 0;
                for (int i = 0; i < _members.Count; i++)
                {
                    if (_members[i].TeamId != teamId)
                    {
                        continue;
                    }

                    count++;
                    if (_members[i].Vitals.State == VitalState.Downed)
                    {
                        downed++;
                    }
                }

                if (count == 0 || downed != count)
                {
                    continue;
                }

                // 单人不成队：独狼倒地不立刻灭队，交给 60s 流血与 1 支自救针处理。
                if (count < 2)
                {
                    continue;
                }

                for (int i = 0; i < _members.Count; i++)
                {
                    TeamMember m = _members[i];
                    if (m.TeamId != teamId || m.Vitals.State != VitalState.Downed)
                    {
                        continue;
                    }

                    m.Vitals.ApplyDamage(new DamageResult { HpDamage = 1f, Zone = HitZone.Thorax });
                    Raise(RaidEventKind.MemberDied, _memberDiedMessages[i], m.Id);
                }

                Raise(RaidEventKind.TeamWiped, _teamWipedMessage, null);
                if (_members.Count > 0 && _members[0].TeamId == teamId)
                {
                    EndRaid(RaidOutcome.Dead, _deadMessage);
                    return;
                }
            }
        }

        private void EndRaid(RaidOutcome outcome, string message)
        {
            if (IsOver)
            {
                return;
            }

            Outcome = outcome;
            IsOver = true;
            Raise(RaidEventKind.RaidEnded, message, null);
        }

        private void AssignSelfRescueCharges()
        {
            for (int t = 0; t < _teams.Count; t++)
            {
                int teamId = _teams[t];
                int count = 0;
                for (int i = 0; i < _members.Count; i++)
                {
                    if (_members[i].TeamId == teamId)
                    {
                        count++;
                    }
                }

                int charges = count == 1 ? VitalsTuning.SoloSelfRescueCharges : 0;
                for (int i = 0; i < _members.Count; i++)
                {
                    if (_members[i].TeamId == teamId)
                    {
                        _members[i].Vitals.SelfRescueCharges = charges;
                    }
                }
            }
        }

        private int IndexOf(string pointId)
        {
            if (string.IsNullOrEmpty(pointId) || !_pointIndexById.TryGetValue(pointId, out int index))
            {
                throw new ArgumentException("未知的撤离点 id：" + pointId, nameof(pointId));
            }

            return index;
        }

        private int IndexOfMember(string memberId)
        {
            for (int i = 0; i < _members.Count; i++)
            {
                if (_members[i].Id == memberId)
                {
                    return i;
                }
            }

            throw new ArgumentException("未知的成员 id：" + memberId, nameof(memberId));
        }

        private string BuildGateMessage(GateDescriptor gate)
        {
            List<string> activated = new List<string>(2);
            for (int i = 0; i < _points.Length; i++)
            {
                if (_points[i].Gated && _points[i].GateId == gate.Id)
                {
                    activated.Add(_points[i].Id);
                }
            }

            string result = "拉闸：" + SideText(gate.Controls) + " · F" + (gate.FloorIndex + 1) + " · 已激活 ";
            for (int i = 0; i < activated.Count; i++)
            {
                if (i > 0)
                {
                    result += "、";
                }

                result += activated[i];
            }

            return result;
        }

        private string BuildFinalClosureMessage()
        {
            string bottom = null;
            string top = null;
            for (int i = 0; i < _points.Length; i++)
            {
                ExtractionDescriptor p = _points[i];
                if (!p.ClosesInFinalThreeMinutes || p.Gated)
                {
                    continue;
                }

                if (p.Owner == SpawnSide.Bottom && bottom == null)
                {
                    bottom = p.Id;
                }
                else if (p.Owner == SpawnSide.Top && top == null)
                {
                    top = p.Id;
                }
            }

            return "最后 3 分钟：关闭免费点 " + (bottom ?? "（无）") + "、" + (top ?? "（无）");
        }

        private static string SideText(SpawnSide side)
        {
            return side == SpawnSide.Bottom ? "F1端" : "F4端";
        }

        private void Raise(RaidEventKind kind, string message, string subjectId)
        {
            RaidEvent e = new RaidEvent
            {
                Elapsed = Elapsed,
                Kind = kind,
                Message = message,
                SubjectId = subjectId,
            };
            if (Events.Count < Events.Capacity)
            {
                Events.Add(e);
            }

            Raised?.Invoke(e);
        }
    }
}
