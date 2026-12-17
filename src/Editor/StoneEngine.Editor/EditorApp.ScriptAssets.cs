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
	private static IDictionary<string, JsonElement?> ReadScriptFields(SceneComponentData comp)
	{
		Dictionary<string, JsonElement?> result = new Dictionary<string, JsonElement?>();
		if (comp != null && comp.Properties.TryGetValue("ScriptFields", out var el) && el.HasValue)
		{
			JsonElement fields = el.GetValueOrDefault();
			if (fields.ValueKind == JsonValueKind.Object)
			{
				foreach (JsonProperty p in fields.EnumerateObject())
				{
					result[p.Name] = p.Value.Clone();
				}
			}
		}
		return result;
	}

	private static FieldInfo? ResolveScriptField(string scriptTypeFullName, string fieldName)
	{
		Type type = Scripts.BehaviourTypes.FirstOrDefault((Type t) => t.FullName == scriptTypeFullName);
		return (type != null) ? ScriptFieldReflection.GetFields(type).FirstOrDefault((FieldInfo f) => f.Name == fieldName) : null;
	}

	public object? GetScriptFieldValue(Guid nodeGuid, string scriptTypeFullName, string fieldName)
	{
		SceneComponentData comp = FindComponentData(nodeGuid, "StoneEngine.Script.API.ScriptComponent");
		FieldInfo field = ResolveScriptField(scriptTypeFullName, fieldName);
		if (comp == null || field == null)
		{
			return null;
		}
		JsonElement? el;
		return ReadScriptFields(comp).TryGetValue(fieldName, out el) ? SceneAssetSerializer.ValueToClr(el, field.FieldType) : null;
	}

	public void SetScriptFieldValue(Guid nodeGuid, string scriptTypeFullName, string fieldName, object? value)
	{
		FieldInfo field = ResolveScriptField(scriptTypeFullName, fieldName);
		if (field == null)
		{
			return;
		}
		object old = GetScriptFieldValue(nodeGuid, scriptTypeFullName, fieldName);
		if (!object.Equals(old, value))
		{
			Commands.Execute(new ChangePropertyCommand("脚本字段." + fieldName, old, value, (object? v) =>
			{
				ApplyScriptFieldSilent(nodeGuid, scriptTypeFullName, fieldName, field, v);
			}));
		}
	}

	private void ApplyScriptFieldSilent(Guid nodeGuid, string scriptTypeFullName, string fieldName, FieldInfo field, object? value)
	{
		SceneComponentData comp = FindComponentData(nodeGuid, "StoneEngine.Script.API.ScriptComponent");
		if (comp == null)
		{
			return;
		}
		IDictionary<string, JsonElement?> dict = ReadScriptFields(comp);
		JsonElement? el = SceneAssetSerializer.ValueToJson(value, field.FieldType);
		if (!el.HasValue)
		{
			dict.Remove(fieldName);
		}
		else
		{
			dict[fieldName] = el;
		}
		if (dict.Count == 0)
		{
			comp.Properties.Remove("ScriptFields");
		}
		else
		{
			comp.Properties["ScriptFields"] = JsonSerializer.SerializeToElement(dict);
		}
		Workspace?.MarkDirty(ActiveSceneNode);
		if (!IsPlaying)
		{
			return;
		}
		Node liveNode = FindLiveNode(nodeGuid);
		if (liveNode == null || !Scripts.TryGetBehaviour(scriptTypeFullName, liveNode, out ScriptBehaviour instance) || instance == null)
		{
			return;
		}
		try
		{
			field.SetValue(instance, value);
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[脚本] 运行中字段回填失败《" + fieldName + "》：" + ex.Message);
		}
	}

	/// <summary>新建脚本时的脚本种类（决定生成的基类、生命周期与是否需要挂载节点）。</summary>
	public enum ScriptCreationKind
	{
		/// <summary>行为脚本（<c>ScriptBehaviour</c>）：必须用 ScriptComponent 挂到场景节点才会实例化。</summary>
		Behaviour = 0,

		/// <summary>全局脚本（<c>Script</c>）：由 ScriptHost 自动实例化并驱动，不需要节点；可直接订阅 GUI 事件。</summary>
		Global = 1,
	}

	/// <summary>创建脚本源文件；<paramref name="kind"/> 选择生成行为脚本还是全局脚本模板。</summary>
	public bool CreateScriptFile(string className, ScriptCreationKind kind = ScriptCreationKind.Behaviour)
	{
		if (RejectWriteDuringPlay("新建脚本文件"))
		{
			return false;
		}
		EditorProject project = Project;
		if (project == null)
		{
			return false;
		}
		className = className?.Trim() ?? string.Empty;
		if (string.IsNullOrEmpty(className) || !IsValidIdentifier(className))
		{
			DebugLog.Warn("[脚本] 类名「" + className + "」非法（需为合法 C# 标识符）");
			return false;
		}
		string dir = project.ScriptsDir;
		Directory.CreateDirectory(dir);
		string path = Path.Combine(dir, className + ".cs");
		if (File.Exists(path))
		{
			DebugLog.Warn("[脚本] Scripts\\" + className + ".cs 已存在");
			return false;
		}
		string source = ScriptTemplateService.BuildScriptSource(project, className, kind,
			out bool customTemplateUsed, out string? templateWarning);
		if (!string.IsNullOrEmpty(templateWarning))
		{
			DebugLog.Warn("[脚本] " + templateWarning);
		}
		File.WriteAllText(path, source);
		DebugLog.Info("[脚本] 已创建 Scripts\\" + className + ".cs（"
			+ (kind == ScriptCreationKind.Global ? "全局脚本" : "行为脚本")
			+ (customTemplateUsed ? "，使用自定义模板" : "，使用内置模板")
			+ "），正在重新加载脚本…");
		Scripts.Reload();
		return true;
	}

	/// <summary>打开「脚本模板」编辑弹窗（行为/全局脚本分别维护自定义模板；随工程保存）。</summary>
	/// <param name="kind">初始显示的类型（默认行为脚本）。</param>
	public void OpenScriptTemplateDialog(ScriptCreationKind kind = ScriptCreationKind.Behaviour)
		=> _ui?.OpenScriptTemplateDialog(kind);

	/// <summary>打开「新建脚本」弹窗（可由菜单/自检调用；会按当前工程/类型重置类名缓冲）。</summary>
	/// <param name="kind">初始脚本类型（默认行为脚本）。</param>
	public void OpenNewScriptDialog(ScriptCreationKind kind = ScriptCreationKind.Behaviour)
		=> _ui?.OpenNewScriptDialog(kind);

	public string EnsureScriptProjectFile()
	{
		EditorProject project = Project;
		if (project == null)
		{
			return string.Empty;
		}
		string safe = SanitizeFileName(project.Name);
		Directory.CreateDirectory(project.CSharpProjectDir);
		string projPath = Path.Combine(project.CSharpProjectDir, safe + ".Scripts.csproj");
		string expected = BuildScriptProjectTemplate(safe);
		if (!File.Exists(projPath))
		{
			File.WriteAllText(projPath, expected);
			DebugLog.Info("[脚本] 已生成脚本工程文件 " + safe + ".Scripts.csproj");
		}
		try
		{
			string current = File.ReadAllText(projPath);
			if (!string.Equals(NormalizeForCompare(current), NormalizeForCompare(expected), StringComparison.Ordinal))
			{
				File.WriteAllText(projPath, expected);
				DebugLog.Info("[脚本] 脚本工程文件已升级到当前模板：" + safe + ".Scripts.csproj（引擎引用列表或目标框架已变化）。若你在其中加过自定义内容，请用版本管理回溯。");
			}
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[脚本] 检查脚本工程文件是否需要升级时失败（保留原文件）：" + ex.Message);
		}
		string slnxPath = Path.Combine(project.CSharpProjectDir, safe + ".Scripts.slnx");
		string slnx = "<Solution>\n  <Project Path=\"" + safe + ".Scripts.csproj\" />\n</Solution>\n";
		if (!File.Exists(slnxPath) || !string.Equals(NormalizeForCompare(File.ReadAllText(slnxPath)), NormalizeForCompare(slnx), StringComparison.Ordinal))
			File.WriteAllText(slnxPath, slnx);
		return projPath;
	}

	private static string NormalizeForCompare(string xml)
	{
		if (string.IsNullOrEmpty(xml))
		{
			return string.Empty;
		}
		return string.Join("\n", from l in xml.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
			select l.TrimEnd() into l
			where l.Trim().Length > 0
			select l);
	}

	public void OpenInVisualStudioCode()
	{
		EditorProject project = Project;
		if (project != null)
		{
			EnsureScriptProjectFile();
			LaunchExternal("code", "\"" + project.CSharpProjectDir + "\"");
		}
	}

	public void OpenInVisualStudio()
	{
		EditorProject project = Project;
		if (project != null)
		{
			string proj = EnsureScriptProjectFile();
			LaunchExternal("devenv", "\"" + proj + "\"");
		}
	}

	private static void LaunchExternal(string exe, string args)
	{
		try
		{
			Process.Start(new ProcessStartInfo(exe, args)
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			DebugLog.Error("[脚本] 无法启动 " + exe + "：" + ex.Message);
		}
	}

	private static bool IsValidIdentifier(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return false;
		}
		for (int i = 0; i < name.Length; i++)
		{
			char c = name[i];
			bool num;
			if (i != 0)
			{
				if (char.IsLetterOrDigit(c))
				{
					continue;
				}
				num = c == '_';
			}
			else
			{
				if (char.IsLetter(c))
				{
					continue;
				}
				num = c == '_';
			}
			if (!num)
			{
				return false;
			}
		}
		return true;
	}

	private static string SanitizeFileName(string name)
	{
		char[] invalidFileNameChars = Path.GetInvalidFileNameChars();
		foreach (char c in invalidFileNameChars)
		{
			name = name.Replace(c, '_');
		}
		return string.IsNullOrEmpty(name) ? "Project" : name;
	}

	private static string BuildScriptTemplate(string projectName, string className,
		ScriptCreationKind kind = ScriptCreationKind.Behaviour)
		=> ScriptTemplateService.Render(ScriptTemplateService.DefaultTemplate(kind), projectName, className);

	private static string BuildScriptProjectTemplate(string safeName)
	{
		return "<Project Sdk=\"Microsoft.NET.Sdk\">\n\n  <PropertyGroup>\n    <TargetFramework>net8.0-windows</TargetFramework>\n    <ImplicitUsings>enable</ImplicitUsings>\n    <Nullable>enable</Nullable>\n    <RootNamespace>" + safeName + ".Scripts</RootNamespace>\n    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>\n  </PropertyGroup>\n\n  <ItemGroup>\n    <Compile Include=\"Scripts\\**\\*.cs\" />\n  </ItemGroup>\n\n  <ItemGroup>\n    <!-- 与运行期 Roslyn 编译同源：脚本可直接使用真实引擎类型（Node / Scene / Component / …） -->\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Core\\StoneEngine.Core.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Utils\\StoneEngine.Utils.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine\\StoneEngine.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Rendering\\StoneEngine.Rendering.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Resources\\StoneEngine.Resources.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Animation\\StoneEngine.Animation.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Physics\\StoneEngine.Physics.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Tilemap\\StoneEngine.Tilemap.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Triggers\\StoneEngine.Triggers.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.AI\\StoneEngine.AI.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Audio\\StoneEngine.Audio.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.GUI\\StoneEngine.GUI.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Particles\\StoneEngine.Particles.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Save\\StoneEngine.Save.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <!-- 门面程序集（SE / ScriptBehaviour 等兼容层） -->\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Script\\StoneEngine.Script.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <!-- 故意不引用：SceneAssets（编辑器装配，.Script 已依赖它，成环）/ Editor / ImGui / Runtime -->\n  </ItemGroup>\n\n</Project>\n";
	}

	private static string SanitizeIdentifier(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return "Project";
		}
		StringBuilder sb = new StringBuilder();
		for (int i = 0; i < name.Length; i++)
		{
			char c = name[i];
			StringBuilder stringBuilder = sb;
			char value;
			if (i != 0)
			{
				value = ((char.IsLetterOrDigit(c) || c == '_') ? c : '_');
			}
			else
			{
				value = (char.IsLetter(c) ? c : '_');
			}
			stringBuilder.Append(value);
		}
		return (sb.Length == 0) ? "Project" : sb.ToString();
	}

	public void OpenSceneDialog()
	{
		using OpenFileDialog dlg = new OpenFileDialog
		{
			Title = "打开场景",
			Filter = "场景资产 (*.scene.json;*.json)|*.scene.json;*.json|所有文件 (*.*)|*.*"
		};
		if (dlg.ShowDialog() == DialogResult.OK)
		{
			OpenScene(dlg.FileName);
		}
	}

	/// <summary>
	/// 打开场景（<b>开标签，绝不替换既有标签</b>）。
	/// <para>
	/// <paramref name="guardUnsaved"/> 仅为调用点兼容而保留：标签模型下"打开"不会再丢任何改动，
	/// 因此不再需要"先保存/丢弃"的确认（旧的整树替换语义已删除）。
	/// </para>
	/// </summary>
	public void OpenScene(string path, bool guardUnsaved = true)
	{
		SceneTab? tab = OpenSceneTab(path, focus: true);
		if (tab == null)
		{
			System.Windows.Forms.MessageBox.Show("打开场景失败：路径无效。", "StoneEngine Editor",
				MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
		else if (tab.LoadState == TabLoadState.Error)
		{
			System.Windows.Forms.MessageBox.Show("打开场景失败：" + tab.LoadError, "StoneEngine Editor",
				MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
	}

	public void SaveScene(SceneGraphNode? target = null)
	{
		if (RejectWriteDuringPlay("保存场景"))
		{
			return;
		}
		// 模板标签保存 .sntpl（而不是场景 JSON）：走模板专属路径
		// ★ 外部改动 + 本地未保存：覆盖是破坏性操作，必须显式确认（保存全部会直接跳过这类标签）
		if (ActiveTab is { ExternalChangeDetected: true } conflictedTab)
		{
			bool overwrite = ExternalConflictSaveOverride?.Invoke(conflictedTab.Title)
				?? System.Windows.Forms.MessageBox.Show(
					$"《{conflictedTab.Title}》的磁盘文件已被外部修改，而当前标签有未保存改动。\n\n" +
					"继续保存会<b>覆盖外部内容</b>。是否覆盖？",
					"外部修改冲突", System.Windows.Forms.MessageBoxButtons.YesNo,
					System.Windows.Forms.MessageBoxIcon.Warning) == System.Windows.Forms.DialogResult.Yes;
			if (!overwrite)
			{
				ShowToast("已取消保存（保留外部文件与本地改动）", 4f);
				return;
			}
		}
		if (ActiveTab is { Kind: TabKind.Template } templateTab)
		{
			SaveTemplateTab(templateTab);
			return;
		}
		SceneWorkspace ws = Workspace;
		if (ws == null)
		{
			return;
		}
		SceneGraphNode node = target ?? ws.ActiveNode;
		if (node != null)
		{
			if (node.FilePath == null || node.IsMissing)
			{
				SaveSceneAs(node);
			}
			else if (ws.SaveNode(node))
			{
				UpdateProjectSceneList(node.FilePath);
				// 同一文件可能被别的标签当子场景/独立标签持有 ⇒ 让它们切回时从磁盘刷新
				MarkTabsContainingPathStale(node.FilePath, ActiveTab);
				if (ActiveTab != null) ClearExternalConflict(ActiveTab);
			}
		}
	}

	public void SaveSceneAs(SceneGraphNode? target = null)
	{
		if (RejectWriteDuringPlay("另存场景"))
		{
			return;
		}
		SceneWorkspace ws = Workspace;
		if (ws == null)
		{
			return;
		}
		SceneGraphNode node = target ?? ws.ActiveNode;
		if (node == null)
		{
			return;
		}
		using SaveFileDialog dlg = new SaveFileDialog
		{
			Title = "另存场景",
			Filter = "场景资产 (*.scene.json)|*.scene.json",
			FileName = (node.Document.Name ?? "scene") + ".scene.json",
			OverwritePrompt = true
		};
		if (dlg.ShowDialog() == DialogResult.OK)
		{
			string written = ws.SaveNodeAs(node, dlg.FileName);
			UpdateProjectSceneList(written);
			DebugLog.Info("[场景] 已另存为：" + written);
		}
	}

	public bool RenameScene(SceneGraphNode? node, string newName)
	{
		if (RejectWriteDuringPlay("重命名场景文件"))
		{
			return false;
		}
		SceneWorkspace ws = Workspace;
		if (ws == null || node == null)
		{
			return false;
		}
		newName = (newName ?? string.Empty).Trim();
		if (newName.Length == 0)
		{
			DebugLog.Warn("[场景] 重命名失败：名称不能为空");
			return false;
		}
		if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
		{
			DebugLog.Warn("[场景] 重命名失败：名称含非法文件名字符（" + newName + "）");
			return false;
		}
		string oldPath = node.FilePath;
		if (string.Equals(newName, node.DisplayName ?? node.Document.Name, StringComparison.Ordinal) && string.IsNullOrEmpty(oldPath))
		{
			return false;
		}
		if (node.Reference != null)
		{
			node.Reference.Name = newName;
			if (node.Parent != null)
			{
				ws.MarkDirty(node.Parent);
			}
		}
		node.Document.Name = newName;
		ws.MarkDirty(node);
		if (string.IsNullOrEmpty(oldPath))
		{
			DebugLog.Info("[场景] 已重命名为「" + newName + "」（该场景尚未落盘，仅改了显示名）");
			return true;
		}
		string dir = Path.GetDirectoryName(oldPath) ?? string.Empty;
		string newPath = Path.Combine(dir, newName + ".scene.json");
		if (string.Equals(newPath, oldPath, StringComparison.OrdinalIgnoreCase))
		{
			SyncProjectAndLog(node, newName, oldPath, oldPath, unchangedPath: true);
			return true;
		}
		if (File.Exists(newPath))
		{
			DebugLog.Warn("[场景] 重命名失败：目标文件已存在（" + newPath + "）");
			return false;
		}
		ws.SaveNodeAs(node, newPath);
		if (File.Exists(oldPath) && ws.Graph.EnumeratePreOrder().Any((SceneGraphNode n) => n != node && string.Equals(n.FilePath, oldPath, StringComparison.OrdinalIgnoreCase)))
		{
			DebugLog.Warn("[场景] 「" + newName + "」已写为新文件，但旧文件仍被其它场景引用，故保留：" + oldPath);
		}
		else if (File.Exists(oldPath))
		{
			try
			{
				File.Delete(oldPath);
			}
			catch (Exception ex)
			{
				DebugLog.Warn("[场景] 旧文件删除失败（可手动清理）：" + ex.Message);
			}
		}
		SyncProjectAndLog(node, newName, oldPath, newPath, unchangedPath: false);
		RetargetAfterSceneRename(oldPath, newPath);
		return true;
	}

	/// <summary>
	/// 场景文件重命名后的"外部引用迁移"：入口配置、标签绑定、工程场景树必须一起跟着走。
	/// <para>
	/// 漏掉任何一处都会留下"影子场景"：<c>EntryScene</c> 还指向旧路径 → 工程场景面板多出一条
	/// "文件缺失"的旧条目（用户看到的就是"重命名后凭空多了一个场景"）；
	/// 标签 <c>CanonicalPath</c> 还指向已删除的旧文件 → 标题不变，且后续保存会按旧路径
	/// 把旧文件重新写出来。
	/// </para>
	/// <para>
	/// 与"另存为"的区别：另存为是<b>新建副本</b>，不自动改启动配置；重命名是<b>同一文件的移动</b>，
	/// 所有指向它的引用都必须跟随。
	/// </para>
	/// </summary>
	private void RetargetAfterSceneRename(string oldPath, string newPath)
	{
		string oldFull = Path.GetFullPath(oldPath);
		string newFull = Path.GetFullPath(newPath);

		// ① 标签路径重绑：标题与 CanonicalPath 一起更新（Id 保持不变，标签不重建、不丢撤销栈）。
		//    只重绑"确实指向旧文件"的标签，避免误伤同名路径的其它工作区。
		foreach (SceneTab tab in _tabs)
		{
			if (tab.CanonicalPath == null) continue;
			if (!string.Equals(Path.GetFullPath(tab.CanonicalPath), oldFull, StringComparison.OrdinalIgnoreCase)) continue;
			tab.RebindPath(newFull);
		}

		// ② 入口场景配置跟随（EntryScene 与 Project.Scenes 同一约定：相对 ScenesDir 的路径）。
		if (Project != null && !string.IsNullOrWhiteSpace(Project.EntryScene))
		{
			string entryRel = Project.EntryScene.Replace('\\', Path.DirectorySeparatorChar)
											   .Replace('/', Path.DirectorySeparatorChar);
			string entryFull = Path.GetFullPath(Path.Combine(Project.ScenesDir, entryRel));
			if (string.Equals(entryFull, oldFull, StringComparison.OrdinalIgnoreCase))
			{
				Project.EntryScene = Path.GetRelativePath(Project.ScenesDir, newFull).Replace('\\', '/');
				Project.Save();
				DebugLog.Info("[场景] 入口场景已跟随重命名 → " + Project.EntryScene);
			}
		}

		// ③ 工程清单兜底：路径写法差异（历史工程可能存 "./X" 或反斜杠）会让 SyncProjectAndLog 的
		//    Remove 未命中，这里按"解析后的绝对路径"再清一遍，避免残留条目继续显示为"文件缺失"。
		if (Project != null)
		{
			bool removed = false;
			for (int i = Project.Scenes.Count - 1; i >= 0; i--)
			{
				string rel = Project.Scenes[i] ?? string.Empty;
				string abs;
				try
				{
					abs = Path.GetFullPath(Path.Combine(Project.ScenesDir,
						rel.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));
				}
				catch { continue; }
				if (!string.Equals(abs, oldFull, StringComparison.OrdinalIgnoreCase)) continue;
				Project.Scenes.RemoveAt(i);
				removed = true;
			}
			if (removed)
			{
				Project.Save();
				DebugLog.Info("[场景] 工程清单已清理旧路径条目：" + oldFull);
			}
		}

		// ④ 工程场景树重算：否则"文件缺失"的影子条目会一直挂到下次手动刷新。
		RefreshProjectScenes();
	}

	private void SyncProjectAndLog(SceneGraphNode node, string newName, string oldPath, string newPath, bool unchangedPath)
	{
		if (Project != null)
		{
			string oldRel = Path.GetRelativePath(Project.ScenesDir, oldPath).Replace('\\', '/');
			if (Project.Scenes.Remove(oldRel))
			{
				Project.Save();
			}
		}
		if (!unchangedPath)
		{
			UpdateProjectSceneList(newPath);
		}
		DebugLog.Info(unchangedPath ? ("[场景] 已重命名为「" + newName + "」（文件路径未变）") : $"[场景] 已重命名为「{newName}」：{oldPath} → {newPath}");
	}

	public Scene? FindLiveScene(SceneGraphNode? node)
	{
		if (!IsPlaying || _playBuild == null || _playGraph == null || node == null)
		{
			return null;
		}
		Guid guid = node.Document.Guid;
		SceneGraphNode cloned = _playGraph.EnumeratePreOrder().FirstOrDefault((SceneGraphNode n) => n.Document.Guid == guid);
		return (cloned != null) ? _playBuild.FindScene(cloned) : null;
	}

	/// <summary>
	/// 运行期全部已装配场景（F6 预览 / F5 同源装配）：播放中取 <c>_playBuild.EnumerateScenes()</c>（前序，父场景在前）；
	/// 非播放或装配结果缺失时回退到当前活动场景（可能为空数组）。播放中不分配新列表。
	/// </summary>
	public IReadOnlyList<Scene> EnumerateRuntimeScenes()
	{
		if (IsPlaying && _playBuild != null)
		{
			IEnumerable<Scene> scenes = _playBuild.EnumerateScenes();
			return scenes as IReadOnlyList<Scene> ?? new List<Scene>(scenes);
		}
		Scene? current = Scenes?.Current;
		return current != null ? new[] { current } : Array.Empty<Scene>();
	}

	/// <summary>
	/// 按 Guid 在运行期场景中查找节点（编辑选中 <see cref="SelectedNodeGuid"/> → 运行节点映射用；
	/// 运行节点 Guid 与文档一致，子场景节点同样命中）。未播放 / 找不到返回 null。
	/// </summary>
	public Node? FindRuntimeNode(Guid guid)
	{
		if (guid == Guid.Empty) return null;
		foreach (Scene scene in EnumerateRuntimeScenes())
		{
			if (scene == null) continue;
			foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
			{
				if (node != null && node.Guid == guid) return node;
			}
		}
		return null;
	}

	/// <summary>节点是否挂有任一 AI 组件（追击 / 感知 / 状态机）——运行期 AI 叠加与自检的统一判定口径（不看 Enabled）。</summary>
	public static bool HasAIComponent(Node? node)
		=> node != null
		   && (node.GetComponent<StoneEngine.AI.Components.ChaseAgentComponent>() != null
		       || node.GetComponent<StoneEngine.AI.Components.AIPerceptionComponent>() != null
		       || node.GetComponent<StoneEngine.AI.Components.AIStateMachineComponent>() != null);

	/// <summary>运行期全部带 AI 组件的节点（前序、按 Guid 去重；非播放时回退当前场景）。供自检/调试使用。</summary>
	public IReadOnlyList<Node> EnumerateRuntimeAINodes()
	{
		var result = new List<Node>();
		var seen = new HashSet<Guid>();
		foreach (Scene scene in EnumerateRuntimeScenes())
		{
			if (scene == null) continue;
			foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
			{
				if (node == null || node.IsNodeDisposed || !HasAIComponent(node)) continue;
				if (!seen.Add(node.Guid)) continue;
				result.Add(node);
			}
		}
		return result;
	}

	public bool SetSceneFrozen(SceneGraphNode? node, bool frozen)
	{
		Scene scene = FindLiveScene(node);
		if (scene == null)
		{
			DebugLog.Warn("[场景] 冻结/解冻只作用于<b>运行中的场景实例</b> —— 请先按 F6 进入视口预览");
			return false;
		}
		if (frozen)
		{
			scene.Freeze();
		}
		else
		{
			scene.Unfreeze();
		}
		DebugLog.Info("[场景] 《" + node.PathLabel + "》已" + (frozen ? "冻结" : "解冻") + "（运行中立即生效：不更新但仍参与显示，递归到子场景）");
		return true;
	}

	public bool? IsSceneFrozen(SceneGraphNode? node)
	{
		return (!IsPlaying) ? ((bool?)null) : FindLiveScene(node)?.IsFreeze;
	}

	public void SetSceneUsePhysics(SceneGraphNode? node, bool enabled)
	{
		if (node != null && node.Document.UsePhysics != enabled)
		{
			node.Document.UsePhysics = enabled;
			Workspace?.MarkDirty(node);
			DebugLog.Info("[场景] 《" + node.PathLabel + "》物理" + (enabled ? "启用" : "禁用") + (node.IsRoot ? "（装载后应用）" : "（已写入，但仅根场景的开关生效）"));
		}
	}

	public void SetSceneTimeScale(SceneGraphNode? node, float value)
	{
		if (node == null)
		{
			return;
		}
		if (value < 0f)
		{
			value = 0f;
		}
		if (!(Math.Abs(node.Document.TimeScale - value) < 0.0001f))
		{
			node.Document.TimeScale = value;
			Workspace?.MarkDirty(node);
			Scene live = FindLiveScene(node);
			if (live != null)
			{
				live.TimeScale = value;
			}
			DebugLog.Info($"[场景] 《{node.PathLabel}》时间缩放 = {value:0.###}" + ((live != null) ? "（已立即应用）" : "（装载后生效）"));
		}
	}

	public int SaveAllScenes()
	{
		if (RejectWriteDuringPlay("保存场景"))
		{
			return 0;
		}
		// ★ 跨标签保存：旧实现只保存活动工作区，标签化后其余标签的改动会被静默遗忘。
		int saved = 0;
		var savedWorkspaces = new HashSet<SceneWorkspace>();
		foreach (SceneTab tab in _tabs.ToList())
		{
			if (tab.Workspace == null) continue;
			// 共享子场景视图与父标签是同一工作区：只保存一次
			if (!savedWorkspaces.Add(tab.Workspace)) continue;
			if (tab.Kind == TabKind.Template)
			{
				if (tab.IsDirty) SaveTemplateTab(tab);
				continue;
			}
			if (tab.ExternalChangeDetected)
			{
				DebugLog.Warn("[场景] 跳过保存（磁盘已被外部修改，需显式确认覆盖）：" + tab.Title);
				continue;
			}
			// 记录本标签将要落盘的场景路径：保存后让"其它持有同一文件的标签"待刷新
			var savingPaths = tab.Workspace.EnumerateDirty()
				.Select(n => n.FilePath).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
			int tabSaved = tab.Workspace.SaveAll();
			foreach (string path in savingPaths) MarkTabsContainingPathStale(path, tab);
			ClearExternalConflict(tab);
			saved += tabSaved;
			foreach (SceneGraphNode node in tab.Workspace.EnumerateDirty())
			{
				DebugLog.Warn("[场景] 《" + node.PathLabel + "》（标签《" + tab.Title + "》）尚无磁盘路径，未保存（请先对该场景「另存为」）");
			}
			if (tabSaved > 0)
			{
				DebugLog.Info($"[场景] 标签《{tab.Title}》保存 {tabSaved} 个场景");
			}
		}
		return saved;
	}

	private void UpdateProjectSceneList(string path)
	{
		if (Project != null)
		{
			string rel = Path.GetRelativePath(Project.ScenesDir, path).Replace('\\', '/');
			if (!Project.Scenes.Contains(rel))
			{
				Project.Scenes.Add(rel);
			}
			Project.Save();
		}
	}

	public void RefreshCatalog()
	{
		if (Project == null)
		{
			return;
		}
		try
		{
			ShaderLibrary.SetSearchRoots(Project.ContentDir, Path.Combine(AppContext.BaseDirectory, "Content"));
			// ★ 模板装载源（编辑器侧）：文件实现，能吃磁盘最新内容。
			//   与 Player 的 ResourceNodeTemplateSource 之间只靠"资产名"对齐。
			SceneAssetSerializer.TemplateSource = new FileNodeTemplateSource(Project.ContentDir);
			Catalog.Load(Project);
			Catalog.RegisterAll(GetService<IResourceManager>());
			Catalog.WriteManifest();
			AudioSource.ClipUriResolver = (string name) => Catalog.Find(name)?.Uri;
			RefreshProjectScenes();
			GuiThemes.ResetCache();
			// GUI 资产文本缓存失效：新场景/预览必须读到磁盘最新内容（否则新控件"消失"）。
			IResourceManager? cacheManager = GetService<IResourceManager>();
			if (cacheManager != null)
			{
				foreach (var guiAsset in Catalog.GuiFiles) cacheManager.Invalidate(guiAsset.Name);
				foreach (var compositeAsset in Catalog.CompositeControls) cacheManager.Invalidate(compositeAsset.Name);
			}
			RefreshCompositeControls();
			// 目录变了 → 引用问题数跟着刷新（菜单项角标/保存提示读这个缓存，避免每帧扫描）。
			RefreshCompositeReferenceIssues();
		}
		catch (Exception ex)
		{
			Debug.WriteLine("[Editor] 资产目录刷新失败：" + ex.Message);
		}
	}

	public void ImportAssets(IEnumerable<string> files, string? subDir = null)
	{
		if (RejectWriteDuringPlay("导入资产"))
		{
			return;
		}
		if (Project == null)
		{
			return;
		}
		int imported = 0;
		foreach (string file in files)
		{
			if (AssetImporter.Import(Project, file, subDir) != null)
			{
				imported++;
			}
		}
		if (imported > 0)
		{
			RefreshCatalog();
			ReloadScene();
		}
	}

	public void DeleteAsset(string? relativePath)
	{
		if (RejectWriteDuringPlay("删除资产"))
		{
			return;
		}
		if (Project == null || string.IsNullOrEmpty(relativePath))
		{
			return;
		}
		try
		{
			string abs = Path.Combine(Project.ContentDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
			if (File.Exists(abs))
			{
				File.Delete(abs);
			}
			RefreshCatalog();
			ReloadScene();
		}
		catch (Exception ex)
		{
			System.Windows.Forms.MessageBox.Show("删除资产失败：" + ex.Message);
		}
	}

	// ==================== 运行时退出（IGameHost.RequestExit 的宿主侧）====================

}
