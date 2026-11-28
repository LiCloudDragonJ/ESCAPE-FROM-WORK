using System;

namespace EscapeFromWork.Rules
{
    /// <summary>子弹等级（穿透矩阵的列）。</summary>
    public enum AmmoTier
    {
        T1 = 0,
        T2 = 1,
        T3 = 2,
        T4 = 3,
    }

    /// <summary>护甲等级（穿透矩阵的行）。</summary>
    public enum ArmorTier
    {
        Unarmored = 0,
        Class1 = 1,
        Class2 = 2,
        Class3 = 3,
        Class4 = 4,
    }

    /// <summary>命中部位。</summary>
    public enum HitZone
    {
        Head = 0,
        Thorax = 1,
        Stomach = 2,
        Arm = 3,
        Leg = 4,
    }

    /// <summary>一次命中的输入：基础伤害、子弹等级、命中部位。</summary>
    public struct DamagePacket
    {
        /// <summary>命中部位。</summary>
        public HitZone Zone;

        /// <summary>子弹等级。</summary>
        public AmmoTier Ammo;

        /// <summary>未计部位倍率、未计护甲的基础伤害。</summary>
        public float BaseDamage;

        /// <summary>构造一次命中。</summary>
        public DamagePacket(float baseDamage, AmmoTier ammo, HitZone zone)
        {
            BaseDamage = baseDamage;
            Ammo = ammo;
            Zone = zone;
        }
    }

    /// <summary>一具护甲的状态：等级 + 剩余耐久。</summary>
    public sealed class ArmorState
    {
        /// <summary>护甲等级。</summary>
        public ArmorTier Tier;

        /// <summary>剩余耐久（0 表示已击穿，按无甲结算）。</summary>
        public float Durability;

        /// <summary>满耐久。</summary>
        public float MaxDurability;

        /// <summary>按等级造一具满耐久的护甲。</summary>
        public ArmorState(ArmorTier tier)
            : this(tier, DamageTuning.ArmorMaxDurability[(int)tier])
        {
        }

        /// <summary>按等级与满耐久造一具护甲（耐久从满值开始）。</summary>
        public ArmorState(ArmorTier tier, float maxDurability)
        {
            Tier = tier;
            MaxDurability = maxDurability;
            Durability = maxDurability;
        }

        /// <summary>耐久已归零。</summary>
        public bool IsBroken => Durability <= 0f;

        /// <summary>这具护甲是否覆盖某个命中部位（占位：只有躯干与腹部）。</summary>
        public bool Covers(HitZone zone)
        {
            return zone == HitZone.Thorax || zone == HitZone.Stomach;
        }
    }

    /// <summary>一次命中的结算结果。</summary>
    public struct DamageResult
    {
        /// <summary>实际扣掉的生命值。</summary>
        public float HpDamage;

        /// <summary>实际扣掉的护甲耐久（无甲 / 未覆盖部位为 0）。</summary>
        public float ArmorDurabilityLoss;

        /// <summary>是否穿透了护甲（无甲视为穿透）。</summary>
        public bool Penetrated;

        /// <summary>命中部位，原样带回。</summary>
        public HitZone Zone;
    }

    /// <summary>
    /// 护甲等级 × 子弹等级的伤害结算。随机只来自调用方传入的 Random，便于确定性测试与联机重放。
    /// </summary>
    public static class DamageResolver
    {
        /// <summary>某部位的伤害倍率。</summary>
        public static float ZoneMultiplier(HitZone zone)
        {
            return DamageTuning.ZoneMultiplier[(int)zone];
        }

        /// <summary>穿透概率（纯函数，不掷骰；HUD、TTK 表与测试用）。无甲 / 未覆盖部位返回 1。</summary>
        public static float PenetrationChance(DamagePacket packet, ArmorState armor)
        {
            if (armor == null || armor.Tier == ArmorTier.Unarmored || armor.IsBroken)
            {
                return 1f;
            }

            if (!armor.Covers(packet.Zone))
            {
                return 1f;
            }

            float chance = DamageTuning.Penetration[(int)armor.Tier, (int)packet.Ammo];
            float max = armor.MaxDurability > 0f ? armor.MaxDurability : 1f;
            float factor = DamageTuning.MinDurabilityFactor
                           + (1f - DamageTuning.MinDurabilityFactor) * (armor.Durability / max);
            if (factor < DamageTuning.MinDurabilityFactor)
            {
                factor = DamageTuning.MinDurabilityFactor;
            }

            if (factor > 1f)
            {
                factor = 1f;
            }

            return chance * factor;
        }

        /// <summary>
        /// 结算一次命中：掷穿透 → 穿透按部位倍率扣血，被挡下按 BluntFraction 转钝伤；
        /// 两种结果都扣护甲耐久并夹到 0。
        /// </summary>
        public static DamageResult Resolve(DamagePacket packet, ArmorState armor, System.Random rng)
        {
            if (rng == null)
            {
                throw new ArgumentNullException(nameof(rng));
            }

            float baseHp = packet.BaseDamage * ZoneMultiplier(packet.Zone);
            DamageResult result = default;
            result.Zone = packet.Zone;

            bool covered = armor != null
                           && armor.Tier != ArmorTier.Unarmored
                           && !armor.IsBroken
                           && armor.Covers(packet.Zone);
            if (!covered)
            {
                result.Penetrated = true;
                result.HpDamage = baseHp;
                return result;
            }

            bool penetrated = rng.NextDouble() < PenetrationChance(packet, armor);
            result.Penetrated = penetrated;
            result.HpDamage = penetrated ? baseHp : baseHp * DamageTuning.BluntFraction;
            result.ArmorDurabilityLoss = DamageTuning.ArmorDamagePerHit[(int)packet.Ammo];

            armor.Durability -= result.ArmorDurabilityLoss;
            if (armor.Durability < 0f)
            {
                armor.Durability = 0f;
            }

            return result;
        }

        /// <summary>打死目标需要的命中数（向上取整，至少 1；伤害为 0 时返回 int.MaxValue）。</summary>
        public static int ShotsToKill(float hp, DamagePacket packet, bool assumePenetrated)
        {
            float perShot = packet.BaseDamage * ZoneMultiplier(packet.Zone);
            if (!assumePenetrated)
            {
                perShot *= DamageTuning.BluntFraction;
            }

            if (perShot <= 0f)
            {
                return int.MaxValue;
            }

            float need = hp / perShot;
            int shots = (int)Math.Ceiling(need);
            return shots < 1 ? 1 : shots;
        }

        /// <summary>连射的击杀耗时（秒）：首发不计间隔，(shots − 1) × 60 / rpm。</summary>
        public static float SecondsToKill(int shots, float roundsPerMinute)
        {
            if (shots <= 1 || roundsPerMinute <= 0f)
            {
                return 0f;
            }

            return (shots - 1) * (60f / roundsPerMinute);
        }
    }
}
