using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace StoneEngine.SpineImport;

/// <summary>Spine 4.2 二进制 .skel → Spine 4.2 风格 JSON 的转换结果（纯数据；不写盘）。</summary>
public sealed class SpineBinaryConversionResult
{
    public string? Json { get; init; }
    public string? Error { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public bool Success => Json != null && Error == null;
}

public sealed class SpineBinaryFormatException : Exception
{
    public string Code { get; }
    public SpineBinaryFormatException(string code, string message) : base(message) { Code = code; }
}

/// <summary>
/// 自研 Spine 4.2 二进制 <c>.skel</c> → 4.2 风格 JSON 转换器（不依赖官方 Spine Runtime）。
/// JSON 交给既有 <see cref="SpineJsonImporter"/> 完成 Y 镜像/校验/Stone 输出。
/// 覆盖以 Spineboy essential 为锚点的核心子集：header/strings/bones/slots/skins(region|bbox|mesh|point|path)/
/// events/animations(attachment, color, bone rotate/translate/scale/shear/inherit, drawOrder, event)。
/// 约束/物理/变形等 unsupported 项会给出明确 ERROR（不静默降级）。
/// </summary>
public static class SpineBinaryToJson
{
    private static readonly JsonSerializerOptions OutputOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    /// <summary>按文件开头的非空白字符判断：JSON 文本以 '{' 开始；其余按 Spine 二进制处理。</summary>
    public static bool LooksLikeBinary(byte[] data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            byte b = data[i];
            if (b == 0xEF || b == 0xBB || b == 0xBF || b == (byte)' ' || b == (byte)'\t' || b == (byte)'\r' || b == (byte)'\n') continue;
            return b != (byte)'{';
        }
        return false;
    }

    /// <summary>把 "4.2.22"/"4.2" 归一化为 minor 字符串 "4.2"；非法返回 null。</summary>
    public static string? NormalizeVersion(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        string[] parts = v!.Trim().Split('.');
        if (parts.Length < 2 || !int.TryParse(parts[0], out _) || !int.TryParse(parts[1], out _)) return null;
        return parts[0] + "." + parts[1];
    }

    public static SpineBinaryConversionResult ConvertFile(string path, string? expectedVersion = null)
    {
        try { return Convert(File.ReadAllBytes(path), path, expectedVersion); }
        catch (Exception ex) { return new SpineBinaryConversionResult { Error = ex.GetType().Name + ": " + ex.Message }; }
    }

    public static SpineBinaryConversionResult Convert(byte[] data, string sourceName, string? expectedVersion = null)
    {
        var warnings = new List<string>();
        try
        {
            var reader = new Reader(data, sourceName, warnings, expectedVersion);
            JsonObject root = reader.ReadRoot();
            string json = root.ToJsonString(OutputOptions);
            return new SpineBinaryConversionResult { Json = json, Warnings = warnings };
        }
        catch (Exception ex)
        {
            return new SpineBinaryConversionResult { Error = ex is SpineBinaryFormatException sbe ? sbe.Code + ": " + sbe.Message : ex.GetType().Name + ": " + ex.Message, Warnings = warnings };
        }
    }

    private sealed class Reader
    {
        private readonly byte[] _d;
        private readonly string _src;
        private readonly List<string> _warnings;
        private readonly string? _expectedVersion;
        private int _minor = 2;
        private int _p;
        private string[] _strings = Array.Empty<string>();
        private string[] _bones = Array.Empty<string>();
        private string[] _slots = Array.Empty<string>();
        private readonly List<string> _boneNames = new();
        private readonly List<string> _slotNames = new();
        private readonly List<string> _ikNames = new();
        private readonly List<string> _trNames = new();
        private readonly List<string> _pathNames = new();
        private readonly List<string> _u43ConstraintNames = new();
        private readonly List<string> _physicsNames = new();
        private readonly List<JsonObject> _sliderJson = new();
        private readonly List<string> _animationNames = new();
        private readonly Dictionary<string, (int VertexCount, bool Weighted, int DeformLength, int WorldLength)> _meshMeta = new();
        private readonly HashSet<string> _skippedAttachmentKeys = new();
        private (int VertexCount, bool Weighted, int DeformLength, int WorldLength)? _lastMesh;

        public Reader(byte[] data, string sourceName, List<string> warnings, string? expectedVersion = null)
        {
            _d = data; _src = sourceName; _warnings = warnings;
            _expectedVersion = NormalizeVersion(expectedVersion);
        }

        private SpineBinaryFormatException Err(string code, string msg)
            => new(code, msg + "（offset " + _p + "）");

        private byte U8() { if (_p >= _d.Length) throw Err("BINARY_EOF", "读取越界"); return _d[_p++]; }
        private sbyte I8() => unchecked((sbyte)U8());
        private int I32() { if (_p + 4 > _d.Length) throw Err("BINARY_EOF", "读取 int32 越界"); int v = BinaryPrimitives.ReadInt32BigEndian(_d.AsSpan(_p)); _p += 4; return v; }
        private float F32() { if (_p + 4 > _d.Length) throw Err("BINARY_EOF", "读取 float 越界"); float v = BinaryPrimitives.ReadSingleBigEndian(_d.AsSpan(_p)); _p += 4; return v; }
        private bool Bool() => U8() != 0;

        private int VarInt(bool optimizePositive = true)
        {
            int b = U8();
            int result = b & 0x7F;
            if ((b & 0x80) != 0)
            {
                b = U8(); result |= (b & 0x7F) << 7;
                if ((b & 0x80) != 0)
                {
                    b = U8(); result |= (b & 0x7F) << 14;
                    if ((b & 0x80) != 0)
                    {
                        b = U8(); result |= (b & 0x7F) << 21;
                        if ((b & 0x80) != 0) { b = U8(); result |= (b & 0x7F) << 28; }
                    }
                }
            }
            return optimizePositive ? result : unchecked((int)((uint)result >> 1) ^ -(result & 1));
        }

        private string? Str()
        {
            int byteCount = VarInt();
            if (byteCount == 0) return null;
            if (byteCount == 1) return "";
            int len = byteCount - 1;
            if (len < 0 || _p + len > _d.Length) throw Err("BINARY_EOF", "字符串读取越界");
            string s = Encoding.UTF8.GetString(_d, _p, len);
            _p += len;
            return s;
        }

        private string? StrRef()
        {
            int idx = VarInt();
            if (idx == 0) return null;
            if (idx < 1 || idx > _strings.Length) throw Err("BINARY_STRING_REF", "字符串表索引越界：" + idx);
            return _strings[idx - 1];
        }

        private string Name(string? s, string fallback)
            => string.IsNullOrEmpty(s) ? fallback : s!;

        private static string Hex8(int v) => unchecked((uint)v).ToString("x8", CultureInfo.InvariantCulture);
        private static string Hex6(int v) => (unchecked((uint)v) & 0xFFFFFFu).ToString("x6", CultureInfo.InvariantCulture);
        private static string Num(float v) => v.ToString("R", CultureInfo.InvariantCulture);
        private static JsonValue J(double v) => JsonValue.Create(v);
        private static JsonValue J(float v) => JsonValue.Create((double)v);

        private static string InheritName(int v) => v switch
        {
            0 => "normal", 1 => "onlyTranslation", 2 => "noRotationOrReflection", 3 => "noScale", 4 => "noScaleOrReflection",
            _ => "normal",
        };

        private static string BlendName(int v) => v switch { 1 => "additive", 2 => "multiply", 3 => "screen", _ => "normal" };

