using System.Runtime.CompilerServices;

// ═════════════════════════════════════════════════════════════════════════════
//  集合访问的内部可见性（2026-12-01）
//
//  Scene.Nodes / Node.Children / Node.Components 已改为 internal：
//    · 这三个属性是 NodeTree / NodeCollection / ComponentCollection 本体（继承 Collection<T>），
//      拿到实例即可绕过遍历期延迟队列、挂载链与有序驱动表维护；
//    · 外部代码一律走 StoneEngine.API 的 NodeAPI / ComponentAPI。
//
//  下列程序集是「引擎仓库内部」—— 引擎各模块 + 官方编辑器/工具，允许直接访问集合。
//
//  ★ 刻意不在名单里（新增前请先想清楚）：
//    · StoneEngineScripts      —— 运行时脚本程序集。脚本是"外部使用者"，必须走静态 API；
//                                 一旦加进来，脚本就能 node.Components.Clear()，边界失效。
//    · EmptyProject / GameDemo —— 模板游戏。与"用编辑器创建的游戏"同等待遇：
//                                 游戏完全由用户控制，引擎允许它用 API 接管，而不是拿到内部集合。
// ═════════════════════════════════════════════════════════════════════════════

// —— 引擎模块 ——
[assembly: InternalsVisibleTo("StoneEngine.AI")]
[assembly: InternalsVisibleTo("StoneEngine.Animation")]
[assembly: InternalsVisibleTo("StoneEngine.Audio")]
[assembly: InternalsVisibleTo("StoneEngine.GUI")]
[assembly: InternalsVisibleTo("StoneEngine.ImGui")]
[assembly: InternalsVisibleTo("StoneEngine.Packaging")]
[assembly: InternalsVisibleTo("StoneEngine.Particles")]
[assembly: InternalsVisibleTo("StoneEngine.Physics")]
[assembly: InternalsVisibleTo("StoneEngine.Rendering")]
[assembly: InternalsVisibleTo("StoneEngine.Resources")]
[assembly: InternalsVisibleTo("StoneEngine.Runtime")]
[assembly: InternalsVisibleTo("StoneEngine.Save")]
[assembly: InternalsVisibleTo("StoneEngine.SceneAssets")]
[assembly: InternalsVisibleTo("StoneEngine.Script")]
[assembly: InternalsVisibleTo("StoneEngine.Skeletal")]
[assembly: InternalsVisibleTo("StoneEngine.Tilemap")]
[assembly: InternalsVisibleTo("StoneEngine.Triggers")]
[assembly: InternalsVisibleTo("StoneEngine.Video")]
[assembly: InternalsVisibleTo("StoneEngine.Utils")]
[assembly: InternalsVisibleTo("StoneEngine.Player")]
[assembly: InternalsVisibleTo("StoneEngine.Launcher")]

// —— 官方编辑器与工具（引擎仓库自带，不是"用户游戏"）——
[assembly: InternalsVisibleTo("StoneEngine.Editor")]
[assembly: InternalsVisibleTo("StoneEngine.TilemapEditor")]
[assembly: InternalsVisibleTo("StoneEngine.ConsoleVerify")]
[assembly: InternalsVisibleTo("StoneEngine.Scaffold")]
[assembly: InternalsVisibleTo("StoneEngine.SelfCheck")]
[assembly: InternalsVisibleTo("ScriptApiDocGen")]
