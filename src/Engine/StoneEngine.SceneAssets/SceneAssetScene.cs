using System.Collections.Generic;
using System.Diagnostics;
using StoneEngine;
using StoneEngine.Core;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 场景资产场景：运行时/编辑器用 .scene.json 文档构建的可加载场景。
    /// <code>game.Scenes.Change(new SceneAssetScene(game, document));</code>
    /// </summary>
    public sealed class SceneAssetScene : Scene
    {
        private readonly SceneDocument _document;
        private readonly SceneComponentRegistry _registry;
        private readonly bool _declaresMainCamera;
        private readonly bool _isRootScene;

        /// <summary>
        /// 本场景是否允许基类<b>自动创建</b>一个默认主相机（<c>MainCameraNode</c>）。
        /// <para>
        /// = 构造参数 <c>declaresMainCamera</c> <b>且</b>文档自身没有声明主相机（<see cref="_documentDeclaresMainCamera"/>）。
        /// </para>
        /// <para>
        /// ★ 为什么必须看文档：<see cref="SceneBuilder"/> 会把文档里 <c>MainCameraNode</c> 上的相机标成
        /// <c>"MainCamera"</c> 且 <c>Priority=999</c>；而基类 <c>Initialize</c> 在<b>构建节点树之前</b>就已经
        /// 自动创建了另一个同样 <c>Priority=999</c> 的主相机 ⇒ 同一个场景里出现两个同级主相机，
        /// <c>SceneManager.FindHighestPriorityMainCamera</c> 的 <c>MaxBy</c> 结果取决于遍历顺序：
        /// 用户在编辑器里对 <c>MainCameraNode</c>（或任何被标为主相机的节点）的改动在 Play 里可能<b>完全没有生效</b>
        /// —— 表现为"相机失效 / 游戏不知道谁是主相机"。
        /// </para>
        /// <para>
        /// 判据只看<b>文档</b>（构造时就已持有，与"先 base.Initialize 还是先建树"的时序无关）。
        /// </para>
        /// </summary>
        public override bool DeclaresMainCamera => _declaresMainCamera && !_documentDeclaresMainCamera;

        /// <summary>文档里是否已经有节点声明了主相机（名字为 <c>MainCameraNode</c>，或组件标了 <c>主相机</c>）。</summary>
        private readonly bool _documentDeclaresMainCamera;

        /// <summary>
        /// 扫描文档：是否存在"会成为主相机"的节点。
        /// <list type="bullet">
        /// <item>节点名 <c>MainCameraNode</c>（既有约定，编辑器默认场景就是它）；</item>
        /// <item>节点上的相机组件属性 <c>IsMainCamera = true</c>（新约定：任何节点都能当主相机）。</item>
        /// </list>
        /// </summary>
        private bool DocumentDeclaresMainCamera(SceneDocument document)
        {
            bool found = false;
            string? activeCameraName = document.ActiveCamera;
            Walk(document.Root);
            return found;

            void Walk(SceneNodeData? data)
            {
                if (data == null || found) return;
                if (string.Equals(data.Name, "MainCameraNode", StringComparison.Ordinal)) { found = true; return; }
                if (!string.IsNullOrEmpty(activeCameraName)
                    && string.Equals(data.Name, activeCameraName, StringComparison.Ordinal))
                {
                    found = true;
                    return;
                }
                foreach (var comp in data.Components)
                {
                    if (comp.Properties == null) continue;
                    // 相机组件（SceneComponentRegistry 的键 = 类型全名）里 主相机 == true
                    if (!comp.Properties.TryGetValue("IsMainCamera", out var value) || value == null) continue;
                    if (value.Value.ValueKind == System.Text.Json.JsonValueKind.True) { found = true; return; }
                }
                foreach (var child in data.Children) Walk(child);
            }
        }


        /// <summary>本场景是否为组合场景的根场景（非子场景）。</summary>
        public bool IsRootScene => _isRootScene;

        /// <summary>本场景构建时使用的场景文档。</summary>
        public SceneDocument Document => _document;

        /// <summary>构建后由文档应用产生的告警（未知组件/属性等；初始化前为空）。</summary>
        public List<string> Warnings { get; } = new();

        /// <summary>构造场景资产场景。</summary>
        /// <param name="game">宿主游戏。</param>
        /// <param name="document">场景文档。</param>
        /// <param name="registry">组件注册表（null 用 <see cref="SceneComponentRegistry.Default"/>）。</param>
        /// <param name="declaresMainCamera">
        /// 是否允许本场景的 <c>MainCameraNode</c> 参与主相机选举，默认 <see langword="true"/>。
        /// 作为子场景装配时应传 <see langword="false"/>（详见 <see cref="SceneBuilder"/> 构造参数说明）。
        /// </param>
        /// <param name="isRootScene">
        /// 是否为组合场景的根场景，默认 <see langword="true"/>。
        /// <para>
        /// 只有根场景会把文档的 <see cref="SceneDocument.UsePhysics"/> 应用到<b>全局</b>物理控制器 ——
        /// 该开关是引擎级单例，若每个子场景都写一次，结果会取决于初始化顺序（后初始化的覆盖前面的）。
        /// 子场景传 <see langword="false"/> 以避免这种「谁最后初始化谁说了算」的隐式竞争。
        /// </para>
        /// </param>
        public SceneAssetScene(EngineGame game, SceneDocument document, SceneComponentRegistry? registry = null,
            bool declaresMainCamera = true, bool isRootScene = true) : base(game)
        {
            _document = document;
            _registry = registry ?? SceneComponentRegistry.Default;
            _declaresMainCamera = declaresMainCamera;
            _isRootScene = isRootScene;
            _documentDeclaresMainCamera = DocumentDeclaresMainCamera(document);
            Name = document.Name;
        }

        /// <summary>由文档构建节点树（在场景初始化阶段执行，节点添加不在遍历期，安全）。</summary>
        protected override void InitializeCore()
        {
            base.InitializeCore();
            var result = new SceneBuilder(_registry, _declaresMainCamera, _document.ActiveCamera)
                .Apply(this, _document);
            Warnings.AddRange(result.Warnings);
            foreach (var warning in result.Warnings)
                Debug.WriteLine("[SceneAssetScene] " + warning);
            // 按 TextureName 绑定 Sprite 纹理（资源缺失只告警）
            var warnings = new List<string>();
            SceneTextureBinder.Bind(Game, this, warnings);
            foreach (var warning in warnings)
                Debug.WriteLine("[SceneAssetScene] " + warning);

            // 按 FontName 绑定 Text 字体；未指定时注入内置默认字体（预览/播放可见）
            var fontWarnings = new List<string>();
            SceneFontBinder.Bind(Game, this, fontWarnings);
            foreach (var warning in fontWarnings)
                Debug.WriteLine("[SceneAssetScene] " + warning);

            // 按 ClipName 绑定 Animator 动画剪辑（.anim JSON → AnimationClipJson 装载）
            var animWarnings = new List<string>();
            SceneAnimationBinder.Bind(Game, this, animWarnings);
            // 状态机资产（.asm）同样按名装载（Binder 内部宽容，单节点失败不中断装配）
            SceneStateMachineBinder.Bind(Game, this, animWarnings);
            // AI 资产（.ainav/.aifsm）：导航网格 → ChaseAgentComponent/AIPerceptionComponent.Grid，
            // 状态机 → AIStateMachineComponent.LoadAsset（与编辑器 EditorScene 共用 SceneAIBinder）
            SceneAIBinder.Bind(Game, this, animWarnings);
            // 计时器事件（[TimerEventCallback]）：给场景内所有 Timer 挂上派发器。
            // 派发时机在 Tick 触发时，脚本实例每次重新解析 ⇒ 此处不必等脚本绑定完成。
            // （编辑态 EditorScene 不绑：编辑模式不执行游戏逻辑，与「不做物理求解」同一约定。）
            SceneTimerBinder.Bind(this, animWarnings);
            // 瓦片地图资产（.setmx）：TileMapRenderer.MapAssetName → TileMap.SetData
            // （渲染器随后经 DataChanged 自行装载瓦片集纹理）
            SceneTileMapBinder.Bind(Game, this, animWarnings);
            // 画布矢量内容（.cvsh）：CanvasNode.ShapeAssetName → CanvasShapeAsset → SetShapeAsset
            SceneCanvasBinder.Bind(Game, this, animWarnings);
            foreach (var warning in animWarnings)
                Debug.WriteLine("[SceneAssetScene] " + warning);

            // 按文档开关应用物理：启用时物理系统在当前场景装配刚体并参与求解。
            // 仅根场景负责写这个引擎级单例开关（子场景写了会互相覆盖，结果取决于初始化顺序）。
            if (_isRootScene)
            {
                var physics = StoneEngine.Physics.PhysicsController.Instance;
                if (physics != null)
                    physics.Enabled = _document.UsePhysics;
            }

            // 场景级时间流速：<b>每个场景各自应用</b>（引擎 Scene.Update 按场景应用，不重复计算层级；
            // 子场景也吃自己的 TimeScale）。负值非法 → 这边兜到 0（= 暂停更新）。
            TimeScale = _document.TimeScale < 0f ? 0f : _document.TimeScale;

            // 绑定 ScriptComponent → ScriptBehaviour（仅运行/Play 场景绑定；编辑视口 EditorScene 不调用）
            var scriptWarnings = new List<string>();
            SceneScriptBinder.Bind(Game, this, scriptWarnings);
            foreach (var warning in scriptWarnings)
            {
                // 同时进 DebugLog：独立运行 Player 会把它汇入 player.log（Debug.WriteLine 在 WinExe 下不可见）。
                Debug.WriteLine("[SceneAssetScene] " + warning);
                DebugLog.Warn("[SceneAssetScene] " + warning);
            }
        }
    }
}
