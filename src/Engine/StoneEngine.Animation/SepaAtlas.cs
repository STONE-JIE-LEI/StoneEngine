using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace StoneEngine.Animation
{
    /// <summary>
    /// .sepa（Stone engine photo album）图集分割数据模型。
    /// <para>
    /// <b>.sepa = JSON 元数据 only</b>（业内标准：TexturePacker/Unity SpriteAtlas 均为元数据 + 共享纹理）：
    /// 核心只保存 ①原始图集纹理的资产路径 ②每个分割区域（名称/源矩形）；帧序 = regions 数组顺序。
    /// 运行时经 <see cref="AnimationFrame.FromSource"/> 直接采样共享纹理，不打包独立像素
    /// （冗余膨胀且破坏图集合批意义）；「导出单张图像」是编辑器辅助功能，不进 .sepa。
    /// </para>
    /// <para>
    /// 格式（camelCase，大小写不敏感；非法条目跳过并告警，对齐 .anim 风格）：
    /// <code>
    /// { "version": 1, "texture": "character/Character/Hit",
    ///   "textureSize": [264, 66],
    ///   "regions": [ { "name": "hit_0", "rect": [0,0,32,32] } ] }
    /// </code>
    /// texture 存 Content 相对资产名（对齐 .anim 资源名约定）；textureSize 可选（编辑器越界校验用）。
    /// </para>
    /// </summary>
    public sealed class SepaAtlas
    {
        /// <summary>原始图集纹理的资产路径（Content 相对资源名）。</summary>
        public string TextureAsset { get; set; } = string.Empty;

        /// <summary>分割区域列表。<b>数组顺序即图集序列帧序</b>（无显式 index 字段，避免双真相源）。</summary>
        public List<SepaAtlasRegion> Regions { get; } = new();

        /// <summary>原始纹理尺寸（编辑器越界校验用；引擎不消费）。</summary>
        public Point? TextureSize { get; set; }

        /// <summary>从 JSON 文本解析（结构不可用返回 null，详见 warnings）。</summary>
        public static SepaAtlas? LoadFromJson(string json, List<string>? warnings = null)
        {
            warnings ??= new List<string>();
            if (string.IsNullOrWhiteSpace(json))
            {
                warnings.Add("[Sepa] .sepa 内容为空，无法解析。");
                return null;
            }

            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    warnings.Add("[Sepa] .sepa 根节点应为对象。");
                    return null;
                }

                var atlas = new SepaAtlas();
                if (root.TryGetProperty("texture", out var texEl) && texEl.ValueKind == JsonValueKind.String)
                    atlas.TextureAsset = texEl.GetString() ?? string.Empty;

                if (root.TryGetProperty("textureSize", out var sizeEl) && sizeEl.ValueKind == JsonValueKind.Array)
                {
                    var a = sizeEl.EnumerateArray().Select(e => e.GetInt32()).ToArray();
                    if (a.Length >= 2) atlas.TextureSize = new Point(a[0], a[1]);
                }

                if (root.TryGetProperty("regions", out var regionsEl) && regionsEl.ValueKind == JsonValueKind.Array)
                {
                    int i = 0;
                    foreach (var r in regionsEl.EnumerateArray())
                    {
                        try
                        {
                            string name = r.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String
                                ? nEl.GetString() ?? $"region_{i}" : $"region_{i}";
                            if (!r.TryGetProperty("rect", out var rectEl) || rectEl.ValueKind != JsonValueKind.Array)
                            {
                                warnings.Add($"[Sepa] 区域[{i}]「{name}」缺少 rect，已跳过。");
                                i++;
                                continue;
                            }
                            var a = rectEl.EnumerateArray().Select(e => e.GetInt32()).ToArray();
                            if (a.Length != 4)
                            {
                                warnings.Add($"[Sepa] 区域[{i}]「{name}」rect 应为 [x,y,w,h] 四分量，已跳过。");
                                i++;
                                continue;
                            }
                            var rect = new Rectangle(a[0], a[1], a[2], a[3]);
                            if (rect.Width <= 0 || rect.Height <= 0)
                            {
                                warnings.Add($"[Sepa] 区域[{i}]「{name}」rect 尺寸非正（{rect.Width}×{rect.Height}），已跳过。");
                                i++;
                                continue;
                            }
                            atlas.Regions.Add(new SepaAtlasRegion { Name = name, Source = rect });
                        }
                        catch (Exception ex)
                        {
                            warnings.Add($"[Sepa] 区域[{i}] 解析失败已跳过：{ex.Message}");
                        }
                        i++;
                    }
                }
                else
                {
                    warnings.Add("[Sepa] 缺少 regions 数组 —— 将得到空图集。");
                }

                return atlas;
            }
            catch (JsonException ex)
            {
                warnings.Add($"[Sepa] .sepa JSON 解析失败：{ex.Message}");
                return null;
            }
        }

        /// <summary>从 .sepa 文件解析（内部读文本后走 <see cref="LoadFromJson"/>）。</summary>
        public static SepaAtlas? LoadFromFile(string path, List<string>? warnings = null)
            => LoadFromJson(File.ReadAllText(path), warnings);

        /// <summary>序列化为 .sepa JSON 文本（camelCase；regions 按数组序输出）。</summary>
        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"version\": 1,\n  \"texture\": ");
            sb.Append(JsonSerializer.Serialize(TextureAsset));
            if (TextureSize is Point s)
            {
                sb.Append(",\n  \"textureSize\": [").Append(s.X).Append(", ").Append(s.Y).Append(']');
            }
            sb.Append(",\n  \"regions\": [");
            for (int i = 0; i < Regions.Count; i++)
            {
                var r = Regions[i];
                sb.Append(i == 0 ? "\n    " : ",\n    ");
                sb.Append("{ \"name\": ").Append(JsonSerializer.Serialize(r.Name));
                sb.Append(", \"rect\": [").Append(r.Source.X).Append(", ").Append(r.Source.Y)
                  .Append(", ").Append(r.Source.Width).Append(", ").Append(r.Source.Height).Append("] }");
            }
            sb.Append(Regions.Count > 0 ? "\n  ]" : "]");
            sb.Append("\n}");
            return sb.ToString();
        }

    }

    /// <summary>单个分割区域：标识名 + 源矩形（可变 —— 编辑器可重命名/调整大小/重排）。
    /// <b>.sepa 不含任何动画时序信息</b>（逐帧时长属 .anim，见 AnimClipDefinition）。</summary>
    public sealed class SepaAtlasRegion
    {
        /// <summary>区域标识名（作为图集帧、导出图像的名称）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>源矩形（原始图集纹理坐标）。</summary>
        public Rectangle Source { get; set; }

        public override string ToString()
            => $"{Name} ({Source.X},{Source.Y} {Source.Width}×{Source.Height})";
    }

    /// <summary>.sepa 相关纯函数（编辑器/测试复用）。</summary>
    public static class SepaAtlasUtils
    {        /// <summary>
        /// 将矩形收缩到区域内<b>非透明像素</b>的包围盒（trim）。
        /// <paramref name="pixels"/> 为整张纹理的行主序像素（<c>Texture2D.GetData&lt;Color&gt;</c> 结果）。
        /// 区域内全透明返回 <see cref="Rectangle.Empty"/>。
        /// </summary>
        public static Rectangle TrimOpaque(Color[] pixels, int texW, Rectangle r, int alphaThreshold = 1)
        {
            int x0 = Math.Max(0, r.X), y0 = Math.Max(0, r.Y);
            int x1 = Math.Min(r.X + r.Width, texW), y1 = Math.Min(r.Y + r.Height, pixels.Length / Math.Max(1, texW));
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            for (int y = y0; y < y1; y++)
            {
                int row = y * texW;
                for (int x = x0; x < x1; x++)
                {
                    if (pixels[row + x].A > alphaThreshold)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }
            return maxX < minX ? Rectangle.Empty : new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
        }

        /// <summary>
        /// <b>自动切帧（空白投影切分）</b>：列投影 → 行投影两段式。
        /// <para>
        /// ① 列占用投影（任一像素 A &gt; threshold 即占用）→ 找宽度 ≥ <paramref name="minGap"/> 的
        /// 全透明列带切横片；② 每横片内行投影切行带；③ 每 (列带×行带) 调 <see cref="TrimOpaque"/>
        /// 紧缩到非透明包围盒；④ 过滤空区域与任一维 &lt; <paramref name="minSize"/> 的碎片。
        /// 返回顺序 = <b>阅读序</b>（左→右、上→下）。
        /// </para>
        /// <para>
        /// 适用：整齐排布（帧间有透明间隔）的图集（横排条带 / 网格；对应用户 Idle.png 类素材）。
        /// 已知局限：L 形排布、相邻帧像素接触（无间隔）会合并为一块 —— 切完在面板手动微调
        /// （既定工作流；相邻无间隔的确定性行为已由自检 4.13 固化）。
        /// </para>
        /// </summary>
        public static List<Rectangle> DetectFrames(Color[] pixels, int texW, int texH,
            int minGap = 1, int alphaThreshold = 1, int minSize = 2)
        {
            var result = new List<Rectangle>();
            if (pixels == null || texW <= 0 || texH <= 0) return result;

            // ① 列占用投影
            var colOccupied = new bool[texW];
            for (int x = 0; x < texW; x++)
            {
                for (int y = 0; y < texH; y++)
                {
                    if (pixels[y * texW + x].A > alphaThreshold) { colOccupied[x] = true; break; }
                }
            }

            foreach (var (cx0, cx1) in OccupiedBands(colOccupied, texW, minGap))
            {
                // ② 横片内行占用投影
                var rowOccupied = new bool[texH];
                for (int y = 0; y < texH; y++)
                {
                    for (int x = cx0; x < cx1; x++)
                    {
                        if (pixels[y * texW + x].A > alphaThreshold) { rowOccupied[y] = true; break; }
                    }
                }
                foreach (var (ry0, ry1) in OccupiedBands(rowOccupied, texH, minGap))
                {
                    // ③ 紧缩到非透明包围盒 + ④ 过滤碎片
                    var trimmed = TrimOpaque(pixels, texW,
                        new Rectangle(cx0, ry0, cx1 - cx0, ry1 - ry0), alphaThreshold);
                    if (trimmed != Rectangle.Empty
                        && trimmed.Width >= minSize && trimmed.Height >= minSize)
                    {
                        result.Add(trimmed);
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// 占用带切分：把布尔占用序列切成连续占用段（间隔宽度 ≥ <paramref name="minGap"/> 才算切分点）。
        /// 返回段的 <c>Start</c>/<c>End</c>（End 为独占上界）。
        /// </summary>
        private static IEnumerable<(int Start, int End)> OccupiedBands(bool[] occupied, int length, int minGap)
        {
            int start = -1;
            int gap = 0;
            for (int i = 0; i < length; i++)
            {
                if (occupied[i])
                {
                    if (start < 0) start = i;
                    gap = 0;
                }
                else if (start >= 0)
                {
                    gap++;
                    if (gap >= minGap)
                    {
                        yield return (start, i - gap + 1);
                        start = -1;
                        gap = 0;
                    }
                }
            }
            if (start >= 0) yield return (start, length);
        }
    }

    /// <summary>
    /// 动画剪辑资产的<b>统一装载分派</b>：解析字节并构建 AnimationClip。
    /// <para>
    /// <b>内容嗅探分派</b>（与扩展名解耦）：JSON 根含 <c>regions</c> 字段 → <see cref="SepaAtlas"/>
    /// （图集模式：共享纹理按其内路径经 rm 解析）；否则 → <see cref="AnimationClipJson"/>（.anim）。
    /// 原因：资产名经 Catalog 登记后<b>无扩展名</b>（如 "atlas/Idle"），按 ".sepa" 后缀判断会漏判
    /// ⇒ 图集被当 .anim 解析 ⇒ 「缺少 frames 数组」空剪辑。
    /// 场景绑定器（SceneAnimationBinder）与编辑器检查器重绑<b>共用此入口</b>，两条路径行为一致。
    /// </para>
    /// </summary>
    public static class AnimatorClipAssets
    {
        public static AnimationClip? LoadClipAsset(string assetName, byte[] bytes, Core.IResourceManager? rm, List<string>? warnings)
        {
            string text = Encoding.UTF8.GetString(bytes);
            if (LooksLikeSepa(text))
            {
                // ★ .sepa 语义收敛：纯图集切割产物（不含动画时序）——不再作为可播放剪辑。
                //   明确失败 + 可读提示（两调用点已 try/catch：binder 写 warnings / 检查器 DebugLog.Warn）
                throw new InvalidOperationException(
                    $"「{assetName}」是 .sepa 图集切割数据（不含动画时序），无法直接播放。" +
                    "请用「动画编辑面板」引用它生成 .anim，再选择该 .anim。");
            }
            var def = AnimClipDefinition.LoadFromJson(text, assetName, warnings);
            if (def == null) return null;
            // ★ 装载身份 = 资产名：Animator 剪辑库键与状态机 AnimationState.ClipName 都按资产名匹配，
            //   故 .anim 内的自定义 name 在装载路径下被资产名覆盖（面板编辑内部仍可见 name）
            def.Name = assetName;
            return def.ToAnimationClip(rm, warnings);
        }

        /// <summary>内容嗅探：JSON 对象且含 <c>regions</c> 字段 ⇒ .sepa 格式（解析失败按非 .sepa 处理，交下游统一告警）。</summary>
        private static bool LooksLikeSepa(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("regions", out _);
            }
            catch
            {
                return false;
            }
        }
    }
}
