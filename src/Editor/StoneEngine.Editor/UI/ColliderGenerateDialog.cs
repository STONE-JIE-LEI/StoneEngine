using System;
using System.Collections.Generic;
using ImGuiNET;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Editor.UI.ColliderShape;
using StoneEngine.Physics;
// ★ 编辑器工程开了 UseWindowsForms ⇒ 别名钉到 MonoGame 类型（同 ColliderGenOptions.cs 的约定）
using Color = Microsoft.Xna.Framework.Color;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Editor.UI
{
    // ★ 别名必须放 namespace 声明内：外层 StoneEngine.ImGui 命名空间会遮蔽 ImGuiNET.ImGui 类型
    using ImGui = ImGuiNET.ImGui;

    /// <summary>
    /// 「生成碰撞体」对话框（<b>名义 modal</b>：独立普通窗口，不锁 ImGui 输入）。
    /// <para>
    /// 数据流：<see cref="ColliderSourceReader"/> 读节点上的 Sprite/Text →
    /// 本对话框按参数算出 <see cref="ColliderGenResult"/>（预览与写回<b>共用同一份结果</b>）→
    /// 确定时由编辑器以<b>一次</b> <c>SetProperties</c>（= 一个撤销单元）写回 RigidBody2D 的镜像属性 →
    /// 引擎侧 <c>RigidBody2D.SyncColliderFromMirror()</c> 落到唯一 Fixture。
    /// </para>
    /// <para>
    /// ★ <b>零副作用保证</b>：对话框期间只读文档/实况组件，只写 <c>EditorApp.ColliderGen*</c> 状态；
    /// 取消 / 点 × 关闭不触碰 <c>SetProperty</c>、撤销栈与场景。像素读取是只读回读，纹理句柄在关闭时反注册。
    /// </para>
    /// <para>
    /// 全部判定逻辑（形状解析 / 结果组装 / 属性校验 / 坐标换算 / 几何生成）都是 <c>public static</c> 纯函数，
    /// 刻意保持可在无窗口环境断言（<c>tools/StoneEngine.ConsoleVerify</c>）。
    /// </para>
    /// </summary>
    public static class ColliderGenerateDialog
    {
        /// <summary>窗口标题（同时是 ImGui 窗口 ID）。</summary>
        public const string WindowTitle = "生成碰撞体";

        /// <summary>目标组件类型键（<c>type.FullName</c>，与 <c>SceneComponentRegistry.DefaultKey</c> 同源）。</summary>
        public const string RigidBodyTypeKey = "StoneEngine.Physics.RigidBody2D";

        /// <summary>动作方法名（与 <c>RigidBody2D.GenerateCollider</c> 的 <c>[SceneAction]</c> 同源）。</summary>
        public const string ActionName = "GenerateCollider";

        /// <summary>预览画布最小宽度（像素）。</summary>
        private const float PreviewMinWidth = 320f;

        /// <summary>预览画布最小高度（像素）。</summary>
        private const float PreviewMinHeight = 180f;

        /// <summary>窗口默认尺寸（用户可拖拽边缘任意缩放；仅首次生效，之后由 imgui.ini 记住）。</summary>
        private const float DefaultWindowWidth = 700f;

        /// <summary>窗口默认高度。</summary>
        private const float DefaultWindowHeight = 660f;

        /// <summary>窗口最小尺寸（防止被拖成看不清的状态）。</summary>
        private const float MinWindowWidth = 420f;

        /// <summary>窗口最小高度。</summary>
        private const float MinWindowHeight = 360f;

        /// <summary>「1:1」按钮的待居中请求（下一帧在预览里按当前画布尺寸居中）。</summary>
        private static bool _oneToOnePending;

        // ==================== 形状源缓存（只读快照；跨帧复用避免每帧 GetData） ====================

        private static ColliderSourceData? _sourceCache;
        private static Guid _sourceNode = Guid.Empty;
        private static string _sourceTypeKey = string.Empty;

        /// <summary>预览是否可见（对话框打开且已注册纹理）。</summary>
        public static bool HasOpenPreview(EditorApp app) => app != null && app.ColliderGenHasPreview;

        // ==================== 生命周期 ====================

        /// <summary>
        /// 请求打开对话框（由 <c>[SceneAction]</c> 处理器调用；只置状态 + 读形状源，失败只写 error）。
        /// </summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="nodeGuid">目标节点 Guid（<b>发起时锁定</b>）。</param>
        /// <param name="typeKey">目标组件类型键。</param>
        public static void Request(EditorApp app, Guid nodeGuid, string typeKey)
        {
            if (app == null) return;

            string key = string.IsNullOrEmpty(typeKey) ? RigidBodyTypeKey : typeKey;
            var source = ColliderSourceReader.Read(app, nodeGuid, key);
            _sourceCache = source;
            _sourceNode = nodeGuid;
            _sourceTypeKey = key;

            app.ColliderGenNodeGuid = nodeGuid;
            app.ColliderGenTypeKey = key;
            app.ColliderGenOptions = new ColliderGenOptions();
            app.ColliderGenPan = new Vector2(8f, 8f);
            app.ColliderGenZoom = 1f;
            app.ColliderGenFitPending = true;
            app.ColliderGenNotice = source.Notice;
            app.ColliderGenError = source.Ok ? string.Empty : source.Error;
            app.ColliderGenSrcSize = source.Ok ? source.SourceSize : Vector2.Zero;
            app.ShowColliderGenDialog = true;

            RegisterPreviewTexture(app, source);

            if (source.Ok)
                DebugLog.Info($"[碰撞体生成] 打开对话框：节点 {nodeGuid:N}（源 {source.SourceKind}，"
                              + $"区域 {source.Region.Width}×{source.Region.Height}，绘制 {source.DrawnSize.X:0.#}×{source.DrawnSize.Y:0.#}）");
            else
                DebugLog.Warn($"[碰撞体生成] 无法读取形状源：{source.Error}");
        }

        /// <summary>
        /// 关闭对话框并释放预览纹理句柄（幂等；取消 / × / 确定后都必须调用）。
        /// <para>★ 只反注册 ImGui 句柄，<b>不 Dispose 纹理</b>——纹理属于 Sprite（由资源管理器持有）。</para>
        /// </summary>
        /// <param name="app">编辑器应用。</param>
        public static void Close(EditorApp app)
        {
            if (app == null) return;
            if (app.ColliderGenTexId != IntPtr.Zero)
            {
                app.ImGui?.UnregisterTexture(app.ColliderGenTexId);
                app.ColliderGenTexId = IntPtr.Zero;
            }
            app.ShowColliderGenDialog = false;
            app.ColliderGenError = string.Empty;
            _oneToOnePending = false;
            _sourceCache = null;
            _sourceNode = Guid.Empty;
            _sourceTypeKey = string.Empty;
        }

        private static void RegisterPreviewTexture(EditorApp app, ColliderSourceData source)
        {
            if (app.ImGui == null || source?.Texture == null) return;
            if (app.ColliderGenTexId != IntPtr.Zero) return;
            app.ColliderGenTexId = app.ImGui.RegisterTexture(source.Texture);
        }

        /// <summary>取形状源（键变化或首次访问时重新读取；只读）。</summary>
        private static ColliderSourceData? Source(EditorApp app)
        {
            if (_sourceCache == null
                || _sourceNode != app.ColliderGenNodeGuid
                || !string.Equals(_sourceTypeKey, app.ColliderGenTypeKey, StringComparison.Ordinal))
            {
                _sourceCache = ColliderSourceReader.Read(app, app.ColliderGenNodeGuid, app.ColliderGenTypeKey);
                _sourceNode = app.ColliderGenNodeGuid;
                _sourceTypeKey = app.ColliderGenTypeKey ?? string.Empty;
            }
            return _sourceCache;
        }

        // ==================== 纯函数（无窗口可断言） ====================

        /// <summary>纹理坐标 → 屏幕坐标（<b>纯函数</b>）。</summary>
        public static Vector2 TexToScreen(Vector2 tex, Vector2 origin, Vector2 pan, float zoom)
            => origin + pan + tex * zoom;

        /// <summary>屏幕坐标 → 纹理坐标（<b>纯函数</b>；与 <c>AtlasSplitPanel.ScreenToTex</c> 同式）。</summary>
        public static Vector2 ScreenToTex(Vector2 screen, Vector2 origin, Vector2 pan, float zoom)
            => (screen - origin - pan) / zoom;

        /// <summary>
        /// <b>形状解析（纯函数）</b>：<c>Auto</c> 时 Outline⇒多边形、Bounds/TightBounds⇒矩形；
        /// 显式指定的形状原样返回。
        /// </summary>
        public static ColliderShapeKind ResolveAutoKind(ColliderShapeSource source, ColliderShapeKind requested)
        {
            if (requested != ColliderShapeKind.Auto) return requested;
            return source == ColliderShapeSource.Outline ? ColliderShapeKind.Polygon : ColliderShapeKind.Box;
        }

        /// <summary>
        /// <b>参数归一化（纯函数）</b>：把不可用的来源选择回退到可用的最接近项，避免"选了却没反应"。
        /// </summary>
        public static ColliderGenOptions Normalize(ColliderGenOptions opt, ColliderSourceData? src)
        {
            if (opt == null) return new ColliderGenOptions();
            if (src == null || !src.Ok) return opt;
            if (src.Pixels == null)
                return opt.Source == ColliderShapeSource.Bounds ? opt : opt with { Source = ColliderShapeSource.Bounds };
            if (opt.Source == ColliderShapeSource.Outline && !src.CanUseOutline)
                return opt with { Source = ColliderShapeSource.TightBounds };
            return opt;
        }

        /// <summary>
        /// <b>主计算（纯函数）</b>：参数 + 形状源 → 结果（预览与写回共用）。
        /// </summary>
        /// <param name="opt">生成参数（调用前建议先过 <see cref="Normalize"/>）。</param>
        /// <param name="src">形状源（null / 无效 ⇒ 返回带 Notice 的空结果）。</param>
        public static ColliderGenResult Build(ColliderGenOptions opt, ColliderSourceData? src)
        {
            var result = new ColliderGenResult();
            if (opt == null) opt = new ColliderGenOptions();

            if (src == null || !src.Ok)
            {
                result.Kind = ColliderShapeKind.Box;
                result.Notice = src?.Error ?? "形状源不可用";
                return result;
            }

            opt = Normalize(opt, src);
            result.CanUseOutline = src.CanUseOutline;
            result.Notice = src.Notice;
            result.SourceRect = src.Region;

            var kind = ResolveAutoKind(opt.Source, opt.Shape);
            if (kind == ColliderShapeKind.Polygon && opt.Source != ColliderShapeSource.Outline)
            {
                kind = ColliderShapeKind.Box;
                result.Notice = AppendNotice(result.Notice, "多边形需要「真实轮廓」来源；已按矩形生成");
            }
            result.Kind = kind;

            if (opt.Source == ColliderShapeSource.Outline && kind == ColliderShapeKind.Polygon)
                return BuildOutline(opt, src, result);
            if (opt.Source == ColliderShapeSource.TightBounds)
                return BuildTightBounds(opt, src, result);
            return BuildBounds(opt, src, result);
        }

        /// <summary><b>按绘制尺寸生成（纯函数）</b>——Bounds 路径：矩形 / 圆形。</summary>
        public static ColliderGenResult BuildFromBounds(ColliderGenOptions opt, Vector2 drawnSize, Vector2 pivot)
        {
            opt ??= new ColliderGenOptions();
            // 合成一个"无像素"的形状源，复用 Build 的归一化与降级链（Source 会被归一化为 Bounds）
            var src = new ColliderSourceData
            {
                Ok = true,
                DrawnSize = drawnSize,
                SourceSize = drawnSize,
                Pivot = pivot,
                Region = new Rectangle(0, 0, Math.Max(1, (int)MathF.Round(drawnSize.X)),
                    Math.Max(1, (int)MathF.Round(drawnSize.Y))),
                CanUseOutline = false,
            };
            return Build(opt, src);
        }

        /// <summary>
        /// <b>按像素生成（纯函数）</b>——TightBounds / Outline 路径。
        /// 参数含义与 <see cref="Build"/> 一致；<paramref name="pixels"/> 为整张纹理行主序像素。
        /// </summary>
        public static ColliderGenResult BuildFromPixels(
            ColliderGenOptions opt, Color[] pixels, int texW, int texH,
            Rectangle region, Vector2 pivot, Vector2 drawnSize, bool canOutline = true)
        {
            var src = new ColliderSourceData
            {
                Ok = true,
                Pixels = pixels,
                TexW = texW,
                TexH = texH,
                Region = region,
                SourceSize = new Vector2(region.Width, region.Height),
                DrawnSize = drawnSize,
                Pivot = pivot,
                CanUseOutline = canOutline,
            };
            return Build(opt ?? new ColliderGenOptions(), src);
        }

        private static ColliderGenResult BuildBounds(ColliderGenOptions opt, ColliderSourceData src, ColliderGenResult result)
        {
            var size = src.DrawnSize;
            if (size.X <= 0f || size.Y <= 0f)
            {
                result.Notice = AppendNotice(result.Notice, "绘制尺寸为 0，无法生成");
                return result;
            }
            var center = (new Vector2(0.5f, 0.5f) - src.Pivot) * size;

            if (result.Kind == ColliderShapeKind.Circle)
            {
                float radius = MathF.Max(0.5f, MathF.Min(size.X, size.Y) * 0.5f + opt.Padding);
                result.CircleRadius = radius;
                result.CircleOffset = center;
                result.PreviewOutline = BoxCornersTex(src, center, new Vector2(radius * 2f, radius * 2f));
            }
            else
            {
                result.BoxSize = new Vector2(MathF.Max(1f, size.X + opt.Padding * 2f),
                                             MathF.Max(1f, size.Y + opt.Padding * 2f));
                result.BoxOffset = center;
                result.PreviewOutline = BoxCornersTex(src, center, result.BoxSize);
            }
            return result;
        }

        private static ColliderGenResult BuildTightBounds(ColliderGenOptions opt, ColliderSourceData src, ColliderGenResult result)
        {
            if (src.Pixels == null)
            {
                result.Notice = AppendNotice(result.Notice, "没有像素数据，已退回绘制尺寸");
                return BuildBounds(opt, src, result);
            }

            var trimmed = StoneEngine.Animation.SepaAtlasUtils.TrimOpaque(
                src.Pixels, src.TexW, src.Region, opt.AlphaThreshold);
            if (trimmed.Width <= 0 || trimmed.Height <= 0)
            {
                result.Notice = AppendNotice(result.Notice, "区域内没有不透明像素（可降低 alpha 阈值）");
                result.Kind = ColliderShapeKind.Box;
                result.BoxSize = Vector2.Zero;
                result.BoxOffset = Vector2.Zero;
                result.PreviewOutline = new List<Vector2>();
                return result;
            }

            var scale = src.TexToDrawnScale;
            var originTex = OriginTex(src);
            var size = new Vector2(trimmed.Width * scale.X, trimmed.Height * scale.Y);
            var centerTex = new Vector2(trimmed.X + trimmed.Width * 0.5f, trimmed.Y + trimmed.Height * 0.5f);
            var center = (centerTex - originTex) * scale;

            if (result.Kind == ColliderShapeKind.Circle)
            {
                float radius = MathF.Max(0.5f, MathF.Min(size.X, size.Y) * 0.5f + opt.Padding);
                result.CircleRadius = radius;
                result.CircleOffset = center;
                result.PreviewOutline = BoxCornersTex(src, center, new Vector2(radius * 2f, radius * 2f));
            }
            else
            {
                result.BoxSize = new Vector2(MathF.Max(1f, size.X + opt.Padding * 2f),
                                             MathF.Max(1f, size.Y + opt.Padding * 2f));
                result.BoxOffset = center;
                result.PreviewOutline = BoxCornersTex(src, center, result.BoxSize);
            }
            return result;
        }

        private static ColliderGenResult BuildOutline(ColliderGenOptions opt, ColliderSourceData src, ColliderGenResult result)
        {
            if (src.Pixels == null)
            {
                result.Kind = ColliderShapeKind.Box;
                result.Notice = AppendNotice(result.Notice, "没有像素数据，已退回矩形");
                return BuildBounds(opt, src, result);
            }

            var points = ColliderOutline.ComputeAlphaOutline(
                src.Pixels, src.TexW, src.TexH, src.Region, opt.AlphaThreshold);
            var hull = ColliderOutline.ConvexHull(points);
            if (hull.Count < 3)
            {
                result.Kind = ColliderShapeKind.Box;
                result.Notice = AppendNotice(result.Notice, "有效轮廓点不足（可降低 alpha 阈值或改用紧致矩形）");
                return BuildBounds(opt, src, result);
            }

            int maxVertices = Math.Clamp(opt.MaxVertices, 3, 64);
            float epsilon = opt.RdpEpsilon;
            var simplified = ColliderOutline.Normalize(ColliderOutline.SimplifyRdp(hull, epsilon), 1f);
            for (int guard = 0; simplified.Count > maxVertices && guard < 12; guard++)
            {
                epsilon = epsilon <= 0f ? 1f : epsilon * 1.5f;
                simplified = ColliderOutline.Normalize(ColliderOutline.SimplifyRdp(hull, epsilon), 1f);
            }
            if (simplified.Count > maxVertices)
            {
                // 抽稀到头仍超限：退化为凸包包围盒（功能完整、精度降级）
                var bounds = ColliderOutline.BoundsOf(simplified);
                simplified = new List<Vector2>
                {
                    new Vector2(bounds.X, bounds.Y),
                    new Vector2(bounds.X + bounds.Width, bounds.Y),
                    new Vector2(bounds.X + bounds.Width, bounds.Y + bounds.Height),
                    new Vector2(bounds.X, bounds.Y + bounds.Height),
                };
                result.Notice = AppendNotice(result.Notice, "顶点数超限，已退化为凸包包围盒");
            }
            if (simplified.Count < 3)
            {
                result.Kind = ColliderShapeKind.Box;
                result.Notice = AppendNotice(result.Notice, "抽稀后顶点不足 3 个，已退回矩形");
                return BuildBounds(opt, src, result);
            }

            var scale = src.TexToDrawnScale;
            var originTex = OriginTex(src);
            var local = new List<Vector2>(simplified.Count);
            foreach (var p in simplified)
            {
                // 区域内局部坐标 → 纹理坐标 → 以图形原点为中心的绘制坐标
                var texPt = p + new Vector2(src.Region.X, src.Region.Y);
                local.Add(new Vector2((texPt.X - originTex.X) * scale.X, (texPt.Y - originTex.Y) * scale.Y));
            }
            if (MathF.Abs(opt.Padding) > 0.001f) local = ExpandFromCentroid(local, opt.Padding);

            result.Vertices = local;
            result.PolygonOffset = Vector2.Zero;
            result.PreviewOutline = new List<Vector2>(local.Count);
            for (int i = 0; i < local.Count; i++)
                result.PreviewOutline.Add(LocalToTex(local[i], originTex, scale));
            return result;
        }

        /// <summary>
        /// <b>结果 → 待写入属性（纯函数）</b>：校验尺寸/顶点数并组装
        /// <c>ColliderShape</c> + 对应形状属性（<b>一次</b>写回 = 一个撤销单元）。
        /// </summary>
        /// <param name="r">生成结果。</param>
        /// <param name="props">属性名/值序列（失败时为空数组）。</param>
        /// <param name="error">失败原因（成功时为空串）。</param>
        /// <returns>可写入返回 true。</returns>
        public static bool TryBuildProps(ColliderGenResult? r, out (string Name, object? Value)[] props, out string error)
        {
            props = Array.Empty<(string, object?)>();
            error = string.Empty;
            if (r == null) { error = "生成结果为空"; return false; }

            var list = new List<(string, object?)>();
            switch (r.Kind)
            {
                case ColliderShapeKind.Box:
                    if (r.BoxSize.X < 1f || r.BoxSize.Y < 1f)
                    {
                        error = $"矩形尺寸过小（{r.BoxSize.X:0.#}×{r.BoxSize.Y:0.#}，至少 1×1）";
                        return false;
                    }
                    list.Add((nameof(RigidBody2D.ColliderShape), ColliderShapeType.Box));
                    list.Add((nameof(RigidBody2D.BoxSize), r.BoxSize));
                    list.Add((nameof(RigidBody2D.BoxOffset), r.BoxOffset));
                    break;

                case ColliderShapeKind.Circle:
                    if (r.CircleRadius < 0.5f)
                    {
                        error = $"圆半径过小（{r.CircleRadius:0.##}，至少 0.5）";
                        return false;
                    }
                    list.Add((nameof(RigidBody2D.ColliderShape), ColliderShapeType.Circle));
                    list.Add((nameof(RigidBody2D.CircleRadius), r.CircleRadius));
                    list.Add((nameof(RigidBody2D.CircleOffset), r.CircleOffset));
                    break;

                case ColliderShapeKind.Polygon:
                    if (r.Vertices == null || r.Vertices.Count < 3)
                    {
                        error = $"多边形顶点不足（{r.Vertices?.Count ?? 0}，至少 3）";
                        return false;
                    }
                    if (r.Vertices.Count > 64)
                    {
                        error = $"多边形顶点过多（{r.Vertices.Count}，上限 64）";
                        return false;
                    }
                    list.Add((nameof(RigidBody2D.ColliderShape), ColliderShapeType.Polygon));
                    // ★ 声明类型是 List<Vector2>（不能传数组：序列化按声明类型进行，见 ColliderGenOptions 的 C2 说明）
                    list.Add((nameof(RigidBody2D.PolygonVertices), new List<Vector2>(r.Vertices)));
                    list.Add((nameof(RigidBody2D.PolygonOffset), r.PolygonOffset));
                    break;

                default:
                    error = "未知的形状种类";
                    return false;
            }

            props = list.ToArray();
            return true;
        }

        // ==================== 绘制 ====================

        /// <summary>
        /// 对话框绘制（由 <c>EditorUi.Draw</c> 每帧调用一次）。
        /// </summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="confirm">确定回调：<c>(节点 Guid, 组件类型键, 生成结果)</c>；写回由编辑器负责。</param>
        public static void Draw(EditorApp app, Action<Guid, string, ColliderGenResult>? confirm)
        {
            if (app == null || !app.ShowColliderGenDialog) return;
            if (app.ImGui == null) return;

            // ★ 可拖拽缩放：刻意**不加** AlwaysAutoResize —— 它会让窗口尺寸恒等于内容尺寸（边缘拖不动），
            //   预览区也就永远只有几百像素宽。现在窗口可任意拉大、预览区随之填满 ⇒ 大图与视力不便的用户看得清。
            const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse;
            var defaultSize = new System.Numerics.Vector2(DefaultWindowWidth, DefaultWindowHeight);
            ImGui.SetNextWindowSizeConstraints(
                new System.Numerics.Vector2(MinWindowWidth, MinWindowHeight),
                new System.Numerics.Vector2(float.MaxValue, float.MaxValue));

            if (app.IsSelfCheck)
            {
                // 自检期强制浮动 + 固定位置/尺寸 + 置顶。
                //   ★ 位置选左下：既避开 240×160 的「视口中心区」截图采样矩形（画面中部），
                //     也避开右侧 1130+ 的检查器 —— 否则会把检查器挡得拍不到它的「节点属性」区块。
                //   ★ 置顶是必需的：不置顶会被同区域的停靠面板盖住（与 ViewportPanel 自检期同一手法）。
                ImGui.SetNextWindowDockID(0, ImGuiCond.Always);
                ImGui.SetNextWindowPos(new System.Numerics.Vector2(14f, 372f), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new System.Numerics.Vector2(440f, 500f), ImGuiCond.Always);
                ImGui.SetNextWindowFocus();
            }
            else
            {
                ImGui.SetNextWindowSize(defaultSize, ImGuiCond.FirstUseEver);
            }

            bool open = true;
            if (!ImGui.Begin(WindowTitle, ref open, flags))
            {
                ImGui.End();                       // 折叠时 Begin 返回 false，仍需配对 End
                if (!open) Close(app);
                return;
            }

            try
            {
                var source = Source(app);
                RegisterPreviewTexture(app, source!);
                // ★「适配实际尺寸」勾选即时生效：DrawnSize = 基础尺寸 × 缩放（幂等，无需重读像素；
                //   下游几何与预览映射全部由 DrawnSize 派生）。
                source?.ApplyRenderedScale(app.ColliderGenOptions.MatchRenderedScale);

                // 顶部状态：致命错误 > 降级提示
                if (!string.IsNullOrEmpty(app.ColliderGenError))
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1f, 0.45f, 0.4f, 1f));
                    ImGui.TextWrapped("无法生成：" + app.ColliderGenError);
                    ImGui.PopStyleColor();
                }
                else if (!string.IsNullOrEmpty(app.ColliderGenNotice))
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.85f, 0.78f, 0.5f, 1f));
                    ImGui.TextWrapped("提示：" + app.ColliderGenNotice);
                    ImGui.PopStyleColor();
                }

                ImGui.Separator();
                // 参数区可折叠：想最大化查看器时收起来（窗口本身也可拖拽缩放）
                if (ImGui.CollapsingHeader("参数##cg_params", ImGuiTreeNodeFlags.DefaultOpen))
                    DrawOptions(app, source);

                var result = source != null && source.Ok ? Build(app.ColliderGenOptions, source) : null;
                string propError = string.Empty;
                bool valid = result != null && TryBuildProps(result, out _, out propError);
                string blocked = valid ? string.Empty : (result == null ? app.ColliderGenError : propError);

                ImGui.Separator();
                if (source != null && source.Ok)
                {
                    DrawViewRow(app);
                    DrawPreview(app, source, result);
                }
                else
                {
                    // 没有可用形状源 ⇒ 不画空查看器（一大片棋盘反而掩盖错误；错误文案顶部已给出）
                    ImGui.TextDisabled("（无可用形状源，无法预览）");
                }

                if (result != null)
                {
                    ImGui.TextDisabled($"形状：{KindLabel(result.Kind)}"
                        + (result.Kind == ColliderShapeKind.Polygon ? $"（{result.Vertices?.Count ?? 0} 顶点）" : string.Empty)
                        + $"　来源：{SourceLabel(app.ColliderGenOptions.Source)}");
                }
                DrawSizeReadout(app, source);
                if (!valid && !string.IsNullOrEmpty(blocked))
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1f, 0.55f, 0.45f, 1f));
                    ImGui.TextWrapped("不可写入：" + blocked);
                    ImGui.PopStyleColor();
                }

                ImGui.Spacing();
                ImGui.BeginDisabled(!valid);
                bool confirmed = ImGui.Button("确定");
                ImGui.EndDisabled();
                if (!valid && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip(blocked);
                ImGui.SameLine();
                if (ImGui.Button("取消")) { Close(app); return; }
                ImGui.SameLine();
                ImGui.TextDisabled("确定后可用 Ctrl+Z 撤销");

                if (confirmed && result != null)
                {
                    Guid nodeGuid = app.ColliderGenNodeGuid;
                    string typeKey = app.ColliderGenTypeKey;
                    Close(app);
                    confirm?.Invoke(nodeGuid, typeKey, result);
                    return;
                }
            }
            finally
            {
                ImGui.End();
                if (!open) Close(app);             // × 关闭 → 同步开关
            }
        }

        private static void DrawOptions(EditorApp app, ColliderSourceData? source)
        {
            bool hasPixels = source?.Pixels != null;
            bool canOutline = source?.CanUseOutline == true;
            var opt = Normalize(app.ColliderGenOptions, source);
            app.ColliderGenOptions = opt;

            var sourceLabels = new[] { "绘制尺寸", "紧致矩形", "真实轮廓" };
            int srcIndex = Math.Clamp((int)opt.Source, 0, sourceLabels.Length - 1);
            ImGui.SetNextItemWidth(160f);
            ImGui.BeginDisabled(!hasPixels);
            bool srcChanged = ImGui.Combo("来源##cg_source", ref srcIndex, sourceLabels, sourceLabels.Length);
            ImGui.EndDisabled();
            if (!hasPixels && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("该数据源没有像素（Text 或纹理未加载）：只能按绘制尺寸近似");
            else if (hasPixels && !canOutline && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("真实轮廓不可用（纹理过大或像素读取失败）：请用紧致矩形");
            if (srcChanged) opt = opt with { Source = (ColliderShapeSource)srcIndex };

            var kindLabels = new[] { "自动", "矩形", "圆形", "多边形" };
            int kindIndex = Math.Clamp((int)opt.Shape, 0, kindLabels.Length - 1);
            ImGui.SetNextItemWidth(160f);
            if (ImGui.Combo("形状##cg_shape", ref kindIndex, kindLabels, kindLabels.Length))
                opt = opt with { Shape = (ColliderShapeKind)kindIndex };
            if (!canOutline && ImGui.IsItemHovered())
                ImGui.SetTooltip("多边形需要「真实轮廓」来源；不可用时选择多边形会降级为矩形");

            float padding = opt.Padding;
            ImGui.SetNextItemWidth(160f);
            if (ImGui.DragFloat("边缘留白 (px)##cg_pad", ref padding, 0.5f, -64f, 64f, "%.1f"))
                opt = opt with { Padding = padding };
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("正值向外扩张、负值向内收缩；0 = 贴合原始尺寸");

            int threshold = Math.Clamp(opt.AlphaThreshold, 1, 255);
            ImGui.SetNextItemWidth(160f);
            if (ImGui.SliderInt("Alpha 阈值##cg_alpha", ref threshold, 1, 255))
                opt = opt with { AlphaThreshold = threshold };
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("alpha > 阈值 视为不透明；阈值越大轮廓越贴合不透明像素（越「瘦」）");

            ImGui.BeginDisabled(opt.Source != ColliderShapeSource.Outline);
            float epsilon = opt.RdpEpsilon;
            ImGui.SetNextItemWidth(160f);
            if (ImGui.DragFloat("抽稀容差 (px)##cg_eps", ref epsilon, 0.1f, 0f, 8f, "%.2f"))
                opt = opt with { RdpEpsilon = epsilon };

            int maxVertices = Math.Clamp(opt.MaxVertices, 3, 64);
            ImGui.SetNextItemWidth(160f);
            if (ImGui.SliderInt("顶点上限##cg_maxv", ref maxVertices, 3, 64))
                opt = opt with { MaxVertices = maxVertices };
            ImGui.EndDisabled();
            if (opt.Source != ColliderShapeSource.Outline && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("仅「真实轮廓」来源有效");

            ImGui.Spacing();
            bool matchScale = opt.MatchRenderedScale;
            if (ImGui.Checkbox("适配实际尺寸##cg_matchscale", ref matchScale))
                opt = opt with { MatchRenderedScale = matchScale };
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("勾选后碰撞体 = 源区域尺寸 × 节点世界缩放 × 精灵 Scale，与屏幕上看到的精灵一样大。\n"
                                 + "不勾选则按未缩放的源尺寸生成 —— Aether 的夹具不会自动跟随节点缩放，\n"
                                 + "所以缩放过的节点不勾选就会出现「碰撞体比精灵小/大」。");

            var renderedScale = source?.RenderedScale ?? Vector2.One;
            if (MathF.Abs(renderedScale.X - 1f) > 0.001f || MathF.Abs(renderedScale.Y - 1f) > 0.001f)
            {
                ImGui.SameLine();
                ImGui.PushStyleColor(ImGuiCol.Text, opt.MatchRenderedScale
                    ? new System.Numerics.Vector4(0.6f, 0.9f, 0.6f, 1f)
                    : new System.Numerics.Vector4(0.95f, 0.75f, 0.4f, 1f));
                ImGui.TextUnformatted(opt.MatchRenderedScale
                    ? $"已适配 ×{renderedScale.X:0.##}/×{renderedScale.Y:0.##}"
                    : $"！有缩放 ×{renderedScale.X:0.##}/×{renderedScale.Y:0.##}，未适配");
                ImGui.PopStyleColor();
            }

            app.ColliderGenOptions = opt;
        }

        /// <summary>视图工具行：适应窗口 / 1:1（放大预览的快捷入口；滚轮与双击同理）。</summary>
        private static void DrawViewRow(EditorApp app)
        {
            if (ImGui.SmallButton("适应窗口##cg_fit")) app.ColliderGenFitPending = true;
            ImGui.SameLine();
            if (ImGui.SmallButton("1:1##cg_one")) { app.ColliderGenZoom = 1f; _oneToOnePending = true; }
            ImGui.SameLine();
            ImGui.TextDisabled("滚轮缩放 · 中键平移 · 双击适应");
        }

        /// <summary>
        /// 尺寸读数（可核对「适配实际尺寸」的结果）：源区域 / 本地尺寸 / 世界尺寸 / 缩放系数。
        /// </summary>
        private static void DrawSizeReadout(EditorApp app, ColliderSourceData? source)
        {
            if (source == null || !source.Ok) return;
            var s = source.RenderedScale;
            bool match = app.ColliderGenOptions.MatchRenderedScale;
            bool identity = MathF.Abs(s.X - 1f) < 0.001f && MathF.Abs(s.Y - 1f) < 0.001f;
            string scaleText = identity
                ? "1×"
                : $"×{s.X:0.##}/×{s.Y:0.##}" + (match ? "（已适配）" : "（未适配）");
            ImGui.TextDisabled($"源区域 {source.Region.Width}×{source.Region.Height}　"
                               + $"本地 {source.BaseDrawnSize.X:0.#}×{source.BaseDrawnSize.Y:0.#}　"
                               + $"世界 {source.DrawnSize.X:0.#}×{source.DrawnSize.Y:0.#}　缩放 {scaleText}");
        }

        private static void DrawPreview(EditorApp app, ColliderSourceData? source, ColliderGenResult? result)
        {
            var avail = ImGui.GetContentRegionAvail();
            // ★ 预览填满剩余空间（减去底部状态/按钮区）—— 窗口拖大 ⇒ 查看器跟着变大（放大预览的主要手段）
            float reserve = ImGui.GetFrameHeightWithSpacing() * 3f + 8f;
            var childSize = new System.Numerics.Vector2(
                Math.Max(PreviewMinWidth, avail.X),
                Math.Max(PreviewMinHeight, avail.Y - reserve));

            ImGui.BeginChild("##collidergen_view", childSize, ImGuiChildFlags.None,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoMove);
            try
            {
                var canvas = CanvasSize(source);
                if (app.ColliderGenFitPending)
                {
                    app.ColliderGenFitPending = false;
                    _oneToOnePending = false;
                    float fit = MathF.Min(childSize.X / MathF.Max(1f, canvas.X),
                                          childSize.Y / MathF.Max(1f, canvas.Y));
                    app.ColliderGenZoom = Math.Clamp(fit * 0.9f, 0.05f, 64f);
                    app.ColliderGenPan = CenterPan(childSize, canvas, app.ColliderGenZoom);
                }
                else if (_oneToOnePending)
                {
                    _oneToOnePending = false;
                    app.ColliderGenPan = CenterPan(childSize, canvas, app.ColliderGenZoom);
                }

                var originN = ImGui.GetCursorScreenPos();
                var origin = new Vector2(originN.X, originN.Y);
                var dl = ImGui.GetWindowDrawList();

                // 灰白棋盘（固定于画布，示意透明区）
                const float cell = 8f;
                const uint c1 = 0xFFC8C8C8u, c2 = 0xFFF2F2F2u;
                for (float y = 0f; y < childSize.Y; y += cell)
                {
                    float h = MathF.Min(cell, childSize.Y - y);
                    for (float x = 0f; x < childSize.X; x += cell)
                    {
                        float w = MathF.Min(cell, childSize.X - x);
                        bool alt = (((int)(x / cell) + (int)(y / cell)) & 1) == 0;
                        dl.AddRectFilled(new System.Numerics.Vector2(originN.X + x, originN.Y + y),
                            new System.Numerics.Vector2(originN.X + x + w, originN.Y + y + h), alt ? c2 : c1);
                    }
                }

                var imgMin = origin + app.ColliderGenPan;
                var imgSize = canvas * app.ColliderGenZoom;
                if (app.ColliderGenTexId != IntPtr.Zero)
                    dl.AddImage(app.ColliderGenTexId, ToNum(imgMin), ToNum(imgMin + imgSize));
                else
                    dl.AddRect(ToNum(imgMin), ToNum(imgMin + imgSize), 0xFF909090u);   // 无纹理：线框占位

                // 交互层（透明按钮捕获平移 / 缩放）
                ImGui.SetCursorScreenPos(originN);
                ImGui.InvisibleButton("##collidergen_hit", childSize);
                bool hovered = ImGui.IsItemHovered();

                var mouseN = ImGui.GetMousePos();
                var mouse = new Vector2(mouseN.X, mouseN.Y);
                var mouseTex = ScreenToTex(mouse, origin, app.ColliderGenPan, app.ColliderGenZoom);

                if (hovered && ImGui.IsMouseDown(ImGuiMouseButton.Middle))
                {
                    var drag = ImGui.GetMouseDragDelta(ImGuiMouseButton.Middle);
                    if (drag.X != 0f || drag.Y != 0f)
                    {
                        app.ColliderGenPan += new Vector2(drag.X, drag.Y);
                        ImGui.ResetMouseDragDelta(ImGuiMouseButton.Middle);
                    }
                }

                if (hovered)
                {
                    float wheel = ImGui.GetIO().MouseWheel;
                    if (wheel != 0f)
                    {
                        int idx = Math.Clamp(TextureViewerPanel.NearestZoomIndex(app.ColliderGenZoom)
                            + (int)Math.Clamp(wheel, -3f, 3f), 0, TextureViewerPanel.ZoomLevels.Length - 1);
                        app.ColliderGenZoom = TextureViewerPanel.ZoomLevels[idx];
                        // 锚定鼠标下的纹理点：pan' = (mouse - origin) - mouseTex * zoom'
                        app.ColliderGenPan = (mouse - origin) - mouseTex * app.ColliderGenZoom;
                    }
                    if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) app.ColliderGenFitPending = true;
                }

                DrawOutlineOverlay(dl, result, origin, app.ColliderGenPan, app.ColliderGenZoom);

                ImGui.SetCursorScreenPos(originN);
                ImGui.TextDisabled($"源 {canvas.X:0}×{canvas.Y:0}　缩放 {app.ColliderGenZoom:0.##}×");
            }
            finally
            {
                ImGui.EndChild();
            }
        }

        private static void DrawOutlineOverlay(ImDrawListPtr dl, ColliderGenResult? result,
            Vector2 origin, Vector2 pan, float zoom)
        {
            var pts = result?.PreviewOutline;
            if (pts == null || pts.Count < 3) return;

            // 淡淡的覆盖色（19% 透明度，实测不会盖住底图）+ "描边两遍"（深色粗线打底、亮色细线）⇒ 任何图上都看得清
            const uint fillColor = 0x3040E0FFu;
            const uint underColor = 0xCC000000u;
            const uint lineColor = 0xFF40E0FFu;
            System.Numerics.Vector2 Map(Vector2 texPt) => ToNum(origin + pan + texPt * zoom);

            if (result!.Kind == ColliderShapeKind.Polygon)
            {
                // 三角扇填充（仓库无 AddConvexPolyFilled 先例 ⇒ 用既有 AddTriangleFilled）
                var center = Vector2.Zero;
                for (int i = 0; i < pts.Count; i++) center += pts[i];
                center /= pts.Count;
                var centerScreen = Map(center);
                for (int i = 0; i < pts.Count; i++)
                    dl.AddTriangleFilled(centerScreen, Map(pts[i]), Map(pts[(i + 1) % pts.Count]), fillColor);
            }
            else
            {
                float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                for (int i = 0; i < pts.Count; i++)
                {
                    var p = pts[i];
                    if (p.X < minX) minX = p.X;
                    if (p.Y < minY) minY = p.Y;
                    if (p.X > maxX) maxX = p.X;
                    if (p.Y > maxY) maxY = p.Y;
                }
                dl.AddRectFilled(Map(new Vector2(minX, minY)), Map(new Vector2(maxX, maxY)), fillColor);
            }

            for (int i = 0; i < pts.Count; i++)
            {
                var a = Map(pts[i]);
                var b = Map(pts[(i + 1) % pts.Count]);
                dl.AddLine(a, b, underColor, 3.5f);
                dl.AddLine(a, b, lineColor, 1.5f);
            }

            if (result.Kind == ColliderShapeKind.Polygon)
            {
                for (int i = 0; i < pts.Count; i++)
                {
                    var s = Map(pts[i]);
                    dl.AddRectFilled(new System.Numerics.Vector2(s.X - 2.5f, s.Y - 2.5f),
                        new System.Numerics.Vector2(s.X + 2.5f, s.Y + 2.5f), 0xFFFFFFFFu);
                    dl.AddRect(new System.Numerics.Vector2(s.X - 3.5f, s.Y - 3.5f),
                        new System.Numerics.Vector2(s.X + 3.5f, s.Y + 3.5f), underColor);
                }
            }
        }

        // ==================== 内部工具 ====================

        private static Vector2 CanvasSize(ColliderSourceData? source)
        {
            if (source == null) return new Vector2(1f, 1f);
            if (source.TexW > 0 && source.TexH > 0) return new Vector2(source.TexW, source.TexH);
            return new Vector2(MathF.Max(1f, source.DrawnSize.X), MathF.Max(1f, source.DrawnSize.Y));
        }

        /// <summary>把画布居中到预览区（纯函数；适应窗口与 1:1 共用）。</summary>
        private static Vector2 CenterPan(System.Numerics.Vector2 childSize, Vector2 canvas, float zoom)
            => new Vector2((childSize.X - canvas.X * zoom) * 0.5f,
                           (childSize.Y - canvas.Y * zoom) * 0.5f);

        private static Vector2 OriginTex(ColliderSourceData src)
            => new Vector2(src.Region.X + src.Region.Width * src.Pivot.X,
                           src.Region.Y + src.Region.Height * src.Pivot.Y);

        private static Vector2 LocalToTex(Vector2 local, Vector2 originTex, Vector2 scale)
            => new Vector2(originTex.X + (scale.X == 0f ? 0f : local.X / scale.X),
                           originTex.Y + (scale.Y == 0f ? 0f : local.Y / scale.Y));

        /// <summary>以中心 + 尺寸构造纹理坐标下的矩形四角（预览用；顺序 = 左上→右上→右下→左下）。</summary>
        private static List<Vector2> BoxCornersTex(ColliderSourceData src, Vector2 centerLocal, Vector2 size)
        {
            var originTex = OriginTex(src);
            var scale = src.TexToDrawnScale;
            var half = size * 0.5f;
            var corners = new[]
            {
                new Vector2(centerLocal.X - half.X, centerLocal.Y - half.Y),
                new Vector2(centerLocal.X + half.X, centerLocal.Y - half.Y),
                new Vector2(centerLocal.X + half.X, centerLocal.Y + half.Y),
                new Vector2(centerLocal.X - half.X, centerLocal.Y + half.Y),
            };
            var result = new List<Vector2>(corners.Length);
            for (int i = 0; i < corners.Length; i++) result.Add(LocalToTex(corners[i], originTex, scale));
            return result;
        }

        /// <summary>按质心方向近似外扩/内缩多边形（<paramref name="padding"/> 为像素；仅用于 Outline 路径）。</summary>
        private static List<Vector2> ExpandFromCentroid(IReadOnlyList<Vector2> pts, float padding)
        {
            var center = Vector2.Zero;
            for (int i = 0; i < pts.Count; i++) center += pts[i];
            center /= pts.Count;

            var result = new List<Vector2>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                var d = pts[i] - center;
                float len = d.Length();
                if (len < 1e-4f) { result.Add(pts[i]); continue; }
                result.Add(center + d * ((len + padding) / len));
            }
            return result;
        }

        private static string AppendNotice(string current, string extra)
        {
            if (string.IsNullOrEmpty(extra)) return current ?? string.Empty;
            return string.IsNullOrEmpty(current) ? extra : current + "；" + extra;
        }

        private static string KindLabel(ColliderShapeKind kind) => kind switch
        {
            ColliderShapeKind.Box => "矩形",
            ColliderShapeKind.Circle => "圆形",
            ColliderShapeKind.Polygon => "多边形",
            _ => "自动",
        };

        private static string SourceLabel(ColliderShapeSource source) => source switch
        {
            ColliderShapeSource.Bounds => "绘制尺寸",
            ColliderShapeSource.TightBounds => "紧致矩形",
            ColliderShapeSource.Outline => "真实轮廓",
            _ => "未知",
        };

        private static System.Numerics.Vector2 ToNum(Vector2 v) => new System.Numerics.Vector2(v.X, v.Y);
    }

    /// <summary>
    /// <b>「生成碰撞体」的编辑器处理器</b>：把 <c>RigidBody2D.GenerateCollider</c> 这个
    /// <see cref="SceneActionKind.OpenDialog"/> 动作接到 <see cref="ColliderGenerateDialog"/>。
    /// </summary>
    public sealed class ColliderGenerateActionHandler : ISceneActionHandler
    {
        /// <inheritdoc />
        public bool CanHandle(SceneActionContext ctx)
            => string.Equals(ctx.Info?.Name, ColliderGenerateDialog.ActionName, StringComparison.Ordinal);

        /// <inheritdoc />
        public bool Invoke(SceneActionContext ctx, out string? error)
        {
            error = null;
            try
            {
                ColliderGenerateDialog.Request(ctx.App, ctx.NodeGuid, ctx.TypeKey);
                return true;
            }
            catch (Exception ex)
            {
                error = $"打开「生成碰撞体」对话框失败：{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }
    }
}
