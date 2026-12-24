using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// P2-B 约束求解（纯自研，可独立审计；不依赖任何第三方运行时）。
    /// <para><b>IK（1/2 骨）——在 R-local 空间求解</b>：R = 第一根骨的父骨；根骨时 R-local = world − (skeleton.x, skeleton.y)。
    ///   T_local = RWorld^-1 × target.World.origin；A=(first.X, first.Y)；P 的局部线性 L_Plin=FromLocal(0,0,rot,scaleX,scaleY,shearX,shearY)。</para>
    /// <para><b>1 骨</b>：L = Data.Length×|scaleX|；当前 X 方向 φ=atan2(sin(r+shx)·sx, cos(r+shx)·sx)（R-local）；
    ///   θ=atan2(T_local−A)；P.Rotation += normalize(θ−φ)×mix。
    ///   stretch: d>L → k=d/L；compress: d<L → k=d/L；k_eff=1+(k−1)×mix → P.ScaleX*=k_eff（uniform 同时 P.ScaleY*=k_eff）。
    ///   softness/bendPositive 对 1 骨无效果。</para>
    /// <para><b>2 骨</b>：B=A+(C.X,C.Y)·L_Plin；l1=|B−A|；l2=C.Length×|C.ScaleX|×|unit(C.rot+C.shx)·L_Plin|（含 C.ScaleX，与 end 骨世界一致）；d=|T_local−A|；β=atan2(T_local−A)。
    ///   stretch（d&gt;l1+l2）：k=d/(l1+l2)，k_eff=1+(k−1)mix → **仅** P.ScaleX*=k_eff（uniform：P.ScaleY*=k_eff）；C 不缩。
    ///   compress（d&lt;|l1−l2|）：k=d/|l1−l2|，k_eff=1+(k−1)mix → **仅** P.ScaleX*=k_eff（uniform：P.ScaleY*=k_eff）；C 不缩。
    ///   子骨 X 轴与父骨 X 轴共线时 l1/l2 同乘 k → 精确满足；否则缩放后按实际 l1/l2 重算并夹紧（近似）。softness：q=clamp((d−(reach−softness))/softness,0,1)，alpha=mix×(1−0.5q)（仅旋转修正）。
    ///   d_c=clamp(d,|l1−l2|,l1+l2)；s=bendPositive?+1:−1；cosA=(d_c²+l1²−l2²)/(2d_cl1)，α=acos；cosG=(l1²+l2²−d_c²)/(2l1l2)，γ=acos；
    ///   θ1=β+sα；θ2=θ1−s(π−γ)；φ1=atan2(B−A)；P.Rotation += normalize(θ1−φ1)×alpha；
    ///   重算 L_Plin′，v=L_Plin′^-1·unit(θ2)（P-local），φC_des=atan2(v)，φC0=C.rot+C.shx（P-local）；C.Rotation += normalize(φC_des−φC0)×alpha。
    ///   退化：d<1e-6 跳过；l1<1e-5 或 l2<1e-5 只做缩放不旋转。bendPositive=true → 肘在 A→T 的 +Y（屏幕顺时针）侧。</para>
    /// <para><b>Transform</b>：对每个目标骨以 setup 为基准（幂等）；源先快照。local=true 用局部字段；local=false 用世界量
    ///   r=atan2(M12,M11), x=M31, y=M32, sx=√(M11²+M12²), sy=√(M21²+M22²), shy=normalize(atan2(M22,M21)−atan2(M12,M11)−π/2)。
    ///   desired：relative=false → source+offset；relative=true → targetBase+(source−sourceSetup)+offset。offsets 全部**加性**（rotation/shearY 弧度）。
    ///   混合：targetBase + (desired−targetBase)×mix（rotation/shear 走最短角）；4 mix：rotate→rotation、translate→x/y、scale→scaleX/scaleY、shear→shearY。
    ///   local=false 回写：旋转 P_lin^-1·unit(wantR) → r=atan2(v)−T.Data.ShearX；平移 P^-1·(wantX,wantY)；缩放 T.Data.ScaleX×(wantSxW/baseWorldSxW)；shear 加局部差。</para>
    /// </summary>
    public static class ConstraintSolver
    {
        private const float Eps = 1e-5f;

        // =====================================================================================
        //  IK
        // =====================================================================================
        public static void SolveIk(Skeleton skeleton, IkConstraintInstance inst)
        {
            IkConstraintData d = inst.Data;
            if (d == null) return;
            float mix = inst.GetEffectiveMix(ConstraintMixChannel.Mix);
            if (!(mix > 0f)) return;
            if (inst.Bones.Count == 0) return;

            Bone first = inst.Bones[0];
            Bone target = inst.Target;
            Affine2D rWorld = first.Parent != null
                ? first.Parent.World
                : Affine2D.CreateTranslation(skeleton.Data.X, skeleton.Data.Y);
            if (!rWorld.TryInvert(out Affine2D rInv)) return;
            Vector2 tLocal = rInv.TransformPoint(target.World.Translation);

            if (inst.Bones.Count >= 2) SolveIk2(inst, first, inst.Bones[1], tLocal, mix);
            else SolveIk1(inst, first, tLocal, mix);
        }

        private static Affine2D LocalLinear(Bone b)
            => Affine2D.FromLocal(0f, 0f, b.Rotation, b.ScaleX, b.ScaleY, b.ShearX, b.ShearY);

        /// <summary>2026-12-21：IK scaleY：Uniform 乘同一缩放；Volume 用 Spine 4.3 体积保持公式（s<0.7 时平滑）。</summary>
        private static void ApplyIkScaleY(Bone b, float s, IkScaleYMode mode)
        {
            if (mode == IkScaleYMode.Uniform) { b.ScaleY *= s; return; }
            if (mode == IkScaleYMode.Volume)
            {
                float f = s < 0.7f ? 0.25f + 0.642857f * s : s;
                if (MathF.Abs(f) > 1e-6f) b.ScaleY /= f;
            }
        }

        private static void SolveIk1(IkConstraintInstance inst, Bone p, Vector2 tLocal, float mix)
        {
            IkConstraintData d = inst.Data;
            float alpha = mix;
            float dx = tLocal.X - p.X, dy = tLocal.Y - p.Y;
            float dist = MathF.Sqrt(dx * dx + dy * dy);

            float sx = p.ScaleX;
            float len = p.Data.Length * MathF.Abs(sx);
            if (len > Eps)
            {
                if (inst.EffectiveStretch && dist > len)
                {
                    float k = dist / len;
                    float kEff = 1f + (k - 1f) * alpha;
                    p.ScaleX *= kEff;
                    ApplyIkScaleY(p, kEff, inst.EffectiveScaleYMode);
                    sx = p.ScaleX;
                }
                else if (inst.EffectiveCompress && dist < len)
                {
                    float k = dist / len;
                    float kEff = 1f + (k - 1f) * alpha;
                    p.ScaleX *= kEff;
                    ApplyIkScaleY(p, kEff, inst.EffectiveScaleYMode);
                    sx = p.ScaleX;
                }
            }

            // d<1e-6：缩放已应用，但不做旋转（保持 setup 朝向）；L<1e-5 同样不旋转（§13.2）。
            if (dist < 1e-6f) return;
            if (p.Data.Length * MathF.Abs(p.ScaleX) < Eps) return;
            float ang = p.Rotation + p.ShearX;
            float phi = MathF.Atan2(MathF.Sin(ang) * sx, MathF.Cos(ang) * sx);
            float theta = MathF.Atan2(dy, dx);
            p.Rotation += Affine2D.NormalizeAngle(theta - phi) * alpha;
        }

        private static void SolveIk2(IkConstraintInstance inst, Bone p, Bone c, Vector2 tLocal, float mix)
        {
            IkConstraintData d = inst.Data;
            float alpha = mix;
            Vector2 a = new Vector2(p.X, p.Y);
            Vector2 cTrans = new Vector2(c.X, c.Y);

            Affine2D pLin = LocalLinear(p);
            Vector2 seg0 = pLin.TransformVector(cTrans);
            float l1 = seg0.Length();
            // l2 = 子骨实际 X 段世界长度 = Data.Length × |C.ScaleX| × |unit(rot+shearX)·L_Plin|（含 C.ScaleX，与 end 骨/世界实算一致）。
            float cAng = c.Rotation + c.ShearX;
            float l2 = c.Data.Length * pLin.TransformVector(new Vector2(MathF.Cos(cAng) * c.ScaleX, MathF.Sin(cAng) * c.ScaleX)).Length();

            float dx = tLocal.X - a.X, dy = tLocal.Y - a.Y;
            float dist = MathF.Sqrt(dx * dx + dy * dy);

            float reach = l1 + l2;
            float minReach = MathF.Abs(l1 - l2);

            // 拉伸/压缩只缩放第一根骨 P 的 local ScaleX（uniform 时同时 P.ScaleY），不缩 C（与 stretch 对称；C 的 ScaleX 影响见 l2 定义）。
            //   stretch: k = dist / reach；compress: k = dist / minReach；k_eff = 1+(k−1)·mix。
            //   子骨局部 X 轴与父骨 X 轴共线（常规 IK 链）时 l1、l2 同乘 k → 精确可达/最小距离 = dist；否则缩放后按实际 l1/l2 重算并夹紧（近似）。
            bool scaled = false;
            if (inst.EffectiveStretch && dist > reach && reach > Eps)
            {
                float k = dist / reach;
                float kEff = 1f + (k - 1f) * alpha;
                p.ScaleX *= kEff;
                ApplyIkScaleY(p, kEff, inst.EffectiveScaleYMode);
                scaled = true;
            }
            else if (inst.EffectiveCompress && dist < minReach && minReach > Eps)
            {
                float k = dist / minReach;
                float kEff = 1f + (k - 1f) * alpha;
                p.ScaleX *= kEff;
                ApplyIkScaleY(p, kEff, inst.EffectiveScaleYMode);
                scaled = true;
            }

            if (scaled)
            {
                pLin = LocalLinear(p);
                seg0 = pLin.TransformVector(cTrans);
                l1 = seg0.Length();
                float angC2 = c.Rotation + c.ShearX;
                l2 = c.Data.Length * pLin.TransformVector(new Vector2(MathF.Cos(angC2) * c.ScaleX, MathF.Sin(angC2) * c.ScaleX)).Length();
                reach = l1 + l2;
                minReach = MathF.Abs(l1 - l2);
            }

            float softFactor = 1f;
            if (inst.EffectiveSoftness > 0f && reach > Eps)
            {
                float q = (dist - (reach - inst.EffectiveSoftness)) / inst.EffectiveSoftness;
                if (q < 0f) q = 0f; else if (q > 1f) q = 1f;
                softFactor = 1f - 0.5f * q;
            }
            float alphaRot = alpha * softFactor;

            if (l1 < Eps || l2 < Eps) return;

            float dc = dist;
            if (dc < minReach) dc = minReach;
            if (dc > reach) dc = reach;
            if (dc < 1e-6f) return;

            float cosA = (dc * dc + l1 * l1 - l2 * l2) / (2f * dc * l1);
            if (cosA < -1f) cosA = -1f; else if (cosA > 1f) cosA = 1f;
            float cosG = (l1 * l1 + l2 * l2 - dc * dc) / (2f * l1 * l2);
            if (cosG < -1f) cosG = -1f; else if (cosG > 1f) cosG = 1f;
            // 数值清理：近完全伸直/折叠时 acos 在 ±1 附近误差会被放大（float 下可达 0.03°）；
            // 若 |cos| 距 1 不足 1e-6（对应角度 <0.08°），吸附到 ±1，避免拉伸/压缩命中时出现微小残角。
            if (cosA > 0.999999f) cosA = 1f; else if (cosA < -0.999999f) cosA = -1f;
            if (cosG > 0.999999f) cosG = 1f; else if (cosG < -0.999999f) cosG = -1f;

            float alphaA = MathF.Acos(cosA);
            float gamma = MathF.Acos(cosG);
            float s = inst.EffectiveBendPositive ? 1f : -1f;
            float beta = MathF.Atan2(dy, dx);
            float theta1 = beta + s * alphaA;
            float theta2 = theta1 - s * (MathF.PI - gamma);

            float phi1 = MathF.Atan2(seg0.Y, seg0.X);
            p.Rotation += Affine2D.NormalizeAngle(theta1 - phi1) * alphaRot;

            // 子骨：期望的 R-local 方向 θ2 → 映回 P-local 得期望局部角 φC_des；当前局部角 φC0 = C.Rotation + C.ShearX（同一 P-local 坐标系）。
            //   注意：不能拿 P 变换后的世界角度与 P-local 角度相减（diagram 指出的坐标系混用 bug 已修）。
            Affine2D pLinNew = LocalLinear(p);
            if (!pLinNew.TryInvert(out Affine2D pLinInv)) return;
            Vector2 vLocal = pLinInv.TransformVector(new Vector2(MathF.Cos(theta2), MathF.Sin(theta2)));
            float phiCDes = MathF.Atan2(vLocal.Y, vLocal.X);
            float phiC0 = c.Rotation + c.ShearX;
            c.Rotation += Affine2D.NormalizeAngle(phiCDes - phiC0) * alphaRot;
        }

        // =====================================================================================
        //  Transform
        // =====================================================================================
        public static void SolveTransform(Skeleton skeleton, TransformConstraintInstance inst)
        {
            TransformConstraintData d = inst.Data;
            if (d == null) return;
            if (d.FromProperties != null) { SolveTransform43(skeleton, inst, d); return; }
            // 2026-12-20：Spine 4.x 六 mix 独立生效（X/Y 与 scaleX/scaleY 不再共享）；负 mix 允许反向混合。
            float mR = inst.GetEffectiveMix(ConstraintMixChannel.RotateMix);
            float mX = inst.GetEffectiveMix(ConstraintMixChannel.MixX), mY = inst.GetEffectiveMix(ConstraintMixChannel.MixY);
            float mSx = inst.GetEffectiveMix(ConstraintMixChannel.MixScaleX), mSy = inst.GetEffectiveMix(ConstraintMixChannel.MixScaleY);
            float mSh = inst.GetEffectiveMix(ConstraintMixChannel.ShearMix);
            if (mR == 0f && mX == 0f && mY == 0f && mSx == 0f && mSy == 0f && mSh == 0f) return;

            Bone src = inst.Source;

            // 源快照（先取；若 source 也在 targets 中，本约束内不做迭代）。
            float sR, sX, sY, sSx, sSy, sShy;
            float s0R, s0X, s0Y, s0Sx, s0Sy, s0Shy;
            if (d.Local)
            {
                sR = src.Rotation; sX = src.X; sY = src.Y; sSx = src.ScaleX; sSy = src.ScaleY; sShy = src.ShearY;
                s0R = src.Data.Rotation; s0X = src.Data.X; s0Y = src.Data.Y; s0Sx = src.Data.ScaleX; s0Sy = src.Data.ScaleY; s0Shy = src.Data.ShearY;
            }
            else
            {
                ReadWorldMetrics(src.World, out sR, out sX, out sY, out sSx, out sSy, out sShy);
                ReadWorldMetrics(skeleton.GetSetupWorld(src.Index), out s0R, out s0X, out s0Y, out s0Sx, out s0Sy, out s0Shy);
            }

            for (int bi = 0; bi < inst.Bones.Count; bi++)
            {
                Bone t = inst.Bones[bi];

                if (d.Local)
                {
                    float bR = t.Data.Rotation, bX = t.Data.X, bY = t.Data.Y;
                    float bSx = t.Data.ScaleX, bSy = t.Data.ScaleY, bShy = t.Data.ShearY;
                    float desR, desX, desY, desSx, desSy, desShy;
                    if (d.Relative)
                    {
                        desR = bR + (sR - s0R) + d.Rotation;
                        desX = bX + (sX - s0X) + d.X;
                        desY = bY + (sY - s0Y) + d.Y;
                        desSx = bSx + (sSx - s0Sx) + d.ScaleX;
                        desSy = bSy + (sSy - s0Sy) + d.ScaleY;
                        desShy = bShy + (sShy - s0Shy) + d.ShearY;
                    }
                    else
                    {
                        desR = sR + d.Rotation;
                        desX = sX + d.X;
                        desY = sY + d.Y;
                        desSx = sSx + d.ScaleX;
                        desSy = sSy + d.ScaleY;
                        desShy = sShy + d.ShearY;
                    }
                    if (mR != 0f) t.Rotation = bR + Affine2D.NormalizeAngle(desR - bR) * mR;
                    if (mX != 0f) t.X = bX + (desX - bX) * mX;
                    if (mY != 0f) t.Y = bY + (desY - bY) * mY;
                    if (mSx != 0f) t.ScaleX = bSx + (desSx - bSx) * mSx;
                    if (mSy != 0f) t.ScaleY = bSy + (desSy - bSy) * mSy;
                    if (mSh != 0f) t.ShearY = bShy + Affine2D.NormalizeAngle(desShy - bShy) * mSh;
                    continue;
                }

                // ---- local=false: 世界量基准 + 回写局部 ----
                ReadWorldMetrics(skeleton.GetSetupWorld(t.Index), out float wbR, out float wbX, out float wbY, out float wbSx, out float wbSy, out float wbShy);
                float wdR, wdX, wdY, wdSx, wdSy, wdShy;
                if (d.Relative)
                {
                    wdR = wbR + (sR - s0R) + d.Rotation;
                    wdX = wbX + (sX - s0X) + d.X;
                    wdY = wbY + (sY - s0Y) + d.Y;
                    wdSx = wbSx + (sSx - s0Sx) + d.ScaleX;
                    wdSy = wbSy + (sSy - s0Sy) + d.ScaleY;
                    wdShy = wbShy + (sShy - s0Shy) + d.ShearY;
                }
                else
                {
                    wdR = sR + d.Rotation;
                    wdX = sX + d.X;
                    wdY = sY + d.Y;
                    wdSx = sSx + d.ScaleX;
                    wdSy = sSy + d.ScaleY;
                    wdShy = sShy + d.ShearY;
                }

                Affine2D parentW = t.Parent != null
                    ? t.Parent.World
                    : Affine2D.CreateTranslation(skeleton.Data.X, skeleton.Data.Y);
                if (!parentW.TryInvert(out Affine2D pInv)) continue;

                if (mR != 0f)
                {
                    float wantR = wbR + Affine2D.NormalizeAngle(wdR - wbR) * mR;
                    Vector2 v = pInv.TransformVector(new Vector2(MathF.Cos(wantR), MathF.Sin(wantR)));
                    t.Rotation = MathF.Atan2(v.Y, v.X) - t.Data.ShearX;
                }
                if (mX != 0f || mY != 0f)
                {
                    float wantX = wbX + (wdX - wbX) * mX;
                    float wantY = wbY + (wdY - wbY) * mY;
                    Vector2 loc = pInv.TransformPoint(new Vector2(wantX, wantY));
                    t.X = loc.X;
                    t.Y = loc.Y;
                }
                if (mSx != 0f || mSy != 0f)
                {
                    float wantSx = wbSx + (wdSx - wbSx) * mSx;
                    float wantSy = wbSy + (wdSy - wbSy) * mSy;
                    t.ScaleX = wbSx > Eps ? t.Data.ScaleX * (wantSx / wbSx) : t.Data.ScaleX;
                    t.ScaleY = wbSy > Eps ? t.Data.ScaleY * (wantSy / wbSy) : t.Data.ScaleY;
                }
                if (mSh != 0f)
                {
                    t.ShearY = t.Data.ShearY + Affine2D.NormalizeAngle(wdShy - wbShy) * mSh;
                }
            }
        }

        // =====================================================================================
        //  Transform 4.3 From/To 通用模型（2026-12-21，移植 Spine 4.3 TransformConstraint）
        // =====================================================================================
        private static void SolveTransform43(Skeleton skeleton, TransformConstraintInstance inst, TransformConstraintData d)
        {
            float mR = inst.GetEffectiveMix(ConstraintMixChannel.RotateMix);
            float mX = inst.GetEffectiveMix(ConstraintMixChannel.MixX), mY = inst.GetEffectiveMix(ConstraintMixChannel.MixY);
            float mSx = inst.GetEffectiveMix(ConstraintMixChannel.MixScaleX), mSy = inst.GetEffectiveMix(ConstraintMixChannel.MixScaleY);
            float mSh = inst.GetEffectiveMix(ConstraintMixChannel.ShearMix);
            if (mR == 0f && mX == 0f && mY == 0f && mSx == 0f && mSy == 0f && mSh == 0f) return;
            Bone src = inst.Source;
            bool localSource = d.LocalSource, localTarget = d.LocalTarget, additive = d.Additive, clamp = d.Clamp;
            float sR = src.Rotation, sX = src.X, sY = src.Y, sSx = src.ScaleX, sSy = src.ScaleY, sShy = src.ShearY;
            Affine2D sw = src.World;

            for (int bi = 0; bi < inst.Bones.Count; bi++)
            {
                Bone t = inst.Bones[bi];
                float tx = t.X, ty = t.Y, tr = t.Rotation, tsx = t.ScaleX, tsy = t.ScaleY, tshy = t.ShearY;
                Affine2D w = t.World;
                foreach (TransformFromProperty from in d.FromProperties!)
                {
                    float value = FromValue43(from.FromType, localSource, d, sR, sX, sY, sSx, sSy, sShy, sw) - from.Offset;
                    foreach (TransformToProperty to in from.To)
                    {
                        float mix = to.ToType switch { 0 => mR, 1 => mX, 2 => mY, 3 => mSx, 4 => mSy, 5 => mSh, _ => 0f };
                        if (mix == 0f) continue;
                        float v = to.Offset + value * to.Scale;
                        if (clamp)
                        {
                            if (to.Offset < to.Max) v = Math.Clamp(v, to.Offset, to.Max);
                            else v = Math.Clamp(v, to.Max, to.Offset);
                        }
                        if (localTarget) ApplyToLocal43(to.ToType, ref tx, ref ty, ref tr, ref tsx, ref tsy, ref tshy, v, mix, additive);
                        else ApplyToWorld43(to.ToType, ref w, v, mix, additive);
                    }
                }
                if (localTarget)
                {
                    t.X = tx; t.Y = ty; t.Rotation = tr; t.ScaleX = tsx; t.ScaleY = tsy; t.ShearY = tshy;
                }
                else
                {
                    Affine2D local;
                    if (t.Parent == null)
                    {
                        local = w; local.M31 -= skeleton.Data.X; local.M32 -= skeleton.Data.Y;
                    }
                    else if (t.Parent.World.TryInvert(out Affine2D pinv)) local = w * pinv;
                    else continue;
                    local.DecomposeCanonical(out float lx, out float ly, out float lr, out float lsx, out float lsy, out float lshx, out float lshy);
                    t.X = lx; t.Y = ly; t.Rotation = lr; t.ScaleX = lsx; t.ScaleY = lsy; t.ShearX = lshx; t.ShearY = lshy;
                }
            }
        }

        private static float FromValue43(int fromType, bool local, TransformConstraintData d,
            float sR, float sX, float sY, float sSx, float sSy, float sShy, in Affine2D w)
        {
            const float Rad2Deg = 180f / MathF.PI;
            float offRotDeg = d.Rotation * Rad2Deg, offShyDeg = d.ShearY * Rad2Deg;
            switch (fromType)
            {
                case 0:
                    if (local) return sR * Rad2Deg + offRotDeg;
                    {
                        float value = MathF.Atan2(w.M12, w.M11) * Rad2Deg + (w.Determinant > 0f ? offRotDeg : -offRotDeg);
                        if (value < 0f) value += 360f;
                        return value;
                    }
                case 1: return local ? sX + d.X : d.X * w.M11 + d.Y * w.M21 + w.M31;
                case 2: return local ? sY + d.Y : d.X * w.M12 + d.Y * w.M22 + w.M32;
                case 3: return local ? sSx + d.ScaleX : MathF.Sqrt(w.M11 * w.M11 + w.M12 * w.M12) + d.ScaleX;
                case 4: return local ? sSy + d.ScaleY : MathF.Sqrt(w.M21 * w.M21 + w.M22 * w.M22) + d.ScaleY;
                case 5:
                    if (local) return sShy * Rad2Deg + offShyDeg;
                    return MathF.Atan2(w.M22, w.M21) * Rad2Deg - MathF.Atan2(w.M12, w.M11) * Rad2Deg - 90f + offShyDeg;
                default: return 0f;
            }
        }

        private static void ApplyToLocal43(int toType, ref float x, ref float y, ref float rotation, ref float sx, ref float sy, ref float shy,
            float value, float mix, bool additive)
        {
            switch (toType)
            {
                case 0:
                {
                    float vr = value * MathF.PI / 180f;
                    rotation += (additive ? vr : vr - rotation) * mix;
                    break;
                }
                case 1: x += (additive ? value : value - x) * mix; break;
                case 2: y += (additive ? value : value - y) * mix; break;
                case 3:
                    if (additive) sx *= 1f + (value - 1f) * mix;
                    else if (sx != 0f) sx += (value - sx) * mix;
                    break;
                case 4:
                    if (additive) sy *= 1f + (value - 1f) * mix;
                    else if (sy != 0f) sy += (value - sy) * mix;
                    break;
                case 5:
                {
                    float vr = value * MathF.PI / 180f;
                    if (!additive) vr -= shy;
                    shy += vr * mix;
                    break;
                }
            }
        }

        private static void ApplyToWorld43(int toType, ref Affine2D w, float value, float mix, bool additive)
        {
            switch (toType)
            {
                case 0:
                {
                    float a = w.M11, b = w.M21, c = w.M12, dd = w.M22;
                    float vr = value * MathF.PI / 180f;
                    if (!additive) vr -= MathF.Atan2(c, a);
                    vr = Affine2D.NormalizeAngle(vr) * mix;
                    float cos = MathF.Cos(vr), sin = MathF.Sin(vr);
                    w.M11 = cos * a - sin * c; w.M12 = sin * a + cos * c;
                    w.M21 = cos * b - sin * dd; w.M22 = sin * b + cos * dd;
                    break;
                }
                case 1:
                    if (!additive) value -= w.M31;
                    w.M31 += value * mix;
                    break;
                case 2:
                    if (!additive) value -= w.M32;
                    w.M32 += value * mix;
                    break;
                case 3:
                    if (additive)
                    {
                        float s = 1f + (value - 1f) * mix;
                        w.M11 *= s; w.M12 *= s;
                    }
                    else
                    {
                        float a = w.M11, c = w.M12, len = MathF.Sqrt(a * a + c * c);
                        if (len != 0f) { float s = 1f + (value - len) * mix / len; w.M11 *= s; w.M12 *= s; }
                    }
                    break;
                case 4:
                    if (additive)
                    {
                        float s = 1f + (value - 1f) * mix;
                        w.M21 *= s; w.M22 *= s;
                    }
                    else
                    {
                        float b = w.M21, dd = w.M22, len = MathF.Sqrt(b * b + dd * dd);
                        if (len != 0f) { float s = 1f + (value - len) * mix / len; w.M21 *= s; w.M22 *= s; }
                    }
                    break;
                case 5:
                {
                    float b = w.M21, dd = w.M22, by = MathF.Atan2(dd, b);
                    float vr = (value + 90f) * MathF.PI / 180f;
                    if (additive) vr -= MathF.PI * 0.5f;
                    else vr = Affine2D.NormalizeAngle(vr - (by - MathF.Atan2(w.M12, w.M11)));
                    float ang = by + vr * mix;
                    float len = MathF.Sqrt(b * b + dd * dd);
                    w.M21 = MathF.Cos(ang) * len; w.M22 = MathF.Sin(ang) * len;
                    break;
                }
            }
        }

        /// <summary>世界量：r=atan2(M12,M11)；x/y=M31/M32；sx=|X 基|；sy=|Y 基|；shy=angle(Y)−angle(X)−90°（归一化 (−π,π]）。</summary>
        public static void ReadWorldMetrics(in Affine2D w, out float r, out float x, out float y, out float sx, out float sy, out float shy)
        {
            r = MathF.Atan2(w.M12, w.M11);
            x = w.M31; y = w.M32;
            sx = MathF.Sqrt(w.M11 * w.M11 + w.M12 * w.M12);
            sy = MathF.Sqrt(w.M21 * w.M21 + w.M22 * w.M22);
            float ay = MathF.Atan2(w.M22, w.M21);
            shy = Affine2D.NormalizeAngle(ay - r - MathF.PI * 0.5f);
        }
    }
}
