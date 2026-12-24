using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using StoneEngine.Skeletal;

namespace StoneEngine.SpineImport;

/// <summary>一次骨架转换的结果：SkelJson 仅在无 Error 且通过 SkeletonJsonReader.Parse 校验后非空。</summary>
public sealed class SpineImportResult
{
    public ImportReport Report { get; } = new();
    public string? SkelJson { get; set; }
    public bool Success => SkelJson != null && !Report.HasErrors;
}

/// <summary>
/// 纯自研最小 Spine 4.x JSON → Stone .skel v1.7 导入器（P1/P2-A/P2-B/P2-C1/P2-C2 path/P3a-1/P3a-2b 子集；linkedmesh/clipping、非 mix 约束时间轴、slider、rgb3/alpha2 等仍不支持并给诊断）。
/// 不依赖、不链接任何 Spine / 第三方运行时；只用 System.Text.Json 与自研 <see cref="SkeletonJsonReader"/> 做输出校验。
///
/// 坐标系：Spine 公开格式默认 Y 向上/角度逆时针；Stone 格式 Y 向下/角度按行向量 Matrix.CreateRotationZ 同号。
/// 本导入器做「数据级全量镜像」（F = diag(1,-1)，M′ = F·M·F）：x 不变、y 取反、rotation 取反、shearX/shearY 取反、
/// scale/长度不变；附件/网格/权重局部坐标 y 取反；动画 translate.y 取反、rotate/shear 增量取反、scale 不变；
/// IK bendPositive 取反（保持镜像后的肘侧）；Transform 偏移 rotation/shearY 取反、y 取反、x/scale 不变。
/// 详见 docs/CodeWiki/26-spine-import.md。
/// </summary>
public sealed class SpineJsonImporter
{
    private static readonly JsonSerializerOptions OutputOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
    };

    private static readonly Regex VersionRegex = new(@"^(\d+)\.(\d+)", RegexOptions.CultureInvariant);
    private static readonly Regex EventNameRegex = new(@"^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant);

    private static readonly string[] SkeletonAllowed = { "spine", "version", "hash", "x", "y", "width", "height", "fps" };
    private static readonly string[] SkeletonNonessential = { "images", "audio" };
    private static readonly string[] BoneAllowed = { "name", "parent", "length", "x", "y", "rotation", "scaleX", "scaleY", "shearX", "shearY", "inherit", "transform", "skin" };
    private static readonly string[] BoneNonessential = { "color" };
    private static readonly string[] SlotAllowed = { "name", "bone", "attachment", "blend", "color", "dark" };
    private static readonly string[] SkinAllowed = { "name", "attachments", "bones", "ik", "transform", "path", "physics" };
    private static readonly string[] RegionAllowed = { "type", "name", "path", "x", "y", "rotation", "scaleX", "scaleY", "width", "height", "color", "sequence" };
    private static readonly string[] MeshAllowed = { "type", "name", "path", "uvs", "triangles", "vertices", "weighted", "hull", "width", "height", "color", "sequence" };
    private static readonly string[] LinkedMeshAllowed = { "type", "name", "path", "skin", "parent", "timelines", "width", "height", "color" };
    private static readonly string[] ClippingAllowed = { "type", "name", "path", "end", "vertices", "vertexCount", "color", "weighted" };
    private static readonly string[] MeshNonessential = { "edges" };
    private static readonly string[] PointAllowed = { "type", "name", "path", "x", "y", "rotation", "color" };
    private static readonly string[] BoundingBoxAllowed = { "type", "name", "path", "vertices", "color", "vertexCount" };
    private static readonly string[] PathAttachmentAllowed = { "type", "name", "path", "closed", "constantSpeed", "vertices", "vertexCount", "color", "lengths" };
    private static readonly string[] PathAttachmentNonessential = { "lengths" };
    private static readonly string[] RgbaKeyAllowed = { "time", "value", "curve", "color" };
    private static readonly string[] RgbKeyAllowed = { "time", "value", "curve" };
    private static readonly string[] Rgb2KeyAllowed = { "time", "value", "curve", "light", "dark" };
    private static readonly string[] Rgba2KeyAllowed = { "time", "value", "curve", "light", "dark" };
    private static readonly string[] AlphaKeyAllowed = { "time", "value", "curve" };
    private static readonly string[] InheritKeyAllowed = { "time", "value", "inherit" };
    private static readonly string[] DeformKeyAllowed = { "time", "vertices", "value", "curve" };
    private static readonly string[] OfficialDeformKeyAllowed = { "time", "vertices", "offset", "curve" };
    private static readonly string[] DrawOrderKeyAllowed = { "time", "offsets" };
    private static readonly string[] DrawOrderOffsetAllowed = { "slot", "offset" };
    private static readonly string[] EventAllowed = { "int", "float", "string" };
    private static readonly string[] IkAllowed = { "type", "name", "order", "skin", "bones", "target", "mix", "bendPositive", "compress", "stretch", "uniform", "softness", "scaleYMode" };
    private static readonly string[] TransformAllowed = { "type", "name", "order", "skin", "target", "source", "bones", "rotation", "x", "y", "scaleX", "scaleY", "shearY", "rotateMix", "translateMix", "scaleMix", "shearMix", "mixRotate", "mixX", "mixY", "mixScaleX", "mixScaleY", "mixShearY", "local", "relative", "localSource", "localTarget", "additive", "clamp", "properties" };
    private static readonly string[] PathConstraintAllowed = { "type", "name", "order", "skin", "bones", "target", "positionMode", "spacingMode", "rotateMode", "rotation", "position", "spacing", "rotateMix", "translateMix", "mixRotate", "mixX", "mixY" };
    private static readonly string[] PhysicsAllowed = { "type", "name", "order", "skin", "bone", "x", "y", "rotate", "scaleX", "shearX", "strength", "damping", "inertia", "gravity", "wind", "mass", "mix", "limit", "fps", "inertiaGlobal", "strengthGlobal", "dampingGlobal", "massGlobal", "windGlobal", "gravityGlobal", "mixGlobal" };
    private static readonly string[] SliderAllowed = { "type", "name", "order", "skin", "animation", "bone", "property", "propertyOffset", "offset", "scale", "local", "loop", "additive", "time", "mix", "max" };
    private static readonly string[] ConstraintMixKeyAllowed = { "time", "value", "curve" };
    private static readonly string[] ConstraintNativeKeyAllowed = { "time", "mix", "value", "curve", "bendPositive", "softness", "compress", "stretch", "uniform" };
    private static readonly string[] ConstraintTransformKeyAllowed = { "time", "rotateMix", "translateMix", "scaleMix", "shearMix", "mixRotate", "mixX", "mixY", "mixScaleX", "mixScaleY", "mixShearY", "curve" };
    private static readonly string[] ConstraintPathMixKeyAllowed = { "time", "rotateMix", "translateMix", "mixRotate", "mixX", "curve" };
    private static readonly string[] ConstraintPhysicsKeyAllowed = { "time", "value", "mix", "curve" };
    private static readonly string[] AnimateBoneKeyAllowed = { "time", "value", "angle", "x", "y", "curve" };
    private static readonly string[] AnimateSlotKeyAllowed = { "time", "name" };
    private static readonly string[] AnimateEventKeyAllowed = { "time", "name", "int", "float", "string", "audio", "volume", "balance" };

    private static readonly string[] RootAllowed = { "skeleton", "bones", "slots", "skins", "events", "animations", "constraints", "ik", "transform", "path", "physics", "slider" };
    private static readonly string[] RootLegacyConstraintArrays = { "ik", "transform", "path", "physics", "slider" };

    private readonly bool _bestEffort;
    private readonly IReadOnlyDictionary<string, (int Width, int Height)>? _atlasRegions;
    private readonly IReadOnlyDictionary<string, AtlasRegionImportInfo>? _atlasRegionInfos;
    private readonly ImportReport _report = new();
    private readonly List<string> _bones = new();
    private readonly Dictionary<string, int> _boneIndex = new(StringComparer.Ordinal);
    private readonly List<string> _slots = new();
    private readonly HashSet<string> _slotSet = new(StringComparer.Ordinal);
    private readonly HashSet<string> _skinNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> _constraintNames = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _constraintTypes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _eventNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> _skippedAnyAttachments = new(StringComparer.Ordinal);
    private readonly HashSet<string> _skippedDefaultAttachments = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _defaultMeshVertexCounts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _defaultMeshWeighted = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _defaultMeshDeformLengths = new(StringComparer.Ordinal);
    private readonly HashSet<string> _defaultLinkedMeshKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _defaultAttachmentKeys = new(StringComparer.Ordinal);
    private int _minor = 2;
    private string _versionText = "4.2";
    private string _atlasResourceName = string.Empty;

    private SpineJsonImporter(bool bestEffort, IReadOnlyDictionary<string, (int Width, int Height)>? atlasRegions, IReadOnlyDictionary<string, AtlasRegionImportInfo>? atlasRegionInfos = null)
    {
        _bestEffort = bestEffort;
        _atlasRegions = atlasRegions;
        _atlasRegionInfos = atlasRegionInfos;
    }

    /// <summary>转换一份 Spine 4.x 风格 JSON；不会抛异常（除极端 OOM）；错误在 Report.Issues。</summary>
    public static SpineImportResult Convert(
        string json,
        string sourceName,
        string skeletonAssetName,
        string atlasResourceName,
        IReadOnlyDictionary<string, (int Width, int Height)>? atlasRegions = null,
        bool bestEffort = false,
        IReadOnlyDictionary<string, AtlasRegionImportInfo>? atlasRegionInfos = null)
    {
        var importer = new SpineJsonImporter(bestEffort, atlasRegions, atlasRegionInfos);
        return importer.Run(json, sourceName, skeletonAssetName, atlasResourceName);
    }

    private SpineImportResult Run(string json, string sourceName, string skeletonAssetName, string atlasResourceName)
    {
        var result = new SpineImportResult();
        // ImportReport 对外只读，这里用局部引用避免重复；最终通过 SyncReport 回填。
        _atlasResourceName = atlasResourceName;
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 256,
            });
        }
        catch (JsonException ex)
        {
            _report.Error("INVALID_JSON", "$", "输入不是严格 JSON：" + ex.Message);
            return Sync(result);
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                _report.Error("TYPE_MISMATCH", "$", "顶层必须是 JSON object。");
                return Sync(result);
            }

            if (!root.TryGetProperty("skeleton", out JsonElement skelEl) || skelEl.ValueKind != JsonValueKind.Object)
            {
                _report.Error("MISSING_FIELD", "skeleton", "缺少必填对象 skeleton。");
                return Sync(result);
            }

            if (!ReadVersion(skelEl)) return Sync(result);
            JsonObject? skelOut = ReadSkeleton(skelEl);

            var bonesOut = new JsonArray();
            if (!root.TryGetProperty("bones", out JsonElement bonesEl) || bonesEl.ValueKind != JsonValueKind.Array)
            {
                _report.Error("MISSING_FIELD", "bones", "缺少必填数组 bones。");
                return Sync(result);
            }
            ReadBones(bonesEl, bonesOut);

            var slotRecords = new List<SlotRecord>();
            if (!root.TryGetProperty("slots", out JsonElement slotsEl) || slotsEl.ValueKind != JsonValueKind.Array)
            {
                _report.Error("MISSING_FIELD", "slots", "缺少必填数组 slots（可为空数组）。");
            }
            else
            {
                ReadSlots(slotsEl, slotRecords);
            }

            var defaultAttKeys = new HashSet<string>(StringComparer.Ordinal);
            var skinsOut = new JsonArray();
            if (!root.TryGetProperty("skins", out JsonElement skinsEl) || skinsEl.ValueKind != JsonValueKind.Array)
            {
                _report.Error("MISSING_FIELD", "skins", "缺少必填数组 skins。");
            }
            else
            {
                ReadSkins(skinsEl, skinsOut, defaultAttKeys);
            }

            var slotsOut = new JsonArray();
            BuildSlots(slotRecords, slotsOut, defaultAttKeys);

            JsonObject? eventsOut = null;
            if (root.TryGetProperty("events", out JsonElement eventsEl))
            {
                if (eventsEl.ValueKind != JsonValueKind.Object) _report.Error("TYPE_MISMATCH", "events", "events 必须是 object。");
                else eventsOut = ReadEvents(eventsEl);
            }

            var constraintsOut = new JsonArray();
            ReadConstraints(root, constraintsOut);

            JsonObject? animationsOut = null;
            if (root.TryGetProperty("animations", out JsonElement animsEl))
            {
                if (animsEl.ValueKind != JsonValueKind.Object) _report.Error("TYPE_MISMATCH", "animations", "animations 必须是 object。");
                else animationsOut = ReadAnimations(animsEl);
            }

            CheckRootFields(root);

            if (_report.HasErrors || skelOut == null)
            {
                result.Report.Merge(_report);
                return result;
            }

            var outRoot = new JsonObject
            {
                ["format"] = "stone-skeleton",
                ["version"] = 1,
                ["skeleton"] = skelOut,
                ["bones"] = bonesOut,
                ["slots"] = slotsOut,
                ["skins"] = skinsOut,
            };
            if (eventsOut != null && eventsOut.Count > 0) outRoot["events"] = eventsOut;
            if (animationsOut != null && animationsOut.Count > 0) outRoot["animations"] = animationsOut;
            if (constraintsOut.Count > 0) outRoot["constraints"] = constraintsOut;

            string text = outRoot.ToJsonString(OutputOptions).Replace("\r\n", "\n");
            // 用目标引擎的严格读取器做最终输出校验：错误码/路径与运行时一致，保证“生成物必可被 Reader 解析”。
            try
            {
                SkeletonJsonReader.Parse(text, sourceName + " -> " + skeletonAssetName, skeletonAssetName);
            }
            catch (SkeletonLoadException ex)
            {
                _report.Error(ex.Code, ex.Path, "输出未通过 SkeletonJsonReader 校验：" + ex.Message);
                return Sync(result);
            }
            catch (Exception ex)
            {
                _report.Error("IMPORT_OUTPUT_INVALID", "$", "输出未通过 SkeletonJsonReader 校验：" + ex.GetType().Name + ": " + ex.Message);
                return Sync(result);
            }

            result.SkelJson = text;
            result.Report.Merge(_report);
            return result;
        }
    }

    private SpineImportResult Sync(SpineImportResult result)
    {
        result.Report.Merge(_report);
        return result;
    }

    // ============================================================================================
    // 版本 / skeleton
    // ============================================================================================

    private bool ReadVersion(JsonElement skelEl)
    {
        string? raw = null;
        if (skelEl.TryGetProperty("spine", out JsonElement spineEl))
        {
            if (spineEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", "skeleton.spine", "skeleton.spine 必须是 string。"); return false; }
            raw = spineEl.GetString();
        }
        else if (skelEl.TryGetProperty("version", out JsonElement verEl))
        {
            if (verEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", "skeleton.version", "skeleton.version 必须是 string。"); return false; }
            raw = verEl.GetString();
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            _report.Warning("SPINE_VERSION_MISSING", "skeleton.spine", "缺少 skeleton.spine/version；按 4.2 字段子集处理。");
            _minor = 2;
            _versionText = "4.2";
            return true;
        }

        Match m = VersionRegex.Match(raw!.Trim());
        if (!m.Success || !int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int major)
            || !int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minor))
        {
            _report.Error("SPINE_VERSION_INVALID", "skeleton.spine", "无法识别 Spine 版本号：" + raw);
            return false;
        }

        if (major != 4 || minor > 3)
        {
            _report.Error("UNSUPPORTED_SPINE_VERSION", "skeleton.spine",
                "仅支持 Spine 4.0–4.3 的 JSON 子集；输入版本 " + raw + " 不受支持（更高版本请先用兼容版本导出）。");
            return false;
        }

        _minor = minor;
        _versionText = major + "." + minor;
        _report.Info("SPINE_VERSION", "skeleton.spine", "Spine " + raw + "（按 " + _versionText + " 字段子集导入）");
        return true;
    }

    private JsonObject? ReadSkeleton(JsonElement skelEl)
    {
        CheckFields(skelEl, "skeleton", SkeletonAllowed, SkeletonNonessential, "skeleton");
        bool ok = true;
        ok &= TryDouble(skelEl, "x", "skeleton", 0d, out double x, out bool hasX);
        ok &= TryDouble(skelEl, "y", "skeleton", 0d, out double y, out bool hasY);
        ok &= TryDouble(skelEl, "width", "skeleton", 0d, out double w, out bool hasW);
        ok &= TryDouble(skelEl, "height", "skeleton", 0d, out double h, out bool hasH);
        ok &= TryDouble(skelEl, "fps", "skeleton", 30d, out double fps, out bool hasFps);
        string? hash = null;
        if (skelEl.TryGetProperty("hash", out JsonElement hashEl))
        {
            if (hashEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", "skeleton.hash", "hash 必须是 string。"); ok = false; }
            else hash = hashEl.GetString();
        }
        if (!ok) return null;

        // Spine skeleton.x/y 是 AABB 左下角元数据，不参与骨骼世界变换；Stone skeleton.x/y 是 setup 根位置偏移
        // （会整体平移骨架）。把 AABB 值照搬（或取反）会让根/锚点偏到画面左下角，故这里固定写 0。
        if ((hasX && x != 0d) || (hasY && y != 0d))
        {
            _report.Info("SKELETON_AABB_XY_IGNORED", "skeleton.x/y",
                "Spine skeleton.x/y 是 AABB 元数据（x=" + x.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) + ", y=" + y.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) + "），不参与骨骼变换；Stone 的 skeleton.x/y 是根偏移，已写 0（保留 width/height 名义尺寸）。");
        }
        var o = new JsonObject
        {
            ["atlas"] = _atlasResourceName,
            ["x"] = 0d,
            ["y"] = 0d,
            ["width"] = w,
            ["height"] = h,
            ["fps"] = hasFps ? fps : 30d,
        };
        if (!string.IsNullOrEmpty(hash)) o["hash"] = hash;
        _report.Count("skeleton");
        return o;
    }

    // ============================================================================================
    // bones
    // ============================================================================================

    private void ReadBones(JsonElement bonesEl, JsonArray bonesOut)
    {
        int count = bonesEl.GetArrayLength();
        if (count == 0) { _report.Error("VALUE_OUT_OF_RANGE", "bones", "bones 不能为空。"); return; }
        for (int i = 0; i < count; i++)
        {
            JsonElement el = bonesEl[i];
            string path = "bones[" + i + "]";
            if (el.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", path, "骨骼必须是 object。"); continue; }
            CheckFields(el, path, BoneAllowed, BoneNonessential, "骨骼");

            if (!TryString(el, "name", path, required: true, out string? name) || string.IsNullOrEmpty(name)) { continue; }
            if (_boneIndex.ContainsKey(name!)) { _report.Error("DUPLICATE_NAME", path + ".name", "骨骼重名：" + name); continue; }

            string? parent = null;
            if (el.TryGetProperty("parent", out JsonElement parentEl))
            {
                if (parentEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".parent", "parent 必须是 string。"); continue; }
                parent = parentEl.GetString();
                if (parent == null || !_boneIndex.ContainsKey(parent))
                {
                    _report.Error("REF_NOT_FOUND", path + ".parent", "parent 必须指向更早声明的骨骼：" + parent);
                    continue;
                }
            }

            bool ok = true;
            ok &= TryDouble(el, "length", path, 0d, out double length, out bool hasLength);
            ok &= TryDouble(el, "x", path, 0d, out double bx, out bool hasBx);
            ok &= TryDouble(el, "y", path, 0d, out double by, out bool hasBy);
            ok &= TryDouble(el, "rotation", path, 0d, out double rot, out bool hasRot);
            ok &= TryDouble(el, "scaleX", path, 1d, out double sx, out bool hasSx);
            ok &= TryDouble(el, "scaleY", path, 1d, out double sy, out bool hasSy);
            ok &= TryDouble(el, "shearX", path, 0d, out double shx, out bool hasShx);
            ok &= TryDouble(el, "shearY", path, 0d, out double shy, out bool hasShy);
            if (!ok) continue;

            string? inheritRaw = null;
            string inheritPath = path;
            if (el.TryGetProperty("inherit", out JsonElement inhEl))
            {
                if (inhEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".inherit", "inherit 必须是 string。"); continue; }
                inheritRaw = inhEl.GetString();
                inheritPath = path + ".inherit";
                if (_minor <= 1) _report.Warning("VERSION_FIELD_MISMATCH", inheritPath, "4.0/4.1 的继承字段通常是 transform；本工具两种写法都接受。");
            }
            else if (el.TryGetProperty("transform", out JsonElement trEl))
            {
                if (trEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".transform", "transform 必须是 string。"); continue; }
                inheritRaw = trEl.GetString();
                inheritPath = path + ".transform";
                if (_minor >= 2) _report.Warning("VERSION_FIELD_MISMATCH", inheritPath, "4.2/4.3 的继承字段通常是 inherit；本工具两种写法都接受。");
            }
            string? inherit = null;
            if (inheritRaw != null)
            {
                inherit = inheritRaw switch
                {
                    "normal" => "normal",
                    "onlyTranslation" => "onlyTranslation",
                    "noRotationOrReflection" => "noRotationOrReflection",
                    "noScale" => "noScale",
                    "noScaleOrReflection" => "noScaleOrReflection",
                    _ => null,
                };
                if (inherit == null) { _report.Error("VALUE_OUT_OF_RANGE", inheritPath, "未知的 inherit/transform 值：" + inheritRaw); continue; }
            }

            if (el.TryGetProperty("skin", out JsonElement skinEl))
            {
                if (skinEl.ValueKind == JsonValueKind.True)
                {
                    _report.Warning("BONE_SKIN_IGNORED", path + ".skin", "skin:true 标记的皮肤粒度骨骼语义不支持；该骨骼仍按普通骨骼导入。");
                }
                else if (skinEl.ValueKind != JsonValueKind.False && skinEl.ValueKind != JsonValueKind.Null)
                {
                    _report.Error("TYPE_MISMATCH", path + ".skin", "skin 必须是 bool。");
                    continue;
                }
            }

            var o = new JsonObject { ["name"] = name! };
            if (parent != null) o["parent"] = parent;
            if (hasLength) o["length"] = length;
            if (hasBx) o["x"] = bx;
            if (hasBy) o["y"] = Neg(by);
            if (hasRot) o["rotation"] = Neg(rot);
            if (hasSx) o["scaleX"] = sx;
            if (hasSy) o["scaleY"] = sy;
            if (hasShx) o["shearX"] = Neg(shx);
            if (hasShy) o["shearY"] = Neg(shy);
            if (inherit != null) o["inherit"] = inherit;
            bonesOut.Add(o);
            _boneIndex[name!] = _bones.Count;
            _bones.Add(name!);
            _report.Count("bones");
        }
    }

    // ============================================================================================
    // slots（先记录，待 skins 完成后定稿，以便处理被跳过的附件引用）
    // ============================================================================================

    private sealed record SlotRecord(int Index, string Name, string Bone, string? Attachment, string? Blend, string? Color, string? Dark);

    private void ReadSlots(JsonElement slotsEl, List<SlotRecord> records)
    {
        int count = slotsEl.GetArrayLength();
        for (int i = 0; i < count; i++)
        {
            JsonElement el = slotsEl[i];
            string path = "slots[" + i + "]";
            if (el.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", path, "slot 必须是 object。"); continue; }
            CheckFields(el, path, SlotAllowed, null, "slot");
            if (!TryString(el, "name", path, true, out string? name) || string.IsNullOrEmpty(name)) continue;
            if (!_slotSet.Add(name!)) { _report.Error("DUPLICATE_NAME", path + ".name", "slot 重名：" + name); continue; }
            if (!TryString(el, "bone", path, true, out string? bone) || string.IsNullOrEmpty(bone)) { _slotSet.Remove(name!); continue; }
            if (!_boneIndex.ContainsKey(bone!)) { _report.Error("REF_NOT_FOUND", path + ".bone", "slot 引用了不存在的骨骼：" + bone); _slotSet.Remove(name!); continue; }

            string? attachment = null;
            if (el.TryGetProperty("attachment", out JsonElement attEl))
            {
                if (attEl.ValueKind != JsonValueKind.String && attEl.ValueKind != JsonValueKind.Null) { _report.Error("TYPE_MISMATCH", path + ".attachment", "attachment 必须是 string。"); }
                else if (attEl.ValueKind == JsonValueKind.String) { string? a = attEl.GetString(); if (!string.IsNullOrEmpty(a)) attachment = a; }
            }

            string? blend = null;
            if (el.TryGetProperty("blend", out JsonElement blendEl))
            {
                if (blendEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".blend", "blend 必须是 string。"); }
                else
                {
                    string b = blendEl.GetString() ?? "";
                    // P3a-1：放行四种混合模式；normal 是默认值，不显式写出。
                    if (b == "normal") blend = null;
                    else if (b is "additive" or "multiply" or "screen") blend = b;
                    else _report.Error("VALUE_OUT_OF_RANGE", path + ".blend", "未知 blend：" + b + "（允许 normal/additive/multiply/screen）。");
                }
            }

            string? dark = null;
            if (el.TryGetProperty("dark", out JsonElement darkEl) && darkEl.ValueKind != JsonValueKind.Null)
            {
                if (darkEl.ValueKind == JsonValueKind.String) dark = NormalizeColor(darkEl.GetString(), path + ".dark");
                else _report.Error("TYPE_MISMATCH", path + ".dark", "dark 必须是 8 位/6 位十六进制颜色字符串（rrggbbaa 或 rrggbb）。");
            }

            string? color = null;
            if (el.TryGetProperty("color", out JsonElement colorEl))
            {
                if (colorEl.ValueKind == JsonValueKind.String) color = NormalizeColor(colorEl.GetString(), path + ".color");
                else _report.Error("TYPE_MISMATCH", path + ".color", "color 必须是 8 位 rrggbbaa 十六进制字符串。");
            }

            records.Add(new SlotRecord(i, name!, bone!, attachment, blend, color, dark));
            _slots.Add(name!);
        }
    }

    private void BuildSlots(List<SlotRecord> records, JsonArray slotsOut, HashSet<string> defaultAttKeys)
    {
        foreach (SlotRecord r in records)
        {
            string key = r.Name + "\u0001" + (r.Attachment ?? "");
            bool keepAttachment = r.Attachment != null;
            if (keepAttachment && !defaultAttKeys.Contains(key))
            {
                if (_skippedDefaultAttachments.Contains(key))
                {
                    if (_bestEffort)
                    {
                        _report.Warning("SKIPPED_ATTACHMENT_REF", "slots[" + r.Index + "].attachment", "setup 附件 " + r.Attachment + " 属于被跳过的未支持附件，已清空该 slot 的 setup 附件。");
                        keepAttachment = false;
                    }
                    // strict：Unsupported 时已记 Error；保留该引用只为报告完整，最终不会输出。
                }
                else
                {
                    _report.Error("ATTACHMENT_NOT_FOUND", "slots[" + r.Index + "].attachment", "setup 附件 " + r.Attachment + " 不在 default 皮肤中。");
                }
            }

            var o = new JsonObject { ["name"] = r.Name, ["bone"] = r.Bone };
            if (keepAttachment) o["attachment"] = r.Attachment;
            if (r.Blend != null) o["blend"] = r.Blend;
            if (r.Color != null) o["color"] = r.Color;
            if (r.Dark != null) o["dark"] = r.Dark;
            slotsOut.Add(o);
            _report.Count("slots");
        }
    }

    // ============================================================================================
    // skins / attachments
    // ============================================================================================

    private void ReadSkins(JsonElement skinsEl, JsonArray skinsOut, HashSet<string> defaultAttKeys)
    {
        int count = skinsEl.GetArrayLength();
        for (int si = 0; si < count; si++)
        {
            JsonElement skinEl = skinsEl[si];
            string spath = "skins[" + si + "]";
            if (skinEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", spath, "skin 必须是 object。"); continue; }
            CheckFields(skinEl, spath, SkinAllowed, null, "skin");
            if (skinEl.TryGetProperty("bones", out _) || skinEl.TryGetProperty("ik", out _) || skinEl.TryGetProperty("transform", out _) || skinEl.TryGetProperty("path", out _) || skinEl.TryGetProperty("physics", out _))
                _report.Warning("SKIN_SCOPED_DATA_IGNORED", spath, "official skin.bones / skin.constraints 的皮肤粒度语义不支持；皮肤附件仍正常导入。");
            if (!TryString(skinEl, "name", spath, true, out string? skinName) || string.IsNullOrEmpty(skinName)) continue;
            if (!_skinNames.Add(skinName!)) { _report.Error("DUPLICATE_NAME", spath + ".name", "皮肤重名：" + skinName); continue; }
            if (!skinEl.TryGetProperty("attachments", out JsonElement attsEl) || attsEl.ValueKind != JsonValueKind.Object)
            {
                _report.Error("MISSING_FIELD", spath + ".attachments", "skin 缺少 attachments 对象。");
                continue;
            }

            bool isDefault = string.Equals(skinName, "default", StringComparison.Ordinal);
            var attachmentsOut = new JsonObject();
            foreach (JsonProperty slotProp in attsEl.EnumerateObject())
            {
                string slotName = slotProp.Name;
                string slotPath = spath + ".attachments." + slotName;
                if (!_slotSet.Contains(slotName)) { _report.Error("REF_NOT_FOUND", slotPath, "skin 引用了不存在的 slot：" + slotName); continue; }
                if (slotProp.Value.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", slotPath, "slot 附件表必须是 object。"); continue; }
                var slotAttsOut = new JsonObject();
                foreach (JsonProperty attProp in slotProp.Value.EnumerateObject())
                {
                    string attKey = attProp.Name;
                    string attPath = slotPath + "." + attKey;
                    JsonElement attEl = attProp.Value;
                    if (attEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", attPath, "附件必须是 object。"); continue; }
                    string type = "region";
                    if (attEl.TryGetProperty("type", out JsonElement typeEl))
                    {
                        if (typeEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", attPath + ".type", "type 必须是 string。"); continue; }
                        type = typeEl.GetString() ?? "";
                    }

                    JsonObject? attOut = null;
                    if (type == "region") attOut = ReadRegionAttachment(attEl, attKey, attPath);
                    else if (type == "mesh") attOut = ReadMeshAttachment(attEl, attKey, attPath);
                    else if (type == "point") attOut = ReadPointAttachment(attEl, attKey, attPath);
                    else if (type == "boundingbox") attOut = ReadBoundingBoxAttachment(attEl, attKey, attPath);
                    else if (type == "path") attOut = ReadPathAttachment(attEl, attKey, attPath);
                    else if (type == "linkedmesh") attOut = ReadLinkedMeshAttachment(attEl, attKey, attPath, slotName);
                    else if (type == "clipping") attOut = ReadClippingAttachment(attEl, attKey, attPath);
                    else _report.Error("VALUE_OUT_OF_RANGE", attPath + ".type", "未知附件类型：" + type + "。");

                    if (attOut != null)
                    {
                        slotAttsOut[attKey] = attOut;
                        _report.Count("attachments");
                        if (isDefault)
                        {
                            string defKey = slotName + "\u0001" + attKey;
                            defaultAttKeys.Add(defKey);
                            _defaultAttachmentKeys.Add(defKey);
                            if (type == "linkedmesh") _defaultLinkedMeshKeys.Add(defKey);
                            if (type == "mesh" && attOut["vertices"] is JsonArray va)
                            {
                                _defaultMeshVertexCounts[defKey] = va.Count;
                                bool isW = attOut["weighted"] is JsonValue wv && wv.GetValue<bool>();
                                if (isW) _defaultMeshWeighted.Add(defKey);
                                int dlen = va.Count * 2;
                                if (isW)
                                {
                                    int infCount = 0;
                                    foreach (JsonNode? vn in va) if (vn is JsonObject vo && vo["weights"] is JsonArray wa) infCount += wa.Count;
                                    dlen = infCount * 2;
                                }
                                _defaultMeshDeformLengths[defKey] = dlen;
                            }
                        }
                    }
                    else
                    {
                        string skipKey = slotName + "\u0001" + attKey;
                        _skippedAnyAttachments.Add(skipKey);
                        if (isDefault) _skippedDefaultAttachments.Add(skipKey);
                        _report.Count("skippedAttachments");
                    }
                }
                if (slotAttsOut.Count > 0) attachmentsOut[slotName] = slotAttsOut;
            }

            var skinOut = new JsonObject { ["name"] = skinName!, ["attachments"] = attachmentsOut };
            skinsOut.Add(skinOut);
            _report.Count("skins");
        }
    }

    private JsonObject? ReadRegionAttachment(JsonElement el, string attKey, string path)
    {
        CheckFields(el, path, RegionAllowed, null, "region 附件");
        bool ok = true;
        ok &= TryDouble(el, "x", path, 0d, out double x, out bool hasX);
        ok &= TryDouble(el, "y", path, 0d, out double y, out bool hasY);
        ok &= TryDouble(el, "rotation", path, 0d, out double rot, out bool hasRot);
        ok &= TryDouble(el, "scaleX", path, 1d, out double sx, out bool hasSx);
        ok &= TryDouble(el, "scaleY", path, 1d, out double sy, out bool hasSy);
        bool hasW = el.TryGetProperty("width", out JsonElement wEl);
        bool hasH = el.TryGetProperty("height", out JsonElement hEl);
        double w = 0d, h = 0d;
        ok &= TryDouble(el, "width", path, 0d, out w, out _);
        ok &= TryDouble(el, "height", path, 0d, out h, out _);
        if (!ok) return null;

        string? pathValue = null;
        if (el.TryGetProperty("path", out JsonElement pEl))
        {
            if (pEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".path", "path 必须是 string。"); return null; }
            pathValue = pEl.GetString();
        }
        string resolvedPath = string.IsNullOrEmpty(pathValue) ? attKey : pathValue!;
        bool hasSeq = el.TryGetProperty("sequence", out _);
        if (_atlasRegions != null && !hasSeq && !_atlasRegions.ContainsKey(resolvedPath))
        {
            _report.Error("REGION_NOT_FOUND", path + ".path", "region path 不在 --atlas 提供的图集中：" + resolvedPath);
            return null;
        }
        if (!hasW || !hasH)
        {
            if (_atlasRegions != null && _atlasRegions.TryGetValue(resolvedPath, out (int Width, int Height) size))
            {
                if (!hasW) { w = size.Width; hasW = true; _report.Info("ATLAS_SIZE_FALLBACK", path + ".width", "region 宽度缺省，取自 atlas： " + resolvedPath + "=" + size.Width); }
                if (!hasH) { h = size.Height; hasH = true; _report.Info("ATLAS_SIZE_FALLBACK", path + ".height", "region 高度缺省，取自 atlas： " + resolvedPath + "=" + size.Height); }
            }
            else
            {
                if (!hasW) _report.Error("MISSING_FIELD", path + ".width", "region 附件缺少 width，且未提供可用的 --atlas 区域尺寸。");
                if (!hasH) _report.Error("MISSING_FIELD", path + ".height", "region 附件缺少 height，且未提供可用的 --atlas 区域尺寸。");
                return null;
            }
        }

        string? color = null;
        if (el.TryGetProperty("color", out JsonElement cEl))
        {
            if (cEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".color", "color 必须是 8 位十六进制字符串。"); return null; }
            color = NormalizeColor(cEl.GetString(), path + ".color");
        }

        var o = new JsonObject { ["type"] = "region" };
        if (pathValue != null) o["path"] = pathValue;
        if (hasX) o["x"] = x;
        if (hasY) o["y"] = Neg(y);
        if (hasRot) o["rotation"] = Neg(rot);
        if (hasSx) o["scaleX"] = sx;
        if (hasSy) o["scaleY"] = sy;
        o["width"] = w;
        o["height"] = h;
        if (color != null) o["color"] = color;
        if (el.TryGetProperty("sequence", out JsonElement seqEl)) o["sequence"] = JsonNode.Parse(seqEl.GetRawText());
        _report.Count("regionAttachments");
        return o;
    }

    /// <summary>2026-12-21：官方 Spine 4.x linkedmesh → Stone linkedmesh（parentSlot=当前 slot；parentAttachment=parent；仅 default 父皮肤）。</summary>
    private JsonObject? ReadLinkedMeshAttachment(JsonElement el, string attKey, string attPath, string slotName)
    {
        CheckFields(el, attPath, LinkedMeshAllowed, null, "linkedmesh 附件");
        bool ok = true;
        ok &= TryString(el, "path", attPath, false, out string? pathValue);
        ok &= TryString(el, "skin", attPath, false, out string? parentSkin);
        ok &= TryString(el, "parent", attPath, true, out string? parent);
        ok &= TryBool(el, "timelines", attPath, true, out bool timelines, out bool hasTimelines);
        ok &= TryDouble(el, "width", attPath, 0d, out double width, out bool hasWidth);
        ok &= TryDouble(el, "height", attPath, 0d, out double height, out bool hasHeight);
        ok &= TryString(el, "color", attPath, false, out string? color);
        if (!ok) return null;
        if (string.IsNullOrEmpty(parent)) return null;
        if (!string.IsNullOrEmpty(parentSkin) && !string.Equals(parentSkin, "default", StringComparison.Ordinal))
        {
            Unsupported("LINKEDMESH_PARENT_SKIN_UNSUPPORTED", attPath + ".skin", "linkedmesh 父皮肤 " + parentSkin + " 不是 default；Stone linkedmesh 只从 default 皮肤解析父附件，已跳过。");
            return null;
        }
        if (hasTimelines && !timelines) _report.Warning("LINKEDMESH_TIMELINES_FALSE_IGNORED", attPath + ".timelines", "linkedmesh.timelines=false 的语义（不继承父 timelines）Stone 未建模；按普通 linkedmesh 导入。");
        // 若父附件已可知且不是 mesh/linkedmesh，则提前 Unsupported（best-effort 可跳过；否则交由 Reader 校验）。
        string pk = slotName + "\u0001" + parent!;
        if (_defaultAttachmentKeys.Contains(pk) && !_defaultMeshVertexCounts.ContainsKey(pk) && !_defaultLinkedMeshKeys.Contains(pk))
        {
            Unsupported("LINKEDMESH_PARENT_NOT_MESH", attPath + ".parent", "linkedmesh 父附件 " + slotName + "/" + parent + " 不是 mesh/linkedmesh；已跳过 linkedmesh。");
            return null;
        }
        var o = new JsonObject { ["type"] = "linkedmesh", ["parentSlot"] = slotName, ["parentAttachment"] = parent! };
        if (!string.IsNullOrEmpty(pathValue)) o["path"] = pathValue!;
        if (hasWidth) o["width"] = width;
        if (hasHeight) o["height"] = height;
        if (!string.IsNullOrEmpty(color)) o["color"] = color!;
        return o;
    }

    /// <summary>2026-12-21：官方 Spine 4.x clipping → Stone clipping（end→endSlot；扁平 vertices 转 {x,y} 并 y 取反；加权 clipping 暂不支持）。</summary>
    private JsonObject? ReadClippingAttachment(JsonElement el, string attKey, string attPath)
    {
        CheckFields(el, attPath, ClippingAllowed, null, "clipping 附件");
        bool ok = true;
        ok &= TryString(el, "path", attPath, false, out string? pathValue);
        ok &= TryString(el, "end", attPath, false, out string? end);
        ok &= TryString(el, "color", attPath, false, out string? color);
        ok &= TryInt(el, "vertexCount", attPath, 0, out int declaredCount, out bool hasCount);
        if (!ok) return null;
        JsonElement vEl = default;
        if (!el.TryGetProperty("vertices", out vEl) || vEl.ValueKind != JsonValueKind.Array) { _report.Error("MISSING_FIELD", attPath + ".vertices", "clipping 缺少 vertices 数组。"); return null; }
        int n = vEl.GetArrayLength();
        var outVerts = new JsonArray();
        if (n > 0 && vEl[0].ValueKind == JsonValueKind.Object)
        {
            // 兼容对象形式（Stone/测试）：{x,y}，y 取反。
            for (int i = 0; i < n; i++)
            {
                JsonElement ve = vEl[i]; string vp = attPath + ".vertices[" + i + "]";
                if (ve.ValueKind != JsonValueKind.Object || !ve.TryGetProperty("x", out JsonElement xe) || !ve.TryGetProperty("y", out JsonElement ye) || xe.ValueKind != JsonValueKind.Number || ye.ValueKind != JsonValueKind.Number || !xe.TryGetDouble(out double vx) || !ye.TryGetDouble(out double vy) || !double.IsFinite(vx) || !double.IsFinite(vy))
                { _report.Error("TYPE_MISMATCH", vp, "clipping 顶点必须是有限 {x,y}。"); return null; }
                outVerts.Add(new JsonObject { ["x"] = vx, ["y"] = Neg(vy) });
            }
        }
        else
        {
            if (n % 2 != 0) { _report.Error("TYPE_MISMATCH", attPath + ".vertices", "clipping 扁平 vertices 长度必须为偶数（x,y 交替）。"); return null; }
            int vc = hasCount ? declaredCount : n / 2;
            if (n != vc * 2)
            {
                Unsupported("WEIGHTED_CLIPPING_UNSUPPORTED", attPath + ".vertices", "clipping vertices 长度 " + n + " ≠ vertexCount×2=" + (vc * 2) + "（Spine weighted clipping）暂不支持；已跳过该附件。");
                return null;
            }
            for (int i = 0; i < vc; i++)
            {
                if (vEl[i * 2].ValueKind != JsonValueKind.Number || vEl[i * 2 + 1].ValueKind != JsonValueKind.Number || !vEl[i * 2].TryGetDouble(out double vx) || !vEl[i * 2 + 1].TryGetDouble(out double vy) || !double.IsFinite(vx) || !double.IsFinite(vy))
                { _report.Error("TYPE_MISMATCH", attPath + ".vertices[" + (i * 2) + "]", "clipping 顶点分量必须是有限数字。"); return null; }
                outVerts.Add(new JsonObject { ["x"] = vx, ["y"] = Neg(vy) });
            }
        }
        var o = new JsonObject { ["type"] = "clipping" };
        if (!string.IsNullOrEmpty(pathValue)) o["path"] = pathValue!;
        if (!string.IsNullOrEmpty(end)) o["endSlot"] = end!;
        if (!string.IsNullOrEmpty(color)) o["color"] = color!;
        o["vertices"] = outVerts;
        return o;
    }

    private JsonObject? ReadMeshAttachment(JsonElement el, string attKey, string path)
    {
        CheckFields(el, path, MeshAllowed, MeshNonessential, "mesh 附件");

        string? pathValue = null;
        if (el.TryGetProperty("path", out JsonElement pEl))
        {
            if (pEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".path", "path 必须是 string。"); return null; }
            pathValue = pEl.GetString();
        }
        string resolvedPath = string.IsNullOrEmpty(pathValue) ? attKey : pathValue!;
        if (_atlasRegions != null && !_atlasRegions.ContainsKey(resolvedPath))
        {
            _report.Error("REGION_NOT_FOUND", path + ".path", "mesh path 不在 --atlas 提供的图集中：" + resolvedPath);
            return null;
        }

        if (!el.TryGetProperty("uvs", out JsonElement uvsEl) || uvsEl.ValueKind != JsonValueKind.Array)
        {
            _report.Error("MISSING_FIELD", path + ".uvs", "mesh 附件缺少 uvs 数组。");
            return null;
        }
        var uvs = new List<double>();
        foreach (JsonElement u in uvsEl.EnumerateArray())
        {
            if (u.ValueKind != JsonValueKind.Number || !u.TryGetDouble(out double d) || !double.IsFinite(d)) { _report.Error("TYPE_MISMATCH", path + ".uvs", "uvs 元素必须是有限数字。"); return null; }
            uvs.Add(d);
        }
        if (uvs.Count % 2 != 0 || uvs.Count == 0) { _report.Error("VALUE_OUT_OF_RANGE", path + ".uvs", "uvs 长度必须为非零偶数（2V）。"); return null; }
        int vertexCount = uvs.Count / 2;
        // 2026-12-21：官方 mesh uvs 是 region 归一化；提供 atlas 区域元数据时转成 Stone 需要的页归一化 UV（含 rotate90）。
        if (_atlasRegionInfos != null && _atlasRegionInfos.TryGetValue(resolvedPath, out AtlasRegionImportInfo? ari) && ari.PageWidth > 0 && ari.PageHeight > 0)
        {
            var pageUvs = new List<double>(uvs.Count);
            for (int i = 0; i < uvs.Count; i += 2)
            {
                double ru = uvs[i], rv = uvs[i + 1], pu, pv;
                // 2026-12-21：官方 mesh regionUVs 是**原图**归一化；trim 时把 UV 原点移到原图左上并扩大到 orig 尺寸
                // （对齐 MeshAttachment.updateRegion；之前用裁剪后 Width/Height 会在裁剪区域上错位采样/错位绘制）。
                double u0, v0, w0, h0;
                if (ari.Rotate)
                {
                    u0 = (ari.X - (ari.OriginalHeight - ari.OffsetY - ari.Height)) / ari.PageWidth;
                    v0 = (ari.Y - (ari.OriginalWidth - ari.OffsetX - ari.Width)) / ari.PageHeight;
                    w0 = ari.OriginalHeight / (double)ari.PageWidth;
                    h0 = ari.OriginalWidth / (double)ari.PageHeight;
                    pu = u0 + rv * w0;
                    pv = v0 + (1d - ru) * h0;
                }
                else
                {
                    u0 = (ari.X - ari.OffsetX) / ari.PageWidth;
                    v0 = (ari.Y - (ari.OriginalHeight - ari.OffsetY - ari.Height)) / ari.PageHeight;
                    w0 = ari.OriginalWidth / (double)ari.PageWidth;
                    h0 = ari.OriginalHeight / (double)ari.PageHeight;
                    pu = u0 + ru * w0;
                    pv = v0 + rv * h0;
                }
                pageUvs.Add(pu); pageUvs.Add(pv);
            }
            uvs = pageUvs;
        }

        if (!el.TryGetProperty("triangles", out JsonElement triEl) || triEl.ValueKind != JsonValueKind.Array)
        {
            _report.Error("MISSING_FIELD", path + ".triangles", "mesh 附件缺少 triangles 数组。");
            return null;
        }
        var triangles = new List<int>();
        foreach (JsonElement t in triEl.EnumerateArray())
        {
            if (t.ValueKind != JsonValueKind.Number || !t.TryGetInt32(out int idx)) { _report.Error("TYPE_MISMATCH", path + ".triangles", "triangles 元素必须是整数。"); return null; }
            triangles.Add(idx);
        }

        if (!el.TryGetProperty("vertices", out JsonElement vertsEl) || vertsEl.ValueKind != JsonValueKind.Array)
        {
            _report.Error("MISSING_FIELD", path + ".vertices", "mesh 附件缺少 vertices 数组。");
            return null;
        }
        var flat = new List<double>();
        foreach (JsonElement v in vertsEl.EnumerateArray())
        {
            if (v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out double d) || !double.IsFinite(d))
            {
                _report.Error("TYPE_MISMATCH", path + ".vertices", "Spine 风格 mesh vertices 必须是数字扁平数组（x,y 或 1+4*n 权重项）。");
                return null;
            }
            flat.Add(d);
        }

        bool weighted = flat.Count > uvs.Count;
        if (el.TryGetProperty("weighted", out JsonElement weightedEl))
        {
            if (weightedEl.ValueKind != JsonValueKind.True && weightedEl.ValueKind != JsonValueKind.False) { _report.Error("TYPE_MISMATCH", path + ".weighted", "weighted 必须是 bool。"); return null; }
            weighted = weightedEl.ValueKind == JsonValueKind.True;
        }

        var vertsOut = new JsonArray();
        if (!weighted)
        {
            if (flat.Count != 2 * vertexCount)
            {
                _report.Error("MESH_VERTEX_SHAPE", path + ".vertices", "非加权 mesh 的 vertices 应为 2V 个数字（x,y 交替）；实际 " + flat.Count + "，V=" + vertexCount + "。");
                return null;
            }
            for (int v = 0; v < vertexCount; v++)
            {
                var vo = new JsonObject { ["x"] = flat[v * 2], ["y"] = Neg(flat[v * 2 + 1]) };
                vertsOut.Add(vo);
            }
        }
        else
        {
            int p = 0;
            for (int v = 0; v < vertexCount; v++)
            {
                if (p >= flat.Count) { _report.Error("MESH_WEIGHT_COUNT", path + ".vertices", "加权 mesh 的 vertices 数据在顶点 " + v + " 处提前结束。"); return null; }
                double bcRaw = flat[p++];
                if (Math.Abs(bcRaw - Math.Round(bcRaw)) > 1e-9 || bcRaw < 1 || bcRaw > 8) { _report.Error("MESH_WEIGHT_COUNT", path + ".vertices", "顶点 " + v + " 的骨骼影响数必须在 1..8：" + bcRaw); return null; }
                int bc = (int)Math.Round(bcRaw);
                if (p + bc * 4 > flat.Count) { _report.Error("MESH_WEIGHT_COUNT", path + ".vertices", "顶点 " + v + " 的权重项数量不足（需 " + (bc * 4) + " 个数字）。"); return null; }
                var weightsOut = new JsonArray();
                for (int j = 0; j < bc; j++)
                {
                    double boneIdxRaw = flat[p++];
                    double wx = flat[p++];
                    double wy = flat[p++];
                    double ww = flat[p++];
                    if (Math.Abs(boneIdxRaw - Math.Round(boneIdxRaw)) > 1e-9) { _report.Error("TYPE_MISMATCH", path + ".vertices", "顶点 " + v + " 的骨索引必须是整数。"); return null; }
                    int bi = (int)Math.Round(boneIdxRaw);
                    if (bi < 0 || bi >= _bones.Count) { _report.Error("REF_NOT_FOUND", path + ".vertices", "顶点 " + v + " 的骨索引越界：" + bi); return null; }
                    if (!(ww > 0d) || !double.IsFinite(ww)) { _report.Error("MESH_WEIGHT_VALUE", path + ".vertices", "顶点 " + v + " 的权重必须 > 0 且有限：" + ww); return null; }
                    weightsOut.Add(new JsonObject { ["bone"] = _bones[bi], ["x"] = wx, ["y"] = Neg(wy), ["weight"] = ww });
                }
                vertsOut.Add(new JsonObject { ["weights"] = weightsOut });
            }
            if (p != flat.Count) { _report.Error("MESH_VERTEX_SHAPE", path + ".vertices", "加权 mesh 的 vertices 末尾有 " + (flat.Count - p) + " 个多余数字。"); return null; }
        }

        var o = new JsonObject { ["type"] = "mesh" };
        if (pathValue != null) o["path"] = pathValue;
        if (weighted) o["weighted"] = true;
        var uvsOut = new JsonArray();
        foreach (double u in uvs) uvsOut.Add(u);
        o["uvs"] = uvsOut;
        var triOut = new JsonArray();
        foreach (int t in triangles) triOut.Add(t);
        o["triangles"] = triOut;
        o["vertices"] = vertsOut;

        if (el.TryGetProperty("hull", out JsonElement hullEl))
        {
            var hullOut = new JsonArray();
            if (hullEl.ValueKind == JsonValueKind.Number && hullEl.TryGetInt32(out int hullCount))
            {
                if (hullCount < 0 || hullCount > vertexCount) { _report.Error("VALUE_OUT_OF_RANGE", path + ".hull", "hull 顶点数必须在 0..V：" + hullCount); return null; }
                for (int h = 0; h < hullCount; h++) hullOut.Add(h);
            }
            else if (hullEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement h in hullEl.EnumerateArray())
                {
                    if (h.ValueKind != JsonValueKind.Number || !h.TryGetInt32(out int hi)) { _report.Error("TYPE_MISMATCH", path + ".hull", "hull 数组元素必须是整数。"); return null; }
                    hullOut.Add(hi);
                }
            }
            else { _report.Error("TYPE_MISMATCH", path + ".hull", "hull 必须是整数（Spine 风格首部 hull 顶点数）或整数索引数组。"); return null; }
            if (hullOut.Count > 0) o["hull"] = hullOut;
        }

        bool okH = TryDouble(el, "width", path, 0d, out double mw, out bool hasMw);
        okH &= TryDouble(el, "height", path, 0d, out double mh, out bool hasMh);
        if (!okH) return null;
        if (hasMw) o["width"] = mw;
        if (hasMh) o["height"] = mh;
        if (el.TryGetProperty("color", out JsonElement cEl))
        {
            if (cEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".color", "color 必须是 8 位十六进制字符串。"); return null; }
            string? color = NormalizeColor(cEl.GetString(), path + ".color");
            if (color != null) o["color"] = color;
        }

        if (el.TryGetProperty("sequence", out JsonElement seqEl2)) o["sequence"] = JsonNode.Parse(seqEl2.GetRawText());
        _report.Count("meshAttachments");
        _report.Count("meshVertices", vertexCount);
        _report.Count("meshTriangles", triangles.Count / 3);
        return o;
    }

    private JsonObject? ReadPointAttachment(JsonElement el, string attKey, string path)
    {
        CheckFields(el, path, PointAllowed, null, "point 附件");
        bool ok = true;
        ok &= TryDouble(el, "x", path, 0d, out double x, out bool hasX);
        ok &= TryDouble(el, "y", path, 0d, out double y, out bool hasY);
        ok &= TryDouble(el, "rotation", path, 0d, out double rot, out bool hasRot);
        if (!ok) return null;
        string? pathValue = null;
        if (el.TryGetProperty("path", out JsonElement pEl))
        {
            if (pEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".path", "path 必须是 string。"); return null; }
            pathValue = pEl.GetString();
        }
        string? color = null;
        if (el.TryGetProperty("color", out JsonElement cEl))
        {
            if (cEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".color", "color 必须是 8 位十六进制字符串。"); return null; }
            color = NormalizeColor(cEl.GetString(), path + ".color");
        }
        var o = new JsonObject { ["type"] = "point" };
        if (pathValue != null) o["path"] = pathValue;
        if (hasX) o["x"] = x;
        if (hasY) o["y"] = Neg(y);
        if (hasRot) o["rotation"] = Neg(rot);
        if (color != null) o["color"] = color;
        _report.Count("pointAttachments");
        return o;
    }

    /// <summary>Spine boundingbox 的顶点是扁平数字（未加权时 2V 个）；Stone P2-C1 只接受未加权局部点，输出 {x,y} 对象并做 Y 取反。</summary>
    private JsonObject? ReadBoundingBoxAttachment(JsonElement el, string attKey, string path)
    {
        CheckFields(el, path, BoundingBoxAllowed, null, "boundingbox 附件");
        string? pathValue = null;
        if (el.TryGetProperty("path", out JsonElement pEl))
        {
            if (pEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".path", "path 必须是 string。"); return null; }
            pathValue = pEl.GetString();
        }
        if (!el.TryGetProperty("vertices", out JsonElement vertsEl) || vertsEl.ValueKind != JsonValueKind.Array)
        {
            _report.Error("MISSING_FIELD", path + ".vertices", "boundingbox 附件缺少 vertices 数组。");
            return null;
        }
        var flat = new List<double>();
        foreach (JsonElement v in vertsEl.EnumerateArray())
        {
            if (v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out double d) || !double.IsFinite(d)) { _report.Error("TYPE_MISMATCH", path + ".vertices", "boundingbox 的 Spine 风格 vertices 必须是数字扁平数组。"); return null; }
            flat.Add(d);
        }
        int declared = -1;
        if (el.TryGetProperty("vertexCount", out JsonElement vcEl))
        {
            if (vcEl.ValueKind != JsonValueKind.Number || !vcEl.TryGetInt32(out declared)) { _report.Error("TYPE_MISMATCH", path + ".vertexCount", "vertexCount 必须是整数。"); return null; }
        }
        int vertexCount;
        if (declared >= 0)
        {
            vertexCount = declared;
            if (vertexCount > 0 && flat.Count > vertexCount * 2)
            {
                Unsupported("BBOX_WEIGHTED_UNSUPPORTED", path + ".vertices", "Spine 加权 boundingbox（vertices 数 > 2×vertexCount）不在 Stone P2-C1 schema（仅未加权局部点）；本次未导入该附件。");
                return null;
            }
            if (flat.Count != vertexCount * 2) { _report.Error("VALUE_OUT_OF_RANGE", path + ".vertices", "boundingbox vertices 长度必须为 2×vertexCount=" + (vertexCount * 2) + "，实际 " + flat.Count + "。"); return null; }
        }
        else
        {
            if (flat.Count % 2 != 0) { _report.Error("TYPE_MISMATCH", path + ".vertices", "boundingbox vertices 扁平数字数组长度必须为偶数（x,y 交替）。"); return null; }
            vertexCount = flat.Count / 2;
        }
        var vertsOut = new JsonArray();
        for (int i = 0; i < vertexCount; i++) vertsOut.Add(new JsonObject { ["x"] = flat[i * 2], ["y"] = Neg(flat[i * 2 + 1]) });
        var o = new JsonObject { ["type"] = "boundingbox" };
        if (pathValue != null) o["path"] = pathValue;
        o["vertices"] = vertsOut;
        if (el.TryGetProperty("color", out JsonElement cEl))
        {
            if (cEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".color", "color 必须是 8 位十六进制字符串。"); return null; }
            string? color = NormalizeColor(cEl.GetString(), path + ".color");
            if (color != null) o["color"] = color;
        }
        _report.Count("boundingBoxAttachments");
        return o;
    }

    /// <summary>Spine 4.x path 附件：扁平 vertices → Stone [{x,y}]（Y 取反）；closed/constantSpeed 透传；vertexCount/lengths 不写出。</summary>
    private JsonObject? ReadPathAttachment(JsonElement el, string attKey, string path)
    {
        CheckFields(el, path, PathAttachmentAllowed, PathAttachmentNonessential, "path 附件");
        string? pathValue = null;
        if (el.TryGetProperty("path", out JsonElement pEl))
        {
            if (pEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".path", "path 必须是 string。"); return null; }
            pathValue = pEl.GetString();
        }
        bool closed = false, constantSpeed = false;
        if (el.TryGetProperty("closed", out JsonElement closedEl))
        {
            if (closedEl.ValueKind != JsonValueKind.True && closedEl.ValueKind != JsonValueKind.False) { _report.Error("TYPE_MISMATCH", path + ".closed", "closed 必须是 bool。"); return null; }
            closed = closedEl.GetBoolean();
        }
        if (el.TryGetProperty("constantSpeed", out JsonElement csEl))
        {
            if (csEl.ValueKind != JsonValueKind.True && csEl.ValueKind != JsonValueKind.False) { _report.Error("TYPE_MISMATCH", path + ".constantSpeed", "constantSpeed 必须是 bool。"); return null; }
            constantSpeed = csEl.GetBoolean();
        }
        if (!el.TryGetProperty("vertices", out JsonElement vertsEl) || vertsEl.ValueKind != JsonValueKind.Array)
        {
            _report.Error("MISSING_FIELD", path + ".vertices", "path 附件缺少 vertices 数组。");
            return null;
        }
        var pts = new List<(double X, double Y)>();
        bool flat = false, objects = false;
        var flatNums = new List<double>();
        foreach (JsonElement v in vertsEl.EnumerateArray())
        {
            if (v.ValueKind == JsonValueKind.Number)
            {
                if (objects) { _report.Error("TYPE_MISMATCH", path + ".vertices", "path vertices 不能混用数字与 {x,y} 对象。"); return null; }
                if (!v.TryGetDouble(out double d) || !double.IsFinite(d)) { _report.Error("NON_FINITE_NUMBER", path + ".vertices", "path vertices 必须为有限数字。"); return null; }
                flat = true; flatNums.Add(d);
            }
            else if (v.ValueKind == JsonValueKind.Object)
            {
                if (flat) { _report.Error("TYPE_MISMATCH", path + ".vertices", "path vertices 不能混用数字与 {x,y} 对象。"); return null; }
                objects = true;
                if (!v.TryGetProperty("x", out JsonElement vx) || vx.ValueKind != JsonValueKind.Number || !vx.TryGetDouble(out double px) || !double.IsFinite(px)) { _report.Error("TYPE_MISMATCH", path + ".vertices", "path 顶点 x 必须是有限数字。"); return null; }
                if (!v.TryGetProperty("y", out JsonElement vy) || vy.ValueKind != JsonValueKind.Number || !vy.TryGetDouble(out double py) || !double.IsFinite(py)) { _report.Error("TYPE_MISMATCH", path + ".vertices", "path 顶点 y 必须是有限数字。"); return null; }
                pts.Add((px, py));
            }
            else { _report.Error("TYPE_MISMATCH", path + ".vertices", "path 顶点必须是数字（Spine 扁平）或 {x,y} 对象。"); return null; }
        }
        if (flat)
        {
            if (flatNums.Count % 2 != 0) { _report.Error("TYPE_MISMATCH", path + ".vertices", "path 扁平 vertices 长度必须为偶数（x,y 交替）。"); return null; }
            for (int i = 0; i < flatNums.Count; i += 2) pts.Add((flatNums[i], flatNums[i + 1]));
        }
        if (pts.Count == 0) { _report.Error("VALUE_OUT_OF_RANGE", path + ".vertices", "path 顶点不能为空。"); return null; }
        int originalPointCount = pts.Count;
        // Spine 官方 JSON 的 path 控制点应为 3N+1；Bone-2D legacy42 的合成样例给出非标准数量（9 / 12）。
        // 为可导入性按 lengths（若存在：N=lengths.Count）归一化到最近合法控制点数，并明确警告（可能改变曲线形状）。
        int lengthCount = 0;
        if (el.TryGetProperty("lengths", out JsonElement lenEl) && lenEl.ValueKind == JsonValueKind.Array) lengthCount = lenEl.GetArrayLength();
        int targetPoints = lengthCount > 0 ? 3 * lengthCount + 1 : 3 * ((pts.Count - 1) / 3) + 1;
        if (pts.Count >= 4 && pts.Count != targetPoints)
        {
            if (pts.Count > targetPoints) pts.RemoveRange(targetPoints, pts.Count - targetPoints);
            else { while (pts.Count < targetPoints) pts.Add(closed ? pts[0] : pts[^1]); }
            _report.Warning("PATH_VERTEX_COUNT_NORMALIZED", path + ".vertices", "path 控制点数 " + originalPointCount + " 不是标准 3N+1；已按 lengths=" + lengthCount + " 归一化为 " + targetPoints + " 个控制点（可能改变曲线形状）。");
        }
        if (el.TryGetProperty("vertexCount", out JsonElement vcEl))
        {
            if (vcEl.ValueKind != JsonValueKind.Number || !vcEl.TryGetInt32(out int declared)) { _report.Error("TYPE_MISMATCH", path + ".vertexCount", "vertexCount 必须是整数。"); return null; }
            if (declared != pts.Count && declared != originalPointCount) { _report.Error("VALUE_OUT_OF_RANGE", path + ".vertices", "path 顶点数与 vertexCount 不符：" + pts.Count + " != " + declared + "。"); return null; }
        }
        var vertsOut = new JsonArray();
        foreach ((double px, double py) in pts) vertsOut.Add(new JsonObject { ["x"] = px, ["y"] = Neg(py) });

        var o = new JsonObject { ["type"] = "path" };
        if (pathValue != null) o["path"] = pathValue;
        if (closed) o["closed"] = true;
        if (constantSpeed) o["constantSpeed"] = true;
        o["vertices"] = vertsOut;
        if (el.TryGetProperty("color", out JsonElement cEl))
        {
            if (cEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".color", "color 必须是 8 位十六进制字符串。"); return null; }
            string? color = NormalizeColor(cEl.GetString(), path + ".color");
            if (color != null) o["color"] = color;
        }
        _report.Count("pathAttachments");
        return o;
    }

    // ============================================================================================
    // events（顶层事件定义）
    // ============================================================================================

    private JsonObject ReadEvents(JsonElement eventsEl)
    {
        var eventsOut = new JsonObject();
        foreach (JsonProperty prop in eventsEl.EnumerateObject())
        {
            string name = prop.Name;
            string path = "events." + name;
            JsonElement el = prop.Value;
            if (el.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", path, "事件定义必须是 object。"); continue; }
            CheckFields(el, path, EventAllowed, null, "event");
            if (!EventNameRegex.IsMatch(name)) { _report.Error("EVENT_NAME_INVALID", path, "事件名必须是合法 C# 标识符（目标 [EventCallback] 方法名）：" + name); continue; }
            var o = new JsonObject();
            bool ok = true;
            if (el.TryGetProperty("int", out JsonElement intEl))
            {
                if (intEl.ValueKind == JsonValueKind.Number && intEl.TryGetInt32(out int iv)) o["int"] = iv;
                else { _report.Error("TYPE_MISMATCH", path + ".int", "事件 int 必须是 Int32 整数。"); ok = false; }
            }
            if (el.TryGetProperty("float", out JsonElement fEl))
            {
                if (fEl.ValueKind == JsonValueKind.Number && fEl.TryGetDouble(out double fv) && double.IsFinite(fv)) o["float"] = fv;
                else { _report.Error("TYPE_MISMATCH", path + ".float", "事件 float 必须是有限数字。"); ok = false; }
            }
            if (el.TryGetProperty("string", out JsonElement sEl))
            {
                if (sEl.ValueKind == JsonValueKind.String) o["string"] = sEl.GetString();
                else { _report.Error("TYPE_MISMATCH", path + ".string", "事件 string 必须是字符串。"); ok = false; }
            }
            if (!ok) continue;
            // Stone 事件定义只允许 int/float/string 至多一个非默认值；官方 Spine 4.2 可同时给三个。
            // 投影到 Stone 时保留 string（若存在），否则 float，再否则 int；其余丢弃并警告。
            int payloadFields = (o.ContainsKey("int") ? 1 : 0) + (o.ContainsKey("float") ? 1 : 0) + (o.ContainsKey("string") ? 1 : 0);
            if (payloadFields > 1)
            {
                _report.Warning("EVENT_PAYLOAD_PROJECTED", path, "Spine 4.2 事件定义同时含多个 payload 字段；Stone 只支持至多一个（保留 string>float>int），已丢弃其余。");
                if (o.ContainsKey("string")) { o.Remove("int"); o.Remove("float"); }
                else if (o.ContainsKey("float")) o.Remove("int");
            }
            eventsOut[name] = o;
            _eventNames.Add(name);
            _report.Count("events");
        }
        return eventsOut;
    }

    // ============================================================================================
    // constraints（4.3 constraints[] / 4.0–4.2 根级 ik|transform 数组）
    // ============================================================================================

    private void ReadConstraints(JsonElement root, JsonArray constraintsOut)
    {
        var entries = new List<(JsonElement El, string Path, string? ImplicitType)>();
        bool hasConstraintsArray = root.TryGetProperty("constraints", out JsonElement constraintsEl);
        if (hasConstraintsArray)
        {
            if (constraintsEl.ValueKind != JsonValueKind.Array)
            {
                _report.Error("TYPE_MISMATCH", "constraints", "constraints 必须是数组。");
            }
            else
            {
                for (int i = 0; i < constraintsEl.GetArrayLength(); i++) entries.Add((constraintsEl[i], "constraints[" + i + "]", null));
            }
            foreach (string legacyName in RootLegacyConstraintArrays)
            {
                if (root.TryGetProperty(legacyName, out JsonElement legacyEl) && legacyEl.ValueKind == JsonValueKind.Array && legacyEl.GetArrayLength() > 0)
                    _report.Error("AMBIGUOUS_CONSTRAINTS", legacyName, "输入同时含 constraints[] 与根级 " + legacyName + " 数组；请在输入中只使用一种形态。");
            }
        }
        else
        {
            // 4.0–4.2：根级 ik / transform 分开数组；按输入对象中的出现顺序合并（同 order 的 tie-break = 合并后的文件序）。
            foreach (JsonProperty prop in root.EnumerateObject())
            {
                if (!RootLegacyConstraintArrays.Contains(prop.Name, StringComparer.Ordinal)) continue;
                if (prop.Value.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", prop.Name, prop.Name + " 必须是数组。"); continue; }
                int n = prop.Value.GetArrayLength();
                if (n == 0) continue;
                if (prop.Name is "ik" or "transform" or "path" or "physics" or "slider")
                {
                    for (int i = 0; i < n; i++) entries.Add((prop.Value[i], prop.Name + "[" + i + "]", prop.Name));
                }
                else
                {
                    Unsupported("CONSTRAINT_TYPE_UNSUPPORTED", prop.Name, "Spine 4.x 的 " + prop.Name + " 约束（" + n + " 项）不在本导入器支持范围（仅 ik / transform / path / physics）。");
                }
            }
        }

        foreach (var (el, path, implicitType) in entries)
        {
            if (el.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", path, "约束必须是 object。"); continue; }
            string? type = implicitType;
            if (type == null)
            {
                if (!el.TryGetProperty("type", out JsonElement typeEl) || typeEl.ValueKind != JsonValueKind.String)
                {
                    _report.Error("MISSING_FIELD", path + ".type", "4.3 风格 constraints[] 的约束需要 type（ik / transform / path / physics）。");
                    continue;
                }
                type = typeEl.GetString();
            }
            JsonObject? o = type switch
            {
                "ik" => ReadIkConstraint(el, path),
                "transform" => ReadTransformConstraint(el, path),
                "path" => ReadPathConstraint(el, path),
                "physics" => ReadPhysicsConstraint(el, path),
                "slider" => ReadSliderConstraint(el, path),
                _ => null,
            };
            if (o != null)
            {
                constraintsOut.Add(o);
                string? addedName = o["name"]?.GetValue<string>();
                if (addedName != null && type != null) _constraintTypes[addedName] = type;
                _report.Count("constraints");
            }
            else if (type is not ("ik" or "transform" or "path" or "physics" or "slider"))
            {
                Unsupported("CONSTRAINT_TYPE_UNSUPPORTED", path + ".type", "约束类型 " + type + " 不在本导入器支持范围（仅 ik / transform / path / physics / slider）。");
            }
        }
    }

    private JsonObject? ReadIkConstraint(JsonElement el, string path)
    {
        CheckFields(el, path, IkAllowed, null, "ik 约束");
        if (!TryString(el, "name", path, true, out string? name) || string.IsNullOrEmpty(name)) return null;
        if (!_constraintNames.Add(name!)) { _report.Error("DUPLICATE_NAME", path + ".name", "约束重名：" + name); return null; }
        if (el.TryGetProperty("skin", out JsonElement skinEl))
        {
            if (skinEl.ValueKind == JsonValueKind.True)
            {
                _report.Warning("CONSTRAINT_SKIN_IGNORED", path + ".skin", "skin:true 标记的皮肤粒度约束语义不支持；约束仍按普通约束导入。");
            }
            if (skinEl.ValueKind != JsonValueKind.True && skinEl.ValueKind != JsonValueKind.False && skinEl.ValueKind != JsonValueKind.Null) { _report.Error("TYPE_MISMATCH", path + ".skin", "skin 必须是 bool。"); _constraintNames.Remove(name!); return null; }
        }
        if (!TryInt(el, "order", path, 0, out int order, out bool hasOrder)) { _constraintNames.Remove(name!); return null; }
        if (!TryStringArray(el, "bones", path, required: true, out List<string>? bones)) { _constraintNames.Remove(name!); return null; }
        if (!TryString(el, "target", path, true, out string? target) || string.IsNullOrEmpty(target)) { _constraintNames.Remove(name!); return null; }
        bool ok = true;
        ok &= TryDouble(el, "mix", path, 1d, out double mix, out bool hasMix);
        ok &= TryBool(el, "bendPositive", path, true, out bool bendPositive, out bool hasBend);
        ok &= TryBool(el, "compress", path, false, out bool compress, out bool hasCompress);
        ok &= TryBool(el, "stretch", path, false, out bool stretch, out bool hasStretch);
        ok &= TryBool(el, "uniform", path, false, out bool uniform, out bool hasUniform);
        ok &= TryDouble(el, "softness", path, 0d, out double softness, out bool hasSoftness);
        ok &= TryInt(el, "scaleYMode", path, -1, out int scaleYMode, out bool hasScaleYMode);
        if (hasScaleYMode && (scaleYMode < 0 || scaleYMode > 2)) { _report.Error("VALUE_OUT_OF_RANGE", path + ".scaleYMode", "scaleYMode 只接受 0/1/2：" + scaleYMode); ok = false; }
        if (!ok) { _constraintNames.Remove(name!); return null; }

        var o = new JsonObject { ["type"] = "ik", ["name"] = name! };
        if (hasOrder) o["order"] = order;
        var bonesOut = new JsonArray();
        foreach (string b in bones!) bonesOut.Add(b);
        o["bones"] = bonesOut;
        o["target"] = target!;
        if (hasMix) o["mix"] = mix;
        // 2026-12-21 修正：Stone IK 求解器与 Spine bendPositive 的符号约定一致，**不再取反**。
        // 之前取反会让 2 骨 IK 膝盖/肘弯到反侧（UNIT_C_JOO 腿反向）。
        o["bendPositive"] = bendPositive;
        if (hasCompress && compress) o["compress"] = true;
        if (hasStretch && stretch) o["stretch"] = true;
        if (hasUniform && uniform) o["uniform"] = true;
        if (hasScaleYMode) o["scaleYMode"] = scaleYMode;
        if (hasSoftness) o["softness"] = softness;
        return o;
    }

    private JsonObject? ReadTransformConstraint(JsonElement el, string path)
    {
        CheckFields(el, path, TransformAllowed, null, "transform 约束");
        if (!TryString(el, "name", path, true, out string? name) || string.IsNullOrEmpty(name)) return null;
        if (!_constraintNames.Add(name!)) { _report.Error("DUPLICATE_NAME", path + ".name", "约束重名：" + name); return null; }
        if (el.TryGetProperty("skin", out JsonElement skinEl))
        {
            if (skinEl.ValueKind == JsonValueKind.True)
            {
                _report.Warning("CONSTRAINT_SKIN_IGNORED", path + ".skin", "skin:true 标记的皮肤粒度约束语义不支持；约束仍按普通约束导入。");
            }
            if (skinEl.ValueKind != JsonValueKind.True && skinEl.ValueKind != JsonValueKind.False && skinEl.ValueKind != JsonValueKind.Null) { _report.Error("TYPE_MISMATCH", path + ".skin", "skin 必须是 bool。"); _constraintNames.Remove(name!); return null; }
        }
        if (!TryInt(el, "order", path, 0, out int order, out bool hasOrder)) { _constraintNames.Remove(name!); return null; }

        // Spine 的 transform 约束用 target 表示源骨；Stone 用 source。两者都接受，优先 target。
        string? sourceName = null;
        string sourcePath = path + ".target";
        bool hasTargetProp = el.TryGetProperty("target", out _);
        bool hasSourceProp = el.TryGetProperty("source", out _);
        bool targetOk = TryString(el, "target", path, false, out string? targetName);
        bool sourceOk = TryString(el, "source", path, false, out string? sourceName2);
        if (hasTargetProp) { sourceName = targetName; sourcePath = path + ".target"; }
        if (hasSourceProp && string.IsNullOrEmpty(sourceName)) { sourceName = sourceName2; sourcePath = path + ".source"; }
        if (string.IsNullOrEmpty(sourceName)) { _report.Error("MISSING_FIELD", sourcePath, "transform 约束缺少源骨（Spine target / Stone source）。"); _constraintNames.Remove(name!); return null; }
        if (hasTargetProp && hasSourceProp && targetOk && sourceOk && !string.Equals(targetName, sourceName2, StringComparison.Ordinal))
            _report.Error("CONFLICTING_FIELD", path, "同时给出 target 与 source 且不一致；请只保留一个。");
        if (!TryStringArray(el, "bones", path, required: true, out List<string>? bones)) { _constraintNames.Remove(name!); return null; }

        bool ok = true;
        ok &= TryDouble(el, "rotation", path, 0d, out double rotation, out bool hasRotation);
        ok &= TryDouble(el, "x", path, 0d, out double tx, out bool hasX);
        ok &= TryDouble(el, "y", path, 0d, out double ty, out bool hasY);
        ok &= TryDouble(el, "scaleX", path, 0d, out double sx, out bool hasSx);
        ok &= TryDouble(el, "scaleY", path, 0d, out double sy, out bool hasSy);
        ok &= TryDouble(el, "shearY", path, 0d, out double shy, out bool hasShy);
        ok &= TryDouble(el, "rotateMix", path, 1d, out double rotateMix, out bool hasRotateMix);
        ok &= TryDouble(el, "translateMix", path, 1d, out double translateMix, out bool hasTranslateMix);
        ok &= TryDouble(el, "scaleMix", path, 1d, out double scaleMix, out bool hasScaleMix);
        ok &= TryDouble(el, "shearMix", path, 1d, out double shearMix, out bool hasShearMix);
        // Spine 4.x 官方六 mix（可负 [-1,1]）；缺省回退旧 4 mix / 同轴值。
        ok &= TryDouble(el, "mixRotate", path, rotateMix, out double mixRotate, out bool hasMixRotate);
        ok &= TryDouble(el, "mixX", path, translateMix, out double mixX, out bool hasMixX);
        ok &= TryDouble(el, "mixY", path, mixX, out double mixY, out bool hasMixY);
        ok &= TryDouble(el, "mixScaleX", path, scaleMix, out double mixScaleX, out bool hasMixScaleX);
        ok &= TryDouble(el, "mixScaleY", path, mixScaleX, out double mixScaleY, out bool hasMixScaleY);
        ok &= TryDouble(el, "mixShearY", path, shearMix, out double mixShearY, out bool hasMixShearY);
        bool hasOfficialSixMix = hasMixRotate || hasMixX || hasMixY || hasMixScaleX || hasMixScaleY || hasMixShearY;
        ok &= TryBool(el, "local", path, false, out bool local, out bool hasLocal);
        ok &= TryBool(el, "relative", path, false, out bool relative, out bool hasRelative);
        ok &= TryBool(el, "localSource", path, local, out bool localSource, out bool hasLocalSource);
        ok &= TryBool(el, "localTarget", path, local, out bool localTarget, out bool hasLocalTarget);
        ok &= TryBool(el, "additive", path, relative, out bool additive, out bool hasAdditive);
        ok &= TryBool(el, "clamp", path, false, out bool clamp, out bool hasClamp);
        JsonArray? propsOut = null;
        if (el.TryGetProperty("properties", out JsonElement propsEl))
        {
            if (propsEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path + ".properties", "transform.properties 必须是数组。"); ok = false; }
            else
            {
                propsOut = new JsonArray(); int fi = 0;
                foreach (JsonElement fpEl in propsEl.EnumerateArray())
                {
                    string fpp = path + ".properties[" + fi + "]";
                    if (fpEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", fpp, "From 属性必须是对象。"); ok = false; continue; }
                    if (!TryInt(fpEl, "from", fpp, 0, out int ft, out _)) { ok = false; continue; }
                    if (ft < 0 || ft > 5) { _report.Error("VALUE_OUT_OF_RANGE", fpp + ".from", "From 属性类型必须在 0..5：" + ft); ok = false; continue; }
                    if (!TryDouble(fpEl, "offset", fpp, 0d, out double fo, out _)) { ok = false; continue; }
                    if (!fpEl.TryGetProperty("to", out JsonElement toEl) || toEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", fpp + ".to", "To 必须是数组。"); ok = false; continue; }
                    var toArr = new JsonArray(); int ti = 0;
                    foreach (JsonElement tpEl in toEl.EnumerateArray())
                    {
                        string tpp = fpp + ".to[" + ti + "]";
                        if (tpEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", tpp, "To 属性必须是对象。"); ok = false; continue; }
                        if (!TryInt(tpEl, "to", tpp, 0, out int tt, out _)) { ok = false; continue; }
                        if (tt < 0 || tt > 5) { _report.Error("VALUE_OUT_OF_RANGE", tpp + ".to", "To 属性类型必须在 0..5：" + tt); ok = false; continue; }
                        if (!TryDouble(tpEl, "offset", tpp, 0d, out double tof, out _)) { ok = false; continue; }
                        if (!TryDouble(tpEl, "max", tpp, tof, out double tomax, out _)) { ok = false; continue; }
                        if (!TryDouble(tpEl, "scale", tpp, 1d, out double tosc, out _)) { ok = false; continue; }
                        bool isAngleOrY = tt == 0 || tt == 2 || tt == 5;
                        // Y 镜像：From 与 To 的“变号类型”（rotate/y/shearY）不同时，To.scale 也要取反（跨属性映射反射一致性）。
                        bool fromFlips = ft == 0 || ft == 2 || ft == 5;
                        bool scaleNeg = isAngleOrY != fromFlips;
                        toArr.Add(new JsonObject { ["to"] = tt, ["offset"] = isAngleOrY ? Neg(tof) : tof, ["max"] = isAngleOrY ? Neg(tomax) : tomax, ["scale"] = scaleNeg ? Neg(tosc) : tosc });
                        ti++;
                    }
                    bool fAng = ft == 0 || ft == 2 || ft == 5;
                    propsOut.Add(new JsonObject { ["from"] = ft, ["offset"] = fAng ? Neg(fo) : fo, ["to"] = toArr }); fi++;
                }
            }
        }
        if (!ok) { _constraintNames.Remove(name!); return null; }

        var o = new JsonObject { ["type"] = "transform", ["name"] = name! };
        if (hasOrder) o["order"] = order;
        o["source"] = sourceName!;
        var bonesOut = new JsonArray();
        foreach (string b in bones!) bonesOut.Add(b);
        o["bones"] = bonesOut;
        if (hasRotation) o["rotation"] = Neg(rotation);
        if (hasX) o["x"] = tx;
        if (hasY) o["y"] = Neg(ty);
        if (hasSx) o["scaleX"] = sx;
        if (hasSy) o["scaleY"] = sy;
        if (hasShy) o["shearY"] = Neg(shy);
        if (hasOfficialSixMix)
        {
            // 官方六 mix：直接输出；negative 也保留（SkeletonJsonReader 已支持 [-1,1]）。
            o["mixRotate"] = mixRotate; o["mixX"] = mixX; o["mixY"] = mixY;
            o["mixScaleX"] = mixScaleX; o["mixScaleY"] = mixScaleY; o["mixShearY"] = mixShearY;
        }
        else
        {
            if (hasRotateMix) o["rotateMix"] = rotateMix;
            if (hasTranslateMix) o["translateMix"] = translateMix;
            if (hasScaleMix) o["scaleMix"] = scaleMix;
            if (hasShearMix) o["shearMix"] = shearMix;
        }
        if (hasLocal && local) o["local"] = true;
        if (hasRelative && relative) o["relative"] = true;
        if (propsOut != null)
        {
            if (hasLocalSource && localSource) o["localSource"] = true; else if (hasLocalSource) o["localSource"] = false;
            if (hasLocalTarget && localTarget) o["localTarget"] = true; else if (hasLocalTarget) o["localTarget"] = false;
            if (hasAdditive && additive) o["additive"] = true; else if (hasAdditive) o["additive"] = false;
            if (hasClamp && clamp) o["clamp"] = true;
            o["properties"] = propsOut;
        }
        return o;
    }

    /// <summary>2026-12-21：Spine 4.3 Slider 约束 → Stone slider 约束（动画 scrub；Y 镜像对变号属性类型翻转 propertyOffset/scale 以保持时间不变）。</summary>
    private JsonObject? ReadSliderConstraint(JsonElement el, string path)
    {
        CheckFields(el, path, SliderAllowed, null, "slider 约束");
        if (!TryString(el, "name", path, true, out string? name) || string.IsNullOrEmpty(name)) return null;
        if (!_constraintNames.Add(name!)) { _report.Error("DUPLICATE_NAME", path + ".name", "约束重名：" + name); return null; }
        if (el.TryGetProperty("skin", out JsonElement skinEl))
        {
            if (skinEl.ValueKind == JsonValueKind.True)
                _report.Warning("CONSTRAINT_SKIN_IGNORED", path + ".skin", "skin:true 标记的皮肤粒度约束语义不支持；约束仍按普通约束导入。");
            if (skinEl.ValueKind != JsonValueKind.True && skinEl.ValueKind != JsonValueKind.False && skinEl.ValueKind != JsonValueKind.Null) { _report.Error("TYPE_MISMATCH", path + ".skin", "skin 必须是 bool。"); }
        }
        if (!TryInt(el, "order", path, 0, out int order, out bool hasOrder)) { _constraintNames.Remove(name!); return null; }
        if (!TryString(el, "animation", path, true, out string? animation) || string.IsNullOrEmpty(animation)) { _constraintNames.Remove(name!); return null; }
        bool ok = true;
        ok &= TryBool(el, "loop", path, false, out bool loop, out _);
        ok &= TryBool(el, "additive", path, false, out bool additive, out _);
        ok &= TryBool(el, "local", path, false, out bool local, out _);
        ok &= TryDouble(el, "time", path, 0d, out double time, out _);
        ok &= TryDouble(el, "mix", path, 1d, out double mix, out _);
        ok &= TryDouble(el, "max", path, 0d, out double max, out _);
        bool hasProp = el.TryGetProperty("property", out JsonElement propEl);
        int prop = -1; string bone = ""; double propOff = 0d, off = 0d, scale = 1d;
        if (hasProp)
        {
            if (!TryInt(el, "property", path, -1, out prop, out _)) ok = false;
            if (prop < 0 || prop > 5) { _report.Error("VALUE_OUT_OF_RANGE", path + ".property", "Slider property 必须在 0..5：" + prop); ok = false; }
            if (!TryString(el, "bone", path, true, out bone!) || string.IsNullOrEmpty(bone)) ok = false;
            else if (!_boneIndex.ContainsKey(bone)) { _report.Error("REF_NOT_FOUND", path + ".bone", "Slider 驱动骨不存在：" + bone); ok = false; }
            ok &= TryDouble(el, "propertyOffset", path, 0d, out propOff, out _);
            ok &= TryDouble(el, "offset", path, 0d, out off, out _);
            ok &= TryDouble(el, "scale", path, 1d, out scale, out _);
        }
        if (!ok) { _constraintNames.Remove(name!); return null; }
        var o = new JsonObject { ["type"] = "slider", ["name"] = name! };
        if (hasOrder) o["order"] = order;
        o["animation"] = animation!;
        o["time"] = time; o["mix"] = mix;
        if (loop) o["loop"] = true;
        if (additive) o["additive"] = true;
        if (hasProp)
        {
            bool flips = prop == 0 || prop == 2 || prop == 5;
            o["bone"] = bone;
            o["property"] = prop;
            o["propertyOffset"] = flips ? Neg(propOff) : propOff;
            o["offset"] = off;
            o["scale"] = flips ? Neg(scale) : scale;
            if (local) o["local"] = true;
        }
        return o;
    }

    private JsonObject? ReadPathConstraint(JsonElement el, string path)
    {
        CheckFields(el, path, PathConstraintAllowed, null, "path 约束");
        if (!TryString(el, "name", path, true, out string? name) || string.IsNullOrEmpty(name)) return null;
        if (!_constraintNames.Add(name!)) { _report.Error("DUPLICATE_NAME", path + ".name", "约束重名：" + name); return null; }
        if (el.TryGetProperty("skin", out JsonElement skinEl))
        {
            if (skinEl.ValueKind == JsonValueKind.True)
            {
                _report.Warning("CONSTRAINT_SKIN_IGNORED", path + ".skin", "skin:true 标记的皮肤粒度约束语义不支持；约束仍按普通约束导入。");
            }
            if (skinEl.ValueKind != JsonValueKind.True && skinEl.ValueKind != JsonValueKind.False && skinEl.ValueKind != JsonValueKind.Null) { _report.Error("TYPE_MISMATCH", path + ".skin", "skin 必须是 bool。"); _constraintNames.Remove(name!); return null; }
        }
        if (!TryInt(el, "order", path, 0, out int order, out bool hasOrder)) { _constraintNames.Remove(name!); return null; }
        if (!TryStringArray(el, "bones", path, required: true, out List<string>? bones)) { _constraintNames.Remove(name!); return null; }
        if (!TryString(el, "target", path, true, out string? target) || string.IsNullOrEmpty(target)) { _constraintNames.Remove(name!); return null; }
        bool ok = true;
        ok &= TryString(el, "positionMode", path, false, out string? positionMode);
        ok &= TryString(el, "spacingMode", path, false, out string? spacingMode);
        ok &= TryString(el, "rotateMode", path, false, out string? rotateMode);
        ok &= TryDouble(el, "rotation", path, 0d, out double rotation, out bool hasRotation);
        ok &= TryDouble(el, "position", path, 0d, out double position, out bool hasPosition);
        ok &= TryDouble(el, "spacing", path, 0d, out double spacing, out bool hasSpacing);
        ok &= TryDouble(el, "rotateMix", path, 1d, out double rotateMix, out bool hasRotateMix);
        ok &= TryDouble(el, "translateMix", path, 1d, out double translateMix, out bool hasTranslateMix);
        // Spine 4.2 官方 path mix 字段名 mixRotate/mixX（可负 [-1,1]）；映射到旧 rotateMix/translateMix。
        ok &= TryDouble(el, "mixRotate", path, rotateMix, out double mixRotate, out bool hasMixRotate);
        ok &= TryDouble(el, "mixX", path, translateMix, out double mixX, out bool hasMixX);
        ok &= TryDouble(el, "mixY", path, mixX, out double mixY, out bool hasMixY);
        rotateMix = mixRotate; translateMix = mixX;
        if (hasMixY && Math.Abs(mixY - mixX) > 1e-9) _report.Warning("PATH_MIX_Y_IGNORED", path + ".mixY", "Stone path 约束只有 translateMix；Spine 4.2 path.mixY=" + mixY + " 与 mixX=" + mixX + " 不同，已近似取 mixX。");
        if (!ok) { _constraintNames.Remove(name!); return null; }

        // 字段名/枚举/默认值与 Stone §15.2 相同；仅 rotation 做 Y 镜像（度，取反）。
        var o = new JsonObject { ["type"] = "path", ["name"] = name! };
        if (hasOrder) o["order"] = order;
        var bonesOut = new JsonArray();
        foreach (string b in bones!) bonesOut.Add(b);
        o["bones"] = bonesOut;
        o["target"] = target!;
        if (!string.IsNullOrEmpty(positionMode)) o["positionMode"] = positionMode!;
        if (!string.IsNullOrEmpty(spacingMode)) o["spacingMode"] = spacingMode!;
        if (!string.IsNullOrEmpty(rotateMode)) o["rotateMode"] = rotateMode!;
        if (hasRotation) o["rotation"] = Neg(rotation);
        if (hasPosition) o["position"] = position;
        if (hasSpacing) o["spacing"] = spacing;
        if (hasRotateMix || hasMixRotate) o["rotateMix"] = rotateMix;
        if (hasTranslateMix || hasMixX) o["translateMix"] = translateMix;
        return o;
    }

    /// <summary>Spine 4.2 physics 约束（自研 §17 单骨弹簧子集）：通道系数 0/1 → bool 开关；数值字段按 Spine 默认显式补齐。</summary>
    private JsonObject? ReadPhysicsConstraint(JsonElement el, string path)
    {
        CheckFields(el, path, PhysicsAllowed, null, "physics 约束");
        if (!TryString(el, "name", path, true, out string? name) || string.IsNullOrEmpty(name)) return null;
        if (!_constraintNames.Add(name!)) { _report.Error("DUPLICATE_NAME", path + ".name", "约束重名：" + name); return null; }
        if (el.TryGetProperty("skin", out JsonElement skinEl))
        {
            if (skinEl.ValueKind == JsonValueKind.True)
            {
                _report.Warning("CONSTRAINT_SKIN_IGNORED", path + ".skin", "skin:true 标记的皮肤粒度约束语义不支持；约束仍按普通约束导入。");
            }
            if (skinEl.ValueKind != JsonValueKind.True && skinEl.ValueKind != JsonValueKind.False && skinEl.ValueKind != JsonValueKind.Null) { _report.Error("TYPE_MISMATCH", path + ".skin", "skin 必须是 bool。"); _constraintNames.Remove(name!); return null; }
        }
        if (!TryInt(el, "order", path, 0, out int order, out bool hasOrder)) { _constraintNames.Remove(name!); return null; }
        if (!TryString(el, "bone", path, true, out string? bone) || string.IsNullOrEmpty(bone)) { _constraintNames.Remove(name!); return null; }
        if (!_boneIndex.ContainsKey(bone!)) { _report.Error("REF_NOT_FOUND", path + ".bone", "physics 引用了不存在的骨骼：" + bone); _constraintNames.Remove(name!); return null; }

        var o = new JsonObject { ["type"] = "physics", ["name"] = name! };
        if (hasOrder) o["order"] = order;
        o["bone"] = bone!;
        bool ok = true; bool anyChannel = false;
        foreach (string ch in new[] { "x", "y", "rotate", "scaleX", "shearX" })
        {
            if (!el.TryGetProperty(ch, out JsonElement chEl) || chEl.ValueKind == JsonValueKind.Null) continue;
            bool enabled = false;
            if (chEl.ValueKind == JsonValueKind.True) enabled = true;
            else if (chEl.ValueKind == JsonValueKind.False) enabled = false;
            else if (chEl.ValueKind == JsonValueKind.Number && chEl.TryGetDouble(out double f) && double.IsFinite(f))
            {
                if (f < 0d || f > 1d) { _report.Error("VALUE_OUT_OF_RANGE", path + "." + ch, "Spine 4.2 physics 通道影响系数必须在 [0,1]：" + f); ok = false; continue; }
                if (f > 0d && f < 1d)
                {
                    Unsupported("PHYSICS_CHANNEL_INFLUENCE_UNSUPPORTED", path + "." + ch, "Spine 4.2 的通道影响系数 " + ch + "=" + f + " 是 0..1 权重；Stone §17 只有 bool 通道开关，无法表达部分权重（best-effort：按 >0 启用该通道近似）。");
                }
                enabled = f > 0d;
            }
            else { _report.Error("TYPE_MISMATCH", path + "." + ch, "Spine 4.2 physics 的 " + ch + " 必须是 0..1 数字（或 bool 别名）。"); ok = false; continue; }
            if (enabled) { o[ch] = true; anyChannel = true; }
        }
        if (!ok) { _constraintNames.Remove(name!); return null; }
        if (!anyChannel)
        {
            _report.Error("VALUE_OUT_OF_RANGE", path, "physics 约束至少需启用 x/y/rotate/scaleX/shearX 之一（Spine 4.2 通道影响系数需 >0）。");
            _constraintNames.Remove(name!); return null;
        }

        // 数值字段：输入省略时按 Spine 4.2 默认值显式写出（避免落入 Stone §17 的不同默认值 damping=10/inertia=0/limit=1e6）。
        ok &= TryDouble(el, "strength", path, 100d, out double strength, out _);
        ok &= TryDouble(el, "damping", path, 1d, out double damping, out _);
        ok &= TryDouble(el, "inertia", path, 1d, out double inertia, out _);
        ok &= TryDouble(el, "mass", path, 1d, out double mass, out _);
        ok &= TryDouble(el, "mix", path, 1d, out double mix, out _);
        ok &= TryDouble(el, "limit", path, 5000d, out double limit, out _);
        if (!ok) { _constraintNames.Remove(name!); return null; }
        o["strength"] = strength; o["damping"] = damping; o["inertia"] = inertia; o["mass"] = mass; o["mix"] = mix; o["limit"] = limit;

        ok &= TryPhysicsVector(el, "gravity", path, out double gx, out double gy, out bool hasGravity);
        ok &= TryPhysicsVector(el, "wind", path, out double wx, out double wy, out bool hasWind);
        if (!ok) { _constraintNames.Remove(name!); return null; }
        if (hasGravity) { var a = new JsonArray(); a.Add(gx); a.Add(gy); o["gravity"] = a; }
        if (hasWind) { var b = new JsonArray(); b.Add(wx); b.Add(wy); o["wind"] = b; }

        // Spine 4.2 的 fps（默认 60）在 Stone §17 无对应字段（固定 120Hz 子步）→ 明确 Info 忽略。
        if (el.TryGetProperty("fps", out JsonElement fpsEl) && fpsEl.ValueKind != JsonValueKind.Null)
        {
            if (fpsEl.ValueKind == JsonValueKind.Number && fpsEl.TryGetDouble(out double fps) && double.IsFinite(fps))
                _report.Info("PHYSICS_FPS_IGNORED", path + ".fps", "Spine 4.2 physics fps=" + fps + " 未映射：Stone §17 固定 120Hz 子步，无 fps 字段。");
            else _report.Error("TYPE_MISMATCH", path + ".fps", "fps 必须是数字。");
        }

        // 全局时间轴开关（*Global）在 Stone §17/§18 无对应语义：false 忽略；true 记不支持（best-effort 跳过该开关）。
        foreach (string g in new[] { "inertiaGlobal", "strengthGlobal", "dampingGlobal", "massGlobal", "windGlobal", "gravityGlobal", "mixGlobal" })
        {
            if (!el.TryGetProperty(g, out JsonElement gEl) || gEl.ValueKind == JsonValueKind.Null) continue;
            bool gb;
            if (gEl.ValueKind == JsonValueKind.True) gb = true;
            else if (gEl.ValueKind == JsonValueKind.False) gb = false;
            else if (gEl.ValueKind == JsonValueKind.Number && gEl.TryGetInt32(out int gi) && (gi == 0 || gi == 1)) gb = gi == 1;
            else { _report.Error("TYPE_MISMATCH", path + "." + g, g + " 必须是 bool。"); continue; }
            if (gb) Unsupported("PHYSICS_GLOBAL_TIMELINE_UNSUPPORTED", path + "." + g, "Spine 4.2 的 " + g + "（全局时间轴开关）不在 Stone §17/§18 支持范围；本次未导入该开关。");
        }
        return o;
    }

    /// <summary>Spine 4.2 physics 的 gravity/wind 是标量 → Stone 向量 [value,0]；也兼容 [x,y] 数组（Y 镜像取反）。</summary>
    private bool TryPhysicsVector(JsonElement el, string name, string path, out double x, out double y, out bool has)
    {
        x = 0d; y = 0d; has = false;
        if (!el.TryGetProperty(name, out JsonElement vEl) || vEl.ValueKind == JsonValueKind.Null) return true;
        has = true;
        if (vEl.ValueKind == JsonValueKind.Number)
        {
            if (!vEl.TryGetDouble(out double s) || !double.IsFinite(s)) { _report.Error("NON_FINITE_NUMBER", path + "." + name, name + " 必须是有限数字。"); return false; }
            x = s; y = 0d;
            _report.Info("PHYSICS_SCALAR_VECTOR_AS_X", path + "." + name, "Spine 4.2 的 " + name + " 是标量 " + s + "，映射为 Stone 向量 [" + s + ", 0]（仅 X 分量）。");
            return true;
        }
        if (vEl.ValueKind == JsonValueKind.Array)
        {
            if (vEl.GetArrayLength() != 2) { _report.Error("TYPE_MISMATCH", path + "." + name, name + " 数组必须恰有 2 个数字 [x,y]。"); return false; }
            if (vEl[0].ValueKind != JsonValueKind.Number || !vEl[0].TryGetDouble(out double vx) || !double.IsFinite(vx) || vEl[1].ValueKind != JsonValueKind.Number || !vEl[1].TryGetDouble(out double vy) || !double.IsFinite(vy))
            { _report.Error("TYPE_MISMATCH", path + "." + name, name + " 的两个分量必须是有限数字。"); return false; }
            x = vx; y = Neg(vy);
            return true;
        }
        _report.Error("TYPE_MISMATCH", path + "." + name, name + " 必须是标量数字（Spine 4.2）或 [x,y] 数组。"); return false;
    }

    // ============================================================================================
    // animations（P2-B：bones rotate/translate/scale/shear、slots.attachment、events）
    // ============================================================================================

    private static readonly string[] RotateKeyAllowed = { "time", "value", "angle", "curve" };
    private static readonly string[] PairKeyAllowed = { "time", "x", "y", "curve" };

    private JsonObject ReadAnimations(JsonElement animsEl)
    {
        var animsOut = new JsonObject();
        foreach (JsonProperty aProp in animsEl.EnumerateObject())
        {
            string animName = aProp.Name;
            string apath = "animations." + animName;
            JsonElement animEl = aProp.Value;
            if (animEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", apath, "动画必须是 object。"); continue; }
            var aOut = new JsonObject();
            foreach (JsonProperty sec in animEl.EnumerateObject())
            {
                string sp = apath + "." + sec.Name;
                if (sec.Name == "bones") ReadAnimationBones(sec.Value, sp, aOut);
                else if (sec.Name == "slots") ReadAnimationSlots(sec.Value, sp, aOut);
                else if (sec.Name == "events") ReadAnimationEvents(sec.Value, sp, aOut);
                else if (sec.Name == "deform") ReadAnimationDeform(sec.Value, sp, aOut);
                else if (sec.Name == "attachments") ReadAnimationAttachments(sec.Value, sp, aOut);
                else if (sec.Name == "physicsReset") ReadAnimationPhysicsReset(sec.Value, sp, aOut);
                else if (sec.Name is "drawOrder" or "draworder") ReadAnimationDrawOrder(sec.Value, sp, aOut);
                else if (sec.Name == "drawOrderFolder") ReadAnimationDrawOrderFolder(sec.Value, sp, aOut);
                else if (sec.Name == "inherit")
                    Unsupported("ANIMATION_TIMELINE_UNSUPPORTED", sp, "顶层 inherit 段不是有效 schema；inherit 时间轴应写在 bones.<bone>.inherit 下。");
                else if (sec.Name == "constraints") ReadAnimationConstraintTimelines(sec.Value, sp, aOut);
                else if (sec.Name is "ik" or "transform" or "path" or "physics") ReadAnimationConstraintNative(sec, sp, aOut);
                else
                    Unsupported("ANIMATION_TIMELINE_UNSUPPORTED", sp, "动画段 " + sec.Name + " 不在本导入器支持的子集内。");
            }
            if (aOut.Count > 0) { animsOut[animName] = aOut; _report.Count("animations"); }
            else _report.Count("skippedAnimations");
        }
        return animsOut;
    }

    private void ReadAnimationBones(JsonElement bonesEl, string path, JsonObject aOut)
    {
        if (bonesEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", path, "animations.*.bones 必须是 object。"); return; }
        var bonesOut = new JsonObject();
        foreach (JsonProperty boneProp in bonesEl.EnumerateObject())
        {
            string boneName = boneProp.Name;
            string bpath = path + "." + boneName;
            if (!_boneIndex.ContainsKey(boneName)) { _report.Error("REF_NOT_FOUND", bpath, "动画引用了不存在的骨骼：" + boneName); continue; }
            if (boneProp.Value.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", bpath, "骨骼动画必须是 object。"); continue; }
            var channels = new JsonObject();
            foreach (JsonProperty ch in boneProp.Value.EnumerateObject())
            {
                string cpath = bpath + "." + ch.Name;
                if (ch.Name == "rotate")
                {
                    JsonArray? arr = ReadRotateKeys(ch.Value, cpath);
                    if (arr != null && arr.Count > 0) { channels["rotate"] = arr; _report.Count("boneTimelines"); }
                }
                else if (ch.Name is "translatex" or "translateX")
                {
                    JsonArray? arr = ReadScalarKeys(ch.Value, cpath, 0d, negate: false);
                    if (arr != null && arr.Count > 0) { channels["translateX"] = arr; _report.Count("boneTimelines"); }
                }
                else if (ch.Name is "translatey" or "translateY")
                {
                    JsonArray? arr = ReadScalarKeys(ch.Value, cpath, 0d, negate: true);
                    if (arr != null && arr.Count > 0) { channels["translateY"] = arr; _report.Count("boneTimelines"); }
                }
                else if (ch.Name is "scalex" or "scaleX")
                {
                    JsonArray? arr = ReadScalarKeys(ch.Value, cpath, 1d, negate: false);
                    if (arr != null && arr.Count > 0) { channels["scaleX"] = arr; _report.Count("boneTimelines"); }
                }
                else if (ch.Name is "scaley" or "scaleY")
                {
                    JsonArray? arr = ReadScalarKeys(ch.Value, cpath, 1d, negate: false);
                    if (arr != null && arr.Count > 0) { channels["scaleY"] = arr; _report.Count("boneTimelines"); }
                }
                else if (ch.Name is "shearx" or "shearX")
                {
                    JsonArray? arr = ReadScalarKeys(ch.Value, cpath, 0d, negate: true);
                    if (arr != null && arr.Count > 0) { channels["shearX"] = arr; _report.Count("boneTimelines"); }
                }
                else if (ch.Name is "sheary" or "shearY")
                {
                    JsonArray? arr = ReadScalarKeys(ch.Value, cpath, 0d, negate: true);
                    if (arr != null && arr.Count > 0) { channels["shearY"] = arr; _report.Count("boneTimelines"); }
                }
                else if (ch.Name == "translate")
                {
                    List<PairKey>? keys = ReadPairKeys(ch.Value, cpath, 0d, 0d);
                    if (keys != null && keys.Count > 0)
                    {
                        bool perAxis = false;
                        for (int k = 0; k < keys.Count; k++)
                            if (!Nullable.Equals(keys[k].CurveX, keys[k].CurveY)) { perAxis = true; break; }
                        if (perAxis)
                        {
                            // Spine 4.2 逐分量 curve（8 元平铺）：拆成 Stone 标量 translateX / translateY 两条时间轴。
                            channels["translateX"] = BuildPairChannel(keys, useX: true, negate: false);
                            channels["translateY"] = BuildPairChannel(keys, useX: false, negate: true);
                            _report.Count("boneTimelines", 2);
                        }
                        else
                        {
                            var arr = new JsonArray();
                            for (int k = 0; k < keys.Count; k++)
                            {
                                PairKey key = keys[k];
                                var ko = new JsonObject { ["time"] = key.Time };
                                var v = new JsonArray { key.X, Neg(key.Y) };
                                ko["value"] = v;
                                if (key.CurveX != null) { JsonNode? cn = key.CurveX.Value.ToNode(); if (cn != null) ko["curve"] = cn; }
                                arr.Add(ko);
                            }
                            channels["translate"] = arr; _report.Count("boneTimelines");
                        }
                    }
                }
                else if (ch.Name == "scale")
                {
                    List<PairKey>? keys = ReadPairKeys(ch.Value, cpath, 1d, 1d);
                    if (keys != null && keys.Count > 0)
                    {
                        JsonArray sx = BuildPairChannel(keys, useX: true, negate: false);
                        JsonArray sy = BuildPairChannel(keys, useX: false, negate: false);
                        channels["scaleX"] = sx; channels["scaleY"] = sy; _report.Count("boneTimelines", 2);
                    }
                }
                else if (ch.Name == "shear")
                {
                    List<PairKey>? keys = ReadPairKeys(ch.Value, cpath, 0d, 0d);
                    if (keys != null && keys.Count > 0)
                    {
                        JsonArray shx = BuildPairChannel(keys, useX: true, negate: true);
                        JsonArray shy = BuildPairChannel(keys, useX: false, negate: true);
                        channels["shearX"] = shx; channels["shearY"] = shy; _report.Count("boneTimelines", 2);
                    }
                }
                else if (ch.Name == "inherit")
                {
                    JsonArray? arr = ReadInheritKeys(ch.Value, cpath);
                    if (arr != null && arr.Count > 0) { channels["inherit"] = arr; _report.Count("inheritTimelines"); }
                }
                else
                    Unsupported("ANIMATION_BONE_TIMELINE_UNSUPPORTED", cpath, "骨骼时间轴 " + ch.Name + " 不在本导入器支持的子集内。");
            }
            if (channels.Count > 0) bonesOut[boneName] = channels;
        }
        if (bonesOut.Count > 0) aOut["bones"] = bonesOut;
    }

    private readonly record struct CurveSpec(bool Stepped, double[]? Bezier)
    {
        public JsonNode? ToNode()
        {
            if (Stepped) return JsonValue.Create("stepped");
            if (Bezier == null) return null;
            var arr = new JsonArray();
            foreach (double b in Bezier) arr.Add(b);
            return arr;
        }
    }

    private readonly record struct PairKey(double Time, double X, double Y, CurveSpec? CurveX, CurveSpec? CurveY);

    private JsonArray BuildPairChannel(List<PairKey> keys, bool useX, bool negate)
    {
        var arr = new JsonArray();
        for (int k = 0; k < keys.Count; k++)
        {
            PairKey key = keys[k];
            double raw = useX ? key.X : key.Y;
            var ko = new JsonObject { ["time"] = key.Time, ["value"] = negate ? Neg(raw) : raw };
            CurveSpec? curve = useX ? key.CurveX : key.CurveY;
            if (curve != null) { JsonNode? cn = curve.Value.ToNode(); if (cn != null) ko["curve"] = cn; }
            arr.Add(ko);
        }
        return arr;
    }

    /// <summary>官方 Spine 4.2 的标量骨骼通道（translatex/scaley/...）：{time,value,curve}。可选 negate 做 Y/rotation 镜像。</summary>
    private JsonArray? ReadScalarKeys(JsonElement arrEl, string path, double missingDefault, bool negate)
    {
        if (arrEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path, "标量骨骼时间轴必须是数组。"); return null; }
        int n = arrEl.GetArrayLength();
        var arr = new JsonArray();
        double prev = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            JsonElement keyEl = arrEl[i];
            string kp = path + "[" + i + "]";
            if (keyEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, "关键帧必须是 object。"); continue; }
            CheckFields(keyEl, kp, RotateKeyAllowed, null, "标量骨骼关键帧");
            if (!TryDouble(keyEl, "time", kp, 0d, out double time, out _)) continue;
            double val = missingDefault;
            if (keyEl.TryGetProperty("value", out JsonElement vEl))
            {
                if (vEl.ValueKind == JsonValueKind.Number && vEl.TryGetDouble(out double dv) && double.IsFinite(dv)) val = dv;
                else { _report.Error("TYPE_MISMATCH", kp + ".value", "标量关键帧 value 必须是有限数字。"); continue; }
            }
            else if (keyEl.TryGetProperty("angle", out JsonElement aEl))
            {
                if (aEl.ValueKind == JsonValueKind.Number && aEl.TryGetDouble(out double dv) && double.IsFinite(dv)) val = dv;
                else { _report.Error("TYPE_MISMATCH", kp + ".angle", "标量关键帧 angle 必须是有限数字。"); continue; }
            }
            if (i > 0 && time <= prev) _report.Error("TIME_NOT_INCREASING", kp + ".time", "关键帧 time 必须严格递增（" + prev + " → " + time + "）。");
            prev = time;
            CurveSpec? curve = ReadCurveSpec(keyEl, kp, isLast: i == n - 1, time, NextKeyTime(arrEl, i + 1, time), val, PeekNextScalarValue(arrEl, i + 1, val));
            var ko = new JsonObject { ["time"] = time, ["value"] = negate ? Neg(val) : val };
            if (curve != null) { JsonNode? cn = curve.Value.ToNode(); if (cn != null) ko["curve"] = cn; }
            arr.Add(ko);
        }
        return arr;
    }

    /// <summary>读取 rotate 关键帧；输入值（相对 setup 增量，度）取反后写出。首帧缺 time 视为 0。末帧 curve 按 Stone 规则丢弃。</summary>
    private JsonArray? ReadRotateKeys(JsonElement arrEl, string path)
    {
        if (arrEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path, "rotate 时间轴必须是数组。"); return null; }
        int n = arrEl.GetArrayLength();
        var arr = new JsonArray();
        double prev = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            JsonElement keyEl = arrEl[i];
            string kp = path + "[" + i + "]";
            if (keyEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, "关键帧必须是 object。"); continue; }
            CheckFields(keyEl, kp, RotateKeyAllowed, null, "rotate 关键帧");
            bool ok = true;
            ok &= TryDouble(keyEl, "time", kp, 0d, out double time, out bool hasTime);
            if (!ok) continue;
            double val = 0d;
            if (keyEl.TryGetProperty("value", out JsonElement vEl))
            {
                if (vEl.ValueKind == JsonValueKind.Number && vEl.TryGetDouble(out double dv) && double.IsFinite(dv)) val = dv;
                else { _report.Error("TYPE_MISMATCH", kp + ".value", "rotate 关键帧 value 必须是有限数字。"); continue; }
            }
            else if (keyEl.TryGetProperty("angle", out JsonElement aEl))
            {
                if (aEl.ValueKind == JsonValueKind.Number && aEl.TryGetDouble(out double dv) && double.IsFinite(dv)) val = dv;
                else { _report.Error("TYPE_MISMATCH", kp + ".angle", "rotate 关键帧 angle 必须是有限数字。"); continue; }
            }
            if (i > 0 && time <= prev) _report.Error("TIME_NOT_INCREASING", kp + ".time", "关键帧 time 必须严格递增（" + prev + " → " + time + "）。");
            prev = time;
            CurveSpec? curve = ReadCurveSpec(keyEl, kp, isLast: i == n - 1, time, NextKeyTime(arrEl, i + 1, time), val, PeekNextScalarValue(arrEl, i + 1, val));
            var ko = new JsonObject { ["time"] = time, ["value"] = Neg(val) };
            if (curve != null) { JsonNode? cn = curve.Value.ToNode(); if (cn != null) ko["curve"] = cn; }
            arr.Add(ko);
        }
        return arr;
    }

    private List<PairKey>? ReadPairKeys(JsonElement arrEl, string path, double defX, double defY)
    {
        if (arrEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path, "双分量时间轴必须是数组。"); return null; }
        int n = arrEl.GetArrayLength();
        var keys = new List<PairKey>();
        double prev = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            JsonElement keyEl = arrEl[i];
            string kp = path + "[" + i + "]";
            if (keyEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, "关键帧必须是 object。"); continue; }
            CheckFields(keyEl, kp, PairKeyAllowed, null, "双分量关键帧");
            bool ok = true;
            ok &= TryDouble(keyEl, "time", kp, 0d, out double time, out bool hasTime);
            ok &= TryDouble(keyEl, "x", kp, defX, out double x, out bool hasX);
            ok &= TryDouble(keyEl, "y", kp, defY, out double y, out bool hasY);
            if (!ok) continue;
            if (i > 0 && time <= prev) _report.Error("TIME_NOT_INCREASING", kp + ".time", "关键帧 time 必须严格递增（" + prev + " → " + time + "）。");
            prev = time;
            (CurveSpec? curveX, CurveSpec? curveY) = ReadPairCurves(keyEl, kp, isLast: i == n - 1, time, NextKeyTime(arrEl, i + 1, time), x, PeekNextPairValue(arrEl, i + 1, "x", defX), y, PeekNextPairValue(arrEl, i + 1, "y", defY));
            keys.Add(new PairKey(time, x, y, curveX, curveY));
        }
        return keys;
    }

    /// <summary>双分量时间轴（translate/scale/shear）的 curve：4 元=两分量共用；8 元=[X 四元组, Y 四元组]（Spine 4.2 逐分量）；"stepped"/null 两轴共用。</summary>
    private (CurveSpec? X, CurveSpec? Y) ReadPairCurves(JsonElement keyEl, string keyPath, bool isLast, double time1, double time2, double x1, double x2, double y1, double y2)
    {
        if (!keyEl.TryGetProperty("curve", out JsonElement cEl) || cEl.ValueKind == JsonValueKind.Null) return (null, null);
        if (isLast)
        {
            _report.Warning("TRAILING_CURVE_DROPPED", keyPath + ".curve", "末关键帧的 curve 无下一帧可作用，已丢弃（Stone 禁止末帧带曲线）。");
            return (null, null);
        }
        if (cEl.ValueKind == JsonValueKind.String)
        {
            if (string.Equals(cEl.GetString(), "stepped", StringComparison.Ordinal))
            {
                var stepped = new CurveSpec(true, null);
                return (stepped, stepped);
            }
            _report.Error("CURVE_INVALID", keyPath + ".curve", "curve 字符串只允许 stepped。");
            return (null, null);
        }
        if (cEl.ValueKind == JsonValueKind.Array)
        {
            int len = cEl.GetArrayLength();
            if (len == 0 || cEl[0].ValueKind == JsonValueKind.Array)
            {
                Unsupported("COMPONENT_CURVE_UNSUPPORTED", keyPath + ".curve", "嵌套数组逐分量曲线无法在 Stone 时间轴中表达；本导入器暂不支持（支持 8 元平铺逐分量 curve）。");
                return (null, null);
            }
            if (len == 4)
            {
                double[]? b = ReadBezierTuples(cEl, keyPath, 0, time1, time2, x1, x2);
                if (b == null) return (null, null);
                var one = new CurveSpec(false, b);
                return (one, one);
            }
            if (len == 8)
            {
                double[]? bx = ReadBezierTuples(cEl, keyPath, 0, time1, time2, x1, x2);
                double[]? by = ReadBezierTuples(cEl, keyPath, 4, time1, time2, y1, y2);
                if (bx == null || by == null) return (null, null);
                return (new CurveSpec(false, bx), new CurveSpec(false, by));
            }
            _report.Error("CURVE_INVALID", keyPath + ".curve", "双分量 Bezier curve 数组长度必须为 4（两轴共用）或 8（X 前四元组 + Y 后四元组），实际 " + len + "。");
            return (null, null);
        }
        _report.Error("CURVE_INVALID", keyPath + ".curve", "curve 必须是 stepped 或 4/8 元数字数组。");
        return (null, null);
    }

    /// <summary>下一关键帧的 time：Spine 4.2 curve 控制点 x 是**绝对时间**，需用它归一化到 Stone 的 [0,1] 区间。</summary>
    private static double NextKeyTime(JsonElement arrEl, int nextIndex, double time1)
    {
        if (nextIndex >= 0 && nextIndex < arrEl.GetArrayLength())
        {
            JsonElement next = arrEl[nextIndex];
            if (next.ValueKind == JsonValueKind.Object && next.TryGetProperty("time", out JsonElement tEl)
                && tEl.ValueKind == JsonValueKind.Number && tEl.TryGetDouble(out double t2) && double.IsFinite(t2) && t2 > time1)
                return t2;
        }
        return time1 + 1e-6;
    }

    private static double PeekScalarValue(JsonElement keyEl, double fallback)
    {
        if (keyEl.ValueKind == JsonValueKind.Object)
        {
            if (keyEl.TryGetProperty("value", out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && double.IsFinite(d)) return d;
            if (keyEl.TryGetProperty("angle", out JsonElement a) && a.ValueKind == JsonValueKind.Number && a.TryGetDouble(out double da) && double.IsFinite(da)) return da;
        }
        return fallback;
    }

    private static double PeekNextScalarValue(JsonElement arrEl, int nextIndex, double fallback)
        => nextIndex >= 0 && nextIndex < arrEl.GetArrayLength() ? PeekScalarValue(arrEl[nextIndex], fallback) : fallback;

    private static double PeekNextPairValue(JsonElement arrEl, int nextIndex, string name, double fallback)
        => nextIndex >= 0 && nextIndex < arrEl.GetArrayLength() ? PeekPairValue(arrEl[nextIndex], name, fallback) : fallback;

    private static double PeekPairValue(JsonElement keyEl, string name, double fallback)
    {
        if (keyEl.ValueKind == JsonValueKind.Object && keyEl.TryGetProperty(name, out JsonElement v)
            && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && double.IsFinite(d)) return d;
        return fallback;
    }

    private double[]? ReadBezierTuples(JsonElement cEl, string keyPath, int start, double time1, double time2, double value1, double value2)
    {
        var b = new double[4];
        double span = time2 - time1;
        if (!(span > 1e-12)) span = 1e-6;
        double valueSpan = value2 - value1;
        if (Math.Abs(valueSpan) < 1e-12) valueSpan = 1d;
        for (int k = 0; k < 4; k++)
        {
            JsonElement item = cEl[start + k];
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetDouble(out double d) || !double.IsFinite(d))
            {
                _report.Error("CURVE_INVALID", keyPath + ".curve[" + (start + k) + "]", "curve 分量必须是有限数字。");
                return null;
            }
            if (k == 0 || k == 2)
            {
                // 2026-12-22 修复：Spine 4.2 JSON/二进制 curve 的 cx1/cx2 是绝对时间（不是 0..1）。
                // Stone 的曲线段内 progress 用归一化 x；此前直接 [0,1] 钳制，导致 UNIT_DELTA 等
                // 关键帧较晚的曲线全部退化成 x=1（时间分布错误），骨骼姿态严重偏离官方。
                double raw = d;
                d = (raw - time1) / span;
                if (d < 0d || d > 1d)
                {
                    d = d < 0d ? 0d : 1d;
                    _report.Warning("CURVE_X_CLAMPED", keyPath + ".curve[" + (start + k) + "]",
                        "Bezier 控制点时间 x=" + raw.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) + " 归一化后超出 Stone 冻结范围 [0,1]；已钳制（y 超调保留；时间分布为近似）。");
                }
            }
            else
            {
                // 2026-12-22 修复：Spine 4.2 的 cy1/cy2 是**绝对数值**（value 空间），不是 0..1 进度。
                // Stone CurveEvaluator.BezierProgress 返回归一化 progress，故此处按 (cy - v0)/(v1 - v0) 归一化。
                d = (d - value1) / valueSpan;
            }
            b[k] = d;
        }
        return b;
    }

    private CurveSpec? ReadCurveSpec(JsonElement keyEl, string keyPath, bool isLast, double time1, double time2, double value1 = 0d, double value2 = 1d)
    {
        if (!keyEl.TryGetProperty("curve", out JsonElement cEl) || cEl.ValueKind == JsonValueKind.Null) return null;
        if (isLast)
        {
            _report.Warning("TRAILING_CURVE_DROPPED", keyPath + ".curve", "末关键帧的 curve 无下一帧可作用，已丢弃（Stone 禁止末帧带曲线）。");
            return null;
        }
        if (cEl.ValueKind == JsonValueKind.String)
        {
            if (string.Equals(cEl.GetString(), "stepped", StringComparison.Ordinal)) return new CurveSpec(true, null);
            _report.Error("CURVE_INVALID", keyPath + ".curve", "curve 字符串只允许 stepped。");
            return null;
        }
        if (cEl.ValueKind == JsonValueKind.Array)
        {
            int len = cEl.GetArrayLength();
            if (len == 0 || cEl[0].ValueKind == JsonValueKind.Array)
            {
                Unsupported("COMPONENT_CURVE_UNSUPPORTED", keyPath + ".curve", "逐分量曲线（嵌套数组）无法在 .skel 的单 4 元组 curve 中表达；本导入器暂不支持。");
                return null;
            }
            if (len != 4) { _report.Error("CURVE_INVALID", keyPath + ".curve", "Bezier curve 数组长度必须为 4。"); return null; }
            double[]? b = ReadBezierTuples(cEl, keyPath, 0, time1, time2, value1, value2);
            return b == null ? null : new CurveSpec(false, b);
        }
        _report.Error("CURVE_INVALID", keyPath + ".curve", "curve 必须是 stepped 或 4 元数字数组。");
        return null;
    }

    private void ReadAnimationSlots(JsonElement slotsEl, string path, JsonObject aOut)
    {
        if (slotsEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", path, "animations.*.slots 必须是 object。"); return; }
        var slotsOut = new JsonObject();
        foreach (JsonProperty slotProp in slotsEl.EnumerateObject())
        {
            string slotName = slotProp.Name;
            string sp = path + "." + slotName;
            if (!_slotSet.Contains(slotName)) { _report.Error("REF_NOT_FOUND", sp, "动画引用了不存在的 slot：" + slotName); continue; }
            if (slotProp.Value.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", sp, "slot 动画必须是 object。"); continue; }
            var chOut = new JsonObject();
            foreach (JsonProperty ch in slotProp.Value.EnumerateObject())
            {
                string cpath = sp + "." + ch.Name;
                if (ch.Name == "attachment")
                {
                    JsonArray? arr = ReadAttachmentKeys(ch.Value, cpath);
                    if (arr != null && arr.Count > 0) { chOut["attachment"] = arr; _report.Count("attachmentTimelines"); }
                }
                else if (ch.Name is "rgba2" or "rgb2")
                {
                    // Spine 4.x 官方 JSON：rgba2/rgb2 关键帧同时给 light / dark 两个十六进制颜色。
                    // Stone schema 用「主色 timelines（rgba/rgb）+ 暗色 timelines（rgba2/rgb2）」表达；拆成两条。
                    bool dualOfficial = ch.Value.ValueKind == JsonValueKind.Array && ch.Value.GetArrayLength() > 0
                        && ch.Value[0].ValueKind == JsonValueKind.Object
                        && (ch.Value[0].TryGetProperty("light", out _) || ch.Value[0].TryGetProperty("dark", out _));
                    if (dualOfficial)
                    {
                        (JsonArray? light, JsonArray? dark) = ReadDualColorKeys(ch.Value, cpath, ch.Name);
                        string lightChannel = ch.Name == "rgba2" ? "rgba" : "rgb";
                        if (light != null && light.Count > 0) { chOut[lightChannel] = light; _report.Count("slotColorTimelines"); }
                        if (dark != null && dark.Count > 0) { chOut[ch.Name] = dark; _report.Count("slotColorTimelines"); }
                    }
                    else
                    {
                        JsonArray? arr = ReadColorKeys(ch.Value, cpath, ch.Name);
                        if (arr != null && arr.Count > 0) { chOut[ch.Name] = arr; _report.Count("slotColorTimelines"); }
                    }
                }
                else if (ch.Name is "rgba" or "rgb" or "alpha")
                {
                    JsonArray? arr = ReadColorKeys(ch.Value, cpath, ch.Name);
                    if (arr != null && arr.Count > 0) { chOut[ch.Name] = arr; _report.Count("slotColorTimelines"); }
                }
                else if (ch.Name is "rgb3" or "alpha2")
                    Unsupported("SLOT_COLOR_UNSUPPORTED", cpath, "slot 时间轴 " + ch.Name + " 不在 P3a-1 支持范围（仅 rgba/rgb/alpha + 双色 rgb2/rgba2；无 rgb3/alpha2）。");
                else if (ch.Name == "color")
                    Unsupported("SLOT_TIMELINE_UNSUPPORTED", cpath, "旧式 color 十六进制时间轴不在本导入器支持的子集；请使用 rgba/rgb/alpha/rgb2/rgba2（value 0..1）。");
                else
                    Unsupported("SLOT_TIMELINE_UNSUPPORTED", cpath, "slot 时间轴 " + ch.Name + " 不在本导入器支持的子集内。");
            }
            if (chOut.Count > 0) slotsOut[slotName] = chOut;
        }
        if (slotsOut.Count > 0) aOut["slots"] = slotsOut;
    }

    private JsonArray? ReadAttachmentKeys(JsonElement arrEl, string path)
    {
        if (arrEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path, "attachment 时间轴必须是数组。"); return null; }
        int n = arrEl.GetArrayLength();
        var arr = new JsonArray();
        double prev = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            JsonElement keyEl = arrEl[i];
            string kp = path + "[" + i + "]";
            if (keyEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, "关键帧必须是 object。"); continue; }
            CheckFields(keyEl, kp, AnimateSlotKeyAllowed, null, "attachment 关键帧");
            if (!TryDouble(keyEl, "time", kp, 0d, out double time, out bool hasTime)) continue;
            if (i > 0 && time <= prev) _report.Error("TIME_NOT_INCREASING", kp + ".time", "attachment 关键帧 time 必须严格递增（" + prev + " → " + time + "）。");
            prev = time;
            string? name = null;
            if (keyEl.TryGetProperty("name", out JsonElement nEl))
            {
                if (nEl.ValueKind == JsonValueKind.String) name = nEl.GetString();
                else if (nEl.ValueKind != JsonValueKind.Null) { _report.Error("TYPE_MISMATCH", kp + ".name", "name 必须是 string 或 null。"); continue; }
            }
            var ko = new JsonObject { ["time"] = time };
            ko["name"] = name; // 显式 JSON null 表示清空附件
            arr.Add(ko);
        }
        return arr;
    }

    private void ReadAnimationEvents(JsonElement arrEl, string path, JsonObject aOut)
    {
        if (arrEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path, "events 时间轴必须是数组。"); return; }
        int n = arrEl.GetArrayLength();
        var arr = new JsonArray();
        double prev = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            JsonElement keyEl = arrEl[i];
            string kp = path + "[" + i + "]";
            if (keyEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, "事件关键帧必须是 object。"); continue; }
            CheckFields(keyEl, kp, AnimateEventKeyAllowed, null, "event 关键帧");
            if (!TryDouble(keyEl, "time", kp, 0d, out double time, out bool hasTime)) continue;
            if (!TryString(keyEl, "name", kp, required: true, out string? name) || string.IsNullOrEmpty(name)) continue;
            if (i > 0 && time < prev) _report.Error("TIME_NOT_INCREASING", kp + ".time", "事件关键帧 time 必须非递减（" + prev + " → " + time + "）。");
            prev = time;
            if (!_eventNames.Contains(name!)) { _report.Error("REF_NOT_FOUND", kp + ".name", "事件关键帧引用了未在 events 定义的事件：" + name); continue; }
            var ko = new JsonObject { ["time"] = time, ["name"] = name! };
            // 2026-12-21：官方 4.x 事件关键帧内联载荷 int/float/string 逐 key 覆盖事件定义值。
            foreach (string payload in new[] { "int", "float", "string" })
            {
                if (keyEl.TryGetProperty(payload, out JsonElement pv) && pv.ValueKind != JsonValueKind.Null)
                    ko[payload] = JsonNode.Parse(pv.GetRawText());
            }
            foreach (string payload in new[] { "audio", "volume", "balance" })
            {
                if (keyEl.TryGetProperty(payload, out JsonElement pv) && pv.ValueKind != JsonValueKind.Null)
                    Unsupported("EVENT_KEYFRAME_AUDIO_UNSUPPORTED", kp + "." + payload, "事件关键帧内联音频载荷 " + payload + " 尚未支持（Stone 无音频事件）；已忽略。");
            }
            arr.Add(ko);
        }
        if (arr.Count > 0) { aOut["events"] = arr; _report.Count("eventKeyframes"); }
    }

    // ============================================================================================
    // P2-C1：槽颜色 / inherit / deform / drawOrder
    // ============================================================================================

    private static bool IsInheritName(string s)
        => s is "normal" or "onlyTranslation" or "noRotationOrReflection" or "noScale" or "noScaleOrReflection";

    private JsonArray? ReadInheritKeys(JsonElement arrEl, string path)
    {
        if (arrEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path, "inherit 时间轴必须是数组。"); return null; }
        int n = arrEl.GetArrayLength();
        var arr = new JsonArray();
        double prev = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            JsonElement keyEl = arrEl[i];
            string kp = path + "[" + i + "]";
            if (keyEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, "inherit 关键帧必须是 object。"); continue; }
            CheckFields(keyEl, kp, InheritKeyAllowed, null, "inherit 关键帧");
            if (!TryDouble(keyEl, "time", kp, 0d, out double time, out _)) continue;
            string? raw = null;
            string vp = kp + ".value";
            if (keyEl.TryGetProperty("value", out JsonElement vEl))
            {
                if (vEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", kp + ".value", "inherit 关键帧 value 必须是字符串枚举。"); continue; }
                raw = vEl.GetString();
            }
            else if (keyEl.TryGetProperty("inherit", out JsonElement inhEl))
            {
                // 兼容把值写在 inherit 字段的输入；输出仍写 Stone 的 value。
                if (inhEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", kp + ".inherit", "inherit 字段必须是字符串枚举。"); continue; }
                raw = inhEl.GetString();
                vp = kp + ".inherit";
            }
            if (string.IsNullOrEmpty(raw)) { _report.Error("MISSING_FIELD", kp + ".value", "inherit 关键帧缺少 value。"); continue; }
            if (!IsInheritName(raw!)) { _report.Error("VALUE_OUT_OF_RANGE", vp, "未知 inherit 枚举：" + raw); continue; }
            if (i > 0 && time <= prev) _report.Error("TIME_NOT_INCREASING", kp + ".time", "inherit 关键帧 time 必须严格递增（" + prev + " → " + time + "）。");
            prev = time;
            arr.Add(new JsonObject { ["time"] = time, ["value"] = raw! });
        }
        return arr;
    }

    /// <summary>官方 Spine 4.x rgba2/rgb2 关键帧（light/dark 十六进制）：拆成 Stone 主色通道 + 暗色通道两组关键帧。
    /// rgba2 → 主色 rgba(4) + 暗色 rgba2(4)；rgb2 → 主色 rgb(3) + 暗色 rgb2(3)。暗色 6 位时可带 alpha=1。</summary>
    private (JsonArray? Light, JsonArray? Dark) ReadDualColorKeys(JsonElement arrEl, string path, string channel)
    {
        bool isRgba = channel == "rgba2";
        string[] allowed = isRgba ? Rgba2KeyAllowed : Rgb2KeyAllowed;
        int n = arrEl.GetArrayLength();
        var lightArr = new JsonArray();
        var darkArr = new JsonArray();
        double prev = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            JsonElement keyEl = arrEl[i];
            string kp = path + "[" + i + "]";
            if (keyEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, channel + " 关键帧必须是 object。"); continue; }
            CheckFields(keyEl, kp, allowed, null, channel + " 关键帧");
            if (!TryDouble(keyEl, "time", kp, 0d, out double time, out _)) continue;
            if (i > 0 && time <= prev) _report.Error("TIME_NOT_INCREASING", kp + ".time", "关键帧 time 必须严格递增（" + prev + " → " + time + "）。");
            prev = time;
            if (!keyEl.TryGetProperty("light", out JsonElement lightEl) || lightEl.ValueKind != JsonValueKind.String) { _report.Error("MISSING_FIELD", kp + ".light", channel + " 关键帧缺少十六进制 light。"); continue; }
            if (!keyEl.TryGetProperty("dark", out JsonElement darkEl) || darkEl.ValueKind != JsonValueKind.String) { _report.Error("MISSING_FIELD", kp + ".dark", channel + " 关键帧缺少十六进制 dark。"); continue; }
            string? lh = NormalizeColor(lightEl.GetString(), kp + ".light");
            string? dh = NormalizeColor(darkEl.GetString(), kp + ".dark");
            if (lh == null || dh == null) continue;
            var lval = new JsonArray();
            int lightComps = isRgba ? 4 : 3;
            for (int c = 0; c < lightComps; c++) lval.Add(System.Convert.ToInt32(lh.Substring(c * 2, 2), 16) / 255d);
            var dval = new JsonArray();
            int darkComps = isRgba ? 4 : 3;
            for (int c = 0; c < darkComps; c++) dval.Add(c < 3 ? System.Convert.ToInt32(dh.Substring(c * 2, 2), 16) / 255d : 1d);
            CurveSpec? curve = ReadCurveSpec(keyEl, kp, isLast: i == n - 1, time, NextKeyTime(arrEl, i + 1, time));
            var lk = new JsonObject { ["time"] = time, ["value"] = lval };
            var dk = new JsonObject { ["time"] = time, ["value"] = dval };
            if (curve != null) { JsonNode? cn = curve.Value.ToNode(); if (cn != null) { lk["curve"] = cn.DeepClone(); dk["curve"] = cn.DeepClone(); } }
            lightArr.Add(lk); darkArr.Add(dk);
        }
        return (lightArr, darkArr);
    }


    private JsonArray? ReadColorKeys(JsonElement arrEl, string path, string channel)
    {
        if (arrEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path, channel + " 时间轴必须是数组。"); return null; }
        string[] allowed = channel switch
        {
            "rgba" => RgbaKeyAllowed,
            "rgb" => RgbKeyAllowed,
            "rgb2" => Rgb2KeyAllowed,
            "rgba2" => Rgba2KeyAllowed,
            _ => AlphaKeyAllowed,
        };
        int n = arrEl.GetArrayLength();
        var arr = new JsonArray();
        double prev = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            JsonElement keyEl = arrEl[i];
            string kp = path + "[" + i + "]";
            if (keyEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, channel + " 关键帧必须是 object。"); continue; }
            CheckFields(keyEl, kp, allowed, null, channel + " 关键帧");
            if (!TryDouble(keyEl, "time", kp, 0d, out double time, out _)) continue;
            if (i > 0 && time <= prev) _report.Error("TIME_NOT_INCREASING", kp + ".time", channel + " 关键帧 time 必须严格递增（" + prev + " → " + time + "）。");
            prev = time;

            JsonNode? valueNode = null;
            if (channel == "rgba" && !keyEl.TryGetProperty("value", out _) && keyEl.TryGetProperty("color", out JsonElement colEl))
            {
                // 兼容旧式 rgba 关键帧用十六进制字符串 "rrggbbaa"；转成 0..1 的 [r,g,b,a]。
                if (colEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", kp + ".color", "color 必须是 rrggbbaa 字符串。"); continue; }
                string? hex = NormalizeColor(colEl.GetString(), kp + ".color");
                if (hex == null) continue;
                var a = new JsonArray();
                for (int c = 0; c < 4; c++) a.Add(System.Convert.ToInt32(hex.Substring(c * 2, 2), 16) / 255d);
                valueNode = a;
            }
            else if (!keyEl.TryGetProperty("value", out JsonElement valEl))
            {
                _report.Error("MISSING_FIELD", kp + ".value", channel + " 关键帧缺少 value。");
                continue;
            }
            else if (channel == "alpha")
            {
                if (valEl.ValueKind != JsonValueKind.Number || !valEl.TryGetDouble(out double av) || !double.IsFinite(av)) { _report.Error("TYPE_MISMATCH", kp + ".value", "alpha 关键帧 value 必须是有限数字。"); continue; }
                valueNode = JsonValue.Create(av);
            }
            else
            {
                int expected = (channel is "rgba" or "rgba2") ? 4 : 3;
                if (valEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", kp + ".value", channel + " 关键帧 value 必须是 " + expected + " 元数字数组。"); continue; }
                if (valEl.GetArrayLength() != expected) { _report.Error("TYPE_MISMATCH", kp + ".value", channel + " 关键帧 value 长度必须为 " + expected + "，实际 " + valEl.GetArrayLength() + "。"); continue; }
                var a = new JsonArray();
                bool ok = true;
                foreach (JsonElement c in valEl.EnumerateArray())
                {
                    if (c.ValueKind != JsonValueKind.Number || !c.TryGetDouble(out double cd) || !double.IsFinite(cd)) { _report.Error("TYPE_MISMATCH", kp + ".value", channel + " 的 value 分量必须是有限数字。"); ok = false; break; }
                    a.Add(cd);
                }
                if (!ok) continue;
                valueNode = a;
            }

            CurveSpec? curve = ReadCurveSpec(keyEl, kp, isLast: i == n - 1, time, NextKeyTime(arrEl, i + 1, time));
            var ko = new JsonObject { ["time"] = time, ["value"] = valueNode };
            if (curve != null) { JsonNode? cn = curve.Value.ToNode(); if (cn != null) ko["curve"] = cn; }
            arr.Add(ko);
        }
        return arr;
    }

    // Spine deform 对象：{ "<skin>": { "<slot>": { "<attachment>": [keyframes] } } }；仅支持 default 皮肤段。
    private void ReadAnimationDeform(JsonElement deformEl, string path, JsonObject aOut)
    {
        if (deformEl.ValueKind != JsonValueKind.Object)
        {
            _report.Error("TYPE_MISMATCH", path, "deform 必须是 Spine 对象：skin → slot → attachment → 关键帧数组。");
            return;
        }
        var entriesOut = new JsonArray();
        foreach (JsonProperty skinProp in deformEl.EnumerateObject())
        {
            string skinName = skinProp.Name;
            string skPath = path + "." + skinName;
            if (!string.Equals(skinName, "default", StringComparison.Ordinal))
            {
                Unsupported("DEFORM_SKIN_UNSUPPORTED", skPath, "Stone deform 时间轴按 (slot, attachmentKey) 不区分皮肤；仅支持 Spine deform 的 default 皮肤段，非 default 皮肤 " + skinName + " 的 deform 未导入。");
                continue;
            }
            if (skinProp.Value.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", skPath, "deform 皮肤段必须是 object：slot → attachment → 关键帧数组。"); continue; }
            foreach (JsonProperty slotProp in skinProp.Value.EnumerateObject())
            {
                string slotName = slotProp.Name;
                string slPath = skPath + "." + slotName;
                if (!_slotSet.Contains(slotName)) { _report.Error("REF_NOT_FOUND", slPath, "deform 引用了不存在的 slot：" + slotName); continue; }
                if (slotProp.Value.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", slPath, "deform slot 段必须是 object：attachment → 关键帧数组。"); continue; }
                foreach (JsonProperty attProp in slotProp.Value.EnumerateObject())
                {
                    string attKey = attProp.Name;
                    string aPath = slPath + "." + attKey;
                    string dkey = slotName + "\u0001" + attKey;
                    if (!_defaultAttachmentKeys.Contains(dkey)) { _report.Error("REF_NOT_FOUND", aPath, "deform 目标附件不在 default 皮肤的该 slot 下：" + attKey); continue; }
                    if (!_defaultMeshVertexCounts.TryGetValue(dkey, out int vcount)) { _report.Error("TYPE_MISMATCH", aPath, "deform 目标附件不是 mesh（region/point/boundingbox 不支持 deform）：" + attKey); continue; }
                    if (attProp.Value.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", aPath, "deform 目标的关键帧必须是数组。"); continue; }
                    JsonArray? keys = ReadDeformKeys(attProp.Value, aPath, vcount);
                    if (keys == null) continue;
                    entriesOut.Add(new JsonObject { ["slot"] = slotName, ["attachment"] = attKey, ["keys"] = keys });
                    _report.Count("deformTimelines");
                }
            }
        }
        if (entriesOut.Count > 0) aOut["deform"] = entriesOut;
    }

    /// <summary>读取 Spine deform 关键帧：输入 vertices/value 是 2V 个局部空间偏移（dx,dy），输出 Stone 的 value 数组（dy 取反）。</summary>
    private JsonArray? ReadDeformKeys(JsonElement arrEl, string path, int vertexCount)
    {
        int n = arrEl.GetArrayLength();
        int expected = vertexCount * 2;
        var arr = new JsonArray();
        double prev = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            JsonElement keyEl = arrEl[i];
            string kp = path + "[" + i + "]";
            if (keyEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, "deform 关键帧必须是 object。"); continue; }
            CheckFields(keyEl, kp, DeformKeyAllowed, null, "deform 关键帧");
            if (!TryDouble(keyEl, "time", kp, 0d, out double time, out _)) continue;
            if (i > 0 && time <= prev) _report.Error("TIME_NOT_INCREASING", kp + ".time", "deform 关键帧 time 必须严格递增（" + prev + " → " + time + "）。");
            prev = time;
            bool hasVerts = keyEl.TryGetProperty("vertices", out JsonElement vEl);
            bool hasValue = keyEl.TryGetProperty("value", out JsonElement valEl);
            JsonElement src = hasVerts ? vEl : valEl;
            string field = hasVerts ? "vertices" : "value";
            if (!hasVerts && !hasValue) { _report.Error("MISSING_FIELD", kp + ".value", "deform 关键帧缺少 vertices（或 value）偏移数组。"); continue; }
            if (src.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", kp + "." + field, "deform 的 " + field + " 必须是 2V 个数字的数组。"); continue; }
            if (src.GetArrayLength() != expected) { _report.Error("VALUE_OUT_OF_RANGE", kp + "." + field, "deform 偏移数组长度必须 = 2×V = " + expected + "，实际 " + src.GetArrayLength() + "。"); continue; }
            var outVals = new JsonArray();
            bool ok = true; int idx = 0;
            foreach (JsonElement e in src.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Number || !e.TryGetDouble(out double d) || !double.IsFinite(d)) { _report.Error("TYPE_MISMATCH", kp + "." + field + "[" + idx + "]", "deform 偏移分量必须是有限数字。"); ok = false; break; }
                outVals.Add(idx % 2 == 1 ? Neg(d) : d);
                idx++;
            }
            if (!ok) continue;
            CurveSpec? curve = ReadCurveSpec(keyEl, kp, isLast: i == n - 1, time, NextKeyTime(arrEl, i + 1, time));
            var ko = new JsonObject { ["time"] = time, ["value"] = outVals };
            if (curve != null) { JsonNode? cn = curve.Value.ToNode(); if (cn != null) ko["curve"] = cn; }
            arr.Add(ko);
        }
        return arr;
    }

    // ============================================================================================
    // 2026-12-21：官方 Spine 4.x animations.attachments → deform（仅非加权 mesh；partial offset 归一化为完整 2V 偏移）
    // ============================================================================================
    private void ReadAnimationAttachments(JsonElement attachmentsEl, string path, JsonObject aOut)
    {
        if (attachmentsEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", path, "attachments 动画段必须是对象：skin → slot → attachment → timeline。"); return; }
        var entriesOut = aOut["deform"] as JsonArray ?? new JsonArray();
        int before = entriesOut.Count;
        foreach (JsonProperty skinProp in attachmentsEl.EnumerateObject())
        {
            string skinName = skinProp.Name; string skPath = path + "." + skinName;
            if (!string.Equals(skinName, "default", StringComparison.Ordinal))
            {
                Unsupported("DEFORM_SKIN_UNSUPPORTED", skPath, "官方 attachments 动画仅支持 default 皮肤段；非 default 皮肤 " + skinName + " 已跳过。");
                continue;
            }
            if (skinProp.Value.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", skPath, "attachments 皮肤段必须是对象：slot → attachment → timeline。"); continue; }
            foreach (JsonProperty slotProp in skinProp.Value.EnumerateObject())
            {
                string slotName = slotProp.Name; string slPath = skPath + "." + slotName;
                if (!_slotSet.Contains(slotName)) { _report.Error("REF_NOT_FOUND", slPath, "attachments 动画引用了不存在的 slot：" + slotName); continue; }
                if (slotProp.Value.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", slPath, "attachments slot 段必须是对象：attachment → timeline。"); continue; }
                foreach (JsonProperty attProp in slotProp.Value.EnumerateObject())
                {
                    string attKey = attProp.Name; string aPath = slPath + "." + attKey;
                    string dkey = slotName + "\u0001" + attKey;
                    if (!_defaultAttachmentKeys.Contains(dkey)) { _report.Error("REF_NOT_FOUND", aPath, "attachments 动画目标附件不在 default 皮肤的该 slot 下：" + attKey); continue; }
                    if (!_defaultMeshVertexCounts.TryGetValue(dkey, out int vcount)) { _report.Error("TYPE_MISMATCH", aPath, "attachments deform 目标附件不是 mesh：" + attKey); continue; }
                    if (attProp.Value.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", aPath, "attachments 附件段必须是对象：timeline → 关键帧数组。"); continue; }
                    foreach (JsonProperty tlProp in attProp.Value.EnumerateObject())
                    {
                        string tp = aPath + "." + tlProp.Name;
                        if (!string.Equals(tlProp.Name, "deform", StringComparison.Ordinal))
                        {
                            Unsupported("ATTACHMENT_TIMELINE_UNSUPPORTED", tp, "官方 attachments 动画的时间轴 " + tlProp.Name + " 尚未支持（仅 deform）；已跳过。");
                            continue;
                        }
                        int deformLength = _defaultMeshDeformLengths.TryGetValue(dkey, out int dl) ? dl : vcount * 2;
                        JsonArray? keys = ReadOfficialDeformKeys(tlProp.Value, tp, vcount, deformLength);
                        if (keys != null)
                        {
                            entriesOut.Add(new JsonObject { ["slot"] = slotName, ["attachment"] = attKey, ["keys"] = keys });
                            _report.Count("deformTimelines");
                        }
                    }
                }
            }
        }
        if (entriesOut.Count > before) aOut["deform"] = entriesOut;
    }

    /// <summary>官方 deform 关键帧：vertices 是偏移片段（offset 为浮点数组起始下标）；补零成完整 2V 数组并做 y 取反。
    /// 缺 vertices 的 key 视为全 0（setup）。</summary>
    private JsonArray? ReadOfficialDeformKeys(JsonElement arrEl, string path, int vertexCount, int deformLength)
    {
        if (arrEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path, "deform 必须是关键帧数组。"); return null; }
        int n = arrEl.GetArrayLength();
        int expected = deformLength; // unweighted 2V；weighted 2I（每权重影响一对 dx,dy）
        var arr = new JsonArray();
        double prev = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            JsonElement keyEl = arrEl[i]; string kp = path + "[" + i + "]";
            if (keyEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, "deform 关键帧必须是 object。"); continue; }
            CheckFields(keyEl, kp, OfficialDeformKeyAllowed, null, "官方 deform 关键帧");
            if (!TryDouble(keyEl, "time", kp, 0d, out double time, out _)) continue;
            if (i > 0 && time <= prev) _report.Error("TIME_NOT_INCREASING", kp + ".time", "deform 关键帧 time 必须严格递增（" + prev + " → " + time + "）。");
            prev = time;
            var outVals = new JsonArray();
            for (int j = 0; j < expected; j++) outVals.Add(0d);
            if (keyEl.TryGetProperty("vertices", out JsonElement vEl) && vEl.ValueKind != JsonValueKind.Null)
            {
                if (vEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", kp + ".vertices", "deform.vertices 必须是数字数组。"); continue; }
                int offset = 0;
                if (keyEl.TryGetProperty("offset", out JsonElement offEl))
                {
                    if (offEl.ValueKind != JsonValueKind.Number || !offEl.TryGetInt32(out offset)) { _report.Error("TYPE_MISMATCH", kp + ".offset", "deform.offset 必须是整数（浮点数组下标）。"); continue; }
                }
                int vl = vEl.GetArrayLength();
                if (offset < 0 || offset > expected) { _report.Error("VALUE_OUT_OF_RANGE", kp + ".offset", "deform.offset 越界：offset=" + offset + " expected=" + expected + "。"); continue; }
                // 官方 runtime 的 Float32Array 会静默忽略越界赋值；这里同样截断并明确告警（legacy42 armMesh 的 20 个值 → 14 = 2I）。
                int copyLen = Math.Min(vl, expected - offset);
                if (vl > copyLen) _report.Warning("DEFORM_VERTICES_CLAMPED", kp + ".vertices", "官方 deform vertices 长度 " + vl + " 超过可用槽位 " + copyLen + "（offset=" + offset + "，deformLength=" + expected + "）；按官方 arrayCopy 截断，尾随 " + (vl - copyLen) + " 个值忽略。");
                bool ok = true;
                for (int j = 0; j < copyLen; j++)
                {
                    if (vEl[j].ValueKind != JsonValueKind.Number || !vEl[j].TryGetDouble(out double d) || !double.IsFinite(d)) { _report.Error("TYPE_MISMATCH", kp + ".vertices[" + j + "]", "deform 偏移分量必须是有限数字。"); ok = false; break; }
                    int idx = offset + j;
                    outVals[idx] = idx % 2 == 1 ? Neg(d) : d;
                }
                if (!ok) continue;
            }
            CurveSpec? curve = ReadCurveSpec(keyEl, kp, isLast: i == n - 1, time, NextKeyTime(arrEl, i + 1, time));
            var ko = new JsonObject { ["time"] = time, ["value"] = outVals };
            if (curve != null) { JsonNode? cn = curve.Value.ToNode(); if (cn != null) ko["curve"] = cn; }
            arr.Add(ko);
        }
        return arr;
    }

    /// <summary>2026-12-21：4.3 drawOrderFolder 时间轴（透传并校验 folderSlots/drawOrder 名）。</summary>
    private void ReadAnimationDrawOrderFolder(JsonElement el, string path, JsonObject aOut)
    {
        if (el.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path, "drawOrderFolder 必须是数组。"); return; }
        var arr = new JsonArray(); int gi = 0;
        foreach (JsonElement grp in el.EnumerateArray())
        {
            string gp = path + "[" + gi + "]";
            if (grp.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", gp, "drawOrderFolder 组必须是对象。"); gi++; continue; }
            if (!grp.TryGetProperty("folderSlots", out JsonElement fsEl) || fsEl.ValueKind != JsonValueKind.Array) { _report.Error("MISSING_FIELD", gp + ".folderSlots", "folderSlots 必须是 slot 名数组。"); gi++; continue; }
            var names = new List<string>(); var set = new HashSet<string>(); bool ok = true;
            foreach (JsonElement fe in fsEl.EnumerateArray())
            {
                if (fe.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", gp + ".folderSlots", "folderSlots 必须是字符串数组。"); ok = false; break; }
                string fn = fe.GetString() ?? ""; if (!_slotSet.Contains(fn)) { _report.Error("REF_NOT_FOUND", gp + ".folderSlots", "slot 不存在：" + fn); ok = false; break; }
                if (!set.Add(fn)) { _report.Error("DUPLICATE_NAME", gp + ".folderSlots", "folderSlots 重复：" + fn); ok = false; break; }
                names.Add(fn);
            }
            if (!ok) { gi++; continue; }
            if (!grp.TryGetProperty("keys", out JsonElement keysEl) || keysEl.ValueKind != JsonValueKind.Array) { _report.Error("MISSING_FIELD", gp + ".keys", "keys 必须是数组。"); gi++; continue; }
            var keysOut = new JsonArray(); double prev = double.NegativeInfinity; int ki = 0;
            foreach (JsonElement kf in keysEl.EnumerateArray())
            {
                string kp = gp + ".keys[" + ki + "]";
                if (kf.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, "key 必须是对象。"); ki++; continue; }
                if (!TryDouble(kf, "time", kp, 0d, out double kt, out _)) { ki++; continue; }
                if (kt < 0d || !double.IsFinite(kt)) { _report.Error("VALUE_OUT_OF_RANGE", kp + ".time", "time 必须非负有限。"); ki++; continue; }
                if (kt <= prev) { _report.Error("TIME_NOT_INCREASING", kp + ".time", "drawOrderFolder key time 必须严格递增。"); }
                prev = kt;
                var ko = new JsonObject { ["time"] = kt };
                if (kf.TryGetProperty("drawOrder", out JsonElement odEl) && odEl.ValueKind != JsonValueKind.Null)
                {
                    if (odEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", kp + ".drawOrder", "drawOrder 必须是数组。"); ki++; continue; }
                    var od = new JsonArray(); var seen = new HashSet<string>(); bool ook = true;
                    foreach (JsonElement oe in odEl.EnumerateArray())
                    {
                        if (oe.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", kp + ".drawOrder", "drawOrder 必须是字符串数组。"); ook = false; break; }
                        string on = oe.GetString() ?? "";
                        if (!set.Contains(on)) { _report.Error("REF_NOT_FOUND", kp + ".drawOrder", "drawOrder slot 不在 folderSlots 中：" + on); ook = false; break; }
                        if (!seen.Add(on)) { _report.Error("DUPLICATE_NAME", kp + ".drawOrder", "drawOrder slot 重复：" + on); ook = false; break; }
                        od.Add(on);
                    }
                    if (!ook) { ki++; continue; }
                    if (od.Count != names.Count) { _report.Error("VALUE_OUT_OF_RANGE", kp + ".drawOrder", "drawOrder 长度必须 = folderSlots 长度。"); ki++; continue; }
                    ko["drawOrder"] = od;
                }
                keysOut.Add(ko); ki++;
            }
            arr.Add(new JsonObject { ["folderSlots"] = new JsonArray(names.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()), ["keys"] = keysOut });
            _report.Count("drawOrderFolderTimelines"); gi++;
        }
        if (arr.Count > 0) aOut["drawOrderFolder"] = arr;
    }

    /// <summary>2026-12-21：4.3 physics reset 事件时间点数组（同形状透传：{constraint, times[]}）。</summary>
    private void ReadAnimationPhysicsReset(JsonElement el, string path, JsonObject aOut)
    {
        if (el.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path, "physicsReset 必须是数组。"); return; }
        var arr = new JsonArray();
        foreach (JsonElement item in el.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", path, "physicsReset 条目必须是对象。"); continue; }
            if (!item.TryGetProperty("constraint", out JsonElement cEl) || cEl.ValueKind == JsonValueKind.Null) { _report.Error("MISSING_FIELD", path + ".constraint", "physicsReset 需要 constraint（约束名或 null=全部）。"); continue; }
            if (cEl.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + ".constraint", "constraint 必须是字符串或 null。"); continue; }
            string cname = cEl.GetString() ?? "";
            if (!_constraintTypes.TryGetValue(cname, out string? ctype) || ctype != "physics") { _report.Error("REF_NOT_FOUND", path + ".constraint", "physicsReset 引用不存在的 physics 约束：" + cname); continue; }
            if (!item.TryGetProperty("times", out JsonElement tEl) || tEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path + ".times", "times 必须是数组。"); continue; }
            var times = new JsonArray(); bool ok = true; double prev = double.NegativeInfinity;
            foreach (JsonElement te in tEl.EnumerateArray())
            {
                if (te.ValueKind != JsonValueKind.Number || !te.TryGetDouble(out double tv) || !double.IsFinite(tv) || tv < 0d) { _report.Error("TYPE_MISMATCH", path + ".times", "physicsReset times 必须是非负有限数字。"); ok = false; break; }
                if (tv <= prev) { _report.Error("TIME_NOT_INCREASING", path + ".times", "physicsReset times 必须严格递增。"); ok = false; break; }
                prev = tv; times.Add(tv);
            }
            if (!ok) continue;
            arr.Add(new JsonObject { ["constraint"] = cname, ["times"] = times });
            _report.Count("physicsResetTimelines");
        }
        if (arr.Count > 0) aOut["physicsReset"] = arr;
    }

    private void ReadAnimationDrawOrder(JsonElement arrEl, string path, JsonObject aOut)
    {
        if (arrEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path, "drawOrder 时间轴必须是数组。"); return; }
        int n = arrEl.GetArrayLength();
        var arr = new JsonArray();
        double prev = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            JsonElement keyEl = arrEl[i];
            string kp = path + "[" + i + "]";
            if (keyEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, "drawOrder 关键帧必须是 object。"); continue; }
            CheckFields(keyEl, kp, DrawOrderKeyAllowed, null, "drawOrder 关键帧");
            if (!TryDouble(keyEl, "time", kp, 0d, out double time, out _)) continue;
            if (i > 0 && time <= prev) _report.Error("TIME_NOT_INCREASING", kp + ".time", "drawOrder 关键帧 time 必须严格递增（" + prev + " → " + time + "）。");
            prev = time;
            var ko = new JsonObject { ["time"] = time };
            if (keyEl.TryGetProperty("offsets", out JsonElement offEl))
            {
                if (offEl.ValueKind == JsonValueKind.Null) { _report.Error("TYPE_MISMATCH", kp + ".offsets", "offsets 不得为 null；省略或 [] 表示 setup 顺序。"); }
                else if (offEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", kp + ".offsets", "offsets 必须是数组。"); }
                else
                {
                    var offsOut = new JsonArray();
                    var seenSlots = new HashSet<string>(StringComparer.Ordinal);
                    for (int j = 0; j < offEl.GetArrayLength(); j++)
                    {
                        JsonElement item = offEl[j];
                        string op = kp + ".offsets[" + j + "]";
                        if (item.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", op, "drawOrder offset 项必须是 object。"); continue; }
                        CheckFields(item, op, DrawOrderOffsetAllowed, null, "drawOrder offset");
                        if (!TryString(item, "slot", op, true, out string? slotName) || string.IsNullOrEmpty(slotName)) continue;
                        if (!_slotSet.Contains(slotName!)) { _report.Error("REF_NOT_FOUND", op + ".slot", "drawOrder 引用了不存在的 slot：" + slotName); continue; }
                        if (!seenSlots.Add(slotName!)) { _report.Error("DUPLICATE_NAME", op + ".slot", "同一 drawOrder key 内 slot 重复：" + slotName); continue; }
                        if (!TryInt(item, "offset", op, 0, out int offset, out bool hasOffset)) continue;
                        if (!hasOffset) { _report.Error("MISSING_FIELD", op + ".offset", "drawOrder offset 项缺少 offset。"); continue; }
                        offsOut.Add(new JsonObject { ["slot"] = slotName!, ["offset"] = offset });
                    }
                    if (offsOut.Count > 0) ko["offsets"] = offsOut;
                }
            }
            arr.Add(ko);
        }
        if (arr.Count > 0) { aOut["drawOrder"] = arr; _report.Count("drawOrderTimelines"); }
    }

    // ============================================================================================
    // P3a-2b：约束 mix 时间轴（animations.<a>.constraints 或 Spine 原生 ik/transform/path/physics 段）
    // ============================================================================================

    private static string[] AllowedConstraintChannels(string ctype) => ctype switch
    {
        "ik" => new[] { "mix", "softness", "bendPositive", "compress", "stretch", "uniform" },
        "physics" => new[] { "mix", "inertia", "strength", "damping", "mass", "wind", "gravity" },
        "slider" => new[] { "time", "mix" },
        "transform" => new[] { "rotateMix", "translateMix", "scaleMix", "shearMix", "mixRotate", "mixX", "mixY", "mixScaleX", "mixScaleY", "mixShearY" },
        "path" => new[] { "rotateMix", "translateMix", "mixRotate", "mixX", "position", "spacing" },
        _ => Array.Empty<string>(),
    };

    /// <summary>Stone §18 形状：animations.&lt;a&gt;.constraints.&lt;constraint&gt;.&lt;channel&gt; = [{time,value,curve?}]。</summary>
    private void ReadAnimationConstraintTimelines(JsonElement el, string path, JsonObject aOut)
    {
        if (el.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", path, "constraints 时间轴必须是对象（约束名 → 通道 → 关键帧数组）。"); return; }
        JsonObject consOut = aOut["constraints"] as JsonObject ?? new JsonObject();
        foreach (JsonProperty nameProp in el.EnumerateObject())
        {
            string cname = nameProp.Name;
            string cp = path + "." + cname;
            if (!_constraintTypes.TryGetValue(cname, out string? ctype)) { _report.Error("REF_NOT_FOUND", cp, "约束时间轴引用了不存在的约束：" + cname); continue; }
            if (nameProp.Value.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", cp, "约束 " + cname + " 的时间轴必须是对象（通道 → 关键帧数组）。"); continue; }
            string[] allowed = AllowedConstraintChannels(ctype!);
            var chOut = new JsonObject();
            foreach (JsonProperty chProp in nameProp.Value.EnumerateObject())
            {
                string ch = chProp.Name;
                string chp = cp + "." + ch;
                if (!allowed.Contains(ch, StringComparer.Ordinal))
                {
                    Unsupported("CONSTRAINT_CHANNEL_UNSUPPORTED", chp, "约束 " + cname + "（" + ctype + "）不支持时间轴通道 " + ch + "（允许：" + string.Join("/", allowed) + "）。");
                    continue;
                }
                JsonArray? arr = ReadConstraintScalarKeys(chProp.Value, chp, ConstraintMixKeyAllowed, new[] { "value" }, double.NaN, "constraint " + ch);
                if (arr != null && arr.Count > 0) chOut[ch] = arr;
            }
            if (chOut.Count > 0)
            {
                consOut[cname] = chOut;
                int kc = 0; foreach (KeyValuePair<string, JsonNode?> k in chOut) if (k.Value is JsonArray ja) kc += ja.Count;
                _report.Count("constraintTimelines", chOut.Count);
                _report.Count("constraintKeyframes", kc);
            }
        }
        if (consOut.Count > 0 && !ReferenceEquals(aOut["constraints"], consOut)) aOut["constraints"] = consOut;
    }

    /// <summary>Spine 4.x 原生动画段：ik / transform（数组关键帧），path / physics（通道对象）；转换为 Stone constraints 通道数组。</summary>
    private void ReadAnimationConstraintNative(JsonProperty sec, string path, JsonObject aOut)
    {
        string native = sec.Name;
        if (sec.Value.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", path, "约束时间轴段 " + native + " 必须是对象（约束名 → 时间轴）。"); return; }
        JsonObject consOut = aOut["constraints"] as JsonObject ?? new JsonObject();
        foreach (JsonProperty nameProp in sec.Value.EnumerateObject())
        {
            string cname = nameProp.Name;
            string cp = path + "." + cname;
            if (!_constraintTypes.TryGetValue(cname, out string? ctype)) { _report.Error("REF_NOT_FOUND", cp, "约束时间轴引用了不存在的约束：" + cname); continue; }
            if (!string.Equals(ctype, native, StringComparison.Ordinal)) { _report.Error("TYPE_MISMATCH", cp, "Spine 原生 " + native + " 时间轴引用了类型为 " + ctype + " 的约束 " + cname + "。"); continue; }
            var chOut = new JsonObject();
            if (native == "ik")
            {
                bool hasProps = ArrayHasAnyField(nameProp.Value, new[] { "softness", "bendPositive", "compress", "stretch", "uniform" });
                if (!hasProps)
                {
                    // 只有 mix（支持 value 别名）：沿用旧标量读取。
                    JsonArray? arr = ReadConstraintScalarKeys(nameProp.Value, cp, ConstraintNativeKeyAllowed, new[] { "mix", "value" }, 1d, "ik mix");
                    if (arr != null && arr.Count > 0) chOut["mix"] = arr;
                }
                else
                {
                    var defaults = new Dictionary<string, double>(StringComparer.Ordinal) { ["mix"] = 1d, ["softness"] = 0d, ["bendPositive"] = 0d, ["compress"] = 0d, ["stretch"] = 0d, ["uniform"] = 0d };
                    var bools = new HashSet<string>(StringComparer.Ordinal) { "bendPositive", "compress", "stretch", "uniform" };
                    var split = ReadConstraintMixSplitKeys(nameProp.Value, cp, new[] { "mix", "softness", "bendPositive", "compress", "stretch", "uniform" }, ConstraintNativeKeyAllowed, "ik timeline", null, bools, defaults);
                    foreach (KeyValuePair<string, JsonArray> kv in split) if (kv.Value.Count > 0) chOut[kv.Key] = kv.Value;
                }
            }
            else if (native == "transform")
            {
                bool hasSix = ArrayHasAnyField(nameProp.Value, new[] { "mixRotate", "mixX", "mixY", "mixScaleX", "mixScaleY", "mixShearY" });
                var fallback = new Dictionary<string, string>(StringComparer.Ordinal) { ["mixY"] = "mixX", ["mixScaleY"] = "mixScaleX" };
                var split = hasSix
                    ? ReadConstraintMixSplitKeys(nameProp.Value, cp, new[] { "mixRotate", "mixX", "mixY", "mixScaleX", "mixScaleY", "mixShearY" }, ConstraintTransformKeyAllowed, "transform mix", fallback)
                    : ReadConstraintMixSplitKeys(nameProp.Value, cp, new[] { "rotateMix", "translateMix", "scaleMix", "shearMix" }, ConstraintTransformKeyAllowed, "transform mix");
                foreach (KeyValuePair<string, JsonArray> kv in split) chOut[kv.Key] = kv.Value;
            }
            else if (native == "path")
            {
                if (nameProp.Value.ValueKind == JsonValueKind.Array)
                {
                    var split = ReadConstraintMixSplitKeys(nameProp.Value, cp, ArrayHasAnyField(nameProp.Value, new[] { "mixRotate", "mixX" }) ? new[] { "mixRotate", "mixX" } : new[] { "rotateMix", "translateMix" }, ConstraintPathMixKeyAllowed, "path mix");
                    AddPathMixSplit(chOut, split);
                }
                else if (nameProp.Value.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty chProp in nameProp.Value.EnumerateObject())
                    {
                        string ch = chProp.Name;
                        string chp = cp + "." + ch;
                        if (ch == "mix")
                        {
                            var split = ReadConstraintMixSplitKeys(chProp.Value, chp, ArrayHasAnyField(chProp.Value, new[] { "mixRotate", "mixX" }) ? new[] { "mixRotate", "mixX" } : new[] { "rotateMix", "translateMix" }, ConstraintPathMixKeyAllowed, "path mix");
                            AddPathMixSplit(chOut, split);
                        }
                        else if (ch is "position" or "spacing")
                        {
                            JsonArray? arr = ReadConstraintScalarKeys(chProp.Value, chp, ConstraintMixKeyAllowed, new[] { "value" }, double.NaN, "path " + ch);
                            if (arr != null && arr.Count > 0) chOut[ch] = arr;
                        }
                        else if (ch is "rotateMix" or "translateMix")
                        {
                            // 兼容直接给标量通道数组（与 Stone constraints.<name>.<channel> 相同形状）。
                            JsonArray? arr = ReadConstraintScalarKeys(chProp.Value, chp, ConstraintMixKeyAllowed, new[] { "value" }, double.NaN, "path " + ch);
                            if (arr != null && arr.Count > 0) chOut[ch] = arr;
                        }
                        else Unsupported("CONSTRAINT_CHANNEL_UNSUPPORTED", chp, "path 时间轴通道 " + ch + " 不在支持范围（仅 mix 内 rotateMix/translateMix）。");
                    }
                }
                else _report.Error("TYPE_MISMATCH", cp, "path 约束时间轴必须是对象（position/spacing/mix 通道）或数组（rotateMix/translateMix 关键帧）。");
            }
            else if (native == "physics")
            {
                if (nameProp.Value.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", cp, "physics 约束时间轴必须是对象（通道 → 关键帧数组）。"); continue; }
                foreach (JsonProperty chProp in nameProp.Value.EnumerateObject())
                {
                    string ch = chProp.Name;
                    string chp = cp + "." + ch;
                    if (ch == "mix")
                    {
                        JsonArray? arr = ReadConstraintScalarKeys(chProp.Value, chp, ConstraintPhysicsKeyAllowed, new[] { "value", "mix" }, 1d, "physics mix");
                        if (arr != null && arr.Count > 0) chOut["mix"] = arr;
                    }
                    else if (ch is "inertia" or "strength" or "damping" or "mass" or "wind" or "gravity")
                    {
                        JsonArray? arr = ReadConstraintScalarKeys(chProp.Value, chp, ConstraintMixKeyAllowed, new[] { "value" }, double.NaN, "physics " + ch);
                        if (arr != null && arr.Count > 0) chOut[ch] = arr;
                    }
                    else
                    {
                        Unsupported("CONSTRAINT_NONMIX_TIMELINE_UNSUPPORTED", chp, "physics 时间轴通道 " + ch + " 暂不支持（已支持 mix/inertia/strength/damping/mass/wind/gravity；reset 不支持）；本次未导入该通道。");
                    }
                }
            }
            if (chOut.Count > 0)
            {
                consOut[cname] = chOut;
                int kc = 0; foreach (KeyValuePair<string, JsonNode?> k in chOut) if (k.Value is JsonArray ja) kc += ja.Count;
                _report.Count("constraintTimelines", chOut.Count);
                _report.Count("constraintKeyframes", kc);
            }
        }
        if (consOut.Count > 0 && !ReferenceEquals(aOut["constraints"], consOut)) aOut["constraints"] = consOut;
    }

    /// <summary>标量约束通道关键帧（value 或 mix 别名）；valueFields 缺失时用 missingDefault（Spine 的 mix 缺省=1；NaN 表示必填）。</summary>
    private JsonArray? ReadConstraintScalarKeys(JsonElement arrEl, string path, string[] allowed, string[] valueFields, double missingDefault, string what)
    {
        if (arrEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path, what + " 必须是关键帧数组。"); return null; }
        int n = arrEl.GetArrayLength();
        var arr = new JsonArray();
        double prev = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            JsonElement keyEl = arrEl[i];
            string kp = path + "[" + i + "]";
            if (keyEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, what + " 关键帧必须是 object。"); continue; }
            CheckFields(keyEl, kp, allowed, null, what + " 关键帧");
            foreach (JsonProperty pp in keyEl.EnumerateObject())
            {
                if (pp.Name is "time" or "curve" || valueFields.Contains(pp.Name, StringComparer.Ordinal)) continue;
                if (pp.Value.ValueKind == JsonValueKind.Null) continue;
                Unsupported("CONSTRAINT_NONMIX_TIMELINE_UNSUPPORTED", kp + "." + pp.Name, "约束时间轴关键帧字段 " + pp.Name + " 不是 mix 类通道（仅 mix 类通道支持）；本次未导入该字段。");
            }
            if (!TryDouble(keyEl, "time", kp, 0d, out double time, out _)) continue;
            if (i > 0 && time <= prev) _report.Error("TIME_NOT_INCREASING", kp + ".time", what + " 关键帧 time 必须严格递增（" + prev + " → " + time + "）。");
            prev = time;
            double value = missingDefault; bool hasField = false, bad = false;
            foreach (string vf in valueFields)
            {
                if (!keyEl.TryGetProperty(vf, out JsonElement vEl) || vEl.ValueKind == JsonValueKind.Null) continue;
                hasField = true;
                if (vEl.ValueKind != JsonValueKind.Number || !vEl.TryGetDouble(out value) || !double.IsFinite(value)) { _report.Error("TYPE_MISMATCH", kp + "." + vf, what + " 关键帧 " + vf + " 必须是 [0,1] 有限数字。"); bad = true; }
                break;
            }
            if (bad) continue;
            if (!hasField && double.IsNaN(missingDefault)) { _report.Error("MISSING_FIELD", kp + "." + valueFields[0], what + " 关键帧缺少 " + valueFields[0] + "。"); continue; }
            CurveSpec? curve = ReadCurveSpec(keyEl, kp, isLast: i == n - 1, time, NextKeyTime(arrEl, i + 1, time));
            var ko = new JsonObject { ["time"] = time, ["value"] = value };
            if (curve != null) { JsonNode? cn = curve.Value.ToNode(); if (cn != null) ko["curve"] = cn; }
            arr.Add(ko);
        }
        return arr;
    }

    private static bool ArrayHasAnyField(JsonElement arr, string[] fields)
    {
        if (arr.ValueKind != JsonValueKind.Array) return false;
        for (int i = 0; i < arr.GetArrayLength(); i++)
        {
            JsonElement k = arr[i];
            if (k.ValueKind != JsonValueKind.Object) continue;
            foreach (string f in fields) if (k.TryGetProperty(f, out _)) return true;
        }
        return false;
    }

    private static void AddPathMixSplit(JsonObject chOut, Dictionary<string, JsonArray> split)
    {
        foreach (KeyValuePair<string, JsonArray> kv in split)
        {
            string ch = kv.Key == "mixRotate" ? "rotateMix" : kv.Key == "mixX" ? "translateMix" : kv.Key;
            chOut[ch] = kv.Value;
        }
    }


    /// <summary>多 mix 字段关键帧（Spine transform 的 rotateMix/... 或 path.mix 的 rotateMix/translateMix）→ 每通道独立 [{time,value,curve?}]。</summary>
    private Dictionary<string, JsonArray> ReadConstraintMixSplitKeys(JsonElement arrEl, string path, string[] fields, string[] allowed, string what, Dictionary<string, string>? fallback = null, HashSet<string>? boolFields = null, Dictionary<string, double>? missingDefaults = null)
    {
        var result = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        if (arrEl.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path, what + " 必须是关键帧数组。"); return result; }
        int n = arrEl.GetArrayLength();
        var times = new double[n];
        var curves = new CurveSpec?[n];
        var vals = new Dictionary<string, double[]>(StringComparer.Ordinal);
        var seen = new Dictionary<string, bool[]>(StringComparer.Ordinal);
        foreach (string f in fields) { vals[f] = new double[n]; seen[f] = new bool[n]; }
        double prev = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            times[i] = double.NaN;
            JsonElement keyEl = arrEl[i];
            string kp = path + "[" + i + "]";
            if (keyEl.ValueKind != JsonValueKind.Object) { _report.Error("TYPE_MISMATCH", kp, what + " 关键帧必须是 object。"); continue; }
            CheckFields(keyEl, kp, allowed, null, what + " 关键帧");
            if (!TryDouble(keyEl, "time", kp, 0d, out double time, out _)) continue;
            if (i > 0 && !double.IsNaN(times[i - 1]) && time <= prev) _report.Error("TIME_NOT_INCREASING", kp + ".time", what + " 关键帧 time 必须严格递增（" + prev + " → " + time + "）。");
            prev = time; times[i] = time;
            foreach (string f in fields)
            {
                if (!keyEl.TryGetProperty(f, out JsonElement fEl) || fEl.ValueKind == JsonValueKind.Null) continue;
                double d;
                if (boolFields != null && boolFields.Contains(f))
                {
                    if (fEl.ValueKind == JsonValueKind.True) d = 1d;
                    else if (fEl.ValueKind == JsonValueKind.False) d = 0d;
                    else if (fEl.ValueKind == JsonValueKind.Number && fEl.TryGetDouble(out double bd) && (bd == 0d || bd == 1d)) d = bd;
                    else { _report.Error("TYPE_MISMATCH", kp + "." + f, what + " 的 " + f + " 必须是 bool 或 0/1。"); continue; }
                }
                else if (fEl.ValueKind != JsonValueKind.Number || !fEl.TryGetDouble(out d) || !double.IsFinite(d)) { _report.Error("TYPE_MISMATCH", kp + "." + f, what + " 的 " + f + " 必须是有限数字。"); continue; }
                vals[f][i] = d; seen[f][i] = true;
            }
            curves[i] = ReadCurveSpec(keyEl, kp, isLast: i == n - 1, time, NextKeyTime(arrEl, i + 1, time));
        }
        foreach (string f in fields)
        {
            bool any = false; for (int i = 0; i < n; i++) if (seen[f][i]) { any = true; break; }
            if (!any) continue;
            var arr = new JsonArray();
            for (int i = 0; i < n; i++)
            {
                if (double.IsNaN(times[i])) continue;
                double keyValue = 1d;
                if (missingDefaults != null && missingDefaults.TryGetValue(f, out double md)) keyValue = md;
                if (seen[f][i]) keyValue = vals[f][i];
                else if (fallback != null && fallback.TryGetValue(f, out string? fbField) && seen[fbField][i]) keyValue = vals[fbField][i];
                var ko = new JsonObject { ["time"] = times[i], ["value"] = keyValue };
                if (curves[i] != null) { JsonNode? cn = curves[i]!.Value.ToNode(); if (cn != null) ko["curve"] = cn; }
                arr.Add(ko);
            }
            result[f] = arr;
        }
        return result;
    }

    // ============================================================================================
    // 通用诊断 / 输入读取辅助
    // ============================================================================================
    // ============================================================================================

    private void CheckRootFields(JsonElement root)
    {
        foreach (JsonProperty prop in root.EnumerateObject())
        {
            if (RootAllowed.Contains(prop.Name, StringComparer.Ordinal)) continue;
            Unsupported("UNSUPPORTED_TOP_LEVEL_FIELD", prop.Name, "顶层字段 " + prop.Name + " 不在本导入器支持的子集内。");
        }
    }

    private void CheckFields(JsonElement obj, string path, string[] allowed, string[]? nonessential, string what)
    {
        foreach (JsonProperty prop in obj.EnumerateObject())
        {
            if (allowed.Contains(prop.Name, StringComparer.Ordinal)) continue;
            string cp = path + "." + prop.Name;
            if (nonessential != null && nonessential.Contains(prop.Name, StringComparer.Ordinal))
            {
                _report.Info("IGNORED_NONESSENTIAL", cp, "忽略非必要/不影响渲染的字段 " + what + "." + prop.Name + "。");
                continue;
            }
            Unsupported("UNSUPPORTED_FIELD", cp, what + " 字段 " + prop.Name + " 不在本导入器支持的 Spine 子集内。");
        }
    }

    /// <summary>不支持项：严格模式（默认）记 Error；--best-effort 记 Skipped 并继续（调用点跳过该字段/条目）。</summary>
    private void Unsupported(string code, string path, string message)
    {
        if (_bestEffort) _report.Skipped(code, path, message + "（--best-effort：已跳过）");
        else _report.Error(code, path, message + "（未输出；可加 --best-effort 跳过该项后重试）");
    }

    private bool TryString(JsonElement obj, string name, string path, bool required, out string? value)
    {
        value = null;
        if (!obj.TryGetProperty(name, out JsonElement p))
        {
            if (required) _report.Error("MISSING_FIELD", path + "." + name, "缺少必填字段 " + name + "。");
            return !required;
        }
        if (p.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + "." + name, name + " 必须是 string。"); return false; }
        value = p.GetString();
        return true;
    }

    private bool TryDouble(JsonElement obj, string name, string path, double defaultValue, out double value, out bool present)
    {
        value = defaultValue; present = false;
        if (!obj.TryGetProperty(name, out JsonElement p)) return true;
        present = true;
        if (p.ValueKind != JsonValueKind.Number || !p.TryGetDouble(out double d) || !double.IsFinite(d))
        {
            _report.Error("TYPE_MISMATCH", path + "." + name, name + " 必须是有限数字。");
            return false;
        }
        value = d;
        return true;
    }

    private bool TryInt(JsonElement obj, string name, string path, int defaultValue, out int value, out bool present)
    {
        value = defaultValue; present = false;
        if (!obj.TryGetProperty(name, out JsonElement p)) return true;
        present = true;
        if (p.ValueKind != JsonValueKind.Number || !p.TryGetInt32(out int iv)) { _report.Error("TYPE_MISMATCH", path + "." + name, name + " 必须是整数。"); return false; }
        value = iv; return true;
    }

    private bool TryBool(JsonElement obj, string name, string path, bool defaultValue, out bool value, out bool present)
    {
        value = defaultValue; present = false;
        if (!obj.TryGetProperty(name, out JsonElement p)) return true;
        present = true;
        if (p.ValueKind != JsonValueKind.True && p.ValueKind != JsonValueKind.False) { _report.Error("TYPE_MISMATCH", path + "." + name, name + " 必须是 bool。"); return false; }
        value = p.ValueKind == JsonValueKind.True; return true;
    }

    private bool TryStringArray(JsonElement obj, string name, string path, bool required, out List<string>? values)
    {
        values = null;
        if (!obj.TryGetProperty(name, out JsonElement p))
        {
            if (required) _report.Error("MISSING_FIELD", path + "." + name, "缺少必填字符串数组 " + name + "。");
            return !required;
        }
        if (p.ValueKind != JsonValueKind.Array) { _report.Error("TYPE_MISMATCH", path + "." + name, name + " 必须是字符串数组。"); return false; }
        var list = new List<string>();
        int idx = 0;
        foreach (JsonElement e in p.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.String) { _report.Error("TYPE_MISMATCH", path + "." + name + "[" + idx + "]", "数组元素必须是 string。"); return false; }
            list.Add(e.GetString() ?? "");
            idx++;
        }
        values = list; return true;
    }

    private string? NormalizeColor(string? raw, string path)
    {
        if (raw == null) { _report.Error("TYPE_MISMATCH", path, "color 不能为 null。"); return null; }
        string s = raw.Trim();
        if (s.Length == 6) s += "ff";
        if (s.Length != 8) { _report.Error("VALUE_OUT_OF_RANGE", path, "颜色必须是 8 位 rrggbbaa（或 6 位 rrggbb，补 ff）十六进制字符串：" + raw); return null; }
        foreach (char c in s)
        {
            if (!Uri.IsHexDigit(c)) { _report.Error("VALUE_OUT_OF_RANGE", path, "颜色含非十六进制字符：" + raw); return null; }
        }
        return s.ToLowerInvariant();
    }

    private static double Neg(double v) => v == 0d ? 0d : -v;
}
