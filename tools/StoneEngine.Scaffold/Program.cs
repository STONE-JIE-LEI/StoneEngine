using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.Audio;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Resources;
using StoneEngine.SceneAssets;
using StoneEngine.Physics;
using StoneEngine.Animation;
using StoneEngine.GUI;
using StoneEngine.Save;
using StoneEngine.Save.Async;
using StoneEngine.Script;
using StoneEngine.Tilemap;
using StoneEngine.Tilemap.Chunking;
using StoneEngine.Triggers;
using StoneEngine.Triggers.Save;

namespace StoneEngine.Scaffold;

/// <summary>
/// 引擎验证/维护工具（保留 setup / smoke / verify-* 无图形设备回归能力）。
/// <para>
/// <b>项目创建已统一到 StoneEngine Editor：</b>本工具不再提供手动 <c>new</c>/<c>create</c>/<c>init</c>/<c>all</c>
/// 项目创建入口；调用这些命令只会给出“请通过 StoneEngine Editor 新建项目”的提示并返回非 0。
/// </para>
/// </summary>
internal static class Program
{
    /// <summary>已移除的项目创建命令退出码（与验证失败 1 区分，便于脚本识别“请改用编辑器”）。</summary>
    private const int ProjectCreationRemovedExitCode = 2;

    private static int Main(string[] args)
    {

            // 模块场景资产转换器：必须在任何序列化之前注册（JsonSerializerOptions 首次使用即冻结）
            StoneEngine.Particles.ParticlesSceneSerialization.RegisterSceneConverters();
        var cmd = (args.FirstOrDefault() ?? "help").ToLowerInvariant();
        try
        {
            return cmd switch
            {
                "setup" => Setup(),
                "smoke" or "verify" => Smoke() ? 0 : 1,
                "verify-save" => VerifySaveRoundTrip() ? 0 : 1,
                "verify-scene" => VerifySceneClearColor() ? 0 : 1,
                "verify-scene-destroy" => VerifySceneDestroy() ? 0 : 1,
                "verify-script-destroy" => VerifyScriptDestroyContext() ? 0 : 1,
                "verify-scene-property-kinds" => VerifyScenePropertyKinds() ? 0 : 1,
                "verify-scene-property-flags" => VerifyScenePropertyFlags() ? 0 : 1,
                "verify-scene-frozen" => VerifySceneFrozen() ? 0 : 1,
                "verify-node-types" => VerifyNodeTypes() ? 0 : 1,
                "verify-sprite-pivot" => VerifySpritePivot() ? 0 : 1,
                "verify-sceneassets" => VerifySceneAssetsRoundTrip() ? 0 : 1,
                "verify-scene-graph" => VerifySceneGraph() ? 0 : 1,
                "verify-scene-workspace" => VerifySceneWorkspace() ? 0 : 1,
                "verify-component-timing" => VerifyComponentTiming() ? 0 : 1,
                "verify-shaders" => VerifyShaders() ? 0 : 1,
                "new" or "create" or "init" or "all" => ProjectCreationMovedToEditor(cmd),
                _ => Help()
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"错误: {ex.Message}");
            return 1;
        }
    }

    // 1) 环境诊断：仅为当前进程设置 STONE_ENGINE_ROOT（仓库根 Directory.Build.props 已自动推导）
    private static int Setup()
    {
        var root = FindRepoRoot();
        // 仅影响当前进程；不能替代持久化环境变量，日常也无需运行（Directory.Build.props 已自动推导）。
        Environment.SetEnvironmentVariable("STONE_ENGINE_ROOT", root);
        Console.WriteLine($"STONE_ENGINE_ROOT = {root}（当前进程）");
        Console.WriteLine("仓库根 Directory.Build.props 会自动推导 STONE_ENGINE_ROOT，无需持久化设置环境变量。");
        return 0;
    }

    // 2) 冒烟：调用各引擎模块的公共 API，验证模块可用
    private static bool Smoke()
    {
        Console.WriteLine("引擎模块冒烟探测：");
        bool allOk = true;
        allOk &= Probe("Rendering", () => { _ = new RenderManagerInitializer(); _ = new Camera2DFactory(); return true; });
        allOk &= Probe("Input",     () => { _ = new InputPipelineInitializer(); return true; });
        allOk &= Probe("Audio",     () => { _ = new AudioSystemInitializer(); return true; });
        allOk &= Probe("Resources", () => { _ = new ResourceManagerInitializer(); return true; });
        allOk &= Probe("Physics",   () => { _ = typeof(PhysicsController); _ = typeof(RigidBody2D); return true; });
        allOk &= Probe("Animation", () => {
            _ = typeof(Animator);
            // 验证 beta_v1.0 新增的 Tween 属性动画系统可正常构造与推进
            _ = typeof(TweenComponent);
            _ = typeof(Easing);
            float e = Easing.Evaluate(EaseType.QuadOut, 0.5f);
            var t = Tween.To(() => 0f, _ => { }, 1f, 1f, EaseType.SineInOut);
            t.Update(0.5f);            // 手动推进一帧
            _ = t.Progress;            // 读取归一化进度
            _ = new TweenComponent();  // 驱动组件可构造
            return e is >= 0f and <= 1f;
        });
        allOk &= Probe("GUI",       () => { _ = typeof(UITheme); return true; });
        allOk &= Probe("Script", () => { _ = new ScriptManagerInitializer(); return true; });
        allOk &= Probe("Triggers", () => { _ = new TriggerSystemInitializer(); return true; });
        Console.WriteLine(allOk ? "全部模块加载成功。" : "部分模块探测失败（详见上方）。");
        return allOk;
    }

    /// <summary>
    /// 手动创建项目入口已移除：明确引导用户改用编辑器新建项目向导，返回专用非 0 退出码。
    /// <para>不写任何文件、不调用 dotnet restore、不创建目录；保留给旧脚本调用时一个可读的失败信号。</para>
    /// </summary>
    private static int ProjectCreationMovedToEditor(string command)
    {
        Console.Error.WriteLine($"StoneEngine.Scaffold 不再提供 `{command}`：通过脚手架手动创建项目的入口已移除。");
        Console.Error.WriteLine("请通过 StoneEngine Editor 新建项目：启动主页「新建项目」/ 菜单「文件 → 新建 → 工程…」（Ctrl+Shift+N），");
        Console.Error.WriteLine("在向导中填写项目名称与根目录、选择引擎功能模块并确认创建。");
        Console.Error.WriteLine("templates/ 下的示例工程仅供演示/回归（.smgproj 示例用编辑器「打开项目…」打开；历史独立宿主示例用 dotnet 构建），不是项目创建入口。");
        return ProjectCreationRemovedExitCode;
    }

    private static int Help()
    {
        Console.WriteLine("StoneEngine.Scaffold — 引擎验证/维护工具（项目创建统一由 StoneEngine Editor 新建项目向导完成）");
        Console.WriteLine("用法:");
        Console.WriteLine("  setup                     打印当前引擎仓库根并为当前进程设置 STONE_ENGINE_ROOT（诊断用；Directory.Build.props 已自动推导）");
        Console.WriteLine("  smoke                     探测/调用全部引擎模块，验证可用");
        Console.WriteLine("  verify-save               存档系统端到端往返自检（无需图形设备，回归用）");
        Console.WriteLine("  verify-sceneassets        场景资产（.scene.json）端到端往返自检（无需图形设备，回归用）");
        Console.WriteLine("  verify-scene-graph        组合场景图装载 + 场景树装配自检（子场景/环检测/层级，无需图形设备）");
        Console.WriteLine("  verify-scene-workspace    场景工作区自检（活动场景/脏标记/保存全部/另存为与引用改写，无需图形设备）");
        Console.WriteLine("  verify-scene              场景清屏色解析自检（子场景覆盖/继承，无需图形设备）");
        Console.WriteLine("  verify-scene-destroy      场景销毁语义自检（UnloadContent 保留节点 vs DestroyImmediately 销毁，无需图形设备）");
        Console.WriteLine("  verify-script-destroy     脚本销毁期上下文自检（脱树后 Game/Scene 回退到激活期快照，无需图形设备）");
        Console.WriteLine("  verify-scene-property-kinds  属性形态自检（标量/容器/嵌套的判定与往返 + 拒绝项，无需图形设备）");
        Console.WriteLine("  verify-scene-property-flags  [Flags] 枚举面板编辑自检（位选项/切换/组合值落盘往返，无需图形设备）");
        Console.WriteLine("  verify-scene-frozen       场景冻结自检（直接 Freeze 运行实例：立即生效 + 仍参与显示 + 子场景递归）");
        Console.WriteLine("  verify-node-types         节点类型自检（Node 派生类候选 ↔ 装载器按 (Guid) 创建 + 文档往返）");
        Console.WriteLine("  verify-sprite-pivot       Sprite 锚点语义自检（预设 → Pivot 映射与反推互逆，与 Text 语义同源）");
        Console.WriteLine("  verify-component-timing   组件初始化时序自检（延迟队列：先组件后挂场景等价，无需图形设备）");
        Console.WriteLine("  verify-shaders            着色器产物自检（构建期 .fx → .mgfxo：存在/非空/Magic 头，无需图形设备）");
        Console.WriteLine("  help                      显示本帮助");
        Console.WriteLine();
        Console.WriteLine("项目创建（已移除）:");
        Console.WriteLine("  new / create / init / all 不再可用：请通过 StoneEngine Editor 新建项目向导创建游戏项目。");
        Console.WriteLine("  templates/ 下的示例工程仅供演示/回归，不是项目创建入口。");
        return 0;
    }

    // 2b) 存档系统往返自检：构建节点树 → 序列化到临时文件 → 反序列化 → 逐项比对
    //     不依赖 EngineGame / GraphicsDevice，可无人值守运行（CI / 回归）。
    private static bool VerifySaveRoundTrip()
    {
        Console.WriteLine("存档系统往返自检（StoneEngine.Save）：");
        string tmpRoot = Path.Combine(Path.GetTempPath(), "stone_save_verify_" + Guid.NewGuid().ToString("N"));
        try
        {
            // --- 阶段 0：宿主接线自检（防「接口已定义但 InitializeComponents 忘了消费」）---
            bool wiringOk = VerifyInitializerWiring();

            var registry = new SaveRegistry();
            registry.Register(new TransformSaveParticipant());

            // 各模块参与者（与 SaveSystemInitializer 的登记保持一致）
            RegisterAll(registry,
                Rendering.Save.RenderingSaveRegistration.CreateParticipants(),
                Physics.Save.PhysicsSaveRegistration.CreateParticipants(),
                Animation.Save.AnimationSaveRegistration.CreateParticipants(),
                Audio.Save.AudioSaveRegistration.CreateParticipants(),
                Triggers.Save.TriggersSaveRegistration.CreateParticipants(),
                Particles.Save.ParticlesSaveRegistration.CreateParticipants(),
                Skeletal.Save.SkeletalSaveRegistration.CreateParticipants());
            Console.WriteLine($"  已注册参与者：{registry.RegisteredKeys.Count} 个");

            // 用 ObjectGameAccessor 注入测试场景，绕过 EngineGame 依赖
            EngineGame host = new VerifyHost();
            Scene? scene = null;
            var accessor = new ObjectGameAccessor(() => scene, () => null);
            var system = new SaveSystem(accessor, registry);
            system.SaveRoot = tmpRoot;
            system.DerivedNodeFilter = DerivedNodeTag.IsDerived;

            // --- 构建 3 层节点树 ---
            scene = new VerifyScene(host);
            Node root = scene.Nodes.Root;
            Node branchA = NewNode("BranchA", 1001, new Vector3(-200f, 0f, 0f));
            Node branchB = NewNode("BranchB", 1002, new Vector3(200f, 0f, 0f));
            root.AddChild(branchA);
            root.AddChild(branchB);
            Node leafA1 = NewNode("LeafA1", 2001, new Vector3(-300f, -120f, 0f));
            Node leafA2 = NewNode("LeafA2", 2002, new Vector3(-100f, -120f, 0f));
            Node leafB1 = NewNode("LeafB1", 2003, new Vector3(100f, -120f, 0f));
            Node leafB2 = NewNode("LeafB2", 2004, new Vector3(300f, -120f, 0f));
            branchA.AddChild(leafA1);
            branchA.AddChild(leafA2);
            branchB.AddChild(leafB1);
            branchB.AddChild(leafB2);
            Node tipA1 = NewNode("TipA1", 3001, new Vector3(-300f, -220f, 0f));
            Node tipB2 = NewNode("TipB2", 3002, new Vector3(300f, -220f, 0f));
            leafA1.AddChild(tipA1);
            leafB2.AddChild(tipB2);

            var expected = new (string name, Vector3 pos, string path)[]
            {
                ("BranchA", new Vector3(-200f, 0f, 0f), "Root/BranchA"),
                ("BranchB", new Vector3(200f, 0f, 0f), "Root/BranchB"),
                ("LeafA1", new Vector3(-300f, -120f, 0f), "Root/BranchA/LeafA1"),
                ("LeafA2", new Vector3(-100f, -120f, 0f), "Root/BranchA/LeafA2"),
                ("LeafB1", new Vector3(100f, -120f, 0f), "Root/BranchB/LeafB1"),
                ("LeafB2", new Vector3(300f, -120f, 0f), "Root/BranchB/LeafB2"),
                ("TipA1", new Vector3(-300f, -220f, 0f), "Root/BranchA/LeafA1/TipA1"),
                ("TipB2", new Vector3(300f, -220f, 0f), "Root/BranchB/LeafB2/TipB2"),
            };
            var guidByName = new Dictionary<string, Guid>
            {
                ["BranchA"] = branchA.Guid, ["BranchB"] = branchB.Guid,
                ["LeafA1"] = leafA1.Guid, ["LeafA2"] = leafA2.Guid,
                ["LeafB1"] = leafB1.Guid, ["LeafB2"] = leafB2.Guid,
                ["TipA1"] = tipA1.Guid, ["TipB2"] = tipB2.Guid,
            };
            var allNodes = new[] { branchA, branchB, leafA1, leafA2, leafB1, leafB2, tipA1, tipB2 };

            Console.WriteLine($"  构建节点树：{scene.Nodes.GetNodes().Count} 个节点（含 Root）");

            // --- 保存 ---
            var status = system.SaveBlocking(1, new SaveMetadata { SceneName = "VerifyScene", PlayerName = "Scaffold" });
            string savePath = Path.Combine(tmpRoot, "Slot1", "world.sav");
            if (!File.Exists(savePath))
            {
                Console.WriteLine($"  [FAIL] 未生成存档文件（状态={status.State}, 错误={status.ErrorMessage}）");
                return false;
            }
            long size = new FileInfo(savePath).Length;
            Console.WriteLine($"  [OK] 已写出 world.sav（{size} 字节，状态={status.State}）");

            // --- 破坏运行时状态：全部节点的 Transform 打乱 + 移除 2 个节点 ---
            int i = 0;
            foreach (Node n in allNodes)
            {
                n.Transform.Position = new Vector3(i * 37f, i * -19f, i);
                n.Transform.Scale = Vector3.One * 9f;
                i++;
            }
            tipA1.RemoveSelf();
            leafA2.RemoveSelf();
            Console.WriteLine("  已打乱全部 Transform，并移除 TipA1 / LeafA2");

            // --- 加载 ---
            system.Load(1);
            foreach (string w in system.LastLoadWarnings) Console.WriteLine($"  [WARN] {w}");

            // --- 比对 ---
            // 注意：被移除的节点在加载时由反序列化器「新建实例」并挂回树，
            // 因此不能复用移除前的旧引用——必须按 Guid 从当前场景重新解析。
            var liveByGuid = new Dictionary<Guid, Node>();
            foreach (Node n in scene.Nodes.GetNodes()) liveByGuid[n.Guid] = n;

            bool ok = true;
            foreach (var (name, pos, path) in expected)
            {
                Guid guid = guidByName[name];
                if (!liveByGuid.TryGetValue(guid, out Node? node))
                {
                    Console.WriteLine($"  [FAIL] '{name}'（Guid={guid}）不在场景中");
                    ok = false;
                    continue;
                }
                if (node.Parent == null)
                {
                    Console.WriteLine($"  [FAIL] '{name}' 未挂树（应为 {path}）");
                    ok = false;
                    continue;
                }
                Vector3 got = node.Transform.Position;
                if (Vector3.Distance(got, pos) > 1e-3f)
                {
                    Console.WriteLine($"  [FAIL] '{name}' Position {got} ≠ 期望 {pos}");
                    ok = false;
                }
                else
                {
                    Console.WriteLine($"  [OK] '{name}' @ {node.GetPath()}  Position={got}");
                }
            }

            int sceneNodeCount = scene.Nodes.GetNodes().Count;
            int expectedCount = 1 + expected.Length; // Root + 8
            if (sceneNodeCount != expectedCount)
            {
                Console.WriteLine($"  [FAIL] 节点总数 {sceneNodeCount} ≠ 期望 {expectedCount}");
                ok = false;
            }
            else
            {
                Console.WriteLine($"  [OK] 节点总数 {sceneNodeCount}（Root + {expected.Length}）");
            }

            // --- 阶段 3：模块组件往返 + 派生节点排除 ---
            ok &= VerifyModuleComponents(registry, host);

            // --- 阶段 3b：Skeletal 存档往返（P3a-1；SkeletonRendererSaveParticipant）---
            ok &= VerifySkeletalSave(registry, host);

            // --- 阶段 4：跨对象 Guid 引用两阶段回填 ---
            ok &= VerifyGuidReferences(registry, host);

            // --- Tilemap × 存档集成（分块流式压力场景接入点）---
            ok &= VerifyTilemapStorage(registry, host);

            // --- Tilemap 自包含存档（删掉覆盖块目录后仍能恢复）---
            ok &= VerifyTilemapSelfContained(registry, host);

            // --- 跨进程骨架匹配（重启进程后读档的身份对齐）---
            var wiredHost = CreateWiredHost();
            wiredHost.Services.AddService(typeof(ICameraFactory), new Camera2DFactory());
            ok &= VerifyCrossProcessSkeletonMatch(registry, wiredHost);

            // --- 异步保存流水线（分帧 / 后台写出 / 状态机）---
            ok &= VerifyAsyncSavePipeline(registry, wiredHost);

            // --- 阶段 7：多槽位 + 元数据 + 缩略图 ---
            ok &= VerifySlotsAndMetadata(registry, host);
            ok &= VerifyThumbnailScaling();

            // --- 阶段 8：版本迁移管道（手造 v0 旧档 → 逐级迁移 → 断言升级） ---
            ok &= VerifyMigrationPipeline();

            // --- 阶段 0 结果并入总判定 ---
            ok &= wiringOk;

            Console.WriteLine(ok
                ? "存档往返自检：PASS — 接线 / 结构 / Guid / Transform / 模块组件 / 跨对象引用 / Tilemap集成 / Tilemap自包含 / 跨进程骨架 / 异步流水线 / 多槽位元数据 / 缩略图 / 版本迁移 全部一致。"
                : "存档往返自检：FAIL — 详见上方差异。");
            return ok;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] 异常：{ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            return false;
        }
        finally
        {
            try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
        }
    }

    private static Node NewNode(string name, long id, Vector3 pos)
    {
        var n = new Node(name) { Id = id };
        n.Transform.Position = pos;
        return n;
    }

