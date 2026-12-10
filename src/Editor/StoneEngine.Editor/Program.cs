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
            VirtualResolution = new Size2(1600, 900),
            BackBufferWidth = 1600,
            BackBufferHeight = 900,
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
        /// 线性色彩工作流（<c>--linear</c>）：纹理 sRGB→线性、场景链 HDR、输出 tonemap。
        /// 默认关闭（Legacy = 历史行为）。这是<b>启动期</b>决策：切换需重启编辑器。
        /// </summary>
        public bool LinearColorSpace { get; set; }

        /// <summary>曝光倍数（<c>--exposure=1.5</c>；仅 Linear 模式生效，tonemap 之前乘上去）。</summary>
        public float? Exposure { get; set; }

        /// <summary>tonemap 曲线（<c>--tonemap=reinhard|aces|off</c>；仅 Linear 模式生效）。</summary>
        public string? Tonemap { get; set; }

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
                // 播放态取证：进入 F6 并保持，配合 --shot 抓运行时遮罩的真实帧。
                if (arg.Equals("--play-shot", StringComparison.OrdinalIgnoreCase))
                    options.PlayShot = true;
                // 透视渲染探针：F6 + 自建 Sprite + 透视相机（配合 --shot 回读像素）。
                // UI 取证：冒烟退出前把整屏存成 PNG（配合 --smoke=N；不跑自检流程）。
                if (arg.StartsWith("--shot=", StringComparison.OrdinalIgnoreCase))
                    options.ShotPath = arg["--shot=".Length..];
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