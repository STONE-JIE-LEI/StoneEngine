using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;

namespace StoneEngine.SceneAssets
{
    /// <summary>场景构建结果：告警列表（缺失资源/未知组件/未知属性等，不抛异常）。</summary>
    public sealed class SceneBuildResult
    {
        /// <summary>构建产生的告警（用户可见）。</summary>
        public List<string> Warnings { get; } = new();

        /// <summary>本次构建创建的根节点（按文档顺序）。</summary>
        public List<Node> CreatedRoots { get; } = new();
    }

    /// <summary>
    /// SceneBuilder：把 <see cref="SceneDocument"/> 应用到目标 <see cref="Scene"/>（文档 → Node 树）。
    /// 复用语义：节点已有同类型组件（如 Transform）则直接覆盖属性，不重复添加（UniqueComponent 安全）；
    /// 未知组件/未知属性记告警但继续，保证「部分无效文件也可打开并修复」。
    /// </summary>
    public sealed class SceneBuilder
    {
        /// <summary>子场景主相机的中性化 Tag：既不参与 "MainCamera" 选举，也不为 null（避免读 Tag 处 NRE）。</summary>
        public const string SubSceneCameraTag = "SubSceneCamera";

        private readonly SceneComponentRegistry _registry;
        private readonly bool _declaresMainCamera;

        /// <summary>文档声明的"活动相机节点名"（<see cref="SceneDocument.ActiveCamera"/>，可为空）。</summary>
        private readonly string? _activeCameraNodeName;

        /// <summary>
        /// 节点构建完成后的可选扩展挂接点（每构建完一个节点触发一次，含子节点递归构建）。
        /// <para>
        /// ★ task-7：SceneAssets 不再引用可选模块；需要按节点挂接运行时行为的模块（例如 Triggers 的
        /// <c>TriggerCallbackBinding.Attach</c>）在自己的程序集初始化器里订阅本事件。无订阅者时零开销，
        /// 且对直接调用 <see cref="BuildNode"/> 的宿主/自检保持与旧实现一致的挂接时机。
        /// </para>
        /// </summary>
        public static event Action<Node>? NodeBuilt;

        /// <summary>构造构建器。</summary>
        /// <param name="registry">组件工厂注册表（可用 <see cref="SceneComponentRegistry.Default"/>）。</param>
        /// <param name="declaresMainCamera">
        /// 本场景的主相机是否参与主相机选举，默认 <see langword="true"/>（保持既有行为）。
        /// <para>
        /// 组合场景中<b>只有根场景</b>应传 <see langword="true"/>；子场景传 <see langword="false"/>，
        /// 其主相机会被标为 <c>"SubSceneCamera"</c> 且优先级归零，
        /// 从而不参与 <c>SceneManager.FindHighestPriorityMainCamera</c> 的选举 ——
        /// 否则多个优先级 999 的相机竞争，结果会取决于节点遍历顺序。
        /// </para>
        /// </param>
        /// <param name="activeCameraNodeName">
        /// 文档声明的活动相机节点名（<see cref="SceneDocument.ActiveCamera"/>）：该节点的相机会被标为主相机。
        /// 与"节点名 MainCameraNode"和"组件属性 主相机"三者等价，任一命中即可。
        /// </param>
        public SceneBuilder(SceneComponentRegistry registry, bool declaresMainCamera = true,
            string? activeCameraNodeName = null)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _declaresMainCamera = declaresMainCamera;
            _activeCameraNodeName = activeCameraNodeName;
        }

        /// <summary>把文档应用到场景：清屏色/名称/根节点树；返回结果（含告警）。</summary>
        public SceneBuildResult Apply(Scene scene, SceneDocument document)
        {
            var result = new SceneBuildResult();
            scene.Name = document.Name;
            if (!string.IsNullOrEmpty(document.ClearColor))
            {
                try { scene.ScreenClearColor = SceneAssetSerializer.ValueToClr(JsonElement(document.ClearColor), typeof(Color)) as Color?; }
                catch { }
            }

            foreach (var nodeData in document.Root.Children)
            {
                var node = BuildNode(nodeData, result.Warnings);
                scene.Nodes.Root.AddChild(node);
                result.CreatedRoots.Add(node);
            }
            return result;
        }

