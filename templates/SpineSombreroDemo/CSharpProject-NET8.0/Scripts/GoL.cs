using System;
using Microsoft.Xna.Framework;
using StoneEngine.Animation;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Script;
using StoneEngine.Script.API;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.TaskbarClock;

namespace SpineSombreroDemo.Scripts;

/// <summary>全局脚本（由 ScriptHost 自动实例化并驱动，不需要挂载到节点）。保存后自动热重载。</summary>
public sealed class GoL : Script
{
    [ScriptField]
    public int GaneTimeFlow = 100;

    protected override void OnCreate()
    {
        
    }

    /// <summary>每帧更新（<paramref name="deltaTime"/> 为帧间隔秒数）。</summary>
    protected override void OnUpdate(float deltaTime)
    {

    }

    /// <summary>活动场景切换时调用。</summary>
    protected override void OnSceneActivated()
    {

    }

    /// <summary>销毁（热重载前 / 引擎退出）时调用。</summary>
    protected override void OnDestroy()
    {

    }

    /// <summary>可被 GUI 控件事件 / 动画事件 / Timer 订阅的回调示例（在编辑器事件下拉里可见）。</summary>
    [EventCallback(Label = "示例回调", Description = "全局脚本无需挂载节点即可被事件调用")]
    public void OnUiEvent()
    {
        // 静态全局对象：ScriptGlobals.CurrentGame / ScriptGlobals.ActiveScene
        // 本实例上下文：GameHost / CurrentScene（激活期快照）
        DebugLog.Log(LogLevel.Info, "全局脚本回调已执行");
    }

    [EventCallback]
    public void TimeStop()
    {
        CurrentScene.Freeze();
    }

    [EventCallback]
    public void TimePassing()
    {
        CurrentScene.Unfreeze();
    }

    [EventCallback]

    private void WriteToSceneTileScale()
    {
        if (this.CurrentScene != null)
        {
            this.CurrentScene.TimeScale = this.GaneTimeFlow / 100.0f;
        }
    }
}
