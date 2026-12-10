using StoneEngine.Core;
using StoneEngine.Rendering.Lighting;
using StoneEngine.Rendering.PostProcessing;
using StoneEngine.Rendering.Presentation;
using System;
using System.Collections.Generic;
using System.Linq;


namespace StoneEngine.Rendering
{
    public enum RendererProcessMode
    {
        Single,
        Batch
    }

    public class RenderLayer : IMarkableInvalidate
    {
        // —— 静态图层注册表：默认层 + 用户自定义层（编辑器下拉/场景 JSON 按名解析共用同一出处）——
        private static readonly Dictionary<string, RenderLayer> _known = new();

        /// <summary>全部已注册图层（默认 6 层 + 自定义层），按 (Order, Name) 排序 —— 编辑器图层下拉数据源。</summary>
        public static IReadOnlyList<RenderLayer> AllLayers =>
            _known.Values.OrderBy(l => l.Order).ThenBy(l => l.Name, StringComparer.Ordinal).ToArray();

        /// <summary>按名称解析已注册图层；未注册返回 null（场景加载时未知名会回退 Default）。</summary>
        public static RenderLayer? ByName(string? name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            return _known.TryGetValue(name, out var layer) ? layer : null;
        }

        /// <summary>
        /// 引擎级自定义图层注册：游戏启动/场景初始化时调用
        /// <c>var ground = RenderLayer.RegisterCustom("Ground", 25);</c>，
        /// 组件 <c>Layer</c> 属性即可赋此实例，编辑器下拉亦会列出。
        /// 同名重复注册幂等：返回先前已注册的实例；若同名但实例不同（Order 冲突），保留先注册者并输出警告。
        /// </summary>
        public static RenderLayer RegisterCustom(string name, int order, RendererProcessMode processMode = RendererProcessMode.Single)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("图层名称不能为空", nameof(name));
            lock (_known)
            {
                if (_known.TryGetValue(name, out var existing))
                {
                    if (existing.Order != order || existing.ProcessMode != processMode)
                        DebugLog.Warn($"[RenderLayer] 图层「{name}」已存在（Order={existing.Order}），忽略重复注册（Order={order}）。");
                    return existing;
                }
                var layer = new RenderLayer(name, order, processMode) { IsCustom = true };
                _known.Add(name, layer);
                return layer;
            }
        }

        /// <summary>
        /// 注销自定义图层（图层管理面板「删除」入口）。仅允许删除用户自定义层：
        /// 内置层返回 false 拒绝；未知名返回 false。
        /// 注意：删除后仍引用该层的组件不受影响（渲染桶按实例引用保留），
        /// 但场景按名保存/加载时会因名称未知而回退 <see cref="Default"/>。
        /// </summary>
        public static bool UnregisterCustom(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            lock (_known)
            {
                if (!_known.TryGetValue(name, out var layer) || !layer.IsCustom) return false;
                _known.Remove(name);
                return true;
            }
        }

        /// <summary>内部注册（静态 6 层与 RenderLayerCollection 同步共用）；重名时保留先注册者。</summary>
        internal static void Register(RenderLayer layer)
        {
            if (layer == null || string.IsNullOrEmpty(layer.Name)) return;
            lock (_known)
            {
                _known.TryAdd(layer.Name, layer);
            }
        }

        HashSet<Type> _allowedTypes = new HashSet<Type>();
        HashSet<Type> _excludedTypes = new HashSet<Type>();
        HashSet<Type> _allowedTypesCache = new HashSet<Type>();
        HashSet<Type> _excludedTypesCache = new HashSet<Type>();

