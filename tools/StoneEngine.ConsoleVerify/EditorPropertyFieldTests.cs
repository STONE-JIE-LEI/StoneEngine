using System.Globalization;
using System.Linq;
using StoneEngine.Core;
using StoneEngine.Editor.Gui;
using StoneEngine.Editor.SceneViewport;
using StoneEngine.Editor.UI.PropertyEditors;
using StoneEngine.GUI;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Lighting;
using StoneEngine.Rendering.PostProcessing;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Script;
using StoneEngine.Skeletal;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;

namespace StoneEngine.ConsoleVerify
{
    /// <summary>
    /// 编辑器通用属性字段的纯逻辑回归：值转换、协调器状态机、Binding 快照/提交策略、Drawer 分发优先级。
    /// 不启动 ImGui；依赖真实帧手势的检查另放在 EditorApp.PropertyFieldsSelfCheck.cs。
    /// </summary>
    internal static class EditorPropertyFieldTests
    {
        public delegate void CheckFn(bool condition, string label, string detail = "");

        private enum SampleMode
        {
            Alpha = 1,
            Beta = 2,
        }

        public static void Run(CheckFn check)
        {
            int failed = 0;
            void C(bool condition, string label, string detail = "")
            {
                check(condition, label, detail);
                if (!condition) failed++;
            }

            RunConverters(C);
            RunCoordinator(C);
            RunRegistryAndState(C);
            RunBindingContracts(C);
            RunScriptBinding(C);
            RunPpefBinding(C);
            RunGuiNodeBinding(C);
            RunInspectorEnhancements(C);
            RunSelectionOrdering(C);
            RunRotatedNodeBounds(C);

            Console.WriteLine(failed == 0
                ? "EDITOR_PROPERTY_FIELDS_ALL_PASS"
                : $"EDITOR_PROPERTY_FIELDS_FAILED={failed}");
        }

        private static void RunConverters(CheckFn c)
        {
            c(PropertyValueConverter.ToIntBound(double.MaxValue, -1) == int.MaxValue,
                "PF-CONV-01 ToIntBound(double.MaxValue) clamps to int.MaxValue (no int.MinValue overflow)");
            c(PropertyValueConverter.ToIntBound(double.MinValue, -1) == int.MinValue,
                "PF-CONV-02 ToIntBound(double.MinValue) clamps to int.MinValue");
            c(PropertyValueConverter.ToIntBound(double.PositiveInfinity, -1) == int.MaxValue
              && PropertyValueConverter.ToIntBound(double.NegativeInfinity, -1) == int.MinValue,
                "PF-CONV-03 infinities clamp safely");
            c(PropertyValueConverter.ToIntBound(double.NaN, -7) == -7,
                "PF-CONV-04 NaN uses fallback");
            c(PropertyValueConverter.ToIntBound(42.6, 0) == 43
              && PropertyValueConverter.ToIntBound(-3.2, 0) == -3,
                "PF-CONV-05 finite bounds round to nearest integer");

            CultureInfo oldCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                bool parsed = PropertyValueConverter.TryParseDouble("1.5", out double parsedDouble);
                bool formatted = PropertyValueConverter.FormatInvariant(1.5f) == "1.5"
                                 && PropertyValueConverter.FormatInvariant(2.25) == "2.25";
                c(parsed && Math.Abs(parsedDouble - 1.5) < 1e-9 && formatted,
                    "PF-CONV-06 numeric string conversion is culture-invariant (fr-FR decimal comma)");
                c(PropertyValueConverter.TryParseFloat("-0.25", out float pf) && Math.Abs(pf + 0.25f) < 1e-6
                  && PropertyValueConverter.TryParseInt("42", out int pi) && pi == 42
                  && PropertyValueConverter.TryParseLong("-9007199254740993", out long pl) && pl == -9007199254740993L,
                    "PF-CONV-07 invariant int/long/float parsing");
            }
            finally
            {
                CultureInfo.CurrentCulture = oldCulture;
            }

            c(PropertyValueConverter.TryParseBool("true", out bool tb) && tb
              && PropertyValueConverter.TryParseBool("1", out bool ob) && ob
              && PropertyValueConverter.TryParseBool("否", out bool fb) && !fb
              && !PropertyValueConverter.TryParseBool("maybe", out _),
                "PF-CONV-08 bool parsing accepts schema and UI spellings, rejects garbage");
            c(PropertyValueConverter.FormatToString(true, typeof(bool)) == "true"
              && PropertyValueConverter.FormatToString(1.5f, typeof(float)) == "1.5"
              && PropertyValueConverter.FormatToString(SampleMode.Beta, typeof(SampleMode)) == "Beta",
                "PF-CONV-09 schema string formatting keeps stored bool/float/enum conventions");
            c(PropertyValueConverter.TryParseFromString("Beta", typeof(SampleMode), out object? parsedEnum)
              && parsedEnum is SampleMode.Beta,
                "PF-CONV-10 enum string round-trip by name");

            var color = new XnaColor(10, 20, 30, 40);
            string hex = PropertyValueConverter.ColorToHexRgba(color);
            bool colorParsed = PropertyValueConverter.TryColorFromHexRgba(hex, out XnaColor colorBack);
            c(hex == "#0A141E28" && colorParsed && colorBack == color,
                "PF-CONV-11 RGBA hex is #RRGGBBAA and round-trips", hex);
            c(PropertyValueConverter.TryColorFromHexRgba("#0A141E", out XnaColor noAlpha)
              && noAlpha.A == 255 && noAlpha.R == 10 && noAlpha.G == 20 && noAlpha.B == 30,
                "PF-CONV-12 #RRGGBB defaults alpha to 255");
            c(!PropertyValueConverter.TryColorFromHexRgba("#xyz", out _)
              && !PropertyValueConverter.TryColorFromHexRgba("12345", out _),
                "PF-CONV-13 malformed hex rejected");

            string legacy = PropertyValueConverter.ColorToHexLegacyAarrggbb(color);
            c(legacy == "#280A141E"
              && PropertyValueConverter.TryColorFromHexLegacyAarrggbb(legacy, out XnaColor legacyBack)
              && legacyBack == color,
                "PF-CONV-14 legacy AARRGGBB has its own explicit converter and round-trips", legacy);

            System.Numerics.Vector4 v4 = PropertyValueConverter.ColorToVector4(color);
            XnaColor fromV4 = PropertyValueConverter.Vector4ToColor(v4);
            c(fromV4 == color && v4 == new System.Numerics.Vector4(10 / 255f, 20 / 255f, 30 / 255f, 40 / 255f),
                "PF-CONV-15 XNA Color ↔ Vector4 round-trip");

            var v2 = new XnaVector2(1.25f, -2.5f);
            var v3 = new XnaVector3(1.25f, -2.5f, 3.75f);
            var n2 = PropertyValueConverter.XnaVector2ToNumerics(v2);
            var n3 = PropertyValueConverter.XnaVector3ToNumerics(v3);
            c(n2.X == 1.25f && n2.Y == -2.5f
              && n3.X == 1.25f && n3.Y == -2.5f && n3.Z == 3.75f
              && PropertyValueConverter.NumericsToXnaVector3(n3) == v3
              && PropertyValueConverter.NumericsToXnaVector2(n2) == v2,
                "PF-CONV-16 vector component order preserved X/Y/Z");

