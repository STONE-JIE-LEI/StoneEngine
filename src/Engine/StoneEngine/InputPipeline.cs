using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine
{
    /// <summary>
    /// 输入管线系统级组件（GameComponent）。
    ///
    /// 每帧 Update：
    /// 1. 从引擎 InputSystem 设备采样 → 构建 InputSnapshot
    /// 2. 创建空 ConsumedInput 追踪器
    /// 3. 按 Priority 升序（高优先级先）遍历所有 Enabled 层，调用 ProcessInput(snapshot, consumed)
    ///
    /// 层在 ProcessInput 中自行决定消费哪些输入（标记到 consumed），
    /// 下层通过 InputLayer 的过滤版查询方法自动跳过已消费的输入。
    ///
    /// UpdateOrder 设为 -1，确保在 SceneManager（默认 0）之前执行：
    /// 设备采样 → 管线分发 → 场景组件更新（使用过滤后输入）。
    ///
    /// 默认注册层：
    ///   - DebugConsole（Priority 100，引擎内置）
    ///   - GamePlayer   （Priority 300，引擎内置）
    ///   - UI           （Priority 200，由 StoneEngine.GUI 模块的 UIDesktop 组件在首次初始化时懒注册）
    ///
    /// 不提供任何输入层的属性式快捷访问。
    /// 取得特定层：使用 <c>GetLayer&lt;T&gt;()</c>（通用万能）或索引器 <c>this["层名"]</c>。
    /// 输入查询方法全部要求显式传 layerName 参数；不默认任何层。
    /// 具体便捷方法留给 Scene 基类提供。
    /// </summary>
    public class InputPipeline : GameComponent, IInputPipeline
    {
        private readonly List<IInputLayer> _layers = new();
        private readonly Dictionary<string, IInputLayer> _layerMap = new();
        // 2026-12-22：层别名表（alias → 规范层名）。允许按类型名/自定义字符串查找同一层。
        private readonly Dictionary<string, string> _layerAliases = new(StringComparer.Ordinal);

        private ConsumedInput _currentConsumed = new();
        private InputSnapshot _currentSnapshot;

        /// <summary>本帧消费追踪器（各层 ProcessInput 后可见最终消费状态）。</summary>
        public IConsumedInput CurrentConsumed => _currentConsumed;

        /// <summary>��帧输入快照（设备原始状态，供调试/外部读取）。</summary>
        public InputSnapshot CurrentSnapshot => _currentSnapshot;

        /// <summary>
        /// 快照变换器（测试/Player 脚本化输入）：每帧设备采样后调用，返回替换后的快照；
        /// null = 不干预。<b>只在宿主显式设置时生效</b>（Player --input-script / 自检）。
        /// </summary>
        public static Func<InputSnapshot, InputSnapshot>? SnapshotTransformer { get; set; }

        /// <summary>构造管线并注册引擎内置层（DebugConsole=100 / GamePlayer=300）。</summary>
        /// <param name="game">宿主游戏。</param>
        public InputPipeline(EngineGame game) : base(game)
        {
            UpdateOrder = -1; // 先于 SceneManager 执行
            // —— 默认仅注册引擎内置两层：DebugConsole / GamePlayer ——
            // UI 层（Name = "UI", Priority = 200）由 StoneEngine.GUI 模块的
            // UIDesktop 组件在首次初始化时通过 GetLayer<T> / 索引器检测不存在再懒注册。
            RegisterLayer(new DebugConsoleInputLayer());
            RegisterLayer(new GamePlayerInputLayer());
        }

        /// <summary>已注册的层别名列表（alias → 规范层名；含按类型名自动登记的别名）。</summary>
        public IReadOnlyDictionary<string, string> LayerAliases => _layerAliases;

        /// <summary>按名称或别名取输入层；未注册返回 null。</summary>
        /// <param name="name">层规范名（"DebugConsole"/"UI"/"GamePlayer"）或已注册的别名（如 "GamePlayerInputLayer"）。</param>
        /// <returns>匹配层或 null。</returns>
        public IInputLayer this[string name]
        {
            get
            {
                if (string.IsNullOrEmpty(name)) return null;
                if (_layerMap.TryGetValue(name, out var layer)) return layer;
                if (_layerAliases.TryGetValue(name, out string? canonical) && _layerMap.TryGetValue(canonical, out layer)) return layer;
                return null;
            }
        }

        /// <summary>注册输入层（同名重复注册抛 <see cref="ArgumentException"/>），并按优先级排序。</summary>
        /// <param name="layer">层。</param>
        public void RegisterLayer(IInputLayer layer)
        {
            if (layer == null) throw new ArgumentNullException(nameof(layer));
            if (_layerMap.ContainsKey(layer.Name))
                throw new ArgumentException($"InputLayer '{layer.Name}' already registered.", nameof(layer));

            _layers.Add(layer);
            _layerMap[layer.Name] = layer;
            // 自动登记类型名别名：new GamePlayerInputLayer()（Name="GamePlayer"）也可用 "GamePlayerInputLayer" 查到；
            // 若与已有层名/别名冲突则跳过（规范层名优先），开发者仍可用 RegisterLayerAlias 显式登记自定义别名。
            string typeAlias = layer.GetType().Name;
            if (!string.Equals(typeAlias, layer.Name, StringComparison.Ordinal) && !_layerMap.ContainsKey(typeAlias) && !_layerAliases.ContainsKey(typeAlias))
                _layerAliases[typeAlias] = layer.Name;
            _layers.Sort((a, b) => a.Priority.CompareTo(b.Priority));
        }

        /// <summary>
        /// 为已注册输入层登记自定义字符串别名（如 RegisterLayerAlias("GamePlayerInputLayer", "GamePlayer")）。
        /// 别名在整个输入查询 API（索引器、GetLayer(string)、GetKeyDown(key, layerName) 等）中等价于规范层名。
        /// </summary>
        /// <param name="alias">别名（不得为空，不得与规范层名冲突）。</param>
        /// <param name="layerName">目标层的规范 Name。</param>
        /// <returns>新增成功返回 true；该别名已指向同一层时幂等返回 false。</returns>
        public bool RegisterLayerAlias(string alias, string layerName)
        {
            if (string.IsNullOrWhiteSpace(alias)) throw new ArgumentException("输入层别名不能为空。", nameof(alias));
            if (string.IsNullOrWhiteSpace(layerName)) throw new ArgumentException("目标输入层名不能为空。", nameof(layerName));
            if (!_layerMap.ContainsKey(layerName)) throw new ArgumentException($"目标输入层 '{layerName}' 尚未注册。", nameof(layerName));
            if (_layerMap.ContainsKey(alias)) throw new ArgumentException($"别名 '{alias}' 与已有输入层规范名冲突。", nameof(alias));
            if (_layerAliases.TryGetValue(alias, out string? existing))
            {
                if (string.Equals(existing, layerName, StringComparison.Ordinal)) return false;
                throw new ArgumentException($"别名 '{alias}' 已指向输入层 '{existing}'。", nameof(alias));
            }
            if (string.Equals(alias, layerName, StringComparison.Ordinal)) return false;
            _layerAliases[alias] = layerName;
            return true;
        }

        /// <summary>移除自定义/自动登记的层别名；不存在返回 false。</summary>
        public bool UnregisterLayerAlias(string alias)
        {
            return !string.IsNullOrEmpty(alias) && _layerAliases.Remove(alias);
        }

        /// <summary>按名称注销输入层。</summary>
        /// <param name="name">层名称。</param>
        /// <returns>注销成功返回 true。</returns>
        public bool UnregisterLayer(string name)
        {
            if (!_layerMap.TryGetValue(name, out var layer)) return false;
            _layers.Remove(layer);
            _layerMap.Remove(name);
            // 清理指向该层的所有别名，避免留下失效映射。
            var stale = new List<string>();
            foreach (var kv in _layerAliases) if (string.Equals(kv.Value, name, StringComparison.Ordinal)) stale.Add(kv.Key);
            foreach (string alias in stale) _layerAliases.Remove(alias);
            return true;
        }

        /// <summary>按类型获取输入层（首个匹配）。</summary>
        /// <typeparam name="T">层类型。</typeparam>
        /// <returns>匹配层或 null。</returns>
        public T GetLayer<T>() where T : class, IInputLayer
        {
            return _layers.OfType<T>().FirstOrDefault();
        }

        /// <summary>按名称获取输入层（空名返回 null）。</summary>
        /// <param name="layerName">层名称。</param>
        /// <returns>匹配层或 null。</returns>
        public IInputLayer GetLayer(string layerName) => string.IsNullOrEmpty(layerName) ? null : this[layerName];

        /// <summary>调试控制台输入层是否启用（层未注册时视为启用）。</summary>
        [SceneProperty(Category = "Input", Label = "调试控制台输入", Order = 0)]
        public bool DebugConsoleInputEnabled
        {
            get => GetLayer("DebugConsole")?.Enabled ?? true;
            set { var layer = GetLayer("DebugConsole"); if (layer != null) layer.Enabled = value; }
        }

        /// <summary>UI 输入层是否启用（层未注册时视为启用）。</summary>
        [SceneProperty(Category = "Input", Label = "UI 输入", Order = 1)]
        public bool UiInputEnabled
        {
            get => GetLayer("UI")?.Enabled ?? true;
            set { var layer = GetLayer("UI"); if (layer != null) layer.Enabled = value; }
        }

        /// <summary>游戏玩家输入层是否启用（层未注册时视为启用）。</summary>
        [SceneProperty(Category = "Input", Label = "游戏输入", Order = 2)]
        public bool GamePlayerInputEnabled
        {
            get => GetLayer("GamePlayer")?.Enabled ?? true;
            set { var layer = GetLayer("GamePlayer"); if (layer != null) layer.Enabled = value; }
        }

        // ————————————————————————————————————————————————————————————————
        //  输入查询方法：必须显式提供 layerName（不默认任何层）。
        //  查询不到对应层 / 层不是 InputLayer → 返回 false / Zero / 0f（保持类型安全默认值）。
        //  各层 Name 约定（会在输入系统文档中详述）：
        //    "DebugConsole"  调试控制台（Priority 100，最先消费）
        //    "UI"            UI 输入层（Priority 200，GUI 模块懒注册）
        //    "GamePlayer"    游戏玩家层（Priority 300，最后消费）
        // ————————————————————————————————————————————————————————————————

        private InputLayer GetQueryLayerOrThrow(string layerName)
        {
            if (string.IsNullOrWhiteSpace(layerName))
                throw new ArgumentException("layerName 不能为空；请显式指定要查询的输入层名称（例如 \"UI\"、\"GamePlayer\"、\"DebugConsole\"）。", nameof(layerName));
            return this[layerName] as InputLayer;
        }

        /// <summary>在指定层查询某键是否刚按下（过滤掉此前被更高优先级层消费的输入）。</summary>
        public bool GetKeyDown(Keys key, string layerName)
            => GetQueryLayerOrThrow(layerName)?.GetKeyDown(key) ?? false;

        /// <summary>在指定层查询某键是否持续按住。</summary>
        public bool GetKey(Keys key, string layerName)
            => GetQueryLayerOrThrow(layerName)?.GetKey(key) ?? false;

        /// <summary>在指定层查询某键是否刚松开。</summary>
        public bool GetKeyUp(Keys key, string layerName)
            => GetQueryLayerOrThrow(layerName)?.GetKeyUp(key) ?? false;

        /// <summary>在指定层查询鼠标按钮是否刚按下。</summary>
        public bool GetMouseButtonDown(MouseButton button, string layerName)
            => GetQueryLayerOrThrow(layerName)?.GetMouseButtonDown(button) ?? false;

        /// <summary>在指定层查询鼠标按钮是否持续按住。</summary>
        public bool GetMouseButton(MouseButton button, string layerName)
            => GetQueryLayerOrThrow(layerName)?.GetMouseButton(button) ?? false;

        /// <summary>在指定层查询鼠标按钮是否刚松开。</summary>
        public bool GetMouseButtonUp(MouseButton button, string layerName)
            => GetQueryLayerOrThrow(layerName)?.GetMouseButtonUp(button) ?? false;

        /// <summary>指定层视角下的当前鼠标位置。</summary>
        public Point MousePosition(string layerName)
            => GetQueryLayerOrThrow(layerName)?.MousePosition ?? Point.Zero;

        /// <summary>指定层视角下的鼠标位移增量（AllMouse 被更高层消费则为 Zero）。</summary>
        public Point MouseDelta(string layerName)
            => GetQueryLayerOrThrow(layerName)?.MouseDelta ?? Point.Zero;

        /// <summary>指定层视角下的滚轮增量。</summary>
        public int ScrollWheelDelta(string layerName)
            => GetQueryLayerOrThrow(layerName)?.ScrollWheelDelta ?? 0;

        /// <summary>指定层的 Axis 查询。</summary>
        public float GetAxis(string actionName, string layerName)
            => GetQueryLayerOrThrow(layerName)?.GetAxis(actionName) ?? 0f;

        /// <summary>指定层的 ButtonDown 查询。</summary>
        public bool GetButtonDown(string actionName, string layerName)
            => GetQueryLayerOrThrow(layerName)?.GetButtonDown(actionName) ?? false;

        /// <summary>指定层的 Button（持续按住）查询。</summary>
        public bool GetButton(string actionName, string layerName)
            => GetQueryLayerOrThrow(layerName)?.GetButton(actionName) ?? false;

        /// <summary>指定层的 ButtonUp 查询。</summary>
        public bool GetButtonUp(string actionName, string layerName)
            => GetQueryLayerOrThrow(layerName)?.GetButtonUp(actionName) ?? false;

        private InputLayer ResolveLayer<TLayer>() where TLayer : class, IInputLayer
            => GetLayer<TLayer>() as InputLayer;

        // —— 泛型版本（已知输入层类名时最"安全"，还不会写错层名字符串） ——

        /// <summary>在指定泛型层查询某键是否刚按下（过滤已消费输入）。</summary>
        public bool GetKeyDown<TLayer>(Keys key) where TLayer : class, IInputLayer => ResolveLayer<TLayer>()?.GetKeyDown(key) ?? false;

        /// <summary>在指定泛型层查询某键是否持续按住。</summary>
        public bool GetKey<TLayer>(Keys key) where TLayer : class, IInputLayer => ResolveLayer<TLayer>()?.GetKey(key) ?? false;

        /// <summary>在指定泛型层查询某键是否刚松开。</summary>
        public bool GetKeyUp<TLayer>(Keys key) where TLayer : class, IInputLayer => ResolveLayer<TLayer>()?.GetKeyUp(key) ?? false;

        /// <summary>在指定泛型层查询鼠标按钮是否刚按下。</summary>
        public bool GetMouseButtonDown<TLayer>(MouseButton button) where TLayer : class, IInputLayer => ResolveLayer<TLayer>()?.GetMouseButtonDown(button) ?? false;

        /// <summary>在指定泛型层查询鼠标按钮是否持续按住。</summary>
        public bool GetMouseButton<TLayer>(MouseButton button) where TLayer : class, IInputLayer => ResolveLayer<TLayer>()?.GetMouseButton(button) ?? false;

        /// <summary>在指定泛型层查询鼠标按钮是否刚松开。</summary>
        public bool GetMouseButtonUp<TLayer>(MouseButton button) where TLayer : class, IInputLayer => ResolveLayer<TLayer>()?.GetMouseButtonUp(button) ?? false;

        /// <summary>指定泛型层视角下的当前鼠标位置。</summary>
        public Point MousePosition<TLayer>() where TLayer : class, IInputLayer => ResolveLayer<TLayer>()?.MousePosition ?? Point.Zero;

        /// <summary>指定泛型层视角下的鼠标位移增量。</summary>
        public Point MouseDelta<TLayer>() where TLayer : class, IInputLayer => ResolveLayer<TLayer>()?.MouseDelta ?? Point.Zero;

        /// <summary>指定泛型层视角下的滚轮增量。</summary>
        public int ScrollWheelDelta<TLayer>() where TLayer : class, IInputLayer => ResolveLayer<TLayer>()?.ScrollWheelDelta ?? 0;

        /// <summary>在指定泛型层查询动作轴值。</summary>
        public float GetAxis<TLayer>(string actionName) where TLayer : class, IInputLayer => ResolveLayer<TLayer>()?.GetAxis(actionName) ?? 0f;

        /// <summary>在指定泛型层查询动作是否刚按下。</summary>
        public bool GetButtonDown<TLayer>(string actionName) where TLayer : class, IInputLayer => ResolveLayer<TLayer>()?.GetButtonDown(actionName) ?? false;

        /// <summary>在指定泛型层查询动作是否持续按住。</summary>
        public bool GetButton<TLayer>(string actionName) where TLayer : class, IInputLayer => ResolveLayer<TLayer>()?.GetButton(actionName) ?? false;

        /// <summary>在指定泛型层查询动作是否刚松开。</summary>
        public bool GetButtonUp<TLayer>(string actionName) where TLayer : class, IInputLayer => ResolveLayer<TLayer>()?.GetButtonUp(actionName) ?? false;

        public override void Update(GameTime gameTime)
        {
            // 1. 从 InputSystem 设备采样
            var inputSystem = Input.GetInput<InputSystem>();
            if (inputSystem == null) return;

            var keyboard = inputSystem.GetDevice<KeyboardDevice>();
            var mouse = inputSystem.GetDevice<MouseDevice>();

            _currentSnapshot = new InputSnapshot(
                keyboard?.CurrentState ?? default,
                keyboard?.PreviousState ?? default,
                mouse?.CurrentState ?? default,
                mouse?.PreviousState ?? default,
                mouse?.Position ?? Point.Zero,
                mouse?.Delta ?? Point.Zero,
                mouse != null
                    ? mouse.CurrentState.ScrollWheelValue - mouse.PreviousState.ScrollWheelValue
                    : 0
            );

            // 1.5 测试/玩家脚本化输入：在设备采样后、分发前替换快照（null = 不干预）。
            //     Player --input-script 用它把鼠标移动/按下/抬起注入真实管线，验证 UI 点击链路。
            if (SnapshotTransformer != null) _currentSnapshot = SnapshotTransformer(_currentSnapshot);

            // 2. 重置消费追踪器
            _currentConsumed = new ConsumedInput();

            // 3. 按优先级分发（低数字 = 高优先级 = 先处理）
            foreach (var layer in _layers)
            {
                if (!layer.Enabled) continue;
                if (layer is InputLayer baseLayer)
                    baseLayer.SetContext(_currentSnapshot, _currentConsumed, gameTime);
                layer.ProcessInput(_currentSnapshot, _currentConsumed);
            }
        }
    }
}
