using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Rendering;

namespace StoneEngine.Skeletal
{
    /// <summary>P4 DebugDraw 图层（位标志；用于只画需要的类别）。</summary>
    [Flags]
    public enum SkeletalDebugLayer
    {
        None = 0,
        /// <summary>骨骼层级连线：父骨原点 → 子骨原点（每个非 root 骨一条）。</summary>
        Bones = 1,
        /// <summary>关节十字：每根骨原点处两条正交短线（2 × 骨数）。</summary>
        Joints = 2,
        /// <summary>骨骼轴：骨原点 → 骨局部 +X 方向 AxisLength 处（每骨一条）。</summary>
        BoneAxes = 4,
        /// <summary>Mesh 线框：每个当前 MeshAttachment 三角形三条边（3 × 三角形数，逐三角形，重复边不合并）。</summary>
        MeshWireframe = 8,
        /// <summary>IK 目标：最末受约束骨原点 → 目标骨原点（1 线）+ 目标点十字（2 线）= 3 × IK 约束数。</summary>
        IkTargets = 16,
        /// <summary>Path 控制点：每个当前 PathAttachment 控制点十字（2 × 控制点数）+ 相邻控制点连线（控制点数−1）。</summary>
        PathControls = 32,
        /// <summary>BoundingBox 边框：每槽当前 BoundingBoxAttachment 多边形闭合边（顶点数条）。</summary>
        BoundingBoxes = 64,
        All = Bones | Joints | BoneAxes | MeshWireframe | IkTargets | PathControls | BoundingBoxes,
    }

    /// <summary>P4 调试线段（世界空间；A→B；Layer=所属图层；Color=固定图层色）。</summary>
    public struct SkeletalDebugSegment
    {
        public Vector2 Start;
        public Vector2 End;
        public Color Color;
        public SkeletalDebugLayer Layer;
    }

    /// <summary>P4 DebugDraw 选项（class：默认 Layers=All、Root=Identity、JointSize=3、AxisLength=10）。</summary>
    public sealed class SkeletalDebugOptions
    {
        /// <summary>要生成的图层（默认 All）。</summary>
        public SkeletalDebugLayer Layers { get; set; } = SkeletalDebugLayer.All;
        /// <summary>skeleton 空间 → 场景世界：与渲染相同的 root（<c>Flip × NodeWorld</c>）；默认 Identity。</summary>
        public Matrix Root { get; set; } = Matrix.Identity;
        /// <summary>关节/十字半臂长（世界单位）；默认 3。</summary>
        public float JointSize { get; set; } = 3f;
        /// <summary>骨骼轴长度（骨局部 X 单位）；默认 10。</summary>
        public float AxisLength { get; set; } = 10f;
        public static SkeletalDebugOptions Default => new SkeletalDebugOptions();
    }

    /// <summary>
    /// P4 骨骼调试叠加数据生成（纯 CPU；无 GPU 依赖，可无头断言）。
    /// <para>
    /// 输入 <see cref="Skeleton"/> 的**当前姿态**（调用前先 UpdateWorldTransform / Apply）；输出世界空间线段数组，
    /// 由调用方用引擎 <see cref="DebugDraw"/> 绘制。典型接入（编辑器 RenderManager.Rendered 叠层，一个作用域画多个骨架）：
    /// <code>
    /// using var g = DebugDraw.World(e.SpriteBatch, camera);
    /// foreach (var sr in selectedOrAllVisibleSkeletonRenderers)
    ///     SkeletalDebugDraw.Draw(g, sr, new SkeletalDebugOptions { Layers = SkeletalDebugLayer.All }, 1.5f);
    /// </code>
    /// 也可先取数据：<c>SkeletalDebugDraw.Build(skeleton, options)</c>（skeleton 空间默认）或 <c>Build(renderer, options)</c>
    /// （自动套用 renderer 的 <c>Flip × MountNode.Transform.GetWorldMatrix()</c>，与 SkeletalMeshRenderer 画出的骨架对齐）。
    /// 只读取姿态，不修改 skeleton；不参与也不影响正常渲染。
    /// </para>
    /// </summary>
    public static class SkeletalDebugDraw
    {
        public static readonly Color BoneColor = new Color(255, 230, 120, 255);
        public static readonly Color JointColor = new Color(255, 90, 90, 255);
        public static readonly Color BoneAxisColor = new Color(255, 170, 60, 255);
        public static readonly Color MeshColor = new Color(80, 255, 140, 255);
        public static readonly Color IkColor = new Color(0, 220, 255, 255);
        public static readonly Color PathColor = new Color(255, 90, 255, 255);
        public static readonly Color BoundingBoxColor = new Color(140, 180, 255, 255);

