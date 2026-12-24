using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Animation;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Physics;
using StoneEngine.Script;
using StoneEngine.Script.API;
using StoneEngine.Skeletal;
using System;

namespace SpineSombreroDemo.Scripts;

/// <summary>行为脚本（挂载到节点的游戏逻辑）。保存后自动热重载。</summary>
public sealed class PlayerController : ScriptBehaviour
{
    [ScriptField] public float Speed = 2500f;
    private GamePlayerInputLayer _input;
    private AnimationStateMachineComponent _skeletalAnimation;

    /// <summary>首次创建（挂载成功、上下文注入后）调用。</summary>
    protected override void OnCreate()
    {
        // Input layer 的注册名是 "GamePlayer"（不是类名 "GamePlayerInputLayer"）；
        // 用泛型 GetLayer<T>() 走类型查找，与 SombreroShowcase 一致，避免拿不到层导致 OnUpdate NRE。
        _input = GameHost.InputPipeline.GetLayer<GamePlayerInputLayer>();
        _skeletalAnimation = BoundNode.GetComponent<AnimationStateMachineComponent>();
    }

    /// <summary>每帧更新（<paramref name="deltaTime"/> 为帧间隔秒数）。</summary>
    protected override void OnUpdate(float deltaTime)
    {
        if (_input.GetKeyDown(Keys.J))
        {           
            _skeletalAnimation.SetTrigger("PASSIVE_ATTACK");
        }
    }

    /// <summary>销毁（热重载前 / 行为桥移除 / 引擎退出）时调用。</summary>
    protected override void OnDestroy()
    {

    }
}
