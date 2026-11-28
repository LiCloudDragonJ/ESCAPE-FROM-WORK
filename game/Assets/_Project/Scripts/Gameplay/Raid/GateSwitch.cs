using EscapeFromWork.Rules;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EscapeFromWork.Gameplay
{
    /// <summary>闸点房的场景代行：玩家站在闸边按 E 拉闸。</summary>
    public sealed class GateSwitch : MonoBehaviour
    {
        public const float Radius = 1.75f;
        public const float VerticalTolerance = 2f;

        RunState _run;
        RaidSession _session;
        Vector3 _center;
        bool _pulled;

        public int GateId { get; private set; }
        public bool PlayerInside { get; private set; }

        public void Init(RaidSession session, RunState run, int gateId, Vector3 center)
        {
            _session = session;
            _run = run;
            GateId = gateId;
            _center = center;
        }

        void LateUpdate()
        {
            if (_run == null || _session == null) return;

            PlayerInside = IsPlayerInside();
            if (!PlayerInside) return;

            if (!_pulled && _run.IsGatePulled(GateId)) _pulled = true;
            if (_pulled)
            {
                _session.Hint = "闸已拉下";
                return;
            }

            _session.Hint = "E 拉闸";
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard[Key.E].wasPressedThisFrame)
            {
                _pulled = _run.PullGate(GateId);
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
    }
}
