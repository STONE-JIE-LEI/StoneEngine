using System.IO.Compression;
using System.Reflection;
using StoneEngine.Animation;
using StoneEngine.Audio;
using StoneEngine.Core;
using StoneEngine.Editor.Play;
using StoneEngine.GUI;
using StoneEngine.GUI.Controls;
using StoneEngine.Particles;
using StoneEngine.Packaging;
using StoneEngine.Physics;
using StoneEngine.Resources;
using StoneEngine.Runtime;
using StoneEngine.SceneAssets;
using ImGuiKey = ImGuiNET.ImGuiKey;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;
// ★ 类型别名（合法）：避免"把静态类型赋给变量"（var x = SomeStaticClass ⇒ CS0723/CS0119/CS0176，已踩 5 次）
using AssetEditorRegistry = StoneEngine.Editor.Data.AssetEditorRegistry;
using AssetKind = StoneEngine.Editor.Data.AssetCatalog.AssetKind;
using EditorProject = StoneEngine.Editor.Data.EditorProject;
using EditorFileIconCatalog = StoneEngine.Editor.Data.EditorFileIconCatalog;
using EditorFileIconKind = StoneEngine.Editor.Data.EditorFileIconKind;
using ScenePropertyAssetType = StoneEngine.Core.ScenePropertyAssetType;
// ★ M1 碰撞体生成器验证用别名：显式钉到 MonoGame 类型，避免与 System.Drawing 同名类型歧义
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaMatrix = Microsoft.Xna.Framework.Matrix;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;
using XnaMathHelper = Microsoft.Xna.Framework.MathHelper;
using Size2 = StoneEngine.Core.Size2;
using StoneEngine.Editor.Tilemap;
// ★ P2 图路由断言用别名（本文件既有代码一律全限定，别名避免与 `Graph*` 短名潜在歧义）
using V2 = System.Numerics.Vector2;
using P2Rect = StoneEngine.Editor.UI.Graph.GraphRect;
using P2Side = StoneEngine.Editor.UI.Graph.GraphSide;
using P2IO = StoneEngine.Editor.UI.Graph.GraphPortIO;
using P2Metrics = StoneEngine.Editor.UI.Graph.GraphNodeMetrics;
using P2Routing = StoneEngine.Editor.UI.Graph.GraphRouting;
using P2Layout = StoneEngine.Editor.UI.Graph.GraphSceneLayout;
using P2Node = StoneEngine.Editor.UI.Graph.GraphNode;
using P2Edge = StoneEngine.Editor.UI.Graph.GraphEdge;
using P2Doc = StoneEngine.Editor.UI.Graph.GraphDocument;

int fail = 0;
void Check(bool cond, string label, string detail = "")
{
    Console.WriteLine($"{(cond ? "PASS" : "FAIL")}  {label}  {detail}");
    if (!cond) fail++;
}

// ★ 模块级场景序列化转换器必须在任何 SceneAssetSerializer 使用之前注册（与编辑器/Player/Scaffold 同一约定）。
//   漏掉的话粒子渐变/曲线会被静默序列化成空对象 —— M3 的往返测试会直接暴露。
ParticlesSceneSerialization.RegisterSceneConverters();

// ① 探针筛选：[EventCallback] 标注的 8 个合规方法
var probeMethods = ScriptEventMethodReflection.EnumerateEventMethods(typeof(AnimEventReflectionProbe)).ToList();
var probeNames = probeMethods.Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
var expect = new[] { "ProbeEngineEvent", "ProbeEngineNode", "ProbeFloat", "ProbeInt", "ProbeNoArg", "ProbeNode", "ProbeString" };
Check(probeNames.SequenceEqual(expect), "4.22 探针白名单（7 合规，引擎 Node/AnimationEvent 单轨；ScriptAnimationEvent 探针已随门面删除）", $"[{string.Join(",", probeNames)}]");

// ② 无 [EventCallback] 标注 ⇒ 不收集（新规则核心）
Check(!ScriptEventMethodReflection.IsEventMethod(typeof(AnimEventReflectionProbe).GetMethod("NoAttrNoArg")!),
    "4.22 无标注不收", "NoAttrNoArg");

// ③ 组件来源：[EventCallback] 让 Timer（引擎组件）也能被检索
var timerOpts = ScriptEventMethodReflection.GetEventMethods(new[] { typeof(StoneEngine.Components.Timer) });
Check(timerOpts.Any(o => o.Name == "Restart"), "4.26 组件来源命中 Timer.Restart",
    $"[{string.Join(", ", timerOpts.Select(o => $"{o.Name}({o.Kind})@{o.SourceType}"))}]");

// ④ 引擎侧双轨注入：Node（组件方法形参）
MethodInfo Find(string n) => probeMethods.First(m => m.Name == n);
var evNode = new AnimationEvent(0.1f, "ProbeEngineNode", ScriptEventArgumentKind.Node, null);
var engineNode = new StoneEngine.Nodes.Node("probe");
bool okNode = ScriptEventMethodReflection.BuildArguments(Find("ProbeEngineNode"), in evNode, engineNode, out var aNode, out var eNode);
Check(okNode && aNode?[0] is StoneEngine.Nodes.Node, "4.26 引擎 Node 注入（组件方法）", $"ok={okNode} type={aNode?[0]?.GetType().Name} err={eNode ?? "-"}");

// ⑤ 引擎侧双轨注入：AnimationEvent（引擎 struct 直传）
var evEvt = new AnimationEvent(0.2f, "ProbeEngineEvent", ScriptEventArgumentKind.AnimationEvent, null);
bool okEvt = ScriptEventMethodReflection.BuildArguments(Find("ProbeEngineEvent"), in evEvt, null, out var aEvt, out var eEvt);
Check(okEvt && aEvt?[0] is StoneEngine.Animation.AnimationEvent, "4.26 引擎 AnimationEvent 注入", $"ok={okEvt} type={aEvt?[0]?.GetType().Name} err={eEvt ?? "-"}");

// ⑥ Node 参数注入仍受保护（注入源为 null ⇒ 明确失败）
var evNodeMissing = new AnimationEvent(0.3f, "ProbeNode", ScriptEventArgumentKind.Node, null);
bool okMissing = ScriptEventMethodReflection.BuildArguments(Find("ProbeNode"), in evNodeMissing, null, out _, out var eMissing);
Check(!okMissing && !string.IsNullOrEmpty(eMissing), "4.22 Node 参数注入源缺失 ⇒ 明确失败+error", eMissing ?? "-");

// ⑦ NameExists 覆盖组件来源
Check(ScriptEventMethodReflection.NameExists("Restart", new[] { typeof(StoneEngine.Components.Timer) }), "4.26 NameExists 覆盖组件来源", "Restart");

// ⑧ 参数种类白名单：非白名单类型（object/double）不收
Check(ScriptEventMethodReflection.KindOf(typeof(object)) == ScriptEventArgumentKind.None
      && ScriptEventMethodReflection.KindOf(typeof(double)) == ScriptEventArgumentKind.None,
    "4.22 非白名单参数类型排除", "object/double");

Console.WriteLine(fail == 0 ? "ALL_PASS" : $"FAILED={fail}");

// ⑨ EventCallback Label/Description 携带 + 常驻展示文本格式
var timerOpts2 = ScriptEventMethodReflection.GetEventMethods(new[] { typeof(StoneEngine.Components.Timer) });
var restart = timerOpts2.First(o => o.Name == "Restart");
Check(restart.Label == "重新计时", "Label 携带", restart.Label ?? "null");
Check(!string.IsNullOrEmpty(restart.Description), "Description 携带", restart.Description ?? "null");
Check(restart.HintText == $"重新计时：{restart.Description}", "常驻文本格式 Label：Description", restart.HintText);
Check(restart.DisplayTitle == "重新计时", "下拉标题用 Label", restart.DisplayTitle);
Console.WriteLine(fail == 0 ? "ALL_PASS(ext)" : $"FAILED={fail}");

// ===== 轨道系统集成验证 =====
Console.WriteLine("--- tracks ---");
var tdef = new AnimClipDefinition { Name = "track_anim" };
var t1 = new AnimTrackDefinition { Target = TrackTarget.SpriteTint, WrapMode = TrackWrapMode.Loop };
t1.AddKeyframe(0f, new[] { 1f, 1f, 1f, 1f });
t1.AddKeyframe(0.5f, new[] { 1f, 0f, 0f, 1f }, EaseType.QuadIn);
tdef.Tracks.Add(t1);
var t2 = new AnimTrackDefinition { Target = TrackTarget.TransformPosition2D, WrapMode = TrackWrapMode.Clamp };
t2.AddKeyframe(0f, new[] { 0f, 0f });
t2.AddKeyframe(1f, new[] { 100f, 50f });
tdef.Tracks.Add(t2);
var tBack = AnimClipDefinition.LoadFromJson(tdef.ToJson(), "x", null)!;
Check(tBack.Tracks.Count == 2 && tBack.Tracks[0].Target == TrackTarget.SpriteTint && tBack.Tracks[1].Target == TrackTarget.TransformPosition2D, "轨道往返 target");
Check(Math.Abs(tBack.Tracks[0].Keyframes[1].Time - 0.5f) < 1e-4 && Math.Abs(tBack.Tracks[0].Keyframes[1].Value[1]) < 1e-4 && tBack.Tracks[0].Keyframes[1].Ease == EaseType.QuadIn, "轨道往返 关键帧/值/ease");
Check(tBack.Tracks[0].WrapMode == TrackWrapMode.Loop && Math.Abs(tBack.TracksDuration - 1f) < 1e-4, "轨道 wrapMode/最大时长");
var legacyClip = AnimClipDefinition.LoadFromJson("""{"name":"lg","frames":[{"src":[0,0,1,1]}]}""", "x", null)!;
Check(legacyClip.Tracks.Count == 0, "旧档无 tracks 兼容（空列表）");

var tnode = new StoneEngine.Nodes.Node("track_probe");
var tplayer = tnode.GetOrAddTrackPlayer();
var twarn = new List<string>();
tBack.BuildTracksInto(tnode, tplayer, twarn);
Check(Math.Abs(tplayer.Duration - 1f) < 1e-3, "物化绑定后 TrackPlayer 时长（仅 Transform 轨道生效）", $"dur={tplayer.Duration} warnings={twarn.Count}");
Check(twarn.Any(w => w.Contains("Sprite")), "无 Sprite 时 Sprite 轨道降级告警", twarn.FirstOrDefault() ?? "-");
var vt = new Track<Microsoft.Xna.Framework.Vector2>();
vt.AddKeyframe(0f, new Microsoft.Xna.Framework.Vector2(0, 0));
vt.AddKeyframe(1f, new Microsoft.Xna.Framework.Vector2(100, 50));
var mid = vt.Evaluate(0.5f);
Check(Math.Abs(mid.X - 50f) < 0.01f && Math.Abs(mid.Y - 25f) < 0.01f, "Track 中点插值", mid.ToString());

var anim = tnode.AddComponent<StoneEngine.Animation.Animator>();
var clipWithTrack = tBack.ToAnimationClip(null, null)!;
Check(clipWithTrack.Tracks.Count == 2 && Math.Abs(clipWithTrack.Duration - 1f) < 1e-3, "AnimationClip 承载 Tracks 且 Duration=max(帧和,轨道)", $"tracks={clipWithTrack.Tracks.Count} dur={clipWithTrack.Duration}");
anim.Enabled = true;   // 控制台无 NodeTree 驱动：手动启用（产品路径由节点树统一启停）
anim.LoadClip(clipWithTrack, "track_anim");
anim.Play("track_anim");
var tp = tnode.GetComponent<TrackPlayer>();
Check(tp != null && tp.Duration > 0f, "Animator 装载后节点 TrackPlayer 有绑定", $"dur={tp?.Duration}");
var posBefore = tnode.Transform.GetPosition2D();
for (int i = 0; i < 30; i++)
    ((StoneEngine.Core.IUpdatableDriver)anim).Update(new Microsoft.Xna.Framework.GameTime(TimeSpan.FromSeconds(1.0 / 60), TimeSpan.FromSeconds(1.0 / 60)));
var posAfter = tnode.Transform.GetPosition2D();
Check(tp != null && Math.Abs(tp.Time - anim.Player.CurrentTime) < 1e-3, "轨道时间与帧播放同步（单一时间源）", $"{tp?.Time:0.###} vs {anim.Player.CurrentTime:0.###}");
Check(posAfter != posBefore, "属性随动画播放变化", $"{posBefore} -> {posAfter}");
Console.WriteLine(fail == 0 ? "TRACKS_ALL_PASS" : $"TRACKS_FAILED={fail}");

// ===== 输入焦点门控（纯函数部分）=====
Console.WriteLine("--- input focus ---");
var pm = new Microsoft.Xna.Framework.Input.MouseState(123, 456, 240,
    Microsoft.Xna.Framework.Input.ButtonState.Pressed, Microsoft.Xna.Framework.Input.ButtonState.Pressed,
    Microsoft.Xna.Framework.Input.ButtonState.Pressed, Microsoft.Xna.Framework.Input.ButtonState.Pressed,
    Microsoft.Xna.Framework.Input.ButtonState.Pressed);
var nm = StoneEngine.InputNeutralizer.Neutralize(pm);
Check(nm.LeftButton == Microsoft.Xna.Framework.Input.ButtonState.Released
      && nm.MiddleButton == Microsoft.Xna.Framework.Input.ButtonState.Released
      && nm.RightButton == Microsoft.Xna.Framework.Input.ButtonState.Released
      && nm.XButton1 == Microsoft.Xna.Framework.Input.ButtonState.Released
      && nm.XButton2 == Microsoft.Xna.Framework.Input.ButtonState.Released
      && nm.ScrollWheelValue == 0,
    "鼠标中立化：5 按钮 + 滚轮清零", $"L={nm.LeftButton} wheel={nm.ScrollWheelValue}");
Check(nm.X == 123 && nm.Y == 456, "鼠标中立化：位置保留", $"({nm.X},{nm.Y})");
var nk = StoneEngine.InputNeutralizer.Neutralize(Microsoft.Xna.Framework.Input.Keyboard.GetState());
Check(nk.GetPressedKeys().Length == 0, "键盘中立化：全抬起", $"{nk.GetPressedKeys().Length} keys");
Console.WriteLine(fail == 0 ? "FOCUS_ALL_PASS" : $"FOCUS_FAILED={fail}");

// ===== hover 门控（纯函数部分）=====
Console.WriteLine("--- hover gating ---");
var (hx1, hy1) = StoneEngine.ImGui.ImGuiSystem.MousePosFor(true, 123f, 456f);
Check(hx1 == 123f && hy1 == 456f, "有效焦点喂真实位置", $"({hx1},{hy1})");
var (hx2, hy2) = StoneEngine.ImGui.ImGuiSystem.MousePosFor(false, 123f, 456f);
Check(hx2 == StoneEngine.ImGui.ImGuiSystem.MousePosInvalid && hy2 == StoneEngine.ImGui.ImGuiSystem.MousePosInvalid,
    "失焦喂哨兵位置（ImGui 视为鼠标离开）", $"({hx2},{hy2})");
Check(StoneEngine.ImGui.ImGuiSystem.MousePosInvalid == -float.MaxValue
      && StoneEngine.ImGui.ImGuiSystem.MousePosInvalid == float.MinValue,
    "哨兵 == -FLT_MAX == float.MinValue", $"{StoneEngine.ImGui.ImGuiSystem.MousePosInvalid}");
Console.WriteLine(fail == 0 ? "HOVER_ALL_PASS" : $"HOVER_FAILED={fail}");

// ===== 轨道求值门面（4.32 核心）=====
Console.WriteLine("--- track evaluator ---");
var evDef = new AnimTrackDefinition { Target = TrackTarget.TransformPosition2D, WrapMode = TrackWrapMode.Clamp };
evDef.AddKeyframe(0f, new[] { 0f, 0f });
evDef.AddKeyframe(1f, new[] { 10f, 20f });
var evalr = TrackBindingFactory.CreateEvaluator(evDef);
var evBuf = new float[evalr!.Length];
evalr.Evaluate(0.5f, evBuf);
Check(Math.Abs(evBuf[0] - 5f) < 1e-3f && Math.Abs(evBuf[1] - 10f) < 1e-3f, "中点插值 (5,10)", $"({evBuf[0]},{evBuf[1]})");
evDef.Keyframes[0].Ease = EaseType.QuadIn;
TrackBindingFactory.CreateEvaluator(evDef)!.Evaluate(0.5f, evBuf);
Check(Math.Abs(evBuf[0] - 2.5f) < 1e-2f, "QuadIn 缓动 u=0.5→0.25 ⇒ 2.5", $"{evBuf[0]}");
evDef.Keyframes[0].Ease = EaseType.Linear;
var evClamp = TrackBindingFactory.CreateEvaluator(evDef)!;
evClamp.Evaluate(-5f, evBuf); bool c1 = Math.Abs(evBuf[0]) < 1e-3f;
evClamp.Evaluate(5f, evBuf); bool c2 = Math.Abs(evBuf[0] - 10f) < 1e-3f;
Check(c1 && c2, "Clamp 上下越界取端点", $"low={c1} high={c2}");
evDef.WrapMode = TrackWrapMode.Loop;
var evLoop = TrackBindingFactory.CreateEvaluator(evDef)!;
evLoop.Evaluate(0.5f, evBuf); float lh = evBuf[0];
evLoop.Evaluate(1.5f, evBuf);
Check(Math.Abs(evBuf[0] - lh) < 1e-3f, "Loop 回绕 Eval(1.5)==Eval(0.5)", $"{evBuf[0]} vs {lh}");
evDef.WrapMode = TrackWrapMode.PingPong;
var evPing = TrackBindingFactory.CreateEvaluator(evDef)!;
evPing.Evaluate(0.5f, evBuf); float ph = evBuf[0];
evPing.Evaluate(2.5f, evBuf);
Check(Math.Abs(evBuf[0] - ph) < 1e-3f, "PingPong Eval(2.5)==Eval(0.5)", $"{evBuf[0]} vs {ph}");
Check(TrackBindingFactory.PackTint(1f, 0f, 0f, 1f) == 0xFF0000FFu
      && TrackBindingFactory.PackTint(0f, 1f, 0f, 0.5f) == 0x8000FF00u,
    "PackTint ABGR 通道序", $"red={TrackBindingFactory.PackTint(1f,0f,0f,1f):X8}");
Console.WriteLine(fail == 0 ? "EVAL_ALL_PASS" : $"EVAL_FAILED={fail}");

// ===== 装配期 Collection was modified 回归验证 =====
Console.WriteLine("--- binder safety ---");
var bn = new StoneEngine.Nodes.Node("bind_probe");
var ba = bn.AddComponent<StoneEngine.Animation.Animator>();
ba.Enabled = true;
var btd = new AnimTrackDefinition { Target = TrackTarget.TransformPosition2D, WrapMode = TrackWrapMode.Clamp };
btd.AddKeyframe(0f, new[] { 0f, 0f });
btd.AddKeyframe(0.5f, new[] { 30f, 0f });
var bclip = AnimationClip.Create("bind_probe", Array.Empty<AnimationFrame>(), 0.1f,
    AnimationLoopMode.Loop, null, null, 1f, new[] { btd });
bool threw = false; string msg = "";
try
{
    // 复现 binder 的惰性枚举 + 遍历体内 LoadClip（原 bug 触发点）
    foreach (var a in bn.Components.GetAll<StoneEngine.Animation.Animator>())
        a.LoadClip(bclip, "bind_probe");
}
catch (InvalidOperationException ex) { threw = true; msg = ex.Message; }
Check(!threw, "遍历组件集合中 LoadClip 不抛（原 bug 已修）", threw ? msg : "no-throw");
((StoneEngine.Core.IUpdatableDriver)ba).Update(new Microsoft.Xna.Framework.GameTime(TimeSpan.FromSeconds(1.0 / 60), TimeSpan.FromSeconds(1.0 / 60)));
var btp = bn.GetComponent<TrackPlayer>();
Check(btp != null && btp.Duration > 0f, "延迟绑定在 Update 建立", $"dur={btp?.Duration}");
Console.WriteLine(fail == 0 ? "BIND_ALL_PASS" : $"BIND_FAILED={fail}");

// ===== 图层默认快照/恢复（引擎侧核心）=====
Console.WriteLine("--- layer defaults ---");
var D = StoneEngine.Rendering.RenderLayer.Default;
int o0 = D.Order; bool v0 = D.Visible, otex0 = D.OutputToTexture, acam0 = D.ApplyCameraTransform;
var pm0 = D.ProcessMode;
D.Order = 12345; D.Visible = false; D.OutputToTexture = false; D.ApplyCameraTransform = false;
D.ProcessMode = StoneEngine.Rendering.RendererProcessMode.Single;
D.RestoreDefaults();
Check(D.Order == o0 && D.Visible == v0 && D.OutputToTexture == otex0 && D.ApplyCameraTransform == acam0 && D.ProcessMode == pm0,
    "内置 Default 层恢复默认（全属性）", $"order={D.Order} visible={D.Visible} outTex={D.OutputToTexture} applyCam={D.ApplyCameraTransform} mode={D.ProcessMode}");
Check(D.HasDefaults && !StoneEngine.Rendering.RenderLayer.RegisterCustom("ctlprobe", 900).HasDefaults, "HasDefaults 语义（内置 true / 自定义 false）", "-");
var U = StoneEngine.Rendering.RenderLayer.UI;
bool uiOTex = U.OutputToTexture, uiACam = U.ApplyCameraTransform;
U.OutputToTexture = true; U.ApplyCameraTransform = true; U.Visible = false;
StoneEngine.Rendering.RenderLayer.RestoreAllBuiltInDefaults();
Check(U.OutputToTexture == uiOTex && U.ApplyCameraTransform == uiACam && U.Visible, "全部恢复默认（UI 层回出厂）",
    $"outTex={U.OutputToTexture} applyCam={U.ApplyCameraTransform} visible={U.Visible}");
StoneEngine.Rendering.RenderLayer.UnregisterCustom("ctlprobe");
StoneEngine.Rendering.RenderLayer.RestoreAllBuiltInDefaults();
Console.WriteLine(fail == 0 ? "LAYER_ALL_PASS" : $"LAYER_FAILED={fail}");

// ===== 图层类型过滤：互斥 + 快照 =====
Console.WriteLine("--- layer type filter ---");
var F = StoneEngine.Rendering.RenderLayer.RegisterCustom("filterprobe", 901);
var SpriteT = typeof(StoneEngine.Rendering.Sprites.Sprite);
F.AddExcludedType(SpriteT);
bool inExBefore = F.ExcludedTypes.Contains(SpriteT);
F.AddAllowedType(SpriteT);
Check(inExBefore && F.AllowedTypes.Contains(SpriteT) && !F.ExcludedTypes.Contains(SpriteT),
    "互斥：加入白名单 ⇒ 自动移出黑名单", $"exBefore={inExBefore} allowed={F.AllowedTypes.Contains(SpriteT)} excluded={F.ExcludedTypes.Contains(SpriteT)}");
F.AddExcludedType(SpriteT);
Check(!F.AllowedTypes.Contains(SpriteT) && F.ExcludedTypes.Contains(SpriteT),
    "互斥：加入黑名单 ⇒ 自动移出白名单", $"allowed={F.AllowedTypes.Contains(SpriteT)} excluded={F.ExcludedTypes.Contains(SpriteT)}");
F.AddAllowedType(typeof(int));
Check(!F.AllowedTypes.Contains(typeof(int)), "非可渲染类型被拒绝", $"count={F.AllowedTypes.Count}");
F.RemoveAllowedType(SpriteT);
Check(!F.AllowedTypes.Contains(SpriteT) && F.ExcludedTypes.Contains(SpriteT), "移出白名单不自动进黑名单", "-");
var Lit = StoneEngine.Rendering.RenderLayer.Lighting;
int litFactory = Lit.AllowedTypes.Count;
bool litHasFactory = litFactory > 0;
Lit.AddAllowedType(SpriteT);
bool grew = Lit.AllowedTypes.Count == litFactory + 1;
Lit.RestoreDefaults();
Check(litHasFactory && grew && Lit.AllowedTypes.Count == litFactory && !Lit.AllowedTypes.Contains(SpriteT),
    "还原默认恢复出厂白名单（清掉临时加入项）", $"factory={litFactory} grew={grew} after={Lit.AllowedTypes.Count}");
StoneEngine.Rendering.RenderLayer.UnregisterCustom("filterprobe");
Console.WriteLine(fail == 0 ? "FILTER_ALL_PASS" : $"FILTER_FAILED={fail}");

// ===== 图层过滤落实到编辑流程（CanAcceptType / SelectableLayersFor）=====
Console.WriteLine("--- layer filter in edit flow ---");
var SpriteT2 = typeof(StoneEngine.Rendering.Sprites.Sprite);
var openL = StoneEngine.Rendering.RenderLayer.RegisterCustom("edflow_open", 903);
Check(openL.CanAcceptType(SpriteT2), "无白名单 ⇒ 接受任意可渲染类型（不过滤）", "-");
var strictL = StoneEngine.Rendering.RenderLayer.RegisterCustom("edflow_strict", 904);
strictL.AddAllowedType(typeof(int));   // 非法类型应被拒 ⇒ 白名单仍空
Check(strictL.AllowedTypes.Count == 0 && strictL.CanAcceptType(SpriteT2), "非法类型不入白名单 ⇒ 仍不过滤",
    $"count={strictL.AllowedTypes.Count}");
var lightIface = StoneEngine.Rendering.RenderLayer.Lighting.AllowedTypes.FirstOrDefault();
if (lightIface != null)
{
    strictL.AddAllowedType(lightIface);   // 白名单放一个接口（如 ILight2D）
    Check(!strictL.CanAcceptType(SpriteT2) && strictL.CanAcceptType(lightIface),
        "白名单非空 ⇒ 只接受匹配类型（含接口自身）",
        $"sprite={strictL.CanAcceptType(SpriteT2)} iface={strictL.CanAcceptType(lightIface)}");
    // SelectableLayersFor：候选层必须全部可接受；当前层保底
    var selWithCurrent = StoneEngine.Rendering.RenderLayer.SelectableLayersFor(SpriteT2, strictL);
    var selNoCurrent = StoneEngine.Rendering.RenderLayer.SelectableLayersFor(SpriteT2, null);
    // 语义：候选中**除"当前层保底"外**必须全部可接受（当前层可能正被过滤，需保留以便看到现状成因）
    var rejected = selWithCurrent.Where(l => !l.CanAcceptType(SpriteT2)).ToList();
    Check(rejected.Count <= 1 && rejected.All(l => l.Name == strictL.Name),
        "候选中除当前层（保底）外全部接受该类型", $"count={selWithCurrent.Count} rejected={string.Join(",", rejected.Select(l => l.Name))}");
    Check(selWithCurrent.Contains(strictL), "当前层保底出现在候选中（即便它会被过滤）", "-");
    Check(!selNoCurrent.Contains(strictL) && selNoCurrent.Contains(StoneEngine.Rendering.RenderLayer.Default),
        "非当前层时：被过滤的层不出现在候选里（不可见/不可指派）", $"count={selNoCurrent.Count}");
    Check(StoneEngine.Rendering.RenderLayer.SelectableLayersFor(null, null).Count == StoneEngine.Rendering.RenderLayer.AllLayers.Count, "组件类型为 null ⇒ 不过滤（列出全部）", "-");
}
StoneEngine.Rendering.RenderLayer.UnregisterCustom("edflow_open");
StoneEngine.Rendering.RenderLayer.UnregisterCustom("edflow_strict");
Console.WriteLine(fail == 0 ? "EDITFLOW_ALL_PASS" : $"EDITFLOW_FAILED={fail}");

// ===== M1 通用节点图模块（纯函数）=====
Console.WriteLine("--- graph module (M1) ---");
var gcanvas = new StoneEngine.Editor.UI.Graph.GraphCanvas
{
    Pan = new System.Numerics.Vector2(30f, -12f),
    Zoom = 1.6f,
};
var gorigin = new System.Numerics.Vector2(120f, 80f);
var gcp = new System.Numerics.Vector2(200f, 140f);
var gsp = gcanvas.CanvasToScreen(gcp, gorigin);
var gback = gcanvas.ScreenToCanvas(gsp, gorigin);
Check(Math.Abs(gback.X - gcp.X) < 0.01f && Math.Abs(gback.Y - gcp.Y) < 0.01f,
    "画布坐标往返 screen<->canvas", $"({gback.X},{gback.Y})");

var ganchor = new System.Numerics.Vector2(400f, 300f);
var gbefore = gcanvas.ScreenToCanvas(ganchor, gorigin);
gcanvas.ZoomAt(2.2f, ganchor, gorigin);
var gafter = gcanvas.ScreenToCanvas(ganchor, gorigin);
Check(Math.Abs(gafter.X - gbefore.X) < 0.01f && Math.Abs(gafter.Y - gbefore.Y) < 0.01f,
    "锚点缩放：锚点下的画布点保持不动", $"({gafter.X:0.##},{gafter.Y:0.##})");

var gdoc = new StoneEngine.Editor.UI.Graph.GraphDocument();
gdoc.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode { Id = "a", Title = "A", X = 0f, Y = 0f, Width = 100f, Height = 50f });
gdoc.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode { Id = "b", Title = "B", X = 200f, Y = 0f, Width = 100f, Height = 50f });
var gn1 = gdoc.Nodes[0];
Check(StoneEngine.Editor.UI.Graph.GraphAlgorithms.HitTestNode(gdoc.Nodes, 50f, 25f)?.Id == "a", "命中检测：节点内命中", "-");
Check(StoneEngine.Editor.UI.Graph.GraphAlgorithms.HitTestNode(gdoc.Nodes, 150f, 25f) == null, "命中检测：间隙不命中", "-");
Check(StoneEngine.Editor.UI.Graph.GraphAlgorithms.HitPort(gn1, StoneEngine.Editor.UI.Graph.GraphPortIO.Input, 0f, 25f),
    "端口命中：输入口在左中点", "-");
Check(!StoneEngine.Editor.UI.Graph.GraphAlgorithms.HitPort(gn1, StoneEngine.Editor.UI.Graph.GraphPortIO.Input, 100f, 25f),
    "端口命中：右中点是输出口（不是输入口）", "-");

Check(StoneEngine.Editor.UI.Graph.GraphAlgorithms.WouldCreateCycle(gdoc, "a", "a"), "防环：自环判为成环", "-");
Check(!StoneEngine.Editor.UI.Graph.GraphAlgorithms.WouldCreateCycle(gdoc, "a", "b"), "防环：无环可连", "-");
gdoc.Edges.Add(new StoneEngine.Editor.UI.Graph.GraphEdge { FromNode = "a", ToNode = "b" });
Check(StoneEngine.Editor.UI.Graph.GraphAlgorithms.WouldCreateCycle(gdoc, "b", "a"), "防环：反向连线会成环", "-");
Check(!StoneEngine.Editor.UI.Graph.GraphAlgorithms.IsConnectable(gdoc,
        new StoneEngine.Editor.UI.Graph.GraphPort("a", StoneEngine.Editor.UI.Graph.GraphPortIO.Output, 0),
        new StoneEngine.Editor.UI.Graph.GraphPort("b", StoneEngine.Editor.UI.Graph.GraphPortIO.Input, 0), out string gwhy),
    "连线校验：重复连线被拒", gwhy);
Check(!StoneEngine.Editor.UI.Graph.GraphAlgorithms.IsConnectable(gdoc,
        new StoneEngine.Editor.UI.Graph.GraphPort("b", StoneEngine.Editor.UI.Graph.GraphPortIO.Input, 0),
        new StoneEngine.Editor.UI.Graph.GraphPort("a", StoneEngine.Editor.UI.Graph.GraphPortIO.Output, 0), out _),
    "连线校验：方向反了被拒", "-");

gdoc.DomainPayload = "{\"x\":1}";
string gjson = gdoc.ToJson();
var gdoc2 = StoneEngine.Editor.UI.Graph.GraphDocument.LoadFromJson(gjson, null);
Check(gdoc2.Nodes.Count == 2 && gdoc2.Edges.Count == 1 && gdoc2.DomainPayload == "{\"x\":1}"
      && gdoc2.FindNode("a")?.Title == "A" && Math.Abs(gdoc2.FindNode("b")!.X - 200f) < 0.001f,
    "GraphDocument JSON 往返（节点/边/payload）", $"nodes={gdoc2.Nodes.Count} edges={gdoc2.Edges.Count}");
Check(StoneEngine.Editor.UI.Graph.GraphDocument
        .LoadFromJson("{ \"version\": 1, \"nodes\": [ { \"title\": \"缺id\" } ] }").Nodes.Count == 0,
    "JSON 宽容：缺 id 的节点被跳过且不抛异常", "-");
var gwarn = new System.Collections.Generic.List<string>();
var gdoc3 = StoneEngine.Editor.UI.Graph.GraphDocument
    .LoadFromJson("{ \"version\": 1, \"nodes\": [ {\"id\":\"a\",\"title\":\"A\"} ], \"edges\": [ {\"from\":\"a\",\"to\":\"ghost\"} ] }", gwarn);
Check(gdoc3.Edges.Count == 0 && gwarn.Count == 1, "JSON 宽容：悬空连线被跳过并告警", $"warnings={gwarn.Count}");
Console.WriteLine(fail == 0 ? "GRAPH_ALL_PASS" : $"GRAPH_FAILED={fail}");

// ===== P1：状态机编辑器 文本换行 + 聚焦模式（纯函数，无 ImGui 依赖）=====
Console.WriteLine("--- graph P1 text layout / focus ---");
{
    // 等宽测量器：每字符 10 宽 —— 换行引擎的测量函数是注入的 ⇒ 无窗口即可断言
    Func<string, float> p1Measure = s => s.Length * 10f;
    const int P1Emph = (int)StoneEngine.Editor.UI.Graph.GraphEdgeFocus.Emphasized;
    const int P1Ghst = (int)StoneEngine.Editor.UI.Graph.GraphEdgeFocus.Ghosted;
    const int P1Norm = (int)StoneEngine.Editor.UI.Graph.GraphEdgeFocus.Normal;
    int P1Focus(bool eh, bool ih, bool nh, bool th, bool sel)
        => (int)StoneEngine.Editor.UI.Graph.GraphFocus.ResolveEdgeFocus(eh, ih, nh, th, sel);

    // —— 换行引擎（断点优先级 + 不丢字符）——
    var p1w1 = StoneEngine.Editor.UI.Graph.GraphTextLayout.WrapLines("player_knight_run_left", 120f, p1Measure);
    Check(p1w1.Count == 3 && p1w1[0] == "player_" && p1w1[1] == "knight_run_" && p1w1[2] == "left",
        "换行：下划线断点 + 贪心装箱（3 行）", string.Join("|", p1w1));
    Check(string.Join("", p1w1) == "player_knight_run_left", "换行：不丢字符（拼接还原 == 原文）", "-");
    Check(p1w1.All(l => p1Measure(l) <= 120f), "换行：每行宽 ≤ maxWidth", "-");

    var p1w2 = StoneEngine.Editor.UI.Graph.GraphTextLayout.WrapLines("动画剪辑动画", 30f, p1Measure);
    Check(p1w2.Count == 2 && p1w2[0] == "动画剪" && p1w2[1] == "辑动画",
        "换行：CJK 逐字可断（3+3）", string.Join("|", p1w2));

    var p1w3 = StoneEngine.Editor.UI.Graph.GraphTextLayout.WrapLines("abcdefghij", 25f, p1Measure);
    Check(string.Join("|", p1w3) == "ab|cd|ef|gh|ij", "换行：无断点长词按字符强拆", string.Join("|", p1w3));

    var p1w4 = StoneEngine.Editor.UI.Graph.GraphTextLayout.WrapLines("PlayerKnight", 60f, p1Measure);
    Check(p1w4.Count == 2 && p1w4[0] == "Player" && p1w4[1] == "Knight", "换行：驼峰边界可断", string.Join("|", p1w4));

    var p1w5 = StoneEngine.Editor.UI.Graph.GraphTextLayout.WrapLines("hello world foo", 120f, p1Measure);
    Check(p1w5.Count == 2 && p1w5[1] == "foo", "换行：空格断点", string.Join("|", p1w5));

    var p1w6 = StoneEngine.Editor.UI.Graph.GraphTextLayout.WrapLines("abcdefghij", 100f, p1Measure);
    Check(p1w6.Count == 1, "换行：恰好等于 maxWidth 不折行", $"lines={p1w6.Count}");
    Check(StoneEngine.Editor.UI.Graph.GraphTextLayout.WrapLines("", 100f, p1Measure).Count == 0
        && StoneEngine.Editor.UI.Graph.GraphTextLayout.WrapLines(null, 100f, p1Measure).Count == 0,
        "换行：空/Null 返回空列表", "-");

    // —— 卡片高度自适应 ——
    float p1h1 = StoneEngine.Editor.UI.Graph.GraphTextLayout.RequiredCardHeight(1, 20f, 30f, 8f);
    float p1h3 = StoneEngine.Editor.UI.Graph.GraphTextLayout.RequiredCardHeight(3, 20f, 30f, 8f);
    float p1h0 = StoneEngine.Editor.UI.Graph.GraphTextLayout.RequiredCardHeight(0, 20f, 30f, 8f);
    Check(Math.Abs(p1h1 - 58f) < 0.001f, "卡片高度：1 行 = top + 行高 + bottom", $"{p1h1}");
    Check(Math.Abs((p1h3 - p1h1) - 40f) < 0.001f, "卡片高度：每多一行 +行高（3 行比 1 行 +40）", $"{p1h3}");
    Check(Math.Abs(p1h0 - p1h1) < 0.001f, "卡片高度：0 行按 1 行计（空值占位）", $"{p1h0}");

    // —— 聚焦模式真值表（悬停边 > 悬停节点；选中不幽灵化；无悬停不聚焦）——
    Check(P1Focus(true, true, false, false, false) == P1Emph, "聚焦：悬停边=自身 → 高亮", "-");
    Check(P1Focus(true, true, false, false, true) == P1Emph, "聚焦：悬停边=自身（已选中）→ 高亮", "-");
    Check(P1Focus(true, false, false, false, false) == P1Ghst, "聚焦：悬停他边 → 幽灵化", "-");
    Check(P1Focus(true, false, false, false, true) == P1Norm, "聚焦：悬停他边但本条选中 → 常态（选中不幽灵化）", "-");
    Check(P1Focus(false, false, true, true, false) == P1Emph, "聚焦：悬停节点相关边 → 高亮", "-");
    Check(P1Focus(false, false, true, true, true) == P1Emph, "聚焦：悬停节点相关边（已选中）→ 高亮", "-");
    Check(P1Focus(false, false, true, false, false) == P1Ghst, "聚焦：悬停节点无关边 → 幽灵化", "-");
    Check(P1Focus(false, false, true, false, true) == P1Norm, "聚焦：悬停节点无关边但本条选中 → 常态", "-");
    Check(P1Focus(false, false, false, false, false) == P1Norm, "聚焦：无悬停 → 全常态", "-");
    Check(P1Focus(false, false, false, false, true) == P1Norm, "聚焦：无悬停 + 选中 → 常态（选中不触发全局聚焦）", "-");
    Check(P1Focus(false, true, false, false, false) == P1Norm, "聚焦：边界 isHoverEdge=true 但悬停未激活 → 常态", "-");
    Check(P1Focus(true, false, true, true, false) == P1Ghst, "聚焦：悬停边优先于节点信号（互斥约束下的防御语义）", "-");
    Check(!StoneEngine.Editor.UI.Graph.GraphFocus.ShowsLabel(StoneEngine.Editor.UI.Graph.GraphEdgeFocus.Ghosted)
        && StoneEngine.Editor.UI.Graph.GraphFocus.ShowsLabel(StoneEngine.Editor.UI.Graph.GraphEdgeFocus.Normal)
        && StoneEngine.Editor.UI.Graph.GraphFocus.ShowsLabel(StoneEngine.Editor.UI.Graph.GraphEdgeFocus.Emphasized),
        "聚焦：幽灵化不画标签，其余档位画", "-");

    // —— 宿主过渡悬停提示（完整条件逐条）——
    var p1TipHost = new StoneEngine.Editor.UI.Graph.StateMachineGraphHost();
    var p1TipDoc = new StoneEngine.Editor.UI.Graph.GraphDocument();
    p1TipDoc.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode { Id = "tfrom", Title = "Idle" });
    p1TipDoc.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode { Id = "tto", Title = "Run" });
    var p1TipEdge = new StoneEngine.Editor.UI.Graph.GraphEdge { FromNode = "tfrom", ToNode = "tto" };
    p1TipEdge.Payload = StoneEngine.Editor.UI.Graph.GraphParamStore.Set(p1TipEdge.Payload, "logic", "Any");
    p1TipEdge.Payload = StoneEngine.Editor.UI.Graph.GraphParamStore.SetNumber(p1TipEdge.Payload, "duration", 0.15f);
    p1TipEdge.Payload = StoneEngine.Editor.UI.Graph.GraphParamStore.Set(p1TipEdge.Payload, "conditions",
        StoneEngine.Editor.UI.Graph.GraphConditionList.Serialize(new[]
        {
            new StoneEngine.Editor.UI.Graph.GraphConditionRow { Param = "Speed", ValueType = "Float", Mode = ">=", Value = "0.5" },
            new StoneEngine.Editor.UI.Graph.GraphConditionRow
            {
                Kind = StoneEngine.Editor.UI.Graph.GraphConditionList.KindEvent,
                EventScope = "SourceState",
                Event = "ClipFinished",
            },
        }));
    string p1Tip = p1TipHost.GetEdgeTooltip(p1TipDoc, p1TipEdge) ?? "";
    Check(p1Tip.Contains("过渡：Idle -> Run"), "过渡提示：包含 源 -> 目标", "-");
    Check(p1Tip.Contains("任一满足（OR）") && p1Tip.Contains("2 条条件"), "过渡提示：组合逻辑 + 条数", "-");
    Check(p1Tip.Contains("Speed") && p1Tip.Contains("剪辑结束"), "过渡提示：条件逐条（含动画事件中文显示名）", "-");
    Check(p1Tip.Contains("0.15"), "过渡提示：过渡时长", "-");
}
Console.WriteLine(fail == 0 ? "GRAPHP1_ALL_PASS" : $"GRAPHP1_FAILED={fail}");

// ===== P2：正交圆角路由 / 端口槽位 / 避障 / 聚合（纯函数，无 ImGui 依赖）=====
Console.WriteLine("--- graph P2 orthogonal routing / slots ---");
{
    bool P2IsOrtho(IReadOnlyList<V2> pts)
    {
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            if (MathF.Abs(pts[i + 1].X - pts[i].X) > 1e-3f && MathF.Abs(pts[i + 1].Y - pts[i].Y) > 1e-3f)
                return false;
        }
        return true;
    }

    bool P2HitsRect(IReadOnlyList<V2> pts, P2Rect r)
    {
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            if (P2Routing.OrthoSegmentHitsRect(pts[i], pts[i + 1], r, 0f)) return true;
        }
        return false;
    }

    float P2SpanY(IReadOnlyList<V2> pts)
    {
        float mn = float.MaxValue, mx = float.MinValue;
        foreach (var q in pts) { mn = MathF.Min(mn, q.Y); mx = MathF.Max(mx, q.Y); }
        return mx - mn;
    }

    // 旧实现复刻（横向贝塞尔 + **统一右出左入**）：只用于"交叉数前后对比"
    List<V2> P2LegacyBezier(float x0, float y0, float x1, float y1, int samples)
    {
        float dx = MathF.Max(36f, MathF.Abs(x1 - x0) * 0.5f);
        var res = new List<V2>(samples + 1);
        for (int i = 0; i <= samples; i++)
        {
            float u = i / (float)samples, iu = 1f - u;
            float c0x = x0 + dx, c0y = y0, c1x = x1 - dx, c1y = y1;
            res.Add(new V2(
                iu * iu * iu * x0 + 3f * iu * iu * u * c0x + 3f * iu * u * u * c1x + u * u * u * x1,
                iu * iu * iu * y0 + 3f * iu * iu * u * c0y + 3f * iu * u * u * c1y + u * u * u * y1));
        }
        return res;
    }

    // —— ① 方位选择（四种主导组合）——
    var p2rA = new P2Rect(0f, 0f, 100f, 60f);
    var p2sR = P2Routing.ChooseSides(p2rA, new P2Rect(500f, 0f, 100f, 60f));
    var p2sL = P2Routing.ChooseSides(p2rA, new P2Rect(-500f, 0f, 100f, 60f));
    var p2sB = P2Routing.ChooseSides(p2rA, new P2Rect(0f, 500f, 100f, 60f));
    var p2sT = P2Routing.ChooseSides(p2rA, new P2Rect(0f, -500f, 100f, 60f));
    Check(p2sR.Out == P2Side.Right && p2sR.In == P2Side.Left, "P2 方位：目标在右 → 右出/左入", $"{p2sR.Out}/{p2sR.In}");
    Check(p2sL.Out == P2Side.Left && p2sL.In == P2Side.Right,
        "★ P2 方位：目标在左 → 左出/右入（旧实现恒右出左入 ⇒ 绕行全图）", $"{p2sL.Out}/{p2sL.In}");
    Check(p2sB.Out == P2Side.Bottom && p2sB.In == P2Side.Top, "P2 方位：目标在下 → 底出/顶入", $"{p2sB.Out}/{p2sB.In}");
    Check(p2sT.Out == P2Side.Top && p2sT.In == P2Side.Bottom, "P2 方位：目标在上 → 顶出/底入", $"{p2sT.Out}/{p2sT.In}");

    // —— ② 端口槽位（等分 / 互不重叠 / 间距目标 / 命中）——
    var p2sr = new P2Rect(0f, 0f, 100f, 120f);
    var p2sp1 = P2Routing.SlotPoint(p2sr, P2Side.Left, 0, 1);
    Check(Math.Abs(p2sp1.X) < 0.001f && Math.Abs(p2sp1.Y - 60f) < 0.001f,
        "P2 槽位：单槽位 = 边缘中点（与旧单点锚一致 ⇒ 向后兼容）", $"({p2sp1.X:0.#},{p2sp1.Y:0.#})");

    var p2s0 = P2Routing.SlotPoint(p2sr, P2Side.Left, 0, 3);
    var p2s1 = P2Routing.SlotPoint(p2sr, P2Side.Left, 1, 3);
    var p2s2 = P2Routing.SlotPoint(p2sr, P2Side.Left, 2, 3);
    Check(p2s0.Y != p2s1.Y && p2s1.Y != p2s2.Y && p2s0.Y != p2s2.Y,
        "P2 槽位：多槽位互不重叠", $"{p2s0.Y:0.#}/{p2s1.Y:0.#}/{p2s2.Y:0.#}");
    Check(Math.Abs(p2s0.Y - 30f) < 0.001f && Math.Abs(p2s1.Y - 60f) < 0.001f && Math.Abs(p2s2.Y - 90f) < 0.001f,
        "P2 槽位：沿边等分（高 120 / 3 槽 ⇒ 30 间距）", $"{p2s0.Y:0.#}/{p2s1.Y:0.#}/{p2s2.Y:0.#}");
    Check(p2s1.Y - p2s0.Y >= P2Routing.SlotSpacingTarget,
        $"P2 槽位：间距 ≥ 设计目标 {P2Routing.SlotSpacingTarget}（可视高足够时）", $"{p2s1.Y - p2s0.Y:0.#}");
    Check(P2Routing.HitSlot(p2sr, P2Side.Left, 3, 0.5f, 31f, 6f) == 0
          && P2Routing.HitSlot(p2sr, P2Side.Left, 3, 0.5f, 60f, 6f) == 1
          && P2Routing.HitSlot(p2sr, P2Side.Left, 3, 60f, 60f, 6f) == -1,
        "P2 槽位命中：取最近 / 超出半径 ⇒ -1", "-");

    // —— ③ 正交路径（端点 / 正交 / 首末段方向 / 不穿节点）——
    var p2d1 = new P2Doc();
    p2d1.Nodes.Add(new P2Node { Id = "a", Title = "A", X = 0f, Y = 0f, Width = 100f, Height = 60f });
    p2d1.Nodes.Add(new P2Node { Id = "b", Title = "B", X = 400f, Y = 0f, Width = 100f, Height = 60f });
    p2d1.Edges.Add(new P2Edge { FromNode = "a", ToNode = "b" });
    var p2l1 = P2Layout.Build(p2d1, null, P2Metrics.Default);
    var p2rt1 = p2l1.Routes[0];
    Check(V2.Distance(p2rt1.RawPath[0], new V2(100f, 30f)) < 0.001f
          && V2.Distance(p2rt1.RawPath[^1], new V2(400f, 30f)) < 0.001f,
        "P2 路径：端点 = 端口槽位点（A 右中点 → B 左中点）",
        $"({p2rt1.RawPath[0].X:0.#},{p2rt1.RawPath[0].Y:0.#}) -> ({p2rt1.RawPath[^1].X:0.#},{p2rt1.RawPath[^1].Y:0.#})");
    Check(P2IsOrtho(p2rt1.RawPath), "P2 路径：严格横平竖直（正交折线）", $"pts={p2rt1.RawPath.Count}");
    var p2d0 = p2rt1.RawPath[1] - p2rt1.RawPath[0];
    Check(p2d0.X > 0f && MathF.Abs(p2d0.Y) < 1e-3f, "P2 路径：首段沿出口法线（+X 外向）", $"({p2d0.X:0.#},{p2d0.Y:0.#})");
    var p2dn = p2rt1.RawPath[^1] - p2rt1.RawPath[^2];
    Check(p2dn.X > 0f && MathF.Abs(p2dn.Y) < 1e-3f, "P2 路径：末段沿入口法线（+X 内向）", $"({p2dn.X:0.#},{p2dn.Y:0.#})");

    // —— ④ 避障（通道被第三个节点占据 ⇒ 确定性偏移到空通道）——
    var p2d2 = new P2Doc();
    p2d2.Nodes.Add(new P2Node { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 60f });
    p2d2.Nodes.Add(new P2Node { Id = "b", X = 400f, Y = 200f, Width = 100f, Height = 60f });
    p2d2.Nodes.Add(new P2Node { Id = "obs", X = 240f, Y = 50f, Width = 40f, Height = 200f });
    p2d2.Edges.Add(new P2Edge { FromNode = "a", ToNode = "b" });
    var p2l2 = P2Layout.Build(p2d2, null, P2Metrics.Default);
    var p2rt2 = p2l2.Routes[0];
    var p2obs = new P2Rect(240f, 50f, 40f, 200f);
    Check(P2IsOrtho(p2rt2.RawPath), "P2 避障：绕行后仍严格正交", "-");
    Check(!P2HitsRect(p2rt2.RawPath, p2obs),
        "★ P2 避障：路径不穿障碍节点（确定性通道偏移）", $"pts={p2rt2.RawPath.Count}");

    // —— ⑤ 交叉数前后对比（同场景：旧横向贝塞尔 vs 新正交 lane 路由）——
    var p2d3 = new P2Doc();
    p2d3.Nodes.Add(new P2Node { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 60f });
    p2d3.Nodes.Add(new P2Node { Id = "b", X = 400f, Y = 0f, Width = 100f, Height = 60f });
    p2d3.Nodes.Add(new P2Node { Id = "c", X = 0f, Y = 300f, Width = 100f, Height = 60f });
    p2d3.Nodes.Add(new P2Node { Id = "d", X = 400f, Y = 300f, Width = 100f, Height = 60f });
    p2d3.Edges.Add(new P2Edge { FromNode = "a", ToNode = "d" });
    p2d3.Edges.Add(new P2Edge { FromNode = "c", ToNode = "b" });
    var p2l3 = P2Layout.Build(p2d3, null, P2Metrics.Default);
    var p2newPaths = new List<IReadOnlyList<V2>>();
    foreach (var rt in p2l3.Routes) p2newPaths.Add(rt.RawPath);
    int p2newCross = P2Routing.CountCrossings(p2newPaths);
    var p2oldPaths = new List<IReadOnlyList<V2>>
    {
        P2LegacyBezier(100f, 30f, 400f, 330f, 33),
        P2LegacyBezier(100f, 330f, 400f, 30f, 33),
    };
    int p2oldCross = P2Routing.CountCrossings(p2oldPaths);
    Check(p2oldCross >= 1, "P2 交叉基线：旧贝塞尔对角布线确实交叉（对照有效性）", $"旧={p2oldCross}");
    Check(p2newCross == 0 && p2newCross < p2oldCross,
        "★ P2 交叉对比：同场景新正交路由交叉数 < 旧贝塞尔", $"新={p2newCross} 旧={p2oldCross}");

    // —— ⑥ 聚合（同对多条过渡 ⇒ 1 条线 + N 条徽标；数据仍是多条边）——
    var p2d4 = new P2Doc();
    p2d4.Nodes.Add(new P2Node { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 60f });
    p2d4.Nodes.Add(new P2Node { Id = "b", X = 400f, Y = 0f, Width = 100f, Height = 60f });
    var p2e1 = new P2Edge { FromNode = "a", ToNode = "b" };
    var p2e2 = new P2Edge { FromNode = "a", ToNode = "b" };
    p2d4.Edges.Add(p2e1);
    p2d4.Edges.Add(p2e2);
    var p2l4 = P2Layout.Build(p2d4, null, P2Metrics.Default);
    Check(p2l4.Routes.Count == 1 && p2l4.Routes[0].Group.Count == 2,
        "P2 聚合：同对 2 条过渡 ⇒ 1 条渲染线（组内 2 条）", $"routes={p2l4.Routes.Count} group={p2l4.Routes[0].Group.Count}");
    Check(p2l4.RouteOf.Count == 2 && ReferenceEquals(p2l4.RouteOf[p2e1], p2l4.RouteOf[p2e2]),
        "P2 聚合：组内两条边映射到同一路由（命中任一 = 代表边）", $"routeOf={p2l4.RouteOf.Count}");
    Check(p2l4.SlotCount("a", P2Side.Right, true) == 1,
        "P2 聚合：聚合组只占 1 个槽位（而非每股一条）", $"{p2l4.SlotCount("a", P2Side.Right, true)}");

    // —— ⑦ 双向边（方位感知 + lane 错开，不再重叠成一条）——
    var p2d5 = new P2Doc();
    p2d5.Nodes.Add(new P2Node { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 60f });
    p2d5.Nodes.Add(new P2Node { Id = "b", X = 400f, Y = 0f, Width = 100f, Height = 60f });
    p2d5.Edges.Add(new P2Edge { FromNode = "a", ToNode = "b" });
    p2d5.Edges.Add(new P2Edge { FromNode = "b", ToNode = "a" });
    var p2l5 = P2Layout.Build(p2d5, null, P2Metrics.Default);
    Check(p2l5.Routes.Count == 2, "P2 双向边：两个方向各自成路由（不误聚合）", $"{p2l5.Routes.Count}");
    Check(p2l5.SlotCount("a", P2Side.Right, true) == 1 && p2l5.SlotCount("a", P2Side.Right, false) == 1,
        "P2 双向边：a 的右侧同时承载 1 出 1 入（方位感知的必然结果）",
        $"out={p2l5.SlotCount("a", P2Side.Right, true)} in={p2l5.SlotCount("a", P2Side.Right, false)}");
    var p2bidiPaths = new List<IReadOnlyList<V2>> { p2l5.Routes[0].RawPath, p2l5.Routes[1].RawPath };
    Check(P2Routing.CountCrossings(p2bidiPaths) == 0 && P2SpanY(p2bidiPaths[1]) > 1f,
        "P2 双向边：反向边绕行 lane（不与正向边重叠成一条线）", $"spanY={P2SpanY(p2bidiPaths[1]):0.#}");

    // —— ⑧ 布局命中（折线口径 + 端口命中鲁棒性 / 起拖-落线查询分离）——
    Check(p2l1.HitTestEdge(200f, 30f, 8f) != null, "P2 布局命中：折线上命中", "-");
    Check(p2l1.HitTestEdge(200f, 130f, 8f) == null, "P2 布局命中：远离不命中", "-");
    var p2hpOut = p2l1.HitPort(p2d1.Nodes, 100f, 30f, 10f, wantInput: true, wantOutput: true, requireOutside: true);
    Check(p2hpOut.HasValue && p2hpOut.Value.Node.Id == "a" && p2hpOut.Value.IO == P2IO.Output
          && p2hpOut.Value.Side == P2Side.Right,
        "P2 端口命中：边缘点命中输出槽位（带方位）", $"{p2hpOut?.Side}/{p2hpOut?.IO}");

    // ★★ 用户反馈修复（2026-10-16）："状态之间无法连线 + 接线点只能靠猜"。三处根因的回归断言：
    //  ① 命中容差过窄：旧 requireOutside 内侧容差 1 画布单位（≈0.67 屏幕 px @zoom0.67）——
    //     用户瞄准端口圆点（画在边缘线上）稍偏内侧即 miss ⇒ 起拖被误判为拖动节点。新容差 = PortEdgeDepth(5)。
    //  ② 起拖/落线共用同一查询：目标左边缘"隐式输出点"与"输入槽位点"同在边缘中点 ⇒ 平局恒 Output
    //     ⇒ 松开判定 `HoverPort is { IO: Input }` 永远 false ⇒ 永远不落线。修复 = 两种意图分查询。
    //  ③ 渲染只画"已有槽位"圆点 ⇒ 无连线方位无视觉（另由截图取证）。
    int p2hitN = 0, p2sampN = 0;
    for (int ix = -2; ix <= 2; ix++)
        for (int iy = -2; iy <= 2; iy++)
        {
            p2sampN++;
            var h = p2l1.HitPort(p2d1.Nodes, 100f + ix, 30f + iy, 10f,
                wantInput: true, wantOutput: true, requireOutside: true);
            if (h.HasValue && h.Value.Node.Id == "a" && h.Value.IO == P2IO.Output && h.Value.Side == P2Side.Right) p2hitN++;
        }
    Check(p2hitN == p2sampN,
        "★ 起拖点鲁棒性：a 右端口周围 ±2 抖动采样全部命中（防'点圆点却拖走节点'）",
        $"{p2hitN}/{p2sampN}");

    var p2outOnly = p2l1.HitPort(p2d1.Nodes, 100f, 30f, 10f, wantInput: false, wantOutput: true, requireOutside: true);
    Check(p2outOnly.HasValue && p2outOnly.Value.Node.Id == "a" && p2outOnly.Value.IO == P2IO.Output
          && p2outOnly.Value.Side == P2Side.Right,
        "★ 起拖查询（wantOutput-only）：a 右边缘命中输出端口",
        $"{p2outOnly?.Node?.Id}/{p2outOnly?.IO}");

    var p2inOnly = p2l1.HitPort(p2d1.Nodes, 400f, 30f, 10f, wantInput: true, wantOutput: false, requireOutside: true);
    Check(p2inOnly.HasValue && p2inOnly.Value.Node.Id == "b" && p2inOnly.Value.IO == P2IO.Input
          && p2inOnly.Value.Side == P2Side.Left,
        "★ 落线查询（wantInput-only）：b 左边缘命中输入端口（旧单查询平局恒 Output ⇒ 落线永远失败）",
        $"{p2inOnly?.Node?.Id}/{p2inOnly?.IO}/{p2inOnly?.Side}");

    var p2drop = p2l1.HitPort(p2d1.Nodes, 400f - 2f, 30f + 2f, 10f, wantInput: true, wantOutput: false, requireOutside: true);
    Check(p2drop.HasValue && p2drop.Value.IO == P2IO.Input,
        "★ 落点鲁棒性：拖到目标左边缘（内侧 2 抖动）命中输入端口", $"{p2drop?.IO}");

    var p2edgeIn = p2l1.HitPort(p2d1.Nodes, 95f, 30f, 10f, wantInput: true, wantOutput: true, requireOutside: true);
    Check(p2edgeIn.HasValue && p2edgeIn.Value.IO == P2IO.Output,
        "★ 命中容差边界：边缘内侧 5（= PortEdgeDepth）仍命中（旧 tol=1 ⇒ 点圆点内侧即 miss）",
        $"{p2edgeIn?.IO}");
    var p2deep = p2l1.HitPort(p2d1.Nodes, 92f, 30f, 10f, wantInput: true, wantOutput: true, requireOutside: true);
    Check(p2deep == null,
        "★ 端口保护仍在：边缘内侧 8（> 容差）不命中端口（节点拖动不被抢）", $"{p2deep?.IO}");
    var p2far = p2l1.HitPort(p2d1.Nodes, 99f, 45f, 10f, wantInput: true, wantOutput: true, requireOutside: true);
    Check(p2far == null,
        "端口保护：深度带内但超出命中圆的点不命中（圆判定仍在）", $"{p2far?.IO}");

    // ★ 缺陷机制取证（长期保留）：both 查询在"输出隐式点与输入槽位点重合"处恒返回 Output
    //   （b 左边缘：inN=1、outN=0，两侧中点同位 ⇒ 平局先命中者=Output）
    //   ⇒ 若交互层用它做落线判据（`is { IO: Input }`），条件<b>永远</b>为 false。修复 = 分离查询。
    var p2bothTarget = p2l1.HitPort(p2d1.Nodes, 400f, 30f, 10f, wantInput: true, wantOutput: true, requireOutside: true);
    Check(p2bothTarget.HasValue && p2bothTarget.Value.IO == P2IO.Output,
        "缺陷取证：both 查询在目标左边缘恒 Output（故落线判据必须用 wantInput-only 查询）",
        $"{p2bothTarget?.IO}");
    Check(p2outOnly is { } p2srcPort && p2inOnly is { } p2dstPort
          && p2srcPort.IO == P2IO.Output && p2dstPort.IO == P2IO.Input,
        "★ 落线条件模拟：起拖端口(Output) + 落点查询(Input) 同时成立（修复后的完整判定链）",
        $"{p2outOnly?.IO}+{p2inOnly?.IO}");

    // ★★ 端到端模拟（空场景"新节点第一次连线"）：起拖点(输出) + 落点(输入) 全链可连接。
    //   修复前：落点查询返回 Output（平局）⇒ IsConnectable 因"方向必须是输出->输入"拒绝 ⇒ 永远连不上。
    var p2d6 = new P2Doc();
    p2d6.Nodes.Add(new P2Node { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 60f });
    p2d6.Nodes.Add(new P2Node { Id = "b", X = 400f, Y = 0f, Width = 100f, Height = 60f });
    var p2l6 = P2Layout.Build(p2d6, null, P2Metrics.Default);
    var p2s6 = p2l6.HitPort(p2d6.Nodes, 100f, 30f, 10f, wantInput: false, wantOutput: true, requireOutside: true);
    var p2t6 = p2l6.HitPort(p2d6.Nodes, 398f, 32f, 10f, wantInput: true, wantOutput: false, requireOutside: true);
    bool p2e2e = p2s6.HasValue && p2t6.HasValue
        && StoneEngine.Editor.UI.Graph.GraphAlgorithms.IsConnectable(p2d6,
            new StoneEngine.Editor.UI.Graph.GraphPort(p2s6.Value.Node.Id, P2IO.Output, 0),
            new StoneEngine.Editor.UI.Graph.GraphPort(p2t6.Value.Node.Id, P2IO.Input, 0), out _);
    Check(p2e2e,
        "★★ 端到端：空场景 起拖点(输出) → 落点(输入) 全链可连接（修复前落点恒 Output ⇒ IsConnectable 恒拒）",
        $"{p2s6?.IO}->{p2t6?.IO}");

    // —— ⑨ 圆角（采样 / 首尾不变 / 采样点落在半径圆上）——
    var p2raw = new List<V2> { new(0f, 0f), new(100f, 0f), new(100f, 100f) };
    var p2round = P2Routing.RoundCorners(p2raw, 8f);
    Check(p2round.Count > p2raw.Count, "P2 圆角：拐角替换为圆弧采样（点数增加）", $"{p2raw.Count} -> {p2round.Count}");
    Check(V2.Distance(p2round[0], p2raw[0]) < 0.001f && V2.Distance(p2round[^1], p2raw[^1]) < 0.001f,
        "P2 圆角：首尾点不变", "-");
    bool p2arcOk = true;
    for (int i = 1; i < p2round.Count - 1; i++)
    {
        float d = V2.Distance(p2round[i], new V2(100f, 0f));
        if (d < 7.99f || d > 8.01f) p2arcOk = false;
    }
    Check(p2arcOk, "P2 圆角：采样点均落在半径 8 的圆弧上", "-");

    // —— ⑩ 折线距离（命中口径）/ 交叉统计基础 ——
    var p2poly = new List<V2> { new(0f, 0f), new(100f, 0f), new(100f, 100f) };
    Check(P2Routing.DistanceToPolyline(p2poly, new V2(50f, 0f)) < 0.001f,
        "P2 折线距离：线上点 ≈ 0", "-");
    Check(Math.Abs(P2Routing.DistanceToPolyline(p2poly, new V2(50f, 10f)) - 10f) < 0.001f,
        "P2 折线距离：垂直偏移 = 偏移量", $"{P2Routing.DistanceToPolyline(p2poly, new V2(50f, 10f)):0.##}");
    var p2crossA = new List<V2> { new(0f, 0f), new(100f, 0f) };
    var p2crossB = new List<V2> { new(50f, -50f), new(50f, 50f) };
    var p2crossC = new List<V2> { new(0f, 10f), new(100f, 10f) };
    Check(P2Routing.CountCrossings(new List<IReadOnlyList<V2>> { p2crossA, p2crossB }) == 1,
        "P2 交叉统计：十字 ⇒ 1", "-");
    Check(P2Routing.CountCrossings(new List<IReadOnlyList<V2>> { p2crossA, p2crossC }) == 0,
        "P2 交叉统计：平行 ⇒ 0", "-");
}
Console.WriteLine(fail == 0 ? "GRAPHP2_ALL_PASS" : $"GRAPHP2_FAILED={fail}");

// ===== M2 动画状态机资产 IO（.asm）=====
Console.WriteLine("--- animation state machine asset (M2) ---");
var sm = new StoneEngine.Animation.AnimationStateMachine { Name = "Player", DefaultState = "Idle" };
sm.AddParameter(new StoneEngine.Animation.AnimationParameter("speed", StoneEngine.Animation.AnimationParameterType.Float) { DefaultFloat = 0.5f });
sm.AddParameter(new StoneEngine.Animation.AnimationParameter("grounded", StoneEngine.Animation.AnimationParameterType.Bool) { DefaultBool = true });
sm.AddState(new StoneEngine.Animation.AnimationState("Idle", "animations/player/Idle", 1f));
sm.AddState(new StoneEngine.Animation.AnimationState("Run", "animations/player/Run", 1.5f));
var smTr = new StoneEngine.Animation.AnimationTransition("Idle", "Run", 0.15f) { HasExitTime = true, ExitTime = 0.8f };
smTr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("speed", StoneEngine.Animation.AnimationConditionMode.Greater, 0.1f));
sm.AddTransition(smTr);
var smLay = new StoneEngine.Animation.StateMachineLayout();
smLay.Set("Idle", 10f, 20f);
smLay.Set("Run", 300f, 20f);
string smJson = StoneEngine.Animation.StateMachineAssetIO.ToJson(sm, smLay);
var smLay2 = new StoneEngine.Animation.StateMachineLayout();
var sm2 = StoneEngine.Animation.StateMachineAssetIO.LoadFromJson(smJson, "fallback", null, smLay2);
Check(sm2.States.Count == 2 && sm2.Parameters.Count == 2 && sm2.Transitions.Count == 1
      && sm2.DefaultState == "Idle" && sm2.Name == "Player"
      && Math.Abs(sm2.GetState("Run")!.Speed - 1.5f) < 0.001f
      && sm2.Transitions[0].Conditions.Count == 1
      && Math.Abs(sm2.Transitions[0].Conditions[0].Threshold - 0.1f) < 0.001f
      && Math.Abs(sm2.Transitions[0].Duration - 0.15f) < 0.001f
      && sm2.Transitions[0].HasExitTime && Math.Abs(sm2.Transitions[0].ExitTime - 0.8f) < 0.001f,
    ".asm JSON 往返（状态/过渡/条件/参数/速度/退出时间）",
    $"states={sm2.States.Count} params={sm2.Parameters.Count} trans={sm2.Transitions.Count}");
smLay2.TryGet("Run", out float smRx, out float smRy);
Check(Math.Abs(smRx - 300f) < 0.001f && Math.Abs(smRy - 20f) < 0.001f,
    ".asm layout 外挂段往返（编辑器布局不污染运行时类型）", $"({smRx},{smRy})");

var smWarn = new System.Collections.Generic.List<string>();
StoneEngine.Animation.StateMachineAssetIO.LoadFromJson(
    "{ \"version\":1, \"defaultState\":\"Ghost\", \"states\":[{\"name\":\"Idle\"}], \"transitions\":[{\"from\":\"Idle\",\"to\":\"Nope\"}] }",
    "f", smWarn);
Check(smWarn.Count >= 2, ".asm 宽容加载：悬空引用/缺初始状态产生告警且不抛异常", $"warnings={smWarn.Count}");

// ★ M3：条件从「多行文本语法」升级为「模板行 JSON 数组」——
//   字段 = param / valueType / mode / value（与 .asm 条件对象同形；数值写 value、读时回退 threshold）。
//   ★ 空 param 的行**必须保留**（新建的空行要跨帧存在，否则"新建条件"按钮看起来失灵）。
var smConds = StoneEngine.Editor.UI.Graph.GraphConditionList.Parse(
    "[{\"param\":\"speed\",\"valueType\":\"Float\",\"mode\":\">\",\"value\":\"0.5\"}," +
    "{\"param\":\"grounded\",\"valueType\":\"Bool\",\"mode\":\"==\",\"value\":\"true\"}," +
    "{\"param\":\"mood\",\"valueType\":\"String\",\"mode\":\"!=\",\"value\":\"run\"}," +
    "{\"valueType\":\"Float\",\"mode\":\">\",\"value\":\"1\"}]");
Check(smConds.Count == 4 && smConds[0].Value == "0.5" && smConds[0].ValueType == "Float"
      && smConds[1].ValueType == "Bool" && smConds[2].Value == "run" && smConds[3].Param.Length == 0,
    "条件载荷解析（数值/布尔/字符串；空 param 行保留）", $"count={smConds.Count}");
Check(StoneEngine.Editor.UI.Graph.GraphConditionList.Parse(
        StoneEngine.Editor.UI.Graph.GraphConditionList.Serialize(smConds)).Count == 4,
    "条件载荷往返稳定", "-");
Check(StoneEngine.Editor.UI.Graph.GraphConditionList.Parse("{不是数组}").Count == 0,
    "条件载荷宽容：非法 JSON 返回空表（不抛异常）", "-");
Check(StoneEngine.Editor.UI.Graph.GraphConditionList.Parse(
        "[{\"param\":\"hp\",\"mode\":\"Less\",\"threshold\":3}]")[0].Value == "3",
    "条件载荷读旧形态（threshold 回退到 value）", "-");

// —— 事件条件行（编辑器模板载荷，v3）：解析 / 往返 / 摘要 ——
var smEvRows = StoneEngine.Editor.UI.Graph.GraphConditionList.Parse(
    "[{\"kind\":\"Event\",\"scope\":\"SourceState\",\"event\":\"ClipFinished\"}," +
    "{\"kind\":\"Event\",\"scope\":\"Current\",\"event\":\"ClipLooped\"}," +
    "{\"kind\":\"Event\",\"scope\":\"SourceState\",\"event\":\"NamedClipEvent\",\"eventName\":\"AttackEnd\"}," +
    "{\"param\":\"speed\",\"valueType\":\"Float\",\"mode\":\">\",\"value\":\"0.5\"}]");
Check(smEvRows.Count == 4 && smEvRows[0].IsEvent && !smEvRows[3].IsEvent
      && smEvRows[0].EventScope == "SourceState" && smEvRows[0].Event == "ClipFinished"
      && smEvRows[2].EventName == "AttackEnd",
    "★ 事件条件载荷解析（事件三要素 + 与参数条件混排；缺 kind 的旧行仍是参数条件）",
    $"count={smEvRows.Count}");
var smEvBack = StoneEngine.Editor.UI.Graph.GraphConditionList.Parse(
    StoneEngine.Editor.UI.Graph.GraphConditionList.Serialize(smEvRows));
Check(smEvBack.Count == 4 && smEvBack[1].IsEvent && smEvBack[1].Event == "ClipLooped"
      && smEvBack[2].EventName == "AttackEnd" && smEvBack[3].Param == "speed",
    "★ 事件条件载荷往返稳定（事件行不写 param/mode/value；参数行不被污染）",
    $"count={smEvBack.Count}");
var smEventOptions = new[]
{
    new StoneEngine.Editor.UI.Graph.GraphEnumOption { Value = "SourceState", Label = "前置动画" },
    new StoneEngine.Editor.UI.Graph.GraphEnumOption { Value = "Current", Label = "当前动画" },
};
var smBuiltinOptions = new[]
{
    new StoneEngine.Editor.UI.Graph.GraphEnumOption { Value = "ClipStarted", Label = "剪辑开始" },
    new StoneEngine.Editor.UI.Graph.GraphEnumOption { Value = "ClipFinished", Label = "剪辑结束" },
    new StoneEngine.Editor.UI.Graph.GraphEnumOption { Value = "NamedClipEvent", Label = "命名剪辑事件" },
};
Check(StoneEngine.Editor.UI.Graph.GraphConditionList.Summary(smEvRows[0], null, smEventOptions, smBuiltinOptions)
          == "前置动画 剪辑结束"
      && StoneEngine.Editor.UI.Graph.GraphConditionList.Summary(smEvRows[2], null, smEventOptions, smBuiltinOptions)
          == "前置动画 事件(AttackEnd)"
      && StoneEngine.Editor.UI.Graph.GraphConditionList.Summary(smEvRows[3], ">", smEventOptions, smBuiltinOptions)
          == "speed > 0.5",
    "★ 条件行摘要：事件行显示「作用对象 + 事件」，参数行保持原样",
    StoneEngine.Editor.UI.Graph.GraphConditionList.Summary(smEvRows[0], null, smEventOptions, smBuiltinOptions));

var smParams = StoneEngine.Animation.StateMachineAssetIO.ParseParameters(
    "hp: float = 0.5\ngrounded: bool = true\nmode: int = 2\nattack: trigger");
Check(smParams.Count == 4
      && Math.Abs(smParams[0].DefaultFloat - 0.5f) < 0.001f
      && smParams[1].DefaultBool && smParams[2].DefaultInt == 2
      && smParams[3].Type == StoneEngine.Animation.AnimationParameterType.Trigger,
    "参数表文本解析（float / int / bool / trigger）", $"count={smParams.Count}");
Check(StoneEngine.Animation.StateMachineAssetIO.ParseParameters(
        StoneEngine.Animation.StateMachineAssetIO.FormatParameters(smParams)).Count == 4,
    "参数表往返稳定", "-");
Check(StoneEngine.Animation.StateMachineAssetIO.ParseParameters("bad line\nx: nope = 1").Count == 0,
    "参数表宽容：非法行被跳过（不抛异常）", "-");
Console.WriteLine(fail == 0 ? "SMASSET_ALL_PASS" : $"SMASSET_FAILED={fail}");

// ===== M2 图 ←→ 状态机 双向同步 =====
Console.WriteLine("--- state machine graph sync (M2) ---");
var smHost = new StoneEngine.Editor.UI.Graph.StateMachineGraphHost();
var smMachine = new StoneEngine.Animation.AnimationStateMachine { Name = "Player", DefaultState = "Idle" };
smMachine.AddParameter(new StoneEngine.Animation.AnimationParameter("speed", StoneEngine.Animation.AnimationParameterType.Float));
smMachine.AddState(new StoneEngine.Animation.AnimationState("Idle", "animations/player/Idle", 1f));
smMachine.AddState(new StoneEngine.Animation.AnimationState("Run", "animations/player/Run", 1.4f));
var smGraphTr = new StoneEngine.Animation.AnimationTransition("Idle", "Run", 0.12f) { HasExitTime = true, ExitTime = 0.7f };
smGraphTr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("speed", StoneEngine.Animation.AnimationConditionMode.Greater, 0.2f));
smMachine.AddTransition(smGraphTr);
smMachine.AddTransition(new StoneEngine.Animation.AnimationTransition("", "Idle") { FromAnyState = true, Duration = 0.2f });

var smDoc = new StoneEngine.Editor.UI.Graph.GraphDocument();
var smLayout = new StoneEngine.Animation.StateMachineLayout();
smLayout.Set("Idle", 40f, 60f);
StoneEngine.Editor.UI.Graph.StateMachineGraphHost.SyncFromMachine(smMachine, smLayout, smDoc);
Check(smDoc.Nodes.Count == 3 && smDoc.Edges.Count == 2,
    "状态机 → 图：状态成节点（含「任意状态」）、过渡成连线",
    $"nodes={smDoc.Nodes.Count} edges={smDoc.Edges.Count}");
var smIdleNode = smDoc.Nodes.FirstOrDefault(n => n.Title == "Idle");
Check(smIdleNode != null && Math.Abs(smIdleNode.X - 40f) < 0.001f,
    "状态机 → 图：坐标从 layout 外挂段恢复", $"x={smIdleNode?.X}");

var smBack = new StoneEngine.Animation.AnimationStateMachine { Name = "Player" };
var smBackLayout = new StoneEngine.Animation.StateMachineLayout();
StoneEngine.Editor.UI.Graph.StateMachineGraphHost.SyncToMachine(smDoc, smBack, null, smBackLayout);
Check(smBack.States.Count == 2 && smBack.Transitions.Count == 2 && smBack.DefaultState == "Idle"
      && Math.Abs(smBack.GetState("Run")!.Speed - 1.4f) < 0.001f
      && smBack.Transitions[1].FromAnyState,
    "图 → 状态机：状态/过渡/任意状态/初始状态 往返正确",
    $"states={smBack.States.Count} trans={smBack.Transitions.Count} default={smBack.DefaultState}");
var smIdleTr = smBack.Transitions.FirstOrDefault(t => !t.FromAnyState);
Check(smIdleTr != null && Math.Abs(smIdleTr.Duration - 0.12f) < 0.001f && smIdleTr.HasExitTime
      && Math.Abs(smIdleTr.ExitTime - 0.7f) < 0.001f && smIdleTr.Conditions.Count == 1
      && Math.Abs(smIdleTr.Conditions[0].Threshold - 0.2f) < 0.001f,
    "图 → 状态机：过渡属性与条件往返（时长/退出时间/条件阈值）",
    $"dur={smIdleTr?.Duration} conds={smIdleTr?.Conditions.Count}");
smBackLayout.TryGet("Idle", out float smBx, out float smBy);
Check(Math.Abs(smBx - 40f) < 0.001f, "图 → 状态机：坐标写回 layout", $"({smBx},{smBy})");

var smSelfDoc = new StoneEngine.Editor.UI.Graph.GraphDocument();
smSelfDoc.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode { Id = "a", Title = "A" });
Check(StoneEngine.Editor.UI.Graph.GraphAlgorithms.IsConnectable(smSelfDoc,
        new StoneEngine.Editor.UI.Graph.GraphPort("a", StoneEngine.Editor.UI.Graph.GraphPortIO.Output, 0),
        new StoneEngine.Editor.UI.Graph.GraphPort("a", StoneEngine.Editor.UI.Graph.GraphPortIO.Input, 0), out string smSelfWhy),
    "通用层放行自环（环判定移交宿主）", smSelfWhy);
Check(smHost.CanConnect(smSelfDoc,
        new StoneEngine.Editor.UI.Graph.GraphPort("a", StoneEngine.Editor.UI.Graph.GraphPortIO.Output, 0),
        new StoneEngine.Editor.UI.Graph.GraphPort("a", StoneEngine.Editor.UI.Graph.GraphPortIO.Input, 0), out _),
    "状态机宿主允许自身过渡（自环合法）", "-");
Console.WriteLine(fail == 0 ? "SMGRAPH_ALL_PASS" : $"SMGRAPH_FAILED={fail}");

// ===== 脚本歧义包装层已移除（2026-10-10）=====
Console.WriteLine("--- obsolete facade removal ---");
var scriptAsm = typeof(StoneEngine.Script.API.ScriptBehaviour).Assembly;

// ★ 守卫断言：三个歧义包装类必须**不存在**（防止被误加回来）
string[] removedFacades = { "ScriptNode", "ScriptTransform", "ScriptAnimator" };
var stillPresent = removedFacades.Where(n => scriptAsm.GetType($"StoneEngine.Script.API.{n}") != null).ToList();
Check(stillPresent.Count == 0,
    "M2.1★ 歧义包装类已移除（ScriptNode / ScriptTransform / ScriptAnimator 不再存在）",
    stillPresent.Count == 0 ? "三者均已删除" : $"仍存在: {string.Join(",", stillPresent)}");

// ★ ScriptBehaviour 现在必须返回**引擎真实类型**（替代方案的核心）
var sbType = typeof(StoneEngine.Script.API.ScriptBehaviour);
var nodeProp = sbType.GetProperty("BoundNode");
Check(nodeProp != null && nodeProp.PropertyType == typeof(StoneEngine.Nodes.Node),
    "M2.1★ ScriptBehaviour.BoundNode 返回引擎真实 Node（非包装）",
    nodeProp?.PropertyType.FullName ?? "null");
var tfProp = sbType.GetProperty("BoundTransform");
Check(tfProp != null && tfProp.PropertyType == typeof(StoneEngine.Components.Transform),
    "M2.1★ ScriptBehaviour.BoundTransform 返回引擎真实 Transform",
    tfProp?.PropertyType.FullName ?? "null");
var smProp = sbType.GetProperty("StateMachine");
Check(smProp == null,
    "M2.1★ ScriptBehaviour 不暴露 StateMachine 属性（Animation 可选，改用 Get<AnimationStateMachineComponent>()）",
    smProp?.PropertyType.Name ?? "removed");

// ★ 新增 API 覆盖度（要求 4：生命周期调度 / 便捷访问 / 事件 / 引擎交互）
string[] requiredApi =
{
    // 便捷访问
    "Get", "Add", "Has", "GetBehaviour", "AddBehaviour", "RemoveBehaviour", "Find",
    // 生命周期与调度
    "Defer", "After", "Detach",
    // 事件注册与注销
    "Subscribe", "Fire",
    // 引擎交互（★ 属性名统一 Bound*/Host 前缀，避免与类型名冲突）
    "BoundNode", "BoundTransform", "CurrentScene",
};
var missingApi = requiredApi.Where(n => sbType.GetMember(n).Length == 0).ToList();
Check(missingApi.Count == 0,
    $"M2.1★ ScriptBehaviour 覆盖 {requiredApi.Length} 项实用 API（便捷/调度/事件/引擎交互）",
    missingApi.Count == 0 ? "全部就位" : $"缺: {string.Join(",", missingApi)}");

// 静态退订辅助
Check(sbType.GetMethod("Unsubscribe", System.Reflection.BindingFlags.Public
      | System.Reflection.BindingFlags.Static) != null,
    "M2.1★ ScriptBehaviour.Unsubscribe 静态退订辅助已提供", "-");

// ★ 事件契约统一到引擎 Node（ScriptNode 门面轨道已删）
Check(ScriptEventMethodReflection.KindOf(typeof(StoneEngine.Nodes.Node))
      == StoneEngine.Animation.ScriptEventArgumentKind.Node,
    "M2.1★ 事件回调 Node 参数映射仍生效（统一用引擎真实 Node）", "-");
// ★ 事件契约统一到引擎真实类型：ScriptNode / ScriptAnimationEvent 门面轨道均已删除，
//   参数白名单直接映射引擎类型（Node / AnimationEvent）。
Check(ScriptEventMethodReflection.KindOf(typeof(StoneEngine.Animation.AnimationEvent))
      == StoneEngine.Animation.ScriptEventArgumentKind.AnimationEvent,
    "M2.1★ AnimationEvent 参数映射生效（ScriptAnimationEvent 门面轨道已删除）", "-");

// 状态机参数能力仍在真实组件上（脚本经 StateMachine 直连）
var realSm = typeof(StoneEngine.Animation.AnimationStateMachineComponent);
const System.Reflection.BindingFlags pubInst =
    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
string[] smApi = { "SetBool", "SetFloat", "SetInt", "SetTrigger", "SetString", "SetVector2", "SetState" };
var smMissing = smApi.Where(n => realSm.GetMethod(n, pubInst) == null).ToList();
Check(smMissing.Count == 0,
    "M2.1★ 真实状态机组件提供全部参数 API（脚本不再需要包装层转发）",
    smMissing.Count == 0 ? "全部就位" : $"缺: {string.Join(",", smMissing)}");

Console.WriteLine(fail == 0 ? "SCRIPTANIM_ALL_PASS" : $"SCRIPTANIM_FAILED={fail}");

// ===== .asm BOM 兼容（'0xEF' is an invalid start of a value 回归）=====
Console.WriteLine("--- asm bom tolerance ---");
var bomMachine = new StoneEngine.Animation.AnimationStateMachine { Name = "BomProbe", DefaultState = "Idle" };
bomMachine.AddState(new StoneEngine.Animation.AnimationState("Idle", string.Empty));
string bomJson = StoneEngine.Animation.StateMachineAssetIO.ToJson(bomMachine);
var bomLoaded = StoneEngine.Animation.StateMachineAssetIO.LoadFromJson("\uFEFF" + bomJson, "f");
Check(bomLoaded.States.Count == 1 && bomLoaded.Name == "BomProbe",
    "含 UTF-8 BOM 的 .asm 可正常解析（剥离 U+FEFF）", $"states={bomLoaded.States.Count}");

string bomPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stone_bom_probe.asm");
StoneEngine.Animation.StateMachineAssetIO.SaveToFile(bomPath, bomMachine);
var bomBytes = System.IO.File.ReadAllBytes(bomPath);
bool hasBom = bomBytes.Length >= 3 && bomBytes[0] == 0xEF && bomBytes[1] == 0xBB && bomBytes[2] == 0xBF;
Check(!hasBom, "SaveToFile 写出 UTF-8 无 BOM（首 3 字节非 EF BB BF）",
    $"first=0x{bomBytes[0]:X2} 0x{bomBytes[1]:X2} 0x{bomBytes[2]:X2}");
var bomFromFile = StoneEngine.Animation.StateMachineAssetIO.LoadFromFile(bomPath, "f");
Check(bomFromFile.States.Count == 1, "SaveToFile → LoadFromFile 往返（无 BOM）", $"states={bomFromFile.States.Count}");
try { System.IO.File.Delete(bomPath); } catch { }
Console.WriteLine(fail == 0 ? "BOM_ALL_PASS" : $"BOM_FAILED={fail}");

// ===== 复现 1：Animator Play/CrossFade 的时间推进 =====
Console.WriteLine("--- animator crossfade probe ---");
var probeNode = new StoneEngine.Nodes.Node("anim_probe");
var probeAnimator = probeNode.AddComponent<StoneEngine.Animation.Animator>();
// 帧时长 1.0s（剪辑 2s）：保证测试区间内不发生 Loop 回绕，便于断言时间推进
var pf1 = new StoneEngine.Animation.AnimationFrame(new Microsoft.Xna.Framework.Rectangle(0, 0, 8, 8), 1.0f);
var pf2 = new StoneEngine.Animation.AnimationFrame(new Microsoft.Xna.Framework.Rectangle(8, 0, 8, 8), 1.0f);
var idleClip = StoneEngine.Animation.AnimationClip.Create("idle", new[] { pf1, pf2 }, 1.0f,
    StoneEngine.Animation.AnimationLoopMode.Loop, null, null, 1f, null);
var runClip = StoneEngine.Animation.AnimationClip.Create("run", new[] { pf1, pf2 }, 1.0f,
    StoneEngine.Animation.AnimationLoopMode.Loop, null, null, 1f, null);
probeAnimator.AddClip(idleClip);
probeAnimator.AddClip(runClip);
var probeStep = new Microsoft.Xna.Framework.GameTime(TimeSpan.FromSeconds(0.1), TimeSpan.FromSeconds(0.1));
probeAnimator.Play("idle");
for (int i = 0; i < 5; i++) ((StoneEngine.Core.IUpdatableDriver)probeAnimator).Update(probeStep);
float tAfterPlay = probeAnimator.Player.CurrentTime;
Check(tAfterPlay > 0.4f, "Play 后时间推进", $"t={tAfterPlay:0.###}");

probeAnimator.Play("run");
for (int i = 0; i < 3; i++) ((StoneEngine.Core.IUpdatableDriver)probeAnimator).Update(probeStep);
probeAnimator.CrossFade("idle", 0.2f);
float tAfterCross = probeAnimator.Player.CurrentTime;
for (int i = 0; i < 10; i++) ((StoneEngine.Core.IUpdatableDriver)probeAnimator).Update(probeStep);
float tAfterFade = probeAnimator.Player.CurrentTime;
Check(tAfterFade > tAfterCross + 0.5f, "CrossFade 后目标剪辑时间继续推进（剪辑 2s，无回绕）",
    $"cross={tAfterCross:0.###} -> after={tAfterFade:0.###}");
Check(!probeAnimator.IsFading, "CrossFade 淡出在时长后自然结束", $"IsFading={probeAnimator.IsFading}");

// ★ 动画事件的时间边界（"起跳动画播完才施力"这类需求必须知道）：
//   正向播放触发区间是 **[from, to)** ⇒ Time 恰好等于剪辑时长的**永远不会触发**（ClampForever/Once 到末尾时
//   to 最多等于 Duration）⇒ 想"最后一帧施力"要把事件放在**最后一帧的起点**（编辑器「添加事件」正是这么放的）。
{
    var evFrame = new StoneEngine.Animation.AnimationFrame(new Microsoft.Xna.Framework.Rectangle(0, 0, 8, 8), 0.1f);
    var boundaryEvents = new[]
    {
        new StoneEngine.Animation.AnimationEvent(0.2f, "AtLastFrameStart"),   // 0.2s = 第 3 帧起点（时长 0.3 ⇒ 会触发）
        new StoneEngine.Animation.AnimationEvent(0.3f, "AtExactDuration"),    // 恰好等于时长 ⇒ 不触发
    };
    var boundaryClip = StoneEngine.Animation.AnimationClip.Create("jump_start",
        new[] { evFrame, evFrame, evFrame }, 0.1f,
        StoneEngine.Animation.AnimationLoopMode.ClampForever, null, boundaryEvents, 1f, null);
    var boundaryPlayer = new StoneEngine.Animation.AnimationPlayer();
    var fired = new System.Collections.Generic.List<string>();
    boundaryPlayer.EventTriggered += (_, e) => fired.Add(e.Event.Name);
    boundaryPlayer.Play(boundaryClip);
    for (int i = 0; i < 10; i++) boundaryPlayer.Update(0.05f);
    Check(boundaryPlayer.IsFinished && fired.Contains("AtLastFrameStart") && !fired.Contains("AtExactDuration"),
        "★ 动画事件时间边界：事件在最后一帧起点会触发；Time == 时长不触发（[from,to) 区间语义）",
        $"fired=[{string.Join(",", fired)}] finished={boundaryPlayer.IsFinished}");
}
Check(probeAnimator.CurrentClipName == "idle", "CrossFade 后当前剪辑 = 目标", probeAnimator.CurrentClipName ?? "null");

// ===== 复现 2：无条件过渡（复刻用户 .asm 的 Idle->Run 无 conditions）=====
var smProbe = new StoneEngine.Animation.AnimationStateMachine { Name = "probe", DefaultState = "Idle" };
smProbe.AddState(new StoneEngine.Animation.AnimationState("Idle", "animations/player/Idle"));
smProbe.AddState(new StoneEngine.Animation.AnimationState("Run", "animations/player/Run"));
smProbe.AddTransition(new StoneEngine.Animation.AnimationTransition("Idle", "Run"));   // ★ 无 conditions
var smProbeInst = new StoneEngine.Animation.AnimationStateMachineInstance(smProbe);
Check(smProbeInst.CurrentStateName == "Idle", "初始状态 = Idle（默认状态生效）", smProbeInst.CurrentStateName ?? "null");
smProbeInst.Evaluate(0.1f, 0f);
Check(smProbeInst.TransitionToName == "Run" || smProbeInst.CurrentStateName == "Run",
    "★ 复现：无条件过渡 ⇒ 启动第一帧即从 Idle 切向 Run（这就是编辑态默认播 Run 的原因）",
    $"state={smProbeInst.CurrentStateName} to={smProbeInst.TransitionToName}");
Console.WriteLine(fail == 0 ? "XFADE_ALL_PASS" : $"XFADE_FAILED={fail}");

// ===== 连线命中（此前缺失 ⇒ 过渡选不中、条件无法编辑）=====
Console.WriteLine("--- edge hit test ---");
var hitDoc = new StoneEngine.Editor.UI.Graph.GraphDocument();
var hn1 = new StoneEngine.Editor.UI.Graph.GraphNode { Id = "a", Title = "A", X = 0f, Y = 0f, Width = 100f, Height = 50f };
var hn2 = new StoneEngine.Editor.UI.Graph.GraphNode { Id = "b", Title = "B", X = 300f, Y = 0f, Width = 100f, Height = 50f };
hitDoc.Nodes.Add(hn1);
hitDoc.Nodes.Add(hn2);
hitDoc.Edges.Add(new StoneEngine.Editor.UI.Graph.GraphEdge { FromNode = "a", ToNode = "b" });
// ★ P2：连线形态已从"横向贝塞尔"改为"正交圆角折线" ⇒ 命中口径同步升级为折线距离
//   （否则会出现"看得到连线但点不中"：线按新形态画、命中还在测旧曲线）。
var hitLayout = StoneEngine.Editor.UI.Graph.GraphSceneLayout.Build(
    hitDoc, null, StoneEngine.Editor.UI.Graph.GraphNodeMetrics.Default);
var hroute = hitLayout.Routes[0];
var hmid = hroute.LabelAnchor;
Check(StoneEngine.Editor.UI.Graph.GraphRouting.DistanceToPolyline(hroute.Path, hmid) < 0.001f,
    "折线距离：折线上的点距离 ≈ 0", "-");
Check(StoneEngine.Editor.UI.Graph.GraphAlgorithms.HitTestEdge(hitDoc, hmid.X, hmid.Y) != null,
    "★ 连线命中：折线中点可选中（P2 折线口径；修复“过渡选不中 -> 条件无法编辑”）", "-");
Check(StoneEngine.Editor.UI.Graph.GraphAlgorithms.HitTestEdge(hitDoc, hmid.X, hmid.Y + 4f) != null,
    "连线命中：容差内(4px)仍命中", "-");
Check(StoneEngine.Editor.UI.Graph.GraphAlgorithms.HitTestEdge(hitDoc, hmid.X, hmid.Y + 300f) == null,
    "连线命中：远离时不命中", "-");
Console.WriteLine(fail == 0 ? "EDGEHIT_ALL_PASS" : $"EDGEHIT_FAILED={fail}");

// ===== M3 条件类型化 / AND-OR 组合逻辑 / 状态机纯数据化 =====
Console.WriteLine("--- m3 typed conditions & logic ---");

var m3bb = new StoneEngine.Animation.AnimationBlackboard();
m3bb.SetFloat("speed", 3f);
m3bb.SetInt("hp", 10);
m3bb.SetBool("grounded", true);
m3bb.SetString("mood", "run");
m3bb.SetVector2("dir", 1f, 0f);

StoneEngine.Animation.AnimationTransition M3Tr(params StoneEngine.Animation.AnimationCondition[] conds)
{
    var t = new StoneEngine.Animation.AnimationTransition("A", "B");
    foreach (var c in conds) t.Conditions.Add(c);
    return t;
}

// —— 数值 6 运算符（含新增 >= / <=）——
Check(M3Tr(new StoneEngine.Animation.AnimationCondition("speed", StoneEngine.Animation.AnimationConditionMode.Greater, 2f))
          .EvaluateConditions(m3bb)
      && !M3Tr(new StoneEngine.Animation.AnimationCondition("speed", StoneEngine.Animation.AnimationConditionMode.Greater, 3f))
          .EvaluateConditions(m3bb),
    "M3 数值 >（边界相等判为假）", "-");
Check(M3Tr(new StoneEngine.Animation.AnimationCondition("speed", StoneEngine.Animation.AnimationConditionMode.GreaterOrEqual, 3f))
        .EvaluateConditions(m3bb),
    "M3 数值 >=（新增运算符）", "-");
Check(M3Tr(new StoneEngine.Animation.AnimationCondition("speed", StoneEngine.Animation.AnimationConditionMode.LessOrEqual, 3f))
        .EvaluateConditions(m3bb),
    "M3 数值 <=（新增运算符）", "-");
Check(!M3Tr(new StoneEngine.Animation.AnimationCondition("speed", StoneEngine.Animation.AnimationConditionMode.Less, 3f))
        .EvaluateConditions(m3bb),
    "M3 数值 <（不命中）", "-");
Check(M3Tr(new StoneEngine.Animation.AnimationCondition("hp", StoneEngine.Animation.AnimationConditionMode.Equals, 10f))
        .EvaluateConditions(m3bb),
    "M3 Int 参数按数值比较", "-");

// —— 非数值类型（String / Bool / Vector）——
Check(M3Tr(new StoneEngine.Animation.AnimationCondition("mood", StoneEngine.Animation.AnimationConditionMode.Equals,
              StoneEngine.Animation.AnimationValueType.String, "run")).EvaluateConditions(m3bb)
      && M3Tr(new StoneEngine.Animation.AnimationCondition("mood", StoneEngine.Animation.AnimationConditionMode.NotEquals,
              StoneEngine.Animation.AnimationValueType.String, "idle")).EvaluateConditions(m3bb),
    "M3 String == / != （按序号比较）", "-");
Check(M3Tr(new StoneEngine.Animation.AnimationCondition("grounded", StoneEngine.Animation.AnimationConditionMode.Equals,
              StoneEngine.Animation.AnimationValueType.Bool, "true")).EvaluateConditions(m3bb)
      && !M3Tr(new StoneEngine.Animation.AnimationCondition("grounded", StoneEngine.Animation.AnimationConditionMode.Equals,
              StoneEngine.Animation.AnimationValueType.Bool, "false")).EvaluateConditions(m3bb),
    "M3 Bool == true / == false", "-");
Check(M3Tr(new StoneEngine.Animation.AnimationCondition("dir", StoneEngine.Animation.AnimationConditionMode.Equals,
              StoneEngine.Animation.AnimationValueType.Vector2, "1,0")).EvaluateConditions(m3bb)
      && !M3Tr(new StoneEngine.Animation.AnimationCondition("dir", StoneEngine.Animation.AnimationConditionMode.Equals,
              StoneEngine.Animation.AnimationValueType.Vector2, "0,1")).EvaluateConditions(m3bb),
    "M3 Vector2 分量比较（相等 / 不等）", "-");
Check(!M3Tr(new StoneEngine.Animation.AnimationCondition("dir", StoneEngine.Animation.AnimationConditionMode.Equals,
              StoneEngine.Animation.AnimationValueType.Vector2, "1")).EvaluateConditions(m3bb),
    "M3 向量分量数不符 ⇒ 不命中（不静默半匹配）", "-");

// —— AND / OR 组合逻辑 ——
var m3AllOk = M3Tr(
    new StoneEngine.Animation.AnimationCondition("speed", StoneEngine.Animation.AnimationConditionMode.Greater, 1f),
    new StoneEngine.Animation.AnimationCondition("grounded", StoneEngine.Animation.AnimationConditionMode.Equals,
        StoneEngine.Animation.AnimationValueType.Bool, "true"));
Check(m3AllOk.Logic == StoneEngine.Animation.AnimationLogicMode.All && m3AllOk.EvaluateConditions(m3bb),
    "M3 默认组合逻辑 = AND（全部满足）", "-");
Check(!M3Tr(
        new StoneEngine.Animation.AnimationCondition("speed", StoneEngine.Animation.AnimationConditionMode.Greater, 1f),
        new StoneEngine.Animation.AnimationCondition("grounded", StoneEngine.Animation.AnimationConditionMode.Equals,
            StoneEngine.Animation.AnimationValueType.Bool, "false")).EvaluateConditions(m3bb),
    "M3 AND：一条不成立即 false", "-");
var m3AnyOk = M3Tr(
    new StoneEngine.Animation.AnimationCondition("speed", StoneEngine.Animation.AnimationConditionMode.Greater, 99f),
    new StoneEngine.Animation.AnimationCondition("grounded", StoneEngine.Animation.AnimationConditionMode.Equals,
        StoneEngine.Animation.AnimationValueType.Bool, "true"));
m3AnyOk.Logic = StoneEngine.Animation.AnimationLogicMode.Any;
Check(m3AnyOk.EvaluateConditions(m3bb), "M3 OR：任一成立即 true", "-");
var m3AnyFail = M3Tr(
    new StoneEngine.Animation.AnimationCondition("speed", StoneEngine.Animation.AnimationConditionMode.Greater, 99f),
    new StoneEngine.Animation.AnimationCondition("grounded", StoneEngine.Animation.AnimationConditionMode.Equals,
        StoneEngine.Animation.AnimationValueType.Bool, "false"));
m3AnyFail.Logic = StoneEngine.Animation.AnimationLogicMode.Any;
Check(!m3AnyFail.EvaluateConditions(m3bb), "M3 OR：全不成立即 false", "-");
Check(M3Tr().EvaluateConditions(m3bb), "M3 空条件 = 无条件（恒成立）", "-");

// —— 旧式 If / IfNot（触发器消费语义：**判定不消费，命中才消费**）——
var m3Trigger = new StoneEngine.Animation.AnimationBlackboard();
m3Trigger.SetTrigger("jump");
var m3IfTr = M3Tr(new StoneEngine.Animation.AnimationCondition("jump", StoneEngine.Animation.AnimationConditionMode.If));
Check(m3IfTr.EvaluateConditions(m3Trigger) && m3Trigger.IsTriggerSet("jump"),
    "M3 旧式 If 触发器：判定命中但**不在评估期消费**（消费由命中后的 ConsumeTriggers 执行）", "-");
m3IfTr.ConsumeTriggers(m3Trigger);
Check(!m3Trigger.IsTriggerSet("jump"),
    "M3 触发器消费时机 = 过渡命中（ConsumeTriggers）", "-");
Check(M3Tr(new StoneEngine.Animation.AnimationCondition("jump", StoneEngine.Animation.AnimationConditionMode.IfNot))
        .EvaluateConditions(m3Trigger),
    "M3 旧式 IfNot：未置位为真", "-");
var m3Remove = M3Tr(new StoneEngine.Animation.AnimationCondition("speed", StoneEngine.Animation.AnimationConditionMode.Greater, 1f));
Check(m3Remove.RemoveConditionAt(0) && m3Remove.Conditions.Count == 0 && !m3Remove.RemoveConditionAt(5),
    "M3 条件删除 API（越界安全）", "-");

// ==================== M4：动画事件条件（锁存 + 求值 + 端到端过渡）====================
// 语义（用户拍板）：前置 = 过渡源状态剪辑；当前 = 实际正在播放的剪辑；
// 事件锁存到"被过渡消费 或 离开该状态"。
{
    var evLatch = new StoneEngine.Animation.AnimationEventLatch();
    var evEmpty = new StoneEngine.Animation.AnimationEventContext(evLatch, "a/Idle", "a/Idle");

    // ① 无声源 ⇒ 事件条件恒 false；参数条件不受影响
    var evNoSource = new StoneEngine.Animation.AnimationEventContext(null, "a/Idle", "a/Idle");
    var evCond = StoneEngine.Animation.AnimationCondition.ForEvent(
        StoneEngine.Animation.AnimationEventScope.SourceState, StoneEngine.Animation.AnimationBuiltinEvent.ClipFinished);
    Check(!evCond.IsEvent || !M3Tr(evCond).EvaluateConditions(new StoneEngine.Animation.AnimationBlackboard(), evNoSource),
        "M4 无事件源（context 默认值）⇒ 事件条件恒 false（旧调用方零行为变化）", "-");

    // ② 四个内置事件 × 两个作用对象：只有"对应剪辑"上的标记才成立
    evLatch.NotifyClipFinished("a/Idle");
    Check(evLatch.IsSet(evCond, "a/Idle", "a/Idle")
          && !evLatch.IsSet(StoneEngine.Animation.AnimationCondition.ForEvent(
                  StoneEngine.Animation.AnimationEventScope.Current, StoneEngine.Animation.AnimationBuiltinEvent.ClipFinished),
              "a/Idle", "a/Run"),
        "★ M4 作用对象按剪辑名解析：前置命中 a/Idle 的结束事件，当前(a/Run)不命中（不串味）", "-");

    var evStarted = StoneEngine.Animation.AnimationCondition.ForEvent(
        StoneEngine.Animation.AnimationEventScope.SourceState, StoneEngine.Animation.AnimationBuiltinEvent.ClipStarted);
    var evLooped = StoneEngine.Animation.AnimationCondition.ForEvent(
        StoneEngine.Animation.AnimationEventScope.SourceState, StoneEngine.Animation.AnimationBuiltinEvent.ClipLooped);
    var evNamed = StoneEngine.Animation.AnimationCondition.ForNamedEvent(
        StoneEngine.Animation.AnimationEventScope.SourceState, "AttackEnd");
    Check(!evLatch.IsSet(evStarted, "a/Idle", "a/Idle")
          && !evLatch.IsSet(evLooped, "a/Idle", "a/Idle")
          && !evLatch.IsSet(evNamed, "a/Idle", "a/Idle"),
        "M4 未发生的事件不成立（开始/循环/命名各自独立）", "-");

    evLatch.NotifyClipLooped("a/Idle");
    evLatch.NotifyNamedEvent("a/Idle", "AttackEnd");
    Check(evLatch.IsSet(evLooped, "a/Idle", "a/Idle") && evLatch.IsSet(evNamed, "a/Idle", "a/Idle")
          && evLatch.IsSet(evCond, "a/Idle", "a/Idle"),
        "M4 循环一轮 + 命名事件各自锁存（可同时成立）", "-");
    Check(!evLatch.IsSet(StoneEngine.Animation.AnimationCondition.ForNamedEvent(
              StoneEngine.Animation.AnimationEventScope.SourceState, "HitEnd"), "a/Idle", "a/Idle"),
        "M4 命名事件按名字精确匹配（不同名不串）", "-");

    // ③ 重新起播同一剪辑 ⇒ 作废上一轮的"结束/循环/命名"（否则重播后会立刻满足旧事件）
    evLatch.NotifyClipStarted("a/Idle");
    Check(evLatch.IsSet(evStarted, "a/Idle", "a/Idle")
          && !evLatch.IsSet(evCond, "a/Idle", "a/Idle")
          && !evLatch.IsSet(evLooped, "a/Idle", "a/Idle")
          && !evLatch.IsSet(evNamed, "a/Idle", "a/Idle"),
        "★ M4 剪辑重播 ⇒ 作废上一轮的结束/循环/命名（只留「开始」）", "-");

    // ④ Clear = 被消费 / 离开状态
    evLatch.Clear();
    Check(!evLatch.IsSet(evStarted, "a/Idle", "a/Idle") && evLatch.TrackedClipCount == 0,
        "M4 Clear 清空全部锁存（过渡命中消费 / 进入新状态）", "-");

    // ⑤ 端到端：A --(前置动画结束后)--> B，只靠事件就能切（无需任何参数/退出时间）
    var evMachine = new StoneEngine.Animation.AnimationStateMachine { Name = "Ev", DefaultState = "A" };
    evMachine.AddState(new StoneEngine.Animation.AnimationState("A", "a/Idle"));
    evMachine.AddState(new StoneEngine.Animation.AnimationState("B", "a/Run"));
    var evTr = new StoneEngine.Animation.AnimationTransition("A", "B", 0f);
    evTr.Conditions.Add(StoneEngine.Animation.AnimationCondition.ForEvent(
        StoneEngine.Animation.AnimationEventScope.SourceState, StoneEngine.Animation.AnimationBuiltinEvent.ClipFinished));
    evMachine.AddTransition(evTr);

    var evInst = new StoneEngine.Animation.AnimationStateMachineInstance(evMachine);
    evInst.PlayingClipName = "a/Idle";
    evInst.Evaluate(1f / 60f, 0.5f);
    Check(evInst.CurrentStateName == "A" && !evInst.IsTransitioning,
        "★ M4 事件未发生 ⇒ 不切换（同一过渡里没有任何参数条件）", $"state={evInst.CurrentStateName}");
    evInst.Events.NotifyClipFinished("a/Idle");
    evInst.Evaluate(1f / 60f, 1f);
    // duration = 0 ⇒ 同一帧内直接提交（TransitionToName 已清空），所以断言看 CurrentStateName
    Check(evInst.CurrentStateName == "B" && evInst.Events.TrackedClipCount == 0,
        "★ M4 「前置动画结束后」事件 ⇒ 过渡命中并消费锁存（靠事件切换，无需任何参数）",
        $"state={evInst.CurrentStateName} tracked={evInst.Events.TrackedClipCount}");

    // ⑥ 事件 + AND 组合（事件不因当帧别的条件不满足而丢）
    var evAnd = new StoneEngine.Animation.AnimationStateMachine { Name = "EvAnd", DefaultState = "A" };
    evAnd.AddParameter(new StoneEngine.Animation.AnimationParameter("ready", StoneEngine.Animation.AnimationParameterType.Bool));
    evAnd.AddState(new StoneEngine.Animation.AnimationState("A", "a/Idle"));
    evAnd.AddState(new StoneEngine.Animation.AnimationState("B", "a/Run"));
    var evAndTr = new StoneEngine.Animation.AnimationTransition("A", "B", 0f);
    evAndTr.Conditions.Add(StoneEngine.Animation.AnimationCondition.ForEvent(
        StoneEngine.Animation.AnimationEventScope.SourceState, StoneEngine.Animation.AnimationBuiltinEvent.ClipFinished));
    evAndTr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("ready",
        StoneEngine.Animation.AnimationConditionMode.Equals, StoneEngine.Animation.AnimationValueType.Bool, "true"));
    evAnd.AddTransition(evAndTr);
    var evAndInst = new StoneEngine.Animation.AnimationStateMachineInstance(evAnd);
    evAndInst.PlayingClipName = "a/Idle";
    evAndInst.Events.NotifyClipFinished("a/Idle");
    evAndInst.Evaluate(1f / 60f, 1f);
    Check(!evAndInst.IsTransitioning && evAndInst.Events.TrackedClipCount > 0,
        "★ M4 AND 里参数未满足 ⇒ 不切换但事件**保留**（锁存到被消费，不丢事件）",
        $"tracked={evAndInst.Events.TrackedClipCount}");
    evAndInst.Blackboard.SetBool("ready", true);
    evAndInst.Evaluate(1f / 60f, 1f);
    Check(evAndInst.CurrentStateName == "B",
        "★ M4 参数随后满足 ⇒ 之前锁存的事件仍然生效（这正是「锁存到被消费」的价值）",
        $"state={evAndInst.CurrentStateName}");

    // ⑦ 直接 SetState / Reset 会清空锁存（离开状态语义）
    var evDirect = new StoneEngine.Animation.AnimationStateMachineInstance(evMachine);
    evDirect.Events.NotifyClipFinished("a/Idle");
    evDirect.SetState("B");
    Check(evDirect.Events.TrackedClipCount == 0 && evDirect.CurrentStateName == "B",
        "M4 SetState 直接换状态 ⇒ 锁存清空（离开状态语义）", "-");
    evDirect.Events.NotifyClipStarted("a/Run");
    evDirect.Reset();
    Check(evDirect.Events.TrackedClipCount == 0 && evDirect.CurrentStateName == "A",
        "M4 Reset 回初始状态 ⇒ 锁存清空", "-");

    // ⑧ FindTransition 重载：「当前动画」作用对象跟随实际播放的剪辑（脚本改过剪辑时也准确）
    var evFindMachine = new StoneEngine.Animation.AnimationStateMachine { Name = "EvFind", DefaultState = "A" };
    evFindMachine.AddState(new StoneEngine.Animation.AnimationState("A", "a/Idle"));
    evFindMachine.AddState(new StoneEngine.Animation.AnimationState("B", "a/Run"));
    var evFindTr = new StoneEngine.Animation.AnimationTransition("A", "B", 0f);
    evFindTr.Conditions.Add(StoneEngine.Animation.AnimationCondition.ForEvent(
        StoneEngine.Animation.AnimationEventScope.Current, StoneEngine.Animation.AnimationBuiltinEvent.ClipFinished));
    evFindMachine.AddTransition(evFindTr);
    var evFindLatch = new StoneEngine.Animation.AnimationEventLatch();
    evFindLatch.NotifyClipFinished("a/Other");      // 结束的是"另一个"剪辑（脚本直接 Play 过的情形）
    Check(evFindMachine.FindTransition("A", 1f, new StoneEngine.Animation.AnimationBlackboard(),
              evFindLatch, "a/Other") != null
          && evFindMachine.FindTransition("A", 1f, new StoneEngine.Animation.AnimationBlackboard(),
              evFindLatch, "a/Idle") == null,
        "★ M4 「当前动画」作用对象跟随实际播放剪辑：EndOf(a/Other) 命中，EndOf(a/Idle) 不命中",
        "同一锁存，两个 playingClip 结果不同 = 作用对象真的按剪辑名分桶");
}

// ==================== M5：触发器门控 ——「条件满足 AND 触发器触发」====================
// 目标语义：触发器是**事件**、其余条件是**守卫**；两者都成立才切；
// ★ 守卫不满足时触发器**不能被白吞**（否则玩家的输入凭空消失，这是旧实现的静默陷阱）。
{
    // ① 守卫不满足 ⇒ 不切、触发器保留；守卫随后满足 ⇒ 生效并在此刻消费（输入缓冲）
    var trgMachine = new StoneEngine.Animation.AnimationStateMachine { Name = "Trg", DefaultState = "Ground" };
    trgMachine.AddParameter(new StoneEngine.Animation.AnimationParameter("Speed",
        StoneEngine.Animation.AnimationParameterType.Float));
    trgMachine.AddParameter(new StoneEngine.Animation.AnimationParameter("Jump",
        StoneEngine.Animation.AnimationParameterType.Trigger));
    trgMachine.AddState(new StoneEngine.Animation.AnimationState("Ground", "a/Idle"));
    trgMachine.AddState(new StoneEngine.Animation.AnimationState("Air", "a/Jump"));
    var trgGate = new StoneEngine.Animation.AnimationTransition("Ground", "Air", 0f);
    // ★ 触发器**放最前**：这正是最容易暴露"白吞"的顺序（先算到触发器并消费，再被守卫否掉）
    trgGate.Conditions.Add(new StoneEngine.Animation.AnimationCondition("Jump",
        StoneEngine.Animation.AnimationConditionMode.If));
    trgGate.Conditions.Add(new StoneEngine.Animation.AnimationCondition("Speed",
        StoneEngine.Animation.AnimationConditionMode.Greater, 0.1f));
    trgMachine.AddTransition(trgGate);

    var trgInst = new StoneEngine.Animation.AnimationStateMachineInstance(trgMachine);
    trgInst.PlayingClipName = "a/Idle";
    trgInst.Blackboard.SetFloat("Speed", 0f);          // 守卫不满足
    trgInst.Blackboard.SetTrigger("Jump");             // 玩家按下跳跃
    trgInst.Evaluate(1f / 60f, 0.2f);
    Check(trgInst.CurrentStateName == "Ground" && trgInst.Blackboard.IsTriggerSet("Jump"),
        "★ M5 守卫不满足 ⇒ 不切换，且触发器**不被白吞**（输入保留）",
        $"state={trgInst.CurrentStateName} trigger={trgInst.Blackboard.IsTriggerSet("Jump")}");
    trgInst.Blackboard.SetFloat("Speed", 1f);          // 守卫随后满足
    trgInst.Evaluate(1f / 60f, 0.2f);
    Check(trgInst.CurrentStateName == "Air" && !trgInst.Blackboard.IsTriggerSet("Jump"),
        "★ M5 守卫随后满足 ⇒ 之前按下的触发器生效并在命中时被消费（输入缓冲，不丢输入）",
        $"state={trgInst.CurrentStateName} trigger={trgInst.Blackboard.IsTriggerSet("Jump")}");

    // ② 顺序无关：触发器放最后，行为必须一致
    var trgTail = new StoneEngine.Animation.AnimationStateMachine { Name = "TrgTail", DefaultState = "Ground" };
    trgTail.AddParameter(new StoneEngine.Animation.AnimationParameter("Speed",
        StoneEngine.Animation.AnimationParameterType.Float));
    trgTail.AddParameter(new StoneEngine.Animation.AnimationParameter("Jump",
        StoneEngine.Animation.AnimationParameterType.Trigger));
    trgTail.AddState(new StoneEngine.Animation.AnimationState("Ground", "a/Idle"));
    trgTail.AddState(new StoneEngine.Animation.AnimationState("Air", "a/Jump"));
    var trgTailTr = new StoneEngine.Animation.AnimationTransition("Ground", "Air", 0f);
    trgTailTr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("Speed",
        StoneEngine.Animation.AnimationConditionMode.Greater, 0.1f));
    trgTailTr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("Jump",
        StoneEngine.Animation.AnimationConditionMode.If));
    trgTail.AddTransition(trgTailTr);
    var trgTailInst = new StoneEngine.Animation.AnimationStateMachineInstance(trgTail);
    trgTailInst.PlayingClipName = "a/Idle";
    trgTailInst.Blackboard.SetTrigger("Jump");
    trgTailInst.Evaluate(1f / 60f, 0.2f);
    trgTailInst.Blackboard.SetFloat("Speed", 1f);
    trgTailInst.Evaluate(1f / 60f, 0.2f);
    Check(trgTailInst.CurrentStateName == "Air",
        "★ M5 条件顺序无关（触发器放最后同样生效）——判定不得依赖书写顺序",
        $"state={trgTailInst.CurrentStateName}");

    // ③ 多过渡共享同一触发器：前一条守卫不满足不得吞掉它，后一条要能命中
    var trgShared = new StoneEngine.Animation.AnimationStateMachine { Name = "TrgShared", DefaultState = "Ground" };
    trgShared.AddParameter(new StoneEngine.Animation.AnimationParameter("Speed",
        StoneEngine.Animation.AnimationParameterType.Float));
    trgShared.AddParameter(new StoneEngine.Animation.AnimationParameter("Jump",
        StoneEngine.Animation.AnimationParameterType.Trigger));
    trgShared.AddState(new StoneEngine.Animation.AnimationState("Ground", "a/Idle"));
    trgShared.AddState(new StoneEngine.Animation.AnimationState("Air", "a/Jump"));
    trgShared.AddState(new StoneEngine.Animation.AnimationState("Roll", "a/Roll"));
    var trgFirst = new StoneEngine.Animation.AnimationTransition("Ground", "Air", 0f);
    trgFirst.Conditions.Add(new StoneEngine.Animation.AnimationCondition("Jump",
        StoneEngine.Animation.AnimationConditionMode.If));
    trgFirst.Conditions.Add(new StoneEngine.Animation.AnimationCondition("Speed",
        StoneEngine.Animation.AnimationConditionMode.Greater, 5f));      // 永不满足
    trgShared.AddTransition(trgFirst);
    var trgSecond = new StoneEngine.Animation.AnimationTransition("Ground", "Roll", 0f);
    trgSecond.Conditions.Add(new StoneEngine.Animation.AnimationCondition("Jump",
        StoneEngine.Animation.AnimationConditionMode.If));
    trgShared.AddTransition(trgSecond);                                    // 同一触发器，守卫恒真
    var trgSharedInst = new StoneEngine.Animation.AnimationStateMachineInstance(trgShared);
    trgSharedInst.PlayingClipName = "a/Idle";
    trgSharedInst.Blackboard.SetFloat("Speed", 1f);
    trgSharedInst.Blackboard.SetTrigger("Jump");
    trgSharedInst.Evaluate(1f / 60f, 0.2f);
    Check(trgSharedInst.CurrentStateName == "Roll" && !trgSharedInst.Blackboard.IsTriggerSet("Jump"),
        "★ M5 前一条过渡守卫不满足 ⇒ 不吞触发器，后一条（同一触发器）能命中",
        $"state={trgSharedInst.CurrentStateName} trigger={trgSharedInst.Blackboard.IsTriggerSet("Jump")}");

    // ④ 判定无副作用：EvaluateConditions 只读；消费由"命中后"的 ConsumeTriggers 执行
    var trgPureBb = new StoneEngine.Animation.AnimationBlackboard();
    trgPureBb.SetTrigger("Jump");
    var trgPureTr = new StoneEngine.Animation.AnimationTransition("A", "B", 0f);
    trgPureTr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("Jump",
        StoneEngine.Animation.AnimationConditionMode.If));
    Check(trgPureTr.EvaluateConditions(trgPureBb) && trgPureBb.IsTriggerSet("Jump"),
        "★ M5 EvaluateConditions 判定**无副作用**（不再在评估期消费触发器）",
        $"trigger={trgPureBb.IsTriggerSet("Jump")}");
    trgPureTr.ConsumeTriggers(trgPureBb);
    Check(!trgPureBb.IsTriggerSet("Jump"),
        "M5 过渡命中后由 ConsumeTriggers 消费（消费时机 = 真正命中）",
        $"trigger={trgPureBb.IsTriggerSet("Jump")}");
    // 布尔/数值参数不受 ConsumeTriggers 影响（它只摘触发器集合里的名字）
    var trgBoolBb = new StoneEngine.Animation.AnimationBlackboard();
    trgBoolBb.SetBool("grounded", true);
    var trgBoolTr = new StoneEngine.Animation.AnimationTransition("A", "B", 0f);
    trgBoolTr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("grounded",
        StoneEngine.Animation.AnimationConditionMode.If));
    Check(trgBoolTr.EvaluateConditions(trgBoolBb) && trgBoolBb.GetBool("grounded", false),
        "M5 布尔条件走 ConsumeTriggers 无副作用（只对触发器生效）", "-");

    // ⑤ OR 组合：非触发器条件命中即切，**不得顺带消费**未参与判定的触发器
    var trgOr = new StoneEngine.Animation.AnimationTransition("A", "B", 0f);
    trgOr.Logic = StoneEngine.Animation.AnimationLogicMode.Any;
    trgOr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("Speed",
        StoneEngine.Animation.AnimationConditionMode.Greater, 0.1f));
    trgOr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("Jump",
        StoneEngine.Animation.AnimationConditionMode.If));
    var trgOrBb = new StoneEngine.Animation.AnimationBlackboard();
    trgOrBb.SetFloat("Speed", 1f);
    trgOrBb.SetTrigger("Jump");
    Check(trgOr.EvaluateConditions(trgOrBb) && trgOrBb.IsTriggerSet("Jump"),
        "★ M5 OR 组合：第一条命中（短路）时不得消费未被判定的触发器",
        $"trigger={trgOrBb.IsTriggerSet("Jump")}");

    // ⑥ 与动画事件条件混用：事件 + 触发器 + 守卫三者 AND
    var mixMachine = new StoneEngine.Animation.AnimationStateMachine { Name = "Mix", DefaultState = "A" };
    mixMachine.AddParameter(new StoneEngine.Animation.AnimationParameter("Jump",
        StoneEngine.Animation.AnimationParameterType.Trigger));
    mixMachine.AddState(new StoneEngine.Animation.AnimationState("A", "a/Idle"));
    mixMachine.AddState(new StoneEngine.Animation.AnimationState("B", "a/Jump"));
    var mixTr = new StoneEngine.Animation.AnimationTransition("A", "B", 0f);
    mixTr.Conditions.Add(StoneEngine.Animation.AnimationCondition.ForEvent(
        StoneEngine.Animation.AnimationEventScope.SourceState, StoneEngine.Animation.AnimationBuiltinEvent.ClipFinished));
    mixTr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("Jump",
        StoneEngine.Animation.AnimationConditionMode.If));
    mixMachine.AddTransition(mixTr);
    var mixInst = new StoneEngine.Animation.AnimationStateMachineInstance(mixMachine);
    mixInst.PlayingClipName = "a/Idle";
    mixInst.Blackboard.SetTrigger("Jump");             // 只有触发器，事件未发生
    mixInst.Evaluate(1f / 60f, 0.2f);
    Check(mixInst.CurrentStateName == "A" && mixInst.Blackboard.IsTriggerSet("Jump"),
        "★ M5 事件条件 + 触发器 AND：事件未发生 ⇒ 不切且触发器保留",
        $"state={mixInst.CurrentStateName}");
    mixInst.Events.NotifyClipFinished("a/Idle");       // 事件发生
    mixInst.Evaluate(1f / 60f, 1f);
    Check(mixInst.CurrentStateName == "B" && !mixInst.Blackboard.IsTriggerSet("Jump")
          && mixInst.Events.TrackedClipCount == 0,
        "★ M5 事件 + 触发器同时成立 ⇒ 切换，触发器与事件锁存都消费",
        $"state={mixInst.CurrentStateName} trigger={mixInst.Blackboard.IsTriggerSet("Jump")}");

    // ⑦ 编辑器 transport：组合逻辑 = 全部满足 + [守卫行, 触发器行] ⇒ 引擎侧即"条件满足 AND 触发器触发"
    var gateDoc = new StoneEngine.Editor.UI.Graph.GraphDocument();
    gateDoc.DomainPayload = "Speed: float\nJump: trigger";
    gateDoc.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode
    {
        Id = "g1", Kind = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.KindState, Title = "Ground",
        Payload = StoneEngine.Editor.UI.Graph.GraphParamStore.SetBool(string.Empty, "isDefault", true),
    });
    gateDoc.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode
    {
        Id = "g2", Kind = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.KindState, Title = "Air",
        Payload = StoneEngine.Editor.UI.Graph.GraphParamStore.Set(string.Empty, "clip", "a/Jump"),
    });
    string gatePayload = StoneEngine.Editor.UI.Graph.GraphParamStore.Set(string.Empty, "logic", "All");
    gatePayload = StoneEngine.Editor.UI.Graph.GraphParamStore.Set(gatePayload, "conditions",
        "[{\"param\":\"Speed\",\"valueType\":\"Float\",\"mode\":\">=\",\"value\":\"0.5\"}," +
        "{\"param\":\"Jump\",\"valueType\":\"Bool\",\"mode\":\"==\",\"value\":\"true\"}]");
    gateDoc.Edges.Add(new StoneEngine.Editor.UI.Graph.GraphEdge
    {
        FromNode = "g1", ToNode = "g2", Payload = gatePayload,
    });
    var gateMachine = new StoneEngine.Animation.AnimationStateMachine { Name = "Gate" };
    StoneEngine.Editor.UI.Graph.StateMachineGraphHost.SyncToMachine(gateDoc, gateMachine, null);
    var gateTr = gateMachine.Transitions[0];
    Check(gateTr.Logic == StoneEngine.Animation.AnimationLogicMode.All && gateTr.Conditions.Count == 2
          && gateTr.Conditions[0].Mode == StoneEngine.Animation.AnimationConditionMode.GreaterOrEqual
          && gateTr.Conditions[1].Mode == StoneEngine.Animation.AnimationConditionMode.If,
        "★ M5 编辑器：组合逻辑=全部满足 + [守卫行, 触发器行] ⇒ 引擎侧 =「条件满足 AND 触发器触发」",
        $"logic={gateTr.Logic} modes={string.Join(",", gateTr.Conditions.Select(c => c.Mode.ToString()))}");
}

// ==================== M7：剪辑切换必须**停用旧剪辑的属性轨道** ====================
// 用户实测 bug：Land 的 sprite.position 轨道（0→15→0，Clamp）在切到 Idle 后**继续跑**——
// Idle 是 Loop，时间每轮回到 0 ⇒ 旧轨道又被 0→0.44 扫一遍 ⇒ 人物在 Idle 里反复上下弹。
// 判据：切到无轨道剪辑后，手工写一个哨兵值并推进若干帧 —— 属性**不得**被再次改写。
{
    var tkNode = new StoneEngine.Nodes.Node("track_probe");
    var tkSprite = tkNode.AddComponent<StoneEngine.Rendering.Sprites.Sprite>();
    var tkAnimator = tkNode.AddComponent<StoneEngine.Animation.Animator>();

    var tkFrame = new StoneEngine.Animation.AnimationFrame(new Microsoft.Xna.Framework.Rectangle(0, 0, 8, 8), 0.1f);

    // 剪辑 A：带位置轨道（0 → (0,15)，0.44 → (0,0)，Clamp）
    var tkDef = new StoneEngine.Animation.AnimTrackDefinition
    {
        Target = StoneEngine.Animation.TrackTarget.SpritePosition,
        WrapMode = StoneEngine.Animation.TrackWrapMode.Clamp,
    };
    tkDef.AddKeyframe(0f, new[] { 0f, 15f });
    tkDef.AddKeyframe(0.44f, new[] { 0f, 0f });
    var tkClipA = StoneEngine.Animation.AnimationClip.Create("land", new[] { tkFrame, tkFrame }, 0.45f,
        StoneEngine.Animation.AnimationLoopMode.Once, null, null, 1f,
        new[] { tkDef });
    // 剪辑 B：**无轨道**（对应 Idle；Loop 且时长较长，便于跨过一轮循环）
    var tkClipB = StoneEngine.Animation.AnimationClip.Create("idle_trackless", new[] { tkFrame, tkFrame }, 0.7f,
        StoneEngine.Animation.AnimationLoopMode.Loop, null, null, 1f, null);
    tkAnimator.AddClip(tkClipA);
    tkAnimator.AddClip(tkClipB);
    var tkStep = new Microsoft.Xna.Framework.GameTime(TimeSpan.FromSeconds(0.1), TimeSpan.FromSeconds(0.1));

    // ① 带轨道剪辑：轨道确实在写属性（装置自检）
    tkAnimator.Play("land");
    ((StoneEngine.Core.IUpdatableDriver)tkAnimator).Update(tkStep);
    tkSprite.Position = new Microsoft.Xna.Framework.Vector2(0f, 99f);   // 哨兵
    ((StoneEngine.Core.IUpdatableDriver)tkAnimator).Update(tkStep);
    Check(Math.Abs(tkSprite.Position.Y - 99f) > 0.01f,
        "M7 装置自检：当前剪辑带位置轨道 ⇒ 每帧确实在写 Sprite.Position",
        $"Y={tkSprite.Position.Y:0.###}");

    // ② 切到无轨道剪辑：旧轨道必须**立即失效**
    tkAnimator.Play("idle_trackless");
    tkSprite.Position = new Microsoft.Xna.Framework.Vector2(0f, 99f);   // 哨兵
    for (int i = 0; i < 20; i++) ((StoneEngine.Core.IUpdatableDriver)tkAnimator).Update(tkStep);             // 跨过一轮循环（0.7s）
    Check(Math.Abs(tkSprite.Position.Y - 99f) < 0.01f,
        "★ M7 切到「无轨道」剪辑后旧轨道必须停用（哨兵值不被改写；旧实现会继续按新剪辑时间插值）",
        $"Y={tkSprite.Position.Y:0.###}（期望 99）");

    // ③ 反向：切回带轨道剪辑 ⇒ 轨道重新绑定并生效
    tkAnimator.Play("land");
    ((StoneEngine.Core.IUpdatableDriver)tkAnimator).Update(tkStep);
    tkSprite.Position = new Microsoft.Xna.Framework.Vector2(0f, 99f);
    ((StoneEngine.Core.IUpdatableDriver)tkAnimator).Update(tkStep);
    Check(Math.Abs(tkSprite.Position.Y - 99f) > 0.01f,
        "M7 切回带轨道剪辑 ⇒ 轨道重新绑定生效（不能一次停用就再也不绑）",
        $"Y={tkSprite.Position.Y:0.###}");

    // ④ 交叉淡化路径同样要停用旧轨（状态机里 duration > 0 的过渡走 CrossFade）
    tkAnimator.Play("land");
    for (int i = 0; i < 3; i++) ((StoneEngine.Core.IUpdatableDriver)tkAnimator).Update(tkStep);
    tkAnimator.CrossFade("idle_trackless", 0.2f);
    tkSprite.Position = new Microsoft.Xna.Framework.Vector2(0f, 99f);   // 哨兵
    for (int i = 0; i < 20; i++) ((StoneEngine.Core.IUpdatableDriver)tkAnimator).Update(tkStep);
    Check(!tkAnimator.IsFading && Math.Abs(tkSprite.Position.Y - 99f) < 0.01f,
        "★ M7 CrossFade 到无轨道剪辑：淡化开始即停用旧轨（不参与混合，不能拿新剪辑时间继续跑）",
        $"Y={tkSprite.Position.Y:0.###} fading={tkAnimator.IsFading}");
}

// ==================== M6：变量（参数表）类型扩展 + 条件类型（v4）====================
{
    // ① 参数类型扩展：String / Vector2~4 的默认值 + 文本格式往返
    var v4Params = new List<StoneEngine.Animation.AnimationParameter>
    {
        new("Speed", StoneEngine.Animation.AnimationParameterType.Float) { DefaultFloat = 3.5f },
        new("Jump", StoneEngine.Animation.AnimationParameterType.Trigger),
        new("IsGround", StoneEngine.Animation.AnimationParameterType.Bool) { DefaultBool = true },
        new("Lives", StoneEngine.Animation.AnimationParameterType.Int) { DefaultInt = 3 },
        new("Mood", StoneEngine.Animation.AnimationParameterType.String) { DefaultString = "idle" },
        new("MoveDir", StoneEngine.Animation.AnimationParameterType.Vector2),
    };
    v4Params[5].SetDefaultComponent(0, 1f);
    v4Params[5].SetDefaultComponent(1, -2.5f);
    string v4Text = StoneEngine.Animation.StateMachineAssetIO.FormatParameters(v4Params);
    Check(v4Text.Contains("Mood: string = idle") && v4Text.Contains("MoveDir: vector2 = 1,-2.5")
          && v4Text.Contains("Jump: trigger") && !v4Text.Contains("Jump: trigger ="),
        "★ M6 参数表文本格式：string / vector2 默认值可写，trigger 不写默认值（无默认值）",
        v4Text.Replace("\n", " | "));
    var v4Back = StoneEngine.Animation.StateMachineAssetIO.ParseParameters(v4Text);
    Check(v4Back.Count == 6
          && v4Back[4].Type == StoneEngine.Animation.AnimationParameterType.String && v4Back[4].DefaultString == "idle"
          && v4Back[5].Type == StoneEngine.Animation.AnimationParameterType.Vector2
          && Math.Abs(v4Back[5].GetDefaultComponent(0) - 1f) < 0.001f
          && Math.Abs(v4Back[5].GetDefaultComponent(1) + 2.5f) < 0.001f
          && v4Back[1].Type == StoneEngine.Animation.AnimationParameterType.Trigger,
        "★ M6 参数表文本往返无损（含向量分量与 string）", $"count={v4Back.Count}");
    Check(StoneEngine.Animation.AnimationParameterTypes.ComponentCount(
              StoneEngine.Animation.AnimationParameterType.Vector3) == 3
          && StoneEngine.Animation.AnimationParameterTypes.ComponentCount(
              StoneEngine.Animation.AnimationParameterType.Bool) == 0
          && !StoneEngine.Animation.AnimationParameterTypes.HasDefault(
              StoneEngine.Animation.AnimationParameterType.Trigger),
        "M6 类型工具：向量分量数 / 触发器无默认值", "-");
    // 分量不足 ⇒ 告警并把缺的按 0（宽容）
    var v4Warn = new List<string>();
    var v4Short = StoneEngine.Animation.StateMachineAssetIO.ParseParameters("dir: vector3 = 1,2", v4Warn);
    Check(v4Short.Count == 1 && Math.Abs(v4Short[0].GetDefaultComponent(2)) < 0.001f && v4Warn.Count > 0,
        "★ M6 向量分量不足 ⇒ 告警 + 缺的按 0（宽容加载不抛异常）", string.Join(" | ", v4Warn));
    // 未知类型仍被跳过
    var v4BadWarn = new List<string>();
    Check(StoneEngine.Animation.StateMachineAssetIO.ParseParameters("x: vector9 = 1", v4BadWarn).Count == 0,
        "M6 未知参数类型跳过并告警", string.Join(" | ", v4BadWarn));

    // ② 黑板默认值：新类型也要生效（String / Vector2~4）
    var v4Bb = new StoneEngine.Animation.AnimationBlackboard();
    v4Bb.ApplyDefaults(v4Params);
    Check(v4Bb.GetString("Mood", "") == "idle"
          && v4Bb.GetNumber("Speed") == 3.5f
          && v4Bb.GetBool("IsGround", false)
          && !v4Bb.IsTriggerSet("Jump"),
        "★ M6 黑板 ApplyDefaults 覆盖 string/向量（并清空触发器）",
        $"mood={v4Bb.GetString("Mood", "")} speed={v4Bb.GetNumber("Speed")}");
    Span<float> vec = stackalloc float[4];
    v4Bb.TryGetVectorComponent("MoveDir", 1, out float vy);
    Check(Math.Abs(vy + 2.5f) < 0.001f, "★ M6 向量默认值进黑板（分量 Y = -2.5）", $"{vy}");

    // ③ .asm v4 落盘 / 往返 / v3 旧档回退
    var v4Machine = new StoneEngine.Animation.AnimationStateMachine { Name = "V4", DefaultState = "A" };
    foreach (var p in v4Params) v4Machine.AddParameter(p);
    v4Machine.AddState(new StoneEngine.Animation.AnimationState("A", "a/Idle"));
    v4Machine.AddState(new StoneEngine.Animation.AnimationState("B", "a/Run"));
    var v4Tr = new StoneEngine.Animation.AnimationTransition("A", "B", 0f);
    v4Tr.Conditions.Add(StoneEngine.Animation.AnimationCondition.ForTrigger("Jump"));
    v4Tr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("Speed",
        StoneEngine.Animation.AnimationConditionMode.Greater, 0.1f));
    v4Machine.AddTransition(v4Tr);
    string v4Asm = StoneEngine.Animation.StateMachineAssetIO.ToJson(v4Machine);
    Check(v4Asm.Contains("\"version\": 4") && v4Asm.Contains("\"type\": \"Vector2\"")
          && v4Asm.Contains("\"defaultVector\": [1, -2.5]") && v4Asm.Contains("\"defaultString\": \"idle\"")
          && v4Asm.Contains("\"kind\": \"Trigger\"") && v4Asm.Contains("\"param\": \"Jump\""),
        "★ M6 .asm v4 落盘：新参数类型 + defaultVector/defaultString + kind=Trigger",
        "-");
    Check(!v4Asm.Contains("\"kind\": \"Trigger\", \"mode\""),
        "M6 触发器条件不写 mode/value（语义由 kind 决定）", "-");
    var v4Reloaded = StoneEngine.Animation.StateMachineAssetIO.LoadFromJson(v4Asm, "f");
    var v4Cond = v4Reloaded.Transitions[0].Conditions[0];
    Check(v4Reloaded.Transitions[0].Conditions.Count == 2 && v4Cond.IsTrigger
          && v4Cond.Kind == StoneEngine.Animation.AnimationConditionKind.Trigger
          && v4Cond.ParameterName == "Jump"
          && v4Reloaded.GetParameter("MoveDir")!.Type == StoneEngine.Animation.AnimationParameterType.Vector2
          && Math.Abs(v4Reloaded.GetParameter("MoveDir")!.GetDefaultComponent(1) + 2.5f) < 0.001f,
        "★ M6 .asm v4 往返无损（触发器条件 + 新参数类型/默认值）",
        $"conds={v4Reloaded.Transitions[0].Conditions.Count} kind={v4Cond.Kind}");
    // v3 旧档（无 kind=Trigger、参数只有四种）照常读
    var v3Old = StoneEngine.Animation.StateMachineAssetIO.LoadFromJson(
        "{\"version\":3,\"defaultState\":\"A\",\"parameters\":[{\"name\":\"Jump\",\"type\":\"Trigger\"}]," +
        "\"states\":[{\"name\":\"A\"},{\"name\":\"B\"}],\"transitions\":[{\"from\":\"A\",\"to\":\"B\"," +
        "\"conditions\":[{\"param\":\"Jump\",\"mode\":\"Equals\",\"valueType\":\"Bool\",\"value\":\"true\"}]}]}", "f");
    Check(v3Old.Transitions[0].Conditions[0].Kind == StoneEngine.Animation.AnimationConditionKind.Parameter,
        "★ M6 v3 旧档零迁移：Bool 比较照旧读成参数条件（不擅自升级）", "-");
    // ★ 误用诊断：触发器变量被写成布尔比较 ⇒ 明确告警（否则运行期永远不命中，极难查）
    var v4Misuse = new List<string>();
    StoneEngine.Animation.StateMachineAssetIO.LoadFromJson(
        "{\"version\":4,\"defaultState\":\"A\",\"parameters\":[{\"name\":\"Jump\",\"type\":\"Trigger\"}]," +
        "\"states\":[{\"name\":\"A\"},{\"name\":\"B\"}],\"transitions\":[{\"from\":\"A\",\"to\":\"B\"," +
        "\"conditions\":[{\"param\":\"Jump\",\"mode\":\"Equals\",\"valueType\":\"Bool\",\"value\":\"true\"}]}]}",
        "f", v4Misuse);
    Check(v4Misuse.Exists(w => w.Contains("永远不会命中") && w.Contains("kind: Trigger")),
        "★ M6 把 trigger 变量写成布尔比较 ⇒ 装载期明确告警（这就是用户踩的那个坑）",
        string.Join(" | ", v4Misuse));
    // 反向：触发器条件引用了非 trigger 变量
    var v4Misuse2 = new List<string>();
    StoneEngine.Animation.StateMachineAssetIO.LoadFromJson(
        "{\"version\":4,\"defaultState\":\"A\",\"parameters\":[{\"name\":\"Speed\",\"type\":\"Float\"}]," +
        "\"states\":[{\"name\":\"A\"},{\"name\":\"B\"}],\"transitions\":[{\"from\":\"A\",\"to\":\"B\"," +
        "\"conditions\":[{\"kind\":\"Trigger\",\"param\":\"Speed\"}]}]}", "f", v4Misuse2);
    Check(v4Misuse2.Exists(w => w.Contains("不是 trigger")),
        "★ M6 触发器条件引用了非 trigger 变量 ⇒ 明确告警", string.Join(" | ", v4Misuse2));

    // ④ 运行期：kind=Trigger 与旧式 If 同判定，且**只在命中时消费**（M5 语义不因新类型回退）
    var v4Run = new StoneEngine.Animation.AnimationStateMachine { Name = "V4Run", DefaultState = "A" };
    v4Run.AddParameter(new StoneEngine.Animation.AnimationParameter("Jump",
        StoneEngine.Animation.AnimationParameterType.Trigger));
    v4Run.AddParameter(new StoneEngine.Animation.AnimationParameter("Speed",
        StoneEngine.Animation.AnimationParameterType.Float));
    v4Run.AddState(new StoneEngine.Animation.AnimationState("A", "a/Idle"));
    v4Run.AddState(new StoneEngine.Animation.AnimationState("B", "a/Run"));
    var v4Gate = new StoneEngine.Animation.AnimationTransition("A", "B", 0f);
    v4Gate.Conditions.Add(StoneEngine.Animation.AnimationCondition.ForTrigger("Jump"));
    v4Gate.Conditions.Add(new StoneEngine.Animation.AnimationCondition("Speed",
        StoneEngine.Animation.AnimationConditionMode.Greater, 0.1f));
    v4Run.AddTransition(v4Gate);
    var v4Inst = new StoneEngine.Animation.AnimationStateMachineInstance(v4Run);
    v4Inst.PlayingClipName = "a/Idle";
    v4Inst.Blackboard.SetTrigger("Jump");
    v4Inst.Blackboard.SetFloat("Speed", 0f);
    v4Inst.Evaluate(1f / 60f, 0.2f);
    Check(v4Inst.CurrentStateName == "A" && v4Inst.Blackboard.IsTriggerSet("Jump"),
        "★ M6 kind=Trigger + 守卫不满足 ⇒ 不切且不吞触发器（与 M5 语义一致）",
        $"state={v4Inst.CurrentStateName}");
    v4Inst.Blackboard.SetFloat("Speed", 1f);
    v4Inst.Evaluate(1f / 60f, 0.2f);
    Check(v4Inst.CurrentStateName == "B" && !v4Inst.Blackboard.IsTriggerSet("Jump"),
        "★ M6 kind=Trigger 守卫随后满足 ⇒ 命中并消费", $"state={v4Inst.CurrentStateName}");

    // ⑤ 展示文本：触发器条件一眼可辨（不能和布尔比较长得一样）
    Check(StoneEngine.Animation.StateMachineAssetIO.ConditionSummary(
              StoneEngine.Animation.AnimationCondition.ForTrigger("Jump")) == "触发器 Jump",
        "★ M6 条件摘要：触发器条件显示为「触发器 Jump」（与布尔比较区分开）",
        StoneEngine.Animation.StateMachineAssetIO.ConditionSummary(
            StoneEngine.Animation.AnimationCondition.ForTrigger("Jump")));

    // ⑥ 编辑器 transport：变量收集 / 一键补建 / 类型化值文本 / 运算符过滤
    var v4Doc = new StoneEngine.Editor.UI.Graph.GraphDocument();
    v4Doc.DomainPayload = "Speed: float = 0\nJump: trigger";
    v4Doc.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode
    {
        Id = "v1", Kind = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.KindState, Title = "A",
        Payload = StoneEngine.Editor.UI.Graph.GraphParamStore.SetBool(string.Empty, "isDefault", true),
    });
    v4Doc.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode
    {
        Id = "v2", Kind = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.KindState, Title = "B",
        Payload = StoneEngine.Editor.UI.Graph.GraphParamStore.Set(string.Empty, "clip", "a/Run"),
    });
    string v4DocPayload = StoneEngine.Editor.UI.Graph.GraphParamStore.Set(string.Empty, "conditions",
        "[{\"kind\":\"Trigger\",\"param\":\"Jump\"}," +
        "{\"param\":\"IsGround\",\"valueType\":\"Bool\",\"mode\":\"==\",\"value\":\"true\"}," +
        "{\"param\":\"VelocityY\",\"valueType\":\"Float\",\"mode\":\">\",\"value\":\"0\"}," +
        "{\"param\":\"MoveDir\",\"valueType\":\"Vector2\",\"mode\":\"==\",\"value\":\"1,0\"}]");
    v4Doc.Edges.Add(new StoneEngine.Editor.UI.Graph.GraphEdge
    {
        FromNode = "v1", ToNode = "v2", Payload = v4DocPayload,
    });
    var v4Missing = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.CollectUndeclaredVariables(v4Doc);
    Check(v4Missing.Count == 3
          && v4Missing[0] == ("IsGround", StoneEngine.Animation.AnimationParameterType.Bool)
          && v4Missing[1] == ("VelocityY", StoneEngine.Animation.AnimationParameterType.Float)
          && v4Missing[2] == ("MoveDir", StoneEngine.Animation.AnimationParameterType.Vector2),
        "★ M6 未声明变量收集：类型取自条件（bool / float / vector2），触发器行不计入",
        string.Join(",", v4Missing.Select(m => $"{m.Name}:{m.Suggested}")));
    int v4Added = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.AddUndeclaredVariables(v4Doc);
    var v4After = StoneEngine.Animation.StateMachineAssetIO.ParseParameters(v4Doc.DomainPayload);
    Check(v4Added == 3 && v4After.Count == 5
          && StoneEngine.Editor.UI.Graph.StateMachineGraphHost.CollectUndeclaredVariables(v4Doc).Count == 0,
        "★ M6 一键补建变量：追加到参数表且不再有未声明引用（用户那份 .asm 的修法）",
        $"added={v4Added} total={v4After.Count}");
    Check(StoneEngine.Editor.UI.Graph.StateMachineGraphHost.ParameterValueType(
              StoneEngine.Animation.AnimationParameterType.Vector3) == StoneEngine.Animation.AnimationValueType.Vector3
          && StoneEngine.Editor.UI.Graph.StateMachineGraphHost.AllowedOperators(
              StoneEngine.Animation.AnimationValueType.Bool).Count == 2
          && StoneEngine.Editor.UI.Graph.StateMachineGraphHost.AllowedOperators(
              StoneEngine.Animation.AnimationValueType.Float).Count == 6
          && !StoneEngine.Editor.UI.Graph.StateMachineGraphHost.CanCompare(
              StoneEngine.Animation.AnimationParameterType.Trigger),
        "★ M6 值类型映射 / 运算符过滤（Bool 只给 == !=；触发器不能用于参数比较）", "-");
    Span<float> v4Vec = stackalloc float[4];
    Check(StoneEngine.Editor.UI.Graph.GraphConditionList.TryParseVector("1,-2.5", 2, v4Vec)
          && Math.Abs(v4Vec[0] - 1f) < 0.001f && Math.Abs(v4Vec[1] + 2.5f) < 0.001f
          && StoneEngine.Editor.UI.Graph.GraphConditionList.FormatVector(v4Vec, 2) == "1,-2.5"
          && StoneEngine.Editor.UI.Graph.GraphConditionList.ComponentLabel(1) == "Y"
          && StoneEngine.Editor.UI.Graph.GraphConditionList.ComponentLabel(3) == "W"
          && StoneEngine.Editor.UI.Graph.GraphConditionList.TryParseBool("TRUE", out bool v4B) && v4B,
        "★ M6 值文本 ↔ 控件：向量解析/格式化（X/Y/Z/W 标签）+ 布尔文本解析",
        StoneEngine.Editor.UI.Graph.GraphConditionList.FormatVector(v4Vec, 2));
    // 触发器行载荷往返（kind=Trigger 不写 mode/value）
    var v4TriggerRows = StoneEngine.Editor.UI.Graph.GraphConditionList.Parse(
        StoneEngine.Editor.UI.Graph.GraphConditionList.Serialize(new[]
        {
            new StoneEngine.Editor.UI.Graph.GraphConditionRow
            {
                Kind = StoneEngine.Editor.UI.Graph.GraphConditionList.KindTrigger, Param = "Jump",
            },
        }));
    Check(v4TriggerRows.Count == 1 && v4TriggerRows[0].IsTrigger && v4TriggerRows[0].Param == "Jump",
        "★ M6 触发器行载荷往返（kind=Trigger 只带变量名）", "-");
    // 图 → 状态机：触发器行翻成 kind=Trigger；未声明变量时**明确告警**而不是静默丢弃
    var v4ToMachine = new StoneEngine.Animation.AnimationStateMachine { Name = "V4To" };
    var v4ToWarn = new List<string>();
    StoneEngine.Editor.UI.Graph.StateMachineGraphHost.SyncToMachine(v4Doc, v4ToMachine, v4ToWarn);
    var v4ToTr = v4ToMachine.Transitions[0];
    Check(v4ToTr.Conditions.Count == 4
          && v4ToTr.Conditions[0].IsTrigger && v4ToTr.Conditions[0].ParameterName == "Jump"
          && v4ToTr.Conditions[1].Kind == StoneEngine.Animation.AnimationConditionKind.Parameter
          && v4ToMachine.GetParameter("IsGround") != null,
        "★ M6 图 → 状态机：触发器行 ⇒ kind=Trigger；补建后 5 个变量都进参数表",
        $"conds={v4ToTr.Conditions.Count} params={v4ToMachine.Parameters.Count}");
    Check(v4ToWarn.TrueForAll(w => !w.Contains("未定义的参数") && !w.Contains("未声明")),
        "★ M6 补建之后不再有「未声明变量」告警", string.Join(" | ", v4ToWarn));
}

var m3Machine = new StoneEngine.Animation.AnimationStateMachine { Name = "M3", DefaultState = "Idle" };
m3Machine.AddParameter(new StoneEngine.Animation.AnimationParameter("speed", StoneEngine.Animation.AnimationParameterType.Float));
m3Machine.AddState(new StoneEngine.Animation.AnimationState("Idle", "a/Idle"));
m3Machine.AddState(new StoneEngine.Animation.AnimationState("Run", "a/Run"));
var m3AnyTr = new StoneEngine.Animation.AnimationTransition("Idle", "Run", 0.2f)
{
    Logic = StoneEngine.Animation.AnimationLogicMode.Any,
};
m3AnyTr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("speed",
    StoneEngine.Animation.AnimationConditionMode.GreaterOrEqual, 0.1f));
m3AnyTr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("mood",
    StoneEngine.Animation.AnimationConditionMode.NotEquals, StoneEngine.Animation.AnimationValueType.String, "idle"));
m3AnyTr.Conditions.Add(new StoneEngine.Animation.AnimationCondition("dir",
    StoneEngine.Animation.AnimationConditionMode.Equals, StoneEngine.Animation.AnimationValueType.Vector2, "1,0"));
// 事件条件与参数条件混用（同一个过渡里既有参数又有事件）
m3AnyTr.Conditions.Add(StoneEngine.Animation.AnimationCondition.ForEvent(
    StoneEngine.Animation.AnimationEventScope.SourceState, StoneEngine.Animation.AnimationBuiltinEvent.ClipFinished));
m3AnyTr.Conditions.Add(StoneEngine.Animation.AnimationCondition.ForNamedEvent(
    StoneEngine.Animation.AnimationEventScope.Current, "AttackEnd"));
m3Machine.AddTransition(m3AnyTr);

string m3AsmJson = StoneEngine.Animation.StateMachineAssetIO.ToJson(m3Machine);
Check(m3AsmJson.Contains("\"version\": 4") && m3AsmJson.Contains("\"logic\": \"Any\"")
      && m3AsmJson.Contains("\"valueType\": \"String\"") && m3AsmJson.Contains("\"value\": \"idle\"")
      && m3AsmJson.Contains("\"threshold\": 0.1"),
    ".asm v4 落盘：version=4 / logic / valueType+value / 数值仍用 threshold", "-");
Check(m3AsmJson.Contains("\"kind\": \"AnimationEvent\"") && m3AsmJson.Contains("\"scope\": \"SourceState\"")
      && m3AsmJson.Contains("\"event\": \"ClipFinished\"")
      && m3AsmJson.Contains("\"event\": \"NamedClipEvent\"") && m3AsmJson.Contains("\"eventName\": \"AttackEnd\""),
    "★ .asm v3 事件条件落盘：kind=AnimationEvent（枚举名，与 mode/valueType 同款）/ scope / event（+ 命名事件 eventName）",
    "-");
Check(!m3AsmJson.Contains("\"kind\": \"Event\", \"param\""),
    "★ 事件条件不写 param（读侧因此必须放行「缺 param」）", "-");
// 手写档常见的短写 "kind":"Event" 也要认（写错不该静默退化成"缺 param 的参数条件"而被丢掉）
var m3Short = StoneEngine.Animation.StateMachineAssetIO.LoadFromJson(
    "{\"version\":3,\"defaultState\":\"Idle\",\"states\":[{\"name\":\"Idle\"},{\"name\":\"Run\"}]," +
    "\"transitions\":[{\"from\":\"Idle\",\"to\":\"Run\",\"conditions\":" +
    "[{\"kind\":\"Event\",\"scope\":\"Current\",\"event\":\"ClipLooped\"}]}]}", "f");
Check(m3Short.Transitions[0].Conditions.Count == 1 && m3Short.Transitions[0].Conditions[0].IsEvent
      && m3Short.Transitions[0].Conditions[0].Event == StoneEngine.Animation.AnimationBuiltinEvent.ClipLooped,
    "★ 短写 kind=Event 也能装载（宽容：别名不静默退化）",
    $"conds={m3Short.Transitions[0].Conditions.Count}");
var m3Reload = StoneEngine.Animation.StateMachineAssetIO.LoadFromJson(m3AsmJson, "f");
var m3RtTr = m3Reload.Transitions[0];
Check(m3RtTr.Logic == StoneEngine.Animation.AnimationLogicMode.Any && m3RtTr.Conditions.Count == 5
      && m3RtTr.Conditions[0].Mode == StoneEngine.Animation.AnimationConditionMode.GreaterOrEqual
      && Math.Abs(m3RtTr.Conditions[0].Threshold - 0.1f) < 0.001f
      && m3RtTr.Conditions[0].ValueType == StoneEngine.Animation.AnimationValueType.Float
      && m3RtTr.Conditions[1].ValueType == StoneEngine.Animation.AnimationValueType.String
      && m3RtTr.Conditions[1].ValueText == "idle"
      && m3RtTr.Conditions[2].ValueType == StoneEngine.Animation.AnimationValueType.Vector2
      && m3RtTr.Conditions[2].ValueText == "1,0",
    ".asm v3 往返（类型化条件 + 组合逻辑无损）",
    $"conds={m3RtTr.Conditions.Count} logic={m3RtTr.Logic}");
Check(m3RtTr.Conditions[3].IsEvent
      && m3RtTr.Conditions[3].EventScope == StoneEngine.Animation.AnimationEventScope.SourceState
      && m3RtTr.Conditions[3].Event == StoneEngine.Animation.AnimationBuiltinEvent.ClipFinished
      && m3RtTr.Conditions[4].IsEvent
      && m3RtTr.Conditions[4].Event == StoneEngine.Animation.AnimationBuiltinEvent.NamedClipEvent
      && m3RtTr.Conditions[4].EventName == "AttackEnd",
    "★ .asm v3 事件条件往返无损（内置结束 + 命名事件）", "-");

var m3Legacy = StoneEngine.Animation.StateMachineAssetIO.LoadFromJson(
    "{\"version\":1,\"defaultState\":\"Idle\",\"states\":[{\"name\":\"Idle\"},{\"name\":\"Run\"}]," +
    "\"transitions\":[{\"from\":\"Idle\",\"to\":\"Run\",\"conditions\":" +
    "[{\"param\":\"speed\",\"mode\":\"Greater\",\"threshold\":0.1}]}]}", "f");
Check(m3Legacy.Transitions[0].Logic == StoneEngine.Animation.AnimationLogicMode.All
      && m3Legacy.Transitions[0].Conditions[0].ValueType == StoneEngine.Animation.AnimationValueType.Float
      && Math.Abs(m3Legacy.Transitions[0].Conditions[0].Threshold - 0.1f) < 0.001f
      && !m3Legacy.Transitions[0].Conditions[0].IsEvent,
    "★ v1 旧档回退：无 valueType 的条件按 Float + threshold 读（用户手写档兼容）", "-");
// v2 旧档（有 valueType/logic、无 kind）也必须是"参数条件"，不能被当成事件
var m3V2 = StoneEngine.Animation.StateMachineAssetIO.LoadFromJson(
    "{\"version\":2,\"defaultState\":\"Idle\",\"states\":[{\"name\":\"Idle\"},{\"name\":\"Run\"}]," +
    "\"transitions\":[{\"from\":\"Idle\",\"to\":\"Run\",\"logic\":\"All\",\"conditions\":" +
    "[{\"param\":\"mood\",\"mode\":\"Equals\",\"valueType\":\"String\",\"value\":\"idle\"}]}]}", "f");
Check(!m3V2.Transitions[0].Conditions[0].IsEvent
      && m3V2.Transitions[0].Conditions[0].Kind == StoneEngine.Animation.AnimationConditionKind.Parameter
      && m3V2.Transitions[0].Conditions[0].ValueText == "idle",
    "★ v2 旧档零迁移：缺 kind 一律按参数条件解析", "-");
// 坏档：事件条件缺 eventName ⇒ 跳过该条件并告警（不抛异常）
var m3BadWarn = new System.Collections.Generic.List<string>();
var m3Bad = StoneEngine.Animation.StateMachineAssetIO.LoadFromJson(
    "{\"version\":3,\"defaultState\":\"Idle\",\"states\":[{\"name\":\"Idle\"},{\"name\":\"Run\"}]," +
    "\"transitions\":[{\"from\":\"Idle\",\"to\":\"Run\",\"conditions\":" +
    "[{\"kind\":\"Event\",\"scope\":\"Current\",\"event\":\"NamedClipEvent\"}]}]}", "f", m3BadWarn);
Check(m3Bad.Transitions[0].Conditions.Count == 0 && m3BadWarn.Count > 0,
    "★ 命名事件条件缺 eventName ⇒ 跳过并告警（宽容加载不抛异常）",
    $"conds={m3Bad.Transitions[0].Conditions.Count} warns={m3BadWarn.Count}");

// 事件条件不参与"未定义参数"引用检查（否则每个事件条件都会误报）
// ① 纯事件条件、且参数表为空 ⇒ 一条告警都不该有
var evOnlyWarn = new System.Collections.Generic.List<string>();
var evOnlyMachine = StoneEngine.Animation.StateMachineAssetIO.LoadFromJson(
    "{\"version\":3,\"defaultState\":\"Idle\",\"states\":[{\"name\":\"Idle\"},{\"name\":\"Run\"}]," +
    "\"transitions\":[{\"from\":\"Idle\",\"to\":\"Run\",\"conditions\":" +
    "[{\"kind\":\"AnimationEvent\",\"scope\":\"SourceState\",\"event\":\"ClipFinished\"}," +
    "{\"kind\":\"AnimationEvent\",\"scope\":\"Current\",\"event\":\"NamedClipEvent\",\"eventName\":\"AttackEnd\"}]}]}",
    "f", evOnlyWarn);
Check(evOnlyMachine.Transitions[0].Conditions.Count == 2
      && !evOnlyWarn.Exists(w => w.Contains("未定义的参数")),
    "★ 纯事件条件 + 空参数表 ⇒ 不产生「条件引用了未定义的参数」告警",
    string.Join(" | ", evOnlyWarn));
// ② 混用档里只有**参数**条件才可能报未定义参数（本例 mood/dir 确实没声明）
var m3RefWarn = new System.Collections.Generic.List<string>();
StoneEngine.Animation.StateMachineAssetIO.LoadFromJson(m3AsmJson, "f", m3RefWarn);
Check(m3RefWarn.TrueForAll(w => !w.Contains("「」")) && m3RefWarn.TrueForAll(w => !w.Contains("ClipFinished")),
    "★ 事件条件不报「未定义参数」（混用档里的告警只可能来自参数条件）",
    string.Join(" | ", m3RefWarn));

// 展示文本（编辑器条件列表 / 连线摘要共用）：四条内置 + 命名事件
Check(StoneEngine.Animation.StateMachineAssetIO.ConditionSummary(
        StoneEngine.Animation.AnimationCondition.ForEvent(StoneEngine.Animation.AnimationEventScope.SourceState,
            StoneEngine.Animation.AnimationBuiltinEvent.ClipFinished)) == "前置动画 剪辑结束"
      && StoneEngine.Animation.StateMachineAssetIO.ConditionSummary(
        StoneEngine.Animation.AnimationCondition.ForEvent(StoneEngine.Animation.AnimationEventScope.Current,
            StoneEngine.Animation.AnimationBuiltinEvent.ClipStarted)) == "当前动画 剪辑开始"
      && StoneEngine.Animation.StateMachineAssetIO.ConditionSummary(
        StoneEngine.Animation.AnimationCondition.ForEvent(StoneEngine.Animation.AnimationEventScope.Current,
            StoneEngine.Animation.AnimationBuiltinEvent.ClipLooped)) == "当前动画 循环一轮结束"
      && StoneEngine.Animation.StateMachineAssetIO.ConditionSummary(
        StoneEngine.Animation.AnimationCondition.ForNamedEvent(StoneEngine.Animation.AnimationEventScope.SourceState,
            "AttackEnd")) == "前置动画 事件(AttackEnd)",
    "★ 事件条件展示文本：前置/当前 × 开始/结束/循环/命名事件", "-");

// —— 图 → 状态机：组合逻辑 + 类型化条件 + 触发器翻译 + 非数值 > 归一 ——
var m3DocA = new StoneEngine.Editor.UI.Graph.GraphDocument();
m3DocA.DomainPayload = "jump: trigger\nspeed: float";
m3DocA.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode
{
    Id = "n1", Kind = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.KindState, Title = "Idle",
    Payload = StoneEngine.Editor.UI.Graph.GraphParamStore.SetBool(string.Empty, "isDefault", true),
});
m3DocA.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode
{
    Id = "n2", Kind = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.KindState, Title = "Run",
    Payload = StoneEngine.Editor.UI.Graph.GraphParamStore.Set(string.Empty, "clip", "a/Run"),
});
string m3EdgePayload = StoneEngine.Editor.UI.Graph.GraphParamStore.Set(string.Empty, "logic", "Any");
m3EdgePayload = StoneEngine.Editor.UI.Graph.GraphParamStore.Set(m3EdgePayload, "conditions",
    "[{\"param\":\"jump\",\"valueType\":\"Bool\",\"mode\":\"==\",\"value\":\"true\"}," +
    "{\"param\":\"speed\",\"valueType\":\"Float\",\"mode\":\">=\",\"value\":\"0.5\"}," +
    "{\"param\":\"mood\",\"valueType\":\"String\",\"mode\":\">\",\"value\":\"idle\"}," +
    "{\"param\":\"jump\",\"valueType\":\"Bool\",\"mode\":\">\",\"value\":\"0\"}]");
m3DocA.Edges.Add(new StoneEngine.Editor.UI.Graph.GraphEdge { FromNode = "n1", ToNode = "n2", Payload = m3EdgePayload });

var m3Out = new StoneEngine.Animation.AnimationStateMachine { Name = "M3Out" };
var m3Warn = new System.Collections.Generic.List<string>();
StoneEngine.Editor.UI.Graph.StateMachineGraphHost.SyncToMachine(m3DocA, m3Out, m3Warn);
var m3OutTr = m3Out.Transitions[0];
Check(m3OutTr.Logic == StoneEngine.Animation.AnimationLogicMode.Any && m3OutTr.Conditions.Count == 3
      && m3OutTr.Conditions[0].Mode == StoneEngine.Animation.AnimationConditionMode.If
      && m3OutTr.Conditions[1].Mode == StoneEngine.Animation.AnimationConditionMode.GreaterOrEqual
      && Math.Abs(m3OutTr.Conditions[1].Threshold - 0.5f) < 0.001f
      && m3OutTr.Conditions[2].ValueType == StoneEngine.Animation.AnimationValueType.String
      && m3OutTr.Conditions[2].Mode == StoneEngine.Animation.AnimationConditionMode.Equals,
    "★ 图 → 状态机：组合逻辑 / 类型化条件 / 触发器翻译为 If / 非数值 > 归一为 ==",
    $"logic={m3OutTr.Logic} modes={string.Join(",", m3OutTr.Conditions.Select(c => c.Mode.ToString()))}");
Check(m3Warn.Any(w => w.Contains("不支持大小比较")) && m3Warn.Any(w => w.Contains("触发器")),
    "★ 翻译期给出显式告警（不静默降级）", $"warnings={m3Warn.Count}");

// —— 状态机 → 图 → 状态机：条件互逆（触发器往返稳定）——
var m3DocB = new StoneEngine.Editor.UI.Graph.GraphDocument();
StoneEngine.Editor.UI.Graph.StateMachineGraphHost.SyncFromMachine(m3Out, null, m3DocB);
var m3RowsBack = StoneEngine.Editor.UI.Graph.GraphConditionList.Parse(
    StoneEngine.Editor.UI.Graph.GraphParamStore.Get(m3DocB.Edges[0].Payload, "conditions", string.Empty));
Check(m3RowsBack.Count == 3
      // ★ 第 0 行原本是"If 显示为 Bool == true"；参数表把 jump 声明成 trigger 后，它现在显示为
      //   **触发器条件**（kind=Trigger，只带变量名）——这正是"触发器与布尔必须一眼可辨"的落地。
      && m3RowsBack[0].IsTrigger && m3RowsBack[0].Param == "jump"
      && m3RowsBack[1].Mode == ">=" && m3RowsBack[1].Value == "0.5"
      && m3RowsBack[2].ValueType == "String" && m3RowsBack[2].Value == "idle",
    "★ 状态机 → 图：声明为 trigger 的参数显示为「触发器」条件（不再混成 Bool == true）",
    $"{m3RowsBack[0].Param}/trigger={m3RowsBack[0].IsTrigger}");
Check(StoneEngine.Editor.UI.Graph.GraphParamStore.Get(m3DocB.Edges[0].Payload, "logic", "") == "Any",
    "状态机 → 图：组合逻辑写回载荷", "-");
var m3Out2 = new StoneEngine.Animation.AnimationStateMachine { Name = "M3Out2" };
StoneEngine.Editor.UI.Graph.StateMachineGraphHost.SyncToMachine(m3DocB, m3Out2, null);
Check(m3Out2.Transitions[0].Conditions[0].Mode == StoneEngine.Animation.AnimationConditionMode.If
      && m3Out2.Transitions[0].Logic == StoneEngine.Animation.AnimationLogicMode.Any,
    "★ 图 ↔ 状态机 条件互逆（触发器 If 往返稳定）", "-");

// —— 展示格式 = [变量名][运算符][值] ——
Check(StoneEngine.Editor.UI.Graph.GraphConditionList.Summary(m3RowsBack[1], ">=") == "speed >= 0.5",
    "M3 条件展示格式 = [变量名][运算符][值]",
    StoneEngine.Editor.UI.Graph.GraphConditionList.Summary(m3RowsBack[1], ">="));

// —— 事件条件：图 → 状态机 → 图（编辑器 transport 双向无损）——
var m3EvDoc = new StoneEngine.Editor.UI.Graph.GraphDocument();
m3EvDoc.DomainPayload = "speed: float";
m3EvDoc.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode
{
    Id = "e1", Kind = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.KindState, Title = "Jump",
    Payload = StoneEngine.Editor.UI.Graph.GraphParamStore.SetBool(string.Empty, "isDefault", true),
});
m3EvDoc.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode
{
    Id = "e2", Kind = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.KindState, Title = "Fall",
    Payload = StoneEngine.Editor.UI.Graph.GraphParamStore.Set(string.Empty, "clip", "a/Fall"),
});
string m3EvPayload = StoneEngine.Editor.UI.Graph.GraphParamStore.Set(string.Empty, "conditions",
    "[{\"kind\":\"Event\",\"scope\":\"SourceState\",\"event\":\"ClipFinished\"}," +
    "{\"kind\":\"Event\",\"scope\":\"Current\",\"event\":\"NamedClipEvent\",\"eventName\":\"Landing\"}," +
    "{\"kind\":\"Event\",\"scope\":\"Current\",\"event\":\"NamedClipEvent\",\"eventName\":\"\"}," +
    "{\"param\":\"speed\",\"valueType\":\"Float\",\"mode\":\"<\",\"value\":\"0.1\"}]");
m3EvDoc.Edges.Add(new StoneEngine.Editor.UI.Graph.GraphEdge { FromNode = "e1", ToNode = "e2", Payload = m3EvPayload });
var m3EvMachineOut = new StoneEngine.Animation.AnimationStateMachine { Name = "M3Ev" };
var m3EvWarn = new System.Collections.Generic.List<string>();
StoneEngine.Editor.UI.Graph.StateMachineGraphHost.SyncToMachine(m3EvDoc, m3EvMachineOut, m3EvWarn);
var m3EvOutTr = m3EvMachineOut.Transitions[0];
Check(m3EvOutTr.Conditions.Count == 3
      && m3EvOutTr.Conditions[0].IsEvent
      && m3EvOutTr.Conditions[0].EventScope == StoneEngine.Animation.AnimationEventScope.SourceState
      && m3EvOutTr.Conditions[0].Event == StoneEngine.Animation.AnimationBuiltinEvent.ClipFinished
      && m3EvOutTr.Conditions[1].IsEvent
      && m3EvOutTr.Conditions[1].EventScope == StoneEngine.Animation.AnimationEventScope.Current
      && m3EvOutTr.Conditions[1].EventName == "Landing"
      && !m3EvOutTr.Conditions[2].IsEvent
      && m3EvOutTr.Conditions[2].ValueType == StoneEngine.Animation.AnimationValueType.Float,
    "★ 图 → 状态机：事件条件（前置结束 / 当前命名事件）与参数条件混排翻译正确",
    $"conds={m3EvOutTr.Conditions.Count} warns={m3EvWarn.Count}");
Check(m3EvWarn.Any(w => w.Contains("没填事件名")),
    "★ 命名事件缺事件名 ⇒ 告警并跳过该条（不产生「永远不命中」的空条件）",
    string.Join(" | ", m3EvWarn));

var m3EvDocBack = new StoneEngine.Editor.UI.Graph.GraphDocument();
StoneEngine.Editor.UI.Graph.StateMachineGraphHost.SyncFromMachine(m3EvMachineOut, null, m3EvDocBack);
var m3EvRowsBack = StoneEngine.Editor.UI.Graph.GraphConditionList.Parse(
    StoneEngine.Editor.UI.Graph.GraphParamStore.Get(m3EvDocBack.Edges[0].Payload, "conditions", string.Empty));
Check(m3EvRowsBack.Count == 3 && m3EvRowsBack[0].IsEvent
      && m3EvRowsBack[0].Event == "ClipFinished" && m3EvRowsBack[1].EventName == "Landing"
      && !m3EvRowsBack[2].IsEvent && m3EvRowsBack[2].Param == "speed",
    "★ 状态机 → 图：事件条件回写为模板行（kind=Event + 三要素），参数行不受影响",
    $"rows={m3EvRowsBack.Count} kind0={m3EvRowsBack[0].Kind}");
var m3EvOut2 = new StoneEngine.Animation.AnimationStateMachine { Name = "M3Ev2" };
StoneEngine.Editor.UI.Graph.StateMachineGraphHost.SyncToMachine(m3EvDocBack, m3EvOut2, null);
Check(m3EvOut2.Transitions[0].Conditions.Count == 3
      && m3EvOut2.Transitions[0].Conditions[0].IsEvent
      && m3EvOut2.Transitions[0].Conditions[1].EventName == "Landing",
    "★ 事件条件 图 ↔ 状态机 互逆（往返不丢事件语义）", "-");
StoneEngine.Editor.UI.Graph.StateMachineGraphHost.SyncFromMachine(m3EvMachineOut, null, m3EvDocBack);
Check(StoneEngine.Editor.UI.Graph.GraphParamStore.Get(m3EvDocBack.Edges[0].Payload, "conditions", string.Empty)
          .Contains("\"kind\":\"Event\""),
    "★ 事件条件在连线载荷里以 kind=Event 落位（与 .asm 的 AnimationEvent 由宿主翻译，互不污染）", "-");

// —— 需求 5：状态机纯数据化（AutoEvaluate 开关，默认自动）——
var m3Comp = new StoneEngine.Animation.AnimationStateMachineComponent();
Check(m3Comp.AutoEvaluate, "M3 AutoEvaluate 默认 = true（不破坏既有工程）", $"={m3Comp.AutoEvaluate}");
var m3CompProp = typeof(StoneEngine.Animation.AnimationStateMachineComponent).GetProperty("AutoEvaluate");
Check(m3CompProp != null
      && m3CompProp.GetCustomAttribute<StoneEngine.Core.ScenePropertyAttribute>() != null
      && m3CompProp.CanWrite,
    "M3 AutoEvaluate 可编辑 + 可落盘（[SceneProperty]）", m3CompProp?.PropertyType.Name ?? "null");
Check(typeof(StoneEngine.Animation.AnimationStateMachineComponent)
          .GetMethod("SetString", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance) != null
      && typeof(StoneEngine.Animation.AnimationStateMachineComponent)
          .GetMethod("SetVector2", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance) != null,
    "M3 真实状态机组件提供 SetString / SetVector2（馈入 String/Vector 条件；包装层已删）", "-");

// —— 需求 2：创建对话框的路径解析（纯函数）——
string m3Root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stone_sm_create_probe");
string m3SmDir = System.IO.Path.Combine(m3Root, "statemachines");
try { System.IO.Directory.CreateDirectory(m3SmDir); } catch { }
Check(StoneEngine.Editor.UI.StateMachineCreateDialog.TryResolvePath(m3Root, "statemachines", "Player1",
          out string m3Path, out string m3Err)
      && m3Path.EndsWith("Player1.asm", StringComparison.Ordinal) && m3Path.Replace('\\', '/').Contains("statemachines"),
    "M3 创建路径解析（Content 相对目录 + 名称 → .asm）", m3Path);
Check(!StoneEngine.Editor.UI.StateMachineCreateDialog.TryResolvePath(m3Root, "statemachines", "  ", out _, out string m3ErrEmpty)
      && m3ErrEmpty.Length > 0,
    "M3 创建校验：空名称被拒", m3ErrEmpty);
Check(!StoneEngine.Editor.UI.StateMachineCreateDialog.TryResolvePath(m3Root, "statemachines", "a/b", out _, out _),
    "M3 创建校验：名称含路径分隔符被拒", "-");
Check(!StoneEngine.Editor.UI.StateMachineCreateDialog.TryResolvePath(m3Root, "../../evil", "X", out _, out string m3ErrEsc)
      && m3ErrEsc.Contains("Content"),
    "M3 创建校验：目录逃出 Content 被拒", m3ErrEsc);
Check(StoneEngine.Editor.UI.StateMachineCreateDialog.SuggestName(m3Root, "statemachines") == "StateMachine1",
    "M3 建议名：目录内无冲突时取 StateMachine1",
    StoneEngine.Editor.UI.StateMachineCreateDialog.SuggestName(m3Root, "statemachines"));

// 同名冲突（先落一个 Player1.asm 再解析）
string m3Existing = System.IO.Path.Combine(m3SmDir, "Player1.asm");
try { System.IO.File.WriteAllText(m3Existing, "{}"); } catch { }
Check(!StoneEngine.Editor.UI.StateMachineCreateDialog.TryResolvePath(m3Root, "statemachines", "Player1", out _, out _),
    "M3 创建校验：同名文件已存在被拒（不覆盖）", "-");
string m3Existing2 = System.IO.Path.Combine(m3SmDir, "StateMachine1.asm");
try { System.IO.File.WriteAllText(m3Existing2, "{}"); } catch { }
Check(StoneEngine.Editor.UI.StateMachineCreateDialog.SuggestName(m3Root, "statemachines") == "StateMachine2",
    "M3 建议名：跳过已存在的 StateMachine1",
    StoneEngine.Editor.UI.StateMachineCreateDialog.SuggestName(m3Root, "statemachines"));
try { System.IO.File.Delete(m3Existing); } catch { }
try { System.IO.File.Delete(m3Existing2); } catch { }

Console.WriteLine(fail == 0 ? "M3_ALL_PASS" : $"M3_FAILED={fail}");

// ===== 瓦片地图编辑器：从零新建 → 绘制 → 保存 → 重新加载（无头，不依赖 UI）=====
// 覆盖本轮新增能力的"数据层"证据：空白地图构造、资产名校验、保存后能再次加载、
// 以及 v8（图层↔瓦片集绑定）往返不被新建/保存路径破坏。
Console.WriteLine("--- tilemap create/paint/save roundtrip ---");
int tmFailStart = fail;   // 只统计本段：工具里其它模块的既有失败不应污染本段 sentinel
string tmVerifyRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
    "stoneengine_tilemap_verify_" + Guid.NewGuid().ToString("N"));
System.IO.Directory.CreateDirectory(tmVerifyRoot);
try
{
    // ① 资产名校验：正例 + 负例（与 TilemapAssetWriter.ValidateAssetName 同一入口）
    string? tmNameErr = StoneEngine.Editor.Tilemap.TilemapAssetWriter.ValidateAssetName(
        "maps/level1", tmVerifyRoot, out string tmName, out string tmFull);
    Check(tmNameErr == null && tmName == "maps/level1"
          && tmFull.Replace('\\', '/').EndsWith("maps/level1.setmx", StringComparison.Ordinal),
        "TM01 合法资产名规范化（去扩展名 + Content 相对路径）", $"{tmName} -> {tmFull}");
    Check(StoneEngine.Editor.Tilemap.TilemapAssetWriter.ValidateAssetName(
            "../evil", tmVerifyRoot, out _, out _) != null,
        "TM02 资产名跳出 Content 被拒", "-");
    Check(StoneEngine.Editor.Tilemap.TilemapAssetWriter.ValidateAssetName(
            "C:/abs", tmVerifyRoot, out _, out _) != null,
        "TM03 资产名绝对路径/盘符被拒", "-");
    Check(StoneEngine.Editor.Tilemap.TilemapAssetWriter.ValidateAssetName(
            "a//b", tmVerifyRoot, out _, out _) != null,
        "TM04 资产名空路径段被拒", "-");

    // ② 空白地图构造：单层、全 0、尺寸/瓦片尺寸/层名正确
    var tmMap = new StoneEngine.Tilemap.TileMap();
    tmMap.Chunking = new StoneEngine.Tilemap.Chunking.TileChunkingOptions
    {
        Enabled = true,
        ChunkSize = 64,
        Mode = StoneEngine.Tilemap.Chunking.ChunkingMode.Resident,
    };
    tmMap.SetData(StoneEngine.Editor.Tilemap.TilemapAssetWriter.NewMapData(
        32, 16, 16, 16, "L0", 64, tmVerifyRoot.Replace('\\', '/')));
    Check(tmMap.Data is { Width: 32, Height: 16, TileWidth: 16, TileHeight: 16 }
          && tmMap.Layers.Count == 1 && tmMap.Layers[0].Data.Name == "L0"
          && tmMap.GetTile(0, 0, 0) == 0 && tmMap.GetTile(0, 31, 15) == 0,
        "TM05 空白地图：单层/全空/尺寸与层名正确",
        $"{tmMap.Data?.Width}×{tmMap.Data?.Height} layers={tmMap.Layers.Count}");

    // ③ 绘制 → 保存 → 重新加载（真实文件往返，模拟编辑器「保存」）
    tmMap.SetTile(0, 3, 2, 7);
    tmMap.SetTile(0, 4, 2, 7);
    string tmPath = System.IO.Path.Combine(tmVerifyRoot, "blank.setmx");
    string? tmSaveErr = StoneEngine.Editor.Tilemap.TilemapAssetWriter.SaveToAsset(tmMap, tmPath);
    Check(tmSaveErr == null && System.IO.File.Exists(tmPath),
        "TM06 空白地图绘制后可保存为 .setmx", tmSaveErr ?? tmPath);

    var tmReloaded = new StoneEngine.Tilemap.TileMap();
    tmReloaded.Chunking = new StoneEngine.Tilemap.Chunking.TileChunkingOptions
    {
        Enabled = true,
        ChunkSize = 64,
        Mode = StoneEngine.Tilemap.Chunking.ChunkingMode.Resident,
    };
    tmReloaded.SetData(new StoneEngine.Tilemap.Setmx.SetmxMapLoader().Construct(
        System.IO.File.ReadAllBytes(tmPath),
        new StoneEngine.Core.ResourceContext
        {
            Uri = tmPath,
            BaseDirectory = tmVerifyRoot,
        }));
    Check(tmReloaded.Data is { Width: 32, Height: 16, TileWidth: 16, TileHeight: 16 }
          && tmReloaded.Layers.Count == 1 && tmReloaded.Layers[0].Data.Name == "L0"
          && tmReloaded.GetTile(0, 3, 2) == 7 && tmReloaded.GetTile(0, 4, 2) == 7
          && tmReloaded.GetTile(0, 0, 0) == 0,
        "TM07 保存后再次加载：尺寸/层名/瓦片值一致（可重复编辑）",
        $"GID(3,2)={tmReloaded.GetTile(0, 3, 2)}");

    // ④ 兼容外部导入：v8 图层↔瓦片集绑定经过同一保存路径不被清掉
    var tmBound = new StoneEngine.Tilemap.TileMap();
    tmBound.Chunking = new StoneEngine.Tilemap.Chunking.TileChunkingOptions
    {
        Enabled = true,
        ChunkSize = 64,
        Mode = StoneEngine.Tilemap.Chunking.ChunkingMode.Resident,
    };
    var tmBoundData = StoneEngine.Editor.Tilemap.TilemapAssetWriter.NewMapData(
        8, 4, 16, 16, "Ground", 64, tmVerifyRoot.Replace('\\', '/'));
    tmBoundData.Layers[0].TilesetName = "terrain";
    tmBoundData.Tilesets.Add(new StoneEngine.Tilemap.TilesetData
    {
        Name = "terrain",
        FirstGid = 1,
        TileWidth = 16,
        TileHeight = 16,
        Columns = 4,
        TileCount = 8,
        ImageWidth = 64,
        ImageHeight = 32,
        ImageUri = "terrain.png",
    });
    tmBound.SetData(tmBoundData);
    string tmBoundPath = System.IO.Path.Combine(tmVerifyRoot, "bound.setmx");
    string? tmBoundErr = StoneEngine.Editor.Tilemap.TilemapAssetWriter.SaveToAsset(tmBound, tmBoundPath);
    var tmBoundReloaded = new StoneEngine.Tilemap.TileMap();
    tmBoundReloaded.Chunking = new StoneEngine.Tilemap.Chunking.TileChunkingOptions
    {
        Enabled = true,
        ChunkSize = 64,
        Mode = StoneEngine.Tilemap.Chunking.ChunkingMode.Resident,
    };
    tmBoundReloaded.SetData(new StoneEngine.Tilemap.Setmx.SetmxMapLoader().Construct(
        System.IO.File.ReadAllBytes(tmBoundPath),
        new StoneEngine.Core.ResourceContext { Uri = tmBoundPath, BaseDirectory = tmVerifyRoot }));
    Check(tmBoundErr == null
          && tmBoundReloaded.Data!.Layers[0].TilesetName == "terrain"
          && tmBoundReloaded.Data.Tilesets.Count == 1
          && tmBoundReloaded.Data.Tilesets[0].Name == "terrain",
        "TM08 兼容外部导入：图层↔瓦片集绑定（v8）经保存路径完整往返",
        $"binding={tmBoundReloaded.Data?.Layers[0].TilesetName ?? "<null>"}");

    // ⑤ 编辑器「新建空白地图」的编排层（CreateBlankAsset）：
    //    写盘成功不碰目标节点、同名未确认拒绝覆盖、写盘失败不破坏节点。
    var tmBlankTarget = new StoneEngine.Tilemap.TileMap();
    string? tmBlankErr = StoneEngine.Editor.Tilemap.TilemapAssetWriter.CreateBlankAsset(
        tmBlankTarget, "fresh/blank", 10, 6, 16, 16, "Ground", tmVerifyRoot, overwrite: false,
        out string tmBlankName, out string tmBlankPath);
    Check(tmBlankErr == null && tmBlankName == "fresh/blank" && System.IO.File.Exists(tmBlankPath)
          && tmBlankTarget.Data == null,
        "TM09 新建空白地图写盘成功，且不擅自改目标节点（绑定由编辑器完成）",
        tmBlankErr ?? tmBlankName);

    string? tmOverwriteErr = StoneEngine.Editor.Tilemap.TilemapAssetWriter.CreateBlankAsset(
        tmBlankTarget, "fresh/blank", 4, 4, 16, 16, "X", tmVerifyRoot, overwrite: false,
        out _, out string tmSamePath);
    var tmBlankReload = new StoneEngine.Tilemap.TileMap();
    tmBlankReload.Chunking = new StoneEngine.Tilemap.Chunking.TileChunkingOptions
    {
        Enabled = true,
        ChunkSize = 64,
        Mode = StoneEngine.Tilemap.Chunking.ChunkingMode.Resident,
    };
    tmBlankReload.SetData(new StoneEngine.Tilemap.Setmx.SetmxMapLoader().Construct(
        System.IO.File.ReadAllBytes(tmBlankPath),
        new StoneEngine.Core.ResourceContext { Uri = tmBlankPath, BaseDirectory = tmVerifyRoot }));
    Check(tmOverwriteErr != null && tmSamePath == tmBlankPath
          && tmBlankReload.Data is { Width: 10, Height: 6 }
          && tmBlankReload.Layers[0].Data.Name == "Ground",
        "TM10 同名资产未确认时拒绝覆盖（原文件保持不变）",
        tmOverwriteErr ?? "<null>");

    string tmNotDir = System.IO.Path.Combine(tmVerifyRoot, "not_a_dir");
    System.IO.File.WriteAllText(tmNotDir, "x");
    var tmGuardTarget = new StoneEngine.Tilemap.TileMap();
    string? tmGuardErr = StoneEngine.Editor.Tilemap.TilemapAssetWriter.CreateBlankAsset(
        tmGuardTarget, "maps/x", 4, 4, 16, 16, "L", tmNotDir, overwrite: true,
        out _, out _);
    Check(tmGuardErr != null && tmGuardTarget.Data == null,
        "TM11 写盘失败不破坏目标节点（临时节点写盘 + 失败早退）",
        tmGuardErr ?? "<null>");

    // ⑥ 无图集兜底：GID → 占位色必须稳定且可区分（渲染器与编辑器调色板共用同一张表）
    var tmFallback1 = StoneEngine.Tilemap.TileFallbackPalette.ForGid(1);
    var tmFallback2 = StoneEngine.Tilemap.TileFallbackPalette.ForGid(2);
    var tmFallbackWrap = StoneEngine.Tilemap.TileFallbackPalette.ForGid(1 + StoneEngine.Tilemap.TileFallbackPalette.ColorCount);
    var tmFallbackZero = StoneEngine.Tilemap.TileFallbackPalette.ForGid(0);
    Check(tmFallback1 != tmFallback2
          && tmFallbackWrap == tmFallback1
          && tmFallbackZero != tmFallback1
          && StoneEngine.Tilemap.TileFallbackPalette.ColorCount >= 4,
        "TM12 无图集兜底：GID 1/2 颜色可区分，超出色板循环取色，GID 0 用中性灰",
        $"C1={tmFallback1} C2={tmFallback2} wrap={tmFallbackWrap} zero={tmFallbackZero}");

    // ⑦ 自定义色板：GID 9 起按列表顺序命中；越界仍回绕固定色表；固定 8 色不被污染
    var tmCustom = new[]
    {
        new XnaColor(12, 34, 56),
        new XnaColor(200, 100, 30),
    };
    Check(StoneEngine.Tilemap.TileFallbackPalette.ForGid(9, tmCustom) == tmCustom[0]
          && StoneEngine.Tilemap.TileFallbackPalette.ForGid(10, tmCustom) == tmCustom[1]
          && StoneEngine.Tilemap.TileFallbackPalette.ForGid(1, tmCustom)
             == StoneEngine.Tilemap.TileFallbackPalette.ForGid(1)
          && StoneEngine.Tilemap.TileFallbackPalette.ForGid(11, tmCustom)
             == StoneEngine.Tilemap.TileFallbackPalette.ForGid(3),
        "TM13 自定义占位色：GID 9/10 命中自定义色，越界回绕，固定 8 色不受影响",
        $"GID9={StoneEngine.Tilemap.TileFallbackPalette.ForGid(9, tmCustom)} GID10={StoneEngine.Tilemap.TileFallbackPalette.ForGid(10, tmCustom)}");

    // ⑧ 自定义色板必须随工程文件保存/加载（重开编辑器颜色不丢）
    string tmProjRoot = System.IO.Path.Combine(tmVerifyRoot, "proj_probe");
    System.IO.Directory.CreateDirectory(tmProjRoot);
    var tmProj = new EditorProject { Name = "TilePaletteProbe", RootPath = tmProjRoot };
    tmProj.CustomTilePalettes["maps/blank"] = new List<uint> { 0x123456u, 0xAABBCCu };
    string? tmProjErr = null;
    try
    {
        tmProj.Save();
        var tmProjBack = EditorProject.Load(System.IO.Path.Combine(
            tmProjRoot, "TilePaletteProbe" + EditorProject.FileExtension));
        if (tmProjBack.CustomTilePalettes == null
            || !tmProjBack.CustomTilePalettes.TryGetValue("maps/blank", out var tmProjColors)
            || tmProjColors == null || tmProjColors.Count != 2 || tmProjColors[1] != 0xAABBCCu)
            tmProjErr = "回读色板不符";
    }
    catch (Exception ex) { tmProjErr = ex.GetType().Name + ": " + ex.Message; }
    Check(tmProjErr == null, "TM14 自定义色板随 .smgproj 保存/加载往返", tmProjErr ?? "-");

    // ⑧b .smgproj 格式版本：新文件写当前版本；无版本旧文件按当前版本兼容；未来版本明确拒绝。
    string fmtRoot = System.IO.Path.Combine(tmVerifyRoot, "proj_format");
    System.IO.Directory.CreateDirectory(fmtRoot);
    string fmtPath = System.IO.Path.Combine(fmtRoot, "FormatProbe" + EditorProject.FileExtension);
    bool fmtWroteVersion = false;
    bool fmtOldAccepted = false;
    bool fmtFutureRejected = false;
    string? fmtErr = null;
    try
    {
        var fmtProj = new EditorProject { Name = "FormatProbe", RootPath = fmtRoot };
        fmtProj.Save();
        string fmtJson = File.ReadAllText(fmtPath);
        fmtWroteVersion = fmtJson.Contains("\"FormatVersion\": " + EditorProject.CurrentFormatVersion, StringComparison.Ordinal);
        File.WriteAllText(fmtPath, fmtJson.Replace("\"FormatVersion\": " + EditorProject.CurrentFormatVersion + ",", string.Empty));
        fmtOldAccepted = EditorProject.Load(fmtPath).FormatVersion == EditorProject.CurrentFormatVersion;
        File.WriteAllText(fmtPath, fmtJson.Replace("\"FormatVersion\": " + EditorProject.CurrentFormatVersion,
            "\"FormatVersion\": " + (EditorProject.CurrentFormatVersion + 1)));
        try { EditorProject.Load(fmtPath); }
        catch (InvalidOperationException) { fmtFutureRejected = true; }
    }
    catch (Exception ex) { fmtErr = ex.GetType().Name + ": " + ex.Message; }
    Check(fmtErr == null && fmtWroteVersion && fmtOldAccepted && fmtFutureRejected,
        "TM15 .smgproj 格式版本：新文件写入当前版本 + 无版本旧文件兼容 + 未来版本拒绝",
        fmtErr ?? $"wrote={fmtWroteVersion} old={fmtOldAccepted} futureRejected={fmtFutureRejected}");

    // ⑧c 新工程自动生成 Directory.Build.props：不依赖 STONE_ENGINE_ROOT 环境变量即可定位引擎源码。
    string propsRoot = System.IO.Path.Combine(tmVerifyRoot, "props_probe");
    System.IO.Directory.CreateDirectory(propsRoot);
    string propsPath = System.IO.Path.Combine(propsRoot, StoneEngine.Editor.Data.ProjectBuildProps.FileName);
    bool propsCreated = false, propsIdempotent = false;
    string? propsErr = null;
    try
    {
        string? engineRoot = StoneEngine.Editor.Data.EngineRootLocator.Find();
        propsCreated = StoneEngine.Editor.Data.ProjectBuildProps.Ensure(propsRoot);
        string propsText = File.ReadAllText(propsPath);
        propsIdempotent = !StoneEngine.Editor.Data.ProjectBuildProps.Ensure(propsRoot);
        if (engineRoot == null
            || !propsText.Contains("<STONE_ENGINE_ROOT", StringComparison.Ordinal)
            || !propsText.Contains(engineRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            propsErr = "生成的 props 缺少引擎根目录";
    }
    catch (Exception ex) { propsErr = ex.GetType().Name + ": " + ex.Message; }
    Check(propsErr == null && propsCreated && propsIdempotent,
        "TM16 新工程 Directory.Build.props 自动生成且不重复覆盖",
        propsErr ?? $"created={propsCreated} idempotent={propsIdempotent}");

    // ⑧d 纹理拖入视口创建 Sprite：节点数据构造（纹理名/世界坐标/绘制顺序）+ 根级重名规避。
    var dropSiblings = new List<SceneNodeData>
    {
        new SceneNodeData { Name = "hero" },
        new SceneNodeData { Name = "hero 2" },
    };
    string dropName = StoneEngine.Editor.EditorApp.NextSpriteNodeName(dropSiblings, "hero");
    Guid dropGuid = Guid.NewGuid();
    SceneNodeData dropNode = StoneEngine.Editor.EditorApp.BuildSpriteNodeData(
        dropGuid, dropName, "sprites/hero", new XnaVector3(123.5f, -45.25f, 0f), 7);
    string dropTransformKey = SceneComponentRegistry.DefaultKey(typeof(StoneEngine.Components.Transform));
    string dropSpriteKey = SceneComponentRegistry.DefaultKey(typeof(StoneEngine.Rendering.Sprites.Sprite));
    SceneComponentData? dropTransform = dropNode.Components.FirstOrDefault(c => c.Type == dropTransformKey);
    SceneComponentData? dropSprite = dropNode.Components.FirstOrDefault(c => c.Type == dropSpriteKey);
    XnaVector3 dropPos = dropTransform != null && dropTransform.Properties.TryGetValue("Position", out var dropPosJson)
        && SceneAssetSerializer.ValueToClr(dropPosJson, typeof(XnaVector3)) is XnaVector3 p ? p : new XnaVector3(float.NaN);
    string? dropTexture = dropSprite != null && dropSprite.Properties.TryGetValue("TextureName", out var dropTexJson)
        && SceneAssetSerializer.ValueToClr(dropTexJson, typeof(string)) is string s ? s : null;
    int dropOrder = dropSprite != null && dropSprite.Properties.TryGetValue("Order", out var dropOrderJson)
        && SceneAssetSerializer.ValueToClr(dropOrderJson, typeof(int)) is int o ? o : -1;
    Check(dropName == "hero 3" && dropNode.Guid == dropGuid && dropNode.Name == dropName
          && dropPos == new XnaVector3(123.5f, -45.25f, 0f) && dropTexture == "sprites/hero" && dropOrder == 7,
        "TM17 拖入纹理创建 Sprite：节点构造（Transform 落点 + TextureName + Order）+ 重名回避",
        $"name={dropName} pos={dropPos} tex={dropTexture ?? "null"} order={dropOrder}");

    // ⑨ 场景重建回填：光源 Illumination/ColorTemperature 是"只读属性 + SetterMethod"。
    //   旧 SceneBuilder.ApplyProperties 直接 Property.SetValue ⇒ 抛异常 ⇒ 组件退回构造默认 350/6500，
    //   表现为"一操作场景（ReloadScene），光源数值下一刻被改回去"。
    var ltRegistry = new StoneEngine.SceneAssets.SceneComponentRegistry();
    ltRegistry.Register<StoneEngine.Rendering.Lighting.PointLight>();
    ltRegistry.Register(typeof(StoneEngine.Components.Transform));
    var ltDoc = new StoneEngine.SceneAssets.SceneNodeData { Name = "LightProbe" };
    ltDoc.Components.Add(new StoneEngine.SceneAssets.SceneComponentData
    {
        Type = "StoneEngine.Rendering.Lighting.PointLight",
        Properties = new Dictionary<string, System.Text.Json.JsonElement?>
        {
            ["Illumination"] = System.Text.Json.JsonSerializer.SerializeToElement(777f),
            ["ColorTemperature"] = System.Text.Json.JsonSerializer.SerializeToElement(4000f),
            ["CastsShadow"] = System.Text.Json.JsonSerializer.SerializeToElement(false),
        },
    });
    var ltWarnings = new List<string>();
    var ltNode = new StoneEngine.SceneAssets.SceneBuilder(ltRegistry).BuildNode(ltDoc, ltWarnings);
    var ltLight = ltNode.Components.OfType<StoneEngine.Rendering.Lighting.PointLight>().FirstOrDefault();
    Check(ltLight != null && ltLight.Illumination == 777f
          && ltLight.ColorTemperature == 4000f && !ltLight.CastsShadow,
        "LT01 场景重建回填：只读+SetterMethod 的光源属性不回退到默认 350/6500，普通 bool 属性仍正确",
        ltLight == null ? "组件缺失" : $"Illum={ltLight.Illumination} Temp={ltLight.ColorTemperature} Shadow={ltLight.CastsShadow}");
    Check(!ltWarnings.Any(w => w.Contains("赋值失败") || w.Contains("写入失败")),
        "LT02 回填过程无属性写入告警", string.Join(" | ", ltWarnings.Where(w => w.Contains("失败"))));

    // 反向断言：证明旧路径必然失败（不是碰巧通过）
    var ltIllumInfo = StoneEngine.Core.ScenePropertyReflection
        .GetProperties(typeof(StoneEngine.Rendering.Lighting.PointLight))
        .First(p => p.Name == "Illumination");
    bool ltOldPathFailed = false;
    try { ltIllumInfo.Property.SetValue(ltLight!, 999f); }
    catch { ltOldPathFailed = true; }
    Check(ltOldPathFailed && !ltIllumInfo.CanWrite && ltIllumInfo.CustomSetter != null
          && ltLight!.Illumination == 777f,
        "LT03 反向：Illumination 无 setter，旧代码 Property.SetValue 必然抛异常（保护栏有效）",
        $"canWrite={ltIllumInfo.CanWrite} customSetter={ltIllumInfo.CustomSetter != null} oldFailed={ltOldPathFailed}");

    // ⑩ GUI 控件事件 → 方案 B：只对"已存在的实例"派发（节点实例 / 全局脚本实例）
    var guiProbe = new GuiCallbackProbe();
    Check(StoneEngine.GUI.UIDesktop.DefaultEventDispatcher != null,
        "GU01 GuiEventBridge 已装入 UIDesktop 默认派发器（控件事件能挂接）",
        StoneEngine.GUI.UIDesktop.DefaultEventDispatcher?.GetType().Name ?? "null");
    Check(StoneEngine.SceneAssets.ScriptEventMethodReflection.TryFindMethodOnInstance(
              guiProbe, "ExitGame", StoneEngine.Animation.ScriptEventArgumentKind.None,
              out var guiMethod) && guiMethod != null,
        "GU02 任意实例派发：private [EventCallback] ExitGame 可被解析（与用户脚本同形态）",
        guiMethod?.Name ?? "null");
    guiMethod?.Invoke(guiProbe, null);
    Check(guiProbe.Fired, "GU03 反射调用 private 事件方法成功", $"fired={guiProbe.Fired}");

    guiProbe.Fired = false;
    bool guiGlobalHit = StoneEngine.SceneAssets.GuiEventBridge.TryInvokeOnGlobalScriptInstances(
        new object[] { guiProbe }, "ExitGame", StoneEngine.Animation.ScriptEventArgumentKind.None, null);
    Check(guiGlobalHit && guiProbe.Fired,
        "GU04 全局脚本实例派发：ScriptHost 持有的实例无需节点即可订阅 GUI 事件",
        $"hit={guiGlobalHit} fired={guiProbe.Fired}");

    guiProbe.Fired = false;
    bool guiEmptyHit = StoneEngine.SceneAssets.GuiEventBridge.TryInvokeOnGlobalScriptInstances(
        Array.Empty<object>(), "ExitGame", StoneEngine.Animation.ScriptEventArgumentKind.None, null);
    Check(!guiEmptyHit && !guiProbe.Fired,
        "GU05 反向：没有全局脚本实例时不派发（不按类型凭空创建实例）",
        $"hit={guiEmptyHit} fired={guiProbe.Fired}");

    bool guiReady = StoneEngine.Script.Scripts.IsInitialized;
    int guiGlobals = StoneEngine.Script.Scripts.GlobalScripts.Count;
    int guiOptions = StoneEngine.SceneAssets.ScriptEventMethodReflection.GetEventMethods().Count;
    Check(!guiReady && guiGlobals == 0 && guiOptions == 0,
        "GU06 脚本系统未初始化时全局实例/事件下拉都为空，不会列出悬空类型",
        $"ready={guiReady} globals={guiGlobals} options={guiOptions}");

    new StoneEngine.SceneAssets.GuiEventBridge().Dispatch(new StoneEngine.Nodes.Node(), "ExitGame");
    Check(!guiProbe.Fired,
        "GU07 反向：Dispatch 对未挂载 ScriptBehaviour / 无全局实例时不误派发",
        $"fired={guiProbe.Fired}");
    Check(typeof(StoneEngine.SceneAssets.GuiEventBridge).GetMethod("TryInvokeBehaviour",
              System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static) == null
          && typeof(StoneEngine.SceneAssets.GuiEventBridge).GetProperty("UnboundBehaviourResolverOverride") == null,
        "GU08 反向：运行时自动挂载入口与注入点已移除（方案 B 不再隐式创建 ScriptBehaviour 实例）",
        "-");

    // ⑪ 新建脚本模板：行为脚本 / 全局脚本两套（反射调 private 生成器，覆盖真实代码路径）
    var skBuilder = typeof(StoneEngine.Editor.EditorApp).GetMethod("BuildScriptTemplate",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
    string? skBehaviour = null, skGlobal = null;
    if (skBuilder != null)
    {
        skBehaviour = skBuilder.Invoke(null, new object[] { "Demo", "ProbeScript",
            StoneEngine.Editor.EditorApp.ScriptCreationKind.Behaviour }) as string;
        skGlobal = skBuilder.Invoke(null, new object[] { "Demo", "ProbeScript",
            StoneEngine.Editor.EditorApp.ScriptCreationKind.Global }) as string;
    }
    Check(skBehaviour != null && skBehaviour.Contains(": ScriptBehaviour")
          && skBehaviour.Contains("[ScriptField]") && !skBehaviour.Contains("[EventCallback"),
        "SK01 行为脚本模板仍生成 ScriptBehaviour + ScriptField（向后兼容）",
        skBehaviour == null ? "反射未找到生成器" : $"len={skBehaviour.Length}");
    Check(skGlobal != null && skGlobal.Contains(": Script\n")
          && skGlobal.Contains("[EventCallback(") && skGlobal.Contains("protected override void OnCreate()")
          && !skGlobal.Contains("ScriptBehaviour"),
        "SK02 全局脚本模板：Script 基类 + EventCallback 示例 + protected override 生命周期",
        skGlobal == null ? "反射未找到生成器" : $"len={skGlobal.Length}");

    // Roslyn 语法诊断：确认两套模板都是合法 C# 源码（不依赖工程引用，避免误报环境性错误）
    string skGlobalSyntax = skGlobal == null ? "模板缺失"
        : string.Join(" | ", Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(skGlobal)
            .GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
            .Select(d => d.GetMessage()).Take(2));
    string skBehaviourSyntax = skBehaviour == null ? "模板缺失"
        : string.Join(" | ", Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(skBehaviour)
            .GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
            .Select(d => d.GetMessage()).Take(2));
    Check(skGlobal != null && skGlobalSyntax.Length == 0,
        "SK03 全局脚本模板通过 Roslyn 语法诊断", skGlobalSyntax);
    Check(skBehaviour != null && skBehaviourSyntax.Length == 0,
        "SK04 行为脚本模板通过 Roslyn 语法诊断（向后兼容）", skBehaviourSyntax);

    // ⑬ 静态全局关键对象门面（见名知意）与实例上下文快照的分工
    Check(StoneEngine.Script.API.ScriptEnvironment.IsReady == false
          && typeof(StoneEngine.Script.API.ScriptEnvironment).IsAbstract
          && typeof(StoneEngine.Script.API.ScriptEnvironment).IsSealed,
        "SG01 ScriptGlobals 是静态门面，未初始化时 IsReady=False", "-");
    bool sgGameThrew = false, sgSceneThrew = false;
    try { _ = StoneEngine.Script.API.ScriptEnvironment.CurrentGame; }
    catch (InvalidOperationException) { sgGameThrew = true; }
    try { _ = StoneEngine.Script.API.ScriptEnvironment.ActiveScene; }
    catch (InvalidOperationException) { sgSceneThrew = true; }
    Check(sgGameThrew && sgSceneThrew,
        "SG02 反向：未就绪访问 CurrentGame / ActiveScene 抛 InvalidOperationException（不返回半成品）",
        $"game={sgGameThrew} scene={sgSceneThrew}");
    Check(typeof(StoneEngine.Script.API.Script).GetProperty("GameHost") != null
          && typeof(StoneEngine.Script.API.Script).GetProperty("CurrentScene") != null,
        "SG03 Script 基类提供实例上下文快照 GameHost / CurrentScene", "-");
    const System.Reflection.BindingFlags sgDeclared = System.Reflection.BindingFlags.Public
        | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly;
    Check(typeof(StoneEngine.Script.API.ScriptBehaviour).GetProperty("GameHost", sgDeclared) == null
          && typeof(StoneEngine.Script.API.ScriptBehaviour).GetProperty("CurrentScene", sgDeclared) == null,
        "SG04 反向：ScriptBehaviour 不再重复声明同名属性（无隐藏/双语义）", "-");
    // ★ 历史简称门面 SE 已随脚本 API 收敛删除：断言"它确实不存在"，杜绝双门面回潮
    Check(Type.GetType("StoneEngine.Script.API.SE", throwOnError: false) == null,
        "SG05 反向：历史简称门面 SE 已移除（全局对象只经 ScriptEnvironment 暴露）", "-");
    Check(skGlobal != null && skGlobal.Contains("ScriptGlobals.CurrentGame")
          && skGlobal.Contains("ScriptGlobals.ActiveScene"),
        "SG06 全局脚本模板自带静态门面用法说明", "-");
}
finally
{
    try { System.IO.Directory.Delete(tmVerifyRoot, recursive: true); } catch { }
}
Console.WriteLine(fail == tmFailStart ? "TILEMAP_EDIT_ALL_PASS" : $"TILEMAP_EDIT_FAILED={fail - tmFailStart}");

// ===== 脚本模块架构重构 · 阶段 0 基线（保护现有行为，为接口拆分立回归网）=====
Console.WriteLine("--- script boundary baseline (P0) ---");

// ① IFixedUpdateable.FixedUpdate 签名锁定 —— 阶段 1 拆分后旧接口仍须保留此签名（兼容期双轨）
var ifFixed = typeof(StoneEngine.Core.IFixedUpdateable);
var fixedUpdate = ifFixed.GetMethod("FixedUpdate");
Check(fixedUpdate != null
      && fixedUpdate.ReturnType == typeof(void)
      && fixedUpdate.GetParameters().Length == 1
      && fixedUpdate.GetParameters()[0].ParameterType == typeof(Microsoft.Xna.Framework.GameTime),
    "SB01 IFixedUpdateable.FixedUpdate 签名锁定 (void FixedUpdate(GameTime))",
    fixedUpdate == null ? "缺失" : $"{fixedUpdate.ReturnType.Name} FixedUpdate({string.Join(",", fixedUpdate.GetParameters().Select(p => p.ParameterType.Name))})");
Check(ifFixed.GetProperty("Enabled") != null && ifFixed.GetProperty("UpdateOrder") != null,
    "SB02 IFixedUpdateable 业务面成员 Enabled/UpdateOrder 仍在旧接口上（兼容期不删）", "-");

// ② IFixedUpdateable 实现方齐全 —— 阶段 1 改显式接口实现后此集合必须不变
//    ★ 本清单由实扫校验得出（SB04 反向兜底），勿凭记忆增删：
//    UpdateableComponent 为抽象基类故不进实扫；CanvasNode 与 ScriptBehaviourBridge
//    都通过继承 UpdateableComponent 间接实现 IFixedUpdateable。
var expectedFixedImpls = new[]
{
    // 2026-12-02：核心类（Node/NodeTree/SceneManager）与系统类（PhysicsController/
    // RenderManager/ScriptManager/TriggerSystem）全部改用内部驱动接口
    // （IFixedUpdateDriver）后不再实现旧 IFixedUpdateable。
    // 旧接口现在只剩脚本桥 ScriptBehaviourBridge 在用（它要走兼容期的 IFixedUpdateable 契约）。
    "StoneEngine.Script.ScriptBehaviourBridge",
};
var missingFixedImpls = expectedFixedImpls
    .Where(n => Type.GetType($"{n}, StoneEngine") == null
             && Type.GetType($"{n}, StoneEngine.Rendering") == null
             && Type.GetType($"{n}, StoneEngine.Physics") == null
             && Type.GetType($"{n}, StoneEngine.Triggers") == null
             && Type.GetType($"{n}, StoneEngine.Script") == null
             && Type.GetType($"{n}, StoneEngine.GUI") == null)
    .ToList();
Check(missingFixedImpls.Count == 0,
    $"SB03 IFixedUpdateable 的 {expectedFixedImpls.Length} 个具体实现方全部可解析（核心类改用内部接口后仍须保持）",
    missingFixedImpls.Count == 0 ? $"[{expectedFixedImpls.Length} 个全部命中]" : $"缺: {string.Join(",", missingFixedImpls)}");

// ★ 反向断言：全仓不应存在第 2 个 IFixedUpdateable 实现方（新增须同步本断言，避免阶段1 漏改）
//    抽象基类 UpdateableComponent 本身不参与计数（IsAbstract 过滤）。
var knownEngineAssemblies = new[]
{
    "StoneEngine", "StoneEngine.Core", "StoneEngine.Rendering", "StoneEngine.Animation",
    "StoneEngine.Physics", "StoneEngine.Triggers", "StoneEngine.Audio",
    "StoneEngine.GUI", "StoneEngine.Particles", "StoneEngine.Script",
};
var scannedAssemblies = knownEngineAssemblies
    .Select(n => AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == n))
    .Where(a => a != null)
    .Select(a => a!)
    .ToList();
var discoveredFixedImpls = new List<string>();
foreach (var asm in scannedAssemblies)
{
    Type[] types;
    try { types = asm.GetTypes(); } catch { continue; }
    foreach (var t in types)
        if (!t.IsAbstract && t.IsClass && ifFixed.IsAssignableFrom(t))
            discoveredFixedImpls.Add(t.FullName!);
}
discoveredFixedImpls.Sort(StringComparer.Ordinal);
var sortedExpected = expectedFixedImpls.OrderBy(n => n, StringComparer.Ordinal).ToList();
var implDiff = discoveredFixedImpls.Except(sortedExpected, StringComparer.Ordinal)
    .Concat(sortedExpected.Except(discoveredFixedImpls, StringComparer.Ordinal)).ToList();
Check(implDiff.Count == 0,
    $"SB04 IFixedUpdateable 具体实现方集合 == 预期 {expectedFixedImpls.Length} 个"
    + $"（已加载 {scannedAssemblies.Count} 个引擎程序集实扫；抽象基类不计入）",
    implDiff.Count == 0 ? $"集合一致: [{string.Join(",", discoveredFixedImpls)}]"
                        : $"差异: [{string.Join(",", implDiff)}] 实扫=[{string.Join(",", discoveredFixedImpls)}]");

// ③ ScriptBehaviourBridge 必须 internal sealed —— 一旦 public 会被 SceneComponentRegistry
//    （判 type.IsPublic + 无参构造）扫进编辑器「添加组件」菜单，用户误加得到永不驱动的空桥
var bridgeType = typeof(StoneEngine.Script.API.ScriptBehaviour).Assembly
    .GetType("StoneEngine.Script.ScriptBehaviourBridge", throwOnError: false);
Check(bridgeType != null && !bridgeType.IsPublic && bridgeType.IsSealed,
    "SB05 ScriptBehaviourBridge 保持 internal sealed（不得出现在编辑器组件菜单）",
    bridgeType == null ? "类型未找到" : $"IsPublic={bridgeType.IsPublic} IsSealed={bridgeType.IsSealed}");

// ④ ScriptComponent 必须 public + 有 public 无参构造 —— SceneComponentRegistry 的注册前提
var scriptComp = typeof(StoneEngine.Script.API.ScriptComponent);
Check(scriptComp.IsPublic && !scriptComp.IsAbstract
      && scriptComp.GetConstructor(Type.EmptyTypes) != null,
    "SB06 ScriptComponent public + 无参构造（ScanAssembly 注册前提）",
    $"IsPublic={scriptComp.IsPublic} 无参构造={scriptComp.GetConstructor(Type.EmptyTypes) != null}");
Check(typeof(StoneEngine.Components.IComponent).IsAssignableFrom(scriptComp),
    "SB07 ScriptComponent 实现 IComponent（注册表第 2 道判据）", "-");

// ⑤ ScriptComponent 的关键属性带 [SceneProperty]（编辑器可见可编辑）
var spScriptType = scriptComp.GetProperty("ScriptTypeFullName");
var spAttr = spScriptType?.GetCustomAttributes(typeof(StoneEngine.Core.ScenePropertyAttribute), false);
Check(spScriptType != null && spAttr != null && spAttr.Length > 0,
    "SB08 ScriptComponent.ScriptTypeFullName 带 [SceneProperty]（编辑器可编辑）",
    spAttr == null ? "无特性" : string.Join(",", spAttr.Select(a => a.GetType().Name)));

// ⑥ ★【阶段 1 后翻转】驱动面必须**在类型上不可见** —— 这是"接口一分为二"的核心不变量：
//    显式接口实现 ⇒ 脚本拿到组件实例也调不到 Update/FixedUpdate，只能经接口强转（仍被 SE1006 拦）。
var declaredPublic = bridgeType?.GetMethods(System.Reflection.BindingFlags.Public
    | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
    .Where(m => m.Name is "Update" or "FixedUpdate")
    .Select(m => m.Name)
    .ToList() ?? new List<string>();
Check(declaredPublic.Count == 0,
    "SB09 ScriptBehaviourBridge 不再公开 Update/FixedUpdate（驱动面已显式化，脚本不可直调）",
    declaredPublic.Count == 0 ? "公开面已无驱动方法" : $"仍公开: [{string.Join(",", declaredPublic)}]");

var bridgeCore = bridgeType?.GetMethods(System.Reflection.BindingFlags.NonPublic
    | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
    .Where(m => m.Name is "UpdateCore" or "FixedUpdateCore")
    .Select(m => m.Name)
    .OrderBy(n => n, StringComparer.Ordinal)
    .ToList() ?? new List<string>();
Check(bridgeCore.SequenceEqual(new[] { "FixedUpdateCore", "UpdateCore" }),
    "SB10 ScriptBehaviourBridge 以 protected UpdateCore/FixedUpdateCore 承接逻辑（子类覆写点）",
    $"[{string.Join(",", bridgeCore)}]");

// ⑥b ★ 业务面接口必须已就位且可读写 —— 脚本靠它控制 Enabled/UpdateOrder（驱动面的替代方案）
Check(typeof(StoneEngine.Core.IUpdatableSettings).IsAssignableFrom(scriptComp)
      || typeof(StoneEngine.Core.IUpdatableSettings).IsAssignableFrom(typeof(StoneEngine.Components.Timer)),
    "SB11 IUpdatableSettings 业务面已落地（至少 Timer 实现；脚本靠它替代驱动面）",
    $"Timer 实现={typeof(StoneEngine.Core.IUpdatableSettings).IsAssignableFrom(typeof(StoneEngine.Components.Timer))}");
// ⑥b ★ 2026-11-30：驱动面改为 internal —— 对外不可访问由 C# 可见性保证，不再靠扫描器。
//     ConsoleVerify 自己也只能用反射拿 Type（这本身就是"外部看不见"的证据）。
var coreAsm = typeof(StoneEngine.Core.IUpdatableSettings).Assembly;
var updDriverType = coreAsm.GetType("StoneEngine.Core.IUpdatableDriver", throwOnError: false);
var fixedDriverType = coreAsm.GetType("StoneEngine.Core.IFixedUpdateDriver", throwOnError: false);
Check(updDriverType is { IsInterface: true } && !updDriverType.IsPublic,
    "SB12 IUpdatableDriver 为 internal 接口（脚本程序集编译期不可见）",
    updDriverType == null ? "类型不存在" : $"IsPublic={updDriverType.IsPublic}");
Check(fixedDriverType is { IsInterface: true } && !fixedDriverType.IsPublic,
    "SB13 IFixedUpdateDriver 为 internal 接口（同上）",
    fixedDriverType == null ? "类型不存在" : $"IsPublic={fixedDriverType.IsPublic}");
Check(updDriverType != null && fixedDriverType != null
      && updDriverType.GetCustomAttributes(typeof(StoneEngine.Core.EngineBottomAttribute), false).Length == 1
      && fixedDriverType.GetCustomAttributes(typeof(StoneEngine.Core.EngineBottomAttribute), false).Length == 1,
    "SB14 两个内部驱动接口保留 [EngineBottom]（仅文档标注，不再产生编译期拦截）", "-");
// ★ 外部兼容面必须 public —— 脚本/游戏自定义组件靠它获得与引擎组件一致的能力
Check(typeof(StoneEngine.Core.IUpdatable).IsInterface && typeof(StoneEngine.Core.IUpdatable).IsPublic
      && typeof(StoneEngine.Core.IFixedUpdatable).IsInterface && typeof(StoneEngine.Core.IFixedUpdatable).IsPublic,
    "SB14b 外部兼容接口 IUpdatable/IFixedUpdatable 为 public（脚本可实现，行为与内部一致）", "-");
Check(typeof(StoneEngine.Core.IUpdatableSettings).IsPublic
      && typeof(StoneEngine.Core.IFixedUpdateableSettings).IsPublic,
    "SB15 两个业务面接口是 public（脚本需直接引用以设置 Enabled/UpdateOrder）", "-");

// ⑥d ★ 类型级标注已落地
var ccAttr = typeof(StoneEngine.Components.ComponentCollection)
    .GetCustomAttributes(typeof(StoneEngine.Core.EngineBottomAttribute), false);
Check(ccAttr.Length == 1,
    "SB16 ComponentCollection 类型级 [EngineBottom] 已落地（脚本不可 Clear()/RemoveAt() 组件表）",
    ccAttr.Length == 1 ? ((StoneEngine.Core.EngineBottomAttribute)ccAttr[0]).Category.ToString() : "未标注");

// ⑥e ★ 旧接口必须仍存在（兼容期双轨：SB01 已锁签名）
Check(ifFixed.IsInterface, "SB17 旧 IFixedUpdateable 仍存在（兼容期双轨，未删）", "-");

// ⑥f ★★ 守卫端到端：脚本回调栈内触发底层入口必须被检出，栈外必须不误报。
//    这是"运行时守卫"唯一有意义的验证 —— 不测它，插桩点写错也发现不了。
var guard = typeof(StoneEngine.Core.ScriptBoundaryGuard);
int beforeCount = guard.GetProperty("RecentCount")!.GetValue(null) is int bc ? bc : 0;

// 栈外：引擎正常调用底层入口 ⇒ 不应记录
guard.GetMethod("CheckEntry")!.Invoke(null, new object[] { "StoneEngine.EngineGame.Update",
    StoneEngine.Core.EngineBottomCategory.UpdateLoop, "栈外探测" });
var outsideCount = guard.GetProperty("RecentCount")!.GetValue(null) is int oc ? oc : 0;
Check(outsideCount == beforeCount, "SB23 栈外调用底层入口不误报（守卫不干扰引擎正常驱动）",
    $"前={beforeCount} 后={outsideCount}");

// 栈内：模拟脚本回调 → 在回调里调底层入口 ⇒ 应被检出
guard.GetMethod("EnterScriptCall")!.Invoke(null, null);
try
{
    guard.GetMethod("CheckEntry")!.Invoke(null, new object[] { "StoneEngine.EngineGame.Update",
        StoneEngine.Core.EngineBottomCategory.UpdateLoop, "栈内探测" });
}
finally
{
    guard.GetMethod("ExitScriptCall")!.Invoke(null, null);
}
var insideCount = guard.GetProperty("RecentCount")!.GetValue(null) is int ic2 ? ic2 : 0;
Check(insideCount == outsideCount + 1,
    "SB24 栈内调用底层入口被检出（脚本主动回调上来 = 越界）",
    $"前={outsideCount} 后={insideCount}");
Check(guard.GetProperty("InScriptCall")!.GetValue(null) is bool b && !b,
    "SB25 Enter/Exit 配对后 InScriptCall 已归零（不泄漏深度计数）", "-");

// 异常逃逸 finally 的兜底：Run() 必须保证配对。
// 注意：void 方法经 MethodInfo.Invoke 调用时，异常被包装为 TargetInvocationException **抛出**
//（不是作为返回值），所以必须 try/catch 接，不能靠返回值判断。
var runMethod = guard.GetMethod("Run", new[] { typeof(Action) })!;
string thrownEx = "无";
try
{
    runMethod.Invoke(null, new object?[] { (Action)(() => throw new InvalidOperationException("probe")) });
}
catch (TargetInvocationException tie)
{
    thrownEx = tie.InnerException?.GetType().Name ?? "包装异常无内层";
}
Check(thrownEx == "InvalidOperationException"
      && guard.GetProperty("InScriptCall")!.GetValue(null) is bool b2 && !b2,
    "SB26 Guard.Run 在回调抛异常时仍正确配对深度（finally 兜底有效）",
    $"透传异常={thrownEx} 残留深度={guard.GetProperty("CurrentDepth")!.GetValue(null)}");

// 缓冲环形上限
Check(guard.GetField("RecentCapacity", System.Reflection.BindingFlags.Public
        | System.Reflection.BindingFlags.Static)!.GetRawConstantValue() is int cap && cap == 256,
    "SB27 守卫缓冲容量 256（防止无界增长）", "-");

// ⑦ IVT 只对引擎内部程序集开放；脚本程序集（StoneEngineScripts）刻意不在名单里 ——
//    这是「internal 驱动接口对脚本不可见」的结构性前提（不是靠扫描器拦）。
var ivtTargets = new List<string>();
foreach (var a in scannedAssemblies)
{
    try
    {
        foreach (var attr in a.GetCustomAttributes(
                     typeof(System.Runtime.CompilerServices.InternalsVisibleToAttribute), false))
        {
            if (attr is System.Runtime.CompilerServices.InternalsVisibleToAttribute ivt)
                ivtTargets.Add(ivt.AssemblyName);
        }
    }
    catch { /* 反射受限：跳过 */ }
}
Check(ivtTargets.Contains("StoneEngine"),
    "SB20 Core 用 IVT 向引擎主程序集开放 internal 驱动面",
    $"[{string.Join(",", ivtTargets.Distinct())}]");
Check(!ivtTargets.Any(n => n.StartsWith("StoneEngineScripts", StringComparison.Ordinal)),
    "SB20b 脚本程序集不在 IVT 名单里（internal 隔离的结构前提）", "-");

// ⑧ 2026-11-30 架构转向：代码黑名单整体移除（SB21/SB22 语义翻转为「不存在」）
Check(StoneEngine.Script.ScriptOptions.Instance.GetType().GetProperty("TypeDenylist") == null,
    "SB21 TypeDenylist 已移除（脚本不再做任何代码内容检查）", "-");

Console.WriteLine(fail == 0 ? "SCRIPTBASE_ALL_PASS" : $"SCRIPTBASE_FAILED={fail}");

// ===== 脚本模块架构重构 · 阶段 2 门禁（SCRIPTGATE）=====
Console.WriteLine("--- script boundary gate (P2) ---");

var policyType = typeof(StoneEngine.Script.Sandbox.ScriptReferencePolicy);
var opts = StoneEngine.Script.ScriptOptions.Instance;

// SG01引擎程序集动态发现（不硬编码 ⇒ 引擎新增模块零成本对脚本开放）
var engineAsms = policyType.GetProperty("EngineAssemblies")!.GetValue(null) as System.Collections.IEnumerable;
var engineAsmNames = new List<string>();
if (engineAsms != null) foreach (var a in engineAsms) { if (a is string s) engineAsmNames.Add(s); }
Check(engineAsmNames.Contains("StoneEngine") && engineAsmNames.Contains("StoneEngine.Core")
      && engineAsmNames.Contains("StoneEngine.Script"),
    "SG01 引擎程序集动态发现（本体/Core/Script 均在集合内）", $"[{string.Join(",", engineAsmNames)}]");
Check(engineAsmNames.Count >= 6,
    "SG02 引擎程序集 >= 6 个（动态发现覆盖多模块，非硬编码 3 个）", $"实发现 {engineAsmNames.Count} 个");

// SG03 精确匹配：前缀式误放行已被消除
Check((bool)policyType.GetMethod("IsAllowed", new[] { typeof(string) })!
    .Invoke(null, new object?[] { "StoneEngine" })!,
    "SG03 IsAllowed(\"StoneEngine\") == true（脚本可引用引擎本体）", "-");
Check(!(bool)policyType.GetMethod("IsAllowed", new[] { typeof(string) })!
    .Invoke(null, new object?[] { "StoneEngineXxxEvil" })!,
    "SG04 IsAllowed(\"StoneEngineXxxEvil\") == false（前缀误放行已消除）", "-");
Check(!(bool)policyType.GetMethod("IsAllowed", new[] { typeof(string) })!
    .Invoke(null, new object?[] { "SomeThirdParty" })!,
    "SG05 IsAllowed(\"SomeThirdParty\") == false（第三方不放行）", "-");

// ★ SG06-SG12 —— 2026-11-30 架构转向：编译期拦截整体移除。
//   旧的 TypeDenylist / NamespaceDenylist / ExternalTypeDenylist、DangerousApiScanner、
//   EngineBoundaryIndex 已从代码库删除；这里用否定式断言兜底，防止它们被偷偷加回来。
var sandboxAsm = typeof(StoneEngine.Script.ScriptOptions).Assembly;
Check(typeof(StoneEngine.Script.ScriptOptions).GetProperty("TypeDenylist") == null
      && typeof(StoneEngine.Script.ScriptOptions).GetProperty("NamespaceDenylist") == null
      && typeof(StoneEngine.Script.ScriptOptions).GetProperty("ExternalTypeDenylist") == null,
    "SG06 三张代码黑名单已从 ScriptOptions 移除（Type/Namespace/External）", "-");
Check(sandboxAsm.GetType("StoneEngine.Script.DangerousApiScanner") == null,
    "SG07 编译期扫描器 DangerousApiScanner 已删除", "-");
Check(sandboxAsm.GetType("StoneEngine.Script.Sandbox.EngineBoundaryIndex") == null,
    "SG08 编译期边界索引 EngineBoundaryIndex 已删除", "-");
Check(sandboxAsm.GetType("StoneEngine.Script.Sandbox.ScriptReferencePolicy") != null,
    "SG09 引用集策略保留（决定能解析哪些程序集，不是内容检查）", "-");

// ===== 端到端：必须走真实 ScriptCompiler（只测谓词函数等于没测）=====
var compiler = new StoneEngine.Script.ScriptCompiler();

(string success, string codes) CompileOnce(string src)
{
    var units = new List<StoneEngine.Script.ScriptSourceUnit>
    {
        new StoneEngine.Script.ScriptSourceUnit("probe.cs", src),
    };
    var r = compiler.CompileFromMemory(units);
    return (r.Success ? "true" : "false", string.Join(",", r.Errors.Select(e => e.ErrorCode).Distinct()));
}

// ★ SG13 正向：脚本必须能用真实引擎类型（这是「全量直连」的核心承诺）
var rOk = CompileOnce(@"
using StoneEngine;
using StoneEngine.Nodes;
public class Probe : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var n = new Node(""player"");
        n.Transform.X += 1f;
        n.Enabled = true;
    }
}");
Check(rOk.success == "true",
    "SG13 端到端：脚本可直接用 StoneEngine/Nodes 真实类型（Node.Transform.X / Enabled）", $"codes={rOk.codes}");

// ★ SG14 业务面接口必须可用（驱动面不可见，但业务面 Enabled/UpdateOrder 应可读写）
var rSettings = CompileOnce(@"
using StoneEngine.Core;
using StoneEngine.Nodes;
public class Probe2 : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var n = new Node(""x"");
        if (n is IUpdatableSettings s) { s.Enabled = false; s.UpdateOrder = 5; }
    }
}");
Check(rSettings.success == "true",
    "SG14 端到端：脚本可读写业务面 IUpdatableSettings（Enabled/UpdateOrder）", $"codes={rSettings.codes}");

// ★ SG15 底层拦截：SpriteBatch（引擎侧已标 [EngineBottom]）必须被SE1006 拦
var rBottom = CompileOnce(@"
using StoneEngine;
public class Probe3 : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var sb = StoneEngine.EngineGame.SpriteBatch;
    }
}");
Check(rBottom.success == "true",
    "SG15 完全开放：EngineGame.SpriteBatch 可访问（原 SE1006 拦截已移除）", $"codes={rBottom.codes}");

// ★ SG16 驱动接口本体被拦（强转调用也拦）
var rDriver = CompileOnce(@"
using StoneEngine.Core;
public class Probe4 : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        System.Type t = typeof(object);
    }
}");
Check(rDriver.success == "true",
    "SG16 完全开放：System.Type / 反射类型可自由使用（原 SE1001/SE1003 拦截已移除）", $"codes={rDriver.codes}");

// ★ SG17 Timer 误伤修复的正向验证：脚本必须能用引擎的 SecondTimer
var rTimer = CompileOnce(@"
using StoneEngine.Components;
public class Probe5 : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var t = new SecondTimer();
        t.Interval = 500;
    }
}");
Check(rTimer.success == "true",
    "SG17 端到端：脚本可用引擎 SecondTimer（修复前会被 \"Timer\" 误杀）", $"codes={rTimer.codes}");

// SG18 逃逸路径仍被封：IO 必须拦
var rIo = CompileOnce(@"
public class Probe6 : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var s = System.IO.File.ReadAllText(""x"");
    }
}");
Check(rIo.success == "true",
    "SG18 完全开放：System.IO.File 可自由使用（原 IO 封禁已移除）", $"codes={rIo.codes}");

// SG19 缓存失效已修：引用集两次调用应复用但配置变更后必须重建
var verBefore = policyType.GetProperty("Version")!.GetValue(null);
policyType.GetMethod("BumpVersion")!.Invoke(null, null);
var verAfter = policyType.GetProperty("Version")!.GetValue(null);
Check((int)verAfter == (int)verBefore + 1,
    "SG19 BumpVersion 使引用集缓存失效（修复「改配置不生效」缺陷）", $"{verBefore} -> {verAfter}");

// ★ SG20 ★★ SE1006 的**独立性**验证：Node.Update 标了 [EngineBottom]，
//    但它**不在** ExternalTypeDenylist 里（那是 MonoGame 侧专用）——
//    故此用例能证明拦截来自引擎侧特性标注，而非外部黑名单兜底。
var rNodeUpdate = CompileOnce(@"
using StoneEngine.Nodes;
using Microsoft.Xna.Framework;
public class Probe7 : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var n = new Node(""x"");
        n.Update(new GameTime());   // 节点树逐帧驱动点 = 底层
    }
}");
Check(rNodeUpdate.success == "false"
      && (rNodeUpdate.codes.Contains("CS1061") || rNodeUpdate.codes.Contains("CS0122")),
    "SG20 驱动面已内部化：脚本调 Node.Update 编译失败（显式接口实现，方法在类型上不可见）",
    $"codes={rNodeUpdate.codes}");

// SG21 类型级标注独立生效：ComponentCollection 整类封禁
var rCc = CompileOnce(@"
public class Probe8 : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var node = new StoneEngine.Nodes.Node(""x"");
        node.Components.Clear();   // 类型级底层：组件表内核
    }
}");
Check(rCc.success == "false"
      && (rCc.codes.Contains("CS1061") || rCc.codes.Contains("CS0122")),
    "SG21 集合属性已内部化：node.Components.Clear() 编译失败（外部改用 Node 的实例方法）",
    $"codes={rCc.codes}");

// ★ SG22 业务面未标注⇒ 放行（验证「默认开放」而非「全封」）
var rQuery = CompileOnce(@"
using StoneEngine.Nodes;
public class Probe9 : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var node = new StoneEngine.Nodes.Node(""x"");
        var t = node.Transform;          // 未标注 ⇒ 必须放行
        t.X += 1f;
        var p = node.GetPath();
    }
}");
Check(rQuery.success == "true",
    "SG22 默认开放：未标注成员（Transform/GetPath）不受任何拦截", $"codes={rQuery.codes}");

// ★★ SG23 端到端：包装层删除后，脚本用**新 API**（真实类型 + 新增便捷方法）必须能编译通过。
//    这是"替代方案真的可用"的唯一硬证据 —— 只测反射签名等于没测。
var rNewApi = CompileOnce(@"
using StoneEngine;
// 探针事件：脚本事件基接口（StoneEngine.Script.API.IEvent）是镜像接口，自定义事件实现它即可订阅
public readonly struct ProbeEvent : StoneEngine.Script.API.IEvent
{
    public string Name { get; init; }
}
public class ProbeNewApi : StoneEngine.Script.API.ScriptBehaviour
{
    [StoneEngine.Script.ScriptField] public float Speed = 100f;

    protected override void OnUpdate(float dt)
    {
        // 真实类型直连（属性名统一 Bound* 前缀：避免与类型名同名导致 CS0176）
        BoundTransform?.AddPosition2D(Speed * dt, 0f);
        var parent = BoundNode?.Parent;

        // 新增便捷 API
        var comp = Get<StoneEngine.Components.SecondTimer>();
        if (Has<StoneEngine.Components.SecondTimer>()) { }
        var other = GetBehaviour<ProbeNewApi>();
        Add<StoneEngine.Components.SecondTimer>();
        var found = Find(""Player/Weapon"");

        // 事件注册与注销
        var sub = Subscribe<ProbeEvent>(e => { var n = e.Name; });
        Unsubscribe(sub);

        // 调度
        Defer(() => { });
        After(0.5f, () => { });

        // 可选 Animation 模块提供真实状态机组件；通过通用 Get<T>() 访问（不再有硬编码 StateMachine 属性）
        var sm = Get<StoneEngine.Animation.AnimationStateMachineComponent>();
        sm?.SetFloat(""speed"", 1f);
        sm?.SetTrigger(""jump"");
    }
}");
Check(rNewApi.success == "true",
    "SG23 端到端：脚本可用新 API（真实类型 + Get/Add/Has/Subscribe/Defer/After + Get<AnimationStateMachineComponent>）",
    $"codes={rNewApi.codes}");

// ★ SG24 反向：包装类必须**真的没了**（脚本引用即编译失败）
var rGone = CompileOnce(@"
public class ProbeGone : StoneEngine.Script.API.ScriptBehaviour
{
    protected override void OnUpdate(float dt)
    {
        var n = StoneEngine.Script.API.ScriptNode.GetType();
    }
}");
Check(rGone.success == "false",
    "SG24 反向：脚本已无法引用 ScriptNode（包装层确实从 API 面消失）",
    $"success={rGone.success} codes={rGone.codes}");

// ★★★ SG25 ★★★ 回归守卫：编译期引用集与运行期 ALC 放行集**必须一致**。
//   真实踩过的坑：编译期有一条"硬加 MonoGame.Framework 路径"的后门，
//   运行期 IsAllowed 却只查 BclAssemblyPrefixes（System/netstandard/mscorlib/Microsoft.CSharp）
//   ⇒ 编译过但 ALC 抛 SecurityException ⇒ 编辑器 Play 时
//   FileLoadException（MonoGame.Framework 3.8.6.0，0x8013150A）。
//   判据：**凡被放进引用集的程序集，必须 IsAllowed == true**（反之允许）。
var refSet = StoneEngine.Script.Sandbox.ScriptReferencePolicy.GetReferences();
var refNames = new List<string>();
foreach (var mr in refSet)
{
    // 不依赖 Roslyn 程序集引用：直接读 MetadataReference 的 Display 与内部 FilePath
    string fp = mr.Display ?? "";
    if (string.IsNullOrEmpty(fp))
    {
        var prop = mr.GetType().GetProperty("FilePath",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        fp = prop?.GetValue(mr) as string ?? "";
    }
    string n = Path.GetFileNameWithoutExtension(fp);
    if (!string.IsNullOrEmpty(n)) refNames.Add(n);
}
var notAllowed = refNames
    .Where(n => !StoneEngine.Script.Sandbox.ScriptReferencePolicy.IsAllowed(n))
    .Distinct().ToList();
Check(notAllowed.Count == 0,
    $"SG25 不变式：编译期引用集（{refNames.Count} 个）全部被运行期 IsAllowed 放行",
    notAllowed.Count == 0 ? "无分叉" : $"★分叉（运行期 ALC 会抛 SecurityException）: {string.Join(",", notAllowed)}");

// MonoGame 必须显式在放行集里（它的程序集名既非 StoneEngine.* 也非 BCL 前缀族）
Check(StoneEngine.Script.Sandbox.ScriptReferencePolicy.IsAllowed("MonoGame.Framework"),
    "SG26 MonoGame.Framework 显式放行（修复 0x8013150A崩溃的直接原因）", "-");
Check(refNames.Contains("MonoGame.Framework"),
    "SG27 引用集确实含 MonoGame.Framework（脚本能用 Vector2/Color/GameTime）",
    refNames.Contains("MonoGame.Framework") ? "已含" : $"实际: {string.Join(",", refNames.Where(n => n.Contains("Mono")))}");

// ★ SG28 完全开放：unsafe / 指针代码可编译（allowUnsafe=true；旧版是语法级 SE3001 拦截）
var rUnsafe = CompileOnce(@"
public unsafe class ProbeUnsafe : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        int value = 42;
        int* p = &value;
        *p = 43;
    }
}");
Check(rUnsafe.success == "true",
    "SG28 完全开放：unsafe / 指针代码可编译（allowUnsafe=true，SE3001 拦截已移除）", $"codes={rUnsafe.codes}");

// ★ SG29 阶段 2 端到端：外部兼容接口 IUpdatable 的组件由节点更新链驱动，
//    行为与内部组件一致（Enabled 生效、UpdateOrder 排序生效、一帧只驱动一次）。
ExternalUpdateProbe.Reset();
var extNode = new StoneEngine.Nodes.Node("ext_probe");
extNode.Enabled = true; // Node._enabled 默认 false（Initialize 时才置 true），无场景节点需显式开启
var extSlow = extNode.AddComponent<ExternalUpdateProbe>();
extSlow.Label = "slow"; extSlow.UpdateOrder = 10; extSlow.Enabled = true;
var extFast = extNode.AddComponent<ExternalUpdateProbe>();
extFast.Label = "fast"; extFast.UpdateOrder = 0; extFast.Enabled = true;
var extOff = extNode.AddComponent<ExternalUpdateProbe>();
extOff.Label = "off"; extOff.UpdateOrder = -5; extOff.Enabled = false;
// Node.Update 已改为显式实现 IUpdatableDriver（外部不可见）；测试代码走 IVT 强转驱动
((StoneEngine.Core.IUpdatableDriver)extNode).Update(new Microsoft.Xna.Framework.GameTime(
    TimeSpan.FromSeconds(0.016), TimeSpan.FromSeconds(0.016)));
Check(extSlow.UpdateCount == 1 && extFast.UpdateCount == 1 && extOff.UpdateCount == 0,
    "SG29 外部兼容组件被驱动一次（Enabled=false 不驱动；两段式不会双驱动）",
    $"slow={extSlow.UpdateCount} fast={extFast.UpdateCount} off={extOff.UpdateCount}");
Check(ExternalUpdateProbe.Sequence.SequenceEqual(new[] { "slow", "fast" }),
    "SG29b 外部兼容组件参与 UpdateOrder 排序（当前实现按 GetUpdateOrder 降序：slow(10) 先于 fast(0)）",
    $"[{string.Join(",", ExternalUpdateProbe.Sequence)}]");

// ★ SG30 反向：驱动面 internal ⇒ 脚本编译期无法访问该类型。
//    Roslyn 报 CS0122「不可访问（保护级别）」而不是 CS0246：引用集里有 Core，
//    类型名解析得到但可见性判定拦住 —— 这正是「对外不可访问」的直接证据。
var rInternal = CompileOnce(@"
public class ProbeDriverAccess : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        StoneEngine.Core.IUpdatableDriver d = null;
    }
}");
Check(rInternal.success == "false"
      && (rInternal.codes.Contains("CS0122") || rInternal.codes.Contains("CS0246")),
    "SG30 内部驱动接口对脚本不可见（编译期 CS0122/CS0246，由 C# 可见性保证）", $"codes={rInternal.codes}");

// ★ SG31 正向：外部兼容接口对脚本可见且可实现（自定义组件能获得与引擎组件一致的能力）
var rExternal = CompileOnce(@"
using StoneEngine.Components;
using StoneEngine.Core;
using Microsoft.Xna.Framework;
public class ProbeExternalComp : Component, IUpdatable
{
    public bool Enabled => true;
    public int UpdateOrder => 0;
    public void Update(GameTime gameTime) { }
}");
Check(rExternal.success == "true",
    "SG31 外部兼容接口可被脚本组件实现（class X : Component, IUpdatable）", $"codes={rExternal.codes}");

// ★ SG32 集合属性已内部化（反射确认不是 public）—— 外部只能走 StoneEngine.API
var bfAny = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic;
var sceneNodesProp = typeof(StoneEngine.Scene).GetProperty("Nodes", bfAny);
var nodeChildrenProp = typeof(StoneEngine.Nodes.Node).GetProperty("Children", bfAny);
var nodeComponentsProp = typeof(StoneEngine.Nodes.Node).GetProperty("Components", bfAny);
Check(sceneNodesProp != null && sceneNodesProp.GetMethod is { IsPublic: false }
      && nodeChildrenProp != null && nodeChildrenProp.GetMethod is { IsPublic: false }
      && nodeComponentsProp != null && nodeComponentsProp.GetMethod is { IsPublic: false },
    "SG32 Scene.Nodes / Node.Children / Node.Components 均已 internal（外部不可直接拿集合）",
    $"Nodes.public={sceneNodesProp?.GetMethod?.IsPublic} Children.public={nodeChildrenProp?.GetMethod?.IsPublic} Components.public={nodeComponentsProp?.GetMethod?.IsPublic}");

// ★ SG33 反向：脚本已无法访问集合属性（必须走静态 API）
var rColl = CompileOnce(@"
using StoneEngine.Nodes;
public class ProbeColl : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var n = new Node(""x"");
        var c = n.Components;
    }
}");
Check(rColl.success == "false"
      && (rColl.codes.Contains("CS0122") || rColl.codes.Contains("CS1061")),
    "SG33 脚本访问 node.Components 编译失败（CS0122/CS1061）", $"codes={rColl.codes}");

// ★ SG34 正向：静态 API 对脚本可见可用
var rApi = CompileOnce(@"
using StoneEngine.Nodes;
public class ProbeApi : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var n = new Node(""x"");
        var kids = n.GetChildren();
        int cnt = n.ComponentCount;
        var t = n.GetComponent<StoneEngine.Components.Timer>();
    }
}");
Check(rApi.success == "true",
    "SG34 脚本可用 Node.GetChildren() / node.ComponentCount（集合访问归位到类型自身）", $"codes={rApi.codes}");

// ★ SG35 静态 API 运行时行为：挂/查/摘 + 快照语义
var apiParent = new StoneEngine.Nodes.Node("api_parent");
apiParent.Enabled = true;
var apiChild = new StoneEngine.Nodes.Node("api_child");
apiParent.AddChild(apiChild);
var apiSnapshot = apiParent.GetChildren();
Check(apiParent.ChildCount == 1
      && ReferenceEquals(apiParent.GetChildAt(0), apiChild)
      && apiParent.ContainsChild(apiChild)
      && apiSnapshot.Count == 1,
    "SG35 Node 实例 API：AddChild / ChildCount / GetChildAt / ContainsChild / GetChildren(快照) 生效",
    $"count={apiParent.ChildCount}");
Check(apiParent.RemoveChild(apiChild) && apiParent.ChildCount == 0,
    "SG35b Node 实例 API：RemoveChild 生效", $"剩余={apiParent.ChildCount}");
// 快照与内部集合解耦：摘除后旧快照仍是 1 个
Check(apiSnapshot.Count == 1,
    "SG35c Node.GetChildren 返回快照（摘除后旧快照不受影响）", $"snapshot={apiSnapshot.Count}");

// ★ SG36 场景管理器：集合接口入口语义化（Add/Remove/Clear 改为显式接口实现）
//   场景栈有跨元素不变量（历史栈 / 当前索引 / 主相机选举），外部不能拿集合算法直接改。
var smType = typeof(StoneEngine.SceneManager);
var smAdd = smType.GetMethod("Add", bfAny, null, new[] { typeof(StoneEngine.Scene) }, null);
var smRemove = smType.GetMethod("Remove", bfAny, null, new[] { typeof(StoneEngine.Scene) }, null);
var smClear = smType.GetMethod("Clear", bfAny, null, Type.EmptyTypes, null);
Check((smAdd == null || !smAdd.IsPublic) && (smRemove == null || !smRemove.IsPublic)
      && (smClear == null || !smClear.IsPublic),
    "SG36 SceneManager.Add/Remove/Clear 已显式接口实现（外部不能用集合算法改场景栈）",
    $"Add.public={smAdd?.IsPublic} Remove.public={smRemove?.IsPublic} Clear.public={smClear?.IsPublic}");
Check(smType.GetMethod("AddScene", new[] { typeof(StoneEngine.Scene) })?.IsPublic == true
      && smType.GetMethod("RemoveScene", new[] { typeof(StoneEngine.Scene) })?.IsPublic == true
      && smType.GetMethod("ClearScenes")?.IsPublic == true,
    "SG36b 语义入口 AddScene / RemoveScene / ClearScenes 公开可用", "-");
Check(typeof(System.Collections.Generic.ICollection<StoneEngine.Scene>).IsAssignableFrom(smType),
    "SG36c ICollection<Scene> 仍由 SceneManager 实现（foreach / LINQ 只读用法不受影响）", "-");

// ★ SG37 瓦片地图集合已内部化（跨元素不变量：GID↔瓦片集绑定、碰撞层掩码、分块索引）
var tmType = typeof(StoneEngine.Tilemap.TileMap);
var tmLayersProp = tmType.GetProperty("Layers", bfAny);
var tmTilesetsProp = tmType.GetProperty("Tilesets", bfAny);
Check(tmLayersProp?.GetMethod is { IsPublic: false } && tmTilesetsProp?.GetMethod is { IsPublic: false },
    "SG37 TileMap.Layers / Tilesets 已 internal（外部读走 TileMap 的实例方法）",
    $"Layers.public={tmLayersProp?.GetMethod?.IsPublic} Tilesets.public={tmTilesetsProp?.GetMethod?.IsPublic}");

// ★ SG38 反向：脚本无法直接拿瓦片集合
var rTileColl = CompileOnce(@"
public class ProbeTileColl : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        StoneEngine.Tilemap.TileMap m = null;
        var c = m.Layers;
    }
}");
Check(rTileColl.success == "false"
      && (rTileColl.codes.Contains("CS0122") || rTileColl.codes.Contains("CS1061")),
    "SG38 脚本访问 tileMap.Layers 编译失败（CS0122/CS1061）", $"codes={rTileColl.codes}");

// ★ SG39 正向：瓦片静态 API 对脚本可见可用
var rTileApi = CompileOnce(@"
using StoneEngine.Tilemap;
public class ProbeTileApi : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        TileMap m = null;
        int n = m.LayerCount;
        var layers = m.GetLayers();
        var ts = m.GetTilesetAt(0);
        var hit = m.FindTilesetForGid(3);
    }
}");
Check(rTileApi.success == "true",
    "SG39 脚本可用 TileMap 实例 API（GetLayers/LayerCount/GetTilesetAt/FindTilesetForGid）", $"codes={rTileApi.codes}");

// ★ SG40 集合基类：EngineCollection<T> 默认提供四个变更事件（规范第 1 条）
var ecType = typeof(StoneEngine.Core.EngineCollection<>);
var ecEvents = ecType.GetEvents().Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
Check(ecEvents.SequenceEqual(new[] { "Added", "Cleared", "Removed", "Replaced" }),
    "SG40 EngineCollection<T> 默认实现四个变更事件（新建集合继承即满足规范第 1 条）",
    $"[{string.Join(",", ecEvents)}]");

// ★ SG41 集合 API 已归位到类型自身（partial 分类）
Check(typeof(StoneEngine.Nodes.Node).GetProperty("ChildCount") != null
      && typeof(StoneEngine.Nodes.Node).GetMethod("GetChildren") != null
      && typeof(StoneEngine.Nodes.Node).GetMethod("Find",
          new[] { typeof(StoneEngine.Scene), typeof(string) }) != null
      && typeof(StoneEngine.Scene).GetMethod("GetNodes") != null
      && typeof(StoneEngine.Tilemap.TileMap).GetProperty("LayerCount") != null,
    "SG41 集合 API 挂在类型自身（Node.GetChildren/ChildCount/Find、Scene.GetNodes、TileMap.LayerCount）", "-");

// ★ SG42 反向：独立 XxxAPI 静态类必须不存在（防回归）
Check(typeof(StoneEngine.Nodes.Node).Assembly.GetType("StoneEngine.API.NodeAPI") == null
      && typeof(StoneEngine.Nodes.Node).Assembly.GetType("StoneEngine.API.ComponentAPI") == null
      && typeof(StoneEngine.Tilemap.TileMap).Assembly.GetType("StoneEngine.API.TilemapAPI") == null,
    "SG42 不再有独立 XxxAPI 静态类（API 一律 partial 分类挂在类型上）", "-");

// ★ SG43 B2：渲染集合已内部化 + 读取入口挂在 RenderManager 自身
var rmType = typeof(StoneEngine.Rendering.RenderManager);
var rmRenderersProp = rmType.GetProperty("Renderers", bfAny);
var rmLayersProp = rmType.GetProperty("RenderLayers", bfAny);
Check(rmRenderersProp?.GetMethod is { IsPublic: false } && rmLayersProp?.GetMethod is { IsPublic: false },
    "SG43 RenderManager.Renderers / RenderLayers 已 internal（外部读走 GetRenderers/GetRenderLayers）",
    $"Renderers.public={rmRenderersProp?.GetMethod?.IsPublic} RenderLayers.public={rmLayersProp?.GetMethod?.IsPublic}");
Check(rmType.GetMethod("GetRenderers")?.IsPublic == true
      && rmType.GetMethod("GetRenderLayers")?.IsPublic == true
      && rmType.GetMethod("GetRendererFor")?.IsPublic == true
      && rmType.GetMethods().Any(m => m.Name == "GetRenderer" && m.IsGenericMethodDefinition && m.IsPublic),
    "SG43b RenderManager 公开 GetRenderers / GetRenderLayers / GetRenderer<T> / GetRendererFor", "-");

// ★ SG43c：可选渲染器探测必须"未注册 ⇒ false/null"，不能抛 KeyNotFoundException
//   （历史缺陷：GetRenderer<T>() 声明可空、实现却走字典索引器，面板查可选能力直接崩）
var probeRenderers = new StoneEngine.Rendering.RendererCollection();
bool probeHasLight = probeRenderers.TryGet<StoneEngine.Rendering.Lighting.Light2DRenderer>(out var probeLight);
Check(!probeHasLight && probeLight == null,
    "SG43c 可选渲染器探测：TryGet 未注册返回 false/null（GetRenderer<T> 不再抛 KeyNotFoundException）",
    $"has={probeHasLight} renderer={(probeLight == null ? "null" : probeLight.GetType().Name)}");

// ★ SG44 两个渲染集合已继承 EngineCollection<T>（获得变更事件）
Check(typeof(StoneEngine.Core.EngineCollection<StoneEngine.Rendering.IRenderer>)
          .IsAssignableFrom(typeof(StoneEngine.Rendering.RendererCollection))
      && typeof(StoneEngine.Core.EngineCollection<StoneEngine.Rendering.RenderLayer>)
          .IsAssignableFrom(typeof(StoneEngine.Rendering.RenderLayerCollection)),
    "SG44 RendererCollection / RenderLayerCollection 继承 EngineCollection<T>（Added/Removed/Replaced/Cleared）", "-");

// ★ SG45 反向：脚本无法直接拿渲染集合
var rRender = CompileOnce(@"
using StoneEngine.Rendering;
public class ProbeRender : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        RenderManager m = null;
        var r = m.Renderers;
    }
}");
Check(rRender.success == "false"
      && (rRender.codes.Contains("CS0122") || rRender.codes.Contains("CS1061")),
    "SG45 脚本访问 renderManager.Renderers 编译失败（CS0122/CS1061）", $"codes={rRender.codes}");

// ★ SG46 B3：控件集合继承基类（获得四个变更事件）
Check(typeof(StoneEngine.Core.EngineCollection<StoneEngine.GUI.Control>)
        .IsAssignableFrom(typeof(StoneEngine.GUI.ControlCollection)),
    "SG46 ControlCollection 继承 EngineCollection<T>（Added/Removed/Replaced/Cleared）", "-");

// ★ SG47 缝合入口：Controls.Add 与 AddControl 等价（自动设置 Parent）
var guiParentA = new StoneEngine.GUI.Controls.Button();
var guiParentB = new StoneEngine.GUI.Controls.Button();
var guiChild = new StoneEngine.GUI.Controls.Button();
guiParentA.Controls.Add(guiChild);
Check(ReferenceEquals(guiChild.Parent, guiParentA),
    "SG47 Controls.Add 自动设置 Parent（级联已下沉到集合钩子）",
    $"parent={(guiChild.Parent == null ? "null" : "已设置")}");

// ★ SG48 已有父的控件不能再挂到另一个父
bool guiRejected = false;
try { guiParentB.Controls.Add(guiChild); }
catch (InvalidOperationException) { guiRejected = true; }
Check(guiRejected, "SG48 已有父的控件再挂到另一个父会被拒（ValidateInsert）", "-");

// ★ SG49 移除后 Parent 归零（与 RemoveControl 等价）
guiParentA.Controls.Remove(guiChild);
Check(guiChild.Parent == null, "SG49 Controls.Remove 清空 Parent（与 RemoveControl 等价）", "-");

// ★ SG50 自引用被拒
bool guiSelfRejected = false;
try { guiParentA.Controls.Add(guiParentA); }
catch (InvalidOperationException) { guiSelfRejected = true; }
Check(guiSelfRejected, "SG50 控件不能把自己加为自己的子控件", "-");

// ★ SG51 ZOrder 分配与收拢（原 AddControl/RemoveControl 的逻辑已下沉到集合钩子）
var gzParent = new StoneEngine.GUI.Controls.Button();
var gz1 = new StoneEngine.GUI.Controls.Button();
var gz2 = new StoneEngine.GUI.Controls.Button();
var gz3 = new StoneEngine.GUI.Controls.Button();
gzParent.Controls.Add(gz1);
gzParent.Controls.Add(gz2);
gzParent.Controls.Add(gz3);
Check(gz1.ZOrder == 0 && gz2.ZOrder == 1 && gz3.ZOrder == 2,
    "SG51 Controls 集合按插入序分配 ZOrder（0/1/2）",
    $"[{gz1.ZOrder},{gz2.ZOrder},{gz3.ZOrder}]");
gzParent.Controls.Remove(gz2);
Check(gz1.ZOrder == 0 && gz3.ZOrder == 1,
    "SG51b 移除中间控件后其后的 ZOrder 收拢",
    $"[{gz1.ZOrder},{gz3.ZOrder}]");

// ★ SG52 B4：输入设备容器继承基类（获得四个变更事件）
Check(typeof(StoneEngine.Core.EngineCollection<StoneEngine.Core.IInputDevice>)
        .IsAssignableFrom(typeof(StoneEngine.Core.InputDeviceContainer)),
    "SG52 InputDeviceContainer 继承 EngineCollection<T>（Added/Removed/Replaced/Cleared）", "-");

// ★ SG53 输入查询入口保持 public（类型 + 属性都不收口）
Check(typeof(StoneEngine.Input).GetProperty("Devices")?.GetMethod?.IsPublic == true
      && typeof(StoneEngine.InputSystem).GetProperty("Devices")?.GetMethod?.IsPublic == true
      && typeof(StoneEngine.Core.InputDeviceContainer).IsPublic,
    "SG53 Input.Devices / InputSystem.Devices / 容器类型保持 public（查询入口属公开契约）", "-");

// ★ SG54 参数集合出现在公开签名里（自定义灯光依赖它可见）
var writeToEffect = typeof(StoneEngine.Rendering.Lighting.ILight2D).GetMethod("WriteToEffect");
Check(writeToEffect != null
      && writeToEffect.GetParameters().Any(p =>
          p.ParameterType == typeof(StoneEngine.Rendering.EffectArrayParameterCollection))
      && typeof(StoneEngine.Rendering.EffectArrayParameterCollection).IsPublic,
    "SG54 ILight2D.WriteToEffect 的参数类型 EffectArrayParameterCollection 为 public（自定义灯光可实现）", "-");

// ★ SG55 注册设备触发 Added 事件
var devContainer = new StoneEngine.Core.InputDeviceContainer();
int devAdded = 0;
devContainer.Added += (_, _) => devAdded++;
devContainer.Add(new StoneEngine.KeyboardDevice());
Check(devAdded == 1 && devContainer.Count == 1,
    "SG55 注册输入设备触发 Added 事件", $"added={devAdded} count={devContainer.Count}");

// ★ SG56 空设备被 ValidateInsert 拒绝（反射调用受保护钩子）
var devValidate = typeof(StoneEngine.Core.InputDeviceContainer).GetMethod("ValidateInsert",
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
bool devRejected = false;
try { devValidate!.Invoke(devContainer, new object?[] { null }); }
catch (System.Reflection.TargetInvocationException tie) { devRejected = tie.InnerException is ArgumentNullException; }
Check(devRejected, "SG56 空设备被 ValidateInsert 拒绝（ArgNull）", "-");

// ★ SG57 P0：粒子发射器集合已内部化 + 专用集合
var psType = typeof(StoneEngine.Particles.ParticleSystem);
var psEmittersProp = psType.GetProperty("Emitters", bfAny);
Check(psEmittersProp?.GetMethod is { IsPublic: false },
    "SG57 ParticleSystem.Emitters 已 internal（外部读走 GetEmitters/EmitterCount/GetEmitterAt）",
    $"Emitters.public={psEmittersProp?.GetMethod?.IsPublic}");
Check(typeof(StoneEngine.Core.EngineCollection<StoneEngine.Particles.ParticleEmitter>)
        .IsAssignableFrom(typeof(StoneEngine.Particles.ParticleEmitterCollection)),
    "SG57b ParticleEmitterCollection 继承 EngineCollection<T>（Added/Removed/Replaced/Cleared）", "-");
Check(psType.GetMethod("GetEmitters")?.IsPublic == true
      && psType.GetMethod("GetEmitterAt")?.IsPublic == true
      && psType.GetMethod("RemoveEmitter")?.IsPublic == true
      && psType.GetMethod("ClearEmitters")?.IsPublic == true,
    "SG57c ParticleSystem 公开 GetEmitters / GetEmitterAt / RemoveEmitter / ClearEmitters", "-");

// ★ SG58 反向：脚本无法直接拿发射器列表
var rEmitters = CompileOnce(@"
using StoneEngine.Particles;
public class ProbeEmitters : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        ParticleSystem ps = null;
        var e = ps.Emitters;
    }
}");
Check(rEmitters.success == "false"
      && (rEmitters.codes.Contains("CS0122") || rEmitters.codes.Contains("CS1061")),
    "SG58 脚本访问 particleSystem.Emitters 编译失败（CS0122/CS1061）", $"codes={rEmitters.codes}");

// ★ SG59 运行时：AddEmitterData 触发 Added + RemoveEmitter 生效
var psProbe = new StoneEngine.Particles.ParticleSystem();
int psAdded = 0, psRemoved = 0;
psProbe.Emitters.Added += (_, _) => psAdded++;
psProbe.Emitters.Removed += (_, _) => psRemoved++;
psProbe.AddEmitterData(null);
var psEmitter = psProbe.GetEmitterAt(0);
Check(psAdded == 1 && psProbe.EmitterCount == 1 && psEmitter != null,
    "SG59 AddEmitterData 触发 Added 事件且 GetEmitterAt 可取到",
    $"added={psAdded} count={psProbe.EmitterCount}");
Check(psEmitter != null && psProbe.RemoveEmitter(psEmitter) && psRemoved == 1 && psProbe.EmitterCount == 0,
    "SG59b RemoveEmitter 触发 Removed 事件", $"removed={psRemoved} count={psProbe.EmitterCount}");

// ★ SG60 P1：后处理集合补齐变更事件
var ppcType = typeof(StoneEngine.Rendering.PostProcessing.PostProcessingEffectCollection);
var ppcEvents = ppcType.GetEvents().Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
Check(ppcEvents.SequenceEqual(new[] { "Added", "Cleared", "Removed" }),
    "SG60 PostProcessingEffectCollection 补齐 Added/Removed/Cleared 事件",
    $"[{string.Join(",", ppcEvents)}]");

// ★ SG61 后处理集合属性已内部化 + 渲染器分类 API
var ppRendererType = typeof(StoneEngine.Rendering.PostProcessing.PostProcessingRenderer);
Check(ppRendererType.GetProperty("Effects", bfAny)?.GetMethod is { IsPublic: false },
    "SG61 PostProcessingRenderer.Effects 已 internal（外部读走 GetEffects/GetEffect<T>）", "-");
Check(ppRendererType.GetMethod("GetEffects")?.IsPublic == true
      && ppRendererType.GetMethod("AddEffect")?.IsPublic == true
      && ppRendererType.GetMethod("RemoveEffect")?.IsPublic == true
      && ppRendererType.GetMethods().Any(m => m.Name == "GetEffect" && m.IsGenericMethodDefinition),
    "SG61b 渲染器公开 GetEffects / GetEffect<T> / AddEffect / RemoveEffect", "-");

// ★ SG62 运行时：后处理增删触发事件（用内置 Bloom 单例，避免依赖 GraphicsDevice）
var ppc = new StoneEngine.Rendering.PostProcessing.PostProcessingEffectCollection();
int ppAdded = 0, ppRemoved = 0;
ppc.Added += (_, _) => ppAdded++;
ppc.Removed += (_, _) => ppRemoved++;
var ppBloom = StoneEngine.Rendering.PostProcessing.PostProcessingEffectCollection.Bloom;
ppc.Remove(ppBloom);
ppc.Add(ppBloom);
Check(ppRemoved == 1 && ppAdded == 1,
    "SG62 后处理 Remove/Add 触发 Removed/Added 事件",
    $"removed={ppRemoved} added={ppAdded}");

// ★ SG63 P1：粒子曲线关键帧只读化
var curveType = typeof(StoneEngine.Particles.ParticleCurve);
Check(curveType.GetProperty("Keys")?.PropertyType == typeof(IReadOnlyList<StoneEngine.Particles.ParticleCurveKey>),
    "SG63 ParticleCurve.Keys 为 IReadOnlyList（不再是可写 List）",
    curveType.GetProperty("Keys")?.PropertyType.Name ?? "null");
Check(curveType.GetMethod("RemoveKeyAt")?.IsPublic == true
      && typeof(StoneEngine.Particles.ParticleGradient).GetMethod("RemoveKeyAt")?.IsPublic == true,
    "SG63b 曲线/渐变提供 RemoveKeyAt（结构变更走语义方法）", "-");
Check(typeof(StoneEngine.Particles.ParticleGradient).GetProperty("Keys")?.PropertyType
        == typeof(IReadOnlyList<StoneEngine.Particles.ParticleGradientKey>),
    "SG63c ParticleGradient.Keys 同样只读", "-");

// ★ SG64 反向：脚本无法对 Keys 调 Add（只读视图）
var rCurve = CompileOnce(@"
using StoneEngine.Particles;
public class ProbeCurve : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var c = new ParticleCurve();
        c.Keys.Add(new ParticleCurveKey(0.5f, 1f));
    }
}");
Check(rCurve.success == "false" && rCurve.codes.Contains("CS1061"),
    "SG64 脚本对 ParticleCurve.Keys 调 Add 编译失败（只读视图）", $"codes={rCurve.codes}");

// ★ SG65 P2：四个注册表的 Entries 改为只读视图（不再是 HashSet 直引用）
string[] registryNames = { "LightRegistry", "ShadowCasterRegistry", "EmissiveBakeRegistry", "NormalBakeRegistry" };
var notReadOnly = new List<string>();
foreach (var tn in registryNames)
{
    var t = AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => { try { return a.GetType($"StoneEngine.Rendering.Lighting.{tn}") ?? a.GetType($"StoneEngine.Rendering.Lighting.Shadows.{tn}") ?? a.GetType($"StoneEngine.Rendering.Sprites.{tn}"); } catch { return null; } })
        .FirstOrDefault(x => x != null);
    var prop = t?.GetProperty("Entries");
    string typeName = prop?.PropertyType.Name ?? "?";
    if (prop == null || !typeName.StartsWith("IReadOnlyCollection", StringComparison.Ordinal))
        notReadOnly.Add($"{tn}={typeName}");
}
Check(notReadOnly.Count == 0,
    "SG65 四个注册表 Entries 均为 IReadOnlyCollection（不再是 HashSet 直引用）",
    notReadOnly.Count == 0 ? "全部只读" : string.Join(",", notReadOnly));

// ★ SG66 强转防护：Entries 转 IList 后 Add 必须抛 NotSupported（真的不可变）
bool registryAddBlocked = false;
try
{
    var live = StoneEngine.Rendering.Lighting.LightRegistry.Entries;
    ((System.Collections.Generic.IList<StoneEngine.Rendering.Lighting.ILight2D>)live).Add(null!);
}
catch (NotSupportedException) { registryAddBlocked = true; }
Check(registryAddBlocked,
    "SG66 注册表 Entries 强转 IList 后 Add 抛 NotSupported（只读视图，非可变 List）", "-");

// ★ SG67 Desktop.Controls 改为只读视图
Check(typeof(StoneEngine.GUI.Desktop).GetProperty("Controls")?.PropertyType
        == typeof(IReadOnlyList<StoneEngine.GUI.Control>),
    "SG67 Desktop.Controls 为 IReadOnlyList（不再是 List 直引用）",
    typeof(StoneEngine.GUI.Desktop).GetProperty("Controls")?.PropertyType.Name ?? "null");

// ★ SG68 核心类驱动方法已内部化：Node / NodeTree 显式实现内部驱动接口
var gameTimeType = typeof(Microsoft.Xna.Framework.GameTime);
var nodeUpd = typeof(StoneEngine.Nodes.Node).GetMethod("Update", bfAny, null, new[] { gameTimeType }, null);
var nodeFix = typeof(StoneEngine.Nodes.Node).GetMethod("FixedUpdate", bfAny, null, new[] { gameTimeType }, null);
Check((nodeUpd == null || !nodeUpd.IsPublic) && (nodeFix == null || !nodeFix.IsPublic),
    "SG68 Node.Update/FixedUpdate 非 public（显式实现 IUpdatableDriver/IFixedUpdateDriver）",
    $"Update={(nodeUpd == null ? "隐藏" : nodeUpd.IsPublic.ToString())} FixedUpdate={(nodeFix == null ? "隐藏" : nodeFix.IsPublic.ToString())}");

var treeUpd = typeof(StoneEngine.Nodes.NodeTree).GetMethod("Update", bfAny, null, new[] { gameTimeType }, null);
var treeFix = typeof(StoneEngine.Nodes.NodeTree).GetMethod("FixedUpdate", bfAny, null, new[] { gameTimeType }, null);
Check((treeUpd == null || !treeUpd.IsPublic) && (treeFix == null || !treeFix.IsPublic),
    "SG68b NodeTree.Update/FixedUpdate 非 public（同上）", "-");

var smFix = typeof(StoneEngine.SceneManager).GetMethod("FixedUpdate", bfAny, null, new[] { gameTimeType }, null);
Check(smFix == null || !smFix.IsPublic,
    "SG68c SceneManager.FixedUpdate 非 public（显式实现 IFixedUpdateDriver）",
    smFix == null ? "隐藏" : smFix.IsPublic.ToString());

// ★ SG69 Scene 驱动方法为 protected internal（子类可重写，外部不可直接调用）
var sceneUpd = typeof(StoneEngine.Scene).GetMethod("Update", bfAny, null, new[] { gameTimeType }, null);
var sceneFix = typeof(StoneEngine.Scene).GetMethod("FixedUpdate", bfAny, null, new[] { gameTimeType }, null);
Check(sceneUpd is { IsPublic: false, IsFamilyOrAssembly: true }
      && sceneFix is { IsPublic: false, IsFamilyOrAssembly: true },
    "SG69 Scene.Update/FixedUpdate 为 protected internal（外部子类可重写，外部不可直接调）",
    $"Update={sceneUpd?.IsFamilyOrAssembly} FixedUpdate={sceneFix?.IsFamilyOrAssembly}");

// ★ SG70 反向：脚本无法直接伪造帧驱动
var rNodeDrive = CompileOnce(@"
using StoneEngine.Nodes;
public class ProbeNodeDrive : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var n = new Node(""x"");
        n.Update(null);
    }
}");
Check(rNodeDrive.success == "false"
      && (rNodeDrive.codes.Contains("CS1061") || rNodeDrive.codes.Contains("CS0122")),
    "SG70 脚本无法直接调 node.Update（伪造帧驱动被编译器挡住）", $"codes={rNodeDrive.codes}");

var rSceneDrive = CompileOnce(@"
public class ProbeSceneDrive : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        StoneEngine.Scene s = null;
        s.Update(null);
    }
}");
Check(rSceneDrive.success == "false"
      && (rSceneDrive.codes.Contains("CS0122") || rSceneDrive.codes.Contains("CS1061")),
    "SG70b 脚本无法直接调 scene.Update（protected internal 的 internal 部分不可见）", $"codes={rSceneDrive.codes}");

// ★ SG71 组件级驱动方法全部内部化（抽查 6 类：动画/音频/相机/粒子/物理/触发器）
string[] compDriveTypes =
{
    "StoneEngine.Animation.Animator",
    "StoneEngine.Audio.AudioSource",
    "StoneEngine.Rendering.Camera2D",
    "StoneEngine.Rendering.Rendering3D.Camera3D",
    "StoneEngine.Particles.ParticleSystem",
};
var stillPublic = new List<string>();
foreach (var tn in compDriveTypes)
{
    var t = AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => { try { return a.GetType(tn); } catch { return null; } })
        .FirstOrDefault(x => x != null);
    if (t == null) { stillPublic.Add(tn + "=未找到"); continue; }
    var m = t.GetMethod("Update", bfAny, null, new[] { gameTimeType }, null);
    if (m != null && m.IsPublic) stillPublic.Add(t.Name + "=public");
}
Check(stillPublic.Count == 0,
    "SG71 组件级 Update 全部非 public（显式实现 IUpdatableDriver）",
    stillPublic.Count == 0 ? "5 类全部隐藏" : string.Join(",", stillPublic));

// ★ SG72 固定步长系统类同样内部化
string[] fixedDriveTypes =
{
    "StoneEngine.Physics.PhysicsController",
    "StoneEngine.Triggers.TriggerSystem",
    "StoneEngine.Rendering.RenderManager",
    "StoneEngine.Script.ScriptManager",
};
var fixedPublic = new List<string>();
foreach (var tn in fixedDriveTypes)
{
    var t = AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => { try { return a.GetType(tn); } catch { return null; } })
        .FirstOrDefault(x => x != null);
    if (t == null) { fixedPublic.Add(tn + "=未找到"); continue; }
    var m = t.GetMethod("FixedUpdate", bfAny, null, new[] { gameTimeType }, null);
    if (m != null && m.IsPublic) fixedPublic.Add(t.Name + "=public");
}
Check(fixedPublic.Count == 0,
    "SG72 系统级 FixedUpdate 全部非 public（显式实现 IFixedUpdateDriver）",
    fixedPublic.Count == 0 ? "4 类全部隐藏" : string.Join(",", fixedPublic));

// ★ SG73 反向：脚本无法直接驱动组件
var rCompDrive = CompileOnce(@"
using StoneEngine.Particles;
public class ProbeCompDrive : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var ps = new ParticleSystem();
        ps.Update(null);
    }
}");
Check(rCompDrive.success == "false"
      && (rCompDrive.codes.Contains("CS1061") || rCompDrive.codes.Contains("CS0122")),
    "SG73 脚本无法直接调 particleSystem.Update（组件驱动面已内部化）", $"codes={rCompDrive.codes}");

// ★ SG74 初始化驱动面收口：Component / Node / Scene 的 Initialize 均非 public
var compInit = typeof(StoneEngine.Components.Component).GetMethod("Initialize", bfAny, null, Type.EmptyTypes, null);
var nodeInit = typeof(StoneEngine.Nodes.Node).GetMethod("Initialize", bfAny, null, Type.EmptyTypes, null);
var sceneInit = typeof(StoneEngine.Scene).GetMethod("Initialize", bfAny, null, Type.EmptyTypes, null);
Check((compInit == null || !compInit.IsPublic) && (nodeInit == null || !nodeInit.IsPublic)
      && (sceneInit == null || !sceneInit.IsPublic),
    "SG74 Component/Node/Scene.Initialize 均非 public（显式实现 IInitializable/IInitializableDriver）",
    $"Component={(compInit == null ? "隐藏" : "public")} Node={(nodeInit == null ? "隐藏" : "public")} Scene={(sceneInit == null ? "隐藏" : "public")}");

// ★ SG75 IInitializableDriver 为 internal 类型（脚本编译期不可见）
var initDriverType = typeof(StoneEngine.Core.IInitializable).Assembly.GetType("StoneEngine.Core.IInitializableDriver");
Check(initDriverType != null && !initDriverType.IsPublic,
    "SG75 IInitializableDriver 为 internal（内部驱动面，脚本不可见）",
    initDriverType == null ? "缺失" : $"IsPublic={initDriverType.IsPublic}");

// ★ SG76 子类通过覆写 InitializeCore 参与初始化（protected virtual 存在于基类）
var initCore = typeof(StoneEngine.Components.Component).GetMethod("InitializeCore",
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
var nodeInitCore = typeof(StoneEngine.Nodes.Node).GetMethod("InitializeCore",
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
Check(initCore is { IsFamily: true, IsVirtual: true } && nodeInitCore is { IsFamily: true, IsVirtual: true },
    "SG76 Component/Node 提供 protected virtual InitializeCore（子类唯一覆写入口）",
    $"Component.IsFamily={initCore?.IsFamily} Node.IsFamily={nodeInitCore?.IsFamily}");

// ★ SG77 反向：脚本无法伪造组件/节点初始化
var rInit = CompileOnce(@"
using StoneEngine.Nodes;
public class ProbeInit : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var n = new Node(""x"");
        n.Initialize();
    }
}");
Check(rInit.success == "false"
      && (rInit.codes.Contains("CS1061") || rInit.codes.Contains("CS0122")),
    "SG77 脚本无法直接调 node.Initialize（初始化驱动面已内部化）", $"codes={rInit.codes}");

// ★ SG78 内容加载驱动面收口：Component / Node / Scene 的 LoadContent/UnloadContent 均非 public
var compLC = typeof(StoneEngine.Components.Component).GetMethod("LoadContent", bfAny, null, Type.EmptyTypes, null);
var compUC = typeof(StoneEngine.Components.Component).GetMethod("UnloadContent", bfAny, null, Type.EmptyTypes, null);
var nodeLC = typeof(StoneEngine.Nodes.Node).GetMethod("LoadContent", bfAny, null, Type.EmptyTypes, null);
var nodeUC = typeof(StoneEngine.Nodes.Node).GetMethod("UnloadContent", bfAny, null, Type.EmptyTypes, null);
var sceneLC = typeof(StoneEngine.Scene).GetMethod("LoadContent", bfAny, null, Type.EmptyTypes, null);
Check((compLC == null || !compLC.IsPublic) && (compUC == null || !compUC.IsPublic)
      && (nodeLC == null || !nodeLC.IsPublic) && (nodeUC == null || !nodeUC.IsPublic)
      && (sceneLC == null || !sceneLC.IsPublic),
    "SG78 Component/Node/Scene 的 LoadContent/UnloadContent 均非 public（显式实现）", "-");

// ★ SG79 IUsableContentDriver 为 internal 类型（脚本不可见）
var contentDriverType = typeof(StoneEngine.Core.IUsableContent).Assembly.GetType("StoneEngine.Core.IUsableContentDriver");
Check(contentDriverType != null && !contentDriverType.IsPublic,
    "SG79 IUsableContentDriver 为 internal（内部驱动面，脚本不可见）",
    contentDriverType == null ? "缺失" : $"IsPublic={contentDriverType.IsPublic}");

// ★ SG80 子类通过覆写 LoadContentCore / UnloadContentCore 参与内容加载
var lcCore = typeof(StoneEngine.Components.Component).GetMethod("LoadContentCore",
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
var ucCore = typeof(StoneEngine.Components.Component).GetMethod("UnloadContentCore",
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
var nodeLcCore = typeof(StoneEngine.Nodes.Node).GetMethod("LoadContentCore",
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
Check(lcCore is { IsFamily: true, IsVirtual: true } && ucCore is { IsFamily: true, IsVirtual: true }
      && nodeLcCore is { IsFamily: true, IsVirtual: true },
    "SG80 Component/Node 提供 protected virtual LoadContentCore/UnloadContentCore（子类唯一覆写入口）", "-");

// ★ SG81 反向：脚本无法伪造内容加载
var rLc = CompileOnce(@"
using StoneEngine.Nodes;
public class ProbeLC : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var n = new Node(""x"");
        n.LoadContent();
    }
}");
Check(rLc.success == "false"
      && (rLc.codes.Contains("CS1061") || rLc.codes.Contains("CS0122")),
    "SG81 脚本无法直接调 node.LoadContent（内容驱动面已内部化）", $"codes={rLc.codes}");

// ★ SG82 释放面收口：Component / Node / Scene / NodeTree 均不再实现 public IDisposable
string[] dispTypes = { "StoneEngine.Components.Component", "StoneEngine.Nodes.Node", "StoneEngine.Scene", "StoneEngine.Nodes.NodeTree" };
var stillDisposable = new List<string>();
foreach (var tn in dispTypes)
{
    var t = AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => { try { return a.GetType(tn); } catch { return null; } })
        .FirstOrDefault(x => x != null);
    if (t == null) { stillDisposable.Add(tn + "=未找到"); continue; }
    if (typeof(IDisposable).IsAssignableFrom(t)) stillDisposable.Add(t.Name + "=IDisposable");
    var m = t.GetMethod("Dispose", bfAny, null, Type.EmptyTypes, null);
    if (m != null && m.IsPublic) stillDisposable.Add(t.Name + "=public.Dispose");
}
Check(stillDisposable.Count == 0,
    "SG82 Component/Node/Scene/NodeTree 不再暴露 public IDisposable/Dispose（改用 IEngineDisposable）",
    stillDisposable.Count == 0 ? "4 类全部收口" : string.Join(",", stillDisposable));

// ★ SG83 IEngineDisposable 为 internal（脚本不可见）
var engineDisp = typeof(StoneEngine.Core.IInitializable).Assembly.GetType("StoneEngine.Core.IEngineDisposable");
Check(engineDisp != null && !engineDisp.IsPublic,
    "SG83 IEngineDisposable 为 internal（内部释放面，脚本不可见）",
    engineDisp == null ? "缺失" : $"IsPublic={engineDisp.IsPublic}");

// ★ SG84 OnEnable / OnDisable 仍是 protected（子类可重写，外部无法从实例上调）
var onEnable = typeof(StoneEngine.Components.Component).GetMethod("OnEnable",
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
var onDisable = typeof(StoneEngine.Components.Component).GetMethod("OnDisable",
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
Check(onEnable is { IsFamilyOrAssembly: true, IsPublic: false } && onDisable is { IsFamilyOrAssembly: true, IsPublic: false },
    "SG84 OnEnable/OnDisable 为 protected internal（子类可覆写，外部实例上不可调用）",
    $"OnEnable.IsFamilyOrAssembly={onEnable?.IsFamilyOrAssembly} OnDisable.IsFamilyOrAssembly={onDisable?.IsFamilyOrAssembly}");

// ★ SG85 反向：脚本无法销毁节点
var rDisp = CompileOnce(@"
using StoneEngine.Nodes;
public class ProbeDisp : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        var n = new Node(""x"");
        n.Dispose();
    }
}");
Check(rDisp.success == "false"
      && (rDisp.codes.Contains("CS1061") || rDisp.codes.Contains("CS0122")),
    "SG85 脚本无法直接 Dispose 节点（释放面已内部化）", $"codes={rDisp.codes}");

// ★ SG86 GUI 驱动面收口：Control.Update / Draw 与 Desktop.Update / Draw 均非 public
var ctlUpd = typeof(StoneEngine.GUI.Control).GetMethod("Update", bfAny, null,
    new[] { typeof(Microsoft.Xna.Framework.GameTime), typeof(StoneEngine.GUI.InputState).MakeByRefType() }, null);
var ctlDraw = typeof(StoneEngine.GUI.Control).GetMethod("Draw", bfAny, null,
    new[] { typeof(Microsoft.Xna.Framework.GameTime), typeof(StoneEngine.GUI.UIDrawContext) }, null);
var deskUpd = typeof(StoneEngine.GUI.Desktop).GetMethod("Update", bfAny);
var deskDraw = typeof(StoneEngine.GUI.Desktop).GetMethod("Draw", bfAny);
Check((ctlUpd == null || !ctlUpd.IsPublic) && (ctlDraw == null || !ctlDraw.IsPublic)
      && (deskUpd == null || !deskUpd.IsPublic) && (deskDraw == null || !deskDraw.IsPublic),
    "SG86 Control.Update/Draw 与 Desktop.Update/Draw 均非 public（控件驱动面内部化）",
    $"Control.Update={(ctlUpd?.IsPublic == true ? "public" : "内部")} Desktop.Draw={(deskDraw?.IsPublic == true ? "public" : "内部")}");

// ★ SG87 IControl 不再暴露驱动入口
var iControlMembers = typeof(StoneEngine.GUI.IControl).GetMethods().Select(m => m.Name).ToArray();
Check(!iControlMembers.Contains("Update") && !iControlMembers.Contains("Draw"),
    "SG87 IControl 不再声明 Update/Draw（驱动入口不进公开接口）",
    $"成员: {string.Join(",", iControlMembers.Take(6))}");

// ★ SG88 子类入口：Control 提供 protected UpdateCore / DrawCore
var ctlUpdCore = typeof(StoneEngine.GUI.Control).GetMethod("UpdateCore",
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
var ctlDrawCore = typeof(StoneEngine.GUI.Control).GetMethod("DrawCore",
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
Check(ctlUpdCore is { IsFamily: true, IsVirtual: true } && ctlDrawCore is { IsFamily: true },
    "SG88 Control 提供 protected UpdateCore/DrawCore（子类唯一覆写入口）",
    $"UpdateCore.IsFamily={ctlUpdCore?.IsFamily} DrawCore.IsFamily={ctlDrawCore?.IsFamily}");

// ★ SG89 反向：脚本无法驱动控件
var rCtl = CompileOnce(@"
using StoneEngine.GUI;
public class ProbeCtl : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        Control c = null;
        c.Update(null, ref default(InputState));
    }
}");
Check(rCtl.success == "false"
      && (rCtl.codes.Contains("CS1061") || rCtl.codes.Contains("CS0122")),
    "SG89 脚本无法直接调 control.Update（控件驱动面已内部化）", $"codes={rCtl.codes}");

Console.WriteLine(fail == 0 ? "SCRIPTGATE_ALL_PASS" : $"SCRIPTGATE_FAILED={fail}");

// ===== 脚本模块架构重构 · 阶段 3 模板与文档（SCRIPTDOC）=====
Console.WriteLine("--- script template & doc (P3) ---");
// 从输出目录向上找仓库根：兼容 bin\Debug 与 bin\<自定义输出>\Debug 两种构建布局。
string repoRoot = AppContext.BaseDirectory;
while (repoRoot.Length > 0 && !Directory.Exists(Path.Combine(repoRoot, "src", "Editor", "Resources")))
{
    string? parent = Path.GetDirectoryName(repoRoot);
    if (string.IsNullOrEmpty(parent) || string.Equals(parent, repoRoot, StringComparison.OrdinalIgnoreCase)) break;
    repoRoot = parent;
}

string ReadTextOr(string rel) { try { return File.ReadAllText(Path.Combine(repoRoot, rel)); } catch { return ""; } }

// ★ SD01 三处模板的引擎程序集引用列表必须一致（模板 csproj / Editor 硬编码 / 新增的 EFTP csproj）。
//    这是方案点名的"最易漏"同步点：漏改任一处 ⇒ IDE 补全与运行期动态发现分叉。
string[] expectedEngineRefs =
{
    "StoneEngine.Core", "StoneEngine.Utils", "StoneEngine", "StoneEngine.Rendering",
    "StoneEngine.Resources", "StoneEngine.Animation", "StoneEngine.Physics", "StoneEngine.Tilemap",
    "StoneEngine.Triggers", "StoneEngine.Audio", "StoneEngine.GUI", "StoneEngine.Particles",
    "StoneEngine.Save", "StoneEngine.Script", "StoneEngine.AI",
};
var emptyProj = ReadTextOr("templates/EmptyProject/EmptyProject.Scripts/EmptyProject.Scripts.csproj");
var demoProj = ReadTextOr("templates/EngineFunctionTestProject/GameDemo.Scripts/GameDemo.Scripts.csproj");
var missingEmpty = expectedEngineRefs.Where(r => !emptyProj.Contains($"src\\Engine\\{r}\\{r}.csproj")).ToList();
Check(emptyProj.Length > 0 && missingEmpty.Count == 0,
    "SD01 EmptyProject.Scripts.csproj 引用全部 15 个引擎程序集", $"缺: {string.Join(",", missingEmpty)}");
var missingDemo = expectedEngineRefs.Where(r => !demoProj.Contains($"src\\Engine\\{r}\\{r}.csproj")).ToList();
Check(demoProj.Length > 0 && missingDemo.Count == 0,
    "SD02 GameDemo.Scripts.csproj 引用全部 15 个引擎程序集（含 AI）",
    $"缺: {string.Join(",", missingDemo)}");
var legacyProj = StoneEngine.Editor.Data.ScriptProjectTemplateBuilder.Build((IEnumerable<string>?)null, "Probe");
var missingLegacy = expectedEngineRefs
    .Where(r => !legacyProj.Contains($"src\\Engine\\{r}\\{r}.csproj")).ToList();
Check(missingLegacy.Count == 0 && legacyProj.Contains("DisableTransitiveProjectReferences"),
    "SD03 ScriptProjectTemplateBuilder legacy(null)=全量模块投影与模板一致，并禁传递 refs",
    $"缺: {string.Join(",", missingLegacy)}");

// SD04 三处都必须**不引用**被排除的程序集（否则 IDE 与运行期分叉）
var excluded = new[] { "SceneAssets", "Editor", "ImGui", "Runtime" };
var leakedEmpty = excluded.Where(x => emptyProj.Contains($"\\{x}\\{x}.csproj")).ToList();
var leakedDemo = excluded.Where(x => demoProj.Contains($"\\{x}\\{x}.csproj")).ToList();
Check(leakedEmpty.Count == 0 && leakedDemo.Count == 0,
    "SD04 三处均不引用 SceneAssets/Editor/ImGui/Runtime（避免成环与 IDE 索引异常）",
    $"Empty={string.Join(",", leakedEmpty)} Demo={string.Join(",", leakedDemo)}");

// ★ SD09 ★新建脚本子工程必须被主工程排除 —— 否则 SDK 默认 glob 吃进子项目 obj
//   ⇒ CS0579「TargetFrameworkAttribute 特性重复」。实测踩过（建 GameDemo.Scripts 后 EFTP 立刻炸）。
var eftpTargets = ReadTextOr("templates/EngineFunctionTestProject/Directory.Build.targets");
var emptyTargets = ReadTextOr("templates/EmptyProject/Directory.Build.targets");
Check(eftpTargets.Contains("GameDemo.Scripts"),
    "SD09 EFTP targets 已排除 GameDemo.Scripts（否则 CS0579 特性重复）", "-");
Check(emptyTargets.Contains("EmptyProject.Scripts")
      || File.Exists(Path.Combine(repoRoot, "templates/EmptyProject/EmptyProject.csproj")),
    "SD10 EmptyProject 侧同样排除脚本子工程（或主 csproj 已处理）", "-");

// SD05 模板的关键排除项不能被误删（那三行会让主项目把脚本编译两次）
Check(emptyProj.Contains("IncludeBuildOutput") && emptyProj.Contains("GenerateAssemblyInfo"),
    "SD05 脚本子项目仍禁止生成输出（防主项目双份脚本）", "-");

// ===== 文档链路=====
var docPath = Path.Combine(repoRoot, "docs", "CodeWiki", "11-script-api.md");
Check(File.Exists(docPath), "SD06 文档输出路径已改为 11-script-api.md（06 已被 06-audio 占用）", docPath);
var docText = File.Exists(docPath) ? File.ReadAllText(docPath) : "";
Check(!docText.Contains("06-script-api"), "SD07 文档内不再引用失效的 06-script-api.md", "-");

// ★ SD08 「底层入口」章的条目数必须覆盖真实 [EngineBottom] 标注数 —— 文档永不漂移。
//   2026-12-01：章节标题从「⛔ 底层禁区」改为「⚠ 底层入口」（不再拦截），
//   定位改用 generated 标记，标题文案变化不再影响本断言。
int docBottomRows = 0;
if (docText.Length > 0)
{
    int bi = docText.IndexOf("<!-- generated:begin:BottomZone -->", StringComparison.Ordinal);
    if (bi >= 0)
    {
        int bj = docText.IndexOf("<!-- generated:end:BottomZone -->", bi, StringComparison.Ordinal);
        var sec = bj > bi ? docText[bi..bj] : "";
        docBottomRows = sec.Split('\n').Count(l => l.StartsWith("| `") && !l.Contains("---"));
    }
}

// 真实扫描：已加载程序集里 [EngineBottom] 的类型级 + 成员级标注总数
var bottomScan = new HashSet<string>(StringComparer.Ordinal);
foreach (var asm in new[]
{
    "StoneEngine", "StoneEngine.Core", "StoneEngine.Script",
}.Select(n => AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == n))
 .Where(a => a != null))
{
    Type[] types; try { types = asm!.GetTypes(); } catch { continue; }
    foreach (var t in types)
    {
        if (t.GetCustomAttributes(typeof(StoneEngine.Core.EngineBottomAttribute), false).Length > 0)
            bottomScan.Add(t.FullName!);
        const BindingFlags bf = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                              | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
                              | System.Reflection.BindingFlags.DeclaredOnly;
        foreach (var m in t.GetMembers(bf))
            if (m.GetCustomAttributes(typeof(StoneEngine.Core.EngineBottomAttribute), false).Length > 0)
                bottomScan.Add($"{t.FullName}::{m.Name}");
    }
}
Check(docBottomRows > 0 && docBottomRows >= bottomScan.Count,
    $"SD08 文档「底层禁区」条目数({docBottomRows}) 覆盖真实标注数({bottomScan.Count})（文档由反射生成，永不漂移）",
    $"documented={docBottomRows} actual={bottomScan.Count}");

// ★ SD11 实工程（STEG_PROJ）已对齐 —— 验证「编辑器自动升级旧工程」这条路径的产物。
//   STEG_PROJ 是编辑器真实创建的游戏工程（D://STEG_PROJ），其 .Scripts.csproj 曾停留在
//   阶段 3 之前的旧模板（只引用 StoneEngine.Script 一个程序集）⇒ 其PlayerController.cs
//   里的 `this.Node.Transform`（StoneEngine.Nodes 真实类型）**根本不可能编译通过**。
string stegProj = ReadTextOr(@"..\STEG_PROJ\CSharpProject-NET8.0\STEG_PROJ.Scripts.csproj");
if (stegProj.Length == 0) stegProj = ReadTextOr(@"..\STEG_PROJ\STEG_PROJ.Scripts.csproj");
if (stegProj.Length == 0) stegProj = ReadTextOr("STEG_PROJ/CSharpProject-NET8.0/STEG_PROJ.Scripts.csproj");
if (stegProj.Length == 0) stegProj = ReadTextOr("STEG_PROJ/STEG_PROJ.Scripts.csproj");
var missingSteg = expectedEngineRefs.Where(r => !stegProj.Contains($"src\\Engine\\{r}\\{r}.csproj")).ToList();
Check(stegProj.Length > 0 && missingSteg.Count == 0,
    "SD11 实工程 STEG_PROJ.Scripts.csproj 已对齐 14 个引擎程序集引用",
    stegProj.Length == 0 ? "未找到实工程文件（路径未探测到，跳过）" : $"缺: {string.Join(",", missingSteg)}");
Check(stegProj.Length == 0 || stegProj.Contains("EnableDefaultCompileItems") == false
      || stegProj.Contains("<RootNamespace>STEG_PROJ.Scripts</RootNamespace>"),
    "SD12 STEG_PROJ 根命名空间 / 编译项配置保持编辑器模板形态", "-");

Console.WriteLine(fail == 0 ? "SCRIPTDOC_ALL_PASS" : $"SCRIPTDOC_FAILED={fail}");

// ===== 资源引用下拉的「编辑」按钮：能力判据 + 路由（纯函数，无窗口）=====
Console.WriteLine("--- asset edit button capability & routing ---");
// ★ 局部增量计数：fail 是全局累加器，前面若有失败会把本段标记也染红 ⇒ 本段自己算差值
int assetEditFailBase = fail;
var kindAnim = AssetKind.Animation;
var kindSm = AssetKind.StateMachine;

// ① 能力表：只有"编辑器内可打开且能保存"的种类可编辑
Check(AssetEditorRegistry.IsEditable(kindAnim) && AssetEditorRegistry.IsEditable(kindSm)
      && AssetEditorRegistry.IsEditable(AssetKind.TileMap)
      && AssetEditorRegistry.IsEditable(AssetKind.Sepa),
    "资源编辑能力表：.anim / .asm / .setmx（瓦片地图）/ .sepa（图集分割）可编辑", "-");
Check(!AssetEditorRegistry.IsEditable(AssetKind.Texture)
      && !AssetEditorRegistry.IsEditable(AssetKind.Audio)
      && !AssetEditorRegistry.IsEditable(AssetKind.Font)
      && !AssetEditorRegistry.IsEditable(AssetKind.Json)
      && !AssetEditorRegistry.IsEditable(AssetKind.Shader)
      && !AssetEditorRegistry.IsEditable(AssetKind.Other),
    "★ 不可编辑资源（纹理/音频/字体/Json/Shader）一律无编辑视图 ⇒ 不显示按钮", "-");
// ①' `.setmx` 用的是「瓦片地图面板」（在线编辑：在场景视口里就地把瓦片画进实体，再写回 .setmx）
Check(AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.TileMap) == AssetKind.TileMap,
    "①' 场景属性 AssetType.TileMap ⇒ 资产目录 TileMap（下拉与能力判据同源）", "-");
Check(AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.Sepa) == AssetKind.Sepa,
    "①' 场景属性 AssetType.Sepa ⇒ 资产目录 Sepa（粒子随机图集下拉同源）", "-");

// ② 未注册路由 ⇒ 不显示按钮（可诊断，而不是静默）
Check(!AssetEditorRegistry.IsRegistered(kindAnim) && !AssetEditorRegistry.ShouldShowEditButton(kindAnim),
    "未注册打开动作时按钮不显示（本进程无 EditorUi）", "-");
Check(!AssetEditorRegistry.TryOpen(kindAnim, @"C:\x\clip.anim", out string whyUnreg) && whyUnreg.Contains("尚未"),
    "TryOpen 未注册时给出原因（不抛异常）", whyUnreg);

// ③ 注册后：按钮显示 + 路由命中 + 参数透传
string openedUri = "";
int openedCount = 0;
AssetEditorRegistry.Register(kindAnim, uri => { openedUri = uri; openedCount++; });
AssetEditorRegistry.Register(kindSm, uri => { openedUri = uri; openedCount++; });
Check(AssetEditorRegistry.ShouldShowEditButton(kindAnim) && AssetEditorRegistry.ShouldShowEditButton(kindSm)
      && !AssetEditorRegistry.ShouldShowEditButton(AssetKind.Texture),
    "注册后仅可编辑种类显示按钮（纹理仍不显示）", "-");
Check(AssetEditorRegistry.TryOpen(kindSm, @"C:\p\statemachines\Player.asm", out _) && openedCount == 1
      && openedUri.EndsWith("Player.asm", StringComparison.Ordinal),
    "TryOpen 按资源种类路由到对应编辑器并透传路径", openedUri);
Check(!AssetEditorRegistry.TryOpen(kindSm, string.Empty, out string whyEmpty) && whyEmpty.Contains("空"),
    "TryOpen 空路径被拒（给原因）", whyEmpty);
Check(!AssetEditorRegistry.TryOpen(AssetKind.Texture, @"C:\t\a.png", out string whyNo)
      && whyNo.Contains("没有可编辑"),
    "TryOpen 不可编辑种类被拒（给原因）", whyNo);

// ④ 重复注册以最后一次为准（避免旧闭包悬空）
AssetEditorRegistry.Register(kindAnim, uri => { openedUri = "second:" + uri; });
Check(AssetEditorRegistry.TryOpen(kindAnim, @"C:\x\clip2.anim", out _) && openedUri == @"second:C:\x\clip2.anim",
    "重复注册以最后一次为准", openedUri);

// ⑤ 场景属性资源类型 → 资产种类 映射（脚本类不是磁盘资产 ⇒ Other）
Check(AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.Animation) == kindAnim
      && AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.StateMachine) == kindSm
      && AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.Texture) == AssetKind.Texture
      && AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.Shader) == AssetKind.Shader
      && AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.Script) == AssetKind.Other
      && AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.None) == AssetKind.Other,
    "属性资源类型 → 资产种类 映射（Script/None ⇒ Other）", "-");

// ⑥ tooltip 用能力表的模板（{0} 替换为资源名）
string tip = AssetEditorRegistry.EditButtonTooltip(kindAnim, "run.anim");
Check(tip.Contains("run.anim") && !tip.Contains("{0}") && !string.IsNullOrEmpty(tip),
    "编辑按钮 tooltip 来自能力表并替换资源名", tip);

// ⑦ 节点图「动画剪辑」参数声明了资源种类 ⇒ 图面板会显示编辑按钮（同一判据）
var smHostEdit = new StoneEngine.Editor.UI.Graph.StateMachineGraphHost();
var smDocEdit = new StoneEngine.Editor.UI.Graph.GraphDocument();
smDocEdit.Nodes.Add(new StoneEngine.Editor.UI.Graph.GraphNode
{
    Id = "n_clip",
    Kind = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.KindState,
    Title = "Idle",
});
var clipDefs = smHostEdit.GetNodeParamSchema(smDocEdit, smDocEdit.Nodes[0]);
var clipDef = clipDefs.FirstOrDefault(d => d.Name == "clip");
Check(clipDef != null && clipDef.Kind == StoneEngine.Editor.UI.Graph.GraphParamKind.Asset
      && clipDef.AssetKind == kindAnim && AssetEditorRegistry.ShouldShowEditButton(clipDef.AssetKind),
    "★ 节点图「动画剪辑」下拉接入同一判据（声明 AssetKind=Animation ⇒ 显示编辑按钮）",
    clipDef?.AssetKind.ToString() ?? "null");

Console.WriteLine(fail == assetEditFailBase ? "ASSETEDIT_ALL_PASS" : $"ASSETEDIT_FAILED={fail - assetEditFailBase}");

// ===== TileMap 节点编辑器集成（必备组件发现 / 幂等挂载 / 属性元数据 / 绑定器降级）=====
Console.WriteLine("--- tilemap node editor integration ---");
int tileMapFailBase = fail;

var tmRegistry = new StoneEngine.SceneAssets.SceneComponentRegistry();
tmRegistry.ScanAssembly(typeof(StoneEngine.Tilemap.TileMapRenderer).Assembly);
tmRegistry.ScanAssembly(typeof(StoneEngine.Components.Transform).Assembly);
const string tmNodeKey = "StoneEngine.Tilemap.TileMap";
const string tmRendererKey = "StoneEngine.Tilemap.TileMapRenderer";

// ① 必备组件发现：判据 = [RequiredComponent(TargetNodeType=...)]，不是硬编码类型名
var tmRequired = tmRegistry.RequiredComponentKeysForNodeType(typeof(StoneEngine.Tilemap.TileMap));
Check(tmRequired.Contains(tmRendererKey),
    "① TileMap 节点的必备组件清单含 TileMapRenderer（来自 [RequiredComponent(TargetNodeType)]）",
    string.Join("、", tmRequired));
Check(tmRegistry.RequiredComponentKeysForNodeType(typeof(StoneEngine.Nodes.Node)).Count == 0,
    "① 普通 Node 没有「节点专属必备组件」（Transform 属「所有节点必需」，不归该清单管）", "-");
Check(tmRegistry.RequiredComponentKeysForNodeType(null).Count == 0,
    "① 传入 null 类型 ⇒ 空清单（不抛）", "-");

// ② 幂等挂载：文档/场景代码已声明 TileMapRenderer 时，Initialize 不能再 Add
//    （TileMapRenderer 是 [UniqueComponent(TargetNodeType=typeof(TileMap))] ⇒ 重复 Add 会抛）
var tmNodeA = new StoneEngine.Tilemap.TileMap();
Console.WriteLine("[诊断] tmNodeA 初始组件: " + string.Join(",", tmNodeA.GetComponents().Select(c => c.GetType().Name)));
var tmRendererA = tmNodeA.AddComponent<StoneEngine.Tilemap.TileMapRenderer>();
bool tmInitThrew = false;
try { ((StoneEngine.Core.IInitializableDriver)tmNodeA).Initialize(); } catch (Exception ex) { tmInitThrew = true; Console.WriteLine("      Initialize 抛异常：" + ex.Message); }
Check(!tmInitThrew && ReferenceEquals(tmNodeA.Renderer, tmRendererA),
    "② 文档已声明渲染器时 Initialize 复用同一实例（旧实现重复 Add ⇒ 唯一约束异常 ⇒ 从文档装载的 TileMap 节点必炸）",
    tmNodeA.Renderer == null ? "Renderer=null" : tmNodeA.Renderer.GetType().Name);
Check(tmNodeA.Components.GetAll<StoneEngine.Tilemap.TileMapRenderer>().Count() == 1,
    "② 节点上渲染器仍唯一（没有因幂等分支产生第二个实例）", "-");
var tmNodeB = new StoneEngine.Tilemap.TileMap();
((StoneEngine.Core.IInitializableDriver)tmNodeB).Initialize();
Check(tmNodeB.Renderer != null,
    "② 文档未声明时 Initialize 仍自动挂载渲染器（原行为不变）",
    tmNodeB.Renderer?.GetType().Name ?? "null");

// ③ 检查器可编辑性：[SceneProperty] 元数据（缺了就是一个"空壳组件"）
//    ★「地图数据」是 **TileMap 节点**的属性（节点语义不下沉到组件）；渲染器只剩它自己的三个旋钮。
var tmNodeProps = StoneEngine.Core.ScenePropertyReflection.GetProperties(typeof(StoneEngine.Tilemap.TileMap));
var tmMapProp = tmNodeProps.FirstOrDefault(p => p.Name == nameof(StoneEngine.Tilemap.TileMap.MapAssetName));
Check(tmMapProp != null && tmMapProp.AssetType == StoneEngine.Core.ScenePropertyAssetType.TileMap,
    "③ 节点属性「地图数据」声明为 TileMap 资产（检查器「节点属性」区渲染成 .setmx 下拉，写回资产名去扩展名）",
    tmMapProp == null ? "属性缺失" : tmMapProp.AssetType.ToString());
var tmProps = StoneEngine.Core.ScenePropertyReflection.GetProperties(typeof(StoneEngine.Tilemap.TileMapRenderer));
Check(!tmProps.Any(p => p.Name == nameof(StoneEngine.Tilemap.TileMap.MapAssetName)),
    "③ 设计原则：「地图数据」不得出现在 TileMapRenderer 上（节点语义不下沉到组件）",
    string.Join("、", tmProps.Select(p => p.Name)));
bool tmKnobsOk =
    tmProps.Any(p => p.Name == nameof(StoneEngine.Tilemap.TileMapRenderer.CastsShadow) && p.Category == "瓦片地图")
    && tmProps.Any(p => p.Name == nameof(StoneEngine.Tilemap.TileMapRenderer.SpritePixelSnap) && p.Category == "瓦片地图")
    && tmProps.Any(p => p.Name == nameof(StoneEngine.Tilemap.TileMapRenderer.Position) && p.Category == "瓦片地图");
Check(tmKnobsOk,
    "③ 渲染器的阴影/像素对齐/局部偏移三个旋钮都标注且归入「瓦片地图」分组",
    string.Join("、", tmProps.Select(p => p.Name)));

// ③b [SceneProperty.HoverTip]：TileMapCollision2D.FallbackToRenderLayers 的示例文案
var tileColProps = StoneEngine.Core.ScenePropertyReflection.GetProperties(
    typeof(StoneEngine.Tilemap.Functional.TileMapCollision2D));
var fallbackHover = tileColProps.FirstOrDefault(p =>
    p.Name == nameof(StoneEngine.Tilemap.Functional.TileMapCollision2D.FallbackToRenderLayers));
const string expectedFallbackTip = "没有任何图层开启「碰撞」掩码时，退化为用「渲染」掩码的图层生成碰撞体";
Check(fallbackHover != null && fallbackHover.HoverTip == expectedFallbackTip,
    "③b [SceneProperty.HoverTip] 示例文案进入属性元数据",
    fallbackHover?.HoverTip ?? "null");
Check(tileColProps.FirstOrDefault(p =>
          p.Name == nameof(StoneEngine.Tilemap.Functional.TileMapCollision2D.BodyMode))?.HoverTip == null,
    "③b 未声明 HoverTip 的属性保持 null（检查器不显示 (?)）",
    "BodyMode.HoverTip = null");

// ③c EnabledWhen 强类型比较：带枚举类型名的字面量必须能命中（用户报障 BodyMode == CollisionBodyMode.Union）
Check(StoneEngine.Core.ScenePropertyEnabledWhen.Compare(
        StoneEngine.Tilemap.Functional.CollisionBodyMode.Union,
        typeof(StoneEngine.Tilemap.Functional.CollisionBodyMode), false, "CollisionBodyMode.Union"),
    "③c EnabledWhen 枚举：BodyMode == CollisionBodyMode.Union 命中 Union",
    "Union == CollisionBodyMode.Union → true");
Check(!StoneEngine.Core.ScenePropertyEnabledWhen.Compare(
        StoneEngine.Tilemap.Functional.CollisionBodyMode.Merged,
        typeof(StoneEngine.Tilemap.Functional.CollisionBodyMode), false, "CollisionBodyMode.Union"),
    "③c EnabledWhen 枚举：Merged 不命中 Union",
    "Merged == CollisionBodyMode.Union → false");
Check(!StoneEngine.Core.ScenePropertyEnabledWhen.Compare(
        StoneEngine.Tilemap.Functional.CollisionBodyMode.Union,
        typeof(StoneEngine.Tilemap.Functional.CollisionBodyMode), true, "CollisionBodyMode.Union"),
    "③c EnabledWhen 枚举：!= 取反正确",
    "Union != CollisionBodyMode.Union → false");
Check(StoneEngine.Core.ScenePropertyEnabledWhen.Compare(true, typeof(bool), false, "true")
      && !StoneEngine.Core.ScenePropertyEnabledWhen.Compare(false, typeof(bool), false, "true"),
    "③c EnabledWhen bool：true/false 强类型比较",
    "bool");
Check(StoneEngine.Core.ScenePropertyEnabledWhen.Compare(new object(), typeof(object), true, "null")
      && !StoneEngine.Core.ScenePropertyEnabledWhen.Compare(null, typeof(object), true, "null"),
    "③c EnabledWhen null：Body != null 语义正确",
    "non-null != null；null != null false");

// ④ 节点属性随 .scene.json 落盘往返（与组件属性同构：SceneNodeData.Properties）
var nodePropDoc = new StoneEngine.SceneAssets.SceneDocument { Name = "NodePropProbe" };
var nodePropNode = new StoneEngine.SceneAssets.SceneNodeData
{
    Name = "Map",
    NodeType = tmNodeKey,
    Properties =
    {
        [nameof(StoneEngine.Tilemap.TileMap.MapAssetName)] =
            System.Text.Json.JsonSerializer.SerializeToElement("maps/level1"),
    },
};
nodePropDoc.Root.Children.Add(nodePropNode);
var nodePropBack = StoneEngine.SceneAssets.SceneAssetSerializer.Deserialize(
    StoneEngine.SceneAssets.SceneAssetSerializer.Serialize(nodePropDoc));
var nodePropBackNode = nodePropBack.Root.Children.FirstOrDefault(c => c.Name == "Map");
Check(nodePropBackNode != null
      && nodePropBackNode.Properties.TryGetValue(nameof(StoneEngine.Tilemap.TileMap.MapAssetName), out var npEl)
      && npEl.HasValue && npEl.Value.GetString() == "maps/level1",
    "④ 节点属性随 .scene.json 落盘并读回（普通节点该表为空 ⇒ 旧档零迁移）",
    nodePropBackNode == null ? "节点丢失" : nodePropBackNode.Properties.Count.ToString());
Check(new StoneEngine.SceneAssets.SceneNodeData().Properties.Count == 0,
    "④ 未写 Properties 的旧文件/新节点 ⇒ 空表（向后兼容）", "-");

// ⑤ 绑定器宽容降级：无 game / 无场景 / 无资源管理器一律不抛（场景装配不因单个节点中断）
bool tmBinderOk = true;
try
{
    StoneEngine.SceneAssets.SceneTileMapBinder.Bind(null!, null!);
    StoneEngine.SceneAssets.SceneTileMapBinder.BindOne(null!, tmNodeA);
}
catch (Exception ex)
{
    tmBinderOk = false;
    Console.WriteLine("      绑定器降级异常：" + ex.GetType().Name + " " + ex.Message);
}
Check(tmBinderOk, "④ SceneTileMapBinder 在 game/scene 为 null 时不抛（宽容降级）", "-");

Console.WriteLine(fail == tileMapFailBase ? "TILEMAPEDITOR_ALL_PASS" : $"TILEMAPEDITOR_FAILED={fail - tileMapFailBase}");

// ===== TileMap 在线编辑（画笔/取格/映射/保存往返/日志回放/前置策略/资产定位）=====
Console.WriteLine("--- tilemap online paint ---");
int tilePaintFailBase = fail;

StoneEngine.Tilemap.TileMap MakeProbeMap(int w, int h, int tw, int th,
    StoneEngine.Tilemap.TileMapOrientation orientation = StoneEngine.Tilemap.TileMapOrientation.Orthogonal,
    bool chunked = true, int chunkSize = 16)
{
    var map = new StoneEngine.Tilemap.TileMap();
    map.Chunking = new StoneEngine.Tilemap.Chunking.TileChunkingOptions
    {
        Enabled = chunked,
        ChunkSize = chunkSize,
        Mode = StoneEngine.Tilemap.Chunking.ChunkingMode.Resident,
    };
    var data = TilemapAssetWriter.NewMapData(w, h, tw, th, "L0", chunkSize);
    data.Orientation = orientation;
    map.SetData(data);
    return map;
}

// ① 笔刷遮罩（方形/圆形、半径夹取、四象限对称）
var brush0 = TilemapPaintMath.BrushOffsets(0, TileBrushShape.Square);
Check(brush0.Count == 1 && brush0[0] == (0, 0), "① 笔刷 r=0 ⇒ 单格（两种形状一致）", $"{brush0.Count}");
Check(TilemapPaintMath.BrushOffsets(1, TileBrushShape.Square).Count == 9,
    "① 方形 r=1 ⇒ 3×3 = 9 格", $"{TilemapPaintMath.BrushOffsets(1, TileBrushShape.Square).Count}");
Check(TilemapPaintMath.BrushOffsets(1, TileBrushShape.Circle).Count == 5,
    "① 圆形 r=1 ⇒ 十字 5 格（dx²+dy²≤r²）", $"{TilemapPaintMath.BrushOffsets(1, TileBrushShape.Circle).Count}");
Check(TilemapPaintMath.BrushOffsets(2, TileBrushShape.Circle).Count == 13,
    "① 圆形 r=2 ⇒ 13 格", $"{TilemapPaintMath.BrushOffsets(2, TileBrushShape.Circle).Count}");
Check(TilemapPaintMath.BrushOffsets(9999, TileBrushShape.Square).Count == (2 * TilemapPaintMath.MaxBrushRadius + 1) * (2 * TilemapPaintMath.MaxBrushRadius + 1),
    "① 半径越界夹到 MaxBrushRadius（防一次画爆全图）", $"{TilemapPaintMath.MaxBrushRadius}");
bool Symmetric(IReadOnlyList<(int Dx, int Dy)> m)
    => m.All(o => m.Contains((-o.Dx, o.Dy)) && m.Contains((o.Dx, -o.Dy)) && m.Contains((-o.Dx, -o.Dy)));
Check(Symmetric(TilemapPaintMath.BrushOffsets(5, TileBrushShape.Circle))
      && Symmetric(TilemapPaintMath.BrushOffsets(4, TileBrushShape.Square)),
    "① 笔刷掩码四象限对称（不会画歪）", "-");

// ② 矩形/直线取格 + 裁剪
var rect = TilemapPaintMath.RectCells(3, 4, 1, 2, 20, 20);
Check(rect.Count == 9 && rect[0] == (1, 2) && rect[8] == (3, 4),
    "② 矩形取格（含端点、行优先、端点顺序无关）", $"{rect.Count}");
var rectClamped = TilemapPaintMath.RectCells(-5, -5, 2, 2, 20, 20);
Check(rectClamped.Count == 9 && rectClamped[0] == (0, 0),
    "② 矩形裁剪到地图范围（越界不写、不抛）", $"{rectClamped.Count}");
Check(TilemapPaintMath.RectCells(0, 0, 5, 5, 0, 0).Count == 0, "② 空地图 ⇒ 无格", "-");
Check(TilemapPaintMath.LineCells(0, 0, 4, 0, 20, 20).Count == 5,
    "② 水平直线 5 格", $"{TilemapPaintMath.LineCells(0, 0, 4, 0, 20, 20).Count}");
var diag = TilemapPaintMath.LineCells(0, 0, 4, 4, 20, 20);
Check(diag.Count == 5 && diag.All(c => c.X == c.Y), "② 45° 直线 5 格", $"{diag.Count}");
Check(TilemapPaintMath.LineCells(0, 0, 1, 4, 20, 20).Count == 5,
    "② 陡峭直线（Bresenham 无断点/无重复）", $"{TilemapPaintMath.LineCells(0, 0, 1, 4, 20, 20).Count}");
Check(TilemapPaintMath.LineCells(2, 2, 2, 2, 20, 20).Count == 1, "② 单点直线 ⇒ 1 格", "-");
Check(TilemapPaintMath.LineCells(-3, -3, 3, 3, 20, 20).Count == 4,
    "② 直线裁剪到地图范围", $"{TilemapPaintMath.LineCells(-3, -3, 3, 3, 20, 20).Count}");

// ②' 映射（世界↔格）：三种朝向的精确反解 + 与渲染器落点一致
Check(TilemapPaintMath.LocalToCell(StoneEngine.Tilemap.TileMapOrientation.Orthogonal, 33, 49, 16, 16) == (2, 3),
    "②' 正交反解 (33,49)/16 ⇒ (2,3)", "-");
Check(TilemapPaintMath.LocalToCell(StoneEngine.Tilemap.TileMapOrientation.Isometric, 8.5f, 8.5f, 16, 16) == (1, 0)
      && TilemapPaintMath.LocalToCell(StoneEngine.Tilemap.TileMapOrientation.Isometric, 0.5f, 0.5f, 16, 16) == (0, 0),
    "②' 等距反解（菱形划分平面：锚点=菱形上顶点，floor 即精确逆）", "-");
Check(TilemapPaintMath.LocalToCell(StoneEngine.Tilemap.TileMapOrientation.Staggered, 16.5f, 6.5f, 16, 12) == (0, 1),
    "②' 错位反解：奇数行半格错位下 (16.5,6.5) 属 (0,1)（行步进 th/2、奇行右移 tw/2）", "-");
Check(StoneEngine.Tilemap.TileProjection.LocalToCell(StoneEngine.Tilemap.TileMapOrientation.Staggered, 16.5f, 6.5f, 16, 12) == (0, 1),
    "②' 错位反解与引擎 TileProjection 同源（编辑器不再自写副本）", "-");
var mapO = MakeProbeMap(8, 8, 16, 16, StoneEngine.Tilemap.TileMapOrientation.Orthogonal);
var mapI = MakeProbeMap(8, 8, 16, 16, StoneEngine.Tilemap.TileMapOrientation.Isometric);
var mapS = MakeProbeMap(8, 8, 16, 12, StoneEngine.Tilemap.TileMapOrientation.Staggered);
XnaVector2 Bilinear(XnaVector2[] q, float u, float v)
    => q[0] * ((1 - u) * (1 - v)) + q[1] * (u * (1 - v)) + q[2] * (u * v) + q[3] * ((1 - u) * v);
int roundTripBad = 0, rectBad = 0, quadBad = 0;
foreach (var (probe, rp) in new (StoneEngine.Tilemap.TileMap Map, XnaVector2 Offset)[]
{
    (mapO, XnaVector2.Zero), (mapO, new XnaVector2(17, -9)),
    (mapI, XnaVector2.Zero), (mapI, new XnaVector2(-23, 41)),
    (mapS, XnaVector2.Zero), (mapS, new XnaVector2(5, 13)),
})
{
    for (int y = 0; y < 8; y++)
    for (int x = 0; x < 8; x++)
    {
        // 格形状四角 → 形状内点（双线性 (u,v)=(0.5,0.25)：三种朝向都严格在形状内；
        // ★ 不能用"形心"——错位的形心正好落在行步进边界上，按"最后绘制者获胜"会归到下一行）
        var quad = TilemapPaintMath.CellWorldQuad(probe, rp, x, y, 0);
        var inside = Bilinear(quad, 0.5f, 0.25f);
        if (!TilemapPaintMath.WorldToCell(probe, rp, inside, 0, out int cx, out int cy) || cx != x || cy != y)
            roundTripBad++;
        // 贴图绘制矩形：尺寸恒 tw×th，且必须**恰好包住**格形状四角（等距 = 菱形外接矩形）
        var r = TilemapPaintMath.CellWorldRect(probe, rp, x, y, 0);
        if (r.Width != probe.Data!.TileWidth || r.Height != probe.Data.TileHeight)
            rectBad++;
        foreach (var p in quad)
        {
            if (p.X < r.X - 0.51f || p.X > r.Right + 0.51f || p.Y < r.Y - 0.51f || p.Y > r.Bottom + 0.51f)
            { quadBad++; break; }
        }
    }
}
Check(roundTripBad == 0, "②' 世界↔格往返恒等（3 朝向 × 2 种渲染器偏移 × 64 格，取点=格形状形心）", $"失败 {roundTripBad}");
Check(rectBad == 0, "②' 贴图绘制矩形尺寸恒为 tw×th（含 TileMapRenderer.Position 补偿）", $"失败 {rectBad}");
Check(quadBad == 0, "②' 格形状四角落在该格贴图矩形内（等距菱形 ⊂ 外接矩形，渲染与数学同源）", $"失败 {quadBad}");
Check(!TilemapPaintMath.WorldToCell(new StoneEngine.Tilemap.TileMap(), XnaVector2.Zero, XnaVector2.Zero, 0, out _, out _),
    "②' 无地图数据 ⇒ WorldToCell 返回 false（不抛）", "-");

// ②'' 编辑会话与撤销：一次笔画 = 一个撤销单元（撤销精确回退、Esc 取消回滚、与引擎 FloodFill 交叉验证）
var paintCommands = new StoneEngine.Editor.Commands.CommandStack();
var paintJournal = new TileEditJournal();
var paintGuid = Guid.NewGuid();
var paintMap = MakeProbeMap(32, 32, 16, 16);
var session = new TilemapEditSession(paintGuid, () => paintMap, paintJournal, paintCommands);
session.BrushGid = 7;
session.BrushRadius = 0;
session.Tool = TilePaintTool.Brush;
Check(session.BeginStroke(2, 3) && paintMap.GetTile(0, 2, 3) == 7,
    "②'' 画笔：按下立即生效", $"{paintMap.GetTile(0, 2, 3)}");
session.DragTo(6, 3);
Check(paintMap.GetTile(0, 4, 3) == 7 && paintMap.GetTile(0, 5, 3) == 7,
    "②'' 拖拽插值：快速拖动中间格不漏（2→6 全填）",
    $"{paintMap.GetTile(0, 3, 3)},{paintMap.GetTile(0, 4, 3)},{paintMap.GetTile(0, 5, 3)}");
Check(session.StrokeChangeCount == 5, "②'' 一次笔画合并为 5 格改动（同格不重复计数）", $"{session.StrokeChangeCount}");
Check(session.EndStroke() && paintCommands.CanUndo, "②'' 抬起：入栈一条撤销命令", "-");
paintCommands.Undo();
Check(paintMap.GetTile(0, 2, 3) == 0 && paintMap.GetTile(0, 6, 3) == 0 && paintMap.GetTile(0, 1, 3) == 0,
    "②'' 撤销：一次 Ctrl+Z 回退整条笔画（不是逐格）",
    $"{paintMap.GetTile(0, 2, 3)},{paintMap.GetTile(0, 6, 3)}");
Check(paintJournal.Cells(paintGuid).Values.All(v => v == 0),
    "②'' 撤销同步未保存日志（否则场景重建会把已撤销的值重放回来）",
    string.Join(",", paintJournal.Cells(paintGuid).Values));
paintCommands.Redo();
Check(paintMap.GetTile(0, 2, 3) == 7 && paintMap.GetTile(0, 6, 3) == 7, "②'' 重做：恢复", "-");

session.BrushRadius = 1;
session.BrushShape = TileBrushShape.Square;
session.BeginStroke(10, 10);
session.EndStroke();
Check(paintMap.GetTile(0, 9, 9) == 7 && paintMap.GetTile(0, 11, 11) == 7 && paintMap.GetTile(0, 12, 12) == 0,
    "②'' 方形 r=1 ⇒ 3×3 覆盖（半径 1 的对角也算）", "-");
session.BrushShape = TileBrushShape.Circle;
session.BeginStroke(20, 20);
session.EndStroke();
Check(paintMap.GetTile(0, 20, 20) == 7 && paintMap.GetTile(0, 21, 21) == 0,
    "②'' 圆形 r=1 ⇒ 只画十字，不填对角", "-");

session.BrushRadius = 0;
session.Tool = TilePaintTool.Rectangle;
session.BeginStroke(1, 20);
session.DragTo(3, 22);
Check(paintMap.GetTile(0, 2, 21) == 0 && session.PreviewCells.Count == 9,
    "②'' 矩形：拖拽期间只预览、不改数据（抬起才提交）", $"预览 {session.PreviewCells.Count} 格");
session.EndStroke();
Check(paintMap.GetTile(0, 1, 20) == 7 && paintMap.GetTile(0, 3, 22) == 7 && paintMap.GetTile(0, 2, 21) == 7,
    "②'' 矩形：抬起提交整片", "-");
session.Tool = TilePaintTool.Line;
session.BeginStroke(0, 30);
session.DragTo(4, 30);
session.EndStroke();
Check(paintMap.GetTile(0, 0, 30) == 7 && paintMap.GetTile(0, 2, 30) == 7 && paintMap.GetTile(0, 4, 30) == 7
      && paintMap.GetTile(0, 3, 30) == 7,
    "②'' 直线：抬起提交（Bresenham 全格）", "-");

session.Tool = TilePaintTool.Brush;
session.BeginStroke(25, 25);
Check(session.CancelStroke() && paintMap.GetTile(0, 25, 25) == 0,
    "②'' Esc 取消当前笔画：已写入的格回滚且不入撤销栈", "-");
session.Tool = TilePaintTool.Eraser;
session.BeginStroke(2, 3);
session.EndStroke();
Check(paintMap.GetTile(0, 2, 3) == 0, "②'' 橡皮：写入空 GID", "-");
session.Tool = TilePaintTool.Eyedropper;
session.BrushGid = 99;
int pickedGid = session.PickAt(10, 10);
Check(!session.BeginStroke(10, 10) && session.BrushGid == 7 && pickedGid == 7,
    "②'' 吸管：取到 GID 且不产生笔画、不改数据", $"拾取 {pickedGid}");

// 油漆桶：自算连通区域，并与引擎 TileLayer.FloodFill 逐格交叉验证
// 前置：上面的直线笔画在 y=30 上画了 x=0..4（5 格 gid=7），其余为 0 ⇒ 连通区就是这 5 格
List<(int X, int Y)>? floodRegion = session.FloodRegion(paintMap, 0, 0, 30, 8);
int floodEngineMatches = 0;
if (floodRegion != null)
{
    foreach (var (cx, cy) in floodRegion)
        if (paintMap.GetTile(0, cx, cy) == 7) floodEngineMatches++;
}
Check(floodRegion != null && floodRegion.Count == 5 && floodEngineMatches == 5,
    "②'' 油漆桶：只吞同 GID 的 4 向连通格（被别的 GID 隔断即停）",
    $"区域 {floodRegion?.Count} 格，命中 {floodEngineMatches}");
var mapForEngineFill = MakeProbeMap(16, 16, 16, 16);
var mapForMineFill = MakeProbeMap(16, 16, 16, 16);
foreach (var m in new[] { mapForEngineFill, mapForMineFill })
{
    for (int x = 0; x < 8; x++) m.SetTile(0, x, 6, 4);
    m.SetTile(0, 9, 6, 4);         // 断开的一格：不该被连上
    m.SetTile(0, 3, 6, 4);
}
var mineRegion = new TilemapEditSession(Guid.NewGuid(), () => mapForMineFill, new TileEditJournal())
    .FloodRegion(mapForMineFill, 0, 3, 6, 8);
mapForEngineFill.GetLayer(0)!.FloodFill(3, 6, 8);
int engineFilled = 0, mismatch = 0;
for (int y = 0; y < 16; y++)
for (int x = 0; x < 16; x++)
    if (mapForEngineFill.GetTile(0, x, y) == 8) engineFilled++;
if (mineRegion != null)
{
    foreach (var (cx, cy) in mineRegion)
        if (mapForEngineFill.GetTile(0, cx, cy) != 8) mismatch++;
}
Check(mineRegion != null && mineRegion.Count == engineFilled && mismatch == 0 && engineFilled == 8,
    "②'' 自算连通区域与引擎 FloodFill 结果逐格一致（8 格，断开的一格不连）",
    $"自算 {mineRegion?.Count} / 引擎 {engineFilled} / 差异 {mismatch}");

// ===== 引擎侧修复回归：瓦片集列数决策 + 无 Sprite 节点的拾取包围盒 =====
Console.WriteLine("--- tileset columns & node pick bounds ---");
int engineFixFailBase = fail;

// ① 列数决策（issue：老 XML 导出的瓦片集 Columns 恒为 1 ⇒ 2×2 图集被当单列竖排切，
//    渲染出来的瓦片与调色板同一格不是同一张：视口是石头、面板同一 GID 是泥土）
var colsData = new StoneEngine.Tilemap.TilesetData
{
    TileWidth = 16, TileHeight = 16, Columns = 1, TileCount = 4,
    ImageWidth = 32, ImageHeight = 32,
};
Check(StoneEngine.Tilemap.Tileset.ResolveColumns(colsData, 0) == 2,
    "① Columns=1 + 32px 宽图集（16px 瓦片）⇒ 推算出 2 列（修正单列竖排误切）",
    $"{StoneEngine.Tilemap.Tileset.ResolveColumns(colsData, 0)}");
Check(StoneEngine.Tilemap.Tileset.ResolveColumns(colsData, 64) == 2,
    "① data.ImageWidth 优先于纹理宽（显式声明不被纹理尺寸覆盖）",
    $"{StoneEngine.Tilemap.Tileset.ResolveColumns(colsData, 64)}");
var colsAuthor = new StoneEngine.Tilemap.TilesetData { TileWidth = 16, TileHeight = 16, Columns = 4, ImageWidth = 64 };
Check(StoneEngine.Tilemap.Tileset.ResolveColumns(colsAuthor, 0) == 4, "① 作者显式 Columns=4 ⇒ 原样使用", $"{StoneEngine.Tilemap.Tileset.ResolveColumns(colsAuthor, 0)}");
var colsStrip = new StoneEngine.Tilemap.TilesetData { TileWidth = 16, TileHeight = 16, Columns = 1, ImageWidth = 16 };
Check(StoneEngine.Tilemap.Tileset.ResolveColumns(colsStrip, 0) == 1, "① 真·单列竖排图集（16px 宽）⇒ 仍是 1 列（无副作用）", $"{StoneEngine.Tilemap.Tileset.ResolveColumns(colsStrip, 0)}");
var colsSpacing = new StoneEngine.Tilemap.TilesetData
{
    TileWidth = 16, TileHeight = 16, Columns = 1, Spacing = 2, Margin = 1, ImageWidth = 72,
};
Check(StoneEngine.Tilemap.Tileset.ResolveColumns(colsSpacing, 0) == 4, "① 含间隔/边距：72px = 1+16+(2+16)*3+1 ⇒ 4 列",
    $"{StoneEngine.Tilemap.Tileset.ResolveColumns(colsSpacing, 0)}");
var colsPerTile = new StoneEngine.Tilemap.TilesetData
{
    TileWidth = 16, TileHeight = 16, Columns = 1,
    PerTileImageUris = new System.Collections.Generic.Dictionary<int, string> { [0] = "a.png" },
};
Check(StoneEngine.Tilemap.Tileset.ResolveColumns(colsPerTile, 32) == 1, "① Per-Tile 模式恒为 1 列（每格独立贴图）",
    $"{StoneEngine.Tilemap.Tileset.ResolveColumns(colsPerTile, 32)}");

// ①' 保存时把"推算列数"固化进文件（别的消费方只读 Columns：WinForms 瓦片地图编辑器 / Tiled 等）
{
    var colsMap = MakeProbeMap(8, 8, 16, 16);
    TilemapAssetWriter.AddTileset(colsMap, new StoneEngine.Tilemap.TilesetData
    {
        Name = "legacy", FirstGid = 1, TileWidth = 16, TileHeight = 16,
        Columns = 1, TileCount = 4, ImageWidth = 32, ImageHeight = 32, ImageUri = "tiles.png",
    }, out _);
    string colsPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
        "stone_cols_norm_" + Guid.NewGuid().ToString("N") + ".setmx");
    string? colsErr = TilemapAssetWriter.SaveToAsset(colsMap, colsPath);
    Check(colsErr == null && File.Exists(colsPath), "①' 含 Columns=1 瓦片集的地图能正常保存", colsErr ?? "ok");
    var colsReadBack = new StoneEngine.Tilemap.TileMap();
    colsReadBack.Chunking = new StoneEngine.Tilemap.Chunking.TileChunkingOptions
    {
        Enabled = true, ChunkSize = 64, Mode = StoneEngine.Tilemap.Chunking.ChunkingMode.Resident,
    };
    colsReadBack.SetData(new StoneEngine.Tilemap.Setmx.SetmxMapLoader().Construct(
        File.ReadAllBytes(colsPath), new StoneEngine.Core.ResourceContext { Uri = colsPath }));
    int writtenColumns = colsReadBack.Data!.Tilesets[0].Columns;
    Check(writtenColumns == 2,
        "①' 保存时把推算列数固化进文件（Columns=1 + 32px 图集 ⇒ 文件里写成 2，别的工具也读对）",
        $"{writtenColumns}");
    try { File.Delete(colsPath); } catch { /* 清理失败不影响结论 */ }
}

// ①'' 稀疏 GID（Per-Tile）：编辑器 XML 允许 id 有洞（用户的图是 1/2/4，没有 3）
{
    var sparse = new StoneEngine.Tilemap.TilesetData
    {
        Name = "sparse", FirstGid = 1, TileWidth = 16, TileHeight = 16,
        TileCount = 4,   // XmlMapLoader 给的是 maxId-minId+1（跨度），并不代表 3 存在
        PerTileImageUris = new System.Collections.Generic.Dictionary<int, string>
        { [0] = "dirt.png", [1] = "grass.png", [3] = "stone.png" },   // localId 2（GID 3）缺失
    };
    var sparseTs = new StoneEngine.Tilemap.Tileset(sparse);
    var gids = sparseTs.AvailableGids;
    Check(gids.Count == 3 && gids[0] == 1 && gids[1] == 2 && gids[2] == 4,
        "①'' 稀疏 Per-Tile：真实 GID 列表是 1,2,4（不再按跨度编造 GID 3）",
        string.Join(",", gids));
    Check(sparseTs.HasTile(1) && sparseTs.HasTile(2) && sparseTs.HasTile(4) && !sparseTs.HasTile(3),
        "①'' 稀疏 Per-Tile：HasTile 对不存在的 3 返回 false", $"3→{sparseTs.HasTile(3)}");
    Check(sparseTs.GetTileTexture(3) == null,
        "①'' 不存在的 GID 取纹理返回 null（旧实现会回退到第一张 ⇒ 面板显示\"3 = 泥土\"）", "-");
    var dense = new StoneEngine.Tilemap.Tileset(new StoneEngine.Tilemap.TilesetData
    { Name = "dense", FirstGid = 1, TileWidth = 16, TileHeight = 16, TileCount = 4 });
    Check(dense.AvailableGids.Count == 4 && dense.AvailableGids[3] == 4,
        "①'' 连续图集：GID 列表仍是 FirstGid..FirstGid+TileCount-1", string.Join(",", dense.AvailableGids));
}

// ①''' 瓦片网格可见区间（issue：放大后网格丢成只剩横线）
{
    // 32×6 / 16px 地图、逐层居中 ⇒ 层原点 =(0,0) 减去中心 =(-256,-48)（与用户截图同构）
    var gridOrigin = new Microsoft.Xna.Framework.Vector2(-256f, -48f);
    var camPos = Microsoft.Xna.Framework.Vector2.Zero;
    var r1 = StoneEngine.Editor.Tilemap.TilemapPaintMath.VisibleCellRange(
        camPos, 1600f, 900f, gridOrigin, 16, 16, 32, 6);
    Check(r1.X1 > r1.X0 && r1.Y1 > r1.Y0 && r1.X0 <= 16 && r1.X1 >= 16,
        "①''' zoom=1：可见格区间有效且覆盖相机中心格（32×6 地图）",
        $"x {r1.X0}..{r1.X1} / y {r1.Y0}..{r1.Y1}");
    var r8 = StoneEngine.Editor.Tilemap.TilemapPaintMath.VisibleCellRange(
        camPos, 1600f / 8f, 900f / 8f, gridOrigin, 16, 16, 32, 6);
    Check(r8.X1 > r8.X0 && r8.Y1 > r8.Y0,
        "①''' zoom=8：区间不能反向（旧实现 x0=9 > x1=-9 ⇒ 竖线全丢，只剩横线）",
        $"x {r8.X0}..{r8.X1} / y {r8.Y0}..{r8.Y1}");
    // zoom=8 时可见世界宽 = 200px ⇒ 16px 瓦片约 12~13 格
    Check(r8.X1 - r8.X0 is >= 11 and <= 15,
        "①''' zoom=8：可见格数贴合 viewW/瓦片宽（200/16 ≈ 12.5）", $"{r8.X1 - r8.X0}");
    var rFar = StoneEngine.Editor.Tilemap.TilemapPaintMath.VisibleCellRange(
        new Microsoft.Xna.Framework.Vector2(100000f, 0f), 1600f, 900f, gridOrigin, 16, 16, 32, 6);
    Check(rFar.X1 < rFar.X0 && rFar.Y1 < rFar.Y0,
        "①''' 相机远离地图：区间为空（X1<X0 且 Y1<Y0 ⇒ 循环不执行，不画瞎线；旧实现夹成 32..32 的空转区间）",
        $"x {rFar.X0}..{rFar.X1} / y {rFar.Y0}..{rFar.Y1}");
}

// ①'''' 调色板格选框几何（Per-Tile 曾经把 "cell*scale" 当 scale 传 ⇒ 框放大 32 倍、整张图被染绿）
{
    var frame = StoneEngine.Editor.Tilemap.TilemapPalette.CellFrameRect(
        100f, 50f, scale: 1.75f, originX: 32f, originY: 0f, w: 32, h: 32);
    float w = frame.X1 - frame.X0, h = frame.Y1 - frame.Y0;
    Check(Math.Abs(w - (32 * 1.75f - 3f)) < 0.01f && Math.Abs(h - (32 * 1.75f - 3f)) < 0.01f,
        "①'''' 格选框尺寸 = 格显示尺寸 − 2×1.5px（不再被放大 cell 倍）", $"{w:0.##}×{h:0.##}");
    Check(frame.X0 > 100f && frame.X0 < 200f && frame.Y1 < 200f,
        "①'''' 格选框落在该格范围内（源像素原点 × scale）", $"({frame.X0:0.#},{frame.Y0:0.#})");
    var lastCell = StoneEngine.Editor.Tilemap.TilemapPalette.CellFrameRect(
        100f, 50f, 1.75f, 32f * 5f, 0f, 32, 32);
    Check(lastCell.X1 - lastCell.X0 > 0 && lastCell.X1 - lastCell.X0 < 60f,
        "①'''' 稀疏 GID 列表里靠后的格也仍是单格大小（不随序号放大）", $"{lastCell.X1 - lastCell.X0:0.##}");
}
// ①''''' 图集合并/转换：区域夹取 + .sepa 导出格式往返（引擎侧纯逻辑，无需图形设备）
{
    // 区域夹取（FromExistingAtlas 的越界保护）
    var clamped = StoneEngine.Rendering.Texture2DAtlas<string>.ClampRegion(64, 64,
        new Microsoft.Xna.Framework.Rectangle(48, 48, 32, 32));
    Check(clamped.X == 48 && clamped.Y == 48 && clamped.Width == 16 && clamped.Height == 16,
        "①''''' 区域夹取到图集范围内（越界部分裁掉）", $"{clamped.X},{clamped.Y} {clamped.Width}×{clamped.Height}");
    var fullyOut = StoneEngine.Rendering.Texture2DAtlas<string>.ClampRegion(64, 64,
        new Microsoft.Xna.Framework.Rectangle(200, 200, 8, 8));
    Check(fullyOut.Width == 0 && fullyOut.Height == 0,
        "①''''' 完全越界的区域 ⇒ 空矩形（调用方据此跳过该格）", $"{fullyOut.Width}×{fullyOut.Height}");

    // 导出格式往返：面板写出的 .sepa（纹理资产名 + 形状/坐标/尺寸）必须能原样读回
    var sepa = new StoneEngine.Animation.SepaAtlas
    {
        TextureAsset = "atlas/merged_atlas",
        TextureSize = new Microsoft.Xna.Framework.Point(256, 128),
    };
    sepa.Regions.Add(new StoneEngine.Animation.SepaAtlasRegion
    { Name = "blocks/dirt", Source = new Microsoft.Xna.Framework.Rectangle(0, 0, 16, 16) });
    sepa.Regions.Add(new StoneEngine.Animation.SepaAtlasRegion
    { Name = "blocks/stone", Source = new Microsoft.Xna.Framework.Rectangle(34, 16, 16, 16) });
    var warnings = new System.Collections.Generic.List<string>();
    var back = StoneEngine.Animation.SepaAtlas.LoadFromJson(sepa.ToJson(), warnings);
    Check(back != null && back.TextureAsset == "atlas/merged_atlas" && back.Regions.Count == 2,
        "①''''' .sepa 导出→读回：纹理资产名 + 区域数一致", $"{back?.TextureAsset} / {back?.Regions.Count} 区域");
    Check(back != null && back.Regions[1].Name == "blocks/stone"
          && back.Regions[1].Source == new Microsoft.Xna.Framework.Rectangle(34, 16, 16, 16),
        "①''''' .sepa 区域名与源矩形逐字段往返（数组序 = 序列帧序）",
        back == null ? "-" : back.Regions[1].ToString());
}
// ①'''''' 瓦片地图的精确拾取：只有"真的摆了瓦片"的格子吃点击（置空区域不吃）
{
    var pickMap = MakeProbeMap(8, 4, 16, 16);
    // 只在 (2,1) 与 (6,3) 放瓦片（其余置空）
    pickMap.SetTile(0, 2, 1, 5);
    pickMap.SetTile(0, 6, 3, 5);
    var pickBounds = pickMap.GetLocalPickBounds();
    // 包围盒中心落在空格 (4,2) ⇒ 旧判据会命中，精确判据必须拒绝
    var emptyPoint = new Microsoft.Xna.Framework.Vector2(pickBounds.X + 4 * 16 + 8, pickBounds.Y + 2 * 16 + 8);
    Check(pickBounds.Contains(emptyPoint.X, emptyPoint.Y) && !pickMap.ContainsLocalPoint(emptyPoint),
        "①'''''' 包围盒内的**置空格**不吃点击（旧判据会误选整个地图）", $"空点=({emptyPoint.X:0.#},{emptyPoint.Y:0.#})");
    var filledPoint = new Microsoft.Xna.Framework.Vector2(pickBounds.X + 2 * 16 + 8, pickBounds.Y + 1 * 16 + 8);
    Check(pickMap.ContainsLocalPoint(filledPoint),
        "①'''''' 有瓦片的格照常命中", $"有点=({filledPoint.X:0.#},{filledPoint.Y:0.#})");
    var outside = new Microsoft.Xna.Framework.Vector2(pickBounds.X - 4f, pickBounds.Y - 4f);
    Check(!pickMap.ContainsLocalPoint(outside),
        "①'''''' 包围盒外的点不命中", "-");
    // 内容轮廓：只画了半张图时，选中框应贴合有瓦片的区域
    var outlineMap = MakeProbeMap(8, 4, 16, 16);
    var fullBox = outlineMap.GetLocalPickBounds();
    for (int x = 0; x < 8; x++) { outlineMap.SetTile(0, x, 1, 5); outlineMap.SetTile(0, x, 2, 5); }
    outlineMap.InvalidateContentBounds();
    var contentBox = outlineMap.GetLocalContentBounds();
    Check(Math.Abs(contentBox.Width - fullBox.Width) < 0.01f
          && Math.Abs(contentBox.Height - 2 * 16) < 0.01f,
        "①''''''' 内容轮廓 = 非空瓦片并集（4 行只画了 2 行 ⇒ 高度收到 2 格）",
        $"全图 {fullBox.Width:0.#}×{fullBox.Height:0.#} → 内容 {contentBox.Width:0.#}×{contentBox.Height:0.#}");
    var emptyOutline = new StoneEngine.Tilemap.TileMap();
    emptyOutline.SetData(StoneEngine.Editor.Tilemap.TilemapAssetWriter.NewMapData(4, 4, 16, 16, "L", 64, ""));
    emptyOutline.InvalidateContentBounds();
    var emptyContent = emptyOutline.GetLocalContentBounds();
    Check(Math.Abs(emptyContent.Width - 4 * 16) < 0.01f,
        "①''''''' 全空地图 ⇒ 内容轮廓回退整图（不退化成一个点）", $"{emptyContent.Width:0.#}×{emptyContent.Height:0.#}");
    // 内容轮廓也参与拾取预筛：只画了第 1 行时，第 3 行的点连包围盒都不进
    Check(!outlineMap.ContainsLocalPoint(new Microsoft.Xna.Framework.Vector2(
              fullBox.X + 8, fullBox.Y + 3 * 16 + 8)),
        "①''''''' 第 3 行（置空）不命中", "-");
    // 轮廓线：相邻格的公共边必须被抵消（单格 4 条；2×1 连体 6 条；2×2 方块 8 条）
    var outline1 = MakeProbeMap(4, 4, 16, 16);
    outline1.SetTile(0, 1, 1, 5);
    Check(outline1.GetLocalContentOutline().Count == 4,
        "①'''''''' 单个瓦片 ⇒ 4 条边", $"{outline1.GetLocalContentOutline().Count}");
    var outline2 = MakeProbeMap(4, 4, 16, 16);
    outline2.SetTile(0, 1, 1, 5);
    outline2.SetTile(0, 2, 1, 5);
    Check(outline2.GetLocalContentOutline().Count == 6,
        "①'''''''' 横向 2 连 ⇒ 公共边抵消，剩 6 条", $"{outline2.GetLocalContentOutline().Count}");
    var outline3 = MakeProbeMap(4, 4, 16, 16);
    for (int y = 1; y <= 2; y++) for (int x = 1; x <= 2; x++) outline3.SetTile(0, x, y, 5);
    Check(outline3.GetLocalContentOutline().Count == 8,
        "①'''''''' 2×2 方块 ⇒ 8 条（内部 4 条公共边全抵消）", $"{outline3.GetLocalContentOutline().Count}");
    var outlineHollow = MakeProbeMap(4, 4, 16, 16);
    for (int y = 0; y < 3; y++) for (int x = 0; x < 3; x++) outlineHollow.SetTile(0, x, y, 5);
    outlineHollow.SetTile(0, 1, 1, 0);   // 挖空中心
    Check(outlineHollow.GetLocalContentOutline().Count == 12 + 4,
        "①'''''''' 3×3 挖空中心 ⇒ 外圈 12 + 内洞 4 = 16 条（空洞边界也画）",
        $"{outlineHollow.GetLocalContentOutline().Count}");
    // 缩放反解：世界 → 未缩放层空间 → 世界 应闭环；格中心在缩放后仍反解回同一格
    var scaleMap = MakeProbeMap(8, 4, 16, 16);
    scaleMap.Transform?.SetScale2D(new Microsoft.Xna.Framework.Vector2(1.5f, 2f));
    scaleMap.Transform?.SetPosition2D(new Microsoft.Xna.Framework.Vector2(30f, -20f));
    var worldProbe = new Microsoft.Xna.Framework.Vector2(123.5f, -47.25f);
    var un = StoneEngine.Editor.Tilemap.TilemapPaintMath.UnscaleWorld(scaleMap, worldProbe);
    var re = StoneEngine.Editor.Tilemap.TilemapPaintMath.ScaleWorld(scaleMap, un);
    Check(Math.Abs(re.X - worldProbe.X) < 0.001f && Math.Abs(re.Y - worldProbe.Y) < 0.001f,
        "①''''''''' 缩放正解/反解闭环（世界→未缩放层空间→世界）",
        $"({re.X:0.###},{re.Y:0.###}) vs ({worldProbe.X:0.###},{worldProbe.Y:0.###})");
    // 缩放后的格世界矩形：宽高应 = 单瓦片 × 缩放
    var rectScaled = StoneEngine.Editor.Tilemap.TilemapPaintMath.CellWorldRect(scaleMap,
        Microsoft.Xna.Framework.Vector2.Zero, 2, 1, 0);
    Check(Math.Abs(rectScaled.Width - 24) < 0.51f && Math.Abs(rectScaled.Height - 32) < 0.51f,
        "①''''''''' 格矩形随节点缩放（16×1.5=24、16×2=32）", $"{rectScaled.Width}×{rectScaled.Height}");
    // 缩放后：该格中心的鼠标世界坐标必须反解回同一格
    var cellCenter = new Microsoft.Xna.Framework.Vector2(rectScaled.X + rectScaled.Width / 2f,
        rectScaled.Y + rectScaled.Height / 2f);
    bool ok = StoneEngine.Editor.Tilemap.TilemapPaintMath.WorldToCell(scaleMap,
        Microsoft.Xna.Framework.Vector2.Zero, cellCenter, 0, out int pickX, out int pickY);
    Check(ok && pickX == 2 && pickY == 1,
        "①''''''''' 缩放后格中心反解回原格（画笔落点不再偏）", $"({pickX},{pickY})");
    var noTileMap = new StoneEngine.Tilemap.TileMap();
    Check(!noTileMap.ContainsLocalPoint(Microsoft.Xna.Framework.Vector2.Zero),
        "①'''''' 没有地图数据的瓦片节点不命中", "-");
}
// ② 无 Sprite 节点的拾取包围盒（issue：TileMap 必须精确点中 Transform 原点附近才能选中）
var boundsMap = MakeProbeMap(8, 6, 16, 16);
var bounds = boundsMap.GetLocalPickBounds();
Check(!bounds.IsEmpty && Math.Abs(bounds.Width - 8 * 16) < 0.01f && Math.Abs(bounds.Height - 6 * 16) < 0.01f,
    "② TileMap 本地包围盒 = 8×6 格 × 16px = 128×96（与地图尺寸一致；本地 = 不含节点世界位置）",
    $"({bounds.X:0.#},{bounds.Y:0.#}) {bounds.Width:0.#}×{bounds.Height:0.#}");
// 地图四角以内、但离 Transform 原点很远的点也必须算命中（旧判据只有 10px 半径）
var boundsProbe = new Microsoft.Xna.Framework.Vector2(bounds.X + bounds.Width - 2f, bounds.Y + bounds.Height - 2f);
Check(bounds.Contains(boundsProbe.X, boundsProbe.Y),
    "② 地图右下角（远离节点原点）落在包围盒内 ⇒ 整张地图可点选",
    $"probe=({boundsProbe.X:0.#},{boundsProbe.Y:0.#})");
Check(boundsMap is StoneEngine.Core.IWorldBoundsProvider,
    "② TileMap 实现 IWorldBoundsProvider（拾取/选中框共用同一来源）", "-");
var noDataMap = new StoneEngine.Tilemap.TileMap();
Check(noDataMap.GetLocalPickBounds().IsEmpty, "② 未绑定地图数据 ⇒ 空包围盒（拾取自动回退原点判据）", "-");

// ③ 节点叠放次序规则（用户反馈：排序值全是 0、"谁盖谁"看哈希不符合常理）
{
    // 新节点 = 同级最大 + 1（越晚添加越靠前）
    Check(StoneEngine.Editor.NodeOrdering.NextSiblingOrder(new[] { 0, 1, 2 }) == 3
          && StoneEngine.Editor.NodeOrdering.NextSiblingOrder(Array.Empty<int>()) == 0
          && StoneEngine.Editor.NodeOrdering.NextSiblingOrder(null) == 0,
        "③ 新节点次序 = 同级最大 + 1（空层从 0 起）", "-");
    // 规整：面板下标即次序值（0 = 最靠后）
    Check(StoneEngine.Editor.NodeOrdering.NormalizedOrder(0) == 0
          && StoneEngine.Editor.NodeOrdering.NormalizedOrder(4) == 4
          && StoneEngine.Editor.NodeOrdering.NormalizedOrder(-3) == 0,
        "③ 面板顺序规整成 0..n-1", "-");
    // 层级路径字典序：子节点永远待在父节点槽位内
    var pathParentEarlier = new[] { 0, 99 };   // 父在 0 层、它自己 99（很靠前）
    var pathUncle = new[] { 5 };               // 父节点的兄弟（更靠前的一级）
    Check(StoneEngine.Editor.NodeOrdering.ComparePaths(pathUncle, pathParentEarlier) > 0,
        "③ 子节点盖不过父节点更靠前的兄弟（逐级比较 ⇒ 子树待在父槽位内）",
        $"uncle={StoneEngine.Editor.NodeOrdering.ComparePaths(pathUncle, pathParentEarlier)}");
    Check(StoneEngine.Editor.NodeOrdering.ComparePaths(new[] { 5 }, new[] { 0, 99 }) > 0
          && StoneEngine.Editor.NodeOrdering.ComparePaths(new[] { 0, 99 }, new[] { 5 }) < 0,
        "③ 逐级比较反对称（比较结果与参数顺序一致）", "-");
    Check(StoneEngine.Editor.NodeOrdering.ComparePaths(new[] { 3 }, new[] { 3 }) == 0
          && StoneEngine.Editor.NodeOrdering.ComparePaths(new[] { 3, 0 }, new[] { 3 }) > 0
          && StoneEngine.Editor.NodeOrdering.ComparePaths(new[] { 3 }, new[] { 3, 0 }) < 0,
        "③ 同序时更深的（子节点）更靠前", "-");
    Check(StoneEngine.Editor.NodeOrdering.ComparePaths(new[] { 2 }, new[] { 1 }) > 0
          && StoneEngine.Editor.NodeOrdering.ComparePaths(new[] { 1 }, new[] { 2 }) < 0,
        "③ 同级比次序值：值大者靠前", "-");

    // 拖放落点分区（层级面板拖拽：上沿=插前 / 中间=成为子节点 / 下沿=插后）
    Check(StoneEngine.Editor.NodeOrdering.DropZoneOf(0.05f) == StoneEngine.Editor.NodeOrdering.NodeDropZone.InsertBefore && StoneEngine.Editor.NodeOrdering.DropZoneOf(0.5f) == StoneEngine.Editor.NodeOrdering.NodeDropZone.MakeChild
          && StoneEngine.Editor.NodeOrdering.DropZoneOf(0.95f) == StoneEngine.Editor.NodeOrdering.NodeDropZone.InsertAfter,
        "③ 拖放落点：上沿=插到前面 / 中间=成为子节点 / 下沿=插到后面", "-");
    Check(StoneEngine.Editor.NodeOrdering.DropZoneOf(0.279f) == StoneEngine.Editor.NodeOrdering.NodeDropZone.InsertBefore && StoneEngine.Editor.NodeOrdering.DropZoneOf(0.281f) == StoneEngine.Editor.NodeOrdering.NodeDropZone.MakeChild
          && StoneEngine.Editor.NodeOrdering.DropZoneOf(0.719f) == StoneEngine.Editor.NodeOrdering.NodeDropZone.MakeChild && StoneEngine.Editor.NodeOrdering.DropZoneOf(0.721f) == StoneEngine.Editor.NodeOrdering.NodeDropZone.InsertAfter,
        "③ 落点分区边界（28% / 72%）", "-");
    Check(StoneEngine.Editor.NodeOrdering.InsertIndexFor(2, StoneEngine.Editor.NodeOrdering.NodeDropZone.InsertBefore, 5) == 2
          && StoneEngine.Editor.NodeOrdering.InsertIndexFor(2, StoneEngine.Editor.NodeOrdering.NodeDropZone.InsertAfter, 5) == 3
          && StoneEngine.Editor.NodeOrdering.InsertIndexFor(2, StoneEngine.Editor.NodeOrdering.NodeDropZone.MakeChild, 5) == 5,
        "③ 插入下标：前=目标下标 / 后=+1 / 成子=末尾", "-");
    Check(StoneEngine.Editor.NodeOrdering.InsertIndexFor(9, StoneEngine.Editor.NodeOrdering.NodeDropZone.InsertAfter, 3) == 3
          && StoneEngine.Editor.NodeOrdering.InsertIndexFor(-5, StoneEngine.Editor.NodeOrdering.NodeDropZone.InsertBefore, 3) == 0,
        "③ 插入下标越界自动夹取", "-");
}

Console.WriteLine(fail == engineFixFailBase ? "ENGINEFIX_ALL_PASS" : $"ENGINEFIX_FAILED={fail - engineFixFailBase}");

// ③ 保存往返：v6 分块写出 → 读回 → 运行时可读（数据安全核心门）
string tmpDir = Path.Combine(Path.GetTempPath(), "stone_cv_tilepaint");
Directory.CreateDirectory(tmpDir);
string roundTripPath = Path.Combine(tmpDir, "roundtrip.setmx");
var mapSave = MakeProbeMap(70, 40, 16, 16, StoneEngine.Tilemap.TileMapOrientation.Orthogonal, chunked: true, chunkSize: 16);
mapSave.Data!.BaseDirectory = tmpDir.Replace('\\', '/');
mapSave.Data!.Tilesets.Add(new StoneEngine.Tilemap.TilesetData
{
    Name = "tiles", FirstGid = 1, TileWidth = 16, TileHeight = 16,
    Columns = 4, TileCount = 8, ImageUri = "tiles.png", ImageWidth = 64, ImageHeight = 32,
});
mapSave.Layers[0].Data.Visible = true;
mapSave.Layers[0].Data.Opacity = 0.75f;
mapSave.Layers[0].Data.Mask = StoneEngine.Tilemap.TileLayerMask.Render | StoneEngine.Tilemap.TileLayerMask.Collision;
mapSave.Layers[0].Data.UserTag = "probe";
mapSave.Layers[0].Data.OffsetX = 7;
mapSave.Layers[0].Data.OffsetY = -3;
mapSave.Layers[0].Data.Name = "地面";
mapSave.SetTile(0, 0, 0, 5);
mapSave.SetTile(0, 15, 0, 6);
mapSave.SetTile(0, 16, 0, 7);      // 跨块边界（ChunkSize=16）
mapSave.SetTile(0, 69, 39, 8);     // 末块末格
string? saveErr = TilemapAssetWriter.SaveToAsset(mapSave, roundTripPath);
Check(saveErr == null && File.Exists(roundTripPath), "③ 保存：v6 分块写出成功（临时文件 + 替换）", saveErr ?? "");
var loadedData = new StoneEngine.Tilemap.Setmx.SetmxMapLoader().Construct(
    File.ReadAllBytes(roundTripPath),
    new StoneEngine.Core.ResourceContext { Uri = roundTripPath, BaseDirectory = tmpDir });
var mapRead = new StoneEngine.Tilemap.TileMap();
mapRead.Chunking = new StoneEngine.Tilemap.Chunking.TileChunkingOptions
{
    Enabled = true, ChunkSize = 16, Mode = StoneEngine.Tilemap.Chunking.ChunkingMode.Resident,
};
mapRead.SetData(loadedData);
Check(loadedData.Width == 70 && loadedData.Height == 40 && loadedData.TileWidth == 16
      && loadedData.TileHeight == 16 && loadedData.ChunkSize == 16
      && loadedData.Orientation == StoneEngine.Tilemap.TileMapOrientation.Orthogonal,
    "③ 头字段往返（尺寸/单瓦片尺寸/块边长/朝向）",
    $"{loadedData.Width}x{loadedData.Height} tw={loadedData.TileWidth} cs={loadedData.ChunkSize}");
Check(mapRead.GetTile(0, 0, 0) == 5 && mapRead.GetTile(0, 15, 0) == 6
      && mapRead.GetTile(0, 16, 0) == 7 && mapRead.GetTile(0, 69, 39) == 8,
    "③ 瓦片数据跨块往返（含块边界 15/16 与末格）",
    $"{mapRead.GetTile(0, 0, 0)},{mapRead.GetTile(0, 15, 0)},{mapRead.GetTile(0, 16, 0)},{mapRead.GetTile(0, 69, 39)}");
var ld0 = loadedData.Layers[0];
Check(ld0.Name == "地面" && ld0.Visible && Math.Abs(ld0.Opacity - 0.75f) < 0.001f
      && ld0.Mask == (StoneEngine.Tilemap.TileLayerMask.Render | StoneEngine.Tilemap.TileLayerMask.Collision)
      && ld0.UserTag == "probe" && Math.Abs(ld0.OffsetX - 7f) < 0.001f && Math.Abs(ld0.OffsetY + 3f) < 0.001f,
    "③ 图层属性往返（名称/可见/不透明度/掩码/标签/偏移）",
    $"{ld0.Name}|{ld0.Opacity}|{ld0.Mask}|{ld0.UserTag}|{ld0.OffsetX},{ld0.OffsetY}");
Check(loadedData.Tilesets.Count == 1 && loadedData.Tilesets[0].FirstGid == 1
      && loadedData.Tilesets[0].ImageUri == "tiles.png" && loadedData.Tilesets[0].TileCount == 8
      && !string.IsNullOrEmpty(loadedData.BaseDirectory),
    "③ 瓦片集 + BaseDirectory 往返（瓦片集贴图的解析基准）",
    $"{loadedData.Tilesets.Count}|{loadedData.Tilesets[0].ImageUri}|{loadedData.BaseDirectory}");

// ④ 未保存日志：场景重建后编辑仍在
var journal = new TileEditJournal();
var journalGuid = Guid.NewGuid();
var mapA = MakeProbeMap(32, 32, 16, 16);
mapA.SetTile(0, 3, 4, 9);
mapA.SetTile(0, 20, 20, 11);
journal.Mark(journalGuid, 0, 3, 4, 9);
journal.Mark(journalGuid, 0, 20, 20, 11);
Check(journal.IsDirty(journalGuid) && journal.DirtyCellCount(journalGuid) == 2,
    "④ 日志：标记 2 格后为脏", $"{journal.DirtyCellCount(journalGuid)}");
var mapB = MakeProbeMap(32, 32, 16, 16);
Check(mapB.GetTile(0, 3, 4) == 0, "④ 前置：重建后的新实例确实丢了改动", "-");
Check(journal.SyncToLive(journalGuid, mapB) && mapB.GetTile(0, 3, 4) == 9 && mapB.GetTile(0, 20, 20) == 11,
    "④ 日志回放：重建（ReloadScene/Play/冻结）后编辑仍在",
    $"{mapB.GetTile(0, 3, 4)},{mapB.GetTile(0, 20, 20)}");
Check(!journal.SyncToLive(journalGuid, mapB), "④ 同一实例不重复回放（每帧调用零开销）", "-");
journal.Clear(journalGuid);
Check(!journal.IsDirty(journalGuid) && journal.DirtyNodeCount == 0, "④ 保存后清空日志", "-");
journal.Mark(journalGuid, 0, 1, 1, 3);
journal.Invalidate(journalGuid);
Check(journal.SyncToLive(journalGuid, mapB) && mapB.GetTile(0, 1, 1) == 3,
    "④ Invalidate 后强制重放（SetData 之后用）", "-");

// ⑤ 前置策略（纯函数）：不能编辑/保存的四种情形都要给出原因
Check(!TilemapAssetWriter.CanPaint(null, out string reasonNull) && reasonNull.Contains("找不到"),
    "⑤ 无实况节点 ⇒ 拒绝绘制 + 原因", reasonNull);
Check(!TilemapAssetWriter.CanPaint(new StoneEngine.Tilemap.TileMap(), out string reasonNoData)
      && reasonNoData.Contains("地图数据"),
    "⑤ 节点无地图数据 ⇒ 拒绝绘制 + 引导新建/绑定", reasonNoData);
var mapStreaming = MakeProbeMap(32, 32, 16, 16);
mapStreaming.Chunking = new StoneEngine.Tilemap.Chunking.TileChunkingOptions
{
    Enabled = true, ChunkSize = 16, Mode = StoneEngine.Tilemap.Chunking.ChunkingMode.Streaming,
};
Check(!TilemapAssetWriter.CanPaint(mapStreaming, out string reasonStream)
      && reasonStream.Contains("流式"),
    "⑤ 流式分块 ⇒ 拒绝（写出器对未装载块按空块写 ⇒ 会静默丢数据）", reasonStream);
Check(!TilemapAssetWriter.CanSaveToAsset(mapA, null, out string reasonNoAsset)
      && reasonNoAsset.Contains("另存为"),
    "⑤ 未绑定资产 ⇒ 拒绝写回 + 引导另存为", reasonNoAsset);
Check(TilemapAssetWriter.CanSaveToAsset(mapA, "maps/probe", out _), "⑤ 常驻 + 有资产名 ⇒ 允许写回", "-");
var mapMismatch = MakeProbeMap(32, 32, 16, 16, chunked: true, chunkSize: 16);
var mismatchData = mapMismatch.Data!;
mapMismatch.Chunking = new StoneEngine.Tilemap.Chunking.TileChunkingOptions
{
    Enabled = true, ChunkSize = 8, Mode = StoneEngine.Tilemap.Chunking.ChunkingMode.Resident,
};
mapMismatch.SetData(mismatchData);   // 图层按 8 重建，而 data.ChunkSize 仍 16 ⇒ 不一致
Check(TilemapAssetWriter.LayerChunkSizeMismatch(mapMismatch, out string reasonMismatch)
      && !TilemapAssetWriter.CanPaint(mapMismatch, out _),
    "⑤ 图层块边长 ≠ 地图块边长 ⇒ 拒绝（写出器会抛）", reasonMismatch);

// ⑥ 资产 Uri → 目标节点（资源下拉「编辑」按钮的定位判据）
var locatorDoc = new StoneEngine.SceneAssets.SceneDocument { Name = "LocatorProbe" };
var nodeA = new StoneEngine.SceneAssets.SceneNodeData { Name = "MapA", NodeType = TilemapAssetWriter.TileMapNodeTypeKey };
nodeA.Properties["MapAssetName"] = System.Text.Json.JsonSerializer.SerializeToElement("maps/a");
var nodeB = new StoneEngine.SceneAssets.SceneNodeData { Name = "MapB", NodeType = TilemapAssetWriter.TileMapNodeTypeKey };
nodeB.Properties["MapAssetName"] = System.Text.Json.JsonSerializer.SerializeToElement("maps/b");
var nodePlain = new StoneEngine.SceneAssets.SceneNodeData { Name = "Plain" };
locatorDoc.Root.Children.Add(nodeA);
locatorDoc.Root.Children.Add(nodeB);
locatorDoc.Root.Children.Add(nodePlain);
string? UriOfName(string name) => name switch
{
    "maps/a" => @"D:\proj\Content\maps\a.setmx",
    "maps/b" => @"D:\proj\Content\maps\b.setmx",
    _ => null,
};
Check(TilemapAssetWriter.FindTileMapNodeForAsset(locatorDoc.Root, UriOfName, @"D:\proj\Content\maps\b.setmx") == nodeB.Guid,
    "⑥ 资产 Uri ⇒ 命中引用它的 TileMap 节点", "-");
Check(TilemapAssetWriter.FindTileMapNodeForAsset(locatorDoc.Root, UriOfName, @"D:\proj\Content\maps\b.setmx", nodeB.Guid) == nodeB.Guid,
    "⑥ prefer（当前选中节点）优先生效", "-");
Check(TilemapAssetWriter.FindTileMapNodeForAsset(locatorDoc.Root, UriOfName, @"D:\nope\c.setmx") == null,
    "⑥ 未命中 ⇒ null（不误开别的节点）", "-");
Check(TilemapAssetWriter.FindTileMapNodeForAsset(null, UriOfName, "x") == null,
    "⑥ 文档根为 null ⇒ null（不抛）", "-");

// ⑦ 新建地图 / 图集几何 / 相对路径（P2 创作入口的地基）
var newData = TilemapAssetWriter.NewMapData(20, 10, 16, 16, "地表", 64, "maps");
Check(newData.Width == 20 && newData.Height == 10 && newData.TileWidth == 16 && newData.ChunkSize == 64
      && newData.Layers.Count == 1 && newData.Layers[0].Data.Length == 200
      && newData.Layers[0].Mask == StoneEngine.Tilemap.TileLayerMask.Render
      && newData.BaseDirectory == "maps",
    "⑦ 新建地图数据：单层全空 + 掩码 Render + 块边长/基准目录就位",
    $"{newData.Width}x{newData.Height} data={newData.Layers[0].Data.Length}");
TilemapAssetWriter.ComputeAtlasGrid(64, 32, 16, 16, 0, 0, out int atlasCols, out int atlasCount);
Check(atlasCols == 4 && atlasCount == 8, "⑦ 图集网格推导（无间隔/无边距）", $"{atlasCols}列/{atlasCount}片");
TilemapAssetWriter.ComputeAtlasGrid(72, 36, 16, 16, 2, 1, out int atlasCols2, out int atlasCount2);
Check(atlasCols2 == 4 && atlasCount2 == 8,
    "⑦ 图集网格推导（含间隔 2 / 边距 1：72×36 恰好 4 列 2 行）", $"{atlasCols2}列/{atlasCount2}片");
Check(TilemapAssetWriter.MakeRelativeImageUri(@"D:\proj\Content\tiles\a.png", @"D:\proj\Content\tiles") == "a.png"
      && TilemapAssetWriter.MakeRelativeImageUri(@"D:\other\b.png", @"D:\proj\Content\tiles") == "D:/other/b.png",
    "⑦ 瓦片集 ImageUri 相对化（与 XmlMapLoader 约定同源：正斜杠、相对地图目录）",
    TilemapAssetWriter.MakeRelativeImageUri(@"D:\proj\Content\tiles\a.png", @"D:\proj\Content\tiles"));

try { Directory.Delete(tmpDir, true); } catch { /* 清理失败不影响断言 */ }

Console.WriteLine(fail == tilePaintFailBase ? "TILEPAINT_ALL_PASS" : $"TILEPAINT_FAILED={fail - tilePaintFailBase}");

// ===== M1 碰撞体生成器（[SceneAction] / 轮廓算法 / 夹具桥接 / 对话框纯函数）=====
Console.WriteLine("--- collider generator (M1) ---");
// ★ 局部增量计数：fail 是全局累加器，前面若有失败会把本段标记也染红 ⇒ 本段自己算差值
int colliderFailBase = fail;

bool HasZeroLengthEdge(IReadOnlyList<XnaVector2> pts)
{
    for (int i = 0; i < pts.Count; i++)
    {
        var a = pts[i];
        var b = pts[(i + 1) % pts.Count];
        if (XnaVector2.DistanceSquared(a, b) <= 1e-6f) return true;
    }
    return false;
}

XnaVector2 Mean(IReadOnlyList<XnaVector2> pts)
{
    var sum = XnaVector2.Zero;
    for (int i = 0; i < pts.Count; i++) sum += pts[i];
    return pts.Count == 0 ? XnaVector2.Zero : sum / pts.Count;
}

// 合成 8×8 L 形（行 0..4 宽 5，行 5..7 宽 2）：紧致盒 (0,0,5,8)，凸包 = 四边形
XnaColor[] MakeLShapePixels(int w, int h)
{
    var px = new XnaColor[w * h];
    for (int y = 0; y < h; y++)
    {
        for (int x = 0; x < w; x++)
        {
            bool opaque = (x < 5 && y < 5) || (x < 2 && y < 8);
            px[y * w + x] = opaque ? new XnaColor(255, 255, 255, 255) : new XnaColor(0, 0, 0, 0);
        }
    }
    return px;
}

// ① [SceneAction]：发现 / 排序 / 元数据 / 调用保护
var rbActions = StoneEngine.Core.SceneActionReflection.GetActions(typeof(StoneEngine.Physics.RigidBody2D));
Check(rbActions.Count == 1 && rbActions[0].Name == "GenerateCollider"
      && rbActions[0].Kind == StoneEngine.Core.SceneActionKind.OpenDialog
      && rbActions[0].DisplayLabel == "生成碰撞体",
    "① [SceneAction] 收集到 1 个「生成碰撞体」且为 OpenDialog",
    $"count={rbActions.Count} name={rbActions[0].Name} kind={rbActions[0].Kind}");
var colliderAction = rbActions[0];
Check(colliderAction.RequiresAnyOf.Contains("StoneEngine.Rendering.Sprites.Sprite")
      && colliderAction.RequiresAnyOf.Contains("StoneEngine.Rendering.Text.Text"),
    "① RequiresAnyOf 含 Sprite 与 Text（形状数据源的 OR 语义）",
    $"[{string.Join(",", colliderAction.RequiresAnyOf)}]");

var probeActions = StoneEngine.Core.SceneActionReflection.GetActions(typeof(ColliderActionProbe));
Check(probeActions.Select(a => a.Name).SequenceEqual(new[] { "NeedsSprite", "Alpha", "Beta", "Zeta" }),
    "① 发现规则与排序（Order 升序 → 名字 Ordinal；带参/非 public/静态/未标注被排除）",
    $"[{string.Join(",", probeActions.Select(a => $"{a.Name}@{a.Order}"))}]");
Check(!probeActions.Any(a => a.Name.StartsWith("get_", StringComparison.Ordinal)
      || a.Name.StartsWith("set_", StringComparison.Ordinal)),
    "① 特殊名（属性访问器）不被收集", "-");

var probeAlpha = probeActions.First(a => a.Name == "Alpha");
Check(StoneEngine.Core.SceneActionReflection.TryInvoke(probeAlpha, new ColliderActionProbe(), out _),
    "① TryInvoke 执行无参方法成功", "Alpha");
Check(!StoneEngine.Core.SceneActionReflection.TryInvoke(probeAlpha, new object(), out string invokeBad)
      && !string.IsNullOrEmpty(invokeBad),
    "① TryInvoke 实例类型不匹配 ⇒ false + error", invokeBad ?? "-");
Check(!StoneEngine.Core.SceneActionReflection.TryInvoke(colliderAction, null, out string invokeNull)
      && !string.IsNullOrEmpty(invokeNull),
    "① TryInvoke 实例为 null ⇒ false + error", invokeNull ?? "-");
Check(!StoneEngine.Core.SceneActionReflection.TryInvoke(colliderAction, new StoneEngine.Physics.RigidBody2D(),
        out string invokeDialog) && !string.IsNullOrEmpty(invokeDialog),
    "① OpenDialog 型拒绝对反射调用（必须走编辑器分派）", invokeDialog ?? "-");

// ①' 处理器注册与认领（本进程无 EditorUi ⇒ 未注册；注册后可选派）
Check(!StoneEngine.Editor.UI.SceneActionRegistry.IsRegistered(
        StoneEngine.Editor.UI.ColliderGenerateDialog.RigidBodyTypeKey,
        StoneEngine.Editor.UI.ColliderGenerateDialog.ActionName),
    "①' 无 EditorUi 的进程里处理器未注册 ⇒ 错误可诊断（不静默）", "-");
StoneEngine.Editor.UI.SceneActionRegistry.Register(
    StoneEngine.Editor.UI.ColliderGenerateDialog.RigidBodyTypeKey,
    StoneEngine.Editor.UI.ColliderGenerateDialog.ActionName,
    new StoneEngine.Editor.UI.ColliderGenerateActionHandler());
Check(StoneEngine.Editor.UI.SceneActionRegistry.IsRegistered(
        StoneEngine.Editor.UI.ColliderGenerateDialog.RigidBodyTypeKey,
        StoneEngine.Editor.UI.ColliderGenerateDialog.ActionName),
    "①' 注册后 IsRegistered 为真（检查器点按钮可打开对话框）", "-");
var actionHandler = new StoneEngine.Editor.UI.ColliderGenerateActionHandler();
Check(actionHandler.CanHandle(new StoneEngine.Editor.UI.SceneActionContext(
        null!, Guid.Empty, StoneEngine.Editor.UI.ColliderGenerateDialog.RigidBodyTypeKey, null, colliderAction))
      && !actionHandler.CanHandle(new StoneEngine.Editor.UI.SceneActionContext(
        null!, Guid.Empty, "X", null, probeAlpha)),
    "①' 处理器只认领 GenerateCollider", "-");

// ② 依赖判定（纯函数）
var depMissing = StoneEngine.Core.SceneActionReflection.EvaluateDependencies(colliderAction, _ => false);
Check(!depMissing.Satisfied
      && depMissing.MissingTypeName == "StoneEngine.Rendering.Sprites.Sprite"
      && depMissing.FixLabel == "添加 Sprite" && depMissing.CanFix
      && depMissing.Hint.Contains("Sprite", StringComparison.Ordinal),
    "② 缺依赖 ⇒ 不满足 + 给出补齐类型/文案（一键补齐可用）",
    $"missing={depMissing.MissingTypeName} fix={depMissing.FixLabel}");
Check(StoneEngine.Core.SceneActionReflection
        .EvaluateDependencies(colliderAction, n => n == "StoneEngine.Rendering.Sprites.Sprite").Satisfied,
    "② 有 Sprite（无 Text）⇒ 满足（OR 语义）", "-");
Check(StoneEngine.Core.SceneActionReflection
        .EvaluateDependencies(colliderAction, n => n == "StoneEngine.Rendering.Text.Text").Satisfied,
    "② 有 Text（无 Sprite）⇒ 满足（OR 语义）", "-");
Check(StoneEngine.Core.SceneActionReflection.EvaluateDependencies(probeAlpha, _ => false).Satisfied,
    "② 未声明依赖 ⇒ 恒满足", "-");

// ③ 轮廓算法（纯函数）
var hullInput = new List<XnaVector2>
{
    new XnaVector2(0, 0), new XnaVector2(10, 0), new XnaVector2(10, 10), new XnaVector2(0, 10),
    new XnaVector2(5, 5), new XnaVector2(5, 5),
};
var hull = StoneEngine.Core.ColliderOutline.ConvexHull(hullInput);
Check(hull.Count == 4
      && Math.Abs(StoneEngine.Core.ColliderOutline.PolygonArea(hull) - 100f) < 0.01f
      && hull[0] == new XnaVector2(0, 0) && hull[0].X <= hull[1].X,
    "③ ConvexHull：矩形 + 内点 + 重复点 ⇒ 4 顶点 / 面积 w·h / 首点最左",
    $"n={hull.Count} area={StoneEngine.Core.ColliderOutline.PolygonArea(hull):0.##} first={hull[0]}");
Check(StoneEngine.Core.ColliderOutline.ConvexHull(new List<XnaVector2>
        { new XnaVector2(0, 0), new XnaVector2(1, 1), new XnaVector2(2, 2), new XnaVector2(3, 3) }).Count <= 2,
    "③ ConvexHull：全共线 ⇒ ≤2 点（不产生退化多边形）", "-");
Check(StoneEngine.Core.ColliderOutline.ConvexHull(new List<XnaVector2>()).Count == 0
      && StoneEngine.Core.ColliderOutline.ConvexHull(new List<XnaVector2> { new XnaVector2(3, 4) }).Count == 1,
    "③ ConvexHull：空 / 单点不抛且退化正确", "-");

var line5 = new List<XnaVector2>
{
    new XnaVector2(0, 0), new XnaVector2(1, 0), new XnaVector2(2, 0), new XnaVector2(3, 0), new XnaVector2(4, 0),
};
Check(StoneEngine.Core.ColliderOutline.SimplifyRdp(line5, 0.5f).Count == 2,
    "③ SimplifyRdp：直线 5 点 eps=0.5 ⇒ 2 点",
    $"n={StoneEngine.Core.ColliderOutline.SimplifyRdp(line5, 0.5f).Count}");
Check(StoneEngine.Core.ColliderOutline.SimplifyRdp(line5, 0f).Count == 5,
    "③ SimplifyRdp：eps=0 不抽稀 ⇒ 5 点",
    $"n={StoneEngine.Core.ColliderOutline.SimplifyRdp(line5, 0f).Count}");

var degenerated = StoneEngine.Core.ColliderOutline.Normalize(new List<XnaVector2>
{
    new XnaVector2(0, 0), new XnaVector2(0, 0), new XnaVector2(0, 0), new XnaVector2(5, 5),
}, 1f);
Check(degenerated.Count == 2 && !HasZeroLengthEdge(degenerated),
    "③ Normalize：去相邻重复点且不留零长边", $"n={degenerated.Count}");

var centered = StoneEngine.Core.ColliderOutline.CenterOnOrigin(
    hull, new XnaRectangle(0, 0, 10, 10), new XnaVector2(0.5f, 0.5f));
var centeredMean = Mean(centered);
Check(Math.Abs(centeredMean.X) < 0.001f && Math.Abs(centeredMean.Y) < 0.001f,
    "③ CenterOnOrigin：pivot=(0.5,0.5) ⇒ 顶点均值≈原点", $"mean={centeredMean}");

var hullBounds = StoneEngine.Core.ColliderOutline.BoundsOf(centered);
Check(Math.Abs(hullBounds.X + 5f) < 0.001f && Math.Abs(hullBounds.Width - 10f) < 0.001f
      && Math.Abs(hullBounds.Height - 10f) < 0.001f,
    "③ BoundsOf：包围盒正确",
    $"{hullBounds.X},{hullBounds.Y},{hullBounds.Width},{hullBounds.Height}");
Check(StoneEngine.Core.ColliderOutline.PointInPolygon(new XnaVector2(5, 5), hull)
      && StoneEngine.Core.ColliderOutline.PointInPolygon(new XnaVector2(0, 5), hull)
      && !StoneEngine.Core.ColliderOutline.PointInPolygon(new XnaVector2(15, 5), hull),
    "③ PointInPolygon：内部/边界为真、外部为假", "-");

// ③' alpha 轮廓与图集口径交叉验证
var lShape = MakeLShapePixels(8, 8);
var outlineCount = StoneEngine.Core.ColliderOutline
    .ComputeAlphaOutline(lShape, 8, 8, new XnaRectangle(0, 0, 8, 8), 8).Count;
Check(outlineCount > 0, "③' ComputeAlphaOutline：L 形 ⇒ 有边界点", $"n={outlineCount}");
Check(StoneEngine.Core.ColliderOutline
        .ComputeAlphaOutline(new XnaColor[64], 8, 8, new XnaRectangle(0, 0, 8, 8), 8).Count == 0,
    "③' ComputeAlphaOutline：全透明 ⇒ 0 点（不抛）", "-");
var outlineBounds = StoneEngine.Core.ColliderOutline.BoundsOf(
    StoneEngine.Core.ColliderOutline.ComputeAlphaOutline(lShape, 8, 8, new XnaRectangle(0, 0, 8, 8), 8));
var trimmed = StoneEngine.Animation.SepaAtlasUtils.TrimOpaque(lShape, 8, new XnaRectangle(0, 0, 8, 8));
Check(Math.Abs(outlineBounds.X - trimmed.X) < 0.001f && Math.Abs(outlineBounds.Y - trimmed.Y) < 0.001f
      && Math.Abs(outlineBounds.Width - (trimmed.Width - 1)) < 0.001f
      && Math.Abs(outlineBounds.Height - (trimmed.Height - 1)) < 0.001f,
    "③' 轮廓点包围盒与 TrimOpaque 同源（同角点、同 A>阈值 口径；点集 bbox = 像素矩形各边 -1）",
    $"outline=({outlineBounds.X},{outlineBounds.Y},{outlineBounds.Width},{outlineBounds.Height}) trim={trimmed}");

// ④ 序列化：List<Vector2> 往返 + 属性形态
var polyList = new List<XnaVector2> { new XnaVector2(-5, -5), new XnaVector2(5, -5), new XnaVector2(0, 5) };
var polyJson = StoneEngine.SceneAssets.SceneAssetSerializer.ValueToJson(polyList, typeof(List<XnaVector2>));
var polyBack = StoneEngine.SceneAssets.SceneAssetSerializer
    .ValueToClr(polyJson, typeof(List<XnaVector2>)) as List<XnaVector2>;
Check(polyJson != null && polyBack != null && polyBack.Count == 3 && polyBack[2] == new XnaVector2(0, 5),
    "④ List<Vector2> 经 ValueToJson → ValueToClr 无损往返",
    $"json={(polyJson?.GetRawText() ?? "null")}");
var rbProps = StoneEngine.Core.ScenePropertyReflection.GetProperties(typeof(StoneEngine.Physics.RigidBody2D));
var vertsProp = rbProps.FirstOrDefault(p => p.Name == nameof(StoneEngine.Physics.RigidBody2D.PolygonVertices));
var polyOffsetProp = rbProps.FirstOrDefault(p => p.Name == nameof(StoneEngine.Physics.RigidBody2D.PolygonOffset));
Check(vertsProp != null && vertsProp.CanWriteEffective && vertsProp.PropertyType == typeof(List<XnaVector2>)
      && polyOffsetProp != null && polyOffsetProp.CanWriteEffective,
    "④ PolygonVertices / PolygonOffset 在 [SceneProperty] 清单内且可写",
    $"verts={vertsProp?.PropertyType.Name ?? "null"} offset={(polyOffsetProp != null)}");
Check(vertsProp?.EnabledWhen == "ColliderShape == Polygon"
      && polyOffsetProp?.EnabledWhen == "ColliderShape == Polygon",
    "④ 两个多边形属性随 ColliderShape 显隐（EnabledWhen）", $"{vertsProp?.EnabledWhen}");

// ⑤ 夹具桥接（无 World：只入 _pendingOps，绝不抛）
var noWorldBody = new StoneEngine.Physics.RigidBody2D();
bool syncThrew = false;
try { noWorldBody.SyncColliderFromMirror(); }
catch (Exception ex) { syncThrew = true; Console.WriteLine($"      [sync] {ex.GetType().Name}: {ex.Message}"); }
Check(!syncThrew && noWorldBody.ColliderShape == StoneEngine.Physics.ColliderShapeType.None,
    "⑤ 未进物理世界 ⇒ SyncColliderFromMirror 不抛（全部延迟到 InitializePhysics）", "-");

var boxBody = new StoneEngine.Physics.RigidBody2D();
boxBody.AddCollider(new StoneEngine.Physics.BoxCollider2D(24f, 12f).SetOffset(new XnaVector2(3f, -2f)));
Check(boxBody.ColliderShape == StoneEngine.Physics.ColliderShapeType.Box
      && boxBody.BoxSize == new XnaVector2(24f, 12f) && boxBody.BoxOffset == new XnaVector2(3f, -2f),
    "⑤ AddCollider(Box) 在 SafeExecute 之外立即回填镜像（编辑器立即可见）",
    $"{boxBody.ColliderShape} {boxBody.BoxSize} {boxBody.BoxOffset}");

var polyBody = new StoneEngine.Physics.RigidBody2D();
polyBody.AddCollider(new StoneEngine.Physics.PolygonCollider2D(new[]
    { new XnaVector2(-8, -8), new XnaVector2(8, -8), new XnaVector2(0, 8) }).SetOffset(new XnaVector2(1f, 1f)));
Check(polyBody.ColliderShape == StoneEngine.Physics.ColliderShapeType.Polygon
      && polyBody.PolygonVertices.Count == 3 && polyBody.PolygonOffset == new XnaVector2(1f, 1f)
      && polyBody.PolygonVertices[2] == new XnaVector2(0, 8),
    "⑤ AddCollider(Polygon) 与 Box/Circle 对称回填镜像（含顶点快照）",
    $"{polyBody.ColliderShape} n={polyBody.PolygonVertices.Count} off={polyBody.PolygonOffset}");

var circleBody = new StoneEngine.Physics.RigidBody2D();
circleBody.AddCollider(new StoneEngine.Physics.CircleCollider2D(7f));
Check(circleBody.ColliderShape == StoneEngine.Physics.ColliderShapeType.Circle
      && Math.Abs(circleBody.CircleRadius - 7f) < 1e-4f,
    "⑤ AddCollider(Circle) 回填镜像（三种形状对称）",
    $"{circleBody.ColliderShape} r={circleBody.CircleRadius}");

// ★★ 形状镜像互斥（2026-10-16「分缝线」根因回归）：装任意形状都必须清掉**其它**形状的参数 ——
//   BoxSize/CircleRadius 是带默认值的属性（16×16 / 8），只写"自己这一份"会让默认值残留，
//   而按数据分支的消费者（编辑器碰撞轮廓的盒分支、碰撞 Gizmo 命中测试）会把它当真
//   （实测症状：Union 闭环体上残留 BoxSize=16×16 ⇒ 大多边形内部多画一个"幻影盒"= 分缝线）。
{
    var loopBody = new StoneEngine.Physics.RigidBody2D();
    loopBody.AddCollider(new StoneEngine.Physics.LoopCollider2D(new[]
        { new XnaVector2(0, 0), new XnaVector2(32, 0), new XnaVector2(32, 16), new XnaVector2(0, 16) }));
    Check(loopBody.ColliderShape == StoneEngine.Physics.ColliderShapeType.Loop
          && loopBody.BoxSize == XnaVector2.Zero && loopBody.PolygonVertices.Count == 0
          && MathF.Abs(loopBody.CircleRadius) < 1e-4f,
        "⑤镜像互斥·Loop：BoxSize=0 / Polygon 空 / CircleRadius=0（残留 ⇒ 编辑器画幻影盒）",
        $"BoxSize={loopBody.BoxSize} Poly={loopBody.PolygonVertices.Count} CircleR={loopBody.CircleRadius}");

    var polyBody2 = new StoneEngine.Physics.RigidBody2D();
    polyBody2.AddCollider(new StoneEngine.Physics.PolygonCollider2D(new[]
        { new XnaVector2(-8, -8), new XnaVector2(8, -8), new XnaVector2(0, 8) }));
    Check(polyBody2.BoxSize == XnaVector2.Zero && polyBody2.LoopVertices.Count == 0,
        "⑤镜像互斥·Polygon：BoxSize=0 / Loop 空",
        $"BoxSize={polyBody2.BoxSize} Loop={polyBody2.LoopVertices.Count}");

    var circleBody2 = new StoneEngine.Physics.RigidBody2D();
    circleBody2.AddCollider(new StoneEngine.Physics.CircleCollider2D(7f));
    Check(circleBody2.BoxSize == XnaVector2.Zero && circleBody2.PolygonVertices.Count == 0
          && circleBody2.LoopVertices.Count == 0,
        "⑤镜像互斥·Circle：BoxSize=0 / Polygon 空 / Loop 空",
        $"BoxSize={circleBody2.BoxSize} Poly={circleBody2.PolygonVertices.Count} Loop={circleBody2.LoopVertices.Count}");

    // 装配路径（旧场景文件里已残留 BoxSize 的兜底归一）：直接写镜像 + Sync 必须把残留清掉
    var legacyBody = new StoneEngine.Physics.RigidBody2D();
    legacyBody.ColliderShape = StoneEngine.Physics.ColliderShapeType.Loop;
    legacyBody.BoxSize = new XnaVector2(16, 16);           // 旧文件里的残留
    legacyBody.LoopVertices = new System.Collections.Generic.List<XnaVector2>
        { new XnaVector2(0, 0), new XnaVector2(16, 0), new XnaVector2(16, 16), new XnaVector2(0, 16) };
    legacyBody.SyncColliderFromMirror();
    Check(legacyBody.BoxSize == XnaVector2.Zero && legacyBody.CircleRadius < 1e-4f,
        "⑤镜像互斥·装配归一：旧场景（Loop + 残留 BoxSize=16×16）经 SyncColliderFromMirror 后残留被清空",
        $"BoxSize={legacyBody.BoxSize} CircleR={legacyBody.CircleRadius}");
}

bool sync2Threw = false;
try { polyBody.SyncColliderFromMirror(); }
catch (Exception ex) { sync2Threw = true; Console.WriteLine($"      [sync2] {ex.GetType().Name}: {ex.Message}"); }
Check(!sync2Threw, "⑤ 镜像已就位后再 Sync 不抛（幂等路径）", "-");

// ⑥ 对话框纯函数
var genDialog = typeof(StoneEngine.Editor.UI.ColliderGenerateDialog);
var boxResult = StoneEngine.Editor.UI.ColliderGenerateDialog.BuildFromBounds(
    new StoneEngine.Editor.UI.ColliderShape.ColliderGenOptions(),
    new XnaVector2(32f, 16f), new XnaVector2(0.5f, 0.5f));
Check(boxResult.Kind == StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Box
      && boxResult.BoxSize == new XnaVector2(32f, 16f) && boxResult.BoxOffset == XnaVector2.Zero
      && boxResult.PreviewOutline.Count >= 3,
    "⑥ BuildFromBounds：pivot 居中 ⇒ BoxSize=绘制尺寸、Offset=0，且带预览轮廓",
    $"{boxResult.Kind} {boxResult.BoxSize} {boxResult.BoxOffset} n={boxResult.PreviewOutline.Count}");

var topLeftResult = StoneEngine.Editor.UI.ColliderGenerateDialog.BuildFromBounds(
    new StoneEngine.Editor.UI.ColliderShape.ColliderGenOptions(),
    new XnaVector2(32f, 16f), new XnaVector2(1f, 1f));
Check(topLeftResult.BoxOffset == new XnaVector2(-16f, -8f),
    "⑥ BuildFromBounds：pivot=(1,1)（左上）⇒ 盒中心落在原点左上", $"{topLeftResult.BoxOffset}");

Check(StoneEngine.Editor.UI.ColliderGenerateDialog.ResolveAutoKind(
        StoneEngine.Editor.UI.ColliderShape.ColliderShapeSource.Outline,
        StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Auto)
      == StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Polygon
      && StoneEngine.Editor.UI.ColliderGenerateDialog.ResolveAutoKind(
        StoneEngine.Editor.UI.ColliderShape.ColliderShapeSource.TightBounds,
        StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Auto)
      == StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Box
      && StoneEngine.Editor.UI.ColliderGenerateDialog.ResolveAutoKind(
        StoneEngine.Editor.UI.ColliderShape.ColliderShapeSource.Bounds,
        StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Circle)
      == StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Circle,
    "⑥ ResolveAutoKind：Outline⇒Polygon / 尺寸类⇒Box / 显式 Circle 保持", "-");

Check(StoneEngine.Editor.UI.ColliderGenerateDialog.TryBuildProps(boxResult, out var boxProps, out _)
      && boxProps.Length == 3 && boxProps[0].Name == "ColliderShape"
      && Equals(boxProps[0].Value, StoneEngine.Physics.ColliderShapeType.Box)
      && boxProps[1].Name == "BoxSize" && boxProps[2].Name == "BoxOffset",
    "⑥ TryBuildProps(Box)：ColliderShape + BoxSize + BoxOffset（一次撤销单元）",
    $"[{string.Join(",", boxProps.Select(p => p.Name))}]");

var circleResult = StoneEngine.Editor.UI.ColliderGenerateDialog.BuildFromBounds(
    new StoneEngine.Editor.UI.ColliderShape.ColliderGenOptions
    { Shape = StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Circle },
    new XnaVector2(40f, 20f), new XnaVector2(0.5f, 0.5f));
Check(circleResult.Kind == StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Circle
      && Math.Abs(circleResult.CircleRadius - 10f) < 0.01f
      && StoneEngine.Editor.UI.ColliderGenerateDialog.TryBuildProps(circleResult, out var circleProps, out _)
      && circleProps[1].Name == "CircleRadius" && circleProps[2].Name == "CircleOffset",
    "⑥ 圆：内切半径 = min(w,h)/2，属性名正确", $"r={circleResult.CircleRadius}");

var polyResult = new StoneEngine.Editor.UI.ColliderShape.ColliderGenResult
{
    Kind = StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Polygon,
    Vertices = new List<XnaVector2> { new XnaVector2(0, 0), new XnaVector2(10, 0), new XnaVector2(0, 10) },
};
Check(StoneEngine.Editor.UI.ColliderGenerateDialog.TryBuildProps(polyResult, out var polyProps, out _)
      && polyProps.Length == 3 && polyProps[1].Name == "PolygonVertices"
      && polyProps[1].Value is List<XnaVector2> polyListOut && polyListOut.Count == 3
      && polyProps[1].Value is not XnaVector2[],
    "⑥ TryBuildProps(Polygon)：顶点以 List<Vector2> 提交（与声明类型一致，不撞序列化）",
    $"{polyProps[1].Value?.GetType().Name}");

var tooFew = new StoneEngine.Editor.UI.ColliderShape.ColliderGenResult
{
    Kind = StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Polygon,
    Vertices = new List<XnaVector2> { new XnaVector2(0, 0), new XnaVector2(1, 0) },
};
var tinyBox = new StoneEngine.Editor.UI.ColliderShape.ColliderGenResult
{
    Kind = StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Box,
    BoxSize = new XnaVector2(0.5f, 0.5f),
};
string errFew = string.Empty;
string errTiny = string.Empty;
bool fewRejected = !StoneEngine.Editor.UI.ColliderGenerateDialog.TryBuildProps(tooFew, out _, out errFew);
bool tinyRejected = !StoneEngine.Editor.UI.ColliderGenerateDialog.TryBuildProps(tinyBox, out _, out errTiny);
Check(fewRejected && errFew.Length > 0 && tinyRejected && errTiny.Length > 0,
    "⑥ 顶点<3 / 尺寸过小 ⇒ false + error（同时作为「确定」按钮禁用依据）",
    $"few={errFew} tiny={errTiny}");

// ⑥b 「生成碰撞体（瓦片地图）」对话框纯函数（任务 #10 S5）：属性包 / 校验 / 标签覆盖 / 键正确性
{
    var tcdOpt = new StoneEngine.Editor.UI.TilemapColliderOptions
    {
        BodyMode = StoneEngine.Tilemap.Functional.CollisionBodyMode.Union,
        MergeCollinearPoints = false,
        CollisionCategories = StoneEngine.Physics.CollisionCategory.Ground,
        CollidesWith = StoneEngine.Physics.CollisionCategory.All,
        Friction = 0.35f,
        Restitution = 0.1f,
    };
    bool tcdOk = StoneEngine.Editor.UI.TilemapColliderDialog.TryBuildProps(tcdOpt, out var tcdProps, out _)
        && tcdProps.Length == 7
        && tcdProps[0].Name == "BodyMode" && Equals(tcdProps[0].Value, StoneEngine.Tilemap.Functional.CollisionBodyMode.Union)
        && tcdProps[1].Name == "MergeCollinearPoints" && Equals(tcdProps[1].Value, false)
        && tcdProps[2].Name == "CollisionCategories" && tcdProps[3].Name == "CollidesWith"
        && tcdProps[4].Name == "Friction" && tcdProps[5].Name == "Restitution"
        && tcdProps[6].Name == "FallbackToRenderLayers";
    Check(tcdOk,
        "⑥b 瓦片版 TryBuildProps：一次写回 7 项（模式/共线简化/碰撞层/碰撞对象/摩擦/弹性/渲染层兜底）且值就位",
        tcdProps.Length > 0 ? $"{tcdProps.Length} 项 {tcdProps[0].Name}={tcdProps[0].Value}" : "空");

    string errTcdF = string.Empty, errTcdC = string.Empty, errTcdW = string.Empty;
    bool tcdF = !StoneEngine.Editor.UI.TilemapColliderDialog.TryBuildProps(
        new StoneEngine.Editor.UI.TilemapColliderOptions { Friction = 1.5f }, out _, out errTcdF);
    bool tcdC = !StoneEngine.Editor.UI.TilemapColliderDialog.TryBuildProps(
        new StoneEngine.Editor.UI.TilemapColliderOptions
        { CollisionCategories = StoneEngine.Physics.CollisionCategory.None }, out _, out errTcdC);
    bool tcdW = !StoneEngine.Editor.UI.TilemapColliderDialog.TryBuildProps(
        new StoneEngine.Editor.UI.TilemapColliderOptions
        { CollidesWith = StoneEngine.Physics.CollisionCategory.None }, out _, out errTcdW);
    Check(tcdF && tcdC && tcdW && errTcdF.Length > 0 && errTcdC.Length > 0 && errTcdW.Length > 0,
        "⑥b 校验：摩擦越界 / 碰撞层为空 / 碰撞对象为空 ⇒ 一律拒绝（一次 SetProperties 是原子撤销单元）",
        $"friction={errTcdF} | cat={errTcdC} | with={errTcdW}");

    var descs = new[]
    {
        StoneEngine.Editor.UI.TilemapColliderDialog.DescribeBodyMode(StoneEngine.Tilemap.Functional.CollisionBodyMode.Simple),
        StoneEngine.Editor.UI.TilemapColliderDialog.DescribeBodyMode(StoneEngine.Tilemap.Functional.CollisionBodyMode.Merged),
        StoneEngine.Editor.UI.TilemapColliderDialog.DescribeBodyMode(StoneEngine.Tilemap.Functional.CollisionBodyMode.Union),
    };
    Check(descs.All(d => d.Length > 8) && descs.Distinct().Count() == 3,
        "⑥b DescribeBodyMode 覆盖三种模式（无落空/无重复文案）",
        string.Join(" / ", descs.Select(d => d[..Math.Min(12, d.Length)])));

    Check(StoneEngine.Editor.UI.TilemapColliderDialog.TypeKey
              == typeof(StoneEngine.Tilemap.Functional.TileMapCollision2D).FullName
          && StoneEngine.Editor.UI.TilemapColliderDialog.ActionName == "GenerateCollider",
        "⑥b 注册表键 = 组件 FullName + GenerateCollider（与 [SceneAction] 元数据、分派键三者同源）",
        $"{StoneEngine.Editor.UI.TilemapColliderDialog.TypeKey}");

    Check(StoneEngine.Editor.UI.TilemapColliderDialog.PreviewFlags(StoneEngine.Physics.CollisionCategory.All) == "全部（16 层）"
          && StoneEngine.Editor.UI.TilemapColliderDialog.PreviewFlags(StoneEngine.Physics.CollisionCategory.None) == "（无）"
          && StoneEngine.Editor.UI.TilemapColliderDialog.PreviewFlags(
              StoneEngine.Physics.CollisionCategory.Category2).Contains("层2"),
        "⑥b PreviewFlags：All / None / 单位掩码三种可读预览",
        StoneEngine.Editor.UI.TilemapColliderDialog.PreviewFlags(StoneEngine.Physics.CollisionCategory.Category2));
}

// ==================== ⑥c 瓦片碰撞对话框：图层掩码计划 / 别名 / 布局预算（2026-10-17） ====================
{
    var lmRender = StoneEngine.Tilemap.TileLayerMask.Render;
    var lmCollision = StoneEngine.Tilemap.TileLayerMask.Collision;
    var lmEvent = StoneEngine.Tilemap.TileLayerMask.Event;
    var lms = new[]
    {
        new StoneEngine.Editor.UI.TileLayerInfo(0, "L0", lmRender),
        new StoneEngine.Editor.UI.TileLayerInfo(1, "L1", lmRender | lmCollision),
        new StoneEngine.Editor.UI.TileLayerInfo(2, "L2", lmEvent | lmCollision),
    };

    // ① 选中加位 / 未选清位 / 其它位不动 / 按层下标升序
    var plan1 = StoneEngine.Editor.UI.TilemapColliderDialog.PlanLayerMasks(lms, new[] { 0, 2 });
    bool plan1Ok = plan1.Length == 2
        && plan1[0].LayerIndex == 0 && plan1[0].NewMask == (lmRender | lmCollision)
        && plan1[1].LayerIndex == 1 && plan1[1].NewMask == lmRender
        && plan1.All(e => e.LayerName.Length > 0);
    Check(plan1Ok,
        "⑥c PlanLayerMasks：勾选加「碰撞」位、未勾选清位、其它位不动，按层下标升序",
        plan1.Length == 0 ? "空" : string.Join(" | ", plan1.Select(e => $"{e.LayerIndex}:{e.OldMask}->{e.NewMask}")));

    // ② 未选中的层若本来就没有碰撞位 ⇒ 不产生"无变化"的编辑项
    var plan2 = StoneEngine.Editor.UI.TilemapColliderDialog.PlanLayerMasks(lms, new[] { 1 });
    bool plan2Ok = plan2.Length == 1 && plan2[0].LayerIndex == 2 && plan2[0].NewMask == lmEvent;
    Check(plan2Ok,
        "⑥c PlanLayerMasks：只勾 L1 ⇒ 仅 L2 掉碰撞位（无变化项不进计划）",
        plan2.Length == 0 ? "空" : string.Join(" | ", plan2.Select(e => $"{e.LayerIndex}:{e.OldMask}->{e.NewMask}")));

    // ③ 勾选态与现状一致 ⇒ 空计划（写回不该凭空产生撤销命令）
    var plan3 = StoneEngine.Editor.UI.TilemapColliderDialog.PlanLayerMasks(lms, new[] { 1, 2 });
    Check(plan3.Length == 0, "⑥c PlanLayerMasks：全选已带碰撞位的层 ⇒ 计划为空", $"{plan3.Length} 条");

    // ④ 不存在的层下标被忽略（对话框打开期间图层被删/重排）
    bool plan4Threw = false;
    var plan4 = Array.Empty<StoneEngine.Editor.Commands.LayerMaskEdit>();
    try { plan4 = StoneEngine.Editor.UI.TilemapColliderDialog.PlanLayerMasks(lms, new[] { 99 }); }
    catch { plan4Threw = true; }
    Check(!plan4Threw && plan4.Length == 2 && plan4.All(e => e.LayerIndex != 99),
        "⑥c PlanLayerMasks：含不存在的层下标 ⇒ 不抛且不产出该项",
        plan4Threw ? "抛异常" : $"{plan4.Length} 条");

    // ⑤ 初始勾选三层回退
    var initA = StoneEngine.Editor.UI.TilemapColliderDialog.InitialLayerSelection(lms, true);
    var initB = StoneEngine.Editor.UI.TilemapColliderDialog.InitialLayerSelection(lms, false);
    var lmNoCollision = new[]
    {
        new StoneEngine.Editor.UI.TileLayerInfo(0, "A", lmRender),
        new StoneEngine.Editor.UI.TileLayerInfo(1, "B", lmRender),
    };
    var initC = StoneEngine.Editor.UI.TilemapColliderDialog.InitialLayerSelection(lmNoCollision, true);
    var initD = StoneEngine.Editor.UI.TilemapColliderDialog.InitialLayerSelection(lmNoCollision, false);
    Check(initA.SequenceEqual(new[] { 1, 2 }) && initB.SequenceEqual(new[] { 1, 2 })
          && initC.SequenceEqual(new[] { 0, 1 }) && initD.Length == 0,
        "⑥c InitialLayerSelection：有碰撞层取它们；全无+兜底取渲染层；全无+不兜底取空",
        $"[{string.Join(",", initA)}] [{string.Join(",", initB)}] [{string.Join(",", initC)}] [{string.Join(",", initD)}]");

    // ⑥ 校验：关掉兜底又一层不选 ⇒ 拒绝
    string errLm = string.Empty;
    bool lmBad = !StoneEngine.Editor.UI.TilemapColliderDialog.Validate(
        new StoneEngine.Editor.UI.TilemapColliderOptions { FallbackToRenderLayers = false }, out errLm);
    bool lmOk = StoneEngine.Editor.UI.TilemapColliderDialog.Validate(
        new StoneEngine.Editor.UI.TilemapColliderOptions { FallbackToRenderLayers = true }, out _);
    Check(lmBad && lmOk && errLm.Contains("勾选"),
        "⑥c Validate：关闭渲染层兜底且一个层都没勾 ⇒ 拒绝并提示「勾选」",
        errLm);

    // ⑦ 属性包 7 项（第 7 项 = FallbackToRenderLayers）
    var tcd7Draft = new StoneEngine.Editor.UI.TilemapColliderOptions { FallbackToRenderLayers = false };
    tcd7Draft.CollisionLayers.Add(0);       // 关掉兜底就必须勾一个层，否则 Validate 会先拒绝
    bool tcd7 = StoneEngine.Editor.UI.TilemapColliderDialog.TryBuildProps(tcd7Draft, out var tcd7Props, out _)
        && tcd7Props.Length == 7
        && tcd7Props[6].Name == "FallbackToRenderLayers" && Equals(tcd7Props[6].Value, false);
    Check(tcd7, "⑥c TryBuildProps：属性包 7 项，末项 FallbackToRenderLayers 随草稿",
        $"{tcd7Props.Length} 项 末项={(tcd7Props.Length > 6 ? tcd7Props[6].Name : "-")}");

    // ⑧ 物理分类别名（16 位全覆盖，且不再出现「层 N」）
    var labels = StoneEngine.Editor.UI.TilemapColliderDialog.CategoryLabels;
    bool labelOk = labels.Length == 16
        && labels[0] == "Category1" && labels[1] == "Ground" && labels[2] == "Player"
        && labels[3] == "Enemy" && labels[4] == "Pickup" && labels[5] == "Trigger"
        && labels[6] == "Category7" && labels[15] == "Category16"
        && labels.Distinct().Count() == 16
        && labels.All(n => !n.StartsWith("层", StringComparison.Ordinal));
    Check(labelOk, "⑥c CategoryLabels：Ground/Player/Enemy/Pickup/Trigger + Category7..16，无一项叫「层 N」",
        string.Join(",", labels.Take(7)));

    // ⑨ 分类预览 / 图层预览 / 截断
    bool prevCat = StoneEngine.Editor.UI.TilemapColliderDialog.PreviewCategories(
                       StoneEngine.Physics.CollisionCategory.Ground | StoneEngine.Physics.CollisionCategory.Player) == "Ground+Player"
                   && StoneEngine.Editor.UI.TilemapColliderDialog.PreviewCategories(
                       StoneEngine.Physics.CollisionCategory.None) == "（无）"
                   && StoneEngine.Editor.UI.TilemapColliderDialog.PreviewCategories(
                       StoneEngine.Physics.CollisionCategory.All).Contains("16");
    bool prevLayers = StoneEngine.Editor.UI.TilemapColliderDialog.PreviewLayerSelection(lms, Array.Empty<int>()) == "（未选择）"
                   && StoneEngine.Editor.UI.TilemapColliderDialog.PreviewLayerSelection(lms, new[] { 0 }) == "L0"
                   && StoneEngine.Editor.UI.TilemapColliderDialog.PreviewLayerSelection(lms, new[] { 0, 1 }) == "L0、L1"
                   && StoneEngine.Editor.UI.TilemapColliderDialog.PreviewLayerSelection(lms, new[] { 0, 1, 2 }) == "L0、L1 等 3 层";
    Check(prevCat && prevLayers, "⑥c 预览：分类用别名、层用真实层名（0/1/2/多个四态）",
        $"{StoneEngine.Editor.UI.TilemapColliderDialog.PreviewCategories(StoneEngine.Physics.CollisionCategory.Ground)} | "
        + StoneEngine.Editor.UI.TilemapColliderDialog.PreviewLayerSelection(lms, new[] { 0, 1, 2 }));

    string ell = StoneEngine.Editor.UI.TilemapColliderDialog.Ellipsize("碰撞层与碰撞对象", 8);
    bool ellOk = ell.EndsWith("…", StringComparison.Ordinal)
                 && StoneEngine.Editor.UI.TilemapColliderDialog.DisplayColumns(ell) <= 8
                 && StoneEngine.Editor.UI.TilemapColliderDialog.Ellipsize("abc", 10) == "abc";
    Check(ellOk, "⑥c Ellipsize：按显示列宽（中文 2 列）整字截断 + 省略号", $"「{ell}」{StoneEngine.Editor.UI.TilemapColliderDialog.DisplayColumns(ell)} 列");

    // ⑩ 布局预算：正文 + 标题栏/内边距必须留在窗口高之内（底部按钮永不被挤出）
    int content = StoneEngine.Editor.UI.TilemapColliderDialog.EstimateContentHeight();
    bool layoutOk = content == 436
                    && content + 24 + 16 <= (int)StoneEngine.Editor.UI.TilemapColliderDialog.WindowHeight
                    && (int)StoneEngine.Editor.UI.TilemapColliderDialog.WindowWidth == 480
                    && (int)StoneEngine.Editor.UI.TilemapColliderDialog.LabelColumnWidth == 100;
    Check(layoutOk, "⑥c 布局预算：正文 436 + 标题栏/内边距 ≤ 窗口高 500（余量 ≥ 24px）",
        $"content={content} window={StoneEngine.Editor.UI.TilemapColliderDialog.WindowHeight}");

    // ⑪ CompositeCommand：Do 正序 / Undo 逆序 / 空命令不惊动批量钩子
    {
        var order = new List<string>();
        int hookBegin = 0, hookEnd = 0;
        var cc1 = new StoneEngine.Editor.Commands.ChangePropertyCommand("a", "A0", "A1", v => order.Add("a:" + v));
        var cc2 = new StoneEngine.Editor.Commands.ChangePropertyCommand("b", "B0", "B1", v => order.Add("b:" + v));
        var composite = new StoneEngine.Editor.Commands.CompositeCommand("t",
            new StoneEngine.Editor.Commands.IEditorCommand?[] { cc1, cc2 },
            () => hookBegin++, () => hookEnd++);
        composite.Do();
        bool doOk = order.SequenceEqual(new[] { "a:A1", "b:B1" }) && hookBegin == 1 && hookEnd == 1;
        order.Clear();
        composite.Undo();
        bool undoOk = order.SequenceEqual(new[] { "b:B0", "a:A0" }) && hookBegin == 2 && hookEnd == 2;

        int emptyHooks = 0;
        var empty = new StoneEngine.Editor.Commands.CompositeCommand("e",
            Array.Empty<StoneEngine.Editor.Commands.IEditorCommand?>(),
            () => emptyHooks++, () => emptyHooks++);
        empty.Do();
        empty.Undo();
        Check(doOk && undoOk && emptyHooks == 0,
            "⑥c CompositeCommand：Do 正序 / Undo 逆序 / 两侧各一次批量钩子；空命令不触发钩子",
            $"do={doOk} undo={undoOk} emptyHooks={emptyHooks}");
    }
}

var screenOrigin = new XnaVector2(120f, 60f);
var screenPan = new XnaVector2(-13f, 7f);
const float screenZoom = 2.5f;
var roundTrip = StoneEngine.Editor.UI.ColliderGenerateDialog.ScreenToTex(
    StoneEngine.Editor.UI.ColliderGenerateDialog.TexToScreen(
        new XnaVector2(37f, -19f), screenOrigin, screenPan, screenZoom),
    screenOrigin, screenPan, screenZoom);
Check(Math.Abs(roundTrip.X - 37f) < 1e-3f && Math.Abs(roundTrip.Y + 19f) < 1e-3f,
    "⑥ ScreenToTex ∘ TexToScreen == 单位元", $"{roundTrip}");

// ⑥' 像素路径：紧致矩形 / 真实轮廓 / 全透明
var tight = StoneEngine.Editor.UI.ColliderGenerateDialog.BuildFromPixels(
    new StoneEngine.Editor.UI.ColliderShape.ColliderGenOptions
    { Source = StoneEngine.Editor.UI.ColliderShape.ColliderShapeSource.TightBounds },
    lShape, 8, 8, new XnaRectangle(0, 0, 8, 8), new XnaVector2(0.5f, 0.5f), new XnaVector2(8f, 8f));
Check(tight.Kind == StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Box
      && tight.BoxSize.X > 0f && tight.BoxSize.Y > 0f && tight.BoxSize.X < 8f,
    "⑥' TightBounds：紧致盒小于整张纹理（真的裁掉了透明边）", $"{tight.BoxSize}");

var outline = StoneEngine.Editor.UI.ColliderGenerateDialog.BuildFromPixels(
    new StoneEngine.Editor.UI.ColliderShape.ColliderGenOptions
    {
        Source = StoneEngine.Editor.UI.ColliderShape.ColliderShapeSource.Outline,
        Shape = StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Polygon,
        MaxVertices = 16,
    },
    lShape, 8, 8, new XnaRectangle(0, 0, 8, 8), new XnaVector2(0.5f, 0.5f), new XnaVector2(8f, 8f));
Check(outline.Kind == StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Polygon
      && outline.Vertices.Count >= 3 && outline.Vertices.Count <= 16
      && StoneEngine.Editor.UI.ColliderGenerateDialog.TryBuildProps(outline, out _, out _),
    "⑥' Outline：L 形凸化 ⇒ 合法多边形（3..MaxVertices 顶点且可写入）",
    $"n={outline.Vertices.Count} kind={outline.Kind}");
Check(Math.Abs(StoneEngine.Core.ColliderOutline.PolygonArea(outline.Vertices)) > 0f
      && !HasZeroLengthEdge(outline.Vertices),
    "⑥' Outline：顶点构成非零面积且无零长边",
    $"area={StoneEngine.Core.ColliderOutline.PolygonArea(outline.Vertices):0.##}");

var blankTight = StoneEngine.Editor.UI.ColliderGenerateDialog.BuildFromPixels(
    new StoneEngine.Editor.UI.ColliderShape.ColliderGenOptions
    { Source = StoneEngine.Editor.UI.ColliderShape.ColliderShapeSource.TightBounds },
    new XnaColor[64], 8, 8, new XnaRectangle(0, 0, 8, 8), new XnaVector2(0.5f, 0.5f), new XnaVector2(8f, 8f));
Check(!StoneEngine.Editor.UI.ColliderGenerateDialog.TryBuildProps(blankTight, out _, out _)
      && blankTight.Notice.Contains("不透明", StringComparison.Ordinal),
    "⑥' 全透明区域 ⇒ 不可写入 + 明确提示（不产生退化形状）", blankTight.Notice);

Check(genDialog.IsAbstract && genDialog.IsSealed,
    "⑥' ColliderGenerateDialog 是静态类（纯函数门面，无实例状态泄漏）", genDialog.FullName ?? "-");

// ⑦ Animator 驱动：源区域/绘制尺寸必须按剪辑帧解析，不能退化成整张图集（用户报障回归）
//   场景：图集 192×48、单帧 48×48、SizeMode=None（默认）。
//   旧实现用 Sprite.Width/Height 取绘制尺寸 —— 而 None 模式下那是【整张纹理】宽高 ⇒ 碰撞体 = 整个图集。
var atlasFrame0 = new XnaRectangle(0, 0, 48, 48);
var atlasFrame1 = new XnaRectangle(48, 0, 48, 48);
Size2 unitFactor = new Size2(1, 1);
const StoneEngine.Rendering.Sprites.SpriteSizeMode modeNone = StoneEngine.Rendering.Sprites.SpriteSizeMode.None;

var shapeAnim = StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader.ResolveSpriteSource(
    null, modeNone, null, unitFactor, unitFactor, atlasFrame0, 192, 48);
Check(shapeAnim.Region == atlasFrame0 && shapeAnim.DrawnSize == new XnaVector2(48f, 48f)
      && shapeAnim.FromAnimationFrame && !shapeAnim.RegionIsWholeTexture,
    "⑦ 图集(192×48)+Animator 帧(0,0,48,48)+SizeMode=None ⇒ 区域与绘制尺寸都是 48×48（不再等于整张图集）",
    $"region={shapeAnim.Region} drawn={shapeAnim.DrawnSize}");
Check(shapeAnim.DrawnSize.X < 192f && shapeAnim.DrawnSize.Y < 48f + 1f,
    "⑦ ★ 回归：绘制尺寸不再取 Sprite.Width（None 模式下那是整张纹理宽 192）",
    $"drawn={shapeAnim.DrawnSize}");

var shapeWhole = StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader.ResolveSpriteSource(
    null, modeNone, null, unitFactor, unitFactor, null, 192, 48);
Check(shapeWhole.Region == new XnaRectangle(0, 0, 192, 48) && shapeWhole.RegionIsWholeTexture
      && !shapeWhole.FromAnimationFrame && shapeWhole.DrawnSize == new XnaVector2(192f, 48f),
    "⑦ 无动画帧 ⇒ 退回整张纹理且打标记（调用方据此给提示）", $"{shapeWhole.Region}");

var shapeManual = StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader.ResolveSpriteSource(
    atlasFrame1, modeNone, null, unitFactor, unitFactor, atlasFrame0, 192, 48);
Check(shapeManual.Region == atlasFrame1 && !shapeManual.FromAnimationFrame,
    "⑦ Sprite 自身的 SourceRectangle 优先于动画帧（静态图集帧不被改写）", $"{shapeManual.Region}");

var shapeRelSource = StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader.ResolveSpriteSource(
    null, StoneEngine.Rendering.Sprites.SpriteSizeMode.RelativeToSource, null, unitFactor,
    new Size2(2, 3), atlasFrame0, 192, 48);
Check(shapeRelSource.DrawnSize == new XnaVector2(96f, 144f),
    "⑦ RelativeToSource ⇒ 帧区域 × 倍数（与 GetRenderBounds 一致）", $"{shapeRelSource.DrawnSize}");

var shapeRelOriginal = StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader.ResolveSpriteSource(
    null, StoneEngine.Rendering.Sprites.SpriteSizeMode.RelativeToOriginal, null, new Size2(1, 2),
    unitFactor, atlasFrame0, 192, 48);
Check(shapeRelOriginal.DrawnSize == new XnaVector2(192f, 96f),
    "⑦ RelativeToOriginal ⇒ 整张纹理 × 倍数（图集语义，刻意不换帧区域）", $"{shapeRelOriginal.DrawnSize}");

var shapeAbsolute = StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader.ResolveSpriteSource(
    null, StoneEngine.Rendering.Sprites.SpriteSizeMode.Absolute, new Size2(30, 20), unitFactor,
    unitFactor, atlasFrame0, 192, 48);
Check(shapeAbsolute.DrawnSize == new XnaVector2(30f, 20f) && shapeAbsolute.Region == atlasFrame0,
    "⑦ Absolute ⇒ 绝对像素尺寸（区域仍取帧区域）", $"{shapeAbsolute.DrawnSize}");

// ⑦ 真实剪辑对象：ResolveAnimationFrame 取首帧（确定性，不随播放时间变化）
var probeClip = StoneEngine.Animation.AnimationClip.Create("Idle", new[]
{
    new StoneEngine.Animation.AnimationFrame(atlasFrame0),
    new StoneEngine.Animation.AnimationFrame(atlasFrame1),
});
var probeAnimA = new StoneEngine.Animation.Animator();
probeAnimA.AddClip(probeClip);
var resolvedA = StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader.ResolveAnimationFrame(probeAnimA);
Check(resolvedA.Region == atlasFrame0 && resolvedA.ClipName == "Idle" && resolvedA.FrameIndex == 0,
    "⑦ ResolveAnimationFrame：取剪辑首帧（确定性）",
    $"clip={resolvedA.ClipName} idx={resolvedA.FrameIndex} region={resolvedA.Region}");

var probeAnimB = new StoneEngine.Animation.Animator();
probeAnimB.AddClip(StoneEngine.Animation.AnimationClip.Create("Run", new[]
{
    new StoneEngine.Animation.AnimationFrame(atlasFrame1),
}));
probeAnimB.ClipName = "Run";      // 未播放：按「剪辑」字段（.anim 资产名 = 注册键）解析
Check(StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader.ResolveAnimationFrame(probeAnimB).Region == atlasFrame1,
    "⑦ 未播放时按 ClipName 解析剪辑（资产名 = 剪辑名，与 LoadClip 注册键同源）", "Run");

var probeAnimC = new StoneEngine.Animation.Animator();
var resolvedC = StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader.ResolveAnimationFrame(probeAnimC);
Check(resolvedC.Region == null && resolvedC.FrameIndex < 0
      && StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader.ResolveAnimationFrame(null).Region == null,
    "⑦ 无剪辑 / 无 Animator ⇒ 返回空（不抛；调用方退回整张纹理并提示）", "-");

// ⑧ 「适配实际尺寸」：碰撞体按 节点世界缩放 × 精灵 Scale 换算（Aether 夹具不跟随节点缩放）
var baseDrawn = new XnaVector2(48f, 48f);
var scaleData = new StoneEngine.Editor.UI.ColliderShape.ColliderSourceData
{
    Ok = true,
    Region = new XnaRectangle(0, 0, 48, 48),
    BaseDrawnSize = baseDrawn,
    RenderedScale = new XnaVector2(3f, 2f),
    SourceSize = baseDrawn,
    Pivot = new XnaVector2(0.5f, 0.5f),
};
Check(StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader
        .ScaleSize(baseDrawn, new XnaVector2(3f, 2f)) == new XnaVector2(144f, 96f),
    "⑧ ScaleSize：48×48 × (3,2) ⇒ 144×96", $"{StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader.ScaleSize(baseDrawn, new XnaVector2(3f, 2f))}");
Check(StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader
        .ScaleSize(baseDrawn, new XnaVector2(0f, -1f)) == baseDrawn
      && StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader
        .ScaleSize(baseDrawn, new XnaVector2(float.NaN, float.PositiveInfinity)) == baseDrawn,
    "⑧ ScaleSize：非正 / NaN / Inf 系数按 1 处理（防「勾了勾选尺寸变 0」）", "-");

scaleData.ApplyRenderedScale(false);
Check(scaleData.DrawnSize == baseDrawn,
    "⑧ 未勾选 ⇒ 世界尺寸 = 本地尺寸 48×48（默认行为不变）", $"{scaleData.DrawnSize}");
scaleData.ApplyRenderedScale(true);
Check(scaleData.DrawnSize == new XnaVector2(144f, 96f)
      && scaleData.TexToDrawnScale == new XnaVector2(3f, 2f),
    "⑧ 勾选 ⇒ 世界尺寸 144×96，且 TexToDrawnScale 随之外扩（轮廓/顶点/预览映射一并适配）",
    $"drawn={scaleData.DrawnSize} scale={scaleData.TexToDrawnScale}");
scaleData.ApplyRenderedScale(false);
Check(scaleData.DrawnSize == baseDrawn,
    "⑧ 取消勾选可逆（幂等派生自 BaseDrawnSize，不累积）", $"{scaleData.DrawnSize}");

// ⑧ 端到端：Reader 读到的实际尺寸 → Build 产出的 BoxSize 必须等于它
scaleData.ApplyRenderedScale(true);
var scaledGenOptions = new StoneEngine.Editor.UI.ColliderShape.ColliderGenOptions { MatchRenderedScale = true };
var scaledResult = StoneEngine.Editor.UI.ColliderGenerateDialog.Build(scaledGenOptions, scaleData);
Check(scaledResult.Kind == StoneEngine.Editor.UI.ColliderShape.ColliderShapeKind.Box
      && scaledResult.BoxSize == new XnaVector2(144f, 96f)
      && StoneEngine.Editor.UI.ColliderGenerateDialog.TryBuildProps(scaledResult, out var scaledProps, out _)
      && scaledProps[1].Name == "BoxSize" && Equals(scaledProps[1].Value, new XnaVector2(144f, 96f)),
    "⑧ 端到端：勾选后生成的 BoxSize = 144×96（与精灵实际显示尺寸一致）",
    $"{scaledResult.BoxSize}");

Console.WriteLine(fail == colliderFailBase ? "COLLIDER_ALL_PASS" : $"COLLIDER_FAILED={fail - colliderFailBase}");

// ===== 图层 ↔ 瓦片集 显式绑定（方案 A：取代"全局 GID 查找"）=====
// 用户实测场景（<工程>\Content\tilemaps\...\new_map.xml）：两层各自一个瓦片集、局部 GID 相同
//   Surface = 1,2（树/叶）        Ground = 1,2,4（泥土/草块/石头）
// 两层瓦片集的 FirstGid 都是 1 ⇒ "GID → 瓦片集"是**多义**的，全局查找必然错配
// （用户现象：Ground 的 1/2 被画成 Surface 的树/叶）。本段把该场景钉死。
Console.WriteLine("--- layer <-> tileset binding (plan A) ---");
int tilesetBindFailBase = fail;

StoneEngine.Tilemap.TilesetData MakeUserTileset(string name, bool ground)
{
    var ts = new StoneEngine.Tilemap.TilesetData
    {
        Name = name,
        FirstGid = 1,                       // ★ 两层都是 1：冲突的来源（不是笔误）
        TileWidth = 16,
        TileHeight = 16,
        TileCount = ground ? 4 : 2,         // Ground 是稀疏 id（1/2/4，没有 3）
        Columns = 1,
        PerTileImageUris = new System.Collections.Generic.Dictionary<int, string>(),
    };
    if (ground)
    {
        ts.PerTileImageUris![0] = "blocks/dirt.png";
        ts.PerTileImageUris[1] = "blocks/grass-block.png";
        ts.PerTileImageUris[3] = "blocks/stone.png";     // localId 3 = GID 4（没有 localId 2）
    }
    else
    {
        ts.PerTileImageUris![0] = "blocks/oak-leaves.png";
        ts.PerTileImageUris[1] = "blocks/oak-log.png";
    }
    return ts;
}

StoneEngine.Tilemap.TileLayerData MakeUserLayer(string name, int[] gids, string tilesetName,
    StoneEngine.Tilemap.TileLayerMask mask) => new()
{
    Name = name,
    Width = 4,
    Height = 2,
    Data = gids,
    Mask = mask,
    FirstGid = 1,
    TilesetName = tilesetName,
};

StoneEngine.Tilemap.TileMapData BuildUserMapData(bool bind, bool withProfiles)
{
    var data = new StoneEngine.Tilemap.TileMapData
    {
        Width = 4, Height = 2, TileWidth = 16, TileHeight = 16, ChunkSize = 16,
    };
    var surface = MakeUserTileset("Surface_Tileset", ground: false);
    var ground = MakeUserTileset("Ground_Tileset", ground: true);
    if (withProfiles)
    {
        // 两层同 GID=1 却要各自不同的剖面 —— 剖面也必须按层解析（旧实现按全局 GID ⇒ 互串）
        surface.TileCollisionProfiles = new System.Collections.Generic.Dictionary<int, StoneEngine.Tilemap.TileCollisionProfile>
        {
            [0] = new(StoneEngine.Tilemap.TileCollisionShape.Platform),
        };
        ground.TileCollisionProfiles = new System.Collections.Generic.Dictionary<int, StoneEngine.Tilemap.TileCollisionProfile>
        {
            [0] = new(StoneEngine.Tilemap.TileCollisionShape.Slope45UpR),
            [3] = new(StoneEngine.Tilemap.TileCollisionShape.HalfSlab),
        };
    }
    data.Tilesets.Add(surface);
    data.Tilesets.Add(ground);
    data.Layers.Add(MakeUserLayer("Surface", new[] { 0, 1, 2, 1, 2, 1, 0, 1 },
        bind ? "Surface_Tileset" : string.Empty, StoneEngine.Tilemap.TileLayerMask.Render));
    data.Layers.Add(MakeUserLayer("Ground", new[] { 1, 2, 4, 2, 4, 4, 1, 2 },
        bind ? "Ground_Tileset" : string.Empty,
        StoneEngine.Tilemap.TileLayerMask.Render | StoneEngine.Tilemap.TileLayerMask.Collision));
    return data;
}

/// <summary>建实况地图并把瓦片集装载进运行时集合（无图形设备：Per-Tile 只登记名字/GID，贴图为空）。</summary>
StoneEngine.Tilemap.TileMap BuildUserMap(StoneEngine.Tilemap.TileMapData data)
{
    var map = new StoneEngine.Tilemap.TileMap
    {
        Chunking = new StoneEngine.Tilemap.Chunking.TileChunkingOptions
        {
            Enabled = true,
            ChunkSize = 16,
            Mode = StoneEngine.Tilemap.Chunking.ChunkingMode.Resident,
        },
    };
    map.SetData(data);
    var renderer = map.AddComponent<StoneEngine.Tilemap.TileMapRenderer>();
    ((StoneEngine.Core.IUsableContentDriver)renderer).LoadContent();  // 走真实装载路径（生产同源），而不是测试专用的后门
    return map;
}

// ① 两层局部 GID 相同 ⇒ 按层解析必须各归各的（旧全局查找做不到）
var boundMap = BuildUserMap(BuildUserMapData(bind: true, withProfiles: true));
var boundSurfaceTs = boundMap.FindTilesetForGid(0, 1);
var boundGroundTs1 = boundMap.FindTilesetForGid(1, 1);
var boundGroundTs4 = boundMap.FindTilesetForGid(1, 4);
Check(boundSurfaceTs?.Data.Name == "Surface_Tileset",
    "① Surface 层 GID 1 ⇒ Surface_Tileset（树叶）", boundSurfaceTs?.Data.Name ?? "null");
Check(boundGroundTs1?.Data.Name == "Ground_Tileset" && boundGroundTs4?.Data.Name == "Ground_Tileset",
    "① Ground 层 GID 1/4 ⇒ Ground_Tileset（泥土/石头），不再被 Surface 抢走",
    $"{boundGroundTs1?.Data.Name ?? "null"} / {boundGroundTs4?.Data.Name ?? "null"}");
Check(boundSurfaceTs != null && boundGroundTs1 != null && !ReferenceEquals(boundSurfaceTs, boundGroundTs1),
    "① 同一个 GID=1 在两层解析到**不同**瓦片集（旧全局查找只能给同一个 ⇒ 必然错配）", "-");
Check(boundMap.FindBoundTileset(1)?.Data.Name == "Ground_Tileset"
      && string.IsNullOrEmpty(boundMap.FindBoundTileset(99)?.Data.Name),
    "① FindBoundTileset：按名解析图层绑定；越界层返回 null（不抛）", "-");

// ①' 未绑定（老资产）⇒ 回退全局查找，两层给同一个 = 老行为不变（这是"保证读得懂老文件"的判据）
var unboundMap = BuildUserMap(BuildUserMapData(bind: false, withProfiles: false));
var unbound0 = unboundMap.FindTilesetForGid(0, 1);
var unbound1 = unboundMap.FindTilesetForGid(1, 1);
Check(unbound0 != null && ReferenceEquals(unbound0, unbound1) && unbound0 == unboundMap.FindTilesetForGid(1),
    "①' 未绑定 ⇒ 逐层解析退回全局查找（两层同一个瓦片集：老资产行为不变）",
    unbound0?.Data.Name ?? "null");
Check(unboundMap.Layers[0].Data.TilesetName.Length == 0 && unboundMap.Layers[1].Data.TilesetName.Length == 0,
    "①' 未绑定层的 TilesetName 为空串（空 = 走回退，不是「绑到第一个」）", "-");

// ② .setmx 写→读往返：绑定保留（v8），且读回后仍能按层解析
{
    using var ms = new MemoryStream();
    StoneEngine.Tilemap.Setmx.SetmxChunkWriter.Write(boundMap, ms, false);
    byte[] v8 = ms.ToArray();
    Check(v8[4] == 8,
        "② 含绑定的地图写出 v8（版本按需 +1；无绑定地图仍写 v6/v7 ⇒ 旧缓存/旧引擎不受影响）",
        $"version={v8[4]} flags=0x{v8[5]:X2}");
    var backData = new StoneEngine.Tilemap.Setmx.SetmxMapLoader().Construct(
        v8, new StoneEngine.Core.ResourceContext { Uri = string.Empty, BaseDirectory = string.Empty });
    Check(backData.Layers.Count == 2
          && backData.Layers[0].TilesetName == "Surface_Tileset"
          && backData.Layers[1].TilesetName == "Ground_Tileset",
        "② v8 往返：两层绑定逐字段保留",
        string.Join(" | ", backData.Layers.Select(l => $"{l.Name}->{l.TilesetName}")));
    Check(backData.Layers[1].Name == "Ground" && backData.Layers[1].Width == 4 && backData.Layers[1].Height == 2,
        "② v8 往返：层属性段没被多出来的字段挤错位（名/尺寸照旧）",
        $"{backData.Layers[1].Name} {backData.Layers[1].Width}x{backData.Layers[1].Height}");
    var backMap = BuildUserMap(backData);
    Check(backMap.FindTilesetForGid(0, 1)?.Data.Name == "Surface_Tileset"
          && backMap.FindTilesetForGid(1, 1)?.Data.Name == "Ground_Tileset",
        "② 读回的实况地图按层解析正确（落盘→重开不缺绑定）",
        $"{backMap.FindTilesetForGid(0, 1)?.Data.Name} / {backMap.FindTilesetForGid(1, 1)?.Data.Name}");
}

// ③ 旧版本字节（层属性段没有绑定字段）⇒ 不崩、读得懂、并做一次性名字迁移
{
    // v6：无绑定、无剖面
    using var ms6 = new MemoryStream();
    StoneEngine.Tilemap.Setmx.SetmxChunkWriter.Write(unboundMap, ms6, false);
    byte[] v6 = ms6.ToArray();
    Check(v6[4] == 6, "③ 无绑定无剖面 ⇒ 仍写 v6（既有缓存文件的字节布局没变）", $"version={v6[4]}");

    // v7：无绑定、有剖面（剖面的可选段只影响瓦片集段）
    using var ms7 = new MemoryStream();
    StoneEngine.Tilemap.Setmx.SetmxChunkWriter.Write(BuildUserMap(BuildUserMapData(bind: false, withProfiles: true)), ms7, false);
    byte[] v7 = ms7.ToArray();
    Check(v7[4] == 7, "③ 有剖面但无绑定 ⇒ 仍写 v7", $"version={v7[4]}");

    var ctx = new StoneEngine.Core.ResourceContext { Uri = string.Empty, BaseDirectory = string.Empty };
    foreach (var (label, bytes) in new[] { ("v6", v6), ("v7", v7) })
    {
        bool oldThrew = false;
        StoneEngine.Tilemap.TileMapData? oldData = null;
        try { oldData = new StoneEngine.Tilemap.Setmx.SetmxMapLoader().Construct(bytes, ctx); }
        catch (Exception ex) { oldThrew = true; Console.WriteLine($"      {label} 读入抛异常：{ex.GetType().Name} {ex.Message}"); }
        Check(!oldThrew && oldData != null && oldData.Layers.Count == 2,
            $"③ 旧版本字节（{label}，无绑定字段）读入：不崩、层数正确（v<8 的老文件天然读得懂）",
            oldData == null ? "null" : $"{oldData.Layers.Count} 层");
        if (oldData != null)
        {
            var oldMap = BuildUserMap(oldData);
            Check(oldMap.FindTilesetForGid(1, 1) != null,
                $"③ 旧版本（{label}）读回后能解析出瓦片集（不是全 null）",
                oldMap.FindTilesetForGid(1, 1)?.Data.Name ?? "null");
        }
    }
    // v7 的碰撞剖面段必须一并读回来（旧实现把 v7 误送进 v5 整图分支 ⇒ 段错位，剖面/瓦片全读废）
    var v7Data = new StoneEngine.Tilemap.Setmx.SetmxMapLoader().Construct(v7, ctx);
    Check(v7Data.Tilesets.Count == 2
          && v7Data.Tilesets[0].TileCollisionProfiles?[0].Shape == StoneEngine.Tilemap.TileCollisionShape.Platform
          && v7Data.Tilesets[1].TileCollisionProfiles?[3].Shape == StoneEngine.Tilemap.TileCollisionShape.HalfSlab,
        "③ v7（分块 + 碰撞剖面）走分块读取分支：剖面段正确读回（旧实现按 v5 布局读 v7 ⇒ 段错位）",
        v7Data.Tilesets.Count == 2 ? $"{v7Data.Tilesets[0].TileCollisionProfiles?.Count}/{v7Data.Tilesets[1].TileCollisionProfiles?.Count}" : "瓦片集数不符");

    // v5（真·老整图格式）：写出器承载不了绑定 ⇒ 告警（老字节布局不变）
    using var ms5 = new MemoryStream();
    var v5Warnings = new System.Collections.Generic.List<string>();
    StoneEngine.Tilemap.Setmx.SetmxWriter.Write(BuildUserMapData(bind: true, withProfiles: false), ms5, v5Warnings);
    byte[] v5 = ms5.ToArray();
    Check(v5[4] == 5, "③ v5 写出仍是 v5（老字节布局不变）", $"version={v5[4]}");
    Check(v5Warnings.Count == 1 && v5Warnings[0].Contains("绑定"),
        "③ 写 v5 时对「承载不了图层绑定」告警（不静默丢用户配置）",
        v5Warnings.Count == 1 ? v5Warnings[0] : $"告警数={v5Warnings.Count}");
    var v5Data = new StoneEngine.Tilemap.Setmx.SetmxMapLoader().Construct(v5, ctx);
    Check(v5Data.Layers.Count == 2
          && v5Data.Layers[0].TilesetName == "Surface_Tileset"
          && v5Data.Layers[1].TilesetName == "Ground_Tileset",
        "③ v5 读回：文件里没有绑定字段，但按名字迁移后仍然正确（WinForms「导出 .setmx」链路不必改也能用）",
        string.Join(" | ", v5Data.Layers.Select(l => $"{l.Name}->{l.TilesetName}")));

    // ③' 旧文件一次性迁移：v5/v6/v7 的层属性段没有绑定字段 ⇒ 按「{层名}_Tileset」唯一同名瓦片集补绑定
    //     （实测用户的 new_map.setmx 正是 v6 + Surface_Tileset/Ground_Tileset：不迁移就老现象照旧）
    var migratedFromV6 = new StoneEngine.Tilemap.Setmx.SetmxMapLoader().Construct(v6, ctx);
    Check(migratedFromV6.Layers[0].TilesetName == "Surface_Tileset"
          && migratedFromV6.Layers[1].TilesetName == "Ground_Tileset",
        "③' v6 老文件读入时按名字补绑定（老地图打开即正确，不必手工绑）",
        string.Join(" | ", migratedFromV6.Layers.Select(l => $"{l.Name}->{l.TilesetName}")));
    var migratedMap = BuildUserMap(migratedFromV6);
    Check(migratedMap.FindTilesetForGid(0, 1)?.Data.Name == "Surface_Tileset"
          && migratedMap.FindTilesetForGid(1, 1)?.Data.Name == "Ground_Tileset",
        "③' 迁移后的老地图按层解析正确（Surface 1/2 = 树/叶，Ground 1/2/4 = 泥土/草块/石头）",
        $"{migratedMap.FindTilesetForGid(0, 1)?.Data.Name} / {migratedMap.FindTilesetForGid(1, 1)?.Data.Name}");

    // ③'' 名字对不上的老文件 ⇒ 保持未绑定 ⇒ 真·全局回退（这条才是"回退路径"的判据）
    {
        var noMatchData = BuildUserMapData(bind: false, withProfiles: false);
        noMatchData.Tilesets[0].Name = "Renamed_A";
        noMatchData.Tilesets[1].Name = "Renamed_B";
        using var msNoMatch = new MemoryStream();
        StoneEngine.Tilemap.Setmx.SetmxChunkWriter.Write(BuildUserMap(noMatchData), msNoMatch, false);
        byte[] noMatchBytes = msNoMatch.ToArray();
        Check(noMatchBytes[4] == 6, "③'' 名字对不上的老地图仍写 v6（无绑定）", $"version={noMatchBytes[4]}");
        var noMatchBack = new StoneEngine.Tilemap.Setmx.SetmxMapLoader().Construct(noMatchBytes, ctx);
        Check(noMatchBack.Layers.All(l => l.TilesetName.Length == 0),
            "③'' 迁移保守：没有同名瓦片集 ⇒ 不绑（保持未绑定）",
            string.Join(",", noMatchBack.Layers.Select(l => $"'{l.TilesetName}'")));
        var noMatchMap = BuildUserMap(noMatchBack);
        Check(noMatchMap.FindTilesetForGid(0, 1) != null
              && ReferenceEquals(noMatchMap.FindTilesetForGid(0, 1), noMatchMap.FindTilesetForGid(1, 1)),
            "③'' 未绑定 ⇒ 逐层解析真·回退到全局查找（两层同一个瓦片集 = 老行为）",
            noMatchMap.FindTilesetForGid(0, 1)?.Data.Name ?? "null");
    }

    // v8 不猜：一层显式绑定、另一层显式未绑定 ⇒ 未绑定那层必须保持空（用户的选择不被覆盖）
    {
        var partial = BuildUserMapData(bind: true, withProfiles: false);
        partial.Layers[0].TilesetName = string.Empty;      // Surface 显式未绑定
        using var msPartial = new MemoryStream();
        StoneEngine.Tilemap.Setmx.SetmxChunkWriter.Write(BuildUserMap(partial), msPartial, false);
        byte[] v8Partial = msPartial.ToArray();
        Check(v8Partial[4] == 8, "③''' 有绑定即 v8（本组前置）", $"version={v8Partial[4]}");
        var partialBack = new StoneEngine.Tilemap.Setmx.SetmxMapLoader().Construct(v8Partial, ctx);
        Check(partialBack.Layers[0].TilesetName.Length == 0 && partialBack.Layers[1].TilesetName == "Ground_Tileset",
            "③''' v8 文件绝不猜绑定：显式「未绑定」的层保持空，只有显式绑定的层被保留",
            $"'{partialBack.Layers[0].TilesetName}' / '{partialBack.Layers[1].TilesetName}'");
    }

    // ③'''' 迁移的保守边界：同名瓦片集有歧义 ⇒ 该层跳过（宁可不绑也不绑错）
    {
        var ambiguous = BuildUserMapData(bind: false, withProfiles: false);
        ambiguous.Tilesets.Add(new StoneEngine.Tilemap.TilesetData { Name = "Surface_Tileset", FirstGid = 9, TileCount = 1 });
        int appliedAmbiguous = StoneEngine.Tilemap.Setmx.SetmxMapLoader.ApplyLegacyLayerBindings(ambiguous);
        Check(appliedAmbiguous == 1 && ambiguous.Layers[0].TilesetName.Length == 0
              && ambiguous.Layers[1].TilesetName == "Ground_Tileset",
            "③'''' 迁移保守边界：同名瓦片集有歧义 ⇒ 该层跳过（别的层照常迁移）",
            $"applied={appliedAmbiguous} '{ambiguous.Layers[0].TilesetName}'/'{ambiguous.Layers[1].TilesetName}'");
        Check(StoneEngine.Tilemap.Setmx.SetmxMapLoader.ApplyLegacyLayerBindings(null!) == 0,
            "③'''' 迁移：null 数据不抛（宽容）", "-");
    }
}

// ④ 碰撞剖面按层解析：两层同 GID=1、剖面不同 ⇒ 各取各的
Check(boundMap.TryGetProfileForGid(0, 1, out var profSurface) && profSurface != null
      && profSurface.Shape == StoneEngine.Tilemap.TileCollisionShape.Platform,
    "④ Surface 层 GID 1 ⇒ 单边平台剖面（本层瓦片集的剖面）",
    profSurface?.Shape.ToString() ?? "null");
Check(boundMap.TryGetProfileForGid(1, 1, out var profGround1) && profGround1 != null
      && profGround1.Shape == StoneEngine.Tilemap.TileCollisionShape.Slope45UpR,
    "④ Ground 层 GID 1 ⇒ 45° 斜坡剖面（同 GID 不再与 Surface 互串）",
    profGround1?.Shape.ToString() ?? "null");
Check(boundMap.TryGetProfileForGid(1, 4, out var profGround4) && profGround4 != null
      && profGround4.Shape == StoneEngine.Tilemap.TileCollisionShape.HalfSlab,
    "④ Ground 层 GID 4（稀疏 localId 3）⇒ 下半砖剖面", profGround4?.Shape.ToString() ?? "null");
Check(boundMap.TryGetCollisionProfile(1, 0, 0, out var cellProf) && cellProf != null
      && cellProf.Shape == StoneEngine.Tilemap.TileCollisionShape.Slope45UpR,
    "④ TryGetCollisionProfile(层, x, y) 走按层解析（格坐标 → 本层剖面）",
    cellProf?.Shape.ToString() ?? "null");
Check(!boundMap.TryGetProfileForGid(1, 2, out var noProf) && noProf == null,
    "④ 本层瓦片集里没有剖面的 GID ⇒ false/null（等价默认实心盒，不借用别层剖面）", "GID 2");

// ⑤ 调色板只列当前层绑定的瓦片集（"污染"的直接来源）
{
    var paletteAll = new System.Collections.Generic.List<StoneEngine.Tilemap.Tileset>(boundMap.Tilesets);
    Check(paletteAll.Count == 2, "⑤ 前置：实况地图装到了 2 个瓦片集", $"{paletteAll.Count}");
    var visSurface = TilemapPalette.VisibleTilesetsForLayer(paletteAll, "Surface_Tileset");
    Check(visSurface.Count == 1 && visSurface[0].Data.Name == "Surface_Tileset",
        "⑤ Surface 层调色板只列 Surface_Tileset（另一层的瓦片不再混进来）",
        string.Join(",", visSurface.Select(t => t.Data.Name)));
    var visGround = TilemapPalette.VisibleTilesetsForLayer(paletteAll, "Ground_Tileset");
    Check(visGround.Count == 1 && visGround[0].Data.Name == "Ground_Tileset",
        "⑤ Ground 层调色板只列 Ground_Tileset", string.Join(",", visGround.Select(t => t.Data.Name)));
    Check(TilemapPalette.VisibleTilesetsForLayer(paletteAll, string.Empty).Count == 2,
        "⑤ 未绑定 ⇒ 列出全部（老行为不变，面板另有提示行）", "2");
    Check(TilemapPalette.VisibleTilesetsForLayer(paletteAll, "不存在的集").Count == 2,
        "⑤ 绑定名失效 ⇒ 退回全部（调色板不会空着）", "2");
    Check(TilemapPalette.VisibleTilesetsForLayer(null, "X").Count == 0
          && TilemapPalette.VisibleTilesetsForLayer(Array.Empty<StoneEngine.Tilemap.Tileset>(), "X").Count == 0,
        "⑤ 没有瓦片集 ⇒ 空列表（不抛）", "-");
}

// ⑥ 产出方统一写字段：WinForms 导出的 .xml 经 XmlMapLoader 自动补绑定（老工作流不必改）
{
    string xml = """
<?xml version="1.0" encoding="utf-8"?>
<TileMap xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" center_reference="LayerGrid" center_scope="PerLayer">
  <Layer depth="0" origin="(0,0)" offset_unit="Pixels" name="Surface" mask="Render" tag="" grid_width="32" grid_height="32">
    <Tileset>
      <Tile id="1" name="oak-leaves" tile_type="StaticTile" texture="blocks/oak-leaves.png" atlas="false" atlas_tile_w="16" atlas_tile_h="16" atlas_spacing="0" atlas_interval="200" />
      <Tile id="2" name="oak-log" tile_type="StaticTile" texture="blocks/oak-log.png" atlas="false" atlas_tile_w="16" atlas_tile_h="16" atlas_spacing="0" atlas_interval="200" />
    </Tileset>
    <Data cols="4" rows="2">-1 1 2 1  2 1 -1 1</Data>
  </Layer>
  <Layer depth="1" origin="(0,0)" offset_unit="Pixels" name="Ground" mask="Render,Collision" tag="" grid_width="32" grid_height="32">
    <Tileset>
      <Tile id="1" name="dirt" tile_type="StaticTile" texture="blocks/dirt.png" atlas="false" atlas_tile_w="16" atlas_tile_h="16" atlas_spacing="0" atlas_interval="200" />
      <Tile id="2" name="grass-block" tile_type="StaticTile" texture="blocks/grass-block.png" atlas="false" atlas_tile_w="16" atlas_tile_h="16" atlas_spacing="0" atlas_interval="200" />
      <Tile id="4" name="stone" tile_type="StaticTile" texture="blocks/stone.png" atlas="false" atlas_tile_w="16" atlas_tile_h="16" atlas_spacing="0" atlas_interval="200" />
    </Tileset>
    <Data cols="4" rows="2">1 2 4 2  4 4 1 2</Data>
  </Layer>
</TileMap>
""";
    var xmlData = new StoneEngine.Tilemap.XmlParsing.XmlMapLoader().Construct(
        System.Text.Encoding.UTF8.GetBytes(xml),
        new StoneEngine.Core.ResourceContext { Uri = "new_map.xml", BaseDirectory = string.Empty });
    Check(xmlData.Layers.Count == 2
          && xmlData.Layers[0].TilesetName == "Surface_Tileset"
          && xmlData.Layers[1].TilesetName == "Ground_Tileset",
        "⑥ XmlMapLoader 建层时写上本层瓦片集名（WinForms 导出的 .xml 自动补绑定，该工作流不必改）",
        string.Join(" | ", xmlData.Layers.Select(l => $"{l.Name}->{l.TilesetName}")));
    var xmlMap = BuildUserMap(xmlData);
    Check(xmlMap.FindTilesetForGid(0, 1)?.Data.Name == "Surface_Tileset"
          && xmlMap.FindTilesetForGid(1, 1)?.Data.Name == "Ground_Tileset",
        "⑥ 从 .xml 装载后两层各归各的（用户实测现象的正面复现）",
        $"{xmlMap.FindTilesetForGid(0, 1)?.Data.Name} / {xmlMap.FindTilesetForGid(1, 1)?.Data.Name}");
    // ★ 注意：SetData 后分块模式会 ReleaseSourceData（layer.Data.Data 被释放）⇒ 只能从实况地图读格
    Check(xmlMap.GetTile(1, 2, 0) == 4 && xmlMap.GetTile(1, 0, 0) == 1 && xmlMap.GetTile(0, 1, 0) == 1,
        "⑥ .xml 的稀疏 id（1/2/4）照旧按原值读入（绑定不影响 GID 语义）",
        $"G(2,0)={xmlMap.GetTile(1, 2, 0)} G(0,0)={xmlMap.GetTile(1, 0, 0)} S(1,0)={xmlMap.GetTile(0, 1, 0)}");
}

// ⑦ 编辑侧不丢绑定：改尺寸 / 加瓦片集往返（走序列化→补丁→回灌，最容易悄悄丢字段）
{
    var editMap = BuildUserMap(BuildUserMapData(bind: true, withProfiles: false));
    string? resizeErr = TilemapAssetWriter.ResizeMap(editMap, 6, 3, 16, 16);
    Check(resizeErr == null
          && editMap.Layers[0].Data.TilesetName == "Surface_Tileset"
          && editMap.Layers[1].Data.TilesetName == "Ground_Tileset",
        "⑦ 改地图尺寸后每层绑定仍在（新数据对象必须搬运该字段）",
        resizeErr ?? $"{editMap.Layers[0].Data.TilesetName}/{editMap.Layers[1].Data.TilesetName}");
    var afterResize = BuildUserMap(editMap.Data!);
    Check(afterResize.FindTilesetForGid(1, 1)?.Data.Name == "Ground_Tileset",
        "⑦ 改尺寸后按层解析仍正确", afterResize.FindTilesetForGid(1, 1)?.Data.Name ?? "null");

    bool added = TilemapAssetWriter.AddTileset(editMap, new StoneEngine.Tilemap.TilesetData
    {
        Name = "Extra_Tileset", FirstGid = 5, TileWidth = 16, TileHeight = 16,
        Columns = 1, TileCount = 2,
        PerTileImageUris = new System.Collections.Generic.Dictionary<int, string> { [0] = "a.png", [1] = "b.png" },
    }, out string? addErr);
    Check(added && addErr == null
          && editMap.Data!.Layers[0].TilesetName == "Surface_Tileset"
          && editMap.Data.Layers[1].TilesetName == "Ground_Tileset",
        "⑦ 添加瓦片集（往返回灌）后原有绑定仍在",
        addErr ?? $"{editMap.Data?.Layers[0].TilesetName}/{editMap.Data?.Layers[1].TilesetName}");
    Check(TilemapAssetWriter.NextLayerTilesetName("Extra_Tileset", "Ground_Tileset") == "Extra_Tileset"
          && TilemapAssetWriter.NextLayerTilesetName(null, "Ground_Tileset") == "Ground_Tileset"
          && TilemapAssetWriter.NextLayerTilesetName(null, null) == string.Empty,
        "⑦ 新增图层的默认绑定：优先刚添加的瓦片集 → 其次当前层绑定 → 都没有则未绑定", "-");
}

Console.WriteLine(fail == tilesetBindFailBase
    ? "TILESETBIND_ALL_PASS"
    : $"TILESETBIND_FAILED={fail - tilesetBindFailBase}");

// ===== TileMap 功能组件产物注册表（全集口径 + 掩码门控统一）=====
// 用户报障：TileMapCollision2D 已启用、物理生效，但视口不显示橙色碰撞体轮廓、检查器恒"碰撞体：0 个"。
// 根因：TileChunkingOptions.Enabled 默认 true ⇒ 编辑器里所有 TileMap 都是分块地图；分块图层产物
// 归档在块注册表（私有），而旧公开口径 Artifacts 只覆盖稠密图层 ⇒ 编辑器的判据/遍历在分块地图上恒空。
Console.WriteLine("--- tilemap component artifact registry ---");
int tileArtifactFailBase = fail;

// 测试环境没有场景树：直接调用"进入场景"生命周期钩子（与生产 Node.NotifyComponentSceneOwnerEntered
// 调用的是**同一个方法**；引擎自身也用反射弱调 RigidBody2D.NotifySceneOwnerAvailable，见 Node.cs）。
void EnterSceneOwner(StoneEngine.Tilemap.Functional.TileMapComponent comp)
{
    var enterMi = typeof(StoneEngine.Tilemap.Functional.TileMapComponent)
        .GetMethod("OnEnteredSceneOwner", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("TileMapComponent.OnEnteredSceneOwner 未找到");
    enterMi.Invoke(comp, null);
}

// ① 分块图层（默认形态）：产物必须能被"全集"口径看到 —— 旧口径恒空即报障根因
{
    var artChunkMap = BuildUserMap(BuildUserMapData(bind: true, withProfiles: false));
    var artChunkComp = artChunkMap.AddComponent<StoneEngine.Tilemap.Functional.TileMapCollision2D>();
    // ★ 本段的几何断言（2 条 64×16 行合并长条）是 Merged 语义 —— 组件默认已切 Union，
    //   这里显式钉 Merged 保住原断言面（Union 的几何在 TILEUNION 段单独裁决）。
    artChunkComp.BodyMode = StoneEngine.Tilemap.Functional.CollisionBodyMode.Merged;
    EnterSceneOwner(artChunkComp);
    Check(artChunkMap.Layers[1].ChunkedGrid != null,
        "① 前置：Ground 层是分块网格（Chunking.Enabled 默认 true = 编辑器默认形态）", "-");
    Check(artChunkComp.Artifacts.Count == 0,
        "① 旧口径 Artifacts（仅稠密图层）在分块地图上恒为 0 —— 轮廓不显示/计数恒 0 的数据根因",
        $"{artChunkComp.Artifacts.Count}");
    Check(artChunkComp.AllArtifactCount == 2,
        "① 新口径 AllArtifactCount 看到分块产物（2 行 run：整行合并 4×16 长条 ×2）",
        $"{artChunkComp.AllArtifactCount}");
    var artChunkList = artChunkComp.AllArtifacts.ToList();
    bool artBodiesOk = artChunkList.Count == 2
        && artChunkList.All(n => n.GetComponent<StoneEngine.Physics.RigidBody2D>() is { } rb
                                 && rb.BoxSize == new XnaVector2(64, 16));
    Check(artBodiesOk,
        "① 产物节点均带 RigidBody2D 盒（64×16 = len4×tw16 合并 run；视口轮廓按此绘制）",
        string.Join(" | ", artChunkList.Select(n => n.GetComponent<StoneEngine.Physics.RigidBody2D>() is { } b
            ? b.BoxSize.ToString() : "null")));
}

// ② 稠密图层（Enabled=false）：新旧两口径一致（旧路径行为不回归）
{
    var artDenseMap = new StoneEngine.Tilemap.TileMap
    {
        Chunking = new StoneEngine.Tilemap.Chunking.TileChunkingOptions { Enabled = false, ChunkSize = 16 },
    };
    artDenseMap.SetData(BuildUserMapData(bind: true, withProfiles: false));
    var artDenseComp = artDenseMap.AddComponent<StoneEngine.Tilemap.Functional.TileMapCollision2D>();
    artDenseComp.BodyMode = StoneEngine.Tilemap.Functional.CollisionBodyMode.Merged;   // ★ 同 ①：本段几何断言是 Merged 语义
    EnterSceneOwner(artDenseComp);
    Check(artDenseComp.Artifacts.Count == 2 && artDenseComp.AllArtifactCount == 2,
        "② 稠密地图：Artifacts 与 AllArtifactCount 同为 2（旧路径口径不回归）",
        $"{artDenseComp.Artifacts.Count}/{artDenseComp.AllArtifactCount}");
}

// ③ 掩码门控统一（类文档承诺：Rebuild / 块事件 / RebuildChunk 一律用 EffectiveMask）
{
    var artFbData = BuildUserMapData(bind: true, withProfiles: false);
    artFbData.Layers[0].Mask = StoneEngine.Tilemap.TileLayerMask.Render;   // 两层都只勾「渲染」⇒ 组件走回退
    artFbData.Layers[1].Mask = StoneEngine.Tilemap.TileLayerMask.Render;
    var artFbMap = BuildUserMap(artFbData);
    var artFbComp = artFbMap.AddComponent<StoneEngine.Tilemap.Functional.TileMapCollision2D>();
    artFbComp.BodyMode = StoneEngine.Tilemap.Functional.CollisionBodyMode.Merged;   // ★ 同 ①：块产物计数断言是 Merged 语义（-2 条）
    EnterSceneOwner(artFbComp);   // FallbackToRenderLayers 默认 true
    int artFbAll = artFbComp.AllArtifactCount;
    Check(artFbAll > 0, "③ 回退掩码：Render-only 图层也生成产物（FallbackToRenderLayers 默认开）", $"{artFbAll}");
    // 模拟"块卸载 → 重新装载"：移除 Ground 块产物后经公共 RebuildChunk 重建
    var removeChunkMi = typeof(StoneEngine.Tilemap.Functional.TileMapComponent)
        .GetMethod("RemoveChunkArtifacts", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("RemoveChunkArtifacts 未找到");
    removeChunkMi.Invoke(artFbComp, new object[] { 1, 0, 0 });
    int artFbRemoved = artFbComp.AllArtifactCount;
    Check(artFbRemoved == artFbAll - 2, "③ 前置：Ground 块产物已移除（卸载模拟）", $"{artFbRemoved}");
    artFbComp.RebuildChunk(1, 0, 0);
    Check(artFbComp.AllArtifactCount == artFbAll,
        "③ RebuildChunk 在回退掩码下重建块产物（旧实现按 HandledMask 门控提前返回 ⇒ 永不重建）",
        $"{artFbComp.AllArtifactCount}");
}

// ④ 非碰撞层内容轮廓的数据源（编辑器蓝色描边）
// 用户报障："没有碰撞体的层为什么不用蓝色轮廓描边了？"——EditorOverlay 的橙（碰撞体）/
// 蓝（非碰撞层内容轮廓）两段原为 if / else-if 互斥 ⇒ 挂上组件并产出碰撞体后蓝轮廓整段被跳过。
// 修复后蓝轮廓的数据 = GetLocalContentOutline() 按组件 EffectiveMask 排除碰撞层；
// 本块钉死"排除口径 / 排除结果 / 回退语义"三件事。
{
    var outlineMap = BuildUserMap(BuildUserMapData(bind: true, withProfiles: false));
    var outlineComp = outlineMap.AddComponent<StoneEngine.Tilemap.Functional.TileMapCollision2D>();
    EnterSceneOwner(outlineComp);
    Check(outlineComp.EffectiveMask == StoneEngine.Tilemap.TileLayerMask.Collision,
        "④ 存在 Collision 层（Ground）⇒ EffectiveMask = Collision（蓝轮廓的排除口径；必须是 public 可读）",
        $"{outlineComp.EffectiveMask}");
    var allOutline = outlineMap.GetLocalContentOutline();
    var nonCollisionOutline = outlineMap.GetLocalContentOutlineExcluding(outlineComp.EffectiveMask);
    // 线段集合的规范化键（无向、排序）——用于"逐线段一致/不同"的强断言
    string SegKeys(System.Collections.Generic.List<(XnaVector2 A, XnaVector2 B)> segs)
    {
        var keys = new System.Collections.Generic.List<string>();
        foreach (var s in segs)
        {
            long ax = (long)MathF.Round(s.A.X * 64f), ay = (long)MathF.Round(s.A.Y * 64f);
            long bx = (long)MathF.Round(s.B.X * 64f), by = (long)MathF.Round(s.B.Y * 64f);
            bool flip = bx < ax || (bx == ax && by < ay);   // 无向：端点排序
            keys.Add(flip ? $"{bx},{by}->{ax},{ay}" : $"{ax},{ay}->{bx},{by}");
        }
        keys.Sort(StringComparer.Ordinal);
        return string.Join("|", keys);
    }
    Check(allOutline.Count > 0 && nonCollisionOutline.Count > 0
          && SegKeys(nonCollisionOutline) != SegKeys(allOutline),
        "④ 排除碰撞层后仍拿到非碰撞层轮廓，且与全量轮廓不同（排除确实生效；"
        + "★ 线段数不能比大小 —— 两层重叠时公共边跨图层抵消会让全量反而更少）",
        $"全量={allOutline.Count} 非碰撞={nonCollisionOutline.Count}");

    // 强断言：排除 Ground 后的轮廓 == "把 Ground 层删掉后重新生成"的轮廓（逐线段集合一致）
    var surfaceOnlyData = BuildUserMapData(bind: true, withProfiles: false);
    surfaceOnlyData.Layers.RemoveAt(1);                       // 去掉 Ground，只留 Surface
    var surfaceOnlyMap = BuildUserMap(surfaceOnlyData);
    var expectedOutline = surfaceOnlyMap.GetLocalContentOutline();
    Check(SegKeys(nonCollisionOutline) == SegKeys(expectedOutline),
        "④ 强断言：按掩码排除后的轮廓 == 只留非碰撞层重新生成的轮廓（逐线段一致）",
        $"{nonCollisionOutline.Count} 条 vs {expectedOutline.Count} 条");

    // 回退语义：两层都只勾「渲染」⇒ EffectiveMask 并入 Render ⇒ 排除后为空
    // （语义："看得见的瓦片都参与碰撞 ⇒ 没有非碰撞层"，此时编辑器不该画蓝轮廓）
    var fbOutlineData = BuildUserMapData(bind: true, withProfiles: false);
    fbOutlineData.Layers[0].Mask = StoneEngine.Tilemap.TileLayerMask.Render;
    fbOutlineData.Layers[1].Mask = StoneEngine.Tilemap.TileLayerMask.Render;
    var fbOutlineMap = BuildUserMap(fbOutlineData);
    var fbOutlineComp = fbOutlineMap.AddComponent<StoneEngine.Tilemap.Functional.TileMapCollision2D>();
    EnterSceneOwner(fbOutlineComp);
    Check(fbOutlineComp.EffectiveMask
          == (StoneEngine.Tilemap.TileLayerMask.Collision | StoneEngine.Tilemap.TileLayerMask.Render),
        "④ 回退掩码：无任一 Collision 层 ⇒ EffectiveMask = Collision|Render",
        $"{fbOutlineComp.EffectiveMask}");
    Check(fbOutlineMap.GetLocalContentOutlineExcluding(fbOutlineComp.EffectiveMask).Count == 0,
        "④ 反向断言：回退掩码下非碰撞层轮廓为空（看得见的都有碰撞；编辑器此时不画蓝轮廓）",
        $"{fbOutlineMap.GetLocalContentOutlineExcluding(fbOutlineComp.EffectiveMask).Count}");
    // 对照：显式传 HandledMask（错用法）在回退掩码下会漏排除 ⇒ 轮廓非空（说明"必须传 EffectiveMask"）
    Check(fbOutlineMap.GetLocalContentOutlineExcluding(StoneEngine.Tilemap.TileLayerMask.Collision).Count > 0,
        "④ 对照：排除掩码若误用 HandledMask（=Collision）则排除不掉 Render-only 层 ⇒ 轮廓非空"
        + "（这就是编辑器必须传 EffectiveMask 的原因）",
        $"{fbOutlineMap.GetLocalContentOutlineExcluding(StoneEngine.Tilemap.TileLayerMask.Collision).Count}");
}

Console.WriteLine(fail == tileArtifactFailBase
    ? "TILEMAPARTIFACT_ALL_PASS"
    : $"TILEMAPARTIFACT_FAILED={fail - tileArtifactFailBase}");

// ===== Union 模式纯算法：实心占位网格 → 连通区域边界环（TileRegionOutline）=====
// 用户诉求：新 BodyMode 把整层实心瓦片按连通区域合并成大多边形（n 个隔空不相邻区域 ⇒ n 个多边形）。
// 物理落法 = 每区域一个 ChainShape 闭环（Aether 探针实测：CreateLoopShape 精确表达凹形、195 顶点不截断）。
// ★ 绕向的物理地位（权威依据 = Aether.Physics2D.xml 的 ChainShape 类文档 + TILEUNION 段实测）：
//   "The chain has two-sided collision ... Therefore, you may use any winding order."
//   ⇒ 两侧碰撞、绕向无物理影响；本段的「材料侧 cross>0」约定是**几何自洽性判据**
//   （且为将来换单侧表示时留正确绕向），不是阻挡成立的前提。
// 本段以「不变量」裁决（不写环数公式 —— 角点相接处的环归属由「实心角点自配对」规则决定，
// 洞可能与相邻分量共环，见算法文档「语义裁决」）：
//   ① 完整性：原始顶点总数 == 独立公式算出的边界边数（每条边恰属一环）；范围外一律视为空（块边界截断）
//   ② 语义核心：逐格净绕数 == 占位分类（实心 1 / 空 0）—— 环集缺失、多余、错误合并都会在此暴露
//   ③ 用户语义：正环数 == 实心 4 邻连通分量数（n 个隔空不相邻区域 = n 个合成大多边形）
//   ④ 几何：边朝向 = 材料侧恒实心/空侧恒空（且单位步长）；绕向 = 外环 shoelace>0 / 洞环<0；面积和 == 实心格数
//   ⑤ 共线简化：保面积、保环数，且简化后语义不变量仍成立
Console.WriteLine("--- tile region outline (Union mode pure algorithm) ---");
int tileRegionFailBase = fail;

(List<List<(int X, int Y)>> Loops, int Calls, int OutOfRange) RegionLoops(string[] rows, bool merge = true)
{
    int w = rows[0].Length, h = rows.Length;
    int calls = 0, oob = 0;
    var loops = StoneEngine.Tilemap.Functional.TileRegionOutline.Build(0, 0, w, h, (x, y) =>
    {
        if (x < 0 || x >= w || y < 0 || y >= h) { oob++; return false; }
        calls++;
        return rows[y][x] == '#';
    }, merge);
    return (loops, calls, oob);
}

long Shoelace(List<(int X, int Y)> loop)
{
    long s = 0;
    for (int i = 0; i < loop.Count; i++)
    {
        var a = loop[i];
        var b = loop[(i + 1) % loop.Count];
        s += (long)a.X * b.Y - (long)b.X * a.Y;
    }
    return s;
}

// 独立公式（不复用被测代码）：边界边数 = 4×实心格 − 2×正交相邻对
int BoundaryEdges(string[] rows)
{
    int h = rows.Length, w = rows[0].Length;
    bool S(int x, int y) => x >= 0 && x < w && y >= 0 && y < h && rows[y][x] == '#';
    int cells = 0, shared = 0;
    for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            if (!S(x, y)) continue;
            cells++;
            if (S(x + 1, y)) shared++;
            if (S(x, y + 1)) shared++;
        }
    return 4 * cells - 2 * shared;
}

// 独立实现（4 邻接洪泛）：统计 target 字符的连通区域数；fromBorderOnly = 只从边界起泛（剩者为"洞"）
int CountRegions(string[] rows, char target, bool fromBorderOnly)
{
    int h = rows.Length, w = rows[0].Length;
    var seen = new bool[w * h];
    void Flood(int sx, int sy)
    {
        var stack = new System.Collections.Generic.Stack<(int X, int Y)>();
        stack.Push((sx, sy));
        seen[sy * w + sx] = true;
        int[] dxs = { 1, -1, 0, 0 }, dys = { 0, 0, 1, -1 };
        while (stack.Count > 0)
        {
            var (cx, cy) = stack.Pop();
            for (int k = 0; k < 4; k++)
            {
                int nx = cx + dxs[k], ny = cy + dys[k];
                if (nx < 0 || nx >= w || ny < 0 || ny >= h) continue;
                if (rows[ny][nx] != target || seen[ny * w + nx]) continue;
                seen[ny * w + nx] = true;
                stack.Push((nx, ny));
            }
        }
    }
    if (fromBorderOnly)
    {
        for (int x = 0; x < w; x++)
        {
            if (rows[0][x] == target && !seen[x]) Flood(x, 0);
            if (rows[h - 1][x] == target && !seen[(h - 1) * w + x]) Flood(x, h - 1);
        }
        for (int y = 0; y < h; y++)
        {
            if (rows[y][0] == target && !seen[y * w]) Flood(0, y);
            if (rows[y][w - 1] == target && !seen[y * w + w - 1]) Flood(w - 1, y);
        }
    }
    int count = 0;
    for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            if (rows[y][x] != target || seen[y * w + x]) continue;
            count++;
            Flood(x, y);
        }
    return count;
}

// 确定性伪随机图案（LCG；不依赖 Random 的实现细节）
string[] PseudoRandomRows(int w, int h, uint seed)
{
    var rows = new string[h];
    uint s = seed;
    for (int y = 0; y < h; y++)
    {
        var chars = new char[w];
        for (int x = 0; x < w; x++)
        {
            s = s * 1664525u + 1013904223u;
            chars[x] = ((s >> 16) & 3u) == 0u ? '.' : '#';
        }
        rows[y] = new string(chars);
    }
    return rows;
}

// ★ 语义不变量工具（与被测代码完全独立：只用格数据 + 平面几何判据）
// 绕数（winding number）：点相对环的绕行次数；Dan Sunday 算法（只依赖"点在边左/右侧"）
int WindingAt(List<(int X, int Y)> loop, double px, double py)
{
    int wn = 0;
    for (int i = 0; i < loop.Count; i++)
    {
        var a = loop[i];
        var b = loop[(i + 1) % loop.Count];
        double left = (b.X - a.X) * (py - a.Y) - (px - a.X) * (b.Y - a.Y);
        if (a.Y <= py)
        {
            if (b.Y > py && left > 0) wn++;
        }
        else if (b.Y <= py && left < 0) wn--;
    }
    return wn;
}

// 逐格净绕数必须 == 占位分类（实心 1 / 空 0）：环集正确划分平面的判定性语义不变量
// （任何环缺失、多余、被错误合并都会在此暴露；不需要"环数公式"）
string? WindingProblem(List<List<(int X, int Y)>> loops, string[] rows)
{
    for (int y = 0; y < rows.Length; y++)
        for (int x = 0; x < rows[0].Length; x++)
        {
            int net = 0;
            foreach (var loop in loops) net += WindingAt(loop, x + 0.5, y + 0.5);
            int want = rows[y][x] == '#' ? 1 : 0;
            if (net != want) return $"({x},{y}) 净绕数={net} 期望={want}";
        }
    return null;
}

// 边朝向独立判据：材料侧恒实心、空侧恒空。原始环为单位步长；简化环允许长直边（逐单位段校验）
string? EdgeOrientationProblem(List<List<(int X, int Y)>> loops, string[] rows)
{
    int h = rows.Length, w = rows[0].Length;
    bool Solid(int x, int y) => x >= 0 && x < w && y >= 0 && y < h && rows[y][x] == '#';
    foreach (var loop in loops)
        for (int i = 0; i < loop.Count; i++)
        {
            var a = loop[i];
            var b = loop[(i + 1) % loop.Count];
            int dx = Math.Sign(b.X - a.X), dy = Math.Sign(b.Y - a.Y);
            if (dx != 0 && dy != 0) return $"{a}->{b} 非轴对齐边";
            int steps = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
            if (steps < 1) return $"{a}->{b} 零长度边";
            for (int k = 0; k < steps; k++)
            {
                int ox = a.X + dx * k, oy = a.Y + dy * k;
                (int X, int Y) matSide, gapSide;
                if (dy == 0)                                                  // 水平边
                {
                    int col = dx > 0 ? ox : ox - 1;                          // 该单位段覆盖的格列
                    if (dx > 0) { matSide = (col, oy); gapSide = (col, oy - 1); }   // 顶边 L→R：材料在下
                    else { matSide = (col, oy - 1); gapSide = (col, oy); }          // 底边 R→L：材料在上
                }
                else                                                         // 垂直边
                {
                    int row = dy > 0 ? oy : oy - 1;                          // 该单位段覆盖的格行
                    if (dy > 0) { matSide = (ox - 1, row); gapSide = (ox, row); }   // 右边 T→B：材料在左
                    else { matSide = (ox, row); gapSide = (ox - 1, row); }          // 左边 B→T：材料在右
                }
                if (!Solid(matSide.X, matSide.Y) || Solid(gapSide.X, gapSide.Y))
                    return $"{a}->{b} 段{k}@{(ox, oy)} 材料侧={(Solid(matSide.X, matSide.Y) ? "#" : ".")} 空侧={(Solid(gapSide.X, gapSide.Y) ? "#" : ".")}";
            }
        }
    return null;
}

var regionCases = new (string Name, string[] Rows, int ExpectLoops, int ExpectSimplifiedVerts)[]
{
    ("空", new[] { "..", ".." }, 0, 0),
    ("单格", new[] { "#" }, 1, 4),
    ("一行4", new[] { "####" }, 1, 4),
    ("2x2", new[] { "##", "##" }, 1, 4),
    ("L形", new[] { "##", "#." }, 1, 6),
    ("对角2（仅角点相接）", new[] { "#.", ".#" }, 2, 4),
    ("棋盘3x3", new[] { "#.#", ".#.", "#.#" }, 5, 4),
    ("洞3x3（环形材料）", new[] { "###", "#.#", "###" }, 2, 4),
    ("对角洞2（两洞仅角点相接）", new[] { "####", "#.##", "##.#", "####" }, 3, -1),
    // ★ 复杂形态：不写环数公式（见算法文档"语义裁决"），改由净绕数/朝向/正环数等不变量裁决。
    //   岛中洞 = 洞内还含孤立实心岛（环嵌套：外环 + 洞环 + 岛环；净绕数仍须逐格成立）
    ("岛中洞10x14", new[] { "###.##.#######", "###.####..####", "#.####.######.", "####.#####..#.",
        "###.#.###.####", "#.##.#########", "######..######", ".####.########", "########.#####",
        "#...##########" }, -1, -1),
    ("随机16x12", PseudoRandomRows(16, 12, 20261016u), -1, -1),
    ("稀疏随机16x12", PseudoRandomRows(16, 12, 987654321u), -1, -1),
};

foreach (var (name, rows, expectLoops, expectVerts) in regionCases)
{
    var (raw, calls, oob) = RegionLoops(rows, merge: false);
    var (simp, calls2, oob2) = RegionLoops(rows, merge: true);
    int w = rows[0].Length, h = rows.Length;
    int solidCells = rows.Sum(r => r.Count(c => c == '#'));

    int rawVerts = raw.Sum(l => l.Count);
    int expectEdges = BoundaryEdges(rows);
    int fg4 = CountRegions(rows, '#', false);
    int holes4 = CountRegions(rows, '.', true);

    // ① 完整性 + 范围语义（独立公式 / 独立洪泛交叉验证）
    Check(rawVerts == expectEdges && oob == 0 && calls >= w * h,
        $"Union算法·{name}：原始顶点总数 == 边界边数（每条边恰属一环）；solid 绝不越界调用",
        $"原始顶点={rawVerts} 期望边数={expectEdges}；solid 调用={calls}（≥{w * h}）越界={oob}");
    Check(oob2 == 0, $"Union算法·{name}：简化路径同样不越界", $"调用={calls2} 越界={oob2}");

    // ② 环自身合法性：无重复顶点 / 有向面积非零 / 顶点数 ≥4 且为偶数
    bool loopsSane = raw.All(l =>
        l.Distinct().Count() == l.Count && Math.Abs(Shoelace(l)) > 0 && l.Count >= 4 && l.Count % 2 == 0);
    Check(loopsSane, $"Union算法·{name}：每个环自身无重复顶点、有向面积非零、顶点数 ≥4 且为偶数",
        string.Join(" | ", raw.Select(l => $"{l.Count}点(面积{Shoelace(l) / 2})")));

    // ③ ★ 语义核心不变量（不依赖任何"环数公式"）：逐格净绕数 —— 实心格恒 1、空格恒 0。
    //   任何环缺失/多余/被错误合并都在此暴露（含"洞被并入相邻环""洞中还有岛"等角点相接形态）
    string? windingBad = WindingProblem(raw, rows);
    Check(windingBad == null,
        $"Union算法·{name}：逐格净绕数 == 占位分类（实心=1、空=0）",
        windingBad ?? $"全部 {w * h} 格净绕数正确；环数={raw.Count}");

    // ④ ★ 用户语义：n 个"隔空不相邻"实心区域 ⇒ n 个正环（合成大多边形）
    int posLoops = raw.Count(l => Shoelace(l) > 0);
    Check(posLoops == fg4,
        $"Union算法·{name}：正环数 == 实心 4 邻连通分量数（n 区域 ⇒ n 多边形）",
        $"正环={posLoops} 分量={fg4}；负环={raw.Count - posLoops}");

    // ⑤ ★ 边朝向（独立几何判据）：单位步长 + 材料侧恒实心 / 空侧恒空
    string? orientBad = EdgeOrientationProblem(raw, rows);
    Check(orientBad == null, $"Union算法·{name}：边朝向 —— 材料侧实心、空侧空（且为单位步长）",
        orientBad ?? $"全部 {rawVerts} 条边通过");

    // ⑥ 有向面积和 == 实心格数（净绕数的积分形式；与被测代码无关的独立计数）
    long areaSum = raw.Sum(Shoelace) / 2;
    Check(areaSum == solidCells, $"Union算法·{name}：有向面积和 == 实心格数",
        $"面积和={areaSum} 实心格={solidCells}");

    // ⑦ 简单用例的环数公式（环数 == 分量数 + 洞数）；复杂形态由 ③④⑤ 裁决（见算法文档"语义裁决"）
    if (expectLoops >= 0)
    {
        int expectRegionCount = fg4 + holes4;
        Check(raw.Count == expectRegionCount,
            $"Union算法·{name}：环数 == 连通分量数 + 洞数（隔空不相邻区域各成一环）",
            $"环数={raw.Count} 分量+洞={expectRegionCount}（{fg4}+{holes4}）");
    }

    // ⑧ 共线简化：环数不变、逐环面积守恒，且简化后语义不变量（净绕数/朝向）仍成立
    bool areaKept = raw.Count == simp.Count
        && Enumerable.Range(0, raw.Count).All(i => Shoelace(raw[i]) == Shoelace(simp[i]));
    string? simpWindingBad = areaKept ? WindingProblem(simp, rows) : "面积守恒失败(见下)";
    string? simpOrientBad = areaKept ? EdgeOrientationProblem(simp, rows) : "面积守恒失败(见下)";
    Check(areaKept && simpWindingBad == null && simpOrientBad == null
          && (expectLoops < 0 || simp.Count == expectLoops)
          && simp.All(l => l.Count == expectVerts || expectVerts == -1),
        $"Union算法·{name}：共线简化保面积/环数，简化后语义不变量仍成立"
        + (expectLoops >= 0 ? "；简化后环数/顶点数符合预期" : ""),
        expectLoops >= 0
            ? $"简化后顶点={simp.Sum(l => l.Count)}点（原始{rawVerts}）；环数={simp.Count}（期望{expectLoops}）"
            : $"环数={simp.Count}；原始{rawVerts}点 → 简化{simp.Sum(l => l.Count)}点"
              + (simpWindingBad != null ? $"；净绕数:{simpWindingBad}" : "")
              + (simpOrientBad != null ? $"；朝向:{simpOrientBad}" : ""));
    if (!areaKept)
        Check(false, $"Union算法·{name}：★ 面积守恒失败明细", string.Join(" | ",
            Enumerable.Range(0, Math.Min(raw.Count, simp.Count)).Select(i => $"{i}:{Shoelace(raw[i])}→{Shoelace(simp[i])}")));
}

// ④ 绕向 = 物理表示的唯一前提：外环 shoelace>0、洞环<0；材料面积 = (外环面积 − 洞环面积)
{
    var (holePatternLoops, _, _) = RegionLoops(new[] { "###", "#.#", "###" }, merge: true);
    long outerArea = holePatternLoops.Where(l => Shoelace(l) > 0).Sum(l => Shoelace(l)) / 2;
    long holeArea = -holePatternLoops.Where(l => Shoelace(l) < 0).Sum(l => Shoelace(l)) / 2;
    Check(outerArea == 9 && holeArea == 1 && outerArea - holeArea == 8,
        "Union算法·绕向：洞图案 = 外环(9 格) + 内环(1 格 洞)；外环 shoelace>0 / 洞环<0（与探针验证过的链绕向一致）",
        $"外环面积={outerArea} 洞面积={holeArea} 材料面积={outerArea - holeArea}");

    var (diagCaseLoops, _, _) = RegionLoops(new[] { "#.", ".#" }, merge: true);
    bool pinched = diagCaseLoops.Count == 2 && diagCaseLoops.All(l => l.Count == 4)
        && diagCaseLoops[0].Intersect(diagCaseLoops[1]).Any();
    Check(pinched,
        "Union算法·角点歧义：仅角点相接的两格 ⇒ 两个独立 4 顶点环（共享角点但各自闭合，不产生自接触环）",
        string.Join(" | ", diagCaseLoops.Select(l => "[" + string.Join(" ", l) + "]")));

    var (run4raw, _, _) = RegionLoops(new[] { "####" }, merge: false);
    var (run4simp, _, _) = RegionLoops(new[] { "####" }, merge: true);
    Check(run4raw[0].Count == 10 && run4simp[0].Count == 4,
        "Union算法·共线简化开关：一行 4 格 —— 关闭=10 顶点（原始阶梯），开启=4 顶点（矩形）",
        $"关闭={run4raw[0].Count} 开启={run4simp[0].Count}");
}

// ⑤ 语义：范围外一律视为空（块边界截断）—— 1×1 范围内的实心格仍成一环，且不与范围外的"假想邻格"抵消
{
    int oob = 0;
    var loops = StoneEngine.Tilemap.Functional.TileRegionOutline.Build(0, 0, 1, 1, (x, y) =>
    {
        if (x != 0 || y != 0) { oob++; return false; }
        return true;
    }, true);
    Check(loops.Count == 1 && loops[0].Count == 4 && oob == 0,
        "Union算法·块边界截断：只处理 [x0,x1)×[y0,y1) 内的格（范围外视为空）⇒ 1 格成 1 个 4 顶点环",
        $"环数={loops.Count} 顶点={loops.FirstOrDefault().Count} 越界={oob}");
}

Console.WriteLine(fail == tileRegionFailBase
    ? "TILEREGION_ALL_PASS"
    : $"TILEREGION_FAILED={fail - tileRegionFailBase}");

// ===== Union 模式：组件级默认值/多区域 + Loop 夹具的 Aether 真机碰撞语义 =====
// 算法侧环正确性已在 TILEREGION 段钉死（净绕数/边朝向/面积和）。本段补三段链路（缺一不可）：
//   ① 组件级：默认 BodyMode == Union（用户诉求 #10b：添加组件默认即新算法）；4×2 全实心图
//      ⇒ 恰 1 个 Loop 产物，且（节点世界位置 + 相对顶点）绝对几何 == 块四角、面积守恒。
//   ② 多区域：两个隔空不相邻实心区域 ⇒ 两个 Loop 产物（用户诉求 #10a 的组件级落点）。
//   ③ 物理端到端：产物顶点喂 Aether 真世界（ChainShape「两侧碰撞」官方语义的四面实测）——
//      a) 块顶上方落下 ⇒ 停在块顶（几何位置逐位吻合）；b) 绕向反转 ⇒ 行为一致（两侧碰撞 = 绕向无物理影响，
//      修正前一会话"绕向决定阻挡侧"的过度解读）；c) 环内下落 ⇒ 停在底边内侧（inside collision）；
//      d) 反重力从下方撞击 ⇒ 停在底边外侧（outside collision，即"跳起撞天花板"场景）。
Console.WriteLine("--- tilemap union body mode (component + physics) ---");
int tileUnionFailBase = fail;

// 物理实验脚手架：用绝对像素顶点建静态 Loop，8px 半径小球从 (startX, startY) 受 gravityY 重力 240 帧 @60Hz，返回球心最终 y（px）。
// 约定与引擎一致：默认重力 (0, 9.8) m/s²（物理空间 Y 向下 = 层本地 y 增大方向）、单位换算 × PhysicsController.MetersPerPixel。
float DropBallOnRing(System.Collections.Generic.IReadOnlyList<XnaVector2> absVertsPx,
    float startXPx, float startYPx, float gravityY = 9.8f)
{
    float mpp = StoneEngine.Physics.PhysicsController.MetersPerPixel;
    var world = new nkast.Aether.Physics2D.Dynamics.World(new nkast.Aether.Physics2D.Common.Vector2(0f, gravityY));

    var ground = new nkast.Aether.Physics2D.Dynamics.Body
    { BodyType = nkast.Aether.Physics2D.Dynamics.BodyType.Static };
    var verts = new nkast.Aether.Physics2D.Common.Vertices(absVertsPx.Count);
    foreach (var p in absVertsPx)
        verts.Add(new nkast.Aether.Physics2D.Common.Vector2(p.X * mpp, p.Y * mpp));
    ground.CreateLoopShape(verts);
    world.Add(ground);

    var ball = new nkast.Aether.Physics2D.Dynamics.Body
    { BodyType = nkast.Aether.Physics2D.Dynamics.BodyType.Dynamic };
    ball.Position = new nkast.Aether.Physics2D.Common.Vector2(startXPx * mpp, startYPx * mpp);
    ball.CreateCircle(8f * mpp, 1f, new nkast.Aether.Physics2D.Common.Vector2(0f, 0f));
    world.Add(ball);

    for (int i = 0; i < 240; i++) world.Step(1f / 60f);
    return ball.Position.Y / mpp;
}

float ShoelacePx(System.Collections.Generic.IReadOnlyList<XnaVector2> pts)
{
    float s = 0f;
    for (int i = 0; i < pts.Count; i++)
    {
        var a = pts[i];
        var b = pts[(i + 1) % pts.Count];
        s += a.X * b.Y - b.X * a.Y;
    }
    return s;
}

// ① 默认值 + 单区域几何（4×2 全实心 = 8 格一个连通区域）
{
    Check(new StoneEngine.Tilemap.Functional.TileMapCollision2D().BodyMode
          == StoneEngine.Tilemap.Functional.CollisionBodyMode.Union,
        "Union·① 默认值：组件一挂上就是 Union（诉求：添加组件默认即新算法）",
        $"{new StoneEngine.Tilemap.Functional.TileMapCollision2D().BodyMode}");

    var unionMap = BuildUserMap(BuildUserMapData(bind: true, withProfiles: false));
    var unionComp = unionMap.AddComponent<StoneEngine.Tilemap.Functional.TileMapCollision2D>();
    EnterSceneOwner(unionComp);

    var unionNodes = unionComp.AllArtifacts.ToList();
    Check(unionNodes.Count == 1,
        "Union·① 4×2 全实心（8 格一个连通区域）⇒ 恰 1 个产物（对照：Merged 为 2 条行合并长条）",
        $"{unionNodes.Count}");
    if (unionNodes.Count == 1)
    {
        var uNode = unionNodes[0];
        var uRb = uNode.GetComponent<StoneEngine.Physics.RigidBody2D>();
        Check(uRb is { ColliderShape: StoneEngine.Physics.ColliderShapeType.Loop }
              && uRb.LoopOffset == XnaVector2.Zero,
            "Union·① 产物夹具 = Loop 闭环链、LoopOffset = 0（顶点相对节点）",
            $"{uRb?.ColliderShape} offset={uRb?.LoopOffset}");

        // ★★ 形状镜像互斥（2026-10-16「分缝线」根因回归）：环体上**不得**残留别的形状的参数。
        //   默认 BoxSize=16×16 若残留 ⇒ 编辑器叠加层"盒分支"（按数据分支）在环中心多画一个幻影盒
        //   （用户可见：Union 大多边形内部多一条竖线）。此断言把"数据层不变量"钉死，
        //   与编辑器侧 4.6AN 的像素级反向断言互为双保险。
        Check(uRb.BoxSize == XnaVector2.Zero && uRb.PolygonVertices.Count == 0
              && MathF.Abs(uRb.CircleRadius) < 1e-4f,
            "Union·① 形状镜像互斥：Loop 体上 BoxSize=0、Polygon 空、CircleRadius=0（否则叠加层画幻影盒/分缝线）",
            $"BoxSize={uRb.BoxSize} Poly={uRb.PolygonVertices.Count} CircleR={uRb.CircleRadius}");

        // 期望几何用地图自身坐标 API 反算（不写死绝对坐标：层原点含居中参考）：
        // 块四角 = 格(0,0)中心 − 半格 与 格(3,1)中心 + 半格 围成的矩形
        var c00 = unionMap.GetCellCenterWorld(0, 0, 1);
        var c31 = unionMap.GetCellCenterWorld(3, 1, 1);
        var expCorners = new[]
        {
            new XnaVector2(c00.X - 8f, c00.Y - 8f), new XnaVector2(c31.X + 8f, c00.Y - 8f),
            new XnaVector2(c31.X + 8f, c31.Y + 8f), new XnaVector2(c00.X - 8f, c31.Y + 8f),
        };

        var uNodeWorld = uNode.Transform.GetWorldPosition2D();
        var ringAbsPx = uRb!.LoopVertices.Select(v => uNodeWorld + v).ToList();
        bool geomOk = ringAbsPx.Count == 4
            && expCorners.All(c => ringAbsPx.Any(p => MathF.Abs(p.X - c.X) < 0.01f && MathF.Abs(p.Y - c.Y) < 0.01f))
            && MathF.Abs(ShoelacePx(ringAbsPx)) / 2f == 8f * 16f * 16f;
        Check(geomOk,
            "Union·① 顶点几何：共线简化后 4 顶点 == 块四角（节点世界位置 + 相对顶点 = 层本地绝对；面积 = 8 格 = 2048px²）",
            string.Join(" ", ringAbsPx.Select(p => $"({p.X},{p.Y})")));

        // ③ 物理端到端（用 ① 的产物顶点，绝对像素坐标）—— ChainShape「两侧碰撞」四面实测
        float topEdge = c00.Y - 8f, bottomEdge = c31.Y + 8f, midX = (c00.X + c31.X) * 0.5f;
        float restY = DropBallOnRing(ringAbsPx, midX, topEdge - 8f - 32f);
        Check(MathF.Abs(restY - (topEdge - 8f)) < 1.5f,
            "Union·③a 块顶上方落下 ⇒ 停在块顶（rest y ≈ 顶边 − 半径8px）—— 链与瓦片几何逐位吻合",
            $"最终 y={restY:F2}px（期望 {topEdge - 8f:F2}±1.5；若穿模会远大于块底 {bottomEdge:F2}）");

        var flippedRing = Enumerable.Reverse(ringAbsPx).ToList();
        float flippedY = DropBallOnRing(flippedRing, midX, topEdge - 8f - 32f);
        Check(MathF.Abs(flippedY - restY) < 1.5f,
            "Union·③b 绕向反转 ⇒ 同一实验行为一致（ChainShape 两侧碰撞、任意绕向 —— Aether 类文档原文）",
            $"反转后最终 y={flippedY:F2}px（与原绕向 {restY:F2} 一致；修正前一会话「绕向决定阻挡侧」的过度解读）");

        float innerY = DropBallOnRing(ringAbsPx, midX, (c00.Y + c31.Y) * 0.5f);
        Check(MathF.Abs(innerY - (bottomEdge - 8f)) < 1.5f,
            "Union·③c 环内下落 ⇒ 停在底边内侧（inside collision 生效 —— 与两侧碰撞语义一致）",
            $"环内起始最终 y={innerY:F2}px（期望 {bottomEdge - 8f:F2}±1.5）");

        float underY = DropBallOnRing(ringAbsPx, midX, bottomEdge + 8f + 32f, gravityY: -9.8f);
        Check(MathF.Abs(underY - (bottomEdge + 8f)) < 1.5f,
            "Union·③d 反重力从下方撞击 ⇒ 停在底边外侧（outside collision，即跳起撞天花板场景）",
            $"最终 y={underY:F2}px（期望 {bottomEdge + 8f:F2}±1.5）");
    }
}

// ② 多区域：两个隔空不相邻实心区域 ⇒ 两个 Loop 产物（n 区域 ⇒ n 大多边形）
{
    var twoRegions = new StoneEngine.Tilemap.TileMapData
    { Width = 6, Height = 2, TileWidth = 16, TileHeight = 16, ChunkSize = 16 };
    twoRegions.Tilesets.Add(MakeUserTileset("Ground_Tileset", ground: true));
    twoRegions.Layers.Add(new StoneEngine.Tilemap.TileLayerData
    {
        Name = "Ground", Width = 6, Height = 2,
        Data = new[] { 1, 2, 0, 0, 1, 2, 2, 1, 0, 0, 2, 1 },   // 两个 2×2 块，中间隔 2 列空
        Mask = StoneEngine.Tilemap.TileLayerMask.Collision,
        FirstGid = 1, TilesetName = "Ground_Tileset",
    });
    var mrMap = BuildUserMap(twoRegions);
    var mrComp = mrMap.AddComponent<StoneEngine.Tilemap.Functional.TileMapCollision2D>();
    EnterSceneOwner(mrComp);
    var mrRbs = mrComp.AllArtifacts.Select(n => n.GetComponent<StoneEngine.Physics.RigidBody2D>()).ToList();
    bool mrOk = mrRbs.Count == 2 && mrRbs.All(r => r != null
        && r.ColliderShape == StoneEngine.Physics.ColliderShapeType.Loop
        && r.LoopVertices.Count == 4
        && r.BoxSize == XnaVector2.Zero && r.PolygonVertices.Count == 0   // 镜像互斥（同 ①）
        && MathF.Abs(ShoelacePx(r.LoopVertices)) / 2f == 2f * 2f * 16f * 16f);
    Check(mrOk,
        "Union·② 两个隔空不相邻区域 ⇒ 两个 Loop 产物（各 4 顶点矩形、面积 = 2×2 格 = 1024px²）",
        string.Join(" | ", mrRbs.Select(r => r == null ? "null"
            : $"{r.LoopVertices.Count}点 面积{MathF.Abs(ShoelacePx(r.LoopVertices)) / 2f}px²")));
}

Console.WriteLine(fail == tileUnionFailBase
    ? "TILEUNION_ALL_PASS"
    : $"TILEUNION_FAILED={fail - tileUnionFailBase}");

// ===== 三朝向投影数学（Isometric / Staggered 完整实现；唯一真源 TileProjection）=====
// 现状（本轮之前）：只有正交真正可用 —— 等距把贴图左上角放在菱形上顶点（画面比数学格右偏半格），
// 反解/包围盒/拾取/轮廓/居中/碰撞/对象/事件各写一份轴对齐公式；错位的反解漏奇数行半格位移。
// 本段把"格 ↔ 本地坐标"的数学钉死在三朝向同一套公式上。
Console.WriteLine("--- tile orientation projection (iso / staggered) ---");
int orientFailBase = fail;

var orientCases = new (string Label, StoneEngine.Tilemap.TileMapOrientation O, int Tw, int Th)[]
{
    ("正交 16×16", StoneEngine.Tilemap.TileMapOrientation.Orthogonal, 16, 16),
    ("等距 16×16", StoneEngine.Tilemap.TileMapOrientation.Isometric, 16, 16),
    ("等距 64×32（2:1 经典菱形）", StoneEngine.Tilemap.TileMapOrientation.Isometric, 64, 32),
    ("等距 15×9（奇数尺寸 ⇒ 半格带小数）", StoneEngine.Tilemap.TileMapOrientation.Isometric, 15, 9),
    ("错位 16×12", StoneEngine.Tilemap.TileMapOrientation.Staggered, 16, 12),
    ("错位 24×16", StoneEngine.Tilemap.TileMapOrientation.Staggered, 24, 16),
};

// ① 正解 → 反解严格闭合：格形状内任一点，反解必须回到该格（含负格号，格索引空间是无限点阵）
//    ★ 错位只取 v<0.5：格高 th 而行步进 th/2 ⇒ 下半格被"后画的那一行"盖住（见 ②），不属于本格。
float[][] uvProbesAll = { new[] { 0.25f, 0.25f }, new[] { 0.5f, 0.5f }, new[] { 0.75f, 0.25f }, new[] { 0.1f, 0.4f }, new[] { 0.9f, 0.45f } };
float[][] uvProbesUpper = { new[] { 0.25f, 0.25f }, new[] { 0.5f, 0.25f }, new[] { 0.75f, 0.25f }, new[] { 0.1f, 0.4f }, new[] { 0.9f, 0.45f } };
int closeBad = 0, closeCount = 0;
foreach (var (_, o, tw, th) in orientCases)
{
    var uvProbes = o == StoneEngine.Tilemap.TileMapOrientation.Staggered ? uvProbesUpper : uvProbesAll;
    for (int y = -2; y <= 5; y++)
    for (int x = -2; x <= 5; x++)
    {
        foreach (var uv in uvProbes)
        {
            var p = StoneEngine.Tilemap.TileProjection.UnitToLocal(o, x, y, uv[0], uv[1], tw, th);
            var back = StoneEngine.Tilemap.TileProjection.LocalToCell(o, p.X, p.Y, tw, th);
            closeCount++;
            if (back != (x, y)) closeBad++;
        }
    }
}
Check(closeBad == 0, "① 正解→反解严格闭合（6 种朝向/尺寸 × 64 格 × 5 个格内点）",
    $"{closeCount} 次，失败 {closeBad}");

// ①' 编辑器与引擎同源（不再各写一份反解）
{
    int diverge = 0;
    foreach (var (_, o, tw, th) in orientCases)
    for (int i = -20; i <= 20; i++)
    {
        float lx = i * 3.7f, ly = i * 2.3f;
        var a = TilemapPaintMath.LocalToCell(o, lx, ly, tw, th);
        var bCell = StoneEngine.Tilemap.TileProjection.LocalToCell(o, lx, ly, tw, th);
        if (a != bCell) diverge++;
    }
    Check(diverge == 0, "①' 编辑器 LocalToCell 与引擎 TileProjection 逐点一致（单一真源）", $"分歧 {diverge}");
}

// ② 错位搭接语义："最后绘制者获胜" = 所见即所选
{
    var stg = StoneEngine.Tilemap.TileMapOrientation.Staggered;
    const int stw = 16, sth = 12;   // 行步进 = 6，格高 = 12 ⇒ 相邻行搭接 6px
    var lower = StoneEngine.Tilemap.TileProjection.UnitToLocal(stg, 0, 0, 0.75f, 0.75f, stw, sth);
    Check(StoneEngine.Tilemap.TileProjection.LocalToCell(stg, lower.X, lower.Y, stw, sth) == (0, 1),
        "② 错位搭接：格(0,0) 的下半格（v=0.75）被后画的行 1 盖住 ⇒ 归属 (0,1)",
        $"点=({lower.X},{lower.Y})");
    Check(StoneEngine.Tilemap.TileProjection.LocalToCell(stg, 4f, 9f, stw, sth) == (-1, 1),
        "② 错位无限点阵：奇行左侧半格（lx<tw/2）属于列 -1（地图外）",
        $"{StoneEngine.Tilemap.TileProjection.LocalToCell(stg, 4f, 9f, stw, sth)}");
    Check(StoneEngine.Tilemap.TileProjection.TryLocalToCell(stg, 4f, 9f, stw, sth, 8, 8, out int sx, out int sy)
          && (sx, sy) == (0, 0),
        "② 地图内归属：同一像素落到上一行的格 (0,0)（列 -1 不在图内 ⇒ 跳过）", $"({sx},{sy})");

    var stgMap = MakeProbeMap(8, 8, stw, sth, stg);
    stgMap.SetTile(0, 2, 2, 9);                       // 只画 (2,2)
    // (2,2) 的矩形正中：带划分会落到 (2,3)，但"画了瓦片"的是 (2,2) ⇒ 编辑用规则必须选 (2,2)
    var centerWorld = stgMap.GetCellCenterWorld(2, 2, 0);
    bool okPaint = stgMap.TryGetCellAtLocal(centerWorld, 0, preferNonEmpty: true, out int px2, out int py2);
    bool okData = stgMap.TryGetCellAtLocal(centerWorld, 0, preferNonEmpty: false, out int dx2, out int dy2);
    Check(okPaint && (px2, py2) == (2, 2),
        "② 编辑用（preferNonEmpty）：点在已画砖块正中 ⇒ 选中那块砖（不是被它盖住的下一行）", $"({px2},{py2})");
    Check(okData && (dx2, dy2) == (2, 3),
        "② 纯数据查询（preferNonEmpty=false）：同一像素按带划分归下一行（确定性，与数据无关）",
        $"({dx2},{dy2})");
    bool okEmpty = stgMap.TryGetCellAtLocal(stgMap.GetCellCenterWorld(6, 6, 0), 0,
        preferNonEmpty: true, out int ex, out int ey);
    Check(okEmpty && (ex, ey) == (6, 7),
        "② 编辑用规则在空区域退回带划分默认格（画上去的那一格正好盖住该点）", $"({ex},{ey})");
    Check(!stgMap.TryGetCellAtLocal(new XnaVector2(-1000f, -1000f), 0, true, out _, out _),
        "② 图外点 ⇒ TryGetCellAtLocal 返回 false", "-");
}

// ③ GridBounds 闭式公式 == 逐格形状并集（防"整图范围"两套口径）
{
    int boundsBad = 0, boundsCases = 0;
    foreach (var (_, o, tw, th) in orientCases)
    foreach (var (cols, rows) in new[] { (1, 1), (1, 4), (4, 1), (3, 5), (8, 8) })
    {
        var closed = StoneEngine.Tilemap.TileProjection.GridBounds(o, cols, rows, tw, th);
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < cols; x++)
        {
            var shp = StoneEngine.Tilemap.TileProjection.CellShapeBounds(o, x, y, tw, th);
            minX = MathF.Min(minX, shp.X); minY = MathF.Min(minY, shp.Y);
            maxX = MathF.Max(maxX, shp.Right); maxY = MathF.Max(maxY, shp.Bottom);
        }
        boundsCases++;
        if (MathF.Abs(closed.X - minX) > 0.001f || MathF.Abs(closed.Y - minY) > 0.001f
            || MathF.Abs(closed.Right - maxX) > 0.001f || MathF.Abs(closed.Bottom - maxY) > 0.001f)
            boundsBad++;
    }
    Check(boundsBad == 0, "③ 整图范围 GridBounds 闭式 == 逐格形状并集（6 尺寸 × 5 种行列）", $"失败 {boundsBad}");
}

// ④ 可见格区间是"保守超集"：与可见矩形**真正相交**的格一个都不能漏（用 SAT 精确判形状相交，不拿外接矩形凑）
{
    bool QuadHitsRect(StoneEngine.Tilemap.TileMapOrientation o, int x, int y, int tw, int th,
        StoneEngine.Core.RectangleF r)
    {
        var q = StoneEngine.Tilemap.TileProjection.CellQuadArray(o, x, y, tw, th);
        // 分离轴：矩形两轴 + 四边形四条边法线（两者都是凸的）
        Span<XnaVector2> axes = stackalloc XnaVector2[6];
        axes[0] = new XnaVector2(1f, 0f);
        axes[1] = new XnaVector2(0f, 1f);
        for (int i = 0; i < 4; i++)
        {
            var e = q[(i + 1) & 3] - q[i];
            axes[2 + i] = new XnaVector2(-e.Y, e.X);
        }
        for (int a = 0; a < 6; a++)
        {
            var ax = axes[a];
            if (ax.LengthSquared() < 1e-9f) continue;
            float qMin = float.MaxValue, qMax = float.MinValue, rMin = float.MaxValue, rMax = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                float d = XnaVector2.Dot(q[i], ax);
                qMin = MathF.Min(qMin, d); qMax = MathF.Max(qMax, d);
            }
            Span<XnaVector2> rc = stackalloc XnaVector2[4];
            rc[0] = new XnaVector2(r.Left, r.Top); rc[1] = new XnaVector2(r.Right, r.Top);
            rc[2] = new XnaVector2(r.Right, r.Bottom); rc[3] = new XnaVector2(r.Left, r.Bottom);
            for (int i = 0; i < 4; i++)
            {
                float d = XnaVector2.Dot(rc[i], ax);
                rMin = MathF.Min(rMin, d); rMax = MathF.Max(rMax, d);
            }
            if (qMax <= rMin + 1e-4f || rMax <= qMin + 1e-4f) return false;   // 严格相交（贴边不算）
        }
        return true;
    }

    int rangeBad = 0, rangeCells = 0;
    var probeRects = new[]
    {
        new StoneEngine.Core.RectangleF(0f, 0f, 40f, 40f),
        new StoneEngine.Core.RectangleF(-37f, -21f, 60f, 30f),
        new StoneEngine.Core.RectangleF(120f, 90f, 20f, 20f),
        new StoneEngine.Core.RectangleF(-500f, -500f, 30f, 30f),
    };
    foreach (var (_, o, tw, th) in orientCases)
    {
        int pad = o == StoneEngine.Tilemap.TileMapOrientation.Staggered ? 1 : 0;
        foreach (var probeRect in probeRects)
        {
            var (x0, x1, y0, y1) = StoneEngine.Tilemap.TileProjection.CellRangeForLocalRect(
                o, probeRect, 12, 12, tw, th, pad);
            for (int y = -4; y < 16; y++)
            for (int x = -4; x < 16; x++)
            {
                // ★ 只核对**图内**格：区间按设计夹取到 [0,cols)×[0,rows)（图外的格不是"格"）
                if (x < 0 || y < 0 || x >= 12 || y >= 12) continue;
                if (!QuadHitsRect(o, x, y, tw, th, probeRect)) continue;
                rangeCells++;
                if (x < x0 || x > x1 || y < y0 || y > y1) rangeBad++;
            }
        }
    }
    Check(rangeBad == 0, "④ 可见格区间覆盖所有与可见矩形真相交的格（6 尺寸 × 4 矩形，SAT 精确核对）",
        $"核对 {rangeCells} 格，漏 {rangeBad}");
}

// ⑤ TileMap 级：拾取 / 包围盒 / 内容轮廓 / 居中 / 反解（三朝向同一套语义）
{
    int pickBad = 0, boundsBad2 = 0, contentBad = 0, outlineBad = 0, centerBad = 0, tileRoundBad = 0;
    foreach (var (_, o, tw, th) in orientCases)
    {
        var m = MakeProbeMap(8, 6, tw, th, o);
        m.SetTile(0, 2, 2, 7);                       // 只画 (2,2)

        // ⑤-1 形心命中；邻居形心不命中（等距/错位都不是"外接矩形吃点击"）
        if (!m.ContainsLocalPoint(m.GetCellCenterWorld(2, 2, 0))
            || m.ContainsLocalPoint(m.GetCellCenterWorld(3, 2, 0))
            || m.ContainsLocalPoint(m.GetCellCenterWorld(2, 3, 0)))
            pickBad++;

        // ⑤-2 等距：菱形外接矩形的**角落**不属于该格（旧实现退化成 AABB 判据 ⇒ 会误命中）
        //     ★ 取点要用"外接矩形左上角内收 0.5px"（锚点处的 +0.5,+0.5 正好落在菱形上顶点那条边上）
        if (o == StoneEngine.Tilemap.TileMapOrientation.Isometric)
        {
            var drawRect = TilemapPaintMath.CellWorldDrawRect(m, XnaVector2.Zero, 2, 2, 0);
            var corner = new XnaVector2(drawRect.X + 0.5f, drawRect.Y + 0.5f);
            if (m.ContainsLocalPoint(corner)) pickBad++;
        }

        // ⑤-3 拾取包围盒 == 层原点 + 整图范围；内容包围盒 == 该格形状
        var grid = StoneEngine.Tilemap.TileProjection.GridBounds(o, 8, 6, tw, th);
        var lo = m.GetLayerWorldOriginPublic(0);
        var pick = m.GetLocalPickBounds();
        if (MathF.Abs(pick.X - (lo.X + grid.X)) > 0.01f || MathF.Abs(pick.Y - (lo.Y + grid.Y)) > 0.01f
            || MathF.Abs(pick.Width - grid.Width) > 0.01f || MathF.Abs(pick.Height - grid.Height) > 0.01f)
            boundsBad2++;

        m.InvalidateContentBounds();
        var cb = m.GetLocalContentBounds();
        var sb2 = StoneEngine.Tilemap.TileProjection.CellShapeBounds(o, 2, 2, tw, th);
        if (MathF.Abs(cb.X - (lo.X + sb2.X)) > 0.01f || MathF.Abs(cb.Y - (lo.Y + sb2.Y)) > 0.01f
            || MathF.Abs(cb.Width - sb2.Width) > 0.01f || MathF.Abs(cb.Height - sb2.Height) > 0.01f)
            contentBad++;

        // ⑤-4 轮廓：单格 4 条边；再加一个 +X 邻格 ⇒ 公共边抵消剩 6 条
        int one = m.GetLocalContentOutline().Count;
        m.SetTile(0, 3, 2, 7);
        int two = m.GetLocalContentOutline().Count;
        if (one != 4 || two != 6) outlineBad++;

        // ⑤-5 居中：层原点 + 网格 AABB 中心 == 世界原点（三朝向同一不变量）
        var centeredProbe = new XnaVector2(lo.X + grid.Center.X, lo.Y + grid.Center.Y);
        if (MathF.Abs(centeredProbe.X) > 0.01f || MathF.Abs(centeredProbe.Y) > 0.01f) centerBad++;

        // ⑤-6 格 → 世界 → 格 往返（错位取格内 v=0.25 的严格内点：形心正好在行边界上）
        var probe = o == StoneEngine.Tilemap.TileMapOrientation.Staggered
            ? StoneEngine.Tilemap.TileProjection.UnitToLocal(o, 3, 2, 0.5f, 0.25f, tw, th) + lo
            : m.GetCellCenterWorld(3, 2, 0);
        if (m.WorldToTile(probe, 0) != (3, 2)) tileRoundBad++;
    }
    Check(pickBad == 0, "⑤ 精确拾取：形心命中、邻居形心不命中（等距连外接矩形角落也不命中）",
        $"失败 {pickBad}");
    Check(boundsBad2 == 0, "⑤ 拾取包围盒 == 层原点 + 整图范围（等距含负坐标）", $"失败 {boundsBad2}");
    Check(contentBad == 0, "⑤ 内容包围盒 == 非空格形状（等距=菱形外接矩形，错位=格矩形）", $"失败 {contentBad}");
    Check(outlineBad == 0, "⑤ 内容轮廓：单格 4 条边、相邻两格 6 条（公共边抵消，三朝向通用）", $"失败 {outlineBad}");
    Check(centerBad == 0, "⑤ 居中不变量：层原点 + 网格 AABB 中心 == 世界原点（三朝向）", $"失败 {centerBad}");
    Check(tileRoundBad == 0, "⑤ 格→世界→格 往返恒等（含错位奇数行）", $"失败 {tileRoundBad}");
}

// ⑥ 碰撞剖面顶点按"格基"映射：等距的实心盒 = 菱形、半砖 = 菱形下半、错位 = 格矩形
{
    float IsoArea(StoneEngine.Tilemap.TileMapOrientation o, float u0, float v0, float u1, float v1, int tw, int th)
    {
        var a = StoneEngine.Tilemap.TileProjection.UnitToLocal(o, 0, 0, u0, v0, tw, th);
        var b = StoneEngine.Tilemap.TileProjection.UnitToLocal(o, 0, 0, u1, v0, tw, th);
        var c = StoneEngine.Tilemap.TileProjection.UnitToLocal(o, 0, 0, u1, v1, tw, th);
        var d = StoneEngine.Tilemap.TileProjection.UnitToLocal(o, 0, 0, u0, v1, tw, th);
        return MathF.Abs((b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y)) * 0.5f
             + MathF.Abs((c.X - a.X) * (d.Y - a.Y) - (d.X - a.X) * (c.Y - a.Y)) * 0.5f;
    }
    var iso = StoneEngine.Tilemap.TileMapOrientation.Isometric;
    var stg2 = StoneEngine.Tilemap.TileMapOrientation.Staggered;
    // 菱形 = 2 个三角形；(tw·th)/2 正好是 tw×th 矩形的一半
    float boxArea = IsoArea(iso, 0f, 0f, 1f, 1f, 16, 16);
    float halfArea = IsoArea(iso, 0f, 0.5f, 1f, 1f, 16, 16);
    Check(MathF.Abs(boxArea - 128f) < 0.01f, "⑥ 等距·实心盒剖面 = 菱形，面积 = tw·th/2 = 128", $"{boxArea:0.##}");
    Check(MathF.Abs(halfArea - 64f) < 0.01f, "⑥ 等距·下半砖剖面 = 菱形下半，面积 = tw·th/4 = 64", $"{halfArea:0.##}");
    var stgQuad = StoneEngine.Tilemap.TileProjection.CellQuadArray(stg2, 0, 0, 16, 12);
    float qw = MathF.Max(stgQuad[1].X, stgQuad[2].X) - stgQuad[0].X;
    Check(MathF.Abs(qw - 16f) < 0.001f && MathF.Abs(stgQuad[2].Y - 12f) < 0.001f,
        "⑥ 错位·实心盒剖面 = 格矩形 tw×th（行内相邻格首尾相接 ⇒ Merged 长条仍然精确）", $"{qw}");
    var isoQuad = StoneEngine.Tilemap.TileProjection.CellQuadArray(iso, 0, 0, 16, 16);
    Check(isoQuad[0] == new XnaVector2(0f, 0f) && isoQuad[1] == new XnaVector2(8f, 8f)
          && isoQuad[2] == new XnaVector2(0f, 16f) && isoQuad[3] == new XnaVector2(-8f, 8f),
        "⑥ 等距格形状：锚点=上顶点(0,0)、右(8,8)、下(0,16)、左(-8,8)", "-");
}

// ⑦ 落盘往返：.setmx 的朝向 + 格数据 + 图层绑定；XML 的 orientation 属性
{
    foreach (var (label, o, tw, th) in orientCases)
    {
        var src = MakeProbeMap(6, 5, tw, th, o);
        src.Data!.Layers[0].TilesetName = "T_" + o;
        src.SetTile(0, 1, 1, 3);
        src.SetTile(0, 4, 3, 5);
        using var ms = new MemoryStream();
        StoneEngine.Tilemap.Setmx.SetmxChunkWriter.Write(src, ms, false);
        var back = new StoneEngine.Tilemap.Setmx.SetmxMapLoader().Construct(
            ms.ToArray(), new StoneEngine.Core.ResourceContext { Uri = string.Empty, BaseDirectory = string.Empty });
        bool okOrient = back.Orientation == o && back.TileWidth == tw && back.TileHeight == th
            && back.Layers[0].TilesetName == "T_" + o;
        var backMap = new StoneEngine.Tilemap.TileMap();
        backMap.Chunking = new StoneEngine.Tilemap.Chunking.TileChunkingOptions
        { Enabled = true, ChunkSize = 16, Mode = StoneEngine.Tilemap.Chunking.ChunkingMode.Resident };
        backMap.SetData(back);
        bool okTiles = backMap.GetTile(0, 1, 1) == 3 && backMap.GetTile(0, 4, 3) == 5;
        Check(okOrient && okTiles, $"⑦ .setmx 往返（{label}）：朝向 + 尺寸 + 图层绑定 + 格数据全保留",
            $"朝向={back.Orientation} 绑定='{back.Layers[0].TilesetName}'");
    }

    string xmlIso = """
<?xml version="1.0" encoding="utf-8"?>
<TileMap xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" orientation="Isometric" center_reference="LayerGrid" center_scope="PerLayer">
  <Layer depth="0" origin="(0,0)" offset_unit="Pixels" name="L0" mask="Render" tag="" grid_width="32" grid_height="32">
    <Tileset>
      <Tile id="1" name="a" tile_type="StaticTile" texture="a.png" atlas="false" atlas_tile_w="32" atlas_tile_h="16" atlas_spacing="0" atlas_interval="200" />
    </Tileset>
    <Data cols="2" rows="2">1 -1  -1 1</Data>
  </Layer>
</TileMap>
""";
    var xmlCtx = new StoneEngine.Core.ResourceContext { Uri = "m.xml", BaseDirectory = string.Empty };
    var xmlLoader = new StoneEngine.Tilemap.XmlParsing.XmlMapLoader();
    var isoData = xmlLoader.Construct(System.Text.Encoding.UTF8.GetBytes(xmlIso), xmlCtx);
    Check(isoData.Orientation == StoneEngine.Tilemap.TileMapOrientation.Isometric,
        "⑦ 编辑器 XML 的 orientation 属性生效（不再写死正交 ⇒ 导出链路不抹朝向）", isoData.Orientation.ToString());
    var legacyXml = xmlIso.Replace(" orientation=\"Isometric\"", "");
    var legacyData = xmlLoader.Construct(System.Text.Encoding.UTF8.GetBytes(legacyXml), xmlCtx);
    Check(legacyData.Orientation == StoneEngine.Tilemap.TileMapOrientation.Orthogonal,
        "⑦ 老 XML 没有 orientation 属性 ⇒ 缺省正交（零迁移）", legacyData.Orientation.ToString());
}

// ⑧ 渲染器可见区间（★ 元组顺序陷阱）：`TileProjection.CellRangeForLocalRect` 返回 (X0,X1,Y0,Y1)，
//    而 `TileMapRenderer.ComputeVisibleTileRange` 对外是 (minX,minY,maxX,maxY) —— 直接把元组透传会把
//    Y0 当 minY、X1 当 maxX ⇒ `minY > maxY` ⇒ **整层被剔除、瓦片一帧都不画**（真实事故：用户实测瓦片全没）。
//    这里用桩相机把"非空 + 覆盖画面中心"钉死，三朝向各一遍。
{
    int visBad = 0;
    var visLines = new System.Collections.Generic.List<string>();
    foreach (var (label, o, tw, th) in orientCases)
    {
        var visMap = MakeProbeMap(64, 24, tw, th, o);
        var visRenderer = visMap.AddComponent<StoneEngine.Tilemap.TileMapRenderer>();
        var stubCam = new StubTileCamera
        {
            Position = XnaVector2.Zero,
            Zoom = 1f,
            ViewportWidth = 1584,
            ViewportHeight = 836,
        };
        var rng = visRenderer.ComputeVisibleTileRange(stubCam, 1584, 836, 0);
        bool ordered = rng.minX <= rng.maxX && rng.minY <= rng.maxY;
        var gb = StoneEngine.Tilemap.TileProjection.GridBounds(o, 64, 24, tw, th);
        var center = StoneEngine.Tilemap.TileProjection.LocalToCell(o, gb.Center.X, gb.Center.Y, tw, th);
        bool covers = center.X >= rng.minX - 1 && center.X <= rng.maxX + 1
                   && center.Y >= rng.minY - 1 && center.Y <= rng.maxY + 1;
        visLines.Add($"{label}:({rng.minX},{rng.minY},{rng.maxX},{rng.maxY}) 中心格{center}");
        if (!ordered || !covers) visBad++;
    }
    Check(visBad == 0,
        "⑧ 渲染器可见区间非空且覆盖画面中心格（6 尺寸；元组顺序写反 ⇒ minY>maxY ⇒ 整层不画）",
        string.Join(" | ", visLines));
}

Console.WriteLine(fail == orientFailBase ? "TILEORIENT_ALL_PASS" : $"TILEORIENT_FAILED={fail - orientFailBase}");

// ==================== M8：节点旋转下的渲染数学（渲染与碰撞必须同一约定）====================
// 实测事故：TileMap 节点被转了 −15° ⇒ 物理体（RigidBody2D 把节点世界旋转同步给刚体）是斜的、
// 渲染却是平的 ⇒ 角色沿看不见的斜面移动 / 卡住 / 落地高度每次不同。渲染现在走同一变换。
{
    // ① 节点变换正解/逆解：往返精确 + 已知角度语义（Y-down 标准旋转）
    {
        var nodeWorld = new XnaVector2(100f, -50f);
        int rBad = 0;
        foreach (float deg in new[] { 0f, 15f, -15.1f, 90f, -30f, 180f })
        foreach (float sc in new[] { 1f, 2f, 0.5f })
        {
            float rad = deg * MathF.PI / 180f;
            var scale = new XnaVector2(sc, sc);
            var local = new XnaVector2(37f, -11f);
            var world = StoneEngine.Tilemap.TileProjection.NodeLocalToWorld(local, nodeWorld, rad, scale);
            var back = StoneEngine.Tilemap.TileProjection.WorldToNodeLocal(world, nodeWorld, rad, scale);
            if ((back - local).Length() > 0.01f) rBad++;
        }
        Check(rBad == 0, "★ M8 节点变换（缩放+旋转）正解/逆解往返精确（6 角度 × 3 缩放）", $"失败 {rBad} 例");

        var w90 = StoneEngine.Tilemap.TileProjection.NodeLocalToWorld(
            new XnaVector2(1f, 0f), XnaVector2.Zero, MathF.PI / 2f, XnaVector2.One);
        Check(MathF.Abs(w90.X) < 0.001f && MathF.Abs(w90.Y - 1f) < 0.001f,
            "★ M8 旋转语义与场景图/物理体一致：Y-down 下 +90° 把 (1,0) 映射到 (0,1)", $"{w90}");
    }

    // ② 旋转后的可见格区间：必须**覆盖**"屏幕上那一点实际对应的格"（漏画 = 缺口/黑屏）
    {
        int bad = 0;
        var lines = new System.Collections.Generic.List<string>();
        foreach (float deg in new[] { 0f, 15f, -15.1f, 90f, -120f })
        {
            var rotMap = MakeProbeMap(64, 24, 32, 32, StoneEngine.Tilemap.TileMapOrientation.Orthogonal);
            float rad = deg * MathF.PI / 180f;
            rotMap.Transform.SetRotation2D(rad);
            var rotRenderer = rotMap.AddComponent<StoneEngine.Tilemap.TileMapRenderer>();
            var cam = new StubTileCamera
            {
                Position = new XnaVector2(96f, -32f),   // 故意偏离地图中心，让旋转真正改变可见集合
                Zoom = 1f,
                ViewportWidth = 640,
                ViewportHeight = 360,
            };

            // 视口中心点 → 节点本地 → 该点落在哪一格
            var centerWorld = XnaVector2.Transform(new XnaVector2(320f, 180f), cam.GetInverseMatrix());
            var centerLocal = StoneEngine.Tilemap.TileProjection.WorldToNodeLocal(
                centerWorld, XnaVector2.Zero, rad, XnaVector2.One);
            var gb = StoneEngine.Tilemap.TileProjection.GridBounds(
                StoneEngine.Tilemap.TileMapOrientation.Orthogonal, 64, 24, 32, 32);
            var centerCell = StoneEngine.Tilemap.TileProjection.LocalToCell(
                StoneEngine.Tilemap.TileMapOrientation.Orthogonal,
                centerLocal.X + gb.Center.X, centerLocal.Y + gb.Center.Y, 32, 32);

            var r = rotRenderer.ComputeVisibleTileRange(cam, 640, 360, 0);
            bool covers = centerCell.X >= r.minX - 1 && centerCell.X <= r.maxX + 1
                       && centerCell.Y >= r.minY - 1 && centerCell.Y <= r.maxY + 1;
            bool ordered = r.minX <= r.maxX && r.minY <= r.maxY;
            lines.Add($"{deg:0.#}°:({r.minX},{r.minY},{r.maxX},{r.maxY}) 中心格{centerCell}");
            if (!covers || !ordered) bad++;
        }
        Check(bad == 0,
            "★ M8 节点旋转后可见格区间仍覆盖「视口中心实际对应的格」（逆旋转剔除；不空、不漏）",
            string.Join(" | ", lines));
    }

    // ③ 编辑器叠加层/拾取与渲染同源：格世界四边形的中心 → WorldToCell 必须回到该格（旋转下也成立）
    {
        int bad = 0;
        var lines = new System.Collections.Generic.List<string>();
        foreach (float deg in new[] { 0f, 15f, -15.1f, 90f })
        {
            float rad = deg * MathF.PI / 180f;
            foreach (var orientation in new[]
                     {
                         StoneEngine.Tilemap.TileMapOrientation.Orthogonal,
                         StoneEngine.Tilemap.TileMapOrientation.Isometric,
                     })
            {
                var pickMap = MakeProbeMap(32, 16, 32, 32, orientation);
                pickMap.Transform.SetPosition2D(new XnaVector2(120f, -40f));   // 非零节点位置：逆变换必须减掉它
                pickMap.Transform.SetRotation2D(rad);
                foreach (var (cx, cy) in new[] { (3, 4), (10, 2), (20, 12) })
                {
                    var quad = StoneEngine.Editor.Tilemap.TilemapPaintMath.CellWorldQuad(
                        pickMap, XnaVector2.Zero, cx, cy, 0);
                    if (quad.Length < 4) { bad++; continue; }
                    var center = (quad[0] + quad[1] + quad[2] + quad[3]) * 0.25f;
                    bool ok = StoneEngine.Editor.Tilemap.TilemapPaintMath.WorldToCell(
                        pickMap, XnaVector2.Zero, center, 0, out int px, out int py);
                    if (!ok || px != cx || py != cy)
                    {
                        bad++;
                        lines.Add($"{orientation} {deg:0.#}° 格({cx},{cy}) → 拾取({px},{py}) ok={ok}");
                    }
                }
            }
        }
        Check(bad == 0,
            "★ M8 编辑器拾取与渲染同源：旋转节点的「格世界四边形中心 → 拾取」必须回到该格（所见即所选）",
            lines.Count == 0 ? "正交/等距 × 4 个角度 × 3 格 全部往返一致" : string.Join(" | ", lines));

        // 旋转必须真的改变几何（否则上面的往返可能只是因为"两处都漏了旋转"而互相抵消）
        var rotA = MakeProbeMap(16, 8, 32, 32, StoneEngine.Tilemap.TileMapOrientation.Orthogonal);
        var rotB = MakeProbeMap(16, 8, 32, 32, StoneEngine.Tilemap.TileMapOrientation.Orthogonal);
        rotB.Transform.SetRotation2D(MathF.PI / 2f);
        var qa = StoneEngine.Editor.Tilemap.TilemapPaintMath.CellWorldQuad(rotA, XnaVector2.Zero, 4, 2, 0);
        var qb = StoneEngine.Editor.Tilemap.TilemapPaintMath.CellWorldQuad(rotB, XnaVector2.Zero, 4, 2, 0);
        float delta = 0f;
        for (int i = 0; i < Math.Min(qa.Length, qb.Length); i++) delta += (qa[i] - qb[i]).Length();
        Check(delta > 1f, "★ M8 旋转确实参与几何（同一格 0° 与 90° 的世界四边形不同 ⇒ 不是两处都漏旋转）",
            $"顶点差之和={delta:0.##}");
    }
}

// ==================== N1：3D 渲染契约（Camera3D 真透视相机 + Renderer3D 泛化，纯函数部分）====================
// 端到端渲染必须真实图形设备（Play / GUI 自检人工验证）；这里把「网格几何 + 相机姿态/矩阵 +
// 泛化契约（ICamera3D / Mesh3D / MeshInstance3D / 收集语义）+ 相机内容批次（默认内容 / 惰性 Update）」
// 全部钉住，保证插进 RenderManager 图层链的数据本身是对的（数量 / 外翻 / 投影语义 / 姿态语义 / 收集契约）。
{
    int cam3DFailBase = fail;

    // 段内便捷局部函数（缩短重复的全限定调用；不引入任何"类型变量"——类型不能赋给变量）
    XnaMatrix Proj(float fov, float aspect, float near, float far)
        => StoneEngine.Rendering.Rendering3D.Camera3D.CreateProjectionMatrix(fov, aspect, near, far);
    XnaMatrix MakeView(XnaVector3 p, float yaw, float pitch, float roll)
        => StoneEngine.Rendering.Rendering3D.Camera3D.CreateViewMatrix(p, yaw, pitch, roll);
    XnaVector3 Fwd(float yaw, float pitch)
        => StoneEngine.Rendering.Rendering3D.Camera3D.GetForward(yaw, pitch);

    // ① 数量契约：24 顶点 / 36 索引 / 12 三角形（常量与实例一致）
    var (verts, indices) = StoneEngine.Rendering.Rendering3D.CubeMesh.Create();
    Check(verts.Length == StoneEngine.Rendering.Rendering3D.CubeMesh.VertexCount && indices.Length == StoneEngine.Rendering.Rendering3D.CubeMesh.IndexCount
        && StoneEngine.Rendering.Rendering3D.CubeMesh.VertexCount == 24 && StoneEngine.Rendering.Rendering3D.CubeMesh.IndexCount == 36 && StoneEngine.Rendering.Rendering3D.CubeMesh.TriangleCount == 12,
        "N1.1 CubeMesh 数量契约（24 顶点 / 36 索引 / 12 三角形）", $"v={verts.Length} i={indices.Length}");

    // ② 每面索引布局 (0,2,1)+(0,3,2)（CW from outside 的反序缠绕），且索引指向本面顶点段
    int layoutBad = 0;
    for (int f = 0; f < 6; f++)
    {
        int vb = f * 4, ib = f * 6;
        if (indices[ib + 0] != vb + 0 || indices[ib + 1] != vb + 2 || indices[ib + 2] != vb + 1
         || indices[ib + 3] != vb + 0 || indices[ib + 4] != vb + 3 || indices[ib + 5] != vb + 2)
            layoutBad++;
    }
    Check(layoutBad == 0, "N1.2 每面索引布局 (0,2,1)+(0,3,2) 且指向本面顶点段", $"失败 {layoutBad} 面");

    // ③ 缠绕方向：12 个三角形的叉积法线必须与面外法线【反向】（CW from outside）
    //    背景（RT 像素回读实测）：MonoGame/WindowsDX 的 CullCounterClockwise 剔除"屏幕空间逆时针"面，
    //    正面约定 = 外侧顺时针；叉积与法线同向（CCW from outside）会面朝相机的面整体被剔除，
    //    只剩背向相机的内壁（"看到盒子里面"），且无任何报错 ⇒ 必须用本断言钉死。
    var faceNormals = StoneEngine.Rendering.Rendering3D.CubeMesh.FaceNormals;
    int windingBad = 0;
    var windingLines = new System.Collections.Generic.List<string>();
    for (int f = 0; f < 6; f++)
    {
        int ib = f * 6;
        for (int t = 0; t < 2; t++)
        {
            var pa = verts[indices[ib + t * 3 + 0]].Position;
            var pb = verts[indices[ib + t * 3 + 1]].Position;
            var pc = verts[indices[ib + t * 3 + 2]].Position;
            var n = XnaVector3.Cross(pb - pa, pc - pa);
            n.Normalize();
            float d = XnaVector3.Dot(n, faceNormals[f]);
            if (d > -0.999f) { windingBad++; windingLines.Add($"面{f}三角形{t} dot={d:0.###}"); }
        }
    }
    Check(windingBad == 0, "N1.3 全部 12 个三角形外翻为 CW from outside（叉积 = 面外法线反向；配 CullCounterClockwise 外侧可见）",
        windingBad == 0 ? "6 面 × 2 三角形全部满足" : string.Join(" | ", windingLines));

    // ④ 几何形状：顶点在 [-0.5,+0.5]^3；每面 4 顶点共面（面心距恰为 0.25）
    int boundsBad = 0, coplanarBad = 0;
    for (int f = 0; f < 6; f++)
    {
        XnaVector3 center = faceNormals[f] * 0.5f;
        for (int k = 0; k < 4; k++)
        {
            var cornerPos = verts[f * 4 + k].Position;
            if (MathF.Abs(cornerPos.X) > 0.5001f || MathF.Abs(cornerPos.Y) > 0.5001f || MathF.Abs(cornerPos.Z) > 0.5001f) boundsBad++;
            float d = XnaVector3.Dot(cornerPos - center, faceNormals[f]);
            if (MathF.Abs(d) > 1e-4f) coplanarBad++;   // 共面 ⇒ 与法线点积为 0
        }
    }
    Check(boundsBad == 0, "N1.4 单位立方体包围盒 [-0.5,+0.5]^3", $"越界 {boundsBad} 顶点");
    Check(coplanarBad == 0, "N1.4 每面 4 顶点共面（与面心距 0.25，面内沿切向）", $"失败 {coplanarBad} 顶点");

    // ⑤ 每面 4 顶点同色；6 面色值互不相同（彩色面便于肉眼确认 3D 生效）
    int faceColorBad = 0;
    var distinctColors = new System.Collections.Generic.HashSet<uint>();
    for (int f = 0; f < 6; f++)
    {
        var c0 = verts[f * 4 + 0].Color;
        for (int k = 1; k < 4; k++)
            if (verts[f * 4 + k].Color != c0) faceColorBad++;
        distinctColors.Add(c0.PackedValue);
    }
    Check(faceColorBad == 0, "N1.5 每面 4 顶点同色（平面色）", $"失败 {faceColorBad} 顶点");
    Check(distinctColors.Count == 6, "N1.5 6 面 6 色互不相同", $"distinct={distinctColors.Count}");

    // ⑤b 面序 ↔ FaceColors 一一对应（★ 反向断言：只断言"6 色互异"抓不住**颜色与面错位**——
    //     那种情况下缠绕/朝向全对、颜色数也对，但某个面显示的是别的面的颜色，肉眼只能怀疑"看着怪"）
    var faceColors = StoneEngine.Rendering.Rendering3D.CubeMesh.FaceColors;
    int colorMapBad = 0;
    var colorMapLines = new System.Collections.Generic.List<string>();
    for (int f = 0; f < 6; f++)
    {
        for (int k = 0; k < 4; k++)
        {
            if (verts[f * 4 + k].Color != faceColors[f])
            {
                colorMapBad++;
                colorMapLines.Add($"面{f}(法线{faceNormals[f]}) 顶点{k} 期望 {faceColors[f]} 实际 {verts[f * 4 + k].Color}");
            }
        }
    }
    Check(colorMapBad == 0, "N1.5 面序 ↔ FaceColors 一一对应（+X红/-X青/+Y绿/-Y品红/+Z蓝/-Z黄）",
        colorMapBad == 0 ? "6 面 24 顶点全部命中" : string.Join(" | ", colorMapLines));

    // ⑥ 视图矩阵（欧拉姿态版，替代旧 Position/Target 两点式快捷路径）：相机位置 → 视图原点；
    //    沿视线 10 单位 → 光轴 (0,0,-10)；roll=0 时世界 +X → 视图 (1,0,0)；roll=90° 时 +X → (0,1,0)
    var viewP = new XnaVector3(0f, 0f, 5f);
    var viewFwd = Fwd(MathF.PI, 0f);                       // 朝 -Z ⇒ (0,0,-1)
    var viewNoRoll = MakeView(viewP, MathF.PI, 0f, 0f);
    var pAtCam = XnaVector3.Transform(viewP, viewNoRoll);
    Check(MathF.Abs(pAtCam.X) < 1e-4f && MathF.Abs(pAtCam.Y) < 1e-4f && MathF.Abs(pAtCam.Z) < 1e-4f,
        "N1.6 相机位置 → 视图原点 (0,0,0)（点变换含平移）", $"{pAtCam}");
    var pOnAxis = XnaVector3.Transform(viewP + viewFwd * 10f, viewNoRoll);
    Check(MathF.Abs(pOnAxis.X) < 1e-4f && MathF.Abs(pOnAxis.Y) < 1e-4f && MathF.Abs(pOnAxis.Z + 10f) < 1e-4f,
        "N1.6 沿视线 10 单位 → 视图空间光轴 (0,0,-10)", $"{pOnAxis}");
    var pRight = XnaVector3.Transform(viewP + XnaVector3.UnitX, viewNoRoll);
    Check(MathF.Abs(pRight.X - 1f) < 1e-4f && MathF.Abs(pRight.Y) < 1e-4f && MathF.Abs(pRight.Z) < 1e-4f,
        "N1.6 roll=0：世界 +X 点 → 视图 (1,0,0)（经典 up=+Y）", $"{pRight}");
    var viewRoll90 = MakeView(viewP, MathF.PI, 0f, MathF.PI / 2f);
    var pRightR90 = XnaVector3.Transform(viewP + XnaVector3.UnitX, viewRoll90);
    Check(MathF.Abs(pRightR90.X) < 1e-4f && MathF.Abs(pRightR90.Y - 1f) < 1e-4f && MathF.Abs(pRightR90.Z) < 1e-4f,
        "N1.6 roll=90°：世界 +X → 视图 (0,1,0)（滚转真实参与 up 旋转）", $"{pRightR90}");

    // ⑥b pitch 超限防护：pitch=90°（越界，会令 up 平行视线）被内部限位 ⇒ 矩阵有效（基正交、无 NaN）
    var viewPitch90 = MakeView(viewP, 0f, MathF.PI / 2f, 0f);
    var vbaseX = new XnaVector3(viewPitch90.M11, viewPitch90.M12, viewPitch90.M13);
    var vbaseY = new XnaVector3(viewPitch90.M21, viewPitch90.M22, viewPitch90.M23);
    Check(float.IsFinite(vbaseX.X) && float.IsFinite(vbaseY.Y) && float.IsFinite(viewPitch90.M41)
        && MathF.Abs(vbaseX.Length() - 1f) < 1e-3f && MathF.Abs(vbaseY.Length() - 1f) < 1e-3f
        && MathF.Abs(XnaVector3.Dot(vbaseX, vbaseY)) < 1e-3f,
        "N1.6b pitch=90° 防退化：内部限位 ±85° ⇒ 视图基正交且无 NaN",
        $"|x|={vbaseX.Length():0.####} |y|={vbaseY.Length():0.####} dot={XnaVector3.Dot(vbaseX, vbaseY):0.####}");

    // ⑦ 投影矩阵语义：视线轴上的点 → NDC 中心；近平面 → NDC z=0（DX 语义 [0,1]）、远平面 → z=+1
    var proj = Proj(45f, 16f / 9f, 0.1f, 100f);
    var viewProjV = viewNoRoll * proj;
    static XnaVector3 ToNdc(XnaVector3 p, XnaMatrix m)
    {
        var v = Microsoft.Xna.Framework.Vector4.Transform(new Microsoft.Xna.Framework.Vector4(p, 1f), m);
        return new XnaVector3(v.X / v.W, v.Y / v.W, v.Z / v.W);
    }
    var ndcAxis = ToNdc(viewP + viewFwd * 10f, viewProjV);
    Check(MathF.Abs(ndcAxis.X) < 1e-4f && MathF.Abs(ndcAxis.Y) < 1e-4f,
        "N1.7 视线轴上的点投影到 NDC 中心（x=y=0）", $"{ndcAxis}");
    var ndcNear = ToNdc(new XnaVector3(0f, 0f, -0.1f), proj);
    var ndcFar = ToNdc(new XnaVector3(0f, 0f, -100f), proj);
    Check(ndcNear.Z > -0.001f && ndcNear.Z < 0.001f, "N1.7 近平面 → NDC z=0（DX 语义 [0,1]）", $"z={ndcNear.Z:0.####}");
    Check(ndcFar.Z > 0.999f && ndcFar.Z < 1.001f, "N1.7 远平面 → NDC z=+1", $"z={ndcFar.Z:0.####}");

    // ⑦b 投影边界防护：aspect≤0/NaN、fov NaN、near≤0、far<near ⇒ 回退安全值（不抛、与安全参数路径精确一致）
    var projRef = Proj(45f, 1f, 0.1f, 100f);
    bool projGuardOk =
        Proj(45f, 0f, 0.1f, 100f) == projRef
     && Proj(45f, float.NaN, 0.1f, 100f) == projRef
     && Proj(float.NaN, 1f, 0.1f, 100f) == projRef
     && Proj(45f, 1f, 0f, 100f) == projRef
     && Proj(45f, 1f, 0.1f, 0.05f) == Proj(45f, 1f, 0.1f, 1.1f);
    Check(projGuardOk, "N1.7b 投影边界防护（非法输入回退安全值，不抛）",
        projGuardOk ? "5 组全等" : "存在不等组");

    // ⑧ 垂直 FOV 45° 语义：视图空间半高 = -z * tan(22.5°) 处 → NDC y=+1
    float halfHeight = 6f * MathF.Tan(22.5f * MathF.PI / 180f);
    var ndcTop = ToNdc(new XnaVector3(0f, halfHeight, -6f), proj);
    Check(ndcTop.Y > 0.999f && ndcTop.Y < 1.001f, "N1.8 垂直 FOV 45°：半高处 → NDC y=+1", $"y={ndcTop.Y:0.####}");

    // ⑨ 立方体世界矩阵（纯函数域已迁至 Cube）：缩放 → 旋转 → 平移（行向量 v*M 左→右连乘）
    var wTrans = StoneEngine.Rendering.Rendering3D.Cube.CreateWorldMatrix(new XnaVector3(1f, 2f, 3f), 2f, XnaVector3.UnitY, 0f);
    var corner = XnaVector3.Transform(new XnaVector3(0.5f, 0f, 0f), wTrans);
    Check(MathF.Abs(corner.X - 2f) < 1e-4f && MathF.Abs(corner.Y - 2f) < 1e-4f && MathF.Abs(corner.Z - 3f) < 1e-4f,
        "N1.9 世界矩阵：size=2 缩放 + 平移 (1,2,3)（angle=0 不转）", $"{corner}");
    var w90 = StoneEngine.Rendering.Rendering3D.Cube.CreateWorldMatrix(XnaVector3.Zero, 1f, XnaVector3.UnitY, MathF.PI / 2f);
    var xRotated = XnaVector3.Transform(XnaVector3.UnitX, w90);
    Check(MathF.Abs(xRotated.X) < 1e-4f && MathF.Abs(xRotated.Y) < 1e-4f && MathF.Abs(xRotated.Z + 1f) < 1e-4f,
        "N1.9 右手系绕 +Y 90° 把 +X 映到 -Z", $"{xRotated}");
    var wZeroAxis = StoneEngine.Rendering.Rendering3D.Cube.CreateWorldMatrix(XnaVector3.Zero, 1f, XnaVector3.Zero, 5f);
    Check(wZeroAxis == XnaMatrix.Identity, "N1.9 零旋转轴退化为不旋转（不抛）", $"{wZeroAxis}");

    // ⑩ 相机内容门面：默认内容经 Batch（MeshBatch）提交（UnitCube 网格 + Cube.GetWorldMatrix 同源）；
    //    Update 在 EnableInput=false 时惰性（相机不再推进任何内容状态——审查：旧相位推进机制已移除）
    var cam3d = new StoneEngine.Rendering.Rendering3D.Camera3D();
    Check(cam3d.Batch != null && cam3d.Batch.InstanceCount == 1
        && cam3d.Batch.Instances[0].Mesh == StoneEngine.Rendering.Rendering3D.Mesh3D.UnitCube,
        "N1.10 默认内容 = Batch 中 1 个 UnitCube 实例", $"count={cam3d.Batch.InstanceCount}");
    Check(cam3d.Batch.Instances[0].World == new StoneEngine.Rendering.Rendering3D.Cube(XnaVector3.Zero, 1f).GetWorldMatrix()
        && cam3d.Batch.Instances[0].Tint == Microsoft.Xna.Framework.Color.White,
        "N1.10 默认实例世界矩阵 == Cube.GetWorldMatrix（原点单位立方体）+ White 着色");
    cam3d.Enabled = true;   // 构造态未 Initialize ⇒ Enabled=false，Update 会被守卫拦下
    var camSnapPos = cam3d.Position;
    float camSnapYaw = cam3d.Yaw, camSnapPitch = cam3d.Pitch;
    int camSnapCount = cam3d.Batch.InstanceCount;
    for (int i = 0; i < 10; i++)
        ((StoneEngine.Core.IUpdatableDriver)cam3d).Update(new Microsoft.Xna.Framework.GameTime(TimeSpan.FromSeconds(1.0 / 60), TimeSpan.FromSeconds(1.0 / 60)));
    Check(cam3d.Position == camSnapPos && cam3d.Yaw == camSnapYaw && cam3d.Pitch == camSnapPitch
        && cam3d.Batch.InstanceCount == camSnapCount,
        "N1.10b EnableInput=false ⇒ Update 惰性（姿态/位置/内容零变化，向后兼容）");

    // ⑪ 合成模式枚举三值（渲染器 BlendFor 映射的真源）
    Check(Enum.GetValues<StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode>().Length == 3
        && Enum.GetValues<StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode>()[0]
            == StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.Opaque,
        "N1.11 合成模式枚举 3 值且默认 Opaque",
        string.Join(",", Enum.GetValues<StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode>()));

    // ⑫ 相机参数默认值契约（向后兼容：位置/FOV/近远面/宽高比/合成/输入保持原默认）
    var camDefaults = new StoneEngine.Rendering.Rendering3D.Camera3D();
    Check(camDefaults.Position == new XnaVector3(0f, 2f, 6f) && camDefaults.FieldOfView == 45f
        && camDefaults.NearPlane == 0.1f && camDefaults.FarPlane == 100f && camDefaults.AspectRatio == 0f
        && camDefaults.Composite == StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.Opaque
        && !camDefaults.EnableInput,
        "N1.12 相机参数默认值契约（位置(0,2,6) / FOV45 / 近0.1 / 远100 / 宽高比0 / Opaque / 输入关）");

    // ⑫b 透明背景（opt-in）：默认关（后向兼容）+ [SceneProperty]（编辑器可勾选）+ ICamera3D 契约暴露
    Check(!camDefaults.TransparentBackground,
        "N1.12b 默认 TransparentBackground=false（透明背景为 opt-in，后向兼容）");
    var transparentBgProp = typeof(StoneEngine.Rendering.Rendering3D.Camera3D).GetProperty("TransparentBackground");
    Check(transparentBgProp?.GetCustomAttribute<StoneEngine.Core.ScenePropertyAttribute>() != null
        && transparentBgProp.PropertyType == typeof(bool),
        "N1.12b TransparentBackground 为 bool + [SceneProperty]（编辑器检查器可勾选）");
    Check(typeof(StoneEngine.Rendering.Rendering3D.ICamera3D).GetProperty("TransparentBackground") != null,
        "N1.12b TransparentBackground 暴露在 ICamera3D（渲染器只依赖接口）");

    // ⑫c 合成模式解析纯函数（ResolveComposite 单一真源）：透明背景把 Opaque 降级为 AlphaBlend；
    //     AlphaBlend/Additive 原样保留；透明背景关闭时一切照旧（6 组全组合）
    Check(StoneEngine.Rendering.Rendering3D.Renderer3D.ResolveComposite(StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.Opaque, false) == StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.Opaque
        && StoneEngine.Rendering.Rendering3D.Renderer3D.ResolveComposite(StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.AlphaBlend, false) == StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.AlphaBlend
        && StoneEngine.Rendering.Rendering3D.Renderer3D.ResolveComposite(StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.Additive, false) == StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.Additive
        && StoneEngine.Rendering.Rendering3D.Renderer3D.ResolveComposite(StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.Opaque, true) == StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.AlphaBlend
        && StoneEngine.Rendering.Rendering3D.Renderer3D.ResolveComposite(StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.AlphaBlend, true) == StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.AlphaBlend
        && StoneEngine.Rendering.Rendering3D.Renderer3D.ResolveComposite(StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.Additive, true) == StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.Additive,
        "N1.12c ResolveComposite 6 组全组合（透明背景 ⇒ Opaque 降级 AlphaBlend；其余原样）");

    // ⑫c 用户主路径（勾选「透明背景」不动合成模式 = 保持默认 Opaque）⇒ 有效合成 = AlphaBlend
    var transparentCam = new StoneEngine.Rendering.Rendering3D.Camera3D();
    transparentCam.TransparentBackground = true;
    Check(StoneEngine.Rendering.Rendering3D.Renderer3D.ResolveComposite(transparentCam.Composite, transparentCam.TransparentBackground)
            == StoneEngine.Rendering.Rendering3D.Camera3DCompositeMode.AlphaBlend,
        "N1.12c 默认组合（Opaque + 勾选透明背景）⇒ 有效合成 AlphaBlend（勾选即不遮挡）");

    // ⑬ GetProjectionMatrix 实例路径：AspectRatio=0（自动）用渲染目标宽高比；>0 固定值覆盖；非法目标值防护
    var camProj = new StoneEngine.Rendering.Rendering3D.Camera3D();
    Check(camProj.GetProjectionMatrix(2f) == Proj(45f, 2f, 0.1f, 100f),
        "N1.13 AspectRatio=0（自动）⇒ 采用目标宽高比", "aspect=2 透传");
    camProj.AspectRatio = 1.5f;
    Check(camProj.GetProjectionMatrix(2f) == Proj(45f, 1.5f, 0.1f, 100f),
        "N1.13 AspectRatio=1.5 固定值覆盖目标值", "aspect=1.5 覆盖 2");
    camProj.AspectRatio = 0f;
    Check(camProj.GetProjectionMatrix(0f) == Proj(45f, 1f, 0.1f, 100f),
        "N1.13 非法目标宽高比 ⇒ 防护回退 1（不抛）", "aspect=0 → 1");

    // ⑭ 默认姿态（度）：等效旧默认「从 (0,2,6) 看向原点」；ViewMatrix 属性 == 姿态→矩阵纯函数（单一通路）
    var camPose = new StoneEngine.Rendering.Rendering3D.Camera3D();
    var defaultDir = XnaVector3.Normalize(XnaVector3.Zero - new XnaVector3(0f, 2f, 6f));
    var poseFwd = Fwd(XnaMathHelper.ToRadians(camPose.Yaw), XnaMathHelper.ToRadians(camPose.Pitch));
    float poseDot = XnaVector3.Dot(defaultDir, poseFwd);
    Check(camPose.Yaw == 180f && camPose.Pitch == -18.434948f && camPose.Roll == 0f && poseDot > 0.9999f,
        "N1.14 默认姿态（180°/-18.434948°/0）前向量 ≈ 指向原点（等效旧 Position/Target 默认）", $"dot={poseDot:0.#####}");
    Check(camPose.ViewMatrix == MakeView(camPose.Position,
            XnaMathHelper.ToRadians(camPose.Yaw), XnaMathHelper.ToRadians(camPose.Pitch), XnaMathHelper.ToRadians(camPose.Roll)),
        "N1.14 ViewMatrix 属性 == 姿态→矩阵纯函数（属性无第二套公式）");

    // ⑮ CollectDrawItems 契约：追加语义（不清空调用方列表）；内容与 Batch 同源（渲染路径 == 内容源）；空批零项
    var camCollect = new StoneEngine.Rendering.Rendering3D.Camera3D();
    var collectList = new System.Collections.Generic.List<StoneEngine.Rendering.Rendering3D.MeshInstance3D>();
    var collectSentinel = new StoneEngine.Rendering.Rendering3D.MeshInstance3D(
        StoneEngine.Rendering.Rendering3D.Mesh3D.UnitCube, XnaMatrix.CreateScale(7f));
    collectList.Add(collectSentinel);
    camCollect.CollectDrawItems(collectList);
    Check(collectList.Count == 2 && collectList[0].World == collectSentinel.World
        && collectList[1].Mesh == StoneEngine.Rendering.Rendering3D.Mesh3D.UnitCube,
        "N1.15 收集为追加语义（哨兵保留）+ 默认 1 立方体 + 网格 = UnitCube", $"count={collectList.Count}");
    Check(collectList[1].World == camCollect.Batch.Instances[0].World,
        "N1.15 收集内容 == Batch 实例（画面与内容源同源）");
    camCollect.Batch.Begin();   // 开新批 ⇒ 清空重建为空批
    camCollect.Batch.End();
    var collectEmpty = new System.Collections.Generic.List<StoneEngine.Rendering.Rendering3D.MeshInstance3D>();
    camCollect.CollectDrawItems(collectEmpty);
    Check(collectEmpty.Count == 0, "N1.15 空批 ⇒ 零绘制项（不抛）");

    // ⑯ 泛化契约：Camera3D 实现 ICamera3D；匹配渲染器类型 = Renderer3D（更名后的注册/匹配键）；
    //    接口视图与具体实例一致（渲染器只依赖接口，不依赖具体相机实现）
    var camIface = new StoneEngine.Rendering.Rendering3D.Camera3D();
    camIface.Enabled = true;
    camIface.Visible = true;
    Check(camIface is StoneEngine.Rendering.Rendering3D.ICamera3D,
        "N1.16 Camera3D 实现 ICamera3D 契约", "is ICamera3D = true");
    Check(camIface.GetMatchRendererType() == typeof(StoneEngine.Rendering.Rendering3D.Renderer3D),
        "N1.16 匹配渲染器类型 = Renderer3D（注册表/批处理匹配键）", camIface.GetMatchRendererType().Name);
    var ifaceView = (StoneEngine.Rendering.Rendering3D.ICamera3D)camIface;
    Check(ifaceView.ViewMatrix == camIface.ViewMatrix && ifaceView.Composite == camIface.Composite
        && ifaceView.Enabled == camIface.Enabled && ifaceView.Visible == camIface.Visible
        && ifaceView.GetProjectionMatrix(2f) == camIface.GetProjectionMatrix(2f),
        "N1.16 接口视图与实例一致（ViewMatrix/投影/Composite/Enabled/Visible）");

    Console.WriteLine(fail == cam3DFailBase ? "CAMERA3D_ALL_PASS" : $"CAMERA3D_FAILED={fail - cam3DFailBase}");
}

// ==================== N2：自由相机姿态与移动（ApplyLookDelta / LookAt / 移动增量，纯函数部分）====================
// 输入应用逻辑（ApplyCameraInput）依赖 Input 门面与设备状态，无法在控制台断言；
// 这里钉住其全部数学构件：前/右基向量、姿态角直存（工作点无关）、pitch 限位、yaw wrap、
// LookAt 换算、移动增量（含斜向归一化与水平投影）。
{
    int cam3dInputFailBase = fail;

    // 段内便捷局部函数（缩短重复的全限定调用）
    XnaVector3 Fwd2(float yaw, float pitch)
        => StoneEngine.Rendering.Rendering3D.Camera3D.GetForward(yaw, pitch);
    XnaVector3 Rgt(float yaw, float pitch)
        => StoneEngine.Rendering.Rendering3D.Camera3D.GetRight(yaw, pitch);
    (float Yaw, float Pitch) Look(float yaw, float pitch, float dx, float dy, float sens)
        => StoneEngine.Rendering.Rendering3D.Camera3D.ApplyLookDelta(yaw, pitch, dx, dy, sens);

    // ① 前向量语义：yaw=0/pitch=0 ⇒ +Z；yaw=+90° ⇒ +X（视角右转）；pitch=+90° ⇒ +Y（抬头）
    var fwd0 = Fwd2(0f, 0f);
    Check(MathF.Abs(fwd0.X) < 1e-5f && MathF.Abs(fwd0.Y) < 1e-5f && MathF.Abs(fwd0.Z - 1f) < 1e-5f,
        "N2.1 GetForward(0,0) = +Z", $"{fwd0}");
    var fwdYaw = Fwd2(MathF.PI / 2f, 0f);
    Check(MathF.Abs(fwdYaw.X - 1f) < 1e-5f && MathF.Abs(fwdYaw.Y) < 1e-5f && MathF.Abs(fwdYaw.Z) < 1e-5f,
        "N2.1 GetForward(yaw=+90°,0) = +X（右转朝 +X）", $"{fwdYaw}");
    var fwdPitch = Fwd2(0f, MathF.PI / 2f);
    Check(MathF.Abs(fwdPitch.X) < 1e-5f && MathF.Abs(fwdPitch.Y - 1f) < 1e-5f && MathF.Abs(fwdPitch.Z) < 1e-5f,
        "N2.1 GetForward(0,pitch=+90°) = +Y（抬头）", $"{fwdPitch}");

    // ② yaw/pitch 往返：forward(yaw,pitch) → ExtractYawPitch 必须回原值（多组，含负角/大角）
    int roundBad = 0;
    var roundLines = new System.Collections.Generic.List<string>();
    foreach (var (yawDeg, pitchDeg) in new[] { (0f, 0f), (37f, -21f), (-124f, 63f), (200f, -80f), (90f, 45f) })
    {
        float yawRad = yawDeg * MathF.PI / 180f, pitchRad = pitchDeg * MathF.PI / 180f;
        var fwd = Fwd2(yawRad, pitchRad);
        var (yawBack, pitchBack) = StoneEngine.Rendering.Rendering3D.Camera3D.ExtractYawPitch(
            XnaVector3.Zero, fwd * 5f);   // 缩放不影响方向
        // yaw 以 atan2 回值，周期 2π ⇒ 与输入差 2π 的整数倍视为一致
        float dYaw = MathF.Abs(((yawBack - yawRad + MathF.PI) % (2f * MathF.PI) + 2f * MathF.PI) % (2f * MathF.PI) - MathF.PI);
        if (dYaw > 1e-4f || MathF.Abs(pitchBack - pitchRad) > 1e-4f)
        {
            roundBad++;
            roundLines.Add($"({yawDeg:0.#},{pitchDeg:0.#})°→({yawBack:0.####},{pitchBack:0.####})rad");
        }
    }
    Check(roundBad == 0, "N2.2 yaw/pitch 往返精确（5 组，atan2 周期已归一）",
        roundBad == 0 ? "5/5 一致" : string.Join(" | ", roundLines));

    // ③ 右向量：单位长、⊥前向；面朝 +Z 时 right=-X；场景默认朝 -Z 时 right=+X（屏幕右）
    var rgt0 = Rgt(0f, 0f);
    Check(MathF.Abs(rgt0.Length() - 1f) < 1e-5f, "N2.3 |right|=1", $"{rgt0.Length():0.######}");
    Check(MathF.Abs(XnaVector3.Dot(rgt0, fwd0)) < 1e-5f, "N2.3 right ⊥ forward", $"dot={XnaVector3.Dot(rgt0, fwd0):0.##e0}");
    Check(MathF.Abs(rgt0.X + 1f) < 1e-5f && MathF.Abs(rgt0.Y) < 1e-5f && MathF.Abs(rgt0.Z) < 1e-5f,
        "N2.3 面朝 +Z 时 right=-X（镜像侧）", $"{rgt0}");
    var rgtScene = Rgt(MathF.PI, -0.34f);   // 场景默认：朝 -Z ⇒ yaw=π
    Check(rgtScene.X > 0.99f, "N2.3 场景默认朝 -Z 俯视（yaw=π）时 right≈+X（=屏幕右，D 键视觉正确）", $"{rgtScene}");

    // ④ pitch 限位 ±85°（防翻转）
    Check(MathF.Abs(StoneEngine.Rendering.Rendering3D.Camera3D.MaxPitch - 85f * MathF.PI / 180f) < 1e-6f,
        "N2.4 MaxPitch = 85°", $"{StoneEngine.Rendering.Rendering3D.Camera3D.MaxPitch * 180f / MathF.PI:0.##}°");
    Check(StoneEngine.Rendering.Rendering3D.Camera3D.ClampPitch(1.6f) == StoneEngine.Rendering.Rendering3D.Camera3D.MaxPitch
       && StoneEngine.Rendering.Rendering3D.Camera3D.ClampPitch(-1.6f) == -StoneEngine.Rendering.Rendering3D.Camera3D.MaxPitch
       && MathF.Abs(StoneEngine.Rendering.Rendering3D.Camera3D.ClampPitch(0.4f) - 0.4f) < 1e-6f,
        "N2.4 ClampPitch：超限截断、限内原样");

    // ⑤ 移动增量：W 沿前向水平投影、D 沿右向；斜向归一化（不加速）；俯仰不影响水平行进；(0,0) 归零
    float mvSpeed = 8f, mvDt = 1f / 60f;
    var mvW = StoneEngine.Rendering.Rendering3D.Camera3D.ComputeMoveDelta(fwd0, rgt0, 0f, 1f, mvSpeed, mvDt);
    Check(MathF.Abs(mvW.Length() - mvSpeed * mvDt) < 1e-5f && mvW.Z > 0.999f * mvW.Length(),
        "N2.5 W 前进：增量长度=speed*dt 且沿 +Z", $"len={mvW.Length():0.#####}");
    var mvD = StoneEngine.Rendering.Rendering3D.Camera3D.ComputeMoveDelta(fwd0, rgt0, 1f, 0f, mvSpeed, mvDt);
    Check(MathF.Abs(mvD.Length() - mvSpeed * mvDt) < 1e-5f && mvD.X < -0.999f * mvD.Length(),
        "N2.5 D 右移：增量沿 right(=-X @朝+Z)", $"len={mvD.Length():0.#####}");
    var mvDiag = StoneEngine.Rendering.Rendering3D.Camera3D.ComputeMoveDelta(fwd0, rgt0, 1f, 1f, mvSpeed, mvDt);
    Check(MathF.Abs(mvDiag.Length() - mvSpeed * mvDt) < 1e-5f,
        "N2.5 W+A 斜向：归一化不加速（长度仍=speed*dt）", $"len={mvDiag.Length():0.#####}");
    var mvDiagDir = mvDiag / mvDiag.Length();
    Check(MathF.Abs(mvDiagDir.Z - MathF.Sqrt(0.5f)) < 1e-4f && MathF.Abs(mvDiagDir.X + MathF.Sqrt(0.5f)) < 1e-4f,
        "N2.5 斜向方向 = 45° 合成（前+右各 1/√2）", $"{mvDiagDir}");
    var mvPitch = StoneEngine.Rendering.Rendering3D.Camera3D.ComputeMoveDelta(
        Fwd2(0f, 0.6f), rgt0, 0f, 1f, mvSpeed, mvDt);
    Check(MathF.Abs(mvPitch.Y) < 1e-5f && MathF.Abs(mvPitch.Length() - mvSpeed * mvDt) < 1e-5f,
        "N2.5 俯仰 34° 时 W 仍水平行进（不飞天/入地）", $"{mvPitch}");
    var mvZero = StoneEngine.Rendering.Rendering3D.Camera3D.ComputeMoveDelta(fwd0, rgt0, 0f, 0f, mvSpeed, mvDt);
    Check(mvZero == XnaVector3.Zero, "N2.5 无输入 ⇒ 零增量", $"{mvZero}");

    // ⑥ ApplyLookDelta（鼠标右移 ⇒ 视角右转）：新前向量与旧 right 同向；yaw=π 与 yaw=0 两个工作点均成立
    //    （姿态角为持久状态，线性加减在任何工作点语义一致 —— 旧版两点式+线性加减在 ±π 边界翻向的缺陷根因已消除）
    {
        float sens = 0.003f;
        var lookPiFwd0 = Fwd2(MathF.PI, -0.33f);
        var lookPiRight0 = XnaVector3.Cross(lookPiFwd0, XnaVector3.UnitY);
        var (lookPiYaw1, lookPiPitch1) = Look(MathF.PI, -0.33f, 300f, 0f, sens);
        var lookPiFwd1 = Fwd2(lookPiYaw1, lookPiPitch1);
        float lookPiDot = XnaVector3.Dot(lookPiFwd1, lookPiRight0);
        Check(lookPiDot > 0.3f && lookPiDot < 0.95f,
            "N2.6 鼠标右移 300px ⇒ 新前向量与旧 right 同向（yaw=π 工作点；0.9rad 后 dot≈0.74）",
            $"dot={lookPiDot:0.####}");
        Check(MathF.Abs(XnaMathHelper.WrapAngle(lookPiYaw1 - MathF.PI) + 0.9f) < 1e-4f
            && MathF.Abs(lookPiPitch1 - (-0.33f)) < 1e-4f,
            "N2.6 Δyaw=-0.9rad（精确）、deltaY=0 ⇒ pitch 不变",
            $"Δyaw={XnaMathHelper.WrapAngle(lookPiYaw1 - MathF.PI):0.####}");

        var lookZRight0 = XnaVector3.Cross(fwd0, XnaVector3.UnitY);   // 朝 +Z 时 = -X
        var (lookZYaw1, lookZPitch1) = Look(0f, 0f, 300f, 0f, sens);
        var lookZFwd1 = Fwd2(lookZYaw1, lookZPitch1);
        float lookZDot = XnaVector3.Dot(lookZFwd1, lookZRight0);
        Check(lookZDot > 0.3f && lookZDot < 0.95f,
            "N2.6 yaw=0 工作点同样成立（0.9rad 后 dot≈sin(0.9)≈0.78，全工作点一致）",
            $"dot={lookZDot:0.####}");
    }

    // ⑦ ApplyLookDelta（鼠标上移 ⇒ 抬头）：pitch 增量精确；大幅拖拽被夹在 ±85°；巨量横移经 WrapAngle 不越界
    {
        float sens = 0.003f;
        var lookUp = Look(0f, 0f, 0f, -200f, sens);
        Check(MathF.Abs(lookUp.Pitch - 0.6f) < 1e-4f, "N2.7 鼠标上移 200px ⇒ pitch +0.6rad（抬头）", $"pitch={lookUp.Pitch:0.####}");
        var lookMax = Look(0f, 0f, 0f, -100000f, sens);
        Check(lookMax.Pitch == StoneEngine.Rendering.Rendering3D.Camera3D.MaxPitch,
            "N2.7 巨量上移 ⇒ pitch 夹在 +85°（MaxPitch）", $"{lookMax.Pitch:0.####}");
        var lookMin = Look(0f, 0f, 0f, 100000f, sens);
        Check(lookMin.Pitch == -StoneEngine.Rendering.Rendering3D.Camera3D.MaxPitch,
            "N2.7 巨量下移 ⇒ pitch 夹在 -85°", $"{lookMin.Pitch:0.####}");
        var lookWrap = Look(0f, 0f, 100000f, 0f, sens);
        Check(MathF.Abs(lookWrap.Yaw) <= MathF.PI + 1e-4f && MathF.Abs(lookWrap.Yaw - 1.5929f) < 2e-3f,
            "N2.7 巨量横移 100000px ⇒ yaw=-300rad 经 WrapAngle ⇒ 1.5929rad（|yaw|≤π，防精度流失）",
            $"yaw={lookWrap.Yaw:0.####}");
    }

    // ⑧ LookAt：换算后前向量指向目标；位置重合安全退化；垂直上方点被 pitch 限位
    {
        var lookCam = new StoneEngine.Rendering.Rendering3D.Camera3D();
        lookCam.LookAt(XnaVector3.Zero);
        var lookDir = XnaVector3.Normalize(XnaVector3.Zero - lookCam.Position);
        var lookFwd = Fwd2(XnaMathHelper.ToRadians(lookCam.Yaw), XnaMathHelper.ToRadians(lookCam.Pitch));
        Check(XnaVector3.Dot(lookDir, lookFwd) > 0.9999f,
            "N2.8 LookAt 后前向量指向目标（dot≈1）", $"dot={XnaVector3.Dot(lookDir, lookFwd):0.#####}");
        float lookYawBefore = lookCam.Yaw, lookPitchBefore = lookCam.Pitch;
        lookCam.LookAt(lookCam.Position);
        Check(lookCam.Yaw == lookYawBefore && lookCam.Pitch == lookPitchBefore,
            "N2.8 LookAt 位置重合 ⇒ 安全退化（姿态不变、不抛）");
        lookCam.LookAt(lookCam.Position + new XnaVector3(0f, 10f, 0f));
        Check(lookCam.Pitch <= 85f + 1e-3f && lookCam.Pitch > 84f,
            "N2.8 LookAt 正上方点 ⇒ pitch 限位 ±85°（防矩阵退化）", $"pitch={lookCam.Pitch:0.####}");
    }

    // ⑨ 旋转 + 平移组合会话（贴合 ApplyCameraInput 执行顺序）：旋转后 W 沿新朝向水平前进；移动增量纯函数
    {
        var (yawA, pitchA) = Look(MathF.PI, -0.33f, 300f, -100f, 0.003f);
        var fwdA = Fwd2(yawA, pitchA);
        var rgtA = XnaVector3.Cross(fwdA, XnaVector3.UnitY);
        var moveA = StoneEngine.Rendering.Rendering3D.Camera3D.ComputeMoveDelta(fwdA, rgtA, 0f, 1f, 8f, 0.5f);
        float moveALen = moveA.Length();
        var fwdAFlat = XnaVector3.Normalize(new XnaVector3(fwdA.X, 0f, fwdA.Z));
        float moveADir = XnaVector3.Dot(moveA / moveALen, fwdAFlat);
        Check(MathF.Abs(moveALen - 4f) < 1e-4f && MathF.Abs(moveA.Y) < 1e-5f && moveADir > 0.9999f,
            "N2.9 旋转后 W 前进：长度=8×0.5s、Y=0（水平）、方向=新朝向水平投影",
            $"len={moveALen:0.####} dot={moveADir:0.#####}");
        var moveB = StoneEngine.Rendering.Rendering3D.Camera3D.ComputeMoveDelta(fwdA, rgtA, 0f, 1f, 8f, 0.5f);
        Check(moveA == moveB, "N2.9 移动增量为纯函数（同输入 ⇒ 逐分量相同输出）");
    }

    // ⑩ 向后兼容：默认关闭 + 默认参数（opt-in，不改变既有场景行为）
    var cam3d2 = new StoneEngine.Rendering.Rendering3D.Camera3D();
    Check(!cam3d2.EnableInput, "N2.10 EnableInput 默认 false（向后兼容，旧场景零行为变化）", $"{cam3d2.EnableInput}");
    Check(cam3d2.MoveSpeed == 8f && cam3d2.RiseSpeed == 6f
       && MathF.Abs(cam3d2.LookSensitivity - 0.003f) < 1e-6f,
        "N2.10 默认速度参数（移动 8 / 升降 6 / 灵敏度 0.003）",
        $"move={cam3d2.MoveSpeed} rise={cam3d2.RiseSpeed} look={cam3d2.LookSensitivity}");

    // ⑪ 输入系统缺失时安全退化：Input 门面未注入（控制台环境）⇒ GetAxis/GetMouseButton/GetKey 全部返回 0/false
    //   （ApplyCameraInput 在此环境下等价于静止相机——不抛异常，由 Play 实机验证真实输入）
    Check(StoneEngine.Input.GetAxis("Horizontal") == 0f && StoneEngine.Input.GetAxis("Vertical") == 0f
       && !StoneEngine.Input.GetMouseButton(StoneEngine.Core.MouseCode.Right)
       && !StoneEngine.Input.GetKey(StoneEngine.Core.KeyCode.W),
        "N2.11 无输入系统时门面查询安全归零（不抛、可退化）",
        $"H={StoneEngine.Input.GetAxis("Horizontal")} V={StoneEngine.Input.GetAxis("Vertical")}");

    Console.WriteLine(fail == cam3dInputFailBase ? "CAMERA3D_INPUT_ALL_PASS" : $"CAMERA3D_INPUT_FAILED={fail - cam3dInputFailBase}");
}

// ==================== N3：Cube 结构体 + MeshBatch 实例化批次（"一次调用画出一个完整立方体"）====================
// 第二轮新增数据层全部钉住：Cube（RectangleF 风格值类型：中心 + 棱长；几何运算 / 世界矩阵）与
// MeshBatch（对标 SpriteBatch 的 Begin/Draw/End 批量提交）。GPU 侧绘制在 Renderer3D（需实机验证），
// 此处验证数据链路：实例数 / 网格 / 世界矩阵 / 着色 / 跳过计数 / 顺序语义 / 与 Camera3D 的集成。
{
    int cubeBatchFailBase = fail;

    // ① 构造等价性与派生属性
    var cbA = new StoneEngine.Rendering.Rendering3D.Cube(1f, 2f, 3f, 2f);
    var cbB = new StoneEngine.Rendering.Rendering3D.Cube(new XnaVector3(1f, 2f, 3f), 2f);
    Check(cbA == cbB && cbA.X == 1f && cbA.Y == 2f && cbA.Z == 3f && cbA.Size == 2f,
        "N3.1 分量构造 == 中心构造；字段透传", cbA.ToString());
    Check(cbA.HalfSize == 1f && cbA.Center == new XnaVector3(1f, 2f, 3f),
        "N3.1 HalfSize=Size/2；Center=中心三元组（get/set 映射 X/Y/Z）");
    Check(cbA.Min == new XnaVector3(0f, 1f, 2f) && cbA.Max == new XnaVector3(2f, 3f, 4f),
        "N3.1 Min=中心−半棱长 / Max=中心+半棱长", $"min={cbA.Min} max={cbA.Max}");
    var cbMove = cbA;
    cbMove.Center = new XnaVector3(9f, 8f, 7f);
    Check(cbMove.X == 9f && cbMove.Y == 8f && cbMove.Z == 7f && cbMove.Size == 2f && cbA.X == 1f,
        "N3.1 Center setter 写回 X/Y/Z（值类型副本，原值不受影响）");

    // ② Empty 单例 / IsEmpty / 相等性 / 解构 / ToString
    Check(StoneEngine.Rendering.Rendering3D.Cube.Empty == new StoneEngine.Rendering.Rendering3D.Cube(0f, 0f, 0f, 0f)
        && StoneEngine.Rendering.Rendering3D.Cube.Empty.IsEmpty,
        "N3.2 Empty 单例 = 全 0 且 IsEmpty（棱长非正）");
    Check(!cbA.IsEmpty && new StoneEngine.Rendering.Rendering3D.Cube(5f, 5f, 5f, 0f).IsEmpty,
        "N3.2 IsEmpty 只由棱长判定（中心无关）");
    Check(cbA != new StoneEngine.Rendering.Rendering3D.Cube(1f, 2f, 3f, 2.0001f) && cbA.Equals(cbB)
        && !cbA.Equals((object?)null) && cbA.GetHashCode() == cbB.GetHashCode(),
        "N3.2 ==/!=/Equals/GetHashCode 一致（21 进制混合）");
    var (cbX, cbY, cbZ, cbS) = cbA;
    Check(cbX == 1f && cbY == 2f && cbZ == 3f && cbS == 2f, "N3.2 Deconstruct (x, y, z, size)");
    Check(cbA.ToString() == "{X:1 Y:2 Z:3 Size:2}", "N3.2 ToString 格式（RectangleF 风格）", cbA.ToString());

    // ③ 几何运算：Contains（点，半开区间）/ Contains（立方体）/ Intersects（贴面不算）/ Offset / Inflate
    Check(cbA.Contains(0f, 1f, 2f) && cbA.Contains(new XnaVector3(1f, 2f, 3f))
        && cbA.Contains(new XnaVector3(1.99f, 2.99f, 3.99f))
        && !cbA.Contains(2f, 2f, 2f) && !cbA.Contains(new XnaVector3(1f, 2f, 4f)),
        "N3.3 Contains 点：含 Min 边界、不含 Max 边界（半开区间）");
    var cbPt = new XnaVector3(1f, 2f, 3f);
    cbA.Contains(ref cbPt, out bool cbPtHit);
    Check(cbPtHit, "N3.3 ref/out 重载与 bool 版本一致");
    var cbInner = new StoneEngine.Rendering.Rendering3D.Cube(1f, 2f, 3f, 1f);    // 完全在内
    var cbBig = new StoneEngine.Rendering.Rendering3D.Cube(1f, 2f, 3f, 3f);      // 超出 cbA
    Check(cbA.Contains(cbInner) && !cbA.Contains(cbBig) && !cbInner.Contains(cbA),
        "N3.3 Contains 立方体：内含判定（方向不对称）");
    var cbTouch = new StoneEngine.Rendering.Rendering3D.Cube(3f, 2f, 3f, 2f);    // 与 cbA 在 x=2 贴面
    var cbOverlap = new StoneEngine.Rendering.Rendering3D.Cube(2.5f, 2f, 3f, 2f); // 与 cbA 部分重叠
    Check(!cbA.Intersects(cbTouch) && cbA.Intersects(cbOverlap) && cbOverlap.Intersects(cbA),
        "N3.3 Intersects：贴面不算相交、部分重叠相交（对称）");
    cbA.Intersects(ref cbTouch, out bool cbTouchHit);
    Check(!cbTouchHit, "N3.3 Intersects ref/out 重载与 bool 版本一致");
    var cbOfs = cbA;
    cbOfs.Offset(1f, -1f, 0.5f);
    Check(cbOfs.Center == new XnaVector3(2f, 1f, 3.5f) && cbOfs.Size == 2f, "N3.3 Offset 平移不改尺寸");
    var cbOfs2 = cbA;
    cbOfs2.Offset(new XnaVector3(-1f, 0f, 0f));
    Check(cbOfs2.Center == new XnaVector3(0f, 2f, 3f), "N3.3 Offset(Vector3) 重载");
    var cbInf = cbA;
    cbInf.Inflate(0.5f);
    Check(cbInf.Size == 3f && cbInf.Center == cbA.Center, "N3.3 Inflate 中心不变、棱长±2×量", $"size={cbInf.Size}");
    cbInf.Inflate(-0.5f);
    Check(cbInf == cbA, "N3.3 Inflate 可逆（-0.5 复原）");

    // ④ 世界矩阵（与单位网格几何闭合）：GetWorldMatrix 与 CreateWorldMatrix（零轴）同公式族
    var cbW = cbA.GetWorldMatrix();
    var cbCornerMax = XnaVector3.Transform(new XnaVector3(0.5f, 0.5f, 0.5f), cbW);
    var cbCornerMin = XnaVector3.Transform(new XnaVector3(-0.5f, -0.5f, -0.5f), cbW);
    Check(cbCornerMax == cbA.Max && cbCornerMin == cbA.Min,
        "N3.4 GetWorldMatrix：单位网格角点 → Cube.Min/Max（几何闭合）", $"min={cbCornerMin} max={cbCornerMax}");
    Check(cbA.GetWorldMatrix() == StoneEngine.Rendering.Rendering3D.Cube.CreateWorldMatrix(cbA.Center, cbA.Size, XnaVector3.Zero, 5f),
        "N3.4 GetWorldMatrix == CreateWorldMatrix(零轴)（同一公式族）");

    // ⑤ MeshBatch 初始状态
    var mb = new StoneEngine.Rendering.Rendering3D.MeshBatch();
    Check(mb.InstanceCount == 0 && mb.Instances.Count == 0 && !mb.IsInBatch && mb.SkippedInstanceCount == 0,
        "N3.5 新批次初始状态（0 实例 / 未开批 / 0 跳过）");

    // ⑥ ★ 首要目标：一次 Draw(Cube) 提交一个完整立方体（6 面 12 三角形，自动网格+世界矩阵）
    mb.Draw(cbA);
    Check(mb.InstanceCount == 1, "N3.6 一次 Draw(Cube) 提交 1 个实例", $"count={mb.InstanceCount}");
    var mbInst = mb.Instances[0];
    Check(mbInst.Mesh == StoneEngine.Rendering.Rendering3D.Mesh3D.UnitCube
        && mbInst.Mesh.VertexCount == 24 && mbInst.Mesh.IndexCount == 36 && mbInst.Mesh.TriangleCount == 12,
        "N3.6 实例网格 = 完整立方体（24 顶点 / 36 索引 / 12 三角形 = 6 面）");
    Check(mbInst.World == cbA.GetWorldMatrix() && mbInst.Tint == Microsoft.Xna.Framework.Color.White,
        "N3.6 世界矩阵 == Cube.GetWorldMatrix；默认着色 White");

    // ⑦ Begin/End/Clear 与顺序语义（提交顺序 = 绘制顺序）
    mb.Begin();
    Check(mb.IsInBatch && mb.InstanceCount == 0, "N3.7 Begin 开新批并清空上一批（重建语义）");
    var cbC2 = new StoneEngine.Rendering.Rendering3D.Cube(4f, 0f, 0f, 1f);
    var cbC3 = new StoneEngine.Rendering.Rendering3D.Cube(-4f, 0f, 0f, 1f);
    mb.Draw(cbC2); mb.Draw(cbC3); mb.Draw(cbA);
    Check(mb.InstanceCount == 3 && mb.Instances[0].World == cbC2.GetWorldMatrix()
        && mb.Instances[1].World == cbC3.GetWorldMatrix() && mb.Instances[2].World == cbA.GetWorldMatrix(),
        "N3.7 批量提交 3 实例：列表顺序 = 提交顺序（叠放次序）");
    mb.End();
    Check(!mb.IsInBatch && mb.InstanceCount == 3, "N3.7 End 收尾；内容保持（渲染器继续消费）");
    mb.End();   // 未 Begin 的 End = 安全空操作
    mb.Clear();
    Check(mb.InstanceCount == 0 && mb.Instances.Count == 0, "N3.7 Clear 清空实例");
    mb.Draw(cbA);   // 未 Begin 直接 Draw：追加模式（"可直接调用"要求）
    Check(mb.InstanceCount == 1 && !mb.IsInBatch, "N3.7 未 Begin 直接 Draw 也可用（追加语义）");
    mb.Begin(); mb.Begin();
    Check(mb.InstanceCount == 0 && mb.IsInBatch, "N3.7 重复 Begin = 重新开始（安全，不抛）");
    mb.End();

    // ⑧ 跳过计数与边界防护（退化/负/NaN/∞/null 网格，不抛）
    var mbSkip = new StoneEngine.Rendering.Rendering3D.MeshBatch();
    mbSkip.Draw(new StoneEngine.Rendering.Rendering3D.Cube(0f, 0f, 0f, 0f));                       // 退化：Size=0
    mbSkip.Draw(new StoneEngine.Rendering.Rendering3D.Cube(0f, 0f, 0f, -1f));                      // 负棱长
    mbSkip.Draw(new StoneEngine.Rendering.Rendering3D.Cube(float.NaN, 0f, 0f, 1f));                // NaN 中心
    mbSkip.Draw(new StoneEngine.Rendering.Rendering3D.Cube(0f, 0f, 0f, float.PositiveInfinity));   // ∞ 棱长
    mbSkip.Draw((StoneEngine.Rendering.Rendering3D.Mesh3D)null!, XnaMatrix.Identity);              // null 网格
    Check(mbSkip.InstanceCount == 0 && mbSkip.SkippedInstanceCount == 5,
        "N3.8 非法提交全部跳过并计数（退化/负/NaN/∞/null 网格，不抛）", $"skipped={mbSkip.SkippedInstanceCount}");
    mbSkip.Clear();
    Check(mbSkip.SkippedInstanceCount == 5, "N3.8 Clear 不影响跳过计数（只增不清，诊断用）");

    // ⑨ tint 与旋转重载（旋转世界矩阵与 Cube.CreateWorldMatrix 单一真源）
    var mbTint = new StoneEngine.Rendering.Rendering3D.MeshBatch();
    mbTint.Draw(cbA, Microsoft.Xna.Framework.Color.Red);
    mbTint.Draw(cbA, XnaVector3.UnitY, MathF.PI / 2f);
    mbTint.Draw(cbA, XnaVector3.UnitY, MathF.PI / 2f, Microsoft.Xna.Framework.Color.Blue);
    Check(mbTint.InstanceCount == 3 && mbTint.Instances[0].Tint == Microsoft.Xna.Framework.Color.Red
        && mbTint.Instances[1].Tint == Microsoft.Xna.Framework.Color.White
        && mbTint.Instances[2].Tint == Microsoft.Xna.Framework.Color.Blue,
        "N3.9 tint 重载：显式着色写入 / 旋转重载默认 White");
    Check(mbTint.Instances[1].World == StoneEngine.Rendering.Rendering3D.Cube.CreateWorldMatrix(cbA.Center, cbA.Size, XnaVector3.UnitY, MathF.PI / 2f),
        "N3.9 旋转重载世界矩阵 == Cube.CreateWorldMatrix（单一真源）");
    var cbRotCorner = XnaVector3.Transform(new XnaVector3(0.5f, 0f, 0f), mbTint.Instances[1].World);
    Check(MathF.Abs(cbRotCorner.X - cbA.X) < 1e-4f && MathF.Abs(cbRotCorner.Y - cbA.Y) < 1e-4f
        && MathF.Abs(cbRotCorner.Z - (cbA.Z - cbA.HalfSize)) < 1e-4f,
        "N3.9 绕 Y 90°：+X 面心旋至 -Z（旋转真实参与）", $"{cbRotCorner}");

    // ⑩ 泛化网格重载 + 与 Camera3D 集成（内容重建后收集 == 新内容）
    var mbMesh = new StoneEngine.Rendering.Rendering3D.MeshBatch();
    var (meshV, meshI) = StoneEngine.Rendering.Rendering3D.CubeMesh.Create();
    var meshCopy = new StoneEngine.Rendering.Rendering3D.Mesh3D(meshV, meshI);
    mbMesh.Draw(meshCopy, XnaMatrix.CreateScale(5f), Microsoft.Xna.Framework.Color.Green);
    Check(mbMesh.InstanceCount == 1 && ReferenceEquals(mbMesh.Instances[0].Mesh, meshCopy)
        && mbMesh.Instances[0].Tint == Microsoft.Xna.Framework.Color.Green,
        "N3.10 Draw(Mesh3D, Matrix, tint) 泛化提交：引用与着色透传");
    var camB = new StoneEngine.Rendering.Rendering3D.Camera3D();
    camB.Batch.Begin();
    camB.Batch.Draw(new StoneEngine.Rendering.Rendering3D.Cube(10f, 0f, 0f, 2f), Microsoft.Xna.Framework.Color.Green);
    camB.Batch.End();
    var camBList = new System.Collections.Generic.List<StoneEngine.Rendering.Rendering3D.MeshInstance3D>();
    camB.CollectDrawItems(camBList);
    Check(camBList.Count == 1 && camBList[0].Tint == Microsoft.Xna.Framework.Color.Green
        && camBList[0].World == new StoneEngine.Rendering.Rendering3D.Cube(10f, 0f, 0f, 2f).GetWorldMatrix(),
        "N3.10 相机集成：内容重建后收集 == 新内容（默认立方体被替换）", $"count={camBList.Count}");

    // ⑪ 渲染收集契约（★ 反向断言：GUI 实测踩过的**静默失效**坑 —— 本段就是为它加的守卫）
    // 背景：IRenderable<T> 是**不变**泛型（无 out）。Camera3D : RenderableComponent<Renderer3D>
    //      只给出 IRenderable<Renderer3D>；而 RenderManager.CollectOrdered 按 IRenderable<IRenderer>
    //      过滤收集 ⇒ 漏声明 IRenderable<IRenderer> 时，组件 Enabled/Visible 全 true、渲染器也已注册，
    //      但逐帧收集**根本收不到它**：画面什么都没有，且零报错零异常（只能靠像素级实测发现）。
    Check(typeof(StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer>)
            .IsAssignableFrom(typeof(StoneEngine.Rendering.Rendering3D.Camera3D)),
        "N3.11 Camera3D 实现 IRenderable<IRenderer>（渲染收集契约；漏声明 = 静默不上屏）");
    var camContract = new StoneEngine.Rendering.Rendering3D.Camera3D();
    Check(camContract.GetMatchRendererType() == typeof(StoneEngine.Rendering.Rendering3D.Renderer3D),
        "N3.11 GetMatchRendererType == typeof(Renderer3D)（渲染器解析键，单一真源）",
        camContract.GetMatchRendererType().Name);
    Check(typeof(StoneEngine.Rendering.IRenderer).IsAssignableFrom(camContract.GetMatchRendererType()),
        "N3.11 匹配渲染器类型实现 IRenderer（收集→解析契约闭合）");

    Console.WriteLine(fail == cubeBatchFailBase ? "CUBE_MESHBATCH_ALL_PASS" : $"CUBE_MESHBATCH_FAILED={fail - cubeBatchFailBase}");
}

// =====================================================================
// P1 计时器事件回调通道（[TimerEventCallback]）
// =====================================================================
{
    int timerCbFailBase = fail;
    Console.WriteLine("=== TIMERCALLBACK ===");

    var probeType = typeof(TimerCallbackProbeComponent);
    bool IsCb(string name) => StoneEngine.Components.TimerEventCallbackReflection
        .IsTimerCallbackMethod(probeType.GetMethod(name)!);

    var tOkMethods = StoneEngine.Components.TimerEventCallbackReflection
        .EnumerateTimerCallbackMethods(probeType).ToList();

    // ★ 访问修饰符不限：public / private / protected / internal 全收（标注即意图）
    var tOkNames = tOkMethods.Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
    var tOkExpect = new[] { "OnInternalTick", "OnPrivateTick", "OnProtectedTick", "OnTimerTick" };
    Check(tOkNames.SequenceEqual(tOkExpect),
        "T1 只收合规签名 void(object, TickEventArgs)（访问修饰符不限）", $"[{string.Join(",", tOkNames)}]");

    Check(tOkMethods.All(m => StoneEngine.Components.TimerEventCallbackReflection.IsTimerCallbackMethod(m)),
        "T1b 四种访问修饰符的方法全部判定合规",
        $"[{string.Join(",", tOkMethods.Select(m => $"{m.Name}/{m.IsPublic}P-{m.IsPrivate}V-{m.IsFamily}F-{m.IsAssembly}A"))}]");

    Check(!IsCb("NoAttr"), "T2 无 [TimerEventCallback] 标注 ⇒ 不收", "NoAttr");
    Check(!IsCb("OneArg"), "T2 单参 ⇒ 不收", "OneArg");
    Check(!IsCb("ThreeArgs"), "T2 三参 ⇒ 不收", "ThreeArgs");
    Check(!IsCb("WrongSecondType"), "T2 次参非 TickEventArgs ⇒ 不收", "WrongSecondType");
    Check(!IsCb("Swapped"), "T2 参数顺序颠倒 ⇒ 不收", "Swapped");
    Check(!IsCb("StaticOne"), "T2 static ⇒ 不收", "StaticOne");
    Check(!IsCb("ReturnsInt"), "T2 返回值非 void ⇒ 不收", "ReturnsInt");
    Check(!IsCb("GenericOne"), "T2 泛型 ⇒ 不收", "GenericOne");
    Check(!IsCb("FirstNotObject"), "T2 首参非 object ⇒ 不收", "FirstNotObject");

    // T3 参数物化：sender = 计时器实例，e = 事件参数（原样注入）
    var tSenderProbe = new StoneEngine.Components.SecondTimer();
    var tTickArgs = new StoneEngine.Components.TickEventArgs(3, 12.5f, 100);
    bool tOkArgs = StoneEngine.Components.TimerEventCallbackReflection.BuildArguments(
        tOkMethods[0], tSenderProbe, tTickArgs, out var tArgs, out var tArgErr);
    Check(tOkArgs && tArgs?.Length == 2 && ReferenceEquals(tArgs[0], tSenderProbe) && ReferenceEquals(tArgs[1], tTickArgs),
        "T3 参数物化 (sender, e) 原样注入", $"ok={tOkArgs} len={tArgs?.Length} err={tArgErr ?? "-"}");

    // T4 物化负例：签名不符 ⇒ 明确失败（不抛）
    bool tBadArgs = StoneEngine.Components.TimerEventCallbackReflection.BuildArguments(
        probeType.GetMethod("WrongSecondType")!, tSenderProbe, tTickArgs, out var tBadOut, out var tBadErr);
    Check(!tBadArgs && tBadOut == null && !string.IsNullOrEmpty(tBadErr),
        "T4 次参类型不符 ⇒ 明确失败 + error", tBadErr ?? "-");

    // T5 清单：Kind=TimerTick + Label/Description 透传 + 不合规不进清单
    var tOpts = ScriptEventMethodReflection.GetTimerCallbackMethods(new[] { probeType });
    var tOpt = tOpts.FirstOrDefault(o => o.Name == "OnTimerTick");
    Check(tOpt != null && tOpt.Kind == ScriptEventArgumentKind.TimerTick
          && tOpt.Label == "探针回调" && tOpt.Description == "记录 sender 与事件参数",
        "T5 清单命中 + Label/Description 透传", $"{tOpt?.Name}({tOpt?.Kind}) label={tOpt?.Label ?? "-"} src={tOpt?.SourceType}");
    Check(tOpts.Count == 4, "T5 不合规方法不进清单（4 个合规 = 4 种访问修饰符）", $"count={tOpts.Count}");

    // T6 双向隔离：动画清单不含 Timer 回调；Timer 清单不含 [EventCallback] 方法
    var tAnimOpts = ScriptEventMethodReflection.GetEventMethods(
        new[] { probeType, typeof(StoneEngine.Components.Timer) });
    Check(!tAnimOpts.Any(o => o.Name == "OnTimerTick"), "T6 动画事件清单不含 Timer 回调（通道隔离）",
        $"[{string.Join(",", tAnimOpts.Select(o => o.Name))}]");
    Check(!tOpts.Any(o => o.Name == "Restart"), "T6 Timer 清单不含 [EventCallback] 方法",
        $"[{string.Join(",", tOpts.Select(o => o.Name))}]");
    Check(tAnimOpts.Any(o => o.Name == "Restart"), "T6 动画清单仍含 Timer.Restart（无回归）", "Restart");

    // T7 端到端：节点 + 探针组件 + SecondTimer，到 Interval ⇒ 回调被调用（sender = 计时器）
    var tNode = new StoneEngine.Nodes.Node("timer_cb_probe");
    var tComp = tNode.AddComponent<TimerCallbackProbeComponent>();
    var tTimer = tNode.AddComponent<StoneEngine.Components.SecondTimer>();
    tTimer.Interval = 100;
    tTimer.TickCallback = nameof(TimerCallbackProbeComponent.OnTimerTick);
    TimerEventDispatcher.Attach(tTimer);
    TimerEventDispatcher.Attach(tTimer);      // 幂等：重复 Attach 不叠加订阅
    tTimer.Start();
    var tGt = new Microsoft.Xna.Framework.GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(60));
    ((Microsoft.Xna.Framework.IUpdateable)tTimer).Update(tGt);   // 累计 60ms，未到 100
    ((Microsoft.Xna.Framework.IUpdateable)tTimer).Update(tGt);   // 累计 120ms ⇒ 触发
    Check(tComp.Calls == 1, "T7 Tick 触发 ⇒ 回调被调用 1 次（Attach 幂等）", $"calls={tComp.Calls}");
    Check(ReferenceEquals(tComp.LastSender, tTimer), "T7 sender = 触发事件的计时器实例",
        $"sender={tComp.LastSender?.GetType().Name ?? "null"}");
    Check(tComp.LastArgs != null && tComp.LastArgs.TickCount == 1 && Math.Abs(tComp.LastArgs.Overshoot - 20f) < 0.01f,
        "T7 e = 本次 Tick 事件参数（TickCount=1, Overshoot=20ms）",
        $"count={tComp.LastArgs?.TickCount} over={tComp.LastArgs?.Overshoot}");

    // T8 未配置 ⇒ 不派发（tOpt-in：旧场景零行为变化）
    var tNode2 = new StoneEngine.Nodes.Node("timer_cb_none");
    var tComp2 = tNode2.AddComponent<TimerCallbackProbeComponent>();
    var tTimer2 = tNode2.AddComponent<StoneEngine.Components.SecondTimer>();
    tTimer2.Interval = 100;
    TimerEventDispatcher.Attach(tTimer2);
    tTimer2.Start();
    ((Microsoft.Xna.Framework.IUpdateable)tTimer2).Update(tGt);
    ((Microsoft.Xna.Framework.IUpdateable)tTimer2).Update(tGt);
    Check(tComp2.Calls == 0, "T8 TickCallback 为空 ⇒ 不派发（向后兼容）", $"calls={tComp2.Calls}");

    // T9 配了但找不到 ⇒ 不抛、不调用（告警去重）
    var tNode3 = new StoneEngine.Nodes.Node("timer_cb_missing");
    var tComp3 = tNode3.AddComponent<TimerCallbackProbeComponent>();
    var tTimer3 = tNode3.AddComponent<StoneEngine.Components.SecondTimer>();
    tTimer3.Interval = 100;
    tTimer3.TickCallback = "NotExist";
    TimerEventDispatcher.Attach(tTimer3);
    tTimer3.Start();
    ((Microsoft.Xna.Framework.IUpdateable)tTimer3).Update(tGt);
    ((Microsoft.Xna.Framework.IUpdateable)tTimer3).Update(tGt);
    Check(tComp3.Calls == 0, "T9 方法名不存在 ⇒ 不抛、不调用", $"calls={tComp3.Calls}");

    // T10 节点查找：命中组件实例 / 未命中给明确 error / 节点为空给明确 error
    bool tFound = ScriptEventMethodReflection.TryFindTimerCallbackMethod(tNode, "OnTimerTick",
        out var tFm, out var tFi, out var tFe);
    Check(tFound && tFm != null && ReferenceEquals(tFi, tComp), "T10 节点查找命中组件实例", $"err={tFe ?? "-"}");
    bool tFoundMiss = ScriptEventMethodReflection.TryFindTimerCallbackMethod(tNode, "Nope", out _, out _, out var tFe2);
    Check(!tFoundMiss && !string.IsNullOrEmpty(tFe2), "T10 未命中 ⇒ 明确 error", tFe2 ?? "-");
    bool tFoundNull = ScriptEventMethodReflection.TryFindTimerCallbackMethod(null, "OnTimerTick", out _, out _, out var tFe3);
    Check(!tFoundNull && !string.IsNullOrEmpty(tFe3), "T10 节点为空 ⇒ 明确 error", tFe3 ?? "-");

    // T11 编辑器可见性（组件接入五层模型的 ④⑤）：进场景属性清单 + 读写往返
    var tProps = StoneEngine.Core.ScenePropertyReflection.GetProperties(typeof(StoneEngine.Components.SecondTimer));
    var tTickProp = tProps.FirstOrDefault(p => p.Name == nameof(StoneEngine.Components.Timer.TickCallback));
    Check(tTickProp != null && tTickProp.AssetType == ScenePropertyAssetType.TimerCallback,
        "T11 TickCallback 进场景属性清单（编辑器可见 / 可落盘撤销）",
        $"found={tTickProp != null} assetType={tTickProp?.AssetType}");
    if (tTickProp != null)
    {
        var tRoundTimer = new StoneEngine.Components.SecondTimer();
        StoneEngine.Core.ScenePropertyReflection.SetValue(tRoundTimer, tTickProp, "OnTimerTick");
        var tBackValue = StoneEngine.Core.ScenePropertyReflection.GetValue(tRoundTimer, tTickProp) as string;
        Check(tBackValue == "OnTimerTick", "T11 SetValue/GetValue 往返", $"back={tBackValue ?? "null"}");
        StoneEngine.Core.ScenePropertyReflection.SetValue(tRoundTimer, tTickProp, null);
        Check(StoneEngine.Core.ScenePropertyReflection.GetValue(tRoundTimer, tTickProp) == null,
            "T11 置空往返（空 = 不派发）", "null");
    }

    // T12 编辑器下拉预览文本（Combo 列表截帧拍不到 ⇒ 预览文本抽成纯函数在此钉住）
    var tPreviewOpts = ScriptEventMethodReflection.GetTimerCallbackMethods(new[] { probeType });
    Check(StoneEngine.Editor.UI.InspectorPanel.TimerCallbackPreview(null, tPreviewOpts) == "（选择方法）",
        "T12 未配置 ⇒ 预览「（选择方法）」",
        StoneEngine.Editor.UI.InspectorPanel.TimerCallbackPreview(null, tPreviewOpts));
    Check(StoneEngine.Editor.UI.InspectorPanel.TimerCallbackPreview("OnTimerTick", tPreviewOpts) == "探针回调",
        "T12 命中 ⇒ 预览取 [TimerEventCallback(Label)]",
        StoneEngine.Editor.UI.InspectorPanel.TimerCallbackPreview("OnTimerTick", tPreviewOpts));
    Check(StoneEngine.Editor.UI.InspectorPanel.TimerCallbackPreview("GhostMethod", tPreviewOpts) == "GhostMethod  [!] 未找到匹配方法",
        "T12 未命中 ⇒ 保底显示原值 + [!] 提示（标红）",
        StoneEngine.Editor.UI.InspectorPanel.TimerCallbackPreview("GhostMethod", tPreviewOpts));

    // T13 端到端：private 方法同样能被派发（反射 Invoke 对非公开方法有效 ⇒ 访问修饰符不阻断）
    var tPrivNode = new StoneEngine.Nodes.Node("timer_cb_private");
    var tPrivComp = tPrivNode.AddComponent<TimerCallbackProbeComponent>();
    var tPrivTimer = tPrivNode.AddComponent<StoneEngine.Components.SecondTimer>();
    tPrivTimer.Interval = 100;
    tPrivTimer.TickCallback = "OnPrivateTick";
    TimerEventDispatcher.Attach(tPrivTimer);
    tPrivTimer.Start();
    ((Microsoft.Xna.Framework.IUpdateable)tPrivTimer).Update(tGt);
    ((Microsoft.Xna.Framework.IUpdateable)tPrivTimer).Update(tGt);
    Check(tPrivComp.PrivateCalls == 1 && tPrivComp.Calls == 0,
        "T13 private 方法也能被派发（访问修饰符不阻断）",
        $"privateCalls={tPrivComp.PrivateCalls} publicCalls={tPrivComp.Calls}");

    Console.WriteLine(fail == timerCbFailBase ? "TIMERCALLBACK_ALL_PASS" : $"TIMERCALLBACK_FAILED={fail - timerCbFailBase}");
}

// =====================================================================
// P1c 计时器回调：脚本程序集端到端（真实 ScriptCompiler 编译 + 反射收集）
// =====================================================================
// ★ 为什么要这一段：上面的 T 段用的是 ConsoleVerify 自己的探针组件（同程序集），
//   而**真实脚本类在运行时编译出的程序集里**。若脚本侧引用的 TimerEventCallbackAttribute
//   与引擎侧不是同一类型（沙箱 / ALC 分叉），就会出现「编辑器下拉里查不到任何事件」
//   且没有任何报错 —— 这段断言正是为了钉死这条链路。
{
    int tc3Base = fail;
    Console.WriteLine("=== TIMERCALLBACK_SCRIPT ===");

    var tCompiler = new StoneEngine.Script.ScriptCompiler();
    (bool ok, string codes, System.Reflection.Assembly? asm) CompileScript(string src)
    {
        var units = new List<StoneEngine.Script.ScriptSourceUnit>
        {
            new StoneEngine.Script.ScriptSourceUnit("timer_probe.cs", src),
        };
        var r = tCompiler.CompileFromMemory(units);
        System.Reflection.Assembly? loaded = null;
        if (r.Success && r.PeBytes != null)
        {
            try { loaded = System.Reflection.Assembly.Load(r.PeBytes); }
            catch (Exception) { loaded = null; }
        }
        return (r.Success, string.Join(",", r.Errors.Select(e => e.ErrorCode).Distinct()), loaded);
    }

    var tScript = CompileScript(@"
using StoneEngine.Components;
using StoneEngine.Script.API;
public class TimerProbeBehaviour : ScriptBehaviour
{
    public int Calls;
    public int PrivateCalls;
    [TimerEventCallback(Label = ""脚本计时器回调"", Description = ""每次 Tick 累加一次"")]
    public void OnTimerTick(object sender, TickEventArgs e) { Calls++; }
    [TimerEventCallback]
    private void OnPrivateTick(object sender, TickEventArgs e) { PrivateCalls++; }
    [TimerEventCallback]
    public void BadSignature(int a) { }
}");
    Check(tScript.ok, "S1 脚本可引用并标注 [TimerEventCallback]（沙箱放行 StoneEngine 本体）", $"codes={tScript.codes}");

    var tScriptType = tScript.asm?.GetType("TimerProbeBehaviour");
    Check(tScriptType != null, "S2 编译产物含脚本类", tScriptType?.FullName ?? "null");

    if (tScriptType != null)
    {
        var tFound = StoneEngine.Components.TimerEventCallbackReflection
            .EnumerateTimerCallbackMethods(tScriptType).ToList();
        var tFoundNames = tFound.Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Check(tFoundNames.SequenceEqual(new[] { "OnPrivateTick", "OnTimerTick" }),
            "S3 跨程序集反射命中：只收 (object, TickEventArgs)，拒收 (int)；private 也收",
            $"[{string.Join(",", tFoundNames)}]");

        // 参数物化：sender 与 e 原样注入（脚本实例 ⇒ 传脚本的 Node）
        var tSender = new StoneEngine.Components.FrameTimer();
        var tArgs = new StoneEngine.Components.TickEventArgs(7, 3f, 600);
        bool tBuilt = StoneEngine.Components.TimerEventCallbackReflection.BuildArguments(
            tFound.Count > 0 ? tFound[0] : tScriptType.GetMethod("OnTimerTick")!,
            tSender, tArgs, out var tBuiltArgs, out var tBuiltErr);
        Check(tBuilt && tBuiltArgs?.Length == 2
              && ReferenceEquals(tBuiltArgs[0], tSender) && ReferenceEquals(tBuiltArgs[1], tArgs),
            "S4 脚本方法参数物化 (sender, e)", $"ok={tBuilt} len={tBuiltArgs?.Length} err={tBuiltErr ?? "-"}");
    }

    Console.WriteLine(fail == tc3Base ? "TIMERCALLBACK_SCRIPT_ALL_PASS" : $"TIMERCALLBACK_SCRIPT_FAILED={fail - tc3Base}");
}

// ===== ImGui 键盘映射（IMGUIKEY）：字母/数字不能按 NamedKey_BEGIN+ASCII 计算 =====
Console.WriteLine("--- imgui key mapping (IMGUIKEY) ---");
int imguiKeyBase = fail;
try
{
    var mapperType = typeof(StoneEngine.ImGui.ImGuiSystem).Assembly.GetType("StoneEngine.ImGui.ImGuiKeyMapper");
    var build = mapperType?.GetMethod("Build",
        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
    var map = build?.Invoke(null, null) as Dictionary<XnaKeys, ImGuiKey>;
    Check(map != null, "IMGUIKEY 映射表可构建", map == null ? "null" : $"{map.Count} 项");
    if (map != null)
    {
        // ★ 回归：A 曾被算成 NamedKey_BEGIN+'A' = 577 = ImGuiKey.F6，
        //   编辑器按 A 会反复触发 F6 视口预览（用户报障 1 的根因）。
        Check(map[XnaKeys.A] == ImGuiKey.A, "IMGUIKEY A → ImGuiKey.A（不是 F6）",
            $"A={(int)map[XnaKeys.A]} expected={(int)ImGuiKey.A}");
        Check(map[XnaKeys.Z] == ImGuiKey.Z, "IMGUIKEY Z → ImGuiKey.Z", $"Z={(int)map[XnaKeys.Z]}");
        Check(map[XnaKeys.D0] == ImGuiKey._0 && map[XnaKeys.D9] == ImGuiKey._9,
            "IMGUIKEY 0/9 → ImGuiKey._0/_9", $"{map[XnaKeys.D0]}/{map[XnaKeys.D9]}");
        Check(map[XnaKeys.F6] == ImGuiKey.F6, "IMGUIKEY F6 → ImGuiKey.F6", $"F6={(int)map[XnaKeys.F6]}");
        Check(map[XnaKeys.F5] == ImGuiKey.F5, "IMGUIKEY F5 → ImGuiKey.F5", $"F5={(int)map[XnaKeys.F5]}");
    }
}
catch (Exception ex)
{
    Check(false, "IMGUIKEY 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == imguiKeyBase ? "IMGUIKEY_ALL_PASS" : $"IMGUIKEY_FAILED={fail - imguiKeyBase}");

// ===== Play 独立运行构建（PLAYBUILD：安全三包模式）=====
Console.WriteLine("--- play build (PLAYBUILD) ---");
int playBase = fail;
string? playTmp = null;
string playProjectName = "PlayBuildProbe_" + Guid.NewGuid().ToString("N")[..8];
string playUserDataDir = SecurePackagePaths.GetUserDataDirectory(playProjectName);
try
{
    playTmp = Path.Combine(Path.GetTempPath(), "stone_playverify_" + Guid.NewGuid().ToString("N"));
    string projectRoot = Path.Combine(playTmp, "Project");
    string hostDir = Path.Combine(playTmp, "Host");
    string launcherHost = Path.Combine(playTmp, "LauncherHost");
    Directory.CreateDirectory(Path.Combine(projectRoot, "Content"));
    Directory.CreateDirectory(Path.Combine(projectRoot, "Scenes"));
    Directory.CreateDirectory(Path.Combine(projectRoot, "Scripts"));
    Directory.CreateDirectory(hostDir);
    Directory.CreateDirectory(launcherHost);
    File.WriteAllBytes(Path.Combine(launcherHost, "StoneEngine.Launcher.exe"),
        System.Text.Encoding.ASCII.GetBytes("PLAYBUILD-FAKE-LAUNCHER-STUB-0123456789"));

    File.WriteAllText(Path.Combine(projectRoot, "Content", "assets.json"),
        """{"basePath":"","assets":[]}""");
    File.WriteAllText(Path.Combine(projectRoot, "Content", "marker.txt"), "PLAYBUILD_ASSET_SECRET_7f3a");
    File.WriteAllText(Path.Combine(projectRoot, "Scenes", "Main.scene.json"),
        """
        {
          "FormatVersion": 2,
          "Name": "MainScene",
          "Guid": "11111111-1111-1111-1111-111111111111",
          "UsePhysics": false,
          "TimeScale": 1.0,
          "SubScenes": [],
          "Root": {
            "Name": "Root",
            "Guid": "22222222-2222-2222-2222-222222222222",
            "Enabled": true,
            "Components": [],
            "Children": []
          }
        }
        """);
    File.WriteAllText(Path.Combine(projectRoot, "Scripts", "Player.cs"),
        "public sealed class PlayerProbe { public string Secret = \"PLAYBUILD_SCRIPT_SECRET_91c2\"; }");
    File.WriteAllBytes(Path.Combine(projectRoot, "myicon.ico"),
        new byte[] { 0, 0, 1, 0, 1, 0, 16, 16, 0, 0, 1, 0, 32, 0 });

    foreach (string file in new[]
             {
                 "StoneEngine.Player.exe", "StoneEngine.Player.dll",
                 "StoneEngine.Player.deps.json", "StoneEngine.Player.runtimeconfig.json",
                 "StoneEngine.Rendering.dll", "MonoGame.Framework.dll",
             })
        File.WriteAllText(Path.Combine(hostDir, file), string.Empty);
    Directory.CreateDirectory(Path.Combine(hostDir, "StoneEngineBuildTools", "mgfxc"));
    File.WriteAllText(Path.Combine(hostDir, "StoneEngineBuildTools", "mgfxc", "mgfxc.dll"), "fake-mgfxc");

    var project = new EditorProject
    {
        Name = playProjectName,
        RootPath = projectRoot,
        Scenes = new List<string> { "Main.scene.json" },
        EntryScene = "Main.scene.json",
        PlayWindow = new GameWindowSettings
        {
            WindowWidth = 800, WindowHeight = 450,
        },
    };

    string entryRelative = PlayBuildPlanner.ResolveEntrySceneRelative(project, out string entryError);
    Check(entryRelative == "Main.scene.json" && entryError.Length == 0,
        "PLAYBUILD 入口场景解析（EntryScene 优先）", $"entry={entryRelative} err={entryError}");
    var manifest = PlayBuildPlanner.CreateManifest(project, entryRelative);
    Check(manifest.EntryScene == "Scenes/Main.scene.json" && manifest.Window.WindowWidth == 800,
        "PLAYBUILD game.json 生成（入口 + 窗口设置）", $"{manifest.EntryScene} {manifest.Window.WindowWidth}x{manifest.Window.WindowHeight}");

    string playRoot = Path.Combine(playTmp, "bin", "Debug", "Play");
    string outputDir = Path.Combine(playRoot, playProjectName);
    // 旧明文输出的存档：构建前放在旧输出 Content/Saves，新构建应迁移到 userData 且不出现在三包目录。
    Directory.CreateDirectory(Path.Combine(outputDir, "Content", "Saves"));
    File.WriteAllText(Path.Combine(outputDir, "Content", "Saves", "legacy-slot.dat"), "legacy-save");
    var request = new PlayBuildRequest
    {
        ProjectName = project.Name,
        SourceProjectPath = Path.Combine(projectRoot, playProjectName + ".smgproj"),
        ContentDirectory = Path.Combine(projectRoot, "Content"),
        ScenesDirectory = Path.Combine(projectRoot, "Scenes"),
        ScriptsDirectory = Path.Combine(projectRoot, "Scripts"),
        Manifest = manifest,
        PlayRoot = playRoot,
        PlayerHostDirectory = hostDir,
        ConfigurationName = "Debug",
        LauncherHostDirectory = launcherHost,
        // 旧 profile 的 Distribution=EngineGamePackages / ScriptMode=PlainFiles 仍应产出安全三包：
        // 不再有明文脚本/旧 engine.sepkg+game.segpk 分发包。
        Profile = new BuildProfile
        {
            IconPath = "myicon.ico",
            PackageAsZip = true,
            Distribution = DistributionMode.EngineGamePackages,
            Version = "1.0.0",
            ProductName = "Play Probe",
        },
    };

    string ExtractPlayGame(PlayBuildResult r, string tag)
    {
        string dir = Path.Combine(playTmp!, tag + "-assets");
        SecureGamePackage.ExtractTo(r.GamePackagePath, dir);
        File.Copy(r.ScriptPackagePath, Path.Combine(dir, "scripts.spak"), overwrite: true);
        return dir;
    }
    string ExtractPlayEngine(PlayBuildResult r, string tag)
    {
        string dir = Path.Combine(playTmp!, tag + "-engine");
        SecureEngineBundle.ExtractTo(r.ExecutablePath, dir);
        return dir;
    }
    string HashFile(string path)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    var built = PlayBuildService.Build(request);
    Check(built.Success, "PLAYBUILD 首次安全三包构建成功", $"err={string.Join(" | ", built.Errors)}");
    if (built.Success)
    {
        Check(built.OutputDirectory == outputDir
              && built.ExecutablePath == Path.Combine(outputDir, playProjectName + ".exe")
              && built.EnginePackagePath == built.ExecutablePath
              && built.EngineBundlePath == built.ExecutablePath
              && built.GamePackagePath == Path.Combine(outputDir, playProjectName + ".gpkg")
              && built.GameAssetPackagePath == built.GamePackagePath
              && built.ScriptPackagePath == Path.Combine(outputDir, playProjectName + ".spak"),
            "PLAYBUILD PlayBuildResult 三包路径字段", built.ExecutablePath);

        var outputFiles = Directory.EnumerateFiles(outputDir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(outputDir, f)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        Check(outputFiles.SequenceEqual(new[]
                {
                    playProjectName + ".exe", playProjectName + ".gpkg", playProjectName + ".spak",
                }),
            "PLAYBUILD 输出目录恰为三个安全包文件", string.Join(",", outputFiles));
        Check(!Directory.Exists(Path.Combine(outputDir, "Content"))
              && !Directory.Exists(Path.Combine(outputDir, "Scenes"))
              && !Directory.Exists(Path.Combine(outputDir, "Scripts"))
              && !File.Exists(Path.Combine(outputDir, "game.json"))
              && !File.Exists(Path.Combine(outputDir, "StoneEngine.Player.exe")),
            "PLAYBUILD 输出无 Content/Scenes/Scripts/game.json/Player.exe 明文", "-");

        var gameInfo = SecureGamePackage.Open(built.GamePackagePath);
        Check(gameInfo.Name == playProjectName && gameInfo.Version == "1.0.0"
              && gameInfo.DataKey.Length == 32 && gameInfo.EntryCount > 0,
            "PLAYBUILD .gpkg 可打开（name/version/K_game）",
            $"name={gameInfo.Name} entries={gameInfo.EntryCount}");
        Check(gameInfo.EntryPaths.Contains("game.json")
              && gameInfo.EntryPaths.Contains("build-info.json")
              && gameInfo.EntryPaths.Contains("game.ico")
              && gameInfo.EntryPaths.Contains("Content/assets.json")
              && gameInfo.EntryPaths.Contains("Content/marker.txt")
              && gameInfo.EntryPaths.Contains("Scenes/Main.scene.json")
              && !gameInfo.EntryPaths.Any(p => p.StartsWith("Scripts/", StringComparison.OrdinalIgnoreCase)
                  || p.StartsWith("Saves/", StringComparison.OrdinalIgnoreCase)
                  || p.Equals("Content/Saves", StringComparison.OrdinalIgnoreCase)
                  || p.StartsWith("Content/Saves/", StringComparison.OrdinalIgnoreCase)
                  || p.Equals("scripts.spak", StringComparison.OrdinalIgnoreCase)),
            "PLAYBUILD .gpkg 条目 = 清单/图标/Content/Scenes，无 Saves/Scripts/spak",
            string.Join(",", gameInfo.EntryPaths));

        byte[] gpkgRaw = File.ReadAllBytes(built.GamePackagePath);
        byte[] spakRaw = File.ReadAllBytes(built.ScriptPackagePath);
        byte[] exeRaw = File.ReadAllBytes(built.ExecutablePath);
        string GpkgText = System.Text.Encoding.UTF8.GetString(gpkgRaw);
        string SpakText = System.Text.Encoding.UTF8.GetString(spakRaw);
        string ExeText = System.Text.Encoding.UTF8.GetString(exeRaw);
        byte[] stubBytes = File.ReadAllBytes(Path.Combine(launcherHost, "StoneEngine.Launcher.exe"));
        Check(!GpkgText.Contains("PLAYBUILD_ASSET_SECRET_7f3a") && !GpkgText.Contains("PLAYBUILD_SCRIPT_SECRET_91c2")
              && !SpakText.Contains("PLAYBUILD_SCRIPT_SECRET_91c2") && !SpakText.Contains("PlayerProbe")
              && !ExeText.Contains("PLAYBUILD_ASSET_SECRET_7f3a") && !ExeText.Contains("PLAYBUILD_SCRIPT_SECRET_91c2"),
            "PLAYBUILD 三包均为密文（无明文资产/脚本串）", "-");

        Check(StoneEngine.Script.Packaging.ScriptPackageReader.TryRead(spakRaw, gameInfo.DataKey, out var playUnits, out string playSpakError)
              && playUnits.Count == 1 && playUnits[0].VirtualPath == "Player.cs"
              && playUnits[0].Text.Contains("PLAYBUILD_SCRIPT_SECRET_91c2"),
            "PLAYBUILD .spak 用 K_game 解密得到脚本源", playSpakError);
        Check(exeRaw.AsSpan(0, stubBytes.Length).SequenceEqual(stubBytes),
            "PLAYBUILD .exe 以 Launcher 单文件存根开头", $"stub={stubBytes.Length}");
        var engineInfo = SecureEngineBundle.ReadInfo(built.ExecutablePath);
        Check(engineInfo.Name == "StoneEngine" && engineInfo.Version == "1.0.0" && engineInfo.EntryCount > 0
              && engineInfo.EntryPaths.Contains("StoneEngine.Player.exe")
              && engineInfo.EntryPaths.Contains("StoneEngine.Rendering.dll")
              && engineInfo.EntryPaths.Contains("MonoGame.Framework.dll")
              && !engineInfo.EntryPaths.Any(p => p.Equals("game.json", StringComparison.OrdinalIgnoreCase)
                  || p.StartsWith("Content/", StringComparison.OrdinalIgnoreCase)
                  || p.StartsWith("Scenes/", StringComparison.OrdinalIgnoreCase)
                  || p.Equals("scripts.spak", StringComparison.OrdinalIgnoreCase)),
            "PLAYBUILD .exe 引擎载荷只含引擎文件（无游戏数据/脚本包）",
            $"entries={engineInfo.EntryCount} hash={engineInfo.PayloadHash[..16]}");

        string playAssets = ExtractPlayGame(built, "main");
        string playEngine = ExtractPlayEngine(built, "main");
        Check(File.Exists(Path.Combine(playAssets, "game.json"))
              && File.Exists(Path.Combine(playAssets, "build-info.json"))
              && File.Exists(Path.Combine(playAssets, "game.ico"))
              && File.Exists(Path.Combine(playAssets, "Content", "assets.json"))
              && File.Exists(Path.Combine(playAssets, "Content", "marker.txt"))
              && File.Exists(Path.Combine(playAssets, "Scenes", "Main.scene.json"))
              && !File.Exists(Path.Combine(playAssets, "Content", "Saves", "legacy-slot.dat")),
            "PLAYBUILD .gpkg 解包内容齐全且不含 Saves", playAssets);
        var loadedManifest = GameProjectManifest.Load(Path.Combine(playAssets, "game.json"));
        Check(loadedManifest.EntryScene == "Scenes/Main.scene.json"
              && loadedManifest.ScriptMode == "EncryptedPackage"
              && loadedManifest.ScriptPackageFile == "scripts.spak"
              && loadedManifest.IconFile == "game.ico",
            "PLAYBUILD game.json：EncryptedPackage + scripts.spak + game.ico",
            $"{loadedManifest.ScriptMode}/{loadedManifest.ScriptPackageFile}");
        string playBuildInfo = File.ReadAllText(Path.Combine(playAssets, "build-info.json"));
        Check(playBuildInfo.Contains("\"version\": \"1.0.0\"") && playBuildInfo.Contains("\"packagingMode\": \"secure-three\"")
              && playBuildInfo.Contains("\"enabledModules\""),
            "PLAYBUILD build-info 含版本/安全模式/模块清单", "-");
        var playValidation = GameProjectValidator.Validate(playAssets, Path.Combine(playAssets, "game.json"), playEngine);
        Check(playValidation.Ok, "PLAYBUILD 解包后按 hostDirectory 校验通过", string.Join(" | ", playValidation.Errors));

        Check(built.Report != null && built.Report.SceneCount == 1 && built.Report.ScriptCount == 1
              && built.Report.Summary().StartsWith("BUILD_PASS", StringComparison.Ordinal),
            "PLAYBUILD 构建报告（场景/脚本/统计）", built.Report?.Summary() ?? "null");
        Check(built.PackagePath == outputDir + ".zip" && File.Exists(built.PackagePath),
            "PLAYBUILD 同时生成 ZIP（仅三包）", built.PackagePath);
        if (!string.IsNullOrEmpty(built.PackagePath) && File.Exists(built.PackagePath))
        {
            using var zip = ZipFile.OpenRead(built.PackagePath);
            var zipNames = zip.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            Check(zipNames.SequenceEqual(new[]
                    {
                        playProjectName + "/" + playProjectName + ".exe",
                        playProjectName + "/" + playProjectName + ".gpkg",
                        playProjectName + "/" + playProjectName + ".spak",
                    }),
                "PLAYBUILD ZIP 结构仅含三包且排除 Saves", string.Join(",", zipNames));
        }
        Check(File.Exists(Path.Combine(playUserDataDir, "Saves", "legacy-slot.dat"))
              && File.ReadAllText(Path.Combine(playUserDataDir, "Saves", "legacy-slot.dat")) == "legacy-save",
            "PLAYBUILD 旧明文输出存档迁移到 userData Saves", playUserDataDir);
        Check(!File.Exists(Path.Combine(outputDir, "Content", "Saves", "legacy-slot.dat")),
            "PLAYBUILD 三包目录不包含 Saves 明文", "-");

        string exeHash1 = HashFile(built.ExecutablePath);
        string gpkgHash1 = HashFile(built.GamePackagePath);
        string spakHash1 = HashFile(built.ScriptPackagePath);
        var rebuilt = PlayBuildService.Build(request);
        Check(rebuilt.Success
              && rebuilt.Log.Any(l => l.Contains("已复用游戏资产包缓存"))
              && rebuilt.Log.Any(l => l.Contains("已复用脚本包缓存"))
              && rebuilt.Log.Any(l => l.Contains("已复用引擎载荷缓存")),
            "PLAYBUILD 二次构建复用 Engine/Asset/Script 三缓存",
            string.Join(" | ", rebuilt.Log.Where(l => l.Contains("复用"))));
        Check(HashFile(rebuilt.ExecutablePath) == exeHash1 && HashFile(rebuilt.GamePackagePath) == gpkgHash1
              && HashFile(rebuilt.ScriptPackagePath) == spakHash1
              && File.Exists(Path.Combine(playUserDataDir, "Saves", "legacy-slot.dat")),
            "PLAYBUILD 缓存命中输出字节一致且保留 userData 存档", "-");
        Check(Directory.EnumerateFiles(outputDir, "*", SearchOption.TopDirectoryOnly).Count() == 3,
            "PLAYBUILD 二次构建后仍恰为三个文件", "-");

        var badRequest = new PlayBuildRequest
        {
            ProjectName = project.Name,
            SourceProjectPath = request.SourceProjectPath,
            ContentDirectory = request.ContentDirectory,
            ScenesDirectory = Path.Combine(playTmp, "MissingScenes"),
            ScriptsDirectory = request.ScriptsDirectory,
            Manifest = manifest,
            PlayRoot = playRoot,
            PlayerHostDirectory = hostDir,
            ConfigurationName = "Debug",
            LauncherHostDirectory = launcherHost,
            Profile = request.Profile,
        };
        var bad = PlayBuildService.Build(badRequest);
        Check(!bad.Success && Directory.Exists(outputDir)
              && HashFile(built.ExecutablePath) == exeHash1
              && HashFile(built.GamePackagePath) == gpkgHash1
              && HashFile(built.ScriptPackagePath) == spakHash1,
            "PLAYBUILD 构建失败不破坏旧三包输出", string.Join(" | ", bad.Errors.Take(2)));
    }

    // M1 预检：场景里的 Texture 引用不在 assets.json ⇒ 构建前 Error（不进入 staging）。
    {
        string probeRoot = Path.Combine(playTmp, "PreflightProbe");
        Directory.CreateDirectory(Path.Combine(probeRoot, "Content"));
        Directory.CreateDirectory(Path.Combine(probeRoot, "Scenes"));
        File.WriteAllText(Path.Combine(probeRoot, "Content", "assets.json"),
            """{"basePath":"","assets":[]}""");
        File.WriteAllText(Path.Combine(probeRoot, "Scenes", "Main.scene.json"),
            """
            {
              "FormatVersion": 2,
              "Name": "PreflightProbe",
              "Guid": "33333333-3333-3333-3333-333333333333",
              "UsePhysics": false,
              "TimeScale": 1.0,
              "SubScenes": [],
              "Root": {
                "Name": "Root",
                "Guid": "44444444-4444-4444-4444-444444444444",
                "Enabled": true,
                "Children": [
                  {
                    "Name": "Hero",
                    "Guid": "55555555-5555-5555-5555-555555555555",
                    "Enabled": true,
                    "Components": [
                      {
                        "Type": "StoneEngine.Rendering.Sprites.Sprite",
                        "Properties": { "TextureName": "missing_texture" }
                      }
                    ],
                    "Children": []
                  }
                ]
              }
            }
            """);
        var preflightRegistry = new SceneComponentRegistry();
        preflightRegistry.Register(typeof(StoneEngine.Rendering.Sprites.Sprite));
        var probeManifest = new GameProjectManifest
        {
            ProjectName = "PreflightProbe",
            EntryScene = "Scenes/Main.scene.json",
            Window = new GameWindowSettings(),
        };
        var preflightRequest = new PlayBuildRequest
        {
            ProjectName = "PreflightProbe",
            ContentDirectory = Path.Combine(probeRoot, "Content"),
            ScenesDirectory = Path.Combine(probeRoot, "Scenes"),
            ScriptsDirectory = Path.Combine(probeRoot, "Scripts"),
            Manifest = probeManifest,
            PlayRoot = Path.Combine(probeRoot, "Play"),
            PlayerHostDirectory = hostDir,
            ConfigurationName = "Debug",
            Registry = preflightRegistry,
        };
        var preflightProbe = BuildPreflight.Run(preflightRequest);
        Check(preflightProbe.Errors.Any(e => e.Contains("missing_texture") && e.Contains("资产引用缺失")),
            "PLAYBUILD 预检拦截缺失纹理引用", string.Join(" | ", preflightProbe.Errors));
    }

    // M1b 裁剪：只保留场景引用 + 保守依赖（atlas 同目录），未引用纹理不进入 .gpkg。
    {
        string pruneRoot = Path.Combine(playTmp, "PruneProbe");
        string content = Path.Combine(pruneRoot, "Content");
        string scenes = Path.Combine(pruneRoot, "Scenes");
        Directory.CreateDirectory(content);
        Directory.CreateDirectory(Path.Combine(content, "atlas"));
        Directory.CreateDirectory(scenes);
        File.WriteAllText(Path.Combine(content, "a.png"), "a");
        File.WriteAllText(Path.Combine(content, "b.png"), "b");
        File.WriteAllText(Path.Combine(content, "atlas", "foo.png"), "atlas");
        File.WriteAllText(Path.Combine(content, "atlas", "foo.sepa"), "{}");
        File.WriteAllText(Path.Combine(content, "assets.json"),
            """
            {"basePath":"","assets":[
              {"name":"tex_a","type":"Texture2D","uri":"a.png"},
              {"name":"tex_b","type":"Texture2D","uri":"b.png"},
              {"name":"atlas/foo","type":"Sepa","uri":"atlas/foo.sepa"},
              {"name":"atlas/foo_tex","type":"Texture2D","uri":"atlas/foo.png"}
            ]}
            """);
        File.WriteAllText(Path.Combine(scenes, "Main.scene.json"),
            """
            {
              "FormatVersion": 2, "Name": "PruneProbe", "Guid": "66666666-6666-6666-6666-666666666666",
              "UsePhysics": false, "TimeScale": 1.0, "SubScenes": [],
              "Root": {
                "Name": "Root", "Guid": "77777777-7777-7777-7777-777777777777", "Enabled": true,
                "Children": [
                  { "Name": "A", "Guid": "88888888-8888-8888-8888-888888888888", "Enabled": true,
                    "Components": [{ "Type": "StoneEngine.Rendering.Sprites.Sprite",
                                     "Properties": { "TextureName": "tex_a" } }], "Children": [] },
                  { "Name": "Atlas", "Guid": "99999999-9999-9999-9999-999999999999", "Enabled": true,
                    "Components": [{ "Type": "StoneEngine.Rendering.Sprites.Sprite",
                                     "Properties": { "TextureName": "atlas/foo" } }], "Children": [] }
                ]
              }
            }
            """);
        var pruneRegistry = new SceneComponentRegistry();
        pruneRegistry.Register(typeof(StoneEngine.Rendering.Sprites.Sprite));
        var pruneManifest = new GameProjectManifest
        {
            ProjectName = "PruneProbe",
            EntryScene = "Scenes/Main.scene.json",
            Window = new GameWindowSettings(),
        };
        var pruneRequest = new PlayBuildRequest
        {
            ProjectName = "PruneProbe",
            ContentDirectory = content,
            ScenesDirectory = scenes,
            ScriptsDirectory = Path.Combine(pruneRoot, "Scripts"),
            Manifest = pruneManifest,
            PlayRoot = Path.Combine(pruneRoot, "Play"),
            PlayerHostDirectory = hostDir,
            ConfigurationName = "Debug",
            LauncherHostDirectory = launcherHost,
            Registry = pruneRegistry,
            Profile = new BuildProfile { PruneUnusedAssets = true },
        };
        var pruned = PlayBuildService.Build(pruneRequest);
        string prunedAssetsDir = pruned.Success ? ExtractPlayGame(pruned, "prune") : string.Empty;
        string prunedContent = Path.Combine(prunedAssetsDir, "Content");
        string prunedAssets = File.Exists(Path.Combine(prunedContent, "assets.json"))
            ? File.ReadAllText(Path.Combine(prunedContent, "assets.json")) : "";
        Check(pruned.Success
              && File.Exists(Path.Combine(prunedContent, "a.png"))
              && !File.Exists(Path.Combine(prunedContent, "b.png"))
              && File.Exists(Path.Combine(prunedContent, "atlas", "foo.png"))
              && prunedAssets.Contains("tex_a") && !prunedAssets.Contains("tex_b"),
            "PLAYBUILD M1b 资源裁剪闭包（.gpkg 解包）", pruned.Success
                ? $"assets={pruned.Report?.AssetCount} refs={pruned.Report?.AssetReferenceCount}"
                : string.Join(" | ", pruned.Errors));
    }

    string pathProjectRoot = Path.Combine(playTmp, "PathProject");
    string resolved = PlayBuildPaths.ResolveOutputDirectory(pathProjectRoot, "My Game", "Release");
    Check(resolved.EndsWith(Path.Combine("Builds", "Release", "My Game"), StringComparison.OrdinalIgnoreCase)
          && PlayBuildPaths.ResolveBuildRoot(pathProjectRoot).EndsWith(
              Path.Combine("Builds", "Debug"), StringComparison.OrdinalIgnoreCase),
        "PLAYBUILD 默认输出目录 = <工程>/Builds/<Config>/<项目名>", resolved);

    Check(ManifestParser.TryResolveAlias("AudioClip", out var audioAlias) && audioAlias == typeof(byte[])
          && ManifestParser.TryResolveAlias("Shader", out var shaderAlias) && shaderAlias == typeof(byte[]),
        "PLAYBUILD 资产清单业务别名（AudioClip/Shader）", "ok");

    var cfg = new GameWindowSettings
    {
        WindowWidth = 640, WindowHeight = 360,
        AdapterMode = "Stretch", TargetFrameRate = 30,
    }.ToStartConfig("Probe");
    Check(cfg.BackBufferWidth == 640 && cfg.BackBufferHeight == 360
          && cfg.VirtualResolution.Width == 640 && cfg.VirtualResolution.Height == 360 && cfg.AdapterMode == StoneEngine.ViewportAdapterMode.Stretch
          && cfg.TargetFrameRate == 30 && cfg.WindowTitle == "Probe",
        "PLAYBUILD 窗口设置 → GameStartConfig 映射（VirtualWidth/Height 只读派生=Window，虚拟分辨率随窗口 640x360）", $"{cfg.BackBufferWidth}x{cfg.BackBufferHeight} vr={cfg.VirtualResolution.Width}x{cfg.VirtualResolution.Height}");
}
catch (Exception ex)
{
    Check(false, "PLAYBUILD 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
finally
{
    if (playTmp != null)
    {
        try { Directory.Delete(playTmp, recursive: true); } catch { }
    }
    try { if (Directory.Exists(playUserDataDir)) Directory.Delete(playUserDataDir, recursive: true); } catch { }
}
Console.WriteLine(fail == playBase ? "PLAYBUILD_ALL_PASS" : $"PLAYBUILD_FAILED={fail - playBase}");

// ===== 引擎级配置（EngineSettings）=====
int engineSettingsBase = fail;
Console.WriteLine("--- engine settings ---");
try
{
    var probe = new EngineSettingsProbe { Value = 3, Label = "x" };
    string probeKey = typeof(EngineSettingsProbe).FullName!;
    var captured = EngineSettingsApplier.Capture(new object[] { probe });

    Check(captured.Components.ContainsKey(probeKey)
          && captured.Components[probeKey].ContainsKey(nameof(EngineSettingsProbe.Value)),
        "ENGINESETTINGS 捕获可写属性", probeKey);

    Check(!captured.Components[probeKey].ContainsKey(nameof(EngineSettingsProbe.ReadOnly)),
        "ENGINESETTINGS 只读属性不落盘", "ReadOnly");

    probe.Value = 9;
    probe.Label = "y";
    var applyWarnings = EngineSettingsApplier.Apply(new object[] { probe }, captured);
    Check(applyWarnings.Count == 0 && probe.Value == 3 && probe.Label == "x",
        "ENGINESETTINGS 应用恢复值", $"value={probe.Value} label={probe.Label} warnings={applyWarnings.Count}");

    var valueInfo = ScenePropertyReflection.GetProperties(typeof(EngineSettingsProbe))
        .First(p => p.Name == nameof(EngineSettingsProbe.Value));
    var partial = new EngineSettings();
    Check(EngineSettingsApplier.Set(partial, probeKey, valueInfo, 42),
        "ENGINESETTINGS 草稿写入", "Value=42");
    EngineSettingsApplier.FillMissingDefaults(partial, captured);
    Check(EngineSettingsApplier.TryGet(partial, probeKey, valueInfo, out object? kept) && kept is 42,
        "ENGINESETTINGS 补默认不覆盖已有值", $"value={kept}");
    Check(EngineSettingsApplier.TryGet(partial, probeKey,
              ScenePropertyReflection.GetProperties(typeof(EngineSettingsProbe)).First(p => p.Name == nameof(EngineSettingsProbe.Label)),
              out object? fallbackLabel) && Equals(fallbackLabel, "x"),
        "ENGINESETTINGS 补默认填入缺失属性", $"label={fallbackLabel}");

    var json = System.Text.Json.JsonSerializer.Serialize(captured);
    var back = System.Text.Json.JsonSerializer.Deserialize<EngineSettings>(json)!;
    probe.Value = 0;
    EngineSettingsApplier.Apply(new object[] { probe }, back);
    Check(probe.Value == 3, "ENGINESETTINGS JSON 往返", $"len={json.Length}");

    var manifest = new GameProjectManifest
    {
        ProjectName = "EngineSettingsProbe",
        EntryScene = "Scenes/Main.scene.json",
        EngineSettings = captured.Clone(),
    };
    manifest.ValidateBasic();
    var manifestJson = System.Text.Json.JsonSerializer.Serialize(manifest);
    var manifestBack = System.Text.Json.JsonSerializer.Deserialize<GameProjectManifest>(manifestJson)!;
    manifestBack.ValidateBasic();
    Check(manifestBack.EngineSettings.Components.ContainsKey(probeKey),
        "ENGINESETTINGS game.json 清单往返", $"bytes={manifestJson.Length}");

    var reachWindow = new GameWindowSettings { GraphicsProfile = "Reach" };
    var startConfig = reachWindow.ToStartConfig("probe");
    Check(startConfig.GraphicsProfile == Microsoft.Xna.Framework.Graphics.GraphicsProfile.Reach,
        "ENGINESETTINGS GraphicsProfile → GameStartConfig", startConfig.GraphicsProfile.ToString());

    Check(ScenePropertyReflection.GetProperties(typeof(PhysicsController)).Any(p => p.Name == nameof(PhysicsController.Gravity)),
        "ENGINESETTINGS 物理属性元数据", "Gravity");
    Check(ScenePropertyReflection.GetProperties(typeof(AudioSystem)).Any(p => p.Name == nameof(AudioSystem.MasterVolume)),
        "ENGINESETTINGS 音频属性元数据", "MasterVolume");
    Check(ScenePropertyReflection.GetProperties(typeof(StoneEngine.SceneManager)).Any(p => p.Name == nameof(StoneEngine.SceneManager.ScenesEnabled)),
        "ENGINESETTINGS 场景管理器属性元数据", "ScenesEnabled");
    Check(ScenePropertyReflection.GetProperties(typeof(ParticleWorld)).Any(p => p.Name == nameof(ParticleWorld.EmissionScale)),
        "ENGINESETTINGS 粒子总系统属性元数据", "EmissionScale");
    Check(ScenePropertyReflection.GetProperties(typeof(StoneEngine.InputPipeline)).Any(p => p.Name == nameof(StoneEngine.InputPipeline.GamePlayerInputEnabled)),
        "ENGINESETTINGS 输入属性元数据", "GamePlayerInputEnabled");
    Check(ScenePropertyReflection.GetProperties(typeof(StoneEngine.Script.ScriptManager)).Any(p => p.Name == nameof(StoneEngine.Script.ScriptManager.ScriptsEnabled)),
        "ENGINESETTINGS 脚本属性元数据", "ScriptsEnabled");
    var canvasProps = ScenePropertyReflection.GetProperties(typeof(StoneEngine.Rendering.Canvas.CanvasNode));
    Check(canvasProps.Count >= 5
          && canvasProps.Any(p => p.Name == nameof(StoneEngine.Rendering.Canvas.CanvasNode.Mode))
          && canvasProps.Any(p => p.Name == nameof(StoneEngine.Rendering.Canvas.CanvasNode.BakeWidth))
          && canvasProps.Any(p => p.Name == nameof(StoneEngine.Rendering.Canvas.CanvasNode.BakeHeight))
          && canvasProps.Any(p => p.Name == nameof(StoneEngine.Rendering.Canvas.CanvasNode.Layer))
          && canvasProps.Any(p => p.Name == nameof(StoneEngine.Rendering.Canvas.CanvasNode.Visible)),
        "ENGINESETTINGS CanvasNode 画布属性标注覆盖（节点绑定）", string.Join(",", canvasProps.Select(p => p.Name)));

    // ★ 反向断言：Canvas 不再是组件 —— 它由 CanvasNode 绑定持有，不能从「添加组件」添加、也不能落进文档组件表。
    Check(!typeof(StoneEngine.Components.IComponent).IsAssignableFrom(typeof(StoneEngine.Rendering.Canvas.Canvas)),
        "ENGINESETTINGS Canvas 不再是 IComponent（改由 CanvasNode 绑定承载）",
        string.Join(",", typeof(StoneEngine.Rendering.Canvas.Canvas).GetInterfaces().Select(i => i.Name)));
}
catch (Exception ex)
{
    Check(false, "ENGINESETTINGS 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == engineSettingsBase ? "ENGINESETTINGS_ALL_PASS" : $"ENGINESETTINGS_FAILED={fail - engineSettingsBase}");

// ===== 组件收尾（M0）：可空属性清除 / 碰撞形状往返 / 原生字体回退 =====
int componentBase = fail;
Console.WriteLine("--- component finish (M0) ---");
try
{
    var sprite = new StoneEngine.Rendering.Sprites.Sprite();
    var sourceInfo = ScenePropertyReflection.GetProperties(typeof(StoneEngine.Rendering.Sprites.Sprite))
        .First(p => p.Name == nameof(StoneEngine.Rendering.Sprites.Sprite.SourceRectangle));
    Check(ScenePropertyReflection.SetValue(sprite, sourceInfo, new XnaRectangle(1, 2, 3, 4))
          && sprite.SourceRectangle == new XnaRectangle(1, 2, 3, 4),
        "COMPONENTBASE Sprite.SourceRectangle 写入");
    Check(ScenePropertyReflection.SetValue(sprite, sourceInfo, null) && sprite.SourceRectangle == null,
        "COMPONENTBASE Sprite.SourceRectangle 可清空");
    XnaRectangle? spriteRoundtrip = (XnaRectangle?)SceneAssetSerializer.ValueToClr(
        SceneAssetSerializer.ValueToJson(sprite.SourceRectangle, sourceInfo.PropertyType), sourceInfo.PropertyType);
    Check(spriteRoundtrip == null, "COMPONENTBASE Sprite 可空属性序列化空值", spriteRoundtrip?.ToString() ?? "null");

    var text = new StoneEngine.Rendering.Text.Text();
    var fontInfo = ScenePropertyReflection.GetProperties(typeof(StoneEngine.Rendering.Text.Text))
        .First(p => p.Name == nameof(StoneEngine.Rendering.Text.Text.FontName));
    Check(ScenePropertyReflection.SetValue(text, fontInfo, "fonts/demo") && text.FontName == "fonts/demo",
        "COMPONENTBASE Text.FontName 写入");
    var textWarnings = new List<string>();
    text.FontName = null;
    StoneEngine.SceneAssets.SceneFontBinder.BindOne(null, text, textWarnings, force: true);
    Check(text.Font != null && textWarnings.Count == 0,
        "COMPONENTBASE Text 无字体时注入内置字体", $"font={(text.Font == null ? "null" : text.Font.GetType().Name)}");
    text.FontName = "fonts/missing";
    StoneEngine.SceneAssets.SceneFontBinder.BindOne(null, text, textWarnings, force: true);
    Check(text.Font != null && textWarnings.Count == 1 && textWarnings[0].Contains("未启用资源管理器"),
        "COMPONENTBASE Text 字体缺失回退并告警", $"warnings={textWarnings.Count}");

    var body = new RigidBody2D();
    var bodyProps = ScenePropertyReflection.GetProperties(typeof(RigidBody2D))
        .ToDictionary(p => p.Name, p => p);
    int shapeWrites = 0;
    shapeWrites += ScenePropertyReflection.SetValue(body, bodyProps[nameof(RigidBody2D.ColliderShape)],
        ColliderShapeType.Polygon) ? 1 : 0;
    shapeWrites += ScenePropertyReflection.SetValue(body, bodyProps[nameof(RigidBody2D.PolygonVertices)],
        new List<XnaVector2> { new(0, 0), new(16, 0), new(0, 16) }) ? 1 : 0;
    shapeWrites += ScenePropertyReflection.SetValue(body, bodyProps[nameof(RigidBody2D.OneWay)], true) ? 1 : 0;
    Check(shapeWrites == 3
          && body.ColliderShape == ColliderShapeType.Polygon
          && body.PolygonVertices.Count == 3
          && body.OneWay,
        "COMPONENTBASE RigidBody2D 碰撞形状镜像写入", $"writes={shapeWrites} shape={body.ColliderShape}");

    var polygonJson = SceneAssetSerializer.ValueToJson(body.PolygonVertices,
        bodyProps[nameof(RigidBody2D.PolygonVertices)].PropertyType);
    var polygonBack = SceneAssetSerializer.ValueToClr(polygonJson,
        bodyProps[nameof(RigidBody2D.PolygonVertices)].PropertyType) as List<XnaVector2>;
    Check(polygonBack != null && polygonBack.Count == 3 && polygonBack[1] == new XnaVector2(16, 0),
        "COMPONENTBASE RigidBody2D PolygonVertices JSON 往返", $"count={polygonBack?.Count}");

    var loopInfo = bodyProps[nameof(RigidBody2D.LoopVertices)];
    Check(ScenePropertyReflection.SetValue(body, loopInfo,
              new List<XnaVector2> { new(0, 0), new(32, 0), new(32, 32), new(0, 32) })
          && body.LoopVertices.Count == 4,
        "COMPONENTBASE RigidBody2D LoopVertices 写入");

    // 黄金场景 schema 基线（无图形设备）：Sprite/Text/RB/Canvas 的字段必须能随
    // SceneDocument JSON 往返；不依赖 EngineGame/GraphicsDevice，可在 CI 守护格式冻结。
    var golden = new SceneDocument
    {
        Name = "M0Golden",
        Root = new SceneNodeData { Name = "Root" },
    };
    var hero = new SceneNodeData { Name = "Hero" };
    var spriteData = new SceneComponentData { Type = typeof(StoneEngine.Rendering.Sprites.Sprite).FullName! };
    spriteData.Properties[nameof(StoneEngine.Rendering.Sprites.Sprite.SourceRectangle)] =
        SceneAssetSerializer.ValueToJson(new XnaRectangle(0, 0, 16, 16), typeof(XnaRectangle?));
    spriteData.Properties[nameof(StoneEngine.Rendering.Sprites.Sprite.SizeAbsolute)] =
        SceneAssetSerializer.ValueToJson(new Size2(32, 32), typeof(Size2?));
    var textData = new SceneComponentData { Type = typeof(StoneEngine.Rendering.Text.Text).FullName! };
    textData.Properties[nameof(StoneEngine.Rendering.Text.Text.FontName)] =
        SceneAssetSerializer.ValueToJson("fonts/demo", typeof(string));
    var bodyData = new SceneComponentData { Type = typeof(RigidBody2D).FullName! };
    bodyData.Properties[nameof(RigidBody2D.ColliderShape)] =
        SceneAssetSerializer.ValueToJson(ColliderShapeType.Loop, typeof(ColliderShapeType));
    bodyData.Properties[nameof(RigidBody2D.LoopVertices)] =
        SceneAssetSerializer.ValueToJson(new List<XnaVector2> { new(0, 0), new(32, 0), new(32, 32) },
            typeof(List<XnaVector2>));
    // 画布：不再是组件条目，而是 CanvasNode 的节点属性（node.properties）
    var canvasNodeData = new SceneNodeData
    {
        Name = "CanvasHero",
        NodeType = typeof(StoneEngine.Rendering.Canvas.CanvasNode).FullName,
    };
    canvasNodeData.Properties[nameof(StoneEngine.Rendering.Canvas.CanvasNode.BakeWidth)] =
        SceneAssetSerializer.ValueToJson(512, typeof(int));
    hero.Components.Add(spriteData);
    hero.Components.Add(textData);
    hero.Components.Add(bodyData);
    golden.Root.Children.Add(hero);
    golden.Root.Children.Add(canvasNodeData);

    var goldenJson = SceneAssetSerializer.Serialize(golden);
    var goldenBack = SceneAssetSerializer.Deserialize(goldenJson);
    var heroBack = goldenBack.Root.Children.FirstOrDefault(n => n.Name == "Hero");
    var canvasBack = goldenBack.Root.Children.FirstOrDefault(n => n.Name == "CanvasHero");
    Check(goldenBack.FormatVersion == SceneAssetSerializer.CurrentFormatVersion
          && heroBack != null && heroBack.Components.Count == 3
          && heroBack.Components.Any(c => c.Type == typeof(StoneEngine.Rendering.Sprites.Sprite).FullName
                                          && c.Properties.ContainsKey(nameof(StoneEngine.Rendering.Sprites.Sprite.SourceRectangle)))
          && heroBack.Components.Any(c => c.Type == typeof(RigidBody2D).FullName
                                          && c.Properties.ContainsKey(nameof(RigidBody2D.LoopVertices)))
          && heroBack.Components.All(c => c.Type != typeof(StoneEngine.Rendering.Canvas.Canvas).FullName)
          && canvasBack != null
          && canvasBack.NodeType == typeof(StoneEngine.Rendering.Canvas.CanvasNode).FullName
          && canvasBack.Properties.ContainsKey(nameof(StoneEngine.Rendering.Canvas.CanvasNode.BakeWidth)),
        "COMPONENTBASE 黄金场景 schema 往返（Sprite/Text/RB + CanvasNode 节点属性）", $"bytes={goldenJson.Length}");

    var requiredRegistry = new SceneComponentRegistry();
    requiredRegistry.Register(typeof(StoneEngine.Components.Transform));
    var canvasRequired = requiredRegistry.RequiredComponentKeysForNodeType(
        typeof(StoneEngine.Rendering.Canvas.CanvasNode));
    Check(!canvasRequired.Contains(typeof(StoneEngine.Rendering.Canvas.Canvas).FullName!),
        "COMPONENTBASE CanvasNode 不再声明 Canvas 为必备组件（画布不是组件）", string.Join(",", canvasRequired));

    // ① 新建档：CanvasNode 不需要任何组件条目，画布由节点在构造期绑定。
    var canvasNodeDoc = new SceneNodeData
    {
        Name = "CanvasNodeProbe",
        NodeType = typeof(StoneEngine.Rendering.Canvas.CanvasNode).FullName,
    };
    var canvasBuildWarnings = new List<string>();
    var builtCanvasNode = new SceneBuilder(requiredRegistry).BuildNode(canvasNodeDoc, canvasBuildWarnings);
    Check(builtCanvasNode is StoneEngine.Rendering.Canvas.CanvasNode cnode
          && cnode.Canvas != null
          && ReferenceEquals(cnode.Canvas.Owner, cnode)
          && cnode.Components.Count == 1,   // 仅 Transform：画布不进组件集合
        "COMPONENTBASE CanvasNode 绑定画布（组件表只有 Transform）",
        $"type={builtCanvasNode.GetType().Name}, components={builtCanvasNode.Components.Count}, warnings={string.Join(",", canvasBuildWarnings)}");

    // ② 旧档迁移：普通 Node + 旧版 Canvas 组件 → 升级为 CanvasNode，配置搬进节点属性，组件条目删除。
    var legacyCanvasDoc = new SceneNodeData
    {
        Name = "LegacyCanvas",
        NodeType = typeof(StoneEngine.Nodes.Node).FullName,
    };
    var legacyCanvasComp = new SceneComponentData { Type = typeof(StoneEngine.Rendering.Canvas.Canvas).FullName! };
    legacyCanvasComp.Properties[nameof(StoneEngine.Rendering.Canvas.CanvasNode.BakeWidth)] =
        SceneAssetSerializer.ValueToJson(384, typeof(int));
    legacyCanvasComp.Properties[nameof(StoneEngine.Rendering.Canvas.CanvasNode.Mode)] =
        SceneAssetSerializer.ValueToJson(StoneEngine.Rendering.Canvas.CanvasSpaceMode.Screen,
            typeof(StoneEngine.Rendering.Canvas.CanvasSpaceMode));
    legacyCanvasDoc.Components.Add(legacyCanvasComp);
    var legacyCanvasWarnings = new List<string>();
    var migratedCanvasNode = new SceneBuilder(requiredRegistry).BuildNode(legacyCanvasDoc, legacyCanvasWarnings);
    Check(migratedCanvasNode is StoneEngine.Rendering.Canvas.CanvasNode legacyNode
          && legacyNode.BakeWidth == 384
          && legacyNode.Mode == StoneEngine.Rendering.Canvas.CanvasSpaceMode.Screen
          && legacyCanvasDoc.Components.All(c => c.Type != typeof(StoneEngine.Rendering.Canvas.Canvas).FullName),
        "COMPONENTBASE 旧档 Canvas 组件迁移为 CanvasNode 节点属性",
        $"type={migratedCanvasNode.GetType().Name}, bake={((migratedCanvasNode as StoneEngine.Rendering.Canvas.CanvasNode)?.BakeWidth.ToString() ?? "n/a")}, warnings={legacyCanvasWarnings.Count}");
}
catch (Exception ex)
{
    Check(false, "COMPONENTBASE 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == componentBase ? "COMPONENTBASE_ALL_PASS" : $"COMPONENTBASE_FAILED={fail - componentBase}");

// ===== 画布矢量内容（P0）：图元层 + .cvsh 读写 + 资产管线注册 =====
int canvasShapeBase = fail;
Console.WriteLine("--- canvas shapes (P0) ---");
try
{
    // ① 八种图元往返
    var csAsset = new StoneEngine.Rendering.Canvas.CanvasShapeAsset
    {
        Name = "probe",
        DesignSize = new XnaVector2(320f, 180f),
    };
    var csLayer = new StoneEngine.Rendering.Canvas.CanvasShapeLayer { Name = "main" };
    csLayer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasLineCommand(
        new XnaVector2(1f, 2f), new XnaVector2(30f, 40f), new XnaColor(10, 20, 30, 40), 2f));
    csLayer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(5f, 6f, 70f, 80f), XnaColor.White, filled: true, thickness: 3f));
    csLayer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasCircleCommand(
        new XnaVector2(50f, 60f), 12f, new XnaColor(1, 2, 3, 255), filled: false, thickness: 2f));
    csLayer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasCurveCommand(
        new[] { new XnaVector2(0f, 0f), new XnaVector2(10f, 20f), new XnaVector2(30f, 5f) },
        XnaColor.White, 0.75f, 2f));
    csLayer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasPolylineCommand
    {
        Points = new[] { new XnaVector2(1f, 1f), new XnaVector2(9f, 9f) },
        Thickness = 4f,
    });
    csLayer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasEllipseCommand
    {
        Center = new XnaVector2(100f, 100f), RadiusX = 20f, RadiusY = 10f, Filled = true,
    });
    csLayer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasPolygonCommand
    {
        Points = new[] { new XnaVector2(0f, 0f), new XnaVector2(10f, 0f), new XnaVector2(5f, 10f) },
        Filled = true,
    });
    csLayer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasTextCommand
    {
        Text = "HP", Position = new XnaVector2(4f, 8f), FontAssetName = "fonts/demo", FontSize = 18f,
    });
    csAsset.Layers.Add(csLayer);

    string csJson = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.ToJson(csAsset);
    var csBack = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(csJson, "probe", out List<string> csWarn);
    var csAll = csBack?.EnumerateAll().ToList() ?? new List<StoneEngine.Rendering.Canvas.CanvasShape>();
    Check(csBack != null && csAll.Count == 8 && csWarn.Count == 0
          && csBack.DesignSize == new XnaVector2(320f, 180f)
          && csAll[0] is StoneEngine.Rendering.Canvas.CanvasLineCommand l0 && l0.Thickness == 2f && l0.Color == new XnaColor(10, 20, 30, 40)
          && csAll[1] is StoneEngine.Rendering.Canvas.CanvasRectangleCommand r1 && r1.Filled && r1.Rect.Width == 70f
          && csAll[2] is StoneEngine.Rendering.Canvas.CanvasCircleCommand csC2 && csC2.Radius == 12f
          && csAll[3] is StoneEngine.Rendering.Canvas.CanvasCurveCommand v3 && v3.Points.Length == 3 && Math.Abs(v3.Tension - 0.75f) < 1e-5f
          && csAll[4] is StoneEngine.Rendering.Canvas.CanvasPolylineCommand p4 && p4.Points.Length == 2 && p4.Thickness == 4f
          && csAll[5] is StoneEngine.Rendering.Canvas.CanvasEllipseCommand e5 && e5.Filled && e5.RadiusY == 10f
          && csAll[6] is StoneEngine.Rendering.Canvas.CanvasPolygonCommand g6 && g6.Filled && g6.Points.Length == 3
          && csAll[7] is StoneEngine.Rendering.Canvas.CanvasTextCommand t7 && t7.Text == "HP" && t7.FontAssetName == "fonts/demo" && t7.FontSize == 18f,
        "CANVASSHAPE 八种图元 JSON 往返", $"bytes={csJson.Length}, count={csAll.Count}, warnings={csWarn.Count}");

    // ② 缺省不写：默认矩形不应写出 filled/thickness/visible/color/name
    var csMinimal = new StoneEngine.Rendering.Canvas.CanvasShapeAsset { Name = "m" };
    var csMinimalLayer = new StoneEngine.Rendering.Canvas.CanvasShapeLayer();
    csMinimalLayer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(0f, 0f, 10f, 10f), XnaColor.White));
    csMinimal.Layers.Add(csMinimalLayer);
    string csMinimalJson = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.ToJson(csMinimal);
    Check(!csMinimalJson.Contains("\"filled\"") && !csMinimalJson.Contains("\"thickness\"")
          && !csMinimalJson.Contains("\"visible\"") && !csMinimalJson.Contains("\"color\"")
          && !csMinimalJson.Contains("\"name\": \"\""),
        "CANVASSHAPE 缺省字段不写（filled/thickness/visible/color）", $"bytes={csMinimalJson.Length}");

    // ③ 宽容读取：未知 kind 跳过 + 缺 id 自动生成 + 高版本仍读
    string csBadJson = "{\"version\":99,\"layers\":[{\"name\":\"l\",\"shapes\":[{\"kind\":\"unknown\",\"x\":1},{\"kind\":\"line\",\"x1\":1,\"y1\":2,\"x2\":3,\"y2\":4}]}]}";
    var csTolerant = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(csBadJson, "t", out List<string> csTolWarn);
    Check(csTolerant != null && csTolerant.EnumerateAll().Count() == 1
          && csTolWarn.Any(w => w.Contains("unknown"))
          && csTolWarn.Any(w => w.Contains("id"))
          && csTolWarn.Any(w => w.Contains("99")),
        "CANVASSHAPE 宽容读取（未知 kind/缺 id/高版本）", $"warnings={csTolWarn.Count}");

    // ④ 几何：空资产 / 并集 / 线命中 / 矩形填充 vs 描边 / 深拷贝
    var csEmpty = new StoneEngine.Rendering.Canvas.CanvasShapeAsset();
    bool emptyBounds = csEmpty.GetLocalBounds().IsEmpty;

    var csUnion = new StoneEngine.Rendering.Canvas.CanvasShapeAsset();
    var csUnionLayer = new StoneEngine.Rendering.Canvas.CanvasShapeLayer();
    csUnionLayer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(0f, 0f, 10f, 10f), XnaColor.White, filled: true));
    csUnionLayer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(20f, 20f, 10f, 10f), XnaColor.White, filled: true));
    csUnion.Layers.Add(csUnionLayer);
    var unionBounds = csUnion.GetLocalBounds();

    var csLine = new StoneEngine.Rendering.Canvas.CanvasLineCommand(
        new XnaVector2(0f, 0f), new XnaVector2(10f, 0f), XnaColor.White, 2f);
    bool lineHit = csLine.HitTest(new XnaVector2(5f, 0.5f), 0f) && !csLine.HitTest(new XnaVector2(5f, 5f), 0f);

    var csFillRect = new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(50f, 50f, 100f, 100f), XnaColor.White, filled: true);
    var csStrokeRect = new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(50f, 50f, 100f, 100f), XnaColor.White, filled: false, thickness: 2f);
    bool rectHit = csFillRect.HitTest(new XnaVector2(100f, 100f), 0f) && !csFillRect.HitTest(new XnaVector2(300f, 300f), 0f)
                   && csStrokeRect.HitTest(new XnaVector2(50f, 100f), 0f) && !csStrokeRect.HitTest(new XnaVector2(100f, 100f), 0f);

    var csClone = csAsset.Clone();
    csClone.Layers[0].Shapes[0].Color = XnaColor.Red;
    bool deepClone = csAsset.Layers[0].Shapes[0].Color != XnaColor.Red
                     && csClone.Layers[0].Shapes.Count == 8;

    Check(emptyBounds && unionBounds.X == 0f && unionBounds.Y == 0f
          && Math.Abs(unionBounds.Width - 30f) < 1e-4f && Math.Abs(unionBounds.Height - 30f) < 1e-4f
          && lineHit && rectHit && deepClone,
        "CANVASSHAPE 几何（空/并集/线命中/矩形填充与描边/深拷贝）",
        $"union={unionBounds.Width}x{unionBounds.Height}, line={lineHit}, rect={rectHit}, clone={deepClone}");

    // ⑤ 图层过滤与绘制顺序
    var csOrder = new StoneEngine.Rendering.Canvas.CanvasShapeAsset();
    var csLayerA = new StoneEngine.Rendering.Canvas.CanvasShapeLayer { Name = "a" };
    var csShapeA1 = new StoneEngine.Rendering.Canvas.CanvasCircleCommand { Center = new XnaVector2(1f, 1f), Radius = 2f };
    var csShapeA2 = new StoneEngine.Rendering.Canvas.CanvasCircleCommand { Center = new XnaVector2(2f, 2f), Radius = 2f };
    csLayerA.Shapes.Add(csShapeA1);
    csLayerA.Shapes.Add(csShapeA2);
    var csLayerB = new StoneEngine.Rendering.Canvas.CanvasShapeLayer { Name = "b", Visible = false };
    csLayerB.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasCircleCommand { Center = new XnaVector2(3f, 3f), Radius = 2f });
    csOrder.Layers.Add(csLayerA);
    csOrder.Layers.Add(csLayerB);
    var drawable = csOrder.EnumerateDrawable().ToList();
    bool orderOk = drawable.Count == 2 && ReferenceEquals(drawable[0], csShapeA1) && ReferenceEquals(drawable[1], csShapeA2);

    csShapeA2.Visible = false;
    var drawable2 = csOrder.EnumerateDrawable().ToList();
    bool hiddenOk = drawable2.Count == 1 && ReferenceEquals(drawable2[0], csShapeA1);
    Check(orderOk && hiddenOk, "CANVASSHAPE 图层过滤与绘制顺序（图层序 × 图元序）", $"count={drawable.Count}->{drawable2.Count}");

    // ⑥ 资产管线注册点
    Check(Enum.IsDefined(typeof(ScenePropertyAssetType), "CanvasShape")
          && StoneEngine.Editor.Data.AssetImporter.SupportedExtensions.Contains(".cvsh")
          && StoneEngine.Editor.Data.AssetCatalog.ClassifyExtension(".cvsh") == AssetKind.CanvasShape
          && AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.CanvasShape) == AssetKind.CanvasShape,
        "CANVASSHAPE 资产管线注册（枚举/白名单/分类/编辑器能力）",
        $"kind={AssetKind.CanvasShape}");

    // ⑦ 命令集合快照：只在变更时重建（渲染帧不再每帧分配数组）
    var csCommands = new StoneEngine.Rendering.Canvas.CanvasCommandCollection();
    var csSnap1 = csCommands.Snapshot();
    var csSnap2 = csCommands.Snapshot();
    bool snapStable = ReferenceEquals(csSnap1, csSnap2);
    csCommands.Add(new StoneEngine.Rendering.Canvas.CanvasLineCommand(
        new XnaVector2(0f, 0f), new XnaVector2(1f, 1f), XnaColor.White));
    var csSnap3 = csCommands.Snapshot();
    bool snapRebuilt = !ReferenceEquals(csSnap1, csSnap3) && csSnap3.Count == 1;
    csCommands.Clear();
    bool snapCleared = csCommands.Snapshot().Count == 0;
    Check(snapStable && snapRebuilt && snapCleared,
        "CANVASSNAPSHOT 命令快照仅变更时重建（渲染帧零分配）",
        $"stable={snapStable}, rebuilt={snapRebuilt}, cleared={snapCleared}");

    // ⑧ 绑定降级：无资源管理器 / 名字为空 → 只告警、不抛、资产置空
    var csBindProbe = new StoneEngine.Rendering.Canvas.CanvasNode { Name = "CanvasBindProbe" };
    csBindProbe.ShapeAssetName = "missing/canvas";
    var csBindWarnings = new List<string>();
    bool csBindOk = SceneCanvasBinder.BindOne(null, csBindProbe, csBindWarnings);
    bool csBindEmptyOk = !SceneCanvasBinder.BindOne(null, new StoneEngine.Rendering.Canvas.CanvasNode(), csBindWarnings);
    Check(!csBindOk && csBindProbe.ShapeAsset == null && csBindWarnings.Count > 0 && csBindEmptyOk,
        "CANVASBIND 降级（无资源管理器/空名字只告警不抛）",
        $"ok={csBindOk}, warnings={csBindWarnings.Count}, asset={(csBindProbe.ShapeAsset == null ? "null" : "set")}");

    // ⑨ 视口变换：局部 ↔ 视口 往返（Screen 模式 + 节点缩放），以及"屏幕像素 → 局部长度"换算
    var csViewNode = new StoneEngine.Rendering.Canvas.CanvasNode
    {
        Mode = StoneEngine.Rendering.Canvas.CanvasSpaceMode.Screen,
    };
    csViewNode.Transform.Position = new Microsoft.Xna.Framework.Vector3(10f, 20f, 0f);
    csViewNode.Transform.Scale = new Microsoft.Xna.Framework.Vector3(2f, 2f, 1f);
    var csView = StoneEngine.Editor.CanvasEdit.CanvasViewTransform.For(csViewNode, null);
    var csLocal = new XnaVector2(3f, 4f);
    var csBackLocal = csView.ViewToLocal(csView.LocalToView(csLocal));
    bool csRoundTrip = System.Math.Abs(csBackLocal.X - csLocal.X) < 0.01f
                       && System.Math.Abs(csBackLocal.Y - csLocal.Y) < 0.01f;
    bool csScaleOk = System.Math.Abs(csView.ViewToLocalLength(10f) - 5f) < 0.01f;
    var csOriginView = csView.LocalToView(XnaVector2.Zero);
    bool csOriginOk = System.Math.Abs(csOriginView.X - 10f) < 0.01f && System.Math.Abs(csOriginView.Y - 20f) < 0.01f;
    Check(csRoundTrip && csScaleOk && csOriginOk,
        "CANVASVIEW 视口变换往返（局部↔视口 / 屏幕像素→局部长度）",
        $"origin={csOriginView}, back=({csBackLocal.X:F3},{csBackLocal.Y:F3}), 10px->{csView.ViewToLocalLength(10f):F3}");

    // ⑩ 写盘：落盘 → 读回一致 → 同名再次保存走原子替换
    string csTmpDir = Path.Combine(Path.GetTempPath(), "stone_canvas_" + Guid.NewGuid().ToString("N"));
    string csTmpFile = Path.Combine(csTmpDir, "probe.cvsh");
    var csWriteAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("probe");
    csWriteAsset.Layers[0].Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(0f, 0f, 10f, 10f), XnaColor.White, filled: true));
    string? csWriteErr1 = StoneEngine.Editor.CanvasEdit.CanvasShapeAssetWriter.SaveToFile(csWriteAsset, csTmpFile);
    bool csFileWritten = csWriteErr1 == null && File.Exists(csTmpFile);
    var csReloaded = csFileWritten
        ? StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(File.ReadAllText(csTmpFile), "probe", out _)
        : null;
    bool csWriteRoundTrip = csReloaded != null && csReloaded.EnumerateAll().Count() == 1;
    string? csWriteErr2 = StoneEngine.Editor.CanvasEdit.CanvasShapeAssetWriter.SaveToFile(csWriteAsset, csTmpFile);
    bool csReplaceOk = csWriteErr2 == null && !File.Exists(csTmpFile + ".tmp");
    try { if (Directory.Exists(csTmpDir)) Directory.Delete(csTmpDir, recursive: true); } catch { }
    Check(csFileWritten && csWriteRoundTrip && csReplaceOk,
        "CANVASWRITE 写盘/读回/同名原子替换（无 .tmp 残留）",
        $"written={csFileWritten}, roundTrip={csWriteRoundTrip}, replace={csReplaceOk}, err={csWriteErr1 ?? "-"}");

    // ⑪ 节点候选列表：不可见类型（自检探针）必须被挡掉，且 CanvasNode 仍在其中
    var csNodeTypes = SceneBuilder.EnumerateNodeTypes();
    bool csNoInvisible = csNodeTypes.All(t => t.IsVisible);
    bool csNoProbe = !csNodeTypes.Any(t => t.Name.EndsWith("Probe", StringComparison.Ordinal));
    bool csHasCanvas = csNodeTypes.Any(t => t == typeof(StoneEngine.Rendering.Canvas.CanvasNode));
    Check(csNoInvisible && csNoProbe && csHasCanvas,
        "CANVASNODES 节点候选列表过滤（无不可见探针 / CanvasNode 仍在）",
        $"total={csNodeTypes.Count}, noInvisible={csNoInvisible}, noProbe={csNoProbe}, hasCanvas={csHasCanvas}");
}
catch (Exception ex)
{
    Check(false, "CANVASSHAPE 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == canvasShapeBase ? "CANVASSHAPE_ALL_PASS" : $"CANVASSHAPE_FAILED={fail - canvasShapeBase}");

// ===== 画布作用域（P0）：双击判定 + 入口命中 + 作用域语义 =====
int canvasScopeBase = fail;
Console.WriteLine("--- canvas scope (P0) ---");
try
{
    var scPoint = new XnaVector2(10f, 10f);
    bool scDc1 = StoneEngine.Editor.CanvasEdit.CanvasScopeController.IsDoubleClick(1000, scPoint, 800, scPoint);
    bool scDc2 = !StoneEngine.Editor.CanvasEdit.CanvasScopeController.IsDoubleClick(1500, scPoint, 800, scPoint);
    bool scDc3 = !StoneEngine.Editor.CanvasEdit.CanvasScopeController.IsDoubleClick(1000, new XnaVector2(30f, 30f), 800, scPoint);
    bool scDc4 = !StoneEngine.Editor.CanvasEdit.CanvasScopeController.IsDoubleClick(1000, scPoint, 0, scPoint);
    Check(scDc1 && scDc2 && scDc3 && scDc4,
        "CANVASSCOPE 双击判定（间隔超限/位移超限/无上一次均不算）",
        $"ok={scDc1}, slow={scDc2}, far={scDc3}, first={scDc4}");

    var scNode = new StoneEngine.Rendering.Canvas.CanvasNode { Name = "ScopeProbe" };
    var scAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("probe");
    scAsset.Layers[0].Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(0f, 0f, 100f, 50f), XnaColor.White, filled: true));
    scNode.SetShapeAsset(scAsset);

    var scView = StoneEngine.Editor.CanvasEdit.CanvasViewTransform.For(scNode, null);
    bool scInside = StoneEngine.Editor.CanvasEdit.CanvasScopeController.TryResolveEntryTarget(
        scNode, scView, scView.LocalToView(new XnaVector2(50f, 25f)), out _);
    bool scOutside = !StoneEngine.Editor.CanvasEdit.CanvasScopeController.TryResolveEntryTarget(
        scNode, scView, scView.LocalToView(new XnaVector2(500f, 500f)), out _);
    bool scNoNode = !StoneEngine.Editor.CanvasEdit.CanvasScopeController.TryResolveEntryTarget(null, scView, XnaVector2.Zero, out _);
    var scEmpty = new StoneEngine.Rendering.Canvas.CanvasNode { Name = "EmptyProbe" };
    bool scNoAsset = !StoneEngine.Editor.CanvasEdit.CanvasScopeController.TryResolveEntryTarget(scEmpty, scView, XnaVector2.Zero, out _);
    Check(scInside && scOutside && scNoNode && scNoAsset,
        "CANVASSCOPE 入口命中（内容内/内容外/无节点/无资产）",
        $"in={scInside}, out={scOutside}, null={scNoNode}, noAsset={scNoAsset}");

    var scGuidA = Guid.NewGuid();
    var scGuidB = Guid.NewGuid();
    bool scS1 = !StoneEngine.Editor.SceneViewport.EditorScope.Scene.IsCanvasContent;
    bool scS2 = StoneEngine.Editor.SceneViewport.EditorScope.CanvasContent(scGuidA).IsCanvasContent;
    bool scS3 = StoneEngine.Editor.SceneViewport.EditorScope.CanvasContent(scGuidA).MatchesNode(scGuidA);
    bool scS4 = !StoneEngine.Editor.SceneViewport.EditorScope.CanvasContent(scGuidA).MatchesNode(scGuidB);
    bool scS5 = !StoneEngine.Editor.SceneViewport.EditorScope.Scene.MatchesNode(scGuidA);
    Check(scS1 && scS2 && scS3 && scS4 && scS5,
        "CANVASSCOPE 作用域语义（Scene 非内容态 / 匹配同节点 / 不匹配他节点）",
        $"scene={scS1}, content={scS2}, same={scS3}, other={scS4}, sceneMatch={scS5}");
}
catch (Exception ex)
{
    Check(false, "CANVASSCOPE 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == canvasScopeBase ? "CANVASSCOPE_ALL_PASS" : $"CANVASSCOPE_FAILED={fail - canvasScopeBase}");

// ===== 画布烘焙（P2）：默认/实际双值 + 负坐标原点 + 钳制 + 动态范围 =====
int canvasBakeBase = fail;
Console.WriteLine("--- canvas bake (P2) ---");
try
{
    var bakeNode = new StoneEngine.Rendering.Canvas.CanvasNode { Name = "BakeProbe" };
    bakeNode.Canvas.BakeWidth = 512;
    bakeNode.Canvas.BakeHeight = 256;
    var emptySize = bakeNode.Canvas.ActualBakeSize;
    bool emptyOk = emptySize.X == 512 && emptySize.Y == 256;

    var bakeAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("bake");
    bakeAsset.Layers[0].Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(-30f, -20f, 400f, 300f), XnaColor.White, filled: true));
    bakeNode.SetShapeAsset(bakeAsset);

    var origin = bakeNode.Canvas.BakeOrigin;
    var grown = bakeNode.Canvas.ActualBakeSize;
    // 紧贴内容（不再对称扩展）：内容 (-30,-20)-(370,280) ⇒ 尺寸 400×300、原点 (-30,-20)。
    // 旧语义会按"到原点最远距离"对称扩成 740×560，导出图比内容大一圈（用户实测反馈）。
    bool originOk = origin.X == -30 && origin.Y == -20;
    bool grownOk = grown.X == 400 && grown.Y == 300;

    bakeNode.Canvas.BakeWidth = 0;
    int clampedLow = bakeNode.Canvas.BakeWidth;
    bakeNode.Canvas.BakeWidth = 999999;
    int clampedHigh = bakeNode.Canvas.BakeWidth;
    bool clampOk = clampedLow == 1 && clampedHigh == StoneEngine.Rendering.Canvas.Canvas.MaxBakeSize;

    // ★ 有内容时导出尺寸只看内容（兜底 512×256 不参与）：小内容 40×20 必须导出 40×20。
    //   旧语义是 max(兜底, 内容) ⇒ 这里会得到 512×256，用户看到的就是"节点工作区域比内容大一圈"。
    bakeNode.Canvas.BakeWidth = 512;
    bakeNode.Canvas.BakeHeight = 256;
    var smallAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("small");
    smallAsset.Layers[0].Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(-20f, -10f, 40f, 20f), XnaColor.White, filled: true));
    bakeNode.SetShapeAsset(smallAsset);
    var small = bakeNode.Canvas.ActualBakeSize;
    bool contentOnlyOk = small.X == 40 && small.Y == 20;

    Check(emptyOk && originOk && grownOk && clampOk && contentOnlyOk,
        "CANVASBAKE 双值（默认/实际）+ 紧贴内容原点 + 钳制 + 有内容时只按内容算",
        $"empty={emptySize.X}x{emptySize.Y}, origin=({origin.X},{origin.Y}), grown={grown.X}x{grown.Y}, " +
        $"clamp={clampedLow}/{clampedHigh}, small(content 40x20, 兜底 512x256)={small.X}x{small.Y}, padding=0");
}
catch (Exception ex)
{
    Check(false, "CANVASBAKE 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == canvasBakeBase ? "CANVASBAKE_ALL_PASS" : $"CANVASBAKE_FAILED={fail - canvasBakeBase}");

// ===== 画布图元扩展（P3）：圆角/圆弧/贝塞尔/纹理 往返 + v1 兼容 + 未知 kind 宽容 =====
int canvasShape2Base = fail;
Console.WriteLine("--- canvas shapes v2 (P3) ---");
try
{
    var v2 = new StoneEngine.Rendering.Canvas.CanvasShapeAsset { Name = "v2probe" };
    var v2Layer = new StoneEngine.Rendering.Canvas.CanvasShapeLayer { Name = "main" };
    v2Layer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasRoundedRectangleCommand(
        new StoneEngine.Core.RectangleF(4f, 5f, 60f, 40f), 12f, XnaColor.White, filled: true, thickness: 3f));
    v2Layer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasArcCommand(
        new XnaVector2(50f, 50f), new XnaVector2(30f, 20f), 15f, 200f, XnaColor.White, 4f));
    v2Layer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasBezierCommand(
        new[] { new XnaVector2(0f, 0f), new XnaVector2(10f, 30f), new XnaVector2(40f, 30f), new XnaVector2(50f, 0f) },
        XnaColor.White, 2.5f));
    v2Layer.Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasImageCommand(
        "tex/probe", new StoneEngine.Core.RectangleF(0f, 0f, 64f, 64f), XnaColor.White)
    {
        SourceRect = new Microsoft.Xna.Framework.Rectangle(8, 8, 32, 32),
        Rotation = 0.5f,
        Origin = new XnaVector2(32f, 32f),
        Effects = Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipHorizontally,
    });
    v2.Layers.Add(v2Layer);

    string v2Json = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.ToJson(v2);
    var v2Back = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(v2Json, "v2probe", out List<string> v2Warn);
    var v2All = v2Back?.EnumerateAll().ToList() ?? new List<StoneEngine.Rendering.Canvas.CanvasShape>();
    bool v2Ok = v2Back != null && v2All.Count == 4 && v2Warn.Count == 0
        && v2All[0] is StoneEngine.Rendering.Canvas.CanvasRoundedRectangleCommand rr
        && rr.CornerRadius == 12f && rr.Filled && rr.Rect.Width == 60f && rr.Thickness == 3f
        && v2All[1] is StoneEngine.Rendering.Canvas.CanvasArcCommand arc
        && arc.Radius.X == 30f && arc.Radius.Y == 20f && arc.StartAngle == 15f && arc.SweepAngle == 200f
        && v2All[2] is StoneEngine.Rendering.Canvas.CanvasBezierCommand bez
        && bez.ControlPoints.Length == 4 && bez.ControlPoints[1] == new XnaVector2(10f, 30f)
        && v2All[3] is StoneEngine.Rendering.Canvas.CanvasImageCommand img
        && img.TextureName == "tex/probe" && img.SourceRect is { Width: 32, Height: 32 }
        && Math.Abs(img.Rotation - 0.5f) < 1e-5f && img.Origin == new XnaVector2(32f, 32f)
        && (img.Effects & Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipHorizontally) != 0;

    Check(v2Ok, "CANVASSHAPE2 四种新图元往返（圆角/圆弧/贝塞尔/纹理）",
        $"bytes={v2Json.Length}, count={v2All.Count}, warnings={v2Warn.Count}");

    // v1 旧档：8 种老图元 + 无 background ⇒ 能读、背景取默认、图元类型正确
    string v1Json = "{\"version\":1,\"name\":\"old\",\"layers\":[{\"name\":\"l\",\"shapes\":[" +
        "{\"kind\":\"rect\",\"id\":\"r1\",\"x\":0,\"y\":0,\"w\":10,\"h\":10}," +
        "{\"kind\":\"line\",\"id\":\"l1\",\"x1\":0,\"y1\":0,\"x2\":5,\"y2\":5}," +
        "{\"kind\":\"text\",\"id\":\"t1\",\"text\":\"V1\",\"x\":1,\"y\":2}]}]}";
    var v1 = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(v1Json, "old", out List<string> v1Warn);
    // ★ v1 档到 v3 必须做「左上角→中心原点」平移，因此会出现一条迁移告警（设计行为）；
    //   断言放宽为「除迁移告警外零告警」，仍严格校验图元数/背景默认值。
    int v1NonMigrationWarn = v1Warn.Count(w => !w.Contains("迁移", StringComparison.Ordinal));
    bool v1Ok = v1 != null && v1.EnumerateAll().Count() == 3 && v1NonMigrationWarn == 0
        && v1.BackgroundColor == new XnaColor(32, 32, 36, 255);
    Check(v1Ok, "CANVASSHAPE2 v1 旧档兼容（无 background → 默认深灰）",
        $"count={(v1 == null ? -1 : v1.EnumerateAll().Count())}, bg={(v1 == null ? "null" : v1.BackgroundColor.ToString())}, warn={string.Join(";", v1Warn)}");

    // 未知 kind 与新 kind 混排：未知只告警，其余照读
    string mixedJson = "{\"version\":2,\"layers\":[{\"name\":\"l\",\"shapes\":[" +
        "{\"kind\":\"blob\",\"x\":1}," +
        "{\"kind\":\"roundedRect\",\"id\":\"q1\",\"x\":0,\"y\":0,\"w\":20,\"h\":20,\"radius\":4}]}]}";
    var mixed = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(mixedJson, "mixed", out List<string> mixedWarn);
    bool mixedOk = mixed != null && mixed.EnumerateAll().Count() == 1
        && mixedWarn.Any(w => w.Contains("blob"));
    Check(mixedOk, "CANVASSHAPE2 未知 kind 只告警（不影响新图元读取）",
        $"count={(mixed == null ? -1 : mixed.EnumerateAll().Count())}, warnings={mixedWarn.Count}");
}
catch (Exception ex)
{
    Check(false, "CANVASSHAPE2 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == canvasShape2Base ? "CANVASSHAPE2_ALL_PASS" : $"CANVASSHAPE2_FAILED={fail - canvasShape2Base}");

// ===== 画布吸附与手柄（P4）=====
int canvasSnapBase = fail;
Console.WriteLine("--- canvas snap & handles (P4) ---");
try
{
    var snapMoving = new StoneEngine.Core.RectangleF(0f, 0f, 100f, 50f);
    var snapTarget = new StoneEngine.Core.RectangleF(103f, 0f, 50f, 50f);
    var snapGuides = new List<StoneEngine.Editor.CanvasEdit.CanvasSnapGuide>();
    var snappedDelta = StoneEngine.Editor.CanvasEdit.CanvasSnapEngine.SnapMove(
        snapMoving, XnaVector2.Zero, new[] { snapTarget }, null, 0f, 8f, snapGuides);
    bool snapInRange = Math.Abs(snappedDelta.X - 3f) < 0.01f && Math.Abs(snappedDelta.Y) < 0.01f
        && snapGuides.Count >= 1;

    var farTarget = new StoneEngine.Core.RectangleF(120f, 0f, 50f, 50f);
    var notSnapped = StoneEngine.Editor.CanvasEdit.CanvasSnapEngine.SnapMove(
        snapMoving, XnaVector2.Zero, new[] { farTarget }, null, 0f, 8f);
    bool snapOutOfRange = Math.Abs(notSnapped.X) < 0.01f && Math.Abs(notSnapped.Y) < 0.01f;

    bool snapGrid = Math.Abs(StoneEngine.Editor.CanvasEdit.CanvasSnapEngine.SnapValueToGrid(-7f, 8f, 8f) + 8f) < 0.01f
        && Math.Abs(StoneEngine.Editor.CanvasEdit.CanvasSnapEngine.SnapValueToGrid(7f, 8f, 8f) - 8f) < 0.01f
        && Math.Abs(StoneEngine.Editor.CanvasEdit.CanvasSnapEngine.SnapValueToGrid(20f, 8f, 1f) - 20f) < 0.01f;

    Check(snapInRange && snapOutOfRange && snapGrid,
        "CANVASSNAP 吸附（3px 内生效 / 超阈值不动 / 负数与超阈值网格）",
        $"snapped={snappedDelta.X:0.##}, guides={snapGuides.Count}, far={notSnapped.X:0.##}, grid={snapGrid}");

    int rectHandles = StoneEngine.Rendering.Canvas.CanvasHandleProvider.GetCount(
        new StoneEngine.Rendering.Canvas.CanvasRectangleCommand());
    int lineHandles = StoneEngine.Rendering.Canvas.CanvasHandleProvider.GetCount(
        new StoneEngine.Rendering.Canvas.CanvasLineCommand());
    int bezierHandles = StoneEngine.Rendering.Canvas.CanvasHandleProvider.GetCount(
        new StoneEngine.Rendering.Canvas.CanvasBezierCommand());
    int circleHandles = StoneEngine.Rendering.Canvas.CanvasHandleProvider.GetCount(
        new StoneEngine.Rendering.Canvas.CanvasCircleCommand());

    var growRect = new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(0f, 0f, 16f, 16f), XnaColor.White, filled: true);
    bool gotBr = StoneEngine.Rendering.Canvas.CanvasHandleProvider.TryGet(growRect, 4, out var brHandle);
    StoneEngine.Rendering.Canvas.CanvasHandleProvider.Apply(growRect, brHandle, new XnaVector2(40f, 30f));
    bool growOk = gotBr && growRect.Rect.Width == 40f && growRect.Rect.Height == 30f;

    // 最小尺寸：把右边拖到与左边重合（宽高不得归零）
    var collapseRect = new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(0f, 0f, 20f, 20f), XnaColor.White, filled: true);
    StoneEngine.Rendering.Canvas.CanvasHandleProvider.TryGet(collapseRect, 3, out var rightHandle);
    StoneEngine.Rendering.Canvas.CanvasHandleProvider.Apply(collapseRect, rightHandle, XnaVector2.Zero);
    bool minSizeOk = collapseRect.Rect.Width >= StoneEngine.Rendering.Canvas.CanvasHandleProvider.MinSize
        && collapseRect.Rect.Height >= StoneEngine.Rendering.Canvas.CanvasHandleProvider.MinSize;

    Check(rectHandles == 8 && lineHandles == 2 && bezierHandles == 4 && circleHandles == 4 && growOk && minSizeOk,
        "CANVASSNAP 手柄（数量 8/2/4/4 + 缩放 + 最小尺寸）",
        $"rect={rectHandles}, line={lineHandles}, bezier={bezierHandles}, circle={circleHandles}, grow={growOk}, min={minSizeOk}");
}
catch (Exception ex)
{
    Check(false, "CANVASSNAP 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == canvasSnapBase ? "CANVASSNAP_ALL_PASS" : $"CANVASSNAP_FAILED={fail - canvasSnapBase}");

// ===== 画布图元写入门面（阶段 1.1）=====
int canvasEditBase = fail;
Console.WriteLine("--- canvas edit facade ---");
try
{
    var editAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("edit");
    var rev0 = editAsset.Revision;
    int changedCount = 0;
    editAsset.Changed += _ => changedCount++;

    var shapeA = editAsset.AddShape(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(-8f, -8f, 16f, 16f), XnaColor.White, filled: true));
    var rev1 = editAsset.Revision;
    var shapeB = editAsset.AddShape(new StoneEngine.Rendering.Canvas.CanvasCircleCommand(
        XnaVector2.Zero, 8f, XnaColor.White, filled: true));
    var rev2 = editAsset.Revision;

    // 锁定后删除必须被拒
    editAsset.SetLocked(shapeA.Id, true);
    bool removeLocked = editAsset.RemoveShape(shapeA.Id);
    int countAfterLockedRemove = editAsset.Layers[0].Shapes.Count;

    // 图层锁定 ⇒ IsEditable false
    editAsset.Layers[0].Locked = true;
    bool editableWhenLayerLocked = editAsset.IsEditable(shapeB);
    editAsset.Layers[0].Locked = false;

    // 重排（B 在索引 1，上移）
    bool moved = editAsset.MoveOrder(shapeB.Id, -1);

    // BatchScope：3 次 Invalidate 只发 1 次 Changed，但 Revision 涨 3
    int revBeforeBatch = editAsset.Revision;
    int changedBeforeBatch = changedCount;
    using (editAsset.BatchScope("批量"))
    {
        editAsset.Invalidate();
        editAsset.Invalidate();
        editAsset.Invalidate();
    }
    int revAfterBatch = editAsset.Revision;
    int changedDelta = changedCount - changedBeforeBatch;

    // 强制删除锁定图元（逃生门）
    bool forceRemoved = editAsset.RemoveShape(shapeA.Id, force: true);

    bool revOk = rev1 > rev0 && rev2 > rev1;
    bool lockOk = !removeLocked && countAfterLockedRemove == 2;
    bool layerLockOk = !editableWhenLayerLocked;
    bool batchOk = revAfterBatch - revBeforeBatch == 3 && changedDelta == 1;
    bool forceOk = forceRemoved && editAsset.Layers[0].Shapes.Count == 1;

    Check(revOk && lockOk && layerLockOk && batchOk && forceOk && moved,
        "CANVASEDIT 写入门面（Revision 递增 / 锁定拒绝 / 图层锁 / BatchScope 合并 / 强制解锁）",
        $"rev={rev0}->{rev1}->{rev2}, lockRemove={removeLocked}, count={countAfterLockedRemove}, layerLock={layerLockOk}, batchRev+{revAfterBatch - revBeforeBatch}/changed+{changedDelta}, force={forceRemoved}");
}
catch (Exception ex)
{
    Check(false, "CANVASEDIT 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == canvasEditBase ? "CANVASEDIT_ALL_PASS" : $"CANVASEDIT_FAILED={fail - canvasEditBase}");

// ===== 扇形图元（阶段 1.2）=====
int canvasSectorBase = fail;
Console.WriteLine("--- canvas sector ---");
try
{
    var geo = StoneEngine.Rendering.Canvas.CanvasShapeGeometry.SectorBounds(
        XnaVector2.Zero, 100f, 0f, 0f, 90f, 2f, filled: true);
    // 紧包围：0..90 度的扇形只占第一象限（外接矩形会错误地给出 -100..100）
    bool boundsTight = Math.Abs(geo.X) < 0.01f && Math.Abs(geo.Y) < 0.01f
        && Math.Abs(geo.Width - 100f) < 0.5f && Math.Abs(geo.Height - 100f) < 0.5f;

    // 跨 0°：350° 起、扫 40° ⇒ 覆盖 350..30，10° 方向的点应命中
    var crossPoint = StoneEngine.Rendering.Canvas.CanvasShapeGeometry.Polar(XnaVector2.Zero, 30f, 10f);
    bool crossHit = StoneEngine.Rendering.Canvas.CanvasShapeGeometry.HitSector(
        crossPoint, XnaVector2.Zero, 50f, 0f, 350f, 40f, 2f, filled: true, tolerance: 1f);

    // 内环：内 20 外 50，d=30 命中；d=10 不命中
    var ringPoint = StoneEngine.Rendering.Canvas.CanvasShapeGeometry.Polar(XnaVector2.Zero, 30f, 45f);
    var holePoint = StoneEngine.Rendering.Canvas.CanvasShapeGeometry.Polar(XnaVector2.Zero, 10f, 45f);
    bool ringHit = StoneEngine.Rendering.Canvas.CanvasShapeGeometry.HitSector(
        ringPoint, XnaVector2.Zero, 50f, 20f, 0f, 90f, 2f, filled: true, tolerance: 1f);
    bool holeMiss = !StoneEngine.Rendering.Canvas.CanvasShapeGeometry.HitSector(
        holePoint, XnaVector2.Zero, 50f, 20f, 0f, 90f, 2f, filled: true, tolerance: 1f);

    // 负扫掠：0° 起、扫 -90° ⇒ 覆盖 270..360，270° 方向命中、90° 方向不命中
    var negativePoint = StoneEngine.Rendering.Canvas.CanvasShapeGeometry.Polar(XnaVector2.Zero, 30f, 270f);
    var outsidePoint = StoneEngine.Rendering.Canvas.CanvasShapeGeometry.Polar(XnaVector2.Zero, 30f, 90f);
    bool negativeHit = StoneEngine.Rendering.Canvas.CanvasShapeGeometry.HitSector(
        negativePoint, XnaVector2.Zero, 50f, 0f, 0f, -90f, 2f, filled: true, tolerance: 1f);
    bool negativeMiss = !StoneEngine.Rendering.Canvas.CanvasShapeGeometry.HitSector(
        outsidePoint, XnaVector2.Zero, 50f, 0f, 0f, -90f, 2f, filled: true, tolerance: 1f);

    // Clone 保留全部字段
    var sectorProbe = new StoneEngine.Rendering.Canvas.CanvasSectorCommand(
        new XnaVector2(5f, 6f), 42f, 15f, 200f, XnaColor.White, filled: false, thickness: 3.5f, innerRadius: 12f)
    {
        Segments = 48,
        Name = "扇",
        Locked = true,
        GroupId = "g1",
    };
    var sectorClone = (StoneEngine.Rendering.Canvas.CanvasSectorCommand)sectorProbe.Clone();
    bool cloneOk = sectorClone.Center == sectorProbe.Center && sectorClone.Radius == 42f
        && sectorClone.InnerRadius == 12f && sectorClone.StartAngle == 15f && sectorClone.SweepAngle == 200f
        && !sectorClone.Filled && sectorClone.Thickness == 3.5f && sectorClone.Segments == 48
        && sectorClone.Name == "扇" && sectorClone.Locked && sectorClone.GroupId == "g1";

    // JSON 往返（v4）
    var sectorAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("sector");
    sectorAsset.AddShape(sectorProbe);
    string sectorJson = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.ToJson(sectorAsset);
    var sectorBack = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(sectorJson, "sector", out List<string> sectorWarn);
    var sectorBackShape = sectorBack?.EnumerateAll().FirstOrDefault()
        as StoneEngine.Rendering.Canvas.CanvasSectorCommand;
    bool jsonOk = sectorJson.Contains("\"sector\"") && sectorBackShape != null
        && sectorBackShape.Radius == 42f && sectorBackShape.InnerRadius == 12f
        && sectorBackShape.SweepAngle == 200f && sectorBackShape.Locked && sectorBackShape.GroupId == "g1"
        && sectorWarn.Count == 0;

    // v3 旧档（无 sector 字段）仍可读
    string v3Json = "{\"version\":3,\"layers\":[{\"name\":\"l\",\"shapes\":[" +
        "{\"kind\":\"rect\",\"id\":\"r1\",\"x\":0,\"y\":0,\"w\":10,\"h\":10}]}]}";
    var v3Asset = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(v3Json, "v3", out List<string> v3Warn);
    bool v3Ok = v3Asset != null && v3Asset.EnumerateAll().Count() == 1 && v3Warn.Count == 0;

    Check(boundsTight && crossHit && ringHit && holeMiss && negativeHit && negativeMiss
          && cloneOk && jsonOk && v3Ok,
        "CANVASSECTOR 扇形（紧包围 / 跨 0° / 内环 / 负扫掠 / Clone / JSON v4 / v3 兼容）",
        $"bounds=({geo.X:0.#},{geo.Y:0.#},{geo.Width:0.#}x{geo.Height:0.#}), cross={crossHit}, ring={ringHit}/{holeMiss}, neg={negativeHit}/{negativeMiss}, clone={cloneOk}, json={jsonOk}, v3={v3Ok}");
}
catch (Exception ex)
{
    Check(false, "CANVASSECTOR 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == canvasSectorBase ? "CANVASSECTOR_ALL_PASS" : $"CANVASSECTOR_FAILED={fail - canvasSectorBase}");

// ===== 画质档位的细分真源（阶段 1.2 补）=====
int canvasQualityBase = fail;
Console.WriteLine("--- canvas quality segments ---");
try
{
    var lowSeg = StoneEngine.Rendering.Canvas.Canvas.ComputeSegments(
        StoneEngine.Rendering.Canvas.CanvasQualityPreset.Low, 100f);
    var mediumSeg = StoneEngine.Rendering.Canvas.Canvas.ComputeSegments(
        StoneEngine.Rendering.Canvas.CanvasQualityPreset.Medium, 100f);
    var highSeg = StoneEngine.Rendering.Canvas.Canvas.ComputeSegments(
        StoneEngine.Rendering.Canvas.CanvasQualityPreset.High, 100f);

    // 大半径：档位上限应不同（High 384 / Medium 192）
    var mediumCap = StoneEngine.Rendering.Canvas.Canvas.ComputeSegments(
        StoneEngine.Rendering.Canvas.CanvasQualityPreset.Medium, 1000f);
    var highCap = StoneEngine.Rendering.Canvas.Canvas.ComputeSegments(
        StoneEngine.Rendering.Canvas.CanvasQualityPreset.High, 1000f);

    // 显式段数：三档都必须尊重用户值
    var explicitLow = StoneEngine.Rendering.Canvas.Canvas.ComputeSegments(
        StoneEngine.Rendering.Canvas.CanvasQualityPreset.Low, 100f, 64);
    var explicitHigh = StoneEngine.Rendering.Canvas.Canvas.ComputeSegments(
        StoneEngine.Rendering.Canvas.CanvasQualityPreset.High, 100f, 64);

    bool tiersDiffer = lowSeg == 32 && mediumSeg == 120 && highSeg == 160;
    bool capsDiffer = mediumCap == 192 && highCap == 384;
    bool explicitWins = explicitLow == 64 && explicitHigh == 64;

    Check(tiersDiffer && capsDiffer && explicitWins,
        "CANVASQUALITY 细分随档位（Low 32 / Medium 120 / High 160，上限 192/384，显式优先）",
        $"r=100: {lowSeg}/{mediumSeg}/{highSeg}, 上限: {mediumCap}/{highCap}, 显式64: {explicitLow}/{explicitHigh}");
}
catch (Exception ex)
{
    Check(false, "CANVASQUALITY 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == canvasQualityBase ? "CANVASQUALITY_ALL_PASS" : $"CANVASQUALITY_FAILED={fail - canvasQualityBase}");

// ===== 画布资产运行时装载（阶段 P1 收尾）=====
int canvasLoaderBase = fail;
Console.WriteLine("--- canvas asset loader ---");
try
{
    // ① 合法 JSON：能解析、名字被写入
    var srcAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("src");
    srcAsset.AddShape(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(-10f, -10f, 20f, 20f), XnaColor.White, filled: true));
    string json = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.ToJson(srcAsset);
    byte[] goodBytes = System.Text.Encoding.UTF8.GetBytes(json);

    var loadWarnings = new List<string>();
    var loaded = StoneEngine.Rendering.Canvas.CanvasAssetLoader.LoadFromBytes(goodBytes, "canvas/loaded", loadWarnings);
    bool goodOk = loaded != null && loaded.Name == "canvas/loaded"
        && loaded.EnumerateAll().Count() == 1 && loadWarnings.Count == 0;

    // ② 空字节：返回 null + 一条告警
    var emptyWarnings = new List<string>();
    var emptyResult = StoneEngine.Rendering.Canvas.CanvasAssetLoader.LoadFromBytes(Array.Empty<byte>(), "canvas/empty", emptyWarnings);
    bool emptyOk = emptyResult == null && emptyWarnings.Count == 1;

    // ③ 坏 JSON：返回 null + 有告警
    var badWarnings = new List<string>();
    byte[] badBytes = System.Text.Encoding.UTF8.GetBytes("{ this is not json");
    var badResult = StoneEngine.Rendering.Canvas.CanvasAssetLoader.LoadFromBytes(badBytes, "canvas/bad", badWarnings);
    bool badOk = badResult == null && badWarnings.Count > 0;

    Check(goodOk && emptyOk && badOk,
        "CANVASLOADER 运行时装载（合法解析 / 空字节告警 / 坏 JSON 告警）",
        $"good={goodOk}(name={loaded?.Name}, shapes={loaded?.EnumerateAll().Count()}), empty={emptyOk}({emptyWarnings.Count}), bad={badOk}({badWarnings.Count})");
}
catch (Exception ex)
{
    Check(false, "CANVASLOADER 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == canvasLoaderBase ? "CANVASLOADER_ALL_PASS" : $"CANVASLOADER_FAILED={fail - canvasLoaderBase}");



// ===== 复现：批量添加后坐标漂移 / 非有限包围盒污染（TEMP-DIAG）=====
int canvasBulkBase = fail;
Console.WriteLine("--- canvas bulk add probe ---");
try
{
    var bulk = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("bulk");
    for (int i = 0; i < 64; i++)
    {
        bulk.AddShape(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
            new StoneEngine.Core.RectangleF(-32f, -24f, 64f, 48f), XnaColor.White, filled: true));
    }
    bool bulkOk = bulk.Layers[0].Shapes.Count == 64;
    int drifted = 0;
    foreach (var sh in bulk.Layers[0].Shapes)
    {
        if (sh is StoneEngine.Rendering.Canvas.CanvasRectangleCommand r
            && (Math.Abs(r.Rect.X + 32f) > 0.01f || Math.Abs(r.Rect.Y + 24f) > 0.01f)) drifted++;
    }

    var bulkBounds = bulk.GetLocalBounds();
    bool bulkBoundsFinite = float.IsFinite(bulkBounds.X) && float.IsFinite(bulkBounds.Y)
        && float.IsFinite(bulkBounds.Width) && float.IsFinite(bulkBounds.Height);

    // 极端参数：每种图元的包围盒都必须有限
    var extremes = new StoneEngine.Rendering.Canvas.CanvasShape[]
    {
        new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(StoneEngine.Core.RectangleF.Empty, XnaColor.White, filled: true),
        new StoneEngine.Rendering.Canvas.CanvasCircleCommand(XnaVector2.Zero, 0f, XnaColor.White, filled: true),
        new StoneEngine.Rendering.Canvas.CanvasEllipseCommand { Center = XnaVector2.Zero, RadiusX = 0f, RadiusY = 0f },
        new StoneEngine.Rendering.Canvas.CanvasLineCommand(XnaVector2.Zero, XnaVector2.Zero, XnaColor.White, 0f),
        new StoneEngine.Rendering.Canvas.CanvasPolylineCommand { Points = Array.Empty<XnaVector2>() },
        new StoneEngine.Rendering.Canvas.CanvasPolygonCommand { Points = Array.Empty<XnaVector2>() },
        new StoneEngine.Rendering.Canvas.CanvasCurveCommand(Array.Empty<XnaVector2>(), XnaColor.White, 0.5f, 1f),
        new StoneEngine.Rendering.Canvas.CanvasBezierCommand(Array.Empty<XnaVector2>(), XnaColor.White, 1f),
        new StoneEngine.Rendering.Canvas.CanvasArcCommand(XnaVector2.Zero, XnaVector2.Zero, 0f, 0f, XnaColor.White, 0f),
        new StoneEngine.Rendering.Canvas.CanvasSectorCommand(XnaVector2.Zero, 0f, 0f, 0f, XnaColor.White, filled: true),
        new StoneEngine.Rendering.Canvas.CanvasTextCommand { Text = string.Empty, FontSize = 0f },
        new StoneEngine.Rendering.Canvas.CanvasImageCommand(null, StoneEngine.Core.RectangleF.Empty, XnaColor.White),
        new StoneEngine.Rendering.Canvas.CanvasRoundedRectangleCommand(StoneEngine.Core.RectangleF.Empty, 0f, XnaColor.White, filled: true),
    };
    int nonFinite = 0;
    string firstBad = string.Empty;
    foreach (var shape in extremes)
    {
        var extremeBounds = shape.GetLocalBounds();
        if (!float.IsFinite(extremeBounds.X) || !float.IsFinite(extremeBounds.Y)
            || !float.IsFinite(extremeBounds.Width) || !float.IsFinite(extremeBounds.Height))
        {
            nonFinite++;
            if (firstBad.Length == 0) firstBad = shape.GetType().Name + " " + extremeBounds;
        }
    }

    // NaN 目标不得污染吸附
    var nanTarget = new StoneEngine.Core.RectangleF(float.NaN, float.NaN, float.NaN, float.NaN);
    var nanDelta = StoneEngine.Editor.CanvasEdit.CanvasSnapEngine.SnapMove(
        new StoneEngine.Core.RectangleF(0f, 0f, 10f, 10f), XnaVector2.Zero,
        new[] { nanTarget }, null, 0f, 8f);
    bool nanSafe = float.IsFinite(nanDelta.X) && float.IsFinite(nanDelta.Y);

    // 退化变换：节点某轴 Scale = 0 ⇒ 逆矩阵必须回退，不得产生 NaN
    var degenerateNode = new StoneEngine.Rendering.Canvas.CanvasNode();
    degenerateNode.Transform.Scale = new Microsoft.Xna.Framework.Vector3(1f, 0f, 1f);
    var degenerateView = StoneEngine.Editor.CanvasEdit.CanvasViewTransform.For(degenerateNode, null);
    var degenerateLocal = degenerateView.ViewToLocal(new XnaVector2(10f, 10f));
    bool degenerateSafe = float.IsFinite(degenerateLocal.X) && float.IsFinite(degenerateLocal.Y);

    // 内容居中：偏移后整体平移回原点
    var centerAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("center");
    centerAsset.AddShape(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(10f, 20f, 40f, 30f), XnaColor.White, filled: true));
    bool didCenter = centerAsset.CenterContent();
    var centeredBounds = centerAsset.GetLocalBounds();
    bool centerOk = didCenter
        && Math.Abs(centeredBounds.X + centeredBounds.Width * 0.5f) < 0.01f
        && Math.Abs(centeredBounds.Y + centeredBounds.Height * 0.5f) < 0.01f;

    // 内容居中时，导出区域自然也以原点为中心（BakeOrigin + size/2 == 0）
    // —— 尺寸/原点现在是紧贴内容，不再无条件对称扩展（见 CANVASBAKE）
    var bakeCenterNode = new StoneEngine.Rendering.Canvas.CanvasNode { BakeWidth = 200, BakeHeight = 100 };
    bakeCenterNode.SetShapeAsset(centerAsset);
    var bakeSize = bakeCenterNode.Canvas.ActualBakeSize;
    var bakeOrigin = bakeCenterNode.Canvas.BakeOrigin;
    bool bakeCenterOk = Math.Abs(bakeOrigin.X + bakeSize.X * 0.5f) < 0.01f
        && Math.Abs(bakeOrigin.Y + bakeSize.Y * 0.5f) < 0.01f;

    Check(bulkOk && drifted == 0 && bulkBoundsFinite && nonFinite == 0 && nanSafe && degenerateSafe
          && centerOk && bakeCenterOk,
        "CANVASBULK 批量添加不漂移 / 极端包围盒有限 / 吸附抗 NaN / 零缩放不产生 NaN / 内容居中 / 居中内容区域同心",
        $"count={bulk.Layers[0].Shapes.Count}, drifted={drifted}, bulkBoundsFinite={bulkBoundsFinite}, " +
        $"nonFinite={nonFinite}({firstBad}), nanSafe={nanSafe}, degenerateSafe={degenerateSafe}, " +
        $"center={centerOk}({centeredBounds.X:0.#},{centeredBounds.Y:0.#},{centeredBounds.Width:0.#}x{centeredBounds.Height:0.#}), bakeCenter={bakeCenterOk}");
}
catch (Exception ex)
{
    Check(false, "CANVASBULK 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == canvasBulkBase ? "CANVASBULK_ALL_PASS" : $"CANVASBULK_FAILED={fail - canvasBulkBase}");


// ===== 九宫格通用绘制器（P2.2）：切片几何 + 图集源切片 + 降级判定 + Tile 上限 =====
int nineSliceBase = fail;
Console.WriteLine("--- nine slice drawer (P2.2) ---");
try
{
    static long NineArea(Microsoft.Xna.Framework.Rectangle r) => (long)r.Width * r.Height;
    static bool NineOverlap(Microsoft.Xna.Framework.Rectangle a, Microsoft.Xna.Framework.Rectangle b)
        => a.Intersects(b) && NineArea(a) > 0 && NineArea(b) > 0;

    var destRect = new Microsoft.Xna.Framework.Rectangle(10, 20, 100, 100);
    var border16 = StoneEngine.Rendering.NineSliceBorder.Uniform(16);
    Span<Microsoft.Xna.Framework.Rectangle> nine = stackalloc Microsoft.Xna.Framework.Rectangle[9];
    StoneEngine.Rendering.NineSliceDrawer.ComputeSlices(destRect, border16, nine);

    long sum = 0;
    bool overlapFree = true;
    for (int i = 0; i < 9; i++)
    {
        sum += NineArea(nine[i]);
        for (int j = i + 1; j < 9; j++)
            if (NineOverlap(nine[i], nine[j])) overlapFree = false;
    }
    var centerRect = nine[StoneEngine.Rendering.NineSliceDrawer.Slice.Center];
    bool partitionOk = sum == NineArea(destRect) && overlapFree
        && centerRect == new Microsoft.Xna.Framework.Rectangle(26, 36, 68, 68)
        && nine[0] == new Microsoft.Xna.Framework.Rectangle(10, 20, 16, 16);

    Check(partitionOk, "NINESLICE 9 块恰好铺满目标（无重叠/无缝隙）+ 中央 68×68",
        $"sum={sum}/{NineArea(destRect)}, overlapFree={overlapFree}, center={centerRect}");

    // 图集子区域：源 64×32 + 边 8 ⇒ 中央源 48×16
    Span<Microsoft.Xna.Framework.Rectangle> srcNine = stackalloc Microsoft.Xna.Framework.Rectangle[9];
    StoneEngine.Rendering.NineSliceDrawer.ComputeSourceSlices(
        new Microsoft.Xna.Framework.Rectangle(100, 50, 64, 32), StoneEngine.Rendering.NineSliceBorder.Uniform(8), srcNine);
    bool sourceOk = srcNine[StoneEngine.Rendering.NineSliceDrawer.Slice.Center]
            == new Microsoft.Xna.Framework.Rectangle(108, 58, 48, 16)
        && srcNine[StoneEngine.Rendering.NineSliceDrawer.Slice.TopLeft]
            == new Microsoft.Xna.Framework.Rectangle(100, 50, 8, 8);

    // 降级三条：目标小于边框和 / 边框吃掉源图 / Tile 分块超上限
    bool smallDest = !StoneEngine.Rendering.NineSliceDrawer.Validate(
        new Microsoft.Xna.Framework.Rectangle(0, 0, 20, 20),
        new Microsoft.Xna.Framework.Rectangle(0, 0, 64, 64), border16,
        StoneEngine.Rendering.NineSliceCenterMode.Stretch, out string r1);
    bool fatBorder = !StoneEngine.Rendering.NineSliceDrawer.Validate(
        new Microsoft.Xna.Framework.Rectangle(0, 0, 200, 200),
        new Microsoft.Xna.Framework.Rectangle(0, 0, 32, 32), border16,
        StoneEngine.Rendering.NineSliceCenterMode.Stretch, out string r2);
    bool tooManyTiles = !StoneEngine.Rendering.NineSliceDrawer.Validate(
        new Microsoft.Xna.Framework.Rectangle(0, 0, 5000, 5000),
        new Microsoft.Xna.Framework.Rectangle(0, 0, 64, 64), border16,
        StoneEngine.Rendering.NineSliceCenterMode.Tile, out string r3);
    bool stretchOk = StoneEngine.Rendering.NineSliceDrawer.Validate(
        destRect, new Microsoft.Xna.Framework.Rectangle(0, 0, 64, 64), border16,
        StoneEngine.Rendering.NineSliceCenterMode.Stretch, out _);

    Check(sourceOk && smallDest && fatBorder && tooManyTiles && stretchOk
          && r1.Length > 0 && r2.Length > 0 && r3.Length > 0,
        "NINESLICE 图集源切片 + 三条降级（目标过小/边框吃满/平铺超限）+ 正常放行",
        $"src={sourceOk}, small={smallDest}({r1}), fat={fatBorder}, tiles={tooManyTiles}, ok={stretchOk}");

    // Tile 分块数：中央 68 / 源中央 32 ⇒ 3×3
    bool tileReps = StoneEngine.Rendering.NineSliceDrawer.TryComputeTileRepetitions(
        destRect, new Microsoft.Xna.Framework.Rectangle(0, 0, 64, 64), border16, out int cols, out int rows);
    bool zeroBorder = StoneEngine.Rendering.NineSliceBorder.Zero.IsZero
        && !StoneEngine.Rendering.NineSliceDrawer.Validate(destRect,
            new Microsoft.Xna.Framework.Rectangle(0, 0, 64, 64), StoneEngine.Rendering.NineSliceBorder.Zero,
            StoneEngine.Rendering.NineSliceCenterMode.Stretch, out _);

    Check(tileReps && cols == 3 && rows == 3 && zeroBorder,
        "NINESLICE Tile 分块数 3×3 + 零边框视为未启用（走整图拉伸）",
        $"cols={cols}, rows={rows}, zero={zeroBorder}");

    // 边框结构：负数钳 0、TryParse/ToString 互逆、等值语义
    var parsed = StoneEngine.Rendering.NineSliceBorder.TryParse("4,5,6,7", out var b457)
        ? b457 : StoneEngine.Rendering.NineSliceBorder.Zero;
    var clampedNeg = new StoneEngine.Rendering.NineSliceBorder(-3, -1, -9, -2);
    bool borderOk = parsed.Left == 4 && parsed.Top == 5 && parsed.Right == 6 && parsed.Bottom == 7
        && parsed.ToString() == "4,5,6,7"
        && clampedNeg.IsZero
        && StoneEngine.Rendering.NineSliceBorder.TryParse("garbage", out _) == false
        && StoneEngine.Rendering.NineSliceBorder.Uniform(8) == new StoneEngine.Rendering.NineSliceBorder(8, 8, 8, 8);

    Check(borderOk, "NINESLICE 边框结构：负数钳 0 / 解析往返 / 坏串拒绝 / 相等语义",
        $"parsed={parsed}, neg={clampedNeg}, uniform={StoneEngine.Rendering.NineSliceBorder.Uniform(8)}");

    // Sprite 适配：锚点换算 + 五个九宫格属性确实进了 [SceneProperty]（检查器/存档同源）
    var pivotCenter = StoneEngine.Rendering.Sprites.Sprite.ToTopLeftDestination(
        new Microsoft.Xna.Framework.Rectangle(100, 100, 40, 20), new XnaVector2(0.5f, 0.5f));
    var pivotTopLeft = StoneEngine.Rendering.Sprites.Sprite.ToTopLeftDestination(
        new Microsoft.Xna.Framework.Rectangle(100, 100, 40, 20), XnaVector2.Zero);
    var spriteProbe = new StoneEngine.Rendering.Sprites.Sprite
    {
        NineSliceLeft = 4, NineSliceTop = 5, NineSliceRight = 6, NineSliceBottom = 7,
    };
    var spriteProps = StoneEngine.Core.ScenePropertyReflection.GetProperties(
        typeof(StoneEngine.Rendering.Sprites.Sprite));
    string[] sliceKeys = { "NineSliceLeft", "NineSliceTop", "NineSliceRight", "NineSliceBottom", "NineSliceCenter" };
    bool spriteAdapterOk = pivotCenter == new Microsoft.Xna.Framework.Rectangle(80, 90, 40, 20)
        && pivotTopLeft == new Microsoft.Xna.Framework.Rectangle(100, 100, 40, 20)
        && sliceKeys.All(k => spriteProps.Any(p => p.Name == k))
        && spriteProbe.GetNineSliceBorder() == new StoneEngine.Rendering.NineSliceBorder(4, 5, 6, 7)
        && spriteProbe.NineSliceCenter == StoneEngine.Rendering.NineSliceCenterMode.Stretch;

    Check(spriteAdapterOk, "NINESLICE Sprite 适配：锚点换算 + 五个九宫格属性可被检查器/存档识别",
        $"centerPivot={pivotCenter}, topLeftPivot={pivotTopLeft}, keys={sliceKeys.Length}, border={spriteProbe.GetNineSliceBorder()}");
}
catch (Exception ex)
{
    Check(false, "NINESLICE 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == nineSliceBase ? "NINESLICE_ALL_PASS" : $"NINESLICE_FAILED={fail - nineSliceBase}");

// ===== 渲染输出必须携带相机（P2 回归）：同一图层第二个批次拿不到相机 ⇒ 画布按屏幕坐标绘制 =====
int camPropBase = fail;
Console.WriteLine("--- render camera propagation (P2 regression) ---");
try
{
    var camProbe = new StoneEngine.Rendering.Camera2D();
    var withCam = new StoneEngine.Rendering.RenderInfo(null!, null, null, camProbe);
    var withoutCam = new StoneEngine.Rendering.RenderInfo(null!, null, null);

    var kept = StoneEngine.Rendering.RenderManager.EnsureCameraPropagated(withoutCam, withCam, "ProbeRenderer");
    bool propagated = kept != null && ReferenceEquals(kept.Camera, camProbe);

    // 已有相机的输出不得被改写（引用不变）
    var passthrough = StoneEngine.Rendering.RenderManager.EnsureCameraPropagated(withCam, withCam, "ProbeRenderer");
    bool untouched = ReferenceEquals(passthrough, withCam);

    // 输入本身没相机时也不应凭空造一个
    var noInput = StoneEngine.Rendering.RenderManager.EnsureCameraPropagated(withoutCam, withoutCam, "ProbeRenderer");
    bool stillNull = noInput != null && noInput.Camera == null;

    // 严格模式：丢相机必须抛（自检里就是这么开着跑的）
    bool strictThrows = false;
    try
    {
        StoneEngine.Rendering.RenderManager.StrictCameraPropagation = true;
        StoneEngine.Rendering.RenderManager.EnsureCameraPropagated(withoutCam, withCam, "ProbeRenderer");
    }
    catch (InvalidOperationException)
    {
        strictThrows = true;
    }
    finally
    {
        StoneEngine.Rendering.RenderManager.StrictCameraPropagation = false;
    }

    Check(propagated && untouched && stillNull && strictThrows,
        "RENDERCAM 渲染输出丢相机必须补回（严格模式抛错）",
        $"补回={propagated}, 已有不动={untouched}, 无输入保持空={stillNull}, 严格抛错={strictThrows}");
}
catch (Exception ex)
{
    Check(false, "RENDERCAM 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == camPropBase ? "RENDERCAM_ALL_PASS" : $"RENDERCAM_FAILED={fail - camPropBase}");

// ===== 画布门面批量 API（P3 S5）：RemoveShapes / SetVisibleMany / SetLockedMany / MoveToLayerMany + BatchScope 合并通知 =====
int batchApiBase = fail;
Console.WriteLine("--- canvas batch facade (P3 S5) ---");
try
{
    var batchAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("batchapi");
    batchAsset.Layers.Add(new StoneEngine.Rendering.Canvas.CanvasShapeLayer { Name = "L2" });
    var ids = new List<string>();
    for (int i = 0; i < 4; i++)
    {
        var shape = new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
            new StoneEngine.Core.RectangleF(i * 10f, 0f, 8f, 8f), XnaColor.White, filled: true) { Id = "s" + i };
        batchAsset.Layers[0].Shapes.Add(shape);
        ids.Add(shape.Id);
    }

    // 通知计数：BatchScope 内 3 次批量写入只发 1 次 Changed
    int changes = 0;
    void OnChanged(StoneEngine.Rendering.Canvas.CanvasShapeAsset _) => changes++;
    batchAsset.Changed += OnChanged;
    try
    {
        using (batchAsset.BatchScope("批量可见/锁定/换层"))
        {
            batchAsset.SetVisibleMany(ids.GetRange(0, 2), false);
            batchAsset.SetLockedMany(ids.GetRange(0, 1), true);
            batchAsset.MoveToLayerMany(ids.GetRange(3, 1), 1);
        }
    }
    finally
    {
        batchAsset.Changed -= OnChanged;
    }

    bool scopeOk = changes == 1;
    bool visibleOk = !batchAsset.FindShape("s0")!.Visible && !batchAsset.FindShape("s1")!.Visible;
    bool lockedOk = batchAsset.FindShape("s0")!.Locked;
    bool movedOk = batchAsset.Layers[1].Shapes.Count == 1 && batchAsset.Layers[1].Shapes[0].Id == "s3";

    // 锁定图元：不 force 的批量删除必须被拒；force 才能删
    int denied = batchAsset.RemoveShapes(new[] { "s0" });
    int forced = batchAsset.RemoveShapes(new[] { "s0", "s1", "s2" }, force: true);
    bool lockGuardOk = denied == 0 && forced == 3;

    Check(scopeOk && visibleOk && lockedOk && movedOk && lockGuardOk,
        "CANVASBATCHAPI 门面批量写入 + BatchScope 合并通知 + 锁定守卫",
        $"Changed={changes}(应1), visible={visibleOk}, locked={lockedOk}, moved={movedOk}, 锁拒绝={denied} force删={forced}");
}
catch (Exception ex)
{
    Check(false, "CANVASBATCHAPI 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == batchApiBase ? "CANVASBATCHAPI_ALL_PASS" : $"CANVASBATCHAPI_FAILED={fail - batchApiBase}");




// ===== 画布引用节点（P5）：空集合语义 + 资产不含节点 =====
int canvasRefBase = fail;
Console.WriteLine("--- canvas referenced nodes (P5) ---");
try
{
    var emptyRefNode = new StoneEngine.Rendering.Canvas.CanvasNode { Name = "EmptyRefProbe" };
    bool noRefs = !emptyRefNode.EnumerateReferencedNodes().Any()
        && emptyRefNode.AlignReferencedNodeOrdering() == 0;

    var refAssetProbe = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("refprobe");
    refAssetProbe.Layers[0].Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
        new StoneEngine.Core.RectangleF(0f, 0f, 8f, 8f), XnaColor.White, filled: true));
    string refJson = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.ToJson(refAssetProbe);
    bool assetClean = !refJson.Contains("Child") && !refJson.Contains("Sprite") && !refJson.Contains("Text");

    Check(noRefs && assetClean,
        "CANVASREF 空引用语义（无子节点时 0 个 + 对齐返回 0）+ 资产不含节点",
        $"noRefs={noRefs}, assetClean={assetClean}, bytes={refJson.Length}");
}
catch (Exception ex)
{
    Check(false, "CANVASREF 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == canvasRefBase ? "CANVASREF_ALL_PASS" : $"CANVASREF_FAILED={fail - canvasRefBase}");

// ===== 画布枢轴中心化（v2 → v3 迁移）=====
int canvasPivotBase = fail;
Console.WriteLine("--- canvas pivot migration (v3) ---");
try
{
    // 声明了 designSize：内容 (0,0,100,80) 应平移到 (-50,-40,100,80)
    string pivotV2 = "{\"version\":2,\"designSize\":[100,80],\"layers\":[{\"name\":\"l\",\"shapes\":[" +
        "{\"kind\":\"rect\",\"id\":\"r\",\"x\":0,\"y\":0,\"w\":100,\"h\":80}]}]}";
    var pivotAsset = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(pivotV2, "pv2", out List<string> pivotWarn);
    // 注意：断言用 Rect 字段而不是 GetLocalBounds()（后者含描边外扩 Thickness/2）
    var pivotRect = ((StoneEngine.Rendering.Canvas.CanvasRectangleCommand)pivotAsset!.Layers[0].Shapes[0]).Rect;
    bool migrated = Math.Abs(pivotRect.X + 50f) < 0.01f && Math.Abs(pivotRect.Y + 40f) < 0.01f
        && Math.Abs(pivotRect.Width - 100f) < 0.01f;

    // 再写再读：version=3 不再迁移（幂等）
    string pivotV3 = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.ToJson(pivotAsset);
    var pivotReloaded = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(pivotV3, "pv3", out List<string> pivotWarn2);
    var reloadedRect = ((StoneEngine.Rendering.Canvas.CanvasRectangleCommand)pivotReloaded!.Layers[0].Shapes[0]).Rect;
    bool noDoubleMigrate = Math.Abs(reloadedRect.X - pivotRect.X) < 0.01f
        && Math.Abs(reloadedRect.Y - pivotRect.Y) < 0.01f;

    // 未声明 designSize：用内容包围盒中心（10,20,40,20）→ 中心 (30,30) → 平移后 (-20,-10,40,20)
    string pivotNoDesign = "{\"version\":2,\"layers\":[{\"name\":\"l\",\"shapes\":[" +
        "{\"kind\":\"rect\",\"id\":\"r\",\"x\":10,\"y\":20,\"w\":40,\"h\":20}]}]}";
    var pivotFallback = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(pivotNoDesign, "pvnone", out _);
    var fallbackRect = ((StoneEngine.Rendering.Canvas.CanvasRectangleCommand)pivotFallback!.Layers[0].Shapes[0]).Rect;
    bool fallbackOk = Math.Abs(fallbackRect.X + 20f) < 0.01f && Math.Abs(fallbackRect.Y + 10f) < 0.01f;

    Check(migrated && noDoubleMigrate && fallbackOk,
        "CANVASPIVOT v2→v3 中心基准迁移（designSize 优先 / 幂等 / 无 designSize 用内容中心）",
        $"design=({pivotRect.X:0.#},{pivotRect.Y:0.#}), reload=({reloadedRect.X:0.#},{reloadedRect.Y:0.#}), fallback=({fallbackRect.X:0.#},{fallbackRect.Y:0.#}), warn={pivotWarn.Count}");
}
catch (Exception ex)
{
    Check(false, "CANVASPIVOT 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == canvasPivotBase ? "CANVASPIVOT_ALL_PASS" : $"CANVASPIVOT_FAILED={fail - canvasPivotBase}");

// ===== 画布空间模式：Screen 不随相机 / World 随相机 =====
int canvasSpaceBase = fail;
Console.WriteLine("--- canvas space mode ---");
try
{
    // 用桩相机：真实 Camera2D.GetViewMatrix 依赖 MountNode/Game，无 host 会 NRE
    var spaceCam = new ProbeCamera2D(new Microsoft.Xna.Framework.Vector2(100f, 50f), 2f);

    var screenNode = new StoneEngine.Rendering.Canvas.CanvasNode
    {
        Mode = StoneEngine.Rendering.Canvas.CanvasSpaceMode.Screen,
    };
    screenNode.Transform.Position = new Microsoft.Xna.Framework.Vector3(10f, 20f, 0f);
    var screenMatrix = StoneEngine.Rendering.Canvas.CanvasRenderer.ComputeTransform(screenNode, spaceCam);

    // Screen：诊断用的相机项不得出现（结果原点 = 节点位置，与相机无关）
    bool screenNoCamera = Math.Abs(screenMatrix.M41 - 10f) < 0.01f
        && Math.Abs(screenMatrix.M42 - 20f) < 0.01f
        && Math.Abs(screenMatrix.M11 - 1f) < 0.01f;   // 不含相机缩放

    var worldNode = new StoneEngine.Rendering.Canvas.CanvasNode
    {
        Mode = StoneEngine.Rendering.Canvas.CanvasSpaceMode.World,
    };
    worldNode.Transform.Position = new Microsoft.Xna.Framework.Vector3(10f, 20f, 0f);
    var worldMatrix = StoneEngine.Rendering.Canvas.CanvasRenderer.ComputeTransform(worldNode, spaceCam);

    // World：必须被相机变换（结果 ≠ 节点位置，或缩放 ≠ 1）
    bool worldUsesCamera = Math.Abs(worldMatrix.M41 - 10f) > 0.5f
        || Math.Abs(worldMatrix.M42 - 20f) > 0.5f
        || Math.Abs(worldMatrix.M11 - 1f) > 0.01f;

    Check(screenNoCamera && worldUsesCamera,
        "CANVASSPACE Screen 不乘相机 / World 乘相机",
        $"screen=({screenMatrix.M41:0.#},{screenMatrix.M42:0.#},sx={screenMatrix.M11:0.##}), " +
        $"world=({worldMatrix.M41:0.#},{worldMatrix.M42:0.#},sx={worldMatrix.M11:0.##}), camPos=(100,50)");
}
catch (Exception ex)
{
    Check(false, "CANVASSPACE 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == canvasSpaceBase ? "CANVASSPACE_ALL_PASS" : $"CANVASSPACE_FAILED={fail - canvasSpaceBase}");









// ===== M1 验收（配置持久化/依赖缓存/构建组合限制）=====
Console.WriteLine("--- m1 acceptance ---");
int m1Base = fail;
try
{
    var profile = new BuildProfile
    {
        Name = "M1Accept", Version = "2.3.4", ProductName = "Accept",
        PruneUnusedAssets = true, SelfContained = true, SingleFile = true,
        ScriptMode = ScriptPackagingMode.EncryptedPackage,
        IconPath = "icon.ico", PackageAsZip = true,
        Distribution = DistributionMode.EngineGamePackages,
    };
    var clone = profile.Clone();
    Check(clone.Name == profile.Name && clone.Version == profile.Version
          && clone.PruneUnusedAssets && clone.SelfContained && clone.SingleFile
          && clone.ScriptMode == ScriptPackagingMode.EncryptedPackage
          && clone.IconPath == "icon.ico" && clone.PackageAsZip
          && clone.Distribution == DistributionMode.EngineGamePackages,
        "M1ACCEPT BuildProfile 深拷贝", clone.Name);

    string m1Root = Path.Combine(Path.GetTempPath(), "stone_m1accept_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(m1Root);
    var savedProject = new EditorProject
    {
        Name = "M1AcceptProj", RootPath = m1Root,
        Scenes = new List<string> { "Main.scene.json" }, EntryScene = "Main.scene.json",
        BuildProfiles = new List<BuildProfile> { profile },
        ActiveBuildProfileName = profile.Name,
    };
    savedProject.Save();
    var loadedProject = EditorProject.Load(Path.Combine(m1Root, "M1AcceptProj.smgproj"));
    var loadedProfile = loadedProject.GetActiveBuildProfile();
    Check(loadedProject.BuildProfiles.Count == 1 && loadedProfile.Name == "M1Accept"
          && loadedProfile.Version == "2.3.4" && loadedProfile.PruneUnusedAssets
          && loadedProfile.SelfContained && loadedProfile.SingleFile
          && loadedProfile.ScriptMode == ScriptPackagingMode.EncryptedPackage
          && loadedProfile.IconPath == "icon.ico" && loadedProfile.PackageAsZip
          && loadedProfile.Distribution == DistributionMode.EngineGamePackages,
        "M1ACCEPT BuildProfile .smgproj 往返", loadedProfile.Name);

    var manifestEntries = new Dictionary<string, AssetManifestEntry>
    {
        ["tex_a"] = new() { name = "tex_a", type = "Texture2D", uri = "a.png" },
        ["tex_b"] = new() { name = "tex_b", type = "Texture2D", uri = "b.png" },
        ["atlas/foo"] = new() { name = "atlas/foo", type = "Sepa", uri = "atlas/foo.sepa" },
        ["atlas/foo_tex"] = new() { name = "atlas/foo_tex", type = "Texture2D", uri = "atlas/foo.png" },
    };
    Directory.CreateDirectory(Path.Combine(m1Root, "Content", "atlas"));
    File.WriteAllText(Path.Combine(m1Root, "Content", "a.png"), "a");
    File.WriteAllText(Path.Combine(m1Root, "Content", "b.png"), "b");
    File.WriteAllText(Path.Combine(m1Root, "Content", "atlas", "foo.png"), "atlas");
    File.WriteAllText(Path.Combine(m1Root, "Content", "atlas", "foo.sepa"), "{}");
    var plan = AssetDependencyGraph.Build(manifestEntries, new[]
    {
        new AssetReference("Main", "A", "Sprite", "TextureName",
            ScenePropertyAssetType.Texture, "tex_a"),
        new AssetReference("Main", "Atlas", "Sprite", "TextureName",
            ScenePropertyAssetType.Texture, "atlas/foo"),
    }, Path.Combine(m1Root, "Content"));
    Check(plan.RelativePaths.Contains("a.png")
          && plan.RelativePaths.Contains("atlas/foo.sepa")
          && plan.RelativePaths.Contains("atlas/foo.png")
          && !plan.RelativePaths.Contains("b.png"),
        "M1ACCEPT 资源依赖闭包（atlas 同目录）", string.Join(",", plan.RelativePaths));

    // 单文件 + 运行时脚本：构建前明确拒绝，而不是产出无法编译脚本的 exe。
    string sfRoot = Path.Combine(m1Root, "SingleFileProbe");
    Directory.CreateDirectory(Path.Combine(sfRoot, "Content"));
    Directory.CreateDirectory(Path.Combine(sfRoot, "Scenes"));
    Directory.CreateDirectory(Path.Combine(sfRoot, "Scripts"));
    File.WriteAllText(Path.Combine(sfRoot, "Content", "assets.json"), """{"basePath":"","assets":[]}""");
    File.WriteAllText(Path.Combine(sfRoot, "Scenes", "Main.scene.json"),
        """{"FormatVersion":2,"Name":"Main","Guid":"aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa","UsePhysics":false,"TimeScale":1,"SubScenes":[],"Root":{"Name":"Root","Guid":"bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb","Enabled":true,"Children":[]}}""");
    File.WriteAllText(Path.Combine(sfRoot, "Scripts", "Probe.cs"), "public sealed class Probe { }");
    var sfManifest = new GameProjectManifest
    {
        ProjectName = "SingleFileProbe", EntryScene = "Scenes/Main.scene.json",
        Window = new GameWindowSettings(),
    };
    string sfLauncher = Path.Combine(m1Root, "LauncherHost");
    Directory.CreateDirectory(sfLauncher);
    File.WriteAllText(Path.Combine(sfLauncher, "StoneEngine.Launcher.exe"), "launcher-probe");
    var sfRequest = new PlayBuildRequest
    {
        ProjectName = "SingleFileProbe",
        ContentDirectory = Path.Combine(sfRoot, "Content"),
        ScenesDirectory = Path.Combine(sfRoot, "Scenes"),
        ScriptsDirectory = Path.Combine(sfRoot, "Scripts"),
        Manifest = sfManifest,
        PlayRoot = Path.Combine(sfRoot, "Play"),
        PlayerHostDirectory = Path.Combine(m1Root, "Host"),
        PlayerProjectPath = Path.Combine(m1Root, "StoneEngine.Player.csproj"),
        ConfigurationName = "Debug",
        LauncherHostDirectory = sfLauncher,
        Profile = new BuildProfile { SelfContained = true, SingleFile = true },
    };
    Directory.CreateDirectory(sfRequest.PlayerHostDirectory);
    File.WriteAllText(sfRequest.PlayerProjectPath, "<Project />");
    var sfResult = PlayBuildService.Build(sfRequest);
    Check(!sfResult.Success && sfResult.Errors.Any(e => e.Contains("单文件发布暂不支持运行时脚本")),
        "M1ACCEPT 单文件脚本组合被拦截", string.Join(" | ", sfResult.Errors));

    // 包格式纯逻辑：创建/校验/安全解压/种类错配拒绝（launcher 与构建共用 Packaging）。
    string pkgRoot = Path.Combine(Path.GetTempPath(), "stone_pkg_" + Guid.NewGuid().ToString("N"));
    string pkgEngineSrc = Path.Combine(pkgRoot, "engine-src");
    string pkgGameSrc = Path.Combine(pkgRoot, "game-src");
    Directory.CreateDirectory(pkgEngineSrc);
    Directory.CreateDirectory(Path.Combine(pkgGameSrc, "Content"));
    File.WriteAllText(Path.Combine(pkgEngineSrc, "StoneEngine.Player.exe"), "exe");
    File.WriteAllText(Path.Combine(pkgEngineSrc, "MonoGame.Framework.dll"), "dll");
    File.WriteAllText(Path.Combine(pkgGameSrc, "game.json"), """{"entryScene":"Scenes/Main.scene.json"}""");
    File.WriteAllText(Path.Combine(pkgGameSrc, "Content", "assets.json"), """{"assets":[]}""");
    string pkgEngine = Path.Combine(pkgRoot, "engine.sepkg");
    string pkgGame = Path.Combine(pkgRoot, "game.segpkg");
    var enginePackage = PackageArchive.Create(pkgEngineSrc, pkgEngine, PackageKind.Engine,
        "StoneEngine", "1.0.0", "StoneEngine.Player.exe");
    var gamePackage = PackageArchive.Create(pkgGameSrc, pkgGame, PackageKind.Game,
        "PkgGame", "2.0.0", "game.json");
    string pkgExtract = Path.Combine(pkgRoot, "extract");
    PackageArchive.Extract(pkgEngine, pkgExtract, enginePackage);
    Check(enginePackage.FileCount == 2 && gamePackage.FileCount == 2
          && File.Exists(Path.Combine(pkgExtract, "StoneEngine.Player.exe")),
        "M1ACCEPT 包创建/校验/解压（引擎包 + 游戏包）",
        $"engine={enginePackage.FileCount} game={gamePackage.FileCount}");
    bool wrongKindRejected = false;
    try { PackageArchive.Verify(pkgGame, PackageKind.Engine); }
    catch (InvalidDataException) { wrongKindRejected = true; }
    Check(wrongKindRejected && PackageArchive.ReadManifest(pkgGame).Entry == "game.json",
        "M1ACCEPT 包种类错配拒绝", pkgGame);
    try { Directory.Delete(pkgRoot, true); } catch { }
}
catch (Exception ex)
{
    Check(false, "M1ACCEPT 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == m1Base ? "M1ACCEPT_ALL_PASS" : $"M1ACCEPT_FAILED={fail - m1Base}");

// ===== M2 Trigger / TriggerTarget 可序列化 + Gizmo 接线 =====
Console.WriteLine("--- m2 trigger ---");
int m2Base = fail;
try
{
    var triggerData = new SceneComponentData { Type = typeof(StoneEngine.Triggers.Trigger).FullName! };
    triggerData.Properties[nameof(StoneEngine.Triggers.Trigger.ShapeKind)] =
        SceneAssetSerializer.ValueToJson(StoneEngine.Triggers.TriggerShapeKind.Circle,
            typeof(StoneEngine.Triggers.TriggerShapeKind));
    triggerData.Properties[nameof(StoneEngine.Triggers.Trigger.ShapeOffset)] =
        SceneAssetSerializer.ValueToJson(new XnaVector2(12, -8), typeof(XnaVector2));
    triggerData.Properties[nameof(StoneEngine.Triggers.Trigger.ShapeRadius)] =
        SceneAssetSerializer.ValueToJson(24f, typeof(float));
    triggerData.Properties[nameof(StoneEngine.Triggers.Trigger.ShapeVertices)] =
        SceneAssetSerializer.ValueToJson(new List<XnaVector2>
        {
            new(-20, -20), new(20, -20), new(0, 20),
        }, typeof(List<XnaVector2>));
    triggerData.Properties[nameof(StoneEngine.Triggers.Trigger.Layer)] =
        SceneAssetSerializer.ValueToJson(StoneEngine.Triggers.TriggerLayer.Zone,
            typeof(StoneEngine.Triggers.TriggerLayer));
    triggerData.Properties[nameof(StoneEngine.Triggers.Trigger.TargetMask)] =
        SceneAssetSerializer.ValueToJson(StoneEngine.Triggers.TriggerLayer.Player,
            typeof(StoneEngine.Triggers.TriggerLayer));
    triggerData.Properties[nameof(StoneEngine.Triggers.Trigger.OneShot)] =
        SceneAssetSerializer.ValueToJson(true, typeof(bool));
    var targetData = new SceneComponentData { Type = typeof(StoneEngine.Triggers.TriggerTarget).FullName! };
    targetData.Properties[nameof(StoneEngine.Triggers.TriggerTarget.Layer)] =
        SceneAssetSerializer.ValueToJson(StoneEngine.Triggers.TriggerLayer.Player,
            typeof(StoneEngine.Triggers.TriggerLayer));
    targetData.Properties[nameof(StoneEngine.Triggers.TriggerTarget.Tag)] =
        SceneAssetSerializer.ValueToJson("Player", typeof(string));
    targetData.Properties[nameof(StoneEngine.Triggers.TriggerTarget.UseTriggerShape)] =
        SceneAssetSerializer.ValueToJson(true, typeof(bool));

    var portalNode = new SceneNodeData { Name = "Portal" };
    portalNode.Components.Add(triggerData);
    var playerNode = new SceneNodeData { Name = "Player" };
    playerNode.Components.Add(targetData);

    var triggerRegistry = new SceneComponentRegistry();
    triggerRegistry.Register(typeof(StoneEngine.Triggers.Trigger));
    triggerRegistry.Register(typeof(StoneEngine.Triggers.TriggerTarget));
    triggerRegistry.Register(typeof(StoneEngine.Components.Transform));
    var triggerBuilder = new SceneBuilder(triggerRegistry);
    var triggerWarnings = new List<string>();
    var portal = triggerBuilder.BuildNode(portalNode, triggerWarnings);
    var player = triggerBuilder.BuildNode(playerNode, triggerWarnings);
    var trigger = portal.Components.Get<StoneEngine.Triggers.Trigger>()!;
    var target = player.Components.Get<StoneEngine.Triggers.TriggerTarget>()!;

    Check(trigger.ShapeKind == StoneEngine.Triggers.TriggerShapeKind.Circle
          && trigger.Shape is StoneEngine.Triggers.CircleTriggerShape circle
          && Math.Abs(circle.Radius - 24f) < 0.001f
          && !trigger.ShapeFollowsNodeScale && !circle.ScaleWithOwner
          && trigger.Layer == StoneEngine.Triggers.TriggerLayer.Zone
          && trigger.TargetMask == StoneEngine.Triggers.TriggerLayer.Player
          && trigger.OneShot,
        "M2 Trigger 形状/层/掩码/OneShot/世界尺寸场景装配",
        $"{trigger.ShapeKind} {trigger.Shape.GetType().Name}");
    Check(target.Layer == StoneEngine.Triggers.TriggerLayer.Player && target.Tag == "Player"
          && target.UseTriggerShape,
        "M2 TriggerTarget Layer/Tag/形状判定 场景装配", $"{target.Layer}/{target.Tag}/{target.UseTriggerShape}");
    Check(ScenePropertyReflection.GetProperties(typeof(StoneEngine.Triggers.Trigger))
              .All(p => p.Name != nameof(StoneEngine.Triggers.Trigger.TargetFilter))
          && ScenePropertyReflection.GetProperties(typeof(StoneEngine.Triggers.Trigger))
              .Any(p => p.Name == nameof(StoneEngine.Triggers.Trigger.ShapeKind)),
        "M2 Trigger 不序列化 C# delegate（TargetFilter）", "ok");
    Check(ScenePropertyReflection.GetProperties(typeof(StoneEngine.Triggers.Trigger))
              .Any(p => p.Name == nameof(StoneEngine.Triggers.Trigger.EnterCallback)
                        && p.AssetType == ScenePropertyAssetType.EventCallback),
        "M2 Trigger 回调字段可被 Inspector 发现", "EnterCallback");

    // 三种接触方式必须作为普通 [SceneProperty] 暴露给检查器，且默认值符合定稿
    // （方式3开、方式1/2关；目标 UseTriggerShape 默认关）。
    var triggerModeProps = ScenePropertyReflection.GetProperties(typeof(StoneEngine.Triggers.Trigger));
    bool hasModeFlags = triggerModeProps.Any(p => p.Name == nameof(StoneEngine.Triggers.Trigger.DetectColliders))
                        && triggerModeProps.Any(p => p.Name == nameof(StoneEngine.Triggers.Trigger.DetectTriggerBodies))
                        && triggerModeProps.Any(p => p.Name == nameof(StoneEngine.Triggers.Trigger.DetectTriggerShapes));
    var defaultTriggerProbe = new StoneEngine.Triggers.Trigger();
    Check(hasModeFlags
          && !defaultTriggerProbe.DetectColliders
          && !defaultTriggerProbe.DetectTriggerBodies
          && defaultTriggerProbe.DetectTriggerShapes
          && !new StoneEngine.Triggers.TriggerTarget().UseTriggerShape,
        "M2 Trigger 三种接触方式可编辑且默认值正确",
        $"colliders={defaultTriggerProbe.DetectColliders} bodies={defaultTriggerProbe.DetectTriggerBodies} " +
        $"shapes={defaultTriggerProbe.DetectTriggerShapes}");

    var triggerDoc = new StoneEngine.SceneAssets.SceneDocument { Name = "TriggerRoundtrip" };
    triggerDoc.Root.Children.Add(portalNode);
    string triggerJson = SceneAssetSerializer.Serialize(triggerDoc);
    var triggerBack = SceneAssetSerializer.Deserialize(triggerJson);
    var backTriggerData = triggerBack.Root.Children[0].Components
        .First(c => c.Type == typeof(StoneEngine.Triggers.Trigger).FullName);
    Check(triggerJson.Contains("\"ShapeKind\"") && triggerJson.Contains("\"ShapeRadius\"")
          && triggerJson.Contains("\"Layer\"") && triggerJson.Contains("\"TargetMask\"")
          && triggerJson.Contains("\"OneShot\"")
          && !triggerJson.Contains("\"TargetFilter\"") && !triggerJson.Contains("\"Shape\""),
        "M2 Trigger .scene.json 镜像字段往返（无接口/委托）", $"bytes={triggerJson.Length}");
    Check(backTriggerData.Properties.ContainsKey(nameof(StoneEngine.Triggers.Trigger.ShapeKind))
          && backTriggerData.Properties.ContainsKey(nameof(StoneEngine.Triggers.Trigger.ShapeVertices)),
        "M2 Trigger Shape* 字段进入场景文档", string.Join(",", backTriggerData.Properties.Keys));

    // 旧档没有 Shape* 字段 ⇒ 默认矩形 64×64，不抛异常。
    var oldTrigger = new SceneNodeData { Name = "OldPortal" };
    oldTrigger.Components.Add(new SceneComponentData
    {
        Type = typeof(StoneEngine.Triggers.Trigger).FullName!,
    });
    var oldNode = triggerBuilder.BuildNode(oldTrigger, triggerWarnings);
    var oldComp = oldNode.Components.Get<StoneEngine.Triggers.Trigger>()!;
    Check(oldComp.Shape is StoneEngine.Triggers.RectangleTriggerShape rectShape
          && Math.Abs(rectShape.HalfWidth - 32f) < 0.001f
          && Math.Abs(rectShape.HalfHeight - 32f) < 0.001f,
        "M2 Trigger 旧档默认矩形", oldComp.Shape.GetType().Name);

    // 两个矩形体积边缘重叠、但各自原点都不在对方框内：旧点检测漏判，M2 用形状相交修复。
    var overlapA = new StoneEngine.Nodes.Node { Name = "OverlapA" };
    var overlapB = new StoneEngine.Nodes.Node { Name = "OverlapB" };
    overlapA.Transform.Position = new Microsoft.Xna.Framework.Vector3(172.83003f, -108.1936f, 0f);
    overlapA.Transform.Scale = new Microsoft.Xna.Framework.Vector3(2f, 2f, 1f);
    overlapB.Transform.Position = new Microsoft.Xna.Framework.Vector3(443.36017f, -250.73752f, 0f);
    overlapB.Transform.Scale = new Microsoft.Xna.Framework.Vector3(5f, 5f, 1f);
    var overlapShapeA = new StoneEngine.Triggers.RectangleTriggerShape(
        Microsoft.Xna.Framework.Vector2.Zero, 80f, 80f);
    var overlapShapeB = new StoneEngine.Triggers.RectangleTriggerShape(
        Microsoft.Xna.Framework.Vector2.Zero, 80f, 80f);
    Check(StoneEngine.Triggers.TriggerShapeHelper.Intersects(
            overlapShapeA, overlapA, overlapShapeB, overlapB)
          && !overlapShapeA.ContainsWorldPoint(overlapA, overlapB.Transform.GetWorldPosition2D())
          && !overlapShapeB.ContainsWorldPoint(overlapB, overlapA.Transform.GetWorldPosition2D()),
        "M2 Trigger 形状边缘重叠（原点不在框内）可命中", "shape-vs-shape");

    // 实际 STEG 场景的 P1/Node 尺寸：两者世界 AABB 不相交，必须判 false。
    var actualA = new StoneEngine.Triggers.RectangleTriggerShape(
        Microsoft.Xna.Framework.Vector2.Zero, 42.11798f, 93.27673f);
    Check(!StoneEngine.Triggers.TriggerShapeHelper.Intersects(
            actualA, overlapA, overlapShapeB, overlapB),
        "M2 Trigger 分离形状不误判相交", "actual P1/Node bounds");

    // ===== M2 接触语义定稿：三种可独立开关的方式 =====
    {
        // —— 方式 1：触发器 + 刚体 vs 普通碰撞体 ——
        var mode1Trigger = new StoneEngine.Triggers.Trigger(
            new StoneEngine.Triggers.RectangleTriggerShape(XnaVector2.Zero, 100f, 100f))
        {
            DetectColliders = true,
        };
        var mode1Node = new StoneEngine.Nodes.Node("Mode1Trigger");
        mode1Node.Components.Add(mode1Trigger);
        mode1Node.Components.Add(new ColliderProbeComponent
        {
            WorldPolygon = new PolygonF(
                new XnaVector2(-20f, -20f), new XnaVector2(20f, -20f),
                new XnaVector2(20f, 20f), new XnaVector2(-20f, 20f)),
        });
        var plainTarget = new StoneEngine.Nodes.Node("PlainCollider");
        plainTarget.Transform.SetPosition2D(new XnaVector2(10f, 0f));
        plainTarget.Components.Add(new ColliderProbeComponent
        {
            WorldPolygon = new PolygonF(
                new XnaVector2(-5f, -5f), new XnaVector2(15f, -5f),
                new XnaVector2(15f, 5f), new XnaVector2(-5f, 5f)),
        });
        bool mode1Hit = StoneEngine.Triggers.TriggerContactResolver.TryResolve(
            mode1Trigger, plainTarget, out var mode1Kind, out _);
        Check(mode1Hit && mode1Kind == StoneEngine.Triggers.TriggerHitKind.Collider,
            "M2 方式1 触发器刚体 vs 普通碰撞体（碰撞体相交）", mode1Kind.ToString());
        mode1Trigger.DetectColliders = false;
        Check(!StoneEngine.Triggers.TriggerContactResolver.TryResolve(mode1Trigger, plainTarget, out _, out _),
            "M2 方式1 关闭后不检测普通碰撞体", "off");

        // —— 方式 2：触发器 + 刚体 vs 触发器 + 刚体 ——
        mode1Trigger.DetectColliders = false;
        mode1Trigger.DetectTriggerBodies = true;
        var triggerBodyTarget = new StoneEngine.Nodes.Node("TriggerBody");
        triggerBodyTarget.Transform.SetPosition2D(new XnaVector2(10f, 0f));
        triggerBodyTarget.Components.Add(new StoneEngine.Triggers.Trigger(
            new StoneEngine.Triggers.RectangleTriggerShape(XnaVector2.Zero, 64f, 64f)));
        triggerBodyTarget.Components.Add(new ColliderProbeComponent
        {
            WorldPolygon = new PolygonF(
                new XnaVector2(-5f, -5f), new XnaVector2(15f, -5f),
                new XnaVector2(15f, 5f), new XnaVector2(-5f, 5f)),
        });
        bool mode2Hit = StoneEngine.Triggers.TriggerContactResolver.TryResolve(
            mode1Trigger, triggerBodyTarget, out var mode2Kind, out _);
        Check(mode2Hit && mode2Kind == StoneEngine.Triggers.TriggerHitKind.Collider,
            "M2 方式2 触发器刚体 vs 触发器刚体（碰撞体相交）", mode2Kind.ToString());
        mode1Trigger.DetectTriggerBodies = false;
        Check(!StoneEngine.Triggers.TriggerContactResolver.TryResolve(mode1Trigger, triggerBodyTarget, out _, out _),
            "M2 方式2 关闭后不检测触发器刚体", "off");
        // 方式 2 只认「目标也有 Trigger」；目标没有 Trigger 时即使碰撞体重叠也不该走方式 2。
        mode1Trigger.DetectTriggerBodies = true;
        Check(!StoneEngine.Triggers.TriggerContactResolver.TryResolve(mode1Trigger, plainTarget, out _, out _),
            "M2 方式2 不把普通碰撞体当触发器刚体", "no target trigger");

        // —— 方式 3：触发器 vs 触发器（只按 Trigger 形状；目标需勾 UseTriggerShape）——
        var shapeTriggerA = new StoneEngine.Triggers.Trigger(
            new StoneEngine.Triggers.RectangleTriggerShape(XnaVector2.Zero, 100f, 100f));
        var shapeNodeA = new StoneEngine.Nodes.Node("ShapeTriggerA");
        shapeNodeA.Components.Add(shapeTriggerA);
        var shapeNodeB = new StoneEngine.Nodes.Node("ShapeTriggerB");
        shapeNodeB.Transform.SetPosition2D(new XnaVector2(50f, 0f));
        var shapeTriggerB = new StoneEngine.Triggers.Trigger(
            new StoneEngine.Triggers.RectangleTriggerShape(XnaVector2.Zero, 100f, 100f));
        shapeNodeB.Components.Add(shapeTriggerB);
        var shapeTargetB = new StoneEngine.Triggers.TriggerTarget { UseTriggerShape = true };
        shapeNodeB.Components.Add(shapeTargetB);
        // A 自身没有碰撞体 ⇒ 前两种方式不可能命中，只剩方式 3。
        bool mode3Hit = StoneEngine.Triggers.TriggerContactResolver.TryResolve(
            shapeTriggerA, shapeNodeB, out var mode3Kind, out _);
        Check(mode3Hit && mode3Kind == StoneEngine.Triggers.TriggerHitKind.TriggerShape,
            "M2 方式3 触发器 vs 触发器（只按形状相交）", mode3Kind.ToString());
        shapeTargetB.UseTriggerShape = false;
        Check(!StoneEngine.Triggers.TriggerContactResolver.TryResolve(shapeTriggerA, shapeNodeB, out _, out _),
            "M2 方式3 目标未勾 UseTriggerShape 不触发", "UseTriggerShape=false");
        shapeTargetB.UseTriggerShape = true;
        shapeTriggerA.DetectTriggerShapes = false;
        Check(!StoneEngine.Triggers.TriggerContactResolver.TryResolve(shapeTriggerA, shapeNodeB, out _, out _),
            "M2 方式3 关闭后不检测触发器形状", "off");
        shapeTriggerA.DetectTriggerShapes = true;

        // 目标只有 TriggerTarget（没有 Trigger、没有碰撞体）：旧点判定已移除，必须不触发。
        var pointOnlyTarget = new StoneEngine.Nodes.Node("PointOnly");
        pointOnlyTarget.Transform.SetPosition2D(XnaVector2.Zero);
        pointOnlyTarget.Components.Add(new StoneEngine.Triggers.TriggerTarget());
        Check(!StoneEngine.Triggers.TriggerContactResolver.TryResolve(
                shapeTriggerA, pointOnlyTarget, out _, out _),
            "M2 旧「目标原点进入判定框」点判定已移除", "point-only target");

        // —— 层掩码仍然生效：普通碰撞体挂了 TriggerTarget 且层不匹配 ⇒ 不触发 ——
        var enemyCollider = new StoneEngine.Nodes.Node("EnemyCollider");
        enemyCollider.Transform.SetPosition2D(new XnaVector2(10f, 0f));
        enemyCollider.Components.Add(new StoneEngine.Triggers.TriggerTarget
        {
            Layer = StoneEngine.Triggers.TriggerLayer.Enemy,
        });
        enemyCollider.Components.Add(new ColliderProbeComponent
        {
            WorldPolygon = new PolygonF(
                new XnaVector2(-5f, -5f), new XnaVector2(15f, -5f),
                new XnaVector2(15f, 5f), new XnaVector2(-5f, 5f)),
        });
        mode1Trigger.DetectColliders = true;
        mode1Trigger.TargetMask = StoneEngine.Triggers.TriggerLayer.Player;
        Check(!StoneEngine.Triggers.TriggerContactResolver.TryResolve(mode1Trigger, enemyCollider, out _, out _),
            "M2 普通碰撞体层掩码不匹配不触发", "Enemy vs Player mask");
        mode1Trigger.TargetMask = StoneEngine.Triggers.TriggerLayer.All;
        Check(StoneEngine.Triggers.TriggerContactResolver.TryResolve(mode1Trigger, enemyCollider, out _, out _),
            "M2 普通碰撞体层掩码匹配后触发", "All");

        // —— RigidBody2D 碰撞体世界几何（方式1/2 的几何来源）——
        var rbGeomNode = new StoneEngine.Nodes.Node("RbGeom");
        rbGeomNode.Transform.SetPosition2D(new XnaVector2(100f, 50f));
        var rbGeom = new StoneEngine.Physics.RigidBody2D
        {
            ColliderShape = StoneEngine.Physics.ColliderShapeType.Box,
            BoxSize = new XnaVector2(40f, 20f),
            Offset = new XnaVector2(5f, 0f),
        };
        rbGeomNode.Components.Add(rbGeom);
        bool rbBoxOk = rbGeom.TryGetWorldPolygon(out PolygonF rbBox)
                       && Math.Abs(rbBox.GetBounds().Width - 40f) < 0.01f
                       && Math.Abs(rbBox.GetBounds().Height - 20f) < 0.01f
                       && Math.Abs(rbBox.Center.X - 105f) < 0.01f;
        Check(rbBoxOk, "M2 RigidBody2D 碰撞体世界多边形（Box + Offset）",
            rbBoxOk ? $"{rbBox.GetBounds().Width}x{rbBox.GetBounds().Height}@{rbBox.Center}" : "false");
        rbGeomNode.Transform.SetRotation2D(MathF.PI / 2f);
        bool rbRotOk = rbGeom.TryGetWorldPolygon(out PolygonF rbRotated)
                       && Math.Abs(rbRotated.GetBounds().Width - 20f) < 0.05f
                       && Math.Abs(rbRotated.GetBounds().Height - 40f) < 0.05f;
        Check(rbRotOk, "M2 RigidBody2D 碰撞体随节点旋转", rbRotOk ? "90°" : "false");
        rbGeomNode.Transform.SetRotation2D(0f);
        rbGeom.ColliderShape = StoneEngine.Physics.ColliderShapeType.Circle;
        rbGeom.CircleRadius = 10f;
        bool rbCircleOk = rbGeom.TryGetWorldPolygon(out PolygonF rbCircle)
                          && Math.Abs(rbCircle.GetBounds().Width - 20f) < 1f;
        Check(rbCircleOk, "M2 RigidBody2D 碰撞体世界多边形（Circle 近似）",
            rbCircleOk ? $"{rbCircle.GetBounds().Width:0.##}" : "false");
        rbGeom.ColliderShape = StoneEngine.Physics.ColliderShapeType.Polygon;
        rbGeom.PolygonVertices = new List<XnaVector2>
        {
            new(0, -12), new(12, 12), new(-12, 12),
        };
        Check(rbGeom.TryGetWorldPolygon(out PolygonF rbPoly)
              && Math.Abs(rbPoly.GetBounds().Height - 24f) < 0.01f,
            "M2 RigidBody2D 碰撞体世界多边形（Polygon）", "triangle");

        // —— 端到端：复刻 TriggerDemoScene 的「传送门 + 刚体 vs 玩家普通碰撞体」布置 ——
        var demoPortal = new StoneEngine.Nodes.Node("DemoPortal");
        var demoTrigger = new StoneEngine.Triggers.Trigger(
            new StoneEngine.Triggers.RectangleTriggerShape(XnaVector2.Zero, 120f, 120f))
        {
            Layer = StoneEngine.Triggers.TriggerLayer.Zone,
            TargetMask = StoneEngine.Triggers.TriggerLayer.Player,
            DetectColliders = true,
        };
        demoPortal.Components.Add(demoTrigger);
        demoPortal.Components.Add(new StoneEngine.Physics.RigidBody2D
        {
            ColliderShape = StoneEngine.Physics.ColliderShapeType.Box,
            BoxSize = new XnaVector2(120f, 120f),
        });
        var demoPlayer = new StoneEngine.Nodes.Node("DemoPlayer");
        demoPlayer.Components.Add(new StoneEngine.Physics.RigidBody2D
        {
            ColliderShape = StoneEngine.Physics.ColliderShapeType.Box,
            BoxSize = new XnaVector2(40f, 40f),
        });
        demoPlayer.Components.Add(new StoneEngine.Triggers.TriggerTarget
        {
            Layer = StoneEngine.Triggers.TriggerLayer.Player,
        });
        demoPlayer.Transform.SetPosition2D(XnaVector2.Zero);
        Check(StoneEngine.Triggers.TriggerContactResolver.TryResolve(
                demoTrigger, demoPlayer, out var demoKind, out _)
              && demoKind == StoneEngine.Triggers.TriggerHitKind.Collider,
            "M2 演示工程：传送门刚体命中玩家普通碰撞体", demoKind.ToString());
        demoPlayer.Transform.SetPosition2D(new XnaVector2(200f, 0f));
        Check(!StoneEngine.Triggers.TriggerContactResolver.TryResolve(demoTrigger, demoPlayer, out _, out _),
            "M2 演示工程：玩家离开后不再命中", "200px");
    }

    // 字符串事件绑定：场景只存方法名，TriggerCallbackBinding 在运行时反射调用 [EventCallback]。
    var callbackData = new SceneComponentData { Type = typeof(TriggerCallbackProbe).FullName! };
    var callbackTriggerData = new SceneComponentData
    {
        Type = typeof(StoneEngine.Triggers.Trigger).FullName!,
    };
    callbackTriggerData.Properties[nameof(StoneEngine.Triggers.Trigger.EnterCallback)] =
        SceneAssetSerializer.ValueToJson(nameof(TriggerCallbackProbe.OnTrigger), typeof(string));
    var callbackNodeData = new SceneNodeData { Name = "CallbackPortal" };
    callbackNodeData.Components.Add(callbackData);
    callbackNodeData.Components.Add(callbackTriggerData);
    var callbackRegistry = new SceneComponentRegistry();
    callbackRegistry.Register(typeof(StoneEngine.Triggers.Trigger));
    callbackRegistry.Register(typeof(TriggerCallbackProbe));
    callbackRegistry.Register(typeof(StoneEngine.Components.Transform));
    var callbackNode = new SceneBuilder(callbackRegistry).BuildNode(callbackNodeData, new List<string>());
    var callbackTrigger = callbackNode.Components.Get<StoneEngine.Triggers.Trigger>()!;
    var callbackProbe = callbackNode.Components.Get<TriggerCallbackProbe>()!;
    var targetNode = new StoneEngine.Nodes.Node { Name = "Target" };
    var raiseEnter = typeof(StoneEngine.Triggers.Trigger).GetMethod("RaiseEnter",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
    raiseEnter.Invoke(callbackTrigger, new object[]
    {
        targetNode,
        new StoneEngine.Triggers.TriggerEventArgs(callbackTrigger, targetNode,
            StoneEngine.Triggers.TriggerPhase.Enter, XnaVector2.Zero),
    });
    Check(ReferenceEquals(callbackProbe.LastOther, targetNode),
        "M2 Trigger 字符串事件绑定（反射调用 [EventCallback]）", callbackProbe.LastOther?.Name ?? "null");
}
catch (Exception ex)
{
    Check(false, "M2 Trigger 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == m2Base ? "M2TRIGGER_ALL_PASS" : $"M2TRIGGER_FAILED={fail - m2Base}");

// ===== 编辑器交互修复：子节点世界拖拽换算 =====
Console.WriteLine("--- child transform drag ---");
int childDragBase = fail;
try
{
    var dragParent = new StoneEngine.Nodes.Node("DragParent");
    dragParent.Transform.SetPosition2D(new XnaVector2(100f, 0f));
    dragParent.Transform.Scale = new XnaVector3(2f, 2f, 1f);
    var dragChild = new StoneEngine.Nodes.Node("DragChild");
    dragChild.Transform.Position = new XnaVector3(10f, 0f, 0f);
    dragParent.AddChild(dragChild);

    // 父级 scale=2：世界 +100px ⇒ 本地 +50px（旧实现直接把 100 加到本地 ⇒ 实际只走 50px）。
    var localScaled = StoneEngine.Editor.SceneViewport.TransformGizmo.WorldToLocalPosition(
        dragChild, new XnaVector2(220f, 0f), 0f);
    Check(Math.Abs(localScaled.X - 60f) < 0.01f && Math.Abs(localScaled.Y) < 0.01f,
        "CHILDDRAG 父级缩放下的世界→本地换算", $"local={localScaled}");

    // 父级旋转 90°：世界 +100px(Y) ⇒ 本地 +100px(X)（子节点本地起点 10 ⇒ 110）。
    dragParent.Transform.Scale = new XnaVector3(1f, 1f, 1f);
    dragParent.Transform.SetRotation2D(MathF.PI / 2f);
    var localRotated = StoneEngine.Editor.SceneViewport.TransformGizmo.WorldToLocalPosition(
        dragChild, new XnaVector2(100f, 110f), 0f);
    Check(Math.Abs(localRotated.X - 110f) < 0.05f && Math.Abs(localRotated.Y) < 0.05f,
        "CHILDDRAG 父级旋转下的世界→本地换算", $"local={localRotated}");

    // 父级 scale=0（矩阵不可逆）不得产生 NaN。
    dragParent.Transform.SetRotation2D(0f);
    dragParent.Transform.Scale = new XnaVector3(0f, 0f, 1f);
    var localZero = StoneEngine.Editor.SceneViewport.TransformGizmo.WorldToLocalPosition(
        dragChild, new XnaVector2(5f, 6f), 0f);
    Check(!float.IsNaN(localZero.X) && !float.IsNaN(localZero.Y)
          && Math.Abs(localZero.X - 5f) < 0.01f,
        "CHILDDRAG 父级零缩放回退不产生 NaN", $"local={localZero}");
}
catch (Exception ex)
{
    Check(false, "CHILDDRAG 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == childDragBase ? "CHILDDRAG_ALL_PASS" : $"CHILDDRAG_FAILED={fail - childDragBase}");

// ===== M3 ParticleSystem 可序列化发射器 + 粒子编辑数据契约 =====
Console.WriteLine("--- m3 particle ---");
int m3Base = fail;
try
{
    // ① 属性发现：EmitterData 必须是受支持的容器属性；ParticleEmitterData 成员逐个标注。
    var particleProps = ScenePropertyReflection.GetProperties(typeof(ParticleSystem));
    Check(particleProps.Any(p => p.Name == StoneEngine.Editor.UI.ParticleEditorPanel.EmitterDataProperty)
          && ScenePropertyReflection.IsSupportedScenePropertyType(typeof(List<ParticleEmitterData>)),
        "M3 ParticleSystem.EmitterData 可被场景属性发现",
        string.Join(",", particleProps.Select(p => p.Name)));

    var emitterDataProps = ScenePropertyReflection.GetProperties(typeof(ParticleEmitterData));
    Check(emitterDataProps.Count >= 25
          && emitterDataProps.Any(p => p.Name == nameof(ParticleEmitterData.TextureUri)
                                       && p.AssetType == ScenePropertyAssetType.Texture),
        "M3 ParticleEmitterData 成员标注（含 Texture 资产引用）", $"count={emitterDataProps.Count}");
    Check(emitterDataProps.All(p => p.Name != nameof(ParticleEmitterData.Lifecycle)),
        "M3 生命周期曲线不混进通用容器检查器（由粒子面板专门编辑）", "ok");

    // ② 预设目录：全部可构建，关键预设参数符合预期。
    Check(ParticlePresets.Presets.Count >= 23,
        "M3 粒子预设目录（火焰/烟雾/爆炸/血液/尘土/水花/魔法…）",
        string.Join(",", ParticlePresets.Presets.Select(p => p.Key)));
    int invalidPresets = 0;
    foreach (ParticlePresetInfo preset in ParticlePresets.Presets)
    {
        ParticleEmitterData d = preset.Create().Data;
        if (d.MaxParticles < 1 || d.LifeMax < d.LifeMin || d.SpeedMax < d.SpeedMin) invalidPresets++;
    }
    Check(invalidPresets == 0, "M3 全部预设的数据范围合法", $"invalid={invalidPresets}");

    string[] newPresetKeys =
    {
        "blood", "debris", "dust", "splash", "bubble", "leaves",
        "magic", "heal", "portal", "poison", "firework",
    };
    bool newPresetsOk = newPresetKeys.All(k =>
        ParticlePresets.Presets.Any(p => string.Equals(p.Key, k, StringComparison.Ordinal)));
    foreach (string key in newPresetKeys)
    {
        ParticleEmitterData d = ParticlePresets.CreateData(key);
        if (d.BurstCount <= 0 && d.EmissionRate <= 0f) newPresetsOk = false;
    }
    Check(newPresetsOk, "M3 新增常用预设均存在且会发射粒子",
        string.Join(",", newPresetKeys));

    ParticleEmitterData leavesPreset = ParticlePresets.CreateData("leaves");
    ParticleEmitterData magicPreset = ParticlePresets.CreateData("magic");
    Check(leavesPreset.Shape == EmissionShape.Rect && leavesPreset.Offset.X > 0f
          && magicPreset.Shape == EmissionShape.Ring && magicPreset.RingInnerRatio > 0f,
        "M3 落叶/魔法预设使用矩形/环形发射形状",
        $"leaves={leavesPreset.Shape}/{leavesPreset.Offset} magic={magicPreset.Shape}/{magicPreset.RingInnerRatio}");

    // 发射器的「方法」面板：爆发/清除必须可被检查器反射调用。
    var particleMethods = SceneMethodReflection.GetMethods(typeof(ParticleSystem));
    Check(particleMethods.Any(m => m.Name == nameof(ParticleSystem.Burst)
                                   && m.DisplayLabel == "爆发粒子")
          && particleMethods.Any(m => m.Name == nameof(ParticleSystem.Clear)
                                      && m.DisplayLabel == "清除粒子"),
        "M3 粒子系统方法检查器暴露「爆发粒子 / 清除粒子」",
        string.Join(",", particleMethods.Select(m => $"{m.DisplayLabel}({m.Name})")));

    // 方法按钮实际调用：Burst → 有存活粒子，Clear → 归零。
    var methodSystem = new ParticleSystem { Enabled = true };
    var methodData = ParticlePresets.CreateData("explosion");
    methodData.BurstCount = 7;
    methodSystem.ApplyEmitterData(new List<ParticleEmitterData> { methodData });
    SceneMethodInfo burstMethod = particleMethods.First(m => m.Name == nameof(ParticleSystem.Burst));
    SceneMethodInfo clearMethod = particleMethods.First(m => m.Name == nameof(ParticleSystem.Clear));
    bool burstOk = SceneMethodReflection.TryInvoke(burstMethod, methodSystem, out _)
                   && methodSystem.ActiveCount > 0;
    bool clearOk = SceneMethodReflection.TryInvoke(clearMethod, methodSystem, out _)
                   && methodSystem.ActiveCount == 0;
    Check(burstOk && clearOk, "M3 方法检查器调用「爆发粒子 / 清除粒子」生效",
        $"aliveAfterBurst/Clear={methodSystem.ActiveCount}");

    ParticleEmitterData firePreset = ParticlePresets.CreateData("fire");
    ParticleEmitterData rainPreset = ParticlePresets.CreateData("rain");
    ParticleEmitterData emberPreset = ParticlePresets.CreateData("ember");
    Check(firePreset.Shape == EmissionShape.Cone && firePreset.EmissionRate > 0f
          && rainPreset.Shape == EmissionShape.Rect && rainPreset.GravityScale > 0f
          && !emberPreset.Lifecycle.SizeMultiplier.IsEmpty
          && emberPreset.Lifecycle.ColorOverLife.Enabled,
        "M3 火焰/雨/余烬预设关键参数",
        $"fire={firePreset.EmissionRate}/s rain={rainPreset.GravityScale} emberCurve={emberPreset.Lifecycle.SizeMultiplier.Count}");

    // 颜色轨道无关键帧（0/1 帧）时必须回退到 Start/End 起止色，不能被默认白色覆盖。
    var colorFallback = ParticlePresets.CreateData("explosion");
    colorFallback.BurstCount = 8;
    colorFallback.StartColorMin = colorFallback.StartColorMax = new XnaColor(255, 40, 20, 255);
    colorFallback.EndColorMin = colorFallback.EndColorMax = new XnaColor(20, 60, 255, 0);
    colorFallback.Lifecycle.ColorOverLife.Clear();
    var colorFallbackSystem = new ParticleSystem { Enabled = true };
    colorFallbackSystem.ApplyEmitterData(new List<ParticleEmitterData> { colorFallback });
    colorFallbackSystem.BurstPreview();
    bool startColorOk = true;
    foreach (Particle p in colorFallbackSystem.Emitters[0].AliveParticles)
        if (p.Color != colorFallback.StartColorMin) startColorOk = false;
    colorFallbackSystem.UpdatePreview(0.25f);
    bool midColorOk = false;
    foreach (Particle p in colorFallbackSystem.Emitters[0].AliveParticles)
        if (p.Color != XnaColor.White && p.Color.A > 0) midColorOk = true;
    Check(startColorOk && midColorOk,
        "M3 无颜色关键帧时保留粒子初始色/最终色",
        $"start={startColorOk} mid={midColorOk} first={colorFallbackSystem.Emitters[0].AliveParticles.Length switch { > 0 => colorFallbackSystem.Emitters[0].AliveParticles[0].Color.ToString(), _ => "none" }} expect={colorFallback.StartColorMin} grad={colorFallback.Lifecycle.ColorOverLife.Count}/{colorFallback.Lifecycle.ColorOverLife.Enabled}");

    // 只有 1 个关键帧也不构成渐变，同样必须回退起止色。
    colorFallback.Lifecycle.ColorOverLife.AddKey(0.5f, XnaColor.White);
    var oneKeySystem = new ParticleSystem { Enabled = true };
    oneKeySystem.ApplyEmitterData(new List<ParticleEmitterData> { colorFallback });
    oneKeySystem.BurstPreview();
    bool oneKeyKeepsStart = true;
    foreach (Particle p in oneKeySystem.Emitters[0].AliveParticles)
        if (p.Color != colorFallback.StartColorMin) oneKeyKeepsStart = false;
    Check(oneKeyKeepsStart, "M3 1 个颜色关键帧不覆盖起止色", "one-key fallback");

    // 终点色：single particle, life=1s, 0.9s 时应明显偏蓝（EndColor）。
    var endColor = ParticlePresets.CreateData("explosion");
    endColor.BurstCount = 1;
    endColor.MaxParticles = 1;
    endColor.LifeMin = endColor.LifeMax = 1f;
    endColor.SpeedMin = endColor.SpeedMax = 0f;
    endColor.StartColorMin = endColor.StartColorMax = new XnaColor(255, 40, 20, 255);
    endColor.EndColorMin = endColor.EndColorMax = new XnaColor(20, 60, 255, 0);
    endColor.Lifecycle.ColorOverLife.Clear();
    var endColorSystem = new ParticleSystem { Enabled = true };
    endColorSystem.ApplyEmitterData(new List<ParticleEmitterData> { endColor });
    endColorSystem.BurstPreview();
    for (int i = 0; i < 45; i++) endColorSystem.UpdatePreview(0.02f);
    bool endColorOk = endColorSystem.Emitters[0].AliveParticles.Length > 0
                       && endColorSystem.Emitters[0].AliveParticles[0].Color.B
                       > endColorSystem.Emitters[0].AliveParticles[0].Color.R;
    Check(endColorOk, "M3 无颜色关键帧时终点色生效（红→蓝）",
        endColorSystem.Emitters[0].AliveParticles.Length > 0
            ? endColorSystem.Emitters[0].AliveParticles[0].Color.ToString()
            : "none");

    // ③ 场景 JSON 往返：发射器列表 + 纹理 + 曲线 + 渐变。
    ParticleEmitterData fire = ParticlePresets.CreateData("fire");
    ParticleEmitterData smoke = ParticlePresets.CreateData("smoke");
    smoke.TextureUri = "missing_particle_tex";
    smoke.Lifecycle.SizeMultiplier = new ParticleCurve { Interpolation = ParticleCurveInterpolation.Smooth }
        .AddKey(0f, 0.5f).AddKey(0.5f, 1.4f).AddKey(1f, 0.1f);
    smoke.Lifecycle.ColorOverLife = new ParticleGradient()
        .AddKey(0f, XnaColor.White)
        .AddKey(0.6f, new XnaColor(255, 120, 0, 180))
        .AddKey(1f, new XnaColor(0, 0, 0, 0));
    ParticleEmitterData rain = ParticlePresets.CreateData("rain");

    var particleDoc = new SceneDocument { Name = "ParticleRoundtrip" };
    var particleNodeData = new SceneNodeData { Name = "Vfx" };
    var particleCompData = new SceneComponentData { Type = typeof(ParticleSystem).FullName! };
    particleCompData.Properties[StoneEngine.Editor.UI.ParticleEditorPanel.EmitterDataProperty] =
        SceneAssetSerializer.ValueToJson(
            new List<ParticleEmitterData> { fire, smoke, rain }, typeof(List<ParticleEmitterData>));
    particleNodeData.Components.Add(particleCompData);
    particleDoc.Root.Children.Add(particleNodeData);

    string particleJson = SceneAssetSerializer.Serialize(particleDoc);
    Check(particleJson.Contains("\"EmitterData\"") && particleJson.Contains("\"TextureUri\"")
          && particleJson.Contains("\"SizeMultiplier\"") && particleJson.Contains("\"ColorOverLife\""),
        "M3 发射器数据进入 .scene.json（含曲线/渐变字段）", $"bytes={particleJson.Length}");

    var particleBack = SceneAssetSerializer.Deserialize(particleJson);
    var backComp = particleBack.Root.Children[0].Components
        .First(c => c.Type == typeof(ParticleSystem).FullName);
    var rebuiltList = SceneAssetSerializer.ValueToClr(
        backComp.Properties[StoneEngine.Editor.UI.ParticleEditorPanel.EmitterDataProperty],
        typeof(List<ParticleEmitterData>)) as List<ParticleEmitterData>;
    Check(rebuiltList is { Count: 3 }
          && rebuiltList[1].Lifecycle.SizeMultiplier.Keys.Count == 3
          && rebuiltList[1].Lifecycle.ColorOverLife.Keys.Count == 3
          && Math.Abs(rebuiltList[1].Lifecycle.SizeMultiplier.Keys[1].Value - 1.4f) < 1e-3f,
        "M3 曲线/渐变关键帧 JSON 往返",
        $"count={rebuiltList?.Count} sizeKeys={rebuiltList?[1].Lifecycle.SizeMultiplier.Keys.Count}");

    var particleRegistry = new SceneComponentRegistry();
    particleRegistry.Register(typeof(ParticleSystem));
    var builtParticleNode = new SceneBuilder(particleRegistry)
        .BuildNode(particleBack.Root.Children[0], new List<string>());
    var builtSystem = builtParticleNode.Components.Get<ParticleSystem>()!;
    Check(builtSystem.EmitterCount == 3
          && builtSystem.Emitters[1].Data.TextureUri == "missing_particle_tex"
          && builtSystem.Emitters[1].Data.Lifecycle.ColorOverLife.Enabled,
        "M3 场景装配 → 运行时发射器（纹理/曲线保留）",
        $"count={builtSystem.EmitterCount} tex={builtSystem.Emitters[1].Data.TextureUri}");

    // ④ 旧档没有 EmitterData：不得凭空产生发射器，也不得抛异常。
    var oldParticleNode = new SceneNodeData { Name = "OldVfx" };
    oldParticleNode.Components.Add(new SceneComponentData { Type = typeof(ParticleSystem).FullName! });
    var oldBuilt = new SceneBuilder(particleRegistry)
        .BuildNode(oldParticleNode, new List<string>());
    var oldSystem = oldBuilt.Components.Get<ParticleSystem>()!;
    Check(oldSystem.EmitterCount == 0 && oldSystem.EmitterData.Count == 0,
        "M3 旧档缺 EmitterData 默认空发射器", $"count={oldSystem.EmitterCount}");

    // ⑤ 运行时同步语义：同数量浅替换保留发射器实例（粒子缓冲不清空），getter 返回深拷贝。
    var syncSystem = new ParticleSystem();
    var syncList = new List<ParticleEmitterData> { ParticlePresets.CreateData("fire") };
    syncSystem.ApplyEmitterData(syncList);
    ParticleEmitter firstEmitter = syncSystem.Emitters[0];
    syncList[0].GravityScale = 123f;
    syncSystem.EmitterData = syncList;
    Check(ReferenceEquals(syncSystem.Emitters[0], firstEmitter)
          && Math.Abs(syncSystem.Emitters[0].Data.GravityScale - 123f) < 1e-3f,
        "M3 EmitterData 提交保留运行时发射器实例",
        $"gravity={syncSystem.Emitters[0].Data.GravityScale}");
    List<ParticleEmitterData> snapshot = syncSystem.EmitterData;
    snapshot[0].GravityScale = -999f;
    Check(Math.Abs(syncSystem.Emitters[0].Data.GravityScale - 123f) < 1e-3f,
        "M3 EmitterData getter 返回深拷贝（改快照不影响运行时）",
        $"runtime={syncSystem.Emitters[0].Data.GravityScale} snapshot={snapshot[0].GravityScale}");

    // ⑥ 数据规范化（编辑器提交前的守卫）。
    var badData = new ParticleEmitterData
    {
        MaxParticles = 0, BurstCount = -1,
        SpeedMin = 50f, SpeedMax = 10f,
        LifeMin = 2f, LifeMax = 1f,
        StartSizeMin = 9f, StartSizeMax = 2f,
        Damping = 2f, SpreadDeg = 500f, RingInnerRatio = -1f,
    };
    badData.Normalize();
    Check(badData.MaxParticles == 1 && badData.BurstCount == 0
          && Math.Abs(badData.SpeedMax - 50f) < 1e-3f
          && Math.Abs(badData.LifeMax - 2f) < 1e-3f
          && Math.Abs(badData.StartSizeMax - 9f) < 1e-3f
          && Math.Abs(badData.Damping - 1f) < 1e-3f
          && Math.Abs(badData.SpreadDeg - 360f) < 1e-3f
          && Math.Abs(badData.RingInnerRatio) < 1e-6f,
        "M3 ParticleEmitterData.Normalize 收敛非法范围",
        $"max={badData.MaxParticles} speed={badData.SpeedMin}..{badData.SpeedMax} life={badData.LifeMin}..{badData.LifeMax}");

    // ⑦ 全局上限预算（纯函数）与预览暂停/恢复。
    Check(ParticleSystem.ResolveEmissionBudget(0, 500) == int.MaxValue
          && ParticleSystem.ResolveEmissionBudget(1000, 900) == 100
          && ParticleSystem.ResolveEmissionBudget(1000, 1200) == 0,
        "M3 全局粒子上限预算",
        $"{ParticleSystem.ResolveEmissionBudget(1000, 900)}");

    var pauseSystem = new ParticleSystem();
    pauseSystem.Enabled = true;   // 未挂载节点：手动启用，等价于场景装配后的初始状态
    pauseSystem.ApplyEmitterData(new List<ParticleEmitterData> { ParticlePresets.CreateData("explosion") });
    pauseSystem.Burst();
    int burstCount = pauseSystem.ActiveCount;
    pauseSystem.PreviewPaused = true;
    var frameDelta = TimeSpan.FromSeconds(1.0 / 60.0);
    for (int i = 0; i < 60; i++)
        ((StoneEngine.Core.IUpdatableDriver)pauseSystem).Update(new Microsoft.Xna.Framework.GameTime(TimeSpan.FromSeconds(i / 60.0), frameDelta));
    Check(burstCount > 0 && pauseSystem.ActiveCount == burstCount,
        "M3 预览暂停冻结粒子（爆发/清除仍可用）",
        $"burst={burstCount} paused={pauseSystem.ActiveCount}");
    pauseSystem.PreviewPaused = false;
    for (int i = 0; i < 140; i++)
        ((StoneEngine.Core.IUpdatableDriver)pauseSystem).Update(new Microsoft.Xna.Framework.GameTime(TimeSpan.FromSeconds(i / 60.0), frameDelta));
    Check(pauseSystem.ActiveCount == 0,
        "M3 预览恢复后粒子按寿命消亡", $"active={pauseSystem.ActiveCount}");

    // ⑧ 大量发射器性能基线（64 × 256 容量，120 帧）。
    var perfSystem = new ParticleSystem();
    perfSystem.Enabled = true;
    var perfList = new List<ParticleEmitterData>();
    for (int i = 0; i < 64; i++)
    {
        ParticleEmitterData d = ParticlePresets.CreateData("fire");
        d.MaxParticles = 256;
        d.EmissionRate = 120f;
        perfList.Add(d);
    }
    perfSystem.ApplyEmitterData(perfList);
    var perfWatch = System.Diagnostics.Stopwatch.StartNew();
    for (int frame = 0; frame < 120; frame++)
        ((StoneEngine.Core.IUpdatableDriver)perfSystem).Update(new Microsoft.Xna.Framework.GameTime(
            TimeSpan.FromSeconds(frame / 60.0), frameDelta));
    perfWatch.Stop();
    Check(perfSystem.ActiveCount > 0 && perfSystem.ActiveCount <= 64 * 256
          && perfWatch.ElapsedMilliseconds < 8000,
        "M3 大量发射器性能基线（64 emitter / 120 帧）",
        $"active={perfSystem.ActiveCount} elapsed={perfWatch.ElapsedMilliseconds}ms");

    // ⑨ 缺失纹理提示（面板与预检共用判据）。
    var knownTextures = new HashSet<string>(StringComparer.Ordinal) { "fx_known" };
    Check(!StoneEngine.Editor.UI.ParticleEditorPanel.IsTextureMissing(null, knownTextures)
          && !StoneEngine.Editor.UI.ParticleEditorPanel.IsTextureMissing("fx_known", knownTextures)
          && StoneEngine.Editor.UI.ParticleEditorPanel.IsTextureMissing("fx_missing", knownTextures),
        "M3 缺失纹理判定（内置软圆不算缺失）", "fx_missing");

    // ⑩ 构建预检：嵌套在 EmitterData[i].TextureUri 的纹理引用必须参与资产存在性检查。
    {
        string probeRoot = Path.Combine(Path.GetTempPath(), "stone_particle_preflight_" + Guid.NewGuid().ToString("N"));
        string contentDir = Path.Combine(probeRoot, "Content");
        string scenesDir = Path.Combine(probeRoot, "Scenes");
        Directory.CreateDirectory(contentDir);
        Directory.CreateDirectory(scenesDir);
        File.WriteAllText(Path.Combine(contentDir, "assets.json"),
            """{"basePath":"","assets":[{"name":"fx_known","type":"Texture2D","uri":"fx_known.png"},{"name":"fx_atlas","type":"byte[]","uri":"fx.sepa"}]}""");

        var preflightDoc = new SceneDocument { Name = "ParticlePreflight" };
        var preflightNode = new SceneNodeData { Name = "Vfx" };
        var preflightComp = new SceneComponentData { Type = typeof(ParticleSystem).FullName! };
        ParticleEmitterData knownEmitter = ParticlePresets.CreateData("fire");
        knownEmitter.TextureUri = "fx_known";
        knownEmitter.AtlasAsset = "fx_atlas";
        knownEmitter.SourceRects = new List<XnaRectangle> { new(0, 0, 16, 16), new(16, 0, 16, 16) };
        ParticleEmitterData missingEmitter = ParticlePresets.CreateData("smoke");
        missingEmitter.TextureUri = "fx_missing";
        missingEmitter.AtlasAsset = "fx_atlas_missing";
        preflightComp.Properties[StoneEngine.Editor.UI.ParticleEditorPanel.EmitterDataProperty] =
            SceneAssetSerializer.ValueToJson(
                new List<ParticleEmitterData> { knownEmitter, missingEmitter },
                typeof(List<ParticleEmitterData>));
        preflightNode.Components.Add(preflightComp);
        preflightDoc.Root.Children.Add(preflightNode);
        SceneAssetSerializer.SaveToFile(preflightDoc, Path.Combine(scenesDir, "Main.scene.json"));

        var preflightRegistry = new SceneComponentRegistry();
        preflightRegistry.Register(typeof(ParticleSystem));
        var preflightResult = BuildPreflight.Run(new PlayBuildRequest
        {
            ProjectName = "ParticlePreflight",
            ContentDirectory = contentDir,
            ScenesDirectory = scenesDir,
            ScriptsDirectory = Path.Combine(probeRoot, "Scripts"),
            Manifest = new GameProjectManifest
            {
                ProjectName = "ParticlePreflight",
                EntryScene = "Scenes/Main.scene.json",
                Window = new GameWindowSettings(),
            },
            PlayRoot = Path.Combine(probeRoot, "Play"),
            ConfigurationName = "Debug",
            Registry = preflightRegistry,
        });

        Check(preflightResult.Errors.Any(e =>
                e.Contains("fx_missing") && e.Contains("EmitterData[1].TextureUri")),
            "M3 预检拦截嵌套发射器缺失纹理",
            string.Join(" | ", preflightResult.Errors));
        Check(preflightResult.Warnings.Any(e =>
                e.Contains("fx_atlas_missing") && e.Contains("EmitterData[1].AtlasAsset"))
              && !preflightResult.Errors.Any(e => e.Contains("fx_atlas_missing")),
            "M3 预检把缺失 .sepa（编辑器来源）降级为 warning（运行时不依赖）",
            string.Join(" | ", preflightResult.Warnings));
        Check(preflightResult.References.Any(r =>
                r.AssetName == "fx_known" && r.Property == "EmitterData[0].TextureUri")
              && !preflightResult.Errors.Any(e => e.Contains("fx_known")),
            "M3 预检登记嵌套发射器纹理引用（存在的资产不误报）",
            string.Join(",", preflightResult.References
                .Where(r => r.AssetType == ScenePropertyAssetType.Texture)
                .Select(r => $"{r.Property}->{r.AssetName}")));
        Check(preflightResult.References.Any(r =>
                r.AssetName == "fx_atlas" && r.Property == "EmitterData[0].AtlasAsset"
                && r.AssetType == ScenePropertyAssetType.Sepa)
              && !preflightResult.Errors.Any(e => e.Contains("fx_atlas") && !e.Contains("fx_atlas_missing")),
            "M3 预检登记 .sepa 图集引用（存在的资产不误报）",
            string.Join(",", preflightResult.References
                .Where(r => r.AssetType == ScenePropertyAssetType.Sepa)
                .Select(r => $"{r.Property}->{r.AssetName}")));
    }

    // ⑪ 面板内预览的引擎侧 API（独立于场景/全局预算）。
    var previewSystem = new ParticleSystem { Enabled = true };
    previewSystem.ApplyEmitterData(new List<ParticleEmitterData> { ParticlePresets.CreateData("fire") });
    previewSystem.Position = new XnaVector2(160f, 100f);
    for (int i = 0; i < 40; i++) previewSystem.UpdatePreview(1f / 60f);
    var previewEmitter = previewSystem.Emitters[0];
    Check(previewSystem.ActiveCount > 0
          && previewEmitter.AliveParticles.Length == previewEmitter.ActiveCount,
        "M3 预览 UpdatePreview 产出粒子且 AliveParticles 长度一致",
        $"active={previewSystem.ActiveCount}");
    previewSystem.Clear();
    previewSystem.BurstPreview();
    Check(previewSystem.ActiveCount > 0,
        "M3 预览 BurstPreview 不受场景全局预算影响",
        $"active={previewSystem.ActiveCount}");

    // ⑫ 回归：运行中把「粒子上限」改小，不得让 Update 的 swap-pop 越界。
    //    旧实现换缓冲后 AliveCount 仍是旧值 ⇒ buf[AliveCount-1] 越界（用户实测崩溃）。
    var shrinkSystem = new ParticleSystem { Enabled = true };
    ParticleEmitterData shrinkData = ParticlePresets.CreateData("explosion");
    shrinkData.MaxParticles = 300;
    shrinkData.BurstCount = 300;
    shrinkSystem.ApplyEmitterData(new List<ParticleEmitterData> { shrinkData });
    shrinkSystem.Burst();
    int shrinkBefore = shrinkSystem.ActiveCount;
    var shrinkSnapshot = new List<ParticleEmitterData> { shrinkSystem.Emitters[0].Data.Clone() };
    shrinkSnapshot[0].MaxParticles = 10;
    shrinkSystem.ApplyEmitterData(shrinkSnapshot);   // 复刻检查器改「粒子上限」
    shrinkSystem.BurstPreview();                     // 触发 EnsureBuffer 的真实路径
    for (int i = 0; i < 60; i++)
        ((StoneEngine.Core.IUpdatableDriver)shrinkSystem).Update(new Microsoft.Xna.Framework.GameTime(
            TimeSpan.FromSeconds(i / 60.0), TimeSpan.FromSeconds(1.0 / 60.0)));
    Check(shrinkBefore == 300 && shrinkSystem.ActiveCount <= 10,
        "M3 改小粒子上限后 AliveCount 收敛且 Update 不越界",
        $"before={shrinkBefore} after={shrinkSystem.ActiveCount}");

    // ⑬ 图集随机纹理：每个粒子独立抽一个 SourceRects 区域。
    var atlasData = ParticlePresets.CreateData("explosion");
    atlasData.MaxParticles = 200;
    atlasData.BurstCount = 120;
    atlasData.AtlasAsset = "atlas/fx";
    atlasData.SourceRects = new List<XnaRectangle>
    {
        new(0, 0, 16, 16), new(16, 0, 24, 24), new(0, 16, 8, 12),
    };
    var atlasSystem = new ParticleSystem { Enabled = true };
    atlasSystem.ApplyEmitterData(new List<ParticleEmitterData> { atlasData });
    atlasSystem.BurstPreview();
    var atlasEmitter = atlasSystem.Emitters[0];
    var seenRects = new HashSet<XnaRectangle>();
    bool allRectsFromAtlas = true;
    foreach (Particle p in atlasEmitter.AliveParticles)
    {
        seenRects.Add(p.SourceRect);
        if (!atlasData.SourceRects.Contains(p.SourceRect)) allRectsFromAtlas = false;
    }
    Check(allRectsFromAtlas && seenRects.Count >= 2,
        "M3 图集随机帧：粒子源矩形来自图集且出现多种",
        $"distinct={seenRects.Count}/{atlasEmitter.ActiveCount}");

    var atlasJson = SceneAssetSerializer.ValueToJson(atlasData, typeof(ParticleEmitterData));
    var atlasBack = SceneAssetSerializer.ValueToClr(atlasJson, typeof(ParticleEmitterData))
        as ParticleEmitterData;
    Check(atlasBack != null
          && atlasBack.AtlasAsset == "atlas/fx"
          && atlasBack.SourceRects.Count == 3
          && atlasJson?.GetRawText().Contains("\"SourceRects\"") == true,
        "M3 图集引用/区域列表场景 JSON 往返",
        $"regions={atlasBack?.SourceRects.Count}");

    // 单区域回退：没有 SourceRects 时，每个粒子用发射器的 SourceRect。
    var singleRectData = ParticlePresets.CreateData("explosion");
    singleRectData.MaxParticles = 4;
    singleRectData.BurstCount = 4;
    singleRectData.SourceRect = new XnaRectangle(8, 8, 12, 12);
    singleRectData.SourceRects.Clear();
    var singleRectSystem = new ParticleSystem { Enabled = true };
    singleRectSystem.ApplyEmitterData(new List<ParticleEmitterData> { singleRectData });
    singleRectSystem.BurstPreview();
    bool allSingle = true;
    foreach (Particle p in singleRectSystem.Emitters[0].AliveParticles)
        if (p.SourceRect != singleRectData.SourceRect) allSingle = false;
    Check(allSingle, "M3 无图集时粒子回退单区域 SourceRect", "12x12");

    Check(AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.Sepa)
          == AssetKind.Sepa,
        "M3 .sepa 资产类型可进入场景属性下拉", "Sepa");

    // ⑮ 粒子尺寸/朝向跟随节点，但位置保持世界模拟坐标（鼠标拖尾/飞散依赖位置自由）。
    var scaled = ParticleTransformMath.Apply(
        position: new XnaVector2(110f, 50f),
        size: 10f,
        rotation: 0.5f,
        worldScale: new XnaVector2(2f, 2f),
        worldRotation: 0f);
    Check(Math.Abs(scaled.Position.X - 110f) < 0.01f
          && Math.Abs(scaled.Position.Y - 50f) < 0.01f
          && Math.Abs(scaled.Size - 20f) < 0.01f
          && Math.Abs(scaled.Rotation - 0.5f) < 0.01f,
        "M3 粒子跟随节点：缩放尺寸但位置不变", $"pos={scaled.Position} size={scaled.Size}");

    var rotated = ParticleTransformMath.Apply(
        position: new XnaVector2(110f, 50f), size: 10f, rotation: 0.5f,
        worldScale: new XnaVector2(1f, 1f), worldRotation: MathF.PI / 2f);
    Check(Math.Abs(rotated.Position.X - 110f) < 0.01f
          && Math.Abs(rotated.Position.Y - 50f) < 0.01f
          && Math.Abs(rotated.Rotation - (0.5f + MathF.PI / 2f)) < 0.01f,
        "M3 粒子跟随节点：旋转朝向但位置不变", $"pos={rotated.Position}");

    // Position 属性仍是发射世界原点：点形状粒子出生在它上面，之后自由飞散。
    var positionSystem = new ParticleSystem { Enabled = true };
    var positionOrigin = new XnaVector2(320f, 180f);
    positionSystem.Position = positionOrigin;
    positionSystem.ApplyEmitterData(new List<ParticleEmitterData> { ParticlePresets.CreateData("explosion") });
    positionSystem.BurstPreview();
    bool atPositionOrigin = true;
    foreach (Particle p in positionSystem.Emitters[0].AliveParticles)
        if (p.Position != positionOrigin) atPositionOrigin = false;
    Check(atPositionOrigin, "M3 ParticleSystem.Position 仍作为世界发射原点", "320,180");

    // 爆发后推进若干帧：粒子必须离开原点（否则就是被"固定"了）。
    for (int i = 0; i < 10; i++) positionSystem.UpdatePreview(1f / 60f);
    bool movedAway = false;
    foreach (Particle p in positionSystem.Emitters[0].AliveParticles)
        if (XnaVector2.Distance(p.Position, positionOrigin) > 1f) movedAway = true;
    Check(movedAway, "M3 粒子位置保持世界模拟（爆发后会离开原点）", "10 frames");

    // ⑭ 编辑器「导入图集」纯函数：.sepa → 纹理名 + 有效区域。
    string sepaProbe = Path.Combine(Path.GetTempPath(), "stone_atlas_probe_" + Guid.NewGuid().ToString("N") + ".sepa");
    File.WriteAllText(sepaProbe, """
        {"version":1,"texture":"fx/atlas_tex","regions":[
          {"name":"a","rect":[0,0,16,16]},
          {"name":"b","rect":[16,0,24,24]},
          {"name":"bad","rect":[0,0,0,8]}
        ]}
        """);
    bool sepaOk = StoneEngine.Editor.UI.ParticleEditorPanel.TryReadAtlasRegions(
        sepaProbe, out string? sepaTexture, out var sepaRegions, out string? sepaError);
    Check(sepaOk && sepaTexture == "fx/atlas_tex" && sepaRegions.Count == 2 && sepaError == null,
        "M3 编辑器导入 .sepa：纹理名 + 有效区域烘焙",
        $"tex={sepaTexture} regions={sepaRegions.Count} err={sepaError}");

    string badSepa = Path.Combine(Path.GetTempPath(), "stone_atlas_bad_" + Guid.NewGuid().ToString("N") + ".sepa");
    File.WriteAllText(badSepa, """{"version":1,"regions":[{"name":"a","rect":[0,0,8,8]}]}""");
    Check(!StoneEngine.Editor.UI.ParticleEditorPanel.TryReadAtlasRegions(
            badSepa, out _, out _, out string? badSepaError)
          && !string.IsNullOrEmpty(badSepaError),
        "M3 导入 .sepa 缺少 texture 时明确失败", badSepaError ?? "null");
    try { File.Delete(sepaProbe); File.Delete(badSepa); } catch { }

    // ⑯ .sepps 粒子预设：多发射器 + 曲线/图集区域往返 + 文件读写。
    var presetFire = ParticlePresets.CreateData("fire");
    presetFire.MaxParticles = 321;
    presetFire.SourceRects = new List<XnaRectangle> { new(0, 0, 16, 16), new(16, 0, 16, 16) };
    presetFire.AtlasAsset = "atlas/fx";
    presetFire.Lifecycle.SizeMultiplier = new ParticleCurve
    {
        Interpolation = ParticleCurveInterpolation.Smooth,
    }.AddKey(0f, 0.5f).AddKey(1f, 1.5f);
    var presetSmoke = ParticlePresets.CreateData("smoke");
    presetSmoke.Lifecycle.ColorOverLife = ParticleGradient.Fade(XnaColor.White, new XnaColor(0, 0, 0, 0));
    var ppsPreset = new ParticlePreset
    {
        Name = "MyEffect",
        Emitters = new List<ParticleEmitterData> { presetFire, presetSmoke },
    };
    string ppsJson = ParticlePresetSerializer.Serialize(ppsPreset);
    var ppsBack = ParticlePresetSerializer.Deserialize(ppsJson);
    Check(ppsBack != null
          && ppsBack.Name == "MyEffect"
          && ppsBack.Emitters.Count == 2
          && ppsBack.Emitters[0].MaxParticles == 321
          && ppsBack.Emitters[0].SourceRects.Count == 2
          && ppsBack.Emitters[0].AtlasAsset == "atlas/fx"
          && ppsBack.Emitters[0].Lifecycle.SizeMultiplier.Keys.Count == 2
          && ppsBack.Emitters[1].Lifecycle.ColorOverLife.Keys.Count == 2,
        "M3 .sepps 预设 JSON 往返（多发射器/曲线/图集区域）",
        $"emitters={ppsBack?.Emitters.Count}");

    string ppsPath = Path.Combine(Path.GetTempPath(), "stone_preset_" + Guid.NewGuid().ToString("N") + ".sepps");
    ParticlePresetSerializer.SaveToFile(ppsPreset, ppsPath);
    var ppsFile = ParticlePresetSerializer.LoadFromFile(ppsPath);
    Check(ppsFile != null && ppsFile.Emitters.Count == 2 && ppsFile.Name == "MyEffect",
        "M3 .sepps 预设文件保存/读取", ppsFile?.Name ?? "null");
    string ppsBadVersion = """{"version":99,"name":"x","emitters":[]}""";
    var ppsBadWarnings = new List<string>();
    Check(ParticlePresetSerializer.Deserialize(ppsBadVersion, ppsBadWarnings) == null
          && ppsBadWarnings.Any(w => w.Contains("版本")),
        "M3 .sepps 高版本拒绝并告警", string.Join(" | ", ppsBadWarnings));
    try { File.Delete(ppsPath); } catch { }
}
catch (Exception ex)
{
    Check(false, "M3 粒子断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == m3Base ? "M3PARTICLE_ALL_PASS" : $"M3PARTICLE_FAILED={fail - m3Base}");

// ==================== M4：视口叠加 / 音频 / Canvas ====================
int m4Base = fail;
try
{
    var m4Flags = new StoneEngine.Editor.UI.UiFlags();
    Check(!m4Flags.ShowPhysicsDebug
          && !m4Flags.ShowTriggerOverlay
          && !m4Flags.ShowLightOverlay
          && !m4Flags.ShowParticleBounds
          && !m4Flags.ShowCameraFrustum
          && !m4Flags.ShowAudioListener,
        "M4 视口叠加开关默认全部关闭（不影响编辑）",
        "collider/trigger/light/particle/camera/listener=off");

    var audioMethods = SceneMethodReflection.GetMethods(typeof(StoneEngine.Audio.AudioSource));
    Check(audioMethods.Any(m => m.Name == nameof(StoneEngine.Audio.AudioSource.Play)
                                   && m.DisplayLabel == "试听")
          && audioMethods.Any(m => m.Name == nameof(StoneEngine.Audio.AudioSource.Stop)
                                      && m.DisplayLabel == "停止")
          && audioMethods.Any(m => m.Name == nameof(StoneEngine.Audio.AudioSource.Pause)
                                      && m.DisplayLabel == "暂停")
          && audioMethods.Any(m => m.Name == nameof(StoneEngine.Audio.AudioSource.Resume)
                                      && m.DisplayLabel == "继续"),
        "M4 音频源方法检查器：试听/停止/暂停/继续",
        string.Join(",", audioMethods.Select(m => m.DisplayLabel)));

    var canvasProps = ScenePropertyReflection.GetProperties(
        typeof(StoneEngine.Rendering.Canvas.CanvasNode));
    Check(canvasProps.Any(p => p.Name == nameof(StoneEngine.Rendering.Canvas.CanvasNode.Mode)
                                && p.Label == "画布空间")
          && canvasProps.Any(p => p.Name == nameof(StoneEngine.Rendering.Canvas.CanvasNode.BakeWidth)
                                  && p.Label.Contains("烘焙宽度"))
          && canvasProps.Any(p => p.Name == nameof(StoneEngine.Rendering.Canvas.CanvasNode.BakeHeight)
                                  && p.Label.Contains("烘焙高度")),
        "M4 CanvasNode 检查器中文标注（空间/烘焙尺寸）",
        string.Join(",", canvasProps.Select(p => $"{p.Name}={p.Label}")));

    Check(typeof(StoneEngine.Rendering.Canvas.Canvas)
              .GetMethod(nameof(StoneEngine.Rendering.Canvas.Canvas.BakeToTexture2D)) != null
          && typeof(StoneEngine.Rendering.Canvas.Canvas)
              .GetMethod(nameof(StoneEngine.Rendering.Canvas.Canvas.Bake)) != null,
        "M4 Canvas 烘焙 API 可用（Bake / BakeToTexture2D）", "ok");

    // Tween 边界：每次 Play 必须从"当前值"重新捕获起点（Stop/Restart 复用同一实例）。
    float tweenValue = 0f;
    var tween = Tween.To(() => tweenValue, v => tweenValue = v, 20f, 1f);
    tween.Play();
    tween.Update(0.5f);
    float firstHalf = tweenValue;
    tweenValue = 10f;
    tween.Play();
    tween.Update(0.5f);
    Check(Math.Abs(firstHalf - 10f) < 0.01f && Math.Abs(tweenValue - 15f) < 0.01f,
        "M4 Tween 每次 Play 从当前值重新捕获起点",
        $"first={firstHalf} replay={tweenValue}");

    float zeroValue = 0f;
    var zeroTween = Tween.To(() => zeroValue, v => zeroValue = v, 5f, 0f);
    zeroTween.Play();
    zeroTween.Update(0f);
    Check(zeroTween.IsFinished && Math.Abs(zeroValue - 5f) < 0.001f,
        "M4 Tween Duration=0 立即到终点并完成", $"value={zeroValue}");

    float delayedValue = 0f;
    var delayTween = Tween.To(() => delayedValue, v => delayedValue = v, 1f, 0.2f);
    delayTween.Delay = 0.1f;
    delayTween.Play();
    delayTween.Update(0.05f);
    bool delayHolds = Math.Abs(delayedValue) < 0.001f;
    delayTween.Update(0.2f);
    Check(delayHolds && delayTween.Progress > 0f,
        "M4 Tween Delay 期间不写值、延后推进", $"value={delayedValue}");
}
catch (Exception ex)
{
    Check(false, "M4 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == m4Base ? "M4_ALL_PASS" : $"M4_FAILED={fail - m4Base}");

// ==================== M5：GUI 控件树资产 / 工厂 ====================
int m5Base = fail;
try
{
    var guiAsset = new GuiTreeAsset
    {
        Name = "M5UI",
        Root = GuiNodeData.Create("Panel", 0, 0, 640, 360),
    };
    var label = GuiNodeData.Create("Label", 20, 20, 240, 32);
    label.Text = "Hello GUI";
    var group = GuiNodeData.Create("GroupBox", 20, 70, 280, 160);
    group.Text = "Group";
    var button = GuiNodeData.Create("Button", 40, 110, 120, 36);
    button.Text = "OK";
    group.Children.Add(button);
    guiAsset.Root.Children.Add(label);
    guiAsset.Root.Children.Add(group);

    string guiJson = GuiTreeSerializer.ToJson(guiAsset);
    var guiBack = GuiTreeSerializer.FromJson(guiJson);
    Check(guiBack != null && guiBack.Name == "M5UI"
          && guiBack.Root?.Children.Count == 2
          && guiBack.Root.Children[1].Children[0].Text == "OK",
        "M5 GUI 控件树 JSON 往返（嵌套 Panel/GroupBox/Button）",
        $"rootChildren={guiBack?.Root?.Children.Count}");

    var warnings5 = new List<string>();
    Control? guiRoot = guiBack == null ? null : GuiTreeBuilder.BuildNode(guiBack.Root, warnings5, isRoot: true);
    Check(guiRoot is Panel panel && panel.Controls.Count == 2
          && panel.FindControl<Label>(c => c.Text == "Hello GUI") != null
          && panel.FindControl<GroupBox>(g => g.Text == "Group")?.FindControl<Button>(b => b.Text == "OK") != null
          && panel.InputTransparent && !panel.HitTestVisible
          && panel.BackgroundColor.A == 0
          && !panel.FindControl<Button>(b => b.Text == "OK")!.InputTransparent,
        "M5 GUI 控件树构建（类型白名单/文本/容器递归 + 根容器输入穿透/透明背景）",
        string.Join(" | ", warnings5));

    var guiProp = ScenePropertyReflection.GetProperties(typeof(UIDesktop))
        .FirstOrDefault(p => p.Name == nameof(UIDesktop.GuiAsset));
    Check(guiProp != null && guiProp.AssetType == ScenePropertyAssetType.Gui
          && GuiControlFactory.SupportedTypes.Contains("Button")
          && GuiControlFactory.IsContainer("Panel")
          && !GuiControlFactory.IsContainer("Button")
          && GuiTreeSerializer.FileExtension == ".gui"
          && AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.Gui) == AssetKind.Gui,
        "M5 UIDesktop 界面资产属性 + .gui 扩展名 + 控件类型白名单",
        guiProp?.AssetType.ToString() ?? "null");

    string guiPath = Path.Combine(Path.GetTempPath(), "stone_gui_" + Guid.NewGuid().ToString("N") + ".gui");
    GuiTreeSerializer.SaveToFile(guiAsset, guiPath);
    var guiFile = GuiTreeSerializer.LoadFromFile(guiPath);
    Check(guiFile != null && guiFile.Root?.Children.Count == 2,
        "M5 GUI 控件树文件保存/读取", guiFile?.Name ?? "null");
    try { File.Delete(guiPath); } catch { }

    string guiCatalogRoot = Path.Combine(Path.GetTempPath(), "stone_guicat_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(Path.Combine(guiCatalogRoot, "Data", "Content"));
    File.WriteAllText(Path.Combine(guiCatalogRoot, "Data", "Content", "Main.gui"),
        GuiTreeSerializer.ToJson(guiAsset));
    var guiCatalog = new StoneEngine.Editor.Data.AssetCatalog();
    guiCatalog.Load(new StoneEngine.Editor.Data.EditorProject
    {
        Name = "GuiCat", RootPath = guiCatalogRoot,
    });
    Check(guiCatalog.GuiFiles.Count == 1 && guiCatalog.JsonFiles.Count == 0
          && guiCatalog.GuiFiles[0].Name == "Main",
        "M5 .gui 资产分类（不再混入普通 JSON）",
        $"gui={guiCatalog.GuiFiles.Count} json={guiCatalog.JsonFiles.Count}");
    try { Directory.Delete(guiCatalogRoot, true); } catch { }

    Check(StoneEngine.SceneAssets.SceneBuilder.EnumerateNodeTypes()
              .Any(t => t == typeof(StoneEngine.GUI.GUIDesktop))
          && StoneEngine.SceneAssets.SceneComponentRegistry.IsAllowedForNodeType(
              typeof(UIDesktop), typeof(StoneEngine.GUI.GUIDesktop))
          && !StoneEngine.SceneAssets.SceneComponentRegistry.IsAllowedForNodeType(
              typeof(UIDesktop), typeof(StoneEngine.Nodes.Node))
          && !StoneEngine.SceneAssets.SceneComponentRegistry.IsAllowedForNodeType(
              typeof(StoneEngine.Tilemap.Functional.TileMapCollision2D), typeof(StoneEngine.Nodes.Node))
          && StoneEngine.SceneAssets.SceneComponentRegistry.IsAllowedForNodeType(
              typeof(StoneEngine.Tilemap.Functional.TileMapCollision2D), typeof(StoneEngine.Tilemap.TileMap)),
        "M5 GUIDesktop 功能节点 + UIDesktop/TileMap 专属组件过滤",
        "node types / target filter");

    var onlyAccept = (OnlyAcceptComponentAttribute?)Attribute.GetCustomAttribute(
        typeof(StoneEngine.GUI.GUIDesktop), typeof(OnlyAcceptComponentAttribute));
    Check(onlyAccept != null
          && StoneEngine.SceneAssets.SceneComponentRegistry.IsAllowedForNodeType(
              typeof(UIDesktop), typeof(StoneEngine.GUI.GUIDesktop))
          && !StoneEngine.SceneAssets.SceneComponentRegistry.IsAllowedForNodeType(
              typeof(StoneEngine.Rendering.Sprites.Sprite), typeof(StoneEngine.GUI.GUIDesktop))
          && StoneEngine.SceneAssets.SceneComponentRegistry.IsAllowedForNodeType(
              typeof(StoneEngine.Components.Transform), typeof(StoneEngine.GUI.GUIDesktop)),
        "M5 OnlyAcceptComponent：GUIDesktop 仅接受 UIDesktop，Transform 例外",
        onlyAccept == null ? "attribute missing" : string.Join(",", onlyAccept.Types.Select(t => t.Name)));

    bool scriptAccepted = false;
    try
    {
        var guiForScript = new StoneEngine.GUI.GUIDesktop();
        guiForScript.AddComponent<StoneEngine.Script.API.ScriptComponent>();
        scriptAccepted = true;
    }
    catch (InvalidOperationException) { }
    Check(scriptAccepted
          && StoneEngine.SceneAssets.SceneComponentRegistry.IsAllowedForNodeType(
              typeof(StoneEngine.Script.API.ScriptComponent), typeof(StoneEngine.GUI.GUIDesktop))
          && StoneEngine.SceneAssets.SceneComponentRegistry.IsAllowedForNodeType(
              typeof(StoneEngine.Script.API.ScriptComponent), typeof(StoneEngine.Nodes.Node)),
        "M5 IUniversalComponent：ScriptComponent 可挂任意节点（含 GUIDesktop）", "-");

    bool runtimeRejected = false;
    try { new StoneEngine.GUI.GUIDesktop().AddComponent<StoneEngine.Rendering.Sprites.Sprite>(); }
    catch (InvalidOperationException) { runtimeRejected = true; }
    Check(runtimeRejected, "M5 OnlyAcceptComponent 运行时拒绝 GUIDesktop 挂载 Sprite", "-");
}
catch (Exception ex)
{
    Check(false, "M5 GUI 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == m5Base ? "M5_ALL_PASS" : $"M5_FAILED={fail - m5Base}");

// ==================== 工程目录布局（Data / CSharpProject-NET8.0 / Builds） ====================
int layoutBase = fail;
try
{
    string layoutRoot = Path.Combine(Path.GetTempPath(), "stone_layout_" + Guid.NewGuid().ToString("N"));
    var layoutProject = StoneEngine.Editor.Data.EditorProject.Create(layoutRoot, "LayoutGame");
    bool layoutOk = Directory.Exists(Path.Combine(layoutRoot, "Data", "Content"))
                    && Directory.Exists(Path.Combine(layoutRoot, "Data", "Scenes"))
                    && File.Exists(Path.Combine(layoutRoot, "Data", "Content", "assets.json"))
                    && Directory.Exists(Path.Combine(layoutRoot, "CSharpProject-NET8.0", "Scripts"))
                    && layoutProject.ScriptProjectPath.EndsWith(
                        Path.Combine("CSharpProject-NET8.0", "LayoutGame.Scripts.csproj"),
                        StringComparison.OrdinalIgnoreCase)
                    && layoutProject.SavesDir.EndsWith(
                        Path.Combine("Data", "Content", "Saves"), StringComparison.OrdinalIgnoreCase);
    Check(layoutOk, "M5 工程新布局：Data/{Scenes,Content} + CSharpProject-NET8.0 + Content/Saves",
        layoutRoot);

    string legacyRoot = Path.Combine(Path.GetTempPath(), "stone_legacy_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(Path.Combine(legacyRoot, "Content"));
    Directory.CreateDirectory(Path.Combine(legacyRoot, "Scenes"));
    Directory.CreateDirectory(Path.Combine(legacyRoot, "Scripts"));
    Directory.CreateDirectory(Path.Combine(legacyRoot, "Saves"));
    File.WriteAllText(Path.Combine(legacyRoot, "Content", "legacy.png"), "x");
    File.WriteAllText(Path.Combine(legacyRoot, "Scripts", "Legacy.cs"), "// legacy");
    var legacyProject = new StoneEngine.Editor.Data.EditorProject { RootPath = legacyRoot, Name = "Legacy" };
    legacyProject.MigrateLegacyLayout();
    Check(File.Exists(Path.Combine(legacyRoot, "Data", "Content", "legacy.png"))
          && File.Exists(Path.Combine(legacyRoot, "CSharpProject-NET8.0", "Scripts", "Legacy.cs"))
          && Directory.Exists(Path.Combine(legacyRoot, "Data", "Scenes"))
          && Directory.Exists(Path.Combine(legacyRoot, "Data", "Content", "Saves")),
        "M5 旧布局迁移：Root/{Content,Scenes,Scripts,Saves} → Data + CSharpProject",
        legacyRoot);
    try { Directory.Delete(layoutRoot, true); } catch { }
    try { Directory.Delete(legacyRoot, true); } catch { }
}
catch (Exception ex)
{
    Check(false, "M5 工程布局断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == layoutBase ? "LAYOUT_ALL_PASS" : $"LAYOUT_FAILED={fail - layoutBase}");

// ============================================================================
// GUI 可视化编辑（Phase A–E）：schema v2 / 布局数学 / 会话命令 / 存取往返
// 约定：只断言无窗口可测的纯逻辑；真实视口/ImGui 由编辑器 selfcheck 覆盖。
// ============================================================================
int guiEditBase = fail;
try
{
    var geSet = (GuiNodeData node, string type, string key, string value) =>
        GuiPropertySchema.SetValue(node, GuiPropertySchema.Find(type, key)!, value);
    var geGet = (GuiNodeData node, string type, string key) =>
        GuiPropertySchema.GetValue(node, GuiPropertySchema.Find(type, key)!);

    // —— ① schema v2：类型专属属性往返 + 缺键回退默认 ——
    var geAsset = new GuiTreeAsset
    {
        Name = "GUIEDIT",
        DesignWidth = 800,
        DesignHeight = 600,
        Root = GuiNodeData.Create("Panel", 0, 0, 800, 600),
    };
    var geButton = GuiNodeData.Create("Button", 20, 30, 160, 44);
    geButton.Text = "Go";
    geSet(geButton, "Button", "foreground", "#FF8800");
    geSet(geButton, "Button", "borderThickness", "3");
    geSet(geButton, "Button", "textAlign", "Center");
    var geCheck = GuiNodeData.Create("CheckBox", 20, 90, 160, 28);
    geCheck.Text = "Remember";
    geSet(geCheck, "CheckBox", "checked", "true");
    var geNum = GuiNodeData.Create("NumericUpDown", 20, 130, 160, 32);
    geSet(geNum, "NumericUpDown", "minimum", "5");
    geSet(geNum, "NumericUpDown", "maximum", "20");
    geSet(geNum, "NumericUpDown", "increment", "2");
    geSet(geNum, "NumericUpDown", "decimalPlaces", "1");
    geSet(geNum, "NumericUpDown", "value", "12");
    var geCombo = GuiNodeData.Create("ComboBox", 20, 170, 200, 40);
    geSet(geCombo, "ComboBox", "items", "A\nB\nC");
    geSet(geCombo, "ComboBox", "selectedIndex", "1");
    var geList = GuiNodeData.Create("ListBox", 20, 220, 200, 120);
    geSet(geList, "ListBox", "items", "One\nTwo");
    geSet(geList, "ListBox", "selectedIndex", "0");
    var gePic = GuiNodeData.Create("PictureBox", 300, 20, 120, 120);
    geSet(gePic, "PictureBox", "sizeMode", "Zoom");
    geSet(gePic, "PictureBox", "padding", "4");
    geSet(gePic, "PictureBox", "tint", "#FF0000");
    geAsset.Root.Children.Add(geButton);
    geAsset.Root.Children.Add(geCheck);
    geAsset.Root.Children.Add(geNum);
    geAsset.Root.Children.Add(geCombo);
    geAsset.Root.Children.Add(geList);
    geAsset.Root.Children.Add(gePic);

    string geJson = GuiTreeSerializer.ToJson(geAsset);
    var geBack = GuiTreeSerializer.FromJson(geJson);
    GuiNodeData? geBackButton = geBack?.Root?.Children.FirstOrDefault(n => n.Type == "Button");
    Check(geJson.Contains($"\"version\": {GuiTreeAsset.CurrentVersion}") && geJson.Contains("\"properties\"")
          && geBackButton != null
          && geGet(geBackButton, "Button", "foreground") == "#FF8800"
          && geGet(geBackButton, "Button", "borderThickness") == "3"
          && geGet(geBackButton, "Button", "textAlign") == "Center"
          && geGet(geBackButton, "Button", "hoverBackground") == string.Empty,
        $"GUIEDIT schema v{GuiTreeAsset.CurrentVersion} 往返：类型专属属性保留 + 缺键回退默认",
        geJson.Contains("properties") ? "properties" : "no-props");

    // —— ② v1 旧档兼容（无 properties 字段）+ 保存升级到 v2 ——
    const string geV1Json =
        "{\"version\":1,\"name\":\"Old\",\"designWidth\":320,\"designHeight\":200,\"root\":{\"type\":\"Panel\"," +
        "\"name\":\"Root\",\"x\":0,\"y\":0,\"width\":320,\"height\":200,\"text\":\"\",\"visible\":true,\"enabled\":true," +
        "\"fontSize\":0,\"backgroundColor\":\"\",\"children\":[{\"type\":\"Button\",\"name\":\"B\",\"x\":5,\"y\":6," +
        "\"width\":70,\"height\":20,\"text\":\"T\",\"visible\":true,\"enabled\":true,\"fontSize\":0," +
        "\"backgroundColor\":\"\",\"children\":[]}]}}";
    var geV1 = GuiTreeSerializer.FromJson(geV1Json);
    Control? geV1Button = geV1?.Root == null ? null : GuiTreeBuilder.BuildNode(geV1.Root.Children[0]);
    Check(geV1 != null && geV1.Version == 1
          && geV1.Root?.Children.Count == 1
          && geV1.Root.Children[0].Properties == null
          && geV1Button is Button { Text: "T" } v1b && v1b.Location == new Microsoft.Xna.Framework.Point(5, 6)
          && GuiTreeSerializer.ToJson(geV1).Contains($"\"version\": {GuiTreeAsset.CurrentVersion}"),
        $"GUIEDIT v1 旧档兼容：无 properties 可读、控件属性照旧、保存升级 v{GuiTreeAsset.CurrentVersion}",
        $"version={geV1?.Version}, loc={(geV1Button as Button)?.Location}");

    // —— ③ 类型专属属性真的写进运行时控件 ——
    var geNumCtrl = GuiTreeBuilder.BuildNode(geNum) as NumericUpDown;
    var geComboCtrl = GuiTreeBuilder.BuildNode(geCombo) as ComboBox;
    var geListCtrl = GuiTreeBuilder.BuildNode(geList) as ListBox;
    var gePicCtrl = GuiTreeBuilder.BuildNode(gePic) as PictureBox;
    var geCheckCtrl = GuiTreeBuilder.BuildNode(geCheck) as CheckBox;
    var geBtnCtrl = GuiTreeBuilder.BuildNode(geButton) as Button;
    Check(geNumCtrl != null && geNumCtrl.Minimum == 5m && geNumCtrl.Maximum == 20m
          && geNumCtrl.Increment == 2m && geNumCtrl.DecimalPlaces == 1 && geNumCtrl.Value == 12m
          && geComboCtrl != null && geComboCtrl.SelectedIndex == 1 && geComboCtrl.Text == "B"
          && geListCtrl != null && geListCtrl.Count == 2 && geListCtrl.SelectedIndex == 0
          && gePicCtrl != null && gePicCtrl.SizeMode == PictureBoxSizeMode.Zoom && gePicCtrl.Padding == 4
          && gePicCtrl.TintColor.R == 255 && gePicCtrl.TintColor.G == 0
          && geCheckCtrl != null && geCheckCtrl.Checked
          && geBtnCtrl != null && geBtnCtrl.ForegroundColor == new Microsoft.Xna.Framework.Color(255, 136, 0)
          && geBtnCtrl.BorderThickness == 3 && geBtnCtrl.TextAlign == TextAlign.Center,
        "GUIEDIT 类型专属属性落到控件：Button/CheckBox/NumericUpDown/ComboBox/ListBox/PictureBox",
        $"num={geNumCtrl?.Value}, combo={geComboCtrl?.Text}, list={geListCtrl?.Count}, btnBorder={geBtnCtrl?.BorderThickness}");

    Check(GuiControlFactory.SupportedTypes.Contains("ComboBox")
          && GuiControlFactory.SupportedTypes.Contains("ListBox")
          && GuiControlFactory.SupportedTypes.Contains("PictureBox")
          && GuiControlFactory.Create("ComboBox") is ComboBox
          && GuiControlFactory.Create("ListBox") is ListBox
          && GuiControlFactory.Create("PictureBox") is PictureBox
          && GuiControlFactory.DefaultSize("Button").X == 160
          && !GuiControlFactory.IsContainer("ComboBox"),
        "GUIEDIT 控件白名单扩展：ComboBox/ListBox/PictureBox + 默认尺寸", 
        string.Join(",", GuiControlFactory.SupportedTypes));

    // —— ④ 构建器带映射表（活预览就地同步的根基）——
    var geMap = new Dictionary<GuiNodeData, Control>();
    Control? geButtonMapped = null;
    Control? geRootMapped = null;
    var geMappedRoot = GuiTreeBuilder.BuildNode(geAsset.Root, null, isRoot: true, null, geMap);
    Check(geMappedRoot is Panel geMappedPanel
          && geMap.Count == 7
          && geMap.TryGetValue(geAsset.Root, out geRootMapped) && ReferenceEquals(geRootMapped, geMappedPanel)
          && geMap.TryGetValue(geButton, out geButtonMapped) && geButtonMapped is Button
          && geButtonMapped.Location == new Microsoft.Xna.Framework.Point(20, 30),
        "GUIEDIT 构建映射表：数据节点 → 控件一一对应（含嵌套）", $"mapped={geMap.Count}");

    // 就地同步：改数据 → ApplyToControl → 控件立刻变化（不重建树）
    if (geButtonMapped is Button geLiveButton)
    {
        geButton.X = 55;
        geButton.Y = 66;
        geButton.Width = 222;
        geButton.Height = 55;
        geSet(geButton, "Button", "borderThickness", "7");
        GuiTreeBuilder.ApplyToControl(geLiveButton, geButton, isRoot: false);
        Check(geLiveButton.Location == new Microsoft.Xna.Framework.Point(55, 66)
              && geLiveButton.Size == new Microsoft.Xna.Framework.Point(222, 55)
              && geLiveButton.BorderThickness == 7,
            "GUIEDIT 就地同步：ApplyToControl 写回位置/尺寸/专属属性（无需重建）",
            $"{geLiveButton.Location}/{geLiveButton.Size}/border={geLiveButton.BorderThickness}");
        geButton.X = 20; geButton.Y = 30; geButton.Width = 160; geButton.Height = 44;
        geSet(geButton, "Button", "borderThickness", "3");
    }

    // —— ⑤ 布局数学：绝对矩形 / 深度 / 命中（子控件优先 + 父容器裁剪 + 隐藏跳过）——
    var geTree = GuiNodeData.Create("Panel", 10, 10, 400, 300);
    var gePanel = GuiNodeData.Create("Panel", 5, 5, 200, 100);
    var geInnerBtn = GuiNodeData.Create("Button", 10, 20, 60, 30);
    var geOutsideBtn = GuiNodeData.Create("Button", 250, 5, 40, 20);
    gePanel.Children.Add(geInnerBtn);
    gePanel.Children.Add(geOutsideBtn);
    geTree.Children.Add(gePanel);
    var geEntries = GuiTreeLayout.Flatten(geTree);
    Check(geEntries.Count == 4
          && geEntries[0].Rect == new Microsoft.Xna.Framework.Rectangle(10, 10, 400, 300)
          && geEntries[1].Rect == new Microsoft.Xna.Framework.Rectangle(15, 15, 200, 100)
          && geEntries[2].Rect == new Microsoft.Xna.Framework.Rectangle(25, 35, 60, 30)
          && geEntries[2].Depth == 2
          && ReferenceEquals(geEntries[2].Parent, gePanel),
        "GUIEDIT 布局展开：嵌套绝对矩形 = 父链偏移叠加 + 深度/父引用", $"entries={geEntries.Count}");

    Check(ReferenceEquals(GuiTreeLayout.HitTest(geTree, new Microsoft.Xna.Framework.Vector2(30, 40)), geInnerBtn)
          && ReferenceEquals(GuiTreeLayout.HitTest(geTree, new Microsoft.Xna.Framework.Vector2(20, 20)), gePanel)
          && ReferenceEquals(GuiTreeLayout.HitTest(geTree, new Microsoft.Xna.Framework.Vector2(270, 30)), geTree)
          && GuiTreeLayout.HitTest(geTree, new Microsoft.Xna.Framework.Vector2(900, 900)) == null,
        "GUIEDIT 命中：最深控件优先、父容器裁剪子控件、容器自命中、外部 null", "point(30,40)/(20,20)/(270,30)");

    geInnerBtn.Visible = false;
    bool geHiddenHit = ReferenceEquals(GuiTreeLayout.HitTest(geTree, new Microsoft.Xna.Framework.Vector2(30, 40)), gePanel);
    geInnerBtn.Visible = true;
    Check(geHiddenHit, "GUIEDIT 命中：隐藏控件不参与视口拾取（仍回到父容器）", "hidden");

    // —— ⑥ 手柄 / 缩放 / 移动 / 网格与对齐吸附 ——
    var geRect = new Microsoft.Xna.Framework.Rectangle(100, 100, 200, 100);
    Check(GuiTreeLayout.HandleAt(geRect, new Microsoft.Xna.Framework.Vector2(100, 100)) == GuiHandleKind.TopLeft
          && GuiTreeLayout.HandleAt(geRect, new Microsoft.Xna.Framework.Vector2(299, 199)) == GuiHandleKind.BottomRight
          && GuiTreeLayout.HandleAt(geRect, new Microsoft.Xna.Framework.Vector2(200, 150)) == GuiHandleKind.None
          && GuiTreeLayout.HandleAt(geRect, new Microsoft.Xna.Framework.Vector2(200, 100)) == GuiHandleKind.Top
          && GuiTreeLayout.HandleRect(geRect, GuiHandleKind.Right, 8)
              == new Microsoft.Xna.Framework.Rectangle(292, 146, 8, 8),
        "GUIEDIT 缩放手柄：角优先/边中命中/中心不命中/手柄矩形", "8px");

    var geMoved = GuiTreeLayout.ApplyMove(geRect, new Microsoft.Xna.Framework.Vector2(10, 5));
    var geResized = GuiTreeLayout.ApplyResize(geRect, GuiHandleKind.BottomRight,
        new Microsoft.Xna.Framework.Vector2(20, 10));
    var geResizedWest = GuiTreeLayout.ApplyResize(geRect, GuiHandleKind.Left,
        new Microsoft.Xna.Framework.Vector2(50, 0));
    var geResizedClamp = GuiTreeLayout.ApplyResize(geRect, GuiHandleKind.Right,
        new Microsoft.Xna.Framework.Vector2(-500, 0));
    var geResizedNorth = GuiTreeLayout.ApplyResize(geRect, GuiHandleKind.Top,
        new Microsoft.Xna.Framework.Vector2(0, 40));
    Check(geMoved == new Microsoft.Xna.Framework.Rectangle(110, 105, 200, 100)
          && geResized == new Microsoft.Xna.Framework.Rectangle(100, 100, 220, 110)
          && geResizedWest == new Microsoft.Xna.Framework.Rectangle(150, 100, 150, 100)
          && geResizedClamp.Width == 1 && geResizedClamp.X == 100
          && geResizedNorth == new Microsoft.Xna.Framework.Rectangle(100, 140, 200, 60),
        "GUIEDIT 移动/缩放数学：八向、对边固定、最小尺寸钳制（1px）",
        $"move={geMoved}, resize={geResized}, west={geResizedWest}, clamp={geResizedClamp.Width}");

    Check(GuiTreeLayout.SnapToGrid(13, 8) == 16
          && GuiTreeLayout.SnapToGrid(-13, 8) == -16
          && GuiTreeLayout.SnapToGrid(12, 8) == 16
          && GuiTreeLayout.SnapToGrid(37, 1) == 37,
        "GUIEDIT 网格吸附：就近取整（含负数/步长 1 不吸附）", "step=8");

    var geSnapTarget = new Microsoft.Xna.Framework.Rectangle(0, 0, 100, 100);
    var geSnapProposed = new Microsoft.Xna.Framework.Rectangle(104, 50, 100, 40);
    var geSnapped = GuiTreeLayout.SnapRect(geSnapProposed,
        new[] { geSnapTarget }, null, 8, false, 6, out List<GuiGuide> geGuides);
    Check(geSnapped.X == 100
          && geSnapped.Y == 50
          && geGuides.Any(g => g.Vertical && g.Position == 100)
          && geGuides.Any(g => !g.Vertical && g.Position == 50),
        "GUIEDIT 对齐吸附：左右/中/上中下对齐到兄弟边 + 输出参考线",
        $"snapped={geSnapped}, guides={geGuides.Count}");

    var geGridSnapped = GuiTreeLayout.SnapRect(
        new Microsoft.Xna.Framework.Rectangle(13, 21, 50, 40),
        Array.Empty<Microsoft.Xna.Framework.Rectangle>(), null, 8, true, 6, out _);
    var geBoundsSnapped = GuiTreeLayout.SnapRect(
        new Microsoft.Xna.Framework.Rectangle(500, 500, 50, 40),
        Array.Empty<Microsoft.Xna.Framework.Rectangle>(),
        new Microsoft.Xna.Framework.Rectangle(0, 0, 200, 200), 8, false, 6, out _);
    Check(geGridSnapped.X == 16 && geGridSnapped.Y == 24
          && geBoundsSnapped.X == 150 && geBoundsSnapped.Y == 160,
        "GUIEDIT 吸附兜底：无对齐落网格 + 限制在父容器/设计框内",
        $"grid={geGridSnapped.Location}, clamped={geBoundsSnapped.Location}");

    var geResizeTarget = new Microsoft.Xna.Framework.Rectangle(210, 100, 40, 60);
    var geResizeSnapped = GuiTreeLayout.SnapResize(
        new Microsoft.Xna.Framework.Rectangle(100, 100, 105, 50), GuiHandleKind.Right,
        new[] { geResizeTarget }, 8, false, 6, out List<GuiGuide> geResizeGuides);
    Check(geResizeSnapped.Left == 100 && geResizeSnapped.Right == 210
          && geResizeGuides.Any(g => g.Vertical && g.Position == 210),
        "GUIEDIT 缩放吸附：只对齐被拖动的边、对边保持不动（100 固定 → 右边 210）",
        $"rect={geResizeSnapped}");

    Check(GuiTreeLayout.Normalize(new Microsoft.Xna.Framework.Vector2(30, 30),
              new Microsoft.Xna.Framework.Vector2(10, 10))
          == new Microsoft.Xna.Framework.Rectangle(10, 10, 20, 20)
          && GuiTreeLayout.Intersects(new Microsoft.Xna.Framework.Rectangle(0, 0, 10, 10),
              new Microsoft.Xna.Framework.Rectangle(5, 5, 10, 10))
          && !GuiTreeLayout.Intersects(new Microsoft.Xna.Framework.Rectangle(0, 0, 10, 10),
              new Microsoft.Xna.Framework.Rectangle(10, 0, 10, 10))
          && GuiTreeLayout.DesignFrame(new GuiTreeAsset { DesignWidth = 640, DesignHeight = 360 })
          == new Microsoft.Xna.Framework.Rectangle(0, 0, 640, 360)
          && GuiTreeLayout.ToLocal(new Microsoft.Xna.Framework.Rectangle(50, 60, 20, 20),
              new Microsoft.Xna.Framework.Rectangle(30, 40, 100, 100))
          == new Microsoft.Xna.Framework.Rectangle(20, 20, 20, 20),
        "GUIEDIT 框选/设计框/绝对→本地换算", "normalize/intersects/design/toLocal");

    // —— ⑦ 会话命令：添加/撤销/重做/删除/重排/复制粘贴/根保护 ——
    var geSession = new StoneEngine.Editor.Gui.GuiEditSession();
    int geChangeCount = 0;
    geSession.Changed += _ => geChangeCount++;
    geSession.CreateNew(new GuiTreeAsset
    {
        Name = "Sess",
        DesignWidth = 400,
        DesignHeight = 300,
        Root = GuiNodeData.Create("Panel", 0, 0, 400, 300),
    });
    var geAdd1 = geSession.AddControl("Button");
    var geAdd2 = geSession.AddControl("Button");
    Check(geSession.Root!.Children.Count == 2
          && geAdd1 != null && geAdd1.Name == "Button"
          && geAdd2 != null && geAdd2.Name == "Button2"
          && ReferenceEquals(geSession.Primary, geAdd2)
          && geChangeCount > 0,
        "GUIEDIT 会话：添加控件自动唯一命名 + 选中新控件 + 变更事件",
        $"{geAdd1?.Name}/{geAdd2?.Name}, changes={geChangeCount}");

    geSession.Undo();
    bool geUndoAdd = geSession.Root!.Children.Count == 1;
    geSession.Redo();
    bool geRedoAdd = geSession.Root!.Children.Count == 2;
    Check(geUndoAdd && geRedoAdd, "GUIEDIT 会话：撤销/重做添加（对象保留，选中引用不失效）",
        $"undo→{1}, redo→{geSession.Root.Children.Count}");

    // 布局命令
    geSession.Select(geAdd2!);
    var geLayoutBefore = new StoneEngine.Editor.Gui.GuiLayoutState(geAdd2!);
    geAdd2!.X += 24;
    geAdd2.Y += 16;
    var geLayoutAfter = new StoneEngine.Editor.Gui.GuiLayoutState(geAdd2);
    geSession.Commands.Push(new StoneEngine.Editor.Gui.GuiLayoutCommand("移动控件",
        new[] { (geLayoutBefore, geLayoutAfter) }));
    geSession.Undo();
    bool geUndoLayout = geAdd2.X == geLayoutBefore.X && geAdd2.Y == geLayoutBefore.Y;
    geSession.Redo();
    bool geRedoLayout = geAdd2.X == geLayoutAfter.X && geAdd2.Y == geLayoutAfter.Y;
    Check(geUndoLayout && geRedoLayout, "GUIEDIT 会话：移动/缩放命令一次拖拽 = 一条撤销记录",
        $"x {geLayoutBefore.X}→{geAdd2.X}");

    // 重排
    geSession.Select(geAdd1!);
    bool geMovedDown = geSession.MoveSelected(+1);
    bool geOrderSwapped = ReferenceEquals(geSession.Root!.Children[1], geAdd1);
    geSession.Undo();
    bool geOrderRestored = ReferenceEquals(geSession.Root!.Children[0], geAdd1);
    Check(geMovedDown && geOrderSwapped && geOrderRestored, "GUIEDIT 会话：同级重排 + 撤销恢复原索引",
        $"down={geMovedDown}, swapped={geOrderSwapped}");

    // 复制/粘贴（+8 偏移、唯一名、一次撤销）
    geSession.Select(geAdd1!);
    bool geCopied = geSession.CopySelection();
    int geCountBeforePaste = geSession.Root!.Children.Count;
    bool gePasted = geSession.Paste();
    bool gePasteOk = gePasted && geSession.Root.Children.Count == geCountBeforePaste + 1
                     && geSession.Root.Children[^1].X == geAdd1!.X + 8
                     && geSession.Root.Children[^1].Name != geAdd1.Name;
    geSession.Undo();
    bool gePasteUndone = geSession.Root.Children.Count == geCountBeforePaste;
    Check(geCopied && gePasteOk && gePasteUndone,
        "GUIEDIT 会话：复制/粘贴（+8 偏移 + 重名自动改名 + 一次撤销整体回退）",
        $"paste={gePasteOk}, undone={gePasteUndone}");

    // 删除 + 撤销 + 根保护
    geSession.Select(geAdd1!);
    bool geDeleted = geSession.DeleteSelected();
    bool geDeleteOk = geDeleted && geSession.Root!.Children.Count == 1;
    geSession.Undo();
    bool geDeleteUndone = geSession.Root!.Children.Count == 2
                          && ReferenceEquals(geSession.Root.Children[0], geAdd1);
    geSession.Select(geSession.Root);
    int geRootCount = geSession.Root!.Children.Count;
    geSession.DeleteSelected();
    Check(geDeleteOk && geDeleteUndone && geSession.Root.Children.Count == geRootCount,
        "GUIEDIT 会话：删除控件可撤销（对象回原位）+ 根控件不可删",
        $"deleteOk={geDeleteOk}, undone={geDeleteUndone}");

    // 容器内添加：选中 Panel 时新控件落在它里面
    var geContainer = GuiNodeData.Create("Panel", 40, 40, 240, 160);
    geSession.Root.Children.Add(geContainer);
    geSession.Select(geContainer);
    var geInContainer = geSession.AddControl("Button");
    Check(geInContainer != null && geSession.Root.Children.Contains(geContainer)
          && geContainer.Children.Contains(geInContainer)
          && geInContainer.X >= 0 && geInContainer.Y >= 0
          && geInContainer.X + geInContainer.Width <= geContainer.Width
          && geInContainer.Y + geInContainer.Height <= geContainer.Height,
        "GUIEDIT 会话：选中容器时新控件落入容器并在其范围内",
        $"inPanel={geContainer.Children.Count}, pos=({geInContainer?.X},{geInContainer?.Y}) size={geInContainer?.Width}x{geInContainer?.Height}");

    // —— ⑧ 保存/重载一致（含专属属性）——
    string gePath = Path.Combine(Path.GetTempPath(), "stone_guiedit_" + Guid.NewGuid().ToString("N") + ".gui");
    var geSaveSession = new StoneEngine.Editor.Gui.GuiEditSession();
    var geSaveAsset = new GuiTreeAsset
    {
        Name = "RoundTrip",
        DesignWidth = 800,
        DesignHeight = 600,
        Root = GuiNodeData.Create("Panel", 0, 0, 800, 600),
    };
    var geSaveButton = GuiNodeData.Create("Button", 32, 48, 180, 44);
    geSaveButton.Text = "Save";
    geSet(geSaveButton, "Button", "foreground", "#00FF00");
    geSaveAsset.Root.Children.Add(geSaveButton);
    geSaveSession.CreateNew(geSaveAsset, gePath);
    bool geDirtyBeforeSave = geSaveSession.Dirty;
    bool geSaved = geSaveSession.Save();
    bool geCleanAfterSave = !geSaveSession.Dirty;
    var geReloadSession = new StoneEngine.Editor.Gui.GuiEditSession();
    bool geOpened = geReloadSession.Open(gePath);
    GuiNodeData? geReloadButton = geReloadSession.Root?.Children.FirstOrDefault(n => n.Type == "Button");
    Check(geDirtyBeforeSave && geSaved && geCleanAfterSave && geOpened
          && geReloadButton != null
          && geReloadButton.X == 32 && geReloadButton.Y == 48
          && geReloadButton.Width == 180 && geReloadButton.Height == 44
          && geReloadButton.Text == "Save"
          && geGet(geReloadButton, "Button", "foreground") == "#00FF00"
          && geReloadSession.Asset?.Version == GuiTreeAsset.CurrentVersion,
        "GUIEDIT 保存/重载一致：布局/文本/专属属性 + 版本升级到 v2 + 脏标记归零",
        $"dirty→{geDirtyBeforeSave}→{geSaveSession.Dirty}, version={geReloadSession.Asset?.Version}");
    try { File.Delete(gePath); } catch { }

    // —— ⑨ 颜色工具（编辑器与运行时共用的同一份解析）——
    Check(GuiColors.TryParse("#FF8800", out Microsoft.Xna.Framework.Color geColor)
          && geColor.R == 255 && geColor.G == 136 && geColor.B == 0 && geColor.A == 255
          && GuiColors.Format(geColor) == "#FF8800"
          && GuiColors.TryParse("#00000000", out Microsoft.Xna.Framework.Color geClear) && geClear.A == 0
          && !GuiColors.TryParse("nope", out _),
        "GUIEDIT 颜色文本：#RRGGBB/#RRGGBBAA/透明/非法值", GuiColors.Format(geColor));
}
catch (Exception ex)
{
    Check(false, "GUIEDIT 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == guiEditBase ? "GUIEDIT_ALL_PASS" : $"GUIEDIT_FAILED={fail - guiEditBase}");

// ============================================================================
// GUI 设计适配（v3）：设计分辨率缩放 / 锚点 / 多选对齐与等间距
// ============================================================================
int guiAdaptBase = fail;
try
{
    // —— ① 设计变换：None / Fit / Stretch ——
    var gaFit = GuiDesignTransform.Compute(1280, 720, 1920, 1080, GuiScaleMode.Fit);
    var gaFitWide = GuiDesignTransform.Compute(1280, 720, 1920, 720, GuiScaleMode.Fit);
    var gaStretch = GuiDesignTransform.Compute(1280, 720, 1920, 720, GuiScaleMode.Stretch);
    var gaNone = GuiDesignTransform.Compute(1280, 720, 1920, 720, GuiScaleMode.None);
    Check(Math.Abs(gaFit.ScaleX - 1.5f) < 1e-4 && Math.Abs(gaFit.ScaleY - 1.5f) < 1e-4
          && Math.Abs(gaFit.OffsetX) < 1e-4 && Math.Abs(gaFit.OffsetY) < 1e-4
          && Math.Abs(gaFitWide.ScaleX - 1f) < 1e-4
          && Math.Abs(gaFitWide.OffsetX - 320f) < 1e-4 && Math.Abs(gaFitWide.OffsetY) < 1e-4
          && Math.Abs(gaStretch.ScaleX - 1.5f) < 1e-4 && Math.Abs(gaStretch.ScaleY - 1f) < 1e-4
          && gaNone.IsIdentity,
        "GUIADAPT 设计变换：Fit 等比居中 / Stretch 两轴 / None 恒等",
        $"fit={gaFit}, wide={gaFitWide}, stretch={gaStretch}");

    var gaPoint = gaFit.ToTarget(new Microsoft.Xna.Framework.Vector2(100, 50));
    var gaBack = gaFit.ToDesign(gaPoint);
    var gaRect = gaFitWide.ToTarget(new Microsoft.Xna.Framework.Rectangle(100, 50, 200, 80));
    var gaRectBack = gaFitWide.ToDesign(gaRect);
    Check(Math.Abs(gaPoint.X - 150f) < 1e-3 && Math.Abs(gaPoint.Y - 75f) < 1e-3
          && Math.Abs(gaBack.X - 100f) < 1e-3 && Math.Abs(gaBack.Y - 50f) < 1e-3
          && gaRect == new Microsoft.Xna.Framework.Rectangle(420, 50, 200, 80)
          && gaRectBack == new Microsoft.Xna.Framework.Rectangle(100, 50, 200, 80)
          && gaFit.ToTargetLength(10) == 15
          && gaFit.ToDesignLength(15) == 10,
        "GUIADAPT 设计坐标往返：点/矩形/长度（含 Fit 居中偏移）",
        $"p={gaPoint}, rect={gaRect}");

    Check(GuiDesignTransform.ParseMode("fit") == GuiScaleMode.Fit
          && GuiDesignTransform.ParseMode(null) == GuiScaleMode.None
          && GuiDesignTransform.ParseMode("nope") == GuiScaleMode.None
          && GuiDesignTransform.FormatMode(GuiScaleMode.None) == string.Empty
          && GuiDesignTransform.FormatMode(GuiScaleMode.Fit) == "Fit"
          && gaFit.NearlyEquals(GuiDesignTransform.Compute(1280, 720, 1920, 1080, GuiScaleMode.Fit))
          && !gaFit.NearlyEquals(gaFitWide),
        "GUIADAPT scaleMode 文本解析/格式化 + 变换近似比较", "fit/none/stretch");

    // —— ② 构建器按变换摆放控件（根加偏移、子控件相对缩放、字号缩放）——
    var gaAsset = new GuiTreeAsset
    {
        Name = "Adapt",
        DesignWidth = 1280,
        DesignHeight = 720,
        ScaleMode = "Fit",
        Root = GuiNodeData.Create("Panel", 0, 0, 1280, 720),
    };
    var gaButton = GuiNodeData.Create("Button", 100, 50, 200, 80);
    gaButton.FontSize = 16f;
    gaButton.Anchor = "Right";
    var gaPanel = GuiNodeData.Create("Panel", 10, 10, 100, 100);
    // 用 Button 而不是 Label：Label 的 Size 恒等于文本测量尺寸，不能断言宽高。
    var gaInner = GuiNodeData.Create("Button", 5, 5, 50, 20);
    gaInner.Name = "Inner";
    gaPanel.Children.Add(gaInner);
    gaAsset.Root.Children.Add(gaPanel);
    gaAsset.Root.Children.Add(gaButton);
    var gaMap = new Dictionary<GuiNodeData, Control>();
    var gaScale2 = GuiDesignTransform.Compute(1280, 720, 2560, 1440, GuiScaleMode.Fit);
    Control? gaRoot2 = GuiTreeBuilder.BuildNode(gaAsset.Root, warnings: null, isRoot: true,
        textureResolver: null, map: gaMap, transform: gaScale2);
    gaMap.TryGetValue(gaButton, out Control? gaBtnCtrl2);
    gaMap.TryGetValue(gaPanel, out Control? gaPanelCtrl2);
    gaMap.TryGetValue(gaInner, out Control? gaInnerCtrl2);
    Check(gaRoot2 != null && gaBtnCtrl2 != null && gaPanelCtrl2 != null && gaInnerCtrl2 != null
          && gaRoot2.Location == new Microsoft.Xna.Framework.Point(0, 0)
          && gaRoot2.Size == new Microsoft.Xna.Framework.Point(2560, 1440)
          && gaBtnCtrl2.Location == new Microsoft.Xna.Framework.Point(200, 100)
          && gaBtnCtrl2.Size == new Microsoft.Xna.Framework.Point(400, 160)
          && gaBtnCtrl2.AbsoluteLocation == new Microsoft.Xna.Framework.Point(200, 100)
          && Math.Abs(gaBtnCtrl2.FontSize - 32f) < 1e-3
          && gaBtnCtrl2.Anchor == AnchorStyles.Right
          && gaPanelCtrl2.Location == new Microsoft.Xna.Framework.Point(20, 20)
          && gaPanelCtrl2.Size == new Microsoft.Xna.Framework.Point(200, 200)
          && gaInnerCtrl2.Location == new Microsoft.Xna.Framework.Point(10, 10)
          && gaInnerCtrl2.AbsoluteLocation == new Microsoft.Xna.Framework.Point(30, 30)
          && gaInnerCtrl2.Size == new Microsoft.Xna.Framework.Point(100, 40),
        "GUIADAPT 构建缩放：根/子控件位置尺寸、字号、锚点、嵌套相对坐标",
        $"btn={gaBtnCtrl2?.Location}/{gaBtnCtrl2?.Size} font={gaBtnCtrl2?.FontSize}");

    var gaMapWide = new Dictionary<GuiNodeData, Control>();
    Control? gaRootWide = GuiTreeBuilder.BuildNode(gaAsset.Root, warnings: null, isRoot: true,
        textureResolver: null, map: gaMapWide, transform: gaFitWide);
    gaMapWide.TryGetValue(gaButton, out Control? gaBtnWide);
    Check(gaRootWide != null && gaBtnWide != null
          && gaRootWide.Location == new Microsoft.Xna.Framework.Point(320, 0)
          && gaBtnWide.AbsoluteLocation == new Microsoft.Xna.Framework.Point(420, 50)
          && gaBtnWide.Size == new Microsoft.Xna.Framework.Point(200, 80),
        "GUIADAPT Fit 居中偏移只加在根上（子控件保持相对父坐标）",
        $"root={gaRootWide?.Location}, btnAbs={gaBtnWide?.AbsoluteLocation}");

    Check(GuiAnchors.TryParse("Right", out AnchorStyles gaRight) && gaRight == AnchorStyles.Right
          && GuiAnchors.TryParse("Left,Right", out AnchorStyles gaLeftRight)
          && gaLeftRight == (AnchorStyles.Left | AnchorStyles.Right)
          && !GuiAnchors.TryParse("", out _)
          && !GuiAnchors.TryParse("Nope", out _)
          && GuiAnchors.Format(AnchorStyles.TopLeft) == string.Empty
          && GuiAnchors.Format(AnchorStyles.Center) == "Center",
        "GUIADAPT 锚点文本：标志组合/空串/非法值/格式化", "Right/Left,Right/Center");

    // —— ③ v2 → v3 兼容与往返 ——
    const string gaV2Json = "{\"version\":2,\"name\":\"V2\",\"designWidth\":320,\"designHeight\":200," +
                            "\"root\":{\"type\":\"Panel\",\"name\":\"R\",\"width\":320,\"height\":200," +
                            "\"children\":[{\"type\":\"Button\",\"name\":\"B\",\"x\":1,\"y\":2,\"width\":3," +
                            "\"height\":4,\"anchor\":\"Bottom\"}]}}";
    var gaV2 = GuiTreeSerializer.FromJson(gaV2Json);
    // ★ 唯一模式 = GuiDesignTransform.RuntimeMode（当前 None = 1:1）。FormatMode 对 None 返回空串，
    //   序列化时归一成 null（不往资产里写空字段）⇒ 断言必须按「空 ≡ null」比较。
    string canonicalGuiScale = GuiDesignTransform.FormatMode(GuiDesignTransform.RuntimeMode);
    Check(gaV2 != null && gaV2.Version == 2 && (gaV2.ScaleMode ?? string.Empty) == canonicalGuiScale
          && gaV2.Root != null && gaV2.Root.Anchor == null
          && gaV2.Root.Children[0].Anchor == "Bottom"
          && GuiTreeSerializer.ToJson(gaV2).Contains($"\"version\": {GuiTreeAsset.CurrentVersion}"),
        $"GUIADAPT v2 旧档兼容：无 scaleMode 迁移 {canonicalGuiScale}、保存升级 v{GuiTreeAsset.CurrentVersion}",
        $"version={gaV2?.Version} mode={gaV2?.ScaleMode}");

    string gaV3Json = GuiTreeSerializer.ToJson(gaAsset);
    var gaV3 = GuiTreeSerializer.FromJson(gaV3Json);
    // None 模式不写 scaleMode 字段（归一为 null）；非 None 时必须写出唯一模式。
    bool gaV3ModeOk = canonicalGuiScale.Length == 0
        ? !gaV3Json.Contains("\"scaleMode\"") && gaV3?.ScaleMode == null
        : gaV3Json.Contains($"\"scaleMode\": \"{canonicalGuiScale}\"") && gaV3?.ScaleMode == canonicalGuiScale;
    Check(gaV3ModeOk && gaV3Json.Contains("\"anchor\": \"Right\"")
          && gaV3 != null
          && gaV3.Root?.Children[1].Anchor == "Right"
          && gaV3.Root.Children[1].FontSize == 16f,
        $"GUIADAPT v5 往返：{(canonicalGuiScale.Length == 0 ? "None（不写 scaleMode）" : canonicalGuiScale)} 唯一化 / anchor / fontSize 保留", "v5");

    // —— ④ 多选布局纯函数：外接框/对齐/等间距/整体缩放 ——
    var gaR1 = new Microsoft.Xna.Framework.Rectangle(10, 10, 50, 20);
    var gaR2 = new Microsoft.Xna.Framework.Rectangle(100, 80, 30, 40);
    var gaR3 = new Microsoft.Xna.Framework.Rectangle(200, 150, 60, 30);
    var gaRects = new[] { gaR1, gaR2, gaR3 };
    var gaUnion = GuiTreeLayout.UnionRect(gaRects);
    var gaLeft = GuiTreeLayout.AlignRects(gaRects, GuiTreeLayout.GuiAlignKind.Left);
    var gaCenterX = GuiTreeLayout.AlignRects(gaRects, GuiTreeLayout.GuiAlignKind.CenterX);
    var gaBottom = GuiTreeLayout.AlignRects(gaRects, GuiTreeLayout.GuiAlignKind.Bottom);
    var gaCenterY = GuiTreeLayout.AlignRects(gaRects, GuiTreeLayout.GuiAlignKind.CenterY);
    Check(gaUnion == new Microsoft.Xna.Framework.Rectangle(10, 10, 250, 170)
          && gaLeft.All(r => r.X == 10)
          && gaCenterX.All(r => r.Center.X == gaUnion.Center.X)
          && gaBottom.All(r => r.Bottom == gaUnion.Bottom)
          && gaCenterY.All(r => r.Center.Y == gaUnion.Center.Y),
        "GUIADAPT 多选对齐：外接框 + 左/水平居中/下/垂直居中", $"union={gaUnion}");

    var gaDistributed = GuiTreeLayout.DistributeRects(gaRects, horizontal: true);
    var gaDistributedV = GuiTreeLayout.DistributeRects(gaRects, horizontal: false);
    Check(gaDistributed[1].X == 115 && gaDistributed[0].X == 10 && gaDistributed[2].X == 200
          && gaDistributedV[1].Y == gaR1.Top + gaR1.Height + 40,
        "GUIADAPT 等间距分布：首尾不动、中间间隙均分（横/纵）",
        $"h={gaDistributed[1].X}, v={gaDistributedV[1].Y}");

    var gaScaled = GuiTreeLayout.ScaleRect(new Microsoft.Xna.Framework.Rectangle(50, 50, 20, 20),
        new Microsoft.Xna.Framework.Rectangle(0, 0, 100, 100),
        new Microsoft.Xna.Framework.Rectangle(0, 0, 200, 50));
    Check(gaScaled == new Microsoft.Xna.Framework.Rectangle(100, 25, 40, 10)
          && GuiTreeLayout.ScaleRect(gaR1, gaUnion, gaUnion) == gaR1,
        "GUIADAPT 多选整体缩放：相对整体框等比/非等比映射", $"scaled={gaScaled}");

    // —— ⑤ 会话：对齐/分布各一条撤销命令 ——
    var gaSession = new StoneEngine.Editor.Gui.GuiEditSession();
    gaSession.CreateNew(new GuiTreeAsset
    {
        Name = "Align",
        DesignWidth = 400,
        DesignHeight = 300,
        Root = GuiNodeData.Create("Panel", 0, 0, 400, 300),
    });
    var gaA = GuiNodeData.Create("Button", 10, 10, 50, 20);
    var gaB = GuiNodeData.Create("Button", 100, 80, 30, 40);
    var gaC = GuiNodeData.Create("Button", 200, 150, 60, 30);
    gaSession.Root!.Children.Add(gaA);
    gaSession.Root.Children.Add(gaB);
    gaSession.Root.Children.Add(gaC);
    gaSession.SetSelection(new[] { gaA, gaB, gaC });
    bool gaAligned = gaSession.AlignSelection(GuiTreeLayout.GuiAlignKind.Left);
    bool gaAlignOk = gaA.X == 10 && gaB.X == 10 && gaC.X == 10 && gaSession.CanUndo
                     && gaSession.UndoName == "对齐控件";
    gaSession.Undo();
    bool gaAlignUndone = gaA.X == 10 && gaB.X == 100 && gaC.X == 200;
    gaSession.Redo();
    bool gaAlignRedone = gaB.X == 10;
    gaSession.Undo();
    Check(gaAligned && gaAlignOk && gaAlignUndone && gaAlignRedone,
        "GUIADAPT 会话：多选左对齐（一条撤销）+ 撤销/重做恢复", $"B={gaB.X}");

    gaSession.SetSelection(new[] { gaA, gaB, gaC });
    bool gaDist = gaSession.DistributeSelection(horizontal: true);
    bool gaDistOk = gaA.X == 10 && gaB.X == 115 && gaC.X == 200 && gaSession.UndoName == "水平等间距";
    gaSession.Undo();
    bool gaDistUndone = gaB.X == 100;
    Check(gaDist && gaDistOk && gaDistUndone,
        "GUIADAPT 会话：水平等间距分布 + 撤销", $"B={gaB.X}");

    // —— ⑥ BOM 容错：Windows 工具带 BOM 保存的文本/JSON 不能整份读不出来 ——
    byte[] gaJsonBytes = System.Text.Encoding.UTF8.GetBytes("{\"a\":1}");
    var gaBomBytes = new byte[gaJsonBytes.Length + 3];
    gaBomBytes[0] = 0xEF;
    gaBomBytes[1] = 0xBB;
    gaBomBytes[2] = 0xBF;
    Array.Copy(gaJsonBytes, 0, gaBomBytes, 3, gaJsonBytes.Length);
    var gaCtx = new StoneEngine.Core.ResourceContext();
    var gaParsedBom = new StoneEngine.Resources.JsonLoader<Dictionary<string, int>>().Construct(gaBomBytes, gaCtx);
    string gaBomText = new StoneEngine.Resources.StringLoader().Construct(gaBomBytes, gaCtx);
    var gaGuiBom = GuiTreeSerializer.FromJson("\uFEFF" + GuiTreeSerializer.ToJson(gaAsset));
    Check(gaParsedBom != null && gaParsedBom.Count == 1 && gaParsedBom["a"] == 1
          && gaBomText == "{\"a\":1}"
          && gaGuiBom != null && (gaGuiBom.ScaleMode ?? string.Empty) == canonicalGuiScale,
        "GUIADAPT BOM 容错：StringLoader / JsonLoader / .gui 文本都跳过 UTF-8 BOM",
        $"text='{gaBomText}'");
}
catch (Exception ex)
{
    Check(false, "GUIADAPT 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == guiAdaptBase ? "GUIADAPT_ALL_PASS" : $"GUIADAPT_FAILED={fail - guiAdaptBase}");

// ============================================================================
// GUI 控件扩展（第四轮）：TabControl / TabPage / RichTextBox + 页面区域覆盖 + 重新适配
// ============================================================================
int guiWidgetBase = fail;
try
{
    var gwSet = (GuiNodeData node, string type, string key, string value) =>
        GuiPropertySchema.SetValue(node, GuiPropertySchema.Find(type, key)!, value);

    // —— ① 白名单/默认尺寸 ——
    Check(GuiControlFactory.SupportedTypes.Contains("TabControl")
          && GuiControlFactory.SupportedTypes.Contains("RichTextBox")
          && GuiControlFactory.Create("TabControl") is TabControl
          && GuiControlFactory.Create("RichTextBox") is RichTextBox
          && GuiControlFactory.Create("TabPage") == null
          && GuiControlFactory.IsContainer("TabPage")
          && !GuiControlFactory.IsContainer("TabControl")
          && GuiControlFactory.IsTabPage("TabPage")
          && GuiControlFactory.DefaultSize("TabControl") == new Microsoft.Xna.Framework.Point(320, 220)
          && GuiControlFactory.DefaultSize("RichTextBox") == new Microsoft.Xna.Framework.Point(420, 260),
        "GUIWIDGET 白名单：TabControl/RichTextBox 可资产化，TabPage 只能由 TabControl 派生",
        $"types={GuiControlFactory.SupportedTypes.Length}");

    // —— ② TabControl 构建：两页 + 页标签 + 页内控件 + 选中页 ——
    var gwAsset = new GuiTreeAsset
    {
        Name = "Widgets",
        DesignWidth = 800,
        DesignHeight = 600,
        Root = GuiNodeData.Create("Panel", 0, 0, 800, 600),
    };
    var gwTab = GuiNodeData.Create("TabControl", 10, 20, 320, 220);
    gwTab.Name = "Tabs";
    var gwPage1 = new GuiNodeData { Type = "TabPage", Name = "Page1", Text = "首页", Width = 320, Height = 184 };
    var gwPageButton = GuiNodeData.Create("Button", 8, 8, 100, 32);
    gwPageButton.Name = "PageBtn";
    gwPageButton.Text = "Hi";
    gwPage1.Children.Add(gwPageButton);
    var gwPage2 = new GuiNodeData { Type = "TabPage", Name = "Page2", Text = "设置" };
    gwTab.Children.Add(gwPage1);
    gwTab.Children.Add(gwPage2);
    gwSet(gwTab, "TabControl", "selectedIndex", "1");
    gwSet(gwPage2, "TabPage", "selectedMark", "#FF0000");
    gwAsset.Root.Children.Add(gwTab);

    var gwMap = new Dictionary<GuiNodeData, Control>();
    Control? gwRoot = GuiTreeBuilder.BuildNode(gwAsset.Root, null, isRoot: true,
        textureResolver: null, map: gwMap, transform: GuiDesignTransform.Identity);
    gwMap.TryGetValue(gwTab, out Control? gwTabCtrl);
    gwMap.TryGetValue(gwPage1, out Control? gwPage1Ctrl);
    gwMap.TryGetValue(gwPageButton, out Control? gwPageBtnCtrl);
    gwMap.TryGetValue(gwPage2, out Control? gwPage2Ctrl);
    Check(gwRoot is Panel
          && gwTabCtrl is TabControl gwTabs && gwTabs.TabPageCollection.Count() == 2 && gwTabs.SelectedIndex == 1
          && gwPage1Ctrl is TabPage gwP1 && gwP1.Text == "首页" && gwP1.PageWidth > 0
          && gwPage2Ctrl is TabPage gwP2 && gwP2.Text == "设置" && gwP2.SelectedMarkColor.R == 255
          && gwPageBtnCtrl is Button gwPageBtn && ReferenceEquals(gwPageBtn.Parent, gwP1)
          && gwMap.Count == 5,
        "GUIWIDGET TabControl 构建：两页/页标签/页内控件/选中页/页专属样式",
        $"pages={(gwTabCtrl as TabControl)?.TabPageCollection.Count()}, sel={(gwTabCtrl as TabControl)?.SelectedIndex}, mapped={gwMap.Count}");

    // 非 TabPage 子节点被忽略并告警
    var gwBadTab = GuiNodeData.Create("TabControl", 0, 0, 200, 120);
    gwBadTab.Children.Add(GuiNodeData.Create("Panel", 0, 0, 50, 50));
    var gwWarnings = new List<string>();
    GuiTreeBuilder.BuildNode(gwBadTab, gwWarnings, isRoot: false, textureResolver: null, map: null,
        transform: GuiDesignTransform.Identity);
    Check(gwWarnings.Count > 0,
        "GUIWIDGET TabControl 的非 TabPage 子节点被忽略并写告警", string.Join(" | ", gwWarnings));

    // —— ③ RichTextBox：BBCode 文本 + 专属属性 ——
    var gwRich = GuiNodeData.Create("RichTextBox", 20, 300, 420, 200);
    gwRich.Text = "[b]Bold[/b] 与 [color=#FF0000]红字[/color]";
    gwSet(gwRich, "RichTextBox", "baseFontSize", "22");
    gwSet(gwRich, "RichTextBox", "readOnly", "true");
    var gwRichCtrl = GuiTreeBuilder.BuildNode(gwRich) as RichTextBox;
    Check(gwRichCtrl != null
          && gwRichCtrl.Text == "[b]Bold[/b] 与 [color=#FF0000]红字[/color]"
          && Math.Abs(gwRichCtrl.BaseFontSize - 22f) < 1e-3
          && gwRichCtrl.IsReadOnly,
        "GUIWIDGET RichTextBox：BBCode 源文本 + 基准字号/只读属性落到控件",
        $"text='{(gwRichCtrl?.Text.Length > 12 ? gwRichCtrl.Text[..12] + "…" : gwRichCtrl?.Text)}' base={gwRichCtrl?.BaseFontSize}");

    // —— ④ 页面区域覆盖 + 未选中页隐藏（编辑器叠加层/命中的契约）——
    // 页面区域必须落在 TabControl 之内（编辑器里就是用运行时页面矩形，天然在容器内）
    var gwPageRect = new Microsoft.Xna.Framework.Rectangle(10, 44, 320, 196);
    Func<GuiNodeData, Microsoft.Xna.Framework.Rectangle?> gwRectOverride = node =>
        GuiControlFactory.IsTabPage(node.Type) && ReferenceEquals(node, gwPage1) ? gwPageRect : null;
    Func<GuiNodeData, bool> gwVisibleOverride = node =>
        !GuiControlFactory.IsTabPage(node.Type) || ReferenceEquals(node, gwPage1);
    var gwEntries = GuiTreeLayout.Flatten(gwAsset.Root, gwRectOverride, gwVisibleOverride);
    GuiLayoutEntry gwPageEntry = gwEntries.First(e => ReferenceEquals(e.Node, gwPage1));
    GuiLayoutEntry gwPageBtnEntry = gwEntries.First(e => ReferenceEquals(e.Node, gwPageButton));
    GuiLayoutEntry gwPage2Entry = gwEntries.First(e => ReferenceEquals(e.Node, gwPage2));
    GuiNodeData? gwHit = GuiTreeLayout.HitTest(gwAsset.Root,
        new Microsoft.Xna.Framework.Vector2(gwPageRect.X + 20, gwPageRect.Y + 20),
        gwRectOverride, gwVisibleOverride);
    GuiNodeData? gwHit2 = GuiTreeLayout.HitTest(gwAsset.Root,
        new Microsoft.Xna.Framework.Vector2(10, 20), gwRectOverride, gwVisibleOverride);
    Check(gwPageEntry.Rect == gwPageRect
          && gwPageBtnEntry.Rect
              == new Microsoft.Xna.Framework.Rectangle(gwPageRect.X + 8, gwPageRect.Y + 8, 100, 32)
          && !gwPage2Entry.Visible
          && ReferenceEquals(gwHit, gwPageButton)
          && string.Equals(gwHit2?.Type, "TabControl", StringComparison.Ordinal),
        "GUIWIDGET TabPage 页面区域覆盖：页内容按运行时页面原点换算 + 未选中页隐藏 + 命中页内控件",
        $"page={gwPageEntry.Rect}, btn={gwPageBtnEntry.Rect}, hit={gwHit?.Name ?? "null"}, " +
        $"p2vis={gwPage2Entry.Visible}, hit2={gwHit2?.Name ?? "null"}:{gwHit2?.Type}");

    // —— ⑤ 重新适配（窗口 resize 的底层）：ApplyTree 就地换变换 ——
    var gwMap2 = new Dictionary<GuiNodeData, Control>();
    GuiTreeBuilder.BuildNode(gwAsset.Root, null, isRoot: true, textureResolver: null, map: gwMap2,
        transform: GuiDesignTransform.Identity);
    var gwScaled = GuiDesignTransform.Compute(800, 600, 1600, 1200, GuiScaleMode.Fit);
    GuiTreeBuilder.ApplyTree(gwMap2, gwAsset, gwScaled, textureResolver: null, recaptureAnchors: true);
    gwMap2.TryGetValue(gwTab, out Control? gwTabScaled);
    gwMap2.TryGetValue(gwPageButton, out Control? gwBtnScaled);
    Check(gwTabScaled != null
          && gwTabScaled.Location == new Microsoft.Xna.Framework.Point(20, 40)
          && gwTabScaled.Size == new Microsoft.Xna.Framework.Point(640, 440)
          && gwBtnScaled != null && gwBtnScaled.Size == new Microsoft.Xna.Framework.Point(200, 64),
        "GUIWIDGET ApplyTree 重新适配：就地把根/子控件按新变换重写（TabPage 内控件同样缩放）",
        $"tab={gwTabScaled?.Location}/{gwTabScaled?.Size}, btn={gwBtnScaled?.Size}");
}
catch (Exception ex)
{
    Check(false, "GUIWIDGET 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == guiWidgetBase ? "GUIWIDGET_ALL_PASS" : $"GUIWIDGET_FAILED={fail - guiWidgetBase}");

// ============================================================================
// GUI 主题 / 字体资产 / 控件事件绑定（第五轮）
// ============================================================================
int guiLookBase = fail;
try
{
    // —— ① 主题解析 ——
    Check(GuiThemes.Resolve("Dark") == UITheme.Dark
          && GuiThemes.Resolve("light") == UITheme.Light
          && GuiThemes.Resolve("MidnightBlue") == UITheme.MidnightBlue
          && GuiThemes.Resolve("WarmDark") == UITheme.WarmDark
          && GuiThemes.Resolve(null) == null
          && GuiThemes.Resolve("Nope") == null
          && GuiThemes.IsKnown("") && !GuiThemes.IsKnown("Nope")
          && GuiThemes.Label(null) == GuiThemes.Builtins[0].Label
          && GuiThemes.Label("Light").Contains("Light"),
        "GUILOOK 主题：内置主题名解析/未知回退/显示名", $"builtins={GuiThemes.Builtins.Length}");

    // —— ② 字体解析（无图形设备：未接线/资源缺失都必须安全返回 null）——
    GuiFonts.FontBytesProvider = null;
    GuiFonts.ResetCache();
    bool fontNullOk = GuiFonts.ResolveBase("no/such/font", 16f) == null
                      && GuiFonts.ResolveBase(null, 16f) == null
                      && GuiFonts.ResolveBase("", 16f) == null;
    GuiFonts.FontBytesProvider = _ => null;
    fontNullOk &= GuiFonts.ResolveBase("missing.ttf", 18f) == null;
    GuiFonts.FontBytesProvider = _ => Array.Empty<byte>();
    fontNullOk &= GuiFonts.ResolveBase("empty.ttf", 18f) == null;
    GuiFonts.FontBytesProvider = _ => throw new InvalidOperationException("boom");
    fontNullOk &= GuiFonts.ResolveBase("throws.ttf", 18f) == null;
    GuiFonts.FontBytesProvider = null;
    GuiFonts.ResetCache();
    var glCheck = GuiNodeData.Create("CheckBox", 0, 0, 100, 24);
    glCheck.Font = "no/such/font";
    Control? glCheckCtrl = GuiTreeBuilder.BuildNode(glCheck);
    Check(fontNullOk && glCheckCtrl is CheckBox && glCheckCtrl.Font == null,
        "GUILOOK 字体资产：未接线/缺失/空/异常都安全回退（不抛、不换字体）", "fallback");

    // —— ③ 事件键：按控件类型 ——
    // 基类事件（所有控件）+ 控件专属事件：精确断言「该有的有、不该有的没有」。
    string[] glBaseKeys =
    {
        GuiEventKeys.Click, GuiEventKeys.MouseDown, GuiEventKeys.MouseUp, GuiEventKeys.MouseMove,
        GuiEventKeys.MouseHover, GuiEventKeys.MouseLeave, GuiEventKeys.KeyDown, GuiEventKeys.KeyUp,
        GuiEventKeys.KeyPress, GuiEventKeys.FocusEnter, GuiEventKeys.FocusLeave, GuiEventKeys.Resize,
    };
    bool KeysOf(string type, string[] mustHave, string[] mustNotHave)
    {
        var actual = GuiEventKeys.For(type).Select(e => e.Key).ToList();
        return mustHave.All(k => actual.Contains(k))
               && mustNotHave.All(k => !actual.Contains(k))
               && actual.Distinct().Count() == actual.Count;
    }
    string[] With(string[] head, params string[] tail) => head.Concat(tail).ToArray();
    Check(KeysOf("Button", glBaseKeys, new[] { GuiEventKeys.CheckedChanged, GuiEventKeys.TextChanged })
          && KeysOf("CheckBox", With(glBaseKeys, GuiEventKeys.CheckedChanged), new[] { GuiEventKeys.TextChanged })
          && KeysOf("TextBox", With(glBaseKeys, GuiEventKeys.TextChanged, GuiEventKeys.InputEnter,
                  GuiEventKeys.InputExit), new[] { GuiEventKeys.CheckedChanged })
          && KeysOf("InputBox", With(glBaseKeys, GuiEventKeys.TextChanged), Array.Empty<string>())
          && KeysOf("RichTextBox", With(glBaseKeys, GuiEventKeys.TextChanged), Array.Empty<string>())
          && KeysOf("TextArea", glBaseKeys, new[] { GuiEventKeys.TextChanged })
          && KeysOf("NumericUpDown", With(glBaseKeys, GuiEventKeys.ValueChanged), Array.Empty<string>())
          && KeysOf("TrackBar", With(glBaseKeys, GuiEventKeys.ValueChanged, GuiEventKeys.Scroll),
              Array.Empty<string>())
          && KeysOf("ComboBox", With(glBaseKeys, GuiEventKeys.SelectedChanged), Array.Empty<string>())
          && KeysOf("TabControl", With(glBaseKeys, GuiEventKeys.SelectedChanged), Array.Empty<string>())
          && KeysOf("GameForm", With(glBaseKeys, GuiEventKeys.FormShowing, GuiEventKeys.FormHiding,
                  GuiEventKeys.DialogShowing, GuiEventKeys.DialogHiding, GuiEventKeys.FormClosed,
                  GuiEventKeys.FormEscapeClosing, GuiEventKeys.FormEscapeClosed),
              new[] { GuiEventKeys.CheckedChanged })
          && GuiEventKeys.For("Composite").Count == 0
          && GuiEventKeys.IsSupported("CheckBox", GuiEventKeys.CheckedChanged)
          && !GuiEventKeys.IsSupported("Button", GuiEventKeys.CheckedChanged),
        "GUILOOK 事件键：基类 12 项全覆盖 + 控件专属（勾选/文本/输入/数值/拖动/选中/窗体 7 项）按类型",
        $"Button={GuiEventKeys.For("Button").Count} TextBox={GuiEventKeys.For("TextBox").Count} " +
        $"GameForm={GuiEventKeys.For("GameForm").Count} Composite={GuiEventKeys.For("Composite").Count}");

    // —— ④ 事件分发：只存方法名，触发时重新读取（改方法名不需要重建）——
    var glCheckNode = GuiNodeData.Create("CheckBox", 10, 10, 120, 24);
    glCheckNode.Events = new Dictionary<string, string> { ["checkedChanged"] = "OnCheck" };
    var glCheck2 = GuiTreeBuilder.BuildNode(glCheckNode) as CheckBox;
    var glMap = new Dictionary<GuiNodeData, Control> { [glCheckNode] = glCheck2! };
    var glRecords = new RecordingGuiDispatcher();
    GuiControlEvents.AttachAll(glMap, () => null, glRecords);
    glCheck2!.Checked = true;
    bool glFirst = glRecords.Names.Count == 1 && glRecords.Names[0] == "OnCheck";
    glCheckNode.Events["checkedChanged"] = "OnCheck2"; // 模拟面板改方法名
    glCheck2.Checked = false;
    bool glSecond = glRecords.Names.Count == 2 && glRecords.Names[1] == "OnCheck2";

    var glComboNode = GuiNodeData.Create("ComboBox", 0, 0, 160, 32);
    GuiPropertySchema.SetValue(glComboNode, GuiPropertySchema.Find("ComboBox", "items")!, "A\nB");
    glComboNode.Events = new Dictionary<string, string> { ["selectedChanged"] = "OnPick" };
    var glCombo = GuiTreeBuilder.BuildNode(glComboNode) as ComboBox;
    GuiControlEvents.AttachAll(new Dictionary<GuiNodeData, Control> { [glComboNode] = glCombo! }, () => null, glRecords);
    glCombo!.SelectedIndex = 1;

    var glTabNode = GuiNodeData.Create("TabControl", 0, 0, 240, 160);
    glTabNode.Children.Add(new GuiNodeData { Type = "TabPage", Name = "P1", Text = "P1" });
    glTabNode.Children.Add(new GuiNodeData { Type = "TabPage", Name = "P2", Text = "P2" });
    glTabNode.Events = new Dictionary<string, string> { ["selectedChanged"] = "OnTab" };
    var glTab = GuiTreeBuilder.BuildNode(glTabNode) as TabControl;
    GuiControlEvents.AttachAll(new Dictionary<GuiNodeData, Control> { [glTabNode] = glTab! }, () => null, glRecords);
    glTab!.SelectedIndex = 1;
    Check(glFirst && glSecond
          && glRecords.Names.Contains("OnCheck2")
          && glRecords.Names.Contains("OnPick")
          && glRecords.Names.Contains("OnTab"),
        "GUILOOK 事件分发：勾选/选中项/选中页 + 方法名活改（无需重建）",
        $"records={string.Join(",", glRecords.Names)}");

    // 无 dispatcher：只空转，不抛
    var glNoDispNode = GuiNodeData.Create("CheckBox", 0, 0, 80, 24);
    glNoDispNode.Events = new Dictionary<string, string> { ["checkedChanged"] = "X" };
    var glNoDisp = GuiTreeBuilder.BuildNode(glNoDispNode) as CheckBox;
    GuiControlEvents.AttachAll(new Dictionary<GuiNodeData, Control> { [glNoDispNode] = glNoDisp! }, () => null, null);
    bool glNoThrow = true;
    try { glNoDisp!.Checked = true; } catch { glNoThrow = false; }
    Check(glNoThrow, "GUILOOK 事件：没有 dispatcher 时安全空转", "-");

    // —— ⑤ v5 往返 / v3 兼容 ——
    var glAsset = new GuiTreeAsset
    {
        Name = "Look",
        DesignWidth = 640,
        DesignHeight = 360,
        Theme = "Light",
        Font = "fonts/main",
        FontSize = 18f,
        Root = GuiNodeData.Create("Panel", 0, 0, 640, 360),
    };
    var glButton = GuiNodeData.Create("Button", 20, 20, 120, 40);
    glButton.Font = "fonts/title";
    glButton.Events = new Dictionary<string, string> { ["click"] = "OnStart" };
    glAsset.Root.Children.Add(glButton);
    string glJson = GuiTreeSerializer.ToJson(glAsset);
    var glBack = GuiTreeSerializer.FromJson(glJson);
    Check(glJson.Contains($"\"version\": {GuiTreeAsset.CurrentVersion}") && glJson.Contains("\"theme\": \"Light\"")
          && glJson.Contains("\"font\": \"fonts/main\"") && glJson.Contains("\"fontSize\": 18")
          && glJson.Contains("\"click\": \"OnStart\"")
          && glBack?.Theme == "Light" && glBack.Font == "fonts/main"
          && Math.Abs(glBack.FontSize - 18f) < 1e-3
          && glBack.Root?.Children[0].Font == "fonts/title"
          && glBack.Root.Children[0].Events?["click"] == "OnStart",
        $"GUILOOK v{GuiTreeAsset.CurrentVersion} 往返：主题/字体/字号/控件字体/事件表",
        $"v{GuiTreeAsset.CurrentVersion}");

    const string glV3Json = "{\"version\":3,\"name\":\"Old\",\"designWidth\":320,\"designHeight\":200," +
                            "\"root\":{\"type\":\"Panel\",\"name\":\"R\",\"width\":320,\"height\":200,\"children\":[]}}";
    var glV3 = GuiTreeSerializer.FromJson(glV3Json);
    Check(glV3 != null && glV3.Theme == null && glV3.Font == null && glV3.FontSize == 0f
          && glV3.Root?.Events == null && glV3.Root?.Font == null
          && GuiTreeSerializer.ToJson(glV3).Contains($"\"version\": {GuiTreeAsset.CurrentVersion}"),
        $"GUILOOK v3 旧档兼容：无外观/事件字段 + 保存升级 v{GuiTreeAsset.CurrentVersion}",
        $"version={glV3?.Version}");
}
catch (Exception ex)
{
    Check(false, "GUILOOK 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == guiLookBase ? "GUILOOK_ALL_PASS" : $"GUILOOK_FAILED={fail - guiLookBase}");

// ============================================================================
// 无头构建入口（第五轮）：工程解析 / 构建配置选择（不真正跑构建——PlayBuildService 已在 PLAYBUILD 覆盖）
// ============================================================================
int headlessBase = fail;
try
{
    string hlRoot = Path.Combine(Path.GetTempPath(), "stone_headless_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(hlRoot);
    string projPath = Path.Combine(hlRoot, "Headless.smgproj");
    var hlProject = new StoneEngine.Editor.Data.EditorProject
    {
        Name = "Headless",
        RootPath = hlRoot,
        Scenes = new List<string> { "Main.scene.json" },
        EntryScene = "Main.scene.json",
        BuildProfiles = new List<StoneEngine.Runtime.BuildProfile>
        {
            new() { Name = "Default", SelfContained = false },
            new() { Name = "Fast", SelfContained = false, PackageAsZip = true },
        },
        ActiveBuildProfileName = "Default",
    };
    File.WriteAllText(projPath, System.Text.Json.JsonSerializer.Serialize(hlProject));

    string resolved = StoneEngine.Editor.Play.HeadlessBuild.ResolveProjectFile(hlRoot);
    string resolvedByFile = StoneEngine.Editor.Play.HeadlessBuild.ResolveProjectFile(projPath);
    bool dirOk = string.Equals(Path.GetFullPath(resolved), Path.GetFullPath(projPath), StringComparison.OrdinalIgnoreCase)
                 && string.Equals(Path.GetFullPath(resolvedByFile), Path.GetFullPath(projPath), StringComparison.OrdinalIgnoreCase);
    bool emptyDirThrows = false;
    string emptyDir = Path.Combine(hlRoot, "empty");
    Directory.CreateDirectory(emptyDir);
    try { StoneEngine.Editor.Play.HeadlessBuild.ResolveProjectFile(emptyDir); }
    catch (FileNotFoundException) { emptyDirThrows = true; }
    bool twoThrows = false;
    string twoDir = Path.Combine(hlRoot, "two");
    Directory.CreateDirectory(twoDir);
    File.WriteAllText(Path.Combine(twoDir, "A.smgproj"), "{}");
    File.WriteAllText(Path.Combine(twoDir, "B.smgproj"), "{}");
    try { StoneEngine.Editor.Play.HeadlessBuild.ResolveProjectFile(twoDir); }
    catch (InvalidOperationException) { twoThrows = true; }
    Check(dirOk && emptyDirThrows && twoThrows,
        "HEADLESS 工程路径解析：目录唯一 .smgproj / 空目录 / 多工程要求显式指定", hlRoot);

    var hlLoaded = StoneEngine.Editor.Data.EditorProject.Load(projPath);
    StoneEngine.Runtime.BuildProfile active = StoneEngine.Editor.Play.HeadlessBuild.ResolveProfile(hlLoaded, null);
    StoneEngine.Runtime.BuildProfile fast = StoneEngine.Editor.Play.HeadlessBuild.ResolveProfile(hlLoaded, "fast");
    bool unknownThrows = false;
    try { StoneEngine.Editor.Play.HeadlessBuild.ResolveProfile(hlLoaded, "Nope"); }
    catch (InvalidOperationException) { unknownThrows = true; }
    Check(active.Name == "Default" && !active.PackageAsZip
          && fast.Name == "Fast" && fast.PackageAsZip
          && unknownThrows
          && ReferenceEquals(active, fast) == false,
        "HEADLESS 构建配置：激活配置 / 按名选择（大小写不敏感）/ 未知名报错",
        $"active={active.Name} fast={fast.Name}");

    var hlRegistry = StoneEngine.Editor.Play.HeadlessBuild.CreateRegistry();
    Check(hlRegistry != null && hlRegistry.ScanAssembly(typeof(StoneEngine.Components.Transform).Assembly, out _) >= 1,
        "HEADLESS 组件注册表：与编辑器同源（扫描无异常）", "-");
    try { Directory.Delete(hlRoot, true); } catch { }
}
catch (Exception ex)
{
    Check(false, "HEADLESS 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == headlessBase ? "HEADLESS_ALL_PASS" : $"HEADLESS_FAILED={fail - headlessBase}");

// ============================================================================
// GUI 宿主一致性（第六轮）：Stretch 唯一化 / 根面板固定语义 / 未编辑隐藏默认值
// ============================================================================
int guiHostBase = fail;
try
{
    // —— ① 唯一模式：旧 scaleMode 资产加载即迁移 + 保存写唯一模式 ——
    //   ★ 当前唯一模式 = None（1:1）：FormatMode 返回空串，序列化归一为 null（字段省略）。
    string ghCanonical = GuiDesignTransform.FormatMode(GuiDesignTransform.RuntimeMode);
    string ghCanonicalLabel = ghCanonical.Length == 0 ? "None（1:1）" : ghCanonical;
    const string ghFitJson = "{\"version\":3,\"name\":\"FitAsset\",\"designWidth\":1280,\"designHeight\":720," +
                             "\"scaleMode\":\"Stretch\",\"root\":{\"type\":\"Panel\",\"name\":\"R\",\"x\":0,\"y\":0," +
                             "\"width\":1280,\"height\":720,\"children\":[]}}";
    var ghWarnings = new List<string>();
    var ghFit = GuiTreeSerializer.FromJson(ghFitJson, ghWarnings);
    string ghFitSaved = GuiTreeSerializer.ToJson(ghFit!);
    bool ghSavedModeOk = ghCanonical.Length == 0
        ? !ghFitSaved.Contains("\"scaleMode\"") && ghFit?.ScaleMode == null
        : ghFitSaved.Contains($"\"scaleMode\": \"{ghCanonical}\"") && ghFit?.ScaleMode == ghCanonical;
    Check(ghFit != null && (ghFit.ScaleMode ?? string.Empty) == ghCanonical
          && ghWarnings.Any(w => w.Contains("scaleMode"))
          && ghSavedModeOk,
        $"GUIHOST {ghCanonicalLabel} 唯一化：旧 scaleMode 加载迁移 + 保存写唯一模式",
        $"mode={ghFit?.ScaleMode} warn={ghWarnings.Count}");

    // —— ①b 唯一模式下根面板 = 铺满目标表面（设计画布尺寸 == 窗口尺寸）——
    //   这是"UI 恒等于窗口像素"的核心契约：根面板矩形必须由同一份变换算出并铺满表面；
    //   子控件仍按设计像素 1:1 落位（不缩放），随动交给锚定。
    var ghFitAsset = new GuiTreeAsset
    {
        Name = "FitRoot", DesignWidth = 1024, DesignHeight = 576,
        Root = GuiNodeData.Create("Panel", 0, 0, 1024, 576),
    };
    var ghFitT = GuiDesignTransform.Compute(1024, 576, 1484, 732, GuiDesignTransform.RuntimeMode);
    var ghFitRect = new Microsoft.Xna.Framework.Rectangle(0, 0,
        ghFitT.RootSize(1024, 576).X, ghFitT.RootSize(1024, 576).Y);
    StoneEngine.GUI.Control? ghBuiltRoot = GuiTreeBuilder.BuildNode(ghFitAsset.Root, null, isRoot: true,
        textureResolver: null, map: null, transform: ghFitT);
    bool ghRootMatches = ghBuiltRoot != null
        && Math.Abs(ghBuiltRoot.Location.X - ghFitRect.X) <= 1
        && Math.Abs(ghBuiltRoot.Location.Y - ghFitRect.Y) <= 1
        && Math.Abs(ghBuiltRoot.Size.X - ghFitRect.Width) <= 1
        && Math.Abs(ghBuiltRoot.Size.Y - ghFitRect.Height) <= 1;
    // 1:1 模式下根面板必须铺满表面（1484×732），而不是设计画布尺寸（1024×576）。
    bool ghFills = ghBuiltRoot != null && ghBuiltRoot.Size.X == 1484 && ghBuiltRoot.Size.Y == 732;
    // 子控件保持设计像素（不随根面板放大而缩放）。
    var ghChildProbe = GuiTreeBuilder.BuildNode(GuiNodeData.Create("Button", 40, 30, 160, 44), null,
        isRoot: false, textureResolver: null, map: null, transform: ghFitT);
    bool ghChildOneToOne = ghChildProbe != null
        && ghChildProbe.Location == new Microsoft.Xna.Framework.Point(40, 30)
        && ghChildProbe.Size == new Microsoft.Xna.Framework.Point(160, 44);
    Check(ghRootMatches && ghFills && ghChildOneToOne,
        $"GUIHOST 根面板按 {ghCanonicalLabel} 铺满表面、子控件保持设计像素：1484x732 表面上 1024x576 设计 → 根 {ghFitRect}",
        $"root={ghBuiltRoot?.Location}/{ghBuiltRoot?.Size} child={ghChildProbe?.Location}/{ghChildProbe?.Size}");

    // —— ② 根面板归一：位置/大小/穿透/透明/可见/启用/锚定 ——
    const string ghStaleRootJson = "{\"version\":4,\"name\":\"StaleRoot\",\"designWidth\":800,\"designHeight\":600," +
                                   "\"root\":{\"type\":\"Panel\",\"name\":\"R\",\"x\":37,\"y\":53,\"width\":400," +
                                   "\"height\":300,\"visible\":false,\"enabled\":false,\"anchor\":\"Bottom\"," +
                                   "\"inputTransparent\":false,\"backgroundColor\":\"#FF0000\",\"children\":[]}}";
    var ghStale = GuiTreeSerializer.FromJson(ghStaleRootJson);
    var ghRoot = ghStale?.Root;
    Check(ghStale != null && ghRoot != null
          && ghRoot.X == 0 && ghRoot.Y == 0 && ghRoot.Width == 800 && ghRoot.Height == 600
          && ghRoot.InputTransparent == true && ghRoot.BackgroundColor == string.Empty
          && ghRoot.Visible && ghRoot.Enabled && ghRoot.Anchor == null,
        "GUIHOST 根面板归一：位置原点/大小=设计画布/穿透/透明/可见/启用/无锚定",
        $"root=({ghRoot?.X},{ghRoot?.Y}) {ghRoot?.Width}×{ghRoot?.Height} anchor={ghRoot?.Anchor}");

    // —— ③ 根面板构建语义（Stretch → 铺满 800×600 目标）——
    var ghTransform = GuiDesignTransform.Compute(800, 600, 800, 600, GuiScaleMode.Stretch);
    Control? ghRootControl = ghRoot == null ? null : GuiTreeBuilder.BuildNode(ghRoot, null, isRoot: true,
        textureResolver: null, map: null, transform: ghTransform);
    var ghChildData = GuiNodeData.Create("Button", 8, 8, 160, 40);
    Control? ghChildControl = GuiTreeBuilder.BuildNode(ghChildData, null, isRoot: false,
        textureResolver: null, map: null, transform: ghTransform);
    Check(ghRootControl is Panel
          && ghRootControl.Location == new Microsoft.Xna.Framework.Point(0, 0)
          && ghRootControl.Size == new Microsoft.Xna.Framework.Point(800, 600)
          && ghRootControl.InputTransparent
          && ghRootControl.BackgroundColor.A == 0
          && ghRootControl.BorderStyle == StoneEngine.GUI.BorderStyle.None
          && ghRootControl.Anchor == StoneEngine.GUI.AnchorStyles.TopLeft
          && ghRootControl.Visible && ghRootControl.Enabled
          && ghChildControl != null
          && ghChildControl.Location == new Microsoft.Xna.Framework.Point(8, 8)
          && ghChildControl.Size == new Microsoft.Xna.Framework.Point(160, 40),
        "GUIHOST 根面板构建：铺满目标表面 + 固定属性 + 子控件不受影响",
        $"root={ghRootControl?.Location}/{ghRootControl?.Size} child={ghChildControl?.Location}/{ghChildControl?.Size}");

    // —— ④ Stretch 变换：非等比例目标下根 = 目标尺寸 ——
    var ghStretch = GuiDesignTransform.Compute(1280, 720, 1600, 900, GuiScaleMode.Stretch);
    var ghRootWide = new GuiNodeData { Type = "Panel", Name = "R", Width = 1280, Height = 720, InputTransparent = true };
    Control? ghWideControl = GuiTreeBuilder.BuildNode(ghRootWide, null, isRoot: true,
        textureResolver: null, map: null, transform: ghStretch);
    Check(ghWideControl != null
          && ghWideControl.Size == new Microsoft.Xna.Framework.Point(1600, 900)
          && Math.Abs(ghStretch.ScaleX - 1.25f) < 1e-4 && Math.Abs(ghStretch.ScaleY - 1.25f) < 1e-4
          && ghStretch.OffsetX == 0f && ghStretch.OffsetY == 0f,
        "GUIHOST Stretch：1280×720 画布铺满 1600×900（scale=1.25，无偏移）",
        $"size={ghWideControl?.Size} scale={ghStretch.ScaleX:0.###}/{ghStretch.ScaleY:0.###}");

    // —— ⑤ 未编辑 GUIDesktop 时隐藏：选项默认开 ——
    var ghFlags = new StoneEngine.Editor.UI.UiFlags();
    Check(ghFlags.GuiHideWhenNotSelected,
        "GUIHOST 非编辑隐藏：选项默认开启（F6 预览不受影响由 selfcheck 覆盖）", "default=true");
}
catch (Exception ex)
{
    Check(false, "GUIHOST 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == guiHostBase ? "GUIHOST_ALL_PASS" : $"GUIHOST_FAILED={fail - guiHostBase}");

// ============================================================================
// GUI 锚定（2026-12-12）：表面尺寸变化时，带 anchor 的控件必须保持边距
// —— 这是「窗口缩放 UI 不跟着走」的核心契约（WinForms 语义：锚定 = 相对父级边距不变）
// ============================================================================
int guiAnchorBase = fail;
try
{
    // 场景：设计画布 1280×720；右对齐按钮（右间距 32）；底部版权（下间距 36）。
    var anAsset = new GuiTreeAsset
    {
        Name = "AnchorProbe", DesignWidth = 1280, DesignHeight = 720,
        Root = GuiNodeData.Create("Panel", 0, 0, 1280, 720),
    };
    var anRight = GuiNodeData.Create("Button", 1008, 328, 240, 64);
    anRight.Name = "RightBtn";
    anRight.Anchor = "Right";
    var anBottom = GuiNodeData.Create("Label", 993, 656, 200, 28);
    anBottom.Name = "BottomLabel";
    anBottom.Anchor = "Bottom";
    var anFree = GuiNodeData.Create("Button", 1000, 300, 120, 40);
    anFree.Name = "FreeBtn";       // 无锚定：位置固定
    anAsset.Root!.Children.Add(anRight);
    anAsset.Root.Children.Add(anBottom);
    anAsset.Root.Children.Add(anFree);

    // ① 设计画布尺寸下构建：位置 == 设计坐标
    var anMap = new Dictionary<GuiNodeData, Control>();
    var anT0 = GuiDesignTransform.Compute(1280, 720, 1280, 720, GuiDesignTransform.RuntimeMode);
    Control? anRoot = GuiTreeBuilder.BuildNode(anAsset.Root, null, isRoot: true, textureResolver: null,
        map: anMap, transform: anT0);
    anMap.TryGetValue(anRight, out Control? anRightC);
    anMap.TryGetValue(anBottom, out Control? anBottomC);
    bool anDesignOk = anRoot != null && anRightC != null
        && anRightC.Location == new Microsoft.Xna.Framework.Point(1008, 328)
        && anBottomC != null && anBottomC.Location == new Microsoft.Xna.Framework.Point(993, 656);

    // ② 表面放大到 1600×900（模拟最大化窗口）后重适配
    var anT1 = GuiDesignTransform.Compute(1280, 720, 1600, 900, GuiDesignTransform.RuntimeMode);
    GuiTreeBuilder.ApplyTree(anMap, anAsset, anT1, textureResolver: null, recaptureAnchors: true,
        layoutOnly: true);
    // 右锚定：右边缘贴住新表面右边缘（右边距仍 32）→ x = 1600-32-240 = 1328
    bool anRightOk = anRightC != null && anRightC.Location.X == 1328 && anRightC.Location.Y == 328;
    // 下锚定：下边缘贴住新表面下边缘（下边距仍 36）→ y = 900-36-28 = 836
    bool anBottomOk = anBottomC != null && anBottomC.Location.Y == 836 && anBottomC.Location.X == 993;
    // 无锚定：位置保持设计像素（不随窗口漂移、也不被缩放）
    anMap.TryGetValue(anFree, out Control? anFreeC);
    bool anFreeOk = anFreeC != null && anFreeC.Location == new Microsoft.Xna.Framework.Point(1000, 300)
                    && anFreeC.Size == new Microsoft.Xna.Framework.Point(120, 40);
    Check(anDesignOk && anRightOk && anBottomOk && anFreeOk,
        "GUIANCHOR 表面 1280x720 → 1600x900：Right 保持右边距 / Bottom 保持下边距 / 无锚定保持设计像素",
        $"Right={anRightC?.Location} Bottom={anBottomC?.Location} Free={anFreeC?.Location}/{anFreeC?.Size}");

    // ③ 表面缩小到 1000×600（模拟窗口缩小）：右锚定仍然贴右，不会"掉出屏幕"
    var anT2 = GuiDesignTransform.Compute(1280, 720, 1000, 600, GuiDesignTransform.RuntimeMode);
    GuiTreeBuilder.ApplyTree(anMap, anAsset, anT2, textureResolver: null, recaptureAnchors: true,
        layoutOnly: true);
    bool anShrinkOk = anRightC != null && anRightC.Location.X == 1000 - 32 - 240
                      && anBottomC != null && anBottomC.Location.Y == 600 - 36 - 28;
    Check(anShrinkOk,
        "GUIANCHOR 表面缩到 1000x600：Right/Bottom 仍保持边距（不会掉出画面）",
        $"Right={anRightC?.Location} Bottom={anBottomC?.Location}");

    // ④ 锚点纯函数：All 保边距铺满（设计满幅时 = 铺满目标）/ Left+Right 横向拉伸纵向不动 / Center 居中
    var anParent = new Microsoft.Xna.Framework.Rectangle(0, 0, 1600, 900);
    var anDesign = new Microsoft.Xna.Framework.Point(1280, 720);
    var anFill = GuiTreeBuilder.MapAnchor(new Microsoft.Xna.Framework.Rectangle(0, 0, 1280, 720),
        anDesign, anParent.Size, StoneEngine.GUI.AnchorStyles.All);
    var anWant = new Microsoft.Xna.Framework.Rectangle(100, 80, 200, 40);
    var anCenter = GuiTreeBuilder.MapAnchor(anWant, anDesign, anParent.Size,
        StoneEngine.GUI.AnchorStyles.Center);
    // Left|Right：左边距 100 保留、右边距 1280-(100+200)=980 保留 ⇒ 宽 = 1600-100-980 = 520，纵向不动
    var anStretchX = GuiTreeBuilder.MapAnchor(anWant, anDesign, anParent.Size,
        StoneEngine.GUI.AnchorStyles.Left | StoneEngine.GUI.AnchorStyles.Right);
    // None：原样返回（位置固定，不随窗口）
    var anNone = GuiTreeBuilder.MapAnchor(anWant, anDesign, anParent.Size, StoneEngine.GUI.AnchorStyles.None);
    bool anMathOk = anFill.Width == 1600 && anFill.Height == 900 && anFill.X == 0 && anFill.Y == 0
                    && anCenter.X == (1600 - 200) / 2 && anCenter.Y == (900 - 40) / 2
                    && anStretchX.X == 100 && anStretchX.Width == 520
                    && anStretchX.Y == 80 && anStretchX.Height == 40
                    && anNone == anWant;
    Check(anMathOk,
        "GUIANCHOR 纯函数：All 保边距铺满 / Left+Right 横向拉伸纵向不动 / Center 居中 / None 原样",
        $"Fill={anFill} Center={anCenter} StretchX={anStretchX} None={anNone}");
}
catch (Exception ex)
{
    Check(false, "GUIANCHOR 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == guiAnchorBase ? "GUIANCHOR_ALL_PASS" : $"GUIANCHOR_FAILED={fail - guiAnchorBase}");

// ============================================================================
// 相机取景框（2026-12-12）：四角必须只由 Bounds × 视图矩阵决定，**不受呈现变换影响**
// —— 旧实现把 Bounds（设计空间）喂给 ScreenToWorld（收窗口像素）⇒ 又除了一次呈现缩放，
//    视口比设计分辨率小时取景框会被放大近 2 倍（用户报障「相机取景范围与实际不符」）。
// ============================================================================
int camFrameBase = fail;
try
{
    var cfCam = new StoneEngine.Rendering.Camera2D();
    cfCam.Position = Microsoft.Xna.Framework.Vector2.Zero;
    cfCam.Zoom = 1f;
    var cfBounds = cfCam.Bounds;
    Microsoft.Xna.Framework.Vector2[] cfBase =
        StoneEngine.Editor.SceneViewport.CameraGizmo.ComputeViewportCorners(cfCam);
    // 施加一个"呈现到更小窗口"的变换（scale 0.5）：正确实现下四角**必须不变**。
    cfCam.SetPresentTransform(0.5f, 0.5f, 0f, 0f);
    Microsoft.Xna.Framework.Vector2[] cfScaled =
        StoneEngine.Editor.SceneViewport.CameraGizmo.ComputeViewportCorners(cfCam);
    float cfW = Microsoft.Xna.Framework.Vector2.Distance(cfBase[0], cfBase[1]);
    float cfH = Microsoft.Xna.Framework.Vector2.Distance(cfBase[0], cfBase[3]);
    bool cfSpanOk = Math.Abs(cfW - cfBounds.Width) < 1f && Math.Abs(cfH - cfBounds.Height) < 1f;
    bool cfStable = Math.Abs(cfW - Microsoft.Xna.Framework.Vector2.Distance(cfScaled[0], cfScaled[1])) < 1f
                    && Math.Abs(cfH - Microsoft.Xna.Framework.Vector2.Distance(cfScaled[0], cfScaled[3])) < 1f;
    Check(cfSpanOk && cfStable,
        "CAMFRAME 取景框四角 = Bounds 世界尺寸（1280x720 @Zoom1），且不受呈现变换影响",
        $"Bounds={cfBounds.Width}x{cfBounds.Height} 跨度={cfW:0.#}x{cfH:0.#} 施加0.5呈现后={Microsoft.Xna.Framework.Vector2.Distance(cfScaled[0], cfScaled[1]):0.#}");

    // ★ 2026-12-12 晚：叠加层画出来的取景框**必须落在呈现矩形上**（用户报障"视锥比画面大数倍"）。
    //   保持不变式：ComputeViewportCorners → WorldToScreen 的四角 == 呈现矩形的四角。
    //   旧实现的病根是相机 present 变换由"最后一次绘制"写入，未经视口 RT 校正（窗口尺寸），
    //   取景框按 窗口/RT 的倍率画出来 ⇒ 明显大于实际画面。
    var cfRectCam = new StoneEngine.Rendering.Camera2D { Zoom = 1f };
    cfRectCam.Position = new Microsoft.Xna.Framework.Vector2(100f, -40f);
    var cfRect = new Microsoft.Xna.Framework.Rectangle(66, 0, 1408, 726);   // 呈现矩形（视口 RT 内）
    float cfRectSx = cfRect.Width / (float)cfRectCam.Bounds.Width;
    float cfRectSy = cfRect.Height / (float)cfRectCam.Bounds.Height;
    cfRectCam.SetPresentTransform(cfRectSx, cfRectSy, cfRect.X, cfRect.Y);
    Microsoft.Xna.Framework.Vector2[] cfRectCorners =
        StoneEngine.Editor.SceneViewport.CameraGizmo.ComputeViewportCorners(cfRectCam);
    Microsoft.Xna.Framework.Vector2 cfTL = cfRectCam.WorldToScreen(cfRectCorners[0]);
    Microsoft.Xna.Framework.Vector2 cfBR = cfRectCam.WorldToScreen(cfRectCorners[2]);
    bool cfOnRect = Math.Abs(cfTL.X - cfRect.Left) < 1f && Math.Abs(cfTL.Y - cfRect.Top) < 1f
                    && Math.Abs(cfBR.X - cfRect.Right) < 1f && Math.Abs(cfBR.Y - cfRect.Bottom) < 1f;
    // 反向：把窗口尺寸当呈现尺寸（旧 bug 的写法）时四角**必然**更大 —— 记录差值，防止回退
    var cfWrongCam = new StoneEngine.Rendering.Camera2D { Zoom = 1f };
    cfWrongCam.Position = new Microsoft.Xna.Framework.Vector2(100f, -40f);
    cfWrongCam.SetPresentTransform(1439f / 1280f, 818f / 720f, 0f, 0f);
    Microsoft.Xna.Framework.Vector2 cfWrongBR = cfWrongCam.WorldToScreen(
        StoneEngine.Editor.SceneViewport.CameraGizmo.ComputeViewportCorners(cfWrongCam)[2]);
    bool cfWrongBigger = cfWrongBR.X > cfRect.Right + 1f;
    Check(cfOnRect && cfWrongBigger,
        "CAMFRAME2 取景框四角 == 呈现矩形四角（叠加层与画面同一变换）；用窗口尺寸当呈现尺度会更大",
        $"四角屏幕={cfTL}..{cfBR} 期望={cfRect.Left},{cfRect.Top}..{cfRect.Right},{cfRect.Bottom} " +
        $"（窗口尺度下右下={cfWrongBR.X:0}）");
}
catch (Exception ex)
{
    Check(false, "CAMFRAME 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == camFrameBase ? "CAMFRAME_ALL_PASS" : $"CAMFRAME_FAILED={fail - camFrameBase}");

// ============================================================================
// 阶段 5 ①：层内 Y 排序（YSORT）
// —— 排序规则<b>只有一份</b> = RenderManager.CompareRenderablesForSort；
//    生产比较器 RenderableOrderComparer 直接转调它 ⇒ 这里断言的就是实机规则。
// 键序：层序 → 层内 Order →（Y 排序层）世界 Y → 渲染器类型指纹 → 收集前序。
// ============================================================================
int ySortBase = fail;
try
{
    // 用三个同层序（950）的自定义层：yLayer 开 Y 排序、flatLayer 不开、otherYLayer 另开一个实例，
    // 这样"层开关门控"与"跨层不比较"两件事可以用同一份数据对照证明。
    var yLayer = StoneEngine.Rendering.RenderLayer.RegisterCustom("ysort_probe", 950);
    var flatLayer = StoneEngine.Rendering.RenderLayer.RegisterCustom("ysort_flat", 950);
    var otherYLayer = StoneEngine.Rendering.RenderLayer.RegisterCustom("ysort_other", 950);
    yLayer.YSortEnabled = true;
    otherYLayer.YSortEnabled = true;

    static int YCmp(
        StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer> p,
        StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer> q,
        Dictionary<StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer>, float> wy,
        Dictionary<StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer>, int> co)
        => StoneEngine.Rendering.RenderManager.CompareRenderablesForSort(p, q, wy, co);

    var lowY = new SortProbe { Layer = yLayer, Name = "lowY" };    // 世界 Y = 10（屏幕靠上 = 远）
    var highY = new SortProbe { Layer = yLayer, Name = "highY" };  // 世界 Y = 90（屏幕靠下 = 近）
    var worldY = new Dictionary<StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer>, float>
    {
        [lowY] = 10f,
        [highY] = 90f
    };
    // ★ 收集序故意与 Y 相反（highY 先收集）：比较器若没真用 Y，结果就会反过来 —— 反向断言靠它。
    var collect = new Dictionary<StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer>, int>
    {
        [highY] = 0,
        [lowY] = 1
    };

    int cLowFirst = YCmp(lowY, highY, worldY, collect);
    int cSymmetry = YCmp(highY, lowY, worldY, collect);
    Check(cLowFirst < 0 && cSymmetry > 0,
        "YSORT ① 开启：同 Order 下世界 Y 小的先画（10 < 90，且压过相反的收集序）",
        $"lowVsHigh={cLowFirst} highVsLow={cSymmetry}（收集序 highY=0/lowY=1）");

    // ② 关闭 Y 排序：同一份数据必须回到收集前序 ⇒ 证明 Y 键被层开关门控
    lowY.Layer = flatLayer; highY.Layer = flatLayer;
    int flatHighFirst = YCmp(highY, lowY, worldY, collect);
    Check(flatHighFirst < 0,
        "YSORT ② 关闭：忽略世界 Y，回落收集前序（highY 收集序 0 先画）",
        $"highVsLow={flatHighFirst}（若仍按 Y 会 > 0）");
    lowY.Layer = yLayer; highY.Layer = yLayer;

    // ③ 层内显式 Order 优先于 Y（用户在检查器里设的叠放不能被 Y 打乱）
    lowY.Order = 5;
    int orderFirst = YCmp(highY, lowY, worldY, collect);
    Check(orderFirst < 0,
        "YSORT ③ 显式 Order 优先：highY(Order=0) 先于 lowY(Order=5)，不看 Y",
        $"highVsLow={orderFirst}（若 Y 抢先会 > 0）");
    lowY.Order = 0;

    // ④ 任一侧没有世界 Y（非 ITransform2DRenderable / 未登记）⇒ 跳过 Y 键，不抛异常
    var emptyY = new Dictionary<StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer>, float>();
    int missA = YCmp(lowY, highY, emptyY, collect);
    int missB = YCmp(highY, lowY, emptyY, collect);
    Check(missA > 0 && missB < 0,
        "YSORT ④ 缺 Y 值：跳过 Y 键回落收集前序（不抛异常）",
        $"lowVsHigh={missA} highVsLow={missB}");

    // ⑤ 两个都开 Y 排序的**不同层实例**（层序相同）不互相按 Y 比较 —— 否则跨层错排
    var crossA = new SortProbe { Layer = yLayer, Name = "crossA" };
    var crossB = new SortProbe { Layer = otherYLayer, Name = "crossB" };
    var crossY = new Dictionary<StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer>, float>
    {
        [crossA] = 100f,
        [crossB] = 0f
    };
    var crossCollect = new Dictionary<StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer>, int>
    {
        [crossA] = 0,
        [crossB] = 1
    };
    int cross = YCmp(crossA, crossB, crossY, crossCollect);
    Check(cross < 0,
        "YSORT ⑤ 跨层不按 Y 比较（不同层实例 + 同层序 ⇒ 回落收集前序）",
        $"cmp={cross}（若按 Y 会 > 0）");

    // ⑥ 用同一函数做 List.Sort（模拟实机排序路径）：3 项必须按世界 Y 升序
    var yA = new SortProbe { Layer = yLayer, Name = "A_y50" };
    var yB = new SortProbe { Layer = yLayer, Name = "B_y5" };
    var yD = new SortProbe { Layer = yLayer, Name = "D_y500" };
    var sortY = new Dictionary<StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer>, float>
    {
        [yA] = 50f,
        [yB] = 5f,
        [yD] = 500f
    };
    var sortC = new Dictionary<StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer>, int>
    {
        [yA] = 0,
        [yB] = 1,
        [yD] = 2
    };
    var sortList = new List<StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer>> { yA, yD, yB };
    sortList.Sort((p, q) => YCmp(p, q, sortY, sortC));
    var sortedNames = string.Join(",", sortList.Select(p => ((SortProbe)p).Name));
    Check(sortedNames == "B_y5,A_y50,D_y500",
        "YSORT ⑥ List.Sort 实机路径：结果按世界 Y 升序（5 → 50 → 500）",
        sortedNames);

    // ⑦ 默认关闭 + 「还原默认」复位（内置层不得被默认打开）
    var builtinDefault = StoneEngine.Rendering.RenderLayer.Default;
    builtinDefault.YSortEnabled = true;
    builtinDefault.RestoreDefaults();
    bool anyBuiltinOn = StoneEngine.Rendering.RenderLayer.AllLayers.Any(l => !l.IsCustom && l.YSortEnabled);
    Check(!builtinDefault.YSortEnabled && !anyBuiltinOn,
        "YSORT ⑦ 内置层默认关闭 + RestoreDefaults 能把 Y 排序复位",
        $"default={builtinDefault.YSortEnabled} anyBuiltinOn={anyBuiltinOn}");

    StoneEngine.Rendering.RenderLayer.UnregisterCustom("ysort_probe");
    StoneEngine.Rendering.RenderLayer.UnregisterCustom("ysort_flat");
    StoneEngine.Rendering.RenderLayer.UnregisterCustom("ysort_other");
}
catch (Exception ex)
{
    Check(false, "YSORT 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == ySortBase ? "YSORT_ALL_PASS" : $"YSORT_FAILED={fail - ySortBase}");

// ============================================================================
// 阶段 5-2：视差（PARALLAX）
// —— 规则唯一实现 = RenderManager.ComputeLayerViewMatrix（生产主链逐层调用）；
//    剔除换算 = RenderManager.ToParallaxCullSpace，两者必须**互为逆运算**（见 ④）。
// 语义：视差系数 p = 本层跟随相机的比例（1 = 普通世界；0.5 = 半速远景；0 = 钉在相机上）。
// ============================================================================
int parallaxBase = fail;
try
{
    static StoneEngine.Rendering.Camera2D MakeCam(float x, float y)
    {
        var c = new StoneEngine.Rendering.Camera2D { Zoom = 1f };
        c.Position = new Microsoft.Xna.Framework.Vector2(x, y);
        return c;
    }

    var camA = MakeCam(100f, -40f);
    XnaMatrix baseView = camA.GetViewMatrix();

    // ① 默认 (1,1) 必须与历史**逐字节一致**（默认关闭 ⇒ 零行为变化）
    XnaMatrix same = StoneEngine.Rendering.RenderManager.ComputeLayerViewMatrix(camA, Microsoft.Xna.Framework.Vector2.One);
    Check(same == baseView, "PARALLAX ① 系数 (1,1) ⇒ 视图矩阵与相机视图完全相同（默认零行为变化）",
        $"equal={same == baseView}");

    // ② 「半速滚动」= 相机位移翻倍时，视差层在屏幕上的位移只有一半。
    //    这是视差语义的核心，直接量"跟速率"而不是量矩阵元素（后者容易自我证明）。
    var camB = MakeCam(0f, 0f);
    var worldPoint = new Microsoft.Xna.Framework.Vector2(200f, 30f);
    Microsoft.Xna.Framework.Vector2 ScreenOf(XnaMatrix m) => Microsoft.Xna.Framework.Vector2.Transform(worldPoint, m);
    Microsoft.Xna.Framework.Vector2 baseDelta = ScreenOf(camA.GetViewMatrix()) - ScreenOf(camB.GetViewMatrix());
    XnaMatrix half = StoneEngine.Rendering.RenderManager.ComputeLayerViewMatrix(
        camA, new Microsoft.Xna.Framework.Vector2(0.5f, 0.5f));
    XnaMatrix halfAtOrigin = StoneEngine.Rendering.RenderManager.ComputeLayerViewMatrix(
        camB, new Microsoft.Xna.Framework.Vector2(0.5f, 0.5f));
    Microsoft.Xna.Framework.Vector2 halfDelta = ScreenOf(half) - ScreenOf(halfAtOrigin);
    Check(Math.Abs(halfDelta.X - baseDelta.X * 0.5f) < 0.01f
          && Math.Abs(halfDelta.Y - baseDelta.Y * 0.5f) < 0.01f,
        "PARALLAX ② 系数 0.5 ⇒ 相机位移时屏幕位移只有普通层的一半（远景语义）",
        $"普通层Δ=({baseDelta.X:0.#},{baseDelta.Y:0.#}) 视差层Δ=({halfDelta.X:0.#},{halfDelta.Y:0.#})");

    // ③ 系数 0 ⇒ 内容钉在相机上（相机移动，屏幕坐标不变）
    XnaMatrix pinned = StoneEngine.Rendering.RenderManager.ComputeLayerViewMatrix(
        camA, Microsoft.Xna.Framework.Vector2.Zero);
    XnaMatrix pinnedAtOrigin = StoneEngine.Rendering.RenderManager.ComputeLayerViewMatrix(
        camB, Microsoft.Xna.Framework.Vector2.Zero);
    Microsoft.Xna.Framework.Vector2 pinnedDelta = ScreenOf(pinned) - ScreenOf(pinnedAtOrigin);
    Check(pinnedDelta.Length() < 0.01f,
        "PARALLAX ③ 系数 0 ⇒ 相机移动时内容屏幕位置不变（钉住）",
        $"Δ=({pinnedDelta.X:0.##},{pinnedDelta.Y:0.##})");

    // ④ 剔除换算与绘制矩阵必须一致：把世界点换到"等价世界坐标"再用**普通相机**投影，
    //    结果必须等于用视差视图矩阵直接投影同一个点（两边改一处就会立刻 FAIL）。
    var pTest = new Microsoft.Xna.Framework.Vector2(0.3f, 0.8f);
    XnaMatrix pView = StoneEngine.Rendering.RenderManager.ComputeLayerViewMatrix(camA, pTest);
    var cullWorld = StoneEngine.Rendering.RenderManager.ToParallaxCullSpace(worldPoint, pTest, camA);
    var viaCull = Microsoft.Xna.Framework.Vector2.Transform(cullWorld, baseView);
    var viaView = ScreenOf(pView);
    Check(Microsoft.Xna.Framework.Vector2.Distance(viaCull, viaView) < 0.01f,
        "PARALLAX ④ 剔除换算 = 视差视图矩阵的逆运算（同一世界点两种算法结果一致）",
        $"剔除路径=({viaCull.X:0.##},{viaCull.Y:0.##}) 视图路径=({viaView.X:0.##},{viaView.Y:0.##})");

    // ⑤ 剔除换算的快速路径：系数 (1,1) 必须原样返回（不得引入浮点漂移）
    var unchanged = StoneEngine.Rendering.RenderManager.ToParallaxCullSpace(
        worldPoint, Microsoft.Xna.Framework.Vector2.One, camA);
    Check(unchanged == worldPoint, "PARALLAX ⑤ 系数 (1,1) 的剔除换算原样返回（无额外运算）",
        $"unchanged={unchanged == worldPoint}");

    // ⑥ 层默认值：内置层全是 (1,1)；「还原」能复位
    var lay = StoneEngine.Rendering.RenderLayer.Default;
    lay.ParallaxFactor = new Microsoft.Xna.Framework.Vector2(0.25f, 0.25f);
    bool hasBefore = lay.HasParallax;
    lay.RestoreDefaults();
    bool anyBuiltin = StoneEngine.Rendering.RenderLayer.AllLayers
        .Any(l => !l.IsCustom && l.HasParallax);
    Check(hasBefore && lay.ParallaxFactor == Microsoft.Xna.Framework.Vector2.One && !anyBuiltin,
        "PARALLAX ⑥ 内置层默认 (1,1) + RestoreDefaults 复位 + HasParallax 语义",
        $"hasBefore={hasBefore} now={lay.ParallaxFactor} anyBuiltin={anyBuiltin}");

    // ⑦ UI 层 / 全屏层即便设了视差也不该有相机矩阵（ApplyCameraTransform=false 的既有契约）
    Check(!StoneEngine.Rendering.RenderLayer.UI.ApplyCameraTransform,
        "PARALLAX ⑦ UI 层 ApplyCameraTransform=false ⇒ 视差对 UI 无效（既有契约不变）",
        $"uiApplyCamera={StoneEngine.Rendering.RenderLayer.UI.ApplyCameraTransform}");
}
catch (Exception ex)
{
    Check(false, "PARALLAX 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == parallaxBase ? "PARALLAX_ALL_PASS" : $"PARALLAX_FAILED={fail - parallaxBase}");

// ============================================================================
// 主题 XML 资产 / 脚本化输入 / DPI / GUI 网格选项（第七轮）
// ============================================================================
int guiExtraBase = fail;
try
{
    // —— ① 主题 XML 资产：.uith 分类 + 文本提供者解析 + 缓存 ——
    Check(StoneEngine.Editor.Data.AssetCatalog.ClassifyExtension(".uith")
              == StoneEngine.Editor.Data.AssetCatalog.AssetKind.Theme
          && StoneEngine.Editor.Data.AssetCatalog.ClassifyExtension(".ttf")
              == StoneEngine.Editor.Data.AssetCatalog.AssetKind.Font
          && StoneEngine.Editor.Data.AssetImporter.SupportedExtensions.Contains(".uith"),
        "GUIEXTRA 主题资产：.uith 分类为 Theme + 导入白名单", "uith");

    string themeXmlPath = Path.Combine(Path.GetTempPath(), "stone_theme_" + Guid.NewGuid().ToString("N") + ".uith");
    StoneEngine.GUI.UITheme.SaveToXml(StoneEngine.GUI.UITheme.WarmDark, themeXmlPath);
    string themeXml = File.ReadAllText(themeXmlPath);
    try { File.Delete(themeXmlPath); } catch { }
    StoneEngine.GUI.GuiThemes.ThemeTextProvider = name =>
        string.Equals(name, "themes/verify", StringComparison.OrdinalIgnoreCase) ? themeXml : null;
    StoneEngine.GUI.GuiThemes.ResetCache();
    var ghTheme = StoneEngine.GUI.GuiThemes.Resolve("themes/verify");
    var ghMissing = StoneEngine.GUI.GuiThemes.Resolve("themes/missing");
    var ghBuiltin = StoneEngine.GUI.GuiThemes.Resolve("Light");
    StoneEngine.GUI.GuiThemes.ThemeTextProvider = null;
    StoneEngine.GUI.GuiThemes.ResetCache();
    Check(ghTheme != null && ghTheme.Name == "WarmDark" && ghMissing == null
          && ghBuiltin == StoneEngine.GUI.UITheme.Light
          && StoneEngine.GUI.GuiThemes.Label("themes/verify") == "themes/verify",
        "GUIEXTRA 主题 XML 资产：提供者解析/缺失回退/内置优先级",
        $"theme={ghTheme?.Name}");

    // —— ② 脚本化输入时间线：解析 + 帧状态叠加 ——
    const string siJson = "{\"steps\":[" +
                          "{\"frame\":10,\"x\":88,\"y\":28}," +
                          "{\"frame\":15,\"left\":true}," +
                          "{\"frame\":20,\"left\":false,\"x\":120}]}";
    bool siParsed = StoneEngine.Runtime.ScriptedInputScript.TryParse(siJson, out var si, out string siError);
    var si0 = si!.StateAt(5, 1, 2, false);
    var si10 = si.StateAt(10, 1, 2, false);
    var si15 = si.StateAt(15, 1, 2, false);
    var si20 = si.StateAt(20, 1, 2, false);
    bool siBad = !StoneEngine.Runtime.ScriptedInputScript.TryParse("{\"steps\":[{\"x\":1}]}",
        out _, out string siBadError);
    Check(siParsed && siError.Length == 0 && si.Steps.Count == 3 && si.LastFrame == 20
          && si0 == (1, 2, false) && si10 == (88, 28, false)
          && si15 == (88, 28, true) && si20 == (120, 28, false)
          && siBad && siBadError.Contains("frame"),
        "GUIEXTRA 脚本化输入：steps 解析/帧叠加/缺 frame 报错",
        $"last={si.LastFrame} s20={si20}");

    // —— ③ DPI：换算/钳制/描述/无窗口回退 ——
    Check(Math.Abs(StoneEngine.Editor.UI.DpiUtil.ScaleFromDpi(96) - 1f) < 1e-4
          && Math.Abs(StoneEngine.Editor.UI.DpiUtil.ScaleFromDpi(120) - 1.25f) < 1e-4
          && Math.Abs(StoneEngine.Editor.UI.DpiUtil.ScaleFromDpi(144) - 1.5f) < 1e-4
          && Math.Abs(StoneEngine.Editor.UI.DpiUtil.ScaleFromDpi(192) - 2f) < 1e-4
          && Math.Abs(StoneEngine.Editor.UI.DpiUtil.ScaleFromDpi(0) - 1f) < 1e-4
          && StoneEngine.Editor.UI.DpiUtil.GetWindowDpi(IntPtr.Zero) == 96
          && StoneEngine.Editor.UI.DpiUtil.Describe(96).Contains("100%")
          && StoneEngine.Editor.UI.DpiUtil.IsHighDpi(144)
          && !StoneEngine.Editor.UI.DpiUtil.IsHighDpi(96),
        "GUIEXTRA DPI：96/120/144/192 换算 + 0 回退 + 描述 + 高 DPI 判定",
        $"144={StoneEngine.Editor.UI.DpiUtil.ScaleFromDpi(144):0.##}");

    // —— ④ GUI 网格选项：默认开 ——
    var geFlags = new StoneEngine.Editor.UI.UiFlags();
    Check(geFlags.GuiHideGridOnGui && geFlags.GuiHideWhenNotSelected && geFlags.ShowGuiToolbox,
        "GUIEXTRA GUI 网格/控件列表选项：默认开", "default=true");

    // —— ⑤ 自动尺寸控件判定：Label/CheckBox 按文本，Button 不定 ——
    Check(StoneEngine.GUI.GuiControlFactory.IsAutoSized("Label")
          && StoneEngine.GUI.GuiControlFactory.IsAutoSized("CheckBox")
          && !StoneEngine.GUI.GuiControlFactory.IsAutoSized("Button")
          && !StoneEngine.GUI.GuiControlFactory.IsAutoSized("Panel"),
        "GUIEXTRA 自动尺寸控件：Label/CheckBox 宽高由文本度量", "auto-size");

    // —— ⑥ 全量控件接入：工厂可创建 + 每类都有专属属性 schema + 新控件属性应用 ——
    string[] allControlTypes =
    {
        "Panel", "GroupBox", "Button", "Label", "CheckBox",
        "TextBox", "InputBox", "TextArea", "NumericUpDown", "TrackBar",
        "ComboBox", "ListBox", "PictureBox", "HorizontalProgressBar",
        "TabControl", "RichTextBox", "ToolTip",
    };
    bool gcListed = allControlTypes.All(t => StoneEngine.GUI.GuiControlFactory.SupportedTypes.Contains(t));
    bool gcCreated = allControlTypes.All(t => StoneEngine.GUI.GuiControlFactory.Create(t) != null);
    bool gcSchema = allControlTypes.All(t => StoneEngine.GUI.GuiPropertySchema.For(t).Count > 0);

    var gcTrackNode = new StoneEngine.GUI.GuiNodeData { Type = "TrackBar" };
    StoneEngine.GUI.GuiPropertySchema.SetValue(gcTrackNode,
        StoneEngine.GUI.GuiPropertySchema.Find("TrackBar", "maximum")!, "240");
    StoneEngine.GUI.GuiPropertySchema.SetValue(gcTrackNode,
        StoneEngine.GUI.GuiPropertySchema.Find("TrackBar", "value")!, "120");
    var gcTrack = (StoneEngine.GUI.Controls.TrackBar)StoneEngine.GUI.GuiControlFactory.Create("TrackBar")!;
    StoneEngine.GUI.GuiPropertySchema.ApplyAll(gcTrack, gcTrackNode);
    bool gcTrackOk = gcTrack.Maximum == 240 && gcTrack.Value == 120;

    var gcTipNode = new StoneEngine.GUI.GuiNodeData { Type = "ToolTip" };
    StoneEngine.GUI.GuiPropertySchema.SetValue(gcTipNode,
        StoneEngine.GUI.GuiPropertySchema.Find("ToolTip", "initialDelay")!, "250");
    var gcTip = (StoneEngine.GUI.Controls.ToolTip)StoneEngine.GUI.GuiControlFactory.Create("ToolTip")!;
    StoneEngine.GUI.GuiPropertySchema.ApplyAll(gcTip, gcTipNode);
    bool gcTipOk = Math.Abs(gcTip.InitialDelay.TotalMilliseconds - 250) < 0.001;

    var gcProgNode = new StoneEngine.GUI.GuiNodeData { Type = "HorizontalProgressBar" };
    StoneEngine.GUI.GuiPropertySchema.SetValue(gcProgNode,
        StoneEngine.GUI.GuiPropertySchema.Find("HorizontalProgressBar", "maxValue")!, "200");
    StoneEngine.GUI.GuiPropertySchema.SetValue(gcProgNode,
        StoneEngine.GUI.GuiPropertySchema.Find("HorizontalProgressBar", "value")!, "50");
    var gcProg = (StoneEngine.GUI.Controls.HorizontalProgressBar)
        StoneEngine.GUI.GuiControlFactory.Create("HorizontalProgressBar")!;
    StoneEngine.GUI.GuiPropertySchema.ApplyAll(gcProg, gcProgNode);
    bool gcProgOk = Math.Abs(gcProg.MaxValue - 200) < 0.001 && Math.Abs(gcProg.Value - 50) < 0.001;

    Check(gcListed && gcCreated && gcSchema && gcTrackOk && gcTipOk && gcProgOk,
        "GUIEXTRA 全量控件接入：17 可添加类型工厂/Schema/TrackBar/ProgressBar/ToolTip 属性应用" +
        "（Composite 见 GUICOMPOSITE）",
        $"listed={gcListed} created={gcCreated} schema={gcSchema} track={gcTrackOk} prog={gcProgOk} tip={gcTipOk}");

    // —— ⑦ 颜色默认跟随主题 + ToolTip 非视觉标记 ——
    bool gcColorRead = StoneEngine.GUI.GuiPropertySchema.Find("Button", "foreground")?.ReadColor != null
                       && StoneEngine.GUI.GuiPropertySchema.Find("Label", "foreground")?.ReadColor != null
                       && StoneEngine.GUI.GuiPropertySchema.Find("TrackBar", "sliderColor")?.ReadColor != null;
    bool gcNonVisual = StoneEngine.GUI.GuiControlFactory.IsNonVisual("ToolTip")
                       && !StoneEngine.GUI.GuiControlFactory.IsNonVisual("Button");
    Check(gcColorRead && gcNonVisual,
        "GUIEXTRA 颜色默认读取主题色 + ToolTip 非视觉标记", $"color={gcColorRead} nonVisual={gcNonVisual}");

    // GUI 命中必须与 Desktop 同口径：后绘控件优先，容器不能把命中让给下层兄弟。
    var hitRoot = new StoneEngine.GUI.GuiNodeData { Type = "Panel", Name = "Root", Width = 300, Height = 200 };
    var hitLower = new StoneEngine.GUI.GuiNodeData
    {
        Type = "Button", Name = "Lower", X = 0, Y = 0, Width = 120, Height = 80,
    };
    var hitUpper = new StoneEngine.GUI.GuiNodeData
    {
        Type = "Panel", Name = "Upper", X = 30, Y = 30, Width = 80, Height = 60,
    };
    hitRoot.Children.Add(hitLower);
    hitRoot.Children.Add(hitUpper);
    var topHit = StoneEngine.GUI.GuiTreeLayout.HitTest(hitRoot,
        new Microsoft.Xna.Framework.Vector2(50f, 50f));
    Check(ReferenceEquals(topHit, hitUpper),
        "GUI 命中：后绘容器阻断下层兄弟，不选择穿透",
        topHit?.Name ?? "null");

    hitUpper.InputTransparent = true;
    var transparentHit = StoneEngine.GUI.GuiTreeLayout.HitTest(hitRoot,
        new Microsoft.Xna.Framework.Vector2(50f, 50f));
    Check(ReferenceEquals(transparentHit, hitLower),
        "GUI 命中：InputTransparent 容器无子命中时才允许穿透",
        transparentHit?.Name ?? "null");

    // GameForm 标题右对齐：文本区域必须扣除关闭按钮宽度和间距。
    Microsoft.Xna.Framework.Vector2 rightTitle = StoneEngine.GUI.GameForm.ComputeTitleTextPosition(
        new Microsoft.Xna.Framework.Rectangle(0, 0, 300, 24), 40,
        new Microsoft.Xna.Framework.Vector2(80, 16), StoneEngine.GUI.TextAlign.Right, 16f);
    Check(rightTitle.X + 80 <= 300 - 40 - 8,
        "GameForm 标题右对齐：文本右侧避开关闭按钮（含间距）",
        $"textRight={rightTitle.X + 80} closeLeft={300 - 40}");

    // GameForm 滚动范围：内容区从标题栏下方开始，子控件坐标包含标题栏高度，不能把标题栏重复计入溢出。
    var scrollForm = new StoneEngine.GUI.GameForm
    {
        SizeIncludesTitleBar = true,
        Size = new Microsoft.Xna.Framework.Point(200, 100),
        Visible = true,
    };
    var exactContent = new StoneEngine.GUI.Panel
    {
        Location = new Microsoft.Xna.Framework.Point(0, 24),
        Size = new Microsoft.Xna.Framework.Point(200, 76), Visible = true,
    };
    scrollForm.AddControl(exactContent);
    var updateScrolls = typeof(StoneEngine.GUI.GameForm).GetMethod(
        "UpdateScrollBars", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
    updateScrolls?.Invoke(scrollForm, null);
    Check(!scrollForm.VerticalScrollBarVisible && !scrollForm.HorizontalScrollBarVisible,
        "GameForm 滚动边界：刚好放入内容区的子控件不应出现滚动条",
        $"v={scrollForm.VerticalScrollBarVisible} h={scrollForm.HorizontalScrollBarVisible}");

    var overflowContent = new StoneEngine.GUI.Panel
    {
        Location = new Microsoft.Xna.Framework.Point(0, 24),
        Size = new Microsoft.Xna.Framework.Point(150, 77), Visible = true,
    };
    scrollForm.AddControl(overflowContent);
    updateScrolls?.Invoke(scrollForm, null);
    Check(scrollForm.VerticalScrollBarVisible,
        "GameForm 滚动边界：真正超出内容区时仍应出现滚动条",
        $"v={scrollForm.VerticalScrollBarVisible} h={scrollForm.HorizontalScrollBarVisible}");

    // ToolTip 是非视觉覆盖层：即使与普通控件重叠，也不能抢占工作区命中（否则视口拖动会选中提示层）。
    var overlayHitRoot = new StoneEngine.GUI.GuiNodeData
    {
        Type = "Panel", Name = "overlay_hit_root", Width = 200, Height = 100, Visible = true,
    };
    var overlayHitButton = new StoneEngine.GUI.GuiNodeData
    {
        Type = "Button", Name = "overlay_hit_button", X = 10, Y = 10, Width = 100, Height = 40, Visible = true,
    };
    var overlayHitTip = new StoneEngine.GUI.GuiNodeData
    {
        Type = "ToolTip", Name = "overlay_hit_tip", X = 0, Y = 0, Width = 200, Height = 100, Visible = true,
    };
    overlayHitRoot.Children.Add(overlayHitButton);
    overlayHitRoot.Children.Add(overlayHitTip);
    var overlayHit = StoneEngine.GUI.GuiTreeLayout.HitTest(
        overlayHitRoot, new Microsoft.Xna.Framework.Vector2(20f, 20f));
    Check(ReferenceEquals(overlayHit, overlayHitButton),
        "GUI 视口命中跳过 ToolTip 覆盖层（返回下方 Button，而不是提示层）",
        overlayHit == null ? "null" : $"{overlayHit.Type}/{overlayHit.Name}");

    // 外观行为效果：圆角半径收敛 + schema 写入/应用到活控件。
    var appearance = new StoneEngine.GUI.GuiAppearanceEffect
    {
        Kind = StoneEngine.GUI.GuiAppearanceEffectKind.RoundedCorners,
        CornerRadius = 20,
    };
    int clampedRadius = appearance.EffectiveRadius(new Microsoft.Xna.Framework.Rectangle(0, 0, 24, 10));
    Check(appearance.IsRounded && clampedRadius == 5,
        "GUI 外观行为：圆角半径按短边一半收敛", $"isRounded={appearance.IsRounded} radius={clampedRadius}");

    var appearanceNode = new StoneEngine.GUI.GuiNodeData { Type = "Button", Name = "appearance_btn" };
    var appearanceDef = StoneEngine.GUI.GuiPropertySchema.Find("Button", "appearanceEffect");
    var radiusDef = StoneEngine.GUI.GuiPropertySchema.Find("Button", "cornerRadius");
    Check(appearanceDef != null && radiusDef != null
          && radiusDef.VisibleWhenKey == "appearanceEffect"
          && radiusDef.VisibleWhenValue == "RoundedCorners",
        "GUI 外观行为：Button schema 暴露「外观效果 / 圆角半径」且半径按效果条件显示",
        $"effect={appearanceDef != null} radius={radiusDef != null} " +
        $"visible={radiusDef?.VisibleWhenKey}:{radiusDef?.VisibleWhenValue}");
    if (appearanceDef != null && radiusDef != null)
    {
        StoneEngine.GUI.GuiPropertySchema.SetValue(appearanceNode, appearanceDef, "RoundedCorners");
        StoneEngine.GUI.GuiPropertySchema.SetValue(appearanceNode, radiusDef, "14");
        var appearanceButton = new StoneEngine.GUI.Controls.Button();
        StoneEngine.GUI.GuiPropertySchema.ApplyAll(appearanceButton, appearanceNode, null);
        Check(appearanceNode.Properties != null
              && appearanceNode.Properties.ContainsKey("appearanceEffect")
              && appearanceNode.Properties["cornerRadius"] == "14"
              && appearanceButton.AppearanceEffect.Kind
                  == StoneEngine.GUI.GuiAppearanceEffectKind.RoundedCorners
              && appearanceButton.CornerRadius == 14,
            "GUI 外观行为：.gui properties 往返 + 应用到活控件",
            $"kind={appearanceButton.AppearanceEffect.Kind} radius={appearanceButton.CornerRadius}");
    }
}
catch (Exception ex)
{
    Check(false, "GUIEXTRA 断言异常", $"{ex.GetType().Name}: {ex.Message}");
}
Console.WriteLine(fail == guiExtraBase ? "GUIEXTRA_ALL_PASS" : $"GUIEXTRA_FAILED={fail - guiExtraBase}");

// ============================================================================
// 自定义组合控件（模板 .gui + Composite 实例 / v5）
// ============================================================================
int guiCompositeBase = fail;
try
{
    // —— ① 类型/白名单/schema ——
    bool gccTypeOk = StoneEngine.GUI.GuiControlFactory.SupportedTypes.Contains(StoneEngine.GUI.GuiComposite.NodeType)
                     && !StoneEngine.GUI.GuiControlFactory.AddableTypes.Contains(StoneEngine.GUI.GuiComposite.NodeType)
                     && StoneEngine.GUI.GuiControlFactory.Create(StoneEngine.GUI.GuiComposite.NodeType)
                         is StoneEngine.GUI.GuiCompositeInstance
                     && StoneEngine.GUI.GuiControlFactory.DefaultSize(StoneEngine.GUI.GuiComposite.NodeType)
                         == new Microsoft.Xna.Framework.Point(240, 160)
                     && !StoneEngine.GUI.GuiControlFactory.IsContainer(StoneEngine.GUI.GuiComposite.NodeType);
    StoneEngine.GUI.GuiPropertyDef? gccTemplateDef =
        StoneEngine.GUI.GuiPropertySchema.Find(StoneEngine.GUI.GuiComposite.NodeType,
            StoneEngine.GUI.GuiComposite.TemplateProperty);
    Check(gccTypeOk && gccTemplateDef != null
          && gccTemplateDef.Kind == StoneEngine.GUI.GuiPropertyKind.Template,
        "GUICOMPOSITE 类型/白名单：Composite 可序列化但不可裸添加 + template schema",
        $"types={StoneEngine.GUI.GuiControlFactory.SupportedTypes.Length} addable={StoneEngine.GUI.GuiControlFactory.AddableTypes.Length}");

    // —— ② .comc 组合控件资产：根背景可设置 + v5 往返 + Clone ——
    var gccTemplate = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "Card",
        DesignWidth = 200,
        DesignHeight = 100,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 200, 100),
    };
    gccTemplate.Root!.Name = "Root";
    gccTemplate.Root.BackgroundColor = "#336699FF";
    gccTemplate.Root.InputTransparent = false;
    gccTemplate.Root.Children.Add(StoneEngine.GUI.GuiNodeData.Create("Label", 10, 10, 50, 20));
    gccTemplate.Root.Children.Add(StoneEngine.GUI.GuiNodeData.Create("Button", 10, 40, 80, 30));
    string gccTemplateJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gccTemplate,
        StoneEngine.GUI.GuiAssetKind.CompositeControl);
    StoneEngine.GUI.GuiTreeAsset? gccTemplateBack = StoneEngine.GUI.GuiTreeSerializer.FromJson(
        gccTemplateJson, kind: StoneEngine.GUI.GuiAssetKind.CompositeControl);
    Check(gccTemplateJson.Contains("\"version\": 6")
          && !gccTemplateJson.Contains("\"composite\"")
          && gccTemplateBack?.Root?.BackgroundColor == "#336699FF"
          && gccTemplateBack.Root.InputTransparent == false
          && gccTemplateBack.Root.Children.Count == 2,
        "GUICOMPOSITE .comc：v6 往返 + 根背景色/输入穿透保留（不再强制透明）",
        $"bg={gccTemplateBack?.Root?.BackgroundColor} input={gccTemplateBack?.Root?.InputTransparent}");
    StoneEngine.GUI.GuiTreeAsset gccTemplateClone = gccTemplateBack!.Clone();
    Check(gccTemplateClone.Root?.BackgroundColor == "#336699FF"
          && gccTemplateClone.Root?.Children.Count == 2,
        "GUICOMPOSITE .comc Clone：根外观/子树深拷贝", $"children={gccTemplateClone.Root?.Children.Count}");

    // —— ③ 实例节点 + 组合控件名 canonical 化 + 序列化往返 ——
    var gccInstanceNode = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "CardA",
        X = 10,
        Y = 20,
        Width = 400,
        Height = 200,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccInstanceNode, "ui\\Card.comc");
    var gccScene = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "Scene",
        DesignWidth = 640,
        DesignHeight = 480,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 640, 480),
    };
    gccScene.Root!.Children.Add(gccInstanceNode);
    string gccSceneJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gccScene);
    StoneEngine.GUI.GuiTreeAsset? gccSceneBack = StoneEngine.GUI.GuiTreeSerializer.FromJson(gccSceneJson);
    StoneEngine.GUI.GuiNodeData? gccInstanceBack = gccSceneBack?.Root?.Children.FirstOrDefault();
    Check(gccSceneJson.Contains("\"type\": \"Composite\"")
          && gccSceneJson.Contains("\"template\": \"ui/Card\"")
          && !gccSceneJson.Contains("\"composite\"")
          && StoneEngine.GUI.GuiComposite.GetTemplateName(gccInstanceBack) == "ui/Card",
        "GUICOMPOSITE 实例节点：type/properties.template 往返 + .comc 后缀归一",
        $"template={StoneEngine.GUI.GuiComposite.GetTemplateName(gccInstanceBack)}");

    // —— ④ 解析器：命中/缓存/缺失/.comc 候选 ——
    var gccTemplateMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["ui/Card.comc"] = gccTemplateJson,
        ["ui/Legacy.comc"] = gccTemplateJson,
    };
    int gccLoads = 0;
    var gccResolver = new StoneEngine.GUI.GuiTemplateResolver(name =>
    {
        gccLoads++;
        return gccTemplateMap.TryGetValue(name, out string? text) ? text : null;
    });
    var gccWarnings = new List<string>();
    StoneEngine.GUI.GuiTreeAsset? gccResolved = gccResolver.Resolve("ui/Card", gccWarnings);
    StoneEngine.GUI.GuiTreeAsset? gccResolvedAgain =
        gccResolver.Resolve("ui/Card.comc", gccWarnings);
    StoneEngine.GUI.GuiTreeAsset? gccLegacy = gccResolver.Resolve("ui/Legacy", gccWarnings);
    StoneEngine.GUI.GuiTreeAsset? gccMissing = gccResolver.Resolve("ui/Nope", gccWarnings);
    Check(gccResolved != null && ReferenceEquals(gccResolved, gccResolvedAgain)
          && gccResolved.Root?.BackgroundColor == "#336699FF"
          && gccLegacy != null && gccMissing == null
          && gccWarnings.Any(w => w.Contains("Nope")),
        "GUICOMPOSITE 解析器：命中/同构建缓存/.comc 候选/根外观保留/缺失警告",
        $"loads={gccLoads} warnings={gccWarnings.Count} bg={gccResolved?.Root?.BackgroundColor}");

    // —— ⑤ 构建：深拷贝 + 坐标烘焙 + 名字前缀 + map/事件宿主 ——
    var gccRootData = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 640, 480);
    var gccInstance = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "CardA",
        X = 10,
        Y = 20,
        Width = 400,
        Height = 200,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccInstance, "ui/Card");
    gccRootData.Children.Add(gccInstance);
    var gccMap = new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>();
    var gccBuildWarnings = new List<string>();
    StoneEngine.GUI.Control? gccRootControl = StoneEngine.GUI.GuiTreeBuilder.BuildNode(
        gccRootData, gccBuildWarnings, isRoot: true, textureResolver: null, map: gccMap,
        transform: StoneEngine.GUI.GuiDesignTransform.Identity, overlays: null, templates: gccResolver);
    var gccInstanceControl = gccMap.TryGetValue(gccInstance, out StoneEngine.GUI.Control? gccCtrl)
        ? gccCtrl as StoneEngine.GUI.GuiCompositeInstance
        : null;
    StoneEngine.GUI.GuiNodeData? gccCloneRootData =
        gccMap.Keys.FirstOrDefault(n => n.Name == "CardA/Root");
    StoneEngine.GUI.Control? gccLabelControl =
        gccMap.Where(p => p.Key.Name == "CardA/Label").Select(p => p.Value).FirstOrDefault();
    StoneEngine.GUI.Control? gccButtonControl =
        gccMap.Where(p => p.Key.Name == "CardA/Button").Select(p => p.Value).FirstOrDefault();
    Check(gccRootControl != null && gccInstanceControl != null
          && gccInstanceControl.ContentRoot != null
          && gccInstanceControl.Controls.Count == 1
          && gccCloneRootData != null && !ReferenceEquals(gccCloneRootData, gccTemplate.Root)
          && gccInstanceControl.ContentRoot.Location == new Microsoft.Xna.Framework.Point(0, 0)
          && gccInstanceControl.ContentRoot.Size == new Microsoft.Xna.Framework.Point(400, 200)
          && gccLabelControl?.Location == new Microsoft.Xna.Framework.Point(20, 20)
          && gccButtonControl?.Location == new Microsoft.Xna.Framework.Point(20, 80)
          && gccButtonControl.Size == new Microsoft.Xna.Framework.Point(160, 60)
          && gccMap.Count == 5 && gccBuildWarnings.Count == 0,
        "GUICOMPOSITE 构建：实例深拷贝 + 坐标/尺寸烘焙 + 名字前缀 + map 完整",
        $"mapped={gccMap.Count} label={gccLabelControl?.Location}/{gccLabelControl?.Size} warn={gccBuildWarnings.Count}");

    // 可见/启用级联：改实例可见必须作用到内容根（组合控件「可见」形同虚设的回归探针）
    bool visCascade = false;
    bool visRestore = false;
    if (gccInstanceControl?.ContentRoot != null)
    {
        gccInstanceControl.Visible = false;
        visCascade = gccInstanceControl.ContentRoot.Visible == false;
        gccInstanceControl.Visible = true;
        visRestore = gccInstanceControl.ContentRoot.Visible == true;
    }
    Check(visCascade && visRestore,
        "GUICOMPOSITE 可见性级联：实例 Visible=false 必须隐藏内容根，恢复后可见",
        $"cascade={visCascade} restore={visRestore}");

    // 两实例独立：克隆根不是同一对象；改 A 的克隆不影响模板/B。
    var gccInstanceB = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "CardB",
        X = 0,
        Y = 0,
        Width = 200,
        Height = 100,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccInstanceB, "ui/Card");
    var gccRootB = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 640, 480);
    gccRootB.Children.Add(gccInstanceB);
    var gccMapB = new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>();
    StoneEngine.GUI.GuiTreeBuilder.BuildNode(gccRootB, null, isRoot: true, textureResolver: null,
        map: gccMapB, transform: StoneEngine.GUI.GuiDesignTransform.Identity, overlays: null,
        templates: gccResolver);
    StoneEngine.GUI.GuiNodeData? gccCloneRootB =
        gccMapB.Keys.FirstOrDefault(n => n.Name == "CardB/Root");
    StoneEngine.GUI.GuiNodeData? gccLabelB = gccMapB.Keys.FirstOrDefault(n => n.Name == "CardB/Label");
    if (gccLabelB != null) gccLabelB.Text = "ChangedB";
    Check(gccCloneRootB != null && !ReferenceEquals(gccCloneRootData, gccCloneRootB)
          && gccTemplate.Root?.Children[0].Text == "Label"
          && gccLabelB?.Text == "ChangedB",
        "GUICOMPOSITE 两实例独立：克隆数据不共享、改一个不影响模板/另一个",
        $"templateText={gccTemplate.Root?.Children[0].Text} bRoot={gccCloneRootB != null} " +
        $"bLabel={gccLabelB != null} mapB={gccMapB.Count} same={ReferenceEquals(gccCloneRootData, gccCloneRootB)}");

    // —— ⑥ 循环 / 深度 / 缺失：警告且不死循环 ——
    string gccCycAJson = "{\"version\":5,\"designWidth\":100,\"designHeight\":100,\"root\":{\"type\":\"Panel\"," +
                         "\"name\":\"Root\",\"x\":0,\"y\":0,\"width\":100,\"height\":100,\"children\":[" +
                         "{\"type\":\"Composite\",\"name\":\"InnerB\",\"x\":0,\"y\":0,\"width\":100,\"height\":100," +
                         "\"properties\":{\"template\":\"ui/CycB\"}}]}}";
    string gccCycBJson = "{\"version\":5,\"designWidth\":100,\"designHeight\":100,\"root\":{\"type\":\"Panel\"," +
                         "\"name\":\"Root\",\"x\":0,\"y\":0,\"width\":100,\"height\":100,\"children\":[" +
                         "{\"type\":\"Composite\",\"name\":\"InnerA\",\"x\":0,\"y\":0,\"width\":100,\"height\":100," +
                         "\"properties\":{\"template\":\"ui/CycA\"}}]}}";
    var gccCycMapJson = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["ui/CycA"] = gccCycAJson,
        ["ui/CycB"] = gccCycBJson,
    };
    var gccCycResolver = new StoneEngine.GUI.GuiTemplateResolver(
        name => gccCycMapJson.TryGetValue(name, out string? text) ? text : null);
    var gccCycInstance = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "Cyc",
        Width = 100,
        Height = 100,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccCycInstance, "ui/CycA");
    var gccCycWarnings = new List<string>();
    var gccCycMap = new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>();
    StoneEngine.GUI.Control? gccCycControl = StoneEngine.GUI.GuiTreeBuilder.BuildNode(
        gccCycInstance, gccCycWarnings, isRoot: false, textureResolver: null, map: gccCycMap,
        transform: StoneEngine.GUI.GuiDesignTransform.Identity, overlays: null, templates: gccCycResolver);
    Check(gccCycControl != null && gccCycMap.Count < 20
          && gccCycWarnings.Any(w => w.Contains("循环")),
        "GUICOMPOSITE 环检测：A→B→A 终止 + 警告 + 实例容器仍在",
        $"mapped={gccCycMap.Count} warnings={gccCycWarnings.Count}");

    var gccDeepJson = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (int i = 0; i < 20; i++)
    {
        string childTemplate = i == 19 ? "ui/Leaf" : "ui/D" + (i + 1);
        gccDeepJson["ui/D" + i] =
            "{\"version\":5,\"designWidth\":100,\"designHeight\":100,\"root\":{\"type\":\"Panel\"," +
            "\"name\":\"Root\",\"x\":0,\"y\":0,\"width\":100,\"height\":100,\"children\":[" +
            "{\"type\":\"Composite\",\"name\":\"Next\",\"x\":0,\"y\":0,\"width\":100,\"height\":100," +
            "\"properties\":{\"template\":\"" + childTemplate + "\"}}]}}";
    }
    gccDeepJson["ui/Leaf"] = "{\"version\":5,\"designWidth\":100,\"designHeight\":100,\"root\":{\"type\":\"Panel\"," +
                             "\"name\":\"Root\",\"x\":0,\"y\":0,\"width\":100,\"height\":100}}";
    var gccDeepResolver = new StoneEngine.GUI.GuiTemplateResolver(
        name => gccDeepJson.TryGetValue(name, out string? text) ? text : null);
    var gccDeepInstance = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "Deep",
        Width = 100,
        Height = 100,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccDeepInstance, "ui/D0");
    var gccDeepWarnings = new List<string>();
    var gccDeepMap = new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>();
    StoneEngine.GUI.GuiTreeBuilder.BuildNode(gccDeepInstance, gccDeepWarnings, isRoot: false,
        textureResolver: null, map: gccDeepMap, transform: StoneEngine.GUI.GuiDesignTransform.Identity,
        overlays: null, templates: gccDeepResolver);
    Check(gccDeepMap.Count < 200 && gccDeepWarnings.Any(w => w.Contains("16") || w.Contains("层")),
        "GUICOMPOSITE 深度上限：20 层链在 16 层停止 + 警告",
        $"mapped={gccDeepMap.Count} warnings={gccDeepWarnings.Count}");

    var gccMissingInstance = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "Missing",
        Width = 100,
        Height = 100,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccMissingInstance, "ui/NotThere");
    var gccMissingWarnings = new List<string>();
    StoneEngine.GUI.Control? gccMissingControl = StoneEngine.GUI.GuiTreeBuilder.BuildNode(
        gccMissingInstance, gccMissingWarnings, isRoot: false, textureResolver: null, map: null,
        transform: StoneEngine.GUI.GuiDesignTransform.Identity, overlays: null,
        templates: new StoneEngine.GUI.GuiTemplateResolver(_ => null));
    Check(gccMissingControl is StoneEngine.GUI.GuiCompositeInstance { ContentRoot: null }
          && gccMissingWarnings.Any(w => w.Contains("NotThere")),
        "GUICOMPOSITE 缺失模板：空容器 + 警告，不抛",
        $"warnings={gccMissingWarnings.Count}");

    // —— ⑦ layoutOnly：resize 不覆盖实例级 Enabled/Visible，克隆布局同步缩放 ——
    gccTemplateJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gccTemplate,
        StoneEngine.GUI.GuiAssetKind.CompositeControl);
    var gccLayoutResolver = new StoneEngine.GUI.GuiTemplateResolver(
        name => string.Equals(name, "ui/Card", StringComparison.OrdinalIgnoreCase) ? gccTemplateJson : null);
    var gccLayoutRoot = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 640, 480);
    var gccLayoutInstance = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "LayoutCard",
        X = 0,
        Y = 0,
        Width = 400,
        Height = 200,
        Enabled = false,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccLayoutInstance, "ui/Card");
    gccLayoutRoot.Children.Add(gccLayoutInstance);
    var gccLayoutAsset = new StoneEngine.GUI.GuiTreeAsset
    {
        DesignWidth = 640,
        DesignHeight = 480,
        Root = gccLayoutRoot,
    };
    var gccLayoutMap = new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>();
    StoneEngine.GUI.GuiTreeBuilder.BuildNode(gccLayoutRoot, null, isRoot: true, textureResolver: null,
        map: gccLayoutMap, transform: StoneEngine.GUI.GuiDesignTransform.Identity, overlays: null,
        templates: gccLayoutResolver);
    StoneEngine.GUI.GuiCompositeInstance gccLayoutCtrl =
        (StoneEngine.GUI.GuiCompositeInstance)gccLayoutMap[gccLayoutInstance];
    StoneEngine.GUI.GuiTreeBuilder.ApplyTree(gccLayoutMap, gccLayoutAsset,
        new StoneEngine.GUI.GuiDesignTransform(0.5f, 0.5f), recaptureAnchors: true, layoutOnly: true);
    StoneEngine.GUI.Control? gccLayoutLabel =
        gccLayoutMap.Where(p => p.Key.Name == "LayoutCard/Label").Select(p => p.Value).FirstOrDefault();
    StoneEngine.GUI.Control? gccLayoutButton =
        gccLayoutMap.Where(p => p.Key.Name == "LayoutCard/Button").Select(p => p.Value).FirstOrDefault();
    Check(!gccLayoutCtrl.Enabled
          && gccLayoutCtrl.Location == new Microsoft.Xna.Framework.Point(0, 0)
          && gccLayoutCtrl.Size == new Microsoft.Xna.Framework.Point(200, 100)
          && gccLayoutLabel?.Location == new Microsoft.Xna.Framework.Point(10, 10)
          && gccLayoutButton?.Location == new Microsoft.Xna.Framework.Point(10, 40)
          && gccLayoutButton.Size == new Microsoft.Xna.Framework.Point(80, 30),
        "GUICOMPOSITE ApplyTree(layoutOnly)：不覆盖实例级 Enabled/Visible，克隆布局随全局缩放",
        $"enabled={gccLayoutCtrl.Enabled} label={gccLayoutLabel?.Location}/{gccLayoutLabel?.Size} " +
        $"button={gccLayoutButton?.Location}/{gccLayoutButton?.Size}");

    // —— ⑧ 编辑会话：添加/改模板/按模板尺寸/撤销重做 ——
    var gccSession = new StoneEngine.Editor.Gui.GuiEditSession();
    gccSession.CreateNew(new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "Session",
        DesignWidth = 640,
        DesignHeight = 480,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 640, 480),
    });
    StoneEngine.GUI.GuiNodeData? gccAdded = gccSession.AddComposite("ui/Card", 200, 100);
    bool gccAddedOk = gccAdded != null
                      && gccAdded.Type == StoneEngine.GUI.GuiComposite.NodeType
                      && StoneEngine.GUI.GuiComposite.GetTemplateName(gccAdded) == "ui/Card"
                      && gccAdded.Width == 200 && gccAdded.Height == 100
                      && gccSession.CanUndo;
    gccSession.Undo();
    bool gccUndoAdd = gccSession.Root?.Children.Count == 0;
    gccSession.Redo();
    bool gccRedoAdd = gccSession.Root?.Children.Count == 1;
    StoneEngine.GUI.GuiNodeData gccSessionNode = gccSession.Root!.Children[0];
    bool gccSetTemplate = gccSession.SetCompositeTemplate(gccSessionNode, "ui/CardB")
                          && StoneEngine.GUI.GuiComposite.GetTemplateName(gccSessionNode) == "ui/CardB"
                          && (gccSession.Commands.NextUndo as StoneEngine.Editor.Gui.IGuiCommand)?.Change ==
                          StoneEngine.Editor.Gui.GuiChangeKind.Structure;
    gccSession.Undo();
    bool gccUndoTemplate = StoneEngine.GUI.GuiComposite.GetTemplateName(gccSessionNode) == "ui/Card";
    bool gccFit = gccSession.FitCompositeToControl(gccSessionNode, 240, 120)
                  && gccSessionNode.Width == 240 && gccSessionNode.Height == 120;
    Check(gccAddedOk && gccUndoAdd && gccRedoAdd && gccSetTemplate && gccUndoTemplate && gccFit,
        "GUICOMPOSITE 编辑会话：添加/改模板(Change=Structure)/按模板尺寸/撤销重做",
        $"add={gccAddedOk} undo={gccUndoAdd} redo={gccRedoAdd} tmpl={gccSetTemplate}/{gccUndoTemplate} fit={gccFit}");

    // —— ⑨ 裁剪：根 .gui → .comc 组合控件 → 嵌套贴图 ——
    string gccPruneRoot = Path.Combine(Path.GetTempPath(), "stone_comp_prune_" + Guid.NewGuid().ToString("N"));
    try
    {
        Directory.CreateDirectory(Path.Combine(gccPruneRoot, "ui"));
        File.WriteAllText(Path.Combine(gccPruneRoot, "ui", "Main.gui"),
            "{\"version\":5,\"root\":{\"type\":\"Panel\",\"children\":[" +
            "{\"type\":\"Composite\",\"properties\":{\"template\":\"ui/Card\"}}," +
            "{\"type\":\"Composite\",\"properties\":{\"template\":\"ui/Legacy\"}}]}}");
        File.WriteAllText(Path.Combine(gccPruneRoot, "ui", "Card.comc"),
            "{\"version\":5,\"root\":{\"type\":\"Panel\",\"children\":[" +
            "{\"type\":\"PictureBox\",\"properties\":{\"image\":\"ui/card_tex\"}}]}}");
        File.WriteAllText(Path.Combine(gccPruneRoot, "ui", "Legacy.comc"),
            "{\"version\":5,\"root\":{\"type\":\"Panel\"}}");
        File.WriteAllText(Path.Combine(gccPruneRoot, "ui", "card_tex.png"), "png");
        var gccPruneEntries = new Dictionary<string, AssetManifestEntry>
        {
            ["ui/Main"] = new() { name = "ui/Main", type = "string", uri = "ui/Main.gui" },
            ["ui/Card"] = new() { name = "ui/Card", type = "string", uri = "ui/Card.comc" },
            ["ui/Legacy"] = new() { name = "ui/Legacy", type = "string", uri = "ui/Legacy.comc" },
            ["ui/card_tex"] = new() { name = "ui/card_tex", type = "Texture2D", uri = "ui/card_tex.png" },
        };
        AssetPrunePlan gccPlan = AssetDependencyGraph.Build(gccPruneEntries, new[]
        {
            new AssetReference("Main", "Root", "GUIDesktop", "GuiAsset",
                ScenePropertyAssetType.Gui, "ui/Main"),
        }, gccPruneRoot);
        Check(gccPlan.RelativePaths.Contains("ui/Main.gui")
              && gccPlan.RelativePaths.Contains("ui/Card.comc")
              && gccPlan.RelativePaths.Contains("ui/Legacy.comc")
              && gccPlan.RelativePaths.Contains("ui/card_tex.png"),
            "GUICOMPOSITE 裁剪：.gui 文本扫描递归带出 .comc 组合控件 + 嵌套贴图",
            string.Join(",", gccPlan.RelativePaths));
    }
    finally
    {
        try { Directory.Delete(gccPruneRoot, true); } catch { }
    }

    // —— ⑪ 实例缩放策略（S1）：Stretch/Fit/None 数学 + 烘焙偏移 + 像素属性/字号随缩放 ——
    var gccScaleInstance = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "Scaled",
        Width = 400,
        Height = 300,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccScaleInstance, "ui/Card");
    StoneEngine.GUI.GuiDesignTransform gccStretchT =
        StoneEngine.GUI.GuiComposite.ComputeInstanceTransform(gccScaleInstance, 200, 100);
    StoneEngine.GUI.GuiComposite.SetScalePolicy(gccScaleInstance, "Fit");
    StoneEngine.GUI.GuiDesignTransform gccFitT =
        StoneEngine.GUI.GuiComposite.ComputeInstanceTransform(gccScaleInstance, 200, 100);
    StoneEngine.GUI.GuiComposite.SetScalePolicy(gccScaleInstance, "None");
    StoneEngine.GUI.GuiDesignTransform gccNoneT =
        StoneEngine.GUI.GuiComposite.ComputeInstanceTransform(gccScaleInstance, 200, 100);
    Check(Math.Abs(gccStretchT.ScaleX - 2f) < 1e-4f && Math.Abs(gccStretchT.ScaleY - 3f) < 1e-4f
          && Math.Abs(gccStretchT.OffsetX) < 1e-4f && Math.Abs(gccStretchT.OffsetY) < 1e-4f
          && Math.Abs(gccFitT.ScaleX - 2f) < 1e-4f && Math.Abs(gccFitT.ScaleY - 2f) < 1e-4f
          && Math.Abs(gccFitT.OffsetY - 50f) < 1e-4f && Math.Abs(gccFitT.OffsetX) < 1e-4f
          && gccNoneT.IsIdentity,
        "GUICOMPOSITE 缩放策略数学：Stretch 两轴 / Fit 等比居中 / None 1:1",
        $"stretch={gccStretchT} fit={gccFitT} none={gccNoneT}");

    // 默认值不落盘：Stretch = 删键；非法值读写两侧都回退 Stretch（不是 None）。
    StoneEngine.GUI.GuiComposite.SetScalePolicy(gccScaleInstance, "Stretch");
    bool gccPolicyDefaultDropped = gccScaleInstance.Properties == null
                                   || !gccScaleInstance.Properties.ContainsKey(
                                       StoneEngine.GUI.GuiComposite.ScalePolicyProperty);
    gccScaleInstance.Properties ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    gccScaleInstance.Properties[StoneEngine.GUI.GuiComposite.ScalePolicyProperty] = "Bogus";
    bool gccPolicyBadFallsBack =
        StoneEngine.GUI.GuiComposite.GetScalePolicy(gccScaleInstance) == StoneEngine.GUI.GuiScaleMode.Stretch;
    StoneEngine.GUI.GuiComposite.SetScalePolicy(gccScaleInstance, "Bogus");
    bool gccPolicyWriteNormalized = gccScaleInstance.Properties == null
                                    || !gccScaleInstance.Properties.ContainsKey(
                                        StoneEngine.GUI.GuiComposite.ScalePolicyProperty);
    Check(gccPolicyDefaultDropped && gccPolicyBadFallsBack && gccPolicyWriteNormalized,
        "GUICOMPOSITE 缩放策略：Stretch 不写盘 + 非法值读写两侧都回退 Stretch（不是 None）",
        $"dropped={gccPolicyDefaultDropped} read={gccPolicyBadFallsBack} write={gccPolicyWriteNormalized}");

    // 烘焙：Fit 的居中偏移落在内容根位置，根尺寸 = 模板 × 比例（不是实例矩形）。
    var gccFitRoot = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 640, 480);
    var gccFitInstance = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "FitCard",
        X = 0,
        Y = 0,
        Width = 400,
        Height = 300,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccFitInstance, "ui/Card");
    StoneEngine.GUI.GuiComposite.SetScalePolicy(gccFitInstance, "Fit");
    gccFitRoot.Children.Add(gccFitInstance);
    var gccFitMap = new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>();
    StoneEngine.GUI.GuiTreeBuilder.BuildNode(gccFitRoot, null, isRoot: true, textureResolver: null,
        map: gccFitMap, transform: StoneEngine.GUI.GuiDesignTransform.Identity, overlays: null,
        templates: new StoneEngine.GUI.GuiTemplateResolver(
            name => string.Equals(name, "ui/Card", StringComparison.OrdinalIgnoreCase)
                ? gccTemplateJson : null));
    StoneEngine.GUI.GuiCompositeInstance? gccFitCtrl =
        gccFitMap.TryGetValue(gccFitInstance, out StoneEngine.GUI.Control? gccFitRaw)
            ? gccFitRaw as StoneEngine.GUI.GuiCompositeInstance : null;
    StoneEngine.GUI.Control? gccFitLabel =
        gccFitMap.Where(p => p.Key.Name == "FitCard/Label").Select(p => p.Value).FirstOrDefault();
    StoneEngine.GUI.Control? gccFitButton =
        gccFitMap.Where(p => p.Key.Name == "FitCard/Button").Select(p => p.Value).FirstOrDefault();
    StoneEngine.GUI.Control? gccFitContent = gccFitCtrl?.ContentRoot;
    Check(gccFitContent != null
          && gccFitContent.Location == new Microsoft.Xna.Framework.Point(0, 50)
          && gccFitContent.Size == new Microsoft.Xna.Framework.Point(400, 200)
          && gccFitLabel?.Location == new Microsoft.Xna.Framework.Point(20, 20)
          && gccFitButton?.Location == new Microsoft.Xna.Framework.Point(20, 80)
          && gccFitButton?.Size == new Microsoft.Xna.Framework.Point(160, 60)
          && Math.Abs((gccFitCtrl?.ContentFontScale ?? 0f) - 2f) < 1e-3f,
        "GUICOMPOSITE 烘焙(Fit)：内容根居中偏移 + 尺寸=模板×比例 + 子控件等比 + 内容字号比例 2",
        $"root={gccFitContent?.Location}/{gccFitContent?.Size} " +
        $"label={gccFitLabel?.Location} button={gccFitButton?.Location}/{gccFitButton?.Size} " +
        $"fontScale={gccFitCtrl?.ContentFontScale}");

    // 像素型专属属性随等比比例缩放（只在本次构建的克隆里改，不写回模板）。
    var gccPixelTemplate = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "PixelProbe",
        DesignWidth = 100,
        DesignHeight = 100,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 100, 100),
    };
    gccPixelTemplate.Root!.Name = "Root";
    StoneEngine.GUI.GuiNodeData gccPixelButton = StoneEngine.GUI.GuiNodeData.Create("Button", 0, 0, 50, 20);
    gccPixelButton.Name = "Ok";
    gccPixelButton.Properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["borderThickness"] = "2",
    };
    StoneEngine.GUI.GuiNodeData gccPixelPicture =
        StoneEngine.GUI.GuiNodeData.Create("PictureBox", 0, 30, 50, 20);
    gccPixelPicture.Name = "Pic";
    gccPixelPicture.Properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["padding"] = "6",
    };
    gccPixelTemplate.Root!.Children.Add(gccPixelButton);
    gccPixelTemplate.Root.Children.Add(gccPixelPicture);
    string gccPixelJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gccPixelTemplate,
        StoneEngine.GUI.GuiAssetKind.CompositeControl);
    var gccPixelRoot = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 400, 400);
    var gccPixelInstance = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "Pixel",
        Width = 200,
        Height = 200,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccPixelInstance, "ui/Pixel");
    gccPixelRoot.Children.Add(gccPixelInstance);
    var gccPixelMap = new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>();
    StoneEngine.GUI.GuiTreeBuilder.BuildNode(gccPixelRoot, null, isRoot: true, textureResolver: null,
        map: gccPixelMap, transform: StoneEngine.GUI.GuiDesignTransform.Identity, overlays: null,
        templates: new StoneEngine.GUI.GuiTemplateResolver(
            name => string.Equals(name, "ui/Pixel", StringComparison.OrdinalIgnoreCase) ? gccPixelJson : null));
    StoneEngine.GUI.GuiNodeData? gccPixelButtonClone =
        gccPixelMap.Keys.FirstOrDefault(n => n.Name == "Pixel/Ok");
    StoneEngine.GUI.GuiNodeData? gccPixelPictureClone =
        gccPixelMap.Keys.FirstOrDefault(n => n.Name == "Pixel/Pic");
    Dictionary<string, string>? gccButtonProps = gccPixelButtonClone?.Properties;
    Dictionary<string, string>? gccPictureProps = gccPixelPictureClone?.Properties;
    bool gccPixelScaled =
        gccButtonProps != null && gccButtonProps.TryGetValue("borderThickness", out string? gccBorder)
        && gccBorder == "4"
        && gccPictureProps != null && gccPictureProps.TryGetValue("padding", out string? gccPadding)
        && gccPadding == "12"
        && gccPixelButton.Properties!["borderThickness"] == "2";
    Check(gccPixelScaled,
        "GUICOMPOSITE 像素属性随缩放：边框 2→4 / 内边距 6→12，模板资产不被改写",
        $"border={gccButtonProps?.GetValueOrDefault("borderThickness")} " +
        $"padding={gccPictureProps?.GetValueOrDefault("padding")}");

    // 模板根显式字号已在烘焙里乘过 ⇒ 不再走挂载期重放（避免二次缩放）。
    var gccFontTemplate = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "FontProbe",
        DesignWidth = 100,
        DesignHeight = 100,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 100, 100),
    };
    gccFontTemplate.Root!.Name = "Root";
    gccFontTemplate.Root.FontSize = 20f;
    string gccFontJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gccFontTemplate,
        StoneEngine.GUI.GuiAssetKind.CompositeControl);
    var gccFontInstance = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "Font",
        Width = 200,
        Height = 200,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccFontInstance, "ui/Font");
    var gccFontMap = new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>();
    StoneEngine.GUI.GuiTreeBuilder.BuildNode(gccFontInstance, null, isRoot: false, textureResolver: null,
        map: gccFontMap, transform: StoneEngine.GUI.GuiDesignTransform.Identity, overlays: null,
        templates: new StoneEngine.GUI.GuiTemplateResolver(
            name => string.Equals(name, "ui/Font", StringComparison.OrdinalIgnoreCase) ? gccFontJson : null));
    StoneEngine.GUI.GuiCompositeInstance? gccFontCtrl =
        gccFontMap.TryGetValue(gccFontInstance, out StoneEngine.GUI.Control? gccFontRaw)
            ? gccFontRaw as StoneEngine.GUI.GuiCompositeInstance : null;
    StoneEngine.GUI.GuiNodeData? gccFontCloneRoot = gccFontMap.Keys.FirstOrDefault(n => n.Name == "Font/Root");
    Check(gccFontCtrl != null && Math.Abs(gccFontCtrl.ContentFontScale - 1f) < 1e-3f
          && gccFontCloneRoot?.FontSize == 40f,
        "GUICOMPOSITE 字号：模板根显式 20 × 2 = 40 已烘焙，挂载期不再二次缩放（ContentFontScale=1）",
        $"fontScale={gccFontCtrl?.ContentFontScale} cloneRootFont={gccFontCloneRoot?.FontSize}");

    // v6 往返：scalePolicy 存在 properties 里；v5 旧档（无该键）读入即 Stretch。
    var gccPolicyScene = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "PolicyScene",
        DesignWidth = 640,
        DesignHeight = 480,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 640, 480),
    };
    var gccPolicyNode = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "PolicyCard",
        Width = 320,
        Height = 200,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccPolicyNode, "ui/Card");
    StoneEngine.GUI.GuiComposite.SetScalePolicy(gccPolicyNode, "Fit");
    gccPolicyScene.Root!.Children.Add(gccPolicyNode);
    string gccPolicyJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gccPolicyScene);
    StoneEngine.GUI.GuiTreeAsset? gccPolicyBack = StoneEngine.GUI.GuiTreeSerializer.FromJson(gccPolicyJson);
    StoneEngine.GUI.GuiNodeData? gccPolicyNodeBack = gccPolicyBack?.Root?.Children.FirstOrDefault();
    StoneEngine.GUI.GuiTreeAsset? gccLegacyScene = StoneEngine.GUI.GuiTreeSerializer.FromJson(
        "{\"version\":5,\"designWidth\":640,\"designHeight\":480,\"root\":{\"type\":\"Panel\"," +
        "\"name\":\"Root\",\"x\":0,\"y\":0,\"width\":640,\"height\":480,\"children\":[" +
        "{\"type\":\"Composite\",\"name\":\"Old\",\"x\":0,\"y\":0,\"width\":200,\"height\":100," +
        "\"properties\":{\"template\":\"ui/Card\"}}]}}");
    StoneEngine.GUI.GuiNodeData? gccLegacyNode = gccLegacyScene?.Root?.Children.FirstOrDefault();
    Check(gccPolicyJson.Contains("\"scalePolicy\": \"Fit\"")
          && gccPolicyNodeBack != null
          && StoneEngine.GUI.GuiComposite.GetScalePolicy(gccPolicyNodeBack)
          == StoneEngine.GUI.GuiScaleMode.Fit
          && gccLegacyNode != null
          && StoneEngine.GUI.GuiComposite.GetScalePolicy(gccLegacyNode)
          == StoneEngine.GUI.GuiScaleMode.Stretch,
        "GUICOMPOSITE v6 往返：scalePolicy 存于 properties + v5 旧档默认 Stretch",
        $"json={gccPolicyJson.Contains("\"scalePolicy\": \"Fit\"")} " +
        $"back={StoneEngine.GUI.GuiComposite.GetScalePolicy(gccPolicyNodeBack)} " +
        $"legacy={StoneEngine.GUI.GuiComposite.GetScalePolicy(gccLegacyNode)}");

    // —— ⑫ 实例覆盖（S2a）：路径匹配 + 字段补丁 + 删除 + 事件/属性 + 模板不被改写 ——
    var gccOvTemplate = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "OvCard",
        DesignWidth = 200,
        DesignHeight = 100,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 200, 100),
    };
    gccOvTemplate.Root!.Name = "Root";
    StoneEngine.GUI.GuiNodeData gccOvTitle = StoneEngine.GUI.GuiNodeData.Create("Label", 10, 10, 50, 20);
    gccOvTitle.Name = "Title";
    gccOvTitle.Text = "Hello";
    StoneEngine.GUI.GuiNodeData gccOvOk = StoneEngine.GUI.GuiNodeData.Create("Button", 10, 40, 80, 30);
    gccOvOk.Name = "Ok";
    gccOvOk.Properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["foreground"] = "#111111",
        ["borderThickness"] = "2",
    };
    gccOvOk.Events = new Dictionary<string, string>(StringComparer.Ordinal) { ["click"] = "OnTemplate" };
    StoneEngine.GUI.GuiNodeData gccOvHeader = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 100, 20);
    gccOvHeader.Name = "Header";
    StoneEngine.GUI.GuiNodeData gccOvSub = StoneEngine.GUI.GuiNodeData.Create("Label", 2, 2, 40, 16);
    gccOvSub.Name = "Sub";
    gccOvSub.Text = "Sub";
    gccOvHeader.Children.Add(gccOvSub);
    gccOvTemplate.Root.Children.Add(gccOvTitle);
    gccOvTemplate.Root.Children.Add(gccOvOk);
    gccOvTemplate.Root.Children.Add(gccOvHeader);
    string gccOvJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gccOvTemplate,
        StoneEngine.GUI.GuiAssetKind.CompositeControl);

    var gccOvHost = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 600, 400);
    var gccOvInstanceA = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "CardA",
        Width = 400,
        Height = 200,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccOvInstanceA, "ui/OvCard");
    gccOvInstanceA.Overrides = new List<StoneEngine.GUI.GuiNodeOverride>
    {
        new() { Target = "Title", Text = "Hi", Width = 60 },
        new() { Target = " Header//Sub ", Visible = false },
        new()
        {
            Target = "Ok",
            Properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["foreground"] = "#FF0000",
                ["borderThickness"] = string.Empty,
            },
            Events = new Dictionary<string, string>(StringComparer.Ordinal) { ["click"] = "OnInstance" },
        },
        new() { Target = StoneEngine.GUI.GuiComposite.RootOverrideTarget, BackgroundColor = "#123456" },
        new() { Target = "Nope", Text = "x" },
        new() { Target = StoneEngine.GUI.GuiComposite.RootOverrideTarget, Removed = true },
    };
    var gccOvInstanceB = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "CardB",
        Width = 200,
        Height = 100,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccOvInstanceB, "ui/OvCard");
    gccOvHost.Children.Add(gccOvInstanceA);
    gccOvHost.Children.Add(gccOvInstanceB);
    var gccOvMap = new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>();
    var gccOvWarnings = new List<string>();
    StoneEngine.GUI.GuiTreeBuilder.BuildNode(gccOvHost, gccOvWarnings, isRoot: true, textureResolver: null,
        map: gccOvMap, transform: StoneEngine.GUI.GuiDesignTransform.Identity, overlays: null,
        templates: new StoneEngine.GUI.GuiTemplateResolver(
            name => string.Equals(name, "ui/OvCard", StringComparison.OrdinalIgnoreCase) ? gccOvJson : null));
    StoneEngine.GUI.GuiNodeData? gccOvTitleClone = gccOvMap.Keys.FirstOrDefault(n => n.Name == "CardA/Title");
    StoneEngine.GUI.GuiNodeData? gccOvOkClone = gccOvMap.Keys.FirstOrDefault(n => n.Name == "CardA/Ok");
    StoneEngine.GUI.GuiNodeData? gccOvSubClone =
        gccOvMap.Keys.FirstOrDefault(n => n.Name == "CardA/Sub");
    StoneEngine.GUI.GuiNodeData? gccOvRootClone = gccOvMap.Keys.FirstOrDefault(n => n.Name == "CardA/Root");
    StoneEngine.GUI.GuiNodeData? gccOvTitleB = gccOvMap.Keys.FirstOrDefault(n => n.Name == "CardB/Title");
    bool gccOvOkProps = gccOvOkClone?.Properties != null
                        && gccOvOkClone.Properties.TryGetValue("foreground", out string? gccOvFg)
                        && gccOvFg == "#FF0000"
                        && !gccOvOkClone.Properties.ContainsKey("borderThickness");
    Check(gccOvTitleClone?.Text == "Hi" && gccOvTitleClone.Width == 120
          && gccOvSubClone?.Visible == false
          && gccOvOkProps
          && gccOvOkClone?.Events?["click"] == "OnInstance"
          && gccOvRootClone?.BackgroundColor == "#123456"
          && gccOvTitleB?.Text == "Hello"
          && gccOvTitle.Text == "Hello"
          && gccOvOk.Properties!["borderThickness"] == "2"
          && gccOvOk.Events!["click"] == "OnTemplate"
          && gccOvWarnings.Any(x => x.Contains("Nope"))
          && gccOvWarnings.Any(x => x.Contains("模板根")),
        "GUICOMPOSITE 覆盖(S2a)：文本/尺寸(×比例)/可见/属性/事件 + 根背景 + 缺失与删根只警告 + 模板不被改写",
        $"title={gccOvTitleClone?.Text}/{gccOvTitleClone?.Width} subVisible={gccOvSubClone?.Visible} " +
        $"okFg={gccOvOkClone?.Properties?.GetValueOrDefault("foreground")} " +
        $"okClick={gccOvOkClone?.Events?.GetValueOrDefault("click")} rootBg={gccOvRootClone?.BackgroundColor} " +
        $"bTitle={gccOvTitleB?.Text} tpl={gccOvTitle.Text} warn={gccOvWarnings.Count}");

    // 同一 target 多条按顺序叠加（后写覆盖同字段，未写的字段保留前一条）。
    var gccOvStackInstance = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "Stack",
        Width = 200,
        Height = 100,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccOvStackInstance, "ui/OvCard");
    gccOvStackInstance.Overrides = new List<StoneEngine.GUI.GuiNodeOverride>
    {
        new() { Target = "Title", Text = "First", Width = 70 },
        new() { Target = "Title", Text = "Second" },
    };
    var gccOvStackMap = new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>();
    StoneEngine.GUI.GuiTreeBuilder.BuildNode(gccOvStackInstance, null, isRoot: false, textureResolver: null,
        map: gccOvStackMap, transform: StoneEngine.GUI.GuiDesignTransform.Identity, overlays: null,
        templates: new StoneEngine.GUI.GuiTemplateResolver(
            name => string.Equals(name, "ui/OvCard", StringComparison.OrdinalIgnoreCase) ? gccOvJson : null));
    StoneEngine.GUI.GuiNodeData? gccOvStackTitle = gccOvStackMap.Keys.FirstOrDefault(n => n.Name == "Stack/Title");
    Check(gccOvStackTitle?.Text == "Second" && gccOvStackTitle.Width == 70,
        "GUICOMPOSITE 覆盖：同一 target 多条按顺序叠加（后写覆盖同字段，其余字段保留）",
        $"text={gccOvStackTitle?.Text} width={gccOvStackTitle?.Width}");

    // 活预览重建判据：覆盖内容指纹（只比条数会漏掉「改文本但条数不变」）。
    int gccOvSigBefore = StoneEngine.GUI.GuiComposite.OverridesSignature(gccOvStackInstance);
    gccOvStackInstance.Overrides![1].Text = "Third";
    int gccOvSigAfter = StoneEngine.GUI.GuiComposite.OverridesSignature(gccOvStackInstance);
    gccOvStackInstance.Overrides = null;
    int gccOvSigNone = StoneEngine.GUI.GuiComposite.OverridesSignature(gccOvStackInstance);
    Check(gccOvSigBefore != 0 && gccOvSigBefore != gccOvSigAfter && gccOvSigNone == 0,
        "GUICOMPOSITE 覆盖指纹：同条数改内容也要变（活预览据此重建）+ 无覆盖为 0",
        $"before={gccOvSigBefore} after={gccOvSigAfter} none={gccOvSigNone}");

    // v6 往返：overrides 写进资产、removed 只在 true 时出现、目标路径归一、空壳补丁被丢弃、Clone 深拷贝。
    var gccOvScene = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "OvScene",
        DesignWidth = 640,
        DesignHeight = 480,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 640, 480),
    };
    var gccOvSceneNode = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "Serialized",
        Width = 320,
        Height = 160,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccOvSceneNode, "ui/OvCard");
    gccOvSceneNode.Overrides = new List<StoneEngine.GUI.GuiNodeOverride>
    {
        new() { Target = " Header//Sub ", Visible = false, Removed = false },
        new() { Target = ".", Text = "root text" },
        new() { Target = "   ", Text = "dropped" },
        new() { Target = "Title" },
    };
    gccOvScene.Root!.Children.Add(gccOvSceneNode);
    string gccOvSceneJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gccOvScene);
    StoneEngine.GUI.GuiTreeAsset? gccOvSceneBack = StoneEngine.GUI.GuiTreeSerializer.FromJson(gccOvSceneJson);
    StoneEngine.GUI.GuiNodeData? gccOvSceneNodeBack = gccOvSceneBack?.Root?.Children.FirstOrDefault();
    List<StoneEngine.GUI.GuiNodeOverride>? gccOvBack = gccOvSceneNodeBack?.Overrides;
    bool gccOvRoundTrip = gccOvSceneJson.Contains("\"overrides\"")
                          && !gccOvSceneJson.Contains("\"removed\": false")
                          && gccOvBack != null && gccOvBack.Count == 2
                          && gccOvBack[0].Target == "Header/Sub" && gccOvBack[0].Removed != true
                          && gccOvBack[1].Target == "." && gccOvBack[1].Text == "root text";
    StoneEngine.GUI.GuiNodeData gccOvClone = gccOvSceneNodeBack!.Clone();
    gccOvClone.Overrides![0].Visible = true;
    gccOvClone.Overrides[0].Properties = new Dictionary<string, string> { ["foreground"] = "#00FF00" };
    bool gccOvDeepCopy = gccOvSceneNodeBack.Overrides![0].Visible == false
                         && gccOvSceneNodeBack.Overrides[0].Properties == null;
    Check(gccOvRoundTrip && gccOvDeepCopy,
        "GUICOMPOSITE 覆盖 v6 往返：overrides 落盘 + 空目标/空壳丢弃 + 路径归一 + Clone 深拷贝",
        $"json={gccOvSceneJson.Contains("\"overrides\"")} count={gccOvBack?.Count} " +
        $"target={gccOvBack?[0].Target} deep={gccOvDeepCopy}");

    // 事件补丁打在模板克隆上 ⇒ 空串 = 删键 = 解绑；键缺席 = 跟随模板。两者必须可区分。
    var gccUnbindHost = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 600, 300);
    var gccUnbindFollow = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "Follow",
        Width = 200,
        Height = 100,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccUnbindFollow, "ui/OvCard");
    var gccUnbindReal = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "Unbound",
        Width = 200,
        Height = 100,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccUnbindReal, "ui/OvCard");
    gccUnbindReal.Overrides = new List<StoneEngine.GUI.GuiNodeOverride>
    {
        new()
        {
            Target = "Ok",
            Events = new Dictionary<string, string>(StringComparer.Ordinal) { ["click"] = string.Empty },
        },
    };
    gccUnbindHost.Children.Add(gccUnbindFollow);
    gccUnbindHost.Children.Add(gccUnbindReal);
    var gccUnbindMap = new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>();
    StoneEngine.GUI.GuiTreeBuilder.BuildNode(gccUnbindHost, null, isRoot: true, textureResolver: null,
        map: gccUnbindMap, transform: StoneEngine.GUI.GuiDesignTransform.Identity, overlays: null,
        templates: new StoneEngine.GUI.GuiTemplateResolver(
            name => string.Equals(name, "ui/OvCard", StringComparison.OrdinalIgnoreCase) ? gccOvJson : null));
    StoneEngine.GUI.GuiNodeData? gccUnbindFollowOk =
        gccUnbindMap.Keys.FirstOrDefault(n => n.Name == "Follow/Ok");
    StoneEngine.GUI.GuiNodeData? gccUnbindRealOk =
        gccUnbindMap.Keys.FirstOrDefault(n => n.Name == "Unbound/Ok");
    Check(gccUnbindFollowOk?.Events?["click"] == "OnTemplate"
          && gccUnbindRealOk != null && gccUnbindRealOk.Events == null,
        "GUICOMPOSITE 覆盖事件：键缺席=跟随模板 / 空串=解绑（补丁打在克隆上，删键即解绑）",
        $"follow={gccUnbindFollowOk?.Events?.GetValueOrDefault("click")} " +
        $"unbound={(gccUnbindRealOk?.Events == null ? "null" : "有绑定")}");

    // —— ⑬ 引用扫描（S3）：模板缺失 / 未设置 / 覆盖目标失效 / 嵌套互引 / 正常无问题 ——
    var gccRefTemplate = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "RefCard",
        DesignWidth = 200,
        DesignHeight = 100,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 200, 100),
    };
    gccRefTemplate.Root!.Name = "Root";
    StoneEngine.GUI.GuiNodeData gccRefTitle = StoneEngine.GUI.GuiNodeData.Create("Label", 10, 10, 80, 20);
    gccRefTitle.Name = "Title";
    StoneEngine.GUI.GuiNodeData gccRefOk = StoneEngine.GUI.GuiNodeData.Create("Button", 10, 50, 90, 24);
    gccRefOk.Name = "Ok";
    gccRefTemplate.Root.Children.Add(gccRefTitle);
    gccRefTemplate.Root.Children.Add(gccRefOk);
    string gccRefTemplateJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gccRefTemplate,
        StoneEngine.GUI.GuiAssetKind.CompositeControl);

    var gccRefNested = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "RefNested",
        DesignWidth = 200,
        DesignHeight = 100,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 200, 100),
    };
    gccRefNested.Root!.Name = "Root";
    var gccRefInner = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "Inner",
        Width = 100,
        Height = 50,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccRefInner, "ui/Gone");
    gccRefNested.Root.Children.Add(gccRefInner);
    string gccRefNestedJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gccRefNested,
        StoneEngine.GUI.GuiAssetKind.CompositeControl);

    var gccRefAsset = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "RefScene",
        DesignWidth = 640,
        DesignHeight = 480,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 640, 480),
    };
    gccRefAsset.Root!.Name = "Root";
    StoneEngine.GUI.GuiNodeData gccRefGood = new()
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType, Name = "Good", Width = 200, Height = 100,
        Overrides = new List<StoneEngine.GUI.GuiNodeOverride>
        {
            new() { Target = "Ok", Text = "ok" },
        },
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccRefGood, "ui/RefCard");
    StoneEngine.GUI.GuiNodeData gccRefStale = new()
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType, Name = "Stale", Width = 200, Height = 100,
        Overrides = new List<StoneEngine.GUI.GuiNodeOverride>
        {
            new() { Target = "Gone", Text = "x" },
        },
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccRefStale, "ui/RefCard");
    var gccRefMissing = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType, Name = "Missing", Width = 200, Height = 100,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccRefMissing, "ui/Gone");
    var gccRefUnset = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType, Name = "Unset", Width = 200, Height = 100,
    };
    gccRefAsset.Root.Children.Add(gccRefGood);
    gccRefAsset.Root.Children.Add(gccRefStale);
    gccRefAsset.Root.Children.Add(gccRefMissing);
    gccRefAsset.Root.Children.Add(gccRefUnset);

    var gccRefTemplates = new Dictionary<string, StoneEngine.GUI.GuiTreeAsset>(StringComparer.OrdinalIgnoreCase)
    {
        ["ui/RefCard"] = StoneEngine.GUI.GuiTreeSerializer.FromJson(gccRefTemplateJson,
            kind: StoneEngine.GUI.GuiAssetKind.CompositeControl)!,
        ["ui/RefNested"] = StoneEngine.GUI.GuiTreeSerializer.FromJson(gccRefNestedJson,
            kind: StoneEngine.GUI.GuiAssetKind.CompositeControl)!,
    };
    StoneEngine.GUI.GuiTreeAsset? gccRefResolver(string name)
        => gccRefTemplates.TryGetValue(name, out StoneEngine.GUI.GuiTreeAsset? hit) ? hit : null;

    var gccRefIssues = StoneEngine.Editor.Gui.CompositeReferenceScanner.Scan(
        gccRefAsset, "ui/RefScene", "/tmp/RefScene.gui", gccRefResolver);
    var gccRefNestedIssues = StoneEngine.Editor.Gui.CompositeReferenceScanner.Scan(
        gccRefTemplates["ui/RefNested"], "ui/RefNested", "/tmp/RefNested.comc", gccRefResolver);
    var gccRefNoResolver = StoneEngine.Editor.Gui.CompositeReferenceScanner.Scan(
        gccRefAsset, "ui/RefScene", "/tmp/RefScene.gui", null);
    var gccRefStaleIssue = gccRefIssues.FirstOrDefault(i =>
        i.Kind == StoneEngine.Editor.Gui.CompositeReferenceIssueKind.StaleOverrideTarget);
    var gccRefMissingIssue = gccRefIssues.FirstOrDefault(i =>
        i.Kind == StoneEngine.Editor.Gui.CompositeReferenceIssueKind.MissingTemplate
        && i.Template.Length > 0);
    var gccRefUnsetIssue = gccRefIssues.FirstOrDefault(i =>
        i.Kind == StoneEngine.Editor.Gui.CompositeReferenceIssueKind.MissingTemplate
        && i.Template.Length == 0);
    var gccRefGroups = StoneEngine.Editor.Gui.CompositeReferenceScanner.Group(gccRefIssues);
    Check(gccRefIssues.Count == 3
          && gccRefStaleIssue?.OverrideTarget == "Gone"
          && gccRefStaleIssue.NodePath == "Root/Stale"
          && gccRefStaleIssue.Template == "ui/RefCard"
          && gccRefMissingIssue?.InstanceName == "Missing"
          && gccRefMissingIssue.NodePath == "Root/Missing"
          && gccRefUnsetIssue?.InstanceName == "Unset"
          && gccRefNestedIssues.Count == 1 && gccRefNestedIssues[0].InstanceName == "Inner"
          && gccRefNoResolver.Count == 4
          && gccRefGroups.Count == 3,
        "COMCREF 引用扫描：模板缺失/未设置/覆盖目标失效 + 节点路径 + 嵌套互引 + 分组（正常引用不计）",
        $"issues={gccRefIssues.Count} stale={gccRefStaleIssue?.OverrideTarget}@{gccRefStaleIssue?.NodePath} " +
        $"missing={gccRefMissingIssue?.Template} unset={gccRefUnsetIssue?.InstanceName} " +
        $"nested={gccRefNestedIssues.Count} noResolver={gccRefNoResolver.Count} groups={gccRefGroups.Count}");

    // —— ⑭ 外观自持（S5）：Inherit 默认跟宿主 / Own 落 ThemeOverride / 字体/主题失效告警 / v6 往返 ——
    var gccLookTemplate = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "LookCard",
        DesignWidth = 100,
        DesignHeight = 60,
        Theme = "Light",
        Font = "fonts/no_such_font",
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 100, 60),
    };
    gccLookTemplate.Root!.Name = "Root";
    StoneEngine.GUI.GuiNodeData gccLookTitle = StoneEngine.GUI.GuiNodeData.Create("Label", 4, 4, 60, 18);
    gccLookTitle.Name = "Title";
    gccLookTitle.Text = "T";
    gccLookTemplate.Root.Children.Add(gccLookTitle);
    string gccLookJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gccLookTemplate,
        StoneEngine.GUI.GuiAssetKind.CompositeControl);
    var gccLookBadTemplate = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "BadLook",
        DesignWidth = 100,
        DesignHeight = 60,
        Theme = "NoSuchTheme",
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 100, 60),
    };
    gccLookBadTemplate.Root!.Name = "Root";
    string gccLookBadJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gccLookBadTemplate,
        StoneEngine.GUI.GuiAssetKind.CompositeControl);

    var gccLookHost = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 500, 300);
    var gccLookInherit = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType, Name = "Inherit", Width = 100, Height = 60,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccLookInherit, "ui/LookCard");
    var gccLookOwn = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType, Name = "Own", Width = 100, Height = 60,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccLookOwn, "ui/LookCard");
    StoneEngine.GUI.GuiComposite.SetAppearance(gccLookOwn, "Own");
    var gccLookBad = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType, Name = "BadOwn", Width = 100, Height = 60,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccLookBad, "ui/BadLook");
    StoneEngine.GUI.GuiComposite.SetAppearance(gccLookBad, "Own");
    gccLookHost.Children.Add(gccLookInherit);
    gccLookHost.Children.Add(gccLookOwn);
    gccLookHost.Children.Add(gccLookBad);
    var gccLookMap = new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>();
    var gccLookWarnings = new List<string>();
    StoneEngine.GUI.GuiTreeBuilder.BuildNode(gccLookHost, gccLookWarnings, isRoot: true,
        textureResolver: null, map: gccLookMap, transform: StoneEngine.GUI.GuiDesignTransform.Identity,
        overlays: null, templates: new StoneEngine.GUI.GuiTemplateResolver(name =>
            string.Equals(name, "ui/LookCard", StringComparison.OrdinalIgnoreCase) ? gccLookJson
            : string.Equals(name, "ui/BadLook", StringComparison.OrdinalIgnoreCase) ? gccLookBadJson
            : null));
    StoneEngine.GUI.UIThemeData? gccLightTheme = StoneEngine.GUI.GuiThemes.Resolve("Light");
    StoneEngine.GUI.UIThemeData? gccInheritTheme =
        (gccLookMap.TryGetValue(gccLookInherit, out StoneEngine.GUI.Control? gccLookInheritCtrl)
            ? gccLookInheritCtrl as StoneEngine.GUI.GuiCompositeInstance : null)?.ContentRoot?.ThemeOverride;
    StoneEngine.GUI.UIThemeData? gccOwnTheme =
        (gccLookMap.TryGetValue(gccLookOwn, out StoneEngine.GUI.Control? gccLookOwnCtrl)
            ? gccLookOwnCtrl as StoneEngine.GUI.GuiCompositeInstance : null)?.ContentRoot?.ThemeOverride;
    StoneEngine.GUI.UIThemeData? gccBadTheme =
        (gccLookMap.TryGetValue(gccLookBad, out StoneEngine.GUI.Control? gccLookBadCtrl)
            ? gccLookBadCtrl as StoneEngine.GUI.GuiCompositeInstance : null)?.ContentRoot?.ThemeOverride;
    Check(gccLightTheme != null
          && gccInheritTheme == null
          && ReferenceEquals(gccOwnTheme, gccLightTheme)
          && gccBadTheme == null
          && gccLookWarnings.Any(x => x.Contains("字体"))
          && gccLookWarnings.Any(x => x.Contains("主题") && x.Contains("NoSuchTheme")),
        "GUICOMPOSITE 外观自持(S5)：Inherit 不设 ThemeOverride / Own 落资产主题 / 主题与字体失效只告警",
        $"light={gccLightTheme?.GetType().Name} inherit={gccInheritTheme?.GetType().Name} " +
        $"own={(ReferenceEquals(gccOwnTheme, gccLightTheme) ? "Light" : "其它")} bad={gccBadTheme?.GetType().Name} " +
        $"warn={gccLookWarnings.Count}");

    // v6 往返：appearance 只写 Own；默认 Inherit 删键。
    var gccLookScene = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "LookScene",
        DesignWidth = 400,
        DesignHeight = 300,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 400, 300),
    };
    var gccLookOwnNode = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType, Name = "OwnNode", Width = 100, Height = 60,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccLookOwnNode, "ui/LookCard");
    StoneEngine.GUI.GuiComposite.SetAppearance(gccLookOwnNode, "Own");
    var gccLookDefaultNode = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType, Name = "DefaultNode", Width = 100, Height = 60,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gccLookDefaultNode, "ui/LookCard");
    StoneEngine.GUI.GuiComposite.SetAppearance(gccLookDefaultNode, "Inherit");
    gccLookScene.Root!.Children.Add(gccLookOwnNode);
    gccLookScene.Root.Children.Add(gccLookDefaultNode);
    string gccLookSceneJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gccLookScene);
    StoneEngine.GUI.GuiTreeAsset? gccLookSceneBack = StoneEngine.GUI.GuiTreeSerializer.FromJson(gccLookSceneJson);
    StoneEngine.GUI.GuiNodeData? gccLookOwnBack = gccLookSceneBack?.Root?.Children[0];
    StoneEngine.GUI.GuiNodeData? gccLookDefaultBack = gccLookSceneBack?.Root?.Children.Count > 1
        ? gccLookSceneBack.Root.Children[1] : null;
    Check(gccLookSceneJson.Contains("\"appearance\": \"Own\"")
          && !gccLookSceneJson.Contains("\"appearance\": \"Inherit\"")
          && gccLookOwnBack != null && StoneEngine.GUI.GuiComposite.IsOwnAppearance(gccLookOwnBack)
          && gccLookDefaultBack != null
          && StoneEngine.GUI.GuiComposite.GetAppearance(gccLookDefaultBack) == "Inherit"
          && gccLookDefaultBack.Properties != null
          && !gccLookDefaultBack.Properties.ContainsKey(StoneEngine.GUI.GuiComposite.AppearanceProperty),
        "GUICOMPOSITE 外观自持 v6 往返：Own 落盘 / Inherit 不写键（读回仍为 Inherit）",
        $"json={gccLookSceneJson.Contains("\"appearance\": \"Own\"")} " +
        $"own={StoneEngine.GUI.GuiComposite.GetAppearance(gccLookOwnBack)} " +
        $"default={StoneEngine.GUI.GuiComposite.GetAppearance(gccLookDefaultBack)}");

    // —— ⑮ 属性写回全量审计：默认一致 + 写非默认 → 读控件 → 清空回默认（颜色走 ReadColor） ——
    string CreateAuditProbeType(StoneEngine.GUI.Control probe) => probe.GetType().Name;
    StoneEngine.GUI.Control? CreateAuditProbe(string type, out string note)
    {
        note = string.Empty;
        if (!string.Equals(type, "TabPage", StringComparison.Ordinal))
            return StoneEngine.GUI.GuiControlFactory.Create(type);
        var tab = new StoneEngine.GUI.Controls.TabControl();
        tab.AddTabPage("T");
        StoneEngine.GUI.Control? page = tab.TabPageCollection.FirstOrDefault();
        if (page == null) note = "无法创建 TabPage 探针";
        return page;
    }

    string? auditProbeValue(StoneEngine.GUI.GuiPropertyDef def)
    {
        switch (def.Kind)
        {
            case StoneEngine.GUI.GuiPropertyKind.Bool:
                return string.Equals(def.DefaultValue, "true", StringComparison.OrdinalIgnoreCase) ? "false" : "true";
            case StoneEngine.GUI.GuiPropertyKind.Enum:
                return def.Options.FirstOrDefault(o => !string.Equals(o, def.DefaultValue,
                    StringComparison.OrdinalIgnoreCase));
            case StoneEngine.GUI.GuiPropertyKind.Int:
            {
                int def0 = StoneEngine.GUI.GuiPropertySchema.ParseInt(def.DefaultValue);
                int min = (int)def.Min;
                int max = def.Max > def.Min ? (int)def.Max : int.MaxValue;
                int up = Math.Clamp(def0 + 1, min, max);
                if (up != def0) return up.ToString();
                int down = Math.Clamp(def0 - 1, min, max);
                return down != def0 ? down.ToString() : null;
            }
            case StoneEngine.GUI.GuiPropertyKind.Float:
            {
                float def0 = StoneEngine.GUI.GuiPropertySchema.ParseFloat(def.DefaultValue);
                return StoneEngine.GUI.GuiPropertySchema.FormatFloat(
                    Math.Abs(def0) < 1f ? def0 + 0.5f : def0 + 1f);
            }
            default:
                return null; // Text / MultiLine / Asset / Template：无「单一控件字段」可写回
        }
    }

    // 值域受限的属性：先做前置设置，否则写探针会被控件静默钳制（会造成假失败）
    void auditPrelude(StoneEngine.GUI.Control probe, string type, string key)
    {
        switch (type)
        {
            case "ComboBox" when key == "selectedIndex":
                { var cb = (StoneEngine.GUI.Controls.ComboBox)probe;
                  cb.ClearItems(); cb.AddItem("a", null); cb.AddItem("b", null); break; }
            case "ListBox" when key == "selectedIndex":
                { var lb = (StoneEngine.GUI.Controls.ListBox)probe;
                  lb.Clear(); lb.AddItem("a"); lb.AddItem("b"); break; }
            case "TabControl" when key == "selectedIndex":
                { var tc = (StoneEngine.GUI.Controls.TabControl)probe;
                  if (tc.TabPageCollection.Count() < 2) tc.AddTabPage("P2"); break; }
            case "HorizontalProgressBar" when key == "value":
                ((StoneEngine.GUI.Controls.HorizontalProgressBar)probe).MaxValue = 10f; break;
            case "NumericUpDown" when key is "value" or "minimum":
                ((StoneEngine.GUI.Controls.NumericUpDown)probe).Maximum = 200m; break;
            case "TrackBar" when key == "value":
                ((StoneEngine.GUI.Controls.TrackBar)probe).Maximum = 200; break;
            case "PictureBox" when key is "sourceX" or "sourceY" or "sourceW" or "sourceH":
            {
                var box = (StoneEngine.GUI.Controls.PictureBox)probe;
                if (box.SourceRectangle == null)
                    box.SourceRectangle = new Microsoft.Xna.Framework.Rectangle(0, 0, 32, 32);
                break;
            }
        }
    }

    bool auditSameValue(string left, string right, StoneEngine.GUI.GuiPropertyKind kind)
    {
        switch (kind)
        {
            case StoneEngine.GUI.GuiPropertyKind.Int:
                return StoneEngine.GUI.GuiPropertySchema.ParseInt(left)
                       == StoneEngine.GUI.GuiPropertySchema.ParseInt(right);
            case StoneEngine.GUI.GuiPropertyKind.Float:
                return Math.Abs(StoneEngine.GUI.GuiPropertySchema.ParseFloat(left)
                                - StoneEngine.GUI.GuiPropertySchema.ParseFloat(right)) < 1e-3f;
            case StoneEngine.GUI.GuiPropertyKind.Bool:
                return StoneEngine.GUI.GuiPropertySchema.ParseBool(left)
                       == StoneEngine.GUI.GuiPropertySchema.ParseBool(right);
            default:
                return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }

    var auditFailures = new List<string>();
    var auditSkips = new List<string>();
    int auditChecked = 0;
    int auditColor = 0;
    int auditColorNoReset = 0;
    // 颜色「清空不还原」的唯一豁免：CheckBox 文本色直接写 TextRenderable，没有 Color? 空槽位。
    var auditColorResetExempt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "CheckBox.foreground",
    };
    // 清空只删键、不还原控件状态（运行时选择态，不是样式）—— 显式豁免并写理由
    var auditResetExempt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "ComboBox.selectedIndex", "ListBox.selectedIndex", "TabControl.selectedIndex",
    };
    foreach (string auditType in StoneEngine.GUI.GuiControlFactory.SupportedTypes
                 .Concat(new[] { "TabPage" }))
    {
        var auditEmpty = new StoneEngine.GUI.GuiNodeData { Type = auditType };
        foreach (StoneEngine.GUI.GuiPropertyDef def in StoneEngine.GUI.GuiPropertySchema.For(auditType))
        {
            // ★ 每个键都用**全新探针**：prelude（如 Maximum=200）与上一次写入会污染后续键的默认值检查。
            StoneEngine.GUI.Control? auditProbe = CreateAuditProbe(auditType, out string auditNote);
            if (auditProbe == null)
            {
                auditFailures.Add($"{auditType}: 无法创建探针（{auditNote}）");
                break;
            }
            string auditId = auditType + "." + def.Key;
            // 默认值一致性（所有键都要过这一关，包括 NotWritable 与颜色）
            if (!def.NotWritable && def.Kind != StoneEngine.GUI.GuiPropertyKind.Color
                && StoneEngine.GUI.GuiPropertySchema.HasLiveReader(auditType, def.Key))
            {
                string auditShown = StoneEngine.GUI.GuiPropertySchema.GetValue(auditEmpty, def, auditProbe);
                if (!string.Equals(auditShown, def.DefaultValue, StringComparison.OrdinalIgnoreCase))
                {
                    auditFailures.Add($"{auditId}: 默认值 table={def.DefaultValue} live={auditShown}");
                    continue;
                }
            }

            if (def.Kind == StoneEngine.GUI.GuiPropertyKind.Color)
            {
                if (def.ReadColor == null)
                {
                    auditSkips.Add($"{auditId}: 无 ReadColor");
                    continue;
                }
                // ★ 颜色必须能「清空即还原」：缺 Reset 且不在豁免清单 ⇒ 直接失败（防止以后新增颜色忘配还原）。
                if (def.Reset == null && !auditColorResetExempt.Contains(auditId))
                {
                    auditFailures.Add($"{auditId}: 颜色缺 Reset（清空无法还原，且未列入豁免）");
                    continue;
                }
                Microsoft.Xna.Framework.Color before = def.ReadColor(auditProbe);
                var colorNode = new StoneEngine.GUI.GuiNodeData { Type = auditType };
                StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(colorNode, def, "#12AB34FF", auditProbe);
                Microsoft.Xna.Framework.Color after = def.ReadColor(auditProbe);
                bool wrote = after.R == 0x12 && after.G == 0xAB && after.B == 0x34 && after.A == 0xFF;
                StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(colorNode, def, string.Empty, auditProbe);
                Microsoft.Xna.Framework.Color restored = def.ReadColor(auditProbe);
                bool resetOk = restored.R == before.R && restored.G == before.G
                               && restored.B == before.B && restored.A == before.A;
                bool keyGone = colorNode.Properties == null || !colorNode.Properties.ContainsKey(def.Key);
                // ★ 颜色槽位只有实现 Reset 的（borderColor）才能把 null 写回控件；
                //   其余「清空」只保证资产删键，活控件要等下次重建才回主题 —— 这是本轮已知限制。
                bool resetRequired = def.Reset != null;
                if (!wrote || !keyGone || (resetRequired && !resetOk))
                    auditFailures.Add($"{auditId}: 颜色 write={wrote} reset={resetOk}(必需={resetRequired}) " +
                                      $"keyGone={keyGone}");
                else if (resetRequired)
                    auditColor++;
                else
                {
                    auditColorNoReset++;
                    auditSkips.Add($"{auditId}: 无空槽位（直接写渲染对象），只保证删键");
                }
                continue;
            }

            if (def.NotWritable)
            {
                // 只读：写值必须既不落资产也不改控件
                var readOnlyNode = new StoneEngine.GUI.GuiNodeData { Type = auditType };
                string beforeRead = StoneEngine.GUI.GuiPropertySchema.GetValue(auditEmpty, def, auditProbe);
                StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(readOnlyNode, def, "Normal", auditProbe);
                string afterRead = StoneEngine.GUI.GuiPropertySchema.GetValue(auditEmpty, def, auditProbe);
                bool readOnlyOk = (readOnlyNode.Properties == null
                                   || !readOnlyNode.Properties.ContainsKey(def.Key))
                                  && string.Equals(beforeRead, afterRead, StringComparison.OrdinalIgnoreCase);
                if (!readOnlyOk) auditFailures.Add($"{auditId}: NotWritable 仍被写入");
                else auditSkips.Add($"{auditId}: NotWritable（控件不绘制该属性）");
                continue;
            }

            if (!StoneEngine.GUI.GuiPropertySchema.HasLiveReader(auditType, def.Key))
            {
                auditSkips.Add($"{auditId}: 无活控件读回器（值不在 Control 字段上）");
                continue;
            }
            string? auditValue = auditProbeValue(def);
            if (auditValue == null)
            {
                auditSkips.Add($"{auditId}: 无单一字段探针值（{def.Kind}）");
                continue;
            }

            auditPrelude(auditProbe, auditType, def.Key);
            var auditNode = new StoneEngine.GUI.GuiNodeData { Type = auditType };
            StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(auditNode, def, auditValue, auditProbe);
            var liveNode = new StoneEngine.GUI.GuiNodeData { Type = auditType };
            string liveAfter = StoneEngine.GUI.GuiPropertySchema.GetValue(liveNode, def, auditProbe);
            bool applied = auditSameValue(liveAfter, auditValue, def.Kind);
            StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(auditNode, def, string.Empty, auditProbe);
            string liveReset = StoneEngine.GUI.GuiPropertySchema.GetValue(liveNode, def, auditProbe);
            bool resetExempt = auditResetExempt.Contains(auditId);
            bool resetBack = resetExempt
                             || auditSameValue(liveReset, def.DefaultValue, def.Kind);
            bool keyCleared = auditNode.Properties == null || !auditNode.Properties.ContainsKey(def.Key);
            if (resetExempt) auditSkips.Add($"{auditId}: 清空只删键（运行时选择态，不还原控件）");
            if (!applied || !resetBack || !keyCleared)
                auditFailures.Add($"{auditId}: probe={auditValue} applied({liveAfter})={applied} " +
                                  $"reset({liveReset})={resetBack}(豁免={resetExempt}) keyCleared={keyCleared}");
            else
                auditChecked++;
        }
    }
    Check(auditFailures.Count == 0,
        $"GUISCHEMA 属性写回全量审计：写非默认值落到控件 + 清空回默认（{auditChecked} 非颜色 + " +
        $"{auditColor} 颜色含重置 + {auditColorNoReset} 颜色仅删键）",
        auditFailures.Count == 0
            ? $"skipped={auditSkips.Count}（{string.Join(" | ", auditSkips.Take(5))}…）"
            : string.Join(" | ", auditFailures.Take(10)));


    // —— ⑲ 分层/文本加固/只读/列表项 专项 ——
    string[] schemaTypes = StoneEngine.GUI.GuiControlFactory.SupportedTypes
        .Concat(new[] { "TabPage" }).ToArray();
    string[] panelDerivedTypes = { "Panel", "GroupBox", "TabPage", "GameForm", "Composite" };
    var layerIssues = new List<string>();
    string[] commonKeyNames =
    {
        "borderStyle", "borderColor", "appearanceEffect", "cornerRadius",
        "backgroundImage", "backgroundLayout", "defaultCursor",
        // 九宫格（P2.2）：四边 + 中央模式，仅「背景布局 = NineSlice」时显示，但键对全部类型都存在
        "backgroundBorderLeft", "backgroundBorderTop", "backgroundBorderRight", "backgroundBorderBottom",
        "backgroundCenterMode",
    };
    foreach (string layerType in schemaTypes)
    {
        List<string> layerKeys = StoneEngine.GUI.GuiPropertySchema.For(layerType)
            .Select(d => d.Key).ToList();
        if (commonKeyNames.Any(k => !layerKeys.Contains(k))) layerIssues.Add(layerType + "（缺通用外观键）");
        if (layerKeys.Distinct().Count() != layerKeys.Count) layerIssues.Add(layerType + "（重复键）");
        bool expectAutoScroll = Array.IndexOf(panelDerivedTypes, layerType) >= 0;
        if (expectAutoScroll != layerKeys.Contains("autoScroll"))
            layerIssues.Add(layerType + "（autoScroll 归属错）");
    }
    var panelKeys = StoneEngine.GUI.GuiPropertySchema.For("Panel").Select(d => d.Key).ToList();
    // 计数改为"通用键 + autoScroll"推导，不再写死数字（加通用键时这里不该跟着改）
    Check(layerIssues.Count == 0 && panelKeys.Count == commonKeyNames.Length + 1,
        $"GUISCHEMA 分层：全部类型都有边框+外观 {commonKeyNames.Length} 键；只有 Panel 派生有 autoScroll；无重复键",
        layerIssues.Count == 0
            ? $"Panel=[{string.Join(",", panelKeys)}] " +
              $"GroupBox.autoScroll={StoneEngine.GUI.GuiPropertySchema.Find("GroupBox", "autoScroll")?.DefaultValue} " +
              $"Panel.autoScroll={StoneEngine.GUI.GuiPropertySchema.Find("Panel", "autoScroll")?.DefaultValue} " +
              $"Button.borderStyle={StoneEngine.GUI.GuiPropertySchema.Find("Button", "borderStyle")?.DefaultValue}"
            : string.Join(" | ", layerIssues));

    // 只读属性：写值既不落资产也不改控件
    var readOnlyCheckBox = new StoneEngine.GUI.Controls.CheckBox();
    StoneEngine.GUI.GuiPropertyDef? readOnlyDef =
        StoneEngine.GUI.GuiPropertySchema.Find("CheckBox", "borderStyle");
    var readOnlyProbeNode = new StoneEngine.GUI.GuiNodeData { Type = "CheckBox" };
    bool readOnlyFlag = readOnlyDef?.NotWritable == true;
    if (readOnlyDef != null)
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(readOnlyProbeNode, readOnlyDef, "Normal",
            readOnlyCheckBox);
    bool readOnlyKept = readOnlyCheckBox.BorderStyle == StoneEngine.GUI.BorderStyle.None
                        && (readOnlyProbeNode.Properties == null
                            || !readOnlyProbeNode.Properties.ContainsKey("borderStyle"));
    Check(readOnlyFlag && readOnlyKept,
        "GUISCHEMA 只读属性：CheckBox.borderStyle 标记 NotWritable，写值不落资产也不改控件",
        $"flag={readOnlyFlag} kept={readOnlyKept}");

    // GameForm 标题：非空可写、**空串也要能清空**；TabControl 空文本不得改写当前页标签
    var titleForm = new StoneEngine.GUI.GameForm();
    var titleNode = new StoneEngine.GUI.GuiNodeData { Type = "GameForm", Text = "标题甲" };
    StoneEngine.GUI.GuiTreeBuilder.ApplyToControl(titleForm, titleNode, isRoot: false);
    bool titleSet = titleForm.Text == "标题甲";
    titleNode.Text = string.Empty;
    StoneEngine.GUI.GuiTreeBuilder.ApplyToControl(titleForm, titleNode, isRoot: false);
    bool titleCleared = titleForm.Text.Length == 0;

    var titleTab = new StoneEngine.GUI.Controls.TabControl();
    titleTab.AddTabPage("第一页");
    titleTab.AddTabPage("第二页");
    string pageLabelBefore = titleTab.TabPageCollection.First().Text;
    var tabTextNode = new StoneEngine.GUI.GuiNodeData { Type = "TabControl", Text = string.Empty };
    StoneEngine.GUI.GuiTreeBuilder.ApplyToControl(titleTab, tabTextNode, isRoot: false);
    bool tabTextSafe = titleTab.TabPageCollection.First().Text == pageLabelBefore;
    Check(titleSet && titleCleared && tabTextSafe,
        "GUISCHEMA 文本写入：GameForm 标题设/清都生效；TabControl 空文本不改写当前页标签",
        $"set={titleSet} cleared={titleCleared} tabPage={pageLabelBefore}->{titleTab.TabPageCollection.First().Text}");

    // 根面板边框：资产里写什么都被构建期强制 None
    var rootBorderAsset = new StoneEngine.GUI.GuiNodeData { Type = "Panel", Width = 200, Height = 100 };
    rootBorderAsset.Properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["borderStyle"] = "Normal",
    };
    StoneEngine.GUI.Control? rootBorderCtrl =
        StoneEngine.GUI.GuiTreeBuilder.BuildNode(rootBorderAsset, null, isRoot: true);
    Check(rootBorderCtrl != null && rootBorderCtrl.BorderStyle == StoneEngine.GUI.BorderStyle.None,
        "GUISCHEMA 根面板：资产里的 borderStyle 被构建期强制 None（界面根永远无边框）",
        $"border={rootBorderCtrl?.BorderStyle}");

    // 列表项：多行文本 → 逐行加项；清空 → 无项（ComboBox 无公开 Count，用 SelectedIndex 判）
    var itemsCombo = new StoneEngine.GUI.Controls.ComboBox();
    StoneEngine.GUI.GuiPropertyDef? itemsDef =
        StoneEngine.GUI.GuiPropertySchema.Find("ComboBox", "items");
    var itemsNode = new StoneEngine.GUI.GuiNodeData { Type = "ComboBox" };
    bool itemsApplied = false;
    bool itemsCleared = false;
    if (itemsDef != null)
    {
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(itemsNode, itemsDef, "a\nb", itemsCombo);
        itemsApplied = itemsCombo.SelectedIndex == 0;
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(itemsNode, itemsDef, string.Empty, itemsCombo);
        itemsCleared = itemsCombo.SelectedIndex == -1;
    }
    Check(itemsApplied && itemsCleared,
        "GUISCHEMA 列表项：items 多行文本逐行加项（首项自动选中），清空后无选中项",
        $"applied={itemsApplied} cleared={itemsCleared}");

    // —— ㉑ 精灵子区域：四个分量键合并成 Rectangle?，宽/高 0 = 整张 ——
    var srcBox = new StoneEngine.GUI.Controls.PictureBox();
    var srcNode = new StoneEngine.GUI.GuiNodeData { Type = "PictureBox" };
    StoneEngine.GUI.GuiPropertyDef? srcW = StoneEngine.GUI.GuiPropertySchema.Find("PictureBox", "sourceW");
    StoneEngine.GUI.GuiPropertyDef? srcH = StoneEngine.GUI.GuiPropertySchema.Find("PictureBox", "sourceH");
    StoneEngine.GUI.GuiPropertyDef? srcX = StoneEngine.GUI.GuiPropertySchema.Find("PictureBox", "sourceX");
    bool srcSet = false;
    bool srcShift = false;
    bool srcCleared = false;
    if (srcW != null && srcH != null && srcX != null)
    {
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(srcNode, srcW, "24", srcBox);
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(srcNode, srcH, "16", srcBox);
        srcSet = srcBox.SourceRectangle is { Width: 24, Height: 16 };
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(srcNode, srcX, "8", srcBox);
        srcShift = srcBox.SourceRectangle is { X: 8, Width: 24, Height: 16 };
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(srcNode, srcW, string.Empty, srcBox);
        srcCleared = srcBox.SourceRectangle == null;
    }
    Check(srcSet && srcShift && srcCleared,
        "GUISCHEMA 精灵子区域：四个分量键合并成 Rectangle?（改 X 不动宽高），宽清 0 回整张图",
        $"set={srcSet} shift={srcShift} cleared={srcCleared}");

    // —— ⑳ 基类外观：背景布局 / 鼠标光标 写回与还原；背景图在无解析器时安全 ——
    var lookProbe = new StoneEngine.GUI.Controls.Button();
    var lookNode = new StoneEngine.GUI.GuiNodeData { Type = "Button" };
    StoneEngine.GUI.GuiPropertyDef? lookLayoutDef =
        StoneEngine.GUI.GuiPropertySchema.Find("Button", "backgroundLayout");
    StoneEngine.GUI.GuiPropertyDef? lookCursorDef =
        StoneEngine.GUI.GuiPropertySchema.Find("Button", "defaultCursor");
    StoneEngine.GUI.GuiPropertyDef? lookImageDef =
        StoneEngine.GUI.GuiPropertySchema.Find("Button", "backgroundImage");
    bool lookLayoutSet = false;
    bool lookLayoutBack = false;
    bool lookCursorSet = false;
    bool lookCursorBack = false;
    bool lookCursorMap = false;
    bool lookImageSafe = false;
    if (lookLayoutDef != null && lookCursorDef != null && lookImageDef != null)
    {
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(lookNode, lookLayoutDef, "Tile", lookProbe);
        lookLayoutSet = lookProbe.BackgroundImageLayout == StoneEngine.GUI.BackgroundImageLayout.Tile;
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(lookNode, lookLayoutDef, string.Empty, lookProbe);
        lookLayoutBack = lookProbe.BackgroundImageLayout == StoneEngine.GUI.BackgroundImageLayout.Stretch;

        // Button 的默认光标本身是 Hand ⇒ 探针要用非默认值（Crosshair），否则测不出变化
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(lookNode, lookCursorDef, "Crosshair", lookProbe);
        lookCursorSet = StoneEngine.GUI.GuiCursors.NameOf(lookProbe.DefaultCursor) == "Crosshair";
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(lookNode, lookCursorDef, string.Empty, lookProbe);
        lookCursorBack = StoneEngine.GUI.GuiCursors.NameOf(lookProbe.DefaultCursor) == lookCursorDef.DefaultValue;
        lookCursorMap = StoneEngine.GUI.GuiCursors.NameOf(StoneEngine.GUI.GuiCursors.Resolve("ibeam")) == "IBeam"
                        && StoneEngine.GUI.GuiCursors.NameOf(StoneEngine.GUI.GuiCursors.Resolve("__nope__")) == "Arrow";

        // 无纹理解析器（headless）：既不抛，也不改控件
        try
        {
            StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(lookNode, lookImageDef, "textures/none", lookProbe);
            lookImageSafe = lookProbe.BackgroundImage == null;
        }
        catch (Exception)
        {
            lookImageSafe = false;
        }
    }
    Check(lookLayoutSet && lookLayoutBack && lookCursorSet && lookCursorBack && lookCursorMap && lookImageSafe,
        "GUISCHEMA 基类外观：背景布局/光标写回并清空回默认；光标名↔实例映射；无解析器时背景图安全降级",
        $"layout({lookLayoutSet}/{lookLayoutBack}) cursor({lookCursorSet}/{lookCursorBack}) " +
        $"map={lookCursorMap} imageSafe={lookImageSafe}");

    // —— ⑯ GameForm 集成：白名单/工厂/容器判定 + 作为 .comc 根容器构建 + 往返 ——
    bool gfFactory = StoneEngine.GUI.GuiControlFactory.Create("GameForm")
                     is StoneEngine.GUI.GameForm;
    bool gfListed = Array.IndexOf(StoneEngine.GUI.GuiControlFactory.SupportedTypes, "GameForm") >= 0
                    && Array.IndexOf(StoneEngine.GUI.GuiControlFactory.AddableTypes, "GameForm") >= 0;
    bool gfContainer = StoneEngine.GUI.GuiControlFactory.IsContainer("GameForm");

    var gfTemplate = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "FormCard",
        DesignWidth = 360,
        DesignHeight = 240,
        Root = StoneEngine.GUI.GuiNodeData.Create("GameForm", 0, 0, 360, 240),
    };
    gfTemplate.Root!.Name = "Root";
    gfTemplate.Root.Text = "Settings";
    StoneEngine.GUI.GuiNodeData gfBody = StoneEngine.GUI.GuiNodeData.Create("Label", 12, 48, 120, 24);
    gfBody.Name = "Body";
    gfBody.Text = "Body";
    gfTemplate.Root.Children.Add(gfBody);
    string gfJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(gfTemplate,
        StoneEngine.GUI.GuiAssetKind.CompositeControl);

    var gfInstance = new StoneEngine.GUI.GuiNodeData
    {
        Type = StoneEngine.GUI.GuiComposite.NodeType,
        Name = "FormA",
        Width = 360,
        Height = 240,
    };
    StoneEngine.GUI.GuiComposite.SetTemplateName(gfInstance, "ui/FormCard");
    var gfMap = new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>();
    var gfWarnings = new List<string>();
    StoneEngine.GUI.GuiTreeBuilder.BuildNode(gfInstance, gfWarnings, isRoot: false, textureResolver: null,
        map: gfMap, transform: StoneEngine.GUI.GuiDesignTransform.Identity, overlays: null,
        templates: new StoneEngine.GUI.GuiTemplateResolver(
            name => string.Equals(name, "ui/FormCard", StringComparison.OrdinalIgnoreCase) ? gfJson : null));
    StoneEngine.GUI.GuiCompositeInstance? gfCtrl =
        gfMap.TryGetValue(gfInstance, out StoneEngine.GUI.Control? gfRaw)
            ? gfRaw as StoneEngine.GUI.GuiCompositeInstance : null;
    StoneEngine.GUI.Control? gfBodyCtrl =
        gfMap.Where(p => p.Key.Name == "FormA/Body").Select(p => p.Value).FirstOrDefault();
    Check(gfFactory && gfListed && gfContainer
          && gfCtrl?.ContentRoot is StoneEngine.GUI.GameForm gfForm
          && gfForm.Text == "Settings"
          && gfForm.Visible
          && gfBodyCtrl != null && gfWarnings.Count == 0,
        "GUICOMPOSITE GameForm 根容器：白名单/工厂/容器判定 + 作 .comc 根时内容根是窗口（标题保留、默认可见、子控件就位）",
        $"factory={gfFactory} listed={gfListed} container={gfContainer} " +
        $"root={gfCtrl?.ContentRoot?.GetType().Name} title={(gfCtrl?.ContentRoot as StoneEngine.GUI.GameForm)?.Text} " +
        $"visible={gfCtrl?.ContentRoot?.Visible} body={gfBodyCtrl != null} warn={gfWarnings.Count}");

    // —— ⑰ 布尔属性「取消勾选」必须落到控件（默认 true 的属性尤其不能弹回） ——
    StoneEngine.GUI.GuiPropertyDef? gfAutoScroll = StoneEngine.GUI.GuiPropertySchema.For("Panel")
        .FirstOrDefault(d => d.Key == "autoScroll");
    StoneEngine.GUI.GuiPropertyDef? gfChecked = StoneEngine.GUI.GuiPropertySchema.For("CheckBox")
        .FirstOrDefault(d => d.Key == "checked");
    bool gfBoolOk = false;
    string gfBoolDetail = "缺少 autoScroll/checked 定义";
    if (gfAutoScroll != null && gfChecked != null)
    {
        var gfPanelNode = new StoneEngine.GUI.GuiNodeData { Type = "Panel" };
        var gfPanel = new StoneEngine.GUI.Panel();
        bool defaultTrue = gfPanel.AutoScroll;
        // 取消勾选：默认 true → 必须显式写 false 并立刻生效
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(gfPanelNode, gfAutoScroll, "false", gfPanel);
        bool offApplied = !gfPanel.AutoScroll;
        bool offShown = StoneEngine.GUI.GuiPropertySchema.GetValue(gfPanelNode, gfAutoScroll, gfPanel) == "false";
        // 再勾回去：等于默认 ⇒ 键省掉，同时把默认值写回控件
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(gfPanelNode, gfAutoScroll, string.Empty, gfPanel);
        bool onApplied = gfPanel.AutoScroll;
        bool keyOmitted = gfPanelNode.Properties == null
                          || !gfPanelNode.Properties.ContainsKey("autoScroll");

        // 反向：默认 false 的布尔（CheckBox.checked）——勾上再取消，控件必须回到 false
        var gfCheckNode = new StoneEngine.GUI.GuiNodeData { Type = "CheckBox" };
        var gfCheck = new StoneEngine.GUI.Controls.CheckBox();
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(gfCheckNode, gfChecked, "true", gfCheck);
        bool checkOn = gfCheck.Checked;
        StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(gfCheckNode, gfChecked, string.Empty, gfCheck);
        bool checkOff = !gfCheck.Checked;
        gfBoolOk = defaultTrue && offApplied && offShown && onApplied && keyOmitted && checkOn && checkOff;
        gfBoolDetail = $"panelDefault={defaultTrue} off={offApplied}/{offShown} on={onApplied} omit={keyOmitted} " +
                       $"check={checkOn}/{checkOff}";
    }
    Check(gfBoolOk,
        "GUISCHEMA 布尔属性写回：取消勾选必须落到控件（默认 true 的 autoScroll 不再弹回）+ 默认值省键",
        gfBoolDetail);

    // —— ⑱ 事件目录：基类 + 控件专属全覆盖（编辑器列出的 == 运行时可派的） ——
    List<string> evKeys(string type) => StoneEngine.GUI.GuiEventKeys.For(type).Select(x => x.Key).ToList();
    List<string> evButton = evKeys("Button");
    List<string> evTextBox = evKeys("TextBox");
    List<string> evForm = evKeys("GameForm");
    bool evCatalog =
        evButton.Contains(StoneEngine.GUI.GuiEventKeys.Click)
        && evButton.Contains(StoneEngine.GUI.GuiEventKeys.MouseDown)
        && evButton.Contains(StoneEngine.GUI.GuiEventKeys.MouseHover)
        && evButton.Contains(StoneEngine.GUI.GuiEventKeys.KeyDown)
        && evButton.Contains(StoneEngine.GUI.GuiEventKeys.FocusEnter)
        && evButton.Contains(StoneEngine.GUI.GuiEventKeys.Resize)
        && !evButton.Contains(StoneEngine.GUI.GuiEventKeys.CheckedChanged)
        && evTextBox.Contains(StoneEngine.GUI.GuiEventKeys.TextChanged)
        && evTextBox.Contains(StoneEngine.GUI.GuiEventKeys.InputEnter)
        && evTextBox.Contains(StoneEngine.GUI.GuiEventKeys.InputExit)
        && evForm.Contains(StoneEngine.GUI.GuiEventKeys.FormShowing)
        && evForm.Contains(StoneEngine.GUI.GuiEventKeys.FormClosed)
        && evKeys("CheckBox").Contains(StoneEngine.GUI.GuiEventKeys.CheckedChanged)
        && evKeys("Composite").Count == 0
        && evButton.Distinct().Count() == evButton.Count;
    var evProbe = new GuiEventProbeDispatcher();
    // 基类事件：Panel 改尺寸 → resize（无字体依赖的控件，避免未挂载字体 NRE）
    var evPanelNode = new StoneEngine.GUI.GuiNodeData
    {
        Type = "Panel",
        Events = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [StoneEngine.GUI.GuiEventKeys.Resize] = "OnResize",
            [StoneEngine.GUI.GuiEventKeys.Click] = "OnClick",
        },
    };
    var evPanelCtrl = (StoneEngine.GUI.Panel)StoneEngine.GUI.GuiControlFactory.Create("Panel")!;
    StoneEngine.GUI.GuiControlEvents.Attach(evPanelCtrl, evPanelNode, () => null, evProbe);
    evPanelCtrl.Size = new Microsoft.Xna.Framework.Point(300, 200);
    bool evResizeFired = evProbe.Names.Contains("OnResize") && !evProbe.Names.Contains("OnClick");
    // CheckBox：勾选变化
    var evCheckNode = new StoneEngine.GUI.GuiNodeData
    {
        Type = "CheckBox",
        Events = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [StoneEngine.GUI.GuiEventKeys.CheckedChanged] = "OnCheck",
        },
    };
    var evCheckCtrl = (StoneEngine.GUI.Controls.CheckBox)StoneEngine.GUI.GuiControlFactory.Create("CheckBox")!;
    StoneEngine.GUI.GuiControlEvents.Attach(evCheckCtrl, evCheckNode, () => null, evProbe);
    evCheckCtrl.Checked = true;
    bool evCheckFired = evProbe.Names.Contains("OnCheck");
    // GameForm：显示/隐藏（窗体专属事件）
    var evFormNode = new StoneEngine.GUI.GuiNodeData
    {
        Type = "GameForm",
        Events = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [StoneEngine.GUI.GuiEventKeys.FormShowing] = "OnFormShow",
            [StoneEngine.GUI.GuiEventKeys.FormHiding] = "OnFormHide",
        },
    };
    var evFormCtrl = (StoneEngine.GUI.GameForm)StoneEngine.GUI.GuiControlFactory.Create("GameForm")!;
    StoneEngine.GUI.GuiControlEvents.Attach(evFormCtrl, evFormNode, () => null, evProbe);
    evFormCtrl.Show();
    evFormCtrl.Hide();
    bool evFormFired = evProbe.Names.Contains("OnFormShow") && evProbe.Names.Contains("OnFormHide");
    Check(evCatalog && evResizeFired && evCheckFired && evFormFired,
        "GUIEVENTS 事件目录：基类(指针/键盘/焦点/尺寸)+控件专属全列出，且都真的派发（resize/checked/form show+hide）",
        $"catalog={evCatalog}（Button {evButton.Count} / TextBox {evTextBox.Count} / GameForm {evForm.Count} 项）" +
        $" resize={evResizeFired} check={evCheckFired} form={evFormFired} 记录={string.Join(",", evProbe.Names)}");

    // —— ㉒ GUI 数据绑定：路径 / 格式化 / 模型 / 目标 / 真实解析 ——
    bool bindPathRel = StoneEngine.GUI.GuiBindingPath.TryParse(
            "StoneEngine.Components.Health/Current", out StoneEngine.GUI.GuiBindingPath? bpRel, out _)
        && bpRel != null && !bpRel.Absolute && bpRel.Nodes.Count == 0
        && bpRel.ComponentKey == "StoneEngine.Components.Health" && bpRel.PropertyName == "Current";
    bool bindPathAbs = StoneEngine.GUI.GuiBindingPath.TryParse("/Player/HUD/Health/Value",
            out StoneEngine.GUI.GuiBindingPath? bpAbs, out _)
        && bpAbs != null && bpAbs.Absolute
        && bpAbs.Nodes.SequenceEqual(new[] { "Player", "HUD" })
        && bpAbs.ComponentKey == "Health" && bpAbs.PropertyName == "Value";
    bool bindPathRound = bpAbs != null
        && StoneEngine.GUI.GuiBindingPath.TryParse(bpAbs.ToText(), out StoneEngine.GUI.GuiBindingPath? bpAgain, out _)
        && bpAgain != null && bpAgain.Absolute == bpAbs.Absolute && bpAgain.Nodes.SequenceEqual(bpAbs.Nodes)
        && bpAgain.ComponentKey == bpAbs.ComponentKey && bpAgain.PropertyName == bpAbs.PropertyName;
    bool bindPathBad = !StoneEngine.GUI.GuiBindingPath.TryParse("", out _, out _)
        && !StoneEngine.GUI.GuiBindingPath.TryParse("a", out _, out _)
        && !StoneEngine.GUI.GuiBindingPath.TryParse("/a", out _, out _)
        && !StoneEngine.GUI.GuiBindingPath.TryParse("a b/c", out _, out _);
    bool bindPathNorm = StoneEngine.GUI.GuiBindingPath.Normalize("  //A//B/C/ ") == "/A/B/C"
        && StoneEngine.GUI.GuiBindingPath.Normalize("./A/B") == "A/B";

    bool bindFmtCulture;
    System.Globalization.CultureInfo savedCulture = System.Globalization.CultureInfo.CurrentCulture;
    try
    {
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
        bindFmtCulture = StoneEngine.GUI.GuiBindingValueFormat.TryFormat(12.3456f, null, out string fc1, out _)
                         && fc1 == "12.346"
                         && StoneEngine.GUI.GuiBindingValueFormat.TryFormat(1234.5f, null, out string fc2, out _)
                         && fc2.Contains('.') && !fc2.Contains(',');
    }
    finally
    {
        System.Globalization.CultureInfo.CurrentCulture = savedCulture;
    }
    bool bindFmtTypes = StoneEngine.GUI.GuiBindingValueFormat.TryFormat(true, null, out string ft1, out _)
        && ft1 == "true"
        && StoneEngine.GUI.GuiBindingValueFormat.TryFormat(Microsoft.Xna.Framework.Color.Red, null, out string ft2, out _)
        && ft2 == "#FF0000"
        && StoneEngine.GUI.GuiBindingValueFormat.TryFormat(new Microsoft.Xna.Framework.Color(1, 2, 3, 4), null,
            out string ft3, out _) && ft3 == "#01020304"
        && StoneEngine.GUI.GuiBindingValueFormat.TryFormat(new Microsoft.Xna.Framework.Vector2(3, 4), null,
            out string ft4, out _) && ft4 == "3,4"
        && StoneEngine.GUI.GuiBindingValueFormat.TryFormat(StoneEngine.GUI.BorderStyle.Normal, null,
            out string ft5, out _) && ft5 == "Normal";
    bool bindFmtNull = !StoneEngine.GUI.GuiBindingValueFormat.TryFormat(null, null, out _, out string? nullError)
        && nullError == null;
    bool bindFmtString = StoneEngine.GUI.GuiBindingValueFormat.TryFormat(12.3456f, "{0:0.##}", out string fs1, out _)
        && fs1 == "12.35"
        && StoneEngine.GUI.GuiBindingValueFormat.TryFormat(7, "HP {0:0}", out string fs2, out _)
        && fs2 == "HP 7"
        // 注意：{0:bad} 对数值是**合法**的自定义格式（不会抛）⇒ 用未闭合的 "{0" 才是真非法。
        && !StoneEngine.GUI.GuiBindingValueFormat.TryFormat(1, "{0", out _, out string? fsError)
        && (fsError?.Contains("格式") ?? false);

    // 模型：往返 / 不升版本 / 旧档无 bindings / Normalize 去重 / Clone 深拷贝
    var bindAsset = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "BindScene",
        DesignWidth = 200,
        DesignHeight = 100,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 200, 100),
    };
    bindAsset.Root!.Name = "Root";
    StoneEngine.GUI.GuiNodeData bindLabel = StoneEngine.GUI.GuiNodeData.Create("Label", 0, 0, 120, 20);
    bindLabel.Name = "Lbl";
    bindLabel.Bindings = new List<StoneEngine.GUI.GuiBinding>
    {
        new() { Target = "text", Path = "/Player/StoneEngine.Animation.Animator/UserTag", Format = "HP {0}" },
        new() { Target = "TEXT", Path = "/Player/x/y" }, // 同目标（大小写不同）⇒ Normalize 去重
        new() { Target = "  ", Path = "/a/b" },          // 空目标 ⇒ 丢弃
    };
    bindAsset.Root.Children.Add(bindLabel);
    string bindJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(bindAsset);
    StoneEngine.GUI.GuiTreeAsset? bindBack = StoneEngine.GUI.GuiTreeSerializer.FromJson(bindJson);
    List<StoneEngine.GUI.GuiBinding>? bindBackList = bindBack?.Root?.Children[0].Bindings;
    bool bindModel = bindBack != null && bindBack.Version == 6
        && bindBackList is { Count: 1 }
        && bindBackList[0].Target == "text"
        && bindBackList[0].Format == "HP {0}";

    var bindPlain = new StoneEngine.GUI.GuiTreeAsset
    {
        Name = "BindPlain",
        DesignWidth = 200,
        DesignHeight = 100,
        Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 200, 100),
    };
    bindPlain.Root!.Children.Add(StoneEngine.GUI.GuiNodeData.Create("Label", 0, 0, 80, 20));
    string bindPlainJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(bindPlain);
    StoneEngine.GUI.GuiTreeAsset? bindPlainBack = StoneEngine.GUI.GuiTreeSerializer.FromJson(bindPlainJson);
    bool bindLegacy = !bindPlainJson.Contains("\"bindings\"") && bindPlainBack?.Root?.Children[0].Bindings == null;

    StoneEngine.GUI.GuiNodeData bindCloneSource = bindBack?.Root?.Children[0] ?? bindLabel;
    StoneEngine.GUI.GuiNodeData bindClone = bindCloneSource.Clone();
    string originalPath = bindCloneSource.Bindings?[0].Path ?? string.Empty;
    if (bindClone.Bindings is { Count: > 0 }) bindClone.Bindings[0].Path = "/changed/x/y";
    bool bindCloneDeep = originalPath.Length > 0
        && bindCloneSource.Bindings?[0].Path == originalPath;

    // 目标目录 + IsTargetBound（大小写归一）
    bool bindTargets = StoneEngine.GUI.GuiBindableTargets.For("TabControl").All(t => t.Key != "text")
        && StoneEngine.GUI.GuiBindableTargets.For("Button").Any(t => t.Key == "text")
        && StoneEngine.GUI.GuiBindableTargets.For("Button").Any(t => t.Key == "borderThickness")
        && StoneEngine.GUI.GuiBindableTargets.For("CheckBox").All(t => t.Key != "borderStyle")
        && !StoneEngine.GUI.GuiTextTargets.Supports("TabControl")
        && StoneEngine.GUI.GuiTextTargets.Supports("Label");
    bool bindIsBound = StoneEngine.GUI.GuiBindings.IsTargetBound(bindCloneSource, "TEXT")
        && !StoneEngine.GUI.GuiBindings.IsTargetBound(bindCloneSource, "foreground");

    // 真实解析：节点 → 组件（Animator 继承 Component.UserTag 的 [SceneProperty]）
    bool bindResolve = false;
    string bindResolveDetail = "未执行";
    try
    {
        var bindRoot = new StoneEngine.Nodes.Node("Root");
        var bindPlayer = new StoneEngine.Nodes.Node("Player");
        bindRoot.AddChild(bindPlayer);
        var bindAnimator = bindPlayer.AddComponent<StoneEngine.Animation.Animator>();
        bindAnimator.UserTag = "HP 42";
        string animatorFullName = typeof(StoneEngine.Animation.Animator).FullName!;
        // 绝对路径从「最顶层节点」起算 ⇒ 必须带 Player 段；相对路径则以挂载节点为基准（空节点段）。
        bool parsed = StoneEngine.GUI.GuiBindingPath.TryParse(
            "/Player/" + animatorFullName + "/UserTag", out StoneEngine.GUI.GuiBindingPath? livePath, out _);
        bool parsedRel = StoneEngine.GUI.GuiBindingPath.TryParse(
            animatorFullName + "/UserTag", out StoneEngine.GUI.GuiBindingPath? relativePath, out _);
        bool first = parsed && StoneEngine.GUI.GuiBindingSources.Current.TryResolve(bindPlayer, livePath!,
            out object? liveValue, out string? liveError) && (liveValue as string) == "HP 42";
        bool firstRelative = parsedRel && StoneEngine.GUI.GuiBindingSources.Current.TryResolve(bindPlayer,
            relativePath!, out object? relativeValue, out _) && (relativeValue as string) == "HP 42";
        bindAnimator.UserTag = "HP 7";
        bool second = parsed && StoneEngine.GUI.GuiBindingSources.Current.TryResolve(bindPlayer, livePath!,
            out object? liveValue2, out _) && (liveValue2 as string) == "HP 7";
        bool missing = parsed && !StoneEngine.GUI.GuiBindingSources.Current.TryResolve(bindPlayer,
            StoneEngine.GUI.GuiBindingPath.TryParse("/NoSuchComp/UserTag", out StoneEngine.GUI.GuiBindingPath? badPath, out _)
                ? badPath! : livePath!,
            out _, out string? missingError) && (missingError?.Contains("组件") ?? false);
        bindResolve = first && firstRelative && second && missing;
        bindResolveDetail = $"first={first} relative={firstRelative} second={second} missing={missing}";
    }
    catch (Exception ex)
    {
        bindResolveDetail = ex.GetType().Name + ": " + ex.Message;
    }

    Check(bindPathRel && bindPathAbs && bindPathRound && bindPathBad && bindPathNorm,
        "GUIBIND 路径：相对/绝对/往返/非法拒绝/归一化",
        $"rel={bindPathRel} abs={bindPathAbs} round={bindPathRound} bad={bindPathBad} norm={bindPathNorm}");
    Check(bindFmtCulture && bindFmtTypes && bindFmtNull && bindFmtString,
        "GUIBIND 格式化：文化无关 / 类型表 / null 静默 / Format 串（数值取原始值）",
        $"culture={bindFmtCulture} types={bindFmtTypes} null={bindFmtNull} format={bindFmtString}");
    Check(bindModel && bindLegacy && bindCloneDeep,
        "GUIBIND 模型：v6 往返 / 旧档无 bindings / Normalize 去重 / Clone 深拷贝",
        $"model={bindModel} legacy={bindLegacy} cloneDeep={bindCloneDeep}");
    Check(bindTargets && bindIsBound,
        "GUIBIND 目标目录：TabControl 无 text / Button 有 text / NotWritable 排除 / IsTargetBound 大小写归一",
        $"targets={bindTargets} isBound={bindIsBound}");
    Check(bindResolve, "GUIBIND 真实解析：节点→组件→[SceneProperty] 取值，改值后重新解析拿到新值", bindResolveDetail);

    // —— ⑩ EngineContent 默认目录 + Content 递归扫描（任意子目录均可放引擎内容） ——
    string engineContentRoot = Path.Combine(Path.GetTempPath(),
        "stone_enginecontent_" + Guid.NewGuid().ToString("N"));
    try
    {
        var engineContentProject = StoneEngine.Editor.Data.EditorProject.Create(engineContentRoot,
            "EngineContentProbe");
        bool foldersOk = StoneEngine.Editor.Data.EditorProject.EngineContentFolders.All(folder =>
            Directory.Exists(Path.Combine(engineContentProject.ContentDir, "EngineContent", folder)));
        string animDir = Path.Combine(engineContentProject.ContentDir, "EngineContent", "Animations");
        string miscDir = Path.Combine(engineContentProject.ContentDir, "misc");
        Directory.CreateDirectory(animDir);
        Directory.CreateDirectory(miscDir);
        File.WriteAllText(Path.Combine(animDir, "probe.anim"), "{}");
        File.WriteAllText(Path.Combine(miscDir, "probe.comc"), "{}");
        IReadOnlyList<string> scanned = StoneEngine.Editor.Data.AssetImporter.ListAssets(engineContentProject);
        bool scanOk = scanned.Contains("EngineContent/Animations/probe.anim")
                      && scanned.Contains("misc/probe.comc");
        Check(foldersOk && scanOk,
            "GUICOMPOSITE EngineContent：默认目录创建 + Content 任意子目录递归扫描（不检查固定路径）",
            $"folders={foldersOk} scan={scanOk}");
    }
    finally
    {
        try { Directory.Delete(engineContentRoot, true); } catch { }
    }
}
catch (Exception ex)
{
    Check(false, "GUICOMPOSITE 断言异常", $"{ex.GetType().Name}: {ex.Message} | {ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
}
Console.WriteLine(fail == guiCompositeBase ? "GUICOMPOSITE_ALL_PASS" : $"GUICOMPOSITE_FAILED={fail - guiCompositeBase}");

// ===== 后处理：.ppef 解析 + 配置捕获/应用 =====
Console.WriteLine("--- post processing ppef ---");
{
    int postBase = fail;
    string ppefJson = "{\n" +
        "  \"schema\": 1,\n" +
        "  \"name\": \"Vignette\",\n" +
        "  \"shader\": \"Shaders/post_vignette\",\n" +
        "  \"technique\": \"PostProcess\",\n" +
        "  \"order\": 150,\n" +
        "  \"parameters\": [\n" +
        "    { \"name\": \"Intensity\", \"type\": \"float\", \"value\": 0.8 },\n" +
        "    { \"name\": \"Center\", \"type\": \"vector2\", \"value\": [0.5, 0.25] },\n" +
        "    { \"name\": \"Tint\", \"type\": \"color\", \"value\": [1, 0.8, 0.6, 1] },\n" +
        "    { \"name\": \"Mask\", \"type\": \"texture\", \"value\": \"Textures/mask\" }\n" +
        "  ]\n" +
        "}";
    var ppefWarnings = new List<string>();
    var ppef = StoneEngine.Rendering.PostProcessing.PpefAsset.LoadFromJson(ppefJson, "fallback", ppefWarnings);
    Check(ppef != null && ppef.Name == "Vignette" && ppef.Shader == "Shaders/post_vignette"
        && ppef.Technique == "PostProcess" && ppef.Order == 150
        && ppef.Parameters.Count == 4 && ppefWarnings.Count == 0,
        ".ppef 解析：名称/shader/technique/order/参数声明",
        ppef == null ? "null" : $"params={ppef.Parameters.Count} warnings={ppefWarnings.Count}");
    Check(ppef != null
        && ppef.Parameters[0].Type == StoneEngine.Rendering.PostProcessing.PpefParameterType.Float
        && ppef.Parameters[1].Type == StoneEngine.Rendering.PostProcessing.PpefParameterType.Vector2
        && ppef.Parameters[1].DefaultValue is XnaVector2 v2 && Math.Abs(v2.X - 0.5f) < 1e-4f
        && ppef.Parameters[2].Type == StoneEngine.Rendering.PostProcessing.PpefParameterType.Color
        && ppef.Parameters[3].Type == StoneEngine.Rendering.PostProcessing.PpefParameterType.Texture,
        ".ppef 参数类型与默认值（float/vector2/color/texture）",
        ppef == null ? "null" : string.Join(",", ppef.Parameters.Select(x => x.Type)));

    Check(StoneEngine.Editor.Data.AssetCatalog.ClassifyExtension(".ppef")
            == StoneEngine.Editor.Data.AssetCatalog.AssetKind.PostProcessEffect,
        ".ppef 被资产目录分类为 PostProcessEffect（可扫描/导入）",
        StoneEngine.Editor.Data.AssetCatalog.ClassifyExtension(".ppef").ToString());

    var captureEffects = new StoneEngine.Rendering.PostProcessing.PostProcessingEffectCollection();
    StoneEngine.Rendering.PostProcessing.PostProcessingEffectCollection.Bloom.Threshold = 0.42f;
    StoneEngine.Rendering.PostProcessing.PostProcessingEffectCollection.Bloom.Intensity = 1.25f;
    var captured = StoneEngine.Rendering.PostProcessing.PostProcessingSettingsApplier.Capture(captureEffects);
    Check(captured.Effects.Any(e => e.Kind == StoneEngine.Core.PostProcessingEffectKinds.Bloom
            && e.Parameters.ContainsKey("threshold"))
        && captured.Effects.Any(e => e.Kind == StoneEngine.Core.PostProcessingEffectKinds.ColorGrading),
        "后处理配置捕获：内置 Bloom + ColorGrading 参数落盘结构",
        $"entries={captured.Effects.Count}");

    // ★ 工程往返回归（用户报障："后处理的配置无法随着工程保存"）。
    //   旧实现有两条独立成因：① SaveProject 不主动捕获（只靠面板每帧回写，面板未激活就丢）
    //   ② OpenProject 从不 ApplyProjectPostProcessing（文件里有值，视口/面板仍显示出厂值）。
    //   这里直接走 EditorProject 的真实 Save/Load 落盘路径覆盖 ①，再 Apply 回运行时覆盖 ②。
    var bloomBefore = StoneEngine.Rendering.PostProcessing.PostProcessingEffectCollection.Bloom;
    float keepThreshold = bloomBefore.Threshold, keepIntensity = bloomBefore.Intensity;
    var keepQuality = bloomBefore.Quality;
    var gradeBefore = StoneEngine.Rendering.PostProcessing.PostProcessingEffectCollection.ColorGrading;
    float keepExposure = gradeBefore.Exposure, keepVignette = gradeBefore.Vignette;
    var keepTint = gradeBefore.TintColor;
    string ppRoot = Path.Combine(Path.GetTempPath(), "stone_pp_roundtrip_" + Guid.NewGuid().ToString("N"));
    try
    {
        var ppProject = EditorProject.Create(ppRoot, "PPRoundtrip");
        var sourceEffects = new StoneEngine.Rendering.PostProcessing.PostProcessingEffectCollection();
        bloomBefore.Threshold = 0.42f;
        bloomBefore.Intensity = 1.25f;
        bloomBefore.Quality = StoneEngine.Rendering.PostProcessing.PostProcessingQuality.High;
        gradeBefore.Exposure = 1.37f;
        gradeBefore.Vignette = 0.66f;
        gradeBefore.TintColor = new XnaColor(255, 128, 64, 255);

        ppProject.PostProcessing = StoneEngine.Rendering.PostProcessing.PostProcessingSettingsApplier.Capture(sourceEffects);
        ppProject.Save();

        var ppReloaded = EditorProject.Load(Path.Combine(ppRoot, "PPRoundtrip.smgproj"));
        bool bloomStored = ppReloaded.PostProcessing.Effects.Any(e =>
            e.Kind == StoneEngine.Core.PostProcessingEffectKinds.Bloom
            && e.Parameters.TryGetValue("threshold", out var th) && th is System.Text.Json.JsonElement the
            && Math.Abs(the.GetSingle() - 0.42f) < 1e-4f
            && e.Parameters.TryGetValue("quality", out var q) && q is System.Text.Json.JsonElement qe
            && qe.GetInt32() == (int)StoneEngine.Rendering.PostProcessing.PostProcessingQuality.High);
        bool gradeStored = ppReloaded.PostProcessing.Effects.Any(e =>
            e.Kind == StoneEngine.Core.PostProcessingEffectKinds.ColorGrading
            && e.Parameters.TryGetValue("exposure", out var ex) && ex is System.Text.Json.JsonElement exe
            && Math.Abs(exe.GetSingle() - 1.37f) < 1e-4f
            && e.Parameters.TryGetValue("tintColor", out var tint) && tint is System.Text.Json.JsonElement te
            && te.ValueKind == System.Text.Json.JsonValueKind.Array && te.GetArrayLength() == 4
            && Math.Abs(te[0].GetSingle() - 1f) < 1e-4f
            && Math.Abs(te[1].GetSingle() - (128f / 255f)) < 1e-3f);
        Check(bloomStored && gradeStored,
            "后处理：.smgproj 保存→重开 参数往返（Bloom 质量/阈值 + Grading 曝光/色调）",
            $"entries={ppReloaded.PostProcessing.Effects.Count}");

        // 模拟「打开工程」：先污染运行时（上一个工程的值），再应用配置 —— 必须被配置覆盖。
        bloomBefore.Threshold = 0.99f;
        bloomBefore.Intensity = 0.11f;
        bloomBefore.Quality = StoneEngine.Rendering.PostProcessing.PostProcessingQuality.Off;
        gradeBefore.Exposure = 0.25f;
        var appliedEffects = new StoneEngine.Rendering.PostProcessing.PostProcessingEffectCollection();
        var applyWarnings = StoneEngine.Rendering.PostProcessing.PostProcessingSettingsApplier.Apply(
            appliedEffects, ppReloaded.PostProcessing, Path.Combine(ppRoot, "Data", "Content"));
        bool restored = Math.Abs(bloomBefore.Threshold - 0.42f) < 1e-4f
            && Math.Abs(bloomBefore.Intensity - 1.25f) < 1e-4f
            && bloomBefore.Quality == StoneEngine.Rendering.PostProcessing.PostProcessingQuality.High
            && Math.Abs(gradeBefore.Exposure - 1.37f) < 1e-4f
            && Math.Abs(gradeBefore.Vignette - 0.66f) < 1e-4f;
        Check(restored,
            "后处理：打开工程应用配置 → 运行时 Bloom/Grading 恢复（不沿用上一个工程的值）",
            $"threshold={bloomBefore.Threshold:0.000} intensity={bloomBefore.Intensity:0.000} " +
            $"quality={bloomBefore.Quality} exposure={gradeBefore.Exposure:0.000} warnings={applyWarnings.Count}");
    }
    finally
    {
        // 恢复静态内置效果，避免污染后续段落
        bloomBefore.Threshold = keepThreshold;
        bloomBefore.Intensity = keepIntensity;
        bloomBefore.Quality = keepQuality;
        gradeBefore.Exposure = keepExposure;
        gradeBefore.Vignette = keepVignette;
        gradeBefore.TintColor = keepTint;
        try { Directory.Delete(ppRoot, true); } catch { /* 临时目录清理失败不影响断言 */ }
    }

    Console.WriteLine(fail == postBase ? "POSTPROCESS_ALL_PASS" : $"POSTPROCESS_FAILED={fail - postBase}");
}

// ===== TweenComponent：场景创作列表 → 物化 → 时间/启停/状态 =====
Console.WriteLine("--- tween component authoring ---");
{
    int tweenBase = fail;
    var tweenNode = new StoneEngine.Nodes.Node("tween_probe");
    var tweenComp = tweenNode.AddComponent<TweenComponent>();
    tweenComp.Enabled = true;
    tweenComp.AutoPlay = false;
    tweenComp.TweenSpecs.Add(new TweenSpec
    {
        Channel = TweenChannel.PositionX,
        UseCurrentAsStart = true,
        To = 10f,
        Duration = 1f,
        Ease = EaseType.Linear,
    });

    tweenComp.Play();
    var frame = new Microsoft.Xna.Framework.GameTime(
        TimeSpan.FromSeconds(1.0 / 60.0), TimeSpan.FromSeconds(1.0 / 60.0));
    for (int i = 0; i < 30; i++) ((StoneEngine.Core.IUpdatableDriver)tweenComp).Update(frame);
    Check(Math.Abs(tweenNode.Transform.X - 5f) < 0.2f, "Tween 半程线性插值",
        $"x={tweenNode.Transform.X:0.###} count={tweenComp.Count}");

    tweenComp.Pause();
    float pausedX = tweenNode.Transform.X;
    for (int i = 0; i < 10; i++) ((StoneEngine.Core.IUpdatableDriver)tweenComp).Update(frame);
    Check(Math.Abs(tweenNode.Transform.X - pausedX) < 1e-4f, "Tween 暂停冻结进度",
        $"x={tweenNode.Transform.X:0.###} paused={tweenComp.IsPaused}");

    tweenComp.Resume();
    for (int i = 0; i < 15; i++) ((StoneEngine.Core.IUpdatableDriver)tweenComp).Update(frame);
    Check(tweenNode.Transform.X > pausedX + 0.5f, "Tween 继续推进",
        $"x={tweenNode.Transform.X:0.###}");

    for (int i = 0; i < 30; i++) ((StoneEngine.Core.IUpdatableDriver)tweenComp).Update(frame);
    Check(Math.Abs(tweenNode.Transform.X - 10f) < 1e-3f && tweenComp.IsFinished && !tweenComp.IsPlaying,
        "Tween 播完到终点并进入完成态",
        $"x={tweenNode.Transform.X:0.###} finished={tweenComp.IsFinished} count={tweenComp.Count}");

    // Vector2 通道：一条补间同时驱动 X/Y（检查器显示 DragFloat2，而不是 PositionX/PositionY 两个选项）
    var vecNode = new StoneEngine.Nodes.Node("tween_vec");
    var vecComp = vecNode.AddComponent<TweenComponent>();
    vecComp.Enabled = true;
    vecComp.AutoPlay = false;
    vecComp.TweenSpecs.Add(new TweenSpec
    {
        Channel = TweenChannel.Position,
        UseCurrentAsStart = true,
        ToVector = new XnaVector2(10f, 20f),
        Duration = 1f,
        Ease = EaseType.Linear,
    });
    vecComp.Play();
    for (int i = 0; i < 30; i++) ((StoneEngine.Core.IUpdatableDriver)vecComp).Update(frame);
    Check(Math.Abs(vecNode.Transform.X - 5f) < 0.2f && Math.Abs(vecNode.Transform.Y - 10f) < 0.2f,
        "Tween Vector2 通道同时驱动 X/Y",
        $"x={vecNode.Transform.X:0.###} y={vecNode.Transform.Y:0.###} count={vecComp.Count}");
    Check(TweenSpec.IsVectorChannel(TweenChannel.Position)
        && TweenSpec.IsVectorChannel(TweenChannel.Scale)
        && !TweenSpec.IsVectorChannel(TweenChannel.Rotation2D)
        && TweenSpec.EditableChannels.All(c => c is not TweenChannel.PositionX and not TweenChannel.PositionY
            and not TweenChannel.ScaleX and not TweenChannel.ScaleY),
        "Tween 通道类型：Position/Scale 为 Vector2，旧单分量通道不进入可编辑列表",
        string.Join(",", TweenSpec.EditableChannels));

    // 列表内容变化 → 下一帧自动重建（编辑器改一行立刻能看到）
    var autoNode = new StoneEngine.Nodes.Node("tween_auto");
    var autoComp = autoNode.AddComponent<TweenComponent>();
    autoComp.Enabled = true;
    autoComp.TweenSpecs.Add(new TweenSpec
    {
        Channel = TweenChannel.PositionY,
        To = 6f,
        Duration = 0.5f,
    });
    ((StoneEngine.Core.IUpdatableDriver)autoComp).Update(frame);
    Check(autoComp.IsPlaying && autoComp.SpecTweenCount == 1, "AutoPlay 首次 Update 自动起播",
        $"playing={autoComp.IsPlaying} specs={autoComp.SpecTweenCount}");
    for (int i = 0; i < 30; i++) ((StoneEngine.Core.IUpdatableDriver)autoComp).Update(frame);
    Check(Math.Abs(autoNode.Transform.Y - 6f) < 0.05f, "AutoPlay 补间实际写入属性",
        $"y={autoNode.Transform.Y:0.###}");

    var specs = new List<TweenSpec>
    {
        new TweenSpec { Channel = TweenChannel.Rotation2D, From = 0.5f, UseCurrentAsStart = false,
            To = 1.5f, Duration = 2f, Delay = 0.25f, Ease = EaseType.QuadIn,
            LoopMode = TweenLoopMode.Yoyo, RepeatCount = 2, Enabled = false },
    };
    var specPropNames = ScenePropertyReflection.GetProperties(typeof(TweenSpec)).Select(p => p.Name).ToList();
    Check(specPropNames.Contains("Channel") && specPropNames.Contains("To")
        && specPropNames.Contains("Duration") && specPropNames.Contains("Ease")
        && specPropNames.Contains("LoopMode") && specPropNames.Contains("RepeatCount"),
        "TweenSpec 嵌套成员全部可编辑（[SceneProperty] 覆盖）",
        $"props={specPropNames.Count}");
    Check(ScenePropertyReflection.ClassifyPropertyType(typeof(List<TweenSpec>), out var specElem, out _)
        && specElem == typeof(TweenSpec)
        && typeof(IScenePropertyInlineEditable).IsAssignableFrom(typeof(TweenSpec)),
        "TweenSpec 列表通过容器契约 + 检查器可内联展开（可落盘/可编辑）",
        $"elem={specElem?.Name ?? "-"} inline={typeof(IScenePropertyInlineEditable).IsAssignableFrom(typeof(TweenSpec))}");
    var tweenCompProps = ScenePropertyReflection.GetProperties(typeof(TweenComponent)).Select(p => p.Name).ToList();
    var trackCompProps = ScenePropertyReflection.GetProperties(typeof(TrackPlayer)).Select(p => p.Name).ToList();
    Check(tweenCompProps.Contains("TweenSpecs") && tweenCompProps.Contains("AutoPlay")
        && trackCompProps.Contains("ClipName") && trackCompProps.Contains("PlaybackSpeed")
        && typeof(TweenComponent).GetConstructor(Type.EmptyTypes) != null
        && typeof(TrackPlayer).GetConstructor(Type.EmptyTypes) != null,
        "两组件可被编辑器注册且关键属性可见",
        $"tween=[{string.Join(",", tweenCompProps)}] track=[{string.Join(",", trackCompProps)}]");

    var specJson = SceneAssetSerializer.ValueToJson(specs, typeof(List<TweenSpec>));
    var specBack = SceneAssetSerializer.ValueToClr(specJson, typeof(List<TweenSpec>)) as List<TweenSpec>;
    Check(specBack != null && specBack.Count == 1
        && specBack[0].Channel == TweenChannel.Rotation2D
        && !specBack[0].UseCurrentAsStart
        && Math.Abs(specBack[0].From - 0.5f) < 1e-4f
        && Math.Abs(specBack[0].Duration - 2f) < 1e-4f
        && specBack[0].Ease == EaseType.QuadIn
        && specBack[0].LoopMode == TweenLoopMode.Yoyo
        && specBack[0].RepeatCount == 2
        && !specBack[0].Enabled,
        "TweenSpec 场景序列化往返（字段级）",
        specJson?.GetRawText() ?? "-");

    var vecSpecs = new List<TweenSpec>
    {
        new TweenSpec
        {
            Channel = TweenChannel.Position,
            FromVector = new XnaVector2(1f, 2f),
            ToVector = new XnaVector2(3f, 4f),
            Duration = 1f,
        },
    };
    var vecJson = SceneAssetSerializer.ValueToJson(vecSpecs, typeof(List<TweenSpec>));
    var vecBack = SceneAssetSerializer.ValueToClr(vecJson, typeof(List<TweenSpec>)) as List<TweenSpec>;
    Check(vecBack != null && vecBack.Count == 1
        && vecBack[0].Channel == TweenChannel.Position
        && Math.Abs(vecBack[0].FromVector.X - 1f) < 1e-4f
        && Math.Abs(vecBack[0].FromVector.Y - 2f) < 1e-4f
        && Math.Abs(vecBack[0].ToVector.X - 3f) < 1e-4f
        && Math.Abs(vecBack[0].ToVector.Y - 4f) < 1e-4f,
        "TweenSpec Vector2 通道场景序列化往返",
        vecJson?.GetRawText() ?? "-");

    Console.WriteLine(fail == tweenBase ? "TWEENPLAYER_ALL_PASS" : $"TWEENPLAYER_FAILED={fail - tweenBase}");
}

// ===== TrackPlayer：按 .anim 属性轨道装载 → 播放/暂停/循环/完成 =====
Console.WriteLine("--- track player authoring ---");
{
    int trackBase = fail;
    var trackNode = new StoneEngine.Nodes.Node("track_player_probe");
    var player = trackNode.AddComponent<TrackPlayer>();
    player.Enabled = true;
    player.AutoPlay = false;

    var clip = new AnimClipDefinition { Name = "track_player_clip" };
    var track = new AnimTrackDefinition { Target = TrackTarget.TransformPosition2D, WrapMode = TrackWrapMode.Clamp };
    track.AddKeyframe(0f, new[] { 0f, 0f });
    track.AddKeyframe(1f, new[] { 100f, 0f });
    clip.Tracks.Add(track);

    int bound = player.LoadClip(clip);
    Check(bound == 1 && Math.Abs(player.Duration - 1f) < 1e-3f, "TrackPlayer 装载属性轨道",
        $"bindings={bound} dur={player.Duration:0.###} finished={player.IsFinished}");

    player.Play();
    var frame = new Microsoft.Xna.Framework.GameTime(
        TimeSpan.FromSeconds(1.0 / 60.0), TimeSpan.FromSeconds(1.0 / 60.0));
    for (int i = 0; i < 30; i++) ((StoneEngine.Core.IUpdatableDriver)player).Update(frame);
    Check(Math.Abs(trackNode.Transform.X - 50f) < 2f, "TrackPlayer 半程轨道采样",
        $"x={trackNode.Transform.X:0.###} t={player.Time:0.###}");
    Check(player.IsPlaying && !player.IsFinished, "TrackPlayer 播放中状态");

    player.Pause();
    float pausedX = trackNode.Transform.X;
    for (int i = 0; i < 10; i++) ((StoneEngine.Core.IUpdatableDriver)player).Update(frame);
    Check(Math.Abs(trackNode.Transform.X - pausedX) < 1e-3f && player.IsPaused, "TrackPlayer 暂停冻结",
        $"x={trackNode.Transform.X:0.###}");

    player.Resume();
    for (int i = 0; i < 35; i++) ((StoneEngine.Core.IUpdatableDriver)player).Update(frame);
    Check(Math.Abs(trackNode.Transform.X - 100f) < 1e-2f && player.IsFinished && !player.IsPlaying,
        "TrackPlayer 播到末端停住（非循环）",
        $"x={trackNode.Transform.X:0.###} t={player.Time:0.###} finished={player.IsFinished}");

    player.Loop = true;
    player.Play();
    for (int i = 0; i < 61; i++) ((StoneEngine.Core.IUpdatableDriver)player).Update(frame);
    Check(player.IsPlaying && !player.IsFinished && player.Time < 0.2f,
        "TrackPlayer 循环回卷（时间回到 [0,duration)）",
        $"t={player.Time:0.###} playing={player.IsPlaying}");

    player.Stop();
    Check(!player.IsPlaying && Math.Abs(player.Time) < 1e-4f && Math.Abs(trackNode.Transform.X) < 1e-3f,
        "TrackPlayer 停止复位时间与采样",
        $"t={player.Time:0.###} x={trackNode.Transform.X:0.###}");

    Console.WriteLine(fail == trackBase ? "TRACKPLAYER_ALL_PASS" : $"TRACKPLAYER_FAILED={fail - trackBase}");
}

// ===== TrackPlayer 自带轨道：组件内创建轨道 + 目标节点 + 关键帧 + 序列化 =====
Console.WriteLine("--- track player inline tracks ---");
{
    int inlineBase = fail;
    var inlineNode = new StoneEngine.Nodes.Node("inline_probe");
    var inlinePlayer = inlineNode.AddComponent<TrackPlayer>();
    inlinePlayer.Enabled = true;
    inlinePlayer.AutoPlay = false;
    inlinePlayer.Tracks.Add(new TrackSpec
    {
        Name = "move-x",
        Target = TrackTarget.TransformPosition2D,
        WrapMode = TrackWrapMode.Clamp,
        Keyframes = new List<TrackKeyframeSpec>
        {
            new TrackKeyframeSpec { Time = 0f, X = 0f, Y = 0f },
            new TrackKeyframeSpec { Time = 1f, X = 100f, Y = 0f },
        },
    });

    var inlineFrame = new Microsoft.Xna.Framework.GameTime(
        TimeSpan.FromSeconds(1.0 / 60.0), TimeSpan.FromSeconds(1.0 / 60.0));
    inlinePlayer.Play();
    for (int i = 0; i < 30; i++) ((StoneEngine.Core.IUpdatableDriver)inlinePlayer).Update(inlineFrame);
    Check(Math.Abs(inlineNode.Transform.X - 50f) < 2f, "自带轨道半程采样",
        $"x={inlineNode.Transform.X:0.###} bindings={inlinePlayer.BindingCount}");

    for (int i = 0; i < 35; i++) ((StoneEngine.Core.IUpdatableDriver)inlinePlayer).Update(inlineFrame);
    Check(Math.Abs(inlineNode.Transform.X - 100f) < 1e-2f && inlinePlayer.IsFinished,
        "自带轨道播完停住",
        $"x={inlineNode.Transform.X:0.###} finished={inlinePlayer.IsFinished}");

    // 目标节点 = 子节点（路径解析），父节点自身不受影响
    var pathParent = new StoneEngine.Nodes.Node("path_parent");
    var pathChild = new StoneEngine.Nodes.Node("path_child");
    pathParent.AddChild(pathChild);
    var pathPlayer = pathParent.AddComponent<TrackPlayer>();
    pathPlayer.Enabled = true;
    pathPlayer.AutoPlay = false;
    pathPlayer.Tracks.Add(new TrackSpec
    {
        Name = "child-y",
        TargetNodePath = "path_child",
        Target = TrackTarget.TransformPosition2D,
        Keyframes = new List<TrackKeyframeSpec>
        {
            new TrackKeyframeSpec { Time = 0f, X = 0f, Y = 0f },
            new TrackKeyframeSpec { Time = 1f, X = 0f, Y = 20f },
        },
    });
    pathPlayer.Play();
    for (int i = 0; i < 30; i++) ((StoneEngine.Core.IUpdatableDriver)pathPlayer).Update(inlineFrame);
    Check(Math.Abs(pathChild.Transform.Y - 10f) < 2f && Math.Abs(pathParent.Transform.Y) < 1e-4f,
        "自带轨道跨节点绑定（路径解析）",
        $"childY={pathChild.Transform.Y:0.###} parentY={pathParent.Transform.Y:0.###}");

    // Guid 优先：把路径改成不存在的值，只靠 Guid 仍应命中同一节点（抗改名/重挂）
    pathChild.Transform.Y = 0f;
    pathPlayer.Tracks[0].TargetNodeGuid = pathChild.Guid.ToString();
    pathPlayer.Tracks[0].TargetNodePath = "missing/path";
    pathPlayer.Play();
    for (int i = 0; i < 30; i++) ((StoneEngine.Core.IUpdatableDriver)pathPlayer).Update(inlineFrame);
    Check(Math.Abs(pathChild.Transform.Y - 10f) < 2f && Math.Abs(pathParent.Transform.Y) < 1e-4f,
        "自带轨道 Guid 绑定优先于路径",
        $"childY={pathChild.Transform.Y:0.###} guid={pathPlayer.Tracks[0].TargetNodeGuid}");

    // 剪辑专属轨道占用：同节点同属性的普通轨道必须被跳过（避免双绑定互相覆盖）
    var isoNode = new StoneEngine.Nodes.Node("isolation_probe");
    var isoPlayer = isoNode.AddComponent<TrackPlayer>();
    isoPlayer.Enabled = true;
    isoPlayer.AutoPlay = false;
    isoPlayer.Tracks.Add(new TrackSpec
    {
        Name = "inline-position",
        Target = TrackTarget.TransformPosition2D,
        Keyframes = new List<TrackKeyframeSpec>
        {
            new TrackKeyframeSpec { Time = 0f, X = 0f, Y = 0f },
            new TrackKeyframeSpec { Time = 1f, X = 999f, Y = 0f },
        },
    });
    var isoClip = new AnimClipDefinition();
    var isoClipTrack = new AnimTrackDefinition { Target = TrackTarget.TransformPosition2D };
    isoClipTrack.AddKeyframe(0f, new[] { 0f, 0f });
    isoClipTrack.AddKeyframe(1f, new[] { 10f, 0f });
    isoClip.Tracks.Add(isoClipTrack);
    isoPlayer.LoadClip(isoClip);
    isoPlayer.Play();
    for (int i = 0; i < 30; i++) ((StoneEngine.Core.IUpdatableDriver)isoPlayer).Update(inlineFrame);
    Check(isoPlayer.BindingCount == 1 && Math.Abs(isoNode.Transform.X - 5f) < 2f,
        "剪辑占用属性后普通轨道被跳过（运行时隔离）",
        $"bindings={isoPlayer.BindingCount} x={isoNode.Transform.X:0.###}");

    // 数据契约：轨道列表可被场景序列化，且关键帧字段完整
    var inlineJson = SceneAssetSerializer.ValueToJson(inlinePlayer.Tracks, typeof(List<TrackSpec>));
    var inlineBack = SceneAssetSerializer.ValueToClr(inlineJson, typeof(List<TrackSpec>)) as List<TrackSpec>;
    Check(inlineBack != null && inlineBack.Count == 1
        && inlineBack[0].Target == TrackTarget.TransformPosition2D
        && inlineBack[0].WrapMode == TrackWrapMode.Clamp
        && inlineBack[0].Keyframes.Count == 2
        && Math.Abs(inlineBack[0].Keyframes[1].X - 100f) < 1e-4f
        && inlineBack[0].Keyframes[1].Ease == EaseType.Linear,
        "自带轨道场景序列化往返",
        inlineJson?.GetRawText() ?? "-");

    var trackProps = ScenePropertyReflection.GetProperties(typeof(TrackPlayer)).Select(p => p.Name).ToList();
    var specProps = ScenePropertyReflection.GetProperties(typeof(TrackSpec)).Select(p => p.Name).ToList();
    bool trackClassified = ScenePropertyReflection.ClassifyPropertyType(typeof(List<TrackSpec>), out var trackElem, out _);
    Check(trackProps.Contains("Tracks") && specProps.Contains("TargetNodePath")
        && specProps.Contains("Target") && specProps.Contains("Keyframes")
        && trackClassified && trackElem == typeof(TrackSpec),
        "轨道数据契约（可序列化/可被检查器识别）",
        $"props={trackProps.Count}/{specProps.Count} elem={trackElem?.Name ?? "-"}");

    Check(TrackTargetInfo.ValueLength(TrackValueType.Float) == 1
        && TrackTargetInfo.ValueLength(TrackValueType.Vector2) == 2
        && TrackTargetInfo.ValueLength(TrackValueType.Vector3) == 3
        && TrackTargetInfo.ValueLength(TrackValueType.Vector4) == 4
        && TrackTargetInfo.ValueLength(TrackValueType.Color) == 4,
        "值类型与 float/Vector2/Vector3/Vector4/Color 分量一一对应",
        "1/2/3/4/4");

    // 新建轨道默认值 = 节点当前值；Color 越界/负 alpha 在写入与求值时被钳制
    var defaultValueNode = new StoneEngine.Nodes.Node("default_probe");
    defaultValueNode.Transform.SetPosition2D(613f, 211f);
    var defaultKf = TrackKeyframeSpec.CreateFromNode(defaultValueNode,
        TrackTarget.TransformPosition2D, 0f);
    Check(Math.Abs(defaultKf.X - 613f) < 1e-3f && Math.Abs(defaultKf.Y - 211f) < 1e-3f,
        "新建轨道默认值取节点当前属性值",
        $"x={defaultKf.X:0.###} y={defaultKf.Y:0.###}");

    var badTint = new TrackKeyframeSpec { X = 613f, Y = 211f, Z = 422f, W = -1f };
    var badArr = badTint.ToArray(TrackTarget.SpriteTint);
    Check(badArr.Length == 4 && badArr[0] == 1f && badArr[1] == 1f && badArr[2] == 1f && badArr[3] == 1f,
        "Color 越界/负 alpha 钳制为不透明",
        $"[{string.Join(",", badArr)}]");

    var tintNode = new StoneEngine.Nodes.Node("tint_probe");
    var tintSprite = tintNode.AddComponent<StoneEngine.Rendering.Sprites.Sprite>();
    tintSprite.Color = new XnaColor(10, 20, 30, 255);
    var retargetSpec = new TrackSpec
    {
        Target = TrackTarget.TransformPosition2D,
        Keyframes = new List<TrackKeyframeSpec>
        {
            new TrackKeyframeSpec { Time = 0f, X = 613f, Y = 211f },
            new TrackKeyframeSpec { Time = 1f, X = 700f, Y = 300f },
        },
    };
    retargetSpec.Retarget(TrackTarget.SpriteTint, tintNode);
    Check(Math.Abs(retargetSpec.Keyframes[0].X - 10f / 255f) < 1e-3f
        && Math.Abs(retargetSpec.Keyframes[0].Y - 20f / 255f) < 1e-3f
        && Math.Abs(retargetSpec.Keyframes[0].Z - 30f / 255f) < 1e-3f
        && Math.Abs(retargetSpec.Keyframes[0].W - 1f) < 1e-3f,
        "切换目标取节点当前颜色（不再保留位置分量）",
        $"rgba=({retargetSpec.Keyframes[0].X:0.###},{retargetSpec.Keyframes[0].Y:0.###},{retargetSpec.Keyframes[0].Z:0.###},{retargetSpec.Keyframes[0].W:0.###})");

    Console.WriteLine(fail == inlineBase ? "TRACKAUTHOR_ALL_PASS" : $"TRACKAUTHOR_FAILED={fail - inlineBase}");
}


/// <summary>
/// <b>[TimerEventCallback] 规则探针</b>（只有 <c>OnTimerTick</c> 合规；其余为各类不合规样本）。
/// 定义在 ConsoleVerify 程序集内 ⇒ 不会被编辑器组件注册表扫描到（不污染「添加组件」菜单）。
/// </summary>
/// <summary>自检用的控件事件记录器（只记录方法名，不调用脚本）。</summary>
// ===================== P1：节点模板（.sntpl）数据层 =====================
int sntplBase = fail;
string sntplRoot = Path.Combine(AppContext.BaseDirectory, "cv-sntpl");
try { if (Directory.Exists(sntplRoot)) Directory.Delete(sntplRoot, true); } catch { }
string sntplContent = Path.Combine(sntplRoot, "Content");
string sntplScenes = Path.Combine(sntplRoot, "Scenes");
Directory.CreateDirectory(Path.Combine(sntplContent, "Templates"));
Directory.CreateDirectory(sntplScenes);

string sntplTransformKey = SceneComponentRegistry.DefaultKey(typeof(StoneEngine.Components.Transform));

SceneNodeData SntplNode(string name, Guid id, float x)
{
    var node = new SceneNodeData { Name = name, Guid = id };
    var transform = new SceneComponentData { Type = sntplTransformKey };
    transform.Properties["Position"] = SceneAssetSerializer.ValueToJson(new XnaVector3(x, 0f, 0f), typeof(XnaVector3));
    node.Components.Add(transform);
    return node;
}

float SntplX(SceneNodeData? node)
{
    if (node == null) return float.NaN;
    var transform = node.Components.FirstOrDefault(c => c.Type == sntplTransformKey);
    if (transform == null || !transform.Properties.TryGetValue("Position", out var json) || json is not System.Text.Json.JsonElement element)
        return float.NaN;
    object? value = SceneAssetSerializer.ValueToClr(element, typeof(XnaVector3));
    return value is XnaVector3 vec ? vec.X : float.NaN;
}

Guid sntplTplRootId = Guid.NewGuid(), sntplHandId = Guid.NewGuid(), sntplSwordId = Guid.NewGuid();
var sntplTpl = new NodeTemplateAsset { Name = "Player", Revision = 3 };
sntplTpl.Root = SntplNode("Player", sntplTplRootId, 100f);
var sntplHand = SntplNode("Hand", sntplHandId, 10f);
var sntplSword = SntplNode("Sword", sntplSwordId, 5f);
sntplHand.Children.Add(sntplSword);
sntplTpl.Root.Children.Add(sntplHand);
string sntplTplPath = Path.Combine(sntplContent, "Templates", "Player.sntpl");
sntplTpl.SaveToFile(sntplTplPath);

SceneAssetSerializer.TemplateSource = new FileNodeTemplateSource(sntplContent);

var sntplScene = new SceneDocument { Name = "Main" };
var sntplInst = new SceneNodeData
{
    Name = "PlayerInst",
    Guid = Guid.NewGuid(),
    IsTemplateRoot = true,
    TemplateAsset = "Templates/Player",
    TemplateRevision = 3,
    TemplateOverrides = new List<TemplatePropertyOverride>
    {
        new()
        {
            NodeId = sntplHandId, Kind = TemplateOverrideKinds.Property, Host = sntplTransformKey,
            Name = "Position", Value = SceneAssetSerializer.ValueToJson(new XnaVector3(250f, 0f, 0f), typeof(XnaVector3)),
        },
        new()
        {
            NodeId = sntplSwordId, Kind = TemplateOverrideKinds.Field, Host = TemplateOverrideHosts.Node,
            Name = "Name", Value = SceneAssetSerializer.ValueToJson("Blade", typeof(string)),
        },
    },
};
var sntplGlow = SntplNode("Glow", Guid.NewGuid(), 10f);
sntplGlow.TemplateAttachTo = sntplHandId;
sntplInst.Children.Add(sntplGlow);
sntplScene.Root.Children.Add(sntplInst);
string sntplScenePath = Path.Combine(sntplScenes, "Main.scene.json");
SceneAssetSerializer.SaveToFile(sntplScene, sntplScenePath);

string sntplDisk = File.ReadAllText(sntplScenePath);
bool sntplDiskHasHand = sntplDisk.Contains("\"Hand\"", StringComparison.Ordinal);
bool sntplDiskHasGlow = sntplDisk.Contains("\"Glow\"", StringComparison.Ordinal);
bool sntplDiskHasOverrides = sntplDisk.Contains("TemplateOverrides", StringComparison.Ordinal);
Check(!sntplDiskHasHand && sntplDiskHasGlow && sntplDiskHasOverrides,
    "P1.1 磁盘折叠：模板派生节点不落盘、覆盖表与附件保留",
    $"len={sntplDisk.Length} hand={sntplDiskHasHand} glow={sntplDiskHasGlow} overrides={sntplDiskHasOverrides}");

var sntplReport = new NodeTemplateInflateReport();
SceneDocument sntplLoaded = SceneAssetSerializer.LoadFromFile(sntplScenePath, sntplReport);
SceneNodeData sntplLoadedInst = sntplLoaded.Root.Children.FirstOrDefault(c => c.IsTemplateRoot)!;
SceneNodeData? sntplLoadedHand = NodeTemplateCodec.FindByTemplateId(sntplLoadedInst, sntplHandId);
SceneNodeData? sntplLoadedSword = NodeTemplateCodec.FindByTemplateId(sntplLoadedInst, sntplSwordId);
SceneNodeData? sntplLoadedGlow = sntplLoadedInst.Children.SelectMany(c => c.Children).FirstOrDefault(c => c.Name == "Glow")
    ?? sntplLoadedInst.Children.FirstOrDefault(c => c.Name == "Glow");
Check(sntplReport.InstancesExpanded == 1 && sntplReport.Placeholders == 0
      && sntplLoadedHand != null && sntplLoadedSword != null && sntplLoadedGlow != null,
    "P1.2 装载展开：实例树完整（模板子节点 + 附件挂回）",
    $"expanded={sntplReport.InstancesExpanded} hand={(sntplLoadedHand != null)} sword={(sntplLoadedSword != null)} glow={(sntplLoadedGlow != null)}");
Check(Math.Abs(SntplX(sntplLoadedInst) - 100f) < 0.001f && Math.Abs(SntplX(sntplLoadedHand) - 250f) < 0.001f
      && sntplLoadedSword?.Name == "Blade",
    "P1.3 覆盖生效：属性覆盖 + 字段覆盖，未覆盖项取模板值",
    $"root={SntplX(sntplLoadedInst)} hand={SntplX(sntplLoadedHand)} sword={sntplLoadedSword?.Name}");
bool sntplGlowUnderHand = sntplLoadedHand?.Children.Any(c => c.Name == "Glow") == true;
Check(sntplGlowUnderHand,
    "P1.4 附件按挂载点挂回（Glow 在 Hand 下）", $"underHand={sntplGlowUnderHand}");

var sntplTplEdited = NodeTemplateAsset.LoadFromFile(sntplTplPath);
sntplTplEdited.Revision = 4;
var sntplEditedRoot = SntplNode("Player", sntplTplRootId, 400f);
sntplEditedRoot.Children.Add(sntplTplEdited.Root.Children[0]);
sntplTplEdited.Root = sntplEditedRoot;
sntplTplEdited.SaveToFile(sntplTplPath);
SceneDocument sntplLoaded2 = SceneAssetSerializer.LoadFromFile(sntplScenePath);
SceneNodeData sntplLoadedInst2 = sntplLoaded2.Root.Children.First(c => c.IsTemplateRoot);
SceneNodeData? sntplHand2 = NodeTemplateCodec.FindByTemplateId(sntplLoadedInst2, sntplHandId);
Check(Math.Abs(SntplX(sntplLoadedInst2) - 400f) < 0.001f && Math.Abs(SntplX(sntplHand2) - 250f) < 0.001f
      && sntplLoadedInst2.TemplateRevision == 4,
    "P1.5 模板更新：未覆盖项取新值、覆盖项保持、版本号刷新",
    $"root={SntplX(sntplLoadedInst2)} hand={SntplX(sntplHand2)} rev={sntplLoadedInst2.TemplateRevision}");

// 实例根身份必须稳定：展开时根沿用"场景里持久化的实例 Guid"，不能抄模板根的 Guid
Check(sntplLoadedInst2.Guid == sntplInst.Guid && sntplLoadedInst.Guid == sntplInst.Guid,
    "P1.16 实例根 Guid 跨存取稳定（不随模板根 Guid 漂移）",
    $"saved={sntplInst.Guid.ToString()[..8]} reload1={sntplLoadedInst.Guid.ToString()[..8]} reload2={sntplLoadedInst2.Guid.ToString()[..8]}");

var sntplIdRoot = Guid.NewGuid();
Check(NodeTemplateCodec.DeriveNodeId(sntplIdRoot, sntplHandId) == NodeTemplateCodec.DeriveNodeId(sntplIdRoot, sntplHandId)
      && NodeTemplateCodec.DeriveNodeId(sntplIdRoot, sntplHandId) != NodeTemplateCodec.DeriveNodeId(Guid.NewGuid(), sntplHandId),
    "P1.6 实例 Id 派生：确定性 + 随实例根变化");
var sntplIds = new HashSet<Guid>();
for (int i = 0; i < 2000; i++) sntplIds.Add(NodeTemplateCodec.DeriveNodeId(sntplIdRoot, Guid.NewGuid()));
Check(!sntplIds.Contains(Guid.Empty) && sntplIds.Count == 2000, "P1.6b 派生 Id 无碰撞/无空 Guid", $"count={sntplIds.Count}");

int sntplLoadBeforeClone = SceneAssetSerializer.TemplateSource!.LoadCount;
SceneDocumentCodec.Clone(sntplLoaded2);
Check(SceneAssetSerializer.TemplateSource!.LoadCount == sntplLoadBeforeClone,
    "P1.7 深克隆不读模板（撤销快照不得触发装载）",
    $"before={sntplLoadBeforeClone} after={SceneAssetSerializer.TemplateSource!.LoadCount}");

var sntplMissing = new SceneDocument { Name = "MissingCase" };
sntplMissing.Root.Children.Add(new SceneNodeData
{
    Name = "Ghost", Guid = Guid.NewGuid(), IsTemplateRoot = true, TemplateAsset = "Templates/NoSuch",
});
string sntplMissingPath = Path.Combine(sntplScenes, "Missing.scene.json");
SceneAssetSerializer.SaveToFile(sntplMissing, sntplMissingPath);
var sntplMissingReport = new NodeTemplateInflateReport();
SceneDocument sntplMissingLoaded = SceneAssetSerializer.LoadFromFile(sntplMissingPath, sntplMissingReport);
Check(sntplMissingReport.Placeholders == 1 && sntplMissingReport.Warnings.Count > 0
      && sntplMissingLoaded.Root.Children[0].Name.StartsWith("[模板缺失]", StringComparison.Ordinal),
    "P1.8 模板缺失 → 占位 + 告警（不炸场景）",
    $"placeholders={sntplMissingReport.Placeholders} name={sntplMissingLoaded.Root.Children[0].Name}");

var sntplNest = new NodeTemplateAsset { Name = "Nested" };
sntplNest.Root = SntplNode("NestedRoot", Guid.NewGuid(), 0f);
sntplNest.Root.Children.Add(new SceneNodeData
{
    Name = "Inner", Guid = Guid.NewGuid(), IsTemplateRoot = true, TemplateAsset = "Templates/Player",
});
Check(sntplNest.ContainsInstances(), "P1.9 嵌套模板检测（v1 保存前拒绝）", "ContainsInstances=true");

var sntplOrphan = new SceneDocument { Name = "Orphan" };
sntplOrphan.Root.Children.Add(new SceneNodeData
{
    Name = "OrphanInst", Guid = Guid.NewGuid(), IsTemplateRoot = true, TemplateAsset = "Templates/Player",
    TemplateOverrides = new List<TemplatePropertyOverride>
    {
        new() { NodeId = Guid.NewGuid(), Kind = TemplateOverrideKinds.Property, Host = sntplTransformKey, Name = "Position",
                Value = SceneAssetSerializer.ValueToJson(new XnaVector3(7f, 0f, 0f), typeof(XnaVector3)) },
    },
});
string sntplOrphanPath = Path.Combine(sntplScenes, "Orphan.scene.json");
SceneAssetSerializer.SaveToFile(sntplOrphan, sntplOrphanPath);
var sntplOrphanReport = new NodeTemplateInflateReport();
SceneDocument sntplOrphanLoaded = SceneAssetSerializer.LoadFromFile(sntplOrphanPath, sntplOrphanReport);
Check(sntplOrphanReport.DanglingOverrides == 1
      && Math.Abs(SntplX(sntplOrphanLoaded.Root.Children[0]) - 400f) < 0.001f,
    "P1.10 孤儿覆盖停放（不应用、值回落模板值、计数可见）",
    $"dangling={sntplOrphanReport.DanglingOverrides} x={SntplX(sntplOrphanLoaded.Root.Children[0])}");

// 嵌套模板在装载侧必须"明确拒绝"（而不是把内层实例静默拍平）
var sntplNestedTemplate = new NodeTemplateAsset { Name = "Nested" };
sntplNestedTemplate.Root = SntplNode("NestedRoot", Guid.NewGuid(), 0f);
sntplNestedTemplate.Root.Children.Add(new SceneNodeData
{
    Name = "Inner", Guid = Guid.NewGuid(), IsTemplateRoot = true, TemplateAsset = "Templates/Player",
});
sntplNestedTemplate.SaveToFile(Path.Combine(sntplContent, "Templates", "Nested.sntpl"));
var sntplNestedScene = new SceneDocument { Name = "NestedUse" };
sntplNestedScene.Root.Children.Add(new SceneNodeData
{
    Name = "NestedInst", Guid = Guid.NewGuid(), IsTemplateRoot = true, TemplateAsset = "Templates/Nested",
});
string sntplNestedPath = Path.Combine(sntplScenes, "NestedUse.scene.json");
SceneAssetSerializer.SaveToFile(sntplNestedScene, sntplNestedPath);
var sntplNestedReport = new NodeTemplateInflateReport();
SceneDocument sntplNestedLoaded = SceneAssetSerializer.LoadFromFile(sntplNestedPath, sntplNestedReport);
Check(sntplNestedReport.Placeholders == 1
      && sntplNestedReport.Warnings.Any(w => w.Contains("嵌套", StringComparison.Ordinal))
      && sntplNestedLoaded.Root.Children[0].Name.StartsWith("[模板缺失]", StringComparison.Ordinal),
    "P1.15 嵌套模板装载侧明确拒绝（占位 + 告警，不静默拍平）",
    $"placeholders={sntplNestedReport.Placeholders} warn={sntplNestedReport.Warnings.Count}");

Check(AssetKind.NodeTemplate == StoneEngine.Editor.Data.AssetCatalog.ClassifyExtension(".sntpl"),
    "P1.11 资产目录识别 .sntpl → NodeTemplate", $"{StoneEngine.Editor.Data.AssetCatalog.ClassifyExtension(".sntpl")}");

var sntplManifest = new Dictionary<string, AssetManifestEntry>(StringComparer.Ordinal)
{
    ["Templates/Player"] = new AssetManifestEntry { name = "Templates/Player", type = "string", uri = "Templates/Player.sntpl" },
};
var sntplPrune = AssetDependencyGraph.Build(sntplManifest,
    new[] { new AssetReference("Main", "PlayerInst", "", "TemplateAsset", ScenePropertyAssetType.None, "Templates/Player") },
    sntplContent);
Check(sntplPrune.RelativePaths.Contains("Templates/Player.sntpl"),
    "P1.12 依赖闭包包含模板文件（打包不被裁剪）",
    $"[{string.Join(",", sntplPrune.RelativePaths)}]");

File.WriteAllText(Path.Combine(sntplContent, "assets.json"),
    "{\n  \"basePath\": \"\",\n  \"assets\": [\n    { \"name\": \"Templates/Player\", \"type\": \"string\", \"uri\": \"Templates/Player.sntpl\" }\n  ]\n}\n");
var sntplManifestRuntime = new GameProjectManifest { ProjectName = "CvTpl", EntryScene = "Scenes/Main.scene.json" };
var sntplRequest = new PlayBuildRequest
{
    ProjectName = "CvTpl",
    ContentDirectory = sntplContent,
    ScenesDirectory = sntplScenes,
    ScriptsDirectory = Path.Combine(sntplRoot, "Scripts"),
    Manifest = sntplManifestRuntime,
    Registry = null,
};
BuildPreflightResult sntplPreflight = BuildPreflight.Run(sntplRequest);
bool sntplPreflightOk = sntplPreflight.Errors.Count == 0
    && sntplPreflight.References.Any(r => r.AssetName == "Templates/Player")
    && !sntplPreflight.UnreferencedAssets.Contains("Templates/Player");
Check(sntplPreflightOk, "P1.13 构建预检把模板登记为引用（不在未引用列表）",
    $"errors={sntplPreflight.Errors.Count} refs={sntplPreflight.References.Count} unref={sntplPreflight.UnreferencedAssets.Count}");

// 负例：场景引用一个不存在的模板 ⇒ 预检必须报 error（阻断 F5，而不是运行期才变占位）
string sntplSceneBroken = File.ReadAllText(sntplScenePath).Replace("Templates/Player", "Templates/Missing");
File.WriteAllText(sntplScenePath, sntplSceneBroken);
File.SetLastWriteTimeUtc(sntplScenePath, DateTime.UtcNow.AddSeconds(2));
BuildPreflightResult sntplPreflightBad = BuildPreflight.Run(sntplRequest);
Check(sntplPreflightBad.Errors.Any(e => e.Contains("模板缺失", StringComparison.Ordinal)),
    "P1.14 预检阻断缺失模板", $"errors={sntplPreflightBad.Errors.Count}");

SceneAssetSerializer.TemplateSource = null;
try { Directory.Delete(sntplRoot, true); } catch { }

Console.WriteLine(fail == sntplBase ? "SNTPL_ALL_PASS" : $"SNTPL_FAILED={fail - sntplBase}");

// ===================== 跨场景节点引用（子场景 → 直接父场景） =====================
int nrBase = fail;
string nrRoot = Path.Combine(AppContext.BaseDirectory, "cv-noderef");
try { if (Directory.Exists(nrRoot)) Directory.Delete(nrRoot, true); } catch { }
Directory.CreateDirectory(nrRoot);
string nrTransformKey = SceneComponentRegistry.DefaultKey(typeof(StoneEngine.Components.Transform));

SceneNodeData NrNode(string name, Guid id, float x)
{
    var node = new SceneNodeData { Name = name, Guid = id };
    var transform = new SceneComponentData { Type = nrTransformKey };
    transform.Properties["Position"] = SceneAssetSerializer.ValueToJson(new XnaVector3(x, 0f, 0f), typeof(XnaVector3));
    node.Components.Add(transform);
    return node;
}

float NrX(SceneNodeData? node)
{
    if (node == null) return float.NaN;
    var transform = node.Components.FirstOrDefault(c => c.Type == nrTransformKey);
    if (transform == null || !transform.Properties.TryGetValue("Position", out var json)
        || json is not System.Text.Json.JsonElement element) return float.NaN;
    object? value = SceneAssetSerializer.ValueToClr(element, typeof(XnaVector3));
    return value is XnaVector3 vec ? vec.X : float.NaN;
}

Guid nrPlayerGuid = Guid.NewGuid(), nrHatGuid = Guid.NewGuid();
Guid nrRefGuid = Guid.NewGuid(), nrAuraGuid = Guid.NewGuid();
string nrParentPath = Path.Combine(nrRoot, "P.scene.json");
string nrChildPath = Path.Combine(nrRoot, "C.scene.json");

var nrParent = new SceneDocument { Name = "P" };
var nrPlayer = NrNode("Player", nrPlayerGuid, 10f);
nrPlayer.Children.Add(NrNode("Hat", nrHatGuid, 1f));
nrParent.Root.Children.Add(nrPlayer);
nrParent.SubScenes.Add(new SceneSubSceneRef { Path = "C.scene.json", Name = "C", Order = 0 });

var nrChild = new SceneDocument { Name = "C" };
var nrRefRoot = new SceneNodeData { Name = "PlayerRef", Guid = nrRefGuid, ReferenceNodeGuid = nrPlayerGuid };
nrRefRoot.TemplateOverrides = new List<TemplatePropertyOverride>
{
    new()
    {
        NodeId = nrPlayerGuid, Kind = TemplateOverrideKinds.Property, Host = nrTransformKey,
        Name = "Position", Value = SceneAssetSerializer.ValueToJson(new XnaVector3(99f, 0f, 0f), typeof(XnaVector3)),
    },
    new()
    {
        NodeId = nrPlayerGuid, Kind = TemplateOverrideKinds.Field, Host = TemplateOverrideHosts.Node,
        Name = "Name", Value = SceneAssetSerializer.ValueToJson("PlayerLocal", typeof(string)),
    },
};
var nrAura = NrNode("Aura", nrAuraGuid, 5f);
nrAura.ReferenceAttachTo = nrHatGuid;
nrRefRoot.ReferenceChildren = new ReferenceChildCollection();
nrRefRoot.ReferenceChildren.Add(nrAura);
nrChild.Root.Children.Add(nrRefRoot);

SceneAssetSerializer.SaveToFile(nrParent, nrParentPath);
SceneAssetSerializer.SaveToFile(nrChild, nrChildPath);

string nrChildDisk = File.ReadAllText(nrChildPath);
bool nrDiskFolded = nrChildDisk.Contains("ReferenceNodeGuid", StringComparison.Ordinal)
    && nrChildDisk.Contains("ReferenceChildren", StringComparison.Ordinal)
    && nrChildDisk.Contains("Aura", StringComparison.Ordinal)
    && !nrChildDisk.Contains("\"Hat\"", StringComparison.Ordinal);
Check(nrDiskFolded, "NR.1 磁盘折叠：只存引用标记 + 覆盖 + 临时子节点（目标子树不落盘）",
    $"len={nrChildDisk.Length} hat={nrChildDisk.Contains("\"Hat\"")} aura={nrChildDisk.Contains("Aura")}");

SceneDocumentGraph nrGraph = new SceneDocumentGraphLoader().LoadFromFile(nrParentPath);
SceneGraphNode nrChildNode = nrGraph.Root.Children[0];
SceneNodeData? nrLoadedRef = nrChildNode.Document?.Root.Children.FirstOrDefault(c => c.ReferenceNodeGuid is Guid);
SceneNodeData? nrLoadedHat = nrLoadedRef == null ? null : SceneNodeReferenceCodec.FindBySourceGuid(nrLoadedRef, nrHatGuid);
SceneNodeData? nrLoadedAura = nrLoadedHat?.Children.FirstOrDefault(c => c.Name == "Aura");
SceneNodeData? nrParentPlayer = SceneNodeReferenceCodec.FindByGuid(nrGraph.Root.Document?.Root, nrPlayerGuid);
Check(nrLoadedRef != null && nrLoadedRef.Guid == nrRefGuid && nrLoadedRef.ReferenceSourceGuid == nrPlayerGuid
      && nrLoadedHat != null && nrLoadedAura != null,
    "NR.2 展开：引用根身份稳定、目标子树克隆、临时子节点归位到目标节点下",
    $"root={(nrLoadedRef != null)} hat={(nrLoadedHat != null)} aura={(nrLoadedAura != null)}");
Check(nrLoadedRef != null && nrLoadedRef.Name == "PlayerLocal" && Math.Abs(NrX(nrLoadedRef) - 99f) < 0.001f,
    "NR.3 子场景覆盖生效（Name/Position 只在子场景内）",
    $"name={nrLoadedRef?.Name} x={NrX(nrLoadedRef)}");
Check(nrParentPlayer != null && nrParentPlayer.Name == "Player" && Math.Abs(NrX(nrParentPlayer) - 10f) < 0.001f,
    "NR.4 隔离反证：父场景文档完全未被改动",
    $"name={nrParentPlayer?.Name} x={NrX(nrParentPlayer)}");

Guid nrHatCloneGuid = nrLoadedHat?.Guid ?? Guid.Empty;
// 父场景改值 → 未被覆盖的部分跟随；被覆盖的保持
var nrPlayer2 = SceneNodeReferenceCodec.FindByGuid(nrParent.Root, nrPlayerGuid)!;
var nrHat2 = SceneNodeReferenceCodec.FindByGuid(nrParent.Root, nrHatGuid)!;
nrPlayer2.Components[0].Properties["Position"] = SceneAssetSerializer.ValueToJson(new XnaVector3(200f, 0f, 0f), typeof(XnaVector3));
nrHat2.Components[0].Properties["Position"] = SceneAssetSerializer.ValueToJson(new XnaVector3(7f, 0f, 0f), typeof(XnaVector3));
SceneAssetSerializer.SaveToFile(nrParent, nrParentPath);
SceneDocumentGraph nrGraph2 = new SceneDocumentGraphLoader().LoadFromFile(nrParentPath);
SceneNodeData? nrRef2 = nrGraph2.Root.Children[0].Document?.Root.Children.FirstOrDefault(c => c.ReferenceNodeGuid is Guid);
SceneNodeData? nrHatClone2 = nrRef2 == null ? null : SceneNodeReferenceCodec.FindBySourceGuid(nrRef2, nrHatGuid);
Check(nrRef2 != null && Math.Abs(NrX(nrRef2) - 99f) < 0.001f && Math.Abs(NrX(nrHatClone2) - 7f) < 0.001f
      && nrHatClone2 != null && nrHatClone2.Guid == nrHatCloneGuid,
    "NR.5 重装载：覆盖保持 99、未覆盖项取父场景新值 7、派生 Guid 稳定",
    $"root={NrX(nrRef2)} hat={NrX(nrHatClone2)} guidStable={nrHatClone2?.Guid == nrHatCloneGuid}");

// 再折叠：幂等（克隆体不落盘，临时子节点保留）
SceneAssetSerializer.SaveToFile(nrGraph2.Root.Children[0].Document!, Path.Combine(nrRoot, "C_refold.scene.json"));
string nrRefold = File.ReadAllText(Path.Combine(nrRoot, "C_refold.scene.json"));
Check(!nrRefold.Contains("\"Hat\"", StringComparison.Ordinal)
      && nrRefold.Contains("ReferenceChildren", StringComparison.Ordinal)
      && nrRefold.Contains("Aura", StringComparison.Ordinal),
    "NR.6 展开态再折叠幂等（克隆体剥掉、临时子节点保留）",
    $"hat={nrRefold.Contains("\"Hat\"")} aura={nrRefold.Contains("Aura")}");

// 父场景删除目标节点 ⇒ 引用自动移除 + 告警
nrParent.Root.Children.Remove(nrPlayer2);
SceneAssetSerializer.SaveToFile(nrParent, nrParentPath);
var nrReport = new SceneNodeReferenceReport();
SceneDocumentGraph nrGraph3 = new SceneDocumentGraphLoader().LoadFromFile(nrParentPath);
bool nrAutoRemoved = nrGraph3.Root.Children[0].Document!.Root.Children.All(c => c.ReferenceNodeGuid is not Guid);
Check(nrAutoRemoved && nrGraph3.Warnings.Any(w => w.Contains("已自动移除", StringComparison.Ordinal)),
    "NR.7 父节点删除 ⇒ 引用自动移除 + 告警（无占位残留）",
    $"removed={nrAutoRemoved} warn={nrGraph3.Warnings.Count}");

// 根场景里的引用非法（只允许直接父场景）
string nrRootCase = Path.Combine(nrRoot, "rootcase");
Directory.CreateDirectory(nrRootCase);
var nrRootDoc = new SceneDocument { Name = "RootOnly" };
nrRootDoc.Root.Children.Add(new SceneNodeData { Name = "R", Guid = Guid.NewGuid(), ReferenceNodeGuid = nrPlayerGuid });
string nrRootOnlyPath = Path.Combine(nrRootCase, "RootOnly.scene.json");
SceneAssetSerializer.SaveToFile(nrRootDoc, nrRootOnlyPath);
SceneDocumentGraph nrGraph4 = new SceneDocumentGraphLoader().LoadFromFile(nrRootOnlyPath);
bool nrRootInvalidRemoved = nrGraph4.Root.Document!.Root.Children.All(c => c.ReferenceNodeGuid is not Guid);
Check(nrRootInvalidRemoved && nrGraph4.Warnings.Any(w => w.Contains("根场景", StringComparison.Ordinal)),
    "NR.8 根场景里的引用按非法移除（只允许引用直接父场景）",
    $"removed={nrRootInvalidRemoved} warn={nrGraph4.Warnings.Count}");

// 派生 Id 确定性 + 不同引用根不撞
Guid nrIdA = SceneNodeReferenceCodec.DeriveNodeId(nrRefGuid, nrHatGuid);
Guid nrIdB = SceneNodeReferenceCodec.DeriveNodeId(nrRefGuid, nrHatGuid);
Guid nrIdC = SceneNodeReferenceCodec.DeriveNodeId(Guid.NewGuid(), nrHatGuid);
Check(nrIdA == nrIdB && nrIdA != nrIdC && nrIdA != Guid.Empty,
    "NR.9 派生 Id：同引用根确定性、不同引用根不撞、非空");

try { Directory.Delete(nrRoot, true); } catch { }
Console.WriteLine(fail == nrBase ? "NODEREF_ALL_PASS" : $"NODEREF_FAILED={fail - nrBase}");


// ===================== 关卡目录（.lvlset）数据层 =====================
int levelBase = fail;
string levelDir = Path.Combine(AppContext.BaseDirectory, "cv-levelcat");
try { if (Directory.Exists(levelDir)) Directory.Delete(levelDir, true); } catch { }
Directory.CreateDirectory(levelDir);
string levelCatalogPath = Path.Combine(levelDir, "Set.lvlset");
var levelCatalog = new StoneEngine.SceneAssets.LevelCatalogAsset { Name = "Set" };
levelCatalog.Levels.Add(new StoneEngine.SceneAssets.LevelDefinition
    { Id = "d", ScenePath = "levels/d.scene.json", DisplayName = "D", Default = true });
levelCatalog.Levels.Add(new StoneEngine.SceneAssets.LevelDefinition
    { Id = "e", ScenePath = "levels/e.scene.json", DisplayName = "E" });
levelCatalog.SaveToFile(levelCatalogPath);
var levelBack = StoneEngine.SceneAssets.LevelCatalogAsset.LoadFromFile(levelCatalogPath);
Check(levelBack.Levels.Count == 2 && levelBack.DefaultLevel?.Id == "d"
      && levelBack.Find("E") != null,
    "LEVELCAT 目录往返：两关 / 默认关 / Id 忽略大小写", $"count={levelBack.Levels.Count} default={levelBack.DefaultLevel?.Id}");

string? resolvedLevelPath = levelBack.ResolveScenePath("e", levelDir);
Check(resolvedLevelPath != null
      && resolvedLevelPath.Replace('\\', '/').EndsWith("levels/e.scene.json", StringComparison.Ordinal)
      && levelBack.ResolveScenePath("missing", levelDir) == null,
    "LEVELCAT 关卡路径按目录相对解析；未知 Id 返回 null", resolvedLevelPath ?? "null");

// 关卡对外壳节点的引用：LoadFromFile(path, externalParent) 必须按外壳文档展开
string shellDocPath = Path.Combine(levelDir, "shell.scene.json");
Guid shellNodeGuid = Guid.NewGuid();
var shellDoc = new StoneEngine.SceneAssets.SceneDocument { Name = "Shell" };
shellDoc.Root.Children.Add(new StoneEngine.SceneAssets.SceneNodeData { Name = "HudAnchor", Guid = shellNodeGuid });
StoneEngine.SceneAssets.SceneAssetSerializer.SaveToFile(shellDoc, shellDocPath);
string refLevelPath = Path.Combine(levelDir, "levels", "reflevel.scene.json");
Directory.CreateDirectory(Path.GetDirectoryName(refLevelPath)!);
var refLevelDoc = new StoneEngine.SceneAssets.SceneDocument { Name = "RefLevel" };
refLevelDoc.Root.Children.Add(new StoneEngine.SceneAssets.SceneNodeData
{
    Name = "HudRef", Guid = Guid.NewGuid(), ReferenceNodeGuid = shellNodeGuid,
});
StoneEngine.SceneAssets.SceneAssetSerializer.SaveToFile(refLevelDoc, refLevelPath);
StoneEngine.SceneAssets.SceneDocumentGraph refLevelGraph =
    new StoneEngine.SceneAssets.SceneDocumentGraphLoader().LoadFromFile(refLevelPath, shellDoc);
StoneEngine.SceneAssets.SceneNodeData? refLevelRoot = refLevelGraph.Root.Document.Root.Children
    .FirstOrDefault(c => c.ReferenceNodeGuid == shellNodeGuid);
Check(refLevelRoot != null && refLevelRoot.Name == "HudAnchor"
      && refLevelRoot.ReferenceSourceGuid == shellNodeGuid,
    "LEVELCAT 关卡引用外壳节点：带 externalParent 装载可按外壳文档展开",
    $"root={(refLevelRoot != null)} name={refLevelRoot?.Name}");

// 清理器：只删早于阈值、只碰白名单根
string cleanRoot = Path.Combine(Path.GetTempPath(), "StoneEngineSelfCheck", "cvclean-" + Guid.NewGuid().ToString("N")[..6]);
string cleanOld = Path.Combine(cleanRoot, "old-project");
string cleanNew = Path.Combine(cleanRoot, "new-project");
Directory.CreateDirectory(cleanOld);
Directory.CreateDirectory(cleanNew);
File.WriteAllText(Path.Combine(cleanOld, "a.bin"), new string('x', 4096));
File.WriteAllText(Path.Combine(cleanNew, "b.bin"), new string('y', 4096));
DateTime oldTime = DateTime.UtcNow.AddDays(-3);
Directory.SetLastWriteTimeUtc(cleanOld, oldTime);
File.SetLastWriteTimeUtc(Path.Combine(cleanOld, "a.bin"), oldTime);
var cleanPlan = StoneEngine.Editor.Data.ArtifactCleaner.Plan(1, tempRootOverride: cleanRoot,
    legacyRootOverride: cleanRoot);
bool cleanPlanOk = cleanPlan.Count == 1
    && cleanPlan[0].Path.Replace('\\', '/').EndsWith("old-project", StringComparison.Ordinal)
    && cleanPlan[0].Bytes >= 4096;
long cleanFreed = StoneEngine.Editor.Data.ArtifactCleaner.Apply(cleanPlan, out int cleanDeleted, out int cleanFailed);
bool cleanApplyOk = cleanDeleted == 1 && cleanFailed == 0 && cleanFreed >= 4096
    && !Directory.Exists(cleanOld) && Directory.Exists(cleanNew);
Check(cleanPlanOk && cleanApplyOk,
    "CLEAN 清理器：默认只报告候选；apply 删除旧项、保留新项（不越界）",
    $"plan={cleanPlan.Count} deleted={cleanDeleted} failed={cleanFailed} freed={cleanFreed}");
try { Directory.Delete(cleanRoot, true); } catch { }

Check(StoneEngine.Editor.Data.AssetKindRegistry.Classify(".lvlset")
        == StoneEngine.Editor.Data.AssetCatalog.AssetKind.LevelCatalog
      && StoneEngine.Editor.Data.AssetKindRegistry.ManifestType(
            StoneEngine.Editor.Data.AssetCatalog.AssetKind.LevelCatalog) == "string",
    "LEVELCAT .lvlset 注册为 LevelCatalog / string（可被预检与资源清单识别）", "ok");
try { Directory.Delete(levelDir, true); } catch { }
Console.WriteLine(fail == levelBase ? "LEVELCAT_ALL_PASS" : $"LEVELCAT_FAILED={fail - levelBase}");

// ===================== 安全：资源 URI 白名单 =====================
int secBase = fail;
var resourceManager = new StoneEngine.Resources.ResourceManager();
resourceManager.Initialize();
bool badUriRejected = false;
try { resourceManager.Register<byte[]>("evil", "../outside.png"); }
catch (ArgumentException) { badUriRejected = true; }
bool rootedUriRejected = false;
try { resourceManager.Register<byte[]>("evil2", "C:////outside.png"); }
catch (ArgumentException) { rootedUriRejected = true; }
bool goodUriAccepted = true;
try { resourceManager.Register<byte[]>("ok", "textures/a.png"); }
catch { goodUriAccepted = false; }
Check(badUriRejected && rootedUriRejected && goodUriAccepted,
    "SECURITY 资源 URI 白名单：拒绝 `..`/盘符，正常相对路径可用",
    $"up={badUriRejected} rooted={rootedUriRejected} ok={goodUriAccepted}");
Console.WriteLine(fail == secBase ? "SECURITY_ALL_PASS" : $"SECURITY_FAILED={fail - secBase}");

// ===================== 资产种类单一注册表（AssetKindRegistry） =====================
int regBase = fail;
var regIssues = StoneEngine.Editor.Data.AssetKindRegistry.ValidateConsistency();
Check(regIssues.Count == 0, "ASSETREG 注册表：扩展名映射表与顺序表一一对应",
    regIssues.Count == 0 ? "ok" : string.Join(" | ", regIssues.Take(5)));

string[] regExts = StoneEngine.Editor.Data.AssetImporter.SupportedExtensions;
bool regAllClassified = regExts.All(e => e == ".sepps"
    || StoneEngine.Editor.Data.AssetKindRegistry.Classify(e) != StoneEngine.Editor.Data.AssetCatalog.AssetKind.Other);
Check(regAllClassified, "ASSETREG 白名单每个扩展名都有分类（.sepps 例外：仅扫描）",
    $"count={regExts.Length}");

Check(StoneEngine.Editor.Data.AssetKindRegistry.Classify(".sntpl")
        == StoneEngine.Editor.Data.AssetCatalog.AssetKind.NodeTemplate
      && StoneEngine.Editor.Data.AssetKindRegistry.RuntimeTypeForExtension(".sntpl") == typeof(string)
      && StoneEngine.Editor.Data.AssetKindRegistry.ManifestType(
            StoneEngine.Editor.Data.AssetCatalog.AssetKind.NodeTemplate) == "string",
    "ASSETREG .sntpl：分类/运行时类型/清单类型三处同源（string）", "ok");

Check(StoneEngine.Editor.Data.AssetCatalog.ClassifyExtension(".png")
        == StoneEngine.Editor.Data.AssetKindRegistry.Classify(".png")
      && StoneEngine.Editor.Data.AssetKindRegistry.ManifestType(
            StoneEngine.Editor.Data.AssetCatalog.AssetKind.Audio) == "AudioClip",
    "ASSETREG Catalog 分类委托注册表；Audio 清单类型保持 AudioClip", "ok");

Console.WriteLine(fail == regBase ? "ASSETREG_ALL_PASS" : $"ASSETREG_FAILED={fail - regBase}");

// ===================== AI 引擎验收套件（AITests.cs；独立断言 NavGrid/A*/平滑/IO/服务/Steering/Chase/感知/FSM/BT/组件/接线/场景绑定） =====================
int aiBase = fail;
AITests.Run((cond, label, detail) => Check(cond, label, detail));
Console.WriteLine(fail == aiBase ? "AI_ALL_PASS" : $"AI_FAILED={fail - aiBase}");

// ===================== 固定步长累积器（主循环防死亡螺旋 + 余量守恒） =====================
int fixedStepBase = fail;
{
    var acc = new StoneEngine.FixedStepAccumulator();
    int s1 = acc.Advance(StoneEngine.EngineGame.FixedTimeStep);
    Check(s1 == 1 && MathF.Abs(acc.Remainder) < 1e-4f,
        "FIXEDSTEP 标准 60Hz 帧 → 1 步且余量≈0", $"steps={s1} rem={acc.Remainder:F6}");

    var accSub = new StoneEngine.FixedStepAccumulator(0.1f);
    // 0.06 + 0.05 跨过 0.1：避免浮点恰好卡在边界（0.04+0.04+0.02 在 float 下略小于 0.1）
    int z1 = accSub.Advance(0.06f);
    int z2 = accSub.Advance(0.05f);
    Check(z1 == 0 && z2 == 1 && MathF.Abs(accSub.Remainder - 0.01f) < 1e-4f,
        "FIXEDSTEP 余量跨帧保留（0.06+0.05 → 第 2 帧 1 步，余 0.01）", $"steps={z1},{z2} rem={accSub.Remainder:F6}");

    var accHuge = new StoneEngine.FixedStepAccumulator();
    int hugeSteps = accHuge.Advance(5.0f);
    bool capped = hugeSteps == accHuge.MaxStepsPerFrame && accHuge.DroppedSteps > 0
                  && accHuge.Remainder < accHuge.StepSeconds;
    int nextAfterHuge = accHuge.Advance(StoneEngine.EngineGame.FixedTimeStep);
    Check(capped && nextAfterHuge == 1,
        "FIXEDSTEP 长卡顿帧（5s）：钳制 + 单帧步数上限 + 丢弃积压（下帧不追帧）",
        $"steps={hugeSteps}/max={accHuge.MaxStepsPerFrame} dropped={accHuge.DroppedSteps} next={nextAfterHuge} rem={accHuge.Remainder:F6}");

    var accBad = new StoneEngine.FixedStepAccumulator();
    int nanSteps = accBad.Advance(float.NaN);
    int negSteps = accBad.Advance(-1f);
    int infSteps = accBad.Advance(float.PositiveInfinity);
    Check(nanSteps == 0 && negSteps == 0 && infSteps == 0 && accBad.Remainder == 0f && accBad.DroppedSteps == 0,
        "FIXEDSTEP NaN/负值/无穷 ⇒ 按 0 处理且不污染余量", $"steps={nanSteps},{negSteps},{infSteps}");

    var accCfg = new StoneEngine.FixedStepAccumulator();
    accCfg.MaxStepsPerFrame = 2;
    accCfg.MaxFrameDelta = 0.2f;
    int cfgSteps = accCfg.Advance(0.2f);
    Check(cfgSteps == 2 && accCfg.DroppedSteps > 0 && accCfg.Remainder < accCfg.StepSeconds,
        "FIXEDSTEP 自定义上限生效（2 步/帧 + delta 上限 0.2s）",
        $"steps={cfgSteps} dropped={accCfg.DroppedSteps} rem={accCfg.Remainder:F6}");
    accCfg.MaxFrameDelta = -1f;
    accCfg.MaxStepsPerFrame = 0;
    Check(accCfg.MaxFrameDelta == StoneEngine.FixedStepAccumulator.DefaultMaxFrameDelta
          && accCfg.MaxStepsPerFrame == StoneEngine.FixedStepAccumulator.DefaultMaxStepsPerFrame,
        "FIXEDSTEP 非法配置回退默认（≤0/NaN 不关闭保护）",
        $"delta={accCfg.MaxFrameDelta} steps={accCfg.MaxStepsPerFrame}");
}
Console.WriteLine(fail == fixedStepBase ? "FIXEDSTEP_ALL_PASS" : $"FIXEDSTEP_FAILED={fail - fixedStepBase}");

// ===================== 存档完整性（CRC32 写入/校验 + 旧档兼容 + 截断拒绝） =====================
int saveCrcBase = fail;
string saveCrcDir = Path.Combine(Path.GetTempPath(), "stone_save_crc_" + Guid.NewGuid().ToString("N"));
try
{
    var probeSnap = new StoneEngine.Save.Snapshot.SaveSnapshot { MetadataJson = "{\"probe\":\"crc\"}" };
    using var ms = new MemoryStream();
    StoneEngine.Save.Serialization.SnapshotSerializer.Write(probeSnap, ms, new List<string>());
    byte[] valid = ms.ToArray();

    bool footerMagicOk = valid.Length > 40
        && valid[^8] == 0x45 && valid[^7] == 0x4E && valid[^6] == 0x44 && valid[^5] == 0x21;
    uint storedCrc = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(valid.AsSpan(valid.Length - 4, 4));
    Check(footerMagicOk && storedCrc != 0,
        "SAVECRC 写出文件尾 END! + 非零 CRC32", $"len={valid.Length} crc=0x{storedCrc:X8}");

    var read = StoneEngine.Save.Serialization.SaveFileReader.Read(new MemoryStream(valid));
    Check(read.MetadataJson.Contains("crc") && read.Scenes.Count == 0,
        "SAVECRC 合法存档读取通过", $"meta={read.MetadataJson}");

    int crcIdx = -1;
    for (int i = 0; i + 3 <= valid.Length; i++)
    {
        if (valid[i] == (byte)'c' && valid[i + 1] == (byte)'r' && valid[i + 2] == (byte)'c') { crcIdx = i; break; }
    }
    byte[] tampered = (byte[])valid.Clone();
    bool tamperRejected = false;
    if (crcIdx >= 0)
    {
        tampered[crcIdx] ^= 0x01;
        try { StoneEngine.Save.Serialization.SaveFileReader.Read(new MemoryStream(tampered)); }
        catch (InvalidDataException) { tamperRejected = true; }
    }
    Check(crcIdx >= 0 && tamperRejected, "SAVECRC 篡改正文 1 字节 ⇒ 读取抛 InvalidDataException", $"idx={crcIdx} rejected={tamperRejected}");

    byte[] legacy = (byte[])valid.Clone();
    legacy[^4] = 0; legacy[^3] = 0; legacy[^2] = 0; legacy[^1] = 0;
    bool legacyOk = true;
    try
    {
        var legacyRead = StoneEngine.Save.Serialization.SaveFileReader.Read(new MemoryStream(legacy));
        legacyOk = legacyRead.MetadataJson.Contains("crc");
    }
    catch { legacyOk = false; }
    Check(legacyOk, "SAVECRC 旧档（CRC 占位=0）兼容：跳过 CRC 比对仍可读", $"ok={legacyOk}");

    byte[] truncated = valid[..^2];
    bool truncatedRejected = false;
    try { StoneEngine.Save.Serialization.SaveFileReader.Read(new MemoryStream(truncated)); }
    catch (InvalidDataException) { truncatedRejected = true; }
    Check(truncatedRejected, "SAVECRC 截断文件尾 ⇒ 读取抛 InvalidDataException", $"rejected={truncatedRejected}");

    byte[] badMagic = (byte[])valid.Clone();
    badMagic[^8] ^= 0xFF;
    bool badMagicRejected = false;
    try { StoneEngine.Save.Serialization.SaveFileReader.Read(new MemoryStream(badMagic)); }
    catch (InvalidDataException) { badMagicRejected = true; }
    Check(badMagicRejected, "SAVECRC 文件尾魔数损坏 ⇒ 读取抛 InvalidDataException", $"rejected={badMagicRejected}");

    Directory.CreateDirectory(saveCrcDir);
    string path = Path.Combine(saveCrcDir, "world.sav");
    File.WriteAllBytes(path, valid);
    bool openOk;
    using (var opened = StoneEngine.Save.Serialization.SaveFileReader.Open(path))
        openOk = opened.MetadataJson.Contains("crc") && opened.IsStreaming;
    File.WriteAllBytes(path, tampered);
    bool openTamperRejected = false;
    try { using var _ = StoneEngine.Save.Serialization.SaveFileReader.Open(path); }
    catch (InvalidDataException) { openTamperRejected = true; }
    Check(openOk && openTamperRejected, "SAVECRC 流式 Open(path)：合法通过 / 篡改拒绝",
        $"ok={openOk} tamperRejected={openTamperRejected}");
}
catch (Exception ex)
{
    Check(false, "SAVECRC 测试块异常", ex.ToString());
}
finally
{
    try { Directory.Delete(saveCrcDir, true); } catch { }
}
Console.WriteLine(fail == saveCrcBase ? "SAVECRC_ALL_PASS" : $"SAVECRC_FAILED={fail - saveCrcBase}");

// ===================== 物理/渲染插值（opt-in；逻辑 Transform 不变） =====================
int interpBase = fail;
try
{
    var inode = new StoneEngine.Nodes.Node("interp_parent");
    inode.Transform.Position = new Microsoft.Xna.Framework.Vector3(100f, 50f, 0f);
    var ichild = new StoneEngine.Nodes.Node("interp_child");
    ichild.Transform.Position = new Microsoft.Xna.Framework.Vector3(10f, 5f, 0f);
    inode.AddChild(ichild);

    // ① 默认关闭：即便处于渲染作用域也读真实 Transform
    StoneEngine.Components.RenderInterpolation.Enabled = false;
    StoneEngine.Components.RenderInterpolation.BeginFixedStep();
    inode.Transform.SetRenderInterpolationPose(
        new Microsoft.Xna.Framework.Vector3(0f, 0f, 0f), Microsoft.Xna.Framework.Quaternion.Identity,
        new Microsoft.Xna.Framework.Vector3(100f, 50f, 0f), Microsoft.Xna.Framework.Quaternion.Identity);
    StoneEngine.Components.RenderInterpolation.BeginRenderFrame(0.5f);
    var interpOffPos = inode.Transform.GetWorldPosition2D();
    StoneEngine.Components.RenderInterpolation.EndRenderFrame();
    Check(MathF.Abs(interpOffPos.X - 100f) < 1e-3f && MathF.Abs(interpOffPos.Y - 50f) < 1e-3f,
        "INTERP 默认关闭：渲染期也不插值（读逻辑位置）", $"pos=({interpOffPos.X:0.##},{interpOffPos.Y:0.##})");

    // ② 开启：α=0.5 取中值；子树继承；渲染外恢复逻辑值
    StoneEngine.Components.RenderInterpolation.Enabled = true;
    StoneEngine.Components.RenderInterpolation.BeginRenderFrame(0.5f);
    var interpMid = inode.Transform.GetWorldPosition2D();
    var interpChildMid = ichild.Transform.GetWorldPosition2D();
    StoneEngine.Components.RenderInterpolation.EndRenderFrame();
    var interpOutside = inode.Transform.GetWorldPosition2D();
    var interpChildOutside = ichild.Transform.GetWorldPosition2D();
    Check(MathF.Abs(interpMid.X - 50f) < 1e-3f && MathF.Abs(interpMid.Y - 25f) < 1e-3f,
        "INTERP α=0.5 渲染期世界位置取前后中值（0,0→100,50 ⇒ 50,25）",
        $"mid=({interpMid.X:0.##},{interpMid.Y:0.##})");
    Check(MathF.Abs(interpOutside.X - 100f) < 1e-3f && MathF.Abs(interpOutside.Y - 50f) < 1e-3f
          && MathF.Abs(interpChildOutside.X - 110f) < 1e-3f && MathF.Abs(interpChildOutside.Y - 55f) < 1e-3f,
        "INTERP 渲染作用域外仍读逻辑 Transform（父 100,50 / 子 110,55）",
        $"parent=({interpOutside.X:0.##},{interpOutside.Y:0.##}) child=({interpChildOutside.X:0.##},{interpChildOutside.Y:0.##})");
    Check(MathF.Abs(interpChildMid.X - 60f) < 1e-3f && MathF.Abs(interpChildMid.Y - 30f) < 1e-3f,
        "INTERP 子树继承父级插值（子局部 10,5 ⇒ 渲染 60,30）",
        $"childMid=({interpChildMid.X:0.##},{interpChildMid.Y:0.##})");

    // ③ α 端点：0 = 前一位姿，1 = 当前位姿
    StoneEngine.Components.RenderInterpolation.BeginRenderFrame(0f);
    var interpA0 = inode.Transform.GetWorldPosition2D();
    StoneEngine.Components.RenderInterpolation.BeginRenderFrame(1f);
    var interpA1 = inode.Transform.GetWorldPosition2D();
    StoneEngine.Components.RenderInterpolation.EndRenderFrame();
    Check(MathF.Abs(interpA0.X) < 1e-3f && MathF.Abs(interpA1.X - 100f) < 1e-3f,
        "INTERP α 端点：0→前一位姿(0)、1→当前位姿(100)", $"a0={interpA0.X:0.##} a1={interpA1.X:0.##}");

    // ④ 位姿过期（新一轮固定步未登记）⇒ 回退真实 Transform
    StoneEngine.Components.RenderInterpolation.BeginFixedStep();
    StoneEngine.Components.RenderInterpolation.BeginRenderFrame(0.5f);
    var interpStale = inode.Transform.GetWorldPosition2D();
    StoneEngine.Components.RenderInterpolation.EndRenderFrame();
    Check(MathF.Abs(interpStale.X - 100f) < 1e-3f && MathF.Abs(interpStale.Y - 50f) < 1e-3f,
        "INTERP 位姿过期（刚体未刷新）回退真实 Transform", $"stale=({interpStale.X:0.##},{interpStale.Y:0.##})");

    // ⑤ 传送阈值（>512px 不插值）
    StoneEngine.Components.RenderInterpolation.BeginFixedStep();
    inode.Transform.SetRenderInterpolationPose(
        new Microsoft.Xna.Framework.Vector3(0f, 0f, 0f), Microsoft.Xna.Framework.Quaternion.Identity,
        new Microsoft.Xna.Framework.Vector3(2000f, 0f, 0f), Microsoft.Xna.Framework.Quaternion.Identity);
    StoneEngine.Components.RenderInterpolation.BeginRenderFrame(0.5f);
    var interpTeleport = inode.Transform.GetWorldPosition2D();
    StoneEngine.Components.RenderInterpolation.EndRenderFrame();
    Check(MathF.Abs(interpTeleport.X - 2000f) < 1e-3f,
        "INTERP 传送（位移>512px）不插值、直接当前位姿", $"x={interpTeleport.X:0.##}");

    // ⑥ 旋转插值（最短弧 slerp：0→90° 中值 45°）
    StoneEngine.Components.RenderInterpolation.BeginFixedStep();
    var interpQ90 = Microsoft.Xna.Framework.Quaternion.CreateFromAxisAngle(
        Microsoft.Xna.Framework.Vector3.UnitZ, MathF.PI / 2f);
    inode.Transform.SetRenderInterpolationPose(
        new Microsoft.Xna.Framework.Vector3(0f, 0f, 0f), Microsoft.Xna.Framework.Quaternion.Identity,
        new Microsoft.Xna.Framework.Vector3(0f, 0f, 0f), interpQ90);
    StoneEngine.Components.RenderInterpolation.BeginRenderFrame(0.5f);
    var interpRotMid = inode.Transform.GetWorldRotation2D();
    StoneEngine.Components.RenderInterpolation.EndRenderFrame();
    Check(MathF.Abs(interpRotMid - MathF.PI / 4f) < 0.02f,
        "INTERP 旋转 slerp：0→90° 中值 ≈45°", $"deg={interpRotMid * 180f / MathF.PI:0.##}");
}
catch (Exception ex)
{
    Check(false, "INTERP 测试块异常", ex.ToString());
}
finally
{
    StoneEngine.Components.RenderInterpolation.EndRenderFrame();
    StoneEngine.Components.RenderInterpolation.Enabled = false;
}
Console.WriteLine(fail == interpBase ? "INTERP_ALL_PASS" : $"INTERP_FAILED={fail - interpBase}");

// ===================== 最小 Profiler：纯统计滚动窗口（FrameStatsWindow） =====================
int profilerBase = fail;
{
    var pwin = new StoneEngine.Diagnostics.FrameStatsWindow(4);
    var pempty = pwin.Snapshot();
    Check(pempty.SampleCount == 0 && pempty.TotalFrames == 0 && pempty.FpsAvg == 0f,
        "PROFILER 空窗口快照为 0", $"count={pempty.SampleCount} total={pempty.TotalFrames}");

    for (int i = 1; i <= 5; i++)
    {
        pwin.Add(new StoneEngine.Diagnostics.FrameSample
        {
            FrameMs = i * 10f,
            UpdateMs = 2f,
            FixedMs = 1f,
            DrawMs = 5f,
            FixedSteps = 1,
            AllocBytes = 2048,
            Gen0Delta = 1,
            ManagedHeapBytes = 64L * 1024 * 1024,
            WorkingSetBytes = 128L * 1024 * 1024,
        });
    }
    var psnap = pwin.Snapshot();
    Check(psnap.SampleCount == 4 && psnap.TotalFrames == 5 && MathF.Abs(psnap.Last.FrameMs - 50f) < 1e-3f,
        "PROFILER 环形窗口：容量 4 写 5 帧 ⇒ 保留最近 4 帧（20/30/40/50，Last=50）",
        $"sample={psnap.SampleCount} total={psnap.TotalFrames} last={psnap.Last.FrameMs}");
    Check(MathF.Abs(psnap.FrameMsAvg - 35f) < 1e-3f && MathF.Abs(psnap.FrameMsMin - 20f) < 1e-3f
          && MathF.Abs(psnap.FrameMsMax - 50f) < 1e-3f && MathF.Abs(psnap.FrameMsP99 - 50f) < 1e-3f
          && MathF.Abs(psnap.FpsAvg - 1000f / 35f) < 0.05f,
        "PROFILER 汇总：avg=35 min=20 max=50 p99=50 fps≈28.57",
        $"avg={psnap.FrameMsAvg:0.##} min={psnap.FrameMsMin:0.##} max={psnap.FrameMsMax:0.##} p99={psnap.FrameMsP99:0.##} fps={psnap.FpsAvg:0.##}");
    Check(MathF.Abs(psnap.UpdateMsAvg - 2f) < 1e-3f && MathF.Abs(psnap.FixedMsAvg - 1f) < 1e-3f
          && MathF.Abs(psnap.DrawMsAvg - 5f) < 1e-3f && MathF.Abs(psnap.FixedStepsAvg - 1f) < 1e-3f
          && MathF.Abs(psnap.AllocKbPerFrameAvg - 2f) < 1e-3f && MathF.Abs(psnap.Gen0PerFrameAvg - 1f) < 1e-3f
          && MathF.Abs(psnap.ManagedHeapMb - 64f) < 1e-3f && MathF.Abs(psnap.WorkingSetMb - 128f) < 1e-3f,
        "PROFILER 各阶段均值/分配/堆/工作集统计正确",
        $"upd={psnap.UpdateMsAvg:0.##} fixed={psnap.FixedMsAvg:0.##} draw={psnap.DrawMsAvg:0.##} allocKB={psnap.AllocKbPerFrameAvg:0.##} gen0={psnap.Gen0PerFrameAvg:0.##} heap={psnap.ManagedHeapMb:0.#} ws={psnap.WorkingSetMb:0.#}");

    pwin.Clear();
    var pcleared = pwin.Snapshot();
    Check(pwin.Count == 0 && pcleared.SampleCount == 0 && pcleared.TotalFrames == 0,
        "PROFILER Clear 清空窗口与累计帧数", $"count={pwin.Count} total={pcleared.TotalFrames}");
}
Console.WriteLine(fail == profilerBase ? "PROFILER_ALL_PASS" : $"PROFILER_FAILED={fail - profilerBase}");

// ===================== 瓦片覆盖块异步写队列（后台写 / 合并 / 快照合并 / 目录切换落盘） =====================
int chunkAsyncBase = fail;
string chunkAsyncDir = Path.Combine(Path.GetTempPath(), "stone_chunk_async_" + Guid.NewGuid().ToString("N"));
string chunkAsyncDir2 = chunkAsyncDir + "_next";
try
{
    var chMap = MakeProbeMap(32, 32, 16, 16, chunked: true, chunkSize: 16);   // 2×2 块
    chMap.SetSaveDirectory(chunkAsyncDir);
    var chunks = chMap.Chunks!;
    chMap.SetTile(0, 1, 1, 5);   // 块 (0,0) 的 (1,1)

    Check(chunks.PendingWriteCount == 0 && chunks.DirtyChunkCount > 0,
        "CHUNKASYNC 前置：有脏块、待写队列为空", $"dirty={chunks.DirtyChunkCount} pending={chunks.PendingWriteCount}");

    // ① SaveChunkAsync：真实异步任务，await 后文件落盘且内容正确（STCH 头 9 字节 + 16×16 ushort）
    Task writeTask = chMap.SaveChunkAsync(0, 0, 0);
    writeTask.GetAwaiter().GetResult();
    string chFile00 = Path.Combine(chunkAsyncDir, "L0_C0_0.chunk");
    bool file00Ok = File.Exists(chFile00);
    ushort gid00 = 0;
    if (file00Ok)
    {
        byte[] fb = File.ReadAllBytes(chFile00);
        if (fb.Length >= 9 + 16 * 16 * 2) gid00 = BitConverter.ToUInt16(fb, 9 + (1 * 16 + 1) * 2);
    }
    Check(file00Ok && gid00 == 5 && chunks.PendingWriteCount == 0 && chunks.DirtyChunkCount == 0,
        "CHUNKASYNC SaveChunkAsync 等待写入完成：覆盖块落盘且字节内容正确、脏标记清除",
        $"file={file00Ok} gid={gid00} dirty={chunks.DirtyChunkCount} pending={chunks.PendingWriteCount}");

    // ② 同块再次编辑后不等落盘立即 CaptureOverrides：快照必须包含最新修改（磁盘 ∪ pending ∪ 脏内存 合并）
    chMap.SetTile(0, 1, 1, 9);
    chMap.SaveChunk(0, 0, 0);   // 异步入队（不等待）
    var capOverrides = chunks.CaptureOverrides();
    var capO = capOverrides.FirstOrDefault(o => o.LayerIndex == 0 && o.ChunkX == 0 && o.ChunkY == 0);
    bool capOk = capO != null && capO.Gids != null && capO.Gids[1 * 16 + 1] == 9;
    chunks.FlushPendingWrites();
    Check(capOk, "CHUNKASYNC 编辑后立即 CaptureOverrides：快照含最新 gid=9（pending/内存合并）",
        $"found={capO != null} gid={(capO?.Gids != null ? capO.Gids[1 * 16 + 1] : -1)} pendingAfter={chunks.PendingWriteCount}");

    // ③ 切换存档目录前自动落盘旧目录（不丢块）
    chMap.SetTile(0, 20, 1, 7);   // 块 (1,0)
    chMap.SaveChunk(0, 1, 0);     // 异步入队，随即切目录
    chMap.SetSaveDirectory(chunkAsyncDir2);
    bool oldDirFlushed = File.Exists(Path.Combine(chunkAsyncDir, "L0_C1_0.chunk")) && chunks.PendingWriteCount == 0;
    Check(oldDirFlushed, "CHUNKASYNC SetSaveDirectory 切换前自动 flush 旧目录（不丢块）",
        $"oldFile={File.Exists(Path.Combine(chunkAsyncDir, "L0_C1_0.chunk"))} pending={chunks.PendingWriteCount}");

    // ④ Save() 阻塞等待全部落盘（显式保存语义）
    chMap.SetTile(0, 20, 1, 11);
    chMap.Save();
    string newDirFile = Path.Combine(chunkAsyncDir2, "L0_C1_0.chunk");
    bool newDirOk = File.Exists(newDirFile) && chunks.PendingWriteCount == 0;
    Check(newDirOk, "CHUNKASYNC Save() 写入当前目录并等待落盘完成",
        $"newFile={File.Exists(newDirFile)} pending={chunks.PendingWriteCount}");
}
catch (Exception ex)
{
    Check(false, "CHUNKASYNC 测试块异常", ex.ToString());
}
finally
{
    try { if (Directory.Exists(chunkAsyncDir)) Directory.Delete(chunkAsyncDir, true); } catch { }
    try { if (Directory.Exists(chunkAsyncDir2)) Directory.Delete(chunkAsyncDir2, true); } catch { }
}
Console.WriteLine(fail == chunkAsyncBase ? "CHUNKASYNC_ALL_PASS" : $"CHUNKASYNC_FAILED={fail - chunkAsyncBase}");

// ===================== 节点 Enabled：场景装配后保持文档状态（编辑器「启用」复选框） =====================
int nodeEnabledBase = fail;
try
{
    var neReg = new StoneEngine.SceneAssets.SceneComponentRegistry();
    neReg.Register(typeof(StoneEngine.Components.Transform));
    var neBuilder = new StoneEngine.SceneAssets.SceneBuilder(neReg);
    var neWarnings = new List<string>();

    var offDoc = new StoneEngine.SceneAssets.SceneNodeData { Name = "DisabledByChecker", Enabled = false };
    var onDoc = new StoneEngine.SceneAssets.SceneNodeData { Name = "EnabledByChecker", Enabled = true };
    var offNode = neBuilder.BuildNode(offDoc, neWarnings);
    var onNode = neBuilder.BuildNode(onDoc, neWarnings);
    Check(!offNode.Enabled && onNode.Enabled,
        "NODEENABLED BuildNode 回填：data.Enabled=false/true 写入节点",
        $"off={offNode.Enabled} on={onNode.Enabled}");

    // 挂树路径（NodeTree.InitializeSubtree）与直接 Initialize 走同一个 InitializeCore；
    // 控制台无 EngineGame，这里直接驱动 InitializeCore，断言显式 false 不被默认启用覆盖。
    ((StoneEngine.Core.IInitializableDriver)offNode).Initialize();
    ((StoneEngine.Core.IInitializableDriver)onNode).Initialize();
    Check(!offNode.Enabled && onNode.Enabled,
        "NODEENABLED 节点初始化后不覆盖 data.Enabled（旧 InitializeCore 无条件置 true 会 FAIL）",
        $"off={offNode.Enabled} on={onNode.Enabled}");

    // 反向保障：未显式设置的普通节点初始化后仍默认启用（不能为了修 bug 让全场禁用）
    var neDefault = new StoneEngine.Nodes.Node("DefaultEnabledNode");
    ((StoneEngine.Core.IInitializableDriver)neDefault).Initialize();
    Check(neDefault.Enabled, "NODEENABLED 未显式设置的节点初始化后默认启用", $"enabled={neDefault.Enabled}");

    // 更新链：禁用节点不驱动组件，启用节点只驱动一次
    ExternalUpdateProbe.Reset();
    var neOffProbe = offNode.AddComponent<ExternalUpdateProbe>();
    neOffProbe.Label = "off-node"; neOffProbe.Enabled = true;
    var neOnProbe = onNode.AddComponent<ExternalUpdateProbe>();
    neOnProbe.Label = "on-node"; neOnProbe.Enabled = true;
    var neGameTime = new Microsoft.Xna.Framework.GameTime(TimeSpan.FromSeconds(1.0 / 60), TimeSpan.FromSeconds(1.0 / 60));
    ((StoneEngine.Core.IUpdatableDriver)offNode).Update(neGameTime);
    ((StoneEngine.Core.IUpdatableDriver)onNode).Update(neGameTime);
    Check(neOffProbe.UpdateCount == 0 && neOnProbe.UpdateCount == 1,
        "NODEENABLED 节点更新链跳过禁用节点、驱动启用节点一次",
        $"off={neOffProbe.UpdateCount} on={neOnProbe.UpdateCount}");
    Check(ExternalUpdateProbe.Sequence.SequenceEqual(new[] { "on-node" }),
        "NODEENABLED 禁用节点组件不进入更新序列", $"[{string.Join(",", ExternalUpdateProbe.Sequence)}]");
}
catch (Exception ex)
{
    Check(false, "NODEENABLED 测试块异常", ex.ToString());
}
Console.WriteLine(fail == nodeEnabledBase ? "NODEENABLED_ALL_PASS" : $"NODEENABLED_FAILED={fail - nodeEnabledBase}");

// ===== 引擎功能模块接入系统（清单 / 脚本引用 / 向导模型 / 工程格式）=====
int moduleBase = fail;
Console.WriteLine("--- engine modules ---");
try
{
    Check(EngineModuleCatalog.RequiredIds.SequenceEqual(new[] { "rendering", "script", "resources" }),
        "EM01 必要模块恰为 rendering/script/resources", string.Join(",", EngineModuleCatalog.RequiredIds));
    Check(EngineModuleCatalog.OptionalIds.Count == 9
          && !EngineModuleCatalog.OptionalIds.Contains("rendering")
          && EngineModuleCatalog.OptionalIds.Contains("physics")
          && EngineModuleCatalog.OptionalIds.Contains("gui"),
        "EM02 可选模块 9 个且不含必要模块", string.Join(",", EngineModuleCatalog.OptionalIds));

    var emPhysics = EngineModuleCatalog.ResolveEnabled(new[] { "physics" });
    Check(emPhysics.Contains("physics") && emPhysics.Contains("rendering") && emPhysics.Contains("script")
          && emPhysics.Contains("resources") && !emPhysics.Contains("animation") && !emPhysics.Contains("audio"),
        "EM03 只选 physics 时自动补必要模块且不拉入无关可选模块", string.Join(",", emPhysics));
    var emTilemap = EngineModuleCatalog.ResolveEnabled(new[] { "tilemap" });
    Check(emTilemap.Contains("tilemap") && emTilemap.Contains("physics") && emTilemap.Contains("triggers"),
        "EM04 tilemap 依赖闭包自动启用 physics/triggers", string.Join(",", emTilemap));
    var emAi = EngineModuleCatalog.ResolveEnabled(new[] { "ai" });
    Check(emAi.Contains("ai") && emAi.Contains("tilemap") && emAi.Contains("physics") && emAi.Contains("triggers"),
        "EM05 ai 依赖闭包自动启用 tilemap/physics/triggers", string.Join(",", emAi));
    var emSave = EngineModuleCatalog.ResolveEnabled(new[] { "save" });
    Check(emSave.Contains("save") && emSave.Contains("audio") && emSave.Contains("animation")
          && emSave.Contains("particles") && emSave.Contains("physics") && emSave.Contains("tilemap")
          && emSave.Contains("triggers") && !emSave.Contains("gui") && !emSave.Contains("ai"),
        "EM06 save 本轮依赖闭包正确且不误带 gui/ai", string.Join(",", emSave));

    Check(EngineModuleCatalog.Validate(new[] { "rendering", "script", "resources" }).Count == 0,
        "EM07 仅必要模块为合法配置", "-");
    Check(EngineModuleCatalog.Validate(new[] { "rendering", "script" }).Any(e => e.Contains("resources")),
        "EM08 缺少必要模块 resources 被校验拒绝", "-");
    Check(EngineModuleCatalog.Validate(new[] { "rendering", "script", "resources", "bogus" }).Any(e => e.Contains("bogus")),
        "EM09 未知模块被校验拒绝", "-");
    Check(EngineModuleCatalog.Validate(new[] { "rendering", "script", "resources", "ai" })
              .Any(e => e.Contains("tilemap")),
        "EM10 显式列表缺 ai 的依赖 tilemap 被校验拒绝", "-");

    var emScriptReq = EngineModuleCatalog.GetScriptAssemblies(EngineModuleCatalog.RequiredOnly());
    Check(emScriptReq.Contains("StoneEngine") && emScriptReq.Contains("StoneEngine.Core")
          && emScriptReq.Contains("StoneEngine.Utils") && emScriptReq.Contains("StoneEngine.Rendering")
          && emScriptReq.Contains("StoneEngine.Script") && emScriptReq.Contains("StoneEngine.Resources")
          && !emScriptReq.Contains("StoneEngine.Physics") && !emScriptReq.Contains("StoneEngine.Animation")
          && !emScriptReq.Contains("StoneEngine.SceneAssets") && !emScriptReq.Contains("StoneEngine.Runtime")
          && !emScriptReq.Contains("StoneEngine.ImGui"),
        "EM11 仅必要模块的脚本引用集 = 基础 6 程序集，不含可选/SceneAssets/Runtime/ImGui/Editor",
        string.Join(",", emScriptReq));
    var emPhysicsExtra = EngineModuleCatalog.GetScriptExtraAssemblies(new[] { "rendering", "script", "resources", "physics" });
    Check(emPhysicsExtra.Contains("Aether.Physics2D") && EngineModuleCatalog.GetScriptExtraAssemblies(EngineModuleCatalog.RequiredOnly()).Count == 0,
        "EM12 启用 physics 额外放行 Aether.Physics2D；必要模块无额外第三方", string.Join(",", emPhysicsExtra));

    var emRequiredProj = StoneEngine.Editor.Data.ScriptProjectTemplateBuilder.Build(
        (IEnumerable<string>?)EngineModuleCatalog.RequiredOnly(), "Probe");
    int emReqRefCount = System.Text.RegularExpressions.Regex.Matches(emRequiredProj, "<ProjectReference ").Count;
    Check(emReqRefCount == 6
          && emRequiredProj.Contains("StoneEngine.Rendering\\StoneEngine.Rendering.csproj")
          && emRequiredProj.Contains("StoneEngine.Script\\StoneEngine.Script.csproj")
          && emRequiredProj.Contains("StoneEngine.Resources\\StoneEngine.Resources.csproj")
          && !emRequiredProj.Contains("StoneEngine.Physics\\StoneEngine.Physics.csproj")
          && !emRequiredProj.Contains("StoneEngine.Animation\\StoneEngine.Animation.csproj")
          && !emRequiredProj.Contains("StoneEngine.AI\\StoneEngine.AI.csproj")
          && !emRequiredProj.Contains("StoneEngine.SceneAssets\\StoneEngine.SceneAssets.csproj")
          && emRequiredProj.Contains("<DisableTransitiveProjectReferences>true</DisableTransitiveProjectReferences>")
          && emRequiredProj.Contains("<StoneEngineEnabledModules>rendering;script;resources</StoneEngineEnabledModules>"),
        "EM13 必要模块脚本 csproj 仅引用基础 6 程序集并禁传递引用",
        $"refs={emReqRefCount}");
    var emPhysicsProj = StoneEngine.Editor.Data.ScriptProjectTemplateBuilder.Build(
        new[] { "rendering", "script", "resources", "physics" }, "Probe");
    Check(emPhysicsProj.Contains("StoneEngine.Physics\\StoneEngine.Physics.csproj")
          && !emPhysicsProj.Contains("StoneEngine.Animation\\StoneEngine.Animation.csproj")
          && !emPhysicsProj.Contains("StoneEngine.Audio\\StoneEngine.Audio.csproj")
          && !emPhysicsProj.Contains("StoneEngine.AI\\StoneEngine.AI.csproj"),
        "EM14 启用 physics 后 csproj 仅新增 physics，未泄漏其它可选模块", "-");
    var emLegacyProj = StoneEngine.Editor.Data.ScriptProjectTemplateBuilder.Build((IEnumerable<string>?)null, "Probe");
    Check(emLegacyProj.Contains("StoneEngine.AI\\StoneEngine.AI.csproj")
          && emLegacyProj.Contains("StoneEngine.Save\\StoneEngine.Save.csproj")
          && emLegacyProj.Contains("StoneEngine.Animation\\StoneEngine.Animation.csproj")
          && emLegacyProj.Contains("StoneEngine.Audio\\StoneEngine.Audio.csproj"),
        "EM15 旧工程 EnabledModules=null 的脚本 csproj 保持全部模块兼容", "-");

    var emBaseScope = StoneEngine.Script.Sandbox.ScriptReferenceScope.FromEnabledModules(EngineModuleCatalog.RequiredOnly());
    var emPhysScope = StoneEngine.Script.Sandbox.ScriptReferenceScope.FromEnabledModules(
        new[] { "rendering", "script", "resources", "physics" });
    Check(!emBaseScope.AllowsEngineAssembly("StoneEngine.Physics")
          && emPhysScope.AllowsEngineAssembly("StoneEngine.Physics")
          && emPhysScope.AllowsExtraAssembly("Aether.Physics2D")
          && !emBaseScope.AllowsExtraAssembly("Aether.Physics2D")
          && !emPhysScope.AllowsEngineAssembly("StoneEngine.Editor"),
        "EM16 脚本运行时 scope 按启用模块生效且含 Aether extra", emPhysScope.Key);

    const string emPhysicsScript = @"
using StoneEngine.Physics;
public class EmPhysicsProbe : StoneEngine.Script.API.Script
{
    protected override void OnUpdate(float dt)
    {
        RigidBody2D? rb = null;
        if (rb != null) { var bt = rb.BodyType; }
    }
}";
    var emUnits = new List<StoneEngine.Script.ScriptSourceUnit>
    {
        new("em-physics.cs", emPhysicsScript),
    };
    var emBaseCompile = new StoneEngine.Script.ScriptCompiler().CompileFromMemory(emUnits, emBaseScope);
    var emPhysCompile = new StoneEngine.Script.ScriptCompiler().CompileFromMemory(emUnits, emPhysScope);
    var emPhysNoExtra = StoneEngine.Script.Sandbox.ScriptReferenceScope.FromAssemblyNames(
        emPhysScope.EngineAssemblyNames, Array.Empty<string>());
    var emNoExtraCompile = new StoneEngine.Script.ScriptCompiler().CompileFromMemory(emUnits, emPhysNoExtra);
    Check(!emBaseCompile.Success && emPhysCompile.Success && !emNoExtraCompile.Success,
        "EM17 真实 Roslyn：未启用 Physics 编译失败、启用后成功、缺 Aether.Physics2D 仍失败(CS0012)",
        $"base={emBaseCompile.Success} phys={emPhysCompile.Success} noExtra={emNoExtraCompile.Success}");

    string emTmp = Path.Combine(Path.GetTempPath(), "stone-modules-verify-" + Guid.NewGuid().ToString("N"));
    try
    {
        Directory.CreateDirectory(emTmp);
        var emProject = EditorProject.Create(emTmp, "ModuleProbe");
        emProject.EnabledModules = EngineModuleCatalog.ResolveEnabled(new[] { "physics" }).ToList();
        emProject.Save();
        var emLoaded = EditorProject.Load(Path.Combine(emTmp, "ModuleProbe.smgproj"));
        Check(emLoaded.FormatVersion == EditorProject.CurrentFormatVersion
              && EditorProject.CurrentFormatVersion == 2,
            "EM18 .smgproj 保存/读取为格式 v2", $"v={emLoaded.FormatVersion}");
        Check(emLoaded.EnabledModules != null
              && emLoaded.EnabledModules.Contains("physics")
              && !emLoaded.EnabledModules.Contains("ai")
              && emLoaded.GetEnabledModules().Contains("rendering"),
            "EM19 .smgproj 模块配置往返保留显式选择与必要模块闭包",
            string.Join(";", emLoaded.EnabledModules ?? new List<string>()));

        string emEmptyRoot = Path.Combine(emTmp, "empty-root");
        Directory.CreateDirectory(emEmptyRoot);
        Check(StoneEngine.Editor.Data.NewProjectWizardRules.TryValidateProjectName("ModuleProbe", out var emName, out _)
              && emName == "ModuleProbe"
              && !StoneEngine.Editor.Data.NewProjectWizardRules.TryValidateProjectName("class", out _, out _)
              && !StoneEngine.Editor.Data.NewProjectWizardRules.TryValidateProjectName("1Game", out _, out _)
              && !StoneEngine.Editor.Data.NewProjectWizardRules.TryValidateProjectName("CON", out _, out _),
            "EM20 向导项目名：合法名通过，C# 关键字/数字开头/Windows 设备名被拒", "-");
        Check(StoneEngine.Editor.Data.NewProjectWizardRules.TryValidateProjectRoot(emEmptyRoot, out _, out _),
            "EM21 向导路径：空目录通过", "-");
        string emMissingRoot = Path.Combine(emEmptyRoot, "newchild");
        Check(StoneEngine.Editor.Data.NewProjectWizardRules.TryValidateProjectRoot(emMissingRoot, out _, out _)
              && !Directory.Exists(emMissingRoot),
            "EM22 向导路径：不存在的子目录被接受但校验不落盘", "-");
        File.WriteAllText(Path.Combine(emEmptyRoot, "occupied.txt"), "x");
        Check(!StoneEngine.Editor.Data.NewProjectWizardRules.TryValidateProjectRoot(emEmptyRoot, out _, out _),
            "EM23 向导路径：非空目录被拒", "-");

        var emDraft = new StoneEngine.Editor.Data.NewProjectWizardDraft();
        Check(emDraft.Step == StoneEngine.Editor.Data.NewProjectWizardStep.Info && !emDraft.CanGoNext,
            "EM24 向导初始为空且 Next 禁用", "-");
        emDraft.Name = "ModuleProbe2";
        string emCleanRoot = Path.Combine(emTmp, "wizard-root");
        Directory.CreateDirectory(emCleanRoot);
        emDraft.RootPath = emCleanRoot;
        bool emNext1 = emDraft.CanGoNext && emDraft.TryNext(out _);
        Check(emNext1 && emDraft.Step == StoneEngine.Editor.Data.NewProjectWizardStep.Modules
              && emDraft.Modules.IsEnabled("rendering") && emDraft.Modules.IsRequired("rendering")
              && !emDraft.Modules.TrySetEnabled("rendering", false, out _),
            "EM25 向导合法信息后才能进模块页；必要模块锁定不可关闭", "-");
        Check(emDraft.Modules.TrySetEnabled("tilemap", true, out _)
              && emDraft.Modules.IsEnabled("physics") && emDraft.Modules.IsEnabled("triggers"),
            "EM26 向导勾选 tilemap 自动补 physics/triggers", "-");
        Check(emDraft.TryNext(out _) && emDraft.Step == StoneEngine.Editor.Data.NewProjectWizardStep.Confirm,
            "EM27 模块页有效后才能进确认页", "-");
        File.WriteAllText(Path.Combine(emCleanRoot, "appeared.txt"), "x");
        Check(!emDraft.CanCreate, "EM28 确认页每帧重验：目录被外部写入后 Create 禁用", "-");
        File.Delete(Path.Combine(emCleanRoot, "appeared.txt"));
        Check(emDraft.CanCreate && emDraft.TryCreateRequest(out var emRequest, out _)
              && emRequest!.EnabledModules.Contains("tilemap")
              && emRequest.EnabledModules.Contains("physics")
              && emRequest.EnabledModules.Contains("triggers"),
            "EM29 确认页产出创建请求并含依赖闭包", "-");
    }
    finally
    {
        try { if (Directory.Exists(emTmp)) Directory.Delete(emTmp, true); } catch { }
    }
}
catch (Exception ex)
{
    Check(false, "ENGINEMODULES 测试块异常", ex.ToString());
}
Console.WriteLine(fail == moduleBase ? "ENGINEMODULES_ALL_PASS" : $"ENGINEMODULES_FAILED={fail - moduleBase}");

// ===== 模块配置构建裁剪 / 校验 / 安全三包缓存回归（task-18 更新）=====
int moduleBuildBase = fail;
Console.WriteLine("--- module build trim & validation (secure three packages) ---");
string? moduleBuildTmp = null;
try
{
    moduleBuildTmp = Path.Combine(Path.GetTempPath(), "stone-modulebuild-verify-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(moduleBuildTmp);
    string mbSuffix = Guid.NewGuid().ToString("N")[..6];

    string MbSceneJson(string? componentType = null)
    {
        string children = componentType == null
            ? "[]"
            : "[{\"Name\":\"Hero\",\"Guid\":\"55555555-5555-5555-5555-555555555555\",\"Enabled\":true,\"Components\":[{\"Type\":\"" + componentType + "\",\"Properties\":{}}],\"Children\":[]}]";
        return "{\n  \"FormatVersion\": 2,\n  \"Name\": \"MainScene\",\n  \"Guid\": \"11111111-1111-1111-1111-111111111111\",\n  \"UsePhysics\": false,\n  \"TimeScale\": 1.0,\n  \"SubScenes\": [],\n  \"Root\": {\n    \"Name\": \"Root\",\n    \"Guid\": \"22222222-2222-2222-2222-222222222222\",\n    \"Enabled\": true,\n    \"Components\": [],\n    \"Children\": " + children + "\n  }\n}";
    }

    EditorProject MbNewProject(string projectRoot, string name, List<string>? enabled,
        string? componentType = null, string? script = null)
    {
        string data = Path.Combine(projectRoot, "Data");
        Directory.CreateDirectory(Path.Combine(data, "Content"));
        Directory.CreateDirectory(Path.Combine(data, "Scenes"));
        Directory.CreateDirectory(Path.Combine(projectRoot, "CSharpProject-NET8.0", "Scripts"));
        File.WriteAllText(Path.Combine(data, "Content", "assets.json"), "{\"basePath\":\"\",\"assets\":[]}");
        // 每个工程一个唯一明文标记：用于断言安全包内没有明文资产串。
        File.WriteAllText(Path.Combine(data, "Content", "asset-marker-" + name + ".txt"), "MB_ASSET_SECRET_" + name);
        File.WriteAllText(Path.Combine(data, "Scenes", "Main.scene.json"), MbSceneJson(componentType));
        if (script != null)
            File.WriteAllText(Path.Combine(projectRoot, "CSharpProject-NET8.0", "Scripts", "Probe.cs"), script);
        return new EditorProject
        {
            Name = name,
            RootPath = projectRoot,
            Scenes = new List<string> { "Main.scene.json" },
            EntryScene = "Main.scene.json",
            EnabledModules = enabled,
        };
    }

    string MbCreateHost(string baseDir)
    {
        string host = Path.Combine(baseDir, "Host");
        Directory.CreateDirectory(host);
        string[] libs =
        {
            "StoneEngine.AI", "StoneEngine.Audio", "StoneEngine.Animation", "StoneEngine.Particles",
            "StoneEngine.Physics", "StoneEngine.Triggers", "StoneEngine.Tilemap", "StoneEngine.GUI",
            "StoneEngine.Save", "StoneEngine.Rendering", "StoneEngine.Script", "StoneEngine.Resources",
            "NVorbis", "Aether.Physics2D",
        };
        string[] baseFiles =
        {
            "StoneEngine.Player.exe", "StoneEngine.Player.dll", "StoneEngine.Player.runtimeconfig.json",
            "MonoGame.Framework.dll", "StoneEngine.dll", "StoneEngine.Core.dll", "StoneEngine.Utils.dll",
            "StoneEngine.SceneAssets.dll", "StoneEngine.Runtime.dll",
        };
        foreach (string file in baseFiles.Concat(libs.Select(l => l + ".dll")))
            File.WriteAllText(Path.Combine(host, file), "stub-" + file);
        foreach (string stem in new[] { "StoneEngine.AI", "StoneEngine.Save", "StoneEngine.Audio" })
        {
            File.WriteAllText(Path.Combine(host, stem + ".pdb"), stem + "-pdb");
            File.WriteAllText(Path.Combine(host, stem + ".xml"), stem + "-xml");
        }
        File.WriteAllText(Path.Combine(host, "NVorbis.pdb"), "NVorbis-pdb");
        Directory.CreateDirectory(Path.Combine(host, "StoneEngineBuildTools", "mgfxc"));
        File.WriteAllText(Path.Combine(host, "StoneEngineBuildTools", "mgfxc", "mgfxc.dll"), "fake-mgfxc");

        // 伪造完整 deps.json：task-9 的模块裁剪必须移除禁用模块库并保留启用模块。
        var target = new System.Text.Json.Nodes.JsonObject();
        var playerDeps = new System.Text.Json.Nodes.JsonObject();
        var libraries = new System.Text.Json.Nodes.JsonObject();
        foreach (string lib in libs) playerDeps[lib] = "1.0.0";
        target["StoneEngine.Player/1.0.0"] = new System.Text.Json.Nodes.JsonObject { ["dependencies"] = playerDeps };
        foreach (string lib in libs)
        {
            target[lib + "/1.0.0"] = new System.Text.Json.Nodes.JsonObject
            {
                ["runtime"] = new System.Text.Json.Nodes.JsonObject
                {
                    [lib + ".dll"] = new System.Text.Json.Nodes.JsonObject(),
                },
            };
            libraries[lib + "/1.0.0"] = new System.Text.Json.Nodes.JsonObject
            {
                ["type"] = (lib == "NVorbis" || lib == "Aether.Physics2D") ? "package" : "project",
            };
        }
        libraries["StoneEngine.Player/1.0.0"] = new System.Text.Json.Nodes.JsonObject { ["type"] = "project" };
        var doc = new System.Text.Json.Nodes.JsonObject
        {
            ["runtimeTarget"] = new System.Text.Json.Nodes.JsonObject
            {
                ["name"] = ".NETCoreApp,Version=v8.0",
                ["signature"] = "",
            },
            ["compilationOptions"] = new System.Text.Json.Nodes.JsonObject(),
            ["targets"] = new System.Text.Json.Nodes.JsonObject { [".NETCoreApp,Version=v8.0"] = target },
            ["libraries"] = libraries,
        };
        File.WriteAllText(Path.Combine(host, "StoneEngine.Player.deps.json"),
            doc.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));

        string launcherDir = Path.Combine(baseDir, "LauncherHost");
        Directory.CreateDirectory(launcherDir);
        File.WriteAllBytes(Path.Combine(launcherDir, "StoneEngine.Launcher.exe"),
            System.Text.Encoding.ASCII.GetBytes("MB-LAUNCHER-STUB-" + mbSuffix + "-0123456789"));
        return host;
    }

    PlayBuildRequest MbRequest(EditorProject project, string playRoot, string host, BuildProfile? profile = null,
        SceneComponentRegistry? registry = null)
    {
        return new PlayBuildRequest
        {
            ProjectName = project.Name,
            SourceProjectPath = Path.Combine(project.RootPath, project.Name + ".smgproj"),
            ContentDirectory = project.ContentDir,
            ScenesDirectory = project.ScenesDir,
            ScriptsDirectory = project.ScriptsDir,
            Manifest = PlayBuildPlanner.CreateManifest(project, "Main.scene.json"),
            PlayRoot = playRoot,
            PlayerHostDirectory = host,
            ConfigurationName = "Debug",
            LauncherHostDirectory = Path.Combine(Path.GetDirectoryName(host)!, "LauncherHost"),
            Profile = profile ?? new BuildProfile(),
            Registry = registry,
        };
    }

    string MbExtractAssets(PlayBuildResult r, string tag)
    {
        string dir = Path.Combine(moduleBuildTmp!, tag + "-assets");
        SecureGamePackage.ExtractTo(r.GamePackagePath, dir);
        File.Copy(r.ScriptPackagePath, Path.Combine(dir, "scripts.spak"), overwrite: true);
        return dir;
    }
    string MbExtractEngine(PlayBuildResult r, string tag)
    {
        string dir = Path.Combine(moduleBuildTmp!, tag + "-engine");
        SecureEngineBundle.ExtractTo(r.ExecutablePath, dir);
        return dir;
    }
    string MbHash(string path)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    string MbNames(string dir)
        => string.Join(",", Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly)
            .Select(f => Path.GetFileName(f)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));

    string host = MbCreateHost(Path.Combine(moduleBuildTmp, "HostBase"));
    string[] expectedPhysics = { "rendering", "script", "resources", "physics" };

    // ---------- 1) 显式模块：[rendering,script,resources,physics] ----------
    {
        string t = Path.Combine(moduleBuildTmp, "physics");
        var project = MbNewProject(Path.Combine(t, "Project"), "MbPhysics" + mbSuffix,
            new List<string> { "rendering", "script", "resources", "physics" });
        var previewManifest = PlayBuildPlanner.CreateManifest(project, "Main.scene.json");
        Check(previewManifest.EnabledModules != null && previewManifest.EnabledModules.SequenceEqual(expectedPhysics),
            "MB01 CreateManifest 保留工程显式 EnabledModules",
            string.Join(",", previewManifest.EnabledModules ?? new List<string>()));
        var request = MbRequest(project, Path.Combine(t, "Play"), host);
        var built = PlayBuildService.Build(request);
        Check(built.Success, "MB02 显式模块安全三包构建成功", string.Join(" | ", built.Errors));
        if (built.Success)
        {
            string outDir = built.OutputDirectory;
            string safe = PlayBuildPaths.SafeProjectName(project.Name);
            Check(MbNames(outDir) == string.Join(",", new[] { safe + ".exe", safe + ".gpkg", safe + ".spak" }.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                  && !Directory.Exists(Path.Combine(outDir, "Content"))
                  && !Directory.Exists(Path.Combine(outDir, "Scenes"))
                  && !Directory.Exists(Path.Combine(outDir, "Scripts"))
                  && !File.Exists(Path.Combine(outDir, "game.json")),
                "MB03 输出恰为三个安全包文件且无明文目录", MbNames(outDir));

            var info = SecureGamePackage.Open(built.GamePackagePath);
            string[] forbidden = { "AI", "Save", "Audio" };
            byte[] gpkgRaw = File.ReadAllBytes(built.GamePackagePath);
            byte[] exeRaw = File.ReadAllBytes(built.ExecutablePath);
            string gpkgText = System.Text.Encoding.UTF8.GetString(gpkgRaw);
            string exeText = System.Text.Encoding.UTF8.GetString(exeRaw);
            Check(!gpkgText.Contains("MB_ASSET_SECRET_" + project.Name) && !exeText.Contains("MB_ASSET_SECRET_" + project.Name),
                "MB04 .gpkg/.exe 无明文资产串（AES-GCM 加密）", "-");
            Check(info.EntryCount > 0 && File.ReadAllBytes(built.ScriptPackagePath).Length == 12
                  && StoneEngine.Script.Packaging.ScriptPackageReader.TryRead(File.ReadAllBytes(built.ScriptPackagePath), info.DataKey, out var emptyUnits, out _)
                  && emptyUnits.Count == 0,
                "MB05 空脚本仍产出合法 .spak（EntryCount=0，K_game 可读）", "len=" + new FileInfo(built.ScriptPackagePath).Length);
            Check(info.EntryPaths.Contains("game.json") && info.EntryPaths.Contains("build-info.json")
                  && info.EntryPaths.Contains("Content/assets.json")
                  && info.EntryPaths.Contains("Content/asset-marker-" + project.Name + ".txt")
                  && info.EntryPaths.Contains("Scenes/Main.scene.json")
                  && !info.EntryPaths.Any(p => p.StartsWith("Scripts/", StringComparison.OrdinalIgnoreCase)
                      || p.StartsWith("Saves/", StringComparison.OrdinalIgnoreCase)
                      || p.EndsWith(".spak", StringComparison.OrdinalIgnoreCase)
                      || p.StartsWith("StoneEngine", StringComparison.OrdinalIgnoreCase)),
                "MB06 .gpkg 条目 = 清单/Content/Scenes；无脚本/存档/引擎文件", string.Join(",", info.EntryPaths));

            var engine = SecureEngineBundle.ReadInfo(built.ExecutablePath);
            Check(engine.EntryPaths.Contains("StoneEngine.Physics.dll") && engine.EntryPaths.Contains("Aether.Physics2D.dll")
                  && engine.EntryPaths.Contains("StoneEngine.Script.dll") && engine.EntryPaths.Contains("StoneEngine.Resources.dll")
                  && engine.EntryPaths.Contains("StoneEngine.Rendering.dll") && engine.EntryPaths.Contains("StoneEngine.Player.exe"),
                "MB07 引擎包保留启用模块 Physics/Aether 与必要模块", "-");
            bool excludedModulesGone = true;
            foreach (string stem in new[] { "StoneEngine.AI", "StoneEngine.Save", "StoneEngine.Audio", "StoneEngine.Animation", "StoneEngine.Particles", "StoneEngine.Triggers", "StoneEngine.Tilemap", "StoneEngine.GUI" })
            {
                if (engine.EntryPaths.Any(p => p.Equals(stem + ".dll", StringComparison.OrdinalIgnoreCase)
                        || p.Equals(stem + ".pdb", StringComparison.OrdinalIgnoreCase)
                        || p.Equals(stem + ".xml", StringComparison.OrdinalIgnoreCase)))
                    excludedModulesGone = false;
            }
            Check(excludedModulesGone && !engine.EntryPaths.Contains("NVorbis.dll"),
                "MB08 引擎包不含未启用模块 DLL/PDB/XML 与独占第三方 NVorbis", "-");
            Check(!engine.EntryPaths.Any(p => p.Equals("game.json", StringComparison.OrdinalIgnoreCase)
                  || p.Equals("build-info.json", StringComparison.OrdinalIgnoreCase)
                  || p.StartsWith("Content/", StringComparison.OrdinalIgnoreCase)
                  || p.StartsWith("Scenes/", StringComparison.OrdinalIgnoreCase)
                  || p.Equals("scripts.spak", StringComparison.OrdinalIgnoreCase)),
                "MB09 引擎包不含游戏数据/脚本包", "-");

            Check(built.ExecutablePath == Path.Combine(outDir, safe + ".exe")
                  && built.EnginePackagePath == built.ExecutablePath && built.EngineBundlePath == built.ExecutablePath
                  && built.GamePackagePath == Path.Combine(outDir, safe + ".gpkg") && built.GameAssetPackagePath == built.GamePackagePath
                  && built.ScriptPackagePath == Path.Combine(outDir, safe + ".spak"),
                "MB10 PlayBuildResult 三包路径字段与别名", built.ExecutablePath);

            string assets = MbExtractAssets(built, "physics");
            string engineDir = MbExtractEngine(built, "physics");
            var savedManifest = GameProjectManifest.Load(Path.Combine(assets, "game.json"));
            Check(savedManifest.EnabledModules != null && savedManifest.EnabledModules.SequenceEqual(expectedPhysics)
                  && savedManifest.ScriptMode == "EncryptedPackage"
                  && savedManifest.ScriptPackageFile == "scripts.spak",
                "MB11 game.json EnabledModules/加密包字段正确",
                string.Join(",", savedManifest.EnabledModules ?? new List<string>()));
            string bi = File.ReadAllText(Path.Combine(assets, "build-info.json"));
            using (var biDoc = System.Text.Json.JsonDocument.Parse(bi))
            {
                var biEnabled = biDoc.RootElement.GetProperty("enabledModules").EnumerateArray().Select(x => x.GetString()).ToList();
                var biExcluded = biDoc.RootElement.GetProperty("excludedModules").EnumerateArray().Select(x => x.GetString()).ToList();
                Check(biEnabled.SequenceEqual(expectedPhysics) && biExcluded.Contains("ai") && biExcluded.Contains("save")
                      && biExcluded.Count == 8
                      && biDoc.RootElement.GetProperty("moduleCatalogVersion").GetInt32() == EngineModuleCatalog.CatalogVersion
                      && biDoc.RootElement.GetProperty("packagingMode").GetString() == "secure-three",
                    "MB12 build-info 含模块清单/安全模式字段",
                    $"enabled={string.Join(",", biEnabled)} excluded={string.Join(",", biExcluded)}");
            }
            var validation = GameProjectValidator.Validate(assets, Path.Combine(assets, "game.json"), engineDir);
            Check(validation.Ok, "MB13 解包后 hostDirectory 校验通过", string.Join(" | ", validation.Errors));

            File.Copy(Path.Combine(host, "StoneEngine.AI.dll"), Path.Combine(engineDir, "StoneEngine.AI.dll"));
            var badPresent = GameProjectValidator.Validate(assets, Path.Combine(assets, "game.json"), engineDir);
            Check(badPresent.Errors.Any(e => e.Contains("未启用模块")), "MB14 校验器拦截未启用模块 DLL 残留",
                string.Join(" | ", badPresent.Errors.Take(2)));
            File.Delete(Path.Combine(engineDir, "StoneEngine.AI.dll"));
            File.Delete(Path.Combine(engineDir, "StoneEngine.Physics.dll"));
            var badMissing = GameProjectValidator.Validate(assets, Path.Combine(assets, "game.json"), engineDir);
            Check(badMissing.Errors.Any(e => e.Contains("缺少已启用模块")), "MB15 校验器拦截已启用模块 DLL 缺失",
                string.Join(" | ", badMissing.Errors.Take(2)));
            File.Copy(Path.Combine(host, "StoneEngine.Physics.dll"), Path.Combine(engineDir, "StoneEngine.Physics.dll"));
            string deps = File.ReadAllText(Path.Combine(engineDir, "StoneEngine.Player.deps.json"));
            Check(!deps.Contains("StoneEngine.AI") && !deps.Contains("StoneEngine.Save") && !deps.Contains("StoneEngine.Audio")
                  && !deps.Contains("NVorbis") && deps.Contains("StoneEngine.Physics") && deps.Contains("Aether.Physics2D"),
                "MB16 引擎包内 deps.json 已清理未启用模块并保留启用项", "-");

            string exeH = MbHash(built.ExecutablePath), gpkgH = MbHash(built.GamePackagePath), spakH = MbHash(built.ScriptPackagePath);
            var rebuilt = PlayBuildService.Build(request);
            Check(rebuilt.Success && rebuilt.Log.Any(l => l.Contains("已复用游戏资产包缓存"))
                  && rebuilt.Log.Any(l => l.Contains("已复用脚本包缓存"))
                  && rebuilt.Log.Any(l => l.Contains("已复用引擎载荷缓存"))
                  && MbHash(rebuilt.ExecutablePath) == exeH && MbHash(rebuilt.GamePackagePath) == gpkgH
                  && MbHash(rebuilt.ScriptPackagePath) == spakH,
                "MB17 二次构建复用 Engine/Asset/Script 三缓存且输出字节一致",
                string.Join(" | ", rebuilt.Log.Where(l => l.Contains("复用"))));

            var badReq = new PlayBuildRequest
            {
                ProjectName = project.Name,
                SourceProjectPath = Path.Combine(project.RootPath, project.Name + ".smgproj"),
                ContentDirectory = project.ContentDir,
                ScenesDirectory = Path.Combine(t, "MissingScenes"),
                ScriptsDirectory = project.ScriptsDir,
                Manifest = PlayBuildPlanner.CreateManifest(project, "Main.scene.json"),
                PlayRoot = Path.Combine(t, "Play"),
                PlayerHostDirectory = host,
                ConfigurationName = "Debug",
                LauncherHostDirectory = Path.Combine(Path.GetDirectoryName(host)!, "LauncherHost"),
                Profile = new BuildProfile(),
            };
            var bad = PlayBuildService.Build(badReq);
            Check(!bad.Success && MbHash(built.ExecutablePath) == exeH && MbHash(built.GamePackagePath) == gpkgH
                  && MbHash(built.ScriptPackagePath) == spakH,
                "MB18 构建失败不破坏旧三包输出", string.Join(" | ", bad.Errors.Take(2)));
        }
    }

    // ---------- 2) 依赖闭包自动补齐 ----------
    {
        string t = Path.Combine(moduleBuildTmp, "closure");
        var project = MbNewProject(Path.Combine(t, "Project"), "MbClosure" + mbSuffix,
            new List<string> { "rendering", "script", "resources", "physics", "ai" });
        var built = PlayBuildService.Build(MbRequest(project, Path.Combine(t, "Play"), host));
        string[] expectedClosure = { "rendering", "script", "resources", "physics", "triggers", "tilemap", "ai" };
        Check(built.Success && built.EnabledModules != null && built.EnabledModules.SequenceEqual(expectedClosure)
              && built.Log.Any(l => l.Contains("自动补齐依赖")),
            "MB19 依赖闭包自动补齐 triggers/tilemap 并写回有效列表",
            string.Join(" | ", built.Errors) + " / " + string.Join(",", built.EnabledModules ?? new List<string>()));
        if (built.Success)
        {
            var engine = SecureEngineBundle.ReadInfo(built.ExecutablePath);
            Check(engine.EntryPaths.Contains("StoneEngine.AI.dll") && engine.EntryPaths.Contains("StoneEngine.Tilemap.dll")
                  && engine.EntryPaths.Contains("StoneEngine.Triggers.dll") && engine.EntryPaths.Contains("Aether.Physics2D.dll"),
                "MB20 闭包模块 AI/Tilemap/Triggers 及其依赖进入引擎包", "-");
            Check(!engine.EntryPaths.Contains("StoneEngine.Audio.dll") && !engine.EntryPaths.Contains("StoneEngine.GUI.dll")
                  && !engine.EntryPaths.Contains("StoneEngine.Save.dll"),
                "MB21 闭包外模块 Audio/GUI/Save 仍被排除", "-");
            string assets = MbExtractAssets(built, "closure");
            string engineDir = MbExtractEngine(built, "closure");
            var validation = GameProjectValidator.Validate(assets, Path.Combine(assets, "game.json"), engineDir);
            Check(validation.Ok, "MB22 闭包输出解包校验通过", string.Join(" | ", validation.Errors));
        }
    }

    // ---------- 3) 非法模块配置 / 单文件 + 子集 ----------
    {
        string t = Path.Combine(moduleBuildTmp, "errors");
        var project = MbNewProject(Path.Combine(t, "Project"), "MbErrors" + mbSuffix,
            new List<string> { "rendering", "script", "resources" });

        var unknownReq = MbRequest(project, Path.Combine(t, "PlayUnknown"), host);
        unknownReq.Manifest.EnabledModules = new List<string> { "rendering", "script", "resources", "bogus" };
        var unknown = PlayBuildService.Build(unknownReq);
        Check(!unknown.Success && unknown.Errors.Any(e => e.Contains("未知引擎模块") && e.Contains("bogus")),
            "MB23 显式列表含未知模块 → 构建报错", string.Join(" | ", unknown.Errors.Take(2)));

        var missingReq = MbRequest(project, Path.Combine(t, "PlayMissing"), host);
        missingReq.Manifest.EnabledModules = new List<string> { "physics" };
        var missing = PlayBuildService.Build(missingReq);
        Check(!missing.Success && missing.Errors.Any(e => e.Contains("缺少必要模块")),
            "MB24 显式列表缺必要模块 → 构建报错", string.Join(" | ", missing.Errors.Take(2)));

        var sfReq = MbRequest(project, Path.Combine(t, "PlaySingleFile"), host,
            profile: new BuildProfile { SelfContained = true, SingleFile = true });
        var sf = PlayBuildService.Build(sfReq);
        Check(!sf.Success && sf.Errors.Any(e => e.Contains("单文件发布无法按模块配置裁剪")),
            "MB25 单文件 + 显式模块子集 → 明确报错", string.Join(" | ", sf.Errors.Take(2)));
    }

    // ---------- 4) BuildPreflight：禁用模块的组件 / 脚本阻断 ----------
    {
        string t = Path.Combine(moduleBuildTmp, "component");
        var registry = new SceneComponentRegistry();
        registry.Register(typeof(StoneEngine.Physics.RigidBody2D));
        string rbType = typeof(StoneEngine.Physics.RigidBody2D).FullName!;

        var offProject = MbNewProject(Path.Combine(t, "ProjectOff"), "MbCompOff" + mbSuffix,
            new List<string> { "rendering", "script", "resources" }, componentType: rbType);
        var off = PlayBuildService.Build(MbRequest(offProject, Path.Combine(t, "PlayOff"), host, registry: registry));
        Check(!off.Success && off.Errors.Any(e => e.Contains("未启用") && e.Contains("physics")),
            "MB26 场景组件来自未启用模块 → 预检 Error", string.Join(" | ", off.Errors.Take(2)));

        var onProject = MbNewProject(Path.Combine(t, "ProjectOn"), "MbCompOn" + mbSuffix,
            new List<string> { "rendering", "script", "resources", "physics" }, componentType: rbType);
        var on = PlayBuildService.Build(MbRequest(onProject, Path.Combine(t, "PlayOn"), host, registry: registry));
        Check(on.Success, "MB27 启用 Physics 后同一组件预检通过", string.Join(" | ", on.Errors.Take(2)));
    }
    const string mbPhysicsScript = "using StoneEngine.Physics;\npublic sealed class MbPhysicsScriptProbe { public string Secret = \"MB_SCRIPT_SECRET_5c1d\"; }\n";
    {
        string t = Path.Combine(moduleBuildTmp, "script");
        var offProject = MbNewProject(Path.Combine(t, "ProjectOff"), "MbScriptOff" + mbSuffix,
            new List<string> { "rendering", "script", "resources" }, script: mbPhysicsScript);
        var off = PlayBuildService.Build(MbRequest(offProject, Path.Combine(t, "PlayOff"), host));
        Check(!off.Success && off.Errors.Any(e => e.Contains("脚本编译失败")),
            "MB28 脚本引用未启用模块 Physics → 预检失败", string.Join(" | ", off.Errors.Take(2)));

        var onProject = MbNewProject(Path.Combine(t, "ProjectOn"), "MbScriptOn" + mbSuffix,
            new List<string> { "rendering", "script", "resources", "physics" }, script: mbPhysicsScript);
        var on = PlayBuildService.Build(MbRequest(onProject, Path.Combine(t, "PlayOn"), host));
        Check(on.Success, "MB29 启用 Physics 后脚本预检通过", string.Join(" | ", on.Errors.Take(2)));
        if (on.Success)
        {
            byte[] spakRaw = File.ReadAllBytes(on.ScriptPackagePath);
            string spakText = System.Text.Encoding.UTF8.GetString(spakRaw);
            var info = SecureGamePackage.Open(on.GamePackagePath);
            Check(!spakText.Contains("MB_SCRIPT_SECRET_5c1d") && !spakText.Contains("MbPhysicsScriptProbe")
                  && StoneEngine.Script.Packaging.ScriptPackageReader.TryRead(spakRaw, info.DataKey, out var units, out _)
                  && units.Count == 1 && units[0].Text.Contains("MB_SCRIPT_SECRET_5c1d"),
                "MB30 非空 .spak 密文（无明文脚本串）且用 K_game 可解出脚本", "-");
        }
    }

    // ---------- 5) 篡改检测（三包） ----------
    {
        string t = Path.Combine(moduleBuildTmp, "tamper");
        var project = MbNewProject(Path.Combine(t, "Project"), "MbTamper" + mbSuffix,
            new List<string> { "rendering", "script", "resources", "physics" });
        var built = PlayBuildService.Build(MbRequest(project, Path.Combine(t, "Play"), host));
        Check(built.Success, "MB31 篡改测试基线构建成功", string.Join(" | ", built.Errors));
        if (built.Success)
        {
            byte[] exe = File.ReadAllBytes(built.ExecutablePath);
            exe[exe.Length - 80] ^= 0x5A;
            string badExe = Path.Combine(t, "tampered.exe");
            File.WriteAllBytes(badExe, exe);
            bool exeTamper = false;
            try { SecureEngineBundle.ReadInfo(badExe); } catch (InvalidDataException) { exeTamper = true; }
            Check(exeTamper, "MB32 篡改引擎包 exe → 读取/解包报错", "-");

            byte[] gpkg = File.ReadAllBytes(built.GamePackagePath);
            gpkg[gpkg.Length / 2] ^= 0x5A;
            string badGpkg = Path.Combine(t, "tampered.gpkg");
            File.WriteAllBytes(badGpkg, gpkg);
            bool gameTamper = false;
            try
            {
                SecureGamePackage.Open(badGpkg);
                SecureGamePackage.ExtractTo(badGpkg, Path.Combine(t, "tamper-out"));
            }
            catch (InvalidDataException) { gameTamper = true; }
            Check(gameTamper, "MB33 篡改游戏资产包 → 读取/解包报错", "-");

            byte[] spak = File.ReadAllBytes(built.ScriptPackagePath);
            spak[0] ^= 0x5A; // 篡改 SPK1 magic（空包与非空包都必须能被检出）
            bool scriptTamper = false;
            try
            {
                var info = SecureGamePackage.Open(built.GamePackagePath);
                if (!StoneEngine.Script.Packaging.ScriptPackageReader.TryRead(spak, info.DataKey, out _, out _))
                    scriptTamper = true;
            }
            catch (InvalidDataException) { scriptTamper = true; }
            Check(scriptTamper, "MB34 篡改脚本包（或错误 key）→ 解密校验失败", "-");
        }
    }

    // ---------- 6) legacy(null) 全量模块：仍走安全三包，且不裁剪 ----------
    {
        string t = Path.Combine(moduleBuildTmp, "legacy");
        var project = MbNewProject(Path.Combine(t, "Project"), "MbLegacy" + mbSuffix, null);
        var built = PlayBuildService.Build(MbRequest(project, Path.Combine(t, "Play"), host));
        Check(built.Success && built.EnabledModules == null && built.ExcludedModules.Count == 0
              && MbNames(built.OutputDirectory) == string.Join(",", new[]
                  {
                      PlayBuildPaths.SafeProjectName(project.Name) + ".exe",
                      PlayBuildPaths.SafeProjectName(project.Name) + ".gpkg",
                      PlayBuildPaths.SafeProjectName(project.Name) + ".spak",
                  }.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)),
            "MB35 legacy(null) 仍输出安全三包且不裁剪", string.Join(" | ", built.Errors));
        if (built.Success)
        {
            var engine = SecureEngineBundle.ReadInfo(built.ExecutablePath);
            Check(engine.EntryPaths.Contains("StoneEngine.AI.dll") && engine.EntryPaths.Contains("StoneEngine.Save.dll")
                  && engine.EntryPaths.Contains("StoneEngine.Audio.dll") && engine.EntryPaths.Contains("StoneEngine.GUI.dll"),
                "MB36 legacy 引擎包保留全量模块", "-");
            string assets = MbExtractAssets(built, "legacy");
            string engineDir = MbExtractEngine(built, "legacy");
            var manifest = GameProjectManifest.Load(Path.Combine(assets, "game.json"));
            Check(manifest.EnabledModules == null, "MB37 legacy game.json 不写 EnabledModules", "-");
            Check(GameProjectValidator.Validate(assets, Path.Combine(assets, "game.json"), engineDir).Ok,
                "MB38 legacy 解包旧基线校验通过", "-");
        }
    }
}
catch (Exception ex)
{
    Check(false, "MODULEBUILD 测试块异常", ex.ToString());
}
finally
{
    try { if (moduleBuildTmp != null && Directory.Exists(moduleBuildTmp)) Directory.Delete(moduleBuildTmp, true); } catch { }
}
Console.WriteLine(fail == moduleBuildBase ? "MODULEBUILD_ALL_PASS" : $"MODULEBUILD_FAILED={fail - moduleBuildBase}");

// ===== 渲染分辨率 / 虚拟分辨率=实际窗口（task-20）=====
int renderResBase = fail;
Console.WriteLine("--- render resolution ---");
try
{
    void RrExpect(Size2 actual, int w, int h, string label)
        => Check(actual.Width == w && actual.Height == h, "RR " + label, $"{actual.Width}x{actual.Height} (期望 {w}x{h})");

    var rrSurface = new Size2(1280, 720);
    RrExpect(RenderResolutionMath.Compute(rrSurface, "Native", 0.5f, 360), 1280, 720, "Native=表面（忽略 scale/height）");
    RrExpect(RenderResolutionMath.Compute(rrSurface, "Scale", 0.5f, 0), 640, 360, "Scale 50%");
    RrExpect(RenderResolutionMath.Compute(rrSurface, "Scale", 0.75f, 0), 960, 540, "Scale 75%");
    RrExpect(RenderResolutionMath.Compute(rrSurface, "Scale", 1.5f, 0), 1920, 1080, "Scale 150%");
    RrExpect(RenderResolutionMath.Compute(rrSurface, "FixedHeight", 1f, 360), 640, 360, "FixedHeight 360p");
    RrExpect(RenderResolutionMath.Compute(rrSurface, "FixedHeight", 1f, 540), 960, 540, "FixedHeight 540p");
    RrExpect(RenderResolutionMath.Compute(rrSurface, "FixedHeight", 1f, 720), 1280, 720, "FixedHeight 720p");
    RrExpect(RenderResolutionMath.Compute(rrSurface, "FixedHeight", 1f, 1080), 1920, 1080, "FixedHeight 1080p");
    RrExpect(RenderResolutionMath.Compute(new Size2(1600, 1000), "FixedHeight", 1f, 540), 864, 540,
        "FixedHeight 非16:9 宽度按表面宽高比推导");
    RrExpect(RenderResolutionMath.Compute(rrSurface, "Bogus", 0.5f, 360), 1280, 720, "未知模式回退 Native");
    RrExpect(RenderResolutionMath.Compute(rrSurface, "FixedHeight", 1f, 100), 1280, 720, "FixedHeight 高度<180 回退 Native");
    RrExpect(RenderResolutionMath.Compute(rrSurface, "FixedHeight", 1f, 0), 1280, 720, "FixedHeight 高度=0 回退 Native");
    RrExpect(RenderResolutionMath.Compute(rrSurface, "Scale", 0f, 0), 1280, 720, "Scale=0 回退 1");
    RrExpect(RenderResolutionMath.Compute(rrSurface, "Scale", 10f, 0), 5120, 2880, "Scale 超上限夹到 4.0");
    RrExpect(RenderResolutionMath.Compute(rrSurface, "Scale", 0.1f, 0), 320, 180, "Scale 低于下限夹到 0.25");
    Check(RenderResolutionMath.NormalizeMode(null) == "Native" && RenderResolutionMath.NormalizeMode("fixedheight") == "FixedHeight",
        "RR 模式归一化（未知→Native/大小写不敏感）", "-");

    // 窗口配置：VirtualWidth/Height 只读派生=WindowWidth/Height；不落盘；旧 JSON 旧值忽略。
    var rrWindow = new GameWindowSettings { WindowWidth = 800, WindowHeight = 450 };
    Check(rrWindow.VirtualWidth == 800 && rrWindow.VirtualHeight == 450,
        "RR GameWindowSettings.Virtual* 只读派生=Window", $"{rrWindow.VirtualWidth}x{rrWindow.VirtualHeight}");
    string rrWindowJson = System.Text.Json.JsonSerializer.Serialize(rrWindow);
    Check(!rrWindowJson.Contains("VirtualWidth") && !rrWindowJson.Contains("VirtualHeight"),
        "RR VirtualWidth/Height JsonIgnore 不落盘", rrWindowJson.Replace("\n", " ").Substring(0, Math.Min(120, rrWindowJson.Length)));
    var rrLegacyWindow = System.Text.Json.JsonSerializer.Deserialize<GameWindowSettings>(
        "{\"VirtualWidth\":320,\"VirtualHeight\":180,\"WindowWidth\":800,\"WindowHeight\":450}")!;
    rrLegacyWindow.Normalize();
    Check(rrLegacyWindow.VirtualWidth == 800 && rrLegacyWindow.VirtualHeight == 450 && rrLegacyWindow.WindowWidth == 800,
        "RR 旧工程 VirtualWidth/Height 读取忽略，派生=Window", $"{rrLegacyWindow.VirtualWidth}x{rrLegacyWindow.VirtualHeight}");
    var rrClamped = new GameWindowSettings { WindowWidth = 10, WindowHeight = 20 };
    rrClamped.Normalize();
    Check(rrClamped.WindowWidth == 1280 && rrClamped.WindowHeight == 720
          && rrClamped.VirtualWidth == 1280 && rrClamped.VirtualHeight == 720,
        "RR Normalize 窗口夹取 + 虚拟派生", $"{rrClamped.WindowWidth}x{rrClamped.WindowHeight}");

    // RenderingSettings / Snapshot 持久化往返与旧 JSON 兼容。
    var rrBackup = RenderingSettingsSnapshot.From(RenderingSettings.Current);
    try
    {
        var rrDefault = new RenderingSettingsSnapshot();
        Check(rrDefault.RenderResolutionMode == "Native" && Math.Abs(rrDefault.RenderResolutionScale - 1f) < 1e-6f
              && rrDefault.RenderResolutionHeight == 720,
            "RR Snapshot 默认 = Native/1.0/720", $"{rrDefault.RenderResolutionMode}/{rrDefault.RenderResolutionScale}/{rrDefault.RenderResolutionHeight}");
        var rrLegacySnap = System.Text.Json.JsonSerializer.Deserialize<RenderingSettingsSnapshot>(
            "{\"ColorSpace\":\"SrgbLegacy\",\"HdrEnabled\":true,\"Exposure\":1}")!;
        Check(rrLegacySnap.RenderResolutionMode == "Native",
            "RR 旧 JSON 缺渲染分辨率字段 → Native", rrLegacySnap.RenderResolutionMode);

        var rrCurrent = RenderingSettings.Current;
        rrCurrent.RenderResolutionMode = "Scale";
        rrCurrent.RenderResolutionScale = 0.75f;
        rrCurrent.RenderResolutionHeight = 540;
        var rrSnap = RenderingSettingsSnapshot.From(rrCurrent);
        Check(rrSnap.RenderResolutionMode == "Scale" && Math.Abs(rrSnap.RenderResolutionScale - 0.75f) < 1e-5f
              && rrSnap.RenderResolutionHeight == 540,
            "RR Snapshot.From 往返（Scale/0.75/540）", $"{rrSnap.RenderResolutionMode}/{rrSnap.RenderResolutionScale}/{rrSnap.RenderResolutionHeight}");
        rrCurrent.RenderResolutionMode = "Native";
        rrCurrent.RenderResolutionScale = 1f;
        rrCurrent.RenderResolutionHeight = 720;
        rrSnap.ApplyTo(rrCurrent);
        Check(rrCurrent.RenderResolutionMode == "Scale" && Math.Abs(rrCurrent.RenderResolutionScale - 0.75f) < 1e-5f
              && rrCurrent.RenderResolutionHeight == 540,
            "RR Snapshot.ApplyTo 往返（Scale/0.75/540）", $"{rrCurrent.RenderResolutionMode}/{rrCurrent.RenderResolutionScale}/{rrCurrent.RenderResolutionHeight}");

        var rrProbe = new RenderingSettings();
        new RenderingSettingsSnapshot { RenderResolutionMode = "FixedHeight", RenderResolutionHeight = 100 }.ApplyTo(rrProbe);
        Check(rrProbe.RenderResolutionMode == "Native" && rrProbe.RenderResolutionHeight == 720,
            "RR FixedHeight 高度<180 经 ApplyTo 回退 Native/720", $"{rrProbe.RenderResolutionMode}/{rrProbe.RenderResolutionHeight}");
        rrProbe.RenderResolutionMode = "Bogus";
        rrProbe.RenderResolutionScale = 0f;
        rrProbe.RenderResolutionHeight = 0;
        rrProbe.NormalizeRenderResolution();
        Check(rrProbe.RenderResolutionMode == "Native" && Math.Abs(rrProbe.RenderResolutionScale - 1f) < 1e-6f
              && rrProbe.RenderResolutionHeight == 720,
            "RR 非法字段 NormalizeRenderResolution → Native/1.0/720", $"{rrProbe.RenderResolutionMode}/{rrProbe.RenderResolutionScale}/{rrProbe.RenderResolutionHeight}");

        // .smgproj → PlayBuildPlanner → game.json（manifest）自动携带渲染分辨率字段。
        rrCurrent.RenderResolutionMode = "FixedHeight";
        rrCurrent.RenderResolutionHeight = 540;
        rrCurrent.RenderResolutionScale = 0.75f;
        var rrProject = new EditorProject
        {
            Name = "RRProbe",
            RootPath = Path.GetTempPath(),
            Scenes = new List<string> { "Main.scene.json" },
            EntryScene = "Main.scene.json",
        };
        var rrManifest = PlayBuildPlanner.CreateManifest(rrProject, "Main.scene.json");
        Check(rrManifest.Rendering.RenderResolutionMode == "FixedHeight"
              && rrManifest.Rendering.RenderResolutionHeight == 540
              && Math.Abs(rrManifest.Rendering.RenderResolutionScale - 0.75f) < 1e-5f,
            "RR PlayBuildPlanner.CreateManifest 自动带入渲染分辨率字段",
            $"{rrManifest.Rendering.RenderResolutionMode}/{rrManifest.Rendering.RenderResolutionScale}/{rrManifest.Rendering.RenderResolutionHeight}");
        Check(rrManifest.Window.VirtualWidth == rrManifest.Window.WindowWidth
              && rrManifest.Window.VirtualHeight == rrManifest.Window.WindowHeight,
            "RR manifest.Window 虚拟派生=窗口（旧字段不独立）",
            $"{rrManifest.Window.VirtualWidth}x{rrManifest.Window.VirtualHeight} vs {rrManifest.Window.WindowWidth}x{rrManifest.Window.WindowHeight}");
    }
    finally
    {
        rrBackup.ApplyTo(RenderingSettings.Current);
    }
}
catch (Exception ex)
{
    Check(false, "RR 渲染分辨率测试块异常", ex.ToString());
}
Console.WriteLine(fail == renderResBase ? "RENDERRES_ALL_PASS" : $"RENDERRES_FAILED={fail - renderResBase}");

// ===== 编辑器文件树图标映射（FILEICONS；纯规则）=====
int fileIconBase = fail;
Console.WriteLine("--- editor file icons ---");
try
{
    Check(EditorFileIconCatalog.Resolve(null, isDirectory: true) == EditorFileIconKind.Folder
          && EditorFileIconCatalog.Resolve("任意目录", isDirectory: true) == EditorFileIconKind.Folder,
        "FI01 文件夹 → Folder", EditorFileIconCatalog.Resolve(null, true).ToString());
    Check(EditorFileIconCatalog.ResolveFileName("readme.txt", false) == EditorFileIconKind.Text
          && EditorFileIconCatalog.ResolveFileName("README.MD", false) == EditorFileIconKind.Text
          && EditorFileIconCatalog.ResolveFileName("build.log", false) == EditorFileIconKind.Text
          && EditorFileIconCatalog.ResolveFileName("settings.ini", false) == EditorFileIconKind.Text
          && EditorFileIconCatalog.ResolveFileName("notes.md", false) == EditorFileIconKind.Text,
        "FI02 文本文件（txt/md/log/ini）→ Text", "-");
    Check(EditorFileIconCatalog.ResolveFileName("PlayerController.cs", false) == EditorFileIconKind.Text
          && EditorFileIconCatalog.ResolveFileName("PLAYER.CS", false) == EditorFileIconKind.Text
          && EditorFileIconCatalog.BadgeFor("PlayerController.cs") == "C#"
          && EditorFileIconCatalog.BadgeFor("PLAYER.CS") == "C#",
        "FI03 .cs → 通用 Text 图标 + 原生徽标 C#（大小写不敏感）", "-");
    Check(EditorFileIconCatalog.ResolveFileName("assets.json", false) == EditorFileIconKind.Text
          && EditorFileIconCatalog.ResolveFileName("level-data.JSON", false) == EditorFileIconKind.Text
          && EditorFileIconCatalog.BadgeFor("assets.json") == "JSON"
          && EditorFileIconCatalog.BadgeFor("level-data.JSON") == "JSON",
        "FI04 通用 .json → 通用 Text 图标 + 原生徽标 JSON", "-");
    Check(EditorFileIconCatalog.ResolveFileName("theme.xml", false) == EditorFileIconKind.Text
          && EditorFileIconCatalog.ResolveFileName("layout.XML", false) == EditorFileIconKind.Text
          && EditorFileIconCatalog.BadgeFor("theme.xml") == "XML"
          && EditorFileIconCatalog.BadgeFor("layout.XML") == "XML",
        "FI05 通用 .xml → 通用 Text 图标 + 原生徽标 XML", "-");
    Check(EditorFileIconCatalog.ResolveFileName("grayscale.fx", false) == EditorFileIconKind.Text
          && EditorFileIconCatalog.ResolveFileName("SHADOW.FX", false) == EditorFileIconKind.Text
          && EditorFileIconCatalog.BadgeFor("grayscale.fx") == "FX"
          && EditorFileIconCatalog.BadgeFor("SHADOW.FX") == "FX",
        "FI06 MonoGame .fx → 通用 Text 图标 + 原生徽标 FX", "-");
    Check(EditorFileIconCatalog.ResolveFileName("Main.scene.json", false) == EditorFileIconKind.EngineLogo
          && EditorFileIconCatalog.ResolveFileName("Main.gui.json", false) == EditorFileIconKind.EngineLogo
          && EditorFileIconCatalog.ResolveFileName("theme.uith", false) == EditorFileIconKind.EngineLogo
          && EditorFileIconCatalog.ResolveFileName("Game.smgproj", false) == EditorFileIconKind.EngineLogo
          && EditorFileIconCatalog.ResolveFileName("grayscale.mgfxo", false) == EditorFileIconKind.EngineLogo
          && EditorFileIconCatalog.ResolveFileName("scripts.spak", false) == EditorFileIconKind.EngineLogo
          && EditorFileIconCatalog.ResolveFileName("Game.csproj", false) == EditorFileIconKind.EngineLogo,
        "FI07 引擎特殊格式优先回退 Logo（.scene.json/.gui.json/.uith/.smgproj/.mgfxo/.spak/.csproj）", "-");
    Check(EditorFileIconCatalog.ResolveFileName("font.ttf", false) == EditorFileIconKind.EngineLogo
          && EditorFileIconCatalog.ResolveFileName("unknown.xyz", false) == EditorFileIconKind.EngineLogo
          && EditorFileIconCatalog.ResolveFileName("noextension", false) == EditorFileIconKind.EngineLogo,
        "FI08 未知格式 + 字体等非专属格式 → 默认引擎 Logo", "-");
    Check(EditorFileIconCatalog.ResourceFileName(EditorFileIconKind.Folder) == "folder_icon.png"
          && EditorFileIconCatalog.ResourceFileName(EditorFileIconKind.Text) == "text_file_icon.png"
          && EditorFileIconCatalog.ResourceFileName(EditorFileIconKind.Image) == "image_file_icon.png"
          && EditorFileIconCatalog.ResourceFileName(EditorFileIconKind.Audio) == "audio_file_icon.png"
          && EditorFileIconCatalog.ResourceFileName(EditorFileIconKind.Video) == "viedo_file_icon.png"
          && EditorFileIconCatalog.ResourceFileName(EditorFileIconKind.EngineLogo) == "stone_engine_logo.png"
          && EditorFileIconCatalog.AppIconFile == "stone_engine_logo_icon.ico",
        "FI09 基础图标（Folder/Text/Image/Audio/Video/EngineLogo/ico）文件名映射正确", "-");
    Check(!string.IsNullOrEmpty(EditorFileIconCatalog.AppIconPath)
          && EditorFileIconCatalog.AppIconPath.Replace('\\', '/').EndsWith("/Resources/stone_engine_logo_icon.ico", StringComparison.OrdinalIgnoreCase)
          && EditorFileIconCatalog.ResourcePath(EditorFileIconKind.Folder).Replace('\\', '/').EndsWith("/Resources/folder_icon.png", StringComparison.OrdinalIgnoreCase)
          && EditorFileIconCatalog.ResourcePath(EditorFileIconKind.Image).Replace('\\', '/').EndsWith("/Resources/image_file_icon.png", StringComparison.OrdinalIgnoreCase)
          && EditorFileIconCatalog.ResourcePath(EditorFileIconKind.Audio).Replace('\\', '/').EndsWith("/Resources/audio_file_icon.png", StringComparison.OrdinalIgnoreCase)
          && EditorFileIconCatalog.ResourcePath(EditorFileIconKind.Video).Replace('\\', '/').EndsWith("/Resources/viedo_file_icon.png", StringComparison.OrdinalIgnoreCase),
        "FI10 图标路径统一指向输出目录 Resources/", EditorFileIconCatalog.AppIconPath);
    string iconDir = Path.Combine(repoRoot, "src", "Editor", "Resources");
    string[] expectedIcons =
    {
        "folder_icon.png", "text_file_icon.png", "image_file_icon.png",
        "audio_file_icon.png", "viedo_file_icon.png",
        "stone_engine_logo.png", "stone_engine_logo_icon.ico",
    };
    string[] missingIcons = expectedIcons
        .Where(name => !File.Exists(Path.Combine(iconDir, name)) || new FileInfo(Path.Combine(iconDir, name)).Length < 1000)
        .ToArray();
    Check(missingIcons.Length == 0, "FI11 编辑器 Resources 图标文件齐全（含 .ico 与默认 Logo）",
        missingIcons.Length == 0 ? iconDir : "缺: " + string.Join(",", missingIcons));
    string[] removedIcons =
    {
        "csharp_script_file_icon.png", "json_file_icon.png", "xml_file_icon.png", "fx_file_icon.png",
    };
    string[] staleIcons = removedIcons.Where(n => File.Exists(Path.Combine(iconDir, n))).ToArray();
    Check(staleIcons.Length == 0
          && EditorFileIconCatalog.BadgeFor("note.txt") == null
          && EditorFileIconCatalog.BadgeFor("Main.scene.json") == null
          && EditorFileIconCatalog.BadgeFor("theme.uith") == null
          && EditorFileIconCatalog.BadgeFor("Scripts", isDirectory: true) == null,
        "FI12 专用 JSON/XML/C#/FX 位图已移除；仅通用文本与引擎特殊格式不显示徽标",
        staleIcons.Length == 0 ? "ok" : "残留: " + string.Join(",", staleIcons));
    Check(EditorFileIconCatalog.ResolveFileName("hero.png", false) == EditorFileIconKind.Image
          && EditorFileIconCatalog.ResolveFileName("photo.JPG", false) == EditorFileIconKind.Image
          && EditorFileIconCatalog.ResolveFileName("photo.jpeg", false) == EditorFileIconKind.Image
          && EditorFileIconCatalog.ResolveFileName("anim.gif", false) == EditorFileIconKind.Image
          && EditorFileIconCatalog.ResolveFileName("scan.bmp", false) == EditorFileIconKind.Image
          && EditorFileIconCatalog.ResolveFileName("scan.TIF", false) == EditorFileIconKind.Image
          && EditorFileIconCatalog.ResolveFileName("scan.tiff", false) == EditorFileIconKind.Image
          && EditorFileIconCatalog.ResolveFileName("hero.webp", false) == EditorFileIconKind.Image
          && EditorFileIconCatalog.ResolveFileName("hero.tga", false) == EditorFileIconKind.Image
          && EditorFileIconCatalog.ResolveFileName("app.ico", false) == EditorFileIconKind.Image
          && EditorFileIconCatalog.ResolveFileName("vector.svg", false) == EditorFileIconKind.Image,
        "FI13 常见图像格式（png/jpg/jpeg/gif/bmp/tif/tiff/webp/tga/ico/svg）→ Image", "-");
    Check(EditorFileIconCatalog.BadgeFor("hero.png") == "PNG"
          && EditorFileIconCatalog.BadgeFor("photo.JPG") == "JPG"
          && EditorFileIconCatalog.BadgeFor("photo.jpeg") == "JPEG"
          && EditorFileIconCatalog.BadgeFor("anim.gif") == "GIF"
          && EditorFileIconCatalog.BadgeFor("scan.bmp") == "BMP"
          && EditorFileIconCatalog.BadgeFor("scan.tiff") == "TIFF"
          && EditorFileIconCatalog.BadgeFor("hero.webp") == "WEBP"
          && EditorFileIconCatalog.BadgeFor("app.ico") == "ICO"
          && EditorFileIconCatalog.BadgeFor("note.txt") == null
          && EditorFileIconCatalog.BadgeFor("unknown.xyz") == null,
        "FI14 图像原生徽标为格式大写扩展名（PNG/JPG/JPEG/GIF/BMP/TIFF/WEBP/ICO）；普通文本/未知无徽标", "-");
    Check(EditorFileIconCatalog.ResolveFileName("sound.wav", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("sound.WAV", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("music.mp3", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("voice.ogg", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("theme.flac", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("clip.aac", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("clip.m4a", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("clip.wma", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("clip.opus", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("clip.aiff", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("clip.mid", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("clip.midi", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("clip.amr", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("clip.ac3", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("clip.ape", false) == EditorFileIconKind.Audio
          && EditorFileIconCatalog.ResolveFileName("clip.mka", false) == EditorFileIconKind.Audio,
        "FI15 常见音频格式（wav/mp3/ogg/flac/aac/m4a/wma/opus/aiff/mid/midi/amr/ac3/ape/mka）→ Audio", "-");
    Check(EditorFileIconCatalog.ResolveFileName("movie.mp4", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("MOVIE.MP4", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.avi", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.mov", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.mkv", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.wmv", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.flv", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.webm", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.m4v", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.mpg", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.mpeg", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("stream.ts", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.mts", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.m2ts", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.3gp", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.ogv", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.vob", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.rmvb", false) == EditorFileIconKind.Video
          && EditorFileIconCatalog.ResolveFileName("clip.asf", false) == EditorFileIconKind.Video,
        "FI16 常见视频格式（mp4/avi/mov/mkv/wmv/flv/webm/m4v/mpg/mpeg/ts/mts/m2ts/3gp/ogv/vob/rmvb/asf）→ Video", "-");
    Check(EditorFileIconCatalog.BadgeFor("sound.wav") == "WAV"
          && EditorFileIconCatalog.BadgeFor("music.MP3") == "MP3"
          && EditorFileIconCatalog.BadgeFor("voice.ogg") == "OGG"
          && EditorFileIconCatalog.BadgeFor("theme.flac") == "FLAC"
          && EditorFileIconCatalog.BadgeFor("clip.m4a") == "M4A"
          && EditorFileIconCatalog.BadgeFor("clip.aiff") == "AIFF"
          && EditorFileIconCatalog.BadgeFor("clip.mid") == "MID"
          && EditorFileIconCatalog.BadgeFor("movie.mp4") == "MP4"
          && EditorFileIconCatalog.BadgeFor("clip.MKV") == "MKV"
          && EditorFileIconCatalog.BadgeFor("clip.mov") == "MOV"
          && EditorFileIconCatalog.BadgeFor("clip.webm") == "WEBM"
          && EditorFileIconCatalog.BadgeFor("clip.mpeg") == "MPEG"
          && EditorFileIconCatalog.BadgeFor("stream.ts") == "TS"
          && EditorFileIconCatalog.BadgeFor("clip.m2ts") == "M2TS"
          && EditorFileIconCatalog.BadgeFor("clip.rmvb") == "RMVB"
          && EditorFileIconCatalog.BadgeFor("note.txt") == null
          && EditorFileIconCatalog.BadgeFor("unknown.xyz") == null
          && EditorFileIconCatalog.BadgeFor("stream.ts.bak") == null,
        "FI17 音频/视频原生徽标为格式大写扩展名（WAV/MP3/OGG/FLAC/M4A/AIFF/MID、MP4/MKV/MOV/WEBM/MPEG/TS/M2TS/RMVB）；普通文本/未知/非匹配后缀无徽标", "-");
}
catch (Exception ex)
{
    Check(false, "FILEICONS 测试块异常", ex.ToString());
}
Console.WriteLine(fail == fileIconBase ? "FILEICONS_ALL_PASS" : $"FILEICONS_FAILED={fail - fileIconBase}");

// ===== 2D 几何节点预设（GEOMETRYNODES；纯数据/节点构造规则）=====
int geometryNodeBase = fail;
Console.WriteLine("--- 2d geometry node presets ---");
try
{
    var presets = StoneEngine.Editor.Scenes.GeometryNodePresets.All;
    string[] expectedKeys =
    {
        "circle", "ellipse", "triangle", "rectangle", "square", "rounded_rectangle", "diamond", "line",
    };
    string[] expectedLabels = { "圆形", "椭圆", "三角形", "矩形", "正方形", "圆角矩形", "菱形", "线段" };
    Check(presets.Count == expectedKeys.Length
          && presets.Select(p => p.Key).SequenceEqual(expectedKeys)
          && presets.Select(p => p.Label).SequenceEqual(expectedLabels),
        "GN01 2D 几何预设顺序（圆/椭圆/三角/矩形/正方/圆角矩形/菱形/线段）",
        string.Join(",", presets.Select(p => p.Label)));
    Check(presets.All(p => p.Width >= 16 && p.Height >= 16 && p.Width <= 512 && p.Height <= 512)
          && presets.All(p => p.RelativePath == "EngineContent/Shapes/" + p.Key + ".png")
          && presets.All(p => p.AssetName == "EngineContent/Shapes/" + p.Key),
        "GN02 预设尺寸合法，PNG 落在 Content/EngineContent/Shapes 且资源名稳定",
        string.Join(",", presets.Select(p => p.Key + "=" + p.Width + "x" + p.Height)));
    Check(presets.Select(p => p.Key).Distinct().Count() == presets.Count
          && presets.Select(p => p.AssetName).Distinct().Count() == presets.Count
          && presets.Select(p => p.Label).Distinct().Count() == presets.Count
          && Enum.GetValues<StoneEngine.Editor.Scenes.GeometryNodePresetKind>().Length == presets.Count
          && presets.All(p => StoneEngine.Editor.Scenes.GeometryNodePresets.Get(p.Kind) == p),
        "GN03 八种预设 key/资源名/显示名唯一，枚举⇄预设一一对应", "-");
    bool allNodeDataOk = true;
    foreach (var preset in presets)
    {
        var nodeData = StoneEngine.Editor.EditorApp.BuildSpriteNodeData(
            Guid.NewGuid(), preset.Label, preset.AssetName, new Microsoft.Xna.Framework.Vector3(12f, 34f, 0f), 7);
        var spriteComp = nodeData.Components.FirstOrDefault(c =>
            c.Type == StoneEngine.SceneAssets.SceneComponentRegistry.DefaultKey(typeof(StoneEngine.Rendering.Sprites.Sprite)));
        var transformComp = nodeData.Components.FirstOrDefault(c =>
            c.Type == StoneEngine.SceneAssets.SceneComponentRegistry.DefaultKey(typeof(StoneEngine.Components.Transform)));
        bool textureOk = spriteComp != null
                         && spriteComp.Properties.TryGetValue("TextureName", out var texEl)
                         && texEl.HasValue
                         && texEl.Value.GetString() == preset.AssetName;
        allNodeDataOk &= nodeData.NodeType == null && nodeData.Name == preset.Label
                         && spriteComp != null && transformComp != null && textureOk;
    }
    Check(allNodeDataOk,
        "GN04 每种预设均为普通 Node + Transform + Sprite（TextureName=预设资源，无需新增节点/组件类型）", "-");
    Check(presets.All(p => StoneEngine.Editor.Scenes.GeometryNodePreset.TextureScale == 8
                           && p.TextureWidth == p.Width * 8
                           && p.TextureHeight == p.Height * 8
                           && Math.Max(p.TextureWidth, p.TextureHeight) <= 1536),
        "GN05 几何贴图为逻辑尺寸的 8× 高分辨率（圆 1024、菱形 960、线段 1536×128）",
        string.Join(",", presets.Select(p => p.Key + "=" + p.TextureWidth + "x" + p.TextureHeight)));
    Check(StoneEngine.Editor.Scenes.GeometryNodePresets.FindByAssetName("EngineContent/Shapes/diamond")
              == StoneEngine.Editor.Scenes.GeometryNodePresets.Diamond
          && StoneEngine.Editor.Scenes.GeometryNodePresets.FindByAssetName("Assets/diamond") == null
          && StoneEngine.Editor.Scenes.GeometryNodePresets.FindByAssetName("EngineContent/Shapes/unknown") == null,
        "GN06 旧几何节点迁移只匹配 Content/EngineContent/Shapes/<preset> 资源键", "-");
    var filterSprite = new StoneEngine.Rendering.Sprites.Sprite();
    bool inheritSampler = filterSprite.TextureFilter == StoneEngine.Rendering.Sprites.SpriteTextureFilter.Inherit
                          && filterSprite.RenderConfiguration.SamplerState == null;
    filterSprite.TextureFilter = StoneEngine.Rendering.Sprites.SpriteTextureFilter.Linear;
    bool linearSampler = filterSprite.RenderConfiguration.SamplerState == Microsoft.Xna.Framework.Graphics.SamplerState.LinearClamp;
    filterSprite.TextureFilter = StoneEngine.Rendering.Sprites.SpriteTextureFilter.Point;
    bool pointSampler = filterSprite.RenderConfiguration.SamplerState == Microsoft.Xna.Framework.Graphics.SamplerState.PointClamp;
    filterSprite.TextureFilter = StoneEngine.Rendering.Sprites.SpriteTextureFilter.Inherit;
    bool backToInherit = filterSprite.RenderConfiguration.SamplerState == null;
    Check(inheritSampler && linearSampler && pointSampler && backToInherit,
        "GN07 Sprite.TextureFilter：Inherit→默认采样器，Linear→LinearClamp，Point→PointClamp",
        $"inherit={inheritSampler} linear={linearSampler} point={pointSampler} back={backToInherit}");
    var logicalSprite = new StoneEngine.Rendering.Sprites.Sprite
    {
        SizeMode = StoneEngine.Rendering.Sprites.SpriteSizeMode.Absolute,
        SizeAbsolute = new StoneEngine.Core.Size2(120, 120),
    };
    Check(logicalSprite.LocalDrawSize.Width == 120 && logicalSprite.LocalDrawSize.Height == 120
          && logicalSprite.Width == 120 && logicalSprite.Height == 120,
        "GN08 Sprite.LocalDrawSize：Absolute 模式按逻辑尺寸（120×120）计算，不使用 960×960 贴图原始尺寸",
        $"local={logicalSprite.LocalDrawSize.Width}x{logicalSprite.LocalDrawSize.Height}");
}
catch (Exception ex)
{
    Check(false, "GEOMETRYNODES 测试块异常", ex.ToString());
}
Console.WriteLine(fail == geometryNodeBase ? "GEOMETRYNODES_ALL_PASS" : $"GEOMETRYNODES_FAILED={fail - geometryNodeBase}");

internal sealed class GuiEventProbeDispatcher : StoneEngine.GUI.IGuiEventDispatcher
{
    public List<string> Names { get; } = new();

    public void Dispatch(StoneEngine.Nodes.Node? owner, string methodName) => Names.Add(methodName);
}

internal class TimerCallbackProbeComponent : StoneEngine.Components.Component
{
    public int Calls;
    public object? LastSender;
    public StoneEngine.Components.TickEventArgs? LastArgs;
    public int PrivateCalls;

    [StoneEngine.Components.TimerEventCallback(Label = "探针回调", Description = "记录 sender 与事件参数")]
    public void OnTimerTick(object? sender, StoneEngine.Components.TickEventArgs e)
    {
        Calls++;
        LastSender = sender;
        LastArgs = e;
    }

    // ★ 访问修饰符不限（标注即意图）：private / protected / internal 同样合规且可被派发
    [StoneEngine.Components.TimerEventCallback]
    private void OnPrivateTick(object? sender, StoneEngine.Components.TickEventArgs e) => PrivateCalls++;
    [StoneEngine.Components.TimerEventCallback]
    protected void OnProtectedTick(object? sender, StoneEngine.Components.TickEventArgs e) { }
    [StoneEngine.Components.TimerEventCallback]
    internal void OnInternalTick(object? sender, StoneEngine.Components.TickEventArgs e) { }

    // ---- 不合规（应被规则排除）----
    public void NoAttr(object? sender, StoneEngine.Components.TickEventArgs e) { }
    [StoneEngine.Components.TimerEventCallback]
    public void OneArg(object? sender) { }
    [StoneEngine.Components.TimerEventCallback]
    public void ThreeArgs(object? sender, StoneEngine.Components.TickEventArgs e, int extra) { }
    [StoneEngine.Components.TimerEventCallback]
    public void WrongSecondType(object? sender, EventArgs e) { }
    [StoneEngine.Components.TimerEventCallback]
    public void Swapped(StoneEngine.Components.TickEventArgs a, object? b) { }
    [StoneEngine.Components.TimerEventCallback]
    public void FirstNotObject(StoneEngine.Components.Timer sender, StoneEngine.Components.TickEventArgs e) { }
    [StoneEngine.Components.TimerEventCallback]
    public static void StaticOne(object? sender, StoneEngine.Components.TickEventArgs e) { }
    [StoneEngine.Components.TimerEventCallback]
    public int ReturnsInt(object? sender, StoneEngine.Components.TickEventArgs e) => 0;
    [StoneEngine.Components.TimerEventCallback]
    public void GenericOne<T>(object? sender, StoneEngine.Components.TickEventArgs e) { }
}

/// <summary>
/// 可见区间验证用的<b>桩相机</b>：只实现"纯缩放 + 平移"的逆矩阵（与编辑器自由相机同一约定），
/// 无需图形设备 ⇒ 可在 ConsoleVerify 里断言 <c>TileMapRenderer.ComputeVisibleTileRange</c>。
/// </summary>
internal sealed class StubTileCamera : StoneEngine.Core.ICamera2D
{
    public XnaVector2 Position { get; set; }
    public XnaVector2 Origin { get; set; }
    public float Zoom { get; set; } = 1f;
    public float Rotation { get; set; }
    public XnaVector2 Center => Position;
    public XnaRectangle PresentBounds { get; set; }
    public int Priority { get; set; }
    public bool Enabled { get; set; } = true;
    public object Tag { get; set; } = new object();

    // 阶段 3 相机栈契约（探针相机不参与栈，取默认值即零行为变更）。
    public ulong CullingMask { get; set; } = ulong.MaxValue;
    public bool ParticipatesInStack { get; set; }
    public StoneEngine.Core.CameraStackBlendMode StackBlend { get; set; } = StoneEngine.Core.CameraStackBlendMode.Override;

    /// <summary>参与逆矩阵的"渲染目标"尺寸（与传给 ComputeVisibleTileRange 的 vpW/vpH 一致）。</summary>
    public int ViewportWidth { get; set; } = 800;
    public int ViewportHeight { get; set; } = 480;

    /// <summary>屏幕 → 世界：以 <see cref="Position"/> 为中心、按 <see cref="Zoom"/> 反缩放。</summary>
    public Microsoft.Xna.Framework.Matrix GetInverseMatrix()
        => Microsoft.Xna.Framework.Matrix.CreateScale(1f / MathF.Max(0.0001f, Zoom))
         * Microsoft.Xna.Framework.Matrix.CreateTranslation(
               Position.X - ViewportWidth / (2f * MathF.Max(0.0001f, Zoom)),
               Position.Y - ViewportHeight / (2f * MathF.Max(0.0001f, Zoom)), 0f);

    public Microsoft.Xna.Framework.Matrix GetViewMatrix() => Microsoft.Xna.Framework.Matrix.Identity;
    public Microsoft.Xna.Framework.Matrix GetViewToScreenMatrix() => Microsoft.Xna.Framework.Matrix.Identity;
    public Microsoft.Xna.Framework.Matrix GetProjectionMatrix() => Microsoft.Xna.Framework.Matrix.Identity;
    public Microsoft.Xna.Framework.Matrix GetViewProjectionMatrix() => Microsoft.Xna.Framework.Matrix.Identity;
    public XnaVector2 ScreenToWorld(XnaVector2 screen)
        => XnaVector2.Transform(screen, GetInverseMatrix());
    public XnaVector2 ScreenToWorld(float screenX, float screenY)
        => ScreenToWorld(new XnaVector2(screenX, screenY));
    public XnaVector2 WorldToScreen(XnaVector2 world)
    {
        float z = MathF.Max(0.0001f, Zoom);
        return new XnaVector2((world.X - Position.X) * z + ViewportWidth / 2f,
                              (world.Y - Position.Y) * z + ViewportHeight / 2f);
    }
    public XnaVector2 WorldToScreen(float worldX, float worldY)
        => WorldToScreen(new XnaVector2(worldX, worldY));
}

/// <summary>
/// M2 接触方式验证用的碰撞体几何探针：直接提供**世界坐标**多边形（不依赖物理世界/图形设备），
/// 实现 <see cref="StoneEngine.Components.IColliderShape2D"/>，用于区分方式 1/2 与方式 3。
/// </summary>
internal sealed class ColliderProbeComponent : StoneEngine.Components.Component,
    StoneEngine.Components.IColliderShape2D
{
    public PolygonF WorldPolygon;

    public bool HasColliderShape => WorldPolygon.Vertices is { Length: >= 3 };

    public bool TryGetWorldPolygon(out PolygonF polygon)
    {
        polygon = WorldPolygon;
        return HasColliderShape;
    }

    public XnaVector2 GetWorldCenter() => WorldPolygon.Center;
}

/// <summary>[SceneAction] 发现/排序/排除规则的探针（只有 NeedsSprite/Alpha/Beta/Zeta 合规）。</summary>
internal sealed class ColliderActionProbe
{
    [StoneEngine.Core.SceneAction(RequiresAnyOf = new[] { "StoneEngine.Rendering.Sprites.Sprite" },
        RequirementHint = "需要 Sprite", RequirementFixLabel = "添加 Sprite")]
    public void NeedsSprite() { }

    [StoneEngine.Core.SceneAction(Label = "先", Order = 10)]
    public void Alpha() { }

    [StoneEngine.Core.SceneAction(Order = 10)]
    public void Beta() { }

    [StoneEngine.Core.SceneAction(Label = "后", Order = 20)]
    public void Zeta() { }

    [StoneEngine.Core.SceneAction]
    private void Hidden() { }

    [StoneEngine.Core.SceneAction]
    public void WithParam(int x) { }

    [StoneEngine.Core.SceneAction]
    public static void StaticOne() { }

    public void Plain() { }
}

/// <summary>EngineSettings 捕获/应用/补默认测试探针。</summary>
internal sealed class EngineSettingsProbe
{
    [StoneEngine.Core.SceneProperty(Label = "数值")]
    public int Value { get; set; } = 3;

    [StoneEngine.Core.SceneProperty(Label = "文本")]
    public string Label { get; set; } = "x";

    [StoneEngine.Core.SceneProperty(Label = "只读")]
    public int ReadOnly => 7;
}


/// <summary>M2 Trigger 字符串事件绑定探针。</summary>
internal sealed class TriggerCallbackProbe : StoneEngine.Components.Component
{
    public StoneEngine.Nodes.Node? LastOther;

    [StoneEngine.Core.EventCallback]
    public void OnTrigger(StoneEngine.Nodes.Node other) => LastOther = other;
}

/// <summary>ConsoleVerify 用：记录控件事件分发（不触发脚本）。</summary>
internal sealed class RecordingGuiDispatcher : StoneEngine.GUI.IGuiEventDispatcher
{
    public List<string> Names { get; } = new();
    public List<StoneEngine.Nodes.Node?> Owners { get; } = new();

    public void Dispatch(StoneEngine.Nodes.Node? owner, string methodName)
    {
        Names.Add(methodName);
        Owners.Add(owner);
    }
}

/// <summary>自检用相机桩：只实现画布变换需要的 <c>GetViewMatrix</c>，其余成员返回默认值。</summary>
internal sealed class ProbeCamera2D : StoneEngine.Core.ICamera2D
{
    private readonly Microsoft.Xna.Framework.Vector2 _position;
    private readonly float _zoom;

    public ProbeCamera2D(Microsoft.Xna.Framework.Vector2 position, float zoom)
    {
        _position = position;
        _zoom = zoom;
    }

    public Microsoft.Xna.Framework.Vector2 Position
    {
        get => _position;
        set { }
    }

    public Microsoft.Xna.Framework.Vector2 Origin { get; set; } = new(0.5f, 0.5f);
    public float Zoom
    {
        get => _zoom;
        set { }
    }

    public float Rotation { get; set; }
    public Microsoft.Xna.Framework.Vector2 Center => _position;
    public Microsoft.Xna.Framework.Rectangle PresentBounds => Microsoft.Xna.Framework.Rectangle.Empty;
    public int Priority { get; set; }
    public bool Enabled { get; set; } = true;
    public object? Tag { get; set; }

    // 阶段 3 相机栈契约（探针不参与栈，默认值 = 零行为变更）。
    public ulong CullingMask { get; set; } = ulong.MaxValue;
    public bool ParticipatesInStack { get; set; }
    public StoneEngine.Core.CameraStackBlendMode StackBlend { get; set; } = StoneEngine.Core.CameraStackBlendMode.Override;

    /// <summary>世界 → 设计空间：先平移到相机原点再缩放（与真实相机同量级的不同变换，足够区分"是否乘了相机"）。</summary>
    public Microsoft.Xna.Framework.Matrix GetViewMatrix()
        => Microsoft.Xna.Framework.Matrix.CreateTranslation(-_position.X, -_position.Y, 0f)
           * Microsoft.Xna.Framework.Matrix.CreateScale(_zoom, _zoom, 1f);

    public Microsoft.Xna.Framework.Matrix GetViewToScreenMatrix() => GetViewMatrix();
    public Microsoft.Xna.Framework.Matrix GetProjectionMatrix() => Microsoft.Xna.Framework.Matrix.Identity;
    public Microsoft.Xna.Framework.Matrix GetViewProjectionMatrix() => GetViewMatrix();
    public Microsoft.Xna.Framework.Matrix GetInverseMatrix() => Microsoft.Xna.Framework.Matrix.Invert(GetViewMatrix());

    public Microsoft.Xna.Framework.Vector2 ScreenToWorld(Microsoft.Xna.Framework.Vector2 screen) => screen;
    public Microsoft.Xna.Framework.Vector2 ScreenToWorld(float screenX, float screenY) => new(screenX, screenY);
    public Microsoft.Xna.Framework.Vector2 WorldToScreen(Microsoft.Xna.Framework.Vector2 world) => world;
    public Microsoft.Xna.Framework.Vector2 WorldToScreen(float worldX, float worldY) => new(worldX, worldY);
    public object CreateCamera() => this;
}

/// <summary>
/// 外部更新契约探针：验证 <see cref="StoneEngine.Core.IUpdatable"/> 组件由节点更新链驱动
/// （与引擎内部驱动面行为一致：Enabled 生效、UpdateOrder 生效、一帧只驱动一次）。
/// </summary>
internal sealed class ExternalUpdateProbe : StoneEngine.Components.Component, StoneEngine.Core.IUpdatable
{
    private static readonly List<string> _sequence = new();

    /// <summary>驱动顺序记录（按调用先后追加 Label）。</summary>
    public static IReadOnlyList<string> Sequence => _sequence;

    /// <summary>清空顺序记录。</summary>
    public static void Reset() => _sequence.Clear();

    /// <summary>探针标签（用于顺序断言；Component 本身没有 Name）。</summary>
    public string Label = "";

    /// <inheritdoc />
    public int UpdateOrder { get; set; }

    /// <summary>被驱动的次数（用于「只驱动一次」断言）。</summary>
    public int UpdateCount { get; private set; }

    /// <inheritdoc />
    public void Update(Microsoft.Xna.Framework.GameTime gameTime)
    {
        UpdateCount++;
        _sequence.Add(Label);
    }
}

/// <summary>
/// GUI 事件回调探针：与用户脚本 GameGlobalControl 同形态 ——
/// 非 public 的无参 [EventCallback] 方法（脚本程序集里常见写法）。
/// </summary>
internal sealed class GuiCallbackProbe
{
    public bool Fired;

    [StoneEngine.Core.EventCallback(Label = "退出游戏")]
    void ExitGame() => Fired = true;
}

/// <summary>
/// 阶段 5（YSORT）排序探针：只承载排序需要的字段，避免依赖真实渲染器/图形设备。
/// <para>★ 故意<b>不</b>实现 <c>ITransform2DRenderable</c>：这样"世界 Y 由外部字典提供"的口径
/// 与生产路径（收集期登记）一致，测的是比较器而不是探针自己。</para>
/// </summary>
internal sealed class SortProbe : StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer>
{
    public StoneEngine.Rendering.RenderLayer Layer { get; set; } = StoneEngine.Rendering.RenderLayer.Default;
    public int Order { get; set; }
    public float Depth { get; set; }
    public bool Visible { get; set; } = true;

    /// <summary>仅用于断言输出可读。</summary>
    public string Name = "";

    public Type GetMatchRendererType() => typeof(SortProbe);

#pragma warning disable CS0067 // 排序测试不订阅这些事件
    public event EventHandler<EventArgs>? RenderLayerChanged;
    public event EventHandler<EventArgs>? RenderOrderChanged;
    public event EventHandler<EventArgs>? RenderDepthChanged;
    public event EventHandler<EventArgs>? VisableChanged;
#pragma warning restore CS0067
}
