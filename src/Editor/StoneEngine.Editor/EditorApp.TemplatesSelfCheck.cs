using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.Scenes;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor;

/// <summary>
/// 节点模板 P2（创作/实例化/同步）自检：<c>--selfcheck-tpl</c>。
/// <para>
/// 走<b>真实编辑器路径</b>：建临时工程 → 保存节点为模板（含原地替换）→ 拖拽等价 API 实例化 →
/// 模板标签编辑保存 → 实例同步 → 拆离 → 模板删除降级。断言失败抛异常，全通过打印 <c>TPL_ALL_PASS</c>。
/// </para>
/// </summary>
public sealed partial class EditorApp
{
    private bool _tplSelfCheckRan;

    /// <summary>执行模板 P2 自检（Ticking 一次性触发）。</summary>
    public void RunTemplateSelfCheck(bool keepStateForShot = false)
    {
        if (_tplSelfCheckRan) return;
        _tplSelfCheckRan = true;

        var failures = new List<string>();
        void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine($"{(ok ? "[Tpl] PASS" : "[Tpl] FAIL")}  {name}" + (detail.Length > 0 ? $"  （{detail}）" : ""));
            if (!ok) failures.Add(name + (detail.Length > 0 ? "：" + detail : ""));
        }

        string root = CreateSelfCheckRoot("selfcheck-tpl");
        SceneTab? sceneTab = null;
        // 取证段（finally）也要用，故提到 try 外
        string transformKey = SceneComponentRegistry.DefaultKey(typeof(Transform));
        Guid? plainGuid = null;
        Guid gunTemplateId = Guid.Empty;
        try
        {
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(Path.Combine(root, "Data", "Scenes"));
            Directory.CreateDirectory(Path.Combine(root, "Data", "Content"));
            Project = EditorProject.Create(root, "TplCheck");
            string scenesDir = Project.ScenesDir;

            // ---- 造场景：Hero（含子节点 Gun），Transform 有位置 ----
            Guid heroGuid = Guid.NewGuid();
            var doc = new SceneDocument { Name = "Main" };
            var hero = new SceneNodeData { Name = "Hero", Guid = heroGuid };
            var heroTransform = new SceneComponentData { Type = transformKey };
            heroTransform.Properties["Position"] = SceneAssetSerializer.ValueToJson(new Vector3(10f, 20f, 0f), typeof(Vector3));
            hero.Components.Add(heroTransform);
            var gun = new SceneNodeData { Name = "Gun", Guid = Guid.NewGuid() };
            var gunTransform = new SceneComponentData { Type = transformKey };
            gunTransform.Properties["Position"] = SceneAssetSerializer.ValueToJson(new Vector3(1f, 0f, 0f), typeof(Vector3));
            gun.Components.Add(gunTransform);
            hero.Children.Add(gun);
            doc.Root.Children.Add(hero);
            EnsureMainCameraNode(doc);
            string scenePath = Path.Combine(scenesDir, "Main.scene.json");
            SceneAssetSerializer.SaveToFile(doc, scenePath);
            Project.Scenes.Add("Main.scene.json");
            Project.EntryScene = "Main.scene.json";
            Project.Save();

            EnsureProjectDefaultScene();
            sceneTab = ActiveTab;
            Check("1. 工程/场景就绪", sceneTab != null && Document != null, $"tabs={_tabs.Count}");

            // ---- 2) 另存为模板 + 原地替换 ----
            if (!RequestSaveNodeAsTemplate(heroGuid)) throw new InvalidOperationException("无法打开模板对话框");
            Check("2a. 模板对话框默认资产名带 Templates/ 前缀",
                TemplateDialogAssetName.StartsWith("Templates/", StringComparison.Ordinal), TemplateDialogAssetName);
            ShowSaveTemplateDialog = false;
            string? assetName = SaveNodeAsTemplate(heroGuid, "Templates/Hero", "自检探针", replaceOriginal: true);
            string? templatePath = assetName == null ? null : ResolveTemplatePath(assetName);
            Check("2b. 模板写盘成功", assetName == "Templates/Hero" && templatePath != null && File.Exists(templatePath),
                $"asset={assetName} path={templatePath}");
            var savedTemplate = templatePath == null ? null : NodeTemplateAsset.LoadFromFile(templatePath);
            Check("2c. .sntpl 内容正确（名字/版本/子树/无嵌套）",
                savedTemplate is { Revision: 1 } && savedTemplate.Root.Name == "Hero"
                && savedTemplate.Root.Children.Count == 1 && !savedTemplate.ContainsInstances(),
                $"rev={savedTemplate?.Revision} children={savedTemplate?.Root.Children.Count}");

            SceneNodeData? instRoot = _tabs[0].Workspace?.Root.Document.Root.Children.FirstOrDefault(n => n.IsTemplateRoot);
            Check("2d. 原节点已替换为实例（子树展开）",
                instRoot != null && instRoot.TemplateAsset == "Templates/Hero" && instRoot.Children.Count >= 1,
                $"asset={instRoot?.TemplateAsset} children={instRoot?.Children.Count}");
            float instX = instRoot == null ? float.NaN : ReadTransformX(instRoot, transformKey);
            Check("2e. 替换保留位置（写成覆盖，视觉不跳）",
                instRoot != null && Math.Abs(instX - 10f) < 0.001f
                && (instRoot.TemplateOverrides?.Count ?? 0) >= 1,
                $"x={instX} overrides={instRoot?.TemplateOverrides?.Count}");

            // ---- 3) 实例化两次（一次跟随模板位置，一次带落点覆盖）----
            plainGuid = InstantiateTemplate("Templates/Hero", null, null);
            Guid? placedGuid = InstantiateTemplate("Templates/Hero", null, new Vector3(200f, 0f, 0f));
            List<SceneNodeData> instances = NodeTemplateCodec.EnumerateInstances(Document!.Root).ToList();
            Check("3a. 两次实例化 → 三个实例根",
                instances.Count == 3 && plainGuid is Guid && placedGuid is Guid, $"count={instances.Count}");
            SceneNodeData? plain = instances.FirstOrDefault(i => i.Guid == plainGuid);
            SceneNodeData? placed = instances.FirstOrDefault(i => i.Guid == placedGuid);
            float plainX = plain == null ? float.NaN : ReadTransformX(plain, transformKey);
            float placedX = placed == null ? float.NaN : ReadTransformX(placed, transformKey);
            Check("3b. 落点覆盖只作用于该实例",
                plain != null && placed != null
                && Math.Abs(plainX - 10f) < 0.001f && Math.Abs(placedX - 200f) < 0.001f,
                $"plain={plainX} placed={placedX}");
            bool childIdsDiffer = plain is { Children.Count: > 0 } && placed is { Children.Count: > 0 }
                && plain.Children[0].Guid != placed.Children[0].Guid
                && plain.Children[0].TemplateNodeId == placed.Children[0].TemplateNodeId;
            Check("3c. 同模板不同实例的子节点 Id 不同", childIdsDiffer,
                $"sameTemplateNode={plain?.Children.Count > 0 && placed?.Children.Count > 0}");

            // ---- 4) 模板标签：打开 / 编辑 / 保存 → 实例同步 ----
            SceneTab? tplTab = OpenTemplateTab(templatePath!, focus: true);
            Check("4a. 模板标签打开", tplTab is { Kind: TabKind.Template } && tplTab.Title.Contains("模板", StringComparison.Ordinal),
                $"title={tplTab?.Title}");
            if (tplTab?.Workspace == null) throw new InvalidOperationException("模板标签工作区为空");
            SceneNodeData tplRoot = tplTab.Workspace.Root.Document.Root.Children[0];
            SceneComponentData? tplTransform = tplRoot.Components.FirstOrDefault(c => c.Type == transformKey);
            if (tplTransform != null)
                tplTransform.Properties["Position"] = SceneAssetSerializer.ValueToJson(new Vector3(999f, 0f, 0f), typeof(Vector3));
            tplTab.Workspace.MarkActiveDirty();
            int syncedTabs = HasInstanceOf(_tabs[0].Workspace!, "Templates/Hero") ? 1 : 0;
            Check("4b. 场景标签确实持有实例（同步前置）", syncedTabs == 1, $"tabs={_tabs.Count}");
            bool savedTpl = SaveTemplateTab(tplTab);
            var savedAgain = NodeTemplateAsset.LoadFromFile(templatePath!);
            Check("4c. 模板保存 revision+1", savedTpl && savedAgain.Revision == 2, $"rev={savedAgain.Revision}");

            // 场景标签此刻有未保存改动 ⇒ 被标记待刷新；保存后再激活才真正刷新
            SaveAllScenes();
            ActivateTab(sceneTab!);
            SceneNodeData? plainAfter = NodeTemplateCodec.EnumerateInstances(Workspace!.Root.Document.Root)
                .FirstOrDefault(i => i.Guid == plainGuid);
            SceneNodeData? placedAfter = NodeTemplateCodec.EnumerateInstances(Workspace.Root.Document.Root)
                .FirstOrDefault(i => i.Guid == placedGuid);
            float plainAfterX = plainAfter == null ? float.NaN : ReadTransformX(plainAfter, transformKey);
            float placedAfterX = placedAfter == null ? float.NaN : ReadTransformX(placedAfter, transformKey);
            Check("4d. 模板更新同步：未覆盖项取新值、覆盖项保持",
                plainAfter != null && placedAfter != null
                && Math.Abs(plainAfterX - 999f) < 0.001f && Math.Abs(placedAfterX - 200f) < 0.001f,
                $"plain={plainAfterX} placed={placedAfterX}");

            // ---- P3-1) 实例属性编辑 → 落覆盖（可持久、可在检查器识别） ----
            gunTemplateId = savedTemplate!.Root.Children[0].Guid;
            SceneNodeData? plainRoot = NodeTemplateCodec.EnumerateInstances(Document!.Root).FirstOrDefault(i => i.Guid == plainGuid);
            SceneNodeData? instanceGun = NodeTemplateCodec.FindByTemplateId(plainRoot, gunTemplateId);
            if (instanceGun == null) throw new InvalidOperationException("实例内找不到 Gun 节点");
            Guid gunGuid = instanceGun.Guid;
            SetProperty(gunGuid, transformKey, "Position", new Vector3(7f, 0f, 0f));
            SceneNodeData? gunAfterSet = FindDocNode(Document, gunGuid);
            bool overrideFlag = gunAfterSet != null && IsTemplateOverride(gunAfterSet, transformKey, "Position");
            SceneNodeData? rootAfterSet = gunAfterSet == null ? null : InstanceRootOf(gunAfterSet);
            Check("P3-1 实例子节点改属性 → 写入覆盖表（检查器可识别）",
                overrideFlag && (rootAfterSet?.TemplateOverrides?.Count ?? 0) == 1
                && Math.Abs(ReadTransformX(gunAfterSet!, transformKey) - 7f) < 0.001f,
                $"flag={overrideFlag} overrides={rootAfterSet?.TemplateOverrides?.Count} x={ReadTransformX(gunAfterSet!, transformKey)}");

            // 覆盖必须写进磁盘（而不是只存在内存）
            SaveAllScenes();
            string savedSceneJson = File.ReadAllText(scenePath);
            bool persistedOverride = savedSceneJson.Contains("TemplateOverrides", StringComparison.Ordinal)
                && savedSceneJson.Contains("7", StringComparison.Ordinal)
                && !savedSceneJson.Contains("\"Gun\"", StringComparison.Ordinal);
            Check("P3-2 覆盖随场景落盘（模板派生节点仍不落盘）", persistedOverride,
                $"hasOverrides={savedSceneJson.Contains("TemplateOverrides")} hasGun={savedSceneJson.Contains("\"Gun\"")}");

