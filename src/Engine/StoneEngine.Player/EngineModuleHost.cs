using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using StoneEngine.Core;
using StoneEngine.Modules;
using StoneEngine.Runtime;
using StoneEngine.SceneAssets;
using StoneEngine.Script.Sandbox;

namespace StoneEngine.Player
{
    /// <summary>一次模块加载的结果（错误 → Player 明确失败并退出；警告 → 继续运行）。</summary>
    internal sealed class EngineModuleLoadResult
    {
        public List<string> Errors { get; } = new();
        public List<string> Warnings { get; } = new();
        public List<string> EnabledIds { get; } = new();
        public List<string> LoadedOptionalModuleIds { get; } = new();
        public bool Legacy { get; set; }
        public bool Ok => Errors.Count == 0;
    }

    /// <summary>
    /// Player 的动态模块宿主：按 <c>game.json</c> 的 <c>manifest.EnabledModules</c> 从
    /// <see cref="AppContext.BaseDirectory"/> 按需 <see cref="Assembly.LoadFrom(string)"/> 可选模块程序集。
    /// <para>
    /// 背景（task-8 集成决策）：Player 是“全量宿主”——csproj 仍引用全部模块以保证 PlayerHost/发布目录
    /// 原始输出包含全部 DLL（构建 staging 再按工程模块配置裁剪）。但运行时<b>只加载启用模块</b>：
    /// 未启用/被裁剪的 DLL 不触发程序集加载，其 <c>[ModuleInitializer]</c> 不会注册到
    /// <see cref="EngineModuleRegistry"/>，因此也不会注册服务、不会收到场景/Tick 钩子。
    /// </para>
    /// <para>
    /// 语义：
    /// <list type="bullet">
    /// <item><c>EnabledModules == null</c>（旧 game.json / 旧工程）= legacy 全量：加载全部可选模块 DLL；
    /// 个别可选 DLL 缺失时仅告警（旧宿主/直接 bin 目录兼容）。</item>
    /// <item>显式列表：先按 <see cref="EngineModuleCatalog"/> 校验；未知/空/重复 = 致命错误；
    /// 缺少必要模块或依赖 = 告警并按 catalog 闭包自动补全（规范化写回内存 manifest）。
    /// 已启用的可选模块必须有对应 DLL 且成功自注册，否则致命错误。</item>
    /// </list>
    /// </para>
    /// </summary>
    internal static class EngineModuleHost
    {
        /// <summary>按 manifest 启用配置加载可选模块程序集；返回结果（不抛异常，错误见 <see cref="EngineModuleLoadResult.Errors"/>）。</summary>
        public static EngineModuleLoadResult Load(GameProjectManifest manifest)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            var result = new EngineModuleLoadResult();
            bool legacy = manifest.EnabledModules == null;
            result.Legacy = legacy;

            List<string> effective;
            if (legacy)
            {
                effective = EngineModuleCatalog.AllIds.ToList();
            }
            else
            {
                List<string> declared = manifest.EnabledModules!;
                List<string> validation = EngineModuleCatalog.Validate(declared);
                var blocking = new List<string>();
                foreach (string error in validation)
                {
                    if (error.Contains("未知引擎模块", StringComparison.Ordinal)
                        || error.Contains("空 ID", StringComparison.Ordinal)
                        || error.Contains("模块重复", StringComparison.Ordinal))
                    {
                        blocking.Add(error);
                    }
                }
                if (blocking.Count > 0)
                {
                    foreach (string error in blocking)
                        result.Errors.Add("game.json EnabledModules：" + error);
                    return result;
                }

                effective = EngineModuleCatalog.ResolveEnabled(declared).ToList();
                if (validation.Count > 0)
                {
                    result.Warnings.Add("game.json EnabledModules 缺少必要模块或依赖，已按模块目录自动补全：" +
                                        string.Join("；", validation));
                }
                // 规范化（补齐必要模块/依赖闭包）写回内存中的 manifest，供后续脚本引用范围、组件扫描、校验一致使用。
                manifest.EnabledModules = effective;
            }
            result.EnabledIds.AddRange(effective);

            string baseDir = AppContext.BaseDirectory;
            var enabled = new HashSet<string>(effective, StringComparer.OrdinalIgnoreCase);

