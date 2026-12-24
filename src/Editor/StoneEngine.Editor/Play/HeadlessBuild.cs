using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using StoneEngine.Animation;
using StoneEngine.AI;
using StoneEngine.Audio;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Data;
using StoneEngine.Nodes;
using StoneEngine.Particles;
using StoneEngine.Physics;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Runtime;
using StoneEngine.Script.API;
using StoneEngine.SceneAssets;
using StoneEngine.Tilemap.Functional;
using StoneEngine.Triggers;
using StoneEngine.Video;

namespace StoneEngine.Editor.Play
{
    /// <summary>
    /// 无头构建入口：<c>StoneEngine.Editor.exe --build &lt;工程&gt; [--config Debug|Release] [--profile 名称]</c>。
    /// <para>
    /// 与 F5 共用 <see cref="PlayBuildService"/>，但不启动编辑器窗口/游戏循环：适合 CI、命令行复验、
    /// 以及“构建成功后再用 Player --validate/--smoke”这种外部脚本。
    /// </para>
    /// <para>输出约定：逐行 <c>[构建] …</c>；最后一行 <c>HEADLESS_BUILD_PASS</c> 或 <c>HEADLESS_BUILD_FAIL</c>；
    /// 退出码 0 = 成功、1 = 构建失败、2 = 参数/异常。</para>
    /// </summary>
    public static class HeadlessBuild
    {
        /// <summary>解析参数并执行构建，返回进程退出码。</summary>
        /// <param name="target">工程目录或 <c>.smgproj</c> 路径。</param>
        /// <param name="configuration">Debug / Release（空 = 编辑器构建配置）。</param>
        /// <param name="profileName">构建配置名（空 = 工程当前激活配置）。</param>
        public static int Run(string? target, string? configuration = null, string? profileName = null)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(target))
                {
                    Console.Error.WriteLine("[构建] 缺少工程路径。用法：--build <工程目录或 .smgproj> [--config Debug|Release] [--profile 名称]");
                    Console.WriteLine("HEADLESS_BUILD_FAIL");
                    return 2;
                }

                string projectFile = ResolveProjectFile(target!);
                EditorProject project;
                try
                {
                    project = EditorProject.Load(projectFile);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[构建] 工程读取失败：{ex.GetType().Name}: {ex.Message}");
                    Console.WriteLine("HEADLESS_BUILD_FAIL");
                    return 2;
                }

                // MSDF 子集图集：工程启用了 MSDF 时，构建前检查字符集是否过期。
                //   默认只告警（生成依赖 Node 工具，不能假设 CI 有）；
                //   设 STONE_MSDF_AUTO=1 则自动重新生成（失败只告警，不阻断构建）。
                if (MsdfSubsetService.IsEnabled(project) && MsdfSubsetService.IsStale(project, out string staleReason))
                {
                    string auto = Environment.GetEnvironmentVariable("STONE_MSDF_AUTO") ?? string.Empty;
                    if (auto == "1")
                    {
                        string? regenError = MsdfSubsetService.Regenerate(project);
                        Console.WriteLine(regenError == null
                            ? "[构建] MSDF 子集已重新生成"
                            : "[构建] MSDF 子集生成失败（继续用旧图集）：" + regenError);
                    }
                    else
                    {
                        Console.WriteLine("[构建] MSDF 子集可能过期：" + staleReason +
                            "（跑 tools/gen-msdf-subset.ps1 或设 STONE_MSDF_AUTO=1 自动生成）");
                    }
                }
                // ★ 构建前重扫 Content 并刷新 assets.json：
                //   否则"资产改名/换扩展名"（例如 .json → .msdf）会让清单指向旧文件，构建直接报"资产文件缺失"。
                try
                {
                    var manifestCatalog = new StoneEngine.Editor.Data.AssetCatalog();
                    manifestCatalog.Load(project);
                    manifestCatalog.WriteManifest();
                Console.WriteLine("[构建] 资产清单已刷新（纹理 " + manifestCatalog.Textures.Count + " / 字体 " + manifestCatalog.Fonts.Count + "）");
                }
                catch (Exception ex)
                {
                    Console.WriteLine("[构建] 资产清单刷新失败（继续用现有 assets.json）：" + ex.Message);
                }
                string entryRelative = PlayBuildPlanner.ResolveEntrySceneRelative(project, out string entryError);
                if (!string.IsNullOrEmpty(entryError))
                {
                    Console.Error.WriteLine("[构建] 入口场景解析失败：" + entryError);
                    Console.WriteLine("HEADLESS_BUILD_FAIL");
                    return 1;
                }
                if (string.IsNullOrWhiteSpace(project.EntryScene)) project.EntryScene = entryRelative;

