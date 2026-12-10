using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.Scenes;
using System.Threading;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor;

/// <summary>
/// 关卡槽回归：<c>--selfcheck-levelslot</c>。
/// <para>验证：只挂预览关（其余不产生实例）、切预览隔离、运行期 SceneDirector 挂/切/卸、目录与场景持久化。</para>
/// </summary>
public sealed partial class EditorApp
{
    private bool _levelSlotSelfCheckRan;

    /// <summary>执行关卡槽回归。</summary>
    public void RunLevelSlotSelfCheck(bool keepStateForShot = false)
    {
        if (_levelSlotSelfCheckRan) return;
        _levelSlotSelfCheckRan = true;

        var failures = new List<string>();
        void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine($"[Level] {(ok ? "PASS" : "FAIL")}  {name}" + (detail.Length > 0 ? $"  （{detail}）" : ""));
            if (!ok) failures.Add(name + (detail.Length > 0 ? "：" + detail : ""));
        }

        string root = CreateSelfCheckRoot("selfcheck-level");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Data", "Scenes"));
            Directory.CreateDirectory(Path.Combine(root, "Data", "Content", "Levels"));
            Project = EditorProject.Create(root, "LevelCheck");
            string scenesDir = Project.ScenesDir;
            string contentDir = Project.ContentDir;

            Guid shellGuid = Guid.NewGuid(), dGuid = Guid.NewGuid(), eGuid = Guid.NewGuid();
            var shell = new SceneDocument { Name = "Shell" };
            shell.Root.Children.Add(new SceneNodeData { Name = "ShellThing", Guid = shellGuid });
            Guid hudAnchorGuid = Guid.NewGuid();
            shell.Root.Children.Add(new SceneNodeData { Name = "HudAnchor", Guid = hudAnchorGuid });
            string shellPath = Path.Combine(scenesDir, "Shell.scene.json");
            SceneAssetSerializer.SaveToFile(shell, shellPath);

            var d = new SceneDocument { Name = "D" };
            d.Root.Children.Add(new SceneNodeData { Name = "DNode", Guid = dGuid });
            // 关卡引用外壳节点（HUD 锚点）：编辑器预览必须按外壳文档展开
            d.Root.Children.Add(new SceneNodeData { Name = "HudRef", Guid = Guid.NewGuid(), ReferenceNodeGuid = hudAnchorGuid });
            string dPath = Path.Combine(scenesDir, "D.scene.json");
            SceneAssetSerializer.SaveToFile(d, dPath);

            var e = new SceneDocument { Name = "E" };
            e.Root.Children.Add(new SceneNodeData { Name = "ENode", Guid = eGuid });
            string ePath = Path.Combine(scenesDir, "E.scene.json");
            SceneAssetSerializer.SaveToFile(e, ePath);

            var u = new SceneDocument { Name = "U" };
            u.Root.Children.Add(new SceneNodeData { Name = "UNode", Guid = Guid.NewGuid() });
            string uPath = Path.Combine(scenesDir, "U.scene.json");
            SceneAssetSerializer.SaveToFile(u, uPath);

            var catalog = new LevelCatalogAsset { Name = "Set" };
            catalog.Levels.Add(new LevelDefinition { Id = "d", ScenePath = "../../Scenes/D.scene.json", DisplayName = "D", Default = true });
            catalog.Levels.Add(new LevelDefinition { Id = "e", ScenePath = "../../Scenes/E.scene.json", DisplayName = "E" });
            catalog.Levels.Add(new LevelDefinition { Id = "bad", ScenePath = "../../Scenes/Missing.scene.json", DisplayName = "B" });
            catalog.Levels.Add(new LevelDefinition
            {
                Id = "ui", ScenePath = "../../Scenes/U.scene.json", DisplayName = "U", Additive = true,
            });
            string catalogPath = Path.Combine(contentDir, "Levels", "Set.lvlset");
            catalog.SaveToFile(catalogPath);

            Project.Scenes.Add("Shell.scene.json");
            Project.Scenes.Add("D.scene.json");
            Project.Scenes.Add("E.scene.json");
            Project.Scenes.Add("U.scene.json");
            Project.EntryScene = "Shell.scene.json";
            Project.Save();
            EnsureProjectDefaultScene();
            RefreshCatalog();

            (string dialogDir, string dialogName) = LevelCatalogSaveDialogDefaults(Project);
            Check("0. 新建关卡目录对话框：文件名不含路径分隔符、初始目录存在",
                dialogName.EndsWith(".lvlset", StringComparison.OrdinalIgnoreCase)
                && !dialogName.Contains('/') && !dialogName.Contains('\\')
                && Directory.Exists(dialogDir)
                && string.Equals(dialogDir, Path.Combine(Project.ContentDir, "Levels"), StringComparison.OrdinalIgnoreCase),
                $"dir={dialogDir} name={dialogName}");

