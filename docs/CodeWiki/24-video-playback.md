# 24. 视频播放（MediaPlayer / VideoPlayer 基类 / VideoClip / FFmpeg）

`StoneEngine.Video` 是引擎的功能模块（ID = `video`，可选）：把视频解码为实时 GPU 纹理，
并让视频画面成为普通 `Sprite` 渲染对象，因而自然接入图层、排序、变换、颜色以及
`Tex2DMaterial`（自定义 Shader / Effect / 材质参数）。本文介绍结构、使用方法、格式支持、
资源/场景/打包接线与限制。

## 1. 能力一览

- **`VideoPlayer` 抽象基类**：继承 `Sprite`，实现视频/音频解码、实时纹理上传、播放状态机与音频输出钩子；
  支持 `Play / Pause / Stop / Seek / Loop / PlaybackSpeed / Volume`，`PlayOnStart`、`UpdateOrder` 等。
  **已改为 `abstract`，不再标注 `[UniqueComponent]`、不再注册为可添加组件**，也不提供旧场景 `VideoPlayer` 实例的兼容；
  它只作为 `MediaPlayer` 的基类（其受保护 virtual 音频钩子允许子类替换音频输出而不复制视频逻辑）；
- **`MediaPlayer` 组件（唯一/统一视频播放入口）**：`sealed`，继承 `VideoPlayer` 并标注 `[UniqueComponent]`，把视频放映与
  `AudioSource` 音频语义合并到一个组件：装载视频时自动拆分视频轨与音频轨，音频经 `AudioSystem.PlayDynamic`
  接入现有声道池；检查器按「Video」「Audio」两组分别编辑，同一节点不能重复添加该组件；
  **编辑器的「添加组件」菜单只显示 `MediaPlayer`，不显示 `VideoPlayer`**；
- **当前帧纹理**：`video.CurrentFrameTexture`（等同于 `Sprite.Texture`）是标准 MonoGame
  `Texture2D`（RGBA8888，线性工作流下为 `ColorSRgb`）。每解码一帧就原地写入同一张纹理；
  可直接作为 `Shader` 的 `MainTex` / `Texture` / `SpriteTexture`，或 `SpriteBatch.Draw`、`Effect.SetValue` 的输入；
- **`VideoClip`**：已探测的媒体剪辑（宽高、片长、帧率、编码器、容器、码率、是否有音频轨），
  多个播放器可共享同一剪辑，各自创建独立解码会话；本身不持有 GPU 资源；
- **`VideoClipLoader`**：`IAssetLoader<VideoClip>`，接入 `IResourceManager`；`assets.json`
  中类型为 `VideoClip`，与纹理/音频一样按名称、缓存、引用计数和异步预载流程工作；
- **`IVideoDecoder`**：可替换的视频解码器接口；当前实现 `FFmpegVideoDecoder` 基于 FFmpeg 8.1
  （libavformat / libavcodec / libswscale）做软件解码，不依赖 FFmpeg 类型的公共 API；
  音频轨由 `FFmpegAudioDecoder`（libswresample）解码为 48 kHz / 立体声 / 16-bit PCM；
- **场景与编辑器**：`MediaPlayer.ClipName` 带 `[SceneProperty(AssetType = Video)]`，检查器显示视频资产下拉；
  `Play/Pause/Stop` 带 `[SceneMethod]`，检查器可点击试播。场景装载时由 `SceneVideoBinder` 自动按名绑定；
- **模块化**：模块程序集经 `[ModuleInitializer]` 自注册 `VideoEngineModule`；Player 按 `game.json.EnabledModules`
  动态加载/裁剪，Editor 全量宿主显式提前触发注册。禁用 Video 时工程不输出其 DLL 与 FFmpeg 绑定/原生库。
- **完整时间缩放**：`VideoPlayer` 实现 `ITimeScaleAware`，由 `SceneManager → Scene → NodeTree` 链传递
  「场景/子场景 TimeScale × 祖先节点 TimeScale 模式累计」的 `EffectiveTimeScale`；视频时钟使用缩放后的
  GameTime，音频设备则用同一因子做 PCM 重采样（任意正倍率），因此降低/提高游戏时间缩放（含冻结 0×、
  慢动作低于 0.5×、节点级缩放）时，画面与声音同速变化；详见 §3.6。

音频：整个音轨在装载时一次性解码为 PCM 并缓存（非流式），通过 `AudioSystem.PlayDynamic` 绑定声道池
（无 AudioSystem 时由基类直连 `DynamicSoundEffectInstance` 回退）与视频时钟一起播放/暂停/停止/跳转/循环；
无音频轨、无音频设备或解码失败时自动静音降级。视频播放不含字幕/多音轨切换；细节见 §3.4/§3.5。

## 2. 快速开始

### 2.1 场景/编辑器使用

1. 新建工程时勾选 **视频**（已有工程：项目 → 引擎功能模块… → 视频 → 保存；修改模块后需重新 F5 构建）；
2. 把 `.mp4` / `.mov` / `.webm` / `.mkv` / `.avi` 等文件放进 `Content/`（可通过编辑器导入/拖入），
   资源扫描自动将其归类为「视频」，`assets.json` 写入 `"type": "VideoClip"`；
3. 在节点上添加 **媒体播放器（`StoneEngine.Video.MediaPlayer`）** 组件（「添加组件」菜单已不再列出 `VideoPlayer`）；
   在「视频」下拉选资产；