        public JsonObject ReadRoot()
        {
            _sliderJson.Clear(); _animationNames.Clear();
            int low = I32(), high = I32();
            string version = Str() ?? throw Err("MISSING_VERSION", "缺少 Spine 版本字符串");
            string? actualMinor = NormalizeVersion(version);
            if (_expectedVersion != null && !string.Equals(actualMinor, _expectedVersion, StringComparison.Ordinal))
                throw Err("SPINE_VERSION_MISMATCH", "选择的 Spine 版本为 " + _expectedVersion + "，但文件头为 " + version + "（" + actualMinor + "）。请选择与导出文件一致的版本");
            if (actualMinor is not ("4.0" or "4.1" or "4.2" or "4.3"))
                throw Err("UNSUPPORTED_BINARY_VERSION", "当前二进制转换器仅支持 Spine 4.0 / 4.1 / 4.2 / 4.3，输入版本为 " + version);
            _minor = actualMinor switch { "4.0" => 0, "4.1" => 1, "4.2" => 2, _ => 3 };
            float x = F32(), y = F32(), width = F32(), height = F32();
            if (_minor >= 2) _ = F32(); // referenceScale（4.2 起；4.0/4.1 无）
            bool nonessential = Bool();
            _nonessential = nonessential;
            float fps = 30f; string? images = null, audio = null;
            if (nonessential) { fps = F32(); images = Str(); audio = Str(); }

            int stringCount = VarInt();
            var strings = new string[stringCount];
            for (int i = 0; i < stringCount; i++) strings[i] = Str() ?? throw Err("BINARY_STRING_TABLE", "字符串表含空字符串");
            _strings = strings;

            var skeleton = new JsonObject
            {
                ["spine"] = version,
                ["hash"] = ((uint)high).ToString("x8", CultureInfo.InvariantCulture) + ((uint)low).ToString("x8", CultureInfo.InvariantCulture),
                ["x"] = J(x), ["y"] = J(y), ["width"] = J(width), ["height"] = J(height),
            };
            if (nonessential)
            {
                skeleton["fps"] = J(fps);
                if (!string.IsNullOrEmpty(images)) skeleton["images"] = images!;
                if (!string.IsNullOrEmpty(audio)) skeleton["audio"] = audio!;
            }

            // Bones.
            int boneCount = VarInt();
            var bones = new JsonArray();
            for (int i = 0; i < boneCount; i++)
            {
                string name = Str() ?? throw Err("BINARY_BONE", "bone name 为空");
                int parent = i == 0 ? -1 : VarInt();
                if (i > 0 && (parent < 0 || parent >= i)) throw Err("BINARY_BONE_PARENT", "bone 父索引非法：" + parent);
                float rot = F32(), bx = F32(), by = F32(), sx = F32(), sy = F32(), shx = F32(), shy = F32();
                int inherit; bool skinRequired; float len;
                if (_minor >= 3)
                {
                    // Spine 4.3：inherit 在 length 之前；nonessential 增加 iconSize/iconRotation/visible。
                    inherit = U8(); len = F32(); skinRequired = Bool();
                    if (nonessential) { I32(); Str(); F32(); F32(); Bool(); }
                }
                else
                {
                    len = F32();
                    if (_minor >= 2) { inherit = U8(); skinRequired = Bool(); if (nonessential) { I32(); Str(); Bool(); } }
                    else { inherit = VarInt(); skinRequired = Bool(); if (nonessential) I32(); }
                }
                var o = new JsonObject { ["name"] = name };
                if (i > 0) o["parent"] = bones[parent]!["name"]!.GetValue<string>();
                o["rotation"] = J(rot); o["x"] = J(bx); o["y"] = J(by);
                o["scaleX"] = J(sx); o["scaleY"] = J(sy); o["shearX"] = J(shx); o["shearY"] = J(shy); o["length"] = J(len);
                if (inherit != 0) o[_minor >= 2 ? "inherit" : "transform"] = InheritName(inherit);
                if (skinRequired) o["skin"] = true;
                bones.Add(o);
                _boneNames.Add(name);
            }
            _bones = _boneNames.ToArray();

            // Slots.
            int slotCount = VarInt();
            var slots = new JsonArray();
            for (int i = 0; i < slotCount; i++)
            {
                string name = Str() ?? throw Err("BINARY_SLOT", "slot name 为空");
                int boneIndex = VarInt();
                if (boneIndex < 0 || boneIndex >= _bones.Length) throw Err("BINARY_SLOT_BONE", "slot 引用的 bone 越界：" + boneIndex);
                int color = I32();
                int dark = I32();
                string? attachment = StrRef();
                int blend = VarInt();
                if (nonessential && _minor >= 2) Bool();
                var o = new JsonObject { ["name"] = name, ["bone"] = _bones[boneIndex] };
                if (color != unchecked((int)0xffffffff)) o["color"] = Hex8(color);
                if (dark != -1) o["dark"] = Hex6(dark);
                if (attachment != null) o["attachment"] = attachment;
                if (blend != 0) o["blend"] = BlendName(blend);
                slots.Add(o);
                _slotNames.Add(name);
            }
            _slots = _slotNames.ToArray();

            // Constraint data. 目前只读取/映射 IK（最常见）；其它类型非零则明确报错，避免静默丢语义。
            var iks = new JsonArray(); var trs = new JsonArray(); var paths = new JsonArray(); var physics43 = new JsonArray(); var sliders43 = new JsonArray();
            if (_minor >= 3)
            {
                int unifiedConstraintCount = VarInt();
                for (int ci = 0; ci < unifiedConstraintCount; ci++)
                {
                    string cname = Str() ?? throw Err("BINARY_CONSTRAINT43", "4.3 constraint name 为空");
                    int ctype = U8();
                    if (ctype == 0) // CONSTRAINT_IK
                    {
                        var ik43 = ReadIkConstraint43(ci, cname);
                        iks.Add(ik43); _ikNames.Add(cname); _u43ConstraintNames.Add(cname);
                    }
                    else if (ctype == 1) // CONSTRAINT_PATH
                    {
                        var p43 = ReadPathConstraint43(ci, cname);
                        paths.Add(p43); _pathNames.Add(cname); _u43ConstraintNames.Add(cname);
                    }
                    else if (ctype == 2) // CONSTRAINT_TRANSFORM（仅 canonical 同属性映射子集）
                    {
                        var tf43 = ReadTransformConstraint43(ci, cname);
                        trs.Add(tf43); _trNames.Add(cname); _u43ConstraintNames.Add(cname);
                    }
                    else if (ctype == 3) // CONSTRAINT_PHYSICS
                    {
                        var ph43 = ReadPhysicsConstraint43(ci, cname);
                        physics43.Add(ph43); _physicsNames.Add(cname); _u43ConstraintNames.Add(cname);
                    }
                    else if (ctype == 4) // CONSTRAINT_SLIDER
                    {
                        var sl43 = ReadSliderConstraint43(ci, cname);
                        sliders43.Add(sl43); _sliderJson.Add(sl43); _u43ConstraintNames.Add(cname);
                    }
                    else throw Err("UNSUPPORTED_BINARY_FEATURE", "Spine 4.3 统一约束类型 " + ctype + "（" + cname + "）暂未支持二进制转换（已支持 IK=0 / Path=1 / Transform=2 / Physics=3 / Slider=4）。");
                }
            }
            else
            {
                int ikCount = VarInt();
                for (int i = 0; i < ikCount; i++) { var ik = ReadIkConstraint(); iks.Add(ik); _ikNames.Add(ik["name"]!.GetValue<string>()); }
                int trCount = VarInt();
                for (int i = 0; i < trCount; i++) { var tr = ReadTransformConstraint(); trs.Add(tr); _trNames.Add(tr["name"]!.GetValue<string>()); }
                int pathCount = VarInt();
                for (int i = 0; i < pathCount; i++) { var pc = ReadPathConstraint(); paths.Add(pc); _pathNames.Add(pc["name"]!.GetValue<string>()); }
                if (_minor >= 2)
                {
                    int physicsCount = VarInt();
                    if (physicsCount > 0) throw Err("UNSUPPORTED_BINARY_FEATURE", "Spine 4.2 physics 约束（" + physicsCount + " 项）暂不支持二进制转换（请用 JSON 导入或 --best-effort 的既有路径）");
                }
            }

            // Skins.
            var skins = new JsonArray();
            int defaultSlotCount = VarInt();
            if (defaultSlotCount > 0)
            {
                var atts = ReadSkinSlots(defaultSlotCount, isDefault: true);
                skins.Add(new JsonObject { ["name"] = "default", ["attachments"] = atts });
            }
            int skinCount = VarInt();
            for (int i = 0; i < skinCount; i++)
            {
                string skinName = (_minor >= 2 ? Str() : StrRef()) ?? throw Err("BINARY_SKIN", "skin name 为空");
                if (_minor >= 2 && nonessential) I32();
                if (_minor >= 3)
                {
                    // 4.3：非 default 皮肤 = name, color?, bones[], constraints[], slots[]
                    int sb3 = VarInt(); for (int j = 0; j < sb3; j++) VarInt();
                    int sc3 = VarInt(); for (int j = 0; j < sc3; j++) VarInt();
                    int slotCount3 = VarInt();
                    var atts3 = ReadSkinSlots(slotCount3, isDefault: false);
                    skins.Add(new JsonObject { ["name"] = skinName, ["attachments"] = atts3 });
                    continue;
                }
                int sb = VarInt(); for (int j = 0; j < sb; j++) VarInt();
                int sc1 = VarInt(); for (int j = 0; j < sc1; j++) VarInt();
                int sc2 = VarInt(); for (int j = 0; j < sc2; j++) VarInt();
                int sc3b = VarInt(); for (int j = 0; j < sc3b; j++) VarInt();
                if (_minor >= 2) { int sc4 = VarInt(); for (int j = 0; j < sc4; j++) VarInt(); }
                int sc = VarInt();
                var atts = ReadSkinSlots(sc, isDefault: false);
                skins.Add(new JsonObject { ["name"] = skinName, ["attachments"] = atts });
            }

            // Linked meshes are read inline; our ReadAttachment throws on linkedmesh (existing importer unsupported), so nothing left to resolve here.

            // Events.
            int eventCount = VarInt();
            var events = new JsonObject();
            var eventDefs = new List<(string Name, string? Audio, int IntValue, float FloatValue, string? StringValue)>();
            for (int i = 0; i < eventCount; i++)
            {
                string ename = (_minor >= 2 ? Str() : StrRef()) ?? throw Err("BINARY_EVENT", "event name 为空");
                int intVal = VarInt(false);
                float floatVal = F32();
                string? stringVal = Str();
                string? audioPath = Str();
                if (!string.IsNullOrEmpty(audioPath)) { F32(); F32(); }
                var eo = new JsonObject();
                if (intVal != 0) eo["int"] = intVal;
                if (floatVal != 0f) eo["float"] = J(floatVal);
                if (stringVal != null) eo["string"] = stringVal;
                events[ename] = eo;
                eventDefs.Add((ename, audioPath, intVal, floatVal, stringVal));
            }

            // Animations.
            int animCount = VarInt();
            var anims = new JsonObject();
            for (int i = 0; i < animCount; i++)
            {
                string aname = Str() ?? throw Err("BINARY_ANIMATION", "animation name 为空");
                _curAnim = aname;
                anims[aname] = ReadAnimation(aname, eventDefs);
                _animationNames.Add(aname);
            }
            for (int si = 0; si < _sliderJson.Count; si++)
            {
                int ai = VarInt();
                if (ai < 0 || ai >= _animationNames.Count) throw Err("BINARY_SLIDER_ANIMATION", "4.3 Slider animation 索引越界：" + ai + " / " + _animationNames.Count);
                _sliderJson[si]["animation"] = _animationNames[ai];
            }

            var root = new JsonObject
            {
                ["skeleton"] = skeleton,
                ["bones"] = bones,
                ["slots"] = slots,
                ["skins"] = skins,
                ["events"] = events,
                ["animations"] = anims,
            };
            if (iks.Count > 0) root["ik"] = iks;
            if (trs.Count > 0) root["transform"] = trs;
            if (paths.Count > 0) root["path"] = paths;
            if (physics43.Count > 0) root["physics"] = physics43;
            if (sliders43.Count > 0) root["slider"] = sliders43;
            return root;
        }

        // ==================== Constraint data (IK only initially) ====================

        private double ClampMixSigned(double v, string cname, string field)
        {
            if (v < -1d || v > 1d)
            {
                _warnings.Add("约束 " + cname + "." + field + " 的 mix=" + v.ToString("0.###", CultureInfo.InvariantCulture) + " 超出 [-1,1]；已截断。");
                return v < -1d ? -1d : 1d;
            }
            return v;
        }

        private double ClampMix(double v, string cname, string field)
        {
            if (v < 0d || v > 1d)
            {
                _warnings.Add("约束 " + cname + "." + field + " 的 mix=" + v.ToString("0.###", CultureInfo.InvariantCulture) + " 超出 Stone 支持 [0,1]；Spine 4.2 的负 mix（反向混合）不支持，已截断为 " + (v < 0d ? "0" : "1"));
                return v < 0d ? 0d : 1d;
            }
            return v;
        }

        private JsonObject ReadIkConstraint()
        {
            string name = Str() ?? throw Err("BINARY_IK", "IK name 为空");
            int order = VarInt();
            var bones = new JsonArray();
            int target; bool skinRequired; double mix; double softness; bool bendPositive, compress, stretch, uniform; int nn;
            if (_minor >= 2)
            {
                nn = VarInt();
                for (int i = 0; i < nn; i++) { int bi = VarInt(); CheckBone(bi); bones.Add(_bones[bi]); }
                target = VarInt(); CheckBone(target);
                int flags = U8();
                skinRequired = (flags & 1) != 0;
                bendPositive = (flags & 2) != 0;
                compress = (flags & 4) != 0; stretch = (flags & 8) != 0; uniform = (flags & 16) != 0;
                mix = (flags & 32) != 0 ? ((flags & 64) != 0 ? F32() : 1d) : 1d;
                softness = (flags & 128) != 0 ? F32() : 0d;
            }
            else
            {
                skinRequired = Bool();
                nn = VarInt();
                for (int i = 0; i < nn; i++) { int bi = VarInt(); CheckBone(bi); bones.Add(_bones[bi]); }
                target = VarInt(); CheckBone(target);
                mix = F32(); softness = F32();
                bendPositive = I8() > 0; compress = Bool(); stretch = Bool(); uniform = Bool();
            }
            mix = ClampMix(mix, name, "mix");
            var o = new JsonObject { ["name"] = name, ["order"] = order, ["bones"] = bones, ["target"] = _bones[target] };
            o["mix"] = J(mix); o["bendPositive"] = bendPositive;
            if (compress) o["compress"] = true;
            if (stretch) o["stretch"] = true;
            if (uniform) o["uniform"] = true;
            o["softness"] = J(softness);
            if (skinRequired) o["skin"] = true;
            return o;
        }

        /// <summary>2026-12-21：Spine 4.3 统一约束 IK（type=0）→ 旧 JSON ik[]，用 order=统一约束序号；动画索引仍按 _ikNames（仅全 IK 时一致）。</summary>
        private JsonObject ReadIkConstraint43(int order, string name)
        {
            var bones = new JsonArray();
            int nn = VarInt();
            for (int i = 0; i < nn; i++) { int bi = VarInt(); CheckBone(bi); bones.Add(_bones[bi]); }
            int target = VarInt(); CheckBone(target);
            int flags = U8();
            bool skinRequired = (flags & 1) != 0;
            int scaleYMode = (flags & 2) != 0 ? U8() : 0;
            bool bendPositive = (flags & 4) == 0; // 4.3: bit4 = bendDirection negative
            bool compress = (flags & 8) != 0, stretch = (flags & 16) != 0;
            double mix = (flags & 32) != 0 ? ((flags & 64) != 0 ? F32() : 1d) : 1d;
            double softness = (flags & 128) != 0 ? F32() : 0d;
            mix = ClampMix(mix, name, "mix");
            bool uniform = scaleYMode == 1;
            if (scaleYMode > 2) { _warnings.Add("4.3 IK " + name + " 的 scaleYMode=" + scaleYMode + " 未知，已按 None 处理"); scaleYMode = 0; uniform = false; }
            var o = new JsonObject { ["name"] = name, ["order"] = order, ["bones"] = bones, ["target"] = _bones[target] };
            o["mix"] = J(mix); o["bendPositive"] = bendPositive;
            if (compress) o["compress"] = true;
            if (stretch) o["stretch"] = true;
            if (uniform) o["uniform"] = true;
            if (scaleYMode != 0) o["scaleYMode"] = scaleYMode;
            o["softness"] = J(softness);
            if (skinRequired) o["skin"] = true;
            return o;
        }

