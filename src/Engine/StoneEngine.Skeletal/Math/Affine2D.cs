using System;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 2D 仿射矩阵（行向量约定：v' = v * M；对齐引擎 Vector2.Transform(v, Matrix)）。
    /// 布局：[[M11, M12], [M21, M22], [M31, M32]]——平移在第三行（注意与 MonoGame Matrix 的 M41/M42 不同名，
    /// 转 Matrix 时须映射 M31→M41、M32→M42）。
    /// 局部矩阵固定为 L = Scale(sx,sy) · Shear(shx,shy) · Rotate(r) · Translate(x,y)（行向量依次作用）。
    /// </summary>
    public struct Affine2D
    {
        public float M11, M12, M21, M22, M31, M32;

        /// <summary>单位矩阵。</summary>
        public static Affine2D Identity => new Affine2D { M11 = 1f, M12 = 0f, M21 = 0f, M22 = 1f, M31 = 0f, M32 = 0f };

        public Affine2D(float m11, float m12, float m21, float m22, float m31, float m32)
        {
            M11 = m11; M12 = m12; M21 = m21; M22 = m22; M31 = m31; M32 = m32;
        }

        /// <summary>平移分量（第三行）。</summary>
        public Vector2 Translation
        {
            get => new Vector2(M31, M32);
            set { M31 = value.X; M32 = value.Y; }
        }

        /// <summary>X 轴方向角（弧度）= atan2(M12, M11)；带 shear 时等于 r + shearX，不是 r。</summary>
        public float RotationX => MathF.Atan2(M12, M11);

        /// <summary>线性部分行列式（负值 = 含反射）。</summary>
        public float Determinant => M11 * M22 - M12 * M21;

        /// <summary>旋转矩阵（行向量：x 向 +Y 转；与 Matrix.CreateRotationZ 同号）。</summary>
        public static Affine2D CreateRotation(float radians)
        {
            float c = MathF.Cos(radians), s = MathF.Sin(radians);
            return new Affine2D(c, s, -s, c, 0f, 0f);
        }

        /// <summary>缩放矩阵。</summary>
        public static Affine2D CreateScale(float sx, float sy) => new Affine2D(sx, 0f, 0f, sy, 0f, 0f);

        /// <summary>平移矩阵。</summary>
        public static Affine2D CreateTranslation(float x, float y) => new Affine2D(1f, 0f, 0f, 1f, x, y);

        /// <summary>
        /// 角度剪切矩阵：Sh = [[cos shx, sin shx], [−sin shy, cos shy]]。
        /// 与 S·R 组合后，X 基方向 = r + shx、长度 |sx|；Y 基方向 = r + 90° + shy、长度 |sy|（与 25A/25 §7.2 冻结语义一致）。
        /// </summary>
        public static Affine2D CreateShear(float shearXRad, float shearYRad)
            => new Affine2D(MathF.Cos(shearXRad), MathF.Sin(shearXRad), -MathF.Sin(shearYRad), MathF.Cos(shearYRad), 0f, 0f);

        /// <summary>
        /// 由局部姿态构造 L = Scale · Shear(角度) · Rotate · Translate。
        /// rotation/shear 为弧度；scale 可为 0/负。
        /// </summary>
        public static Affine2D FromLocal(float x, float y, float rotation, float scaleX, float scaleY, float shearX, float shearY)
            => CreateScale(scaleX, scaleY) * CreateShear(shearX, shearY) * CreateRotation(rotation) * CreateTranslation(x, y);

        /// <summary>行向量矩阵乘法：v*(A*B) = (v*A)*B。</summary>
        public static Affine2D operator *(Affine2D a, Affine2D b)
        {
            return new Affine2D(
                a.M11 * b.M11 + a.M12 * b.M21,
                a.M11 * b.M12 + a.M12 * b.M22,
                a.M21 * b.M11 + a.M22 * b.M21,
                a.M21 * b.M12 + a.M22 * b.M22,
                a.M31 * b.M11 + a.M32 * b.M21 + b.M31,
                a.M31 * b.M12 + a.M32 * b.M22 + b.M32);
        }

        /// <summary>变换一个点（含平移）。</summary>
        public Vector2 TransformPoint(Vector2 p)
            => new Vector2(p.X * M11 + p.Y * M21 + M31, p.X * M12 + p.Y * M22 + M32);

        /// <summary>变换一个方向向量（不含平移）。</summary>
        public Vector2 TransformVector(Vector2 v)
            => new Vector2(v.X * M11 + v.Y * M21, v.X * M12 + v.Y * M22);

        /// <summary>点变换（float 版）。</summary>
        public Vector2 TransformPoint(float x, float y)
            => new Vector2(x * M11 + y * M21 + M31, x * M12 + y * M22 + M32);

        /// <summary>求逆；不可逆（|det| &lt; 1e-12 或非有限）返回 false。</summary>
        public bool TryInvert(out Affine2D inverse)
        {
            float det = Determinant;
            if (!float.IsFinite(det) || MathF.Abs(det) < 1e-12f)
            {
                inverse = default;
                return false;
            }

            float invDet = 1f / det;
            float a = M22 * invDet, b = -M12 * invDet;
            float c = -M21 * invDet, d = M11 * invDet;
            inverse = new Affine2D(
                a, b, c, d,
                -(M31 * a + M32 * c),
                -(M31 * b + M32 * d));
            return true;
        }

        /// <summary>求逆；不可逆时抛 <see cref="InvalidOperationException"/>（每帧热路径请用 <see cref="TryInvert"/>）。</summary>
        public Affine2D Inverse()
        {
            if (!TryInvert(out var inv))
                throw new InvalidOperationException("[Skeletal] Affine2D 不可逆（行列式接近 0；scale 允许为 0）。");
            return inv;
        }

        /// <summary>转换为 MonoGame Matrix（平移 M31/M32 → M41/M42，其余 0/1）。</summary>
        public Matrix ToMatrix()
            => new Matrix(
                M11, M12, 0f, 0f,
                M21, M22, 0f, 0f,
                0f, 0f, 1f, 0f,
                M31, M32, 0f, 1f);

        /// <summary>
        /// 规范化分解（canonical）：固定 shearX = 0；scaleX ≥ 0；反射折叠进 scaleY 的符号；
        /// shearY = atan2(−dot, det)。7 参数→6 矩阵元不唯一，故分解结果只是 canonical 等价类（测试按 矩阵→参数→矩阵）。
        /// 退化（|u| ≤ 1e-4）：scaleX=0，rotation 由 Y 基决定（atan2(M22,M21) − π/2），shearY=0。
        /// </summary>
        public void DecomposeCanonical(out float x, out float y, out float rotation, out float scaleX, out float scaleY, out float shearX, out float shearY)
        {
            x = M31; y = M32;
            shearX = 0f;

            float ux = M11, uy = M12;
            float vx = M21, vy = M22;
            float uLen = MathF.Sqrt(ux * ux + uy * uy);

            if (uLen > 1e-4f)
            {
                float det = ux * vy - uy * vx;
                float vLen = MathF.Sqrt(vx * vx + vy * vy);
                rotation = MathF.Atan2(uy, ux);
                scaleX = uLen;
                // det<0 → 反射折叠进 signed scaleY；det==0 且 v≠0（两基平行）时仍取 |v| 正长度，
                // 由 shy=±90° 表达平行/反向（若用 sign(det)*|v| 会在 det==0 把 y 基丢成 0）。
                scaleY = det < 0f ? -vLen : vLen;
                float dot = ux * vx + uy * vy;
                shearY = MathF.Atan2(-dot, det);
                // 反射折叠进 scaleY（det<0 → sy 为负）时，y 基方向 = ry + 180°，
                // 故 canonical shearY 需再减 π（否则重建出的 Y 基方向会反向）。
                if (det < 0f) shearY -= MathF.PI;
            }
            else
            {
                float vLen = MathF.Sqrt(vx * vx + vy * vy);
                if (vLen > 1e-4f)
                {
                    rotation = MathF.Atan2(vy, vx) - MathF.PI * 0.5f;
                    scaleX = 0f;
                    scaleY = vLen;
                    shearY = 0f;
                }
                else
                {
                    rotation = 0f; scaleX = 0f; scaleY = 0f; shearY = 0f;
                }
            }

            // 归一化到 (−π, π]
            rotation = NormalizeAngle(rotation);
            shearY = NormalizeAngle(shearY);
        }

        /// <summary>把角度归一化到 (−π, π]。</summary>
        public static float NormalizeAngle(float radians)
        {
            const float TwoPi = MathF.PI * 2f;
            radians %= TwoPi;
            if (radians > MathF.PI) radians -= TwoPi;
            else if (radians <= -MathF.PI) radians += TwoPi;
            return radians;
        }

        /// <summary>两个角之间的最短有符号差（a - b 归一化到 (−π, π]）。</summary>
        public static float DeltaAngle(float a, float b) => NormalizeAngle(a - b);

        public override string ToString()
            => $"[{M11:F5},{M12:F5}; {M21:F5},{M22:F5}; t=({M31:F3},{M32:F3})]";
    }
}
