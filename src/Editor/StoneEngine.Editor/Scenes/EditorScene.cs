using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.SceneAssets;
using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Editor.Scenes
{
    /// <summary>
    /// 编辑场景：承载一个 <see cref="SceneDocument"/> 的实时构件（SceneBuilder 建树），
    /// 并挂编辑器自由相机（MainCamera，高优先级）。视口漫游/拾取/叠层通过本场景的相机与节点快照工作。
    /// </summary>
    public sealed class EditorScene : Scene
    {
        /// <summary>编辑场景恒为编辑器编辑态：AI 等自动模拟组件据此跳过逐帧模拟（F6/F5 用 SceneAssetScene，不受影响）。</summary>
        public override bool IsEditorScene => true;

        private readonly SceneComponentRegistry _registry;
        private readonly bool _createFreeCamera;

        /// <summary>当前编辑的文档（结构变更时由 EditorApp 重建整个场景实例）。</summary>
        public SceneDocument Document { get; }

        /// <summary>编辑器自由相机（<b>仅根编辑场景有</b>；子场景为 null）。</summary>
        /// <summary>
        /// 视口实际使用的相机。
        /// <para>
        /// ★ 2026-12-10：返回<b>当前场景的活跃相机</b>（= 游戏主相机 MainCameraNode），
        /// 而不是那台编辑器自由相机。这样"编辑里看到的画面 = 运行时画面"是<b>同一条渲染路径</b>，
        /// 不需要额外的"游戏相机模式"。
        /// </para>
        /// <para>
        /// 场景<b>没有</b>主相机时才回退到自由相机：否则视口/gizmo/拾取会因为没有相机而失效，
        /// 用户连节点都摆不了。
        /// </para>
        /// </summary>
        public Camera2D? EditorCamera
            // ★ 2026-12-13：视口**始终独立取景**（用户定调：不再为兼容性保留开关）。
            //   渲染相机 = Scenes.CameraOverride = 本场景自由相机；叠加层/gizmo/拾取必须用**同一台**，
            //   否则"取景框与画面各按一套变换"（改缩放才恢复的经典症状）。子场景无自由相机时回退活跃相机。
            => _freeCamera ?? (Game?.Scenes?.ActiveCamera as Camera2D);

        /// <summary>编辑器自由相机（仅当场景没有主相机时通过 <see cref="EditorCamera"/> 兜底使用）。</summary>
        private Camera2D? _freeCamera;

        /// <summary>
        /// 诊断：本场景是否创建了自由相机。
        /// <para>
        /// ★ 不能用 <see cref="EditorCamera"/> 判断：它现在是"活跃相机"的别名，子场景也会返回根场景的相机。
        /// 这个属性只反映"本场景有没有那台兜底自由相机"，子场景必须为 false（否则会和根相机抢渲染）。
        /// </para>
        /// </summary>
        public bool HasFreeCamera => _freeCamera != null;

        /// <summary>
        /// 编辑器自由相机实例（仅根编辑场景有）。「独立取景」开关开启时把它设为
        /// <see cref="SceneManager.CameraOverride"/>，让主相机退化为普通场景对象。
        /// </summary>
        public Camera2D? FreeCamera => _freeCamera;

        /// <summary>该相机是否为编辑器自由相机（视锥叠加跳过它，否则其框与视口边界重合）。</summary>
        public bool IsFreeCamera(Camera2D camera) => ReferenceEquals(camera, _freeCamera);

        /// <summary>本场景是否为组合场景的根（只有根持有自由相机）。</summary>
        public bool IsRootScene => _createFreeCamera;

        /// <summary>
        /// 本场景对应的工作区图节点（根场景为 <c>Workspace.Root</c>）。
        /// 用于「选择某个节点 → 把该节点所属场景设为活动场景」的反查。
        /// </summary>
        public SceneGraphNode? GraphNode { get; }

        /// <summary>节点快照（Initialize 后固定；供拾取/叠层遍历）。</summary>
        public IReadOnlyList<Node> NodesSnapshot { get; private set; } = Array.Empty<Node>();

        /// <summary>
        /// 重建节点快照（拾取器 <c>ScenePicker</c> 与 <see cref="FindNode"/> 都读它）。
        /// <para>
        /// 编辑器正常路径是"改结构 → ReloadScene → Initialize"，那时会自动重建；
        /// 但运行时直接挂/摘节点的场景（自检、脚本动态生成）不会经过 ReloadScene，
        /// 快照会过期 ⇒ 新节点点不中、FindNode 找不到。这里提供显式刷新入口。
        /// </para>
        /// </summary>
        public void RefreshNodesSnapshot()
            => NodesSnapshot = Scene.EnumerateAllNodesRecursive(this).ToArray();

        /// <summary>构建告警（打开含未知组件/属性的文件时可见）。</summary>
        public List<string> Warnings { get; } = new();

        /// <summary>
        /// 是否声明主相机。编辑器<b>只有根编辑场景</b>声明（它自己创建的自由相机），
        /// 子场景一律不声明 —— 全局只有一个视口，且多个同级优先级的相机并存的选举结果
        /// 取决于节点遍历顺序，没有确定语义。
        /// </summary>
        public override bool DeclaresMainCamera => _createFreeCamera;

        /// <summary>构造编辑场景。</summary>
        /// <param name="game">宿主游戏。</param>
        /// <param name="document">要编辑的场景文档。</param>
        /// <param name="registry">组件工厂注册表。</param>
        /// <param name="createFreeCamera">
        /// 是否创建编辑器自由相机（默认 true = 根编辑场景）。
        /// <b>组合场景的子场景必须传 false</b>，否则多个 100000 优先级的自由相机会互相抢占渲染相机。
        /// </param>
        /// <param name="graphNode">本场景对应的工作区图节点（跨场景反查用；可为 null）。</param>
        public EditorScene(EngineGame game, SceneDocument document, SceneComponentRegistry registry,
            bool createFreeCamera = true, SceneGraphNode? graphNode = null) : base(game)
        {
            Document = document;
            _registry = registry;
            _createFreeCamera = createFreeCamera;
            GraphNode = graphNode;
            Name = document.Name ?? "Editor";
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();

            if (!string.IsNullOrEmpty(Document.ClearColor))
            {
                try
                {
                    var el = JsonSerializer.SerializeToElement(Document.ClearColor);
                    ScreenClearColor = SceneAssetSerializer.ValueToClr(el, typeof(Color)) as Color?;
                }
                catch { }
            }

            var result = new SceneBuilder(_registry, DeclaresMainCamera).Apply(this, Document);
            Warnings.AddRange(result.Warnings);

            // —— 编辑器自由相机：只有根编辑场景创建 ——
            // ★ 2026-12-10：它<b>不再</b>带 Tag="MainCamera"、Priority 归 0 —— 编辑器相机不得参与
            //   游戏主相机选举。视口渲染/gizmo/拾取统一走 <see cref="EditorCamera"/>（= 场景主相机），
            //   只有场景没有主相机时才回退到这台自由相机（纯编排用途）。
            if (_createFreeCamera)
            {
                var camNode = new Node("EditorCamera");
                AddNode(camNode);
                _freeCamera = camNode.AddComponent<Camera2D>();
                _freeCamera.Priority = 0;
                _freeCamera.Position = Vector2.Zero;
                _freeCamera.Zoom = 1f;
            }

            RefreshNodesSnapshot();

            // 按 TextureName 绑定 Sprite 纹理（走编辑器已注册到 IResourceManager 的工程资产）
            var bindWarnings = new List<string>();
            SceneTextureBinder.Bind(Game, this, bindWarnings);
            Warnings.AddRange(bindWarnings);

            // 按 FontName 绑定 Text 字体；未指定时注入内置默认字体（保证预览有字可显）
            SceneFontBinder.Bind(Game, this, bindWarnings);
            SceneAnimationBinder.Bind(Game, this, bindWarnings);
            // 视频资产（.mp4/.webm/.mkv 等）：按 MediaPlayer.ClipName 装载 VideoClip 并呈现首帧/自动播放
            SceneVideoBinder.Bind(Game, this, bindWarnings);
            // 骨骼动画资产（.skel/.skatlas）：按 SkeletonRenderer.SkeletonAsset 装载并绑定（P0 空姿态，P1 起完整绑定）
            SceneSkeletonBinder.Bind(Game, this, bindWarnings);
            // 状态机资产（.asm）：按组件的 StateMachineAsset 装载并写入 Machine
            SceneStateMachineBinder.Bind(Game, this, bindWarnings);
            // AI 资产（.ainav / .aifsm）：按 ChaseAgentComponent / AIPerceptionComponent / AIStateMachineComponent
            // 的资产名装载并绑定（与 Player 共用 SceneAIBinder；失败只记 warning 不抛）
            SceneAIBinder.Bind(Game, this, bindWarnings);
            // 瓦片地图资产（.setmx）：按 TileMapRenderer.MapAssetName 装载并 SetData 到所属 TileMap 节点
            SceneTileMapBinder.Bind(Game, this, bindWarnings);
            // 画布矢量内容（.cvsh）：编辑时同样装载，保证"选中即可见"（无需烘焙）
            SceneCanvasBinder.Bind(Game, this, bindWarnings);
            Warnings.AddRange(bindWarnings);

            // 编辑模式绝不进行物理求解：刚体/碰撞体仅注册用于可视化与拾取，不参与 world.Step，
            // 否则编辑中挂上 RigidBody2D 节点会立即被重力拉下去。物理模拟只由 Play 模式
            // （SceneAssetScene 按 Document.UsePhysics）启用。
            var physics = StoneEngine.Physics.PhysicsController.Instance;
            if (physics != null)
                physics.Enabled = false;
        }

        /// <summary>按 Guid 在本场景快照中查找节点。</summary>
        public Node? FindNode(Guid guid) => NodesSnapshot.FirstOrDefault(n => n.Guid == guid);
    }
}