4. 其余表现与 Sprite 一致：`Layer/Order/Depth/Position/Rotation/Scale/SizeMode/Pivot/Color` 等直接复用；
   还可在 Sprite 自带的 **材质 / 着色器** 区绑定 `.fx` 并设置 `MaterialParams`；
5. 运行（F6 视口/F5）即可自动播放（`PlayOnStart = true`）。可在检查器「方法」面板点击播放/暂停/停止。

`MediaPlayer.ClipName` 在本组件已位于场景中时被修改会立即按名重新装载（编辑器/F6 预览同样生效）；
场景装载阶段则由 `SceneVideoBinder` 在 `OnSceneInitialized` 统一绑定。

### 2.2 代码使用

```csharp
using StoneEngine.Video;

// 方式 A：手动打开文件（调用方负责 using/Dispose VideoClip）
using var clip = VideoClip.Open(@"Content/Assets/intro.mp4");

var node = new Node("IntroVideo");
var video = node.AddComponent<MediaPlayer>();
video.LoadClip(clip);         // 停在首帧；不自动 Play
video.Loop = true;
video.PlaybackSpeed = 1.0f;
video.Volume = 0.8f;          // 0..1；容器有音轨时与画面同步播放
video.Play();

// 当前帧纹理（标准 Texture2D）
Texture2D? frame = video.CurrentFrameTexture;

// 方式 B：按资源名（资源管理器需已注册 VideoClip；在已入场景的节点上设置会自动绑定）
// video.ClipName = "Assets/intro";    // PlayOnStart=true 时启用后自动播放

// 帧事件（每有一帧写入纹理触发）
video.FramePresented += (_, e) =>
{
    // e.Timestamp, e.FrameIndex, e.Texture
};
```

资源加载器（编辑器/脚本中也可用 IResourceManager）：

```csharp
// assets.json: { "name": "Assets/intro", "type": "VideoClip", "uri": "Assets/intro.mp4" }
using var handle = game.GetService<IResourceManager>()!.LoadHandle<VideoClip>("Assets/intro");
VideoClip clip = handle.Asset;
using IVideoDecoder decoder = clip.CreateDecoder();
if (decoder.TryReadNextFrame(out VideoFrame frame))
{
    int w = frame.Width, h = frame.Height;
    ReadOnlySpan<byte> rgba = frame.Pixels.Span; // RGBA8888，wf*h*4
}
```

`ResourceManager.Initialize()` 在登记内置加载器之后、读取默认 `assets.json` 之前调用
`EngineModuleRegistry.OnResourceManagerInitializing(this)`；`VideoEngineModule` 在该钩子中登记
`VideoClipLoader` 与清单别名。资源引用由 `VideoClipLoader.Release` 归零时释放 `VideoClip`。
场景绑定使用 `rm.Load<VideoClip>` 获取一次引用，播放器被移除/卸载/节点释放时归还一次（多个播放器各计一次）。

### 2.3 用 Shader 采样视频帧

`MediaPlayer` 就是 `Sprite`（经由 `VideoPlayer` 基类），`SpriteRenderer` 会把 `Sprite.Material` 绑定为批次 Effect，
并把 `Sprite.Texture` 作为要采样的纹理。最简单是像普通 Sprite 一样挂自定义 Shader。
**顶点着色器、矩阵与采样器声明沿用你工程现有的 Sprite Shader 模板**（需与 `SpriteBatch` 的顶点布局匹配）；
把模板中的贴图换成视频后，像素着色核心逻辑如下（参数名 `SpriteTexture` 会被 `SpriteRenderer`
自动赋值为当前帧纹理；`MainTex`/`Texture` 亦可被识别，见 `Sprite.SubmitRenderCall`）：

```hlsl
// 仅像素逻辑示意，不能单独替代完整 Effect 模板。
Texture2D SpriteTexture;
float4 TintColor;
float4 VideoTintPS(VertexShaderOutput input) : SV_Target
{
    float4 c = SpriteTexture.Sample(SpriteSampler, input.TextureCoordinates);
    return float4(c.rgb * TintColor.rgb, c.a) * input.Color * TintColor.a;
}
```

```csharp
// 方式 1（运行期）：ShaderLibrary 加载编译产物
var shader = StoneEngine.Rendering.Shader.ShaderLibrary.Get(
    game.GraphicsDevice, "Shaders/video_tint");
video.SetMaterialShader(shader);                 // 继承自 Sprite
video.MaterialParams = new List<string> { "TintColor=1,0.6,0.2,1" };

// 方式 2（场景/编辑器）：在 MediaPlayer 的 Sprite 材质设置里选 ShaderName 与参数，保存到场景 JSON；
// SceneTextureBinder 会像处理普通 Sprite 一样加载该 Shader。
```

也可以把当前帧纹理交给别的渲染对象/后处理：

```csharp
effect.Parameters["MainTex"]?.SetValue(video.CurrentFrameTexture);
spriteBatch.Draw(video.CurrentFrameTexture, destRect, Color.White);
```

纹理对象在尺寸不变时保持同一引用、仅内容逐帧更新；若画幅在剪辑内变化（极少见）会重建一张新的
`Texture2D`，`Texture`/`CurrentFrameTexture` 与 `FramePresented.Texture` 指向新对象。

## 3. 播放模型与 API

### 3.1 状态