        /// <summary>2026-12-21：Spine 4.3 统一约束 Transform（type=2）完整 From/To 模型 → 旧 JSON + properties/flags（importer 按 Y 镜像）。</summary>
        private JsonObject ReadTransformConstraint43(int order, string name)
        {
            var bones = new JsonArray();
            int nn = VarInt();
            for (int i = 0; i < nn; i++) { int bi = VarInt(); CheckBone(bi); bones.Add(_bones[bi]); }
            int source = VarInt(); CheckBone(source);
            int flags = U8();
            bool skinRequired = (flags & 1) != 0;
            bool localSource = (flags & 2) != 0, localTarget = (flags & 4) != 0, additive = (flags & 8) != 0, clamp = (flags & 16) != 0;
            int fromCount = flags >> 5;
            var props = new JsonArray();
            for (int f = 0; f < fromCount; f++)
            {
                int ft = U8();
                if (ft > 5) throw Err("UNSUPPORTED_BINARY_FEATURE", "4.3 Transform " + name + " 含未知 From 属性类型 " + ft + "（仅支持 0..5）");
                double fo = F32();
                int tn = U8();
                var tos = new JsonArray();
                for (int t = 0; t < tn; t++)
                {
                    int tt = U8();
                    if (tt > 5) throw Err("UNSUPPORTED_BINARY_FEATURE", "4.3 Transform " + name + " 含未知 To 属性类型 " + tt + "（仅支持 0..5）");
                    double tof = F32(), tomax = F32(), tosc = F32();
                    tos.Add(new JsonObject { ["to"] = tt, ["offset"] = J(tof), ["max"] = J(tomax), ["scale"] = J(tosc) });
                }
                props.Add(new JsonObject { ["from"] = ft, ["offset"] = J(fo), ["to"] = tos });
            }
            int offFlags = U8();
            var offs = new double[6];
            for (int k = 0; k < 6; k++) if ((offFlags & (1 << k)) != 0) offs[k] = F32();
            int mixFlags = U8();
            var mixes = new double[6];
            for (int k = 0; k < 6; k++) if ((mixFlags & (1 << k)) != 0) mixes[k] = F32();
            for (int k = 0; k < 6; k++) mixes[k] = ClampMixSigned(mixes[k], name, "mix" + k);
            var o = new JsonObject { ["name"] = name, ["order"] = order, ["target"] = _bones[source], ["bones"] = bones };
            if (offs[0] != 0d) o["rotation"] = J(offs[0]);
            if (offs[1] != 0d) o["x"] = J(offs[1]);
            if (offs[2] != 0d) o["y"] = J(offs[2]);
            if (offs[3] != 0d) o["scaleX"] = J(offs[3]);
            if (offs[4] != 0d) o["scaleY"] = J(offs[4]);
            if (offs[5] != 0d) o["shearY"] = J(offs[5]);
            o["mixRotate"] = J(mixes[0]); o["mixX"] = J(mixes[1]); o["mixY"] = J(mixes[2]);
            o["mixScaleX"] = J(mixes[3]); o["mixScaleY"] = J(mixes[4]); o["mixShearY"] = J(mixes[5]);
            o["localSource"] = localSource; o["localTarget"] = localTarget; o["additive"] = additive; o["clamp"] = clamp;
            o["properties"] = props;
            if (localSource && localTarget) o["local"] = true;
            if (additive) o["relative"] = true;
            if (skinRequired) o["skin"] = true;
            return o;
        }

        /// <summary>2026-12-21：Spine 4.3 统一约束 Physics（type=3）→ 旧 JSON physics[]（Stone 自研单骨弹簧子集；volume/global 仅警告）。</summary>
        private JsonObject ReadPhysicsConstraint43(int order, string name)
        {
            int bone = VarInt(); CheckBone(bone);
            int flags = U8();
            bool skinRequired = (flags & 1) != 0;
            double x = (flags & 2) != 0 ? F32() : 0d;
            double y = (flags & 4) != 0 ? F32() : 0d;
            double rotate = (flags & 8) != 0 ? F32() : 0d;
            double scaleX = 0d; int scaleYMode = 0;
            if ((flags & 16) != 0)
            {
                scaleX = F32();
                if (scaleX < -2) { scaleYMode = 2; scaleX = -2 - scaleX; }
                else if (scaleX < 0) { scaleYMode = 1; scaleX = -1 - scaleX; }
            }
            double shearX = (flags & 32) != 0 ? F32() : 0d;
            double limit = (flags & 64) != 0 ? F32() : 5000d;
            int fps = U8(); // step = 1 / fps
            double inertia = F32(), strength = F32(), damping = F32();
            double massInverse = (flags & 128) != 0 ? F32() : 1d;
            double wind = F32(), gravity = F32();
            int flags2 = U8();
            bool anyGlobal = (flags2 & 127) != 0;
            double mix = (flags2 & 128) != 0 ? F32() : 1d;
            if (scaleYMode != 0) _warnings.Add("4.3 Physics " + name + " 的 scaleYMode=" + scaleYMode + " 暂不支持（Stone 物理仅 ScaleX 通道）；已按普通 scaleX 导入");
            if (anyGlobal) _warnings.Add("4.3 Physics " + name + " 含 *Global 时间轴开关，Stone 物理不支持；已忽略该开关");
            var o = new JsonObject { ["type"] = "physics", ["name"] = name, ["order"] = order, ["bone"] = _bones[bone] };
            if (x != 0d) o["x"] = J(x);
            if (y != 0d) o["y"] = J(y);
            if (rotate != 0d) o["rotate"] = J(rotate);
            if (scaleX != 0d) o["scaleX"] = J(scaleX);
            if (shearX != 0d) o["shearX"] = J(shearX);
            o["strength"] = J(strength); o["damping"] = J(damping); o["inertia"] = J(inertia);
            o["mass"] = J(massInverse); o["mix"] = J(mix); o["limit"] = J(limit);
            if (fps > 0) o["fps"] = fps;
            o["wind"] = J(wind); o["gravity"] = J(gravity);
            if (skinRequired) o["skin"] = true;
            return o;
        }

        /// <summary>2026-12-21：Spine 4.3 统一约束 Path（type=1）→ 旧 JSON path[]；4.3 flags 位布局不同，mixY 忽略并警告。</summary>
        private JsonObject ReadPathConstraint43(int order, string name)
        {
            var bones = new JsonArray();
            int nn = VarInt();
            for (int i = 0; i < nn; i++) { int bi = VarInt(); CheckBone(bi); bones.Add(_bones[bi]); }
            int target = VarInt();
            if (target < 0 || target >= _slots.Length) throw Err("BINARY_PATHCON_TARGET", "path constraint target slot 越界");
            int flags = U8();
            bool skinRequired = (flags & 1) != 0;
            int positionMode = (flags >> 1) & 1;
            int spacingMode = (flags >> 2) & 3;
            int rotateMode = (flags >> 4) & 3;
            double rotation = (flags & 128) != 0 ? F32() : 0d;
            double position = F32(), spacing = F32(), mixRotate = F32(), mixX = F32(), mixY = F32();
            if (Math.Abs(mixX - mixY) > 1e-6)
                _warnings.Add("4.3 path 约束 " + name + " 的 mixX/mixY 不同；Stone 只有 translateMix，已近似取 mixX");
            mixRotate = ClampMix(mixRotate, name, "rotateMix"); mixX = ClampMix(mixX, name, "translateMix");
            var o = new JsonObject { ["name"] = name, ["order"] = order, ["bones"] = bones, ["target"] = _slots[target] };
            o["positionMode"] = positionMode == 1 ? "percent" : "fixed";
            o["spacingMode"] = spacingMode switch { 1 => "length", 2 => "percent", _ => "fixed" };
            o["rotateMode"] = rotateMode switch { 1 => "chain", 2 => "chainScale", _ => "tangent" };
            if (rotation != 0d) o["rotation"] = J(rotation);
            o["position"] = J(position); o["spacing"] = J(spacing);
            o["rotateMix"] = J(mixRotate); o["translateMix"] = J(mixX);
            if (skinRequired) o["skin"] = true;
            return o;
        }

        private JsonObject ReadTransformConstraint()
        {
            string name = Str() ?? throw Err("BINARY_TRANSFORM", "transform constraint name 为空");
            int order = VarInt();
            var bones = new JsonArray();
            int target; bool skinRequired, local = false, relative = false; int nn;
            double rotation = 0d, x = 0d, y = 0d, scaleX = 0d, scaleY = 0d, shearY = 0d;
            double mixRotate = 1d, mixX = 1d, mixY = 1d, mixScaleX = 1d, mixScaleY = 1d, mixShearY = 1d;
            if (_minor >= 2)
            {
                nn = VarInt();
                for (int i = 0; i < nn; i++) { int bi = VarInt(); CheckBone(bi); bones.Add(_bones[bi]); }
                target = VarInt(); CheckBone(target);
                int flags = U8();
                skinRequired = (flags & 1) != 0; local = (flags & 2) != 0; relative = (flags & 4) != 0;
                if ((flags & 8) != 0) rotation = F32();
                if ((flags & 16) != 0) x = F32();
                if ((flags & 32) != 0) y = F32();
                if ((flags & 64) != 0) scaleX = F32();
                if ((flags & 128) != 0) scaleY = F32();
                int flags2 = U8();
                if ((flags2 & 1) != 0) shearY = F32();
                if ((flags2 & 2) != 0) mixRotate = F32();
                if ((flags2 & 4) != 0) mixX = F32();
                if ((flags2 & 8) != 0) mixY = F32();
                if ((flags2 & 16) != 0) mixScaleX = F32();
                if ((flags2 & 32) != 0) mixScaleY = F32();
                if ((flags2 & 64) != 0) mixShearY = F32();
            }
            else
            {
                skinRequired = Bool();
                nn = VarInt();
                for (int i = 0; i < nn; i++) { int bi = VarInt(); CheckBone(bi); bones.Add(_bones[bi]); }
                target = VarInt(); CheckBone(target);
                local = Bool(); relative = Bool();
                rotation = F32(); x = F32(); y = F32(); scaleX = F32(); scaleY = F32(); shearY = F32();
                mixRotate = F32(); mixX = F32(); mixY = F32(); mixScaleX = F32(); mixScaleY = F32(); mixShearY = F32();
            }
            // 2026-12-20：六 mix 精确输出（允许 [-1,1] 负 mix；不再近似合并/截断）。
            mixRotate = ClampMixSigned(mixRotate, name, "mixRotate"); mixX = ClampMixSigned(mixX, name, "mixX"); mixY = ClampMixSigned(mixY, name, "mixY");
            mixScaleX = ClampMixSigned(mixScaleX, name, "mixScaleX"); mixScaleY = ClampMixSigned(mixScaleY, name, "mixScaleY"); mixShearY = ClampMixSigned(mixShearY, name, "mixShearY");
            var o = new JsonObject { ["name"] = name, ["order"] = order, ["target"] = _bones[target], ["bones"] = bones };
            if (rotation != 0d) o["rotation"] = J(rotation);
            if (x != 0d) o["x"] = J(x); if (y != 0d) o["y"] = J(y);
            if (scaleX != 0d) o["scaleX"] = J(scaleX); if (scaleY != 0d) o["scaleY"] = J(scaleY);
            if (shearY != 0d) o["shearY"] = J(shearY);
            o["mixRotate"] = J(mixRotate); o["mixX"] = J(mixX); o["mixY"] = J(mixY); o["mixScaleX"] = J(mixScaleX); o["mixScaleY"] = J(mixScaleY); o["mixShearY"] = J(mixShearY);
            if (local) o["local"] = true; if (relative) o["relative"] = true; if (skinRequired) o["skin"] = true;
            return o;
        }

