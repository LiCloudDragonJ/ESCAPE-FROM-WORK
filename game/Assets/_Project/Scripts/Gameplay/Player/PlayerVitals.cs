using EscapeFromWork.Rules;
using UnityEngine;

namespace EscapeFromWork.Gameplay
{
    /// <summary>把玩家的生命/护甲状态（Rules 层 VitalsModel）接到 FirstPersonController 的移动与射击门禁。</summary>
    [RequireComponent(typeof(FirstPersonController))]
    public sealed class PlayerVitals : MonoBehaviour
    {
        [Header("Loadout")]
        public ArmorTier StartingArmor = ArmorTier.Class2;

        public VitalsModel Model { get; private set; }

        FirstPersonController _controller;
        float _walkSpeed;
        float _sprintSpeed;
        float _crouchSpeed;

        public bool CanShoot => Model != null && Model.CanShoot;

        void Awake()
        {
            _controller = GetComponent<FirstPersonController>();
            _walkSpeed = _controller.walkSpeed;
            _sprintSpeed = _controller.sprintSpeed;
            _crouchSpeed = _controller.crouchSpeed;
        }

        public void Bind(RunState run, TeamMember member)
        {
            if (member == null) return;
            Model = member.Vitals;
            if (Model == null)
            {
                Model = new VitalsModel(StartingArmor);
                member.Vitals = Model;
            }
            if (Model.Armor == null || Model.Armor.Tier == ArmorTier.Unarmored)
            {
                Model.Armor = new ArmorState(StartingArmor);
            }
            Apply();
        }

        void LateUpdate()
        {
            Apply();
        }

        void Apply()
        {
            if (Model == null || _controller == null) return;
            float scale = Model.MoveSpeedMultiplier;
            _controller.walkSpeed = _walkSpeed * scale;
            _controller.sprintSpeed = _sprintSpeed * scale;
            _controller.crouchSpeed = _crouchSpeed * scale;
            _controller.AllowJump = Model.CanShoot;
        }
    }
}
