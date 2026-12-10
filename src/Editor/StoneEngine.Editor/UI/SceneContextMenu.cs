using System.Linq;
using ImGuiNET;
using StoneEngine.SceneAssets;
using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 场景的<b>统一右键菜单</b>：场景面板与层级面板共用同一份定义 ——
    /// 「对场景的所有操作」只在这里写一次（两个面板各写一半、行为还不一致，是上一轮的教训）。
    /// <para>
    /// 弹窗（重命名 / 属性）不在菜单内部打开：菜单项只把目标与请求写进 <see cref="EditorApp"/>
    /// 的待处理字段，由 <see cref="EditorUi"/> 在 Draw 末尾、于<b>面板级 ID 栈</b>统一 <c>OpenPopup</c>。
    /// 行内打开的话 popup 的 id 落在"行"的 ID 栈里，与面板级 <c>BeginPopup</c> 对不上 ⇒ 弹窗出不来。
    /// </para>
    /// </summary>
    internal static class SceneContextMenu
    {
        /// <summary>绘制菜单项。调用方负责 <c>BeginPopupContextItem</c> / <c>EndPopup</c> 配对。</summary>
        public static void DrawMenu(EditorApp app, SceneWorkspace workspace, SceneGraphNode node)
        {
            bool isRoot = node.IsRoot;
            bool isActive = ReferenceEquals(workspace.ActiveNode, node);

            // ① 编辑焦点
            if (isActive)
                ImGuiNET.ImGui.MenuItem("（当前编辑）", "", false, false);
            else if (ImGuiNET.ImGui.MenuItem("设为当前编辑"))
                app.SetActiveScene(node);

            // ①' 标签页打开（以该场景文件为根新建标签；同文件已开会聚焦）
            if (ImGuiNET.ImGui.MenuItem("在标签页打开", "", false, node.FilePath != null))
                app.OpenSceneTab(node.FilePath!, focus: true);
            if (ImGuiNET.ImGui.MenuItem("在独立标签中查看", "", false, node.FilePath != null))
                app.OpenSceneTabStandalone(node.FilePath!, focus: true);
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("即使它现在是当前组合里的子场景，也单独开一个标签编辑\n（会产生两份内存文档，保存后会同步其它标签）");
            if (node.FilePath == null && ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("该场景尚无磁盘路径（先保存/另存为）");

            bool isEntry = app.IsEntryScene(node);
            if (ImGuiNET.ImGui.MenuItem(isEntry ? "[入口] 当前启动场景" : "设为启动场景", "", isEntry, node.FilePath != null))
                app.SetEntryScene(node);
            if (node.FilePath == null && ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("该场景尚无磁盘路径（先保存/另存为）");

            ImGuiNET.ImGui.Separator();

            // ② 在该场景下装配子场景（右键别的行时不必先手动切活动场景）
            if (ImGuiNET.ImGui.MenuItem("在此场景下新建子场景…"))
            {
                if (!isActive) app.SetActiveScene(node);
                app.CreateAndAddSubScene();
            }
            if (ImGuiNET.ImGui.MenuItem("在此场景下添加已有场景…"))
            {
                if (!isActive) app.SetActiveScene(node);
                app.AddExistingSubScene();
            }

            ImGuiNET.ImGui.Separator();

            // ③ 标识与状态
            if (ImGuiNET.ImGui.MenuItem("重命名…"))
            {
                app.PendingRenameScene = node;
                app.RenameSceneBuffer = node.DisplayName ?? node.Document.Name;
                app.RequestRenamePopup = true;
            }
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("改显示名 + 同目录重命名 .scene.json + 改写引用路径");

            // 冻结直接作用于<b>运行中的场景实例</b>（引擎既有能力，暂停等机制都靠它）—— 立即生效。
            // 非视口预览模式没有运行实例：置灰并说明原因，而不是偷偷把状态存进文档等下次装载。
            var frozenState = app.IsSceneFrozen(node);
            if (frozenState == null)
            {
                ImGuiNET.ImGui.MenuItem("冻结 / 解冻（仅视口预览中）", "", false, false);
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("冻结作用于<b>运行中的场景实例</b>（不更新但仍参与显示，递归到子场景）\n" +
                                              "请先按 F6 进入视口预览");
            }
            else if (ImGuiNET.ImGui.MenuItem(frozenState.Value ? "解冻场景" : "冻结场景"))
            {
                app.SetSceneFrozen(node, !frozenState.Value);
            }
            if (frozenState != null && ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("立即生效：不参与 Update，但仍参与显示（递归到子场景）");

            if (ImGuiNET.ImGui.MenuItem("属性…"))
            {
                app.PendingPropsScene = node;
                app.RequestPropsPopup = true;
            }

            ImGuiNET.ImGui.Separator();

            // ④ 装配状态（根场景恒定参与、且没有兄弟可排序）
            if (isRoot) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.MenuItem(node.Enabled ? "禁用（不参与装配）" : "启用（参与装配）"))
                app.SetSubSceneEnabled(node, !node.Enabled);

            var siblings = workspace.SiblingsOf(node).OrderBy(c => c.Order).ToList();
            int index = siblings.IndexOf(node);
            bool canUp = index > 0;
            bool canDown = index >= 0 && index < siblings.Count - 1;

            if (!canUp) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.MenuItem("上移装配顺序")) app.MoveSubScene(node, -1);
            if (!canUp) ImGuiNET.ImGui.EndDisabled();

            if (!canDown) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.MenuItem("下移装配顺序")) app.MoveSubScene(node, +1);
            if (!canDown) ImGuiNET.ImGui.EndDisabled();
            if (isRoot) ImGuiNET.ImGui.EndDisabled();
            if (isRoot && ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("根场景恒定参与装配，也没有同级的兄弟场景可排序");

            ImGuiNET.ImGui.Separator();

            // ⑤ 磁盘
            if (ImGuiNET.ImGui.MenuItem("保存", "", false, !app.IsPlaying)) app.SaveScene(node);
            if (ImGuiNET.ImGui.MenuItem("另存为…", "", false, !app.IsPlaying)) app.SaveSceneAs(node);

            ImGuiNET.ImGui.Separator();

            // ⑥ 移除引用
            if (isRoot) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.MenuItem("移除引用（不删文件）")) app.RemoveSubSceneReference(node);
            if (isRoot) ImGuiNET.ImGui.EndDisabled();
            if (isRoot && ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("根场景不可移除");
        }

        // ==================== 面板级弹窗 ====================

        /// <summary>
        /// 重命名 / 属性弹窗。由 <see cref="EditorUi"/> 在 Draw 末尾调用一次 ——
        /// 两个面板都可能发起请求，画在同一处才能保证 popup 与 OpenPopup 处于同一个 ID 栈。
        /// </summary>
        public static void DrawPopups(EditorApp app)
        {
            DrawRenamePopup(app);
            DrawPropsPopup(app);
        }

        private static void DrawRenamePopup(EditorApp app)
        {
            if (app.PendingRenameScene == null) return;

            // 一次性请求：每帧 OpenPopup 会让"点外部关闭"失效（下一帧又被打开）
            if (app.RequestRenamePopup)
            {
                app.RequestRenamePopup = false;
                ImGuiNET.ImGui.OpenPopup("##scene_rename_shared");
            }

            if (!ImGuiNET.ImGui.BeginPopup("##scene_rename_shared"))
            {
                // 已关闭（点外部/流程结束）→ 清目标，避免下次误开
                app.PendingRenameScene = null;
                return;
            }

            var node = app.PendingRenameScene;
            ImGuiNET.ImGui.Text($"重命名场景：{node.DisplayName}");
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.SetNextItemWidth(340f);
            bool submit = ImGuiNET.ImGui.InputText("##scene_rename_input", ref app.RenameSceneBuffer, 128,
                ImGuiInputTextFlags.EnterReturnsTrue);

            if (string.IsNullOrEmpty(node.FilePath))
            {
                ImGuiNET.ImGui.TextDisabled("该场景尚未落盘 -> 只改显示名");
            }
            else
            {
                string dir = System.IO.Path.GetDirectoryName(node.FilePath) ?? "";
                string name = (app.RenameSceneBuffer ?? "").Trim();
                ImGuiNET.ImGui.TextDisabled($"将重命名为：{dir}\\{name}.scene.json");
            }

            ImGuiNET.ImGui.Spacing();
            bool canApply = !string.IsNullOrWhiteSpace(app.RenameSceneBuffer);
            if (!canApply) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("重命名") || (submit && canApply))
            {
                if (app.RenameScene(node, app.RenameSceneBuffer))
                {
                    app.PendingRenameScene = null;
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
            }
            if (!canApply) ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("取消"))
            {
                app.PendingRenameScene = null;
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            ImGuiNET.ImGui.EndPopup();
        }

        /// <summary>
        /// 场景属性弹窗：只读信息 + 三个文档级设置（冻结 / 物理 / 清屏色）。
        /// 清屏色放在这里是为了让右键菜单真正"涵盖所有场景操作"（它的继承语义与面板列一致）。
        /// </summary>
        private static void DrawPropsPopup(EditorApp app)
        {
            if (app.PendingPropsScene == null) return;

            if (app.RequestPropsPopup)
            {
                app.RequestPropsPopup = false;
                ImGuiNET.ImGui.OpenPopup("##scene_props_shared");
            }

            if (!ImGuiNET.ImGui.BeginPopup("##scene_props_shared"))
            {
                app.PendingPropsScene = null;
                return;
            }

            var node = app.PendingPropsScene;
            ImGuiNET.ImGui.Text($"场景属性：{node.DisplayName}");
            ImGuiNET.ImGui.Separator();

            ImGuiNET.ImGui.TextDisabled($"层级：{node.PathLabel}");
            ImGuiNET.ImGui.TextDisabled($"文件：{node.FilePath ?? node.ReferencedPath ?? "（尚未落盘）"}");
            ImGuiNET.ImGui.TextDisabled($"文档名：{node.Document.Name}    格式版本：v{node.Document.FormatVersion}");
            ImGuiNET.ImGui.TextDisabled(
                $"子场景引用：{node.Document.SubScenes.Count} 个    Order：{node.Order}    " +
                $"启用：{(node.Enabled ? "是" : "否")}");

            ImGuiNET.ImGui.Separator();

            var frozenState = app.IsSceneFrozen(node);
            if (frozenState == null)
            {
                ImGuiNET.ImGui.TextDisabled("冻结：仅视口预览中可用（作用于运行中的场景实例）");
            }
            else
            {
                bool frozen = frozenState.Value;
                if (ImGuiNET.ImGui.Checkbox("冻结（立即生效）", ref frozen)) app.SetSceneFrozen(node, frozen);
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("不参与 Update，但仍参与显示（递归到子场景）");
            }

            bool isRoot = node.IsRoot;
            bool physics = node.Document.UsePhysics;
            if (!isRoot) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Checkbox("启用物理", ref physics)) app.SetSceneUsePhysics(node, physics);
            if (!isRoot) ImGuiNET.ImGui.EndDisabled();
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip(isRoot
                    ? "物理是引擎级开关，装载后应用"
                    : "物理开关是引擎级单例 —— 仅根场景的取值生效");

            // 时间缩放：场景级文档属性（影响整棵节点树）。与「冻结」互补 ——
            // 冻结是运行期即时开关（不进档），本值是"这场景天生该慢/该停"（可序列化）。
            ImGuiNET.ImGui.Separator();
            float timeScale = node.Document.TimeScale;
            ImGuiNET.ImGui.SetNextItemWidth(120f);
            if (ImGuiNET.ImGui.DragFloat("##props_timescale", ref timeScale, 0.05f, 0f, 0f, "%.2f"))
                app.SetSceneTimeScale(node, timeScale);
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip(
                    "场景级时间流速：1=正常，0.5=半速，0=暂停更新（仍参与显示，递归到子场景）\n" +
                    "子场景各自独立生效；负值非法\n" +
                    (app.IsPlaying ? "播放中：立即生效" : "编辑模式：装载后生效"));
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.Text("时间缩放");

            // 清屏色：与面板「清屏色」列同一套语义（null = 继承上层）
            ImGuiNET.ImGui.Separator();
            bool inherit = node.Document.ClearColor == null;
            Color? inherited = ResolveInherited(node);
            Color shown = inherit ? inherited ?? Color.Black : ParseColor(node.Document.ClearColor);
            var rgb = new System.Numerics.Vector3(shown.R / 255f, shown.G / 255f, shown.B / 255f);

            if (inherit && !isRoot) ImGuiNET.ImGui.BeginDisabled();
            ImGuiNET.ImGui.SetNextItemWidth(80f);
            if (ImGuiNET.ImGui.ColorEdit3("##props_clearcolor", ref rgb,
                    ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel))
            {
                app.SetSceneClearColor(node, new Color(
                    (byte)System.Math.Clamp(rgb.X * 255f, 0f, 255f),
                    (byte)System.Math.Clamp(rgb.Y * 255f, 0f, 255f),
                    (byte)System.Math.Clamp(rgb.Z * 255f, 0f, 255f)));
            }
            if (inherit && !isRoot) ImGuiNET.ImGui.EndDisabled();

            ImGuiNET.ImGui.SameLine();
            bool inheritChecked = inherit;
            if (ImGuiNET.ImGui.Checkbox(isRoot ? "不指定" : "继承上层", ref inheritChecked))
                app.SetSceneClearColor(node, ScenePanel.NextClearColorForInheritToggle(inheritChecked, inherited));

            ImGuiNET.ImGui.SameLine();
            if (inherit)
                ImGuiNET.ImGui.TextDisabled(SceneWorkspace.ResolveInheritedClearColorHex(node) is { } hex
                    ? $"来自上层 {hex}" : (isRoot ? "默认黑" : "终为黑"));
            else
                ImGuiNET.ImGui.TextDisabled(node.Document.ClearColor ?? "");

            ImGuiNET.ImGui.EndPopup();
        }

        private static Color? ResolveInherited(SceneGraphNode node)
        {
            string? hex = SceneWorkspace.ResolveInheritedClearColorHex(node);
            if (string.IsNullOrEmpty(hex)) return null;
            try
            {
                var el = System.Text.Json.JsonSerializer.SerializeToElement(hex);
                return SceneAssetSerializer.ValueToClr(el, typeof(Color)) as Color? ?? Color.Black;
            }
            catch { return null; }
        }

        private static Color ParseColor(string? hex)
        {
            if (string.IsNullOrEmpty(hex)) return Color.Black;
            try
            {
                var el = System.Text.Json.JsonSerializer.SerializeToElement(hex);
                return SceneAssetSerializer.ValueToClr(el, typeof(Color)) as Color? ?? Color.Black;
            }
            catch { return Color.Black; }
        }
    }
}
