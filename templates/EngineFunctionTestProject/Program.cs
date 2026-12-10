using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Runtime;
using GameDemo;

// 启动前传入配置：虚拟分辨率 + 窗口大小等。未列出的字段等同于 EngineStartConfig.Default（与引擎原构造函数写死值一致）。
// 若要把所有参数都交给引擎默认，可简化为 RuntimeHost.RunCustom<Demo>();
var config = new GameStartConfig
{
    VirtualResolution = new Size2(1280, 720),   // 设计分辨率（世界按此渲染，再适配进窗口）
    BackBufferWidth = 1024,                      // 启动时窗口/工作区宽度
    BackBufferHeight = 768,                      // 启动时窗口/工作区高度
    AdapterMode = ViewportAdapterMode.LetterBox, // 信箱（保持比例留黑边）；Stretch 则拉伸铺满
    AllowUserResizing = true,                    // 允许拖拽缩放窗口
    TargetFrameRate = 60
};

RuntimeHost.RunCustom<Demo>(config);