                string config = string.IsNullOrWhiteSpace(configuration)
                    ? PlayBuildPaths.ConfigurationName
                    : string.Equals(configuration, "Release", StringComparison.OrdinalIgnoreCase) ? "Release" : "Debug";

                // Headless 构建不走 EditorApp.ApplyProjectRenderingSettings：先把工程持久化的渲染分辨率
                // 同步到运行时，否则 PlayBuildPlanner.CreateManifest 会用 Current 的默认值覆盖 project.Rendering，
                // 导致 .smgproj 里配置的 Scale/FixedHeight 在 --build 出的 game.json 中丢失。
                if (project.Rendering != null)
                {
                    RenderingSettings runtimeRendering = RenderingSettings.Current;
                    runtimeRendering.RenderResolutionMode = project.Rendering.RenderResolutionMode;
                    runtimeRendering.RenderResolutionScale = project.Rendering.RenderResolutionScale;
                    runtimeRendering.RenderResolutionHeight = project.Rendering.RenderResolutionHeight;
                    runtimeRendering.NormalizeRenderResolution();
                }

                BuildProfile profile = ResolveProfile(project, profileName);
                GameProjectManifest manifest = PlayBuildPlanner.CreateManifest(project, entryRelative);

                var request = new PlayBuildRequest
                {
                    ProjectName = project.Name,
                    SourceProjectPath = projectFile,
                    ContentDirectory = project.ContentDir,
                    ScenesDirectory = project.ScenesDir,
                    ScriptsDirectory = project.ScriptsDir,
                    Manifest = manifest,
                    PlayRoot = PlayBuildPaths.ResolvePlayRoot(project.RootPath, config),
                    PlayerHostDirectory = PlayBuildPaths.PlayerHostDirectory,
                    ConfigurationName = config,
                    Profile = profile.Clone(),
                    Registry = CreateRegistry(),
                    PlayerProjectPath = PlayBuildPaths.ResolvePlayerProjectPath(),
                    LauncherHostDirectory = Path.Combine(PlayBuildPaths.EditorBaseDirectory, "LauncherHost"),
                };

                Console.WriteLine($"[构建] 工程：{project.Name}（{project.RootPath}）");
                Console.WriteLine($"[构建] 入口场景：{entryRelative} · 配置：{config} · 构建配置：{profile.Name}");
                Console.WriteLine("[构建] 模块：" + (manifest.EnabledModules == null
                    ? "legacy（未配置，按全量模块构建）"
                    : string.Join("、", manifest.EnabledModules)));
                Console.WriteLine($"[构建] 输出目录：{PlayBuildPaths.ResolveOutputDirectory(project.RootPath, project.Name, config)}");

