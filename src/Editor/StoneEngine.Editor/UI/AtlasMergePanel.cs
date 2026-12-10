using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Animation;
using StoneEngine.Rendering;
using ImGuiNET;
using Rectangle = Microsoft.Xna.Framework.Rectangle;
using Point = Microsoft.Xna.Framework.Point;   // 编辑器工程开着 UseWindowsForms ⇒ 与 System.Drawing.Rectangle 歧义
using NumVec2 = System.Numerics.Vector2;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// <b>「图集合并」面板</b>：把多张纹理拼成一张图集，导出为 <c>.png</c> 或引擎专属 <c>.sepa</c>。
    /// <para>两种模式（同一套导出通路）：</para>
    /// <list type="number">
    /// <item><b>合并</b>：多选工程纹理 → <see cref="Texture2DAtlas{TKey}.CreateFromTexturesByName"/> 打包
    ///   → 预览 + 区域表 → 导出 <c>.png</c>（图集本身）/ <c>.sepa</c>（图集元数据，<b>同时</b>写出同名 .png）；</item>
    /// <item><b>转换为 .sepa</b>：选一张<b>已经拼好的整图</b> + 网格参数（单元格尺寸/间隔/边距）
    ///   → 用 <see cref="Texture2DAtlas{TKey}.FromExistingAtlas"/> 包装成图集对象 → 导出 <c>.sepa</c>。
    ///   这就是"PNG 图集 → .sepa"的一键转换，也是 <c>.sepa 优先 + PNG 兼容</c> 策略里的升级路径。</item>
    /// </list>
    /// <para>为什么 .sepa 值得优先：它是纯 JSON 元数据（纹理资产名 + 区域表），不复制像素 ⇒ 同一张图集可以被
    /// 动画剪辑、瓦片集等复用，且换图集不必重导元数据。</para>
    /// </summary>
    public sealed class AtlasMergePanel
    {
        private readonly EditorApp _app;

        /// <summary>模式：false = 多图合并；true = 整图转 .sepa。</summary>
        private bool _convertMode;

        // —— 合并模式 ——
        private readonly HashSet<string> _selected = new(StringComparer.Ordinal);   // 勾选的纹理资产名
        private int _padding = 2;
        private int _maxSizeIndex = 2;                                              // 0=1024 1=2048 2=4096
        private static readonly int[] MaxSizes = { 1024, 2048, 4096 };

        // —— 转换模式 ——
        private string _convertAsset = string.Empty;
        private int _cellW = 16, _cellH = 16, _spacing, _margin;

        // —— 结果 ——
        private Texture2DAtlas<string>? _atlas;
        private readonly List<(string Name, Rectangle Rect)> _regions = new();
        private string _outputName = "atlas/merged_atlas";
        private string _status = string.Empty;
        private bool _statusOk = true;
        private nint _previewTexId;
        private Texture2D? _previewTexture;

        /// <summary>构造。</summary>
        /// <param name="app">编辑器应用。</param>
        public AtlasMergePanel(EditorApp app) => _app = app;

        /// <summary>由菜单打开的可见标志。</summary>
        public bool IsOpen { get; set; }

        /// <summary>关闭时释放 GPU/ImGui 资源。</summary>
        public void Close()
        {
            if (_previewTexId != 0) { _app.ImGui?.UnregisterTexture(_previewTexId); _previewTexId = 0; }
            _previewTexture = null;
            ReleaseThumbs();
            _atlas?.Dispose();       // 合并模式产出的图集纹理归本面板所有
            _atlas = null;
            _regions.Clear();
            IsOpen = false;
        }

        /// <summary>每帧绘制（由 <c>EditorUi.Draw</c> 调用）。</summary>
        public void Draw()
        {
            if (!IsOpen) return;
            ImGuiNET.ImGui.SetNextWindowSize(new NumVec2(560f, 560f), ImGuiCond.FirstUseEver);
            bool open = IsOpen;
            if (!ImGuiNET.ImGui.Begin("图集合并", ref open))
            {
                ImGuiNET.ImGui.End();
                if (!open) Close();
                return;
            }
            try
            {
                DrawBody();
            }
            catch (Exception ex)
            {
                // ★ 面板内任何异常都必须在这里收口：否则 BeginDisabled/BeginChild 未配对，
                //   ImGui 会在 EndFrame 抛 C++ 断言 "Missing EndDisabled()"（实测踩过），
                //   用户只看到崩溃框、看不到真正的错误。
                Fail(ex.GetType().Name + "：" + ex.Message);
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) Close();
            }
        }

        private void DrawBody()
        {
            // 模式切换
            int mode = _convertMode ? 1 : 0;
            var modes = new[] { "合并多张纹理", "转换为 .sepa（整图 + 网格）" };
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.Combo("##atlas_mode", ref mode, modes, modes.Length))
                _convertMode = mode == 1;

            ImGuiNET.ImGui.Separator();
            if (_convertMode) DrawConvertMode();
            else DrawMergeMode();

            ImGuiNET.ImGui.Separator();
            DrawResult();

            if (!string.IsNullOrEmpty(_status))
                ImGuiNET.ImGui.TextColored(_statusOk ? OkColor : ErrColor, _status);
        }

        private static readonly System.Numerics.Vector4 OkColor = new(0.6f, 0.9f, 0.6f, 1f);
        private static readonly System.Numerics.Vector4 ErrColor = new(1f, 0.55f, 0.45f, 1f);

        // ==================== 合并模式 ====================

        private void DrawMergeMode()
        {
            var textures = _app.Catalog.Textures;
            ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.92f, 0.92f, 0.92f, 1f), "参与合并的纹理");
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled($"{_selected.Count} / {textures.Count}");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("全选")) foreach (var t in textures) _selected.Add(t.Name);
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("清空")) _selected.Clear();

            ImGuiNET.ImGui.BeginChild("##atlas_tex_list", new NumVec2(0f, 150f), ImGuiChildFlags.Borders);
            const float ThumbSize = 30f;
            foreach (var entry in textures)
            {
                // 缩略图：按需加载 + 缓存（换工程/纹理变了靠 Close() 释放）—— 只认名字选纹理对用户太不友好
                var thumb = EnsureThumb(entry.Name);
                if (thumb != null)
                {
                    var id = EnsureThumbId(entry.Name, thumb);
                    float w = ThumbSize * thumb.Width / Math.Max(1f, thumb.Height);
                    ImGuiNET.ImGui.Image(id, new NumVec2(w, ThumbSize));
                    ImGuiNET.ImGui.SameLine();
                }
                bool on = _selected.Contains(entry.Name);
                if (ImGuiNET.ImGui.Checkbox($"{entry.DisplayName}##{entry.Name}", ref on))
                {
                    if (on) _selected.Add(entry.Name);
                    else _selected.Remove(entry.Name);
                }
            }
            ImGuiNET.ImGui.EndChild();

            ImGuiNET.ImGui.SetNextItemWidth(120f);
            ImGuiNET.ImGui.InputInt("间隔 px", ref _padding);
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.SetNextItemWidth(140f);
            ImGuiNET.ImGui.Combo("最大尺寸", ref _maxSizeIndex, new[] { "1024", "2048", "4096" }, 3);

            ImGuiNET.ImGui.BeginDisabled(_selected.Count < 2);
            if (ImGuiNET.ImGui.Button("合并", new NumVec2(-1f, 0f))) BuildMerged();
            ImGuiNET.ImGui.EndDisabled();
            if (_selected.Count < 2) ImGuiNET.ImGui.TextDisabled("至少选择 2 张纹理");
        }

        private void BuildMerged()
        {
            _status = string.Empty;
            var gd = _app.GraphicsDevice;
            if (gd == null) { Fail("没有图形设备"); return; }
            var rm = _app.GetService<StoneEngine.Core.IResourceManager>();
            if (rm == null) { Fail("资源管理器未启用"); return; }

            var textures = new List<Texture2D>();
            var names = new List<string>();
            foreach (var name in _selected.OrderBy(n => n, StringComparer.Ordinal))
            {
                Texture2D? tex = null;
                try { tex = rm.Load<Texture2D>(name); }
                catch (Exception ex) { Fail($"加载《{name}》失败：{ex.Message}"); return; }
                if (tex == null) { Fail($"《{name}》未加载"); return; }
                textures.Add(tex);
                names.Add(name);
            }

            ReleaseAtlas();
            int max = MaxSizes[Math.Clamp(_maxSizeIndex, 0, MaxSizes.Length - 1)];
            // ★ 键用**资产名**逐个 Add：不能用 CreateFromTexturesByName —— 它按 Texture2D.Name 建键，
            //   而运行时纹理的 Name 可能为空或重复（资源管理器加载同一批图集/图集切片时很常见）
            //   ⇒ Dictionary.Add 抛 ArgumentException，表现为"点合并就崩"。
            _atlas = new Texture2DAtlas<string>(gd, max, max);
            for (int i = 0; i < textures.Count; i++) _atlas.Add(names[i], textures[i]);
            if (!_atlas.Build())
            {
                ReleaseAtlas();
                Fail($"打包失败（超过 {max}px 或纹理过多）");
                return;
            }
            for (int i = 0; i < names.Count; i++) _regions.Add((names[i], _atlas.GetRegion(names[i])));
            RegisterPreview(_atlas.AtlasTexture);
            _statusOk = true;
            _status = $"已合并 {_regions.Count} 张 → {_atlas.AtlasTexture.Width}×{_atlas.AtlasTexture.Height}";
        }

        // ==================== 转换模式（整图 → .sepa）====================

        private void DrawConvertMode()
        {
            var textures = _app.Catalog.Textures;
            if (textures.Count == 0) { ImGuiNET.ImGui.TextDisabled("工程里没有纹理资产"); return; }

            int idx = Math.Max(0, textures.ToList().FindIndex(t => t.Name == _convertAsset));
            var names = textures.Select(t => t.DisplayName).ToArray();
            ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.92f, 0.92f, 0.92f, 1f), "整图纹理");
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.Combo("##atlas_src", ref idx, names, names.Length)) _convertAsset = textures[idx].Name;

            ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.92f, 0.92f, 0.92f, 1f), "网格（单元格尺寸 / 间隔 / 边距）");
            float half = Math.Max(50f, (ImGuiNET.ImGui.GetContentRegionAvail().X - 6f) * 0.5f);
            ImGuiNET.ImGui.SetNextItemWidth(half);
            ImGuiNET.ImGui.InputInt("##cv_w", ref _cellW);
            ImGuiNET.ImGui.SameLine(0f, 6f);
            ImGuiNET.ImGui.SetNextItemWidth(half);
            ImGuiNET.ImGui.InputInt("##cv_h", ref _cellH);
            ImGuiNET.ImGui.SetNextItemWidth(half);
            ImGuiNET.ImGui.InputInt("##cv_sp", ref _spacing);
            ImGuiNET.ImGui.SameLine(0f, 6f);
            ImGuiNET.ImGui.SetNextItemWidth(half);
            ImGuiNET.ImGui.InputInt("##cv_mg", ref _margin);

            ImGuiNET.ImGui.BeginDisabled(string.IsNullOrEmpty(_convertAsset));
            if (ImGuiNET.ImGui.Button("按网格切分并生成图集元数据", new NumVec2(-1f, 0f))) BuildConverted();
            ImGuiNET.ImGui.EndDisabled();
        }

        private void BuildConverted()
        {
            _status = string.Empty;
            var gd = _app.GraphicsDevice;
            if (gd == null) { Fail("没有图形设备"); return; }
            var entry = _app.Catalog.Find(_convertAsset);
            if (entry == null) { Fail("找不到该纹理资产"); return; }
            var rm = _app.GetService<StoneEngine.Core.IResourceManager>();
            Texture2D? tex = null;
            try { tex = rm?.Load<Texture2D>(entry.Name); }
            catch (Exception ex) { Fail($"加载失败：{ex.Message}"); return; }
            if (tex == null) { Fail("纹理未加载"); return; }

            Tilemap.TilemapAssetWriter.ComputeAtlasGrid(tex.Width, tex.Height, _cellW, _cellH,
                _spacing, _margin, out int columns, out int count);
            if (count <= 0) { Fail("按当前网格参数切不出单元格"); return; }

            var regionMap = new List<KeyValuePair<string, Rectangle>>(count);
            for (int i = 0; i < count; i++)
            {
                int col = i % Math.Max(1, columns), row = i / Math.Max(1, columns);
                int x = Math.Max(0, _margin) + col * (_cellW + Math.Max(0, _spacing));
                int y = Math.Max(0, _margin) + row * (_cellH + Math.Max(0, _spacing));
                regionMap.Add(new KeyValuePair<string, Rectangle>($"{entry.Name}_{i}", new Rectangle(x, y, _cellW, _cellH)));
            }

            ReleaseAtlas();
            _atlas = Texture2DAtlas<string>.FromExistingAtlas(gd, tex, regionMap);
            if (_atlas == null) { Fail("包装既有图集失败"); return; }
            _regions.Clear();
            foreach (var kv in regionMap) _regions.Add((kv.Key, _atlas.GetRegion(kv.Key)));
            RegisterPreview(tex);
            _statusOk = true;
            _status = $"已生成 {_regions.Count} 个区域（{columns} 列）";
        }

        // ==================== 预览与导出 ====================

        private void DrawResult()
        {
            if (_atlas == null || _previewTexture == null)
            {
                ImGuiNET.ImGui.TextDisabled("尚未生成图集");
                return;
            }

            var tex = _previewTexture;
            // 预览放大：占满可用宽度（上限 900×420），并允许 1:1 之上继续放大以便看清像素边界
            float avail = Math.Max(200f, ImGuiNET.ImGui.GetContentRegionAvail().X);
            float scale = Math.Min(avail / Math.Max(1, tex.Width), 420f / Math.Max(1, tex.Height));
            scale = Math.Clamp(scale, 0.1f, 4f);
            ImGuiNET.ImGui.TextDisabled($"{tex.Width}×{tex.Height}　显示缩放 {scale:0.##}×　{_regions.Count} 区域");
            ImGuiNET.ImGui.Image(_previewTexId, new NumVec2(tex.Width * scale, tex.Height * scale));
            ImGuiNET.ImGui.BeginChild("##atlas_regions", new NumVec2(0f, 140f), ImGuiChildFlags.Borders);
            foreach (var (name, rect) in _regions)
                ImGuiNET.ImGui.TextDisabled($"{name}  ({rect.X},{rect.Y} {rect.Width}×{rect.Height})");
            ImGuiNET.ImGui.EndChild();

            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            ImGuiNET.ImGui.InputText("##atlas_out", ref _outputName, 128);
            ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.92f, 0.92f, 0.92f, 1f), "导出");
            // .sepa 是引擎推荐格式（元数据 + 纹理资产引用，可被动画/瓦片集复用）：默认主按钮；PNG 保留为备选
            if (ImGuiNET.ImGui.Button("保存为 .sepa（推荐）", new NumVec2(220f, 0f))) ExportSepa();
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("写出 .sepa（图集元数据）+ 同名 .png（像素）");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("另存为 .png", new NumVec2(150f, 0f))) ExportPng();
        }

        private void ExportPng()
        {
            if (_atlas?.AtlasTexture == null) return;
            using var dlg = new System.Windows.Forms.SaveFileDialog
            {
                Title = "导出图集 PNG",
                Filter = "PNG 图集 (*.png)|*.png",
                FileName = Path.GetFileName(_outputName + ".png"),
                InitialDirectory = ContentDirOrDocuments(),
                OverwritePrompt = true,
            };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            try
            {
                using var fs = File.Create(dlg.FileName);
                _atlas.AtlasTexture.SaveAsPng(fs, _atlas.AtlasTexture.Width, _atlas.AtlasTexture.Height);
                _app.RefreshCatalog();
                _statusOk = true;
                _status = $"已导出：{dlg.FileName}";
            }
            catch (Exception ex) { Fail($"导出失败：{ex.Message}"); }
        }

        private void ExportSepa()
        {
            if (_atlas?.AtlasTexture == null) return;
            string? content = _app.Project?.ContentDir;
            if (string.IsNullOrEmpty(content)) { Fail("未打开工程（没有 Content 目录）"); return; }
            string baseName = Path.GetFileName(string.IsNullOrWhiteSpace(_outputName) ? "atlas" : _outputName);
            using var dlg = new System.Windows.Forms.SaveFileDialog
            {
                Title = "导出图集元数据 .sepa",
                Filter = "Stone 图集 (*.sepa)|*.sepa",
                FileName = baseName + ".sepa",
                InitialDirectory = content,
                OverwritePrompt = true,
            };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

            try
            {
                // ① 先落 PNG（.sepa 只存元数据 + 纹理资产名，像素仍在 PNG 里）
                if (_app.IsPlaying)
                {
                    _app.ShowToast("运行时预览：图集合并导出已忽略（F6 结束后重试）", 3f);
                    return;
                }
                string pngPath = Path.ChangeExtension(dlg.FileName, ".png");
                using (var fs = File.Create(pngPath))
                    _atlas.AtlasTexture.SaveAsPng(fs, _atlas.AtlasTexture.Width, _atlas.AtlasTexture.Height);

                // ② 再写 .sepa：纹理资产名 = 相对 ContentDir、去扩展名、正斜杠（与 .anim 资源名约定同源）
                var sepa = new SepaAtlas
                {
                    TextureAsset = Path.ChangeExtension(Path.GetRelativePath(content!, pngPath), null)
                        .Replace('\\', '/'),
                    TextureSize = new Point(_atlas.AtlasTexture.Width, _atlas.AtlasTexture.Height),
                };
                foreach (var (name, rect) in _regions)
                    sepa.Regions.Add(new SepaAtlasRegion { Name = name, Source = rect });
                File.WriteAllText(dlg.FileName, sepa.ToJson());

                _app.RefreshCatalog();
                _statusOk = true;
                _status = $"已导出：{dlg.FileName}（{sepa.Regions.Count} 区域）+ {Path.GetFileName(pngPath)}";
            }
            catch (Exception ex) { Fail($"导出失败：{ex.Message}"); }
        }

        private string ContentDirOrDocuments()
        {
            string? dir = _app.Project?.ContentDir;
            return string.IsNullOrEmpty(dir) || !Directory.Exists(dir)
                ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : dir;
        }

        private readonly Dictionary<string, Texture2D?> _thumbCache = new(StringComparer.Ordinal);
        private readonly Dictionary<string, nint> _thumbIds = new(StringComparer.Ordinal);

        /// <summary>按需加载某纹理资产的缩略图（加载失败缓存 null，不反复重试刷日志）。</summary>
        private Texture2D? EnsureThumb(string assetName)
        {
            if (_thumbCache.TryGetValue(assetName, out var cached)) return cached;
            Texture2D? tex = null;
            try { tex = _app.GetService<StoneEngine.Core.IResourceManager>()?.Load<Texture2D>(assetName); }
            catch { tex = null; }
            _thumbCache[assetName] = tex;
            return tex;
        }

        /// <summary>缩略图的 ImGui 句柄（每次绘制都注册会泄漏句柄，故缓存）。</summary>
        private nint EnsureThumbId(string assetName, Texture2D tex)
        {
            if (_thumbIds.TryGetValue(assetName, out var id)) return id;
            id = _app.ImGui?.RegisterTexture(tex) ?? 0;
            _thumbIds[assetName] = id;
            return id;
        }

        /// <summary>释放全部缩略图句柄（关闭面板时；纹理归资源管理器所有，不 Dispose）。</summary>
        private void ReleaseThumbs()
        {
            foreach (var id in _thumbIds.Values) if (id != 0) _app.ImGui?.UnregisterTexture(id);
            _thumbIds.Clear();
            _thumbCache.Clear();
        }
        private void RegisterPreview(Texture2D tex)
        {
            if (_previewTexId != 0) { _app.ImGui?.UnregisterTexture(_previewTexId); _previewTexId = 0; }
            _previewTexture = tex;
            _previewTexId = _app.ImGui?.RegisterTexture(tex) ?? 0;
        }

        private void ReleaseAtlas()
        {
            _atlas?.Dispose();
            _atlas = null;
            _regions.Clear();
        }

        private void Fail(string message)
        {
            _statusOk = false;
            _status = message;
        }
    }
}
