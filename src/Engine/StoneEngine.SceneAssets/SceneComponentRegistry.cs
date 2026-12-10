using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using StoneEngine.Components;
using StoneEngine.Core;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 组件工厂注册表：稳定类型键 ↔ 组件类型。主题：
    /// 编辑器（Inspector「添加组件」菜单）与 SceneBuilder（加载 .scene.json 时按 type 键反序列化）
    /// 共同依赖它做「按类型名创建组件」。要求组件有 public 无参构造（引擎组件现状大都满足）。
    /// </summary>
    public sealed class SceneComponentRegistry
    {
        private readonly Dictionary<string, Type> _types = new(StringComparer.Ordinal);
        private readonly Dictionary<Type, string> _keys = new();

        /// <summary>默认键 = 类型全名（跨程序集稳定、可 diff）。</summary>
        public static string DefaultKey(Type type) => type.FullName ?? type.Name;

        /// <summary>共享默认实例（编辑器启动时扫描引擎程序集后即满）。</summary>
        public static SceneComponentRegistry Default { get; } = new();

        /// <summary>注册组件类型；返回使用的类型键（可显式覆盖键）。</summary>
        public string Register(Type type, string? typeKey = null)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            if (!typeof(IComponent).IsAssignableFrom(type))
                throw new ArgumentException($"[SceneAssets] 类型 {type.FullName} 未实现 IComponent。");
            if (type.IsAbstract)
                throw new ArgumentException($"[SceneAssets] 抽象类型 {type.FullName} 不可注册。");
            if (type.GetConstructor(Type.EmptyTypes) == null)
                throw new ArgumentException($"[SceneAssets] 类型 {type.FullName} 缺少 public 无参构造，无法按场景资产创建。");

            string key = typeKey ?? DefaultKey(type);
            _types[key] = type;
            _keys[type] = key;
            return key;
        }

        /// <summary>注册组件类型（泛型便捷），返回类型键。</summary>
        public string Register<T>(string? typeKey = null) where T : IComponent, new()
            => Register(typeof(T), typeKey);

        /// <summary>扫描程序集内全部「public、非抽象、无参构造、实现 IComponent」的类型并注册。</summary>
        /// <returns>本次新增注册的类型数。</returns>
        public int ScanAssembly(Assembly assembly) => ScanAssembly(assembly, out _);

        /// <summary>
        /// 扫描并注册；同时把<b>实现 IComponent 却因缺 public 无参构造而无法注册</b>的类型收集出来。
        /// <para>
        /// ★ 为什么要专门返回"跳过的类型"：这类组件会被<b>静默略过</b> ——
        /// 编辑器里「添加组件」菜单看不到它、加载场景时 SceneBuilder 报"未知类型跳过"，
        /// 但<b>没有任何提示说明原因</b>，排查成本极高（`StoneEngine.Triggers.Trigger` 就是这种情况：
        /// 它只有 `Trigger(ITriggerShape)`）。调用方应把返回值打印/记日志，
        /// 最好是启动时就暴露出来，而不是等用户发现"某个组件怎么加不上"。
        /// </para>
        /// </summary>
        /// <param name="assembly">待扫描程序集。</param>
        /// <param name="skipped">输出：被跳过的类型（缺无参构造；可能为空列表，不会为 null）。</param>
        /// <returns>本次新增注册的类型数。</returns>
        public int ScanAssembly(Assembly assembly, out List<Type> skipped)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            skipped = new List<Type>();
            int count = 0;

            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex)
            {
                // 部分类型加载失败时仍尽量登记能拿到的那些（ex.Types 里失败的项为 null）
                types = ex.Types.Where(t => t != null).ToArray()!;
            }

            foreach (var type in types)
            {
                if (type == null || !type.IsPublic || type.IsAbstract) continue;
                if (!typeof(IComponent).IsAssignableFrom(type)) continue;

                if (type.GetConstructor(Type.EmptyTypes) != null)
                {
                    try
                    {
                        Register(type);
                        count++;
                    }
                    catch (ArgumentException)
                    {
                        skipped.Add(type); // 理论上到不了这里（前面已查过），保险
                    }
                }
                else
                {
                    skipped.Add(type); // ★ 无参构造缺失 —— 无法按场景资产创建
                }
            }

            return count;
        }

        /// <summary>
        /// 扫描运行目录下全部 <c>StoneEngine*.dll</c> 并注册组件（独立运行时 Player 的启动入口）。
        /// <para>
        /// 与编辑器的显式程序集列表不同：Player 不引用编辑器/ImGui，直接按文件名加载同目录引擎模块，
        /// 避免“Runtime 里又抄一份模块清单”导致新增模块在独立运行时静默缺失。跳过 <c>StoneEngine.Editor</c>。
        /// </para>
        /// </summary>
        /// <param name="skipped">输出：缺少无参构造等原因被跳过的组件类型。</param>
        /// <returns>本次注册的组件数。</returns>
        public int ScanEngineAssemblies(out List<Type> skipped)
        {
            skipped = new List<Type>();
            int count = 0;
            string baseDir = AppContext.BaseDirectory;
            string[] dlls;
            try { dlls = Directory.GetFiles(baseDir, "StoneEngine*.dll"); }
            catch { return 0; }

            // 已扫描过的程序集（按简单名去重）；先用目录加载，再补扫调用方已经触发的引擎程序集。
            var loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string dll in dlls)
            {
                string name = Path.GetFileNameWithoutExtension(dll);
                if (string.Equals(name, "StoneEngine.Editor", StringComparison.OrdinalIgnoreCase)) continue;
                if (loaded.Contains(name)) continue;
                Assembly assembly;
                try { assembly = Assembly.Load(AssemblyName.GetAssemblyName(dll)); }
                catch { continue; } // 依赖缺失 / 非托管：跳过该模块
                loaded.Add(name);
                count += ScanAssembly(assembly, out var moduleSkipped);
                skipped.AddRange(moduleSkipped);
            }

            // 已经加载过的引擎程序集也补扫一次（例如 Player 自身引用链已把某模块带进来）
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string? name = assembly.GetName().Name;
                if (name == null || !name.StartsWith("StoneEngine", StringComparison.Ordinal)) continue;
                if (string.Equals(name, "StoneEngine.Editor", StringComparison.OrdinalIgnoreCase)) continue;
                if (loaded.Contains(name)) continue;
                loaded.Add(name);
                count += ScanAssembly(assembly, out var moduleSkipped);
                skipped.AddRange(moduleSkipped);
            }

            return count;
        }

        /// <summary>按类型键解析组件类型；未知键返回 null。</summary>
        public Type? Resolve(string typeKey) => _types.TryGetValue(typeKey, out var t) ? t : null;

        /// <summary>按组件实例类型反查类型键；未注册返回 null。</summary>
        public string? ResolveKey(Type componentType) => _keys.TryGetValue(componentType, out var k) ? k : null;

        /// <summary>创建组件实例（无参构造）。构造失败返回 null。</summary>
        public IComponent? Create(string typeKey)
        {
            var type = Resolve(typeKey);
            if (type == null) return null;
            return Activator.CreateInstance(type) as IComponent;
        }

        /// <summary>全部已注册 (键, 类型) 列表（按键排序）。</summary>
        public IReadOnlyList<(string Key, Type Type)> Enumerate() =>
            _types.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                  .Select(kv => (kv.Key, kv.Value))
                  .ToList();

        /// <summary>
        /// <b>节点类型 → 该节点"必备组件"的类型键</b>：来自标注了
        /// <see cref="RequiredComponentAttribute"/> 且 <c>TargetNodeType</c> 正好适用该节点类型的组件
        /// （<c>TargetNodeType.IsAssignableFrom(nodeType)</c>，与运行时
        /// <c>ComponentCollection.IsComponentAttributeActiveForNode</c> 同一判据）。
        /// <para>
        /// ★ 用途：编辑器把节点写进 <c>.scene.json</c> 时，必须把这些组件<b>一并写进文档</b>。
        /// 它们本来只在运行时由节点的 <c>Initialize()</c> 挂上，而检查器遍历的是<b>文档的组件列表</b>
        /// —— 不写进文档就表现为"组件明明在跑，检查器里却看不到、也改不了"
        /// （TileMap 节点的 <see cref="StoneEngine.Tilemap.TileMapRenderer"/> 正是这种情况）。
        /// </para>
        /// <para>
        /// 不带 <c>TargetNodeType</c> 的 <c>[RequiredComponent]</c>（如 <c>Transform</c>）语义是
        /// "所有节点都必需"，由节点构造环节单独处理，<b>不在本方法返回范围内</b>。
        /// </para>
        /// </summary>
        /// <param name="nodeType">节点类型（null ⇒ 返回空）。</param>
        /// <returns>必备组件的类型键（按键排序，保证落盘顺序稳定可 diff）。</returns>
        public IReadOnlyList<string> RequiredComponentKeysForNodeType(Type? nodeType)
        {
            if (nodeType == null) return Array.Empty<string>();

            var keys = new List<string>();
            foreach (var (key, type) in _types)
            {
                var attr = (RequiredComponentAttribute?)Attribute.GetCustomAttribute(
                    type, typeof(RequiredComponentAttribute));
                if (attr?.TargetNodeType == null) continue;               // "对所有节点必需" → 不归本方法管
                if (!attr.TargetNodeType.IsAssignableFrom(nodeType)) continue;
                keys.Add(key);
            }
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        /// <summary>
        /// 组件是否只服务于某一类功能节点（<c>RequiredComponent</c>/<c>UniqueComponent</c> 的
        /// <c>TargetNodeType</c>）。这类组件不出现在普通节点的「添加组件」列表。
        /// </summary>
        public static bool IsTargetedComponent(Type componentType)
            => GetTargetNodeType(componentType) != null;

        /// <summary>组件是否允许挂载到指定节点类型（无 TargetNodeType = 所有节点）。</summary>
        public static bool IsAllowedForNodeType(Type componentType, Type? nodeType)
        {
            if (nodeType != null && !typeof(IUniversalComponent).IsAssignableFrom(componentType))
            {
                var onlyAccept = (OnlyAcceptComponentAttribute?)Attribute.GetCustomAttribute(
                    nodeType, typeof(OnlyAcceptComponentAttribute), inherit: true);
                if (onlyAccept != null && !onlyAccept.Allows(componentType))
                    return false;
            }

            Type? target = GetTargetNodeType(componentType);
            return target == null || (nodeType != null && target.IsAssignableFrom(nodeType));
        }

        private static Type? GetTargetNodeType(Type componentType)
        {
            var unique = (UniqueComponentAttribute?)Attribute.GetCustomAttribute(
                componentType, typeof(UniqueComponentAttribute));
            if (unique?.TargetNodeType != null) return unique.TargetNodeType;
            var required = (RequiredComponentAttribute?)Attribute.GetCustomAttribute(
                componentType, typeof(RequiredComponentAttribute));
            return required?.TargetNodeType;
        }
    }
}