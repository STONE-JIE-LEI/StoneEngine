using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Animation;
using StoneEngine.Editor.UI.PropertyEditors;
using StoneEngine.Particles;
using StoneEngine.SceneAssets;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using NumVec2 = System.Numerics.Vector2;
using NumVec4 = System.Numerics.Vector4;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// <b>粒子编辑器</b>（M3）：面向选中节点上的 <see cref="ParticleSystem"/> 的发射器创作面板。
    /// <para>
    /// 职责：
    /// <list type="bullet">
    /// <item>发射器增删/复制/排序；从 <see cref="ParticlePresets"/> 一键添加火焰/烟雾/雨等预设；</item>
    /// <item>发射率/形状/速度/寿命/尺寸/颜色/纹理等参数的可视化编辑；</item>
    /// <item>生命周期曲线（尺寸倍率/速度倍率/旋转偏移）与颜色渐变的关键帧编辑；</item>
    /// <item><b>面板内独立预览</b>：选中的发射器在专属 RenderTarget 里实时模拟/绘制，
    ///   与场景视口互不影响（场景视口只显示真实组件）；</item>
    /// <item>预览控制：暂停/继续、单次爆发、清除、存活统计；</item>
    /// <item>缺失纹理提示（构建预检同源判据：<c>assets.json</c> 里没有该名字）。</item>
    /// </list>
    /// </para>
    /// <para>
    /// <b>提交语义</b>：所有修改都写回 <c>ParticleSystem.EmitterData</c> 这一个场景属性
    /// （<see cref="EditorApp.SetProperty"/>）⇒ 与检查器/撤销栈/场景落盘共用同一条通路；
    /// 运行时发射器由该属性的 setter 按索引同步，数量不变时保留粒子缓冲（调参不会清空正在飞的粒子）。
    /// </para>
    /// </summary>
    public sealed class ParticleEditorPanel
    {
        /// <summary>可序列化发射器投影的属性名（与 <see cref="ParticleSystem.EmitterData"/> 同名）。</summary>
        public const string EmitterDataProperty = nameof(ParticleSystem.EmitterData);

        private readonly EditorApp _app;
        private readonly PropertyFieldHost _propertyFields;
        private bool _open;
        private Guid? _target;
        private int _selected;
        private int _presetIndex;

        // 曲线拖拽状态（-1 = 未拖拽；曲线编号 0=尺寸 1=速度 2=旋转）
        private int _dragCurve = -1;
        private int _dragKey = -1;
        private int _dragGradientKey = -1;

        private string? _status;
        private bool _statusOk = true;
        private double _statusUntil;
        /// <summary>被本面板暂停的系统（切换目标/关闭面板时负责恢复，避免留下"永远冻结"的编辑场景）。</summary>
        private ParticleSystem? _pausedSystem;

        // ===== 面板内预览（独立于场景视口）=====
        /// <summary>预览专用粒子系统（只挂选中发射器的一份克隆，不进场景、不参与全局预算）。</summary>
        private readonly ParticleSystem _previewSystem = new() { Enabled = true };
        private RenderTarget2D? _previewTarget;
        private nint _previewTexId;
        private SpriteBatch? _previewBatch;
        private int _previewWidth;
        private int _previewHeight;
        /// <summary>选中发射器数据变了（选择/编辑/撤销）⇒ 下帧把配置拷入预览系统。</summary>
        private bool _previewDirty = true;
        private Guid? _previewAppliedNode;
        private int _previewAppliedIndex = -1;

        public ParticleEditorPanel(EditorApp app)
        {
            _app = app;
            _propertyFields = new PropertyFieldHost(
                "ParticleEditor",
                PropertyDrawerRegistry.CreateDefault(),
                new EditorPropertyEditorServices(app));
        }

        /// <summary>面板是否打开。</summary>
        public bool IsOpen => _open;

        /// <summary>当前编辑的目标节点（null = 未指定）。</summary>
        public Guid? TargetNode => _target;

        /// <summary>打开面板（默认跟随当前选中节点）。</summary>
        /// <param name="nodeGuid">目标节点；null = 当前选中节点。</param>
        /// <param name="emitterIndex">要选中的发射器索引（越界时下一帧自动收敛）。</param>
        public void Open(Guid? nodeGuid = null, int emitterIndex = 0)
        {
            _open = true;
            _target = nodeGuid ?? _app.SelectedNodeGuid;
            _selected = Math.Max(0, emitterIndex);
            _previewDirty = true;
        }

        /// <summary>
        /// 新建粒子发射器：打开面板 → 确保选中节点有 <see cref="ParticleSystem"/> → 追加一个空白发射器。
        /// <para>与面板内「+ 空白」同源；一次 SetProperty 可撤销。无选中节点/添加组件失败返回 false。</para>
        /// </summary>
        public bool OpenNewEmitter()
        {
            if (_app.SelectedNodeGuid is not Guid guid)
            {
                SetStatus("先选中一个节点，再新建粒子发射器。", false);
                return false;
            }
            _open = true;
            _target = guid;
            _selected = 0;
            _previewDirty = true;
            string typeKey = SceneComponentRegistry.DefaultKey(typeof(ParticleSystem));
            var liveNode = _app.FindLiveNode(guid);
            if (liveNode == null)
            {
                SetStatus("目标节点不存在，无法新建粒子发射器。", false);
                return false;
            }
            if (liveNode.GetComponent<ParticleSystem>() == null && !_app.AddComponent(guid, typeKey))
            {
                SetStatus("添加 ParticleSystem 失败（组件注册表里没有该类型？）。", false);
                return false;
            }
            List<ParticleEmitterData> data = ReadEmitterList(guid, typeKey);
            data.Add(new ParticleEmitterData());
            _selected = data.Count - 1;
            Commit(guid, typeKey, data, "新建粒子发射器");
            SetStatus("已新建粒子发射器（空白，参数在右侧编辑）。", true);
            return true;
        }

        /// <summary>关闭面板（不改变场景数据）。</summary>
        public void Close()
        {
            if (_pausedSystem != null)
            {
                _pausedSystem.PreviewPaused = false;
                _pausedSystem = null;
            }
            DisposePreview();
            _open = false;
        }

        /// <summary>释放预览用 RT / SpriteBatch / ImGui 纹理句柄。</summary>
        private void DisposePreview()
        {
            if (_previewTexId != 0)
            {
                _app.ImGui?.UnregisterTexture(_previewTexId);
                _previewTexId = 0;
            }
            _previewTarget?.Dispose();
            _previewTarget = null;
            _previewBatch?.Dispose();
            _previewBatch = null;
            _previewWidth = _previewHeight = 0;
            _previewSystem.Clear();
        }

        /// <summary>自检冒烟：强制选中第 <paramref name="index"/> 个发射器。</summary>
        public void SelfCheckSelectEmitter(int index)
        {
            _selected = Math.Max(0, index);
            _previewDirty = true;
        }

        /// <summary>自检：面板内预览是否已真正渲染出至少一个粒子（覆盖 RT/SpriteBatch 链路）。</summary>
        public bool PreviewHasRenderedParticles { get; private set; }

        /// <summary>自检：预览 RT 是否已创建并注册为 ImGui 纹理。</summary>
        public bool PreviewTextureReady => _previewTexId != 0;

        /// <summary>当前预览系统的存活粒子数（自检用）。</summary>
        public int PreviewActiveCount => _previewSystem.ActiveCount;

        /// <summary>每帧绘制（由 <see cref="EditorUi.Draw"/> 调用）。</summary>
        public void Draw()
        {
            if (!_open) return;
            ImGuiNET.ImGui.SetNextWindowSize(new NumVec2(780f, 700f), ImGuiCond.FirstUseEver);
            bool open = _open;
            if (!ImGuiNET.ImGui.Begin("粒子编辑器", ref open))
            {
                ImGuiNET.ImGui.End();
                if (!open) _open = false;
                return;
            }
            try
            {
                DrawBody();
            }
            catch (Exception ex)
            {
                ImGuiNET.ImGui.TextColored(new NumVec4(1f, 0.45f, 0.35f, 1f),
                    "粒子编辑器绘制异常：" + ex.Message);
                StoneEngine.Core.DebugLog.Error("[粒子编辑器] 绘制异常", ex);
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) Close();   // 走 Close：顺带恢复被本面板暂停的预览
            }
        }

        private void DrawBody()
        {
            Guid? target = ResolveTarget();
            if (target is not Guid guid)
            {
                ImGuiNET.ImGui.TextDisabled("未选中节点");
                return;
            }

            string typeKey = SceneComponentRegistry.DefaultKey(typeof(ParticleSystem));
            var liveNode = _app.FindLiveNode(guid);
            var system = liveNode?.Components.GetAll<ParticleSystem>().FirstOrDefault();

            // —— 目标行 ——
            ImGuiNET.ImGui.TextUnformatted("目标节点：");
            ImGuiNET.ImGui.SameLine();
            if (liveNode != null)
                ImGuiNET.ImGui.TextColored(new NumVec4(0.6f, 0.85f, 1f, 1f), liveNode.Name);
            else
                ImGuiNET.ImGui.TextDisabled("（实况节点不存在）");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("使用选中节点"))
                _target = _app.SelectedNodeGuid;

            if (system == null)
            {
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("添加粒子系统"))
                {
                    if (_app.AddComponent(guid, typeKey)) _selected = 0;
                    else SetStatus("添加 ParticleSystem 失败（组件注册表里没有该类型？）", false);
                }
                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.TextDisabled("无 ParticleSystem 组件");
                return;
            }

            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled($"（{system.EmitterCount} 个发射器 / 存活 {system.ActiveCount}）");
            ImGuiNET.ImGui.Separator();

            // 切换/关闭目标时，别把上一个系统永远留在暂停态（否则场景里的粒子会莫名静止）。
            if (_pausedSystem != null && !ReferenceEquals(_pausedSystem, system))
            {
                _pausedSystem.PreviewPaused = false;
                _pausedSystem = null;
            }

            DrawPreviewBar(system);
            ImGuiNET.ImGui.Separator();

            var data = ReadEmitterList(guid, typeKey);
            if (_selected >= data.Count) _selected = data.Count - 1;
            if (_selected < 0) _selected = 0;
            // 手写/旧 JSON 可能出现 null 元素：补成默认配置，避免面板绘制 NRE。
            for (int i = 0; i < data.Count; i++) data[i] ??= new ParticleEmitterData();

            // 面板内独立预览（选中发射器），避免用户只能去场景视口看效果。
            DrawPreviewCanvas(guid, typeKey, data, system);
            ImGuiNET.ImGui.Separator();

            float footer = ImGuiNET.ImGui.GetFrameHeightWithSpacing() + 6f;
            float bodyHeight = MathF.Max(180f, ImGuiNET.ImGui.GetContentRegionAvail().Y - footer);

            // —— 左：发射器列表 ——
            ImGuiNET.ImGui.BeginChild("##particle_emitters", new NumVec2(240f, bodyHeight),
                ImGuiChildFlags.Borders);
            DrawEmitterList(guid, typeKey, data);
            ImGuiNET.ImGui.EndChild();

            ImGuiNET.ImGui.SameLine();

            // —— 右：选中发射器参数 ——
            ImGuiNET.ImGui.BeginChild("##particle_detail", new NumVec2(0f, bodyHeight),
                ImGuiChildFlags.Borders);
            if (data.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("无发射器");
            }
            else
            {
                DrawEmitterDetail(guid, typeKey, data, data[_selected]);
            }
            ImGuiNET.ImGui.EndChild();

            DrawStatusLine();
        }

        private Guid? ResolveTarget()
        {
            if (_target is Guid t && _app.FindLiveNode(t) != null) return t;
            if (_app.SelectedNodeGuid is Guid selected) { _target = selected; return selected; }
            return null;
        }

        private void SetStatus(string message, bool ok)
        {
            _status = message;
            _statusOk = ok;
            _statusUntil = ImGuiNET.ImGui.GetTime() + 3.0;
        }

        private void DrawStatusLine()
        {
            if (_status == null) return;
            if (ImGuiNET.ImGui.GetTime() > _statusUntil) { _status = null; return; }
            ImGuiNET.ImGui.TextColored(
                _statusOk ? new NumVec4(0.45f, 0.95f, 0.55f, 1f) : new NumVec4(1f, 0.55f, 0.35f, 1f),
                _status);
        }

        // ==================== 预览控制 ====================

        private void DrawPreviewBar(ParticleSystem system)
        {
            if (ImGuiNET.ImGui.Button(system.PreviewPaused ? "继续预览" : "暂停预览"))
            {
                system.PreviewPaused = !system.PreviewPaused;
                _pausedSystem = system.PreviewPaused ? system : null;
                SetStatus(system.PreviewPaused ? "预览已暂停（爆发/清除仍可用）" : "预览已继续", true);
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("爆发一次"))
            {
                system.Burst();
                _previewSystem.BurstPreview();   // 面板内预览也立刻爆发（两处一致）
                SetStatus($"已爆发：存活 {system.ActiveCount} 个粒子", true);
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("清除粒子"))
            {
                system.Clear();
                _previewSystem.Clear();
                SetStatus("已清除全部存活粒子", true);
            }

            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("|");
            ImGuiNET.ImGui.SameLine();
            var world = ParticleWorld.Instance;
            if (world == null)
            {
                ImGuiNET.ImGui.TextDisabled("全局粒子系统未初始化（脚本/预览中不可用）");
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled(
                    $"全局：启用={world.ParticlesEnabled} 倍率={world.EmissionScale:0.##} " +
                    $"上限={(world.MaxTotalParticles == 0 ? "不限" : world.MaxTotalParticles.ToString())} " +
                    $"总存活={world.ActiveParticleCount}");
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("引擎设置…"))
                    _app.Flags.ShowEngineSettings = true;
            }
        }

        // ==================== 面板内预览 ====================

        /// <summary>
        /// 面板内独立预览：把选中发射器克隆进 <see cref="_previewSystem"/>，在专属 RT 里模拟 + 绘制。
        /// <para>
        /// 为什么不直接看场景视口：场景里只有真实组件，且相机/遮挡/全局粒子上限都会干扰；
        /// 这里固定取景、独立预算，调曲线/渐变时能立刻看到该发射器本身的效果。
        /// </para>
        /// </summary>
        private void DrawPreviewCanvas(Guid guid, string typeKey, List<ParticleEmitterData> data,
            ParticleSystem system)
        {
            if (data.Count == 0)
            {
                _previewSystem.Clear();
                ImGuiNET.ImGui.TextDisabled("无预览");
                return;
            }

            ParticleEmitterData selectedData = data[Math.Clamp(_selected, 0, data.Count - 1)];
            ImGuiNET.ImGui.TextUnformatted("预览（选中发射器）");
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled($"{DescribeEmitter(selectedData)} · 存活 {_previewSystem.ActiveCount}");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("重置预览"))
            {
                _previewSystem.Clear();
                _previewDirty = true;
            }
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("清空并重新开始预览（场景里的真实组件不受影响）");

            int width = Math.Max(280, (int)ImGuiNET.ImGui.GetContentRegionAvail().X);
            const int height = 180;
            if (!EnsurePreviewTarget(width, height) || _previewTexId == 0)
            {
                ImGuiNET.ImGui.TextDisabled("预览不可用");
                return;
            }

            // ★ 必须在 Apply/Burst 之前设定预览原点：纯爆发型发射器（烟雾/爆炸）只在
            //   Apply 后立刻 Burst 一次；若原点仍是 null，粒子会出生在 (0,0) 画面外。
            _previewSystem.Position = new XnaVector2(width * 0.5f, height * 0.62f);

            if (_previewAppliedNode != guid || _previewAppliedIndex != _selected || _previewDirty)
            {
                if (_previewAppliedNode != guid || _previewAppliedIndex != _selected)
                    _previewSystem.Clear();
                _previewSystem.ApplyEmitterData(new List<ParticleEmitterData> { selectedData.Clone() });
                _previewSystem.Enabled = true;
                _previewAppliedNode = guid;
                _previewAppliedIndex = _selected;
                _previewDirty = false;
                // 纯爆发型发射器（火焰/雨等持续型不会）先给一发，避免预览一片空。
                if (selectedData.EmissionRate <= 0f && selectedData.BurstCount > 0)
                    _previewSystem.BurstPreview();
            }

            if (!system.PreviewPaused)
            {
                float dt = Math.Clamp(ImGuiNET.ImGui.GetIO().DeltaTime, 0f, 0.05f);
                if (dt <= 0f) dt = 1f / 60f;
                _previewSystem.UpdatePreview(dt);
            }

            RenderPreview();
            ImGuiNET.ImGui.Image(_previewTexId, new NumVec2(width, height));
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("独立预览（只显示选中发射器）；场景视口仍然显示真实组件。");
        }

        private bool EnsurePreviewTarget(int width, int height)
        {
            var gd = _app.GraphicsDevice;
            if (gd == null) return false;
            if (_previewTarget != null && _previewWidth == width && _previewHeight == height)
                return true;

            if (_previewTexId != 0)
            {
                _app.ImGui?.UnregisterTexture(_previewTexId);
                _previewTexId = 0;
            }
            _previewTarget?.Dispose();
            _previewTarget = new RenderTarget2D(gd, width, height, false,
                SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
            _previewWidth = width;
            _previewHeight = height;
            _previewTexId = _app.ImGui?.RegisterTexture(_previewTarget) ?? 0;
            return true;
        }

        /// <summary>把预览系统的存活粒子画进 <see cref="_previewTarget"/>（与 ParticleRenderer 同一套混合/缩放口径）。</summary>
        private void RenderPreview()
        {
            var gd = _app.GraphicsDevice;
            if (gd == null || _previewTarget == null) return;

            var previousTargets = gd.GetRenderTargets();
            try
            {
                gd.SetRenderTarget(_previewTarget);
                gd.Clear(new XnaColor(14, 16, 22, 255));

                ParticleEmitter? emitter = _previewSystem.Emitters.FirstOrDefault();
                if (emitter == null || emitter.ActiveCount <= 0) return;

                Texture2D? texture = emitter.Texture ?? ParticlePresets.GetSoftCircle(gd);
                if (texture == null) return;
                XnaRectangle emitterSource = emitter.SourceRect
                    ?? new XnaRectangle(0, 0, texture.Width, texture.Height);
                if (emitterSource.Width <= 0 || emitterSource.Height <= 0) return;

                _previewBatch ??= new SpriteBatch(gd);
                bool additive = emitter.Additive;
                _previewBatch.Begin(SpriteSortMode.Deferred,
                    additive ? BlendState.Additive : BlendState.AlphaBlend,
                    SamplerState.LinearClamp, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
                try
                {
                    ReadOnlySpan<Particle> particles = emitter.AliveParticles;
                    for (int i = 0; i < particles.Length; i++)
                    {
                        Particle p = particles[i];
                        XnaRectangle src = p.SourceRect.Width > 0 && p.SourceRect.Height > 0
                            ? p.SourceRect
                            : emitterSource;
                        if (src.Width <= 0 || src.Height <= 0) continue;

                        var origin = new XnaVector2(src.Width * 0.5f, src.Height * 0.5f);
                        float srcW = src.Width;
                        XnaColor color = p.Color;
                        if (!additive)
                        {
                            // 预乘 Alpha 混合：颜色先乘 A（与 ParticleRenderer 一致）
                            color = new XnaColor(
                                (int)(color.R * color.A / 255f),
                                (int)(color.G * color.A / 255f),
                                (int)(color.B * color.A / 255f),
                                color.A);
                        }
                        _previewBatch.Draw(texture, p.Position, src, color, p.Rotation,
                            origin, p.Size / srcW, SpriteEffects.None, 0f);
                    }
                    if (particles.Length > 0) PreviewHasRenderedParticles = true;
                }
                finally
                {
                    _previewBatch.End();
                }
            }
            catch (Exception ex)
            {
                StoneEngine.Core.DebugLog.Warn("[粒子编辑器] 预览渲染失败：" + ex.Message);
            }
            finally
            {
                if (previousTargets.Length == 0) gd.SetRenderTarget(null);
                else gd.SetRenderTargets(previousTargets);
            }
        }

        // ==================== 发射器列表 ====================

        private void DrawEmitterList(Guid guid, string typeKey, List<ParticleEmitterData> data)
        {
            for (int i = 0; i < data.Count; i++)
            {
                ParticleEmitterData item = data[i];
                string label = $"{i}. {DescribeEmitter(item)}##pe{i}";
                bool selected = i == _selected;
                if (ImGuiNET.ImGui.Selectable(label, selected))
                {
                    _selected = i;
                    _previewDirty = true;
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip(
                        $"形状 {item.Shape}｜发射率 {item.EmissionRate:0.##}/s｜爆发 {item.BurstCount}\n" +
                        $"寿命 {item.LifeMin:0.##}~{item.LifeMax:0.##}s｜尺寸 {item.StartSizeMin:0.##}→{item.EndSizeMin:0.##}\n" +
                        $"纹理 {(string.IsNullOrEmpty(item.TextureUri) ? "（默认软圆）" : item.TextureUri)}" +
                        (IsTextureMissing(item.TextureUri) ? "  [!] assets.json 中不存在" : ""));
            }

            ImGuiNET.ImGui.Separator();
            if (ImGuiNET.ImGui.Button("+ 空白", new NumVec2(-1f, 0f)))
            {
                data.Insert(Math.Clamp(_selected + 1, 0, data.Count), new ParticleEmitterData());
                _selected = Math.Clamp(_selected + (data.Count > 1 ? 1 : 0), 0, data.Count - 1);
                Commit(guid, typeKey, data, "添加空白发射器");
                return;
            }

            // —— 预设 ——
            var presets = ParticlePresets.Presets;
            _presetIndex = Math.Clamp(_presetIndex, 0, Math.Max(0, presets.Count - 1));
            string[] presetLabels = presets.Select(p => p.Label).ToArray();
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            ImGuiNET.ImGui.Combo("##particle_preset", ref _presetIndex, presetLabels, presetLabels.Length);
            if (ImGuiNET.ImGui.Button("添加预设", new NumVec2(-1f, 0f)))
            {
                if (presets.Count > 0)
                {
                    ParticleEmitterData preset = ParticlePresets.CreateData(presets[_presetIndex].Key);
                    data.Insert(Math.Clamp(_selected + 1, 0, data.Count), preset);
                    _selected = Math.Clamp(_selected + 1, 0, data.Count - 1);
                    Commit(guid, typeKey, data, "添加粒子预设");
                    SetStatus($"已添加预设：{presets[_presetIndex].Label}", true);
                    return;
                }
            }

            ImGuiNET.ImGui.Separator();
            bool hasSelection = data.Count > 0;
            if (!hasSelection) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("复制", new NumVec2(52f, 0f)))
            {
                ParticleEmitterData copy = data[_selected].Clone();
                data.Insert(_selected + 1, copy);
                _selected++;
                Commit(guid, typeKey, data, "复制发射器");
                return;
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("删除", new NumVec2(52f, 0f)))
            {
                data.RemoveAt(_selected);
                _selected = Math.Clamp(_selected, 0, Math.Max(0, data.Count - 1));
                Commit(guid, typeKey, data, "删除发射器");
                return;
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("上移", new NumVec2(52f, 0f)) && _selected > 0)
            {
                (data[_selected - 1], data[_selected]) = (data[_selected], data[_selected - 1]);
                _selected--;
                Commit(guid, typeKey, data, "上移发射器");
                return;
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("下移", new NumVec2(52f, 0f)) && _selected < data.Count - 1)
            {
                (data[_selected + 1], data[_selected]) = (data[_selected], data[_selected + 1]);
                _selected++;
                Commit(guid, typeKey, data, "下移发射器");
                return;
            }
            if (!hasSelection) ImGuiNET.ImGui.EndDisabled();

            // —— .sepps 预设文件（引擎元数据：单发射器 / 全部发射器）——
            ImGuiNET.ImGui.Separator();
            if (ImGuiNET.ImGui.Button("预设文件…", new NumVec2(-1f, 0f)))
                ImGuiNET.ImGui.OpenPopup("##sepps_menu");
            if (ImGuiNET.ImGui.BeginPopup("##sepps_menu"))
            {
                if (ImGuiNET.ImGui.MenuItem("导出选中发射器…", "", false, hasSelection))
                {
                    ExportPreset(guid, typeKey, data, allEmitters: false);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                if (ImGuiNET.ImGui.MenuItem("导出全部发射器…", "", false, data.Count > 0))
                {
                    ExportPreset(guid, typeKey, data, allEmitters: true);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("导入 .sepps…"))
                {
                    ImportPreset(guid, typeKey, data);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                ImGuiNET.ImGui.EndPopup();
            }
        }

        // ==================== .sepps 预设文件 ====================

        private string PresetDirectory
        {
            get
            {
                string root = _app.Project?.ContentDir ?? Environment.CurrentDirectory;
                return Path.Combine(root, "Presets");
            }
        }

        private static string SafePresetFileName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "ParticlePreset";
            var invalid = Path.GetInvalidFileNameChars();
            var chars = name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray();
            string cleaned = new string(chars).Trim().TrimEnd('.');
            return string.IsNullOrWhiteSpace(cleaned) ? "ParticlePreset" : cleaned;
        }

        private void ExportPreset(Guid guid, string typeKey, List<ParticleEmitterData> data, bool allEmitters)
        {
            if (data.Count == 0) return;
            var liveNode = _app.FindLiveNode(guid);
            string stem = SafePresetFileName(liveNode?.Name)
                          + (allEmitters ? "_all" : $"_e{_selected + 1}");
            Directory.CreateDirectory(PresetDirectory);

            using var dlg = new System.Windows.Forms.SaveFileDialog
            {
                Title = allEmitters ? "导出全部粒子发射器预设" : "导出粒子发射器预设",
                Filter = "粒子预设 (*.sepps)|*.sepps|所有文件 (*.*)|*.*",
                DefaultExt = "sepps",
                AddExtension = true,
                FileName = stem + ParticlePresetSerializer.Extension,
                InitialDirectory = PresetDirectory,
            };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

            try
            {
                var preset = new ParticlePreset
                {
                    Name = Path.GetFileNameWithoutExtension(dlg.FileName),
                };
                if (allEmitters)
                {
                    foreach (ParticleEmitterData item in data) preset.Emitters.Add(item.Clone());
                }
                else
                {
                    preset.Emitters.Add(data[Math.Clamp(_selected, 0, data.Count - 1)].Clone());
                }
                ParticlePresetSerializer.SaveToFile(preset, dlg.FileName);
                SetStatus($"已导出预设：{Path.GetFileName(dlg.FileName)}（{preset.Emitters.Count} 个发射器）", true);
                // .sepps 在 Content 内 ⇒ 刷新目录，内容面板/清单立刻能看到
                _app.RefreshCatalog();
            }
            catch (Exception ex)
            {
                SetStatus($"导出预设失败：{ex.GetType().Name}: {ex.Message}", false);
            }
            _ = typeKey; // 预设只存发射器数据；类型键仅保持与列表入口的语义一致
        }

        private void ImportPreset(Guid guid, string typeKey, List<ParticleEmitterData> data)
        {
            Directory.CreateDirectory(PresetDirectory);
            using var dlg = new System.Windows.Forms.OpenFileDialog
            {
                Title = "导入粒子发射器预设",
                Filter = "粒子预设 (*.sepps)|*.sepps|所有文件 (*.*)|*.*",
                CheckFileExists = true,
                InitialDirectory = PresetDirectory,
            };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

            var warnings = new List<string>();
            ParticlePreset? preset = ParticlePresetSerializer.LoadFromFile(dlg.FileName, warnings);
            foreach (string warning in warnings)
                StoneEngine.Core.DebugLog.Warn("[粒子预设] " + warning);
            if (preset == null || preset.Emitters.Count == 0)
            {
                SetStatus("导入预设失败：" + (warnings.Count > 0 ? warnings[0] : "文件无有效发射器"), false);
                return;
            }

            if (data.Count == 0)
            {
                foreach (ParticleEmitterData emitter in preset.Emitters)
                    data.Add(emitter.Clone());
                _selected = 0;
            }
            else
            {
                // 替换当前发射器；多发射器预设把其余项插到它后面。
                int at = Math.Clamp(_selected, 0, data.Count - 1);
                data[at] = preset.Emitters[0].Clone();
                for (int i = 1; i < preset.Emitters.Count; i++)
                    data.Insert(at + i, preset.Emitters[i].Clone());
                _selected = at;
            }

            Commit(guid, typeKey, data, "导入粒子预设");
            SetStatus($"已导入预设「{preset.Name}」（{preset.Emitters.Count} 个发射器）", true);
        }

        private static string DescribeEmitter(ParticleEmitterData d)
        {
            string shape = d.Shape switch
            {
                EmissionShape.Point => "点",
                EmissionShape.Rect => "矩形",
                EmissionShape.Ellipse => "椭圆",
                EmissionShape.Ring => "环形",
                EmissionShape.Cone => "锥形",
                _ => d.Shape.ToString(),
            };
            string mode = d.EmissionRate > 0f ? $"{d.EmissionRate:0.#}/s" : $"爆发 {d.BurstCount}";
            string atlas = d.SourceRects is { Count: > 0 } ? $" · 图集{d.SourceRects.Count}帧" : string.Empty;
            return $"{shape} · {mode}{atlas}";
        }

        // ==================== 发射器参数 ====================

        private void DrawEmitterDetail(Guid guid, string typeKey, List<ParticleEmitterData> data,
            ParticleEmitterData d)
        {
            d.Lifecycle ??= new ParticleLifecycle();
            bool changed = false;

            if (ImGuiNET.ImGui.CollapsingHeader("发射", ImGuiTreeNodeFlags.DefaultOpen))
            {
                changed |= IntProp("粒子上限", "##pmax", d,
                    x => x.MaxParticles, (x, v) => x.MaxParticles = v, 1, 100000, 1);
                changed |= IntProp("爆发数量", "##burst", d,
                    x => x.BurstCount, (x, v) => x.BurstCount = v, 0, 100000, 1);
                changed |= FloatProp("发射率（个/秒）", "##rate", d,
                    x => x.EmissionRate, (x, v) => x.EmissionRate = v, 0f, 100000f, 0.1f);
            }

            if (ImGuiNET.ImGui.CollapsingHeader("形状", ImGuiTreeNodeFlags.DefaultOpen))
            {
                changed |= EnumRow("发射形状", "##shape", typeof(EmissionShape), (int)d.Shape,
                    v => d.Shape = (EmissionShape)v);
                bool rect = d.Shape == EmissionShape.Rect;
                bool radial = d.Shape == EmissionShape.Ellipse || d.Shape == EmissionShape.Ring;
                changed |= Vector2Prop(rect ? "矩形半尺寸" : "偏移", "##offset", d,
                    x => x.Offset, (x, v) => x.Offset = v,
                    rect ? 0f : -10000f, 10000f, 0.5f);
                if (radial)
                {
                    changed |= FloatProp("外半径", "##radius", d,
                        x => x.Radius, (x, v) => x.Radius = v, 0f, 100000f, 0.5f);
                }
                if (d.Shape == EmissionShape.Ring)
                {
                    changed |= FloatProp("环形内径比", "##ring", d,
                        x => x.RingInnerRatio, (x, v) => x.RingInnerRatio = v, 0f, 1f, 0.01f);
                }
            }

            if (ImGuiNET.ImGui.CollapsingHeader("速度与受力", ImGuiTreeNodeFlags.DefaultOpen))
            {
                changed |= Vector2Prop("方向（屏幕坐标）", "##dir", d,
                    x => x.Direction, (x, v) => x.Direction = v, -1f, 1f, 0.05f);
                changed |= FloatProp("散布角（度）", "##spread", d,
                    x => x.SpreadDeg, (x, v) => x.SpreadDeg = v, 0f, 360f, 1f);
                changed |= FloatPairProp("初速度（min/max）", "##speed", d,
                    x => x.SpeedMin, (x, v) => x.SpeedMin = v,
                    x => x.SpeedMax, (x, v) => x.SpeedMax = v, 0f, 100000f, 1f);
                changed |= FloatProp("重力（px/s²）", "##gravity", d,
                    x => x.GravityScale, (x, v) => x.GravityScale = v, -10000f, 10000f, 1f);
                changed |= FloatProp("阻尼（0~1）", "##damping", d,
                    x => x.Damping, (x, v) => x.Damping = v, 0f, 1f, 0.01f);
            }

            if (ImGuiNET.ImGui.CollapsingHeader("寿命与尺寸", ImGuiTreeNodeFlags.DefaultOpen))
            {
                changed |= FloatPairProp("寿命（min/max 秒）", "##life", d,
                    x => x.LifeMin, (x, v) => x.LifeMin = v,
                    x => x.LifeMax, (x, v) => x.LifeMax = v, 0f, 10000f, 0.05f);
                changed |= FloatPairProp("初始尺寸（min/max px）", "##startsize", d,
                    x => x.StartSizeMin, (x, v) => x.StartSizeMin = v,
                    x => x.StartSizeMax, (x, v) => x.StartSizeMax = v, 0f, 100000f, 0.5f);
                changed |= FloatPairProp("末尺寸（min/max px）", "##endsize", d,
                    x => x.EndSizeMin, (x, v) => x.EndSizeMin = v,
                    x => x.EndSizeMax, (x, v) => x.EndSizeMax = v, 0f, 100000f, 0.5f);
            }

            if (ImGuiNET.ImGui.CollapsingHeader("颜色与外观", ImGuiTreeNodeFlags.DefaultOpen))
            {
                changed |= ColorProp("初始色下限", "##scmin", d,
                    x => x.StartColorMin, (x, v) => x.StartColorMin = v);
                changed |= ColorProp("初始色上限", "##scmax", d,
                    x => x.StartColorMax, (x, v) => x.StartColorMax = v);
                changed |= ColorProp("终点色下限", "##ecmin", d,
                    x => x.EndColorMin, (x, v) => x.EndColorMin = v);
                changed |= ColorProp("终点色上限", "##ecmax", d,
                    x => x.EndColorMax, (x, v) => x.EndColorMax = v);
                bool additive = d.Additive;
                if (ImGuiNET.ImGui.Checkbox("加色混合（发光）##additive", ref additive))
                {
                    d.Additive = additive;
                    changed = true;
                }
                changed |= FloatProp("随机初始旋转（弧度）", "##randrot", d,
                    x => x.RandomRotation, (x, v) => x.RandomRotation = v, 0f, 6.2832f, 0.01f);
                changed |= FloatPairProp("角速度（min/max 弧度/秒）", "##angvel", d,
                    x => x.AngularVelocityMin, (x, v) => x.AngularVelocityMin = v,
                    x => x.AngularVelocityMax, (x, v) => x.AngularVelocityMax = v, -100f, 100f, 0.05f);

                string? texture = d.TextureUri;
                DrawTextureRow(ref texture);
                if (!string.Equals(texture, d.TextureUri, StringComparison.Ordinal))
                {
                    d.TextureUri = texture;
                    // 手动换纹理即脱离图集模式（否则区域会指向另一张图，随机帧全错位）。
                    if (d.SourceRects is { Count: > 0 } || !string.IsNullOrEmpty(d.AtlasAsset))
                    {
                        d.AtlasAsset = null;
                        d.SourceRects?.Clear();
                    }
                    changed = true;
                }
                // 图集随机纹理：选 .sepa 后把纹理资产 + 区域列表一起导入
                changed |= DrawAtlasRow(d);
                changed |= DrawSourceRectRow(d);
            }

            if (ImGuiNET.ImGui.CollapsingHeader("生命周期曲线（按生命 0→1 调制）",
                    ImGuiTreeNodeFlags.DefaultOpen))
            {
                changed |= CurveEditor("尺寸倍率", "##curve_size", 0, d.Lifecycle.SizeMultiplier,
                    new XnaColor(120, 200, 255));
                changed |= CurveEditor("速度倍率", "##curve_speed", 1, d.Lifecycle.SpeedMultiplier,
                    new XnaColor(140, 240, 160));
                changed |= CurveEditor("旋转偏移（弧度）", "##curve_rot", 2, d.Lifecycle.RotationOffset,
                    new XnaColor(255, 200, 120));
                changed |= GradientEditor("颜色渐变（≥2 帧覆盖起止色）", "##gradient",
                    d.Lifecycle.ColorOverLife);
            }

            if (changed)
            {
                d.Normalize();
                Commit(guid, typeKey, data, "编辑粒子发射器");
            }
        }

        // ==================== 纹理 ====================

        private void DrawTextureRow(ref string? textureUri)
        {
            var textures = _app.Catalog.Textures;
            var known = textures.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
            var labels = new List<string> { "（默认软圆）" };
            labels.AddRange(textures.Select(t => t.DisplayName));
            var values = new List<string?> { null };
            values.AddRange(textures.Select(t => (string?)t.Name));

            int sel = values.IndexOf(textureUri);
            if (sel < 0) sel = 0;

            ImGuiNET.ImGui.TextUnformatted("粒子纹理");
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.Combo("##particle_texture", ref sel, labels.ToArray(), labels.Count))
            {
                textureUri = values[sel];
            }

            if (IsTextureMissing(textureUri, known))
            {
                ImGuiNET.ImGui.TextColored(new NumVec4(1f, 0.6f, 0.3f, 1f),
                    $"[!] 纹理《{textureUri}》不在 assets.json 中：构建预检会报错，运行期回退默认软圆。");
            }
            else if (!string.IsNullOrEmpty(textureUri))
            {
                ImGuiNET.ImGui.TextDisabled($"已引用资产：{textureUri}");
            }
        }

        /// <summary>纹理是否缺失（纯函数，供面板与 ConsoleVerify 共用）。</summary>
        /// <param name="uri">发射器纹理资产名（null/空 = 使用的是内置软圆，不算缺失）。</param>
        /// <param name="known">工程资产名集合。</param>
        public static bool IsTextureMissing(string? uri, IReadOnlyCollection<string> known)
        {
            if (string.IsNullOrWhiteSpace(uri)) return false;
            return !known.Contains(uri!);
        }

        private bool IsTextureMissing(string? uri)
        {
            var known = _app.Catalog.Textures.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
            return IsTextureMissing(uri, known);
        }

        // ==================== 图集随机纹理 ====================

        /// <summary>
        /// 「粒子图集（.sepa）」下拉 + 导入/重新导入。
        /// <para>
        /// 导入时把 .sepa 的 <c>texture</c> 写进 <see cref="ParticleEmitterData.TextureUri"/>，
        /// 把全部 region 的源矩形烘焙进 <see cref="ParticleEmitterData.SourceRects"/>；
        /// 运行时每个新粒子随机取一个矩形，不需要 Player 读取 .sepa。
        /// </para>
        /// </summary>
        private bool DrawAtlasRow(ParticleEmitterData d)
        {
            bool changed = false;
            var sepas = _app.Catalog.Sepas;
            var labels = new List<string> { "（无）" };
            labels.AddRange(sepas.Select(s => s.DisplayName));
            var values = new List<string?> { null };
            values.AddRange(sepas.Select(s => (string?)s.Name));
            int sel = values.IndexOf(d.AtlasAsset);
            if (sel < 0) sel = 0;

            ImGuiNET.ImGui.TextUnformatted("粒子图集（.sepa，随机帧）");
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.Combo("##particle_atlas", ref sel, labels.ToArray(), labels.Count))
            {
                string? picked = values[sel];
                if (picked == null)
                {
                    d.AtlasAsset = null;
                    d.SourceRects.Clear();
                }
                else
                {
                    ImportAtlas(d, picked);
                }
                changed = true;
            }

            if (string.IsNullOrEmpty(d.AtlasAsset))
                return changed;

            bool atlasFound = _app.Catalog.Find(d.AtlasAsset) != null;
            if (!atlasFound)
            {
                ImGuiNET.ImGui.TextColored(new NumVec4(1f, 0.6f, 0.3f, 1f),
                    $"[!] 图集《{d.AtlasAsset}》不在 assets.json 中。");
            }

            if (d.SourceRects is { Count: > 0 })
            {
                ImGuiNET.ImGui.TextDisabled(
                    $"已导入 {d.SourceRects.Count} 个区域，每个新粒子随机取一个（纹理 {d.TextureUri}）");
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("重新导入"))
                {
                    ImportAtlas(d, d.AtlasAsset);
                    changed = true;
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("图集改动后点此重新烘焙区域（不改变场景格式）");
            }
            else
            {
                ImGuiNET.ImGui.TextColored(new NumVec4(1f, 0.6f, 0.3f, 1f),
                    "[!] 图集已引用但区域列表为空。");
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("导入区域"))
                {
                    ImportAtlas(d, d.AtlasAsset);
                    changed = true;
                }
            }

            if (atlasFound)
            {
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("编辑图集"))
                {
                    var entry = _app.Catalog.Find(d.AtlasAsset);
                    if (entry != null
                        && !StoneEngine.Editor.Data.AssetEditorRegistry.TryOpen(
                            StoneEngine.Editor.Data.AssetCatalog.AssetKind.Sepa, entry.Uri, out string why))
                    {
                        SetStatus("打开图集分割面板失败：" + why, false);
                    }
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("打开 .sepa 图集分割面板（改完回到这里点「重新导入」）");
            }
            return changed;
        }

        /// <summary>读取 .sepa，把纹理名 + 全部区域烘焙进发射器数据。</summary>
        private void ImportAtlas(ParticleEmitterData d, string atlasAsset)
        {
            var entry = _app.Catalog.Find(atlasAsset);
            if (entry == null)
            {
                SetStatus($"图集《{atlasAsset}》不在资产目录中", false);
                return;
            }
            if (!TryReadAtlasRegions(entry.Uri, out string? textureAsset, out var regions, out string? error))
            {
                SetStatus($"导入图集失败：{error}", false);
                return;
            }

            d.AtlasAsset = atlasAsset;
            d.TextureUri = textureAsset;
            d.SourceRect = null;
            d.SourceRects = regions;
            SetStatus($"已导入图集：{d.SourceRects.Count} 帧（纹理 {d.TextureUri}）", true);
        }

        /// <summary>
        /// 纯函数：从 .sepa 文件读出「纹理资产名 + 有效区域矩形」。
        /// 供面板导入与 ConsoleVerify 直测（不依赖 EditorApp/ImGui）。
        /// </summary>
        /// <param name="sepaPath">.sepa 绝对路径。</param>
        /// <param name="textureAsset">.sepa 内声明的纹理资产名。</param>
        /// <param name="regions">有效区域（宽高 &gt; 0）的源矩形列表。</param>
        /// <param name="error">失败原因（成功为空）。</param>
        /// <returns>成功返回 true。</returns>
        public static bool TryReadAtlasRegions(string sepaPath, out string? textureAsset,
            out List<XnaRectangle> regions, out string? error)
        {
            textureAsset = null;
            regions = new List<XnaRectangle>();
            error = null;
            try
            {
                var warnings = new List<string>();
                SepaAtlas? atlas = SepaAtlas.LoadFromFile(sepaPath, warnings);
                if (atlas == null)
                {
                    error = warnings.Count > 0 ? warnings[0] : "无法解析 .sepa";
                    return false;
                }
                if (string.IsNullOrWhiteSpace(atlas.TextureAsset))
                {
                    error = ".sepa 缺少 texture 资产名";
                    return false;
                }
                textureAsset = atlas.TextureAsset;
                regions = atlas.Regions
                    .Where(r => r.Source.Width > 0 && r.Source.Height > 0)
                    .Select(r => r.Source)
                    .ToList();
                if (regions.Count == 0)
                {
                    error = ".sepa 没有有效区域";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = $"{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }

        private static bool DrawSourceRectRow(ParticleEmitterData d)
        {
            if (d.SourceRects is { Count: > 0 })
            {
                ImGuiNET.ImGui.TextDisabled(
                    $"图集随机模式：使用 {d.SourceRects.Count} 个区域（单区域设置已停用）");
                return false;
            }

            bool has = d.SourceRect.HasValue;
            bool changed = false;
            if (ImGuiNET.ImGui.Checkbox("启用源区域（图集帧）##src_rect", ref has))
            {
                d.SourceRect = has ? new XnaRectangle(0, 0, 32, 32) : null;
                changed = true;
            }
            if (d.SourceRect is XnaRectangle r)
            {
                ImGuiNET.ImGui.Indent(12f);
                int x = r.X, y = r.Y, w = r.Width, h = r.Height;
                ImGuiNET.ImGui.SetNextItemWidth(70f);
                if (ImGuiNET.ImGui.DragInt("X##srcx", ref x, 1f, 0, 8192)) { r.X = x; changed = true; }
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.SetNextItemWidth(70f);
                if (ImGuiNET.ImGui.DragInt("Y##srcy", ref y, 1f, 0, 8192)) { r.Y = y; changed = true; }
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.SetNextItemWidth(70f);
                if (ImGuiNET.ImGui.DragInt("W##srcw", ref w, 1f, 1, 8192)) { r.Width = w; changed = true; }
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.SetNextItemWidth(70f);
                if (ImGuiNET.ImGui.DragInt("H##srch", ref h, 1f, 1, 8192)) { r.Height = h; changed = true; }
                d.SourceRect = r;
                ImGuiNET.ImGui.Unindent(12f);
            }
            return changed;
        }

        // ==================== 曲线编辑器 ====================

        private bool CurveEditor(string label, string id, int curveId, ParticleCurve curve, XnaColor color)
        {
            bool changed = false;
            ImGuiNET.ImGui.PushID(id);
            try
            {
                ImGuiNET.ImGui.TextUnformatted(label);
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled(curve.IsEmpty
                    ? "（空 = 不调制，倍率恒 1）"
                    : $"（{curve.Count} 帧，{curve.Interpolation}）");
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("+ 关键帧"))
                {
                    curve.AddKey(0.5f, curve.Evaluate(0.5f));
                    changed = true;
                }
                if (!curve.IsEmpty)
                {
                    ImGuiNET.ImGui.SameLine();
                    if (ImGuiNET.ImGui.SmallButton("清空"))
                    {
                        curve.Clear();
                        changed = true;
                    }
                }
                ImGuiNET.ImGui.SameLine();
                int interp = (int)curve.Interpolation;
                ImGuiNET.ImGui.SetNextItemWidth(96f);
                ImGuiNET.ImGui.Combo("##interp", ref interp,
                    new[] { "线性", "平滑" }, 2);
                if (interp != (int)curve.Interpolation)
                {
                    curve.Interpolation = (ParticleCurveInterpolation)interp;
                    changed = true;
                }

                changed |= DrawCurveCanvas(curveId, curve, color);
                changed |= CurveKeyRows(curveId, curve);
            }
            finally
            {
                ImGuiNET.ImGui.PopID();
            }
            return changed;
        }

        private bool DrawCurveCanvas(int curveId, ParticleCurve curve, XnaColor color)
        {
            bool changed = false;
            float height = 112f;
            NumVec2 size = new(ImGuiNET.ImGui.GetContentRegionAvail().X, height);
            NumVec2 origin = ImGuiNET.ImGui.GetCursorScreenPos();
            ImGuiNET.ImGui.InvisibleButton($"##curve_canvas_{curveId}", size);
            bool hovered = ImGuiNET.ImGui.IsItemHovered();
            bool active = ImGuiNET.ImGui.IsItemActive();
            var dl = ImGuiNET.ImGui.GetWindowDrawList();

            // 值域（含 0/1 基线，按关键帧扩展并留 12% 余量）
            float minV = 0f, maxV = 1f;
            foreach (ParticleCurveKey k in curve.RawKeys)
            {
                if (k.Value < minV) minV = k.Value;
                if (k.Value > maxV) maxV = k.Value;
            }
            if (maxV - minV < 1e-4f) { minV -= 0.5f; maxV += 0.5f; }
            float pad = (maxV - minV) * 0.12f;
            minV -= pad; maxV += pad;
            float span = maxV - minV;

            const uint bg = 0xFF1B1B1B;
            const uint grid = 0xFF3A3A3A;
            const uint axis = 0xFF5A5A5A;
            dl.AddRectFilled(origin, origin + size, bg);
            for (int i = 0; i <= 4; i++)
            {
                float x = origin.X + size.X * i / 4f;
                dl.AddLine(new NumVec2(x, origin.Y), new NumVec2(x, origin.Y + size.Y), grid);
            }
            // 倍率 1 基线
            if (minV <= 1f && maxV >= 1f)
            {
                float y1 = origin.Y + size.Y - (1f - minV) / span * size.Y;
                dl.AddLine(new NumVec2(origin.X, y1), new NumVec2(origin.X + size.X, y1), axis, 1f);
            }

            uint lineColor = ImGuiNET.ImGui.ColorConvertFloat4ToU32(
                new NumVec4(color.R / 255f, color.G / 255f, color.B / 255f, 1f));
            uint keyColor = ImGuiNET.ImGui.ColorConvertFloat4ToU32(
                new NumVec4(1f, 0.86f, 0.35f, 1f));

            // 曲线折线
            int samples = 72;
            NumVec2 prev = default;
            for (int i = 0; i <= samples; i++)
            {
                float t = i / (float)samples;
                float v = curve.IsEmpty ? 1f : curve.Evaluate(t);
                NumVec2 p = new(origin.X + t * size.X,
                    origin.Y + size.Y - Math.Clamp((v - minV) / span, 0f, 1f) * size.Y);
                if (i > 0) dl.AddLine(prev, p, lineColor, 1.6f);
                prev = p;
            }

            // 关键帧圆点 + 拖拽
            int hoverKey = -1;
            NumVec2 mouse = ImGuiNET.ImGui.GetIO().MousePos;
            for (int i = 0; i < curve.RawKeys.Count; i++)
            {
                ParticleCurveKey k = curve.RawKeys[i];
                NumVec2 p = new(origin.X + k.Time * size.X,
                    origin.Y + size.Y - Math.Clamp((k.Value - minV) / span, 0f, 1f) * size.Y);
                float dist = NumVec2.Distance(mouse, p);
                dl.AddCircleFilled(p, _dragCurve == curveId && _dragKey == i ? 6f : 4.5f, keyColor);
                if (hovered && dist <= 9f) hoverKey = i;
            }

            if (hovered && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                if (hoverKey >= 0)
                {
                    _dragCurve = curveId;
                    _dragKey = hoverKey;
                }
                else
                {
                    // 空白双击 = 在此处加关键帧（单击只清选中，避免误加）
                    if (ImGuiNET.ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    {
                        float t = Math.Clamp((mouse.X - origin.X) / MathF.Max(1f, size.X), 0f, 1f);
                        float v = minV + (1f - (mouse.Y - origin.Y) / MathF.Max(1f, size.Y)) * span;
                        curve.AddKey(t, v);
                        changed = true;
                        _dragCurve = curveId;
                        _dragKey = curve.RawKeys.FindIndex(k =>
                            MathF.Abs(k.Time - t) < 1e-4f && MathF.Abs(k.Value - v) < 1e-4f);
                    }
                }
            }

            if (active && _dragCurve == curveId && _dragKey >= 0 && _dragKey < curve.RawKeys.Count)
            {
                if (ImGuiNET.ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0f))
                {
                    float t = Math.Clamp((mouse.X - origin.X) / MathF.Max(1f, size.X), 0f, 1f);
                    float v = minV + (1f - (mouse.Y - origin.Y) / MathF.Max(1f, size.Y)) * span;
                    ParticleCurveKey k = curve.RawKeys[_dragKey];
                    k.Time = t;
                    k.Value = v;
                    curve.RawKeys[_dragKey] = k;
                    curve.RawKeys.Sort((a, b) => a.Time.CompareTo(b.Time));
                    _dragKey = curve.RawKeys.FindIndex(x =>
                        MathF.Abs(x.Time - t) < 1e-5f && MathF.Abs(x.Value - v) < 1e-5f);
                    changed = true;
                }
            }

            if (ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left))
            {
                _dragCurve = -1;
                _dragKey = -1;
            }

            return changed;
        }

        private bool CurveKeyRows(int curveId, ParticleCurve curve)
        {
            bool changed = false;
            for (int i = 0; i < curve.RawKeys.Count; i++)
            {
                ImGuiNET.ImGui.PushID($"ck{curveId}_{i}");
                ParticleCurveKey k = curve.RawKeys[i];
                float t = k.Time, v = k.Value;
                ImGuiNET.ImGui.SetNextItemWidth(72f);
                if (ImGuiNET.ImGui.DragFloat("时间", ref t, 0.005f, 0f, 1f, "%.3f"))
                {
                    k.Time = Math.Clamp(t, 0f, 1f);
                    curve.RawKeys[i] = k;
                    curve.RawKeys.Sort((a, b) => a.Time.CompareTo(b.Time));
                    changed = true;
                }
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.SetNextItemWidth(72f);
                if (ImGuiNET.ImGui.DragFloat("数值", ref v, 0.01f, -1000f, 1000f, "%.3f"))
                {
                    k.Value = v;
                    curve.RawKeys[i] = k;
                    changed = true;
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("删除"))
                {
                    curve.RawKeys.RemoveAt(i);
                    return true;
                }
                ImGuiNET.ImGui.PopID();
                if (changed) return true;       // 本帧提交，排序后的索引下一帧再看
            }
            return changed;
        }

        // ==================== 渐变编辑器 ====================

        private bool GradientEditor(string label, string id, ParticleGradient gradient)
        {
            bool changed = false;
            ImGuiNET.ImGui.PushID(id);
            try
            {
                ImGuiNET.ImGui.TextUnformatted(label);
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled(gradient.Enabled
                    ? $"（{gradient.Count} 帧，覆盖起止色）"
                    : "（未启用：需 ≥2 帧）");
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("+ 关键帧"))
                {
                    float t = 0.5f;
                    gradient.AddKey(t, gradient.IsEmpty ? XnaColor.White : gradient.Evaluate(t));
                    changed = true;
                }
                if (!gradient.IsEmpty)
                {
                    ImGuiNET.ImGui.SameLine();
                    if (ImGuiNET.ImGui.SmallButton("清空"))
                    {
                        gradient.Clear();
                        changed = true;
                    }
                }

                changed |= DrawGradientBar(gradient);
                changed |= GradientKeyRows(gradient);
            }
            finally
            {
                ImGuiNET.ImGui.PopID();
            }
            return changed;
        }

        private bool DrawGradientBar(ParticleGradient gradient)
        {
            bool changed = false;
            // ★ 色条 + 下方锚点必须都落在同一个 InvisibleButton 的命中区内：
            //   旧实现把三角锚点画到 size.Y 之外，下一行的「时间/颜色/删除」控件会盖住它，
            //   关键帧一多就点不到（用户报障）。这里把 item 高度加到 54，锚点画在 34..42。
            const float barHeight = 34f;
            const float markerTop = barHeight;
            const float markerBottom = barHeight + 9f;
            float height = 54f;
            NumVec2 size = new(ImGuiNET.ImGui.GetContentRegionAvail().X, height);
            NumVec2 origin = ImGuiNET.ImGui.GetCursorScreenPos();
            ImGuiNET.ImGui.InvisibleButton("##gradient_bar", size);
            bool hovered = ImGuiNET.ImGui.IsItemHovered();
            bool active = ImGuiNET.ImGui.IsItemActive();
            var dl = ImGuiNET.ImGui.GetWindowDrawList();
            dl.AddRectFilled(origin, origin + size, 0xFF1B1B1B);

            const int strips = 64;
            for (int i = 0; i < strips; i++)
            {
                float t = (i + 0.5f) / strips;
                XnaColor c = gradient.IsEmpty ? XnaColor.White : gradient.Evaluate(t);
                uint col = ImGuiNET.ImGui.ColorConvertFloat4ToU32(
                    new NumVec4(c.R / 255f, c.G / 255f, c.B / 255f, 1f));
                float x0 = origin.X + size.X * i / strips;
                float x1 = origin.X + size.X * (i + 1) / strips;
                dl.AddRectFilled(new NumVec2(x0, origin.Y), new NumVec2(x1, origin.Y + barHeight), col);
            }
            // 锚点轨道分隔线（让用户看出三角是"色条下方"的可拖锚点，而不是表格的一部分）
            dl.AddLine(new NumVec2(origin.X, origin.Y + markerTop),
                new NumVec2(origin.X + size.X, origin.Y + markerTop), 0xFF444444);

            NumVec2 mouse = ImGuiNET.ImGui.GetIO().MousePos;
            const uint marker = 0xFFFFFFFF;
            for (int i = 0; i < gradient.RawKeys.Count; i++)
            {
                float x = origin.X + gradient.RawKeys[i].Time * size.X;
                dl.AddTriangleFilled(
                    new NumVec2(x, origin.Y + markerTop),
                    new NumVec2(x - 5f, origin.Y + markerBottom),
                    new NumVec2(x + 5f, origin.Y + markerBottom),
                    _dragGradientKey == i ? 0xFFFFD040u : marker);
            }

            if (hovered && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                float best = 10f;
                int bestIndex = -1;
                for (int i = 0; i < gradient.RawKeys.Count; i++)
                {
                    float x = origin.X + gradient.RawKeys[i].Time * size.X;
                    float d = MathF.Abs(mouse.X - x);
                    if (d < best) { best = d; bestIndex = i; }
                }
                _dragGradientKey = bestIndex;
            }

            if (active && _dragGradientKey >= 0 && _dragGradientKey < gradient.RawKeys.Count)
            {
                if (ImGuiNET.ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0f))
                {
                    float t = Math.Clamp((mouse.X - origin.X) / MathF.Max(1f, size.X), 0f, 1f);
                    ParticleGradientKey k = gradient.RawKeys[_dragGradientKey];
                    k.Time = t;
                    gradient.RawKeys[_dragGradientKey] = k;
                    gradient.RawKeys.Sort((a, b) => a.Time.CompareTo(b.Time));
                    _dragGradientKey = gradient.RawKeys.FindIndex(x => MathF.Abs(x.Time - t) < 1e-5f);
                    changed = true;
                }
            }

            if (ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left))
                _dragGradientKey = -1;

            return changed;
        }

        private bool GradientKeyRows(ParticleGradient gradient)
        {
            for (int i = 0; i < gradient.RawKeys.Count; i++)
            {
                ImGuiNET.ImGui.PushID($"gk{i}");
                ParticleGradientKey k = gradient.RawKeys[i];
                float t = k.Time;
                ImGuiNET.ImGui.SetNextItemWidth(72f);
                bool changed = ImGuiNET.ImGui.DragFloat("时间", ref t, 0.005f, 0f, 1f, "%.3f");
                if (changed)
                {
                    k.Time = Math.Clamp(t, 0f, 1f);
                    gradient.RawKeys[i] = k;
                    gradient.RawKeys.Sort((a, b) => a.Time.CompareTo(b.Time));
                }
                ImGuiNET.ImGui.SameLine();
                var c = k.Color;
                NumVec4 v4 = new(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
                if (ImGuiNET.ImGui.ColorEdit4("颜色", ref v4,
                        ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf))
                {
                    k.Color = new XnaColor(
                        (byte)Math.Clamp(v4.X * 255f, 0f, 255f),
                        (byte)Math.Clamp(v4.Y * 255f, 0f, 255f),
                        (byte)Math.Clamp(v4.Z * 255f, 0f, 255f),
                        (byte)Math.Clamp(v4.W * 255f, 0f, 255f));
                    gradient.RawKeys[i] = k;
                    changed = true;
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("删除"))
                {
                    gradient.RawKeys.RemoveAt(i);
                    ImGuiNET.ImGui.PopID();
                    return true;
                }
                ImGuiNET.ImGui.PopID();
                if (changed) return true;
            }
            return false;
        }

        // ==================== 基础控件 ====================

        // ★ 为什么走 get/set 委托而不是 ref：ParticleEmitterData 的数据成员是<b>属性</b>，
        //   C# 不允许把属性传给 ref/out（CS0206）。委托封装既保留"只在新值时写回"的语义，
        //   也避免为每个字段手写一份"读局部变量→Drag→写回"的样板。
        private string ParticleFieldTarget()
            => "Particle/" + (_target?.ToString("N") ?? "none") + "/" + _selected;

        private static string ParticleKey(string id) => "particle." + id.TrimStart('#');

        private bool FloatProp(string label, string id, ParticleEmitterData d,
            Func<ParticleEmitterData, float> get, Action<ParticleEmitterData, float> set,
            float min, float max, float step)
        {
            float v = get(d);
            if (!FloatRow(label, id, ref v, min, max, step)) return false;
            set(d, v);
            return true;
        }

        private bool IntProp(string label, string id, ParticleEmitterData d,
            Func<ParticleEmitterData, int> get, Action<ParticleEmitterData, int> set,
            int min, int max, int step)
        {
            int v = get(d);
            if (!IntRow(label, id, ref v, min, max, step)) return false;
            set(d, v);
            return true;
        }

        private bool FloatPairProp(string label, string id, ParticleEmitterData d,
            Func<ParticleEmitterData, float> getA, Action<ParticleEmitterData, float> setA,
            Func<ParticleEmitterData, float> getB, Action<ParticleEmitterData, float> setB,
            float min, float max, float step)
        {
            float a = getA(d), b = getB(d);
            if (!FloatPairRow(label, id, ref a, ref b, min, max, step)) return false;
            setA(d, a);
            setB(d, b);
            return true;
        }

        private bool Vector2Prop(string label, string id, ParticleEmitterData d,
            Func<ParticleEmitterData, XnaVector2> get, Action<ParticleEmitterData, XnaVector2> set,
            float min, float max, float step)
        {
            XnaVector2 v = get(d);
            if (!Vector2Row(label, id, ref v, min, max, step)) return false;
            set(d, v);
            return true;
        }

        private bool ColorProp(string label, string id, ParticleEmitterData d,
            Func<ParticleEmitterData, XnaColor> get, Action<ParticleEmitterData, XnaColor> set)
        {
            XnaColor c = get(d);
            if (!ColorRow(label, id, ref c)) return false;
            set(d, c);
            return true;
        }

        /// <summary>
        /// 粒子基础行：旧实现用白色 TextUnformatted 标签 + 满宽控件，非 MutedStacked；
        /// 所有行 DraftOnly（只改本地 emitter 副本，由 DrawEmitterDetail 统一 Normalize + Commit）。
        /// </summary>
        private bool FloatRow(string label, string id, ref float value,
            float min, float max, float step)
        {
            float current = value;
            bool changed = false;
            var descriptor = new PropertyFieldDescriptor
            {
                Key = ParticleKey(id),
                Label = label,
                ValueType = typeof(float),
                Kind = PropertyFieldKind.Float,
                Min = min,
                Max = max,
                Step = step,
            };
            var binding = new DelegatePropertyBinding<float>(
                descriptor, () => current, v => { current = v; changed = true; },
                commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: ParticleFieldTarget());
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                ExplicitControlWidth = -1f,
                NumericStepOverride = step,
                FormatOverride = "%.3f",
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            if (changed) value = current;
            return changed;
        }

        private bool IntRow(string label, string id, ref int value,
            int min, int max, int step)
        {
            int current = value;
            bool changed = false;
            var descriptor = new PropertyFieldDescriptor
            {
                Key = ParticleKey(id),
                Label = label,
                ValueType = typeof(int),
                Kind = PropertyFieldKind.Int,
                Min = min,
                Max = max,
                Step = step,
            };
            var binding = new DelegatePropertyBinding<int>(
                descriptor, () => current, v => { current = v; changed = true; },
                commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: ParticleFieldTarget());
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                ExplicitControlWidth = -1f,
                NumericStepOverride = step,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            if (changed) value = current;
            return changed;
        }

        /// <summary>成对 min/max：保留旧的「标签 + 两个半宽控件」外观（暂不拆成两个字段）。</summary>
        private bool FloatPairRow(string label, string id,
            ref float a, ref float b, float min, float max, float step)
        {
            XnaVector2 current = new(a, b);
            bool changed = false;
            var descriptor = new PropertyFieldDescriptor
            {
                Key = ParticleKey(id),
                Label = label,
                ValueType = typeof(XnaVector2),
                Kind = PropertyFieldKind.Vector2,
                Min = min,
                Max = max,
                Step = step,
            };
            var binding = new DelegatePropertyBinding<XnaVector2>(
                descriptor, () => current, v => { current = v; changed = true; },
                commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: ParticleFieldTarget());
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                ExplicitControlWidth = -1f,
                VectorLayout = VectorRowLayout.HalfRowPairs,
                HalfRowFillWidth = true,
                VectorStepOverride = step,
                VectorFormatOverride = "%.3f",
                ComponentRanges = new Dictionary<int, (double Min, double Max)>
                {
                    [0] = (min, max),
                    [1] = (min, max),
                },
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            if (changed)
            {
                a = current.X;
                b = current.Y;
            }
            return changed;
        }

        private bool Vector2Row(string label, string id, ref XnaVector2 value,
            float min, float max, float step)
        {
            XnaVector2 current = value;
            bool changed = false;
            var descriptor = new PropertyFieldDescriptor
            {
                Key = ParticleKey(id),
                Label = label,
                ValueType = typeof(XnaVector2),
                Kind = PropertyFieldKind.Vector2,
                Min = min,
                Max = max,
                Step = step,
            };
            var binding = new DelegatePropertyBinding<XnaVector2>(
                descriptor, () => current, v => { current = v; changed = true; },
                commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: ParticleFieldTarget());
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                ExplicitControlWidth = -1f,
                VectorLayout = VectorRowLayout.HalfRowPairs,
                HalfRowFillWidth = true,
                VectorStepOverride = step,
                VectorFormatOverride = "%.3f",
                ComponentRanges = new Dictionary<int, (double Min, double Max)>
                {
                    [0] = (min, max),
                    [1] = (min, max),
                },
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            if (changed) value = current;
            return changed;
        }

        private bool ColorRow(string label, string id, ref XnaColor color)
        {
            XnaColor current = color;
            bool changed = false;
            var descriptor = new PropertyFieldDescriptor
            {
                Key = ParticleKey(id),
                Label = label,
                ValueType = typeof(XnaColor),
                Kind = PropertyFieldKind.Color,
            };
            var binding = new DelegatePropertyBinding<XnaColor>(
                descriptor, () => current, v => { current = v; changed = true; },
                commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: ParticleFieldTarget());
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                ColorFlags = ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            if (changed) color = current;
            return changed;
        }

        private bool EnumRow(string label, string id, Type enumType, int current,
            Action<int> apply)
        {
            int selected = current;
            bool changed = false;
            var descriptor = new PropertyFieldDescriptor
            {
                Key = ParticleKey(id),
                Label = label,
                ValueType = enumType,
                Kind = PropertyFieldKind.Enum,
                EnumType = enumType,
            };
            var binding = new DelegatePropertyBinding<object>(
                descriptor,
                () => Enum.ToObject(enumType, selected),
                v =>
                {
                    if (v is Enum parsed)
                    {
                        selected = Convert.ToInt32(parsed, System.Globalization.CultureInfo.InvariantCulture);
                        changed = true;
                    }
                },
                commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: ParticleFieldTarget());
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.InspectorStacked,
                ExplicitControlWidth = -1f,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            if (!changed) return false;
            apply(selected);
            return true;
        }

        private List<ParticleEmitterData> ReadEmitterList(Guid guid, string typeKey)
        {
            if (_app.GetProperty(guid, typeKey, EmitterDataProperty) is List<ParticleEmitterData> list)
                return list;
            return new List<ParticleEmitterData>();
        }

        private void Commit(Guid guid, string typeKey, List<ParticleEmitterData> data, string label)
        {
            foreach (ParticleEmitterData item in data) item.Normalize();
            _app.SetProperty(guid, typeKey, EmitterDataProperty, data);
            _previewDirty = true;   // 参数变了 ⇒ 下一帧同步到面板内预览（保留已发射粒子）
            _ = label; // 保留调用点语义；撤销命令名由属性名决定
        }
    }
}