        private JsonObject ReadPathConstraint()
        {
            string name = Str() ?? throw Err("BINARY_PATHCON", "path constraint name 为空");
            int order = VarInt();
            var bones = new JsonArray();
            bool skinRequired; int target, nn; int positionMode, spacingMode, rotateMode;
            double rotation, position, spacing, mixRotate, mixX, mixY;
            if (_minor >= 2)
            {
                skinRequired = Bool(); nn = VarInt();
                for (int i = 0; i < nn; i++) { int bi = VarInt(); CheckBone(bi); bones.Add(_bones[bi]); }
                target = VarInt();
                if (target < 0 || target >= _slots.Length) throw Err("BINARY_PATHCON_TARGET", "path constraint target slot 越界");
                int flags = U8();
                positionMode = flags & 1; spacingMode = (flags >> 1) & 3; rotateMode = (flags >> 3) & 3;
                rotation = (flags & 128) != 0 ? F32() : 0d;
                position = F32(); spacing = F32(); mixRotate = F32(); mixX = F32(); mixY = F32();
            }
            else
            {
                skinRequired = Bool(); nn = VarInt();
                for (int i = 0; i < nn; i++) { int bi = VarInt(); CheckBone(bi); bones.Add(_bones[bi]); }
                target = VarInt();
                if (target < 0 || target >= _slots.Length) throw Err("BINARY_PATHCON_TARGET", "path constraint target slot 越界");
                positionMode = VarInt(); spacingMode = VarInt(); rotateMode = VarInt();
                rotation = F32(); position = F32(); spacing = F32(); mixRotate = F32(); mixX = F32(); mixY = F32();
            }
            if (Math.Abs(mixX - mixY) > 1e-6)
                _warnings.Add("path 约束 " + name + " 的 mixX/mixY 不同；Stone/JsonImporter 只有 translateMix，已近似取 mixX");
            mixRotate = ClampMix(mixRotate, name, "rotateMix"); mixX = ClampMix(mixX, name, "translateMix");
            var o = new JsonObject { ["name"] = name, ["order"] = order, ["bones"] = bones, ["target"] = _slots[target] };
            o["positionMode"] = positionMode == 1 ? "percent" : "fixed";
            o["spacingMode"] = spacingMode switch { 1 => "length", 2 => "percent", _ => "fixed" };
            o["rotateMode"] = rotateMode switch { 1 => "chain", 2 => "chainScale", _ => "tangent" };
            if (rotation != 0d) o["rotation"] = J(rotation);
            o["position"] = J(position); o["spacing"] = J(spacing);
            o["rotateMix"] = J(mixRotate); o["translateMix"] = J(mixX);
            if (skinRequired) o["skin"] = true;
            return o;
        }

        private void CheckBone(int i) { if (i < 0 || i >= _bones.Length) throw Err("BINARY_BONE_REF", "bone 索引越界：" + i); }

        // ==================== Skins / attachments ====================

        private JsonObject ReadSkinSlots(int slotCount, bool isDefault)
        {
            var atts = new JsonObject();
            for (int i = 0; i < slotCount; i++)
            {
                int slotIndex = VarInt();
                if (slotIndex < 0 || slotIndex >= _slots.Length) throw Err("BINARY_SKIN_SLOT", "skin slot index 越界：" + slotIndex);
                int nn = VarInt();
                var slotAtts = new JsonObject();
                for (int j = 0; j < nn; j++)
                {
                    string attName = StrRef() ?? throw Err("BINARY_SKIN_ATT", "attachment name 为空");
                    _lastMesh = null;
                    JsonObject? att = _minor >= 2 ? ReadAttachment(attName) : ReadAttachmentLegacy(attName);
                    if (att != null) slotAtts[attName] = att;
                    if (isDefault && _lastMesh.HasValue && att != null && att["type"]?.GetValue<string>() == "mesh")
                        _meshMeta[_slots[slotIndex] + "\u0001" + attName] = _lastMesh.Value;
                }
                if (slotAtts.Count > 0) atts[_slots[slotIndex]] = slotAtts;
            }
            return atts;
        }

        private void SkipSequence()
        {
            _ = VarInt(); // count
            _ = VarInt(); // start
            _ = VarInt(); // digits
            _ = VarInt(); // setupIndex
        }

        private short I16() { if (_p + 2 > _d.Length) throw Err("BINARY_EOF", "读取 int16 越界"); short v = BinaryPrimitives.ReadInt16BigEndian(_d.AsSpan(_p)); _p += 2; return v; }

        private void SkipSequenceLegacy()
        {
            if (_minor < 1) return; // 4.1+ 才有 sequence
            if (!Bool()) return;
            _ = VarInt(); _ = VarInt(); _ = VarInt(); _ = VarInt();
            _warnings.Add("Spine 4.1 sequence 数据已读取但未使用（既有 importer 不支持 sequence；best-effort）");
        }

        private VertexData ReadVerticesLegacy(int vertexCount)
        {
            bool weighted = Bool();
            var v = new VertexData { VertexCount = vertexCount, Weighted = weighted };
            if (!weighted) { v.Flat = ReadFloats(vertexCount * 2); return v; }
            var bones = new List<int>(); var weights = new List<float>();
            for (int i = 0; i < vertexCount; i++)
            {
                int bc = VarInt(); if (bc < 0 || bc > 64) throw Err("BINARY_MESH_WEIGHTS", "顶点影响骨数量非法：" + bc);
                bones.Add(bc);
                for (int j = 0; j < bc; j++) { bones.Add(VarInt()); weights.Add(F32()); weights.Add(F32()); weights.Add(F32()); }
            }
            v.Bones = bones.ToArray(); v.Weights = weights.ToArray(); return v;
        }

        private int[] ReadShortArrayLegacy()
        {
            int n = VarInt(); if (n < 0) throw Err("BINARY_ARRAY", "short 数组长度非法：" + n);
            var a = new int[n]; for (int i = 0; i < n; i++) a[i] = I16(); return a;
        }

        private JsonObject? ReadAttachmentLegacy(string attachmentName)
        {
            string name = StrRef() ?? attachmentName;
            int type = U8();
            switch (type)
            {
                case 0: // Region
                {
                    string? path = StrRef();
                    float rotation = F32(), x = F32(), y = F32(), sx = F32(), sy = F32(), width = F32(), height = F32();
                    int color = I32();
                    SkipSequenceLegacy();
                    if (string.IsNullOrEmpty(path)) path = name;
                    var o = new JsonObject { ["type"] = "region" };
                    if (path != name) o["path"] = path!;
                    o["x"] = J(x); o["y"] = J(y); o["rotation"] = J(rotation); o["scaleX"] = J(sx); o["scaleY"] = J(sy);
                    o["width"] = J(width); o["height"] = J(height);
                    if (color != unchecked((int)0xffffffff)) o["color"] = Hex8(color);
                    return o;
                }
                case 1: // BoundingBox
                {
                    int vc = VarInt(); var v = ReadVerticesLegacy(vc); int color = _nonessential ? I32() : 0;
                    var o = new JsonObject { ["type"] = "boundingbox", ["vertices"] = v.ToFlatJson(), ["vertexCount"] = vc };
                    if (color != 0) o["color"] = Hex8(color);
                    return o;
                }
                case 2: // Mesh
                {
                    string? path = StrRef(); int color = I32(); int vc = VarInt();
                    var uvs = ReadFloats(vc * 2);
                    int[] tris = ReadShortArrayLegacy();
                    var v = ReadVerticesLegacy(vc);
                    int hullLength = VarInt();
                    SkipSequenceLegacy();
                    if (_nonessential) { _ = ReadShortArrayLegacy(); F32(); F32(); }
                    if (string.IsNullOrEmpty(path)) path = name;
                    _lastMesh = (vc, v.Weighted, v.Weighted ? v.Weights.Length / 3 * 2 : vc * 2, vc * 2);
                    var o = new JsonObject { ["type"] = "mesh" };
                    if (path != name) o["path"] = path!;
                    if (v.Weighted) o["weighted"] = true;
                    var ua = new JsonArray(); foreach (float u in uvs) ua.Add(J(u)); o["uvs"] = ua;
                    var ta = new JsonArray(); foreach (int t in tris) ta.Add(t); o["triangles"] = ta;
                    o["vertices"] = v.ToFlatJson();
                    if (hullLength > 0) o["hull"] = hullLength;
                    if (color != unchecked((int)0xffffffff)) o["color"] = Hex8(color);
                    return o;
                }
                case 3: // LinkedMesh（读取并交 importer 按 unsupported 处理）
                {
                    string? path = StrRef(); int color = I32(); _ = StrRef(); _ = StrRef(); _ = Bool();
                    SkipSequenceLegacy();
                    if (_nonessential) { F32(); F32(); }
                    if (string.IsNullOrEmpty(path)) path = name;
                    return new JsonObject { ["type"] = "linkedmesh" };
                }
                case 4: // Path
                {
                    bool closed = Bool(), constantSpeed = Bool(); int vc = VarInt(); var v = ReadVerticesLegacy(vc);
                    for (int i = 0; i < vc / 3; i++) F32();
                    int color = _nonessential ? I32() : 0;
                    var o = new JsonObject { ["type"] = "path", ["vertices"] = v.ToFlatJson(), ["vertexCount"] = vc };
                    if (closed) o["closed"] = true; if (constantSpeed) o["constantSpeed"] = true;
                    if (color != 0) o["color"] = Hex8(color);
                    return o;
                }
                case 5: // Point
                {
                    float rotation = F32(), x = F32(), y = F32(); int color = _nonessential ? I32() : 0;
                    var o = new JsonObject { ["type"] = "point", ["x"] = J(x), ["y"] = J(y), ["rotation"] = J(rotation) };
                    if (color != 0) o["color"] = Hex8(color);
                    return o;
                }
                case 6: // Clipping（读取并交 importer 按 unsupported 处理）
                {
                    _ = VarInt(); int vc = VarInt(); _ = ReadVerticesLegacy(vc); if (_nonessential) I32();
                    return new JsonObject { ["type"] = "clipping" };
                }
                default: throw Err("BINARY_ATTACHMENT_TYPE", "未知附件类型：" + type);
            }
        }