        private static readonly RenderLayer _background = new RenderLayer("Background", 0, RendererProcessMode.Batch);
        private static readonly RenderLayer _default = new RenderLayer("Default", 50, RendererProcessMode.Batch);
        private static readonly RenderLayer _foreground = new RenderLayer("Foreground", 100, RendererProcessMode.Batch);
        private static readonly RenderLayer _lighting = new RenderLayer("Lighting", 200, RendererProcessMode.Batch) 
        { 
            NeedsInput = true 
        };
        // CPU DrawCall 优化：UI 层原本走 Single（每个控件/每个文本/每个精灵都会触发一次
        // SpriteBatch.Begin/End + SetRenderTarget + 全屏 blit），100 Dummy × 每棵 3 个可渲染
        // （身体 / HP 条 / HP 文本）就立刻 × 6 倍 draw call。改成 Batch 后，共享相同渲染器
        // 与渲染状态的项自动复用同一次 Begin/End 内的 SpriteBatch 内部合批。
        // 注意：UI 层 ApplyCameraTransform=false / OutputToTexture=false，直接叠到屏幕，
        // 不参与 ping-pong，因此 Batch 合批对 CPU 提交的节省会完全落到驱动层。
        private static readonly RenderLayer _ui = new RenderLayer("UI", 300, RendererProcessMode.Batch)
        {
            OutputToTexture = false,
            ApplyCameraTransform = false
        };
        // 后处理层：插在 Lighting(200) 与 UI(300) 之间，天然吃到"已打光场景 RT"，
        // 且 UI(OutputToTexture=false) 在其后 blit 到屏幕 → UI 完全不受后处理影响。
        // ApplyCameraTransform=false：全屏后处理不走相机矩阵（屏幕空间 Pass）。
        private static readonly RenderLayer _postProcessing = new RenderLayer("PostProcessing", 250, RendererProcessMode.Batch)
        {
            OutputToTexture = true,
            ApplyCameraTransform = false
        };

        public static RenderLayer Background { get { return _background; } }

        public static RenderLayer Default { get { return _default; } }

        public static RenderLayer Foreground { get { return _foreground; } }

        public static RenderLayer Lighting { get { return _lighting; } }

        public static RenderLayer PostProcessing { get { return _postProcessing; } }

        public static RenderLayer UI { get { return _ui; } }

        // 输出变换层（Order=260）：HDR 场景链的终点 —— tonemap + sRGB 编码，把 HalfVector4 压回 LDR。
        // 插在 PostProcessing(250) 与 UI(300) 之间，UI 拿到的即是已编码的 LDR 画面。
        // 仅在 RenderingSettings.IsHdrScene=true 时注册；Legacy 路径不存在这一层。
        // ApplyCameraTransform=false：全屏屏幕空间 Pass，不走相机矩阵。
        private static readonly RenderLayer _outputTransform = new RenderLayer("OutputTransform", 260, RendererProcessMode.Batch)
        {
            OutputToTexture = true,
            ApplyCameraTransform = false
        };
        public static RenderLayer OutputTransform { get { return _outputTransform; } }

        public string Name { get; }

        /// <summary>
        /// 绘制顺序（越小越先画）。引擎内置层保持默认；自定义层可在图层管理面板调整，
        /// 改变后需触发 RenderManager 重收集（面板会代为 Invalidate）。
        /// </summary>
        public int Order { get; set; }

        /// <summary>是否为用户自定义图层（内置 6 层为 false；自定义层可被 UnregisterCustom 删除）。</summary>
        public bool IsCustom { get; internal set; }

        /// <summary>
        /// 图层可见性（默认 true）：false 时该层全部可渲染项不会被收集绘制。
        /// 编辑器图层管理面板按层切换（本进程会话内的视图开关，不持久化）；
        /// 运行时亦可为游戏逻辑所用。
        /// </summary>
        public bool Visible { get; set; } = true;

        public bool NeedsInput { get; set; }

        /// <summary>
        /// 渲染处理模式：<see cref="RendererProcessMode.Single"/> = 逐对象渲染（各对象 ping-pong 到中间 RT）；
        /// <see cref="RendererProcessMode.Batch"/> = 按渲染器分组批渲染。
        /// <b>运行期可改</b>——<c>RenderManager</c> 每帧读取该值决定路径，改后立即生效、无需重建。
        /// </summary>
        public RendererProcessMode ProcessMode { get; set; }

        /// <summary>
        /// 该图层是否应该渲染到中间纹理（默认值为true，以供后续图层使用）
        /// </summary>
        public bool OutputToTexture { get; set; } = true; // 默认输出到纹理，保证灵活性

        /// <summary>
        /// 该图层的元素是否应用相机的视图矩阵（默认值为true）
        /// </summary>
        public bool ApplyCameraTransform { get; set; } = true;

        public IReadOnlySet<Type> AllowedTypes { get { return _allowedTypesCache; } }

        public IReadOnlySet<Type> ExcludedTypes { get { return _excludedTypesCache; } }