        /// <summary>生成线段数组（skeleton 空间按 options.Root 变换；默认 Root=Identity）。不修改 skeleton。</summary>
        public static SkeletalDebugSegment[] Build(Skeleton skeleton, SkeletalDebugOptions? options = null)
        {
            if (skeleton == null) return Array.Empty<SkeletalDebugSegment>();
            var list = new List<SkeletalDebugSegment>(64);
            BuildInto(skeleton, list, options);
            return list.ToArray();
        }

        /// <summary>生成并追加到 destination（先 Clear；可逐帧复用列表避免分配）。不修改 skeleton。</summary>
        public static void BuildInto(Skeleton skeleton, List<SkeletalDebugSegment> destination, SkeletalDebugOptions? options = null)
        {
            if (skeleton == null) throw new ArgumentNullException(nameof(skeleton));
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            var o = options ?? new SkeletalDebugOptions();
            SkeletalDebugLayer layers = o.Layers;
            if (layers == SkeletalDebugLayer.None) return;
            Matrix root = o.Root;
            float joint = o.JointSize > 0f ? o.JointSize : 0f;

            // ---- 骨骼：层级连线 / 关节 / 轴 ----
            IReadOnlyList<Bone> bones = skeleton.Bones;
            if ((layers & SkeletalDebugLayer.Bones) != 0)
            {
                for (int i = 0; i < bones.Count; i++)
                {
                    Bone b = bones[i];
                    if (b.Parent == null) continue;
                    AddLine(destination, World(b.Parent.World.TransformPoint(0f, 0f), root), World(b.World.TransformPoint(0f, 0f), root), BoneColor, SkeletalDebugLayer.Bones);
                }
            }
            if ((layers & SkeletalDebugLayer.Joints) != 0)
            {
                for (int i = 0; i < bones.Count; i++)
                {
                    Vector2 p = World(bones[i].World.TransformPoint(0f, 0f), root);
                    AddCross(destination, p, joint, JointColor, SkeletalDebugLayer.Joints);
                }
            }
            if ((layers & SkeletalDebugLayer.BoneAxes) != 0)
            {
                float len = o.AxisLength;
                for (int i = 0; i < bones.Count; i++)
                {
                    Vector2 a = World(bones[i].World.TransformPoint(0f, 0f), root);
                    Vector2 b = World(bones[i].World.TransformPoint(len, 0f), root);
                    AddLine(destination, a, b, BoneAxisColor, SkeletalDebugLayer.BoneAxes);
                }
            }

            IReadOnlyList<Slot> slots = skeleton.DrawOrder; // 当前绘制序

            // ---- Mesh 线框：逐三角形 3 边（世界） ----
            if ((layers & SkeletalDebugLayer.MeshWireframe) != 0)
            {
                for (int s = 0; s < slots.Count; s++)
                {
                    Slot slot = slots[s];
                    if (slot.CurrentAttachment is not MeshAttachment mesh) continue;
                    int vc = mesh.VertexCount;
                    if (vc <= 0) continue;
                    Vector2[] wv = mesh.WorldVertices(slot); // skeleton 空间
                    IReadOnlyList<int> tris = mesh.Triangles;
                    for (int t = 0; t + 2 < tris.Count; t += 3)
                    {
                        Vector2 a = World(wv[tris[t]], root);
                        Vector2 b = World(wv[tris[t + 1]], root);
                        Vector2 c = World(wv[tris[t + 2]], root);
                        AddLine(destination, a, b, MeshColor, SkeletalDebugLayer.MeshWireframe);
                        AddLine(destination, b, c, MeshColor, SkeletalDebugLayer.MeshWireframe);
                        AddLine(destination, c, a, MeshColor, SkeletalDebugLayer.MeshWireframe);
                    }
                }
            }

            // ---- IK 目标：末骨原点 → 目标骨原点 + 目标十字 ----
            if ((layers & SkeletalDebugLayer.IkTargets) != 0)
            {
                IReadOnlyList<ConstraintInstance> cons = skeleton.Constraints;
                for (int ci = 0; ci < cons.Count; ci++)
                {
                    if (cons[ci] is not IkConstraintInstance ik) continue;
                    Vector2 target = World(ik.Target.World.TransformPoint(0f, 0f), root);
                    Vector2 tip = ik.Bones.Count > 0
                        ? World(ik.Bones[ik.Bones.Count - 1].World.TransformPoint(0f, 0f), root)
                        : target;
                    AddLine(destination, tip, target, IkColor, SkeletalDebugLayer.IkTargets);
                    AddCross(destination, target, joint * 1.5f, IkColor, SkeletalDebugLayer.IkTargets);
                }
            }

            // ---- Path 控制点：十字 + 相邻连线 ----
            if ((layers & SkeletalDebugLayer.PathControls) != 0)
            {
                for (int s = 0; s < slots.Count; s++)
                {
                    Slot slot = slots[s];
                    if (slot.CurrentAttachment is not PathAttachment path) continue;
                    Vector2[] cp = path.WorldVertices(slot);
                    for (int i = 0; i < cp.Length; i++) AddCross(destination, World(cp[i], root), joint, PathColor, SkeletalDebugLayer.PathControls);
                    for (int i = 0; i + 1 < cp.Length; i++)
                        AddLine(destination, World(cp[i], root), World(cp[i + 1], root), PathColor, SkeletalDebugLayer.PathControls);
                }
            }

            // ---- BoundingBox 边框（闭合多边形） ----
            if ((layers & SkeletalDebugLayer.BoundingBoxes) != 0)
            {
                for (int s = 0; s < slots.Count; s++)
                {
                    Slot slot = slots[s];
                    if (slot.CurrentAttachment is not BoundingBoxAttachment bbox) continue;
                    Vector2[] wv = bbox.WorldVertices(slot);
                    int n = wv.Length;
                    for (int i = 0; i < n; i++)
                        AddLine(destination, World(wv[i], root), World(wv[(i + 1) % n], root), BoundingBoxColor, SkeletalDebugLayer.BoundingBoxes);
                }
            }
        }

