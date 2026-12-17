using StoneEngine.Core;
﻿using StoneEngine.Components;
using StoneEngine.Utils;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 渲染器集合：管理全部 <see cref="IRenderer"/> 实例，并为可渲染对象
    /// 解析匹配的渲染器（按 <see cref="IRenderable{T}.GetMatchRendererType"/> 精确类型 → 遍历 CanRender 匹配，带缓存）。
    /// 同类型渲染器禁止重复注册；标记 <see cref="RequiredRendererAttribute"/> 的渲染器不可移除。
    /// <para>
    /// ★ 2026-12-01 起继承 <see cref="EngineCollection{T}"/>：获得 <c>Added/Removed/Replaced/Cleared</c>
    /// 四个变更事件（渲染管线被谁改、何时改，从此可观测）。集合属性已 <c>internal</c>，
    /// 外部读取走 <c>RenderManager</c> 的 <c>GetRenderers()/GetRenderer&lt;T&gt;()</c>。
    /// </para>
    /// </summary>
    public class RendererCollection : EngineCollection<IRenderer>
    {
        private readonly Dictionary<Type, IRenderer> _renderTypes = new();

        /// <summary>为可渲染对象解析匹配渲染器。</summary>
        /// <param name="renderable">可渲染对象。</param>
        /// <returns>匹配渲染器；无匹配返回 null。</returns>
        public IRenderer this[IRenderable<IRenderer> renderable]
        {
            get
            {
                return Get(renderable);
            }
        }

        /// <summary>为可渲染对象解析匹配渲染器（精确类型缓存 → 遍历 CanRender 兜底）。</summary>
        /// <param name="renderable">可渲染对象。</param>
        /// <returns>匹配渲染器；无匹配返回 null。</returns>
        public IRenderer Get(IRenderable<IRenderer> renderable)
        {
            var type = renderable.GetMatchRendererType();

            if (_renderTypes.TryGetValue(type, out IRenderer renderer))
            {
                return renderer;
            }
            foreach(var rder in Items)
            {
                if (rder.CanRender(renderable))
                {
                    _renderTypes.Add(type, rder);
                    return rder;
                }
            }
            return null;
        }

        /// <summary>
        /// 按类型尝试获取渲染器（<b>不抛异常</b>）：不存在返回 false 且 <paramref name="renderer"/> = null。
        /// <para>
        /// ★ 与 <see cref="Get{T}"/> 的分工：<c>Get&lt;T&gt;</c> 是<b>装配期硬依赖</b>（缺渲染器 = 引擎装配错了，
        /// 应当立刻炸）；<c>TryGet&lt;T&gt;</c> 是<b>可选渲染器探测</b>（面板/自检查"这个能力装没装"）。
        /// 两者混用会得到"打开一个面板就崩"的历史故障（见 <see cref="RenderManager.GetRenderer{T}"/>）。
        /// </para>
        /// </summary>
        public bool TryGet<T>(out T? renderer) where T : class, IRenderer
        {
            if (_renderTypes.TryGetValue(typeof(T), out IRenderer found) && found is T typed)
            {
                renderer = typed;
                return true;
            }
            renderer = null;
            return false;
        }

        /// <summary>按类型获取渲染器；未注册抛 <see cref="KeyNotFoundException"/>。</summary>
        /// <typeparam name="T">渲染器类型。</typeparam>
        /// <returns>渲染器实例。</returns>
        public T Get<T>() where T : IRenderer
        {
            var type = typeof(T);
            return (T)_renderTypes[typeof(T)];
        }

        /// <summary>插入前校验：同类型渲染器禁止重复注册。</summary>
        protected override void ValidateInsert(IRenderer item)
        {
            Type type = item.GetType();
            if (_renderTypes.ContainsKey(type))
            {
                throw new InvalidOperationException($"It is not possible to repeatedly add the same type of renderer '{type}'.");
            }
        }

        /// <summary>插入渲染器（校验交给 <see cref="ValidateInsert"/>；基类负责触发 <c>Added</c>）。</summary>
        protected override void InsertItem(int index, IRenderer item)
        {
            base.InsertItem(index, item);
            _renderTypes[item.GetType()] = item;
        }

        /// <summary>移除渲染器（[RequiredRenderer] 类型禁止移除；基类负责触发 <c>Removed</c>）。</summary>
        protected override void RemoveItem(int index)
        {
            IRenderer item = Items[index];
            Type type = item.GetType();
            if (Attribute.IsDefined(type, typeof(RequiredRendererAttribute)))
            {
                throw new InvalidOperationException($"The renderer '{item.GetType()}' has been marked as having the 'RequiredRenderer' attribute, and it cannot be removed.");
            }
            base.RemoveItem(index);
            _renderTypes.Remove(type);
        }

        /// <summary>清空全部渲染器（基类负责触发 <c>Cleared</c>）。</summary>
        protected override void ClearItems()
        {
            base.ClearItems();
            _renderTypes.Clear();
        }
    }
}
