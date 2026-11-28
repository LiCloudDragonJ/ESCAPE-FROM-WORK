using System;

namespace EscapeFromWork.Rules
{
    /// <summary>
    /// 护甲与伤害的数值表。全部为占位：06 §8.1 #3 只定下"护甲等级 × 子弹等级矩阵"这个结构，
    /// 具体数值等 M2 实测后回填（见 docs/3d-rebuild/14-rules-and-run-state.md §5 R1.1）。
    /// </summary>
    public static class DamageTuning
    {
        /// <summary>占位：M2 实测后改（满血值）。</summary>
        public const float MaxHealth = 100f;

        /// <summary>占位：M2 实测后改。按 HitZone 索引：Head / Thorax / Stomach / Arm / Leg。</summary>
        public static readonly float[] ZoneMultiplier = { 2.0f, 1.0f, 0.9f, 0.6f, 0.7f };

        /// <summary>
        /// 占位：M2 实测后改。穿透概率，行 = ArmorTier，列 = AmmoTier。
        /// 护甲只覆盖 Thorax / Stomach；Head / Arm / Leg 不经护甲（头盔与四肢护甲留 M2）。
        /// </summary>
        public static readonly float[,] Penetration =
        {
            { 1.00f, 1.00f, 1.00f, 1.00f },
            { 0.80f, 0.90f, 0.95f, 1.00f },
            { 0.55f, 0.75f, 0.90f, 0.95f },
            { 0.30f, 0.55f, 0.75f, 0.90f },
            { 0.15f, 0.35f, 0.60f, 0.80f },
        };

        /// <summary>占位：M2 实测后改。每发命中扣掉的护甲耐久，按 AmmoTier 索引（穿透与否都扣）。</summary>
        public static readonly float[] ArmorDamagePerHit = { 1.5f, 2.5f, 4f, 6f };

        /// <summary>占位：M2 实测后改。被挡下时按基础伤害的这个比例转成钝伤。</summary>
        public const float BluntFraction = 0.15f;

        /// <summary>占位：M2 实测后改。各护甲等级的满耐久，按 ArmorTier 索引（Unarmored 为 0）。</summary>
        public static readonly float[] ArmorMaxDurability = { 0f, 60f, 90f, 120f, 160f };

        /// <summary>占位：M2 实测后改。耐久修正下限（矩阵概率 × clamp(下限, 下限 + 0.5 × 剩余比例, 1)）。</summary>
        public const float MinDurabilityFactor = 0.5f;
    }
}