            var rect = new XnaRectangle(11, 22, 333, 444);
            var comps = PropertyValueConverter.RectangleToComponents(rect);
            var rectBack = PropertyValueConverter.RectangleFromComponents(comps.X, comps.Y, comps.Width, comps.Height);
            c(comps.X == 11 && comps.Y == 22 && comps.Width == 333 && comps.Height == 444
              && rectBack == rect,
                "PF-CONV-17 Rectangle order is X,Y,Width,Height (4th component = Height)");

            var size = new Size2(640, 360);
            var sizeF = new Size2F(1.5f, 2.5f);
            c(PropertyValueConverter.Size2ToComponents(size) == (640, 360)
              && PropertyValueConverter.Size2FromComponents(640, 360) == size
              && PropertyValueConverter.Size2FToComponents(sizeF) == (1.5f, 2.5f)
              && PropertyValueConverter.Size2FFromComponents(1.5f, 2.5f) == sizeF,
                "PF-CONV-18 Size2/Size2F width/height order preserved");

            c(PropertyValueConverter.FormatReadOnly(true, typeof(bool)) == "是"
              && PropertyValueConverter.FormatReadOnly("", typeof(string)) == "（空）"
              && PropertyValueConverter.FormatReadOnlyEngineSettings(true, typeof(bool)) == "true"
              && PropertyValueConverter.FormatReadOnlyEngineSettings("", typeof(string)) == "",
                "PF-CONV-19 readonly formatting keeps Inspector/EngineSettings legacy wording");
        }

        // ==================== Coordinator 状态机（假 Binding，不依赖 ImGui） ====================

        private class FakeBinding : PropertyBindingBase
        {
            private object? _value;
            public FakeBinding(FieldCommitPolicy policy, object? initial)
            {
                CommitPolicy = policy;
                _value = initial;
                Descriptor = new PropertyFieldDescriptor
                {
                    Key = "FakeField",
                    Label = "Fake Field",
                    ValueType = typeof(int),
                    Kind = PropertyFieldKind.Int,
                };
            }

            public override PropertyFieldDescriptor Descriptor { get; }
            public override string StateTargetKey => "fake-target";
            public long Revision;
            public int PreviewCount, ExecuteCount, PushCount, NotifyCount;
            public readonly List<object?> ExecutedBefore = new();
            public readonly List<object?> ExecutedAfter = new();
            public readonly List<object?> PushedBefore = new();
            public readonly List<object?> PushedAfter = new();
            public readonly List<string> Labels = new();

            public override object? GetValue() => _value;
            public override long GetRevision() => Revision;
            public override void ApplyPreview(object? value) { _value = value; PreviewCount++; }

            public override void ExecuteCommitted(object? before, object? after, string label)
            {
                ExecutedBefore.Add(before);
                ExecutedAfter.Add(after);
                Labels.Add(label);
                _value = after;
                ExecuteCount++;
            }

            public override void PushAppliedCommit(object? before, object? after, string label)
            {
                PushedBefore.Add(before);
                PushedAfter.Add(after);
                Labels.Add(label);
                PushCount++;
            }

            public override void NotifyDirty() => NotifyCount++;
        }

        private sealed class BracketFakeBinding : FakeBinding, IGestureBracketBinding
        {
            public BracketFakeBinding(FieldCommitPolicy policy, object? initial) : base(policy, initial) { }
            public int BeginCount, EndCount;
            public bool LastEndCommit;
            public void BeginGesture() => BeginCount++;
            public void EndGesture(bool commit) { EndCount++; LastEndCommit = commit; }
        }

        private static PropertyFieldResult Preview(object? value) => PropertyFieldResult.Preview(value);
        private static PropertyFieldResult Commit(object? value) => PropertyFieldResult.Commit(value);
        private static PropertyFieldResult End() => PropertyFieldResult.EndGesture();