            // ---- P3-3) 还原单条覆盖（值回模板基准，可撤销） ----
            SceneNodeData? gunNow = FindDocNode(Document!, gunGuid);
            if (gunNow == null) throw new InvalidOperationException("还原前找不到 Gun");
            bool reverted = RevertTemplateOverride(gunNow, transformKey, "Position");
            SceneNodeData? gunReverted = FindDocNode(Document!, gunGuid);
            bool overrideGone = gunReverted != null && !IsTemplateOverride(gunReverted, transformKey, "Position");
            float revertedX = gunReverted == null ? float.NaN : ReadTransformX(gunReverted, transformKey);
            Check("P3-3 还原覆盖：值回模板基准（1）、覆盖记录移除",
                reverted && overrideGone && Math.Abs(revertedX - 1f) < 0.001f,
                $"reverted={reverted} gone={overrideGone} x={revertedX}");
            Commands.Undo();
            SceneNodeData? gunUndo = FindDocNode(Document!, gunGuid);
            Check("P3-3b 撤销还原：覆盖与值一起回来",
                gunUndo != null && IsTemplateOverride(gunUndo, transformKey, "Position")
                && Math.Abs(ReadTransformX(gunUndo, transformKey) - 7f) < 0.001f,
                $"x={ReadTransformX(gunUndo!, transformKey)}");
            Commands.Redo();
            SceneNodeData? gunRedo = FindDocNode(Document!, gunGuid);
            Check("P3-3c 重做还原：再次回落模板值",
                gunRedo != null && Math.Abs(ReadTransformX(gunRedo, transformKey) - 1f) < 0.001f,
                $"x={ReadTransformX(gunRedo!, transformKey)}");

