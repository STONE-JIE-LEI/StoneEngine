using System;
using System.Numerics;
using ImGuiNET;
using StoneEngine.Core;
using StoneEngine.Rendering;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 图层管理面板（项目菜单 → 图层管理）——<b>表格化排版</b>：表头只写一次，每层只占一行。
    /// <para>
    /// <b>列</b>：可见 · 名称 · 顺序 · 处理 · 相机 · 输出纹理 · 需要输入 · Y排序 · 视差 · 过滤 · 操作。
    /// 内置层与自定义层用<b>表格外的独立标签</b>分段（「引擎内置图层」/「自定义图层」各带一张表），
    /// 不再把分区文字当作表格行嵌进表内；各属性的含义放在<b>列头悬停提示</b>，消除逐行重复的小字标注。
    /// </para>
    /// <para>
    /// <b>可编辑范围</b>：全部行为属性（顺序/可见/处理模式/相机变换/输出纹理/需要输入）对<b>所有层</b>开放，
    /// 且全部落盘（统一表 <c>EditorProject.LayerSettings</c>）；<c>NeedsInput</c> 为预留属性（列表头已标注）。
    /// <b>操作列</b>：内置层「还原」（该层出厂默认）、自定义层「删除」；顶部另有「全部恢复默认」。
    /// </para>
    /// <para>
    /// 修改直写 <see cref="RenderLayer"/> 全局注册表，检查器的图层下拉与场景按名解析即时生效。
    /// </para>
    /// </summary>
    public sealed class LayerManagerPanel
    {
        private readonly EditorApp _app;

        // 「类型过滤」弹窗状态：★ 必须延迟一帧在**面板级** ID 栈打开（行内 id 打不开 Popup）
        private string? _pendingFilterLayerName;
        private string? _openFilterLayerName;

        // 「视差」弹窗状态（阶段 5-2）：同上，延迟一帧在面板级打开
        private string? _pendingParallaxLayerName;
        private string? _openParallaxLayerName;

        // 「添加图层」输入缓冲
        private string _addName = string.Empty;
        private int _addOrder = 60;
        private RendererProcessMode _addProcessMode = RendererProcessMode.Single;

        private const ImGuiTableFlags TableFlags =
            ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV |
            ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.PadOuterX;

        public LayerManagerPanel(EditorApp app)
        {
            _app = app;
        }

        public void Draw()
        {
            bool open = _app.Flags.ShowLayerManager;
            // 取证模式（--layers-shot）：用 SetNextWindowFocus 在 Begin 之前请求焦点，
            // 否则面板只是同停靠区的「视口」标签旁边的一个非激活标签，整窗截图看不到表格。
            if (_app.IsLayersShot) ImGuiNET.ImGui.SetNextWindowFocus();
            if (!ImGuiNET.ImGui.Begin("图层管理", ref open))
            {
                if (!open) _app.Flags.ShowLayerManager = false;
                ImGuiNET.ImGui.End();
                return;
            }

            try
            {
                DrawBody();
            }
            finally
            {
                // 异常安全：无论正文是否抛异常都配对 End（防止 cimgui "Missing End()" 断言崩溃）
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowLayerManager = false;
            }
        }

        private void DrawBody()
        {
            // —— 顶部工具行：一键恢复全部内置层出厂设置 ——
            if (ImGuiNET.ImGui.Button("全部恢复默认"))
            {
                RenderLayer.RestoreAllBuiltInDefaults();
                InvalidateAndPersist();
                DebugLog.Info("[图层管理] 已恢复全部内置图层默认设置");
            }
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("把 6 个内置图层的全部属性重置为出厂默认值");
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("（内置层误改后可逐层「还原」或整体恢复）");
            ImGuiNET.ImGui.Spacing();

            // ① 引擎内置图层：★ 标签在表格**外**（独立说明在上），表格内只放图层行
            ImGuiNET.ImGui.TextDisabled("引擎内置图层");
            if (ImGuiNET.ImGui.BeginTable("##layers_builtin", 11, TableFlags))
            {
                SetupColumns();
                DrawHeaderRow();
                foreach (var layer in RenderLayer.AllLayers)
                {
                    if (!layer.IsCustom) DrawLayerRow(layer);
                }
                ImGuiNET.ImGui.EndTable();
            }
            ImGuiNET.ImGui.Spacing();

            // ② 自定义图层：同构（标签在外 + 独立表格）
            ImGuiNET.ImGui.TextDisabled("自定义图层");
            if (!RenderLayer.AllLayers.Any(l => l.IsCustom))
            {
                ImGuiNET.ImGui.TextDisabled("（暂无自定义图层——在下方添加）");
            }
            else if (ImGuiNET.ImGui.BeginTable("##layers_custom", 11, TableFlags))
            {
                SetupColumns();
                DrawHeaderRow();
                foreach (var layer in RenderLayer.AllLayers)
                {
                    if (layer.IsCustom) DrawLayerRow(layer);
                }
                ImGuiNET.ImGui.EndTable();
            }
            ImGuiNET.ImGui.Spacing();

            DrawAddSection();

            // ★ 类型过滤弹窗：延迟一帧在面板级打开（行内 id 栈对不上——项目铁律）
            if (_pendingFilterLayerName != null)
            {
                ImGuiNET.ImGui.OpenPopup("##type_filter");
                _openFilterLayerName = _pendingFilterLayerName;
                _pendingFilterLayerName = null;
            }
            DrawTypeFilterPopup();

            // ★ 视差弹窗：同样延迟一帧（见上）
            if (_pendingParallaxLayerName != null)
            {
                ImGuiNET.ImGui.OpenPopup("##parallax_edit");
                _openParallaxLayerName = _pendingParallaxLayerName;
                _pendingParallaxLayerName = null;
            }
            DrawParallaxPopup();
        }

        /// <summary>
        /// 类型过滤编辑弹窗（白名单）：
        /// <list type="bullet">
        /// <item>留空 = <b>不过滤</b>（接收全部类型，与 <c>CanAccept</c> 语义一致）</item>
        /// <item>勾选 ⇒ 加入白名单，并<b>自动从排除列表移出</b>（两列表互斥，由引擎 API 保证）</item>
        /// <item>取消勾选 ⇒ 仅移出白名单，<b>不</b>加入排除列表</item>
        /// </list>
        /// 候选类型 = 组件注册表中实现 <c>IRenderable&lt;IRenderer&gt;</c> 的类型 ∪ 本层当前白名单已有类型
        /// （后者保证接口/基类等已限定项始终可见可取消）。
        /// </summary>
        private void DrawTypeFilterPopup()
        {
            if (_openFilterLayerName == null) return;
            if (!ImGuiNET.ImGui.BeginPopup("##type_filter"))
            {
                _openFilterLayerName = null;   // 弹窗已关闭
                return;
            }

            var layer = RenderLayer.ByName(_openFilterLayerName);
            if (layer == null)
            {
                ImGuiNET.ImGui.TextDisabled("（该图层已不存在）");
                ImGuiNET.ImGui.EndPopup();
                _openFilterLayerName = null;
                return;
            }

            ImGuiNET.ImGui.Text($"类型过滤 —— {layer.Name}");
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.TextDisabled("留空 = 不过滤（接收全部类型）");
            ImGuiNET.ImGui.TextDisabled("勾选后仅接收所选类型（含其派生类型）");
            ImGuiNET.ImGui.TextDisabled("勾选会自动从「排除列表」移出（两列表互斥）");
            ImGuiNET.ImGui.TextDisabled("取消勾选不会加入排除列表");
            ImGuiNET.ImGui.Spacing();

            // 候选类型：组件注册表中的可渲染类型 ∪ 可渲染的功能节点类型（CanvasNode：节点自身即渲染项）
            //            ∪ 本层当前白名单类型
            var candidates = new List<Type>();
            foreach (var (_, type) in _app.Registry.Enumerate())
            {
                if (RenderLayer.IsRenderableType(type) && !candidates.Contains(type))
                    candidates.Add(type);
            }
            foreach (var nodeType in StoneEngine.SceneAssets.SceneBuilder.EnumerateNodeTypes())
            {
                if (RenderLayer.IsRenderableType(nodeType) && !candidates.Contains(nodeType))
                    candidates.Add(nodeType);
            }
            foreach (var t in layer.AllowedTypes)
            {
                if (!candidates.Contains(t)) candidates.Add(t);
            }
            candidates.Sort(static (a, b) => string.CompareOrdinal(a.FullName ?? a.Name, b.FullName ?? b.Name));

            ImGuiNET.ImGui.TextDisabled($"候选 {candidates.Count} 项 · 白名单 {layer.AllowedTypes.Count} 项");
            // ★ BeginChild 返回 false（子区域被完全裁切）时**仍必须 EndChild()**——返回值只决定"是否提交内容"。
            //   把 EndChild 放进 if 里会在窗口失焦/最小化（子区域被完全裁切）时漏配对，父窗口 End() 撞
            //   `Must call EndChild() and not End()!` 断言崩溃。参见 GraphEditorPanel ##graph_canvas 处说明。
            bool candidatesVisible = ImGuiNET.ImGui.BeginChild("##type_candidates", new Vector2(0f, 260f));
            if (candidatesVisible)
            {
                foreach (var t in candidates)
                {
                    // 勾选判定与 CanAccept 同口径：白名单中任一项可赋值给该类型 ⇒ 视为已允许
                    bool on = layer.AllowedTypes.Any(a => a.IsAssignableFrom(t));
                    if (ImGuiNET.ImGui.Checkbox($"{t.Name}##{t.FullName ?? t.Name}", ref on))
                    {
                        if (on)
                            layer.AddAllowedType(t);     // ★ 引擎内部自动从排除列表移出（互斥）
                        else
                            layer.RemoveAllowedType(t);  // 取消：不加入排除列表
                        InvalidateAndPersist();
                    }
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip(t.FullName ?? t.Name);
                }
            }
            ImGuiNET.ImGui.EndChild();   // ★ 无条件配对

            ImGuiNET.ImGui.Separator();
            if (ImGuiNET.ImGui.Button("清空（不过滤）"))
            {
                layer.ClearAllowedTypes();
                InvalidateAndPersist();
            }
            if (layer.HasDefaults)
            {
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("还原默认"))
                {
                    layer.RestoreDefaults();
                    InvalidateAndPersist();
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("恢复该内置层的出厂设置（含出厂白名单，如照明层 = 光照类型）");
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("关闭"))
                ImGuiNET.ImGui.CloseCurrentPopup();

            ImGuiNET.ImGui.EndPopup();
        }

        /// <summary>
        /// 视差编辑弹窗（阶段 5-2）。
        /// <para>
        /// 语义：<c>ParallaxFactor</c> = 本层跟随相机的比例。1 = 普通世界；0.5 = 半速远景；
        /// 0 = 钉在相机上；&gt;1 = 近景。默认 (1,1) ⇒ 与历史完全一致。
        /// </para>
        /// </summary>
        private void DrawParallaxPopup()
        {
            if (_openParallaxLayerName == null) return;
            if (!ImGuiNET.ImGui.BeginPopup("##parallax_edit"))
            {
                _openParallaxLayerName = null;
                return;
            }

            var layer = RenderLayer.ByName(_openParallaxLayerName);
            if (layer == null)
            {
                ImGuiNET.ImGui.TextDisabled("（该图层已不存在）");
                ImGuiNET.ImGui.EndPopup();
                _openParallaxLayerName = null;
                return;
            }

            ImGuiNET.ImGui.Text($"视差 —— {layer.Name}");
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.TextDisabled("系数 = 本层跟随相机的比例：1 = 普通世界，0.5 = 半速远景，0 = 钉在相机上");
            ImGuiNET.ImGui.TextDisabled("仅作用于 ApplyCameraTransform = true 的层（UI 层不受影响）");
            ImGuiNET.ImGui.Spacing();

            var factor = layer.ParallaxFactor;
            float fx = factor.X, fy = factor.Y;
            ImGuiNET.ImGui.SetNextItemWidth(180f);
            if (ImGuiNET.ImGui.DragFloat("X", ref fx, 0.01f, 0f, 4f, "%.3f"))
            {
                layer.ParallaxFactor = new Microsoft.Xna.Framework.Vector2(fx, layer.ParallaxFactor.Y);
                InvalidateAndPersist();
            }
            ImGuiNET.ImGui.SetNextItemWidth(180f);
            if (ImGuiNET.ImGui.DragFloat("Y", ref fy, 0.01f, 0f, 4f, "%.3f"))
            {
                layer.ParallaxFactor = new Microsoft.Xna.Framework.Vector2(layer.ParallaxFactor.X, fy);
                InvalidateAndPersist();
            }

            ImGuiNET.ImGui.Spacing();
            void Preset(string label, float x, float y)
            {
                if (!ImGuiNET.ImGui.Button(label)) return;
                layer.ParallaxFactor = new Microsoft.Xna.Framework.Vector2(x, y);
                InvalidateAndPersist();
            }
            Preset("正常 (1,1)", 1f, 1f);
            ImGuiNET.ImGui.SameLine();
            Preset("远景 (0.5,0.5)", 0.5f, 0.5f);
            ImGuiNET.ImGui.SameLine();
            Preset("钉住 (0,0)", 0f, 0f);
            ImGuiNET.ImGui.SameLine();
            Preset("近景 (1.2,1.2)", 1.2f, 1.2f);

            if (layer.HasDefaults)
            {
                ImGuiNET.ImGui.Spacing();
                if (ImGuiNET.ImGui.Button("还原默认"))
                {
                    layer.RestoreDefaults();
                    InvalidateAndPersist();
                }
            }

            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.TextDisabled("★ 相机旋转时视差不做旋转补偿；流式瓦片地图层不建议用视差。");
            if (ImGuiNET.ImGui.Button("关闭"))
                ImGuiNET.ImGui.CloseCurrentPopup();

            ImGuiNET.ImGui.EndPopup();
        }

        /// <summary>列定义（两个表格共用，保证列宽一致）。</summary>
        /// <remarks>
        /// ★ 列宽总和必须给「名称」（WidthStretch）留出可读空间：加列（Y排序 / 视差）时
        ///   同步压缩其余列，否则名称会被挤成 "Backg" 这种截断（12-12 实测踩到）。
        /// </remarks>
        private void SetupColumns()
        {
            ImGuiNET.ImGui.TableSetupColumn("可见", ImGuiTableColumnFlags.WidthFixed, 34f);
            ImGuiNET.ImGui.TableSetupColumn("名称", ImGuiTableColumnFlags.WidthStretch);
            ImGuiNET.ImGui.TableSetupColumn("顺序", ImGuiTableColumnFlags.WidthFixed, 74f);
            ImGuiNET.ImGui.TableSetupColumn("处理", ImGuiTableColumnFlags.WidthFixed, 96f);
            ImGuiNET.ImGui.TableSetupColumn("相机", ImGuiTableColumnFlags.WidthFixed, 46f);
            ImGuiNET.ImGui.TableSetupColumn("输出纹理", ImGuiTableColumnFlags.WidthFixed, 70f);
            ImGuiNET.ImGui.TableSetupColumn("需要输入", ImGuiTableColumnFlags.WidthFixed, 66f);
            ImGuiNET.ImGui.TableSetupColumn("Y排序", ImGuiTableColumnFlags.WidthFixed, 50f);
            ImGuiNET.ImGui.TableSetupColumn("视差", ImGuiTableColumnFlags.WidthFixed, 78f);
            ImGuiNET.ImGui.TableSetupColumn("过滤", ImGuiTableColumnFlags.WidthFixed, 80f);
            ImGuiNET.ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, 62f);
        }

        /// <summary>表头（只写一次）；列语义说明放在悬浮提示，避免逐行重复小字。</summary>
        private void DrawHeaderRow()
        {
            ImGuiNET.ImGui.TableNextRow(ImGuiTableRowFlags.Headers);

            ImGuiNET.ImGui.TableSetColumnIndex(0);
            ImGuiNET.ImGui.TableHeader("可见");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("该层是否参与绘制（会话内开关）");

            ImGuiNET.ImGui.TableSetColumnIndex(1);
            ImGuiNET.ImGui.TableHeader("名称");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("图层名称（内置层固定；自定义层由添加时确定）");

            ImGuiNET.ImGui.TableSetColumnIndex(2);
            ImGuiNET.ImGui.TableHeader("顺序");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("绘制顺序：数值越小越先绘制（改动会触发渲染重收集）");

            ImGuiNET.ImGui.TableSetColumnIndex(3);
            ImGuiNET.ImGui.TableHeader("处理");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("Single = 逐对象渲染（各对象依次 ping-pong 到中间纹理）\n" +
                                          "Batch = 按渲染器分组批渲染（推荐，提交开销更低）");

            ImGuiNET.ImGui.TableSetColumnIndex(4);
            ImGuiNET.ImGui.TableHeader("相机");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("是否应用相机视图矩阵\nfalse = 屏幕/UI 空间绘制（不受相机缩放与平移影响）");

            ImGuiNET.ImGui.TableSetColumnIndex(5);
            ImGuiNET.ImGui.TableHeader("输出纹理");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("true = 渲染到中间纹理并传给后续图层（可叠加后处理）\n" +
                                          "false = 直接绘制到屏幕（如 UI 层）");

            ImGuiNET.ImGui.TableSetColumnIndex(6);
            ImGuiNET.ImGui.TableHeader("需要输入");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("预留属性：当前引擎尚无消费者，改动暂不产生渲染效果");

            ImGuiNET.ImGui.TableSetColumnIndex(7);
            ImGuiNET.ImGui.TableHeader("Y排序");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("层内按世界 Y 排序（2.5D 叠放，默认关）\n" +
                                          "层内显式 Order 优先；Order 相等时 Y 小的先画（靠上=远）、Y 大的后画（靠下=近）\n" +
                                          "代价：同层不同渲染器类型会按 Y 交替，批渲染合批被打断（适合以 Sprite 为主的层）");

            ImGuiNET.ImGui.TableSetColumnIndex(8);
            ImGuiNET.ImGui.TableHeader("视差");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("视差系数（本层跟随相机的比例，默认 1,1 = 普通世界）\n" +
                                          "0.5 = 半速远景；0 = 钉在相机上；>1 = 近景\n" +
                                          "仅对 ApplyCameraTransform = true 的层生效；相机旋转时不做补偿");

            ImGuiNET.ImGui.TableSetColumnIndex(9);
            ImGuiNET.ImGui.TableHeader("过滤");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("类型白名单（AllowedTypes）：本层只接收所选类型\n" +
                                          "留空 = 不过滤（接收全部类型）\n勾选会自动从「排除列表」移出（两列表互斥）");

            ImGuiNET.ImGui.TableSetColumnIndex(10);
            ImGuiNET.ImGui.TableHeader("操作");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("内置层：还原该层出厂默认值\n自定义层：删除该图层");
        }

        /// <summary>单层一行：可见 · 名称 · 顺序 · 处理 · 相机 · 输出纹理 · 需要输入 · Y排序 · 过滤 · 操作。</summary>
        private void DrawLayerRow(RenderLayer layer)
        {
            ImGuiNET.ImGui.PushID(layer.Name);
            ImGuiNET.ImGui.TableNextRow();

            // 可见
            ImGuiNET.ImGui.TableSetColumnIndex(0);
            bool visible = layer.Visible;
            if (ImGuiNET.ImGui.Checkbox("##visible", ref visible))
            {
                layer.Visible = visible;
                InvalidateAndPersist();
            }

            // 名称（隐藏时置灰，替代原先逐行的「（已隐藏）」）
            ImGuiNET.ImGui.TableSetColumnIndex(1);
            if (layer.Visible)
                ImGuiNET.ImGui.Text(layer.Name);
            else
                ImGuiNET.ImGui.TextDisabled(layer.Name + "（已隐藏）");

            // 顺序（拖拽；松开/提交时才落盘，避免逐帧写盘）
            ImGuiNET.ImGui.TableSetColumnIndex(2);
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            int order = layer.Order;
            if (ImGuiNET.ImGui.DragInt("##order", ref order, 1f, -1000, 1000, "%d"))
            {
                layer.Order = order;
                // 排序变化需触发重收集，否则下一帧绘制顺序不刷新
                (_app.RenderManager as IMarkableInvalidate)?.Invalidate();
            }
            if (ImGuiNET.ImGui.IsItemDeactivatedAfterEdit())
                _app.SyncLayerSettingsToProject(save: true);

            // 处理模式
            ImGuiNET.ImGui.TableSetColumnIndex(3);
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            int processMode = (int)layer.ProcessMode;
            var modeNames = Enum.GetNames(typeof(RendererProcessMode));
            if (ImGuiNET.ImGui.Combo("##process", ref processMode, modeNames, modeNames.Length))
            {
                layer.ProcessMode = (RendererProcessMode)processMode;
                InvalidateAndPersist();
            }

            // 应用相机变换
            ImGuiNET.ImGui.TableSetColumnIndex(4);
            bool applyCamera = layer.ApplyCameraTransform;
            if (ImGuiNET.ImGui.Checkbox("##applycam", ref applyCamera))
            {
                layer.ApplyCameraTransform = applyCamera;
                InvalidateAndPersist();
            }

            // 输出到纹理
            ImGuiNET.ImGui.TableSetColumnIndex(5);
            bool outputToTexture = layer.OutputToTexture;
            if (ImGuiNET.ImGui.Checkbox("##outtex", ref outputToTexture))
            {
                layer.OutputToTexture = outputToTexture;
                InvalidateAndPersist();
            }

            // 需要输入（预留属性）
            ImGuiNET.ImGui.TableSetColumnIndex(6);
            bool needsInput = layer.NeedsInput;
            if (ImGuiNET.ImGui.Checkbox("##needsinput", ref needsInput))
            {
                layer.NeedsInput = needsInput;
                _app.SyncLayerSettingsToProject(save: true);
            }

            // 层内按世界 Y 排序（阶段 5）
            ImGuiNET.ImGui.TableSetColumnIndex(7);
            bool ySort = layer.YSortEnabled;
            if (ImGuiNET.ImGui.Checkbox("##ysort", ref ySort))
            {
                layer.YSortEnabled = ySort;
                InvalidateAndPersist();   // 开启/关闭都要让排序重算（并落盘到 LayerSettings）
            }

            // 视差（阶段 5-2）：按钮显示当前系数，点开弹窗编辑
            ImGuiNET.ImGui.TableSetColumnIndex(8);
            var parallax = layer.ParallaxFactor;
            string parallaxSummary = layer.HasParallax
                ? $"{parallax.X:0.##}/{parallax.Y:0.##}"
                : "1/1";
            if (ImGuiNET.ImGui.SmallButton($"{parallaxSummary}##parallax"))
                _pendingParallaxLayerName = layer.Name;   // ★ 延迟一帧在面板级打开（行内 id 无效）
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("编辑本层视差系数（跟随相机的比例）\n1/1 = 普通世界（默认）");

            // 过滤（类型白名单摘要 + 打开编辑弹窗）
            ImGuiNET.ImGui.TableSetColumnIndex(9);
            string filterSummary = layer.AllowedTypes.Count > 0
                ? $"限定{layer.AllowedTypes.Count}"
                : (layer.ExcludedTypes.Count > 0 ? $"不过滤/排除{layer.ExcludedTypes.Count}" : "不过滤");
            if (ImGuiNET.ImGui.SmallButton($"{filterSummary}##filter"))
                _pendingFilterLayerName = layer.Name;   // ★ 延迟一帧在面板级打开（行内 id 无效）
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("编辑该层的类型白名单（AllowedTypes）\n留空 = 不过滤（接收全部类型）");

            // 操作：内置层「还原」/ 自定义层「删除」
            ImGuiNET.ImGui.TableSetColumnIndex(10);
            if (layer.HasDefaults)
            {
                if (ImGuiNET.ImGui.SmallButton("还原"))
                {
                    layer.RestoreDefaults();
                    InvalidateAndPersist();
                    DebugLog.Info($"[图层管理] 已恢复内置图层「{layer.Name}」默认设置");
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip($"把「{layer.Name}」的全部属性重置为出厂默认值\n（顺序/可见/处理/相机/输出纹理/需要输入/Y 排序）");
            }
            else if (layer.IsCustom)
            {
                if (ImGuiNET.ImGui.SmallButton("删除"))
                {
                    if (RenderLayer.UnregisterCustom(layer.Name))
                    {
                        DebugLog.Info($"[图层管理] 已删除自定义图层「{layer.Name}」");
                        InvalidateAndPersist();
                    }
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip($"删除自定义图层「{layer.Name}」（已引用该层的节点将回退到 Default）");
            }

            ImGuiNET.ImGui.PopID();
        }

        /// <summary>「添加自定义图层」区（表格下方单行）。</summary>
        private void DrawAddSection()
        {
            ImGuiNET.ImGui.TextDisabled("添加自定义图层");
            ImGuiNET.ImGui.SetNextItemWidth(160f);
            ImGuiNET.ImGui.InputTextWithHint("##add_name", "图层名称", ref _addName, 64);
            ImGuiNET.ImGui.SameLine();

            ImGuiNET.ImGui.SetNextItemWidth(90f);
            ImGuiNET.ImGui.DragInt("##add_order", ref _addOrder, 1f, -1000, 1000, "%d");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("初始绘制顺序（添加后仍可在表格中修改）");
            ImGuiNET.ImGui.SameLine();

            ImGuiNET.ImGui.SetNextItemWidth(104f);
            int addMode = (int)_addProcessMode;
            var addModeNames = Enum.GetNames(typeof(RendererProcessMode));
            if (ImGuiNET.ImGui.Combo("##add_process", ref addMode, addModeNames, addModeNames.Length))
                _addProcessMode = (RendererProcessMode)addMode;
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("初始处理模式（添加后仍可在表格中修改）");
            ImGuiNET.ImGui.SameLine();

            if (ImGuiNET.ImGui.Button("添加"))
            {
                string name = _addName.Trim();
                if (string.IsNullOrEmpty(name))
                {
                    DebugLog.Warn("[图层管理] 图层名称不能为空");
                }
                else
                {
                    var layer = RenderLayer.RegisterCustom(name, _addOrder, _addProcessMode);
                    DebugLog.Info($"[图层管理] 已添加自定义图层「{layer.Name}」（Order={layer.Order}, Mode={layer.ProcessMode}）");
                    InvalidateAndPersist();
                    _addName = string.Empty;
                }
            }

            ImGuiNET.ImGui.TextDisabled("同名的引擎内置图层默认即可共用；重复添加同名返回既有图层。");
        }

        /// <summary>属性已写入全局注册表：触发渲染重收集 + 统一表落盘（内置层也落盘）。</summary>
        private void InvalidateAndPersist()
        {
            (_app.RenderManager as IMarkableInvalidate)?.Invalidate();
            _app.SyncLayerSettingsToProject(save: true);
        }
    }
}
