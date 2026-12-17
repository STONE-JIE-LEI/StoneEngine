using System;
using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.AI.Components;
using StoneEngine.Nodes;
using StoneEngine.Script.API;

namespace AIDemo.Scripts;

/// <summary>
/// AIDemo 演示脚本：把 <see cref="AIPerceptionComponent"/> 的感知结果写入 <see cref="AIStateMachineComponent"/> 的黑板，
/// 让 Guard 状态机在运行时完成 Patrol → Chase → Attack 迁移，并把迁移写入日志（player.log 可查）。
/// <para>targetVisible = 看见或听见玩家；targetDistance = 与玩家距离 / 100（Attack 阈值 1.5 ≈ 150 像素内）。</para>
/// </summary>
public sealed class GuardBrain : ScriptBehaviour
{
    private AIStateMachineComponent? _fsm;
    private AIPerceptionComponent? _perception;
    private ChaseAgentComponent? _chase;
    private Node? _target;
    private float _elapsed;
    private float _nextStatusLog;
    private bool _lastVisible;

    protected override void OnCreate()
    {
        _fsm = Get<AIStateMachineComponent>();
        _perception = Get<AIPerceptionComponent>();
        _chase = Get<ChaseAgentComponent>();
        if (_fsm != null)
        {
            _fsm.StateChanged += OnStateChanged;
            ScriptEnvironment.Log.Info($"[AIDemo] GuardBrain 就绪：初始状态={_fsm.CurrentState}（节点 {BoundNode?.Name}）");
        }
        else
        {
            ScriptEnvironment.Log.Warn("[AIDemo] GuardBrain 缺少 AIStateMachineComponent，状态机演示不会运行");
        }
        if (_perception == null)
            ScriptEnvironment.Log.Warn("[AIDemo] GuardBrain 缺少 AIPerceptionComponent，targetVisible 恒 false");
        _lastVisible = _perception?.HasTarget ?? false;
        _nextStatusLog = 1.5f;
    }

    protected override void OnUpdate(float deltaTime)
    {
        if (_fsm == null || _perception == null || BoundNode == null) return;
        _elapsed += deltaTime;

        if (_target == null || _target.OwnerScene == null)
        {
            _target = _perception.DetectedTarget ?? _chase?.ResolvedTarget;
            if (_target == null && BoundNode.OwnerScene is { } scene)
            {
                foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
                {
                    if (ReferenceEquals(node, BoundNode)) continue;
                    if (string.Equals(node.Name, "Player", StringComparison.Ordinal)) { _target = node; break; }
                }
            }
        }

        bool visible = _perception.HasTarget;
        float distanceUnits = 999f;
        if (_target != null)
        {
            Vector2 selfPos = BoundNode.Transform.GetWorldPosition2D();
            Vector2 targetPos = _target.Transform.GetWorldPosition2D();
            distanceUnits = Vector2.Distance(selfPos, targetPos) / 100f;
        }

        _fsm.SetParameter("targetVisible", visible);
        _fsm.SetParameter("targetDistance", distanceUnits);

        if (visible != _lastVisible)
        {
            _lastVisible = visible;
            ScriptEnvironment.Log.Info($"[AIDemo] 感知变化：targetVisible={visible} distance={distanceUnits:0.00}（单位=100px）");
        }

        if (_elapsed >= _nextStatusLog)
        {
            _nextStatusLog = _elapsed + 1.5f;
            ScriptEnvironment.Log.Info($"[AIDemo] 状态={_fsm.CurrentState} targetVisible={visible} targetDistance={distanceUnits:0.00} 位置=({BoundNode.Transform.GetWorldPosition2D().X:0.#},{BoundNode.Transform.GetWorldPosition2D().Y:0.#})");
        }
    }

    private void OnStateChanged(string from, string to)
    {
        ScriptEnvironment.Log.Info($"[AIDemo] FSM {from} -> {to}（t={_elapsed:0.00}s）");
    }

    protected override void OnDestroy()
    {
        if (_fsm != null) _fsm.StateChanged -= OnStateChanged;
    }
}
