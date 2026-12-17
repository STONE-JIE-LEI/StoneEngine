using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Microsoft.Xna.Framework;
using StoneEngine.AI;
using StoneEngine.AI.Components;
using StoneEngine.AI.Navigation;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.SceneViewport;
using StoneEngine.Editor.Scenes;
using StoneEngine.Editor.UI;
using StoneEngine.Editor.UI.Graph;
using StoneEngine.ImGui;
using StoneEngine.Nodes;
using StoneEngine.SceneAssets;
using StoneEngine.Script;

namespace StoneEngine.Editor;

/// <summary>
/// <b>第二轮增强独立验收（T15）</b>：界面缩放运行时切换、脚本模板（protected override + 自定义模板）、
/// AI 状态机图（布局 + Sync 往返 + 真实帧）、F6 运行时 AI 叠加、以及既有回归；
/// 另含 T16 新建项目向导/已有工程模块设置窗口的真实帧自检（R2-63..R2-74，见 <see cref="Round2WizardPhase"/>）。
/// <para>
/// 结构：同步断言（模板/布局/图纯函数等）在 <see cref="SelfCheckRound2"/>（由 RunSelfCheck 在 7649 提前 return 之前调用，
/// 位于 <see cref="SelfCheckAI"/> 之后）；异步真实帧阶段（UI 缩放 OnFrame 内切换、弹窗/图窗口真实绘制、F6 运行时叠加）由
/// 注册的 Ticking 状态机在 <c>SelfCheckRuntimeExit()</c> 之后、<c>--selfcheck --smoke=90</c> 的 90 帧内完成。
/// 任何失败抛 <see cref="InvalidOperationException"/>。</para>
/// </summary>
public sealed partial class EditorApp
{
    private readonly List<string> _round2Failures = new();
    private int _round2Pass;
    private int _round2Phase = -1;
    private int _round2PhaseAtFrame;
    private int _round2Step;
    private string _round2Root = string.Empty;
    private string _round2SavedScriptDir = string.Empty;
    private bool _round2SavedAutoReload = true;
    private bool _round2SavedForceRepaint;
    private double _round2SavedInactiveInterval = 0.1;
    private int _round2ReloadAttempts;
    private DateTime _round2WaitStart;
    private string[] _round2ExpectedBehaviourTypes = Array.Empty<string>();
    private string[] _round2ExpectedGlobalTypes = Array.Empty<string>();
    private EditorProject? _round2SavedProject;
    private string _round2GraphPath = string.Empty;
    private float _round2UiBaseScale = 1f;
    private float _round2UiTargetScale = 1.25f;
    private int _round2UiBaseGen;
    private int _round2UiFrameAction;
    private bool _round2UiHandlerInstalled;
    private bool _round2UiSetInFrame;
    private bool _round2UiRapidSetInFrame;
        private int _round2GraphLogSeq;
        private int _round2GraphFramesBeforeTabSwitch;
        private int _round2GraphNavFrames = -1;
    private EditorProject? _round2RuntimeProject;
    private string _round2RuntimeScenePath = string.Empty;
    private SceneTab? _round2RuntimeTab;
    private SceneTab? _round2BeforeTab;
    private Guid? _round2SavedSelectedGuid;
    private bool _round2SavedShowAIDebug;
    private Guid _round2RuntimeEnemyGuid;
    private Guid _round2RuntimePlayerGuid;
    private int _round2FramesBeforeOff;
    private int _round2DialogNewBefore;
    private int _round2DialogTplBefore;
    // 新建项目向导 / 已有工程模块设置真实帧自检（R2-63..R2-74）
    private int _round2WizardDrawnBefore;
    private int _round2WizardStep1Before;
    private int _round2WizardStep2Before;
    private int _round2WizardClosedDrawn;
    private int _round2ModulesBefore;
    private int _round2ModulesAfterModifyDrawn;
    private int _round2ModulesClosedDrawn;
    private string _round2WizardRoot = string.Empty;
    private EditorProject? _round2WizardSavedProject;
    private string _round2ModulesProjectFile = string.Empty;
    private string _round2ModulesScriptFile = string.Empty;
    private List<string>? _round2ModulesRawBefore;
    private List<string> _round2ModulesEffectiveBefore = new();
    private string? _round2ModulesProjectTextBefore;
    private string? _round2ModulesScriptTextBefore;

    /// <summary>第二轮断言记录：PASS 打印 + 计数；FAIL 收集并在收尾统一抛出。</summary>
    private void Round2Check(string name, bool ok, string detail = "")
    {
        if (ok)
        {
            _round2Pass++;
            Console.WriteLine($"[SelfCheck] R2 PASS：{name}" + (detail.Length > 0 ? $"（{detail}）" : string.Empty));
        }
        else
        {
            _round2Failures.Add(name + (detail.Length > 0 ? "：" + detail : string.Empty));
            Console.WriteLine($"[SelfCheck] R2 FAIL：{name}" + (detail.Length > 0 ? $"（{detail}）" : string.Empty));
        }
    }

    /// <summary>第二轮同步自检 + 注册异步真实帧阶段（由 <see cref="RunSelfCheck"/> 调用一次）。</summary>
    private void SelfCheckRound2()
    {
        _round2Failures.Clear();
        _round2Pass = 0;
        _round2Phase = -1;
        EditorProject? originalProject = Project;
        _round2SavedProject = originalProject;
        _round2SavedScriptDir = ScriptOptions.Instance.ScriptDirectory;
        _round2SavedAutoReload = ScriptOptions.Instance.AutoReload;
        _round2Root = CreateSelfCheckRoot("selfcheck-round2");
        bool keepScriptDirForAsync = false;
        try
        {
            Directory.CreateDirectory(_round2Root);
            CheckRound2Layout();
            CheckRound2ScriptTemplates(originalProject, out keepScriptDirForAsync);
            CheckRound2Graph();
        }
        catch (Exception ex)
        {
            _round2Failures.Add("同步阶段异常：" + ex.GetType().Name + " " + ex.Message);
            Console.WriteLine("[SelfCheck] R2 FAIL：同步阶段异常：" + ex);
        }
        finally
        {
            if (!keepScriptDirForAsync)
            {
                Project = originalProject;
                ScriptOptions.Instance.ScriptDirectory = _round2SavedScriptDir;
                ScriptOptions.Instance.AutoReload = _round2SavedAutoReload;
            }
        }
        if (_round2Failures.Count > 0)
        {
            try { if (Directory.Exists(_round2Root)) Directory.Delete(_round2Root, true); } catch { }
            throw new InvalidOperationException("[SelfCheck] ROUND2 同步阶段失败（" + _round2Failures.Count + " 项）：\n  - " + string.Join("\n  - ", _round2Failures));
        }
        Console.WriteLine($"[SelfCheck] R2 同步阶段 PASS（{_round2Pass} 项）；注册异步真实帧阶段（UI 缩放/弹窗/图/F6 运行时叠加）");
        _round2Phase = 0;
        _round2Step = 0;
        _round2PhaseAtFrame = _frameCount;
        Ticking += (object _, GameLifecycleEventArgs _) => Round2AsyncTick();
    }

    // ==================== 同步：T11 .aifsm 布局 ====================

    private void CheckRound2Layout()
    {
        string layoutPath = Path.Combine(_round2Root, "layout-probe.aifsm");
        var machine = new AIStateMachine("layoutProbe", "Idle");
        machine.States.Add(new AIStateDefinition("Idle", "idle"));
        machine.States.Add(new AIStateDefinition("Run", "run"));
        machine.SetLayout("Idle", 120f, 80f);
        machine.SetLayout("Run", -40.5f, 260.25f);
        machine.SetLayout(AIStateMachine.AnyStateKey, 0f, -20f);
        Vector2 idlePos = default, runPos = default, anyPos = default;
        bool setOk = machine.Layout.Count == 3
            && machine.TryGetLayout("Idle", out idlePos) && MathF.Abs(idlePos.X - 120f) < 1e-3f && MathF.Abs(idlePos.Y - 80f) < 1e-3f
            && machine.TryGetLayout("Run", out runPos) && MathF.Abs(runPos.X + 40.5f) < 1e-3f && MathF.Abs(runPos.Y - 260.25f) < 1e-3f
            && machine.TryGetLayout("*", out anyPos) && MathF.Abs(anyPos.Y + 20f) < 1e-3f
            && !machine.TryGetLayout("NoSuchState", out _) && !machine.TryGetLayout("", out _)
            && AIStateMachine.AnyStateKey == "*";
        Round2Check("R2-01 Layout 读写 API（SetLayout/TryGetLayout/AnyStateKey='*'）", setOk,
            $"count={machine.Layout.Count} Idle=({idlePos.X:0.#},{idlePos.Y:0.#}) Run=({runPos.X:0.#},{runPos.Y:0.#}) any=({anyPos.X:0.#},{anyPos.Y:0.#})");

        machine.SetLayout("", 1f, 1f);
        machine.SetLayout("Idle", float.NaN, 5f);
        machine.SetLayout("Idle", float.PositiveInfinity, 5f);
        Vector2 idleStill = default;
        bool invalidIgnored = machine.Layout.Count == 3 && machine.TryGetLayout("Idle", out idleStill)
            && MathF.Abs(idleStill.X - 120f) < 1e-3f && MathF.Abs(idleStill.Y - 80f) < 1e-3f;
        Round2Check("R2-02 SetLayout 忽略空键/NaN/Infinity（不污染既有坐标）", invalidIgnored,
            $"count={machine.Layout.Count} Idle=({idleStill.X:0.#},{idleStill.Y:0.#})");

        AIStateMachineAssetIO.SaveToFile(layoutPath, machine, "layoutProbe");
        string layoutJson = File.ReadAllText(layoutPath);
        bool jsonOk = false;
        int layoutItemCount = 0;
        string jsonStatesOrder = string.Empty;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(layoutJson);
            if (doc.RootElement.TryGetProperty("layout", out JsonElement layoutEl) && layoutEl.ValueKind == JsonValueKind.Array)
            {
                layoutItemCount = layoutEl.GetArrayLength();
                var names = new List<string>();
                foreach (JsonElement item in layoutEl.EnumerateArray())
                {
                    names.Add(item.GetProperty("state").GetString() ?? string.Empty);
                    _ = item.GetProperty("x").GetDouble();
                    _ = item.GetProperty("y").GetDouble();
                }
                jsonStatesOrder = string.Join(",", names);
                // 非 "*" 键按序数升序，"*" 最后
                jsonOk = layoutItemCount == 3 && names.Count == 3 && names[^1] == "*" && names[0] == "Idle" && names[1] == "Run";
            }
        }
        catch (Exception ex)
        {
            jsonStatesOrder = "parse-error:" + ex.Message;
        }
        Round2Check("R2-03 .aifsm 写出 layout 数组（state/x/y；非 '*' 升序、'*' 最后）", jsonOk,
            $"items={layoutItemCount} order=[{jsonStatesOrder}]");

        var loadWarnings = new List<string>();
        AIStateMachine loaded = AIStateMachineAssetIO.LoadFromFile(layoutPath, loadWarnings);
        bool roundTrip = loaded.Layout.Count == 3
            && loaded.TryGetLayout("Idle", out Vector2 lIdle) && MathF.Abs(lIdle.X - 120f) < 1e-3f && MathF.Abs(lIdle.Y - 80f) < 1e-3f
            && loaded.TryGetLayout("Run", out Vector2 lRun) && MathF.Abs(lRun.X + 40.5f) < 1e-3f && MathF.Abs(lRun.Y - 260.25f) < 1e-3f
            && loaded.TryGetLayout("*", out Vector2 lAny) && MathF.Abs(lAny.Y + 20f) < 1e-3f
            && loaded.States.Count == 2 && loaded.InitialState == "Idle" && loadWarnings.Count == 0;
        Round2Check("R2-04 layout 保存/回读往返（坐标无损、无 warning）", roundTrip,
            $"count={loaded.Layout.Count} warnings={loadWarnings.Count}");

        var runtimeInstance = new AIStateMachineInstance(loaded);
        bool semanticsOk = loaded.Validate().Count == 0 && runtimeInstance.CurrentState == "Idle"
            && AIStateMachineAssetIO.ToJson(loaded, "layoutProbe").Contains("\"layout\"", StringComparison.Ordinal);
        Round2Check("R2-05 layout 不参与 Validate/运行语义（初始 Idle、校验 0 问题）", semanticsOk,
            $"validate={loaded.Validate().Count} current={runtimeInstance.CurrentState}");

