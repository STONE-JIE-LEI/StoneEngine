using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using StoneEngine.Core;
using StoneEngine.Resources;
using StoneEngine.Runtime;
using StoneEngine.SceneAssets;
using StoneEngine.Script;
using StoneEngine.Script.Sandbox;

namespace StoneEngine.Editor.Play
{
    /// <summary>一条场景资产引用（用于构建预检/报告）。</summary>
    public sealed record AssetReference(
        string Scene,
        string Node,
        string ComponentType,
        string Property,
        ScenePropertyAssetType AssetType,
        string AssetName);

    /// <summary>构建前预检结果；错误会阻止构建，警告进入报告。</summary>
    public sealed class BuildPreflightResult
    {
        public List<string> Errors { get; } = new();
        public List<string> Warnings { get; } = new();
        public List<AssetReference> References { get; } = new();
        public List<string> UnreferencedAssets { get; } = new();
        public Dictionary<string, AssetManifestEntry> AssetEntries { get; } = new(StringComparer.Ordinal);
        public int SceneCount { get; set; }
        public int ScriptCount { get; set; }
        public int AssetCount { get; set; }
    }

    /// <summary>
    /// 构建预检（M1a）：入口/组合场景、资产引用、assets.json、脚本编译。
    /// 无图形设备依赖，可在后台构建线程运行。
    /// </summary>
    public static class BuildPreflight
    {
        private static readonly ConcurrentDictionary<string, (string Stamp, BuildPreflightResult Result)> Cache = new();

        public static BuildPreflightResult Run(PlayBuildRequest request)
        {
            if (request == null) return new BuildPreflightResult();
            // 模块配置影响脚本引用集与“禁用模块使用”判定：缓存键必须带模块签名。
            string moduleSignature = EngineModuleCatalog.GetSignature(request.Manifest?.EnabledModules);
            string cacheKey = $"{request.ScenesDirectory}|{request.ScriptsDirectory}|{request.ContentDirectory}" +
                              $"|modules:{moduleSignature}";
            string stamp = ComputeStamp(request);
            if (Cache.TryGetValue(cacheKey, out var cached) &&
                string.Equals(cached.Stamp, stamp, StringComparison.Ordinal))
            {
                return cached.Result;
            }

            var result = RunCore(request);
            Cache[cacheKey] = (stamp, result);
            return result;
        }

        private static string ComputeStamp(PlayBuildRequest request)
        {
            var sb = new StringBuilder(256);
            void AddFile(string? path)
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) { sb.Append("|missing"); return; }
                var fi = new FileInfo(path);
                sb.Append('|').Append(path).Append(':').Append(fi.Length).Append(':')
                  .Append(fi.LastWriteTimeUtc.Ticks);
            }