        /// <summary>
        /// 按 <see cref="SceneNodeData.NodeType"/> 创建节点实例（空 = 普通 <see cref="Node"/>）。
        /// <para>
        /// ★ 用 <c>Activator.CreateInstance(type, guid)</c> —— 与存档系统的"稳定身份重建"同一套约定
        /// （派生节点如 <c>TileMap</c> 都提供 <c>(Guid)</c> 构造）。类型未知 / 创建失败时
        /// <b>回退普通 Node 并记警告</b>，而不是让整棵场景装载失败。
        /// </para>
        /// </summary>
        private Node CreateNodeFor(SceneNodeData data, List<string> warnings)
        {
            if (string.IsNullOrWhiteSpace(data.NodeType)) return new Node(data.Guid);

            var type = ResolveNodeType(data.NodeType!);
            if (type == null)
            {
                warnings.Add($"未知节点类型「{data.NodeType}」（节点：{data.Name}）→ 已回退为普通 Node");
                return new Node(data.Guid);
            }

            try
            {
                var withGuid = type.GetConstructor(new[] { typeof(Guid) });
                return withGuid != null
                    ? (Node)Activator.CreateInstance(type, data.Guid)!
                    : (Node)Activator.CreateInstance(type)!;
            }
            catch (Exception ex)
            {
                warnings.Add($"节点类型「{data.NodeType}」创建失败（{ex.GetType().Name}）→ 已回退为普通 Node");
                return new Node(data.Guid);
            }
        }

        /// <summary>
        /// 诊断计数：<see cref="ResolveNodeType"/> 被调用次数（进程内累计）。
        /// 热路径（检查器每帧按属性反查宿主类型）应接近 0 增长的 IO —— 见 <see cref="DiagnosticScanPasses"/>。
        /// </summary>
        public static long DiagnosticResolveCalls;

        /// <summary>
        /// 诊断计数：引擎程序集目录扫描次数（每次 = <c>Directory.GetFiles</c> + 逐 dll 读 PE 元数据）。
        /// 若它随帧数线性增长，就是"每帧 IO"的性能事故源。
        /// </summary>
        public static long DiagnosticScanPasses;

        private static Func<string, bool>? _engineAssemblyAllowlist;

        /// <summary>
        /// 引擎程序集加载/节点类型解析白名单（传程序集简单名，如 <c>"StoneEngine.GUI"</c>）。
        /// <c>null</c> = 不限制（旧行为，Editor/ConsoleVerify 等全量宿主）。
        /// <para>
        /// ★ task-7/task-8 模块隔离：独立宿主（Player）按 <c>game.json.EnabledModules</c> 设置本白名单，
        /// 避免 <see cref="EnsureEngineAssembliesLoaded"/> 把同目录里未启用的可选模块 DLL 加载进 AppDomain，
        /// 也避免 <see cref="ResolveNodeType"/> / <see cref="EnumerateNodeTypes"/> 在已加载程序集中
        /// 找到并实例化未启用模块的节点类型。服务端判定由宿主提供（例如：
        /// 非可选模块的基础设施程序集放行，禁用模块程序集返回 false）。
        /// </para>
        /// <para>设置/修改本属性会清空节点类型命中缓存，保证之后解析不会返回先前命中的禁用模块类型。</para>
        /// </summary>
        public static Func<string, bool>? EngineAssemblyAllowlist
        {
            get => _engineAssemblyAllowlist;
            set
            {
                _engineAssemblyAllowlist = value;
                _resolvedNodeTypes.Clear();
            }
        }

