# 06. 音频系统

模块：`StoneEngine.Audio`。

## 接线

```csharp
Services.AddService(typeof(IAudioSystemInitializer), new AudioSystemInitializer());
```

不注册则 `Audio.System` 为 null，**所有音效静默**（不报错）。

## 引擎设置

编辑器「引擎设置 → 音频」可编辑 `MasterVolume/SfxVolume/MusicVolume/VoiceVolume/UiVolume`
与对应静音开关；这些属性转发到分类状态，F6/F5 运行期即时生效。

## 类型

- `AudioSource`（Node 组件）：播放入口。字段：`ClipName`、`Category`
  （`AudioCategoryName.SFX/Music` 等）、`Loop`、`Volume`、`Pitch`、`Pan`、
  `Spatialized3D`（3D 定位：`MinDistance/MaxDistance/PanRange`）。
- `SoundChannel`：通道级控制（暂停/恢复/音量）。
- `MusicPlayer` + `MusicPlaybackState`：BGM 播放与状态机。
- `AudioFormatLoader` / `IAudioCodec`：格式加载扩展点；`AudioCategoryState` 分类状态。

## 使用模式

```csharp
var src = node.AddComponent<AudioSource>();
src.ClipName = "sfx/explosion";
src.Category = AudioCategoryName.SFX;
src.Loop = false; src.Volume = 0.8f;
src.Play();   // 按需播放
```

## 与存档的关系

- 持久化 ClipName / Category / Loop / Volume / Pitch / Pan / 3D 参数；
  **不存 `_pendingPlayOnStart`**（播放意图不跨存档，加载后按需重新 Play）。
- 音频通道等瞬态状态不入档。

验证入口：`tools/StoneEngine.ConsoleVerify` 的音频/视频相关断言；当前检出不含历史 `templates/` 示例场景。
示例工程仅供演示/回归，不是项目创建入口（创建统一走编辑器「新建项目」向导）。
