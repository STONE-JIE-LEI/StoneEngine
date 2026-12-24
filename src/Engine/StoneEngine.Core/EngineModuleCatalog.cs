using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Core
{
    /// <summary>引擎功能模块的稳定 ID（持久化到 .smgproj / game.json，不要改）。</summary>
    public static class EngineModuleIds
    {
        public const string Rendering = "rendering";
        public const string Script = "script";
        public const string Resources = "resources";
        public const string Audio = "audio";
        public const string Video = "video";
        public const string Physics = "physics";
        public const string Animation = "animation";
        public const string Skeletal = "skeletal";
        public const string Particles = "particles";
        public const string Triggers = "triggers";
        public const string Tilemap = "tilemap";
        public const string Gui = "gui";
        public const string Ai = "ai";
        public const string Save = "save";
    }

    /// <summary>一个引擎功能模块的定义。ID 是稳定持久化键，显示名/说明可改。</summary>
    public sealed record EngineModuleDefinition(
        string Id,
        string DisplayName,
        string Description,
        string Category,
        string AssemblyName,
        bool Required,
        string RequiredReason = "",
        IReadOnlyList<string>? Dependencies = null,
        IReadOnlyList<string>? ScriptExtraAssemblies = null)
    {
        /// <summary>脚本工程引用该模块时需要直接引用的仓库内 csproj 相对路径。</summary>
        public string ProjectRelativePath => "src\\Engine\\" + AssemblyName + "\\" + AssemblyName + ".csproj";

        /// <summary>模块之间的可选依赖（必要/基础设施依赖不在此列，恒定存在）。</summary>
        public IReadOnlyList<string> RequiredDependencies => Dependencies ?? Array.Empty<string>();

        /// <summary>脚本引用该模块时还需放行的第三方程序集（例如 Physics 的 Aether.Physics2D）。</summary>
        public IReadOnlyList<string> ExtraScriptAssemblies => ScriptExtraAssemblies ?? Array.Empty<string>();
    }

    /// <summary>
    /// 引擎功能模块唯一清单：需要模块（渲染/脚本/资源管理）始终启用，其余模块可选。
    /// <para>
    /// 基础设施（Utils/Core/StoneEngine 宿主/SceneAssets/Runtime/Imgui 等）不在此清单中：
    /// 它们是引擎底座，始终随宿主存在，不算用户可选功能模块。
    /// </para>
    /// </summary>
    public static class EngineModuleCatalog
    {
        /// <summary>清单版本；修改模块/依赖/脚本程序集映射时递增，用于工程迁移与构建缓存签名。</summary>
        public const int CatalogVersion = 4;

        public static IReadOnlyList<EngineModuleDefinition> All { get; } = new List<EngineModuleDefinition>
        {
            new(EngineModuleIds.Rendering, "渲染", "渲染管线、相机、精灵/文本/画布、灯光、后处理与渲染目标。", "核心",
                "StoneEngine.Rendering", true,
                "渲染是所有场景显示与视口预览的基础，必要模块不能禁用。"),
            new(EngineModuleIds.Script, "脚本", "运行时 C# 脚本编译、热重载与脚本组件 API。", "核心",
                "StoneEngine.Script", true,
                "脚本宿主是玩法逻辑入口，必要模块不能禁用。"),
            new(EngineModuleIds.Resources, "资源管理", "资源清单、按名加载、缓存与资源类型加载器。", "核心",
                "StoneEngine.Resources", true,
                "所有纹理、字体、音频、场景资产都通过资源管理加载，必要模块不能禁用。"),
            new(EngineModuleIds.Audio, "音频", "AudioSource / MusicPlayer / AudioListener 与 WAV/OGG/MP3 解码。", "表现增强",
                "StoneEngine.Audio", false, "", null, null),
            new(EngineModuleIds.Video, "视频", "统一入口 MediaPlayer（视频+AudioSource 音频合一，VideoPlayer 为抽象基类）、FFmpeg 音视频解码与加载器：实时帧纹理可着色器采样。", "表现增强",
                "StoneEngine.Video", false, "", new[] { EngineModuleIds.Audio }),
            new(EngineModuleIds.Physics, "物理", "RigidBody2D、碰撞体/传感器、射线与像素-米物理世界。", "玩法系统",
                "StoneEngine.Physics", false, "", null,
                new[] { "Aether.Physics2D" }),
            new(EngineModuleIds.Animation, "动画", "Animator、剪辑播放、动画状态机、Tween 与属性轨道。", "表现增强",
                "StoneEngine.Animation", false),
            new(EngineModuleIds.Skeletal, "骨骼动画", "SkeletonRenderer、多轨骨骼动画状态、IK/变换/路径/物理约束、蒙皮网格与批量渲染。", "表现增强",
                "StoneEngine.Skeletal", false, "", new[] { EngineModuleIds.Animation }),
            new(EngineModuleIds.Particles, "粒子", "粒子发射器、预设、渐变曲线与粒子渲染/存档参与者。", "表现增强",
                "StoneEngine.Particles", false),
            new(EngineModuleIds.Triggers, "触发器", "Trigger / TriggerSystem 与进入/停留/退出事件回调。", "玩法系统",
                "StoneEngine.Triggers", false),
            new(EngineModuleIds.Tilemap, "瓦片地图", "TileMap / 分块流式瓦片、瓦片编辑器绑定与物理/触发回调。", "玩法系统",
                "StoneEngine.Tilemap", false, "", new[] { EngineModuleIds.Physics, EngineModuleIds.Triggers }),
            new(EngineModuleIds.Gui, "界面（GUI）", "运行时 UI 控件树、Desktop、主题、布局与 UI 编辑器。", "表现增强",
                "StoneEngine.GUI", false),
            new(EngineModuleIds.Ai, "人工智能", "寻路、感知、追击、AI 状态机与行为树。", "玩法系统",
                "StoneEngine.AI", false, "", new[] { EngineModuleIds.Tilemap }),
            new(EngineModuleIds.Save, "存档", "多槽位存档/读档、缩略图、版本迁移与各模块存档参与者。", "持久化",
                "StoneEngine.Save", false, "",
                new[]
                {
                    EngineModuleIds.Audio, EngineModuleIds.Animation, EngineModuleIds.Particles,
                    EngineModuleIds.Physics, EngineModuleIds.Tilemap, EngineModuleIds.Triggers,
                    // P3a-1（Q2 推荐 A 方案）：save 启用 → 自动拉入 skeletal（Save 静态引用 Skeletal 参与者清单；不反向依赖）。
                    EngineModuleIds.Skeletal,
                }),
        };

        private static readonly Dictionary<string, EngineModuleDefinition> ById =
            All.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

        public static IReadOnlyList<string> RequiredIds { get; } =
            All.Where(m => m.Required).Select(m => m.Id).ToArray();

        public static IReadOnlyList<string> OptionalIds { get; } =
            All.Where(m => !m.Required).Select(m => m.Id).ToArray();

        public static IReadOnlyList<string> AllIds { get; } = All.Select(m => m.Id).ToArray();

        /// <summary>脚本可始终使用的引擎底座程序集（不含模块程序集）。</summary>
        public static IReadOnlyList<string> ScriptBaseAssemblies { get; } = new[]
        {
            "StoneEngine", "StoneEngine.Core", "StoneEngine.Utils",
        };

        public static EngineModuleDefinition? Find(string? id)
            => id != null && ById.TryGetValue(id, out var def) ? def : null;

        public static bool IsKnown(string? id) => id != null && ById.ContainsKey(id);

        /// <summary>仅必要模块的启用列表（稳定顺序）。</summary>
        public static IReadOnlyList<string> RequiredOnly()
            => All.Where(m => m.Required).Select(m => m.Id).ToArray();

        /// <summary>
        /// 展开成有效的启用集合：始终加入必要模块，并递归补齐模块依赖。
        /// 未知 ID 会被忽略（校验请用 <see cref="Validate"/>）。
        /// null 语义 = 旧工程缺省启用全部模块。
        /// </summary>
        public static IReadOnlyList<string> ResolveEnabled(IEnumerable<string>? enabled)
        {
            if (enabled == null)
                return AllIds;

            var explicitSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in enabled)
                if (IsKnown(id)) explicitSet.Add(ToCanonicalId(id));

            var closure = new HashSet<string>(explicitSet, StringComparer.OrdinalIgnoreCase);
            foreach (string id in RequiredIds) closure.Add(id);

            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (string id in closure.ToArray())
                {
                    if (Find(id) is not { } def) continue;
                    foreach (string dep in def.RequiredDependencies)
                        if (IsKnown(dep) && closure.Add(dep)) changed = true;
                }
            }

            return All.Where(m => closure.Contains(m.Id)).Select(m => m.Id).ToArray();
        }

        /// <summary>校验一个显式启用列表（null=旧工程全量，视为合法）。</summary>
        public static List<string> Validate(IEnumerable<string>? enabled)
        {
            var errors = new List<string>();
            if (enabled == null) return errors;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in enabled)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    errors.Add("模块列表中包含空 ID。");
                    continue;
                }
                if (!IsKnown(raw))
                {
                    errors.Add($"未知引擎模块：{raw}");
                    continue;
                }
                if (!seen.Add(ToCanonicalId(raw)))
                    errors.Add($"模块重复：{raw}");
            }

            foreach (string required in RequiredIds)
                if (!seen.Contains(required))
                    errors.Add($"缺少必要模块：{Find(required)!.DisplayName}（{required}）");

            foreach (string id in seen)
            {
                if (Find(id) is not { } def) continue;
                foreach (string dep in def.RequiredDependencies)
                {
                    if (!seen.Contains(dep))
                    {
                        string depName = Find(dep)?.DisplayName ?? dep;
                        errors.Add($"「{def.DisplayName}」依赖未启用的「{depName}」（{dep}）。");
                    }
                }
            }
            return errors;
        }

        /// <summary>直接依赖指定模块的可选模块（用于取消被依赖项时级联处理）。</summary>
        public static IReadOnlyList<string> GetDirectDependents(string moduleId)
            => All.Where(m => m.RequiredDependencies.Contains(moduleId, StringComparer.OrdinalIgnoreCase))
                  .Select(m => m.Id).ToArray();

        /// <summary>
        /// 脚本运行时（Roslyn）与生成脚本 csproj 使用的引擎程序集集合：
        /// 基础底座 + 有效启用模块（默认顺序稳定）。不包含 SceneAssets/Runtime/ImGui/Editor 等基础设施。
        /// </summary>
        public static IReadOnlyList<string> GetScriptAssemblies(IEnumerable<string>? enabled)
        {
            var effective = new HashSet<string>(ResolveEnabled(enabled), StringComparer.OrdinalIgnoreCase);
            var names = new List<string>(ScriptBaseAssemblies);
            foreach (var module in All)
            {
                if (!effective.Contains(module.Id)) continue;
                if (names.Contains(module.AssemblyName, StringComparer.OrdinalIgnoreCase)) continue;
                names.Add(module.AssemblyName);
            }
            return names;
        }

        /// <summary>启用模块公开 API 还可能引用的第三方程序集（脚本 Roslyn 引用集需要同步）。</summary>
        public static IReadOnlyList<string> GetScriptExtraAssemblies(IEnumerable<string>? enabled)
        {
            var effective = new HashSet<string>(ResolveEnabled(enabled), StringComparer.OrdinalIgnoreCase);
            var names = new List<string>();
            foreach (var module in All)
            {
                if (!effective.Contains(module.Id)) continue;
                foreach (string name in module.ExtraScriptAssemblies)
                    if (!names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
            }
            return names;
        }

        /// <summary>按程序集简单名反查模块（用于预检/校验：场景出现的类型是否来自被禁用的模块）。</summary>
        public static EngineModuleDefinition? FindByAssemblyName(string? assemblyName)
        {
            if (string.IsNullOrWhiteSpace(assemblyName)) return null;
            return All.FirstOrDefault(m =>
                string.Equals(m.AssemblyName, assemblyName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>构建缓存指纹使用的模块签名；null=旧工程全量。</summary>
        public static string GetSignature(IEnumerable<string>? enabled)
        {
            if (enabled == null) return "legacy";
            var effective = ResolveEnabled(enabled);
            return "v" + CatalogVersion + ":" + string.Join(",", effective);
        }

        private static string ToCanonicalId(string id)
            => ById.TryGetValue(id, out var def) ? def.Id : id;
    }
}
