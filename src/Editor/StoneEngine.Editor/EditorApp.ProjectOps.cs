#define DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
// WinForms 的 Keys 与本文件同时可见，热键代码统一用这个别名避免 CS0104 歧义。
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;
using StoneEngine.AI;
using StoneEngine.Animation;
using StoneEngine.Audio;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Commands;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.Gui;
using StoneEngine.Editor.Play;
using StoneEngine.Editor.SceneViewport;
using StoneEngine.Editor.Scenes;
using StoneEngine.Editor.Tilemap;
using StoneEngine.Editor.UI;
using StoneEngine.Editor.UI.ColliderShape;
using StoneEngine.GUI;
using StoneEngine.ImGui;
using StoneEngine.Nodes;
using StoneEngine.Particles;
using StoneEngine.Physics;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Canvas;
using StoneEngine.Rendering.Shader;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Targets;
using StoneEngine.Rendering.Text;
using StoneEngine.Resources;
using StoneEngine.Runtime;
using StoneEngine.Save;
using StoneEngine.SceneAssets;
using StoneEngine.Script;
using StoneEngine.Script.API;
using StoneEngine.Script.Sandbox;
using StoneEngine.Tilemap;
using StoneEngine.Tilemap.Chunking;
using StoneEngine.Tilemap.Functional;
using StoneEngine.Tilemap.Setmx;
using StoneEngine.Triggers;
// ★ 本文件同时 using System.Drawing 与 Microsoft.Xna.Framework ⇒ 裸 Color 会 CS0104；
//   仓库既有代码一律写全限定，这里给"自定义占位色板"新增代码一个本地别名。
using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Editor;

public sealed partial class EditorApp : EngineGame
{
	/// <summary>请求打开多步「新建项目」向导（Home 按钮 / 文件菜单 / Ctrl+Shift+N 的唯一入口）。</summary>
	public void NewProject()
	{
		if (IsPlaying || IsPlayBuilding)
		{
			ShowToast("请先结束运行/视口预览，再新建工程。", 4f);
			return;
		}
		if (_ui == null)
		{
			DebugLog.Warn("[工程] 新建项目向导不可用：编辑器 UI 尚未初始化。");
			return;
		}
		_ui.RequestNewProjectWizard();
	}

	/// <summary>
	/// 新建项目向导 Step3 确认后的创建管线（复用旧 <see cref="NewProject"/> 的全套步骤），只有这里才写盘。
	/// <para>顺序要点：</para>
	/// <list type="number">
	/// <item>先重校验请求（名称/根目录是否仍为空/模块是否合法）；</item>
	/// <item><see cref="ConfirmDiscardUnsavedChanges"/> 通过后才建骨架；在询问中取消返回
	/// <see cref="ProjectCreateOutcome.Cancelled"/>，旧工程/标签/磁盘全部保持不变；</item>
	/// <item><see cref="EditorProject.Create"/> 写骨架成功后再 <see cref="CloseAllTabs"/>（此时 Project 还是旧对象，
	/// 保留「先关再换 Project」的意图），随后才切换 <see cref="Project"/>；</item>
	/// <item>并入原 Scaffold new 的后台能力：写 <c>Directory.Build.props</c>（脚本 IDE 工程自动定位引擎源码根）；
	/// 不在此处跑 <c>dotnet restore</c>——编辑器内 F5 与 Roslyn 脚本编译不依赖 csproj 还原，避免阻塞创建界面；</item>
	/// <item>模块列表在首次 <c>Project.Save()</c> 之前写入 <c>EnabledModules</c>，保证第一次保存的 .smgproj
	/// 与 <see cref="EnsureScriptProjectFile"/> 生成的脚本工程都读到新配置；</item>
	/// <item>后续步骤与原 NewProject 完全一致，最后由 <see cref="NotifyProjectOpened"/> 退出 Home / 记最近列表。</item>
	/// </list>
	/// </summary>
	public ProjectCreateOutcome CreateProjectFromWizard(NewProjectWizardRequest request, out string error)
	{
		error = string.Empty;
		if (request == null)
		{
			error = "创建请求为空。";
			return ProjectCreateOutcome.Failed;
		}
		if (IsPlaying || IsPlayBuilding)
		{
			error = "请先结束运行/视口预览，再创建新工程。";
			return ProjectCreateOutcome.Failed;
		}
		if (!NewProjectWizardRules.TryValidateInfo(request.Name, request.RootPath,
				out string name, out string root, out error))
		{
			return ProjectCreateOutcome.Failed;
		}
		// 新工程必须带显式模块列表（EnabledModules=null 是旧工程「全部模块」的兼容语义，不属于新建）。
		if (request.EnabledModules == null)
		{
			error = "新工程缺少模块配置（EnabledModules）。";
			return ProjectCreateOutcome.Failed;
		}
		List<string> moduleErrors = EngineModuleCatalog.Validate(request.EnabledModules);
		if (moduleErrors.Count > 0)
		{
			error = "引擎功能模块配置无效：" + string.Join("；", moduleErrors);
			return ProjectCreateOutcome.Failed;
		}

		if (!ConfirmDiscardUnsavedChanges("新建工程"))
		{
			return ProjectCreateOutcome.Cancelled;
		}

		try
		{
			// 先建盘上新工程骨架：失败时旧 Project / 旧标签仍完整（尚未 CloseAllTabs / 切 Project）。
			EditorProject created = EditorProject.Create(root, name);
			// 并入原 Scaffold new 的后台能力：脚本 IDE 工程通过工程根 Directory.Build.props 定位引擎源码；
			// 不在这里执行 dotnet restore（编辑器运行/Script Roslyn 不依赖它，交给 IDE 或独立构建时自动还原）。
			bool buildPropsWritten = ProjectBuildProps.Ensure(created.RootPath);
			// 必须早于首次 Project.Save() 与 EnsureScriptProjectFile：.smgproj 与脚本 csproj 都要读到模块列表。
			created.EnabledModules = EngineModuleCatalog.ResolveEnabled(request.EnabledModules).ToList();
			created.NormalizeEnabledModules();

			// 旧工程的标签不能带进新工程（CloseAllTabs 的 PersistTabsToProject 此时仍写旧工程内存态）。
			CloseAllTabs(discard: true);
			Project = created;

			NormalizeProjectEngineSettings();
			Project.Save();
			if (buildPropsWritten)
			{
				DebugLog.Info("[工程] 已生成 Directory.Build.props（脚本 IDE 工程自动定位引擎源码；可用 STONE_ENGINE_ROOT 覆盖）");
			}
			SyncSaveRootToProject();
			Flags.ShowWelcome = Project.ShowWelcomeOnOpen;
			ApplyLoadedProjectRuntimeConfig();
			// 在切换脚本目录前把新工程的模块引用范围写入 ScriptOptions（此时 ScriptDirectory 仍指向旧位置，
			// ApplyScriptModuleScope 不会触发重载）；紧随其后的 ConfigureProjectScriptDirectory 会
			// 切到新工程脚本目录并重载一次，从而直接使用新 scope。
			ApplyScriptModuleScope();
			ConfigureProjectScriptDirectory();
			EnsureScriptProjectFile();
			ApplyProjectEditorState();
			if (!EnsureProjectDefaultScene())
			{
				NewEmptyScene();
			}
			SyncLayoutFileToProject();
			NotifyProjectOpened(Project, Path.Combine(Project.RootPath, Project.Name + EditorProject.FileExtension));
			return ProjectCreateOutcome.Created;
		}
		catch (Exception ex)
		{
			error = "创建工程失败：" + ex.Message;
			DebugLog.Error("[工程] 创建新工程失败", ex);
			return ProjectCreateOutcome.Failed;
		}
	}

	public void OpenProject()
	{
		if (!ConfirmDiscardUnsavedChanges("打开工程"))
		{
			return;
		}
		// 旧工程的标签不能带进新工程（先关再换 Project）
		CloseAllTabs(discard: true);
		using OpenFileDialog dlg = new OpenFileDialog
		{
			Title = "打开工程",
			Filter = "StoneEngine 工程 (*.smgproj)|*.smgproj|所有文件 (*.*)|*.*"
		};
		if (dlg.ShowDialog() != DialogResult.OK)
		{
			return;
		}
		LoadProjectFromPath(dlg.FileName);
	}

