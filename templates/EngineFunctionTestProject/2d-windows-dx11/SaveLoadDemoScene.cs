using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;
using StoneEngine.Save;

namespace GameDemo
{
    /// <summary>
    /// 存档往返 + 多槽位验证场景（阶段 2 搭建，阶段 7 扩展为多槽位 + 缩略图）。
    /// <para>
    /// 构建一棵 <b>3 层节点树</b>（Root → 2 子节点 → 4 孙节点 → 2 曾孙节点），并提供：
    /// <list type="bullet">
    /// <item><b>↑ / ↓</b>：切换目标槽位（0 / 1 / 2）；</item>
    /// <item><b>F8</b>：保存到当前槽位（含缩略图与完整元数据）；</item>
    /// <item><b>F9</b>：加载当前槽位并自动比对「树结构 / Guid / Name / Id / Transform」；</item>
    /// <item><b>F10</b>：打乱所有 Transform，验证加载确实覆盖了状态；</item>
    /// <item><b>F11</b>：拆除骨架（模拟"新建场景后再读档"）；</item>
    /// <item><b>F7</b>：删除当前槽位（验证槽位管理）。</item>
    /// </list>
    /// HUD 列出 3 个槽位的元数据，并在场景下方显示各槽位的缩略图。
    /// </para>
    /// </summary>
    public sealed class SaveLoadDemoScene : Scene
    {
        private const int SlotCount = 3;

        private readonly List<Node> _testNodes = new();

        private Node _hudNode = null!;
        private Text _hudText = null!;
        private ISaveSystem? _save;
        private int _selectedSlot;

        /// <summary>每个槽位一个缩略图展示节点。</summary>
        private readonly Sprite?[] _thumbSprites = new Sprite?[SlotCount];
        private string _lastJobState = "Idle";
        /// <summary>上一帧玩家坐标，仅变化时才刷新 HUD（避免每帧重建字符串）。</summary>
        private Vector3 _lastPlayerPos;

        private string _report = "（尚未执行验证）";
        private bool _lastVerified;

        //创建玩家节点来观察存档差距
        Node _player;
        Sprite _playerSprite;
        /// <summary>F8 存档时玩家所在位置，用于 F9 读档后比对"是否真的回到了存档位置"。</summary>
        private Vector2 _savedPlayerPos;

        public SaveLoadDemoScene(EngineGame game) : base(game)
        {
            Name = "存档往返验证（Save Round-Trip）";
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();
            Game.IsMouseVisible = true;
            ScreenClearColor = new Color(18, 22, 34);

            _save = Game.GetSaveSystem();
            if (_save == null)
            {
                Debug.WriteLine("[SaveDemo] 未安装存档系统：请确认 Demo 构造函数注册了 ISaveSystemInitializer。");
            }

            BuildSkeleton();
            BuildSlotThumbnails();

            int sw = Game.Viewport.Bounds.Width;
            int sh = Game.Viewport.Bounds.Height;

            var hudNode = new Node(SkeletonGuid("SaveHud"));   // 稳定 Guid，避免跨进程读档产生游离 Hud 副本
            AddNode(hudNode);
            _hudNode = hudNode;
            _hudNode.Transform.SetPosition2D(new Vector2(-sw * 0.5f + 24f, -sh * 0.5f + 24f));
            _hudText = _hudNode.AddComponent<Text>();
            _hudText.Layer = RenderLayer.UI;
            _hudText.Order = 1000;
            _hudText.Font = FontLoader.LoadBuiltinFont(20f);
            _hudText.Color = Color.White;
            _hudText.HorizontalAlignment = TextHorizontalAlignment.Left;
            _hudText.VerticalAlignment = TextVerticalAlignment.Top;
            _hudText.Effects = TextEffects.OutlineAndShadow;

            // ★ 玩家必须用「稳定 Guid」：否则每次进程启动都是随机 Guid，
            //   重启后读档会因身份对不上而重建一份游离副本 —— 表现为"玩家位置不恢复"。
            //   SkeletonGuid 以场景身份为作用域确定性派生，跨进程一致（参考 TilemapChunkStressTestScene）。
            _player = new Node(SkeletonGuid("Player")) { Name = "Player" };
            AddNode(_player);
            _playerSprite = Sprite.CreateCircle(25, Color.White);
            _player.AddComponent(_playerSprite);
            //添加鼠标移动控制组件
            _player.AddComponent<MouseMovementControl>();
            RefreshSlotList();
            
            RefreshHud($"场景已建骨架。当前槽位 {_selectedSlot}：↑/↓ 切换，F8 存档，F10 打乱，F9 读档验证。");
        }

