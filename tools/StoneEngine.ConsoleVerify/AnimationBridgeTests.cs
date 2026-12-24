using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StoneEngine.Animation;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Skeletal;

namespace StoneEngine.ConsoleVerify;

/// <summary>
/// P3b：IAnimationClipHost + .asm 状态机驱动 SkeletonRenderer 的回归/正向验收（独立于 SKEL 断言段）。
/// 覆盖：SkeletonRenderer 宿主契约（track0 的 ClipStarted/Completed/LoopCompleted/ClipEventTriggered、
/// NormalizedTime/PlaybackSpeed/IsFading/IsReady/HasClip/CrossFade mixDuration）；仅挂 SkeletonRenderer 的节点
/// 被状态机驱动（初始状态/参数过渡/ExitTime/命名事件/循环完成/Loop 策略）；Animator 仍实现同一宿主接口。
/// </summary>
public static class AnimationBridgeVerification
{
    private const string BridgeJson = """
    {
      "format": "stone-skeleton", "version": 1,
      "skeleton": { "atlas": "Characters/bridge.atlas", "width": 32, "height": 32, "fps": 30 },
      "bones": [ { "name": "root" }, { "name": "arm", "parent": "root", "x": 10, "y": 10, "length": 20 } ],
      "slots": [ { "name": "body", "bone": "root", "attachment": "body", "blend": "normal" } ],
      "skins": [ { "name": "default", "attachments": { "body": { "body": { "type": "region", "path": "body", "x": 0, "y": 0, "width": 16, "height": 16 } } } } ],
      "events": { "OnStep": { "int": 0, "float": 0, "string": "" } },
      "animations": {
        "Idle": { "bones": { "arm": { "rotate": [ { "time": 0, "value": 0 }, { "time": 0.5, "value": 10 }, { "time": 1.0, "value": 0 } ] } } },
        "Run": { "bones": { "arm": { "rotate": [ { "time": 0, "value": 0 }, { "time": 0.4, "value": 30 }, { "time": 0.8, "value": 0 } ] } },
                 "events": [ { "time": 0.2, "name": "OnStep" } ] },
        "Attack": { "bones": { "arm": { "rotate": [ { "time": 0, "value": 60 }, { "time": 0.3, "value": 0 } ] } } }
      }
    }
    """;

    private static SkeletonData NewData() => SkeletonJsonReader.Parse(BridgeJson, "bridge.skel", "Characters/bridge");

    private static GameTime Frame(double dt = 1.0 / 60.0)
        => new GameTime(TimeSpan.FromSeconds(dt), TimeSpan.FromSeconds(dt));

    public static void Run(Action<bool, string, string> check)
    {
        HostLifecycleChecks(check);
        StateMachineTransitionChecks(check);
        StateMachineEventAndLoopChecks(check);
        PendingHostReadyChecks(check);
        AnimatorHostSmoke(check);
    }

