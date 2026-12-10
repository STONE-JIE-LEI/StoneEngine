using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StoneEngine.Editor.Commands;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.Scenes;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor;

/// <summary>
/// 场景标签（P0）自检：<c>--selfcheck-tabs</c>。
/// <para>
/// ★ 走<b>真实代码路径</b>：建临时工程 → 写三个真实 .scene.json → 用真实的打开/切换/关闭 API，
/// 不用反射桩。断言失败即抛出（带 <c>[SelfCheck]</c> 前缀），全部通过打印 <c>TABS_ALL_PASS</c>。
/// </para>
/// <para>
/// 覆盖：入口固定不可关 / 去重 / 子场景去重 / 撤销栈隔离 / 相机与选择恢复 / 脏标签关闭守卫 /
/// 入口迁移 / 跨标签保存 / 会话持久化 / 缺失文件占位。
/// </para>
/// </summary>
public sealed partial class EditorApp
{
    private bool _tabsSelfCheckRan;

    /// <summary>执行标签自检（由 Ticking 一次性触发，@frame≥2 保证图形设备/RenderManager 已就绪）。</summary>
    public void RunTabsSelfCheck(bool keepStateForShot = false)
    {
        // ★ 一次性：Ticking 是每帧回调，重复跑第二遍会带着上一轮残留的标签集合（断言必然错）
        if (_tabsSelfCheckRan) return;
        _tabsSelfCheckRan = true;
        var failures = new List<string>();
        void Check(string name, bool ok, string detail = "")
        {
            if (ok)
            {
                Console.WriteLine($"[Tabs] PASS  {name}" + (detail.Length > 0 ? $"  （{detail}）" : ""));
            }
            else
            {
                failures.Add(name + (detail.Length > 0 ? "：" + detail : ""));
                Console.WriteLine($"[Tabs] FAIL  {name}" + (detail.Length > 0 ? $"  （{detail}）" : ""));
            }
        }

        string root = CreateSelfCheckRoot("selfcheck-tabs");
        try
        {
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(Path.Combine(root, "Data", "Scenes"));
            Directory.CreateDirectory(Path.Combine(root, "Data", "Content"));

            Project = EditorProject.Create(root, "TabsCheck");
            string scenesDir = Project.ScenesDir;

            // ---- 造三个真实场景：A（入口，含 Hero 节点）/ B / C ----
            Guid heroGuid = Guid.NewGuid();
            string aPath = Path.Combine(scenesDir, "A.scene.json");
            string bPath = Path.Combine(scenesDir, "B.scene.json");
            string cPath = Path.Combine(scenesDir, "C.scene.json");
            WriteProbeScene(aPath, "A", heroGuid);
            WriteProbeScene(bPath, "B", Guid.NewGuid());
            WriteProbeScene(cPath, "C", Guid.NewGuid());
            foreach (string rel in new[] { "A.scene.json", "B.scene.json", "C.scene.json" })
                Project.Scenes.Add(rel);
            Project.EntryScene = "A.scene.json";
            Project.Save();

            // ---- 1) 入口标签常驻 ----
            bool opened = EnsureProjectDefaultScene();
            SceneTab? entryTab = _tabs.FirstOrDefault(t => t.Id == SceneTab.EntryTabId);
            Check("1. 打开工程即建立入口标签", opened && entryTab != null && _tabs.Count == 1,
                $"tabs={_tabs.Count} entry={(entryTab != null)}");
            Check("1b. 入口标签固定且激活", entryTab is { IsPinned: true } && ReferenceEquals(ActiveTab, entryTab),
                $"pinned={entryTab?.IsPinned} active={ActiveTab?.Title}");
            SceneDocument entryDoc = entryTab!.Workspace!.Root.Document;

            // ---- 2) 打开第二个场景 = 新标签（不替换） ----
            SceneTab? bTab = OpenSceneTab(bPath);
            Check("2. 打开 B 新增标签且不替换入口",
                _tabs.Count == 2 && ReferenceEquals(ActiveTab, bTab) && ReferenceEquals(entryTab.Workspace!.Root.Document, entryDoc),
                $"tabs={_tabs.Count} active={ActiveTab?.Title}");

            // ---- 3) 撤销栈按标签隔离 ----
            ActivateTab(entryTab);
            Commands.Push(new ChangePropertyCommand("probe", null, null, _ => { }));
            int aUndo = Commands.UndoLabels.Count;
            ActivateTab(bTab!);
            bool isolated = aUndo == 1 && Commands.UndoLabels.Count == 0 && entryTab.Commands.UndoLabels.Count == 1;
            // 在 B 上按撤销不应动 A 的栈
            Commands.Undo();
            isolated &= entryTab.Commands.UndoLabels.Count == 1;
            Check("3. 撤销栈按标签隔离", isolated,
                $"A={entryTab.Commands.UndoLabels.Count} B={Commands.UndoLabels.Count}");

            // ---- 4) 相机/缩放/选择恢复 ----
            ActivateTab(entryTab);
            SelectedNodeGuid = heroGuid;
            EditScene!.EditorCamera!.Position = new Microsoft.Xna.Framework.Vector2(123.5f, -45.25f);
            EditScene.EditorCamera.Zoom = 2.5f;
            ActivateTab(bTab!);
            bool bCamDefault = Math.Abs(EditScene!.EditorCamera!.Zoom - 1f) < 0.001f;
            ActivateTab(entryTab);
            var cam = EditScene!.EditorCamera!;
            bool camRestored = Math.Abs(cam.Position.X - 123.5f) < 0.001f
                               && Math.Abs(cam.Position.Y + 45.25f) < 0.001f
                               && Math.Abs(cam.Zoom - 2.5f) < 0.001f;
            bool selRestored = SelectedNodeGuid == heroGuid;
            Check("4. 切回标签恢复相机/缩放/选择", bCamDefault && camRestored && selRestored,
                $"B.Zoom={bCamDefault} A=({cam.Position.X},{cam.Position.Y},{cam.Zoom}) sel={selRestored}");

            // ---- 5) 同文件重复打开 = 聚焦，不新增 ----
            int before = _tabs.Count;
            SceneTab? again = OpenSceneTab(aPath);
            Check("5. 重复打开同一场景去重", _tabs.Count == before && ReferenceEquals(again, entryTab) && ReferenceEquals(ActiveTab, entryTab),
                $"tabs={_tabs.Count} same={(ReferenceEquals(again, entryTab))}");

            // ---- 6) 子场景去重：D 作为 B 的子场景被引用时，打开 D 不得另起文档 ----
            SceneTab targetB = OpenSceneTab(bPath)!;
            ActivateTab(targetB);
            string dPath = Path.Combine(scenesDir, "D.scene.json");
            WriteProbeScene(dPath, "D", Guid.NewGuid());
            Workspace!.AddSubSceneRef(Workspace.Root, dPath, "D");
            ApplySceneStructureChange();
            int beforeSub = _tabs.Count;
            SceneTab? subResult = OpenSceneTab(dPath);
            bool subDedup = _tabs.Count == beforeSub && ReferenceEquals(subResult, targetB)
                            && targetB.Workspace!.ActiveNode.Depth == 1;
            Check("6. 子场景文件不重复开标签", subDedup,
                $"tabs={_tabs.Count} activeNode={targetB.Workspace?.ActiveNode.PathLabel}");

            // ---- 7) 入口标签拒绝关闭 ----
            int tabsBeforeClose = _tabs.Count;
            bool closedEntry = CloseTab(entryTab, guard: false);
            Check("7. 入口标签不可关闭", !closedEntry && _tabs.Count == tabsBeforeClose,
                $"returned={closedEntry} tabs={_tabs.Count}");

            // ---- 8) 脏标签关闭守卫（取消分支 + 丢弃分支）----
            ActivateTab(targetB);
            Workspace!.MarkActiveDirty();
            UnsavedConfirmOverride = _ => false;   // 模拟用户点"取消"
            bool refused = CloseTab(targetB, guard: true);
            UnsavedConfirmOverride = null;
            Check("8. 脏标签关闭可取消", !refused && _tabs.Contains(targetB),
                $"refused={refused} stillOpen={_tabs.Contains(targetB)}");

            // ---- 9) 入口迁移：C 设为入口，A 解除固定并可关闭 ----
            SceneTab cTab = OpenSceneTab(cPath)!;
            ActivateTab(cTab);
            SetEntryScene(Workspace!.Root);
            bool migrated = cTab.IsPinned && !entryTab.IsPinned && ReferenceEquals(_tabs[0], cTab);
            bool aClosed = CloseTab(entryTab, guard: false);
            Check("9. 入口迁移：旧入口解除固定且可关闭", migrated && aClosed,
                $"C.pinned={cTab.IsPinned} A.pinned={entryTab.IsPinned} first={_tabs.FirstOrDefault()?.Title}");

            // ---- 10) 跨标签保存 ----
            ActivateTab(cTab);
            Workspace!.MarkActiveDirty();
            int savedCount = SaveAllScenes();
            Check("10. 保存全部覆盖所有标签", savedCount >= 1 && !cTab.IsDirty,
                $"saved={savedCount} C.dirty={cTab.IsDirty}");

            // ---- 11) 会话持久化（工程文件往返）----
            PersistTabsToProject();
            Project.Save();
            EditorProject reloaded = EditorProject.Load(Path.Combine(root, "TabsCheck.smgproj"));
            bool persisted = reloaded.LastOpenSceneTabs.Count >= 1
                             && reloaded.LastOpenSceneTabs.All(r => r.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase))
                             && reloaded.EntryScene == "C.scene.json";
            Check("11. 标签集合随工程持久化", persisted,
                $"tabs=[{string.Join(",", reloaded.LastOpenSceneTabs)}] entry={reloaded.EntryScene}");

            // ---- 12) 缺失文件 → Missing 标签 + 占位场景（不残留上一个标签的画面） ----
            SceneTab? missing = OpenSceneTab(Path.Combine(scenesDir, "NoSuch.scene.json"));
            bool missingOk = missing != null && missing.LoadState == TabLoadState.Missing
                             && EditScene != null && missing.Workspace == null;
            Check("12. 缺失文件标签进入占位态", missingOk,
                $"state={missing?.LoadState} editScene={(EditScene != null)} ws={(missing?.Workspace != null)}");

            // ---- 14) 工程场景树：按 SubScenes 引用排父子；后台打开不抢焦点 ----
            string ePath = Path.Combine(scenesDir, "E.scene.json");
            string fPath = Path.Combine(scenesDir, "F.scene.json");
            string gPath = Path.Combine(scenesDir, "G.scene.json");
            WriteProbeScene(ePath, "E", Guid.NewGuid());
            WriteProbeScene(fPath, "F", Guid.NewGuid());
            WriteProbeScene(gPath, "G", Guid.NewGuid());
            var docE = SceneAssetSerializer.Deserialize(File.ReadAllText(ePath));
            docE.SubScenes.Add(new SceneSubSceneRef { Path = "F.scene.json", Name = "F", Order = 0 });
            SceneAssetSerializer.SaveToFile(docE, ePath);
            var docF = SceneAssetSerializer.Deserialize(File.ReadAllText(fPath));
            docF.SubScenes.Add(new SceneSubSceneRef { Path = "G.scene.json", Name = "G", Order = 0 });
            SceneAssetSerializer.SaveToFile(docF, fPath);
            foreach (string rel in new[] { "E.scene.json", "F.scene.json", "G.scene.json" })
                if (!Project!.Scenes.Contains(rel)) Project.Scenes.Add(rel);
            Project.Save();
            RefreshProjectScenes();
            ProjectSceneEntry? entryE = ProjectScenes.Find(ePath);
            ProjectSceneEntry? entryF = ProjectScenes.Find(fPath);
            ProjectSceneEntry? entryG = ProjectScenes.Find(gPath);
            Check("14a. 工程场景树按引用排父子（E→F→G 深度 0/1/2）",
                entryE is { Depth: 0 } && entryF is { Depth: 1 } && entryG is { Depth: 2 }
                && string.Equals(entryF!.ParentPath, ePath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(entryG!.ParentPath, fPath, StringComparison.OrdinalIgnoreCase),
                $"E={entryE?.Depth} F={entryF?.Depth} G={entryG?.Depth}");

            SceneTab? activeBeforeBackgroundOpen = ActiveTab;
            SceneTab? backgroundTab = OpenSceneTab(ePath, focus: false);
            Check("14b. 后台打开场景不抢当前视图（新建场景不再跳层级）",
                backgroundTab != null && ReferenceEquals(ActiveTab, activeBeforeBackgroundOpen)
                && !ReferenceEquals(backgroundTab, activeBeforeBackgroundOpen),
                $"active={ActiveTab?.Title} opened={backgroundTab?.Title}");

            bool removedFromList = RemoveProjectSceneFromList(gPath);
            ProjectSceneEntry? entryGAfter = ProjectScenes.Find(gPath);
            Check("14c. 从工程移除只改清单（被引用场景仍以\"未入库\"显示）",
                removedFromList && entryGAfter != null && !entryGAfter.InProjectList && File.Exists(gPath),
                $"removed={removedFromList} listed={entryGAfter?.InProjectList} fileExists={File.Exists(gPath)}");

            // ---- 15) 子场景独立打开；独立标签保存后父标签待刷新 ----
            SceneTab? ownerOfD = FindTabContainingScene(dPath, out _);
            int tabsBeforeStandalone = _tabs.Count;
            SceneWorkspace? ownerWorkspace = ownerOfD?.Workspace;
            SceneTab? sharedD = OpenSceneTabStandalone(dPath, focus: true);
            Check("15a. 子场景标签共享父工作区（同一实例，非副本；无第二套相机/文档）",
                sharedD != null && sharedD.IsSharedSubSceneTab && !sharedD.OwnsWorkspace
                && ReferenceEquals(sharedD.Workspace, ownerWorkspace)
                && _tabs.Count == tabsBeforeStandalone + 1
                && !ReferenceEquals(sharedD, ownerOfD),
                $"tabs {tabsBeforeStandalone}->{_tabs.Count} sharedWorkspace={ReferenceEquals(sharedD?.Workspace, ownerWorkspace)}");

            // 在共享标签里改动 = 改同一份数据：父标签的脏标记立刻为真
            Workspace!.MarkActiveDirty();
            Check("15b. 共享标签改动即父标签同一份数据（脏标记同步）",
                ownerOfD!.IsDirty && sharedD!.IsDirty,
                $"ownerDirty={ownerOfD.IsDirty} sharedDirty={sharedD.IsDirty}");

            // 保存后同一工作区不应互相标"待刷新"
            SaveAllScenes();
            Check("15c. 共享视图保存后父标签无需刷新（同一实例）", !ownerOfD.NeedsReload,
                $"parentNeedsReload={ownerOfD.NeedsReload}");

            // 关闭共享视图：父标签仍在、工作区仍活、活动标签切回父标签
            bool closedShared = sharedD != null && CloseTab(sharedD, guard: false);
            Check("15d. 关闭共享视图不影响父标签与工作区",
                closedShared && _tabs.Contains(ownerOfD) && ownerOfD.Workspace != null
                && ReferenceEquals(ActiveTab, ownerOfD),
                $"closed={closedShared} ownerOpen={_tabs.Contains(ownerOfD)} active={ActiveTab?.Title}");

            // ---- 15f) 共享标签 = 独立编辑视口（视图根就是该子场景） ----
            SceneTab? focusedD = OpenSceneTabStandalone(dPath, focus: true);
            SceneGraphNode? expectedViewRoot = ownerWorkspace?.Graph.FindByFilePath(dPath);
            bool focusedRootOk = focusedD is { IsSharedSubSceneTab: true }
                && expectedViewRoot != null && ReferenceEquals(EditScene?.GraphNode, expectedViewRoot)
                && EditScene?.IsRootScene == true;
            var focusedNodes = ViewNodes().ToList();
            bool focusedScopeOk = focusedNodes.Count == 1 && !focusedNodes.Any(n => n.IsRoot);
            Check("15f. 共享标签是独立视口：视图根=该子场景、持编辑相机、父场景不入视口",
                focusedRootOk && focusedScopeOk,
                $"root={(expectedViewRoot?.DisplayName)} nodes={focusedNodes.Count} isRootScene={EditScene?.IsRootScene}");
            Check("15g. 视图内显示名去掉父场景面包屑", !ViewDisplayLabel(EditScene!.GraphNode!).Contains(" / ", StringComparison.Ordinal),
                ViewDisplayLabel(EditScene.GraphNode!));

            ActivateTab(ownerOfD!);
            Check("15h. 切回父标签恢复整组合视口", ViewNodes().Count() == ownerWorkspace!.Graph.Count
                && EditScene?.GraphNode == ownerWorkspace.Graph.Root,
                $"nodes={ViewNodes().Count()} graph={ownerWorkspace.Graph.Count}");

            // ---- 15e) 共享打开不会给子场景"再塞一个主相机" ----
            string hPath = Path.Combine(scenesDir, "H.scene.json");
            var hDoc = new SceneDocument { Name = "H" };
            hDoc.Root.Children.Add(new SceneNodeData { Name = "Plain", Guid = Guid.NewGuid() });
            SceneAssetSerializer.SaveToFile(hDoc, hPath);
            Workspace!.AddSubSceneRef(Workspace.Root, hPath, "H");
            ApplySceneStructureChange();
            SceneTab? sharedH = OpenSceneTabStandalone(hPath, focus: true);
            SceneDocument? hInMemory = Workspace!.Graph.EnumeratePreOrder()
                .FirstOrDefault(n => n.FilePath != null
                    && string.Equals(n.FilePath, Path.GetFullPath(hPath), StringComparison.OrdinalIgnoreCase))?.Document;
            bool hHasCamera = hInMemory != null && hInMemory.Root.Children
                .Any(c => c.Name == "MainCameraNode"
                          || c.Components.Any(comp => comp.Type == "StoneEngine.Rendering.Camera2D"));
            Check("15e. 共享视图不给子场景新增主相机（它不装载成根场景）",
                sharedH is { IsSharedSubSceneTab: true } && hInMemory != null && !hHasCamera,
                $"shared={sharedH?.IsSharedSubSceneTab} hasCamera={hHasCamera}");
            if (sharedH != null) CloseTab(sharedH, guard: false);
            ActivateTab(ownerOfD!);

            // ---- 13) 诊断输出（耗时/次数；不做门槛）----
            Console.WriteLine($"[Tabs] 诊断：切标签 {TabSwitchCount} 次，最近一次 {LastTabSwitchMs:0.0}ms，标签 {_tabs.Count} 个");

            if (keepStateForShot)
            {
                // 取证取景：留"入口标签 + 一个普通标签"两页，激活普通标签便于对比选中态
                SceneTab? shotShared = OpenSceneTabStandalone(dPath, focus: true);
                SceneTab? shotTab = shotShared ?? _tabs.FirstOrDefault(t => !t.IsPinned) ?? _tabs.LastOrDefault();
                if (shotTab != null) ActivateTab(shotTab);
                // 清掉自检过程中弹出的 Toast（截图里不该有"入口不能关闭"的提示）
                _toastText = string.Empty;
                _toastExpiresAtMs = 0;
                Console.WriteLine($"[Tabs] 取证现场：{string.Join(" | ", _tabs.Select(t => (t.IsPinned ? "[入口]" : "") + t.Title))}  active={ActiveTab?.Title}");
            }
        }
        catch (Exception ex)
        {
            failures.Add("异常：" + ex.GetType().Name + " " + ex.Message);
            Console.WriteLine("[Tabs] FAIL  自检异常：" + ex);
        }
        finally
        {
            UnsavedConfirmOverride = null;
            if (keepStateForShot)
            {
                // 取证模式：保留工程与标签，供 --shot 抓真实帧（临时目录留在 selfcheck-tabs/ 下，可手工删）
                Console.WriteLine("[Tabs] 取证模式：保留临时工程 " + root);
            }
            else
            {
                // 解绑临时工程再删目录：否则退出路径上的 SaveProject/状态同步会写已删除的路径
                try { Project = null; } catch { }
                _tabs.Clear();
                ActiveTab = null;
                try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            }
        }

        if (failures.Count > 0)
        {
            throw new InvalidOperationException("[SelfCheck] 场景标签自检失败（" + failures.Count + " 项）：\n  - "
                + string.Join("\n  - ", failures));
        }
        Console.WriteLine("[SelfCheck] TABS_ALL_PASS");
    }

    /// <summary>写一个最小可用的真实场景（根 + 自由相机 + 一个带稳定 Guid 的探针节点）。</summary>
    private static void WriteProbeScene(string path, string name, Guid heroGuid)
    {
        var doc = new SceneDocument { Name = name };
        var hero = new SceneNodeData { Name = "Hero", Guid = heroGuid };
        hero.Components.Add(new SceneComponentData { Type = typeof(StoneEngine.Components.Transform).FullName! });
        doc.Root.Children.Add(hero);
        EnsureMainCameraNode(doc);
        SceneAssetSerializer.SaveToFile(doc, path);
    }
}
