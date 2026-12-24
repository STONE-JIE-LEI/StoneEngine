using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// P2-C2 Path 约束求解（纯自研；世界=skeleton 空间；不依赖任何第三方运行时）。
    /// <para><b>路径模型</b>：控制点世界 Cp[j]=targetSlot.Bone.World×PathAttachment 局部点；三次 Bezier 段 i=(Cp[3i],Cp[3i+1],Cp[3i+2],Cp[3i+3])，N 段。
    /// 每段以 K=16 等参数子区间作弦长表 acc[0..16]；segLen=acc[16]；cum[i]=Σ_{&lt;i}segLen；L=cum[N]。
    /// Sample(s)（弧长）：closed 把 s wrap 到 [0,L)，open clamp [0,L]；按 cum 选段 i，local=s−cum[i]，按 acc 线性插值定位 u=clamp((j+t)/16,0,1)；
    /// Point=B_i(u)；Tangent=normalize(B′_i(u))（|B′|&lt;1e-6 用 normalize(P3−P0)，再退化取 (1,0)）。</para>
    /// <para><b>constantSpeed 只影响 positionMode=percent 的起点映射 PctToArc(p)</b>：
    /// true → closed p wrap [0,1)，open p clamp [0,1]；s=p*L。
    /// false → 按 Bezier 参数：q=p*N（closed wrap [0,N)；open clamp p [0,1]，q=min(p*N,N)）；seg=min(floor(q),N−1)；u=q−seg；
    /// s=cum[seg]+Interp(acc[seg], u*16)。</para>
    /// <para><b>各骨弧长</b> s_i=s0+Offset_i：positionMode=fixed → s0=Position（px）；percent → s0=PctToArc(Position)。
    /// Offset：length → i*Spacing；percent → i*Spacing*L；fixed → i*(L/B)（忽略 Spacing）；proportional → Spacing*Σ_{k&lt;i} len_k，
    /// len_k=bone_k.Data.Length×|bone_k.World X 轴|（约束开始时快照）。L&lt;1e-6 → no-op；当前目标非 PathAttachment → no-op。</para>
    /// <para><b>平移</b>（translateMix；先做）：快照 cur_i=bone.World.Translation；newWorld=cur_i+(P_i−cur_i)*translateMix；
    /// local=parentWorld⁻¹·newWorld（根骨减 skeleton.x/y）；写 Bone.X/Y；全部写完全量重算世界。</para>
    /// <para><b>旋转</b>（rotateMix；后做，按 bones 顺序逐骨，每次写后全量重算世界）：
    /// tangent → angle(T_i)；chain/chainScale → i&lt;B−1：angle(P_{i+1}−P_i)（|diff|&lt;1e-5 用 tangent），i=B−1：angle(T_i)；
    /// 再加 Rotation（弧度）。转局部：v=parentLin⁻¹·unit(R)，desiredLocal=atan2(v)−bone.Data.ShearX；
    /// newRotation=currentRotation+normalize(desiredLocal−currentRotation)*rotateMix。
    /// chainScale 且 i&lt;B−1 且 rotateMix&gt;0：d=|P_{i+1}−P_i|，curLen=Data.Length×|bone.World X 轴|，
    /// factor=d/curLen（curLen,d&gt;1e-5 才做）→ bone.ScaleX *= 1+(factor−1)*rotateMix，重算世界后再写旋转。
    /// 假设 Normal/正缩放/可逆父（同 Transform 写回）；非 Normal/负缩放/非共形父为近似。mix==0 通道不写。</para>
    /// </summary>
    public static class PathSolver
    {
        public const int SubdivisionsPerSegment = 16;
        private const float Eps = 1e-5f;

        private sealed class Geometry
        {
            public Vector2[] Cp = Array.Empty<Vector2>();
            public int Segments;
            public bool Closed;
            public bool ConstantSpeed;
            public float[][] Acc = Array.Empty<float[]>();
            public float[] SegLen = Array.Empty<float>();
            public float[] Cum = Array.Empty<float>();
            public float Length;
            // P4 热路径 scratch（Solve 内复用；避免每帧 new Geometry/数组 → SKELB05）
            public float[] Prefix = Array.Empty<float>();
            public Vector2[] Points = Array.Empty<Vector2>();
            public Vector2[] Tangents = Array.Empty<Vector2>();
            public Vector2[] Current = Array.Empty<Vector2>();
        }

        [ThreadStatic] private static Geometry? _scratch;
        private static Geometry GetScratch() => _scratch ??= new Geometry();

        private static T[] EnsureSize<T>(T[] arr, int len)
        {
            if (arr.Length < len) return new T[len];
            return arr;
        }

        private static Geometry Build(PathAttachment path, Slot slot, Geometry? reuse = null)
        {
            Geometry g = reuse ?? new Geometry();
            int n = path.Data.ControlPointCount;
            Vector2[] cp = EnsureSize(g.Cp, n);
            Affine2D w = slot.Bone.World;
            for (int i = 0; i < n; i++)
            {
                Vector2 v = path.Data.Vertices[i];
                cp[i] = w.TransformPoint(v.X, v.Y);
            }
            int segs = path.Data.SegmentCount;
            if (segs < 1) segs = 1;
            g.Cp = cp; g.Segments = segs; g.Closed = path.Data.Closed; g.ConstantSpeed = path.Data.ConstantSpeed;
            if (g.Acc.Length < segs) { var na = new float[segs][]; Array.Copy(g.Acc, na, g.Acc.Length); g.Acc = na; }
            g.SegLen = EnsureSize(g.SegLen, segs);
            g.Cum = EnsureSize(g.Cum, segs + 1);
            g.Cum[0] = 0f;
            for (int s = 0; s < segs; s++)
            {
                Vector2 p0 = cp[3 * s], p1 = cp[3 * s + 1], p2 = cp[3 * s + 2], p3 = cp[3 * s + 3];
                float[] acc = g.Acc[s];
                if (acc == null || acc.Length < SubdivisionsPerSegment + 1) g.Acc[s] = acc = new float[SubdivisionsPerSegment + 1];
                acc[0] = 0f;
                Vector2 prev = p0;
                for (int j = 1; j <= SubdivisionsPerSegment; j++)
                {
                    Vector2 cur = Bezier(p0, p1, p2, p3, j / (float)SubdivisionsPerSegment);
                    acc[j] = acc[j - 1] + Vector2.Distance(prev, cur);
                    prev = cur;
                }
                g.SegLen[s] = acc[SubdivisionsPerSegment];
                g.Cum[s + 1] = g.Cum[s] + g.SegLen[s];
            }
            g.Length = g.Cum[segs];
            return g;
        }

        private static Vector2 Bezier(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float u)
        {
            float v = 1f - u;
            float a = v * v * v, b = 3f * v * v * u, c = 3f * v * u * u, d = u * u * u;
            return new Vector2(a * p0.X + b * p1.X + c * p2.X + d * p3.X, a * p0.Y + b * p1.Y + c * p2.Y + d * p3.Y);
        }

        private static Vector2 Derivative(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float u)
        {
            float v = 1f - u;
            float a = 3f * v * v, b = 6f * v * u, c = 3f * u * u;
            return new Vector2(
                a * (p1.X - p0.X) + b * (p2.X - p1.X) + c * (p3.X - p2.X),
                a * (p1.Y - p0.Y) + b * (p2.Y - p1.Y) + c * (p3.Y - p2.Y));
        }

        /// <summary>弧长 s → 世界点/单位切线。closed: s 对 L 取模；open: clamp [0,L]。</summary>
        private static void Sample(Geometry g, float s, out Vector2 point, out Vector2 tangent)
        {
            int n = g.Segments;
            float L = g.Length;
            if (n <= 0 || L <= 1e-6f) { point = default; tangent = new Vector2(1f, 0f); return; }
            if (g.Closed) { s %= L; if (s < 0f) s += L; }
            else { if (s < 0f) s = 0f; else if (s > L) s = L; }
            int seg = 0;
            while (seg < n - 1 && g.Cum[seg + 1] <= s) seg++;
            float local = s - g.Cum[seg];
            if (local < 0f) local = 0f;
            if (local > g.SegLen[seg]) local = g.SegLen[seg];
            float[] acc = g.Acc[seg];
            int j = 0;
            while (j < SubdivisionsPerSegment - 1 && acc[j + 1] <= local) j++;
            float denom = acc[j + 1] - acc[j];
            float t = denom > 1e-12f ? (local - acc[j]) / denom : 0f;
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            float u = (j + t) / (float)SubdivisionsPerSegment;
            if (u < 0f) u = 0f; else if (u > 1f) u = 1f;
            Vector2 p0 = g.Cp[3 * seg], p1 = g.Cp[3 * seg + 1], p2 = g.Cp[3 * seg + 2], p3 = g.Cp[3 * seg + 3];
            point = Bezier(p0, p1, p2, p3, u);
            Vector2 d = Derivative(p0, p1, p2, p3, u);
            float dl = d.Length();
            if (dl < 1e-6f)
            {
                Vector2 ch = p3 - p0;
                float cl = ch.Length();
                tangent = cl > 1e-6f ? ch / cl : new Vector2(1f, 0f);
            }
            else tangent = d / dl;
        }

        /// <summary>positionMode=percent 的 p → 弧长 s（constantSpeed 规则见类注释）。</summary>
        private static float PercentToArc(Geometry g, float p)
        {
            int n = g.Segments;
            float L = g.Length;
            if (n <= 0 || L <= 1e-6f) return 0f;
            if (g.Closed)
            {
                if (p < 0f || p >= 1f) { p %= 1f; if (p < 0f) p += 1f; }
            }
            else
            {
                if (p < 0f) p = 0f; else if (p > 1f) p = 1f;
            }
            if (g.ConstantSpeed) return p * L;
            float q;
            if (g.Closed)
            {
                q = p * n; q %= n; if (q < 0f) q += n;
                if (q >= n) q = 0f;
                int seg = (int)MathF.Floor(q); if (seg >= n) seg = n - 1;
                float u = q - seg;
                return g.Cum[seg] + InterpAcc(g.Acc[seg], u * SubdivisionsPerSegment);
            }
            q = p * n;
            if (q >= n) return L;
            int sg = (int)MathF.Floor(q); if (sg < 0) sg = 0; if (sg >= n) sg = n - 1;
            float uu = q - sg;
            return g.Cum[sg] + InterpAcc(g.Acc[sg], uu * SubdivisionsPerSegment);
        }

        private static float InterpAcc(float[] acc, float fi)
        {
            int j0 = (int)MathF.Floor(fi);
            if (j0 < 0) j0 = 0; else if (j0 >= SubdivisionsPerSegment) j0 = SubdivisionsPerSegment - 1;
            float frac = fi - j0;
            if (frac < 0f) frac = 0f; else if (frac > 1f) frac = 1f;
            return acc[j0] + (acc[j0 + 1] - acc[j0]) * frac;
        }

        // =====================================================================================
        //  公开查询（自建几何；便于测试/审计/README 数值）
        // =====================================================================================
        /// <summary>路径总弧长 L（控制点按 slot 当前世界变换；K=16 弦长表）。</summary>
        public static float ComputeLength(PathAttachment path, Slot slot)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            return Build(path, slot, GetScratch()).Length;
        }

        /// <summary>弧长 s 处世界点（closed wrap / open clamp）。</summary>
        public static Vector2 SamplePoint(PathAttachment path, Slot slot, float distance)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            Geometry g = Build(path, slot, GetScratch());
            Sample(g, distance, out Vector2 p, out _);
            return p;
        }

        /// <summary>弧长 s 处单位切线（closed wrap / open clamp）。</summary>
        public static Vector2 SampleTangent(PathAttachment path, Slot slot, float distance)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            Geometry g = Build(path, slot, GetScratch());
            Sample(g, distance, out _, out Vector2 t);
            return t;
        }

        /// <summary>弧长 s 处切线角（弧度，atan2(tangent.y,tangent.x)）。</summary>
        public static float SampleAngle(PathAttachment path, Slot slot, float distance)
        {
            Vector2 t = SampleTangent(path, slot, distance);
            return MathF.Atan2(t.Y, t.X);
        }

        /// <summary>弧长 s 处点与切线（一次构建几何）。</summary>
        public static void Sample(PathAttachment path, Slot slot, float distance, out Vector2 point, out Vector2 tangent)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            Sample(Build(path, slot, GetScratch()), distance, out point, out tangent);
        }

        // =====================================================================================
        //  求解
        // =====================================================================================
        public static void Solve(Skeleton skeleton, PathConstraintInstance instance)
        {
            if (skeleton == null) throw new ArgumentNullException(nameof(skeleton));
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            PathConstraintData data = instance.Data;
            float pathPosition = instance.EffectivePosition; // 2026-12-21：position/spacing 可被时间轴覆盖
            float pathSpacing = instance.EffectiveSpacing;
            float rotateMix = instance.GetEffectiveMix(ConstraintMixChannel.RotateMix);
            float translateMix = instance.GetEffectiveMix(ConstraintMixChannel.TranslateMix);
            if (!(rotateMix > 0f) && !(translateMix > 0f)) return;

            Slot targetSlot = instance.Target;
            if (targetSlot.CurrentAttachment is not PathAttachment path) return; // 当前目标非 path → no-op
            int B = instance.Bones.Count;
            if (B == 0) return;

            Geometry g = Build(path, targetSlot, GetScratch());
            if (g.Segments <= 0 || g.Length <= 1e-6f) return;
            int n = g.Segments;
            float L = g.Length;

            float s0 = data.PositionMode == PathPositionMode.Fixed ? pathPosition : PercentToArc(g, pathPosition);

            float[]? prefix = null;
            if (data.SpacingMode == PathSpacingMode.Proportional)
            {
                g.Prefix = EnsureSize(g.Prefix, B);
                prefix = g.Prefix;
                float acc = 0f;
                for (int i = 0; i < B; i++)
                {
                    prefix[i] = acc;
                    Bone b = instance.Bones[i];
                    float wx = MathF.Sqrt(b.World.M11 * b.World.M11 + b.World.M12 * b.World.M12);
                    acc += b.Data.Length * wx;
                }
            }

            g.Points = EnsureSize(g.Points, B); g.Tangents = EnsureSize(g.Tangents, B);
            Vector2[] pts = g.Points; Vector2[] tans = g.Tangents;
            for (int i = 0; i < B; i++)
            {
                float off;
                switch (data.SpacingMode)
                {
                    case PathSpacingMode.Fixed: off = i * (L / B); break;
                    case PathSpacingMode.Percent: off = i * pathSpacing * L; break;
                    case PathSpacingMode.Proportional: off = pathSpacing * prefix![i]; break;
                    default: off = i * pathSpacing; break;
                }
                float s = s0 + off;
                Sample(g, s, out pts[i], out tans[i]);
            }

            // ---- 平移（先做；快照当前世界原点） ----
            if (translateMix > 0f)
            {
                g.Current = EnsureSize(g.Current, B);
                Vector2[] cur = g.Current;
                for (int i = 0; i < B; i++) cur[i] = instance.Bones[i].World.Translation;
                for (int i = 0; i < B; i++)
                {
                    Bone b = instance.Bones[i];
                    Vector2 newWorld = cur[i] + (pts[i] - cur[i]) * translateMix;
                    Vector2 local = WorldToLocal(skeleton, b, newWorld);
                    b.X = local.X; b.Y = local.Y;
                }
                skeleton.RecomputeWorldTransformsNow();
            }

            // ---- 旋转（后做；逐骨写回，每次后全量重算世界） ----
            if (rotateMix > 0f)
            {
                for (int i = 0; i < B; i++)
                {
                    Bone b = instance.Bones[i];
                    float desired;
                    float d = 0f;
                    if (data.RotateMode != PathRotateMode.Tangent && i < B - 1)
                    {
                        Vector2 diff = pts[i + 1] - pts[i];
                        d = diff.Length();
                        desired = d > Eps ? MathF.Atan2(diff.Y, diff.X) : MathF.Atan2(tans[i].Y, tans[i].X);
                    }
                    else
                    {
                        desired = MathF.Atan2(tans[i].Y, tans[i].X);
                    }
                    desired += data.Rotation;

                    if (data.RotateMode == PathRotateMode.ChainScale && i < B - 1 && d > Eps && b.Data.Length > 1e-6f)
                    {
                        float curLen = b.Data.Length * MathF.Sqrt(b.World.M11 * b.World.M11 + b.World.M12 * b.World.M12);
                        if (curLen > Eps)
                        {
                            float factor = d / curLen;
                            b.ScaleX *= 1f + (factor - 1f) * rotateMix;
                            skeleton.RecomputeWorldTransformsNow();
                        }
                    }

                    SetWorldAngle(b, desired, rotateMix);
                    skeleton.RecomputeWorldTransformsNow();
                }
            }
        }

        private static Vector2 WorldToLocal(Skeleton skeleton, Bone bone, Vector2 worldPoint)
        {
            if (bone.Parent == null)
                return new Vector2(worldPoint.X - skeleton.Data.X, worldPoint.Y - skeleton.Data.Y);
            Affine2D pw = bone.Parent.World;
            if (!pw.TryInvert(out Affine2D inv)) return new Vector2(bone.X, bone.Y);
            return inv.TransformPoint(worldPoint);
        }

        private static void SetWorldAngle(Bone bone, float worldAngleRad, float mix)
        {
            Affine2D parentW = bone.Parent != null ? bone.Parent.World : Affine2D.Identity;
            if (!parentW.TryInvert(out Affine2D pInv)) return;
            Vector2 unit = new Vector2(MathF.Cos(worldAngleRad), MathF.Sin(worldAngleRad));
            Vector2 v = pInv.TransformVector(unit);
            if (v.LengthSquared() < 1e-12f) return;
            float phi = MathF.Atan2(v.Y, v.X);
            float desiredLocal = phi - bone.Data.ShearX;
            float delta = Affine2D.NormalizeAngle(desiredLocal - bone.Rotation);
            bone.Rotation += delta * mix;
        }
    }
}