    // ==================== T1：SkeletonRenderer 的 IAnimationClipHost 契约（直接驱动） ====================
    private static void HostLifecycleChecks(Action<bool, string, string> check)
    {
        try
        {
            var data = NewData();
            var node = new Node("BridgeHost") { Enabled = true };
            var r = node.AddComponent<SkeletonRenderer>();
            r.Enabled = true; r.AutoPlay = false; r.InitialAnimation = string.Empty; r.SkeletonAsset = "Characters/bridge"; r.Loop = true;
            r.BindData(data);
            var started = new List<string>(); var looped = new List<string>(); var completed = new List<string>();
            var clipEvts = new List<string>();
            r.ClipStarted += c => started.Add(c);
            r.ClipLoopCompleted += c => looped.Add(c);
            r.ClipCompleted += c => completed.Add(c);
            r.ClipEventTriggered += (c, e) => clipEvts.Add(c + ":" + e.Name);
            var host = (IAnimationClipHost)r;

            bool surface = host.IsReady && host.HasClip("Run") && !host.HasClip("Nope") && host.CurrentClipName == null && !host.IsFading;
            r.Play("Run", true);
            bool play0 = started.Count == 1 && started[0] == "Run" && host.CurrentClipName == "Run" && host.IsPlaying
                && Math.Abs(host.NormalizedTime) < 1e-6f && !host.IsFading;
            r.Update(0.1f);
            bool n1 = Math.Abs(host.NormalizedTime - 0.125f) < 1e-4f;
            r.Update(0.1f); // t=.2 → OnStep @.2
            bool ev = clipEvts.Count == 1 && clipEvts[0] == "Run:OnStep";
            r.Update(0.7f); // t=.9 → 跨 .8 一圈
            bool lp1 = looped.Count == 1 && looped[0] == "Run" && Math.Abs(host.NormalizedTime - 0.125f) < 1e-4f;
            r.Update(0.5f); // 1.4 → 仍 floor=1
            r.Update(0.5f); // 1.9 → floor=2
            bool lp2 = looped.Count == 2;
            r.PlaybackSpeed = 2f;
            bool speed = Math.Abs(host.PlaybackSpeed - 2f) < 1e-6f && Math.Abs(r.AnimationState!.GetCurrent(0)!.TimeScale - 2f) < 1e-6f;
            r.Loop = false; r.Play("Attack", false);
            r.Update(0.3f);
            bool done = completed.Count == 1 && completed[0] == "Attack" && host.CurrentClipName == "Attack" && !host.IsPlaying;
            r.Update(0.2f);
            bool doneOnce = completed.Count == 1;
            r.Loop = true; r.CrossFade("Idle", 0.2f);
            bool fade0 = host.IsFading && host.CurrentClipName == "Idle" && Math.Abs(r.AnimationState!.GetCurrent(0)!.MixDuration - 0.2f) < 1e-5f;
            r.Update(0.1f);
            bool fade1 = host.IsFading;
            r.Update(0.2f);
            bool fadeDone = !host.IsFading && host.CurrentClipName == "Idle" && r.AnimationState!.GetCurrent(0)!.MixingFrom == null;
            bool startedOk = started.Count == 3 && started[0] == "Run" && started[1] == "Attack" && started[2] == "Idle";
            check(surface && play0 && n1 && ev && lp1 && lp2 && speed && done && doneOnce && fade0 && fade1 && fadeDone && startedOk,
                "P3B01 SkeletonRenderer IAnimationClipHost：Play→ClipStarted；NormalizedTime=.125；ClipEventTriggered(Run:OnStep)；LoopCompleted ×2（floor(TrackTime/dur)）；PlaybackSpeed↔TimeScale；once→ClipCompleted 仅一次；CrossFade(.2)→IsFading→结束清 MixingFrom",
                $"surface={surface} play0={play0} n1={n1} ev={ev} lp={looped.Count} speed={speed} done={done}/{doneOnce} fade={fade0}/{fade1}/{fadeDone} started=[{string.Join(",", started)}]");
        }
        catch (Exception ex) { check(false, "P3B01 异常", ex.GetType().Name + ": " + ex.Message); }
    }

    // ==================== T2：状态机 A —— 初始状态 / 参数过渡 CrossFade / ExitTime ====================
    private static AnimationStateMachine BuildTransitionMachine()
    {
        var m = new AnimationStateMachine { Name = "bridgeSm", DefaultState = "Idle" };
        m.AddParameter(new AnimationParameter("moving", AnimationParameterType.Bool) { DefaultBool = false });
        m.AddState(new AnimationState("Idle", "Idle"));
        m.AddState(new AnimationState("Run", "Run"));
        var toRun = new AnimationTransition("Idle", "Run", 0.2f);
        toRun.Conditions.Add(new AnimationCondition("moving", AnimationConditionMode.If));
        m.AddTransition(toRun);
        var toIdle = new AnimationTransition("Run", "Idle", 0f) { HasExitTime = true, ExitTime = 0.6f };
        toIdle.Conditions.Add(new AnimationCondition("moving", AnimationConditionMode.IfNot));
        m.AddTransition(toIdle);
        return m;
    }

