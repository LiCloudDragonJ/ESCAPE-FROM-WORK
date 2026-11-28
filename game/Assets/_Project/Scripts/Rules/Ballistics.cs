using System;

namespace EscapeFromWork.Rules
{
    /// <summary>
    /// 弹道下坠的纯函数（M2「弹道下坠」用）。v1 不算空气阻力，只算抛物线与瞄准角。
    /// </summary>
    public static class Ballistics
    {
        /// <summary>占位：M2 实测后改。重力加速度。</summary>
        public const float Gravity = 9.81f;

        /// <summary>飞行时间 = 距离 / 初速。</summary>
        public static float TimeOfFlight(float distance, float muzzleVelocity)
        {
            if (muzzleVelocity <= 0f)
            {
                return 0f;
            }

            return distance / muzzleVelocity;
        }

        /// <summary>下坠量 = ½ · g · t²。</summary>
        public static float Drop(float distance, float muzzleVelocity, float gravity = Gravity)
        {
            float t = TimeOfFlight(distance, muzzleVelocity);
            return 0.5f * gravity * t * t;
        }

        /// <summary>
        /// 命中某距离所需的低角瞄准角（弧度）：θ = ½ · asin(g · d / v²)。
        /// 距离为 0 时返回 0 并成功；g · d / v² &gt; 1 表示射程不够，返回 false。
        /// </summary>
        public static bool TryGetAimAngle(float distance, float muzzleVelocity, out float angleRad, float gravity = Gravity)
        {
            angleRad = 0f;
            if (distance <= 0f)
            {
                return true;
            }

            if (muzzleVelocity <= 0f)
            {
                return false;
            }

            float ratio = gravity * distance / (muzzleVelocity * muzzleVelocity);
            if (ratio > 1f)
            {
                return false;
            }

            angleRad = 0.5f * (float)Math.Asin(ratio);
            return true;
        }
    }
}