        private static void RunCoordinator(CheckFn c)
        {
            // ExecuteImmediate：每次变化立即 Execute，不调用 Preview/Push。
            {
                var binding = new FakeBinding(FieldCommitPolicy.ExecuteImmediate, 0);
                var coord = new PropertyEditCoordinator();
                for (int i = 1; i <= 10; i++)
                {
                    object? before = binding.GetValue();
                    coord.Apply("exec", binding, before, Preview(i));
                }
                c(binding.ExecuteCount == 10 && binding.PreviewCount == 0 && binding.PushCount == 0,
                    "PF-COORD-01 ExecuteImmediate commits each change immediately (10 changes = 10 commands)",
                    $"exec={binding.ExecuteCount} preview={binding.PreviewCount} push={binding.PushCount}");
                c(binding.ExecutedBefore.Count == 10 && Equals(binding.ExecutedBefore[0], 0)
                  && Equals(binding.ExecutedAfter[9], 10)
                  && binding.Labels[0] == "Fake Field",
                    "PF-COORD-02 ExecuteImmediate uses per-frame beforeFrame as old value");
            }

            // PreviewThenPush：连续 10 次 Preview + 松手帧（控件返回 false）→ 只补 1 条撤销，old=手势前值。
            {
                var binding = new FakeBinding(FieldCommitPolicy.PreviewThenPush, 0);
                var coord = new PropertyEditCoordinator();
                for (int i = 1; i <= 10; i++)
                {
                    object? before = binding.GetValue();
                    coord.Apply("drag", binding, before, Preview(i));
                }
                object? endBefore = binding.GetValue();
                coord.Apply("drag", binding, endBefore, End());
                c(binding.PreviewCount == 10 && binding.PushCount == 1 && binding.ExecuteCount == 0,
                    "PF-COORD-03 PreviewThenPush drag: 10 previews + release => 1 PushAppliedCommit, 0 Execute",
                    $"preview={binding.PreviewCount} push={binding.PushCount} exec={binding.ExecuteCount}");
                c(binding.PushedBefore.Count == 1 && Equals(binding.PushedBefore[0], 0)
                  && Equals(binding.PushedAfter[0], 10),
                    "PF-COORD-04 PreviewThenPush baseline is gesture-start value (old=0, after=10)");
                c(coord.ActiveSessionCount == 0 && !coord.HasActiveSession("drag"),
                    "PF-COORD-05 PreviewThenPush clears active session after release");
            }

            // 松手帧同时返回 ValueChanged + GestureEnded（文本失焦常见）也必须只补 1 条。
            {
                var binding = new FakeBinding(FieldCommitPolicy.PreviewThenPush, 0);
                var coord = new PropertyEditCoordinator();
                coord.Apply("text", binding, binding.GetValue(), Preview(5));
                coord.Apply("text", binding, binding.GetValue(), new PropertyFieldResult(11, true, FieldEditPhase.Preview, true));
                c(binding.PushCount == 1 && Equals(binding.PushedBefore[0], 0) && Equals(binding.PushedAfter[0], 11),
                    "PF-COORD-06 value changed + GestureEnded same frame pushes once with final value",
                    $"push={binding.PushCount} before={binding.PushedBefore.FirstOrDefault()} after={binding.PushedAfter.FirstOrDefault()}");
            }

            // 离散 Commit（Checkbox/下拉）：无 Preview 直接一次 Commit → Preview 一次 + Push 一次。
            {
                var binding = new FakeBinding(FieldCommitPolicy.PreviewThenPush, false);
                var coord = new PropertyEditCoordinator();
                coord.Apply("check", binding, binding.GetValue(), Commit(true));
                c(binding.ExecuteCount == 0 && binding.PreviewCount == 1 && binding.PushCount == 1
                  && Equals(binding.PushedBefore[0], false) && Equals(binding.PushedAfter[0], true),
                    "PF-COORD-07 discrete Commit: ApplyPreview then one Push (old=false, after=true)",
                    $"preview={binding.PreviewCount} push={binding.PushCount}");
            }

            // 拖回原值：不得生成空撤销。
            {
                var binding = new FakeBinding(FieldCommitPolicy.PreviewThenPush, 3);
                var coord = new PropertyEditCoordinator();
                coord.Apply("cancelback", binding, binding.GetValue(), Preview(7));
                coord.Apply("cancelback", binding, binding.GetValue(), Preview(3));
                coord.Apply("cancelback", binding, binding.GetValue(), End());
                c(binding.PushCount == 0 && binding.PreviewCount == 2,
                    "PF-COORD-08 gesture returning to baseline creates no empty undo", $"push={binding.PushCount}");
            }

            // DraftOnly：只 Preview + NotifyDirty，从不 Execute/Push。
            {
                var binding = new FakeBinding(FieldCommitPolicy.DraftOnly, 0);
                var coord = new PropertyEditCoordinator();
                for (int i = 1; i <= 10; i++)
                    coord.Apply("draft", binding, binding.GetValue(), Preview(i));
                c(binding.PreviewCount == 10 && binding.NotifyCount == 10
                  && binding.ExecuteCount == 0 && binding.PushCount == 0,
                    "PF-COORD-09 DraftOnly previews and notifies dirty without undo commands",
                    $"preview={binding.PreviewCount} dirty={binding.NotifyCount}");
            }

            // 括号型 Binding：Begin/End 各一次，不额外 PushAppliedCommit。
            {
                var binding = new BracketFakeBinding(FieldCommitPolicy.PreviewThenPush, 0);
                var coord = new PropertyEditCoordinator();
                for (int i = 1; i <= 3; i++)
                    coord.Apply("bracket", binding, binding.GetValue(), Preview(i));
                coord.Apply("bracket", binding, binding.GetValue(), End());
                c(binding.BeginCount == 1 && binding.EndCount == 1 && binding.LastEndCommit
                  && binding.PushCount == 0 && binding.ExecuteCount == 0,
                    "PF-COORD-10 IGestureBracketBinding uses Begin/EndGesture once and does not PushAppliedCommit",
                    $"begin={binding.BeginCount} end={binding.EndCount} push={binding.PushCount}");
            }

            // Cancel：括号型 EndGesture(false)；普通 Binding 恢复基准；不产生撤销。
            {
                var bracket = new BracketFakeBinding(FieldCommitPolicy.PreviewThenPush, 0);
                var coord = new PropertyEditCoordinator();
                coord.Apply("brc", bracket, bracket.GetValue(), Preview(4));
                coord.Apply("brc", bracket, bracket.GetValue(), new PropertyFieldResult(null, false, FieldEditPhase.Cancel, false));
                c(bracket.EndCount == 1 && !bracket.LastEndCommit && bracket.PushCount == 0,
                    "PF-COORD-11 Cancel ends bracket gesture with commit=false");

                var plain = new FakeBinding(FieldCommitPolicy.PreviewThenPush, 0);
                var coord2 = new PropertyEditCoordinator();
                coord2.Apply("pc", plain, plain.GetValue(), Preview(4));
                coord2.Apply("pc", plain, plain.GetValue(), new PropertyFieldResult(null, false, FieldEditPhase.Cancel, false));
                c(plain.PushCount == 0 && plain.PreviewCount == 2 && Equals(plain.GetValue(), 0),
                    "PF-COORD-12 Cancel restores baseline on plain PreviewThenPush binding without undo");
            }

            // 外部版本变化：丢弃旧手势基准，松手帧不会再 push 旧值。
            {
                var binding = new FakeBinding(FieldCommitPolicy.PreviewThenPush, 0);
                var coord = new PropertyEditCoordinator();
                coord.Apply("rev", binding, binding.GetValue(), Preview(5));
                binding.Revision = 9;
                coord.Prepare("rev", binding.GetRevision(), binding);
                coord.Apply("rev", binding, binding.GetValue(), End());
                c(binding.PushCount == 0 && coord.ActiveSessionCount == 0,
                    "PF-COORD-13 revision change discards old preview session before commit", $"push={binding.PushCount}");
            }
        }

        // ==================== Registry 优先级 / 兜底 / 状态分桶 ====================

        private class DummyDrawer : IPropertyFieldDrawer
        {
            public DummyDrawer(string key) { Key = key; }
            public string Key { get; }
            public bool CanDraw(PropertyFieldDescriptor descriptor) => true;
            public PropertyFieldResult Draw(in PropertyFieldContext context) => PropertyFieldResult.Unchanged;
        }

        private sealed class DummyValue
        {
            public int X;
        }

        private static PropertyFieldDescriptor Desc(
            PropertyFieldKind kind, Type? valueType = null, string key = "F", string? customKey = null)
            => new()
            {
                Key = key,
                Label = key,
                ValueType = valueType ?? typeof(float),
                Kind = kind,
                CustomDrawerKey = customKey,
            };

