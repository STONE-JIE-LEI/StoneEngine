using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Animation;
using StoneEngine.Script;
using StoneEngine.Script.API;

namespace SpineSombreroDemo.Scripts.Scripts
{
    public class PlayerController2 : ScriptBehaviour 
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
                _skeletalAnimation.SetTrigger("ATTACK1");
            }
        }

        /// <summary>销毁（热重载前 / 行为桥移除 / 引擎退出）时调用。</summary>
        protected override void OnDestroy()
        {

        }
    }
}
