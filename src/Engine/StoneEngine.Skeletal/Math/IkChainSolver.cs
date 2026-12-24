using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>多骨 IK 链的求解算法（供 <see cref="IkChainSolver"/> 的通用入口使用）。</summary>
    public enum IkChainSolveMethod
    {
        /// <summary>FABRIK：正向（末梢→根）与反向（根→末梢）交替迭代；默认 ≤ 8 次、误差 ≤ 1e-3。</summary>
        Fabrik = 0,
        /// <summary>CCD：从末梢关节向根逐个旋转；支持每步最大转角限制，适合需要“旋转受限/平滑”的场景。</summary>
        Ccd = 1,
    }

    /// <summary>
    /// <see cref="IkChainSolver"/> 的求解结果（值类型，不持有任何引用）。
    /// 所有距离/坐标均为世界空间像素；<see cref="Error"/> 是**实际末梢到原始目标**的距离（不是到钳制后目标）。
    /// </summary>
    public readonly struct IkChainSolveResult
    {
        /// <summary>是否达到容差：<c>Error &lt;= tolerance</c>。目标不可达时为 false（仍会给出朝目标的最优姿态）。</summary>
        public bool Success { get; }
        /// <summary>实际执行的迭代/扫描轮数（初始误差已达标、或 FABRIK 的边界/不可达直解时为 0；不超过 maxIterations）。</summary>
        public int Iterations { get; }
        /// <summary>求解后实际末梢（最后一根骨的 tip）到**原始目标**的世界距离（px）。</summary>
        public float Error { get; }
        /// <summary>求解后实际末梢的世界坐标。</summary>
        public Vector2 TipPosition { get; }
        /// <summary>原始目标是否在链的可达范围内（允许 tolerance 误差）。false 时 Success 必为 false。</summary>
        public bool TargetReachable { get; }
        /// <summary>链中骨骼数（= joints - 1）。</summary>
        public int BoneCount { get; }

        public IkChainSolveResult(bool success, int iterations, float error, Vector2 tipPosition, bool targetReachable, int boneCount)
        {
            Success = success;
            Iterations = iterations;
            Error = error;
            TipPosition = tipPosition;
            TargetReachable = targetReachable;
            BoneCount = boneCount;
        }

        public override string ToString()
            => $"Success={Success} Iterations={Iterations} Error={Error:F5} Tip=({TipPosition.X:F3},{TipPosition.Y:F3}) Reachable={TargetReachable} Bones={BoneCount}";
    }

    /// <summary>
    /// 多骨 IK 链求解器（脚本 / 程序化触手、尾巴、发辫等扩展；**不属于 .skel 标准约束**）。
    /// <para>
    /// 设计约束（冻结）：
    /// <list type="bullet">
    /// <item>不读写任何 .skel/.skatlas 资产，不进入 <c>UpdateOrder</c> 约束链；只在**显式调用**时修改传入骨骼的局部
    /// <see cref="Bone.Rotation"/>，并刷新世界矩阵。不修改局部平移/缩放/剪切，不增删骨骼，不改插槽/附件。</item>
    /// <item>输入 <c>chain</c> 必须按**根→末梢**顺序、且相邻元素严格是父子关系（<c>chain[i].Parent == chain[i-1]</c>）。
    /// 根关节（<c>chain[0]</c> 的骨原点）固定不动；末梢（end effector）= 最后一根骨的 tip，即其局部 <c>(Length, 0)</c> 的世界位置。</item>
    /// <item>每段连杆长度 = 初始姿态下相邻关节的世界距离（最后一段 = 最后一根骨原点到其 tip 的距离）；求解过程中视为刚体长度。
    /// 因此只旋转不改平移时，链的几何是自洽的。</item>
    /// <item>坐标/角度约定与 <see cref="Affine2D"/> 一致：世界空间像素、Y 向下（屏幕坐标）、角度为弧度；
    /// 局部 Rotation 增加 Δ 时世界朝向也增加 Δ（同一符号）。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 精确性条件：链上骨骼（及其链外祖先）的世界线性部分应为相似变换（Normal 继承、无剪切、无**非均匀**缩放）。
    /// 存在剪切/非均匀缩放时仍执行求解（逐关节对齐会有 ≤ 数次修正），但段长在旋转后可能轻微变化，结果视为近似，
    /// 以返回的 <see cref="IkChainSolveResult.Error"/> 与 <see cref="IkChainSolveResult.Success"/> 为准。
    /// </para>
    /// <para>
    /// 与 <see cref="Skeleton.UpdateWorldTransform"/> 的关系：带 <see cref="Skeleton"/> 的重载会在开始时刷新一次世界矩阵、
    /// 结束时再次调用 <see cref="Skeleton.UpdateWorldTransform"/>（因此 <see cref="Skeleton.PoseVersion"/> 会自增，且链外依赖骨、
    /// 插槽/附件随之更新）；仅 <c>chain</c> 的重载只重算链上骨骼的世界矩阵（链外后代与槽需调用方自行刷新）。
    /// 目标位置按**世界坐标**传入（不是骨骼局部坐标）；<see cref="Skeleton.Data"/> 的 skeleton.x/y 偏移会被保留。
    /// </para>
    /// <para>
    /// 默认参数：FABRIK <c>maxIterations = 8</c>、<c>tolerance = 1e-3</c>；CCD <c>maxIterations = 64</c>、
    /// <c>tolerance = 1e-3</c>、<c>maxStepRadians = 0.35</c>（每轮每关节最多转 0.35 rad；≤0 表示不限幅）。
    /// 目标到达或超过最大可达距离时：FABRIK 直接给出沿 root→target 伸直的最优解（<c>Iterations=0</c>；恰在可达边界时
    /// <c>Success=true</c>，超出时 <see cref="IkChainSolveResult.TargetReachable"/>=false、<see cref="IkChainSolveResult.Success"/>=false、
    /// <see cref="IkChainSolveResult.Error"/> = 原始距离 − 总链长）；CCD 不钳制目标，会自然朝目标伸直。目标近到链无法折叠
    /// （短于最小可达距离）时同样返回 <c>Success=false</c> 与真实误差。**共线退化**：起始链与 root→target 近似共线
    /// （含目标=根、目标在链的反向延长线上）时，FABRIK 会先施加约 1% 总长的确定性微小侧向扰动以脱离奇异位形；但目标
    /// 位于链的反方向（≈180° 大角度重构）时，默认 8 轮仍可能不收敛（<c>Success=false</c>，<c>Error</c> 为真实残差）——
    /// 此时请增大 <c>maxIterations</c>（3 节等长链实测约需 23–25 轮），或改用 <c>SolveCcd</c>（默认 64 轮，约 23 轮收敛）。
    /// </para>
    /// <para>
    /// 线程/重入：会直接改传入的 <see cref="Bone"/> 与 <see cref="Skeleton"/> 状态，不是线程安全的；单次调用分配 O(chain.Count) 的
    /// 临时数组（不属于零分配热路径）。若需要在每帧动画状态机/约束求解中自动运行，请使用标准约束；本类仅作脚本/程序化显式调用。
    /// </para>
    /// </summary>
    public static class IkChainSolver
    {
        /// <summary>FABRIK 默认最大迭代轮数（正向+反向各算一轮）。</summary>
        public const int DefaultFabrikMaxIterations = 8;
        /// <summary>CCD 默认最大迭代轮数。</summary>
        public const int DefaultCcdMaxIterations = 64;
        /// <summary>默认收敛容差（世界像素）。</summary>
        public const float DefaultTolerance = 1e-3f;
        /// <summary>CCD 默认每轮每关节最大转角（弧度）。</summary>
        public const float DefaultCcdMaxStepRadians = 0.35f;

        private const float Eps = 1e-6f;

        /// <summary>
        /// 通用入口：按 <paramref name="method"/> 选择 FABRIK 或 CCD。
        /// <paramref name="maxIterations"/> &lt; 0 时使用对应算法的默认值（FABRIK=8、CCD=64）。
        /// </summary>
        public static IkChainSolveResult Solve(Skeleton skeleton, IReadOnlyList<Bone> chain, Vector2 targetWorld,
            IkChainSolveMethod method = IkChainSolveMethod.Fabrik, int maxIterations = -1, float tolerance = DefaultTolerance,
            float maxStepRadians = DefaultCcdMaxStepRadians)
        {
            if (skeleton == null) throw new ArgumentNullException(nameof(skeleton));
            return SolveCore(skeleton, chain, targetWorld, method, maxIterations, tolerance, maxStepRadians);
        }

        /// <summary>通用入口（不传 Skeleton）：只刷新链上骨骼的世界矩阵；skeleton.x/y 偏移从链根的当前世界平移保留。</summary>
        public static IkChainSolveResult Solve(IReadOnlyList<Bone> chain, Vector2 targetWorld,
            IkChainSolveMethod method = IkChainSolveMethod.Fabrik, int maxIterations = -1, float tolerance = DefaultTolerance,
            float maxStepRadians = DefaultCcdMaxStepRadians)
            => SolveCore(null, chain, targetWorld, method, maxIterations, tolerance, maxStepRadians);

        /// <summary>FABRIK 求解（带 Skeleton；求解后整骨世界矩阵刷新，PoseVersion 自增）。默认 ≤8 轮 / 1e-3。</summary>
        public static IkChainSolveResult SolveFabrik(Skeleton skeleton, IReadOnlyList<Bone> chain, Vector2 targetWorld,
            int maxIterations = DefaultFabrikMaxIterations, float tolerance = DefaultTolerance)
            => SolveCore(skeleton, chain, targetWorld, IkChainSolveMethod.Fabrik, maxIterations, tolerance, DefaultCcdMaxStepRadians);

        /// <summary>FABRIK 求解（不带 Skeleton；只重算链上骨骼世界矩阵）。默认 ≤8 轮 / 1e-3。</summary>
        public static IkChainSolveResult SolveFabrik(IReadOnlyList<Bone> chain, Vector2 targetWorld,
            int maxIterations = DefaultFabrikMaxIterations, float tolerance = DefaultTolerance)
            => SolveCore(null, chain, targetWorld, IkChainSolveMethod.Fabrik, maxIterations, tolerance, DefaultCcdMaxStepRadians);

        /// <summary>
        /// CCD 求解（带 Skeleton；旋转受限备选）。每轮从末梢关节到根逐一朝目标旋转；
        /// <paramref name="maxStepRadians"/> 限制每个关节单轮的最大转角（避免抖动/过冲；≤0 = 不限幅）。
        /// 默认 64 轮 / 1e-3 / 0.35 rad。
        /// </summary>
        public static IkChainSolveResult SolveCcd(Skeleton skeleton, IReadOnlyList<Bone> chain, Vector2 targetWorld,
            int maxIterations = DefaultCcdMaxIterations, float tolerance = DefaultTolerance,
            float maxStepRadians = DefaultCcdMaxStepRadians)
            => SolveCore(skeleton, chain, targetWorld, IkChainSolveMethod.Ccd, maxIterations, tolerance, maxStepRadians);

        /// <summary>CCD 求解（不带 Skeleton；只重算链上骨骼世界矩阵）。</summary>
        public static IkChainSolveResult SolveCcd(IReadOnlyList<Bone> chain, Vector2 targetWorld,
            int maxIterations = DefaultCcdMaxIterations, float tolerance = DefaultTolerance,
            float maxStepRadians = DefaultCcdMaxStepRadians)
            => SolveCore(null, chain, targetWorld, IkChainSolveMethod.Ccd, maxIterations, tolerance, maxStepRadians);

        // ==================== 实现 ====================

        private static IkChainSolveResult SolveCore(Skeleton? skeleton, IReadOnlyList<Bone> chain, Vector2 targetWorld,
            IkChainSolveMethod method, int maxIterations, float tolerance, float maxStepRadians)
        {
            ValidateChain(chain);
            if (!float.IsFinite(targetWorld.X) || !float.IsFinite(targetWorld.Y))
                throw new ArgumentException("targetWorld 必须是有限坐标。", nameof(targetWorld));
            if (tolerance <= 0f || float.IsNaN(tolerance) || float.IsInfinity(tolerance))
                throw new ArgumentOutOfRangeException(nameof(tolerance), tolerance, "tolerance 必须是有限正数（px）。");
            if (maxIterations == 0 || maxIterations < -1)
                throw new ArgumentOutOfRangeException(nameof(maxIterations), maxIterations, "maxIterations 必须 >= 1，或传 -1 使用默认值。");
            if (method == IkChainSolveMethod.Ccd && (float.IsNaN(maxStepRadians) || maxStepRadians < 0f))
                throw new ArgumentOutOfRangeException(nameof(maxStepRadians), maxStepRadians, "maxStepRadians 必须 >= 0（0 = 不限幅）。");

            int n = chain.Count;
            if (maxIterations < 0)
                maxIterations = method == IkChainSolveMethod.Fabrik ? DefaultFabrikMaxIterations : DefaultCcdMaxIterations;

            float sx, sy;
            if (skeleton != null)
            {
                // 调用方可能刚改过局部姿态；先让世界矩阵与局部一致。
                skeleton.UpdateWorldTransform();
                sx = skeleton.Data.X;
                sy = skeleton.Data.Y;
            }
            else
            {
                // 无 Skeleton 时保留链根已有的 skeleton.x/y 偏移（根骨世界平移 = 局部 X/Y + 偏移）。
                Bone rootBone = chain[0];
                if (rootBone.Parent == null)
                {
                    sx = rootBone.World.M31 - rootBone.X;
                    sy = rootBone.World.M32 - rootBone.Y;
                }
                else
                {
                    sx = 0f;
                    sy = 0f;
                }
            }

            // 关节 = 每根骨的骨原点 + 最后一根骨的 tip；段数 = 骨骼数。
            var joints = new Vector2[n + 1];
            for (int i = 0; i < n; i++) joints[i] = chain[i].WorldPosition;
            joints[n] = TipWorld(chain[n - 1]);

            var seg = new float[n];
            var origDir = new Vector2[n];
            float totalReach = 0f;
            float maxSeg = 0f;
            for (int i = 0; i < n; i++)
            {
                Vector2 d = joints[i + 1] - joints[i];
                float len = d.Length();
                seg[i] = len;
                origDir[i] = len > Eps ? d / len : new Vector2(1f, 0f);
                totalReach += len;
                if (len > maxSeg) maxSeg = len;
            }

            Vector2 root = joints[0];
            Vector2 toTarget = targetWorld - root;
            float dist = toTarget.Length();
            float minReach = MathF.Max(0f, 2f * maxSeg - totalReach);
            bool reachable = dist <= totalReach + MathF.Max(tolerance, 1e-4f) && dist >= minReach - tolerance;

            float InitialError() => Vector2.Distance(TipWorld(chain[n - 1]), targetWorld);
            float initialError = InitialError();
            if (initialError <= tolerance)
            {
                // 已达标：不动任何局部旋转。
                if (skeleton != null) skeleton.UpdateWorldTransform();
                return new IkChainSolveResult(true, 0, initialError, TipWorld(chain[n - 1]), reachable, n);
            }

            if (method == IkChainSolveMethod.Fabrik)
            {
                // 目标到达/超过最大可达圆周：最优解是整条链沿 root→target 方向伸直。直接给出该解：
                // 既保证不可达时的最优误差（= dist - totalReach），也避开边界奇异位形下 FABRIK 的慢收敛。
                if (dist >= totalReach - tolerance)
                {
                    Vector2 dir = dist > Eps ? toTarget / dist : origDir[0];
                    joints[0] = root;
                    for (int i = 0; i < n; i++) joints[i + 1] = joints[i] + dir * seg[i];
                    ApplyFabrikRotations(chain, joints, skeleton, sx, sy);
                    Vector2 tipAtReach = TipWorld(chain[n - 1]);
                    float reachError = Vector2.Distance(tipAtReach, targetWorld);
                    return new IkChainSolveResult(reachError <= tolerance, 0, reachError, tipAtReach, reachable, n);
                }

                // 起始链与 root→target 近似共线（含目标=根、目标在链的反向延长线上）时，FABRIK 会停在
                // 直链不动；施加确定性微小侧向扰动破除对称/奇异位形。
                if (n >= 2) BreakCollinearSymmetry(joints, seg, root, targetWorld, dist, totalReach);

                Vector2 solveTarget = targetWorld;
                int passes = 0;
                for (int it = 1; it <= maxIterations; it++)
                {
                    if (Vector2.Distance(joints[n], targetWorld) <= tolerance) break;

                    // 正向：从末梢向根，把每个关节放到距其后继 seg[i] 的位置上。
                    joints[n] = solveTarget;
                    for (int i = n - 1; i >= 0; i--)
                    {
                        Vector2 dir = joints[i] - joints[i + 1];
                        float len = dir.Length();
                        dir = len > Eps ? dir / len : origDir[i];
                        joints[i] = joints[i + 1] + dir * seg[i];
                    }

                    // 反向：根固定，从根向末梢把关节推回各自连杆长度。
                    joints[0] = root;
                    for (int i = 0; i < n; i++)
                    {
                        Vector2 dir = joints[i + 1] - joints[i];
                        float len = dir.Length();
                        dir = len > Eps ? dir / len : origDir[i];
                        joints[i + 1] = joints[i] + dir * seg[i];
                    }

                    passes = it;
                }

                ApplyFabrikRotations(chain, joints, skeleton, sx, sy);
                Vector2 tip = TipWorld(chain[n - 1]);
                float error = Vector2.Distance(tip, targetWorld);
                bool success = error <= tolerance;
                return new IkChainSolveResult(success, passes, error, tip, reachable, n);
            }
            else
            {
                int passes = 0;
                bool success = false;
                for (int it = 1; it <= maxIterations; it++)
                {
                    passes = it;
                    for (int i = n - 1; i >= 0; i--)
                    {
                        Vector2 pivot = chain[i].WorldPosition;
                        Vector2 tipNow = TipWorld(chain[n - 1]);
                        Vector2 toTip = tipNow - pivot;
                        Vector2 toGoal = targetWorld - pivot;
                        if (toTip.LengthSquared() <= Eps * Eps || toGoal.LengthSquared() <= Eps * Eps) continue;

                        float delta = Affine2D.NormalizeAngle(MathF.Atan2(toGoal.Y, toGoal.X) - MathF.Atan2(toTip.Y, toTip.X));
                        if (maxStepRadians > 0f && MathF.Abs(delta) > maxStepRadians)
                            delta = MathF.Sign(delta) * maxStepRadians;
                        if (MathF.Abs(delta) <= Eps) continue;

                        chain[i].Rotation = Affine2D.NormalizeAngle(chain[i].Rotation + delta);
                        UpdateChainWorldFrom(chain, i, sx, sy);
                        if (Vector2.Distance(TipWorld(chain[n - 1]), targetWorld) <= tolerance) { success = true; break; }
                    }
                    if (success || Vector2.Distance(TipWorld(chain[n - 1]), targetWorld) <= tolerance) { success = true; break; }
                }

                Vector2 tip = TipWorld(chain[n - 1]);
                float error = Vector2.Distance(tip, targetWorld);
                success = error <= tolerance;
                // 链上骨的世界矩阵已随每次旋转刷新；这里再整体刷新一次，使链外后代/槽与 PoseVersion 一致。
                if (skeleton != null) skeleton.UpdateWorldTransform();
                return new IkChainSolveResult(success, passes, error, tip, reachable, n);
            }
        }

        /// <summary>
        /// 起始关节链与 root→target 近似共线时，给内部关节施加确定性的微小侧向偏移（约 1% 总长的比例，
        /// 与链长同量纲），把对称/奇异位形踢开，使随后的 FABRIK 能折弯；不共线时什么都不做。
        /// </summary>
        private static void BreakCollinearSymmetry(Vector2[] joints, float[] seg, Vector2 root, Vector2 target, float dist, float totalReach)
        {
            int n = seg.Length;
            Vector2 axis = dist > Eps ? (target - root) / dist : new Vector2(1f, 0f);
            Vector2 perp = new Vector2(-axis.Y, axis.X);
            float lateralTol = totalReach * 1e-3f + 1e-4f;
            for (int i = 1; i < n; i++)
            {
                float signed = (joints[i].X - root.X) * perp.X + (joints[i].Y - root.Y) * perp.Y;
                if (MathF.Abs(signed) > lateralTol) return; // 已有弯曲：不是共线退化。
            }
            float kick = MathF.Max(totalReach * 0.01f, 1e-4f);
            for (int i = 1; i < n; i++) joints[i] += perp * (kick * i);
        }

        /// <summary>把 FABRIK 解出的关节方向通过“绕骨原点旋转局部 Rotation”映射回骨骼链。</summary>
        private static void ApplyFabrikRotations(IReadOnlyList<Bone> chain, Vector2[] joints, Skeleton? skeleton, float sx, float sy)
        {
            int n = chain.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 pivot = chain[i].WorldPosition;
                Vector2 want = joints[i + 1] - pivot;
                if (want.LengthSquared() <= Eps * Eps) continue;
                float wantAngle = MathF.Atan2(want.Y, want.X);

                // 通常 1 次即可对齐；在剪切/非均匀缩放等近似情形下做少量修正迭代。
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    Vector2 nextNow = i < n - 1 ? chain[i + 1].WorldPosition : TipWorld(chain[i]);
                    Vector2 cur = nextNow - pivot;
                    if (cur.LengthSquared() <= Eps * Eps) break;
                    float delta = Affine2D.NormalizeAngle(wantAngle - MathF.Atan2(cur.Y, cur.X));
                    if (MathF.Abs(delta) <= 1e-6f) break;
                    chain[i].Rotation = Affine2D.NormalizeAngle(chain[i].Rotation + delta);
                    UpdateChainWorldFrom(chain, i, sx, sy);
                }
            }

            if (skeleton != null) skeleton.UpdateWorldTransform();
        }

        /// <summary>从链中第 <paramref name="from"/> 根骨开始沿链向下重算世界矩阵（其余祖先世界保持不变）。</summary>
        private static void UpdateChainWorldFrom(IReadOnlyList<Bone> chain, int from, float sx, float sy)
        {
            for (int j = from; j < chain.Count; j++)
            {
                Bone b = chain[j];
                if (j == 0)
                {
                    if (b.Parent == null) b.UpdateWorldTransform(default, false, sx, sy);
                    else b.UpdateWorldTransform(b.Parent.World, true, sx, sy);
                }
                else
                {
                    b.UpdateWorldTransform(chain[j - 1].World, true, sx, sy);
                }
            }
        }

        private static Vector2 TipWorld(Bone bone) => bone.World.TransformPoint(bone.Data.Length, 0f);

        private static void ValidateChain(IReadOnlyList<Bone> chain)
        {
            if (chain == null) throw new ArgumentNullException(nameof(chain));
            if (chain.Count == 0) throw new ArgumentException("chain 不能为空：至少需要 1 根骨（根→末梢）。", nameof(chain));
            for (int i = 0; i < chain.Count; i++)
            {
                Bone b = chain[i];
                if (b == null) throw new ArgumentException($"chain[{i}] 为 null。", nameof(chain));
                if (i > 0 && !ReferenceEquals(b.Parent, chain[i - 1]))
                    throw new ArgumentException($"chain 必须按父→子顺序连续：chain[{i}]（{b.Data.Name}）的 Parent 不是 chain[{i - 1}]。", nameof(chain));
            }
        }
    }
}