        private static void RunRegistryAndState(CheckFn c)
        {
            var registry = PropertyDrawerRegistry.CreateDefault();
            c(registry.ResolveKey(Desc(PropertyFieldKind.Float)) == "builtin.float"
              && registry.ResolveKey(Desc(PropertyFieldKind.Int)) == "builtin.int"
              && registry.ResolveKey(Desc(PropertyFieldKind.Bool)) == "builtin.bool"
              && registry.ResolveKey(Desc(PropertyFieldKind.Asset, typeof(string))) == "builtin.asset"
              && registry.ResolveKey(Desc(PropertyFieldKind.Color, typeof(Microsoft.Xna.Framework.Color))) == "builtin.color"
              && registry.ResolveKey(Desc(PropertyFieldKind.Vector2, typeof(Microsoft.Xna.Framework.Vector2))) == "builtin.vector2"
              && registry.ResolveKey(Desc(PropertyFieldKind.Sequence, typeof(List<XnaVector2>))) == "builtin.sequence"
              && registry.ResolveKey(Desc(PropertyFieldKind.Nested, typeof(SampleNested))) == "builtin.nested"
              && registry.ResolveKey(Desc(PropertyFieldKind.Custom, typeof(RenderLayer), customKey: "custom.renderlayer")) == "custom.renderlayer"
              && registry.ResolveKey(Desc(PropertyFieldKind.Custom, typeof(Microsoft.Xna.Framework.Quaternion), customKey: "custom.quaternion")) == "custom.quaternion",
                "PF-REG-01 built-ins resolve by Kind");

            c(registry.ResolveKey(Desc(PropertyFieldKind.Custom, typeof(DummyValue))) == "builtin.fallback",
                "PF-REG-02 unregistered Custom falls back to ReadOnlyFallbackDrawer");

            registry.RegisterForType(typeof(DummyValue), new DummyDrawer("type.dummy"));
            c(registry.ResolveKey(Desc(PropertyFieldKind.Custom, typeof(DummyValue))) == "type.dummy",
                "PF-REG-03 exact ValueType registration wins over fallback");
            c(registry.ResolveKey(Desc(PropertyFieldKind.Float, typeof(DummyValue))) == "type.dummy",
                "PF-REG-04 exact ValueType beats Kind mapping (type priority)");
            registry.Register(new DummyDrawer("custom.explicit"));
            c(registry.ResolveKey(Desc(PropertyFieldKind.Float, typeof(DummyValue), customKey: "custom.explicit")) == "custom.explicit",
                "PF-REG-05 CustomDrawerKey wins over exact ValueType and Kind");
            c(registry.ResolveKey(Desc(PropertyFieldKind.Float)) == "builtin.float",
                "PF-REG-06 missing CustomDrawerKey/type mapping continues to Kind mapping");
            c(registry.ResolveKey(Desc(PropertyFieldKind.Float, typeof(float), customKey: "missing.key")) == "builtin.float",
                "PF-REG-07 unregistered CustomDrawerKey logs once and falls through to Kind");
            c(registry.Unregister("type.dummy") && registry.Unregister("custom.explicit"),
                "PF-REG-08 Unregister removes key and linked type registrations");
            c(registry.ResolveKey(Desc(PropertyFieldKind.Custom, typeof(DummyValue))) == "builtin.fallback",
                "PF-REG-09 after Unregister the type falls back");
            registry.RegisterForType(typeof(DummyValue), new DummyDrawer("type.dummy2"));
            registry.ResetToBuiltIns();
            c(registry.ResolveKey(Desc(PropertyFieldKind.Custom, typeof(DummyValue))) == "builtin.fallback"
              && registry.ResolveKey(Desc(PropertyFieldKind.Float)) == "builtin.float",
                "PF-REG-10 ResetToBuiltIns removes custom type/key registrations and restores built-ins");

            var states = new FieldStateStore();
            IFieldTransientState a1 = states.Get("Inspector", "node-A", "Speed", 0);
            IFieldTransientState a2 = states.Get("Inspector", "node-A", "Speed", 0);
            IFieldTransientState b = states.Get("Inspector", "node-B", "Speed", 0);
            a1.Set("buffer", "1.5");
            c(ReferenceEquals(a1, a2) && !ReferenceEquals(a1, b) && b.TryGet<string>("buffer", out _) == false,
                "PF-STATE-01 transient state is bucketed by scope+target+field (no cross-target leak)");
            IFieldTransientState aRev = states.Get("Inspector", "node-A", "Speed", 7);
            c(!ReferenceEquals(a1, aRev) && !aRev.TryGet<string>("buffer", out _),
                "PF-STATE-02 revision bump drops old text drafts for that target");
            IFieldTransientState otherScope = states.Get("EngineSettings", "node-A", "Speed", 0);
            c(!ReferenceEquals(aRev, otherScope) && states.TargetBucketCount == 3,
                "PF-STATE-03 scope participates in bucketing");
            states.ClearScope("Inspector");
            c(states.TargetBucketCount == 1
              && !ReferenceEquals(states.Get("Inspector", "node-A", "Speed", 0), aRev),
                "PF-STATE-04 ClearScope drops only Inspector buckets");

            c(PropertyValueConverter.ValuesEqual(new List<int> { 1, 2, 3 }, new List<int> { 1, 2, 3 })
              && !PropertyValueConverter.ValuesEqual(new List<int> { 1, 2 }, new List<int> { 1, 3 })
              && !PropertyValueConverter.ValuesEqual(new int[] { 1, 2 }, new List<int> { 1, 2, 3 })
              && PropertyValueConverter.ValuesEqual(null, null)
              && !PropertyValueConverter.ValuesEqual(null, 0),
                "PF-STATE-05 ValuesEqual compares list/array content recursively, not references");
        }

        // ==================== Binding 契约：快照隔离、CanBind 范围、Inspector/EngineSettings 样式映射 ====================

        [Flags]
        private enum SampleFlags
        {
            None = 0,
            A = 1,
            B = 2,
        }

        private enum SampleEnum
        {
            First,
            Second,
        }

        private sealed class SampleNested
        {
            [SceneProperty(Label = "Value")]
            public float Value { get; set; }
        }

        private sealed class SampleComponent
        {
            [SceneProperty(Label = "Speed", Min = 0, Max = 10, Step = 0.25)]
            public float Speed { get; set; }

            [SceneProperty(Label = "Count")]
            public int Count { get; set; }

            [SceneProperty(Label = "Precision")]
            public double Precision { get; set; }

            [SceneProperty(Label = "Name")]
            public string Name { get; set; } = string.Empty;

            [SceneProperty(Label = "Texture", AssetType = ScenePropertyAssetType.Texture)]
            public string Texture { get; set; } = string.Empty;

            [SceneProperty(Label = "TileMap", AssetType = ScenePropertyAssetType.TileMap)]
            public string TileMap { get; set; } = string.Empty;

            [SceneProperty(Label = "Offsets")]
            public List<XnaVector2> Offsets { get; set; } = new();

            [SceneProperty(Label = "Nested")]
            public SampleNested? Nested { get; set; }

            [SceneProperty(Label = "Position")]
            public XnaVector3 Position { get; set; }

            [SceneProperty(Label = "Scale")]
            public XnaVector3 Scale { get; set; }

            [SceneProperty(Label = "Tint")]
            public XnaColor Tint { get; set; }

            [SceneProperty(Label = "Rect")]
            public XnaRectangle Rect { get; set; }

            [SceneProperty(Label = "Mode")]
            public SampleEnum Mode { get; set; }

            [SceneProperty(Label = "Flags")]
            public SampleFlags Flags { get; set; }

            [SceneProperty(Label = "Rotation")]
            public Microsoft.Xna.Framework.Quaternion Rotation { get; set; }

            [SceneProperty(Label = "Layer")]
            public RenderLayer Layer { get; set; } = RenderLayer.Default;
        }

        private sealed class ListHolderBinding : PropertyBindingBase
        {
            public override PropertyFieldDescriptor Descriptor => new()
            {
                Key = "Items",
                Label = "Items",
                ValueType = typeof(List<int>),
                Kind = PropertyFieldKind.Sequence,
            };
            public List<int> Items { get; }
            public ListHolderBinding(List<int> items) { Items = items; }
            public override object? GetValue() => Items;
            public override void ApplyPreview(object? value) { }
            public override void ExecuteCommitted(object? before, object? after, string label) { }
            public override void PushAppliedCommit(object? before, object? after, string label) { }
        }