        private JsonObject? ReadAttachment(string attachmentName)
        {
            int flags = U8();
            string name = (flags & 8) != 0 ? (StrRef() ?? attachmentName) : attachmentName;
            int type = flags & 7;
            switch (type)
            {
                case 0: // Region
                {
                    string? path = (flags & 16) != 0 ? StrRef() : null;
                    int color = (flags & 32) != 0 ? I32() : unchecked((int)0xffffffff);
                    JsonObject? regionSeq = null;
                    if ((flags & 64) != 0) { int qc = VarInt(), qs = VarInt(), qd = VarInt(), qi = VarInt(); regionSeq = new JsonObject { ["count"] = qc, ["start"] = qs, ["digits"] = qd, ["setupIndex"] = qi }; }
                    float rotation = (flags & 128) != 0 ? F32() : 0f;
                    float x = F32(), y = F32(), sx = F32(), sy = F32(), width = F32(), height = F32();
                    if (!string.IsNullOrEmpty(path) && path != name) { /* output path */ }
                    var o = new JsonObject { ["type"] = "region" };
                    if (!string.IsNullOrEmpty(path) && path != name) o["path"] = path!;
                    o["x"] = J(x); o["y"] = J(y); o["rotation"] = J(rotation); o["scaleX"] = J(sx); o["scaleY"] = J(sy);
                    o["width"] = J(width); o["height"] = J(height);
                    if (color != unchecked((int)0xffffffff)) o["color"] = Hex8(color);
                    if (regionSeq != null) o["sequence"] = regionSeq;
                    return o;
                }
                case 1: // BoundingBox
                {
                    bool weighted = (flags & 16) != 0;
                    var v = ReadVertices(weighted);
                    int color = 0;
                    if (_nonessential) color = I32();
                    var o = new JsonObject { ["type"] = "boundingbox", ["vertices"] = v.ToFlatJson(), ["vertexCount"] = v.VertexCount };
                    if (color != 0) o["color"] = Hex8(color);
                    return o;
                }
                case 2: // Mesh
                {
                    string? path = (flags & 16) != 0 ? StrRef() : null;
                    int color = (flags & 32) != 0 ? I32() : unchecked((int)0xffffffff);
                    JsonObject? meshSeq = null;
                    if ((flags & 64) != 0) { int qc = VarInt(), qs = VarInt(), qd = VarInt(), qi = VarInt(); meshSeq = new JsonObject { ["count"] = qc, ["start"] = qs, ["digits"] = qd, ["setupIndex"] = qi }; }
                    int hullLength = VarInt();
                    bool weighted = (flags & 128) != 0;
                    var v = ReadVertices(weighted);
                    _lastMesh = (v.VertexCount, weighted, weighted ? v.Weights.Length / 3 * 2 : v.WorldLength, v.WorldLength);
                    var uvs = ReadFloats(v.WorldLength);
                    int triCount = (v.WorldLength - hullLength - 2) * 3;
                    if (triCount < 0) throw Err("BINARY_MESH", "mesh triangle 数量非法：" + triCount);
                    var tris = new JsonArray(); for (int i = 0; i < triCount; i++) tris.Add(VarInt());
                    if (_minor >= 3)
                    {
                        int timelineSlots = VarInt();
                        for (int i = 0; i < timelineSlots; i++) VarInt();
                        if (timelineSlots > 0) _warnings.Add("4.3 mesh " + name + " 的 timelineSlots（" + timelineSlots + " 项）未映射；已跳读");
                    }
                    if (_nonessential) { int edgeCount = VarInt(); for (int i = 0; i < edgeCount; i++) VarInt(); F32(); F32(); }
                    var o = new JsonObject { ["type"] = "mesh" };
                    if (!string.IsNullOrEmpty(path) && path != name) o["path"] = path!;
                    if (weighted) o["weighted"] = true;
                    var ua = new JsonArray(); foreach (float u in uvs) ua.Add(J(u)); o["uvs"] = ua;
                    o["triangles"] = tris; o["vertices"] = v.ToFlatJson();
                    if (hullLength > 0) o["hull"] = hullLength;
                    if (color != unchecked((int)0xffffffff)) o["color"] = Hex8(color);
                    if (meshSeq != null) o["sequence"] = meshSeq;
                    return o;
                }
                case 3: // LinkedMesh（2026-12-21：读取为官方 linkedmesh JSON，交 importer 映射）
                {
                    string? lmPath = (flags & 16) != 0 ? StrRef() : name;
                    int lmColor = (flags & 32) != 0 ? I32() : unchecked((int)0xffffffff);
                    if ((flags & 64) != 0) SkipSequence();
                    bool inheritTimelines = (flags & 128) != 0;
                    int skinIndex = VarInt();
                    string? parent = StrRef();
                    float width = 0f, height = 0f;
                    if (_nonessential) { width = F32(); height = F32(); }
                    if (string.IsNullOrEmpty(lmPath)) throw Err("BINARY_LINKEDMESH", "linkedmesh path 为空");
                    if (string.IsNullOrEmpty(parent)) throw Err("BINARY_LINKEDMESH", "linkedmesh parent 为空");
                    if (skinIndex != 0)
                    {
                        _warnings.Add("linkedmesh " + name + " 的父皮肤 skinIndex=" + skinIndex + "（非 default）不支持；已跳过该 linkedmesh。");
                        return null;
                    }
                    var o = new JsonObject { ["type"] = "linkedmesh", ["path"] = lmPath!, ["parent"] = parent!, ["timelines"] = inheritTimelines };
                    if (lmColor != unchecked((int)0xffffffff)) o["color"] = Hex8(lmColor);
                    if (_nonessential) { o["width"] = J(width); o["height"] = J(height); }
                    return o;
                }
                case 4: // Path
                {
                    bool closed = (flags & 16) != 0, constantSpeed = (flags & 32) != 0;
                    var v = ReadVertices((flags & 64) != 0);
                    int lengths = v.WorldLength / 6;
                    for (int i = 0; i < lengths; i++) F32();
                    int color = 0; if (_nonessential) color = I32();
                    var o = new JsonObject { ["type"] = "path", ["vertices"] = v.ToFlatJson(), ["vertexCount"] = v.VertexCount };
                    if (closed) o["closed"] = true;
                    if (constantSpeed) o["constantSpeed"] = true;
                    if (color != 0) o["color"] = Hex8(color);
                    return o;
                }
                case 5: // Point
                {
                    float rotation = F32(), x = F32(), y = F32();
                    int color = 0; if (_nonessential) color = I32();
                    var o = new JsonObject { ["type"] = "point", ["x"] = J(x), ["y"] = J(y), ["rotation"] = J(rotation) };
                    if (color != 0) o["color"] = Hex8(color);
                    return o;
                }
                case 6: // Clipping（2026-12-21：读取为官方 clipping JSON，交 importer 映射）
                {
                    int endSlotIndex = VarInt();
                    if (endSlotIndex < 0 || endSlotIndex >= _slots.Length) throw Err("BINARY_CLIPPING", "clipping endSlotIndex 越界：" + endSlotIndex);
                    bool weightedClip = (flags & 16) != 0;
                    var cv = ReadVertices(weightedClip);
                    int clipColor = _nonessential ? I32() : 0;
                    var o = new JsonObject { ["type"] = "clipping", ["end"] = _slots[endSlotIndex], ["vertices"] = cv.ToFlatJson(), ["vertexCount"] = cv.VertexCount };
                    if (weightedClip) o["weighted"] = true;
                    if (clipColor != 0) o["color"] = Hex8(clipColor);
                    return o;
                }
                default:
                    throw Err("BINARY_ATTACHMENT_TYPE", "未知附件类型：" + type);
            }
        }

        private bool _nonessential;

        private sealed class VertexData
        {
            public int VertexCount;
            public bool Weighted;
            public float[] Flat = Array.Empty<float>(); // unweighted: x,y...
            public int[] Bones = Array.Empty<int>(); // per vertex: count, indices...
            public float[] Weights = Array.Empty<float>(); // per bone: x,y,weight
            public int WorldLength => VertexCount * 2;
            public JsonArray ToFlatJson()
            {
                var a = new JsonArray();
                if (!Weighted) { foreach (float f in Flat) a.Add(J(f)); return a; }
                int bi = 0, wi = 0;
                for (int v = 0; v < VertexCount; v++)
                {
                    int bc = Bones[bi++]; a.Add(bc);
                    for (int j = 0; j < bc; j++)
                    {
                        a.Add(Bones[bi++]);
                        a.Add(J(Weights[wi++])); a.Add(J(Weights[wi++])); a.Add(J(Weights[wi++]));
                    }
                }
                return a;
            }
        }

        private VertexData ReadVertices(bool weighted)
        {
            int vc = VarInt();
            var v = new VertexData { VertexCount = vc, Weighted = weighted };
            if (!weighted) { v.Flat = ReadFloats(vc * 2); return v; }
            var bones = new List<int>(); var weights = new List<float>();
            for (int i = 0; i < vc; i++)
            {
                int bc = VarInt();
                if (bc < 0 || bc > 64) throw Err("BINARY_MESH_WEIGHTS", "顶点影响骨数量非法：" + bc);
                bones.Add(bc);
                for (int j = 0; j < bc; j++)
                {
                    bones.Add(VarInt());
                    weights.Add(F32()); weights.Add(F32()); weights.Add(F32());
                }
            }
            v.Bones = bones.ToArray(); v.Weights = weights.ToArray();
            return v;
        }

        private float[] ReadFloats(int n)
        {
            if (n < 0) throw Err("BINARY_ARRAY", "数组长度非法：" + n);
            var a = new float[n];
            for (int i = 0; i < n; i++) a[i] = F32();
            return a;
        }

        // ==================== Animations ====================