	/// <summary>
	/// 从磁盘加载工程并接线（打开对话框与 <c>--project=</c> 启动参数共用这一段）。
	/// </summary>
	/// <summary>
	/// 把"工程文件或工程目录"统一解析成 .smgproj 绝对路径。
	/// <list type="bullet">
	/// <item>文件存在 → 直接返回；</item>
	/// <item>目录 → 找唯一的 .smgproj；0 个/多个都给清晰报错；</item>
	/// <item>其它 → 报"工程文件不存在"。</item>
	/// </list>
	/// </summary>
	private static string ResolveProjectFilePath(string path)
	{
		if (string.IsNullOrWhiteSpace(path))
			throw new ArgumentException("工程路径为空（需要 .smgproj 文件或其所在目录）。");
		string full = Path.GetFullPath(path);
		if (File.Exists(full)) return full;
		if (Directory.Exists(full))
		{
			string[] files = Directory.GetFiles(full, "*.smgproj", SearchOption.TopDirectoryOnly);
			if (files.Length == 1) return files[0];
			if (files.Length == 0)
				throw new FileNotFoundException($"目录里没有 .smgproj：{full}");
			string names = string.Join("、", files.Select(Path.GetFileName));
			throw new InvalidOperationException($"目录里有多个 .smgproj（{names}），请显式指定要打开的文件。");
		}
		throw new FileNotFoundException($"工程文件不存在：{full}");
	}
	public void LoadProjectFromPath(string path)
	{
		try
		{
			// ★ 允许传"工程目录"：自动解析唯一的 .smgproj（CLI 里更符合直觉，避免
			//   "Access to the path 'D:\XXX' is denied" 这种把目录当文件读的费解报错）。
			path = ResolveProjectFilePath(path);
			Project = EditorProject.Load(path);
			Project.MigrateLegacyLayout();
			Project.Save();
			NormalizeProjectEngineSettings();
			SyncSaveRootToProject();
			SyncLayoutFileToProject();
			Flags.ShowWelcome = Project.ShowWelcomeOnOpen;
			ApplyLoadedProjectRuntimeConfig();
			ConfigureProjectScriptDirectory();
			EnsureScriptProjectFile();
			ApplyProjectEditorState();
			if (!EnsureProjectDefaultScene())
			{
				NewEmptyScene();
			}
			NotifyProjectOpened(Project, path);
		}
		catch (Exception ex)
		{
			System.Windows.Forms.MessageBox.Show("打开工程失败：" + ex.Message, "StoneEngine Editor", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
			// 无工程启动（--project 指向坏路径）时回到主页，便于用户重新选择工程。
			if (Project == null && !IsUiAutomationWithoutHome) _showHome = true;
		}
	}

	private bool EnsureProjectDefaultScene()
	{
		EditorProject project = Project;
		if (project == null)
		{
			return false;
		}
		if (project.Scenes.Count == 0)
		{
			string path = Path.Combine(project.ScenesDir, "MainScene.scene.json");
			try
			{
				if (!File.Exists(path))
				{
					SceneDocument doc = new SceneDocument
					{
						Name = "MainScene"
					};
					EnsureMainCameraNode(doc);
					SceneAssetSerializer.SaveToFile(doc, path);
					DebugLog.Info("[工程] 已创建默认场景：" + path);
				}
				string rel = Path.GetFileName(path);
				if (!project.Scenes.Contains(rel))
				{
					project.Scenes.Add(rel);
				}
				project.EntryScene = rel;
				project.Save();
			}
			catch (Exception exception)
			{
				DebugLog.Error("[工程] 创建默认场景失败", exception);
				return false;
			}
		}
		else if (string.IsNullOrWhiteSpace(project.EntryScene))
		{
			project.EntryScene = project.Scenes[0];
			project.Save();
		}
		string openRelative = ((!string.IsNullOrWhiteSpace(project.EntryScene)) ? project.EntryScene : project.Scenes[0]);
		string openPath = Path.GetFullPath(Path.Combine(project.ScenesDir, openRelative.Replace('/', Path.DirectorySeparatorChar)));
		// ★ 换工程 = 换整套标签：旧标签的文档属于旧工程，留着会被"跨工程写盘"。
		CloseAllTabs(discard: true);
		// ★ 入口场景常驻标签：文件缺失也建标签（红色 Missing 态），而不是回退 NewEmptyScene ——
		//   否则用户改了 EntryScene 指向未创建的文件，编辑器会悄悄开一个无关的 Untitled 场景。
		SceneTab entryTab = OpenEntryTab(openPath, focus: true);
		if (entryTab.LoadState != TabLoadState.Ok)
		{
			DebugLog.Warn("[工程] 入口场景未装载：" + (entryTab.LoadError ?? openPath));
		}
		RestoreSessionTabs(entryTab);
		return true;
	}

	public bool NewScene()
	{
		// 统一到工程级实现：只入库 + 后台标签打开（不抢当前视图），场景树随后刷新。
		return NewProjectScene();
	}

	private static string NextSceneFileName(EditorProject project)
	{
		for (int i = 1; i < 1000; i++)
		{
			string name = ((i == 1) ? "Scene" : ("Scene" + i));
			string candidate = Path.Combine(project.ScenesDir, name + ".scene.json");
			if (!File.Exists(candidate))
			{
				return name + ".scene.json";
			}
		}
		return "Scene.scene.json";
	}

	public bool ConfirmExit()
	{
		return ConfirmDiscardUnsavedChanges("退出");
	}

	private bool ConfirmDiscardUnsavedChanges(string action)
	{
		// ★ 标签化后"未保存"是跨标签的：只看活动工作区会在关工程时静默丢掉其它标签的改动。
		// ★ 按工作区聚合：父组合与子场景共享视图是同一份数据，不能重复计数/重复询问
		List<IGrouping<SceneWorkspace?, SceneTab>> dirtyGroups = _tabs
			.Where(t => t.IsDirty)
			.GroupBy(t => t.Workspace)
			.ToList();
		if (dirtyGroups.Count == 0)
		{
			return true;
		}
		if (UnsavedConfirmOverride != null)
		{
			return UnsavedConfirmOverride(action);
		}
		int dirtyScenes = dirtyGroups.Sum(g => g.Key?.DirtyCount ?? 0);
		string list = string.Join("\n", dirtyGroups.Take(8).Select(g =>
		{
			SceneTab first = g.First();
			return $"  · {(first.IsPinned ? "[入口] " : "")}{first.Title}（{g.Key?.DirtyCount ?? 0} 个场景）";
		}));
		if (dirtyGroups.Count > 8)
		{
			list += $"\n  · …另有 {dirtyGroups.Count - 8} 组";
		}
		switch (System.Windows.Forms.MessageBox.Show(
			$"以下 {dirtyGroups.Count} 组标签、共 {dirtyScenes} 个场景有未保存改动：\n\n{list}\n\n是否先保存再{action}？",
			"未保存的改动", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Exclamation))
		{
		case DialogResult.Cancel:
			return false;
		case DialogResult.No:
			return true;
		default:
		{
			int saved = SaveAllScenes();
			List<SceneGraphNode> stillDirty = EnumerateDirtyTabNodes().Select(p => p.Node).ToList();
			DebugLog.Info($"[工程] {action}前保存了 {saved} 个场景，仍脏 {stillDirty.Count} 个");
			if (stillDirty.Count == 0)
			{
				return true;
			}
			System.Windows.Forms.MessageBox.Show("以下场景尚无磁盘路径，无法自动保存：\n\n" + string.Join("\n", stillDirty.Take(8)
				.Select(n => "  · " + n.PathLabel)) + "\n\n请先对它们执行「另存为」，或重新选择「不保存」。", "无法自动保存", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
			return false;
		}
		}
	}

	public void SyncSaveRootToProject()
	{
		ISaveSystem system = SaveSystem;
		if (system != null)
		{
			string root = ((Project != null) ? Project.SavesDir : Path.Combine(AppContext.BaseDirectory, "Saves"));
			if (!string.Equals(system.SaveRoot, root, StringComparison.OrdinalIgnoreCase))
			{
				system.SaveRoot = root;
				DebugLog.Info("[存档] 存档根目录 → " + root);
			}
		}
	}

	public static string SlotLabel(int slotIndex)
	{
		return (slotIndex < 0) ? "快速存档" : ("槽位 " + slotIndex);
	}

	private SaveMetadata BuildSaveMetadata()
	{
		SaveMetadata metadata = new SaveMetadata
		{
			SceneName = (Document?.Name ?? string.Empty),
			GameVersion = "editor"
		};
		metadata.Custom["source"] = "editor-save-panel";
		return metadata;
	}

	public void HookSaveSystemEvents()
	{
		ISaveSystem system = SaveSystem;
		if (system != null && !_saveEventsHooked)
		{
			_saveEventsHooked = true;
			system.SaveCompleted += (object? _, SaveCompletedEventArgs e) =>
			{
				DebugLog.Info($"[存档] {SlotLabel(e.SlotIndex)} 保存完成 · 场景《{e.Metadata?.SceneName}》");
			};
			system.SaveFailed += (object? _, SaveFailedEventArgs e) =>
			{
				DebugLog.Error("[存档] " + SlotLabel(e.SlotIndex) + " 保存失败：" + e.Exception?.Message, e.Exception);
			};
		}
	}

	public bool StartSaveToSlot(int slotIndex)
	{
		ISaveSystem system = SaveSystem;
		if (system == null)
		{
			DebugLog.Warn("[存档] 未安装存档系统（ISaveSystemInitializer 未接线）");
			return false;
		}
		if (!CanWriteSaves)
		{
			DebugLog.Warn("[存档] 请先按 F6 进入视口预览再测试存档");
			return false;
		}
		if (system.IsBusy)
		{
			DebugLog.Warn("[存档] 上一次保存/加载仍在进行，已忽略");
			return false;
		}
		try
		{
			system.Save(slotIndex, BuildSaveMetadata());
			DebugLog.Info("[存档] " + SlotLabel(slotIndex) + " 开始异步保存");
			return true;
		}
		catch (Exception exception)
		{
			DebugLog.Error("[存档] 发起异步保存异常", exception);
			return false;
		}
	}

	public bool SaveToSlot(int slotIndex)
	{
		ISaveSystem system = SaveSystem;
		if (system == null)
		{
			DebugLog.Warn("[存档] 未安装存档系统（ISaveSystemInitializer 未接线）");
			return false;
		}
		if (!CanWriteSaves)
		{
			DebugLog.Warn("[存档] 请先按 F6 进入视口预览再测试存档");
			return false;
		}
		if (system.IsBusy)
		{
			DebugLog.Warn("[存档] 上一次保存/加载仍在进行，已忽略");
			return false;
		}
		try
		{
			SaveSystem concrete = ConcreteSaveSystem;
			SaveJobStatus status = ((concrete != null) ? concrete.SaveBlocking(slotIndex, BuildSaveMetadata()) : SaveViaInterface(system, slotIndex, BuildSaveMetadata()));
			if (string.Equals(status.State, "Completed", StringComparison.Ordinal))
			{
				DebugLog.Info("[存档] " + SlotLabel(slotIndex) + " 保存完成");
				return true;
			}
			DebugLog.Error($"[存档] {SlotLabel(slotIndex)} 保存失败：{status.State} {status.ErrorMessage}", null);
			return false;
		}
		catch (Exception exception)
		{
			DebugLog.Error("[存档] 保存异常", exception);
			return false;
		}
	}

	private static SaveJobStatus SaveViaInterface(ISaveSystem system, int slotIndex, SaveMetadata metadata)
	{
		system.Save(slotIndex, metadata);
		return system.QueryStatus();
	}

	public bool LoadFromSlot(int slotIndex)
	{
		ISaveSystem system = SaveSystem;
		if (system == null)
		{
			DebugLog.Warn("[存档] 未安装存档系统");
			return false;
		}
		if (!CanWriteSaves)
		{
			DebugLog.Warn("[存档] 请先按 F6 进入视口预览再测试读档");
			return false;
		}
		if (system.IsBusy)
		{
			DebugLog.Warn("[存档] 上一次保存/加载仍在进行，已忽略");
			return false;
		}
		if (system.GetSlot(slotIndex) == null)
		{
			DebugLog.Warn("[存档] " + SlotLabel(slotIndex) + " 不存在");
			return false;
		}
		try
		{
			system.Load(slotIndex);
			if (!string.IsNullOrEmpty(system.LastError))
			{
				DebugLog.Error("[存档] " + SlotLabel(slotIndex) + " 读档失败：" + system.LastError, null);
				return false;
			}
			foreach (string warning in ConcreteSaveSystem?.LastLoadWarnings ?? Array.Empty<string>())
			{
				DebugLog.Warn("[存档] 读档告警：" + warning);
			}
			DebugLog.Info("[存档] " + SlotLabel(slotIndex) + " 读档完成");
			return true;
		}
		catch (Exception exception)
		{
			DebugLog.Error("[存档] 读档异常", exception);
			return false;
		}
	}

	public bool DeleteSaveSlot(int slotIndex)
	{
		ISaveSystem system = SaveSystem;
		if (system == null)
		{
			return false;
		}
		if (system.GetSlot(slotIndex) == null)
		{
			return false;
		}
		try
		{
			system.DeleteSlot(slotIndex);
			DebugLog.Info("[存档] 已删除 " + SlotLabel(slotIndex));
			return true;
		}
		catch (Exception exception)
		{
			DebugLog.Error("[存档] 删除槽位异常", exception);
			return false;
		}
	}

	public void OpenSaveRootInExplorer()
	{
		ISaveSystem system = SaveSystem;
		if (system == null)
		{
			return;
		}
		try
		{
			Directory.CreateDirectory(system.SaveRoot);
			Process.Start("explorer.exe", "\"" + system.SaveRoot + "\"");
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[存档] 打开存档目录失败：" + ex.Message);
		}
	}

	public void ApplyProjectCustomLayers()
	{
		EditorProject project = Project;
		if (project == null)
		{
			return;
		}
		foreach (EditorProject.LayerDefinition def in project.CustomLayers)
		{
			if (!string.IsNullOrEmpty(def.Name))
			{
				RenderLayer layer = RenderLayer.RegisterCustom(def.Name, def.Order, def.ProcessMode);
				layer.ApplyCameraTransform = def.ApplyCameraTransform;
			}
		}
	}

	public bool IsNodeRenderFiltered(Guid nodeGuid)
	{
		SceneNodeData data = FindDocNode(Document, nodeGuid);
		if (data == null)
		{
			return false;
		}
		foreach (SceneComponentData comp in data.Components)
		{
			Type componentType = Registry.Resolve(comp.Type);
			if (componentType == null || !RenderLayer.IsRenderableType(componentType) || !(GetProperty(nodeGuid, comp.Type, "Layer") is RenderLayer layer) || layer.CanAcceptType(componentType))
			{
				continue;
			}
			return true;
		}
		return false;
	}

	public void NotifyAssetChanged(string assetName)
	{
		if (string.IsNullOrEmpty(assetName))
		{
			return;
		}
		IResourceManager rm = GetService<IResourceManager>();
		rm?.Invalidate(assetName);
		RefreshCatalog();
		Scene scene = Scenes.Current;
		if (scene == null || rm == null)
		{
			return;
		}
		int reloaded = 0;
		foreach (Node node in Scene.EnumerateAllNodesRecursive(scene).ToList())
		{
			foreach (Animator animator in node.Components.GetAll<Animator>().ToList())
			{
				string clipName = animator.ClipName;
				if (string.IsNullOrEmpty(clipName) || !string.Equals(clipName, assetName, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				byte[] bytes = rm.Load<byte[]>(clipName);
				AnimationClip clip = AnimatorClipAssets.LoadClipAsset(clipName, bytes, rm, null);
				if (clip != null)
				{
					float prevTime = animator.Player.CurrentTime;
					bool wasPlaying = animator.Player.IsPlaying;
					animator.LoadClip(clip, clipName);
					if (wasPlaying)
					{
						animator.Player.Play(clip, prevTime);
					}
					reloaded++;
				}
			}
		}
		if (reloaded > 0)
		{
			DebugLog.Info($"[热重载] 动画《{assetName}》已重装（{reloaded} 处引用）");
		}
		int smReloaded = 0;
		foreach (Node node2 in Scene.EnumerateAllNodesRecursive(scene).ToList())
		{
			foreach (AnimationStateMachineComponent smComp in node2.Components.GetAll<AnimationStateMachineComponent>().ToList())
			{
				if (string.Equals(smComp.StateMachineAsset, assetName, StringComparison.OrdinalIgnoreCase))
				{
					byte[] smBytes = rm.Load<byte[]>(assetName);
					AnimationStateMachine smMachine = StateMachineAssetIO.LoadFromJson(Encoding.UTF8.GetString(smBytes), assetName);
					if (string.IsNullOrEmpty(smMachine.Name))
					{
						smMachine.Name = assetName;
					}
					smComp.LoadAsset(smMachine, assetName);
					smReloaded++;
				}
			}
		}
		if (smReloaded > 0)
		{
			DebugLog.Info($"[热重载] 状态机《{assetName}》已重装（{smReloaded} 处引用）");
		}
		int tmReloaded = 0;
		foreach (Node node3 in Scene.EnumerateAllNodesRecursive(scene).ToList())
		{
			if (node3 is TileMap tileMap && string.Equals(tileMap.MapAssetName, assetName, StringComparison.OrdinalIgnoreCase))
			{
				SceneTileMapBinder.BindOne(this, tileMap);
				_tileJournal.Invalidate(node3.Guid);
				tmReloaded++;
			}
		}
		if (tmReloaded > 0)
		{
			DebugLog.Info($"[热重载] 瓦片地图《{assetName}》已重装（{tmReloaded} 处引用）");
		}
		int canvasReloaded = 0;
		foreach (Node node4 in Scene.EnumerateAllNodesRecursive(scene).ToList())
		{
			if (node4 is not CanvasNode canvasNode) continue;
			if (!string.Equals(canvasNode.ShapeAssetName, assetName, StringComparison.OrdinalIgnoreCase)) continue;
			if (SceneCanvasBinder.BindOne(this, canvasNode, null, force: true)) canvasReloaded++;
		}
		if (canvasReloaded > 0)
		{
			DebugLog.Info($"[热重载] 画布《{assetName}》已重装（{canvasReloaded} 处引用）");
		}
	}

	private void PollAssetChanges()
	{
		if (Project == null)
		{
			_assetTimestamps.Clear();
			return;
		}
		foreach (AssetCatalog.AssetEntry entry in Catalog.Animations.Concat(Catalog.StateMachines))
		{
			string path = entry.Uri;
			if (string.IsNullOrEmpty(path) || !File.Exists(path))
			{
				continue;
			}
			DateTime mtime;
			try
			{
				mtime = File.GetLastWriteTimeUtc(path);
			}
			catch
			{
				continue;
			}
			if (_assetTimestamps.TryGetValue(path, out var prev))
			{
				if (mtime > prev)
				{
					_assetTimestamps[path] = mtime;
					DebugLog.Info("[资源回灌] 检测到资产磁盘变更：" + entry.Name);
					NotifyAssetChanged(entry.Name);
				}
			}
			else
			{
				_assetTimestamps[path] = mtime;
			}
		}
	}

	public void ApplyProjectLayerSettings()
	{
		EditorProject project = Project;
		if (project == null)
		{
			return;
		}
		List<EditorProject.LayerDefinition> source = ((project.LayerSettings.Count > 0) ? project.LayerSettings : project.CustomLayers);
		foreach (EditorProject.LayerDefinition def in source)
		{
			if (string.IsNullOrEmpty(def.Name))
			{
				continue;
			}
			RenderLayer layer = RenderLayer.ByName(def.Name);
			if (layer == null || layer.IsCustom)
			{
				layer = RenderLayer.RegisterCustom(def.Name, def.Order, def.ProcessMode);
			}
			layer.Order = def.Order;
			layer.Visible = def.Visible;
			layer.NeedsInput = def.NeedsInput;
			layer.ProcessMode = def.ProcessMode;
			layer.OutputToTexture = def.OutputToTexture;
			layer.ApplyCameraTransform = def.ApplyCameraTransform;
			layer.YSortEnabled = def.YSortEnabled;
			layer.ParallaxFactor = new Microsoft.Xna.Framework.Vector2(def.ParallaxX, def.ParallaxY);
			if (def.ExcludedTypes != null)
			{
				layer.ClearExcludedTypes();
				foreach (string typeName in def.ExcludedTypes)
				{
					Type t = ResolveRenderableType(typeName);
					if (t != null)
					{
						layer.AddExcludedType(t);
					}
					else
					{
						DebugLog.Warn("[图层] 排除类型「" + typeName + "」无法解析（已跳过）");
					}
				}
			}
			if (def.AllowedTypes == null)
			{
				continue;
			}
			layer.ClearAllowedTypes();
			foreach (string typeName2 in def.AllowedTypes)
			{
				Type t2 = ResolveRenderableType(typeName2);
				if (t2 != null)
				{
					layer.AddAllowedType(t2);
				}
				else
				{
					DebugLog.Warn("[图层] 白名单类型「" + typeName2 + "」无法解析（已跳过）");
				}
			}
		}
		(RenderManager as IMarkableInvalidate)?.Invalidate();
	}

	public void SyncLayerSettingsToProject(bool save)
	{
		EditorProject project = Project;
		if (project == null)
		{
			return;
		}
		project.LayerSettings = RenderLayer.AllLayers.Select((RenderLayer l) => new EditorProject.LayerDefinition
		{
			Name = l.Name,
			Order = l.Order,
			Visible = l.Visible,
			ProcessMode = l.ProcessMode,
			OutputToTexture = l.OutputToTexture,
			ApplyCameraTransform = l.ApplyCameraTransform,
			NeedsInput = l.NeedsInput,
			YSortEnabled = l.YSortEnabled,
			ParallaxX = l.ParallaxFactor.X,
			ParallaxY = l.ParallaxFactor.Y,
			AllowedTypes = l.AllowedTypes.Select((Type t) => t.FullName ?? t.Name).ToList(),
			ExcludedTypes = l.ExcludedTypes.Select((Type t) => t.FullName ?? t.Name).ToList()
		}).ToList();
		if (save)
		{
			project.Save();
		}
	}

	public void SyncCustomLayersToProject(bool save)
	{
		EditorProject project = Project;
		if (project != null)
		{
			project.CustomLayers = (from l in RenderLayer.AllLayers
				where l.IsCustom
				select new EditorProject.LayerDefinition
				{
					Name = l.Name,
					Order = l.Order,
					ProcessMode = l.ProcessMode,
					ApplyCameraTransform = l.ApplyCameraTransform
				}).ToList();
			if (save)
			{
				project.Save();
			}
		}
	}

	public void ApplyProjectCustomEnumOptions()
	{
		ScenePropertyFlags.ClearCustomOptions();
		EditorProject project = Project;
		if (project == null)
		{
			return;
		}
		foreach (var (typeName, definitions) in project.CustomEnumOptions)
		{
			Type enumType = ResolveEnumType(typeName);
			if (enumType == null || !ScenePropertyFlags.IsFlagsEnum(enumType))
			{
				DebugLog.Warn("[自定义枚举] 工程引用的「" + typeName + "」未找到或不是 [Flags] 枚举，其预设已跳过。");
				continue;
			}
			foreach (EditorProject.EnumOptionDefinition def in definitions)
			{
				if (!string.IsNullOrWhiteSpace(def.Name))
				{
					ScenePropertyFlags.RegisterCustomOption(enumType, def.Name, def.Members);
				}
			}
		}
	}

	public void SyncCustomEnumOptionsToProject(bool save)
	{
		EditorProject project = Project;
		if (project == null)
		{
			return;
		}
		project.CustomEnumOptions = ScenePropertyFlags.AllCustomOptions.ToDictionary((KeyValuePair<Type, IReadOnlyList<ScenePropertyFlags.CustomOption>> kv) => kv.Key.FullName ?? kv.Key.Name, (KeyValuePair<Type, IReadOnlyList<ScenePropertyFlags.CustomOption>> kv) => kv.Value.Select((ScenePropertyFlags.CustomOption o) => new EditorProject.EnumOptionDefinition
		{
			Name = o.Name,
			Members = o.MemberNames.ToList()
		}).ToList());
		if (save)
		{
			project.Save();
		}
	}

	public static Type? ResolveRenderableType(string fullName)
	{
		if (string.IsNullOrEmpty(fullName))
		{
			return null;
		}
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		foreach (Assembly asm in assemblies)
		{
			Type t;
			try
			{
				t = asm.GetType(fullName);
			}
			catch
			{
				continue;
			}
			if (t != null)
			{
				return RenderLayer.IsRenderableType(t) ? t : null;
			}
		}
		return null;
	}

	public static Type? ResolveEnumType(string fullName)
	{
		if (string.IsNullOrWhiteSpace(fullName))
		{
			return null;
		}
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		foreach (Assembly asm in assemblies)
		{
			try
			{
				Type t = asm.GetType(fullName);
				if (t != null)
				{
					return t;
				}
			}
			catch
			{
			}
		}
		return null;
	}

	public void ConfigureProjectScriptDirectory()
	{
		EditorProject project = Project;
		if (project != null)
		{
			string dir = project.ScriptsDir;
			Directory.CreateDirectory(dir);
			bool dirChanged = !string.Equals(ScriptOptions.Instance.ScriptDirectory, dir, StringComparison.Ordinal);
			// 脚本模块可见范围必须在新目录首次 Reload 之前写入：否则 ScriptManager 的编译锁会让
			// ApplyScriptModuleScope 内部的重载被忽略，第一次编译仍用旧 scope。
			// Apply 在目录未切换时若 scope 变了会自动 Reload；目录切换由下方统一 Reload 一次。
			ApplyScriptModuleScope();
			if (dirChanged)
			{
				ScriptOptions.Instance.ScriptDirectory = dir;
				Scripts.Reload();
			}
		}
		else
		{
			ApplyScriptModuleScope();
		}
	}

	public void SyncEditorStateToProject()
	{
		EditorProject project = Project;
		if (project != null)
		{
			// 面板显隐：保存工程 = 全部落盘，所以这里必须与 UiFlags 全量一致
			// （旧版只保存 5 个面板，导致「后处理/引擎设置/存档测试」重开工程后消失）。
			project.ShowHierarchy = Flags.ShowHierarchy;
			project.ShowInspector = Flags.ShowInspector;
			project.ShowContentView = Flags.ShowContentView;
			project.ShowConsole = Flags.ShowConsole;
			project.ShowScenePanel = Flags.ShowScenePanel;
			project.ShowProjectBrowser = Flags.ShowProjectBrowser;
			project.ShowSavePanel = Flags.ShowSavePanel;
			project.ShowPostProcessing = Flags.ShowPostProcessing;
			project.ShowProjectSettings = Flags.ShowProjectSettings;
			project.ShowEngineSettings = Flags.ShowEngineSettings;
			project.ShowThemeEditor = Flags.ShowThemeEditor;
			project.ShowLayerManager = Flags.ShowLayerManager;
			project.ShowEnumOptions = Flags.ShowEnumOptions;
			project.ShowAIWorkbench = Flags.ShowAIWorkbench;
			project.ShowWelcomeOnEditStart = Flags.ShowWelcome;
			// 网格与叠加层
			project.ShowGrid = Flags.ShowGrid;
			project.SelectionPenetrate = Flags.SelectionPenetrate;
			project.SelectionOrderDirection = (int)Flags.SelectionOrder;
			project.GridColorRgb = Flags.GridColorRgb;
			project.ShowTileGrid = Flags.ShowTileGrid;
			project.ShowPhysicsDebug = Flags.ShowPhysicsDebug;
			project.ShowTriggerOverlay = Flags.ShowTriggerOverlay;
			project.ShowLightOverlay = Flags.ShowLightOverlay;
			project.ShowParticleBounds = Flags.ShowParticleBounds;
			project.ShowCameraFrustum = Flags.ShowCameraFrustum;
			project.PlayUseEditorCamera = Flags.PlayUseEditorCamera;
			project.ShowAudioListener = Flags.ShowAudioListener;
			project.ShowCanvasOverlay = Flags.ShowCanvasOverlay;
			project.ShowCanvasShapeOutlines = Flags.ShowCanvasShapeOutlines;
			project.ShowAIDebug = Flags.ShowAIDebug;
			project.ShowSkeletonDebug = Flags.ShowSkeletonDebug;
			project.ShowSkeletonDebugAll = Flags.ShowSkeletonDebugAll;
			project.SkeletonDebugLayers = (int)Flags.SkeletonDebugLayers;
			// GUI / 画布编辑偏好
			project.GuiHideGridOnGui = Flags.GuiHideGridOnGui;
			project.GuiHideWhenNotSelected = Flags.GuiHideWhenNotSelected;
			project.ShowGuiToolbox = Flags.ShowGuiToolbox;
			project.GuiShowDesignFrame = Flags.GuiShowDesignFrame;
			project.GuiShowControlOutlines = Flags.GuiShowControlOutlines;
			project.GuiSnapEnabled = Flags.GuiSnapEnabled;
			project.GuiSnapStep = Flags.GuiSnapStep;
			project.CanvasSnapEnabled = Flags.CanvasSnapEnabled;
			project.ShowCanvasSnapAnchors = Flags.ShowCanvasSnapAnchors;
			project.CanvasGridStep = Flags.CanvasGridStep;
			project.CanvasSnapThresholdPx = Flags.CanvasSnapThresholdPx;
			project.ContentSplitRatio = ContentSplitRatio;
			// 标签集合：随工程保存（下次打开恢复非入口标签）
			PersistTabsToProject();
		}
	}

	public void ApplyProjectEditorState()
	{
		EditorProject project = Project;
		if (project != null)
		{
			Flags.ShowHierarchy = project.ShowHierarchy;
			Flags.ShowInspector = project.ShowInspector;
			Flags.ShowContentView = project.ShowContentView;
			Flags.ShowConsole = project.ShowConsole;
			Flags.ShowScenePanel = project.ShowScenePanel;
			Flags.ShowProjectBrowser = project.ShowProjectBrowser;
			Flags.ShowSavePanel = project.ShowSavePanel;
			Flags.ShowPostProcessing = project.ShowPostProcessing;
			Flags.ShowProjectSettings = project.ShowProjectSettings;
			Flags.ShowEngineSettings = project.ShowEngineSettings;
			Flags.ShowThemeEditor = project.ShowThemeEditor;
			Flags.ShowLayerManager = project.ShowLayerManager;
			Flags.ShowEnumOptions = project.ShowEnumOptions;
			Flags.ShowAIWorkbench = project.ShowAIWorkbench;
			Flags.ShowWelcome = project.ShowWelcomeOnEditStart || project.ShowWelcomeOnOpen;
			Flags.ShowGrid = project.ShowGrid;
			Flags.SelectionPenetrate = project.SelectionPenetrate;
			Flags.SelectionOrder = (StoneEngine.Editor.SceneViewport.SelectionOrderDirection)
				Math.Clamp(project.SelectionOrderDirection, 0, 1);
			Flags.GridColorRgb = project.GridColorRgb;
			Flags.ShowTileGrid = project.ShowTileGrid;
			Flags.ShowPhysicsDebug = project.ShowPhysicsDebug;
			Flags.ShowTriggerOverlay = project.ShowTriggerOverlay;
			Flags.ShowLightOverlay = project.ShowLightOverlay;
			Flags.ShowParticleBounds = project.ShowParticleBounds;
			Flags.ShowCameraFrustum = project.ShowCameraFrustum;
			Flags.PlayUseEditorCamera = project.PlayUseEditorCamera;
			Flags.ShowAudioListener = project.ShowAudioListener;
			Flags.ShowCanvasOverlay = project.ShowCanvasOverlay;
			Flags.ShowCanvasShapeOutlines = project.ShowCanvasShapeOutlines;
			Flags.ShowAIDebug = project.ShowAIDebug;
			Flags.ShowSkeletonDebug = project.ShowSkeletonDebug;
			Flags.ShowSkeletonDebugAll = project.ShowSkeletonDebugAll;
			Flags.SkeletonDebugLayers = ((StoneEngine.Skeletal.SkeletalDebugLayer)project.SkeletonDebugLayers) & StoneEngine.Skeletal.SkeletalDebugLayer.All;
			Flags.GuiHideGridOnGui = project.GuiHideGridOnGui;
			Flags.GuiHideWhenNotSelected = project.GuiHideWhenNotSelected;
			Flags.ShowGuiToolbox = project.ShowGuiToolbox;
			Flags.GuiShowDesignFrame = project.GuiShowDesignFrame;
			Flags.GuiShowControlOutlines = project.GuiShowControlOutlines;
			Flags.GuiSnapEnabled = project.GuiSnapEnabled;
			Flags.GuiSnapStep = Math.Max(1, project.GuiSnapStep);
			Flags.CanvasSnapEnabled = project.CanvasSnapEnabled;
			Flags.ShowCanvasSnapAnchors = project.ShowCanvasSnapAnchors;
			Flags.CanvasGridStep = project.CanvasGridStep;
			Flags.CanvasSnapThresholdPx = project.CanvasSnapThresholdPx;
			ContentSplitRatio = project.ContentSplitRatio;
		}
	}

	/// <summary>
	/// 工程装载后把<b>工程级运行时配置</b>应用到编辑器（目录 → 后处理 → 图层 → 自定义枚举）。
	/// <para>
	/// ★ 新建/打开必须共用这一入口：旧实现里「新建工程」调用了后处理应用、「打开工程」漏了，
	/// 于是 <c>.smgproj</c> 明明写了后处理参数，重开工程后面板与画面仍是出厂值 ——
	/// 用户报障「后处理配置无法随工程保存」的另一半根因。收敛成一个方法后两条路径不会再漂移。
	/// </para>
	/// </summary>
	private void ApplyLoadedProjectRuntimeConfig()
	{
		ApplyProjectWindowSettings();
		RefreshCatalog();
		ApplyProjectPostProcessing();
		ApplyProjectLayerSettings();
		ApplyProjectCustomEnumOptions();
		ApplyProjectRenderingSettings();
	}

	/// <summary>
	/// 把工程的窗口/设计分辨率设置应用到编辑器会话：<see cref="EngineGame.VirtualResolution"/> 取
	/// <c>Project.PlayWindow.VirtualWidth/VirtualHeight</c>，即 Player 实际使用的同一个值。
	/// <para>
	/// ★ 这是"编辑器所见 = 运行时所示"的锚点。设计分辨率决定相机坐标系尺寸、世界 RT 的宽高比基准、
	/// 以及呈现信箱比例——三者必须与 Player 同源，否则同一场景在两边世界可见范围不同（用户长期报障
	/// "编辑器里排好、一 Play 就变样"）。编辑器视口面板尺寸只影响<b>呈现目标</b>，不再影响设计口径。
	/// </para>
	/// <para>工程设置面板保存后应重新调用本方法（改分辨率即时生效，无需重启编辑器）。</para>
	/// </summary>
	public void ApplyProjectWindowSettings()
	{
		GameWindowSettings? window = Project?.PlayWindow;
		if (window == null) return;
		window.Normalize();

		// 适配模式也必须同源：工程选 Stretch 而编辑器做信箱（或反之）同样是"所见非所得"。
		var mode = window.ResolveAdapterMode();
		if (AdapterMode != mode)
		{
			AdapterMode = mode;
			DebugLog.Info($"[视口] 适配模式取工程配置 = {mode}");
		}

		var target = new Size2(window.VirtualWidth, window.VirtualHeight);
		if (target.Width <= 0 || target.Height <= 0) return;
		if (VirtualResolution.Width == target.Width && VirtualResolution.Height == target.Height) return;
		VirtualResolution = target;
		DebugLog.Info($"[视口] 设计分辨率取工程配置 = {target.Width}x{target.Height}"
			+ "（与 Player 同源；视口面板只决定呈现目标的信箱尺寸）");
	}

	/// <summary>
	/// 应用工程里的渲染设置。
	/// <para>
	/// 曝光 / tonemap 可以热应用（不改变任何 RT 格式）；
	/// 但<b>色彩空间决定图层 RT 格式与纹理解码方式</b>，只能在编辑器启动时定
	/// （<c>--linear</c>）。因此工程与当前会话不一致时明确提示，而不是静默只生效一半。
	/// </para>
	/// </summary>
	private void ApplyProjectRenderingSettings()
	{
		if (Project?.Rendering == null) return;
		StoneEngine.Core.RenderingSettings current = StoneEngine.Core.RenderingSettings.Current;

		// CLI 覆盖优先（--exposure / --tonemap 是本次调试的显式意图）
		if (!_options.Exposure.HasValue && Project.Rendering.Exposure > 0f)
			current.Exposure = Project.Rendering.Exposure;
		if (string.IsNullOrWhiteSpace(_options.Tonemap))
			current.Tonemap = ParseRenderingEnum(Project.Rendering.Tonemap, StoneEngine.Core.TonemapMode.Reinhard);

		// ★ task-20：渲染分辨率（Native/Scale/FixedHeight）随工程恢复；非法值经 NormalizeRenderResolution 回退 Native。
		//   （旧工程缺字段 → 默认 Native/1.0/720；PlayBuildPlanner/F5 快照走 RenderingSettingsSnapshot.From 自动持久化。）
		current.RenderResolutionMode = Project.Rendering.RenderResolutionMode;
		current.RenderResolutionScale = Project.Rendering.RenderResolutionScale;
		current.RenderResolutionHeight = Project.Rendering.RenderResolutionHeight;
		current.NormalizeRenderResolution();

		// 光照/阴影全局参数同样随工程恢复（此前只有 Exposure/Tonemap 被应用，
		// 阴影距离等即使存进 .smgproj，打开工程也不生效 —— 必须显式补上）。
		current.DirectionalShadowDistance = Project.Rendering.DirectionalShadowDistance >= 4
			? Project.Rendering.DirectionalShadowDistance : 512;
		current.AmbientLightEnabled = Project.Rendering.AmbientLightEnabled;
		current.AmbientLightColor = ParseSnapshotColor(Project.Rendering.AmbientLightColor);
		current.PseudoNormalStrength = Project.Rendering.PseudoNormalStrength >= 0f
			? Project.Rendering.PseudoNormalStrength : 0f;
		current.ShadowQuality = StoneEngine.Core.RenderingSettingsSnapshot.NormalizeShadowQuality(Project.Rendering.ShadowQuality);
		// 2026-12-22：补齐快照中此前打开工程时未恢复的两项（HDR 场景链 / 模板位）。
		current.HdrEnabled = Project.Rendering.HdrEnabled;
		current.StencilEnabled = Project.Rendering.StencilEnabled;

		StoneEngine.Core.ColorSpaceMode projectSpace =
			ParseRenderingEnum(Project.Rendering.ColorSpace, StoneEngine.Core.ColorSpaceMode.SrgbLegacy);
		if (projectSpace != current.ColorSpace)
		{
			string hint = projectSpace == StoneEngine.Core.ColorSpaceMode.Linear
				? "用 --linear 启动可预览工程设置"
				: "工程为 Legacy，当前以 Linear 运行（--linear）";
			StoneEngine.Core.DebugLog.Warn($"[渲染] 工程色彩空间={projectSpace}，当前会话={current.ColorSpace}（RT 格式已定，无法热切换）。{hint}");
			ShowToast($"工程使用 {projectSpace}，当前视口为 {current.ColorSpace}；{hint}", 6f);
		}

		StoneEngine.Core.DebugLog.Info(
			$"[渲染] 工程渲染设置已应用：{current.ColorSpace} / {current.Tonemap} / exposure={current.Exposure:0.##}");
	}

	private static T ParseRenderingEnum<T>(string? text, T fallback) where T : struct, Enum
		=> Enum.TryParse(text, ignoreCase: true, out T value) ? value : fallback;

	/// <summary>解析快照里的 "R,G,B" 环境光颜色；非法值回退默认深灰（与快照 ApplyTo 同语义）。</summary>
	private static Microsoft.Xna.Framework.Color ParseSnapshotColor(string? text)
	{
		Microsoft.Xna.Framework.Color fallback = new Microsoft.Xna.Framework.Color(25, 25, 25);
		if (string.IsNullOrWhiteSpace(text)) return fallback;
		var parts = text.Split(',');
		if (parts.Length != 3
			|| !byte.TryParse(parts[0].Trim(), out byte r)
			|| !byte.TryParse(parts[1].Trim(), out byte g)
			|| !byte.TryParse(parts[2].Trim(), out byte b))
			return fallback;
		return new Microsoft.Xna.Framework.Color(r, g, b);
	}

	/// <summary>
	/// 诊断：把光照用的<b>遮挡遮罩</b>导出成 PNG（Ctrl+Alt+O）。
	/// 遮罩里每个不透明像素就是一个遮挡体剪影 —— 用来定位"多出来的阴影是谁投的"：
	/// 若遮罩里出现两个球，说明遮挡体被重复烘焙；若只有一个，则问题在光本身的步进/参数。
	/// </summary>
	public void DumpOcclusionMask()
	{
		StoneEngine.Rendering.Lighting.Light2DRenderer? light = null;
		try
		{
			light = (RenderManager as StoneEngine.Rendering.RenderManager)
				?.GetRenderer<StoneEngine.Rendering.Lighting.Light2DRenderer>();
		}
		catch { /* 未注册时 GetRenderer 会抛，忽略 */ }

		Microsoft.Xna.Framework.Graphics.RenderTarget2D? rt = light?.DebugOcclusionTarget;
		if (rt == null || rt.IsDisposed)
		{
			ShowToast("遮挡遮罩尚未烘焙（需要有 CastsShadow 的光源 + 至少一个遮挡体，且已渲染过一帧）", 3.5f);
			return;
		}

		try
		{
			int w = rt.Width, h = rt.Height;
			var pixels = new Microsoft.Xna.Framework.Color[w * h];
			rt.GetData(pixels);

			string path = Path.Combine(Path.GetTempPath(), "stone_occlusion_" + DateTime.Now.ToString("HHmmss") + ".png");
			using (var bmp = new System.Drawing.Bitmap(w, h))
			{
				for (int y = 0; y < h; y++)
				{
					for (int x = 0; x < w; x++)
					{
						Microsoft.Xna.Framework.Color c = pixels[y * w + x];
						bmp.SetPixel(x, y, System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B));
					}
				}
				bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
			}

			StoneEngine.Core.DebugLog.Info("[诊断] 遮挡遮罩已导出：" + path);
			ShowToast("遮挡遮罩已导出：" + path, 6f);
		}
		catch (Exception ex)
		{
			StoneEngine.Core.DebugLog.Warn("[诊断] 遮挡遮罩导出失败：" + ex.Message);
			ShowToast("导出失败：" + ex.Message, 4f);
		}
	}

	/// <summary>把当前运行时 RenderingSettings 捕获到 Project.Rendering（唯一真源；不落盘）。</summary>
	public void CaptureRenderingSettingsToProject()
	{
		if (Project == null) return;
		StoneEngine.Core.RenderingSettingsSnapshot snap = StoneEngine.Core.RenderingSettingsSnapshot.From(StoneEngine.Core.RenderingSettings.Current);
		// 色彩空间 / HDR 是启动期决定（--linear），面板也不可编辑：自动保存不能把已保存的 Linear 工程
		// 因为本次以 Legacy 启动就悄悄覆盖回 Legacy（否则只是打开再保存一次就把工程配置改坏）。
		if (Project.Rendering != null)
		{
			snap.ColorSpace = Project.Rendering.ColorSpace;
			snap.HdrEnabled = Project.Rendering.HdrEnabled;
		}
		Project.Rendering = snap;
	}

	/// <summary>
	/// 「引擎设置」面板的「应用工程保存值 / 恢复引擎默认」：把 Project.Rendering 的可见效果同步回当前会话。
	/// ColorSpace / HDR / Stencil 涉及 RT 格式与纹理解码，运行期不能热切换 ⇒ 保留当前值并返回说明；
	/// 其余（曝光/Tonemap/渲染分辨率/光照/阴影）即时生效。
	/// </summary>
	public string? ApplyProjectRenderingSettingsForPanel()
	{
		if (Project?.Rendering == null) return null;
		StoneEngine.Core.RenderingSettings current = StoneEngine.Core.RenderingSettings.Current;
		StoneEngine.Core.RenderingSettingsSnapshot snap = Project.Rendering;
		bool restartNeeded = !string.Equals(snap.ColorSpace, current.ColorSpace.ToString(), StringComparison.OrdinalIgnoreCase)
			|| snap.HdrEnabled != current.HdrEnabled || snap.StencilEnabled != current.StencilEnabled;
		// AmbientLightEnabled 通过 Light2DRenderer 属性 setter 写入，才能同步 _ambientVirtualLight.Enabled；
		// 直接改 Current 会绕过 setter（环境光开了但虚拟光仍 disabled → 不生效）。
		try
		{
			if (RenderManager is StoneEngine.Rendering.RenderManager renderManager
			    && renderManager.GetRenderer<StoneEngine.Rendering.Lighting.Light2DRenderer>() is { } lightRenderer)
				lightRenderer.AmbientLightEnabled = snap.AmbientLightEnabled;
		}
		catch { /* 渲染器未注册时忽略，Current 赋值仍生效 */ }
		current.Exposure = snap.Exposure > 0f ? snap.Exposure : 1f;
		current.Tonemap = ParseRenderingEnum(snap.Tonemap, StoneEngine.Core.TonemapMode.Reinhard);
		current.RenderResolutionMode = snap.RenderResolutionMode;
		current.RenderResolutionScale = snap.RenderResolutionScale;
		current.RenderResolutionHeight = snap.RenderResolutionHeight;
		current.NormalizeRenderResolution();
		current.DirectionalShadowDistance = snap.DirectionalShadowDistance >= 4 ? snap.DirectionalShadowDistance : 512;
		current.AmbientLightEnabled = snap.AmbientLightEnabled;
		current.AmbientLightColor = ParseSnapshotColor(snap.AmbientLightColor);
		current.PseudoNormalStrength = snap.PseudoNormalStrength >= 0f ? snap.PseudoNormalStrength : 0f;
		current.ShadowQuality = StoneEngine.Core.RenderingSettingsSnapshot.NormalizeShadowQuality(snap.ShadowQuality);
		return restartNeeded ? "色彩空间/HDR/模板位需重启编辑器生效（其余渲染设置已应用）" : null;
	}

	/// <summary>把当前运行时渲染设置写入工程并落盘（热键 Ctrl+Alt+S / 运行设置面板）。</summary>
	public void SaveRenderingSettingsToProject()
	{
		if (Project == null)
		{
			ShowToast("未打开工程，无法保存渲染设置", 2f);
			return;
		}
		CaptureRenderingSettingsToProject();
		Project.Save();
		StoneEngine.Core.RenderingSettings s = StoneEngine.Core.RenderingSettings.Current;
		StoneEngine.Core.DebugLog.Info($"[渲染] 已写入工程：{s.ColorSpace} / {s.Tonemap} / exposure={s.Exposure:0.##}");
		ShowToast($"渲染设置已保存到工程：{s.ColorSpace} / {s.Tonemap} / Exposure={s.Exposure:0.00}", 2.5f);
	}

	/// <summary>
	/// 渲染前的视口对齐：用"上一帧量到的面板尺寸"同步视口 RT 与设计分辨率。
	/// <para>
	/// 面板尺寸只有 ImGui 绘制时才知道（在 Draw 之后），所以这里用上一帧的值 —— 差一帧远好过"用旧尺寸渲染"：
	/// 世界 RT 尺寸、相机中心平移（<c>Bounds/2</c>）、呈现矩形三者都以 <see cref="EngineGame.VirtualResolution"/> 为准，
	/// 一旦它与视口 RT 不一致，世界内容与叠加层/gizmo 就会缩放不一致并整体错位（实测：内容 0.66×、gizmo 0.49×）。
	/// </para>
	/// </summary>
	private void SyncViewportTargetBeforeRender()
	{
		Microsoft.Xna.Framework.Rectangle rect = ViewportScreenRect;
		if (rect.Width <= 0 || rect.Height <= 0) return;
		EnsureViewportTarget(rect.Width, rect.Height);
	}

	public void EnsureViewportTarget(int width, int height)
	{
		// 取证覆盖：让视口 RT 与指定尺寸（如设计分辨率）一致，便于与 Player 截图做逐像素对比。
		if (_options?.ViewportSizeOverride is { } forced)
		{
			width = forced.X;
			height = forced.Y;
		}
		width = Math.Clamp(width, 64, 4096);
		height = Math.Clamp(height, 64, 4096);

		// ★ 视口面板尺寸只决定「呈现目标」尺寸，不直接改写编辑态设计分辨率。
		//   编辑态：CameraBoundsOverride=视口 RT（自由比例 1:1 铺满、世界 RT 按视口尺寸）；
		//   F6 运行时预览：VirtualResolution=视口 RT（Player 的 AutoVirtualResolution 口径：虚拟=窗口，铺满无信箱）。
		//   （历史实现曾在 EnsureViewportTarget 里无条件改写 VirtualResolution，导致编辑画面随面板缩放。）
		//   两者都由 SyncCameraSpaceOverride() 统一维护；停止预览恢复工程 PlayWindow 设计分辨率。

		if (_viewportTarget != null && Math.Abs(_viewportTarget.Width - width) <= 2 && Math.Abs(_viewportTarget.Height - height) <= 2)
		{
			return;
		}
		RenderTarget2D previous = _viewportTarget;
		nint previousTexId = _viewportTexId;
		_viewportTarget = null;
		_viewportTexId = IntPtr.Zero;
		if (RenderManager is RenderManager rmPrev)
		{
			rmPrev.PresentTarget = null;
		}
		_viewportTarget = RenderTargetFactory.Create(GraphicsDevice, width, height, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
		_viewportTexId = ImGui?.RegisterTexture(_viewportTarget) ?? IntPtr.Zero;
		if (previous != null)
		{
			try
			{
				GraphicsDevice.SetRenderTarget(_viewportTarget);
				GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Black);
				EngineGame.SpriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearClamp, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
				EngineGame.SpriteBatch.Draw(previous, new Microsoft.Xna.Framework.Rectangle(0, 0, width, height), Microsoft.Xna.Framework.Color.White);
				EngineGame.SpriteBatch.End();
			}
			finally
			{
				GraphicsDevice.SetRenderTarget(null);
				previous.Dispose();
			}
		}
		else
		{
			GraphicsDevice.SetRenderTarget(_viewportTarget);
			GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Black);
			GraphicsDevice.SetRenderTarget(null);
		}
		if (previousTexId != IntPtr.Zero && ImGui != null)
		{
			ImGui.UnregisterTexture(previousTexId);
		}
		if (RenderManager is RenderManager rm)
		{
			rm.PresentTarget = _viewportTarget;
		}
		// ★ RT 刚建/刚改尺寸：上一帧的内容是"用旧矩形/无 RT"渲的（世界与叠加层会各按一套缩放），
		//   必须立刻重绘一帧，否则静态画面会一直停留在错误的那一帧
		//   （用户报障：第一次打开时取景框范围不对，改一下缩放再改回来才正常）。
		ViewportNeedsRender = true;
		SyncCameraSpaceOverride();
	}

	/// <summary>
	/// 维护视口的相机空间/虚拟分辨率口径：
	/// <para>编辑态且存在视口 RT：<see cref="EngineGame.CameraBoundsOverride"/> = 视口 RT 尺寸（1 单位=1 像素@zoom1、
	/// 调整面板不改变场景缩放、无信箱）；<see cref="EngineGame.VirtualResolution"/> 保持工程设计分辨率（供设计取景框/UI 基准）。</para>
	/// <para>F6 运行时预览：<c>Player</c> 默认 <see cref="EngineGame.AutoVirtualResolution"/>=true（虚拟分辨率=实际窗口），
	/// 预览的“运行时窗口表面”就是视口 RT ⇒ 临时把 <see cref="EngineGame.VirtualResolution"/> 设为视口 RT 尺寸
	/// （相机取景/世界 RT/UI 与 Player 同口径，画面铺满视口无信箱；改变视口大小=Player 拖拽窗口，看更多/更少世界而非缩放）。</para>
	/// </summary>
	private void SyncCameraSpaceOverride()
	{
		if (IsPlaying)
		{
			// 2026-12-22 最终口径（与 Play 相机取景完全同构 + 拉伸铺满视口）：
			//   VR 始终=工程 PlayWindow 设计分辨率（1280×720），相机 bounds/zoom 与 Play 相同；
			//   仅把 AdapterMode 临时设为 Stretch：把整张 1280×720 设计画面按视口比例拉伸铺满 RT（无黑边、无裁切、无额外世界）；
			//   视口/Play 同为 16:9 时就是逐像素等比一致；视口更宽时只是横向按比例铺满（与 UI 同一 Stretch 变换，控件/世界不错位）。
			//   编辑态仍用工程 AdapterMode（LetterBox=信箱）；停止预览时 RestoreEditVirtualResolution 恢复。
			if (Project?.PlayWindow != null && Project.PlayWindow.VirtualWidth > 0 && Project.PlayWindow.VirtualHeight > 0)
				VirtualResolution = new StoneEngine.Core.Size2(Project.PlayWindow.VirtualWidth, Project.PlayWindow.VirtualHeight);
			CameraBoundsOverride = null;
			AdapterMode = StoneEngine.ViewportAdapterMode.Stretch;
			return;
		}
		CameraBoundsOverride = (_viewportTarget != null)
			? new StoneEngine.Core.Size2(_viewportTarget.Width, _viewportTarget.Height)
			: (StoneEngine.Core.Size2?)null;
	}
	/// <summary>结束 F6 预览后把虚拟分辨率恢复为工程设计分辨率（<c>PlayWindow.WindowWidth/Height</c>）。</summary>
	private void RestoreEditVirtualResolution()
	{
		if (Project?.PlayWindow != null)
		{
			ApplyProjectWindowSettings();
		}
	}

	/// <summary>视口 RT 刚重建/改尺寸，需要立刻补渲染一帧（否则静态画面会停在用旧矩形渲的那一帧）。</summary>
	public bool ViewportNeedsRender { get; set; }

	/// <summary>
	/// 立刻把场景重渲进视口 RT（在 ImGui 面板绘制前调用；视口 RT 新建/改尺寸后的"补帧"）。
	/// <para>
	/// 为什么需要：编辑器是按需重绘的（且窗口失焦时 MonoGame 会跳过 Draw），而视口 RT 是面板绘制时
	/// 才创建/改尺寸的 —— 那一帧的 DrawCore 用的是"没有 RT / 旧尺寸"的呈现矩形。
	/// 不补这一帧，世界与叠加层（网格/取景框/Gizmo）会按两套缩放各画一次，肉眼就是"框比画面大"。
	/// </para>
	/// </summary>
	public void RenderViewportNow()
	{
		ViewportNeedsRender = false;
		if (ViewportTarget == null) return;
		if (RenderManager is not StoneEngine.Rendering.RenderManager rm) return;
		SyncCameraSpaceOverride();
		rm.PresentTarget = ViewportTarget;
		rm.Invalidate();
		var now = new Microsoft.Xna.Framework.GameTime();
		rm.Update(now);
		rm.Draw(now);
		// 补渲的这一帧就是"当前视口真实画面"：取证请求在此落地，避免依赖帧循环（失焦时会被跳过）。
		if (_viewportShotPending && _options?.ViewportShotPath is { Length: > 0 } shotPath)
		{
			_viewportShotPending = false;
			SaveViewportShot(shotPath);
		}
	}

	public void ReleaseViewportTarget()
	{
		if (_viewportTarget != null)
		{
			if (RenderManager is RenderManager rm)
			{
				rm.PresentTarget = null;
			}
			if (ImGui != null && _viewportTexId != IntPtr.Zero)
			{
				ImGui.UnregisterTexture(_viewportTexId);
			}
			_viewportTexId = IntPtr.Zero;
			_viewportTarget.Dispose();
			_viewportTarget = null;
		}
		SyncCameraSpaceOverride();
	}

	public static bool ResolveGameInputEnabled(bool isPlaying, bool imGuiWantsMouse)
	{
		return isPlaying && !imGuiWantsMouse;
	}

	public static Microsoft.Xna.Framework.Vector2? ScreenToViewport(Microsoft.Xna.Framework.Vector2 screen, Microsoft.Xna.Framework.Rectangle viewport)
	{
		if (viewport.Width <= 0 || viewport.Height <= 0)
		{
			return screen;
		}
		if (screen.X < (float)viewport.Left || screen.X >= (float)viewport.Right || screen.Y < (float)viewport.Top || screen.Y >= (float)viewport.Bottom)
		{
			return null;
		}
		return new Microsoft.Xna.Framework.Vector2(screen.X - (float)viewport.Left, screen.Y - (float)viewport.Top);
	}

	public Microsoft.Xna.Framework.Vector2? ScreenToVirtual(Microsoft.Xna.Framework.Vector2 screen)
	{
		if (!(RenderManager is RenderManager { PresentTarget: not null } rm))
		{
			return screen;
		}
		Microsoft.Xna.Framework.Rectangle rect = ViewportScreenRect;
		if (rect.Width <= 0 || rect.Height <= 0)
		{
			return null;
		}
		Microsoft.Xna.Framework.Vector2 local = new Microsoft.Xna.Framework.Vector2(screen.X - (float)rect.Left, screen.Y - (float)rect.Top);
		if (local.X < 0f || local.Y < 0f || local.X >= (float)rect.Width || local.Y >= (float)rect.Height)
		{
			return null;
		}
		Microsoft.Xna.Framework.Rectangle pr = rm.PresentRectInTarget;
		if (pr.Width <= 0 || pr.Height <= 0)
		{
			return local;
		}
		// 设计/相机空间宽：自由比例视口（CameraBoundsOverride）时为视口 RT 像素宽，否者为设计分辨率宽。
		int designWidth = CameraBoundsOverride is StoneEngine.Core.Size2 freeOv && freeOv.Width > 0
			? freeOv.Width
			: Math.Max(1, VirtualResolution.Width);
		float scale = (float)pr.Width / (float)designWidth;
		return new Microsoft.Xna.Framework.Vector2((local.X - (float)pr.Left) / scale, (local.Y - (float)pr.Top) / scale);
	}

	public Microsoft.Xna.Framework.Vector2? ScreenToViewportLocal(Microsoft.Xna.Framework.Vector2 screen)
	{
		Microsoft.Xna.Framework.Rectangle rect = ViewportScreenRect;
		if (rect.Width <= 0 || rect.Height <= 0)
		{
			return screen;
		}
		Microsoft.Xna.Framework.Vector2 local = new Microsoft.Xna.Framework.Vector2(screen.X - (float)rect.Left, screen.Y - (float)rect.Top);
		if (local.X < 0f || local.Y < 0f || local.X >= (float)rect.Width || local.Y >= (float)rect.Height)
		{
			return null;
		}
		return local;
	}

	public Microsoft.Xna.Framework.Vector2 ScreenToViewportLocalUnclamped(Microsoft.Xna.Framework.Vector2 screen)
	{
		Microsoft.Xna.Framework.Rectangle rect = ViewportScreenRect;
		if (rect.Width <= 0 || rect.Height <= 0)
		{
			return screen;
		}
		return new Microsoft.Xna.Framework.Vector2(screen.X - (float)rect.Left, screen.Y - (float)rect.Top);
	}

	public bool ShouldConsumeMouseAt(Microsoft.Xna.Framework.Vector2 screenPoint)
	{
		return ImGuiInputLayer.ShouldConsumeMouseAt(screenPoint, ViewportScreenRect, ImGui?.WantCaptureMouse ?? false, ViewportHoveredByMouse);
	}

	public static bool IsOverViewportGated(bool inputFocused, Microsoft.Xna.Framework.Vector2 mouse, Microsoft.Xna.Framework.Rectangle viewportRect, bool hoveredByMouse)
	{
		return inputFocused && ImGuiInputLayer.IsMouseOverViewportAt(mouse, viewportRect, hoveredByMouse);
	}

	public void ApplyInputRouting(Microsoft.Xna.Framework.Vector2? mouseOverride = null)
	{
		Microsoft.Xna.Framework.Vector2 mouse = mouseOverride ?? new Microsoft.Xna.Framework.Vector2(Mouse.GetState().X, Mouse.GetState().Y);
		IsMouseOverViewport = IsOverViewportGated(IsInputFocused, mouse, ViewportScreenRect, ViewportHoveredByMouse);
		IsMouseInsideViewportRect = IsInputFocused && ViewportScreenRect.Width > 0 && ViewportScreenRect.Height > 0 && mouse.X >= (float)ViewportScreenRect.Left && mouse.X < (float)ViewportScreenRect.Right && mouse.Y >= (float)ViewportScreenRect.Top && mouse.Y < (float)ViewportScreenRect.Bottom;
		ImGuiInputLayer imguiLayer = InputPipeline.GetLayer<ImGuiInputLayer>();
		if (imguiLayer != null)
		{
			imguiLayer.ViewportRect = ViewportScreenRect;
			imguiLayer.ViewportHoveredByMouse = ViewportHoveredByMouse;
		}
		GamePlayerInputLayer layer = InputPipeline.GetLayer<GamePlayerInputLayer>();
		if (layer != null)
		{
			layer.Enabled = IsPlaying && !ViewportInputBlockedByUi;
		}
	}

	public void SyncLayoutFileToProject()
	{
		if (GetService<IImGuiSystem>() is ImGuiSystem imgui)
		{
			imgui.UseIniFile(LayoutFilePath);
		}
	}

	public void SaveProject()
	{
		if (RejectWriteDuringPlay("保存工程"))
		{
			return;
		}
		EditorProject project = Project;
		if (project == null) return;
		// 保存工程 = 全部编辑数据：场景 → 瓦片 → 画布 → GUI 资产 → 后处理 → 图层/枚举 → 编辑器状态 → 布局。
		int sceneCount = SaveAllScenes();
		if (!FlushDirtyTileMaps(out string tileError) && !string.IsNullOrEmpty(tileError))
			DebugLog.Warn("[工程] 瓦片保存失败：" + tileError);
		SaveAllCanvasEdits();
		if (_ui != null && !_ui.SaveGuiEditorsForPlay(out string guiError))
			DebugLog.Warn("[工程] GUI 资产保存失败：" + guiError);
		// ★ 运行时状态必须在 project.Save() 之前回写：后处理以前只靠面板每帧自己回写，
		//   面板未激活 tab（Begin 返回 false 直接 return）或改完当帧就保存时，改动会静默丢失。
		CaptureProjectPostProcessing();
		SyncLayerSettingsToProject(save: false);
		SyncCustomEnumOptionsToProject(save: false);
		PostProcessingDirty = false;
		SyncEditorStateToProject();
		// 2026-12-22 修复：主「保存到工程」此前不写 RenderingSettings.Current 的快照（只保存 scene/engine 组件），
		// 重新打开工程时 Project.Rendering（旧值/默认 Native）又覆盖当前渲染设置 → 用户看到“假保存”。
		// 现在保存工程与「保存渲染设置到工程」同源：总是先抓取当前渲染设置快照再落盘。
		CaptureRenderingSettingsToProject();
		project.Save();
		// 保存后提示一次引用问题（不弹窗；同一个数量只提示一次，避免每次保存都刷屏）。
		int compositeIssues = RefreshCompositeReferenceIssues();
		if (compositeIssues > 0 && compositeIssues != _compositeIssueWarnCount)
		{
			_compositeIssueWarnCount = compositeIssues;
			DebugLog.Warn($"[COMC] 有 {compositeIssues} 处组合控件引用问题（项目 → 修复组合控件引用…）。");
		}
		(GetService<IImGuiSystem>() as ImGuiSystem)?.SaveIniFile();
		DebugLog.Info($"[工程] 已保存：{project.RootPath}（场景 {sceneCount} 个，含布局 {LayoutFilePath}）");
	}

}