        /// <summary>
        /// 对 SkeletonRenderer 生成调试段：自动使用与渲染一致的 root = <c>Flip × MountNode.Transform.GetWorldMatrix()</c>。
        /// 未绑定 Skeleton 返回空数组；不修改 renderer/skeleton。选中（只画选中项）由调用方只传该 renderer。
        /// </summary>
        public static SkeletalDebugSegment[] Build(SkeletonRenderer? renderer, SkeletalDebugOptions? options = null)
        {
            if (renderer == null) return Array.Empty<SkeletalDebugSegment>();
            Skeleton? skeleton = renderer.Skeleton;
            if (skeleton == null) return Array.Empty<SkeletalDebugSegment>();
            var src = options ?? new SkeletalDebugOptions();
            Matrix nodeWorld = Matrix.Identity;
            var node = renderer.MountNode;
            if (node != null)
            {
                var tf = node.Transform;
                if (tf != null) nodeWorld = tf.GetWorldMatrix();
            }
            float fx = renderer.FlipX ? -1f : 1f;
            float fy = renderer.FlipY ? -1f : 1f;
            var o = new SkeletalDebugOptions
            {
                Layers = src.Layers,
                JointSize = src.JointSize,
                AxisLength = src.AxisLength,
                Root = Matrix.CreateTranslation(-renderer.AnchorPoint.X, -renderer.AnchorPoint.Y, 0f) * Matrix.CreateScale(fx, fy, 1f) * nodeWorld,
            };
            return Build(skeleton, o);
        }

        /// <summary>
        /// 用已有 <see cref="DebugDraw"/> 作用域绘制该 skeleton 的调试段（调用方负责 <c>using var g = DebugDraw.World(...)</c>，
        /// 一次作用域内可连续画多个骨架）；返回绘制线段数。仅调用 DebugDraw.DrawLine → 不改变骨架/渲染状态之外的任何内容。
        /// </summary>
        public static int Draw(DebugDraw g, Skeleton skeleton, SkeletalDebugOptions? options = null, float thickness = 1f, float layerDepth = 0f)
        {
            if (g == null) throw new ArgumentNullException(nameof(g));
            var segs = Build(skeleton, options);
            for (int i = 0; i < segs.Length; i++) g.DrawLine(segs[i].Start, segs[i].End, segs[i].Color, thickness, layerDepth);
            return segs.Length;
        }

        /// <summary>同上（SkeletonRenderer 重载：自动 root=Flip×NodeWorld）。</summary>
        public static int Draw(DebugDraw g, SkeletonRenderer renderer, SkeletalDebugOptions? options = null, float thickness = 1f, float layerDepth = 0f)
        {
            if (g == null) throw new ArgumentNullException(nameof(g));
            var segs = Build(renderer, options);
            for (int i = 0; i < segs.Length; i++) g.DrawLine(segs[i].Start, segs[i].End, segs[i].Color, thickness, layerDepth);
            return segs.Length;
        }

        private static Vector2 World(Vector2 p, in Matrix root) => Vector2.Transform(p, root);

        private static void AddLine(List<SkeletalDebugSegment> dst, Vector2 a, Vector2 b, Color color, SkeletalDebugLayer layer)
            => dst.Add(new SkeletalDebugSegment { Start = a, End = b, Color = color, Layer = layer });

        private static void AddCross(List<SkeletalDebugSegment> dst, Vector2 p, float half, Color color, SkeletalDebugLayer layer)
        {
            dst.Add(new SkeletalDebugSegment { Start = new Vector2(p.X - half, p.Y), End = new Vector2(p.X + half, p.Y), Color = color, Layer = layer });
            dst.Add(new SkeletalDebugSegment { Start = new Vector2(p.X, p.Y - half), End = new Vector2(p.X, p.Y + half), Color = color, Layer = layer });
        }
    }
}