            // 按 catalog 顺序加载：audio → physics → animation → particles → triggers → tilemap → gui → ai → save，
            // 天然满足模块依赖先于依赖方（save 依赖的模块都在其前面）。
            foreach (EngineModuleDefinition def in EngineModuleCatalog.All)
            {
                if (def.Required || !enabled.Contains(def.Id)) continue;

                if (EngineModuleRegistry.Has(def.Id))
                {
                    // 已由其它已启用模块的 Program 集依赖加载带入（ModuleInitializer 已执行），无需再 LoadFrom。
                    result.LoadedOptionalModuleIds.Add(def.Id);
                    continue;
                }

                string dllPath = Path.Combine(baseDir, def.AssemblyName + ".dll");
                if (!File.Exists(dllPath))
                {
                    if (legacy)
                    {
                        result.Warnings.Add($"legacy 全量宿主缺少可选模块 DLL，按未加载处理：{def.DisplayName}（{def.Id}）→ {dllPath}");
                        continue;
                    }
                    result.Errors.Add($"缺少已启用模块 DLL：{def.DisplayName}（{def.Id}）→ 期望 {dllPath}");
                    continue;
                }

                try
                {
                    Assembly assembly = Assembly.LoadFrom(dllPath);
                    // 确保模块初始化器已执行（LoadFrom 通常已触发；显式调用幂等，兼容不同加载时机）。
                    RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
                    result.LoadedOptionalModuleIds.Add(def.Id);
                    if (!EngineModuleRegistry.Has(def.Id))
                    {
                        result.Errors.Add($"模块程序集 {def.AssemblyName} 已加载，但未向 EngineModuleRegistry 注册 " +
                                          $"Id={def.Id} 的 IEngineModule（缺少 [ModuleInitializer] 或注册失败）。");
                    }
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"加载模块 {def.DisplayName}（{def.Id}）失败：" +
                                      $"{ex.GetType().Name}: {ex.Message}");
                }
            }

            // 显式清单：确认每个已启用可选模块都已就绪（非 legacy 时缺 DLL/未注册均致命，避免静默丢功能）。
            if (!legacy)
            {
                foreach (string id in effective)
                {
                    EngineModuleDefinition? def = EngineModuleCatalog.Find(id);
                    if (def == null || def.Required) continue;
                    if (EngineModuleRegistry.Has(id)) continue;
                    bool alreadyReported = result.Errors.Any(e =>
                        e.Contains(def.AssemblyName, StringComparison.OrdinalIgnoreCase) ||
                        e.Contains("（" + def.Id + "）", StringComparison.OrdinalIgnoreCase));
                    if (!alreadyReported)
                    {
                        result.Errors.Add($"已启用模块未就绪：{def.DisplayName}（{def.Id}）→ " +
                                          $"期望 {def.AssemblyName}.dll 已加载并注册 IEngineModule。");
                    }
                }
            }

            // 隔离性检查：注册表里出现未启用模块 = 有代码提前加载了被禁用 DLL（会导致其服务/钩子仍生效）。
            foreach (IEngineModule module in EngineModuleRegistry.Modules)
            {
                if (!enabled.Contains(module.Id))
                {
                    result.Errors.Add($"检测到未启用模块被加载并注册：{module.Id}（禁用模块应保持未加载；" +
                                      "请检查是否有代码扫描/加载了目录内全部 StoneEngine*.dll）。");
                }
            }

            // 显式清单：脚本运行时引用集所需程序集（含 Physics → Aether.Physics2D 等额外依赖）必须可解析。
            if (!legacy && result.Ok)
            {
                ScriptReferenceScope scope = ScriptReferenceScope.FromEnabledModules(effective);
                foreach (string missing in ScriptReferencePolicy.FindMissingScriptAssemblies(scope))
                {
                    result.Errors.Add($"已启用模块引用的程序集缺失：{missing}（请确认构建输出完整或重新构建 Player 包）。");
                }
            }

            // ★ 显式清单：给 SceneBuilder 装程序集白名单。全量宿主目录里可能仍残留未启用/已裁剪外的模块 DLL，
            //   而 SceneBuilder.EnsureEngineAssembliesLoaded / ResolveNodeType / EnumerateNodeTypes 默认会扫描
            //   并 Assembly.Load 目录内全部 StoneEngine*.dll，导致未启用模块被加载（甚至其节点类型被实例化、
            //   [ModuleInitializer] 自注册）。白名单按 catalog 只放行基础设施 + 已启用模块程序集。
            //   legacy 全量不设置（null = 旧行为，允许全部）。
            if (!legacy)
            {
                var allowed = new HashSet<string>(enabled, StringComparer.OrdinalIgnoreCase);
                SceneBuilder.EngineAssemblyAllowlist = assemblyName =>
                {
                    if (string.IsNullOrWhiteSpace(assemblyName)) return true;
                    EngineModuleDefinition? def = EngineModuleCatalog.FindByAssemblyName(assemblyName);
                    return def == null || allowed.Contains(def.Id);
                };
            }
            else
            {
                // legacy 全量：清掉可能残留的白名单，恢复旧行为（允许全部引擎程序集参与节点解析）。
                SceneBuilder.EngineAssemblyAllowlist = null;
            }

            return result;
        }
    }
}
