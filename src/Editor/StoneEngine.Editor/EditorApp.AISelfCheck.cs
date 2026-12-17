using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StoneEngine.AI;
using StoneEngine.AI.Components;
using StoneEngine.AI.Navigation;
using StoneEngine.AI.Steering;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.AI;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.Play;
using StoneEngine.Editor.Scenes;
using StoneEngine.Nodes;
using StoneEngine.Runtime;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor;

/// <summary>
/// <b>AI 模块编辑器侧独立验收（T9）</b>：资源种类 / 清单 / Catalog / IResourceManager / 构建预检、
/// 3 个 AI 组件注册与 <c>[SceneProperty]</c> 元数据、SceneDocument 往返、<see cref="SceneAIBinder"/> 端到端绑定、
/// AI 工作台公开 API（A* 测试 / 追击预览 / 状态机预览 / 保存 / 新建 / 资产打开路由），
/// 以及真实 ImGui 帧冒烟（<see cref="EditorUi.SelfCheckSmokeAIWorkbench"/>）的收尾复核。
/// <para>
/// 由 <see cref="RunSelfCheck"/> 最外层 try 末尾调用一次。临时资产写入自检临时工程的 <c>Content/ai/</c> 与
/// <c>Scenes/ai_selfcheck.scene.json</c>（随后由 RunSelfCheck 的 finally 统一清理）。
/// 场景绑定在独立标签中验证，验证完恢复原活动标签，避免扰动主自检的帧驱动断言。
/// </para>
/// </summary>
public sealed partial class EditorApp
{
    /// <summary>AI 工作台真实帧冒烟收尾复核状态：0 = 等待，1 = 已通过，2 = 已失败（避免重复抛）。</summary>
    private int _aiSmokePostCheckState;

    /// <summary>强制续帧前的 InactiveRepaint 设置（冒烟结束后还原；仅自检期内生效）。</summary>
    private bool _aiSmokePrevForceRepaint;
    private double _aiSmokePrevInactiveInterval = 0.1;

    /// <summary>AI 模块独立自检（数据 / 绑定 / 工作台 / 真实帧冒烟）。失败抛出 <see cref="InvalidOperationException"/>。</summary>
    private void SelfCheckAI()
    {
        var failures = new List<string>();
        int passCount = 0;
        void Check(string name, bool ok, string detail = "")
        {
            if (ok)
            {
                passCount++;
                Console.WriteLine($"[SelfCheck] AI PASS：{name}" + (detail.Length > 0 ? $"（{detail}）" : string.Empty));
            }
            else
            {
                failures.Add(name + (detail.Length > 0 ? "：" + detail : string.Empty));
                Console.WriteLine($"[SelfCheck] AI FAIL：{name}" + (detail.Length > 0 ? $"（{detail}）" : string.Empty));
            }
        }

        SceneTab? previousTab = ActiveTab;
        SceneTab? aiTab = null;
        bool smokeScheduled = false;
        try
        {
            EditorProject project = Project ?? throw new InvalidOperationException("自检没有临时工程");
            IResourceManager rm = GetService<IResourceManager>() ?? throw new InvalidOperationException("IResourceManager 未注册");
            string aiDir = Path.Combine(project.ContentDir, "ai");
            string scenesDir = project.ScenesDir;
            Directory.CreateDirectory(aiDir);
            Directory.CreateDirectory(scenesDir);
            string arenaPath = Path.Combine(aiDir, "arena.ainav");
            string guardPath = Path.Combine(aiDir, "guard.aifsm");
            string zNavPath = Path.Combine(aiDir, "zprobe.ainav");
            string zFsmPath = Path.Combine(aiDir, "zprobe.aifsm");
            string scenePath = Path.Combine(scenesDir, "ai_selfcheck.scene.json");

            // ==================== 写入真实 .ainav / .aifsm ====================
            string[] arenaRows =
            {
                "####################",
                "#........#.........#",
                "#........#...##....#",
                "#........#.........#",
                "#...##...#.........#",
                "#...##...#.........#",
                "#........#.........#",
                "#........#.........#",
                "#..................#",
                "#..................#",
                "#..................#",
                "####################",
            };
            var arena = new NavGrid(20, 12, 32f, new Vector2(-320f, -192f));
            for (int y = 0; y < arenaRows.Length; y++)
                for (int x = 0; x < arenaRows[y].Length; x++)
                    if (arenaRows[y][x] == '#') arena.SetBlocked(x, y, true);
            NavGridAssetIO.SaveToFile(arenaPath, arena, "arena");

            var guard = new AIStateMachine("guard", "Patrol");
            guard.Parameters.Add(new AIParameterDefinition("targetVisible", AIParameterType.Bool, "false"));
            guard.Parameters.Add(new AIParameterDefinition("targetDistance", AIParameterType.Float, "0"));
            guard.States.Add(new AIStateDefinition("Patrol", "patrol"));
            guard.States.Add(new AIStateDefinition("Chase", "chase"));
            guard.States.Add(new AIStateDefinition("Attack", "attack"));
            var patrolToChase = new AIStateTransitionDefinition("Patrol", "Chase", AIConditionLogic.All, 0, 0f);
            patrolToChase.Conditions.Add(new AICondition("targetVisible", AIConditionOperator.Equals, "true"));
            guard.Transitions.Add(patrolToChase);
            var chaseToAttack = new AIStateTransitionDefinition("Chase", "Attack", AIConditionLogic.All, 10, 0f);
            chaseToAttack.Conditions.Add(new AICondition("targetDistance", AIConditionOperator.Less, "1.5"));
            guard.Transitions.Add(chaseToAttack);
            var chaseToPatrol = new AIStateTransitionDefinition("Chase", "Patrol", AIConditionLogic.All, 0, 0f);
            chaseToPatrol.Conditions.Add(new AICondition("targetVisible", AIConditionOperator.Equals, "false"));
            guard.Transitions.Add(chaseToPatrol);
            var attackToChase = new AIStateTransitionDefinition("Attack", "Chase", AIConditionLogic.All, 0, 0f);
            attackToChase.Conditions.Add(new AICondition("targetDistance", AIConditionOperator.Greater, "2.0"));
            guard.Transitions.Add(attackToChase);
            AIStateMachineAssetIO.SaveToFile(guardPath, guard, "guard");

            // 保存/新建探针资产（名字排在 arena/guard 之后，避免抢走工作台自动选中的首个资产）
            var zNav = new NavGrid(6, 4, 16f, Vector2.Zero);
            NavGridAssetIO.SaveToFile(zNavPath, zNav, "zprobe");
            var zFsm = new AIStateMachine("zprobe", "Idle");
            zFsm.Parameters.Add(new AIParameterDefinition("go", AIParameterType.Bool, "false"));
            zFsm.States.Add(new AIStateDefinition("Idle", "idle"));
            zFsm.States.Add(new AIStateDefinition("Run", "run"));
            var goRun = new AIStateTransitionDefinition("Idle", "Run", AIConditionLogic.All, 0, 0f);
            goRun.Conditions.Add(new AICondition("go", AIConditionOperator.Equals, "true"));
            zFsm.Transitions.Add(goRun);
            AIStateMachineAssetIO.SaveToFile(zFsmPath, zFsm, "zprobe");

            // ==================== A. 资源种类 / 注册表 ====================
            IReadOnlyList<string> consistency = AssetKindRegistry.ValidateConsistency();
            Check("01 资产种类注册表映射表/顺序表一致", consistency.Count == 0,
                consistency.Count == 0 ? "0 个问题" : string.Join("; ", consistency.Take(4)));

            bool extMapped = AssetKindRegistry.Classify(".ainav") == AssetCatalog.AssetKind.NavGrid
                && AssetKindRegistry.Classify(".aifsm") == AssetCatalog.AssetKind.AIStateMachine
                && AssetCatalog.ClassifyExtension(".ainav") == AssetCatalog.AssetKind.NavGrid
                && AssetCatalog.ClassifyExtension(".aifsm") == AssetCatalog.AssetKind.AIStateMachine;
            bool kindsTyped = AssetKindRegistry.RuntimeType(AssetCatalog.AssetKind.NavGrid) == typeof(byte[])
                && AssetKindRegistry.RuntimeType(AssetCatalog.AssetKind.AIStateMachine) == typeof(byte[])
                && AssetKindRegistry.ManifestType(AssetCatalog.AssetKind.NavGrid) == "byte[]"
                && AssetKindRegistry.ManifestType(AssetCatalog.AssetKind.AIStateMachine) == "byte[]"
                && AssetKindRegistry.SupportedExtensions.Contains(".ainav")
                && AssetKindRegistry.SupportedExtensions.Contains(".aifsm");
            Check("02 .ainav→NavGrid / .aifsm→AIStateMachine（运行时/清单=byte[]）", extMapped && kindsTyped,
                $"ext={extMapped} types={kindsTyped}");

            bool editorKinds = AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.NavGrid) == AssetCatalog.AssetKind.NavGrid
                && AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.AIStateMachine) == AssetCatalog.AssetKind.AIStateMachine
                && AssetEditorRegistry.IsEditable(AssetCatalog.AssetKind.NavGrid)
                && AssetEditorRegistry.IsEditable(AssetCatalog.AssetKind.AIStateMachine)
                && AssetEditorRegistry.ShouldShowEditButton(AssetCatalog.AssetKind.NavGrid)
                && AssetEditorRegistry.ShouldShowEditButton(AssetCatalog.AssetKind.AIStateMachine);
            Check("03 资产编辑器路由：可编辑 + 已注册（下拉「编辑」按钮可见）", editorKinds,
                $"NavGrid={AssetEditorRegistry.ShouldShowEditButton(AssetCatalog.AssetKind.NavGrid)} AIStateMachine={AssetEditorRegistry.ShouldShowEditButton(AssetCatalog.AssetKind.AIStateMachine)}");