`VideoPlaybackState`: `Stopped`（停在首帧/未装载）→ `Playing` → `Paused` / `Ended`。

- `LoadClip(clip)`：创建本播放器解码器，`Seek(0)` 并立即呈现首帧；状态 `Stopped`，不自动播放；
- `Play()`：从当前位置继续；`Ended` 后调用会从头开始；未装载时若 `ClipName` 非空会先尝试绑定资源；
- `Pause()`：保留进度与当前帧，不继续解码；组件 `Enabled=false` 也自动暂停；
- `Stop()`：回到 `Stopped` 与首帧（位置 0）；
- `Seek(position)` / `SeekSeconds(seconds)`：定位到任意时间并显示该时刻应显示的帧（回退最近关键帧后
  顺序解码到目标，精确到帧，而非只跳到关键帧）。播放中 Seek 后保持 `Playing`；`Ended` 时跳回中间帧转为 `Paused`；
- `PlayOnStart`：组件首次启用后自动播放一次；自动播放不因再次启用而重复重置；
- `PlaybackSpeed`：`0..8` 倍速（0 = 时钟不推进；由每帧 **已应用时间缩放的** `ElapsedGameTime` 再乘该倍率）；负值会被钳到 0；
- `EffectiveTimeScale`：只读，更新链（`ITimeScaleAware`）最近通知的累计有效时间缩放（场景/子场景 × 节点层级；
  1=实时，0=冻结）；`EffectivePlaybackRate = PlaybackSpeed × EffectiveTimeScale` 是视频时钟与音频重采样的共同速率；
- `Volume`：音频输出音量 `0..1`（0 为静音，场景属性可调）；
- `HasPlayableAudio` / `AudioDuration`：音频 PCM 是否成功解码及其时长（只读）；
- `Advance(TimeSpan elapsed)`：公开的手动时钟入口（正常由节点更新链自动调用；无窗口测试/自定义回放时钟可用）。

时间线以首帧为 0（扣除容器起始 PTS 偏移）；帧时间戳单调不减（对坏时间戳流有钳制）。
`Loop=true` 时播放时钟按片长取模并重新 Seek 到落点；单次 `Advance` 跨过多个片长也直接落到最终落点。
片长未知（`VideoInfo.Duration == TimeSpan.Zero`）时以解码器 EOF 作为片尾信号并回绕/结束。

### 3.2 更新与生命周期

- 实现 `IUpdatableSettings`（`Enabled`、`UpdateOrder`、`UpdateOrderChanged`）和内部 `IUpdatableDriver`；
  `Node` 更新链按 `UpdateOrder` 调用（每帧最多一次）；
- 组件移除/节点释放：播放器基类监听所属节点组件集合的 `Removed`（即使通用组件移除路径不一定调用
  `Disposing`），回收解码器、帧纹理，并 `Release` 资源引用；`Disposing`/`UnloadContentCore`/`OnReturnedToPool` 也会清理；
- **所属节点禁用/启用**：`NodeTree` 对 `Node.Enabled=false` 的节点直接跳过更新/渲染，不会调用组件 `OnDisable`，
  因此播放器基类额外监听 `MountNode.EnabledChanged`：
  - 禁用时若正在播放 → `_pausedByNodeDisable=true` 并 `Pause()`（视频时钟停、音频暂停，不再输出）；手动 `Advance` 也保持暂停；
  - 重新启用时从原位置 `Play()` 续播——**不重新装载剪辑、不重建第二个音频输出**，连续多次禁用/启用不会叠加声音；
  - 若组件在节点禁用期间也被禁用，则保留标记，等组件重新启用且节点可用时再续播；
  - 节点初始为禁用且 `PlayOnStart=true` 时不会偷跑（`OnEnable` 检查 `Node.Enabled` 及父链），首次启用节点时自动播放一次；
  - 重新启用后视频位置/已呈现帧数/剪辑引用保持不变；`PresentedFrameCount` 不会因切换而重置；
- **编辑器场景重建清理**：`EditorApp.ReloadScene` 的旧场景卸载策略由 `UnloadContent` 改为 `DestroyImmediately`。
  此前旧场景节点不会再次 Update 也不会被销毁，若 `MediaPlayer` 音频仍在播放则继续占用音频设备；每次切换
  节点 Enabled 触发 `ReloadScene` 都会再启动一份新音频，造成多份声音叠加。`DestroyImmediately → Nodes.Clear →
  组件 Dispose → MediaPlayer 停止并释放 AudioSystem 声道`，从根上消除旧场景音频残留（对 AudioSource 同样生效）；
- 手动 `LoadClip(clip)` 的 `VideoClip` 生命周期由调用方持有，播放器不 `Dispose` 它；资源管理器绑定的则由
  播放器归还 `IResourceManager.Release` 引用（每个播放器一次）。

### 3.3 无头/手动驱动

播放器组件（`MediaPlayer`）不要求 `GraphicsDevice` 即可解码并推进状态（帧纹理为 null，`HasPresentedFrame`/
`LastFrameTimestamp`/`FramePresented` 仍然工作）；有设备时（正常引擎运行）才会创建/上传 `Texture2D`。
适合在无窗口回归里验证状态机、循环/倍速/Seek 与解码，而不必启动图形窗口。

### 3.4 音频播放

容器含音频轨（`VideoInfo.HasAudio == true`）时：

