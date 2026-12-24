using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StoneEngine.Animation;

namespace StoneEngine.Skeletal
{
    /// <summary>插槽混合模式（数据枚举；P1 仅 normal，其余在读取期报 UNSUPPORTED_BLEND）。</summary>
    public enum SkeletalBlendMode
    {
        Normal = 0,
        Additive = 1,
        Multiply = 2,
        Screen = 3,
    }

    /// <summary>骨骼局部通道（每条 P1 时间轴只驱动一个标量通道；translate 在读取期拆成 X/Y 两条）。</summary>
    public enum BoneChannel
    {
        Rotate = 0,
        TranslateX = 1,
        TranslateY = 2,
        ScaleX = 3,
        ScaleY = 4,
        ShearX = 5,
        ShearY = 6,
    }

    /// <summary>骨骼 setup 数据（不可变，由 <see cref="SkeletonJsonReader"/> 构造，跨 Skeleton 实例共享）。</summary>
    public sealed class BoneData
    {
        public string Name { get; }
        public int Index { get; }
        public int ParentIndex { get; }
        public float Length { get; }
        public float X { get; }
        public float Y { get; }
        /// <summary>局部旋转（弧度；.skel 中的度已转换）。</summary>
        public float Rotation { get; }
        public float ScaleX { get; }
        public float ScaleY { get; }
        /// <summary>角剪切（弧度；.skel 中的度已转换）。</summary>
        public float ShearX { get; }
        public float ShearY { get; }
        public InheritMode Inherit { get; }

        internal BoneData(string name, int index, int parentIndex, float length, float x, float y,
            float rotation, float scaleX, float scaleY, float shearX, float shearY, InheritMode inherit)
        {
            Name = name; Index = index; ParentIndex = parentIndex; Length = length; X = x; Y = y;
            Rotation = rotation; ScaleX = scaleX; ScaleY = scaleY; ShearX = shearX; ShearY = shearY; Inherit = inherit;
        }

        public override string ToString() => Name;
    }

    /// <summary>插槽 setup 数据（不可变）。</summary>
    public sealed class SlotData
    {
        public string Name { get; }
        public int Index { get; }
        public int BoneIndex { get; }
        public string BoneName { get; }
        /// <summary>setup 姿态附件名；null/空 = 无附件。</summary>
        public string? AttachmentName { get; }
        /// <summary>基础 RGBA tint（rrggbbaa 解析结果）。</summary>
        public Color Color { get; }
        /// <summary>双色染色暗色（P3a；rrggbbaa 解析结果，默认白=关闭双色）。</summary>
        public Color DarkColor { get; }
        public SkeletalBlendMode Blend { get; }

        internal SlotData(string name, int index, int boneIndex, string boneName, string? attachmentName, Color color, Color darkColor, SkeletalBlendMode blend)
        {
            Name = name; Index = index; BoneIndex = boneIndex; BoneName = boneName;
            AttachmentName = attachmentName; Color = color; DarkColor = darkColor; Blend = blend;
        }

        public override string ToString() => Name;
    }

    /// <summary>
    /// 附件数据联合基类（P2-A：region / mesh）。<see cref="Key"/> = skin 中附件 key；<see cref="Path"/> = 图集区域名。
    /// </summary>
    public abstract class AttachmentData
    {
        public string Key { get; }
        public string Path { get; }
        public Color Color { get; }
        internal AttachmentData(string key, string path, Color color)
        {
            Key = key; Path = path; Color = color;
        }
        public override string ToString() => Key;
    }

    /// <summary>2026-12-21：4.3 sequence 附件元数据（region/mesh 帧序列；渲染选帧后续接入）。</summary>
    public sealed class SequenceData
    {
        public int Count { get; }
        public int Start { get; }
        public int Digits { get; }
        public int SetupIndex { get; }
        public SequenceData(int count, int start, int digits, int setupIndex) { Count = count; Start = start; Digits = digits; SetupIndex = setupIndex; }
        /// <summary>规范路径：basePath + "_" + (start+index) 左补零到 digits 位。</summary>
        public string GetRegionPath(string basePath, int index) => basePath + "_" + (Start + index).ToString("D" + Math.Max(1, Digits));
    }

