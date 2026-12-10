// StoneEngine项目 - 程序入口
//
// 前置条件：运行 StoneEngine.EnvironmentalVariableSetup.exe 设置 STONE_ENGINE_ROOT 环境变量
// 运行方式：在本目录执行 `dotnet run`，或用 VS 打开 SurvivorGame.slnx 按 F5

using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Runtime;
using EmptyProject;

var config = new GameStartConfig()
{
    VirtualResolution = new Size2(1280, 720),       // 设计（虚拟）分辨率（世界按此渲染，再适配进窗口）
    BackBufferWidth = 1024,                         // 启动时窗口/工作区宽度
    BackBufferHeight = 768,                         // 启动时窗口/工作区高度
    AdapterMode = ViewportAdapterMode.LetterBox,    // 信箱（保持比例留黑边）；Stretch 则拉伸铺满
    AllowUserResizing = false,                      // 不允许拖拽缩放窗口
    TargetFrameRate = 60,                            // 目标帧率60帧
    // 清屏色已从启动配置移除：它现在归场景所有（Scene.ScreenClearColor），
    // 见 GameScene.Initialize()。子场景可覆盖父场景的清屏色。
};
RuntimeHost.RunCustom<MyGame>(config);