        private static void RunBindingContracts(CheckFn c)
        {
            // 快照隔离：base 必须深拷贝 List，后续就地修改不能改变旧快照。
            var original = new List<int> { 1, 2, 3 };
            var holder = new ListHolderBinding(original);
            object? snapshot = holder.SnapshotValue(original);
            original.Add(4);
            c(snapshot is List<int> snap && snap.Count == 3 && snap[2] == 3
              && !ReferenceEquals(snapshot, original),
                "PF-BIND-01 PropertyBindingBase.SnapshotValue deep-copies mutable lists");
            c(holder.ValuesEqual(snapshot, new List<int> { 1, 2, 3 })
              && !holder.ValuesEqual(snapshot, original),
                "PF-BIND-02 ValuesEqual distinguishes content-equal clone from mutated original");

            var props = ScenePropertyReflection.GetProperties(typeof(SampleComponent))
                .ToDictionary(p => p.Name, StringComparer.Ordinal);
            c(ScenePropertyBinding.CanBind(props["Speed"], false)
              && ScenePropertyBinding.CanBind(props["Count"], false)
              && ScenePropertyBinding.CanBind(props["Precision"], false)
              && ScenePropertyBinding.CanBind(props["Name"], false)
              && ScenePropertyBinding.CanBind(props["Tint"], false)
              && ScenePropertyBinding.CanBind(props["Rect"], false)
              && ScenePropertyBinding.CanBind(props["Mode"], false)
              && ScenePropertyBinding.CanBind(props["Flags"], false)
              && ScenePropertyBinding.CanBind(props["Position"], false),
                "PF-BIND-03 CanBind accepts scalar/enum/flags/color/vector/size/rectangle");
            c(ScenePropertyBinding.CanBind(props["Texture"], false)
              && ScenePropertyBinding.CanBind(props["TileMap"], false)
              && ScenePropertyBinding.CanBind(props["Offsets"], false)
              && ScenePropertyBinding.CanBind(props["Nested"], false)
              && ScenePropertyBinding.CanBind(props["Rotation"], false)
              && ScenePropertyBinding.CanBind(props["Layer"], false),
                "PF-BIND-04 assets, sequences, nested objects, Quaternion and RenderLayer all bind through the shared host");
            c(ScenePropertyBinding.CanBind(props["Texture"], true)
              && ScenePropertyBinding.CanBind(props["Offsets"], true)
              && ScenePropertyBinding.CanBind(props["Nested"], true),
                "PF-BIND-05 any locked/read-only property can use the read-only chrome path");

            PropertyFieldOptions speedOpts = ScenePropertyBinding.BuildOptions(props["Speed"], "TestComponent", false);
            PropertyFieldOptions precisionOpts = ScenePropertyBinding.BuildOptions(props["Precision"], "TestComponent", false);
            c(speedOpts.RowStyle == FieldRowStyle.InspectorStacked
              && speedOpts.NumericMode == NumericFieldMode.Drag
              && Math.Abs((speedOpts.FallbackStep ?? 0) - 0.1) < 1e-9
              && speedOpts.FormatOverride == "%.3f"
              && speedOpts.ExplicitControlWidth == null,
                "PF-BIND-06 Inspector float keeps Drag + %.3f + fallback 0.1 and default item width");
            c(precisionOpts.NumericMode == NumericFieldMode.Input
              && precisionOpts.FormatOverride == "%.6f"
              && Math.Abs((precisionOpts.FallbackStep ?? 0) - 0.01) < 1e-9,
                "PF-BIND-07 Inspector double keeps InputDouble + %.6f + fallback 0.01");

            PropertyFieldOptions posOpts = ScenePropertyBinding.BuildOptions(props["Position"], "StoneEngine.Components.Transform", false);
            PropertyFieldOptions scaleOpts = ScenePropertyBinding.BuildOptions(props["Scale"], "StoneEngine.Components.Transform", false);
            PropertyFieldOptions otherPosOpts = ScenePropertyBinding.BuildOptions(props["Position"], "OtherComponent", false);
            c(posOpts.LockedVectorComponents != null
              && posOpts.LockedVectorComponents.TryGetValue(2, out float posZ) && posZ == 0f
              && scaleOpts.LockedVectorComponents != null
              && scaleOpts.LockedVectorComponents.TryGetValue(2, out float scaleZ) && scaleZ == 1f
              && posOpts.VectorFormatOverride == "%.2f"
              && Math.Abs((posOpts.VectorStepOverride ?? 0) - 0.01) < 1e-9,
                "PF-BIND-08 Transform Position locks Z=0 with old drag speed/format");
            c(otherPosOpts.LockedVectorComponents == null,
                "PF-BIND-09 non-Transform Vector3 has no lock (no component-name branch inside VectorField)");

            PropertyFieldOptions textureOpts = ScenePropertyBinding.BuildOptions(props["Texture"], "Test", false);
            PropertyFieldOptions tileOpts = ScenePropertyBinding.BuildOptions(props["TileMap"], "Test", false);
            c(textureOpts.AllowEmptyAsset && !tileOpts.AllowEmptyAsset,
                "PF-BIND-10 asset empty option preserves TileMap-required / others-clearable rule");

            PropertyFieldOptions engineFloat = EngineSettingsBinding.BuildOptions(props["Speed"]);
            PropertyFieldOptions engineDouble = EngineSettingsBinding.BuildOptions(props["Precision"]);
            PropertyFieldOptions enginePos = EngineSettingsBinding.BuildOptions(props["Position"]);
            PropertyFieldOptions engineRect = EngineSettingsBinding.BuildOptions(props["Rect"]);
            c(engineFloat.RowStyle == FieldRowStyle.EngineSettingsRow
              && engineFloat.NumericMode == NumericFieldMode.Drag
              && engineFloat.ReadOnlyFormatter != null
              && engineDouble.NumericMode == NumericFieldMode.Input
              && enginePos.VectorLayout == VectorRowLayout.NativeDragN
              && Math.Abs((enginePos.VectorStepOverride ?? 0) - 0.1) < 1e-9
              && engineRect.VectorLayout == VectorRowLayout.BareStackedComponents,
                "PF-BIND-11 EngineSettings keeps row style, NativeDragN vectors (0.1), InputDouble and bare rectangle rows");
        }

        private sealed class SampleScriptFields
        {
            [ScriptField] public float Speed;
            [ScriptField] public int Count;
            [ScriptField] public bool Enabled;
            [ScriptField] public string Name = string.Empty;
            [ScriptField] public SampleEnum Mode;
            [ScriptField] public SampleFlags Flags;
            [ScriptField] public XnaVector2 Offset;
            [ScriptField] public XnaColor Tint;
            [ScriptField] public XnaVector3 Position;
        }

