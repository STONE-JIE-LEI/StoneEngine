using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Core;
using StoneEngine.Editor.Data;
using StoneEngine.Script;

namespace StoneEngine.Editor;

/// <summary>
/// 新建项目向导 / 已有工程「引擎功能模块」设置的 EditorApp 侧接线。
/// <para>
/// 向导的 UI 在 <c>UI/NewProjectWizardDialog.cs</c>、<c>UI/ProjectModulesDialog.cs</c>，
/// 纯规则在 <c>Data/NewProjectWizardModel.cs</c>；本文件只负责：
/// 打开入口、把模块选择写入工程（EnabledModules → Save → EnsureScriptProjectFile → ApplyScriptModuleScope）。
/// 新建工程的完整管线在 <c>EditorApp.ProjectOps.cs:CreateProjectFromWizard</c>。
/// </para>
/// </summary>
public sealed partial class EditorApp : EngineGame
{
	/// <summary>请求打开已有工程的「引擎功能模块」设置窗口（菜单「项目 → 引擎功能模块…」入口）。</summary>
	public void RequestProjectModulesDialog()
	{
		if (_ui == null)
		{
			DebugLog.Warn("[工程] 引擎功能模块设置窗口不可用：编辑器 UI 尚未初始化。");
			return;
		}
		_ui.RequestProjectModulesDialog();
	}

	/// <summary>
	/// 保存已有工程的引擎功能模块配置：
	/// 校验 → 写 <see cref="EditorProject.EnabledModules"/>（显式、依赖闭包）→ <c>Project.Save()</c>
	/// → <see cref="EnsureScriptProjectFile"/> → <see cref="ApplyScriptModuleScope"/>（脚本引用范围 + 必要时热重载）。
	/// <para>只在 UI 线程调用；运行/预览期间（写盘闸门）拒绝。失败时尽量恢复内存中的旧模块列表。</para>
	/// </summary>
	/// <param name="moduleIds">用户选择的模块 ID 集合（会被规范化；未知 ID/缺必要模块/依赖缺失均拒绝）。</param>
	/// <param name="error">失败原因（成功为空）。</param>
	/// <returns>保存并重建脚本工程成功返回 true。</returns>
	public bool SaveProjectModules(IReadOnlyList<string> moduleIds, out string error)
	{
		error = string.Empty;
		EditorProject? project = Project;
		if (project == null)
		{
			error = "尚未打开工程。";
			return false;
		}
		if (IsPlaying || IsPlayBuilding)
		{
			error = "请先结束运行/视口预览，再修改引擎功能模块配置。";
			return false;
		}
		if (EditorProject.WritesBlocked)
		{
			error = "当前处于运行期写盘闸门内，无法保存引擎功能模块配置。";
			return false;
		}
		if (moduleIds == null)
		{
			error = "模块配置为空。";
			return false;
		}

		List<string> errors = EngineModuleCatalog.Validate(moduleIds);
		if (errors.Count > 0)
		{
			error = "引擎功能模块配置无效：" + string.Join("；", errors);
			return false;
		}

		List<string> normalized = EngineModuleCatalog.ResolveEnabled(moduleIds).ToList();
		List<string>? previous = project.EnabledModules == null ? null : new List<string>(project.EnabledModules);
		project.EnabledModules = normalized;

		try
		{
			project.Save();
		}
		catch (Exception ex)
		{
			project.EnabledModules = previous;
			error = "保存引擎功能模块配置失败：" + ex.Message;
			DebugLog.Error("[工程] 保存引擎功能模块配置失败", ex);
			return false;
		}

		try
		{
			EnsureScriptProjectFile();
		}
		catch (Exception ex)
		{
			error = "模块配置已写入工程，但重建脚本工程文件失败：" + ex.Message;
			DebugLog.Error("[工程] 模块配置已保存，但重建脚本工程文件失败", ex);
			return false;
		}

		// 模块集合变了 ⇒ 脚本运行期引用范围（ScriptOptions.ReferenceScope）必须同步，
		// 否则 Roslyn 仍按旧引用集编译、生成 csproj 与运行期不一致。
		// ApplyScriptModuleScope() 会 BumpVersion 并在 scope 变化且脚本系统就绪时触发热重载。
		try
		{
			ApplyScriptModuleScope();
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[工程] 模块配置已保存，但应用脚本引用范围失败：" + ex.Message);
			try
			{
				if (Scripts.IsInitialized) Scripts.Reload();
			}
			catch (Exception reloadEx)
			{
				DebugLog.Warn("[工程] 脚本重载也失败：" + reloadEx.Message);
			}
		}

		DebugLog.Info("[工程] 引擎功能模块配置已保存：" + string.Join(", ", normalized)
			+ "（" + EngineModuleCatalog.GetSignature(normalized) + "）；请重新构建以应用新的模块集合。");
		return true;
	}
}