            // ==================== B. 组件注册 / ModuleGroup / [SceneProperty] 元数据 ====================
            Type? chaseType = Registry.Resolve(typeof(ChaseAgentComponent).FullName!);
            Type? perceptionType = Registry.Resolve(typeof(AIPerceptionComponent).FullName!);
            Type? fsmType = Registry.Resolve(typeof(AIStateMachineComponent).FullName!);
            bool registered = ReferenceEquals(chaseType, typeof(ChaseAgentComponent))
                && ReferenceEquals(perceptionType, typeof(AIPerceptionComponent))
                && ReferenceEquals(fsmType, typeof(AIStateMachineComponent));
            Check("04 组件注册表解析 3 个 AI 组件", registered,
                $"ChaseAgent={(chaseType != null)} AIPerception={(perceptionType != null)} AIStateMachine={(fsmType != null)}");

            bool aiGroups = ModuleGroupNameOf(typeof(ChaseAgentComponent)) == "AI"
                && ModuleGroupNameOf(typeof(AIPerceptionComponent)) == "AI"
                && ModuleGroupNameOf(typeof(AIStateMachineComponent)) == "AI";
            int aiOrder = Array.IndexOf(ModuleGroupOrder, "AI");
            int triggerOrder = Array.IndexOf(ModuleGroupOrder, "触发器");
            int scriptOrder = Array.IndexOf(ModuleGroupOrder, "脚本");
            bool orderOk = aiOrder > triggerOrder && aiOrder < scriptOrder && triggerOrder >= 0 && scriptOrder >= 0;
            Check("05 组件分组 = AI，且顺序在「触发器」后、「脚本」前", aiGroups && orderOk,
                $"AI={aiOrder} 触发器={triggerOrder} 脚本={scriptOrder} 顺序表长度={ModuleGroupOrder.Length}");

            IReadOnlyList<ScenePropertyInfo> chaseProps = ScenePropertyReflection.GetProperties(typeof(ChaseAgentComponent));
            IReadOnlyList<ScenePropertyInfo> perceptionProps = ScenePropertyReflection.GetProperties(typeof(AIPerceptionComponent));
            IReadOnlyList<ScenePropertyInfo> fsmProps = ScenePropertyReflection.GetProperties(typeof(AIStateMachineComponent));
            ScenePropertyInfo? chaseNavProp = chaseProps.FirstOrDefault(p => p.Name == "NavGridAsset");
            ScenePropertyInfo? perceptionNavProp = perceptionProps.FirstOrDefault(p => p.Name == "NavGridAsset");
            ScenePropertyInfo? fsmAssetProp = fsmProps.FirstOrDefault(p => p.Name == "StateMachineAsset");
            bool metaOk = chaseNavProp is { AssetType: ScenePropertyAssetType.NavGrid }
                && perceptionNavProp is { AssetType: ScenePropertyAssetType.NavGrid }
                && fsmAssetProp is { AssetType: ScenePropertyAssetType.AIStateMachine }
                && chaseNavProp.Category == "AI 追击" && !string.IsNullOrEmpty(chaseNavProp.Label)
                && perceptionNavProp.Category == "AI 感知" && !string.IsNullOrEmpty(perceptionNavProp.Label)
                && fsmAssetProp.Category == "AI 状态机" && !string.IsNullOrEmpty(fsmAssetProp.Label);
            Check("06 [SceneProperty] 资产元数据：NavGridAsset/AIPerception→NavGrid，StateMachineAsset→AIStateMachine", metaOk,
                $"追击={(chaseNavProp?.AssetType.ToString() ?? "null")} 感知={(perceptionNavProp?.AssetType.ToString() ?? "null")} 状态机={(fsmAssetProp?.AssetType.ToString() ?? "null")}");

            bool propsRich = chaseProps.Count >= 11 && perceptionProps.Count >= 6 && fsmProps.Count >= 2
                && chaseProps.Where(p => p.Name is "NavGridAsset" or "TargetNodeName" or "TargetTag" or "MaxSpeed" or "Acceleration" or "StopDistance" or "DirectChaseRange" or "RepathInterval" or "RequireLineOfSightForDirect" or "UseDirectChase" or "MoveTransform").All(p => p.CanWriteEffective)
                && perceptionProps.Where(p => p.Name is "NavGridAsset" or "TargetNodeName" or "TargetTag" or "VisionRange" or "VisionAngleDegrees" or "HearingRange").All(p => p.CanWriteEffective)
                && fsmProps.Where(p => p.Name is "StateMachineAsset" or "AutoTick").All(p => p.CanWriteEffective);
            Check("07 AI 组件可编辑属性齐全（追击 11 / 感知 6 / 状态机 2，均可写）", propsRich,
                $"追击={chaseProps.Count} 感知={perceptionProps.Count} 状态机={fsmProps.Count}");