        private JsonObject ReadAnimation(string animName, List<(string Name, string? Audio, int IntValue, float FloatValue, string? StringValue)> eventDefs)
        {
            _ = VarInt(); // total timeline count (informational)
            var anim = new JsonObject();

            // Slot timelines.
            int slotGroupCount = VarInt();
            var slotsObj = new JsonObject();
            for (int g = 0; g < slotGroupCount; g++)
            {
                int slotIndex = VarInt();
                if (slotIndex < 0 || slotIndex >= _slots.Length) throw Err("BINARY_TIMELINE_SLOT", "slot timeline 索引越界：" + slotIndex);
                var chs = new JsonObject();
                int n = VarInt();
                for (int i = 0; i < n; i++)
                {
                    int type = U8(); int frameCount = VarInt();
                    switch (type)
                    {
                        case 0: chs["attachment"] = ReadAttachmentTimeline(frameCount, _slots[slotIndex]); break;
                        case 1: chs["rgba"] = ReadColorTimeline(frameCount, 4); break;
                        case 2: chs["rgb"] = ReadColorTimeline(frameCount, 3); break;
                        case 3: chs["rgba2"] = ReadColorTimeline(frameCount, 7); break;
                        case 4: chs["rgb2"] = ReadColorTimeline(frameCount, 6); break;
                        case 5: chs["alpha"] = ReadColorTimeline(frameCount, 1); break;
                        default: throw Err("UNSUPPORTED_BINARY_FEATURE", "未知 slot timeline 类型：" + type);
                    }
                }
                if (chs.Count > 0) slotsObj[_slots[slotIndex]] = chs;
            }
            if (slotsObj.Count > 0) anim["slots"] = slotsObj;

            // Bone timelines.
            int boneGroupCount = VarInt();
            var bonesObj = new JsonObject();
            for (int g = 0; g < boneGroupCount; g++)
            {
                int boneIndex = VarInt();
                if (boneIndex < 0 || boneIndex >= _bones.Length) throw Err("BINARY_TIMELINE_BONE", "bone timeline 索引越界：" + boneIndex);
                var chs = new JsonObject();
                int n = VarInt();
                for (int i = 0; i < n; i++)
                {
                    int type = U8(); int frameCount = VarInt();
                    if (_minor >= 2 && type == 10) { chs["inherit"] = ReadInheritTimeline(frameCount); continue; }
                    _ = VarInt(); // bezierCount (we read curves inline; unused; 所有版本均在 type/frameCount 后存在)
                    switch (type)
                    {
                        case 0: chs["rotate"] = ReadScalarTimeline(frameCount); break;
                        case 1: chs["translate"] = ReadPairTimeline(frameCount); break;
                        case 2: chs["translateX"] = ReadScalarTimeline(frameCount); break;
                        case 3: chs["translateY"] = ReadScalarTimeline(frameCount); break;
                        case 4: chs["scale"] = ReadPairTimeline(frameCount); break;
                        case 5: chs["scaleX"] = ReadScalarTimeline(frameCount); break;
                        case 6: chs["scaleY"] = ReadScalarTimeline(frameCount); break;
                        case 7: chs["shear"] = ReadPairTimeline(frameCount); break;
                        case 8: chs["shearX"] = ReadScalarTimeline(frameCount); break;
                        case 9: chs["shearY"] = ReadScalarTimeline(frameCount); break;
                        default: throw Err("UNSUPPORTED_BINARY_FEATURE", "未知 bone timeline 类型：" + type);
                    }
                }
                if (chs.Count > 0) bonesObj[_bones[boneIndex]] = chs;
            }
            if (bonesObj.Count > 0) anim["bones"] = bonesObj;

            var consOut = new JsonObject();
            int ikT = VarInt();
            for (int g = 0; g < ikT; g++) { if (_minor >= 2) ReadIkTimelineGroup(consOut); else ReadIkTimelineLegacyGroup(consOut); }
            int trT = VarInt();
            for (int g = 0; g < trT; g++) ReadTransformTimelineGroup(consOut);
            if (_minor >= 3)
            {
                // Spine 4.3 动画：在 transform 之后依次为 path / physics / slider / attachment(deform/sequence) / drawOrder / drawOrderFolder / events。
                int pathT43 = VarInt(); for (int gi = 0; gi < pathT43; gi++) ReadPathTimelineGroup43(consOut);
                int physT43 = VarInt(); for (int gi = 0; gi < physT43; gi++) ReadPhysicsTimelineGroup43(consOut, anim);
                int sliderT43 = VarInt(); for (int gi = 0; gi < sliderT43; gi++) ReadSliderTimelineGroup43(consOut);
                int attachT43 = VarInt();
                if (attachT43 > 0) { var deformOut43 = ReadDeformTimelines(attachT43, out var attOut43); if (deformOut43.Count > 0) anim["deform"] = deformOut43; if (attOut43 != null) anim["attachments"] = attOut43; }
                int drawCount43 = VarInt(); 
                if (drawCount43 > 0) anim["drawOrder"] = ReadDrawOrder(drawCount43);
                int folder43 = VarInt(); for (int gi = 0; gi < folder43; gi++) ReadDrawOrderFolder43(anim);
                int eventCount43 = VarInt(); 
                if (eventCount43 > 0) anim["events"] = ReadEventTimeline43(eventCount43, eventDefs);
                if (consOut.Count > 0) anim["constraints"] = consOut;
                if (_nonessential) I32(); // 4.3 animation color (nonessential)
                return anim;
            }
            int pathT = VarInt(); if (pathT > 0) throw Err("UNSUPPORTED_BINARY_FEATURE", "Path 约束时间轴（" + pathT + " 组）暂不支持二进制转换");
            if (_minor >= 2)
            {
                int physT = VarInt(); if (physT > 0) throw Err("UNSUPPORTED_BINARY_FEATURE", "Physics 时间轴（" + physT + " 组）暂不支持二进制转换");
            }
            if (consOut.Count > 0) anim["constraints"] = consOut;

            int deformT = VarInt();
            if (deformT > 0) { var deformOut = ReadDeformTimelines(deformT, out var attOut); if (deformOut.Count > 0) anim["deform"] = deformOut; if (attOut != null) anim["attachments"] = attOut; }

            int drawCount = VarInt();
            if (drawCount > 0) anim["drawOrder"] = ReadDrawOrder(drawCount);

            int eventCount = VarInt();
            if (eventCount > 0) anim["events"] = ReadEventTimeline(eventCount, eventDefs);

            return anim;
        }

        private static void AddConstraintChannel(JsonObject consOut, string cname, string channel, JsonArray keys)
        {
            var co = consOut[cname] as JsonObject;
            if (co == null) { co = new JsonObject(); consOut[cname] = co; }
            co[channel] = keys;
        }

        private void ReadIkTimelineGroup(JsonObject consOut)
        {
            int index = VarInt();
            if (index < 0 || index >= (_minor >= 3 ? _u43ConstraintNames.Count : _ikNames.Count)) throw Err("BINARY_IK_TIMELINE", "IK timeline 索引越界：" + index);
            string ikName = _minor >= 3 ? _u43ConstraintNames[index] : _ikNames[index];
            int frameCount = VarInt(); _ = VarInt(); // bezierCount
            int flags = U8(); float time = F32();
            float mix = (flags & 1) != 0 ? ((flags & 2) != 0 ? F32() : 1f) : 0f;
            mix = (float)ClampMix(mix, ikName, "mix");
            float soft = (flags & 4) != 0 ? F32() : 0f;
            bool is43 = _minor >= 3;
            var keys = new JsonArray();
            // 2026-12-22 修复：4.2 的 IK 时间轴同样带 bendPositive/compress/stretch 布尔位与 softness；
            // 之前 converter 仅对 4.3 输出这些通道，4.2 丢弃 → 例如 UNIT_DELTA 的 START 在 0.7333s
            // 省略 bendPositive（官方默认 true）后仍沿用 setup=false → 膝盖反向弯折 100px。
            var softKeys = new JsonArray();
            var bendKeys = new JsonArray();
            var compressKeys = new JsonArray();
            var stretchKeys = new JsonArray();
            for (int frame = 0; frame < frameCount; frame++)
            {
                var key = new JsonObject { ["time"] = J(time), ["value"] = J(mix) };
                keys.Add(key);
                softKeys.Add(new JsonObject { ["time"] = J(time), ["value"] = J((double)soft) });
                bool bendVal = is43 ? ((flags & 8) == 0) : ((flags & 8) != 0); // 4.2: bit8=1 → bendPositive true
                bendKeys.Add(new JsonObject { ["time"] = J(time), ["value"] = bendVal ? 1 : 0 });
                compressKeys.Add(new JsonObject { ["time"] = J(time), ["value"] = (flags & 16) != 0 ? 1 : 0 });
                stretchKeys.Add(new JsonObject { ["time"] = J(time), ["value"] = (flags & 32) != 0 ? 1 : 0 });
                if (frame == frameCount - 1) break;
                int prevFlags = flags;
                flags = U8(); float time2 = F32();
                float mix2 = (flags & 1) != 0 ? ((flags & 2) != 0 ? F32() : 1f) : 0f;
                mix2 = (float)ClampMix(mix2, ikName, "mix");
                float soft2 = (flags & 4) != 0 ? F32() : 0f;
                if ((flags & 64) != 0)
                {
                    key["curve"] = "stepped";
                    ((JsonObject)softKeys[^1]!)["curve"] = "stepped";
                    ((JsonObject)bendKeys[^1]!)["curve"] = "stepped";
                    ((JsonObject)compressKeys[^1]!)["curve"] = "stepped";
                    ((JsonObject)stretchKeys[^1]!)["curve"] = "stepped";
                }
                else if ((flags & 128) != 0)
                {
                    float[] c0 = { F32(), F32(), F32(), F32() };
                    float[] c1 = { F32(), F32(), F32(), F32() }; // softness 通道曲线
                    key["curve"] = new JsonArray(J(c0[0]), J(c0[1]), J(c0[2]), J(c0[3]));
                    ((JsonObject)softKeys[^1]!)["curve"] = new JsonArray(J(c1[0]), J(c1[1]), J(c1[2]), J(c1[3]));
                }
                time = time2; mix = mix2; soft = soft2;
            }
            AddConstraintChannel(consOut, ikName, "mix", keys);
            AddConstraintChannel(consOut, ikName, "softness", softKeys);
            AddConstraintChannel(consOut, ikName, "bendPositive", bendKeys);
            AddConstraintChannel(consOut, ikName, "compress", compressKeys);
            AddConstraintChannel(consOut, ikName, "stretch", stretchKeys);
        }

        /// <summary>2026-12-21：4.3 drawOrderFolder 时间轴 → animations.&lt;a&gt;.drawOrderFolder（folderSlots 名列表 + keys[{time,drawOrder 名顺序}]）。</summary>
        private void ReadDrawOrderFolder43(JsonObject anim)
        {
            int fsc = VarInt();
            var fslots = new List<int>();
            for (int i = 0; i < fsc; i++)
            {
                int si = VarInt();
                if (si < 0 || si >= _slots.Length) throw Err("BINARY_DRAWORDERFOLDER_SLOT", "drawOrderFolder slot 索引越界：" + si);
                fslots.Add(si);
            }
            int keyCount = VarInt();
            var keys = new JsonArray();
            for (int k = 0; k < keyCount; k++)
            {
                float time = F32();
                int[]? order = ReadDrawOrderPermutationLocal(fsc);
                var ko = new JsonObject { ["time"] = J(time) };
                if (order != null)
                {
                    var da = new JsonArray(); foreach (int oi in order) da.Add(_slots[fslots[oi]]);
                    ko["drawOrder"] = da;
                }
                keys.Add(ko);
            }
            var fa = new JsonArray(); foreach (int si in fslots) fa.Add(_slots[si]);
            var groups = anim["drawOrderFolder"] as JsonArray ?? new JsonArray();
            groups.Add(new JsonObject { ["folderSlots"] = fa, ["keys"] = keys });
            anim["drawOrderFolder"] = groups;
        }

        /// <summary>读 drawOrder 二进制（返回新槽位顺序的本地索引；changeCount==0 → null=setup 顺序）。</summary>
        private int[]? ReadDrawOrderPermutationLocal(int slotCount)
        {
            int changeCount = VarInt();
            if (changeCount == 0) return null;
            if (changeCount < 0 || changeCount > slotCount) throw Err("BINARY_DRAWORDER", "drawOrder changeCount 非法：" + changeCount + " / " + slotCount);
            var drawOrder = new int[slotCount]; for (int i = 0; i < slotCount; i++) drawOrder[i] = -1;
            var unchanged = new int[slotCount - changeCount];
            int originalIndex = 0, unchangedIndex = 0;
            for (int i = 0; i < changeCount; i++)
            {
                int slotIndex = VarInt();
                if (slotIndex < 0 || slotIndex >= slotCount) throw Err("BINARY_DRAWORDER", "drawOrder slotIndex 越界：" + slotIndex);
                while (originalIndex != slotIndex) unchanged[unchangedIndex++] = originalIndex++;
                int off = VarInt();
                int target = originalIndex + off;
                if (target < 0 || target >= slotCount) throw Err("BINARY_DRAWORDER", "drawOrder target 越界：" + target);
                drawOrder[target] = originalIndex++;
            }
            while (originalIndex < slotCount) unchanged[unchangedIndex++] = originalIndex++;
            for (int i = slotCount - 1; i >= 0; i--) if (drawOrder[i] == -1) drawOrder[i] = unchanged[--unchangedIndex];
            return drawOrder;
        }

        /// <summary>2026-12-21：4.3 Slider 约束数据（type=4）→ 旧 JSON slider[]（动画名在 animations 之后统一回填）。</summary>
        private JsonObject ReadSliderConstraint43(int order, string name)
        {
            int flags = U8();
            bool skinRequired = (flags & 1) != 0, loop = (flags & 2) != 0, additive = (flags & 4) != 0;
            double time = 0d, max = 0d;
            if ((flags & 8) != 0) { double v = F32(); if (_nonessential && (flags & 64) != 0) max = v; else time = v; }
            double mix = 0d;
            if ((flags & 16) != 0) mix = (flags & 32) != 0 ? F32() : 1d;
            var o = new JsonObject { ["type"] = "slider", ["name"] = name, ["order"] = order, ["time"] = J(time), ["mix"] = J(mix) };
            if (loop) o["loop"] = true; if (additive) o["additive"] = true;
            if ((flags & 64) != 0)
            {
                bool local = (flags & 128) != 0;
                int bone = VarInt(); CheckBone(bone);
                double propOff = F32();
                int prop = U8();
                if (prop > 5) throw Err("UNSUPPORTED_BINARY_FEATURE", "4.3 Slider " + name + " 含未知 property 类型 " + prop);
                double off = F32(); double scale = F32();
                o["bone"] = _bones[bone]; o["property"] = prop; o["propertyOffset"] = J(propOff); o["offset"] = J(off); o["scale"] = J(scale);
                if (local) o["local"] = true;
            }
            if (max != 0d) o["max"] = J(max);
            if (skinRequired) o["skin"] = true;
            return o;
        }