        // 旧文件（无 layout）：加载为空、不再强制写空 layout
        var baseMachine = new AIStateMachine("oldProbe", "A");
        baseMachine.States.Add(new AIStateDefinition("A", "a"));
        string oldJson = AIStateMachineAssetIO.ToJson(baseMachine, "oldProbe");
        bool oldJsonNoLayout = !oldJson.Contains("\"layout\"", StringComparison.Ordinal);
        var oldWarnings = new List<string>();
        AIStateMachine oldLoaded = AIStateMachineAssetIO.FromJson(oldJson, "oldProbe", oldWarnings);
        string oldSaved = AIStateMachineAssetIO.ToJson(oldLoaded, "oldProbe");
        bool oldOk = oldJsonNoLayout && oldLoaded.Layout.Count == 0 && oldLoaded.States.Count == 1
            && oldWarnings.Count == 0 && !oldSaved.Contains("\"layout\"", StringComparison.Ordinal);
        Round2Check("R2-06 旧 .aifsm（无 layout）加载为空且往返不补写空 layout", oldOk,
            $"oldHasLayout={!oldJsonNoLayout} loadedCount={oldLoaded.Layout.Count} savedHasLayout={oldSaved.Contains("\"layout\"", StringComparison.Ordinal)}");

        // 非法 layout 项宽容：非对象/空 state/非法数值/重复 state 跳过并 warning；未知 state 与 '*' 保留
        string[] badItems =
        {
            "{\"state\":\"A\",\"x\":10,\"y\":20}",
            "{\"state\":\"\",\"x\":1,\"y\":2}",
            "{\"state\":\"B\",\"x\":\"oops\",\"y\":3}",
            "{\"state\":\"A\",\"x\":99,\"y\":99}",
            "42",
            "{\"state\":\"*\",\"x\":-5.5,\"y\":6.25}",
            "{\"state\":\"C\",\"x\":1,\"y\":2}",
        };
        int lastBrace = oldJson.LastIndexOf('}');
        string badJson = oldJson[..lastBrace].TrimEnd() + ",\n  \"layout\": [" + string.Join(", ", badItems) + "]\n}";
        var badWarnings = new List<string>();
        AIStateMachine badLoaded = AIStateMachineAssetIO.FromJson(badJson, "badProbe", badWarnings);
        bool badOk = badLoaded.Layout.Count == 3
            && badLoaded.TryGetLayout("A", out Vector2 bA) && MathF.Abs(bA.X - 10f) < 1e-3f && MathF.Abs(bA.Y - 20f) < 1e-3f
            && badLoaded.TryGetLayout("*", out Vector2 bAny) && MathF.Abs(bAny.X + 5.5f) < 1e-3f && MathF.Abs(bAny.Y - 6.25f) < 1e-3f
            && badLoaded.TryGetLayout("C", out Vector2 bC) && MathF.Abs(bC.X - 1f) < 1e-3f
            && badWarnings.Count >= 4 && badWarnings.Any(w => w.Contains("跳过", StringComparison.Ordinal))
            && badLoaded.States.Count == 1 && badLoaded.Validate().Count == 0;
        Round2Check("R2-07 非法 layout 项宽容（跳过+warning；未知 state 与 '*' 保留；不影响状态）", badOk,
            $"count={badLoaded.Layout.Count} warnings={badWarnings.Count} A=({(badLoaded.TryGetLayout("A", out Vector2 bA2) ? bA2.X : -1):0.#}) C={(badLoaded.TryGetLayout("C", out _))}");
    }

    // ==================== 同步：T14 脚本模板 / 新建脚本 ====================

    private const string Round2CustomBehaviourTemplate =
        "using StoneEngine.Script;\n" +
        "using StoneEngine.Script.API;\n" +
        "using System;\n\n" +
        "// R2-CUSTOM-BEHAVIOUR {{ProjectName}}\n" +
        "namespace {{Namespace}};\n\n" +
        "public sealed class {{ClassName}} : ScriptBehaviour\n" +
        "{\n" +
        "    protected override void OnCreate()\n" +
        "    {\n" +
        "    }\n\n" +
        "    protected override void OnUpdate(float deltaTime)\n" +
        "    {\n" +
        "    }\n" +
        "}\n";

    private const string Round2CustomGlobalTemplate =
        "using StoneEngine.Script;\n" +
        "using StoneEngine.Script.API;\n" +
        "using System;\n\n" +
        "// R2-CUSTOM-GLOBAL {{ProjectName}}\n" +
        "namespace {{Namespace}};\n\n" +
        "public sealed class {{ClassName}} : Script\n" +
        "{\n" +
        "    protected override void OnCreate()\n" +
        "    {\n" +
        "    }\n\n" +
        "    protected override void OnUpdate(float deltaTime)\n" +
        "    {\n" +
        "    }\n" +
        "}\n";

    private const string Round2InvalidTemplate =
        "using StoneEngine.Script;\n" +
        "using StoneEngine.Script.API;\n" +
        "namespace {{Namespace}};\n" +
        "public sealed class {{ClassName}} : ScriptBehaviour\n" +
        "{\n" +
        "    // {{UnknownToken}} 未知占位符 -> 应校验失败并回退内置\n" +
        "}\n";

    private void CheckRound2ScriptTemplates(EditorProject? originalProject, out bool keepScriptDirForAsync)
    {
        keepScriptDirForAsync = false;
        string bt = ScriptTemplateService.BuiltinBehaviourTemplate;
        string gt = ScriptTemplateService.BuiltinGlobalTemplate;
        bool builtinBehaviour = bt.Contains("protected override void OnCreate()", StringComparison.Ordinal)
            && bt.Contains("protected override void OnUpdate(float deltaTime)", StringComparison.Ordinal)
            && bt.Contains("protected override void OnDestroy()", StringComparison.Ordinal)
            && bt.Contains("{{ClassName}}", StringComparison.Ordinal) && bt.Contains("{{Namespace}}", StringComparison.Ordinal)
            && bt.Contains(": ScriptBehaviour", StringComparison.Ordinal)
            && !bt.Contains("public override", StringComparison.Ordinal);
        bool builtinGlobal = gt.Contains("protected override void OnCreate()", StringComparison.Ordinal)
            && gt.Contains("protected override void OnUpdate(float deltaTime)", StringComparison.Ordinal)
            && gt.Contains("protected override void OnSceneActivated()", StringComparison.Ordinal)
            && gt.Contains("protected override void OnDestroy()", StringComparison.Ordinal)
            && gt.Contains("{{ClassName}}", StringComparison.Ordinal) && gt.Contains("{{Namespace}}", StringComparison.Ordinal)
            && gt.Contains(": Script", StringComparison.Ordinal) && gt.Contains("[EventCallback", StringComparison.Ordinal)
            && !gt.Contains("public override", StringComparison.Ordinal);
        Round2Check("R2-10 内置模板生命周期全部 protected override（行为/全局，无 public override）", builtinBehaviour && builtinGlobal,
            $"behaviour={builtinBehaviour} global={builtinGlobal}");

        bool vEmpty = !ScriptTemplateService.Validate("", out string errEmpty) && errEmpty.Contains("不能为空", StringComparison.Ordinal);
        bool vBlank = !ScriptTemplateService.Validate("   \n\t ", out _);
        bool vNoClass = !ScriptTemplateService.Validate("public sealed class X {}", out string errNoClass) && errNoClass.Contains("ClassName", StringComparison.Ordinal);
        bool vUnknown = !ScriptTemplateService.Validate("class {{ClassName}} { {{Bogus}} }", out string errUnknown) && errUnknown.Contains("Bogus", StringComparison.Ordinal);
        bool vOk = ScriptTemplateService.Validate("class {{ClassName}} {}", out string errOk) && errOk.Length == 0;
        bool vOkSpaces = ScriptTemplateService.Validate("class {{ ClassName }} { } // {{ Namespace }} {{ ProjectName }}", out _);
        bool vOkAll = ScriptTemplateService.Validate(Round2CustomBehaviourTemplate, out _) && ScriptTemplateService.Validate(Round2CustomGlobalTemplate, out _);
        bool vAllowed = ScriptTemplateService.AllowedTokens.Count == 3 && ScriptTemplateService.AllowedTokens.Contains("ClassName") && ScriptTemplateService.AllowedTokens.Contains("Namespace") && ScriptTemplateService.AllowedTokens.Contains("ProjectName");
        Round2Check("R2-11 Validate：空/缺 ClassName/未知占位符拒绝，合法模板（含带空格占位符）接受",
            vEmpty && vBlank && vNoClass && vUnknown && vOk && vOkSpaces && vOkAll && vAllowed,
            $"empty={vEmpty} blank={vBlank} noClass={vNoClass} unknown={vUnknown} ok={vOk} spaces={vOkSpaces} custom={vOkAll}");

        string rendered = ScriptTemplateService.Render("// {{ProjectName}} | {{Namespace}} | {{ClassName}} | {{ ClassName }} | {{Unknown}}", "My Proj-1", "Hero");
        bool renderOk = rendered == "// My Proj-1 | My_Proj_1.Scripts | Hero | Hero | {{Unknown}}";
        string renderedNull = ScriptTemplateService.Render("{{Namespace}}:{{ClassName}}", null, "X");
        bool renderNullOk = renderedNull == "Project.Scripts:X";
        Round2Check("R2-12 Render：ClassName/Namespace/ProjectName 替换 + 标识符清理 + 未知占位符保留", renderOk && renderNullOk,
            rendered);

        var probe = new EditorProject { Name = "R2Probe" };
        string tplNone = ScriptTemplateService.ResolveTemplate(probe, ScriptCreationKind.Behaviour, out bool usedNone, out string? warnNone);
        ScriptTemplateService.SetCustomTemplate(probe, ScriptCreationKind.Behaviour, "// custom {{ClassName}}", enabled: true);
        string tplCustom = ScriptTemplateService.ResolveTemplate(probe, ScriptCreationKind.Behaviour, out bool usedCustom, out string? warnCustom);
        ScriptTemplateService.SetCustomEnabled(probe, ScriptCreationKind.Behaviour, enabled: false);
        string tplDisabled = ScriptTemplateService.ResolveTemplate(probe, ScriptCreationKind.Behaviour, out bool usedDisabled, out string? warnDisabled);
        ScriptTemplateService.SetCustomTemplate(probe, ScriptCreationKind.Behaviour, Round2InvalidTemplate, enabled: true);
        string tplInvalid = ScriptTemplateService.ResolveTemplate(probe, ScriptCreationKind.Behaviour, out bool usedInvalid, out string? warnInvalid);
        ScriptTemplateService.SetCustomTemplate(probe, ScriptCreationKind.Global, "// global {{ClassName}}", enabled: true);
        string tplGlobalCustom = ScriptTemplateService.ResolveTemplate(probe, ScriptCreationKind.Global, out bool usedGlobal, out string? warnGlobal);
        bool resolveOk = tplNone == bt && !usedNone && warnNone == null
            && tplCustom == "// custom {{ClassName}}" && usedCustom && warnCustom == null
            && tplDisabled == bt && !usedDisabled && warnDisabled == null
            && tplInvalid == bt && !usedInvalid && warnInvalid != null && warnInvalid.Contains("回退内置", StringComparison.Ordinal)
            && tplGlobalCustom == "// global {{ClassName}}" && usedGlobal && warnGlobal == null
            && ScriptTemplateService.IsCustomReady(probe, ScriptCreationKind.Global) && !ScriptTemplateService.IsCustomReady(probe, ScriptCreationKind.Behaviour);
        Round2Check("R2-13 ResolveTemplate：未启用/非法→内置（非法带回退 warning）；合法启用→自定义；按类型独立", resolveOk,
            $"invalidWarn={warnInvalid}");

        string builtSource = ScriptTemplateService.BuildScriptSource(probe, "BuiltProbe", ScriptCreationKind.Behaviour, out bool bsUsed, out _);
        bool buildOk = !bsUsed && builtSource.Contains("protected override void OnCreate()", StringComparison.Ordinal)
            && builtSource.Contains("class BuiltProbe : ScriptBehaviour", StringComparison.Ordinal)
            && builtSource.Contains("namespace R2Probe.Scripts;", StringComparison.Ordinal)
            && !builtSource.Contains("{{ClassName}}", StringComparison.Ordinal) && !builtSource.Contains("public override", StringComparison.Ordinal);
        Round2Check("R2-14 BuildScriptSource（未启用自定义→内置）：占位符替换、protected override、无 public override", buildOk,
            $"customUsed={bsUsed} len={builtSource.Length}");

        // —— 工程级自定义模板往返 ——
        string tplRoot = Path.Combine(_round2Root, "template");
        EditorProject tplProj = EditorProject.Create(tplRoot, "Round2Tpl");
        bool freshDefaults = !tplProj.UseCustomScriptTemplateBehaviour && !tplProj.UseCustomScriptTemplateGlobal
            && string.IsNullOrEmpty(tplProj.CustomScriptTemplateBehaviour) && string.IsNullOrEmpty(tplProj.CustomScriptTemplateGlobal)
            && ScriptTemplateService.GetCustomTemplate(tplProj, ScriptCreationKind.Behaviour) == null
            && !ScriptTemplateService.IsCustomReady(tplProj, ScriptCreationKind.Behaviour);
        ScriptTemplateService.SetCustomTemplate(tplProj, ScriptCreationKind.Behaviour, Round2CustomBehaviourTemplate, enabled: true);
        ScriptTemplateService.SetCustomTemplate(tplProj, ScriptCreationKind.Global, Round2CustomGlobalTemplate, enabled: true);
        tplProj.Save();
        string tplProjPath = Path.Combine(tplRoot, "Round2Tpl.smgproj");
        string tplProjJson = File.ReadAllText(tplProjPath);
        EditorProject tplReloaded = EditorProject.Load(tplProjPath);
        bool roundtripOk = freshDefaults
            && tplReloaded.UseCustomScriptTemplateBehaviour && tplReloaded.UseCustomScriptTemplateGlobal
            && tplReloaded.CustomScriptTemplateBehaviour == Round2CustomBehaviourTemplate
            && tplReloaded.CustomScriptTemplateGlobal == Round2CustomGlobalTemplate
            && ScriptTemplateService.GetCustomTemplate(tplReloaded, ScriptCreationKind.Behaviour) == Round2CustomBehaviourTemplate
            && ScriptTemplateService.IsCustomReady(tplReloaded, ScriptCreationKind.Behaviour)
            && ScriptTemplateService.IsCustomReady(tplReloaded, ScriptCreationKind.Global)
            && tplProjJson.Contains("UseCustomScriptTemplateBehaviour", StringComparison.Ordinal)
            && tplProjJson.Contains("CustomScriptTemplateBehaviour", StringComparison.Ordinal)
            && tplProjJson.Contains("UseCustomScriptTemplateGlobal", StringComparison.Ordinal)
            && tplProjJson.Contains("CustomScriptTemplateGlobal", StringComparison.Ordinal)
            && tplProjJson.Contains("R2-CUSTOM-BEHAVIOUR", StringComparison.Ordinal)
            && tplProjJson.Contains("R2-CUSTOM-GLOBAL", StringComparison.Ordinal);
        Round2Check("R2-15 自定义模板随工程保存/重开往返（行为+全局分别、字段同名、默认空/false）", roundtripOk,
            $"freshDefaults={freshDefaults} behReady={ScriptTemplateService.IsCustomReady(tplReloaded, ScriptCreationKind.Behaviour)} globReady={ScriptTemplateService.IsCustomReady(tplReloaded, ScriptCreationKind.Global)}");

        // —— 新建脚本：真实 CreateScriptFile 路径 ——
        string scriptsDir = tplProj.ScriptsDir;
        Directory.CreateDirectory(scriptsDir);
        Project = tplProj;
        ScriptOptions.Instance.AutoReload = false;
        ScriptOptions.Instance.ScriptDirectory = scriptsDir;
        keepScriptDirForAsync = true; // 异步阶段继续等真实 Scripts.Reload 编译结果；结束后还原

        // 先关闭自定义（建内置脚本），再开启自定义（建自定义脚本）
        ScriptTemplateService.SetCustomEnabled(tplProj, ScriptCreationKind.Behaviour, false);
        ScriptTemplateService.SetCustomEnabled(tplProj, ScriptCreationKind.Global, false);
        bool builtBehaviourCreated = CreateScriptFile("R2BuiltinBehaviour", ScriptCreationKind.Behaviour);
        string builtBehaviourPath = Path.Combine(scriptsDir, "R2BuiltinBehaviour.cs");
        string builtBehaviourText = File.Exists(builtBehaviourPath) ? File.ReadAllText(builtBehaviourPath) : string.Empty;
        bool builtBehaviourOk = builtBehaviourCreated && builtBehaviourText == ScriptTemplateService.Render(bt, tplProj.Name, "R2BuiltinBehaviour")
            && builtBehaviourText.Contains("protected override void OnCreate()", StringComparison.Ordinal)
            && builtBehaviourText.Contains("namespace Round2Tpl.Scripts;", StringComparison.Ordinal)
            && !builtBehaviourText.Contains("public override", StringComparison.Ordinal);
        Round2Check("R2-16 CreateScriptFile 行为脚本（内置模板）：文件生成、占位符替换、protected override、无 public override", builtBehaviourOk,
            $"created={builtBehaviourCreated} len={builtBehaviourText.Length}");

        bool builtGlobalCreated = CreateScriptFile("R2BuiltinGlobal", ScriptCreationKind.Global);
        string builtGlobalPath = Path.Combine(scriptsDir, "R2BuiltinGlobal.cs");
        string builtGlobalText = File.Exists(builtGlobalPath) ? File.ReadAllText(builtGlobalPath) : string.Empty;
        bool builtGlobalOk = builtGlobalCreated && builtGlobalText == ScriptTemplateService.Render(gt, tplProj.Name, "R2BuiltinGlobal")
            && builtGlobalText.Contains("protected override void OnSceneActivated()", StringComparison.Ordinal)
            && builtGlobalText.Contains("class R2BuiltinGlobal : Script", StringComparison.Ordinal)
            && !builtGlobalText.Contains("public override", StringComparison.Ordinal);
        Round2Check("R2-17 CreateScriptFile 全局脚本（内置模板）：Script 基类、OnSceneActivated、protected override", builtGlobalOk,
            $"created={builtGlobalCreated} len={builtGlobalText.Length}");

        ScriptTemplateService.SetCustomEnabled(tplProj, ScriptCreationKind.Behaviour, true);
        ScriptTemplateService.SetCustomEnabled(tplProj, ScriptCreationKind.Global, true);
        bool customBehaviourCreated = CreateScriptFile("R2CustomBehaviour", ScriptCreationKind.Behaviour);
        string customBehaviourPath = Path.Combine(scriptsDir, "R2CustomBehaviour.cs");
        string customBehaviourText = File.Exists(customBehaviourPath) ? File.ReadAllText(customBehaviourPath) : string.Empty;
        bool customBehaviourOk = customBehaviourCreated
            && customBehaviourText.Contains("// R2-CUSTOM-BEHAVIOUR Round2Tpl", StringComparison.Ordinal)
            && customBehaviourText.Contains("namespace Round2Tpl.Scripts;", StringComparison.Ordinal)
            && customBehaviourText.Contains("class R2CustomBehaviour : ScriptBehaviour", StringComparison.Ordinal)
            && customBehaviourText.Contains("protected override void OnCreate()", StringComparison.Ordinal)
            && !customBehaviourText.Contains("{{", StringComparison.Ordinal)
            && !customBehaviourText.Contains("public override", StringComparison.Ordinal);
        Round2Check("R2-18 CreateScriptFile 行为脚本（自定义模板）：自定义标记+占位符全部替换+protected override", customBehaviourOk,
            $"created={customBehaviourCreated} len={customBehaviourText.Length}");

        bool customGlobalCreated = CreateScriptFile("R2CustomGlobal", ScriptCreationKind.Global);
        string customGlobalPath = Path.Combine(scriptsDir, "R2CustomGlobal.cs");
        string customGlobalText = File.Exists(customGlobalPath) ? File.ReadAllText(customGlobalPath) : string.Empty;
        bool customGlobalOk = customGlobalCreated
            && customGlobalText.Contains("// R2-CUSTOM-GLOBAL Round2Tpl", StringComparison.Ordinal)
            && customGlobalText.Contains("namespace Round2Tpl.Scripts;", StringComparison.Ordinal)
            && customGlobalText.Contains("class R2CustomGlobal : Script", StringComparison.Ordinal)
            && customGlobalText.Contains("protected override void OnCreate()", StringComparison.Ordinal)
            && !customGlobalText.Contains("{{", StringComparison.Ordinal)
            && !customGlobalText.Contains("public override", StringComparison.Ordinal);
        Round2Check("R2-19 CreateScriptFile 全局脚本（自定义模板）：自定义标记+占位符替换+Script 基类", customGlobalOk,
            $"created={customGlobalCreated} len={customGlobalText.Length}");

        // 非法自定义模板（启用但含未知占位符）→ CreateScriptFile 回退内置并 warning
        ScriptTemplateService.SetCustomTemplate(tplProj, ScriptCreationKind.Behaviour, Round2InvalidTemplate, enabled: true);
        int logSeqBefore = DebugLog.LatestSequence;
        bool fallbackCreated = CreateScriptFile("R2FallbackBehaviour", ScriptCreationKind.Behaviour);
        var newEntries = DebugLog.GetAll().Where(e => e.Sequence > logSeqBefore).Select(e => e.Message).ToList();
        string fallbackPath = Path.Combine(scriptsDir, "R2FallbackBehaviour.cs");
        string fallbackText = File.Exists(fallbackPath) ? File.ReadAllText(fallbackPath) : string.Empty;
        bool fallbackOk = fallbackCreated
            && fallbackText == ScriptTemplateService.Render(bt, tplProj.Name, "R2FallbackBehaviour")
            && !fallbackText.Contains("UnknownToken", StringComparison.Ordinal)
            && fallbackText.Contains("protected override void OnCreate()", StringComparison.Ordinal)
            && newEntries.Any(m => m.Contains("回退内置模板", StringComparison.Ordinal));
        Round2Check("R2-20 非法自定义模板（启用）→ CreateScriptFile 回退内置 + warning（不生成坏文件）", fallbackOk,
            $"created={fallbackCreated} warn={(newEntries.FirstOrDefault(m => m.Contains("模板", StringComparison.Ordinal)) ?? "-")}");
        ScriptTemplateService.SetCustomTemplate(tplProj, ScriptCreationKind.Behaviour, Round2CustomBehaviourTemplate, enabled: true);

        bool dupRejected = !CreateScriptFile("R2BuiltinBehaviour", ScriptCreationKind.Behaviour);
        bool badNameRejected = !CreateScriptFile("1BadName", ScriptCreationKind.Behaviour) && !CreateScriptFile("", ScriptCreationKind.Behaviour);
        Round2Check("R2-21 CreateScriptFile 拒绝重复文件名/非法类名", dupRejected && badNameRejected,
            $"dupRejected={dupRejected} badNameRejected={badNameRejected}");

        // 同步编译器（真实 Roslyn 路径）：5 个生成脚本一次编译成功、无 CS0507
        string[] generated = Directory.GetFiles(scriptsDir, "*.cs").OrderBy(p => p, StringComparer.Ordinal).ToArray();
        var compiler = new ScriptCompiler();
        ScriptCompilation compilation = compiler.Compile(generated);
        bool compileHasCs0507 = compilation.Errors.Any(e => (e.ErrorCode ?? string.Empty).Contains("CS0507", StringComparison.Ordinal) || (e.Message ?? string.Empty).Contains("CS0507", StringComparison.Ordinal));
        bool compileOk = compilation.Success && compilation.Errors.Count == 0 && compilation.SourceFileCount == generated.Length && generated.Length == 5 && !compileHasCs0507 && compilation.PeBytes != null;
        Round2Check("R2-22 ScriptCompiler 同步编译 5 个生成脚本：0 error、无 CS0507、产出程序集", compileOk,
            $"files={generated.Length} success={compilation.Success} errors={compilation.Errors.Count} cs0507={compileHasCs0507}" + (compilation.Errors.Count > 0 ? " first=" + compilation.Errors[0].ErrorCode + " " + compilation.Errors[0].Message : string.Empty));

        Project = originalProject;
        _round2ExpectedBehaviourTypes = new[] { "R2BuiltinBehaviour", "R2CustomBehaviour", "R2FallbackBehaviour" };
        _round2ExpectedGlobalTypes = new[] { "R2BuiltinGlobal", "R2CustomGlobal" };
        _round2SavedProject = originalProject;
    }

    // ==================== 同步：T12 AI 状态机图（Sync 往返 + 条件/优先级/最短停留/layout） ====================

    private void CheckRound2Graph()
    {
        var machine = new AIStateMachine("guardProbe", "Patrol");
        machine.Parameters.Add(new AIParameterDefinition("targetVisible", AIParameterType.Bool, "false"));
        machine.Parameters.Add(new AIParameterDefinition("targetDistance", AIParameterType.Float, "0"));
        machine.States.Add(new AIStateDefinition("Patrol", "patrol"));
        machine.States.Add(new AIStateDefinition("Chase", "chase"));
        machine.States.Add(new AIStateDefinition("Attack", "attack"));
        var anyToChase = new AIStateTransitionDefinition(AIStateMachine.AnyStateKey, "Chase", AIConditionLogic.Any, 5, 0.25f);
        anyToChase.Conditions.Add(new AICondition("targetVisible", AIConditionOperator.IsTrue, ""));
        anyToChase.Conditions.Add(new AICondition("targetDistance", AIConditionOperator.Less, "1.5"));
        machine.Transitions.Add(anyToChase);
        var patrolToChase = new AIStateTransitionDefinition("Patrol", "Chase", AIConditionLogic.All, 0, 0f);
        patrolToChase.Conditions.Add(new AICondition("targetVisible", AIConditionOperator.Equals, "true"));
        machine.Transitions.Add(patrolToChase);
        var chaseToAttack = new AIStateTransitionDefinition("Chase", "Attack", AIConditionLogic.All, 10, 0f);
        chaseToAttack.Conditions.Add(new AICondition("targetDistance", AIConditionOperator.Less, "1.5"));
        machine.Transitions.Add(chaseToAttack);
        var attackToChase = new AIStateTransitionDefinition("Attack", "Chase", AIConditionLogic.All, 0, 0f);
        attackToChase.Conditions.Add(new AICondition("targetDistance", AIConditionOperator.Greater, "2.0"));
        machine.Transitions.Add(attackToChase);
        machine.SetLayout("Patrol", 120f, 80f);
        machine.SetLayout("Chase", 320.5f, 80.25f);
        machine.SetLayout("Attack", 520f, -40f);
        machine.SetLayout(AIStateMachine.AnyStateKey, 0f, 0f);
        _round2GraphPath = Path.Combine(_round2Root, "graph", "guard-graph.aifsm");
        Directory.CreateDirectory(Path.GetDirectoryName(_round2GraphPath)!);
        AIStateMachineAssetIO.SaveToFile(_round2GraphPath, machine, "guardProbe");

        var doc = new GraphDocument();
        AIStateMachineGraphHost.SyncFromMachine(machine, doc);
        GraphNode? NodeByTitle(GraphDocument d, string title) => d.Nodes.FirstOrDefault(n => n.Title == title);
        GraphEdge? EdgeByTitles(GraphDocument d, string from, string to) => d.Edges.FirstOrDefault(e => d.FindNode(e.FromNode)?.Title == from && d.FindNode(e.ToNode)?.Title == to);
        GraphNode? nPatrol = NodeByTitle(doc, "Patrol");
        GraphNode? nChase = NodeByTitle(doc, "Chase");
        GraphNode? nAttack = NodeByTitle(doc, "Attack");
        GraphNode? nAny = NodeByTitle(doc, AIStateMachineGraphHost.AnyStateTitle);
        bool nodesOk = doc.Nodes.Count == 4 && nPatrol != null && nChase != null && nAttack != null && nAny != null
            && nPatrol.Kind == AIStateMachineGraphHost.KindState && nChase.Kind == AIStateMachineGraphHost.KindState && nAttack.Kind == AIStateMachineGraphHost.KindState
            && nAny.Kind == AIStateMachineGraphHost.KindAnyState
            && MathF.Abs(nPatrol.X - 120f) < 0.01f && MathF.Abs(nPatrol.Y - 80f) < 0.01f
            && MathF.Abs(nChase.X - 320.5f) < 0.01f && MathF.Abs(nChase.Y - 80.25f) < 0.01f
            && MathF.Abs(nAttack.X - 520f) < 0.01f && MathF.Abs(nAttack.Y + 40f) < 0.01f
            && MathF.Abs(nAny.X) < 0.01f && MathF.Abs(nAny.Y) < 0.01f;
        Round2Check("R2-30 SyncFromMachine：3 状态 + 任意状态 = 4 节点（坐标来自 Layout；含 From=* 才建 AnyState）", nodesOk,
            $"nodes={doc.Nodes.Count} titles=[{string.Join(",", doc.Nodes.Select(n => n.Title))}]");

        bool payloadOk = nPatrol != null && nChase != null && nChase != null
            && GraphParamStore.Get(nPatrol.Payload, AIStateMachineGraphHost.KeyTag) == "patrol"
            && GraphParamStore.Get(nChase.Payload, AIStateMachineGraphHost.KeyTag) == "chase"
            && GraphParamStore.GetBool(nPatrol.Payload, AIStateMachineGraphHost.KeyIsInitial)
            && !GraphParamStore.GetBool(nChase.Payload, AIStateMachineGraphHost.KeyIsInitial)
            && doc.DomainPayload.Contains("targetVisible", StringComparison.Ordinal)
            && doc.DomainPayload.Contains("targetDistance", StringComparison.Ordinal)
            && doc.DomainPayload.Contains("\"type\":\"Bool\"", StringComparison.Ordinal)
            && doc.DomainPayload.Contains("\"type\":\"Float\"", StringComparison.Ordinal);
        Round2Check("R2-31 SyncFromMachine：节点载荷（tag / isInitial）+ 参数表 DomainPayload（name/type/default）", payloadOk,
            $"domainPayload={doc.DomainPayload}");

        GraphEdge? eAny = EdgeByTitles(doc, AIStateMachineGraphHost.AnyStateTitle, "Chase");
        GraphEdge? ePatrol = EdgeByTitles(doc, "Patrol", "Chase");
        GraphEdge? eChaseAttack = EdgeByTitles(doc, "Chase", "Attack");
        GraphEdge? eAttackChase = EdgeByTitles(doc, "Attack", "Chase");
        List<GraphConditionRow> rowsAny = eAny != null ? GraphConditionList.Parse(GraphParamStore.Get(eAny.Payload, AIStateMachineGraphHost.KeyConditions), null) : new List<GraphConditionRow>();
        List<GraphConditionRow> rowsPatrol = ePatrol != null ? GraphConditionList.Parse(GraphParamStore.Get(ePatrol.Payload, AIStateMachineGraphHost.KeyConditions), null) : new List<GraphConditionRow>();
        bool edgesOk = doc.Edges.Count == 4 && eAny != null && ePatrol != null && eChaseAttack != null && eAttackChase != null
            && nAny != null && nPatrol != null && nChase != null && nAttack != null
            && eAny.FromNode == nAny.Id && eAny.ToNode == nChase.Id && eAny.FromPort == 0 && eAny.ToPort == 0
            && ePatrol.FromNode == nPatrol.Id && ePatrol.ToNode == nChase.Id
            && eChaseAttack.FromNode == nChase.Id && eChaseAttack.ToNode == nAttack.Id
            && eAttackChase.FromNode == nAttack.Id && eAttackChase.ToNode == nChase.Id
            && GraphParamStore.Get(eAny.Payload, AIStateMachineGraphHost.KeyLogic) == "Any"
            && GraphParamStore.GetInt(eAny.Payload, AIStateMachineGraphHost.KeyPriority) == 5
            && MathF.Abs(GraphParamStore.GetFloat(eAny.Payload, AIStateMachineGraphHost.KeyMinimumDuration) - 0.25f) < 1e-4f
            && GraphParamStore.Get(ePatrol.Payload, AIStateMachineGraphHost.KeyLogic) == "All"
            && GraphParamStore.GetInt(ePatrol.Payload, AIStateMachineGraphHost.KeyPriority) == 0
            && GraphParamStore.GetInt(eChaseAttack.Payload, AIStateMachineGraphHost.KeyPriority) == 10
            && GraphParamStore.GetInt(eAttackChase.Payload, AIStateMachineGraphHost.KeyPriority) == 0;
        Round2Check("R2-32 SyncFromMachine：4 条过渡连线（端点/All-Any/优先级/最短停留）", edgesOk,
            $"edges={doc.Edges.Count} anyLogic={(eAny != null ? GraphParamStore.Get(eAny.Payload, AIStateMachineGraphHost.KeyLogic) : "-")} anyMin={(eAny != null ? GraphParamStore.Get(eAny.Payload, AIStateMachineGraphHost.KeyMinimumDuration) : "-")}");

        bool conditionsOk = rowsAny.Count == 2 && rowsPatrol.Count == 1
            && rowsAny[0].Param == "targetVisible" && rowsAny[0].Mode == nameof(AIConditionOperator.IsTrue) && rowsAny[0].ValueType == "Bool" && !rowsAny[0].IsEvent && !rowsAny[0].IsTrigger
            && rowsAny[1].Param == "targetDistance" && rowsAny[1].Mode == nameof(AIConditionOperator.Less) && rowsAny[1].Value == "1.5" && rowsAny[1].ValueType == "Float"
            && rowsPatrol[0].Param == "targetVisible" && rowsPatrol[0].Mode == nameof(AIConditionOperator.Equals) && rowsPatrol[0].Value == "true" && rowsPatrol[0].ValueType == "Bool";
        Round2Check("R2-33 SyncFromMachine：条件行载荷（param/mode=运算符枚举名/valueType/value；一元 IsTrue 无值）", conditionsOk,
            $"rowsAny=[{string.Join(";", rowsAny.Select(r => r.Param + ":" + r.Mode + ":" + r.Value))}] rowsPatrol=[{string.Join(";", rowsPatrol.Select(r => r.Param + ":" + r.Mode + ":" + r.Value))}]");

        // —— SyncToMachine 反向：图 → 状态机（所有字段 + layout）——
        var rebuilt = new AIStateMachine("rebuiltName", "Bogus");
        var gw1 = new List<string>();
        AIStateMachineGraphHost.SyncToMachine(doc, rebuilt, gw1);
        bool rebuiltStatesOk = rebuilt.States.Count == 3 && rebuilt.States[0].Name == "Patrol" && rebuilt.States[0].Tag == "patrol"
            && rebuilt.States[1].Name == "Chase" && rebuilt.States[1].Tag == "chase"
            && rebuilt.States[2].Name == "Attack" && rebuilt.States[2].Tag == "attack"
            && rebuilt.InitialState == "Patrol";
        bool rebuiltParamsOk = rebuilt.Parameters.Count == 2
            && rebuilt.Parameters[0].Name == "targetVisible" && rebuilt.Parameters[0].Type == AIParameterType.Bool && rebuilt.Parameters[0].DefaultValue == "false"
            && rebuilt.Parameters[1].Name == "targetDistance" && rebuilt.Parameters[1].Type == AIParameterType.Float && rebuilt.Parameters[1].DefaultValue == "0";
        bool rebuiltTransOk = rebuilt.Transitions.Count == 4
            && rebuilt.Transitions[0].IsAnyState && rebuilt.Transitions[0].To == "Chase" && rebuilt.Transitions[0].Logic == AIConditionLogic.Any
            && rebuilt.Transitions[0].Priority == 5 && MathF.Abs(rebuilt.Transitions[0].MinimumDuration - 0.25f) < 1e-4f
            && rebuilt.Transitions[0].Conditions.Count == 2
            && rebuilt.Transitions[0].Conditions[0].Key == "targetVisible" && rebuilt.Transitions[0].Conditions[0].Operator == AIConditionOperator.IsTrue
            && rebuilt.Transitions[0].Conditions[1].Key == "targetDistance" && rebuilt.Transitions[0].Conditions[1].Operator == AIConditionOperator.Less && rebuilt.Transitions[0].Conditions[1].Value == "1.5"
            && !rebuilt.Transitions[1].IsAnyState && rebuilt.Transitions[1].From == "Patrol" && rebuilt.Transitions[1].To == "Chase" && rebuilt.Transitions[1].Logic == AIConditionLogic.All && rebuilt.Transitions[1].Priority == 0
            && rebuilt.Transitions[1].Conditions.Count == 1 && rebuilt.Transitions[1].Conditions[0].Operator == AIConditionOperator.Equals && rebuilt.Transitions[1].Conditions[0].Value == "true"
            && rebuilt.Transitions[2].From == "Chase" && rebuilt.Transitions[2].To == "Attack" && rebuilt.Transitions[2].Priority == 10
            && rebuilt.Transitions[3].From == "Attack" && rebuilt.Transitions[3].To == "Chase" && rebuilt.Transitions[3].Conditions.Count == 1
            && rebuilt.Transitions[3].Conditions[0].Operator == AIConditionOperator.Greater && rebuilt.Transitions[3].Conditions[0].Value == "2.0";
        Vector2 rl0 = default, rl1 = default, rl2 = default, rl3 = default;
        bool rebuiltLayoutOk = rebuilt.Layout.Count == 4
            && rebuilt.TryGetLayout("Patrol", out rl0) && MathF.Abs(rl0.X - 120f) < 0.01f && MathF.Abs(rl0.Y - 80f) < 0.01f
            && rebuilt.TryGetLayout("Chase", out rl1) && MathF.Abs(rl1.X - 320.5f) < 0.01f && MathF.Abs(rl1.Y - 80.25f) < 0.01f
            && rebuilt.TryGetLayout("Attack", out rl2) && MathF.Abs(rl2.X - 520f) < 0.01f && MathF.Abs(rl2.Y + 40f) < 0.01f
            && rebuilt.TryGetLayout("*", out rl3) && MathF.Abs(rl3.X) < 0.01f && MathF.Abs(rl3.Y) < 0.01f;
        Round2Check("R2-34 SyncToMachine：图 → 模型（3 状态/tag/初始/2 参数/4 过渡/条件/优先级/最短停留/AnyState）",
            rebuiltStatesOk && rebuiltParamsOk && rebuiltTransOk && rebuilt.Name == "rebuiltName" && gw1.Count == 0 && rebuilt.Validate().Count == 0,
            $"states={rebuilt.States.Count} params={rebuilt.Parameters.Count} trans={rebuilt.Transitions.Count} initial={rebuilt.InitialState} warnings={gw1.Count} validate={rebuilt.Validate().Count}");
        Round2Check("R2-35 SyncToMachine：节点 X/Y → Layout（含 '*'；坐标无损）", rebuiltLayoutOk,
            $"layout={rebuilt.Layout.Count} Patrol=({rl0.X:0.#},{rl0.Y:0.#}) Chase=({rl1.X:0.##},{rl1.Y:0.##}) Attack=({rl2.X:0.#},{rl2.Y:0.#}) any=({rl3.X:0.#},{rl3.Y:0.#})");

        var doc2 = new GraphDocument();
        AIStateMachineGraphHost.SyncFromMachine(rebuilt, doc2);
        var rebuilt2 = new AIStateMachine("rebuilt2", "");
        var gw2 = new List<string>();
        AIStateMachineGraphHost.SyncToMachine(doc2, rebuilt2, gw2);
        string modelJson1 = AIStateMachineAssetIO.ToJson(rebuilt, "cmp");
        string modelJson2 = AIStateMachineAssetIO.ToJson(rebuilt2, "cmp");
        bool stableOk = gw2.Count == 0 && modelJson1 == modelJson2;
        Round2Check("R2-36 图 ↔ 模型两次往返稳定（.aifsm JSON 逐字节一致）", stableOk,
            $"warnings={gw2.Count} jsonLen={(modelJson1.Length == modelJson2.Length ? modelJson1.Length.ToString() : modelJson1.Length + " vs " + modelJson2.Length)}");

        // 条件工具与枚举选项
        IReadOnlyList<string> opsFloat = AIStateMachineGraphHost.AllowedConditionOperators("Float");
        IReadOnlyList<string> opsInt = AIStateMachineGraphHost.AllowedConditionOperators("Int");
        IReadOnlyList<string> opsBool = AIStateMachineGraphHost.AllowedConditionOperators("Bool");
        IReadOnlyList<string> opsString = AIStateMachineGraphHost.AllowedConditionOperators("String");
        bool toolsOk = opsFloat.Count == 10 && opsInt.Count == 10 && opsBool.Count == 6 && opsString.Count == 6
            && opsBool.Contains(nameof(AIConditionOperator.IsTrue)) && opsBool.Contains(nameof(AIConditionOperator.Equals))
            && !opsBool.Contains(nameof(AIConditionOperator.Greater)) && !opsString.Contains(nameof(AIConditionOperator.Less))
            && AIStateMachineGraphHost.IsUnaryOperator(nameof(AIConditionOperator.IsTrue)) && AIStateMachineGraphHost.IsUnaryOperator(nameof(AIConditionOperator.IsSet))
            && !AIStateMachineGraphHost.IsUnaryOperator(nameof(AIConditionOperator.Equals)) && !AIStateMachineGraphHost.IsUnaryOperator(nameof(AIConditionOperator.Less))
            && AIStateMachineGraphHost.ConditionOperatorOptions.Count == 10
            && AIStateMachineGraphHost.ConditionOperatorOptions.Any(o => o.Value == nameof(AIConditionOperator.Equals) && o.Label == "==")
            && AIStateMachineGraphHost.ConditionValueTypeOptions.Count == 4;
        Round2Check("R2-37 条件工具：运算符按类型过滤（数值 10 / Bool-String 6）+ 一元判定 + 选项 10/4", toolsOk,
            $"float={opsFloat.Count} int={opsInt.Count} bool={opsBool.Count} string={opsString.Count}");

        // 未知 From 状态：SyncFromMachine 补占位节点（便于修复），保存后成为正式状态；无 * 过渡时不建 AnyState
        var ghostMachine = new AIStateMachine("ghostProbe", "A");
        ghostMachine.States.Add(new AIStateDefinition("A", "a"));
        ghostMachine.Transitions.Add(new AIStateTransitionDefinition("A", "Ghost"));
        var ghostDoc = new GraphDocument();
        AIStateMachineGraphHost.SyncFromMachine(ghostMachine, ghostDoc);
        bool ghostNodesOk = ghostDoc.Nodes.Count == 2 && ghostDoc.Edges.Count == 1 && ghostDoc.Nodes.All(n => n.Kind != AIStateMachineGraphHost.KindAnyState) && ghostDoc.Nodes.Any(n => n.Title == "Ghost");
        var ghostModel = new AIStateMachine("ghostProbe", "A");
        var ghostWarnings = new List<string>();
        AIStateMachineGraphHost.SyncToMachine(ghostDoc, ghostModel, ghostWarnings);
        bool ghostOk = ghostNodesOk && ghostWarnings.Count == 0 && ghostModel.States.Count == 2 && ghostModel.States.Any(s => s.Name == "Ghost")
            && ghostModel.InitialState == "A" && ghostModel.Transitions.Count == 1 && ghostModel.Transitions[0].To == "Ghost";
        Round2Check("R2-38 未知 From 补占位节点（A→Ghost）→ 保存后成为正式状态；无 * 过渡不建 AnyState", ghostOk,
            $"nodes=[{string.Join(",", ghostDoc.Nodes.Select(n => n.Title))}] states=[{string.Join(",", ghostModel.States.Select(s => s.Name))}] warnings={ghostWarnings.Count}");
    }

    // ==================== 异步：真实帧阶段 ====================

    private void Round2Advance(int phase)
    {
        _round2Phase = phase;
        _round2Step = 0;
        _round2PhaseAtFrame = _frameCount;
    }

    private void Round2AsyncTick()
    {
        if (_round2Phase < 0) return;
        switch (_round2Phase)
        {
            case 0:
                if (_frameCount < 8) return;
                _round2SavedForceRepaint = ForceInactiveRepaintForTest;
                _round2SavedInactiveInterval = InactiveRepaintInterval;
                ForceInactiveRepaintForTest = true;
                InactiveRepaintInterval = 0;
                _round2ReloadAttempts = 0;
                _round2WaitStart = DateTime.UtcNow;
                {
                    ScriptManager? sm = GetService<IScriptSystem>() as ScriptManager;
                    if (sm != null && !sm.IsCompiling) Scripts.Reload();
                }
                Round2Advance(2); // 先做弹窗真帧（脚本重载在后台并行）
                return;
            case 1:
                Round2WaitScriptCompile();
                return;
            case 2:
                Round2DialogPhase();
                return;
            case 3:
                Round2UiScalePhase();
                return;
            case 4:
                Round2GraphPhase();
                return;
            case 5:
                Round2RuntimeOverlayPhase();
                return;
            case 6:
                Round2WizardPhase();
                return;
            case 90:
                Round2FinishPhase();
                return;
            default:
                Round2Advance(90);
                return;
        }
    }

    private void Round2WaitScriptCompile()
    {
        ScriptManager? sm = GetService<IScriptSystem>() as ScriptManager;
        if (sm == null)
        {
            Round2Check("R2-23 Scripts.Reload 编译成功（真实 ScriptManager：无 CS0507）", false, "ScriptManager 不可用");
            Round2Advance(3);
            return;
        }
        if (sm.IsCompiling)
        {
            if ((DateTime.UtcNow - _round2WaitStart).TotalSeconds > 20)
            {
                Round2Check("R2-23 Scripts.Reload 编译成功（真实 ScriptManager：无 CS0507）", false, "编译超时 20s");
                Round2Advance(3);
                return;
            }
            Thread.Sleep(20);
            return;
        }
        if (sm.LastErrors.Length > 0)
        {
            Round2Check("R2-23 Scripts.Reload 编译成功（真实 ScriptManager：无 CS0507）", false,
                "LastErrors=" + sm.LastErrors.Length + " first=" + sm.LastErrors[0].ErrorCode + " " + sm.LastErrors[0].Message);
            Round2Advance(3);
            return;
        }
        List<string> missingBehaviour = _round2ExpectedBehaviourTypes.Where(n => !Scripts.BehaviourTypes.Any(t => t.Name == n)).ToList();
        List<string> missingGlobal = _round2ExpectedGlobalTypes.Where(n => !Scripts.GlobalScripts.Any(g => g.GetType().Name == n)).ToList();
        if ((!sm.LastReloadSucceeded || missingBehaviour.Count > 0 || missingGlobal.Count > 0)
            && _round2ReloadAttempts < 6 && (DateTime.UtcNow - _round2WaitStart).TotalSeconds < 15)
        {
            _round2ReloadAttempts++;
            Thread.Sleep(30);
            Scripts.Reload();
            _round2WaitStart = DateTime.UtcNow;
            return;
        }
        bool ok = sm.LastReloadSucceeded && sm.LastErrors.Length == 0 && missingBehaviour.Count == 0 && missingGlobal.Count == 0;
        Round2Check("R2-23 Scripts.Reload 真实重载：LastReloadSucceeded、LastErrors 为空、无 CS0507", ok,
            $"success={sm.LastReloadSucceeded} errors={sm.LastErrors.Length} missingBehaviour=[{string.Join(",", missingBehaviour)}] missingGlobal=[{string.Join(",", missingGlobal)}] attempts={_round2ReloadAttempts}");
        Round2Check("R2-24 生成脚本类型进入 BehaviourTypes / GlobalScripts（行为 3 + 全局 2）", missingBehaviour.Count == 0 && missingGlobal.Count == 0,
            $"behaviourTypes={Scripts.BehaviourTypes.Count} globals={Scripts.GlobalScripts.Count}");
        RestoreRound2ScriptEnv();
        Round2Advance(3);
    }

    /// <summary>还原脚本目录/自动重载设置（恢复为自检开始前的值），并触发一次目录切换后的重载。</summary>
    private void RestoreRound2ScriptEnv()
    {
        try
        {
            ScriptOptions.Instance.AutoReload = false;
            ScriptOptions.Instance.ScriptDirectory = _round2SavedScriptDir;
            Scripts.Reload();
        }
        catch (Exception ex)
        {
            Console.WriteLine("[SelfCheck] R2 还原脚本环境异常：" + ex.Message);
        }
    }

    private void Round2DialogPhase()
    {
        // 说明：ImGui 模态弹窗要求此刻没有其它 popup 占用弹窗栈。
        // 自检的场景行右键菜单（ForceSceneMenuPopupOnce）已推迟到第 26 帧才打开（供第 30 帧整屏截图），
        // 本阶段在第 8~20 帧之间完成，因此不会被它阻塞；若日后把场景菜单改回更早打开，本阶段会 DrawnFrames=0。
        if (_ui == null)
        {
            Round2Check("R2-25 脚本弹窗真实帧（新建脚本/脚本模板）", false, "EditorUi 不可用");
            Round2Advance(90);
            return;
        }
        switch (_round2Step)
        {
            case 0:
                _round2DialogNewBefore = _ui.NewScriptDialogDrawnFrames;
                _round2DialogTplBefore = _ui.ScriptTemplateDialogDrawnFrames;
                OpenNewScriptDialog(ScriptCreationKind.Behaviour);
                _round2Step = 1;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 1:
                if (!(_ui.NewScriptDialogOpen && _ui.NewScriptDialogDrawnFrames > _round2DialogNewBefore) && _frameCount < _round2PhaseAtFrame + 10) return;
                Round2Check("R2-25 新建脚本弹窗真实帧绘制（行为脚本；DrawnFrames 增加）",
                    _ui.NewScriptDialogOpen && _ui.NewScriptDialogDrawnFrames > _round2DialogNewBefore,
                    $"open={_ui.NewScriptDialogOpen} drawn={_ui.NewScriptDialogDrawnFrames - _round2DialogNewBefore}（累计 {_ui.NewScriptDialogDrawnFrames}）");
                _ui.CloseNewScriptDialogForSelfCheck();
                Round2Check("R2-25b 关闭新建脚本弹窗（属性立即 false）", !_ui.NewScriptDialogOpen);
                _round2Step = 2;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 2:
                if (_frameCount < _round2PhaseAtFrame + 1) return;
                _round2DialogTplBefore = _ui.ScriptTemplateDialogDrawnFrames;
                OpenScriptTemplateDialog(ScriptCreationKind.Behaviour);
                _round2Step = 3;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 3:
                if (!(_ui.ScriptTemplateDialogOpen && _ui.ScriptTemplateDialogDrawnFrames > _round2DialogTplBefore) && _frameCount < _round2PhaseAtFrame + 12) return;
                Round2Check("R2-26 脚本模板弹窗真实帧绘制（行为脚本页；DrawnFrames 增加）",
                    _ui.ScriptTemplateDialogOpen && _ui.ScriptTemplateDialogKindIndex == 0 && _ui.ScriptTemplateDialogDrawnFrames > _round2DialogTplBefore,
                    $"open={_ui.ScriptTemplateDialogOpen} kind={_ui.ScriptTemplateDialogKindIndex} drawn={_ui.ScriptTemplateDialogDrawnFrames - _round2DialogTplBefore}（累计 {_ui.ScriptTemplateDialogDrawnFrames}）");
                _ui.CloseScriptTemplateDialogForSelfCheck(false);
                Round2Check("R2-26b 关闭脚本模板弹窗（属性立即 false）", !_ui.ScriptTemplateDialogOpen);
                _round2Step = 4;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 4:
                if (_frameCount < _round2PhaseAtFrame + 1) return;
                _round2DialogTplBefore = _ui.ScriptTemplateDialogDrawnFrames;
                OpenScriptTemplateDialog(ScriptCreationKind.Global);
                _round2Step = 5;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 5:
                if (!(_ui.ScriptTemplateDialogOpen && _ui.ScriptTemplateDialogDrawnFrames > _round2DialogTplBefore) && _frameCount < _round2PhaseAtFrame + 12) return;
                Round2Check("R2-27 脚本模板弹窗真实帧绘制（全局脚本页；DrawnFrames 增加）",
                    _ui.ScriptTemplateDialogOpen && _ui.ScriptTemplateDialogKindIndex == 1 && _ui.ScriptTemplateDialogDrawnFrames > _round2DialogTplBefore,
                    $"open={_ui.ScriptTemplateDialogOpen} kind={_ui.ScriptTemplateDialogKindIndex} drawn={_ui.ScriptTemplateDialogDrawnFrames - _round2DialogTplBefore}（累计 {_ui.ScriptTemplateDialogDrawnFrames}）");
                _ui.CloseScriptTemplateDialogForSelfCheck(false);
                _round2Step = 6;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 6:
                if (_frameCount < _round2PhaseAtFrame + 1) return;
                _round2DialogNewBefore = _ui.NewScriptDialogDrawnFrames;
                OpenNewScriptDialog(ScriptCreationKind.Global);
                _round2Step = 7;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 7:
                if (!(_ui.NewScriptDialogOpen && _ui.NewScriptDialogDrawnFrames > _round2DialogNewBefore) && _frameCount < _round2PhaseAtFrame + 10) return;
                Round2Check("R2-28 新建脚本弹窗真实帧绘制（全局脚本；DrawnFrames 增加）",
                    _ui.NewScriptDialogOpen && _ui.NewScriptDialogDrawnFrames > _round2DialogNewBefore,
                    $"open={_ui.NewScriptDialogOpen} drawn={_ui.NewScriptDialogDrawnFrames - _round2DialogNewBefore}（累计 {_ui.NewScriptDialogDrawnFrames}）");
                _ui.CloseNewScriptDialogForSelfCheck();
                Round2Check("R2-28b 关闭新建脚本弹窗（全局）", !_ui.NewScriptDialogOpen);
                _round2Step = 8;
                _round2PhaseAtFrame = _frameCount;
                return;
            default:
                if (_frameCount < _round2PhaseAtFrame + 1) return;
                Round2Advance(1); // 进入脚本编译结果等待阶段
                return;
        }
    }

    // ==================== 异步：T10 动态 UI 缩放 ====================

    private void Round2UiScalePhase()
    {
        ImGuiSystem? imgui = ImGui as ImGuiSystem;
        if (imgui == null)
        {
            Round2Check("R2-40 动态 UI 缩放（OnFrame 内切换）", false, "ImGui 不是 ImGuiSystem");
            Round2Advance(4);
            return;
        }
        bool RaiseApplied() => MathF.Abs(imgui.AppliedUiScale - _round2UiTargetScale) <= 0.01f && !imgui.UiScaleApplyPending;
        bool BaseApplied() => MathF.Abs(imgui.AppliedUiScale - _round2UiBaseScale) <= 0.01f && !imgui.UiScaleApplyPending;
        bool TimedOut() => _frameCount > _round2PhaseAtFrame + 20;
        switch (_round2Step)
        {
            case 0:
                _round2UiBaseScale = imgui.AppliedUiScale;
                _round2UiTargetScale = MathF.Abs(_round2UiBaseScale - 1.25f) < 0.05f ? 1.5f : 1.25f;
                _round2UiBaseGen = imgui.FontAtlasGeneration;
                if (!_round2UiHandlerInstalled)
                {
                    _round2UiHandlerInstalled = true;
                    imgui.OnFrame += () =>
                    {
                        switch (_round2UiFrameAction)
                        {
                            case 1: imgui.UiScale = _round2UiTargetScale; _round2UiFrameAction = 0; _round2UiSetInFrame = true; break;
                            case 2: imgui.UiScale = _round2UiBaseScale; _round2UiFrameAction = 0; _round2UiSetInFrame = true; break;
                            case 3: imgui.UiScale = _round2UiTargetScale; imgui.UiScale = 1.5f; imgui.UiScale = _round2UiTargetScale; _round2UiFrameAction = 0; _round2UiRapidSetInFrame = true; break;
                            case 4: imgui.UiScale = _round2UiBaseScale; _round2UiFrameAction = 0; _round2UiSetInFrame = true; break;
                        }
                    };
                }
                _round2UiSetInFrame = false;
                _round2UiRapidSetInFrame = false;
                _round2UiFrameAction = 1;
                _round2Step = 1;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 1:
                if (!RaiseApplied())
                {
                    if (TimedOut())
                    {
                        Round2Check("R2-40 OnFrame 内切 UI 缩放：真实帧内 setter 安全 + AppliedUiScale 生效", false,
                            $"applied={imgui.AppliedUiScale:0.##} pending={imgui.UiScaleApplyPending} setInFrame={_round2UiSetInFrame} err={imgui.LastUiScaleError ?? "-"}");
                        _round2UiFrameAction = 4;
                        Round2Advance(4);
                    }
                    return;
                }
                bool raiseOk = _round2UiSetInFrame && imgui.LastUiScaleError == null && imgui.FontAtlasGeneration == _round2UiBaseGen + 1
                    && MathF.Abs(imgui.UiScale - _round2UiTargetScale) <= 0.01f;
                Round2Check("R2-40 OnFrame 内切 UI 缩放：真实帧内 setter 安全（无断言/崩溃）+ 下一帧 AppliedUiScale 生效", raiseOk,
                    $"base={_round2UiBaseScale:0.##}× target={_round2UiTargetScale:0.##}× applied={imgui.AppliedUiScale:0.##}× setInFrame={_round2UiSetInFrame}");
                Round2Check("R2-41 字体图集按新缩放重建一次（FontAtlasGeneration+1；无错误/无旧图集泄漏/用户纹理仍在）",
                    imgui.FontAtlasGeneration == _round2UiBaseGen + 1 && imgui.LastUiScaleError == null && imgui.RegisteredTextureCount > 0,
                    $"gen={imgui.FontAtlasGeneration}（base {_round2UiBaseGen}） textures={imgui.RegisteredTextureCount} err={imgui.LastUiScaleError ?? "-"}");
                _round2UiFrameAction = 2;
                _round2Step = 2;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 2:
                if (!BaseApplied())
                {
                    if (TimedOut()) { Round2Check("R2-42 切回原档：AppliedUiScale 复原", false, $"applied={imgui.AppliedUiScale:0.##} pending={imgui.UiScaleApplyPending}"); Round2Advance(4); }
                    return;
                }
                Round2Check("R2-42 切回原档：AppliedUiScale 复原 + 图集再次重建 + 无错误",
                    imgui.LastUiScaleError == null && imgui.FontAtlasGeneration == _round2UiBaseGen + 2,
                    $"applied={imgui.AppliedUiScale:0.##} gen={imgui.FontAtlasGeneration}（base {_round2UiBaseGen}）");
                _round2UiBaseGen = imgui.FontAtlasGeneration;
                _round2UiRapidSetInFrame = false;
                _round2UiFrameAction = 3;
                _round2Step = 3;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 3:
                if (!(RaiseApplied() && _round2UiRapidSetInFrame))
                {
                    if (TimedOut()) { Round2Check("R2-43 同帧多次切缩放只应用最后值", false, $"applied={imgui.AppliedUiScale:0.##} pending={imgui.UiScaleApplyPending} rapidSet={_round2UiRapidSetInFrame}"); Round2Advance(4); }
                    return;
                }
                Round2Check("R2-43 同帧多次切缩放（目标→1.5×→目标）只应用最后值、图集仅重建一次",
                    imgui.LastUiScaleError == null && imgui.FontAtlasGeneration == _round2UiBaseGen + 1,
                    $"applied={imgui.AppliedUiScale:0.##} gen={imgui.FontAtlasGeneration}（前 {_round2UiBaseGen}）");
                _round2UiFrameAction = 4;
                _round2Step = 4;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 4:
                if (!BaseApplied())
                {
                    if (TimedOut()) { Round2Check("R2-44 动态切换后恢复基准档", false, $"applied={imgui.AppliedUiScale:0.##} pending={imgui.UiScaleApplyPending}"); Round2Advance(4); }
                    return;
                }
                Round2Check("R2-44 动态切缩放后恢复基准档（后续阶段/界面继续正常）",
                    imgui.LastUiScaleError == null && MathF.Abs(imgui.AppliedUiScale - _round2UiBaseScale) <= 0.01f && imgui.RegisteredTextureCount > 0,
                    $"applied={imgui.AppliedUiScale:0.##} gen={imgui.FontAtlasGeneration} textures={imgui.RegisteredTextureCount}");
                Round2Advance(4);
                return;
        }
    }

    // ==================== 异步：T12 AI 状态机图（真实帧 + 编辑/保存/布局） ====================

    private void Round2GraphPhase()
    {
        var panel = AIWorkbench;
        if (panel == null)
        {
            Round2Check("R2-45 AI 状态机图编辑器（真实帧）", false, "AIWorkbench 为 null");
            Round2Advance(5);
            return;
        }
        switch (_round2Step)
        {
            case 0:
                Flags.ShowAIWorkbench = true;
                _round2GraphLogSeq = DebugLog.LatestSequence;
                panel.OpenStateMachine(_round2GraphPath);
                _round2Step = 1;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 1:
                if (!(panel.StateMachineGraphOpen && panel.StateMachineGraphDrawnFrames >= 2) && _frameCount < _round2PhaseAtFrame + 12) return;
                {
                    // T18：状态机页=「上：嵌入节点图（行为编辑）+ 下：精简状态区」；不再有独立「AI 状态机」浮窗。
                    bool embedded = panel.StateMachineGraphEmbedded;
                    bool geometryOk = panel.FsmGraphRegion is { } gr && panel.FsmStatusRegion is { } sr
                        && gr.Y < sr.Y && gr.Y + gr.Height <= sr.Y + 2f
                        && MathF.Abs(gr.X - sr.X) <= 4f && MathF.Abs(gr.Width - sr.Width) <= 4f
                        && gr.Width >= 300f && gr.Height >= 240f
                        && sr.Height >= 100f && sr.Height <= 220f && gr.Height > sr.Height;
                    bool openOk = panel.StateMachineGraphOpen && panel.StateMachineGraphDrawnFrames >= 2
                        && panel.StateMachineGraphFittedZoom is { } zoom && zoom >= 0.55f
                        && panel.StateMachineGraphNodeCount == 4 && panel.StateMachineGraphEdgeCount == 4 && panel.FsmEditorDrawn
                        && panel.StateMachineGraph != null && panel.StateMachineGraphPanel != null
                        && panel.CurrentStateMachine is { States.Count: 3, Transitions.Count: 4 } && embedded && geometryOk;
                    Round2Check("R2-45 AI 状态机图嵌入状态机页真实帧绘制（嵌入=true/绘制帧≥2/fit≥0.55/4 节点 4 连线/FSM 页已画）", openOk,
                        $"open={panel.StateMachineGraphOpen} embedded={embedded} frames={panel.StateMachineGraphDrawnFrames} zoom={panel.StateMachineGraphFittedZoom?.ToString("0.###") ?? "-"} nodes={panel.StateMachineGraphNodeCount} edges={panel.StateMachineGraphEdgeCount} fsmDrawn={panel.FsmEditorDrawn} tab={panel.ActiveTab}");
                    Round2Check("R2-46 状态机页为「上嵌入图 + 下精简状态区」：图在上/状态在下不重叠、状态区更矮(≤220)且已绘制、预览就绪、无旧表格",
                        panel.FsmEditorDrawn && panel.FsmCompactStatusDrawn && geometryOk && panel.StateMachinePreview != null && panel.ActiveTab == 2,
                        $"embedded={embedded} graph=[{panel.FsmGraphRegion?.X:0},{panel.FsmGraphRegion?.Y:0} {panel.FsmGraphRegion?.Width:0}x{panel.FsmGraphRegion?.Height:0}] status=[{panel.FsmStatusRegion?.X:0},{panel.FsmStatusRegion?.Y:0} {panel.FsmStatusRegion?.Width:0}x{panel.FsmStatusRegion?.Height:0}] compact={panel.FsmCompactStatusDrawn} preview={(panel.StateMachinePreview != null)} activeTab={panel.ActiveTab}");
                    GraphDocument? gdoc = panel.StateMachineGraph;
                    if (gdoc != null)
                    {
                        GraphNode? nPatrol = gdoc.Nodes.FirstOrDefault(n => n.Title == "Patrol" && n.Kind == AIStateMachineGraphHost.KindState);
                        GraphNode? nChase = gdoc.Nodes.FirstOrDefault(n => n.Title == "Chase" && n.Kind == AIStateMachineGraphHost.KindState);
                        GraphNode? nAttack = gdoc.Nodes.FirstOrDefault(n => n.Title == "Attack" && n.Kind == AIStateMachineGraphHost.KindState);
                        GraphNode? nAny = gdoc.Nodes.FirstOrDefault(n => n.Kind == AIStateMachineGraphHost.KindAnyState);
                        GraphEdge? ePatrolChase = gdoc.Edges.FirstOrDefault(e => gdoc.FindNode(e.FromNode)?.Title == "Patrol" && gdoc.FindNode(e.ToNode)?.Title == "Chase");
                        if (nPatrol != null) { nPatrol.X = 140f; nPatrol.Y = 90f; }
                        if (nChase != null) { nChase.X = 360f; nChase.Y = 100f; }
                        if (nAttack != null) { nAttack.X = 560f; nAttack.Y = -20f; }
                        if (nAny != null) { nAny.X = 10f; nAny.Y = -30f; }
                        if (ePatrolChase != null)
                        {
                            ePatrolChase.Payload = GraphParamStore.SetNumber(ePatrolChase.Payload, AIStateMachineGraphHost.KeyPriority, 7);
                            ePatrolChase.Payload = GraphParamStore.Set(ePatrolChase.Payload, AIStateMachineGraphHost.KeyLogic, "Any");
                        }
                        panel.StateMachineGraphPanel?.MarkDirty();
                    }
                }
                _round2Step = 2;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 2:
                if (_frameCount < _round2PhaseAtFrame + 2) return;
                {
                    var syncWarnings = new List<string>();
                    bool synced = panel.SyncStateMachineFromGraph(syncWarnings);
                    AIStateTransitionDefinition? edited = panel.CurrentStateMachine?.Transitions.FirstOrDefault(t => !t.IsAnyState && t.From == "Patrol" && t.To == "Chase");
                    Vector2 lp = default;
                    bool modelOk = synced && syncWarnings.Count == 0 && edited != null && edited.Priority == 7 && edited.Logic == AIConditionLogic.Any
                        && panel.CurrentStateMachine != null && panel.CurrentStateMachine.Layout.TryGetValue("Patrol", out lp)
                        && MathF.Abs(lp.X - 140f) < 0.01f && MathF.Abs(lp.Y - 90f) < 0.01f;
                    Round2Check("R2-47 图改动同步回模型（Patrol→Chase 优先级 7 / 逻辑 Any；layout 140,90；无同步告警）", modelOk,
                        $"synced={synced} warnings={syncWarnings.Count} priority={(edited?.Priority.ToString() ?? "-")} logic={(edited != null ? edited.Logic.ToString() : "-")} layout=({lp.X:0.#},{lp.Y:0.#})");
                    if (panel.StateMachineGraph is { } doc2 && panel.StateMachineGraphPanel is { } gp)
                    {
                        foreach (GraphEdge e2 in doc2.Edges) e2.IsSelected = false;
                        foreach (GraphNode n2 in doc2.Nodes) n2.IsSelected = false;
                        GraphEdge? condEdge = doc2.Edges.FirstOrDefault(e => doc2.FindNode(e.FromNode)?.Title == "Patrol" && doc2.FindNode(e.ToNode)?.Title == "Chase");
                        if (condEdge != null)
                        {
                            condEdge.IsSelected = true;
                            gp.SelfCheckSelectConditionRow(0);
                            gp.SelfCheckOpenConditionTypeDialog(condEdge);
                        }
                    }
                }
                _round2Step = 3;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 3:
                if (_frameCount < _round2PhaseAtFrame + 2) return;
                {
                    bool saved = panel.SaveActiveAsset();
                    var loadWarn = new List<string>();
                    AIStateMachine reloaded = AIStateMachineAssetIO.LoadFromFile(_round2GraphPath, loadWarn);
                    Vector2 lp0 = default, lp1 = default, lp2 = default, lpAny = default;
                    bool layoutOk = reloaded.TryGetLayout("Patrol", out lp0) && MathF.Abs(lp0.X - 140f) < 0.01f && MathF.Abs(lp0.Y - 90f) < 0.01f
                        && reloaded.TryGetLayout("Chase", out lp1) && MathF.Abs(lp1.X - 360f) < 0.01f && MathF.Abs(lp1.Y - 100f) < 0.01f
                        && reloaded.TryGetLayout("Attack", out lp2) && MathF.Abs(lp2.X - 560f) < 0.01f && MathF.Abs(lp2.Y + 20f) < 0.01f
                        && reloaded.TryGetLayout("*", out lpAny) && MathF.Abs(lpAny.X - 10f) < 0.01f && MathF.Abs(lpAny.Y + 30f) < 0.01f
                        && reloaded.Layout.Count == 4;
                    AIStateTransitionDefinition? eReloaded = reloaded.Transitions.FirstOrDefault(t => !t.IsAnyState && t.From == "Patrol" && t.To == "Chase");
                    bool modelRoundtrip = reloaded.States.Count == 3 && reloaded.Transitions.Count == 4 && reloaded.Parameters.Count == 2 && reloaded.InitialState == "Patrol"
                        && eReloaded != null && eReloaded.Priority == 7 && eReloaded.Logic == AIConditionLogic.Any && reloaded.Validate().Count == 0 && loadWarn.Count == 0;
                    Round2Check("R2-48 图编辑 → SaveActiveAsset 写回磁盘：模型字段（优先级/逻辑/初始/参数）+ layout 保留", saved && layoutOk && modelRoundtrip,
                        $"saved={saved} layout={reloaded.Layout.Count} Patrol=({lp0.X:0.#},{lp0.Y:0.#}) any=({lpAny.X:0.#},{lpAny.Y:0.#}) priority={(eReloaded?.Priority.ToString() ?? "-")} warnings={loadWarn.Count}");
                    var graphLogs = DebugLog.GetAll().Where(e => e.Sequence > _round2GraphLogSeq).Select(e => e.Message)
                        .Where(m => m.Contains("绘制异常", StringComparison.Ordinal)).ToList();
                    Round2Check("R2-49 图编辑器真实帧无绘制异常（含选中连线→条件行/类型对话框真帧）", graphLogs.Count == 0 && panel.StateMachineGraphDrawnFrames > 0,
                        $"logs={graphLogs.Count} drawnFrames={panel.StateMachineGraphDrawnFrames}" + (graphLogs.Count > 0 ? " first=" + graphLogs[0] : string.Empty));
                }
                _round2GraphFramesBeforeTabSwitch = panel.StateMachineGraphDrawnFrames;
                panel.SelfCheckForceTab(0);
                _round2Step = 4;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 4:
                // 切页首帧可能还画了一帧旧页签（ImGui SetSelected 生效时序）；先等导航页稳定，再比较连续两帧绘制计数。
                if (_round2GraphNavFrames < 0)
                {
                    _round2GraphNavFrames = panel.StateMachineGraphDrawnFrames;
                    _round2PhaseAtFrame = _frameCount;
                    return;
                }
                if (_frameCount < _round2PhaseAtFrame + 2) return;
                Round2Check("R2-4A 切到导航页 → 嵌入图随页签隐藏（graphOpen=false、绘制帧不增；图文档保留）",
                    panel.ActiveTab == 0 && !panel.StateMachineGraphOpen && panel.StateMachineGraphDrawnFrames == _round2GraphNavFrames
                    && panel.StateMachineGraph is { Nodes.Count: 4, Edges.Count: 4 },
                    $"activeTab={panel.ActiveTab} graphOpen={panel.StateMachineGraphOpen} frames={panel.StateMachineGraphDrawnFrames}（导航稳定帧 {_round2GraphNavFrames}；切前 {_round2GraphFramesBeforeTabSwitch}）");
                _round2GraphNavFrames = -1;
                panel.SelfCheckForceTab(2);
                _round2Step = 5;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 5:
                if (_frameCount < _round2PhaseAtFrame + 2) return;
                Round2Check("R2-4A2 切回状态机页 → 嵌入图恢复绘制（图/布局保留；上/下区域与精简状态区恢复）",
                    panel.ActiveTab == 2 && panel.StateMachineGraphOpen && panel.StateMachineGraphDrawnFrames > _round2GraphFramesBeforeTabSwitch
                    && panel.FsmGraphRegion != null && panel.FsmStatusRegion != null && panel.FsmCompactStatusDrawn
                    && panel.CurrentStateMachine is { } restoredMachine && restoredMachine.Layout.Count == 4,
                    $"activeTab={panel.ActiveTab} graphOpen={panel.StateMachineGraphOpen} frames={panel.StateMachineGraphDrawnFrames}（切前 {_round2GraphFramesBeforeTabSwitch}） layout={(panel.CurrentStateMachine?.Layout.Count ?? -1)}");
                // 模拟菜单/窗口 X 关闭（EditorUi 的菜单/关闭路径先清 Flags 再 Close；X 关闭在 Draw 内同帧清 Flags）
                Flags.ShowAIWorkbench = false;
                panel.Close();
                Round2Check("R2-4B 关闭工作台 → 嵌入图状态同步关闭（IsOpen/GraphOpen 立即 false）", !panel.StateMachineGraphOpen && !panel.IsOpen,
                    $"graphOpen={panel.StateMachineGraphOpen} panelOpen={panel.IsOpen}");
                _round2Step = 6;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 6:
                if (_frameCount < _round2PhaseAtFrame + 2) return;
                Round2Check("R2-4C 关闭后下一帧不重开（Flags.ShowAIWorkbench=false；嵌入图/面板保持关闭）",
                    !panel.StateMachineGraphOpen && !panel.IsOpen && !Flags.ShowAIWorkbench,
                    $"graphOpen={panel.StateMachineGraphOpen} panelOpen={panel.IsOpen} flag={Flags.ShowAIWorkbench}");
                Round2Advance(5);
                return;
        }
    }

    // ==================== 异步：T13 F6 运行时 AI 叠加 ====================

    private void Round2RuntimeOverlayPhase()
    {
        switch (_round2Step)
        {
            case 0:
                _round2SavedProject = Project;
                _round2BeforeTab = ActiveTab;
                _round2SavedSelectedGuid = SelectedNodeGuid;
                _round2SavedShowAIDebug = Flags.ShowAIDebug;
                if (!EnsureRound2RuntimeProject())
                {
                    Round2Check("R2-50 F6 运行时叠加（独立临时工程）", false, "运行时临时工程创建失败");
                    Round2Advance(90);
                    return;
                }
                Project = _round2RuntimeProject!;
                RefreshCatalog();
                _round2RuntimeTab = OpenSceneTab(_round2RuntimeScenePath, focus: true);
                SelectedNodeGuid = _round2RuntimeEnemyGuid;
                Flags.ShowAIDebug = true;
                AIOverlay.ResetRuntimeStats();
                StartPlay();
                Round2Check("R2-50 F6 StartPlay 进入播放态（独立临时工程；编辑场景保留）", IsPlaying && _playSceneStack != null && EditScene == null,
                    $"IsPlaying={IsPlaying} playStack={(_playSceneStack != null)} editScene={(EditScene != null)} activeTab={(ActiveTab != null)}");
                _round2Step = 1;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 1:
                {
                    bool ready = AIOverlay.RuntimeDrawFrames >= 2 && AIOverlay.RuntimeNodesDrawn >= 1 && AIOverlay.RuntimePathsDrawn >= 1
                        && AIOverlay.RuntimeChaseDrawn >= 1 && AIOverlay.RuntimePerceptionDrawn >= 1 && AIOverlay.RuntimeStateMachineDrawn >= 1;
                    if (!ready && _frameCount < _round2PhaseAtFrame + 18) return;
                    int frames = AIOverlay.RuntimeDrawFrames;
                    bool selOk = frames >= 2 && AIOverlay.RuntimeNodesDrawn == 1 && !AIOverlay.RuntimeAutoAll && AIOverlay.RuntimeSelectedNodeName == "Enemy"
                        && AIOverlay.RuntimeDrawnNodeNames.Contains("Enemy");
                    Round2Check("R2-51 F6 运行时叠加真实绘制：选中 Enemy → 仅 Enemy（DrawFrames≥2、NodesDrawn=1、AutoAll=false）", selOk,
                        $"frames={frames} nodes={AIOverlay.RuntimeNodesDrawn} autoAll={AIOverlay.RuntimeAutoAll} selected={AIOverlay.RuntimeSelectedNodeName ?? "-"} names=[{string.Join(",", AIOverlay.RuntimeDrawnNodeNames)}]");
                    bool drawOk = AIOverlay.RuntimePathsDrawn >= 1 && AIOverlay.RuntimeChaseDrawn == 1 && AIOverlay.RuntimePerceptionDrawn == 1
                        && AIOverlay.RuntimeStateMachineDrawn == 1 && AIOverlay.RuntimeGridsDrawn == 1;
                    Round2Check("R2-52 F6 运行时真实路径 + 追击/感知/状态机绘制（paths≥1、chase/perception/fsm=1、同网格只画一次 grids=1）", drawOk,
                        $"paths={AIOverlay.RuntimePathsDrawn} chase={AIOverlay.RuntimeChaseDrawn} perception={AIOverlay.RuntimePerceptionDrawn} fsm={AIOverlay.RuntimeStateMachineDrawn} grids={AIOverlay.RuntimeGridsDrawn} see={AIOverlay.RuntimeCanSeeCount} hear={AIOverlay.RuntimeCanHearCount}");
                    string? badge = AIOverlay.LastRuntimeStateBadge;
                    string? chaseBadge = AIOverlay.LastRuntimeChaseBadge;
                    bool badgeOk = badge != null && badge.Contains("状态: Patrol", StringComparison.Ordinal)
                        && badge.Contains("targetVisible=false", StringComparison.Ordinal) && badge.Contains("targetDistance=0", StringComparison.Ordinal)
                        && badge.Contains("追击:", StringComparison.Ordinal)
                        && chaseBadge != null && chaseBadge.Contains("追击:", StringComparison.Ordinal) && chaseBadge.Contains("距离", StringComparison.Ordinal);
                    Round2Check("R2-53 运行时状态牌：当前状态 + 黑板值 + 追击模式/距离（真实运行态，非编辑态缓存）", badgeOk,
                        $"badge=[{badge ?? "null"}] chaseBadge=[{chaseBadge ?? "null"}]");
                    bool mapOk = EnumerateRuntimeAINodes().Count == 1 && FindRuntimeNode(_round2RuntimeEnemyGuid) is Node rtEnemy
                        && ReferenceEquals(rtEnemy, EnumerateRuntimeAINodes()[0]);
                    Round2Check("R2-54 运行场景枚举/映射：EnumerateRuntimeAINodes=1、FindRuntimeNode(Enemy) 命中", mapOk,
                        $"aiNodes={EnumerateRuntimeAINodes().Count} find={(FindRuntimeNode(_round2RuntimeEnemyGuid) != null)}");
                    _round2FramesBeforeOff = AIOverlay.RuntimeDrawFrames;
                    Flags.ShowAIDebug = false;
                    _round2Step = 2;
                    _round2PhaseAtFrame = _frameCount;
                    return;
                }
            case 2:
                if (_frameCount < _round2PhaseAtFrame + 2) return;
                Round2Check("R2-55 关闭 AI 调试：不再绘制（DrawFrames 不增、最近一帧清零、播放继续）",
                    AIOverlay.RuntimeDrawFrames == _round2FramesBeforeOff && AIOverlay.RuntimeNodesDrawn == 0 && !AIOverlay.RuntimeAutoAll
                    && AIOverlay.RuntimeSelectedNodeName == null && AIOverlay.LastRuntimeStateBadge == null && AIOverlay.LastRuntimeChaseBadge == null
                    && AIOverlay.RuntimePathsDrawn == 0 && AIOverlay.RuntimeGridsDrawn == 0 && IsPlaying,
                    $"frames={AIOverlay.RuntimeDrawFrames}（关闭前 {_round2FramesBeforeOff}） nodes={AIOverlay.RuntimeNodesDrawn} badge={(AIOverlay.LastRuntimeStateBadge ?? "null")} playing={IsPlaying}");
                Flags.ShowAIDebug = true;
                _round2FramesBeforeOff = AIOverlay.RuntimeDrawFrames;
                _round2Step = 3;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 3:
                if (AIOverlay.RuntimeDrawFrames < _round2FramesBeforeOff + 2 && _frameCount < _round2PhaseAtFrame + 12) return;
                Round2Check("R2-56 重新打开 AI 调试：下一帧恢复绘制（仅选中 Enemy；状态牌恢复）",
                    AIOverlay.RuntimeDrawFrames >= _round2FramesBeforeOff + 2 && AIOverlay.RuntimeNodesDrawn == 1
                    && !AIOverlay.RuntimeAutoAll && AIOverlay.RuntimeSelectedNodeName == "Enemy"
                    && AIOverlay.LastRuntimeStateBadge != null && AIOverlay.LastRuntimeStateBadge.Contains("状态: Patrol", StringComparison.Ordinal),
                    $"frames={AIOverlay.RuntimeDrawFrames}（前 {_round2FramesBeforeOff}） nodes={AIOverlay.RuntimeNodesDrawn} selected={AIOverlay.RuntimeSelectedNodeName ?? "-"}");
                SelectedNodeGuid = _round2RuntimePlayerGuid;
                _round2Step = 4;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 4:
                if (_frameCount < _round2PhaseAtFrame + 2) return;
                Round2Check("R2-57 选中非 AI 节点（Player）→ 全量回退（AutoAll=true、SelectedNodeName=null、仍画 Enemy）",
                    AIOverlay.RuntimeAutoAll && AIOverlay.RuntimeSelectedNodeName == null && AIOverlay.RuntimeNodesDrawn == 1
                    && AIOverlay.RuntimeDrawnNodeNames.Contains("Enemy") && AIOverlay.RuntimeDrawFrames > 0,
                    $"autoAll={AIOverlay.RuntimeAutoAll} selected={AIOverlay.RuntimeSelectedNodeName ?? "-"} nodes={AIOverlay.RuntimeNodesDrawn} names=[{string.Join(",", AIOverlay.RuntimeDrawnNodeNames)}]");
                SelectedNodeGuid = Guid.NewGuid();
                _round2Step = 5;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 5:
                if (_frameCount < _round2PhaseAtFrame + 2) return;
                Round2Check("R2-58 选中运行场景中不存在的 Guid → 安全全量回退",
                    AIOverlay.RuntimeAutoAll && AIOverlay.RuntimeSelectedNodeName == null && AIOverlay.RuntimeNodesDrawn == 1
                    && AIOverlay.RuntimeDrawnNodeNames.Contains("Enemy"),
                    $"autoAll={AIOverlay.RuntimeAutoAll} nodes={AIOverlay.RuntimeNodesDrawn} names=[{string.Join(",", AIOverlay.RuntimeDrawnNodeNames)}]");
                SelectedNodeGuid = null;
                _round2Step = 6;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 6:
                if (_frameCount < _round2PhaseAtFrame + 2) return;
                Round2Check("R2-59 取消选中（null）→ 全量回退（AutoAll=true、仍画 Enemy）",
                    AIOverlay.RuntimeAutoAll && AIOverlay.RuntimeSelectedNodeName == null && AIOverlay.RuntimeNodesDrawn == 1
                    && AIOverlay.RuntimeDrawnNodeNames.Contains("Enemy"),
                    $"autoAll={AIOverlay.RuntimeAutoAll} nodes={AIOverlay.RuntimeNodesDrawn} names=[{string.Join(",", AIOverlay.RuntimeDrawnNodeNames)}]");
                SelectedNodeGuid = _round2RuntimeEnemyGuid;
                _round2Step = 7;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 7:
                if (_frameCount < _round2PhaseAtFrame + 2) return;
                Round2Check("R2-60 重新选中 Enemy → 仅选中绘制恢复（AutoAll=false、SelectedNodeName=Enemy）",
                    !AIOverlay.RuntimeAutoAll && AIOverlay.RuntimeSelectedNodeName == "Enemy" && AIOverlay.RuntimeNodesDrawn == 1,
                    $"autoAll={AIOverlay.RuntimeAutoAll} selected={AIOverlay.RuntimeSelectedNodeName ?? "-"} nodes={AIOverlay.RuntimeNodesDrawn}");
                int framesBeforeStop = AIOverlay.RuntimeDrawFrames;
                StopPlay();
                Round2Check("R2-61 StopPlay 退出播放态（IsPlaying=false）", !IsPlaying, $"IsPlaying={IsPlaying} framesBeforeStop={framesBeforeStop}");
                _round2FramesBeforeOff = framesBeforeStop;
                _round2Step = 8;
                _round2PhaseAtFrame = _frameCount;
                return;
            case 8:
                if (_frameCount < _round2PhaseAtFrame + 2) return;
                Round2Check("R2-62 退出 F6 后编辑态恢复（EditScene 就绪、播放栈释放、运行时统计保留）",
                    !IsPlaying && EditScene != null && _playSceneStack == null && AIOverlay.RuntimeDrawFrames >= _round2FramesBeforeOff,
                    $"playing={IsPlaying} editScene={(EditScene != null)} playStack={(_playSceneStack != null)} runtimeFrames={AIOverlay.RuntimeDrawFrames}（保留）");
                RestoreRound2RuntimeState();
                Round2Advance(6);
                return;
        }
    }

    /// <summary>F6 自检用独立临时工程：20×12 竞技场 + guard 状态机 + Enemy(3 AI 组件)/Player/相机场景（无脚本，黑板保持默认值）。</summary>
    private bool EnsureRound2RuntimeProject()
    {
        try
        {
            string root = Path.Combine(_round2Root, "runtime");
            string aiDir = Path.Combine(root, "Data", "Content", "ai");
            string scenesDir = Path.Combine(root, "Data", "Scenes");
            Directory.CreateDirectory(aiDir);
            Directory.CreateDirectory(scenesDir);
            string arenaPath = Path.Combine(aiDir, "arena.ainav");
            string guardPath = Path.Combine(aiDir, "guard.aifsm");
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
            var doc = new SceneDocument { Name = "Round2RuntimeScene" };
            EnsureMainCameraNode(doc);
            var playerData = new SceneNodeData { Name = "Player", Guid = Guid.NewGuid() };
            playerData.Components.Add(new SceneComponentData
            {
                Type = SceneComponentRegistry.DefaultKey(typeof(Transform)),
                Properties = new Dictionary<string, JsonElement?>
                {
                    ["Position"] = SceneAssetSerializer.ValueToJson(new Vector3(208f, -112f, 0f), typeof(Vector3)),
                },
            });
            doc.Root.Children.Add(playerData);
            var enemyData = new SceneNodeData { Name = "Enemy", Guid = Guid.NewGuid() };
            var enemyTransformProps = new Dictionary<string, JsonElement?>
            {
                ["Position"] = SceneAssetSerializer.ValueToJson(new Vector3(-240f, 112f, 0f), typeof(Vector3)),
            };
            try { enemyTransformProps["Rotation"] = SceneAssetSerializer.ValueToJson(new Quaternion(0f, 0f, -0.22975292f, 0.97324896f), typeof(Quaternion)); } catch { }
            enemyData.Components.Add(new SceneComponentData { Type = SceneComponentRegistry.DefaultKey(typeof(Transform)), Properties = enemyTransformProps });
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
            string scenePath = Path.Combine(scenesDir, "Round2RuntimeScene.scene.json");
            SceneAssetSerializer.SaveToFile(doc, scenePath);
            EditorProject proj = EditorProject.Create(root, "Round2Runtime");
            proj.Scenes.Add("Round2RuntimeScene.scene.json");
            proj.EntryScene = "Round2RuntimeScene.scene.json";
            proj.Save();
            _round2RuntimeProject = proj;
            _round2RuntimeScenePath = scenePath;
            _round2RuntimeEnemyGuid = enemyData.Guid;
            _round2RuntimePlayerGuid = playerData.Guid;
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine("[SelfCheck] R2 运行时临时工程创建失败：" + ex);
            return false;
        }
    }

    /// <summary>F6 自检收尾：关闭临时场景标签、还原选中/工程/调试开关（临时工程目录由收尾阶段删除）。</summary>
    private void RestoreRound2RuntimeState()
    {
        try
        {
            if (_round2BeforeTab != null && Tabs.Contains(_round2BeforeTab)) ActivateTab(_round2BeforeTab);
            if (_round2RuntimeTab != null) { CloseTab(_round2RuntimeTab, guard: false); _round2RuntimeTab = null; }
            Project = _round2SavedProject;
            SelectedNodeGuid = _round2SavedSelectedGuid;
            Flags.ShowAIDebug = _round2SavedShowAIDebug;
        }
        catch (Exception ex)
        {
            Round2Check("R2 运行时状态还原", false, ex.GetType().Name + ": " + ex.Message);
        }
    }

    // ==================== 异步：T16 新建项目向导 / 已有工程模块设置（真实帧） ====================

    private const string Round2WizardProjectName = "WizardProbe";

    private static string? Round2ReadTextOrNull(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch { return null; }
    }

    /// <summary>
    /// R2-63..R2-72：向导 / 模块设置窗口的真实帧阶段。
    /// <para>
    /// 这些窗口是「排他绘制」的（打开时 EditorUi.Draw 最前 return，不画底层编辑器）。
    /// 主自检在第 70 帧起还要给粒子编辑器/组合控件/GUI 编辑器等真实 Draw 冒烟出帧，
    /// 因此本阶段在运行时叠加阶段结束后（约第 54 帧）立刻开始，并在第 ~64 帧前关闭全部窗口；
    /// 之后只等待，直到最终第 90 帧再做一次「真实创建 + 模块保存」测试（见 <see cref="Round2WizardFinalPhase"/>）。
    /// </para>
    /// </summary>
    private void Round2WizardPhase()
    {
        if (_ui == null)
        {
            Round2Check("R2-63 新建项目向导真实帧（打开/步进/取消）", false, "EditorUi 不可用");
            Round2Advance(90);
            return;
        }
        switch (_round2Step)
        {
            case 0:
            {
                if (Project == null)
                {
                    Round2Check("R2-63 新建项目向导真实帧（打开/步进/取消）", false, "无当前工程（无法验证向导不改 Project）");
                    Round2Advance(90);
                    return;
                }
                _round2WizardSavedProject = Project;
                _round2WizardRoot = Path.Combine(_round2Root, "wizard", Round2WizardProjectName);
                try
                {
                    if (Directory.Exists(_round2WizardRoot)) Directory.Delete(_round2WizardRoot, true);
                    Directory.CreateDirectory(_round2WizardRoot); // 测试用「已存在的空目录」（非校验器创建）
                }
                catch { }
                _round2WizardDrawnBefore = _ui.NewProjectWizardDrawnFrames;
                IReadOnlyList<int> byStep = _ui.NewProjectWizardDrawnFramesByStep;
                _round2WizardStep1Before = byStep.Count > 1 ? byStep[1] : 0;
                _round2WizardStep2Before = byStep.Count > 2 ? byStep[2] : 0;
                _ui.OpenNewProjectWizardForSelfCheck();
                Console.WriteLine($"[SelfCheck] R2 向导/模块设置真实帧阶段：开始 frame={_frameCount}（须在 70 帧粒子/组合控件/GUI 冒烟前关闭窗口）");
                _round2Step = 1;
                _round2PhaseAtFrame = _frameCount;
                return;
            }
            case 1:
            {
                bool drawn = _ui.NewProjectWizardOpen && _ui.NewProjectWizardDrawnFrames > _round2WizardDrawnBefore;
                if (!drawn && _frameCount < _round2PhaseAtFrame + 10) return;
                bool ok = drawn && _ui.NewProjectWizardStep == 0 && _ui.NewProjectWizardLastDrawnStep == 0
                    && !_ui.NewProjectWizardNextEnabled;
                Round2Check("R2-63 向导真实帧打开：Step=Info / LastDrawnStep=0 / DrawnFrames 增长 / 空草稿 Next 禁用", ok,
                    $"open={_ui.NewProjectWizardOpen} step={_ui.NewProjectWizardStep} lastDrawn={_ui.NewProjectWizardLastDrawnStep} " +
                    $"drawn+={_ui.NewProjectWizardDrawnFrames - _round2WizardDrawnBefore} next={_ui.NewProjectWizardNextEnabled}");
                if (!drawn)
                {
                    _ui.CloseNewProjectWizardForSelfCheck();
                    Round2Advance(90);
                    return;
                }
                _ui.WizardDialog.Draft.Name = Round2WizardProjectName;
                _ui.WizardDialog.Draft.RootPath = _round2WizardRoot;
                _ui.WizardDialog.Draft.ClearMessages();
                _round2Step = 2;
                _round2PhaseAtFrame = _frameCount;
                return;
            }
            case 2:
            {
                if (_frameCount < _round2PhaseAtFrame + 1) return;
                bool nextEnabled = _ui.NewProjectWizardOpen && _ui.NewProjectWizardStep == 0 && _ui.NewProjectWizardNextEnabled;
                bool advanced = nextEnabled && _ui.WizardDialog.SelfCheckNext();
                bool ok = advanced && _ui.NewProjectWizardStep == 1;
                Round2Check("R2-64 向导 Step1（有效名称 + 临时空目录）真实帧后 Next 启用 → SelfCheckNext 进入 Step2 Modules", ok,
                    $"open={_ui.NewProjectWizardOpen} nextEnabled={nextEnabled} advanced={advanced} step={_ui.NewProjectWizardStep}");
                if (!ok)
                {
                    _ui.CloseNewProjectWizardForSelfCheck();
                    Round2Advance(90);
                    return;
                }
                _round2Step = 3;
                _round2PhaseAtFrame = _frameCount;
                return;
            }
            case 3:
            {
                IReadOnlyList<int> byStep = _ui.NewProjectWizardDrawnFramesByStep;
                bool drawn = _ui.NewProjectWizardOpen && _ui.NewProjectWizardStep == 1
                    && byStep.Count > 1 && byStep[1] > _round2WizardStep1Before;
                if (!drawn && _frameCount < _round2PhaseAtFrame + 10) return;
                if (!drawn)
                {
                    Round2Check("R2-65 向导 Step2 模块真实帧：必要模块锁定 + 依赖闭包/级联 + Next → Confirm", false,
                        $"open={_ui.NewProjectWizardOpen} step={_ui.NewProjectWizardStep} drawn1+={(byStep.Count > 1 ? byStep[1] - _round2WizardStep1Before : -1)}");
                    _ui.CloseNewProjectWizardForSelfCheck();
                    Round2Advance(90);
                    return;
                }
                ModuleSelectionDraft modules = _ui.WizardDialog.Draft.Modules;
                bool requiredLocked = true;
                string lockFail = string.Empty;
                foreach (string requiredId in EngineModuleCatalog.RequiredIds)
                {
                    bool rejected = !modules.TrySetEnabled(requiredId, false, out string lockError);
                    if (!modules.IsRequired(requiredId) || !modules.IsEnabled(requiredId) || !rejected)
                    {
                        requiredLocked = false;
                        lockFail += $"{requiredId}(req={modules.IsRequired(requiredId)},on={modules.IsEnabled(requiredId)},rejected={rejected},err={lockError});";
                    }
                }
                bool tilemapClosure = modules.TrySetEnabled("tilemap", true, out _)
                    && modules.IsEnabled("physics") && modules.IsEnabled("triggers") && modules.IsEnabled("tilemap")
                    && modules.Validate(out _);
                // 反向：关闭「被依赖的」tilemap 不应误关它依赖的 physics/triggers（只关依赖者）。
                bool tilemapOffKeepsDeps = modules.TrySetEnabled("tilemap", false, out _)
                    && !modules.IsEnabled("tilemap") && modules.IsEnabled("physics") && modules.IsEnabled("triggers")
                    && modules.Validate(out _);
                modules.TrySetEnabled("tilemap", true, out _);
                bool saveClosure = modules.TrySetEnabled("save", true, out _)
                    && modules.IsEnabled("audio") && modules.IsEnabled("animation") && modules.IsEnabled("particles")
                    && modules.IsEnabled("physics") && modules.IsEnabled("tilemap") && modules.IsEnabled("triggers")
                    && modules.Validate(out _);
                bool cascadeOk = modules.TrySetEnabled("physics", false, out _)
                    && !modules.IsEnabled("physics") && !modules.IsEnabled("tilemap") && !modules.IsEnabled("save")
                    && modules.IsEnabled("triggers") && modules.Validate(out _);
                modules.ApplyPreset(NewProjectWizardRules.PresetRequired);
                modules.TrySetEnabled("tilemap", true, out _);
                IReadOnlyList<string> expected = EngineModuleCatalog.ResolveEnabled(new[] { "tilemap" });
                bool selectedOk = modules.EnabledModules.SequenceEqual(expected);
                bool nextOk = _ui.WizardDialog.SelfCheckNext();
                bool stepOk = nextOk && _ui.NewProjectWizardStep == 2;
                bool ok = requiredLocked && tilemapClosure && tilemapOffKeepsDeps && saveClosure && cascadeOk && selectedOk && stepOk;
                Round2Check("R2-65 向导 Step2 模块真实帧：必要模块锁定 + 依赖闭包/级联 + Next → Confirm", ok,
                    $"drawn1+={byStep[1] - _round2WizardStep1Before} reqLocked={requiredLocked} tilemap={tilemapClosure} tilemapOffKeepsDeps={tilemapOffKeepsDeps} saveClosure={saveClosure} cascade={cascadeOk} " +
                    $"selected=[{string.Join(",", modules.EnabledModules)}] next={nextOk} step={_ui.NewProjectWizardStep}" +
                    (lockFail.Length > 0 ? " lockFail=" + lockFail : string.Empty));
                if (!stepOk)
                {
                    _ui.CloseNewProjectWizardForSelfCheck();
                    Round2Advance(90);
                    return;
                }
                _round2Step = 4;
                _round2PhaseAtFrame = _frameCount;
                return;
            }
            case 4:
            {
                IReadOnlyList<int> byStep = _ui.NewProjectWizardDrawnFramesByStep;
                bool drawn = _ui.NewProjectWizardOpen && _ui.NewProjectWizardStep == 2
                    && byStep.Count > 2 && byStep[2] > _round2WizardStep2Before;
                if (!drawn && _frameCount < _round2PhaseAtFrame + 10) return;
                if (!drawn)
                {
                    Round2Check("R2-66 向导 Step3 确认真实帧：CreateEnabled=true + 启用模块与 Step2 一致", false,
                        $"open={_ui.NewProjectWizardOpen} step={_ui.NewProjectWizardStep} drawn2+={(byStep.Count > 2 ? byStep[2] - _round2WizardStep2Before : -1)}");
                    _ui.CloseNewProjectWizardForSelfCheck();
                    Round2Advance(90);
                    return;
                }
                IReadOnlyList<string> expected = EngineModuleCatalog.ResolveEnabled(new[] { "tilemap" });
                bool selectedOk = _ui.NewProjectWizardEnabledModules.SequenceEqual(expected);
                bool createEnabled = _ui.NewProjectWizardCreateEnabled;
                Round2Check("R2-66 向导 Step3 确认真实帧：CreateEnabled=true + 启用模块与 Step2 一致", createEnabled && selectedOk,
                    $"drawn2+={byStep[2] - _round2WizardStep2Before} createEnabled={createEnabled} modules=[{string.Join(",", _ui.NewProjectWizardEnabledModules)}]");
                try
                {
                    Directory.CreateDirectory(_round2WizardRoot);
                    File.WriteAllText(Path.Combine(_round2WizardRoot, "wizard_sentinel.txt"), "x");
                }
                catch (Exception ex)
                {
                    Round2Check("R2-67 向导真实帧期间向根目录写入占位文件", false, ex.GetType().Name + ": " + ex.Message);
                }
                _round2Step = 5;
                _round2PhaseAtFrame = _frameCount;
                return;
            }
            case 5:
            {
                if (_frameCount < _round2PhaseAtFrame + 1) return;
                string sentinel = Path.Combine(_round2WizardRoot, "wizard_sentinel.txt");
                bool present = File.Exists(sentinel);
                bool disabled = _ui.NewProjectWizardOpen && _ui.NewProjectWizardStep == 2
                    && present && !_ui.NewProjectWizardCreateEnabled;
                Round2Check("R2-67 向导真实帧期间根目录出现文件 → CreateEnabled=false（拒绝创建，不写盘）", disabled,
                    $"open={_ui.NewProjectWizardOpen} step={_ui.NewProjectWizardStep} sentinel={present} createEnabled={_ui.NewProjectWizardCreateEnabled}");
                try { File.Delete(sentinel); } catch { }
                _round2Step = 6;
                _round2PhaseAtFrame = _frameCount;
                return;
            }
            case 6:
            {
                if (_frameCount < _round2PhaseAtFrame + 1) return;
                bool createEnabled = _ui.NewProjectWizardOpen && _ui.NewProjectWizardStep == 2 && _ui.NewProjectWizardCreateEnabled;
                string candidateProjectFile = Path.Combine(_round2WizardRoot, Round2WizardProjectName + EditorProject.FileExtension);
                bool noWrite = !File.Exists(candidateProjectFile)
                    && Directory.Exists(_round2WizardRoot) && !Directory.EnumerateFileSystemEntries(_round2WizardRoot).Any();
                bool sameProject = ReferenceEquals(Project, _round2WizardSavedProject);
                _round2WizardClosedDrawn = _ui.NewProjectWizardDrawnFrames;
                _ui.CloseNewProjectWizardForSelfCheck();
                bool closed = !_ui.NewProjectWizardOpen;
                Round2Check("R2-68 删除占位文件 → CreateEnabled 恢复；取消向导（属性立即 false），无 .smgproj 落盘、Project 未变", createEnabled && noWrite && sameProject && closed,
                    $"createEnabled={createEnabled} noWrite={noWrite} sameProject={sameProject} closed={closed}");
                _round2Step = 7;
                _round2PhaseAtFrame = _frameCount;
                return;
            }
            case 7:
            {
                if (_frameCount < _round2PhaseAtFrame + 1) return;
                bool noRedraw = !_ui.NewProjectWizardOpen && _ui.NewProjectWizardDrawnFrames == _round2WizardClosedDrawn;
                bool sameProject = ReferenceEquals(Project, _round2WizardSavedProject);
                string candidateProjectFile = Path.Combine(_round2WizardRoot, Round2WizardProjectName + EditorProject.FileExtension);
                bool stillClean = !File.Exists(candidateProjectFile)
                    && Directory.Exists(_round2WizardRoot) && !Directory.EnumerateFileSystemEntries(_round2WizardRoot).Any();
                Round2Check("R2-69 取消向导下一帧不再绘制（DrawnFrames 不增）；根目录仍空、无 .smgproj、Project 未变", noRedraw && sameProject && stillClean,
                    $"open={_ui.NewProjectWizardOpen} drawn+={(_ui.NewProjectWizardDrawnFrames - _round2WizardClosedDrawn)} sameProject={sameProject} stillClean={stillClean}");
                // —— 已有工程模块设置窗口：改选（关 physics 级联关闭 tilemap）然后取消，不改 Project/文件 ——
                EditorProject current = Project!;
                _round2ModulesProjectFile = Path.Combine(current.RootPath, current.Name + EditorProject.FileExtension);
                _round2ModulesScriptFile = Path.Combine(current.RootPath, "CSharpProject-NET8.0", current.Name + ".Scripts.csproj");
                _round2ModulesRawBefore = current.EnabledModules == null ? null : new List<string>(current.EnabledModules);
                _round2ModulesEffectiveBefore = current.GetEnabledModules().ToList();
                _round2ModulesProjectTextBefore = Round2ReadTextOrNull(_round2ModulesProjectFile);
                _round2ModulesScriptTextBefore = Round2ReadTextOrNull(_round2ModulesScriptFile);
                _round2ModulesBefore = _ui.ProjectModulesDialogDrawnFrames;
                _ui.OpenProjectModulesDialogForSelfCheck(new[] { "physics", "tilemap" });
                _round2Step = 8;
                _round2PhaseAtFrame = _frameCount;
                return;
            }
            case 8:
            {
                bool drawn = _ui.ProjectModulesDialogOpen && _ui.ProjectModulesDialogDrawnFrames > _round2ModulesBefore;
                if (!drawn && _frameCount < _round2PhaseAtFrame + 10) return;
                if (!drawn)
                {
                    Round2Check("R2-70 已有工程模块设置窗口真实帧：打开 + 必要模块锁定 + 改选级联", false,
                        $"open={_ui.ProjectModulesDialogOpen} drawn+={_ui.ProjectModulesDialogDrawnFrames - _round2ModulesBefore}");
                    _ui.CloseProjectModulesDialogForSelfCheck();
                    Round2Advance(90);
                    return;
                }
                ModuleSelectionDraft selection = _ui.ModulesDialog.Selection;
                bool requiredLocked = selection.IsRequired("rendering") && selection.IsEnabled("rendering")
                    && !selection.TrySetEnabled("rendering", false, out _);
                bool loaded = selection.IsEnabled("physics") && selection.IsEnabled("triggers") && selection.IsEnabled("tilemap")
                    && selection.Validate(out _);
                bool toggle = selection.TrySetEnabled("physics", false, out _);
                bool cascadeOk = toggle && !selection.IsEnabled("physics") && !selection.IsEnabled("tilemap")
                    && selection.IsEnabled("triggers") && selection.Validate(out _);
                _round2ModulesAfterModifyDrawn = _ui.ProjectModulesDialogDrawnFrames;
                Round2Check("R2-70 已有工程模块设置窗口真实帧：打开 DrawnFrames 增长 + 必要模块锁定 + 关 physics 级联关闭 tilemap（triggers 保留）",
                    requiredLocked && loaded && cascadeOk,
                    $"drawn+={_ui.ProjectModulesDialogDrawnFrames - _round2ModulesBefore} reqLocked={requiredLocked} loaded={loaded} toggle={toggle} cascade={cascadeOk} selected=[{string.Join(",", selection.EnabledModules)}]");
                _round2Step = 9;
                _round2PhaseAtFrame = _frameCount;
                return;
            }
            case 9:
            {
                if (_frameCount < _round2PhaseAtFrame + 1) return;
                bool redrawn = _ui.ProjectModulesDialogOpen && _ui.ProjectModulesDialogDrawnFrames > _round2ModulesAfterModifyDrawn;
                ModuleSelectionDraft selection = _ui.ModulesDialog.Selection;
                bool cascadeState = !selection.IsEnabled("physics") && !selection.IsEnabled("tilemap") && selection.IsEnabled("triggers");
                _round2ModulesClosedDrawn = _ui.ProjectModulesDialogDrawnFrames;
                _ui.CloseProjectModulesDialogForSelfCheck();
                bool closed = !_ui.ProjectModulesDialogOpen;
                Round2Check("R2-71 模块设置改选后真实帧重绘 + 取消关闭（属性立即 false）", redrawn && cascadeState && closed,
                    $"redrawn={redrawn} cascadeState={cascadeState} closed={closed} drawn+={(_ui.ProjectModulesDialogDrawnFrames - _round2ModulesAfterModifyDrawn)}");
                _round2Step = 10;
                _round2PhaseAtFrame = _frameCount;
                return;
            }
            case 10:
            {
                if (_frameCount < _round2PhaseAtFrame + 1) return;
                bool noRedraw = !_ui.ProjectModulesDialogOpen && _ui.ProjectModulesDialogDrawnFrames == _round2ModulesClosedDrawn;
                EditorProject? current = Project;
                bool sameProject = ReferenceEquals(current, _round2WizardSavedProject);
                bool rawSame = current != null && (
                    (current.EnabledModules == null && _round2ModulesRawBefore == null)
                    || (current.EnabledModules != null && _round2ModulesRawBefore != null && current.EnabledModules.SequenceEqual(_round2ModulesRawBefore)));
                bool effectiveSame = current != null && current.GetEnabledModules().SequenceEqual(_round2ModulesEffectiveBefore);
                bool fileSame = Round2ReadTextOrNull(_round2ModulesProjectFile) == _round2ModulesProjectTextBefore;
                bool scriptSame = Round2ReadTextOrNull(_round2ModulesScriptFile) == _round2ModulesScriptTextBefore;
                Round2Check("R2-72 模块设置取消无残留：关闭后不再绘制；Project/EnabledModules/.smgproj/脚本 csproj 均未改",
                    noRedraw && sameProject && rawSame && effectiveSame && fileSame && scriptSame,
                    $"open={_ui.ProjectModulesDialogOpen} noRedraw={noRedraw} sameProject={sameProject} rawSame={rawSame} effectiveSame={effectiveSame} smgprojSame={fileSame} csprojSame={scriptSame}");
                Console.WriteLine($"[SelfCheck] R2 向导/模块设置真实帧阶段：向导与模块窗口均已关闭 frame={_frameCount}；等待最终帧做真实创建");
                _round2Step = 11;
                _round2PhaseAtFrame = _frameCount;
                return;
            }
            case 11:
            {
                int finalFrame = _options.SmokeFrames > 0 ? _options.SmokeFrames : 90;
                if (_frameCount < finalFrame) return;
                Round2WizardFinalPhase();
                return;
            }
            default:
                Round2Advance(90);
                return;
        }
    }

    /// <summary>
    /// 最终帧（_frameCount == SmokeFrames）才真实创建工程：
    /// 主自检在 74~90 帧还要对原工程场景/面板做断言，过早替换 Project 会破坏它们；
    /// 且 70 帧起有 UI 冒烟必须真实出帧，不能一直占着向导窗口。
    /// 本方法在最终 tick（主循环已调用 Exit 后仍会执行所有 Ticking 订阅）运行，
    /// 创建/断言/保存测试全部同步完成，然后清理并打印 ROUND2_ALL_PASS。
    /// </summary>
    private void Round2WizardFinalPhase()
    {
        Console.WriteLine($"[SelfCheck] R2 向导真实创建阶段：frame={_frameCount}（最终帧，主循环已请求退出；同步创建/断言/清理）");
        ForceInactiveRepaintForTest = _round2SavedForceRepaint;
        InactiveRepaintInterval = _round2SavedInactiveInterval;
        try
        {
            string root = _round2WizardRoot;
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            Directory.CreateDirectory(root);
            EditorProject? previousProject = Project;
            Func<string, bool>? previousOverride = UnsavedConfirmOverride;
            int recentBefore = RecentProjects.Count;
            UnsavedConfirmOverride = _ => true; // 模拟用户在「未保存的改动」里选择继续，不弹 WinForms 框
            try
            {
                _ui!.OpenNewProjectWizardForSelfCheck(Round2WizardProjectName, root, new[] { "tilemap" });
                bool stepInfo = _ui.WizardDialog.SelfCheckNext();
                bool stepModules = stepInfo && _ui.WizardDialog.SelfCheckNext();
                bool ready = stepModules && _ui.NewProjectWizardOpen && _ui.NewProjectWizardStep == 2 && _ui.NewProjectWizardCreateEnabled;
                ProjectCreateOutcome outcome = ProjectCreateOutcome.Failed;
                string error = string.Empty;
                if (ready) outcome = _ui.SelfCheckCreateNewProjectWizard(out error);
                bool created = outcome == ProjectCreateOutcome.Created && error.Length == 0;
                bool wizardClosed = !_ui.NewProjectWizardOpen;
                EditorProject? createdProject = created ? Project : null;
                bool projectSwitched = createdProject != null && !ReferenceEquals(createdProject, previousProject)
                    && createdProject.Name == Round2WizardProjectName
                    && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(createdProject.RootPath)),
                        Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), StringComparison.OrdinalIgnoreCase);
                IReadOnlyList<string> expectedModules = EngineModuleCatalog.ResolveEnabled(new[] { "tilemap" });
                bool modulesOk = createdProject != null && createdProject.EnabledModules != null
                    && createdProject.GetEnabledModules().SequenceEqual(expectedModules);
                bool notHome = !ShowHomePage;
                bool recentUnchanged = RecentProjects.Count == recentBefore; // IsSelfCheck：NotifyProjectOpened 不写最近列表
                string projectFile = Path.Combine(root, Round2WizardProjectName + EditorProject.FileExtension);
                bool projectFileExists = File.Exists(projectFile);
                bool jsonModulesOk = false;
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(projectFile));
                    jsonModulesOk = doc.RootElement.TryGetProperty("EnabledModules", out JsonElement arr)
                        && arr.ValueKind == JsonValueKind.Array
                        && arr.EnumerateArray().Select(e => e.GetString() ?? string.Empty).SequenceEqual(expectedModules)
                        && doc.RootElement.TryGetProperty("FormatVersion", out JsonElement fv) && fv.GetInt32() >= 2;
                }
                catch { }
                string scriptFile = Path.Combine(root, "CSharpProject-NET8.0", Round2WizardProjectName + ".Scripts.csproj");
                string scriptText = Round2ReadTextOrNull(scriptFile) ?? string.Empty;
                bool scriptOk = scriptText.Contains("<StoneEngineEnabledModules>rendering;script;resources;physics;triggers;tilemap</StoneEngineEnabledModules>", StringComparison.Ordinal)
                    && scriptText.Contains("StoneEngine.Tilemap.csproj", StringComparison.Ordinal)
                    && scriptText.Contains("StoneEngine.Physics.csproj", StringComparison.Ordinal)
                    && scriptText.Contains("StoneEngine.Triggers.csproj", StringComparison.Ordinal)
                    && !scriptText.Contains("StoneEngine.Audio.csproj", StringComparison.Ordinal)
                    && !scriptText.Contains("StoneEngine.GUI.csproj", StringComparison.Ordinal)
                    && !scriptText.Contains("StoneEngine.AI.csproj", StringComparison.Ordinal)
                    && !scriptText.Contains("StoneEngine.Save.csproj", StringComparison.Ordinal);
                bool sceneOk = createdProject != null
                    && File.Exists(Path.Combine(createdProject.ScenesDir, "MainScene.scene.json"))
                    && createdProject.EntryScene == "MainScene.scene.json"
                    && createdProject.Scenes.Contains("MainScene.scene.json");
                bool ok = ready && created && wizardClosed && projectSwitched && modulesOk && notHome && recentUnchanged
                    && projectFileExists && jsonModulesOk && scriptOk && sceneOk;
                Round2Check("R2-73 向导真实创建：Created + 关闭向导 + Project 切换 + .smgproj EnabledModules 持久化 + 脚本 csproj 按模块裁剪 + 默认 MainScene",
                    ok,
                    $"ready={ready} outcome={outcome} err={(error.Length > 0 ? error : "-")} closed={wizardClosed} switched={projectSwitched} " +
                    $"modules=[{(createdProject != null ? string.Join(",", createdProject.GetEnabledModules()) : "-")}] forProjectNull={createdProject == null} " +
                    $"jsonModules={jsonModulesOk} script={scriptOk} scene={sceneOk} notHome={notHome} recentUnchanged={recentUnchanged}");
                if (created && createdProject != null)
                {
                    // —— 已有工程模块保存路径（在刚创建的临时工程上验证）：写 EnabledModules → Save → 重建 csproj ——
                    List<string> reduced = EngineModuleCatalog.RequiredOnly().ToList();
                    bool saveOk = SaveProjectModules(reduced, out string saveError);
                    bool saveStateOk = saveOk && saveError.Length == 0 && createdProject.EnabledModules != null
                        && createdProject.GetEnabledModules().SequenceEqual(reduced);
                    string savedScriptText = Round2ReadTextOrNull(scriptFile) ?? string.Empty;
                    bool savedScriptOk = savedScriptText.Contains("<StoneEngineEnabledModules>rendering;script;resources</StoneEngineEnabledModules>", StringComparison.Ordinal)
                        && !savedScriptText.Contains("StoneEngine.Tilemap.csproj", StringComparison.Ordinal)
                        && !savedScriptText.Contains("StoneEngine.Physics.csproj", StringComparison.Ordinal)
                        && !savedScriptText.Contains("StoneEngine.Triggers.csproj", StringComparison.Ordinal);
                    bool savedJsonOk = false;
                    try
                    {
                        using JsonDocument d2 = JsonDocument.Parse(File.ReadAllText(projectFile));
                        savedJsonOk = d2.RootElement.TryGetProperty("EnabledModules", out JsonElement a2)
                            && a2.ValueKind == JsonValueKind.Array
                            && a2.EnumerateArray().Select(e => e.GetString() ?? string.Empty).SequenceEqual(reduced);
                    }
                    catch { }
                    // 非法集合（缺必要模块/依赖缺失）必须拒绝且不改 Project 状态。
                    List<string>? beforeBad = createdProject.EnabledModules == null ? null : new List<string>(createdProject.EnabledModules);
                    bool badRejected = !SaveProjectModules(new[] { "tilemap" }, out string badError) && badError.Length > 0;
                    bool unchangedAfterBad = createdProject.EnabledModules != null && beforeBad != null
                        && createdProject.EnabledModules.SequenceEqual(beforeBad);
                    bool saveAllOk = saveStateOk && savedScriptOk && savedJsonOk && badRejected && unchangedAfterBad;
                    Round2Check("R2-74 模块设置保存路径（临时工程）：EnabledModules → Save → 脚本 csproj 按新模块重建；非法集合被拒且不改状态",
                        saveAllOk,
                        $"save={saveOk} err={(saveError.Length > 0 ? saveError : "-")} modules=[{(createdProject.EnabledModules == null ? "-" : string.Join(",", createdProject.EnabledModules))}] " +
                        $"script={savedScriptOk} json={savedJsonOk} badRejected={badRejected} unchanged={unchangedAfterBad}");
                }
            }
            finally
            {
                UnsavedConfirmOverride = previousOverride;
            }
        }
        catch (Exception ex)
        {
            Round2Check("R2-73/74 向导最终真实创建/模块保存阶段异常", false, ex.GetType().Name + ": " + ex.Message);
        }
        Round2CleanupAndReport();
    }

    private void Round2FinishPhase()
    {
        if (_round2Step == 0)
        {
            ForceInactiveRepaintForTest = _round2SavedForceRepaint;
            InactiveRepaintInterval = _round2SavedInactiveInterval;
            _round2Step = 1;
            return;
        }
        Round2CleanupAndReport();
    }

    /// <summary>清理 Round2 临时目录、置 phase=-1；有失败项则抛异常，否则打印 ROUND2_ALL_PASS。</summary>
    private void Round2CleanupAndReport()
    {
        try { if (!string.IsNullOrEmpty(_round2Root) && Directory.Exists(_round2Root)) Directory.Delete(_round2Root, true); } catch { }
        _round2Phase = -1;
        if (_round2Failures.Count > 0)
            throw new InvalidOperationException("[SelfCheck] ROUND2 失败（" + _round2Failures.Count + " 项）：\n  - " + string.Join("\n  - ", _round2Failures));
        Console.WriteLine($"[SelfCheck] ROUND2_ALL_PASS（{_round2Pass} 项第二轮断言全部 PASS：UI 缩放 / 脚本模板 / AI 状态机图 / F6 运行时叠加 / 新建项目向导与模块设置 / 回归）");
    }
}
