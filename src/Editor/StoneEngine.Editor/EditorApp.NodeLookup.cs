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
	public void FocusSelected()
	{
		Guid? selectedNodeGuid = SelectedNodeGuid;
		if (!selectedNodeGuid.HasValue)
		{
			return;
		}
		Guid g = selectedNodeGuid.GetValueOrDefault();
		if (true)
		{
			Node node = FindLiveNode(g);
			Camera2D cam = EditScene?.EditorCamera;
			if (node?.Transform != null && cam != null)
			{
				cam.Position = node.Transform.GetWorldPosition2D();
			}
		}
	}

	public SceneNodeData? FindSelectedDocNode()
	{
		if (Document != null)
		{
			Guid? selectedNodeGuid = SelectedNodeGuid;
			Guid g = default;
			int num;
			if (selectedNodeGuid.HasValue)
			{
				g = selectedNodeGuid.GetValueOrDefault();
				num = 1;
			}
			else
			{
				num = 0;
			}
			if (num != 0)
			{
				return FindDocNode(Document, g);
			}
		}
		return null;
	}

	public static SceneNodeData? FindDocNode(SceneDocument doc, Guid guid)
	{
		if (doc == null)
		{
			return null;
		}
		foreach (SceneNodeData root in doc.Root.Children)
		{
			SceneNodeData hit = FindInTree(root, guid);
			if (hit != null)
			{
				return hit;
			}
		}
		return null;
	}

	private static SceneNodeData? FindInTree(SceneNodeData node, Guid guid)
	{
		if (node.Guid == guid)
		{
			return node;
		}
		foreach (SceneNodeData child in node.Children)
		{
			SceneNodeData hit = FindInTree(child, guid);
			if (hit != null)
			{
				return hit;
			}
		}
		return null;
	}

	private SceneComponentData? FindComponentData(Guid nodeGuid, string typeKey)
	{
		SceneNodeData node = FindSelectedDocNodeForKey(nodeGuid);
		if (node == null)
		{
			return null;
		}
		if (IsNodePropertyKey(node, typeKey))
		{
			return new SceneComponentData
			{
				Type = typeKey,
				Properties = node.Properties
			};
		}
		return node.Components.FirstOrDefault((SceneComponentData c) => c.Type == typeKey);
	}

	public static string? NodePropertyKeyFor(SceneNodeData? node)
	{
		string? result;
		if (node == null)
		{
			result = null;
		}
		else
		{
			result = (string.IsNullOrEmpty(node.NodeType) ? typeof(Node).FullName : node.NodeType);
		}
		return result;
	}

	private static bool IsNodePropertyKey(SceneNodeData node, string typeKey)
	{
		return string.Equals(NodePropertyKeyFor(node), typeKey, StringComparison.Ordinal);
	}

	public Type? ResolvePropertyHostType(Guid nodeGuid, string typeKey)
	{
		SceneNodeData node = FindSelectedDocNodeForKey(nodeGuid);
		if (node != null && IsNodePropertyKey(node, typeKey))
		{
			return SceneBuilder.ResolveNodeType(node.NodeType) ?? typeof(Node);
		}
		return Registry.Resolve(typeKey);
	}

	public object? FindLivePropertyHost(Guid nodeGuid, string typeKey)
	{
		Node live = FindLiveNode(nodeGuid);
		if (live == null)
		{
			return null;
		}
		SceneNodeData node = FindSelectedDocNodeForKey(nodeGuid);
		if (node != null && IsNodePropertyKey(node, typeKey))
		{
			return live;
		}
		Type type = Registry.Resolve(typeKey);
		return (type == null) ? null : live.Components.FirstOrDefault((IComponent c) => c.GetType() == type);
	}

	private SceneNodeData? FindSelectedDocNodeForKey(Guid nodeGuid)
	{
		if (Document == null)
		{
			return null;
		}
		return FindDocNode(Document, nodeGuid);
	}

	private static bool RemoveNodeFromList(List<SceneNodeData> list, Guid guid)
	{
		SceneNodeData hit = list.FirstOrDefault((SceneNodeData n) => n.Guid == guid);
		if (hit != null)
		{
			list.Remove(hit);
			return true;
		}
		return false;
	}

	private static bool RemoveNodeRecursive(SceneNodeData parent, Guid guid)
	{
		if (RemoveNodeFromList(parent.Children, guid))
		{
			return true;
		}
		foreach (SceneNodeData child in parent.Children)
		{
			if (RemoveNodeRecursive(child, guid))
			{
				return true;
			}
		}
		return false;
	}

	private Node? FindSelectedLiveNode()
	{
		Guid? selectedNodeGuid = SelectedNodeGuid;
		object result;
		if (selectedNodeGuid.HasValue)
		{
			Guid g = selectedNodeGuid.GetValueOrDefault();
			result = FindLiveNode(g);
		}
		else
		{
			result = null;
		}
		return (Node?)result;
	}

	/// <summary>取功能节点声明的编辑器策略（普通节点为 null）。</summary>
	public IEditorNodePolicy? GetEditorNodePolicy(Guid? nodeGuid)
	{
		if (!nodeGuid.HasValue) return null;
		return FindLiveNode(nodeGuid.Value) as IEditorNodePolicy;
	}

	/// <summary>当前选中节点是否锁定 Transform（GUI 节点固定屏幕坐标）。</summary>
	public bool IsTransformLocked(Guid? nodeGuid)
		=> GetEditorNodePolicy(nodeGuid)?.IsTransformLocked == true;

	/// <summary>组件属性是否被功能节点锁定（当前用于 GUIDesktop.Transform）。</summary>
	public bool IsComponentPropertyLocked(Guid nodeGuid, string componentTypeKey, string propertyName)
		=> GetEditorNodePolicy(nodeGuid)?.IsComponentLocked(componentTypeKey) == true;

	private void UpdateSpecialNodeMode(Guid? guid)
	{
		Node? live = guid.HasValue ? FindLiveNode(guid.Value) : null;
		if (live is IEditorNodePolicy policy
		    && string.Equals(policy.ViewportMode, EditorViewportModes.GuiControls, StringComparison.Ordinal))
		{
			if (TileEditMode) ExitTileEditMode();
			// ★ 选中 GUIDesktop 不再自动进入 GUI 控件编辑：必须点检查器「界面资产」旁的「编辑」按钮。
			//   这样节点检查器仍然可用（添加组件/脚本、改 Transform 之外的属性等）。
			if (_guiEditNodeGuid.HasValue && _guiEditNodeGuid != guid)
			{
				_guiEditNodeGuid = null;
				UnbindGuiSession();
				_ui?.CloseGuiEditors();
			}
			if (_guiEditNodeGuid == guid) BindGuiSessionForNode(live);
			return;
		}
		bool wasGuiMode = _guiEditNodeGuid.HasValue;
		_guiEditNodeGuid = null;
		UnbindGuiSession();
		if (wasGuiMode) _ui?.CloseGuiEditors();
		// TileMap 的瓦片编辑必须由用户手动点「编辑」进入；选中节点本身不自动进模式。
		if (TileEditMode && (!guid.HasValue || TileEditNodeGuid != guid))
			ExitTileEditMode();

		// 画布：内容编辑必须<b>显式进入</b>（双击内容区 / Tab / 面板按钮）。
		// 选中节点本身不自动进入 —— 这是"节点 Gizmo 永远可达"的前提（安全出口）。
		// 但一旦选中的不再是同一台画布，立刻退出，避免"左键永远归画布、节点选不中"。
		if (Scope.IsCanvasContent && !Scope.MatchesNode(guid))
		{
			ExitCanvasContent(SceneViewport.CanvasScopeExitReason.SelectionChanged);
		}
	}

	/// <summary>
	/// 进入 GUI 控件编辑模式（仅由检查器「界面资产」旁的「编辑」按钮触发）：
	/// 绑定编辑会话 + 打开控件树面板；节点检查器切换为界面/控件属性。
	/// </summary>
	public bool BeginGuiEditMode()
	{
		DeactivateCompositeInspector();
		Guid? guid = SelectedNodeGuid;
		if (!guid.HasValue) return false;
		Node? live = FindLiveNode(guid.Value);
		if (live == null) return false;
		if (live is not IEditorNodePolicy policy
		    || !string.Equals(policy.ViewportMode, EditorViewportModes.GuiControls, StringComparison.Ordinal))
			return false;
		var desktop = live.GetComponent<StoneEngine.GUI.UIDesktop>();
		if (desktop == null || string.IsNullOrWhiteSpace(desktop.GuiAsset))
		{
			DebugLog.Warn("[GUI] 该 GUIDesktop 没有界面资产，无法进入界面编辑。");
			return false;
		}
		if (TileEditMode) ExitTileEditMode();
		_guiEditNodeGuid = guid;
		BindGuiSessionForNode(live);
		if (!IsSelfCheck) OpenGuiEditorForNode(live);
		DebugLog.Info("[GUI] 进入界面编辑：" + desktop.GuiAsset);
		return true;
	}

	/// <summary>退出 GUI 控件编辑模式（检查器回到普通节点属性）。</summary>
	public void ExitGuiEditMode()
	{
		if (!_guiEditNodeGuid.HasValue) return;
		_guiEditNodeGuid = null;
		UnbindGuiSession();
		_ui?.CloseGuiEditors();
		DebugLog.Info("[GUI] 退出界面编辑。");
	}

	private void OpenGuiEditorForNode(Node live)
	{
		try
		{
			var desktop = live.GetComponent<StoneEngine.GUI.UIDesktop>();
			if (desktop == null || string.IsNullOrWhiteSpace(desktop.GuiAsset)) return;
			var entry = Catalog.Find(desktop.GuiAsset);
			if (entry != null) _ui?.OpenGuiEditor(entry.Uri);
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[GUI] 打开控件树编辑器失败：" + ex.Message);
		}
	}

}