            // ---- P3-4) 还原全部覆盖 ----
            SetProperty(gunGuid, transformKey, "Position", new Vector3(3f, 0f, 0f));
            SceneNodeData? rootForRevert = InstanceRootOf(FindDocNode(Document!, gunGuid));
            int revertedAll = rootForRevert == null ? 0 : RevertAllTemplateOverrides(rootForRevert.Guid);
            SceneNodeData? gunAfterAll = FindDocNode(Document!, gunGuid);
            SceneNodeData? rootAfterAll = gunAfterAll == null ? null : InstanceRootOf(gunAfterAll);
            Check("P3-4 还原全部覆盖：计数归零、值回模板",
                revertedAll >= 1 && (rootAfterAll?.TemplateOverrides?.Count ?? 0) == 0
                && Math.Abs(ReadTransformX(gunAfterAll!, transformKey) - 1f) < 0.001f,
                $"reverted={revertedAll} left={rootAfterAll?.TemplateOverrides?.Count} x={ReadTransformX(gunAfterAll!, transformKey)}");

            // ---- P3-5) 外部改模板 → 戳变化 → 激活时刷新；脏标签拒绝刷新并标待刷新 ----
            SaveAllScenes();
            var tplEdit = NodeTemplateAsset.LoadFromFile(templatePath!);
            tplEdit.Root.Children[0].Components[0].Properties["Position"] =
                SceneAssetSerializer.ValueToJson(new Vector3(42f, 0f, 0f), typeof(Vector3));
            tplEdit.Revision++;
            tplEdit.SaveToFile(templatePath!);
            bool stampChanged = RefreshTemplateStamps(sceneTab!);
            bool refreshedExternal = stampChanged && TryRefreshTabFromDisk(sceneTab!);
            SceneNodeData? gunExternal = NodeTemplateCodec.FindByTemplateId(
                NodeTemplateCodec.EnumerateInstances(Document!.Root).FirstOrDefault(i => i.Guid == plainGuid), gunTemplateId);
            Check("P3-5 外部改模板：戳变化 → 刷新取新值（42）",
                refreshedExternal && gunExternal != null && Math.Abs(ReadTransformX(gunExternal, transformKey) - 42f) < 0.001f,
                $"stamp={stampChanged} refreshed={refreshedExternal} x={(gunExternal == null ? float.NaN : ReadTransformX(gunExternal, transformKey))}");

