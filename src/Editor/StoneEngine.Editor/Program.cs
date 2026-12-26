using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Editor;

namespace StoneEngine.Editor
{
    /// <summary>编辑器启动配置：引擎窗口配置 + 冒烟自测参数。</summary>
    public sealed class EditorOptions
    {
        /// <summary>引擎启动配置（窗口/虚拟分辨率等）。</summary>
        public GameStartConfig Config { get; set; } = new()
        {
            WindowTitle = "StoneEngine Editor",
            VirtualResolution = new Size2(1463, 818),
            BackBufferWidth = 1463,
            BackBufferHeight = 818,
            AdapterMode = ViewportAdapterMode.LetterBox,
            AllowUserResizing = true,
            SynchronizeWithVerticalRetrace = true,
            TargetFrameRate = 60,
        };

        /// <summary>冒烟模式：运行此帧数后自动退出（&gt;0 开启，0=正常交互模式）。</summary>
        public int SmokeFrames { get; set; }

        /// <summary>自检模式：启动时跑一遍内容管线端到端自检（建工程→导入纹理→场景绑定→断言），随后进入冒烟。</summary>
        public bool SelfCheck { get; set; }

        /// <summary>
        /// 场景标签自检（<c>--selfcheck-tabs</c>）：建临时工程 → 走真实标签 API（打开/切换/关闭/去重/入口固定），
        /// 断言后退出。与 <see cref="SelfCheck"/> 独立：它只验标签层，不碰内容管线。
        /// </summary>
        public bool TabsSelfCheck { get; set; }

        /// <summary>
        /// 模板 P2 自检（<c>--selfcheck-tpl</c>）：建临时工程走"另存为模板→实例化→模板标签保存→同步→拆离"全链路。
        /// </summary>
        public bool TplSelfCheck { get; set; }

        /// <summary>节点引用自检（<c>--selfcheck-noderef</c>）：子场景引用父场景节点的创建/覆盖/隔离/删除清理。</summary>
        public bool NodeRefSelfCheck { get; set; }

        /// <summary>禁用子场景回归（<c>--selfcheck-disabled</c>）：禁用期间在共享标签编辑 → 启用后主场景可见。</summary>
        public bool DisabledSelfCheck { get; set; }

        /// <summary>场景外部改动/原子写回归（<c>--selfcheck-stamp</c>）。</summary>
        public bool StampSelfCheck { get; set; }

        /// <summary>关卡槽回归（<c>--selfcheck-levelslot</c>）：只挂预览关/切换隔离/运行期挂卸。</summary>
        public bool LevelSlotSelfCheck { get; set; }

        /// <summary>关卡槽取证（<c>--level-shot</c>）：保留"外壳+预览关"现场配合 <c>--shot</c>。</summary>
        public bool LevelSlotShot { get; set; }

        /// <summary>清理自检/构建临时产物（<c>--clean-artifacts</c>；默认 dry-run，<c>--clean-apply</c> 才删）。</summary>
        public bool CleanArtifacts { get; set; }

        /// <summary>清理时只删除早于 N 天的项（默认 1）。</summary>
        public int CleanOlderThanDays { get; set; } = 1;

        /// <summary>是否真正执行删除（<c>--clean-apply</c>）。</summary>
        public bool CleanApply { get; set; }

        /// <summary>禁用态取证（<c>--disabled-shot</c>）：保留"禁用子场景 + 共享标签"现场配合 <c>--shot</c>。</summary>
        public bool DisabledShot { get; set; }

        /// <summary>
        /// 模板取证（<c>--tpl-shot</c>）：跑同一套模板自检但保留现场（实例 + [模板] 标签），配合 <c>--shot</c> 抓图。
        /// </summary>
        public bool TplShot { get; set; }

        /// <summary>
        /// 标签栏取证（<c>--tabs-shot</c>）：建临时工程并留下"入口标签 + 普通标签"的现场，
        /// 配合 <c>--shot</c> 抓真实帧核对标签栏排版（不删除临时工程、不清理标签）。
        /// </summary>
        public bool TabsShot { get; set; }

