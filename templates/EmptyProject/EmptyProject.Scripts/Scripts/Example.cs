using StoneEngine.Script.API;
using System;

namespace EmptyProject.Scripts;

/// <summary>
/// 示例脚本：派生 <see cref="ScriptBehaviour"/> 即可挂载到任意节点。
/// 保存本文件或在游戏内按 F5（主游戏已启用 IScriptSystemInitializer）即可触发热重载，
/// 新脚本实例自动替换旧实例，状态可通过 <see cref="Script.OnBeforeReload"/> 传递。
/// <para>挂载示例（场景或主游戏代码）：</para>
/// <code>
/// Scripts.AttachBehaviour("EmptyProject.Scripts.Example", someNode);
/// </code>
/// </summary>
public sealed class Example : ScriptBehaviour
{
    private float _elapsed;
    private int _frames;

    /// <summary>首次创建（挂载成功、上下文注入后）调用。热重载后新实例会走 <see cref="Script.OnAfterReload"/>。</summary>
    protected override void OnCreate()
    {
        ScriptEnvironment.Log.Info("[Example] OnCreate: 示例脚本已挂载到节点：" + BoundNode?.Name);
        _elapsed = 0f;
        _frames = 0;
    }

    /// <summary>每帧更新。<paramref name="deltaTime"/> 为引擎已做时间缩放的帧间隔秒数。</summary>
    protected override void OnUpdate(float deltaTime)
    {
        _elapsed += deltaTime;
        _frames++;

        // 每 3 秒输出一次平均 FPS，便于在控制台验证脚本确实在运行
        if (_elapsed >= 3f)
        {
            float fps = _frames / MathF.Max(_elapsed, 0.001f);
            ScriptEnvironment.Log.Info($"[Example] 近 3s 平均 FPS ≈ {fps:F1}，节点：{BoundNode?.Name}");
            _elapsed = 0f;
            _frames = 0;
        }
    }

    /// <summary>脚本销毁（热重载前/行为桥被移除/引擎退出）时调用。</summary>
    protected override void OnDestroy()
    {
        ScriptEnvironment.Log.Info("[Example] OnDestroy: 示例脚本已卸载。");
    }
}
