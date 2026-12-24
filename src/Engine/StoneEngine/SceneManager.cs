using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Utils;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
namespace StoneEngine
{
    /// <summary>
    /// 场景管理器：以「集合 + 历史栈」管理场景，支持 <see cref="Push"/>/<see cref="Pop"/>（叠加式，如暂停菜单）、
    /// <see cref="Change"/>（替换式）、<see cref="Goto"/>（跳转式）。同时是引擎的 <see cref="IFixedUpdateable"/>，
    /// 每帧只驱动当前活动场景。也负责主相机（Tag="MainCamera"、优先级最高）的注册与选举。
    /// </summary>
    public sealed class SceneManager : GameComponent, ICollection<Scene>, IFixedUpdateDriver
    {
        private readonly Collection<Scene> _scenes = new Collection<Scene>();
        private Stack<int> _history = new Stack<int>();
        private Scene _current;
        private int _currentIndex = -1;
        private ICamera2D _currentMainCamera;
        private int _currentPriority = int.MinValue;

        /// <summary>场景加入集合时触发。</summary>
        public event EventHandler<SceneManagerEventArgs> SceneAdded;
        /// <summary>场景从集合移除时触发。</summary>
        public event EventHandler<SceneManagerEventArgs> SceneRemoved;
        /// <summary>当前活动场景切换时触发。</summary>
        public event EventHandler<EventArgs> SceneChanged;

        /// <summary>当前活动场景。</summary>
        public Scene Current { get { return _current; } }

        /// <summary>当前活动场景在集合中的索引（无则为 -1）。</summary>
        public int ActiveIndex { get { return _currentIndex; } }

        /// <summary>
        /// 当前活跃相机：优先 <see cref="RegisterCamera"/> 注册的 Tag="MainCamera" 最高优先级者。
        /// <para>
        /// ★ 场景里没有任何主相机时回退到<b>任意启用相机</b>：编辑器自由相机靠这条兜底
        /// （它不再带 Tag、Priority=0，因此<b>不参与</b>主相机选举）。这保证"只要场景声明了
        /// MainCamera，运行/渲染就用它"，编辑器相机永远不会抢走游戏相机的位置。
        /// </para>
        /// </summary>
        public ICamera2D ActiveCamera
        {
            get
            {
                // ★ 编辑器「独立取景」：临时把视口渲染相机切到编辑器自由相机，
                //   让游戏主相机退化为普通场景对象、其取景框才能被看见。
                //   默认 null ⇒ 完全走原来的主相机选举，行为零变更。
                if (_cameraOverride != null && _cameraOverride.Enabled) return _cameraOverride;
                if (_currentMainCamera != null && _currentMainCamera.Enabled) return _currentMainCamera;
                return FindFallbackCamera();
            }
        }

        private ICamera2D _cameraOverride;

        /// <summary>
        /// 阶段 4 之后新增：编辑器临时相机覆盖（默认 null）。
        /// <para>设为 null 即恢复主相机选举。仅编辑器取景使用，运行/发布链路不应设置。</para>
        /// <para>编辑器 F6 视口预览可显式开启「使用编辑器相机」，此时会话栈用本属性把编辑器自由相机
        /// 作为主相机；独立运行的 Player/发布产物不设置。</para>
        /// </summary>
        public ICamera2D CameraOverride
        {
            get => _cameraOverride;
            set => _cameraOverride = value;
        }

        private ICamera2D _fallbackCamera;

        /// <summary>无主相机时的兜底：当前场景里第一个启用的相机（编辑器自由相机）。</summary>
        private ICamera2D FindFallbackCamera()
        {
            if (Current == null) return null;
            if (_fallbackCamera != null && _fallbackCamera.Enabled) return _fallbackCamera;

            _fallbackCamera = Scene.EnumerateAllNodesRecursive(Current)
                .SelectMany(n => n.Components)
                .OfType<ICamera2D>()
                .FirstOrDefault(cmp => cmp.Enabled);
            return _fallbackCamera;
        }