        private static void RunScriptBinding(CheckFn c)
        {
            var fields = typeof(SampleScriptFields).GetFields()
                .Where(f => f.GetCustomAttributes(typeof(ScriptFieldAttribute), false).Length > 0)
                .ToDictionary(f => f.Name, StringComparer.Ordinal);
            c(ScriptFieldBinding.IsSupported(fields["Speed"])
              && ScriptFieldBinding.IsSupported(fields["Count"])
              && ScriptFieldBinding.IsSupported(fields["Enabled"])
              && ScriptFieldBinding.IsSupported(fields["Name"])
              && ScriptFieldBinding.IsSupported(fields["Mode"])
              && ScriptFieldBinding.IsSupported(fields["Flags"])
              && ScriptFieldBinding.IsSupported(fields["Offset"]),
                "PF-SCRIPT-01 script field binding supports exactly the six legacy editable categories");
            c(!ScriptFieldBinding.IsSupported(fields["Tint"])
              && !ScriptFieldBinding.IsSupported(fields["Position"]),
                "PF-SCRIPT-02 Color/Vector3 script fields stay on the legacy unsupported message");

            PropertyFieldOptions floatOpts = ScriptFieldBinding.BuildOptions(fields["Speed"]);
            PropertyFieldOptions vectorOpts = ScriptFieldBinding.BuildOptions(fields["Offset"]);
            c(floatOpts.RowStyle == FieldRowStyle.InspectorStacked
              && !floatOpts.ShowClearButton
              && floatOpts.NumericStepOverride == 0.05
              && floatOpts.FormatOverride == "%.3f",
                "PF-SCRIPT-03 float keeps DragFloat step 0.05 and %.3f with no chrome clear button");
            c(vectorOpts.VectorLayout == VectorRowLayout.HalfRowPairs
              && vectorOpts.HalfRowFillWidth
              && vectorOpts.VectorStepOverride == 0.01
              && vectorOpts.VectorFormatOverride == "%.2f",
                "PF-SCRIPT-04 Vector2 keeps half-width pair layout and %.2f format");
        }

        private static void RunPpefBinding(CheckFn c)
        {
            var asset = new PpefAsset
            {
                Name = "Probe",
                Parameters = new[]
                {
                    new PpefParameter { Name = "Intensity", Type = PpefParameterType.Float, DefaultValue = 0.5f },
                    new PpefParameter { Name = "Count", Type = PpefParameterType.Int, DefaultValue = 2 },
                    new PpefParameter { Name = "Center", Type = PpefParameterType.Vector2, DefaultValue = new XnaVector2(0.25f, 0.75f) },
                    new PpefParameter { Name = "Tint", Type = PpefParameterType.Color, DefaultValue = new XnaColor(10, 20, 30, 40) },
                    new PpefParameter { Name = "Mask", Type = PpefParameterType.Texture, DefaultValue = "Textures/mask" },
                },
            };
            var effect = new PpefEffect(asset, "Effects/Probe");
            int dirty = 0;
            PpefParameter[] pars = asset.Parameters.ToArray();

            var floatBinding = new PpefParameterBinding(effect, pars[0], () => dirty++);
            PropertyFieldOptions floatOpts = PpefParameterBinding.BuildOptions(pars[0], 126f, 180f);
            c(floatBinding.CommitPolicy == FieldCommitPolicy.DraftOnly
              && floatBinding.Descriptor.Kind == PropertyFieldKind.Float
              && floatBinding.StateTargetKey == "Ppef/Effects/Probe"
              && floatOpts.RowStyle == FieldRowStyle.TableRowValueOnly
              && floatOpts.ExplicitControlWidth == 126f
              && floatOpts.NumericStepOverride == 0.01
              && Math.Abs((float)(floatBinding.GetValue() ?? -1f) - 0.5f) < 1e-6,
                "PF-PPEF-01 float parameter is DraftOnly, table value-only, width 126, step 0.01, and reads default");
            floatBinding.ApplyPreview(0.75f);
            c(dirty == 1 && Math.Abs((float)(effect.Values["Intensity"] ?? -1f) - 0.75f) < 1e-6,
                "PF-PPEF-02 ApplyPreview writes PpefEffect.SetParameter and marks Dirty via callback");

            PropertyFieldOptions vecOpts = PpefParameterBinding.BuildOptions(pars[2], 126f, 180f);
            c(vecOpts.VectorLayout == VectorRowLayout.NativeDragN
              && vecOpts.ExplicitControlWidth == 180f
              && vecOpts.VectorStepOverride == 0.01
              && vecOpts.VectorFormatOverride == "%.3f",
                "PF-PPEF-03 vectors keep single-row NativeDragN at complex width, step 0.01, %.3f");

            var colorBinding = new PpefParameterBinding(effect, pars[3], () => dirty++);
            var newColor = new XnaColor(1, 2, 3, 4);
            colorBinding.ApplyPreview(newColor);
            c(effect.Values["Tint"] is XnaColor stored && stored == newColor && dirty == 2,
                "PF-PPEF-04 color parameter writes coerced XnaColor and marks Dirty");

            PropertyFieldOptions texOpts = PpefParameterBinding.BuildOptions(pars[4], 126f, 180f);
            var texBinding = new PpefParameterBinding(effect, pars[4], () => dirty++);
            texBinding.ApplyPreview("Textures/other");
            c(texOpts.MaxLengthOverride == 256 && texOpts.ExplicitControlWidth == 180f
              && texOpts.RowStyle == FieldRowStyle.TableRowValueOnly
              && (effect.Values["Mask"] as string) == "Textures/other",
                "PF-PPEF-05 texture parameter keeps InputText width/max length and writes string");

            var intBinding = new PpefParameterBinding(effect, pars[1], () => dirty++);
            PropertyFieldOptions intOpts = PpefParameterBinding.BuildOptions(pars[1], 126f, 180f);
            c(intOpts.ExplicitControlWidth == null && intOpts.RowStyle == FieldRowStyle.TableRowValueOnly,
                "PF-PPEF-06 int parameter keeps legacy unspecified width in the value-only table");
            intBinding.ApplyPreview(7);
            c(Equals(effect.Values["Count"], 7) && dirty == 4,
                "PF-PPEF-07 int parameter writes through SetParameter");
        }

        private static void RunGuiNodeBinding(CheckFn c)
        {
            var session = new GuiEditSession();
            session.CreateNew(new GuiTreeAsset { Name = "PropertyFieldProbe" });
            GuiNodeData node = session.Root!;
            node.Text = "before";

            var textDesc = new PropertyFieldDescriptor
            {
                Key = "gui.text",
                Label = "文本",
                ValueType = typeof(string),
                Kind = PropertyFieldKind.String,
                MaxLength = 512,
            };
            var text = new GuiNodePropertyBinding<string>(
                session, textDesc, "Gui/probe/" + node.GetHashCode(),
                () => node.Text, v => node.Text = v, "修改 文本");
            var coord = new PropertyEditCoordinator();
            coord.Apply("gui-text", text, text.GetValue(), PropertyFieldResult.Preview("a"));
            coord.Apply("gui-text", text, text.GetValue(), PropertyFieldResult.Preview("ab"));
            c(node.Text == "ab" && session.Commands.UndoLabels.Count == 0,
                "PF-GUI-01 Preview writes the node live and does not push a command yet",
                $"text={node.Text} undo={session.Commands.UndoLabels.Count}");
            coord.Apply("gui-text", text, text.GetValue(), PropertyFieldResult.EndGesture());
            c(session.Commands.UndoLabels.Count == 1 && session.Commands.UndoLabels[0] == "修改 文本"
              && node.Text == "ab",
                "PF-GUI-02 GestureEnded pushes exactly one GuiValueCommand with the requested name");
            session.Commands.Undo();
            c(node.Text == "before", "PF-GUI-03 Undo restores the baseline text");
            session.Commands.Redo();
            c(node.Text == "ab", "PF-GUI-04 Redo reapplies the gesture result");

            bool flag = false;
            var boolDesc = new PropertyFieldDescriptor
            {
                Key = "gui.flag",
                Label = "启用",
                ValueType = typeof(bool),
                Kind = PropertyFieldKind.Bool,
            };
            var boolBinding = new GuiNodePropertyBinding<bool>(
                session, boolDesc, "Gui/probe/" + node.GetHashCode(),
                () => flag, v => flag = v, "修改 启用",
                commitPolicy: FieldCommitPolicy.ExecuteImmediate);
            int beforeBool = session.Commands.UndoLabels.Count;
            coord.Apply("gui-flag", boolBinding, boolBinding.GetValue(), PropertyFieldResult.Commit(true));
            c(flag && session.Commands.UndoLabels.Count == beforeBool + 1,
                "PF-GUI-05 bool helper commits immediately via Commands.Execute (old BoolField semantics)");
            session.Commands.Undo();
            c(!flag, "PF-GUI-06 bool Undo restores false");
            session.Commands.Redo();
            c(flag, "PF-GUI-07 bool Redo restores true");
        }