1. `VideoClip` 首次被播放器装载时，`FFmpegAudioDecoder` 用 FFmpeg 的 libavcodec + libswresample 解码
   **最佳音频轨**（`av_find_best_stream(AUDIO)`），统一转为 **48 kHz / 2 声道 / S16LE 交错 PCM**；
   该 PCM 缓冲缓存在 `VideoClip` 中，多播放器共享（只读），无音频轨时为空；
2. 直连回退路径中（无 AudioSystem 时）`VideoPlayer` 基类在活跃图形宿主中创建 `DynamicSoundEffectInstance(48000, Stereo)`；
   `MediaPlayer` 与基类都用 `PcmResamplingReader` 按 `EffectivePlaybackRate` 消费 48 kHz 立体声 S16 源 PCM，
   每 100 ms 输出一个缓冲块（`AudioChunkFrames=4800`），通过 `BufferNeeded` 事件维持约 3 块排队；
   速率 1× 时直接切片零重采样，其他速率用线性插值连续重采样（小数帧游标跨缓冲保持）；
3. `Play` 从当前视频时钟位置起播音频（每次 `Play` 都重新定位，避免暂停后队列错位）；`Pause` 暂停音频；
   `Stop`、非循环 `Ended` 停止音频；`Seek` / 循环回绕按新时钟位置重新开始音频；
4. 音频速率 = `EffectivePlaybackRate = PlaybackSpeed × EffectiveTimeScale`，由 PCM 重采样实现，支持**任意正倍率**
   （0.25×、0.5×、1×、2×、4× 等），不再受 `Pitch` 的 0.5–2× 限制；`PlaybackSpeed` 或时间缩放变化时，
   从当前视频位置按新速率重建缓冲队列（丢弃旧速率的排队缓冲），保证声画立即同步；有效速率 ≤ 0 时暂停音频；
   `MediaPlayer.Pitch`（-1..1）是独立的用户音高参数，仅透传 AudioSystem 声道 Pitch，不承担倍速/时间缩放；
5. **静音降级**：无音频轨、没有活跃 `GraphicsDevice`（无头回归）、音频设备/驱动不可用或 `SubmitBuffer`
   异常时，播放器只记录警告并继续视频播放/计时，不抛出到游戏循环。音频 PCM 的解码/共享发生在装载期，
   因此无头环境仍可用 `HasPlayableAudio`、`AudioDuration` 和内部 PCM 验证音轨解码。

当前限制（基类直连音频回退路径）：整轨预解码，不流式解码；多音轨容器只取“最佳”音轨，无切换 API；
仅单音轨直通，未提供独立音频音量包络/3D 声像（可用 `Volume` 统一调整）；`DynamicSoundEffectInstance` 在静音/未播放时
仍消耗共享 PCM 内存（约 192 KB/秒）。需要分类音量、静音、PauseAll/ResumeAll、Pitch/Pan 与 2D 空间音频时改用
`MediaPlayer`。

### 3.5 MediaPlayer：统一视频播放入口（VideoPlayer 基类与 AudioSource 合一）

`StoneEngine.Video.MediaPlayer` 是“用于视频放映”的完整媒体组件（推荐在场景里只挂这一个组件）：

- **继承关系 / 唯一性**：`MediaPlayer : VideoPlayer : Sprite`，保留全部视频渲染/Shader/播放控制 API；
  标注 `[UniqueComponent]`，同一节点第二次 `AddComponent<MediaPlayer>()` 抛出 `InvalidOperationException`，
  编辑器「添加组件」里同节点也不可重复添加。可在场景 JSON 中直接使用 `StoneEngine.Video.MediaPlayer`。
- **装载即拆分**：`LoadClip`/`ClipName` 绑定时，视频轨沿用 `FFmpegVideoDecoder` → `Texture2D`；音频轨由
  `FFmpegAudioDecoder` 单独解码为 48 kHz 立体声 S16 PCM；两条管线互不阻塞画面呈现。
- **音频接入现有 AudioSystem**：有活跃 `AudioSystem` 时不再直接 new 一个游离的播放器，而是创建
  `DynamicSoundEffectInstance` 并通过新增的 `AudioSystem.PlayDynamic(instance, category, volume, pitch, pan, autoPlay)`
  绑定到 `SoundChannel` 声道池：分类（Master/SFX/Music/Voice/UI）与主音量/静音、`AudioSystem.PauseAll/ResumeAll`、
  `SoundChannel` 的音量/音高/声像/淡变/2D 空间衰减全部统一生效；声道播完由 `AudioSystem.Update` 统一回收并
  Dispose，`MediaPlayer` 用 `SoundChannel.IsBoundTo(instance)` 在声道池复用前安全解耦，避免误停/误调其他声音。
  没有 AudioSystem（或接入失败）时退回 `VideoPlayer` 的直连 `DynamicSoundEffectInstance` 输出。
- **检查器属性分组**（继承自 `VideoPlayer` 的 Video 组 + 新 Audio 组）：

  | 分组 | 属性 | 语义 |
  |---|---|---|
  | Video | `ClipName`, `PlayOnStart`, `Loop`, `PlaybackSpeed`, `UpdateOrder` | 视频资产、自动播放、循环、倍速、更新顺序（与基类相同） |
  | Audio | `Volume`, `Category`, `Pitch`, `Pan`, `Spatialized3D`, `MinDistance`, `MaxDistance`, `PanRange` | 与 `AudioSource` 同口径；Category 默认 `SFX`，Volume 默认 1，Pitch/Pan 默认 0，空间音频默认关闭，Min/Max=100/1000，PanRange=960 |

  `Volume` 是音频音量（基类与 `MediaPlayer` 共用），`PlayOnStart`/`Loop` 同时控制画面与声音的起停/回绕，
  这样声画不会出现各自循环不同步的问题。`PlaybackSpeed` 与游戏时间缩放由 PCM 重采样统一驱动；
  `Pitch` 仅作为附加音高透传到 AudioSystem 声道。