            AddFile(Path.Combine(request.ContentDirectory, "assets.json"));
            AddFile(Path.Combine(request.ScenesDirectory,
                request.Manifest.EntryScene.Replace("Scenes/", string.Empty).Replace('/', Path.DirectorySeparatorChar)));
            try
            {
                if (Directory.Exists(request.ScenesDirectory))
                    foreach (string file in Directory.EnumerateFiles(request.ScenesDirectory, "*.scene.json",
                                 SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
                        AddFile(file);
                if (Directory.Exists(request.ScriptsDirectory))
                    foreach (string file in Directory.EnumerateFiles(request.ScriptsDirectory, "*.cs",
                                 SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
                        AddFile(file);
            }
            catch { /* 缓存键失败时按未命中处理；不阻断构建 */ }
            return sb.ToString();
        }

        private static BuildPreflightResult RunCore(PlayBuildRequest request)
        {
            var result = new BuildPreflightResult();
            if (request == null) { result.Errors.Add("构建请求为空。"); return result; }

            // 显式模块配置：用于检测场景里来自未启用模块的组件/节点；legacy(null) = 不检查。
            HashSet<string>? enabledModuleIds = request.Manifest?.EnabledModules == null
                ? null
                : new HashSet<string>(
                    EngineModuleCatalog.ResolveEnabled(request.Manifest.EnabledModules),
                    StringComparer.OrdinalIgnoreCase);
            ScriptReferenceScope scriptScope =
                ScriptReferenceScope.FromEnabledModules(request.Manifest?.EnabledModules);

            string projectRoot = Path.GetDirectoryName(
                request.ScenesDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                ?? request.ScenesDirectory;
            string entryPath;
            try
            {
                entryPath = request.Manifest.ResolveEntryScenePath(projectRoot);
            }
            catch (Exception ex)
            {
                result.Errors.Add($"入口场景解析失败：{ex.Message}");
                return result;
            }

            if (!File.Exists(entryPath))
            {
                result.Errors.Add($"入口场景不存在：{request.Manifest.EntryScene}");
                return result;
            }

            SceneDocumentGraph graph;
            try
            {
                graph = new SceneDocumentGraphLoader().LoadFromFile(entryPath);
            }
            catch (Exception ex)
            {
                result.Errors.Add($"场景图装载失败：{ex.GetType().Name}: {ex.Message}");
                return result;
            }

            result.Warnings.AddRange(graph.Warnings.Select(w => "[SceneGraph] " + w));
            foreach (var node in graph.EnumeratePreOrder())
            {
                if (node.IsMissing)
                    result.Errors.Add($"子场景文件缺失：{node.PathLabel} → {node.ReferencedPath}");
            }

            var assets = LoadAssetManifest(request.ContentDirectory, result);
            foreach (var (name, entry) in assets) result.AssetEntries[name] = entry;
            var referenced = new HashSet<string>(StringComparer.Ordinal);

            var seenDocuments = new HashSet<SceneDocument>();
            foreach (var graphNode in graph.EnumeratePreOrder())
            {
                if (graphNode.IsMissing || graphNode.Document == null) continue;
                if (!seenDocuments.Add(graphNode.Document)) continue;
                result.SceneCount++;
                ScanDocument(graphNode.Document, request.Registry, assets, referenced, result,
                    request.ContentDirectory, enabledModuleIds);
            }

            result.AssetCount = assets.Count;
            result.UnreferencedAssets.AddRange(assets.Keys
                .Where(name => !referenced.Contains(name))
                .OrderBy(name => name, StringComparer.Ordinal));

            // ★ 工程根 = .smgproj 所在目录，不能从 Content 推 —— Content 通常位于 <Root>/Data/Content，
            //   它的上一级是 Data；拿 Data 当根去校验 <Root>/CSharpProject-NET8.0/Scripts 会误判"越界"
            //   （2026-12-10 实测：空脚本目录也会命中，F5 构建直接失败）。
            string scriptsProjectRoot = ResolveProjectRoot(request);
            ScanScripts(request.ScriptsDirectory, result, scriptsProjectRoot, scriptScope);
            return result;
        }

        private static Dictionary<string, AssetManifestEntry> LoadAssetManifest(
            string contentDirectory, BuildPreflightResult result)
        {
            var map = new Dictionary<string, AssetManifestEntry>(StringComparer.Ordinal);
            string path = Path.Combine(contentDirectory, "assets.json");
            if (!File.Exists(path))
            {
                result.Errors.Add("Content/assets.json 缺失；请先刷新资产目录并保存工程。");
                return map;
            }

            try
            {
                var manifest = JsonSerializer.Deserialize<AssetManifest>(File.ReadAllText(path));
                if (manifest?.assets == null) return map;
                foreach (var entry in manifest.assets)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.name)) continue;
                    // ★ 资产 uri 白名单：必须相对 Content，禁止绝对路径/`..` 上跳/盘符。
                    string uri = entry.uri ?? string.Empty;
                    if (string.IsNullOrEmpty(uri) || Path.IsPathRooted(uri)
                        || uri.Contains("..", StringComparison.Ordinal) || uri.Contains(':', StringComparison.Ordinal))
                    {
                        result.Errors.Add($"[Preflight] 资产路径非法（绝对路径/上跳）：{entry.name} → {uri}");
                        continue;
                    }
                    if (!IsPathInside(contentDirectory, Path.Combine(contentDirectory, uri)))
                    {
                        result.Errors.Add($"[Preflight] 资产路径越界（必须位于 Content 内）：{entry.name} → {uri}");
                        continue;
                    }
                    map[entry.name] = entry;
                }
            }
            catch (Exception ex)
            {
                result.Errors.Add($"Content/assets.json 解析失败：{ex.GetType().Name}: {ex.Message}");
            }
            return map;
        }

        /// <summary>路径是否位于根目录内（大小写不敏感；防 `..` 逃逸）。</summary>
        private static bool IsPathInside(string root, string path)
        {
            try
            {
                string fullRoot = Path.GetFullPath(root)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string fullPath = Path.GetFullPath(path);
                return fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fullPath, fullRoot, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static void ScanDocument(
            SceneDocument document,
            SceneComponentRegistry? registry,
            IReadOnlyDictionary<string, AssetManifestEntry> assets,
            HashSet<string> referenced,
            BuildPreflightResult result,
            string contentDirectory,
            HashSet<string>? enabledModuleIds)
        {
                // ★ 关卡槽：目录资产 + 目录里每个关卡场景都必须存在；
                //   漏登记目录 ⇒ 打包按引用裁剪会把它剪掉；漏校验关卡 ⇒ 上线才发现"关卡文件不存在"。
                if (document.LevelSlotCatalog is { Length: > 0 })
                {
                    string catalogAsset = document.LevelSlotCatalog!;
                    // ★ 发布期路径白名单：目录资产名与关卡路径都不允许绝对路径/`..` 逃出工程根
                    string projectRoot = Path.GetDirectoryName(contentDirectory.TrimEnd(Path.DirectorySeparatorChar))
                        ?? contentDirectory;
                    if (Path.IsPathRooted(catalogAsset) || catalogAsset.Contains("..", StringComparison.Ordinal))
                        result.Errors.Add($"[Preflight] 关卡目录名非法（绝对路径/上跳）：{catalogAsset}");
                    if (!assets.ContainsKey(catalogAsset))
                    {
                        result.Errors.Add(
                            $"[Preflight] 关卡目录缺失：{document.Name} → 《{catalogAsset}》（请刷新资产目录并确认 .lvlset 在 Content 下）");
                    }
                    else
                    {
                        referenced.Add(catalogAsset);
                        string catalogPath = Path.Combine(contentDirectory, catalogAsset + ".lvlset");
                        if (!File.Exists(catalogPath))
                        {
                            result.Errors.Add($"[Preflight] 关卡目录文件不存在：{catalogPath}");
                        }
                        else
                        {
                            try
                            {
                                LevelCatalogAsset catalog = LevelCatalogAsset.LoadFromFile(catalogPath);
                                if (catalog.Levels.Count == 0)
                                    result.Errors.Add($"[Preflight] 关卡目录为空：{catalogAsset}");
                                string catalogDir = Path.GetDirectoryName(catalogPath) ?? contentDirectory;
                                foreach (LevelDefinition level in catalog.Levels)
                                {
                                    string? levelPath = catalog.ResolveScenePath(level.Id, catalogDir);
                                    if (levelPath == null || !File.Exists(levelPath))
                                        result.Errors.Add(
                                            $"[Preflight] 关卡场景缺失：{catalogAsset}/{level.Id} → {level.ScenePath}");
                                    else if (!IsPathInside(projectRoot, levelPath))
                                        result.Errors.Add(
                                            $"[Preflight] 关卡路径越界（必须位于工程根内）：{catalogAsset}/{level.Id} → {level.ScenePath}");
                                    else if (!IsPathInside(catalogDir, levelPath) && !IsPathInside(projectRoot, levelPath))
                                        result.Errors.Add(
                                            $"[Preflight] 关卡路径非法：{catalogAsset}/{level.Id} → {level.ScenePath}");
                                }
                            }
                            catch (Exception ex)
                            {
                                result.Errors.Add($"[Preflight] 关卡目录解析失败：{catalogAsset}（{ex.Message}）");
                            }
                        }
                    }
                }

            // 显式模块配置：根节点及根上组件也参与“未启用模块使用”检查（资产扫描保持既有口径，只扫子节点）。
            if (enabledModuleIds != null && document.Root != null)
            {
                SceneNodeData root = document.Root;
                CheckTypeModuleUsage(
                    SceneBuilder.ResolveNodeType(root.NodeType), root.NodeType,
                    document.Name, root.Name, "节点", enabledModuleIds, result);
                foreach (var rootComponent in root.Components)
                {
                    Type? rootComponentType = TryResolveComponentType(rootComponent.Type, registry);
                    CheckTypeModuleUsage(
                        rootComponentType, rootComponent.Type,
                        document.Name, root.Name, "组件", enabledModuleIds, result);
                }
            }

            foreach (var node in EnumerateNodes(document.Root))
            {
                Type? nodeType = SceneBuilder.ResolveNodeType(node.NodeType);
                CheckTypeModuleUsage(nodeType, node.NodeType, document.Name, node.Name, "节点",
                    enabledModuleIds, result);
                ScanHost(node.NodeType, node.Properties, node.Name, document.Name, assets, referenced, result,
                    nodeType);

                // ★ 模板引用：TemplateAsset 不是 [SceneProperty]，属性扫描看不到它。
                //   漏了这一段 ⇒ 打包按引用闭包裁剪时会把它剪掉 ⇒ F5 后实例全变"模板缺失"占位。
                if (node.IsTemplateRoot && !string.IsNullOrWhiteSpace(node.TemplateAsset))
                {
                    string templateName = node.TemplateAsset!;
                    if (assets.ContainsKey(templateName))
                    {
                        if (referenced.Add(templateName))
                        {
                            result.References.Add(new AssetReference(
                                document.Name, node.Name, node.NodeType ?? string.Empty,
                                "TemplateAsset", ScenePropertyAssetType.None, templateName));
                        }
                    }
                    else
                    {
                        result.Errors.Add(
                            $"[Preflight] 模板缺失：{document.Name}/{node.Name} → 《{templateName}》" +
                            "（构建产物里该实例会退化为占位；请刷新资产目录并保存工程）");
                    }
                }

                foreach (var component in node.Components)
                {
                    if (registry == null)
                    {
                        result.Warnings.Add($"[Preflight] 未提供组件注册表，跳过 {document.Name}/{node.Name} 的组件资产引用扫描。");
                        CheckTypeModuleUsage(TryResolveComponentType(component.Type, registry), component.Type,
                            document.Name, node.Name, "组件", enabledModuleIds, result);
                        continue;
                    }
                    var type = registry.Resolve(component.Type);
                    if (type == null)
                    {
                        result.Warnings.Add($"[Preflight] 未知组件类型：{document.Name}/{node.Name} → {component.Type}");
                        // 注册表未收录也仍按已加载程序集判断是否来自未启用模块（禁用模块必须阻断，而不只是“未知”警告）。
                        CheckTypeModuleUsage(TryResolveComponentType(component.Type, registry), component.Type,
                            document.Name, node.Name, "组件", enabledModuleIds, result);
                        continue;
                    }
                    CheckTypeModuleUsage(type, component.Type, document.Name, node.Name, "组件",
                        enabledModuleIds, result);
                    ScanHost(component.Type, component.Properties, node.Name, document.Name,
                        assets, referenced, result, type);
                }
            }
        }

        /// <summary>
        /// 解析组件类型用于“未启用模块使用”检查：优先用注册表；注册表没有时回退已加载程序集
        /// （Editor 进程引用了全部模块，模块程序集通常已加载；这样即使注册表只含部分模块也能识别禁用模块）。
        /// </summary>
        private static Type? TryResolveComponentType(string? typeName, SceneComponentRegistry? registry)
        {
            if (string.IsNullOrWhiteSpace(typeName)) return null;
            Type? resolved = registry?.Resolve(typeName);
            if (resolved != null) return resolved;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    Type? found = assembly.GetType(typeName, throwOnError: false);
                    if (found != null) return found;
                }
                catch { /* 动态程序集 / 反射异常：跳过 */ }
            }
            return null;
        }

        /// <summary>
        /// 显式模块配置下，检查场景里的节点/组件类型是否属于未启用模块；legacy(null) 时直接放行。
        /// 类型按程序集简单名映射到 <see cref="EngineModuleCatalog"/>（基础设施/无关程序集返回 null → 放行）。
        /// </summary>
        private static void CheckTypeModuleUsage(
            Type? type,
            string? typeName,
            string sceneName,
            string nodeName,
            string role,
            HashSet<string>? enabledModuleIds,
            BuildPreflightResult result)
        {
            if (enabledModuleIds == null || type == null) return;
            var module = EngineModuleCatalog.FindByAssemblyName(type.Assembly.GetName().Name);
            if (module == null || enabledModuleIds.Contains(module.Id)) return;
            result.Errors.Add(
                $"[Preflight] {role}使用了未启用的引擎模块：{sceneName}/{nodeName} → {typeName ?? type.FullName}" +
                $"（模块「{module.DisplayName}」/{module.Id}）。" +
                "请在该工程的模块配置中启用此模块，或移除对应节点/组件后再构建。");
        }

        private static IEnumerable<SceneNodeData> EnumerateNodes(SceneNodeData root)
        {
            if (root == null) yield break;
            foreach (var child in root.Children)
            {
                yield return child;
                foreach (var descendant in EnumerateNodes(child)) yield return descendant;
            }
        }

        private static void ScanHost(
            string? hostTypeName,
            IDictionary<string, JsonElement?> properties,
            string nodeName,
            string sceneName,
            IReadOnlyDictionary<string, AssetManifestEntry> assets,
            HashSet<string> referenced,
            BuildPreflightResult result,
            Type? resolvedType = null)
        {
            if (string.IsNullOrWhiteSpace(hostTypeName) || properties.Count == 0) return;
            Type? type = resolvedType;
            if (type == null && StoneEngine.SceneAssets.SceneBuilder.ResolveNodeType(hostTypeName) is { } nodeType)
                type = nodeType;
            if (type == null) return;

            foreach (var info in ScenePropertyReflection.GetProperties(type))
            {
                if (!properties.TryGetValue(info.Name, out var json) || json == null) continue;

                // —— 标量 / 字符串型资产引用（既有通路）——
                if (json.Value.ValueKind == JsonValueKind.String)
                {
                    if (!IsAssetKind(info.AssetType)) continue;
                    string? name = json.Value.GetString();
                    if (!IsScannableAssetName(name)) continue;

                    AddAssetReference(name!, sceneName, nodeName, hostTypeName, info.Name, info.AssetType,
                        assets, referenced, result);
                    continue;
                }

                // —— 容器 / 嵌套对象内的资产引用（M3：粒子发射器列表等）——
                //   属性类型是 List<T>/T[]/嵌套对象时，逐层下钻；嵌套成员的 [SceneProperty(AssetType)]
                //   就是"这个字段是资源引用"的唯一事实来源，与顶层同一套契约。
                if (json.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
                {
                    Type core = Nullable.GetUnderlyingType(info.PropertyType) ?? info.PropertyType;
                    if (ScenePropertyReflection.IsScalarLike(core)) continue;
                    ScanNestedAssets(info.PropertyType, json.Value, info.Name,
                        sceneName, nodeName, hostTypeName, assets, referenced, result, 0);
                }
            }
        }

        /// <summary>
        /// 是否属于需要做"资产存在性"检查的引用类型（脚本/回调这类非资产字段排除）。
        /// <para>
        /// AI 资产 <see cref="ScenePropertyAssetType.NavGrid"/>（<c>.ainav</c>）与
        /// <see cref="ScenePropertyAssetType.AIStateMachine"/>（<c>.aifsm</c>）由 AI 组件上的
        /// <c>[SceneProperty(AssetType=…)]</c> 自动纳入：<see cref="ScanHost"/> 反射组件属性 →
        /// 本判据放行 → 检查 <c>assets.json</c> 是否登记（缺失记 error）。前提是
        /// <see cref="PlayBuildRequest.Registry"/> 已扫描 StoneEngine.AI 程序集
        /// （<see cref="HeadlessBuild.CreateRegistry"/> 与编辑器 <c>Registry</c> 均已包含）。
        /// </para>
        /// </summary>
        private static bool IsAssetKind(ScenePropertyAssetType assetType)
            => assetType != ScenePropertyAssetType.None &&
               assetType != ScenePropertyAssetType.Script &&
               assetType != ScenePropertyAssetType.TimerCallback &&
               assetType != ScenePropertyAssetType.EventCallback;

        /// <summary>资源名是否值得扫描（空 / res: 内置资源 / 内置前缀不查 assets.json）。</summary>
        private static bool IsScannableAssetName(string? name)
            => !string.IsNullOrWhiteSpace(name) &&
               !name.StartsWith("res:", StringComparison.OrdinalIgnoreCase) &&
               !name.StartsWith("内置", StringComparison.Ordinal);

        /// <summary>登记一条引用并检查 assets.json（缺失：Shader 记 warning，其余记 error）。</summary>
        private static void AddAssetReference(
            string name,
            string sceneName,
            string nodeName,
            string hostTypeName,
            string propertyPath,
            ScenePropertyAssetType assetType,
            IReadOnlyDictionary<string, AssetManifestEntry> assets,
            HashSet<string> referenced,
            BuildPreflightResult result)
        {
            referenced.Add(name);
            result.References.Add(new AssetReference(sceneName, nodeName, hostTypeName,
                propertyPath, assetType, name));

            if (assets.ContainsKey(name)) return;
            string message = $"[Preflight] 资产引用缺失：{sceneName}/{nodeName}.{propertyPath} → 《{name}》" +
                             $"（{assetType}，assets.json 无此名称）";
            // AtlasAsset 是「编辑器导入来源」：运行时只消费已烘焙的 SourceRects ⇒ 缺失不阻断构建。
            bool optionalEditorAtlas = assetType == ScenePropertyAssetType.Sepa
                && propertyPath.EndsWith(".AtlasAsset", StringComparison.Ordinal);
            if (assetType == ScenePropertyAssetType.Shader)
                result.Warnings.Add(message + "；运行时将回退为内置 shader。");
            else if (optionalEditorAtlas)
                result.Warnings.Add(message + "；运行时使用已烘焙的图集区域（SourceRects），可忽略。");
            else
                result.Errors.Add(message);
        }

        /// <summary>
        /// 递归扫描容器/嵌套对象 JSON 内的资产引用。
        /// <para>
        /// 与顶层 <see cref="ScanHost"/> 共用同一份 <c>[SceneProperty(AssetType)]</c> 元数据：
        /// 例：<c>ParticleSystem.EmitterData</c> 是 <c>List&lt;ParticleEmitterData&gt;</c>，
        /// 元素上的 <c>TextureUri</c> 标注为 Texture ⇒ 报告路径 <c>EmitterData[0].TextureUri</c>。
        /// 深度上限防止异常文档导致无限递归。
        /// </para>
        /// </summary>
        private static void ScanNestedAssets(
            Type declaredType,
            JsonElement element,
            string path,
            string sceneName,
            string nodeName,
            string hostTypeName,
            IReadOnlyDictionary<string, AssetManifestEntry> assets,
            HashSet<string> referenced,
            BuildPreflightResult result,
            int depth)
        {
            if (depth > 4) return;
            Type core = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
            Type? elementType = null;
            if (core.IsArray)
            {
                elementType = core.GetElementType();
            }
            else if (core.IsGenericType)
            {
                Type def = core.GetGenericTypeDefinition();
                if (def == typeof(List<>) || def == typeof(IList<>) ||
                    def == typeof(IReadOnlyList<>) || def == typeof(IEnumerable<>) ||
                    def == typeof(ICollection<>))
                {
                    elementType = core.GetGenericArguments()[0];
                }
            }

            if (elementType != null)
            {
                if (element.ValueKind != JsonValueKind.Array) return;
                int index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    ScanNestedAssets(elementType, item, $"{path}[{index}]",
                        sceneName, nodeName, hostTypeName, assets, referenced, result, depth + 1);
                    index++;
                }
                return;
            }

            if (element.ValueKind != JsonValueKind.Object) return;
            var members = ScenePropertyReflection.GetProperties(core)
                .ToDictionary(p => p.Name, StringComparer.Ordinal);
            if (members.Count == 0) return;

            foreach (var property in element.EnumerateObject())
            {
                if (!members.TryGetValue(property.Name, out var member)) continue;
                string childPath = $"{path}.{property.Name}";
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    if (!IsAssetKind(member.AssetType)) continue;
                    string? name = property.Value.GetString();
                    if (!IsScannableAssetName(name)) continue;
                    AddAssetReference(name!, sceneName, nodeName, hostTypeName, childPath,
                        member.AssetType, assets, referenced, result);
                    continue;
                }

                if (property.Value.ValueKind is not (JsonValueKind.Array or JsonValueKind.Object)) continue;
                Type memberCore = Nullable.GetUnderlyingType(member.PropertyType) ?? member.PropertyType;
                if (ScenePropertyReflection.IsScalarLike(memberCore)) continue;
                ScanNestedAssets(member.PropertyType, property.Value, childPath,
                    sceneName, nodeName, hostTypeName, assets, referenced, result, depth + 1);
            }
        }

