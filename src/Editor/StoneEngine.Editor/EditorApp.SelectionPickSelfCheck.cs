using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Editor.SceneViewport;
using StoneEngine.Editor.Scenes;
using StoneEngine.ImGui;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor
{
    public partial class EditorApp
    {
        /// <summary>
        /// 4.6AN 选择顺序 + 选择穿透状态机回归（真实节点、真实相机、真实 ScenePicker.PickAll）：
        /// <list type="bullet">
        /// <item>A = Background 层 / Order 500；B = Default 层 / Order 2；C 是 A 的子节点 = Default 层 / Order 9999；</item>
        /// <item>倒序顺序必须 C → B → A（图层优先于对象 Order；子节点不因父节点在 Background 而受限）；</item>
        /// <item>正序顺序必须 A → B → C（低图层 / 低 Order 优先）；</item>
        /// <item>选择穿透关闭：直接选中列表首项；开启：多命中弹出列表且暂不选，点行选中 B 并收起。</item>
        /// </list>
        /// 测试节点/选择/开关在 finally 中全部还原，不写工程。
        /// </summary>
        private void SelfCheckSelectionPick()
        {
            EditorScene? scene = EditScene;
            Camera2D? camera = scene?.EditorCamera;
            if (scene == null || camera == null)
                throw new InvalidOperationException("[SelfCheck] 4.6AN selection pick: no edit scene/camera");
            Texture2D? pixel = Sprite.GetPixel();
            if (pixel == null)
                throw new InvalidOperationException("[SelfCheck] 4.6AN selection pick: Sprite.GetPixel() is null");

            Guid? savedSelection = SelectedNodeGuid;
            bool savedPenetrate = Flags.SelectionPenetrate;
            SelectionOrderDirection savedOrder = Flags.SelectionOrder;
            string suffix = Guid.NewGuid().ToString("N")[..6];
            string aName = "PickProbeA_" + suffix;
            string bName = "PickProbeB_" + suffix;
            string cName = "PickProbeC_" + suffix;
            Guid? aGuid = null, bGuid = null, cGuid = null;
            string spriteKey = typeof(Sprite).FullName!;
            string nodeKey = typeof(Node).FullName!;

            Node Live(Guid guid)
                => Scene.EnumerateAllNodesRecursive(EditScene).FirstOrDefault(n => n.Guid == guid)
                   ?? throw new InvalidOperationException("[SelfCheck] 4.6AN probe node missing: " + guid);

            void AddSpriteNode(Guid guid)
            {
                if (!AddComponent(guid, spriteKey))
                    throw new InvalidOperationException("[SelfCheck] 4.6AN AddComponent(Sprite) failed: " + guid);
                Node live = Live(guid);
                Sprite sprite = live.GetComponent<Sprite>()
                    ?? throw new InvalidOperationException("[SelfCheck] 4.6AN Sprite component missing: " + guid);
                sprite.Texture = pixel;
                sprite.Scale = new Vector2(64f, 64f);
                sprite.Visible = true;
                live.Transform.Position = new Vector3(0f, 0f, 0f);
            }

            try
            {
                // --- 构造 3 个重叠探针：A(Background,500) 为父；B(Default,2)；C 是 A 的子节点(Default,9999) ---
                AddNode(null, nodeKey, aName);
                SceneNodeData aDoc = Document.Root.Children.Last(n => n.Name == aName);
                aGuid = aDoc.Guid;
                AddSpriteNode(aDoc.Guid);
                Node liveA = Live(aDoc.Guid);
                liveA.GetComponent<Sprite>()!.Layer = RenderLayer.Background;
                liveA.GetComponent<Sprite>()!.Order = 500;

                AddNode(null, nodeKey, bName);
                SceneNodeData bDoc = Document.Root.Children.Last(n => n.Name == bName);
                bGuid = bDoc.Guid;
                AddSpriteNode(bDoc.Guid);
                Node liveB = Live(bDoc.Guid);
                liveB.GetComponent<Sprite>()!.Layer = RenderLayer.Default;
                liveB.GetComponent<Sprite>()!.Order = 2;

                AddNode(aDoc.Guid, nodeKey, cName);
                SceneNodeData cDoc = aDoc.Children.Last(n => n.Name == cName);
                cGuid = cDoc.Guid;
                AddSpriteNode(cDoc.Guid);
                Node liveC = Live(cDoc.Guid);
                liveC.GetComponent<Sprite>()!.Layer = RenderLayer.Default;
                liveC.GetComponent<Sprite>()!.Order = 9999;

                Vector2 pickPos = camera.WorldToScreen(Vector2.Zero);
                IReadOnlyList<EditorScene> scenes = EnumerateEditScenes().Reverse().ToList();
                IReadOnlyList<ScenePickerHit> desc = ScenePicker.PickAll(scenes, camera, pickPos,
                    SelectionOrderDirection.Descending);
                IReadOnlyList<ScenePickerHit> asc = ScenePicker.PickAll(scenes, camera, pickPos,
                    SelectionOrderDirection.Ascending);

                int IndexOf(IReadOnlyList<ScenePickerHit> hits, Guid guid)
                {
                    for (int i = 0; i < hits.Count; i++)
                        if (hits[i].Node.Guid == guid) return i;
                    return -1;
                }

                int dA = IndexOf(desc, aDoc.Guid), dB = IndexOf(desc, bDoc.Guid), dC = IndexOf(desc, cDoc.Guid);
                int aA = IndexOf(asc, aDoc.Guid), aB = IndexOf(asc, bDoc.Guid), aC = IndexOf(asc, cDoc.Guid);
                if (desc.Count < 3 || dC < 0 || dB < 0 || dA < 0 || !(dC < dB && dB < dA))
                    throw new InvalidOperationException(
                        "[SelfCheck] 4.6AN desc order wrong (expect C(Default,9999) < B(Default,2) < A(Background,500)): " +
                        $"count={desc.Count} idxA={dA} idxB={dB} idxC={dC} " +
                        $"order=[{string.Join(", ", desc.Select(h => $"{h.Node.Name}:{h.Layer.Name}/{h.ObjectOrder}"))}]");
                if (asc.Count < 3 || aA < 0 || aB < 0 || aC < 0 || !(aA < aB && aB < aC))
                    throw new InvalidOperationException(
                        "[SelfCheck] 4.6AN asc order wrong (expect A(Background,500) < B(Default,2) < C(Default,9999)): " +
                        $"count={asc.Count} idxA={aA} idxB={aB} idxC={aC} " +
                        $"order=[{string.Join(", ", asc.Select(h => $"{h.Node.Name}:{h.Layer.Name}/{h.ObjectOrder}"))}]");
                Node? pickedDesc = ScenePicker.Pick(scenes, camera, pickPos, SelectionOrderDirection.Descending);
                Node? pickedAsc = ScenePicker.Pick(scenes, camera, pickPos, SelectionOrderDirection.Ascending);
                if (pickedDesc?.Guid != desc[0].Node.Guid || pickedAsc?.Guid != asc[0].Node.Guid)
                    throw new InvalidOperationException("[SelfCheck] 4.6AN ScenePicker.Pick direction does not match PickAll[0]");
                string expectedAscFirst = asc[0].Layer.Name + "/" + asc[0].ObjectOrder;
                Console.WriteLine($"[SelfCheck] 4.6AN selection order PASS: desc first={desc[0].Node.Name}[{desc[0].Layer.Name}/{desc[0].ObjectOrder}] " +
                                  $"asc first={asc[0].Node.Name}[{expectedAscFirst}] (C<B<A desc, A<B<C asc; parent/child order ignored)");

                // --- 选择穿透状态机：关闭 => 直接选首项；开启 => 多命中弹出且不立即改选；点行选中 ---
                Flags.SelectionOrder = SelectionOrderDirection.Descending;
                Flags.SelectionPenetrate = false;

                // ★ 自检里探针的图层/Order/纹理是直接写到实况组件上的；选中节点会触发场景按文档重建，
                //   文档里没有这些测试值，所以重建后要重新套用探针（仅测试夹具行为，不影响产品逻辑）。
                void RestoreProbes()
                {
                    Node For(Guid g) => Scene.EnumerateAllNodesRecursive(EditScene).First(n => n.Guid == g);
                    void ApplySprite(Guid g, RenderLayer layer, int order)
                    {
                        Node live = For(g);
                        Sprite sprite = live.GetComponent<Sprite>()
                            ?? throw new InvalidOperationException("[SelfCheck] 4.6AN probe lost Sprite after scene rebuild: " + g);
                        sprite.Texture = pixel;
                        sprite.Scale = new Vector2(64f, 64f);
                        sprite.Position = Vector2.Zero;
                        sprite.Visible = true;
                        sprite.Layer = layer;
                        sprite.Order = order;
                        live.Transform.Position = new Vector3(0f, 0f, 0f);
                    }
                    ApplySprite(aDoc.Guid, RenderLayer.Background, 500);
                    ApplySprite(bDoc.Guid, RenderLayer.Default, 2);
                    ApplySprite(cDoc.Guid, RenderLayer.Default, 9999);
                }

                // 1) 选择穿透关闭：多命中仍直接选中列表首项（倒序 = 最上层）。
                SelectNode(null);
                RestoreProbes();
                // 选中/重建会替换 EditScene 的 EditorCamera 实例：用当前相机重新取景探针（原点）的屏幕点。
                Camera2D offCam = EditScene!.EditorCamera
                    ?? throw new InvalidOperationException("[SelfCheck] 4.6AN pen-through off: no editor camera");
                Vector2 offPick = offCam.WorldToScreen(Vector2.Zero);
                IReadOnlyList<ScenePickerHit> offHits = ScenePicker.PickAll(
                    EnumerateEditScenes().Reverse().ToList(), offCam, offPick, SelectionOrderDirection.Descending);
                if (offHits.Count < 3)
                    throw new InvalidOperationException("[SelfCheck] 4.6AN pen-through off: probes not hit after restore: " + offHits.Count);
                HandleViewportPick(offPick, new Vector2(420f, 320f));
                if (SelectedNodeGuid != offHits[0].Node.Guid || SelectionPickerOpen)
                    throw new InvalidOperationException(
                        "[SelfCheck] 4.6AN pen-through off should select list head without opening picker: " +
                        $"selected={SelectedNodeGuid} want={offHits[0].Node.Guid} open={SelectionPickerOpen}");

                // 2) 选择穿透开启：多命中弹出全部候选、暂不改选；点 B 行才选中并收起。
                Flags.SelectionPenetrate = true;
                SelectNode(null);
                RestoreProbes();
                Camera2D onCam = EditScene!.EditorCamera
                    ?? throw new InvalidOperationException("[SelfCheck] 4.6AN pen-through on: no editor camera");
                Vector2 onPick = onCam.WorldToScreen(Vector2.Zero);
                IReadOnlyList<ScenePickerHit> onHits = ScenePicker.PickAll(
                    EnumerateEditScenes().Reverse().ToList(), onCam, onPick, SelectionOrderDirection.Descending);
                HandleViewportPick(onPick, new Vector2(420f, 320f));
                if (!SelectionPickerOpen || SelectionPickerHits.Count != onHits.Count || SelectedNodeGuid != null)
                    throw new InvalidOperationException(
                        "[SelfCheck] 4.6AN pen-through on should open picker with all hits and keep selection: " +
                        $"open={SelectionPickerOpen} count={SelectionPickerHits.Count} expected={onHits.Count} selected={SelectedNodeGuid}");
                if (SelectionPickerHits[0].Node.Guid != onHits[0].Node.Guid
                    || SelectionPickerHits[^1].Node.Guid != onHits[^1].Node.Guid)
                    throw new InvalidOperationException("[SelfCheck] 4.6AN picker list order differs from PickAll order");
                int chooseB = IndexOf(SelectionPickerHits, bDoc.Guid);
                if (chooseB < 0 || !ChooseSelectionPickerHit(chooseB))
                    throw new InvalidOperationException("[SelfCheck] 4.6AN ChooseSelectionPickerHit(B) failed: index=" + chooseB);
                if (SelectionPickerOpen || SelectedNodeGuid != bDoc.Guid)
                    throw new InvalidOperationException(
                        "[SelfCheck] 4.6AN picker row choose should select B and close: " +
                        $"open={SelectionPickerOpen} selected={SelectedNodeGuid} want={bDoc.Guid}");
                Console.WriteLine($"[SelfCheck] 4.6AN selection penetrate PASS: off→head direct pick; on→list({onHits.Count}) kept selection; choose row→B selected & closed");
            }
            finally
            {
                CloseSelectionPicker();
                Flags.SelectionPenetrate = savedPenetrate;
                Flags.SelectionOrder = savedOrder;
                foreach (Guid? g in new[] { cGuid, bGuid, aGuid })
                {
                    if (g is Guid gg && Document?.Root != null && Scene.EnumerateAllNodesRecursive(EditScene).Any(n => n.Guid == gg))
                    {
                        try { RemoveNode(gg); } catch { /* 清理失败不掩盖原始断言 */ }
                    }
                }
                SelectNode(savedSelection);
            }
        }

        private int _pickerAutoClickPhase;
        private int _pickerAutoClickDrawMark;
        private Vector2 _pickerAutoClickPoint;
        private Guid _pickerAutoClickExpected;

        private static MouseState PickerAutoMouse(Vector2 point, bool down)
            => new MouseState((int)MathF.Round(point.X), (int)MathF.Round(point.Y), 0,
                down ? Microsoft.Xna.Framework.Input.ButtonState.Pressed : Microsoft.Xna.Framework.Input.ButtonState.Released,
                Microsoft.Xna.Framework.Input.ButtonState.Released, Microsoft.Xna.Framework.Input.ButtonState.Released,
                Microsoft.Xna.Framework.Input.ButtonState.Released, Microsoft.Xna.Framework.Input.ButtonState.Released);

        /// <summary>
        /// 取证（<c>STONE_PICK_AUTOCLICK=1</c>，配合 <c>--panel=selection-picker</c>）：
        /// 用 <see cref="ImGuiSystem.SelfCheckMouseOverride"/> 依次喂「悬停第 2 行 → 按下 → 松开」，
        /// 走完整的 ImGui <c>Selectable → ChooseSelectionPickerHit</c> 真实点击链路，验证候选行能选中节点。
        /// </summary>
        private void StepSelectionPickerAutoClick()
        {
            bool TwoDrawsSinceMark() => RenderedFrameCount >= _pickerAutoClickDrawMark + 2;
            switch (_pickerAutoClickPhase)
            {
                case 0:
                    if (!SelectionPickerOpen) return;
                    int row = 1;
                    if (int.TryParse(Environment.GetEnvironmentVariable("STONE_PICK_AUTOCLICK_ROW"), out int requestedRow))
                        row = Math.Clamp(requestedRow, 0, Math.Max(0, SelectionPickerHits.Count - 1));
                    if (SelectionPickerHits.Count < 2)
                    {
                        Console.WriteLine("[取证] picker-autoclick: fewer than 2 hits, skip");
                        _pickerAutoClickPhase = 99;
                        return;
                    }
                    if (!UI.SelectionPickerPanel.TryGetSelfCheckRowCenter(row, out System.Numerics.Vector2 center)) return;
                    _pickerAutoClickPoint = new Vector2(center.X, center.Y);
                    _pickerAutoClickExpected = SelectionPickerHits[row].Node.Guid;
                    ImGuiSystem.SelfCheckMouseOverride = PickerAutoMouse(center, false);
                    _pickerAutoClickPhase = 1;
                    _pickerAutoClickDrawMark = RenderedFrameCount;
                    Console.WriteLine($"[取证] picker-autoclick: hover row{row} center=({center.X:0},{center.Y:0}) " +
                                      $"expected={SelectionPickerHits[row].Node.Name}[{SelectionPickerHits[row].Layer.Name}/{SelectionPickerHits[row].ObjectOrder}]");
                    break;
                case 1:
                    // 失焦窗口的 Draw 走 InactiveRepaint（约 10fps）：必须按“已出帧数”推进，
                    // 不能按 Update 帧数，否则覆盖状态会在两次 Draw 之间就被清掉。
                    if (!TwoDrawsSinceMark()) return;
                    ImGuiSystem.SelfCheckMouseOverride = PickerAutoMouse(_pickerAutoClickPoint, true);
                    _pickerAutoClickPhase = 2;
                    _pickerAutoClickDrawMark = RenderedFrameCount;
                    Console.WriteLine("[取证] picker-autoclick: mouse down");
                    break;
                case 2:
                    if (!TwoDrawsSinceMark()) return;
                    ImGuiSystem.SelfCheckMouseOverride = PickerAutoMouse(_pickerAutoClickPoint, false);
                    _pickerAutoClickPhase = 3;
                    _pickerAutoClickDrawMark = RenderedFrameCount;
                    Console.WriteLine("[取证] picker-autoclick: mouse up");
                    break;
                case 3:
                    if (!TwoDrawsSinceMark()) return;
                    ImGuiSystem.SelfCheckMouseOverride = null;
                    _pickerAutoClickPhase = 4;
                    bool ok = !SelectionPickerOpen && SelectedNodeGuid == _pickerAutoClickExpected;
                    Console.WriteLine($"[取证] picker-autoclick {(ok ? "PASS" : "FAIL")}: open={SelectionPickerOpen} " +
                                      $"selected={SelectedNodeGuid} expected={_pickerAutoClickExpected}");
                    if (!ok) Environment.ExitCode = 7;
                    break;
            }
        }

        /// <summary>
        /// 4.6AO 节点旋转进入包围盒计算：真实 Sprite 节点（100×40）在 0°/90°/45° 的世界 AABB 变化；
        /// 并用真实 ScenePicker 验证「旋转后 AABB 内、未旋转旧包围盒外」的点可命中，AABB 外的点不命中。
        /// 探针与选中在 finally 还原，不写工程。
        /// </summary>
        private void SelfCheckRotatedNodeBounds()
        {
            Texture2D? pixel = Sprite.GetPixel();
            if (pixel == null)
                throw new InvalidOperationException("[SelfCheck] 4.6AO rotated AABB: Sprite.GetPixel() is null");
            Guid? savedSelection = SelectedNodeGuid;
            string name = "RotAabbProbe_" + Guid.NewGuid().ToString("N")[..6];
            Guid? guid = null;
            string spriteKey = typeof(Sprite).FullName!;
            string nodeKey = typeof(Node).FullName!;
            try
            {
                AddNode(null, nodeKey, name);
                SceneNodeData doc = Document.Root.Children.Last(n => n.Name == name);
                guid = doc.Guid;
                if (!AddComponent(doc.Guid, spriteKey))
                    throw new InvalidOperationException("[SelfCheck] 4.6AO rotated AABB: AddComponent(Sprite) failed");
                Node live = Scene.EnumerateAllNodesRecursive(EditScene).First(n => n.Guid == doc.Guid);
                Sprite sprite = live.GetComponent<Sprite>()
                    ?? throw new InvalidOperationException("[SelfCheck] 4.6AO rotated AABB: Sprite missing");
                sprite.Texture = pixel;
                sprite.Scale = new Vector2(100f, 40f);   // 1×1 白像素 → 逻辑绘制 100×40
                sprite.Position = Vector2.Zero;
                sprite.Rotation = 0f;
                sprite.Pivot = new Vector2(0.5f, 0.5f);
                sprite.Visible = true;
                sprite.Layer = RenderLayer.Default;
                sprite.Order = 50000;
                Vector2 world = new(400f, 300f);
                live.Transform.Position = new Vector3(world.X, world.Y, 0f);

                void Expect(string label, WorldAabb aabb, float w, float h)
                {
                    if (MathF.Abs(aabb.Size.X - w) > 0.05f || MathF.Abs(aabb.Size.Y - h) > 0.05f
                        || MathF.Abs(aabb.Center.X - world.X) > 0.05f || MathF.Abs(aabb.Center.Y - world.Y) > 0.05f)
                        throw new InvalidOperationException(
                            $"[SelfCheck] 4.6AO rotated AABB {label}: got {aabb.Size.X:0.###}×{aabb.Size.Y:0.###} " +
                            $"center=({aabb.Center.X:0.###},{aabb.Center.Y:0.###}) want {w:0.###}×{h:0.###} center=({world.X},{world.Y})");
                }

                live.Transform.SetRotation2D(0f);
                if (!NodeWorldBounds.TryGetSpriteAabb(live, sprite, out WorldAabb aabb0))
                    throw new InvalidOperationException("[SelfCheck] 4.6AO rotated AABB: no bounds at rotation 0");
                Expect("0deg", aabb0, 100f, 40f);

                live.Transform.SetRotation2D(MathF.PI / 2f);
                if (!NodeWorldBounds.TryGetSpriteAabb(live, sprite, out WorldAabb aabb90))
                    throw new InvalidOperationException("[SelfCheck] 4.6AO rotated AABB: no bounds at rotation 90");
                Expect("90deg", aabb90, 40f, 100f);

                live.Transform.SetRotation2D(MathF.PI / 4f);
                if (!NodeWorldBounds.TryGetSpriteAabb(live, sprite, out WorldAabb aabb45))
                    throw new InvalidOperationException("[SelfCheck] 4.6AO rotated AABB: no bounds at rotation 45");
                float diag = (100f + 40f) * MathF.Sqrt(2f) * 0.5f;   // ≈98.995
                Expect("45deg", aabb45, diag, diag);
                float area0 = aabb0.Size.X * aabb0.Size.Y, area45 = aabb45.Size.X * aabb45.Size.Y,
                      area90 = aabb90.Size.X * aabb90.Size.Y;
                if (!(area45 > area0 && area45 > area90 && aabb45.Size.Y > aabb0.Size.Y))
                    throw new InvalidOperationException(
                        $"[SelfCheck] 4.6AO rotated AABB area did not grow at 45deg: 0={aabb0.Size} 90={aabb90.Size} 45={aabb45.Size}");

                // --- 真实拾取：转 90° 后，点 (center+19, center+45) 在旋转后 AABB 内（x±20, y±50），
                //     但在未旋转旧 AABB（x±50, y±20）外。旧逻辑点不中，新逻辑必须命中。
                Camera2D cam = EditScene!.EditorCamera
                    ?? throw new InvalidOperationException("[SelfCheck] 4.6AO rotated AABB: no editor camera");
                Vector2 probeWorld = world + new Vector2(19f, 45f);
                Vector2 probeScreen = cam.WorldToScreen(probeWorld);
                Vector2 outsideWorld = world + new Vector2(21f, 45f);   // 旋转后 AABB x half=20 → 外侧
                Vector2 outsideScreen = cam.WorldToScreen(outsideWorld);

                bool ContainsGuid(IReadOnlyList<ScenePickerHit> hits, Guid g)
                {
                    for (int i = 0; i < hits.Count; i++) if (hits[i].Node.Guid == g) return true;
                    return false;
                }

                live.Transform.SetRotation2D(MathF.PI / 2f);
                bool hitRotated = ContainsGuid(ScenePicker.PickAll(EditScene, cam, probeScreen,
                    SelectionOrderDirection.Descending), doc.Guid);
                bool hitOutside = ContainsGuid(ScenePicker.PickAll(EditScene, cam, outsideScreen,
                    SelectionOrderDirection.Descending), doc.Guid);
                live.Transform.SetRotation2D(0f);
                bool hitUnrotated = ContainsGuid(ScenePicker.PickAll(EditScene, cam, probeScreen,
                    SelectionOrderDirection.Descending), doc.Guid);
                if (!hitRotated || hitOutside || hitUnrotated)
                    throw new InvalidOperationException(
                        "[SelfCheck] 4.6AO rotated AABB pick mismatch: " +
                        $"hitRotated={hitRotated}(want true) hitOutside={hitOutside}(want false) hitUnrotated={hitUnrotated}(want false) " +
                        $"probe={probeWorld} outside={outsideWorld}");

                Console.WriteLine(
                    $"[SelfCheck] 4.6AO rotated node AABB PASS: 100x40 @0→100x40, @90→40x100, @45→{aabb45.Size.X:0.##}x{aabb45.Size.Y:0.##}; " +
                    "pick at (center+19,+45) hits only after rotating AABB (inside rotated AABB, outside old unrotated box)");
            }
            finally
            {
                if (guid is Guid g && Document?.Root != null
                    && Scene.EnumerateAllNodesRecursive(EditScene).Any(n => n.Guid == g))
                {
                    try { RemoveNode(g); } catch { /* 清理失败不掩盖原始断言 */ }
                }
                if (SelectedNodeGuid != savedSelection) SelectNode(savedSelection);
            }
        }
    }
}