    /// <summary>区域附件数据（P1；不可变）。x/y 为四边形中心相对骨原点的偏移，rotation 为弧度。</summary>
    public sealed class RegionAttachmentData : AttachmentData
    {
        public float X { get; }
        public float Y { get; }
        public float Rotation { get; }
        public float ScaleX { get; }
        public float ScaleY { get; }
        public float Width { get; }
        public float Height { get; }
        public SequenceData? Sequence { get; }

        internal RegionAttachmentData(string key, string path, float x, float y, float rotation,
            float scaleX, float scaleY, float width, float height, Color color, SequenceData? sequence = null)
            : base(key, path, color)
        {
            X = x; Y = y; Rotation = rotation; ScaleX = scaleX; ScaleY = scaleY; Width = width; Height = height; Sequence = sequence;
        }
    }

    /// <summary>加权蒙皮的一条影响（不可变）：骨索引 + 该骨局部坐标 + 归一化权重（权重和=1，加载期归一化）。</summary>
    public readonly struct MeshInfluenceData
    {
        /// <summary>骨索引；-1 = 表示 unweighted 顶点的“槽骨”占位。</summary>
        public int BoneIndex { get; }
        public string BoneName { get; }
        /// <summary>该骨局部坐标（未加权时即顶点槽骨局部坐标）。</summary>
        public float X { get; }
        public float Y { get; }
        public float Weight { get; }

        public MeshInfluenceData(int boneIndex, string boneName, float x, float y, float weight)
        {
            BoneIndex = boneIndex; BoneName = boneName ?? string.Empty; X = x; Y = y; Weight = weight;
        }
    }

    /// <summary>
    /// 网格附件数据（P2-A；不可变）。uvs 为 2V 页归一化（[0,1]，左上原点 v 向下）；triangles 为 3T 顶点索引；
    /// vertices 中 weighted=false → 每顶点 {x,y}（槽骨局部）；weighted=true → 每顶点 weights[1..8]（骨局部 + 归一化权重）。
    /// </summary>
    public sealed class MeshAttachmentData : AttachmentData
    {
        public bool Weighted { get; }
        /// <summary>2V 个 float：[u0,v0,u1,v1,...]（页归一化，v 向下）。</summary>
        public IReadOnlyList<float> Uvs { get; }
        /// <summary>3T 个顶点索引（0..V-1）。</summary>
        public IReadOnlyList<int> Triangles { get; }
        /// <summary>hull 顶点索引（可选；空 = 未提供）。</summary>
        public IReadOnlyList<int> Hull { get; }
        /// <summary>可选名义尺寸（0 = 未提供）。</summary>
        public float Width { get; }
        public float Height { get; }
        public int VertexCount { get; }
        /// <summary>每顶点的影响数组（长度 V）：unweighted 时长度 1（BoneIndex=-1, Weight=1, X/Y=顶点）；weighted 时 1..8 且权重和=1。</summary>
        public IReadOnlyList<MeshInfluenceData[]> Influences { get; }
        /// <summary>2026-12-21：加权 mesh 的权重影响总数（unweighted = VertexCount）。</summary>
        public int InfluenceCount { get; }
        /// <summary>deform 偏移数组长度：unweighted 2V；weighted 2×权重影响总数（每影响一对 dx,dy，Spine 4.x weighted deform 语义）。</summary>
        public int DeformLength { get; }
        public SequenceData? Sequence { get; }

        internal MeshAttachmentData(string key, string path, bool weighted, float[] uvs, int[] triangles, int[] hull,
            float width, float height, MeshInfluenceData[][] influences, Color color, SequenceData? sequence = null)
            : base(key, path, color)
        {
            Sequence = sequence;
            Weighted = weighted; Uvs = uvs; Triangles = triangles; Hull = hull; Width = width; Height = height;
            Influences = influences; VertexCount = influences.Length;
            int ic = 0; for (int i = 0; i < influences.Length; i++) ic += influences[i].Length;
            InfluenceCount = ic;
            DeformLength = weighted ? ic * 2 : influences.Length * 2;
        }