        /// <summary>2026-12-21：4.3 Slider 时间轴（time/mix）→ constraints.<name>.time/mix。</summary>
        private void ReadSliderTimelineGroup43(JsonObject consOut)
        {
            int index = VarInt();
            if (index < 0 || index >= _u43ConstraintNames.Count) throw Err("BINARY_SLIDER_TIMELINE", "4.3 slider timeline 索引越界：" + index);
            string cname = _u43ConstraintNames[index];
            int nn = VarInt();
            for (int i = 0; i < nn; i++)
            {
                int type = U8(); int frameCount = VarInt(); _ = VarInt(); // bezierCount
                string channel = type switch { 0 => "time", 1 => "mix", _ => throw Err("UNSUPPORTED_BINARY_FEATURE", "Spine 4.3 slider timeline 类型 " + type + " 暂不支持") };
                AddConstraintChannel(consOut, cname, channel, ReadScalarTimeline(frameCount));
            }
        }

        /// <summary>2026-12-21：4.3 Physics 时间轴组；index 在二进制中为 (统一约束序号 + 1)。支持 inertia/strength/damping/mass/wind/gravity/mix；reset 跳读并警告。</summary>
        private void ReadPhysicsTimelineGroup43(JsonObject consOut, JsonObject anim)
        {
            int rawIndex = VarInt();
            int index = rawIndex - 1;
            if (index < 0 || index >= _u43ConstraintNames.Count) throw Err("BINARY_PHYSICS_TIMELINE", "4.3 physics timeline 索引越界：" + rawIndex);
            string cname = _u43ConstraintNames[index];
            int nn = VarInt();
            for (int i = 0; i < nn; i++)
            {
                int type = U8(); int frameCount = VarInt();
                if (type == 8) // PHYSICS_RESET：事件式时间点（在 crossing 时重置物理状态）
                {
                    var rtimes = new JsonArray(); for (int k = 0; k < frameCount; k++) rtimes.Add(J(F32()));
                    var rarr = anim["physicsReset"] as JsonArray ?? new JsonArray();
                    rarr.Add(new JsonObject { ["constraint"] = cname, ["times"] = rtimes });
                    anim["physicsReset"] = rarr;
                    continue;
                }
                _ = VarInt(); // bezierCount (curves read inline)
                string channel;
                switch (type)
                {
                    case 0: channel = "inertia"; break;
                    case 1: channel = "strength"; break;
                    case 2: channel = "damping"; break;
                    case 4: channel = "mass"; break;
                    case 5: channel = "wind"; break;
                    case 6: channel = "gravity"; break;
                    case 7: channel = "mix"; break;
                    default: throw Err("UNSUPPORTED_BINARY_FEATURE", "Spine 4.3 physics timeline 类型 " + type + " 暂不支持");
                }
                AddConstraintChannel(consOut, cname, channel, ReadScalarTimeline(frameCount));
            }
        }

        /// <summary>2026-12-21：4.3 path 时间轴组（position/spacing/mix），index 为统一约束序号。</summary>
        private void ReadPathTimelineGroup43(JsonObject consOut)
        {
            int index = VarInt();
            if (index < 0 || index >= _u43ConstraintNames.Count) throw Err("BINARY_PATH_TIMELINE", "4.3 path timeline 索引越界：" + index);
            string cname = _u43ConstraintNames[index];
            int nn = VarInt();
            for (int i = 0; i < nn; i++)
            {
                int type = U8(); int frameCount = VarInt(); _ = VarInt(); // bezierCount (curves read inline)
                if (type == 0)
                {
                    AddConstraintChannel(consOut, cname, "position", ReadScalarTimeline(frameCount));
                }
                else if (type == 1)
                {
                    AddConstraintChannel(consOut, cname, "spacing", ReadScalarTimeline(frameCount));
                }
                else if (type == 2)
                {
                    ReadPathMixTimeline43(consOut, cname, frameCount);
                }
                else throw Err("UNSUPPORTED_BINARY_FEATURE", "Spine 4.3 path timeline 类型 " + type + " 暂不支持");
            }
        }

        private void ReadPathMixTimeline43(JsonObject consOut, string cname, int frameCount)
        {
            var rotateKeys = new JsonArray(); var translateKeys = new JsonArray();
            float time = F32(); float mr = F32(), mx = F32(), my = F32();
            if (Math.Abs(mx - my) > 1e-6f) _warnings.Add("4.3 path 时间轴 " + cname + " 的 mixX/mixY 不同；已取 mixX");
            for (int frame = 0; frame < frameCount; frame++)
            {
                var kr = new JsonObject { ["time"] = J(time), ["value"] = J((double)mr) };
                var kt = new JsonObject { ["time"] = J(time), ["value"] = J((double)mx) };
                rotateKeys.Add(kr); translateKeys.Add(kt);
                if (frame == frameCount - 1) break;
                float time2 = F32(); float mr2 = F32(), mx2 = F32(), my2 = F32();
                int curve = U8();
                if (curve == 1) { kr["curve"] = "stepped"; kt["curve"] = "stepped"; }
                else if (curve == 2)
                {
                    var cr = new JsonArray(); var cx = new JsonArray(); var cy = new JsonArray();
                    for (int k = 0; k < 4; k++) cr.Add(J(F32()));
                    for (int k = 0; k < 4; k++) cx.Add(J(F32()));
                    for (int k = 0; k < 4; k++) cy.Add(J(F32()));
                    kr["curve"] = cr; kt["curve"] = cx;
                }
                else if (curve != 0) throw Err("BINARY_CURVE", "未知 curve 类型：" + curve);
                time = time2; mr = mr2; mx = mx2; my = my2;
            }
            AddConstraintChannel(consOut, cname, "rotateMix", rotateKeys);
            AddConstraintChannel(consOut, cname, "translateMix", translateKeys);
        }

        private void ReadTransformTimelineGroup(JsonObject consOut)
        {
            int index = VarInt();
            if (index < 0 || index >= _trNames.Count) throw Err("BINARY_TRANSFORM_TIMELINE", "transform timeline 索引越界：" + index);
            int frameCount = VarInt(); _ = VarInt(); // bezierCount
            float time = F32(); float[] m = { F32(), F32(), F32(), F32(), F32(), F32() };
            for (int ci = 0; ci < 6; ci++) m[ci] = (float)ClampMixSigned(m[ci], _trNames[index], "mix" + ci);
            string[] names = { "mixRotate", "mixX", "mixY", "mixScaleX", "mixScaleY", "mixShearY" };
            var keys = new JsonArray[6]; for (int ci = 0; ci < 6; ci++) keys[ci] = new JsonArray();
            for (int frame = 0; frame < frameCount; frame++)
            {
                var ks = new JsonObject[6];
                for (int ci = 0; ci < 6; ci++) { ks[ci] = new JsonObject { ["time"] = J(time), ["value"] = J(m[ci]) }; keys[ci].Add(ks[ci]); }
                if (frame == frameCount - 1) break;
                float time2 = F32(); float[] m2 = { F32(), F32(), F32(), F32(), F32(), F32() };
                for (int ci = 0; ci < 6; ci++) m2[ci] = (float)ClampMixSigned(m2[ci], _trNames[index], "mix" + ci);
                int curve = U8();
                if (curve == 1) for (int ci = 0; ci < 6; ci++) ks[ci]["curve"] = "stepped";
                else if (curve == 2)
                {
                    for (int ch = 0; ch < 6; ch++)
                    {
                        var c = new[] { F32(), F32(), F32(), F32() };
                        ks[ch]["curve"] = new JsonArray(J(c[0]), J(c[1]), J(c[2]), J(c[3]));
                    }
                }
                else if (curve != 0) throw Err("BINARY_CURVE", "未知 curve 类型：" + curve);
                time = time2; m = m2;
            }
            for (int ci = 0; ci < 6; ci++) AddConstraintChannel(consOut, _trNames[index], names[ci], keys[ci]);
        }

        private JsonObject ReadDeformTimelines(int groupCount, out JsonObject? attachmentsOut)
        {
            attachmentsOut = null;
            var bySkin = new JsonObject();
            var defaultSkinOut = new JsonObject();
            bySkin["default"] = defaultSkinOut;
            for (int g = 0; g < groupCount; g++)
            {
                int skinIndex = VarInt();
                int nn = VarInt();
                for (int ii = 0; ii < nn; ii++)
                {
                    int slotIndex = VarInt();
                    if (slotIndex < 0 || slotIndex >= _slots.Length) throw Err("BINARY_DEFORM_SLOT", "deform slot 索引越界：" + slotIndex);
                    int nnn = VarInt();
                    for (int iii = 0; iii < nnn; iii++)
                    {
                        string attName = StrRef() ?? throw Err("BINARY_DEFORM_ATT", "deform attachment 为空");
                        int timelineType = _minor >= 1 ? U8() : 0;
                        int frameCount = VarInt();
                        if (timelineType == 1)
                        {
                            for (int f = 0; f < frameCount; f++) { _ = F32(); _ = I32(); _ = F32(); }
                            _warnings.Add("sequence 时间轴（" + _slots[slotIndex] + "/" + attName + "）已跳过（既有 importer 不支持）");
                            continue;
                        }
                        if (timelineType != 0) throw Err("BINARY_DEFORM_TYPE", "未知 deform timeline 类型：" + timelineType);
                        string metaKey = _slots[slotIndex] + "\u0001" + attName;
                        if (skinIndex != 0 || !_meshMeta.TryGetValue(metaKey, out var meta))
                            throw Err("UNSUPPORTED_BINARY_FEATURE", "deform 目标缺失/非 default 皮肤 mesh，无法安全读取：" + metaKey + "（skinIndex=" + skinIndex + "）");
                        _ = VarInt(); // bezierCount
                        float time = F32();
                        JsonArray? keys = meta.Weighted ? null : new JsonArray();
                        JsonArray? weightedKeys = meta.Weighted ? new JsonArray() : null;
                        for (int frame = 0; frame < frameCount; frame++)
                        {
                            int end = VarInt();
                            var vals = new float[meta.DeformLength];
                            int start = 0;
                            if (end != 0)
                            {
                                start = VarInt(); end += start;
                                if (end > meta.DeformLength || start < 0) throw Err("BINARY_DEFORM", "deform 区间越界：" + start + ".." + end + " / " + meta.DeformLength);
                                for (int v = start; v < end; v++) vals[v] = F32();
                            }
                            if (keys != null)
                            {
                                var valArr = new JsonArray(); foreach (float val in vals) valArr.Add(J(val));
                                keys.Add(new JsonObject { ["time"] = J(time), ["value"] = valArr });
                            }
                            else if (weightedKeys != null)
                            {
                                var wk = new JsonObject { ["time"] = J(time) };
                                if (end != 0)
                                {
                                    wk["offset"] = start;
                                    var wa = new JsonArray(); for (int v = start; v < end; v++) wa.Add(J(vals[v]));
                                    wk["vertices"] = wa;
                                }
                                weightedKeys.Add(wk);
                            }
                            if (frame == frameCount - 1) break;
                            float time2 = F32(); int curve = U8();
                            JsonObject? lastKey = keys != null ? (JsonObject)keys[^1]! : (weightedKeys != null ? (JsonObject)weightedKeys[^1]! : null);
                            if (curve == 1) { if (lastKey != null) lastKey["curve"] = "stepped"; }
                            else if (curve == 2)
                            {
                                float[] c = { F32(), F32(), F32(), F32() };
                                if (lastKey != null) lastKey["curve"] = new JsonArray(J(c[0]), J(c[1]), J(c[2]), J(c[3]));
                            }
                            else if (curve != 0) throw Err("BINARY_CURVE", "未知 curve 类型：" + curve);
                            time = time2;
                        }
                        if (!meta.Weighted && keys != null)
                        {
                            var slotOut = defaultSkinOut[_slots[slotIndex]] as JsonObject;
                            if (slotOut == null) { slotOut = new JsonObject(); defaultSkinOut[_slots[slotIndex]] = slotOut; }
                            slotOut[attName] = keys;
                        }
                        else if (weightedKeys != null)
                        {
                            // 2026-12-21：加权 deform → 官方 animations.attachments.deform 形状（vertices/offset），importer 归一化 2I。
                            attachmentsOut ??= new JsonObject();
                            var dskin = attachmentsOut["default"] as JsonObject;
                            if (dskin == null) { dskin = new JsonObject(); attachmentsOut["default"] = dskin; }
                            var dslot = dskin[_slots[slotIndex]] as JsonObject;
                            if (dslot == null) { dslot = new JsonObject(); dskin[_slots[slotIndex]] = dslot; }
                            var datt = dslot[attName] as JsonObject;
                            if (datt == null) { datt = new JsonObject(); dslot[attName] = datt; }
                            datt["deform"] = weightedKeys;
                        }
                    }
                }
            }
            return bySkin;
        }