        /// <summary>
        /// 阶段 3 相机栈：枚举当前场景树中所有"参与栈且启用"的相机，按 Priority 升序（栈序）。
        /// <para>无相机参与栈时返回空序列 ⇒ RenderManager 走原单相机路径（行为不变）。</para>
        /// </summary>
        public IReadOnlyList<ICamera2D> EnumerateStackCameras() => EnumerateStackCamerasFrom(Current);

        /// <summary>
        /// 阶段 3 相机栈：从指定场景枚举参与栈的相机（纯函数，供自检直接调用，无需切换 Current）。
        /// 过滤条件与实例方法完全一致：Enabled + ParticipatesInStack，按 Priority 升序。
        /// </summary>
        public static IReadOnlyList<ICamera2D> EnumerateStackCamerasFrom(Scene scene)
        {
            if (scene == null) return Array.Empty<ICamera2D>();
            return Scene.EnumerateAllNodesRecursive(scene)
                .SelectMany(n => n.Components)
                .OfType<ICamera2D>()
                .Where(c => c.Enabled && c.ParticipatesInStack)
                .OrderBy(c => c.Priority)
                .ToArray();
        }

        /// <summary>场景总数。</summary>
        public int Count
        {
            get
            {
                return _scenes.Count;
            }
        }

        /// <summary>集合是否只读（恒为 false，场景集合可变更）。</summary>
        public bool IsReadOnly
        {
            get
            {
                return false;
            }
        }

        /// <summary>是否启用场景更新（转发 <see cref="GameComponent.Enabled"/>；供引擎检查器编辑）。</summary>
        [SceneProperty(Category = "SceneManager", Label = "启用场景更新", Order = 0)]
        public bool ScenesEnabled
        {
            get => Enabled;
            set => Enabled = value;
        }

        /// <summary>场景更新顺序（转发 <see cref="GameComponent.UpdateOrder"/>）。</summary>
        [SceneProperty(Category = "SceneManager", Label = "更新顺序", Order = 1)]
        public int SceneUpdateOrder
        {
            get => UpdateOrder;
            set => UpdateOrder = value;
        }

        /// <summary>当前活动场景名（只读）。</summary>
        [SceneProperty(Category = "SceneManager", Label = "活动场景", Order = 10)]
        public string ActiveSceneName => Current?.Name ?? "（无）";

        /// <summary>场景数量（只读）。</summary>
        [SceneProperty(Category = "SceneManager", Label = "场景数", Order = 11)]
        public int SceneCount => Count;

        /// <summary>按索引取场景。</summary>
        /// <param name="index">场景索引。</param>
        /// <returns>对应场景。</returns>
        public Scene this[int index]
        {
            get
            {
                return _scenes[index];
            }
        }

        /// <summary>按名称取全部匹配场景。</summary>
        /// <param name="name">场景名称。</param>
        /// <returns>匹配集合。</returns>
        public IEnumerable<Scene> this[string name]
        {
            get
            {
                return GetScenesByName(name);
            }
        }

        /// <summary>按标签取全部匹配场景。</summary>
        /// <param name="tag">场景标签。</param>
        /// <returns>匹配集合。</returns>
        public IEnumerable<Scene> this[object tag]
        {
            get
            {
                return GetScenesByTag(tag);
            }
        }

        /// <summary>构造场景管理器并挂为游戏组件。</summary>
        /// <param name="game">所属游戏宿主。</param>
        public SceneManager(EngineGame game) : base(game) { }

        /// <summary>按名称查找场景。</summary>
        /// <param name="name">场景名称。</param>
        /// <returns>匹配场景集合。</returns>
        public IEnumerable<Scene> GetScenesByName(string name)
        {
            return _scenes.Where(value => value.Name == name);
        }

        /// <summary>按标签查找场景。</summary>
        /// <param name="tag">场景标签。</param>
        /// <returns>匹配场景集合。</returns>
        public IEnumerable<Scene> GetScenesByTag(object tag)
        {
            return _scenes.Where(value => value.Tag == tag && value.Tag.Equals(tag));
        }