            bool set = SetLevelSlotCatalog("Levels/Set");
            Check("1. 外壳场景配置关卡槽（默认关=目录默认）",
                set && Workspace?.Root.Document.LevelSlotCatalog == "Levels/Set"
                && Workspace.Root.Document.LevelSlotDefault == "d",
                $"catalog={Workspace?.Root.Document.LevelSlotCatalog} default={Workspace?.Root.Document.LevelSlotDefault}");

            Scene? previewD = EditorPreviewLevelScene;
            Check("2. 只装配预览关（默认 d）：外壳只挂 1 个关卡子场景",
                previewD != null && previewD.Name == "D" && ReferenceEquals(previewD.ParentScene, EditScene)
                && EditScene.SubScenes.Count == 1,
                $"preview={previewD?.Name} shellSubs={EditScene.SubScenes.Count}");

            bool addPreview = MountAdditivePreview("ui");
            bool addPreviewMounted = EditScene.SubScenes.Count == 2 && EditorAdditivePreviewScenes.Count == 1;
            ClearAdditivePreviews();
            Check("2d. 编辑器叠加预览：叠加挂/清空（基础预览保留）",
                addPreview && addPreviewMounted && EditScene.SubScenes.Count == 1
                && EditorAdditivePreviewScenes.Count == 0 && previewD?.ParentScene == EditScene,
                $"add={addPreview} mounted={addPreviewMounted} subs={EditScene.SubScenes.Count}");

            SceneDocument? previewDoc = (previewD as EditorScene)?.Document;
            SceneNodeData? hudRef = previewDoc?.Root.Children
                .FirstOrDefault(c => c.ReferenceNodeGuid == hudAnchorGuid);
            Check("2b. 预览关卡里的引用按外壳文档展开（HudAnchor 已克隆）",
                hudRef != null && hudRef.Name == "HudAnchor",
                $"ref={(hudRef != null)} name={hudRef?.Name}");

            // 外壳改结构 ⇒ 预览关卡里的引用克隆要跟着刷新（下一帧消费标记）
            AddNode(hudAnchorGuid, null, "HudChild");
            FlushPendingPreviewLevelRefresh();
            SceneDocument? previewDocAfter = (EditorPreviewLevelScene as EditorScene)?.Document;
            SceneNodeData? hudRefAfter = previewDocAfter?.Root.Children
                .FirstOrDefault(c => c.ReferenceNodeGuid == hudAnchorGuid);
            Check("2c. 外壳改动后预览关卡的引用克隆同步（HudChild 出现）",
                hudRefAfter != null && hudRefAfter.Children.Any(c => c.Name == "HudChild"),
                $"children={hudRefAfter?.Children.Count}");

            if (keepStateForShot)
            {
                // 取证模式：落盘清脏，避免冒烟退出时弹"未保存"确认打断截图
                SaveAllScenes();
                Console.WriteLine("[Level] 取证模式：保留\"外壳 + 预览关\"现场 → " + root);
                return;
            }

            bool switched = SetPreviewLevel("e");
            Scene? previewE = EditorPreviewLevelScene;
            Check("3. 切预览（e）：旧关卸载、外壳仍只挂 1 个关卡",
                switched && previewE != null && previewE.Name == "E"
                && ReferenceEquals(previewE.ParentScene, EditScene) && EditScene.SubScenes.Count == 1
                && previewD?.ParentScene == null,
                $"preview={previewE?.Name} subs={EditScene.SubScenes.Count} oldDetached={previewD?.ParentScene == null}");

            // 运行期驱动器：同一外壳场景上再挂/切/卸
            if (!TryLoadActiveLevelCatalog(out LevelCatalogAsset? loaded, out string loadError) || loaded == null)
                throw new InvalidOperationException("关卡目录装载失败：" + loadError);
            string catalogDir = Path.GetDirectoryName(ActiveLevelCatalogPath!)!;
            var director = new SceneDirector(this, EditScene!, loaded, catalogDir, Registry);
            bool mountedD = director.RequestLevel("d");
            Scene? directorDScene = director.ActiveLevelScene;
            int afterDirectorD = EditScene.SubScenes.Count;
            bool mountedE = director.RequestLevel("e");
            Check("4. SceneDirector：挂 d → 切 e（旧关卸载、不叠加）",
                mountedD && mountedE && director.ActiveLevelId == "e"
                && directorDScene != null && directorDScene.ParentScene == null
                && director.ActiveLevelScene?.ParentScene == EditScene
                && afterDirectorD == 2 && EditScene.SubScenes.Count == 2,
                $"afterD={afterDirectorD} now={EditScene.SubScenes.Count} active={director.ActiveLevelId}");

