using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StoneEngine.Core;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 渲染图层集合：管理 <see cref="RenderLayer"/> 的注册与顺序（绘制按图层分批进行）。
    /// 集合增删会同步进 <see cref="RenderLayer"/> 的全局注册表——即
    /// <c>game.RenderManager.RenderLayers.Add(new RenderLayer(...))</c> 与
    /// <c>RenderLayer.RegisterCustom(...)</c> 两条通道等价，编辑器下拉与场景按名解析都能看到。
    /// <para>
    /// ★ 2026-12-01 起继承 <see cref="EngineCollection{T}"/>（获得四个变更事件）；
    /// 集合属性已 <c>internal</c>，外部读取走 <c>RenderManager.GetRenderLayers()</c>。
    /// </para>
    /// </summary>
    public class RenderLayerCollection : EngineCollection<RenderLayer>
    {
        protected override void InsertItem(int index, RenderLayer item) { base.InsertItem(index, item); RenderLayer.Register(item); }
        protected override void SetItem(int index, RenderLayer item) { base.SetItem(index, item); RenderLayer.Register(item); }
    }
}