        /// <summary>按 Id 查找场景。</summary>
        /// <param name="id">场景 Id。</param>
        /// <returns>匹配场景集合。</returns>
        public IEnumerable<Scene> GetScenesById(long id)
        {
            return _scenes.Where(value => value.Id == id);
        }

        /// <summary>每帧更新当前活动场景（应用场景 <see cref="Scene.TimeScale"/> 时间缩放；冻结/禁用时不更新）。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        public override void Update(GameTime gameTime)
        {
            if (_scenes.Count == 0 || Enabled == false || _current == null || _current.IsFreeze == true) return;
            // 根场景的 Scene.TimeScale 已乘入 GameTime；同时把该累计因子告诉 Scene/NodeTree，
            // 这样 ITimeScaleAware 组件（视频/音频等本地时间轴）能拿到与 GameTime 一致的有效缩放。
            _current.CurrentUpdateTimeScale = _current.TimeScale;
            _current.Update(GetScaledGameTime(gameTime, _current.TimeScale));
            base.Update(gameTime);
        }

        /// <summary>固定步长更新当前活动场景。</summary>
        /// <param name="gameTime">固定步长游戏时间。</param>
        [EngineBottom(EngineBottomCategory.UpdateLoop,
            "场景固定步长驱动点，只能由引擎 FixedTick 链调用。脚本请用 Script.OnFixedUpdate。")]
        void IFixedUpdateDriver.FixedUpdate(GameTime gameTime)
        {
            // 运行期守卫：脚本主动回调上来时记录上报（观测层，不阻断）
            ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.SceneManager.FixedUpdate",
                EngineBottomCategory.UpdateLoop,
                "场景固定步长驱动点，只能由引擎 FixedTick 链调用。脚本请用 Script.OnFixedUpdate。");
            if (_scenes.Count == 0 || Enabled == false || _current == null || _current.IsFreeze == true) return;
            _current.CurrentUpdateTimeScale = _current.TimeScale;
            _current.FixedUpdate(GetScaledGameTime(gameTime, _current.TimeScale));

        }

