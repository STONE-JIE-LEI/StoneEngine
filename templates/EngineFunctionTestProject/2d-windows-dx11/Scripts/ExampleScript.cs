using StoneEngine.Script.API;
using System;

namespace GameDemo.Scripts;

/// <summary>
/// 示例脚本：派生 <see cref="ScriptBehaviour"/> 后由宿主代码
/// <code>Scripts.AttachBehaviour("GameDemo.Scripts.ExampleScript", someNode);</code> 挂载到节点。
/// Debug 构建：保存本文件或游戏内按 F5 触发热重载，新实例自动替换旧实例。
/// Release 构建：本源码会被打包加密为 .spak（bin 内无明文），热重载不可用。
/// </summary>
public sealed class ExampleScript : ScriptBehaviour
{
    private float _elapsed;
    private int _frames;

    /// <summary>首次创建（挂载成功、上下文注入后）调用；热重载后新实例走 OnAfterReload。</summary>
    protected override void OnCreate()
    {
        ScriptEnvironment.Log.Info("[ExampleScript] OnCreate：脚本已挂载到节点 " + (BoundNode?.Name ?? "<null>"));
        _elapsed = 0f;
        _frames = 0;
    }

    /// <summary>每帧更新（deltaTime 已含引擎时间缩放）。</summary>
    protected override void OnUpdate(float deltaTime)
    {
        _elapsed += deltaTime;
        _frames++;
        if (_elapsed >= 3f)
        {
            float fps = _frames / MathF.Max(_elapsed, 0.001f);
            ScriptEnvironment.Log.Info($"[ExampleScript] 近 3s 平均 FPS ≈ {fps:F1}，节点：{BoundNode?.Name}");
            _elapsed = 0f;
            _frames = 0;
        }
    }

    /// <summary>脚本销毁（热重载前 / 桥移除 / 引擎退出）时调用。</summary>
    protected override void OnDestroy()
    {
        ScriptEnvironment.Log.Info("[ExampleScript] OnDestroy：脚本已卸载。");
    }
}