            // ==================== C. 场景文档（含 3 个 AI 组件）====================
            var doc = new SceneDocument { Name = "AISelfCheckScene" };
            EnsureMainCameraNode(doc);
            var playerData = new SceneNodeData { Name = "Player", Guid = Guid.NewGuid() };
            playerData.Components.Add(new SceneComponentData { Type = SceneComponentRegistry.DefaultKey(typeof(Transform)) });
            doc.Root.Children.Add(playerData);
            var enemyData = new SceneNodeData { Name = "Enemy", Guid = Guid.NewGuid() };
            enemyData.Components.Add(new SceneComponentData { Type = SceneComponentRegistry.DefaultKey(typeof(Transform)) });
            enemyData.Components.Add(new SceneComponentData
            {
                Type = SceneComponentRegistry.DefaultKey(typeof(ChaseAgentComponent)),
                Properties = new Dictionary<string, JsonElement?>
                {
                    ["NavGridAsset"] = SceneAssetSerializer.ValueToJson("ai/arena", typeof(string)),
                    ["TargetNodeName"] = SceneAssetSerializer.ValueToJson("Player", typeof(string)),
                    ["TargetTag"] = SceneAssetSerializer.ValueToJson(string.Empty, typeof(string)),
                    ["MaxSpeed"] = SceneAssetSerializer.ValueToJson(110f, typeof(float)),
                    ["StopDistance"] = SceneAssetSerializer.ValueToJson(12f, typeof(float)),
                },
            });
            enemyData.Components.Add(new SceneComponentData
            {
                Type = SceneComponentRegistry.DefaultKey(typeof(AIPerceptionComponent)),
                Properties = new Dictionary<string, JsonElement?>
                {
                    ["NavGridAsset"] = SceneAssetSerializer.ValueToJson("ai/arena", typeof(string)),
                    ["TargetNodeName"] = SceneAssetSerializer.ValueToJson("Player", typeof(string)),
                    ["TargetTag"] = SceneAssetSerializer.ValueToJson(string.Empty, typeof(string)),
                },
            });
            enemyData.Components.Add(new SceneComponentData
            {
                Type = SceneComponentRegistry.DefaultKey(typeof(AIStateMachineComponent)),
                Properties = new Dictionary<string, JsonElement?>
                {
                    ["StateMachineAsset"] = SceneAssetSerializer.ValueToJson("ai/guard", typeof(string)),
                    ["AutoTick"] = SceneAssetSerializer.ValueToJson(true, typeof(bool)),
                },
            });
            doc.Root.Children.Add(enemyData);
            var propData = new SceneNodeData { Name = "Prop", Guid = Guid.NewGuid() };
            propData.Components.Add(new SceneComponentData { Type = SceneComponentRegistry.DefaultKey(typeof(Transform)) });
            doc.Root.Children.Add(propData);
            SceneAssetSerializer.SaveToFile(doc, scenePath);

            // 资产落盘后刷新目录/清单/资源注册（真实编辑器路径）
            RefreshCatalog();