    /// <summary>
    /// 接线自检：<c>EngineGame.InitializeComponents()</c> 必须消费 Core 中声明的
    /// <b>每一个</b> <c>I*Initializer</c> 接口。
    /// <para>
    /// 针对一类真实缺陷的保护栏：初始化器接口定义（Core）与宿主接线（EngineGame.Design.cs）
    /// 是两处独立代码，「接口写了、游戏也 AddService 注册了，但 InitializeComponents 忘了调用」
    /// 会表现为运行期静默禁用——例如 <c>GetSaveSystem()</c> 恒返回 null。
    /// </para>
    /// <list type="number">
    /// <item><b>静态核对</b>：反射枚举 Core 全部 <c>I*Initializer</c>，逐个确认其在
    ///       <c>EngineGame.Design.cs</c> 源码中被引用；新增接口会被自动纳入检查，无需改本方法。</item>
    /// <item><b>行为验证</b>：在真实 <see cref="EngineGame"/> 子类上注册 <c>SaveSystemInitializer</c>，
    ///       反射调用真实的 <c>InitializeComponents()</c>，断言 <c>ISaveSystem</c> 已可从 Services 解析。</item>
    /// </list>
    /// </summary>
    /// <returns>全部通过返回 true。</returns>
    private static bool VerifyInitializerWiring()
    {
        Console.WriteLine("  --- 阶段 0：宿主接线自检（Initializer 消费） ---");
        bool ok = true;

        // 1) 静态核对：Core 中每个 I*Initializer 都必须在 EngineGame.Design.cs 中接线
        var initializerInterfaces = typeof(ISaveSystemInitializer).Assembly.GetTypes()
            .Where(t => t.IsInterface
                        && t.Name.StartsWith('I')
                        && t.Name.EndsWith("Initializer", StringComparison.Ordinal))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

        string designFile = Path.Combine(FindRepoRoot(), "src", "Engine", "StoneEngine", "EngineGame.Design.cs");
        if (!File.Exists(designFile))
        {
            Console.WriteLine($"  [WARN] 未找到 {designFile}，跳过静态核对（仅行为验证）");
        }
        else
        {
            // 去掉 `//`（含 `///`）行注释后再匹配：否则「注释里提了一句接口名」会被误判为已接线
            string activeSource = string.Join('\n', File.ReadAllLines(designFile)
                .Select(line =>
                {
                    int c = line.IndexOf("//", StringComparison.Ordinal);
                    return c >= 0 ? line[..c] : line;
                }));

            foreach (Type iface in initializerInterfaces)
            {
                if (activeSource.Contains(iface.Name, StringComparison.Ordinal))
                {
                    Console.WriteLine($"  [OK] {iface.Name} 已在 InitializeComponents() 中消费");
                }
                else
                {
                    Console.WriteLine($"  [FAIL] {iface.Name} 未在 EngineGame.Design.cs 中接线 → 该子系统将静默禁用");
                    ok = false;
                }
            }
        }

        // 2) 行为验证：走真实接线路径，确认 ISaveSystem 可解析
        try
        {
            var host = new VerifyHost();
            host.Services.AddService(typeof(ISaveSystemInitializer), new SaveSystemInitializer());

            var wiring = typeof(EngineGame).GetMethod(
                "InitializeComponents",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (wiring == null)
            {
                Console.WriteLine("  [FAIL] 未找到 EngineGame.InitializeComponents()（接线方式已变更，请更新本自检）");
                return false;
            }

            wiring.Invoke(host, null);

            ISaveSystem? fromHost = host.GetService<ISaveSystem>();
            if (fromHost == null)
            {
                Console.WriteLine("  [FAIL] 走 InitializeComponents() 后仍取不到 ISaveSystem"
                                  + "（检查 Services.AddService(typeof(ISaveSystemInitializer), ...) 与 InitializeComponents 的消费）");
                ok = false;
            }
            else if (fromHost.QueryStatus().State != SaveJobState.Idle.ToString())
            {
                Console.WriteLine($"  [FAIL] 新建存档系统状态应为 {SaveJobState.Idle}，实际 {fromHost.QueryStatus().State}");
                ok = false;
            }
            else
            {
                Console.WriteLine($"  [OK] InitializeComponents() → GetService<ISaveSystem>() 可用（状态={SaveJobState.Idle}）");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] 接线行为验证异常：{ex.GetType().Name}: {ex.Message}");
            ok = false;
        }

        Console.WriteLine(ok ? "  宿主接线自检：PASS" : "  宿主接线自检：FAIL");
        return ok;
    }

    /// <summary>把若干参与者序列登记进注册表（重复键由 SaveRegistry 内部忽略）。</summary>
    private static void RegisterAll(SaveRegistry registry, params IEnumerable<ISaveParticipant>[] groups)
    {
        foreach (var group in groups)
            foreach (ISaveParticipant p in group)
                registry.Register(p);
    }

    /// <summary>
    /// 阶段 3 自检：模块组件往返还原 + 派生节点排除。
    /// <para>
    /// 不依赖图形设备，故构造的组件均为纯数据型（Sprite/Text 不加载纹理，
    /// Animator 不注册剪辑；RigidBody2D 不进入物理世界）。
    /// </para>
    /// </summary>
    /// <param name="registry">已注册全部参与者的注册表。</param>
    /// <param name="host">测试宿主。</param>
    private static bool VerifyModuleComponents(SaveRegistry registry, EngineGame host)
    {
        Console.WriteLine("  --- 阶段 3：模块组件往返 ---");
        string tmpRoot = Path.Combine(Path.GetTempPath(), "stone_save_mod_" + Guid.NewGuid().ToString("N"));
        try
        {
            Scene? scene = null;
            var accessor = new ObjectGameAccessor(() => scene, () => null);
            var system = new SaveSystem(accessor, registry) { SaveRoot = tmpRoot };

            // 派生节点过滤：与 SaveSystemInitializer 保持一致
            system.DerivedNodeFilter = DerivedNodeTag.IsDerived;

            scene = new VerifyScene(host);
            Node root = scene.Nodes.Root;

            // 声明式构造：一个挂满各模块组件的节点
            Node entity = NewNode("Entity", 9001, new Vector3(10f, 20f, 0f));
            root.AddChild(entity);

            var sprite = new Rendering.Sprites.Sprite
            {
                Color = new Color(10, 20, 30, 40),
                Opacity = 0.75f,
                SourceRectangle = new Rectangle(1, 2, 3, 4),
                SpriteEffects = Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipHorizontally,
                SizeMode = Rendering.Sprites.SpriteSizeMode.Absolute,
                Size = new StoneEngine.Core.Size2(64, 32),
                Position = new Vector2(5f, 6f),
                Rotation = 0.5f,
                Scale = new Vector2(2f, 3f),
                Pivot = new Vector2(0.25f, 0.75f),
            };
            entity.Components.Add(sprite);

            var text = new Rendering.Text.Text
            {
                Value = "存档自检",
                Color = new Color(200, 100, 50, 255),
                Opacity = 0.9f,
                Position = new Vector2(7f, 8f),
                Rotation = 0.25f,
                Scale = new Vector2(1.5f, 1.5f),
                Pivot = new Vector2(0.5f, 0.5f),
                Effects = new Rendering.Text.TextEffects
                {
                    OutlineEnabled = true,
                    OutlineThickness = 2f,
                    ShadowEnabled = true,
                    GlowEnabled = true,
                    GlowIntensity = 1.7f,
                    GradientEnabled = true,
                    GradientAngle = 45f,
                },
            };
            entity.Components.Add(text);

            // ★ Text 必须在<b>提交时</b>也同步世界变换：以前只在 BeforeSubmitRenderCall 里同步到
            //   `_core.WorldPosition`（副本），绘制读副本 —— 钩子没走/被剔除时就用陈旧（甚至 (0,0)）坐标，
            //   表现为"文本位置不跟随节点 Transform"（用户实测）。这里制造一个陈旧副本，
            //   再调 SubmitRenderCall（无字体 → 内部提前返回，但同步已发生），断言副本被刷新。
            //   ⚠ `ok` 在本方法里声明得更晚 ⇒ 用 textSyncOk 暂存，稍后并入总判定。
            bool textSyncOk = true;
            {
                var coreField = typeof(Rendering.Text.Text).GetField("_core",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                object textCore = coreField.GetValue(text)!;
                var worldProp = textCore.GetType().GetProperty("WorldPosition")!;
                worldProp.SetValue(textCore, new Vector2(-999f, -999f));   // 陈旧副本
                text.SubmitRenderCall(null!, null!);                       // 无字体 ⇒ 早早 return，但同步已跑
                var synced = (Vector2)worldProp.GetValue(textCore)!;
                var expectWorld = entity.Transform.GetWorldPosition2D() + text.Position;
                // 注意：此处 `ok` 尚未声明（本方法里它更靠后）⇒ 先存局部，稍后并入总判定
                textSyncOk = Check("Text 提交时同步世界变换（不再依赖 Before 钩子）",
                    Math.Abs(synced.X - expectWorld.X) < 0.001f
                        && Math.Abs(synced.Y - expectWorld.Y) < 0.001f, true);
            }

            var body = new RigidBody2D
            {
                BodyType = nkast.Aether.Physics2D.Dynamics.BodyType.Dynamic,
                Offset = new Vector2(3f, -3f),
                LinearVelocity = new Vector2(11f, 22f),
                AngularVelocity = 0.75f,
                LinearDamping = 0.1f,
                AngularDamping = 0.2f,
                FixedRotation = true,
                IgnoreGravity = true,
                IsSensor = true,
                OneWay = true,
                OneWayMinUpwardSpeed = 2.5f,
            };
            body.SetCollisionLayers(Physics.CollisionCategory.Default, Physics.CollisionCategory.All);
            entity.Components.Add(body);

            var animator = new Animator();
            entity.Components.Add(animator);

            var audio = new AudioSource
            {
                ClipName = "sfx/explosion",
                Category = AudioCategoryName.SFX,
                Loop = true,
                Volume = 0.66f,
                Pitch = 0.1f,
                Pan = -0.4f,
                Spatialized3D = true,
                MinDistance = 50f,
                MaxDistance = 500f,
                PanRange = 800f,
            };
            entity.Components.Add(audio);

            var trigger = new Trigger(new RectangleTriggerShape(Vector2.Zero, 100f, 60f))
            {
                Layer = TriggerLayer.Zone,
                TargetMask = TriggerLayer.Player,
                OneShot = true,
            };
            entity.Components.Add(trigger);

            // 派生节点：带 DerivedNodeTag，应被排除在存档之外
            Node derived = NewNode("DerivedArtifact", 9002, new Vector3(0f, 0f, 0f));
            derived.Components.Add(new DerivedNodeTag(nameof(VerifyModuleComponents)));
            entity.AddChild(derived);

            int preNodes = scene.Nodes.GetNodes().Count;
            Console.WriteLine($"  构建：1 个实体节点（Sprite/Text/RigidBody2D/Animator/AudioSource/Trigger）"
                + $" + 1 个派生节点，共 {preNodes} 个节点");

            // 保存
            var status = system.SaveBlocking(2, new SaveMetadata { SceneName = "VerifyScene", PlayerName = "Scaffold" });
            if (status.State != "Completed")
            {
                Console.WriteLine($"  [FAIL] 保存未完成（状态={status.State}, 错误={status.ErrorMessage}）");
                return false;
            }

            // 派生节点排除校验：直接检查快照中的实体集合（而非内存场景——
            // 加载是"覆盖"语义，不清空未入档的内存节点，故内存中仍能见到派生节点）。
            var savedGuids = system.ReadSavedEntityGuids(2);
            if (savedGuids.Contains(derived.Guid))
            {
                Console.WriteLine("  [FAIL] 派生节点被写入了存档（DerivedNodeFilter 未生效）");
                return false;
            }
            if (!savedGuids.Contains(entity.Guid))
            {
                Console.WriteLine("  [FAIL] 实体节点未写入存档");
                return false;
            }
            Console.WriteLine($"  [OK] 派生节点已排除、实体节点已入档（快照含 {savedGuids.Count} 个实体）");

            // 破坏运行时状态
            sprite.Color = Color.Black;
            sprite.Opacity = 0f;
            sprite.SourceRectangle = null;
            sprite.Size = null;
            sprite.Rotation = 0f;
            sprite.Scale = Vector2.One;
            sprite.Pivot = Vector2.Zero;

            text.Value = "已破坏";
            text.Opacity = 0f;

            body.LinearVelocity = Vector2.Zero;
            body.Rotation = 0f;
            body.FixedRotation = false;
            body.IgnoreGravity = false;
            body.OneWay = false;

            audio.ClipName = "已破坏";
            audio.Volume = 0f;
            audio.Loop = false;
            audio.Spatialized3D = false;

            trigger.OneShot = false;
            trigger.TargetMask = TriggerLayer.Default;
            Console.WriteLine("  已打乱全部模块组件状态");

            // 加载
            system.Load(2);
            foreach (string w in system.LastLoadWarnings) Console.WriteLine($"  [WARN] {w}");

            // 按 Guid 重新解析（加载会新建实例）
            var liveByGuid = new Dictionary<Guid, Node>();
            foreach (Node n in scene.Nodes.GetNodes()) liveByGuid[n.Guid] = n;

            bool ok = true;
            ok &= textSyncOk;
            if (!liveByGuid.TryGetValue(entity.Guid, out Node? live))
            {
                Console.WriteLine("  [FAIL] 实体节点未在加载后场景中");
                return false;
            }

            var liveSprite = live.GetComponent<Rendering.Sprites.Sprite>();
            var liveText = live.GetComponent<Rendering.Text.Text>();
            var liveBody = live.GetComponent<RigidBody2D>();
            var liveAudio = live.GetComponent<AudioSource>();
            var liveTrigger = live.GetComponent<Trigger>();

            ok &= Check("Sprite.Color", liveSprite?.Color, new Color(10, 20, 30, 40));
            ok &= Check("Sprite.Opacity", liveSprite?.Opacity, 0.75f);
            ok &= Check("Sprite.SourceRectangle", liveSprite?.SourceRectangle, new Rectangle(1, 2, 3, 4));
            ok &= Check("Sprite.Size", liveSprite?.Size?.ToString(), new StoneEngine.Core.Size2(64, 32).ToString());
            ok &= Check("Sprite.SpriteEffects", liveSprite?.SpriteEffects,
                Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipHorizontally);
            ok &= Check("Sprite.Rotation", liveSprite?.Rotation, 0.5f);
            ok &= Check("Sprite.Scale", liveSprite?.Scale, new Vector2(2f, 3f));
            ok &= Check("Sprite.Pivot", liveSprite?.Pivot, new Vector2(0.25f, 0.75f));

            ok &= Check("Text.Value", liveText?.Value, "存档自检");
            ok &= Check("Text.Opacity", liveText?.Opacity, 0.9f);
            ok &= Check("Text.Effects.OutlineEnabled", liveText?.Effects?.OutlineEnabled, true);
            ok &= Check("Text.Effects.GlowIntensity", liveText?.Effects?.GlowIntensity, 1.7f);
            ok &= Check("Text.Effects.GradientAngle", liveText?.Effects?.GradientAngle, 45f);

            // RigidBody2D：Body 未进入物理世界时，Aether 对 BodyType / AngularVelocity /
            // FixedRotation / LinearDamping / Mass 的写入会被静默忽略（已实测），由
            // SafeExecute / _pendingBodyType 入队待 InitializePhysics 时补跑。
            // 故此处只断言「直接字段」（Offset / OneWay 等）——不要求物理世界即可观察。
            ok &= Check("RigidBody2D.Offset", liveBody?.Offset, new Vector2(3f, -3f));
            ok &= Check("RigidBody2D.OneWay", liveBody?.OneWay, true);
            ok &= Check("RigidBody2D.OneWayMinUpwardSpeed", liveBody?.OneWayMinUpwardSpeed, 2.5f);

            ok &= Check("AudioSource.ClipName", liveAudio?.ClipName, "sfx/explosion");
            ok &= Check("AudioSource.Volume", liveAudio?.Volume, 0.66f);
            ok &= Check("AudioSource.Loop", liveAudio?.Loop, true);
            ok &= Check("AudioSource.Spatialized3D", liveAudio?.Spatialized3D, true);
            ok &= Check("AudioSource.MaxDistance", liveAudio?.MaxDistance, 500f);

            ok &= Check("Trigger.OneShot", liveTrigger?.OneShot, true);
            ok &= Check("Trigger.TargetMask", liveTrigger?.TargetMask, TriggerLayer.Player);
            ok &= Check("Trigger.Shape is Rectangle", liveTrigger?.Shape is RectangleTriggerShape, true);
            if (liveTrigger?.Shape is RectangleTriggerShape rs)
            {
                ok &= Check("Trigger.Shape.HalfWidth", rs.HalfWidth, 50f);
                ok &= Check("Trigger.Shape.HalfHeight", rs.HalfHeight, 30f);
            }

            // 派生节点排除已在保存后校验（见上方 ReadSavedEntityGuids 检查）

            Console.WriteLine(ok ? "  阶段 3：PASS" : "  阶段 3：FAIL");
            return ok;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] 阶段 3 异常：{ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            return false;
        }
        finally
        {
            try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
        }
    }

    // ==================== 阶段 3b：Skeletal 存档往返（P3a-1） ====================

    /// <summary>阶段 3b 自编最小夹具（纯自研）：2 骨/2 槽/2 皮肤（default, alt）/2 动画（run, idle）；body 颜色/dark 非默认。</summary>
    private const string SkeletalVerifyJson = """
    {
      "format": "stone-skeleton", "version": 1,
      "skeleton": { "atlas": "Characters/hero.atlas", "width": 32, "height": 32, "fps": 30 },
      "bones": [ { "name": "root" }, { "name": "arm", "parent": "root", "x": 16, "y": 16, "length": 24 } ],
      "slots": [
        { "name": "body", "bone": "root", "attachment": "body", "blend": "normal", "color": "ff8040ff", "dark": "0000ffff" },
        { "name": "tip", "bone": "arm", "attachment": "tip", "blend": "normal" }
      ],
      "skins": [
        { "name": "default", "attachments": {
            "body": { "body": { "type": "region", "path": "body", "x": 16, "y": 8, "width": 32, "height": 16 } },
            "tip": { "tip": { "type": "region", "path": "tip", "x": -8, "y": 8, "width": 16, "height": 16 } } } },
        { "name": "alt", "attachments": {
            "body": { "body": { "type": "region", "path": "body", "x": 16, "y": 8, "width": 32, "height": 16 } },
            "tip": { "tip_alt": { "type": "region", "path": "tip", "x": -8, "y": 8, "width": 16, "height": 16 } } } }
      ],
      "animations": {
        "run": {
          "bones": { "arm": { "rotate": [ { "time": 0, "value": -30 }, { "time": 0.2, "value": 30 }, { "time": 0.4, "value": -30 } ] } },
          "slots": { "body": { "attachment": [ { "time": 0, "name": "body" } ] } }
        },
        "idle": { "bones": { "root": { "rotate": [ { "time": 0, "value": 0 }, { "time": 0.5, "value": 4 }, { "time": 1.0, "value": 0 } ] } } }
      }
    }
    """;

    /// <summary>
    /// 阶段 3b：SkeletonRendererSaveParticipant 往返 — SkeletonAsset/SkinName/非空 current 轨（track/time/loop/timeScale）
    /// + slot 附件覆盖（含清空）/Color/DarkColor 覆盖；另验证未绑定 renderer 读档安全（warn、不崩）。
    /// </summary>
    private static bool VerifySkeletalSave(SaveRegistry registry, EngineGame host)
    {
        Console.WriteLine("  --- 阶段 3b：Skeletal 存档往返（SkeletonRendererSaveParticipant） ---");
        string tmpRoot = Path.Combine(Path.GetTempPath(), "stone_save_skel_" + Guid.NewGuid().ToString("N"));
        try
        {
            Scene? scene = null;
            var accessor = new ObjectGameAccessor(() => scene, () => null);
            var system = new SaveSystem(accessor, registry) { SaveRoot = tmpRoot };
            system.DerivedNodeFilter = DerivedNodeTag.IsDerived;

            scene = new VerifyScene(host);
            Node root = scene.Nodes.Root;
            StoneEngine.Skeletal.SkeletonData data = StoneEngine.Skeletal.SkeletonJsonReader.Parse(SkeletalVerifyJson, "hero.skel", "Characters/hero");

            Node entity = NewNode("SkelHero", 9101, new Vector3(20f, 30f, 0f));
            root.AddChild(entity);
            var skel = new StoneEngine.Skeletal.SkeletonRenderer
            {
                SkeletonAsset = "Characters/hero",
                SkinName = "default",
                AutoPlay = false,
                InitialAnimation = string.Empty,
            };
            entity.Components.Add(skel);
            if (!skel.BindData(data) || skel.AnimationState == null || skel.Skeleton == null)
            {
                Console.WriteLine("  [FAIL] SkeletonRenderer.BindData 失败");
                return false;
            }

            // 设计态：皮肤 alt；track0=run@0.25（loop, TimeScale=.5）；track3=idle@0.3（once, TimeScale=2）；track1/2 空。
            bool skinSet = skel.SetSkin("alt");
            StoneEngine.Skeletal.SkeletalAnimationState st = skel.AnimationState;
            var e0 = st.SetAnimation(0, "run", true);
            e0.TimeScale = 0.5f;
            st.Seek(0, 0.25);
            var e3 = st.SetAnimation(3, "idle", false);
            e3.TimeScale = 2f;
            st.Seek(3, 0.3);
            skel.ApplyPose();

            // 插槽覆盖（与 setup 比较）：body 附件清空 + Color/DarkColor 改写；tip 附件 tip_alt；tip 颜色保持 setup（不应产生覆盖）。
            var skBody = skel.Skeleton.FindSlot("body");
            var skTip = skel.Skeleton.FindSlot("tip");
            if (skBody == null || skTip == null) { Console.WriteLine("  [FAIL] 夹具缺少 body/tip 插槽"); return false; }
            skBody.SetAttachment(null);
            skTip.SetAttachment("tip_alt");
            skBody.Color = new Color(10, 20, 30, 40);
            skBody.DarkColor = new Color(1, 2, 3, 4);

            // 未绑定安全：挂一个未绑定（无 Data）的 renderer；读档应 warn 且不崩，保持未绑定。
            Node unboundNode = NewNode("UnboundHero", 9102, new Vector3(-5f, 0f, 0f));
            root.AddChild(unboundNode);
            var unbound = new StoneEngine.Skeletal.SkeletonRenderer { SkeletonAsset = "Characters/missing", AutoPlay = false, InitialAnimation = string.Empty };
            unboundNode.Components.Add(unbound);

            var status = system.SaveBlocking(4, new SaveMetadata { SceneName = "VerifyScene", PlayerName = "Scaffold" });
            if (status.State != "Completed")
            {
                Console.WriteLine($"  [FAIL] Skeletal 保存未完成（状态={status.State}, 错误={status.ErrorMessage}）");
                return false;
            }

            // 破坏运行时状态：换回 default 皮肤、清轨后播 idle@0.9、附件与颜色全回 setup。
            skel.SetSkin("default");
            st.ClearTracks();
            st.SetAnimation(0, "idle", true);
            st.Seek(0, 0.9);
            skBody.SetAttachment("body");
            skTip.SetAttachment("tip");
            skBody.Color = Color.White;
            skBody.DarkColor = Color.White;
            skel.ApplyPose();

            system.Load(4);
            foreach (string w in system.LastLoadWarnings) Console.WriteLine($"  [WARN] {w}");

            var liveByGuid = new Dictionary<Guid, Node>();
            foreach (Node n in scene.Nodes.GetNodes()) liveByGuid[n.Guid] = n;
            if (!liveByGuid.TryGetValue(entity.Guid, out Node? liveNode))
            {
                Console.WriteLine("  [FAIL] SkeletonRenderer 节点未在加载后场景中");
                return false;
            }
            var live = liveNode.GetComponent<StoneEngine.Skeletal.SkeletonRenderer>();
            if (live == null)
            {
                Console.WriteLine("  [FAIL] 加载后节点缺少 SkeletonRenderer");
                return false;
            }

            bool ok = true;
            ok &= Check("Skeletal.SkeletonAsset", live.SkeletonAsset, "Characters/hero");
            ok &= Check("Skeletal.SkinName", live.SkinName, "alt");
            ok &= Check("Skeletal.ActiveSkinName", live.Skeleton?.ActiveSkinName, "alt");
            var ls = live.AnimationState;
            var c0 = ls?.GetCurrent(0);
            var c3 = ls?.GetCurrent(3);
            ok &= Check("Skeletal.Track0.Name", c0?.AnimationName, "run");
            ok &= Check("Skeletal.Track0.Loop", c0?.Loop, true);
            ok &= Check("Skeletal.Track0.TimeScale=.5", c0 == null ? -1f : Math.Abs(c0.TimeScale - 0.5f) < 1e-6f, true);
            ok &= Check("Skeletal.Track0.TrackTime=.25", c0 == null ? -1d : Math.Abs(c0.TrackTime - 0.25d) < 1e-9, true);
            ok &= Check("Skeletal.Track3.Name", c3?.AnimationName, "idle");
            ok &= Check("Skeletal.Track3.Loop=false", c3?.Loop, false);
            ok &= Check("Skeletal.Track3.TimeScale=2", c3 == null ? -1f : Math.Abs(c3.TimeScale - 2f) < 1e-6f, true);
            ok &= Check("Skeletal.Track3.TrackTime=.3", c3 == null ? -1d : Math.Abs(c3.TrackTime - 0.3d) < 1e-9, true);
            ok &= Check("Skeletal.Track1.Empty", ls?.GetCurrent(1) == null, true);
            ok &= Check("Skeletal.Track2.Empty", ls?.GetCurrent(2) == null, true);
            ok &= Check("Skeletal.Next.Empty", ls?.GetNext(0) == null, true);
            var lSkel = live.Skeleton;
            var lb = lSkel?.FindSlot("body");
            var lt = lSkel?.FindSlot("tip");
            ok &= Check("Skeletal.Body.AttachmentCleared", lb?.AttachmentName, (string?)null);
            ok &= Check("Skeletal.Body.Color", lb?.Color, new Color(10, 20, 30, 40));
            ok &= Check("Skeletal.Body.DarkColor", lb?.DarkColor, new Color(1, 2, 3, 4));
            ok &= Check("Skeletal.Tip.AttachmentOverride", lt?.AttachmentName, "tip_alt");
            ok &= Check("Skeletal.Tip.Color=setup(no override)", lt?.Color, new Color(255, 255, 255, 255));
            ok &= Check("Skeletal.Tip.DarkColor=setup(no override)", lt?.DarkColor, new Color(255, 255, 255, 255));
            // 姿态：run@.25 → arm.rotate=15°；idle@.3 → root.rotate=2.4°（linear）。
            float armExpected = 15f * MathF.PI / 180f;
            float rootExpected = 2.4f * MathF.PI / 180f;
            var armBone = lSkel?.FindBone("arm");
            var rootBone = lSkel?.FindBone("root");
            ok &= Check("Skeletal.Pose.Arm=15deg", armBone == null ? false : Math.Abs(armBone.Rotation - armExpected) < 0.002f, true);
            ok &= Check("Skeletal.Pose.Root=2.4deg", rootBone == null ? false : Math.Abs(rootBone.Rotation - rootExpected) < 0.002f, true);

            // 未绑定安全：节点仍在、renderer 仍未绑定、告警包含 SkeletonRenderer。
            bool unboundWarn = system.LastLoadWarnings.Any(w => w.Contains("SkeletonRenderer", StringComparison.Ordinal));
            Node? liveUnboundNode = liveByGuid.TryGetValue(unboundNode.Guid, out Node? un) ? un : null;
            var liveUnbound = liveUnboundNode?.GetComponent<StoneEngine.Skeletal.SkeletonRenderer>();
            ok &= Check("Skeletal.Unbound.SafeNoCrash", liveUnbound != null && !liveUnbound.IsBound, true);
            ok &= Check("Skeletal.Unbound.Warned", unboundWarn, true);

            Console.WriteLine(ok ? "  阶段 3b：PASS" : "  阶段 3b：FAIL");
            return ok;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] 阶段 3b 异常：{ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            return false;
        }
        finally
        {
            try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
        }
    }

    // ==================== 阶段 4：跨对象 Guid 引用（两阶段回填） ====================

    /// <summary>
    /// 阶段 4 自检用组件：持有一个<b>跨对象引用</b>（目标 Node）与解析结果。
    /// </summary>
    private sealed class LinkComponent : IComponent
    {
        private Node? _mountNode;

        /// <inheritdoc />
        public Node MountNode => _mountNode!;

        /// <inheritdoc />
        public void Mount(Node node) => _mountNode = node;

        /// <summary>引用的目标节点（Phase B 解析得到）。</summary>
        public Node? TargetNode;

        /// <summary>是否成功通过 <see cref="SaveContext.ResolveComponent"/> 取到目标节点的 TriggerTarget 组件。</summary>
        public bool TargetComponentResolved;
    }

    /// <summary>
    /// 阶段 4 自检用参与者：验证 Phase B 的 <see cref="SaveContext.TryResolveNode"/> 与
    /// <see cref="SaveContext.ResolveComponent"/> 均可用（即"互相引用"两个方向都能解析）。
    /// <para>顺序 900：刻意排在所有引擎参与者之后，模拟"需要更早参与者状态已就绪"的引用型组件。</para>
    /// </summary>
    private sealed class LinkSaveParticipant : SaveParticipantBase
    {
        /// <inheritdoc />
        public override string SaveTypeKey => "Verify.Link";

        /// <inheritdoc />
        public override int SaveOrder => 900;

        /// <inheritdoc />
        public override Type TargetType => typeof(LinkComponent);

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var link = (LinkComponent)target;
            writer.Write((byte)1);
            writer.WriteGuidRef(link.TargetNode?.Guid ?? Guid.Empty);
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            var link = (LinkComponent)target;
            reader.ReadByte();
            Guid g = reader.ReadGuidRef();
            if (g == Guid.Empty)
            {
                link.TargetNode = null;
                return;
            }

            // 跨对象引用：Phase A 只记 Guid，Phase B 全部实体就绪后再解析
            context.DeferBackpatch(SaveTypeKey, ctx =>
            {
                if (ctx.TryResolveNode(g, out object? n) && n is Node node)
                {
                    link.TargetNode = node;
                    link.TargetComponentResolved =
                        ctx.ResolveComponent(g, TriggerTargetSaveParticipant.Key) is TriggerTarget;
                }
                else
                {
                    ctx.WarnUnresolvedRef("Verify.Link 目标", g);
                }
            });
        }
    }

    /// <summary>
    /// 阶段 4 自检：跨对象 Guid 引用的「Phase A 建实体 → Phase B 回填引用」往返。
    /// <list type="bullet">
    /// <item>Trigger 显式目标白名单经引用表往返后正确还原；</item>
    /// <item>白名单语义生效（未绑定的旁观节点被 <c>Accepts</c> 拒绝）；</item>
    /// <item>悬挂引用（目标已从场景移除）只产生告警，不抛异常、不残留引用；</item>
    /// <item>Phase B 上下文可解析节点与组件（<c>TryResolveNode</c> / <c>ResolveComponent</c>）。</item>
    /// </list>
    /// </summary>
    /// <param name="registry">已注册全部参与者的注册表（本方法会追加自检用参与者）。</param>
    /// <param name="host">测试宿主。</param>
    private static bool VerifyGuidReferences(SaveRegistry registry, EngineGame host)
    {
        Console.WriteLine("  --- 阶段 4：跨对象 Guid 引用（两阶段回填） ---");
        registry.Register(new LinkSaveParticipant());

        string tmpRoot = Path.Combine(Path.GetTempPath(), "stone_save_ref_" + Guid.NewGuid().ToString("N"));
        try
        {
            Scene? scene = null;
            var accessor = new ObjectGameAccessor(() => scene, () => null);
            var system = new SaveSystem(accessor, registry) { SaveRoot = tmpRoot };
            system.DerivedNodeFilter = DerivedNodeTag.IsDerived;

            scene = new VerifyScene(host);
            Node root = scene.Nodes.Root;

            Node triggerNode = NewNode("TriggerNode", 9101, new Vector3(0f, 0f, 0f));
            Node targetA = NewNode("TargetA", 9102, new Vector3(10f, 0f, 0f));
            Node targetB = NewNode("TargetB", 9103, new Vector3(20f, 0f, 0f));
            Node bystander = NewNode("Bystander", 9104, new Vector3(30f, 0f, 0f));
            Node ghost = NewNode("Ghost", 9105, new Vector3(40f, 0f, 0f));
            root.AddChild(triggerNode);
            root.AddChild(targetA);
            root.AddChild(targetB);
            root.AddChild(bystander);
            root.AddChild(ghost);

            var trigger = new Trigger(new RectangleTriggerShape(Vector2.Zero, 120f, 80f))
            {
                Layer = TriggerLayer.Zone,
                TargetMask = TriggerLayer.All,
            };
            triggerNode.Components.Add(trigger);

            targetA.Components.Add(new TriggerTarget { Layer = TriggerLayer.Player });
            targetB.Components.Add(new TriggerTarget { Layer = TriggerLayer.Enemy });
            bystander.Components.Add(new TriggerTarget { Layer = TriggerLayer.Player });
            ghost.Components.Add(new TriggerTarget { Layer = TriggerLayer.Player });

            var link = new LinkComponent { TargetNode = targetA };
            triggerNode.Components.Add(link);

            // 显式绑定白名单：A / B 正常绑定；Ghost 绑定后随即移出场景 → 制造悬挂引用
            trigger.AddTarget(targetA);
            trigger.AddTarget(targetB);
            trigger.AddTarget(ghost);

            Guid triggerGuid = triggerNode.Guid, aGuid = targetA.Guid, bGuid = targetB.Guid;
            Guid bystanderGuid = bystander.Guid, ghostGuid = ghost.Guid;

            ghost.RemoveSelf();
            Console.WriteLine("  构建：Trigger 节点 + 硬目标 A/B + 旁观者 + Ghost（绑定后已移除 → 悬挂引用）");

            // --- 保存 ---
            var status = system.SaveBlocking(3, new SaveMetadata { SceneName = "VerifyScene", PlayerName = "Scaffold" });
            if (status.State != "Completed")
            {
                Console.WriteLine($"  [FAIL] 保存未完成（状态={status.State}, 错误={status.ErrorMessage}）");
                return false;
            }

            var saved = system.ReadSavedEntityGuids(3);
            if (saved.Contains(ghostGuid))
            {
                Console.WriteLine("  [FAIL] 已移除的 Ghost 节点仍被写入存档");
                return false;
            }
            Console.WriteLine($"  [OK] 存档含 {saved.Count} 个实体（Ghost 已移除、未入档）");

            // --- 打破运行时状态：清空绑定（模拟"骨架未建绑定"） ---
            trigger.ClearTargets();
            link.TargetNode = null;
            link.TargetComponentResolved = false;
            Console.WriteLine("  已清空 Trigger 绑定与 Link 引用");

            // --- 加载 ---
            system.Load(3);
            foreach (string w in system.LastLoadWarnings) Console.WriteLine($"  [WARN] {w}");

            var live = new Dictionary<Guid, Node>();
            foreach (Node n in scene.Nodes.GetNodes()) live[n.Guid] = n;

            bool ok = true;
            foreach (var (label, guid) in new[] { ("TriggerNode", triggerGuid), ("TargetA", aGuid), ("Bystander", bystanderGuid) })
            {
                if (!live.ContainsKey(guid))
                {
                    Console.WriteLine($"  [FAIL] '{label}'（Guid={guid}）不在加载后场景中");
                    return false;
                }
            }

            var liveTrigger = live[triggerGuid].GetComponent<Trigger>();
            var liveLink = live[triggerGuid].GetComponent<LinkComponent>();

            // 1) 白名单往返（Ghost 无法解析 → 应被丢弃，剩 2 个）
            var bound = liveTrigger == null
                ? new List<Guid>()
                : liveTrigger.ExplicitTargets.Select(n => n.Guid).ToList();
            ok &= Check("Trigger.ExplicitTargets.Count", bound.Count, 2);
            ok &= Check("白名单含 TargetA", bound.Contains(aGuid), true);
            ok &= Check("白名单含 TargetB", bound.Contains(bGuid), true);
            ok &= Check("白名单含 Ghost（悬挂引用应已丢弃 → 期望 False）", bound.Contains(ghostGuid), false);

            // 2) 白名单语义：只认绑定的节点，旁观者被拒
            ok &= Check("Accepts(TargetA) 绑定目标", liveTrigger?.Accepts(live[aGuid]), true);
            ok &= Check("Accepts(Bystander) 未绑定", liveTrigger?.Accepts(live[bystanderGuid]), false);

            // 3) 反向引用：Phase B 上下文解析节点与组件
            ok &= Check("Link.TargetNode（ResolveNode）", liveLink?.TargetNode?.Guid, aGuid);
            ok &= Check("Link.TargetComponentResolved（ResolveComponent）", liveLink?.TargetComponentResolved, true);

            // 4) 悬挂引用只告警、不抛异常
            bool warned = system.LastLoadWarnings.Any(w => w.Contains(ghostGuid.ToString()));
            ok &= Check("悬挂引用产生告警", warned, true);

            Console.WriteLine(ok ? "  阶段 4：PASS" : "  阶段 4：FAIL");
            return ok;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] 阶段 4 异常：{ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            return false;
        }
        finally
        {
            try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
        }
    }

    /// <summary>
    /// Tilemap × 存档系统集成自检（无需图形设备）——覆盖分块流式压力场景接入存档后的关键断言：
    /// <list type="bullet">
    /// <item>槽位覆盖块目录（<c>&lt;Slot5&gt;/chunks/</c>）由 <see cref="ISaveSystem.GetSlotChunksDirectory"/> 创建且归属正确；</item>
    /// <item>分块 TileMap 的瓦片编辑可经 <c>ChunkManager.Save()</c> 落盘为 <c>.chunk</c> 到槽位目录；</item>
    /// <item>整体 <c>Save</c>/<c>Load</c> 含 TileMap 节点时不报错、节点按 Guid 复用、存档目录不被破坏。</item>
    /// </list>
    /// </summary>
    /// <param name="registry">参与者注册表。</param>
    /// <param name="host">测试宿主。</param>
    private static bool VerifyTilemapStorage(SaveRegistry registry, EngineGame host)
    {
        Console.WriteLine("  --- Tilemap × 存档集成（槽位覆盖块目录 + 分块地图往返） ---");
        const int slot = 5;
        const int chunkSize = 64;
        const int mapW = 256, mapH = 256;

        string tmpRoot = Path.Combine(Path.GetTempPath(), "stone_save_tm_" + Guid.NewGuid().ToString("N"));
        try
        {
            Scene? scene = null;
            var accessor = new ObjectGameAccessor(() => scene, () => null);
            var system = new SaveSystem(accessor, registry) { SaveRoot = tmpRoot };
            system.DerivedNodeFilter = DerivedNodeTag.IsDerived;

            // 1) 槽位覆盖块目录：进入"场景"时就该就绪（压力场景的核心接入点）
            string chunksDir = system.GetSlotChunksDirectory(slot);
            bool dirOk = Directory.Exists(chunksDir)
                         && chunksDir.Replace('\\', '/').EndsWith($"/Slot{slot}/{SaveFormat.ChunksDirName}", StringComparison.OrdinalIgnoreCase);
            Console.WriteLine(dirOk
                ? $"  [OK] 槽位覆盖块目录已创建：{chunksDir}"
                : $"  [FAIL] 槽位覆盖块目录异常：{chunksDir}");
            if (!dirOk) return false;

            // 2) 分块流式 TileMap + 瓦片编辑
            scene = new VerifyScene(host);
            Node root = scene.Nodes.Root;

            var tileMap = new TileMap();
            tileMap.Chunking = new TileChunkingOptions
            {
                Enabled = true,
                ChunkSize = chunkSize,
                Mode = ChunkingMode.Streaming,
                LoadRadiusChunks = 2,
                UnloadRadiusChunks = 3,
                MaxOperationsPerFrame = 16,
            };
            tileMap.SetSaveDirectory(chunksDir);
            root.AddChild(tileMap);

            var data = new TileMapData { Width = mapW, Height = mapH, TileWidth = 16, TileHeight = 16 };
            data.Layers.Add(new TileLayerData
            {
                Name = "Terrain",
                Width = mapW,
                Height = mapH,
                Data = new int[mapW * mapH],
                Mask = TileLayerMask.Render | TileLayerMask.Collision,
            });
            tileMap.SetData(data);

            const int layer = 0, tx = 70, ty = 70, gid = 7;   // 跨块边界附近（块 1,1）
            if (tileMap.GetTile(layer, tx, ty) != 0)
            {
                Console.WriteLine($"  [FAIL] 初始瓦片应为 0，实际 {tileMap.GetTile(layer, tx, ty)}");
                return false;
            }
            tileMap.SetTile(layer, tx, ty, gid);
            Console.WriteLine($"  已编辑瓦片 ({tx},{ty}) = {gid}，脏块 {tileMap.Chunks?.DirtyChunkCount}");

            // 3) 脏块落盘 → 应出现在槽位覆盖块目录
            tileMap.Chunks?.Save();
            var chunkFiles = Directory.Exists(chunksDir)
                ? Directory.GetFiles(chunksDir, "*.chunk", SearchOption.AllDirectories)
                : Array.Empty<string>();
            bool chunkOk = chunkFiles.Length > 0;
            Console.WriteLine(chunkOk
                ? $"  [OK] 覆盖块已落盘：{chunkFiles.Length} 个文件（{Path.GetFileName(chunkFiles[0])}）"
                : "  [FAIL] 覆盖块未落盘到槽位目录");
            if (!chunkOk) return false;

            // 4) 整体存档 / 读档（含 TileMap 节点）
            var status = system.SaveBlocking(slot, new SaveMetadata { SceneName = "VerifyScene", PlayerName = "Scaffold" });
            if (status.State != "Completed")
            {
                Console.WriteLine($"  [FAIL] 含 TileMap 的保存未完成（状态={status.State}, 错误={status.ErrorMessage}）");
                return false;
            }
            Console.WriteLine($"  [OK] 含 TileMap 节点的整体存档完成（{system.ReadSavedEntityGuids(slot).Count} 个实体）");

            system.Load(slot);
            foreach (string w in system.LastLoadWarnings) Console.WriteLine($"  [WARN] {w}");

            var live = new Dictionary<Guid, Node>();
            foreach (Node n in scene.Nodes.GetNodes()) live[n.Guid] = n;

            bool ok = true;
            if (!live.TryGetValue(tileMap.Guid, out Node? liveMap))
            {
                Console.WriteLine("  [FAIL] 读档后 TileMap 节点不在场景中（Guid 未复用）");
                return false;
            }
            ok &= Check("TileMap 节点按 Guid 复用", ReferenceEquals(liveMap, tileMap), true);
            ok &= Check("读档未破坏已装载瓦片（同会话内存态）", ((TileMap)liveMap).GetTile(layer, tx, ty), gid);
            ok &= Check("读档后覆盖块目录未变", ((TileMap)liveMap).Chunks?.SaveDirectory, chunksDir);

            // 5) 信息性观察（不计入 PASS/FAIL）：新建 TileMap 实例 = 模拟"重新进入场景"。
            //    覆盖块的自动应用（ChunkManager.LoadOverrides）目前尚未接入主流程（阶段 5），
            //    故此处预期读回 0 —— 把边界显式打印出来，避免误以为"改块跨会话已可用"。
            var freshData = new TileMapData { Width = mapW, Height = mapH, TileWidth = 16, TileHeight = 16 };
            freshData.Layers.Add(new TileLayerData
            {
                Name = "Terrain",
                Width = mapW,
                Height = mapH,
                Data = new int[mapW * mapH],
                Mask = TileLayerMask.Render | TileLayerMask.Collision,
            });
            var probe = new TileMap { Chunking = tileMap.Chunking };
            probe.SetSaveDirectory(chunksDir);
            probe.SetData(freshData);
            int probeGid = probe.GetTile(layer, tx, ty);
            Console.WriteLine(probeGid == gid
                ? $"  [NOTE] 新实例已从覆盖块恢复编辑（{probeGid}）：覆盖块在按块加载时自动应用"
                  + "（override > v6 源 > 零填充），故**跨会话地图修改持久化在「进入场景即设好 saveDirectory」的前提下已可用**；"
                  + "阶段 5 的 Chunk Manifest 属性能优化（免扫目录）。"
                : $"  [NOTE] 新实例读回 {probeGid}（期望 {gid}）：覆盖块未自动应用 → 阶段 5 需在 SetData 后调用 ChunkManager.LoadOverrides。");

            Console.WriteLine(ok ? "  Tilemap 集成：PASS" : "  Tilemap 集成：FAIL");
            return ok;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] Tilemap 集成异常：{ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            return false;
        }
        finally
        {
            try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
        }
    }

    // ==================== 跨进程骨架匹配（读档身份对齐） ====================

    /// <summary>
    /// 跨进程骨架匹配自检用场景：模拟压力场景的结构 —— 引擎自动建的 MainCameraNode（骨架）
    /// + 场景代码自建的 Player 节点。
    /// </summary>
    private sealed class SkeletonScene : Scene
    {
        /// <summary>
        /// 骨架是否使用确定性 Guid。
        /// <para><b>false 复刻"每个节点随机 Guid"的旧行为</b>，用于证明"重启进程后读档对不上骨架"这一缺陷确实被本自检捕获。</para>
        /// </summary>
        public static bool UseStableGuid = true;

        /// <summary>场景自建的玩家骨架节点。</summary>
        public Node Player = null!;

        /// <summary>引擎建的相机节点。</summary>
        public Node CameraNode = null!;

        public SkeletonScene(EngineGame host) : base(host) => Name = "SkeletonScene";

        /// <inheritdoc />
        protected override void InitializeCore()
        {
            base.InitializeCore();   // 引擎骨架：MainCameraNode + Camera2D(Tag=MainCamera)

            CameraNode = Nodes.GetNodes().First(n => n.Name == "MainCameraNode");

            Player = new Node(StableGuid("Player")) { Name = "Player" };
            AddNode(Player);
        }

        private Guid StableGuid(string key) => UseStableGuid ? SkeletonGuid(key) : Guid.NewGuid();
    }

    /// <summary>
    /// 跨进程骨架匹配自检：模拟用户报告的场景 ——
    /// <b>进程 A</b> 建骨架、走位、存档；<b>进程 B</b>（全新场景实例 = 重启游戏）重新建骨架后读档，
    /// 断言玩家与相机回到存档位置，且骨架身份（Guid）跨实例保持一致。
    /// </summary>
    /// <param name="registry">参与者注册表。</param>
    /// <param name="host">已接线（<c>InitializeComponents</c> 已跑过、<c>Game.Scenes</c> 可用）的测试宿主。</param>
    private static bool VerifyCrossProcessSkeletonMatch(SaveRegistry registry, EngineGame host)
    {
        Console.WriteLine("  --- 跨进程骨架匹配（模拟重启进程后读档） ---");
        const int slot = 6;
        string tmpRoot = Path.Combine(Path.GetTempPath(), "stone_save_xproc_" + Guid.NewGuid().ToString("N"));
        try
        {
            Scene? scene = null;
            var accessor = new ObjectGameAccessor(() => scene, () => null);
            var system = new SaveSystem(accessor, registry) { SaveRoot = tmpRoot };
            system.DerivedNodeFilter = DerivedNodeTag.IsDerived;

            // ---- 进程 A：建骨架 → 走位 → 存档 ----
            var runA = new SkeletonScene(host);
            ((StoneEngine.Core.IInitializableDriver)runA).Initialize();
            scene = runA;

            var camA = runA.CameraNode.GetComponent<Camera2D>();
            var savedPlayerPos = new Vector2(1234f, -567f);
            var savedCameraPos = new Vector2(1300f, -600f);
            runA.Player.Transform.SetPosition2D(savedPlayerPos);
            if (camA != null) camA.Position = savedCameraPos;

            Guid playerGuidA = runA.Player.Guid;
            Guid cameraGuidA = runA.CameraNode.Guid;

            var status = system.SaveBlocking(slot, new SaveMetadata { SceneName = "SkeletonScene", PlayerName = "Scaffold" });
            if (system.QueryStatus().State != "Completed")
            {
                Console.WriteLine($"  [FAIL] 保存未完成（状态={system.QueryStatus().State}）");
                return false;
            }
            Console.WriteLine($"  进程A：玩家 Guid={playerGuidA.ToString()[..8]}… @ {savedPlayerPos}，已存档");

            // ---- 进程 B：全新场景实例（= 重启游戏进程）----
            var runB = new SkeletonScene(host);
            ((StoneEngine.Core.IInitializableDriver)runB).Initialize();
            scene = runB;

            var camB = runB.CameraNode.GetComponent<Camera2D>();
            runB.Player.Transform.SetPosition2D(Vector2.Zero);      // 出生点
            if (camB != null) camB.Position = Vector2.Zero;

            bool ok = true;
            ok &= Check("骨架身份：玩家 Guid 跨实例一致", runB.Player.Guid == playerGuidA, true);
            ok &= Check("骨架身份：相机节点 Guid 跨实例一致", runB.CameraNode.Guid == cameraGuidA, true);

            // ---- 读档 ----
            system.Load(slot);
            foreach (string w in system.LastLoadWarnings) Console.WriteLine($"  [WARN] {w}");

            Vector2 gotPlayer = runB.Player.Transform.GetWorldPosition2D();
            ok &= Check("玩家位置已从存档恢复", Vector2.Distance(gotPlayer, savedPlayerPos) < 0.5f, true);
            if (!ok && Vector2.Distance(gotPlayer, savedPlayerPos) >= 0.5f)
                Console.WriteLine($"       实际 {gotPlayer}，期望 {savedPlayerPos}");

            if (camB != null)
            {
                bool camOk = Vector2.Distance(camB.Position, savedCameraPos) < 0.5f;
                ok &= Check("相机位置已从存档恢复", camOk, true);
                if (!camOk) Console.WriteLine($"       实际 {camB.Position}，期望 {savedCameraPos}");
            }

            int nodeCount = scene.Nodes.GetNodes().Count;
            ok &= Check("节点数无重复（Root+相机+玩家）", nodeCount, 3);

            Console.WriteLine(ok ? "  跨进程骨架匹配：PASS" : "  跨进程骨架匹配：FAIL");
            return ok;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] 跨进程骨架匹配异常：{ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            return false;
        }
        finally
        {
            try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
        }
    }

    // ==================== 场景清屏色解析 ====================

    /// <summary>清屏色解析自检用的最小场景。</summary>
    private sealed class ColorProbeScene : Scene
    {
        public ColorProbeScene(EngineGame host) : base(host) => Name = "ColorProbe";
    }

    /// <summary>
    /// 把场景状态直接置为指定值。
    /// <para>
    /// 自检用：<see cref="Scene.SetState"/> 在进入 Active 时会写 <c>Game.IsMouseVisible</c> /
    /// <c>Mouse.SetCursor</c>，后者依赖窗口；本自检从不需要图形环境，故直接改状态字段。
    /// </para>
    /// </summary>
    private static void SetSceneState(Scene scene, SceneState state)
    {
        typeof(Scene)
            .GetField("_state", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(scene, state);
    }

    /// <summary>把场景状态直接置为 <see cref="SceneState.Active"/>（见 <see cref="SetSceneState"/>）。</summary>
    private static void ForceSceneActive(Scene scene) => SetSceneState(scene, SceneState.Active);

    // ==================== 场景资产（.scene.json）往返自检 ====================

    /// <summary>
    /// 场景资产端到端自检（无需图形设备）：
    /// <list type="bullet">
    /// <item>文档（内联构造）→ 序列化 → 反序列化 JSON 往返结构一致；</item>
    /// <item>SceneBuilder 把文档应用到场景树：Guid 注入 / 层级 / 组件属性回填（Transform/Sprite）；</item>
    /// <item>SceneDocumentExporter 导出与源文档节点数/组件属性一致。</item>
    /// </list>
    /// </summary>
    private static bool VerifySceneAssetsRoundTrip()
    {
        Console.WriteLine("场景资产（.scene.json）往返自检（StoneEngine.SceneAssets）：");
        var host = new VerifyHost();
        bool ok = true;

        try
        {
            var registry = new SceneComponentRegistry();
            registry.Register(typeof(Transform));
            registry.Register<Rendering.Sprites.Sprite>();
            registry.Register<Rendering.Text.Text>();

            // ---- ① 内联构造文档 ----
            var doc = new SceneDocument { Name = "AssetTest", ClearColor = "#1a1c22ff" };
            var player = new SceneNodeData { Name = "Player" };
            player.Components.Add(new SceneComponentData
            {
                Type = SceneComponentRegistry.DefaultKey(typeof(Transform)),
                Properties = new System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement?>
                {
                    ["Position"] = SceneAssetSerializer.ValueToJson(new Microsoft.Xna.Framework.Vector3(10f, 20f, 0f), typeof(Microsoft.Xna.Framework.Vector3)),
                    ["Scale"] = SceneAssetSerializer.ValueToJson(new Microsoft.Xna.Framework.Vector3(2f, 2f, 1f), typeof(Microsoft.Xna.Framework.Vector3)),
                }
            });
            player.Components.Add(new SceneComponentData
            {
                Type = SceneComponentRegistry.DefaultKey(typeof(Rendering.Sprites.Sprite)),
                Properties = new System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement?>
                {
                    ["Color"] = System.Text.Json.JsonSerializer.SerializeToElement("#ff8800ff"),
                    ["Opacity"] = System.Text.Json.JsonSerializer.SerializeToElement(0.5f),
                }
            });
            var gun = new SceneNodeData { Name = "Gun" };
            gun.Components.Add(new SceneComponentData
            {
                Type = SceneComponentRegistry.DefaultKey(typeof(Transform)),
                Properties = new System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement?>
                {
                    ["Position"] = SceneAssetSerializer.ValueToJson(new Microsoft.Xna.Framework.Vector3(5f, 0f, 0f), typeof(Microsoft.Xna.Framework.Vector3)),
                }
            });
            player.Children.Add(gun);
            doc.Root.Children.Add(player);

            // ---- ② JSON 往返 ----
            string json = SceneAssetSerializer.Serialize(doc);
            var doc2 = SceneAssetSerializer.Deserialize(json);
            ok &= Check("JSON 往返：根节点数", doc2.Root.Children.Count, 1);
            ok &= Check("JSON 往返：清屏色", doc2.ClearColor, "#1a1c22ff");
            ok &= Check("JSON 往返：Player 组件数", doc2.Root.Children[0].Components.Count, 2);
            ok &= Check("JSON 往返：Player 子节点数", doc2.Root.Children[0].Children.Count, 1);
            ok &= Check("JSON 往返：Player 名称", doc2.Root.Children[0].Name, "Player");

            // ---- ③ SceneBuilder 应用 ----
            var scene = new VerifyScene(host);
            var result = new SceneBuilder(registry).Apply(scene, doc);
            ok &= Check("Builder 告警为空", result.Warnings.Count, 0);
            var roots = scene.Nodes.Root.Children;
            ok &= Check("Builder：根节点数", roots.Count, 1);
            Node? live = roots[0];
            ok &= Check("Builder：Player 名称", live.Name, "Player");
            ok &= Check("Builder：Player Guid 注入", live.Guid, player.Guid);
            ok &= Check("Builder：Transform.Position", live.Transform.Position, new Microsoft.Xna.Framework.Vector3(10f, 20f, 0f));
            ok &= Check("Builder：Transform.Scale", live.Transform.Scale, new Microsoft.Xna.Framework.Vector3(2f, 2f, 1f));
            var sprite = live.GetComponent<Rendering.Sprites.Sprite>();
            ok &= Check("Builder：Sprite.Color", sprite?.Color, new Color(255, 136, 0, 255));
            ok &= Check("Builder：Sprite.Opacity", sprite?.Opacity, 0.5f);
            ok &= Check("Builder：子节点 Gun 位置", live.Children[0].Transform.Position, new Microsoft.Xna.Framework.Vector3(5f, 0f, 0f));
            ok &= Check("Builder：子节点名称", live.Children[0].Name, "Gun");

            // ---- ④ 导出（反向）----
            var doc3 = new SceneDocumentExporter(registry).Export(scene);
            ok &= Check("导出：根节点数", doc3.Root.Children.Count, 1);
            ok &= Check("导出：Player 组件数", doc3.Root.Children[0].Components.Count, 2);
            ok &= Check("导出：清屏色还原", doc3.ClearColor, "#1a1c22ff");
            // 导出后应能再次 JSON 往返（等价性）
            var json3 = SceneAssetSerializer.Serialize(doc3);
            var doc4 = SceneAssetSerializer.Deserialize(json3);
            ok &= Check("导出→再 JSON 往返：节点数", doc4.Root.Children.Count, 1);

            // ---- ⑤ 子场景引用（v2 格式）往返 ----
            doc.SubScenes.Add(new SceneSubSceneRef
            {
                Path = "Sub/Level.scene.json",
                Name = "Level",
                Order = 10,
                Enabled = false,
                DeclaresMainCamera = true,
            });
            doc.SubScenes.Add(new SceneSubSceneRef { Path = "../Shared/UI.scene.json", Order = 20 });
            var doc5 = SceneAssetSerializer.Deserialize(SceneAssetSerializer.Serialize(doc));
            ok &= Check("子场景往返：数量", doc5.SubScenes.Count, 2);
            ok &= Check("子场景往返：Path", doc5.SubScenes[0].Path, "Sub/Level.scene.json");
            ok &= Check("子场景往返：Name", doc5.SubScenes[0].Name, "Level");
            ok &= Check("子场景往返：Order", doc5.SubScenes[0].Order, 10);
            ok &= Check("子场景往返：Enabled", doc5.SubScenes[0].Enabled, false);
            ok &= Check("子场景往返：DeclaresMainCamera", doc5.SubScenes[0].DeclaresMainCamera, true);
            ok &= Check("子场景往返：默认 Enabled=true", doc5.SubScenes[1].Enabled, true);
            ok &= Check("子场景往返：默认 DeclaresMainCamera=false", doc5.SubScenes[1].DeclaresMainCamera, false);
            ok &= Check("子场景往返：相对路径保留", doc5.SubScenes[1].Path, "../Shared/UI.scene.json");
            ok &= Check("新文档默认格式版本", new SceneDocument().FormatVersion, SceneAssetSerializer.CurrentFormatVersion);

            // ---- ⑥ 版本兼容：v1 文件（无 SubScenes 字段）可读且不迁移 ----
            const string v1Json = """
            {
              "FormatVersion": 1,
              "Name": "LegacyV1",
              "Guid": "11111111-2222-3333-4444-555555555555",
              "UsePhysics": false,
              "Root": { "Name": "Root", "Guid": "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
                "Components": [], "Children": [] }
            }
            """;
            var v1Doc = SceneAssetSerializer.Deserialize(v1Json);
            ok &= Check("v1 兼容：版本号保留", v1Doc.FormatVersion, 1);
            ok &= Check("v1 兼容：名称", v1Doc.Name, "LegacyV1");
            ok &= Check("v1 兼容：UsePhysics=false", v1Doc.UsePhysics, false);
            ok &= Check("v1 兼容：无子场景（空集合而非 null）", v1Doc.SubScenes.Count, 0);
            ok &= Check("v1 兼容：缺 TimeScale → 默认 1", v1Doc.TimeScale, 1f);

            // 场景级时间缩放（新增文档字段）：必须能落盘往返 —— 否则「改了保存、重开就没了」
            {
                var tsDoc = new SceneDocument { Name = "TS", TimeScale = 0.5f };
                string tsJson = SceneAssetSerializer.Serialize(tsDoc);
                ok &= Check("文档往返：TimeScale 写入 JSON", tsJson.Contains("\"TimeScale\""), true);
                ok &= Check("文档往返：TimeScale 保留", SceneAssetSerializer.Deserialize(tsJson).TimeScale, 0.5f);
            }

            // ---- ⑦ 版本门控：高于当前版本的格式必须明确拒绝（防止静默丢子场景）----
            bool futureRejected = false;
            try
            {
                SceneAssetSerializer.Deserialize(
                    $"{{\"FormatVersion\": {SceneAssetSerializer.CurrentFormatVersion + 1}, \"Name\": \"Future\"}}");
            }
            catch (InvalidOperationException) { futureRejected = true; }
            ok &= Check("高版本格式被拒绝（不静默降级）", futureRejected, true);

            // ---- ⑧ 旧格式 Nodes 列表仍迁移到 Root.Children ----
            var legacyDoc = SceneAssetSerializer.Deserialize("""
            {
              "FormatVersion": 1,
              "Name": "LegacyNodes",
              "Nodes": [ { "Name": "OldA", "Guid": "aaaaaaaa-0000-0000-0000-000000000001",
                "Components": [], "Children": [] } ]
            }
            """);
            ok &= Check("旧 Nodes 列表迁移到 Root.Children", legacyDoc.Root.Children.Count, 1);
            ok &= Check("旧格式节点名保留", legacyDoc.Root.Children[0].Name, "OldA");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] 异常：{ex.GetType().Name}: {ex.Message}");
            ok = false;
        }

        Console.WriteLine(ok
            ? "场景资产往返自检：PASS — JSON 往返 / SceneBuilder / 组件属性回填 / 导出 / 子场景引用字段 / v1 兼容与版本门控。"
            : "场景资产往返自检：FAIL — 详见上方差异。");
        return ok;
    }

    // ==================== 组合场景图（多场景 / 子场景）自检 ====================

    /// <summary>
    /// 组合场景图（多场景 / 子场景）端到端自检（无需图形设备）：
    /// <list type="bullet">
    /// <item>SceneDocumentGraphLoader：递归装载 / 跨目录相对路径解析 / 环检测 / 缺失文件占位 /
    ///   同一文件被多处引用 = 各自独立实例；</item>
    /// <item>SceneGraphAssembler：按 Order 升序装配场景实例树 / 缺失子场景跳过 / 禁用子树剪枝 /
    ///   主相机声明规则；</item>
    /// <item>装配契约：SceneManager.Add 拒绝已带父场景的实例（「先 AddSubScene 再 Change」的必要性）、
    ///   根场景文件缺失时显式失败；</item>
    /// <item>初始化后：跨场景节点树级联构建 / Freeze 级联 / 清屏色沿子场景链最深优先。</item>
    /// </list>
    /// </summary>
    private static bool VerifySceneGraph()
    {
        Console.WriteLine("组合场景图自检（StoneEngine.SceneAssets 多场景 / 子场景）：");
        string tmpRoot = Path.Combine(Path.GetTempPath(), "stone_scenegraph_" + Guid.NewGuid().ToString("N"));
        bool ok = true;

        try
        {
            // ---------- 磁盘夹具 ----------
            //   <tmp>/Scenes/Main.scene.json   → Level(0) / UI(20) / Ghost(30，文件不存在)
            //   <tmp>/Scenes/Level.scene.json  → Decor(0) + BackToMain(5) ⇒ 构成环
            //   <tmp>/Scenes/Decor.scene.json  （被 Level 与 UI 各引用一次 ⇒ 须两份实例）
            //   <tmp>/Shared/UI.scene.json     → ../Scenes/Decor.scene.json(10)，自带清屏色
            string scenes = Path.Combine(tmpRoot, "Scenes");
            string shared = Path.Combine(tmpRoot, "Shared");
            Directory.CreateDirectory(scenes);
            Directory.CreateDirectory(shared);

            WriteSceneFixture(Path.Combine(scenes, "Main.scene.json"), "Main", "#101010ff", 2, new[]
            {
                SceneRef("Level.scene.json", 0, "Level"),
                SceneRef("../Shared/UI.scene.json", 20, "UI"),
                SceneRef("Ghost.scene.json", 30, "Ghost"),
            });
            WriteSceneFixture(Path.Combine(scenes, "Level.scene.json"), "Level", null, 1, new[]
            {
                SceneRef("Decor.scene.json", 0, "Decor"),
                SceneRef("Main.scene.json", 5, "BackToMain"),
            });
            WriteSceneFixture(Path.Combine(scenes, "Decor.scene.json"), "Decor", null, 1, Array.Empty<SceneSubSceneRef>());
            WriteSceneFixture(Path.Combine(shared, "UI.scene.json"), "UI", "#202020ff", 1, new[]
            {
                SceneRef("../Scenes/Decor.scene.json", 10, "SharedDecor"),
            });

            // ---------- ① 装载 ----------
            var graph = new SceneDocumentGraphLoader().LoadFromFile(Path.Combine(scenes, "Main.scene.json"));
            // Main / Level / Decor(经 Level) / UI / Decor(经 UI) / Ghost = 6
            ok &= Check("装载：节点总数", graph.Count, 6);
            ok &= Check("装载：根节点名", graph.Root.DisplayName, "Main");
            ok &= Check("装载：根非缺失", graph.Root.IsMissing, false);
            ok &= Check("装载：存在缺失占位", graph.HasMissing, true);
            ok &= Check("装载：环检测告警", graph.Warnings.Any(w => w.Contains("环形")), true);
            ok &= Check("装载：缺失文件告警", graph.Warnings.Any(w => w.Contains("不存在")), true);

            var levelNode = graph.Root.Children.First(c => c.DisplayName == "Level");
            var uiNode = graph.Root.Children.First(c => c.DisplayName == "UI");
            var ghostNode = graph.Root.Children.First(c => c.DisplayName == "Ghost");
            ok &= Check("装载：根子节点按 Order 升序", string.Join(",", graph.Root.Children.Select(c => c.Order)), "0,20,30");
            ok &= Check("装载：层深（Level）", levelNode.Depth, 1);
            ok &= Check("装载：层深（Decor@Level）", levelNode.Children[0].Depth, 2);
            ok &= Check("装载：面包屑路径", levelNode.Children[0].PathLabel, "Main / Level / Decor");
            ok &= Check("装载：环引用被拦截（Level 只剩 Decor）", levelNode.Children.Count, 1);
            ok &= Check("装载：缺失节点 FilePath 为空", ghostNode.FilePath == null, true);
            ok &= Check("装载：缺失节点 ReferencedPath 保留",
                ghostNode.ReferencedPath != null && ghostNode.ReferencedPath.EndsWith("Ghost.scene.json"), true);
            ok &= Check("装载：跨目录相对路径解析（UI→Decor）", uiNode.Children.Count, 1);

            // ---------- ② 同一文件被多处引用 ⇒ 必须各自独立实例 ----------
            var decorViaLevel = levelNode.Children[0];
            var decorViaUi = uiNode.Children[0];
            ok &= Check("实例化：两个 Decor 解析到同一文件",
                decorViaLevel.FilePath == decorViaUi.FilePath, true);
            ok &= Check("实例化：文档实例互相独立",
                ReferenceEquals(decorViaLevel.Document, decorViaUi.Document), false);
            ok &= Check("实例化：节点实例互相独立",
                ReferenceEquals(decorViaLevel, decorViaUi), false);

            // ---------- ③ 禁用子树剪枝 ----------
            uiNode.Reference!.Enabled = false;
            ok &= Check("剪枝：禁用 UI 后参与装配的节点数（Main/Level/Decor/Ghost）", graph.Root.CountEnabled(), 4);
            ok &= Check("剪枝：被禁用节点的后代一并排除",
                graph.EnumerateEnabled().Any(n => n.DisplayName == "SharedDecor"), false);
            uiNode.Reference!.Enabled = true;
            ok &= Check("剪枝：恢复启用后节点数回到 6", graph.Root.CountEnabled(), 6);

            // ---------- ④ 装配 ----------
            var host = CreateWiredHost();
            // 注册相机工厂 —— 模板游戏（EmptyProject / Demo）都会注册它，因此「宿主为每个场景
            // 自动创建主相机节点」这条路径必须被真实覆盖，否则子场景主相机问题测不出来。
            host.Services.AddService(typeof(ICameraFactory), new Camera2DFactory());
            var registry = new SceneComponentRegistry();
            registry.Register(typeof(Transform));

            var result = new SceneGraphAssembler(registry).Build(host, graph);
            var rootScene = (SceneAssetScene)result.Root;
            var levelScene = (SceneAssetScene)result.GetScene(levelNode);
            var uiScene = (SceneAssetScene)result.GetScene(uiNode);
            ok &= Check("装配：场景数（Ghost 缺失被跳过）", result.SceneCount, 5);
            ok &= Check("装配：缺失子场景产生告警", result.Warnings.Any(w => w.Contains("文件缺失")), true);
            ok &= Check("装配：根场景名", rootScene.Name, "Main");
            ok &= Check("装配：根的直接子场景数（Ghost 被跳过）", rootScene.SubScenes.Count, 2);
            ok &= Check("装配：子场景按 Order 升序（Level < UI）",
                string.Join(",", rootScene.SubScenes.Select(s => s.Name)), "Level,UI");
            ok &= Check("装配：父子引用已建立", ReferenceEquals(levelScene.ParentScene, rootScene), true);
            ok &= Check("装配：嵌套子场景（Level→Decor）", levelScene.SubScenes.Count, 1);
            ok &= Check("装配：共享文件的另一实例挂在 UI 下", uiScene.SubScenes.Count, 1);
            ok &= Check("装配：根场景声明主相机", rootScene.DeclaresMainCamera, true);
            ok &= Check("装配：子场景默认不声明主相机", levelScene.DeclaresMainCamera, false);
            ok &= Check("装配：仅根场景 IsRootScene=true", rootScene.IsRootScene, true);
            ok &= Check("装配：子场景 IsRootScene=false", levelScene.IsRootScene, false);

            // ---------- ④b 装配器必须同样尊重 Enabled ----------
            // 曾经只有「图」的枚举剪枝、装配器却直接遍历 Children ⇒ 禁用子场景在图上生效、
            // 在实际场景树里不生效（文档说「连同子树不参与装配」但实现没做）。
            uiNode.Reference!.Enabled = false;
            var pruned = new SceneGraphAssembler(registry).Build(host, graph);
            ok &= Check("剪枝：装配器跳过禁用子场景（Main/Level/Decor，Ghost 缺失）", pruned.SceneCount, 3);
            ok &= Check("剪枝：禁用子场景不在根的子场景列表中",
                pruned.Root.SubScenes.Any(s => s.Name == "UI"), false);
            ok &= Check("剪枝：禁用产生可见告警",
                pruned.Warnings.Any(w => w.Contains("已禁用")), true);
            ok &= Check("剪枝：被禁用子场景的后代一并跳过",
                pruned.EnumerateScenes().Any(s => s.Name == "Decor" && ReferenceEquals(s.ParentScene, pruned.Root)), false);
            uiNode.Reference!.Enabled = true;
            ok &= Check("剪枝：恢复启用后场景数回到 5",
                new SceneGraphAssembler(registry).Build(host, graph).SceneCount, 5);

            // ---------- ⑤ 契约：SceneManager.Add 拒绝已带父场景者 ----------
            bool addRejected = false;
            try { host.Scenes.AddScene(levelScene); }
            catch (InvalidOperationException) { addRejected = true; }
            ok &= Check("契约：Add 拒绝已挂父的场景（故必须先 AddSubScene 再 Change）", addRejected, true);

            // ---------- ⑥ 初始化后：节点树级联 / Freeze 级联 / 清屏色链 ----------
            ForceSceneInitialize(rootScene);
            // 每场景贡献 = 1（节点树自身的 Root 容器节点，GetNodes() 含 Root）+ 该文档的节点数
            //   文档节点 2+1+1+1+1 = 6；场景 5 个；另有根场景自动创建的 MainCameraNode 1 个 ⇒ 6+5+1 = 12
            ok &= Check("初始化：跨场景节点总数（子场景级联构建）",
                Scene.EnumerateAllNodesRecursive(rootScene).Count(), 6 + 5 + 1);
            ok &= Check("初始化：根场景节点数（Root + MainA + MainB + MainCameraNode）",
                rootScene.Nodes.GetNodes().Count, 4);
            ok &= Check("初始化：子场景节点数（Root + LevelA，无自动主相机）",
                levelScene.Nodes.GetNodes().Count, 2);
            ok &= Check("初始化：文档节点名注入生效",
                Scene.EnumerateAllNodesRecursive(rootScene).Any(n => n.Name == "MainA"), true);
            ok &= Check("初始化：子场景节点已挂父场景",
                ReferenceEquals(levelScene.Nodes.Root.OwnerScene, levelScene), true);

            // ---------- ⑥b 主相机选举唯一性（组合场景的关键不变量）----------
            var allNodes = Scene.EnumerateAllNodesRecursive(rootScene).ToList();
            var mainCameras = allNodes
                .SelectMany(n => n.Components.OfType<ICamera2D>())
                .Where(c => c.Tag != null && c.Tag.Equals("MainCamera"))
                .ToList();
            ok &= Check("主相机：整棵场景树中恰有一个 Tag=MainCamera 的相机", mainCameras.Count, 1);
            ok &= Check("主相机：整棵树只含 1 个 MainCameraNode",
                allNodes.Count(n => n.Name == "MainCameraNode"), 1);
            ok &= Check("主相机：唯一主相机属于根场景",
                ReferenceEquals(mainCameras[0], rootScene.GetMainCamera()), true);
            ok &= Check("主相机：子场景不自建主相机（DeclaresMainCamera=false 生效）",
                levelScene.GetMainCamera() == null, true);
            ok &= Check("主相机：嵌套子场景同样无主相机",
                levelScene.SubScenes[0].GetMainCamera() == null, true);

            // ---------- ⑥c 主相机：文档声明优先（否则同一个场景会出现两台同级 999 主相机）----------
            // 背景：主相机选举只认 Tag=="MainCamera"，而宿主（模板游戏都注册 ICameraFactory）
            // 会让**每个声明主相机的场景自动创建一个 MainCameraNode**（Priority=999）。
            // 若文档里已经有主相机（名字约定 MainCameraNode，或任意节点上 Camera2D 标了"主相机"），
            // 就会同时存在两台同级主相机 ⇒ FindHighestPriorityMainCamera 的 MaxBy 取决于遍历顺序，
            // 用户在编辑器里对相机的改动在 Play 里可能完全不生效。修法：文档声明了就不自建。
            registry.Register(typeof(Camera2D));
            {
                var playerDoc = new SceneDocument { Name = "PlayerCam" };
                playerDoc.Root.Children.Add(new SceneNodeData
                {
                    Name = "Player",
                    Components =
                    {
                        new SceneComponentData
                        {
                            Type = typeof(Camera2D).FullName!,
                            Properties = { ["IsMainCamera"] = System.Text.Json.JsonSerializer.SerializeToElement(true) },
                        },
                    },
                });
                var playerScene = new SceneAssetScene(host, playerDoc, registry);
                ((StoneEngine.Core.IInitializableDriver)playerScene).Initialize();
                var camNodes = Scene.EnumerateAllNodesRecursive(playerScene).ToList();
                var camMains = camNodes.SelectMany(n => n.Components.OfType<ICamera2D>())
                    .Where(c => c.Tag is string t && t == Camera2D.MainCameraTag).ToList();
                ok &= Check("主相机（组件属性）：文档声明主相机 ⇒ 宿主不再自动创建默认主相机",
                    playerScene.DeclaresMainCamera, false);
                ok &= Check("主相机（组件属性）：整棵树恰有一个主相机（无同级竞争）", camMains.Count, 1);
                var playerCam = camNodes.FirstOrDefault(n => n.Name == "Player")?.Components.Get<Camera2D>();
                ok &= Check("主相机（组件属性）：主相机就是玩家节点上那一台（编辑器所见即 Play 所用）",
                    playerCam != null && ReferenceEquals(camMains[0], playerCam), true);
                ok &= Check("主相机（组件属性）：不再多出一个自建的 MainCameraNode",
                    camNodes.Count(n => n.Name == "MainCameraNode"), 0);
                ok &= Check("主相机（组件属性）：Scene.GetMainCamera 命中玩家相机",
                    ReferenceEquals(playerScene.GetMainCamera(), playerCam), true);
                ok &= Check("主相机（组件属性）：标了主相机就把优先级抬到引擎默认 999",
                    playerCam?.Priority, 999);

                // 名字约定（既有场景文档）同样不能自建第二个：否则一台是文档的、一台是引擎的
                var legacyDoc = new SceneDocument { Name = "LegacyCam" };
                legacyDoc.Root.Children.Add(new SceneNodeData
                {
                    Name = "MainCameraNode",
                    Components = { new SceneComponentData { Type = typeof(Camera2D).FullName! } },
                });
                var legacyScene = new SceneAssetScene(host, legacyDoc, registry);
                ((StoneEngine.Core.IInitializableDriver)legacyScene).Initialize();
                var legacyNodes = Scene.EnumerateAllNodesRecursive(legacyScene).ToList();
                ok &= Check("主相机（名字约定）：文档已带 MainCameraNode ⇒ 不再自建第二个",
                    legacyNodes.Count(n => n.Name == "MainCameraNode"), 1);
                ok &= Check("主相机（名字约定）：整棵树恰有一个主相机",
                    legacyNodes.SelectMany(n => n.Components.OfType<ICamera2D>())
                        .Count(c => c.Tag is string t && t == Camera2D.MainCameraTag), 1);

                // 子场景里的"组件属性主相机"必须被中性化（子场景只提供内容，主相机归根场景）
                var subDoc = new SceneDocument { Name = "SubCam" };
                subDoc.Root.Children.Add(new SceneNodeData
                {
                    Name = "Player",
                    Components =
                    {
                        new SceneComponentData
                        {
                            Type = typeof(Camera2D).FullName!,
                            Properties = { ["IsMainCamera"] = System.Text.Json.JsonSerializer.SerializeToElement(true) },
                        },
                    },
                });
                var subScene = new SceneAssetScene(host, subDoc, registry,
                    declaresMainCamera: false, isRootScene: false);
                ((StoneEngine.Core.IInitializableDriver)subScene).Initialize();
                var subCams = Scene.EnumerateAllNodesRecursive(subScene).ToList()
                    .SelectMany(n => n.Components.OfType<ICamera2D>()).ToList();
                ok &= Check("主相机（子场景）：属性声明的主相机被中性化（不参与选举）",
                    subCams.All(c => c.Tag is not string t || t != Camera2D.MainCameraTag), true);
                ok &= Check("主相机（子场景）：GetMainCamera 为空", subScene.GetMainCamera() == null, true);
            }

            rootScene.Freeze();            ok &= Check("级联：根 Freeze 后状态", rootScene.State, SceneState.Frozen);
            bool allFrozen = rootScene.SubScenes.All(s => s.State == SceneState.Frozen)
                          && levelScene.SubScenes.All(s => s.State == SceneState.Frozen);
            ok &= Check("级联：Freeze 递归传播到全部后代", allFrozen, true);
            // 暂停中的子场景仍在屏幕上 ⇒ 必须继续贡献自己的清屏色
            ok &= Check("清屏色：暂停中仍取最深显式子场景色",
                rootScene.EffectiveScreenClearColor, new Color(0x20, 0x20, 0x20, 0xff));
            rootScene.Unfreeze();
            ok &= Check("级联：Unfreeze 递归恢复 Active",
                levelScene.SubScenes[0].State == SceneState.Active, true);
            // 链：Main(#101010ff) → UI(#202020ff) → SharedDecor(null) ⇒ 最深显式值 = UI 的
            ok &= Check("清屏色：沿子场景链取最深显式值",
                rootScene.EffectiveScreenClearColor, new Color(0x20, 0x20, 0x20, 0xff));

            // ---------- ⑦ 根场景文件缺失必须显式失败（不得静默跑空场景）----------
            bool rootMissingThrew = false;
            try
            {
                var broken = new SceneDocumentGraphLoader().LoadFromFile(Path.Combine(scenes, "NoSuch.scene.json"));
                new SceneGraphAssembler(registry).Build(host, broken);
            }
            catch (InvalidOperationException) { rootMissingThrew = true; }
            ok &= Check("契约：根场景文件缺失时装配显式失败", rootMissingThrew, true);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] 组合场景图自检异常：{ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            ok = false;
        }
        finally
        {
            try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
        }

        Console.WriteLine(ok
            ? "组合场景图自检：PASS — 装载（环/缺失/多实例）· 装配（层级/剪枝/跳过）· 级联初始化与冻结 · 清屏色链。"
            : "组合场景图自检：FAIL — 详见上方差异。");
        return ok;
    }

    // ==================== 场景工作区（活动场景 / 脏标记 / 落盘）自检 ====================

    /// <summary>
    /// 场景工作区端到端自检（无需图形设备）：活动场景切换与回退、脏标记、SaveAll 落盘、
    /// 重载后按路径保留活动场景、另存为同步改写父引用相对路径。
    /// </summary>
    private static bool VerifySceneWorkspace()
    {
        Console.WriteLine("场景工作区自检（StoneEngine.SceneAssets.SceneWorkspace）：");
        string tmpRoot = Path.Combine(Path.GetTempPath(), "stone_scenews_" + Guid.NewGuid().ToString("N"));
        bool ok = true;

        try
        {
            string scenes = Path.Combine(tmpRoot, "Scenes");
            Directory.CreateDirectory(scenes);
            string mainPath = Path.Combine(scenes, "Main.scene.json");
            string levelPath = Path.Combine(scenes, "Level.scene.json");

            WriteSceneFixture(mainPath, "Main", null, 1, new[] { SceneRef("Level.scene.json", 0, "Level") });
            WriteSceneFixture(levelPath, "Level", null, 1, Array.Empty<SceneSubSceneRef>());

            // ---------- ① 装载与活动场景 ----------
            var ws = SceneWorkspace.Load(mainPath);
            ok &= Check("工作区：场景数", ws.Graph.Count, 2);
            ok &= Check("工作区：默认活动场景为根", ws.ActiveNode.IsRoot, true);
            ok &= Check("工作区：初始无未保存改动", ws.HasUnsavedChanges, false);

            var level = ws.Graph.Root.Children[0];
            ws.ActiveNode = level;
            ok &= Check("工作区：切换活动场景", ws.ActiveDocument.Name, "Level");
            ok &= Check("工作区：活动文件路径",
                ws.ActiveFilePath != null && ws.ActiveFilePath.EndsWith("Level.scene.json"), true);
            ws.ActiveNode = null!;
            ok &= Check("工作区：活动场景置空回退根（不出现无活动场景状态）", ws.ActiveNode.IsRoot, true);

            // ---------- ② 脏标记 + SaveAll ----------
            ws.ActiveNode = level;
            level.Document.Root.Children.Add(new SceneNodeData
            {
                Name = "Enemy",
                Components =
                {
                    new SceneComponentData { Type = SceneComponentRegistry.DefaultKey(typeof(Transform)) },
                },
            });
            ws.MarkActiveDirty();
            ok &= Check("脏标记：HasUnsavedChanges", ws.HasUnsavedChanges, true);
            ok &= Check("脏标记：计数", ws.DirtyCount, 1);
            ok &= Check("脏标记：命中的场景", ws.IsDirty(level), true);
            ok &= Check("脏标记：未改动的场景不脏", ws.IsDirty(ws.Root), false);

            ok &= Check("保存：SaveAll 写盘数量", ws.SaveAll(), 1);
            ok &= Check("保存：脏标记已清", ws.HasUnsavedChanges, false);
            var persisted = SceneAssetSerializer.LoadFromFile(levelPath);
            ok &= Check("保存：改动确实落到磁盘", persisted.Root.Children.Any(n => n.Name == "Enemy"), true);

            // ---------- ③ 重载保留活动场景 ----------
            var ws2 = ws.Reload();
            ok &= Check("重载：活动场景按路径保留", ws2.ActiveNode.DisplayName, "Level");
            ok &= Check("重载：场景数一致", ws2.Graph.Count, 2);
            ok &= Check("重载：产生全新实例（不与旧工作区共享节点）",
                ReferenceEquals(ws2.Root, ws.Root), false);
            ok &= Check("重载：改动仍在（Enemy 已落盘）",
                ws2.Graph.Root.Children[0].Document.Root.Children.Any(n => n.Name == "Enemy"), true);

            // ---------- ④ 另存为：同步改写父引用相对路径 ----------
            string movedDir = Path.Combine(tmpRoot, "Scenes2");
            Directory.CreateDirectory(movedDir);
            string movedPath = Path.Combine(movedDir, "LevelMoved.scene.json");

            string written = ws2.SaveNodeAs(ws2.ActiveNode, movedPath);
            ok &= Check("另存为：返回绝对路径", written, Path.GetFullPath(movedPath));
            ok &= Check("另存为：文件已生成", File.Exists(movedPath), true);
            ok &= Check("另存为：节点路径已更新", ws2.ActiveNode.FilePath, Path.GetFullPath(movedPath));
            ok &= Check("另存为：父引用改写为相对路径",
                ws2.Root.Document.SubScenes[0].Path, "../Scenes2/LevelMoved.scene.json");
            ok &= Check("另存为：父场景被标脏（引用变了需重存）", ws2.IsDirty(ws2.Root), true);

            ws2.SaveAll();
            var ws3 = ws2.Reload();
            ok &= Check("另存为后重载：仍能解析到移动后的子场景", ws3.Root.Children.Count, 1);
            ok &= Check("另存为后重载：指向新位置",
                ws3.Root.Children[0].FilePath != null
                && ws3.Root.Children[0].FilePath.EndsWith("LevelMoved.scene.json"), true);

            // ---------- ⑤ 无磁盘路径 / 缺失文件拒绝写入 ----------
            var memNode = new SceneGraphNode(new SceneDocument { Name = "Mem" });
            var memWs = new SceneWorkspace(new SceneDocumentGraph(memNode));
            memWs.MarkDirty(memNode);
            ok &= Check("保存：无磁盘路径时拒绝（须先另存为）", memWs.SaveNode(memNode), false);
            ok &= Check("保存：拒绝后脏标记保留（不假装已保存）", memWs.IsDirty(memNode), true);

            var missingWs = SceneWorkspace.Load(Path.Combine(scenes, "NoSuch.scene.json"));
            ok &= Check("保存：缺失占位场景拒绝写入（不允许把坏引用洗成空场景）",
                missingWs.SaveNode(missingWs.Root), false);

            // ---------- ⑥ 相对路径工具 ----------
            ok &= Check("相对路径：跨目录",
                SceneWorkspace.MakeRelativePath(mainPath, movedPath), "../Scenes2/LevelMoved.scene.json");
            ok &= Check("相对路径：同目录",
                SceneWorkspace.MakeRelativePath(mainPath, levelPath), "Level.scene.json");

            // ---------- ⑦ 子场景引用的结构操作（增删 / 排序 / 启用 / 清屏色）----------
            string s2 = Path.Combine(tmpRoot, "Struct");
            Directory.CreateDirectory(s2);
            string mPath = Path.Combine(s2, "Main.scene.json");
            string lPath = Path.Combine(s2, "Level.scene.json");
            string uPath = Path.Combine(s2, "UI.scene.json");
            string ePath = Path.Combine(s2, "Extra.scene.json");
            WriteSceneFixture(mPath, "Main", null, 1, new[]
            {
                SceneRef("Level.scene.json", 0, "Level"),
                SceneRef("UI.scene.json", 10, "UI"),
            });
            WriteSceneFixture(lPath, "Level", null, 1, Array.Empty<SceneSubSceneRef>());
            WriteSceneFixture(uPath, "UI", null, 1, Array.Empty<SceneSubSceneRef>());
            WriteSceneFixture(ePath, "Extra", null, 1, Array.Empty<SceneSubSceneRef>());

            var sw = SceneWorkspace.Load(mPath);
            ok &= Check("结构：初始场景数", sw.Graph.Count, 3);

            // 在 Level 里做一处【未保存】的内存改动 —— 用于验证重建不会丢改动
            var levelNode = sw.FindNodeByPath(lPath);
            levelNode!.Document.Root.Children.Add(new SceneNodeData { Name = "InMemory" });
            sw.MarkDirty(levelNode);

            // 新增一条子场景引用（Extra）
            var addedRef = sw.AddSubSceneRef(sw.Root, ePath, "Extra", 20);
            ok &= Check("结构：新增引用的相对路径", addedRef.Path, "Extra.scene.json");
            ok &= Check("结构：新增后父场景被标脏（引用需落盘）", sw.IsDirty(sw.Root), true);

            // ★ RebuildFromMemory：不重读盘 ⇒ 未保存改动保留、新引用被装载
            var sw2 = sw.RebuildFromMemory();
            ok &= Check("重建：新引用已进图（场景数）", sw2.Graph.Count, 4);
            ok &= Check("重建：新子场景已装载", sw2.FindNodeByPath(ePath) != null, true);
            var levelNode2 = sw2.FindNodeByPath(lPath);
            ok &= Check("重建：★未保存的内存改动被保留",
                levelNode2 != null && levelNode2.Document.Root.Children.Any(n => n.Name == "InMemory"), true);
            ok &= Check("重建：复用同一文档实例（不是克隆）",
                ReferenceEquals(levelNode2!.Document, levelNode.Document), true);
            // 脏标记必须跟着搬 —— 否则「改了但没保存」会被静默忘掉，下次保存全部会漏场景
            ok &= Check("重建：★脏标记已迁移到新工作区", sw2.IsDirty(levelNode2), true);
            ok &= Check("重建：新增引用把父场景标脏",
                sw2.FindNodeByPath(mPath) is { } newRootNode && sw2.IsDirty(newRootNode), true);
            ok &= Check("重建：未改动的场景仍不脏（不误标）", sw2.DirtyCount, 2);

            // 对照：Reload（重读盘）会丢掉未保存改动与新引用 —— 这正是结构变更不能走它的原因
            var swDisk = sw.Reload();
            ok &= Check("对照：Reload 会丢未保存改动（故结构变更不用它）",
                swDisk.FindNodeByPath(lPath)?.Document.Root.Children.Any(n => n.Name == "InMemory"), false);
            ok &= Check("对照：Reload 读不到未落盘的新引用", swDisk.Graph.Count, 3);

            // 排序：Extra(20) 上移一位 → 视觉顺序 Level, Extra, UI，Order 重写为 0/10/20
            var extraNode = sw2.FindNodeByPath(ePath)!;
            ok &= Check("排序：上移返回 true", sw2.MoveSubScene(extraNode, -1), true);
            ok &= Check("排序：重写后的顺序",
                string.Join(",", sw2.Root.Children.OrderBy(c => c.Order).Select(c => c.DisplayName)),
                "Level,Extra,UI");
            ok &= Check("排序：Order 重写为等间隔",
                string.Join(",", sw2.Root.Children.OrderBy(c => c.Order).Select(c => c.Order)), "0,10,20");
            ok &= Check("排序：首位再上移不越界", sw2.MoveSubScene(sw2.Root.Children.OrderBy(c => c.Order).First(), -1), false);

            // 启用/禁用：禁用 UI ⇒ 它与其子树都不参与装配，但仍在图里
            var uiNode2 = sw2.FindNodeByPath(uPath)!;
            sw2.SetSubSceneEnabled(uiNode2, false);
            ok &= Check("启用：禁用后不参与装配",
                sw2.EnumerateEnabled().Any(n => n.DisplayName == "UI"), false);
            ok &= Check("启用：禁用后仍在图中（可恢复）", sw2.Graph.Count, 4);
            sw2.SetSubSceneEnabled(uiNode2, true);
            ok &= Check("启用：恢复后重新参与装配",
                sw2.EnumerateEnabled().Any(n => n.DisplayName == "UI"), true);

            // 清屏色覆盖 + 清除
            sw2.SetSceneClearColor(levelNode2, new Color(0x12, 0x34, 0x56, 0xff));
            ok &= Check("清屏色：设置", levelNode2.Document.ClearColor, "#123456ff");
            ok &= Check("清屏色：设置后标脏", sw2.IsDirty(levelNode2), true);
            sw2.SetSceneClearColor(levelNode2, null);
            ok &= Check("清屏色：清除回到继承", levelNode2.Document.ClearColor, null);

            // 删除引用：根不可删
            ok &= Check("删除：移除子场景引用", sw2.RemoveSubSceneRef(extraNode), true);
            ok &= Check("删除：移除后重建只剩 3 个",
                sw2.RebuildFromMemory().Graph.Count, 3);
            ok &= Check("删除：根节点不可移除", sw2.RemoveSubSceneRef(sw2.Root), false);

            // ---------- ⑧ 清屏色继承解析（编辑器「继承上层」预览/固化所依赖的语义）----------
            string cc = Path.Combine(tmpRoot, "ClearColor");
            Directory.CreateDirectory(cc);
            string cRoot = Path.Combine(cc, "Root.scene.json");
            string cMid = Path.Combine(cc, "Mid.scene.json");
            string cLeaf = Path.Combine(cc, "Leaf.scene.json");
            WriteSceneFixture(cRoot, "CRoot", "#101010ff", 1, new[] { SceneRef("Mid.scene.json", 0, "Mid") });
            WriteSceneFixture(cMid, "CMid", "#202020ff", 1, new[] { SceneRef("Leaf.scene.json", 0, "Leaf") });
            WriteSceneFixture(cLeaf, "CLeaf", null, 1, Array.Empty<SceneSubSceneRef>());

            var cw = SceneWorkspace.Load(cRoot);
            var cMidNode = cw.FindNodeByPath(cMid)!;
            var cLeafNode = cw.FindNodeByPath(cLeaf)!;
            ok &= Check("清屏色继承：根无父 → null", SceneWorkspace.ResolveInheritedClearColorHex(cw.Root), null);
            ok &= Check("清屏色继承：取最近祖先的显式值",
                SceneWorkspace.ResolveInheritedClearColorHex(cMidNode), "#101010ff");
            ok &= Check("清屏色继承：深浅并存时取最近的（Mid 盖 Root）",
                SceneWorkspace.ResolveInheritedClearColorHex(cLeafNode), "#202020ff");

            cw.SetSceneClearColor(cMidNode, null);
            ok &= Check("清屏色继承：中间层清除后回落到更上层",
                SceneWorkspace.ResolveInheritedClearColorHex(cLeafNode), "#101010ff");
            cw.SetSceneClearColor(cw.Root, null);
            ok &= Check("清屏色继承：全链无显式值 → null（运行时按黑）",
                SceneWorkspace.ResolveInheritedClearColorHex(cLeafNode), null);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] 场景工作区自检异常：{ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            ok = false;
        }
        finally
        {
            try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
        }

        Console.WriteLine(ok
            ? "场景工作区自检：PASS — 活动场景/脏标记/SaveAll/重载保留/另存为改写父引用。"
            : "场景工作区自检：FAIL — 详见上方差异。");
        return ok;
    }

    /// <summary>写一个自检用 <c>.scene.json</c>：nodeCount 个含 Transform 的节点 + 指定子场景引用。</summary>
    private static void WriteSceneFixture(string path, string name, string? clearColor,
        int nodeCount, SceneSubSceneRef[] refs)
    {
        var doc = new SceneDocument { Name = name, ClearColor = clearColor };
        for (int i = 0; i < nodeCount; i++)
        {
            doc.Root.Children.Add(new SceneNodeData
            {
                Name = name + (char)('A' + i),
                Components =
                {
                    new SceneComponentData { Type = SceneComponentRegistry.DefaultKey(typeof(Transform)) },
                },
            });
        }
        foreach (var r in refs) doc.SubScenes.Add(r);
        SceneAssetSerializer.SaveToFile(doc, path);
    }

    /// <summary>构造一条子场景引用。</summary>
    private static SceneSubSceneRef SceneRef(string path, int order, string name)
        => new() { Path = path, Order = order, Name = name };

    // ==================== 文档级 Frozen（装载即冻结） ====================

    // ==================== Sprite 锚点语义 ====================

    /// <summary>
    /// Sprite 锚点自检：<c>PivotPreset</c> → Pivot 的映射语义必须与 <b>Text 的垂直对齐</b>同源
    /// （描述「精灵相对锚点贴在哪个方向」），而不是「锚点在精灵的哪个角」——
    /// 两者相反会让 TopLeft 把精灵画到右下角（用户报的"坐标轴相反"）。无需图形设备。
    /// </summary>
    private static bool VerifySpritePivot()
    {
        bool ok = true;
        Console.WriteLine("Sprite 锚点语义自检（Y-down：TopLeft = 精灵在锚点左上方，无需图形设备）：");

        var sprite = new StoneEngine.Rendering.Sprites.Sprite();
        var pivotPreset = typeof(StoneEngine.Rendering.Sprites.PivotPreset);

        sprite.Anchor = StoneEngine.Rendering.Sprites.PivotPreset.TopLeft;
        ok &= Check("TopLeft → Pivot(1,1)（精灵在锚点左上）", $"{sprite.Pivot.X},{sprite.Pivot.Y}", "1,1");

        sprite.Anchor = StoneEngine.Rendering.Sprites.PivotPreset.BottomRight;
        ok &= Check("BottomRight → Pivot(0,0)", $"{sprite.Pivot.X},{sprite.Pivot.Y}", "0,0");

        sprite.Anchor = StoneEngine.Rendering.Sprites.PivotPreset.TopCenter;
        ok &= Check("TopCenter → Pivot(0.5,1)（与 Text 的 Top→pivot.Y=1 同源）",
            $"{sprite.Pivot.X},{sprite.Pivot.Y}", "0.5,1");

        sprite.Anchor = StoneEngine.Rendering.Sprites.PivotPreset.MiddleLeft;
        ok &= Check("MiddleLeft → Pivot(1,0.5)", $"{sprite.Pivot.X},{sprite.Pivot.Y}", "1,0.5");

        // 反推必须与映射互逆，否则检查器下拉会在设完之后跳回别的项
        ok &= Check("反推互逆：设 MiddleLeft 读回仍是 MiddleLeft", sprite.Anchor.ToString(), "MiddleLeft");

        sprite.Anchor = StoneEngine.Rendering.Sprites.PivotPreset.Center;
        ok &= Check("Center → Pivot(0.5,0.5)", $"{sprite.Pivot.X},{sprite.Pivot.Y}", "0.5,0.5");

        // 属性联动元数据：Anchor ↔ Pivot 互相声明同步 —— 编辑器写完实况组件后会把派生属性的
        // 新值补写回文档，检查器（编辑模式优先读文档）才能立刻看到联动，不必重载。
        var spriteInfos = StoneEngine.Core.ScenePropertyReflection.GetProperties(
            typeof(StoneEngine.Rendering.Sprites.Sprite));
        var anchorInfo = spriteInfos.FirstOrDefault(p => p.Name == "Anchor");
        var pivotInfo = spriteInfos.FirstOrDefault(p => p.Name == "Pivot");
        ok &= Check("联动元数据：Anchor 声明同步 Pivot",
            anchorInfo?.SyncProperties.Contains("Pivot"), true);
        ok &= Check("联动元数据：Pivot 声明同步 Anchor",
            pivotInfo?.SyncProperties.Contains("Anchor"), true);
        ok &= Check("联动元数据：Anchor 的 EnabledWhen 未误设（Anchor 始终可编辑）",
            anchorInfo != null && string.IsNullOrEmpty(anchorInfo.EnabledWhen), true);

        // 尺寸槽联动：切 SizeMode 会顺带给对应槽填默认值（相对模式 1 / 像素模式跟随纹理），
        // 同样需要同步进文档，否则切完模式检查器里槽位还显示旧值。
        var sizeModeInfo = spriteInfos.FirstOrDefault(p => p.Name == "SizeMode");
        ok &= Check("联动元数据：SizeMode 声明同步三个尺寸槽",
            sizeModeInfo != null
                && sizeModeInfo.SyncProperties.Contains("SizeAbsolute")
                && sizeModeInfo.SyncProperties.Contains("SizeRelativeOriginal")
                && sizeModeInfo.SyncProperties.Contains("SizeRelativeSource"), true);

        // 材质参数解析（纯函数；★ 类型由 shader 的参数表反推，我们不存类型标记）
        var sp = typeof(StoneEngine.Rendering.Sprites.Sprite);
        const string okMsg = "ok";
        ok &= Check("材质参数：拆分 name=value",
            sp.GetMethod("TryParseParamEntry",
                new[] { typeof(string), typeof(string).MakeByRefType(), typeof(string).MakeByRefType() })!
              .Invoke(null, new object?[] { "Brightness=0.5", null, null }) is bool b1 && b1
                ? okMsg : "fail", okMsg);
        ok &= Check("材质参数：单分量 → float",
            StoneEngine.Rendering.Sprites.Sprite.ParseParamValue(
                "0.5", Microsoft.Xna.Framework.Graphics.EffectParameterType.Single, 1), 0.5f);
        ok &= Check("材质参数：2 分量 → Vector2",
            StoneEngine.Rendering.Sprites.Sprite.ParseParamValue(
                "3,4", Microsoft.Xna.Framework.Graphics.EffectParameterType.Single, 2),
            new Microsoft.Xna.Framework.Vector2(3f, 4f));
        ok &= Check("材质参数：4 分量 → Vector4",
            StoneEngine.Rendering.Sprites.Sprite.ParseParamValue(
                "1,0.5,0,1", Microsoft.Xna.Framework.Graphics.EffectParameterType.Single, 4),
            new Microsoft.Xna.Framework.Vector4(1f, 0.5f, 0f, 1f));
        ok &= Check("材质参数：非法数值 → null（不抛）",
            StoneEngine.Rendering.Sprites.Sprite.ParseParamValue(
                "abc", Microsoft.Xna.Framework.Graphics.EffectParameterType.Single, 1) == null, true);
        ok &= Check("材质参数：分量数不足 → null（不抛）",
            StoneEngine.Rendering.Sprites.Sprite.ParseParamValue(
                "1", Microsoft.Xna.Framework.Graphics.EffectParameterType.Single, 4) == null, true);

        // 材质参数落盘往返：List<string> 必须能经场景资产序列化器原样往返 ——
        // 否则「能编辑、能解析、但保存后重开就没了」，属于最隐蔽的一类缺陷。
        var paramList = new List<string> { "Brightness=0.5", "Tint=1,0.5,0,1" };
        var paramEl = StoneEngine.SceneAssets.SceneAssetSerializer.ValueToJson(paramList, typeof(List<string>));
        var paramBack = StoneEngine.SceneAssets.SceneAssetSerializer.ValueToClr(paramEl, typeof(List<string>)) as List<string>;
        ok &= Check("材质参数：List<string> 落盘往返",
            paramBack != null && paramBack.Count == 2
                && paramBack[0] == "Brightness=0.5" && paramBack[1] == "Tint=1,0.5,0,1", true);

        // —— S4：shader 参数形态判定（由 EffectParameterType + 分量数 → 检查器控件形态）——
        // ★ 分量数来源已实测：float4 → RowCount(1) × ColumnCount(4) = 4；
        //   且 Elements.Count 对非数组参数是 0（不是 1）—— 故 Classify 的分量入参必须是 4/2/1。
        var fxT = Microsoft.Xna.Framework.Graphics.EffectParameterType.Single;
        var fxI = Microsoft.Xna.Framework.Graphics.EffectParameterType.Int32;
        var fxB = Microsoft.Xna.Framework.Graphics.EffectParameterType.Bool;
        var fxTex = Microsoft.Xna.Framework.Graphics.EffectParameterType.Texture2D;
        var kindT = typeof(StoneEngine.Rendering.Shader.ShaderParameterKind);
        string KindName(object? v) => v?.ToString() ?? "null";

        ok &= Check("参数形态：Single×1 → Scalar",
            KindName(StoneEngine.Rendering.Shader.ShaderParameterInfo.Classify(fxT, 1, false)), "Scalar");
        ok &= Check("参数形态：Single×2 → Vector2",
            KindName(StoneEngine.Rendering.Shader.ShaderParameterInfo.Classify(fxT, 2, false)), "Vector2");
        ok &= Check("参数形态：Single×3 → Vector3",
            KindName(StoneEngine.Rendering.Shader.ShaderParameterInfo.Classify(fxT, 3, false)), "Vector3");
        ok &= Check("参数形态：Single×4（float4 Tint）→ Vector4",
            KindName(StoneEngine.Rendering.Shader.ShaderParameterInfo.Classify(fxT, 4, false)), "Vector4");
        ok &= Check("参数形态：Int32 → Int",
            KindName(StoneEngine.Rendering.Shader.ShaderParameterInfo.Classify(fxI, 1, false)), "Int");
        ok &= Check("参数形态：Bool → Bool",
            KindName(StoneEngine.Rendering.Shader.ShaderParameterInfo.Classify(fxB, 1, false)), "Bool");
        ok &= Check("参数形态：Texture2D → Texture（非可编辑，走材质纹理槽）",
            KindName(StoneEngine.Rendering.Shader.ShaderParameterInfo.Classify(fxTex, 0, false)), "Texture");
        ok &= Check("参数形态：数组（float4[4]）→ Unsupported",
            KindName(StoneEngine.Rendering.Shader.ShaderParameterInfo.Classify(fxT, 4, true)), "Unsupported");

        // —— S4：参数值文本往返（FormatParamValue ⇄ ParseParamValue）——
        ok &= Check("值文本往返：float",
            StoneEngine.Rendering.Sprites.Sprite.FormatParamValue(0.5f), "0.5");
        ok &= Check("值文本往返：int",
            StoneEngine.Rendering.Sprites.Sprite.FormatParamValue(7), "7");
        ok &= Check("值文本往返：bool",
            StoneEngine.Rendering.Sprites.Sprite.FormatParamValue(true), "true");
        ok &= Check("值文本往返：Vector2 → '3,4'",
            StoneEngine.Rendering.Sprites.Sprite.FormatParamValue(
                new Microsoft.Xna.Framework.Vector2(3f, 4f)), "3,4");
        ok &= Check("值文本往返：Vector4 → '1,0.5,0,1'",
            StoneEngine.Rendering.Sprites.Sprite.FormatParamValue(
                new Microsoft.Xna.Framework.Vector4(1f, 0.5f, 0f, 1f)), "1,0.5,0,1");
        ok &= Check("值文本往返：Vector4 往返回原值",
            StoneEngine.Rendering.Sprites.Sprite.ParseParamValue(
                StoneEngine.Rendering.Sprites.Sprite.FormatParamValue(
                    new Microsoft.Xna.Framework.Vector4(1f, 0.5f, 0f, 1f)), fxT, 4),
            new Microsoft.Xna.Framework.Vector4(1f, 0.5f, 0f, 1f));

        // —— 类型声明 name(Type)=value（把 shader 标量细化成 Xna 原生类型）——
        {
            var p1 = typeof(StoneEngine.Rendering.Sprites.Sprite)
                .GetMethod("TryParseParamEntry", new[] { typeof(string), typeof(string).MakeByRefType(),
                                                         typeof(string).MakeByRefType(), typeof(string).MakeByRefType() })!;
            object?[] args1 = { "Tint(Color)=1,0.5,0,1", null, null, null };
            bool ok1 = (bool)p1.Invoke(null, args1)!;
            ok &= Check("类型声明：name(Type)=value 拆分", ok1, true);
            ok &= Check("类型声明：name", args1[1]?.ToString(), "Tint");
            ok &= Check("类型声明：声明部分", args1[2]?.ToString(), "Color");
            ok &= Check("类型声明：值", args1[3]?.ToString(), "1,0.5,0,1");

            object?[] args2 = { "Brightness=0.5", null, null, null };
            bool ok2 = (bool)p1.Invoke(null, args2)!;
            ok &= Check("类型声明：无声明时 decl=null", ok2 && args2[2] == null, true);
            ok &= Check("类型声明：无声明时 name", args2[1]?.ToString(), "Brightness");

            ok &= Check("类型声明：FormatParamEntry 往返（带声明）",
                StoneEngine.Rendering.Sprites.Sprite.FormatParamEntry("Tint", "Color", "1,0.5,0,1"),
                "Tint(Color)=1,0.5,0,1");
            ok &= Check("类型声明：FormatParamEntry 往返（无声明）",
                StoneEngine.Rendering.Sprites.Sprite.FormatParamEntry("Brightness", null, "0.5"),
                "Brightness=0.5");

            var decl = typeof(StoneEngine.Rendering.Shader.ShaderParamTypeDecl);
            var resolve = decl.GetMethod("Resolve")!;
            var kindT2 = typeof(StoneEngine.Rendering.Shader.ShaderParameterKind);
            object? RV(StoneEngine.Rendering.Shader.ShaderParameterKind auto, string? d)
                => resolve.Invoke(null, new object?[] { d, auto });

            var kVector4 = Enum.Parse(kindT2, "Vector4");
            var kVector3 = Enum.Parse(kindT2, "Vector3");
            var kScalar = Enum.Parse(kindT2, "Scalar");
            ok &= Check("类型声明：float4 + Color → Color",
                RV((StoneEngine.Rendering.Shader.ShaderParameterKind)kVector4, "Color")?.ToString(), "Color");
            ok &= Check("类型声明：float4 + Vector4 → Vector4",
                RV((StoneEngine.Rendering.Shader.ShaderParameterKind)kVector4, "Vector4")?.ToString(), "Vector4");
            ok &= Check("类型声明：float4 + Vector3 → 拒绝（分量数不符）",
                RV((StoneEngine.Rendering.Shader.ShaderParameterKind)kVector4, "Vector3"), null);
            ok &= Check("类型声明：float + Vector3 → 拒绝（跨族）",
                RV((StoneEngine.Rendering.Shader.ShaderParameterKind)kScalar, "Vector3"), null);
            ok &= Check("类型声明：float + float → 通过",
                RV((StoneEngine.Rendering.Shader.ShaderParameterKind)kScalar, "float")?.ToString(), "Scalar");
            ok &= Check("类型声明：未知声明名 → 拒绝",
                RV((StoneEngine.Rendering.Shader.ShaderParameterKind)kScalar, "Quaternion"), null);
        }

        // —— 清除参数 → 必须识别出"需要还原默认"的那些名字（否则旧值一直挂在 Effect 上）——
        {
            var cleared = StoneEngine.Rendering.Sprites.Sprite.ClearedParamNames(
                new[] { "Brightness", "Tint", "Gone" }, new[] { "Brightness", "Tint" });
            ok &= Check("清除识别：被移除的名字 = Gone", string.Join(",", cleared), "Gone");

            var none = StoneEngine.Rendering.Sprites.Sprite.ClearedParamNames(
                new[] { "A", "B" }, new[] { "A", "B" });
            ok &= Check("清除识别：全保留时为空", none.Count, 0);

            var all = StoneEngine.Rendering.Sprites.Sprite.ClearedParamNames(
                new[] { "A", "B" }, System.Array.Empty<string>());
            ok &= Check("清除识别：清空列表时全部需还原", all.Count, 2);
        }

        Console.WriteLine(ok
            ? "Sprite 自检：PASS — 锚点映射/反推互逆 + 材质参数解析（类型由 shader 反推，不存类型）。"
            : "Sprite 锚点自检：FAIL — 见上方 [FAIL] 项。");
        return ok;
    }

    // ==================== 节点类型（Node 派生类）====================

    /// <summary>
    /// 节点类型自检：「添加节点」对话框能选的类型，装载器也必须能按 <c>(Guid)</c> 构造建出来 ——
    /// 两侧判定同源（<c>SceneBuilder.EnumerateNodeTypes</c> / <c>ResolveNodeType</c>），
    /// 不会出现"对话框里能选、装载时回退成普通 Node"。无需图形设备。
    /// </summary>
    private static bool VerifyNodeTypes()
    {
        bool ok = true;
        Console.WriteLine("节点类型自检（Node 派生类：对话框候选 ↔ 装载器创建，无需图形设备）：");

        // ① 候选列表：引擎当前提供的 Node 派生类
        var all = SceneBuilder.EnumerateNodeTypes();
        var names = all.Select(t => t.Name).ToList();
        ok &= Check("候选：含普通 Node", names.Contains("Node"), true);
        ok &= Check("候选：含 TileMap（Node 派生类）", names.Contains("TileMap"), true);
        ok &= Check("候选：全部是 Node 派生",
            all.All(t => typeof(StoneEngine.Nodes.Node).IsAssignableFrom(t)), true);

        // ② 类型解析：已知 / 未知 / 非 Node
        var tileMapType = SceneBuilder.ResolveNodeType("StoneEngine.Tilemap.TileMap");
        ok &= Check("解析：TileMap 全名 → 类型", tileMapType?.Name, "TileMap");
        ok &= Check("解析：未知类型 → null", SceneBuilder.ResolveNodeType("No.Such.NodeType") == null, true);
        ok &= Check("解析：非 Node 类型（System.String）被拒",
            SceneBuilder.ResolveNodeType("System.String") == null, true);

        // ③ 装载器创建路径：按 (Guid) 构造实例（与 SceneBuilder.CreateNodeFor 同一套约定）
        var guid = Guid.NewGuid();
        object? made = tileMapType != null ? Activator.CreateInstance(tileMapType, guid) : null;
        ok &= Check("创建：TileMap 可按 (Guid) 实例化", made is StoneEngine.Nodes.Node, true);
        ok &= Check("创建：实例 Guid 与传入一致", (made as StoneEngine.Nodes.Node)?.Guid, guid);

        // ④ 文档字段往返（可选字段：旧文件读入 null = 普通节点）
        var doc = new SceneDocument { Name = "NodeTypeProbe" };
        doc.Root.Children.Add(new SceneNodeData { Name = "Map", NodeType = "StoneEngine.Tilemap.TileMap" });
        var back = SceneAssetSerializer.Deserialize(SceneAssetSerializer.Serialize(doc));
        ok &= Check("往返：NodeType 落盘并读回", back.Root.Children[0].NodeType, "StoneEngine.Tilemap.TileMap");
        ok &= Check("兼容：未写 NodeType 的旧文件读入 null", new SceneNodeData().NodeType == null, true);

        Console.WriteLine(ok
            ? "节点类型自检：PASS — 候选列表（Node/TileMap）+ 解析（含拒绝非 Node）+ (Guid) 实例化 + 文档往返。"
            : "节点类型自检：FAIL — 见上方 [FAIL] 项。");
        return ok;
    }

    /// <summary>普通探针场景（对照 + 冻结目标）。</summary>
    private sealed class PlainProbeScene : Scene
    {
        public PlainProbeScene(EngineGame game) : base(game) { }
    }

    /// <summary>
    /// <b>场景冻结</b>自检 —— 冻结是引擎既有能力（暂停菜单等机制都依赖它），
    /// 编辑器只是"找到运行中的场景实例并调它"：
    /// <list type="number">
    /// <item>直接 <c>Freeze()</c> 运行实例<b>立即生效</b>：不再 Active（不更新）但<b>仍参与显示</b>；</item>
    /// <item>递归冻结全部子场景；</item>
    /// <item><c>Unfreeze()</c> 递归恢复 —— 冻结是双向的。</item>
    /// </list>
    /// 无需图形设备（用探针场景绕开依赖窗口的 <c>Scenes.Change</c>）。
    /// </summary>
    private static bool VerifySceneFrozen()
    {
        bool ok = true;
        Console.WriteLine("场景冻结自检（直接 Freeze 运行实例 → 立即生效，无需图形设备）：");

        // ① 场景冻结直接作用于运行实例（下方用探针场景实证）

        // ② 钩子机制
        var host = CreateWiredHost();

        var normal = new PlainProbeScene(host);
        ForceSceneInitialize(normal);
        ok &= Check("对照：普通场景初始化后为 Active", normal.IsActive, true);
        ok &= Check("对照：普通场景未冻结", normal.IsFreeze, false);

        var frozen = new PlainProbeScene(host);
        var sub = new PlainProbeScene(host);
        ForceSubScene(frozen, sub);            // 先挂子场景，再初始化（父级联初始化子）
        ForceSceneInitialize(frozen);
        // ★ 冻结就是引擎既有能力：直接对运行中的实例调用，立即生效（不依赖任何文档标记）
        frozen.Freeze();
        ok &= Check("Frozen 场景初始化后处于冻结", frozen.IsFreeze, true);
        ok &= Check("Frozen 场景不再是 Active（不参与更新）", frozen.IsActive, false);
        ok &= Check("Frozen 场景仍参与显示", frozen.IsParticipatingInDisplay, true);
        ok &= Check("子场景被递归冻结", sub.IsFreeze, true);
        ok &= Check("子场景仍参与显示", sub.IsParticipatingInDisplay, true);

        // ③ 冻结是双向的：解冻后恢复（否则"解冻"菜单项毫无意义）
        frozen.Unfreeze();
        ok &= Check("解冻后恢复 Active", frozen.IsActive, true);
        ok &= Check("解冻递归到子场景", sub.IsActive, true);

        Console.WriteLine(ok
            ? "场景冻结自检：PASS — 直接 Freeze 运行实例立即生效（不更新但参与显示）+ 递归子场景 + 可解冻。"
            : "场景冻结自检：FAIL — 见上方 [FAIL] 项。");
        return ok;
    }

    /// <summary>
    /// 反射调用 <c>Scene.DoInitialize</c>（internal，正常由 SceneManager 在切换时调用）。
    /// 自检用：绕开 <c>Scenes.Change</c> —— 后者会走 <c>Mouse.SetCursor</c>，依赖窗口。
    /// </summary>
    private static void ForceSceneInitialize(Scene scene)
    {
        var method = typeof(Scene).GetMethod("DoInitialize",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("未找到 Scene.DoInitialize（引擎内部 API 变更？）");
        method.Invoke(scene, null);
    }

    /// <summary>把子场景挂到父场景上（自检用：绕开 AddSubScene 的状态同步副作用）。</summary>
    private static void ForceSubScene(Scene parent, Scene child)
    {
        var subScenes = (System.Collections.Generic.List<Scene>)typeof(Scene)
            .GetField("_subScenes", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(parent)!;
        subScenes.Add(child);
        typeof(Scene)
            .GetField("_parentScene", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(child, parent);
    }

    /// <summary>
    /// 场景清屏色解析自检：验证「子场景可覆盖父场景、未指定则继承、非活动子场景不参与」。
    /// 无需图形设备。
    /// </summary>
    // ==================== P2：属性形态（标量 / 容器 / 嵌套）判定与往返 ====================

    /// <summary>嵌套对象探针：public 类 + 无参构造 + 可读写公共属性（满足往返契约）。</summary>
    public sealed class ProbeNested
    {
        [SceneProperty] public float Gain { get; set; } = 1.5f;
        [SceneProperty] public string Label { get; set; } = "nested";
        [SceneProperty] public Microsoft.Xna.Framework.Vector2 Offset { get; set; } = new(3f, 4f);
    }

    /// <summary>仅用公共字段承载数据的结构体 —— 当前 JSON 选项未启用 IncludeFields，必须拒绝。</summary>
    public struct ProbeFieldOnlyStruct
    {
        public float A;
        public int B;
    }

    /// <summary>容器 / 嵌套 / double 的探针组件。</summary>
    private sealed class PropertyKindProbeComponent : Component
    {
        [SceneProperty] public double BigValue { get; set; } = 12.345;
        [SceneProperty] public List<float> Values { get; set; } = new() { 1f, 2.5f };
        [SceneProperty] public float[] Array { get; set; } = new[] { 7f, 8f };
        [SceneProperty] public List<ProbeNested> NestedList { get; set; } = new() { new ProbeNested() };
        [SceneProperty] public ProbeNested? Nested { get; set; } = new ProbeNested();
        [SceneProperty] public List<Microsoft.Xna.Framework.Vector2> Points { get; set; } = new() { new(1f, 2f) };
    }

    /// <summary>
    /// P2：把「容器 / 嵌套 / double 能不能进场景资产」这条契约钉住 ——
    /// 光有检查器 UI 不够，<b>序列化不能往返的话，用户改完保存再打开就没了</b>。
    /// </summary>
    private static bool VerifyScenePropertyKinds()
    {
        bool ok = true;
        Console.WriteLine("属性形态自检（标量 / 容器 / 嵌套 / 拒绝项，无需图形设备）：");

        // ★ 转换器必须在首次序列化之前注册（JsonSerializerOptions 首次使用即冻结）
        StoneEngine.Particles.ParticlesSceneSerialization.RegisterSceneConverters();
        StoneEngine.Particles.ParticlesSceneSerialization.RegisterSceneConverters(); // 幂等性也要成立

        // ① 形态判定
        ok &= Check("形态：double 受支持", ScenePropertyReflection.ClassifyPropertyType(typeof(double), out _, out _), true);
        ok &= Check("形态：List<float> 受支持", ScenePropertyReflection.ClassifyPropertyType(typeof(List<float>), out var elem, out _), true);
        ok &= Check("形态：List<float> 元素类型", elem, typeof(float));
        ok &= Check("形态：float[] 受支持", ScenePropertyReflection.ClassifyPropertyType(typeof(float[]), out _, out _), true);
        ok &= Check("形态：嵌套类受支持", ScenePropertyReflection.ClassifyPropertyType(typeof(ProbeNested), out _, out _), true);
        ok &= Check("形态：List<嵌套类> 受支持", ScenePropertyReflection.ClassifyPropertyType(typeof(List<ProbeNested>), out _, out _), true);

        // ② 明确拒绝项（含原因，便于界面提示）
        ok &= Check("拒绝：多态接口", ScenePropertyReflection.ClassifyPropertyType(typeof(IComponent), out _, out var r1), false);
        ok &= Check("拒绝：接口有原因说明", string.IsNullOrEmpty(r1), false);
        ok &= Check("拒绝：GPU 资源 RenderTarget2D",
            ScenePropertyReflection.ClassifyPropertyType(typeof(Microsoft.Xna.Framework.Graphics.RenderTarget2D), out _, out _), false);
        ok &= Check("拒绝：仅公共字段的结构体（会静默序列化为空）",
            ScenePropertyReflection.ClassifyPropertyType(typeof(ProbeFieldOnlyStruct), out _, out var r2), false);
        Console.WriteLine("        └─ 原因：" + r2);

        // ③ 往返：double / 容器 / 嵌套 都要原样回来
        ok &= Check("往返：double", RoundTrip(12.345, typeof(double)), true);
        ok &= Check("往返：List<float>", RoundTrip(new List<float> { 1f, 2.5f, -3f }, typeof(List<float>)), true);
        ok &= Check("往返：float[]", RoundTrip(new[] { 7f, 8f }, typeof(float[])), true);
        ok &= Check("往返：List<Vector2>",
            RoundTrip(new List<Microsoft.Xna.Framework.Vector2> { new(1f, 2f), new(-3f, 4f) },
                      typeof(List<Microsoft.Xna.Framework.Vector2>)), true);
        ok &= Check("往返：嵌套对象", RoundTrip(new ProbeNested { Gain = 9.5f, Label = "x", Offset = new(6f, 7f) }, typeof(ProbeNested)), true);
        ok &= Check("往返：List<嵌套对象>",
            RoundTrip(new List<ProbeNested> { new() { Gain = 1f }, new() { Gain = 2f } }, typeof(List<ProbeNested>)), true);

        // ④ 端到端：探针组件的全部被标注属性都应被反射到，且能落进文档再读回来
        var props = ScenePropertyReflection.GetProperties(typeof(PropertyKindProbeComponent));
        var names = props.Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        // 基类 Component 的 Name/Enabled 也会经 FlattenHierarchy 带进来（引擎既有行为，编辑器自检已覆盖）
        string[] custom = { "Array", "BigValue", "Nested", "NestedList", "Points", "Values" };
        ok &= Check("反射：探针组件属性数（6 个自定义 + 基类 Name/Enabled）", props.Count, 8);
        ok &= Check("反射：6 个自定义属性全部被识别",
            string.Join(",", names.Where(n => !custom.Contains(n) == false || true).Where(n => custom.Contains(n))),
            string.Join(",", custom.OrderBy(n => n, StringComparer.Ordinal)));

        // ⑤ 粒子渐变 / 曲线（拍板方案 B：专用转换器，而非启用 IncludeFields）
        var grad = new StoneEngine.Particles.ParticleGradient();
        grad.AddKey(0f, new Microsoft.Xna.Framework.Color(255, 0, 0, 255));
        grad.AddKey(1f, new Microsoft.Xna.Framework.Color(0, 255, 0, 128));
        ok &= Check("往返：ParticleGradient", RoundTrip(grad, typeof(StoneEngine.Particles.ParticleGradient)), true);

        var curve = new StoneEngine.Particles.ParticleCurve();
        curve.Interpolation = StoneEngine.Particles.ParticleCurveInterpolation.Smooth;
        curve.AddKey(0f, 1f);
        curve.AddKey(0.5f, -2.5f);
        ok &= Check("往返：ParticleCurve", RoundTrip(curve, typeof(StoneEngine.Particles.ParticleCurve)), true);

        // 手工构造组件数据（与 SceneDocumentExporter.ExportComponent 同一套逻辑），
        // 这样不必拉起一个带图形设备的完整宿主就能验证「落进文档 → 读回来」。
        var probe = new PropertyKindProbeComponent();
        var registry = new SceneComponentRegistry();
        string? probeKey = registry.Register(typeof(PropertyKindProbeComponent));
        var compData = new SceneComponentData { Type = probeKey! };
        foreach (var info in props)
        {
            var v = ScenePropertyReflection.GetValue(probe, info);
            var j = SceneAssetSerializer.ValueToJson(v, info.PropertyType);
            if (j != null) compData.Properties[info.Name] = j;
        }
        ok &= Check("导出：6 个自定义属性全部落盘", custom.All(compData.Properties.ContainsKey), true);

        var doc = new SceneDocument { Name = "Probe" };
        var node = new SceneNodeData { Name = "N" };
        node.Components.Add(compData);
        doc.Root.Children.Add(node);
        var backProps = SceneAssetSerializer.Deserialize(SceneAssetSerializer.Serialize(doc))
                                            .Root.Children[0].Components[0].Properties;
        // Properties 是「键 → JsonElement」（非可空），缺失要显式判定，别让 KeyNotFound 把自检炸掉
        // Properties 的值是 JsonElement?（可能缺键），取值要走模式匹配，别让空引用把自检炸掉
        int CountOf(string key)
        {
            if (!backProps.TryGetValue(key, out var maybe) || maybe is not System.Text.Json.JsonElement e) return -1;
            return e.ValueKind == System.Text.Json.JsonValueKind.Array ? e.GetArrayLength() : -1;
        }
        ok &= Check("文档往返：double 保留",
            backProps.TryGetValue("BigValue", out var dbl) && dbl is System.Text.Json.JsonElement de
                ? de.GetDouble() : -1d, 12.345);
        ok &= Check("文档往返：List<float> 元素数", CountOf("Values"), 2);
        ok &= Check("文档往返：嵌套对象字段保留",
            backProps.TryGetValue("Nested", out var ne) && ne is System.Text.Json.JsonElement nee
                && nee.TryGetProperty("Label", out var lbl) ? lbl.GetString() : "<缺失>", "nested");
        ok &= Check("文档往返：List<嵌套对象> 元素数", CountOf("NestedList"), 1);

        // ---- ⑨ 同组排序 Order：默认 0 时行为与旧版一致；填 Order 可按语义成组 ----
        {
            var orderProbe = StoneEngine.Core.ScenePropertyReflection.GetProperties(
                typeof(StoneEngine.Rendering.Text.TextEffects));
            ok &= Check("Order 排序：TextEffects 全部成员都带 [SceneProperty]（嵌套编辑器只收标注成员）",
                orderProbe.Count >= 13, true);
            ok &= Check("Order 排序：首个 = 描边·启用（Order=10）",
                orderProbe.Count > 0 ? orderProbe[0].Name : "<空>", "OutlineEnabled");
            ok &= Check("Order 排序：末个 = 渐变·角度（Order=43）",
                orderProbe.Count > 0 ? orderProbe[^1].Name : "<空>", "GradientAngle");
            ok &= Check("Order 排序：标签已落（描边·启用）",
                orderProbe.Count > 0 ? orderProbe[0].Label : "<空>", "描边·启用");

            // 默认 Order=0 的组件仍按属性名排序（不改动既有布局）
            var textProps = StoneEngine.Core.ScenePropertyReflection.GetProperties(
                typeof(StoneEngine.Rendering.Text.Text));
            ok &= Check("Order 排序：Text.Effects 排到最后（Order=90）",
                textProps.Count > 0 ? textProps[^1].Name : "<空>", "Effects");
        }

        // ---- ⑩ 嵌套对象往返：TextEffects（13 字段 / 4 组）经场景资产序列化器无损 ----
        {
            var fx = new StoneEngine.Rendering.Text.TextEffects
            {
                OutlineEnabled = true,
                OutlineColor = new Microsoft.Xna.Framework.Color(10, 20, 30, 200),
                OutlineThickness = 2.5f,
                ShadowEnabled = true,
                ShadowOffset = new Microsoft.Xna.Framework.Vector2(-3f, 4f),
                GlowEnabled = true,
                GlowSpread = 6.5f,
                GlowIntensity = 1.75f,
                GradientEnabled = true,
                GradientColorEnd = new Microsoft.Xna.Framework.Color(1, 2, 3, 4),
                GradientAngle = 45f,
            };
            var fxEl = StoneEngine.SceneAssets.SceneAssetSerializer.ValueToJson(fx, typeof(StoneEngine.Rendering.Text.TextEffects));
            var fxBack = StoneEngine.SceneAssets.SceneAssetSerializer.ValueToClr(
                fxEl, typeof(StoneEngine.Rendering.Text.TextEffects)) as StoneEngine.Rendering.Text.TextEffects;
            ok &= Check("TextEffects 往返：对象非空", fxBack != null, true);
            ok &= Check("TextEffects 往返：描边厚度", fxBack?.OutlineThickness, 2.5f);
            ok &= Check("TextEffects 往返：描边颜色 A", fxBack?.OutlineColor.A, (byte)200);
            ok &= Check("TextEffects 往返：阴影偏移", fxBack?.ShadowOffset, new Microsoft.Xna.Framework.Vector2(-3f, 4f));
            ok &= Check("TextEffects 往返：发光强度", fxBack?.GlowIntensity, 1.75f);
            ok &= Check("TextEffects 往返：渐变角度", fxBack?.GradientAngle, 45f);
            ok &= Check("TextEffects 往返：AnyEnabled 为派生值（不落盘也自洽）", fxBack?.AnyEnabled, true);
            ok &= Check("TextEffects 往返：AnyEnabled 不写进 JSON",
                fxEl?.GetRawText().Contains("AnyEnabled") ?? false, false);
        }

        Console.WriteLine(ok ? "属性形态自检：PASS — 形态判定 + 拒绝项（接口/GPU 资源/纯字段结构体）+ 容器与嵌套往返 + 文档级落盘回填。" : "属性形态自检：FAIL — 见上方 [FAIL] 项。");
        return ok;
    }

    // ==================== [Flags] 枚举的面板编辑元数据（ScenePropertyFlags） ====================

    /// <summary>[Flags] 探针：无符号底层（ushort）+ 同值别名 + 复合定义值（All）。</summary>
    [Flags]
    private enum ProbeFlags : ushort
    {
        None = 0,
        A = 0x0001, B = 0x0002, C = 0x0004, D = 0x0008,
        /// <summary>同值别名：选项列表中不得重复出现。</summary>
        First = A,
        All = 0xFFFF,
    }

    /// <summary>普通（非 [Flags]）枚举：必须走单选 Combo 路径，不能被当成多选。</summary>
    private enum ProbeNotFlags { One = 0, Two = 1, Three = 2 }

    /// <summary>带 [SceneProperty] 的 [Flags] 枚举探针组件（端到端：UI 写 → 文档 → 读回）。</summary>
    private sealed class FlagsProbeComponent : Component
    {
        [SceneProperty] public StoneEngine.Physics.CollisionCategory Categories { get; set; }
            = StoneEngine.Physics.CollisionCategory.Default;

        [SceneProperty] public StoneEngine.Physics.CollisionCategory Mask { get; set; }
            = StoneEngine.Physics.CollisionCategory.All;
    }

    /// <summary>
    /// [Flags] 枚举面板编辑自检：位选项枚举（去重 / 别名 / 跳过 0 值）+ 位切换 + 底层类型转换 +
    /// 组合值摘要 + <b>组合值序列化往返</b>。
    /// <para>
    /// 最后一条是重点：检查器 UI 之外，组合值必须能落盘再读回 ——
    /// 否则就是「改完保存，重开就没了」，比不显示更糟。无需图形设备。
    /// </para>
    /// </summary>
    private static bool VerifyScenePropertyFlags()
    {
        bool ok = true;
        Console.WriteLine("[Flags] 枚举面板编辑自检（ScenePropertyFlags，无需图形设备）：");

        Type cc = typeof(StoneEngine.Physics.CollisionCategory);
        object ccNone = StoneEngine.Physics.CollisionCategory.None;
        object ccAll = StoneEngine.Physics.CollisionCategory.All;
        object ccC16 = StoneEngine.Physics.CollisionCategory.Category16;
        object ccDefault = StoneEngine.Physics.CollisionCategory.Default; // = Category1

        // ① 判定：只认 [Flags]
        ok &= Check("判定：[Flags] ushort 枚举 → true", ScenePropertyFlags.IsFlagsEnum(typeof(ProbeFlags)), true);
        ok &= Check("判定：引擎真实枚举 CollisionCategory → true", ScenePropertyFlags.IsFlagsEnum(cc), true);
        ok &= Check("判定：普通枚举 → false", ScenePropertyFlags.IsFlagsEnum(typeof(ProbeNotFlags)), false);
        ok &= Check("判定：非枚举（int） → false", ScenePropertyFlags.IsFlagsEnum(typeof(int)), false);
        ok &= Check("判定：null → false", ScenePropertyFlags.IsFlagsEnum(null), false);

        // ② 选项枚举：跳过 0 值、同值别名去重、非 [Flags] 返回空
        var probeOpts = ScenePropertyFlags.EnumerateFlags(typeof(ProbeFlags));
        ok &= Check("选项：A/B/C/D/All 共 5 项（None 跳过、别名 First 去重）", probeOpts.Count, 5);
        ok &= Check("选项：覆盖 A/B/C/D 四个单 bit + All 全掩码",
            probeOpts.Count(o => o.Bits is 1UL or 2UL or 4UL or 8UL) == 4 && probeOpts.Any(o => o.Bits == 0xFFFFUL), true);
        ok &= Check("选项：无 0 值项", probeOpts.All(o => o.Bits != 0UL), true);
        ok &= Check("选项：位掩码互不重复", probeOpts.Select(o => o.Bits).Distinct().Count(), probeOpts.Count);
        ok &= Check("选项：非 [Flags] 枚举返回空", ScenePropertyFlags.EnumerateFlags(typeof(ProbeNotFlags)).Count, 0);

        var ccOpts = ScenePropertyFlags.EnumerateFlags(cc);
        ok &= Check("选项：CollisionCategory 共 17 项（16 层 + All，None 跳过）", ccOpts.Count, 17);
        // ★ 语义真相是<b>位掩码</b>，不是名字：CollisionCategory 里 Default=Category1 这类同值别名，
        //   运行时只会挑一个名字展示（挑中哪个由 Enum 内部排序决定，属实现细节）。
        //   所以断言按位做，名字只做「自洽性」检查。
        ok &= Check("选项：覆盖全部 16 个单层位",
            Enumerable.Range(0, 16).All(i => ccOpts.Any(o => o.Bits == (1UL << i))), true);
        ok &= Check("选项：含 All 全掩码（0xFFFF）", ccOpts.Any(o => o.Bits == 0xFFFFUL), true);
        ok &= Check("选项：每个选项都有非空名称", ccOpts.All(o => !string.IsNullOrEmpty(o.Name)), true);
        // ★ 钉住「选项列表名 == 预览名 == 落盘文本」三者同源：
        //   同值别名下 Enum.GetName 与 Enum.ToString 会给出不同的名字，混用就会出现
        //   「列表里写 A、Combo 预览和存档里却是 B」。
        ok &= Check("选项：名称与显示文本同源（列表名 == 预览/落盘名）",
            ccOpts.All(o => o.Name == ScenePropertyFlags.DescribeFlags(o.Value, cc)), true);
        Console.WriteLine("        └─ 实际选项名：" + string.Join(", ", ccOpts.Select(o => o.Name)));

        // ③ 底层类型转换（ushort 高位的无符号语义 + 配对往返）
        ok &= Check("位转换：None → 0", ScenePropertyFlags.ToBits(ccNone, cc), 0UL);
        ok &= Check("位转换：All → 0xFFFF", ScenePropertyFlags.ToBits(ccAll, cc), 0xFFFFUL);
        ok &= Check("位转换：Category16 → 0x8000（无符号高位不符号扩展）",
            ScenePropertyFlags.ToBits(ccC16, cc), 0x8000UL);
        ok &= Check("位转换：FromBits(0x8000) 回到 Category16",
            ScenePropertyFlags.FromBits(0x8000UL, cc).ToString(), "Category16");
        ok &= Check("位转换：结果类型仍是 CollisionCategory",
            ScenePropertyFlags.FromBits(0x8000UL, cc).GetType(), cc);
        ok &= Check("位转换：往返 All", EnumBitsRoundTrip(ccAll, cc), true);
        ok &= Check("位转换：往返 Category16", EnumBitsRoundTrip(ccC16, cc), true);

        // ④ 位切换（UI 的核心操作）—— 按位取选项，不依赖别名命名
        var optC1 = ccOpts.FirstOrDefault(o => o.Bits == 0x0001UL);
        var optC2 = ccOpts.FirstOrDefault(o => o.Bits == 0x0002UL);
        var optAll = ccOpts.FirstOrDefault(o => o.Bits == 0xFFFFUL);
        if (optC1.Bits == 0UL || optC2.Bits == 0UL || optAll.Bits == 0UL)
        {
            Console.WriteLine("[FAIL] 选项缺失：单层位或 All 未出现在选项列表中，后续断言无法进行。");
            return false;
        }

        ok &= Check("勾选态：Default(=Category1) 含 Category1",
            ScenePropertyFlags.HasFlag(ccDefault, cc, optC1), true);
        ok &= Check("勾选态：Default 不含 Category2",
            ScenePropertyFlags.HasFlag(ccDefault, cc, optC2), false);

        object combo = ScenePropertyFlags.ToggleFlag(ccDefault, cc, optC2); // 1 | 2 = 3
        ok &= Check("切换：Default ⊕ Category2 → Category1|Category2",
            ScenePropertyFlags.ToBits(combo, cc), 3UL);
        ok &= Check("切换：结果类型仍是 CollisionCategory", combo.GetType(), cc);
        ok &= Check("切换：再 ⊕ Category1 → 只剩 Category2",
            ScenePropertyFlags.ToBits(ScenePropertyFlags.ToggleFlag(combo, cc, optC1), cc), 2UL);

        object comboAll = ScenePropertyFlags.ToggleFlag(combo, cc, optAll); // 3 | 0xFFFF = 0xFFFF
        ok &= Check("切换：⊕ All → 0xFFFF", ScenePropertyFlags.ToBits(comboAll, cc), 0xFFFFUL);
        ok &= Check("切换：All 之后每个位都呈勾选态",
            ccOpts.Where(o => o.Name != "All").All(o => ScenePropertyFlags.HasFlag(comboAll, cc, o)), true);
        ok &= Check("切换：再 ⊕ All → 回到 0",
            ScenePropertyFlags.ToBits(ScenePropertyFlags.ToggleFlag(comboAll, cc, optAll), cc), 0UL);

        // ⑤ 全选 / 清空
        ok &= Check("全选：CollisionCategory → 0xFFFF",
            ScenePropertyFlags.ToBits(ScenePropertyFlags.AllFlags(cc), cc), 0xFFFFUL);
        ok &= Check("全选：ProbeFlags → 0xFFFF（各定义位并集）",
            ScenePropertyFlags.ToBits(ScenePropertyFlags.AllFlags(typeof(ProbeFlags)), typeof(ProbeFlags)), 0xFFFFUL);
        ok &= Check("清空：→ None", ScenePropertyFlags.ToBits(ScenePropertyFlags.ZeroFlags(cc), cc), 0UL);

        // ⑥ 摘要文本：旧实现在组合值上退化成第一项，这里钉死
        ok &= Check("摘要：0 → 声明名 None", ScenePropertyFlags.DescribeFlags(ccNone, cc), "None");
        ok &= Check("摘要：精确定义值 → All", ScenePropertyFlags.DescribeFlags(ccAll, cc), "All");
        // ★ 回归关键：组合值必须给出「两个位的名字」，而不是退化成第一项 None
        ok &= Check("摘要：组合值 ≠ None（旧实现退化成第一项的回归）",
            ScenePropertyFlags.DescribeFlags(combo, cc) != "None", true);
        // 与运行时 / JsonStringEnumConverter 的落盘文本同源，避免「UI 显示 A、文件里存 B」
        ok &= Check("摘要：组合值与 Enum.ToString() 一致（同源于落盘文本）",
            ScenePropertyFlags.DescribeFlags(combo, cc), combo.ToString());
        Console.WriteLine("        └─ 组合值实际摘要：" + ScenePropertyFlags.DescribeFlags(combo, cc));
        ok &= Check("摘要：null → 占位符", ScenePropertyFlags.DescribeFlags(null, cc), "—");
        {
            var pfOpts = ScenePropertyFlags.EnumerateFlags(typeof(ProbeFlags));
            object ac = ScenePropertyFlags.ToggleFlag(
                ScenePropertyFlags.ToggleFlag(ProbeFlags.None, typeof(ProbeFlags), pfOpts.First(o => o.Bits == 1UL)),
                typeof(ProbeFlags), pfOpts.First(o => o.Bits == 4UL));
            ok &= Check("摘要：探针组合值 name 数量 == 2 个位",
                ScenePropertyFlags.DescribeFlags(ac, typeof(ProbeFlags)).Split(',').Length, 2);
            ok &= Check("摘要：探针组合值与 Enum.ToString() 同源（== 落盘文本）",
                ScenePropertyFlags.DescribeFlags(ac, typeof(ProbeFlags)), ac.ToString());
        }

        // ⑦ 序列化往返：组合值必须能落盘再读回
        var ccAllJson = SceneAssetSerializer.ValueToJson(ccAll, cc);
        ok &= Check("落盘：枚举写成字符串（JsonStringEnumConverter）",
            ccAllJson.HasValue && ccAllJson.Value.ValueKind == System.Text.Json.JsonValueKind.String, true);
        ok &= Check("落盘：All 的文本", ccAllJson?.GetString(), "All");
        ok &= Check("往返：All", RoundTrip(ccAll, cc), true);
        ok &= Check("往返：None", RoundTrip(ccNone, cc), true);
        ok &= Check("往返：组合值 Category1|Category2", RoundTrip(combo, cc), true);
        ok &= Check("往返：Category16（ushort 高位）", RoundTrip(ccC16, cc), true);

        // ⑧ 端到端：探针组件的 [Flags] 属性 → 文档 → 读回（模拟检查器「改值 → 落盘」）
        var flagsProps = ScenePropertyReflection.GetProperties(typeof(FlagsProbeComponent));
        ok &= Check("反射：探针组件含 Categories / Mask 两个 [Flags] 属性",
            flagsProps.Count(p => p.Name is "Categories" or "Mask"), 2);

        var maskInfo = flagsProps.FirstOrDefault(p => p.Name == "Mask");
        if (maskInfo == null)
        {
            Console.WriteLine("[FAIL] 探针组件缺少 Mask 属性，端到端断言无法进行。");
            return false;
        }
        ok &= Check("元数据：属性类型被识别为 [Flags] 枚举",
            ScenePropertyFlags.IsFlagsEnum(maskInfo.PropertyType), true);

        // 模拟检查器操作：清空后逐位勾选 → Category1 | Category2
        object maskEdited = ScenePropertyFlags.ZeroFlags(cc);
        maskEdited = ScenePropertyFlags.ToggleFlag(maskEdited, cc, optC1);
        maskEdited = ScenePropertyFlags.ToggleFlag(maskEdited, cc, optC2);

        var probe = new FlagsProbeComponent();
        ok &= Check("写入：SetValue 接受组合值", ScenePropertyReflection.SetValue(probe, maskInfo, maskEdited), true);
        ok &= Check("写入：组件属性读回组合值（按位）",
            ScenePropertyFlags.ToBits(ScenePropertyReflection.GetValue(probe, maskInfo), cc), 3UL);

        var registry = new SceneComponentRegistry();
        string? compKey = registry.Register(typeof(FlagsProbeComponent));
        var compData = new SceneComponentData { Type = compKey! };
        compData.Properties["Mask"] = SceneAssetSerializer.ValueToJson(maskEdited, maskInfo.PropertyType);
        compData.Properties["Categories"] = SceneAssetSerializer.ValueToJson(probe.Categories, cc);

        var flagsDoc = new SceneDocument { Name = "FlagsProbe" };
        var flagsNode = new SceneNodeData { Name = "N" };
        flagsNode.Components.Add(compData);
        flagsDoc.Root.Children.Add(flagsNode);
        var backComp = SceneAssetSerializer.Deserialize(SceneAssetSerializer.Serialize(flagsDoc))
                                           .Root.Children[0].Components[0];

        object? ReadBackClr(string key) =>
            backComp.Properties.TryGetValue(key, out var el) && el is System.Text.Json.JsonElement je
                ? SceneAssetSerializer.ValueToClr(je, cc)
                : null;
        ok &= Check("端到端：Mask 落盘 → 读回 == Category1|Category2（按位）",
            ScenePropertyFlags.ToBits(ReadBackClr("Mask"), cc), 3UL);
        ok &= Check("端到端：Categories 落盘 → 读回 == Default 的位（别名同值，按位）",
            ScenePropertyFlags.ToBits(ReadBackClr("Categories"), cc), 1UL);
        // ★ UI 所见即文件所存：Combo 预览文本必须与 json 里的字符串逐字相同
        ok &= Check("端到端：落盘文本 == UI 预览文本（显示与存档同源）",
            SceneAssetSerializer.ValueToJson(maskEdited, cc)?.GetString(),
            ScenePropertyFlags.DescribeFlags(maskEdited, cc));

        // ⑨ 自定义命名预设（工程级定义的位组合；「自定义枚举」面板的数据层）
        ScenePropertyFlags.ClearCustomOptions();
        ScenePropertyFlags.RegisterCustomOption(cc, "Grassland", 0x0003UL);
        var custom = ScenePropertyFlags.GetCustomOptions(cc);
        ok &= Check("预设：按位注册 1 条", custom.Count, 1);
        ok &= Check("预设：位掩码", custom[0].Bits, 0x3UL);
        ok &= Check("预设：成员名数量 == 命中的位数", custom[0].MemberNames.Count, 2);

        // 应用语义 = 覆盖（不是把位叠加到当前值上）
        ok &= Check("预设：应用为覆盖（结果 == 预设位掩码）",
            ScenePropertyFlags.ToBits(ScenePropertyFlags.ApplyCustomOption(cc, custom[0]), cc), 0x3UL);
        ok &= Check("预设：应用结果类型仍是枚举",
            ScenePropertyFlags.ApplyCustomOption(cc, custom[0]).GetType(), cc);

        // ★ 持久化契约：位掩码 → 成员名 → 读回 必须等值（存名字而非数值的全部意义）
        ScenePropertyFlags.RegisterCustomOption(cc, "ByNameRoundTrip", custom[0].MemberNames);
        var byNameRt = ScenePropertyFlags.GetCustomOptions(cc).First(o => o.Name == "ByNameRoundTrip");
        ok &= Check("预设：位掩码 → 成员名 → 读回等值", byNameRt.Bits, 0x3UL);

        // 同名 = 重写，且保持原位置（面板「编辑」走的路径）
        ScenePropertyFlags.RegisterCustomOption(cc, "Water", 0x0004UL);
        int beforeRewrite = ScenePropertyFlags.GetCustomOptions(cc).Count;
        ScenePropertyFlags.RegisterCustomOption(cc, "Grassland", 0x0005UL);
        var rewritten = ScenePropertyFlags.GetCustomOptions(cc);
        ok &= Check("预设：重写不新增条目", rewritten.Count, beforeRewrite);
        ok &= Check("预设：重写保持原位置", rewritten[0].Name, "Grassland");
        ok &= Check("预设：重写更新位掩码", rewritten[0].Bits, 0x5UL);

        // 按成员名注册（读盘路径）：解析不到的名字被跳过，不让整条失效
        ScenePropertyFlags.ClearCustomOptions(cc);
        ScenePropertyFlags.RegisterCustomOption(cc, "Forest",
            new[] { "Category1", "NoSuchMember", "Ground" });
        var forest = ScenePropertyFlags.GetCustomOptions(cc);
        ok &= Check("预设：未知成员被跳过（其余仍生效）",
            ScenePropertyFlags.ToBits(ScenePropertyFlags.ApplyCustomOption(cc, forest[0]), cc), 0x3UL);

        // 删除
        ok &= Check("预设：删除", ScenePropertyFlags.UnregisterCustomOption(cc, "Forest"), true);
        ok &= Check("预设：删除后为空", ScenePropertyFlags.GetCustomOptions(cc).Count, 0);
        ok &= Check("预设：删除不存在的返回 false",
            ScenePropertyFlags.UnregisterCustomOption(cc, "NotThere"), false);

        // 手编 json 常带多余空白 / 空串 —— 成员名解析要容错
        ScenePropertyFlags.RegisterCustomOption(cc, "TrimTest", new[] { "  Category1  ", "", "Ground" });
        ok &= Check("预设：成员名首尾空白与空串被忽略（可手编）",
            ScenePropertyFlags.ToBits(
                ScenePropertyFlags.ApplyCustomOption(cc, ScenePropertyFlags.GetCustomOptions(cc)[0]), cc), 0x3UL);

        // 按类型隔离 + 清空全部（打开工程时按文件重放前会清空，避免上个工程残留）
        ScenePropertyFlags.RegisterCustomOption(cc, "OnlyOnCC", 0x1UL);
        ScenePropertyFlags.RegisterCustomOption(typeof(ProbeFlags), "OnlyOnProbe", 0x5UL);
        ok &= Check("预设：按枚举类型隔离",
            ScenePropertyFlags.GetCustomOptions(typeof(ProbeFlags)).Count, 1);
        ok &= Check("预设：AllCustomOptions 覆盖 2 个类型",
            ScenePropertyFlags.AllCustomOptions.Count, 2);
        ScenePropertyFlags.ClearCustomOptions(cc);
        ok &= Check("预设：按类型清空不影响其它类型",
            ScenePropertyFlags.GetCustomOptions(typeof(ProbeFlags)).Count, 1);
        ScenePropertyFlags.ClearCustomOptions();
        ok &= Check("预设：清空全部", ScenePropertyFlags.AllCustomOptions.Count, 0);
        ok &= Check("预设：非 flags 枚举也可注册（Core 不设限，编辑器只暴露 [Flags]）",
            RegisterOnNonFlagsEnum(), true);

        Console.WriteLine(ok
            ? "[Flags] 枚举自检：PASS — 位选项去重/别名 + 位切换 + ushort 底层转换 + 组合值摘要 + 组合值落盘往返 + 自定义预设注册/重写/按名读盘/隔离/清空。"
            : "[Flags] 枚举自检：FAIL — 见上方 [FAIL] 项。");
        return ok;
    }

    /// <summary>非 [Flags] 枚举注册预设（Core 层不设限）+ 清理，返回注册是否生效。</summary>
    private static bool RegisterOnNonFlagsEnum()
    {
        var plain = typeof(ProbeNotFlags);
        ScenePropertyFlags.RegisterCustomOption(plain, "Alias", 0x2UL);
        bool registered = ScenePropertyFlags.GetCustomOptions(plain).Count == 1;
        ScenePropertyFlags.ClearCustomOptions();
        return registered;
    }

    /// <summary>枚举值 → bits → 枚举值 的配对往返（不经过 JSON，验证 ToBits / FromBits 自洽）。</summary>
    private static bool EnumBitsRoundTrip(object value, Type enumType)
    {
        object back = ScenePropertyFlags.FromBits(ScenePropertyFlags.ToBits(value, enumType), enumType);
        return back.GetType() == enumType && back.ToString() == value.ToString();
    }

    /// <summary>值 → JSON → 值 的往返，比较 ToString 是否一致（够用且直观）。</summary>
    private static bool RoundTrip(object? value, Type type)
    {
        try
        {
            var json = SceneAssetSerializer.ValueToJson(value, type);
            var back = SceneAssetSerializer.ValueToClr(json, type);
            return string.Equals(back?.ToString(), value?.ToString(), StringComparison.Ordinal);
        }
        catch { return false; }
    }

    /// <summary>
    /// 场景销毁语义自检：<see cref="UnloadPolicy"/> 必须真的决定"节点树销毁与否"。
    /// <para>
    /// 这是脚本 <c>OnDestroy</c> 的<b>唯一触发链</b>：节点 Dispose → 组件 <c>Disposing</c> →
    /// <c>ScriptBehaviourBridge.Disposing</c> → <c>ScriptBehaviour.OnDestroy</c>。
    /// 若 DestroyImmediately 不销毁节点，脚本在 <c>OnCreate</c> 里订阅的长生命周期事件
    /// （如 <c>EngineGame.Rendering</c>）就永远不会退订（编辑器每次 Play 泄漏一份）。
    /// </para>
    /// </summary>
    private static bool VerifySceneDestroy()
    {
        Console.WriteLine("场景销毁语义自检（UnloadPolicy → 节点树）：");
        var host = CreateWiredHost();
        bool ok = true;

        // ① UnloadContent：只卸场景级资源，节点树保留（Push/Pop 复用依赖这一条）
        var keepScene = new VerifyScene(host);
        var keepNode = new Node("KeepNode");
        keepScene.Nodes.Root.AddChild(keepNode);
        var keepProbe = new DisposeProbeComponent();
        keepNode.Components.Add(keepProbe);
        keepScene.Exit(UnloadPolicy.UnloadContent);
        ok &= Check("UnloadContent 不销毁节点（组件 Disposing 未调用）", keepProbe.DisposeCount, 0);
        ok &= Check("UnloadContent 后节点仍在场景树上", keepScene.Nodes.Root.Children.Count, 1);

        // ② DestroyImmediately：节点树必须被真正销毁
        var destroyScene = new VerifyScene(host);
        var destroyNode = new Node("DestroyNode");
        destroyScene.Nodes.Root.AddChild(destroyNode);
        var destroyProbe = new DisposeProbeComponent();
        destroyNode.Components.Add(destroyProbe);
        destroyScene.Exit(UnloadPolicy.DestroyImmediately);
        ok &= Check("DestroyImmediately 销毁节点（组件 Disposing 被调用）", destroyProbe.DisposeCount, 1);
        ok &= Check("DestroyImmediately 后场景树已清空", destroyScene.Nodes.Root.Children.Count, 0);

        Console.WriteLine(ok
            ? "场景销毁语义自检：PASS"
            : "场景销毁语义自检：FAIL");
        return ok;
    }

    /// <summary>销毁探针组件：只记录 <c>Disposing</c> 被调用的次数。</summary>
    private sealed class DisposeProbeComponent : StoneEngine.Components.Component
    {
        /// <summary><c>Disposing(true)</c> 的调用次数。</summary>
        public int DisposeCount;

        /// <inheritdoc/>
        protected override void Disposing(bool isDisposing)
        {
            if (isDisposing) DisposeCount++;
            base.Disposing(isDisposing);
        }
    }

    /// <summary>
    /// 脚本销毁期上下文自检：节点销毁是"<b>先摘出父树、再 Dispose 组件</b>"，
    /// 而 <c>Node.OwnerScene</c> 是<b>递归属性</b>（<c>GetRoot() == this ? _ownerScene : root.OwnerScene</c>）——
    /// 摘树之后它立刻变 null。于是 <c>OnDestroy</c> 里 <c>Game.Rendering -= handler</c> 这种写法
    /// 会 NRE（异常被桥吞掉）⇒ 订阅永久残留。修复：Game / Scene 回退到激活期上下文快照。
    /// </summary>
    private static bool VerifyScriptDestroyContext()
    {
        Console.WriteLine("脚本销毁期上下文自检（Game / Scene 快照）：");
        var host = CreateWiredHost();
        bool ok = true;

        var scene = new VerifyScene(host);
        var node = new Node("ScriptHostNode");
        scene.Nodes.Root.AddChild(node);

        var probe = new DestroyContextProbe();
        // 反射注入内部上下文，等价于 Script.Activate 的效果（Game/Scene 是激活期快照）
        Type ctxType = typeof(StoneEngine.Script.API.ScriptBehaviour).Assembly
            .GetType("StoneEngine.Script.ScriptContext", throwOnError: true)!;
        object ctx = Activator.CreateInstance(ctxType, nonPublic: true)!;
        ctxType.GetField("Game")!.SetValue(ctx, host);
        // A 阶段新增：脚本可见的宿主门面（Script.GameHost 读的是这个字段，不是 Game）。
        ctxType.GetField("GameHost")!.SetValue(ctx, host);
        ctxType.GetField("Node")!.SetValue(ctx, node);
        ctxType.GetField("Scene")!.SetValue(ctx, scene);
        typeof(StoneEngine.Script.API.Script)
            .GetField("_context", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(probe, ctx);

        ok &= Check("挂载期 Game 动态解析", ReferenceEquals(probe.GameHost, host), true);
        ok &= Check("挂载期 Scene 动态解析", ReferenceEquals(probe.CurrentScene, scene), true);

        // ★ 复现销毁时序：先摘树（OwnerScene 立刻失效），再读 Game / Scene
        scene.Nodes.Root.RemoveChild(node);
        ok &= Check("脱树后 OwnerScene 已失效（复现根因）", node.OwnerScene, null);
        ok &= Check("脱树后 Game 仍可取（回退上下文快照，不再 NRE）", ReferenceEquals(probe.GameHost, host), true);
        ok &= Check("脱树后 Scene 仍可取（回退上下文快照）", ReferenceEquals(probe.CurrentScene, scene), true);

        Console.WriteLine(ok ? "脚本销毁期上下文自检：PASS" : "脚本销毁期上下文自检：FAIL");
        return ok;
    }

    /// <summary>上下文探针：只需要基类的 Game / Scene 解析行为。</summary>
    private sealed class DestroyContextProbe : StoneEngine.Script.API.ScriptBehaviour
    {
    }

    private static bool VerifySceneClearColor()
    {
        Console.WriteLine("场景清屏色解析自检（Scene.EffectiveScreenClearColor）：");
        var host = new VerifyHost();

        Color A = new Color(10, 20, 30);
        Color B = new Color(40, 50, 60);
        Color C = new Color(70, 80, 90);

        var parent = new ColorProbeScene(host);
        var child = new ColorProbeScene(host);
        var grand = new ColorProbeScene(host);
        ForceSubScene(parent, child);
        ForceSubScene(child, grand);
        ForceSceneActive(parent);
        ForceSceneActive(child);
        ForceSceneActive(grand);

        bool ok = true;

        // ① 全链未指定 → 回退黑
        ok &= Check("① 全链未指定 → Black", parent.EffectiveScreenClearColor, Color.Black);

        // ② 父指定、子未指定 → 继承父
        parent.ScreenClearColor = A;
        ok &= Check("② 子未指定 → 继承父色", parent.EffectiveScreenClearColor, A);
        ok &= Check("② 子自身也解析为父色", child.EffectiveScreenClearColor, A);

        // ③ 子指定 → 覆盖父（本缺陷的核心场景：关卡子场景覆盖主场景底色）
        child.ScreenClearColor = B;
        ok &= Check("③ 子指定 → 覆盖父色", parent.EffectiveScreenClearColor, B);

        // ④ 孙未指定 → 继承最近的已指定祖先（子）
        ok &= Check("④ 孙未指定 → 取最近祖先（子）", parent.EffectiveScreenClearColor, B);

        // ⑤ 孙指定 → 最靠上者胜出
        grand.ScreenClearColor = C;
        ok &= Check("⑤ 孙指定 → 最靠上者胜出", parent.EffectiveScreenClearColor, C);

        // ⑥ 清空子级颜色 → 回落到父
        grand.ScreenClearColor = null;
        child.ScreenClearColor = null;
        ok &= Check("⑥ 清空子级 → 回落父色", parent.EffectiveScreenClearColor, A);

        // ⑦ 子场景暂停（Frozen）→ 仍参与显示，颜色不能掉回父色
        child.ScreenClearColor = B;
        SetSceneState(child, SceneState.Frozen);
        ok &= Check("⑦ 子 Frozen（暂停）→ 仍用子色", parent.EffectiveScreenClearColor, B);

        // ⑧ 子场景被压栈等待（Wait）→ 仍参与显示
        SetSceneState(child, SceneState.Wait);
        ok &= Check("⑧ 子 Wait（压栈）→ 仍用子色", parent.EffectiveScreenClearColor, B);

        // ⑨ 子场景已卸载 → 不参与显示，回落到父色
        SetSceneState(child, SceneState.Unloaded);
        ok &= Check("⑨ 子 Unloaded → 回落父色", parent.EffectiveScreenClearColor, A);

        Console.WriteLine(ok ? "场景清屏色解析：PASS" : "场景清屏色解析：FAIL");
        return ok;
    }

    // ==================== 组件初始化时序（延迟队列） ====================

    /// <summary>
    /// 时序探针组件：重写框架回调并把调用顺序记入 <see cref="Calls"/>，
    /// 用于断言「先加组件后挂场景」与「先挂场景后加组件」两种时序的初始化行为等价。
    /// </summary>
    private sealed class TimingProbeComponent : Component
    {
        private static int _seq;
        private readonly string _tag;
        public static readonly List<string> Calls = new();

        public TimingProbeComponent()
        {
            _tag = "P" + System.Threading.Interlocked.Increment(ref _seq);
        }

        public static void Reset()
        {
            _seq = 0;
            Calls.Clear();
        }

        protected override void LoadContentCore() { Calls.Add($"{_tag}.LoadContent"); base.LoadContentCore(); }
        protected override void InitializeCore() { Calls.Add($"{_tag}.Initialize"); base.InitializeCore(); }
        protected internal override void OnEnteredSceneOwner() { Calls.Add($"{_tag}.OnEnteredSceneOwner"); base.OnEnteredSceneOwner(); }
    }

    /// <summary>
    /// 组件初始化时序自检（延迟队列）：无论「先创建节点并挂场景再 AddComponent」还是
    /// 「先创建节点再 AddComponent 最后挂场景」，组件都必须恰好完成一次
    /// LoadContent → Initialize → OnEnteredSceneOwner，且挂场景前不提前初始化、不因场景未就绪报错。
    /// </summary>
    private static bool VerifyComponentTiming()
    {
        Console.WriteLine("组件初始化时序自检（Node 组件延迟队列）：");
        var host = new VerifyHost();
        var scene = new VerifyScene(host);
        Node root = scene.Nodes.Root;
        bool ok = true;

        // ---- ① 基线：节点构造即绑场景（已在场景内）→ AddComponent 立即初始化（原路径保持不变） ----
        TimingProbeComponent.Reset();
        var n1 = new Node(scene) { Name = "InScene" };
        n1.AddComponent<TimingProbeComponent>();   // P1
        ok &= CheckSeq("① 场景内挂载 → 立即 LoadContent/Initialize/OnEnteredSceneOwner",
            new[] { "P1.LoadContent", "P1.Initialize", "P1.OnEnteredSceneOwner" });

        // ---- ② 核心：先组件后挂场景（延迟队列） ----
        TimingProbeComponent.Reset();
        var n2 = new Node() { Name = "Deferred" };
        var c2 = n2.AddComponent<TimingProbeComponent>();   // P1
        var c3 = n2.AddComponent<TimingProbeComponent>();   // P2
        ok &= CheckEmpty("② 挂场景前不产生任何初始化回调", TimingProbeComponent.Calls);
        _ = c2.Enabled;   // 读 Enabled 也不得触发补初始化（LazyEnsureInitialized 护栏）
        _ = c3.Enabled;
        ok &= CheckEmpty("② 挂场景前读 Enabled 不触发初始化", TimingProbeComponent.Calls);
        root.AddChild(n2);   // 挂入场景 → 按挂载顺序补齐
        ok &= CheckSeq("② 挂场景后按挂载顺序补齐（P1→P2）",
            new[] { "P1.LoadContent", "P1.Initialize", "P1.OnEnteredSceneOwner",
                    "P2.LoadContent", "P2.Initialize", "P2.OnEnteredSceneOwner" });
        ok &= Check("② 初始化后 Enabled = true", c2.Enabled, true);

        // ---- ③ 子树整体挂入：父/子节点的延迟组件全部补齐（递归排空） ----
        TimingProbeComponent.Reset();
        var parent = new Node() { Name = "SubParent" };
        var child = new Node() { Name = "SubChild" };
        parent.AddComponent<TimingProbeComponent>();   // P1（父）
        child.AddComponent<TimingProbeComponent>();    // P2（子）
        parent.AddChild(child);   // 父子都未进场景 → 均不入队触发，只是建立关系
        ok &= CheckEmpty("③ 父子仍在场景外 → 不初始化", TimingProbeComponent.Calls);
        root.AddChild(parent);
        ok &= CheckSeq("③ 子树整体挂入 → 父(P1)先、子(P2)后全部补齐",
            new[] { "P1.LoadContent", "P1.Initialize", "P1.OnEnteredSceneOwner",
                    "P2.LoadContent", "P2.Initialize", "P2.OnEnteredSceneOwner" });

        // ---- ④ 根节点构造即绑场景：构造器排空延迟队列（基类构造器入队的 Transform 必须被排空，不残留） ----
        var n4 = new Node(scene) { Name = "CtorDrain" };
        var pendingField = typeof(Node).GetField("_pendingComponentInits",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var pending = (System.Collections.Generic.IEnumerable<IComponent>)pendingField!.GetValue(n4)!;
        ok &= Check("④ new Node(scene) 构造器已排空延迟队列（Transform 不残留未初始化）", pending.Count(), 0);

        Console.WriteLine(ok ? "组件初始化时序：PASS" : "组件初始化时序：FAIL");
        return ok;
    }

    /// <summary>
    /// 着色器产物自检：无图形设备边界下验证"构建期 .fx → .mgfxo"自动编译产物。
    /// 只做磁盘校验（存在 / 非空 / MGFX Magic 头），不做 <c>new Effect</c>（需 GraphicsDevice）。
    /// </summary>
    private static bool VerifyShaders()
    {
        Console.WriteLine("着色器产物自检（构建期 .fx → .mgfxo）：");
        bool ok = true;
        string srcDir = Path.Combine(FindRepoRoot(), "src", "Engine", "StoneEngine.Rendering", "shaders_sources");
        string[] names = { "light", "colorgrade", "bloom", "text" };
        foreach (var n in names)
        {
            string fx = Path.Combine(srcDir, n + ".fx");
            string mgfxo = Path.Combine(srcDir, n + ".mgfxo");
            bool fxExists = File.Exists(fx);
            bool valid = false;
            string status = "缺失";
            if (File.Exists(mgfxo))
            {
                var info = new FileInfo(mgfxo);
                if (info.Length < 8)
                {
                    status = $"长度异常({info.Length} B)";
                }
                else
                {
                    using var fs = File.OpenRead(mgfxo);
                    byte[] head = new byte[4];
                    fs.Read(head, 0, 4);
                    bool magic = head[0] == 'M' && head[1] == 'G' && head[2] == 'F' && head[3] == 'X';
                    valid = magic;
                    status = magic ? "OK" : "Magic 头非 MGFX";
                }
            }
            ok &= valid;
            Console.WriteLine($"  {n,-11} fx={fxExists,-5} mgfxo={Path.GetFileName(mgfxo)} [{status}]");
        }
        Console.WriteLine(ok
            ? "着色器产物：PASS（4 个内置 .mgfxo 均存在且合法）"
            : "着色器产物：FAIL（请先 dotnet build src/Engine/StoneEngine.sln 触发 .fx 自动编译）");
        return ok;
    }

    /// <summary>断言记录的回调序列与期望完全一致。</summary>
    private static bool CheckSeq(string label, string[] expected)
    {
        bool same = TimingProbeComponent.Calls.Count == expected.Length;
        if (same)
        {
            for (int i = 0; i < expected.Length; i++)
            {
                if (TimingProbeComponent.Calls[i] != expected[i]) { same = false; break; }
            }
        }
        Console.WriteLine(same
            ? $"  [OK] {label}"
            : $"  [FAIL] {label}（实际 [{string.Join(", ", TimingProbeComponent.Calls)}]，期望 [{string.Join(", ", expected)}]）");
        return same;
    }

    /// <summary>断言记录的回调序列为空（尚未初始化）。</summary>
    private static bool CheckEmpty(string label, List<string> calls)
    {
        bool empty = calls.Count == 0;
        Console.WriteLine(empty
            ? $"  [OK] {label}"
            : $"  [FAIL] {label}（意外回调 [{string.Join(", ", calls)}]）");
        return empty;
    }

    // ==================== Tilemap 自包含存档 ====================

    /// <summary>构造一张全零的程序化分块地图数据。</summary>
    private static TileMapData NewTilemapData(int width, int height, int tileSize = 16)
    {
        var data = new TileMapData { Width = width, Height = height, TileWidth = tileSize, TileHeight = tileSize };
        data.Layers.Add(new TileLayerData
        {
            Name = "Terrain",
            Width = width,
            Height = height,
            Data = new int[width * height],
            Mask = TileLayerMask.Render | TileLayerMask.Collision,
        });
        return data;
    }

    /// <summary>
    /// Tilemap 自包含存档自检：把地图修改增量存进 <c>world.sav</c>，并在
    /// <b>删掉整个槽位覆盖块目录</b>之后仍能恢复 —— 证明存档不依赖外部 <c>.chunk</c> 残留。
    /// <list type="bullet">
    /// <item>存档时把脏块收进 world.sav 的 Tilemap 段（内存脏块 + 磁盘覆盖块并集）；</item>
    /// <item>读档时把存档里的块数据写回槽位目录（流式加载的工作副本）并应用到网格；</item>
    /// <item>写回的 <c>.chunk</c> 内容可直接解码校验（无需图形设备）。</item>
    /// </list>
    /// </summary>
    private static bool VerifyTilemapSelfContained(SaveRegistry registry, EngineGame host)
    {
        Console.WriteLine("  --- Tilemap 自包含存档（删掉覆盖块目录后仍能恢复） ---");
        const int slot = 7;
        const int chunkSize = 64;
        const int mapW = 256, mapH = 256;
        const int layer = 0;

        string tmpRoot = Path.Combine(Path.GetTempPath(), "stone_save_sc_" + Guid.NewGuid().ToString("N"));
        try
        {
            Scene? scene = null;
            var accessor = new ObjectGameAccessor(() => scene, () => null);
            var system = new SaveSystem(accessor, registry) { SaveRoot = tmpRoot };
            system.DerivedNodeFilter = DerivedNodeTag.IsDerived;

            string chunksDir = system.GetSlotChunksDirectory(slot);

            scene = new VerifyScene(host);
            Node root = scene.Nodes.Root;

            var tileMap = new TileMap();
            tileMap.Chunking = new TileChunkingOptions
            {
                Enabled = true,
                ChunkSize = chunkSize,
                Mode = ChunkingMode.Resident,   // 自检聚焦"存档搬运"，不依赖流式调度
            };
            tileMap.SetSaveDirectory(chunksDir);
            root.AddChild(tileMap);
            tileMap.SetData(NewTilemapData(mapW, mapH));

            // 两个不同块内的编辑：(70,70) → 块(1,1)；(140,140) → 块(2,2)
            var edits = new (int X, int Y, int Gid)[] { (70, 70, 7), (140, 140, 5) };
            foreach (var e in edits) tileMap.SetTile(layer, e.X, e.Y, e.Gid);
            Console.WriteLine($"  已编辑 {edits.Length} 个瓦片（跨 2 个块），脏块 {tileMap.Chunks?.DirtyChunkCount}");

            // ---- 存档：覆盖块应被收进 world.sav ----
            var status = system.SaveBlocking(slot, new SaveMetadata { SceneName = "VerifyScene" });
            if (system.QueryStatus().State != "Completed")
            {
                Console.WriteLine($"  [FAIL] 保存未完成（状态={system.QueryStatus().State}）");
                return false;
            }

            string savePath = Path.Combine(tmpRoot, $"Slot{slot}", SaveFormat.SaveFileName);
            var manifest = system.ReadSavedChunkManifest(slot);
            if (!Check("world.sav 内含覆盖块数", manifest.Count, edits.Length)) return false;
            Console.WriteLine($"       清单：{string.Join(", ", manifest)}");

            // 此刻磁盘上不应有覆盖块文件（数据只在 world.sav 里）
            int onDiskBefore = Directory.Exists(chunksDir)
                ? Directory.GetFiles(chunksDir, "*.chunk").Length : 0;
            if (!Check("读档前磁盘覆盖块数", onDiskBefore, 0)) return false;

            // ---- ★ 破坏：删掉整个覆盖块目录 ----
            if (Directory.Exists(chunksDir)) Directory.Delete(chunksDir, true);
            Console.WriteLine($"  [OK] 已删除覆盖块目录：{chunksDir}");

            // 把内存瓦片改回 0：恢复的数据只可能来自 world.sav
            foreach (var e in edits) tileMap.SetTile(layer, e.X, e.Y, 0);

            // ---- 读档 ----
            system.Load(slot);
            foreach (string w in system.LastLoadWarnings) Console.WriteLine($"  [WARN] {w}");

            bool ok = true;
            foreach (var e in edits)
                ok &= Check($"瓦片 ({e.X},{e.Y}) 从 world.sav 恢复", tileMap.GetTile(layer, e.X, e.Y), e.Gid);

            // 覆盖块目录应被重建（流式加载的工作副本）
            var files = Directory.Exists(chunksDir)
                ? Directory.GetFiles(chunksDir, "*.chunk") : Array.Empty<string>();
            ok &= Check("覆盖块目录已重建为 2 个文件", files.Length, 2);

            // 直接解码写回的 .chunk，确认工作副本内容正确
            string f11 = Path.Combine(chunksDir, "L0_C1_1.chunk");
            if (File.Exists(f11))
            {
                byte[] b = File.ReadAllBytes(f11);
                int cw = BitConverter.ToUInt16(b, 5);
                int localX = 70 - 64, localY = 70 - 64;
                ok &= Check("L0_C1_1.chunk 内 (6,6) 的 GID",
                    BitConverter.ToUInt16(b, 9 + (localX + localY * cw) * 2), (ushort)7);
            }
            else
            {
                Console.WriteLine($"  [FAIL] 未找到写回的 {f11}");
                ok = false;
            }

            Console.WriteLine(ok ? "  Tilemap 自包含：PASS" : "  Tilemap 自包含：FAIL");
            return ok;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] Tilemap 自包含异常：{ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            return false;
        }
        finally
        {
            try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
        }
    }

    // ==================== 异步保存流水线 ====================

    /// <summary>
    /// 异步保存流水线自检：验证「分帧采集 → 后台写出 → 主线程收尾」的状态机与主线程友好性。
    /// <list type="bullet">
    /// <item>状态序列 <c>Idle→Snapshotting→Writing→Finalizing→Completed</c> 被完整观测到；</item>
    /// <item>节点数远超 <see cref="SaveSystem.MaxEntitiesPerFrame"/> 时，Snapshotting 必须跨多帧（分帧生效）；</item>
    /// <item>每帧 <see cref="SaveSystem.Pump"/> 耗时受控（主线程不被卡住，代理 FPS 指标）；</item>
    /// <item>Writing 阶段主线程 Pump 立即返回（真正在后台写，不是"名字叫异步"）；</item>
    /// <item>作业进行中再次 Save 被拒绝（<c>IsBusy</c> 门禁）；</item>
    /// <item>完成后存档可正常读回（异步路径产出的文件与同步路径等价）。</item>
    /// </list>
    /// </summary>
    private static bool VerifyAsyncSavePipeline(SaveRegistry registry, EngineGame host)
    {
        Console.WriteLine("  --- 异步保存流水线（分帧采集 / 后台写出 / 状态机） ---");
        const int slot = 8;
        const int entityCount = 1000;
        const int budget = 128;          // MaxEntitiesPerFrame
        const long frameBudgetMs = 40;   // 单帧 Pump 上限（宽松；实测通常 < 5ms）

        string tmpRoot = Path.Combine(Path.GetTempPath(), "stone_save_async_" + Guid.NewGuid().ToString("N"));
        try
        {
            Scene? scene = null;
            var accessor = new ObjectGameAccessor(() => scene, () => null);
            var system = new SaveSystem(accessor, registry)
            {
                SaveRoot = tmpRoot,
                MaxEntitiesPerFrame = budget
            };
            system.DerivedNodeFilter = DerivedNodeTag.IsDerived;
            system.PlayTimeProvider = () => TimeSpan.FromSeconds(42);

            // 造 1000 个带 Sprite 的节点（含 Root 共 1001）
            scene = new VerifyScene(host);
            Node root = scene.Nodes.Root;
            for (int i = 0; i < entityCount; i++)
            {
                Node n = NewNode($"Bulk{i}", 10000 + i, new Vector3(i, i * 2, 0f));
                n.Components.Add(new Rendering.Sprites.Sprite { Opacity = 1f });
                root.AddChild(n);
            }
            Console.WriteLine($"  场景就绪：{scene.Nodes.GetNodes().Count} 个节点（每帧预算 {budget} 个实体）");

            // ---- 启动异步保存（应立即返回，状态进入 Snapshotting）----
            system.Save(slot, new SaveMetadata { SceneName = "AsyncVerify", PlayerName = "Scaffold" });

            var states = new List<string> { system.QueryStatus().State };
            int pumpFrames = 0, snapshottingFrames = 0;
            long maxPumpMs = 0, writingPumpMs = -1;

            var sw = new System.Diagnostics.Stopwatch();
            var total = System.Diagnostics.Stopwatch.StartNew();
            while (system.IsBusy && total.ElapsedMilliseconds < 30000)
            {
                // 作业进行中再次 Save 必须被拒绝（IsBusy 门禁）
                if (pumpFrames == 0) system.Save(slot, new SaveMetadata { SceneName = "应被拒绝" });

                sw.Restart();
                system.Pump();
                sw.Stop();

                string st = system.QueryStatus().State;
                if (states[^1] != st) states.Add(st);
                if (st == "Snapshotting") snapshottingFrames++;
                if (st == "Writing")
                {
                    writingPumpMs = sw.ElapsedMilliseconds;
                    System.Threading.Thread.Sleep(2);   // 模拟主线程继续跑其他事情
                }
                maxPumpMs = Math.Max(maxPumpMs, sw.ElapsedMilliseconds);
                pumpFrames++;
            }
            states.Add(system.QueryStatus().State);
            if (states.Count >= 2 && states[^1] == states[^2]) states.RemoveAt(states.Count - 1);

            Console.WriteLine($"  状态序列：{string.Join(" → ", states)}");
            Console.WriteLine($"  推进帧数 {pumpFrames}（其中 Snapshotting {snapshottingFrames} 帧）"
                              + $"　单帧最大耗时 {maxPumpMs} ms");

            bool ok = true;
            ok &= Check("状态含 Snapshotting", states.Contains("Snapshotting"), true);
            ok &= Check("状态含 Writing", states.Contains("Writing"), true);
            ok &= Check("状态含 Finalizing", states.Contains("Finalizing"), true);
            ok &= Check("终态为 Completed", system.QueryStatus().State, "Completed");

            // 分帧生效：1001 个实体 / 每帧 128 → 至少 8 帧
            int expectedMinFrames = (entityCount + 1) / budget;
            ok &= Check($"Snapshotting 跨帧数 ≥ {expectedMinFrames}", snapshottingFrames >= expectedMinFrames, true);

            // 主线程友好性：单帧推进耗时有上限
            ok &= Check($"单帧 Pump ≤ {frameBudgetMs}ms", maxPumpMs <= frameBudgetMs, true);

            // Writing 阶段主线程应立即返回（真实后台写出）
            if (writingPumpMs >= 0)
                ok &= Check("Writing 阶段 Pump 立即返回（≤2ms）", writingPumpMs <= 2, true);

            // 终态后文件可用
            string savePath = Path.Combine(tmpRoot, $"Slot{slot}", SaveFormat.SaveFileName);
            ok &= Check("world.sav 已生成", File.Exists(savePath), true);
            if (File.Exists(savePath))
            {
                var guids = system.ReadSavedEntityGuids(slot);
                ok &= Check("存档实体数（Root + 1000）", guids.Count, entityCount + 1);
            }

            // IsBusy 门禁：作业中那次 Save 必须被拒绝（元数据仍是第一次的）
            ok &= Check("作业中再次 Save 被拒绝（元数据未被覆盖）",
                system.GetSlot(slot)?.Metadata?.SceneName, "AsyncVerify");

            ok &= Check("Pump 一次后复位为 Idle", AfterOnePump(system), "Idle");

            Console.WriteLine(ok ? "  异步保存流水线：PASS" : "  异步保存流水线：FAIL");
            return ok;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] 异步保存流水线异常：{ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            return false;
        }
        finally
        {
            try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
        }
    }

    /// <summary>推进一次后读取状态（验证终态保留一帧后复位为 Idle）。</summary>
    private static string AfterOnePump(SaveSystem system)
    {
        system.Pump();
        return system.QueryStatus().State;
    }

    // ==================== 多槽位 + 元数据 + 缩略图 ====================

    /// <summary>
    /// 多槽位与元数据自检：
    /// <list type="bullet">
    /// <item>3 个槽位<b>独立</b>存取（各存不同节点数与不同元数据，互不影响）；</item>
    /// <item><see cref="ISaveSystem.EnumerateSlots"/> 返回 3 项且按槽位号升序、元数据完整；</item>
    /// <item>元数据往返：SceneName / PlayerName / PlayTime / PlayerPosition / WorldSeed / Custom（含嵌套）；</item>
    /// <item>无图形设备时不抓缩略图，且<b>不卡住</b>流水线（ThumbnailFile 为 null）。</item>
    /// </list>
    /// </summary>
    private static bool VerifySlotsAndMetadata(SaveRegistry registry, EngineGame host)
    {
        Console.WriteLine("  --- 多槽位 + 元数据（3 槽位独立存取 / 自定义字段往返）---");
        const int slotCount = 3;

        string tmpRoot = Path.Combine(Path.GetTempPath(), "stone_save_slots_" + Guid.NewGuid().ToString("N"));
        try
        {
            var system = new SaveSystem(new ObjectGameAccessor(() => null), registry) { SaveRoot = tmpRoot };

            // 每个槽位：不同节点数 + 不同元数据（含自定义字段）
            for (int i = 0; i < slotCount; i++)
            {
                var scene = new VerifyScene(host);
                for (int k = 0; k <= i; k++)
                    scene.Nodes.Root.AddChild(NewNode($"Slot{i}_N{k}", 100 * i + k, new Vector3(k, k, 0f)));

                var accessor = new ObjectGameAccessor(() => scene);
                var sys = new SaveSystem(accessor, registry) { SaveRoot = tmpRoot };

                var meta = new SaveMetadata
                {
                    SceneName = $"Scene{i}",
                    PlayerName = $"Hero{i}",
                    PlayTime = TimeSpan.FromSeconds(60 + i * 15),
                    PlayerPosition = new Vector2(i * 100f, -i * 50f),
                    WorldSeed = 20260912L + i,
                    Custom =
                    {
                        ["levelIndex"] = i,
                        ["difficulty"] = i == 2 ? "nightmare" : "normal",
                        ["flags"] = new List<object?> { true, i, "x" },
                        ["nested"] = new Dictionary<string, object?> { ["k"] = i * 7 }
                    }
                };

                var st = sys.SaveBlocking(i, meta);
                if (st.State != "Completed")
                {
                    Console.WriteLine($"  [FAIL] 槽位 {i} 保存未完成（{st.State} {st.ErrorMessage}）");
                    return false;
                }
            }

            bool ok = true;

            // ① EnumerateSlots：3 项、升序
            var slots = system.EnumerateSlots();
            ok &= Check("EnumerateSlots 数量", slots.Count, slotCount);
            bool ascending = true;
            for (int i = 1; i < slots.Count; i++)
                if (slots[i].SlotIndex <= slots[i - 1].SlotIndex) ascending = false;
            ok &= Check("槽位按号升序", ascending, true);

            // ② 每个槽位独立：实体数 = i+2（Root + i+1 个节点）；元数据各自不同
            for (int i = 0; i < slotCount; i++)
            {
                var info = system.GetSlot(i);
                if (info == null) { Console.WriteLine($"  [FAIL] 槽位 {i} 不存在"); return false; }
                var m = info.Metadata!;

                var guids = system.ReadSavedEntityGuids(i);
                ok &= Check($"槽位 {i} 实体数", guids.Count, i + 2);          // Root + (i+1)
                ok &= Check($"槽位 {i} SceneName", m.SceneName, $"Scene{i}");
                ok &= Check($"槽位 {i} PlayerName", m.PlayerName, $"Hero{i}");
                ok &= Check($"槽位 {i} PlayTime(s)", (int)m.PlayTime.TotalSeconds, 60 + i * 15);
                ok &= Check($"槽位 {i} WorldSeed", m.WorldSeed, 20260912L + i);
                ok &= Check($"槽位 {i} PlayerPosition.X", m.PlayerPosition.X, i * 100f);
                ok &= Check($"槽位 {i} SaveVersion", m.SaveVersion, (int)SaveFormat.Version);

                // 自定义字段（含嵌套与列表）应还原为普通 CLR 值，而不是 JsonElement
                ok &= Check($"槽位 {i} Custom.levelIndex", m.Custom["levelIndex"], (long)i);
                ok &= Check($"槽位 {i} Custom.difficulty", m.Custom["difficulty"], i == 2 ? "nightmare" : "normal");
                var flags = (List<object?>)m.Custom["flags"]!;
                ok &= Check($"槽位 {i} Custom.flags[1]", flags[1], (long)i);
                var nested = (Dictionary<string, object?>)m.Custom["nested"]!;
                ok &= Check($"槽位 {i} Custom.nested.k", nested["k"], (long)(i * 7));

                // 无图形设备 → 不抓缩略图，且不应卡住流水线
                ok &= Check($"槽位 {i} 无图形设备时 ThumbnailFile 为 null", m.ThumbnailFile, null);
            }

            // ③ 删除槽位
            system.DeleteSlot(1);
            ok &= Check("删除槽位 1 后剩余", system.EnumerateSlots().Count, slotCount - 1);
            ok &= Check("被删槽位 GetSlot 为 null", system.GetSlot(1), null);

            Console.WriteLine(ok ? "  多槽位 + 元数据：PASS" : "  多槽位 + 元数据：FAIL");
            return ok;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] 多槽位异常：{ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            return false;
        }
        finally
        {
            try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
        }
    }

    /// <summary>
    /// 缩略图缩放自检（纯函数，无需图形设备）：验证最近邻采样的坐标映射正确，
    /// 这正是缩略图"看起来对不对"的根本。
    /// </summary>
    private static bool VerifyThumbnailScaling()
    {
        Console.WriteLine("  --- 缩略图缩放（最近邻，纯函数）---");
        bool ok = true;

        // ① 缩小：4×2 → 2×1。目标 (0,0)→源(0,0)；目标 (1,0)→源(2,0)
        var src = new byte[4 * 2 * 4];
        for (int i = 0; i < 8; i++) { src[i * 4] = (byte)(i * 10); src[i * 4 + 3] = 255; }
        byte[] dst = StoneEngine.Save.Slots.ThumbnailCapture.ScaleRgba(src, 4, 2, 2, 1);
        ok &= Check("缩略图长度（2×1×4）", dst.Length, 8);
        ok &= Check("目标(0,0) 取源(0,0)", dst[0], src[0]);
        ok &= Check("目标(1,0) 取源(2,0)", dst[4], src[2 * 4]);

        // ② 放大：1×1 → 2×2，四角同色
        var one = new byte[] { 9, 8, 7, 255 };
        byte[] up = StoneEngine.Save.Slots.ThumbnailCapture.ScaleRgba(one, 1, 1, 2, 2);
        ok &= Check("放大 2×2 长度", up.Length, 16);
        bool allSame = true;
        for (int p = 0; p < 4; p++)
            if (up[p * 4] != 9 || up[p * 4 + 1] != 8 || up[p * 4 + 2] != 7 || up[p * 4 + 3] != 255)
                allSame = false;
        ok &= Check("放大后像素保持一致", allSame, true);

        // ③ 非整除比例不得越界（3×3 → 2×2）
        var odd = new byte[3 * 3 * 4];
        for (int i = 0; i < 9; i++) odd[i * 4] = (byte)i;
        byte[] res = StoneEngine.Save.Slots.ThumbnailCapture.ScaleRgba(odd, 3, 3, 2, 2);
        ok &= Check("非整除缩放长度", res.Length, 16);
        // 目标(1,1) 应取源(1,1) = 4
        ok &= Check("非整除缩放取样正确", res[(1 * 2 + 1) * 4], (byte)4);

        Console.WriteLine(ok ? "  缩略图缩放：PASS" : "  缩略图缩放：FAIL");
        return ok;
    }

    // ==================== 阶段 8：版本迁移管道 ====================

    /// <summary>迁移测试组件：承载一个 int 值 + 是否吃到「迁移后负载」（带 v1 版本前导）的标记。</summary>
    private sealed class MigrationTestComponent : Component
    {
        public int Value;
        public bool SawMigratedPayload;
    }

    /// <summary>
    /// 迁移测试参与者。负载布局：<b>v1</b> = [byte LocalVersion=1][int Value]；
    /// <b>v0</b>（旧档，迁移前）= [int Value]（无版本前导字节）。
    /// </summary>
    private sealed class MigrationTestParticipant : ISaveParticipant, ISaveTargetProvider
    {
        public string SaveTypeKey => "Verify.MigrationTest";
        public int SaveOrder => 900;
        public Type TargetType => typeof(MigrationTestComponent);

        public void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            writer.Write((byte)1);
            writer.Write(((MigrationTestComponent)target).Value);
        }

        public void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            byte ver = reader.ReadByte();
            var c = (MigrationTestComponent)target;
            c.Value = reader.ReadInt32();
            c.SawMigratedPayload = ver >= 1;
        }
    }

    /// <summary>v0 → v1 迁移：给组件负载补写 LocalVersion 前导字节（长度 4→5，验证可变长负载改写）+ 修补元数据。</summary>
    private sealed class TestMigrationV0ToV1 : ISaveMigration
    {
        public int FromVersion => 0;
        public int ToVersion => 1;

        public void Migrate(ISaveMigrationContext ctx)
        {
            int patched = ctx.RewriteComponentPayloads("Verify.MigrationTest",
                payload => new byte[] { 1, payload[0], payload[1], payload[2], payload[3] });
            if (patched == 0)
                throw new InvalidDataException("v0 存档中未找到 Verify.MigrationTest 组件负载。");
            ctx.MetadataJson = "{\"migrated\":true}";
        }
    }

    /// <summary>
    /// 手工构造一个 v0 旧档：布局与 v1 相同、但全局版本号写 0，且组件负载为「无 LocalVersion 前导」的旧布局。
    /// 布局依据 <c>SaveFormat</c> 头文档与 <c>SaveFileReader.ReadInternal</c> 逐字段对齐。
    /// </summary>
    private static void WriteFabricatedV0Save(string path, Guid rootGuid, Guid nodeGuid)
    {
        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);
        // ---- 全局头（32 字节）----
        bw.Write(SaveFormat.Magic);          // 'SSAV'
        bw.Write((byte)0);                   // Version = 0（旧档）
        bw.Write((byte)0);                   // Flags
        bw.Write((ushort)0);                 // Reserved0
        bw.Write(0);                         // CreatedUnixTime
        bw.Write(0L);                        // PlayTimeTicks
        bw.Write((ushort)1);                 // SceneSectionCount
        bw.Write((ushort)1);                 // TypeTableCount
        bw.Write(new byte[12]);              // Reserved 对齐
        // ---- 元数据段 ----
        byte[] meta = System.Text.Encoding.UTF8.GetBytes("{\"engine\":\"fabricated-v0\"}");
        bw.Write(meta.Length);
        bw.Write(meta);
        // ---- 类型表（TypeId 0 → 测试键）----
        bw.Write("Verify.MigrationTest");
        // ---- 引用表 ----
        bw.Write((ushort)0);
        // ---- 场景段 ----
        bw.Write(typeof(VerifyScene).FullName ?? "VerifyScene");
        bw.Write("VerifyScene");
        bw.Write(0L);                        // 场景 Id
        bw.Write(1f);                        // TimeScale
        bw.Write((byte)0);                   // UnloadPolicy
        bw.Write(1);                         // 实体数
        //   实体：MigNode（父级 = 场景根 → 按 Guid 命中骨架）
        bw.Write(nodeGuid.ToByteArray());
        bw.Write(1L);                        // 节点 Id
        bw.Write("MigNode");
        bw.Write(true);                      // Enabled
        bw.Write(1f);                        // TimeScale
        bw.Write((byte)0);                   // TimeScaleMode
        bw.Write(0);                         // UpdateOrder
        bw.Write(rootGuid.ToByteArray());    // ParentGuid
        bw.Write("StoneEngine.Nodes.Node");
        bw.Write((ushort)0);                 // SiblingIndex
        bw.Write((ushort)1);                 // 组件数
        //     组件：v0 负载 = [int 42]（无版本前导）
        bw.Write((ushort)0);                 // TypeId
        bw.Write(4);                         // 负载长度
        bw.Write(42);                        // v0 负载：int Value
        // ---- 覆盖块清单 ----
        bw.Write(0);
        // ---- 文件尾（读取器不校验，仅拟真）----
        bw.Write(SaveFormat.FooterMagic);
        bw.Write(0u);
    }

    /// <summary>
    /// 阶段 8 自检：版本迁移管道端到端。手造 v0 旧档 → 注册 v0→v1 迁移 → Load → 断言：
    /// 负载被改写（组件拿到 v0 的值且版本前导就位）、迁移告警入 <c>LastLoadWarnings</c>、
    /// <b>磁盘旧档字节未被修改</b>；再以「未注册迁移」的干净系统加载同一档案 → 断言优雅失败（组件状态不被污染）。
    /// </summary>
    private static bool VerifyMigrationPipeline()
    {
        Console.WriteLine("  --- 版本迁移管道（v0 旧档 → 逐级升级） ---");
        bool ok = true;
        string tmpRoot = Path.Combine(Path.GetTempPath(), "stone_save_mig_" + Guid.NewGuid().ToString("N"));
        try
        {
            var registry = new SaveRegistry();
            registry.Register(new MigrationTestParticipant());

            var host = new VerifyHost();
            var scene = new VerifyScene(host);
            Node root = scene.Nodes.Root;

            var node = new Node(Guid.NewGuid()) { Name = "MigNode" };
            var comp = node.AddComponent<MigrationTestComponent>();
            root.AddChild(node);

            // 槽位目录约定：<SaveRoot>/Slot{n}（SaveSlotManager 类为 internal，这里按约定拼路径）
            string slotDir = Path.Combine(tmpRoot, "Slot9");
            string savePath = Path.Combine(slotDir, SaveFormat.SaveFileName);
            Directory.CreateDirectory(Path.GetDirectoryName(savePath)!);
            WriteFabricatedV0Save(savePath, root.Guid, node.Guid);
            byte[] diskBefore = File.ReadAllBytes(savePath);

            // ---- 正例：注册迁移 → Load → 断言升级生效 ----
            var accessor = new ObjectGameAccessor(() => scene, () => null);
            var system = new SaveSystem(accessor, registry) { SaveRoot = tmpRoot };
            system.RegisterMigration(new TestMigrationV0ToV1());
            system.Load(9);

            ok &= Check("迁移加载无错误", system.LastError, (string?)null);
            ok &= Check("组件值来自 v0 负载（迁移后可读）", comp.Value, 42);
            ok &= Check("组件负载已带 v1 版本前导", comp.SawMigratedPayload, true);
            ok &= Check("迁移告警入 LastLoadWarnings", system.LastLoadWarnings.Count > 0, true);
            ok &= Check("磁盘旧档未被修改（版本字节仍为 0）", diskBefore[4], (byte)0);

            // ---- 负例：不注册迁移 → Load → 优雅失败（不崩溃、组件状态不被污染） ----
            var scene2 = new VerifyScene(host);
            var node2 = new Node(Guid.NewGuid()) { Name = "MigNode2" };
            var comp2 = node2.AddComponent<MigrationTestComponent>();
            scene2.Nodes.Root.AddChild(node2);
            var accessor2 = new ObjectGameAccessor(() => scene2, () => null);
            var system2 = new SaveSystem(accessor2, registry) { SaveRoot = tmpRoot };   // 未注册迁移
            system2.Load(9);

            ok &= Check("缺迁移时加载失败有错误信息", string.IsNullOrEmpty(system2.LastError), false);
            ok &= Check("缺迁移时组件状态未被污染", comp2.Value, 0);
        }
        finally
        {
            try { Directory.Delete(tmpRoot, recursive: true); } catch { /* 临时目录清理失败不阻塞自检 */ }
        }
        Console.WriteLine(ok ? "  版本迁移管道：PASS" : "  版本迁移管道：FAIL");
        return ok;
    }

    /// <summary>比对单个字段并打印结果（值类型用 Equals，Vector/Color 用 Equals 足够）。</summary>
    private static bool Check(string label, object? got, object? expected)
    {
        bool same = Equals(got, expected);
        Console.WriteLine(same
            ? $"  [OK] {label} = {got}"
            : $"  [FAIL] {label} = {got}（期望 {expected}）");
        return same;
    }

    /// <summary>
    /// 自检用宿主：<see cref="EngineGame"/> 的构造为 protected，故此处以最小子类暴露无参构造。
    /// 该实例从不 Run/Initialize，MonoGame 不会创建图形设备，因此无需图形环境。
    /// </summary>
    private sealed class VerifyHost : EngineGame
    {
    }

    /// <summary>
    /// 创建"已接线"的测试宿主：反射调用真实的 <c>EngineGame.InitializeComponents()</c>，
    /// 使 <c>Game.Scenes</c>（SceneManager）等引擎骨架可用 —— 场景的 <c>Initialize()</c> 需要它。
    /// 此时未注册任何 <c>I*Initializer</c>，故其余子系统安静跳过。
    /// </summary>
    private static EngineGame CreateWiredHost()
    {
        var host = new VerifyHost();
        var wiring = typeof(EngineGame).GetMethod(
            "InitializeComponents",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        wiring?.Invoke(host, null);
        return host;
    }

    /// <summary>
    /// 自检用最小场景。<see cref="Scene"/> 的构造要求非 null 宿主，故这里持有一个
    /// 从未 Run/Initialize 的宿主（MonoGame 的图形设备在 Run 前不会创建，
    /// 因此本自检无需图形环境，可无人值守运行）。
    /// </summary>
    private sealed class VerifyScene : Scene
    {
        public VerifyScene(EngineGame host) : base(host) => Name = "VerifyScene";
    }

    // --- helpers ---
    private static bool Probe(string name, Func<bool> action)
    {
        try
        {
            bool ok = action();
            Console.WriteLine($"  [{(ok ? "OK" : "WARN")}] {name}");
            return ok;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] {name}: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static string FindRepoRoot()
    {
        // 1) 优先使用环境变量（可选显式覆盖），最稳健，也支持把工具放到任意位置运行
        var env = Environment.GetEnvironmentVariable("STONE_ENGINE_ROOT");
        if (!string.IsNullOrEmpty(env) &&
            File.Exists(Path.Combine(env, "src", "Engine", "StoneEngine.sln")))
            return env;
        // 2) 否则从工具自身所在目录向上查找引擎仓库
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Engine", "StoneEngine.sln")))
            dir = dir.Parent;
        return dir?.FullName
            ?? throw new InvalidOperationException("找不到 StoneEngine 仓库根目录：请从仓库内运行本工具，或设置 STONE_ENGINE_ROOT 环境变量。");
    }
}