        /// <summary>
        /// 解析真正的工程根（<c>.smgproj</c> 所在目录）。
        /// <para>
        /// 优先用 <see cref="PlayBuildRequest.SourceProjectPath"/>（最可靠）；
        /// 缺失时按 <c>&lt;Root&gt;/Data/Content</c> 的约定向上退两级。
        /// <b>绝不能只退一级</b> —— 那会得到 <c>Data</c>，导致工程根下的
        /// <c>CSharpProject-NET8.0/Scripts</c> 被误判为"越界"。
        /// </para>
        /// </summary>
        private static string ResolveProjectRoot(PlayBuildRequest request)
        {
            if (!string.IsNullOrWhiteSpace(request.SourceProjectPath))
            {
                try
                {
                    string? dir = Path.GetDirectoryName(Path.GetFullPath(request.SourceProjectPath));
                    if (!string.IsNullOrEmpty(dir)) return dir;
                }
                catch { /* 落到下面的回退 */ }
            }

            try
            {
                string content = Path.GetFullPath(request.ContentDirectory)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string? data = Path.GetDirectoryName(content);
                string? root = string.IsNullOrEmpty(data) ? null : Path.GetDirectoryName(data);
                return root ?? data ?? content;
            }
            catch
            {
                return request.ContentDirectory;
            }
        }