        private static void RunInspectorEnhancements(CheckFn c)
        {
            var groups = PropertyGroupRegistry.CreateDefault();

            ScenePropertyInfo[] directionalInfos = ScenePropertyReflection
                .GetProperties(typeof(DirectionalLight)).ToArray();
            var directionalPlan = groups.BuildPlan(directionalInfos, typeof(DirectionalLight),
                typeof(DirectionalLight).FullName!);
            PropertyGroupSection? directionalShadow = directionalPlan
                .Select(p => p.Group).FirstOrDefault(g => g?.Definition.Key == "shadow");
            string[] directionalShadowNames = directionalShadow?.Properties.Select(p => p.Name).ToArray()
                                              ?? Array.Empty<string>();
            c(directionalShadow != null && directionalShadow.Properties.Count == 4
              && new[] { "CastsShadow", "ShadowStrength", "ShadowDensity", "ShadowSoftness" }
                  .All(n => directionalShadowNames.Contains(n)),
                "PF-INSP-01 DirectionalLight registers one 阴影参数 panel with all four shadow properties",
                string.Join(",", directionalShadowNames));
            c(!directionalPlan.Any(p => p.Single != null && p.Single.Category == "阴影"),
                "PF-INSP-02 grouped shadow properties are removed from the flat list");

            ScenePropertyInfo[] pointInfos = ScenePropertyReflection
                .GetProperties(typeof(PointLight)).ToArray();
            var pointPlan = groups.BuildPlan(pointInfos, typeof(PointLight), typeof(PointLight).FullName!);
            PropertyGroupSection? pointShadow = pointPlan
                .Select(p => p.Group).FirstOrDefault(g => g?.Definition.Key == "shadow");
            c(pointShadow != null && pointShadow.Properties.Count == 4
              && pointShadow.Properties.Any(p => p.Name == "CastsShadow")
              && pointShadow.Properties.Single(p => p.Name == "CastsShadow").Label == "投射阴影",
                "PF-INSP-03 PointLight includes CastsShadow in the shared shadow panel",
                pointShadow == null ? "no group" : string.Join(",", pointShadow.Properties.Select(p => p.Name)));

            ScenePropertyInfo[] spriteInfos = ScenePropertyReflection.GetProperties(typeof(Sprite)).ToArray();
            var spritePlan = groups.BuildPlan(spriteInfos, typeof(Sprite), typeof(Sprite).FullName!);
            c(spritePlan.All(p => p.Group == null),
                "PF-INSP-04 unrelated components get no shadow panel");

            // 组件只有一个匹配属性时不成立面板（MinCount=2），仍按普通行绘制。
            var singleGroup = PropertyGroupDefinition.ByCategory("single", "单属性面板", "阴影");
            var singleRegistry = new PropertyGroupRegistry();
            singleRegistry.Register(singleGroup);
            var singlePlan = singleRegistry.BuildPlan(
                new[] { pointInfos.Single(p => p.Name == "ShadowStrength") },
                typeof(PointLight), typeof(PointLight).FullName!);
            c(singlePlan.Count == 1 && singlePlan[0].Group == null && singlePlan[0].Single?.Name == "ShadowStrength",
                "PF-INSP-05 groups below MinCount fall back to plain property rows");

            ScenePropertyInfo[] skeletonInfos = ScenePropertyReflection
                .GetProperties(typeof(SkeletonRenderer)).ToArray();
            ScenePropertyInfo materialShader = skeletonInfos.Single(p => p.Name == "MaterialShader");
            c(materialShader.AssetType == ScenePropertyAssetType.Shader,
                "PF-INSP-06 SkeletonRenderer.MaterialShader is declared as Shader asset");
            ScenePropertyInfo untyped = materialShader with { AssetType = ScenePropertyAssetType.None };
            c(AssetReferenceInference.Infer(null, typeof(SkeletonRenderer), untyped, string.Empty)
                == ScenePropertyAssetType.Shader,
                "PF-INSP-07 untyped *Shader property is inferred as a searchable asset dropdown");
            c(AssetReferenceInference.Infer(null, typeof(SkeletonRenderer),
                    skeletonInfos.Single(p => p.Name == "SkinName"), "default") == ScenePropertyAssetType.None,
                "PF-INSP-08 ordinary text (SkinName) stays a plain text field");

            var searchCandidate = new AssetCandidateItem("ui/MainMenu", "MainMenu.gui", "界面资产");
            c(AssetReferenceField.MatchesSearchFilter(searchCandidate, "menu")
              && AssetReferenceField.MatchesSearchFilter(searchCandidate, "MAIN")
              && AssetReferenceField.MatchesSearchFilter(searchCandidate, "界面")
              && !AssetReferenceField.MatchesSearchFilter(searchCandidate, "missing"),
                "PF-INSP-09 asset picker search matches display/stored/tooltip text");

            string cleanedLabel = ScenePropertyLabel.Clean("质量（千克）");
            string cleanedTooltip = ScenePropertyLabel.Tooltip("质量（千克）", "已有说明") ?? string.Empty;
            c(cleanedLabel == "质量" && cleanedTooltip.Contains("千克")
              && cleanedTooltip.Contains("已有说明"),
                "PF-INSP-10 inspector labels drop parenthetical descriptions and keep them in tooltip",
                $"{cleanedLabel} / {cleanedTooltip}");
            string dashLabel = ScenePropertyLabel.Clean("速度——越高越快");
            string dashTip = ScenePropertyLabel.Tooltip("速度——越高越快", null) ?? string.Empty;
            c(dashLabel == "速度" && dashTip.Contains("越高越快"),
                "PF-INSP-11 em-dash explanations move out of visible labels into tooltip",
                $"{dashLabel} / {dashTip}");
        }

