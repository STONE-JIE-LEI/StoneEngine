using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Nodes;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace StoneEngine.Animation
{
    /// <summary>
    /// <b>.anim 帧条目</b>（可编辑）：三选一的帧来源 + 逐帧时长。
    /// 优先级 <c>Region &gt; Texture &gt; Src</c>（互斥）。
    /// </summary>
    public sealed class AnimClipFrame
    {
        /// <summary>region 名引用（来自 <see cref="AnimClipDefinition.SepaAsset"/> 指向的 .sepa）。</summary>
        public string? Region { get; set; }

        /// <summary>内联矩形（无 sepa 时的自包含来源）。</summary>
        public Rectangle? Src { get; set; }

        /// <summary>序列帧纹理资产名（逐帧独立纹理）。</summary>
        public string? Texture { get; set; }

        /// <summary>该帧时长（秒）。<b>0 = 用 <see cref="AnimClipDefinition.DefaultFrameDuration"/></b>。</summary>
        public float Duration { get; set; }

        public override string ToString() => Region != null
            ? $"{Region} ({Duration:0.###}s)"
            : Src is { } r ? $"[{r.X},{r.Y} {r.Width}×{r.Height}] ({Duration:0.###}s)"
            : $"{Texture ?? "?"} ({Duration:0.###}s)";
    }

    /// <summary>
    /// 事件条目（时间点 + <b>目标方法名</b> + 可选参数，Unity 式动画事件）。
    /// 播放到 <see cref="Time"/> 时，由 SceneAssets 的事件派发器在挂载节点上按名查找脚本方法并调用。
    /// </summary>
    public sealed class AnimClipEvent
    {
        public float Time { get; set; }

        /// <summary>目标方法名（只存名，Unity 式——触发时按节点上的脚本实例解析）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>参数种类（None = 无参方法）。</summary>
        public ScriptEventArgumentKind ArgumentKind { get; set; } = ScriptEventArgumentKind.None;

        /// <summary>int 参数值（<see cref="ArgumentKind"/> = Int 时有效）。</summary>
        public int ArgInt { get; set; }

        /// <summary>float 参数值（Float 时有效）。</summary>
        public float ArgFloat { get; set; }

        /// <summary>string 参数值（String 时有效）。</summary>
        public string? ArgString { get; set; }
    }

    /// <summary>
    /// <b>.anim 动画剪辑定义</b>——Animator 的数据层（可变可编辑模型，对标 <see cref="SepaAtlas"/> 的角色）。
    /// <para>
    /// 职责划分：<c>.sepa</c> = 图集切割产物（矩形唯一真相源）；<b><c>.anim</c> = 动画时序唯一真相源</b>
    /// （可引用 .sepa 的 region 名 + 每帧时长 / 默认帧时长 / 播放速度 / 循环模式 / 共享纹理）。
    /// 总时长<b>派生不存</b>（= 各帧时长之和，避免双真相源）。
    /// </para>
    /// <para>格式（version 2，camelCase，解析失败返回 null 并写 warnings）：</para>
    /// <code>
    /// { "version": 2, "name": "walk", "sepa": "atlas/Idle", "speed": 1.0,
    ///   "loopMode": "Loop", "defaultFrameDuration": 0.1, "texture": "Sprites/hero",
    ///   "frames": [ { "region": "region_0", "duration": 0.1 }, { "src": [0,0,32,32] } ],
    ///   "events": [ { "time": 0.5, "name": "footstep" } ] }
    /// </code>
    /// </summary>
    public sealed class AnimClipDefinition
    {
        public string Name { get; set; } = string.Empty;

        /// <summary>帧 region 名来源（.sepa 资产名，Content 相对、无扩展名）。null = 内联模式。</summary>
        public string? SepaAsset { get; set; }

        /// <summary>clip 级默认播放速度（装载后由 Animator 写入 Player.PlaybackSpeed）。</summary>
        public float Speed { get; set; } = 1f;

        public AnimationLoopMode LoopMode { get; set; } = AnimationLoopMode.Loop;

        public float DefaultFrameDuration { get; set; } = 1f / 15f;

        /// <summary>共享纹理资产名（图集模式，可空——region 模式由 .sepa 的 texture 提供）。</summary>
        public string? Texture { get; set; }

        public List<AnimClipFrame> Frames { get; } = new();

        /// <summary>事件（保留透传，不编辑）。</summary>
        public List<AnimClipEvent> Events { get; } = new();

        /// <summary>
        /// <b>属性轨道</b>（Unity 式：一个 .anim 同时含帧序列与属性关键帧轨道）。
        /// 物化为运行时 <see cref="Track{T}"/> 由 <c>TrackBindingFactory</c> 负责。
        /// </summary>
        public List<AnimTrackDefinition> Tracks { get; } = new();

        /// <summary>总时长（派生值 = 各帧有效时长之和，仅用于展示）。</summary>
        public float TotalDuration
        {
            get
            {
                float t = 0f;
                foreach (var f in Frames)
                    t += f.Duration > 0f ? f.Duration : DefaultFrameDuration;
                return t;
            }
        }

        /// <summary>轨道最大时长（秒；无轨道为 0）。</summary>
        public float TracksDuration
        {
            get
            {
                float d = 0f;
                foreach (var t in Tracks)
                    if (t.Duration > d) d = t.Duration;
                return d;
            }
        }

        /// <summary>
        /// 把全部轨道物化并绑定到 <paramref name="player"/>（运行时装载 / 编辑器预览共用）；
        /// 目标组件缺失（如无 Sprite）时告警并跳过该轨道，不抛。
        /// </summary>
        public void BuildTracksInto(Node node, TrackPlayer player, List<string>? warnings = null)
        {
            if (player == null) return;
            foreach (var track in Tracks)
                TrackBindingFactory.Bind(node, player, track, warnings);
        }

        /// <summary>从 JSON 文本解析（结构不可用返回 null，详见 warnings）。</summary>
        public static AnimClipDefinition? LoadFromJson(string json, string fallbackName, List<string>? warnings = null)
        {
            warnings ??= new List<string>();
            if (string.IsNullOrWhiteSpace(json))
            {
                warnings.Add("[Anim] .anim 内容为空，无法解析。");
                return null;
            }

            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    warnings.Add("[Anim] .anim 根节点应为对象。");
                    return null;
                }

                var def = new AnimClipDefinition
                {
                    Name = GetString(root, "name") ?? fallbackName,
                    SepaAsset = NormalizeAssetName(GetString(root, "sepa")),
                    Speed = GetFloat(root, "speed") ?? 1f,
                    DefaultFrameDuration = GetFloat(root, "defaultFrameDuration") ?? 1f / 15f,
                    Texture = GetString(root, "texture"),
                };
                if (def.DefaultFrameDuration <= 0f) def.DefaultFrameDuration = 1f / 15f;
                if (def.Speed <= 0f) def.Speed = 1f;

                if (GetString(root, "loopMode") is { } loopText
                    && Enum.TryParse<AnimationLoopMode>(loopText, ignoreCase: true, out var loop))
                {
                    def.LoopMode = loop;
                }

                if (root.TryGetProperty("frames", out var framesEl) && framesEl.ValueKind == JsonValueKind.Array)
                {
                    int i = 0;
                    foreach (var f in framesEl.EnumerateArray())
                    {
                        try
                        {
                            var frame = new AnimClipFrame { Duration = GetFloat(f, "duration") ?? 0f };
                            // 来源优先级：region > texture > src（互斥）
                            if (GetString(f, "region") is { } regionName)
                            {
                                frame.Region = regionName;
                            }
                            else if (GetString(f, "texture") is { } frameTex)
                            {
                                frame.Texture = frameTex;
                            }
                            else if (f.TryGetProperty("src", out var srcEl) && srcEl.ValueKind == JsonValueKind.Array)
                            {
                                // 与旧解析器同宽容度：接受浮点字面量（GetSingle → 取整）
                                var a = srcEl.EnumerateArray().Select(e => e.GetSingle()).ToArray();
                                if (a.Length == 4)
                                    frame.Src = new Rectangle((int)a[0], (int)a[1], (int)a[2], (int)a[3]);
                                else
                                    warnings.Add($"[Anim] 帧[{i}] src 应为 [x,y,w,h] 四分量，已按空帧处理。");
                            }
                            else
                            {
                                warnings.Add($"[Anim] 帧[{i}] 无 region/texture/src 来源，已按空帧处理。");
                            }
                            def.Frames.Add(frame);
                        }
                        catch (Exception ex)
                        {
                            warnings.Add($"[Anim] 帧[{i}] 解析失败已跳过：{ex.Message}");
                        }
                        i++;
                    }
                }
                else
                {
                    warnings.Add("[Anim] 缺少 frames 数组 —— 将得到空剪辑（IsEmpty）。");
                }

                if (root.TryGetProperty("events", out var eventsEl) && eventsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var e in eventsEl.EnumerateArray())
                    {
                        float time = GetFloat(e, "time") ?? -1f;
                        string? evName = GetString(e, "name");
                        if (time < 0f || string.IsNullOrEmpty(evName))
                        {
                            warnings.Add("[Anim] 事件缺 time/name，已跳过。");
                            continue;
                        }

                        var ev = new AnimClipEvent { Time = time, Name = evName! };
                        // 参数种类（缺省/非法 → None，向后兼容旧 {time,name} 档）
                        string? argType = GetString(e, "argType");
                        if (!string.IsNullOrEmpty(argType)
                            && Enum.TryParse<ScriptEventArgumentKind>(argType, ignoreCase: true, out var kind))
                        {
                            ev.ArgumentKind = kind;
                            switch (kind)
                            {
                                case ScriptEventArgumentKind.Int:
                                    ev.ArgInt = (int)(GetFloat(e, "argInt") ?? 0f);
                                    break;
                                case ScriptEventArgumentKind.Float:
                                    ev.ArgFloat = GetFloat(e, "argFloat") ?? 0f;
                                    break;
                                case ScriptEventArgumentKind.String:
                                    ev.ArgString = GetString(e, "argString") ?? string.Empty;
                                    break;
                            }
                        }
                        else if (!string.IsNullOrEmpty(argType))
                        {
                            warnings.Add($"[Anim] 事件「{evName}」参数类型「{argType}」无法识别，已回退无参（None）。");
                        }
                        def.Events.Add(ev);
                    }
                }

                // —— 属性轨道（可选；无 tracks 键 ⇒ 空列表，旧档兼容）——
                if (root.TryGetProperty("tracks", out var tracksEl) && tracksEl.ValueKind == JsonValueKind.Array)
                {
                    int ti = 0;
                    foreach (var t in tracksEl.EnumerateArray())
                    {
                        try
                        {
                            string? token = GetString(t, "target");
                            if (!TrackTargetInfo.TryParseTarget(token, out var target))
                            {
                                warnings.Add($"[Anim] 轨道[{ti}] target「{token ?? "null"}」无法识别，已跳过。");
                                ti++;
                                continue;
                            }

                            var track = new AnimTrackDefinition { Target = target };
                            if (GetString(t, "wrapMode") is { } wrapText
                                && Enum.TryParse<TrackWrapMode>(wrapText, ignoreCase: true, out var wrap))
                            {
                                track.WrapMode = wrap;
                            }
                            // type 字段仅做一致性校验（真相源是 target）
                            if (GetString(t, "type") is { } typeText
                                && Enum.TryParse<TrackValueType>(typeText, ignoreCase: true, out var declared)
                                && declared != track.ValueType)
                            {
                                warnings.Add($"[Anim] 轨道[{ti}] 声明类型 {declared} 与目标 {target} 的期望类型 " +
                                    $"{track.ValueType} 不符，已按目标类型解析。");
                            }

                            int expectLen = track.ValueLength;
                            if (t.TryGetProperty("keyframes", out var kfsEl) && kfsEl.ValueKind == JsonValueKind.Array)
                            {
                                int ki = 0;
                                foreach (var kf in kfsEl.EnumerateArray())
                                {
                                    float time = GetFloat(kf, "time") ?? -1f;
                                    if (time < 0f)
                                    {
                                        warnings.Add($"[Anim] 轨道[{ti}] 关键帧[{ki}] 缺 time，已跳过。");
                                        ki++;
                                        continue;
                                    }
                                    var ease = EaseType.Linear;
                                    if (GetString(kf, "ease") is { } easeText
                                        && !Enum.TryParse<EaseType>(easeText, ignoreCase: true, out ease))
                                    {
                                        warnings.Add($"[Anim] 轨道[{ti}] 关键帧[{ki}] ease「{easeText}」无法识别，已回退 Linear。");
                                        ease = EaseType.Linear;
                                    }
                                    var value = ReadTrackValue(kf, expectLen);
                                    if (value == null)
                                    {
                                        warnings.Add($"[Anim] 轨道[{ti}] 关键帧[{ki}] value 分量不符（需 {expectLen} 个），已跳过。");
                                        ki++;
                                        continue;
                                    }
                                    track.AddKeyframe(time, value, ease);
                                    ki++;
                                }
                            }
                            def.Tracks.Add(track);
                        }
                        catch (Exception ex)
                        {
                            warnings.Add($"[Anim] 轨道[{ti}] 解析失败已跳过：{ex.Message}");
                        }
                        ti++;
                    }
                }

                return def;
            }
            catch (JsonException ex)
            {
                warnings.Add($"[Anim] .anim JSON 解析失败：{ex.Message}");
                return null;
            }
        }

        /// <summary>从文件解析。</summary>
        public static AnimClipDefinition? LoadFromFile(string path, string fallbackName, List<string>? warnings = null)
            => LoadFromJson(File.ReadAllText(path), fallbackName, warnings);

        /// <summary>序列化为 .anim JSON（version 2；总时长派生不写；region 引用优先输出）。</summary>
        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"version\": 3,\n  \"name\": ").Append(JsonSerializer.Serialize(Name));
            if (!string.IsNullOrEmpty(SepaAsset))
                sb.Append(",\n  \"sepa\": ").Append(JsonSerializer.Serialize(SepaAsset));
            sb.Append(",\n  \"speed\": ").Append(Num(Speed));
            sb.Append(",\n  \"loopMode\": \"").Append(LoopMode).Append('"');
            sb.Append(",\n  \"defaultFrameDuration\": ").Append(Num(DefaultFrameDuration));
            if (!string.IsNullOrEmpty(Texture))
                sb.Append(",\n  \"texture\": ").Append(JsonSerializer.Serialize(Texture));

            sb.Append(",\n  \"frames\": [");
            for (int i = 0; i < Frames.Count; i++)
            {
                var f = Frames[i];
                sb.Append(i == 0 ? "\n    " : ",\n    ");
                sb.Append("{ ");
                if (!string.IsNullOrEmpty(f.Region))
                    sb.Append("\"region\": ").Append(JsonSerializer.Serialize(f.Region));
                else if (!string.IsNullOrEmpty(f.Texture))
                    sb.Append("\"texture\": ").Append(JsonSerializer.Serialize(f.Texture));
                else if (f.Src is { } r)
                    sb.Append("\"src\": [").Append(r.X).Append(", ").Append(r.Y)
                      .Append(", ").Append(r.Width).Append(", ").Append(r.Height).Append(']');
                else
                    sb.Append("\"src\": [0, 0, 0, 0]");
                if (f.Duration > 0f)
                    sb.Append(", \"duration\": ").Append(Num(f.Duration));
                sb.Append(" }");
            }
            sb.Append(Frames.Count > 0 ? "\n  ]" : "]");

            if (Events.Count > 0)
            {
                sb.Append(",\n  \"events\": [");
                for (int i = 0; i < Events.Count; i++)
                {
                    var e = Events[i];
                    sb.Append(i == 0 ? "\n    " : ",\n    ");
                    sb.Append("{ \"time\": ").Append(Num(e.Time))
                      .Append(", \"name\": ").Append(JsonSerializer.Serialize(e.Name));
                    if (e.ArgumentKind != ScriptEventArgumentKind.None)
                    {
                        sb.Append(", \"argType\": \"").Append(e.ArgumentKind).Append('"');
                        switch (e.ArgumentKind)
                        {
                            case ScriptEventArgumentKind.Int:
                                sb.Append(", \"argInt\": ").Append(e.ArgInt);
                                break;
                            case ScriptEventArgumentKind.Float:
                                sb.Append(", \"argFloat\": ").Append(Num(e.ArgFloat));
                                break;
                            case ScriptEventArgumentKind.String:
                                sb.Append(", \"argString\": ").Append(JsonSerializer.Serialize(e.ArgString ?? string.Empty));
                                break;
                        }
                    }
                    sb.Append(" }");
                }
                sb.Append("\n  ]");
            }
            // —— 属性轨道（仅当存在时写出：旧档往返字节稳定）——
            if (Tracks.Count > 0)
            {
                sb.Append(",\n  \"tracks\": [");
                for (int i = 0; i < Tracks.Count; i++)
                {
                    var t = Tracks[i];
                    sb.Append(i == 0 ? "\n    " : ",\n    ");
                    sb.Append("{ \"target\": \"").Append(TrackTargetInfo.JsonToken(t.Target)).Append('"');
                    sb.Append(", \"type\": \"").Append(t.ValueType).Append('"');
                    sb.Append(", \"wrapMode\": \"").Append(t.WrapMode).Append('"');
                    sb.Append(", \"keyframes\": [");
                    for (int k = 0; k < t.Keyframes.Count; k++)
                    {
                        var kf = t.Keyframes[k];
                        sb.Append(k == 0 ? "\n      " : ",\n      ");
                        sb.Append("{ \"time\": ").Append(Num(kf.Time));
                        sb.Append(", \"value\": ").Append(FormatTrackValue(kf.Value));
                        if (kf.Ease != EaseType.Linear)
                            sb.Append(", \"ease\": \"").Append(kf.Ease).Append('"');
                        sb.Append(" }");
                    }
                    sb.Append(t.Keyframes.Count > 0 ? "\n    ] }" : "] }");
                }
                sb.Append("\n  ]");
            }
            sb.Append("\n}");
            return sb.ToString();
        }

        /// <summary>保存到文件（自动建父目录）。</summary>
        public void SaveToFile(string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, ToJson());
        }

        /// <summary>
        /// 构建运行时剪辑：region 引用经 <see cref="SepaAsset"/> 解析（rm 读 .sepa → region 名→矩形）；
        /// region 缺失/改名 → 告警跳过该帧；共享纹理 = <see cref="Texture"/> 或 .sepa 的 texture 字段。
        /// </summary>
        public AnimationClip? ToAnimationClip(IResourceManager? rm, List<string>? warnings = null)
        {
            warnings ??= new List<string>();

            // region 名 → 矩形映射（来自 .sepa）
            var regionMap = new Dictionary<string, Rectangle>(StringComparer.Ordinal);
            var sepaWarnings = new List<string>();
            string? sharedTexAsset = Texture;
            if (!string.IsNullOrEmpty(SepaAsset))
            {
                try
                {
                    byte[]? bytes = rm?.Load<byte[]>(SepaAsset!);
                    if (bytes == null)
                    {
                        warnings.Add($"[Anim] 找不到 .sepa 资产「{SepaAsset}」（region 引用无法解析）。");
                    }
                    else
                    {
                        var sepa = SepaAtlas.LoadFromJson(Encoding.UTF8.GetString(bytes), sepaWarnings);
                        if (sepa == null)
                        {
                            warnings.AddRange(sepaWarnings);
                            warnings.Add($"[Anim] .sepa 资产「{SepaAsset}」解析失败（region 引用无法解析）。");
                        }
                        else
                        {
                            foreach (var r in sepa.Regions)
                                regionMap[r.Name] = r.Source;
                            if (string.IsNullOrEmpty(sharedTexAsset))
                                sharedTexAsset = sepa.TextureAsset;
                        }
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add($"[Anim] .sepa 资产「{SepaAsset}」加载失败：{ex.Message}");
                }
            }

            var frames = new List<AnimationFrame>(Frames.Count);
            for (int i = 0; i < Frames.Count; i++)
            {
                var f = Frames[i];
                if (!string.IsNullOrEmpty(f.Region))
                {
                    if (regionMap.TryGetValue(f.Region!, out var rect))
                    {
                        frames.Add(AnimationFrame.FromSource(rect, f.Duration));
                    }
                    else
                    {
                        warnings.Add($"[Anim] 帧[{i}] 引用的 region「{f.Region}」在「{SepaAsset}」中不存在（可能被删/改名），已跳过。");
                    }
                }
                else if (!string.IsNullOrEmpty(f.Texture))
                {
                    Texture2D? frameTex = null;
                    try { frameTex = rm?.Load<Texture2D>(f.Texture!); }
                    catch (Exception ex) { warnings.Add($"[Anim] 帧[{i}] 纹理「{f.Texture}」加载失败：{ex.Message}"); }
                    if (frameTex == null)
                    {
                        // 与旧解析器同语义：序列帧纹理解析失败 ⇒ 跳过该帧（null 图集帧会与图集模式混淆）
                        warnings.Add($"[Anim] 帧[{i}] 纹理「{f.Texture}」未解析（资源管理器未启用或资源缺失），已跳过该帧。");
                        continue;
                    }
                    frames.Add(AnimationFrame.FromTexture(frameTex, f.Duration));
                }
                else
                {
                    frames.Add(AnimationFrame.FromSource(f.Src ?? Rectangle.Empty, f.Duration));
                }
            }

            Texture2D? atlasTex = null;
            if (!string.IsNullOrEmpty(sharedTexAsset))
            {
                try { atlasTex = rm?.Load<Texture2D>(sharedTexAsset!); }
                catch (Exception ex) { warnings.Add($"[Anim] 共享纹理「{sharedTexAsset}」加载失败：{ex.Message}"); }
            }

            var events = Events.Select(e => new AnimationEvent(
                e.Time, e.Name, e.ArgumentKind, EventArgValue(e)));
            return AnimationClip.Create(Name, frames, DefaultFrameDuration, LoopMode, atlasTex, events, Speed, Tracks);
        }

        // ==================== 助手 ====================

        /// <summary>事件参数值物化（Int→装箱 int / Float→float / String→string；Node/AnimationEvent/None → null 运行时注入）。</summary>
        private static object? EventArgValue(AnimClipEvent e) => e.ArgumentKind switch
        {
            ScriptEventArgumentKind.Int => e.ArgInt,
            ScriptEventArgumentKind.Float => e.ArgFloat,
            ScriptEventArgumentKind.String => e.ArgString ?? string.Empty,
            _ => null,
        };

        /// <summary>读取关键帧 value（Float 接受裸数或 [v]；Vector2 需 2 分量；Color 需 4 分量 0..1）。</summary>
        private static float[]? ReadTrackValue(JsonElement kf, int expectLen)
        {
            if (!kf.TryGetProperty("value", out var vEl)) return null;
            var list = new List<float>();
            if (vEl.ValueKind == JsonValueKind.Number)
            {
                list.Add((float)vEl.GetDouble());
            }
            else if (vEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in vEl.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Number) return null;
                    list.Add((float)e.GetDouble());
                }
            }
            else
            {
                return null;
            }
            return list.Count == expectLen ? list.ToArray() : null;
        }

        /// <summary>格式化关键帧值（Color 归一 0..1；其余原值）。</summary>
        private static string FormatTrackValue(float[] value)
        {
            var sb = new StringBuilder("[");
            for (int i = 0; i < value.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(Num(value[i]));
            }
            return sb.Append(']').ToString();
        }

        /// <summary>资产名规整：正斜杠 + 去扩展名（与 Catalog 登记名同源）。</summary>
        public static string? NormalizeAssetName(string? assetName)
        {
            if (string.IsNullOrWhiteSpace(assetName)) return null;
            string n = assetName.Replace('\\', '/');
            int dot = n.LastIndexOf('.');
            int slash = n.LastIndexOf('/');
            if (dot > slash) n = n.Substring(0, dot);
            return n;
        }

        private static string Num(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

        private static string? GetString(JsonElement el, string name)
            => el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

        private static float? GetFloat(JsonElement el, string name)
            => el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetSingle(out var v)
                ? v : null;
    }
}
