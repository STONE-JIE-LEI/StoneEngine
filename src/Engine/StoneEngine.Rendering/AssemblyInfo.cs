using System.Runtime.CompilerServices;

// ─────────────────────────────────────────────────────────────────────────────
//  RenderManager.Renderers / RenderLayers 自 2026-12-01 起为 internal：
//  两个集合都是运行时管线结构（渲染器按类型去重、图层顺序决定绘制批次并同步全局注册表）。
//  外部读用 GetRenderers() / GetRenderer<T>() / GetRenderLayers()；
//  注册渲染器走引擎装配流程，注册自定义图层走 RenderLayer.RegisterCustom。
//
//  ★ 刻意不给：StoneEngineScripts（脚本）、EmptyProject / GameDemo（模板游戏）。
// ─────────────────────────────────────────────────────────────────────────────
[assembly: InternalsVisibleTo("StoneEngine")]
[assembly: InternalsVisibleTo("StoneEngine.Tilemap")]
[assembly: InternalsVisibleTo("StoneEngine.GUI")]
[assembly: InternalsVisibleTo("StoneEngine.Particles")]
[assembly: InternalsVisibleTo("StoneEngine.Skeletal")]
[assembly: InternalsVisibleTo("StoneEngine.Player")]
[assembly: InternalsVisibleTo("StoneEngine.SceneAssets")]
[assembly: InternalsVisibleTo("StoneEngine.Save")]
[assembly: InternalsVisibleTo("StoneEngine.Editor")]
[assembly: InternalsVisibleTo("StoneEngine.ConsoleVerify")]
[assembly: InternalsVisibleTo("StoneEngine.Scaffold")]
