using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework;
using StoneEngine.Animation;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// .skel v1 严格 JSON 读取器（唯一数据契约：docs/CodeWiki/25-skeletal-format-v1.md）。
    /// 校验顺序：顶层键白名单 → format → version → 结构/类型/必填/值域 → 引用完整性 → P1 能力闸门。
    /// 所有错误抛 <see cref="SkeletonLoadException"/>（Code + File + JSON Path）；不半加载、不静默忽略。
    /// P2 字段/类型（constraints、mesh 等附件、非 default 皮肤、inherit/插槽颜色/deform/drawOrder 时间轴）显式 P2_NOT_SUPPORTED。
    /// </summary>
    public static class SkeletonJsonReader
    {
        public const string ExpectedFormat = "stone-skeleton";
        public const int ExpectedVersion = 1;
        public const int MaxBytes = 16 * 1024 * 1024;
        public const int MaxBones = 512, MaxSlots = 1024, MaxSkins = 256, MaxAttachments = 65535, MaxRegions = 4096;
        public const int MaxMeshVertices = 65535, MaxInfluencesPerVertex = 8;
        public const int MaxConstraints = 512;
        public const int MaxAnimations = 4096, MaxEvents = 4096, MaxKeyframesPerTimeline = 100000, MaxKeyframesPerAnimation = 1000000;

        private static readonly string[] TopLevelAllowed = { "format", "version", "skeleton", "bones", "slots", "skins", "events", "animations", "constraints" };
        private static readonly string[] SkeletonAllowed = { "atlas", "x", "y", "width", "height", "fps", "hash" };
        private static readonly string[] BoneAllowed = { "name", "parent", "length", "x", "y", "rotation", "scaleX", "scaleY", "shearX", "shearY", "inherit", "skin" };
        private static readonly string[] SlotAllowed = { "name", "bone", "attachment", "blend", "color", "dark" };
        private static readonly string[] SkinAllowed = { "name", "attachments" };
        private static readonly string[] RegionAllowed = { "type", "path", "x", "y", "rotation", "scaleX", "scaleY", "width", "height", "color", "sequence" };
        private static readonly string[] EventDefAllowed = { "int", "float", "string" };
        private static readonly string[] AnimationAllowed = { "bones", "slots", "events", "deform", "drawOrder", "drawOrderFolder", "constraints", "physicsReset" };
        private static readonly string[] AnimationP2Keys = System.Array.Empty<string>();
        private static readonly string[] SlotTimelineAllowed = { "attachment", "rgba", "rgb", "alpha", "rgb2", "rgba2" };
        private static readonly string[] SlotTimelineP2Keys = System.Array.Empty<string>();
        private static readonly string[] KeyframeAllowed = { "time", "value", "curve" };
        private static readonly string[] AttachKeyframeAllowed = { "time", "name" };
        private static readonly string[] EventKeyframeAllowed = { "time", "name", "int", "float", "string" };
        private static readonly string[] InheritKeyframeAllowed = { "time", "value" };
        private static readonly string[] DeformEntryAllowed = { "slot", "attachment", "keys" };
        private static readonly string[] DrawOrderKeyframeAllowed = { "time", "offsets" };
        private static readonly string[] DrawOrderOffsetAllowed = { "slot", "offset" };
        private static readonly string[] PointAllowed = { "type", "path", "x", "y", "rotation", "color" };
        private static readonly string[] BoundingBoxAllowed = { "type", "path", "vertices", "color" };
        private static readonly string[] ClippingAllowed = { "type", "path", "endSlot", "vertices", "color" };
        private static readonly string[] BBoxVertexAllowed = { "x", "y" };
        private static readonly string[] PathAllowed = { "type", "path", "closed", "constantSpeed", "vertices", "color" };
        private static readonly string[] LinkedMeshAllowed = { "type", "path", "parentSlot", "parentAttachment", "color", "width", "height" };
        private static readonly string[] PathConstraintAllowed = { "type", "name", "order", "skin", "bones", "target", "positionMode", "spacingMode", "rotateMode", "rotation", "position", "spacing", "rotateMix", "translateMix" };
        private static readonly string[] MeshAllowed = { "type", "path", "uvs", "triangles", "vertices", "weighted", "hull", "width", "height", "color", "sequence" };
        private static readonly string[] VertexAllowed = { "x", "y" };
        private static readonly string[] VertexWeightedAllowed = { "weights" };
        private static readonly string[] WeightItemAllowed = { "bone", "x", "y", "weight" };
        private static readonly string[] IkConstraintAllowed = { "type", "name", "order", "skin", "bones", "target", "mix", "bendPositive", "compress", "stretch", "uniform", "softness", "scaleYMode" };
        private static readonly string[] TransformConstraintAllowed = { "type", "name", "order", "skin", "source", "bones", "rotation", "x", "y", "scaleX", "scaleY", "shearY", "rotateMix", "translateMix", "scaleMix", "shearMix", "mixRotate", "mixX", "mixY", "mixScaleX", "mixScaleY", "mixShearY", "local", "relative", "localSource", "localTarget", "additive", "clamp", "properties" };
        private static readonly string[] PhysicsConstraintAllowed = { "type", "name", "order", "skin", "bone", "x", "y", "rotate", "scaleX", "shearX", "strength", "damping", "inertia", "gravity", "wind", "mass", "mix", "limit" };
    private static readonly string[] SliderConstraintAllowed = { "type", "name", "order", "skin", "animation", "bone", "property", "propertyOffset", "offset", "scale", "local", "loop", "additive", "time", "mix", "max" };

        private static readonly Regex EventNameRegex = new Regex("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant);
        private static readonly Regex ResourceNameRegex = new Regex("^[A-Za-z0-9_][A-Za-z0-9_./-]*$", RegexOptions.CultureInvariant);
        private static readonly HashSet<string> CSharpKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "abstract","as","base","bool","break","byte","case","catch","char","checked","class","const","continue","decimal",
            "default","delegate","do","double","else","enum","event","explicit","extern","false","finally","fixed","float","for",
            "foreach","goto","if","implicit","in","int","interface","internal","is","lock","long","namespace","new","null","object",
            "operator","out","override","params","private","protected","public","readonly","ref","return","sbyte","sealed","short",
            "sizeof","stackalloc","static","string","struct","switch","this","throw","true","try","typeof","uint","ulong","unchecked",
            "unsafe","ushort","using","virtual","void","volatile","while"
        };

        /// <summary>解析 .skel JSON 文本（UTF-8）。</summary>
        public static SkeletonData Parse(string json, string? file = null, string? assetName = null)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            return Parse(Encoding.UTF8.GetBytes(json), file, assetName);
        }

        /// <summary>解析 .skel UTF-8 字节（容忍 BOM；超 16 MiB → LIMIT_EXCEEDED）。</summary>
        public static SkeletonData Parse(byte[] utf8, string? file = null, string? assetName = null)
        {
            if (utf8 == null) throw new ArgumentNullException(nameof(utf8));
            file ??= "<memory>";
            if (utf8.Length > MaxBytes)
                throw new SkeletonLoadException("LIMIT_EXCEEDED", file, "bytes", ".skel 超过 " + MaxBytes + " 字节上限。");
            int offset = (utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF) ? 3 : 0;

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(utf8, offset, utf8.Length - offset), new JsonDocumentOptions
                {
                    AllowTrailingCommas = false,
                    CommentHandling = JsonCommentHandling.Disallow,
                    MaxDepth = 64,
                });
            }
            catch (JsonException ex)
            {
                string where = ex.LineNumber.HasValue ? "line " + (ex.LineNumber.Value + 1) : "line 1";
                throw new SkeletonLoadException("INVALID_JSON", file, where, ex.Message);
            }

            using (doc)
            {
                SkeletonData data = new Reader(file, assetName).Read(doc.RootElement);
                // P4 .skelb 容器 v1：记录源 JSON 字节（去 BOM），作为二进制封装 payload；解析本身未改。
                int payloadLen = utf8.Length - offset;
                var payload = new byte[payloadLen];
                if (payloadLen > 0) Array.Copy(utf8, offset, payload, 0, payloadLen);
                data.SourceUtf8 = payload;
                return data;
            }
        }

        /// <summary>从磁盘读取并解析 .skel。</summary>
        public static SkeletonData ParseFile(string path, string? assetName = null)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path 不能为空", nameof(path));
            return Parse(File.ReadAllBytes(path), path, assetName);
        }

        // ============================================================================================
        private sealed class Reader
        {
            private readonly string _file;
            private readonly string? _assetName;

            private readonly Dictionary<string, int> _boneIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            private readonly Dictionary<string, int> _slotIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            private readonly Dictionary<string, EventData> _events = new Dictionary<string, EventData>(StringComparer.Ordinal);
            private readonly Dictionary<string, ConstraintData> _constraintByName = new Dictionary<string, ConstraintData>(StringComparer.Ordinal);
            private readonly Dictionary<string, int> _constraintIndexByName = new Dictionary<string, int>(StringComparer.Ordinal);
            private readonly List<PendingLinkedMesh> _pendingLinkedMeshes = new List<PendingLinkedMesh>();

            private sealed class PendingLinkedMesh
            {
                public Dictionary<string, AttachmentData> Map = null!;
                public string Key = string.Empty;
                public string AttPath = string.Empty;
                public string ParentSlot = string.Empty;
                public string ParentAttachment = string.Empty;
                public string OwnPath = string.Empty;
                public Color? Color;
                public float? Width;
                public float? Height;
            }

            private sealed class LinkedMeshPlaceholder : AttachmentData
            {
                public PendingLinkedMesh Pending { get; }
                public LinkedMeshPlaceholder(string key, string path, Color color, PendingLinkedMesh pending) : base(key, path, color)
                { Pending = pending; }
            }
            private readonly List<EventData> _eventList = new List<EventData>();
            private SkinData? _defaultSkin;
            private SlotData[] _slotData = Array.Empty<SlotData>();
            // slotName -> 全部皮肤中出现过的附件 key 集合（动画附件时间轴校验用：default 或任一皮肤可解析）
            private readonly Dictionary<string, HashSet<string>> _attachmentNamesBySlot = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

            public Reader(string file, string? assetName)
            {
                _file = file;
                _assetName = assetName;
            }

            private SkeletonLoadException E(string code, string path, string message)
                => new SkeletonLoadException(code, _file, path, message);

            private static string Child(string path, string prop) => path.Length == 0 ? prop : path + "." + prop;

            public SkeletonData Read(JsonElement root)
            {
                if (root.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", "$", "顶层必须是 JSON 对象。");
                CheckDuplicateKeys(root, "");
                CheckAllowed(root, "", TopLevelAllowed);

                // format
                JsonElement fmtEl = Require(root, "format", "");
                string fmt = ReadString(fmtEl, "format");
                if (fmt != ExpectedFormat) throw E("BAD_FORMAT", "format", "format 必须为 \"" + ExpectedFormat + "\"，实际：\"" + fmt + "\"。");

                // version
                JsonElement verEl = Require(root, "version", "");
                if (verEl.ValueKind != JsonValueKind.Number) throw E("TYPE_MISMATCH", "version", "version 必须是整数 1。");
                int version = ReadInt(verEl, "version");
                if (version != ExpectedVersion) throw E("UNSUPPORTED_VERSION", "version", "version 必须为 " + ExpectedVersion + "，实际：" + version + "。");

                // skeleton
                JsonElement skelEl = Require(root, "skeleton", "");
                if (skelEl.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", "skeleton", "skeleton 必须是对象。");
                CheckAllowed(skelEl, "skeleton", SkeletonAllowed);
                string atlasName = ReadString(Require(skelEl, "atlas", "skeleton"), "skeleton.atlas");
                if (atlasName.Length == 0 || !ResourceNameRegex.IsMatch(atlasName))
                    throw E("VALUE_OUT_OF_RANGE", "skeleton.atlas", "skeleton.atlas 必须是合法资源名（Content 相对、去扩展名）：" + atlasName);
                float skelX = OptionalNumber(skelEl, "x", "skeleton", 0f, -1e7, 1e7);
                float skelY = OptionalNumber(skelEl, "y", "skeleton", 0f, -1e7, 1e7);
                float skelW = OptionalNumber(skelEl, "width", "skeleton", 0f, 0, 1e7);
                float skelH = OptionalNumber(skelEl, "height", "skeleton", 0f, 0, 1e7);
                float fps = 30f;
                if (skelEl.TryGetProperty("fps", out JsonElement fpsEl))
                {
                    double f = ReadNumber(fpsEl, "skeleton.fps");
                    if (f <= 0 || f > 240) throw E("VALUE_OUT_OF_RANGE", "skeleton.fps", "fps 值域 (0, 240]，实际：" + f);
                    fps = (float)f;
                }
                string? hash = null;
                if (skelEl.TryGetProperty("hash", out JsonElement hashEl))
                {
                    hash = ReadString(hashEl, "skeleton.hash");
                    if (hash.Length > 128) throw E("VALUE_OUT_OF_RANGE", "skeleton.hash", "hash 长度不得超过 128。");
                }

                // bones
                JsonElement bonesEl = Require(root, "bones", "");
                if (bonesEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", "bones", "bones 必须是数组。");
                int boneCount = bonesEl.GetArrayLength();
                if (boneCount < 1) throw E("VALUE_OUT_OF_RANGE", "bones", "至少需要 1 根骨（bones[0] 为唯一根）。");
                if (boneCount > MaxBones) throw E("LIMIT_EXCEEDED", "bones", "骨数量超过上限 " + MaxBones + "。");
                var bones = new BoneData[boneCount];
                for (int i = 0; i < boneCount; i++)
                {
                    string bp = "bones[" + i + "]";
                    JsonElement b = bonesEl[i];
                    if (b.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", bp, "骨必须是对象。");
                    CheckAllowed(b, bp, BoneAllowed);
                    string name = ReadString(Require(b, "name", bp), bp + ".name");
                    ValidateName(name, bp + ".name", "骨名");
                    if (!_boneIndex.TryAdd(name, i)) throw E("DUPLICATE_NAME", bp + ".name", "骨名重复：" + name);

                    int parentIndex = -1;
                    if (b.TryGetProperty("parent", out JsonElement parentEl))
                    {
                        if (i == 0) throw E("VALUE_OUT_OF_RANGE", bp + ".parent", "根骨 bones[0] 不得有 parent。");
                        string pn = ReadString(parentEl, bp + ".parent");
                        if (!_boneIndex.TryGetValue(pn, out parentIndex) || parentIndex >= i)
                            throw E("REF_NOT_FOUND", bp + ".parent", "parent 必须引用它之前的骨：" + pn);
                    }
                    else if (i > 0)
                    {
                        throw E("MISSING_FIELD", bp + ".parent", "除 bones[0] 外每根骨都必须有 parent（恰有一个根骨）。");
                    }

                    if (b.TryGetProperty("skin", out JsonElement skinFlagEl))
                    {
                        bool sf = ReadBool(skinFlagEl, bp + ".skin");
                        if (sf) throw E("P2_NOT_SUPPORTED", bp + ".skin", "skin 标记属于 P2 皮肤系统（P1 仅 default 皮肤）。");
                    }

                    float length = OptionalNumber(b, "length", bp, 0f, 0, 1e7);
                    float x = OptionalNumber(b, "x", bp, 0f, -1e7, 1e7);
                    float y = OptionalNumber(b, "y", bp, 0f, -1e7, 1e7);
                    float rotation = OptionalAngle(b, "rotation", bp, 0f);
                    float scaleX = OptionalNumber(b, "scaleX", bp, 1f, -1000, 1000);
                    float scaleY = OptionalNumber(b, "scaleY", bp, 1f, -1000, 1000);
                    float shearX = OptionalAngle(b, "shearX", bp, 0f);
                    float shearY = OptionalAngle(b, "shearY", bp, 0f);

                    InheritMode inherit = InheritMode.Normal;
                    if (b.TryGetProperty("inherit", out JsonElement inhEl))
                    {
                        string inh = ReadString(inhEl, bp + ".inherit");
                        switch (inh)
                        {
                            case "normal": inherit = InheritMode.Normal; break;
                            case "onlyTranslation": inherit = InheritMode.OnlyTranslation; break;
                            case "noRotationOrReflection": inherit = InheritMode.NoRotationOrReflection; break;
                            case "noScale": inherit = InheritMode.NoScale; break;
                            case "noScaleOrReflection": inherit = InheritMode.NoScaleOrReflection; break;
                            default: throw E("VALUE_OUT_OF_RANGE", bp + ".inherit", "inherit 枚举非法：" + inh);
                        }
                    }

                    bones[i] = new BoneData(name, i, parentIndex, length, x, y, rotation, scaleX, scaleY, shearX, shearY, inherit);
                }

                // slots
                JsonElement slotsEl = Require(root, "slots", "");
                if (slotsEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", "slots", "slots 必须是数组。");
                int slotCount = slotsEl.GetArrayLength();
                if (slotCount > MaxSlots) throw E("LIMIT_EXCEEDED", "slots", "slot 数量超过上限 " + MaxSlots + "。");
                _slotData = new SlotData[slotCount];
                for (int i = 0; i < slotCount; i++)
                {
                    string sp = "slots[" + i + "]";
                    JsonElement s = slotsEl[i];
                    if (s.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", sp, "slot 必须是对象。");
                    CheckAllowed(s, sp, SlotAllowed);

                    string name = ReadString(Require(s, "name", sp), sp + ".name");
                    ValidateName(name, sp + ".name", "slot 名");
                    if (!_slotIndex.TryAdd(name, i)) throw E("DUPLICATE_NAME", sp + ".name", "slot 名重复：" + name);

                    string boneName = ReadString(Require(s, "bone", sp), sp + ".bone");
                    if (!_boneIndex.TryGetValue(boneName, out int boneIndex)) throw E("REF_NOT_FOUND", sp + ".bone", "slot 引用了不存在的骨：" + boneName);

                    string? attachmentName = null;
                    if (s.TryGetProperty("attachment", out JsonElement attEl))
                    {
                        attachmentName = ReadString(attEl, sp + ".attachment");
                        if (attachmentName.Length == 0) attachmentName = null;
                    }

                    SkeletalBlendMode blend = SkeletalBlendMode.Normal;
                    if (s.TryGetProperty("blend", out JsonElement blendEl))
                    {
                        string bl = ReadString(blendEl, sp + ".blend");
                        blend = bl switch
                        {
                            "normal" => SkeletalBlendMode.Normal,
                            "additive" => SkeletalBlendMode.Additive,
                            "multiply" => SkeletalBlendMode.Multiply,
                            "screen" => SkeletalBlendMode.Screen,
                            _ => throw E("UNSUPPORTED_BLEND", sp + ".blend", "未知 blend 模式（normal/additive/multiply/screen）：" + bl),
                        };
                    }

                    Color color = Color.White;
                    if (s.TryGetProperty("color", out JsonElement colorEl)) color = ReadColor(colorEl, sp + ".color");

                    // P3a：双色染色暗色（可选，默认白=关闭双色；Reader 不再拒绝）。
                    Color darkColor = Color.White;
                    if (s.TryGetProperty("dark", out JsonElement darkEl)) darkColor = ReadColor(darkEl, sp + ".dark");

                    _slotData[i] = new SlotData(name, i, boneIndex, boneName, attachmentName, color, darkColor, blend);
                }

                // skins（P2-A：1..256 个，名称唯一，必须含 default（位置任意）；default 不在第 0 位也合法）
                JsonElement skinsEl = Require(root, "skins", "");
                if (skinsEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", "skins", "skins 必须是数组。");
                int skinCount = skinsEl.GetArrayLength();
                if (skinCount < 1) throw E("MISSING_FIELD", "skins", "skins 至少需要 1 个（必须含 default 皮肤）。");
                if (skinCount > MaxSkins) throw E("LIMIT_EXCEEDED", "skins", "skin 数量超过上限 " + MaxSkins + "。");
                var skinList = new List<SkinData>(skinCount);
                var skinNamesSeen = new HashSet<string>(StringComparer.Ordinal);
                int totalAttachments = 0, totalRegions = 0;
                for (int si = 0; si < skinCount; si++)
                {
                    string skp = "skins[" + si + "]";
                    JsonElement skinEl = skinsEl[si];
                    if (skinEl.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", skp, "skin 必须是对象。");
                    CheckAllowed(skinEl, skp, SkinAllowed);
                    string skinName = ReadString(Require(skinEl, "name", skp), skp + ".name");
                    ValidateName(skinName, skp + ".name", "皮肤名");
                    if (!skinNamesSeen.Add(skinName)) throw E("DUPLICATE_NAME", skp + ".name", "皮肤名重复：" + skinName);
                    JsonElement attsEl = Require(skinEl, "attachments", skp);
                    if (attsEl.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", skp + ".attachments", "attachments 必须是对象。");

                    var skinMap = new Dictionary<string, IReadOnlyDictionary<string, AttachmentData>>(StringComparer.Ordinal);
                    foreach (JsonProperty slotProp in attsEl.EnumerateObject())
                    {
                        string slotName = slotProp.Name;
                        string slotPath = skp + ".attachments." + slotName;
                        if (!_slotIndex.ContainsKey(slotName)) throw E("REF_NOT_FOUND", slotPath, "skin 引用了不存在的 slot：" + slotName);
                        if (slotProp.Value.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", slotPath, "slot 附件表必须是对象。");

                        var map = new Dictionary<string, AttachmentData>(StringComparer.Ordinal);
                        foreach (JsonProperty attProp in slotProp.Value.EnumerateObject())
                        {
                            string attKey = attProp.Name;
                            string attPath = slotPath + "." + attKey;
                            ValidateName(attKey, attPath, "附件名");
                            JsonElement ael = attProp.Value;
                            if (ael.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", attPath, "附件必须是对象。");

                            string type = "region";
                            if (ael.TryGetProperty("type", out JsonElement typeEl))
                                type = ReadString(typeEl, attPath + ".type");

                            AttachmentData data;
                            if (type == "region")
                            {
                                data = ReadRegionAttachment(ael, attKey, attPath);
                                totalAttachments++; totalRegions++;
                                if (totalAttachments > MaxAttachments) throw E("LIMIT_EXCEEDED", attPath, "附件总数超过上限 " + MaxAttachments);
                                if (totalRegions > MaxRegions) throw E("LIMIT_EXCEEDED", attPath, "region 附件数超过上限 " + MaxRegions);
                            }
                            else if (type == "mesh")
                            {
                                data = ReadMeshAttachment(ael, attKey, attPath);
                                totalAttachments++;
                                if (totalAttachments > MaxAttachments) throw E("LIMIT_EXCEEDED", attPath, "附件总数超过上限 " + MaxAttachments);
                            }
                            else if (type == "point")
                            {
                                data = ReadPointAttachment(ael, attKey, attPath);
                                totalAttachments++;
                                if (totalAttachments > MaxAttachments) throw E("LIMIT_EXCEEDED", attPath, "附件总数超过上限 " + MaxAttachments);
                            }
                            else if (type == "boundingbox")
                            {
                                data = ReadBoundingBoxAttachment(ael, attKey, attPath);
                                totalAttachments++;
                                if (totalAttachments > MaxAttachments) throw E("LIMIT_EXCEEDED", attPath, "附件总数超过上限 " + MaxAttachments);
                            }
                            else if (type == "path")
                            {
                                data = ReadPathAttachment(ael, attKey, attPath);
                                totalAttachments++;
                                if (totalAttachments > MaxAttachments) throw E("LIMIT_EXCEEDED", attPath, "附件总数超过上限 " + MaxAttachments);
                            }
                            else if (type == "clipping")
                            {
                                data = ReadClippingAttachment(ael, attKey, attPath);
                                totalAttachments++;
                                if (totalAttachments > MaxAttachments) throw E("LIMIT_EXCEEDED", attPath, "附件总数超过上限 " + MaxAttachments);
                            }
                            else if (type == "linkedmesh")
                            {
                                data = ReadLinkedMeshAttachment(ael, attKey, attPath, slotName, map);
                                totalAttachments++;
                                if (totalAttachments > MaxAttachments) throw E("LIMIT_EXCEEDED", attPath, "附件总数超过上限 " + MaxAttachments);
                            }
                            else
                            {
                                throw E("P2_NOT_SUPPORTED", attPath + ".type", "未知/不支持的附件类型：" + type);
                            }

                            map[attKey] = data;
                            if (!_attachmentNamesBySlot.TryGetValue(slotName, out HashSet<string>? nameSet))
                                _attachmentNamesBySlot[slotName] = nameSet = new HashSet<string>(StringComparer.Ordinal);
                            nameSet.Add(attKey);
                        }
                        skinMap[slotName] = map;
                    }
                    skinList.Add(new SkinData(skinName, skinMap));
                }

                if (!skinNamesSeen.Contains("default")) throw E("MISSING_FIELD", "skins", "P2-A 必须包含名为 default 的皮肤（位置任意）。");
                SkinData? defaultSkinFound = null;
                for (int si = 0; si < skinList.Count; si++) if (skinList[si].Name == "default") defaultSkinFound = skinList[si];
                _defaultSkin = defaultSkinFound!;

                // P3a-2b：LinkedMesh 需在全部皮肤解析后解析（父在 default 皮肤；可为后出现的 default 或链式）。
                ResolvePendingLinkedMeshes();

                // 校验 setup slot.attachment 在 default skin 中存在（P1 规则保留）
                for (int i = 0; i < _slotData.Length; i++)
                {
                    string? att = _slotData[i].AttachmentName;
                    if (att != null && !_defaultSkin.TryGetAttachmentData(_slotData[i].Name, att, out _))
                        throw E("ATTACHMENT_NOT_FOUND", "slots[" + i + "].attachment", "setup 附件在 default 皮肤中不存在：" + _slotData[i].Name + "/" + att);
                }

                // events（可选）
                if (root.TryGetProperty("events", out JsonElement evEl))
                {
                    if (evEl.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", "events", "events 必须是对象。");
                    int ec = 0;
                    foreach (JsonProperty ep in evEl.EnumerateObject())
                    {
                        string evName = ep.Name;
                        string evp = "events." + evName;
                        ValidateEventName(evName, evp);
                        if (ep.Value.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", evp, "事件定义必须是对象。");
                        CheckAllowed(ep.Value, evp, EventDefAllowed);

                        int iv = 0;
                        if (ep.Value.TryGetProperty("int", out JsonElement ivEl)) iv = ReadInt(ivEl, evp + ".int");
                        float fv = 0f;
                        if (ep.Value.TryGetProperty("float", out JsonElement fvEl))
                        {
                            double d = ReadNumber(fvEl, evp + ".float");
                            if (d < -1e6 || d > 1e6) throw E("VALUE_OUT_OF_RANGE", evp + ".float", "事件 float 值域 [-1e6, 1e6]。");
                            fv = (float)d;
                        }
                        string sv = string.Empty;
                        if (ep.Value.TryGetProperty("string", out JsonElement svEl))
                        {
                            sv = ReadString(svEl, evp + ".string");
                            if (sv.Length > 1024) throw E("VALUE_OUT_OF_RANGE", evp + ".string", "事件 string 长度不得超过 1024。");
                            if (sv.IndexOf('\0') >= 0) throw E("VALUE_OUT_OF_RANGE", evp + ".string", "事件 string 不得包含 NUL。");
                        }
                        int nonDefault = (iv != 0 ? 1 : 0) + (fv != 0f ? 1 : 0) + (sv.Length > 0 ? 1 : 0);
                        if (nonDefault > 1) throw E("EVENT_PAYLOAD_AMBIGUOUS", evp, "int/float/string 至多一个非默认值（当前 " + nonDefault + " 个）。");

                        var ed = new EventData(evName, iv, fv, sv);
                        _events[evName] = ed;
                        _eventList.Add(ed);
                        ec++;
                        if (ec > MaxEvents) throw E("LIMIT_EXCEEDED", "events", "事件数超过上限 " + MaxEvents);
                    }
                }

                // constraints（可选；必须在 animations 之前解析，动画的 constraints 时间轴按名解析）
                ConstraintData[] constraints = Array.Empty<ConstraintData>();
                if (root.TryGetProperty("constraints", out JsonElement constraintsRootEl))
                    constraints = ReadConstraints(constraintsRootEl, bones);

                // animations（可选）
                var animations = new List<AnimationData>();
                if (root.TryGetProperty("animations", out JsonElement animsEl))
                {
                    if (animsEl.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", "animations", "animations 必须是对象。");
                    foreach (JsonProperty ap in animsEl.EnumerateObject())
                    {
                        string animName = ap.Name;
                        string path = "animations." + animName;
                        ValidateName(animName, path, "动画名");
                        animations.Add(ReadAnimation(animName, path, ap.Value));
                        if (animations.Count > MaxAnimations) throw E("LIMIT_EXCEEDED", "animations", "动画数超过上限 " + MaxAnimations);
                    }
                }

                string dataName = _assetName;
                if (string.IsNullOrWhiteSpace(dataName))
                {
                    try { dataName = Path.GetFileNameWithoutExtension(_file); } catch { dataName = null; }
                    if (string.IsNullOrWhiteSpace(dataName) || dataName == "<memory>") dataName = "skeleton";
                }

                return new SkeletonData(dataName!, atlasName, skelX, skelY, skelW, skelH, fps, hash,
                    bones, _slotData, skinList.ToArray(), _eventList.ToArray(), animations.ToArray(), constraints);
            }

            // ========================================================================================
            // ========================================================================================
            //  附件（region / mesh，P2-A）
            // ========================================================================================
            // ========================================================================================
            //  constraints（P2-B：ik / transform）
            // ========================================================================================
            private ConstraintData[] ReadConstraints(JsonElement arr, BoneData[] bones)
            {
                if (arr.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", "constraints", "constraints 必须是数组。");
                int count = arr.GetArrayLength();
                if (count > MaxConstraints) throw E("LIMIT_EXCEEDED", "constraints", "约束数超过上限 " + MaxConstraints + "。");
                if (count == 0) return Array.Empty<ConstraintData>();
                var result = new ConstraintData[count];
                var names = new HashSet<string>(StringComparer.Ordinal);

                for (int i = 0; i < count; i++)
                {
                    string cp = "constraints[" + i + "]";
                    JsonElement ce = arr[i];
                    if (ce.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", cp, "约束必须是对象。");

                    string type = ReadString(Require(ce, "type", cp), cp + ".type");
                    if (type != "ik" && type != "transform" && type != "path" && type != "physics" && type != "slider")
                        throw E("P2_NOT_SUPPORTED", cp + ".type", "约束类型 " + type + " 未知/不支持（支持 ik / transform / path / physics / slider）。");

                    bool isIk = type == "ik";
                    bool isPath = type == "path";
                    bool isPhysics = type == "physics";
                    bool isSlider = type == "slider";
                    CheckAllowed(ce, cp, isIk ? IkConstraintAllowed : (isPath ? PathConstraintAllowed : (isPhysics ? PhysicsConstraintAllowed : (isSlider ? SliderConstraintAllowed : TransformConstraintAllowed))));

                    string name = ReadString(Require(ce, "name", cp), cp + ".name");
                    ValidateName(name, cp + ".name", "约束名");
                    if (!names.Add(name)) throw E("DUPLICATE_NAME", cp + ".name", "约束名重复：" + name);

                    int order = 0;
                    if (ce.TryGetProperty("order", out JsonElement orderEl))
                    {
                        order = ReadInt(orderEl, cp + ".order");
                        if (order < -1000000 || order > 1000000) throw E("VALUE_OUT_OF_RANGE", cp + ".order", "order 值域 [-1000000, 1000000]：" + order);
                    }

                    if (ce.TryGetProperty("skin", out JsonElement skinEl))
                    {
                        if (ReadBool(skinEl, cp + ".skin")) throw E("P2_NOT_SUPPORTED", cp + ".skin", "约束 skin:true 属 P2/P3，P2-B 只支持 skin:false（可省略）。");
                    }

                    if (isIk)
                    {
                        JsonElement bonesEl = Require(ce, "bones", cp);
                        if (bonesEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", cp + ".bones", "ik.bones 必须是骨名数组。");
                        int bc = bonesEl.GetArrayLength();
                        if (bc < 1 || bc > 2) throw E("VALUE_OUT_OF_RANGE", cp + ".bones", "ik.bones 长度必须为 1..2：" + bc);
                        var bIdx = new int[bc];
                        var bNames = new string[bc];
                        for (int j = 0; j < bc; j++)
                        {
                            string bp = cp + ".bones[" + j + "]";
                            string bn = ReadString(bonesEl[j], bp);
                            if (!_boneIndex.TryGetValue(bn, out int bi)) throw E("REF_NOT_FOUND", bp, "IK 引用了不存在的骨：" + bn);
                            bIdx[j] = bi; bNames[j] = bn;
                        }
                        if (bc == 2 && bones[bIdx[1]].ParentIndex != bIdx[0])
                            throw E("VALUE_OUT_OF_RANGE", cp + ".bones[1]", "2 骨 IK 的第二根骨必须是第一根骨的直接子骨：" + bNames[1] + " 不是 " + bNames[0] + " 的直接子骨。");

                        string targetName = ReadString(Require(ce, "target", cp), cp + ".target");
                        if (!_boneIndex.TryGetValue(targetName, out int targetIdx)) throw E("REF_NOT_FOUND", cp + ".target", "IK 目标骨不存在：" + targetName);

                        float mix = OptionalNumber(ce, "mix", cp, 1f, 0, 1);
                        float softness = OptionalNumber(ce, "softness", cp, 0f, 0, 1e6);
                        bool bendPositive = OptionalBool(ce, "bendPositive", cp, true);
                        bool compress = OptionalBool(ce, "compress", cp, false);
                        bool stretch = OptionalBool(ce, "stretch", cp, false);
                        bool uniform = OptionalBool(ce, "uniform", cp, false);
                        IkScaleYMode scaleYMode = IkScaleYMode.None;
                        if (ce.TryGetProperty("scaleYMode", out JsonElement smEl))
                        {
                            if (smEl.ValueKind == JsonValueKind.String)
                            {
                                scaleYMode = ReadString(smEl, cp + ".scaleYMode").ToLowerInvariant() switch
                                {
                                    "none" => IkScaleYMode.None,
                                    "uniform" => IkScaleYMode.Uniform,
                                    "volume" => IkScaleYMode.Volume,
                                    _ => throw E("VALUE_OUT_OF_RANGE", cp + ".scaleYMode", "scaleYMode 只接受 none/uniform/volume 或 0/1/2。"),
                                };
                            }
                            else
                            {
                                double smd = ReadNumber(smEl, cp + ".scaleYMode");
                                if (smd != 0d && smd != 1d && smd != 2d) throw E("VALUE_OUT_OF_RANGE", cp + ".scaleYMode", "scaleYMode 只接受 0/1/2：" + smd);
                                scaleYMode = (IkScaleYMode)(int)smd;
                            }
                        }
                        if (scaleYMode == IkScaleYMode.None && uniform) scaleYMode = IkScaleYMode.Uniform;
                        result[i] = new IkConstraintData(name, order, i, bIdx, bNames, targetIdx, targetName, mix, bendPositive, compress, stretch, uniform, softness, scaleYMode);
                    }
                    else if (isPath)
                    {
                        JsonElement bonesEl = Require(ce, "bones", cp);
                        if (bonesEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", cp + ".bones", "path.bones 必须是骨名数组。");
                        int bc = bonesEl.GetArrayLength();
                        if (bc < 1) throw E("VALUE_OUT_OF_RANGE", cp + ".bones", "path.bones 至少需要 1 个骨。");
                        if (bc > MaxConstraints) throw E("LIMIT_EXCEEDED", cp + ".bones", "path.bones 超过上限 " + MaxConstraints + "。");
                        var bIdx = new int[bc];
                        var bNames = new string[bc];
                        var seen = new HashSet<int>();
                        for (int j = 0; j < bc; j++)
                        {
                            string bp = cp + ".bones[" + j + "]";
                            string bn = ReadString(bonesEl[j], bp);
                            if (!_boneIndex.TryGetValue(bn, out int bi)) throw E("REF_NOT_FOUND", bp, "Path 目标骨不存在：" + bn);
                            if (!seen.Add(bi)) throw E("VALUE_OUT_OF_RANGE", bp, "path.bones 不得重复：" + bn);
                            bIdx[j] = bi; bNames[j] = bn;
                        }

                        string targetName = ReadString(Require(ce, "target", cp), cp + ".target");
                        if (!_slotIndex.TryGetValue(targetName, out int targetSlotIdx)) throw E("REF_NOT_FOUND", cp + ".target", "Path 目标 slot 不存在：" + targetName);
                        string? setupAtt = _slotData[targetSlotIdx].AttachmentName;
                        if (string.IsNullOrEmpty(setupAtt))
                            throw E("TYPE_MISMATCH", cp + ".target", "Path 目标 slot 的 setup 附件必须为 path 附件（当前无 setup 附件）。");
                        if (!_defaultSkin!.TryGetAttachmentData(targetName, setupAtt!, out AttachmentData? tatt))
                            throw E("REF_NOT_FOUND", cp + ".target", "Path 目标 slot 的 setup 附件在 default 皮肤中不存在：" + targetName + "/" + setupAtt);
                        if (tatt is not PathAttachmentData)
                            throw E("TYPE_MISMATCH", cp + ".target", "Path 目标 slot 的 setup 附件必须是 path 附件：" + targetName + "/" + setupAtt);

                        PathPositionMode pm = PathPositionMode.Percent;
                        if (ce.TryGetProperty("positionMode", out JsonElement pmEl))
                        {
                            string v = ReadString(pmEl, cp + ".positionMode");
                            switch (v)
                            {
                                case "fixed": pm = PathPositionMode.Fixed; break;
                                case "percent": pm = PathPositionMode.Percent; break;
                                default: throw E("VALUE_OUT_OF_RANGE", cp + ".positionMode", "positionMode 只允许 fixed/percent：" + v);
                            }
                        }
                        PathSpacingMode sm = PathSpacingMode.Length;
                        if (ce.TryGetProperty("spacingMode", out JsonElement smEl))
                        {
                            string v = ReadString(smEl, cp + ".spacingMode");
                            switch (v)
                            {
                                case "length": sm = PathSpacingMode.Length; break;
                                case "fixed": sm = PathSpacingMode.Fixed; break;
                                case "percent": sm = PathSpacingMode.Percent; break;
                                case "proportional": sm = PathSpacingMode.Proportional; break;
                                default: throw E("VALUE_OUT_OF_RANGE", cp + ".spacingMode", "spacingMode 只允许 length/fixed/percent/proportional：" + v);
                            }
                        }
                        PathRotateMode rm = PathRotateMode.Tangent;
                        if (ce.TryGetProperty("rotateMode", out JsonElement rmEl))
                        {
                            string v = ReadString(rmEl, cp + ".rotateMode");
                            switch (v)
                            {
                                case "tangent": rm = PathRotateMode.Tangent; break;
                                case "chain": rm = PathRotateMode.Chain; break;
                                case "chainScale": rm = PathRotateMode.ChainScale; break;
                                default: throw E("VALUE_OUT_OF_RANGE", cp + ".rotateMode", "rotateMode 只允许 tangent/chain/chainScale：" + v);
                            }
                        }
                        float pRotation = OptionalAngle(ce, "rotation", cp, 0f);
                        float pPosition = OptionalNumber(ce, "position", cp, 0f, -1e7, 1e7);
                        float pSpacing = OptionalNumber(ce, "spacing", cp, 0f, -1e7, 1e7);
                        float pRotateMix = OptionalNumber(ce, "rotateMix", cp, 1f, 0, 1);
                        float pTranslateMix = OptionalNumber(ce, "translateMix", cp, 1f, 0, 1);
                        result[i] = new PathConstraintData(name, order, i, bIdx, bNames, targetSlotIdx, targetName, pm, sm, rm,
                            pRotation, pPosition, pSpacing, pRotateMix, pTranslateMix);
                    }
                    else if (isPhysics)
                    {
                        string bName = ReadString(Require(ce, "bone", cp), cp + ".bone");
                        if (!_boneIndex.TryGetValue(bName, out int bIdx)) throw E("REF_NOT_FOUND", cp + ".bone", "Physics 目标骨不存在：" + bName);
                        bool cX = OptionalBool(ce, "x", cp, false);
                        bool cY = OptionalBool(ce, "y", cp, false);
                        bool cRot = OptionalBool(ce, "rotate", cp, false);
                        bool cScaleX = OptionalBool(ce, "scaleX", cp, false);
                        bool cShearX = OptionalBool(ce, "shearX", cp, false);
                        if (!(cX || cY || cRot || cScaleX || cShearX))
                            throw E("VALUE_OUT_OF_RANGE", cp, "physics 约束至少启用 x/y/rotate/scaleX/shearX 之一。");
                        float strength = OptionalNumber(ce, "strength", cp, 100f, 0d, 1e6);
                        float damping = OptionalNumber(ce, "damping", cp, 10f, 0d, 1e6);
                        float inertia = OptionalNumber(ce, "inertia", cp, 0f, 0d, 1000d);
                        float mass = OptionalNumber(ce, "mass", cp, 1f, 1e-4, 1e4);
                        float mix = OptionalNumber(ce, "mix", cp, 1f, 0d, 1d);
                        float limit = OptionalNumber(ce, "limit", cp, 1e6f, 0d, 1e6);
                        OptionalVector2(ce, "gravity", cp, 0f, 0f, -1e5, 1e5, out float gx, out float gy);
                        OptionalVector2(ce, "wind", cp, 0f, 0f, -1e5, 1e5, out float wx, out float wy);
                        result[i] = new PhysicsConstraintData(name, order, i, bIdx, bName,
                            cX, cY, cRot, cScaleX, cShearX, strength, damping, inertia, mass, mix, limit, gx, gy, wx, wy);
                    }
                    else if (!isSlider)
                    {
                        string srcName = ReadString(Require(ce, "source", cp), cp + ".source");
                        if (!_boneIndex.TryGetValue(srcName, out int sourceIdx)) throw E("REF_NOT_FOUND", cp + ".source", "Transform 源骨不存在：" + srcName);

                        JsonElement bonesEl = Require(ce, "bones", cp);
                        if (bonesEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", cp + ".bones", "transform.bones 必须是骨名数组。");
                        int bc = bonesEl.GetArrayLength();
                        if (bc < 1) throw E("VALUE_OUT_OF_RANGE", cp + ".bones", "transform.bones 至少需要 1 个骨。");
                        if (bc > MaxConstraints) throw E("LIMIT_EXCEEDED", cp + ".bones", "transform.bones 超过上限 " + MaxConstraints + "。");
                        var bIdx = new int[bc];
                        var bNames = new string[bc];
                        var seen = new HashSet<int>();
                        for (int j = 0; j < bc; j++)
                        {
                            string bp = cp + ".bones[" + j + "]";
                            string bn = ReadString(bonesEl[j], bp);
                            if (!_boneIndex.TryGetValue(bn, out int bi)) throw E("REF_NOT_FOUND", bp, "Transform 目标骨不存在：" + bn);
                            if (!seen.Add(bi)) throw E("VALUE_OUT_OF_RANGE", bp, "transform.bones 不得重复：" + bn);
                            bIdx[j] = bi; bNames[j] = bn;
                        }

                        float rotation = OptionalAngle(ce, "rotation", cp, 0f);
                        float x = OptionalNumber(ce, "x", cp, 0f, -1e7, 1e7);
                        float y = OptionalNumber(ce, "y", cp, 0f, -1e7, 1e7);
                        float scaleX = OptionalNumber(ce, "scaleX", cp, 0f, -1000, 1000);
                        float scaleY = OptionalNumber(ce, "scaleY", cp, 0f, -1000, 1000);
                        float shearY = OptionalAngle(ce, "shearY", cp, 0f);
                        float rotateMix = OptionalNumber(ce, "rotateMix", cp, 1f, 0, 1);
                        float translateMix = OptionalNumber(ce, "translateMix", cp, 1f, 0, 1);
                        float scaleMix = OptionalNumber(ce, "scaleMix", cp, 1f, 0, 1);
                        float shearMix = OptionalNumber(ce, "shearMix", cp, 1f, 0, 1);
                        // Spine 4.x 官方六 mix（可负，[-1,1]）；缺省按旧 4 mix / 同轴值回退。
                        float mixRotate = OptionalNumber(ce, "mixRotate", cp, rotateMix, -1, 1);
                        float mixX = OptionalNumber(ce, "mixX", cp, translateMix, -1, 1);
                        float mixY = OptionalNumber(ce, "mixY", cp, mixX, -1, 1);
                        float mixScaleX = OptionalNumber(ce, "mixScaleX", cp, scaleMix, -1, 1);
                        float mixScaleY = OptionalNumber(ce, "mixScaleY", cp, mixScaleX, -1, 1);
                        float mixShearY = OptionalNumber(ce, "mixShearY", cp, shearMix, -1, 1);
                        bool local = OptionalBool(ce, "local", cp, false);
                        bool relative = OptionalBool(ce, "relative", cp, false);
                        bool localSource = OptionalBool(ce, "localSource", cp, local);
                        bool localTarget = OptionalBool(ce, "localTarget", cp, local);
                        bool additive = OptionalBool(ce, "additive", cp, relative);
                        bool clamp = OptionalBool(ce, "clamp", cp, false);
                        List<TransformFromProperty>? fromProps = null;
                        if (ce.TryGetProperty("properties", out JsonElement propsEl))
                        {
                            if (propsEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", cp + ".properties", "transform.properties 必须是数组。");
                            fromProps = new List<TransformFromProperty>();
                            int fi = 0;
                            foreach (JsonElement fpEl in propsEl.EnumerateArray())
                            {
                                string fpp = cp + ".properties[" + fi + "]";
                                if (fpEl.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", fpp, "From 属性必须是对象。");
                                int fromType = ReadInt(Require(fpEl, "from", fpp), fpp + ".from");
                                if (fromType < 0 || fromType > 5) throw E("VALUE_OUT_OF_RANGE", fpp + ".from", "From 属性类型必须在 0..5：" + fromType);
                                float fromOffset = (float)ReadNumber(Require(fpEl, "offset", fpp), fpp + ".offset");
                                JsonElement toEl = Require(fpEl, "to", fpp);
                                if (toEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", fpp + ".to", "To 必须是数组。");
                                var toList = new List<TransformToProperty>(); int ti = 0;
                                foreach (JsonElement tpEl in toEl.EnumerateArray())
                                {
                                    string tpp = fpp + ".to[" + ti + "]";
                                    if (tpEl.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", tpp, "To 属性必须是对象。");
                                    int toType = ReadInt(Require(tpEl, "to", tpp), tpp + ".to");
                                    if (toType < 0 || toType > 5) throw E("VALUE_OUT_OF_RANGE", tpp + ".to", "To 属性类型必须在 0..5：" + toType);
                                    float toOffset = (float)ReadNumber(Require(tpEl, "offset", tpp), tpp + ".offset");
                                    float toMax = OptionalNumber(tpEl, "max", tpp, toOffset, -1e7f, 1e7f);
                                    float toScale = OptionalNumber(tpEl, "scale", tpp, 1f, -1000f, 1000f);
                                    toList.Add(new TransformToProperty(toType, toOffset, toMax, toScale)); ti++;
                                }
                                fromProps.Add(new TransformFromProperty(fromType, fromOffset, toList.ToArray())); fi++;
                            }
                        }
                        result[i] = new TransformConstraintData(name, order, i, sourceIdx, srcName, bIdx, bNames,
                            rotation, x, y, scaleX, scaleY, shearY, mixRotate, mixX, mixScaleX, mixShearY, local, relative,
                            mixX, mixY, mixScaleX, mixScaleY, fromProps, localSource, localTarget, additive, clamp);
                    }
                    else if (isSlider)
                    {
                        string animationName = ReadString(Require(ce, "animation", cp), cp + ".animation");
                        float sTime = OptionalNumber(ce, "time", cp, 0f, -1e7f, 1e7f);
                        float sMix = OptionalNumber(ce, "mix", cp, 1f, 0f, 1f);
                        float sMax = OptionalNumber(ce, "max", cp, 0f, -1e7f, 1e7f);
                        bool sLoop = OptionalBool(ce, "loop", cp, false);
                        bool sAdditive = OptionalBool(ce, "additive", cp, false);
                        bool sLocal = OptionalBool(ce, "local", cp, false);
                        bool hasProp = false; int prop = -1; int bIdx = -1; string bName = ""; float propOff = 0f, sOff = 0f, sScale = 1f;
                        if (ce.TryGetProperty("property", out JsonElement propEl))
                        {
                            hasProp = true;
                            prop = ReadInt(propEl, cp + ".property");
                            if (prop < 0 || prop > 5) throw E("VALUE_OUT_OF_RANGE", cp + ".property", "Slider property 必须在 0..5：" + prop);
                            bName = ReadString(Require(ce, "bone", cp), cp + ".bone");
                            if (!_boneIndex.TryGetValue(bName, out bIdx)) throw E("REF_NOT_FOUND", cp + ".bone", "Slider 驱动骨不存在：" + bName);
                            propOff = OptionalNumber(ce, "propertyOffset", cp, 0f, -1e7f, 1e7f);
                            sOff = OptionalNumber(ce, "offset", cp, 0f, -1e7f, 1e7f);
                            sScale = OptionalNumber(ce, "scale", cp, 1f, -1e7f, 1e7f);
                        }
                        result[i] = new SliderConstraintData(name, order, i, animationName, sLoop, sAdditive, sTime, sMix, sMax, hasProp, sLocal, bIdx, bName, prop, propOff, sOff, sScale);
                    }
                }
                for (int i = 0; i < result.Length; i++)
                {
                    if (result[i] == null) continue;
                    _constraintByName[result[i].Name] = result[i];
                    _constraintIndexByName[result[i].Name] = i;
                }
                return result;
            }

            private SequenceData? ReadSequenceData(JsonElement ael, string attPath)
            {
                if (!ael.TryGetProperty("sequence", out JsonElement sEl) || sEl.ValueKind == JsonValueKind.Null) return null;
                if (sEl.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", attPath + ".sequence", "sequence 必须是对象。");
                int sc = OptionalNumberInt(sEl, "count", attPath + ".sequence", 1);
                int ss = OptionalNumberInt(sEl, "start", attPath + ".sequence", 0);
                int sd = OptionalNumberInt(sEl, "digits", attPath + ".sequence", 0);
                int si = OptionalNumberInt(sEl, "setupIndex", attPath + ".sequence", 0);
                if (sc < 1 || sc > 100000) throw E("VALUE_OUT_OF_RANGE", attPath + ".sequence.count", "sequence.count 必须在 1..100000：" + sc);
                if (sd < 0 || sd > 9) throw E("VALUE_OUT_OF_RANGE", attPath + ".sequence.digits", "sequence.digits 必须在 0..9：" + sd);
                if (si < 0 || si >= sc) throw E("VALUE_OUT_OF_RANGE", attPath + ".sequence.setupIndex", "setupIndex 必须在 0..count-1：" + si);
                return new SequenceData(sc, ss, sd, si);
            }

            private static int OptionalNumberInt(JsonElement obj, string prop, string basePath, int def)
            {
                if (!obj.TryGetProperty(prop, out JsonElement e) || e.ValueKind == JsonValueKind.Null) return def;
                if (e.ValueKind != JsonValueKind.Number || !e.TryGetInt32(out int v)) throw new FormatException(basePath + "." + prop + " 必须是整数。");
                return v;
            }

            private bool OptionalBool(JsonElement obj, string prop, string basePath, bool def)
            {
                if (!obj.TryGetProperty(prop, out JsonElement e)) return def;
                return ReadBool(e, Child(basePath, prop));
            }

            /// <summary>P3a-2b LinkedMesh：解析为占位符，全部皮肤解析后由 ResolvePendingLinkedMeshes 克隆父 mesh 几何/权重/UV/三角形。</summary>
            private AttachmentData ReadLinkedMeshAttachment(JsonElement ael, string attKey, string attPath, string slotName, Dictionary<string, AttachmentData> map)
            {
                CheckAllowed(ael, attPath, LinkedMeshAllowed);
                string parentSlot = slotName;
                if (ael.TryGetProperty("parentSlot", out JsonElement pse))
                {
                    parentSlot = ReadString(pse, attPath + ".parentSlot");
                    if (!_slotIndex.ContainsKey(parentSlot)) throw E("REF_NOT_FOUND", attPath + ".parentSlot", "LinkedMesh parentSlot 不存在：" + parentSlot);
                }
                string parentAttachment = ReadString(Require(ael, "parentAttachment", attPath), attPath + ".parentAttachment");
                string ownPath = attKey;
                if (ael.TryGetProperty("path", out JsonElement pe))
                {
                    ownPath = ReadString(pe, attPath + ".path");
                    if (ownPath.Length == 0) ownPath = attKey;
                }
                Color? color = null;
                if (ael.TryGetProperty("color", out JsonElement ce)) color = ReadColor(ce, attPath + ".color");
                float? width = null, height = null;
                if (ael.TryGetProperty("width", out JsonElement we))
                {
                    double v = ReadNumber(we, attPath + ".width");
                    if (v < 0d || v > 1e7) throw E("VALUE_OUT_OF_RANGE", attPath + ".width", "width 值域 [0,1e7]：" + v);
                    width = (float)v;
                }
                if (ael.TryGetProperty("height", out JsonElement he))
                {
                    double v = ReadNumber(he, attPath + ".height");
                    if (v < 0d || v > 1e7) throw E("VALUE_OUT_OF_RANGE", attPath + ".height", "height 值域 [0,1e7]：" + v);
                    height = (float)v;
                }
                var pending = new PendingLinkedMesh
                {
                    Map = map, Key = attKey, AttPath = attPath, ParentSlot = parentSlot, ParentAttachment = parentAttachment,
                    OwnPath = ownPath, Color = color, Width = width, Height = height,
                };
                _pendingLinkedMeshes.Add(pending);
                return new LinkedMeshPlaceholder(attKey, ownPath, color ?? Color.White, pending);
            }

            private void ResolvePendingLinkedMeshes()
            {
                if (_pendingLinkedMeshes.Count == 0) return;
                for (int i = 0; i < _pendingLinkedMeshes.Count; i++)
                {
                    PendingLinkedMesh p = _pendingLinkedMeshes[i];
                    MeshAttachmentData parent = ResolveLinkedParent(p, new HashSet<string>(StringComparer.Ordinal));
                    p.Map[p.Key] = parent.CloneAsLinked(p.Key, p.OwnPath, p.Width, p.Height, p.Color);
                }
            }

            private MeshAttachmentData ResolveLinkedParent(PendingLinkedMesh p, HashSet<string> visiting)
            {
                string visitKey = p.ParentSlot + "\u0001" + p.ParentAttachment;
                if (!visiting.Add(visitKey)) throw E("VALUE_OUT_OF_RANGE", p.AttPath + ".parentAttachment", "LinkedMesh 循环引用（或过深）：" + p.ParentSlot + "/" + p.ParentAttachment);
                try
                {
                    if (_defaultSkin == null || !_defaultSkin.TryGetAttachmentData(p.ParentSlot, p.ParentAttachment, out AttachmentData parent))
                        throw E("REF_NOT_FOUND", p.AttPath + ".parentAttachment", "LinkedMesh 父附件在 default 皮肤中不存在：" + p.ParentSlot + "/" + p.ParentAttachment);
                    if (parent is MeshAttachmentData mesh) return mesh;
                    if (parent is LinkedMeshPlaceholder lp) return ResolveLinkedParent(lp.Pending, visiting);
                    throw E("TYPE_MISMATCH", p.AttPath + ".parentAttachment", "LinkedMesh 父附件必须是 mesh 或 linkedmesh：" + p.ParentSlot + "/" + p.ParentAttachment);
                }
                finally { visiting.Remove(visitKey); }
            }

            private PathAttachmentData ReadPathAttachment(JsonElement ael, string attKey, string attPath)
            {
                CheckAllowed(ael, attPath, PathAllowed);
                string path = attKey;
                if (ael.TryGetProperty("path", out JsonElement pathEl))
                {
                    path = ReadString(pathEl, attPath + ".path");
                    ValidateName(path, attPath + ".path", "path path");
                }
                bool closed = OptionalBool(ael, "closed", attPath, false);
                bool constantSpeed = OptionalBool(ael, "constantSpeed", attPath, false);
                JsonElement vertsEl = Require(ael, "vertices", attPath);
                if (vertsEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", attPath + ".vertices", "path.vertices 必须是 {x,y} 对象数组。");
                int vc = vertsEl.GetArrayLength();
                if (vc > 65535) throw E("LIMIT_EXCEEDED", attPath + ".vertices", "path.vertices 超过上限 65535：" + vc);
                if (vc < 4 || (vc - 1) % 3 != 0) throw E("VALUE_OUT_OF_RANGE", attPath + ".vertices", "path.vertices 长度必须 = 3N+1（N≥1，至少 4 点）：" + vc);
                int segs = (vc - 1) / 3;
                if (closed && segs < 2) throw E("VALUE_OUT_OF_RANGE", attPath + ".vertices", "closed path 至少需要 N≥2 段（7 点）：" + vc);
                var verts = new Vector2[vc];
                for (int i = 0; i < vc; i++)
                {
                    string vp = attPath + ".vertices[" + i + "]";
                    JsonElement ve = vertsEl[i];
                    if (ve.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", vp, "path 顶点必须是 {x,y} 对象。");
                    CheckAllowed(ve, vp, BBoxVertexAllowed);
                    if (!ve.TryGetProperty("x", out JsonElement vxEl)) throw E("MISSING_FIELD", vp + ".x", "path 顶点缺 x。");
                    if (!ve.TryGetProperty("y", out JsonElement vyEl)) throw E("MISSING_FIELD", vp + ".y", "path 顶点缺 y。");
                    double vx = ReadNumber(vxEl, vp + ".x");
                    double vy = ReadNumber(vyEl, vp + ".y");
                    if (vx < -1e7 || vx > 1e7) throw E("VALUE_OUT_OF_RANGE", vp + ".x", "path 顶点 x 值域 [-1e7,1e7]：" + vx);
                    if (vy < -1e7 || vy > 1e7) throw E("VALUE_OUT_OF_RANGE", vp + ".y", "path 顶点 y 值域 [-1e7,1e7]：" + vy);
                    verts[i] = new Vector2((float)vx, (float)vy);
                }
                if (closed)
                {
                    Vector2 a0 = verts[0], a1 = verts[vc - 1];
                    if (MathF.Abs(a0.X - a1.X) > 1e-4f || MathF.Abs(a0.Y - a1.Y) > 1e-4f)
                        throw E("VALUE_OUT_OF_RANGE", attPath + ".vertices[" + (vc - 1) + "]", "closed path 末点必须等于首点（容差 1e-4）。");
                }
                Color color = Color.White;
                if (ael.TryGetProperty("color", out JsonElement cEl)) color = ReadColor(cEl, attPath + ".color");
                return new PathAttachmentData(attKey, path, verts, closed, constantSpeed, color);
            }

            private PointAttachmentData ReadPointAttachment(JsonElement ael, string attKey, string attPath)
            {
                CheckAllowed(ael, attPath, PointAllowed);
                string path = attKey;
                if (ael.TryGetProperty("path", out JsonElement pathEl))
                {
                    path = ReadString(pathEl, attPath + ".path");
                    ValidateName(path, attPath + ".path", "point path");
                }
                float x = OptionalNumber(ael, "x", attPath, 0f, -1e7, 1e7);
                float y = OptionalNumber(ael, "y", attPath, 0f, -1e7, 1e7);
                float rotation = OptionalAngle(ael, "rotation", attPath, 0f);
                Color color = Color.White;
                if (ael.TryGetProperty("color", out JsonElement cEl)) color = ReadColor(cEl, attPath + ".color");
                return new PointAttachmentData(attKey, path, x, y, rotation, color);
            }

            private ClippingAttachmentData ReadClippingAttachment(JsonElement ael, string attKey, string attPath)
            {
                CheckAllowed(ael, attPath, ClippingAllowed);
                string path = attKey;
                if (ael.TryGetProperty("path", out JsonElement pathEl))
                {
                    path = ReadString(pathEl, attPath + ".path");
                    ValidateName(path, attPath + ".path", "clipping path");
                }
                string? endSlot = null;
                if (ael.TryGetProperty("endSlot", out JsonElement endEl))
                {
                    endSlot = ReadString(endEl, attPath + ".endSlot");
                    if (!_slotIndex.ContainsKey(endSlot))
                        throw E("REF_NOT_FOUND", attPath + ".endSlot", "clipping.endSlot 引用了不存在的 slot：" + endSlot);
                }
                JsonElement vertsEl = Require(ael, "vertices", attPath);
                if (vertsEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", attPath + ".vertices", "clipping.vertices 必须是对象数组。");
                int vc = vertsEl.GetArrayLength();
                if (vc < 3) throw E("VALUE_OUT_OF_RANGE", attPath + ".vertices", "clipping.vertices 至少需要 3 个点：" + vc);
                if (vc > 65535) throw E("LIMIT_EXCEEDED", attPath + ".vertices", "clipping.vertices 超过上限 65535：" + vc);
                var verts = new Vector2[vc];
                for (int i = 0; i < vc; i++)
                {
                    string vp = attPath + ".vertices[" + i + "]";
                    JsonElement ve = vertsEl[i];
                    if (ve.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", vp, "clipping 顶点必须是 {x,y} 对象。");
                    CheckAllowed(ve, vp, BBoxVertexAllowed);
                    if (!ve.TryGetProperty("x", out JsonElement vxEl)) throw E("MISSING_FIELD", vp + ".x", "clipping 顶点缺 x。");
                    if (!ve.TryGetProperty("y", out JsonElement vyEl)) throw E("MISSING_FIELD", vp + ".y", "clipping 顶点缺 y。");
                    double vx = ReadNumber(vxEl, vp + ".x");
                    double vy = ReadNumber(vyEl, vp + ".y");
                    if (vx < -1e7 || vx > 1e7) throw E("VALUE_OUT_OF_RANGE", vp + ".x", "clipping 顶点 x 值域 [-1e7,1e7]：" + vx);
                    if (vy < -1e7 || vy > 1e7) throw E("VALUE_OUT_OF_RANGE", vp + ".y", "clipping 顶点 y 值域 [-1e7,1e7]：" + vy);
                    verts[i] = new Vector2((float)vx, (float)vy);
                }
                Color color = Color.White;
                if (ael.TryGetProperty("color", out JsonElement cEl)) color = ReadColor(cEl, attPath + ".color");
                return new ClippingAttachmentData(attKey, path, endSlot, verts, color);
            }

            private BoundingBoxAttachmentData ReadBoundingBoxAttachment(JsonElement ael, string attKey, string attPath)
            {
                CheckAllowed(ael, attPath, BoundingBoxAllowed);
                string path = attKey;
                if (ael.TryGetProperty("path", out JsonElement pathEl))
                {
                    path = ReadString(pathEl, attPath + ".path");
                    ValidateName(path, attPath + ".path", "boundingbox path");
                }
                JsonElement vertsEl = Require(ael, "vertices", attPath);
                if (vertsEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", attPath + ".vertices", "boundingbox.vertices 必须是对象数组。");
                int vc = vertsEl.GetArrayLength();
                if (vc < 3) throw E("VALUE_OUT_OF_RANGE", attPath + ".vertices", "boundingbox.vertices 至少需要 3 个点：" + vc);
                if (vc > 65535) throw E("LIMIT_EXCEEDED", attPath + ".vertices", "boundingbox.vertices 超过上限 65535：" + vc);
                var verts = new Vector2[vc];
                for (int i = 0; i < vc; i++)
                {
                    string vp = attPath + ".vertices[" + i + "]";
                    JsonElement ve = vertsEl[i];
                    if (ve.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", vp, "boundingbox 顶点必须是 {x,y} 对象。");
                    CheckAllowed(ve, vp, BBoxVertexAllowed);
                    if (!ve.TryGetProperty("x", out JsonElement vxEl)) throw E("MISSING_FIELD", vp + ".x", "boundingbox 顶点缺 x。");
                    if (!ve.TryGetProperty("y", out JsonElement vyEl)) throw E("MISSING_FIELD", vp + ".y", "boundingbox 顶点缺 y。");
                    double vx = ReadNumber(vxEl, vp + ".x");
                    double vy = ReadNumber(vyEl, vp + ".y");
                    if (vx < -1e7 || vx > 1e7) throw E("VALUE_OUT_OF_RANGE", vp + ".x", "boundingbox 顶点 x 值域 [-1e7,1e7]：" + vx);
                    if (vy < -1e7 || vy > 1e7) throw E("VALUE_OUT_OF_RANGE", vp + ".y", "boundingbox 顶点 y 值域 [-1e7,1e7]：" + vy);
                    verts[i] = new Vector2((float)vx, (float)vy);
                }
                Color color = Color.White;
                if (ael.TryGetProperty("color", out JsonElement cEl)) color = ReadColor(cEl, attPath + ".color");
                return new BoundingBoxAttachmentData(attKey, path, verts, color);
            }

            private RegionAttachmentData ReadRegionAttachment(JsonElement ael, string attKey, string attPath)
            {
                CheckAllowed(ael, attPath, RegionAllowed);
                string path = attKey;
                if (ael.TryGetProperty("path", out JsonElement pathEl))
                {
                    path = ReadString(pathEl, attPath + ".path");
                    ValidateName(path, attPath + ".path", "region path");
                }
                float rx = OptionalNumber(ael, "x", attPath, 0f, -1e7, 1e7);
                float ry = OptionalNumber(ael, "y", attPath, 0f, -1e7, 1e7);
                float rrot = OptionalAngle(ael, "rotation", attPath, 0f);
                float rsx = OptionalNumber(ael, "scaleX", attPath, 1f, -1000, 1000);
                float rsy = OptionalNumber(ael, "scaleY", attPath, 1f, -1000, 1000);
                if (!ael.TryGetProperty("width", out JsonElement wEl)) throw E("MISSING_FIELD", attPath + ".width", "region 缺少必填 width。");
                if (!ael.TryGetProperty("height", out JsonElement hEl)) throw E("MISSING_FIELD", attPath + ".height", "region 缺少必填 height。");
                float rw = (float)ReadNumber(wEl, attPath + ".width");
                float rh = (float)ReadNumber(hEl, attPath + ".height");
                if (!(rw > 0f) || rw > 1e7f) throw E("VALUE_OUT_OF_RANGE", attPath + ".width", "region width 值域 (0, 1e7]，实际：" + rw);
                if (!(rh > 0f) || rh > 1e7f) throw E("VALUE_OUT_OF_RANGE", attPath + ".height", "region height 值域 (0, 1e7]，实际：" + rh);
                Color rcolor = Color.White;
                if (ael.TryGetProperty("color", out JsonElement rcEl)) rcolor = ReadColor(rcEl, attPath + ".color");
                SequenceData? rseq = ReadSequenceData(ael, attPath);
                return new RegionAttachmentData(attKey, path, rx, ry, rrot, rsx, rsy, rw, rh, rcolor, rseq);
            }

            private MeshAttachmentData ReadMeshAttachment(JsonElement ael, string attKey, string attPath)
            {
                CheckAllowed(ael, attPath, MeshAllowed);

                string path = attKey;
                if (ael.TryGetProperty("path", out JsonElement pathEl))
                {
                    path = ReadString(pathEl, attPath + ".path");
                    ValidateName(path, attPath + ".path", "mesh path");
                }

                bool weighted = false;
                if (ael.TryGetProperty("weighted", out JsonElement weightedEl)) weighted = ReadBool(weightedEl, attPath + ".weighted");

                if (!ael.TryGetProperty("vertices", out JsonElement vertsEl)) throw E("MISSING_FIELD", attPath + ".vertices", "mesh 缺少必填 vertices。");
                if (vertsEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", attPath + ".vertices", "vertices 必须是数组。");
                int vCount = vertsEl.GetArrayLength();
                if (vCount < 1) throw E("MESH_VERTEX_COUNT", attPath + ".vertices", "mesh vertices 至少需要 1 个顶点。");
                if (vCount > MaxMeshVertices) throw E("MESH_VERTEX_COUNT", attPath + ".vertices", "mesh vertices 超过上限 " + MaxMeshVertices + "（实际 " + vCount + "）。");

                var influences = new MeshInfluenceData[vCount][];
                for (int vi = 0; vi < vCount; vi++)
                {
                    string vp = attPath + ".vertices[" + vi + "]";
                    JsonElement ve = vertsEl[vi];
                    if (ve.ValueKind != JsonValueKind.Object) throw E("MESH_VERTEX_SHAPE", vp, "mesh 顶点必须是对象。");
                    if (!weighted)
                    {
                        // 多余键（含 weights）按 §12.2/§12.3 统一报 UNKNOWN_FIELD（不是 MESH_VERTEX_SHAPE）。
                        CheckAllowed(ve, vp, VertexAllowed);
                        if (!ve.TryGetProperty("x", out JsonElement vxEl)) throw E("MISSING_FIELD", vp + ".x", "unweighted 顶点缺少 x。");
                        if (!ve.TryGetProperty("y", out JsonElement vyEl)) throw E("MISSING_FIELD", vp + ".y", "unweighted 顶点缺少 y。");
                        double vx = ReadNumber(vxEl, vp + ".x");
                        double vy = ReadNumber(vyEl, vp + ".y");
                        if (vx < -1e7 || vx > 1e7) throw E("VALUE_OUT_OF_RANGE", vp + ".x", "顶点 x 值域 [-1e7,1e7]：" + vx);
                        if (vy < -1e7 || vy > 1e7) throw E("VALUE_OUT_OF_RANGE", vp + ".y", "顶点 y 值域 [-1e7,1e7]：" + vy);
                        influences[vi] = new[] { new MeshInfluenceData(-1, string.Empty, (float)vx, (float)vy, 1f) };
                    }
                    else
                    {
                        if (!ve.TryGetProperty("weights", out JsonElement weightsEl)) throw E("MESH_VERTEX_SHAPE", vp, "weighted=true 的顶点必须为 {weights:[...]}（缺少 weights）。");
                        CheckAllowed(ve, vp, VertexWeightedAllowed);
                        if (weightsEl.ValueKind != JsonValueKind.Array) throw E("MESH_VERTEX_SHAPE", vp + ".weights", "weights 必须是数组。");
                        int wc = weightsEl.GetArrayLength();
                        if (wc < 1 || wc > MaxInfluencesPerVertex) throw E("MESH_WEIGHT_COUNT", vp + ".weights", "weights 数量必须在 1.." + MaxInfluencesPerVertex + "：" + wc);
                        var list = new MeshInfluenceData[wc];
                        double sum = 0d;
                        for (int wi = 0; wi < wc; wi++)
                        {
                            string wp = vp + ".weights[" + wi + "]";
                            JsonElement we = weightsEl[wi];
                            if (we.ValueKind != JsonValueKind.Object) throw E("MESH_VERTEX_SHAPE", wp, "权重项必须是对象。");
                            CheckAllowed(we, wp, WeightItemAllowed);
                            string boneName = ReadString(Require(we, "bone", wp), wp + ".bone");
                            if (!_boneIndex.TryGetValue(boneName, out int bi)) throw E("REF_NOT_FOUND", wp + ".bone", "权重引用了不存在的骨：" + boneName);
                            if (!we.TryGetProperty("x", out JsonElement wxEl)) throw E("MISSING_FIELD", wp + ".x", "权重项缺少 x。");
                            if (!we.TryGetProperty("y", out JsonElement wyEl)) throw E("MISSING_FIELD", wp + ".y", "权重项缺少 y。");
                            double wx = ReadNumber(wxEl, wp + ".x");
                            double wy = ReadNumber(wyEl, wp + ".y");
                            if (wx < -1e7 || wx > 1e7) throw E("VALUE_OUT_OF_RANGE", wp + ".x", "权重局部 x 值域 [-1e7,1e7]：" + wx);
                            if (wy < -1e7 || wy > 1e7) throw E("VALUE_OUT_OF_RANGE", wp + ".y", "权重局部 y 值域 [-1e7,1e7]：" + wy);
                            if (!we.TryGetProperty("weight", out JsonElement weightEl)) throw E("MISSING_FIELD", wp + ".weight", "权重项缺少 weight。");
                            double wv = ReadNumber(weightEl, wp + ".weight");
                            if (!(wv > 0d) || wv > 1e6d) throw E("MESH_WEIGHT_VALUE", wp + ".weight", "weight 必须 > 0（且 ≤ 1e6）：" + wv);
                            sum += wv;
                            list[wi] = new MeshInfluenceData(bi, boneName, (float)wx, (float)wy, (float)wv);
                        }
                        if (!(sum > 0d) || double.IsNaN(sum) || double.IsInfinity(sum)) throw E("MESH_WEIGHT_SUM", vp + ".weights", "单顶点权重和必须 > 0。");
                        double inv = 1d / sum;
                        for (int wi = 0; wi < wc; wi++)
                        {
                            MeshInfluenceData d = list[wi];
                            list[wi] = new MeshInfluenceData(d.BoneIndex, d.BoneName, d.X, d.Y, (float)(d.Weight * inv));
                        }
                        influences[vi] = list;
                    }
                }

                if (!ael.TryGetProperty("uvs", out JsonElement uvsEl)) throw E("MISSING_FIELD", attPath + ".uvs", "mesh 缺少必填 uvs。");
                if (uvsEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", attPath + ".uvs", "uvs 必须是数组。");
                int uvLen = uvsEl.GetArrayLength();
                if (uvLen != vCount * 2) throw E("MESH_UV_LENGTH", attPath + ".uvs", "uvs 长度必须为 2V=" + (vCount * 2) + "，实际 " + uvLen + "。");
                var uvs = new float[uvLen];
                for (int ui = 0; ui < uvLen; ui++)
                {
                    string up = attPath + ".uvs[" + ui + "]";
                    double u = ReadNumber(uvsEl[ui], up);
                    if (u < -1e-6 || u > 1.000001) throw E("MESH_UV_RANGE", up, "uv 必须在 [0,1]（页归一化，v 向下）：" + u);
                    uvs[ui] = (float)u;
                }

                if (!ael.TryGetProperty("triangles", out JsonElement triEl)) throw E("MISSING_FIELD", attPath + ".triangles", "mesh 缺少必填 triangles。");
                if (triEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", attPath + ".triangles", "triangles 必须是数组。");
                int triLen = triEl.GetArrayLength();
                if (triLen % 3 != 0) throw E("MESH_TRIANGLE_LENGTH", attPath + ".triangles", "triangles 长度必须为 3 的倍数：" + triLen);
                var tris = new int[triLen];
                for (int ti = 0; ti < triLen; ti++)
                {
                    string tp = attPath + ".triangles[" + ti + "]";
                    int idx = ReadInt(triEl[ti], tp);
                    if (idx < 0 || idx >= vCount) throw E("MESH_INDEX_OUT_OF_RANGE", tp, "三角形索引越界（合法 0.." + (vCount - 1) + "）：" + idx);
                    tris[ti] = idx;
                }

                int[] hull = Array.Empty<int>();
                if (ael.TryGetProperty("hull", out JsonElement hullEl))
                {
                    if (hullEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", attPath + ".hull", "hull 必须是整数数组。");
                    int hl = hullEl.GetArrayLength();
                    hull = new int[hl];
                    for (int hi = 0; hi < hl; hi++)
                    {
                        string hp = attPath + ".hull[" + hi + "]";
                        int idx = ReadInt(hullEl[hi], hp);
                        if (idx < 0 || idx >= vCount) throw E("MESH_INDEX_OUT_OF_RANGE", hp, "hull 索引越界（合法 0.." + (vCount - 1) + "）：" + idx);
                        hull[hi] = idx;
                    }
                }

                float mw = OptionalNumber(ael, "width", attPath, 0f, 0, 1e7);
                float mh = OptionalNumber(ael, "height", attPath, 0f, 0, 1e7);
                Color mcolor = Color.White;
                if (ael.TryGetProperty("color", out JsonElement mcEl)) mcolor = ReadColor(mcEl, attPath + ".color");

                SequenceData? mseq = ReadSequenceData(ael, attPath);
                return new MeshAttachmentData(attKey, path, weighted, uvs, tris, hull, mw, mh, influences, mcolor, mseq);
            }

            //  animations
            // ========================================================================================
            private AnimationData ReadAnimation(string animName, string ap, JsonElement animEl)
            {
                if (animEl.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", ap, "动画必须是对象。");
                CheckAllowed(animEl, ap, AnimationAllowed, AnimationP2Keys);

                var timelines = new List<SkeletonTimeline>();
                int keyframeCount = 0;
                double duration = 0d;

                if (animEl.TryGetProperty("bones", out JsonElement bonesEl))
                {
                    if (bonesEl.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", ap + ".bones", "bones 时间轴表必须是对象。");
                    foreach (JsonProperty bp in bonesEl.EnumerateObject())
                    {
                        string boneName = bp.Name;
                        string bpath = ap + ".bones." + boneName;
                        if (!_boneIndex.TryGetValue(boneName, out int boneIndex)) throw E("REF_NOT_FOUND", bpath, "时间轴引用了不存在的骨：" + boneName);
                        JsonElement chEl = bp.Value;
                        if (chEl.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", bpath, "骨时间轴表必须是对象。");

                        bool hasTranslate = false, hasTranslateX = false, hasTranslateY = false;
                        foreach (JsonProperty cp in chEl.EnumerateObject())
                        {
                            if (cp.Name == "translate") hasTranslate = true;
                            else if (cp.Name == "translateX") hasTranslateX = true;
                            else if (cp.Name == "translateY") hasTranslateY = true;
                        }
                        if (hasTranslate && (hasTranslateX || hasTranslateY))
                            throw E("DUPLICATE_CHANNEL", bpath, "同骨同动画不得同时出现 translate 与 translateX/translateY。");

                        foreach (JsonProperty cp in chEl.EnumerateObject())
                        {
                            string chName = cp.Name;
                            string cpath = bpath + "." + chName;
                            switch (chName)
                            {
                                case "inherit":
                                {
                                    InheritTimeline? tl = ReadInheritTimeline(cp.Value, cpath, boneIndex, out int n);
                                    if (tl != null) { timelines.Add(tl); keyframeCount += n; duration = Math.Max(duration, tl.Times[n - 1]); }
                                    break;
                                }
                                case "rotate":
                                {
                                    BoneTimeline? tl = ReadScalarChannel(cp.Value, cpath, boneIndex, BoneChannel.Rotate, true, -360000, 360000, out int n);
                                    if (tl != null) { timelines.Add(tl); keyframeCount += n; duration = Math.Max(duration, tl.Times[n - 1]); }
                                    break;
                                }
                                case "translate":
                                {
                                    ReadTranslateChannel(cp.Value, cpath, boneIndex, out BoneTimeline? tx, out BoneTimeline? ty, out int n);
                                    if (tx != null && ty != null) { timelines.Add(tx); timelines.Add(ty); keyframeCount += n; duration = Math.Max(duration, tx.Times[n - 1]); }
                                    break;
                                }
                                case "translateX":
                                {
                                    BoneTimeline? tl = ReadScalarChannel(cp.Value, cpath, boneIndex, BoneChannel.TranslateX, false, -1e7, 1e7, out int n);
                                    if (tl != null) { timelines.Add(tl); keyframeCount += n; duration = Math.Max(duration, tl.Times[n - 1]); }
                                    break;
                                }
                                case "translateY":
                                {
                                    BoneTimeline? tl = ReadScalarChannel(cp.Value, cpath, boneIndex, BoneChannel.TranslateY, false, -1e7, 1e7, out int n);
                                    if (tl != null) { timelines.Add(tl); keyframeCount += n; duration = Math.Max(duration, tl.Times[n - 1]); }
                                    break;
                                }
                                case "scaleX":
                                {
                                    BoneTimeline? tl = ReadScalarChannel(cp.Value, cpath, boneIndex, BoneChannel.ScaleX, false, -1000, 1000, out int n);
                                    if (tl != null) { timelines.Add(tl); keyframeCount += n; duration = Math.Max(duration, tl.Times[n - 1]); }
                                    break;
                                }
                                case "scaleY":
                                {
                                    BoneTimeline? tl = ReadScalarChannel(cp.Value, cpath, boneIndex, BoneChannel.ScaleY, false, -1000, 1000, out int n);
                                    if (tl != null) { timelines.Add(tl); keyframeCount += n; duration = Math.Max(duration, tl.Times[n - 1]); }
                                    break;
                                }
                                case "shearX":
                                {
                                    BoneTimeline? tl = ReadScalarChannel(cp.Value, cpath, boneIndex, BoneChannel.ShearX, true, -360000, 360000, out int n);
                                    if (tl != null) { timelines.Add(tl); keyframeCount += n; duration = Math.Max(duration, tl.Times[n - 1]); }
                                    break;
                                }
                                case "shearY":
                                {
                                    BoneTimeline? tl = ReadScalarChannel(cp.Value, cpath, boneIndex, BoneChannel.ShearY, true, -360000, 360000, out int n);
                                    if (tl != null) { timelines.Add(tl); keyframeCount += n; duration = Math.Max(duration, tl.Times[n - 1]); }
                                    break;
                                }
                                default:
                                    throw E("UNKNOWN_FIELD", cpath, "未知骨骼通道：" + chName);
                            }
                        }
                    }
                }

                if (animEl.TryGetProperty("slots", out JsonElement slotsEl))
                {
                    if (slotsEl.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", ap + ".slots", "slots 时间轴表必须是对象。");
                    foreach (JsonProperty sp in slotsEl.EnumerateObject())
                    {
                        string slotName = sp.Name;
                        string spath = ap + ".slots." + slotName;
                        if (!_slotIndex.TryGetValue(slotName, out int slotIndex)) throw E("REF_NOT_FOUND", spath, "时间轴引用了不存在的 slot：" + slotName);
                        if (sp.Value.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", spath, "slot 时间轴表必须是对象。");
                        CheckAllowed(sp.Value, spath, SlotTimelineAllowed, SlotTimelineP2Keys);
                        bool hasRgba = sp.Value.TryGetProperty("rgba", out _);
                        bool hasRgb = sp.Value.TryGetProperty("rgb", out _);
                        bool hasAlpha = sp.Value.TryGetProperty("alpha", out _);
                        bool hasRgba2 = sp.Value.TryGetProperty("rgba2", out _);
                        bool hasRgb2 = sp.Value.TryGetProperty("rgb2", out _);
                        if (hasRgba && (hasRgb || hasAlpha))
                            throw E("DUPLICATE_CHANNEL", spath, "同 slot 同动画不得混用 rgba 与 rgb/alpha。");
                        if (hasRgba2 && hasRgb2)
                            throw E("DUPLICATE_CHANNEL", spath, "同 slot 同动画不得混用 rgba2 与 rgb2。");
                        foreach (JsonProperty tp in sp.Value.EnumerateObject())
                        {
                            string cpath = spath + "." + tp.Name;
                            switch (tp.Name)
                            {
                                case "attachment":
                                {
                                    AttachmentTimeline? tl = ReadAttachmentTimeline(tp.Value, cpath, slotIndex, slotName, out int n);
                                    if (tl != null) { timelines.Add(tl); keyframeCount += n; duration = Math.Max(duration, tl.Times[n - 1]); }
                                    break;
                                }
                                case "rgba":
                                case "rgb":
                                case "alpha":
                                case "rgba2":
                                case "rgb2":
                                {
                                    SlotColorTimeline? tl = ReadSlotColorTimeline(tp.Value, cpath, slotIndex, tp.Name, out int n);
                                    if (tl != null) { timelines.Add(tl); keyframeCount += n; duration = Math.Max(duration, tl.Times[n - 1]); }
                                    break;
                                }
                                default:
                                    throw E("UNKNOWN_FIELD", cpath, "未知 slot 通道：" + tp.Name);
                            }
                        }
                    }
                }

                EventTimeline? eventTimeline = null;
                if (animEl.TryGetProperty("events", out JsonElement eventsEl))
                {
                    eventTimeline = ReadEventTimeline(eventsEl, ap + ".events", out int n);
                    if (eventTimeline != null) { keyframeCount += n; duration = Math.Max(duration, eventTimeline.Times[n - 1]); }
                }

                if (animEl.TryGetProperty("deform", out JsonElement deformEl))
                {
                    if (deformEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", ap + ".deform", "deform 必须是数组。");
                    int dc = deformEl.GetArrayLength();
                    var seenDeform = new HashSet<string>(StringComparer.Ordinal);
                    for (int di = 0; di < dc; di++)
                    {
                        string dp = ap + ".deform[" + di + "]";
                        JsonElement de = deformEl[di];
                        if (de.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", dp, "deform 条目必须是对象。");
                        CheckAllowed(de, dp, DeformEntryAllowed);
                        string dslotName = ReadString(Require(de, "slot", dp), dp + ".slot");
                        if (!_slotIndex.TryGetValue(dslotName, out int dslot)) throw E("REF_NOT_FOUND", dp + ".slot", "deform 引用了不存在的 slot：" + dslotName);
                        string dattName = ReadString(Require(de, "attachment", dp), dp + ".attachment");
                        if (!_defaultSkin!.TryGetAttachmentData(dslotName, dattName, out AttachmentData? datt))
                            throw E("REF_NOT_FOUND", dp + ".attachment", "deform 目标附件不在 default 皮肤中：" + dslotName + "/" + dattName);
                        if (datt is not MeshAttachmentData dmesh)
                            throw E("TYPE_MISMATCH", dp + ".attachment", "deform 目标必须是 default 皮肤该 slot 的 mesh 附件：" + dslotName + "/" + dattName);
                        if (!seenDeform.Add(dslotName + "|" + dattName))
                            throw E("DUPLICATE_CHANNEL", dp + ".attachment", "同动画同 (slot,attachment) 只能有一个 deform 条目：" + dslotName + "/" + dattName);
                        JsonElement keysEl = Require(de, "keys", dp);
                        DeformTimeline? dtl = ReadDeformTimeline(keysEl, dp + ".keys", dslot, dslotName, dattName, dmesh.VertexCount, dmesh.DeformLength, dmesh.Weighted, out int dn);
                        if (dtl != null) { timelines.Add(dtl); keyframeCount += dn; duration = Math.Max(duration, dtl.Times[dn - 1]); }
                    }
                }

                if (animEl.TryGetProperty("physicsReset", out JsonElement prEl))
                {
                    if (prEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", ap + ".physicsReset", "physicsReset 必须是数组。");
                    int pri = 0;
                    foreach (JsonElement pr in prEl.EnumerateArray())
                    {
                        string prp = ap + ".physicsReset[" + pri + "]";
                        if (pr.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", prp, "physicsReset 条目必须是对象。");
                        string? cname = null;
                        if (pr.TryGetProperty("constraint", out JsonElement cnEl) && cnEl.ValueKind != JsonValueKind.Null)
                        {
                            cname = ReadString(cnEl, prp + ".constraint");
                            if (!_constraintByName.TryGetValue(cname, out ConstraintData? cdataP) || cdataP is not PhysicsConstraintData) throw E("REF_NOT_FOUND", prp + ".constraint", "physicsReset 引用了不存在的 physics 约束：" + cname);
                        }
                        JsonElement tEl = Require(pr, "times", prp);
                        if (tEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", prp + ".times", "times 必须是数组。");
                        var tlist = new List<double>(); double prevT = double.NegativeInfinity;
                        foreach (JsonElement tve in tEl.EnumerateArray())
                        {
                            double tv = ReadNumber(tve, prp + ".times");
                            if (tv < 0d || !double.IsFinite(tv)) throw E("VALUE_OUT_OF_RANGE", prp + ".times", "physicsReset 时间必须是非负有限值。");
                            if (tv <= prevT) throw E("TIME_NOT_INCREASING", prp + ".times", "physicsReset times 必须严格递增。");
                            prevT = tv; tlist.Add(tv);
                        }
                        if (tlist.Count == 0) { pri++; continue; }
                        int cidxP = -1;
                        if (cname != null && _constraintByName.TryGetValue(cname, out ConstraintData? cdataP2)) cidxP = cdataP2.DataIndex;
                        var prt = new PhysicsResetTimeline(tlist.ToArray(), cidxP, cname);
                        timelines.Add(prt); keyframeCount += tlist.Count; duration = Math.Max(duration, tlist[tlist.Count - 1]);
                        pri++;
                    }
                }

                if (animEl.TryGetProperty("drawOrder", out JsonElement drawOrderEl))
                {
                    DrawOrderTimeline? dol = ReadDrawOrderTimeline(drawOrderEl, ap + ".drawOrder", out int dn);
                    if (dol != null) { timelines.Add(dol); keyframeCount += dn; duration = Math.Max(duration, dol.Times[dn - 1]); }
                }

                if (animEl.TryGetProperty("drawOrderFolder", out JsonElement dofEl))
                {
                    if (dofEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", ap + ".drawOrderFolder", "drawOrderFolder 必须是数组。");
                    int gi = 0;
                    foreach (JsonElement grp in dofEl.EnumerateArray())
                    {
                        string gp = ap + ".drawOrderFolder[" + gi + "]";
                        if (grp.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", gp, "drawOrderFolder 组必须是对象。");
                        JsonElement fsEl = Require(grp, "folderSlots", gp);
                        if (fsEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", gp + ".folderSlots", "folderSlots 必须是 slot 名数组。");
                        var flist = new List<int>(); var fseen = new HashSet<int>();
                        foreach (JsonElement fe in fsEl.EnumerateArray())
                        {
                            string fn = ReadString(fe, gp + ".folderSlots");
                            if (!_slotIndex.TryGetValue(fn, out int fsi)) throw E("REF_NOT_FOUND", gp + ".folderSlots", "drawOrderFolder 引用了不存在的 slot：" + fn);
                            if (!fseen.Add(fsi)) throw E("DUPLICATE_NAME", gp + ".folderSlots", "drawOrderFolder folderSlots 重复：" + fn);
                            flist.Add(fsi);
                        }
                        int[] fslots = flist.ToArray();
                        JsonElement keysEl = Require(grp, "keys", gp);
                        if (keysEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", gp + ".keys", "keys 必须是数组。");
                        int kn = keysEl.GetArrayLength();
                        var ftimes = new double[kn]; var forders = new int[]?[kn]; double fprev = double.NegativeInfinity;
                        for (int ki = 0; ki < kn; ki++)
                        {
                            string kp = gp + ".keys[" + ki + "]";
                            if (keysEl[ki].ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", kp, "drawOrderFolder key 必须是对象。");
                            double kt = ReadNumber(Require(keysEl[ki], "time", kp), kp + ".time");
                            CheckTime(kt, kp + ".time"); if (ki > 0 && kt <= fprev) throw E("TIME_NOT_INCREASING", kp + ".time", "drawOrderFolder key time 必须严格递增。");
                            fprev = kt; ftimes[ki] = kt;
                            if (keysEl[ki].TryGetProperty("drawOrder", out JsonElement odEl) && odEl.ValueKind != JsonValueKind.Null)
                            {
                                if (odEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", kp + ".drawOrder", "drawOrder 必须是 slot 名数组。");
                                int[] ord = new int[odEl.GetArrayLength()];
                                if (ord.Length != fslots.Length) throw E("VALUE_OUT_OF_RANGE", kp + ".drawOrder", "drawOrder 长度必须 = folderSlots 长度 " + fslots.Length + "：" + ord.Length);
                                var oseen = new HashSet<int>();
                                int oi = 0;
                                foreach (JsonElement oe in odEl.EnumerateArray())
                                {
                                    string on = ReadString(oe, kp + ".drawOrder");
                                    if (!_slotIndex.TryGetValue(on, out int osi) || !fseen.Contains(osi)) throw E("REF_NOT_FOUND", kp + ".drawOrder", "drawOrder 引用了不在 folderSlots 内的 slot：" + on);
                                    if (!oseen.Add(osi)) throw E("DUPLICATE_NAME", kp + ".drawOrder", "drawOrder slot 重复：" + on);
                                    ord[oi++] = osi;
                                }
                                forders[ki] = ord;
                            }
                        }
                        var doft = new DrawOrderFolderTimeline(ftimes, fslots, forders);
                        timelines.Add(doft); keyframeCount += kn; if (kn > 0) duration = Math.Max(duration, ftimes[kn - 1]);
                        gi++;
                    }
                }

                // P3a-2b：约束 mix 时间轴（animations.<a>.constraints.<name>.<channel>）。
                if (animEl.TryGetProperty("constraints", out JsonElement ctsEl))
                {
                    if (ctsEl.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", ap + ".constraints", "constraints 时间轴表必须是对象。");
                    foreach (JsonProperty cp in ctsEl.EnumerateObject())
                    {
                        string cname = cp.Name;
                        string cpath = ap + ".constraints." + cname;
                        if (!_constraintByName.TryGetValue(cname, out ConstraintData? cdata) || !_constraintIndexByName.TryGetValue(cname, out int cidx))
                            throw E("REF_NOT_FOUND", cpath, "约束时间轴引用了不存在的约束：" + cname);
                        if (cp.Value.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", cpath, "约束时间轴表必须是对象。");
                        foreach (JsonProperty chp in cp.Value.EnumerateObject())
                        {
                            string chName = chp.Name;
                            string chPath = cpath + "." + chName;
                            ConstraintMixChannel mixChannel = 0;
                            ConstraintPropertyChannel propChannel = 0;
                            bool isProp = false;
                            switch (cdata.Type)
                            {
                                case ConstraintType.Ik:
                                    if (chName == "mix") mixChannel = ConstraintMixChannel.Mix;
                                    else if (chName == "softness") { isProp = true; propChannel = ConstraintPropertyChannel.Softness; }
                                    else if (chName == "bendPositive") { isProp = true; propChannel = ConstraintPropertyChannel.BendPositive; }
                                    else if (chName == "compress") { isProp = true; propChannel = ConstraintPropertyChannel.Compress; }
                                    else if (chName == "stretch") { isProp = true; propChannel = ConstraintPropertyChannel.Stretch; }
                                    else if (chName == "uniform") { isProp = true; propChannel = ConstraintPropertyChannel.Uniform; }
                                    else throw E("UNKNOWN_FIELD", chPath, "IK 约束不支持通道：" + chName + "（mix/softness/bendPositive/compress/stretch/uniform）");
                                    break;
                                case ConstraintType.Physics:
                                    if (chName == "mix") mixChannel = ConstraintMixChannel.Mix;
                                    else if (chName == "inertia") { isProp = true; propChannel = ConstraintPropertyChannel.PhysicsInertia; }
                                    else if (chName == "strength") { isProp = true; propChannel = ConstraintPropertyChannel.PhysicsStrength; }
                                    else if (chName == "damping") { isProp = true; propChannel = ConstraintPropertyChannel.PhysicsDamping; }
                                    else if (chName == "mass") { isProp = true; propChannel = ConstraintPropertyChannel.PhysicsMass; }
                                    else if (chName == "wind") { isProp = true; propChannel = ConstraintPropertyChannel.PhysicsWind; }
                                    else if (chName == "gravity") { isProp = true; propChannel = ConstraintPropertyChannel.PhysicsGravity; }
                                    else throw E("UNKNOWN_FIELD", chPath, "Physics 约束不支持通道：" + chName + "（mix/inertia/strength/damping/mass/wind/gravity）");
                                    break;
                                case ConstraintType.Slider:
                                    if (chName == "time") { isProp = true; propChannel = ConstraintPropertyChannel.SliderTime; }
                                    else if (chName == "mix") { isProp = true; propChannel = ConstraintPropertyChannel.SliderMix; }
                                    else throw E("UNKNOWN_FIELD", chPath, "Slider 约束不支持通道：" + chName + "（time/mix）");
                                    break;
                                case ConstraintType.Path:
                                    if (chName is "rotateMix" or "mixRotate") mixChannel = ConstraintMixChannel.RotateMix;
                                    else if (chName is "translateMix" or "mixX") mixChannel = ConstraintMixChannel.TranslateMix;
                                    else if (chName == "position") { isProp = true; propChannel = ConstraintPropertyChannel.Position; }
                                    else if (chName == "spacing") { isProp = true; propChannel = ConstraintPropertyChannel.Spacing; }
                                    else throw E("UNKNOWN_FIELD", chPath, "Path 约束不支持通道：" + chName + "（rotateMix/translateMix/position/spacing）");
                                    break;
                                case ConstraintType.Transform:
                                    if (chName is "rotateMix" or "mixRotate") mixChannel = ConstraintMixChannel.RotateMix;
                                    else if (chName == "translateMix") mixChannel = ConstraintMixChannel.TranslateMix;
                                    else if (chName == "scaleMix") mixChannel = ConstraintMixChannel.ScaleMix;
                                    else if (chName is "shearMix" or "mixShearY") mixChannel = ConstraintMixChannel.ShearMix;
                                    else if (chName == "mixX") mixChannel = ConstraintMixChannel.MixX;
                                    else if (chName == "mixY") mixChannel = ConstraintMixChannel.MixY;
                                    else if (chName == "mixScaleX") mixChannel = ConstraintMixChannel.MixScaleX;
                                    else if (chName == "mixScaleY") mixChannel = ConstraintMixChannel.MixScaleY;
                                    else throw E("UNKNOWN_FIELD", chPath, "Transform 约束不支持 mix 通道：" + chName + "（旧 rotateMix/translateMix/scaleMix/shearMix 或 Spine 4.2 mixRotate/mixX/mixY/mixScaleX/mixScaleY/mixShearY）");
                                    break;
                                default:
                                    throw E("UNKNOWN_FIELD", chPath, "未知约束类型的时间轴：" + cdata.Type);
                            }
                            if (isProp)
                            {
                                ConstraintPropertyTimeline? ptl = ReadConstraintPropertyTimeline(chp.Value, chPath, cname, cidx, propChannel, out int pn);
                                if (ptl != null) { timelines.Add(ptl); keyframeCount += pn; duration = Math.Max(duration, ptl.Times[pn - 1]); }
                            }
                            else
                            {
                                ConstraintMixTimeline? ctl = ReadConstraintMixTimeline(chp.Value, chPath, cname, cidx, mixChannel, out int cn);
                                if (ctl != null) { timelines.Add(ctl); keyframeCount += cn; duration = Math.Max(duration, ctl.Times[cn - 1]); }
                            }
                        }
                    }
                }

                if (keyframeCount > MaxKeyframesPerAnimation) throw E("LIMIT_EXCEEDED", ap, "单动画关键帧总数超过上限 " + MaxKeyframesPerAnimation);
                return new AnimationData(animName, duration, timelines, eventTimeline, keyframeCount);
            }

            // ========================================================================================
            //  P2-C1：inherit / slot 颜色 / deform / drawOrder 时间轴
            // ========================================================================================
            private InheritMode ParseInheritMode(string value, string path)
            {
                switch (value)
                {
                    case "normal": return InheritMode.Normal;
                    case "onlyTranslation": return InheritMode.OnlyTranslation;
                    case "noRotationOrReflection": return InheritMode.NoRotationOrReflection;
                    case "noScale": return InheritMode.NoScale;
                    case "noScaleOrReflection": return InheritMode.NoScaleOrReflection;
                    default: throw E("VALUE_OUT_OF_RANGE", path, "未知 inherit 值：" + value);
                }
            }

            private InheritTimeline? ReadInheritTimeline(JsonElement arr, string path, int boneIndex, out int count)
            {
                count = 0;
                if (arr.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", path, "inherit 时间轴必须是关键帧数组。");
                int n = arr.GetArrayLength();
                if (n == 0) return null;
                if (n > MaxKeyframesPerTimeline) throw E("LIMIT_EXCEEDED", path, "单时间轴关键帧数超过上限 " + MaxKeyframesPerTimeline);
                var times = new double[n];
                var values = new InheritMode[n];
                double prev = double.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    string kp = path + "[" + i + "]";
                    JsonElement kf = arr[i];
                    if (kf.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", kp, "inherit 关键帧必须是对象。");
                    CheckAllowed(kf, kp, InheritKeyframeAllowed);
                    double t = ReadNumber(Require(kf, "time", kp), kp + ".time");
                    CheckTime(t, kp + ".time");
                    if (i > 0 && t <= prev) throw E("TIME_NOT_INCREASING", kp + ".time", "inherit 关键帧 time 必须严格递增。");
                    prev = t; times[i] = t;
                    string sv = ReadString(Require(kf, "value", kp), kp + ".value");
                    values[i] = ParseInheritMode(sv, kp + ".value");
                }
                count = n;
                return new InheritTimeline(boneIndex, times, values);
            }

            private SlotColorTimeline? ReadSlotColorTimeline(JsonElement arr, string path, int slotIndex, string channel, out int count)
            {
                count = 0;
                SlotColorKind kind = channel switch
                {
                    "rgba" => SlotColorKind.Rgba,
                    "rgb" => SlotColorKind.Rgb,
                    "alpha" => SlotColorKind.Alpha,
                    "rgba2" => SlotColorKind.Rgba2,
                    "rgb2" => SlotColorKind.Rgb2,
                    _ => SlotColorKind.Alpha,
                };
                int comps = kind == SlotColorKind.Rgba || kind == SlotColorKind.Rgba2 ? 4 : kind == SlotColorKind.Rgb || kind == SlotColorKind.Rgb2 ? 3 : 1;
                if (arr.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", path, channel + " 时间轴必须是关键帧数组。");
                int n = arr.GetArrayLength();
                if (n == 0) return null;
                if (n > MaxKeyframesPerTimeline) throw E("LIMIT_EXCEEDED", path, "单时间轴关键帧数超过上限 " + MaxKeyframesPerTimeline);
                var times = new double[n];
                var values = new float[n * comps];
                var kinds = new CurveKind[n];
                var cx1 = new float[n]; var cy1 = new float[n]; var cx2 = new float[n]; var cy2 = new float[n];
                double prev = double.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    string kp = path + "[" + i + "]";
                    JsonElement kf = arr[i];
                    if (kf.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", kp, channel + " 关键帧必须是对象。");
                    CheckAllowed(kf, kp, KeyframeAllowed);
                    double t = ReadNumber(Require(kf, "time", kp), kp + ".time");
                    CheckTime(t, kp + ".time");
                    if (i > 0 && t <= prev) throw E("TIME_NOT_INCREASING", kp + ".time", channel + " 关键帧 time 必须严格递增。");
                    prev = t; times[i] = t;
                    JsonElement vEl = Require(kf, "value", kp);
                    if (comps == 1)
                    {
                        double v = ReadNumber(vEl, kp + ".value");
                        if (v < 0d || v > 1d) throw E("VALUE_OUT_OF_RANGE", kp + ".value", "alpha 值域 [0,1]：" + v);
                        values[i] = (float)v;
                    }
                    else
                    {
                        if (vEl.ValueKind != JsonValueKind.Array || vEl.GetArrayLength() != comps)
                            throw E("TYPE_MISMATCH", kp + ".value", channel + " 的 value 必须是 " + comps + " 元 0..1 数组。");
                        for (int c = 0; c < comps; c++)
                        {
                            string vp = kp + ".value[" + c + "]";
                            double v = ReadNumber(vEl[c], vp);
                            if (v < 0d || v > 1d) throw E("VALUE_OUT_OF_RANGE", vp, channel + " 分量值域 [0,1]：" + v);
                            values[i * comps + c] = (float)v;
                        }
                    }
                    ReadCurve(kf, kp, i, n, out kinds[i], out cx1[i], out cy1[i], out cx2[i], out cy2[i]);
                }
                count = n;
                return new SlotColorTimeline(slotIndex, kind, times, values, kinds, cx1, cy1, cx2, cy2);
            }


            /// <summary>P3a-2b：约束 mix 通道标量关键帧（value [0,1]；curve 允许）。</summary>
            private ConstraintMixTimeline? ReadConstraintMixTimeline(JsonElement arr, string path, string constraintName, int constraintIndex, ConstraintMixChannel channel, out int count)
            {
                count = 0;
                if (arr.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", path, "约束 mix 时间轴必须是关键帧数组。");
                int n = arr.GetArrayLength();
                if (n == 0) return null;
                if (n > MaxKeyframesPerTimeline) throw E("LIMIT_EXCEEDED", path, "单时间轴关键帧数超过上限 " + MaxKeyframesPerTimeline);
                var times = new double[n];
                var values = new float[n];
                var kinds = new CurveKind[n];
                var cx1 = new float[n]; var cy1 = new float[n]; var cx2 = new float[n]; var cy2 = new float[n];
                double prev = double.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    string kp = path + "[" + i + "]";
                    JsonElement kf = arr[i];
                    if (kf.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", kp, "约束 mix 关键帧必须是对象。");
                    CheckAllowed(kf, kp, KeyframeAllowed);
                    double t = ReadNumber(Require(kf, "time", kp), kp + ".time");
                    CheckTime(t, kp + ".time");
                    if (i > 0 && t <= prev) throw E("TIME_NOT_INCREASING", kp + ".time", "约束 mix 关键帧 time 必须严格递增。");
                    prev = t; times[i] = t;
                    double v = ReadNumber(Require(kf, "value", kp), kp + ".value");
                    bool allowNegativeMix = channel != ConstraintMixChannel.Mix; // Transform/Path mix 支持 [-1,1]（负=反向混合）
                    if (v < (allowNegativeMix ? -1d : 0d) || v > 1d) throw E("VALUE_OUT_OF_RANGE", kp + ".value", "约束 mix 值域 " + (allowNegativeMix ? "[-1,1]" : "[0,1]") + "：" + v);
                    values[i] = (float)v;
                    ReadCurve(kf, kp, i, n, out kinds[i], out cx1[i], out cy1[i], out cx2[i], out cy2[i]);
                }
                count = n;
                return new ConstraintMixTimeline(constraintName, constraintIndex, channel, times, values, kinds, cx1, cy1, cx2, cy2);
            }

            /// <summary>2026-12-21：约束非 mix 属性时间轴（IK softness/bendPositive/compress/stretch/uniform；Path position/spacing）。</summary>
            private ConstraintPropertyTimeline? ReadConstraintPropertyTimeline(JsonElement arr, string path, string constraintName, int constraintIndex, ConstraintPropertyChannel channel, out int count)
            {
                count = 0;
                if (arr.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", path, "约束属性时间轴必须是关键帧数组。");
                int n = arr.GetArrayLength();
                if (n == 0) return null;
                if (n > MaxKeyframesPerTimeline) throw E("LIMIT_EXCEEDED", path, "单时间轴关键帧数超过上限 " + MaxKeyframesPerTimeline);
                var times = new double[n];
                var values = new float[n];
                var kinds = new CurveKind[n];
                var cx1 = new float[n]; var cy1 = new float[n]; var cx2 = new float[n]; var cy2 = new float[n];
                bool discrete = ConstraintPropertyTimeline.IsDiscrete(channel);
                double prev = double.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    string kp = path + "[" + i + "]";
                    JsonElement kf = arr[i];
                    if (kf.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", kp, "约束属性关键帧必须是对象。");
                    CheckAllowed(kf, kp, KeyframeAllowed);
                    double t = ReadNumber(Require(kf, "time", kp), kp + ".time");
                    CheckTime(t, kp + ".time");
                    if (i > 0 && t <= prev) throw E("TIME_NOT_INCREASING", kp + ".time", "约束属性关键帧 time 必须严格递增。");
                    prev = t; times[i] = t;
                    JsonElement vEl = Require(kf, "value", kp);
                    if (discrete)
                    {
                        if (vEl.ValueKind == JsonValueKind.True) values[i] = 1f;
                        else if (vEl.ValueKind == JsonValueKind.False) values[i] = 0f;
                        else if (vEl.ValueKind == JsonValueKind.Number && vEl.TryGetDouble(out double bv) && (bv == 0d || bv == 1d)) values[i] = (float)bv;
                        else throw E("TYPE_MISMATCH", kp + ".value", "约束布尔属性 value 必须是 bool 或 0/1。");
                    }
                    else
                    {
                        double v = ReadNumber(vEl, kp + ".value");
                        if (channel == ConstraintPropertyChannel.Softness && v < 0d) throw E("VALUE_OUT_OF_RANGE", kp + ".value", "IK softness 必须 ≥ 0：" + v);
                        values[i] = (float)v;
                    }
                    ReadCurve(kf, kp, i, n, out kinds[i], out cx1[i], out cy1[i], out cx2[i], out cy2[i]);
                }
                count = n;
                return new ConstraintPropertyTimeline(constraintName, constraintIndex, channel, times, values, kinds, cx1, cy1, cx2, cy2);
            }

            private DeformTimeline? ReadDeformTimeline(JsonElement arr, string path, int slotIndex, string slotName, string attachmentKey, int vertexCount, int deformLength, bool weighted, out int count)
            {
                count = 0;
                if (arr.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", path, "deform.keys 必须是关键帧数组。");
                int n = arr.GetArrayLength();
                if (n == 0) return null;
                if (n > MaxKeyframesPerTimeline) throw E("LIMIT_EXCEEDED", path, "单时间轴关键帧数超过上限 " + MaxKeyframesPerTimeline);
                // 2026-12-21：官方 weighted deform = 2I（权重影响总数）；旧 Stone 加权 deform = 2V 仍兼容。
                int legacyLen = vertexCount * 2;
                int officialLen = deformLength;
                int len = legacyLen;
                bool perInfluence = false;
                if (weighted && officialLen != legacyLen && n > 0 && arr[0].ValueKind == JsonValueKind.Object
                    && arr[0].TryGetProperty("value", out JsonElement fv0) && fv0.ValueKind == JsonValueKind.Array && fv0.GetArrayLength() == officialLen)
                {
                    len = officialLen;
                    perInfluence = true;
                }
                var times = new double[n];
                var values = new float[n][];
                var kinds = new CurveKind[n];
                var cx1 = new float[n]; var cy1 = new float[n]; var cx2 = new float[n]; var cy2 = new float[n];
                double prev = double.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    string kp = path + "[" + i + "]";
                    JsonElement kf = arr[i];
                    if (kf.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", kp, "deform 关键帧必须是对象。");
                    CheckAllowed(kf, kp, KeyframeAllowed);
                    double t = ReadNumber(Require(kf, "time", kp), kp + ".time");
                    CheckTime(t, kp + ".time");
                    if (i > 0 && t <= prev) throw E("TIME_NOT_INCREASING", kp + ".time", "deform 关键帧 time 必须严格递增。");
                    prev = t; times[i] = t;
                    JsonElement vEl = Require(kf, "value", kp);
                    if (vEl.ValueKind != JsonValueKind.Array)
                        throw E("TYPE_MISMATCH", kp + ".value", "deform value 必须是 " + len + " 个偏移的数组（unweighted 2V / weighted 2I）。");
                    if (vEl.GetArrayLength() != len)
                        throw E("VALUE_OUT_OF_RANGE", kp + ".value", "deform value 长度必须 = " + len + "（unweighted 2V / weighted 2I），实际 " + vEl.GetArrayLength() + "。");
                    var vv = new float[len];
                    for (int j = 0; j < len; j++)
                    {
                        string vp = kp + ".value[" + j + "]";
                        double v = ReadNumber(vEl[j], vp);
                        if (v < -1e7 || v > 1e7) throw E("VALUE_OUT_OF_RANGE", vp, "deform 偏移值域 [-1e7,1e7]：" + v);
                        vv[j] = (float)v;
                    }
                    values[i] = vv;
                    ReadCurve(kf, kp, i, n, out kinds[i], out cx1[i], out cy1[i], out cx2[i], out cy2[i]);
                }
                count = n;
                return new DeformTimeline(slotIndex, slotName, attachmentKey, vertexCount, times, values, kinds, cx1, cy1, cx2, cy2, len, perInfluence);
            }

            private DrawOrderTimeline? ReadDrawOrderTimeline(JsonElement arr, string path, out int count)
            {
                count = 0;
                if (arr.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", path, "drawOrder 必须是关键帧数组。");
                int n = arr.GetArrayLength();
                if (n == 0) return null;
                if (n > MaxKeyframesPerTimeline) throw E("LIMIT_EXCEEDED", path, "单时间轴关键帧数超过上限 " + MaxKeyframesPerTimeline);
                var times = new double[n];
                var keyOffsets = new DrawOrderOffset[]?[n];
                double prev = double.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    string kp = path + "[" + i + "]";
                    JsonElement kf = arr[i];
                    if (kf.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", kp, "drawOrder 关键帧必须是对象。");
                    CheckAllowed(kf, kp, DrawOrderKeyframeAllowed);
                    double t = ReadNumber(Require(kf, "time", kp), kp + ".time");
                    CheckTime(t, kp + ".time");
                    if (i > 0 && t <= prev) throw E("TIME_NOT_INCREASING", kp + ".time", "drawOrder 关键帧 time 必须严格递增。");
                    prev = t; times[i] = t;
                    if (kf.TryGetProperty("offsets", out JsonElement offsEl))
                    {
                        if (offsEl.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", kp + ".offsets", "drawOrder offsets 必须是数组。");
                        int oc = offsEl.GetArrayLength();
                        if (oc > MaxSlots) throw E("LIMIT_EXCEEDED", kp + ".offsets", "drawOrder offsets 数量超过上限 " + MaxSlots + "。");
                        if (oc > 0)
                        {
                            var list = new DrawOrderOffset[oc];
                            var seen = new HashSet<int>();
                            for (int j = 0; j < oc; j++)
                            {
                                string op = kp + ".offsets[" + j + "]";
                                JsonElement oe = offsEl[j];
                                if (oe.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", op, "drawOrder offsets 项必须是 {slot,offset} 对象。");
                                CheckAllowed(oe, op, DrawOrderOffsetAllowed);
                                string sn = ReadString(Require(oe, "slot", op), op + ".slot");
                                if (!_slotIndex.TryGetValue(sn, out int si)) throw E("REF_NOT_FOUND", op + ".slot", "drawOrder offsets 引用了不存在的 slot：" + sn);
                                if (!seen.Add(si)) throw E("DUPLICATE_NAME", op + ".slot", "drawOrder 同一 key 的 offsets 中 slot 重复：" + sn);
                                int off = ReadInt(Require(oe, "offset", op), op + ".offset");
                                list[j] = new DrawOrderOffset(si, off);
                            }
                            keyOffsets[i] = list;
                        }
                    }
                }
                count = n;
                return new DrawOrderTimeline(times, keyOffsets);
            }

            private BoneTimeline? ReadScalarChannel(JsonElement arr, string path, int boneIndex, BoneChannel channel,
                bool angle, double vmin, double vmax, out int count)
            {
                count = 0;
                if (arr.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", path, "时间轴必须是关键帧数组。");
                int n = arr.GetArrayLength();
                if (n == 0) return null;
                if (n > MaxKeyframesPerTimeline) throw E("LIMIT_EXCEEDED", path, "单时间轴关键帧数超过上限 " + MaxKeyframesPerTimeline);
                var times = new double[n];
                var values = new float[n];
                var kinds = new CurveKind[n];
                var cx1 = new float[n]; var cy1 = new float[n]; var cx2 = new float[n]; var cy2 = new float[n];
                double prev = double.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    string kp = path + "[" + i + "]";
                    JsonElement kf = arr[i];
                    if (kf.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", kp, "关键帧必须是对象。");
                    CheckAllowed(kf, kp, KeyframeAllowed);
                    JsonElement tEl = Require(kf, "time", kp);
                    double t = ReadNumber(tEl, kp + ".time");
                    CheckTime(t, kp + ".time");
                    if (i > 0 && t <= prev) throw E("TIME_NOT_INCREASING", kp + ".time", "关键帧 time 必须严格递增（前 " + prev + "，当前 " + t + "）。");
                    prev = t; times[i] = t;
                    JsonElement vEl = Require(kf, "value", kp);
                    double v = ReadNumber(vEl, kp + ".value");
                    if (v < vmin || v > vmax) throw E("VALUE_OUT_OF_RANGE", kp + ".value", "值超出值域 [" + vmin + ", " + vmax + "]：" + v);
                    values[i] = angle ? (float)(v * Math.PI / 180.0) : (float)v;
                    ReadCurve(kf, kp, i, n, out kinds[i], out cx1[i], out cy1[i], out cx2[i], out cy2[i]);
                }
                count = n;
                return new BoneTimeline(boneIndex, channel, times, values, kinds, cx1, cy1, cx2, cy2);
            }

            private void ReadTranslateChannel(JsonElement arr, string path, int boneIndex,
                out BoneTimeline? tx, out BoneTimeline? ty, out int count)
            {
                tx = null; ty = null; count = 0;
                if (arr.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", path, "translate 时间轴必须是关键帧数组。");
                int n = arr.GetArrayLength();
                if (n == 0) return;
                if (n > MaxKeyframesPerTimeline) throw E("LIMIT_EXCEEDED", path, "单时间轴关键帧数超过上限 " + MaxKeyframesPerTimeline);
                var times = new double[n];
                var vx = new float[n]; var vy = new float[n];
                var kinds = new CurveKind[n];
                var cx1 = new float[n]; var cy1 = new float[n]; var cx2 = new float[n]; var cy2 = new float[n];
                double prev = double.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    string kp = path + "[" + i + "]";
                    JsonElement kf = arr[i];
                    if (kf.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", kp, "关键帧必须是对象。");
                    CheckAllowed(kf, kp, KeyframeAllowed);
                    JsonElement tEl = Require(kf, "time", kp);
                    double t = ReadNumber(tEl, kp + ".time");
                    CheckTime(t, kp + ".time");
                    if (i > 0 && t <= prev) throw E("TIME_NOT_INCREASING", kp + ".time", "关键帧 time 必须严格递增（前 " + prev + "，当前 " + t + "）。");
                    prev = t; times[i] = t;

                    JsonElement vEl = Require(kf, "value", kp);
                    if (vEl.ValueKind != JsonValueKind.Array || vEl.GetArrayLength() != 2)
                        throw E("TYPE_MISMATCH", kp + ".value", "translate 的 value 必须是 [dx, dy] 两元数组。");
                    double dx = ReadNumber(vEl[0], kp + ".value[0]");
                    double dy = ReadNumber(vEl[1], kp + ".value[1]");
                    if (dx < -1e7 || dx > 1e7) throw E("VALUE_OUT_OF_RANGE", kp + ".value[0]", "translate x 值域 [-1e7, 1e7]。");
                    if (dy < -1e7 || dy > 1e7) throw E("VALUE_OUT_OF_RANGE", kp + ".value[1]", "translate y 值域 [-1e7, 1e7]。");
                    vx[i] = (float)dx; vy[i] = (float)dy;
                    ReadCurve(kf, kp, i, n, out kinds[i], out cx1[i], out cy1[i], out cx2[i], out cy2[i]);
                }
                count = n;
                tx = new BoneTimeline(boneIndex, BoneChannel.TranslateX, times, vx, kinds, cx1, cy1, cx2, cy2);
                ty = new BoneTimeline(boneIndex, BoneChannel.TranslateY, times, vy, kinds, cx1, cy1, cx2, cy2);
            }

            private AttachmentTimeline? ReadAttachmentTimeline(JsonElement arr, string path, int slotIndex, string slotName, out int count)
            {
                count = 0;
                if (arr.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", path, "attachment 时间轴必须是关键帧数组。");
                int n = arr.GetArrayLength();
                if (n == 0) return null;
                if (n > MaxKeyframesPerTimeline) throw E("LIMIT_EXCEEDED", path, "单时间轴关键帧数超过上限 " + MaxKeyframesPerTimeline);
                var times = new double[n];
                var names = new string?[n];
                double prev = double.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    string kp = path + "[" + i + "]";
                    JsonElement kf = arr[i];
                    if (kf.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", kp, "关键帧必须是对象。");
                    CheckAllowed(kf, kp, AttachKeyframeAllowed);
                    double t = ReadNumber(Require(kf, "time", kp), kp + ".time");
                    CheckTime(t, kp + ".time");
                    if (i > 0 && t <= prev) throw E("TIME_NOT_INCREASING", kp + ".time", "attachment 关键帧 time 必须严格递增。");
                    prev = t; times[i] = t;
                    JsonElement nameEl = Require(kf, "name", kp);
                    if (nameEl.ValueKind == JsonValueKind.Null) { names[i] = null; continue; }
                    if (nameEl.ValueKind != JsonValueKind.String) throw E("TYPE_MISMATCH", kp + ".name", "attachment name 必须是字符串或 null。");
                    string nm = nameEl.GetString()!;
                    if (nm.Length == 0) throw E("ATTACHMENT_NOT_FOUND", kp + ".name", "attachment name 不得为空串（清空请用 null）。");
                    if (!_attachmentNamesBySlot.TryGetValue(slotName, out HashSet<string>? validNames) || !validNames.Contains(nm))
                        throw E("ATTACHMENT_NOT_FOUND", kp + ".name", "attachment 时间轴引用了 default 或任一皮肤中都不存在的附件：" + slotName + "/" + nm);
                    names[i] = nm;
                }
                count = n;
                return new AttachmentTimeline(slotIndex, times, names);
            }

            private EventTimeline? ReadEventTimeline(JsonElement arr, string path, out int count)
            {
                count = 0;
                if (arr.ValueKind != JsonValueKind.Array) throw E("TYPE_MISMATCH", path, "events 时间轴必须是数组。");
                int n = arr.GetArrayLength();
                if (n == 0) return null;
                if (n > MaxKeyframesPerTimeline) throw E("LIMIT_EXCEEDED", path, "单时间轴关键帧数超过上限 " + MaxKeyframesPerTimeline);
                var times = new double[n];
                var names = new string[n];
                var data = new EventData[n];
                double prev = double.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    string kp = path + "[" + i + "]";
                    JsonElement kf = arr[i];
                    if (kf.ValueKind != JsonValueKind.Object) throw E("TYPE_MISMATCH", kp, "事件关键帧必须是对象。");
                    CheckAllowed(kf, kp, EventKeyframeAllowed);
                    double t = ReadNumber(Require(kf, "time", kp), kp + ".time");
                    CheckTime(t, kp + ".time");
                    if (i > 0 && t < prev) throw E("TIME_NOT_INCREASING", kp + ".time", "事件关键帧 time 必须非递减（同一时刻多条按数组顺序）。");
                    prev = t; times[i] = t;
                    string evName = ReadString(Require(kf, "name", kp), kp + ".name");
                    if (!_events.TryGetValue(evName, out EventData? ed))
                        throw E("REF_NOT_FOUND", kp + ".name", "事件时间轴引用了 events 中未定义的事件：" + evName);
                    names[i] = evName;
                    // 2026-12-21：官方 4.x 事件关键帧可内联覆盖 int/float/string（缺省沿用事件定义值）。
                    bool hasInlinePayload = kf.TryGetProperty("int", out _) || kf.TryGetProperty("float", out _) || kf.TryGetProperty("string", out _);
                    if (!hasInlinePayload) { data[i] = ed!; continue; }
                    int kiv = ed!.IntValue;
                    if (kf.TryGetProperty("int", out JsonElement kivEl)) kiv = ReadInt(kivEl, kp + ".int");
                    float kfv = ed.FloatValue;
                    if (kf.TryGetProperty("float", out JsonElement kfvEl))
                    {
                        double d = ReadNumber(kfvEl, kp + ".float");
                        if (d < -1e6 || d > 1e6) throw E("VALUE_OUT_OF_RANGE", kp + ".float", "事件 float 值域 [-1e6, 1e6]。" );
                        kfv = (float)d;
                    }
                    string ksv = ed.StringValue;
                    if (kf.TryGetProperty("string", out JsonElement ksvEl))
                    {
                        ksv = ReadString(ksvEl, kp + ".string");
                        if (ksv.Length > 1024) throw E("VALUE_OUT_OF_RANGE", kp + ".string", "事件 string 长度不得超过 1024。");
                        if (ksv.IndexOf('\0') >= 0) throw E("VALUE_OUT_OF_RANGE", kp + ".string", "事件 string 不得包含 NUL。");
                    }
                    data[i] = new EventData(evName, kiv, kfv, ksv);
                }
                count = n;
                return new EventTimeline(times, names, data);
            }

            // ========================================================================================
            //  helpers
            // ========================================================================================
            private void ReadCurve(JsonElement kf, string kp, int index, int count, out CurveKind kind, out float c1x, out float c1y, out float c2x, out float c2y)
            {
                kind = CurveKind.Linear; c1x = 0f; c1y = 0f; c2x = 0f; c2y = 0f;
                if (!kf.TryGetProperty("curve", out JsonElement ce)) return;
                string cp = kp + ".curve";
                if (index == count - 1) throw E("CURVE_ON_LAST_KEY", cp, "最后关键帧必须省略 curve。");

                if (ce.ValueKind == JsonValueKind.String)
                {
                    string cv = ce.GetString()!;
                    if (cv == "stepped") { kind = CurveKind.Stepped; return; }
                    throw E("CURVE_INVALID", cp, "curve 字符串只允许 \"stepped\"：" + cv);
                }
                if (ce.ValueKind == JsonValueKind.Array)
                {
                    if (ce.GetArrayLength() != 4) throw E("CURVE_INVALID", cp, "Bezier curve 数组长度必须为 4：[cx1,cy1,cx2,cy2]。");
                    double a = ReadNumber(ce[0], cp + "[0]");
                    double b = ReadNumber(ce[1], cp + "[1]");
                    double c = ReadNumber(ce[2], cp + "[2]");
                    double d = ReadNumber(ce[3], cp + "[3]");
                    if (a < 0 || a > 1) throw E("CURVE_INVALID", cp + "[0]", "cx1 必须在 [0,1]。");
                    if (c < 0 || c > 1) throw E("CURVE_INVALID", cp + "[2]", "cx2 必须在 [0,1]。");
                    if (b < -1e6 || b > 1e6) throw E("CURVE_INVALID", cp + "[1]", "cy1 必须在 [-1e6,1e6]。");
                    if (d < -1e6 || d > 1e6) throw E("CURVE_INVALID", cp + "[3]", "cy2 必须在 [-1e6,1e6]。");
                    kind = CurveKind.Bezier; c1x = (float)a; c1y = (float)b; c2x = (float)c; c2y = (float)d;
                    return;
                }
                throw E("CURVE_INVALID", cp, "curve 必须是 \"stepped\" 或 [cx1,cy1,cx2,cy2]。");
            }

            private void CheckTime(double t, string path)
            {
                if (t < 0d || t > 86400d) throw E("VALUE_OUT_OF_RANGE", path, "time 值域 [0, 86400] 秒：" + t);
            }

            private void CheckDuplicateKeys(JsonElement e, string path)
            {
                switch (e.ValueKind)
                {
                    case JsonValueKind.Object:
                    {
                        var seen = new HashSet<string>(StringComparer.Ordinal);
                        foreach (JsonProperty p in e.EnumerateObject())
                        {
                            string cp = Child(path, p.Name);
                            if (!seen.Add(p.Name)) throw E("DUPLICATE_KEY", cp, "JSON 对象出现重复键：" + p.Name);
                            CheckDuplicateKeys(p.Value, cp);
                        }
                        break;
                    }
                    case JsonValueKind.Array:
                    {
                        int i = 0;
                        foreach (JsonElement item in e.EnumerateArray()) { CheckDuplicateKeys(item, path + "[" + i + "]"); i++; }
                        break;
                    }
                }
            }

            private void CheckAllowed(JsonElement obj, string path, string[] allowed, string[]? p2 = null)
            {
                foreach (JsonProperty p in obj.EnumerateObject())
                {
                    bool ok = false;
                    for (int i = 0; i < allowed.Length; i++) if (allowed[i] == p.Name) { ok = true; break; }
                    if (ok) continue;
                    string cp = Child(path, p.Name);
                    if (p2 != null)
                    {
                        for (int i = 0; i < p2.Length; i++) if (p2[i] == p.Name)
                            throw E("P2_NOT_SUPPORTED", cp, "P2 字段在 P1 必须显式报错：" + p.Name);
                    }
                    throw E("UNKNOWN_FIELD", cp, "未知字段：" + p.Name);
                }
            }

            private JsonElement Require(JsonElement obj, string name, string basePath)
            {
                if (obj.TryGetProperty(name, out JsonElement e)) return e;
                throw E("MISSING_FIELD", Child(basePath, name), "缺少必填字段：" + name);
            }

            private string ReadString(JsonElement e, string path)
            {
                if (e.ValueKind != JsonValueKind.String) throw E("TYPE_MISMATCH", path, "应为字符串。");
                return e.GetString()!;
            }

            private bool ReadBool(JsonElement e, string path)
            {
                if (e.ValueKind == JsonValueKind.True) return true;
                if (e.ValueKind == JsonValueKind.False) return false;
                throw E("TYPE_MISMATCH", path, "应为布尔 true/false。");
            }

            private double ReadNumber(JsonElement e, string path)
            {
                if (e.ValueKind != JsonValueKind.Number) throw E("TYPE_MISMATCH", path, "应为数字。");
                if (!e.TryGetDouble(out double v) || double.IsNaN(v) || double.IsInfinity(v))
                    throw E("NON_FINITE_NUMBER", path, "数字必须有限。");
                return v;
            }

            private int ReadInt(JsonElement e, string path)
            {
                if (e.ValueKind != JsonValueKind.Number) throw E("TYPE_MISMATCH", path, "应为 JSON 整数字面量。");
                string raw = e.GetRawText();
                for (int i = 0; i < raw.Length; i++)
                {
                    char c = raw[i];
                    if (c == '.' || c == 'e' || c == 'E') throw E("TYPE_MISMATCH", path, "整数必须是 JSON 整数字面量（不得用 1.0/1e2 代替）：" + raw);
                }
                if (!e.TryGetInt32(out int v)) throw E("VALUE_OUT_OF_RANGE", path, "整数超出 Int32 范围：" + raw);
                return v;
            }

            private float OptionalNumber(JsonElement obj, string prop, string basePath, float def, double min, double max)
            {
                if (!obj.TryGetProperty(prop, out JsonElement e)) return def;
                string p = Child(basePath, prop);
                double v = ReadNumber(e, p);
                if (v < min || v > max) throw E("VALUE_OUT_OF_RANGE", p, "值超出值域 [" + min + ", " + max + "]：" + v);
                return (float)v;
            }

            private float OptionalAngle(JsonElement obj, string prop, string basePath, float defRadians)
            {
                if (!obj.TryGetProperty(prop, out JsonElement e)) return defRadians;
                string p = Child(basePath, prop);
                double v = ReadNumber(e, p);
                if (v < -360000d || v > 360000d) throw E("VALUE_OUT_OF_RANGE", p, "角度超出 [-360000, 360000] 度：" + v);
                return (float)(v * Math.PI / 180.0);
            }

            /// <summary>可选 [x,y] 二元数组（Physics gravity/wind）；缺省用 defX/defaultY。</summary>
            private void OptionalVector2(JsonElement obj, string prop, string basePath, float defX, float defY, double min, double max, out float x, out float y)
            {
                x = defX; y = defY;
                if (!obj.TryGetProperty(prop, out JsonElement e)) return;
                string p = Child(basePath, prop);
                if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() != 2)
                    throw E("TYPE_MISMATCH", p, prop + " 必须是 [x,y] 两元数组。");
                double vx = ReadNumber(e[0], p + "[0]");
                double vy = ReadNumber(e[1], p + "[1]");
                if (vx < min || vx > max) throw E("VALUE_OUT_OF_RANGE", p + "[0]", "分量超出值域 [" + min + ", " + max + "]：" + vx);
                if (vy < min || vy > max) throw E("VALUE_OUT_OF_RANGE", p + "[1]", "分量超出值域 [" + min + ", " + max + "]：" + vy);
                x = (float)vx; y = (float)vy;
            }

            private Color ReadColor(JsonElement e, string path)
            {
                string s = ReadString(e, path);
                if (s.Length != 8) throw E("VALUE_OUT_OF_RANGE", path, "颜色必须是 8 位 rrggbbaa：" + s);
                int r = ParseHexByte(s, 0, path);
                int g = ParseHexByte(s, 2, path);
                int b = ParseHexByte(s, 4, path);
                int a = ParseHexByte(s, 6, path);
                return new Color((byte)r, (byte)g, (byte)b, (byte)a);
            }

            private int ParseHexByte(string s, int start, string path)
            {
                int v = 0;
                for (int i = start; i < start + 2; i++)
                {
                    char c = s[i];
                    int d;
                    if (c >= '0' && c <= '9') d = c - '0';
                    else if (c >= 'a' && c <= 'f') d = c - 'a' + 10;
                    else if (c >= 'A' && c <= 'F') d = c - 'A' + 10;
                    else throw E("VALUE_OUT_OF_RANGE", path, "颜色含非十六进制字符：" + s);
                    v = (v << 4) | d;
                }
                return v;
            }

            private void ValidateName(string name, string path, string what)
            {
                if (string.IsNullOrEmpty(name)) throw E("VALUE_OUT_OF_RANGE", path, what + "不得为空。");
                if (name.Length > 128) throw E("VALUE_OUT_OF_RANGE", path, what + "长度不得超过 128：" + name);
                for (int i = 0; i < name.Length; i++) if (char.IsControl(name[i])) throw E("VALUE_OUT_OF_RANGE", path, what + "不得含控制字符。");
                if (char.IsWhiteSpace(name[0]) || char.IsWhiteSpace(name[name.Length - 1])) throw E("VALUE_OUT_OF_RANGE", path, what + "不得有首尾空白。");
            }

            private void ValidateEventName(string name, string path)
            {
                if (string.IsNullOrEmpty(name) || !EventNameRegex.IsMatch(name)) throw E("EVENT_NAME_INVALID", path, "事件名必须匹配 ^[A-Za-z_][A-Za-z0-9_]{0,63}$：" + name);
                if (CSharpKeywords.Contains(name)) throw E("EVENT_NAME_INVALID", path, "事件名不得为 C# 保留字：" + name);
            }
        }
    }
}
