using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Animation;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.UI.PropertyEditors;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using StoneEngine.SceneAssets;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaGameTime = Microsoft.Xna.Framework.GameTime;
using XnaMatrix = Microsoft.Xna.Framework.Matrix;
using XnaQuaternion = Microsoft.Xna.Framework.Quaternion;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using NumVec2 = System.Numerics.Vector2;
using NumVec3 = System.Numerics.Vector3;
using NumVec4 = System.Numerics.Vector4;

namespace StoneEngine.Editor.UI
{
    // ★ 必须放 namespace 内：外层 `StoneEngine.ImGui` 命名空间会遮蔽 `ImGuiNET.ImGui` 类型
    //   （仓库既有 AnimEditorPanel / ParticleEditorPanel 同款写法）。
    using ImGui = ImGuiNET.ImGui;

    /// <summary>
    /// <b>TrackPlayer 轨道编辑器</b>：左侧真实节点预览 + 右侧轨道/属性曲线。
    /// <para>
    /// 预览不是"另画一张图"：它把选中节点子树里的 <see cref="IRenderable{IRenderer}"/> 按图层/渲染器
    /// 分批调用 <see cref="IRenderer.BatchRender"/> 画进独立 RenderTarget，因此层级、Sprite/Text/Canvas
    /// 等真实状态都会出现；渲染前后对 Transform/Sprite 做快照—恢复，预览时间轴不会改坏场景。
    /// </para>
    /// <para>
    /// 曲线编辑：X=时间、Y=当前属性分量；点可拖动；段间按关键帧的 Ease 采样绘制。
    /// 所有提交仍走 <c>EditorApp.SetProperty(Tracks)</c>（一次拖动=一个撤销单元）。
    /// </para>
    /// </summary>
    public sealed class TrackEditorPanel
    {
        private const string TargetType = "StoneEngine.Animation.TrackPlayer";
        private const string TracksProperty = "Tracks";

        private readonly EditorApp _app;
        private readonly PropertyFieldHost _propertyFields;

        private bool _open;
        private Guid? _target;
        private int _selectedTrack = -1;
        private int _selectedKey = -1;
        private int _selectedComponent;

        private float _time;
        private bool _playing;
        private float _speed = 1f;

        private XnaColor _bgColor = new(20, 22, 28, 255);
        private bool _checkerboard;
        private bool _autoFit = true;
        private float _zoom = 1f;
        private XnaVector2 _pan;

        private RenderTarget2D? _previewTarget;
        private nint _previewTexId;
        private int _previewW;
        private int _previewH;

        // 曲线拖动：拖动期间用 draft（预览立即生效），松手才 SetProperty（一次撤销）
        private List<TrackSpec>? _draftTracks;
        private int _dragTrack = -1;
        private int _dragKey = -1;
        private float _dragDur = 1f;
        private float _dragMin;
        private float _dragMax;

        private string? _status;
        private bool _statusOk = true;
        private double _statusUntil;

        // 剪辑专属轨道（只读）：缓存解析结果；Refresh 或 ClipName 变化时重读 .anim
        private AnimClipDefinition? _clipDefinition;
        private string? _clipCacheKey;
        private string? _clipUri;
        private string? _clipLoadWarning;

        private static readonly TrackTarget[] TargetValues = TrackTargetInfo.All.ToArray();
        private static readonly string[] TargetNames = TargetValues.Select(TrackTargetInfo.LabelOf).ToArray();
        private static readonly TrackWrapMode[] WrapValues = (TrackWrapMode[])Enum.GetValues(typeof(TrackWrapMode));
        private static readonly string[] WrapNames = Enum.GetNames(typeof(TrackWrapMode));
        private static readonly EaseType[] EaseValues = (EaseType[])Enum.GetValues(typeof(EaseType));
        private static readonly string[] EaseNames = Enum.GetNames(typeof(EaseType));

        public TrackEditorPanel(EditorApp app)
        {
            _app = app;
            _propertyFields = new PropertyFieldHost(
                "TrackEditor",
                PropertyDrawerRegistry.CreateDefault(),
                new EditorPropertyEditorServices(app));
        }

        public bool IsOpen => _open;

        /// <summary>自检：预览 RT 是否已创建并注册为 ImGui 纹理。</summary>
        public bool PreviewTextureReady => _previewTexId != 0;

        /// <summary>自检：上一帧是否真的收集到可渲染对象并走了批次绘制。</summary>
        public bool PreviewRendered { get; private set; }

        /// <summary>自检：上一帧预览渲染是否有异常（批次异常也会记录，不会静默）。</summary>
        public string? PreviewError { get; private set; }

        /// <summary>自检：最近一次像素回读中与背景不同的像素数。</summary>
        public int PreviewPixelCount { get; private set; }

        /// <summary>自检：请求在下一帧的轨道列表 child 内删除指定轨道（复现/回归“删除轨道”路径）。</summary>
        private int _selfCheckDeleteTrackIndex = -1;

        /// <summary>自检：删除轨道分支是否已执行（用于验证 child 配对 + 数据提交）。</summary>
        public bool SelfCheckDeleteHandled { get; private set; }

        /// <summary>自检：让面板在下一帧模拟点击删除按钮（同一分支，只是不依赖真实鼠标坐标）。</summary>
        public void SelfCheckRequestDeleteTrack(int index)
        {
            _selfCheckDeleteTrackIndex = index;
            SelfCheckDeleteHandled = false;
        }

        /// <summary>自检：回读预览 RT，确认不是"有纹理但全背景"。</summary>
        public bool SelfCheckVerifyPreviewPixels()
        {
            PreviewPixelCount = 0;
            if (_previewTarget == null || _previewW <= 0 || _previewH <= 0) return false;
            var gd = _app.GraphicsDevice;
            if (gd == null) return false;

            var previous = gd.GetRenderTargets();
            var viewport = gd.Viewport;
            try
            {
                gd.SetRenderTarget(_previewTarget);
                var data = new XnaColor[_previewW * _previewH];
                _previewTarget.GetData(data);
                for (int i = 0; i < data.Length; i++)
                {
                    var c = data[i];
                    bool nonBg = _checkerboard ? c.A > 8 : c != _bgColor;
                    if (nonBg) PreviewPixelCount++;
                }
                return PreviewPixelCount > 0;
            }
            finally
            {
                if (previous.Length == 0) gd.SetRenderTarget(null);
                else gd.SetRenderTargets(previous);
                gd.Viewport = viewport;
            }
        }