- **空间音频**：`Spatialized3D=true` 时每帧把节点 `Transform.WorldPosition` 写入声道、应用 MinDistance/MaxDistance/PanRange，
  由 AudioSystem 的监听器计算衰减与声像（与 AudioSource 完全同路径）。
- **示例**：

```csharp
var media = node.AddComponent<MediaPlayer>();
media.ClipName = "Assets/friday";     // 一个资产，视频+音频自动拆分
media.PlayOnStart = true;
media.Loop = true;
media.Category = AudioCategoryName.Voice;
media.Volume = 0.9f;
media.Pitch = 0.0f;
media.Pan = 0f;
media.Spatialized3D = false;
```

> **入口变更（不保留旧组件兼容）**：`VideoPlayer` 已改为 `abstract` 基类并从编辑器「添加组件」列表/组件注册表移除，
> 不能再通过 `AddComponent<VideoPlayer>()` 创建；旧场景 JSON 中的 `StoneEngine.Video.VideoPlayer` 组件不再被识别，
> 请统一改为 `StoneEngine.Video.MediaPlayer`。`MediaPlayer` 是 `sealed` 的唯一标准入口。
> 因为 `MediaPlayer` 公开依赖 `StoneEngine.Audio.AudioSystem`，模块目录中 `video` 的依赖声明为 `audio`
>（启用 video 会自动启用 audio）。video 引入时目录版本曾升至 3；当前目录版本为 **4**（新增 `skeletal` 模块，共 14 个模块 / 11 个可选），缓存签名以 `EngineModuleCatalog.GetSignature` 为准。

### 3.6 时间缩放与声画同步（ITimeScaleAware）

音频设备按真实时间消费缓冲，不随 `GameTime` 自动变速；而视频时钟直接使用 NodeTree 缩放后的 `ElapsedGameTime`。
若只缩放视频，慢动作/快进时画面与声音会逐渐错位。因此引入通用的时间缩放感知通道：

1. `StoneEngine.Core.ITimeScaleAware.OnEffectiveTimeScale(float effectiveTimeScale)`：节点更新链在驱动每个组件
   `Update`（以及 `FixedUpdate`）之前调用，传入「真实时间 → 该组件当前有效时间」的累计因子；
2. 因子口径：`SceneManager` 把根场景 `CurrentUpdateTimeScale = scene.TimeScale` 并乘入传给 `Scene.Update` 的 GameTime；
   `Scene.Update` 的子场景也按自己的 `TimeScale` 缩放 GameTime 并累计（`祖先累计 × 子场景.TimeScale`）；
   `NodeTree` 按与 `GetSelfTime/GetChildTime` 完全相同的规则计算节点因子：
   `Multiply/Override` 向下累计、`SelfOnly` 只作用于自身、`Absolute` 重置为场景给入的时间；
   最终 `EffectiveTimeScale = 场景链因子 × 节点层级因子`；
3. `VideoPlayer` 显式实现 `ITimeScaleAware`：通知值变化时调用 `ApplyAudioPlaybackRate()`；视频自身不重复乘因子
   （`Advance` 收到的 GameTime 已经是缩放后的）；`MediaPlayer` 用 `EffectivePlaybackRate = PlaybackSpeed × EffectiveTimeScale`
   生成重采样块，继承基类直连回退路径同样使用该速率；
4. **冻结/恢复**：`EffectiveTimeScale=0` 时 NodeTree 传入 0 秒，视频不推进；`OnEffectiveTimeScale(0)` 暂停音频
   （不继续以原速播放）。恢复正因子时音频从当前视频时钟位置按新速率重新起播；
   修改 `PlaybackSpeed`、场景/节点 `TimeScale`、`TimeScaleMode` 都会走同一路径立即重建音频队列；
5. **可复用于其他本地时间轴对象**：任何组件实现 `ITimeScaleAware` 即可拿到同一有效因子（不必自己重算场景/祖先链）；
   `Node.GetEffectiveTimeScale()` 仍只反映节点链（不含场景因子），Timer 等既有行为不变；
6. 验证：`ConsoleVerify` 的 `VIDEO39` 验证重采样 0.25×/0.5×/1×/2× 的输出帧数与音调比例；`VIDEO40` 验证 NodeTree
   `EffectiveTimeScale/EffectivePlaybackRate` 与视频推进在节点 0.5×、倍速 2×、场景基因子 0.25×、冻结 0× 下一致；
   `VIDEO41` 验证父子 `Multiply`、父 `SelfOnly`/`Absolute` 模式；真实 VideoDemo 把场景 `TimeScale` 设为 0.5 后，
   运行日志确认 `有效速率=0.50x（时间缩放=0.50x，播放速度=1.00x）` 且音频按 0.50× 重采样（7 秒运行未像 1× 时那样在
   6 秒处循环，直观证明声画均被减速）。

