using Microsoft.Xna.Framework.Input;
using StoneEngine.Core;
using System.Collections.Generic;

namespace StoneEngine
{
    /// <summary>
    /// IConsumedInput 的默认实现。每帧由 <see cref="InputPipeline"/> 创建一个新实例，
    /// 各 <see cref="InputLayer"/> 按优先级顺序在其中标记消费的输入。
    /// </summary>
    public sealed class ConsumedInput : IConsumedInput
    {
        private readonly HashSet<Keys> _consumedKeys = new();
        private readonly HashSet<MouseButton> _consumedMouseButtons = new();
        private readonly HashSet<string> _consumedActions = new();
        private bool _allKeyboardConsumed;
        private bool _allMouseConsumed;

        /// <summary>是否所有键盘输入都被消费。</summary>
        public bool IsAllKeyboardConsumed => _allKeyboardConsumed;

        /// <summary>是否所有鼠标输入都被消费。</summary>
        public bool IsAllMouseConsumed => _allMouseConsumed;

        /// <summary>指定键是否已被消费（含全键盘消费）。</summary>
        /// <param name="key">键。</param>
        /// <returns>已消费返回 true。</returns>
        public bool IsKeyConsumed(Keys key)
        {
            return _allKeyboardConsumed || _consumedKeys.Contains(key);
        }

        /// <summary>指定鼠标键是否已被消费（含全鼠标消费）。</summary>
        /// <param name="button">鼠标键。</param>
        /// <returns>已消费返回 true。</returns>
        public bool IsMouseButtonConsumed(MouseButton button)
        {
            return _allMouseConsumed || _consumedMouseButtons.Contains(button);
        }

        /// <summary>指定动作名是否已被消费。</summary>
        /// <param name="actionName">动作名。</param>
        /// <returns>已消费返回 true。</returns>
        public bool IsActionConsumed(string actionName)
        {
            return _consumedActions.Contains(actionName);
        }

        /// <summary>标记消费一个键。</summary>
        public void Consume(Keys key) => _consumedKeys.Add(key);

        /// <summary>标记消费一个鼠标键。</summary>
        public void Consume(MouseButton button) => _consumedMouseButtons.Add(button);

        /// <summary>标记消费一个动作。</summary>
        public void Consume(string actionName) => _consumedActions.Add(actionName);

        /// <summary>标记消费全部键盘输入。</summary>
        public void ConsumeAllKeyboard() => _allKeyboardConsumed = true;

        /// <summary>标记消费全部鼠标输入。</summary>
        public void ConsumeAllMouse() => _allMouseConsumed = true;

        /// <summary>每帧开始时调用，清空所有消费记录。</summary>
        public void Reset()
        {
            _consumedKeys.Clear();
            _consumedMouseButtons.Clear();
            _consumedActions.Clear();
            _allKeyboardConsumed = false;
            _allMouseConsumed = false;
        }
    }
}