    private static void StateMachineTransitionChecks(Action<bool, string, string> check)
    {
        try
        {
            var data = NewData();
            // .asm JSON 往返（证明用资产数据等价物驱动）
            var machine = StateMachineAssetIO.LoadFromJson(StateMachineAssetIO.ToJson(BuildTransitionMachine()), "bridgeSm");
            var node = new Node("BridgeSM1") { Enabled = true };
            var skel = node.AddComponent<SkeletonRenderer>();
            skel.Enabled = true; skel.AutoPlay = false; skel.InitialAnimation = string.Empty; skel.Loop = true; skel.SkeletonAsset = "Characters/bridge";
            skel.BindData(data);
            var sm = node.AddComponent<AnimationStateMachineComponent>();
            sm.Machine = machine; sm.PlayOnInitialize = true;
            // 节点未挂场景 → 组件初始化被排队；这里直接驱动组件的内部初始化面（等价于挂树后的初始化回调）。
            ((IInitializableDriver)sm).Initialize();
            var gt = Frame();

            bool init = sm.IsPlaying && sm.CurrentStateName == "Idle" && skel.CurrentClipName == "Idle" && !skel.IsFading
                && skel.AnimationState!.GetCurrent(0)!.Loop;
            sm.SetBool("moving", true);
            ((IUpdatableDriver)node).Update(gt);
            bool trStart = sm.IsTransitioning && skel.CurrentClipName == "Run" && skel.IsFading
                && Math.Abs(skel.AnimationState!.GetCurrent(0)!.MixDuration - 0.2f) < 1e-5f;
            int guard = 0;
            while (sm.IsTransitioning && guard++ < 90) ((IUpdatableDriver)node).Update(gt);
            bool trDone = !sm.IsTransitioning && sm.CurrentStateName == "Run" && skel.CurrentClipName == "Run" && !skel.IsFading
                && skel.AnimationState!.GetCurrent(0)!.MixingFrom == null;

            // ExitTime：moving=false；Run 的 ExitTime=0.6；应仅在归一化时间 ≥0.6 后切回 Idle。
            sm.SetBool("moving", false);
            bool exitOk = false; bool exitEarly = false; bool exitLate = false;
            double lastT = skel.AnimationState!.GetCurrent(0)!.TrackTime;
            for (int i = 0; i < 150; i++)
            {
                double beforeT = skel.AnimationState.GetCurrent(0)?.TrackTime ?? 0d;
                ((IUpdatableDriver)node).Update(gt);
                if (sm.CurrentStateName == "Idle" && !sm.IsTransitioning)
                {
                    double dur = 0.8d;
                    double norm = (beforeT + 1.0 / 60.0) / dur;
                    if (norm < 0.6d - 0.02d) exitEarly = true;
                    if (norm > 0.75d) exitLate = true;
                    exitOk = true;
                    break;
                }
                lastT = skel.AnimationState.GetCurrent(0)?.TrackTime ?? lastT;
            }
            check(init && trStart && trDone,
                "P3B02 仅挂 SkeletonRenderer 的节点被 .asm 驱动：初始状态 Idle→宿主 Play(Idle, loop)；SetBool(moving=true)→CrossFade(Run, .2)（host.IsFading / MixDuration=.2 / 过渡后清 MixingFrom、状态=Run）",
                $"init={init} trStart={trStart} trDone={trDone} state={sm.CurrentStateName} clip={skel.CurrentClipName} fading={skel.IsFading}");
            check(exitOk && !exitEarly && !exitLate,
                "P3B03 ExitTime：Run→Idle(HasExitTime=true, ExitTime=.6) 在归一化时间 ≥.6 才切换（早于 .6 不切、不晚于 .75）；moving=false 条件满足",
                $"exitOk={exitOk} early={exitEarly} late={exitLate} lastT={lastT:F3} state={sm.CurrentStateName}");

            // 2026-12-22：Loop 剪辑 ExitTime=1.0 的回绕语义（归一化 0.99→0.02 视为到达 1；Trigger 不丢）。
            try
            {
                var lm = new AnimationStateMachine { Name = "loopExitSm", DefaultState = "Idle" };
                lm.AddParameter(new AnimationParameter("go", AnimationParameterType.Trigger));
                lm.AddState(new AnimationState("Idle", "Idle"));
                lm.AddState(new AnimationState("Run", "Run"));
                var lt = new AnimationTransition("Idle", "Run", 0f) { HasExitTime = true, ExitTime = 1f };
                lt.Conditions.Add(AnimationCondition.ForTrigger("go"));
                lm.AddTransition(lt);
                var li = new AnimationStateMachineInstance(lm);
                li.Blackboard.SetTrigger("go");
                li.Evaluate(0.016f, 0.99f);
                bool notYet = li.CurrentStateName == "Idle" && !li.IsTransitioning && li.Blackboard.IsTriggerSet("go");
                li.Evaluate(0.016f, 0.02f);
                bool hitAtWrap = li.CurrentStateName == "Run" && !li.Blackboard.IsTriggerSet("go");
                check(notYet && hitAtWrap,
                    "P3B03b ExitTime=1.0 循环剪辑：归一化回绕 0.99→0.02 视为到达退出时间；Trigger 未被提前消费，循环末尾命中 Idle→Run（默认超时过渡修复）",
                    $"notYet={notYet} hitAtWrap={hitAtWrap} state={li.CurrentStateName} trigger={li.Blackboard.IsTriggerSet("go")}");
            }
            catch (Exception ex) { check(false, "P3B03b 异常", ex.GetType().Name + ": " + ex.Message); }
        }
        catch (Exception ex) { check(false, "P3B02/03 异常", ex.GetType().Name + ": " + ex.Message); }
    }

