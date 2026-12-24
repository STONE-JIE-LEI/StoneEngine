using System;

namespace StoneEngine.Skeletal
{
    /// <summary>关键帧段曲线类型（缺省 linear；"stepped"；Bezier [cx1,cy1,cx2,cy2]）。</summary>
    public enum CurveKind : byte
    {
        Linear = 0,
        Stepped = 1,
        Bezier = 2,
    }

    /// <summary>
    /// 归一化曲线求值（v1 冻结）：给定段内线性 u∈[0,1]，返回 progress。
    /// Bezier：求 s 使 Bx(s)=u（Bx(s)=3(1−s)²s·cx1+3(1−s)s²·cx2+s³），progress=By(s)。
    /// 实现：Newton（最多 8 次）+ 越界/残差超限时二分 32 次兜底；u=0/1 精确返回 0/1。
    /// </summary>
    public static class CurveEvaluator
    {
        /// <summary>求 Bezier 段的归一化 progress（u=0→0，u=1→1）。</summary>
        public static float BezierProgress(float u, float cx1, float cy1, float cx2, float cy2)
        {
            if (u <= 0f) return 0f;
            if (u >= 1f) return 1f;

            float s = u;
            bool converged = false;
            for (int i = 0; i < 8; i++)
            {
                float x = Bezier(s, cx1, cx2);
                float dx = BezierDerivative(s, cx1, cx2);
                if (MathF.Abs(dx) < 1e-6f) { converged = false; break; }
                float ns = s - (x - u) / dx;
                if (!(ns >= 0f && ns <= 1f)) { converged = false; break; }
                if (MathF.Abs(ns - s) < 1e-7f) { s = ns; converged = true; break; }
                s = ns;
                converged = MathF.Abs(Bezier(s, cx1, cx2) - u) < 1e-6f;
            }

            if (!converged || MathF.Abs(Bezier(s, cx1, cx2) - u) > 1e-5f)
            {
                // 兜底：单调 x(s) 上二分。
                float lo = 0f, hi = 1f;
                for (int i = 0; i < 32; i++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (Bezier(mid, cx1, cx2) < u) lo = mid; else hi = mid;
                }
                s = (lo + hi) * 0.5f;
            }

            return Bezier(s, cy1, cy2);
        }

        private static float Bezier(float s, float p1, float p2)
        {
            float a = 1f - s;
            return 3f * a * a * s * p1 + 3f * a * s * s * p2 + s * s * s;
        }

        private static float BezierDerivative(float s, float p1, float p2)
        {
            float a = 1f - s;
            return 3f * a * a * p1 + 6f * a * s * (p2 - p1) + 3f * s * s * (1f - p2);
        }
    }
}