            bool badFailed = !director.RequestLevel("bad");
            Check("4b. 切到坏关卡失败 ⇒ 保留当前关卡（e 仍在，不回到空槽）",
                badFailed && director.ActiveLevelId == "e" && director.ActiveLevelScene != null
                && director.ActiveLevelScene.ParentScene == EditScene
                && director.LastError.Contains("不存在", StringComparison.Ordinal),
                $"failed={badFailed} active={director.ActiveLevelId} err={director.LastError}");

            // 运行期 Additive：叠在基础关 e 上
            bool addUi = director.RequestLevel("ui");
            bool addUiState = addUi && director.MountedLevels.Count == 2
                && director.ActiveLevelId == "ui" && EditScene.SubScenes.Count == 3;
            bool addUiAgain = director.RequestLevel("ui");
            bool addUiIdempotent = addUiAgain && director.MountedLevels.Count == 2;
            bool unmountUi = director.UnmountLevel("ui");
            bool unmountUiState = unmountUi && director.MountedLevels.Count == 1
                && director.ActiveLevelId == "e" && EditScene.SubScenes.Count == 2;
            Check("4c. Additive：叠加关卡挂在基础关之上（不卸载 e）",
                addUiState && addUiIdempotent, $"state={addUiState} idem={addUiIdempotent}");
            Check("4d. Additive：单独卸载叠加层，基础关仍在",
                unmountUiState, $"unmount={unmountUi} active={director.ActiveLevelId} subs={EditScene.SubScenes.Count}");

            // Replace 会清掉叠加层
            bool addUiAgain2 = director.RequestLevel("ui");
            bool replaceD = director.RequestLevel("d");
            Check("4e. Replace：切基础关会清掉叠加层",
                addUiAgain2 && replaceD && director.MountedLevels.Count == 1
                && director.ActiveLevelId == "d" && !director.IsMounted("ui")
                && EditScene.SubScenes.Count == 2,
                $"replace={replaceD} mounted={director.MountedLevels.Count} ui={director.IsMounted("ui")}");

            bool unloaded = director.Unload();
            Check("5. 卸关：关卡场景移除，外壳与编辑器预览仍活",
                unloaded && EditScene.SubScenes.Count == 1 && previewE?.ParentScene == EditScene
                && director.State == LevelSlotState.Idle,
                $"subs={EditScene.SubScenes.Count} state={director.State}");

            // 异步切关：后台读盘 → 主线程装配 → 挂载，分帧推进
            var asyncHandle = director.RequestLevelAsync("d");
            int spin = 0;
            while (asyncHandle.State is LevelTransitionState.Queued or LevelTransitionState.Loading
                   or LevelTransitionState.Mounting && spin++ < 400)
            {
                director.Pump();
                Thread.Sleep(5);
            }
            Check("7. 异步切关：分帧完成并挂载 d",
                asyncHandle.Succeeded && asyncHandle.Progress >= 1f
                && director.ActiveLevelId == "d" && director.ActiveLevelScene?.ParentScene == EditScene
                && EditScene.SubScenes.Count == 2,   // 编辑器预览 e + 异步挂载 d
                $"state={asyncHandle.State} progress={asyncHandle.Progress} active={director.ActiveLevelId}");

            var cancelHandle = director.RequestLevelAsync("e");
            Thread.Sleep(20);
            director.Pump();
            director.CancelPending();
            Check("8. 取消异步切关：保留 d，不切到 e",
                cancelHandle.State == LevelTransitionState.Cancelled
                && director.ActiveLevelId == "d" && director.ActiveLevelScene?.ParentScene == EditScene,
                $"state={cancelHandle.State} active={director.ActiveLevelId}");

            // 持久化：把默认关设为 e，保存后重新装载，槽字段仍在
            SetLevelSlotDefault("e");
            SaveAllScenes();
            SceneWorkspace reloaded = SceneWorkspace.Load(shellPath);
            Check("6. 关卡槽字段随场景持久化",
                reloaded.Root.Document.LevelSlotCatalog == "Levels/Set"
                && reloaded.Root.Document.LevelSlotDefault == "e",
                $"catalog={reloaded.Root.Document.LevelSlotCatalog} default={reloaded.Root.Document.LevelSlotDefault}");
        }
        catch (Exception ex)
        {
            failures.Add("异常：" + ex.GetType().Name + " " + ex.Message);
            Console.WriteLine("[Level] FAIL  自检异常：" + ex);
        }
        finally
        {
            if (!keepStateForShot)
            {
                try { Project = null; } catch { }
                _tabs.Clear();
                ActiveTab = null;
                try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            }
        }

        if (failures.Count > 0)
            throw new InvalidOperationException("[SelfCheck] 关卡槽回归失败（" + failures.Count + " 项）：\n  - "
                + string.Join("\n  - ", failures));
        Console.WriteLine("[SelfCheck] LEVELSLOT_ALL_PASS");
    }
}