        private static void ScanScripts(string scriptsDirectory, BuildPreflightResult result, string projectRoot,
            ScriptReferenceScope scriptScope)
        {
            if (string.IsNullOrWhiteSpace(scriptsDirectory) || !Directory.Exists(scriptsDirectory)) return;
            // ★ 脚本源码白名单：整个脚本目录必须在工程根内（防 junction/配置指向外部目录）。
            if (!IsPathInside(projectRoot, scriptsDirectory))
            {
                result.Errors.Add($"[Preflight] 脚本目录越界（必须位于工程根内）：{scriptsDirectory}（工程根={projectRoot}）");
                return;
            }
            var files = Directory.EnumerateFiles(scriptsDirectory, "*.cs", SearchOption.AllDirectories)
                .Where(path => IsPathInside(projectRoot, path))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList();
            int outsideScripts = Directory.EnumerateFiles(scriptsDirectory, "*.cs", SearchOption.AllDirectories)
                .Count(path => !IsPathInside(projectRoot, path));
            if (outsideScripts > 0)
                result.Errors.Add($"[Preflight] 有 {outsideScripts} 个脚本文件位于工程根之外（已忽略并报错）");
            result.ScriptCount = files.Count;
            if (files.Count == 0) return;

            try
            {
                // 显式传入模块 scope：预检只允许引用启用模块的程序集，避免 Editor 进程内全量 DLL 造成
                // “预检通过、Player 运行期缺模块 DLL 编译失败”的分叉。legacy(null) = catalog 全模块（基础+全部模块）。
                var compilation = new ScriptCompiler().Compile(files, scriptScope);
                if (compilation.Success) return;
                foreach (var error in compilation.Errors)
                    result.Errors.Add($"[Preflight] 脚本编译失败：{error.File}({error.Line},{error.Column}) " +
                                      $"{error.ErrorCode} {error.Message}");
            }
            catch (Exception ex)
            {
                result.Errors.Add($"[Preflight] 脚本编译异常：{ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