        private void ReadIkTimelineLegacyGroup(JsonObject consOut)
        {
            int index = VarInt();
            if (index < 0 || index >= _ikNames.Count) throw Err("BINARY_IK_TIMELINE", "IK timeline 索引越界：" + index);
            int frameCount = VarInt(); _ = VarInt(); // bezierCount
            float time = F32(), mix = F32(), soft = F32();
            var keys = new JsonArray();
            for (int frame = 0; frame < frameCount; frame++)
            {
                _ = I8(); _ = Bool(); _ = Bool(); // bendDirection / compress / stretch（Stone 仅保留 mix；不支持的字段变化见警告）
                mix = (float)ClampMix(mix, _ikNames[index], "mix");
                var key = new JsonObject { ["time"] = J(time), ["value"] = J(mix) };
                keys.Add(key);
                if (frame == frameCount - 1) break;
                float time2 = F32(), mix2 = F32(), soft2 = F32();
                int curve = U8();
                if (curve == 1) key["curve"] = "stepped";
                else if (curve == 2)
                {
                    float[] c = { F32(), F32(), F32(), F32() }; _ = F32(); _ = F32(); _ = F32(); _ = F32();
                    key["curve"] = new JsonArray(J(c[0]), J(c[1]), J(c[2]), J(c[3]));
                }
                else if (curve != 0) throw Err("BINARY_CURVE", "未知 curve 类型：" + curve);
                if (Math.Abs(soft - soft2) > 1e-6f) _warnings.Add("IK 约束 " + _ikNames[index] + " 的 softness 在时间轴中变化；Stone 只保留 mix 通道（softness 动画未转换）");
                time = time2; mix = mix2; soft = soft2;
            }
            AddConstraintChannel(consOut, _ikNames[index], "mix", keys);
        }

        private JsonArray ReadAttachmentTimeline(int frameCount, string slotName)
        {
            var arr = new JsonArray();
            for (int i = 0; i < frameCount; i++)
            {
                float time = F32(); string? name = StrRef();
                if (name != null && _skippedAttachmentKeys.Contains(slotName + "\u0001" + name))
                {
                    _warnings.Add("attachment timeline " + slotName + "." + name + " 引用了被跳过的 linkedmesh/clipping 附件，已置空（best-effort 语义）");
                    name = null;
                }
                var o = new JsonObject { ["time"] = J(time) };
                o["name"] = name is null ? null : JsonValue.Create(name);
                arr.Add(o);
            }
            return arr;
        }

        private JsonArray ReadInheritTimeline(int frameCount)
        {
            var arr = new JsonArray();
            for (int i = 0; i < frameCount; i++)
            {
                float time = F32(); int val = U8();
                arr.Add(new JsonObject { ["time"] = J(time), ["value"] = InheritName(val) });
            }
            return arr;
        }

        private JsonArray ReadScalarTimeline(int frameCount)
        {
            var arr = new JsonArray();
            float time = F32(); float value = F32();
            for (int frame = 0; frame < frameCount; frame++)
            {
                var o = new JsonObject { ["time"] = J(time), ["value"] = J(value) };
                arr.Add(o);
                if (frame == frameCount - 1) break;
                float time2 = F32(), value2 = F32();
                int curve = U8();
                if (curve == 1) ((JsonObject)arr[^1]!)["curve"] = "stepped";
                else if (curve == 2)
                {
                    float cx1 = F32(), cy1 = F32(), cx2 = F32(), cy2 = F32();
                    ((JsonObject)arr[^1]!)["curve"] = new JsonArray(J(cx1), J(cy1), J(cx2), J(cy2));
                }
                else if (curve != 0) throw Err("BINARY_CURVE", "未知 curve 类型：" + curve);
                time = time2; value = value2;
            }
            return arr;
        }

        private JsonArray ReadPairTimeline(int frameCount)
        {
            var arr = new JsonArray();
            float time = F32(), x = F32(), y = F32();
            for (int frame = 0; frame < frameCount; frame++)
            {
                var o = new JsonObject { ["time"] = J(time), ["x"] = J(x), ["y"] = J(y) };
                arr.Add(o);
                if (frame == frameCount - 1) break;
                float time2 = F32(), x2 = F32(), y2 = F32();
                int curve = U8();
                if (curve == 1) ((JsonObject)arr[^1]!)["curve"] = "stepped";
                else if (curve == 2)
                {
                    var c = new JsonArray();
                    for (int k = 0; k < 8; k++) c.Add(J(F32()));
                    ((JsonObject)arr[^1]!)["curve"] = c;
                }
                else if (curve != 0) throw Err("BINARY_CURVE", "未知 curve 类型：" + curve);
                time = time2; x = x2; y = y2;
            }
            return arr;
        }

        private JsonArray ReadColorTimeline(int frameCount, int channels)
        {
            _ = VarInt(); // bezierCount (unused; read inline)
            var arr = new JsonArray();
            float time = F32();
            float[] vals = ReadColorValues(channels);
            for (int frame = 0; frame < frameCount; frame++)
            {
                var o = new JsonObject { ["time"] = J(time), ["value"] = ColorValueNode(channels, vals) };
                arr.Add(o);
                if (frame == frameCount - 1) break;
                float time2 = F32();
                float[] vals2 = ReadColorValues(channels);
                int curve = U8();
                if (curve == 1) ((JsonObject)arr[^1]!)["curve"] = "stepped";
                else if (curve == 2)
                {
                    float[]? shared = null; bool same = true;
                    for (int ch = 0; ch < channels; ch++)
                    {
                        float[] c = { F32(), F32(), F32(), F32() };
                        if (ch == 0) shared = c;
                        else if (shared == null || !c.SequenceEqual(shared)) same = false;
                    }
                    if (same && shared != null) ((JsonObject)arr[^1]!)["curve"] = new JsonArray(J(shared[0]), J(shared[1]), J(shared[2]), J(shared[3]));
                    else _warnings.Add("slot color timeline (anim=" + _curAnim + ") 的逐通道 Bezier curve 不同；JsonImporter 只支持共享 4 元组 curve，已省略该帧曲线（线性近似）");
                }
                else if (curve != 0) throw Err("BINARY_CURVE", "未知 curve 类型：" + curve);
                time = time2; vals = vals2;
            }
            return arr;
        }

        private string _curAnim = "";
        private float[] ReadColorValues(int channels)
        {
            var a = new float[channels];
            for (int i = 0; i < channels; i++) a[i] = U8() / 255f;
            return a;
        }

        private JsonNode ColorValueNode(int channels, float[] v)
        {
            if (channels == 1) return JsonValue.Create((double)v[0]);
            var a = new JsonArray(); foreach (float f in v) a.Add(J(f)); return a;
        }

        private JsonArray ReadDrawOrder(int count)
        {
            var arr = new JsonArray();
            int slotCount = _slots.Length;
            for (int i = 0; i < count; i++)
            {
                float time = F32();
                int offsetCount = VarInt();
                var drawOrder = new int[slotCount];
                for (int j = 0; j < slotCount; j++) drawOrder[j] = -1;
                var changed = new bool[slotCount];
                var unchanged = new int[slotCount - offsetCount]; int originalIndex = 0, unchangedIndex = 0;
                for (int j = 0; j < offsetCount; j++)
                {
                    int slotIndex = VarInt();
                    while (originalIndex != slotIndex) unchanged[unchangedIndex++] = originalIndex++;
                    int target = originalIndex + VarInt();
                    drawOrder[target] = originalIndex;
                    changed[originalIndex] = true; // 2026-12-21 修复：只输出显式移动的 slot（未移动但被挤位的 slot 不能写 offset，否则二次移动→drawOrder 错乱）
                    originalIndex++;
                }
                while (originalIndex < slotCount) unchanged[unchangedIndex++] = originalIndex++;
                for (int j = slotCount - 1; j >= 0; j--) if (drawOrder[j] == -1) drawOrder[j] = unchanged[--unchangedIndex];
                var newPos = new int[slotCount];
                for (int pos = 0; pos < slotCount; pos++) newPos[drawOrder[pos]] = pos;
                var offsets = new JsonArray();
                for (int s = 0; s < slotCount; s++)
                {
                    if (!changed[s]) continue;
                    offsets.Add(new JsonObject { ["slot"] = _slots[s], ["offset"] = newPos[s] - s });
                }
                var o = new JsonObject { ["time"] = J(time), ["offsets"] = offsets };
                arr.Add(o);
            }
            return arr;
        }

        private JsonArray ReadEventTimeline(int count, List<(string Name, string? Audio, int IntValue, float FloatValue, string? StringValue)> defs)
        {
            var arr = new JsonArray();
            for (int i = 0; i < count; i++)
            {
                float time = F32(); int index = VarInt();
                if (index < 0 || index >= defs.Count) throw Err("BINARY_EVENT_REF", "event timeline 引用越界：" + index);
                _ = VarInt(false); F32();
                if (_minor >= 2) _ = Str();
                else { bool hasStr = Bool(); if (hasStr) _ = Str(); }
                if (!string.IsNullOrEmpty(defs[index].Audio)) { F32(); F32(); }
                arr.Add(new JsonObject { ["time"] = J(time), ["name"] = defs[index].Name });
            }
            return arr;
        }

        /// <summary>Spine 4.3 事件时间轴：time + event index + 内联 int/float/string（逐 key 覆盖定义值）。</summary>
        private JsonArray ReadEventTimeline43(int count, List<(string Name, string? Audio, int IntValue, float FloatValue, string? StringValue)> defs)
        {
            var arr = new JsonArray();
            for (int i = 0; i < count; i++)
            {
                float time = F32(); int index = VarInt();
                if (index < 0 || index >= defs.Count) throw Err("BINARY_EVENT_REF", "event timeline 引用越界：" + index);
                int iv = VarInt(false); float fv = F32(); string? sv = Str();
                if (!string.IsNullOrEmpty(defs[index].Audio)) { F32(); F32(); }
                var o = new JsonObject { ["time"] = J(time), ["name"] = defs[index].Name, ["int"] = iv, ["float"] = J(fv) };
                if (sv != null) o["string"] = sv;
                arr.Add(o);
            }
            return arr;
        }
    }
}