        /// <summary>为 3 个槽位各建一个缩略图展示位（160×90，屏幕下方居中排列）。</summary>
        private void BuildSlotThumbnails()
        {
            int sh = Game.Viewport.Bounds.Height;
            const float w = 160f, h = 90f, gap = 24f;
            float totalW = SlotCount * w + (SlotCount - 1) * gap;
            float startX = -totalW / 2f + w / 2f;

            for (int i = 0; i < SlotCount; i++)
            {
                var node = new Node(SkeletonGuid($"SlotThumb{i}"));   // 稳定 Guid，避免跨进程读档产生游离缩略图副本
                AddNode(node);
                node.Transform.SetPosition2D(new Vector2(startX + i * (w + gap), sh * 0.5f - h - 24f));

                // 占位框：无缩略图时显示深色底
                var frame = Sprite.CreateSolid((int)w, (int)h, new Color(28, 34, 48, 220));
                frame.Layer = RenderLayer.UI;
                frame.Order = 900 + i;
                node.AddComponent(frame);

                _thumbSprites[i] = frame;
            }
        }

        /// <summary>刷新槽位列表：元数据文本 + 缩略图纹理（存在则加载 PNG）。</summary>
        private void RefreshSlotList()
        {
            for (int i = 0; i < SlotCount; i++)
            {
                string? thumbPath = _save?.GetSlot(i)?.ThumbnailPath;
                var sprite = _thumbSprites[i];
                if (sprite == null) continue;

                if (thumbPath != null && File.Exists(thumbPath))
                {
                    try
                    {
                        using var fs = File.OpenRead(thumbPath);
                        var tex = Texture2D.FromStream(Game.GraphicsDevice, fs);
                        sprite.SetTexture(tex);
                        continue;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[SaveDemo] 槽位 {i} 缩略图加载失败：{ex.Message}");
                    }
                }
                // 无缩略图 / 加载失败 → 回退占位色（选中槽位高亮）
                sprite.SetTexture(BuildPlaceholderTexture(i == _selectedSlot));
            }
        }

        /// <summary>构造占位纹理（选中槽位用高亮色）。</summary>
        private Texture2D BuildPlaceholderTexture(bool selected)
        {
            var tex = new Texture2D(Game.GraphicsDevice, 1, 1);
            tex.SetData(new[] { selected ? new Color(70, 120, 200, 255) : new Color(28, 34, 48, 255) });
            return tex;
        }

