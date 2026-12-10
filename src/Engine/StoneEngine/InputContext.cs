using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine
{
    /// <summary>
    /// 输入上下文：一组语义输入动作（<see cref="IInputAction"/>）的集合。
    /// 由 <see cref="InputSystem"/> 以栈形式管理，仅活动（栈顶）上下文每帧刷新动作。
    /// 引擎预置了 "GamePlay" 上下文（含 Horizontal/Vertical/MouseX/MouseY）。
    /// </summary>
    public class InputContext : IInputContext
    {
        private readonly Dictionary<string, IInputAction> _actions = new Dictionary<string, IInputAction>();

        /// <summary>上下文名称。</summary>
        public string Name { get; set; }

        /// <summary>是否活动（活动上下文才刷新动作并响应输入）。</summary>
        public bool Active { get; set; }

        /// <summary>有动作注册时触发。</summary>
        public event InputContextEventHandler Registered;

        /// <summary>有动作注销时触发。</summary>
        public event InputContextEventHandler Unregistered;

        /// <summary>构造具名上下文。</summary>
        /// <param name="name">上下文名称。</param>
        public InputContext(string name)
        {
            Name = name;
        }

        /// <summary>按名称获取动作。</summary>
        /// <param name="actionName">动作名称。</param>
        /// <returns>匹配动作；不存在返回 null。</returns>
        public IInputAction GetAction(string actionName)
        {
            return _actions.TryGetValue(actionName, out var action) ? action : null;
        }

        /// <summary>注册一个动作（同名覆盖），触发 <see cref="Registered"/>。</summary>
        /// <param name="action">动作。</param>
        public void Register(IInputAction action)
        {
            _actions[action.Name] = action;
            OnRegistered(this, new InputContextEventArgs(action));
        }

        /// <summary>按名称创建一个空动作并注册。</summary>
        /// <param name="actionName">动作名称。</param>
        public void Register(string actionName)
        {
            var action = new InputAction(actionName);
            _actions[action.Name] = action;
            OnRegistered(this, new InputContextEventArgs(action));
        }

        /// <summary>按名称注销动作，触发 <see cref="Unregistered"/>。</summary>
        /// <param name="actionName">动作名称。</param>
        /// <returns>注销成功返回 true。</returns>
        public bool Unregister(string actionName)
        {    
            if(_actions.TryGetValue(actionName, out IInputAction value))
            {
                OnUnregistered(this, new InputContextEventArgs(value));
                return _actions.Remove(actionName);  
            }
            return false;
        }

        /// <summary>注销指定动作实例，触发 <see cref="Unregistered"/>。</summary>
        /// <param name="action">动作实例。</param>
        /// <returns>注销成功返回 true。</returns>
        public bool Unregister(IInputAction action)
        {
            var keys = _actions.Keys.ToArray();
            for(int i = 0; i < keys.Length; i++)
            {
                var key = keys[i];
                if (_actions[key] == action)
                {
                    var value = _actions[key];
                    _actions.Remove(key);
                    OnUnregistered(this, new InputContextEventArgs(value));
                    return true;
                }
            }
            return false;
        }

        /// <summary>每帧刷新全部动作（仅活动上下文；由 <see cref="InputSystem.Update"/> 调用）。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        public void Update(GameTime gameTime)
        {
            if (!Active) return;
            foreach (var action in _actions.Values)
            {
                action.Update(gameTime);
            }
        }

        /// <summary>触发 <see cref="Registered"/>。</summary>
        protected virtual void OnRegistered(object sender, InputContextEventArgs e)
        {
            Registered?.Invoke(sender, e);
        }

        /// <summary>触发 <see cref="Unregistered"/>。</summary>
        protected virtual void OnUnregistered(object sender, InputContextEventArgs e)
        {
            Unregistered?.Invoke(sender, e);
        }
    }
}