            // 脏标签：拒绝刷新但保留"待刷新"标记（保存后激活生效）
            tplEdit = NodeTemplateAsset.LoadFromFile(templatePath!);
            tplEdit.Root.Children[0].Components[0].Properties["Position"] =
                SceneAssetSerializer.ValueToJson(new Vector3(55f, 0f, 0f), typeof(Vector3));
            tplEdit.Revision++;
            tplEdit.SaveToFile(templatePath!);
            Workspace!.MarkActiveDirty();
            bool stampChangedDirty = RefreshTemplateStamps(sceneTab!);
            bool refreshedDirty = TryRefreshTabFromDisk(sceneTab!);
            Check("P3-5b 脏标签拒绝自动刷新（保留待刷新，不丢改动）",
                stampChangedDirty && !refreshedDirty && sceneTab!.NeedsReload,
                $"stamp={stampChangedDirty} refreshed={refreshedDirty} needsReload={sceneTab.NeedsReload}");
            SaveAllScenes();
            ActivateTab(sceneTab!);
            SceneNodeData? gunAfterDirty = NodeTemplateCodec.FindByTemplateId(
                NodeTemplateCodec.EnumerateInstances(Document!.Root).FirstOrDefault(i => i.Guid == plainGuid), gunTemplateId);
            Check("P3-5c 保存后激活 → 补上刷新（55）",
                gunAfterDirty != null && Math.Abs(ReadTransformX(gunAfterDirty, transformKey) - 55f) < 0.001f,
                $"x={(gunAfterDirty == null ? float.NaN : ReadTransformX(gunAfterDirty, transformKey))}");

