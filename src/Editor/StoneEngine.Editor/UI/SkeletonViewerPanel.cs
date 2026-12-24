using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using ImGuiNET;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Skeletal;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.UI
{
    // ★ 显式别名必须放在 namespace 声明内：外层 StoneEngine.ImGui 命名空间会遮蔽 ImGuiNET.ImGui 类型。
    using ImGui = ImGuiNET.ImGui;

    /// <summary>
    /// <b>骨骼预览面板（P4，只读）</b>：内容面板双击/右键、检查器资源下拉「预览」或「资产 → 骨骼预览…」打开。
    /// <para>
    /// 纯状态层 <see cref="SkeletonViewerState"/>（可在 ConsoleVerify 无头驱动）；本类只负责 ImGui 绘制：
    /// 动画列表 / 皮肤 / 插槽表 / 时间轴拖动 / 播放暂停 / 单步 / 速度 / 循环 / 事件标记与日志 / 调试叠加开关。
    /// <b>只读</b>：不保存关键帧、不写回任何资产；预览支持**贴图**（默认开；可关）与骨骼/插槽/包围盒调试线框。
    /// </para>
    /// </summary>
    public sealed class SkeletonViewerPanel
    {
        private readonly EditorApp _app;
        private bool _open;
        private string? _uri;
        private string? _loadedUri;
        private SkeletonViewerState? _state;
        private string? _error;
        private List<string> _warnings = new();
        private bool _reloadRequested;
        private SkeletonAtlas? _atlas;
        private Texture2D?[] _pageTextures = Array.Empty<Texture2D?>();
        private nint[] _pageTextureIds = Array.Empty<nint>();
        private string? _textureError;
        private float _previewZoom = 1f;
        private Vector2 _previewPan = Vector2.Zero;
        private bool _previewPanning;
        private bool _showDetails;
        private string _fingerprint = string.Empty;
        private string _resolvedAtlasPath = string.Empty;
        private readonly List<string> _pagePaths = new();
        private bool _preserveSessionOnNextLoad;

        private sealed record ViewerSession(string? Animation, double Time, bool Playing, float Speed, bool Loop, int BoneIndex, int SlotIndex);

        public SkeletonViewerPanel(EditorApp app) { _app = app; }

        /// <summary>窗口是否打开（EditorUi 据此回收实例）。</summary>
        public bool IsOpen => _open;
        /// <summary>当前预览的资产绝对路径。</summary>
        public string? Uri => _uri;
        /// <summary>纯状态层（无头测试/自检读取；加载失败时为 null）。</summary>
        public SkeletonViewerState? State => _state;
        /// <summary>加载错误（成功为 null）。</summary>
        public string? LoadError => _error;

        /// <summary>打开（或切换到）指定骨骼资产（.skel / .skelb）。</summary>
        public void Open(string uri)
        {
            ReleaseTextures();
            _previewZoom = 1f;
            _previewPan = Vector2.Zero;
            _previewPanning = false;
            _uri = uri;
            _open = true;
            _loadedUri = null;
            _state = null;
            _error = null;
            _warnings = new List<string>();
            _fingerprint = string.Empty;
            _resolvedAtlasPath = string.Empty;
            _pagePaths.Clear();
            _preserveSessionOnNextLoad = false;
        }

        /// <summary>重复打开同一文件：置顶激活。</summary>
        public void Activate() => _open = true;

        public void RequestClose() => _open = false;

        /// <summary>面板关闭（EditorUi 回收）时释放预览贴图；无 GPU 句柄也可安全调用。</summary>
        public void Dispose()
        {
            ReleaseTextures();
            _open = false;
        }

        /// <summary>手动重新读盘（下一帧 Draw 生效；保留当前动画/时间/播放状态）。</summary>
        public void Reload() { _loadedUri = null; _error = null; _preserveSessionOnNextLoad = true; }

        /// <summary>无头自检用：立刻加载（不依赖 ImGui 帧）。返回是否成功。</summary>
        public bool EnsureLoaded()
        {
            if (string.IsNullOrEmpty(_uri)) { _error = "骨骼资产路径为空。"; return false; }
            if (_state != null && _loadedUri == _uri) return true;
            Load();
            return _state != null;
        }

        private void Load(bool preserveSession = false)
        {
            ViewerSession? session = preserveSession && _state != null ? CaptureSession() : null;
            _loadedUri = _uri;
            _state = null;
            _error = null;
            _warnings = new List<string>();
            if (!preserveSession)
            {
                _previewZoom = 1f;
                _previewPan = Vector2.Zero;
            }
            _previewPanning = false;
            ReleaseTextures();
            _resolvedAtlasPath = string.Empty;
            _pagePaths.Clear();
            if (string.IsNullOrEmpty(_uri)) { _error = "骨骼资产路径为空。"; return; }
            SkeletonViewerLoadResult r = SkeletonViewerLoader.LoadFromFile(_uri);
            _warnings = r.Warnings;
            if (!r.Ok || r.Data == null) { _error = r.Error ?? "骨骼资产加载失败。"; _fingerprint = ComputeFingerprint(); return; }
            // 2026-12-22 修复：先解析 atlas，再把 SkeletonAtlas 传给预览 Skeleton（RegionAttachment 裁剪几何需要图集信息；
            // 否则裁剪 region 用原图整尺寸绘制，手臂等贴图在预览里被拉大；实际场景带 atlas 所以正常）。
            SkeletonAtlas? geometryAtlas = null;
            try
            {
                string preAtlasPath = _app.Catalog.Find(r.Data.AtlasName, AssetCatalog.AssetKind.SkeletonAtlas)?.Uri
                    ?? SkeletonViewerGeometry.FindAtlasPath(_uri!, r.Data.AtlasName) ?? string.Empty;
                if (preAtlasPath.Length > 0 && File.Exists(preAtlasPath)) geometryAtlas = SkeletonAtlasParser.ParseFile(preAtlasPath);
            }
            catch { geometryAtlas = null; } // 图集错误由 LoadTexturePreview 统一显示；不影响无贴图线框预览
            try { _state = new SkeletonViewerState(r.Data, _uri!, _warnings, geometryAtlas); }
            catch (Exception ex) { _error = $"预览初始化失败：{ex.GetType().Name}: {ex.Message}"; _state = null; }
            if (_state != null)
            {
                LoadTexturePreview();
                RestoreSession(session);
            }
            _fingerprint = ComputeFingerprint();
        }

        private ViewerSession? CaptureSession()
        {
            if (_state == null) return null;
            return new ViewerSession(_state.CurrentAnimation, _state.Time, _state.IsPlaying, _state.Speed, _state.Loop,
                _state.SelectedBoneIndex, _state.SelectedSlotIndex);
        }

        private void RestoreSession(ViewerSession? snap)
        {
            if (snap == null || _state == null) return;
            if (!string.IsNullOrEmpty(snap.Animation))
            {
                bool exists = false;
                for (int i = 0; i < _state.Animations.Count; i++) if (string.Equals(_state.Animations[i], snap.Animation, StringComparison.Ordinal)) { exists = true; break; }
                if (exists)
                {
                    _state.SelectAnimation(snap.Animation!);
                    _state.Loop = snap.Loop;
                    _state.Speed = snap.Speed;
                    _state.Seek(snap.Time);
                    if (snap.Playing) _state.Play(); else _state.Pause();
                }
            }
            if (snap.BoneIndex >= 0 && snap.BoneIndex < _state.Skeleton.Bones.Count) _state.SelectedBoneIndex = snap.BoneIndex;
            if (snap.SlotIndex >= 0 && snap.SlotIndex < _state.Skeleton.Slots.Count) _state.SelectedSlotIndex = snap.SlotIndex;
        }

        private string ComputeFingerprint()
        {
            var sb = new StringBuilder();
            AppendFileFingerprint(sb, _uri);
            AppendFileFingerprint(sb, _resolvedAtlasPath);
            for (int i = 0; i < _pagePaths.Count; i++) AppendFileFingerprint(sb, _pagePaths[i]);
            return sb.ToString();
        }

        private static void AppendFileFingerprint(StringBuilder sb, string? path)
        {
            if (string.IsNullOrEmpty(path)) { sb.Append("|empty\n"); return; }
            try
            {
                var fi = new FileInfo(path);
                if (fi.Exists) sb.Append(fi.Length).Append('@').Append(fi.LastWriteTimeUtc.Ticks);
                else sb.Append("missing");
            }
            catch { sb.Append("error"); }
            sb.Append('\n');
        }

        private bool IsSourceStillPresent()
        {
            // 2026-12-22：只看源文件是否还在（删除/移走 → 立即关闭预览）；不强制要求它仍登记在目录里，
            // 避免 --skeleton-viewer 直接按路径打开未登记文件时被误关。
            try { return !string.IsNullOrEmpty(_uri) && File.Exists(_uri); }
            catch { return false; }
        }

        // ==================== 贴图预览（只读、GPU 资源可选） ====================

        private void LoadTexturePreview()
        {
            ReleaseTextures();
            _resolvedAtlasPath = string.Empty;
            _pagePaths.Clear();
            if (_state == null) return;
            if (_app.GraphicsDevice == null || _app.ImGui == null) { _textureError = "图形设备/ImGui 尚未就绪"; return; }
            try
            {
                string atlasPath = _app.Catalog.Find(_state.Data.AtlasName, AssetCatalog.AssetKind.SkeletonAtlas)?.Uri
                    ?? SkeletonViewerGeometry.FindAtlasPath(_state.SourcePath, _state.Data.AtlasName) ?? string.Empty;
                _resolvedAtlasPath = atlasPath;
                if (atlasPath.Length == 0 || !File.Exists(atlasPath)) { _textureError = "找不到图集：" + _state.Data.AtlasName; return; }
                SkeletonAtlas atlas = SkeletonAtlasParser.ParseFile(atlasPath);
                _atlas = atlas;
                _pageTextures = new Texture2D?[atlas.Pages.Count];
                _pageTextureIds = new nint[atlas.Pages.Count];
                for (int i = 0; i < atlas.Pages.Count; i++)
                {
                    AtlasPage page = atlas.Pages[i];
                    string? texPath = _app.Catalog.Find(page.Name, AssetCatalog.AssetKind.Texture)?.Uri
                        ?? SkeletonViewerGeometry.FindPageTexturePath(atlasPath, page.Name);
                    _pagePaths.Add(texPath ?? string.Empty);
                    if (string.IsNullOrEmpty(texPath) || !File.Exists(texPath)) { _textureError = "找不到页贴图：" + page.Name; continue; }
                    using FileStream fs = File.OpenRead(texPath);
                    Texture2D tex = Texture2D.FromStream(_app.GraphicsDevice, fs);
                    SkeletalTexturePma.UnpremultiplyIfPma(tex, page.Pma);
                    _pageTextures[i] = tex;
                    _pageTextureIds[i] = _app.ImGui.RegisterTexture(tex);
                }
            }
            catch (Exception ex)
            {
                _textureError = "贴图加载失败：" + ex.Message;
                ReleasePageTextures();
            }
        }

        private void ReleasePageTextures()
        {
            for (int i = 0; i < _pageTextureIds.Length; i++)
                if (_pageTextureIds[i] != 0) _app.ImGui?.UnregisterTexture(_pageTextureIds[i]);
            for (int i = 0; i < _pageTextures.Length; i++) _pageTextures[i]?.Dispose();
            _pageTextures = Array.Empty<Texture2D?>();
            _pageTextureIds = Array.Empty<nint>();
            _atlas = null;
        }

        private void ReleaseTextures()
        {
            ReleasePageTextures();
            _textureError = null;
        }

        private static uint ToAbgr(Microsoft.Xna.Framework.Color c)
            => (uint)((c.A << 24) | (c.B << 16) | (c.G << 8) | c.R);
        public void Draw()
        {
            if (!_open) return;
            if (_app.ImGui == null) return;
            if (string.IsNullOrEmpty(_uri)) return;
            string fileName = Path.GetFileName(_uri);
            ImGui.SetNextWindowSize(new Vector2(1320, 720), ImGuiCond.FirstUseEver);
            bool open = true;
            if (!ImGui.Begin($"骨骼预览（只读） - {fileName}###skel_viewer_{_uri}", ref open, ImGuiWindowFlags.NoScrollbar))
            {
                ImGui.End();
                if (!open) _open = false;
                return;
            }
            try
            {
                if (_loadedUri != _uri || _reloadRequested)
                {
                    bool preserve = _preserveSessionOnNextLoad;
                    _preserveSessionOnNextLoad = false;
                    _reloadRequested = false;
                    Load(preserve);
                }
                if (_state != null && !string.IsNullOrEmpty(_uri))
                {
                    if (!IsSourceStillPresent())
                    {
                        _app.ShowToast($"骨骼资源已移除，已关闭预览：{Path.GetFileName(_uri)}", 3f);
                        Console.WriteLine("[骨骼预览] 源文件已移除，关闭预览：" + Path.GetFileName(_uri));
                        _open = false;
                        return;
                    }
                    string liveFp = ComputeFingerprint();
                    if (!string.Equals(liveFp, _fingerprint, StringComparison.Ordinal))
                    {
                        StoneEngine.Core.DebugLog.Info("[骨骼预览] 检测到资源文件变化，自动重载（保留动画/时间/播放状态）：" + Path.GetFileName(_uri));
                        Console.WriteLine("[骨骼预览] 自动重载（资源文件已修改）：" + Path.GetFileName(_uri));
                        _app.RefreshCatalog();
                        Load(preserveSession: true);
                    }
                }
                if (_state == null)
                {
                    ImGui.TextColored(new Vector4(1f, 0.45f, 0.45f, 1f), _error ?? "加载失败");
                    if (ImGui.Button("重试")) Reload();
                    return;
                }
                // 预览播放：每帧推进独立预览副本（只读；旧版面板从未调用 Advance ⇒ 时间永远停在 0）。
                if (_state.IsPlaying && !_state.IsAtEnd)
                {
                    float dt = ImGui.GetIO().DeltaTime;
                    if (float.IsFinite(dt) && dt > 0f) _state.Advance(Math.Min(dt, 0.1f));
                }
                DrawToolbar();
                ImGui.Separator();
                DrawBody();
            }
            finally
            {
                ImGui.End();
                if (!open) _open = false;
            }
        }

        private void DrawToolbar()
        {
            SkeletonViewerState s = _state!;
            if (ImGui.Button(s.IsPlaying ? "暂停" : "播放")) { if (s.IsPlaying) s.Pause(); else s.Play(); }
            ImGui.SameLine();
            if (ImGui.Button("重播")) s.Replay();
            ImGui.SameLine();
            if (ImGui.Button("上一帧")) s.StepFrames(-1);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("上一帧（30fps）");
            ImGui.SameLine();
            if (ImGui.Button("下一帧")) s.StepFrames(1);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("下一帧（30fps）");
            ImGui.SameLine();
            bool loop = s.Loop;
            if (ImGui.Checkbox("循环", ref loop)) s.Loop = loop;
            ImGui.SameLine();
            float speed = s.Speed;
            ImGui.SetNextItemWidth(88f);
            if (ImGui.SliderFloat("##skv_speed", ref speed, 0f, 4f, "%.2fx")) s.Speed = speed;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("播放速度");
            ImGui.SameLine();
            if (ImGui.Button("重载")) Reload();

            // 简洁界面：所有线框叠加默认关闭，统一收进「叠加层」菜单，按需打开。
            ImGui.SameLine();
            if (ImGui.Button("叠加层")) ImGui.OpenPopup("##skv_overlay_popup");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("按需打开骨骼 / 插槽 / 骨名 / 包围盒 / 事件刻度");
            if (ImGui.BeginPopup("##skv_overlay_popup"))
            {
                bool texture = s.ShowTexture; if (ImGui.Checkbox("贴图", ref texture)) s.ShowTexture = texture;
                bool bones = s.ShowBones; if (ImGui.Checkbox("骨骼", ref bones)) s.ShowBones = bones;
                bool slots = s.ShowSlots; if (ImGui.Checkbox("插槽点", ref slots)) s.ShowSlots = slots;
                bool names = s.ShowBoneNames; if (ImGui.Checkbox("骨名/槽名", ref names)) s.ShowBoneNames = names;
                bool bounds = s.ShowBounds; if (ImGui.Checkbox("包围盒", ref bounds)) s.ShowBounds = bounds;
                bool marks = s.ShowEventMarkers; if (ImGui.Checkbox("事件刻度", ref marks)) s.ShowEventMarkers = marks;
                ImGui.Separator();
                ImGui.TextDisabled("默认只显示贴图；按需打开叠加层。");
                ImGui.EndPopup();
            }

            ImGui.SameLine();
            bool showDetails = _showDetails;
            if (ImGui.Checkbox("详情", ref showDetails)) _showDetails = showDetails;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("右侧：骨骼树 / 动画 / 约束 / 概览");
            ImGui.SameLine();
            if (ImGui.Button("新建状态机…"))
            {
                if (!string.IsNullOrEmpty(_uri)) _app.CreateSkeletalStateMachineFromSkeleton(_uri!);
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("据此骨骼新建骨骼状态机（只读预览，不修改当前资产）");
            ImGui.SameLine();
            ImGui.TextDisabled("只读预览");
        }

        private void DrawBody()
        {
            SkeletonViewerState s = _state!;
            float availY = MathF.Max(80f, ImGui.GetContentRegionAvail().Y);
            float totalW = ImGui.GetContentRegionAvail().X;
            float spacing = ImGui.GetStyle().ItemSpacing.X;
            float leftW = MathF.Min(240f, MathF.Max(190f, totalW * 0.17f));
            float rightW = _showDetails ? MathF.Min(350f, MathF.Max(280f, totalW * 0.25f)) : 0f;
            float midW = MathF.Max(240f, totalW - leftW - rightW - spacing * (_showDetails ? 2f : 1f));
            ImGui.BeginChild("##skv_left", new Vector2(leftW, availY), ImGuiChildFlags.Borders);
            DrawLeftPane(s);
            ImGui.EndChild();
            ImGui.SameLine();
            ImGui.BeginChild("##skv_mid", new Vector2(midW, availY), ImGuiChildFlags.None);
            DrawTimeline(s);
            DrawPreview(s);
            ImGui.EndChild();
            if (_showDetails)
            {
                ImGui.SameLine();
                ImGui.BeginChild("##skv_right", new Vector2(rightW, availY), ImGuiChildFlags.Borders);
                DrawDetailPane(s);
                ImGui.EndChild();
            }
        }

        private void DrawLeftPane(SkeletonViewerState s)
        {
            ImGui.TextUnformatted(s.Data.Name);
            ImGui.TextDisabled(s.BoneCountText);
            ImGui.Spacing();
            ImGui.TextUnformatted("动画");
            ImGui.SameLine();
            ImGui.TextDisabled($"{s.Animations.Count} 个");
            if (s.Animations.Count == 0) ImGui.TextDisabled("（无动画）");
            float listH = MathF.Min(300f, MathF.Max(110f, ImGui.GetContentRegionAvail().Y * 0.42f));
            ImGui.BeginChild("##skv_anim_list", new Vector2(0f, listH), ImGuiChildFlags.Borders);
            for (int i = 0; i < s.Animations.Count; i++)
            {
                string name = s.Animations[i];
                AnimationData? anim = s.Data.GetAnimation(name);
                string label = $"{name}   {anim?.Duration ?? 0d:0.###}s##skv_anim_{i}";
                if (ImGui.Selectable(label, string.Equals(s.CurrentAnimation, name, StringComparison.Ordinal)))
                    s.SelectAnimation(name);
            }
            ImGui.EndChild();

            if (s.Skins.Count > 0)
            {
                ImGui.Spacing();
                ImGui.TextDisabled("皮肤");
                int skinIdx = Math.Max(0, s.Skins.ToList().IndexOf(s.SkinName));
                string[] skinLabels = s.Skins.ToArray();
                ImGui.SetNextItemWidth(-1f);
                if (ImGui.Combo("##skv_skin", ref skinIdx, skinLabels, skinLabels.Length) && skinIdx >= 0 && skinIdx < skinLabels.Length)
                    s.SelectSkin(skinLabels[skinIdx]);
            }

            // 94 个插槽默认折叠，避免长列表占满侧栏；需要时展开查看当前附件。
            ImGui.Spacing();
            if (ImGui.CollapsingHeader($"插槽（{s.Data.Slots.Count}）##skv_slots"))
            {
                IReadOnlyList<SkeletonViewerSlotInfo> slots = s.GetSlots();
                float slotH = MathF.Max(120f, MathF.Min(260f, ImGui.GetContentRegionAvail().Y - 4f));
                ImGui.BeginChild("##skv_slot_list", new Vector2(0f, slotH), ImGuiChildFlags.Borders);
                for (int i = 0; i < slots.Count; i++)
                {
                    SkeletonViewerSlotInfo slot = slots[i];
                    string att = slot.AttachmentName.Length == 0 ? "（无）" : $"{slot.AttachmentName} [{slot.AttachmentKind}]";
                    string label = $"{slot.Name} ← {att}##skv_slot_{i}";
                    if (ImGui.Selectable(label, s.SelectedSlotIndex == i))
                    {
                        s.SelectedSlotIndex = s.SelectedSlotIndex == i ? -1 : i;
                        if (s.SelectedSlotIndex == i) s.SelectedBoneIndex = s.Data.FindBoneIndex(slot.BoneName);
                    }
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"骨：{slot.BoneName}\n颜色：#{slot.ColorHex}  暗色：#{slot.DarkColorHex}  混合：{slot.Blend}");
                }
                ImGui.EndChild();
            }
        }

        private void DrawTimeline(SkeletonViewerState s)
        {
            double dur = s.Duration;
            float max = (float)Math.Max(dur, 0.001d);
            float t = (float)Math.Clamp(s.Time, 0d, max);
            ImGui.SetNextItemWidth(-1f);
            if (ImGui.SliderFloat("##skv_time", ref t, 0f, max, "%.3fs")) s.Seek(t);
            string animName = s.CurrentAnimation ?? "（无动画）";
            string playState = s.IsPlaying ? "播放中" : (s.IsAtEnd ? "已播完" : "已暂停");
            ImGui.TextDisabled($"{animName}   {s.Time:0.000} / {dur:0.000} s   {s.NormalizedTime * 100f:0.#}%   {playState}");
            // 事件信息默认收起；只有显式开启「事件刻度」叠加时才显示标记列表。
            if (s.ShowEventMarkers)
            {
                if (s.EventMarkers.Count == 0) ImGui.TextDisabled("事件标记：无");
                else
                {
                    var parts = new List<string>(s.EventMarkers.Count);
                    for (int i = 0; i < s.EventMarkers.Count; i++) parts.Add($"{s.EventMarkers[i].Name}@{s.EventMarkers[i].Time:0.###}s");
                    ImGui.TextWrapped("事件标记：" + string.Join("  ", parts));
                }
            }
            if (s.EventLog.Count > 0)
            {
                SkeletonViewerEventLogEntry last = s.EventLog[^1];
                ImGui.TextDisabled($"最近事件：{last.Name}@{last.Time:0.###}s（共 {s.EventLog.Count} 条）");
            }
            ImGui.Spacing();
        }

        // ==================== 右侧详情（只读）：骨骼树 / 动画轨道 / 约束 / 概览 ====================

        private void DrawDetailPane(SkeletonViewerState s)
        {
            if (!ImGui.BeginTabBar("##skv_detail_tabs")) return;
            if (ImGui.BeginTabItem("骨骼"))
            {
                DrawBoneDetails(s);
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("动画"))
            {
                DrawAnimationDetails(s);
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("约束"))
            {
                DrawConstraintDetails(s);
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("概览"))
            {
                DrawOverview(s);
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }

        private static void DrawBoneDetails(SkeletonViewerState s)
        {
            IReadOnlyList<SkeletonViewerBoneInfo> bones = s.GetBones();
            if (bones.Count == 0) { ImGui.TextDisabled("（无骨骼）"); return; }
            ImGui.TextUnformatted($"骨骼树（{bones.Count} 骨；点击选中，只读）");
            ImGui.BeginChild("##skv_bone_tree", new Vector2(0f, 218f), ImGuiChildFlags.Borders);
            for (int i = 0; i < bones.Count; i++)
                if (bones[i].IsRoot) DrawBoneTreeNode(s, bones, i);
            ImGui.EndChild();
            ImGui.Separator();
            int idx = s.SelectedBoneIndex;
            if (idx < 0 || idx >= bones.Count)
            {
                ImGui.TextDisabled("在骨骼树中选择一根骨骼查看只读详情。");
                return;
            }
            SkeletonViewerBoneInfo b = bones[idx];
            ImGui.TextUnformatted(b.Name);
            ImGui.SameLine();
            ImGui.TextDisabled($"#{b.Index}  ·  深度 {b.Depth}  ·  子骨 {b.ChildCount}");
            ImGui.TextDisabled(b.IsRoot ? "根骨" : $"父骨：{b.ParentName}  (#{b.ParentIndex})");
            ImGui.TextDisabled($"长度 {b.Length:0.###}  ·  继承 {b.Inherit}");
            ImGui.Separator();
            ImGui.TextUnformatted("局部变换（当前姿态）");
            ImGui.TextDisabled($"X {b.X:0.###}    Y {b.Y:0.###}");
            ImGui.TextDisabled($"旋转 {b.RotationDeg:0.###}°   斜切 X {b.ShearXDeg:0.###}° / Y {b.ShearYDeg:0.###}°");
            ImGui.TextDisabled($"缩放 X {b.ScaleX:0.###}    Y {b.ScaleY:0.###}");
            ImGui.Separator();
            ImGui.TextUnformatted("世界空间（当前姿态）");
            ImGui.TextDisabled($"位置 ({b.WorldX:0.###}, {b.WorldY:0.###})   旋转 {b.WorldRotationDeg:0.###}°");
            ImGui.TextDisabled($"骨尖 ({b.TipWorldX:0.###}, {b.TipWorldY:0.###})");
            ImGui.TextDisabled("只读：来自预览副本的当前帧姿态，不写回资产。");
        }

        private static void DrawBoneTreeNode(SkeletonViewerState s, IReadOnlyList<SkeletonViewerBoneInfo> bones, int index)
        {
            SkeletonViewerBoneInfo b = bones[index];
            bool leaf = b.ChildCount == 0;
            ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.DefaultOpen;
            if (leaf) flags |= ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.NoTreePushOnOpen;
            if (s.SelectedBoneIndex == index) flags |= ImGuiTreeNodeFlags.Selected;
            bool open = ImGui.TreeNodeEx($"{b.Name}##skvb_{index}", flags);
            if (ImGui.IsItemClicked()) s.SelectedBoneIndex = index;
            if (leaf) return;
            if (open)
            {
                for (int i = 0; i < bones.Count; i++)
                    if (bones[i].ParentIndex == index) DrawBoneTreeNode(s, bones, i);
                ImGui.TreePop();
            }
        }

        private static void DrawAnimationDetails(SkeletonViewerState s)
        {
            SkeletonViewerAnimationDetail? d = s.GetAnimationDetail();
            if (d == null) { ImGui.TextDisabled("（当前无动画）"); return; }
            ImGui.TextUnformatted($"当前动画：{d.Name}");
            ImGui.TextDisabled($"时长 {d.Duration:0.###}s  ·  关键帧 {d.KeyframeCount}  ·  时间轴 {d.TimelineCount}  ·  事件 {d.EventCount}");
            ImGui.TextDisabled($"骨骼 {d.BoneTimelineCount} / 附件 {d.AttachmentTimelineCount} / 槽颜色 {d.SlotColorTimelineCount} / 继承 {d.InheritTimelineCount}");
            ImGui.TextDisabled($"deform {d.DeformTimelineCount} / 绘制顺序 {d.DrawOrderTimelineCount} / 约束 {d.ConstraintTimelineCount}");
            if (d.Events.Count > 0)
            {
                ImGui.TextUnformatted("事件标记");
                for (int i = 0; i < d.Events.Count; i++)
                    ImGui.TextDisabled($"  {d.Events[i].Name} @ {d.Events[i].Time:0.###}s");
            }
            ImGui.Separator();
            ImGui.TextUnformatted($"时间轴明细（{d.Timelines.Count}）");
            ImGui.BeginChild("##skv_timeline_list", new Vector2(0f, 0f), ImGuiChildFlags.None);
            for (int i = 0; i < d.Timelines.Count; i++)
            {
                SkeletonViewerTimelineInfo t = d.Timelines[i];
                string target = t.Target.Length > 0 ? "  " + t.Target : string.Empty;
                ImGui.TextDisabled($"{i + 1:000}  [{t.Kind}]{target}  ({t.KeyframeCount} keys)");
            }
            if (d.Timelines.Count == 0) ImGui.TextDisabled("（无骨骼/插槽时间轴；可能只有事件）");
            ImGui.EndChild();
        }

        private static void DrawConstraintDetails(SkeletonViewerState s)
        {
            IReadOnlyList<SkeletonViewerConstraintInfo> list = s.GetConstraints();
            if (list.Count == 0) { ImGui.TextDisabled("（本骨骼无约束）"); return; }
            ImGui.TextUnformatted($"约束（{list.Count}；文件顺序）");
            ImGui.BeginChild("##skv_constraint_list", new Vector2(0f, 0f), ImGuiChildFlags.None);
            for (int i = 0; i < list.Count; i++)
            {
                SkeletonViewerConstraintInfo c = list[i];
                ImGui.TextUnformatted($"{c.Name}  ·  {c.Type}  ·  order {c.Order} / #{c.DataIndex}");
                ImGui.TextWrapped("  " + c.Summary);
                ImGui.Separator();
            }
            ImGui.EndChild();
        }

        private static void DrawOverview(SkeletonViewerState s)
        {
            SkeletonData d = s.Data;
            ImGui.TextUnformatted(d.Name);
            ImGui.TextDisabled($"图集：{(d.AtlasName.Length > 0 ? d.AtlasName : "（无）")}");
            ImGui.TextDisabled($"AABB：x {d.X:0.##}, y {d.Y:0.##}, {d.Width:0.##} × {d.Height:0.##}  ·  fps {d.Fps:0.##}");
            ImGui.TextDisabled($"hash：{(string.IsNullOrEmpty(d.Hash) ? "（无）" : d.Hash)}");
            ImGui.Separator();
            ImGui.TextDisabled($"骨 {d.Bones.Count} / 槽 {d.Slots.Count} / 皮肤 {d.Skins.Count} / 动画 {d.AnimationList.Count} / 事件 {d.Events.Count} / 约束 {d.Constraints.Count}");
            ImGui.TextDisabled($"皮肤：{string.Join(", ", s.Skins)}");
            if (d.Events.Count > 0)
            {
                var names = new List<string>(d.Events.Count);
                for (int i = 0; i < d.Events.Count; i++) names.Add(d.Events[i].Name);
                ImGui.TextWrapped("事件定义：" + string.Join(", ", names));
            }
            ImGui.Separator();
            ImGui.TextUnformatted($"图集区域（{d.RequiredAtlasRegions.Count}）");
            ImGui.BeginChild("##skv_regions", new Vector2(0f, 0f), ImGuiChildFlags.None);
            for (int i = 0; i < d.RequiredAtlasRegions.Count; i++) ImGui.TextDisabled("  " + d.RequiredAtlasRegions[i]);
            ImGui.EndChild();
        }
        private void DrawPreview(SkeletonViewerState s)
        {
            Vector2 avail = ImGui.GetContentRegionAvail();
            if (avail.Y < 40f || avail.X < 40f) return;
            Vector2 min = ImGui.GetCursorScreenPos();
            Vector2 size = new(MathF.Max(40f, avail.X), MathF.Max(40f, avail.Y));
            ImGui.InvisibleButton("##skv_canvas", size);
            bool hovered = ImGui.IsItemHovered();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(min, min + size, 0xFF1E222Au);
            dl.AddRect(min, min + size, 0xFF3A4250u);

            SkeletonViewerBounds b = s.GetBounds();
            double bw = Math.Max(1e-6d, b.Width), bh = Math.Max(1e-6d, b.Height);
            double pad = 30d;
            double baseSc = Math.Min((size.X - 2d * pad) / bw, (size.Y - 2d * pad) / bh);
            if (!double.IsFinite(baseSc) || baseSc <= 1e-6d) baseSc = 1d;
            float baseCx = min.X + size.X * 0.5f, baseCy = min.Y + size.Y * 0.5f;
            double midX = (b.MinX + b.MaxX) * 0.5d, midY = (b.MinY + b.MaxY) * 0.5d;

            // ---- 预览视图交互：滚轮缩放（以鼠标位置为中心）；中键/右键拖动平移；左键双击重置（只改预览视图，不改资产）。----
            ImGuiIOPtr io = ImGui.GetIO();
            Vector2 mouse = io.MousePos;
            bool inside = mouse.X >= min.X && mouse.X <= min.X + size.X && mouse.Y >= min.Y && mouse.Y <= min.Y + size.Y;
            if (hovered && MathF.Abs(io.MouseWheel) > 1e-5f)
            {
                float oldZoom = _previewZoom;
                float newZoom = Math.Clamp(oldZoom * MathF.Pow(1.15f, io.MouseWheel), 0.1f, 16f);
                if (MathF.Abs(newZoom - oldZoom) > 1e-6f)
                {
                    double wx = midX + (mouse.X - (baseCx + _previewPan.X)) / (baseSc * oldZoom);
                    double wy = midY + (mouse.Y - (baseCy + _previewPan.Y)) / (baseSc * oldZoom);
                    _previewPan = new Vector2(
                        (float)(mouse.X - baseCx - (wx - midX) * (baseSc * newZoom)),
                        (float)(mouse.Y - baseCy - (wy - midY) * (baseSc * newZoom)));
                    _previewZoom = newZoom;
                }
            }
            bool panButtonDown = ImGui.IsMouseDown(ImGuiMouseButton.Middle) || ImGui.IsMouseDown(ImGuiMouseButton.Right);
            if (inside && panButtonDown) _previewPanning = true;
            if (!panButtonDown) _previewPanning = false;
            if (_previewPanning) _previewPan += io.MouseDelta;
            if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) { _previewZoom = 1f; _previewPan = Vector2.Zero; }

            double sc = baseSc * _previewZoom;
            float cx = baseCx + _previewPan.X, cy = baseCy + _previewPan.Y;
            // 与 Skeleton 本地坐标同向（Y 向下）：贴图/线框/骨尖都按同一投影，不能翻 Y。
            Vector2 Map(double wx, double wy) => new((float)(cx + (wx - midX) * sc), (float)(cy + (wy - midY) * sc));
            dl.PushClipRect(min, min + size, true);

            Skeleton skel = s.Skeleton;
            bool hasTexture = _atlas != null && _pageTextureIds.Length > 0;
            if (s.ShowTexture && hasTexture)
            {
                IReadOnlyList<SkeletonViewerDrawItem> drawItems = SkeletonViewerGeometry.Build(skel, _atlas);
                for (int d = 0; d < drawItems.Count; d++)
                {
                    SkeletonViewerDrawItem item = drawItems[d];
                    if ((uint)item.PageIndex >= (uint)_pageTextureIds.Length) continue;
                    nint tid = _pageTextureIds[item.PageIndex];
                    if (tid == 0) continue;
                    uint tint = ToAbgr(item.Tint);
                    if (!item.IsMesh)
                    {
                        if (item.Vertices.Length < 4 || item.Uvs.Length < 4) continue;
                        Vector2 v0 = Map(item.Vertices[0].X, item.Vertices[0].Y);
                        Vector2 v1 = Map(item.Vertices[1].X, item.Vertices[1].Y);
                        Vector2 v2 = Map(item.Vertices[2].X, item.Vertices[2].Y);
                        Vector2 v3 = Map(item.Vertices[3].X, item.Vertices[3].Y);
                        dl.AddImageQuad((IntPtr)tid, v0, v1, v2, v3,
                            new Vector2(item.Uvs[0].X, item.Uvs[0].Y), new Vector2(item.Uvs[1].X, item.Uvs[1].Y),
                            new Vector2(item.Uvs[2].X, item.Uvs[2].Y), new Vector2(item.Uvs[3].X, item.Uvs[3].Y), tint);
                    }
                    else
                    {
                        int[] tris = item.Triangles;
                        for (int t = 0; t + 2 < tris.Length; t += 3)
                        {
                            int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                            if ((uint)i0 >= (uint)item.Vertices.Length || (uint)i1 >= (uint)item.Vertices.Length || (uint)i2 >= (uint)item.Vertices.Length) continue;
                            Vector2 v0 = Map(item.Vertices[i0].X, item.Vertices[i0].Y);
                            Vector2 v1 = Map(item.Vertices[i1].X, item.Vertices[i1].Y);
                            Vector2 v2 = Map(item.Vertices[i2].X, item.Vertices[i2].Y);
                            // 单个三角形用退化四边形（第 4 点=第 3 点）提交，沿用 ImGui 贴图管线。
                            dl.AddImageQuad((IntPtr)tid, v0, v1, v2, v2,
                                new Vector2(item.Uvs[i0].X, item.Uvs[i0].Y), new Vector2(item.Uvs[i1].X, item.Uvs[i1].Y),
                                new Vector2(item.Uvs[i2].X, item.Uvs[i2].Y), new Vector2(item.Uvs[i2].X, item.Uvs[i2].Y), tint);
                        }
                    }
                }
            }

            if (s.ShowBounds)
            {
                Vector2 a = Map(b.MinX, b.MaxY), c = Map(b.MaxX, b.MinY);
                dl.AddRect(a, c, 0x8066AAFFu, 0f, ImDrawFlags.None, 1f);
                dl.AddText(new Vector2(a.X + 3f, a.Y + 2f), 0xFF88BBFFu, "bounds");
            }

            // 事件刻度（底部时间条）：按当前动画 Duration 映射 x；显示在预览画布底部。
            if (s.ShowEventMarkers && s.Duration > 0d && s.EventMarkers.Count > 0)
            {
                float y0 = min.Y + size.Y - 18f;
                dl.AddLine(new Vector2(min.X + 8f, y0), new Vector2(min.X + size.X - 8f, y0), 0xFF4A5262u, 1f);
                foreach (SkeletonViewerEventMarker m in s.EventMarkers)
                {
                    float x = min.X + 8f + (float)(Math.Clamp(m.Time / s.Duration, 0d, 1d) * (size.X - 16f));
                    dl.AddLine(new Vector2(x, y0 - 7f), new Vector2(x, y0 + 5f), 0xFFFFC24Du, 2f);
                    dl.AddText(new Vector2(x + 2f, y0 - 20f), 0xFFFFD27Au, m.Name);
                }
            }

            if (s.ShowBones)
            {
                // 简洁叠加：只画层级连线 + 关节点；仅选中骨画短朝向轴；骨名需在「叠加层」显式勾选。
                for (int i = 0; i < skel.Bones.Count; i++)
                {
                    Bone bone = skel.Bones[i];
                    Bone? parent = bone.Parent;
                    if (parent == null) continue;
                    Vector2 pa = Map(parent.WorldX, parent.WorldY);
                    Vector2 pb = Map(bone.WorldX, bone.WorldY);
                    bool selLink = i == s.SelectedBoneIndex || parent.Index == s.SelectedBoneIndex;
                    dl.AddLine(pa, pb, selLink ? 0xFF40C8FFu : 0xFFB88A4Au, selLink ? 2.6f : 1.2f);
                }
                for (int i = 0; i < skel.Bones.Count; i++)
                {
                    Bone bone = skel.Bones[i];
                    Vector2 p0 = Map(bone.WorldX, bone.WorldY);
                    bool sel = i == s.SelectedBoneIndex;
                    if (!sel && s.SelectedSlotIndex >= 0 && s.SelectedSlotIndex < skel.Slots.Count)
                        sel = ReferenceEquals(skel.Slots[s.SelectedSlotIndex].Bone, bone);
                    dl.AddCircleFilled(p0, sel ? 4.5f : 2.4f, sel ? 0xFF40C8FFu : 0xFFB0E4FFu);
                    if (sel)
                    {
                        float ax = (float)bone.World.M11, ay = (float)bone.World.M12;
                        float al = MathF.Sqrt(ax * ax + ay * ay);
                        if (al > 1e-6f)
                        {
                            ax /= al; ay /= al;
                            Vector2 p1 = new(p0.X + ax * 26f, p0.Y + ay * 26f);
                            dl.AddLine(p0, p1, 0xFF40C8FFu, 2.4f);
                        }
                    }
                    if (s.ShowBoneNames)
                        dl.AddText(new Vector2(p0.X + 4f, p0.Y - 15f), 0xFFB8C4D6u, bone.Data.Name);
                }
            }
            if (s.ShowSlots)
            {
                for (int i = 0; i < skel.Slots.Count; i++)
                {
                    Slot slot = skel.Slots[i];
                    if (slot.CurrentAttachment == null) continue;
                    Vector2 p = Map(slot.Bone.WorldX, slot.Bone.WorldY);
                    bool sel = s.SelectedSlotIndex == i;
                    dl.AddCircleFilled(p, sel ? 5f : 3.5f, sel ? 0xFFFFD24Du : 0xFF7BE38Au);
                    if (sel || s.ShowBoneNames)
                        dl.AddText(new Vector2(p.X + 6f, p.Y + 1f), 0xFF9BE8A4u, slot.Name);
                }
            }

            // 简洁界面：贴图区域不叠加文字；只在贴图不可用或底部给极简操作提示。
            if (s.ShowTexture && !hasTexture && !string.IsNullOrEmpty(_textureError))
                dl.AddText(new Vector2(min.X + 10f, min.Y + 8f), 0xFFE0A56Au, "贴图不可用：" + _textureError);
            dl.AddText(new Vector2(min.X + 10f, min.Y + size.Y - 18f), 0x997F8A9Cu,
                $"滚轮缩放 {_previewZoom:0.00}× · 中键拖动平移 · 双击重置");
            dl.PopClipRect();
        }
    }
}