        /// <summary>
        /// 图层管理面板取证（<c>--layers-shot</c>）：把「图层管理」面板常开，
        /// 配合 <c>--shot</c> 抓真实帧核对表格列（含 2026-12-12 新增的「Y排序」列）是否排版正确。
        /// </summary>
        public bool LayersShot { get; set; }

        /// <summary>UI 编辑模式取证（<c>--gui-edit</c>）：启动后对 <c>--select</c> 的 GUIDesktop 进入界面编辑，
        /// 配合 <c>--viewport-shot</c> 抓"编辑态视口"（核对 UI 与选择框是否同一坐标）。</summary>
        public bool GuiEditShot { get; set; }

        /// <summary>视口 RT 尺寸覆盖（<c>--viewport-size=1280x720</c>）：取证时让视口 RT 与设计分辨率同尺寸，
        /// 从而可与 Player 的 <c>--shot</c> 做逐像素对比。</summary>
        public Microsoft.Xna.Framework.Point? ViewportSizeOverride { get; set; }

        /// <summary>隐藏编辑器网格（<c>--hide-grid</c>）：像素对比取证时去掉叠加层干扰。</summary>
        public bool HideGrid { get; set; }

        /// <summary>取证：启动后打开指定面板（engine / project / layers），配合 --shot 抓整窗。</summary>
        public string? PanelShot { get; set; }

        /// <summary>取证：强制 UI 文本超采样因子（<c>--ui-text-ss=N</c>；1 = 关闭，复现旧行为）。</summary>
        public int UiTextSupersample { get; set; }

        /// <summary>取证：失焦续帧测试（<c>--repaint-test=N</c>）：跑 N 帧后统计渲染/续帧数并据此定退出码。</summary>
        public int RepaintTestFrames { get; set; }

        /// <summary>界面缩放覆盖（<c>--ui-scale=1.5</c>；0 = 按 Windows DPI 自动）。</summary>
        public float UiScale { get; set; }

        /// <summary>
        /// 瓦片编辑取证模式（<c>--tile-shot</c>）：把瓦片编辑面板与视口叠加层留在第 30 帧整屏截图里。
        /// <para>
        /// 默认（关）不让它们进截图，因为瓦片编辑模式会按设计<b>隐藏背景网格</b>，
        /// 「视口中心区非黑」会从 1117 掉到约 200 —— 那条断言本来是量"场景真的渲染进视口"的，
        /// 让它长期在低基线跑会悄悄退化。取证时按模式给出对应的（更低但明确记录的）下限。
        /// </para>
        /// </summary>
        public bool TileShot { get; set; }

        /// <summary>
        /// 整屏截图输出路径（<c>--shot=&lt;png&gt;</c>，配合 <c>--smoke=N</c> 使用）：
        /// 冒烟退出前抓一张真实帧，用于 UI 改动的视觉核对（不启动自检流程，几十帧即可）。
        /// </summary>
        public string? ShotPath { get; set; }

        /// <summary>
        /// 视口 RT 截图输出路径（<c>--viewport-shot=&lt;png&gt;</c>，配合 <c>--smoke=N</c>）：
        /// 在"世界 → UI → 叠加层"全部画完之后，把<b>视口 RT</b>原样存成 PNG。
        /// <para>
        /// ★ 与 <see cref="ShotPath"/> 的区别：整窗截图受 ImGui 布局/面板遮挡影响（视口可能被别的
        /// 面板标签盖住），而视口 RT 就是视口里真实呈现的那张图，UI 像素坐标可直接量。
        /// </para>
        /// </summary>
        public string? ViewportShotPath { get; set; }

        /// <summary>
        /// 统一取证入口（<c>--capture=window:<png></c> / <c>viewport:<png></c> / <c>panel:engine:<png></c>）：
        /// 等价于旧的 --shot / --viewport-shot + --panel，新脚本建议统一用它。
        /// </summary>
        public string? CaptureSpec { get; set; }

        /// <summary>MSDF 取证（<c>--msdf-demo=&lt;png&gt;</c>）：多档字号渲染同一段文字并存图。</summary>
        public string? MsdfDemoPath { get; set; }

        /// <summary>GUI 文本改用 MSDF 渲染（<c>--msdf-ui</c>，opt-in；需 tools/msdf-assets 图集）。</summary>
        public bool MsdfUi { get; set; }