        /// <summary>自检：把当前预览 RT 存成 PNG 供人工/像素核对。</summary>
        public bool SelfCheckSavePreview(string path)
        {
            if (_previewTarget == null || _previewW <= 0 || _previewH <= 0) return false;
            try
            {
                using var stream = System.IO.File.Create(path);
                _previewTarget.SaveAsPng(stream, _previewW, _previewH);
                return System.IO.File.Exists(path);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>自检：选中指定轨道/关键帧（打开面板后调用）。</summary>
        public void SelfCheckSelectTrack(int trackIndex)
        {
            _selectedTrack = trackIndex;
            _selectedKey = 0;
            _selectedComponent = 0;
        }

        /// <summary>当前编辑的节点（null = 未指定）。</summary>
        public Guid? TargetNode => _target;

        /// <summary>打开/切换目标节点（同一面板实例，跟随检查器按钮）。</summary>
        public void Open(Guid? nodeGuid = null)
        {
            _open = true;
            _target = nodeGuid ?? _app.SelectedNodeGuid;
            _selectedTrack = -1;
            _selectedKey = -1;
            _draftTracks = null;
            _dragTrack = -1;
            _dragKey = -1;
            _time = 0f;
            _playing = false;
            _autoFit = true;
            _clipDefinition = null;
            _clipCacheKey = null;
            _clipUri = null;
            _clipLoadWarning = null;
            _zoom = 1f;
            _pan = XnaVector2.Zero;
        }

        public void Close()
        {
            _open = false;
            _draftTracks = null;
            _dragTrack = -1;
            _dragKey = -1;
            if (_previewTexId != 0)
            {
                _app.ImGui?.UnregisterTexture(_previewTexId);
                _previewTexId = 0;
            }
            _previewTarget?.Dispose();
            _previewTarget = null;
            _previewW = _previewH = 0;
        }

        /// <summary>每帧绘制（EditorUi 调用）。</summary>
        public void Draw()
        {
            if (!_open) return;
            if (_app.ImGui == null) return;

            Node? node = FindLiveNode(_target);
            TrackPlayer? player = node?.GetComponent<TrackPlayer>();
            if (node == null || player == null)
            {
                ImGui.SetNextWindowSize(new NumVec2(760, 220), ImGuiCond.FirstUseEver);
                bool alive = true;
                if (ImGui.Begin("轨道编辑 - （目标缺失）###track_editor", ref alive))
                {
                    ImGui.TextDisabled("未选中带 TrackPlayer 的节点");
                    if (ImGui.Button("关闭")) Close();
                }
                ImGui.End();
                if (!alive) Close();
                return;
            }

            string title = $"轨道编辑 - {node.Name}###track_editor";
            ImGui.SetNextWindowSize(new NumVec2(1180, 720), ImGuiCond.FirstUseEver);
            bool open = true;
            if (!ImGui.Begin(title, ref open, ImGuiWindowFlags.NoScrollbar))
            {
                ImGui.End();
                if (!open) Close();
                return;
            }

            try
            {
                DrawToolbar(node, player);
                ImGui.Separator();

                var avail = ImGui.GetContentRegionAvail();
                float statusH = ImGui.GetTextLineHeightWithSpacing() + 4f;
                float bodyH = Math.Max(180f, avail.Y - statusH);
                float previewW = Math.Clamp(avail.X * 0.40f, 280f, 640f);

                ImGui.BeginChild("##track_preview", new NumVec2(previewW, bodyH), ImGuiChildFlags.None,
                    ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoMove);
                try
                {
                    DrawPreview(node, player);
                }
                finally
                {
                    ImGui.EndChild();
                }

                ImGui.SameLine(0f, ImGui.GetStyle().ItemSpacing.X);
                ImGui.BeginChild("##track_right",
                    new NumVec2(Math.Max(160f, avail.X - previewW - ImGui.GetStyle().ItemSpacing.X), bodyH));
                try
                {
                    DrawRight(node, player);
                }
                finally
                {
                    ImGui.EndChild();
                }

                DrawStatus();
            }
            finally
            {
                ImGui.End();
            }

            if (!open) Close();
        }

        // ==================== 工具栏 ====================

        private void DrawToolbar(Node node, TrackPlayer player)
        {
            var tracks = CurrentTracks(player);
            float duration = Math.Max(0.1f, TracksDuration(tracks));

            if (_playing) _time += ImGui.GetIO().DeltaTime * _speed;
            if (_time > duration) _time = 0f;      // 循环预览
            if (_time < 0f) _time = 0f;

            if (ImGui.Button(_playing ? "暂停" : "播放", new NumVec2(64, 0))) _playing = !_playing;
            ImGui.SameLine();
            ImGui.SetNextItemWidth(MathF.Max(120f, ImGui.GetContentRegionAvail().X * 0.42f));
            ImGui.SliderFloat("##preview_time", ref _time, 0f, duration, "%.2fs");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(64f);
            ImGui.DragFloat("##speed", ref _speed, 0.01f, 0.05f, 4f, "x%.2f");
            ImGui.SameLine();
            ImGui.TextDisabled($"{_time:0.00}/{duration:0.00}s");

            if (ImGui.Button("适配"))
            {
                _autoFit = true;
                _zoom = 1f;
                _pan = XnaVector2.Zero;
            }
            ImGui.SameLine();
            ImGui.Checkbox("棋盘背景", ref _checkerboard);
            ImGui.SameLine();
            var bg = new NumVec4(_bgColor.R / 255f, _bgColor.G / 255f, _bgColor.B / 255f, _bgColor.A / 255f);
            ImGui.SetNextItemWidth(160f);
            if (ImGui.ColorEdit4("##bg", ref bg, ImGuiColorEditFlags.NoInputs))
                _bgColor = new XnaColor(
                    (int)MathF.Round(bg.X * 255f), (int)MathF.Round(bg.Y * 255f),
                    (int)MathF.Round(bg.Z * 255f), (int)MathF.Round(bg.W * 255f));
            ImGui.SameLine();
            ImGui.TextDisabled("幕后背景");
        }

        private void DrawStatus()
        {
            if (_status == null || ImGui.GetTime() > _statusUntil) return;
            ImGui.TextColored(_statusOk ? new NumVec4(0.45f, 0.85f, 0.5f, 1f) : new NumVec4(1f, 0.45f, 0.35f, 1f),
                _status);
        }

        private void Flash(string message, bool ok)
        {
            _status = message;
            _statusOk = ok;
            _statusUntil = ImGui.GetTime() + 2.5;
        }

        // ==================== 预览 ====================

        private void DrawPreview(Node node, TrackPlayer player)
        {
            var avail = ImGui.GetContentRegionAvail();
            float footer = ImGui.GetTextLineHeightWithSpacing() + 2f;
            int w = Math.Max(8, (int)avail.X);
            int h = Math.Max(8, (int)(avail.Y - footer));
            if (!EnsurePreviewTarget(w, h))
            {
                ImGui.TextDisabled(_status ?? "预览目标创建失败（无 GraphicsDevice / ImGui）");
                return;
            }

            RenderNodePreview(node, player, w, h);

            var origin = ImGui.GetCursorScreenPos();
            var size = new NumVec2(w, h);
            if (_checkerboard)
                DrawCheckerboard(origin, size);

            ImGui.Image(_previewTexId, size);
            if (ImGui.IsItemHovered())
            {
                var io = ImGui.GetIO();
                if (io.MouseWheel != 0f)
                {
                    _autoFit = false;
                    _zoom = Math.Clamp(_zoom * (1f + io.MouseWheel * 0.12f), 0.02f, 16f);
                }
                if (ImGui.IsMouseDragging(ImGuiMouseButton.Middle))
                {
                    _autoFit = false;
                    _pan -= new XnaVector2(io.MouseDelta.X / _zoom, io.MouseDelta.Y / _zoom);
                }
                if (ImGui.IsMouseDragging(ImGuiMouseButton.Middle))
                    ImGui.SetTooltip("中键平移 · 滚轮缩放 · 「适配」回到全貌");
            }

            ImGui.TextDisabled($"节点预览  {_zoom:0.##}x");
        }

        private void DrawCheckerboard(NumVec2 origin, NumVec2 size)
        {
            var dl = ImGui.GetWindowDrawList();
            const float cell = 8f;
            const uint c1 = 0xFFC8C8C8, c2 = 0xFFF2F2F2;
            for (float y = 0f; y < size.Y; y += cell)
            {
                float hh = Math.Min(cell, size.Y - y);
                for (float x = 0f; x < size.X; x += cell)
                {
                    float ww = Math.Min(cell, size.X - x);
                    bool alt = (((int)(x / cell) + (int)(y / cell)) & 1) == 0;
                    dl.AddRectFilled(new NumVec2(origin.X + x, origin.Y + y),
                        new NumVec2(origin.X + x + ww, origin.Y + y + hh), alt ? c2 : c1);
                }
            }
        }

        private bool EnsurePreviewTarget(int width, int height)
        {
            if (_previewTarget != null && _previewW == width && _previewH == height && _previewTexId != 0)
                return true;

            var gd = _app.GraphicsDevice;
            if (gd == null || _app.ImGui == null) return false;

            if (_previewTexId != 0)
            {
                _app.ImGui.UnregisterTexture(_previewTexId);
                _previewTexId = 0;
            }
            _previewTarget?.Dispose();
            _previewTarget = new RenderTarget2D(gd, width, height, false,
                SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            _previewW = width;
            _previewH = height;
            _previewTexId = _app.ImGui.RegisterTexture(_previewTarget);
            return _previewTexId != 0;
        }

        /// <summary>
        /// 渲染选中节点子树：快照 Transform/Sprite → 按预览时间应用轨道值 → 收集可渲染组件 →
        /// 按图层/渲染器分批 <c>BatchRender</c> → 恢复快照。
        /// </summary>
        private void RenderNodePreview(Node node, TrackPlayer player, int width, int height)
        {
            var gd = _app.GraphicsDevice;
            if (gd == null || _previewTarget == null) return;

            var previousTargets = gd.GetRenderTargets();
            var previousViewport = gd.Viewport;
            var states = new Dictionary<Node, NodeVisualState>();
            var trackTargets = new List<Node>();
            PreviewRendered = false;
            PreviewError = null;

            try
            {
                CollectSubtree(node, trackTargets);
                var tracks = CurrentTracks(player);
                foreach (var spec in tracks)
                {
                    if (spec == null || !spec.Enabled) continue;
                    var target = player.ResolveTrackTargetNode(spec);
                    if (target != null && !trackTargets.Contains(target)) trackTargets.Add(target);
                }

                foreach (var n in trackTargets) CaptureState(n, states);
                ApplyTracksAt(player, tracks, _time, trackTargets);

                var renderables = new List<IRenderable<IRenderer>>();
                CollectRenderables(node, renderables);
                var camera = BuildPreviewCamera(node, renderables, width, height);

                gd.SetRenderTarget(_previewTarget);
                gd.Viewport = new Viewport(0, 0, width, height);
                gd.Clear(_checkerboard ? XnaColor.Transparent : _bgColor);

                RenderBatches(gd, renderables, camera, width, height);
                PreviewRendered = renderables.Count > 0;
            }
            catch (Exception ex)
            {
                PreviewError = $"{ex.GetType().Name}: {ex.Message}";
                Flash($"预览渲染失败：{PreviewError}", false);
            }
            finally
            {
                foreach (var kv in states) RestoreState(kv.Value);
                if (previousTargets.Length == 0) gd.SetRenderTarget(null);
                else gd.SetRenderTargets(previousTargets);
                gd.Viewport = previousViewport;
            }
        }

        private void ApplyTracksAt(TrackPlayer player, List<TrackSpec> tracks, float time, List<Node> targets)
        {
            var owner = player.MountNode;
            var clip = owner != null ? GetClipDefinition(owner, player) : null;
            var clipOccupied = BuildOccupiedTargets(clip);

            // 先应用剪辑专属轨道（只读数据源）
            if (clip != null && owner != null)
            {
                foreach (var def in clip.Tracks)
                {
                    var evaluator = TrackBindingFactory.CreateEvaluator(def);
                    if (evaluator == null) continue;
                    var buf = new float[evaluator.Length];
                    evaluator.Evaluate(time, buf);
                    TrackBindingFactory.ApplyValue(owner, def.Target, buf);
                }
            }

            // 再应用普通轨道；与剪辑同节点同属性的普通轨道跳过（与运行时 RebuildBindings 同口径）
            foreach (var spec in tracks)
            {
                if (spec == null || !spec.Enabled || spec.Keyframes == null || spec.Keyframes.Count == 0)
                    continue;
                var target = player.ResolveTrackTargetNode(spec);
                if (target == null) continue;
                if (!targets.Contains(target)) targets.Add(target);
                if (ReferenceEquals(target, owner) && clipOccupied.Contains(spec.Target)) continue;

                var def = spec.BuildDefinition();
                var evaluator = TrackBindingFactory.CreateEvaluator(def);
                if (evaluator == null) continue;
                var buf = new float[evaluator.Length];
                evaluator.Evaluate(time, buf);
                TrackBindingFactory.ApplyValue(target, spec.Target, buf);
            }
        }

        private void CollectSubtree(Node node, List<Node> into)
        {
            if (node == null || into.Contains(node)) return;
            into.Add(node);
            foreach (var child in node.Children)
                CollectSubtree(child, into);
        }

        private void CollectRenderables(Node node, List<IRenderable<IRenderer>> into)
        {
            if (node == null || !node.Enabled) return;
            // 节点自身也可以是渲染项（CanvasNode 这类"节点即渲染参与者"的功能节点），与 RenderManager 同口径
            if (node is IRenderable<IRenderer> self && self.Visible && self.Layer != null
                && self.Layer.Visible && self.Layer.CanAccept(self))
            {
                into.Add(self);
            }
            foreach (var comp in node.Components)
            {
                if (comp == null) continue;
                if (comp is Component c && !c.Enabled) continue;
                if (comp is IRenderable<IRenderer> r && r.Visible && r.Layer != null
                    && r.Layer.Visible && r.Layer.CanAccept(r))
                {
                    into.Add(r);
                }
            }
            foreach (var child in node.Children)
                CollectRenderables(child, into);
        }

        private void RenderBatches(GraphicsDevice gd, List<IRenderable<IRenderer>> renderables,
            ICamera2D camera, int width, int height)
        {
            var rm = _app.GetRenderManager<RenderManager>();
            if (rm == null || renderables.Count == 0) return;

            // 稳定排序：图层 Order → 层内 Order → 收集顺序（与场景渲染语义一致）
            var indexed = new List<(IRenderable<IRenderer> Item, int Index)>(renderables.Count);
            for (int i = 0; i < renderables.Count; i++) indexed.Add((renderables[i], i));
            indexed.Sort(static (a, b) =>
            {
                int c = (a.Item.Layer?.Order ?? 0).CompareTo(b.Item.Layer?.Order ?? 0);
                if (c != 0) return c;
                c = a.Item.Order.CompareTo(b.Item.Order);
                return c != 0 ? c : a.Index.CompareTo(b.Index);
            });

            var byLayer = new Dictionary<RenderLayer, List<IRenderable<IRenderer>>>();
            foreach (var (item, _) in indexed)
            {
                var layer = item.Layer;
                if (layer == null) continue;
                if (!byLayer.TryGetValue(layer, out var list))
                {
                    list = new List<IRenderable<IRenderer>>();
                    byLayer.Add(layer, list);
                }
                list.Add(item);
            }

            var gameTime = new XnaGameTime(TimeSpan.Zero, TimeSpan.Zero);
            foreach (var layer in byLayer.Keys.OrderBy(l => l.Order))
            {
                var items = byLayer[layer];
                int i = 0;
                while (i < items.Count)
                {
                    var renderer = rm.Renderers.Get(items[i]);
                    if (renderer == null) { i++; continue; }

                    var batch = new List<IRenderable<IRenderer>>();
                    while (i < items.Count && ReferenceEquals(rm.Renderers.Get(items[i]), renderer))
                    {
                        batch.Add(items[i]);
                        i++;
                    }

                    // 光照/后处理/3D 依赖完整场景管线，预览跳过（Sprites/Text/Canvas/Tilemap 正常）
                    string typeName = renderer.GetType().FullName ?? string.Empty;
                    if (typeName.Contains("Light2D") || typeName.Contains("PostProcess")
                        || typeName.Contains("Renderer3D") || typeName.Contains("MeshBatch"))
                        continue;

                    try
                    {
                        renderer.BatchRender(batch, gameTime, new RenderInfo(gd, null, _previewTarget, camera));
                    }
                    catch (Exception ex)
                    {
                        PreviewError ??= $"批次 {renderer.GetType().Name}: {ex.GetType().Name}: {ex.Message}";
                        Flash($"预览批次跳过 {renderer.GetType().Name}：{ex.GetType().Name}", false);
                    }
                }
            }
        }

        private ICamera2D BuildPreviewCamera(Node node, List<IRenderable<IRenderer>> renderables, int width, int height)
        {
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            bool any = false;

            foreach (var r in renderables)
            {
                if (r is not Sprite s || s.Texture == null) continue;
                var p = s.WorldPosition;
                var sc = s.WorldScale;
                float halfW = MathF.Abs(s.Texture.Width * sc.X) * 0.5f;
                float halfH = MathF.Abs(s.Texture.Height * sc.Y) * 0.5f;
                minX = MathF.Min(minX, p.X - halfW);
                maxX = MathF.Max(maxX, p.X + halfW);
                minY = MathF.Min(minY, p.Y - halfH);
                maxY = MathF.Max(maxY, p.Y + halfH);
                any = true;
            }

            if (!any)
            {
                var p = node.Transform.GetWorldPosition2D();
                minX = p.X - 100f; maxX = p.X + 100f;
                minY = p.Y - 100f; maxY = p.Y + 100f;
            }

            float bw = MathF.Max(1f, maxX - minX);
            float bh = MathF.Max(1f, maxY - minY);
            var center = new XnaVector2((minX + maxX) * 0.5f, (minY + maxY) * 0.5f);

            if (_autoFit)
            {
                float fit = MathF.Min(width / (bw * 1.18f), height / (bh * 1.18f));
                _zoom = Math.Clamp(fit, 0.02f, 16f);
                _pan = XnaVector2.Zero;
            }

            return new PreviewCamera
            {
                Width = width,
                Height = height,
                Position = center + _pan,
                Zoom = _zoom,
            };
        }

        private void CaptureState(Node node, Dictionary<Node, NodeVisualState> states)
        {
            if (node == null || states.ContainsKey(node)) return;
            var t = node.Transform;
            var s = node.GetComponent<Sprite>();
            states[node] = new NodeVisualState
            {
                Node = node,
                Position = t.Position,
                Rotation = t.Rotation,
                Scale = t.Scale,
                Sprite = s,
                SpritePosition = s?.Position ?? XnaVector2.Zero,
                SpriteRotation = s?.Rotation ?? 0f,
                SpriteScale = s?.Scale ?? XnaVector2.One,
                SpriteColor = s?.Color ?? XnaColor.White,
                SpriteOpacity = s?.Opacity ?? 1f,
            };
        }

        private static void RestoreState(NodeVisualState s)
        {
            if (s.Node == null) return;
            var t = s.Node.Transform;
            t.Position = s.Position;
            t.Rotation = s.Rotation;
            t.Scale = s.Scale;

            if (s.Sprite == null) return;
            s.Sprite.Position = s.SpritePosition;
            s.Sprite.Rotation = s.SpriteRotation;
            s.Sprite.Scale = s.SpriteScale;
            s.Sprite.Color = s.SpriteColor;
            // Opacity setter 会校验 >0，直接回写捕获值（捕获值本身合法）
            s.Sprite.Opacity = s.SpriteOpacity;
        }

        private sealed class NodeVisualState
        {
            public Node Node = null!;
            public XnaVector3 Position;
            public XnaQuaternion Rotation;
            public XnaVector3 Scale;
            public Sprite? Sprite;
            public XnaVector2 SpritePosition;
            public float SpriteRotation;
            public XnaVector2 SpriteScale;
            public XnaColor SpriteColor;
            public float SpriteOpacity;
        }

        /// <summary>预览相机：世界→预览 RT 像素；不需要挂 Node/Scene。</summary>
        private sealed class PreviewCamera : ICamera2D
        {
            public int Width;
            public int Height;

            public XnaVector2 Position { get; set; }
            public XnaVector2 Origin { get; set; }
            public float Zoom { get; set; } = 1f;
            public float Rotation { get; set; }
            public XnaVector2 Center => Position;
            public XnaRectangle PresentBounds => new XnaRectangle(0, 0, Width, Height);
            public int Priority { get; set; }

            public bool Enabled { get; set; } = true;

            public object Tag { get; set; } = null!;

            // 阶段 3：预览相机走独立 BatchRender 旁路，不参与主相机栈 —— 给默认实现即可。
            public ulong CullingMask { get; set; } = ulong.MaxValue;
            public bool ParticipatesInStack { get; set; }
            public StoneEngine.Core.CameraStackBlendMode StackBlend { get; set; } = StoneEngine.Core.CameraStackBlendMode.Override;

            public XnaMatrix GetViewMatrix()
                => XnaMatrix.CreateTranslation(-Position.X, -Position.Y, 0f)
                   * XnaMatrix.CreateScale(Zoom, Zoom, 1f)
                   * XnaMatrix.CreateTranslation(Width * 0.5f, Height * 0.5f, 0f);

            public XnaMatrix GetViewToScreenMatrix() => GetViewMatrix();

            public XnaMatrix GetProjectionMatrix()
                => XnaMatrix.CreateOrthographicOffCenter(0f, Width, Height, 0f, 0f, -1f);

            public XnaMatrix GetViewProjectionMatrix() => GetViewMatrix() * GetProjectionMatrix();

            public XnaMatrix GetInverseMatrix() => XnaMatrix.Invert(GetViewMatrix());

            public XnaVector2 ScreenToWorld(XnaVector2 screen) => XnaVector2.Transform(screen, GetInverseMatrix());

            public XnaVector2 ScreenToWorld(float screenX, float screenY)
                => ScreenToWorld(new XnaVector2(screenX, screenY));

            public XnaVector2 WorldToScreen(XnaVector2 world) => XnaVector2.Transform(world, GetViewMatrix());

            public XnaVector2 WorldToScreen(float worldX, float worldY)
                => WorldToScreen(new XnaVector2(worldX, worldY));
        }

        // ==================== 剪辑专属轨道（只读） ====================

        /// <summary>
        /// 读取 TrackPlayer 当前关联的 .anim（优先 <see cref="TrackPlayer.ClipName"/>，
        /// 否则回退同节点 Animator.ClipName）。解析结果缓存；Refresh / ClipName 变化时重读。
        /// </summary>
        private AnimClipDefinition? GetClipDefinition(Node node, TrackPlayer player)
        {
            string? name = player.ClipName;
            if (string.IsNullOrWhiteSpace(name))
                name = node.GetComponent<Animator>()?.ClipName;
            if (string.IsNullOrWhiteSpace(name))
            {
                _clipDefinition = null;
                _clipCacheKey = null;
                _clipUri = null;
                _clipLoadWarning = null;
                return null;
            }

            if (_clipDefinition != null && string.Equals(_clipCacheKey, name, StringComparison.Ordinal))
                return _clipDefinition;

            _clipCacheKey = name;
            _clipDefinition = null;
            _clipUri = null;
            _clipLoadWarning = null;

            var entry = _app.Catalog?.Animations.FirstOrDefault(
                a => string.Equals(a.Name, name, StringComparison.Ordinal));
            if (entry == null)
            {
                // 运行时已装载但资产目录没有（例如临时/旧档）：退回运行时定义，仍可只读预览
                if (player.LoadedClipDefinition != null)
                {
                    _clipDefinition = player.LoadedClipDefinition;
                    return _clipDefinition;
                }
                _clipLoadWarning = $"资产目录中找不到剪辑《{name}》";
                return null;
            }

            _clipUri = entry.Uri;
            var warnings = new List<string>();
            AnimClipDefinition? def = null;
            try
            {
                def = AnimClipDefinition.LoadFromFile(entry.Uri, name, warnings);
            }
            catch (Exception ex)
            {
                _clipLoadWarning = $"剪辑《{name}》读取失败：{ex.GetType().Name}";
                return null;
            }
            if (warnings.Count > 0)
                _clipLoadWarning = string.Join("；", warnings.Take(3));
            if (def == null)
            {
                _clipLoadWarning ??= $"剪辑《{name}》解析失败";
                return null;
            }
            _clipDefinition = def;
            return def;
        }

        private static HashSet<TrackTarget> BuildOccupiedTargets(AnimClipDefinition? clip)
        {
            var set = new HashSet<TrackTarget>();
            if (clip != null)
            {
                for (int i = 0; i < clip.Tracks.Count; i++)
                    set.Add(clip.Tracks[i].Target);
            }
            return set;
        }

        private static bool IsClipConflict(TrackPlayer player, Node owner, TrackSpec? track,
            HashSet<TrackTarget> occupied)
        {
            if (track == null || occupied.Count == 0) return false;
            var target = player.ResolveTrackTargetNode(track);
            return ReferenceEquals(target, owner) && occupied.Contains(track.Target);
        }

        private static TrackTarget? FirstFreeTarget(HashSet<TrackTarget> occupied)
        {
            for (int i = 0; i < TargetValues.Length; i++)
                if (!occupied.Contains(TargetValues[i])) return TargetValues[i];
            return null;
        }

        private void DrawClipSection(Node node, TrackPlayer player, AnimClipDefinition? clip)
        {
            ImGui.Separator();
            string? clipName = player.ClipName;
            if (string.IsNullOrWhiteSpace(clipName))
                clipName = node.GetComponent<Animator>()?.ClipName;

            if (string.IsNullOrWhiteSpace(clipName))
            {
                ImGui.TextDisabled("剪辑专属轨道（未绑定 .anim）");
                var candidate = FindSameNameClip(node);
                if (candidate != null)
                {
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"绑定同名剪辑《{candidate.Name}》"))
                    {
                        _app.SetProperty(_target!.Value, TargetType, "ClipName", candidate.Name);
                        RefreshClip();
                        Flash($"已绑定剪辑《{candidate.Name}》（只读）", true);
                    }
                }
                return;
            }

            ImGui.TextColored(new NumVec4(0.95f, 0.72f, 0.35f, 1f),
                $"剪辑专属轨道（只读）  《{clipName}》");

            if (ImGui.Button("打开剪辑编辑", new NumVec2(104f, 0f)))
            {
                if (_clipUri == null && _app.Catalog?.Animations.FirstOrDefault(
                    a => string.Equals(a.Name, clipName, StringComparison.Ordinal)) is { } entry)
                    _clipUri = entry.Uri;
                string why = string.Empty;
                bool opened = !string.IsNullOrEmpty(_clipUri)
                    && AssetEditorRegistry.TryOpen(AssetCatalog.AssetKind.Animation, _clipUri, out why);
                if (opened)
                {
                    Flash($"已打开剪辑《{clipName}》", true);
                }
                else
                {
                    Flash(string.IsNullOrEmpty(_clipUri) ? "找不到剪辑文件路径" : why, false);
                }
            }
            ImGui.SameLine();
            if (ImGui.Button("刷新剪辑", new NumVec2(80f, 0f)))
            {
                RefreshClip();
                // 让运行时 TrackPlayer 也重读同一份 .anim（否则预览已刷新、F6 仍是旧绑定）
                player.ReloadClip();
                Flash("已重新读取剪辑（预览 + 运行时绑定）", true);
            }

            if (_clipLoadWarning != null)
                ImGui.TextColored(new NumVec4(1f, 0.55f, 0.3f, 1f), _clipLoadWarning);

            if (clip == null)
            {
                ImGui.TextDisabled("（剪辑未解析或没有属性轨道）");
                return;
            }

            ImGui.TextDisabled($"共 {clip.Tracks.Count} 条剪辑轨道 · 目标固定为当前节点（只读）");
            for (int i = 0; i < clip.Tracks.Count; i++)
            {
                var tr = clip.Tracks[i];
                string label = $"{i}: {TrackTargetInfo.LabelOf(tr.Target)}  ·  {tr.Keyframes.Count} 帧  ·  {tr.Duration:0.###}s  ·  {tr.WrapMode}##clip_track_{i}";
                if (!ImGui.TreeNodeEx(label)) continue;
                try
                {
                    if (tr.Keyframes.Count == 0)
                    {
                        ImGui.TextDisabled("（无关键帧）");
                    }
                    else
                    {
                        for (int k = 0; k < tr.Keyframes.Count; k++)
                        {
                            var kf = tr.Keyframes[k];
                            ImGui.TextDisabled($"  {kf.Time:0.###}s   {FormatClipValue(tr, kf)}   {kf.Ease}");
                        }
                    }
                }
                finally
                {
                    ImGui.TreePop();
                }
            }
        }

        private AssetCatalog.AssetEntry? FindSameNameClip(Node node)
        {
            if (_app.Catalog == null) return null;
            var matches = _app.Catalog.Animations.Where(a =>
                string.Equals(a.Name, node.Name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(System.IO.Path.GetFileName(a.Name), node.Name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(System.IO.Path.GetFileNameWithoutExtension(a.DisplayName), node.Name,
                    StringComparison.OrdinalIgnoreCase)).ToList();
            return matches.Count == 1 ? matches[0] : null;
        }

        private void RefreshClip()
        {
            _clipDefinition = null;
            _clipCacheKey = null;
            _clipUri = null;
            _clipLoadWarning = null;
        }

        private static string FormatClipValue(AnimTrackDefinition def, AnimKeyframeDefinition kf)
        {
            float[] v = kf.Value ?? Array.Empty<float>();
            return def.ValueType switch
            {
                TrackValueType.Float => v.Length > 0 ? $"{v[0]:0.###}" : "-",
                TrackValueType.Vector2 => v.Length > 1 ? $"({v[0]:0.###}, {v[1]:0.###})" : "-",
                TrackValueType.Vector3 => v.Length > 2 ? $"({v[0]:0.###}, {v[1]:0.###}, {v[2]:0.###})" : "-",
                TrackValueType.Vector4 => v.Length > 3
                    ? $"({v[0]:0.###}, {v[1]:0.###}, {v[2]:0.###}, {v[3]:0.###})" : "-",
                TrackValueType.Color => v.Length > 3
                    ? $"RGBA({v[0]:0.###}, {v[1]:0.###}, {v[2]:0.###}, {v[3]:0.###})" : "-",
                _ => "-",
            };
        }

        // ==================== 轨道列表 / 曲线 ====================

        private void DrawRight(Node node, TrackPlayer player)
        {
            var tracks = CurrentTracks(player);
            var clip = GetClipDefinition(node, player);
            var occupied = BuildOccupiedTargets(clip);
            DrawClipSection(node, player, clip);

            if (_selectedTrack >= tracks.Count) _selectedTrack = tracks.Count - 1;
            if (_selectedTrack < -1) _selectedTrack = -1;

            ImGui.Separator();
            ImGui.TextDisabled("普通轨道");
            TrackTarget? defaultTarget = FirstFreeTarget(occupied);
            if (defaultTarget == null)
            {
                ImGui.TextColored(new NumVec4(0.95f, 0.65f, 0.25f, 1f),
                    "所有预置属性都已被剪辑占用；请打开 .anim 剪辑编辑，或先切换/清空外部剪辑。");
            }
            else
            {
                if (ImGui.Button("+ 新建普通轨道", new NumVec2(112f, 0f)))
                {
                    var copy = CloneTracks(tracks);
                    var target = defaultTarget.Value;
                    copy.Add(new TrackSpec
                    {
                        Name = $"轨道 {copy.Count + 1}",
                        Target = target,
                        Keyframes = new List<TrackKeyframeSpec>
                        {
                            TrackKeyframeSpec.CreateDefault(target, 0f),
                            TrackKeyframeSpec.CreateDefault(target, 1f),
                        },
                    });
                    CommitTracks(copy, "新建普通轨道");
                    _selectedTrack = copy.Count - 1;
                    _selectedKey = 0;
                    return;
                }
                ImGui.SameLine();
            }
            ImGui.TextDisabled($"共 {tracks.Count} 条 · 时长 {TracksDuration(tracks):0.###}s");

            float listH = Math.Min(160f, (tracks.Count + 1) * ImGui.GetTextLineHeightWithSpacing() + 6f);
            bool deleteRequested = false;
            ImGui.BeginChild("##track_list", new NumVec2(0f, listH));
            try
            {
                for (int i = 0; i < tracks.Count; i++)
                {
                    var t = tracks[i];
                    if (_selfCheckDeleteTrackIndex == i)
                    {
                        _selfCheckDeleteTrackIndex = -1;
                        var probeCopy = CloneTracks(tracks);
                        probeCopy.RemoveAt(i);
                        CommitTracks(probeCopy, "删除轨道（自检）");
                        _selectedTrack = Math.Min(_selectedTrack, probeCopy.Count - 1);
                        _selectedKey = -1;
                        SelfCheckDeleteHandled = true;
                        deleteRequested = true;
                        break;
                    }
                    ImGui.PushID("track_" + i);
                    try
                    {
                        bool selected = i == _selectedTrack;
                        bool conflict = IsClipConflict(player, node, t, occupied);
                        string label = $"{i}: {t?.Name ?? "(空)"} · {TrackTargetInfo.LabelOf(t?.Target ?? TrackTarget.TransformPosition2D)}"
                                       + (conflict ? "  ·  剪辑已占用" : string.Empty);
                        float w = Math.Max(40f, ImGui.GetContentRegionAvail().X - 34f);
                        if (ImGui.Selectable(label, selected, ImGuiSelectableFlags.None, new NumVec2(w, 0f)))
                        {
                            _selectedTrack = i;
                            _selectedKey = -1;
                            _selectedComponent = 0;
                        }
                        ImGui.SameLine();
                        if (ImGui.SmallButton("×"))
                        {
                            var copy = CloneTracks(tracks);
                            copy.RemoveAt(i);
                            CommitTracks(copy, "删除轨道");
                            _selectedTrack = Math.Min(_selectedTrack, copy.Count - 1);
                            _selectedKey = -1;
                            deleteRequested = true;
                            break;
                        }
                    }
                    finally { ImGui.PopID(); }
                }
            }
            finally
            {
                // ★ 无条件配对：删除分支曾直接 return，child 未关闭，随后 ImGui.End() 触发
                //   "Must call EndChild() and not End()" 断言（用户截图）。
                ImGui.EndChild();
            }
            if (deleteRequested) return;

            if (_selectedTrack < 0 || _selectedTrack >= tracks.Count) return;
            DrawTrackFields(node, player, tracks, _selectedTrack, occupied);
            DrawCurve(player, tracks, _selectedTrack);
            DrawKeyframeFields(tracks, _selectedTrack);
        }

        private void DrawTrackFields(Node node, TrackPlayer player, List<TrackSpec> tracks, int index,
            HashSet<TrackTarget> occupied)
        {
            var track = tracks[index];
            if (track == null) return;

            ImGui.Separator();
            ImGui.Text($"轨道 {index}");
            string stateKey = $"Track/{_target?.ToString("N") ?? "none"}/{index}";

            string name = track.Name ?? string.Empty;
            ImGui.TextDisabled("名称");
            var nameDesc = new PropertyFieldDescriptor
            {
                Key = "track.name", Label = "名称", ValueType = typeof(string),
                Kind = PropertyFieldKind.String, MaxLength = 64,
            };
            var nameBinding = new DelegatePropertyBinding<string>(
                nameDesc, () => name, _ => { },
                executeCommitted: (_, after, _) => CommitTrackField(tracks, index, t => t.Name = after ?? string.Empty),
                commitPolicy: FieldCommitPolicy.ExecuteImmediate, stateTargetKey: stateKey + "/name");
            _propertyFields.Draw(nameBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = -1f,
                MaxLengthOverride = 64,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });

            // 目标节点
            var options = new List<(string Path, string Guid, string Label)>
            {
                (string.Empty, string.Empty, "（自身）"),
            };
            CollectNodePaths(_app.Document?.Root, string.Empty, options);
            string curGuid = track.TargetNodeGuid ?? string.Empty;
            string curPath = track.TargetNodePath ?? string.Empty;
            int nodeIndex = 0;
            bool found = false;
            for (int i = 0; i < options.Count; i++)
            {
                if (curGuid.Length > 0 && string.Equals(options[i].Guid, curGuid, StringComparison.Ordinal))
                { nodeIndex = i; found = true; break; }
                if (curGuid.Length == 0 && string.Equals(options[i].Path, curPath, StringComparison.Ordinal))
                { nodeIndex = i; found = true; break; }
            }
            if (!found && (curGuid.Length > 0 || curPath.Length > 0))
            {
                options.Add((curPath, curGuid, $"{curPath}（缺失）"));
                nodeIndex = options.Count - 1;
            }
            var nodeChoices = new List<PropertyChoice>(options.Count);
            for (int i = 0; i < options.Count; i++)
                nodeChoices.Add(new PropertyChoice(i.ToString(System.Globalization.CultureInfo.InvariantCulture), options[i].Label));
            ImGui.TextDisabled("目标节点");
            var nodeDesc = new PropertyFieldDescriptor
            {
                Key = "track.targetNode", Label = "目标节点", ValueType = typeof(string),
                Kind = PropertyFieldKind.Choice, Choices = nodeChoices,
            };
            var nodeBinding = new DelegatePropertyBinding<string>(
                nodeDesc, () => nodeIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => { },
                executeCommitted: (_, after, _) =>
                {
                    if (!int.TryParse(after, out int sel) || sel < 0 || sel >= options.Count) return;
                    var chosen = options[sel];
                    CommitTrackField(tracks, index, t =>
                    {
                        t.TargetNodeGuid = chosen.Guid;
                        t.TargetNodePath = chosen.Path;
                    });
                },
                commitPolicy: FieldCommitPolicy.ExecuteImmediate, stateTargetKey: stateKey + "/node");
            _propertyFields.Draw(nodeBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = -1f,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });

            bool targetsSelf = ReferenceEquals(player.ResolveTrackTargetNode(track), node);
            bool conflictNow = targetsSelf && occupied.Contains(track.Target);
            if (conflictNow)
            {
                ImGui.TextColored(new NumVec4(0.95f, 0.65f, 0.25f, 1f),
                    "该属性已被剪辑专属轨道占用：运行时普通轨道会被跳过；请改属性或编辑 .anim。");
            }

            // 剪辑占用的目标属性不再作为普通轨道候选（当前值保留显示，便于用户看到冲突来源）
            var targetCandidates = new List<TrackTarget>();
            var targetLabels = new List<string>();
            for (int i = 0; i < TargetValues.Length; i++)
            {
                var candidate = TargetValues[i];
                bool occupiedTarget = targetsSelf && occupied.Contains(candidate);
                if (occupiedTarget && candidate != track.Target) continue;
                targetCandidates.Add(candidate);
                targetLabels.Add(TargetNames[i] + (occupiedTarget ? "（剪辑占用）" : string.Empty));
            }
            int targetIdx = 0;
            for (int i = 0; i < targetCandidates.Count; i++)
                if (targetCandidates[i] == track.Target) { targetIdx = i; break; }
            var propChoices = new List<PropertyChoice>(targetCandidates.Count);
            for (int i = 0; i < targetCandidates.Count; i++)
                propChoices.Add(new PropertyChoice(i.ToString(System.Globalization.CultureInfo.InvariantCulture), targetLabels[i]));
            ImGui.TextDisabled("属性");
            var propDesc = new PropertyFieldDescriptor
            {
                Key = "track.targetProperty", Label = "属性", ValueType = typeof(string),
                Kind = PropertyFieldKind.Choice, Choices = propChoices,
            };
            var propBinding = new DelegatePropertyBinding<string>(
                propDesc, () => targetIdx.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => { },
                executeCommitted: (_, after, _) =>
                {
                    if (!int.TryParse(after, out int sel) || sel < 0 || sel >= targetCandidates.Count) return;
                    var newTarget = targetCandidates[sel];
                    bool blocked = targetsSelf && occupied.Contains(newTarget);
                    if (blocked)
                    {
                        Flash($"属性 {TrackTargetInfo.LabelOf(newTarget)} 已被剪辑占用，请直接编辑 .anim 剪辑。", false);
                    }
                    else
                    {
                        var targetNode = player.ResolveTrackTargetNode(track);
                        CommitTrackField(tracks, index, t => t.Retarget(newTarget, targetNode));
                        _selectedComponent = 0;
                    }
                },
                commitPolicy: FieldCommitPolicy.ExecuteImmediate, stateTargetKey: stateKey + "/property");
            _propertyFields.Draw(propBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = -1f,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });

            int wrapIdx = Array.IndexOf(WrapValues, track.WrapMode);
            if (wrapIdx < 0) wrapIdx = 0;
            var wrapChoices = new List<PropertyChoice>(WrapValues.Length);
            for (int i = 0; i < WrapValues.Length; i++)
                wrapChoices.Add(new PropertyChoice(i.ToString(System.Globalization.CultureInfo.InvariantCulture), WrapNames[i]));
            ImGui.TextDisabled("回绕");
            var wrapDesc = new PropertyFieldDescriptor
            {
                Key = "track.wrap", Label = "回绕", ValueType = typeof(string),
                Kind = PropertyFieldKind.Choice, Choices = wrapChoices,
            };
            var wrapBinding = new DelegatePropertyBinding<string>(
                wrapDesc, () => wrapIdx.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => { },
                executeCommitted: (_, after, _) =>
                {
                    if (!int.TryParse(after, out int sel) || sel < 0 || sel >= WrapValues.Length) return;
                    var w = WrapValues[sel];
                    CommitTrackField(tracks, index, t => t.WrapMode = w);
                },
                commitPolicy: FieldCommitPolicy.ExecuteImmediate, stateTargetKey: stateKey + "/wrap");
            _propertyFields.Draw(wrapBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = 120f,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGui.SameLine();
            var enabledDesc = new PropertyFieldDescriptor
            {
                Key = "track.enabled", Label = "启用", ValueType = typeof(bool),
                Kind = PropertyFieldKind.Bool,
            };
            var enabledBinding = new DelegatePropertyBinding<bool>(
                enabledDesc, () => track.Enabled, _ => { },
                executeCommitted: (_, after, _) => CommitTrackField(tracks, index, t => t.Enabled = after),
                commitPolicy: FieldCommitPolicy.ExecuteImmediate, stateTargetKey: stateKey + "/enabled");
            _propertyFields.Draw(enabledBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                InlineCheckboxLabel = "启用",
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
        }

        private void DrawCurve(TrackPlayer player, List<TrackSpec> tracks, int trackIndex)
        {
            var track = tracks[trackIndex];
            if (track == null) return;

            var type = TrackTargetInfo.TypeOf(track.Target);
            int compCount = ComponentCount(type);
            if (_selectedComponent >= compCount) _selectedComponent = 0;

            ImGui.Separator();
            ImGui.TextDisabled($"曲线 {TypeLabel(type)}：");
            for (int c = 0; c < compCount; c++)
            {
                ImGui.SameLine();
                ImGui.TextColored(CurveColor(c), ComponentName(type, c));
            }

            var keys = track.Keyframes ?? new List<TrackKeyframeSpec>();
            bool draggingThisTrack = _dragTrack == trackIndex && _dragKey >= 0 && _draftTracks != null;
            float duration = Math.Max(0.1f, keys.Count == 0 ? 1f : keys.Max(k => k?.Time ?? 0f));
            float min, max;
            if (draggingThisTrack)
            {
                // 拖拽期间固定 Y 轴：否则改一个分量的值会改变全局 min/max，
                // 另一条分量曲线会因重标定而上下"自己动"（用户报告的现象之一）。
                min = _dragMin;
                max = _dragMax;
            }
            else
            {
                min = float.MaxValue;
                max = float.MinValue;
                foreach (var k in keys)
                {
                    if (k == null) continue;
                    for (int c = 0; c < compCount; c++)
                    {
                        float v = DisplayComponent(k, c, type);
                        min = Math.Min(min, v);
                        max = Math.Max(max, v);
                    }
                }
                if (keys.Count == 0) { min = 0f; max = 1f; }
                if (MathF.Abs(max - min) < 1e-4f) { min -= 1f; max += 1f; }
                float pad = (max - min) * 0.12f;
                min -= pad; max += pad;
            }

            var avail = ImGui.GetContentRegionAvail();
            var size = new NumVec2(Math.Max(120f, avail.X), 220f);
            var origin = ImGui.GetCursorScreenPos();
            ImGui.InvisibleButton("##curve_canvas", size);
            bool hovered = ImGui.IsItemHovered();
            var dl = ImGui.GetWindowDrawList();

            var bg = ImGui.GetColorU32(new NumVec4(0.08f, 0.09f, 0.12f, 1f));
            var border = ImGui.GetColorU32(new NumVec4(0.30f, 0.33f, 0.40f, 1f));
            var grid = ImGui.GetColorU32(new NumVec4(0.18f, 0.20f, 0.25f, 1f));
            dl.AddRectFilled(origin, origin + size, bg);
            dl.AddRect(origin, origin + size, border);

            float x0 = origin.X + 6f, y0 = origin.Y + 8f;
            float w = size.X - 12f, h = size.Y - 22f;
            for (int i = 0; i <= 4; i++)
            {
                float x = x0 + w * i / 4f;
                dl.AddLine(new NumVec2(x, y0), new NumVec2(x, y0 + h), grid);
            }

            NumVec2 ToScreen(float t, float v)
                => new(x0 + Math.Clamp(t / duration, 0f, 1f) * w,
                       y0 + (1f - Math.Clamp((v - min) / (max - min), 0f, 1f)) * h);

            // 每个分量一条曲线（首尾水平延伸；段间按左侧关键帧 Ease 采样）
            for (int c = 0; c < compCount; c++)
            {
                uint color = ImGui.GetColorU32(CurveColor(c));
                var ordered = keys.Where(k => k != null).OrderBy(k => k.Time).ToList();
                if (ordered.Count == 0) continue;

                dl.AddLine(ToScreen(0f, DisplayComponent(ordered[0], c, type)),
                    ToScreen(ordered[0].Time, DisplayComponent(ordered[0], c, type)), color, 1.6f);
                for (int s = 0; s + 1 < ordered.Count; s++)
                {
                    var a = ordered[s];
                    var b = ordered[s + 1];
                    float va = DisplayComponent(a, c, type);
                    float vb = DisplayComponent(b, c, type);
                    var prev = ToScreen(a.Time, va);
                    for (int j = 1; j <= 20; j++)
                    {
                        float u = j / 20f;
                        float eased = Easing.Evaluate(a.Ease, u);
                        var p = ToScreen(MathHelper.Lerp(a.Time, b.Time, u), MathHelper.Lerp(va, vb, eased));
                        dl.AddLine(prev, p, color, 1.6f);
                        prev = p;
                    }
                }
                var last = ordered[^1];
                dl.AddLine(ToScreen(last.Time, DisplayComponent(last, c, type)),
                    ToScreen(duration, DisplayComponent(last, c, type)), color, 1.6f);
            }

            // 关键帧点：同一关键帧的所有分量点都高亮，拖拽分量有外圈
            for (int i = 0; i < keys.Count; i++)
            {
                var k = keys[i];
                if (k == null) continue;
                for (int c = 0; c < compCount; c++)
                {
                    var p = ToScreen(k.Time, DisplayComponent(k, c, type));
                    bool keySel = i == _selectedKey;
                    bool pointSel = keySel && c == _selectedComponent;
                    uint fill = pointSel
                        ? ImGui.GetColorU32(new NumVec4(1f, 0.82f, 0.35f, 1f))
                        : ImGui.GetColorU32(CurveColor(c));
                    dl.AddCircleFilled(p, pointSel ? 5.5f : 4f, fill);
                    if (pointSel)
                        dl.AddCircle(p, 7f, ImGui.GetColorU32(new NumVec4(1f, 0.82f, 0.35f, 1f)));
                    else if (keySel)
                        dl.AddCircle(p, 6f, fill);
                }
            }

            // 轴文字
            dl.AddText(new NumVec2(origin.X + 6f, origin.Y + size.Y - 18f), 0xFF9AA4B5, "0");
            dl.AddText(new NumVec2(origin.X + size.X - 40f, origin.Y + size.Y - 18f), 0xFF9AA4B5, $"{duration:0.##}s");
            dl.AddText(new NumVec2(origin.X + 6f, origin.Y + 2f), 0xFF9AA4B5, $"{max:0.##}");
            dl.AddText(new NumVec2(origin.X + 6f, y0 + h - 14f), 0xFF9AA4B5, $"{min:0.##}");

            // 拖动：在全部 分量×关键帧 点里找最近点
            var mouse = ImGui.GetIO().MousePos;
            if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && keys.Count > 0)
            {
                int hitKey = -1, hitComp = -1;
                float best = 10f * 10f;
                for (int i = 0; i < keys.Count; i++)
                {
                    if (keys[i] == null) continue;
                    for (int c = 0; c < compCount; c++)
                    {
                        var p = ToScreen(keys[i].Time, DisplayComponent(keys[i], c, type));
                        float dx = mouse.X - p.X, dy = mouse.Y - p.Y;
                        float d = dx * dx + dy * dy;
                        if (d < best) { best = d; hitKey = i; hitComp = c; }
                    }
                }
                if (hitKey >= 0)
                {
                    _selectedKey = hitKey;
                    _selectedComponent = hitComp;
                    _dragTrack = trackIndex;
                    _dragKey = hitKey;
                    _dragDur = duration;
                    _dragMin = min;
                    _dragMax = max;
                    _draftTracks = CloneTracks(tracks);
                }
            }

            if (_dragTrack == trackIndex && _dragKey >= 0 && ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                if (_draftTracks == null) _draftTracks = CloneTracks(tracks);
                var draft = _draftTracks;
                if (trackIndex < draft.Count && draft[trackIndex]?.Keyframes != null
                    && _dragKey < draft[trackIndex].Keyframes.Count
                    && draft[trackIndex].Keyframes[_dragKey] != null)
                {
                    float t = Math.Clamp((mouse.X - x0) / Math.Max(1f, w) * _dragDur, 0f, _dragDur);
                    float v = _dragMin + (1f - Math.Clamp((mouse.Y - y0) / Math.Max(1f, h), 0f, 1f))
                                           * (_dragMax - _dragMin);
                    var k = draft[trackIndex].Keyframes[_dragKey];
                    k.Time = t;
                    SetComponent(k, _selectedComponent, v);
                }
            }
            else if (_dragTrack >= 0 && _dragKey >= 0 && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                if (_draftTracks != null) CommitTracks(_draftTracks, "拖动关键帧");
                _draftTracks = null;
                _dragTrack = -1;
                _dragKey = -1;
            }
        }

        private void DrawKeyframeFields(List<TrackSpec> tracks, int trackIndex)
        {
            var track = tracks[trackIndex];
            if (track?.Keyframes == null || track.Keyframes.Count == 0)
            {
                if (ImGui.Button("+ 在当前时间加关键帧"))
                    AddKeyframeAtCurrent(tracks, trackIndex);
                return;
            }
            if (_selectedKey >= track.Keyframes.Count) _selectedKey = track.Keyframes.Count - 1;
            if (_selectedKey < 0) _selectedKey = 0;

            var k = track.Keyframes[_selectedKey];
            if (k == null) return;

            ImGui.Separator();
            ImGui.Text($"关键帧 {_selectedKey}");
            string stateKey = $"Track/{_target?.ToString("N") ?? "none"}/{trackIndex}/key/{_selectedKey}";

            ImGui.TextDisabled("时间（秒）");
            var timeDesc = new PropertyFieldDescriptor
            {
                Key = "track.keyTime", Label = "时间（秒）", ValueType = typeof(float),
                Kind = PropertyFieldKind.Float, Min = 0, Max = 600, Step = 0.02,
            };
            var timeBinding = new DelegatePropertyBinding<float>(
                timeDesc, () => k.Time, _ => { },
                executeCommitted: (_, after, _) =>
                    CommitKeyframeField(tracks, trackIndex, _selectedKey, x => x.Time = Math.Max(0f, after)),
                commitPolicy: FieldCommitPolicy.ExecuteImmediate, stateTargetKey: stateKey + "/time");
            _propertyFields.Draw(timeBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = 110f,
                NumericMode = NumericFieldMode.Drag,
                NumericStepOverride = 0.02,
                FormatOverride = "%.3f",
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });

            var type = TrackTargetInfo.TypeOf(track.Target);
            int compCount = ComponentCount(type);
            if (_selectedComponent >= compCount) _selectedComponent = 0;

            // 值按完整类型编辑（float / Vector2 / Vector3 / Vector4 / Color），不再拆成 X/Y 选项
            ImGui.TextDisabled($"值（{TypeLabel(type)}）");
            switch (type)
            {
                case TrackValueType.Float:
                {
                    var valueDesc = new PropertyFieldDescriptor
                    {
                        Key = "track.keyValue", Label = "值", ValueType = typeof(float),
                        Kind = PropertyFieldKind.Float, Min = 0, Max = 0, Step = 0.01,
                    };
                    var valueBinding = new DelegatePropertyBinding<float>(
                        valueDesc, () => k.X, _ => { },
                        executeCommitted: (_, after, _) =>
                            CommitKeyframeField(tracks, trackIndex, _selectedKey, x => x.X = after),
                        commitPolicy: FieldCommitPolicy.ExecuteImmediate, stateTargetKey: stateKey + "/value");
                    _propertyFields.Draw(valueBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = 150f,
                        NumericMode = NumericFieldMode.Drag,
                        NumericStepOverride = 0.01,
                        FormatOverride = "%.3f",
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case TrackValueType.Vector2:
                {
                    var valueDesc = new PropertyFieldDescriptor
                    {
                        Key = "track.keyValue", Label = "值", ValueType = typeof(NumVec2),
                        Kind = PropertyFieldKind.Vector2, Min = 0, Max = 0,
                    };
                    var valueBinding = new DelegatePropertyBinding<NumVec2>(
                        valueDesc, () => new NumVec2(k.X, k.Y), _ => { },
                        executeCommitted: (_, after, _) => CommitKeyframeField(tracks, trackIndex, _selectedKey, x =>
                        {
                            x.X = after.X;
                            x.Y = after.Y;
                        }),
                        commitPolicy: FieldCommitPolicy.ExecuteImmediate, stateTargetKey: stateKey + "/value");
                    _propertyFields.Draw(valueBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = 220f,
                        VectorLayout = VectorRowLayout.NativeDragN,
                        VectorStepOverride = 0.01,
                        VectorFormatOverride = "%.3f",
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case TrackValueType.Vector3:
                {
                    var valueDesc = new PropertyFieldDescriptor
                    {
                        Key = "track.keyValue", Label = "值", ValueType = typeof(NumVec3),
                        Kind = PropertyFieldKind.Vector3, Min = 0, Max = 0,
                    };
                    var valueBinding = new DelegatePropertyBinding<NumVec3>(
                        valueDesc, () => new NumVec3(k.X, k.Y, k.Z), _ => { },
                        executeCommitted: (_, after, _) => CommitKeyframeField(tracks, trackIndex, _selectedKey, x =>
                        {
                            x.X = after.X;
                            x.Y = after.Y;
                            x.Z = after.Z;
                        }),
                        commitPolicy: FieldCommitPolicy.ExecuteImmediate, stateTargetKey: stateKey + "/value");
                    _propertyFields.Draw(valueBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = 280f,
                        VectorLayout = VectorRowLayout.NativeDragN,
                        VectorStepOverride = 0.01,
                        VectorFormatOverride = "%.3f",
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case TrackValueType.Vector4:
                {
                    var valueDesc = new PropertyFieldDescriptor
                    {
                        Key = "track.keyValue", Label = "值", ValueType = typeof(NumVec4),
                        Kind = PropertyFieldKind.Vector4, Min = 0, Max = 0,
                    };
                    var valueBinding = new DelegatePropertyBinding<NumVec4>(
                        valueDesc, () => new NumVec4(k.X, k.Y, k.Z, k.W), _ => { },
                        executeCommitted: (_, after, _) => CommitKeyframeField(tracks, trackIndex, _selectedKey, x =>
                        {
                            x.X = after.X;
                            x.Y = after.Y;
                            x.Z = after.Z;
                            x.W = after.W;
                        }),
                        commitPolicy: FieldCommitPolicy.ExecuteImmediate, stateTargetKey: stateKey + "/value");
                    _propertyFields.Draw(valueBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = -1f,
                        VectorLayout = VectorRowLayout.NativeDragN,
                        VectorStepOverride = 0.01,
                        VectorFormatOverride = "%.3f",
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                default: // Color
                {
                    var valueDesc = new PropertyFieldDescriptor
                    {
                        Key = "track.keyColor", Label = "值", ValueType = typeof(NumVec4),
                        Kind = PropertyFieldKind.Color,
                    };
                    var valueBinding = new DelegatePropertyBinding<NumVec4>(
                        valueDesc,
                        () => new NumVec4(Math.Clamp(k.X, 0f, 1f), Math.Clamp(k.Y, 0f, 1f),
                            Math.Clamp(k.Z, 0f, 1f), Math.Clamp(k.W, 0f, 1f)),
                        _ => { },
                        executeCommitted: (_, after, _) => CommitKeyframeField(tracks, trackIndex, _selectedKey, x =>
                        {
                            x.X = after.X;
                            x.Y = after.Y;
                            x.Z = after.Z;
                            x.W = after.W;
                        }),
                        commitPolicy: FieldCommitPolicy.ExecuteImmediate, stateTargetKey: stateKey + "/color");
                    _propertyFields.Draw(valueBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = -1f,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
            }

            ImGui.TextDisabled("缓动");
            var easeDesc = new PropertyFieldDescriptor
            {
                Key = "track.keyEase", Label = "缓动", ValueType = typeof(EaseType),
                Kind = PropertyFieldKind.Enum, EnumType = typeof(EaseType),
            };
            var easeBinding = new DelegatePropertyBinding<EaseType>(
                easeDesc, () => k.Ease, _ => { },
                executeCommitted: (_, after, _) =>
                    CommitKeyframeField(tracks, trackIndex, _selectedKey, x => x.Ease = after),
                commitPolicy: FieldCommitPolicy.ExecuteImmediate, stateTargetKey: stateKey + "/ease");
            _propertyFields.Draw(easeBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = 130f,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGui.SameLine();
            if (ImGui.SmallButton("删除关键帧"))
            {
                var copy = CloneTracks(tracks);
                copy[trackIndex].Keyframes.RemoveAt(_selectedKey);
                CommitTracks(copy, "删除关键帧");
                _selectedKey = Math.Min(_selectedKey, copy[trackIndex].Keyframes.Count - 1);
                return;
            }
            ImGui.SameLine();
            if (ImGui.Button("+ 当前时间加帧"))
                AddKeyframeAtCurrent(tracks, trackIndex);
        }

        private void AddKeyframeAtCurrent(List<TrackSpec> tracks, int trackIndex)
        {
            var copy = CloneTracks(tracks);
            var track = copy[trackIndex];
            float time = Math.Clamp(_time, 0f, Math.Max(0.1f, TracksDuration(copy)));
            // 优先记录"当前轨道在该时刻的值"，避免新帧把节点拉回 0/默认色；无关键帧时给安全默认。
            var evaluated = track.EvaluateAt(time);
            var kf = TrackKeyframeSpec.CreateDefault(track.Target, time);
            if (evaluated != null) kf.SetArray(track.Target, evaluated);
            track.Keyframes.Add(kf);
            CommitTracks(copy, "添加关键帧");
            _selectedKey = track.Keyframes.Count - 1;
        }

        // ==================== 提交 ====================

        private List<TrackSpec> CurrentTracks(TrackPlayer player)
        {
            if (_draftTracks != null) return _draftTracks;
            if (_target.HasValue)
            {
                var value = _app.GetProperty(_target.Value, TargetType, TracksProperty) as List<TrackSpec>;
                if (value != null) return value;
            }
            return player.Tracks ?? new List<TrackSpec>();
        }

        private void CommitTracks(List<TrackSpec> tracks, string action)
        {
            if (!_target.HasValue) return;
            _app.SetProperty(_target.Value, TargetType, TracksProperty, tracks);
            Flash($"已提交：{action}", true);
        }

        private void CommitTrackField(List<TrackSpec> tracks, int index, Action<TrackSpec> edit)
        {
            var copy = CloneTracks(tracks);
            if (index < 0 || index >= copy.Count || copy[index] == null) return;
            edit(copy[index]);
            CommitTracks(copy, "修改轨道");
        }

        private void CommitKeyframeField(List<TrackSpec> tracks, int trackIndex, int keyIndex,
            Action<TrackKeyframeSpec> edit)
        {
            var copy = CloneTracks(tracks);
            if (trackIndex < 0 || trackIndex >= copy.Count || copy[trackIndex]?.Keyframes == null) return;
            var keys = copy[trackIndex].Keyframes;
            if (keyIndex < 0 || keyIndex >= keys.Count || keys[keyIndex] == null) return;
            edit(keys[keyIndex]);
            CommitTracks(copy, "修改关键帧");
        }

        private static List<TrackSpec> CloneTracks(List<TrackSpec> source)
        {
            var copy = new List<TrackSpec>(source?.Count ?? 0);
            if (source == null) return copy;
            foreach (var t in source)
            {
                if (t == null) { copy.Add(null!); continue; }
                var c = new TrackSpec
                {
                    Name = t.Name,
                    TargetNodePath = t.TargetNodePath,
                    TargetNodeGuid = t.TargetNodeGuid,
                    Target = t.Target,
                    WrapMode = t.WrapMode,
                    Enabled = t.Enabled,
                    Keyframes = new List<TrackKeyframeSpec>(),
                };
                if (t.Keyframes != null)
                {
                    foreach (var k in t.Keyframes)
                    {
                        if (k == null) { c.Keyframes.Add(null!); continue; }
                        c.Keyframes.Add(new TrackKeyframeSpec
                        {
                            Time = k.Time, X = k.X, Y = k.Y, Z = k.Z, W = k.W, Ease = k.Ease,
                        });
                    }
                }
                copy.Add(c);
            }
            return copy;
        }

        // ==================== 工具 ====================

        private Node? FindLiveNode(Guid? guid)
        {
            if (!guid.HasValue) return null;
            var scene = _app.EditScene;
            if (scene == null) return null;
            foreach (var n in Scene.EnumerateAllNodesRecursive(scene))
                if (n.Guid == guid.Value) return n;
            return null;
        }

        private static float TracksDuration(List<TrackSpec> tracks)
        {
            float d = 0f;
            foreach (var t in tracks)
            {
                if (t?.Keyframes == null) continue;
                foreach (var k in t.Keyframes)
                    if (k != null && k.Time > d) d = k.Time;
            }
            return d;
        }

        private static int ComponentCount(TrackValueType type) => type switch
        {
            TrackValueType.Vector2 => 2,
            TrackValueType.Vector3 => 3,
            TrackValueType.Vector4 or TrackValueType.Color => 4,
            _ => 1,
        };

        private static string TypeLabel(TrackValueType type) => type switch
        {
            TrackValueType.Vector2 => "Vector2",
            TrackValueType.Vector3 => "Vector3",
            TrackValueType.Vector4 => "Vector4",
            TrackValueType.Color => "Color",
            _ => "float",
        };

        private static string ComponentName(TrackValueType type, int component) => type switch
        {
            TrackValueType.Vector2 => component == 0 ? "X" : "Y",
            TrackValueType.Vector3 => component switch { 0 => "X", 1 => "Y", _ => "Z" },
            TrackValueType.Vector4 => component switch { 0 => "X", 1 => "Y", 2 => "Z", _ => "W" },
            TrackValueType.Color => component switch { 0 => "R", 1 => "G", 2 => "B", _ => "A" },
            _ => "值",
        };

        private static NumVec4 CurveColor(int component) => component switch
        {
            1 => new NumVec4(0.45f, 0.85f, 0.45f, 1f),   // Y / G
            2 => new NumVec4(0.35f, 0.65f, 0.95f, 1f),   // Z / B
            3 => new NumVec4(0.95f, 0.82f, 0.35f, 1f),   // W / A
            _ => new NumVec4(0.95f, 0.35f, 0.35f, 1f),   // X / R
        };

        private static float DisplayComponent(TrackKeyframeSpec k, int component, TrackValueType type)
        {
            float v = ComponentOf(k, component);
            return type == TrackValueType.Color ? Math.Clamp(v, 0f, 1f) : v;
        }

        private static float ComponentOf(TrackKeyframeSpec k, int component) => component switch
        {
            1 => k.Y,
            2 => k.Z,
            3 => k.W,
            _ => k.X,
        };

        private static void SetComponent(TrackKeyframeSpec k, int component, float value)
        {
            switch (component)
            {
                case 1: k.Y = value; break;
                case 2: k.Z = value; break;
                case 3: k.W = value; break;
                default: k.X = value; break;
            }
        }

        private static void CollectNodePaths(SceneNodeData? data, string prefix,
            List<(string Path, string Guid, string Label)> into)
        {
            if (data?.Children == null) return;
            foreach (var child in data.Children)
            {
                if (child == null) continue;
                string name = string.IsNullOrEmpty(child.Name) ? "(未命名)" : child.Name;
                string path = string.IsNullOrEmpty(prefix) ? name : prefix + "/" + name;
                string guid = child.Guid.ToString();
                into.Add((path, guid, path));
                CollectNodePaths(child, path, into);
            }
        }
    }
}
