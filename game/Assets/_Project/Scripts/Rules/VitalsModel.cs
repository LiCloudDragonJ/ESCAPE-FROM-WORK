using System;

namespace EscapeFromWork.Rules
{
    /// <summary>生命状态（06 §8.4 #14）。</summary>
    public enum VitalState
    {
        Alive = 0,
        Downed = 1,
        Dead = 2,
    }

    /// <summary>倒地 / 救援的数值表（全部占位，等 M3 实测后回填）。</summary>
    public static class VitalsTuning
    {
        /// <summary>占位：M3 实测后改。倒地后的流血时间（秒）。</summary>
        public const float DownedBleedSeconds = 60f;

        /// <summary>占位：M3 实测后改。被救起后恢复的生命比例。</summary>
        public const float ReviveHealthFraction = 0.4f;

        /// <summary>占位：M3 实测后改。倒地后的移动速度倍率（爬行）。</summary>
        public const float DownedMoveSpeed = 0.35f;

        /// <summary>占位：M3 实测后改。单排时的自救针数量。</summary>
        public const int SoloSelfRescueCharges = 1;
    }

    /// <summary>
    /// 一个角色的生命状态机：Alive → Downed（60s 流血）→ Dead；倒地再受伤直接死亡。
    /// 不含位置 / 动画 / 输入，只做数值与状态。
    /// </summary>
    public sealed class VitalsModel
    {
        /// <summary>当前生命值。</summary>
        public float Health;

        /// <summary>护甲状态（无甲时 Tier = Unarmored）。</summary>
        public ArmorState Armor;

        /// <summary>单排自救针剩余数量（队伍 &gt; 1 人时为 0，由 RunState 设置）。</summary>
        public int SelfRescueCharges;

        /// <summary>按护甲等级造一个满血角色。</summary>
        public VitalsModel(ArmorTier armorTier = ArmorTier.Unarmored)
        {
            Armor = new ArmorState(armorTier);
            Reset();
        }

        /// <summary>当前状态。</summary>
        public VitalState State { get; private set; }

        /// <summary>倒地后剩余的流血时间（秒）。</summary>
        public float BleedRemaining { get; private set; }

        /// <summary>只有活着才能开枪。</summary>
        public bool CanShoot => State == VitalState.Alive;

        /// <summary>是否正在流血（倒地）。</summary>
        public bool IsBleedingOut => State == VitalState.Downed;

        /// <summary>移动速度倍率：活着 1，倒地爬行，死亡 0。</summary>
        public float MoveSpeedMultiplier
        {
            get
            {
                if (State == VitalState.Alive)
                {
                    return 1f;
                }

                return State == VitalState.Downed ? VitalsTuning.DownedMoveSpeed : 0f;
            }
        }

        /// <summary>满血、活着、不流血、护甲满耐久。</summary>
        public void Reset()
        {
            Health = DamageTuning.MaxHealth;
            State = VitalState.Alive;
            BleedRemaining = 0f;
            Armor.Durability = Armor.MaxDurability;
        }

        /// <summary>
        /// 结算一次伤害：活着按伤害扣血，扣到 0 转倒地并开始 60s 流血；
        /// 倒地再受伤直接死亡；已死亡忽略。0 伤害忽略。
        /// </summary>
        public void ApplyDamage(DamageResult result)
        {
            if (State == VitalState.Dead || result.HpDamage <= 0f)
            {
                return;
            }

            if (State == VitalState.Downed)
            {
                State = VitalState.Dead;
                BleedRemaining = 0f;
                return;
            }

            Health -= result.HpDamage;
            if (Health <= 0f)
            {
                Health = 0f;
                State = VitalState.Downed;
                BleedRemaining = VitalsTuning.DownedBleedSeconds;
            }
        }

        /// <summary>改倒地流血时长（RunConfig 覆盖用）；只在倒地时生效。</summary>
        public void SetBleedSeconds(float seconds)
        {
            if (State != VitalState.Downed)
            {
                return;
            }

            BleedRemaining = seconds < 0f ? 0f : seconds;
        }

        /// <summary>推进流血倒计时：倒满 60s 转死亡。</summary>
        public void Tick(float dt)
        {
            if (State != VitalState.Downed)
            {
                return;
            }

            if (dt < 0f)
            {
                dt = 0f;
            }

            BleedRemaining -= dt;
            if (BleedRemaining <= 0f)
            {
                BleedRemaining = 0f;
                State = VitalState.Dead;
            }
        }

        /// <summary>被队友救起：只有倒地时成功，恢复 ReviveHealthFraction 的血（默认 40%）。</summary>
        public bool Revive(float fraction = VitalsTuning.ReviveHealthFraction)
        {
            if (State != VitalState.Downed)
            {
                return false;
            }

            State = VitalState.Alive;
            Health = DamageTuning.MaxHealth * fraction;
            BleedRemaining = 0f;
            return true;
        }

        /// <summary>单排自救：只有倒地且有自救针时成功，消耗一支。</summary>
        public bool TrySelfRescue()
        {
            if (State != VitalState.Downed || SelfRescueCharges <= 0)
            {
                return false;
            }

            SelfRescueCharges--;
            return Revive();
        }
    }
}