        /// <summary>仓库根（取证脚本定位 tools/msdf-assets 用）。</summary>
        public string? StoneRoot { get; set; }

        /// <summary>
        /// 启动时按名字选中节点（<c>--select=&lt;节点名&gt;</c>）：取证/回归用。
        /// <para>配合 <see cref="ProjectPath"/>：选中 GUIDesktop 节点后视口就会显示该界面。</para>
        /// </summary>
        public string? SelectNodeName { get; set; }

        /// <summary>启动后打开指定骨骼资产（.skel/.skelb）的只读预览面板（<c>--skeleton-viewer=&lt;path&gt;</c>；取证/回归用）。</summary>
        public string? SkeletonViewerPath { get; set; }

        /// <summary>启动后从指定骨骼资产生成骨骼状态机（.asm）并打开图编辑器（<c>--skeletal-state-machine=&lt;.skel 路径&gt;</c>；取证/回归用）。</summary>
        public string? SkeletalStateMachineSkeletonPath { get; set; }

        /// <summary>启动后请求打开「选择 Spine 版本」modal（<c>--spine-import-version-shot</c>；UI 取证/回归用）。</summary>
        public bool SpineImportVersionShot { get; set; }

        /// <summary>
        /// 相机取景诊断（<c>--probe-camera</c>）：打印主相机 <c>Bounds/Zoom/呈现变换/视锥四角</c>
        /// 与编辑器自由相机的 <c>Bounds/Zoom</c>，用于核对「取景框 == 实际渲染范围」。
        /// </summary>
        public bool ProbeCamera { get; set; }

        /// <summary>
        /// 启动时直接打开的工程路径（<c>--project=&lt;.smgproj&gt;</c>）。
        /// <para>取证/回归用：不弹"打开工程"对话框，等价于用户点「文件 → 打开工程…」。</para>
        /// </summary>
        public string? ProjectPath { get; set; }

        /// <summary>
        /// 线性色彩工作流（<c>--linear</c>）：纹理 sRGB→线性、场景链 HDR、输出 tonemap。
        /// 默认关闭（Legacy = 历史行为）。这是<b>启动期</b>决策：切换需重启编辑器。
        /// </summary>
        public bool LinearColorSpace { get; set; }

        /// <summary>曝光倍数（<c>--exposure=1.5</c>；仅 Linear 模式生效，tonemap 之前乘上去）。</summary>
        public float? Exposure { get; set; }

        /// <summary>tonemap 曲线（<c>--tonemap=reinhard|aces|off</c>；仅 Linear 模式生效）。</summary>
        public string? Tonemap { get; set; }

        /// <summary>
        /// Opt-in 场景属性手势合并（<c>--coalesce-property-edits</c>）：一次连续拖拽/文本输入手势
        /// 只生成一条撤销；默认关闭以保持旧「每帧一条命令」行为。离散字段与容器子字段不受影响。
        /// </summary>
        public bool CoalescePropertyEdits { get; set; }

        /// <summary>
        /// 「新建瓦片地图」对话框取证（<c>--tilemap-create-shot</c>）：
        /// 启动时创建一个无数据 TileMap 探针并打开对话框，配合 <c>--shot</c> 抓真实帧核对排版。
        /// 仅用于 UI 取证，不写场景、不绑定资产。
        /// </summary>
        public bool TileMapCreateShot { get; set; }

        /// <summary>
        /// 「无图集单色兜底」渲染取证（<c>--tilemap-fallback-shot</c>）：
        /// 启动时创建一张无瓦片集、已写入 GID 的内存地图并进入编辑模式，
        /// 若干帧后打印渲染器的 <c>DebugFallbackTiles</c> / 累计绘制增量。
        /// </summary>
        public bool TileMapFallbackShot { get; set; }

        /// <summary>
        /// 播放态取证（<c>--play-shot</c>）：启动后立即进入 F6 视口预览并保持，
        /// 配合 <c>--smoke=N --shot=&lt;png&gt;</c> 抓"运行时遮罩 + 视口镂空"的真实帧。
        /// </summary>
        public bool PlayShot { get; set; }

