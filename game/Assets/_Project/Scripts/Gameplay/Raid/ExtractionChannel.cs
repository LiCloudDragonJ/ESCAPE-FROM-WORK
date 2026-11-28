using EscapeFromWork.Rules;
using UnityEngine;

namespace EscapeFromWork.Gameplay
{
    /// <summary>本端一个撤离点的场景代行：按水平距离判定是否在区内，并推进读条。</summary>
    public sealed class ExtractionChannel : MonoBehaviour
    {
        public const float Radius = 1.75f;
        public const float VerticalTolerance = 2f;

        RunState _run;
        RaidSession _session;
        string _id;
        Vector3 _center;

        public string ExtractionId => _id;
        public bool PlayerInside { get; private set; }

        public void Init(RaidSession session, RunState run, string id, Vector3 center)
        {
            _session = session;
            _run = run;
            _id = id;
            _center = center;
        }

        void LateUpdate()
        {
            if (_run == null || _session == null) return;

            TeamMember local = _run.Local;
            if (local == null || local.Vitals == null) return;

            bool inside = IsPlayerInside();
            PlayerInside = inside;
            if (!inside)
            {
                _run.CancelChannel("local");
                return;
            }

            if (local.Vitals.State != VitalState.Alive)
            {
                _run.CancelChannel("local");
                _session.Hint = "倒地中，先自救或等救援";
                return;
            }

            ExtractionAvailability availability = _run.Availability(_id);
            if (availability != ExtractionAvailability.Usable)
            {
                _run.CancelChannel("local");
                _session.Hint = Describe(availability);
                return;
            }

            if (_run.BeginChannel("local", _id))
            {
                float duration = _run.ChannelDuration(_id);
                float progress = _run.ChannelProgress("local");
                _session.Hint = progress >= duration
                    ? "撤离完成"
                    : string.Format("撤离中 {0:0.0} / {1:0.0} s", progress, duration);
            }
        }

        bool IsPlayerInside()
        {
            Transform player = _session.PlayerTransform;
            if (player == null) return false;
            Vector3 delta = player.position - _center;
            if (Mathf.Abs(delta.y) > VerticalTolerance) return false;
            return new Vector2(delta.x, delta.z).magnitude <= Radius;
        }

        static string Describe(ExtractionAvailability availability)
        {
            switch (availability)
            {
                case ExtractionAvailability.NotYourEnd: return "不是你的撤离点";
                case ExtractionAvailability.GateNotPulled: return "需要先拉闸";
                case ExtractionAvailability.ClosedFinal: return "已关闭";
                case ExtractionAvailability.RaidOver: return "对局已结束";
                default: return null;
            }
        }
    }
}
