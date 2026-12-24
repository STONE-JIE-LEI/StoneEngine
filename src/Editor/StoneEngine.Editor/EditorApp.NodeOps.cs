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
	public void RemoveNode(Guid guid)
	{
		if (Document == null)
		{
			return;
		}
		// ★ 被引用的父场景节点：先让用户看到"哪些子场景引用了它"，确认后在删除前自动移除这些引用
		SceneNodeData? deleting = FindDocNode(Document, guid);
		List<DocSnapshotCommand> referenceCommands = new();
		if (deleting != null)
		{
			if (!ConfirmDeleteWithReferences(deleting, out int referenceCount)) return;
			if (referenceCount > 0) referenceCommands = CreateReferenceRemovalCommands(guid);
		}
		var deleteCommand = new DocSnapshotCommand("删除节点", Document, BindActiveSceneApply(), () =>
		{
			bool flag = RemoveNodeFromList(Document.Root.Children, guid);
			if (!flag)
			{
				foreach (SceneNodeData current in Document.Root.Children)
				{
					if (RemoveNodeRecursive(current, guid))
					{
						flag = true;
						break;
					}
				}
			}
			if (flag && SelectedNodeGuid == guid)
			{
				SelectedNodeGuid = null;
			}
		});

		if (referenceCommands.Count > 0)
		{
			// 跨文档一步撤销：先恢复父节点、再按逆序恢复各子场景引用
			var parts = new List<IEditorCommand>(referenceCommands.Count + 1);
			parts.AddRange(referenceCommands);
			parts.Add(deleteCommand);
			Commands.Push(new CompositeCommand("删除节点（含引用清理）", parts));
			Workspace?.MarkActiveDirty();
			RefreshReferenceClonesForScene(ActiveSceneNode, reload: false);
		}
		else
		{
			PushStructuralCommand(deleteCommand);
		}
		ReloadScene();
	}

	public void RenameNode(string name)
	{
		if (string.IsNullOrEmpty(name) || Document == null)
		{
			return;
		}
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
		if (num == 0)
		{
			return;
		}
		SceneNodeData old = FindSelectedDocNode();
		if (old == null)
		{
			return;
		}
		string oldName = old.Name;
		if (oldName == name)
		{
			return;
		}
		Commands.Execute(new ChangePropertyCommand("重命名", oldName, name, (object? v) =>
		{
			SceneNodeData sceneNodeData = FindDocNode(Document, g);
			if (sceneNodeData != null)
			{
				sceneNodeData.Name = (string)v;
				EditorScene editScene = EditScene;
				if (editScene != null)
				{
					editScene.Name = Document.Name;
				}
			}
			ReloadScene();
		}));
		RenameBuffer = name;
	}

	public void SetNodeEnabled(bool enabled)
	{
		if (Document == null)
		{
			return;
		}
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
		if (num == 0)
		{
			return;
		}
		SceneNodeData node = FindSelectedDocNode();
		if (node == null)
		{
			return;
		}
		bool old = node.Enabled;
		if (old == enabled)
		{
			return;
		}
		Commands.Execute(new ChangePropertyCommand("启用节点", old, enabled, (object? v) =>
		{
			SceneNodeData sceneNodeData = FindDocNode(Document, g);
			if (sceneNodeData != null)
			{
				sceneNodeData.Enabled = (bool)v;
			}
			ReloadScene();
		}));
	}

	public void SetNodeTimeScaleMode(TimeScaleMode mode)
	{
		if (Document == null)
		{
			return;
		}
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
		if (num == 0)
		{
			return;
		}
		SceneNodeData node = FindSelectedDocNode();
		if (node == null)
		{
			return;
		}
		TimeScaleMode old = node.TimeScaleMode;
		if (old == mode)
		{
			return;
		}
		FindLiveNode(g).TimeScaleMode = mode;
		Commands.Execute(new ChangePropertyCommand("时间缩放模式", old, mode, (object? v) =>
		{
			SceneNodeData sceneNodeData = FindDocNode(Document, g);
			if (sceneNodeData != null)
			{
				sceneNodeData.TimeScaleMode = (TimeScaleMode)v;
			}
			FindLiveNode(g).TimeScaleMode = (TimeScaleMode)v;
		}));
	}

	public void SetNodeTimeScale(float scale)
	{
		if (Document == null)
		{
			return;
		}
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
		if (num == 0)
		{
			return;
		}
		SceneNodeData node = FindSelectedDocNode();
		if (node == null)
		{
			return;
		}
		float old = node.TimeScale;
		if (Math.Abs(old - scale) < 0.0001f)
		{
			return;
		}
		FindLiveNode(g).TimeScale = scale;
		Commands.Execute(new ChangePropertyCommand("时间缩放", old, scale, (object? v) =>
		{
			SceneNodeData sceneNodeData = FindDocNode(Document, g);
			if (sceneNodeData != null)
			{
				sceneNodeData.TimeScale = (float)v;
			}
			FindLiveNode(g).TimeScale = (float)v;
		}));
	}

	public static bool IsUniqueComponent(Type? type)
	{
		return type != null && Attribute.IsDefined(type, typeof(UniqueComponentAttribute));
	}

	public static bool IsRequiredComponent(Type? type)
	{
		return type != null && Attribute.IsDefined(type, typeof(RequiredComponentAttribute));
	}

	public bool AddComponent(Guid nodeGuid, string typeKey)
	{
		if (Document == null)
		{
			return false;
		}
		SceneNodeData node = FindDocNode(Document, nodeGuid);
		if (node == null)
		{
			return false;
		}
		Type compType = Registry.Resolve(typeKey);
		Type? nodeType = SceneBuilder.ResolveNodeType(node.NodeType) ?? typeof(Node);
		if (!SceneComponentRegistry.IsAllowedForNodeType(compType ?? typeof(object), nodeType))
		{
			DebugLog.Warn($"[编辑器] 组件 {typeKey} 只允许挂到功能节点 {node.NodeType ?? nameof(Node)} 的专属类型上");
			return false;
		}
		if (IsUniqueComponent(compType) && node.Components.Any((SceneComponentData c) => c.Type == typeKey))
		{
			return false;
		}
		if (node.Components.Any((SceneComponentData c) => c.Type == typeKey))
		{
			return false;
		}
		PushStructuralCommand(new DocSnapshotCommand("添加组件", Document, BindActiveSceneApply(), () =>
		{
			FindDocNode(Document, nodeGuid)?.Components.Add(new SceneComponentData
			{
				Type = typeKey
			});
		}));
		ReloadScene();

		// TrackPlayer 添加时自动检测"对应的 .anim 剪辑"：优先 Animator 已声明的剪辑，
		// 否则按节点名匹配同名资产（唯一命中才自动绑定）。绑定后剪辑轨道在轨道编辑器里只读展示。
		if (string.Equals(typeKey, typeof(TrackPlayer).FullName, StringComparison.Ordinal))
			TryAutoBindTrackPlayerClip(nodeGuid, typeKey);

		return true;
	}

	/// <summary>
	/// 给刚添加的 TrackPlayer 自动检测并绑定 .anim 剪辑（只做一次；ClipName 已有值则跳过）。
	/// 规则：① 同节点 Animator.ClipName 优先；② 否则资产名/文件名与节点名相同且唯一命中。
	/// 多个同名候选时保持未绑定并记录警告（让用户在检查器手选，避免猜错）。
	/// </summary>
	private void TryAutoBindTrackPlayerClip(Guid nodeGuid, string typeKey)
	{
		if (Document == null) return;
		SceneNodeData? node = FindDocNode(Document, nodeGuid);
		if (node == null) return;

		object? current = GetProperty(nodeGuid, typeKey, "ClipName");
		if (current is string s && !string.IsNullOrWhiteSpace(s)) return;

		string? candidate = null;
		var animatorComp = node.Components.FirstOrDefault(c => c.Type == typeof(Animator).FullName);
		if (animatorComp != null
			&& animatorComp.Properties.TryGetValue("ClipName", out var clipEl))
		{
			candidate = SceneAssetSerializer.ValueToClr(clipEl, typeof(string)) as string;
		}

		if (string.IsNullOrWhiteSpace(candidate))
		{
			var matches = Catalog.Animations.Where(a =>
				string.Equals(a.Name, node.Name, StringComparison.OrdinalIgnoreCase)
				|| string.Equals(Path.GetFileName(a.Name), node.Name, StringComparison.OrdinalIgnoreCase)
				|| string.Equals(Path.GetFileNameWithoutExtension(a.DisplayName), node.Name,
					StringComparison.OrdinalIgnoreCase)).ToList();
			if (matches.Count == 1)
			{
				candidate = matches[0].Name;
			}
			else if (matches.Count > 1)
			{
				DebugLog.Warn($"[TrackPlayer] 节点《{node.Name}》检测到 {matches.Count} 个同名 .anim，" +
					"未自动绑定；请在检查器「外部剪辑」里手动选择。");
			}
		}

		if (string.IsNullOrWhiteSpace(candidate)) return;
		SetProperty(nodeGuid, typeKey, "ClipName", candidate);
		DebugLog.Info($"[TrackPlayer] 已自动绑定剪辑《{candidate}》（剪辑专属轨道只读，编辑请打开 .anim）。");
	}

	public bool RemoveComponent(Guid nodeGuid, string typeKey)
	{
		if (Document == null)
		{
			return false;
		}
		SceneNodeData node = FindDocNode(Document, nodeGuid);
		if (node == null)
		{
			return false;
		}
		Type compType = Registry.Resolve(typeKey);
		if (IsRequiredComponent(compType))
		{
			return false;
		}
		bool removed = false;
		PushStructuralCommand(new DocSnapshotCommand("删除组件", Document, BindActiveSceneApply(), () =>
		{
			SceneNodeData sceneNodeData = FindDocNode(Document, nodeGuid);
			if (sceneNodeData != null)
			{
				SceneComponentData sceneComponentData = sceneNodeData.Components.FirstOrDefault((SceneComponentData c) => c.Type == typeKey);
				if (sceneComponentData != null)
				{
					sceneNodeData.Components.Remove(sceneComponentData);
					removed = true;
				}
			}
		}));
		if (removed)
		{
			ReloadScene();
		}
		if (removed && _editComponentKey == typeKey)
		{
			EditComponentKey = SceneComponentRegistry.DefaultKey(typeof(Transform));
		}
		return removed;
	}

	public object? GetProperty(Guid nodeGuid, string typeKey, string propName)
	{
		if (IsPlaying)
		{
			object livePlay = FindLivePropertyHost(nodeGuid, typeKey);
			Type playType = ResolvePropertyHostType(nodeGuid, typeKey);
			ScenePropertyInfo playInfo = ((playType != null) ? ScenePropertyReflection.GetProperties(playType).FirstOrDefault((ScenePropertyInfo p) => p.Name == propName) : null);
			if (livePlay != null && playInfo != null && playInfo.CanReadEffective)
			{
				return ScenePropertyReflection.GetValue(livePlay, playInfo);
			}
		}
		SceneComponentData comp = FindComponentData(nodeGuid, typeKey);
		Type type = ResolvePropertyHostType(nodeGuid, typeKey);
		ScenePropertyInfo info = ((type != null) ? ScenePropertyReflection.GetProperties(type).FirstOrDefault((ScenePropertyInfo p) => p.Name == propName) : null);
		if (comp != null && info != null && comp.Properties.TryGetValue(propName, out var el))
		{
			return SceneAssetSerializer.ValueToClr(el, info.PropertyType);
		}
		if (info == null || !info.CanReadEffective)
		{
			return null;
		}
		object liveComp = FindLivePropertyHost(nodeGuid, typeKey);
		object value = ((liveComp != null) ? ScenePropertyReflection.GetValue(liveComp, info) : null);
		if (value != null && info.CanWriteEffective && comp != null && !comp.Properties.ContainsKey(propName))
		{
			JsonElement? el2 = SceneAssetSerializer.ValueToJson(value, info.PropertyType);
			if (el2.HasValue)
			{
				comp.Properties[propName] = el2;
			}
		}
		return value;
	}

	public void SetProperty(Guid nodeGuid, string typeKey, string propName, object? value)
	{
		// ★ 运行期调参<b>不入撤销栈</b>：否则停止后按 Ctrl+Z 会把"已不存在的运行时改动"
		//   回放到设计文档上（ApplyPropertySilent 在非播放态会写文档）。
		if (IsPlaying)
		{
			ApplyPropertySilent(nodeGuid, typeKey, propName, value);
			return;
		}
		object old = GetProperty(nodeGuid, typeKey, propName);
		if (!object.Equals(old, value))
		{
			Commands.Execute(new ChangePropertyCommand(typeKey + "." + propName, old, value, (object? v) =>
			{
				ApplyPropertySilent(nodeGuid, typeKey, propName, v);
			}));
		}
	}

	public void SetProperties(Guid nodeGuid, string typeKey, params (string Name, object? Value)[] values)
	{
		if (IsPlaying)
		{
			foreach ((string Name, object? Value) item in values)
			{
				ApplyPropertySilent(nodeGuid, typeKey, item.Name, item.Value);
			}
			return;
		}
		List<(string, object, object)> items = new List<(string, object, object)>();
		for (int i = 0; i < values.Length; i++)
		{
			(string Name, object? Value) tuple = values[i];
			string name = tuple.Name;
			object value = tuple.Value;
			object old = GetProperty(nodeGuid, typeKey, name);
			if (!object.Equals(old, value))
			{
				items.Add((name, old, value));
			}
		}
		if (items.Count == 0)
		{
			return;
		}
		_colliderSyncBatchDepth++;
		try
		{
			Commands.Execute(new BatchPropertyCommand(typeKey + "（多属性）", items.ToArray(), (string nm, object? v) =>
			{
				ApplyPropertySilent(nodeGuid, typeKey, nm, v);
			}));
		}
		finally
		{
			EndColliderBatch(nodeGuid, typeKey + "（批量）");
		}
	}

	public void SetPropertiesAndLayerMasks(Guid nodeGuid, string typeKey, (string Name, object? Value)[] values, IReadOnlyList<LayerMaskEdit>? maskEdits)
	{
		if (IsPlaying)
		{
			if (values != null)
			{
				foreach ((string Name, object? Value) item in values)
				{
					ApplyPropertySilent(nodeGuid, typeKey, item.Name, item.Value);
				}
			}
			// 图层掩码属于文档结构，运行期直接丢弃（不改底稿）。
			return;
		}
		List<(string, object, object)> items = new List<(string, object, object)>();
		if (values != null)
		{
			for (int i = 0; i < values.Length; i++)
			{
				(string Name, object? Value) tuple = values[i];
				string name = tuple.Name;
				object value = tuple.Value;
				object old = GetProperty(nodeGuid, typeKey, name);
				if (!object.Equals(old, value))
				{
					items.Add((name, old, value));
				}
			}
		}
		List<LayerMaskEdit> masks = new List<LayerMaskEdit>();
		if (FindLiveNode(nodeGuid) is TileMap map && maskEdits != null)
		{
			foreach (LayerMaskEdit e in maskEdits)
			{
				TileLayer layer = map.GetLayer(e.LayerIndex);
				if (layer != null)
				{
					string liveName = (string.IsNullOrWhiteSpace(layer.Data?.Name) ? $"第 {e.LayerIndex} 层" : layer.Data.Name);
					if (string.Equals(liveName, e.LayerName, StringComparison.Ordinal) && layer.Mask != e.NewMask)
					{
						masks.Add(new LayerMaskEdit(e.LayerIndex, e.LayerName, layer.Mask, e.NewMask));
					}
				}
			}
		}
		if (items.Count == 0 && masks.Count == 0)
		{
			return;
		}
		BatchPropertyCommand propCmd = ((items.Count > 0) ? new BatchPropertyCommand(typeKey + "（多属性）", items.ToArray(), (string nm, object? v) =>
		{
			ApplyPropertySilent(nodeGuid, typeKey, nm, v);
		}) : null);
		LayerMaskBatchCommand maskCmd = ((masks.Count > 0) ? new LayerMaskBatchCommand("图层碰撞掩码", masks.ToArray(), (int idx, string ln, TileLayerMask m) =>
		{
			ApplyLayerMaskLive(nodeGuid, idx, ln, m);
		}) : null);
		try
		{
			Commands.Execute(new CompositeCommand("生成碰撞体（瓦片地图）", new IEditorCommand[2] { propCmd, maskCmd }, () =>
			{
				_colliderSyncBatchDepth++;
			}, () =>
			{
				EndColliderBatch(nodeGuid, "生成碰撞体（瓦片地图）");
			}));
		}
		finally
		{
			if (_colliderSyncBatchDepth > 0)
			{
				_colliderSyncBatchDepth = 0;
				EndColliderBatch(nodeGuid, "生成碰撞体（瓦片地图）");
			}
		}
	}

	private void ApplyLayerMaskLive(Guid nodeGuid, int layerIndex, string layerName, TileLayerMask mask)
	{
		TileLayer layer = ((FindLiveNode(nodeGuid) is TileMap map) ? map.GetLayer(layerIndex) : null);
		string liveName;
		if (layer == null)
		{
			liveName = string.Empty;
		}
		else
		{
			liveName = (string.IsNullOrWhiteSpace(layer.Data?.Name) ? $"第 {layerIndex} 层" : layer.Data.Name);
		}
		if (layer == null || !string.Equals(liveName, layerName, StringComparison.Ordinal))
		{
			DebugLog.Warn($"[瓦片碰撞体] 掩码写回跳过：第 {layerIndex} 层不是《{layerName}》");
			return;
		}
		layer.SetMask(mask);
		layer.Data.Mask = mask;
		_layerMaskDirty = true;
		if (_colliderSyncBatchDepth > 0)
		{
			_tileColliderRebuildPending = true;
			return;
		}
		TileMapCollision2D c = FindLiveNode(nodeGuid)?.Components.OfType<TileMapCollision2D>().FirstOrDefault();
		if (c != null)
		{
			RebuildTileColliderLive(c, $"图层掩码#{layerIndex}");
		}
	}

	private void EndColliderBatch(Guid nodeGuid, string reason)
	{
		if (_colliderSyncBatchDepth > 0)
		{
			_colliderSyncBatchDepth--;
		}
		if (_colliderSyncBatchDepth > 0 || (!_colliderSyncPending && !_tileColliderRebuildPending && !_layerMaskDirty))
		{
			return;
		}
		Node liveNode = FindLiveNode(nodeGuid);
		if (_colliderSyncPending)
		{
			_colliderSyncPending = false;
			RigidBody2D liveBody = liveNode?.Components.OfType<RigidBody2D>().FirstOrDefault();
			if (liveBody != null)
			{
				SyncColliderLive(liveBody, reason);
			}
		}
		if (_tileColliderRebuildPending)
		{
			_tileColliderRebuildPending = false;
			TileMapCollision2D liveTileCollider = liveNode?.Components.OfType<TileMapCollision2D>().FirstOrDefault();
			if (liveTileCollider != null)
			{
				RebuildTileColliderLive(liveTileCollider, reason);
			}
		}
		if (_layerMaskDirty)
		{
			_layerMaskDirty = false;
			PersistLayerMasks(liveNode as TileMap);
		}
	}

	private void PersistLayerMasks(TileMap? map)
	{
		if (map != null)
		{
			string err = SaveTileMapAsset(map);
			if (err == null)
			{
				DebugLog.Info("[瓦片碰撞体] 图层掩码已写回 .setmx");
			}
			else
			{
				DebugLog.Warn("[瓦片碰撞体] 图层掩码未写回资产：" + err + "（内存已生效；检查器下次改层属性会自动重试）");
			}
		}
	}

	public IComponent? FindLiveComponent(Guid nodeGuid, string typeKey)
	{
		if (!IsPlaying)
		{
			return null;
		}
		return FindLiveNode(nodeGuid)?.Components.FirstOrDefault((IComponent c) => Registry.ResolveKey(c.GetType()) == typeKey);
	}

	public bool InvokeSceneMethod(Node? liveNode, string typeKey, SceneMethodInfo info, out string? error)
	{
		error = null;
		if (liveNode == null)
		{
			error = "实况节点不存在（场景未装载）";
			return false;
		}
		object instance = ((liveNode != null && NodePropertyKeyFor(FindSelectedDocNodeForKey(liveNode.Guid)) == typeKey) ? ((object)liveNode) : ((object)liveNode.Components.FirstOrDefault((IComponent c) => Registry.ResolveKey(c.GetType()) == typeKey)));
		if (instance == null)
		{
			error = "实况节点上未找到组件 " + typeKey;
			return false;
		}
		if (!PrepareAudioPreview(instance, info, out string audioError))
		{
			error = audioError;
			DebugLog.Warn($"[场景方法] {typeKey}.{info.Name}：{audioError}");
			return false;
		}
		bool ok = SceneMethodReflection.TryInvoke(info, instance, out error);
		if (!ok)
		{
			DebugLog.Warn($"[场景方法] {typeKey}.{info.Name}：{error}");
		}
		return ok;
	}

	private bool PrepareAudioPreview(object instance, SceneMethodInfo info, out string? error)
	{
		error = null;
		AudioSource source = instance as AudioSource;
		if (source == null)
		{
			return true;
		}
		if (!string.Equals(info.Name, "Play", StringComparison.Ordinal))
		{
			return true;
		}
		AudioSystem system = StoneEngine.Audio.Audio.System;
		if (system == null)
		{
			error = "音频系统未初始化：请先 F6 视口预览或 F5 运行一次再试听";
			return false;
		}
		if (string.IsNullOrWhiteSpace(source.ClipName))
		{
			error = "AudioSource.ClipName 为空";
			return false;
		}
		if (system.GetClip(source.ClipName) == null)
		{
			AssetCatalog.AssetEntry entry = Catalog.AudioClips.FirstOrDefault((AssetCatalog.AssetEntry a) => string.Equals(a.Name, source.ClipName, StringComparison.Ordinal)) ?? Catalog.AudioClips.FirstOrDefault((AssetCatalog.AssetEntry a) => string.Equals(a.DisplayName, source.ClipName, StringComparison.Ordinal)) ?? Catalog.AudioClips.FirstOrDefault((AssetCatalog.AssetEntry a) => string.Equals(Path.GetFileNameWithoutExtension(a.RelativePath), source.ClipName, StringComparison.Ordinal)) ?? Catalog.AudioClips.FirstOrDefault((AssetCatalog.AssetEntry a) => a.Name.EndsWith("/" + source.ClipName, StringComparison.Ordinal));
			if (entry == null)
			{
				error = "剪辑《" + source.ClipName + "》不在工程 Content 中";
				return false;
			}
			try
			{
				system.RegisterClip(source.ClipName, entry.Uri);
				DebugLog.Info($"[音频试听] 已从 Content 注册剪辑《{source.ClipName}》（{entry.Uri}）");
			}
			catch (Exception ex)
			{
				error = $"剪辑加载失败《{source.ClipName}》：{ex.GetType().Name}: {ex.Message}";
				return false;
			}
		}
		if (source.Spatialized3D)
		{
			Transform transform = source.MountNode?.Transform;
			if (transform != null)
			{
				Microsoft.Xna.Framework.Vector2 pos = new Microsoft.Xna.Framework.Vector2(transform.WorldPosition.X, transform.WorldPosition.Y);
				system.SetListener(pos.X, pos.Y, 1f, 0f);
				DebugLog.Info($"[音频试听] 3D 声源《{source.ClipName}》监听器已移到声源位置 ({pos.X:0.#},{pos.Y:0.#})");
			}
		}
		return true;
	}

	public void ApplyPropertySilent(Guid nodeGuid, string typeKey, string propName, object? value)
	{
		bool playing = IsPlaying;
		SceneComponentData comp = FindComponentData(nodeGuid, typeKey);
		Type type = ResolvePropertyHostType(nodeGuid, typeKey);
		ScenePropertyInfo info = ((type != null) ? ScenePropertyReflection.GetProperties(type).FirstOrDefault((ScenePropertyInfo p) => p.Name == propName) : null);
		// ★ P3：模板实例内的属性写入 → 同时落一条"实例覆盖"（持久真相在覆盖表，不在文档属性）。
		//   文档属性仍照写（检查器/渲染读的是内存文档，不写会显示旧值）；落盘时模板派生节点会被剥掉。
		if (!playing && info != null)
		{
			TryWriteTemplateOverride(nodeGuid, typeKey, propName, value, info, nodeHost: comp == null);
		}
		// ★ 运行期一律不写文档：文档是"设计底稿"，运行时调参只改 live 节点。
		//   旧实现无条件写 comp.Properties + MarkDirty ⇒ 停止运行后 ReloadScene 从文档重建，
		//   运行时改的缩放/位置就"复活"了（用户实测：视口里改缩放，取消运行后值被写回）。
		if (!playing && comp != null && info != null)
		{
			JsonElement? el = SceneAssetSerializer.ValueToJson(value, info.PropertyType);
			if (el.HasValue)
			{
				comp.Properties[propName] = el;
			}
			else
			{
				comp.Properties.Remove(propName);
			}
		}
		if (IsPlaying && info != null)
		{
			object liveTarget = FindLivePropertyHost(nodeGuid, typeKey);
			if (liveTarget != null)
			{
				ScenePropertyReflection.SetValue(liveTarget, info, value);
			}
		}
		if (!playing)
		{
			Workspace?.MarkDirty(ActiveSceneNode);
			// 属性级改动不经过文档快照：这里也要让引用克隆跟上（否则父场景改值、子场景还是旧值）
			RefreshReferenceClonesForScene(ActiveSceneNode, reload: true);
		}
		Node live = FindLiveNode(nodeGuid);
		if (live == null)
		{
			return;
		}
		object liveComp = FindLivePropertyHost(nodeGuid, typeKey);
		if (liveComp != null && info != null && !ScenePropertyReflection.SetValue(liveComp, info, value))
		{
			DebugLog.Warn($"[属性] 写入实况组件失败：{typeKey}.{propName}（值 {value}）—— 请检查 setter/自定义 SetterMethod");
		}
		if (!playing)
		{
			// 派生属性同步方向是 live → 文档：运行期必须跳过，
			// 否则会把"运行时调出来的值"当设计值写进底稿（同样是污染路径）。
			SyncDerivedProperties(comp, liveComp, type, info);
		}
		if (liveComp is Sprite sprite)
		{
			switch (propName)
			{
			case "TextureName":
				TrySetSpriteTexture(sprite, sprite.TextureName);
				break;
			case "MaterialMainTextureName":
				ApplyMaterialSlot(sprite, Sprite.MaterialTextureSlot.Main, sprite.MaterialMainTextureName);
				break;
			case "MaterialNormalMapName":
				ApplyMaterialSlot(sprite, Sprite.MaterialTextureSlot.Normal, sprite.MaterialNormalMapName);
				break;
			case "MaterialEmissiveMapName":
				ApplyMaterialSlot(sprite, Sprite.MaterialTextureSlot.Emissive, sprite.MaterialEmissiveMapName);
				break;
			case "MaterialShaderName":
			{
				Shader boundShader = null;
				string shaderName = sprite.MaterialShaderName ?? string.Empty;
				if (!string.IsNullOrEmpty(shaderName))
				{
					boundShader = ShaderLibrary.Get(GraphicsDevice, shaderName);
				}
				sprite.SetMaterialShader(boundShader);
				break;
			}
			}
		}
		if (live is TileMap liveTileMap && propName == "MapAssetName")
		{
			SceneTileMapBinder.BindOne(this, liveTileMap);
		}
		if (live is CanvasNode liveCanvasNode && propName == "ShapeAssetName")
		{
			// 改「矢量内容」→ 立刻按新资产重装（force：允许同名重读，便于保存后刷新）
			SceneCanvasBinder.BindOne(this, liveCanvasNode, null, force: true);
		}
		if (liveComp is Text liveText)
		{
			if (propName == "FontName" || propName == "FontSize")
			{
				SceneFontBinder.BindOne(this, liveText, null, force: true);
			}
			string text = propName;
			string text2 = text;
			if (!(text2 == "MaterialMainTextureName"))
			{
				if (text2 == "MaterialShaderName")
				{
					Shader textBoundShader = null;
					string textShaderName = liveText.MaterialShaderName ?? string.Empty;
					if (!string.IsNullOrEmpty(textShaderName))
					{
						textBoundShader = ShaderLibrary.Get(GraphicsDevice, textShaderName);
					}
					liveText.SetMaterialShader(textBoundShader);
				}
			}
			else
			{
				ApplyTextMaterialSlot(liveText, Text.MaterialTextureSlot.Main, liveText.MaterialMainTextureName);
			}
		}
		if (liveComp is Animator liveAnimator && propName == "ClipName")
		{
			string clipRef = liveAnimator.ClipName;
			if (string.IsNullOrEmpty(clipRef))
			{
				liveAnimator.ClearClip();
			}
			else
			{
				try
				{
					IResourceManager rm = GetService<IResourceManager>();
					byte[] bytes = rm?.Load<byte[]>(clipRef) ?? throw new InvalidOperationException("资源管理器未启用或剪辑未注册");
					AnimationClip clip = AnimatorClipAssets.LoadClipAsset(clipRef, bytes, rm, null);
					liveAnimator.LoadClip(clip, clipRef);
				}
				catch (Exception ex)
				{
					DebugLog.Warn("[Editor] 动画剪辑《" + clipRef + "》重载失败：" + ex.Message);
				}
			}
		}
		// 2D 骨骼动画：实况改 SkeletonAsset → 立即按名重绑（照上方 Animator.ClipName 与 TileMap.MapAssetName 先例；
		// 失败只告警不抛）。清空资产时解除当前绑定（P0 无独立 Unbind，BindData(null, null) 即清空 Data/Atlas）。
		// SkinName / InitialAnimation 的即时生效要等 P1 的换肤/播放 API（P0 无 SetSkin/Play，字符串字段已随 SetValue 写入）。
		if (liveComp is StoneEngine.Skeletal.SkeletonRenderer liveSkeleton && propName == "SkeletonAsset")
		{
			try
			{
				if (string.IsNullOrWhiteSpace(liveSkeleton.SkeletonAsset))
				{
					liveSkeleton.BindData(null, null);
				}
				else
				{
					var skeletonWarnings = new List<string>();
					bool bound = SceneSkeletonBinder.BindOne(GetService<IResourceManager>(), liveSkeleton, skeletonWarnings);
					foreach (string warning in skeletonWarnings) DebugLog.Warn(warning);
					if (!bound)
						DebugLog.Warn($"[Editor] 骨骼资产《{liveSkeleton.SkeletonAsset}》重载失败（资源管理器未启用/资产未注册或缺失；旧绑定保持）。");
				}
			}
			catch (Exception ex)
			{
				DebugLog.Warn("[Editor] 骨骼资产《" + liveSkeleton.SkeletonAsset + "》重载失败：" + ex.Message);
			}
		}
		if (liveComp is RigidBody2D liveBody2D)
		{
			switch (propName)
			{
			case "ColliderShape":
			case "BoxSize":
			case "BoxOffset":
			case "CircleRadius":
			case "CircleOffset":
			case "PolygonVertices":
			case "PolygonOffset":
			case "LoopVertices":
			case "LoopOffset":
				if (_colliderSyncBatchDepth > 0)
				{
					_colliderSyncPending = true;
				}
				else
				{
					SyncColliderLive(liveBody2D, propName);
				}
				break;
			}
		}
		if (!(liveComp is TileMapCollision2D liveTileCollider))
		{
			return;
		}
		switch (propName)
		{
		case "BodyMode":
		case "MergeCollinearPoints":
		case "CollisionCategories":
		case "CollidesWith":
		case "Friction":
		case "Restitution":
		case "FallbackToRenderLayers":
			if (_colliderSyncBatchDepth > 0)
			{
				_tileColliderRebuildPending = true;
			}
			else
			{
				RebuildTileColliderLive(liveTileCollider, propName);
			}
			break;
		}
	}

	private static void SyncColliderLive(RigidBody2D liveBody2D, string reason)
	{
		try
		{
			liveBody2D.SyncColliderFromMirror();
		}
		catch (Exception ex)
		{
			DebugLog.Warn($"[Editor] 碰撞体同步失败（{reason}）：{ex.GetType().Name}: {ex.Message}");
		}
	}

	private static void RebuildTileColliderLive(TileMapCollision2D liveTileCollider, string reason)
	{
		try
		{
			liveTileCollider.Rebuild();
		}
		catch (Exception ex)
		{
			DebugLog.Warn($"[Editor] 瓦片碰撞产物重建失败（{reason}）：{ex.GetType().Name}: {ex.Message}");
		}
	}

	private void ApplyTextMaterialSlot(Text text, Text.MaterialTextureSlot slot, string? assetName)
	{
		if (string.IsNullOrEmpty(assetName) && text.Material == null)
		{
			return;
		}
		try
		{
			text.SetMaterialTexture(slot, string.IsNullOrEmpty(assetName) ? null : GetService<IResourceManager>()?.Load<Texture2D>(assetName));
		}
		catch
		{
		}
	}

	private void TrySetSpriteTexture(Sprite sprite, string? assetName)
	{
		try
		{
			sprite.Texture = (string.IsNullOrEmpty(assetName) ? null : GetService<IResourceManager>()?.Load<Texture2D>(assetName));
		}
		catch
		{
		}
	}

	private void ApplyMaterialSlot(Sprite sprite, Sprite.MaterialTextureSlot slot, string? assetName)
	{
		if (string.IsNullOrEmpty(assetName) && sprite.Material == null)
		{
			return;
		}
		try
		{
			sprite.SetMaterialTexture(slot, string.IsNullOrEmpty(assetName) ? null : GetService<IResourceManager>()?.Load<Texture2D>(assetName));
		}
		catch
		{
		}
	}

	private void SyncDerivedProperties(SceneComponentData? comp, object? liveComp, Type? type, ScenePropertyInfo? info)
	{
		string[] names = info?.SyncProperties;
		if (comp == null || liveComp == null || type == null || names == null || names.Length == 0)
		{
			return;
		}
		string[] array = names;
		foreach (string name in array)
		{
			ScenePropertyInfo dep = ScenePropertyReflection.GetProperties(type).FirstOrDefault((ScenePropertyInfo p) => p.Name == name);
			if (!(dep == null) && dep.CanReadEffective)
			{
				object value;
				try
				{
					value = ScenePropertyReflection.GetValue(liveComp, dep);
				}
				catch
				{
					continue;
				}
				JsonElement? el = SceneAssetSerializer.ValueToJson(value, dep.PropertyType);
				if (el.HasValue)
				{
					comp.Properties[name] = el;
				}
				else
				{
					comp.Properties.Remove(name);
				}
			}
		}
	}

}
