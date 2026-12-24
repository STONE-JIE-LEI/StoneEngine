using System;

namespace StoneEngine.Skeletal
{
    /// <summary>骨骼继承模式（与 25A v1 字符串枚举严格对应：normal / onlyTranslation / noRotationOrReflection / noScale / noScaleOrReflection）。</summary>
    public enum InheritMode
    {
        Normal = 0,
        OnlyTranslation = 1,
        NoRotationOrReflection = 2,
        NoScale = 3,
        NoScaleOrReflection = 4,
    }

    /// <summary>
    /// 骨骼继承合成（5 模式精确公式，行向量/弧度；v1 无 skeleton.scaleX/Y，故恒为 1）。
    /// 所有模式的位置都先按父级完整线性矩阵变换：W_t = (x,y)·P_lin + P_t；
    /// 只有线性部分按模式不同。公式来源：公开 Spine 4.2 Bone.UpdateWorldTransform 语义（仅作对照，纯自研实现）。
    /// </summary>
    public static class BoneInheritance
    {
        /// <summary>
        /// 按继承模式合成子骨世界矩阵。local 为 L = S·Sh·R·T（其平移行即局部 (x,y)）。
        /// 注意：3 参重载因矩阵不保留局部 rotation 与 shearX 的分离，NoScale*/NoRotationOrReflection 的投影角取
        /// atan2(local.M12, local.M11)（= r+shearX）；骨骼运行时请用 4 参重载传入真实局部 Rotation（与 Spine 语义一致）。
        /// </summary>
        public static Affine2D Compose(in Affine2D local, in Affine2D parent, InheritMode mode)
            => Compose(local, parent, mode, MathF.Atan2(local.M12, local.M11));

        /// <summary>按继承模式合成子骨世界矩阵；<paramref name="localRotationRad"/> 为局部 rotation（弧度，不含 shearX）。</summary>
        public static Affine2D Compose(in Affine2D local, in Affine2D parent, InheritMode mode, float localRotationRad)
        {
            // W_t = (x,y)·P_lin + P_t
            float tx = local.M31 * parent.M11 + local.M32 * parent.M21 + parent.M31;
            float ty = local.M31 * parent.M12 + local.M32 * parent.M22 + parent.M32;

            switch (mode)
            {
                case InheritMode.Normal:
                    return local * parent;

                case InheritMode.OnlyTranslation:
                    return new Affine2D(local.M11, local.M12, local.M21, local.M22, tx, ty);

                case InheritMode.NoRotationOrReflection:
                {
                    float pa = parent.M11, pc = parent.M12, pb = parent.M21, pd = parent.M22;
                    float s = pa * pa + pc * pc;
                    float prx;
                    if (s > 1e-4f)
                    {
                        s = MathF.Abs(pa * pd - pb * pc) / s;
                        pb = pc * s;
                        pd = pa * s;
                        prx = MathF.Atan2(pc, pa);
                    }
                    else
                    {
                        pa = 0f; pc = 0f;
                        prx = MathF.PI * 0.5f - MathF.Atan2(pd, pb);
                    }

                    // 由局部参数取 rx/ry 基（local 的线性部分来自 S·Sh·R；这里直接取局部 rotation/shear 等价基）
                    // local 线性基：x 轴 (M11,M12) = sx*(cos(rx),sin(rx)); y 轴 (M21,M22) = sy*(cos(ry),sin(ry))
                    // rx' = rx − prx; ry' = ry − prx（等价于把整个局部线性部分绕原点转 −prx）。
                    // 这里不拆角度而是直接旋转 local 的两个基向量，数值等价且更稳。
                    float lx = local.M11, ly = local.M12; // x 基
                    float mx = local.M21, my = local.M22; // y 基
                    float c = MathF.Cos(-prx), sn = MathF.Sin(-prx);
                    float la = lx * c - ly * sn;   // x 基转 −prx
                    float lc = lx * sn + ly * c;
                    float lb = mx * c - my * sn;
                    float ld = mx * sn + my * c;

                    // Spine: a = pa*la − pb*lc; b = pa*lb − pb*ld; c = pc*la + pd*lc; d = pc*lb + pd*ld (列约定 a,b,c,d)
                    // 行向量映射：W.M11=a, W.M12=c, W.M21=b, W.M22=d。
                    return new Affine2D(
                        pa * la - pb * lc,
                        pc * la + pd * lc,
                        pa * lb - pb * ld,
                        pc * lb + pd * ld,
                        tx, ty);
                }

                case InheritMode.NoScale:
                case InheritMode.NoScaleOrReflection:
                {
                    // 用局部 rotation（不含 shearX；与 Spine 一致）投影父矩阵到「父旋转方向」；NoScale 保留反射（s 可负），NoScaleOrReflection 去反射。
                    float rot = localRotationRad;
                    float cos = MathF.Cos(rot), sin = MathF.Sin(rot);
                    float za = parent.M11 * cos + parent.M21 * sin;
                    float zc = parent.M12 * cos + parent.M22 * sin;
                    float s = MathF.Sqrt(za * za + zc * zc);
                    if (s > 1e-5f) s = 1f / s;
                    za *= s; zc *= s;
                    s = MathF.Sqrt(za * za + zc * zc);
                    if (mode == InheritMode.NoScale && parent.Determinant < 0f) s = -s;

                    float rot2 = MathF.PI * 0.5f + MathF.Atan2(zc, za);
                    float zb = MathF.Cos(rot2) * s;
                    float zd = MathF.Sin(rot2) * s;

                    // 2026-12-21 修复：Spine NoScale 的局部基**不含 rotation**（rotation 已用于上面的 za/zc 对齐父轴），
                    // 局部基 = Scale·Shear（即 local 去掉 Rotation）。之前直接取 local 线性基会在手臂/手上重复旋转，
                    // 造成 noScale 骨姿势严重错乱。
                    Affine2D localNoRot = local * Affine2D.CreateRotation(-rot);
                    float la = localNoRot.M11, lc = localNoRot.M12;   // x 基（含 shearX/scaleX）
                    float lb = localNoRot.M21, ld = localNoRot.M22;   // y 基（含 shearY/scaleY）

                    // Spine: a=za*la+zb*lc; b=za*lb+zb*ld; c=zc*la+zd*lc; d=zc*lb+zd*ld
                    // 行向量：M11=a, M12=c, M21=b, M22=d。
                    return new Affine2D(
                        za * la + zb * lc,
                        zc * la + zd * lc,
                        za * lb + zb * ld,
                        zc * lb + zd * ld,
                        tx, ty);
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(mode), mode, "未知继承模式");
            }
        }
    }
}