> 音频 `Pitch` 的用户设置与 `AudioSystem` 音量/静音/空间化仍独立生效。慢速播放（实际播放时长短于片长）不会丢帧：
> 视频按缩放后的 GameTime 解码；音频重采样块数随速率自动增减，内存只保留当前约 3 个 100ms 块（源 PCM 仍整轨缓存）。

## 4. 解码器与格式

### 4.1 管线

`VideoClip` 打开时用一次真实解码器探测媒体（保证既能打开又有可用视频轨/解码器），保存元数据与来源
（本地路径或内存字节）。每个播放器（`MediaPlayer`）调用 `VideoClip.CreateDecoder()` 得到独立 `FFmpegVideoDecoder`：

1. `avformat_open_input → avformat_find_stream_info → av_find_best_stream(VIDEO)` 选择最佳视频轨；
2. `avcodec_open2` 打开对应软件解码器；
3. `sws_getContext(... → AV_PIX_FMT_RGBA, SWS_BILINEAR)` 转成紧凑 RGBA8888；
4. 以两块可复用像素缓冲做「当前帧 / 预读帧」乒乓，`TryReadNextFrame`、`TryPeekNextFrameTimestamp`、
   `Seek` 暴露给播放器，热路径避免逐帧托管数组分配；
5. `Seek`：`av_seek_frame(..., AVSEEK_FLAG_BACKWARD)` + `avcodec_flush_buffers`，从关键帧顺序解码，
   返回时间戳 ≤ 目标时间的最后一帧并保留下一帧为预读；若落点晚于目标（部分 MPEG-TS 等容器）或 seek 失败，
   则自动从来源重开并顺序解码到目标，保证语义正确。

音频旁路（`FFmpegAudioDecoder`）：独立打开同一来源 → `av_find_best_stream(AUDIO)` → `avcodec_open2` →
`swr_alloc_set_opts2/ swr_convert` 将所有输入采样格式/声道布局/采样率转为 48 kHz 立体声 S16 →
解码到 EOF 后 `swr_convert(..., null, 0)` 冲刷重采样器尾样 → 返回 PCM 字节数组缓存到 `VideoClip`；
无音频轨返回 null。输入帧 `ch_layout` 缺失时回退到 `AVCodecContext.ch_layout` 或默认立体声。

内存/内嵌来源（`VideoClip.FromBytes` 或加载 `res:` 资源）会写一份私有临时文件供 FFmpeg 随机读取，
解码器释放时删除；本地文件直接按路径打开，加载时不常驻整段视频字节。

### 4.2 常见格式

只要 FFmpeg 8.1 LGPL 构建包含对应解复用器/解码器即可播放，典型包括：

| 容器 | 典型扩展名 | 典型视频编码（例子） |
|---|---|---|
| MP4 / MOV / 3GP | `.mp4 .m4v .mov .3gp` | H.264/AVC、H.265/HEVC*、MPEG-4 Part 2、AV1* |
| WebM / Matroska | `.webm .mkv` | VP8、VP9、AV1* |
| AVI | `.avi` | MJPEG、MPEG-4、H.264*、未压缩 RGB 等 |
| ASF / WMV | `.wmv` | WMV2/WMV3、VC-1* |
| Flash Video | `.flv` | FLV1 (Sorenson H.263)、H.264* |
| MPEG-PS / MPEG-TS | `.mpg .mpeg .ts .m2ts` | MPEG-1/2 Video、H.264* |
| Ogg | `.ogv` | Theora |

`*` 取决于 FFmpeg 构建启用的解码器与许可证；本仓库使用的 LGPL 构建不含 GPL 专有组件，但包含
H.264、AAC、VP8/VP9、AV1 等常见解码器。编辑器扫描/下拉默认登记 `VideoFormats.SupportedExtensions`
中的 14 个扩展名；未列出的 FFmpeg 可解容器仍可通过 `VideoClip.Open`/手动 `LoadClip` 使用。

### 4.3 解封装/解码已知边界

- 仅软件解码，**未接入硬件解码**（D3D11VA/DXVA/NVDEC）；4K/high-fps 视频会占用明显 CPU；
- 不支持可变分辨率中途切换（帧尺寸变化会抛异常，需重新打开剪辑；主流文件不触发）；
- 旋转元数据（如手机竖拍 MP4 的 display matrix）当前**不自动应用**，宽高按编码像素尺寸；
- 色彩：统一用 swscale 转到 RGBA8888（有限/全范围转换默认），HDR/广色域内容不做色调映射，
  10-bit 源转 8-bit SDR 可能色彩有偏差；线性渲染模式创建 `ColorSRgb` 纹理以匹配普通贴图管线；
- 音频：整轨预解码（非流式）；仅取最佳音轨、无多音轨切换/独立音轨选择；`PlaybackSpeed` 超出 0.5–2× 时音频速率
  用 Pitch 封顶（视频时钟不受影响）；高采样率/多声道源均重采样/下混为 48 kHz 立体声，码率固定 1536 kbps；
  不支持字幕、章节、网络流/摄像头实时采集（`VideoClip.Open` 面向本地文件/内存字节）。
- 版权/编解码专利：分发或商用前请自行确认所用编码/内容授权；FFmpeg LGPL 运行时许可见下节。

## 5. 模块接线、编辑器与打包

### 5.1 模块目录与加载顺序