        /// <summary>内置图层默认值快照（<b>按值拷贝</b>：内置层是单例，存引用会被后续修改污染）。</summary>
        private readonly record struct BuiltinState(int Order, bool Visible, bool NeedsInput,
            RendererProcessMode ProcessMode, bool OutputToTexture, bool ApplyCameraTransform,
            Type[] AllowedTypes, Type[] ExcludedTypes);   // ★ 数组为采集时的副本（值语义快照）

        /// <summary>内置层默认值表（键 = 层名）。</summary>
        private static readonly Dictionary<string, BuiltinState> _builtinDefaults = new(StringComparer.Ordinal);

        static RenderLayer()
        {
            // 注册默认图层（静态字段按声明序先于静态构造初始化）
            Register(_background);
            Register(_default);
            Register(_foreground);
            Register(_lighting);
            Register(_postProcessing);
            Register(_outputTransform);
            Register(_ui);
            Lighting.AddAllowedType<ILight2D>();
            PostProcessing.AddAllowedType<PostProcessingPass>();
            OutputTransform.AddAllowedType<OutputTransformPass>();

            // ★ 采集内置层默认值快照（必须在全部属性初始化完成之后）——
            //   供面板「恢复默认」把误改的内置层一键重置为出厂状态。
            foreach (var layer in new[] { _background, _default, _foreground, _lighting, _ui, _postProcessing, _outputTransform })
            {
                _builtinDefaults[layer.Name] = new BuiltinState(
                    layer.Order, layer.Visible, layer.NeedsInput,
                    layer.ProcessMode, layer.OutputToTexture, layer.ApplyCameraTransform,
                    layer._allowedTypes.ToArray(), layer._excludedTypes.ToArray());
            }
        }

        /// <summary>该层是否为内置层（= 存在默认值快照 ⇒ 支持「恢复默认」）。</summary>
        public bool HasDefaults => _builtinDefaults.ContainsKey(Name);

        /// <summary>
        /// <b>恢复该内置层的全部属性为默认值</b>（对非内置层无操作）。
        /// Order / Visible 变更会影响渲染收集，故内部调用 <see cref="Invalidate"/>。
        /// </summary>
        public void RestoreDefaults()
        {
            if (!_builtinDefaults.TryGetValue(Name, out var d)) return;
            Order = d.Order;
            Visible = d.Visible;
            NeedsInput = d.NeedsInput;
            ProcessMode = d.ProcessMode;
            OutputToTexture = d.OutputToTexture;
            ApplyCameraTransform = d.ApplyCameraTransform;
            // ★ 类型过滤集合也恢复（出厂白名单：Lighting=ILight2D、PostProcessing=PostProcessingPass）
            _allowedTypes.Clear();
            foreach (var t in d.AllowedTypes) _allowedTypes.Add(t);
            _excludedTypes.Clear();
            foreach (var t in d.ExcludedTypes) _excludedTypes.Add(t);
            Invalidate();
        }

        /// <summary>恢复全部内置图层的默认值（面板「全部恢复默认」）。</summary>
        public static void RestoreAllBuiltInDefaults()
        {
            foreach (var name in _builtinDefaults.Keys.ToArray())
                ByName(name)?.RestoreDefaults();
        }

        public RenderLayer(string name, int order)
        {            
            Name = name;
            Order = order;
            ProcessMode = RendererProcessMode.Single;
        }

        public RenderLayer(string name, int order, RendererProcessMode processMode)
        {
            Name = name;
            Order = order;
            ProcessMode = processMode;
        }

        /// <summary>
        /// <b>该组件类型可被指派的图层集合</b>（图层类型过滤在<b>编辑流程</b>中的落点）：
        /// 能接受该类型的图层 ∪ 当前层（**保底**——当前层可能正被过滤，保留它才能让用户看到现状成因）。
        /// </summary>
        /// <param name="componentType">组件类型；传 null（类型解析失败）⇒ 不过滤，返回全部图层。</param>
        /// <param name="current">当前图层（可为 null）。</param>
        public static IReadOnlyList<RenderLayer> SelectableLayersFor(Type? componentType, RenderLayer? current)
        {
            var result = AllLayers
                .Where(l => componentType == null || l.CanAcceptType(componentType))
                .ToList();
            if (current != null && !result.Any(l => l.Name == current.Name))
                result.Add(current);
            return result;
        }