        /// <summary>
        /// 2026-12-27：编辑器选择顺序只看「图层绘制顺序 → 对象 Order」；与层级父子/兄弟/场景顺序无关。
        /// 纯键比较在这里钉住；真实 ScenePicker.PickAll + 选择穿透状态机在 Editor SelfCheck 中验证。
        /// </summary>
        private static void RunSelectionOrdering(CheckFn c)
        {
            Guid gA = Guid.Parse("11111111-1111-1111-1111-111111111111");
            Guid gB = Guid.Parse("22222222-2222-2222-2222-222222222222");

            // Descending = high layer first. Background layer (0) Order 500 must still lose to Default (50) Order 2.
            int descLayer = ScenePicker.CompareSelectionKeys(0, 500, "A", gA, 50, 2, "B", gB,
                SelectionOrderDirection.Descending);
            int ascLayer = ScenePicker.CompareSelectionKeys(0, 500, "A", gA, 50, 2, "B", gB,
                SelectionOrderDirection.Ascending);
            c(descLayer > 0 && ascLayer < 0,
                "PF-PICK-01 layer draw order dominates object Order; desc=high layer first, asc=low layer first",
                $"desc={descLayer} asc={ascLayer}");

            int descObject = ScenePicker.CompareSelectionKeys(50, 7, "A", gA, 50, 3, "B", gB,
                SelectionOrderDirection.Descending);
            int ascObject = ScenePicker.CompareSelectionKeys(50, 7, "A", gA, 50, 3, "B", gB,
                SelectionOrderDirection.Ascending);
            c(descObject < 0 && ascObject > 0,
                "PF-PICK-02 same layer: higher object Order first in desc, lower first in asc",
                $"desc={descObject} asc={ascObject}");

            int tieAB = ScenePicker.CompareSelectionKeys(50, 5, "Alpha", gA, 50, 5, "Zeta", gB,
                SelectionOrderDirection.Descending);
            int tieBA = ScenePicker.CompareSelectionKeys(50, 5, "Zeta", gB, 50, 5, "Alpha", gA,
                SelectionOrderDirection.Descending);
            int tieSameName = ScenePicker.CompareSelectionKeys(50, 5, "Same", gA, 50, 5, "Same", gB,
                SelectionOrderDirection.Descending);
            int tieSameNameSwapped = ScenePicker.CompareSelectionKeys(50, 5, "Same", gB, 50, 5, "Same", gA,
                SelectionOrderDirection.Descending);
            c(tieAB != 0 && tieBA == -tieAB && tieSameName != 0 && tieSameNameSwapped == -tieSameName,
                "PF-PICK-03 equal layer/Order falls back deterministically to node name then Guid (no hierarchy key)",
                $"tieAB={tieAB} tieBA={tieBA} guid={tieSameName}/{tieSameNameSwapped}");
        }

        /// <summary>
        /// 2026-12-27：节点旋转纳入包围盒 —— 本地矩形按 Pivot/scale/rotation 变换四角后取世界 AABB。
        /// 纯数学断言；真实 Sprite + ScenePicker 在 SelfCheck 4.6AO。
        /// </summary>
        private static void RunRotatedNodeBounds(CheckFn c)
        {
            XnaVector2 center = new(10f, 20f);
            XnaVector2 pivot = new(0.5f, 0.5f);
            XnaVector2 scale = XnaVector2.One;
            var b0 = NodeWorldBounds.ComputeRotatedRectAabb(center, 100f, 40f, pivot, 0f, scale);
            var b90 = NodeWorldBounds.ComputeRotatedRectAabb(center, 100f, 40f, pivot, MathF.PI / 2f, scale);
            var b45 = NodeWorldBounds.ComputeRotatedRectAabb(center, 100f, 40f, pivot, MathF.PI / 4f, scale);
            bool sizes0 = MathF.Abs(b0.Size.X - 100f) < 0.01f && MathF.Abs(b0.Size.Y - 40f) < 0.01f;
            bool sizes90 = MathF.Abs(b90.Size.X - 40f) < 0.01f && MathF.Abs(b90.Size.Y - 100f) < 0.01f;
            float diag = (100f + 40f) * MathF.Sqrt(2f) * 0.5f;
            bool sizes45 = MathF.Abs(b45.Size.X - diag) < 0.01f && MathF.Abs(b45.Size.Y - diag) < 0.01f;
            bool sameCenter = (b0.Center - center).Length() < 0.01f
                              && (b90.Center - center).Length() < 0.01f
                              && (b45.Center - center).Length() < 0.01f;
            c(sizes0 && sizes90 && sizes45 && sameCenter,
                "PF-AABB-01 rotation changes AABB: 100x40 @0=100x40, @90=40x100, @45=99x99 with same center",
                $"0={b0.Size} 90={b90.Size} 45={b45.Size} center={b45.Center}");

            // 非中心 Pivot：锚点位于左上，90° 后矩形绕锚点转到左下 → AABB min=(-30,20) max=(10,120)
            var tp = NodeWorldBounds.ComputeRotatedRectAabb(new XnaVector2(10f, 20f), 100f, 40f,
                XnaVector2.Zero, MathF.PI / 2f, scale);
            bool pivotOk = MathF.Abs(tp.Min.X + 30f) < 0.01f && MathF.Abs(tp.Min.Y - 20f) < 0.01f
                           && MathF.Abs(tp.Max.X - 10f) < 0.01f && MathF.Abs(tp.Max.Y - 120f) < 0.01f;
            c(pivotOk, "PF-AABB-02 pivot offset is rotated with the rect (top-left pivot, 90deg)",
                $"min={tp.Min} max={tp.Max}");

            // 节点世界矩阵版本（含平移+旋转+缩放）：本地 (-50,-20,100,40) 缩放 0.5、旋转 90°、平移到 (5,7) → 世界 AABB 20×50（中心 5,7）
            Microsoft.Xna.Framework.Matrix world = Microsoft.Xna.Framework.Matrix.CreateScale(0.5f, 0.5f, 1f)
                           * Microsoft.Xna.Framework.Matrix.CreateRotationZ(MathF.PI / 2f)
                           * Microsoft.Xna.Framework.Matrix.CreateTranslation(5f, 7f, 0f);
            var tm = NodeWorldBounds.TransformLocalRect(world, -50f, -20f, 100f, 40f);
            bool matrixOk = MathF.Abs(tm.Size.X - 20f) < 0.01f && MathF.Abs(tm.Size.Y - 50f) < 0.01f
                            && MathF.Abs(tm.Center.X - 5f) < 0.01f && MathF.Abs(tm.Center.Y - 7f) < 0.01f;
            c(matrixOk, "PF-AABB-03 TransformLocalRect applies scale+rotation+translation to local bounds",
                $"size={tm.Size} center={tm.Center}");

            // 45° AABB 面积必须严格大于 0° 与 90° 的 AABB（旋转后能包住真实四角）；宽高不再等于未旋转尺寸。
            float area0 = b0.Size.X * b0.Size.Y, area90 = b90.Size.X * b90.Size.Y, area45 = b45.Size.X * b45.Size.Y;
            c(area45 > area0 && area45 > area90 && MathF.Abs(b45.Size.X - b0.Size.X) > 0.5f,
                "PF-AABB-04 45deg AABB grows beyond both 0deg and 90deg boxes",
                $"0={b0.Size} 90={b90.Size} 45={b45.Size} areas={area0}/{area90}/{area45}");
        }
    }
}
