using System;
using System.Collections.Generic;
using StoneEngine.Animation;

namespace StoneEngine.Editor.UI.Graph;

/// <summary>
/// <b>骨骼动画状态机脚手架</b>（纯函数、可无头测试）：把一份骨骼资产的动画列表铺成 <see cref="AnimationStateMachine"/>
/// 的初始状态图——每个动画一个状态（Name=ClipName=动画名，Speed=1，RestartOnEnter=true），初始状态=首个动画；
/// 同时把节点坐标写入 <see cref="StateMachineLayout"/>。过渡与参数留给用户在既有可视化蓝图编辑器中连/配。
/// <para>复用通用状态机与现有 GraphEditorPanel；不复制一套骨骼专用运行时。生成物仍是标准 .asm，运行时由
/// <see cref="AnimationStateMachineComponent"/> 经 IAnimationClipHost 驱动 SkeletonRenderer。</para>
/// </summary>
public static class SkeletalStateMachineScaffold
{
    /// <summary>按骨骼动画名创建初始状态机（去重、保序）；无动画时返回空状态机（DefaultState 空）。</summary>
    public static AnimationStateMachine FromAnimations(string machineName, IReadOnlyList<string> animationNames, StateMachineLayout? layout = null)
    {
        var machine = new AnimationStateMachine { Name = machineName ?? string.Empty };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int count = 0;
        if (animationNames != null)
        {
            for (int i = 0; i < animationNames.Count; i++)
            {
                string name = (animationNames[i] ?? string.Empty).Trim();
                if (name.Length == 0 || !seen.Add(name)) continue;
                machine.AddState(new AnimationState
                {
                    Name = name,
                    ClipName = name,
                    Speed = 1f,
                    RestartOnEnter = true,
                });
                if (layout != null)
                {
                    int col = count % 3;
                    int row = count / 3;
                    layout.Set(name, col * 280f, row * 150f);
                }
                if (count == 0) machine.DefaultState = name;
                count++;
            }
        }
        return machine;
    }
}