        /// <summary>全局异常守卫端到端验证（<c>--exception-guard-test</c>，仅取证）：F6 注入一次运行时异常，验证弹窗+停播+编辑器存活。</summary>
        public bool ExceptionGuardTest { get; set; }

    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            var options = new EditorOptions();
            string? buildTarget = null;
            string? buildConfig = null;
            string? buildProfile = null;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                int frames;
                if (arg.Equals("--build", StringComparison.OrdinalIgnoreCase))
                {
                    buildTarget = i + 1 < args.Length ? args[++i] : string.Empty;
                    continue;
                }
                if (arg.StartsWith("--build=", StringComparison.OrdinalIgnoreCase))
                {
                    buildTarget = arg["--build=".Length..];
                    continue;
                }
                if (arg.Equals("--config", StringComparison.OrdinalIgnoreCase))
                {
                    buildConfig = i + 1 < args.Length ? args[++i] : null;
                    continue;
                }
                if (arg.StartsWith("--config=", StringComparison.OrdinalIgnoreCase))
                {
                    buildConfig = arg["--config=".Length..];
                    continue;
                }
                if (arg.Equals("--profile", StringComparison.OrdinalIgnoreCase))
                {
                    buildProfile = i + 1 < args.Length ? args[++i] : null;
                    continue;
                }
                if (arg.StartsWith("--profile=", StringComparison.OrdinalIgnoreCase))
                {
                    buildProfile = arg["--profile=".Length..];
                    continue;
                }
                if (arg.StartsWith("--smoke=", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(arg["--smoke=".Length..], out frames) && frames > 0)
                {
                    options.SmokeFrames = frames;
                }
                if (arg.Equals("--selfcheck", StringComparison.OrdinalIgnoreCase))
                {
                    options.SelfCheck = true;
                    if (options.SmokeFrames == 0) options.SmokeFrames = 90; // 自检默认跑 90 帧供截图断言
                }
                // 场景标签自检：只验标签层（打开/切换/关闭/去重/入口固定），跑完即退
                if (arg.Equals("--selfcheck-tabs", StringComparison.OrdinalIgnoreCase))
                {
                    options.TabsSelfCheck = true;
                    if (options.SmokeFrames == 0) options.SmokeFrames = 12;
                }
                // 关卡槽回归
                if (arg.Equals("--selfcheck-levelslot", StringComparison.OrdinalIgnoreCase))
                {
                    options.LevelSlotSelfCheck = true;
                    if (options.SmokeFrames == 0) options.SmokeFrames = 20;
                }
                // 关卡槽取证：保留现场供 --shot
                if (arg.Equals("--level-shot", StringComparison.OrdinalIgnoreCase))
                {
                    options.LevelSlotShot = true;
                    if (options.SmokeFrames == 0) options.SmokeFrames = 40;
                }
                // 场景外部改动 + 原子写回归
                if (arg.Equals("--selfcheck-stamp", StringComparison.OrdinalIgnoreCase))
                {
                    options.StampSelfCheck = true;
                    if (options.SmokeFrames == 0) options.SmokeFrames = 18;
                }
                // 禁用子场景 + 共享标签编辑回归
                if (arg.Equals("--selfcheck-disabled", StringComparison.OrdinalIgnoreCase))
                {
                    options.DisabledSelfCheck = true;
                    if (options.SmokeFrames == 0) options.SmokeFrames = 18;
                }
                // 禁用态取证：保留现场供 --shot
                if (arg.Equals("--disabled-shot", StringComparison.OrdinalIgnoreCase))
                {
                    options.DisabledShot = true;
                    if (options.SmokeFrames == 0) options.SmokeFrames = 40;
                }
                // 节点引用自检：子场景 → 直接父场景
                if (arg.Equals("--selfcheck-noderef", StringComparison.OrdinalIgnoreCase))
                {
                    options.NodeRefSelfCheck = true;
                    if (options.SmokeFrames == 0) options.SmokeFrames = 16;
                }
                // 模板 P2 自检：另存为模板/实例化/模板标签/同步/拆离
                if (arg.Equals("--selfcheck-tpl", StringComparison.OrdinalIgnoreCase))
                {
                    options.TplSelfCheck = true;
                    if (options.SmokeFrames == 0) options.SmokeFrames = 14;
                }
                // 模板取证：与 --selfcheck-tpl 同套流程，保留现场供 --shot
                if (arg.Equals("--tpl-shot", StringComparison.OrdinalIgnoreCase))
                {
                    options.TplShot = true;
                    if (options.SmokeFrames == 0) options.SmokeFrames = 40;
                }
                // 标签栏取证：跑同一套自检但保留现场，供 --shot 抓真实帧
                if (arg.Equals("--tabs-shot", StringComparison.OrdinalIgnoreCase))
                {
                    options.TabsShot = true;
                    if (options.SmokeFrames == 0) options.SmokeFrames = 30;
                }
                // 视口 RT 尺寸覆盖（取证：让编辑器视口与 Player 同尺寸做逐像素对比）
                if (arg.StartsWith("--viewport-size=", StringComparison.OrdinalIgnoreCase))
                {
                    string spec = arg["--viewport-size=".Length..];
                    string[] parts = spec.Split((char)'x', (char)'X');
                    if (parts.Length == 2 && int.TryParse(parts[0], out int vw) && int.TryParse(parts[1], out int vh) && vw > 0 && vh > 0)
                        options.ViewportSizeOverride = new Microsoft.Xna.Framework.Point(vw, vh);
                }
                if (arg.Equals("--hide-grid", StringComparison.OrdinalIgnoreCase))
                    options.HideGrid = true;
                // 截图请求至少留足帧数：抓屏在 SmokeFrames-3 触发，再等一帧 ImGui 落盘，
                // 帧数太少会偶发"进程已退出但图没写出来"（实测 --smoke=100 偶发）。
                if (arg.StartsWith("--shot=", StringComparison.OrdinalIgnoreCase)
                    || arg.StartsWith("--viewport-shot=", StringComparison.OrdinalIgnoreCase)
                    || arg.StartsWith("--capture=", StringComparison.OrdinalIgnoreCase))
                {
                    if (options.SmokeFrames > 0 && options.SmokeFrames < 20) options.SmokeFrames = 120;
                }                if (arg.Equals("--msdf-ui", StringComparison.OrdinalIgnoreCase))
                    options.MsdfUi = true;
                if (arg.StartsWith("--msdf-demo=", StringComparison.OrdinalIgnoreCase))
                {
                    options.MsdfDemoPath = arg["--msdf-demo=".Length..].Trim();
                    if (options.SmokeFrames < 20) options.SmokeFrames = 30;
                }
                if (arg.Equals("--stone-root", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    options.StoneRoot = args[++i];
                if (arg.StartsWith("--stone-root=", StringComparison.OrdinalIgnoreCase))
                    options.StoneRoot = arg["--stone-root=".Length..];
                if (arg.StartsWith("--capture=", StringComparison.OrdinalIgnoreCase))
                {
                    options.CaptureSpec = arg["--capture=".Length..];
                    // 注意：Windows 路径自身含 ':'（D:\...），只按**第一个** ':' 切目标类型，剩余整段就是路径。
                    int firstColon = options.CaptureSpec.IndexOf(':');
                    if (firstColon > 0)
                    {
                        string kind = options.CaptureSpec[..firstColon].Trim().ToLowerInvariant();
                        string rest = options.CaptureSpec[(firstColon + 1)..].Trim();
                        switch (kind)
                        {
                            case "window":
                                options.ShotPath = rest;
                                break;
                            case "viewport":
                                options.ViewportShotPath = rest;
                                break;
                            case "panel":
                            {
                                int secondColon = rest.IndexOf(':');
                                if (secondColon > 0)
                                {
                                    options.PanelShot = rest[..secondColon].Trim().ToLowerInvariant();
                                    options.ShotPath = rest[(secondColon + 1)..].Trim();
                                }
                                else
                                {
                                    Console.Error.WriteLine("[CLI] --capture=panel 需要 panel:<id>:<png>：" + arg);
                                }
                                break;
                            }
                            default:
                                Console.Error.WriteLine("[CLI] --capture 目标无效（window|viewport|panel:<id>）：" + arg);
                                break;
                        }
                        if (options.SmokeFrames == 0) options.SmokeFrames = 120;
                    }
                }                if (arg.StartsWith("--ui-scale=", StringComparison.OrdinalIgnoreCase)
                    && float.TryParse(arg["--ui-scale=".Length..], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float uiScale) && uiScale > 0f)
                    options.UiScale = uiScale;
                if (arg.StartsWith("--repaint-test=", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(arg["--repaint-test=".Length..], out int rp) && rp > 0)
                {
                    options.RepaintTestFrames = rp;
                    if (options.SmokeFrames < rp) options.SmokeFrames = rp;
                }
                if (arg.StartsWith("--ui-text-ss=", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(arg["--ui-text-ss=".Length..], out int ss))
                    options.UiTextSupersample = ss;   // -1 = 关闭补偿（旧行为）；0 = 自动；>0 = 强制过采样倍率
                if (arg.StartsWith("--panel=", StringComparison.OrdinalIgnoreCase))
                    options.PanelShot = arg["--panel=".Length..].Trim().ToLowerInvariant();
                // UI 编辑模式取证：进入界面编辑 + 抓视口 RT（核对 UI 与选择框坐标）
                if (arg.Equals("--gui-edit", StringComparison.OrdinalIgnoreCase))
                {
                    options.GuiEditShot = true;
                    if (options.SmokeFrames == 0) options.SmokeFrames = 60;
                }
                // 图层管理面板取证：面板常开 + 抓真实帧（核对表格列排版）
                if (arg.Equals("--layers-shot", StringComparison.OrdinalIgnoreCase))
                {
                    options.LayersShot = true;
                    if (options.SmokeFrames == 0) options.SmokeFrames = 30;
                }
                // 取证模式：把瓦片编辑面板/叠加层留在第 30 帧整屏截图里（默认回归不这么做 ——
                // 瓦片模式会按设计隐藏背景网格，视口中心区的非黑计数会从 1117 掉到约 200，
                // 那条"场景真的渲染进视口"的断言就不再是原来的强度了）。
                if (arg.Equals("--tile-shot", StringComparison.OrdinalIgnoreCase))
                    options.TileShot = true;
                // 「新建瓦片地图」对话框取证：启动即打开（配合 --shot 抓真实帧）
                if (arg.Equals("--tilemap-create-shot", StringComparison.OrdinalIgnoreCase))
                    options.TileMapCreateShot = true;
                // 「无图集单色兜底」渲染取证：打印渲染器的兜底提交计数
                if (arg.Equals("--tilemap-fallback-shot", StringComparison.OrdinalIgnoreCase))
                    options.TileMapFallbackShot = true;
                if (arg.Equals("--exception-guard-test", StringComparison.OrdinalIgnoreCase))
                    options.ExceptionGuardTest = true;
                // 播放态取证：进入 F6 并保持，配合 --shot 抓运行时遮罩的真实帧。
                if (arg.Equals("--play-shot", StringComparison.OrdinalIgnoreCase))
                    options.PlayShot = true;
                // 透视渲染探针：F6 + 自建 Sprite + 透视相机（配合 --shot 回读像素）。
                // UI 取证：冒烟退出前把整屏存成 PNG（配合 --smoke=N；不跑自检流程）。
                if (arg.StartsWith("--shot=", StringComparison.OrdinalIgnoreCase))
                    options.ShotPath = arg["--shot=".Length..];
                // 视口 RT 截图（不受 ImGui 布局影响，UI 像素可直接量）
                if (arg.StartsWith("--viewport-shot=", StringComparison.OrdinalIgnoreCase))
                    options.ViewportShotPath = arg["--viewport-shot=".Length..];
                // 启动即打开工程（取证/回归；不弹对话框）
                if (arg.StartsWith("--project=", StringComparison.OrdinalIgnoreCase))
                    options.ProjectPath = arg["--project=".Length..];
                // 启动即按名选中节点（配合 --project / --viewport-shot 取证）
                if (arg.StartsWith("--select=", StringComparison.OrdinalIgnoreCase))
                    options.SelectNodeName = arg["--select=".Length..];
                // 启动后打开只读骨骼预览面板（配对 --project / --smoke / --shot 做 UI 取证）
                if (arg.StartsWith("--skeleton-viewer=", StringComparison.OrdinalIgnoreCase))
                    options.SkeletonViewerPath = arg["--skeleton-viewer=".Length..];
                if (arg.StartsWith("--skeletal-state-machine=", StringComparison.OrdinalIgnoreCase))
                    options.SkeletalStateMachineSkeletonPath = arg["--skeletal-state-machine=".Length..];
                if (arg.Equals("--probe-camera", StringComparison.OrdinalIgnoreCase))
                    options.ProbeCamera = true;
                if (arg.Equals("--spine-import-version-shot", StringComparison.OrdinalIgnoreCase))
                    options.SpineImportVersionShot = true;
                if (arg.Equals("--clean-artifacts", StringComparison.OrdinalIgnoreCase))
                    options.CleanArtifacts = true;
                if (arg.Equals("--clean-apply", StringComparison.OrdinalIgnoreCase))
                {
                    options.CleanArtifacts = true;
                    options.CleanApply = true;
                }
                if (arg.StartsWith("--older-than=", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(arg["--older-than=".Length..], out int cleanDays) && cleanDays >= 0)
                    options.CleanOlderThanDays = cleanDays;
                if (arg.Equals("--shot", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    options.ShotPath = args[++i];
                if (arg.Equals("--linear", StringComparison.OrdinalIgnoreCase))
                    options.LinearColorSpace = true;
                if (arg.Equals("--coalesce-property-edits", StringComparison.OrdinalIgnoreCase))
                    options.CoalescePropertyEdits = true;
                if (arg.StartsWith("--exposure=", StringComparison.OrdinalIgnoreCase)
                    && float.TryParse(arg["--exposure=".Length..],
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out float exposure))
                    options.Exposure = exposure;
                if (arg.StartsWith("--tonemap=", StringComparison.OrdinalIgnoreCase))
                    options.Tonemap = arg["--tonemap=".Length..];
            }

            // ★ 自检/构建临时产物清理：默认 dry-run 报告；--clean-apply 才真正删除。
            if (options.CleanArtifacts)
            {
                Environment.ExitCode = StoneEngine.Editor.Data.ArtifactCleanerCli.Run(
                    options.CleanApply, options.CleanOlderThanDays);
                return;
            }

            // ★ 无头构建：不启动编辑器窗口/游戏循环（CI / 命令行复验 / Player 冒烟前置）。
            if (buildTarget != null)
            {
                // headless 构建也要吃 CLI 渲染参数：否则 --build ... --linear 出来的包仍是 Legacy。
                ApplyRenderingOptions(options);
                Environment.ExitCode = StoneEngine.Editor.Play.HeadlessBuild.Run(buildTarget, buildConfig, buildProfile);
                return;
            }
            
            // ★ 播放态取证需要足够帧数：首帧构建预览场景会累积多次 Update，
            //   smoke 帧数太小时会在第一次 Draw 之前就用完（截图永远不落盘，实测踩过）。
            if (options.PlayShot && options.SmokeFrames < 120)
            {
                options.SmokeFrames = 120;
            }

            // 色彩工作流必须在 RenderManager 构造（EngineGame.Initialize）之前定下来：
            // 它决定图层 RT 格式与纹理解码方式，属于启动期配置。
            // ★ 放在 --build 分支之前：headless 构建同样要能带渲染参数出包。
            ApplyRenderingOptions(options);

            new EditorApp(options).Run();
        }

        /// <summary>把 CLI 渲染参数写到运行时设置（启动期、RenderManager 构造之前）。</summary>
        private static void ApplyRenderingOptions(EditorOptions options)
        {
            if (options.LinearColorSpace)
            {
                RenderingSettings.Current.ColorSpace = ColorSpaceMode.Linear;
            }
            if (options.Exposure.HasValue)
            {
                RenderingSettings.Current.Exposure = options.Exposure.Value;
            }
            if (!string.IsNullOrWhiteSpace(options.Tonemap))
            {
                RenderingSettings.Current.Tonemap = options.Tonemap.Trim().ToLowerInvariant() switch
                {
                    "off" or "none" => TonemapMode.Off,
                    "aces" => TonemapMode.Aces,
                    _ => TonemapMode.Reinhard,
                };
            }
        }
    }
}