        /// <summary>第 vertex 个顶点的页归一化 UV。</summary>
        public Vector2 GetUv(int vertex) => new Vector2(Uvs[vertex * 2], Uvs[vertex * 2 + 1]);

        /// <summary>P3a-2b LinkedMesh 解析：复制父 mesh 的几何/权重/UV/三角形（共享只读数组），换自己的 key/path/尺寸/颜色；deform 以本 key 独立。</summary>
        internal MeshAttachmentData CloneAsLinked(string key, string path, float? width, float? height, Color? color)
        {
            var inf = new MeshInfluenceData[Influences.Count][];
            for (int i = 0; i < inf.Length; i++) inf[i] = Influences[i];
            return new MeshAttachmentData(key, path, Weighted, (float[])Uvs, (int[])Triangles, (int[])Hull,
                width ?? Width, height ?? Height, inf, color ?? Color);
        }
    }

    /// <summary>皮肤（P2-A 多皮肤）：slotName → attachmentKey → AttachmentData（region 或 mesh）。</summary>
    public sealed class SkinData
    {
        public string Name { get; }
        public IReadOnlyDictionary<string, IReadOnlyDictionary<string, AttachmentData>> Attachments { get; }
        /// <summary>本皮肤全部附件数（region + mesh）。</summary>
        public int AttachmentCount { get; }

        internal SkinData(string name, Dictionary<string, IReadOnlyDictionary<string, AttachmentData>> attachments)
        {
            Name = name;
            Attachments = attachments;
            int count = 0;
            foreach (var kv in attachments) count += kv.Value.Count;
            AttachmentCount = count;
        }

        /// <summary>P1 兼容：仅查 region 附件（mesh 返回 false；请用 <see cref="TryGetAttachmentData"/>）。</summary>
        public bool TryGetAttachment(string slotName, string attachmentKey, out RegionAttachmentData data)
        {
            data = null!;
            if (Attachments.TryGetValue(slotName, out var slotMap)
                && slotMap.TryGetValue(attachmentKey, out AttachmentData? any)
                && any is RegionAttachmentData region)
            {
                data = region;
                return true;
            }
            return false;
        }

        /// <summary>查任意附件（region / mesh）。</summary>
        public bool TryGetAttachmentData(string slotName, string attachmentKey, out AttachmentData data)
        {
            data = null!;
            if (Attachments.TryGetValue(slotName, out var slotMap)
                && slotMap.TryGetValue(attachmentKey, out AttachmentData? any))
            {
                data = any;
                return true;
            }
            return false;
        }
    }

    /// <summary>事件定义（默认参数，来自 .skel 的 events 对象）。事件名 = 目标 [EventCallback] 方法名（Ordinal）。</summary>
    public sealed class EventData
    {
        public string Name { get; }
        public int IntValue { get; }
        public float FloatValue { get; }
        public string StringValue { get; }
        /// <summary>唯一非默认字段对应的参数种类（三者全默认 → None）。</summary>
        public ScriptEventArgumentKind ArgumentKind { get; }
        /// <summary>唯一非默认字段的装箱值（None → null）。</summary>
        public object? Argument { get; }

        internal EventData(string name, int intValue, float floatValue, string stringValue)
        {
            Name = name; IntValue = intValue; FloatValue = floatValue; StringValue = stringValue;
            if (intValue != 0)
            {
                ArgumentKind = ScriptEventArgumentKind.Int;
                Argument = intValue;
            }
            else if (floatValue != 0f)
            {
                ArgumentKind = ScriptEventArgumentKind.Float;
                Argument = floatValue;
            }
            else if (stringValue.Length > 0)
            {
                ArgumentKind = ScriptEventArgumentKind.String;
                Argument = stringValue;
            }
            else
            {
                ArgumentKind = ScriptEventArgumentKind.None;
                Argument = null;
            }
        }

        public override string ToString() => Name;
    }
}