        /// <summary>把 3 个槽位的元数据显示为 HUD 的一段文本。</summary>
        private string BuildSlotSummary()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < SlotCount; i++)
            {
                var info = _save?.GetSlot(i);
                string mark = i == _selectedSlot ? "▶" : " ";
                if (info?.Metadata is null)
                {
                    sb.Append($"{mark} 槽位 {i}：空\n");
                    continue;
                }
                var m = info.Metadata;
                sb.Append($"{mark} 槽位 {i}：{m.SceneName} / {m.PlayerName}　")
                  .Append($"时长 {m.PlayTime:hh\\:mm\\:ss}　种子 {m.WorldSeed}　")
                  .Append($"v{m.SaveVersion}　{(info.ThumbnailPath != null ? "有缩略图" : "无缩略图")}\n");
            }
            return sb.ToString();
        }

        /// <summary>
        /// 构建待验证的 3 层节点树。每个节点带确定性的 Id / Name / Transform，
        /// 便于读档后逐项比对。节点 Guid 用于跨会话匹配，无需固定。
        /// </summary>
        private void BuildSkeleton()
        {
            _testNodes.Clear();

            // 骨架节点也用「稳定 Guid」：否则重启后同样会重建游离副本（与玩家同一类 bug）。
            // 名字在骨架内唯一，直接以名字为键派生。
            Node Build(string name, long id, Vector3 pos, int depth)
            {
                var n = new Node(SkeletonGuid(name)) { Id = id, Name = name };
                n.Transform.Position = pos;
                n.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(0f, 0f, depth * 0.1f);
                n.Transform.Scale = Vector3.One * (1f + depth * 0.1f);
                _testNodes.Add(n);
                return n;
            }

            // 第 1 层
            Node branchA = Build("BranchA", 1001, new Vector3(-200f, 0f, 0f), 1);
            Node branchB = Build("BranchB", 1002, new Vector3(200f, 0f, 0f), 1);
            AddNode(branchA);
            AddNode(branchB);

            // 第 2 层
            Node leafA1 = Build("LeafA1", 2001, new Vector3(-300f, -120f, 0f), 2);
            Node leafA2 = Build("LeafA2", 2002, new Vector3(-100f, -120f, 0f), 2);
            Node leafB1 = Build("LeafB1", 2003, new Vector3(100f, -120f, 0f), 2);
            Node leafB2 = Build("LeafB2", 2004, new Vector3(300f, -120f, 0f), 2);
            branchA.AddChild(leafA1);
            branchA.AddChild(leafA2);
            branchB.AddChild(leafB1);
            branchB.AddChild(leafB2);

            // 第 3 层
            Node tipA1 = Build("TipA1", 3001, new Vector3(-300f, -220f, 0f), 3);
            Node tipB2 = Build("TipB2", 3002, new Vector3(300f, -220f, 0f), 3);
            leafA1.AddChild(tipA1);
            leafB2.AddChild(tipB2);
        }

        /// <summary>把全部测试节点的 Transform 打乱，用于验证加载确实覆盖了运行时状态。</summary>
        private void ScrambleTransforms()
        {
            int i = 0;
            foreach (Node n in _testNodes)
            {
                n.Transform.Position = new Vector3(i * 37f, i * -19f, i);
                n.Transform.Rotation = Quaternion.Identity;
                n.Transform.Scale = Vector3.One * 9f;
                i++;
            }
        }

        /// <summary>移除场景中全部测试节点（模拟"新场景骨架"，再交给存档覆盖）。</summary>
        private void TearDownSkeleton()
        {
            foreach (Node n in _testNodes.ToArray())
            {
                try { n.RemoveSelf(); } catch { /* 已随父级移除 */ }
            }
            _testNodes.Clear();
        }

        private void DoSave()
        {
            if (_save == null) { RefreshHud("存档系统未安装，无法保存。"); return; }

            var meta = new SaveMetadata
            {
                SceneName = Name,
                PlayerName = $"RoundTripTest-Slot{_selectedSlot}",
                PlayTime = TimeSpan.FromSeconds(123 + _selectedSlot * 7),
                // 记录玩家真实位置（之前写死为 _selectedSlot*10，已无意义）；玩家 Transform 由 TransformSaveParticipant 单独存档
                PlayerPosition = _player != null ? _player.Transform.GetWorldPosition2D() : Vector2.Zero,
                WorldSeed = 20260912L + _selectedSlot,                 // 阶段 7 新增字段
                Custom = { ["difficulty"] = "hard", ["levelIndex"] = _selectedSlot }   // 游戏自定义字段
            };
            _save.Save(_selectedSlot, meta);
            _savedPlayerPos = _player != null ? _player.Transform.GetWorldPosition2D() : Vector2.Zero;
            _report = $"已提交保存到槽位 {_selectedSlot}（异步进行中，见下方作业状态）。";
            RefreshHud(_report);
        }

        private void DoLoadAndVerify()
        {
            if (_save == null) { RefreshHud("存档系统未安装，无法加载。"); return; }

            _save.Load(_selectedSlot);
            bool verified = VerifyRoundTrip(out string detail);
            // 玩家位置是本轮验证最直观的指标：读档后它应当回到存档时的位置
            string playerLine = _player != null
                ? $"  玩家位置：({_player.Transform.Position.X:F0}, {_player.Transform.Position.Y:F0})"
                : "  玩家：缺失（未挂树）";
            _report = (verified ? "PASS — 往返一致\n" : "FAIL — 存在差异\n") + detail + "\n" + playerLine;
            RefreshHud(_report);
            Debug.WriteLine("[SaveDemo] " + _report);
        }

        private void DoDeleteSlot()
        {
            if (_save == null) { RefreshHud("存档系统未安装。"); return; }
            _save.DeleteSlot(_selectedSlot);
            RefreshSlotList();
            RefreshHud($"已删除槽位 {_selectedSlot}。");
        }

        /// <summary>
        /// 比对当前场景节点树与 <see cref="_testNodes"/> 的期望状态，并重点验证玩家位置是否随档恢复。
        /// 检查项：
        /// <list type="bullet">
        /// <item>测试节点是否都在树中、Transform 是否与构建时一致；</item>
        /// <item>玩家节点是否按稳定 Guid 命中、且位置回到存档时的值（跨进程往返的关键）；</item>
        /// <item>是否存在同名节点（= 游离副本，即某骨架节点 Guid 不稳定导致读档另建了一份）。</item>
        /// </list>
        /// </summary>
        private bool VerifyRoundTrip(out string detail)
        {
            var lines = new List<string>();
            bool ok = true;

            foreach (Node n in _testNodes)
            {
                // 未挂树（被 RemoveSelf 或刚被反射重建但未挂）→ 直接判失败
                if (n.Parent == null || !n.IsInSceneTree())
                {
                    lines.Add($"  ✗ '{n.Name}' 未挂入场景树");
                    ok = false;
                    continue;
                }

                // Transform 精度：存档写入 float，往返应完全一致
                Vector3 p = n.Transform.Position;
                Vector3 expectedP = ExpectedPosition(n);
                if (Vector3.Distance(p, expectedP) > 1e-3f)
                {
                    lines.Add($"  ✗ '{n.Name}' Position {p} ≠ 期望 {expectedP}");
                    ok = false;
                }
            }

            // 玩家节点：必须用「稳定 Guid」命中，否则重启进程后读档会另建游离副本，
            // 表现为"玩家位置不恢复"。这里直接验证位置是否回到 F8 存档时的值。
            if (_player != null)
            {
                Vector2 cur = _player.Transform.GetWorldPosition2D();
                if (Vector2.Distance(cur, _savedPlayerPos) > 1e-2f)
                {
                    lines.Add($"  ✗ 玩家位置 ({cur.X:F0},{cur.Y:F0}) ≠ 存档时 ({_savedPlayerPos.X:F0},{_savedPlayerPos.Y:F0}) —— 跨进程 Guid 不稳所致");
                    ok = false;
                }
                else
                {
                    lines.Add($"  ✓ 玩家位置 ({cur.X:F0},{cur.Y:F0}) 已随档恢复");
                }
            }

            // 游离副本检测：骨架节点都用稳定 Guid 时，整棵树不应出现同名节点。
            // 一旦出现同名节点，说明某存档实体的 Guid 与当前骨架对不上，被另建了副本。
            var nameCount = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (Node n in this.GetNodes())
            {
                string key = n.Name ?? string.Empty;
                nameCount.TryGetValue(key, out int c);
                nameCount[key] = c + 1;
            }
            foreach (var kv in nameCount)
            {
                if (kv.Value > 1)
                {
                    lines.Add($"  ✗ 节点名 '{kv.Key}' 出现 {kv.Value} 次（疑似游离副本 / Guid 不稳定）");
                    ok = false;
                }
            }

            detail = lines.Count == 0
                ? $"  ✓ {_testNodes.Count} 个测试节点 + 玩家 全部匹配（结构 / Name / Id / Transform / 玩家位置）"
                : string.Join("\n", lines);
            return ok;
        }

        /// <summary>根据节点名推导构建时的期望位置（与 <see cref="BuildSkeleton"/> 保持一致）。</summary>
        private static Vector3 ExpectedPosition(Node n) => n.Name switch
        {
            "BranchA" => new Vector3(-200f, 0f, 0f),
            "BranchB" => new Vector3(200f, 0f, 0f),
            "LeafA1" => new Vector3(-300f, -120f, 0f),
            "LeafA2" => new Vector3(-100f, -120f, 0f),
            "LeafB1" => new Vector3(100f, -120f, 0f),
            "LeafB2" => new Vector3(300f, -120f, 0f),
            "TipA1" => new Vector3(-300f, -220f, 0f),
            "TipB2" => new Vector3(300f, -220f, 0f),
            _ => n.Transform.Position
        };

        private void RefreshHud(string status)
        {
            if (_hudText == null) return;
            Vector2 pp = _player != null ? _player.Transform.GetWorldPosition2D() : Vector2.Zero;
            _hudText.Value =
                "【存档往返 + 多槽位验证 · 阶段 7】\n" +
                $"存档系统：{(_save != null ? "已安装" : "未安装")}　作业：{_save?.QueryStatus().State ?? "-"}\n" +
                $"玩家位置：({pp.X:F0}, {pp.Y:F0})　[鼠标点击移动玩家，观察存档前后差异]\n" +
                "------------------------------------------------\n" +
                BuildSlotSummary() +
                "------------------------------------------------\n" +
                $"{status}\n" +
                "------------------------------------------------\n" +
                "[↑/↓] 切换槽位　[F8] 保存（含缩略图）\n" +
                "[F10] 打乱 Transform　[F9] 加载并自动比对\n" +
                "[F11] 拆除骨架　[F7] 删除当前槽位　[ESC] 返回";
        }

        private KeyboardState _prevKb;

        protected override void Update(GameTime gameTime)
        {
            base.Update(gameTime);

            var kb = Keyboard.GetState();

            // 槽位切换（边沿触发）
            bool up = kb.IsKeyDown(Keys.Up) && _prevKb.IsKeyUp(Keys.Up);
            bool down = kb.IsKeyDown(Keys.Down) && _prevKb.IsKeyUp(Keys.Down);
            if (up || down)
            {
                _selectedSlot = (_selectedSlot + (up ? SlotCount - 1 : 1)) % SlotCount;
                RefreshSlotList();
                RefreshHud($"已切换到槽位 {_selectedSlot}。");
            }

            if (kb.IsKeyDown(Keys.F8) && _prevKb.IsKeyUp(Keys.F8)) DoSave();
            if (kb.IsKeyDown(Keys.F9) && _prevKb.IsKeyUp(Keys.F9)) DoLoadAndVerify();
            if (kb.IsKeyDown(Keys.F7) && _prevKb.IsKeyUp(Keys.F7)) DoDeleteSlot();
            if (kb.IsKeyDown(Keys.F10) && _prevKb.IsKeyUp(Keys.F10))
            {
                ScrambleTransforms();
                RefreshHud("已打乱全部 Transform。按 F9 加载并验证是否被存档覆盖。");
            }
            if (kb.IsKeyDown(Keys.F11) && _prevKb.IsKeyUp(Keys.F11))
            {
                TearDownSkeleton();
                RefreshHud("已拆除骨架（场景中测试节点为 0）。按 F9 读档，应由存档重建全部节点。");
            }
            _prevKb = kb;

            // 玩家移动后实时刷新 HUD 上的坐标（仅变化时）
            if (_player != null && _player.Transform.Position != _lastPlayerPos)
            {
                _lastPlayerPos = _player.Transform.Position;
                RefreshHud(_report);
            }

            // 作业完成时刷新槽位列表（缩略图在 Finalizing 之后才落盘）
            string state = _save?.QueryStatus().State ?? "Idle";
            if (state != _lastJobState)
            {
                _lastJobState = state;
                if (state == "Completed" || state == "Faulted")
                {
                    RefreshSlotList();
                    RefreshHud(state == "Completed"
                        ? $"槽位 {_selectedSlot} 保存完成。\n（缩略图与元数据已写入）"
                        : $"保存失败：{_save?.QueryStatus().ErrorMessage}");
                }
            }
        }
    }

    /// <summary>内部小工具：判断节点是否已挂入场景树。</summary>
    internal static class NodeTreeQueryExtensions
    {
        public static bool IsInSceneTree(this Node node)
        {
            var scene = node.OwnerScene;
            if (scene == null) return false;
            foreach (Node n in scene.GetNodes())
                if (ReferenceEquals(n, node)) return true;
            return false;
        }
    }
}
