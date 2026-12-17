using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.Script;
using StoneEngine.Script.API;

namespace AIDemo.Scripts;

/// <summary>行为脚本（挂载到节点的游戏逻辑）。保存后自动热重载。</summary>
public sealed class PlayerController : ScriptBehaviour
{
    [ScriptField] public float Speed = 200f;

    private GamePlayerInputLayer _gamePlayerInput;
    private float _xv;
    private float _yv;

    /// <summary>首次创建（挂载成功、上下文注入后）调用。</summary>
    protected override void OnCreate()
    {
        _gamePlayerInput = GameHost.InputPipeline.GetLayer<GamePlayerInputLayer>();
    }

    /// <summary>每帧更新（<paramref name="deltaTime"/> 为帧间隔秒数）。</summary>
    protected override void OnUpdate(float deltaTime)
    {
        _xv = _gamePlayerInput.GetAxis("Horizontal");
        _yv = _gamePlayerInput.GetAxis("Vertical");
    }

    protected override void OnFixedUpdate(float deltaTime)
    {
        this.BoundNode.Transform.Position += new Vector3(Speed * _xv, Speed * -_yv, 0) * deltaTime;
    }

    /// <summary>销毁（热重载前 / 行为桥移除 / 引擎退出）时调用。</summary>
    protected override void OnDestroy()
    {

    }
}