                PlayBuildResult result = PlayBuildService.Build(request);
                foreach (string line in result.Log) Console.WriteLine("[构建] " + line);
                foreach (string warning in result.Warnings) Console.WriteLine("[构建][警告] " + warning);
                if (!result.Success)
                {
                    foreach (string error in result.Errors) Console.Error.WriteLine("[构建][错误] " + error);
                    Console.WriteLine("HEADLESS_BUILD_FAIL");
                    return 1;
                }
                Console.WriteLine($"[构建] 完成（安全三包）：{result.OutputDirectory}");
                if (!string.IsNullOrEmpty(result.ExecutablePath))
                    Console.WriteLine($"[构建] 引擎包 + 启动器：{result.ExecutablePath}");
                if (!string.IsNullOrEmpty(result.GamePackagePath))
                    Console.WriteLine($"[构建] 游戏资产包：{result.GamePackagePath}");
                if (!string.IsNullOrEmpty(result.ScriptPackagePath))
                    Console.WriteLine($"[构建] 脚本包：{result.ScriptPackagePath}");
                Console.WriteLine("HEADLESS_BUILD_PASS");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[构建] 未处理异常：{ex.GetType().Name}: {ex.Message}");
                Console.Error.WriteLine(ex.StackTrace);
                Console.WriteLine("HEADLESS_BUILD_FAIL");
                return 2;
            }
        }

        /// <summary>目标可以是 .smgproj 文件，也可以是含唯一 .smgproj 的工程目录。</summary>
        public static string ResolveProjectFile(string target)
        {
            string full = Path.GetFullPath(target);
            if (File.Exists(full))
            {
                if (!full.EndsWith(EditorProject.FileExtension, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("工程文件必须以 .smgproj 结尾：" + full);
                return full;
            }
            if (!Directory.Exists(full))
                throw new FileNotFoundException("找不到工程文件或目录：" + full);
            string[] candidates = Directory.GetFiles(full, "*" + EditorProject.FileExtension,
                SearchOption.TopDirectoryOnly);
            if (candidates.Length == 0)
                throw new FileNotFoundException("目录里没有 .smgproj：" + full);
            if (candidates.Length > 1)
                throw new InvalidOperationException(
                    "目录里有多个 .smgproj，请显式指定：" + string.Join("；", candidates.Select(Path.GetFileName)));
            return candidates[0];
        }

        /// <summary>按名称取构建配置；名称空 = 工程当前激活配置。</summary>
        public static BuildProfile ResolveProfile(EditorProject project, string? profileName)
        {
            project.BuildProfiles ??= new List<BuildProfile>();
            if (string.IsNullOrWhiteSpace(profileName)) return project.GetActiveBuildProfile().Clone();

            BuildProfile? matched = project.BuildProfiles.FirstOrDefault(p =>
                string.Equals(p.Name, profileName, StringComparison.OrdinalIgnoreCase));
            if (matched == null)
            {
                throw new InvalidOperationException(
                    $"工程里没有构建配置「{profileName}」（可用：{string.Join("、", project.BuildProfiles.Select(p => p.Name))}）");
            }
            matched.Normalize();
            return matched.Clone();
        }

        /// <summary>扫描与编辑器相同的程序集，供预检识别组件资产引用（否则裁剪可能误删资产）。</summary>
        public static SceneComponentRegistry CreateRegistry()
        {
            var registry = new SceneComponentRegistry();
            foreach (Assembly assembly in new[]
                     {
                         typeof(EngineGame).Assembly,
                         // AI 模块：ChaseAgentComponent/AIPerceptionComponent/AIStateMachineComponent
                         // 的 [SceneProperty(AssetType=NavGrid/AIStateMachine)] 是 .ainav/.aifsm 预检扫描的依据。
                         typeof(AISystemInitializer).Assembly,
                         typeof(Camera2D).Assembly,
                         typeof(AudioSource).Assembly,
                         typeof(VideoPlayer).Assembly,
                         // 2D 骨骼动画：SkeletonRenderer 的 [SceneProperty(AssetType=Skeleton)] 是 .skel 资产预检/裁剪闭包扫描的依据。
                         typeof(StoneEngine.Skeletal.SkeletonRenderer).Assembly,
                         typeof(RigidBody2D).Assembly,
                         typeof(ScriptComponent).Assembly,
                         typeof(Animator).Assembly,
                         typeof(ParticleSystem).Assembly,
                         typeof(TileMapCollision2D).Assembly,
                         typeof(Trigger).Assembly,
                         typeof(StoneEngine.GUI.UIDesktop).Assembly,
                     }.Distinct())
            {
                registry.ScanAssembly(assembly, out _);
            }
            return registry;
        }
    }
}
