using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Windows.Forms;
using ImGuiNET;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Animation;
using StoneEngine.Editor.UI.PropertyEditors;
using StoneEngine.SceneAssets;
using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Editor.UI
{
    // ★ 别名必须放 namespace 声明内（外层 StoneEngine.ImGui 命名空间会遮蔽 ImGuiNET.ImGui 类型）
    using ImGui = ImGuiNET.ImGui;

    /// <summary>
    /// <b>动画时间轴编辑面板</b>：.anim 的可视化编辑（列表式帧轨 + 播放预览 + 保存）。
    /// <para>
    /// 职责：编辑一个 <see cref="AnimClipDefinition"/>（帧序列 / 每帧时长 / 默认帧时长 / 循环模式 /
    /// 播放速度 / 引用的 .sepa）→ 产出 <c>.anim</c>。sepa 提供矩形（唯一真相源），anim 提供时序。
    /// </para>
    /// <para>
    /// 两种打开方式：① <see cref="Open"/>（.anim 文件——已有剪辑）；② <see cref="OpenNewFromSepa"/>
    /// （.sepa → 新建：全部 regions 顺序导入为帧）。预览用面板自建 <see cref="AnimationPlayer"/>
    /// （不碰场景），经 ImGui 帧 delta 驱动。
    /// </para>
    /// </summary>
    public sealed class AnimEditorPanel
    {
        private readonly EditorApp _app;
        private readonly PropertyFieldHost _propertyFields;

        public AnimEditorPanel(EditorApp app)
        {
            _app = app;
            _propertyFields = new PropertyFieldHost(
                "AnimEditor",
                PropertyDrawerRegistry.CreateDefault(),
                new EditorPropertyEditorServices(app));
        }

        private bool _open;
        private string? _uri;                 // 入口文件（.anim，或新建模式的 .sepa）
        private bool _isNewFromSepa;          // 新建模式（尚未保存 .anim）
        private AnimClipDefinition _def = new();

        private AnimationPlayer _player = new();
        private AnimationClip? _clip;         // 预览用的运行时剪辑（definition 变更后重建）
        private bool _clipDirty = true;       // 需要重建剪辑
        private bool _dirty;                  // definition 未保存

        // ===== 外部修改检测（配合编辑器侧热重载）=====
        /// <summary>本面板最近一次读盘/写盘时该文件的修改时间（用于判断"磁盘上被外部改过"）。</summary>
        private DateTime _lastKnownMtimeUtc;
        /// <summary>外部变更检测节拍（≈0.5s 一次，避免每帧查文件系统）。</summary>
        private int _diskCheckTick;
        /// <summary>磁盘已变更但本地有未保存改动 ⇒ 提示用户（不静默覆盖）。</summary>
        private bool _externalChangePending;

        /// <summary>
        /// 是否应因磁盘修改时间变化而重载（纯函数，自检 4.6AE）：
        /// 任一时间为 default（文件不存在/尚未建立基线）⇒ false；仅在<b>前进</b>时 true。
        /// </summary>
        public static bool ShouldReloadOnMtime(DateTime previous, DateTime current)
            => previous != default && current != default && current > previous;

        /// <summary>安全读取文件修改时间（不存在/异常 ⇒ default）。</summary>
        private static DateTime SafeMtime(string? path)
        {
            try
            {
                return !string.IsNullOrEmpty(path) && System.IO.File.Exists(path)
                    ? System.IO.File.GetLastWriteTimeUtc(path)
                    : default;
            }
            catch { return default; }
        }

        private Texture2D? _tex;              // 共享纹理（自持，Close 时 Dispose）
        private nint _texId;
        private int _texW = 1, _texH = 1;
        private string? _texAsset;            // 已加载纹理对应的资产名（避免重复加载）
        private readonly List<string> _resolveWarnings = new();

        private int _selectedFrame = -1;
        private string? _loadError;
        /// <summary>事件方法下拉缓存（脚本程序集检索结果；「刷新方法列表」重建）。</summary>
        private IReadOnlyList<EventMethodOption>? _methodOptionsCache;
        /// <summary>事件 string 参数的编辑缓冲（ImGui InputText 需要持久引用）。</summary>
        private string _eventStringBuffer = string.Empty;
        /// <summary>时间轴上选中的事件（-1 = 无）。</summary>
        private int _selectedEvent = -1;
        /// <summary>属性轨道编辑：选中的轨道 / 关键帧（-1 = 无）与拖动状态。</summary>
        private int _selectedTrack = -1;
        private int _selectedKey = -1;
        private int _dragKeyTrack = -1;
        private int _dragKeyIndex = -1;
        /// <summary>「添加轨道」下拉的当前目标索引。</summary>
        private int _addTrackIndex;
        /// <summary>拖动关键帧的起始鼠标 X（死区判定：< 3px 视为"点击检查"不改时间）。</summary>
        private float _dragKeyStartX;
        /// <summary>预览求值器（与 <c>_def.Tracks</c> 平行；随定义变更重建，求值无每帧分配）。</summary>
        private readonly List<TrackBindingFactory.ITrackEvaluator?> _previewEvaluators = new();
        /// <summary>预览求值的分量缓冲（与求值器平行）。</summary>
        private readonly List<float[]> _previewBufs = new();
        /// <summary>正在拖动的事件（-1 = 未拖动）。</summary>
        private int _dragEventIndex = -1;
        /// <summary>拖动开始时锁定的帧区间（钳制上界已含 ε——事件只能在本帧播放区间内移动）。</summary>
        private float _dragEventFrameStart;
        private float _dragEventFrameEnd = 0f;

        // 操作反馈条（2.5s 淡出）
        private string? _statusMsg;
        private bool _statusOk;
        private double _statusUntil;

        private const float FrameThumbSize = 40f;

        /// <summary>打开 .anim 文件进行编辑。</summary>
        public void Open(string uri)
        {
            _uri = uri;
            _isNewFromSepa = false;
            _open = true;
            Reload();
        }

        /// <summary>以 .sepa 为基础新建动画剪辑（全部 regions 顺序导入为帧，默认时长）。</summary>
        public void OpenNewFromSepa(string sepaUri)
        {
            _uri = sepaUri;
            _isNewFromSepa = true;
            _open = true;
            Reload();
        }

        public bool IsOpen => _open;
        public string? Uri => _uri;
        public bool HasTexture => _texId != 0;
        public void Activate() => _open = true;

        /// <summary>请求关闭（自检冒烟在绘制若干帧后自动关闭面板，避免影响后续截帧断言）。</summary>
        public void RequestClose() => _open = false;

        /// <summary>
        /// 自检冒烟用：强制选中某个标签页（0=帧序列 / 1=时间轴编辑；-1=不强制）。
        /// 使冒烟能逐帧覆盖**全部三个 tab** 的绘制路径（此前只画「帧序列」⇒ 属性轨道 tab 的问题逃过验证）。
        /// </summary>
        public int SelfCheckForcedTab { get; set; } = -1;

        // ==================== 加载 ====================

        private void Reload()
        {
            _loadError = null;
            _selectedFrame = -1;
            _dirty = false;
            _externalChangePending = false;
            _lastKnownMtimeUtc = SafeMtime(_uri);   // 建立/刷新基线（避免把自己的读盘当成"外部变更"）
            _resolveWarnings.Clear();

            if (_isNewFromSepa)
            {
                // 新建模式：sepa 资产名（Content 相对、无扩展名）+ regions 顺序成帧
                string? asset = SepaAssetNameFromUri(_uri!);
                _def = new AnimClipDefinition { SepaAsset = asset, Name = Path.GetFileNameWithoutExtension(_uri!) };
                if (asset == null)
                {
                    _loadError = "无法从路径推断 .sepa 资产名（请在工程 Content 目录内使用）";
                    return;
                }
                var sepa = TryLoadSepa(asset);
                if (sepa == null)
                {
                    _loadError = $"无法读取 .sepa 资产「{asset}」（Content 内未注册或解析失败）";
                    return;
                }
                foreach (var r in sepa.Regions)
                    _def.Frames.Add(new AnimClipFrame { Region = r.Name });
                _clipDirty = true;
                FlashStatus($"已从 .sepa 导入 {_def.Frames.Count} 个区域（保存后生成 .anim）", true);
                return;
            }

            var warnings = new List<string>();
            var loaded = AnimClipDefinition.LoadFromFile(_uri!, Path.GetFileNameWithoutExtension(_uri!), warnings);
            if (loaded == null)
            {
                _loadError = $"无法解析 .anim：{string.Join("；", warnings)}";
                return;
            }
            _def = loaded;
            if (_def.Frames.Count > 0) _selectedFrame = 0;
            _clipDirty = true;
        }

        private SepaAtlas? TryLoadSepa(string assetName)
        {
            try
            {
                var rm = _app.GetService<StoneEngine.Core.IResourceManager>();
                byte[]? bytes = rm?.Load<byte[]>(assetName);
                if (bytes == null) return null;
                return SepaAtlas.LoadFromJson(System.Text.Encoding.UTF8.GetString(bytes), _resolveWarnings);
            }
            catch (Exception ex)
            {
                _resolveWarnings.Add($"[AnimEditor] .sepa「{assetName}」加载失败：{ex.Message}");
                return null;
            }
        }

        /// <summary>入口文件路径 → Content 相对资产名（无扩展名）；不在 Content 内返回 null。</summary>
        private string? SepaAssetNameFromUri(string uri)
        {
            var project = _app.Project;
            if (project == null) return null;
            try
            {
                string rel = Path.GetRelativePath(project.ContentDir, uri);
                if (rel.StartsWith("..", StringComparison.Ordinal)) return null;
                return AnimClipDefinition.NormalizeAssetName(rel);
            }
            catch { return null; }
        }

        // ==================== 绘制 ====================

        public void Draw()
        {
            if (!_open) { Close(); return; }
            if (_app.ImGui == null) return;
            if (string.IsNullOrEmpty(_uri)) return;

            string title = _isNewFromSepa
                ? $"新建动画 - {Path.GetFileNameWithoutExtension(_uri)}{(_dirty ? " *" : "")}"
                : $"动画编辑 - {Path.GetFileName(_uri)}{(_dirty ? " *" : "")}";
            ImGui.SetNextWindowSize(new Vector2(980, 620), ImGuiCond.FirstUseEver);
            bool open = true;
            if (!ImGui.Begin($"{title}###anim_editor_{_uri}", ref open, ImGuiWindowFlags.NoScrollbar))
            {
                ImGui.End();
                if (!open) { _open = false; Close(); }
                return;
            }

            try
            {
                if (_loadError != null)
                {
                    ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), _loadError);
                    return;
                }

                EnsureClip();
                // ★ 预览推进：面板自建播放器经 ImGui 帧 delta 驱动
                //   （曾漏此调用 ⇒ 播放器永不推进，「播放」按钮无任何效果）
                if (_player.IsPlaying && !_player.IsPaused)
                    _player.Update(ImGui.GetIO().DeltaTime);
                DrawToolbar();

                var avail = ImGui.GetContentRegionAvail();
                float previewW = Math.Max(200f, avail.X * 0.42f);
                float statusH = ImGui.GetTextLineHeightWithSpacing() * 1.6f;
                float bodyH = Math.Max(120f, avail.Y - statusH);

                // 左：预览
                ImGui.BeginChild("##anim_preview", new Vector2(previewW, bodyH), ImGuiChildFlags.None,
                    ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoMove);
                DrawPreview();
                ImGui.EndChild();

                // 右：标签页（帧序列 | 事件）——两块各自获得完整高度，不互相挤压
                ImGui.SameLine(0f, ImGui.GetStyle().ItemSpacing.X);
                ImGui.BeginChild("##anim_right", new Vector2(Math.Max(120f, avail.X - previewW - ImGui.GetStyle().ItemSpacing.X), bodyH));
                if (ImGui.BeginTabBar("##anim_tabs"))
                {
                    bool framesTabOpen = true;
                    if (ImGui.BeginTabItem("帧序列", ref framesTabOpen,
                            SelfCheckForcedTab == 0 ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
                    {
                        // ★ 每个标签页包一层滚动容器：内容超出时可滚轮查看（不再裁剪底部控件）
                        ImGui.BeginChild("##frames_scroll", new Vector2(0f, 0f));
                        DrawFrameList();
                        ImGui.EndChild();
                        ImGui.EndTabItem();
                    }
                    // ★ 外部变更检测（≈0.5s）：文件被外部改动 ⇒ 无未保存改动则自动重载；有则提示
                    if (++_diskCheckTick >= 30)
                    {
                        _diskCheckTick = 0;
                        var mtime = SafeMtime(_uri);
                        if (ShouldReloadOnMtime(_lastKnownMtimeUtc, mtime))
                        {
                            if (!_dirty)
                            {
                                _lastKnownMtimeUtc = mtime;
                                Reload();
                                FlashStatus("检测到磁盘上的动画文件变更，已自动重新加载", true);
                            }
                            else
                            {
                                _externalChangePending = true;   // 有未保存改动：提示，绝不静默覆盖
                            }
                        }
                    }
                    if (_externalChangePending)
                    {
                        ImGui.TextColored(new Vector4(1f, 0.55f, 0.2f, 1f),
                            "！磁盘上的该 .anim 已被修改（当前有未保存改动）");
                        ImGui.SameLine();
                        if (ImGui.SmallButton("重新加载（丢弃未保存改动）"))
                        {
                            _externalChangePending = false;
                            _lastKnownMtimeUtc = SafeMtime(_uri);
                            Reload();
                        }
                        ImGui.Separator();
                    }

                    bool timelineTabOpen = true;
                    if (ImGui.BeginTabItem("时间轴编辑", ref timelineTabOpen,
                            SelfCheckForcedTab == 1 ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
                    {
                        ImGui.BeginChild("##timeline_scroll", new Vector2(0f, 0f));
                        DrawTimelineEditorTab();
                        ImGui.EndChild();
                        ImGui.EndTabItem();
                    }
                    ImGui.EndTabBar();
                }
                ImGui.EndChild();

                // 状态行（反馈条 + 解析告警）
                if (_statusMsg != null)
                {
                    double now = ImGui.GetTime();
                    if (now >= _statusUntil) _statusMsg = null;
                    else
                    {
                        float alpha = (float)Math.Clamp((_statusUntil - now) / 0.6, 0.0, 1.0);
                        ImGui.TextColored(_statusOk
                            ? new Vector4(0.3f, 1f, 0.4f, alpha)
                            : new Vector4(1f, 0.4f, 0.4f, alpha), _statusMsg);
                    }
                }
                else if (_clip is { IsEmpty: true })
                {
                    ImGui.TextColored(new Vector4(1f, 0.6f, 0.2f, 1f), "剪辑为空或全部帧的 region 引用失效——检查 .sepa 是否匹配");
                }
                else
                {
                    ImGui.TextDisabled($"总时长 {_def.TotalDuration:0.###}s ｜ 帧 {_def.Frames.Count} ｜ " +
                        (_isNewFromSepa ? "新建模式（保存产出 .anim）" : $"速度 {_def.Speed:0.##}×"));
                }
            }
            finally
            {
                ImGui.End();
                if (!open) { _open = false; Close(); }
            }
        }

        private void DrawToolbar()
        {
            // 播放控制
            bool playing = _player.IsPlaying && !_player.IsPaused;
            if (ImGui.Button(playing ? "暂停" : "播放", new Vector2(64, 0)))
            {
                if (playing) _player.Pause();
                else if (_player.IsPaused) _player.Resume();
                else if (_clip != null) _player.Play(_clip);
            }
            ImGui.SameLine();
            if (ImGui.Button("停止", new Vector2(64, 0)))
            {
                _player.Stop();
                if (_clip != null) _player.Play(_clip);   // 停止后停在第 0 帧（保持可预览）
                _player.Pause();
                _player.Seek(0f);
            }
            ImGui.SameLine();
            ImGui.TextDisabled($"帧 {(_clip?.FrameCount == 0 ? "-" : (_player.FrameIndex + 1).ToString())}/{_clip?.FrameCount ?? 0}");

            ImGui.SameLine();
            var loopNames = Enum.GetNames(typeof(AnimationLoopMode));
            var loopChoices = new List<PropertyChoice>(loopNames.Length);
            for (int i = 0; i < loopNames.Length; i++)
                loopChoices.Add(new PropertyChoice(
                    i.ToString(System.Globalization.CultureInfo.InvariantCulture), loopNames[i]));
            var loopDesc = new PropertyFieldDescriptor
            {
                Key = "anim.loop", Label = "循环", ValueType = typeof(string),
                Kind = PropertyFieldKind.Choice, Choices = loopChoices,
            };
            var loopBinding = new DelegatePropertyBinding<string>(
                loopDesc,
                () => ((int)_def.LoopMode).ToString(System.Globalization.CultureInfo.InvariantCulture),
                v =>
                {
                    if (!int.TryParse(v, System.Globalization.NumberStyles.Integer,
                            System.Globalization.CultureInfo.InvariantCulture, out int selected)
                        || selected < 0 || selected >= loopNames.Length)
                        return;
                    _def.LoopMode = (AnimationLoopMode)selected;
                    MarkDirty();
                },
                commitPolicy: FieldCommitPolicy.DraftOnly,
                stateTargetKey: "Anim/loop");
            _propertyFields.Draw(loopBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = 120f,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });

            ImGui.SameLine();
            var speedDesc = new PropertyFieldDescriptor
            {
                Key = "anim.speed", Label = "速度", ValueType = typeof(float),
                Kind = PropertyFieldKind.Float, Min = 0.05, Max = 8, Step = 0.01,
            };
            var speedBinding = new DelegatePropertyBinding<float>(
                speedDesc, () => _def.Speed,
                speed =>
                {
                    _def.Speed = MathF.Max(0.05f, speed);
                    _player.PlaybackSpeed = _def.Speed;
                    _dirty = true;
                },
                commitPolicy: FieldCommitPolicy.DraftOnly,
                stateTargetKey: "Anim/speed");
            _propertyFields.Draw(speedBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = -96f,
                NumericMode = NumericFieldMode.Drag,
                NumericStepOverride = 0.01,
                FormatOverride = "速度 %.2f×",
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGui.SameLine();
            if (ImGui.Button("保存 .anim", new Vector2(-1, 0)))
                SaveAnim();
            ImGui.Separator();
        }

        /// <summary>重建预览求值器（定义变更后调用；与 Tracks 平行，长度一致）。</summary>
        private void RebuildPreviewEvaluators()
        {
            _previewEvaluators.Clear();
            _previewBufs.Clear();
            foreach (var t in _def.Tracks)
            {
                _previewEvaluators.Add(TrackBindingFactory.CreateEvaluator(t));
                _previewBufs.Add(new float[Math.Max(1, t.ValueLength)]);
            }
        }

        /// <summary>
        /// 预览用轨道求值复合：位置/旋转<b>求和</b>、缩放<b>逐分量乘</b>、tint 取 <c>SpriteTint</c>。
        /// <para>
        /// <b>近似预览边界</b>：只体现"精灵本体"的位置/缩放/旋转/着色，
        /// <b>不体现</b>子节点继承、物化、离屏描边、材质等——与运行时真实渲染可能有细微差异。
        /// </para>
        /// </summary>
        private void EvalPreviewTracks(float time, out Vector2 offset, out float rotation,
            out Vector2 scale, out uint tint)
        {
            offset = Vector2.Zero;
            rotation = 0f;
            scale = Vector2.One;
            tint = 0xFFFFFFFFu;   // 白色 = 不着色
            for (int i = 0; i < _def.Tracks.Count && i < _previewEvaluators.Count; i++)
            {
                var evaluator = _previewEvaluators[i];
                if (evaluator == null) continue;
                var buf = _previewBufs[i];
                if (buf.Length < evaluator.Length) continue;
                evaluator.Evaluate(time, buf);
                switch (_def.Tracks[i].Target)
                {
                    case TrackTarget.TransformPosition2D:
                    case TrackTarget.SpritePosition:
                        offset += new Vector2(buf[0], buf[1]);
                        break;
                    case TrackTarget.TransformRotation2D:
                    case TrackTarget.SpriteRotation:
                        rotation += buf[0];
                        break;
                    case TrackTarget.TransformScale2D:
                    case TrackTarget.SpriteScale:
                        scale *= new Vector2(buf[0], buf[1]);
                        break;
                    case TrackTarget.SpriteTint:
                        tint = TrackBindingFactory.PackTint(buf[0], buf[1], buf[2], buf[3]);
                        break;
                }
            }
        }

        private void DrawPreview()
        {
            var avail = ImGui.GetContentRegionAvail();
            var size = new Vector2(Math.Max(1f, avail.X), Math.Max(1f, avail.Y));
            ImGui.BeginChild("##anim_preview_area", size, ImGuiChildFlags.None,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoMove);
            var origin = ImGui.GetCursorScreenPos();
            var dl = ImGui.GetWindowDrawList();

            // 棋盘背景（透明像素可视化；固定于视口）
            const float cell = 8f;
            const uint c1 = 0xFFC8C8C8, c2 = 0xFFF2F2F2;
            for (float y = 0f; y < size.Y; y += cell)
            {
                float h = Math.Min(cell, size.Y - y);
                for (float x = 0f; x < size.X; x += cell)
                {
                    float w = Math.Min(cell, size.X - x);
                    bool alt = (((int)(x / cell) + (int)(y / cell)) & 1) == 0;
                    dl.AddRectFilled(new Vector2(origin.X + x, origin.Y + y),
                        new Vector2(origin.X + x + w, origin.Y + y + h), alt ? c2 : c1);
                }
            }

            // 当前帧（region uv 裁剪；单纹理复用）+ ★ 应用属性轨道效果（位置/缩放/旋转/tint）
            var src = CurrentFrameRect();
            if (_texId != 0 && src is { Width: > 0, Height: > 0 } r)
            {
                var uv0 = new Vector2(r.X / (float)_texW, r.Y / (float)_texH);
                var uv1 = new Vector2((r.X + r.Width) / (float)_texW, (r.Y + r.Height) / (float)_texH);
                float fit = Math.Min(size.X / r.Width, size.Y / r.Height) * 0.9f;
                var drawSize = new Vector2(r.Width * fit, r.Height * fit);

                EvalPreviewTracks(_player.CurrentTime, out var offset, out var rotation, out var scale, out var tint);

                // 中心 = 预览区中心 + 位置轨道偏移（偏移按像素直接叠加，不做 fit 缩放）
                var center = origin + (size - drawSize) * 0.5f + drawSize * 0.5f + offset;
                float halfX = MathF.Max(0.5f, drawSize.X * scale.X * 0.5f);
                float halfY = MathF.Max(0.5f, drawSize.Y * scale.Y * 0.5f);
                float cos = MathF.Cos(rotation), sin = MathF.Sin(rotation);
                Vector2 Rot(float x, float y)
                    => new(center.X + x * cos - y * sin, center.Y + x * sin + y * cos);
                var p1 = Rot(-halfX, -halfY);   // 左上
                var p2 = Rot(halfX, -halfY);    // 右上
                var p3 = Rot(halfX, halfY);     // 右下
                var p4 = Rot(-halfX, halfY);    // 左下
                // UV 与四角按同序对应（左上→右上→右下→左下）
                dl.AddImageQuad((IntPtr)_texId, p1, p2, p3, p4,
                    uv0, new Vector2(uv1.X, uv0.Y), uv1, new Vector2(uv0.X, uv1.Y), tint);
                // 描边（四角连线）
                const uint edge = 0xFF404040u;
                dl.AddLine(p1, p2, edge);
                dl.AddLine(p2, p3, edge);
                dl.AddLine(p3, p4, edge);
                dl.AddLine(p4, p1, edge);
            }
            else
            {
                dl.AddText(origin + new Vector2(8, 8), 0xFF808080, "（无可用帧——region 引用失效或未导入）");
            }
            ImGui.EndChild();
        }

        /// <summary>
        /// 「属性轨道」标签页：Unity 式属性关键帧编辑（与帧序列/事件共用同一播放头与时间刻度）。
        /// 目标为预置的 7 个（见 <see cref="TrackTargetInfo"/>），关键帧值按类型用对应控件编辑。
        /// </summary>
        private void DrawTracksSection()
        {
            ImGui.TextDisabled("属性轨道");

            // 添加轨道（目标下拉，显示中文标签）
            var targets = TrackTargetInfo.All;
            var targetLabels = new string[targets.Count];
            for (int i = 0; i < targets.Count; i++) targetLabels[i] = TrackTargetInfo.LabelOf(targets[i]);
            ImGui.SetNextItemWidth(240f);
            ImGui.Combo("##track_add", ref _addTrackIndex, targetLabels, targetLabels.Length);
            ImGui.SameLine();
            if (ImGui.Button("添加轨道", new Vector2(90f, 0f)))
            {
                var target = targets[Math.Clamp(_addTrackIndex, 0, targets.Count - 1)];
                var track = new AnimTrackDefinition { Target = target };
                // 起点关键帧：优先记录场景实时值；读不到则用类型零值（用户随后可手动改）
                var liveNode = SelectedLiveNode();
                float[]? cur = liveNode != null ? TrackBindingFactory.ReadValue(liveNode, target) : null;
                track.AddKeyframe(0f, cur ?? ZeroValue(track.ValueLength));
                _def.Tracks.Add(track);
                _selectedTrack = _def.Tracks.Count - 1;
                _selectedKey = 0;
                MarkDirty();
                FlashStatus(cur != null
                    ? $"已添加轨道：{TrackTargetInfo.LabelOf(target)}（起点记录当前值）"
                    : $"已添加轨道：{TrackTargetInfo.LabelOf(target)}（未读到实时值，已用零值起点）", true);
            }
            ImGui.SameLine();
            ImGui.TextDisabled($"共 {_def.Tracks.Count} 条");

            if (_def.Tracks.Count == 0)
            {
                ImGui.TextDisabled("无轨道");
                return;
            }

            // 轨道列表 + 选中轨道的关键帧编辑
            for (int i = 0; i < _def.Tracks.Count; i++)
                DrawTrackRow(i, _def.Tracks[i]);
        }

        /// <summary>类型零值（添加轨道时的默认起点值）。</summary>
        private static float[] ZeroValue(int length) => new float[length];

        /// <summary>当前选中的场景节点（「记录当前值」数据源；无则 null）。</summary>
        private StoneEngine.Nodes.Node? SelectedLiveNode()
        {
            var guid = _app.SelectedNodeGuid;
            return guid is Guid g ? _app.FindLiveNode(g) : null;
        }

        /// <summary>单条轨道的详情与控制（回绕模式 / 删除 / 目标信息）。</summary>
        private void DrawTrackRow(int index, AnimTrackDefinition track)
        {
            ImGui.PushID($"anim_track{index}");
            bool selected = index == _selectedTrack;

            // ★ 选中高亮：自绘「整行」矩形（不再依赖 Selectable 的选中态）——
            //   Selectable 的高亮只覆盖自身宽度，同行还有 Combo/按钮等独立控件 ⇒
            //   窄面板时看起来像"左/中/右三段式"（曾报）。规范见 docs/CodeWiki/15-editor.md：
            //   选中行被列边界硬切断 ⇒ 一律改用「整行背景」。
            // 按需求：属性轨道**列表行不展示任何选中/焦点样式**（选中态仅用于驱动下方关键帧编辑区）。
            float availW = MathF.Max(40f, ImGui.GetContentRegionAvail().X);

            // ★ Selectable 必须给显式宽度：默认宽度=文本宽度（中文长标签会撑满整行），
            //   同行后续控件（回绕下拉/删除按钮）会被挤到下一行——曾踩排版错乱。
            //   高亮由上面整行底 + 下方整行框负责 ⇒ 这里 selected 传 false。
            float selectableW = MathF.Max(120f,
                availW - 90f - 80f - ImGui.GetStyle().ItemSpacing.X * 2f - 8f);
            if (ImGui.Selectable($"{index}: {TrackTargetInfo.LabelOf(track.Target)}", false,
                    ImGuiSelectableFlags.None, new Vector2(selectableW, 0f)))
            {
                // ★ 仅在切换到不同轨道时清关键帧选择：同轨再次点击应保留（否则数值编辑区会消失——曾报）
                if (_selectedTrack != index) _selectedKey = -1;
                _selectedTrack = index;
            }
            // 关键帧数/时长等细节不再挤进行内文本（避免截断）——移入悬停提示
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip($"目标：{TrackTargetInfo.LabelOf(track.Target)}\n" +
                                 $"关键帧：{track.Keyframes.Count}\n" +
                                 $"轨道时长：{track.Duration:0.###}s\n回绕：{track.WrapMode}");
            }
            ImGui.SameLine();
            var wrapNames = Enum.GetNames(typeof(TrackWrapMode));
            var wrapChoices = new List<PropertyChoice>(wrapNames.Length);
            for (int i = 0; i < wrapNames.Length; i++)
                wrapChoices.Add(new PropertyChoice(
                    i.ToString(System.Globalization.CultureInfo.InvariantCulture), wrapNames[i]));
            var wrapDesc = new PropertyFieldDescriptor
            {
                Key = "anim.wrap", Label = "回绕", ValueType = typeof(string),
                Kind = PropertyFieldKind.Choice, Choices = wrapChoices,
            };
            var wrapBinding = new DelegatePropertyBinding<string>(
                wrapDesc,
                () => ((int)track.WrapMode).ToString(System.Globalization.CultureInfo.InvariantCulture),
                v =>
                {
                    if (!int.TryParse(v, System.Globalization.NumberStyles.Integer,
                            System.Globalization.CultureInfo.InvariantCulture, out int selected)
                        || selected < 0 || selected >= wrapNames.Length)
                        return;
                    track.WrapMode = (TrackWrapMode)selected;
                    MarkDirty();
                },
                commitPolicy: FieldCommitPolicy.DraftOnly,
                stateTargetKey: $"Anim/track/{index}/wrap");
            _propertyFields.Draw(wrapBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = 90f,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGui.SameLine();
            if (ImGui.Button("删除轨道", new Vector2(80f, 0f)))
            {
                _def.Tracks.RemoveAt(index);
                _selectedTrack = -1;
                _selectedKey = -1;
                MarkDirty();
                FlashStatus("已删除轨道", true);
                ImGui.PopID();
                return;
            }

            // —— 选中轨道的关键帧编辑 ——
            if (selected)
            {
                ImGui.Separator();
                if (ImGui.Button("在播放头记录关键帧", new Vector2(150f, 0f)))
                {
                    float t = MathF.Max(0f, _player.CurrentTime);
                    var liveNode = SelectedLiveNode();
                    float[]? cur = liveNode != null ? TrackBindingFactory.ReadValue(liveNode, track.Target) : null;
                    float[] fallback = track.Keyframes.Count > 0
                        ? track.Keyframes[^1].Value
                        : ZeroValue(track.ValueLength);
                    var newKf = track.AddKeyframe(t, cur ?? fallback);
                    _selectedKey = track.Keyframes.IndexOf(newKf);
                    MarkDirty();
                    FlashStatus(cur != null
                        ? $"已在 {t:0.###}s 记录当前值（{TrackTargetInfo.LabelOf(track.Target)}）"
                        : $"已在 {t:0.###}s 记录（未读到实时值，沿用上一关键帧值）", cur != null);
                }
                ImGui.SameLine();
                if (ImGui.Button("删除关键帧", new Vector2(90f, 0f))
                    && _selectedKey >= 0 && _selectedKey < track.Keyframes.Count)
                {
                    track.Keyframes.RemoveAt(_selectedKey);
                    _selectedKey = Math.Min(_selectedKey, track.Keyframes.Count - 1);
                    MarkDirty();
                }

                if (_selectedKey >= 0 && _selectedKey < track.Keyframes.Count)
                {
                    var kf = track.Keyframes[_selectedKey];
                    string keyState = $"Anim/track/{_selectedTrack}/key/{_selectedKey}";
                    var timeDesc = new PropertyFieldDescriptor
                    {
                        Key = "anim.kfTime", Label = "时间", ValueType = typeof(float),
                        Kind = PropertyFieldKind.Float, Min = 0, Max = MathF.Max(0.001f, _def.TotalDuration),
                        Step = 0.005,
                    };
                    var timeBinding = new DelegatePropertyBinding<float>(
                        timeDesc, () => kf.Time,
                        kt =>
                        {
                            kf.Time = MathF.Max(0f, kt);
                            track.SortKeyframes();
                            _selectedKey = track.Keyframes.IndexOf(kf);
                            MarkDirty();
                        },
                        commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: keyState + "/time");
                    _propertyFields.Draw(timeBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = 100f,
                        NumericMode = NumericFieldMode.Drag,
                        NumericStepOverride = 0.005,
                        FormatOverride = "%.3f s",
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    ImGui.SameLine();
                    EditKeyframeValue(track, kf);
                    ImGui.SameLine();
                    var easeDesc = new PropertyFieldDescriptor
                    {
                        Key = "anim.kfEase", Label = "缓动", ValueType = typeof(EaseType),
                        Kind = PropertyFieldKind.Enum, EnumType = typeof(EaseType),
                    };
                    var easeBinding = new DelegatePropertyBinding<EaseType>(
                        easeDesc, () => kf.Ease,
                        ease =>
                        {
                            kf.Ease = ease;
                            MarkDirty();
                        },
                        commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: keyState + "/ease");
                    _propertyFields.Draw(easeBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = 110f,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    ImGui.SameLine();
                    ImGui.TextDisabled($"关键帧 {_selectedKey}/{track.Keyframes.Count - 1}");
                }
            }

            ImGui.PopID();
        }

        /// <summary>按值类型编辑关键帧值（Float 拖拽 / Vector2 双轴 / Color 取色，Color 归一 0..1）。</summary>
        private void EditKeyframeValue(AnimTrackDefinition track, AnimKeyframeDefinition kf)
        {
            var v = kf.Value;
            string stateKey = $"Anim/track/{_selectedTrack}/key/{_selectedKey}/value";
            switch (track.ValueType)
            {
                case TrackValueType.Float:
                {
                    float x = v.Length > 0 ? v[0] : 0f;
                    var desc = new PropertyFieldDescriptor
                    {
                        Key = "anim.kfValue", Label = "值", ValueType = typeof(float),
                        Kind = PropertyFieldKind.Float, Min = 0, Max = 0, Step = 0.01,
                    };
                    var binding = new DelegatePropertyBinding<float>(
                        desc, () => x,
                        value =>
                        {
                            kf.Value = new[] { value };
                            MarkDirty();
                        },
                        commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: stateKey);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = 90f,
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
                    var vec = new Vector2(v.Length > 1 ? v[0] : 0f, v.Length > 1 ? v[1] : 0f);
                    var desc = new PropertyFieldDescriptor
                    {
                        Key = "anim.kfValue", Label = "值", ValueType = typeof(Vector2),
                        Kind = PropertyFieldKind.Vector2, Min = 0, Max = 0,
                    };
                    var binding = new DelegatePropertyBinding<Vector2>(
                        desc, () => vec,
                        value =>
                        {
                            kf.Value = new[] { value.X, value.Y };
                            MarkDirty();
                        },
                        commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: stateKey);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = 150f,
                        VectorLayout = VectorRowLayout.NativeDragN,
                        VectorStepOverride = 0.5,
                        VectorFormatOverride = "%.3f",
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                default: // Color
                {
                    var col = new System.Numerics.Vector4(
                        v.Length > 3 ? v[0] : 1f, v.Length > 3 ? v[1] : 1f,
                        v.Length > 3 ? v[2] : 1f, v.Length > 3 ? v[3] : 1f);
                    var desc = new PropertyFieldDescriptor
                    {
                        Key = "anim.kfColor", Label = "值", ValueType = typeof(System.Numerics.Vector4),
                        Kind = PropertyFieldKind.Color,
                    };
                    var binding = new DelegatePropertyBinding<System.Numerics.Vector4>(
                        desc, () => col,
                        value =>
                        {
                            kf.Value = new[] { value.X, value.Y, value.Z, value.W };
                            MarkDirty();
                        },
                        commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: stateKey);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = 200f,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
            }
        }

        /// <summary>
        /// <b>「时间轴编辑」页</b>：上方为合并时间轴（事件标记带 + 帧缩略图 + 属性轨道行，共享同一刻度与播放头），
        /// 下方为两区编辑——「事件」（时间标记：方法/参数）与「属性轨道」（关键帧：目标/回绕/时间/值/缓动）。
        /// </summary>
        private void DrawTimelineEditorTab()
        {
            DrawTimeline();

            ImGui.Separator();
            DrawEventsSection();

            ImGui.Separator();
            DrawTracksSection();
        }

        /// <summary>
        /// <b>合并时间轴</b>：顶部事件标记带（RulerH）+ 帧缩略图区（DrawFrameStrip）+ 属性轨道行（rowH × N），
        /// 秒刻度与播放头贯穿全部。
        /// <para>
        /// <b>命中优先级</b>（单次点击只命中一类）：事件标记（仅标记带内，≤8px）&gt; 关键帧菱形（仅轨道行内，≤7px）
        /// &gt; 帧块（缩略图区内，点击切帧预览）&gt; 轨道行（仅切轨）。
        /// <b>钳制规则各自保持</b>：事件 = 所属帧区间；关键帧 = 轨道时长 + 3px 拖动死区。
        /// <b>右键</b>时间轴空白处可在该位置添加事件标记（钳制到所属帧区间）。
        /// </para>
        /// </summary>
        private void DrawTimeline()
        {
            float dur = TimelineDuration();
            var avail = ImGui.GetContentRegionAvail();
            float w = MathF.Max(80f, avail.X - 4f);
            const float RulerH = 22f;          // 顶部事件标记带（加大：视觉更清晰）
            const float StripH = 72f;          // 帧缩略图区高度（加大：帧画面更可辨）
            const float RowH = 34f;            // ★ 关键帧轨道行高（加高：菱形点选更精确）
            const float MinPerFramePx = 96f;   // ★ 每帧在时间轴上的最小像素宽（决定"铺得多开"）
            const float MinPerSecPx = 200f;    // ★ 每秒最小像素宽（两者取大 ⇒ 不足则横向滚动）
            float stripH = _def.Frames.Count > 0 ? StripH : 6f;
            float h = RulerH + stripH + RowH * _def.Tracks.Count;
            const float pad = 8f;              // 数据区两侧留白（t=0/dur 不贴边）

            // ★ 时间轴"完整铺开"：内容宽取 可用宽 / 时间×最小像素 / 帧数×每帧最小像素 的较大者；
            //   超出可用宽时由横向滚动容器提供滚动 ⇒ 每帧时长占比看得清
            //   （逐帧动画不做插值，故不引入"帧间隔"概念）。
            float contentW = MathF.Max(w,
                MathF.Max(dur * MinPerSecPx, _def.Frames.Count * MinPerFramePx + pad * 2f));

            // ★ 横向滚动容器：高度预留滚动条，保证时间轴本体完整可见
            float scrollbarH = ImGui.GetStyle().ScrollbarSize;
            ImGui.BeginChild("##tl_scroll", new Vector2(0f, h + scrollbarH + 2f), ImGuiChildFlags.None,
                ImGuiWindowFlags.HorizontalScrollbar);

            var dl = ImGui.GetWindowDrawList();

            // ★ 禁用导航高亮（否则点击后 ImGui 会画蓝框）
            ImGui.PushItemFlag(ImGuiItemFlags.NoNav, true);
            ImGui.InvisibleButton("##anim_timeline", new Vector2(contentW, h));
            ImGui.PopItemFlag();
            bool hovered = ImGui.IsItemHovered();
            bool active = ImGui.IsItemActive();
            var mouse = ImGui.GetMousePos();

            // ★★ 绘制基准改用 ImGui 的**权威 item 矩形**（GetItemRectMin/Max）：
            //    此前用手算 origin/w/h ⇒ 一旦与实际 item 有偏差（换行/裁剪/尺寸取整），
            //    选中框等会被"切掉一半"看起来像断裂（曾报：左段下垂 / 中间缺失 / 右段外突）。
            //    ★ 同时把所有绘制**钳制在该矩形内**，保证任何情况下都是完整、平直、连续的图形。
            var tlMin = ImGui.GetItemRectMin();
            var tlMax = ImGui.GetItemRectMax();
            float originX = tlMin.X;
            float originY = tlMin.Y;
            float tlW = MathF.Max(1f, tlMax.X - tlMin.X);
            float plotX0 = originX + pad;
            float plotW = MathF.Max(1f, tlW - pad * 2f);
            // ★ 刻度密度带下限：保证帧与轨道在时间轴上"铺得开"（否则 8 帧挤在面板宽里看不出占比）
            float pxPerSec = MathF.Max(plotW / dur, MathF.Max(MinPerSecPx,
                _def.Frames.Count > 0 ? _def.Frames.Count * MinPerFramePx / dur : 0f));

            uint rowBgA = ImGui.GetColorU32(ImGuiCol.FrameBg);
            uint rowBgB = ImGui.GetColorU32(ImGuiCol.FrameBgHovered);
            uint borderCol = ImGui.GetColorU32(ImGuiCol.Border);
            uint dimCol = ImGui.GetColorU32(ImGuiCol.TextDisabled);

            // 分区（全部按权威矩形推导，并钳制在 [tlMin.Y, tlMax.Y] 内）
            float rulerTop = originY;
            float rulerBottom = MathF.Min(rulerTop + RulerH, tlMax.Y);
            float stripTop = rulerBottom;
            float stripBottom = MathF.Min(stripTop + stripH, tlMax.Y);
            float rowsTop = stripBottom;
            float bottom = tlMax.Y;
            // 轨道行高**自适应**：空间不足时压缩，保证每行完整落在可视区内（不越界即不会被裁）
            // ★ 下限提高到 24px：空间紧张时也不与相邻行过近（14px 时菱形极易误选）
            float rowH = _def.Tracks.Count > 0
                ? MathF.Max(24f, (bottom - rowsTop) / _def.Tracks.Count)
                : RowH;

            // ① 帧缩略图区（完整时间线：块宽 ∝ 每帧时长；点击切帧预览、悬停帧名）
            if (_def.Frames.Count > 0)
                DrawFrameStrip(dl, plotX0, pxPerSec, dur, stripTop, stripBottom, hovered, mouse);

            // ①b ★ 覆盖"所有经过的时间"：时间轴总长取 max(帧时长和, 轨道最长)（见 TimelineDuration），
            //     若轨道比帧序列更长，在帧块之后标出「轨道区」⇒ 完整时间跨度一目了然。
            float framesEndX = plotX0 + MathF.Min(dur, _def.TotalDuration) * pxPerSec;
            if (_def.TracksDuration > _def.TotalDuration && framesEndX < tlMax.X - 4f)
            {
                dl.AddRectFilled(new Vector2(framesEndX, stripTop), new Vector2(tlMax.X, stripBottom), 0x28000000u);
                if (tlMax.X - framesEndX >= 52f)
                    dl.AddText(new Vector2(framesEndX + 4f, stripTop + 3f), dimCol, "轨道区");
            }
            // ①c 时间轴终点标注：直接写出这条时间轴覆盖的总时间
            dl.AddText(new Vector2(tlMax.X - 44f, rulerTop + 1f), dimCol, $"{dur:0.##}s");

            // ② 属性轨道行 + 关键帧菱形
            for (int ti = 0; ti < _def.Tracks.Count; ti++)
            {
                var track = _def.Tracks[ti];
                float y0 = MathF.Min(rowsTop + ti * rowH, bottom);
                float y1 = MathF.Min(y0 + rowH, bottom);   // ★ 钳制：不越出可视区（越界会被容器裁成"半截框"）
                var rowMin = new Vector2(tlMin.X, y0);
                var rowMax = new Vector2(tlMax.X, y1);
                dl.AddRectFilled(rowMin, rowMax, ti % 2 == 0 ? rowBgA : rowBgB);
                dl.AddRect(rowMin, rowMax, borderCol);
                if (ti == _selectedTrack)
                {
                    // ★ 选中框整体内缩 1px 且厚度 2f：贴着 item 边缘时不会被裁掉任一条边
                    dl.AddRect(new Vector2(rowMin.X + 1f, rowMin.Y + 1f),
                        new Vector2(rowMax.X - 1f, rowMax.Y - 1f), 0xFFFFC040u, 0f, ImDrawFlags.None, 2f);
                }

                for (int ki = 0; ki < track.Keyframes.Count; ki++)
                {
                    var kf = track.Keyframes[ki];
                    float kx = Math.Clamp(plotX0 + Math.Clamp(kf.Time, 0f, dur) * pxPerSec, tlMin.X + 6f, tlMax.X - 6f);
                    float ky = (y0 + y1) * 0.5f;
                    bool sel = ti == _selectedTrack && ki == _selectedKey;
                    bool dragging = ti == _dragKeyTrack && ki == _dragKeyIndex;
                    uint col = (sel || dragging) ? 0xFFFFD040u : 0xFF60C0FFu;
                    const float r = 6f;   // ★ 菱形加大（原 5）：命中更明确，降低误选
                    dl.AddQuadFilled(
                        new Vector2(kx, ky - r), new Vector2(kx + r, ky),
                        new Vector2(kx, ky + r), new Vector2(kx - r, ky), col);
                    dl.AddQuad(
                        new Vector2(kx, ky - r), new Vector2(kx + r, ky),
                        new Vector2(kx, ky + r), new Vector2(kx - r, ky), borderCol);
                }
            }

            // ③ 秒刻度（画在轨道行之后，避免被行背景覆盖）
            if (pxPerSec >= 26f)
            {
                for (float sec = 1f; sec < dur; sec += 1f)
                {
                    float sx = plotX0 + sec * pxPerSec;
                    dl.AddLine(new Vector2(sx, stripTop), new Vector2(sx, bottom), dimCol);
                    if (pxPerSec >= 62f)
                        dl.AddText(new Vector2(sx + 2f, bottom - 13f), dimCol, $"{sec:0}s");
                }
            }

            // ④ 播放头（贯穿标记带/缩略图/轨道行；与帧播放共用时间源）
            float pt = Math.Clamp(_player.CurrentTime, 0f, dur);
            float pxh = Math.Clamp(plotX0 + pt * pxPerSec, tlMin.X, tlMax.X);
            dl.AddLine(new Vector2(pxh, originY), new Vector2(pxh, bottom), 0xFFFF4040u, 2f);
            dl.AddText(new Vector2(pxh + 3f, bottom - 13f), 0xFFFF8080u, $"{pt:0.##}s");

            // ⑤ 事件标记（★ 最后画：三角 + 竖线，避免被轨道行背景覆盖）
            for (int i = 0; i < _def.Events.Count; i++)
            {
                var e = _def.Events[i];
                float x = Math.Clamp(plotX0 + Math.Clamp(e.Time, 0f, dur) * pxPerSec, tlMin.X + 5f, tlMax.X - 5f);
                bool sel = i == _selectedEvent;
                bool dragging = i == _dragEventIndex;
                uint col = (sel || dragging) ? 0xFFFFD040u : 0xFF60C0FFu;
                dl.AddTriangleFilled(
                    new Vector2(x - 5f, rulerTop + 1f),
                    new Vector2(x + 5f, rulerTop + 1f),
                    new Vector2(x, rulerBottom - 3f), col);
                dl.AddLine(new Vector2(x, rulerBottom - 3f), new Vector2(x, bottom), col, dragging ? 2f : 1f);
                if (pxPerSec >= 26f)
                    dl.AddText(new Vector2(x + 6f, rulerTop + 1f), col, i.ToString());
            }

            // ⑥ 交互
            float ToTime(float screenX) => Math.Clamp((screenX - plotX0) / pxPerSec, 0f, dur);
            int RowAt(float screenY) => (int)MathF.Floor((screenY - rowsTop) / rowH);
            bool InRuler(float y) => y >= rulerTop && y < rulerBottom;
            bool InStrip(float y) => y >= stripTop && y < stripBottom;
            bool InRows(float y) => y >= rowsTop && y < bottom;

            int HitEvent(float sx, float sy)
            {
                if (!InRuler(sy)) return -1;
                int best = -1;
                float bestDist = 8f;
                for (int i = 0; i < _def.Events.Count; i++)
                {
                    float d = MathF.Abs(sx - (plotX0 + Math.Clamp(_def.Events[i].Time, 0f, dur) * pxPerSec));
                    if (d < bestDist) { bestDist = d; best = i; }
                }
                return best;
            }
            (int Track, int Key) HitKeyframe(float sx, float sy)
            {
                if (!InRows(sy)) return (-1, -1);
                int bestTrack = -1, bestKey = -1;
                float bestDist = 7f;
                for (int ti = 0; ti < _def.Tracks.Count; ti++)
                {
                    float ky = rowsTop + ti * rowH + rowH * 0.5f;
                    if (MathF.Abs(sy - ky) > rowH) continue;
                    for (int ki = 0; ki < _def.Tracks[ti].Keyframes.Count; ki++)
                    {
                        float kx = plotX0 + Math.Clamp(_def.Tracks[ti].Keyframes[ki].Time, 0f, dur) * pxPerSec;
                        float d = MathF.Abs(sx - kx);
                        if (d < bestDist) { bestDist = d; bestTrack = ti; bestKey = ki; }
                    }
                }
                return (bestTrack, bestKey);
            }

            if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                int hitEvent = HitEvent(mouse.X, mouse.Y);
                var (hitTrack, hitKey) = HitKeyframe(mouse.X, mouse.Y);
                if (hitEvent >= 0)
                {
                    // 事件标记：选中 + 进入拖动（锁定所属帧区间）；清关键帧拖动
                    _selectedEvent = hitEvent;
                    _dragEventIndex = hitEvent;
                    _dragKeyTrack = -1;
                    _dragKeyIndex = -1;
                    var ev = _def.Events[hitEvent];
                    int frameIdx = FindFrameIndexAt(ev.Time);
                    _dragEventFrameStart = FrameStartTime(_def.Frames, _def.DefaultFrameDuration, frameIdx);
                    _dragEventFrameEnd = MathF.Max(_dragEventFrameStart,
                        FrameEndTime(_def.Frames, _def.DefaultFrameDuration, frameIdx) - 0.001f);
                    SeekToFrame(frameIdx);
                }
                else if (hitTrack >= 0)
                {
                    // 关键帧菱形：选中 + 进入拖动（死区）；清事件拖动
                    _selectedTrack = hitTrack;
                    _selectedKey = hitKey;
                    _dragKeyTrack = hitTrack;
                    _dragKeyIndex = hitKey;
                    _dragKeyStartX = mouse.X;
                    _dragEventIndex = -1;
                }
                else if (InStrip(mouse.Y))
                {
                    // 帧块：切帧预览（左侧预览联动）
                    int frameIdx = FindFrameIndexAt(ToTime(mouse.X));
                    _selectedFrame = frameIdx;
                    SeekToFrame(frameIdx);
                }
                else if (InRows(mouse.Y))
                {
                    // 轨道行：仅切轨 + 按需清关键帧选择（同轨再点保留编辑区）
                    int row = RowAt(mouse.Y);
                    if (row >= 0 && row < _def.Tracks.Count)
                    {
                        if (_selectedTrack != row) _selectedKey = -1;
                        _selectedTrack = row;
                    }
                }
            }

            // ★ 右键空白处：在该位置添加事件标记（钳制到所属帧区间，与拖动同一规则）
            if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right)
                && HitEvent(mouse.X, mouse.Y) < 0 && HitKeyframe(mouse.X, mouse.Y).Track < 0)
            {
                float at = ToTime(mouse.X);
                int frameIdx = FindFrameIndexAt(at);
                float clamped = ClampEventTimeToFrame(_def.Frames, _def.DefaultFrameDuration, frameIdx, at);
                var firstOpt = _methodOptionsCache?.FirstOrDefault();
                _def.Events.Add(new AnimClipEvent
                {
                    Time = clamped,
                    Name = firstOpt?.Name ?? string.Empty,
                    ArgumentKind = firstOpt?.Kind ?? ScriptEventArgumentKind.None,
                });
                _selectedEvent = _def.Events.Count - 1;
                MarkDirty();
                FlashStatus($"已在 {clamped:0.###}s（帧 {frameIdx}）添加时间标记", true);
            }

            // 拖动：事件标记（钳制在锁定的帧区间内；跨帧需在目标帧重建）
            if (_dragEventIndex >= 0)
            {
                if (active && ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    float newTime = Math.Clamp(ToTime(mouse.X), _dragEventFrameStart, _dragEventFrameEnd);
                    var ev = _def.Events[_dragEventIndex];
                    if (MathF.Abs(ev.Time - newTime) > 0.0005f)
                    {
                        ev.Time = newTime;
                        _dirty = true;
                    }
                }
                else
                {
                    _dragEventIndex = -1;
                }
            }

            // 拖动：关键帧（钳制轨道时长 + 3px 死区：点击检查不改时间）
            if (_dragKeyTrack >= 0 && _dragKeyIndex >= 0)
            {
                if (active && ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    if (MathF.Abs(mouse.X - _dragKeyStartX) >= 3f)
                    {
                        var track = _def.Tracks[Math.Clamp(_dragKeyTrack, 0, _def.Tracks.Count - 1)];
                        if (_dragKeyIndex < track.Keyframes.Count)
                        {
                            float newTime = ToTime(mouse.X);
                            var kf = track.Keyframes[_dragKeyIndex];
                            if (MathF.Abs(kf.Time - newTime) > 0.0005f)
                            {
                                kf.Time = newTime;
                                track.SortKeyframes();
                                _dragKeyIndex = track.Keyframes.IndexOf(kf);
                                _selectedTrack = _dragKeyTrack;
                                _selectedKey = _dragKeyIndex;
                                _dirty = true;
                            }
                        }
                    }
                }
                else
                {
                    _dragKeyTrack = -1;
                    _dragKeyIndex = -1;
                }
            }

            // 悬停提示（事件标记）
            if (hovered && _dragEventIndex < 0 && _dragKeyTrack < 0)
            {
                int hov = HitEvent(mouse.X, mouse.Y);
                if (hov >= 0)
                {
                    var e = _def.Events[hov];
                    int fi = FindFrameIndexAt(e.Time);
                    ImGui.SetTooltip($"事件 {hov}: {e.Name}({e.ArgumentKind}) @ {e.Time:0.###}s（帧 {fi}）\n可拖动（限制在本帧区间内）");
                }
            }

            dl.AddRect(tlMin, tlMax, borderCol);

            ImGui.EndChild();   // ##tl_scroll（与上面的 BeginChild 配对）
        }

        /// <summary>「事件」标签页：时间点 + 方法（脚本检索下拉）+ 参数（Unity 式动画事件）。</summary>
        private void DrawEventsSection()
        {
            ImGui.TextDisabled("事件");
            var methods = _methodOptionsCache ??= LoadEventMethods();

            if (ImGui.Button("刷新方法列表", new Vector2(120f, 0f)))
                _methodOptionsCache = LoadEventMethods();
            ImGui.SameLine();
            if (ImGui.Button("添加事件", new Vector2(90f, 0f)))
            {
                var first = methods.FirstOrDefault();
                int addFrame = Math.Clamp(_selectedFrame, 0, Math.Max(0, _def.Frames.Count - 1));
                _def.Events.Add(new AnimClipEvent
                {
                    // 插入到选中帧的播放区间起点（无帧时 0）——事件与帧绑定，跨帧需重建
                    Time = _def.Frames.Count > 0
                        ? FrameStartTime(_def.Frames, _def.DefaultFrameDuration, addFrame)
                        : 0f,
                    Name = first?.Name ?? string.Empty,
                    ArgumentKind = first?.Kind ?? ScriptEventArgumentKind.None,
                });
                _selectedEvent = _def.Events.Count - 1;
                _dirty = true;
            }
            ImGui.SameLine();
            ImGui.TextDisabled($"共 {_def.Events.Count} 条 · 脚本方法 {methods.Count} 个");
            if (methods.Count == 0)
                ImGui.TextDisabled("无 [EventCallback] 方法");

            // 时间轴可视化（帧分段 + 事件标记 + 播放头；点击选中最近事件并定位预览）
            ImGui.BeginChild("##anim_event_rows", new Vector2(0f, 0f),
                ImGuiChildFlags.Borders | ImGuiChildFlags.AutoResizeY);
            for (int i = 0; i < _def.Events.Count; i++)
                DrawEventRow(i, _def.Events[i], methods);
            if (_def.Events.Count == 0)
                ImGui.TextDisabled("无事件");
            ImGui.EndChild();
        }

        /// <summary>
        /// <b>事件时间轴</b>：帧分段（宽度 ∝ 时长）+ 秒刻度 + 事件标记 + 播放头（实时）。
        /// 点击选中最近事件并定位预览；颜色取当前 ImGui 主题色（深浅主题自适应）。
        /// </summary>
        /// <summary>时间轴共享时长：帧序列总时长 与 轨道最大时长 取较大者（两标签页刻度恒一致）。</summary>
        private float TimelineDuration()
            => MathF.Max(0.001f, MathF.Max(_def.TotalDuration, _def.TracksDuration));

        /// <summary>
        /// <b>帧缩略图条（两标签页共享）</b>：帧块（宽度 ∝ 帧时长）+ 块内缩略图（纹理 uv 裁剪）
        /// + 序号 + 选中框 + 悬停提示。由「事件」与「属性轨道」两个时间轴共同调用，保证完全一致的帧视图。
        /// </summary>
        /// <param name="dl">绘制列表。</param>
        /// <param name="x0">数据区左基准（t=0 对应屏幕 X）。</param>
        /// <param name="pxPerSec">每秒像素数（两 tab 必须一致）。</param>
        /// <param name="dur">时间轴总时长（秒）。</param>
        /// <param name="blockTop">帧块上边界 Y。</param>
        /// <param name="blockBottom">帧块下边界 Y。</param>
        /// <param name="hovered">时间轴是否被悬停。</param>
        /// <param name="mouse">鼠标屏幕坐标。</param>
        private void DrawFrameStrip(ImDrawListPtr dl, float x0, float pxPerSec, float dur,
            float blockTop, float blockBottom, bool hovered, Vector2 mouse)
        {
            uint frameBgA = ImGui.GetColorU32(ImGuiCol.FrameBg);
            uint frameBgB = ImGui.GetColorU32(ImGuiCol.FrameBgHovered);
            uint borderCol = ImGui.GetColorU32(ImGuiCol.Border);
            uint textCol = ImGui.GetColorU32(ImGuiCol.Text);
            uint dimCol = ImGui.GetColorU32(ImGuiCol.TextDisabled);

            float t = 0f;
            for (int i = 0; i < _def.Frames.Count; i++)
            {
                float fd = _def.Frames[i].Duration > 0f ? _def.Frames[i].Duration : _def.DefaultFrameDuration;
                float bx0 = x0 + t * pxPerSec;
                float bx1 = x0 + MathF.Min(dur, t + fd) * pxPerSec;
                var bMin = new Vector2(bx0, blockTop);
                var bMax = new Vector2(bx1, blockBottom);
                bool selFrame = i == _selectedFrame;
                bool hoveredBlock = hovered && mouse.X >= bx0 && mouse.X < bx1;

                dl.AddRectFilled(bMin, bMax, i % 2 == 0 ? frameBgA : frameBgB);

                // 缩略图（等比缩放居中裁剪；无纹理则退化为序号文本）
                var src = FrameRectAt(i);
                if (_texId != 0 && src is { Width: > 0, Height: > 0 } r && bx1 - bx0 >= 8f && blockBottom - blockTop >= 8f)
                {
                    var uv0 = new Vector2(r.X / (float)_texW, r.Y / (float)_texH);
                    var uv1 = new Vector2((r.X + r.Width) / (float)_texW, (r.Y + r.Height) / (float)_texH);
                    float fit = MathF.Min((bx1 - bx0 - 2f) / r.Width, (blockBottom - blockTop - 2f) / r.Height);
                    float dw = MathF.Max(1f, r.Width * fit), dh = MathF.Max(1f, r.Height * fit);
                    var c = new Vector2((bx0 + bx1) * 0.5f, (blockTop + blockBottom) * 0.5f);
                    dl.AddImage((IntPtr)_texId, c - new Vector2(dw, dh) * 0.5f, c + new Vector2(dw, dh) * 0.5f, uv0, uv1);
                }

                if (bx1 - bx0 >= 16f)
                    dl.AddText(new Vector2(bx0 + 2f, blockTop + 1f), textCol, i.ToString());
                // ★ 时长标注（块宽足够时）：让"每帧时长在时间轴上的占比"直接可读
                //   （块宽本身已 ∝ 帧时长——此处把数值也写出来，避免"看起来等宽就以为等长"）
                if (bx1 - bx0 >= 44f && blockBottom - blockTop >= 26f)
                    dl.AddText(new Vector2(bx0 + 2f, blockBottom - 13f), dimCol, $"{fd:0.##}s");
                dl.AddRect(bMin, bMax, selFrame ? 0xFFFFC040u : borderCol, 0f, ImDrawFlags.None, selFrame ? 2f : 1f);

                if (hoveredBlock)
                {
                    string frameName = _def.Frames[i].Region ?? _def.Frames[i].Texture ?? "src";
                    ImGui.SetTooltip($"帧 {i}: {frameName}（{fd:0.###}s）—— 点击预览该帧");
                }
                t += fd;
            }
        }

        /// <summary>组件 / 功能对象类型来源（组件注册表：Timer 等引擎侧 [EventCallback] 方法）。</summary>
        private List<Type> ComponentTypeSource()
            => _app.Registry.Enumerate().Select(e => e.Type).ToList();

        /// <summary>加载事件回调方法清单（脚本类 + 组件 / 功能对象）。</summary>
        private IReadOnlyList<EventMethodOption> LoadEventMethods()
            => ScriptEventMethodReflection.GetEventMethods(ComponentTypeSource());

        /// <summary>方法下拉中匹配当前事件的方法选项（用于参数名标签）。</summary>
        private static string LabelOf(IReadOnlyList<EventMethodOption> methods, AnimClipEvent e)
        {
            var opt = methods.FirstOrDefault(o => o.Name == e.Name && o.Kind == e.ArgumentKind);
            return opt?.ParameterLabel ?? e.ArgumentKind.ToString();
        }

        /// <summary>
        /// <b>时间 → 帧索引（纯函数，自检 4.23）</b>：按各帧有效时长累加定位（越界 Clamp 到首/尾帧）。
        /// </summary>
        public static int FindFrameIndex(IReadOnlyList<AnimClipFrame> frames, float defaultFrameDuration, float time)
        {
            if (frames.Count == 0) return 0;
            float def = defaultFrameDuration > 0f ? defaultFrameDuration : 1f / 15f;
            float t = 0f;
            for (int i = 0; i < frames.Count; i++)
            {
                float fd = frames[i].Duration > 0f ? frames[i].Duration : def;
                if (time < t + fd) return i;
                t += fd;
            }
            return frames.Count - 1;
        }

        /// <summary>面板内便捷调用（当前 definition 上下文）。</summary>
        private int FindFrameIndexAt(float time)
            => FindFrameIndex(_def.Frames, _def.DefaultFrameDuration, time);

        /// <summary>第 index 帧的起始时间（秒；纯函数，自检 4.24）。</summary>
        public static float FrameStartTime(IReadOnlyList<AnimClipFrame> frames, float defaultFrameDuration, int index)
        {
            float def = defaultFrameDuration > 0f ? defaultFrameDuration : 1f / 15f;
            float t = 0f;
            for (int i = 0; i < index && i < frames.Count; i++)
                t += frames[i].Duration > 0f ? frames[i].Duration : def;
            return t;
        }

        /// <summary>第 index 帧的结束时间（半开上界；纯函数，自检 4.24）。</summary>
        public static float FrameEndTime(IReadOnlyList<AnimClipFrame> frames, float defaultFrameDuration, int index)
        {
            if (frames.Count == 0) return 0f;
            float def = defaultFrameDuration > 0f ? defaultFrameDuration : 1f / 15f;
            int i = Math.Clamp(index, 0, frames.Count - 1);
            return FrameStartTime(frames, defaultFrameDuration, i)
                 + (frames[i].Duration > 0f ? frames[i].Duration : def);
        }

        /// <summary>
        /// 把时间钳制到指定帧的播放区间 <c>[start, end-ε]</c>（纯函数，自检 4.24）。
        /// 事件时间约束：只能在所属帧内移动，跨帧需在目标帧重建（用户约定）。
        /// </summary>
        public static float ClampEventTimeToFrame(IReadOnlyList<AnimClipFrame> frames, float defaultFrameDuration,
            int frameIndex, float time)
        {
            if (frames.Count == 0) return 0f;
            float start = FrameStartTime(frames, defaultFrameDuration, frameIndex);
            float end = FrameEndTime(frames, defaultFrameDuration, frameIndex);
            return Math.Clamp(time, start, MathF.Max(start, end - 0.001f));
        }

        /// <summary>第 index 帧的源矩形（时间轴缩略图 uv 裁剪用；无则 null）。</summary>
        private Microsoft.Xna.Framework.Rectangle? FrameRectAt(int index)
        {
            if (_clip == null || index < 0 || index >= _clip.FrameCount) return null;
            var src = _clip.GetFrame(index).SourceRectangle;
            return src is { Width: > 0, Height: > 0 } ? src : null;
        }

        private void DrawEventRow(int i, AnimClipEvent e, IReadOnlyList<EventMethodOption> methods)
        {
            ImGui.PushID($"anim_ev{i}");

            // 未命中目标方法 → 整行标红提示（执行期也会首次告警）
            bool found = string.IsNullOrEmpty(e.Name) || ScriptEventMethodReflection.NameExists(e.Name, ComponentTypeSource());
            int frameAt = FindFrameIndexAt(e.Time);
            float pct = _def.TotalDuration > 0f ? Math.Clamp(e.Time / _def.TotalDuration * 100f, 0f, 999f) : 0f;
            if (!found) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.4f, 0.4f, 1f));
            bool selected = i == _selectedEvent;
            if (selected) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.85f, 0.3f, 1f));
            // 字符安全：箭头/⚠ 在字体图集中成 '?'（项目铁律）——改用 · 与 [!]
            ImGui.Text($"{i}: {e.Time:0.###}s  ·  帧 {frameAt}  ({pct:0}%)" + (found ? "" : "  [!] 未找到匹配方法"));
            if (selected) ImGui.PopStyleColor();
            if (!found) ImGui.PopStyleColor();

            // 时间点
            ImGui.SameLine();
            var evTimeDesc = new PropertyFieldDescriptor
            {
                Key = "anim.eventTime", Label = "时间", ValueType = typeof(float),
                Kind = PropertyFieldKind.Float, Min = 0, Max = MathF.Max(0.001f, _def.TotalDuration),
                Step = 0.005,
            };
            var evTimeBinding = new DelegatePropertyBinding<float>(
                evTimeDesc, () => e.Time,
                t =>
                {
                    // 钳制到「输入值所落帧」的播放区间（与时间轴拖动同一约束：每帧独立，跨帧需重建）
                    e.Time = ClampEventTimeToFrame(_def.Frames, _def.DefaultFrameDuration, FindFrameIndexAt(t), t);
                    _dirty = true;
                },
                commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: $"Anim/event/{i}/time");
            _propertyFields.Draw(evTimeBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = 86f,
                NumericMode = NumericFieldMode.Drag,
                NumericStepOverride = 0.005,
                FormatOverride = "%.3f",
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });

            // 方法下拉（脚本检索结果：名 + 参数种类）
            ImGui.SameLine();
            var currentOpt = methods.FirstOrDefault(o => o.Name == e.Name && o.Kind == e.ArgumentKind);
            string preview = string.IsNullOrEmpty(e.Name)
                ? "（选择方法）"
                : (currentOpt?.DisplayTitle ?? $"{e.Name}({e.ArgumentKind})");
            ImGui.SetNextItemWidth(200f);
            if (ImGui.BeginCombo("##ev_m", preview))
            {
                string? hoveredDesc = null;
                foreach (var opt in methods)
                {
                    bool sel = opt.Name == e.Name && opt.Kind == e.ArgumentKind;
                    // 选项标题用 [EventCallback(Label)]（缺省方法名）；同名跨来源用 ## 后缀区分 ID
                    if (ImGui.Selectable($"{opt.DisplayTitle}##{opt.Name}_{opt.Kind}_{opt.SourceType}", sel))
                    {
                        e.Name = opt.Name;
                        e.ArgumentKind = opt.Kind;
                        _dirty = true;
                    }
                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip($"方法：{opt.DisplayName}\n来源：{opt.SourceLabel}");
                        hoveredDesc = opt.HintText;
                    }
                }
                if (methods.Count == 0)
                {
                    ImGui.TextDisabled("无 [EventCallback] 方法");
                }
                // ★ 事件方法列表下方：常驻显示 Label：Description（悬停项优先，否则当前已选项）
                var descOpt = hoveredDesc != null ? null : currentOpt;
                string? showText = hoveredDesc ?? descOpt?.HintText;
                ImGui.Separator();
                if (!string.IsNullOrEmpty(showText)) ImGui.TextWrapped(showText);
                ImGui.EndCombo();
            }

            // 参数值（依类型；Node/AnimationEvent 运行时注入，无编辑值）
            switch (e.ArgumentKind)
            {
                case ScriptEventArgumentKind.Int:
                    ImGui.SameLine();
                    ImGui.TextDisabled($"{LabelOf(methods, e)}:");
                    ImGui.SameLine();
                    var intDesc = new PropertyFieldDescriptor
                    {
                        Key = "anim.eventInt", Label = "参数", ValueType = typeof(int),
                        Kind = PropertyFieldKind.Int, Min = int.MinValue, Max = int.MaxValue, Step = 0.2,
                    };
                    var intBinding = new DelegatePropertyBinding<int>(
                        intDesc, () => e.ArgInt,
                        value => { e.ArgInt = value; _dirty = true; },
                        commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: $"Anim/event/{i}/int");
                    _propertyFields.Draw(intBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = 80f,
                        NumericMode = NumericFieldMode.Drag,
                        NumericStepOverride = 0.2,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                case ScriptEventArgumentKind.Float:
                    ImGui.SameLine();
                    ImGui.TextDisabled($"{LabelOf(methods, e)}:");
                    ImGui.SameLine();
                    var floatDesc = new PropertyFieldDescriptor
                    {
                        Key = "anim.eventFloat", Label = "参数", ValueType = typeof(float),
                        Kind = PropertyFieldKind.Float, Min = -1e6, Max = 1e6, Step = 0.01,
                    };
                    var floatBinding = new DelegatePropertyBinding<float>(
                        floatDesc, () => e.ArgFloat,
                        value => { e.ArgFloat = value; _dirty = true; },
                        commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: $"Anim/event/{i}/float");
                    _propertyFields.Draw(floatBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = 80f,
                        NumericMode = NumericFieldMode.Drag,
                        NumericStepOverride = 0.01,
                        FormatOverride = "%.3f",
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                case ScriptEventArgumentKind.String:
                    ImGui.SameLine();
                    ImGui.TextDisabled($"{LabelOf(methods, e)}:");
                    ImGui.SameLine();
                    var stringDesc = new PropertyFieldDescriptor
                    {
                        Key = "anim.eventString", Label = "参数", ValueType = typeof(string),
                        Kind = PropertyFieldKind.String, MaxLength = 128, IsNullable = true,
                    };
                    var stringBinding = new DelegatePropertyBinding<string>(
                        stringDesc, () => e.ArgString ?? string.Empty,
                        value => { e.ArgString = value; _dirty = true; },
                        commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: $"Anim/event/{i}/string");
                    _propertyFields.Draw(stringBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = 140f,
                        MaxLengthOverride = 128,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                case ScriptEventArgumentKind.Node:
                case ScriptEventArgumentKind.AnimationEvent:
                    ImGui.SameLine();
                    ImGui.TextDisabled("（运行时注入）");
                    break;
            }

            // 删除
            ImGui.SameLine();
            if (ImGui.Button("×", new Vector2(28f, 0f)))
            {
                _def.Events.RemoveAt(i);
                _dirty = true;
            }

            // ★ 常驻展示：[EventCallback] 的 Label：Description（消费侧控件常驻语义）
            //   自适应面板宽度自动换行（TextColored 单行绘制会被右边界直接裁切——曾踩）
            if (currentOpt != null && !string.IsNullOrEmpty(currentOpt.Description))
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 4f);
                ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
                ImGui.TextWrapped(currentOpt.HintText);
                ImGui.PopStyleColor();
            }
            ImGui.PopID();
        }

        private void DrawFrameList()
        {
            ImGui.TextDisabled("帧轨");

            // 帧轨行直接排布（滚动由外层标签页滚动容器负责——固定高度会裁剪下方控件）
            // ★ child 自适应标志（两次踩坑）：
            //   ① 不能传 ImGuiWindowFlags.AlwaysAutoResize（imgui.cpp:6252 断言）；
            //   ② ImGuiChildFlags.AlwaysAutoResize 必须搭配 AutoResizeX/Y（imgui.cpp:6266 断言）——
            //      这里只要「高度跟随内容、宽度填满父容器」⇒ 单用 AutoResizeY 即可。
            ImGui.BeginChild("##anim_frame_rows", new Vector2(0f, 0f),
                ImGuiChildFlags.Borders | ImGuiChildFlags.AutoResizeY);
            int playingFrame = _player.IsPlaying ? _player.FrameIndex : -1;
            for (int i = 0; i < _def.Frames.Count; i++)
            {
                var f = _def.Frames[i];
                ImGui.PushID($"anim_f{i}");
                bool sel = i == _selectedFrame;
                bool isPlayhead = i == playingFrame;
                string label = $"{i,3}: {(f.Region ?? f.Texture ?? "src")}   {(f.Duration > 0f ? $"{f.Duration:0.###}s" : "默认")}";
                if (isPlayhead) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.3f, 1f, 0.4f, 1f));
                if (ImGui.Selectable(label, sel))
                {
                    _selectedFrame = i;
                    SeekToFrame(i);
                }
                if (isPlayhead) ImGui.PopStyleColor();
                ImGui.PopID();
            }
            if (_def.Frames.Count == 0)
                ImGui.TextDisabled("无帧");
            ImGui.EndChild();

            // 选中帧详情 + 帧操作
            ImGui.Separator();
            if (_selectedFrame >= 0 && _selectedFrame < _def.Frames.Count)
            {
                var f = _def.Frames[_selectedFrame];
                ImGui.TextDisabled($"选中帧 #{_selectedFrame}（来源 {(f.Region ?? f.Texture ?? "内联 src")}）");
                var durDesc = new PropertyFieldDescriptor
                {
                    Key = "anim.frameDuration", Label = "帧时长", ValueType = typeof(float),
                    Kind = PropertyFieldKind.Float, Min = 0, Max = 10, Step = 0.005,
                };
                var durBinding = new DelegatePropertyBinding<float>(
                    durDesc, () => f.Duration,
                    value =>
                    {
                        f.Duration = MathF.Max(0f, value);
                        MarkDirty();
                    },
                    commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: $"Anim/frame/{_selectedFrame}/duration");
                _propertyFields.Draw(durBinding, new PropertyFieldOptions
                {
                    RowStyle = FieldRowStyle.TableRowValueOnly,
                    ExplicitControlWidth = -140f,
                    NumericMode = NumericFieldMode.Drag,
                    NumericStepOverride = 0.005,
                    FormatOverride = "帧时长 %.3f s",
                    ShowClearButton = false,
                    ShowRevertOverrideButton = false,
                });
                ImGui.SameLine();
                ImGui.TextDisabled(f.Duration > 0f ? $"≈ {1f / f.Duration:0.#} fps" : "默认时长");
                if (ImGui.Button("时长应用到所有帧", new Vector2(-1, 0)))
                {
                    foreach (var fr in _def.Frames) fr.Duration = f.Duration;
                    MarkDirty();
                    FlashStatus($"已把 {f.Duration:0.###}s 应用到全部 {_def.Frames.Count} 帧", true);
                }
            }
            else
            {
                ImGui.TextDisabled("（未选中帧）");
            }

            // 帧级操作
            if (ImGui.Button("上移", new Vector2(72, 0))) MoveFrame(-1);
            ImGui.SameLine();
            if (ImGui.Button("下移", new Vector2(72, 0))) MoveFrame(+1);
            ImGui.SameLine();
            if (ImGui.Button("删除", new Vector2(72, 0)) && _selectedFrame >= 0 && _selectedFrame < _def.Frames.Count)
            {
                _def.Frames.RemoveAt(_selectedFrame);
                _selectedFrame = Math.Min(_selectedFrame, _def.Frames.Count - 1);
                MarkDirty();
                FlashStatus("已删除帧", true);
            }
            ImGui.SameLine();
            if (ImGui.Button("从 .sepa 重新导入", new Vector2(-1, 0)))
                ReimportFromSepa();

            ImGui.Separator();
            var defDurDesc = new PropertyFieldDescriptor
            {
                Key = "anim.defaultFrameDuration", Label = "默认帧时长", ValueType = typeof(float),
                Kind = PropertyFieldKind.Float, Min = 0.001, Max = 10, Step = 0.005,
            };
            var defDurBinding = new DelegatePropertyBinding<float>(
                defDurDesc, () => _def.DefaultFrameDuration,
                value =>
                {
                    _def.DefaultFrameDuration = MathF.Max(0.001f, value);
                    MarkDirty();
                },
                commitPolicy: FieldCommitPolicy.DraftOnly, stateTargetKey: "Anim/defaultFrameDuration");
            _propertyFields.Draw(defDurBinding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = -160f,
                NumericMode = NumericFieldMode.Drag,
                NumericStepOverride = 0.005,
                FormatOverride = "默认帧时长 %.3f s",
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
        }

        // ==================== 操作 ====================

        private void MoveFrame(int delta)
        {
            int to = _selectedFrame + delta;
            if (_selectedFrame < 0 || to < 0 || to >= _def.Frames.Count) return;
            var f = _def.Frames[_selectedFrame];
            _def.Frames.RemoveAt(_selectedFrame);
            _def.Frames.Insert(to, f);
            _selectedFrame = to;
            MarkDirty();
        }

        private void ReimportFromSepa()
        {
            if (string.IsNullOrEmpty(_def.SepaAsset)) { FlashStatus("该剪辑未引用 .sepa，无法导入", false); return; }
            var sepa = TryLoadSepa(_def.SepaAsset!);
            if (sepa == null) { FlashStatus($"读取 .sepa「{_def.SepaAsset}」失败", false); return; }
            _def.Frames.Clear();
            foreach (var r in sepa.Regions)
                _def.Frames.Add(new AnimClipFrame { Region = r.Name });
            _selectedFrame = _def.Frames.Count > 0 ? 0 : -1;
            MarkDirty();
            FlashStatus($"已从 .sepa「{_def.SepaAsset}」导入 {_def.Frames.Count} 帧", true);
        }

        /// <summary>
        /// 保存对话框的默认文件名（纯函数，自检 4.6AE）：<c>词干 + ".anim"</c>。
        /// 优先取当前文件路径的词干（自动取末段）；回退取<b>资产名的末段</b>词干
        /// （资产名形如 <c>a/b/Name</c>，不可直接当文件名）；都为空 ⇒ <c>animation.anim</c>。
        /// </summary>
        public static string SaveDefaultFileName(string? uri, string? assetName)
        {
            string stem = Path.GetFileNameWithoutExtension(uri ?? string.Empty);
            if (string.IsNullOrEmpty(stem))
                stem = Path.GetFileNameWithoutExtension(assetName ?? string.Empty);
            if (string.IsNullOrEmpty(stem))
                stem = "animation";
            return stem + ".anim";
        }

        private void SaveAnim()
        {
            var project = _app.Project;
            // ★ 只用「纯文件名」：_def.Name 是 Content 相对资产名（可能含 '/'，如 animations/player/Idle），
            //   直接当文件名会让保存对话框显示相对路径（曾报）。见 SaveDefaultFileName。
            string defaultName = SaveDefaultFileName(_uri, _def.Name);
            string defaultDir = project?.ContentDir ?? Path.GetDirectoryName(_uri!) ?? ".";
            using var dlg = new SaveFileDialog
            {
                Title = "保存动画剪辑",
                Filter = "动画剪辑 (*.anim)|*.anim",
                InitialDirectory = defaultDir,
                FileName = defaultName,
                OverwritePrompt = true,
                AddExtension = true,
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;

            try
            {
                // 资产名规整：保存路径 → Content 相对（非 Content 内则保留原值）
                if (project != null)
                {
                    string rel = Path.GetRelativePath(project.ContentDir, dlg.FileName);
                    if (!rel.StartsWith("..", StringComparison.Ordinal))
                        _def.Name = AnimClipDefinition.NormalizeAssetName(rel) ?? _def.Name;
                }
                if (_app.IsPlaying)
                {
                    _app.ShowToast("运行时预览：动画资产不写盘（F6 结束后重试）", 3f);
                    return;
                }
                _def.SaveToFile(dlg.FileName);
                _uri = dlg.FileName;
                _isNewFromSepa = false;
                _dirty = false;
                if (project != null && dlg.FileName.StartsWith(project.ContentDir, StringComparison.OrdinalIgnoreCase))
                {
                    _lastKnownMtimeUtc = SafeMtime(dlg.FileName);   // 自身写入：更新基线，避免轮询自触发
                    _app.RefreshCatalog();
                    // ★ 热重载：失效字节缓存 + 精确重装场景内引用该剪辑的 Animator
                    //   （此前只 RefreshCatalog ⇒ 场景仍用旧缓存字节，必须重启才生效）
                    _app.NotifyAssetChanged(_def.Name ?? string.Empty);
                }
                FlashStatus($"已保存：{dlg.FileName}（{_def.Frames.Count} 帧，总时长 {_def.TotalDuration:0.###}s）", true);
            }
            catch (Exception ex)
            {
                FlashStatus($"保存失败：{ex.Message}", false);
            }
        }

        private void SeekToFrame(int index)
        {
            if (_clip == null || _clip.FrameCount == 0) return;
            float t = 0f;
            for (int i = 0; i < index && i < _clip.FrameCount; i++) t += _clip.GetFrameDuration(i);
            _player.Seek(t);   // 不改播放状态（选中帧仅定位预览）
        }

        /// <summary>definition 变更后重建预览剪辑（保持时间位置）。</summary>
        private void MarkDirty()
        {
            _dirty = true;
            _clipDirty = true;
        }

        private void EnsureClip()
        {
            // 纹理资产名解析（region 模式的共享纹理来自 .sepa；内联模式来自 definition.Texture）
            string? texAsset = _def.Texture;
            if (string.IsNullOrEmpty(texAsset) && !string.IsNullOrEmpty(_def.SepaAsset))
            {
                var sepa = TryLoadSepa(_def.SepaAsset!);
                texAsset = sepa?.TextureAsset;
            }
            if (texAsset != _texAsset)
            {
                _texAsset = texAsset;
                ReloadTexture(texAsset);
            }

            if (!_clipDirty) return;
            _clipDirty = false;
            RebuildPreviewEvaluators();   // 定义变更 ⇒ 预览求值器同步重建

            var rm = _app.GetService<StoneEngine.Core.IResourceManager>();
            _resolveWarnings.Clear();
            var prevTime = _player.IsPlaying || _player.IsPaused ? _player.FrameIndex : -1;
            _clip = _def.ToAnimationClip(rm, _resolveWarnings);
            if (_clip == null) return;
            _player.Play(_clip);
            if (prevTime >= 0) SeekToFrame(Math.Min(prevTime, _clip.FrameCount - 1));
            _player.PlaybackSpeed = _def.Speed;
        }

        private void ReloadTexture(string? assetName)
        {
            if (_texId != 0) { _app.ImGui?.UnregisterTexture(_texId); _texId = 0; }
            _tex?.Dispose();
            _tex = null;
            _texW = _texH = 1;
            if (string.IsNullOrEmpty(assetName)) return;

            try
            {
                var project = _app.Project;
                // 资产名 → 文件路径：Catalog 反查 → Content 内扩展名探测回退
                string? path = _app.Catalog.Find(assetName)?.Uri;
                if (path == null && project != null)
                    path = AtlasSplitPanel.FindTextureFileForAsset(project.ContentDir, assetName);
                if (path == null || !File.Exists(path)) return;

                using var fs = File.OpenRead(path);
                _tex = Texture2D.FromStream(_app.GraphicsDevice, fs);
                _texW = Math.Max(1, _tex.Width);
                _texH = Math.Max(1, _tex.Height);
                _texId = _app.ImGui!.RegisterTexture(_tex);
            }
            catch (Exception ex)
            {
                FlashStatus($"共享纹理加载失败：{ex.Message}", false);
            }
        }

        /// <summary>当前预览帧的源矩形（播放头帧；未播放时用选中帧）。</summary>
        private Microsoft.Xna.Framework.Rectangle? CurrentFrameRect()
        {
            if (_clip == null || _clip.FrameCount == 0) return null;
            int idx = (_player.IsPlaying || _player.IsPaused) && _player.FrameIndex >= 0
                ? Math.Min(_player.FrameIndex, _clip.FrameCount - 1)
                : Math.Clamp(_selectedFrame, 0, _clip.FrameCount - 1);
            var src = _clip.GetFrame(idx).SourceRectangle;
            return src is { Width: > 0, Height: > 0 } ? src : null;
        }

        private void FlashStatus(string msg, bool ok)
        {
            _statusMsg = msg;
            _statusOk = ok;
            _statusUntil = ImGui.GetTime() + 2.5;
        }

        /// <summary>释放 GPU 纹理与 ImGui 句柄。</summary>
        private void Close()
        {
            if (_texId != 0)
            {
                _app.ImGui?.UnregisterTexture(_texId);
                _texId = 0;
            }
            _tex?.Dispose();
            _tex = null;
            _clip = null;
            _player.Stop();
        }
    }
}