        /// <summary>该类型是否可被渲染收集（<see cref="IRenderable{IRenderer}"/> 可赋值）。</summary>
        public static bool IsRenderableType(Type? type)
            => type != null && typeof(IRenderable<IRenderer>).IsAssignableFrom(type);

        /// <summary>
        /// <b>加入白名单</b>；★★ 同时从<b>排除列表</b>移出——两列表<b>互斥</b>（同一类型不会同时存在）。
        /// 非可渲染类型被忽略。过滤在渲染收集期生效（内部 <see cref="Invalidate"/>）。
        /// </summary>
        public void AddAllowedType(Type type)
        {
            if (!IsRenderableType(type)) return;
            _allowedTypes.Add(type);
            _excludedTypes.Remove(type);   // ★ 互斥：白名单优先，自动清理排除项
            Invalidate();
        }

        /// <summary>移出白名单（<b>不</b>自动加入排除列表——"取消勾选"≠"禁止"）。</summary>
        public void RemoveAllowedType(Type type)
        {
            if (type == null) return;
            if (_allowedTypes.Remove(type)) Invalidate();
        }

        /// <summary>
        /// <b>加入排除列表</b>；★ 同时从<b>白名单</b>移出（互斥）。非可渲染类型被忽略。
        /// </summary>
        public void AddExcludedType(Type type)
        {
            if (!IsRenderableType(type)) return;
            _excludedTypes.Add(type);
            _allowedTypes.Remove(type);    // ★ 互斥
            Invalidate();
        }

        /// <summary>移出排除列表。</summary>
        public void RemoveExcludedType(Type type)
        {
            if (type == null) return;
            if (_excludedTypes.Remove(type)) Invalidate();
        }

        /// <summary>清空白名单（⇒ 该层不再按类型限制，接收全部）。</summary>
        public void ClearAllowedTypes()
        {
            if (_allowedTypes.Count == 0) return;
            _allowedTypes.Clear();
            Invalidate();
        }

        /// <summary>清空排除列表。</summary>
        public void ClearExcludedTypes()
        {
            if (_excludedTypes.Count == 0) return;
            _excludedTypes.Clear();
            Invalidate();
        }

        // —— 泛型便捷入口（转发到非泛型版本，保证互斥逻辑单一来源）——
        public void AddAllowedType<T>() where T : IRenderable<IRenderer> => AddAllowedType(typeof(T));

        public void AddExcludedType<T>() where T : IRenderable<IRenderer> => AddExcludedType(typeof(T));

        public void RemoveAllowedType<T>() where T : IRenderable<IRenderer> => RemoveAllowedType(typeof(T));

        public void RemoveExcludedType<T>() where T : IRenderable<IRenderer> => RemoveExcludedType(typeof(T));

        /// <summary>
        /// <b>按类型判定</b>该层是否接受（<see cref="CanAccept"/> 的 Type 版）——
        /// 供检查器图层下拉过滤、层级置灰、新建校验等编辑期场景复用（判定核心只保留一份）。
        /// 语义：排除列表命中 ⇒ false；白名单非空且未命中 ⇒ false；否则 true（<b>白名单为空 = 不限制</b>）。
        /// </summary>
        public bool CanAcceptType(Type? type)
        {
            if (type == null) return false;
            if (_excludedTypesCache.Any(t => t.IsAssignableFrom(type))) return false;
            if (_allowedTypesCache.Count > 0 && !_allowedTypesCache.Any(t => t.IsAssignableFrom(type)))
                return false;
            return true;
        }

        public bool CanAccept(IRenderable<IRenderer> renderable)
        {
            Type type = renderable.GetType();

            // 排除列表：精确匹配或派生类
            if (_excludedTypesCache.Any(t => t.IsAssignableFrom(type)))
            {
                return false;
            }

            // 允许列表：如果为空则全部允许，否则需要类型匹配（精确或派生/实现）
            if (_allowedTypesCache.Count > 0 && !_allowedTypesCache.Any(t => t.IsAssignableFrom(type))) 
            { 
                return false;
            }

            return true;
        }

        public void Invalidate()
        {
            _allowedTypesCache = _allowedTypes.ToHashSet();
            _excludedTypesCache = _excludedTypes.ToHashSet();
        }
    }
}