    // ==================== T3：状态机 B —— 命名事件过渡 / LoopCompleted 过渡 ====================
    private static void StateMachineEventAndLoopChecks(Action<bool, string, string> check)
    {
        try
        {
            var data = NewData();
            var m = new AnimationStateMachine { Name = "bridgeEv", DefaultState = "Idle" };
            m.AddParameter(new AnimationParameter("moving", AnimationParameterType.Bool) { DefaultBool = false });
            m.AddState(new AnimationState("Idle", "Idle"));
            m.AddState(new AnimationState("Run", "Run"));
            m.AddState(new AnimationState("Hit", "Attack"));
            var toRun = new AnimationTransition("Idle", "Run", 0f);
            toRun.Conditions.Add(new AnimationCondition("moving", AnimationConditionMode.If));
            m.AddTransition(toRun);
            var onStep = new AnimationTransition("Run", "Hit", 0f);
            onStep.Conditions.Add(AnimationCondition.ForNamedEvent(AnimationEventScope.SourceState, "OnStep"));
            m.AddTransition(onStep);
            var hitToIdle = new AnimationTransition("Hit", "Idle", 0f);
            hitToIdle.Conditions.Add(AnimationCondition.ForEvent(AnimationEventScope.SourceState, AnimationBuiltinEvent.ClipLooped));
            m.AddTransition(hitToIdle);
            var machine = StateMachineAssetIO.LoadFromJson(StateMachineAssetIO.ToJson(m), "bridgeEv");

            var node = new Node("BridgeSM2") { Enabled = true };
            var skel = node.AddComponent<SkeletonRenderer>();
            skel.Enabled = true; skel.AutoPlay = false; skel.InitialAnimation = string.Empty; skel.Loop = true; skel.SkeletonAsset = "Characters/bridge";
            skel.BindData(data);
            var sm = node.AddComponent<AnimationStateMachineComponent>();
            sm.Machine = machine; sm.PlayOnInitialize = true;
            ((IInitializableDriver)sm).Initialize();
            var gt = Frame();
            bool init = sm.CurrentStateName == "Idle" && skel.CurrentClipName == "Idle";

            sm.SetBool("moving", true);
            bool reachedRun = false;
            for (int i = 0; i < 10 && !reachedRun; i++) { ((IUpdatableDriver)node).Update(gt); reachedRun = sm.CurrentStateName == "Run"; }
            bool reachedHit = false;
            for (int i = 0; i < 180 && !reachedHit; i++) { ((IUpdatableDriver)node).Update(gt); reachedHit = sm.CurrentStateName == "Hit"; }
            bool hitState = reachedHit && skel.CurrentClipName == "Attack" && skel.AnimationState!.GetCurrent(0)!.Loop;
            sm.SetBool("moving", false);
            bool backIdle = false;
            for (int i = 0; i < 180 && !backIdle; i++) { ((IUpdatableDriver)node).Update(gt); backIdle = sm.CurrentStateName == "Idle"; }
            bool idleclip = backIdle && skel.CurrentClipName == "Idle";
            check(init && reachedRun && hitState && idleclip,
                "P3B04 事件条件：仅 SkeletonRenderer 节点 Idle→Run；Run 的 .skel 命名事件 OnStep 经 ClipEventTriggered→锁存→Run→Hit(Attack)；Hit 的 ClipLoopCompleted→Hit→Idle",
                $"init={init} run={reachedRun} hit={hitState} backIdle={idleclip} state={sm.CurrentStateName} clip={skel.CurrentClipName}");

            // Loop 策略：SkeletonRenderer.Loop=true → 状态机宿主 CrossFade/Play 使用 loop=true（上面 hitState 已验证）；
            // 若把 Loop 设 false，则宿主播放 once：ClipCompleted 可触发（T1 已覆盖）；此处校验 Loop 属性被宿主读取。
            bool loopPolicy = skel.AnimationState!.GetCurrent(0)!.Loop;
            check(loopPolicy, "P3B05 Loop 策略：SkeletonRenderer.Loop=true ⇒ 状态机驱动 track0 的条目 Loop=true（Animator 仍按 .anim LoopMode；.asm 无 loop 字段）", $"loop={loopPolicy}");
        }
        catch (Exception ex) { check(false, "P3B04/05 异常", ex.GetType().Name + ": " + ex.Message); }
    }