        /// <summary>
        /// 压栈场景：加入集合、记录历史、冻结当前场景并切换到新场景（栈顶活动）。
        /// 用于需要保留下层场景状态的场景（如暂停菜单）。
        /// </summary>
        /// <param name="scene">要压入的场景。</param>
        public void Push(Scene scene)
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            AddCore(scene);
            int index = _scenes.IndexOf(scene);
            _history.Push(index);
            if (_current != null)
            {
                _current.SetWait();
            }
            SwitchTo(index);
        }

        /// <summary>
        /// 弹栈场景：退出栈顶场景（KeepInMemory）并恢复其下一层为活动。
        /// </summary>
        /// <returns>弹栈成功返回 true；历史栈不足两层返回 false。</returns>
        public bool Pop()
        {
            if (_history.Count <= 1) return false;
            int currentIndex = _history.Pop();
            int previousIndex = _history.Peek();
            if (_scenes.IndexExist(currentIndex))
            {
                _scenes[currentIndex].Exit(UnloadPolicy.KeepInMemory);
            }
            SwitchTo(previousIndex);
            if (_current != null)
            {
                _current.Unfreeze();
            }
            return true;
        }

        /// <summary>替换式切换：以默认策略（<see cref="UnloadPolicy.UnloadContent"/>）退出当前场景并切换到新场景。</summary>
        /// <param name="scene">目标场景。</param>
        public void Change(Scene scene)
        {
            Change(scene, UnloadPolicy.UnloadContent);
        }

        /// <summary>
        /// 替换式切换：按 <paramref name="currentPolicy"/> 退出当前场景（DestroyImmediately 时同步移除），
        /// 清空历史栈中其余场景，再切换到新场景。适用于场景间彻底切换。
        /// </summary>
        /// <param name="scene">目标场景。</param>
        /// <param name="currentPolicy">当前场景的卸载策略。</param>
        public void Change(Scene scene, UnloadPolicy currentPolicy)
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            if (_current != null)
            {
                _current.Exit(currentPolicy);
                if (currentPolicy == UnloadPolicy.DestroyImmediately && _currentIndex >= 0)
                {
                    RemoveCore(_scenes[_currentIndex]);
                }
            }
            while (_history.Count > 0)
            {
                var oldIndex = _history.Pop();
                if (_scenes.IndexExist(oldIndex) && oldIndex != _currentIndex)
                {
                    var oldScene = _scenes[oldIndex];
                    oldScene.Exit(UnloadPolicy.DestroyImmediately);
                    RemoveCore(oldScene);
                }
            }
            AddCore(scene);
            int index = _scenes.IndexOf(scene);
            _history.Push(index);
            SwitchTo(index);
        }

        /// <summary>跳转到指定场景（必须是已加入集合的场景，否则抛 <see cref="ElementNotFoundException"/>）。</summary>
        /// <param name="scene">目标场景。</param>
        public void Goto(Scene scene)
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            if (!_scenes.Contains(scene)) throw new ElementNotFoundException($"Cannot navigate to the scene as it is not included in the collection.");
            Change(scene, UnloadPolicy.UnloadContent);
        }

        /// <summary>按索引跳转场景。</summary>
        /// <param name="index">场景索引。</param>
        public void Goto(int index)
        {
            if (!_scenes.IndexExist(index)) return;
            Goto(_scenes[index]);
        }

        /// <summary>按条件跳转到第一个匹配的场景。</summary>
        /// <param name="predicate">匹配条件。</param>
        public void Goto(Func<Scene, bool> predicate)
        {
            Goto(_scenes.First(predicate));
        }

        /// <summary>按名称跳转场景。</summary>
        public void Goto(string name) => Goto(c => c.Name == name);

        /// <summary>按标签跳转场景。</summary>
        public void Goto(object tag) => Goto(c => c.Tag != null && c.Tag == tag);

        /// <summary>按 Id 跳转场景。</summary>
        public void Goto(long id) => Goto(c => c.Id == id);

        /// <summary>跳到集合中下一个场景。</summary>
        public void Next() => Goto(_currentIndex + 1);

        /// <summary>跳到集合中上一个场景。</summary>
        public void Previous() => Goto(_currentIndex - 1);

        private void SwitchTo(int index)
        {
            if (_currentIndex == index || !_scenes.IndexExist(index)) return;

            var target = _scenes[index];
            var oldScene = _current;

            // ★ 进入前先把光标形状重置为默认 Arrow：
            // ① MonoGame 未提供"读取当前光标"API，我们无法知道之前场景挂了什么自定义形状；
            // ② 作为"进入前 PreviousCursor"的基准值，Arrow 是可靠的、确定的起点；
            // ③ 新场景若声明了 DesiredMouseCursor，OnEntered 会再设置为目标值，不会被此处覆盖。
            // （旧场景 GUI 控件可能把手型/输入光标等留在系统里，先清掉也避免残留。）
            Mouse.SetCursor(MouseCursor.Arrow);

            // 初始化目标场景
            if (!target.initialized)
            {
                target.DoInitialize();
                target.DoLoadContent();
            }

            // 切换
            _currentIndex = index;
            _current = target;

            // 将场景设置为活跃状态（内部按 Entering → StateChanged → Active → Entered 顺序分发事件，
            //  并在 Entering 快照 IsMouseVisible/PreviousCursor=Arrow → OnEntered 应用 Desired*）
            target.SetState(SceneState.Active);
            _currentMainCamera = FindHighestPriorityMainCamera();
            _currentPriority = _currentMainCamera?.Priority ?? int.MinValue;

            OnSceneChanged(this, EventArgs.Empty);
        }

        /// <summary>把场景加入集合（不激活；重复加入被忽略）。</summary>
        /// <remarks>
        /// ★ 2026-12-01 语义化入口：<c>ICollection&lt;Scene&gt;</c> 的 <c>Add/Remove/Clear</c>
        /// 已改为<b>显式接口实现</b>，外部不能再拿集合算法直接作用于场景栈——
        /// 那样会绕过历史栈（<c>_history</c>）、当前索引与主相机选举。
        /// 需要"加入但不激活"用本方法；需要"激活"用 <see cref="Push"/>/<see cref="Change"/>/<see cref="Goto"/>。
        /// </remarks>
        /// <param name="scene">场景。</param>
        public void AddScene(Scene scene) => AddCore(scene);

        /// <inheritdoc />
        void ICollection<Scene>.Add(Scene item) => AddCore(item);

        /// <summary>加入场景的实现体：校验父子归属 → 去重加入 → 触发 SceneAdded。</summary>
        private void AddCore(Scene item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            if (item.ParentScene != null)
                throw new InvalidOperationException($"Cannot add SubScene '{item.Name}' as a top-level scene to SceneManager. It is currently a child of '{item.ParentScene.Name}'. Detach it first via parent.RemoveSubScene().");
            if (!_scenes.Contains(item))
            {
                _scenes.Add(item);
                OnSceneAdded(this, new SceneManagerEventArgs(item));
            }
        }

        /// <summary>清空全部场景（全部以 DestroyImmediately 退出）。</summary>
        /// <remarks>★ 语义化入口：集合接口的 <c>Clear()</c> 已改为显式实现，外部请用本方法。</remarks>
        public void ClearScenes() => ClearCore();

        /// <inheritdoc />
        void ICollection<Scene>.Clear() => ClearCore();

        /// <summary>清空实现体：逐场景 Exit → 清集合 → 清历史栈与当前索引。</summary>
        private void ClearCore()
        {
            foreach (var scene in _scenes)
            {
                scene.Exit(UnloadPolicy.DestroyImmediately);
            }
            _scenes.Clear();
            _history.Clear();
            _current = null;
            _currentIndex = -1;
        }

        /// <summary>是否包含指定场景。</summary>
        /// <param name="item">场景。</param>
        /// <returns>包含返回 true。</returns>
        public bool Contains(Scene item)
        {
            return _scenes.Contains(item);
        }

        /// <summary>复制到数组。</summary>
        /// <param name="array">目标数组。</param>
        /// <param name="arrayIndex">起始下标。</param>
        public void CopyTo(Scene[] array, int arrayIndex)
        {
            _scenes.CopyTo(array, arrayIndex);
        }

        /// <summary>枚举全部场景。</summary>
        /// <returns>枚举器。</returns>
        public IEnumerator<Scene> GetEnumerator()
        {
            return _scenes.GetEnumerator();
        }

        /// <summary>移除场景：若为当前场景则先弹栈或清空；随后重建历史栈并修正索引，最后以 DestroyImmediately 退出该场景。</summary>
        /// <remarks>★ 语义化入口：集合接口的 <c>Remove()</c> 已改为显式实现，外部请用本方法。</remarks>
        /// <param name="scene">场景。</param>
        /// <returns>移除成功返回 true。</returns>
        public bool RemoveScene(Scene scene) => RemoveCore(scene);

        /// <inheritdoc />
        bool ICollection<Scene>.Remove(Scene item) => RemoveCore(item);

        /// <summary>移除实现体：维护历史栈 / 当前索引 / 场景生命周期。</summary>
        private bool RemoveCore(Scene item)
        {
            if (!_scenes.Contains(item)) return false;

            int index = _scenes.IndexOf(item);

            // 如果移除的是当前场景，切换到上一个或清空
            if (index == _currentIndex)
            {
                if (_history.Count > 1)
                {
                    Pop();
                }
                else
                {
                    item.Exit(UnloadPolicy.DestroyImmediately);
                    _current = null;
                    _currentIndex = -1;
                    _history.Clear();
                }
            }
            else
            {
                item.Exit(UnloadPolicy.DestroyImmediately);
            }

            // 从历史栈中移除该索引（需要重建栈）
            var tempStack = new Stack<int>(_history.Where(i => i != index).Reverse());
            _history = new Stack<int>(tempStack.Reverse());

            // 调整大于该索引的历史记录
            var adjustedStack = _history.Select(i => i > index ? i - 1 : i).Reverse();
            _history = new Stack<int>(adjustedStack);

            _scenes.Remove(item);
            OnSceneRemoved(this, new SceneManagerEventArgs(item));

            return true;
        }

        /// <summary>
        /// 注册相机为主相机候选（仅处理 Tag=="MainCamera"）：若其优先级高于当前主相机则抢占。
        /// </summary>
        /// <param name="cam">相机。</param>
        public void RegisterCamera(ICamera2D cam)
        {
            // 只处理标记为主相机的
            if (!cam.Tag.Equals("MainCamera")) return;

            // 如果新注册的相机优先级 > 当前主相机，或当前主相机已失效，则抢占
            if (_currentMainCamera == null || cam.Priority > _currentPriority)
            {
                _currentMainCamera = cam;
                _currentPriority = cam.Priority;
            }
        }

        /// <summary>
        /// 注销相机：若注销的正是当前主相机，则降级选举节点树中 Tag=="MainCamera" 且优先级最高的相机。
        /// </summary>
        /// <param name="cam">相机。</param>
        public void UnregisterCamera(ICamera2D cam)
        {
            // 如果注销的正是当前主相机
            if (_currentMainCamera == cam || _currentMainCamera == null || !_currentMainCamera.Enabled)
            {
                // 降级方案：遍历节点树中所有启用的 ICamera2D，找出 Tag=="MainCamera" 且优先级最高的那个
                // 遍历只在主相机被销毁时触发
                _currentMainCamera = FindHighestPriorityMainCamera();
                _currentPriority = _currentMainCamera?.Priority ?? int.MinValue;
            }
        }

        private ICamera2D FindHighestPriorityMainCamera()
        {
            if (Current == null) return null;
            // 跨主场景 + 全部后代子场景查找 Tag=="MainCamera" 的最高优先级相机。
            // 这样子场景也可以携带自己的主相机（例如关卡子场景自管理相机），
            // 同时注册/注销路径不变：相机仍然挂在自己所属场景的节点上、由各场景 Exit → UnregisterAllCameras 清理。
            var allNodes = Scene.EnumerateAllNodesRecursive(Current);
            var cam = allNodes.
                SelectMany(n => n.Components).
                OfType<ICamera2D>().
                Where(cmp => cmp.Enabled && cmp.Tag != null && cmp.Tag.Equals("MainCamera")).
                MaxBy(c => c.Priority);
            return cam;
        }

        private GameTime GetScaledGameTime(GameTime gameTime, float timeScale)
        {
            if (timeScale == 1.0f)
            {
                return gameTime;
            }
            return new GameTime(gameTime.TotalGameTime, TimeSpan.FromTicks((long)(gameTime.ElapsedGameTime.Ticks * timeScale)));
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return _scenes.GetEnumerator();
        }

        void OnSceneAdded(object sender, SceneManagerEventArgs e)
        {
            SceneAdded?.Invoke(sender, e);
        }

        void OnSceneRemoved(object sender, SceneManagerEventArgs e)
        {
            SceneRemoved?.Invoke(sender, e);
        }

        void OnSceneChanged(object sendesr, EventArgs e)
        {
            SceneChanged?.Invoke(sendesr, e);
        }

        /// <summary>释放：销毁全部场景后释放基类。</summary>
        /// <param name="disposing">是否释放托管资源。</param>
        protected override void Dispose(bool disposing)
        {
            foreach (var scene in _scenes)
            {
                ((StoneEngine.Core.IEngineDisposable)scene).Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>场景集合变化事件参数，携带相关场景。</summary>
    public class SceneManagerEventArgs : EventArgs
    {
        /// <summary>发生变化的场景。</summary>
        public Scene Scene { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="scene">相关场景。</param>
        public SceneManagerEventArgs(Scene scene)
        {
            Scene = scene;
        }
    }
}