- `EngineModuleCatalog`: `EngineModuleIds.Video = "video"`，显示名「视频」，程序集 `StoneEngine.Video`，
  可选，直接依赖 **`audio`**（`MediaPlayer` 使用 `AudioSystem.PlayDynamic`；启用 video 自动补齐 audio）；
  当前目录版本为 **4**（新增 `skeletal` 后递增；video 引入时曾为 3），缓存签名包含 video 及其依赖闭包；
- `VideoEngineModule`：`Id="video"`, `Order=15`；`OnResourceManagerInitializing` 登记加载器/别名；
  `OnSceneInitialized` 调用 `SceneVideoBinder.Bind`；`[ModuleInitializer]` 自注册并在全量宿主清单解析前提供别名；
- Player：`csproj` 引用 `StoneEngine.Video`（及 NuGet 原生包）；按 `game.json.EnabledModules` 由
  `EngineModuleHost` 加载 `StoneEngine.Video.dll`；`game.json` 与 `build-info.json` 记录启用/排除；
- Editor：全量宿主在 `EditorApp` 构造最前调用 `VideoModuleBootstrap.EnsureRegistered()`，保证其资源管理器
  初始化解析 `assets.json` 前 `VideoClip` 别名/加载器已经就位；`EditorScene` 显式调用 `SceneVideoBinder.Bind`；
- 脚本：`EngineModuleCatalog.GetScriptAssemblies` 自动包含 `StoneEngine.Audio` 与 `StoneEngine.Video`（启用 video 时），
  脚本工程按模块引用它们，脚本可直接使用 `MediaPlayer` 与 `AudioCategoryName`；Video 的公共 API 不暴露 FFmpeg 类型，
  无需额外 `ScriptExtraAssemblies`（原生库由 Player 宿主加载）。

### 5.2 编辑器资产管线

- `AssetCatalog.AssetKind.Video` + `Videos` 列表；
- `AssetKindRegistry`：上述扩展名 → `AssetKind.Video`；运行时注册类型 `typeof(VideoClip)`；`assets.json`
  类型名 `VideoClip`；
- `ScenePropertyAssetType.Video` → `AssetCatalog.AssetKind.Video`；`InspectorPanel` 下拉显示视频资产；
  公共 `Play/Pause/Stop` 作为检查器「方法」按钮；
- `HeadlessBuild.CreateRegistry` 扫描 Video 程序集；`BuildPreflight` 依据 `[SceneProperty(AssetType=Video)]`
  自动校验场景引用的视频资产在 `assets.json` 中存在（缺失 → Error）；
- `ContentPanel` 将视频扩展名显示为「视频」。

### 5.3 安全三包与模块裁剪

- 启用 video：引擎包保留 `StoneEngine.Video.dll`、`FFmpeg.AutoGen.dll`、NuGet 原生包内容
  （`runtimes/win-x64/native/avcodec-62.dll`、`avdevice-62`、`avfilter-11`、`avformat-62`、`avutil-60`、
  `swresample-6`、`swscale-9`）以及 `licenses/FFmpeg/LICENSE.LGPLv3.txt`；
- 未启用 video：`PlayBuildService.ApplyModuleSelectionToStaging` 删除 `StoneEngine.Video.*`、`FFmpeg.AutoGen.*`、
  所有 FFmpeg 原生库（根目录或 `runtimes/*/native` 布局），并重写 `StoneEngine.Player.deps.json`
  去掉 `FFmpeg.AutoGen` / `Joshooaj.FFmpeg.LGPL.win-x64` 等条目；
- 自包含/RID `win-x64` 发布：FFmpeg 原生库被 NuGet 平铺到发布根，同样由上述清理覆盖；
- `GameProjectValidator` 验证模块 DLL 与 `EnabledModules` 双向一致；原生运行时由引擎包携带，不需要
  用户系统预装 FFmpeg。包体积会显著增加（FFmpeg 原生库约 130MB，压缩后仍较大）。

### 5.4 原生库定位

`FFmpegNative.EnsureInitialized()` 在首次解码前设置 `ffmpeg.RootPath`，依次尝试：
`STONE_FFMPEG_DIR` 环境变量 → `AppContext.BaseDirectory/runtimes/win-x64/native` →
`runtimes/win/native` → 可执行文件/宿主根目录（RID 平铺发布）。找不到 `avutil-60.dll` 时抛出带
NuGet 包名提示的 `InvalidOperationException`。

## 6. 第三方许可

| 组件 | 用途 | 许可 |
|---|---|---|
| `FFmpeg.AutoGen` 8.1.0 | C# P/Invoke 绑定 | MIT |
| `Joshooaj.FFmpeg.LGPL.win-x64` 8.1.2 | FFmpeg 8.1 动态库（win-x64） | FFmpeg 项目 LGPL v3（`LICENSE.LGPLv3.txt` 随输出分发） |

仓库 `licenses/FFmpeg/LICENSE.LGPLv3.txt` 为原生包内许可文本副本，`StoneEngine.Video.csproj` 将其以
`licenses/FFmpeg/LICENSE.LGPLv3.txt` 复制到构建/发布输出。动态库以独立 DLL 方式随引擎包分发，
未修改 FFmpeg 源代码；FFmpeg 对应源码/构建信息参考 FFmpeg 官方（https://ffmpeg.org/）与
`Joshooaj.FFmpeg.Packages`（https://github.com/joshooaj/Joshooaj.FFmpeg.Packages）。
发布二进制时请保留 `THIRD-PARTY-NOTICES.md`、`LICENSE` 及该 FFmpeg 许可文本。若需 GPL 专有组件或
硬件解码，应替换原生运行时并重新评估许可证（当前依赖为 LGPL 构建）。

