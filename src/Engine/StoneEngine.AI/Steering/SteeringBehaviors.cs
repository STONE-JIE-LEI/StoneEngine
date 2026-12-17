using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.AI.Steering
{
    /// <summary>
    /// 转向行为纯函数集合：输入位置/目标/速度等，输出「期望速度向量」（已限长到 <c>maxSpeed</c>）。
    /// <para>
    /// 设计约定：
    /// <list type="bullet">
    /// <item>全部为纯函数：不读写静态可变状态、不分配对象、不使用随机数，相同输入必得相同输出（确定性）。</item>
    /// <item>返回的是<b>期望速度</b>（单位/秒，方向即期望移动方向），不是加速度；由调用方（如 <see cref="ChaseAgent"/>）
    /// 结合 <c>Acceleration</c> 做速度逼近与位置积分。</item>
    /// <item>目标与自身重合等退化情形返回零向量，避免除零与 NaN。</item>
    /// </list>
    /// </para>
    /// </summary>
    public static class SteeringBehaviors
    {
        /// <summary>方向/距离判零阈值（平方）。</summary>
        private const float EpsilonSq = 1e-12f;

        /// <summary>速度判零阈值（用于预测时间回退）。</summary>
        private const float SpeedEpsilon = 1e-4f;

        /// <summary>
        /// Seek（寻找）：以最大速度朝目标直线移动。
        /// </summary>
        /// <param name="position">自身位置。</param>
        /// <param name="target">目标位置。</param>
        /// <param name="maxSpeed">最大速度（&lt;= 0 返回零向量）。</param>
        /// <returns>指向目标、长度等于 <paramref name="maxSpeed"/> 的期望速度；与目标重合时为零向量。</returns>
        public static Vector2 Seek(Vector2 position, Vector2 target, float maxSpeed)
        {
            if (maxSpeed <= 0f) return Vector2.Zero;
            Vector2 toTarget = target - position;
            float lenSq = toTarget.LengthSquared();
            if (lenSq <= EpsilonSq) return Vector2.Zero;
            return toTarget * (maxSpeed / MathF.Sqrt(lenSq));
        }

        /// <summary>
        /// Flee（逃离）：以最大速度沿远离目标的方向移动；可选恐慌半径。
        /// </summary>
        /// <param name="position">自身位置。</param>
        /// <param name="target">威胁/目标位置。</param>
        /// <param name="maxSpeed">最大速度（&lt;= 0 返回零向量）。</param>
        /// <param name="panicRadius">恐慌半径：目标距离 <b>大于</b> 该值时返回零向量（不逃离）；&lt;= 0 表示不限制半径，始终逃离。</param>
        /// <returns>背离目标、长度等于 <paramref name="maxSpeed"/> 的期望速度；与目标重合时为零向量。</returns>
        public static Vector2 Flee(Vector2 position, Vector2 target, float maxSpeed, float panicRadius = 0f)
        {
            if (maxSpeed <= 0f) return Vector2.Zero;
            Vector2 away = position - target;
            float lenSq = away.LengthSquared();
            if (lenSq <= EpsilonSq) return Vector2.Zero;
            if (panicRadius > 0f && lenSq > panicRadius * panicRadius) return Vector2.Zero;
            return away * (maxSpeed / MathF.Sqrt(lenSq));
        }

        /// <summary>
        /// Arrive（抵达）：朝目标移动，在 <paramref name="slowRadius"/> 内按距离线性减速，在 <paramref name="stopRadius"/> 内停止。
        /// <para>距离 &gt;= <paramref name="slowRadius"/>（或 slowRadius &lt;= 0）时等同于 Seek（全速）；
        /// 距离 &lt;= <paramref name="stopRadius"/> 时返回零向量。</para>
        /// </summary>
        /// <param name="position">自身位置。</param>
        /// <param name="target">目标位置。</param>
        /// <param name="maxSpeed">最大速度（&lt;= 0 返回零向量）。</param>
        /// <param name="slowRadius">减速半径（&lt;= 0 表示不减速）。</param>
        /// <param name="stopRadius">停止半径（进入该半径返回零向量；默认 0）。</param>
        /// <returns>期望速度；进入停止半径或与目标重合时为零向量，长度不超过 <paramref name="maxSpeed"/>。</returns>
        public static Vector2 Arrive(Vector2 position, Vector2 target, float maxSpeed, float slowRadius, float stopRadius = 0f)
        {
            if (maxSpeed <= 0f) return Vector2.Zero;
            Vector2 toTarget = target - position;
            float distance = toTarget.Length();
            if (distance <= stopRadius || distance <= 1e-6f) return Vector2.Zero;
            float speed = maxSpeed;
            if (slowRadius > 0f && distance < slowRadius)
            {
                speed = maxSpeed * (distance / slowRadius);
                if (speed > maxSpeed) speed = maxSpeed;
            }
            return toTarget * (speed / distance);
        }

        /// <summary>
        /// Pursuit（追击）：按自身速度与目标距离预测目标未来位置，再 Seek 预测点。
        /// <para>预测时间 = 距离 / 自身速度（自身近乎静止时取 <paramref name="maxPrediction"/>），并钳制到 <paramref name="maxPrediction"/>。</para>
        /// </summary>
        /// <param name="position">自身位置。</param>
        /// <param name="velocity">自身当前速度。</param>
        /// <param name="targetPosition">目标当前位置。</param>
        /// <param name="targetVelocity">目标当前速度（零向量时退化为 Seek）。</param>
        /// <param name="maxSpeed">最大速度（&lt;= 0 返回零向量）。</param>
        /// <param name="maxPrediction">最大预测时间（秒，&lt;= 0 表示不预测，退化为 Seek）。</param>
        /// <returns>指向预测点、长度不超过 <paramref name="maxSpeed"/> 的期望速度。</returns>
        public static Vector2 Pursuit(Vector2 position, Vector2 velocity, Vector2 targetPosition, Vector2 targetVelocity, float maxSpeed, float maxPrediction = 2f)
        {
            if (maxSpeed <= 0f) return Vector2.Zero;
            float maxPred = maxPrediction > 0f ? maxPrediction : 0f;
            Vector2 predicted = PredictTarget(position, velocity, targetPosition, targetVelocity, maxPred);
            return Seek(position, predicted, maxSpeed);
        }

        /// <summary>
        /// Evade（逃避）：预测追击者的未来位置并远离之；可选恐慌半径。
        /// <para>与 Flee 的区别：逃离方向针对目标的<b>预测位置</b>，而非当前位置。
        /// 目标当前距离大于 <paramref name="panicRadius"/> 时返回零向量（不逃避）。</para>
        /// </summary>
        /// <param name="position">自身位置。</param>
        /// <param name="velocity">自身当前速度。</param>
        /// <param name="targetPosition">目标（追击者）当前位置。</param>
        /// <param name="targetVelocity">目标（追击者）当前速度。</param>
        /// <param name="maxSpeed">最大速度（&lt;= 0 返回零向量）。</param>
        /// <param name="panicRadius">恐慌半径：目标距离大于该值时返回零向量；&lt;= 0 表示不限制。</param>
        /// <param name="maxPrediction">最大预测时间（秒，&lt;= 0 表示不预测）。</param>
        /// <returns>远离预测点、长度不超过 <paramref name="maxSpeed"/> 的期望速度。</returns>
        public static Vector2 Evade(Vector2 position, Vector2 velocity, Vector2 targetPosition, Vector2 targetVelocity, float maxSpeed, float panicRadius = 0f, float maxPrediction = 2f)
        {
            if (maxSpeed <= 0f) return Vector2.Zero;
            float distance = Vector2.Distance(position, targetPosition);
            if (panicRadius > 0f && distance > panicRadius) return Vector2.Zero;
            float maxPred = maxPrediction > 0f ? maxPrediction : 0f;
            Vector2 predicted = PredictTarget(position, velocity, targetPosition, targetVelocity, maxPred);
            return Flee(position, predicted, maxSpeed, 0f);
        }

        /// <summary>
        /// Separate（分离）：对 <paramref name="desiredSeparation"/> 内的邻居累加背离排斥向量（越近权重越大），再归一化到最大速度。
        /// <para>仅在 <c>0 &lt; 距离 &lt; desiredSeparation</c> 时计入；与自身重合的邻居无法确定方向，忽略。</para>
        /// </summary>
        /// <param name="position">自身位置。</param>
        /// <param name="neighbors">邻居位置列表（可为空；null 视为空）。</param>
        /// <param name="desiredSeparation">期望分离距离（&lt;= 0 返回零向量）。</param>
        /// <param name="maxSpeed">最大速度（&lt;= 0 返回零向量）。</param>
        /// <returns>远离邻居群、长度等于 <paramref name="maxSpeed"/> 的期望速度；无邻居在分离范围内时为零向量。</returns>
        public static Vector2 Separate(Vector2 position, IReadOnlyList<Vector2> neighbors, float desiredSeparation, float maxSpeed)
        {
            if (neighbors == null || neighbors.Count == 0 || maxSpeed <= 0f || desiredSeparation <= 0f)
                return Vector2.Zero;

            float sumX = 0f;
            float sumY = 0f;
            float separationSq = desiredSeparation * desiredSeparation;
            for (int i = 0; i < neighbors.Count; i++)
            {
                Vector2 away = position - neighbors[i];
                float distanceSq = away.LengthSquared();
                if (distanceSq <= EpsilonSq || distanceSq >= separationSq) continue;
                float distance = MathF.Sqrt(distanceSq);
                float weight = 1f - distance / desiredSeparation;
                sumX += (away.X / distance) * weight;
                sumY += (away.Y / distance) * weight;
            }

            float sumSq = sumX * sumX + sumY * sumY;
            if (sumSq <= EpsilonSq) return Vector2.Zero;
            float scale = maxSpeed / MathF.Sqrt(sumSq);
            return new Vector2(sumX * scale, sumY * scale);
        }

        /// <summary>
        /// 把向量长度限制到 <paramref name="maxLength"/> 以内（长度未超限时原样返回）。
        /// </summary>
        /// <param name="vector">输入向量。</param>
        /// <param name="maxLength">最大长度（&lt;= 0 返回零向量）。</param>
        /// <returns>限长后的向量（方向不变）。</returns>
        public static Vector2 Limit(Vector2 vector, float maxLength)
        {
            if (maxLength <= 0f) return Vector2.Zero;
            float lenSq = vector.LengthSquared();
            if (lenSq <= maxLength * maxLength) return vector;
            return vector * (maxLength / MathF.Sqrt(lenSq));
        }

        /// <summary>
        /// 预测目标未来位置（Pursuit/Evade 共用）：
        /// 预测时间 = 距离 / 自身速度（自身近乎静止时取 <paramref name="maxPrediction"/>），并钳制到 [0, maxPrediction]。
        /// </summary>
        private static Vector2 PredictTarget(Vector2 position, Vector2 velocity, Vector2 targetPosition, Vector2 targetVelocity, float maxPrediction)
        {
            if (maxPrediction <= 0f || targetVelocity.LengthSquared() <= EpsilonSq) return targetPosition;
            float distance = Vector2.Distance(position, targetPosition);
            float speed = velocity.Length();
            float time = speed > SpeedEpsilon ? distance / speed : maxPrediction;
            if (time > maxPrediction) time = maxPrediction;
            if (time < 0f) time = 0f;
            return targetPosition + targetVelocity * time;
        }
    }
}