            // ==================== D. Catalog / assets.json / IResourceManager / 预检 ====================
            AssetCatalog.AssetEntry? arenaEntry = Catalog.Find("ai/arena");
            AssetCatalog.AssetEntry? guardEntry = Catalog.Find("ai/guard");
            bool catalogOk = arenaEntry is { Kind: AssetCatalog.AssetKind.NavGrid, Extension: ".ainav" }
                && guardEntry is { Kind: AssetCatalog.AssetKind.AIStateMachine, Extension: ".aifsm" }
                && Catalog.NavGrids.Any(a => a.Name == "ai/arena")
                && Catalog.AIStateMachines.Any(a => a.Name == "ai/guard")
                && Catalog.AssetsOf(AssetCatalog.AssetKind.NavGrid).Any(a => a.Name == "ai/arena")
                && Catalog.AssetsOf(AssetCatalog.AssetKind.AIStateMachine).Any(a => a.Name == "ai/guard")
                && string.Equals(arenaEntry!.Uri, arenaPath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(guardEntry!.Uri, guardPath, StringComparison.OrdinalIgnoreCase);
            Check("08 Catalog 收录 ai/arena（NavGrid）与 ai/guard（AIStateMachine）", catalogOk,
                $"NavGrids={Catalog.NavGrids.Count} AIStateMachines={Catalog.AIStateMachines.Count} arena={(arenaEntry != null)} guard={(guardEntry != null)}");

            string manifestPath = Path.Combine(project.ContentDir, "assets.json");
            string manifestText = File.Exists(manifestPath) ? File.ReadAllText(manifestPath) : string.Empty;
            bool manifestArena = manifestText.Contains("\"name\": \"ai/arena\"", StringComparison.Ordinal)
                && manifestText.Contains("\"type\": \"byte[]\"", StringComparison.Ordinal)
                && manifestText.Contains("\"uri\": \"ai/arena.ainav\"", StringComparison.Ordinal);
            bool manifestGuard = manifestText.Contains("\"name\": \"ai/guard\"", StringComparison.Ordinal)
                && manifestText.Contains("\"uri\": \"ai/guard.aifsm\"", StringComparison.Ordinal);
            Check("09 assets.json 清单登记 AI 资产（type=byte[] / 相对 uri）", File.Exists(manifestPath) && manifestArena && manifestGuard,
                $"exists={File.Exists(manifestPath)} arena={manifestArena} guard={manifestGuard}");

            byte[]? arenaBytes = rm.Load<byte[]>("ai/arena");
            byte[]? guardBytes = rm.Load<byte[]>("ai/guard");
            var rmWarnings = new List<string>();
            NavGrid? arenaFromRm = arenaBytes is { Length: > 0 } ? NavGridAssetIO.TryLoadFromBytes(arenaBytes, "ai/arena", rmWarnings) : null;
            AIStateMachine? guardFromRm = guardBytes is { Length: > 0 } ? AIStateMachineAssetIO.TryLoadFromBytes(guardBytes, "ai/guard", rmWarnings) : null;
            bool rmOk = arenaFromRm is { Width: 20, Height: 12, WalkableCount: 167, BlockedCount: 73 }
                && MathF.Abs(arenaFromRm.CellSize - 32f) < 0.001f
                && MathF.Abs(arenaFromRm.Origin.X + 320f) < 0.001f && MathF.Abs(arenaFromRm.Origin.Y + 192f) < 0.001f
                && guardFromRm is { States.Count: 3, Transitions.Count: 4, Parameters.Count: 2 }
                && guardFromRm.InitialState == "Patrol" && rmWarnings.Count == 0;
            Check("10 IResourceManager 读取 byte[] → AI IO 解析（arena 20x12/167 可走/73 阻挡；guard 3 状态/4 过渡/2 参数）", rmOk,
                $"arenaBytes={arenaBytes?.Length ?? 0} guardBytes={guardBytes?.Length ?? 0} warnings={rmWarnings.Count}");

            var preflightRequest = new PlayBuildRequest
            {
                ProjectName = project.Name,
                ContentDirectory = project.ContentDir,
                ScenesDirectory = project.ScenesDir,
                ScriptsDirectory = project.ScriptsDir,
                Manifest = new GameProjectManifest { EntryScene = "Scenes/ai_selfcheck.scene.json", ProjectName = project.Name },
                Registry = Registry,
            };
            BuildPreflightResult preflight = BuildPreflight.Run(preflightRequest);
            bool preflightRefs = preflight.References.Any(r => r.AssetName == "ai/arena" && r.AssetType == ScenePropertyAssetType.NavGrid)
                && preflight.References.Any(r => r.AssetName == "ai/guard" && r.AssetType == ScenePropertyAssetType.AIStateMachine);
            bool preflightMissing = preflight.Errors.Any(e => e.Contains("ai/arena", StringComparison.Ordinal) || e.Contains("ai/guard", StringComparison.Ordinal));
            Check("11 构建预检按 [SceneProperty] 扫到 AI 资产引用且不报缺失", preflightRefs && !preflightMissing,
                $"refs={preflight.References.Count} aiRefs=(arena={preflight.References.Any(r => r.AssetName == "ai/arena")}, guard={preflight.References.Any(r => r.AssetName == "ai/guard")}) errors={preflight.Errors.Count}");

            // ==================== E. 场景绑定端到端（SceneAIBinder）====================
            aiTab = OpenSceneTab(scenePath, focus: true);
            EditorScene? aiEdit = EditScene;
            bool tabOk = aiTab != null && aiEdit != null
                && ReferenceEquals(ActiveTab, aiTab)
                && aiEdit.Document.Name == "AISelfCheckScene"
                && string.Equals(Workspace?.Root.FilePath, Path.GetFullPath(scenePath), StringComparison.OrdinalIgnoreCase);
            Check("12 打开 AI 测试场景标签（EditScene/文档/路径就绪）", tabOk,
                $"tab={(aiTab != null)} edit={(aiEdit != null)} name={aiEdit?.Document.Name} path={Workspace?.Root.FilePath}");
            if (!tabOk) throw new InvalidOperationException("AI 测试场景未能打开（无法继续绑定断言）");

            List<Node> nodes = Scene.EnumerateAllNodesRecursive(aiEdit!).ToList();
            Node? playerNode = nodes.FirstOrDefault(n => n.Name == "Player");
            Node? enemyNode = nodes.FirstOrDefault(n => n.Name == "Enemy");
            Node? propNode = nodes.FirstOrDefault(n => n.Name == "Prop");
            Check("13 场景节点构建（Player / Enemy / Prop + 主相机）",
                playerNode != null && enemyNode != null && propNode != null && nodes.Any(n => n.Name == "MainCameraNode"),
                $"nodes={nodes.Count}");
            if (enemyNode == null || propNode == null) throw new InvalidOperationException("AI 场景缺少 Enemy/Prop 节点");

            ChaseAgentComponent? chase = enemyNode.GetComponent<ChaseAgentComponent>();
            AIPerceptionComponent? perception = enemyNode.GetComponent<AIPerceptionComponent>();
            AIStateMachineComponent? fsm = enemyNode.GetComponent<AIStateMachineComponent>();
            bool compsBuilt = chase != null && perception != null && fsm != null && enemyNode.Components.Count == 4;
            Check("14 Enemy 挂载 Transform + 3 个 AI 组件（4 个）", compsBuilt,
                $"components={enemyNode.Components.Count}");

            NavGrid? chaseGrid = chase?.Grid;
            bool chaseBind = chase != null && chaseGrid is { Width: 20, Height: 12, WalkableCount: 167, BlockedCount: 73 }
                && MathF.Abs(chaseGrid.CellSize - 32f) < 0.001f
                && MathF.Abs(chaseGrid.Origin.X + 320f) < 0.001f && MathF.Abs(chaseGrid.Origin.Y + 192f) < 0.001f
                && chase.NavGridAsset == "ai/arena" && chase.TargetNodeName == "Player" && chase.TargetTag == string.Empty
                && MathF.Abs(chase.MaxSpeed - 110f) < 0.001f && MathF.Abs(chase.StopDistance - 12f) < 0.001f;
            Check("15 ChaseAgentComponent：Grid 绑定 + 场景属性往返（NavGridAsset/TargetNodeName/MaxSpeed/StopDistance）", chaseBind,
                chase != null ? $"Grid={(chaseGrid != null ? $"{chaseGrid.Width}x{chaseGrid.Height}/{chaseGrid.BlockedCount} 阻挡" : "null")} MaxSpeed={chase.MaxSpeed} Target={chase.TargetNodeName}" : "组件缺失");

            NavGrid? perceptionGrid = perception?.Grid;
            bool perceptionBind = perception != null && perceptionGrid is { Width: 20, Height: 12, BlockedCount: 73 }
                && perception.NavGridAsset == "ai/arena" && perception.TargetNodeName == "Player"
                && MathF.Abs(perception.VisionRange - 240f) < 0.001f && MathF.Abs(perception.HearingRange - 120f) < 0.001f;
            Check("16 AIPerceptionComponent：Grid 绑定 + 场景属性（默认视野/听觉值）", perceptionBind,
                perception != null ? $"Grid={(perceptionGrid != null ? $"{perceptionGrid.Width}x{perceptionGrid.Height}" : "null")} Vision={perception.VisionRange} Hearing={perception.HearingRange}" : "组件缺失");

            AIStateMachineInstance? boundInstance = fsm?.Instance;
            bool fsmBind = fsm != null && boundInstance != null
                && fsm.CurrentState == "Patrol" && fsm.StateMachineAsset == "ai/guard"
                && fsm.StateMachine is { States.Count: 3, Transitions.Count: 4 }
                && fsm.StateMachine.InitialState == "Patrol"
                && fsm.Blackboard != null && !fsm.Blackboard.GetBool("targetVisible") && MathF.Abs(fsm.Blackboard.GetFloat("targetDistance")) < 1e-4f;
            Check("17 AIStateMachineComponent：资产装载 + 实例进入初始状态 Patrol + 黑板默认值", fsmBind,
                fsm != null ? $"Instance={(boundInstance != null)} state={fsm.CurrentState} asset={fsm.StateMachineAsset} states={fsm.StateMachine?.States.Count}" : "组件缺失");

            bool noBindWarnings = !aiEdit!.Warnings.Any(w => w.Contains("导航网格", StringComparison.Ordinal) || w.Contains("状态机资产", StringComparison.Ordinal) || w.Contains("追击组件", StringComparison.Ordinal) || w.Contains("感知组件", StringComparison.Ordinal));
            Check("18 场景装配无 AI 绑定告警", noBindWarnings,
                aiEdit.Warnings.Count == 0 ? "0 条装配告警" : $"告警={aiEdit.Warnings.Count}（AI 相关={aiEdit.Warnings.Count(w => w.Contains("导航网格", StringComparison.Ordinal) || w.Contains("状态机资产", StringComparison.Ordinal))}）");

            AISystem? aiSystem = AISystem.Instance;
            AISystem? aiService = GetService<AISystem>();
            bool systemOk = aiSystem != null && ReferenceEquals(aiSystem, aiService) && aiSystem.Pathfinding != null && aiSystem.Enabled;
            Check("19 AISystem.Instance 已创建且与服务定位同一实例（Pathfinding 可用）", systemOk,
                $"instance={(aiSystem != null)} service={(aiService != null)} same={ReferenceEquals(aiSystem, aiService)} updateOrder={aiSystem?.UpdateOrder}");

            // ==================== F. 组件增删 / 撤销 / 文档往返 ====================
            string chaseKey = SceneComponentRegistry.DefaultKey(typeof(ChaseAgentComponent));
            bool addOk = AddComponent(propNode!.Guid, chaseKey);
            SceneComponentData? propCompAfterAdd = FindDocNode(Document!, propNode.Guid)?.Components.FirstOrDefault(c => c.Type == chaseKey);
            bool addLive = FindLiveNode(propNode.Guid)?.GetComponent<ChaseAgentComponent>() != null;
            Check("20 AddComponent(Prop, ChaseAgentComponent)：文档与实况同步新增", addOk && propCompAfterAdd != null && addLive,
                $"returned={addOk} doc={(propCompAfterAdd != null)} live={addLive}");

            SetProperty(propNode.Guid, chaseKey, "NavGridAsset", "ai/arena");
            ReloadScene();
            Node? propLiveAfterSet = FindLiveNode(propNode.Guid);
            ChaseAgentComponent? propChase = propLiveAfterSet?.GetComponent<ChaseAgentComponent>();
            object? propNavValue = GetProperty(propNode.Guid, chaseKey, "NavGridAsset");
            bool setBindOk = propChase?.Grid is { Width: 20, Height: 12, BlockedCount: 73 }
                && propChase.NavGridAsset == "ai/arena" && Equals(propNavValue, "ai/arena");
            Check("21 设置 AI 组件属性 NavGridAsset → ReloadScene 后 SceneAIBinder 绑定 Grid", setBindOk,
                $"Grid={(propChase?.Grid != null ? $"{propChase.Grid.Width}x{propChase.Grid.Height}/{propChase.Grid.BlockedCount} 阻挡" : "null")} value={propNavValue}");

            string docJson = SceneAssetSerializer.Serialize(Document!);
            SceneDocument roundDoc = SceneAssetSerializer.Deserialize(docJson);
            SceneNodeData? roundProp = FindDocNode(roundDoc, propNode.Guid);
            SceneComponentData? roundComp = roundProp?.Components.FirstOrDefault(c => c.Type == chaseKey);
            string? roundNav = roundComp != null && roundComp.Properties.TryGetValue("NavGridAsset", out JsonElement? roundNavEl) ? roundNavEl?.GetString() : null;
            bool roundTrip = docJson.Contains(chaseKey, StringComparison.Ordinal)
                && docJson.Contains("\"NavGridAsset\"", StringComparison.Ordinal)
                && roundComp != null && roundNav == "ai/arena";
            Check("22 SceneDocument 序列化/反序列化往返保留 AI 组件与属性", roundTrip,
                $"json含组件={docJson.Contains(chaseKey, StringComparison.Ordinal)} 往返组件={(roundComp != null)} NavGridAsset={roundNav}");

            bool removeOk = RemoveComponent(propNode.Guid, chaseKey);
            bool docGone = FindDocNode(Document!, propNode.Guid)?.Components.All(c => c.Type != chaseKey) == true;
            bool liveGone = FindLiveNode(propNode.Guid)?.GetComponent<ChaseAgentComponent>() == null;
            bool canUndo = Commands.CanUndo;
            Commands.Undo();
            Node? propLiveAfterUndo = FindLiveNode(propNode.Guid);
            ChaseAgentComponent? propChaseUndo = propLiveAfterUndo?.GetComponent<ChaseAgentComponent>();
            bool docBack = FindDocNode(Document!, propNode.Guid)?.Components.Any(c => c.Type == chaseKey) == true;
            bool undoOk = removeOk && docGone && liveGone && canUndo && propChaseUndo != null && docBack
                && propChaseUndo.Grid is { Width: 20, Height: 12, BlockedCount: 73 };
            Check("23 RemoveComponent 移除（文档+实况）→ Undo 恢复并重新绑定 Grid", undoOk,
                $"remove={removeOk} docGone={docGone} liveGone={liveGone} undo={(propChaseUndo != null)} docBack={docBack} Grid={(propChaseUndo?.Grid != null)}");

            // ==================== G. AI 工作台公开 API ====================
            AIWorkbenchPanel? panel = AIWorkbench;
            Check("24 工作台面板实例可用", panel != null, panel == null ? "AIWorkbench 为 null" : "AIWorkbenchPanel");
            if (panel == null) throw new InvalidOperationException("AIWorkbench 为 null（EditorUi 未创建面板）");

            bool openRouteNav = AssetEditorRegistry.TryOpen(AssetCatalog.AssetKind.NavGrid, arenaPath, out string navRouteReason)
                && panel.IsOpen && panel.ActiveTab == 0
                && string.Equals(panel.NavGridUri, arenaPath, StringComparison.OrdinalIgnoreCase)
                && panel.CurrentNavGrid != null;
            Check("25 资产编辑器路由：打开 .ainav → 工作台导航页并加载", openRouteNav,
                $"tab={panel.ActiveTab} uri={panel.NavGridUri} reason={navRouteReason}");

            bool openRouteFsm = AssetEditorRegistry.TryOpen(AssetCatalog.AssetKind.AIStateMachine, guardPath, out string fsmRouteReason)
                && panel.IsOpen && panel.ActiveTab == 2
                && string.Equals(panel.StateMachineUri, guardPath, StringComparison.OrdinalIgnoreCase)
                && panel.CurrentStateMachine is { States.Count: 3 } && panel.StateMachinePreview != null;
            Check("26 资产编辑器路由：打开 .aifsm → 工作台状态机页并加载", openRouteFsm,
                $"tab={panel.ActiveTab} uri={panel.StateMachineUri} reason={fsmRouteReason}");

            panel.OpenNavGrid(arenaPath);
            NavGrid? wbGrid = panel.CurrentNavGrid;
            Vector2 navStart = new(-272f, -144f);
            Vector2 navGoal = new(272f, 144f);
            bool navLoaded = panel.ActiveTab == 0 && wbGrid is { Width: 20, Height: 12, WalkableCount: 167, BlockedCount: 73 }
                && wbGrid.AllowDiagonal && wbGrid.PreventCornerCutting
                && MathF.Abs(wbGrid.CellSize - 32f) < 0.001f
                && MathF.Abs(wbGrid.Origin.X + 320f) < 0.001f && MathF.Abs(wbGrid.Origin.Y + 192f) < 0.001f
                && panel.LastPath == null;
            Check("27 导航页：加载 arena.ainav（20x12 / 167 可走 / 73 阻挡 / 对角+禁切角 / 清空上次路径）", navLoaded,
                wbGrid != null ? $"Grid={wbGrid.Width}x{wbGrid.Height} walkable={wbGrid.WalkableCount} blocked={wbGrid.BlockedCount}" : "CurrentNavGrid=null");
            if (wbGrid == null) throw new InvalidOperationException("工作台未加载导航网格");

            bool pathOk = panel.RunPathTest();
            NavPath? wbPath = panel.LastPath;
            bool pathFound = pathOk && wbPath is { Success: true, Status: NavPathStatus.Found } && !wbPath.IsPartial;
            Check("28 RunPathTest：默认起终点求得 Found 路径（非 Partial）", pathFound,
                wbPath != null ? $"status={wbPath.Status} cost={wbPath.Cost:0.0} expanded={wbPath.ExpandedNodes} points={wbPath.Points.Count} cells={wbPath.Cells.Count}" : "LastPath=null");
            if (wbPath != null)
            {
                bool endpointsOk = wbPath.Points.Count >= 2 && wbPath.Cells.Count >= 2
                    && Vector2.Distance(wbPath.RequestedStart, navStart) < 0.01f
                    && Vector2.Distance(wbPath.RequestedGoal, navGoal) < 0.01f
                    && Vector2.Distance(wbPath.Points[0], navStart) < 0.01f
                    && Vector2.Distance(wbPath.Points[^1], navGoal) < 0.01f
                    && !wbPath.StartSnapped && !wbPath.GoalSnapped
                    && wbPath.ExpandedNodes > 0 && wbPath.GridVersion == wbGrid.Version && wbPath.Cost > 0f;
                Check("29 A* 结果：默认起终点=首/末可走格中心、端点保持、未吸附、展开节点>0、GridVersion 一致", endpointsOk,
                    $"start=({wbPath.RequestedStart.X:0.#},{wbPath.RequestedStart.Y:0.#}) goal=({wbPath.RequestedGoal.X:0.#},{wbPath.RequestedGoal.Y:0.#}) snapped=({wbPath.StartSnapped},{wbPath.GoalSnapped}) 展开={wbPath.ExpandedNodes} v={wbPath.GridVersion}");

                bool cellsWalkable = wbPath.Cells.All(c => wbGrid.IsWalkable(c.X, c.Y));
                bool segmentsLos = true;
                for (int i = 0; i + 1 < wbPath.Points.Count; i++)
                    if (!wbGrid.HasLineOfSight(wbPath.Points[i], wbPath.Points[i + 1])) { segmentsLos = false; break; }
                bool needsDetour = !wbGrid.HasLineOfSight(navStart, navGoal);
                bool costDetour = wbPath.Cost > Vector2.Distance(navStart, navGoal) + 1f;
                Check("30 路径合法性：所有格可走 + 逐段视线通 + 直线被墙挡需绕行且 cost>直线距离",
                    cellsWalkable && segmentsLos && needsDetour && costDetour,
                    $"cellsWalkable={cellsWalkable} segmentsLos={segmentsLos} 直线通={!needsDetour} cost={wbPath.Cost:0.0} 直线={Vector2.Distance(navStart, navGoal):0.0}");
                bool avoidsWall = !wbPath.Cells.Any(c => c.X == 9 && c.Y >= 1 && c.Y <= 7);
                Check("31 路径从墙右侧通道（第 8~10 行）绕行，不经过第 9 列墙体", avoidsWall,
                    $"cells={wbPath.Cells.Count} 首格=({wbPath.Cells[0].X},{wbPath.Cells[0].Y}) 末格=({wbPath.Cells[^1].X},{wbPath.Cells[^1].Y})");
            }

            // 关闭/重开面板（窗口 X 等关闭后再次打开应保留资产）
            panel.Close();
            bool closed = !panel.IsOpen;
            panel.OpenNavGrid(arenaPath);
            Check("32 工作台关闭/重开后重新加载资产", closed && panel.IsOpen && panel.CurrentNavGrid is { Width: 20, Height: 12 },
                $"closed={closed} open={panel.IsOpen} grid={(panel.CurrentNavGrid != null)}");

            // ---- 追击预览 ----
            panel.ResetChasePreview();
            ChaseAgent? chaseAgent = panel.ChasePreviewAgent;
            Vector2 chaseTarget = panel.ChasePreviewTarget;
            bool chaseInit = chaseAgent != null && Vector2.Distance(chaseAgent.Position, navStart) < 1f && Vector2.Distance(chaseTarget, navGoal) < 1f;
            Check("33 追击预览默认：agent=首可走格中心、target=末可走格中心", chaseInit,
                chaseAgent != null ? $"agent=({chaseAgent.Position.X:0.#},{chaseAgent.Position.Y:0.#}) target=({chaseTarget.X:0.#},{chaseTarget.Y:0.#})" : "ChasePreviewAgent=null");
            if (chaseAgent != null)
            {
                float chaseD0 = Vector2.Distance(chaseAgent.Position, chaseTarget);
                panel.StepChasePreview(0.5f);
                float chaseD1 = Vector2.Distance(chaseAgent.Position, chaseTarget);
                NavPath? chasePath = chaseAgent.CurrentPath;
                bool approach = chaseD1 < chaseD0 - 10f;
                bool realPath = chaseAgent.RepathCount >= 1 && chasePath is { Success: true } && chaseAgent.Mode is ChaseMode.PathFollowing or ChaseMode.Direct;
                Check("34 StepChasePreview：真实 ChaseAgent 逼近（距离减小）且走了 A* 寻路", approach && realPath,
                    $"d0={chaseD0:0.0} → d1={chaseD1:0.0} mode={chaseAgent.Mode} repath={chaseAgent.RepathCount} path={(chasePath != null ? chasePath.Status.ToString() : "null")}");

                bool stayedWalkable = true;
                int walked = 0;
                for (int i = 0; i < 180; i++)
                {
                    panel.StepChasePreview(1f / 60f);
                    walked++;
                    if (!wbGrid.IsWalkableWorld(chaseAgent.Position)) { stayedWalkable = false; break; }
                }
                Check("35 追击过程采样：agent 始终位于可走区域（不穿墙/不切阻挡角）", stayedWalkable,
                    $"采样 {walked} 步，位置=({chaseAgent.Position.X:0.#},{chaseAgent.Position.Y:0.#}) mode={chaseAgent.Mode}");

                panel.StepChasePreview(12f);
                float chaseD2 = Vector2.Distance(chaseAgent.Position, chaseTarget);
                bool arrived = chaseD2 <= 10f && chaseAgent.Mode == ChaseMode.Arrived && chaseAgent.Velocity.Length() < 1f
                    && wbGrid.IsWalkableWorld(chaseAgent.Position);
                Check("36 追击到点停止：Arrived、距离≤10、速度清零、停在可走区域", arrived,
                    $"d2={chaseD2:0.0} mode={chaseAgent.Mode} speed={chaseAgent.Velocity.Length():0.00} pos=({chaseAgent.Position.X:0.#},{chaseAgent.Position.Y:0.#})");
            }

            // ---- 状态机预览 ----
            panel.OpenStateMachine(guardPath);
            AIStateMachineInstance? fsmInst = panel.StateMachinePreview;
            bool fsmLoaded = panel.ActiveTab == 2 && panel.CurrentStateMachine is { States.Count: 3, Transitions.Count: 4 }
                && fsmInst != null && fsmInst.CurrentState == "Patrol"
                && !fsmInst.Blackboard.GetBool("targetVisible") && MathF.Abs(fsmInst.Blackboard.GetFloat("targetDistance")) < 1e-4f
                && fsmInst.Machine.Validate().Count == 0;
            Check("37 状态机页：加载 guard.aifsm（3 状态/4 过渡/2 参数，初始 Patrol，黑板默认，校验通过）", fsmLoaded,
                fsmInst != null ? $"state={fsmInst.CurrentState} states={fsmInst.Machine.States.Count} transitions={fsmInst.Machine.Transitions.Count} validate={fsmInst.Machine.Validate().Count}" : "StateMachinePreview=null");

            if (fsmInst != null)
            {
                panel.StepStateMachinePreview(0.1f);
                Check("38 StepStateMachinePreview 空转：保持 Patrol、计时推进",
                    fsmInst.CurrentState == "Patrol" && fsmInst.TransitionCount == 0 && fsmInst.TotalTime >= 0.09f,
                    $"state={fsmInst.CurrentState} count={fsmInst.TransitionCount} total={fsmInst.TotalTime:0.000}s");

                fsmInst.SetParameter("targetVisible", true);
                panel.StepStateMachinePreview(1f / 60f);
                Check("39 状态迁移 Patrol→Chase（targetVisible=true；单 Tick 只触发一次，即便 Chase→Attack 条件也已满足）",
                    fsmInst.CurrentState == "Chase" && fsmInst.PreviousState == "Patrol" && fsmInst.TransitionCount == 1,
                    $"state={fsmInst.CurrentState} prev={fsmInst.PreviousState} count={fsmInst.TransitionCount}");

                panel.StepStateMachinePreview(1f / 60f);
                Check("40 状态迁移 Chase→Attack（targetDistance 默认 0 < 1.5，优先级 10 先判；下一 Tick 触发）",
                    fsmInst.CurrentState == "Attack" && fsmInst.PreviousState == "Chase" && fsmInst.TransitionCount == 2,
                    $"state={fsmInst.CurrentState} count={fsmInst.TransitionCount}");

                fsmInst.SetParameter("targetDistance", 3.0f);
                panel.StepStateMachinePreview(0.1f);
                Check("41 状态迁移 Attack→Chase（targetDistance=3.0 > 2.0）",
                    fsmInst.CurrentState == "Chase" && fsmInst.TransitionCount == 3,
                    $"state={fsmInst.CurrentState} count={fsmInst.TransitionCount}");

                fsmInst.SetParameter("targetVisible", false);
                panel.StepStateMachinePreview(0.1f);
                Check("42 状态迁移 Chase→Patrol（targetVisible=false）",
                    fsmInst.CurrentState == "Patrol" && fsmInst.TransitionCount == 4,
                    $"state={fsmInst.CurrentState} count={fsmInst.TransitionCount}");

                panel.ResetStateMachinePreview();
                AIStateMachineInstance? resetInst = panel.StateMachinePreview;
                bool resetOk = resetInst != null && !ReferenceEquals(resetInst, fsmInst)
                    && resetInst.CurrentState == "Patrol" && resetInst.TransitionCount == 0
                    && resetInst.TotalTime < 0.0001f
                    && !resetInst.Blackboard.GetBool("targetVisible") && MathF.Abs(resetInst.Blackboard.GetFloat("targetDistance")) < 1e-4f;
                Check("43 ResetStateMachinePreview：重建实例、回初始状态、黑板回默认、计数清零", resetOk,
                    resetInst != null ? $"state={resetInst.CurrentState} count={resetInst.TransitionCount} total={resetInst.TotalTime:0.000}s" : "null");

                if (resetInst != null)
                {
                    // 每 Tick 至多一次过渡：同一帧同时满足 Patrol→Chase 与 Chase→Attack 条件时，第一帧只到 Chase
                    resetInst.SetParameter("targetVisible", true);
                    resetInst.SetParameter("targetDistance", 1.0f);
                    panel.StepStateMachinePreview(1f / 60f);
                    bool firstTick = resetInst.CurrentState == "Chase" && resetInst.TransitionCount == 1;
                    panel.StepStateMachinePreview(1f / 60f);
                    bool secondTick = resetInst.CurrentState == "Attack" && resetInst.TransitionCount == 2;
                    Check("44 每 Tick 至多触发一次过渡（Patrol→Chase、下一 Tick 才 Chase→Attack）", firstTick && secondTick,
                        $"tick1=Chase?{firstTick} tick2=Attack?{secondTick} state={resetInst.CurrentState} count={resetInst.TransitionCount}");
                }
            }

            // ---- 保存：探针资产写盘后回读（导航页 / 状态机页的 SaveActiveAsset）----
            panel.OpenNavGrid(zNavPath);
            NavGrid? zNavLoaded = panel.CurrentNavGrid;
            bool zNavSave = false;
            bool zNavReload = false;
            if (zNavLoaded != null)
            {
                zNavLoaded.SetBlocked(2, 2, true);
                zNavSave = panel.SaveActiveAsset();
                NavGrid zNavBack = NavGridAssetIO.LoadFromFile(zNavPath);
                zNavReload = zNavBack is { Width: 6, Height: 4, BlockedCount: 1 } && !zNavBack.IsWalkable(2, 2);
            }
            Check("45 导航页 SaveActiveAsset：改动写回 .ainav（重新读取见阻挡格 (2,2)）", zNavSave && zNavReload,
                $"save={zNavSave} reload={zNavReload}");

            panel.OpenStateMachine(zFsmPath);
            AIStateMachine? zFsmLoaded = panel.CurrentStateMachine;
            bool zFsmSave = false;
            bool zFsmReload = false;
            if (zFsmLoaded != null)
            {
                zFsmLoaded.States.Add(new AIStateDefinition("Done", "done"));
                zFsmSave = panel.SaveActiveAsset();
                AIStateMachine zFsmBack = AIStateMachineAssetIO.LoadFromFile(zFsmPath);
                zFsmReload = zFsmBack.States.Count == 3 && zFsmBack.States.Any(s => s.Name == "Done");
            }
            Check("46 状态机页 SaveActiveAsset：新增状态写回 .aifsm（重新读取 3 状态含 Done）", zFsmSave && zFsmReload,
                $"save={zFsmSave} reload={zFsmReload}");

            // ---- 新建资产（工作台「新建」按钮的公开 API）----
            panel.NewNavGridAsset();
            string newNavPath = Path.Combine(aiDir, "NavGrid1.ainav");
            bool newNavOk = File.Exists(newNavPath) && panel.CurrentNavGrid is { Width: 20, Height: 12, WalkableCount: 240, BlockedCount: 0 }
                && string.Equals(panel.NavGridUri, newNavPath, StringComparison.OrdinalIgnoreCase)
                && Catalog.Find("ai/NavGrid1") != null;
            Check("47 NewNavGridAsset：Content/ai/NavGrid1.ainav 写盘、收录 Catalog 并打开（20x12 全可走）", newNavOk,
                $"exists={File.Exists(newNavPath)} uri={panel.NavGridUri} grid={(panel.CurrentNavGrid != null)}");
            try { if (File.Exists(newNavPath)) File.Delete(newNavPath); } catch { }
            RefreshCatalog();

            panel.NewStateMachineAsset();
            string newFsmPath = Path.Combine(aiDir, "StateMachine1.aifsm");
            bool newFsmOk = File.Exists(newFsmPath) && panel.CurrentStateMachine is { States.Count: 2 }
                && string.Equals(panel.StateMachineUri, newFsmPath, StringComparison.OrdinalIgnoreCase)
                && Catalog.Find("ai/StateMachine1") != null;
            Check("48 NewStateMachineAsset：Content/ai/StateMachine1.aifsm 写盘、收录 Catalog 并打开（Idle/Chase 示例）", newFsmOk,
                $"exists={File.Exists(newFsmPath)} uri={panel.StateMachineUri} states={panel.CurrentStateMachine?.States.Count}");
            try { if (File.Exists(newFsmPath)) File.Delete(newFsmPath); } catch { }
            RefreshCatalog();

            // 回到规范资产（供真实帧冒烟使用；此时文件仍存在，随后 RunSelfCheck 的 finally 才删 root）
            panel.OpenNavGrid(arenaPath);
            panel.OpenStateMachine(guardPath);
            Check("49 冒烟前工作台回到 arena.ainav + guard.aifsm",
                panel.CurrentNavGrid is { Width: 20, Height: 12 } && panel.CurrentStateMachine is { States.Count: 3 }
                && panel.StateMachinePreview is { CurrentState: "Patrol" },
                $"nav={panel.CurrentNavGrid?.Width}x{panel.CurrentNavGrid?.Height} fsmStates={panel.CurrentStateMachine?.States.Count} preview={panel.StateMachinePreview?.CurrentState}");

            // 菜单/关闭状态：打开工作台期间 ShowAIWorkbench 为真
            Check("50 工作台打开时 Flags.ShowAIWorkbench=true", Flags.ShowAIWorkbench && panel.IsOpen,
                $"flag={Flags.ShowAIWorkbench} open={panel.IsOpen}");

            // ==================== H. 真实 ImGui 帧冒烟（异步：由 Ticking 收尾复核）====================
            if (failures.Count == 0)
            {
                // ★ 冒烟需要 6 个真实 Draw 帧；窗口失焦时 MonoGame 会跳过 Draw（只按 InactiveRepaint ≈0.1s 续帧，
                //   而 Ticking 失焦时跑得很快，90 个 Ticking 内可能只有 3 个 Draw 帧，6 帧冒烟永远完不成）。
                //   自检期间临时强制每帧续帧，冒烟结束后在收尾复核里还原，保证 --selfcheck 与窗口焦点无关、结果确定。
                _aiSmokePrevForceRepaint = ForceInactiveRepaintForTest;
                _aiSmokePrevInactiveInterval = InactiveRepaintInterval;
                ForceInactiveRepaintForTest = true;
                InactiveRepaintInterval = 0;
                bool scheduled = SelfCheckSmokeAIWorkbench(6);
                smokeScheduled = scheduled;
                if (!scheduled)
                {
                    ForceInactiveRepaintForTest = _aiSmokePrevForceRepaint;
                    InactiveRepaintInterval = _aiSmokePrevInactiveInterval;
                }
                Check("51 SelfCheckSmokeAIWorkbench 排程（6 帧真实 ImGui 帧，覆盖三页签）",
                    scheduled && _ui != null && _ui.AIWorkbench is { IsOpen: true },
                    $"scheduled={scheduled} open={_ui?.AIWorkbench?.IsOpen}");
                if (scheduled) RegisterAISmokePostCheck();
            }
        }
        catch (Exception ex)
        {
            failures.Add("异常：" + ex.GetType().Name + " " + ex.Message);
            Console.WriteLine("[SelfCheck] AI FAIL：自检异常：" + ex);
        }
        finally
        {
            if (!smokeScheduled)
            {
                try { _ui?.AIWorkbench?.Close(); } catch { }
                if (failures.Count > 0) Flags.ShowAIWorkbench = false;
            }
            // 先切回原标签，再关掉 AI 测试标签：避免关闭活动标签触发占位空场景重建
            if (previousTab != null && _tabs.Contains(previousTab) && !ReferenceEquals(ActiveTab, previousTab))
            {
                try { ActivateTab(previousTab); } catch { }
            }
            if (aiTab != null && _tabs.Contains(aiTab))
            {
                try { CloseTab(aiTab, guard: false); } catch { }
            }
        }