## 7. 回归与验证

- `tools/StoneEngine.ConsoleVerify/VideoTests.cs`（输出 `VIDEO_ALL_PASS`）：
  - 9 个真实短夹具（`TestAssets/Video`，160×90/30fps/1.5s）：MP4(MPEG-4)、MP4(H.264+AAC)、MOV、WebM(VP9)、
    MKV(MPEG-2)、AVI(MJPEG)、WMV(WMV2)、FLV(FLV1)、TS(MPEG-2)；断言元数据、45 帧顺序解码、RGBA8888 大小/alpha、
    时间戳单调、逐帧内容变化、EOF、精确 Seek/回读/回片头；
  - 内存 `VideoClip.FromBytes` 临时来源；
  - 音频解码（VIDEO04A/04B）：H.264+AAC 夹具的 440Hz 正弦音轨解码为 48 kHz 立体声 S16 PCM，
    校验非静音样本数与峰值、音频时长约 1.5s；无音轨的 MP4 校验不产生 PCM/音频输出；
  - `MediaPlayer` 无头状态机（继承基类）：LoadClip 首帧、Play 推进、Pause、PlaybackSpeed、Seek（播放中/片尾后）、Stop、
    Loop 回绕、Ended、Ended 后重播、`PlayOnStart`、事件、UpdateOrder、组件移除清理；
  - `VideoPlayer` 抽象基类约束与 `MediaPlayer`（VIDEO31/33–VIDEO38）：`VideoPlayer` 为 abstract、无 `[UniqueComponent]`、
    不注册到组件注册表且显式 `Register(typeof(VideoPlayer))` 被拒绝；`MediaPlayer` 是唯一被扫描注册的视频播放入口、
    `[UniqueComponent]` 唯一性（同节点重复添加抛异常）、
    视频/音频轨分离解码、Audio 属性与 AudioSource 默认值/范围钳制/场景属性分组一致性、视频状态机继承行为、
    场景组件注册表扫描与移除清理；
  - 时间缩放（VIDEO39–VIDEO41）：`PcmResamplingReader` 0.25×/0.5×/1×/2× 输出帧数与 440Hz 音调比例、原速零重采样与
    起始定位；NodeTree 通知的 `EffectiveTimeScale`/`EffectivePlaybackRate` 与视频推进在节点 0.5×、倍速 2×、
    场景基因子 0.25×、冻结 0× 下一致；父子 Multiply / 父 SelfOnly / 父 Absolute 模式下因子与推进一致；
  - 节点禁用/启用（VIDEO42–VIDEO43）：节点禁用→媒体进入 Paused、手动 Advance 不推进、`IsAudioPlaying=false`；
    启用→从原位置续播、剪辑引用/已呈现帧数不变；连续 4 次切换无重新装载/重置，续播后时钟继续推进；
    初始禁用节点 + `PlayOnStart=true` 装载后保持 `Stopped`，首次启用节点才自动播放一次，后续禁用/启用暂停/续播；
  - `ResourceManager.Initialize` 钩子 → `VideoClipLoader` → `assets.json` `VideoClip` → 引用计数释放；
    `SceneVideoBinder.BindOne` 幂等/自动播放/释放归还引用；
  - 模块目录/脚本程序集映射、场景属性/方法反射、组件扫描注册、编辑器 AssetKind/清单/下拉映射与 `VideoFormats` 一致性；
- `ConsoleVerify` 的模块构建回归扩展了 `MB08/MB16`（video 被排除时清理模块 DLL、FFmpeg 绑定/7 个原生库与 deps）
  以及 `MBV1–MBV5`（启用 video 时保留 Video/FFmpeg 绑定/原生库并排除其他可选模块）；
- 手工/集成：editor `--build` 生成的启用 video 安全三包已通过 `PLAYER_VALIDATE_PASS`（实际项目验证另见变更日志）。
- 历史 `templates/VideoDemo`（当前检出未包含）：MDN CC0 带音轨视频 `friday.mp4`（640×480，6.166s，AAC 44100Hz 立体声）使用 `MediaPlayer`；
  安全三包运行日志确认 `[MediaPlayer] 音频经由 AudioSystem 播放：分类=SFX，48000 Hz 立体声 / 16-bit，时长 6.15s，有效速率=1.00x`
  与音频缓冲提交，画面截图正常。临时副本只把场景 `TimeScale` 改为 0.5 后重新构建运行，日志确认
  `音频缓冲已开始提交（... PCM 位置=0.050s，有效速率=0.50x）`、`时间缩放=0.50x`，420 帧长跑未在 6 秒处循环，
  证明声画都按 0.5× 减速。
  另一临时副本把 `FridayVideo` 节点 `Enabled` 设为 `false` 后构建运行：退出码 0，播放日志中完全没有任何
  `[MediaPlayer]` 音频启动记录（即使场景绑定器已装载资产，`PlayOnStart` 也不会在禁用节点上偷跑）。
- 无窗口验证不启动 `GraphicsDevice`，因此 GPU 上传（`Texture2D.SetData`）与着色器采样依赖 Sprite 既有渲染路径；
  修改相关代码后请在有桌面的环境运行 Editor/F5/F6 做目视验证。