            // ---- 5~7) 破坏性步骤（拆离/撤销/删模板降级）：取证模式跳过，保留可展示的现场 ----
            if (!keepStateForShot)
            {
                // ---- 5) 拆离实例 ----
                int beforeUnpack = NodeTemplateCodec.EnumerateInstances(Document!.Root).Count();
                bool unpacked = UnpackInstance(placedGuid!.Value);
                int afterUnpack = NodeTemplateCodec.EnumerateInstances(Workspace!.Root.Document.Root).Count();
                Check("5. 拆离实例：标记清除、实例计数 -1",
                    unpacked && afterUnpack == beforeUnpack - 1,
                    $"before={beforeUnpack} after={afterUnpack}");

                // ---- 6) 撤销拆离（结构命令可回滚）----
                Commands.Undo();
                int afterUndo = NodeTemplateCodec.EnumerateInstances(Workspace!.Root.Document.Root).Count();
                Check("6. 撤销拆离恢复实例", afterUndo == beforeUnpack, $"count={afterUndo}");

                // ---- 7) 模板缺失降级（UI 路径）：删文件后刷新标签 ----
                SaveAllScenes();   // 刷新要求"无未保存改动"（撤销会置脏）
                File.Delete(templatePath!);
                bool refreshed = TryRefreshTabFromDisk(sceneTab!);
                SceneNodeData? missing = Document!.Root.Children.FirstOrDefault(n => n.Name.StartsWith("[模板缺失]", StringComparison.Ordinal));
                Check("7. 模板文件删除 → 实例降级为占位（不炸场景）", refreshed && missing != null,
                    $"refreshed={refreshed} placeholder={missing?.Name}");

            }
            Console.WriteLine($"[Tpl] 诊断：标签 {_tabs.Count} 个 · 实例 {NodeTemplateCodec.EnumerateInstances(Document.Root).Count()} 个 · {LastTemplateMessage}");
        }
        catch (Exception ex)
        {
            failures.Add("异常：" + ex.GetType().Name + " " + ex.Message);
            Console.WriteLine("[Tpl] FAIL  自检异常：" + ex);
        }
        finally
        {
            UnsavedConfirmOverride = null;
            if (keepStateForShot)
            {
                try
                {
                    if (sceneTab != null) ActivateTab(sceneTab);
                    // 取证取景：给一个实例子节点写覆盖并选中，截图里能同时看到 [模板] 与检查器 [覆盖]
                    SceneNodeData? shotInstance = NodeTemplateCodec.EnumerateInstances(Document!.Root)
                        .FirstOrDefault(i => i.Guid == plainGuid && gunTemplateId != Guid.Empty);
                    SceneNodeData? shotGun = NodeTemplateCodec.FindByTemplateId(shotInstance, gunTemplateId);
                    if (shotGun != null)
                    {
                        SetProperty(shotGun.Guid, transformKey, "Position", new Vector3(33f, 0f, 0f));
                        SelectNode(shotGun.Guid);
                    }
                }
                catch { }
                _toastText = string.Empty;
                _toastExpiresAtMs = 0;
                Console.WriteLine("[Tpl] 取证模式：保留临时工程 " + root);
            }
            else
            {
                try { Project = null; } catch { }
                _tabs.Clear();
                ActiveTab = null;
                try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            }
        }

        if (failures.Count > 0)
        {
            throw new InvalidOperationException("[SelfCheck] 模板 P2 自检失败（" + failures.Count + " 项）：\n  - "
                + string.Join("\n  - ", failures));
        }
        Console.WriteLine("[SelfCheck] TPL_ALL_PASS");
    }

    /// <summary>读节点 Transform.Position.X（缺失返回 NaN）。</summary>
    private static float ReadTransformX(SceneNodeData node, string transformKey)
    {
        SceneComponentData? transform = node.Components.FirstOrDefault(c => c.Type == transformKey);
        if (transform == null || !transform.Properties.TryGetValue("Position", out var json) || json is not System.Text.Json.JsonElement element)
            return float.NaN;
        object? value = SceneAssetSerializer.ValueToClr(element, typeof(Vector3));
        return value is Vector3 v ? v.X : float.NaN;
    }
}