    // ==================== T3b：运行时 binder 顺序（Animation 30 先于 Skeletal 35）→ 挂起并在宿主就绪后补应用 ====================
    private static void PendingHostReadyChecks(Action<bool, string, string> check)
    {
        try
        {
            var data = NewData();
            var node = new Node("BridgeSMPending") { Enabled = true };
            var skel = node.AddComponent<SkeletonRenderer>();
            skel.Enabled = true; skel.AutoPlay = false; skel.InitialAnimation = string.Empty; skel.Loop = true; skel.SkeletonAsset = "Characters/bridge";
            // 注意：此处刻意先不 BindData —— 模拟运行时 OnSceneInitialized：Animation 模块 Order=30 的 state machine binder
            // 先于 Skeletal 模块 Order=35 的 SkeletonRenderer 绑定运行。
            var sm = node.AddComponent<AnimationStateMachineComponent>();
            sm.PlayOnInitialize = true;
            ((IInitializableDriver)sm).Initialize(); // 无 Machine 时 init（binder 尚未 LoadAsset）
            bool pre = sm.IsPlaying && sm.CurrentStateName == null && skel.CurrentClipName == null && !skel.IsReady;
            var machine = StateMachineAssetIO.LoadFromJson(StateMachineAssetIO.ToJson(BuildTransitionMachine()), "bridgeSm");
            sm.LoadAsset(machine, "bridgeSm"); // = SceneStateMachineBinder 的调用（此时宿主未就绪）
            bool pending = sm.IsPlaying && sm.Instance != null && sm.CurrentStateName == "Idle" && skel.CurrentClipName == null && !skel.IsReady;
            skel.BindData(data); // 模拟 Skeletal binder 后绑定 SkeletonData
            ((IUpdatableDriver)node).Update(Frame()); // 首帧补偿
            bool applied = sm.CurrentStateName == "Idle" && skel.CurrentClipName == "Idle" && skel.IsReady && skel.IsPlaying
                && skel.AnimationState!.GetCurrent(0)!.Loop;
            check(pre && pending && applied,
                "P3B07 运行时 binder 顺序（Animation Order=30 先于 Skeletal=35）：LoadAsset 时宿主未就绪 → 不误报、挂起；SkeletonRenderer.BindData 后首帧补 ApplyState → Idle 自动播放",
                $"pre={pre} pending={pending} applied={applied} state={sm.CurrentStateName} clip={skel.CurrentClipName}");
        }
        catch (Exception ex) { check(false, "P3B07 异常", ex.GetType().Name + ": " + ex.Message); }
    }

    // ==================== T4：Animator 仍实现同一宿主接口（零回归的契约面） ====================
    private static void AnimatorHostSmoke(Action<bool, string, string> check)
    {
        try
        {
            var animator = new Animator();
            var host = (IAnimationClipHost)animator;
            bool ok = typeof(IAnimationClipHost).IsAssignableFrom(typeof(Animator)) && host.IsReady
                && host.CurrentClipName == null && !host.IsFading && Math.Abs(host.NormalizedTime) < 1e-6f
                && Math.Abs(host.PlaybackSpeed - 1f) < 1e-6f && !host.HasClip("nope");
            host.PlaybackSpeed = 2f;
            bool speed = Math.Abs(animator.Player.PlaybackSpeed - 2f) < 1e-6f && Math.Abs(host.PlaybackSpeed - 2f) < 1e-6f;
            check(ok && speed, "P3B06 Animator 仍实现 IAnimationClipHost（IsReady 恒真 / PlaybackSpeed 转发 Player.PlaybackSpeed / 既有 CurrentClipName·IsFading 原语义）", $"ok={ok} speed={speed}");
        }
        catch (Exception ex) { check(false, "P3B06 异常", ex.GetType().Name + ": " + ex.Message); }
    }
}
