using System;
using Microsoft.Xna.Framework;

namespace StoneEngine.AI.Perception
{
    /// <summary>
    /// 感知判定纯函数：视锥（距离 + 总视锥角 + 朝向）、视线遮挡与听觉半径。
    /// <para>
    /// 约定：
    /// <list type="bullet">
    /// <item><c>angleDegrees</c> 为<b>总视锥角</b>：90° 表示朝向左右各 45°；&gt;= 360° 视为全向；&lt; 0 视为无视野。</item>
    /// <item><c>facing</c> 为零向量时按 <c>+X</c> 方向处理。</item>
    /// <item><c>range &lt;= 0</c> 看不到任何目标；目标与观察者同点（且 range &gt; 0）视为可见，不再做角度与遮挡判定。</item>
    /// <item>全部为纯函数、无分配、无随机性。</item>
    /// </list>
    /// </para>
    /// </summary>
    public static class PerceptionMath
    {
        /// <summary>「同点」判定的距离平方阈值（距离 &lt;= 1e-4 视为同点）。</summary>
        private const float SamePointSq = 1e-8f;

        /// <summary>视锥边界余弦比较的数值容差（避免恰好落在边界上的目标因浮点误差被误判）。</summary>
        private const float AngleTolerance = 1e-5f;

        /// <summary>
        /// 判断目标是否在观察者的视锥内（仅距离与角度；不做遮挡判定）。
        /// </summary>
        /// <param name="observer">观察者位置。</param>
        /// <param name="facing">朝向向量；零向量按 <c>+X</c> 处理，非零向量无需预先归一化。</param>
        /// <param name="target">目标位置。</param>
        /// <param name="range">视野距离（&lt;= 0 直接返回 false）。</param>
        /// <param name="angleDegrees">总视锥角（度）：90 表示朝向左右各 45°；&gt;= 360 视为全向；&lt; 0 视为无视野。</param>
        /// <returns>在视锥内返回 true；同点（且 range &gt; 0）返回 true。</returns>
        public static bool InCone(Vector2 observer, Vector2 facing, Vector2 target, float range, float angleDegrees)
        {
            if (range <= 0f) return false;

            Vector2 toTarget = target - observer;
            float distanceSq = toTarget.LengthSquared();
            if (distanceSq <= SamePointSq) return true;
            if (distanceSq > range * range) return false;
            if (angleDegrees < 0f) return false;
            if (angleDegrees >= 360f) return true;

            // 朝向归一化；零向量约定为 +X
            float fx;
            float fy;
            float facingLenSq = facing.LengthSquared();
            if (facingLenSq <= 1e-12f)
            {
                fx = 1f;
                fy = 0f;
            }
            else
            {
                float invFacing = 1f / MathF.Sqrt(facingLenSq);
                fx = facing.X * invFacing;
                fy = facing.Y * invFacing;
            }

            float invDistance = 1f / MathF.Sqrt(distanceSq);
            float dot = (toTarget.X * fx + toTarget.Y * fy) * invDistance;
            float cosHalfAngle = MathF.Cos(angleDegrees * 0.5f * (MathF.PI / 180f));
            return dot >= cosHalfAngle - AngleTolerance;
        }

        /// <summary>
        /// 判断目标是否可见：在视锥内且（可选）视线未被遮挡。
        /// <para>目标与观察者同点且 range &gt; 0 时直接视为可见（不调用 <paramref name="lineOfSight"/>）。</para>
        /// </summary>
        /// <param name="observer">观察者位置。</param>
        /// <param name="facing">朝向向量；零向量按 <c>+X</c> 处理。</param>
        /// <param name="target">目标位置。</param>
        /// <param name="range">视野距离（&lt;= 0 返回 false）。</param>
        /// <param name="angleDegrees">总视锥角（度）。</param>
        /// <param name="lineOfSight">可选遮挡判定委托（参数为 from,to；返回 true 表示视线畅通）；为 null 视为无遮挡。</param>
        /// <returns>可见返回 true。</returns>
        public static bool CanSee(Vector2 observer, Vector2 facing, Vector2 target, float range, float angleDegrees, Func<Vector2, Vector2, bool>? lineOfSight = null)
        {
            if (range <= 0f) return false;
            Vector2 toTarget = target - observer;
            if (toTarget.LengthSquared() <= SamePointSq) return true;
            if (!InCone(observer, facing, target, range, angleDegrees)) return false;
            if (lineOfSight != null && !lineOfSight(observer, target)) return false;
            return true;
        }

        /// <summary>
        /// 判断目标是否在听觉范围内（无视角度与遮挡）。
        /// </summary>
        /// <param name="observer">观察者位置。</param>
        /// <param name="target">声源位置。</param>
        /// <param name="hearingRange">听觉半径（&lt;= 0 返回 false；距离等于半径视为可听见）。</param>
        /// <returns>距离 &lt;= <paramref name="hearingRange"/> 时返回 true。</returns>
        public static bool CanHear(Vector2 observer, Vector2 target, float hearingRange)
        {
            if (hearingRange <= 0f) return false;
            return Vector2.DistanceSquared(observer, target) <= hearingRange * hearingRange;
        }
    }
}