        if (failures.Count > 0)
        {
            throw new InvalidOperationException("[SelfCheck] AI 自检失败（" + failures.Count + " 项）：\n  - " + string.Join("\n  - ", failures));
        }
        Console.WriteLine($"[SelfCheck] AI_ALL_PASS（{passCount} 项数据/绑定/工作台断言全部 PASS；真实帧冒烟由 EditorUi 收尾、Ticking 复核）");
    }

    /// <summary>
    /// 注册 AI 工作台真实帧冒烟的收尾复核：<see cref="EditorUi.SelfCheckSmokeAIWorkbench"/> 在真实 UI 帧中逐帧轮换三页签并自行断言；
    /// 这里在其完成后复核错误通道为空、三页签绘制位掩码、资产保持情况与自检收尾动作，并打印最终 PASS 行。
    /// </summary>
    private void RegisterAISmokePostCheck()
    {
        _aiSmokePostCheckState = 0;
        Ticking += (object _, GameLifecycleEventArgs _) =>
        {
            if (_aiSmokePostCheckState == 2 || _ui == null) return;
            string? smokeError = _ui.SelfCheckAIWorkbenchError;
            if (smokeError != null)
            {
                _aiSmokePostCheckState = 2;
                RestoreAIWorkbenchRepaintForcing();
                throw new InvalidOperationException(smokeError);
            }
            if (_aiSmokePostCheckState != 0) return;
            AIWorkbenchPanel? panel = _ui.AIWorkbench;
            if (panel == null)
            {
                if (_frameCount < 10) return;
                _aiSmokePostCheckState = 2;
                throw new InvalidOperationException("[SelfCheck] AI 冒烟收尾失败：AIWorkbench 面板实例缺失");
            }
            // 窗口失焦时 MonoGame 会跳帧绘制（InactiveRepaint ≈10fps），不能按 Ticking 帧数判断冒烟完成；
            // 以「真实 Draw 帧数 ≥ 6 + 三页签掩码齐 + 面板已按自检收尾」为完成判据，未完成就等到 SmokeFrames 末尾（第 88 帧）。
            int mask = panel.TabsDrawnMask;
            int drawFrames = panel.DrawFrameCount;
            bool smokeDone = mask == 0x7 && drawFrames >= 6 && (IsPanelShot || !panel.IsOpen);
            if (!smokeDone)
            {
                if (_frameCount < 88) return;
                _aiSmokePostCheckState = 2;
                RestoreAIWorkbenchRepaintForcing();
                throw new InvalidOperationException(
                    $"[SelfCheck] AI 工作台冒烟未在 88 帧内完成：真实绘制帧={drawFrames}（需 ≥6）、页签掩码=0x{mask:X}（需 0x7）、" +
                    $"open={panel.IsOpen}；失焦窗口 InactiveRepaint 帧率过低时不足 6 个 Draw 帧（请让编辑器窗口保持前台后重跑）；{panel.DiagnosticsSummary}");
            }
            bool navDrawn = panel.NavCanvasDrawn;
            bool chaseDrawn = panel.ChaseCanvasDrawn;
            bool fsmDrawn = panel.FsmEditorDrawn;
            bool assetsKept = panel.CurrentNavGrid is { Width: 20, Height: 12 } && panel.CurrentStateMachine is { States.Count: 3 };
            bool closedCleanly = IsPanelShot || (!panel.IsOpen && !Flags.ShowAIWorkbench);
            if (!navDrawn || !chaseDrawn || !fsmDrawn || !assetsKept || !closedCleanly)
            {
                _aiSmokePostCheckState = 2;
                RestoreAIWorkbenchRepaintForcing();
                throw new InvalidOperationException(
                    $"[SelfCheck] AI 冒烟收尾失败：mask=0x{mask:X} 绘制帧={drawFrames} nav={navDrawn} chase={chaseDrawn} fsm={fsmDrawn} " +
                    $"assetsKept={assetsKept} closed={closedCleanly}；{panel.DiagnosticsSummary}");
            }
            _aiSmokePostCheckState = 1;
            RestoreAIWorkbenchRepaintForcing();
            Console.WriteLine($"[SelfCheck] AI 冒烟收尾 PASS：真实 Draw 帧={drawFrames}、三页签全部绘制（mask=0x{mask:X}）+ 资产保持 + 自检收尾关闭；{panel.DiagnosticsSummary}");
        };
    }

    /// <summary>还原 AI 冒烟期间临时打开的强制续帧（见 <see cref="SelfCheckAI"/> 的冒烟排程注释）。</summary>
    private void RestoreAIWorkbenchRepaintForcing()
    {
        ForceInactiveRepaintForTest = _aiSmokePrevForceRepaint;
        InactiveRepaintInterval = _aiSmokePrevInactiveInterval;
    }
}