        /// <summary>
        /// 按全名解析<b>可创建的节点类型</b>：遍历已加载程序集，要求是 <see cref="Node"/> 派生、
        /// 非抽象、且有 <c>(Guid)</c> 或无参构造。解析不到返回 null。
        /// <para>编辑器"添加节点"对话框与装载器<b>共用这一份判定</b>（见 <see cref="EnumerateNodeTypes"/>）。</para>
        /// </summary>
        public static Type? ResolveNodeType(string? typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName)) return null;

            // ★ 命中缓存直接返回：检查器会按"宿主类型"高频反查节点类型（每个节点属性一次），
            //   而未命中时本方法要先扫程序集目录、再遍历全部程序集（IO + 反射）。
            //   只缓存「命中」结果——未命中仍走完整查找，保证运行期新加载的模块仍能被发现。
            if (_resolvedNodeTypes.TryGetValue(typeName, out Type? cached)) return cached;

            DiagnosticResolveCalls++;
            EnsureEngineAssembliesLoaded();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    string? assemblyName = asm.GetName().Name;
                    if (EngineAssemblyAllowlist != null && assemblyName != null && !EngineAssemblyAllowlist(assemblyName))
                        continue;   // 未启用模块（或白名单外程序集）：不参与节点类型解析
                    var t = asm.GetType(typeName);
                    if (t != null)
                    {
                        if (!IsCreatableNodeType(t)) return null;   // 存在但不可创建：负结果不缓存
                        _resolvedNodeTypes[typeName] = t;
                        return t;
                    }
                }
                catch { /* 动态程序集 / 反射加载异常：跳过该程序集 */ }
            }
            return null;
        }

        /// <summary>节点类型全名 → 类型的<b>命中</b>缓存（只缓存可创建的节点类型）。</summary>
        private static readonly Dictionary<string, Type> _resolvedNodeTypes = new(StringComparer.Ordinal);

        /// <summary>
        /// 确保<b>同目录下的引擎模块程序集</b>都已加载。
        /// <para>
        /// ★ 懒加载陷阱：<c>AppDomain.GetAssemblies()</c> 只返回<b>已加载</b>的程序集 ——
        /// 一个模块哪怕被编译期引用，只要还没有任何代码触及它的类型，就不会出现在列表里。
        /// 实测：Scaffold / 编辑器都引用了 <c>StoneEngine.Tilemap</c>，但 <c>TileMap</c> 不在候选列表中
        /// （表现为「添加节点」对话框里看不到它）。所以枚举/解析之前先按文件名加载一遍。
        /// </para>
        /// <para>已加载的程序集按标识去重，重复调用是廉价的；加载失败（依赖缺失等）只跳过该模块。</para>
        /// </summary>
        private static void EnsureEngineAssembliesLoaded()
        {
            DiagnosticScanPasses++;
            try
            {
                foreach (var dll in System.IO.Directory.GetFiles(AppContext.BaseDirectory, "StoneEngine*.dll"))
                {
                    string simpleName = System.IO.Path.GetFileNameWithoutExtension(dll);
                    if (EngineAssemblyAllowlist != null && !EngineAssemblyAllowlist(simpleName))
                        continue;   // 未启用模块：不加载其程序集（避免模块初始化器/节点类型进入进程）
                    try { System.Reflection.Assembly.Load(System.Reflection.AssemblyName.GetAssemblyName(dll)); }
                    catch { /* 依赖缺失 / 非托管：跳过该模块 */ }
                }
            }
            catch { /* 目录不可读：不阻断候选枚举 */ }
        }

        /// <summary>
        /// 枚举引擎当前提供的全部可创建节点类型（含 <see cref="Node"/> 自身），按全名排序。
        /// 「添加节点」对话框的候选列表数据源 —— 与装载器的判定同源，不会出现"对话框能选、装载却失败"。
        /// </summary>
        public static IReadOnlyList<Type> EnumerateNodeTypes()
        {
            EnsureEngineAssembliesLoaded();   // 懒加载陷阱：不先加载就看不到未触及的模块（见其注释）
            var result = new List<Type>();
            var seen = new HashSet<Type>();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try
                {
                    string? assemblyName = asm.GetName().Name;
                    if (EngineAssemblyAllowlist != null && assemblyName != null && !EngineAssemblyAllowlist(assemblyName))
                        continue;   // 未启用模块（或白名单外程序集）：不出现在候选节点类型中
                    types = asm.GetTypes();
                }
                catch { continue; }   // ReflectionTypeLoadException 等：跳过该程序集
                foreach (var t in types)
                {
                    if (IsCreatableNodeType(t) && seen.Add(t)) result.Add(t);
                }
            }
            return result.OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// 是否是可创建的节点类型：Node 派生 + 非抽象 + <b>对外可见</b> + 有 (Guid) 或无参构造 + 非编译器生成。
        /// <para>
        /// ★ <c>IsVisible</c> 这条是必需的：自检探针常写成
        /// <c>private sealed class XxxProbe : SomeNode</c>，反射能枚举到、构造也满足，
        /// 于是会漏进「添加节点」候选列表（实测：编辑器里出现过 <c>CanvasOrderProbeNode</c>）。
        /// 用户不可能从编辑器添加一个自己看不见的类型 ⇒ 直接排除。
        /// </para>
        /// </summary>
        private static bool IsCreatableNodeType(Type? t)
        {
            if (t == null || t.IsAbstract || t.IsGenericTypeDefinition) return false;
            if (!t.IsVisible) return false;   // 嵌套私有 / 内部类型（自检探针、内部实现类）不是可创建节点
            if (!typeof(Node).IsAssignableFrom(t)) return false;
            if (t.GetCustomAttributes(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false).Length > 0) return false;
            return t.GetConstructor(new[] { typeof(Guid) }) != null
                || t.GetConstructor(Type.EmptyTypes) != null;
        }

        /// <summary>构建单个节点（含子树），仅构建不挂树。</summary>
        public Node BuildNode(SceneNodeData data, List<string>? warnings)
        {
            warnings ??= new List<string>();

            // 保证文档层每个节点都有 Transform 组件数据（与运行时 Node 自动挂载 Transform 对齐）
            string transformKey = typeof(StoneEngine.Components.Transform).FullName!;
            if (!data.Components.Any(c => c.Type == transformKey))
                data.Components.Insert(0, new SceneComponentData { Type = transformKey });

            // ★ 旧档迁移：Camera2D 的 "Position" 曾以世界坐标落盘（跟随节点语义引入前），详见迁移方法。
            MigrateLegacyCameraPosition(data, warnings);
            MigrateLegacyGuiNode(data, warnings);
            // ★ 旧档迁移：Canvas 曾是"可添加组件"，现在是 CanvasNode 绑定的绘制表面（不是组件）。
            MigrateLegacyCanvasComponent(data, warnings);

            // ★ 节点专属必备组件补齐：编辑器 AddNode 会写这些组件，但旧场景/手写场景可能缺失。
            //   典型：TileMap 节点的 TileMapRenderer（RequiredComponent 元数据声明），检查器读文档 ⇒ 看不到；
            //   这里在构建前把 RequiredComponent 元数据声明的组件补进文档，再走统一创建/回填。
            EnsureRequiredComponents(data);

            var node = CreateNodeFor(data, warnings);
            node.Name = data.Name;
            node.Enabled = data.Enabled;
            node.Id = data.Id;
            node.SetReadOnly(data.IsReadOnly);
            node.TimeScaleMode = data.TimeScaleMode;
            node.TimeScale = data.TimeScale;

            // ★ 节点自身的 [SceneProperty]（如 TileMap.MapAssetName 地图数据）：与组件属性同一套
            //   反射 + JSON 回填，只是宿主是节点本身。普通 Node 无标注属性 ⇒ 属性表为空、零开销。
            ApplyProperties(node, data.Properties, data.Name, warnings, isNodeHost: true);

            foreach (var compData in data.Components)
            {
                var componentType = _registry.Resolve(compData.Type);
                if (componentType == null)
                {
                    warnings.Add($"[SceneAssets] 节点「{data.Name}」含未知组件类型《{compData.Type}》已跳过。");
                    continue;
                }

                // 复用已有同型组件（Transform 等 [UniqueComponent]），否则创建
                var existing = node.Components.OfType<IComponent>().FirstOrDefault(c => c.GetType() == componentType);
                IComponent component;
                if (existing != null)
                {
                    component = existing;
                }
                else
                {
                    var created = _registry.Create(compData.Type);
                    if (created == null)
                    {
                        warnings.Add($"[SceneAssets] 节点「{data.Name}」组件《{compData.Type}》创建失败已跳过。");
                        continue;
                    }
                    node.Components.Add(created);
                    component = created;
                }

                ApplyProperties(component, compData.Properties, data.Name, warnings);

                // 对齐引擎默认行为：MainCameraNode 上的相机标记为 "MainCamera" 并设默认优先级。
                // 组合场景中只有根场景参与主相机选举；子场景的相机被中性化
                // （Tag 置为非 "MainCamera" 的固定值而非 null —— SceneManager.RegisterCamera /
                //  Scene.GetMainCamera 会直接读 cam.Tag.Equals，null 会 NRE）。
                if (component is StoneEngine.Core.ICamera2D cam)
                {
                    if (_declaresMainCamera)
                    {
                        // 三条等价的主相机声明：① 节点名 MainCameraNode；② 组件属性 主相机；
                        // ③ 文档的活动相机节点名（SceneDocument.ActiveCamera）
                        bool declaredByName = data.Name == "MainCameraNode"
                            || (!string.IsNullOrEmpty(_activeCameraNodeName) && data.Name == _activeCameraNodeName);
                        bool declaredByProperty = cam.Tag is string t && t == "MainCamera";
                        if (declaredByName || declaredByProperty)
                        {
                            cam.Tag = "MainCamera";
                            if (cam.Priority == 0) cam.Priority = 999;
                        }
                    }
                    else if (cam.Tag is string tag && tag == "MainCamera")
                    {
                        // ★ 子场景：不管主相机是"名字约定"还是"组件属性"选上的，一律中性化
                        //   （子场景只提供内容，主相机由根场景提供；否则同级 999 会互相抢）
                        cam.Tag = SubSceneCameraTag;
                        cam.Priority = 0;
                    }
                }
            }

            foreach (var childData in data.Children)
            {
                node.AddChild(BuildNode(childData, warnings));
            }

            // ★ task-7：SceneAssets 不引用 Triggers 可选模块；旧实现在此直接调用 TriggerCallbackBinding.Attach。
            //   现在改为：Triggers 模块在程序集初始化时订阅 NodeBuilt（每节点挂接，保持直接 BuildNode 的宿主/
            //   自检行为一致）；运行期 SceneAssetScene 另经 EngineModuleRegistry.OnSceneInitialized 调用
            //   TriggerCallbackBinding.Bind 兜底（Attach 幂等）。
            NodeBuilt?.Invoke(node);
            return node;
        }

        /// <summary>
        /// 按节点类型补齐 <see cref="RequiredComponentAttribute"/> 声明的必备组件（幂等）。
        /// 与编辑器“添加节点”走同一份 <see cref="SceneComponentRegistry.RequiredComponentKeysForNodeType"/> 数据源。
        /// </summary>
        private void EnsureRequiredComponents(SceneNodeData data)
        {
            if (string.IsNullOrWhiteSpace(data.NodeType)) return;
            var nodeType = ResolveNodeType(data.NodeType);
            if (nodeType == null) return;

            foreach (string key in _registry.RequiredComponentKeysForNodeType(nodeType))
            {
                if (data.Components.Any(c => string.Equals(c.Type, key, StringComparison.Ordinal))) continue;
                data.Components.Add(new SceneComponentData { Type = key });
            }
        }

        /// <summary>
        /// 旧档迁移（幂等）：Camera2D 的 "Position" 曾以【世界坐标】落盘（相机跟随节点语义引入之前/之间）。
        /// <para>
        /// 跟随语义下矩阵 = 节点世界 + 偏移，而构建回填顺序是 <b>Transform 先于相机组件</b> ——
        /// 世界值 setter 按「当时节点位置」反解偏移，会把文档快照（常见为构建时的 (0,0)）吃成相对量，
        /// 表现为「编辑器里摆好的相机，重新装载/Play 后跑回 (0,0)，且此后取景框恒差一个常量偏移」。
        /// 迁移：<c>Offset = Position 值本身</c>（不减节点位置），删除 Position 键。
        /// </para>
        /// <para>
        /// 语义取舍：旧档相机节点几乎都在原点（跟随语义之前挪节点本就无效，正是当时的 bug）——
        /// 该主流情形下 Offset=Position 精确还原；「节点不在原点的真旧档」合成位置会叠上节点坐标
        /// （方向与用户当年意图一致，属可接受边缘，迁移告警可见）。
        /// 跟随语义上线后的中间档（Position=构建快照、用户拖过节点）在此公式下 Offset=快照值，
        /// 相机=nodePos+快照 —— 恰好保住用户拖出来的位置（本迁移的主要目标）。
        /// </para>
        /// </summary>
        private static void MigrateLegacyGuiNode(SceneNodeData data, List<string> warnings)
        {
            const string guiDesktopKey = "StoneEngine.GUI.GUIDesktop";
            const string uiDesktopKey = "StoneEngine.GUI.UIDesktop";
            if (data.Components.All(c => c.Type != uiDesktopKey)) return;
            if (!string.IsNullOrWhiteSpace(data.NodeType)
                && data.NodeType != "StoneEngine.Nodes.Node"
                && data.NodeType != guiDesktopKey)
                return;
            if (data.NodeType == guiDesktopKey) return;
            data.NodeType = guiDesktopKey;
            warnings.Add($"[SceneAssets] 节点「{data.Name}」持有 UIDesktop 但类型是普通 Node，" +
                         "已迁移为 GUIDesktop 功能节点（Transform 锁定 / GUI 编辑模式）。");
        }

        private static void MigrateLegacyCameraPosition(SceneNodeData data, List<string> warnings)
        {
            const string cameraKey = "StoneEngine.Rendering.Camera2D";
            var cam = data.Components.FirstOrDefault(c => c.Type == cameraKey);
            if (cam == null || !cam.Properties.ContainsKey("Position")) return;

            Vector2 world = Vector2.Zero;
            if (cam.Properties["Position"] is JsonElement pe && pe.ValueKind == JsonValueKind.Array)
            {
                var a = pe.EnumerateArray().Select(e => e.GetSingle()).ToArray();
                if (a.Length >= 2) world = new Vector2(a[0], a[1]);
            }

            cam.Properties.Remove("Position");
            var offsetEl = SceneAssetSerializer.ValueToJson(world, typeof(Vector2));
            if (offsetEl != null) cam.Properties["Offset"] = offsetEl;
            warnings.Add($"[SceneAssets] 节点「{data.Name}」Camera2D 旧版世界坐标 Position 已迁移为偏移 Offset={world}（定位真相=节点 Transform+偏移）。");
        }

        /// <summary>
        /// 旧档迁移（幂等）：<c>Canvas</c> 曾是可自由添加的<b>组件</b>，现改为由 <see cref="CanvasNode"/>
        /// 绑定的绘制表面（不是组件、不可挂载、不单独持久化）。
        /// <para>
        /// 迁移规则：
        /// <list type="number">
        /// <item>组件属性 → 节点属性：<c>Mode / BakeWidth / BakeHeight</c>（画布配置）与
        /// <c>Layer / Order / Depth / Visible</c>（渲染参与者配置）。节点已有同名键时以节点为准，不覆盖。</item>
        /// <item>宿主类型：普通 <see cref="Node"/>（或未声明类型）就地升级为 <c>CanvasNode</c> ——
        /// 旧模型下画布几乎都挂在普通节点上，这正是要收敛掉的那种用法。</item>
        /// <item>其它功能节点（如 TileMap）上残留的 Canvas 组件无法安全转换，丢弃并告警
        /// （不猜用户意图，也不把画布内容塞进不相干的节点语义里）。</item>
        /// </list>
        /// </para>
        /// </summary>
        private static void MigrateLegacyCanvasComponent(SceneNodeData data, List<string> warnings)
        {
            const string legacyCanvasKey = "StoneEngine.Rendering.Canvas.Canvas";
            const string canvasNodeKey = "StoneEngine.Rendering.Canvas.CanvasNode";
            const string plainNodeKey = "StoneEngine.Nodes.Node";

            var legacy = data.Components.FirstOrDefault(c => string.Equals(c.Type, legacyCanvasKey, StringComparison.Ordinal));
            if (legacy == null) return;

            bool plainHost = string.IsNullOrWhiteSpace(data.NodeType)
                             || string.Equals(data.NodeType, plainNodeKey, StringComparison.Ordinal);

            if (plainHost)
            {
                data.NodeType = canvasNodeKey;
                warnings.Add($"[SceneAssets] 节点「{data.Name}」上的旧版 Canvas 组件已迁移：" +
                             "节点类型升级为 CanvasNode，画布配置改为节点属性（画布不再是组件）。");
            }
            else if (!string.Equals(data.NodeType, canvasNodeKey, StringComparison.Ordinal))
            {
                data.Components.Remove(legacy);
                warnings.Add($"[SceneAssets] 节点「{data.Name}」类型为「{data.NodeType}」，不支持画布功能；" +
                             "其旧版 Canvas 组件已丢弃（画布只能由 CanvasNode 承载）。");
                return;
            }

            // 顺序敏感：先搬属性再移除组件条目，保证任何异常都不会丢掉用户配置。
            foreach (string name in new[] { "Mode", "BakeWidth", "BakeHeight", "Layer", "Order", "Depth", "Visible" })
            {
                if (!legacy.Properties.TryGetValue(name, out var value) || value == null) continue;
                if (data.Properties.ContainsKey(name)) continue;
                data.Properties[name] = value;
            }
            data.Components.Remove(legacy);
        }

        /// <summary>回填组件属性（仅 [SceneProperty] 可写白名单）。</summary>
        private static void ApplyProperties(object component, IDictionary<string, JsonElement?> properties, string nodeName, List<string> warnings, bool isNodeHost = false)
        {
            if (properties == null || properties.Count == 0) return;
            string hostKind = isNodeHost ? "节点自身" : "组件";
            var infos = ScenePropertyReflection.GetProperties(component.GetType()).ToDictionary(p => p.Name, StringComparer.Ordinal);
            foreach (var (name, element) in properties)
            {
                // ScriptComponent 专用键：字段值载体（Properties["ScriptFields"] = {字段名: JSON}），
                // 取走写入组件缓存属性，Play 场景绑定时由 SceneScriptBinder 应用到脚本实例
                if (component is StoneEngine.Script.API.ScriptComponent sc && name == "ScriptFields"
                    && element is JsonElement fieldsEl && fieldsEl.ValueKind == JsonValueKind.Object)
                {
                    sc.ScriptFieldValues = fieldsEl.EnumerateObject()
                        .ToDictionary(p => p.Name, p => (JsonElement?)p.Value.Clone());
                    continue;
                }
                if (!infos.TryGetValue(name, out var info))
                {
                    warnings.Add($"[SceneAssets] 节点「{nodeName}」{hostKind}《{component.GetType().Name}》含未知属性《{name}》已跳过。");
                    continue;
                }
                if (!info.CanWriteEffective)
                {
                    warnings.Add($"[SceneAssets] 节点「{nodeName}」属性《{name}》只读，已跳过。");
                    continue;
                }
                try
                {
                    var value = SceneAssetSerializer.ValueToClr(element, info.PropertyType);
                    // ★ 必须走 ScenePropertyReflection.SetValue，不能直接 info.Property.SetValue：
                    //   一批 [SceneProperty] 是"只读属性 + 自定义 SetterMethod"（光源 Illumination →
                    //   SetIllumination、ColorTemperature → SetColorTemperature 等）。直接 SetValue 会抛
                    //   "set method not found" ⇒ 每次场景重建回填失败，组件悄悄退回构造函数默认值
                    //   （用户看到的就是"一操作场景，光源数值下一刻被改回 350 lux"）。
                    if (value != null && !ScenePropertyReflection.SetValue(component, info, value))
                    {
                        warnings.Add($"[SceneAssets] 节点「{nodeName}」{hostKind}属性《{name}》写入失败（setter/自定义 SetterMethod）。");
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add($"[SceneAssets] 节点「{nodeName}」属性《{name}》赋值失败：{ex.Message}");
                }
            }
        }

        private static JsonElement? JsonElement(string hex) =>
            System.Text.Json.JsonSerializer.SerializeToElement(hex);
    }
}
