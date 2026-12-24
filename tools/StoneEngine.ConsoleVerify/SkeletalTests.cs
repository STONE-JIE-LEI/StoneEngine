using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using StoneEngine.Animation;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Modules;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Resources;
using StoneEngine.SceneAssets;
using StoneEngine.Skeletal;

namespace StoneEngine.ConsoleVerify
{
    /// <summary>
    /// 骨骼动画模块（SKEL）无窗口回归：P0 覆盖模块目录/依赖闭包/校验/脚本程序集/自注册/清单别名/
    /// SkeletonRenderer 组件契约（SKEL00A–H）；P1 起在同一入口追加 SKEL01.. 数学/曲线/时间轴/绑定/顶点断言。
    /// </summary>
    internal static class SkeletalVerification
    {
        public static void Run(Action<bool, string, string> check)
        {
            // 显式保证模块初始化器已运行（等价于“程序集加载时自注册”；幂等）。
            SkeletalModuleBootstrap.EnsureRegistered();

            // ---------- SKEL00A：模块目录条目字段 ----------
            try
            {
                var def = EngineModuleCatalog.Find(EngineModuleIds.Skeletal);
                bool ok = EngineModuleIds.Skeletal == "skeletal"
                    && def != null
                    && def.AssemblyName == "StoneEngine.Skeletal"
                    && !def.Required
                    && def.RequiredDependencies.SequenceEqual(new[] { "animation" })
                    && def.ProjectRelativePath == "src\\Engine\\StoneEngine.Skeletal\\StoneEngine.Skeletal.csproj"
                    && ReferenceEquals(EngineModuleCatalog.FindByAssemblyName("StoneEngine.Skeletal"), def);
                check(ok,
                    "SKEL00A 模块目录条目：skeletal 可选 / StoneEngine.Skeletal / 依赖恰为 [animation] / 按程序集名反查",
                    $"id={def?.Id} assembly={def?.AssemblyName} deps=[{string.Join(",", def?.RequiredDependencies ?? Array.Empty<string>())}]");
            }
            catch (Exception ex) { check(false, "SKEL00A 模块目录条目异常", ex.ToString()); }

            // ---------- SKEL00B：版本 / 数量 / 签名 ----------
            try
            {
                string sig = EngineModuleCatalog.GetSignature(new[] { "skeletal" });
                bool ok = EngineModuleCatalog.CatalogVersion == 4
                    && EngineModuleCatalog.OptionalIds.Count == 11
                    && EngineModuleCatalog.OptionalIds.Contains("skeletal")
                    && EngineModuleCatalog.AllIds.Count == 14
                    && EngineModuleCatalog.RequiredIds.SequenceEqual(new[] { "rendering", "script", "resources" })
                    && sig == "v4:rendering,script,resources,animation,skeletal";
                check(ok,
                    "SKEL00B 模块清单：CatalogVersion=4 / 可选 11 / 全量 14 / 必要模块仍为 3 个 / 签名 v4 闭包",
                    $"version={EngineModuleCatalog.CatalogVersion} optional={EngineModuleCatalog.OptionalIds.Count} all={EngineModuleCatalog.AllIds.Count} sig={sig}");
            }
            catch (Exception ex) { check(false, "SKEL00B 模块清单异常", ex.ToString()); }

            // ---------- SKEL00C：依赖闭包顺序与隔离 ----------
            try
            {
                string[] expected = { "rendering", "script", "resources", "animation", "skeletal" };
                var closure = EngineModuleCatalog.ResolveEnabled(new[] { "skeletal" });
                bool ok = closure.SequenceEqual(expected)
                    && EngineModuleCatalog.ResolveEnabled(new[] { "rendering", "script", "resources", "skeletal" }).SequenceEqual(expected)
                    && !EngineModuleCatalog.ResolveEnabled(new[] { "physics" }).Contains("skeletal")
                    && EngineModuleCatalog.ResolveEnabled(null).Contains("skeletal")
                    && EngineModuleCatalog.GetDirectDependents("animation").Contains("skeletal");
                check(ok,
                    "SKEL00C ResolveEnabled([skeletal]) 顺序 = rendering,script,resources,animation,skeletal；不拉入 physics；GetDirectDependents(animation) 含 skeletal",
                    $"closure=[{string.Join(",", closure)}]");
            }
            catch (Exception ex) { check(false, "SKEL00C 依赖闭包异常", ex.ToString()); }

            // ---------- SKEL00D：Validate ----------
            try
            {
                var missing = EngineModuleCatalog.Validate(new[] { "rendering", "script", "resources", "skeletal" });
                bool ok = missing.Any(e => e.Contains("animation", StringComparison.OrdinalIgnoreCase))
                    && EngineModuleCatalog.Validate(new[] { "rendering", "script", "resources", "animation", "skeletal" }).Count == 0
                    && EngineModuleCatalog.Validate(EngineModuleCatalog.ResolveEnabled(new[] { "skeletal" })).Count == 0;
                check(ok,
                    "SKEL00D Validate：显式列表缺 animation 报错并指向 animation；补全 animation 后 0 错误",
                    $"errors=[{string.Join(" | ", missing)}]");
            }
            catch (Exception ex) { check(false, "SKEL00D 模块校验异常", ex.ToString()); }

            // ---------- SKEL00E：脚本程序集映射 ----------
            try
            {
                var scripts = EngineModuleCatalog.GetScriptAssemblies(new[] { "skeletal" });
                var reqOnly = EngineModuleCatalog.GetScriptAssemblies(EngineModuleCatalog.RequiredOnly());
                bool ok = scripts.Contains("StoneEngine.Skeletal")
                    && scripts.Contains("StoneEngine.Animation")
                    && !scripts.Contains("StoneEngine.Physics")
                    && !scripts.Contains("StoneEngine.Audio")
                    && !reqOnly.Contains("StoneEngine.Skeletal")
                    && EngineModuleCatalog.GetScriptAssemblies(null).Contains("StoneEngine.Skeletal")
                    && EngineModuleCatalog.GetScriptExtraAssemblies(new[] { "skeletal" }).Count == 0;
                check(ok,
                    "SKEL00E 脚本程序集：启用 skeletal 含 StoneEngine.Skeletal + Animation（不带动 Physics/Audio）；仅必要模块与脚本 extras 不含 Skeletal",
                    $"scripts=[{string.Join(",", scripts)}]");
            }
            catch (Exception ex) { check(false, "SKEL00E 脚本程序集异常", ex.ToString()); }

            // ---------- SKEL00F：程序集模块初始化器自注册 ----------
            try
            {
                SkeletalModuleBootstrap.EnsureRegistered();
                SkeletalModuleBootstrap.EnsureRegistered();
                var module = EngineModuleRegistry.Find(EngineModuleIds.Skeletal);
                int count = EngineModuleRegistry.Modules.Count(m => string.Equals(m.Id, "skeletal", StringComparison.OrdinalIgnoreCase));
                bool ok = module is SkeletalEngineModule
                    && module.Id == "skeletal"
                    && EngineModuleRegistry.Has("skeletal")
                    && count == 1;
                check(ok,
                    "SKEL00F 程序集 ModuleInitializer 自注册 SkeletalEngineModule（EngineModuleRegistry.Find；EnsureRegistered 幂等）",
                    $"type={module?.GetType().FullName} count={count} order={module?.Order}");
            }
            catch (Exception ex) { check(false, "SKEL00F 模块自注册异常", ex.ToString()); }

            // ---------- SKEL00G：清单别名（模块初始化器登记） ----------
            try
            {
                bool ok = ManifestParser.TryResolveAlias("SkeletonData", out Type dataAlias) && dataAlias == typeof(SkeletonData)
                    && ManifestParser.TryResolveAlias("SkeletonAtlas", out Type atlasAlias) && atlasAlias == typeof(SkeletonAtlas);
                check(ok,
                    "SKEL00G 清单别名：SkeletonData → SkeletonData 类型、SkeletonAtlas → SkeletonAtlas 类型",
                    $"SkeletonData={(ManifestParser.TryResolveAlias("SkeletonData", out var a1) ? a1.Name : "<missing>")} SkeletonAtlas={(ManifestParser.TryResolveAlias("SkeletonAtlas", out var a2) ? a2.Name : "<missing>")}");
            }
            catch (Exception ex) { check(false, "SKEL00G 清单别名异常", ex.ToString()); }

            // ---------- SKEL00H：SkeletonRenderer P0 组件契约（无头；不启动 GraphicsDevice） ----------
            try
            {
                var type = typeof(SkeletonRenderer);
                var comp = new SkeletonRenderer();
                var props = ScenePropertyReflection.GetProperties(type);
                string[] expectedProps =
                {
                    "SkeletonAsset", "SkinName", "InitialAnimation", "Loop", "AutoPlay", "TimeScale",
                    "Tint", "Opacity", "FlipX", "FlipY", "Filter", "MaterialShader", "UpdateOrder",
                };
                var byName = props.ToDictionary(p => p.Name, StringComparer.Ordinal);
                bool propsOk = expectedProps.All(n => byName.ContainsKey(n))
                    && byName["SkeletonAsset"].AssetType == ScenePropertyAssetType.Skeleton
                    && expectedProps.All(n => string.Equals(byName[n].Category, "Skeleton", StringComparison.Ordinal));
                bool contract = type.GetCustomAttributes(typeof(UniqueComponentAttribute), false).Length == 1
                    && typeof(IRenderable<IRenderer>).IsAssignableFrom(type)
                    && typeof(IUpdatableSettings).IsAssignableFrom(type)
                    && typeof(IUpdatableDriver).IsAssignableFrom(type)
                    && typeof(ITimeScaleAware).IsAssignableFrom(type)
                    && comp.Layer == RenderLayer.Default
                    && comp.Visible
                    && ((IRenderable<IRenderer>)comp).GetMatchRendererType() == typeof(SkeletalMeshRenderer);
                bool defaults = comp.SkinName == "default" && comp.Loop && comp.AutoPlay
                    && Math.Abs(comp.TimeScale - 1f) < 1e-6f
                    && Math.Abs(comp.Opacity - 1f) < 1e-6f
                    && comp.Filter == SkeletalFilter.Inherit
                    && comp.Data == null && comp.Atlas == null && !comp.IsBound;
                check(contract && propsOk && defaults,
                    "SKEL00H SkeletonRenderer 契约：UniqueComponent / IRenderable<IRenderer> / IUpdatableSettings / IUpdatableDriver / ITimeScaleAware；Layer=Default、Visible=true、GetMatchRendererType=SkeletalMeshRenderer；13 个 [SceneProperty] 分组 Skeleton 且 SkeletonAsset 类型正确；默认值符合规格",
                    $"contract={contract} props={propsOk} defaults={defaults} propCount={expectedProps.Count(n => byName.ContainsKey(n))}/13");
            }
            catch (Exception ex) { check(false, "SKEL00H SkeletonRenderer 契约异常", ex.ToString()); }

            // ===== P1：数学 / 解析 / 时间轴 / 几何 / 事件 / 绑定（SKEL01–12）=====
            Guard(check, "SKEL01 Affine2D/继承/分解", () => AffineAndInherit(check));
            Guard(check, "SKEL06A 曲线求值", () => CurveEvaluatorChecks(check));
            Guard(check, "SKEL02 .skel 严格解析", () => JsonReaderChecks(check));
            Guard(check, "SKEL03 .skatlas 解析", () => AtlasParserChecks(check));
            Guard(check, "SKEL04 SkeletonData 计数/共享", () => SkeletonDataChecks(check));
            Guard(check, "SKEL05 Skeleton/setup/Region 几何", () => SkeletonGeometryChecks(check));
            Guard(check, "SKEL06B–D 时间轴/关键帧边界", () => TimelineSamplingChecks(check));
            Guard(check, "SKEL07 单轨状态机", () => StateMachineChecks(check));
            Guard(check, "SKEL08 事件边界", () => EventBoundaryChecks(check));
            Guard(check, "SKEL09 事件队列/派发", () => EventDispatchChecks(check));
            Guard(check, "SKEL10 加载器/清单/引用计数", () => LoaderChecks(check));
            Guard(check, "SKEL11 SceneSkeletonBinder", () => BinderChecks(check));
            Guard(check, "SKEL12 SkeletonRenderer/Installer", () => RendererChecks(check));
            Guard(check, "SKEL13 多皮肤/附件解析", () => MultiSkinChecks(check));
            Guard(check, "SKEL14 MeshAttachment 解析/错误码", () => MeshParseChecks(check));
            Guard(check, "SKEL15 unweighted Mesh 世界顶点", () => MeshUnweightedChecks(check));
            Guard(check, "SKEL16 weighted Mesh 蒙皮", () => MeshWeightedChecks(check));
            Guard(check, "SKEL17 mesh 渲染数据/装配", () => MeshRenderChecks(check));
            Guard(check, "SKEL18 约束解析/错误码/排序", () => ConstraintParseChecks(check));
            Guard(check, "SKEL19 1 骨 IK", () => IkOneBoneChecks(check));
            Guard(check, "SKEL20 2 骨 IK", () => IkTwoBoneChecks(check));
            Guard(check, "SKEL21 Transform 约束", () => TransformConstraintChecks(check));
            Guard(check, "SKEL22 hero_ik 与 updateOrder 先后", () => ConstraintOrderChecks(check));
            Guard(check, "SKEL23 约束与皮肤/动画/渲染共存", () => ConstraintCoexistChecks(check));
            Guard(check, "SKEL24 IkChainSolver", () => IkChainSolverChecks(check));
            Guard(check, "SKEL25 槽颜色时间轴", () => SlotColorChecks(check));
            Guard(check, "SKEL26 inherit 时间轴", () => InheritTimelineChecks(check));
            Guard(check, "SKEL27 deform 时间轴/世界顶点", () => DeformTimelineChecks(check));
            Guard(check, "SKEL28 drawOrder 时间轴/渲染顺序", () => DrawOrderChecks(check));
            Guard(check, "SKEL29 Point/BoundingBox 附件", () => PointBBoxChecks(check));
            Guard(check, "SKEL30 hero_fx 集成/渲染", () => HeroFxIntegrationChecks(check));
            Guard(check, "SKEL31 多轨基线/独立时间", () => MultitrackBasicsChecks(check));
            Guard(check, "SKEL32 MixBlend 四模式/alpha", () => MixBlendChecks(check));
            Guard(check, "SKEL33 交叉淡化", () => CrossFadeChecks(check));
            Guard(check, "SKEL34 队列 mix/空动画退场", () => QueueMixChecks(check));
            Guard(check, "SKEL35 四阈值", () => ThresholdChecks(check));
            Guard(check, "SKEL36 事件多轨/Seek/Clear/非法", () => MultiEventSeekClearChecks(check));
            Guard(check, "SKEL37 Path 解析/采样/base", () => PathBaseChecks(check));
            Guard(check, "SKEL38 Path 变体", () => PathVariantChecks(check));
            Guard(check, "SKEL39 Path 错误码/共存", () => PathErrorCoexistChecks(check));
            Guard(check, "SKEL40 双色 dark/rgb2/rgba2", () => DarkColorChecks(check));
            Guard(check, "SKEL41 四混合模式/分段", () => BlendModeChecks(check));
            Guard(check, "SKEL41E 双色顶点/CPU 参考/BlendState", () => BlendRenderChecks(check));
            Guard(check, "SKEL42 Save 存档往返/模块清单", () => SaveRoundTripChecks(check));
            Guard(check, "SKEL43 事件端到端/移除/重绑", () => EventEndToEndChecks(check));
            Guard(check, "SKEL44 Physics 解析/字段/错误码", () => PhysicsParseChecks(check));
            Guard(check, "SKEL45 Physics 固定步/确定性/丢弃", () => PhysicsDeterminismChecks(check));
            Guard(check, "SKEL46 Physics limit/mix/reset/幂等/惯性", () => PhysicsBehaviorChecks(check));
            Guard(check, "SKEL47 约束 mix 时间轴（IK/Transform/Path/Physics/链）", () => ConstraintTimelineChecks(check));
            Guard(check, "SKEL48 LinkedMesh 解析/克隆/渲染/错误码", () => LinkedMeshChecks(check));
            Guard(check, "SKEL49 Clipping 解析/计划/掩码/分段/回退", () => ClippingChecks(check));
            Guard(check, "SKEL49T hero_clip 夹具端到端", () => HeroClipChecks(check));
            Guard(check, "SKEL50 Physics 渲染插值（P4 可选）", () => PhysicsInterpolationChecks(check));
            Guard(check, "SKEL51 atlas rotate 90（区域 UV）", () => AtlasRotateChecks(check));
            // ==== P1 CALLS APPEND POINT ====
        }

        private static bool Near(float a, float b, float eps = 1e-4f) => MathF.Abs(a - b) <= eps;

        private static bool Near(double a, double b, double eps = 1e-6) => Math.Abs(a - b) <= eps;

        private static bool NearV(Vector2 a, Vector2 b, float eps = 1e-4f)
            => MathF.Abs(a.X - b.X) <= eps && MathF.Abs(a.Y - b.Y) <= eps;

        private static bool NearM(Affine2D a, Affine2D b, float eps = 1e-4f)
            => Near(a.M11, b.M11, eps) && Near(a.M12, b.M12, eps) && Near(a.M21, b.M21, eps)
               && Near(a.M22, b.M22, eps) && Near(a.M31, b.M31, eps) && Near(a.M32, b.M32, eps);

        private static bool NearLinear(Affine2D a, Affine2D b, float eps = 1e-4f)
            => Near(a.M11, b.M11, eps) && Near(a.M12, b.M12, eps) && Near(a.M21, b.M21, eps) && Near(a.M22, b.M22, eps);

        private static void Guard(Action<bool, string, string> check, string label, Action body)
        {
            try { body(); }
            catch (Exception ex) { check(false, label + " 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>
        /// SKEL01 — Affine2D 合成顺序 / ToMatrix 互操作 / 逆 / canonical 分解 / 5 种 inherit（行向量、Y 向下、弧度）。
        /// 独立参考值来自 25A/25 §7.2 与 runtime-core 评审的 T-A01..A07（r=30, shx=20, shy=10, sx=2, sy=3）。
        /// </summary>
        private static void AffineAndInherit(Action<bool, string, string> check)
        {
            float deg = MathF.PI / 180f;

            // SKEL01A — T-A01/T-A02：FromLocal = Scale·Shear·Rotate·Translate；手算/Matrix 三方一致；黄金值
            var gold = Affine2D.FromLocal(10f, 20f, 30f * deg, 2f, 3f, 20f * deg, 10f * deg);
            bool goldOk = Near(gold.M11, 1.285575f, 2e-5f) && Near(gold.M12, 1.532089f, 2e-5f)
                && Near(gold.M21, -1.928363f, 2e-5f) && Near(gold.M22, 2.298133f, 2e-5f)
                && Near(gold.M31, 10f) && Near(gold.M32, 20f)
                && Near(gold.Determinant, 5.9088f, 2e-3f)
                && Near(gold.RotationX, 50f * deg, 2e-4f);

            float lx = 3.5f, ly = -2.25f, lr = 30f * deg, lsx = 1.5f, lsy = -0.75f, lshx = 12f * deg, lshy = -8f * deg;
            var m = Affine2D.FromLocal(lx, ly, lr, lsx, lsy, lshx, lshy);
            var ordered = Affine2D.CreateScale(lsx, lsy) * Affine2D.CreateShear(lshx, lshy) * Affine2D.CreateRotation(lr) * Affine2D.CreateTranslation(lx, ly);
            var p = new Vector2(7f, -4f);
            // 与 Affine2D 实现无关的逐级手算：scale → shear(角度基) → rotate → translate
            float ax = p.X * lsx, ay = p.Y * lsy;
            float bx = ax * MathF.Cos(lshx) - ay * MathF.Sin(lshy);
            float by = ax * MathF.Sin(lshx) + ay * MathF.Cos(lshy);
            float cx = bx * MathF.Cos(lr) - by * MathF.Sin(lr);
            float cy = bx * MathF.Sin(lr) + by * MathF.Cos(lr);
            var manual = new Vector2(cx + lx, cy + ly);
            var mPoint = m.TransformPoint(p);
            var mgPoint = Vector2.Transform(p, m.ToMatrix());
            bool aOk = goldOk && NearM(m, ordered) && NearV(mPoint, manual, 2e-4f) && NearV(mgPoint, manual, 2e-4f)
                && NearV(mPoint, Vector2.Transform(p, ordered.ToMatrix()), 2e-4f)
                && NearV(m.Translation, new Vector2(lx, ly))
                && Near(m.Determinant, lsx * lsy * MathF.Cos(lshx - lshy), 1e-4f)
                && NearV(Affine2D.FromLocal(lx, ly, 0f, 1f, 1f, 0f, 0f).TransformPoint(Vector2.Zero), new Vector2(lx, ly));
            check(aOk,
                "SKEL01A Affine2D：L=Scale·Shear·Rotate·Translate 顺序；黄金值 (1.285575,1.532089,-1.928363,2.298133,10,20)；TransformPoint==手算==Vector2.Transform(ToMatrix)（tol 2e-4）；不含 ToWorld 参数",
                $"gold={goldOk} order={NearM(m, ordered)} p=({mPoint.X:F4},{mPoint.Y:F4}) manual=({manual.X:F4},{manual.Y:F4}) mg=({mgPoint.X:F4},{mgPoint.Y:F4}) det={m.Determinant:F4} rotX={m.RotationX * 180f / MathF.PI:F3}°");

            // SKEL01B — 求逆往返（T-A06）+ 奇异
            bool invOk = m.TryInvert(out var inv) && NearM(m * inv, Affine2D.Identity, 2e-4f) && NearM(inv * m, Affine2D.Identity, 2e-4f)
                && NearV(inv.TransformPoint(mPoint), p, 2e-3f);
            bool singular = !Affine2D.CreateScale(0f, 2f).TryInvert(out _);
            bool inverseThrows = false;
            try { _ = Affine2D.CreateScale(0f, 2f).Inverse(); } catch (InvalidOperationException) { inverseThrows = true; }
            check(invOk && singular && inverseThrows,
                "SKEL01B Affine2D 求逆：非奇异 M·M⁻¹≈I、Inverse(TransformPoint(p))≈p；scale=0 奇异 TryInvert=false 且 Inverse() 抛 InvalidOperationException",
                $"inv={invOk} singular={singular} throws={inverseThrows}");

            // SKEL01C — canonical 分解（矩阵→canonical 参数→矩阵；不是参数→参数）
            var samples = new[]
            {
                Affine2D.FromLocal(3f, -2f, 25f * deg, 2f, 1.5f, 10f * deg, 10f * deg),
                Affine2D.FromLocal(0f, 0f, -40f * deg, 1f, -2f, 0f, 15f * deg),
                Affine2D.FromLocal(-5f, 7f, 170f * deg, 0.5f, 3f, 20f * deg, -10f * deg),
                Affine2D.FromLocal(12f, 4f, 0f, 2f, -0.5f, 0f, 0f),
                Affine2D.CreateRotation(30f * deg) * Affine2D.CreateShear(5f * deg, 7f * deg) * Affine2D.CreateScale(-1.5f, 2f),
                gold,
                Affine2D.FromLocal(0f, 0f, 0.4f, 2f, 3f, 15f * deg, -75f * deg), // det==0 rank-1（shear 相差 90°；runtime-core 新增分支）
            };
            bool roundtrip = true; string rtDetail = "";
            foreach (var s in samples)
            {
                s.DecomposeCanonical(out float dx, out float dy, out float dr, out float dsx, out float dsy, out float dshx, out float dshy);
                var rebuilt = Affine2D.FromLocal(dx, dy, dr, dsx, dsy, dshx, dshy);
                bool ok = Near(dshx, 0f, 1e-7f) && dsx >= 0f && NearM(rebuilt, s, 4e-4f);
                if (!ok) { roundtrip = false; rtDetail += $" [sx={dsx:F3} sy={dsy:F3} shx={dshx:F4} shy={dshy:F4} err={(rebuilt.M11 - s.M11):F5}]"; }
            }
            // T-A04 黄金：r=30, shx=20, shy=10, sx=2, sy=3 → canonical shx=0, r=50°, sx=2, sy=3, shy=-10°
            gold.DecomposeCanonical(out float gx, out float gy, out float gr, out float gsx, out float gsy, out float gshx, out float gshy);
            bool goldCanon = Near(gr, 50f * deg, 2e-4f) && Near(gsx, 2f, 2e-4f) && Near(gsy, 3f, 2e-4f) && Near(gshy, -10f * deg, 2e-4f)
                && Near(gshx, 0f, 1e-7f) && Near(gx, 10f) && Near(gy, 20f);
            // canonical 参数应原样取回
            var canon = Affine2D.FromLocal(4f, -3f, 0.35f, 1.25f, -0.8f, 0f, -0.22f);
            canon.DecomposeCanonical(out float cpx, out float cpy, out float cpr, out float cpsx, out float cpsy, out float cpshx, out float cpshy);
            bool canonicalParams = Near(cpx, 4f) && Near(cpy, -3f) && Near(cpr, 0.35f, 2e-4f) && Near(cpsx, 1.25f, 2e-4f)
                && Near(cpsy, -0.8f, 2e-4f) && Near(cpshy, -0.22f, 2e-4f) && Near(cpshx, 0f, 1e-7f);
            // 退化：scaleX=0 时由 Y 基决定，仍可重建
            var degen = Affine2D.FromLocal(2f, 5f, 0f, 0f, 2f, 0f, 0f);
            degen.DecomposeCanonical(out float dgx, out float dgy, out float dgr, out float dgsx, out float dgsy, out float dgshx, out float dgshy);
            bool degenOk = Near(dgsx, 0f, 1e-6f) && Near(dgsy, 2f, 1e-4f)
                && NearM(Affine2D.FromLocal(dgx, dgy, dgr, dgsx, dgsy, dgshx, dgshy), degen, 1e-4f);
            check(roundtrip && goldCanon && canonicalParams && degenOk,
                "SKEL01C DecomposeCanonical：7 组矩阵（含 det<0 与 det==0 秩 1）→canonical 参数→矩阵往返（shearX=0、scaleX≥0、tol 4e-4）；T-A04 黄金 r=50°/sx=2/sy=3/shy=-10°；canonical 参数原样取回；scaleX=0 退化可重建",
                $"roundtrip={roundtrip} gold={goldCanon} canonical={canonicalParams} degen={degenOk}{rtDetail}");

            // SKEL01D — 5 种 inherit（T-A03 语义）
            var local = Affine2D.FromLocal(4f, 6f, -20f * deg, 1.2f, -0.8f, 5f * deg, 3f * deg); // 含 shear + 负缩放
            var pFull = Affine2D.FromLocal(12f, -7f, 30f * deg, 2f, -1.5f, 10f * deg, -5f * deg); // 父级含 shear + 负缩放
            Vector2 txFull = pFull.TransformPoint(local.M31, local.M32);
            bool transAll = true; string trDetail = "";
            foreach (InheritMode mode in Enum.GetValues<InheritMode>())
            {
                var w = BoneInheritance.Compose(local, pFull, mode);
                bool ok = Near(w.M31, txFull.X, 3e-4f) && Near(w.M32, txFull.Y, 3e-4f);
                if (!ok) { transAll = false; trDetail += $" {mode}=({w.M31:F3},{w.M32:F3}) vs ({txFull.X:F3},{txFull.Y:F3})"; }
            }
            var wNormal = BoneInheritance.Compose(local, pFull, InheritMode.Normal);
            var wOnly = BoneInheritance.Compose(local, pFull, InheritMode.OnlyTranslation);
            bool normalOk = NearM(wNormal, local * pFull, 3e-4f);
            bool onlyOk = NearLinear(wOnly, local, 1e-6f);

            // 纯平移局部（线性=单位阵），便于隔离父级旋转/缩放/反射的继承语义
            var local0 = Affine2D.FromLocal(4f, 6f, 0f, 1f, 1f, 0f, 0f);
            var pRigid = Affine2D.CreateRotation(30f * deg) * Affine2D.CreateTranslation(10f, 20f);
            var wRigidNormal = BoneInheritance.Compose(local0, pRigid, InheritMode.Normal);
            var wRigidNoRot = BoneInheritance.Compose(local0, pRigid, InheritMode.NoRotationOrReflection);
            bool rigidOk = NearM(BoneInheritance.Compose(local0, pRigid, InheritMode.NoScale), wRigidNormal, 3e-4f)
                && NearM(BoneInheritance.Compose(local0, pRigid, InheritMode.NoScaleOrReflection), wRigidNormal, 3e-4f)
                && NearLinear(wRigidNoRot, local0, 3e-4f); // 去旋转：线性=局部
            // 纯正缩放父级 (2,0.5) + 平移
            var pScale = Affine2D.CreateScale(2f, 0.5f) * Affine2D.CreateTranslation(10f, 20f);
            var wScaleNormal = BoneInheritance.Compose(local0, pScale, InheritMode.Normal);
            bool posScaleOk = NearM(BoneInheritance.Compose(local0, pScale, InheritMode.NoRotationOrReflection), wScaleNormal, 3e-4f)
                && NearLinear(BoneInheritance.Compose(local0, pScale, InheritMode.NoScale), local0, 3e-4f)
                && NearLinear(BoneInheritance.Compose(local0, pScale, InheritMode.NoScaleOrReflection), local0, 3e-4f);
            // 反射父级 diag(-2,1)：NoRotationOrReflection 去反射保留尺度绝对值 → diag(2,1)；NoScale 保留反射(det<0)；NoScaleOrReflection 去反射(det>0)
            var pRefl = Affine2D.CreateScale(-2f, 1f);
            var wReflNoRot = BoneInheritance.Compose(local0, pRefl, InheritMode.NoRotationOrReflection);
            var wReflNoScale = BoneInheritance.Compose(local0, pRefl, InheritMode.NoScale);
            var wReflNoScaleOrRefl = BoneInheritance.Compose(local0, pRefl, InheritMode.NoScaleOrReflection);
            bool reflOk = NearLinear(wReflNoRot, Affine2D.CreateScale(2f, 1f), 3e-4f)
                && wReflNoScale.Determinant < 0f && wReflNoScaleOrRefl.Determinant > 0f
                && NearLinear(BoneInheritance.Compose(local0, pRefl, InheritMode.OnlyTranslation), local0, 1e-6f);
            check(transAll && normalOk && onlyOk && rigidOk && posScaleOk && reflOk,
                "SKEL01D 5 种 inherit：所有模式平移=父级完整线性×局部平移（含 shear/负缩放父级）；Normal=L·P；OnlyTranslation 线性=L；刚体父级 NoScale* 保旋转、NoRotationOrReflection 去旋转；正缩放父级 NoScale* 去缩放、NoRotationOrReflection 保缩放；反射父级 NoRotationOrReflection→diag(2,1)，NoScale 保反射 det<0，NoScaleOrReflection 去反射 det>0",
                $"trans={transAll} normal={normalOk} only={onlyOk} rigid={rigidOk} posScale={posScaleOk} refl={reflOk}{trDetail}");

            // SKEL01E — 角度工具
            bool angles = Near(Affine2D.NormalizeAngle(370f * deg), 10f * deg, 1e-4f)
                && Near(Affine2D.NormalizeAngle(-370f * deg), -10f * deg, 1e-4f)
                && Near(Affine2D.DeltaAngle(10f * deg, 350f * deg), 20f * deg, 1e-4f)
                && Near(Affine2D.DeltaAngle(350f * deg, 10f * deg), -20f * deg, 1e-4f);
            check(angles, "SKEL01E NormalizeAngle 到 (−π,π] 与 DeltaAngle 最短有符号差（10° vs 350° → ±20°）", "-");
        }

        /// <summary>SKEL06A — Bezier 曲线求值（T-C01）：[0.25,0.1,0.25,1] @u=0.5 → progress≈0.802403388；端点精确 0/1。</summary>
        private static void CurveEvaluatorChecks(Action<bool, string, string> check)
        {
            float mid = CurveEvaluator.BezierProgress(0.5f, 0.25f, 0.1f, 0.25f, 1f);
            float z = CurveEvaluator.BezierProgress(0f, 0.25f, 0.1f, 0.25f, 1f);
            float one = CurveEvaluator.BezierProgress(1f, 0.25f, 0.1f, 0.25f, 1f);
            float linear = CurveEvaluator.BezierProgress(0.5f, 0f, 0f, 1f, 1f);
            bool ok = Near(mid, 0.802403388f, 2e-5f) && z == 0f && one == 1f && Near(linear, 0.5f, 1e-5f);
            check(ok,
                "SKEL06A CurveEvaluator：Bezier [0.25,0.1,0.25,1] u=0.5 → progress≈0.802403388（tol 2e-5）；u=0→0、u=1→1 精确；[0,0,1,1] u=.5→.5",
                $"mid={mid:F9} z={z} one={one} linear={linear:F6}");
        }

        // ===== SKEL02–SKEL06 夹具解析/数据/几何/时间轴 =====

        private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "TestAssets", "Skeletal", name);
        private static string HeroJsonText() => File.ReadAllText(FixturePath("hero.skel"));
        private static string HeroAtlasText() => File.ReadAllText(FixturePath("hero.atlas.skatlas"));

        private static void ExpectSkelError(Action<bool, string, string> check, string label, string json, string expectedCode, string? pathHint = null)
        {
            try
            {
                SkeletonJsonReader.Parse(json, "probe.skel", "Probe");
                check(false, label, "期望 " + expectedCode + "，但解析成功");
            }
            catch (SkeletonLoadException ex)
            {
                bool ok = ex.Code == expectedCode
                    && string.Equals(ex.File, "probe.skel", StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(ex.Path)
                    && (pathHint == null || ex.Path.Contains(pathHint, StringComparison.Ordinal));
                check(ok, label, "code=" + ex.Code + " path=" + ex.Path + " file=" + ex.File);
            }
            catch (Exception ex) { check(false, label, "异常类型 " + ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL02 — .skel v1 严格解析：错误码 + JSON 路径/来源文件；BOM 容忍。</summary>
        private static void JsonReaderChecks(Action<bool, string, string> check)
        {
            string hero = HeroJsonText();

            // 正常解析（带 UTF-8 BOM 也应成功；assetName 生效）
            try
            {
                var data = SkeletonJsonReader.Parse("\uFEFF" + hero, "hero.skel", "Characters/hero");
                check(data != null && data.Name == "Characters/hero" && data.Bones.Count == 2 && data.AtlasName == "Characters/hero.atlas",
                    "SKEL02 base：hero.skel（含 UTF-8 BOM）严格解析成功；assetName=Characters/hero；AtlasName=Characters/hero.atlas",
                    "name=" + data?.Name + " bones=" + data?.Bones.Count);
            }
            catch (Exception ex) { check(false, "SKEL02 base hero 解析异常", ex.GetType().Name + ": " + ex.Message); }

            ExpectSkelError(check, "SKEL02A BAD_FORMAT：format 非 stone-skeleton",
                hero.Replace("\"format\": \"stone-skeleton\"", "\"format\": \"spine-json\""), "BAD_FORMAT", "format");
            ExpectSkelError(check, "SKEL02B UNSUPPORTED_VERSION：version=2 不得静默降级",
                hero.Replace("\"version\": 1", "\"version\": 2"), "UNSUPPORTED_VERSION", "version");
            ExpectSkelError(check, "SKEL02C INVALID_JSON：缺逗号的坏 JSON → INVALID_JSON + 行号路径",
                hero.Replace("\"format\": \"stone-skeleton\",", "\"format\": \"stone-skeleton\""), "INVALID_JSON", "line");
            ExpectSkelError(check, "SKEL02D UNKNOWN_FIELD：bones[1].foo 未知字段 → 带 JSON 路径",
                hero.Replace("{ \"name\": \"arm\", \"parent\": \"root\", \"x\": 16, \"y\": 16, \"rotation\": 0, \"length\": 24 }",
                    "{ \"name\": \"arm\", \"parent\": \"root\", \"x\": 16, \"y\": 16, \"rotation\": 0, \"length\": 24, \"foo\": 1 }"),
                "UNKNOWN_FIELD", "bones[1].foo");
            ExpectSkelError(check, "SKEL02E P2_NOT_SUPPORTED：constraints 中 type=mystery（未知约束类型；slider 自 2026-12-21 起已支持）",
                hero.Replace("  \"animations\": {", "  \"constraints\": [ { \"type\": \"mystery\", \"name\": \"c\" } ],\n  \"animations\": {"),
                "P2_NOT_SUPPORTED", "constraints[0].type");
            ExpectSkelError(check, "SKEL02F P2_NOT_SUPPORTED：附件 type=blob（未知类型；linkedmesh 自 P3a-2b 起支持；clipping 由 task-44 支持）显式报错",
                hero.Replace("\"type\": \"region\"", "\"type\": \"blob\""), "P2_NOT_SUPPORTED", "type");
            ExpectSkelError(check, "SKEL02G UNSUPPORTED_BLEND：blend=bogus（P3a 起 normal/additive/multiply/screen 合法；未知值仍报错）",
                hero.Replace("\"blend\": \"normal\"", "\"blend\": \"bogus\""), "UNSUPPORTED_BLEND", "blend");
            ExpectSkelError(check, "SKEL02H DUPLICATE_KEY：顶层 format 重复键 → DUPLICATE_KEY",
                hero.Replace("  \"format\": \"stone-skeleton\",", "  \"format\": \"stone-skeleton\",\n  \"format\": \"stone-skeleton\","), "DUPLICATE_KEY");
            ExpectSkelError(check, "SKEL02I CURVE_ON_LAST_KEY：run 最后一个关键帧带 curve → 报错",
                hero.Replace("{ \"time\": 0.4, \"value\": -30 }", "{ \"time\": 0.4, \"value\": -30, \"curve\": \"stepped\" }"), "CURVE_ON_LAST_KEY", "curve");
            ExpectSkelError(check, "SKEL02J TIME_NOT_INCREASING：run 关键帧 time 0.2→0（非严格递增）",
                hero.Replace("{ \"time\": 0.2, \"value\": 30, \"curve\": \"stepped\" }", "{ \"time\": 0, \"value\": 30, \"curve\": \"stepped\" }"), "TIME_NOT_INCREASING", ".time");
            ExpectSkelError(check, "SKEL02K DUPLICATE_CHANNEL：同骨同动画同时出现 translate 与 translateX",
                hero.Replace("          \"rotate\": [", "          \"translate\": [ { \"time\": 0, \"value\": [0, 0] }, { \"time\": 0.4, \"value\": [2, 0] } ],\n          \"translateX\": [ { \"time\": 0, \"value\": 0 }, { \"time\": 0.4, \"value\": 2 } ],\n          \"rotate\": ["),
                "DUPLICATE_CHANNEL");
            ExpectSkelError(check, "SKEL02L EVENT_PAYLOAD_AMBIGUOUS：OnFootstep int=1 且 float=2（两个非默认值）",
                hero.Replace("\"OnFootstep\": { \"int\": 1, \"float\": 0, \"string\": \"\" }", "\"OnFootstep\": { \"int\": 1, \"float\": 2, \"string\": \"\" }"), "EVENT_PAYLOAD_AMBIGUOUS");
            ExpectSkelError(check, "SKEL02M EVENT_NAME_INVALID：事件键 bad-name 不匹配回调方法名正则",
                hero.Replace("\"OnFootstep\"", "\"bad-name\""), "EVENT_NAME_INVALID");
            ExpectSkelError(check, "SKEL02N ATTACHMENT_NOT_FOUND：slot.attachment 在 default skin 中不存在",
                hero.Replace("{ \"name\": \"body\", \"bone\": \"root\", \"attachment\": \"body\", \"blend\": \"normal\" }",
                    "{ \"name\": \"body\", \"bone\": \"root\", \"attachment\": \"missing\", \"blend\": \"normal\" }"), "ATTACHMENT_NOT_FOUND", "attachment");
            ExpectSkelError(check, "SKEL02O REF_NOT_FOUND：arm.parent=ghost 引用不存在的骨",
                hero.Replace("{ \"name\": \"arm\", \"parent\": \"root\"", "{ \"name\": \"arm\", \"parent\": \"ghost\""), "REF_NOT_FOUND", ".parent");
            ExpectSkelError(check, "SKEL02P VALUE_OUT_OF_RANGE：skeleton.fps=0 越界",
                hero.Replace("\"fps\": 30", "\"fps\": 0"), "VALUE_OUT_OF_RANGE", "fps");
            ExpectSkelError(check, "SKEL02Q CURVE_INVALID：Bezier cx2=1.5 超出 [0,1]",
                hero.Replace("[0.25, 0.1, 0.25, 1]", "[0.25, 0.1, 1.5, 1]"), "CURVE_INVALID", "curve");
            ExpectSkelError(check, "SKEL02R DUPLICATE_NAME：第二根骨也叫 root",
                hero.Replace("{ \"name\": \"arm\",", "{ \"name\": \"root\","), "DUPLICATE_NAME", ".name");
            ExpectSkelError(check, "SKEL02S MISSING_FIELD：缺少必填顶层 version",
                hero.Replace("  \"version\": 1,\n", ""), "MISSING_FIELD", "version");
        }

        private static void ExpectAtlasError(Action<bool, string, string> check, string label, string text, string expectedCode)
        {
            try
            {
                SkeletonAtlasParser.Parse(text, "probe.skatlas");
                check(false, label, "期望 " + expectedCode + "，但解析成功");
            }
            catch (SkeletonLoadException ex)
            {
                bool ok = ex.Code == expectedCode
                    && string.Equals(ex.File, "probe.skatlas", StringComparison.Ordinal)
                    && ex.Path.StartsWith("probe.skatlas:", StringComparison.Ordinal);
                check(ok, label, "code=" + ex.Code + " path=" + ex.Path);
            }
            catch (Exception ex) { check(false, label, "异常类型 " + ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL03 — .skatlas v1 解析（单页/多页/区域/错误码带物理行号）。</summary>
        private static void AtlasParserChecks(Action<bool, string, string> check)
        {
            string text = HeroAtlasText();
            try
            {
                var atlas = SkeletonAtlasParser.Parse(text, "hero.atlas.skatlas");
                var page = atlas.Pages.Count > 0 ? atlas.Pages[0] : null;
                bool ok = atlas.Pages.Count == 1 && atlas.RegionCount == 2 && page != null
                    && page.Index == 0 && page.Name == "Characters/hero_tex" && page.Width == 32 && page.Height == 32
                    && page.Size == new Point(32, 32) && page.Filter == SkeletalFilter.Linear && page.Regions.Count == 2
                    && atlas.TryGetRegion("body", out var body) && body.X == 0 && body.Y == 0 && body.Width == 32 && body.Height == 16
                    && body.PageIndex == 0 && ReferenceEquals(body.Page, page) && body.OriginalWidth == 32 && body.OriginalHeight == 16
                    && body.OffsetX == 0f && body.OffsetY == 0f && body.Index == -1 && !body.Rotate
                    && atlas.TryGetRegion("tip", out var tip) && tip.X == 0 && tip.Y == 16 && tip.Width == 16 && tip.Height == 16 && tip.PageIndex == 0
                    && !atlas.TryGetRegion("nope", out _) && !atlas.HasRegion("nope") && atlas.HasRegion("tip")
                    && page.Regions[0].Name == "body" && page.Regions[1].Name == "tip";
                check(ok,
                    "SKEL03A .skatlas 单页解析：1 页 / Characters/hero_tex 32×32 Linear / 2 regions body(0,0,32,16)、tip(0,16,16,16)；PageIndex/Page/Original/Offset/Index/Rotate；缺区域查询 false",
                    "pages=" + atlas.Pages.Count + " regions=" + atlas.RegionCount + " filter=" + page?.Filter);
            }
            catch (Exception ex) { check(false, "SKEL03A hero.atlas 解析异常", ex.GetType().Name + ": " + ex.Message); }

            try
            {
                string multi = text.TrimEnd('\n') + "\n\nCharacters/hero_extra_tex\nsize: 16,16\nfilter: Nearest,Nearest\nrepeat: none\nicon\n  rotate: false\n  xy: 0, 0\n  size: 16, 16\n";
                var m = SkeletonAtlasParser.Parse(multi, "multi.skatlas");
                bool ok = m.Pages.Count == 2 && m.RegionCount == 3
                    && m.Pages[0].Name == "Characters/hero_tex" && m.Pages[0].Filter == SkeletalFilter.Linear && m.Pages[0].Regions.Count == 2
                    && m.Pages[1].Name == "Characters/hero_extra_tex" && m.Pages[1].Index == 1 && m.Pages[1].Width == 16 && m.Pages[1].Height == 16
                    && m.Pages[1].Filter == SkeletalFilter.Point && m.Pages[1].Regions.Count == 1
                    && m.TryGetRegion("icon", out var icon) && icon.PageIndex == 1 && ReferenceEquals(icon.Page, m.Pages[1])
                    && icon.X == 0 && icon.Y == 0 && icon.Width == 16 && icon.Height == 16;
                check(ok, "SKEL03B .skatlas 多页：空行分页 → 第 2 页 Characters/hero_extra_tex 16×16 Nearest；icon.PageIndex=1 且 Page 指向第 2 页；共 3 region",
                    "pages=" + m.Pages.Count + " regions=" + m.RegionCount + " p1filter=" + m.Pages[1].Filter);
            }
            catch (Exception ex) { check(false, "SKEL03B 多页图集解析异常", ex.GetType().Name + ": " + ex.Message); }

            // 错误码（均带 file:line 路径）
            ExpectAtlasError(check, "SKEL03C UNSUPPORTED_FILTER：filter: MipMap,Linear", text.Replace("filter: Linear,Linear", "filter: MipMap,Linear"), "UNSUPPORTED_FILTER");
            ExpectAtlasError(check, "SKEL03D UNSUPPORTED_REPEAT：repeat: x", text.Replace("repeat: none", "repeat: x"), "UNSUPPORTED_REPEAT");
            ExpectAtlasError(check, "SKEL03F UNSUPPORTED_FORMAT：format: RGBA4444", text.Replace("size: 32,32\n", "size: 32,32\nformat: RGBA4444\n"), "UNSUPPORTED_FORMAT");
            try
            {
                var rAtlas = SkeletonAtlasParser.Parse(text.Replace("rotate: false", "rotate: true"), "rot.skatlas");
                bool rok = rAtlas.TryGetRegion("body", out var rb) && rb.Rotate && rb.Width == 32 && rb.Height == 16
                    && rAtlas.TryGetRegion("tip", out var rt) && rt.Rotate;
                check(rok, "SKEL03G atlas rotate:true 现已支持（2026-12-21）：region.Rotate=true，Width/Height 仍为未旋转尺寸（body 32×16）；打包占位按 h×w 校验", "");
            }
            catch (Exception ex) { check(false, "SKEL03G rotate:true 异常", ex.GetType().Name + ": " + ex.Message); }
            ExpectAtlasError(check, "SKEL03G2 UNSUPPORTED_ROTATE：rotate: 180 仍不支持", text.Replace("rotate: false", "rotate: 180"), "UNSUPPORTED_ROTATE");
            try
            {
                var pmaAtlas = SkeletonAtlasParser.Parse(text.Replace("pma: false", "pma: true"), "pma.skatlas");
                check(pmaAtlas.Pages.Count == 1 && pmaAtlas.Pages[0].Pma, "SKEL03E atlas pma:true 已支持（2026-12-21）：Page.Pma=true；纹理加载后反预乘为直通 alpha", "pma=" + pmaAtlas.Pages[0].Pma);
            }
            catch (Exception ex) { check(false, "SKEL03E pma:true 异常", ex.GetType().Name + ": " + ex.Message); }
            try
            {
                var trimAtlas = SkeletonAtlasParser.Parse(text.Replace("orig: 32, 16", "orig: 34, 18"), "trim.skatlas");
                bool okTrim = trimAtlas.TryGetRegion("body", out var tb) && tb.OriginalWidth == 34 && tb.OriginalHeight == 18 && tb.Width == 32 && tb.Height == 16;
                check(okTrim, "SKEL03H atlas trim 已支持（2026-12-21）：orig=34,18 保留 OriginalWidth/Height，size=32,16 为裁剪内容尺寸", "");
            }
            catch (Exception ex) { check(false, "SKEL03H trim 异常", ex.GetType().Name + ": " + ex.Message); }
            ExpectAtlasError(check, "SKEL03I UNSUPPORTED_REGION_INDEX：index: 0", text.Replace("index: -1", "index: 0"), "UNSUPPORTED_REGION_INDEX");
            ExpectAtlasError(check, "SKEL03J REGION_OUT_OF_PAGE：body xy=(30,0) 32 宽越出 32 宽页", text.Replace("xy: 0, 0", "xy: 30, 0"), "REGION_OUT_OF_PAGE");
            ExpectAtlasError(check, "SKEL03K UNKNOWN_FIELD：区域属性 bounds", text.Replace("  xy: 0, 0", "  bounds: 0, 0, 32, 16\n  xy: 0, 0"), "UNKNOWN_FIELD");
            ExpectAtlasError(check, "SKEL03L ATLAS_SYNTAX：size: 32x32 非 W,H 整数对", text.Replace("size: 32,32", "size: 32x32"), "ATLAS_SYNTAX");
            ExpectAtlasError(check, "SKEL03M ATLAS_SYNTAX：空图集文件", "", "ATLAS_SYNTAX");
            ExpectAtlasError(check, "SKEL03N ATLAS_SYNTAX：页名带 .png 扩展名", text.Replace("Characters/hero_tex", "Characters/hero_tex.png"), "ATLAS_SYNTAX");
            ExpectAtlasError(check, "SKEL03O MISSING_FIELD：页缺少必填 size", text.Replace("size: 32,32\n", ""), "MISSING_FIELD");
            ExpectAtlasError(check, "SKEL03P DUPLICATE_NAME：第二页再定义 body 区域（跨页重名）",
                text.TrimEnd('\n') + "\n\nCharacters/hero_extra_tex\nsize: 16,16\nicon\n  rotate: false\n  xy: 0, 0\n  size: 8, 8\nbody\n  rotate: false\n  xy: 0, 0\n  size: 8, 8\n", "DUPLICATE_NAME");
        }

        /// <summary>SKEL04 — SkeletonData 计数/查找/不可变共享；Skeleton setup/world/poseVersion。</summary>
        private static void SkeletonDataChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroJsonText(), "hero.skel", "Characters/hero");
            bool counts = data.Name == "Characters/hero" && data.AtlasName == "Characters/hero.atlas"
                && Near(data.X, 0f) && Near(data.Y, 0f) && Near(data.Width, 32f) && Near(data.Height, 32f) && Near(data.Fps, 30f)
                && data.Hash == "stone-fixture-hero-v1"
                && data.Bones.Count == 2 && data.Slots.Count == 2 && data.Skins.Count == 1 && data.Events.Count == 1
                && data.Animations.Count == 2 && data.AnimationList.Count == 2
                && data.AnimationList[0].Name == "run" && data.AnimationList[1].Name == "idle";
            bool boneOk = data.Bones[0].Name == "root" && data.Bones[0].ParentIndex == -1 && data.Bones[0].Index == 0
                && data.Bones[1].Name == "arm" && data.Bones[1].ParentIndex == 0 && data.Bones[1].Index == 1
                && Near(data.Bones[1].X, 16f) && Near(data.Bones[1].Y, 16f) && Near(data.Bones[1].Length, 24f)
                && Near(data.Bones[1].Rotation, 0f) && Near(data.Bones[1].ScaleX, 1f) && Near(data.Bones[1].ScaleY, 1f)
                && Near(data.Bones[1].ShearX, 0f) && Near(data.Bones[1].ShearY, 0f) && data.Bones[1].Inherit == InheritMode.Normal;
            bool slotOk = data.Slots[0].Name == "body" && data.Slots[0].BoneIndex == 0 && data.Slots[0].BoneName == "root"
                && data.Slots[0].AttachmentName == "body" && data.Slots[0].Blend == SkeletalBlendMode.Normal && data.Slots[0].Color == Color.White
                && data.Slots[1].Name == "tip" && data.Slots[1].BoneIndex == 1 && data.Slots[1].AttachmentName == "tip";
            bool skinOk = data.DefaultSkin != null && data.DefaultSkin.Name == "default" && data.DefaultSkin.AttachmentCount == 2
                && data.TryGetAttachment("body", "body", out var bodyAtt) && bodyAtt.Path == "body" && Near(bodyAtt.X, 16f) && Near(bodyAtt.Y, 8f)
                && Near(bodyAtt.Width, 32f) && Near(bodyAtt.Height, 16f)
                && data.TryGetAttachment("tip", "tip", out var tipAtt) && tipAtt.Path == "tip" && Near(tipAtt.X, -8f) && Near(tipAtt.Y, 8f);
            bool eventOk = data.Events[0].Name == "OnFootstep" && data.Events[0].IntValue == 1 && data.Events[0].FloatValue == 0f
                && data.Events[0].StringValue == "" && data.Events[0].ArgumentKind == ScriptEventArgumentKind.Int
                && data.TryGetEvent("OnFootstep", out var evt) && evt.IntValue == 1 && Equals(evt.Argument, 1);
            var runA = data.GetAnimation("run"); var idleA = data.GetAnimation("idle");
            bool animCounts = runA != null && idleA != null
                && Near((float)runA!.Duration, 0.4f) && runA.KeyframeCount == 5 && runA.BoneTimelineCount == 1 && runA.AttachmentTimelineCount == 1
                && runA.EventTimeline != null && runA.EventTimeline.KeyframeCount == 1
                && Near((float)idleA!.Duration, 1f) && idleA.KeyframeCount == 3
                && ReferenceEquals(data.Animations["run"], runA) && ReferenceEquals(data.Animations["idle"], idleA);
            bool findOk = data.FindBoneIndex("arm") == 1 && data.FindBoneIndex("root") == 0 && data.FindBoneIndex("ghost") == -1
                && data.FindSlotIndex("tip") == 1 && data.FindSlotIndex("body") == 0 && data.FindSlotIndex("ghost") == -1
                && !data.TryGetAnimation("ghost", out _) && !data.TryGetEvent("Ghost", out _);
            check(counts && boneOk && slotOk && skinOk && eventOk && animCounts && findOk,
                "SKEL04A SkeletonData：计数 bones=2/slots=2/skins=1/regions=2/events=1/animations=2；run.duration=0.4、keyframes=5（1 骨时间轴+1 附件+1 事件）、idle=1.0/3；字段/查找/事件参数/region 数据",
                $"counts={counts} bone={boneOk} slot={slotOk} skin={skinOk} event={eventOk} anim={animCounts} find={findOk}");

            // 共享不可变 + 独立实例 + SetToSetupPose
            try
            {
                var atlas = SkeletonAtlasParser.Parse(HeroAtlasText(), "hero.atlas.skatlas");
                var s1 = new Skeleton(data, atlas);
                var s2 = new Skeleton(data, atlas);
                var arm1 = s1.FindBone("arm")!;
                int pv0 = s1.PoseVersion;
                s1.UpdateWorldTransform();
                bool pvInc = s1.PoseVersion == pv0 + 1;
                int pv1 = s1.PoseVersion;
                s1.SetToSetupPose();
                bool pvSameAfterSetup = s1.PoseVersion == pv1; // SetToSetupPose 不改 PoseVersion；下一次 UpdateWorldTransform 才 ++
                arm1.X = 99f; arm1.Rotation = 1.25f; arm1.ScaleX = 7f;
                s1.UpdateWorldTransform();
                bool dataUnchanged = Near(data.Bones[1].X, 16f) && Near(data.Bones[1].Rotation, 0f) && Near(data.Bones[1].ScaleX, 1f)
                    && data.Bones.Count == 2 && data.Slots.Count == 2;
                bool independent = ReferenceEquals(s1.Data, data) && ReferenceEquals(s2.Data, data) && ReferenceEquals(s1.Data, s2.Data)
                    && ReferenceEquals(s1.Atlas, atlas) && !ReferenceEquals(arm1, s2.FindBone("arm"))
                    && Near(s2.FindBone("arm")!.X, 16f) && Near(s2.FindBone("arm")!.Rotation, 0f)
                    && Near(s2.FindBone("arm")!.WorldX, 16f) && Near(s2.FindBone("arm")!.WorldY, 16f);
                s1.SetBonesToSetupPose();
                bool boneReset = Near(arm1.X, 16f) && Near(arm1.Rotation, 0f) && Near(arm1.ScaleX, 1f);
                var slot1 = s1.FindSlot("body")!;
                slot1.Color = Color.Red; slot1.SetAttachment(null);
                bool slotChanged = slot1.Attachment == null && slot1.Color == Color.Red;
                s1.SetSlotsToSetupPose();
                bool slotReset = slot1.Attachment != null && slot1.Color == Color.White;
                check(pvInc && pvSameAfterSetup && dataUnchanged && independent && boneReset && slotChanged && slotReset,
                    "SKEL04B 共享不可变：两 Skeleton 共享同一 Data/Atlas 实例、骨实例独立；改 s1 骨不影响 Data/s2；UpdateWorldTransform 使 PoseVersion+1（SetToSetupPose 不改）；SetBones/SlotsToSetupPose 复位",
                    $"pvInc={pvInc} dataUnchanged={dataUnchanged} independent={independent} boneReset={boneReset} slotReset={slotReset}");
            }
            catch (Exception ex) { check(false, "SKEL04B 共享不可变异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL05 — Skeleton setup/world + Region 局部/世界几何 + UV（hero 夹具冻结值）。</summary>
        private static void SkeletonGeometryChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroJsonText(), "hero.skel", "Characters/hero");
            var atlas = SkeletonAtlasParser.Parse(HeroAtlasText(), "hero.atlas.skatlas");
            var sk = new Skeleton(data, atlas);

            // SKEL05A — setup / world / 查找
            var root = sk.FindBone("root")!;
            var arm = sk.FindBone("arm")!;
            bool setupOk = sk.Bones.Count == 2 && sk.Slots.Count == 2
                && ReferenceEquals(sk.Bones[0], root) && ReferenceEquals(sk.Bones[1], arm)
                && ReferenceEquals(arm.Parent, root) && root.Parent == null
                && Near(root.World.M11, 1f) && Near(root.World.M12, 0f) && Near(root.World.M21, 0f) && Near(root.World.M22, 1f)
                && Near(root.World.M31, 0f) && Near(root.World.M32, 0f)
                && Near(arm.World.M11, 1f) && Near(arm.World.M12, 0f) && Near(arm.World.M21, 0f) && Near(arm.World.M22, 1f)
                && Near(arm.World.M31, 16f) && Near(arm.World.M32, 16f) && Near(arm.WorldX, 16f) && Near(arm.WorldY, 16f)
                && Near(arm.WorldRotation, 0f) && NearM(arm.WorldMatrix, arm.World)
                && ReferenceEquals(sk.FindBone("arm"), arm) && sk.FindBone("nope") == null
                && ReferenceEquals(sk.FindSlot("tip"), sk.Slots[1]) && sk.FindSlot("nope") == null
                && sk.Slots[0].Name == "body" && sk.Slots[1].Name == "tip"
                && sk.DrawOrder.Count == 2 && ReferenceEquals(sk.DrawOrder[0], sk.Slots[0]) && ReferenceEquals(sk.DrawOrder[1], sk.Slots[1])
                && sk.Slots[0].Attachment != null && sk.Slots[1].Attachment != null
                && ReferenceEquals(sk.Slots[1].Bone, arm) && ReferenceEquals(sk.Slots[0].Bone, root)
                && sk.Slots[0].Blend == SkeletalBlendMode.Normal;
            check(setupOk,
                "SKEL05A Skeleton setup/world：构造即 setup；root 世界=单位（skeleton.x/y=0），arm 世界平移 (16,16)、WorldRotation=0；WorldMatrix==World；FindBone/FindSlot/DrawOrder；两 slot 附件已解析且 Bone 引用正确",
                $"arm.world=({arm.World.M31:F2},{arm.World.M32:F2}) slots={sk.Slots.Count} drawOrder={sk.DrawOrder.Count}");

            // SKEL05B — Region 局部顶点/世界矩形/UV（setup）
            sk.SetToSetupPose();
            sk.UpdateWorldTransform();
            var buf = new Vector2[4];
            var bodySlot = sk.FindSlot("body")!; var tipSlot = sk.FindSlot("tip")!;
            var bodyAtt = bodySlot.Attachment!; var tipAtt = tipSlot.Attachment!;
            bool bodyWorld = sk.ComputeWorldVertices(0, buf)
                && NearV(buf[0], new Vector2(0f, 0f), 2e-4f) && NearV(buf[1], new Vector2(32f, 0f), 2e-4f)
                && NearV(buf[2], new Vector2(32f, 16f), 2e-4f) && NearV(buf[3], new Vector2(0f, 16f), 2e-4f);
            bool bodyLocal = bodyAtt.LocalVertices.Count == 4
                && NearV(bodyAtt.LocalVertices[0], new Vector2(0f, 0f), 2e-4f) && NearV(bodyAtt.LocalVertices[1], new Vector2(32f, 0f), 2e-4f)
                && NearV(bodyAtt.LocalVertices[2], new Vector2(32f, 16f), 2e-4f) && NearV(bodyAtt.LocalVertices[3], new Vector2(0f, 16f), 2e-4f);
            bool tipWorld = sk.ComputeWorldVertices(1, buf)
                && NearV(buf[0], new Vector2(0f, 16f), 2e-4f) && NearV(buf[1], new Vector2(16f, 16f), 2e-4f)
                && NearV(buf[2], new Vector2(16f, 32f), 2e-4f) && NearV(buf[3], new Vector2(0f, 32f), 2e-4f);
            bool tipLocal = tipAtt.LocalVertices.Count == 4
                && NearV(tipAtt.LocalVertices[0], new Vector2(-16f, 0f), 2e-4f) && NearV(tipAtt.LocalVertices[1], new Vector2(0f, 0f), 2e-4f)
                && NearV(tipAtt.LocalVertices[2], new Vector2(0f, 16f), 2e-4f) && NearV(tipAtt.LocalVertices[3], new Vector2(-16f, 16f), 2e-4f);
            bool uvBody = bodyAtt.UVs.Count == 4
                && NearV(bodyAtt.UVs[0], new Vector2(0f, 0f), 1e-5f) && NearV(bodyAtt.UVs[1], new Vector2(1f, 0f), 1e-5f)
                && NearV(bodyAtt.UVs[2], new Vector2(1f, 0.5f), 1e-5f) && NearV(bodyAtt.UVs[3], new Vector2(0f, 0.5f), 1e-5f);
            bool uvTip = tipAtt.UVs.Count == 4
                && NearV(tipAtt.UVs[0], new Vector2(0f, 0.5f), 1e-5f) && NearV(tipAtt.UVs[1], new Vector2(0.5f, 0.5f), 1e-5f)
                && NearV(tipAtt.UVs[2], new Vector2(0.5f, 1f), 1e-5f) && NearV(tipAtt.UVs[3], new Vector2(0f, 1f), 1e-5f);
            check(bodyWorld && tipWorld && bodyLocal && tipLocal && uvBody && uvTip,
                "SKEL05B Region 几何/UV（setup）：body 世界 [0,32]×[0,16]、tip 世界 [0,16]×[16,32]；局部 TL/TR/BR/BL 正确；UV body=(0,0)(1,0)(1,.5)(0,.5)，tip=(0,.5)(.5,.5)(.5,1)(0,1)",
                $"bodyW={bodyWorld} tipW={tipWorld} bodyL={bodyLocal} tipL={tipLocal} uvBody={uvBody} uvTip={uvTip}");
        }

        /// <summary>SKEL06B–I — 时间轴结构、Bezier/stepped/linear 采样与关键帧边界（t&lt;首帧、t≥末帧）。</summary>
        private static void TimelineSamplingChecks(Action<bool, string, string> check)
        {
            float deg = MathF.PI / 180f;
            var data = SkeletonJsonReader.Parse(HeroJsonText(), "hero.skel", "Characters/hero");
            var atlas = SkeletonAtlasParser.Parse(HeroAtlasText(), "hero.atlas.skatlas");
            var sk = new Skeleton(data, atlas);
            var st = new SkeletalAnimationState(data);
            var run = data.GetAnimation("run")!;

            // 时间轴结构
            var boneTl = run.Timelines.OfType<BoneTimeline>().FirstOrDefault(t => t.Channel == BoneChannel.Rotate);
            var attTl = run.Timelines.OfType<AttachmentTimeline>().FirstOrDefault();
            bool structure = boneTl != null && boneTl.BoneIndex == 1 && boneTl.Channel == BoneChannel.Rotate && boneTl.KeyframeCount == 3
                && boneTl.Times.Count == 3 && Near((float)boneTl.Times[0], 0f, 1e-7f) && Near((float)boneTl.Times[1], 0.2f, 1e-7f) && Near((float)boneTl.Times[2], 0.4f, 1e-7f)
                && Near(boneTl.Values[0], -30f * deg, 1e-4f) && Near(boneTl.Values[1], 30f * deg, 1e-4f) && Near(boneTl.Values[2], -30f * deg, 1e-4f)
                && attTl != null && attTl.SlotIndex == 0 && attTl.KeyframeCount == 1 && attTl.Names[0] == "body"
                && run.EventTimeline != null && run.EventTimeline.KeyframeCount == 1
                && Near((float)run.EventTimeline.Times[0], 0.1f, 1e-7f) && run.EventTimeline.Names[0] == "OnFootstep";
            check(structure, "SKEL06B 时间轴结构：run.arm.rotate 3 帧 t=[0,0.2,0.4] 值=[-30°,+30°,-30°]；slot body.attachment 1 帧；event 1 帧 t=0.1 OnFootstep",
                $"boneTl={boneTl != null} attTl={attTl != null} eventTl={run.EventTimeline != null}");

            // EvaluateRaw 边界
            bool evalRaw = boneTl != null
                && Near(boneTl!.EvaluateRaw(-1.0), -30f * deg, 1e-5f) && Near(boneTl.EvaluateRaw(0.0), -30f * deg, 1e-5f)
                && Near(boneTl.EvaluateRaw(0.1), 18.144203f * deg, 1e-4f)
                && Near(boneTl.EvaluateRaw(0.2), 30f * deg, 1e-4f) && Near(boneTl.EvaluateRaw(0.3), 30f * deg, 1e-4f)
                && Near(boneTl.EvaluateRaw(0.4), -30f * deg, 1e-5f) && Near(boneTl.EvaluateRaw(9.0), -30f * deg, 1e-5f);
            check(evalRaw, "SKEL06C BoneTimeline.EvaluateRaw：t<0/≥末帧取端点；t=0.1 → 18.144203°（Bezier）；t=0.3 仍在 stepped 段 → 30°",
                "raw(0.1)=" + (boneTl != null ? (boneTl.EvaluateRaw(0.1) * 180f / MathF.PI).ToString("F6") : "<null>"));

            // run t=0 几何：tip 中心 (13.071797, 26.928203)
            try
            {
                var buf = new Vector2[4];
                st.SetAnimation("run", true);
                st.Apply(sk); sk.UpdateWorldTransform();
                var arm = sk.FindBone("arm")!;
                bool att0 = sk.ComputeWorldVertices(1, buf);
                Vector2 c0 = (buf[0] + buf[1] + buf[2] + buf[3]) / 4f;
                bool t0 = att0 && Near(arm.Rotation, -30f * deg, 2e-4f) && NearV(c0, new Vector2(13.071797f, 26.928203f), 2e-3f);
                check(t0, "SKEL06D run t=0：arm.rotation=-30°；tip 中心=(13.071797, 26.928203)（tol 2e-3）",
                    $"rot={arm.Rotation * 180f / MathF.PI:F4}° center=({c0.X:F6},{c0.Y:F6})");

                st.Seek(0.1); st.Apply(sk); sk.UpdateWorldTransform();
                float rd01 = arm.Rotation * 180f / MathF.PI;
                bool t01 = Near(rd01, 18.144203f, 5e-3f);
                check(t01, "SKEL06E run t=0.1（Bezier u=0.5）：arm.rotation≈+18.144203°（tol 5e-3°）",
                    $"rot={rd01:F6}°");

                st.Seek(0.2); st.Apply(sk); sk.UpdateWorldTransform();
                bool att2 = sk.ComputeWorldVertices(1, buf);
                Vector2 c2 = (buf[0] + buf[1] + buf[2] + buf[3]) / 4f;
                bool t02 = att2 && Near(arm.Rotation, 30f * deg, 2e-4f) && NearV(c2, new Vector2(5.071797f, 18.928203f), 2e-3f);
                check(t02, "SKEL06F run t=0.2：arm.rotation=+30°；tip 中心=(5.071797, 18.928203)（tol 2e-3）",
                    $"rot={arm.Rotation * 180f / MathF.PI:F4}° center=({c2.X:F6},{c2.Y:F6})");

                st.Seek(0.3); st.Apply(sk); sk.UpdateWorldTransform();
                bool t03 = Near(arm.Rotation, 30f * deg, 2e-4f);
                st.Seek(0.4); st.Apply(sk); sk.UpdateWorldTransform();
                bool t04 = Near(arm.Rotation, -30f * deg, 2e-4f);
                check(t03 && t04, "SKEL06G run stepped 段：t=0.3 保持 +30°；t=0.4 回到 -30°",
                    $"rot(0.3)={arm.Rotation * 180f / MathF.PI:F3} rot(0.4)={arm.Rotation * 180f / MathF.PI:F3}");

                // idle 线性：t=0.5 → root.rotation=4°；t=0.25/0.75 → 2°
                st.SetAnimation("idle", true);
                st.Seek(0.5); st.Apply(sk); sk.UpdateWorldTransform();
                bool idleMid = Near(sk.FindBone("root")!.Rotation, 4f * deg, 2e-4f);
                st.Seek(0.25); st.Apply(sk); sk.UpdateWorldTransform();
                bool idleQuarter = Near(sk.FindBone("root")!.Rotation, 2f * deg, 2e-4f);
                st.Seek(0.75); st.Apply(sk); sk.UpdateWorldTransform();
                bool idle3q = Near(sk.FindBone("root")!.Rotation, 2f * deg, 2e-4f);
                check(idleMid && idleQuarter && idle3q, "SKEL06H idle 线性：t=0.5 → root.rotation=4°（tol 2e-4 rad）；t=0.25 / 0.75 → 2°",
                    $"mid={sk.FindBone("root")!.Rotation * 180f / MathF.PI:F3}° q={idleQuarter} 3q={idle3q}");
            }
            catch (Exception ex) { check(false, "SKEL06D–H 状态采样异常", ex.GetType().Name + ": " + ex.Message); }

            // 自定义夹具：首帧不在 0；t<首帧取首值、t≥末帧取末值
            try
            {
                const string probe = "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},\"bones\":[{\"name\":\"root\"}],\"slots\":[],\"skins\":[{\"name\":\"default\",\"attachments\":{}}],\"animations\":{\"probe\":{\"bones\":{\"root\":{\"rotate\":[{\"time\":0.2,\"value\":10},{\"time\":0.4,\"value\":20}]}}}}}";
                var pdata = SkeletonJsonReader.Parse(probe, "probe.skel", "Probe");
                var psk = new Skeleton(pdata);
                var pst = new SkeletalAnimationState(pdata);
                pst.SetAnimation("probe", false);
                pst.Seek(0.05); pst.Apply(psk); psk.UpdateWorldTransform();
                bool beforeFirst = Near(psk.FindBone("root")!.Rotation, 10f * deg, 1e-4f);
                pst.Seek(0.3); pst.Apply(psk); psk.UpdateWorldTransform();
                bool midLinear = Near(psk.FindBone("root")!.Rotation, 15f * deg, 1e-4f);
                pst.Seek(0.6); pst.Apply(psk); psk.UpdateWorldTransform();
                bool afterLast = Near(psk.FindBone("root")!.Rotation, 20f * deg, 1e-4f);
                check(beforeFirst && midLinear && afterLast,
                    "SKEL06I 关键帧边界（自定义首帧 0.2）：t=0.05<首帧 → 首值 10°；t=0.3 线性 → 15°；t=0.6≥末帧(once) → 末值 20°",
                    $"before={beforeFirst} mid={midLinear} after={afterLast}");
            }
            catch (Exception ex) { check(false, "SKEL06I 边界夹具异常", ex.GetType().Name + ": " + ex.Message); }
        }

        // ===== SKEL07–09：单轨状态机 / 事件边界 / 事件队列与派发 =====

        private static void StateMachineChecks(Action<bool, string, string> check)
        {
            float deg = MathF.PI / 180f;
            var data = SkeletonJsonReader.Parse(HeroJsonText(), "hero.skel", "Characters/hero");
            var atlas = SkeletonAtlasParser.Parse(HeroAtlasText(), "hero.atlas.skatlas");
            var sk = new Skeleton(data, atlas);
            var runTl = data.GetAnimation("run")!.Timelines.OfType<BoneTimeline>().First();
            var st = new SkeletalAnimationState(data);

            // SKEL07A — 初始 + SetAnimation
            bool initial = st.Current == null && st.Next == null && st.CurrentAnimationName == null && Near(st.TimeScale, 1f) && st.Events.Count == 0;
            var e = st.SetAnimation("run", true);
            bool setOk = initial && e != null && ReferenceEquals(st.Current, e) && st.CurrentAnimationName == "run"
                && e!.AnimationName == "run" && ReferenceEquals(e.Animation, data.GetAnimation("run"))
                && e.Loop && e.TrackTime == 0d && Near(e.Duration, 0.4f) && !e.IsComplete
                && Near(e.Alpha, 1f) && Near(e.TimeScale, 1f) && e.Delay == 0f && st.Next == null && st.Events.Count == 0;
            check(setOk, "SKEL07A SkeletalAnimationState 初始：Current/Next=null；SetAnimation(run,loop) → Current=run、TrackTime=0、Duration=.4、Alpha/TimeScale=1、未完成、无队列/事件",
                $"current={st.CurrentAnimationName} t={e?.TrackTime} dur={e?.Duration} loop={e?.Loop}");

            // SKEL07B — Play 别名
            var pe = st.Play("idle", false);
            bool playAlias = pe != null && ReferenceEquals(st.Current, pe) && st.CurrentAnimationName == "idle" && !pe.Loop;
            check(playAlias, "SKEL07B Play 是 SetAnimation 别名：Play(idle,false) → Current=idle、Loop=false", "-");

            // SKEL07C — loop 推进/回绕（TrackTime 绝对、LocalTime 取模）
            st.SetAnimation("run", true);
            st.Update(0.1);
            bool adv1 = Near(st.Current!.TrackTime, 0.1, 1e-9) && Near(st.Current.LocalTime, 0.1, 1e-9);
            st.Update(0.35);
            bool wrapped = Near(st.Current!.TrackTime, 0.45, 1e-9) && Near(st.Current.LocalTime, 0.05, 1e-9) && !st.Current.IsComplete;
            st.Apply(sk); sk.UpdateWorldTransform();
            bool poseAfterWrap = Near(sk.FindBone("arm")!.Rotation, runTl.EvaluateRaw(0.05), 2e-4f);
            check(adv1 && wrapped && poseAfterWrap,
                "SKEL07C loop 推进：Update(.1)→TrackTime=.1；再 Update(.35)→TrackTime=.45（绝对累计）LocalTime=.05（取模）、未完成；Apply 后 arm.rotation=EvaluateRaw(.05)",
                $"tt={st.Current!.TrackTime:F3} local={st.Current.LocalTime:F3} rot={sk.FindBone("arm")!.Rotation * 180f / MathF.PI:F4}°");

            // SKEL07D — once：夹到 duration、IsComplete、停末帧、重复 Update 不变
            st.SetAnimation("run", false);
            st.Update(0.5);
            bool once1 = st.Current != null && Near(st.Current.TrackTime, 0.4, 1e-9) && Near(st.Current.LocalTime, 0.4, 1e-9) && st.Current.IsComplete && st.Next == null;
            st.Apply(sk); sk.UpdateWorldTransform();
            bool lastPose = Near(sk.FindBone("arm")!.Rotation, -30f * deg, 2e-4f);
            st.Update(0.2);
            bool onceStay = Near(st.Current!.TrackTime, 0.4, 1e-9) && st.Current.IsComplete;
            check(once1 && lastPose && onceStay,
                "SKEL07D once：Update(.5) 后 TrackTime 夹到 .4、IsComplete=true、LocalTime=.4、停末帧（arm=-30°）；再 Update(.2) 时间不变",
                $"tt={st.Current!.TrackTime:F3} complete={st.Current.IsComplete}");

            // SKEL07E — AddAnimation 队列 + delay
            st.SetAnimation("run", false);
            var queued = st.AddAnimation("idle", 0.1f, true);
            bool queuedOk = queued != null && ReferenceEquals(st.Next, queued) && queued!.AnimationName == "idle" && Near(queued.Delay, 0.1f) && queued.Loop && Near(st.Current!.TrackTime, 0d, 1e-9);
            st.Update(0.4); // run 结束 → idle 成为 Current，delay 尚未消耗
            bool becameCurrent = st.Current != null && st.Current.AnimationName == "idle" && st.Next == null && Near(st.Current.TrackTime, 0d, 1e-9) && Near(st.Current.Delay, 0.1f);
            st.Update(0.1); // 消耗完 delay 的 .1s
            bool delayPending = st.Current!.AnimationName == "idle" && Near(st.Current.TrackTime, 0d, 1e-9);
            st.Update(0.05); // 开始推进
            bool delayedAdvance = Near(st.Current.TrackTime, 0.05, 1e-9);
            check(queuedOk && becameCurrent && delayPending && delayedAdvance,
                "SKEL07E AddAnimation(delay=.1) 队列：入 Next；Update(.4) 后 Current=idle 且 TrackTime=0；再 Update(.1) 仍在 delay 中 TrackTime=0；再 Update(.05) → TrackTime=.05",
                $"queued={queuedOk} current={becameCurrent} pending={delayPending} adv={delayedAdvance} tt={st.Current!.TrackTime:F3}");

            // SKEL07F — AddEmptyAnimation：边界处成为 Current；有后续则下一次 Update 跳过；无后续停留空条目→Apply 回 setup
            st.SetAnimation("run", false);
            st.AddEmptyAnimation(0f);
            st.AddAnimation("idle", 0f, false);
            st.Update(0.4);
            bool emptyAtBoundary = st.Current != null && st.Current.IsEmpty && st.Current.Animation == null;
            st.Update(0.01);
            bool emptySkipped = st.Current != null && st.Current.AnimationName == "idle";
            st.SetAnimation("run", false);
            st.AddEmptyAnimation(0.05f);
            st.Update(0.4);
            bool emptyCurrent = st.Current != null && st.Current.IsEmpty && st.Current.Animation == null;
            st.Update(0.05);
            bool emptyDone = st.Current != null && st.Current.IsComplete && st.Current.IsEmpty;
            st.Apply(sk); sk.UpdateWorldTransform();
            bool setupAfterEmpty = Near(sk.FindBone("arm")!.Rotation, 0f, 1e-6f) && Near(sk.FindBone("arm")!.X, 16f, 1e-6f);
            check(emptyAtBoundary && emptySkipped && emptyCurrent && emptyDone && setupAfterEmpty,
                "SKEL07F AddEmptyAnimation：run 结束同帧 Current=空条目(IsEmpty)，下一次 Update(.01) 跳过→idle；无后续时空条目 delay 完成后 IsComplete 并停留；Apply→setup（arm 旋转 0、X=16）",
                $"boundary={emptyAtBoundary} skipped={emptySkipped} emptyCurrent={emptyCurrent} done={emptyDone} setup={setupAfterEmpty}");

            // SKEL07G — ClearTrack(s) + TimeScale（state/entry）+ 未知动画异常
            st.SetAnimation("run", true);
            st.Update(0.1);
            st.ClearTrack();
            bool cleared = st.Current == null && st.Next == null && st.CurrentAnimationName == null;
            st.Apply(sk); sk.UpdateWorldTransform();
            bool setupAfterClear = Near(sk.FindBone("arm")!.Rotation, 0f, 1e-6f);
            st.SetAnimation("run", true);
            st.TimeScale = 2f;
            st.Update(0.05);
            bool stateScale = Near(st.Current!.TrackTime, 0.1, 1e-9);
            st.TimeScale = 0f;
            st.Update(0.5);
            bool zeroFreeze = Near(st.Current.TrackTime, 0.1, 1e-9);
            st.TimeScale = 1f;
            st.SetAnimation("idle", true);
            st.Current!.TimeScale = 2f;
            st.Update(0.1);
            bool entryScale = Near(st.Current.TrackTime, 0.2, 1e-9);
            st.Current.TimeScale = 0f;
            st.Update(0.2);
            bool entryZero = Near(st.Current.TrackTime, 0.2, 1e-9) && st.Current.TimeScale == 0f;
            bool throwsMissing = false;
            try { st.SetAnimation("ghost"); } catch (KeyNotFoundException) { throwsMissing = true; }
            bool addThrows = false;
            try { st.AddAnimation("ghost"); } catch (KeyNotFoundException) { addThrows = true; }
            check(cleared && setupAfterClear && stateScale && zeroFreeze && entryScale && entryZero && throwsMissing && addThrows,
                "SKEL07G ClearTrack→Current/Next null + Apply 回 setup；state.TimeScale=2 使 .05s→TrackTime=.1、=0 冻结；entry.TimeScale=2 同理、=0 冻结；未知动画 Set/AddAnimation 抛 KeyNotFoundException",
                $"stateScale={stateScale} zeroFreeze={zeroFreeze} entryScale={entryScale} entryZero={entryZero} throws={throwsMissing}/{addThrows}");

            // SKEL07H — Seek 语义（once 夹到 duration；loop 取模采样；不发事件）
            st.SetAnimation("run", false);
            st.Seek(9.0);
            bool seekClamp = Near(st.Current!.TrackTime, 0.4, 1e-9) && st.Current.IsComplete;
            st.SetAnimation("run", true);
            st.Seek(0.5);
            bool seekLoop = Near(st.Current!.TrackTime, 0.5, 1e-9) && Near(st.Current.LocalTime, 0.1, 1e-9) && !st.Current.IsComplete;
            st.Apply(sk); sk.UpdateWorldTransform();
            bool seekPose = Near(sk.FindBone("arm")!.Rotation, runTl.EvaluateRaw(0.1), 2e-4f);
            bool seekNoEvents = st.Events.Count == 0;
            check(seekClamp && seekLoop && seekPose && seekNoEvents,
                "SKEL07H Seek：once Seek(9) 夹到 .4 并 IsComplete；loop Seek(.5) TrackTime=.5/LocalTime=.1；Apply 取 .1 姿态；Seek 不产生事件",
                $"clamp={seekClamp} loop={seekLoop} pose={seekPose} events={st.Events.Count}");
        }

        private static void EventBoundaryChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroJsonText(), "hero.skel", "Characters/hero");
            var st = new SkeletalAnimationState(data);

            // SKEL08A — (0.05, 0.11] 跨 0.1 → 1 次；事件字段
            st.SetAnimation("run", true);
            st.Update(0.05);
            bool noEarly = st.Events.Count == 0;
            st.Update(0.06);
            bool one = st.Events.Count == 1;
            var ev = one ? st.Events[0] : default;
            bool fields = one && ev.Name == "OnFootstep" && Near((float)ev.Time, 0.1f, 1e-6f) && ev.IntValue == 1 && ev.FloatValue == 0f
                && ev.StringValue == "" && ev.ArgumentKind == ScriptEventArgumentKind.Int && Equals(ev.Argument, 1);
            check(noEarly && fields, "SKEL08A 事件区间 (last,time]：Update(.05) 无事件；再 Update(.06)（累计 .11）→ 1 条 OnFootstep@0.1，int=1，ArgumentKind=Int，Argument=1",
                $"count={st.Events.Count}" + (one ? " first=" + ev : ""));
            st.Events.Clear();

            // SKEL08B — 循环回绕：跨 0.4 后下一圈 0.1 再触发
            st.Update(0.2); // .11→.31 无
            st.Update(0.14); // .31→.45 跨 .4，新圈事件 .5 未到 → 0
            bool midWrap = st.Events.Count == 0;
            st.Update(0.06); // .45→.51 命中 .5 → 1 条（本地 Time=.1）
            bool wrapEvt = midWrap && st.Events.Count == 1 && st.Events[0].Name == "OnFootstep" && Near((float)st.Events[0].Time, 0.1f, 1e-6f);
            check(wrapEvt, "SKEL08B 循环回绕：(.11→.51] 跨 .4 不产生事件；再 (.51→.57] 命中第二圈 0.4+0.1=.5 → 1 条（Time=本地 .1）",
                $"midWrap={midWrap} count={st.Events.Count} tt={st.Current!.TrackTime:F3}");

            // SKEL08C — 单帧跨多圈逐圈补发
            st.SetAnimation("run", true);
            st.Update(0.25); // 0→.25 → .1 事件 1 条
            int firstLoop = st.Events.Count;
            st.Events.Clear();
            st.Update(0.85); // .25→1.10 → 命中 0.5（第1圈）与 0.9（第2圈）→ 2 条
            bool multi = firstLoop == 1 && st.Events.Count == 2 && st.Events[0].Name == "OnFootstep" && st.Events[1].Name == "OnFootstep"
                && Near((float)st.Events[0].Time, 0.1f, 1e-6f) && Near((float)st.Events[1].Time, 0.1f, 1e-6f);
            check(multi, "SKEL08C 单帧跨多圈：0→.25 得 1 条；.25→1.10 跨两圈（.5/.9）逐圈补发 2 条（Time 均为本地 .1）",
                $"first={firstLoop} multi={st.Events.Count}");

            // SKEL08D — timeScale=0 不推进不发；state.TimeScale=2 → .05s 走 .1s 命中事件
            st.SetAnimation("run", true);
            st.TimeScale = 0f;
            st.Update(0.5);
            bool zero = st.Events.Count == 0 && Near(st.Current!.TrackTime, 0d, 1e-9);
            st.TimeScale = 2f;
            st.Update(0.05);
            bool scaled = st.Events.Count == 1 && Near(st.Current!.TrackTime, 0.1, 1e-9);
            st.TimeScale = 1f;
            check(zero && scaled, "SKEL08D timeScale：state.TimeScale=0 → Update(.5) 不推进不发事件；设回 2 后 Update(.05) 有效时间 .1 → 命中 0.1 事件",
                $"zero={zero} scaled={scaled} events={st.Events.Count}");

            // SKEL08E — Seek 不发历史事件；之后按 (last,time] 正常
            st.SetAnimation("run", true); st.Events.Clear();
            st.Seek(0.3);
            bool seekQuiet = st.Events.Count == 0;
            st.Update(0.05); // .3→.35 无
            bool after1 = st.Events.Count == 0;
            st.Update(0.1); // .35→.45 跨 .4，下一圈 .5 未到 → 0
            bool after2 = st.Events.Count == 0;
            st.Update(0.1); // .45→.55 → .5 事件
            bool after3 = st.Events.Count == 1 && Near((float)st.Events[0].Time, 0.1f, 1e-6f);
            check(seekQuiet && after1 && after2 && after3, "SKEL08E Seek(.3) 不发历史事件；(.3→.35] 无、(.35→.45] 跨 .4 无、(.45→.55] 命中下一圈 .5 → 1 条",
                $"quiet={seekQuiet} a1={after1} a2={after2} a3={after3} count={st.Events.Count}");

            // SKEL08F — t=0 与 t=duration 事件（自定义夹具）
            const string evJson = "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},\"bones\":[{\"name\":\"root\"}],\"slots\":[],\"skins\":[{\"name\":\"default\",\"attachments\":{}}],\"events\":{\"OnFootstep\":{\"int\":1}},\"animations\":{\"ev\":{\"bones\":{\"root\":{\"rotate\":[{\"time\":0,\"value\":0},{\"time\":0.4,\"value\":10}]}},\"events\":[{\"time\":0,\"name\":\"OnFootstep\"},{\"time\":0.4,\"name\":\"OnFootstep\"}]}}}";
            var edata = SkeletonJsonReader.Parse(evJson, "ev.skel", "Ev");
            var est = new SkeletalAnimationState(edata);
            est.SetAnimation("ev", false);
            est.Update(0.001); // last=-1 → (-1,.001] → t=0 事件
            bool ev0 = est.Events.Count == 1 && Near((float)est.Events[0].Time, 0f, 1e-9f);
            est.Events.Clear();
            est.Update(0.4); // .001→.4 → t=.4 事件 + 完成
            bool evEnd = est.Events.Count == 1 && Near((float)est.Events[0].Time, 0.4f, 1e-6f) && est.Current!.IsComplete;
            check(ev0 && evEnd, "SKEL08F t=0 / t=duration 事件：首帧 Update(.001) 以 last=-1 触发 t=0；再 Update(.4) 到 .4 触发 t=duration 并完成",
                $"ev0={ev0} evEnd={evEnd} count={est.Events.Count}");
        }

        private static void EventDispatchChecks(Action<bool, string, string> check)
        {
            // 自定义事件定义：覆盖 None/int/float/string/Node/AnimationEvent 签名以及一个无处理器的名字。
            const string evJson = "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},\"bones\":[{\"name\":\"root\"}],\"slots\":[],\"skins\":[{\"name\":\"default\",\"attachments\":{}}],\"events\":{\"OnNoArg\":{},\"OnInt\":{\"int\":7},\"OnFloat\":{\"float\":1.5},\"OnString\":{\"string\":\"hi\"},\"OnNode\":{},\"OnAnimEvent\":{\"int\":3},\"OnUnknown\":{}}}";
            var edata = SkeletonJsonReader.Parse(evJson, "ev.skel", "Ev");

            // SKEL09A — EventData 参数种类
            EventData eNo = null!, eInt = null!, eFloat = null!, eStr = null!, eNode = null!, eAnim = null!, eUnknown = null!;
            bool kinds = edata.Events.Count == 7
                && edata.TryGetEvent("OnNoArg", out eNo) && eNo.ArgumentKind == ScriptEventArgumentKind.None && eNo.Argument == null
                && edata.TryGetEvent("OnInt", out eInt) && eInt.ArgumentKind == ScriptEventArgumentKind.Int && eInt.IntValue == 7 && Equals(eInt.Argument, 7)
                && edata.TryGetEvent("OnFloat", out eFloat) && eFloat.ArgumentKind == ScriptEventArgumentKind.Float && Near(eFloat.FloatValue, 1.5f, 1e-6f) && Equals(eFloat.Argument, 1.5f)
                && edata.TryGetEvent("OnString", out eStr) && eStr.ArgumentKind == ScriptEventArgumentKind.String && eStr.StringValue == "hi" && Equals(eStr.Argument, "hi")
                && edata.TryGetEvent("OnNode", out eNode) && eNode.ArgumentKind == ScriptEventArgumentKind.None
                && edata.TryGetEvent("OnAnimEvent", out eAnim) && eAnim.ArgumentKind == ScriptEventArgumentKind.Int && eAnim.IntValue == 3
                && edata.TryGetEvent("OnUnknown", out eUnknown) && eUnknown.ArgumentKind == ScriptEventArgumentKind.None;
            check(kinds, "SKEL09A EventData 参数种类：int→Int(7)、float→Float(1.5)、string→String(\"hi\")、全默认→None(Argument=null)；OnNode/OnUnknown 均 None",
                $"events={edata.Events.Count}");

            // SKEL09B — SkeletonEventDispatcher 六种签名
            var node = new Node("SkelEventProbe"); node.Enabled = true;
            var probe = node.AddComponent<SkeletalEventProbe>();
            var disp = new SkeletonEventDispatcher();
            bool directNoThrow = true;
            try
            {
                disp.Dispatch(node, new SkeletonEvent(eNo, 0.0));
                disp.Dispatch(node, new SkeletonEvent(eInt, 0.25));
                disp.Dispatch(node, new SkeletonEvent(eFloat, 0.25));
                disp.Dispatch(node, new SkeletonEvent(eStr, 0.25));
                disp.Dispatch(node, new SkeletonEvent(eNode, 0.25));
                disp.Dispatch(node, new SkeletonEvent(eAnim, 0.5));
            }
            catch (Exception ex) { directNoThrow = false; check(false, "SKEL09B Dispatch 抛异常", ex.GetType().Name + ": " + ex.Message); }
            bool direct = directNoThrow && probe.NoArgCalls == 1
                && probe.IntCalls == 1 && probe.IntValue == 7
                && probe.FloatCalls == 1 && Near(probe.FloatValue, 1.5f, 1e-5f)
                && probe.StringCalls == 1 && probe.StringValue == "hi"
                && probe.NodeCalls == 1 && ReferenceEquals(probe.NodeArg, node)
                && probe.AnimEventCalls == 1 && probe.LastAnimEvent.Name == "OnAnimEvent" && Near(probe.LastAnimEvent.Time, 0.5f, 1e-5f)
                && probe.LastAnimEvent.ArgumentKind == ScriptEventArgumentKind.Int && Equals(probe.LastAnimEvent.Argument, 3)
                && probe.FootstepCalls == 0;
            check(direct, "SKEL09B SkeletonEventDispatcher：0 参 / int / float / string / Node / AnimationEvent 六种签名命中；值/时间/ArgumentKind 正确（OnFootstep 未被误触）",
                $"noArg={probe.NoArgCalls} int={probe.IntCalls}/{probe.IntValue} float={probe.FloatCalls}/{probe.FloatValue} str={probe.StringCalls}/{probe.StringValue} node={probe.NodeCalls} anim={probe.AnimEventCalls}");

            // SKEL09C — 队列 + Drain（run 事件 → node 上的 OnFootstep(int)）
            var data = SkeletonJsonReader.Parse(HeroJsonText(), "hero.skel", "Characters/hero");
            var st = new SkeletalAnimationState(data);
            probe.ResetCounts();
            st.SetAnimation("run", true);
            st.Update(0.05);
            st.Update(0.06);
            bool queueOk = st.Events.Count == 1 && st.Events[0].Name == "OnFootstep" && st.Events.ToArray().Length == 1;
            var ae = st.Events.Count == 1 ? st.Events[0].ToAnimationEvent() : default;
            int drained = disp.Drain(node, st.Events);
            bool drainOk = drained == 1 && st.Events.Count == 0 && probe.FootstepCalls == 1 && probe.FootstepValue == 1
                && ae.Name == "OnFootstep" && Near(ae.Time, 0.1f, 1e-5f) && ae.ArgumentKind == ScriptEventArgumentKind.Int && Equals(ae.Argument, 1);
            check(queueOk && drainOk, "SKEL09C 事件队列 + Drain：Update 入队 1 条（Count/this[0]/ToArray，ToAnimationEvent 字段一致）；Drain 返回 1、队列 Clear、probe.OnFootstep(1) 命中",
                $"drained={drained} footstep={probe.FootstepCalls}/{probe.FootstepValue} left={st.Events.Count}");

            // SKEL09D — 未知事件/空节点不抛；静态 DispatchOnce；Clear
            bool hardening = true;
            try
            {
                disp.Dispatch(node, new SkeletonEvent(eUnknown, 0.0));
                disp.Dispatch(node, new SkeletonEvent(eUnknown, 0.1));
                disp.Dispatch(null, new SkeletonEvent(eUnknown, 0.2));
                SkeletonEventDispatcher.DispatchOnce(node, new SkeletonEvent(eInt, 0.3));
            }
            catch (Exception ex) { hardening = false; check(false, "SKEL09D 未知事件/空节点异常", ex.GetType().Name + ": " + ex.Message); }
            bool hardeningOk = hardening && probe.IntCalls == 1 && probe.IntValue == 7 && probe.FootstepCalls == 1;
            check(hardeningOk, "SKEL09D 无处理器事件 / null 节点不抛异常（告警去重）；静态 DispatchOnce 首次命中 OnInt → IntCalls=1",
                $"intCalls={probe.IntCalls} footstep={probe.FootstepCalls}");

            // SKEL09E — 队列 Clear 与多次事件
            st.Update(0.39); // .11→.50 → 命中 .5 事件 1 条
            bool hasEvent = st.Events.Count == 1;
            st.Events.Clear();
            bool cleared = st.Events.Count == 0 && st.Events.Count == 0;
            check(hasEvent && cleared, "SKEL09E 事件队列 Clear：下一圈事件再入队 1 条 → Clear 后 Count=0", $"has={hasEvent} cleared={cleared}");
        }

        // ===== SKEL10–12：资源加载/引用计数、SceneSkeletonBinder、SkeletonRenderer + Installer =====

        private static ResourceManager CreateSkeletalResourceManager()
        {
            var rm = new ResourceManager { AllowAbsoluteUris = true };
            rm.Initialize();
            var manifest = new AssetManifest
            {
                basePath = "",
                assets = new List<AssetManifestEntry>
                {
                    new() { name = "Characters/hero", type = "SkeletonData", uri = FixturePath("hero.skel") },
                    new() { name = "Characters/hero.atlas", type = "SkeletonAtlas", uri = FixturePath("hero.atlas.skatlas") },
                },
            };
            ManifestParser.Apply(manifest, rm);
            return rm;
        }

        /// <summary>SKEL10 — 清单别名 → loader → ResourceManager.Load；引用计数共享/归零重建/错类型。</summary>
        private static void LoaderChecks(Action<bool, string, string> check)
        {
            bool aliasOk = ManifestParser.TryResolveAlias("SkeletonData", out Type a1) && a1 == typeof(SkeletonData)
                && ManifestParser.TryResolveAlias("SkeletonAtlas", out Type a2) && a2 == typeof(SkeletonAtlas);

            var rm = CreateSkeletalResourceManager();
            try
            {
                var data = rm.Load<SkeletonData>("Characters/hero");
                var atlas = rm.Load<SkeletonAtlas>("Characters/hero.atlas");
                bool loadOk = aliasOk && data != null && atlas != null
                    && data!.Name == "hero" && data.AtlasName == "Characters/hero.atlas" && data.Bones.Count == 2 && data.Slots.Count == 2
                    && data.GetAnimation("run") is { } run && Math.Abs(run.Duration - 0.4) < 1e-9 && run.KeyframeCount == 5
                    && atlas!.Name == "hero.atlas" && atlas.Pages.Count == 1 && atlas.RegionCount == 2
                    && atlas.Pages[0].Name == "Characters/hero_tex" && atlas.HasRegion("body") && atlas.HasRegion("tip");
                check(loadOk,
                    "SKEL10A 清单别名 → loader → ResourceManager.Load：以清单类型名 SkeletonData/SkeletonAtlas 装载 handler：data.Name=hero/2 骨/2 slot/run=.4s/5 帧；atlas.Name=hero.atlas/1 页/2 region",
                    $"name={data?.Name} atlasName={atlas?.Name} pages={atlas?.Pages.Count}");
                rm.Release("Characters/hero");
                rm.Release("Characters/hero.atlas");
            }
            catch (Exception ex) { check(false, "SKEL10A 加载异常", ex.GetType().Name + ": " + ex.Message); }

            try
            {
                // 引用计数：Load 两次共享；Release 一次仍活；归零后重建新实例
                var a = rm.Load<SkeletonData>("Characters/hero");   // 1
                var b = rm.Load<SkeletonData>("Characters/hero");   // 2
                bool shared = ReferenceEquals(a, b);
                rm.Release("Characters/hero");                      // 1
                var c = rm.Load<SkeletonData>("Characters/hero");   // 2
                bool stillAlive = ReferenceEquals(c, a);
                rm.Release("Characters/hero"); rm.Release("Characters/hero"); // 0 → disposed
                var d = rm.Load<SkeletonData>("Characters/hero");   // 重建新实例（1）
                bool rebuilt = !ReferenceEquals(d, a) && d.Bones.Count == 2;
                bool wrongType = false;
                try { rm.Load<SkeletonAtlas>("Characters/hero"); } catch (InvalidOperationException) { wrongType = true; }
                check(shared && stillAlive && rebuilt && wrongType,
                    "SKEL10B ResourceManager 引用计数（SkeletonData）：两次 Load 同一实例；Release 一次后仍同一；再 Release 两次归零 → 下次 Load 重建新实例；Load 错类型抛 InvalidOperationException",
                    $"shared={shared} alive={stillAlive} rebuilt={rebuilt} wrongType={wrongType}");

                var at1 = rm.Load<SkeletonAtlas>("Characters/hero.atlas");   // 1
                var at2 = rm.Load<SkeletonAtlas>("Characters/hero.atlas");   // 2
                bool atShared = ReferenceEquals(at1, at2) && at1.Pages.Count == 1;
                rm.Release("Characters/hero.atlas"); rm.Release("Characters/hero.atlas"); // 0
                var at3 = rm.Load<SkeletonAtlas>("Characters/hero.atlas");   // 新实例
                bool atRebuilt = !ReferenceEquals(at1, at3) && at3.RegionCount == 2;
                check(atShared && atRebuilt,
                    "SKEL10C ResourceManager 引用计数（SkeletonAtlas）：两次 Load 共享；Release 归零后重建新实例（2 region）",
                    $"shared={atShared} rebuilt={atRebuilt}");
            }
            catch (Exception ex) { check(false, "SKEL10B/C 引用计数异常", ex.GetType().Name + ": " + ex.Message); }
            finally { rm.Clear(); }
        }

        /// <summary>SKEL11 — SceneSkeletonBinder：空参守卫、绑定+AutoPlay、失败保留旧绑定、幂等、移除释放。</summary>
        private static void BinderChecks(Action<bool, string, string> check)
        {
            bool guards = false;
            try
            {
                SceneSkeletonBinder.Bind(null, null, null);
                guards = !SceneSkeletonBinder.BindOne(null, null) && !SceneSkeletonBinder.BindOne(null, new SkeletonRenderer());
            }
            catch (Exception ex) { check(false, "SKEL11A 空参守卫异常", ex.GetType().Name + ": " + ex.Message); }
            check(guards, "SKEL11A SceneSkeletonBinder 空参守卫：Bind(null,null)/BindOne(null,..) 不抛且返回 false", "-");

            var rm = CreateSkeletalResourceManager();
            try
            {
                var node = new Node("SkelBinderProbe") { Enabled = true };
                var r = node.AddComponent<SkeletonRenderer>();
                r.SkeletonAsset = "Characters/hero"; r.InitialAnimation = "run"; r.Loop = true; r.AutoPlay = true;
                var warns = new List<string>();
                bool b1 = SceneSkeletonBinder.BindOne(rm, r, warns);
                var d1 = r.Data; var sk1 = r.Skeleton; var st1 = r.AnimationState;
                bool bound = b1 && r.IsBound && d1 != null && r.Atlas != null && sk1 != null && st1 != null
                    && d1!.Bones.Count == 2 && r.Atlas!.Pages.Count == 1 && r.PageTextures.Count == 1 && r.PageTextures[0] == null
                    && warns.Any(w => w.Contains("hero_tex"));
                bool auto = st1 != null && st1.Current != null && st1.Current.AnimationName == "run"
                    && sk1 != null && Near(sk1.FindBone("arm")!.Rotation, -30f * (MathF.PI / 180f), 2e-4f);
                check(bound && auto,
                    "SKEL11B BindOne(rm, SkeletonRenderer)：载入 Data/Atlas（缺页纹理→告警、PageTextures=[null]）；AutoPlay+InitialAnimation=run → Current=run、arm=-30°",
                    $"bound={bound} auto={auto} warns={warns.Count} pages={r.PageTextures.Count}");

                // 失败保留旧绑定
                r.SkeletonAsset = "Characters/ghost";
                var warns2 = new List<string>();
                bool missing = SceneSkeletonBinder.BindOne(rm, r, warns2);
                bool preserved = !missing && ReferenceEquals(r.Data, d1) && warns2.Count > 0;
                r.SkeletonAsset = "Characters/hero";
                check(preserved,
                    "SKEL11C 绑定失败保留旧绑定：SkeletonAsset 指向不存在资产 → BindOne=false、Data 仍为旧实例、warnings 非空",
                    $"missing={missing} preserved={preserved} warns={warns2.Count}");

                // 幂等 + 引用计数（只 +1）
                bool b2 = SceneSkeletonBinder.BindOne(rm, r, warns);
                bool idem = b2 && ReferenceEquals(r.Data, d1) && ReferenceEquals(r.Skeleton, sk1) && ReferenceEquals(r.AnimationState, st1);
                rm.Release("Characters/hero"); // 若只 1 引用 → 归零 dispose
                var reloaded = rm.Load<SkeletonData>("Characters/hero");
                bool singleRef = !ReferenceEquals(reloaded, d1);
                check(idem && singleRef,
                    "SKEL11D 幂等：第二次 BindOne 返回 true 且 Data/Skeleton/AnimationState 实例不变；Release 一次后 Load 得到新实例 ⇒ 绑定只持有 1 次引用（未重复计数）",
                    $"idem={idem} singleRef={singleRef}");
            }
            catch (Exception ex) { check(false, "SKEL11B–D 绑定异常", ex.GetType().Name + ": " + ex.Message); }
            finally { rm.Clear(); }

            // 组件移除 → UnloadContentCore → Release
            var rm2 = CreateSkeletalResourceManager();
            try
            {
                var node2 = new Node("SkelBinderTeardown") { Enabled = true };
                var r2 = node2.AddComponent<SkeletonRenderer>();
                r2.SkeletonAsset = "Characters/hero"; r2.AutoPlay = false;
                bool b = SceneSkeletonBinder.BindOne(rm2, r2);
                var d2 = r2.Data;
                node2.RemoveComponent<SkeletonRenderer>();
                var reloaded2 = rm2.Load<SkeletonData>("Characters/hero");
                bool released = b && d2 != null && !ReferenceEquals(reloaded2, d2) && reloaded2.Bones.Count == 2;
                check(released,
                    "SKEL11E 组件移除（RemoveComponent→UnloadContentCore）释放 Data/Atlas 引用：再 Load 得到新实例（原引用计数归零）",
                    $"b={b} released={released}");
            }
            catch (Exception ex) { check(false, "SKEL11E 组件移除释放异常", ex.GetType().Name + ": " + ex.Message); }
            finally { rm2.Clear(); }
        }

        /// <summary>SKEL12 — SkeletonRenderer 绑定/播放/Update/EventTriggered、Installer 空守卫、初始统计、嵌入 shader。</summary>
        private static void RendererChecks(Action<bool, string, string> check)
        {
            float deg = MathF.PI / 180f;
            var data = SkeletonJsonReader.Parse(HeroJsonText(), "hero.skel", "Characters/hero");
            var atlas = SkeletonAtlasParser.Parse(HeroAtlasText(), "hero.atlas.skatlas");

            // SKEL12A — BindData + AutoPlay
            var r = new SkeletonRenderer();
            r.SkeletonAsset = "Characters/hero"; r.InitialAnimation = "run"; r.Loop = true; r.AutoPlay = true;
            bool bind = r.BindData(data, atlas);
            bool aOk = bind && r.IsBound && ReferenceEquals(r.Data, data) && ReferenceEquals(r.Atlas, atlas)
                && r.Skeleton != null && ReferenceEquals(r.Skeleton.Data, data) && r.AnimationState != null
                && r.AnimationState.Current != null && r.AnimationState.Current.AnimationName == "run"
                && Near(r.Skeleton.FindBone("arm")!.Rotation, -30f * deg, 2e-4f) && r.FindBone("arm") != null;
            check(aOk,
                "SKEL12A SkeletonRenderer.BindData：建立 Skeleton/AnimationState；AutoPlay + InitialAnimation=run → Current=run、ApplyPose 后 arm=-30°",
                $"bind={bind} current={r.AnimationState?.Current?.AnimationName} rot={(r.Skeleton != null ? r.Skeleton.FindBone("arm")!.Rotation * 180f / MathF.PI : 0f):F3}°");

            // SKEL12A2 — 2026-12-22：默认 Anchor 必须是 Center（旧实现 _pivot=null 时先显示 Center，捕获 bounds 后实际变底部）
            r.Skeleton!.SetToSetupPose(); r.Skeleton.UpdateWorldTransform();
            r.TryGetLocalContentBounds(out var heroBounds);
            Vector2 heroCenter = new Vector2(heroBounds.X + heroBounds.Width * 0.5f, heroBounds.Y + heroBounds.Height * 0.5f);
            bool anchorCenter = r.Anchor == StoneEngine.Rendering.Sprites.PivotPreset.Center
                && Vector2.Distance(r.AnchorPoint, heroCenter) < 1e-3f && heroCenter != Vector2.Zero;
            check(anchorCenter,
                "SKEL12A2 SkeletonRenderer 默认 Anchor=Center 且 AnchorPoint=setup 内容包围盒中心（不再先显示 Center、实际落到底部/原点）",
                $"anchor={r.Anchor} point={r.AnchorPoint} center={heroCenter}");
            r.ApplyPose();

            // SKEL12B — Play/Seek/AddAnimation/CrossFade/ClearTrack
            try
            {
                var idleEntry = r.Play("idle", true);
                r.Seek(0.5);
                bool idleOk = idleEntry != null && r.AnimationState!.Current!.AnimationName == "idle" && Near(r.Skeleton!.FindBone("root")!.Rotation, 4f * deg, 2e-4f);
                r.Play("run", true); r.Seek(0.1);
                bool runOk = Near(r.Skeleton!.FindBone("arm")!.Rotation, 18.144203f * deg, 3e-4f);
                var add = r.AddAnimation("idle", 0.2f, true);
                bool addOk = add != null && r.AnimationState!.Next != null && r.AnimationState.Next.AnimationName == "idle" && Near(r.AnimationState.Next.Delay, 0.2f, 1e-6f);
                bool ghost = r.Play("ghost") == null;
                var cf = r.CrossFade("idle", 0.1f);
                bool cross = cf != null && r.AnimationState!.Current!.AnimationName == "idle" && r.AnimationState.Current.Loop;
                r.ClearTrack();
                bool cleared = r.AnimationState!.Current == null && r.AnimationState.Next == null
                    && Near(r.Skeleton!.FindBone("arm")!.Rotation, 0f, 1e-6f) && Near(r.Skeleton.FindBone("root")!.Rotation, 0f, 1e-6f);
                check(idleOk && runOk && addOk && ghost && cross && cleared,
                    "SKEL12B SkeletonRenderer 播放 API：Play(idle)+Seek(.5)→root=4°；Play(run)+Seek(.1)→arm=18.144203°；AddAnimation(idle,.2)→Next；Play(ghost)=null；CrossFade 暂等价 Play(idle,loop)；ClearTrack→回 setup",
                    $"idle={idleOk} run={runOk} add={addOk} ghost={ghost} cross={cross} cleared={cleared}");
            }
            catch (Exception ex) { check(false, "SKEL12B 播放 API 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL12C — 属性/设置 API
            try
            {
                r.Play("run", true); r.Seek(0.0);
                bool find = r.FindBone("arm") != null && r.FindBone("ghost") == null
                    && NearV(r.BoneToWorld("arm", Vector2.Zero), new Vector2(16f, 16f), 2e-4f)
                    && r.TryBoneToWorld("arm", new Vector2(0f, 0f), out var w2) && NearV(w2, new Vector2(16f, 16f), 2e-4f)
                    && !r.TryBoneToWorld("ghost", Vector2.Zero, out _)
                    && NearV(r.BoneToWorld("ghost", new Vector2(3f, 4f)), new Vector2(3f, 4f));
                bool att = r.SetAttachment("body", null) && r.Skeleton!.FindSlot("body")!.Attachment == null && !r.SetAttachment("ghost", "x");
                bool col = r.SetSlotColor("body", Color.Red) && r.Skeleton!.FindSlot("body")!.Color == Color.Red && !r.SetSlotColor("ghost", Color.Red);
                bool skin = r.SetSkin("default") && r.SkinName == "default" && !r.SetSkin("armored");
                check(find && att && col && skin,
                    "SKEL12C SkeletonRenderer：FindBone/BoneToWorld(arm,(0,0))=(16,16)/TryBoneToWorld/ghost 原样返回；SetAttachment(body,null) 清空；SetSlotColor(body,Red)；SetSkin(default)=true / 未知皮肤=false",
                    $"find={find} att={att} col={col} skin={skin}");
            }
            catch (Exception ex) { check(false, "SKEL12C 属性/设置 API 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL12D–F — Update / TimeScale / ManualTick / EventTriggered + dispatcher 端到端
            try
            {
                var node = new Node("SkelRendererUpdateProbe") { Enabled = true };
                var rr = node.AddComponent<SkeletonRenderer>();
                var probe = node.AddComponent<SkeletalEventProbe>();
                rr.Enabled = true;
                rr.BindData(data, atlas);
                rr.Play("run", true);
                var fired = new List<SkeletonEvent>();
                rr.EventTriggered += e => fired.Add(e);
                rr.Update(0.05f);
                bool noEvt = fired.Count == 0 && Near(rr.AnimationState!.Current!.TrackTime, 0.05, 1e-9)
                    && Near(rr.Skeleton!.FindBone("arm")!.Rotation, data.GetAnimation("run")!.Timelines.OfType<BoneTimeline>().First().EvaluateRaw(0.05), 2e-4f);
                rr.Update(0.06f);
                bool evtFired = fired.Count == 1 && fired[0].Name == "OnFootstep" && fired[0].IntValue == 1 && Near((float)fired[0].Time, 0.1f, 1e-6f)
                    && probe.FootstepCalls == 1 && probe.FootstepValue == 1 && rr.AnimationState.Events.Count == 0
                    && Near(rr.AnimationState.Current!.TrackTime, 0.11, 1e-6);
                check(noEvt && evtFired,
                    "SKEL12D SkeletonRenderer.Update：Update(.05)→TrackTime=.05、姿态=EvaluateRaw(.05)、无事件；Update(.06)（累计 .11）→ EventTriggered 1 条 OnFootstep@.1 + 节点 probe.OnFootstep(1) 命中 + 队列 Drain 清零",
                    $"noEvt={noEvt} fired={fired.Count} probeCalls={probe.FootstepCalls} q={rr.AnimationState.Events.Count}");

                // TimeScale 2×
                rr.Play("run", true); fired.Clear(); probe.ResetCounts();
                rr.TimeScale = 2f;
                rr.Update(0.05f);
                bool ts = Near(rr.AnimationState!.Current!.TrackTime, 0.1, 1e-6) && fired.Count == 1 && probe.FootstepCalls == 1;
                rr.TimeScale = 1f;
                check(ts, "SKEL12E SkeletonRenderer.TimeScale=2：Update(.05) → TrackTime=.1（有效时间 .1）并触发 0.1 事件",
                    $"tt={rr.AnimationState!.Current!.TrackTime:F3} fired={fired.Count}");

                // ManualTick：节点驱动 Update 不推进；手动 Update(dt) 仍推进；取消后节点驱动恢复
                rr.Play("run", true); fired.Clear(); probe.ResetCounts();
                rr.ManualTick = true;
                var gt = new GameTime(TimeSpan.FromSeconds(0.1), TimeSpan.FromSeconds(0.1));
                ((IUpdatableDriver)rr).Update(gt);
                bool hold = Near(rr.AnimationState!.Current!.TrackTime, 0d, 1e-6) && fired.Count == 0;
                rr.Update(0.05f);
                bool manualStep = Near(rr.AnimationState!.Current!.TrackTime, 0.05, 1e-6);
                rr.ManualTick = false;
                ((IUpdatableDriver)rr).Update(gt);
                bool driverAdv = Near(rr.AnimationState!.Current!.TrackTime, 0.15, 1e-6);
                check(hold && manualStep && driverAdv,
                    "SKEL12F ManualTick：=true 时 IUpdatableDriver.Update(.1s) 不推进；手动 Update(.05) 推进到 .05；=false 后驱动 Update(.1s) → .15",
                    $"hold={hold} manualStep={manualStep} driverAdv={driverAdv} tt={rr.AnimationState!.Current!.TrackTime:F3}");
            }
            catch (Exception ex) { check(false, "SKEL12D–F Update 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL12G — Installer null 守卫 / 初始统计 / 嵌入 shader 字节
            try
            {
                bool inst = SkeletalRendererInstaller.EnsureInstalled(null) == null && SkeletalRendererInstaller.EnsureInstalled(null) == null;
                var mr = new SkeletalMeshRenderer();
                bool stats0 = mr.LastFrameSkeletons == 0 && mr.Vertices == 0 && mr.Triangles == 0 && mr.Segments == 0
                    && mr.DrawCalls == 0 && mr.RebuiltMeshes == 0 && mr.SkippedDrawItems == 0;
                bool shader = SkeletalShaderAssets.TryLoadBytes(out byte[] mgfx, out string? shaderErr) && mgfx != null && mgfx.Length > 0
                    && mgfx[0] == (byte)'M' && mgfx[1] == (byte)'G' && mgfx[2] == (byte)'F' && mgfx[3] == (byte)'X';
                check(inst && stats0 && shader,
                    "SKEL12G SkeletalRendererInstaller.EnsureInstalled(null)=null（幂等空守卫）；SkeletalMeshRenderer 初始统计全 0；SkeletalShaderAssets.TryLoadBytes 读到嵌入 skeletal.mgfxo 且 magic=MGFX",
                    $"inst={inst} stats0={stats0} shader={shader} bytes={(shader ? mgfx!.Length : 0)}");
            }
            catch (Exception ex) { check(false, "SKEL12G installer/shader 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        // ===== P2-A：多皮肤 / MeshAttachment / 蒙皮 / 渲染数据（SKEL13+） =====

        private static string HeroMeshJsonText() => File.ReadAllText(FixturePath("hero_mesh.skel"));
        private static string HeroMeshAtlasText() => File.ReadAllText(FixturePath("hero_mesh.atlas.skatlas"));

        /// <summary>最小 P2-A mesh 文档：3 骨(root,arm,hand)、1 槽 m(bone root, attachment "mesh")、default 皮肤仅含 mesh 附件。</summary>
        private static string MeshDoc(string meshAttachmentJson)
            => "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},"
             + "\"bones\":[{\"name\":\"root\"},{\"name\":\"arm\",\"parent\":\"root\",\"x\":10,\"y\":20,\"rotation\":30,\"scaleX\":1.2,\"scaleY\":0.8,\"shearX\":10},{\"name\":\"hand\",\"parent\":\"arm\",\"x\":30,\"y\":0,\"rotation\":-15}],"
             + "\"slots\":[{\"name\":\"m\",\"bone\":\"root\",\"attachment\":\"mesh\"}],"
             + "\"skins\":[{\"name\":\"default\",\"attachments\":{\"m\":{\"mesh\":" + meshAttachmentJson + "}}}]}";

        /// <summary>SKEL13 — 多皮肤解析/默认皮肤位置/查找（活动→default 回退）/SetSkin 重解析/SetAttachment/动画切 mesh。</summary>
        private static void MultiSkinChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroMeshJsonText(), "hero_mesh.skel", "Characters/hero_mesh");
            var atlas = SkeletonAtlasParser.Parse(HeroMeshAtlasText(), "hero_mesh.atlas.skatlas");
            SkinData altSkin = null!;

            // SKEL13A — hero_mesh 多皮肤解析（skins=[alt,default]，default 不在第 0 位）
            bool skinsOrder = data.Skins.Count == 2 && data.Skins[0].Name == "alt" && data.Skins[1].Name == "default"
                && data.DefaultSkin != null && ReferenceEquals(data.DefaultSkin, data.Skins[1])
                && data.TryGetSkin("alt", out altSkin) && ReferenceEquals(altSkin, data.Skins[0])
                && ReferenceEquals(data.GetSkin("default"), data.DefaultSkin) && data.GetSkin("ghost") == null && !data.TryGetSkin("ghost", out _);
            bool counts = data.Bones.Count == 3 && data.Slots.Count == 3 && data.Animations.Count == 1 && data.Events.Count == 0
                && data.DefaultSkin!.AttachmentCount == 4 && altSkin!.AttachmentCount == 1;
            bool regionReq = data.RequiredAtlasRegions.Count == 4
                && new HashSet<string>(data.RequiredAtlasRegions).SetEquals(new[] { "cloak", "cloak_alt", "badge", "tag" })
                && data.RequiredAtlasRegions[0] == "cloak_alt";
            bool dataTypes = data.DefaultSkin.TryGetAttachmentData("cloak", "cloak", out var cd) && cd is MeshAttachmentData cdm
                && cdm.Weighted && cdm.VertexCount == 4 && cdm.Path == "cloak" && cdm.Triangles.Count == 6 && cdm.Hull.Count == 4
                && Near(cdm.Width, 32f) && Near(cdm.Height, 32f)
                && data.DefaultSkin.TryGetAttachmentData("cloak", "cloak_alt", out var cda) && cda is MeshAttachmentData cdam && !cdam.Weighted && cdam.VertexCount == 3 && cdam.Path == "cloak_alt"
                && data.DefaultSkin.TryGetAttachmentData("badge", "badge", out var bd) && bd is MeshAttachmentData bdm && !bdm.Weighted && bdm.VertexCount == 4
                && data.DefaultSkin.TryGetAttachmentData("tag", "tag", out var td) && td is RegionAttachmentData
                && data.DefaultSkin.TryGetAttachment("tag", "tag", out RegionAttachmentData tagRegion) && Near(tagRegion.X, 6f) && Near(tagRegion.Width, 8f)
                && !data.DefaultSkin.TryGetAttachment("cloak", "cloak", out RegionAttachmentData _)
                && altSkin.TryGetAttachmentData("cloak", "cloak", out var acd) && acd is MeshAttachmentData acdm && !acdm.Weighted && acdm.VertexCount == 3
                && acdm.Path == "cloak_alt" && acdm.Color == new Color(255, 128, 128, 255);
            check(skinsOrder && counts && regionReq && dataTypes,
                "SKEL13A hero_mesh 多皮肤：skins=[alt,default] 且 DefaultSkin=skins[1]（位置不限）；default 4 附件/alt 1；RequiredAtlasRegions 4 个且首项 cloak_alt；AttachmentData 联合（mesh/region）与 P1 TryGetAttachment 兼容",
                $"skins={data.Skins.Count} default={data.DefaultSkin?.Name} attach={data.DefaultSkin?.AttachmentCount}/{altSkin?.AttachmentCount} req=[{string.Join(",", data.RequiredAtlasRegions)}]");

            // 内联多皮肤：alt 在 [0]、default 在 [1]；动画只引用 alt 的附件 b；setup=a(default)
            const string multiDoc = "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},"
                + "\"bones\":[{\"name\":\"root\"}],"
                + "\"slots\":[{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"a\"}],"
                + "\"skins\":["
                + "{\"name\":\"alt\",\"attachments\":{\"s\":{\"b\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}}},"
                + "{\"name\":\"default\",\"attachments\":{\"s\":{\"a\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}}}"
                + "],"
                + "\"animations\":{\"x\":{\"slots\":{\"s\":{\"attachment\":[{\"time\":0,\"name\":\"b\"}]}}}}}";

            try
            {
                var d2 = SkeletonJsonReader.Parse(multiDoc, "multi.skel", "Multi");
                bool reordered = d2.Skins.Count == 2 && d2.DefaultSkin != null && d2.DefaultSkin.Name == "default" && d2.Skins[0].Name == "alt"
                    && d2.TryGetSkin("alt", out _) && d2.DefaultSkin.AttachmentCount == 1;
                check(reordered, "SKEL13B 内联多皮肤：alt 位于 [0] 时 DefaultSkin 仍为 default（非 index0）；动画 attachment 名 b 仅在 alt 的该 slot 可解析 → 加载接受",
                    $"skins=[{string.Join(",", d2.Skins.Select(s => s.Name))}] default={d2.DefaultSkin?.Name}");
            }
            catch (Exception ex) { check(false, "SKEL13B 内联多皮肤解析异常", ex.GetType().Name + ": " + ex.Message); }

            ExpectSkelError(check, "SKEL13C 缺 default 皮肤（alt/other）→ MISSING_FIELD@skins",
                multiDoc.Replace("\"name\":\"default\"", "\"name\":\"other\""), "MISSING_FIELD", "skins");
            ExpectSkelError(check, "SKEL13D 皮肤名重复（alt 改名 default → 两个 default）→ DUPLICATE_NAME@skins[i].name",
                multiDoc.Replace("\"name\":\"alt\"", "\"name\":\"default\""), "DUPLICATE_NAME", "skins");
            ExpectSkelError(check, "SKEL13E 皮肤引用不存在的 slot → REF_NOT_FOUND",
                multiDoc.Replace("\"attachments\":{\"s\":{\"b\"", "\"attachments\":{\"ghost\":{\"b\""), "REF_NOT_FOUND", "ghost");
            ExpectSkelError(check, "SKEL13F 动画 attachment 在 default 与所有皮肤都不存在 → ATTACHMENT_NOT_FOUND",
                multiDoc.Replace("[{\"time\":0,\"name\":\"b\"}]", "[{\"time\":0,\"name\":\"nowhere\"}]"), "ATTACHMENT_NOT_FOUND", "animations.x.slots.s.attachment[0].name");
            ExpectSkelError(check, "SKEL13G setup slot.attachment=b 仅在 alt 有（default 无）→ ATTACHMENT_NOT_FOUND@slots[0].attachment",
                multiDoc.Replace("\"bone\":\"root\",\"attachment\":\"a\"", "\"bone\":\"root\",\"attachment\":\"b\""), "ATTACHMENT_NOT_FOUND", "slots[0].attachment");

            // SKEL13H — SetSkin：活动优先 + default 回退；未知皮肤不变；null→default；SetToSetupPose 不改 ActiveSkin
            try
            {
                var sk = new Skeleton(data, atlas);
                var cloak = sk.FindSlot("cloak")!; var badge = sk.FindSlot("badge")!; var tag = sk.FindSlot("tag")!;
                var tagOrig = tag.CurrentAttachment;
                MeshAttachment? b0 = badge.CurrentAttachment as MeshAttachment;
                bool initDefault = sk.ActiveSkinName == "default" && ReferenceEquals(sk.ActiveSkin, data.DefaultSkin)
                    && cloak.AttachmentName == "cloak" && cloak.CurrentAttachment is MeshAttachment m0 && m0.Weighted && m0.Path == "cloak"
                    && m0.Region != null && m0.Region.Name == "cloak" && m0.Region.PageIndex == 0 && m0.Color == Color.White && cloak.Attachment == null
                    && b0 != null && !b0.Weighted && b0.Path == "badge" && badge.Attachment == null
                    && tag.CurrentAttachment is RegionAttachment && tag.Attachment != null;
                bool setAlt = sk.SetSkin("alt") && sk.ActiveSkinName == "alt" && ReferenceEquals(sk.ActiveSkin, data.GetSkin("alt"));
                var mAlt = cloak.CurrentAttachment as MeshAttachment;
                bool activeWins = mAlt != null && !mAlt.Weighted && mAlt.Path == "cloak_alt" && mAlt.Region != null && mAlt.Region.PageIndex == 1
                    && mAlt.Color == new Color(255, 128, 128, 255);
                bool fallback = ReferenceEquals(badge.CurrentAttachment, b0) && ReferenceEquals(tag.CurrentAttachment, tagOrig)
                    && badge.AttachmentName == "badge" && tag.AttachmentName == "tag";
                var activeBefore = sk.ActiveSkin;
                var cloakBefore = cloak.CurrentAttachment;
                bool unknown = !sk.SetSkin("ghost") && ReferenceEquals(sk.ActiveSkin, activeBefore) && sk.ActiveSkinName == "alt"
                    && ReferenceEquals(cloak.CurrentAttachment, cloakBefore);
                sk.SetToSetupPose();
                var ms = cloak.CurrentAttachment as MeshAttachment;
                bool setupKeepsSkin = sk.ActiveSkinName == "alt" && cloak.AttachmentName == "cloak" && ms != null
                    && ms.Path == "cloak_alt" && ms.Color == new Color(255, 128, 128, 255);
                bool backDefault = sk.SetSkin(null) && sk.ActiveSkinName == "default" && cloak.CurrentAttachment is MeshAttachment m1 && m1.Weighted && m1.Path == "cloak";
                check(initDefault && setAlt && activeWins && fallback && unknown && setupKeepsSkin && backDefault,
                    "SKEL13H 多皮肤 SetSkin：初始 default；SetSkin(alt) 后 cloak→alt 的 unweighted cloak_alt/page1/ff8080ff，badge/tag 回退 default；未知皮肤 false 且活动皮肤/附件不变；SetToSetupPose 保持 ActiveSkin=alt 并按 alt 重解析 setup 附件名；SetSkin(null)→default",
                    $"init={initDefault} alt={setAlt} active={activeWins} fallback={fallback} unknown={unknown} setupKeeps={setupKeepsSkin} back={backDefault}");
            }
            catch (Exception ex) { check(false, "SKEL13H SetSkin 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL13I — 内联：SetAttachment 未命中保留名 → SetSkin 重解析；alt 无 a 回退 default；SetSkin 不动 Color；SetToSetupPose 恢复颜色
            try
            {
                var d2 = SkeletonJsonReader.Parse(multiDoc, "multi.skel", "Multi");
                var a2 = SkeletonAtlasParser.Parse(HeroAtlasText(), "hero.atlas.skatlas");
                var sk = new Skeleton(d2, a2);
                var slot = sk.FindSlot("s")!;
                bool start = slot.AttachmentName == "a" && slot.CurrentAttachment is RegionAttachment r0 && r0.Name == "a";
                slot.SetAttachment("b"); // 仅 alt 有 b（default 无）→ 未命中但保留名
                bool retained = slot.CurrentAttachment == null && slot.AttachmentName == "b";
                bool setAlt = sk.SetSkin("alt") && sk.ActiveSkinName == "alt";
                bool resolvedByAlt = slot.CurrentAttachment is RegionAttachment r1 && r1.Name == "b" && slot.AttachmentName == "b";
                slot.SetAttachment("a"); // alt 无 a → 回退 default 的 a
                bool fallbackResolve = slot.CurrentAttachment is RegionAttachment r2 && r2.Name == "a";
                slot.Color = Color.Red;
                bool colorHeld = slot.Color == Color.Red;
                sk.SetSkin("default");
                bool colorKept = slot.Color == Color.Red && slot.CurrentAttachment is RegionAttachment r3 && r3.Name == "a" && sk.ActiveSkinName == "default";
                slot.SetToSetupPose();
                bool setupReset = slot.Color == Color.White && slot.AttachmentName == "a" && slot.CurrentAttachment is RegionAttachment;
                slot.SetAttachment(null);
                bool cleared = slot.CurrentAttachment == null && slot.AttachmentName == null;
                slot.SetAttachment("a");
                slot.SetAttachment("");
                bool cleared2 = slot.CurrentAttachment == null && slot.AttachmentName == null;
                bool resolveApi = sk.ResolveAttachment("s", "a") is RegionAttachment ra && ra.Name == "a" && sk.ResolveAttachment("s", "nope") == null;
                var skAlt = new Skeleton(d2, a2); skAlt.SetSkin("alt");
                bool resolveAlt = skAlt.ResolveAttachment("s", "b") is RegionAttachment rb && rb.Name == "b"
                    && skAlt.ResolveAttachment("s", "a") is RegionAttachment rba && rba.Name == "a"; // alt 无 a → 回退 default
                check(start && retained && setAlt && resolvedByAlt && fallbackResolve && colorHeld && colorKept && setupReset && cleared && cleared2 && resolveApi && resolveAlt,
                    "SKEL13I SetAttachment/SetSkin 重解析：未命中保留 AttachmentName(b)、CurrentAttachment=null → SetSkin(alt) 解析为 b；alt 无 a 回退 default 的 a；SetSkin 不重置 slot.Color；SetToSetupPose 恢复颜色/setup 附件；SetAttachment(null/\"\") 清空；ResolveAttachment 活动→default",
                    $"start={start} retained={retained} alt={resolvedByAlt} fallback={fallbackResolve} color={colorKept} setup={setupReset} clear={cleared}/{cleared2} resolve={resolveApi}/{resolveAlt}");
            }
            catch (Exception ex) { check(false, "SKEL13I SetAttachment/SetSkin 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL13J — 动画 attachment 时间轴切 mesh（swap；default/alt 的活动优先与回退）
            try
            {
                var sk = new Skeleton(data, atlas);
                var st = new SkeletalAnimationState(data);
                var cloak = sk.FindSlot("cloak")!;
                st.SetAnimation("swap", false);
                st.Apply(sk); sk.UpdateWorldTransform();
                bool at0 = cloak.AttachmentName == "cloak" && cloak.CurrentAttachment is MeshAttachment m0 && m0.Weighted && m0.Path == "cloak";
                st.Seek(0.25); st.Apply(sk); sk.UpdateWorldTransform();
                bool at25 = cloak.AttachmentName == "cloak_alt" && cloak.CurrentAttachment is MeshAttachment m1 && !m1.Weighted && m1.Path == "cloak_alt"
                    && m1.Region != null && m1.Region.PageIndex == 1 && m1.Color == new Color(255, 204, 0, 255);
                st.Seek(0.1); st.Apply(sk); sk.UpdateWorldTransform();
                bool back = cloak.AttachmentName == "cloak" && cloak.CurrentAttachment is MeshAttachment m2 && m2.Weighted && m2.Path == "cloak";
                // alt 活动皮肤：t=0 的 "cloak" 取 alt 版本（ff8080ff）；t=.25 的 "cloak_alt" 不在 alt → 回退 default 的 cloak_alt（ffcc00ff）
                sk.SetSkin("alt");
                st.Seek(0.0); st.Apply(sk); sk.UpdateWorldTransform();
                bool altAt0 = cloak.AttachmentName == "cloak" && cloak.CurrentAttachment is MeshAttachment ma && !ma.Weighted && ma.Path == "cloak_alt"
                    && ma.Color == new Color(255, 128, 128, 255) && ma.Region != null && ma.Region.PageIndex == 1;
                st.Seek(0.25); st.Apply(sk); sk.UpdateWorldTransform();
                bool altAt25 = cloak.AttachmentName == "cloak_alt" && cloak.CurrentAttachment is MeshAttachment mb && !mb.Weighted
                    && mb.Path == "cloak_alt" && mb.Color == new Color(255, 204, 0, 255);
                check(at0 && at25 && back && altAt0 && altAt25,
                    "SKEL13J 动画 attachment 切 mesh（swap）：default 下 t=0 cloak 加权 page0；t=.25 cloak_alt 非加权 page1/ffcc00ff；t=.1 回 cloak；alt 下 t=0 的 cloak 取 alt（ff8080ff），t=.25 的 cloak_alt 回退 default（ffcc00ff）",
                    $"t0={at0} t25={at25} back={back} alt0={altAt0} alt25={altAt25}");
            }
            catch (Exception ex) { check(false, "SKEL13J 动画切 mesh 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL14 — MeshAttachmentData 解析与 P2-A 错误码（含权重归一化、边界合法）。</summary>
        private static void MeshParseChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroMeshJsonText(), "hero_mesh.skel", "Characters/hero_mesh");
            var def = data.DefaultSkin!;
            bool fixture = def.TryGetAttachmentData("cloak", "cloak", out var cd) && cd is MeshAttachmentData w && w.Weighted && w.VertexCount == 4
                && w.Uvs.Count == 8 && w.Triangles.SequenceEqual(new[] { 0, 1, 2, 0, 2, 3 }) && w.Hull.SequenceEqual(new[] { 0, 1, 2, 3 })
                && Near(w.Width, 32f) && Near(w.Height, 32f) && w.Color == Color.White && w.Path == "cloak"
                && w.Uvs.SequenceEqual(new[] { 0f, 0f, 0.5f, 0f, 0.5f, 1f, 0f, 1f })
                && w.Influences.Count == 4 && w.Influences[0].Length == 2
                && w.Influences[0][0].BoneName == "arm" && Near(w.Influences[0][0].Weight, 0.25f, 1e-6f) && Near(w.Influences[0][0].X, 0f) && Near(w.Influences[0][0].Y, 0f)
                && w.Influences[0][1].BoneName == "hand" && Near(w.Influences[0][1].Weight, 0.75f, 1e-6f)
                && w.Influences[1][0].BoneName == "arm" && Near(w.Influences[1][0].X, 16f) && Near(w.Influences[1][0].Y, -8f) && Near(w.Influences[1][0].Weight, 0.25f, 1e-6f)
                && w.Influences[1][1].BoneName == "hand" && Near(w.Influences[1][1].X, 4f) && Near(w.Influences[1][1].Y, 0f) && Near(w.Influences[1][1].Weight, 0.75f, 1e-6f);
            bool badge = def.TryGetAttachmentData("badge", "badge", out var bd) && bd is MeshAttachmentData b && !b.Weighted && b.VertexCount == 4
                && b.Path == "badge" && b.Color == new Color(128, 255, 255, 255) && b.Triangles.SequenceEqual(new[] { 0, 1, 2, 0, 2, 3 })
                && b.Uvs.SequenceEqual(new[] { 0.5f, 0f, 0.75f, 0f, 0.75f, 0.5f, 0.5f, 0.5f })
                && b.Influences[0].Length == 1 && Near(b.Influences[0][0].X, -8f) && Near(b.Influences[0][0].Y, -8f) && b.Width == 0f && b.Height == 0f;
            bool alt = data.GetSkin("alt")!.TryGetAttachmentData("cloak", "cloak", out var ad) && ad is MeshAttachmentData am && !am.Weighted && am.VertexCount == 3
                && am.Path == "cloak_alt" && am.Triangles.SequenceEqual(new[] { 0, 1, 2 }) && am.Color == new Color(255, 128, 128, 255) && am.Hull.Count == 0;
            check(fixture && badge && alt,
                "SKEL14A hero_mesh mesh 数据：cloak weighted 4v/2tri/hull4/32×32/uvs/权重归一化(arm .25+hand .75)；badge unweighted 4v/color 80ffffff/path 默认 badge/无 hull；alt 的 cloak 3v path cloak_alt/ff8080ff",
                $"fixture={fixture} badge={badge} alt={alt}");

            const string V3 = "\"vertices\":[{\"x\":0,\"y\":0},{\"x\":10,\"y\":0},{\"x\":10,\"y\":10}]";
            const string UV3 = "\"uvs\":[0,0,1,0,1,1]";
            ExpectSkelError(check, "SKEL14B MESH_VERTEX_COUNT：vertices 为空", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\",\"vertices\":[],\"uvs\":[],\"triangles\":[]}"), "MESH_VERTEX_COUNT", "vertices");
            ExpectSkelError(check, "SKEL14C MESH_UV_LENGTH：uvs 长度≠2V", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\"," + V3 + ",\"uvs\":[0,0,1,0],\"triangles\":[0,1,2]}"), "MESH_UV_LENGTH", "uvs");
            ExpectSkelError(check, "SKEL14D MESH_UV_RANGE：uv=1.2 越界（>1.000001）", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\"," + V3 + ",\"uvs\":[1.2,0,1,0,1,1],\"triangles\":[0,1,2]}"), "MESH_UV_RANGE", "uvs[0]");
            ExpectSkelError(check, "SKEL14E MESH_TRIANGLE_LENGTH：triangles 长度非 3 的倍数", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\"," + V3 + "," + UV3 + ",\"triangles\":[0,1]}"), "MESH_TRIANGLE_LENGTH", "triangles");
            ExpectSkelError(check, "SKEL14F MESH_INDEX_OUT_OF_RANGE：三角形索引 3（V=3）", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\"," + V3 + "," + UV3 + ",\"triangles\":[0,1,3]}"), "MESH_INDEX_OUT_OF_RANGE", "triangles[2]");
            ExpectSkelError(check, "SKEL14G MESH_INDEX_OUT_OF_RANGE：hull 索引 3（V=3）", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\"," + V3 + "," + UV3 + ",\"triangles\":[0,1,2],\"hull\":[0,1,3]}"), "MESH_INDEX_OUT_OF_RANGE", "hull[2]");
            ExpectSkelError(check, "SKEL14H MESH_WEIGHT_COUNT：weighted 顶点 weights 为空数组（0 项）", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\",\"weighted\":true,\"vertices\":[{\"weights\":[]}],\"uvs\":[0,0],\"triangles\":[]}"), "MESH_WEIGHT_COUNT", "weights");
            ExpectSkelError(check, "SKEL14I MESH_WEIGHT_VALUE：weight=0（≤0；权重和≤0 的负例）", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\",\"weighted\":true,\"vertices\":[{\"weights\":[{\"bone\":\"root\",\"x\":0,\"y\":0,\"weight\":0}]}],\"uvs\":[0,0],\"triangles\":[]}"), "MESH_WEIGHT_VALUE", "weight");
            ExpectSkelError(check, "SKEL14J MESH_VERTEX_SHAPE：weighted=true 顶点缺少 weights", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\",\"weighted\":true,\"vertices\":[{\"x\":0,\"y\":0}],\"uvs\":[0,0],\"triangles\":[]}"), "MESH_VERTEX_SHAPE", "vertices[0]");
            ExpectSkelError(check, "SKEL14K UNKNOWN_FIELD：weighted=false 顶点带 weights（冻结契约：多余键统一 UNKNOWN_FIELD）", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\",\"weighted\":false,\"vertices\":[{\"weights\":[{\"bone\":\"root\",\"x\":0,\"y\":0,\"weight\":1}]}],\"uvs\":[0,0],\"triangles\":[]}"), "UNKNOWN_FIELD", "weights");
            ExpectSkelError(check, "SKEL14L UNKNOWN_FIELD：weighted=true 顶点带 x（多余键）", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\",\"weighted\":true,\"vertices\":[{\"weights\":[{\"bone\":\"root\",\"x\":0,\"y\":0,\"weight\":1}],\"x\":0}],\"uvs\":[0,0],\"triangles\":[]}"), "UNKNOWN_FIELD", "x");
            ExpectSkelError(check, "SKEL14M REF_NOT_FOUND：权重引用不存在的骨 ghost", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\",\"weighted\":true,\"vertices\":[{\"weights\":[{\"bone\":\"ghost\",\"x\":0,\"y\":0,\"weight\":1}]}],\"uvs\":[0,0],\"triangles\":[]}"), "REF_NOT_FOUND", "bone");
            ExpectSkelError(check, "SKEL14N UNKNOWN_FIELD：mesh 对象未知字段 foo", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\",\"foo\":1," + V3 + "," + UV3 + ",\"triangles\":[0,1,2]}"), "UNKNOWN_FIELD", "foo");
            ExpectSkelError(check, "SKEL14O MISSING_FIELD：mesh 缺少必填 uvs", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\"," + V3 + ",\"triangles\":[0,1,2]}"), "MISSING_FIELD", "uvs");
            ExpectSkelError(check, "SKEL14P MESH_VERTEX_SHAPE：权重项非对象（weights:[5]）", MeshDoc("{\"type\":\"mesh\",\"path\":\"body\",\"weighted\":true,\"vertices\":[{\"weights\":[5]}],\"uvs\":[0,0],\"triangles\":[]}"), "MESH_VERTEX_SHAPE", "weights[0]");

            // SKEL14Q — 内联加权 mesh：3 骨影响与归一化（2/6、1/3、1/2/5）
            try
            {
                const string w3 = "{\"type\":\"mesh\",\"path\":\"body\",\"weighted\":true,\"vertices\":[{\"weights\":[{\"bone\":\"root\",\"x\":0,\"y\":0,\"weight\":2},{\"bone\":\"arm\",\"x\":0,\"y\":0,\"weight\":6}]},{\"weights\":[{\"bone\":\"arm\",\"x\":10,\"y\":0,\"weight\":1},{\"bone\":\"hand\",\"x\":0,\"y\":5,\"weight\":3}]},{\"weights\":[{\"bone\":\"root\",\"x\":4,\"y\":4,\"weight\":1},{\"bone\":\"arm\",\"x\":0,\"y\":0,\"weight\":2},{\"bone\":\"hand\",\"x\":0,\"y\":0,\"weight\":5}]}],\"uvs\":[0,0,0.5,0,0.5,0.5],\"triangles\":[0,1,2]}";
                var wd = SkeletonJsonReader.Parse(MeshDoc(w3), "mesh3.skel", "Mesh3");
                wd.DefaultSkin!.TryGetAttachmentData("m", "mesh", out var wdata);
                var wm = (MeshAttachmentData)wdata;
                bool norm = wm.Weighted && wm.VertexCount == 3
                    && Near(wm.Influences[0][0].Weight, 0.25f, 1e-6f) && Near(wm.Influences[0][1].Weight, 0.75f, 1e-6f) && wm.Influences[0][1].BoneIndex == 1
                    && Near(wm.Influences[1][0].Weight, 0.25f, 1e-6f) && Near(wm.Influences[1][1].Weight, 0.75f, 1e-6f) && wm.Influences[1][1].BoneIndex == 2
                    && wm.Influences[2].Length == 3 && Near(wm.Influences[2][0].Weight, 0.125f, 1e-6f) && Near(wm.Influences[2][1].Weight, 0.25f, 1e-6f) && Near(wm.Influences[2][2].Weight, 0.625f, 1e-6f);
                bool sums = wm.Influences.All(arr => MathF.Abs(arr.Sum(x => x.Weight) - 1f) < 1e-5f);
                check(norm && sums, "SKEL14Q 内联加权 mesh：权重归一化 2/6→.25/.75、1/3→.25/.75、1/2/5→.125/.25/.625；3 骨影响（root/arm/hand）；每顶点权重和=1",
                    $"norm={norm} sums={sums}");
            }
            catch (Exception ex) { check(false, "SKEL14Q 内联加权 mesh 解析异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL14R — 边界合法：V=1、triangles=[]（0 三角形=不绘制）、hull 省略
            try
            {
                var one = SkeletonJsonReader.Parse(MeshDoc("{\"type\":\"mesh\",\"path\":\"body\",\"vertices\":[{\"x\":1,\"y\":2}],\"uvs\":[0.25,0.5],\"triangles\":[]}"), "one.skel", "One");
                one.DefaultSkin!.TryGetAttachmentData("m", "mesh", out var od);
                bool ok = od is MeshAttachmentData om && om.VertexCount == 1 && om.Triangles.Count == 0 && om.Hull.Count == 0
                    && Near(om.Uvs[0], 0.25f) && Near(om.Uvs[1], 0.5f);
                check(ok, "SKEL14R 边界合法：V=1、triangles=[]（0 三角形）允许加载；uvs 长度=2；hull 默认空", "ok=" + ok);
            }
            catch (Exception ex) { check(false, "SKEL14R 边界 mesh 解析异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL15 — unweighted mesh 世界顶点：槽骨 World × 局部 == ComputeWorldVertices / WorldVertices / Skeleton 入口；黄金值；动态骨骼更新；目标缓冲不足。</summary>
        private static void MeshUnweightedChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroMeshJsonText(), "hero_mesh.skel", "Characters/hero_mesh");
            var atlas = SkeletonAtlasParser.Parse(HeroMeshAtlasText(), "hero_mesh.atlas.skatlas");
            var sk = new Skeleton(data, atlas);
            var def = data.DefaultSkin!;
            def.TryGetAttachmentData("badge", "badge", out var bdAny);
            var bd = (MeshAttachmentData)bdAny;
            var arm = sk.FindBone("arm")!;
            var badge = sk.FindSlot("badge")!;
            var badgeMesh = badge.CurrentAttachment as MeshAttachment;

            // SKEL15A — badge（slot 骨 arm）：p_i = arm.World.TransformPoint(local)（含 arm rot30/scale1.2,0.8/shear10）
            var expected = new Vector2[4];
            for (int i = 0; i < 4; i++) expected[i] = arm.World.TransformPoint(bd.Influences[i][0].X, bd.Influences[i][0].Y);
            var buf = new Vector2[4];
            bool spanOk = badgeMesh != null;
            if (badgeMesh != null) { try { badgeMesh.ComputeWorldVertices(badge, buf); } catch { spanOk = false; } }
            bool shape = spanOk && badgeMesh != null && !badgeMesh.Weighted && badgeMesh.VertexCount == 4 && badgeMesh.UVs.Count == 4
                && badgeMesh.Region != null && badgeMesh.Region.Name == "badge" && badgeMesh.Region.PageIndex == 0 && badgeMesh.Data == bd;
            bool pOk = shape; if (shape) { var wv = badgeMesh!.WorldVertices(badge); for (int i = 0; i < 4; i++) pOk &= NearV(buf[i], expected[i], 1e-3f) && NearV(wv[i], expected[i], 1e-3f); }
            bool gold = NearV(expected[0], new Vector2(35.845973f, -3.713324f), 2e-3f) && NearV(expected[1], new Vector2(50.554027f, 8.628198f), 2e-3f)
                && NearV(expected[2], new Vector2(44.154027f, 19.713324f), 2e-3f) && NearV(expected[3], new Vector2(29.445973f, 7.371802f), 2e-3f);
            check(shape && pOk && gold,
                "SKEL15A unweighted mesh 世界顶点（badge，槽骨 arm）：ComputeWorldVertices/WorldVertices == arm.World×局部（含 rot30°/scale1.2,0.8/shear10°）；黄金 v0..v3 与 README 一致；Slot.Attachment(mesh)=null 而 CurrentAttachment=Mesh",
                $"shape={shape} p={pOk} gold={gold} v0=({buf[0].X:F4},{buf[0].Y:F4})");

            // SKEL15B — Skeleton.ComputeWorldVertices(slotIndex, span) 对 mesh 同值
            var buf2 = new Vector2[4];
            bool apiOk = sk.ComputeWorldVertices(badge.Index, buf2);
            bool apiSame = apiOk; for (int i = 0; i < 4; i++) apiSame &= NearV(buf2[i], expected[i], 1e-3f);
            check(apiSame, "SKEL15B Skeleton.ComputeWorldVertices(slotIndex=1, Vector2[4]) 对 mesh：返回 true 且 4 顶点 == badge 期望世界顶点", $"api={apiOk} same={apiSame}");

            // SKEL15C — 骨世界变化后重新计算（非缓存）；恢复 setup
            var oldV0 = expected[0];
            arm.Rotation += 20f * (MathF.PI / 180f);
            sk.UpdateWorldTransform();
            var exp2 = new Vector2[4];
            for (int i = 0; i < 4; i++) exp2[i] = arm.World.TransformPoint(bd.Influences[i][0].X, bd.Influences[i][0].Y);
            badgeMesh!.ComputeWorldVertices(badge, buf);
            bool changed = !NearV(buf[0], oldV0, 1e-2f);
            bool recomputed = true; for (int i = 0; i < 4; i++) recomputed &= NearV(buf[i], exp2[i], 1e-3f);
            sk.SetToSetupPose(); sk.UpdateWorldTransform();
            check(changed && recomputed, "SKEL15C unweighted 动态骨骼：arm.Rotation += 20° + UpdateWorldTransform 后重新计算 == 新 arm.World×局部（且不等于旧值，非缓存）；SetToSetupPose 恢复",
                $"changed={changed} recomputed={recomputed}");

            // SKEL15D — default 的 cloak_alt（unweighted，槽骨 hand）：golden 与 hand.World×局部
            try
            {
                sk.SetToSetupPose(); sk.SetSkin("default");
                var cloak = sk.FindSlot("cloak")!;
                cloak.SetAttachment("cloak_alt");
                var cm = cloak.CurrentAttachment as MeshAttachment;
                def.TryGetAttachmentData("cloak", "cloak_alt", out var cdaAny);
                var cda = (MeshAttachmentData)cdaAny;
                var hand = sk.FindBone("hand")!;
                var exp3 = new Vector2[3];
                for (int i = 0; i < 3; i++) exp3[i] = hand.World.TransformPoint(cda.Influences[i][0].X, cda.Influences[i][0].Y);
                var buf3 = new Vector2[3];
                bool got = cm != null; if (cm != null) cm.ComputeWorldVertices(cloak, buf3);
                bool unweighted = got && !cm!.Weighted && cm.VertexCount == 3 && cm.Region != null && cm.Region.PageIndex == 1 && cloak.Attachment == null && ReferenceEquals(cloak.Mesh, cm);
                bool match = got; for (int i = 0; i < 3; i++) match &= NearV(buf3[i], exp3[i], 1e-3f);
                bool gold3 = got && NearV(buf3[0], new Vector2(58.161434f, 35.302896f), 2e-3f) && NearV(buf3[1], new Vector2(81.956430f, 48.880826f), 2e-3f)
                    && NearV(buf3[2], new Vector2(72.731033f, 26.452527f), 2e-3f);
                check(unweighted && match && gold3, "SKEL15D default.cloak.cloak_alt（unweighted 3v，槽骨 hand）世界顶点 == hand.World×局部；黄金 v0=(58.161434,35.302896) 等与 README 一致；CurrentAttachment 为 Mesh",
                    $"unweighted={unweighted} match={match} gold={gold3} v0=({buf3[0].X:F4},{buf3[0].Y:F4})");
            }
            catch (Exception ex) { check(false, "SKEL15D cloak_alt 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL15E — 目标缓冲不足 → ArgumentException；无附件 → false
            bool smallThrows = false, smallThrows2 = false;
            try { badgeMesh.ComputeWorldVertices(badge, new Vector2[3]); } catch (ArgumentException) { smallThrows = true; }
            try { sk.ComputeWorldVertices(badge.Index, new Vector2[3]); } catch (ArgumentException) { smallThrows2 = true; }
            var tagSlot = sk.FindSlot("tag")!;
            tagSlot.SetAttachment(null);
            bool noAtt = !sk.ComputeWorldVertices(tagSlot.Index, new Vector2[4]);
            tagSlot.SetAttachment("tag");
            check(smallThrows && smallThrows2 && noAtt,
                "SKEL15E 防御：Mesh.ComputeWorldVertices / Skeleton.ComputeWorldVertices 目标缓冲 < V 抛 ArgumentException；无附件时 Skeleton.ComputeWorldVertices 返回 false 且不写",
                $"small={smallThrows}/{smallThrows2} noAtt={noAtt}");
        }

        private static Vector2[] CpuWeightedVertices(Skeleton s, MeshAttachmentData d)
        {
            var r = new Vector2[d.VertexCount];
            for (int i = 0; i < d.VertexCount; i++)
            {
                float x = 0f, y = 0f;
                for (int k = 0; k < d.Influences[i].Length; k++)
                {
                    MeshInfluenceData inf = d.Influences[i][k];
                    Vector2 p = s.Bones[inf.BoneIndex].World.TransformPoint(inf.X, inf.Y);
                    x += p.X * inf.Weight;
                    y += p.Y * inf.Weight;
                }
                r[i] = new Vector2(x, y);
            }
            return r;
        }

        /// <summary>SKEL16 — weighted mesh：归一化权重 × 多骨世界矩阵混合（含旋转/缩放/剪切、动态骨更新、3 骨影响）。</summary>
        private static void MeshWeightedChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroMeshJsonText(), "hero_mesh.skel", "Characters/hero_mesh");
            var atlas = SkeletonAtlasParser.Parse(HeroMeshAtlasText(), "hero_mesh.atlas.skatlas");
            var sk = new Skeleton(data, atlas);
            data.DefaultSkin!.TryGetAttachmentData("cloak", "cloak", out var cdAny);
            var cd = (MeshAttachmentData)cdAny;
            var cloak = sk.FindSlot("cloak")!;
            var mesh = cloak.CurrentAttachment as MeshAttachment;

            // SKEL16A — 2 骨（arm+hand）加权混合；黄金值与 CPU 参考
            bool shape = mesh != null && mesh.Weighted && mesh.VertexCount == 4 && mesh.Region != null && mesh.Region.Name == "cloak" && mesh.Region.PageIndex == 0
                && cloak.Attachment == null && ReferenceEquals(cloak.Mesh, mesh);
            var expected = CpuWeightedVertices(sk, cd);
            var buf = new Vector2[4];
            bool threw = false; if (mesh != null) { try { mesh.ComputeWorldVertices(cloak, buf); } catch { threw = true; } }
            bool pOk = shape && !threw; if (shape) { var wv = mesh!.WorldVertices(cloak); for (int i = 0; i < 4; i++) pOk &= NearV(buf[i], expected[i], 1e-3f) && NearV(wv[i], expected[i], 1e-3f); }
            bool gold = NearV(expected[0], new Vector2(60.683200f, 25.355265f), 2e-3f) && NearV(expected[1], new Vector2(68.134588f, 28.752247f), 2e-3f)
                && NearV(expected[2], new Vector2(65.198537f, 39.343195f), 2e-3f) && NearV(expected[3], new Vector2(58.547149f, 34.560573f), 2e-3f);
            bool sums = cd.Influences.All(arr => arr.Length == 2 && MathF.Abs(arr.Sum(x => x.Weight) - 1f) < 1e-5f
                && arr[0].BoneName == "arm" && arr[1].BoneName == "hand" && Near(arr[0].Weight, 0.25f, 1e-6f) && Near(arr[1].Weight, 0.75f, 1e-6f));
            var bufS = new Vector2[4]; bool sApi = sk.ComputeWorldVertices(cloak.Index, bufS);
            bool sApiSame = sApi; for (int i = 0; i < 4; i++) sApiSame &= NearV(bufS[i], expected[i], 1e-3f);
            check(shape && pOk && gold && sums && sApiSame,
                "SKEL16A weighted mesh（cloak，arm+hand 2 骨）：世界顶点 = Σ 归一化权重×骨世界×骨局部 == CPU 参考；黄金 v0=(60.6832,25.3553)…v3=(58.5471,34.5606)；每顶点权重 .25(arm)+.75(hand) 和=1；Skeleton.ComputeWorldVertices 同值",
                $"shape={shape} p={pOk} gold={gold} sums={sums} api={sApiSame} v0=({buf[0].X:F4},{buf[0].Y:F4})");

            // SKEL16B — 旋转 arm 后重算（2 骨都受影响），再 hand 旋转+缩放
            var old0 = expected[0];
            var old1 = expected[1];
            var arm = sk.FindBone("arm")!;
            arm.Rotation += 15f * (MathF.PI / 180f);
            sk.UpdateWorldTransform();
            var e2 = CpuWeightedVertices(sk, cd);
            mesh!.ComputeWorldVertices(cloak, buf);
            bool b1 = !NearV(buf[0], old0, 1e-2f); bool m1 = true; for (int i = 0; i < 4; i++) m1 &= NearV(buf[i], e2[i], 1e-3f);
            sk.SetToSetupPose(); sk.UpdateWorldTransform();
            var hand = sk.FindBone("hand")!;
            hand.Rotation += 30f * (MathF.PI / 180f);
            hand.ScaleX = 1.5f; hand.ScaleY = 0.7f;
            sk.UpdateWorldTransform();
            var e3 = CpuWeightedVertices(sk, cd);
            mesh.ComputeWorldVertices(cloak, buf);
            bool m2 = true; for (int i = 0; i < 4; i++) m2 &= NearV(buf[i], e3[i], 1e-3f);
            bool b2 = !NearV(buf[1], old1, 1e-2f); // v0 的两骨局部均为 (0,0)，hand 旋转/缩放不改 v0；v1..v3 才受影响
            sk.SetToSetupPose(); sk.UpdateWorldTransform();
            check(b1 && m1 && b2 && m2,
                "SKEL16B weighted 动态骨：arm.Rotation+15° 后重算 == 新参考（非缓存）；hand.Rotation+30°、scale(1.5,0.7) 后重算 == 新参考（影响 hand 权重项）；SetToSetupPose 恢复",
                $"arm={b1}/{m1} hand={b2}/{m2}");

            // SKEL16C — 内联 3 骨影响（root/arm/hand；v2 权重 1/2/5 → .125/.25/.625）
            try
            {
                const string w3 = "{\"type\":\"mesh\",\"path\":\"body\",\"weighted\":true,\"vertices\":[{\"weights\":[{\"bone\":\"root\",\"x\":0,\"y\":0,\"weight\":2},{\"bone\":\"arm\",\"x\":0,\"y\":0,\"weight\":6}]},{\"weights\":[{\"bone\":\"arm\",\"x\":10,\"y\":0,\"weight\":1},{\"bone\":\"hand\",\"x\":0,\"y\":5,\"weight\":3}]},{\"weights\":[{\"bone\":\"root\",\"x\":4,\"y\":4,\"weight\":1},{\"bone\":\"arm\",\"x\":0,\"y\":0,\"weight\":2},{\"bone\":\"hand\",\"x\":0,\"y\":0,\"weight\":5}]}],\"uvs\":[0,0,0.5,0,0.5,0.5],\"triangles\":[0,1,2]}";
                var d3 = SkeletonJsonReader.Parse(MeshDoc(w3), "mesh3.skel", "Mesh3");
                var s3 = new Skeleton(d3, SkeletonAtlasParser.Parse(HeroAtlasText(), "hero.atlas.skatlas")); // 内联 mesh path=body → hero atlas
                d3.DefaultSkin!.TryGetAttachmentData("m", "mesh", out var wdAny);
                var wd = (MeshAttachmentData)wdAny;
                var slot3 = s3.FindSlot("m")!;
                var mesh3 = slot3.CurrentAttachment as MeshAttachment;
                var exp3 = CpuWeightedVertices(s3, wd);
                var buf3 = new Vector2[3];
                bool ok3 = mesh3 != null && mesh3.Weighted && mesh3.VertexCount == 3 && mesh3.Region != null && mesh3.Region.PageIndex == 0;
                if (mesh3 != null) mesh3.ComputeWorldVertices(slot3, buf3);
                bool match3 = ok3; for (int i = 0; i < 3; i++) match3 &= NearV(buf3[i], exp3[i], 1e-3f);
                // 手算 v2：.125×root.World·(4,4) + .25×arm.World·(0,0) + .625×hand.World·(0,0)
                var manual2 = 0.125f * s3.FindBone("root")!.World.TransformPoint(4f, 4f)
                    + 0.25f * s3.FindBone("arm")!.World.TransformPoint(0f, 0f) + 0.625f * s3.FindBone("hand")!.World.TransformPoint(0f, 0f);
                bool manualOk = NearV(buf3[2], manual2, 1e-3f);
                var buf3b = new Vector2[3]; bool sApi3 = s3.ComputeWorldVertices(0, buf3b);
                bool sApi3Ok = sApi3; for (int i = 0; i < 3; i++) sApi3Ok &= NearV(buf3b[i], exp3[i], 1e-3f);
                check(ok3 && match3 && manualOk && sApi3Ok,
                    "SKEL16C 内联 3 骨加权（root/arm/hand）：v0 2 骨(.25/.75)、v1 2 骨(.25/.75)、v2 3 骨(.125/.25/.625)；世界顶点==CPU 参考==手算；Skeleton.ComputeWorldVertices 同值",
                    $"ok={ok3} match={match3} manual={manualOk} api={sApi3Ok} v2=({buf3[2].X:F4},{buf3[2].Y:F4})");
            }
            catch (Exception ex) { check(false, "SKEL16C 内联 3 骨加权异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL16D — 2026-12-21：加权 mesh deform（Spine 4.x weighted deform，每权重影响一对 dx,dy）。
            try
            {
                string wmesh = "{\"type\":\"mesh\",\"path\":\"body\",\"weighted\":true,\"vertices\":[{\"weights\":[{\"bone\":\"root\",\"x\":5,\"y\":0,\"weight\":1},{\"bone\":\"arm\",\"x\":0,\"y\":0,\"weight\":1}]}],\"uvs\":[0,0],\"triangles\":[]}";
                string an = "{\"t\":{\"deform\":[{\"slot\":\"m\",\"attachment\":\"mesh\",\"keys\":[{\"time\":0,\"value\":[0,0,0,0]},{\"time\":1,\"value\":[4,2,6,8]}]}]}}";
                var dW = SkeletonJsonReader.Parse(WithAnimations(MeshDoc(wmesh), an), "wmesh.skel", "W");
                dW.DefaultSkin!.TryGetAttachmentData("m", "mesh", out var wdAny); var wd = (MeshAttachmentData)wdAny;
                var anW = dW.Animations["t"]; var dtW = anW.Timelines.OfType<DeformTimeline>().Single();
                bool parseW = wd.InfluenceCount == 2 && wd.DeformLength == 4 && dtW.VertexCount == 1 && dtW.DeformLength == 4 && dtW.KeyframeCount == 2;
                var skW = new Skeleton(dW); var stW = new SkeletalAnimationState(dW); stW.SetAnimation("t", false); stW.Seek(1.0); stW.Apply(skW); skW.UpdateWorldTransform();
                var slotW = skW.FindSlot("m")!; var meshW = slotW.CurrentAttachment as MeshAttachment;
                var bufW = new Vector2[1]; bool computed = false; if (meshW != null) { meshW.ComputeWorldVertices(slotW, bufW); computed = true; }
                Vector2 expW = 0.5f * skW.FindBone("root")!.World.TransformPoint(5f + 4f, 0f + 2f) + 0.5f * skW.FindBone("arm")!.World.TransformPoint(0f + 6f, 0f + 8f);
                bool deformW = skW.GetDeformOffsets(0, "mesh") is float[] offsW && offsW.Length == 4 && Near(offsW[0], 4f) && Near(offsW[3], 8f);
                bool okW = parseW && computed && NearV(bufW[0], expW, 1e-3f) && deformW;
                check(okW, "SKEL16D 加权 mesh deform：1 顶点 2 影响（权重 .5/.5）→ DeformLength=4（2I）；t=1 偏移 [4,2,6,8] 分别加到各影响骨局部坐标；世界顶点 == Σ权重×骨世界×(局部+影响偏移)",
                    $"parse={parseW} computed={computed} deformW={deformW} got=({bufW[0].X:F3},{bufW[0].Y:F3}) exp=({expW.X:F3},{expW.Y:F3})");
            }
            catch (Exception ex) { check(false, "SKEL16D 加权 deform 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL17 — mesh 渲染数据/装配：draw items、段、顶点/索引/UV/颜色、NodeWorld/Flip/Tint/Opacity、page 跳过、swap 动画。</summary>
        private static void MeshRenderChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroMeshJsonText(), "hero_mesh.skel", "Characters/hero_mesh");
            var atlas = SkeletonAtlasParser.Parse(HeroMeshAtlasText(), "hero_mesh.atlas.skatlas");
            var sk = new Skeleton(data, atlas);

            // SKEL17A — default setup：3 items（cloak mesh / badge mesh / tag region）→ 1 段 12v/18i/6tri；顶点/UV/颜色/索引
            try
            {
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                bool items = input.DrawItemCount == 3 && input.MeshItemCount == 2
                    && input.DrawItems[0].IsMesh && input.DrawItems[0].MeshItemIndex == 0 && input.DrawItems[0].PageIndex == 0 && input.DrawItems[0].RegionName == "cloak" && input.DrawItems[0].Sampler == SkeletalSamplerMode.LinearClamp
                    && input.DrawItems[1].IsMesh && input.DrawItems[1].MeshItemIndex == 1 && input.DrawItems[1].PageIndex == 0 && input.DrawItems[1].RegionName == "badge"
                    && !input.DrawItems[2].IsMesh && input.DrawItems[2].PageIndex == 0 && input.DrawItems[2].RegionName == "tag"
                    && input.MeshItems[0].VertexCount == 4 && input.MeshItems[0].Triangles != null && input.MeshItems[0].Triangles!.Count == 6
                    && input.MeshItems[1].VertexCount == 4;
                var fb = SkeletalVertexAssembler.Build(input);
                bool counts = fb.VertexCount == 12 && fb.IndexCount == 18 && fb.TriangleCount == 6 && fb.SegmentCount == 1 && fb.SkippedItems == 0
                    && fb.SegmentArray[0].PageIndex == 0 && fb.SegmentArray[0].VertexCount == 12 && fb.SegmentArray[0].IndexCount == 18
                    && fb.SegmentArray[0].VertexStart == 0 && fb.SegmentArray[0].Sampler == SkeletalSamplerMode.LinearClamp;
                var cloakSlot = sk.FindSlot("cloak")!; var badgeSlot = sk.FindSlot("badge")!;
                var cloak = (MeshAttachment)cloakSlot.CurrentAttachment!;
                var badge = (MeshAttachment)badgeSlot.CurrentAttachment!;
                var cw = cloak.WorldVertices(cloakSlot);
                var bw = badge.WorldVertices(badgeSlot);
                bool geom = true;
                for (int i = 0; i < 4; i++)
                {
                    geom &= NearV(new Vector2(fb.VertexArray[i].Position.X, fb.VertexArray[i].Position.Y), cw[i], 2e-3f)
                        && NearV(fb.VertexArray[i].TexCoord, cloak.UVs[i], 1e-5f)
                        && NearV(new Vector2(fb.VertexArray[4 + i].Position.X, fb.VertexArray[4 + i].Position.Y), bw[i], 2e-3f)
                        && NearV(fb.VertexArray[4 + i].TexCoord, badge.UVs[i], 1e-5f);
                }
                bool tagGeom = NearV(new Vector2(fb.VertexArray[8].Position.X, fb.VertexArray[8].Position.Y), new Vector2(2f, 2f), 2e-3f)
                    && NearV(new Vector2(fb.VertexArray[9].Position.X, fb.VertexArray[9].Position.Y), new Vector2(10f, 2f), 2e-3f)
                    && NearV(new Vector2(fb.VertexArray[10].Position.X, fb.VertexArray[10].Position.Y), new Vector2(10f, 10f), 2e-3f)
                    && NearV(new Vector2(fb.VertexArray[11].Position.X, fb.VertexArray[11].Position.Y), new Vector2(2f, 10f), 2e-3f);
                bool col = fb.VertexArray[0].Color == Color.White && fb.VertexArray[4].Color == new Color(128, 128, 0, 255) && fb.VertexArray[8].Color == Color.White;
                bool idx = fb.IndexArray[0] == 0 && fb.IndexArray[1] == 1 && fb.IndexArray[2] == 2 && fb.IndexArray[3] == 0 && fb.IndexArray[4] == 2 && fb.IndexArray[5] == 3
                    && fb.IndexArray[6] == 4 && fb.IndexArray[7] == 5 && fb.IndexArray[8] == 6 && fb.IndexArray[9] == 4 && fb.IndexArray[10] == 6 && fb.IndexArray[11] == 7
                    && fb.IndexArray[12] == 8 && fb.IndexArray[13] == 9 && fb.IndexArray[14] == 10 && fb.IndexArray[15] == 8 && fb.IndexArray[16] == 10 && fb.IndexArray[17] == 11;
                check(items && counts && geom && tagGeom && col && idx,
                    "SKEL17A default setup 渲染数据/装配：3 draw items（mesh2+region1 均 page0 LinearClamp）→ 1 段 12v/18i/6tri；mesh 顶点==runtime 世界顶点、UV==mesh.UVs；tag 四角；颜色 cloak/tag 白、badge(128,128,0,255)；段内索引 cloak[0..3]/badge[4..7]/tag[8..11]",
                    $"items={items} counts={counts} geom={geom} tag={tagGeom} col={col} idx={idx} v={fb.VertexCount}/{fb.IndexCount}/{fb.SegmentCount}");
            }
            catch (Exception ex) { check(false, "SKEL17A default 渲染组装异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL17B — alt setup：11v/15i/5tri/2 段（page1 PointClamp 3v/3i + page0 LinearClamp 8v/12i）；段内局部索引
            try
            {
                sk.SetSkin("alt"); sk.SetToSetupPose(); sk.UpdateWorldTransform();
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                bool items = input.DrawItemCount == 3 && input.MeshItemCount == 2
                    && input.DrawItems[0].IsMesh && input.DrawItems[0].RegionName == "cloak_alt" && input.DrawItems[0].PageIndex == 1 && input.DrawItems[0].Sampler == SkeletalSamplerMode.PointClamp
                    && input.DrawItems[1].IsMesh && input.DrawItems[1].RegionName == "badge" && input.DrawItems[1].PageIndex == 0
                    && !input.DrawItems[2].IsMesh && input.DrawItems[2].RegionName == "tag" && input.DrawItems[2].PageIndex == 0;
                var fb = SkeletalVertexAssembler.Build(input);
                bool counts = fb.VertexCount == 11 && fb.IndexCount == 15 && fb.TriangleCount == 5 && fb.SegmentCount == 2 && fb.SkippedItems == 0
                    && fb.SegmentArray[0].PageIndex == 1 && fb.SegmentArray[0].VertexCount == 3 && fb.SegmentArray[0].IndexCount == 3 && fb.SegmentArray[0].VertexStart == 0 && fb.SegmentArray[0].Sampler == SkeletalSamplerMode.PointClamp
                    && fb.SegmentArray[1].PageIndex == 0 && fb.SegmentArray[1].VertexCount == 8 && fb.SegmentArray[1].IndexCount == 12 && fb.SegmentArray[1].VertexStart == 3 && fb.SegmentArray[1].Sampler == SkeletalSamplerMode.LinearClamp;
                bool idx = fb.IndexArray[0] == 0 && fb.IndexArray[1] == 1 && fb.IndexArray[2] == 2
                    && fb.IndexArray[3] == 0 && fb.IndexArray[4] == 1 && fb.IndexArray[5] == 2 && fb.IndexArray[6] == 0 && fb.IndexArray[7] == 2 && fb.IndexArray[8] == 3
                    && fb.IndexArray[9] == 4 && fb.IndexArray[10] == 5 && fb.IndexArray[11] == 6 && fb.IndexArray[12] == 4 && fb.IndexArray[13] == 6 && fb.IndexArray[14] == 7;
                bool col = fb.VertexArray[0].Color == new Color(255, 128, 128, 255) && fb.VertexArray[3].Color == new Color(128, 128, 0, 255);
                bool uv0 = NearV(fb.VertexArray[0].TexCoord, new Vector2(0f, 0f), 1e-5f) && NearV(fb.VertexArray[2].TexCoord, new Vector2(0.5f, 1f), 1e-5f);
                check(items && counts && idx && col && uv0,
                    "SKEL17B alt setup 渲染：3 items（cloak_alt page1 PointClamp；badge/tag 回退 page0 LinearClamp）→ 11v/15i/5tri/2 段（段0 page1 3v/3i；段1 page0 8v/12i VertexStart=3）；段内索引：段0 [0,1,2]；段1 相对 VertexStart=3：badge [0,1,2,0,2,3] + tag [4,5,6,4,6,7]；alt cloak 色 ff8080ff",
                    $"items={items} counts={counts} idx={idx} col={col} uv={uv0} v={fb.VertexCount}/{fb.IndexCount}/{fb.SegmentCount}");
            }
            catch (Exception ex) { check(false, "SKEL17B alt 渲染组装异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL17C — NodeWorld(100,50) + Tint(200,100,50) + Opacity .5；SKEL17D — FlipX
            try
            {
                var nodeWorld = Matrix.CreateTranslation(100f, 50f, 0f);
                var tint = new Color(200, 100, 50, 255);
                var fb = SkeletalVertexAssembler.Build(SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, nodeWorld, false, false, tint, 0.5f, SkeletalFilter.Inherit));
                var cloak = (MeshAttachment)sk.FindSlot("cloak")!.CurrentAttachment!;
                var cw = cloak.WorldVertices(sk.FindSlot("cloak")!);
                bool trans = NearV(new Vector2(fb.VertexArray[0].Position.X, fb.VertexArray[0].Position.Y), cw[0] + new Vector2(100f, 50f), 2e-3f);
                bool col = fb.VertexArray[0].Color == new Color(200, 50, 25, 128);
                var expBadge = SkeletalVertexAssembler.ComposeColor(new Color(128, 255, 255, 255), new Color(255, 128, 0, 255), tint, 0.5f);
                bool colBadge = fb.VertexArray[3].Color == expBadge;
                check(trans && col && colBadge,
                    "SKEL17C NodeWorld/Tint/Opacity：Translate(100,50) → cloak v0 世界坐标+(100,50)；Tint(200,100,50)+Opacity .5 → alt cloak 顶点色 (200,50,25,128)；badge 色 == ComposeColor(att,slot,tint,.5)（= (100,50,0,128)）",
                    $"trans={trans} col={col} badge={colBadge} v0=({fb.VertexArray[0].Position.X:F2},{fb.VertexArray[0].Position.Y:F2}) c={fb.VertexArray[0].Color} badgeC={fb.VertexArray[3].Color}");

                var fbFlip = SkeletalVertexAssembler.Build(SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, true, false, Color.White, 1f, SkeletalFilter.Inherit));
                bool flip = NearV(new Vector2(fbFlip.VertexArray[0].Position.X, fbFlip.VertexArray[0].Position.Y), new Vector2(-cw[0].X, cw[0].Y), 2e-3f);
                check(flip, "SKEL17D FlipX：顶点 = (-x, y)（绕节点原点镜像；mesh 路径同样适用）", $"v0=({fbFlip.VertexArray[0].Position.X:F3},{fbFlip.VertexArray[0].Position.Y:F3})");

                // SKEL17E — PageAvailable[1]=false：page1 的 cloak 项跳过
                var fbPage = SkeletalVertexAssembler.Build(SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit, null, new[] { true, false }));
                bool pageSkip = fbPage.VertexCount == 8 && fbPage.IndexCount == 12 && fbPage.TriangleCount == 4 && fbPage.SegmentCount == 1 && fbPage.SkippedItems == 1
                    && fbPage.SegmentArray[0].PageIndex == 0 && fbPage.SegmentArray[0].VertexCount == 8;
                check(pageSkip, "SKEL17E PageAvailable[1]=false：page1 的 cloak 项被跳过（SkippedItems=1）→ 仅 badge+tag 8v/12i/4tri/1 段(page0)",
                    $"v={fbPage.VertexCount}/{fbPage.IndexCount}/{fbPage.TriangleCount} seg={fbPage.SegmentCount} skipped={fbPage.SkippedItems}");
            }
            catch (Exception ex) { check(false, "SKEL17C–E NodeWorld/Flip/PageAvailable 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL17F — swap 动画：default 下 t=0 同 setup；t≥.25 → cloak_alt from default（page1 PointClamp/ffcc00ff）→ 11v/15i/5tri/2 段
            try
            {
                var sk2 = new Skeleton(data, atlas);
                var st = new SkeletalAnimationState(data);
                st.SetAnimation("swap", false);
                st.Seek(0.0); st.Apply(sk2); sk2.UpdateWorldTransform();
                var fb0 = SkeletalVertexAssembler.Build(SkeletalRenderDataBuilder.BuildAssemblyInput(sk2, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit));
                st.Seek(0.25); st.Apply(sk2); sk2.UpdateWorldTransform();
                var inSwap = SkeletalRenderDataBuilder.BuildAssemblyInput(sk2, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fbSwap = SkeletalVertexAssembler.Build(inSwap);
                bool swap0 = fb0.VertexCount == 12 && fb0.IndexCount == 18 && fb0.SegmentCount == 1;
                bool swapCounts = fbSwap.VertexCount == 11 && fbSwap.IndexCount == 15 && fbSwap.TriangleCount == 5 && fbSwap.SegmentCount == 2 && fbSwap.SkippedItems == 0
                    && inSwap.DrawItems[0].RegionName == "cloak_alt" && inSwap.DrawItems[0].PageIndex == 1 && inSwap.DrawItems[0].Sampler == SkeletalSamplerMode.PointClamp
                    && fbSwap.VertexArray[0].Color == new Color(255, 204, 0, 255) && fbSwap.VertexArray[3].Color == new Color(128, 128, 0, 255);
                check(swap0 && swapCounts,
                    "SKEL17F swap 动画渲染：default 下 t=0 同 setup（12v/18i/1 段）；t≥.25 cloak→default.cloak_alt（page1 PointClamp、ffcc00ff）→ 11v/15i/5tri/2 段，badge 色仍 (128,128,0,255)",
                    $"t0={swap0} swap={swapCounts} v={fbSwap.VertexCount}/{fbSwap.IndexCount}/{fbSwap.SegmentCount} c0={fbSwap.VertexArray[0].Color}");
            }
            catch (Exception ex) { check(false, "SKEL17F swap 渲染异常", ex.GetType().Name + ": " + ex.Message); }
        }

        // ===== P2-B：IK / Transform / updateOrder（SKEL18+） =====

        private static string HeroIkJsonText() => File.ReadAllText(FixturePath("hero_ik.skel"));
        private static float Deg(float d) => d * (MathF.PI / 180f);
        private static float ToDeg(float r) => r * (180f / MathF.PI);
        private static float RefNorm(float a)
        {
            const float twoPi = MathF.PI * 2f;
            a %= twoPi;
            if (a > MathF.PI) a -= twoPi;
            else if (a <= -MathF.PI) a += twoPi;
            return a;
        }
        private static Vector2 TipOf(Bone b) => b.World.TransformPoint(b.Data.Length, 0f);
        private static float WorldAngle(Bone b) => MathF.Atan2(b.World.M12, b.World.M11);

        /// <summary>P2-B 最小文档：root + 一/二骨链 + target + 1 region 槽；constraints 可空串。</summary>
        private static string ConstraintDoc(string bonesJson, string constraintsJson)
            => "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},"
             + "\"bones\":[" + bonesJson + "],"
             + "\"slots\":[{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}],"
             + "\"skins\":[{\"name\":\"default\",\"attachments\":{\"s\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}}}],"
             + "\"constraints\":[" + constraintsJson + "]}";

        private const string IkBones = "{\"name\":\"root\"},{\"name\":\"arm\",\"parent\":\"root\",\"length\":40},{\"name\":\"hand\",\"parent\":\"arm\",\"x\":40,\"length\":30},{\"name\":\"target\",\"parent\":\"root\",\"x\":50}";

        private static string Ik1Doc(int tx, int ty, string extra = "")
            => "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},"
             + "\"bones\":[{\"name\":\"root\"},{\"name\":\"aim\",\"parent\":\"root\",\"x\":10,\"y\":20,\"rotation\":20,\"length\":40},{\"name\":\"target\",\"parent\":\"root\",\"x\":" + tx + ",\"y\":" + ty + "}],"
             + "\"slots\":[{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}],"
             + "\"skins\":[{\"name\":\"default\",\"attachments\":{\"s\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}}}],"
             + "\"constraints\":[{\"type\":\"ik\",\"name\":\"ik1\",\"bones\":[\"aim\"],\"target\":\"target\"" + extra + "}]}";

        private static string Ik2Doc(int tx, int ty, string extra = "")
            => "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},"
             + "\"bones\":[{\"name\":\"root\"},{\"name\":\"arm\",\"parent\":\"root\",\"length\":40},{\"name\":\"hand\",\"parent\":\"arm\",\"x\":40,\"length\":30},{\"name\":\"target\",\"parent\":\"root\",\"x\":" + tx + ",\"y\":" + ty + "}],"
             + "\"slots\":[{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}],"
             + "\"skins\":[{\"name\":\"default\",\"attachments\":{\"s\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}}}],"
             + "\"constraints\":[{\"type\":\"ik\",\"name\":\"ik2\",\"bones\":[\"arm\",\"hand\"],\"target\":\"target\"" + extra + "}]}";

        /// <summary>独立参考（按 25A §13 冻结公式书写，不调用生产求解器）：1 骨 IK。aim setup=(10,20,rot20°,len40,scale1,1)。</summary>
        private static (float rot, float sx, float sy, float tipX, float tipY) RefIk1(int tx, int ty, float mix = 1f, bool stretch = false, bool compress = false, bool uniform = false)
        {
            const float ax = 10f, ay = 20f, len0 = 40f;
            float dx = tx - ax, dy = ty - ay;
            float d = MathF.Sqrt(dx * dx + dy * dy);
            float sx = 1f, sy = 1f;
            if (d < 1e-6f)
                return (Deg(20f), 1f, 1f, ax + len0 * MathF.Cos(Deg(20f)), ay + len0 * MathF.Sin(Deg(20f))); // 退化：不旋转/不缩放
            if (stretch && d > len0) { float k = d / len0; float ke = 1f + (k - 1f) * mix; sx *= ke; if (uniform) sy *= ke; }
            else if (compress && d < len0) { float k = d / len0; float ke = 1f + (k - 1f) * mix; sx *= ke; if (uniform) sy *= ke; }
            float theta = MathF.Atan2(dy, dx);
            float rot = Deg(20f) + RefNorm(theta - Deg(20f)) * mix;
            return (rot, sx, sy, ax + len0 * sx * MathF.Cos(rot), ay + len0 * sx * MathF.Sin(rot));
        }

        /// <summary>独立参考（按 25A §13 冻结公式书写）：2 骨 IK，arm=(0,0,len40) hand=(40,0,len30)；返回两骨旋转增量/scale/末端参考座标。</summary>
        private static (float armRot, float handRot, float armSx, float armSy, float tipX, float tipY) RefIk2(
            float tx, float ty, bool bendPositive = true, float mix = 1f, bool stretch = false, bool compress = false, bool uniform = false, float softness = 0f)
        {
            const float l10 = 40f, l20 = 30f;
            float dx = tx, dy = ty;
            float d = MathF.Sqrt(dx * dx + dy * dy);
            float armSx = 1f, armSy = 1f;
            float reach0 = l10 + l20, minReach0 = MathF.Abs(l10 - l20);
            if (stretch && d > reach0) { float k = d / reach0; float ke = 1f + (k - 1f) * mix; armSx *= ke; if (uniform) armSy *= ke; }
            else if (compress && d < minReach0) { float k = d / minReach0; float ke = 1f + (k - 1f) * mix; armSx *= ke; if (uniform) armSy *= ke; }
            float l1 = l10 * armSx, l2 = l20 * armSx;
            float reach = l1 + l2, minReach = MathF.Abs(l1 - l2);
            float sf = 1f;
            if (softness > 0f && reach > 1e-5f)
            {
                float q = (d - (reach - softness)) / softness;
                q = Math.Clamp(q, 0f, 1f);
                sf = 1f - 0.5f * q;
            }
            float alphaRot = mix * sf;
            float dc = Math.Clamp(d, minReach, reach);
            float beta = MathF.Atan2(dy, dx);
            float cosA = Math.Clamp((dc * dc + l1 * l1 - l2 * l2) / (2f * dc * l1), -1f, 1f);
            float cosG = Math.Clamp((l1 * l1 + l2 * l2 - dc * dc) / (2f * l1 * l2), -1f, 1f);
            // float 噪声吸附：l1+l2==d 时 cosG 数学上=-1（实测 -0.99999 → 假 -0.028°）
            if (MathF.Abs(cosA - 1f) < 1e-5f) cosA = 1f; else if (MathF.Abs(cosA + 1f) < 1e-5f) cosA = -1f;
            if (MathF.Abs(cosG - 1f) < 1e-5f) cosG = 1f; else if (MathF.Abs(cosG + 1f) < 1e-5f) cosG = -1f;
            float alphaA = MathF.Acos(cosA), gamma = MathF.Acos(cosG);
            float s = bendPositive ? 1f : -1f;
            float theta1 = beta + s * alphaA;
            float theta2 = theta1 - s * (MathF.PI - gamma);
            float armRot = RefNorm(theta1) * alphaRot;            // 初始 arm.Rotation=0, φ1=0
            float phiCDes = RefNorm(theta2 - armRot);
            float handRot = RefNorm(phiCDes) * alphaRot;           // 初始 hand.Rotation=0, φC0=0
            float w2 = armRot + handRot;
            float tipX = l1 * MathF.Cos(armRot) + l2 * MathF.Cos(w2);
            float tipY = l1 * MathF.Sin(armRot) + l2 * MathF.Sin(w2);
            return (armRot, handRot, armSx, armSy, tipX, tipY);
        }

        /// <summary>SKEL18 — constraints 解析/默认值/稳定排序/错误码/P2 闸门。</summary>
        private static void ConstraintParseChecks(Action<bool, string, string> check)
        {
            string full = "{\"type\":\"ik\",\"name\":\"ikMain\",\"order\":-3,\"bones\":[\"arm\",\"hand\"],\"target\":\"target\",\"mix\":0.5,\"bendPositive\":false,\"compress\":true,\"stretch\":true,\"uniform\":true,\"softness\":12},"
                + "{\"type\":\"transform\",\"name\":\"tfMain\",\"order\":7,\"source\":\"arm\",\"bones\":[\"hand\",\"target\"],\"rotation\":30,\"x\":4,\"y\":-5,\"scaleX\":0.5,\"scaleY\":-0.25,\"shearY\":10,\"rotateMix\":0.25,\"translateMix\":0.5,\"scaleMix\":0.75,\"shearMix\":1,\"local\":true,\"relative\":true}";
            var d = SkeletonJsonReader.Parse(ConstraintDoc(IkBones, full), "c.skel", "C");
            bool ik = d.Constraints.Count == 2 && d.Constraints[0] is IkConstraintData ikd && ikd.Name == "ikMain" && ikd.Type == ConstraintType.Ik
                && ikd.Order == -3 && ikd.DataIndex == 0 && ikd.BoneNames.SequenceEqual(new[] { "arm", "hand" }) && ikd.BoneIndices.SequenceEqual(new[] { 1, 2 })
                && ikd.TargetBoneName == "target" && ikd.TargetBoneIndex == 3 && Near(ikd.Mix, 0.5f) && !ikd.BendPositive
                && ikd.Compress && ikd.Stretch && ikd.Uniform && Near(ikd.Softness, 12f);
            bool tf = d.Constraints[1] is TransformConstraintData tfd && tfd.Name == "tfMain" && tfd.Type == ConstraintType.Transform && tfd.Order == 7 && tfd.DataIndex == 1
                && tfd.SourceBoneName == "arm" && tfd.SourceBoneIndex == 1 && tfd.BoneNames.SequenceEqual(new[] { "hand", "target" }) && tfd.BoneIndices.SequenceEqual(new[] { 2, 3 })
                && Near(tfd.Rotation, Deg(30f), 1e-5f) && Near(tfd.X, 4f) && Near(tfd.Y, -5f) && Near(tfd.ScaleX, 0.5f) && Near(tfd.ScaleY, -0.25f) && Near(tfd.ShearY, Deg(10f), 1e-5f)
                && Near(tfd.RotateMix, 0.25f) && Near(tfd.TranslateMix, 0.5f) && Near(tfd.ScaleMix, 0.75f) && Near(tfd.ShearMix, 1f) && tfd.Local && tfd.Relative;
            bool sorted = d.SortedConstraints.Count == 2 && d.SortedConstraints[0].Name == "ikMain" && d.SortedConstraints[1].Name == "tfMain"
                && d.ConstraintCount == 2 && d.TryGetConstraint("tfMain", out ConstraintData tfc) && ReferenceEquals(tfc, d.Constraints[1]) && !d.TryGetConstraint("nope", out _);
            check(ik && tf && sorted, "SKEL18A constraints 解析：ik（bones/target/mix/bendPositive/compress/stretch/uniform/softness/order）与 transform（source/bones/6 offsets 度→弧度/4 mixes/local/relative）；Constraints 文件序 + SortedConstraints 求解序 + TryGetConstraint",
                $"ik={ik} tf={tf} sorted={sorted}");

            var dd = SkeletonJsonReader.Parse(ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"ikDef\",\"bones\":[\"arm\"],\"target\":\"target\"},{\"type\":\"transform\",\"name\":\"tfDef\",\"source\":\"arm\",\"bones\":[\"hand\"]}"), "c.skel", "C");
            bool defs = dd.Constraints[0] is IkConstraintData di && Near(di.Mix, 1f) && di.BendPositive && !di.Compress && !di.Stretch && !di.Uniform && di.Softness == 0f && di.Order == 0
                && dd.Constraints[1] is TransformConstraintData dt && dt.Rotation == 0f && dt.X == 0f && dt.Y == 0f && dt.ScaleX == 0f && dt.ScaleY == 0f && dt.ShearY == 0f
                && Near(dt.RotateMix, 1f) && Near(dt.TranslateMix, 1f) && Near(dt.ScaleMix, 1f) && Near(dt.ShearMix, 1f) && !dt.Local && !dt.Relative && dt.Order == 0;
            check(defs, "SKEL18B 约束默认值：ik mix=1/bendPositive=true/compress,stretch,uniform=false/softness=0/order=0；transform offsets 全 0/4 mixes=1/local,relative=false/order=0", "defs=" + defs);

            string sortBones = "{\"name\":\"root\"},{\"name\":\"src\",\"parent\":\"root\",\"rotation\":10},{\"name\":\"t0\",\"parent\":\"root\"},{\"name\":\"t1\",\"parent\":\"root\"},{\"name\":\"t2\",\"parent\":\"root\"},{\"name\":\"t3\",\"parent\":\"root\"},{\"name\":\"t4\",\"parent\":\"root\"}";
            var sc = new (string name, int order)[5] { ("c0", 5), ("c1", 0), ("c2", 5), ("c3", 0), ("c4", -2) };
            string sortCons = string.Join(",", sc.Select((x, i) => "{\"type\":\"transform\",\"name\":\"" + x.name + "\",\"order\":" + x.order + ",\"source\":\"src\",\"bones\":[\"t" + i + "\"]}"));
            var ds = SkeletonJsonReader.Parse(ConstraintDoc(sortBones, sortCons), "c.skel", "C");
            string sortedNames = string.Join(",", ds.SortedConstraints.Select(x => x.Name));
            bool orderOk = sortedNames == "c4,c1,c3,c0,c2" && ds.SortedConstraints.Select(x => x.DataIndex).SequenceEqual(new[] { 4, 1, 3, 0, 2 })
                && ds.Constraints.Select(x => x.Name).SequenceEqual(new[] { "c0", "c1", "c2", "c3", "c4" });
            var skS = new Skeleton(ds);
            bool instOrder = skS.Constraints.Count == 5 && string.Join(",", skS.Constraints.Select(x => x.Name)) == "c4,c1,c3,c0,c2"
                && skS.Constraints.Select(x => x.DataIndex).SequenceEqual(new[] { 4, 1, 3, 0, 2 })
                && skS.Constraints[0] is TransformConstraintInstance tci0 && tci0.Order == -2 && tci0.DataIndex == 4
                && skS.TryGetConstraint("c2", out ConstraintInstance c2i) && ReferenceEquals(c2i, skS.Constraints[4]);
            check(orderOk && instOrder, "SKEL18C updateOrder 稳定排序：order [5,0,5,0,-2]（文件序 0..4）→ 求解序 c4,c1,c3,c0,c2（DataIndex 4,1,3,0,2）；同 order 保文件序；Skeleton.Constraints 与 SortedConstraints 一致、TryGetConstraint 可查",
                $"orderOk={orderOk} inst={instOrder} sorted={sortedNames}");

            var d0 = SkeletonJsonReader.Parse(ConstraintDoc(IkBones, ""), "c.skel", "C");
            var d0b = SkeletonJsonReader.Parse(ConstraintDoc(IkBones, "").Replace(",\"constraints\":[]", ""), "c.skel", "C");
            check(d0.Constraints.Count == 0 && d0.SortedConstraints.Count == 0 && d0.ConstraintCount == 0 && d0b.Constraints.Count == 0 && new Skeleton(d0).Constraints.Count == 0,
                "SKEL18D constraints 缺失或空数组合法 → Constraints/SortedConstraints 为空，Skeleton.Constraints 为空", $"empty={d0.Constraints.Count}/{d0b.Constraints.Count}");

            ExpectSkelError(check, "SKEL18E constraints 非数组 → TYPE_MISMATCH@constraints", ConstraintDoc(IkBones, "").Replace("\"constraints\":[]", "\"constraints\":{}"), "TYPE_MISMATCH", "constraints");
            ExpectSkelError(check, "SKEL18F 约束 type=mystery（未知类型；slider 自 2026-12-21 起已支持）→ P2_NOT_SUPPORTED@constraints[0].type", ConstraintDoc(IkBones, "{\"type\":\"mystery\",\"name\":\"p\"}"), "P2_NOT_SUPPORTED", "constraints[0].type");
            ExpectSkelError(check, "SKEL18G 约束 type=physics 缺 bone → MISSING_FIELD@constraints[0]（P3a-2 起已支持）", ConstraintDoc(IkBones, "{\"type\":\"physics\",\"name\":\"p\"}"), "MISSING_FIELD", "constraints[0]");
            ExpectSkelError(check, "SKEL18H 约束 skin:true → P2_NOT_SUPPORTED@constraints[0].skin", ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"k\",\"bones\":[\"arm\"],\"target\":\"target\",\"skin\":true}"), "P2_NOT_SUPPORTED", "constraints[0].skin");
            ExpectSkelError(check, "SKEL18I 约束名重复 → DUPLICATE_NAME@constraints[1].name", ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"dup\",\"bones\":[\"arm\"],\"target\":\"target\"},{\"type\":\"ik\",\"name\":\"dup\",\"bones\":[\"arm\"],\"target\":\"target\"}"), "DUPLICATE_NAME", "constraints[1].name");
            ExpectSkelError(check, "SKEL18J 缺必填 type → MISSING_FIELD", ConstraintDoc(IkBones, "{\"name\":\"k\"}"), "MISSING_FIELD", "constraints[0]");
            ExpectSkelError(check, "SKEL18K 缺必填 target → MISSING_FIELD@constraints[0].target", ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"k\",\"bones\":[\"arm\"]}"), "MISSING_FIELD", "constraints[0].target");
            ExpectSkelError(check, "SKEL18L ik.bones 长度 0 → VALUE_OUT_OF_RANGE@constraints[0].bones", ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"k\",\"bones\":[],\"target\":\"target\"}"), "VALUE_OUT_OF_RANGE", "constraints[0].bones");
            ExpectSkelError(check, "SKEL18M ik.bones 长度 3 → VALUE_OUT_OF_RANGE@constraints[0].bones", ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"k\",\"bones\":[\"root\",\"arm\",\"hand\"],\"target\":\"target\"}"), "VALUE_OUT_OF_RANGE", "constraints[0].bones");
            ExpectSkelError(check, "SKEL18N 2 骨 IK 非直接子骨（root→hand）→ VALUE_OUT_OF_RANGE@constraints[0].bones[1]", ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"k\",\"bones\":[\"root\",\"hand\"],\"target\":\"target\"}"), "VALUE_OUT_OF_RANGE", "constraints[0].bones[1]");
            ExpectSkelError(check, "SKEL18O IK 引用不存在骨 ghost → REF_NOT_FOUND@constraints[0].bones[0]", ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"k\",\"bones\":[\"ghost\"],\"target\":\"target\"}"), "REF_NOT_FOUND", "constraints[0].bones[0]");
            ExpectSkelError(check, "SKEL18P IK target 不存在 → REF_NOT_FOUND@constraints[0].target", ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"k\",\"bones\":[\"arm\"],\"target\":\"ghost\"}"), "REF_NOT_FOUND", "constraints[0].target");
            ExpectSkelError(check, "SKEL18Q transform source 不存在 → REF_NOT_FOUND@constraints[0].source", ConstraintDoc(IkBones, "{\"type\":\"transform\",\"name\":\"k\",\"source\":\"ghost\",\"bones\":[\"hand\"]}"), "REF_NOT_FOUND", "constraints[0].source");
            ExpectSkelError(check, "SKEL18R transform.bones 为空 → VALUE_OUT_OF_RANGE@constraints[0].bones", ConstraintDoc(IkBones, "{\"type\":\"transform\",\"name\":\"k\",\"source\":\"arm\",\"bones\":[]}"), "VALUE_OUT_OF_RANGE", "constraints[0].bones");
            ExpectSkelError(check, "SKEL18S transform.bones 重复（hand,hand）→ VALUE_OUT_OF_RANGE@constraints[0].bones[1]", ConstraintDoc(IkBones, "{\"type\":\"transform\",\"name\":\"k\",\"source\":\"arm\",\"bones\":[\"hand\",\"hand\"]}"), "VALUE_OUT_OF_RANGE", "constraints[0].bones[1]");
            ExpectSkelError(check, "SKEL18T transform.bones 非字符串 → TYPE_MISMATCH@constraints[0].bones[1]", ConstraintDoc(IkBones, "{\"type\":\"transform\",\"name\":\"k\",\"source\":\"arm\",\"bones\":[\"hand\",5]}"), "TYPE_MISMATCH", "constraints[0].bones[1]");
            ExpectSkelError(check, "SKEL18U mix=1.5 越界 → VALUE_OUT_OF_RANGE@constraints[0].mix", ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"k\",\"bones\":[\"arm\"],\"target\":\"target\",\"mix\":1.5}"), "VALUE_OUT_OF_RANGE", "constraints[0].mix");
            ExpectSkelError(check, "SKEL18V softness=-1 越界 → VALUE_OUT_OF_RANGE@constraints[0].softness", ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"k\",\"bones\":[\"arm\"],\"target\":\"target\",\"softness\":-1}"), "VALUE_OUT_OF_RANGE", "constraints[0].softness");
            ExpectSkelError(check, "SKEL18W order=1.5 非整数 → TYPE_MISMATCH@constraints[0].order", ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"k\",\"order\":1.5,\"bones\":[\"arm\"],\"target\":\"target\"}"), "TYPE_MISMATCH", "constraints[0].order");
            ExpectSkelError(check, "SKEL18X order=1000001 越界 → VALUE_OUT_OF_RANGE@constraints[0].order", ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"k\",\"order\":1000001,\"bones\":[\"arm\"],\"target\":\"target\"}"), "VALUE_OUT_OF_RANGE", "constraints[0].order");
            ExpectSkelError(check, "SKEL18Y IK 未知字段 → UNKNOWN_FIELD@constraints[0].foo", ConstraintDoc(IkBones, "{\"type\":\"ik\",\"name\":\"k\",\"bones\":[\"arm\"],\"target\":\"target\",\"foo\":1}"), "UNKNOWN_FIELD", "constraints[0].foo");
            ExpectSkelError(check, "SKEL18Z transform rotateMix=2 越界 → VALUE_OUT_OF_RANGE@constraints[0].rotateMix", ConstraintDoc(IkBones, "{\"type\":\"transform\",\"name\":\"k\",\"source\":\"arm\",\"bones\":[\"hand\"],\"rotateMix\":2}"), "VALUE_OUT_OF_RANGE", "constraints[0].rotateMix");

            string ikOne = "{\"type\":\"ik\",\"name\":\"k\",\"bones\":[\"arm\"],\"target\":\"target\"}";
            string animDoc = ConstraintDoc(IkBones, ikOne);
            animDoc = animDoc.Substring(0, animDoc.Length - 1).TrimEnd() + ",\"animations\":{\"a\":{\"constraints\":{\"ghost\":{\"mix\":[{\"time\":0,\"value\":0.5}]}}}}}";
            ExpectSkelError(check, "SKEL18AA 动画 constraints 时间轴引用不存在约束 → REF_NOT_FOUND@animations.a.constraints.ghost（P3a-2b 起 constraints 时间轴合法）", animDoc, "REF_NOT_FOUND", "animations.a.constraints.ghost");
            string overCons = string.Join(",", Enumerable.Range(0, 513).Select(i => "{\"type\":\"ik\",\"name\":\"c" + i + "\",\"bones\":[\"arm\"],\"target\":\"target\"}"));
            ExpectSkelError(check, "SKEL18AB 约束数 513 > 512 → LIMIT_EXCEEDED@constraints", ConstraintDoc(IkBones, overCons), "LIMIT_EXCEEDED", "constraints");
        }

        /// <summary>SKEL19 — 1 骨 IK：方向/mix/stretch/compress/uniform/退化/稳定性。</summary>
        private static void IkOneBoneChecks(Action<bool, string, string> check)
        {
            Skeleton Make(string extra, int tx = 40, int ty = 20) => new Skeleton(SkeletonJsonReader.Parse(Ik1Doc(tx, ty, extra), "ik1.skel", "Ik1"));
            string D(float f) => ToDeg(f).ToString("F4");
            void Chk(string id, string extra, int tx, int ty, float mix, bool stretch, bool compress, bool uniform, string what)
            {
                try
                {
                    var sk = Make(extra, tx, ty);
                    var aim = sk.FindBone("aim")!;
                    var r = RefIk1(tx, ty, mix, stretch, compress, uniform);
                    bool ok = Near(aim.Rotation, r.rot, 2e-4f) && Near(aim.ScaleX, r.sx, 2e-4f) && Near(aim.ScaleY, r.sy, 2e-4f)
                        && NearV(TipOf(aim), new Vector2(r.tipX, r.tipY), 2e-3f)
                        && Near(WorldAngle(aim), r.rot, 2e-4f);
                    check(ok, "SKEL19 " + id + " " + what,
                        $"rot={D(aim.Rotation)}° expected={D(r.rot)}° sx={aim.ScaleX:F4}/{r.sx:F4} sy={aim.ScaleY:F4}/{r.sy:F4} tip=({TipOf(aim).X:F2},{TipOf(aim).Y:F2})");
                }
                catch (Exception ex) { check(false, "SKEL19 " + id + " 异常", ex.GetType().Name + ": " + ex.Message); }
            }
            Chk("A", "", 40, 20, 1f, false, false, false, "方向对准（target 40,20）：mix=1 → aim.Rotation=0°（-20° 修正），世界 X 方向 0°，scale 不变，tip=(50,20) 越过目标方向");
            Chk("B", ",\"mix\":0.5", 40, 20, 0.5f, false, false, false, "mix=0.5 → 旋转插值一半：Rotation=10°，世界方向 10°");
            Chk("C", ",\"mix\":0", 40, 20, 0f, false, false, false, "mix=0 → 不修正：Rotation 保持 20°、scale=1");
            Chk("D", ",\"stretch\":true", 90, 20, 1f, true, false, false, "stretch 过远（target 90,20，d=80>L=40）→ ScaleX=2、Rotation=0°，tip=(90,20)=target");
            Chk("E", ",\"stretch\":true,\"mix\":0.5", 90, 20, 0.5f, true, false, false, "stretch mix=.5 → kEff=1.5：ScaleX=1.5、Rotation=10°、tip=参考");
            Chk("F", ",\"stretch\":true,\"uniform\":true", 90, 20, 1f, true, false, true, "stretch+uniform → ScaleX=ScaleY=2");
            Chk("G", ",\"compress\":true", 30, 20, 1f, false, true, false, "compress 过近（target 30,20，d=20<40）→ ScaleX=.5、Rotation=0°、tip=(30,20)=target");
            Chk("H", ",\"compress\":true,\"uniform\":true", 30, 20, 1f, false, true, true, "compress+uniform → ScaleX=ScaleY=.5");
            Chk("I", ",\"compress\":true,\"mix\":0.5", 30, 20, 0.5f, false, true, false, "compress mix=.5 → kEff=.75：ScaleX=.75、Rotation=10°");
            Chk("J", ",\"compress\":false", 30, 20, 1f, false, false, false, "compress=false 的过近目标：只转方向（0°）不缩放（ScaleX=1），tip=(50,20) 越过 target");
            Chk("K", ",\"stretch\":false", 90, 20, 1f, false, false, false, "stretch=false 的过远目标：只转方向（0°）不缩放（ScaleX=1），tip=(50,20) 未达 target");
            Chk("L", "", 10, 20, 1f, false, false, false, "退化：target 与骨原点重合（d=0）→ 不旋转（保持 20°）、不缩放、不 NaN");
            try
            {
                var skv = Make(",\"stretch\":true,\"scaleYMode\":2", 90, 20);
                var aimv = skv.FindBone("aim")!;
                var skc = Make(",\"compress\":true,\"scaleYMode\":\"volume\"", 30, 20);
                var aimc = skc.FindBone("aim")!;
                bool volOk = Near(aimv.ScaleX, 2f, 2e-4f) && Near(aimv.ScaleY, 0.5f, 2e-4f)
                    && Near(aimc.ScaleX, 0.5f, 2e-4f) && Near(aimc.ScaleY, 1.75f, 2e-4f);
                var skm = Make(",\"stretch\":true,\"scaleYMode\":\"uniform\"", 90, 20);
                var aimm = skm.FindBone("aim")!;
                volOk &= Near(aimm.ScaleX, 2f, 2e-4f) && Near(aimm.ScaleY, 2f, 2e-4f);
                check(volOk, "SKEL19V IK 4.3 scaleYMode：volume+stretch(k=2)→ScaleX=2/ScaleY=.5；volume+compress(k=.5)→ScaleX=.5/ScaleY=1.75（s<0.7 平滑）；字符串 uniform 等价旧 uniform", $"vol=({aimv.ScaleX:F4},{aimv.ScaleY:F4}) comp=({aimc.ScaleX:F4},{aimc.ScaleY:F4}) uni=({aimm.ScaleX:F4},{aimm.ScaleY:F4})");
            }
            catch (Exception ex) { check(false, "SKEL19V 异常", ex.GetType().Name + ": " + ex.Message); }
            try
            {
                var sk = Make(",\"stretch\":true,\"uniform\":true", 90, 20);
                var aim = sk.FindBone("aim")!;
                int pv0 = sk.PoseVersion;
                sk.UpdateWorldTransform();
                bool stable = sk.PoseVersion == pv0 + 1 && Near(aim.ScaleX, 2f, 1e-4f) && Near(aim.ScaleY, 2f, 1e-4f) && Near(aim.Rotation, 0f, 1e-4f)
                    && NearV(TipOf(aim), new Vector2(90f, 20f), 2e-3f);
                check(stable, "SKEL19M 1 骨 IK 已收敛后再 UpdateWorldTransform：ScaleX/ScaleY 不再累积（=2）、Rotation=0、tip 仍为 target；PoseVersion +1",
                    $"sx={aim.ScaleX:F4} sy={aim.ScaleY:F4} pv={sk.PoseVersion}");
            }
            catch (Exception ex) { check(false, "SKEL19M 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL20 — 2 骨 IK：可达/过近/过远/bend/mix/stretch/compress/uniform/softness/退化。</summary>
        private static void IkTwoBoneChecks(Action<bool, string, string> check)
        {
            string D(float f) => ToDeg(f).ToString("F4");
            void Chk(string id, int tx, int ty, string extra, bool bend, float mix, bool stretch, bool compress, bool uniform, float softness, string what, float tipTol = 3e-3f)
            {
                try
                {
                    var sk = new Skeleton(SkeletonJsonReader.Parse(Ik2Doc(tx, ty, extra), "ik2.skel", "Ik2"));
                    var arm = sk.FindBone("arm")!; var hand = sk.FindBone("hand")!;
                    var r = RefIk2(tx, ty, bend, mix, stretch, compress, uniform, softness);
                    bool ok = Near(arm.Rotation, r.armRot, 3e-4f) && Near(hand.Rotation, r.handRot, 3e-4f)
                        && Near(arm.ScaleX, r.armSx, 3e-4f) && Near(arm.ScaleY, r.armSy, 3e-4f)
                        && NearV(TipOf(hand), new Vector2(r.tipX, r.tipY), tipTol);
                    check(ok, "SKEL20 " + id + " " + what,
                        $"arm={D(arm.Rotation)}° exp={D(r.armRot)}° hand={D(hand.Rotation)}° exp={D(r.handRot)}° sx={arm.ScaleX:F5}/{r.armSx:F5} sy={arm.ScaleY:F5}/{r.armSy:F5} tip=({TipOf(hand).X:F3},{TipOf(hand).Y:F3}) exp=({r.tipX:F3},{r.tipY:F3})");
                }
                catch (Exception ex) { check(false, "SKEL20 " + id + " 异常", ex.GetType().Name + ": " + ex.Message); }
            }
            Chk("A", 50, 0, "", true, 1f, false, false, false, 0f, "可达 target=(50,0)：独立闭式解 arm=+36.8699°、hand local=-90°（世界 -53.1301°）；tip=(50,0)=target（端点命中）；scale 不变");
            Chk("B", 50, 0, ",\"bendPositive\":false", false, 1f, false, false, false, 0f, "bendPositive=false：镜像弯折 arm=-36.8699°、hand local=+90°；tip 仍=(50,0)");
            Chk("C", 100, 0, "", true, 1f, false, false, false, 0f, "过远且 stretch=false（d=100>reach 70）：夹紧 d_c=70 → 两骨共线（rot 0/0）、scale 不变、tip=(70,0)（最近可达点，未命中 target）");
            Chk("D", 100, 0, ",\"stretch\":true", true, 1f, true, false, false, 0f, "过远 stretch=true：k=100/70 → arm.ScaleX=1.428571、ScaleY=1、rot 0/0、tip=(100,0)=target");
            Chk("E", 100, 0, ",\"stretch\":true,\"mix\":0.5", true, 0.5f, true, false, false, 0f, "stretch mix=.5：kEff=1.2142857 → ScaleX=1.2142857、tip=(85,0)（未达 target）");
            Chk("F", 100, 0, ",\"stretch\":true,\"uniform\":true", true, 1f, true, false, true, 0f, "stretch+uniform：ScaleX=ScaleY=1.428571、tip=(100,0)");
            Chk("G", 25, 72, ",\"compress\":true,\"uniform\":true", true, 1f, false, true, true, 0f, "过近 compress+uniform（target 25,72；d=5.385<minReach 10）：k=0.538516 → arm.ScaleX=ScaleY=0.538516、arm=+21.8014°、hand=180°、tip=(25,72)=target");
            Chk("H", 25, 72, ",\"compress\":true", true, 1f, false, true, false, 0f, "过近 compress（不 uniform）：ScaleX=0.538516、ScaleY=1、tip=(25,72)");
            Chk("I", 25, 72, "", true, 1f, false, false, false, 0f, "过近 compress=false：d_c=10 → 不缩放、arm 21.8014°、hand 180°、tip=(29.28,73.72)（按 d_c 折叠，未命中 target）");
            Chk("J", 50, 0, ",\"mix\":0.5", true, 0.5f, false, false, false, 0f, "mix=.5 可达：arm=18.435°、hand=-35.7825°（世界 -17.3475°）、tip=参考（约 66.58,3.70）离 target 尚远");
            Chk("K", 60, 20, ",\"softness\":20", true, 1f, false, false, false, 20f, "softness=20 近伸直（target 60,20；d=63.2456，reach=70）：q=.6623、alphaRot=.6689 → 旋转修正衰减；tip=参考");
            Chk("L", 40, 10, ",\"softness\":20", true, 1f, false, false, false, 20f, "softness 未进入衰减区（d=41.23 ≤ reach-softness=50 → q=0）→ 与无 softness 的解相同（tip=target）");
            Chk("M", 80, 60, ",\"softness\":20", true, 1f, false, false, false, 20f, "softness 过远（d=100>reach 70 → q=1 → alphaRot=.5；不缩放，d_c=70）：旋转修正减半、tip=参考");
            try
            {
                var sk = new Skeleton(SkeletonJsonReader.Parse(Ik2Doc(50, 0), "ik2.skel", "Ik2"));
                var arm = sk.FindBone("arm")!; var hand = sk.FindBone("hand")!;
                var tip0 = TipOf(hand);
                int pv0 = sk.PoseVersion;
                sk.UpdateWorldTransform();
                bool idem = NearV(TipOf(hand), tip0, 1e-4f) && NearV(TipOf(hand), new Vector2(50f, 0f), 2e-3f)
                    && Near(arm.Rotation, Deg(36.8699f), 3e-4f) && Near(hand.Rotation, Deg(-90f), 3e-4f) && sk.PoseVersion == pv0 + 1;
                check(idem, "SKEL20N 2 骨 IK 收敛后再 UpdateWorldTransform 幂等（mix=1 可达）：arm=36.8699°、hand=-90°、tip=(50,0) 不变；PoseVersion 只 +1",
                    $"arm={D(arm.Rotation)}° hand={D(hand.Rotation)}° tip=({TipOf(hand).X:F3},{TipOf(hand).Y:F3})");
            }
            catch (Exception ex) { check(false, "SKEL20N 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        private static bool NearDeg(float radians, float degrees, float tolDeg = 5e-3f) => Near(radians, Deg(degrees), Deg(tolDeg));

        /// <summary>独立世界量读取（按 §13 公式：r=atan2(M12,M11), sx=|X 基|, sy=|Y 基|, shy=angle(Y)-r-90°）。</summary>
        private static (float r, float x, float y, float sx, float sy, float shy) WorldMetrics(in Affine2D w)
        {
            float r = MathF.Atan2(w.M12, w.M11);
            float sx = MathF.Sqrt(w.M11 * w.M11 + w.M12 * w.M12);
            float sy = MathF.Sqrt(w.M21 * w.M21 + w.M22 * w.M22);
            float shy = RefNorm(MathF.Atan2(w.M22, w.M21) - r - MathF.PI * 0.5f);
            return (r, w.M31, w.M32, sx, sy, shy);
        }
        private static bool NearMetrics(in Affine2D w, float rDeg, float x, float y, float sx, float sy, float shyDeg, float posTol = 5e-3f, float angTol = 8e-3f, float sclTol = 2e-3f)
        {
            var m = WorldMetrics(w);
            return NearDeg(m.r, rDeg, angTol) && Near(m.x, x, posTol) && Near(m.y, y, posTol) && Near(m.sx, sx, sclTol) && Near(m.sy, sy, sclTol) && NearDeg(m.shy, shyDeg, angTol);
        }
        private static bool SameLocal(Bone b, float x, float y, float rotDeg, float sx, float sy, float shyDeg, float posTol = 5e-3f, float angTol = 8e-3f, float sclTol = 3e-3f)
            => Near(b.X, x, posTol) && Near(b.Y, y, posTol) && NearDeg(b.Rotation, rotDeg, angTol) && Near(b.ScaleX, sx, sclTol) && Near(b.ScaleY, sy, sclTol)
               && NearDeg(b.ShearY, shyDeg, angTol) && Near(b.ShearX, 0f, 5e-4f);

        /// <summary>SKEL21 — Transform 约束：local/relative 四种组合、4 个 mix、6 offsets（加性）、目标数、source 快照、mix=0 保留当前值。</summary>
        private static void TransformConstraintChecks(Action<bool, string, string> check)
        {
            const string TfBones = "{\"name\":\"root\"},{\"name\":\"src\",\"parent\":\"root\",\"x\":10,\"y\":5,\"rotation\":30,\"scaleX\":2,\"scaleY\":1.5,\"shearY\":10},"
                + "{\"name\":\"t1\",\"parent\":\"root\"},{\"name\":\"t2\",\"parent\":\"root\",\"rotation\":20,\"x\":7,\"y\":8,\"scaleX\":1.3,\"scaleY\":0.9,\"shearY\":4}";

            // SKEL21A — local + relative=false：desired=source+offset（四个 mix=1）
            try
            {
                string conA = "{\"type\":\"transform\",\"name\":\"tfA\",\"source\":\"src\",\"bones\":[\"t1\"],\"rotation\":5,\"x\":3,\"y\":-2,\"scaleX\":0.5,\"scaleY\":-0.25,\"shearY\":2,\"local\":true,\"relative\":false}";
                var sk = new Skeleton(SkeletonJsonReader.Parse(ConstraintDoc(TfBones, conA), "tf.skel", "Tf"));
                var t1 = sk.FindBone("t1")!; var src = sk.FindBone("src")!;
                bool ok = SameLocal(t1, 13f, 3f, 35f, 2.5f, 1.25f, 12f) && SameLocal(src, 10f, 5f, 30f, 2f, 1.5f, 10f);
                check(ok, "SKEL21A Transform local+absolute：source(10,5,30°,2,1.5,shear10°) + offsets(5°,+3,−2,+0.5,−0.25,+2°) → t1 local=(13,3,35°,2.5,1.25,12°)（四个 mix=1；offsets 全加性，scale 也是加性）；source 不变",
                    $"t1=(X{t1.X:F3},Y{t1.Y:F3},rot{ToDeg(t1.Rotation):F3}°,sx{t1.ScaleX:F3},sy{t1.ScaleY:F3},shy{ToDeg(t1.ShearY):F3}°)");
            }
            catch (Exception ex) { check(false, "SKEL21A 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL21B — local + relative=false + 四 mix=.5（以 target setup 为混合基准）
            try
            {
                string conB = "{\"type\":\"transform\",\"name\":\"tfB\",\"source\":\"src\",\"bones\":[\"t2\"],\"rotation\":5,\"x\":3,\"y\":-2,\"scaleX\":0.5,\"scaleY\":-0.25,\"shearY\":2,\"rotateMix\":0.5,\"translateMix\":0.5,\"scaleMix\":0.5,\"shearMix\":0.5,\"local\":true,\"relative\":false}";
                var sk = new Skeleton(SkeletonJsonReader.Parse(ConstraintDoc(TfBones, conB), "tf.skel", "Tf"));
                var t2 = sk.FindBone("t2")!;
                bool ok = SameLocal(t2, 10, 5.5f, 27.5f, 1.9f, 1.075f, 8f);
                check(ok, "SKEL21B Transform 四 mix 均 0.5（local+absolute）：以 target setup(20,7,8,1.3,.9,4°) 为基准 → (10,5.5,27.5°,1.9,1.075,8°)（rotation/shear 最短角；scale 加性）",
                    $"t2=(X{t2.X:F3},Y{t2.Y:F3},rot{ToDeg(t2.Rotation):F3}°,sx{t2.ScaleX:F3},sy{t2.ScaleY:F3},shy{ToDeg(t2.ShearY):F3}°)");
            }
            catch (Exception ex) { check(false, "SKEL21B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL21B2 — Spine 4.x 官方六 mix：X/Y 与 scaleX/scaleY 独立混合（不再近似合并）；负 mix 反向混合。
            try
            {
                string conSix = "{\"type\":\"transform\",\"name\":\"tfSix\",\"source\":\"src\",\"bones\":[\"t2\"],\"rotation\":5,\"x\":3,\"y\":-2,\"scaleX\":0.5,\"scaleY\":-0.25,\"shearY\":2,\"mixRotate\":0.5,\"mixX\":0.25,\"mixY\":0.75,\"mixScaleX\":0.5,\"mixScaleY\":0.25,\"mixShearY\":0.5,\"local\":true}";
                var sk6 = new Skeleton(SkeletonJsonReader.Parse(ConstraintDoc(TfBones, conSix), "tf.skel", "Tf"));
                var t6 = sk6.FindBone("t2")!;
                bool sixOk = SameLocal(t6, 8.5f, 4.25f, 27.5f, 1.9f, 0.9875f, 8f);
                check(sixOk, "SKEL21B2 官方六 mix 独立生效：mixX=.25/mixY=.75 → t2=(8.5,4.25)；rotation 27.5° / shear 8° / scaleX 1.9 / scaleY 0.9875（旧 4-mix 仍由 SKEL21B 覆盖）",
                    $"t2=(X{t6.X:F3},Y{t6.Y:F3},rot{ToDeg(t6.Rotation):F3}°,sx{t6.ScaleX:F3},sy{t6.ScaleY:F3},shy{ToDeg(t6.ShearY):F3}°)");
            }
            catch (Exception ex) { check(false, "SKEL21B2 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL21B3 — 负 mix（mixY=-1）反向混合：Y = bY + (desY-bY)*(-1) = 13；其它通道 mix=0 保留 setup。
            try
            {
                string conNeg = "{\"type\":\"transform\",\"name\":\"tfNeg\",\"source\":\"src\",\"bones\":[\"t2\"],\"rotation\":5,\"x\":3,\"y\":-2,\"scaleX\":0.5,\"scaleY\":-0.25,\"shearY\":2,\"mixRotate\":0,\"mixX\":0,\"mixY\":-1,\"mixScaleX\":0,\"mixScaleY\":0,\"mixShearY\":0,\"local\":true}";
                var skN = new Skeleton(SkeletonJsonReader.Parse(ConstraintDoc(TfBones, conNeg), "tf.skel", "Tf"));
                var tN = skN.FindBone("t2")!;
                bool negOk = SameLocal(tN, 7f, 13f, 20f, 1.3f, 0.9f, 4f);
                check(negOk, "SKEL21B3 负 mix 支持：mixY=-1 反向位移 → t2=(7,13)；其余 mix=0 保持 setup (20°,1.3,0.9,4°)（不再截断为 0）",
                    $"t2=(X{tN.X:F3},Y{tN.Y:F3},rot{ToDeg(tN.Rotation):F3}°,sx{tN.ScaleX:F3},sy{tN.ScaleY:F3},shy{ToDeg(tN.ShearY):F3}°)");
            }
            catch (Exception ex) { check(false, "SKEL21B3 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL21C — 4 个 mix 通道隔离（分别 rotateOnly / translateOnly / scaleOnly / shearOnly）；SKEL21D — mix=0 保留当前值
            try
            {
                string isoBones = "{\"name\":\"root\"},{\"name\":\"src\",\"parent\":\"root\",\"x\":10,\"y\":5,\"rotation\":30,\"scaleX\":2,\"scaleY\":1.5,\"shearY\":10},"
                    + "{\"name\":\"tA\",\"parent\":\"root\"},{\"name\":\"tB\",\"parent\":\"root\"},{\"name\":\"tC\",\"parent\":\"root\"},{\"name\":\"tD\",\"parent\":\"root\"},{\"name\":\"tE\",\"parent\":\"root\"}";
                string off = "\"rotation\":5,\"x\":3,\"y\":-2,\"scaleX\":0.5,\"scaleY\":-0.25,\"shearY\":2";
                string cons = "{\"type\":\"transform\",\"name\":\"onlyR\",\"source\":\"src\",\"bones\":[\"tA\"]," + off + ",\"rotateMix\":0.5,\"translateMix\":0,\"scaleMix\":0,\"shearMix\":0,\"local\":true},"
                    + "{\"type\":\"transform\",\"name\":\"onlyT\",\"source\":\"src\",\"bones\":[\"tB\"]," + off + ",\"rotateMix\":0,\"translateMix\":0.5,\"scaleMix\":0,\"shearMix\":0,\"local\":true},"
                    + "{\"type\":\"transform\",\"name\":\"onlyS\",\"source\":\"src\",\"bones\":[\"tC\"]," + off + ",\"rotateMix\":0,\"translateMix\":0,\"scaleMix\":0.5,\"shearMix\":0,\"local\":true},"
                    + "{\"type\":\"transform\",\"name\":\"onlySh\",\"source\":\"src\",\"bones\":[\"tD\"]," + off + ",\"rotateMix\":0,\"translateMix\":0,\"scaleMix\":0,\"shearMix\":0.5,\"local\":true},"
                    + "{\"type\":\"transform\",\"name\":\"zeroAll\",\"source\":\"src\",\"bones\":[\"tE\"]," + off + ",\"rotateMix\":0,\"translateMix\":0,\"scaleMix\":0,\"shearMix\":0,\"local\":true}";
                var sk = new Skeleton(SkeletonJsonReader.Parse(ConstraintDoc(isoBones, cons), "tf.skel", "Tf"));
                var tA = sk.FindBone("tA")!; var tB = sk.FindBone("tB")!; var tC = sk.FindBone("tC")!; var tD = sk.FindBone("tD")!;
                bool isoA = SameLocal(tA, 0, 0, 17.5f, 1, 1, 0);            // 只有 rotation 被写：0+(35-0)*.5
                bool isoB = SameLocal(tB, 6.5f, 1.5f, 0, 1, 1, 0);          // 只有 x/y 被写：0+13*.5 / 0+3*.5
                bool isoC = SameLocal(tC, 0, 0, 0, 1.75f, 1.125f, 0);      // 只有 scale 被写：1+(2.5-1)*.5 / 1+(1.25-1)*.5
                bool isoD = SameLocal(tD, 0, 0, 0, 1, 1, 6f);              // 只有 shearY 被写：0+12*.5
                var tE = sk.FindBone("tE")!;
                tE.Rotation = Deg(20f); tE.X = 4f;
                sk.UpdateWorldTransform();
                // 实际语义（§13/README 修订）：mix==0 的通道跳过写入 → 保留当前/动画值（不是回到 setup）
                bool zeroKeep = NearDeg(tE.Rotation, 20f, 1e-3f) && Near(tE.X, 4f, 1e-4f) && SameLocal(tE, 4, 0, 20, 1, 1, 0);
                check(isoA && isoB && isoC && isoD && zeroKeep,
                    "SKEL21C Transform 四 mix 通道隔离：rotateMix .5→仅 rotation 17.5°；translateMix .5→仅 (6.5,1.5)；scaleMix .5→仅 (1.75,1.125)；shearMix .5→仅 shearY 6°；未选通道保持 setup。SKEL21D mix=0 不写（保留当前/动画值 20°、X=4，不重置 setup）",
                    $"iso={isoA}/{isoB}/{isoC}/{isoD} zeroKeep={zeroKeep}");
            }
            catch (Exception ex) { check(false, "SKEL21C/D 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL21E/F — 世界模式 absolute / relative：source 挂非单位父 anchor（局部≠世界），target 为 root 直接子（identity 父）
            try
            {
                string wBones = "{\"name\":\"root\"},{\"name\":\"anchor\",\"parent\":\"root\",\"x\":100,\"y\":50,\"rotation\":30},"
                    + "{\"name\":\"src\",\"parent\":\"anchor\",\"x\":10,\"y\":5,\"rotation\":30,\"scaleX\":2,\"scaleY\":1.5,\"shearY\":10},"
                    + "{\"name\":\"tW\",\"parent\":\"root\"},{\"name\":\"tWR\",\"parent\":\"root\",\"x\":30,\"y\":40,\"rotation\":20,\"scaleX\":1.3,\"scaleY\":0.9,\"shearY\":4}";
                string off = "\"rotation\":5,\"x\":3,\"y\":-2,\"scaleX\":0.5,\"scaleY\":-0.25,\"shearY\":2";
                string wCons = "{\"type\":\"transform\",\"name\":\"wfAbs\",\"source\":\"src\",\"bones\":[\"tW\"]," + off + ",\"local\":false,\"relative\":false},"
                    + "{\"type\":\"transform\",\"name\":\"wfRel\",\"source\":\"src\",\"bones\":[\"tWR\"]," + off + ",\"local\":false,\"relative\":true}";
                var sk = new Skeleton(SkeletonJsonReader.Parse(ConstraintDoc(wBones, wCons), "tf.skel", "Tf"));
                var src = sk.FindBone("src")!; var tW = sk.FindBone("tW")!; var tWR = sk.FindBone("tWR")!;
                var sw = WorldMetrics(src.World);
                var baseWR = WorldMetrics(tWR.World); // after solve gives constrained; use GetSetupWorld for base
                var baseWRs = WorldMetrics(sk.GetSetupWorld(tWR.Index));
                bool absOk = SameLocal(tW, sw.x + 3f, sw.y - 2f, ToDeg(sw.r) + 5f, sw.sx + 0.5f, sw.sy - 0.25f, ToDeg(sw.shy) + 2f, 0.02f, 0.05f, 0.005f);
                bool absWorldOk = NearMetrics(tW.World, ToDeg(sw.r) + 5f, sw.x + 3f, sw.y - 2f, sw.sx + 0.5f, sw.sy - 0.25f, ToDeg(sw.shy) + 2f, 0.02f, 0.05f, 0.005f);
                bool relOk = SameLocal(tWR, 33f, 38f, 25f, 1.8f, 0.65f, 6f, 0.02f, 0.05f, 0.005f);
                check(absOk && absWorldOk && relOk,
                    "SKEL21E/F Transform world 模式：source(src) 挂 anchor(100,50,30°) → 世界量≠局部。absolute: tW=source世界+offset（旋转/位置/scale/shear）；relative: tWR=targetSetup世界+(source−sourceSetup=0)+offset=(33,38,25°,1.8,.65,6°)",
                    $"abs={absOk}/{absWorldOk} rel={relOk} srcW=(x{sw.x:F3},y{sw.y:F3},r{ToDeg(sw.r):F3}°,sx{sw.sx:F4},sy{sw.sy:F4},shy{ToDeg(sw.shy):F3}°) tW=(x{tW.X:F3},y{tW.Y:F3},r{ToDeg(tW.Rotation):F3}°) tWR=(x{tWR.X:F3},y{tWR.Y:F3},r{ToDeg(tWR.Rotation):F3}°,sx{tWR.ScaleX:F3},sy{tWR.ScaleY:F3},shy{ToDeg(tWR.ShearY):F3}°)");

                // 改 source（旋转 +10°，X+5）后重算：absolute 跟随 source 世界量；relative 用 targetSetup+(source−sourceSetup)
                var sw0 = WorldMetrics(sk.GetSetupWorld(src.Index));
                src.Rotation = Deg(40f); src.X = 15f;
                sk.UpdateWorldTransform();
                var sw2 = WorldMetrics(src.World);
                bool abs2 = NearMetrics(tW.World, ToDeg(sw2.r) + 5f, sw2.x + 3f, sw2.y - 2f, sw2.sx + 0.5f, sw2.sy - 0.25f, ToDeg(sw2.shy) + 2f, 0.02f, 0.05f, 0.005f);
                bool rel2 = SameLocal(tWR, 30f + (sw2.x - sw0.x) + 3f, 40f + (sw2.y - sw0.y) - 2f, 20f + ToDeg(sw2.r - sw0.r) + 5f, 1.3f + (sw2.sx - sw0.sx) + 0.5f, 0.9f + (sw2.sy - sw0.sy) - 0.25f, 4f + ToDeg(sw2.shy - sw0.shy) + 2f, 0.03f, 0.06f, 0.006f);
                check(abs2 && rel2, "SKEL21G Transform world 动态源：src.Rotation 30→40°、X 10→15 后 UpdateWorldTransform → tW 跟随新 source 世界量；tWR=targetSetup+(source−sourceSetup)+offset（旋转/位置按差量；scale/shear 差量 0）",
                    $"abs2={abs2} rel2={rel2} tWR=(x{tWR.X:F3},y{tWR.Y:F3},r{ToDeg(tWR.Rotation):F3}°,sx{tWR.ScaleX:F3},sy{tWR.ScaleY:F3},shy{ToDeg(tWR.ShearY):F3}°)");
            }
            catch (Exception ex) { check(false, "SKEL21E–G 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL21H — source 同时是 target：先用 source 快照，本约束内不迭代（single-pass → a=20°, b=15°）
            try
            {
                string sBones = "{\"name\":\"root\"},{\"name\":\"a\",\"parent\":\"root\",\"rotation\":10},{\"name\":\"b\",\"parent\":\"root\",\"rotation\":5}";
                string sCon = "{\"type\":\"transform\",\"name\":\"self\",\"source\":\"a\",\"bones\":[\"a\",\"b\"],\"rotation\":10,\"rotateMix\":1,\"translateMix\":0,\"scaleMix\":0,\"shearMix\":0,\"local\":true,\"relative\":true}";
                var sk = new Skeleton(SkeletonJsonReader.Parse(ConstraintDoc(sBones, sCon), "tf.skel", "Tf"));
                var a = sk.FindBone("a")!; var b = sk.FindBone("b")!;
                bool ok = NearDeg(a.Rotation, 20f, 2e-3f) && NearDeg(b.Rotation, 15f, 2e-3f);
                check(ok, "SKEL21H source 同时是 target（a）：先取 source 快照(10°)再写全部目标 → a=10+(10−10)+10=20°、b=5+(10−10)+10=15°（若迭代 b 会=25°）",
                    $"a={ToDeg(a.Rotation):F3}° b={ToDeg(b.Rotation):F3}°");
            }
            catch (Exception ex) { check(false, "SKEL21H 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL22 — hero_ik 基准（解析/排序/全约束后数值/世界量/幂等/PoseVersion）与 updateOrder 先后效果。</summary>
        private static void ConstraintOrderChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroIkJsonText(), "hero_ik.skel", "Characters/hero_ik");
            var sk = new Skeleton(data);

            // SKEL22A — 夹具计数/字段/求解序/实例类型
            bool counts = data.Bones.Count == 15 && data.Slots.Count == 2 && data.Skins.Count == 1 && data.Animations.Count == 0 && data.ConstraintCount == 6
                && data.RequiredAtlasRegions.Count == 2 && data.RequiredAtlasRegions.SequenceEqual(new[] { "body", "tip" });
            string[] fileOrder = data.Constraints.Select(c => c.Name).ToArray();
            string[] solveOrder = data.SortedConstraints.Select(c => c.Name).ToArray();
            bool order = fileOrder.SequenceEqual(new[] { "xf_world_abs", "ik_leg", "xf_local_rel", "ik_head", "xf_world_rel", "xf_local_abs" })
                && solveOrder.SequenceEqual(new[] { "ik_head", "ik_leg", "xf_local_rel", "xf_world_rel", "xf_world_abs", "xf_local_abs" })
                && data.SortedConstraints.Select(c => c.DataIndex).SequenceEqual(new[] { 3, 1, 2, 4, 0, 5 });
            bool types = data.SortedConstraints[0] is IkConstraintData && data.SortedConstraints[1] is IkConstraintData
                && data.SortedConstraints[2] is TransformConstraintData && data.SortedConstraints[3] is TransformConstraintData
                && data.SortedConstraints[4] is TransformConstraintData && data.SortedConstraints[5] is TransformConstraintData;
            bool inst = sk.Constraints.Count == 6 && sk.Constraints[0] is IkConstraintInstance ikh && ikh.Bones.Count == 1 && ikh.Target.Data.Name == "head_target" && ikh.Data.Name == "ik_head"
                && sk.Constraints[1] is IkConstraintInstance ikl && ikl.Bones.Count == 2 && ikl.Bones[0].Data.Name == "upper" && ikl.Bones[1].Data.Name == "lower" && ikl.Target.Data.Name == "ik_target"
                && sk.Constraints[4] is TransformConstraintInstance wa && wa.Source.Data.Name == "src" && wa.Bones.Count == 2 && wa.Bones[0].Data.Name == "wf_a" && wa.Bones[1].Data.Name == "wf_b"
                && sk.TryGetConstraint("ik_leg", out ConstraintInstance found) && ReferenceEquals(found, sk.Constraints[1]);
            check(counts && order && types && inst,
                "SKEL22A hero_ik：bones15/slots2/skins1/constraints6(2 IK+4 Transform)/animations0；RequiredAtlasRegions=[body,tip]；文件序≠order → 求解序 [ik_head,ik_leg,xf_local_rel,xf_world_rel,xf_world_abs,xf_local_abs]（DataIndex 3,1,2,4,0,5；order40 tie 文件序）；实例类型/查找正确",
                $"counts={counts} order={order} types={types} inst={inst}");

            // SKEL22B — 全部约束后基准局部值（README 表 ⑥）
            var head = sk.FindBone("head")!; var upper = sk.FindBone("upper")!; var lower = sk.FindBone("lower")!; var end = sk.FindBone("end")!;
            var lf_a = sk.FindBone("lf_a")!; var lf_b = sk.FindBone("lf_b")!; var wr_a = sk.FindBone("wr_a")!;
            var wf_a = sk.FindBone("wf_a")!; var wf_b = sk.FindBone("wf_b")!; var la_a = sk.FindBone("la_a")!;
            bool bHead = NearDeg(head.Rotation, 63.4349f) && SameLocal(head, 140, 40, 63.4349f, 1, 1, 0);
            bool bLeg = SameLocal(upper, 20, 70, 6.6389f, 1, 1, 0) && SameLocal(lower, 40, 0, -105.7139f, 1, 1, 0) && SameLocal(end, 30, 0, 0, 1, 1, 0);
            bool bLf = SameLocal(lf_a, 64, 114, 44.2175f, 1.225f, 0.65f, 10f) && SameLocal(lf_b, 94, 114, 19.2175f, 0.925f, 0.95f, 25f);
            bool bWr = SameLocal(wr_a, 68, 154, 16.6389f, 1.25f, 0.75f, 8f);
            bool bWa = SameLocal(wf_a, 234.1034f, 30.1423f, 31.9830f, 1.465524f, 1.057606f, 43.7383f, 0.01f, 0.02f, 0.003f);
            bool bWb = SameLocal(wf_b, 12.8522f, -21.8838f, 34.6247f, 1.153874f, 1.161945f, 28.4765f, 0.02f, 0.03f, 0.004f);
            bool bLa = SameLocal(la_a, 19, -5, 55f, 1.3f, 1.0f, 22f);
            check(bHead && bLeg && bLf && bWr && bWa && bWb && bLa,
                "SKEL22B hero_ik 全约束后局部：head=63.4349°；upper=6.6389°/lower=−105.7139°/end 局部不变；lf_a=(64,114,44.2175°,1.225,.65,10°)、lf_b=(94,114,19.2175°,.925,.95,25°)；wr_a=(68,154,16.6389°,1.25,.75,8°)；wf_a=(234.1034,30.1423,31.983°,1.465524,1.057606,43.7383°)；wf_b≈(12.8522,−21.8838,34.6247°,1.153874,1.161945,28.4765°)；la_a=(19,−5,55°,1.3,1,22°)",
                $"head={bHead} leg={bLeg} lf={bLf} wr={bWr} wfa={bWa} wfb={bWb} la={bLa}");

            // SKEL22C — 世界量/末端到目标/wf_b 近似
            var endPos = end.WorldPosition; var tgtPos = sk.FindBone("ik_target")!.WorldPosition;
            bool endAtTarget = NearV(endPos, tgtPos, 5e-2f) && NearV(endPos, new Vector2(55f, 45f), 5e-2f);
            bool lowerPos = NearV(lower.WorldPosition, new Vector2(59.7318f, 74.6245f), 5e-2f) && NearDeg(WorldAngle(lower), -99.0749f, 0.01f);
            bool wfaW = NearMetrics(wf_a.World, 31.9830f, 234.1034f, 30.1423f, 1.465524f, 1.057606f, 43.7383f, 0.01f, 0.02f, 0.003f);
            bool wfbW = NearMetrics(wf_b.World, 40.2168f, 234.1034f, 30.1423f, 1.517778f, 1.610232f, 54.6436f, 0.02f, 0.03f, 0.004f);
            check(endAtTarget && lowerPos && wfaW && wfbW,
                "SKEL22C hero_ik 世界/不变量：end 世界=(55,45)=ik_target（末端到目标）；lower 世界原点=(59.7318,74.6245)、rW=−99.0749°；wf_a 世界=want(31.983°,234.1034,30.1423,1.465524,1.057606,43.7383°)；wf_b 世界=实测近似(40.2168°,234.1034,30.1423,1.517778,1.610232,54.6436°)（非共形父，README 已注明）",
                $"end=({endPos.X:F3},{endPos.Y:F3}) tgt=({tgtPos.X:F3},{tgtPos.Y:F3}) lower=({lower.WorldPosition.X:F3},{lower.WorldPosition.Y:F3}) wfa={wfaW} wfb={wfbW}");

            // SKEL22D — 幂等 + PoseVersion 每次 +1
            var before = new List<(float x, float y, float r, float sx, float sy, float shx, float shy)>();
            foreach (var b in sk.Bones) before.Add((b.X, b.Y, b.Rotation, b.ScaleX, b.ScaleY, b.ShearX, b.ShearY));
            int pv0 = sk.PoseVersion;
            sk.UpdateWorldTransform();
            int pv1 = sk.PoseVersion;
            sk.UpdateWorldTransform();
            int pv2 = sk.PoseVersion;
            bool same = true;
            for (int i = 0; i < sk.Bones.Count; i++)
            {
                var b = sk.Bones[i]; var q = before[i];
                same &= MathF.Abs(b.X - q.x) < 1e-5f && MathF.Abs(b.Y - q.y) < 1e-5f && MathF.Abs(b.Rotation - q.r) < 1e-5f
                    && MathF.Abs(b.ScaleX - q.sx) < 1e-5f && MathF.Abs(b.ScaleY - q.sy) < 1e-5f && MathF.Abs(b.ShearX - q.shx) < 1e-5f && MathF.Abs(b.ShearY - q.shy) < 1e-5f;
            }
            check(same && pv0 == 1 && pv1 == 2 && pv2 == 3 && sk.Constraints.Count == 6,
                "SKEL22D hero_ik 幂等 + PoseVersion：构造后=1；连续两次 UpdateWorldTransform → 2、3（每次只 +1，与约束数无关）；全部 15 骨 local 不变（1e-5）；约束数仍 6",
                $"same={same} pv={pv0},{pv1},{pv2}");

            // SKEL22E — 把 ik_head 的 order 改为 25（排到 xf_local_rel 之后）：source 差量=0 → lf_a/lf_b 旋转不同
            try
            {
                string j1 = HeroIkJsonText().Replace("\"name\": \"ik_head\", \"order\": 0", "\"name\": \"ik_head\", \"order\": 25");
                var s1 = new Skeleton(SkeletonJsonReader.Parse(j1, "hero_ik.skel", "Characters/hero_ik"));
                var h1 = s1.FindBone("head")!; var lfa1 = s1.FindBone("lf_a")!; var lfb1 = s1.FindBone("lf_b")!;
                bool ok1 = NearDeg(lfa1.Rotation, 12.5f, 5e-3f) && NearDeg(lfb1.Rotation, -12.5f, 5e-3f) && NearDeg(h1.Rotation, 63.4349f, 5e-3f)
                    && SameLocal(lfa1, 64, 114, 12.5f, 1.225f, 0.65f, 10f) && SameLocal(lfb1, 94, 114, -12.5f, 0.925f, 0.95f, 25f);
                check(ok1, "SKEL22E updateOrder 先后效果①：ik_head order 0→25（排在 xf_local_rel 之后）→ xf_local_rel 的 source 差量=0 → lf_a.Rotation=5+(15×.5)=12.5°、lf_b=−20+15×.5=−12.5°（base 为 44.2175/−19.2175）；x/y/sx/sy/shy 不变；ik_head 最终仍 63.4349°",
                    $"lf_a={ToDeg(lfa1.Rotation):F4}° lf_b={ToDeg(lfb1.Rotation):F4}° head={ToDeg(h1.Rotation):F4}°");
            }
            catch (Exception ex) { check(false, "SKEL22E 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL22F — 把 ik_leg 的 order 改为 35（排到 xf_world_rel 之后）：wr_a 旋转=10°（source upper 差量=0）
            try
            {
                string j2 = HeroIkJsonText().Replace("\"name\": \"ik_leg\", \"order\": 10", "\"name\": \"ik_leg\", \"order\": 35");
                var s2 = new Skeleton(SkeletonJsonReader.Parse(j2, "hero_ik.skel", "Characters/hero_ik"));
                var wr2 = s2.FindBone("wr_a")!; var up2 = s2.FindBone("upper")!;
                bool ok2 = SameLocal(wr2, 68, 154, 10f, 1.25f, 0.75f, 8f)
                    && SameLocal(up2, 20, 70, 6.6389f, 1, 1, 0)
                    && NearDeg(wr2.Rotation, 10f, 2e-3f) && NearV(s2.FindBone("end")!.WorldPosition, new Vector2(55f, 45f), 5e-2f);
                check(ok2, "SKEL22F updateOrder 先后效果②：ik_leg order 10→35（排在 xf_world_rel 之后）→ xf_world_rel 读 source upper 差量=0 → wr_a=(68,154,10°,1.25,.75,8°)（base 旋转 16.6389°）；ik_leg 最终仍应用（upper 6.6389°、end=(55,45)）",
                    $"wr_a rot={ToDeg(wr2.Rotation):F4}° x={wr2.X:F2} y={wr2.Y:F2} upper={ToDeg(up2.Rotation):F4}° end=({s2.FindBone("end")!.WorldPosition.X:F2},{s2.FindBone("end")!.WorldPosition.Y:F2})");
            }
            catch (Exception ex) { check(false, "SKEL22F 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL22G — 同 order 两个 Transform 写同一骨：后者覆盖 → 文件序决定；两文件互换 → 结果互换
            try
            {
                string gBones = "{\"name\":\"root\"},{\"name\":\"srcA\",\"parent\":\"root\",\"rotation\":10},{\"name\":\"srcB\",\"parent\":\"root\",\"rotation\":20},{\"name\":\"t\",\"parent\":\"root\"}";
                string cA = "{\"type\":\"transform\",\"name\":\"cA\",\"order\":5,\"source\":\"srcA\",\"bones\":[\"t\"],\"rotateMix\":1,\"translateMix\":0,\"scaleMix\":0,\"shearMix\":0,\"local\":true,\"relative\":false}";
                string cB = "{\"type\":\"transform\",\"name\":\"cB\",\"order\":5,\"source\":\"srcB\",\"bones\":[\"t\"],\"rotateMix\":1,\"translateMix\":0,\"scaleMix\":0,\"shearMix\":0,\"local\":true,\"relative\":false}";
                var sAB = new Skeleton(SkeletonJsonReader.Parse(ConstraintDoc(gBones, cA + "," + cB), "tf.skel", "Tf"));
                var sBA = new Skeleton(SkeletonJsonReader.Parse(ConstraintDoc(gBones, cB + "," + cA), "tf.skel", "Tf"));
                float ab = sAB.FindBone("t")!.Rotation, ba = sBA.FindBone("t")!.Rotation;
                bool ok = NearDeg(ab, 20f, 2e-3f) && NearDeg(ba, 10f, 2e-3f)
                    && sAB.Constraints[0].Name == "cA" && sAB.Constraints[1].Name == "cB"
                    && sBA.Constraints[0].Name == "cB" && sBA.Constraints[1].Name == "cA";
                check(ok, "SKEL22G 同 order 稳定排序生效：cA(srcA=10°)→cB(srcB=20°) 同 order=5 写 t → 后者覆盖 t=20°；文件序互换 cB→cA → t=10°（同 order 保文件序，不按类型/名字）",
                    $"file(A,B) → t={ToDeg(ab):F3}°（应20°）；file(B,A) → t={ToDeg(ba):F3}°（应10°）");
            }
            catch (Exception ex) { check(false, "SKEL22G 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL22H — IK 与 Transform 的先后：Transform 把 IK target 移到 (60,0)
            try
            {
                string hBones = "{\"name\":\"root\"},{\"name\":\"arm\",\"parent\":\"root\",\"length\":40},{\"name\":\"hand\",\"parent\":\"arm\",\"x\":40,\"length\":30},{\"name\":\"target\",\"parent\":\"root\",\"x\":50},{\"name\":\"src\",\"parent\":\"root\",\"x\":60}";
                string tf = "{\"type\":\"transform\",\"name\":\"moveTarget\",\"order\":0,\"source\":\"src\",\"bones\":[\"target\"],\"translateMix\":1,\"rotateMix\":0,\"scaleMix\":0,\"shearMix\":0,\"local\":false,\"relative\":false}";
                string ik = "{\"type\":\"ik\",\"name\":\"ik\",\"order\":10,\"bones\":[\"arm\",\"hand\"],\"target\":\"target\"}";
                var sTfFirst = new Skeleton(SkeletonJsonReader.Parse(ConstraintDoc(hBones, tf + "," + ik), "tf.skel", "Tf"));
                // 反转先后必须交换 order 值（排序按 order 升序，不是文件序）：tf order 0→10、ik order 10→0
                string tfLate = tf.Replace("\"order\":0", "\"order\":10");
                string ikEarly = ik.Replace("\"order\":10", "\"order\":0");
                var sIkFirst = new Skeleton(SkeletonJsonReader.Parse(ConstraintDoc(hBones, ikEarly + "," + tfLate), "tf.skel", "Tf"));
                // tf first: target → src world (60,0)；IK 看到 (60,0) → tip=(60,0)
                bool tfFirst = NearV(sTfFirst.FindBone("target")!.WorldPosition, new Vector2(60f, 0f), 1e-3f)
                    && NearV(TipOf(sTfFirst.FindBone("hand")!), new Vector2(60f, 0f), 5e-2f);
                // ik first: 看到 target(50,0) → tip=(50,0)；随后 target 移到 60，IK 不重跑
                bool ikFirst = NearV(sIkFirst.FindBone("target")!.WorldPosition, new Vector2(60f, 0f), 1e-3f)
                    && NearV(TipOf(sIkFirst.FindBone("hand")!), new Vector2(50f, 0f), 5e-2f)
                    && NearDeg(sIkFirst.FindBone("arm")!.Rotation, 36.8699f, 5e-3f);
                check(tfFirst && ikFirst,
                    "SKEL22H IK×Transform 先后：Transform 把 target 从 (50,0) 移到 (60,0)。tf(order0)→ik(order10)：IK 用新 target → tip=(60,0)；ik(order0)→tf(order10)：IK 用旧 target → tip=(50,0)（arm 36.8699°），target 之后才移到 60",
                    $"tfFirst={tfFirst} ikFirst={ikFirst} tipTF=({TipOf(sTfFirst.FindBone("hand")!).X:F2},{TipOf(sTfFirst.FindBone("hand")!).Y:F2}) tipIK=({TipOf(sIkFirst.FindBone("hand")!).X:F2},{TipOf(sIkFirst.FindBone("hand")!).Y:F2})");
            }
            catch (Exception ex) { check(false, "SKEL22H 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        private static string ChainDoc()
            => "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\",\"x\":100,\"y\":200},"
             + "\"bones\":[{\"name\":\"root\"},{\"name\":\"b1\",\"parent\":\"root\",\"x\":10,\"length\":20},{\"name\":\"b2\",\"parent\":\"b1\",\"x\":20,\"length\":20},{\"name\":\"b3\",\"parent\":\"b2\",\"x\":20,\"length\":20}],"
             + "\"slots\":[{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}],"
             + "\"skins\":[{\"name\":\"default\",\"attachments\":{\"s\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}}}]}";

        /// <summary>SKEL23 — 约束与 SetToSetupPose/SetSkin/SetAttachment/动画时间轴共存；约束后渲染读取一致性。</summary>
        private static void ConstraintCoexistChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroIkJsonText(), "hero_ik.skel", "Characters/hero_ik");
            var atlas = SkeletonAtlasParser.Parse(HeroAtlasText(), "hero.atlas.skatlas");
            var sk = new Skeleton(data, atlas);
            var head = sk.FindBone("head")!; var upper = sk.FindBone("upper")!; var lower = sk.FindBone("lower")!;
            var lf_a = sk.FindBone("lf_a")!; var lf_b = sk.FindBone("lf_b")!; var la_a = sk.FindBone("la_a")!;
            var wf_a = sk.FindBone("wf_a")!; var marker = sk.FindSlot("marker")!;

            // SKEL23A — SetToSetupPose：只回 setup（Update 前），不改变 ActiveSkin；Update 后重得基准约束态
            try
            {
                marker.SetAttachment(null);
                head.Rotation = Deg(5f); upper.Rotation = Deg(7f);
                sk.SetSkin("default");
                sk.SetToSetupPose();
                bool raw = NearDeg(head.Rotation, 0f, 1e-3f) && NearDeg(upper.Rotation, 0f, 1e-3f) && NearDeg(lower.Rotation, 0f, 1e-3f)
                    && NearDeg(lf_a.Rotation, 5f, 1e-3f) && NearDeg(lf_b.Rotation, -20f, 1e-3f) && NearDeg(la_a.Rotation, -10f, 1e-3f)
                    && Near(wf_a.Rotation, Deg(10f), 1e-4f) && marker.AttachmentName == "marker" && marker.CurrentAttachment is RegionAttachment
                    && sk.ActiveSkinName == "default" && sk.Constraints.Count == 6;
                sk.UpdateWorldTransform();
                bool baseAgain = NearDeg(head.Rotation, 63.4349f) && NearDeg(upper.Rotation, 6.6389f) && NearDeg(lower.Rotation, -105.7139f)
                    && NearDeg(lf_a.Rotation, 44.2175f) && NearDeg(lf_b.Rotation, 19.2175f) && NearDeg(la_a.Rotation, 55f)
                    && SameLocal(wf_a, 234.1034f, 30.1423f, 31.9830f, 1.465524f, 1.057606f, 43.7383f, 0.02f, 0.03f, 0.004f)
                    && NearV(sk.FindBone("end")!.WorldPosition, new Vector2(55f, 45f), 5e-2f);
                check(raw && baseAgain, "SKEL23A SetToSetupPose 与约束共存：SetToSetupPose 后（Update 前）骨回 setup 局部（head=0、upper=0、lower=0、lf_a=5°、lf_b=−20°、la_a=−10°、wf_a=10°）且槽回 setup 附件；UpdateWorldTransform 后重新得到基准约束态（head 63.4349°、lf_a 44.2175°、la_a 55°、wf_a 世界目标、end=(55,45)）",
                    $"raw={raw} base={baseAgain}");
            }
            catch (Exception ex) { check(false, "SKEL23A 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL23B — 内联：动画时间轴先写姿态 → 约束覆盖；SetSkin(alt)/SetAttachment(null)/SetToSetupPose 共存
            try
            {
                const string coex = "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},"
                    + "\"bones\":[{\"name\":\"root\"},{\"name\":\"head\",\"parent\":\"root\",\"x\":10,\"y\":20,\"rotation\":10,\"length\":20},{\"name\":\"target\",\"parent\":\"root\",\"x\":40,\"y\":20}],"
                    + "\"slots\":[{\"name\":\"m\",\"bone\":\"head\",\"attachment\":\"body\"}],"
                    + "\"skins\":[{\"name\":\"alt\",\"attachments\":{\"m\":{\"body\":{\"type\":\"region\",\"path\":\"tip\",\"width\":16,\"height\":16}}}},"
                    + "{\"name\":\"default\",\"attachments\":{\"m\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":32,\"height\":16}}}}],"
                    + "\"constraints\":[{\"type\":\"ik\",\"name\":\"ik\",\"bones\":[\"head\"],\"target\":\"target\"}],"
                    + "\"animations\":{\"wave\":{\"bones\":{\"head\":{\"rotate\":[{\"time\":0,\"value\":0},{\"time\":0.5,\"value\":20}]}}}}}";
                var dc = SkeletonJsonReader.Parse(coex, "coex.skel", "Coex");
                var sc = new Skeleton(dc, atlas);
                var hd = sc.FindBone("head")!; var sl = sc.FindSlot("m")!;
                bool init = NearDeg(hd.Rotation, 0f, 2e-3f) && sl.AttachmentName == "body" && sl.CurrentAttachment is RegionAttachment rr && rr.Path == "body";
                var ast = new SkeletalAnimationState(dc);
                ast.SetAnimation("wave", true); ast.Update(0.25); ast.Apply(sc);
                bool animBefore = NearDeg(hd.Rotation, 20f, 5e-2f); // setup 10° + raw 10°
                sc.UpdateWorldTransform();
                bool animConstrained = NearDeg(hd.Rotation, 0f, 2e-3f) && NearDeg(WorldAngle(hd), 0f, 2e-3f); // θ=atan2(20,30)=0°? T−A=(30,0) → 0°
                ast.Seek(0.0); ast.Apply(sc); sc.UpdateWorldTransform();
                bool at0 = NearDeg(hd.Rotation, 0f, 2e-3f);
                bool skinAlt = sc.SetSkin("alt") && sc.ActiveSkinName == "alt" && sl.CurrentAttachment is RegionAttachment ra && ra.Path == "tip";
                sc.UpdateWorldTransform();
                bool constraintStill = NearDeg(hd.Rotation, 0f, 2e-3f) && NearDeg(WorldAngle(hd), 0f, 2e-3f);
                sl.SetAttachment(null);
                bool cleared = sl.CurrentAttachment == null && sl.AttachmentName == null;
                sc.UpdateWorldTransform();
                bool constraintNoAtt = NearDeg(hd.Rotation, 0f, 2e-3f);
                sl.SetAttachment("body");
                bool restored = sl.CurrentAttachment is RegionAttachment rb && rb.Path == "tip" && sl.AttachmentName == "body"; // alt active → tip
                hd.Rotation = Deg(7f);
                sc.SetToSetupPose();
                bool keepSkin = sc.ActiveSkinName == "alt" && NearDeg(hd.Rotation, 10f, 1e-3f) && sl.CurrentAttachment is RegionAttachment rc && rc.Path == "tip";
                sc.UpdateWorldTransform();
                bool afterSetup = NearDeg(hd.Rotation, 0f, 2e-3f) && NearDeg(WorldAngle(hd), 0f, 2e-3f);
                var beforeSkin = sc.ActiveSkinName;
                bool badSkin = !sc.SetSkin("ghost") && sc.ActiveSkinName == beforeSkin;
                bool backDef = sc.SetSkin("default") && sc.ActiveSkinName == "default" && sl.CurrentAttachment is RegionAttachment rd && rd.Path == "body";
                check(init && animBefore && animConstrained && at0 && skinAlt && constraintStill && cleared && constraintNoAtt && restored && keepSkin && afterSetup && badSkin && backDef,
                    "SKEL23B 动画+多皮肤+附件与约束共存（内联）：动画 wave Apply 后 head.Rotation=20°（setup 10+raw10）→ UpdateWorldTransform 被 1 骨 IK 覆盖为 0°（指向 target）；SetSkin(alt) 使 m 附件 path tip 而 IK 不变；SetAttachment(null) 后约束仍生效；SetToSetupPose 保持 ActiveSkin=alt、head 回 setup 10°、setup 附件按 alt 解析为 tip；Update 后约束 0°；未知皮肤不变；SetSkin(default) → path body",
                    $"init={init} anim={animBefore}/{animConstrained} at0={at0} skin={skinAlt}/{constraintStill} cleared={cleared}/{constraintNoAtt} restored={restored} keep={keepSkin}/{afterSetup} bad={badSkin} back={backDef}");
            }
            catch (Exception ex) { check(false, "SKEL23B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL23C — 约束后渲染读取一致（hero_ik：2 region；marker 随 head 旋转 63.4349°；PoseVersion）
            try
            {
                var skR = new Skeleton(data, atlas);
                int pv0 = skR.PoseVersion;
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(skR, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                bool counts = input.DrawItemCount == 2 && input.MeshItemCount == 0 && input.DrawItems[0].RegionName == "body" && input.DrawItems[1].RegionName == "tip"
                    && input.DrawItems[0].PageIndex == 0 && input.DrawItems[1].PageIndex == 0 && input.DrawItems[0].Sampler == SkeletalSamplerMode.LinearClamp
                    && fb.VertexCount == 8 && fb.IndexCount == 12 && fb.TriangleCount == 4 && fb.SegmentCount == 1 && fb.SkippedItems == 0;
                var hdR = skR.FindBone("head")!;
                var markerAtt = (RegionAttachment)skR.FindSlot("marker")!.CurrentAttachment!;
                var lv = markerAtt.LocalVertices;
                var conTL = hdR.World.TransformPoint(lv[0].X, lv[0].Y);
                var rawTL = skR.GetSetupWorld(hdR.Index).TransformPoint(lv[0].X, lv[0].Y);
                bool follows = NearV(new Vector2(fb.VertexArray[4].Position.X, fb.VertexArray[4].Position.Y), conTL, 2e-3f);
                bool notRaw = !NearV(conTL, rawTL, 0.1f);
                var buf4 = new Vector2[4];
                bool cwv = skR.ComputeWorldVertices(1, buf4);
                bool cwvSame = cwv;
                for (int i = 0; i < 4; i++) cwvSame &= NearV(buf4[i], new Vector2(fb.VertexArray[4 + i].Position.X, fb.VertexArray[4 + i].Position.Y), 2e-3f);
                bool bodySame = NearV(new Vector2(fb.VertexArray[0].Position.X, fb.VertexArray[0].Position.Y), new Vector2(0f, 0f), 2e-3f)
                    && NearV(new Vector2(fb.VertexArray[2].Position.X, fb.VertexArray[2].Position.Y), new Vector2(32f, 16f), 2e-3f);
                skR.UpdateWorldTransform();
                bool pvOk = pv0 == 1 && skR.PoseVersion == 2 && NearDeg(skR.FindBone("head")!.Rotation, 63.4349f, 5e-3f);
                check(counts && follows && notRaw && cwvSame && bodySame && pvOk,
                    "SKEL23C 约束后渲染读取：hero_ik 2 draw items（body root + marker head）→ 8v/12i/4tri/1 段(page0 LinearClamp)；marker 4 顶点 == RegionAttachment.LocalVertices 经约束后 head.World（63.4349°）变换 == Skeleton.ComputeWorldVertices(1)；≠ 无约束 setup 位置；body 仍 [0,32]×[0,16]；UpdateWorldTransform 后 PoseVersion 1→2",
                    $"counts={counts} follows={follows} notRaw={notRaw} cwv={cwvSame} body={bodySame} pv={pv0}->{skR.PoseVersion}");
            }
            catch (Exception ex) { check(false, "SKEL23C 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL24 — IkChainSolver（FABRIK/CCD；不进入 updateOrder 约束链；独立参考数值）。</summary>
        private static void IkChainSolverChecks(Action<bool, string, string> check)
        {
            // 3 节等长 20 的链 b1→b2→b3（根关节 (110,200)，tip 初始 (170,200)，总长 60）
            try
            {
                var sk = new Skeleton(SkeletonJsonReader.Parse(ChainDoc(), "chain.skel", "Chain"));
                var chain = new[] { sk.FindBone("b1")!, sk.FindBone("b2")!, sk.FindBone("b3")! };
                var before = chain.Select(b => (b.X, b.Y, b.ScaleX, b.ScaleY, b.ShearX, b.ShearY)).ToArray();
                var rootPos = chain[0].WorldPosition;
                int pv0 = sk.PoseVersion;
                var res = IkChainSolver.SolveFabrik(sk, chain, new Vector2(140f, 230f));
                bool onlyRot = true;
                for (int i = 0; i < chain.Length; i++)
                {
                    var b = chain[i]; var q = before[i];
                    onlyRot &= b.X == q.X && b.Y == q.Y && b.ScaleX == q.ScaleX && b.ScaleY == q.ScaleY && b.ShearX == q.ShearX && b.ShearY == q.ShearY;
                }
                float s1 = Vector2.Distance(chain[0].WorldPosition, chain[1].WorldPosition);
                float s2 = Vector2.Distance(chain[1].WorldPosition, chain[2].WorldPosition);
                float s3 = Vector2.Distance(chain[2].WorldPosition, TipOf(chain[2]));
                bool ok = res.Success && res.Error <= 1e-3f && res.BoneCount == 3 && res.TargetReachable
                    && res.Iterations >= 1 && res.Iterations <= 8
                    && NearV(res.TipPosition, new Vector2(140f, 230f), 2e-2f) && NearV(TipOf(chain[2]), new Vector2(140f, 230f), 2e-2f)
                    && NearV(chain[0].WorldPosition, rootPos, 1e-5f) && NearV(rootPos, new Vector2(110f, 200f), 1e-3f)
                    && Near(s1, 20f, 0.05f) && Near(s2, 20f, 0.05f) && Near(s3, 20f, 0.05f)
                    && onlyRot && sk.PoseVersion == pv0 + 2 && sk.Constraints.Count == 0;
                check(ok, "SKEL24A IkChainSolver.SolveFabrik 3 骨链（skeleton.x=100,y=200；根关节(110,200)，总长60）→ target=(140,230)：Success、Error≤1e-3、Iterations∈[1,8]、Tip=(140,230)；根不动、3 段长仍=20、只改 Rotation（X/Y/scale/shear 不变）；PoseVersion +2；Constraints 仍 0（不入 updateOrder）",
                    $"Success={res.Success} it={res.Iterations} err={res.Error:F5} tip=({res.TipPosition.X:F2},{res.TipPosition.Y:F2}) bones={res.BoneCount} reach={res.TargetReachable} seg=({s1:F2},{s2:F2},{s3:F2}) pv={pv0}->{sk.PoseVersion} onlyRot={onlyRot}");
            }
            catch (Exception ex) { check(false, "SKEL24A 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL24B — 初始已命中 → Iterations=0，旋转不变
            try
            {
                var sk = new Skeleton(SkeletonJsonReader.Parse(ChainDoc(), "chain.skel", "Chain"));
                var chain = new[] { sk.FindBone("b1")!, sk.FindBone("b2")!, sk.FindBone("b3")! };
                var rot0 = chain.Select(b => b.Rotation).ToArray();
                var res = IkChainSolver.SolveFabrik(sk, chain, new Vector2(170f, 200f));
                bool same = true; for (int i = 0; i < 3; i++) same &= MathF.Abs(chain[i].Rotation - rot0[i]) < 1e-5f;
                check(res.Success && res.Iterations == 0 && res.Error <= 1e-3f && same,
                    "SKEL24B IkChainSolver 初始已命中（target=(170,200)=初始 tip）→ Success、Iterations=0、Error≈0、三骨 Rotation 不变", $"it={res.Iterations} err={res.Error:E2} same={same}");
            }
            catch (Exception ex) { check(false, "SKEL24B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL24C — 恰好可达边界（110,260，d=60=总长）→ 直伸直解 Success、Error≈0
            try
            {
                var sk = new Skeleton(SkeletonJsonReader.Parse(ChainDoc(), "chain.skel", "Chain"));
                var chain = new[] { sk.FindBone("b1")!, sk.FindBone("b2")!, sk.FindBone("b3")! };
                var res = IkChainSolver.SolveFabrik(sk, chain, new Vector2(110f, 260f));
                check(res.Success && res.Error <= 1e-3f && res.TargetReachable && res.Iterations == 0 && NearV(res.TipPosition, new Vector2(110f, 260f), 2e-2f),
                    "SKEL24C IkChainSolver 可达边界（target=(110,260)，d=60=总长）→ 直伸直解：Success、Error≈0、TargetReachable=true、Iterations=0、Tip=(110,260)",
                    $"Success={res.Success} it={res.Iterations} err={res.Error:F5} tip=({res.TipPosition.X:F2},{res.TipPosition.Y:F2}) reach={res.TargetReachable}");
            }
            catch (Exception ex) { check(false, "SKEL24C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL24D — 过远不可达（140,260，d=67.082>60）→ Success=false、TargetReachable=false、Error=7.08202、tip 在可达圆上
            try
            {
                var sk = new Skeleton(SkeletonJsonReader.Parse(ChainDoc(), "chain.skel", "Chain"));
                var chain = new[] { sk.FindBone("b1")!, sk.FindBone("b2")!, sk.FindBone("b3")! };
                var target = new Vector2(140f, 260f);
                var res = IkChainSolver.SolveFabrik(sk, chain, target);
                float tipDist = Vector2.Distance(res.TipPosition, target);
                float rootDist = Vector2.Distance(res.TipPosition, new Vector2(110f, 200f));
                check(!res.Success && !res.TargetReachable && res.Error > 7.0f && res.Error < 7.2f && Near(tipDist, res.Error, 1e-2f) && Near(rootDist, 60f, 0.05f),
                    "SKEL24D IkChainSolver 过远（target=(140,260)，d=67.082>60）：Success=false、TargetReachable=false、Error≈7.08202（到原始目标，非钳制后）；tip 在可达圆上（距根≈60）；Error==|tip−target|",
                    $"Success={res.Success} reach={res.TargetReachable} err={res.Error:F5} tipDist={tipDist:F5} rootDist={rootDist:F4}");
            }
            catch (Exception ex) { check(false, "SKEL24D 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL24E — 180° 反向：FABRIK 默认 8 轮不保证收敛（Success=false）；maxIterations=64 → Success
            try
            {
                var sk = new Skeleton(SkeletonJsonReader.Parse(ChainDoc(), "chain.skel", "Chain"));
                var chain = new[] { sk.FindBone("b1")!, sk.FindBone("b2")!, sk.FindBone("b3")! };
                var res8 = IkChainSolver.SolveFabrik(sk, chain, new Vector2(80f, 200f));
                var sk2 = new Skeleton(SkeletonJsonReader.Parse(ChainDoc(), "chain.skel", "Chain"));
                var chain2 = new[] { sk2.FindBone("b1")!, sk2.FindBone("b2")!, sk2.FindBone("b3")! };
                var res64 = IkChainSolver.SolveFabrik(sk2, chain2, new Vector2(80f, 200f), 64);
                check(!res8.Success && res8.Error > 1e-3f && res8.Iterations <= 8 && res64.Success && res64.Error <= 1e-3f && res64.Iterations <= 64,
                    "SKEL24E IkChainSolver 180° 反向（target=(80,200)）：默认 8 轮 Success=false、Error>1e-3（诚实不虚报）；maxIterations=64 → Success、Error≤1e-3",
                    $"8轮: Success={res8.Success} it={res8.Iterations} err={res8.Error:F5} | 64轮: Success={res64.Success} it={res64.Iterations} err={res64.Error:F5}");
            }
            catch (Exception ex) { check(false, "SKEL24E 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL24F — CCD：可达 target → Success；180° 反向默认可成功
            try
            {
                var sk = new Skeleton(SkeletonJsonReader.Parse(ChainDoc(), "chain.skel", "Chain"));
                var chain = new[] { sk.FindBone("b1")!, sk.FindBone("b2")!, sk.FindBone("b3")! };
                var r1 = IkChainSolver.SolveCcd(sk, chain, new Vector2(140f, 230f));
                var sk2 = new Skeleton(SkeletonJsonReader.Parse(ChainDoc(), "chain.skel", "Chain"));
                var chain2 = new[] { sk2.FindBone("b1")!, sk2.FindBone("b2")!, sk2.FindBone("b3")! };
                var r2 = IkChainSolver.SolveCcd(sk2, chain2, new Vector2(80f, 200f));
                check(r1.Success && r1.Error <= 1e-3f && r1.Iterations >= 1 && r1.Iterations <= 64 && NearV(r1.TipPosition, new Vector2(140f, 230f), 2e-2f)
                    && r2.Success && r2.Error <= 1e-3f && r2.Iterations <= 64 && NearV(r2.TipPosition, new Vector2(80f, 200f), 2e-2f),
                    "SKEL24F IkChainSolver.SolveCcd：可达 target=(140,230) → Success、Error≤1e-3；180° 反向 (80,200) 默认 maxIterations=64/maxStep=0.35 可成功",
                    $"reach: Success={r1.Success} it={r1.Iterations} err={r1.Error:F5} | reverse: Success={r2.Success} it={r2.Iterations} err={r2.Error:F5}");
            }
            catch (Exception ex) { check(false, "SKEL24F 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL24G — 非法输入：空链/非连续链/NaN target → ArgumentException；tolerance<=0 / maxIterations=0 → ArgumentOutOfRangeException
            try
            {
                var sk = new Skeleton(SkeletonJsonReader.Parse(ChainDoc(), "chain.skel", "Chain"));
                var chain = new[] { sk.FindBone("b1")!, sk.FindBone("b2")!, sk.FindBone("b3")! };
                bool e1 = false, e2 = false, e3 = false, e4 = false, e5 = false;
                try { IkChainSolver.SolveFabrik(sk, Array.Empty<Bone>(), new Vector2(0, 0)); } catch (ArgumentException) { e1 = true; }
                try { IkChainSolver.SolveFabrik(sk, new[] { chain[0], chain[2] }, new Vector2(0, 0)); } catch (ArgumentException) { e2 = true; }
                try { IkChainSolver.SolveFabrik(sk, chain, new Vector2(float.NaN, 0f)); } catch (ArgumentException) { e3 = true; }
                try { IkChainSolver.SolveFabrik(sk, chain, new Vector2(140, 230), 8, 0f); } catch (ArgumentOutOfRangeException) { e4 = true; }
                try { IkChainSolver.SolveFabrik(sk, chain, new Vector2(140, 230), 0); } catch (ArgumentOutOfRangeException) { e5 = true; }
                check(e1 && e2 && e3 && e4 && e5, "SKEL24G IkChainSolver 非法输入：空链→ArgumentException；非父子连续链(b1,b3)→ArgumentException；NaN target→ArgumentException；tolerance=0→ArgumentOutOfRangeException；maxIterations=0→ArgumentOutOfRangeException",
                    $"empty={e1} noncontig={e2} nan={e3} tol={e4} maxIt={e5}");
            }
            catch (Exception ex) { check(false, "SKEL24G 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL24H — 常量/通用入口/与 updateOrder 隔离
            try
            {
                bool consts = IkChainSolver.DefaultFabrikMaxIterations == 8 && IkChainSolver.DefaultCcdMaxIterations == 64
                    && Near(IkChainSolver.DefaultTolerance, 1e-3f) && Near(IkChainSolver.DefaultCcdMaxStepRadians, 0.35f)
                    && (int)IkChainSolveMethod.Fabrik == 0 && (int)IkChainSolveMethod.Ccd == 1;
                var sk = new Skeleton(SkeletonJsonReader.Parse(ChainDoc(), "chain.skel", "Chain"));
                var chain = new[] { sk.FindBone("b1")!, sk.FindBone("b2")!, sk.FindBone("b3")! };
                var rg = IkChainSolver.Solve(sk, chain, new Vector2(140f, 230f));
                bool ok = consts && rg.Success && rg.Error <= 1e-3f && sk.Constraints.Count == 0 && sk.Constraints.Count == 0;
                check(ok, "SKEL24H IkChainSolver 常量/通用入口：DefaultFabrikMaxIterations=8、DefaultCcdMaxIterations=64、DefaultTolerance=1e-3、DefaultCcdMaxStepRadians=0.35、枚举 Fabrik=0/Ccd=1；Solve(...) 默认 FABRIK 成功；不加入 Skeleton.Constraints（仍 0 条）",
                    $"consts={consts} solve={rg.Success} constraints={sk.Constraints.Count}");
            }
            catch (Exception ex) { check(false, "SKEL24H 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        // ===== P2-C1：槽颜色 / inherit / deform / drawOrder / Point / BBox（SKEL25+） =====

        private static string HeroFxJsonText() => File.ReadAllText(FixturePath("hero_fx.skel"));
        private static string HeroFxAtlasText() => HeroMeshAtlasText();

        private static string FxDoc(string bonesJson, string slotsJson, string skinAttachmentsJson, string animationsJson = "")
            => "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},"
             + "\"bones\":[" + bonesJson + "],\"slots\":[" + slotsJson + "],"
             + "\"skins\":[{\"name\":\"default\",\"attachments\":{" + skinAttachmentsJson + "}}]"
             + (animationsJson.Length > 0 ? ",\"animations\":" + animationsJson : "") + "}";

        private const string FxBones0 = "{\"name\":\"root\"}";
        private const string FxSlots2 = "{\"name\":\"a\",\"bone\":\"root\",\"attachment\":\"body\",\"color\":\"ff8000ff\"},{\"name\":\"b\",\"bone\":\"root\",\"attachment\":\"body\"}";
        private const string FxSkin2 = "\"a\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}},\"b\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}";
        private static string ColorDoc(string slotsMapJson) => FxDoc(FxBones0, FxSlots2, FxSkin2, "{\"c\":{\"slots\":" + slotsMapJson + "}}");

        private static void ApplyAnimAt(Skeleton sk, SkeletonData data, string anim, double t)
        {
            var st = new SkeletalAnimationState(data);
            st.SetAnimation(anim, false);
            st.Seek(t);
            st.Apply(sk);
            sk.UpdateWorldTransform();
        }

        private static byte CByte(float v) => (byte)MathF.Floor(Math.Clamp(v, 0f, 1f) * 255f + 0.5f);

        /// <summary>SKEL25 — 槽颜色时间轴 rgba/rgb/alpha：解析/曲线/字节/时长/错误码/setup 恢复。</summary>
        private static void SlotColorChecks(Action<bool, string, string> check)
        {
            const string colAnim = "{\"c\":{\"slots\":{\"a\":{\"rgba\":[{\"time\":0,\"value\":[1,0,0,1]},{\"time\":0.5,\"value\":[0,1,0,1]},{\"time\":1,\"value\":[0,0,1,1]}]},\"b\":{\"rgb\":[{\"time\":0,\"value\":[1,0,0]},{\"time\":0.5,\"value\":[0,1,0]},{\"time\":1,\"value\":[0,0,1]}],\"alpha\":[{\"time\":0,\"value\":1},{\"time\":0.5,\"value\":0.5},{\"time\":1,\"value\":1}]}}}}";
            var data = SkeletonJsonReader.Parse(ColorDoc("{\"a\":{\"rgba\":[{\"time\":0,\"value\":[1,0,0,1]},{\"time\":0.5,\"value\":[0,1,0,1]},{\"time\":1,\"value\":[0,0,1,1]}]},\"b\":{\"rgb\":[{\"time\":0,\"value\":[1,0,0]},{\"time\":0.5,\"value\":[0,1,0]},{\"time\":1,\"value\":[0,0,1]}],\"alpha\":[{\"time\":0,\"value\":1},{\"time\":0.5,\"value\":0.5},{\"time\":1,\"value\":1}]}}"), "fx.skel", "Fx");
            var anim = data.Animations["c"];
            var cts = anim.Timelines.OfType<SlotColorTimeline>().ToList();
            bool parse = anim.Duration == 1.0 && anim.SlotColorTimelineCount == 3 && anim.KeyframeCount == 9 && anim.Timelines.Count == 3 && cts.Count == 3
                && cts[0].SlotIndex == 0 && cts[0].Kind == SlotColorKind.Rgba && cts[0].ComponentCount == 4 && cts[0].KeyframeCount == 3 && cts[0].Times.SequenceEqual(new[] { 0d, 0.5, 1d })
                && cts[1].SlotIndex == 1 && cts[1].Kind == SlotColorKind.Rgb && cts[1].ComponentCount == 3 && cts[1].KeyframeCount == 3
                && cts[2].SlotIndex == 1 && cts[2].Kind == SlotColorKind.Alpha && cts[2].ComponentCount == 1 && cts[2].KeyframeCount == 3;
            bool eval = Near(cts[0].Evaluate(0.25)[0], 0.5f) && Near(cts[0].Evaluate(0.25)[1], 0.5f) && Near(cts[0].Evaluate(0.25)[2], 0f) && Near(cts[0].Evaluate(0.25)[3], 1f)
                && Near(cts[1].Evaluate(0.25)[0], 0.5f) && Near(cts[1].Evaluate(0.25)[1], 0.5f) && Near(cts[1].Evaluate(0.25)[2], 0f)
                && Near(cts[2].Evaluate(0.25)[0], 0.75f) && Near(cts[0].Evaluate(-1)[0], 1f) && Near(cts[0].Evaluate(9)[2], 1f);
            check(parse && eval, "SKEL25A 槽颜色时间轴解析：Duration=1.0、SlotColorTimelineCount=3、KeyframeCount=9、Timelines=3；rgba(slot a,4 分量)/rgb(slot b,3)/alpha(slot b,1)；Evaluate(.25)= [.5,.5,0,1]/[.5,.5,0]/[.75]；t<首帧取首值、t≥末帧取末值",
                $"parse={parse} eval={eval} counts={anim.SlotColorTimelineCount}/{anim.KeyframeCount}/{anim.Timelines.Count}");

            bool applied = true; string applyDetail = "";
            var exp = new (Color a, Color b)[]
            {
                (new Color(255, 0, 0, 255), new Color(255, 0, 0, 255)),
                (new Color(128, 128, 0, 255), new Color(128, 128, 0, 191)),
                (new Color(0, 255, 0, 255), new Color(0, 255, 0, 128)),
                (new Color(0, 128, 128, 255), new Color(0, 128, 128, 191)),
                (new Color(0, 0, 255, 255), new Color(0, 0, 255, 255)),
            };
            double[] ts = { 0, 0.25, 0.5, 0.75, 1.0 };
            for (int i = 0; i < ts.Length; i++)
            {
                var sk = new Skeleton(data);
                ApplyAnimAt(sk, data, "c", ts[i]);
                bool ok = sk.Slots[0].Color == exp[i].a && sk.Slots[1].Color == exp[i].b;
                applied &= ok;
                applyDetail += $"t{ts[i]}: {sk.Slots[0].Color}/{sk.Slots[1].Color} ";
            }
            check(applied, "SKEL25B 槽颜色应用/字节：t0 badge=rgb(255,0,0,255)；t.25 (128,128,0,255)/(128,128,0,191)；t.5 (0,255,0,255)/(0,255,0,128)；t.75 (0,128,128,255)/(0,128,128,191)；t1 (0,0,255,255)；rgb 只改 RGB 保留 A、alpha 只改 A 保留 RGB；字节=floor(v*255+0.5)",
                applyDetail);
            try
            {
                var sk = new Skeleton(data);
                ApplyAnimAt(sk, data, "c", 0.5);
                bool before = sk.Slots[0].Color == new Color(0, 255, 0, 255) && sk.Slots[1].Color == new Color(0, 255, 0, 128);
                sk.SetToSetupPose();
                bool reset = sk.Slots[0].Color == new Color(255, 128, 0, 255) && sk.Slots[1].Color == Color.White;
                check(before && reset, "SKEL25C 槽颜色 setup 恢复：t.5 应用后 SetToSetupPose → slot a 回 setup color ff8000ff=(255,128,0,255)、slot b 回白 (255,255,255,255)", $"before={before} reset={reset}");
            }
            catch (Exception ex) { check(false, "SKEL25C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL25D — stepped / Bezier 曲线 + 末端
            try
            {
                const string cbAnim = "{\"cb\":{\"slots\":{\"a\":{\"rgba\":[{\"time\":0,\"value\":[0,0,0,1],\"curve\":\"stepped\"},{\"time\":0.5,\"value\":[1,0,0,1],\"curve\":[0.25,0.1,0.25,1]},{\"time\":1,\"value\":[0,1,0,1]}]}}}}";
                var d2 = SkeletonJsonReader.Parse(FxDoc(FxBones0, FxSlots2, FxSkin2, cbAnim), "fx.skel", "Fx");
                var t2 = d2.Animations["cb"].Timelines.OfType<SlotColorTimeline>().Single();
                float prog = CurveEvaluator.BezierProgress(0.5f, 0.25f, 0.1f, 0.25f, 1f);
                byte rb = CByte(1f - prog), gb = CByte(prog);
                var sk25 = new Skeleton(d2); ApplyAnimAt(sk25, d2, "cb", 0.25);
                bool stepped = sk25.Slots[0].Color == new Color(0, 0, 0, 255);
                var sk75 = new Skeleton(d2); ApplyAnimAt(sk75, d2, "cb", 0.75);
                bool bezier = sk75.Slots[0].Color == new Color((int)rb, (int)gb, 0, 255);
                var ev = t2.Evaluate(0.25);
                bool evOk = ev[0] == 0f && ev[1] == 0f && ev[2] == 0f;
                check(stepped && bezier && evOk, "SKEL25D 槽颜色曲线：stepped 段内取左值（t.25→(0,0,0,255)）；Bezier [0.25,0.1,0.25,1] 在 u=.5 → progress=0.802403 → t.75 色=(rb,gb,0,255)（由独立曲线公式计算）；Evaluate 同步",
                    $"stepped={stepped} bezier={bezier} expect=({rb},{gb},0,255) at={sk75.Slots[0].Color} prog={prog:F6}");
            }
            catch (Exception ex) { check(false, "SKEL25D 异常", ex.GetType().Name + ": " + ex.Message); }

            // 错误码
            ExpectSkelError(check, "SKEL25E rgba 与 alpha 混用 → DUPLICATE_CHANNEL@slots.a", ColorDoc("{\"a\":{\"rgba\":[{\"time\":0,\"value\":[1,1,1,1]}],\"alpha\":[{\"time\":0,\"value\":1}]}}"), "DUPLICATE_CHANNEL", "slots.a");
            ExpectSkelError(check, "SKEL25F rgb2 的 value 长度 4（应 3）→ TYPE_MISMATCH@...value", ColorDoc("{\"a\":{\"rgb2\":[{\"time\":0,\"value\":[1,1,1,1]}]}}"), "TYPE_MISMATCH", "rgb2[0].value");
            ExpectSkelError(check, "SKEL25G rgba value 长度 3 → TYPE_MISMATCH@...value", ColorDoc("{\"a\":{\"rgba\":[{\"time\":0,\"value\":[1,0,0]}]}}"), "TYPE_MISMATCH", "rgba[0].value");
            ExpectSkelError(check, "SKEL25H rgba 分量 1.2 → VALUE_OUT_OF_RANGE@...value[0]", ColorDoc("{\"a\":{\"rgba\":[{\"time\":0,\"value\":[1.2,0,0,1]}]}}"), "VALUE_OUT_OF_RANGE", "rgba[0].value[0]");
            ExpectSkelError(check, "SKEL25I alpha=2 → VALUE_OUT_OF_RANGE@...alpha[0].value", ColorDoc("{\"a\":{\"alpha\":[{\"time\":0,\"value\":2}]}}"), "VALUE_OUT_OF_RANGE", "alpha[0].value");
            ExpectSkelError(check, "SKEL25J 颜色 key time 递减 → TIME_NOT_INCREASING", ColorDoc("{\"a\":{\"alpha\":[{\"time\":0.5,\"value\":1},{\"time\":0.2,\"value\":0.5}]}}"), "TIME_NOT_INCREASING", "alpha[1].time");
            ExpectSkelError(check, "SKEL25K 末帧带 curve → CURVE_ON_LAST_KEY", ColorDoc("{\"a\":{\"alpha\":[{\"time\":0,\"value\":1,\"curve\":\"stepped\"}]}}"), "CURVE_ON_LAST_KEY", "alpha[0]");
            ExpectSkelError(check, "SKEL25L 非法 curve → CURVE_INVALID", ColorDoc("{\"a\":{\"alpha\":[{\"time\":0,\"value\":1,\"curve\":\"bogus\"},{\"time\":1,\"value\":0}]}}"), "CURVE_INVALID", "alpha[0]");
            ExpectSkelError(check, "SKEL25M 未知 slot 通道 → UNKNOWN_FIELD", ColorDoc("{\"a\":{\"foo\":[{\"time\":0,\"value\":1}]}}"), "UNKNOWN_FIELD", "foo");
            ExpectSkelError(check, "SKEL25N 颜色时间轴引用不存在 slot → REF_NOT_FOUND", ColorDoc("{\"ghost\":{\"alpha\":[{\"time\":0,\"value\":1}]}}"), "REF_NOT_FOUND", "ghost");
        }

        /// <summary>SKEL26 — inherit 时间轴：离散取值、Bone.Inherit、子骨世界（normal/4 变体）、与约束共存、setup 复位、错误码。</summary>
        private static void InheritTimelineChecks(Action<bool, string, string> check)
        {
            const string inhBones = "{\"name\":\"root\"},{\"name\":\"anchor\",\"parent\":\"root\",\"x\":40,\"y\":30,\"rotation\":30,\"scaleX\":1.5,\"scaleY\":0.8},{\"name\":\"pivot\",\"parent\":\"anchor\",\"x\":20,\"y\":0,\"rotation\":10}";
            const string inhSlot = "{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}";
            const string inhSkin = "\"s\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}";
            const string inhAnim = "{\"inh\":{\"bones\":{\"pivot\":{\"inherit\":[{\"time\":0,\"value\":\"normal\"},{\"time\":0.2,\"value\":\"onlyTranslation\"},{\"time\":0.4,\"value\":\"noRotationOrReflection\"},{\"time\":0.6,\"value\":\"noScale\"},{\"time\":0.8,\"value\":\"noScaleOrReflection\"},{\"time\":1,\"value\":\"normal\"}]}}}}";
            var data = SkeletonJsonReader.Parse(FxDoc(inhBones, inhSlot, inhSkin, inhAnim), "fx.skel", "Fx");
            var anim = data.Animations["inh"];
            var it = anim.Timelines.OfType<InheritTimeline>().Single();
            bool parse = anim.Duration == 1.0 && anim.InheritTimelineCount == 1 && anim.KeyframeCount == 6 && anim.Timelines.Count == 1
                && it.BoneIndex == 2 && it.KeyframeCount == 6 && it.Times.SequenceEqual(new[] { 0d, 0.2, 0.4, 0.6, 0.8, 1d })
                && it.Values.SequenceEqual(new[] { InheritMode.Normal, InheritMode.OnlyTranslation, InheritMode.NoRotationOrReflection, InheritMode.NoScale, InheritMode.NoScaleOrReflection, InheritMode.Normal })
                && it.Evaluate(-1, InheritMode.NoScale) == InheritMode.NoScale && it.Evaluate(0.1, InheritMode.NoScale) == InheritMode.Normal;
            check(parse, "SKEL26A inherit 时间轴解析：动画 inh Duration=1.0、InheritTimelineCount=1、KeyframeCount=6；BoneIndex=2(pivot)、Times 0/.2/.4/.6/.8/1、Values 5 种模式；t<首帧取 setup、离散取最新 time≤t",
                $"parse={parse} bone={it.BoneIndex} values={string.Join(",", it.Values)}");

            // SKEL26B — 5 种模式：动画后 pivot.World == 同参数静态 inherit Oracle 的世界；golden normal/noScale/onlyTranslation；Inherit 属性
            bool allOk = true; string detail = "";
            var cases = new (double t, string mode, InheritMode enumV)[]
            {
                (0.1, "normal", InheritMode.Normal), (0.3, "onlyTranslation", InheritMode.OnlyTranslation), (0.5, "noRotationOrReflection", InheritMode.NoRotationOrReflection),
                (0.7, "noScale", InheritMode.NoScale), (0.9, "noScaleOrReflection", InheritMode.NoScaleOrReflection), (1.0, "normal", InheritMode.Normal),
            };
            try
            {
                foreach (var c in cases)
                {
                    var sk = new Skeleton(data);
                    ApplyAnimAt(sk, data, "inh", c.t);
                    var pv = sk.FindBone("pivot")!;
                    string oracleBones = inhBones.Replace("\"name\":\"pivot\",\"parent\":\"anchor\",\"x\":20,\"y\":0,\"rotation\":10}", "\"name\":\"pivot\",\"parent\":\"anchor\",\"x\":20,\"y\":0,\"rotation\":10,\"inherit\":\"" + c.mode + "\"}");
                    var osk = new Skeleton(SkeletonJsonReader.Parse(FxDoc(oracleBones, inhSlot, inhSkin), "oracle.skel", "O"));
                    var pw = pv.World; var ow = osk.FindBone("pivot")!.World;
                    bool same = Near(pw.M11, ow.M11, 1e-4f) && Near(pw.M12, ow.M12, 1e-4f) && Near(pw.M21, ow.M21, 1e-4f) && Near(pw.M22, ow.M22, 1e-4f)
                        && Near(pw.M31, ow.M31, 1e-3f) && Near(pw.M32, ow.M32, 1e-3f);
                    bool prop = pv.Inherit == c.enumV;
                    allOk &= same && prop;
                    detail += $"t{c.t}:{c.mode} same={same} prop={prop} ";
                }
                var skN = new Skeleton(data); ApplyAnimAt(skN, data, "inh", 0.1);
                var skS = new Skeleton(data); ApplyAnimAt(skS, data, "inh", 0.7);
                var pN = skN.FindBone("pivot")!; var pS = skS.FindBone("pivot")!;
                var mN = WorldMetrics(pN.World);
                bool goldN = NearDeg(mN.r, 35.3724f) && Near(mN.x, 65.9808f, 5e-3f) && Near(mN.y, 45f, 5e-3f) && Near(mN.sx, 1.483729f, 2e-3f) && Near(mN.sy, 0.829788f, 2e-3f);
                // noScale: 位置不变；世界 X 轴 = 局部旋转投影到父（无缩放）→ 45.3724°、sx=sy=1
                var mS = WorldMetrics(pS.World);
                bool goldS = NearDeg(mS.r, 35.3724f, 1e-2f) && Near(mS.x, 65.9808f, 5e-3f) && Near(mS.y, 45f, 5e-3f) && Near(mS.sx, 1f, 2e-3f) && Near(mS.sy, 1f, 2e-3f);
                var skO = new Skeleton(data); ApplyAnimAt(skO, data, "inh", 0.3);
                var mO = WorldMetrics(skO.FindBone("pivot")!.World);
                bool goldO = NearDeg(mO.r, 10f, 1e-2f) && Near(mO.x, 65.9808f, 5e-3f) && Near(mO.y, 45f, 5e-3f) && Near(mO.sx, 1f, 2e-3f) && Near(mO.sy, 1f, 2e-3f);
                check(allOk && goldN && goldS && goldO,
                    "SKEL26B inherit 生效：t.1 normal / t.3 onlyTranslation / t.5 noRotationOrReflection / t.7 noScale / t.9 noScaleOrReflection / t1 normal，pivot.World == 静态 inherit Oracle；Bone.Inherit 属性同步。黄金：normal pos(65.9808,45) rW35.3724 sx1.483729 sy.829788；noScale rW35.3724 sx=sy=1（2026-12-21 NoScale 去重复旋转后）；onlyTranslation rW10 sx=sy=1",
                    detail + $"goldN={goldN} goldS={goldS} goldO={goldO} mS=({mS.x:F4},{mS.y:F4},r{mS.r:F4},sx{mS.sx:F4},sy{mS.sy:F4})");
            }
            catch (Exception ex) { check(false, "SKEL26B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL26C — 与 1 骨 IK 约束共存：inherit 改变父世界 → IK 的 R-local 解不同；与静态 Oracle 一致；SetToSetupPose 复位 Inherit
            try
            {
                const string ikCon = "{\"type\":\"ik\",\"name\":\"ik\",\"bones\":[\"pivot\"],\"target\":\"target\"}";
                string bonesT = inhBones + ",{\"name\":\"target\",\"parent\":\"root\",\"x\":110,\"y\":60}";
                string animT = "{\"inh\":{\"bones\":{\"pivot\":{\"inherit\":[{\"time\":0,\"value\":\"normal\"},{\"time\":0.5,\"value\":\"noScale\"},{\"time\":1,\"value\":\"normal\"}]}}}}";
                string docT = FxDoc(bonesT, inhSlot, inhSkin, animT).Replace("\"skins\":", "\"constraints\":[" + ikCon + "],\"skins\":");
                var dT = SkeletonJsonReader.Parse(docT, "fx.skel", "Fx");
                var skN = new Skeleton(dT); ApplyAnimAt(skN, dT, "inh", 0.1);
                var skS = new Skeleton(dT); ApplyAnimAt(skS, dT, "inh", 0.7);
                string oracleN = bonesT.Replace("\"name\":\"pivot\",\"parent\":\"anchor\",\"x\":20,\"y\":0,\"rotation\":10}", "\"name\":\"pivot\",\"parent\":\"anchor\",\"x\":20,\"y\":0,\"rotation\":10,\"inherit\":\"normal\"}");
                string oracleS = bonesT.Replace("\"name\":\"pivot\",\"parent\":\"anchor\",\"x\":20,\"y\":0,\"rotation\":10}", "\"name\":\"pivot\",\"parent\":\"anchor\",\"x\":20,\"y\":0,\"rotation\":10,\"inherit\":\"noScale\"}");
                string mk(string b) => docT.Replace(bonesT, b);
                var oN = new Skeleton(SkeletonJsonReader.Parse(mk(oracleN), "o.skel", "O"));
                var oS = new Skeleton(SkeletonJsonReader.Parse(mk(oracleS), "o.skel", "O"));
                bool sameN = Near(skN.FindBone("pivot")!.World.M11, oN.FindBone("pivot")!.World.M11, 1e-4f) && Near(skN.FindBone("pivot")!.World.M12, oN.FindBone("pivot")!.World.M12, 1e-4f)
                    && Near(skN.FindBone("pivot")!.World.M21, oN.FindBone("pivot")!.World.M21, 1e-4f) && Near(skN.FindBone("pivot")!.World.M22, oN.FindBone("pivot")!.World.M22, 1e-4f);
                bool sameS = Near(skS.FindBone("pivot")!.World.M11, oS.FindBone("pivot")!.World.M11, 1e-4f) && Near(skS.FindBone("pivot")!.World.M12, oS.FindBone("pivot")!.World.M12, 1e-4f)
                    && Near(skS.FindBone("pivot")!.World.M21, oS.FindBone("pivot")!.World.M21, 1e-4f) && Near(skS.FindBone("pivot")!.World.M22, oS.FindBone("pivot")!.World.M22, 1e-4f);
                bool diff = MathF.Abs(skN.FindBone("pivot")!.World.M11 - skS.FindBone("pivot")!.World.M11) > 0.05f;
                var skR = new Skeleton(dT); ApplyAnimAt(skR, dT, "inh", 0.7);
                bool beforeReset = skR.FindBone("pivot")!.Inherit == InheritMode.NoScale;
                skR.SetToSetupPose();
                bool reset = skR.FindBone("pivot")!.Inherit == InheritMode.Normal;
                check(sameN && sameS && diff && beforeReset && reset,
                    "SKEL26C inherit×约束共存：1 骨 IK 目标 target(110,60)；normal(t.1) 与 noScale(t.7) 的 pivot.World 各与静态 inherit Oracle 一致且两者不同；SetToSetupPose 将 Inherit 复位 Normal",
                    $"sameN={sameN} sameS={sameS} diff={diff} before={beforeReset} reset={reset}");
            }
            catch (Exception ex) { check(false, "SKEL26C 异常", ex.GetType().Name + ": " + ex.Message); }

            // 错误码
            ExpectSkelError(check, "SKEL26D inherit 非法值 → VALUE_OUT_OF_RANGE@...inherit[0].value",
                FxDoc(inhBones, inhSlot, inhSkin, "{\"inh\":{\"bones\":{\"pivot\":{\"inherit\":[{\"time\":0,\"value\":\"bogus\"}]}}}}"), "VALUE_OUT_OF_RANGE", "inherit[0].value");
            ExpectSkelError(check, "SKEL26E inherit 值非字符串 → TYPE_MISMATCH@...inherit[0].value",
                FxDoc(inhBones, inhSlot, inhSkin, "{\"inh\":{\"bones\":{\"pivot\":{\"inherit\":[{\"time\":0,\"value\":5}]}}}}"), "TYPE_MISMATCH", "inherit[0].value");
            ExpectSkelError(check, "SKEL26F inherit 关键帧带 curve → UNKNOWN_FIELD@...inherit[0].curve",
                FxDoc(inhBones, inhSlot, inhSkin, "{\"inh\":{\"bones\":{\"pivot\":{\"inherit\":[{\"time\":0,\"value\":\"normal\",\"curve\":\"stepped\"}]}}}}"), "UNKNOWN_FIELD", "inherit[0].curve");
            ExpectSkelError(check, "SKEL26G inherit time 非递增 → TIME_NOT_INCREASING",
                FxDoc(inhBones, inhSlot, inhSkin, "{\"inh\":{\"bones\":{\"pivot\":{\"inherit\":[{\"time\":0.5,\"value\":\"normal\"},{\"time\":0.2,\"value\":\"noScale\"}]}}}}"), "TIME_NOT_INCREASING", "inherit[1].time");
            ExpectSkelError(check, "SKEL26H inherit 引用不存在骨 → REF_NOT_FOUND",
                FxDoc(inhBones, inhSlot, inhSkin, "{\"inh\":{\"bones\":{\"ghost\":{\"inherit\":[{\"time\":0,\"value\":\"normal\"}]}}}}"), "REF_NOT_FOUND", "ghost");
            ExpectSkelError(check, "SKEL26I inherit 非数组 → TYPE_MISMATCH",
                FxDoc(inhBones, inhSlot, inhSkin, "{\"inh\":{\"bones\":{\"pivot\":{\"inherit\":{}}}}}"), "TYPE_MISMATCH", "inherit");
        }

        private static string DeformDoc(string deformEntriesJson)
            => "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},"
             + "\"bones\":[{\"name\":\"root\"}],\"slots\":[{\"name\":\"m\",\"bone\":\"root\",\"attachment\":\"mesh\"}],"
             + "\"skins\":[{\"name\":\"default\",\"attachments\":{\"m\":{\"mesh\":{\"type\":\"mesh\",\"path\":\"body\",\"vertices\":[{\"x\":0,\"y\":0},{\"x\":10,\"y\":0},{\"x\":10,\"y\":10},{\"x\":0,\"y\":10}],\"uvs\":[0,0,1,0,1,1,0,1],\"triangles\":[0,1,2,0,2,3]}}}}],"
             + "\"animations\":{\"d\":{\"deform\":" + deformEntriesJson + "}}}";

        /// <summary>SKEL27 — deform 时间轴：解析/曲线/偏移、unweighted 世界顶点、weighted 绑定空间偏移、换附件、setup 清空、错误码、hero_fx 黄金值。</summary>
        private static void DeformTimelineChecks(Action<bool, string, string> check)
        {
            // SKEL27A/B — 内联 unweighted 4v mesh：解析、EvaluateOffsets、世界顶点、t<首帧/全0→无 deform
            try
            {
                string dv = "[{\"slot\":\"m\",\"attachment\":\"mesh\",\"keys\":[{\"time\":0,\"value\":[0,0,0,0,0,0,0,0]},{\"time\":0.5,\"value\":[1,2,3,4,5,6,7,8]},{\"time\":1,\"value\":[0,0,0,0,0,0,0,0]}]}]";
                var d = SkeletonJsonReader.Parse(DeformDoc(dv), "deform.skel", "D");
                var an = d.Animations["d"];
                var dt = an.Timelines.OfType<DeformTimeline>().Single();
                bool parse = an.DeformTimelineCount == 1 && an.KeyframeCount == 3 && an.Duration == 1.0 && an.Timelines.Count == 1
                    && dt.SlotIndex == 0 && dt.SlotName == "m" && dt.AttachmentKey == "mesh" && dt.VertexCount == 4 && dt.KeyframeCount == 3
                    && dt.Times.SequenceEqual(new[] { 0d, 0.5, 1d }) && dt.Values.Count == 3 && dt.Values[1].SequenceEqual(new[] { 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f });
                var e25 = dt.EvaluateOffsets(0.25);
                var e50 = dt.EvaluateOffsets(0.5);
                var eNeg = dt.EvaluateOffsets(-1.0);
                var e90 = dt.EvaluateOffsets(9.0);
                bool eval = e25.SequenceEqual(new[] { 0.5f, 1f, 1.5f, 2f, 2.5f, 3f, 3.5f, 4f }) && e50.SequenceEqual(new[] { 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f })
                    && eNeg.All(v => v == 0f) && e90.All(v => v == 0f);
                var sk = new Skeleton(d);
                ApplyAnimAt(sk, d, "d", 0.5);
                var slot = sk.FindSlot("m")!; var mesh = (MeshAttachment)slot.CurrentAttachment!;
                var w = mesh.WorldVertices(slot);
                bool world = NearV(w[0], new Vector2(1f, 2f), 1e-4f) && NearV(w[1], new Vector2(13f, 4f), 1e-4f)
                    && NearV(w[2], new Vector2(15f, 16f), 1e-4f) && NearV(w[3], new Vector2(7f, 18f), 1e-4f);
                var buf = new Vector2[4]; bool cwv = sk.ComputeWorldVertices(0, buf);
                bool cwvSame = cwv && NearV(buf[0], w[0], 1e-4f) && NearV(buf[3], w[3], 1e-4f);
                var off = sk.GetDeformOffsets(0, "mesh");
                bool offOk = off != null && off.SequenceEqual(new[] { 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f }) && sk.ActiveDeformCount == 1;
                var sk0 = new Skeleton(d); ApplyAnimAt(sk0, d, "d", 0.0);
                bool zeroNoDeform = sk0.GetDeformOffsets(0, "mesh") == null && sk0.ActiveDeformCount == 0
                    && NearV(((MeshAttachment)sk0.FindSlot("m")!.CurrentAttachment!).WorldVertices(sk0.FindSlot("m")!)[2], new Vector2(10f, 10f), 1e-4f);
                var sk25 = new Skeleton(d); ApplyAnimAt(sk25, d, "d", 0.25);
                var w25 = ((MeshAttachment)sk25.FindSlot("m")!.CurrentAttachment!).WorldVertices(sk25.FindSlot("m")!);
                bool half = NearV(w25[0], new Vector2(0.5f, 1f), 1e-4f) && NearV(w25[2], new Vector2(12.5f, 13f), 1e-4f);
                check(parse && eval && world && cwvSame && offOk && zeroNoDeform && half,
                    "SKEL27A/B deform 解析与 unweighted 世界顶点（内联 4v mesh，root identity）：DeformTimelineCount=1/Duration=1/3 key；EvaluateOffsets(.25)=[.5,1,1.5,2,2.5,3,3.5,4]；t<首帧/≥末帧=0；t.5 世界=(1,2),(13,4),(15,16),(7,18)；GetDeformOffsets/ActiveDeformCount 正确；全 0 → 无 deform(null/0)；t.25 半偏移",
                    $"parse={parse} eval={eval} world={world} cwv={cwvSame} off={offOk} zero={zeroNoDeform} half={half}");
            }
            catch (Exception ex) { check(false, "SKEL27A/B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL27C/D/E — weighted deform（hero_mesh cloak：arm+hand，2 骨；线性绑定空间：每影响加 (dx,dy) 后再加权）；换附件不受影响；SetToSetupPose 清空
            try
            {
                string hm = HeroMeshJsonText().Replace("\"animations\": {", "\"animations\": { \"dfm\": { \"deform\": [ { \"slot\": \"cloak\", \"attachment\": \"cloak\", \"keys\": [ { \"time\": 0, \"value\": [0,0,0,0,0,0,0,0] }, { \"time\": 0.5, \"value\": [2,0,0,4,-2,0,0,-4] }, { \"time\": 1, \"value\": [0,0,0,0,0,0,0,0] } ] } ] },");
                var d = SkeletonJsonReader.Parse(hm, "hero_mesh.skel", "Characters/hero_mesh");
                var atlas = SkeletonAtlasParser.Parse(HeroMeshAtlasText(), "hero_mesh.atlas.skatlas");
                var sk = new Skeleton(d, atlas);
                d.DefaultSkin!.TryGetAttachmentData("cloak", "cloak", out var cdAny);
                var cd = (MeshAttachmentData)cdAny;
                ApplyAnimAt(sk, d, "dfm", 0.5);
                var cloak = sk.FindSlot("cloak")!; var mesh = (MeshAttachment)cloak.CurrentAttachment!;
                var offs = new[] { 2f, 0f, 0f, 4f, -2f, 0f, 0f, -4f };
                var exp = new Vector2[4];
                for (int i = 0; i < 4; i++)
                {
                    float x = 0f, y = 0f;
                    for (int k = 0; k < cd.Influences[i].Length; k++)
                    {
                        MeshInfluenceData inf = cd.Influences[i][k];
                        Vector2 p = sk.Bones[inf.BoneIndex].World.TransformPoint(inf.X + offs[i * 2], inf.Y + offs[i * 2 + 1]);
                        x += p.X * inf.Weight; y += p.Y * inf.Weight;
                    }
                    exp[i] = new Vector2(x, y);
                }
                var got = mesh.WorldVertices(cloak);
                bool wOk = true; for (int i = 0; i < 4; i++) wOk &= NearV(got[i], exp[i], 1e-3f);
                // 无 deform 参考：权重局部不加偏移
                var expNo = new Vector2[4];
                for (int i = 0; i < 4; i++)
                {
                    float x = 0f, y = 0f;
                    for (int k = 0; k < cd.Influences[i].Length; k++)
                    {
                        MeshInfluenceData inf = cd.Influences[i][k];
                        Vector2 p = sk.Bones[inf.BoneIndex].World.TransformPoint(inf.X, inf.Y);
                        x += p.X * inf.Weight; y += p.Y * inf.Weight;
                    }
                    expNo[i] = new Vector2(x, y);
                }
                bool changed = !NearV(got[0], expNo[0], 1e-2f) || !NearV(got[2], expNo[2], 1e-2f);
                // 未受 deform 的 badge（unweighted mesh）世界不变
                var badge = sk.FindSlot("badge")!; var bmesh = (MeshAttachment)badge.CurrentAttachment!;
                var bworld = bmesh.WorldVertices(badge);
                bool badgeNo = true; for (int i = 0; i < 4; i++) badgeNo &= NearV(bworld[i], sk.FindBone("arm")!.World.TransformPoint(new[] { -8f, 8f, 8f, -8f }[i], new[] { -8f, -8f, 8f, 8f }[i]), 1e-3f);
                // 换附件：cloak→cloak_alt(3v) 不含 deform（key 不同）；切回 cloak → deform 仍在
                cloak.SetAttachment("cloak_alt");
                var altMesh = (MeshAttachment)cloak.CurrentAttachment!;
                d.DefaultSkin.TryGetAttachmentData("cloak", "cloak_alt", out var cdaAny);
                var cda = (MeshAttachmentData)cdaAny;
                var altW = altMesh.WorldVertices(cloak);
                bool altPlain = true; for (int i = 0; i < 3; i++) altPlain &= NearV(altW[i], sk.Bones[2].World.TransformPoint(cda.Influences[i][0].X, cda.Influences[i][0].Y), 1e-3f);
                cloak.SetAttachment("cloak");
                var backW = ((MeshAttachment)cloak.CurrentAttachment!).WorldVertices(cloak);
                bool back = true; for (int i = 0; i < 4; i++) back &= NearV(backW[i], exp[i], 1e-3f);
                // SetToSetupPose 清空 deform
                sk.SetToSetupPose();
                bool cleared = sk.GetDeformOffsets(0, "cloak") == null && sk.ActiveDeformCount == 0;
                sk.UpdateWorldTransform();
                bool restoreWorld = NearV(((MeshAttachment)cloak.CurrentAttachment!).WorldVertices(cloak)[0], expNo[0], 1e-3f);
                check(wOk && changed && badgeNo && altPlain && back && cleared && restoreWorld,
                    "SKEL27C/D/E weighted deform（hero_mesh cloak，arm+hand）：每影响局部坐标 + (dx_i,dy_i) 后加权 == 世界顶点（与参考一致且与无 deform 不同）；badge 不受影响；SetAttachment(cloak_alt 3v) 无 deform；切回 cloak deform 仍在；SetToSetupPose 后 GetDeformOffsets=null/ActiveDeformCount=0 且世界回无变形",
                    $"wOk={wOk} changed={changed} badge={badgeNo} altPlain={altPlain} back={back} cleared={cleared} restore={restoreWorld}");
            }
            catch (Exception ex) { check(false, "SKEL27C/D/E 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL27F — hero_fx deform 黄金（t=.25/.5/.75 半/全/半 + noScale 耦合；t0/t1 无 deform）
            try
            {
                var d = SkeletonJsonReader.Parse(HeroFxJsonText(), "hero_fx.skel", "Characters/hero_fx");
                var atlas = SkeletonAtlasParser.Parse(HeroFxAtlasText(), "hero_mesh.atlas.skatlas");
                var g = new[] {
                    new[] { new Vector2(87.8746f, 52.6083f), new Vector2(107.2321f, 66.3509f), new Vector2(93.0419f, 75.1222f), new Vector2(73.6844f, 61.3796f) },
                    new[] { new Vector2(83.6584f, 47.7390f), new Vector2(96.7049f, 57.0012f), new Vector2(80.7077f, 72.6246f), new Vector2(67.6612f, 63.3624f) },
                    new[] { new Vector2(82.0276f, 46.5812f), new Vector2(95.0741f, 55.8434f), new Vector2(82.4444f, 70.1783f), new Vector2(69.3979f, 60.9161f) },
                };
                double[] ts = { 0.25, 0.5, 0.75 };
                bool ok = true; string det = "";
                for (int t = 0; t < ts.Length; t++)
                {
                    var sk = new Skeleton(d, atlas);
                    ApplyAnimAt(sk, d, "fx", ts[t]);
                    var slot = sk.FindSlot("body")!; var mesh = (MeshAttachment)slot.CurrentAttachment!;
                    var w = mesh.WorldVertices(slot);
                    bool m = true; for (int i = 0; i < 4; i++) m &= NearV(w[i], g[t][i], 2e-3f);
                    var off = sk.GetDeformOffsets(0, "body");
                    bool o = off != null && sk.ActiveDeformCount == 1 && Near(off[0], t == 1 ? 4f : 2f, 1e-4f) && Near(off[5], t == 1 ? 6f : 3f, 1e-4f);
                    ok &= m && o; det += $"t{ts[t]} m={m} o={o} " + string.Join(" ", w.Select(v => $"({v.X:F4},{v.Y:F4})")) + " | ";
                }
                var sk0 = new Skeleton(d, atlas); ApplyAnimAt(sk0, d, "fx", 0.0);
                var sk1 = new Skeleton(d, atlas); ApplyAnimAt(sk1, d, "fx", 1.0);
                bool t0 = sk0.GetDeformOffsets(0, "body") == null && sk0.ActiveDeformCount == 0
                    && NearV(((MeshAttachment)sk0.FindSlot("body")!.CurrentAttachment!).WorldVertices(sk0.FindSlot("body")!)[0], new Vector2(85.4549f, 50.8905f), 2e-3f);
                bool t1 = sk1.GetDeformOffsets(0, "body") == null && sk1.ActiveDeformCount == 0
                    && NearV(((MeshAttachment)sk1.FindSlot("body")!.CurrentAttachment!).WorldVertices(sk1.FindSlot("body")!)[0], new Vector2(85.4549f, 50.8905f), 2e-3f);
                check(ok && t0 && t1,
                    "SKEL27F hero_fx deform 黄金：t.25/t.5/t.75 半/全/半偏移；body 世界顶点 == README t.25/t.5/t.75 表（noScale 耦合）；GetDeformOffsets 非空且 ActiveDeformCount=1；t0/t1 全 0 → null/count0、顶点=[(85.4549,50.8905),…]",
                    det + $"t0={t0} t1={t1}");
            }
            catch (Exception ex) { check(false, "SKEL27F 异常", ex.GetType().Name + ": " + ex.Message); }

            // 错误码
            ExpectSkelError(check, "SKEL27G deform value 长度≠2V → VALUE_OUT_OF_RANGE@...keys[0].value", DeformDoc("[{\"slot\":\"m\",\"attachment\":\"mesh\",\"keys\":[{\"time\":0,\"value\":[1,2,3]}]}]"), "VALUE_OUT_OF_RANGE", "keys[0].value");
            ExpectSkelError(check, "SKEL27H deform 引用不存在 slot → REF_NOT_FOUND@...deform[0].slot", DeformDoc("[{\"slot\":\"ghost\",\"attachment\":\"mesh\",\"keys\":[]}]"), "REF_NOT_FOUND", "deform[0].slot");
            ExpectSkelError(check, "SKEL27I deform 附件不存在 → REF_NOT_FOUND@...deform[0].attachment", DeformDoc("[{\"slot\":\"m\",\"attachment\":\"nope\",\"keys\":[]}]"), "REF_NOT_FOUND", "deform[0].attachment");
            ExpectSkelError(check, "SKEL27J deform 目标非 mesh → TYPE_MISMATCH@...attachment（hero_fx badge region）", HeroFxJsonText().Replace("\"slot\": \"body\", \"attachment\": \"body\"", "\"slot\": \"badge\", \"attachment\": \"badge\""), "TYPE_MISMATCH", "deform[0].attachment");
            ExpectSkelError(check, "SKEL27K deform 同 (slot,attachment) 重复 → DUPLICATE_CHANNEL@...deform[1].attachment", DeformDoc("[{\"slot\":\"m\",\"attachment\":\"mesh\",\"keys\":[]},{\"slot\":\"m\",\"attachment\":\"mesh\",\"keys\":[]}]"), "DUPLICATE_CHANNEL", "deform[1].attachment");
            ExpectSkelError(check, "SKEL27L deform value 非数组 → TYPE_MISMATCH@...keys[0].value", DeformDoc("[{\"slot\":\"m\",\"attachment\":\"mesh\",\"keys\":[{\"time\":0,\"value\":5}]}]"), "TYPE_MISMATCH", "keys[0].value");
            ExpectSkelError(check, "SKEL27M deform 缺 keys → MISSING_FIELD", DeformDoc("[{\"slot\":\"m\",\"attachment\":\"mesh\"}]"), "MISSING_FIELD", "keys");
            ExpectSkelError(check, "SKEL27N deform keys time 递减 → TIME_NOT_INCREASING", DeformDoc("[{\"slot\":\"m\",\"attachment\":\"mesh\",\"keys\":[{\"time\":0.5,\"value\":[0,0,0,0,0,0,0,0]},{\"time\":0.2,\"value\":[0,0,0,0,0,0,0,0]}]}]"), "TIME_NOT_INCREASING", "keys[1].time");
            ExpectSkelError(check, "SKEL27O deform 末帧带 curve → CURVE_ON_LAST_KEY", DeformDoc("[{\"slot\":\"m\",\"attachment\":\"mesh\",\"keys\":[{\"time\":0,\"value\":[0,0,0,0,0,0,0,0],\"curve\":\"stepped\"}]}]"), "CURVE_ON_LAST_KEY", "keys[0]");
            ExpectSkelError(check, "SKEL27P deform value 元素 1e8 越界 → VALUE_OUT_OF_RANGE", DeformDoc("[{\"slot\":\"m\",\"attachment\":\"mesh\",\"keys\":[{\"time\":0,\"value\":[1e8,0,0,0,0,0,0,0]}]}]"), "VALUE_OUT_OF_RANGE", "value[0]");
            ExpectSkelError(check, "SKEL27Q deform 非数组 → TYPE_MISMATCH@deform", DeformDoc("{}"), "TYPE_MISMATCH", "deform");
            ExpectSkelError(check, "SKEL27R deform 条目未知字段 → UNKNOWN_FIELD", DeformDoc("[{\"slot\":\"m\",\"attachment\":\"mesh\",\"foo\":1,\"keys\":[]}]"), "UNKNOWN_FIELD", "deform[0].foo");
        }

        /// <summary>SKEL28 — drawOrder 时间轴：解析/offsets 工作列表算法/clamp/最新 key/渲染 items 顺序与索引分段/错误码。</summary>
        private static void DrawOrderChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroFxJsonText(), "hero_fx.skel", "Characters/hero_fx");
            var atlas = SkeletonAtlasParser.Parse(HeroFxAtlasText(), "hero_mesh.atlas.skatlas");
            var an = data.Animations["fx"];
            var dt = an.Timelines.OfType<DrawOrderTimeline>().Single();

            // SKEL28A — 解析
            bool parse = an.DrawOrderTimelineCount == 1 && an.KeyframeCount == 18 && an.Duration == 1.0
                && dt.KeyframeCount == 3 && dt.Times.SequenceEqual(new[] { 0d, 0.5, 1d })
                && dt.KeyOffsets[0] == null && dt.KeyOffsets[1] != null && dt.KeyOffsets[1]!.Length == 2 && dt.KeyOffsets[2] == null
                && dt.KeyOffsets[1]![0].SlotIndex == 0 && dt.KeyOffsets[1]![0].Offset == 2 && dt.KeyOffsets[1]![1].SlotIndex == 2 && dt.KeyOffsets[1]![1].Offset == -2
                && dt.EvaluateOffsets(0.25) == null && dt.EvaluateOffsets(0.5)!.Count == 2 && dt.EvaluateOffsets(0.75)!.Count == 2 && dt.EvaluateOffsets(1.0) == null;
            check(parse, "SKEL28A hero_fx drawOrder 解析：DrawOrderTimelineCount=1、KeyframeCount 3、Times 0/.5/1；KeyOffsets[1]=[body+2, tag−2]（SlotIndex 0/2）；t<.5/.5/.75/1 的 EvaluateOffsets 为 null/2项/2项/null；动画总 KeyframeCount=18、Duration=1.0",
                $"parse={parse} keys={an.KeyframeCount} times={string.Join(",", dt.Times)}");

            // SKEL28B — 应用：setup / t.5 [tag,badge,body,fx_point,fx_hit] / t1 setup；Slots 不变；SetToSetupPose/ResetDrawOrder
            bool apply = true; string det = "";
            foreach (var (t, names) in new (double, string)[] { (0.0, "body,badge,tag,fx_point,fx_hit"), (0.25, "body,badge,tag,fx_point,fx_hit"), (0.5, "tag,badge,body,fx_point,fx_hit"), (0.75, "tag,badge,body,fx_point,fx_hit"), (1.0, "body,badge,tag,fx_point,fx_hit") })
            {
                var sk = new Skeleton(data, atlas);
                ApplyAnimAt(sk, data, "fx", t);
                string dn = string.Join(",", sk.DrawOrder.Select(x => x.Name));
                string sn = string.Join(",", sk.Slots.Select(x => x.Name));
                bool ok = dn == names && sn == "body,badge,tag,fx_point,fx_hit";
                apply &= ok; det += $"t{t}: {dn} | ";
            }
            try
            {
                var sk = new Skeleton(data, atlas);
                ApplyAnimAt(sk, data, "fx", 0.5);
                bool before = string.Join(",", sk.DrawOrder.Select(x => x.Name)) == "tag,badge,body,fx_point,fx_hit";
                sk.SetToSetupPose();
                bool reset1 = string.Join(",", sk.DrawOrder.Select(x => x.Name)) == "body,badge,tag,fx_point,fx_hit";
                sk.ApplyDrawOrderOffsets(new[] { new DrawOrderOffset(0, 2), new DrawOrderOffset(2, -2) });
                bool again = string.Join(",", sk.DrawOrder.Select(x => x.Name)) == "tag,badge,body,fx_point,fx_hit";
                sk.ResetDrawOrder();
                bool reset2 = string.Join(",", sk.DrawOrder.Select(x => x.Name)) == "body,badge,tag,fx_point,fx_hit";
                check(apply && before && reset1 && again && reset2,
                    "SKEL28B drawOrder 应用：t0/.25/1 → setup [body,badge,tag,fx_point,fx_hit]；t.5/.75 → [tag,badge,body,fx_point,fx_hit]；Skeleton.Slots 始终 setup 序；SetToSetupPose/ResetDrawOrder 恢复 setup；ApplyDrawOrderOffsets([body+2,tag−2]) 复现",
                    det + $"reset={before}/{reset1}/{again}/{reset2}");
            }
            catch (Exception ex) { check(false, "SKEL28B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL28C — 4 槽 inline：官方 drawOrder offset 语义（target=slotIndex+offset，未移动槽按原序回填；越界/冲突回退 setup）
            try
            {
                string slots4 = "{\"name\":\"a\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"b\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"c\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"d\",\"bone\":\"root\",\"attachment\":\"body\"}";
                string skin4 = "\"a\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}},\"b\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}},\"c\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}},\"d\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}";
                var d4 = SkeletonJsonReader.Parse(FxDoc(FxBones0, slots4, skin4), "o.skel", "O");
                var sk4 = new Skeleton(d4);
                string Ord() => string.Join(",", sk4.DrawOrder.Select(x => x.Name));
                sk4.ApplyDrawOrderOffsets(new[] { new DrawOrderOffset(sk4.FindSlot("a")!.Index, 2) });
                string r1 = Ord(); // a:0→2 => b,c,a,d
                sk4.ApplyDrawOrderOffsets(new[] { new DrawOrderOffset(sk4.FindSlot("d")!.Index, -1) });
                string r2 = Ord(); // d:3→2 => a,b,d,c
                sk4.ApplyDrawOrderOffsets(new[] { new DrawOrderOffset(sk4.FindSlot("b")!.Index, 1) });
                string r3 = Ord(); // b:1→2 => a,c,b,d
                sk4.ApplyDrawOrderOffsets(new[] { new DrawOrderOffset(sk4.FindSlot("b")!.Index, 2), new DrawOrderOffset(sk4.FindSlot("d")!.Index, -1) });
                string r4 = Ord(); // b:1→3, d:3→2 => a,c,d,b
                sk4.ApplyDrawOrderOffsets(new[] { new DrawOrderOffset(sk4.FindSlot("a")!.Index, 99) });
                string r5 = Ord(); // out of range → setup
                sk4.ApplyDrawOrderOffsets(new[] { new DrawOrderOffset(sk4.FindSlot("d")!.Index, -99) });
                string r6 = Ord(); // out of range → setup
                sk4.ApplyDrawOrderOffsets(null);
                string r7 = Ord();
                sk4.ApplyDrawOrderOffsets(Array.Empty<DrawOrderOffset>());
                string r8 = Ord();
                bool ok = r1 == "b,c,a,d" && r2 == "a,b,d,c" && r3 == "a,c,b,d" && r4 == "a,c,d,b" && r5 == "a,b,c,d" && r6 == "a,b,c,d" && r7 == "a,b,c,d" && r8 == "a,b,c,d";
                check(ok, "SKEL28C drawOrder offsets 官方语义（4 槽 a,b,c,d）：target=原始 slotIndex+offset，未移动槽按原序回填 → a+2=b,c,a,d；d−1=a,b,d,c；b+1=a,c,b,d；b+2,d−1=a,c,d,b；越界/冲突回退 setup；null/空=setup",
                    $"r1={r1} r2={r2} r3={r3} r4={r4} r5={r5} r6={r6} r7={r7} r8={r8}");
            }
            catch (Exception ex) { check(false, "SKEL28C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL28D — 渲染顺序/索引/分段（hero_fx；point/bbox 跳过；SlotName 顺序）
            try
            {
                var sk = new Skeleton(data, atlas);
                ApplyAnimAt(sk, data, "fx", 0.25);
                var in0 = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb0 = SkeletalVertexAssembler.Build(in0);
                string ord25 = string.Join(",", in0.DrawItems.Take(in0.DrawItemCount).Select(d => d.SlotName));
                bool setupOrder = ord25 == "body,badge,tag" && in0.DrawItemCount == 3 && in0.MeshItemCount == 1;
                bool seg25 = fb0.VertexCount == 12 && fb0.IndexCount == 18 && fb0.TriangleCount == 6 && fb0.SegmentCount == 2
                    && fb0.SegmentArray[0].PageIndex == 1 && fb0.SegmentArray[0].Sampler == SkeletalSamplerMode.PointClamp && fb0.SegmentArray[0].VertexStart == 0 && fb0.SegmentArray[0].VertexCount == 4 && fb0.SegmentArray[0].IndexCount == 6
                    && fb0.SegmentArray[1].PageIndex == 0 && fb0.SegmentArray[1].Sampler == SkeletalSamplerMode.LinearClamp && fb0.SegmentArray[1].VertexStart == 4 && fb0.SegmentArray[1].VertexCount == 8 && fb0.SegmentArray[1].IndexCount == 12;
                bool idx25 = fb0.IndexArray.Take(18).SequenceEqual(new short[] { 0, 1, 2, 0, 2, 3, 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 });
                bool col25 = fb0.VertexArray[4].Color == new Color(128, 128, 0, 255) && fb0.VertexArray[8].Color == new Color(128, 128, 0, 191) && fb0.VertexArray[0].Color == Color.White;
                var sk5 = new Skeleton(data, atlas);
                ApplyAnimAt(sk5, data, "fx", 0.5);
                var in5 = SkeletalRenderDataBuilder.BuildAssemblyInput(sk5, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb5 = SkeletalVertexAssembler.Build(in5);
                string ord5 = string.Join(",", in5.DrawItems.Take(in5.DrawItemCount).Select(d => d.SlotName));
                bool swapOrder = ord5 == "tag,badge,body";
                bool seg5 = fb5.VertexCount == 12 && fb5.IndexCount == 18 && fb5.TriangleCount == 6 && fb5.SegmentCount == 2
                    && fb5.SegmentArray[0].PageIndex == 0 && fb5.SegmentArray[0].Sampler == SkeletalSamplerMode.LinearClamp && fb5.SegmentArray[0].VertexStart == 0 && fb5.SegmentArray[0].VertexCount == 8 && fb5.SegmentArray[0].IndexCount == 12
                    && fb5.SegmentArray[1].PageIndex == 1 && fb5.SegmentArray[1].Sampler == SkeletalSamplerMode.PointClamp && fb5.SegmentArray[1].VertexStart == 8 && fb5.SegmentArray[1].VertexCount == 4 && fb5.SegmentArray[1].IndexCount == 6;
                bool idx5 = fb5.IndexArray.Take(18).SequenceEqual(new short[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7, 0, 1, 2, 0, 2, 3 });
                bool firstTag = NearV(new Vector2(fb5.VertexArray[0].Position.X, fb5.VertexArray[0].Position.Y), new Vector2(-4f, -4f), 2e-3f);
                bool col5 = fb5.VertexArray[0].Color == new Color(0, 255, 0, 128) && fb5.VertexArray[4].Color == new Color(0, 255, 0, 255) && fb5.VertexArray[8].Color == Color.White;
                check(setupOrder && seg25 && idx25 && col25 && swapOrder && seg5 && idx5 && firstTag && col5,
                    "SKEL28D drawOrder 渲染：t.25 items SlotName=[body,badge,tag]（RegionName body→cloak_alt）；12v/18i/6tri/2 段（page1 PointClamp 4v/6i + page0 LinearClamp 8v/12i）索引 [0..3][0..3][4..7]；t.5 [tag,badge,body] → 段反转 page0 8v 先 + page1 4v 后，索引 [0..3][4..7][0..3]；首顶点=tag 世界(−4,−4)；颜色 badge(0,255,0,255)/tag(0,255,0,128)/body 白；fx_point/fx_hit 无 item",
                    $"setup={setupOrder}/{seg25}/{idx25}/{col25} swap={swapOrder}/{seg5}/{idx5}/{firstTag}/{col5}");
            }
            catch (Exception ex) { check(false, "SKEL28D 异常", ex.GetType().Name + ": " + ex.Message); }

            // 错误码
            ExpectSkelError(check, "SKEL28E drawOrder time 非递增 → TIME_NOT_INCREASING", HeroFxJsonText().Replace("{ \"time\": 1 }\n      ]", "{ \"time\": 0.25 }\n      ]"), "TIME_NOT_INCREASING", ".time");
            ExpectSkelError(check, "SKEL28F drawOrder 同 key slot 重复 → DUPLICATE_NAME@...offsets[1].slot", HeroFxJsonText().Replace("{ \"slot\": \"tag\", \"offset\": -2 }", "{ \"slot\": \"body\", \"offset\": -2 }"), "DUPLICATE_NAME", "offsets[1].slot");
            ExpectSkelError(check, "SKEL28G drawOrder 未知 slot → REF_NOT_FOUND@...offsets[1].slot", HeroFxJsonText().Replace("\"slot\": \"tag\", \"offset\": -2", "\"slot\": \"ghost\", \"offset\": -2"), "REF_NOT_FOUND", "offsets[1].slot");
            ExpectSkelError(check, "SKEL28H drawOrder offset 非整数 → TYPE_MISMATCH@...offsets[1].offset", HeroFxJsonText().Replace("\"offset\": -2", "\"offset\": -1.5"), "TYPE_MISMATCH", "offsets[1].offset");
            ExpectSkelError(check, "SKEL28I drawOrder key 带 curve → UNKNOWN_FIELD@...drawOrder[1].curve", HeroFxJsonText().Replace("{ \"time\": 0.5, \"offsets\":", "{ \"time\": 0.5, \"curve\": \"stepped\", \"offsets\":"), "UNKNOWN_FIELD", "drawOrder[1].curve");
            ExpectSkelError(check, "SKEL28J drawOrder offsets 项缺 offset → MISSING_FIELD", HeroFxJsonText().Replace("{ \"slot\": \"tag\", \"offset\": -2 }", "{ \"slot\": \"tag\" }"), "MISSING_FIELD", "offsets[1].offset");
            ExpectSkelError(check, "SKEL28K drawOrder offsets:null → TYPE_MISMATCH", HeroFxJsonText().Replace("\"offsets\": [ { \"slot\": \"body\", \"offset\": 2 }, { \"slot\": \"tag\", \"offset\": -2 } ]", "\"offsets\": null"), "TYPE_MISMATCH", "offsets");
        }

        /// <summary>SKEL29 — Point / BoundingBox 附件：解析、世界点/角、bbox 世界顶点、附件切换、不参与渲染、错误码。</summary>
        private static void PointBBoxChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroFxJsonText(), "hero_fx.skel", "Characters/hero_fx");
            var atlas = SkeletonAtlasParser.Parse(HeroFxAtlasText(), "hero_mesh.atlas.skatlas");

            // SKEL29A — hero_fx 解析：PointAttachmentData / BoundingBoxAttachmentData / RequiredAtlasRegions 不含 point/bbox path
            bool parse = data.TryGetAttachmentData("fx_point", "marker", out var pdAny) && pdAny is PointAttachmentData pd
                && Near(pd.X, 10f) && Near(pd.Y, -4f) && NearDeg(pd.Rotation, 15f) && pd.Path == "marker" && pd.Key == "marker"
                && data.TryGetAttachmentData("fx_hit", "hitbox", out var bdAny) && bdAny is BoundingBoxAttachmentData bd && bd.VertexCount == 4
                && NearV(bd.Vertices[0], new Vector2(-8f, -8f), 1e-5f) && NearV(bd.Vertices[2], new Vector2(8f, 8f), 1e-5f)
                && !data.TryGetAttachment("fx_point", "marker", out RegionAttachmentData _) && !data.TryGetAttachment("fx_hit", "hitbox", out RegionAttachmentData _)
                && data.DefaultSkin!.AttachmentCount == 5
                && data.RequiredAtlasRegions.SequenceEqual(new[] { "cloak_alt", "badge", "tag" });
            check(parse, "SKEL29A point/bbox 解析（hero_fx）：marker=point(x10,y−4,rot15°,path=marker)、hitbox=boundingbox 4 顶点 [(-8,-8)…(8,8)]；TryGetAttachment（仅 region）为 false；AttachmentCount=5；RequiredAtlasRegions 只有 [cloak_alt,badge,tag]（point/bbox path 不计入）",
                $"parse={parse} count={data.DefaultSkin?.AttachmentCount} req=[{string.Join(",", data.RequiredAtlasRegions)}]");

            // SKEL29B — 运行时：PointAttachment ToWorld/WorldRotation（t0 normal / t.5 noScale）；Slot.Point/Attachment/Mesh；不渲染
            bool ptOk = true; string ptDet = "";
            foreach (var (t, expPos, expDeg) in new (double, Vector2, float)[] { (0.0, new Vector2(104.7541f, 68.5591f), 50.3724f), (0.5, new Vector2(92.7585f, 59.1050f), 50.3724f) })
            {
                var sk = new Skeleton(data, atlas);
                ApplyAnimAt(sk, data, "fx", t);
                var slot = sk.FindSlot("fx_point")!;
                var pt = slot.CurrentAttachment as PointAttachment;
                var tip = sk.FindBone("tip")!;
                bool flags = pt != null && slot.Point == pt && slot.BoundingBox == null && slot.Attachment == null && slot.Mesh == null && slot.AttachmentName == "marker";
                bool w = pt != null && NearV(pt.ToWorld(slot), expPos, 4e-3f) && NearDeg(pt.WorldRotation(slot), expDeg, 2e-2f)
                    && NearV(pt.ToWorld(slot), tip.World.TransformPoint(10f, -4f), 1e-4f)
                    && Near(pt.WorldRotation(slot), WorldAngle(tip) + Deg(15f), 1e-4f);
                ptOk &= flags && w; ptDet += $"t{t}: pos=({(pt != null ? pt.ToWorld(slot).X : 0):F4},{(pt != null ? pt.ToWorld(slot).Y : 0):F4}) rot={(pt != null ? ToDeg(pt.WorldRotation(slot)) : 0):F4}° ";
            }
            check(ptOk, "SKEL29B PointAttachment：t0(normal) ToWorld=(104.7541,68.5591)、WorldRotation=50.3724°；t.5(noScale) (92.7585,59.1050)/50.3724°；== tip.World×(10,−4) 与 WorldAngle(tip)+15°；Slot.Point 非空、Attachment/Mesh null、BoundingBox null",
                ptDet);

            // SKEL29C — BoundingBox：世界顶点=slot 骨 World×局部（t0 normal / t.5 noScale）；Skeleton.ComputeWorldVertices(bbox)=true、point=false；缓冲不足抛异常
            try
            {
                var sk = new Skeleton(data, atlas);
                var hitSlot = sk.FindSlot("fx_hit")!; var bb = hitSlot.CurrentAttachment as BoundingBoxAttachment;
                var w0 = bb != null ? bb.WorldVertices(hitSlot) : Array.Empty<Vector2>();
                bool b0 = bb != null && hitSlot.BoundingBox == bb && hitSlot.Attachment == null && bb.VertexCount == 4
                    && NearV(w0[0], new Vector2(85.4549f, 50.8905f), 4e-3f) && NearV(w0[1], new Vector2(104.8124f, 64.6331f), 4e-3f)
                    && NearV(w0[2], new Vector2(94.9004f, 73.4660f), 4e-3f) && NearV(w0[3], new Vector2(75.5429f, 59.7234f), 4e-3f);
                var buf = new Vector2[4]; bool cwvB = sk.ComputeWorldVertices(hitSlot.Index, buf);
                bool sameB = cwvB && NearV(buf[0], w0[0], 1e-5f) && NearV(buf[3], w0[3], 1e-5f);
                bool cwvP = sk.ComputeWorldVertices(sk.FindSlot("fx_point")!.Index, new Vector2[4]);
                bool smallThrows = false; try { bb!.ComputeWorldVertices(hitSlot, new Vector2[3]); } catch (ArgumentException) { smallThrows = true; }
                bool small2 = false; try { sk.ComputeWorldVertices(hitSlot.Index, new Vector2[3]); } catch (ArgumentException) { small2 = true; }
                var sk5 = new Skeleton(data, atlas); ApplyAnimAt(sk5, data, "fx", 0.5);
                var hs5 = sk5.FindSlot("fx_hit")!; var bb5 = (BoundingBoxAttachment)hs5.CurrentAttachment!;
                var w5 = bb5.WorldVertices(hs5);
                bool b5 = NearV(w5[0], new Vector2(80.3967f, 45.4234f), 4e-3f) && NearV(w5[1], new Vector2(93.4433f, 54.6856f), 4e-3f)
                    && NearV(w5[2], new Vector2(84.1811f, 67.7321f), 4e-3f) && NearV(w5[3], new Vector2(71.1345f, 58.4699f), 4e-3f);
                check(b0 && sameB && !cwvP && smallThrows && small2 && b5,
                    "SKEL29C BoundingBoxAttachment：t0 世界顶点=(85.4549,50.8905)…(75.5429,59.7234)=slot(bone tip).World×局部；t.5(noScale)=(80.3967,45.4234)…(71.1345,58.4699)；Skeleton.ComputeWorldVertices(bbox)=true 同值、point=false；目标缓冲<4 抛 ArgumentException",
                    $"b0={b0} same={sameB} cwvP={cwvP} small={smallThrows}/{small2} b5={b5} w5=" + string.Join(" ", w5.Select(v => $"({v.X:F4},{v.Y:F4})")));
            }
            catch (Exception ex) { check(false, "SKEL29C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL29D — 附件切换（inline：region→point→bbox）+ 不参与渲染
            try
            {
                const string swDoc = "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},"
                    + "\"bones\":[{\"name\":\"root\"}],\"slots\":[{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}],"
                    + "\"skins\":[{\"name\":\"default\",\"attachments\":{\"s\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8},\"marker\":{\"type\":\"point\",\"x\":5,\"y\":6,\"rotation\":20},\"hit\":{\"type\":\"boundingbox\",\"vertices\":[{\"x\":0,\"y\":0},{\"x\":4,\"y\":0},{\"x\":4,\"y\":4}]}}}}],"
                    + "\"animations\":{\"sw\":{\"slots\":{\"s\":{\"attachment\":[{\"time\":0,\"name\":\"body\"},{\"time\":0.5,\"name\":\"marker\"},{\"time\":1,\"name\":\"hit\"}]}}}}}";
                var ds = SkeletonJsonReader.Parse(swDoc, "sw.skel", "Sw");
                var aHero = SkeletonAtlasParser.Parse(HeroAtlasText(), "hero.atlas.skatlas");
                var sk = new Skeleton(ds, aHero);
                var slot = sk.FindSlot("s")!;
                bool isReg = slot.CurrentAttachment is RegionAttachment;
                ApplyAnimAt(sk, ds, "sw", 0.5);
                bool isPt = slot.CurrentAttachment is PointAttachment pt && NearV(pt.ToWorld(slot), new Vector2(5f, 6f), 1e-4f) && NearDeg(pt.WorldRotation(slot), 20f, 1e-3f)
                    && slot.Attachment == null && slot.Mesh == null && slot.Point == pt;
                var inPt = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, aHero, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fbPt = SkeletalVertexAssembler.Build(inPt);
                bool skipPt = inPt.DrawItemCount == 0 && inPt.MeshItemCount == 0 && fbPt.VertexCount == 0 && fbPt.IndexCount == 0 && fbPt.SegmentCount == 0;
                ApplyAnimAt(sk, ds, "sw", 1.0);
                bool isBb = slot.CurrentAttachment is BoundingBoxAttachment bb && bb.VertexCount == 3 && NearV(bb.WorldVertices(slot)[2], new Vector2(4f, 4f), 1e-4f) && slot.BoundingBox == bb;
                var inBb = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, aHero, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                bool skipBb = inBb.DrawItemCount == 0;
                bool cwvBb = sk.ComputeWorldVertices(slot.Index, new Vector2[3]);
                bool cwvPt = sk.ComputeWorldVertices(slot.Index, new Vector2[3]); // 当前是 bbox
                ApplyAnimAt(sk, ds, "sw", 0.0);
                var inReg = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, aHero, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                bool backReg = slot.CurrentAttachment is RegionAttachment && inReg.DrawItemCount == 1;
                // 手动 SetAttachment 切换
                slot.SetAttachment("marker");
                bool manual1 = slot.CurrentAttachment is PointAttachment && slot.AttachmentName == "marker";
                slot.SetAttachment("hit");
                bool manual2 = slot.CurrentAttachment is BoundingBoxAttachment;
                slot.SetAttachment(null);
                bool manual3 = slot.CurrentAttachment == null && slot.AttachmentName == null;
                check(isReg && isPt && skipPt && isBb && skipBb && cwvBb && backReg && manual1 && manual2 && manual3,
                    "SKEL29D 附件切换（inline）：动画 t0 region→t.5 point→t1 bbox（ToWorld (5,6)/20°、bbox 3 顶点世界）；point/bbox 被 builder 跳过（DrawItemCount=0、无顶点/索引/段）、不抛异常；Skeleton.ComputeWorldVertices(bbox)=true；t0 回 region → 1 item；SetAttachment(marker/hit/null) 手动切换正常",
                    $"reg={isReg} pt={isPt} skipPt={skipPt} bb={isBb} skipBb={skipBb} cwv={cwvBb} back={backReg} manual={manual1}/{manual2}/{manual3}");
            }
            catch (Exception ex) { check(false, "SKEL29D 异常", ex.GetType().Name + ": " + ex.Message); }

            // 错误码
            ExpectSkelError(check, "SKEL29E point 未知字段 → UNKNOWN_FIELD", HeroFxJsonText().Replace("\"type\": \"point\", \"x\": 10, \"y\": -4, \"rotation\": 15", "\"type\": \"point\", \"x\": 10, \"y\": -4, \"rotation\": 15, \"foo\": 1"), "UNKNOWN_FIELD", "marker.foo");
            ExpectSkelError(check, "SKEL29F bbox vertices <3 → VALUE_OUT_OF_RANGE@...vertices", FxDoc(FxBones0, "{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}", "\"s\":{\"body\":{\"type\":\"boundingbox\",\"vertices\":[{\"x\":0,\"y\":0},{\"x\":1,\"y\":0}]}}"), "VALUE_OUT_OF_RANGE", "vertices");
            ExpectSkelError(check, "SKEL29G bbox 缺 vertices → MISSING_FIELD", FxDoc(FxBones0, "{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}", "\"s\":{\"body\":{\"type\":\"boundingbox\"}}"), "MISSING_FIELD", "vertices");
            ExpectSkelError(check, "SKEL29H bbox 顶点缺 y → MISSING_FIELD", FxDoc(FxBones0, "{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}", "\"s\":{\"body\":{\"type\":\"boundingbox\",\"vertices\":[{\"x\":0,\"y\":0},{\"x\":1},{\"x\":1,\"y\":1}]}}"), "MISSING_FIELD", "vertices[1].y");
            ExpectSkelError(check, "SKEL29I point x 非数字 → TYPE_MISMATCH", FxDoc(FxBones0, "{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}", "\"s\":{\"body\":{\"type\":\"point\",\"x\":\"a\"}}"), "TYPE_MISMATCH", "x");
            ExpectSkelError(check, "SKEL29J bbox 顶点未知字段 → UNKNOWN_FIELD", FxDoc(FxBones0, "{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}", "\"s\":{\"body\":{\"type\":\"boundingbox\",\"vertices\":[{\"x\":0,\"y\":0,\"z\":1},{\"x\":1,\"y\":0},{\"x\":1,\"y\":1}]}}"), "UNKNOWN_FIELD", "vertices[0]");
        }

        /// <summary>SKEL30 — hero_fx 集成：计数/时长/五时刻状态与渲染；deform 只应用一次；颜色/顺序/继承耦合。</summary>
        private static void HeroFxIntegrationChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroFxJsonText(), "hero_fx.skel", "Characters/hero_fx");
            var atlas = SkeletonAtlasParser.Parse(HeroFxAtlasText(), "hero_mesh.atlas.skatlas");
            var an = data.Animations["fx"];
            bool counts = data.Bones.Count == 4 && data.Slots.Count == 5 && data.Skins.Count == 1 && data.Constraints.Count == 0
                && data.RequiredAtlasRegions.SequenceEqual(new[] { "cloak_alt", "badge", "tag" })
                && an.Duration == 1.0 && an.Timelines.Count == 6 && an.KeyframeCount == 18
                && an.SlotColorTimelineCount == 3 && an.InheritTimelineCount == 1 && an.DeformTimelineCount == 1 && an.DrawOrderTimelineCount == 1
                && an.Timelines.OfType<SlotColorTimeline>().Count() == 3 && an.Timelines.OfType<InheritTimeline>().Count() == 1
                && an.Timelines.OfType<DeformTimeline>().Count() == 1 && an.Timelines.OfType<DrawOrderTimeline>().Count() == 1;
            check(counts, "SKEL30A hero_fx 集成计数：bones4/slots5/skins1/constraints0；RequiredAtlasRegions=[cloak_alt,badge,tag]；fx Duration=1.0、Timelines=6、KeyframeCount=18、SlotColor3/Inherit1/Deform1/DrawOrder1",
                $"counts={counts} dur={an.Duration} timelines={an.Timelines.Count} keys={an.KeyframeCount}");

            // SKEL30B — 五时刻骨骼世界/颜色/drawOrder/继承
            try
            {
                var sk = new Skeleton(data, atlas);
                ApplyAnimAt(sk, data, "fx", 0.0);
                var pivot = sk.FindBone("pivot")!; var tip = sk.FindBone("tip")!;
                var mp0 = WorldMetrics(pivot.World); var mt0 = WorldMetrics(tip.World);
                bool s0 = NearDeg(mp0.r, 35.3724f) && Near(mp0.x, 65.9808f, 5e-3f) && Near(mp0.y, 45f, 5e-3f) && Near(mp0.sx, 1.483729f, 2e-3f) && Near(mp0.sy, 0.829788f, 2e-3f)
                    && NearDeg(mt0.r, 35.3724f) && Near(mt0.x, 90.1776f, 5e-3f) && Near(mt0.y, 62.1783f, 5e-3f) && Near(mt0.sx, 1.483729f, 2e-3f) && Near(mt0.sy, 0.829788f, 2e-3f)
                    && sk.FindBone("pivot")!.Inherit == InheritMode.Normal
                    && sk.Slots[1].Color == new Color(255, 0, 0, 255) && sk.Slots[2].Color == new Color(255, 0, 0, 255)
                    && string.Join(",", sk.DrawOrder.Select(x => x.Name)) == "body,badge,tag,fx_point,fx_hit";
                var sk5 = new Skeleton(data, atlas);
                ApplyAnimAt(sk5, data, "fx", 0.5);
                var p5 = sk5.FindBone("pivot")!; var t5 = sk5.FindBone("tip")!;
                var mp5 = WorldMetrics(p5.World); var mt5 = WorldMetrics(t5.World);
                bool s5 = NearDeg(mp5.r, 35.3724f, 1e-2f) && Near(mp5.x, 65.9808f, 5e-3f) && Near(mp5.y, 45f, 5e-3f) && Near(mp5.sx, 1f, 2e-3f) && Near(mp5.sy, 1f, 2e-3f)
                    && NearDeg(mt5.r, 35.3724f, 1e-2f) && Near(mt5.x, 82.2889f, 5e-3f) && Near(mt5.y, 56.5778f, 5e-3f) && Near(mt5.sx, 1f, 2e-3f) && Near(mt5.sy, 1f, 2e-3f)
                    && p5.Inherit == InheritMode.NoScale
                    && sk5.Slots[1].Color == new Color(0, 255, 0, 255) && sk5.Slots[2].Color == new Color(0, 255, 0, 128)
                    && string.Join(",", sk5.DrawOrder.Select(x => x.Name)) == "tag,badge,body,fx_point,fx_hit";
                var sk1 = new Skeleton(data, atlas);
                ApplyAnimAt(sk1, data, "fx", 1.0);
                bool s1 = sk1.FindBone("pivot")!.Inherit == InheritMode.Normal && NearMetricsDefault(sk1.FindBone("tip")!.World, 35.3724f, 90.1776f, 62.1783f, 1.483729f, 0.829788f)
                    && sk1.Slots[1].Color == new Color(0, 0, 255, 255) && sk1.Slots[2].Color == new Color(0, 0, 255, 255)
                    && string.Join(",", sk1.DrawOrder.Select(x => x.Name)) == "body,badge,tag,fx_point,fx_hit";
                check(s0 && s5 && s1,
                    "SKEL30B hero_fx 五时刻耦合：t0 normal pivot(65.9808,45,rW35.3724,sx1.483729,sy.829788)/tip(90.1776,62.1783)；t.5 noScale pivot rW35.3724 sx=sy=1/tip(82.2889,56.5778)；t1 回 normal；颜色 t0 红、t.5 badge(0,255,0,255)/tag(0,255,0,128)、t1 蓝；drawOrder t.5 交换、t0/t1 setup",
                    $"s0={s0} s5={s5} s1={s1} mp5=({mp5.x:F4},{mp5.y:F4},r{mp5.r:F4},sx{mp5.sx:F4},sy{mp5.sy:F4}) mt5=({mt5.x:F4},{mt5.y:F4},r{mt5.r:F4},sx{mt5.sx:F4},sy{mt5.sy:F4})");
            }
            catch (Exception ex) { check(false, "SKEL30B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL30C — 渲染 t0 / t.5：items SlotName 顺序、段、索引、颜色、body 顶点==runtime 世界顶点（deform 只一次）
            try
            {
                var sk0 = new Skeleton(data, atlas); ApplyAnimAt(sk0, data, "fx", 0.0);
                var in0 = SkeletalRenderDataBuilder.BuildAssemblyInput(sk0, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb0 = SkeletalVertexAssembler.Build(in0);
                var body0 = (MeshAttachment)sk0.FindSlot("body")!.CurrentAttachment!;
                var bw0 = body0.WorldVertices(sk0.FindSlot("body")!);
                bool r0 = in0.DrawItemCount == 3 && string.Join(",", in0.DrawItems.Take(3).Select(d => d.SlotName)) == "body,badge,tag"
                    && in0.DrawItems[0].RegionName == "cloak_alt" && in0.DrawItems[0].PageIndex == 1 && in0.DrawItems[1].PageIndex == 0 && in0.DrawItems[2].PageIndex == 0
                    && fb0.VertexCount == 12 && fb0.IndexCount == 18 && fb0.TriangleCount == 6 && fb0.SegmentCount == 2
                    && fb0.SegmentArray[0].PageIndex == 1 && fb0.SegmentArray[0].VertexStart == 0 && fb0.SegmentArray[0].VertexCount == 4 && fb0.SegmentArray[0].IndexCount == 6
                    && fb0.SegmentArray[1].PageIndex == 0 && fb0.SegmentArray[1].VertexStart == 4 && fb0.SegmentArray[1].VertexCount == 8 && fb0.SegmentArray[1].IndexCount == 12
                    && fb0.IndexArray.Take(18).SequenceEqual(new short[] { 0, 1, 2, 0, 2, 3, 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 })
                    && NearV(new Vector2(fb0.VertexArray[0].Position.X, fb0.VertexArray[0].Position.Y), bw0[0], 2e-3f)
                    && fb0.VertexArray[4].Color == new Color(255, 0, 0, 255) && fb0.VertexArray[8].Color == new Color(255, 0, 0, 255);
                var sk5 = new Skeleton(data, atlas); ApplyAnimAt(sk5, data, "fx", 0.5);
                var in5 = SkeletalRenderDataBuilder.BuildAssemblyInput(sk5, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb5 = SkeletalVertexAssembler.Build(in5);
                var body5 = (MeshAttachment)sk5.FindSlot("body")!.CurrentAttachment!;
                var bw5 = body5.WorldVertices(sk5.FindSlot("body")!);
                bool bodyVert = true; for (int i = 0; i < 4; i++) bodyVert &= NearV(new Vector2(fb5.VertexArray[8 + i].Position.X, fb5.VertexArray[8 + i].Position.Y), bw5[i], 2e-3f);
                bool gold5 = NearV(bw5[0], new Vector2(83.6584f, 47.7390f), 2e-3f) && NearV(bw5[1], new Vector2(96.7049f, 57.0012f), 2e-3f)
                    && NearV(bw5[2], new Vector2(80.7077f, 72.6246f), 2e-3f) && NearV(bw5[3], new Vector2(67.6612f, 63.3624f), 2e-3f);
                bool r5 = in5.DrawItemCount == 3 && string.Join(",", in5.DrawItems.Take(3).Select(d => d.SlotName)) == "tag,badge,body"
                    && fb5.VertexCount == 12 && fb5.IndexCount == 18 && fb5.SegmentCount == 2
                    && fb5.SegmentArray[0].PageIndex == 0 && fb5.SegmentArray[0].VertexStart == 0 && fb5.SegmentArray[0].VertexCount == 8 && fb5.SegmentArray[0].IndexCount == 12
                    && fb5.SegmentArray[1].PageIndex == 1 && fb5.SegmentArray[1].VertexStart == 8 && fb5.SegmentArray[1].VertexCount == 4 && fb5.SegmentArray[1].IndexCount == 6
                    && fb5.IndexArray.Take(18).SequenceEqual(new short[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7, 0, 1, 2, 0, 2, 3 })
                    && NearV(new Vector2(fb5.VertexArray[0].Position.X, fb5.VertexArray[0].Position.Y), new Vector2(-4f, -4f), 2e-3f)
                    && fb5.VertexArray[0].Color == new Color(0, 255, 0, 128) && fb5.VertexArray[4].Color == new Color(0, 255, 0, 255)
                    && fb5.VertexArray[8].Color == Color.White;
                check(r0 && r5 && bodyVert && gold5,
                    "SKEL30C hero_fx 渲染：t0 items [body(cloak_alt,page1),badge,tag] → 段 page1 4v/6i + page0 8v/12i，索引 [0..3][0..3][4..7]；t.5 items [tag,badge,body] → 段 page0 8v/12i + page1 4v/6i，首顶点=tag(−4,−4)，颜色 tag(0,255,0,128)/badge(0,255,0,255)/body 白；fb body 4 顶点==runtime body5.WorldVertices（deform 仅一次）==README t.5 黄金",
                    $"r0={r0} r5={r5} bodyVert={bodyVert} gold5={gold5} bw5=" + string.Join(" ", bw5.Select(v => $"({v.X:F4},{v.Y:F4})")));
            }
            catch (Exception ex) { check(false, "SKEL30C 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        private static bool NearMetricsDefault(in Affine2D w, float rDeg, float x, float y, float sx, float sy)
        {
            var m = WorldMetrics(w);
            return NearDeg(m.r, rDeg) && Near(m.x, x, 5e-3f) && Near(m.y, y, 5e-3f) && Near(m.sx, sx, 2e-3f) && Near(m.sy, sy, 2e-3f);
        }

        // ===== P2-C2：多轨 / 交叉淡化 / 混合 / 阈值（SKEL31+） =====

        private const string MtBones = "{\"name\":\"root\"},{\"name\":\"arm\",\"parent\":\"root\",\"x\":10,\"y\":20,\"rotation\":0,\"length\":20},{\"name\":\"extra\",\"parent\":\"root\",\"x\":100,\"y\":0,\"rotation\":0,\"length\":10}";
        private const string MtSlots = "{\"name\":\"s\",\"bone\":\"arm\",\"attachment\":\"body\"},{\"name\":\"s2\",\"bone\":\"extra\",\"attachment\":\"body\"}";
        private const string MtSkin = "\"s\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8},\"alt\":{\"type\":\"region\",\"path\":\"tip\",\"width\":8,\"height\":8}},\"s2\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}";
        private const string MtA = "{\"bones\":{\"arm\":{\"rotate\":[{\"time\":0,\"value\":0},{\"time\":1,\"value\":90}]}},\"slots\":{\"s\":{\"attachment\":[{\"time\":0,\"name\":\"body\"}],\"rgba\":[{\"time\":0,\"value\":[1,0,0,1]},{\"time\":1,\"value\":[1,0,0,1]}]}},\"events\":[{\"time\":0,\"name\":\"eA\"},{\"time\":0.25,\"name\":\"eA\"},{\"time\":0.5,\"name\":\"eA\"},{\"time\":0.75,\"name\":\"eA\"},{\"time\":1,\"name\":\"eA\"}]}";
        private const string MtB = "{\"bones\":{\"arm\":{\"rotate\":[{\"time\":0,\"value\":90},{\"time\":1,\"value\":180}],\"translateX\":[{\"time\":0,\"value\":0},{\"time\":1,\"value\":30}]}},\"slots\":{\"s\":{\"attachment\":[{\"time\":0,\"name\":\"alt\"}],\"rgba\":[{\"time\":0,\"value\":[1,0,0,1]},{\"time\":1,\"value\":[1,0,0,0.5]}]}},\"events\":[{\"time\":0.2,\"name\":\"eB\"},{\"time\":0.8,\"name\":\"eB\"}]}";
        private const string MtC = "{\"bones\":{\"arm\":{\"rotate\":[{\"time\":0,\"value\":10},{\"time\":1,\"value\":10}],\"translateX\":[{\"time\":0,\"value\":5},{\"time\":1,\"value\":5}],\"translateY\":[{\"time\":0,\"value\":-4},{\"time\":1,\"value\":-4}],\"scaleX\":[{\"time\":0,\"value\":1.2},{\"time\":1,\"value\":1.2}],\"shearY\":[{\"time\":0,\"value\":5},{\"time\":1,\"value\":5}]}},\"slots\":{\"s\":{\"attachment\":[{\"time\":0,\"name\":\"alt\"}],\"rgba\":[{\"time\":0,\"value\":[0,0,1,1]},{\"time\":1,\"value\":[0,0,1,1]}]}},\"drawOrder\":[{\"time\":0,\"offsets\":[{\"slot\":\"s\",\"offset\":1}]}],\"events\":[{\"time\":0.1,\"name\":\"eC\"},{\"time\":0.6,\"name\":\"eC\"}]}";
        private const string MtD = "{\"bones\":{\"arm\":{\"rotate\":[{\"time\":0,\"value\":0},{\"time\":0.4,\"value\":36}]}},\"events\":[{\"time\":0.3,\"name\":\"eD\"}]}";

        private static SkeletonData MtData()
            => SkeletonJsonReader.Parse("{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},"
                + "\"bones\":[" + MtBones + "],\"slots\":[" + MtSlots + "],\"skins\":[{\"name\":\"default\",\"attachments\":{" + MtSkin + "}}],"
                + "\"events\":{\"eA\":{\"int\":1},\"eB\":{\"int\":2},\"eC\":{\"int\":3},\"eD\":{\"int\":4}},"
                + "\"animations\":{\"A\":" + MtA + ",\"B\":" + MtB + ",\"C\":" + MtC + ",\"D\":" + MtD + "}}", "mt.skel", "Mt");

        private static (Skeleton sk, SkeletalAnimationState st) MtNew()
        {
            var data = MtData();
            return (new Skeleton(data), new SkeletalAnimationState(data));
        }

        private static string MtPos(Skeleton sk) => "s=" + sk.FindSlot("s")!.AttachmentName + " order=" + string.Join(",", sk.DrawOrder.Select(x => x.Name));

        /// <summary>SKEL31 — 多轨 API、独立时间、track1 Replace/Add overlay、稀疏轨、TimeScale、非法参数。</summary>
        private static void MultitrackBasicsChecks(Action<bool, string, string> check)
        {
            try
            {
                var (sk, st) = MtNew();
                var e0 = st.SetAnimation("A", true);
                bool api = st.Current == e0 && ReferenceEquals(st.GetCurrent(0), e0) && st.CurrentAnimationName == "A" && st.Next == null && st.GetNext(0) == null
                    && e0.TrackIndex == 0 && e0.Blend == MixBlend.Replace && Near(e0.Alpha, 1f) && Near(e0.MixDuration, 0f)
                    && SkeletalAnimationState.MaxTracks == 16 && st.GetCurrent(1) == null && st.GetCurrent(-1) == null && st.GetCurrent(16) == null && st.GetNext(16) == null
                    && st.GetCurrent(15) == null;
                st.Update(0.35); st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                bool old = NearDeg(arm.Rotation, 31.5f) && Near(arm.X, 10f) && st.Events.Count == 2 && Near((float)st.GetCurrent(0)!.TrackTime, 0.35f, 1e-6f);
                check(api && old, "SKEL31A 多轨 API 基线 / 0 轨 P1 兼容：SetAnimation(name) 即 track0；Current==GetCurrent(0)；GetCurrent/GetNext 非法 index→null；MaxTracks=16；Update(.35)+Apply → rotation=31.5°、events=2；Alpha=1/Blend=Replace/MixDuration=0",
                    $"api={api} old={old} rot={ToDeg(arm.Rotation):F3}° ev={st.Events.Count}");
            }
            catch (Exception ex) { check(false, "SKEL31A 异常", ex.GetType().Name + ": " + ex.Message); }

            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(0, "A", true);
                st.SetAnimation(1, "D", true);
                st.Update(0.5);
                var c0 = st.GetCurrent(0)!; var c1 = st.GetCurrent(1)!;
                bool times = Near((float)c0.TrackTime, 0.5f, 1e-6f) && Near((float)c1.TrackTime, 0.5f, 1e-6f) && Near((float)c1.LocalTime, 0.1f, 1e-6f)
                    && c0.AnimationName == "A" && c1.AnimationName == "D" && c1.TrackIndex == 1;
                st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                bool replace = NearDeg(arm.Rotation, 9f) && Near(arm.X, 10f); // track1 D@.1=9° 覆盖 track0 A@.5=45°
                c1.Blend = MixBlend.Add;
                st.Apply(sk);
                bool add = NearDeg(arm.Rotation, 54f) && Near(arm.X, 10f); // 45+9
                check(times && replace && add,
                    "SKEL31B 多轨独立时间 + track1 overlay：track0 A@.5（45°）、track1 D@.5→LocalTime=.1（9°）；默认 Replace a=1 → 9°；改 Blend=Add → 45+9=54°；X 保持 10",
                    $"times={times} replace={replace} add={add} rot={ToDeg(arm.Rotation):F3}°");
            }
            catch (Exception ex) { check(false, "SKEL31B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL31C/D — overlay Replace / Add（track0 A@.2=18°；track1 C：rot10, tx+5, ty−4, sx1.2, shearY5）
            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(0, "A", true);
                var eC = st.SetAnimation(1, "C", true);
                st.Update(0.2);
                st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                bool rep = NearDeg(arm.Rotation, 10f) && Near(arm.X, 15f) && Near(arm.Y, 16f) && Near(arm.ScaleX, 1.2f) && Near(arm.ScaleY, 1f) && NearDeg(arm.ShearY, 5f)
                    && sk.FindSlot("s")!.AttachmentName == "alt" && sk.FindSlot("s")!.Color == new Color(0, 0, 255, 255)
                    && string.Join(",", sk.DrawOrder.Select(x => x.Name)) == "s2,s";
                eC.Blend = MixBlend.Add;
                st.Apply(sk);
                bool add = NearDeg(arm.Rotation, 28f) && Near(arm.X, 15f) && Near(arm.Y, 16f) && Near(arm.ScaleX, 1.2f) && Near(arm.ScaleY, 1f) && NearDeg(arm.ShearY, 5f);
                check(rep && add,
                    "SKEL31C/D track1 overlay：track0 A@.2=18°；C 目标 rot10°/x15/y16/sx1.2/shearY5°。Replace a=1 → T（sy 仍 1 因 C 无 scaleY 轴；附件 alt、色蓝、drawOrder [s2,s]）；Blend=Add a=1 → rot 18+10=28、x 15、y 16、sx 1+1*(1.2−1)=1.2、shy 5°",
                    $"rep={rep} add={add} rot={ToDeg(arm.Rotation):F3}° x={arm.X:F2} y={arm.Y:F2} sx={arm.ScaleX:F3} shy={ToDeg(arm.ShearY):F3}° {MtPos(sk)}");
            }
            catch (Exception ex) { check(false, "SKEL31C/D 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL31E — track 队列（A once → D）：完成帧成为 D@0；事件含 eA@1.0
            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(0, "A", false);
                var q = st.AddAnimation(0, "D", 0f, true);
                bool queued = ReferenceEquals(st.GetNext(0), q) && st.GetCurrent(0)!.AnimationName == "A";
                st.Update(1.0);
                var cur = st.GetCurrent(0)!;
                bool atBoundary = cur.AnimationName == "D" && Near((float)cur.TrackTime, 0f, 1e-6f) && st.Events.Count == 5 && st.Events[0].Name == "eA"
                    && Near((float)st.Events[4].Time, 1.0f, 1e-5f);
                st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                bool pose0 = NearDeg(arm.Rotation, 0f);
                st.Update(0.1); st.Apply(sk);
                bool pose9 = NearDeg(arm.Rotation, 9f);
                check(queued && atBoundary && pose0 && pose9,
                    "SKEL31E 队列（track0）：A(once,1s) → AddAnimation D(delay0,loop)；Update(1.0) 后 current=D、TrackTime=0，事件 5 条含 eA@1.0；Apply → D@0=0°；Update(.1) → D@.1=9°",
                    $"queued={queued} boundary={atBoundary} pose0={pose0} pose9={pose9}");
            }
            catch (Exception ex) { check(false, "SKEL31E 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL31F — 稀疏轨（track5）/ state.TimeScale=2 对全部轨生效 / entry.TimeScale=0 冻结
            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(5, "A", true);
                bool sparse = st.GetCurrent(5) != null && st.GetCurrent(0) == null && st.GetCurrent(4) == null;
                st.Update(0.2); st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                bool only5 = NearDeg(arm.Rotation, 18f) && Near(st.GetCurrent(5)!.TrackTime, 0.2, 1e-9);
                var (sk2, st2) = MtNew();
                st2.SetAnimation(0, "A", true); st2.SetAnimation(1, "D", true);
                st2.TimeScale = 2f;
                st2.Update(0.2);
                bool scaled = Near(st2.GetCurrent(0)!.TrackTime, 0.4, 1e-9) && Near(st2.GetCurrent(1)!.TrackTime, 0.4, 1e-9);
                st2.GetCurrent(0)!.TimeScale = 0f;
                st2.Update(0.2);
                bool frozen = Near(st2.GetCurrent(0)!.TrackTime, 0.4, 1e-9) && Near(st2.GetCurrent(1)!.TrackTime, 0.8, 1e-9);
                check(sparse && only5 && scaled && frozen,
                    "SKEL31F 稀疏轨/TimeScale：track5 独立生效（track0 空；A@.2=18°）；state.TimeScale=2 → 两轨 TrackTime 各 +.4；track0 entry.TimeScale=0 → 冻结（track0 停 .4，track1 到 .8）",
                    $"sparse={sparse}/{only5} scaled={scaled} frozen={frozen}");
            }
            catch (Exception ex) { check(false, "SKEL31F 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL31G — 非法参数/越界：track 越界 throw（getter null）；未知动画 KeyNotFound；负/NaN mix→0；Alpha NaN→0
            try
            {
                var (sk, st) = MtNew();
                bool t1 = false, t2 = false, t3 = false, t4 = false, t5 = false;
                try { st.SetAnimation(16, "A", true); } catch (ArgumentOutOfRangeException) { t1 = true; }
                try { st.ClearTrack(-1); } catch (ArgumentOutOfRangeException) { t2 = true; }
                try { st.Seek(16, 0); } catch (ArgumentOutOfRangeException) { t3 = true; }
                try { st.AddAnimation(-2, "A"); } catch (ArgumentOutOfRangeException) { t4 = true; }
                try { st.SetAnimation(0, "no_such_anim", true); } catch (KeyNotFoundException) { t5 = true; }
                var eNeg = st.SetAnimation(0, "A", true, -1f);
                var eNan = st.SetAnimation(0, "A", true, float.NaN);
                var eAdd = st.AddAnimation(0, "D", -3f, true, -2f);
                bool norm = Near(eNeg.MixDuration, 0f) && Near(eNan.MixDuration, 0f) && Near(eAdd.Delay, 0f) && Near(eAdd.MixDuration, 0f);
                var data = MtData();
                var (sk3, st3) = MtNew();
                var e3 = st3.SetAnimation(0, "A", true); e3.Alpha = float.NaN;
                st3.Update(0.2); st3.Apply(sk3);
                bool nanAlpha0 = Near(e3.EffectiveAlpha, 0f) && NearDeg(sk3.FindBone("arm")!.Rotation, 0f); // a=0 → P0=setup 0°
                check(t1 && t2 && t3 && t4 && t5 && norm && nanAlpha0,
                    "SKEL31G 非法参数：track 越界 mutator 抛 ArgumentOutOfRangeException（SetAnimation/ClearTrack/Seek/AddAnimation）；未知动画 KeyNotFoundException；负/NaN mixDuration 归 0、负 delay 归 0；Alpha=NaN→0（EffectiveAlpha=0，姿态=setup 0°）",
                    $"throws={t1}/{t2}/{t3}/{t4}/{t5} norm={norm} nan={nanAlpha0}");
            }
            catch (Exception ex) { check(false, "SKEL31G 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL32 — MixBlend Replace/Setup/Add/First（alpha .5/0/1）对骨通道、颜色、离散门；alpha clamp；deform alpha。</summary>
        private static void MixBlendChecks(Action<bool, string, string> check)
        {
            void Run(MixBlend blend, float alpha, out Skeleton sk, out SkeletalAnimationState st)
            {
                var data = MtData();
                sk = new Skeleton(data); st = new SkeletalAnimationState(data);
                st.SetAnimation(0, "A", true);
                var e = st.SetAnimation(1, "C", true);
                e.Blend = blend; e.Alpha = alpha;
                st.Update(0.2);
                st.Apply(sk);
            }
            // SKEL32A Replace alpha=.5
            try
            {
                Run(MixBlend.Replace, 0.5f, out var sk, out var st);
                var arm = sk.FindBone("arm")!;
                bool ok = NearDeg(arm.Rotation, 14f) && Near(arm.X, 12.5f) && Near(arm.Y, 18f) && Near(arm.ScaleX, 1.1f) && Near(arm.ScaleY, 1f) && NearDeg(arm.ShearY, 2.5f)
                    && sk.FindSlot("s")!.Color == new Color(128, 0, 128, 255) && sk.FindSlot("s")!.AttachmentName == "alt" && string.Join(",", sk.DrawOrder.Select(x => x.Name)) == "s2,s";
                check(ok, "SKEL32A Replace alpha=.5（track0 A@.2=18°/red/body；track1 C 目标 rot10/x15/y16/sx1.2/shy5°/blue/alt/drawOrder）：P0+(T−P0)*.5 → rot14°、x12.5、y18、sx1.1、sy1、shy2.5°；色 (128,0,128,255)；默认阈值 eff=.5>0 → alt、[s2,s]",
                    $"rot={ToDeg(arm.Rotation):F3} x={arm.X:F2} y={arm.Y:F2} sx={arm.ScaleX:F3} shy={ToDeg(arm.ShearY):F3} color={sk.FindSlot("s")!.Color} att={sk.FindSlot("s")!.AttachmentName}");
            }
            catch (Exception ex) { check(false, "SKEL32A 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL32B Add alpha=.5
            try
            {
                Run(MixBlend.Add, 0.5f, out var sk, out var st);
                var arm = sk.FindBone("arm")!;
                bool ok = NearDeg(arm.Rotation, 23f) && Near(arm.X, 12.5f) && Near(arm.Y, 18f) && Near(arm.ScaleX, 1.1f) && Near(arm.ScaleY, 1f) && NearDeg(arm.ShearY, 2.5f)
                    && sk.FindSlot("s")!.Color == new Color(128, 0, 0, 255);
                check(ok, "SKEL32B Add alpha=.5：rotate 18+10*.5=23°；x 10+5*.5=12.5；y 20+(−4)*.5=18；scaleX 1+(1.2−1)*.5=1.1；shearY 0+5*.5=2.5°；色 P0+a*(T−S)= (1,0,0,1)+.5*((0,0,1,1)−(1,1,1,1))=(.5,−.5,0,1)→clamp (128,0,0,255)",
                    $"rot={ToDeg(arm.Rotation):F3} x={arm.X:F2} y={arm.Y:F2} sx={arm.ScaleX:F3} shy={ToDeg(arm.ShearY):F3} color={sk.FindSlot("s")!.Color}");
            }
            catch (Exception ex) { check(false, "SKEL32B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL32C Setup alpha=.5
            try
            {
                Run(MixBlend.Setup, 0.5f, out var sk, out var st);
                var arm = sk.FindBone("arm")!;
                bool ok = NearDeg(arm.Rotation, 5f) && Near(arm.X, 12.5f) && Near(arm.Y, 18f) && Near(arm.ScaleX, 1.1f) && Near(arm.ScaleY, 1f) && NearDeg(arm.ShearY, 2.5f)
                    && sk.FindSlot("s")!.Color == new Color(128, 128, 255, 255);
                check(ok, "SKEL32C Setup alpha=.5：S+a*(T−S) → rot 0+10*.5=5°、x 10+5*.5=12.5、y 20−4*.5=18、sx 1+(1.2−1)*.5=1.1、shy 2.5°；色 S+.5*(T−S)=(.5,.5,1,1)→(128,128,255,255)",
                    $"rot={ToDeg(arm.Rotation):F3} x={arm.X:F2} y={arm.Y:F2} sx={arm.ScaleX:F3} shy={ToDeg(arm.ShearY):F3} color={sk.FindSlot("s")!.Color}");
            }
            catch (Exception ex) { check(false, "SKEL32C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL32D First alpha=.5 → 忽略 alpha 直接 T
            try
            {
                Run(MixBlend.First, 0.5f, out var sk, out var st);
                var arm = sk.FindBone("arm")!;
                bool ok = NearDeg(arm.Rotation, 10f) && Near(arm.X, 15f) && Near(arm.Y, 16f) && Near(arm.ScaleX, 1.2f) && Near(arm.ScaleY, 1f) && NearDeg(arm.ShearY, 5f)
                    && sk.FindSlot("s")!.Color == new Color(0, 0, 255, 255);
                check(ok, "SKEL32D First alpha=.5：忽略 alpha 直接写目标 → rot10°、x15、y16、sx1.2、shy5°、色蓝 (0,0,255,255)（与 alpha=1 相同）",
                    $"rot={ToDeg(arm.Rotation):F3} x={arm.X:F2} y={arm.Y:F2} sx={arm.ScaleX:F3} shy={ToDeg(arm.ShearY):F3} color={sk.FindSlot("s")!.Color}");
            }
            catch (Exception ex) { check(false, "SKEL32D 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL32E Replace alpha=0 → P0；离散门 eff=0 不应用（保持 track0：body / setup drawOrder）
            try
            {
                Run(MixBlend.Replace, 0f, out var sk, out var st);
                var arm = sk.FindBone("arm")!;
                bool ok = NearDeg(arm.Rotation, 18f) && Near(arm.X, 10f) && Near(arm.Y, 20f) && Near(arm.ScaleX, 1f) && NearDeg(arm.ShearY, 0f)
                    && sk.FindSlot("s")!.Color == new Color(255, 0, 0, 255) && sk.FindSlot("s")!.AttachmentName == "body"
                    && string.Join(",", sk.DrawOrder.Select(x => x.Name)) == "s,s2";
                check(ok, "SKEL32E Replace alpha=0：数值=P0（rot18°/x10/y20/sx1/shy0/red）；离散门 eff=0 不通过 → 附件保 track0 的 body、drawOrder 保持 setup [s,s2]（C 的 alt/[s2,s] 不生效）",
                    $"rot={ToDeg(arm.Rotation):F3} x={arm.X:F2} color={sk.FindSlot("s")!.Color} att={sk.FindSlot("s")!.AttachmentName} order={string.Join(",", sk.DrawOrder.Select(x => x.Name))}");
            }
            catch (Exception ex) { check(false, "SKEL32E 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL32F Replace alpha=1 → T
            try
            {
                Run(MixBlend.Replace, 1f, out var sk, out var st);
                var arm = sk.FindBone("arm")!;
                bool ok = NearDeg(arm.Rotation, 10f) && Near(arm.X, 15f) && Near(arm.Y, 16f) && Near(arm.ScaleX, 1.2f) && NearDeg(arm.ShearY, 5f)
                    && sk.FindSlot("s")!.Color == new Color(0, 0, 255, 255) && sk.FindSlot("s")!.AttachmentName == "alt"
                    && string.Join(",", sk.DrawOrder.Select(x => x.Name)) == "s2,s";
                check(ok, "SKEL32F Replace alpha=1：完整目标 T（rot10/x15/y16/sx1.2/shy5/蓝/alt/[s2,s]）", $"rot={ToDeg(arm.Rotation):F3} x={arm.X:F2} att={sk.FindSlot("s")!.AttachmentName} order={string.Join(",", sk.DrawOrder.Select(x => x.Name))}");
            }
            catch (Exception ex) { check(false, "SKEL32F 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL32G alpha clamp：2 → 1；NaN → 0
            try
            {
                Run(MixBlend.Replace, 2f, out var sk2, out _);
                Run(MixBlend.Replace, float.NaN, out var skN, out _);
                var a2 = sk2.FindBone("arm")!; var aN = skN.FindBone("arm")!;
                bool ok = NearDeg(a2.Rotation, 10f) && Near(a2.X, 15f) && NearDeg(aN.Rotation, 18f) && Near(aN.X, 10f)
                    && sk2.FindSlot("s")!.AttachmentName == "alt" && skN.FindSlot("s")!.AttachmentName == "body";
                check(ok, "SKEL32G Alpha clamp：Alpha=2 → 视为 1（目标 T rot10/x15/alt）；Alpha=NaN → 视为 0（P0 rot18/x10/body）", $"a2rot={ToDeg(a2.Rotation):F3} aNaNrot={ToDeg(aN.Rotation):F3}");
            }
            catch (Exception ex) { check(false, "SKEL32G 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL32H — inherit 门（仅 eff>0）：inline 模型 anchor/pivot
            try
            {
                const string inhBones = "{\"name\":\"root\"},{\"name\":\"anchor\",\"parent\":\"root\",\"x\":40,\"y\":30,\"rotation\":30,\"scaleX\":1.5,\"scaleY\":0.8},{\"name\":\"pivot\",\"parent\":\"anchor\",\"x\":20,\"y\":0,\"rotation\":10}";
                string inhAnims = "{\"I\":{\"bones\":{\"pivot\":{\"inherit\":[{\"time\":0,\"value\":\"noScale\"}]}}},\"N\":{\"bones\":{\"pivot\":{\"inherit\":[{\"time\":0,\"value\":\"normal\"}]}}}}";
                var dI = SkeletonJsonReader.Parse(FxDoc(inhBones, "{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}", "\"s\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}", inhAnims), "inh.skel", "I");
                var sI = new Skeleton(dI); var stI = new SkeletalAnimationState(dI);
                stI.SetAnimation(0, "I", true);
                var nEntry = stI.SetAnimation(1, "N", true);
                nEntry.Alpha = 0.5f;
                stI.Update(0.1); stI.Apply(sI);
                bool gateOn = sI.FindBone("pivot")!.Inherit == InheritMode.Normal;
                nEntry.Alpha = 0f;
                stI.Apply(sI);
                bool gateOff = sI.FindBone("pivot")!.Inherit == InheritMode.NoScale;
                check(gateOn && gateOff, "SKEL32H Inherit 离散门（eff>0）：track0 I→noScale；track1 N(alpha=.5, eff=.5>0)→normal 生效；alpha=0→eff=0 不应用，保持 noScale",
                    $"on={gateOn} off={gateOff}");
            }
            catch (Exception ex) { check(false, "SKEL32H 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL32I — hero_fx：Alpha=.5 的 Replace → deform 半量、颜色向目标半混
            try
            {
                var d = SkeletonJsonReader.Parse(HeroFxJsonText(), "hero_fx.skel", "Characters/hero_fx");
                var atlas = SkeletonAtlasParser.Parse(HeroFxAtlasText(), "hero_mesh.atlas.skatlas");
                var sk = new Skeleton(d, atlas); var st = new SkeletalAnimationState(d);
                var e = st.SetAnimation(0, "fx", true); e.Alpha = 0.5f;
                st.Update(0.25); st.Apply(sk);
                var off = sk.GetDeformOffsets(0, "body");
                bool dfm = off != null && off.SequenceEqual(new[] { 1f, 0f, 1f, 0f, 0f, 1.5f, 0f, 1.5f });
                bool col = sk.Slots[1].Color == new Color(191, 191, 128, 255) && sk.Slots[2].Color == new Color(191, 191, 128, 223);
                bool inh = sk.FindBone("pivot")!.Inherit == InheritMode.Normal; // .25 → normal, eff>0
                check(dfm && col && inh, "SKEL32I hero_fx Alpha=.5（Replace，t=.25）：deform 目标 [2,0,2,0,0,3,0,3] → P0 0 + .5 → [1,0,1,0,0,1.5,0,1.5]；badge 色 white→(.5,.5,0,1) 半混 → (191,191,128,255)；tag rgb同 + alpha .75：A 1→.875 → 223 → (191,191,128,223)；inherit normal(eff>0) 生效",
                    $"dfm={dfm} off={(off == null ? "null" : string.Join(",", off))} col={sk.Slots[1].Color}/{sk.Slots[2].Color} inh={inh}");
            }
            catch (Exception ex) { check(false, "SKEL32I 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL33 — 交叉淡化：SetAnimation(track,name,loop,mixDuration)；t=0/半程/结束；旧 entry 推进与停止；最短弧；translate/scale；空动画退场。</summary>
        private static void CrossFadeChecks(Action<bool, string, string> check)
        {
            try
            {
                var (sk, st) = MtNew();
                var a = st.SetAnimation(0, "A", true);
                st.Update(0.5); st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                bool at45 = NearDeg(arm.Rotation, 45f);
                var b = st.SetAnimation(0, "B", true, 0.4f);
                bool link = b.MixingFrom == a && Near(b.MixTime, 0f) && Near(b.MixDuration, 0.4f) && Near(a.TrackTime, 0.5, 1e-9) && Near(b.TrackTime, 0d, 1e-9);
                st.Apply(sk);
                bool at0 = NearDeg(arm.Rotation, 45f) && Near(arm.X, 10f) && Near(b.EffectiveAlpha, 0f) && Near(a.EffectiveAlpha, 1f);
                st.Update(0.2); st.Apply(sk);
                bool mid = NearDeg(arm.Rotation, 85.5f) && Near(arm.X, 13f) && Near(b.MixTime, 0.2f, 1e-6f) && Near(a.TrackTime, 0.7, 1e-9) && Near(b.TrackTime, 0.2, 1e-9)
                    && Near(b.EffectiveAlpha, 0.5f) && Near(a.EffectiveAlpha, 0.5f) && b.MixingFrom == a;
                st.Update(0.2); st.Apply(sk);
                bool end = NearDeg(arm.Rotation, 126f) && Near(arm.X, 22f) && b.MixingFrom == null && Near(b.MixTime, 0.4f) && Near(a.TrackTime, 0.9, 1e-9);
                st.Update(0.1); st.Apply(sk);
                bool after = NearDeg(arm.Rotation, 135f) && Near(arm.X, 25f) && Near(a.TrackTime, 0.9, 1e-9) && Near(b.TrackTime, 0.5, 1e-9);
                check(at45 && link && at0 && mid && end && after,
                    "SKEL33A 交叉淡化 A@.5→B（mix=.4）：新 current B、MixingFrom=A、MixTime0；t=0 姿态=A@.5=45°、x10；Update(.2)：A@.7=63°、B@.2=108°、m=.5 → rot 85.5°、x 13、eff A/B=.5；Update(.2)：B@.4=126°、x22、MixingFrom 清空、A 停在 .9；再 Update(.1)：B@.5=135°、x25、A 不再推进",
                    $"at45={at45} link={link} at0={at0} mid={mid} end={end} after={after} rot={ToDeg(arm.Rotation):F3}°");
            }
            catch (Exception ex) { check(false, "SKEL33A 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL33B — 旋转最短弧：170° → −170°（跨 ±180）mid=180
            try
            {
                string wrapAnims = "{\"W1\":{\"bones\":{\"arm\":{\"rotate\":[{\"time\":0,\"value\":170},{\"time\":1,\"value\":170}]}}},\"W2\":{\"bones\":{\"arm\":{\"rotate\":[{\"time\":0,\"value\":-170},{\"time\":1,\"value\":-170}]}}}}";
                var d = SkeletonJsonReader.Parse(FxDoc(MtBones, MtSlots, MtSkin, wrapAnims), "w.skel", "W");
                var sk = new Skeleton(d); var st = new SkeletalAnimationState(d);
                st.SetAnimation(0, "W1", true); st.Update(0.1); st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                bool w1 = NearDeg(arm.Rotation, 170f);
                st.SetAnimation(0, "W2", true, 0.4f); st.Update(0.2); st.Apply(sk);
                float midDeg = ToDeg(RefNorm(arm.Rotation));
                bool mid = MathF.Abs(MathF.Abs(RefNorm(arm.Rotation)) - MathF.PI) < 2e-2f;
                st.Update(0.2); st.Apply(sk);
                bool end = NearDeg(arm.Rotation, -170f);
                check(w1 && mid && end, "SKEL33B 旋转最短弧交叉淡化：W1=170° → W2=−170°（mix .4）mid=.5 → 平均角 180°（走 ±20° 短弧，不是 +340°）；结束=−170°",
                    $"w1={w1} mid={mid} midDeg={midDeg:F3} end={end} endDeg={ToDeg(arm.Rotation):F3}");
            }
            catch (Exception ex) { check(false, "SKEL33B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL33C — scale 交叉淡化：P scaleX 1→2；Q 恒 3；P@.5=1.5 → Q(.4) mid: 3+.5*(1.7−3)=2.35；end 3
            try
            {
                string scAnims = "{\"P\":{\"bones\":{\"arm\":{\"scaleX\":[{\"time\":0,\"value\":1},{\"time\":1,\"value\":2}]}}},\"Q\":{\"bones\":{\"arm\":{\"scaleX\":[{\"time\":0,\"value\":3},{\"time\":1,\"value\":3}]}}}}";
                var d = SkeletonJsonReader.Parse(FxDoc(MtBones, MtSlots, MtSkin, scAnims), "sc.skel", "Sc");
                var sk = new Skeleton(d); var st = new SkeletalAnimationState(d);
                st.SetAnimation(0, "P", true); st.Update(0.5); st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                bool p15 = Near(arm.ScaleX, 1.5f);
                st.SetAnimation(0, "Q", true, 0.4f); st.Update(0.2); st.Apply(sk);
                bool mid = Near(arm.ScaleX, 2.35f, 1e-3f);
                st.Update(0.2); st.Apply(sk);
                bool end = Near(arm.ScaleX, 3f, 1e-4f);
                check(p15 && mid && end, "SKEL33C scale 交叉淡化（P scaleX 1→2，Q 恒 3，mix .4）：P@.5=1.5；mid：P@.7=1.7、Q=3 → 3+.5*(1.7−3)=2.35；end=3",
                    $"p15={p15} mid={mid} sx={arm.ScaleX:F4} end={end}");
            }
            catch (Exception ex) { check(false, "SKEL33C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL33D — 无 current / mix=0 不建立 MixingFrom；旧 entry 在混合结束后不再收事件
            try
            {
                var (sk, st) = MtNew();
                var b0 = st.SetAnimation(0, "B", true, 0.4f);
                bool noOld = b0.MixingFrom == null && Near(b0.MixDuration, 0.4f);
                var (sk2, st2) = MtNew();
                st2.SetAnimation(0, "A", true);
                var b2 = st2.SetAnimation(0, "B", true, 0f);
                bool noMix = b2.MixingFrom == null && Near(b2.MixDuration, 0f);
                check(noOld && noMix, "SKEL33D 交叉淡化边界：轨道无 current 时 SetAnimation(mix=.4) → MixingFrom=null；mix=0 → 不建立 MixingFrom（立即切换）", $"noOld={noOld} noMix={noMix}");
            }
            catch (Exception ex) { check(false, "SKEL33D 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL33E — SetEmptyAnimation(0,.4) 退场到 setup：t0=45、mid=31.5、end=0
            try
            {
                var (sk, st) = MtNew();
                var a = st.SetAnimation(0, "A", true);
                st.Update(0.5); st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                var em = st.SetEmptyAnimation(0, 0.4f);
                bool link = em.IsEmpty && em.MixingFrom == a && Near(em.MixTime, 0f) && Near(em.MixDuration, 0.4f);
                st.Apply(sk);
                bool e0 = NearDeg(arm.Rotation, 45f);
                st.Update(0.2); st.Apply(sk);
                bool eMid = NearDeg(arm.Rotation, 31.5f) && Near(em.MixTime, 0.2f, 1e-6f);
                st.Update(0.2); st.Apply(sk);
                bool eEnd = NearDeg(arm.Rotation, 0f) && em.MixingFrom == null && em.IsComplete;
                st.Update(0.1); st.Apply(sk);
                bool eAfter = NearDeg(arm.Rotation, 0f);
                check(link && e0 && eMid && eEnd && eAfter,
                    "SKEL33E 空动画退场 SetEmptyAnimation(0,.4)（A@.5=45°）：空条目 MixingFrom=A/MixTime0；t0=45°；Update(.2)：A@.7=63° → 63*.5=31.5°；Update(.2)：m=1 → 0°(setup)、IsComplete、MixingFrom 清空；再 Update(.1) 仍 0°",
                    $"link={link} e0={e0} mid={eMid} end={eEnd} after={eAfter}");
            }
            catch (Exception ex) { check(false, "SKEL33E 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL34 — 队列 AddAnimation 的 mixDuration 过渡；AddEmptyAnimation 退场；SetAnimation 清队列；delay 期间不推进混合。</summary>
        private static void QueueMixChecks(Action<bool, string, string> check)
        {
            // SKEL34A — A(once) → D(mix .2)：完成同帧 D 成为 current、MixingFrom=A（末态 90°）；.1 后 49.5°；.2 后 18°；.25 后 22.5°
            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(0, "A", false);
                var d = st.AddAnimation(0, "D", 0f, true, 0.2f);
                st.Update(1.0);
                bool atBoundary = st.GetCurrent(0) == d && d.MixingFrom != null && d.MixingFrom.AnimationName == "A" && Near(d.MixTime, 0f) && Near(d.MixDuration, 0.2f);
                st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                bool pose90 = NearDeg(arm.Rotation, 90f);
                st.Update(0.1); st.Apply(sk);
                bool mid = NearDeg(arm.Rotation, 49.5f) && Near(d.MixTime, 0.1f, 1e-6f);
                st.Update(0.1); st.Apply(sk);
                bool end = NearDeg(arm.Rotation, 18f) && d.MixingFrom == null;
                st.Update(0.05); st.Apply(sk);
                bool after = NearDeg(arm.Rotation, 22.5f);
                check(atBoundary && pose90 && mid && end && after,
                    "SKEL34A 队列 mix：A(once,1s)→AddAnimation(0,D,delay0,loop,mix=.2)。Update(1.0)：current=D、MixingFrom=A、MixTime0；Apply=旧末态 90°；Update(.1)：D@.1=9°、A 停 90°、m=.5 → 9+.5*(90−9)=49.5°；Update(.1)：D@.2=18°、m=1 清 from；Update(.05)：22.5°",
                    $"boundary={atBoundary} pose90={pose90} mid={mid} end={end} after={after} rot={ToDeg(arm.Rotation):F3}°");
            }
            catch (Exception ex) { check(false, "SKEL34A 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL34B — 对照 mix=0：完成帧立即 D@0=0°（P1 行为）；无 from
            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(0, "A", false);
                var d = st.AddAnimation(0, "D", 0f, true, 0f);
                st.Update(1.0); st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                bool ok = st.GetCurrent(0) == d && Near(d.MixDuration, 0f) && d.MixingFrom == null && NearDeg(arm.Rotation, 0f) && Near((float)d.TrackTime, 0f, 1e-6f);
                check(ok, "SKEL34B 队列 mix=0 对照：Update(1.0) 后 current=D、MixingFrom=null、D@0 → 0°（P1 行为不变）", $"rot={ToDeg(arm.Rotation):F3}° from={(d.MixingFrom == null ? "null" : d.MixingFrom.AnimationName)}");
            }
            catch (Exception ex) { check(false, "SKEL34B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL34C — AddEmptyAnimation(0,0,.4)：A 结束后退场 A 末态 90 → 45 → 0
            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(0, "A", false);
                var em = st.AddEmptyAnimation(0, 0f, 0.4f);
                st.Update(1.0); st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                bool e0 = em.IsEmpty && em.MixingFrom != null && NearDeg(arm.Rotation, 90f);
                st.Update(0.2); st.Apply(sk);
                bool eMid = NearDeg(arm.Rotation, 45f);
                st.Update(0.2); st.Apply(sk);
                bool eEnd = NearDeg(arm.Rotation, 0f) && em.MixingFrom == null;
                check(e0 && eMid && eEnd, "SKEL34C AddEmptyAnimation(0, delay0, mix=.4)：A once 结束后空条目 current（MixingFrom=A 末态 90°）→ 90°；Update(.2)：m=.5 → 45°；Update(.2)：0°(setup)、MixingFrom 清空",
                    $"e0={e0} mid={eMid} end={eEnd}");
            }
            catch (Exception ex) { check(false, "SKEL34C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL34D — AddAnimation 对空轨立即成 current；SetAnimation 清空该轨 Next 队列并清全局 Events
            try
            {
                var (sk, st) = MtNew();
                var first = st.AddAnimation(0, "A", 0f, true);
                bool immediate = st.GetCurrent(0) == first && first.MixingFrom == null && st.GetNext(0) == null;
                st.Update(0.4); // A events: eA@0,.25 → 2
                bool hadEvents = st.Events.Count == 2;
                var queued = st.AddAnimation(0, "D", 0f, true);
                bool addKeeps = ReferenceEquals(st.GetNext(0), queued) && st.Events.Count == 2;
                st.SetAnimation(0, "B", true);
                bool setClears = st.GetNext(0) == null && st.Events.Count == 0 && st.GetCurrent(0)!.AnimationName == "B";
                // delay 期间不推进混合
                var (sk2, st2) = MtNew();
                st2.SetAnimation(0, "A", false);
                var dd = st2.AddAnimation(0, "D", 0.1f, true, 0.2f);
                st2.Update(1.0);
                bool delayed = st2.GetCurrent(0) == dd && dd.MixingFrom != null && Near((float)dd.MixTime, 0f) && dd.DelayRemaining > 0.01;
                st2.Apply(sk2);
                var arm2 = sk2.FindBone("arm")!;
                bool dPose = NearDeg(arm2.Rotation, 90f);
                st2.Update(0.05); st2.Apply(sk2);
                bool still = NearDeg(arm2.Rotation, 90f) && Near((float)dd.MixTime, 0f);
                st2.Update(0.05); // delay 耗尽，仍在 D@0（本帧不推进 TrackTime）
                st2.Update(0.1); st2.Apply(sk2);
                bool afterDelay = NearDeg(arm2.Rotation, 49.5f);
                check(immediate && hadEvents && addKeeps && setClears && delayed && dPose && still && afterDelay,
                    "SKEL34D 队列语义：空轨 AddAnimation 立即 current；AddAnimation 不清 Events；SetAnimation 清 Next 队列 + Events；delay=.1 的 AddAnimation：完成帧 current=D/MixingFrom=A/MixTime=0、Apply=90°；delay 期间不推进混合（Update .05 → 仍 90°、MixTime0）；delay 后 Update(.1) → m=.5 → 49.5°",
                    $"immediate={immediate} addKeeps={addKeeps} setClears={setClears} delayed={delayed} pose={dPose} still={still} after={afterDelay}");
            }
            catch (Exception ex) { check(false, "SKEL34D 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL35 — 四阈值：Event（>=）、Attachment/AlphaAttachment（> max）、DrawOrder（>）；±ε 与 mixingFrom 侧。</summary>
        private static void ThresholdChecks(Action<bool, string, string> check)
        {
            // SKEL35A — EventThreshold：alpha=.5，thr=.5 全发；.5001 不发；.4 全发（loop=false, Update(1.05)）
            try
            {
                int Count(double thr)
                {
                    var (sk, st) = MtNew();
                    var e = st.SetAnimation(0, "A", false);
                    e.Alpha = 0.5f; e.EventThreshold = (float)thr;
                    st.Update(1.05);
                    return st.Events.Count;
                }
                int c50 = Count(0.5), c501 = Count(0.5001), c4 = Count(0.4);
                check(c50 == 5 && c501 == 0 && c4 == 5, "SKEL35A EventThreshold（A once，Alpha=.5）：thr=.5 → eff==thr → 5 条全发；thr=.5001 → 0 条；thr=.4 → 5 条（>= 语义）", $"counts: .5→{c50} .5001→{c501} .4→{c4}");
            }
            catch (Exception ex) { check(false, "SKEL35A 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL35B — 交叉淡化中 event：B.EventThreshold=.5（m=.5 发 eB@.2），旧 A 的 eA@.5 也发（各自阈值）
            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(0, "A", true);
                st.Update(0.3);
                int pre = st.Events.Count;
                var b = st.SetAnimation(0, "B", true, 0.4f); b.EventThreshold = 0.5f;
                st.Update(0.2);
                var names = st.Events.ToArray().Select(e => e.Name).ToArray();
                bool atHalf = pre == 2 && names.Length == 2 && names[0] == "eA" && names[1] == "eB" && Near((float)st.Events[0].Time, 0.5f, 1e-5f) && Near((float)st.Events[1].Time, 0.2f, 1e-5f);
                st.Events.Clear();
                st.Update(0.2);
                bool mid2 = st.Events.Count == 0; // A .5→.7 无 eA；B .2→.4 无 eB
                st.Update(0.4);
                bool late = st.Events.Count == 1 && st.Events[0].Name == "eB" && Near((float)st.Events[0].Time, 0.8f, 1e-5f);
                check(atHalf && mid2 && late, "SKEL35B 交叉淡化事件阈值：A→B(mix .4)；B.EventThreshold=.5。Update(.2)：m=.5 → B eB@.2（eff=.5≥.5）发；旧 A eA@.5（eff=.5）也发（顺序先旧后 current → [eA@.5,eB@.2]）；Update(.2)：无；Update(.4)：eB@.8（eff=1）发",
                    $"atHalf={atHalf} names={string.Join(",", names)} mid2={mid2} late={late}");
            }
            catch (Exception ex) { check(false, "SKEL35B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL35C — 同上阈值 .5001：eB@.2 被抑制；再验证旧 A 阈值 .5001 时 eA@.5 也被抑制
            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(0, "A", true);
                st.Update(0.3);
                var b = st.SetAnimation(0, "B", true, 0.4f); b.EventThreshold = 0.5001f;
                st.Update(0.2);
                var names = st.Events.ToArray().Select(e => e.Name).ToArray();
                bool suppressNew = names.Length == 1 && names[0] == "eA";
                st.Events.Clear();
                st.Update(0.2); // m=1 → 旧链丢；无事件
                st.Update(0.4);
                bool laterB = st.Events.Count == 1 && st.Events[0].Name == "eB";
                // 旧 A 阈值 .5001
                var (sk2, st2) = MtNew();
                var a2 = st2.SetAnimation(0, "A", true);
                st2.Update(0.3);
                a2.EventThreshold = 0.5001f;
                st2.SetAnimation(0, "B", true, 0.4f);
                st2.Update(0.2);
                var n2 = st2.Events.ToArray().Select(e => e.Name).ToArray();
                bool suppressOld = n2.Length == 1 && n2[0] == "eB";
                check(suppressNew && laterB && suppressOld,
                    "SKEL35C 阈值 .5001 抑制：B.EventThreshold=.5001 → m=.5 的 eB@.2 被抑制（仅 eA），之后 B eff=1 时 eB@.8 发；旧 A.EventThreshold=.5001 → m=.5 时 eA@.5 被抑制（仅 eB）——mixingFrom 各自阈值",
                    $"new={string.Join(",", names)} later={laterB} old={string.Join(",", n2)}");
            }
            catch (Exception ex) { check(false, "SKEL35C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL35D — AttachmentThreshold / AlphaAttachmentThreshold：track0 A(att body) + track1 C(att alt)，C.Alpha=.5
            try
            {
                string AttAt(string mode, float thr)
                {
                    var (sk, st) = MtNew();
                    st.SetAnimation(0, "A", true);
                    var c = st.SetAnimation(1, "C", true);
                    c.Alpha = 0.5f;
                    if (mode == "att") c.AttachmentThreshold = thr;
                    else if (mode == "alpha") c.AlphaAttachmentThreshold = thr;
                    else if (mode == "max") { c.AttachmentThreshold = 0.4f; c.AlphaAttachmentThreshold = 0.5f; }
                    st.Update(0.2); st.Apply(sk);
                    return sk.FindSlot("s")!.AttachmentName ?? "<null>";
                }
                string d1 = AttAt("att", 0.5f), d2 = AttAt("att", 0.49f), d3 = AttAt("alpha", 0.5f), d4 = AttAt("alpha", 0.49f), d5 = AttAt("max", 0f);
                bool ok = d1 == "body" && d2 == "alt" && d3 == "body" && d4 == "alt" && d5 == "body";
                check(ok, "SKEL35D AttachmentThreshold/AlphaAttachmentThreshold（C.Alpha=.5，track0 A=body；C=alt）：AttachmentThreshold=.5 → eff==thr 不应用（> 语义）→ body；=.49 → alt；AlphaAttachmentThreshold=.5 → body；=.49 → alt；max(.4,.5)=.5 → 相等抑制 → body",
                    $"att.5={d1} att.49={d2} alpha.5={d3} alpha.49={d4} max={d5}");
            }
            catch (Exception ex) { check(false, "SKEL35D 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL35E — DrawOrderThreshold：C.Alpha=.5；.5 抑制（setup [s,s2]）/.49 应用 [s2,s]
            try
            {
                string OrderAt(float thr, float alpha)
                {
                    var (sk, st) = MtNew();
                    st.SetAnimation(0, "A", true);
                    var c = st.SetAnimation(1, "C", true);
                    c.Alpha = alpha; c.DrawOrderThreshold = thr;
                    st.Update(0.2); st.Apply(sk);
                    return string.Join(",", sk.DrawOrder.Select(x => x.Name));
                }
                string o1 = OrderAt(0.5f, 0.5f), o2 = OrderAt(0.49f, 0.5f), o3 = OrderAt(0.5f, 0.4f);
                bool ok = o1 == "s,s2" && o2 == "s2,s" && o3 == "s,s2";
                check(ok, "SKEL35E DrawOrderThreshold：C.Alpha=.5，thr=.5 → 相等抑制 → setup [s,s2]；thr=.49 → [s2,s]；alpha=.4 thr=.5 → 抑制 [s,s2]（> 语义）", $"o1={o1} o2={o2} o3={o3}");
            }
            catch (Exception ex) { check(false, "SKEL35E 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL36 — 多轨事件顺序/跨循环、Seek、ClearTrack/ClearTracks、无 current、SetAnimation 清 Events。</summary>
        private static void MultiEventSeekClearChecks(Action<bool, string, string> check)
        {
            // SKEL36A — 多轨事件顺序：track0 A + track1 D；Update(.4) → [eA@0, eA@.25, eD@.3]（track 升序，同轨按时间）
            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(0, "A", true);
                st.SetAnimation(1, "D", true);
                st.Update(0.4);
                var evs = st.Events.ToArray();
                bool ok = evs.Length == 3 && evs[0].Name == "eA" && evs[1].Name == "eA" && evs[2].Name == "eD"
                    && Near((float)evs[0].Time, 0f, 1e-6f) && Near((float)evs[1].Time, 0.25f, 1e-5f) && Near((float)evs[2].Time, 0.3f, 1e-5f);
                check(ok, "SKEL36A 多轨事件入队顺序：track0 A(loop)+track1 D(loop)，Update(.4) → 3 条且顺序 [eA@0, eA@.25, eD@.3]（track 升序；同轨按时间）",
                    $"evs=[{string.Join(",", evs.Select(e => e.Name + "@" + e.Time.ToString("0.###")))}]");
            }
            catch (Exception ex) { check(false, "SKEL36A 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL36B — 跨循环：A loop Update(1.3) → 6 条（第一圈 5 + 第二圈 eA@.25）；track0+track1 合计 9 且 track1 的 3 条在后
            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(0, "A", true);
                st.Update(1.3);
                var evs = st.Events.ToArray();
                bool solo = evs.Length == 7 && evs.All(e => e.Name == "eA")
                    && evs.Count(e => Near((float)e.Time, 0f, 1e-6f)) == 2 && evs.Count(e => Near((float)e.Time, 0.25f, 1e-5f)) == 2
                    && evs.Count(e => Near((float)e.Time, 0.5f, 1e-5f)) == 1 && evs.Count(e => Near((float)e.Time, 0.75f, 1e-5f)) == 1 && evs.Count(e => Near((float)e.Time, 1.0f, 1e-5f)) == 1;
                var (sk2, st2) = MtNew();
                st2.SetAnimation(0, "A", true);
                st2.SetAnimation(1, "D", true);
                st2.Update(1.3);
                var e2 = st2.Events.ToArray();
                bool multi = e2.Length == 10 && e2.Take(7).All(e => e.Name == "eA") && e2.Skip(7).All(e => e.Name == "eD")
                    && e2.Skip(7).Count(e => Near((float)e.Time, 0.3f, 1e-5f)) == 3;
                check(solo && multi, "SKEL36B 跨循环+多轨（P1 循环语义）：A(loop) Update(1.3) → 7 条（第一圈 5 条 + 回绕后再发 t=0 与 .25 → t0×2,.25×2,.5,.75,1.0）；track0 A + track1 D(loop,.4)：共 10 条 = A 7 条在前 + D 3 条(eD@.3) 在后（1.3 内 D 走 3 圈余 .1）",
                    $"solo={solo} soloCount={evs.Length} multi={multi} count={e2.Length} names=[{string.Join(",", e2.Select(e => e.Name))}]");
            }
            catch (Exception ex) { check(false, "SKEL36B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL36C — Seek(track,time)：强制结束混合（MixTime=MixDuration, MixingFrom=null）+ 清 Events；不补历史；once 夹取/loop 保留
            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(0, "A", true);
                st.Update(0.5); st.Apply(sk);
                var b = st.SetAnimation(0, "B", true, 0.4f);
                st.Update(0.2);
                bool pre = st.Events.Count > 0; // eA@.5 or others
                st.Seek(0, 0.5);
                var arm = sk.FindBone("arm")!;
                bool state = Near((float)b.TrackTime, 0.5f, 1e-6f) && b.MixingFrom == null && Near(b.MixTime, 0.4f, 1e-6f) && st.Events.Count == 0;
                st.Apply(sk);
                bool pose = NearDeg(arm.Rotation, 135f) && Near(arm.X, 25f);
                bool seekClearsEvents = st.Events.Count == 0;
                check(pre && state && pose && seekClearsEvents, "SKEL36C Seek(0,.5) 于 A→B 混合中：TrackTime=.5、MixingFrom=null、MixTime=0.4（强制结束混合）、Events 清空；Apply → B@.5=135°、x25；不补历史事件",
                    $"pre={pre} state={state} pose={pose}");
            }
            catch (Exception ex) { check(false, "SKEL36C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL36D — Seek once 夹取 / loop 取模 / 负夹 0 / NaN no-op / 空轨 no-op / 非法 track throw
            try
            {
                var (sk, st) = MtNew();
                bool emptyNoop = true; st.Seek(0, 0.5); // no current, 不抛
                var a = st.SetAnimation(0, "A", false);
                st.Seek(0, 5.0);
                bool clampOnce = Near((float)a.TrackTime, 1f, 1e-9f) && a.IsComplete;
                st.Seek(0, -3.0);
                bool clampNeg = Near((float)a.TrackTime, 0f, 1e-9f) && !a.IsComplete;
                st.Seek(0, double.NaN);
                bool nanNoop = Near((float)a.TrackTime, 0f, 1e-9f);
                bool threw = false; try { st.Seek(16, 0.5); } catch (ArgumentOutOfRangeException) { threw = true; }
                var (sk2, st2) = MtNew();
                var a2 = st2.SetAnimation(0, "A", true);
                st2.Seek(0, 2.5);
                bool loopKeep = Near((float)a2.TrackTime, 2.5f, 1e-9f) && Near((float)a2.LocalTime, 0.5f, 1e-9f);
                st2.Apply(sk2);
                bool loopPose = NearDeg(sk2.FindBone("arm")!.Rotation, 45f);
                check(emptyNoop && clampOnce && clampNeg && nanNoop && threw && loopKeep && loopPose,
                    "SKEL36D Seek 语义：空轨 no-op 不抛；once Seek(5)→TrackTime=1、IsComplete；Seek(−3)→0；NaN→no-op；track 16 → ArgumentOutOfRangeException；loop Seek(2.5)→TrackTime=2.5、LocalTime=.5 → Apply=45°",
                    $"once={clampOnce}/{clampNeg} nan={nanNoop} threw={threw} loop={loopKeep}/{loopPose}");
            }
            catch (Exception ex) { check(false, "SKEL36D 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL36E — ClearTrack(1)：只清 track1 + 全局 Events；track0 保留；Apply → 仅 track0
            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(0, "A", true);
                st.SetAnimation(1, "C", true);
                st.Update(0.2);
                bool had = st.Events.Count > 0;
                st.ClearTrack(1);
                bool cleared = st.GetCurrent(1) == null && st.GetNext(1) == null && st.GetCurrent(0) != null && st.Events.Count == 0;
                st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                bool only0 = NearDeg(arm.Rotation, 18f) && Near(arm.X, 10f) && Near(arm.Y, 20f) && Near(arm.ScaleX, 1f) && NearDeg(arm.ShearY, 0f)
                    && sk.FindSlot("s")!.AttachmentName == "body" && sk.FindSlot("s")!.Color == new Color(255, 0, 0, 255) && string.Join(",", sk.DrawOrder.Select(x => x.Name)) == "s,s2";
                // ClearTrack(0) 后 track1 保留
                var (sk2, st2) = MtNew();
                st2.SetAnimation(0, "A", true);
                st2.SetAnimation(1, "C", true);
                st2.Update(0.2);
                st2.ClearTrack(0);
                bool keep1 = st2.GetCurrent(0) == null && st2.GetCurrent(1) != null;
                sk2.SetToSetupPose();
                st2.Apply(sk2);
                var arm2 = sk2.FindBone("arm")!;
                bool only1 = NearDeg(arm2.Rotation, 10f) && Near(arm2.X, 15f) && Near(arm2.Y, 16f) && Near(arm2.ScaleX, 1.2f) && NearDeg(arm2.ShearY, 5f)
                    && sk2.FindSlot("s")!.AttachmentName == "alt" && string.Join(",", sk2.DrawOrder.Select(x => x.Name)) == "s2,s";
                check(had && cleared && only0 && keep1 && only1,
                    "SKEL36E ClearTrack(track)：track0 A + track1 C；ClearTrack(1) → 只清 track1（current/next）+ 清全局 Events，track0 保留；Apply → 仅 track0（rot18/x10/y20/sx1/red/body/setup order）。ClearTrack(0) → track1 保留；Apply → 仅 track1（rot10/x15/y16/sx1.2/shy5/alt/[s2,s]）",
                    $"had={had} cleared={cleared} only0={only0} keep1={keep1} only1={only1}");
            }
            catch (Exception ex) { check(false, "SKEL36E 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL36F — ClearTracks 清全部 + Events；无 current Apply=setup；SetAnimation 清 Events / AddAnimation 不清
            try
            {
                var (sk, st) = MtNew();
                st.SetAnimation(0, "A", true);
                st.SetAnimation(1, "C", true);
                st.Update(0.2);
                st.ClearTracks();
                bool allClear = st.GetCurrent(0) == null && st.GetCurrent(1) == null && st.GetCurrent(5) == null && st.Events.Count == 0 && st.Current == null && st.Next == null;
                int pv0 = sk.PoseVersion;
                st.Apply(sk);
                var arm = sk.FindBone("arm")!;
                bool setup = NearDeg(arm.Rotation, 0f) && Near(arm.X, 10f) && Near(arm.Y, 20f) && Near(arm.ScaleX, 1f) && Near(arm.ScaleY, 1f) && NearDeg(arm.ShearY, 0f)
                    && sk.FindSlot("s")!.AttachmentName == "body" && sk.FindSlot("s")!.Color == Color.White && string.Join(",", sk.DrawOrder.Select(x => x.Name)) == "s,s2";
                st.Update(0.3); // no current → no events, no throw
                bool noThrow = st.Events.Count == 0;

                var (sk2, st2) = MtNew();
                st2.SetAnimation(0, "A", true);
                st2.Update(0.3);
                int before = st2.Events.Count; // eA@0,.25 → 2
                st2.AddAnimation(0, "D", 0f, true);
                bool addKeeps = st2.Events.Count == before;
                st2.SetAnimation(0, "B", true);
                bool setClears = st2.Events.Count == 0;
                check(allClear && setup && noThrow && addKeeps && setClears,
                    "SKEL36F ClearTracks：清全部轨 + Events；Apply → setup（rot0/x10/y20/sx1/sy1/shy0/白/body/[s,s2]）；Update 无 current 不抛无事件；AddAnimation 不清 Events（仍 2）；SetAnimation 清 Events（0）",
                    $"allClear={allClear} setup={setup} noThrow={noThrow} addKeeps={addKeeps} setClears={setClears}");
            }
            catch (Exception ex) { check(false, "SKEL36F 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        // ===== P2-C2 PathAttachment + Path 约束 / PathSolver（SKEL37+） =====

        private static string HeroPathJsonText() => File.ReadAllText(FixturePath("hero_path.skel"));
        private static Skeleton PathSk(string json) => new Skeleton(SkeletonJsonReader.Parse(json, "hero_path.skel", "Characters/hero_path"));
        private static bool NearPathBone(Bone b, float x, float y, float rotDeg, float sx = 1f)
            => Near(b.X, x, 0.05f) && Near(b.Y, y, 0.05f) && NearDeg(b.Rotation, rotDeg, 0.02f) && Near(b.ScaleX, sx, 2e-3f) && Near(b.ScaleY, 1f, 2e-3f)
               && NearV(b.WorldPosition, new Vector2(x, y), 0.05f) && NearDeg(WorldAngle(b), rotDeg, 0.02f);

        /// <summary>SKEL37 — hero_path 解析、PathAttachment/Slot.Path/世界控制点、PathSolver 弧长/采样表、base 求解/幂等/setup 恢复/不渲染。</summary>
        private static void PathBaseChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroPathJsonText(), "hero_path.skel", "Characters/hero_path");
            var pc = data.Constraints[0] as PathConstraintData;
            bool parse = data.Bones.Count == 4 && data.Slots.Count == 2 && data.ConstraintCount == 1 && data.Animations.Count == 0
                && data.RequiredAtlasRegions.Count == 0
                && data.SortedConstraints.Count == 1 && data.SortedConstraints[0].Name == "path_main"
                && pc != null && pc.Name == "path_main" && pc.Type == ConstraintType.Path && pc.Order == 0 && pc.DataIndex == 0
                && pc.BoneNames.SequenceEqual(new[] { "b0", "b1", "b2" }) && pc.BoneIndices.SequenceEqual(new[] { 1, 2, 3 })
                && pc.TargetSlotName == "track" && pc.TargetSlotIndex == 0
                && pc.PositionMode == PathPositionMode.Percent && pc.SpacingMode == PathSpacingMode.Length && pc.RotateMode == PathRotateMode.Tangent
                && Near(pc.Rotation, 0f) && Near(pc.Position, 0f) && Near(pc.Spacing, 24f) && Near(pc.RotateMix, 1f) && Near(pc.TranslateMix, 1f)
                && data.TryGetConstraint("path_main", out ConstraintData cd) && ReferenceEquals(cd, pc);
            bool att = data.TryGetAttachmentData("track", "track", out var t0) && t0 is PathAttachmentData pad && !pad.Closed && !pad.ConstantSpeed
                && pad.ControlPointCount == 7 && pad.SegmentCount == 2 && pad.Vertices.Count == 7 && NearV(pad.Vertices[0], new Vector2(0f, 0f), 1e-5f)
                && NearV(pad.Vertices[6], new Vector2(140f, 40f), 1e-5f) && pad.Color == Color.White
                && data.TryGetAttachmentData("track_closed", "track_closed", out var c0) && c0 is PathAttachmentData cad && cad.Closed && !cad.ConstantSpeed
                && cad.ControlPointCount == 7 && cad.SegmentCount == 2 && NearV(cad.Vertices[0], new Vector2(0f, 0f), 1e-5f) && NearV(cad.Vertices[6], new Vector2(0f, 0f), 1e-5f)
                && !data.TryGetAttachment("track", "track", out RegionAttachmentData _);
            var sk = new Skeleton(data);
            var slot = sk.FindSlot("track")!; var cslot = sk.FindSlot("track_closed")!;
            var pa = slot.Path; var pca = cslot.Path;
            bool runtime = sk.Constraints.Count == 1 && sk.Constraints[0] is PathConstraintInstance pci && ReferenceEquals(pci.Data, pc)
                && pci.Bones.Count == 3 && pci.Bones[0].Data.Name == "b0" && pci.Bones[2].Data.Name == "b2" && pci.Target.Name == "track"
                && pa != null && slot.CurrentAttachment == pa && slot.Attachment == null && slot.Mesh == null && pa.Closed == false && pa.ControlPointCount == 7 && pa.SegmentCount == 2
                && pca != null && pca.Closed;
            check(parse && att && runtime, "SKEL37A hero_path 解析：bones4/slots2/constraints1；path_main（Path，order0，bones b0,b1,b2，target track，percent/length/tangent，position0/spacing24，mixes1）；track=open 7点(2段)、track_closed=closed 7点(末==首)；AttachmentCount=2 全 path；RequiredAtlasRegions=[]；Slot.Path/CurrentAttachment；Slot.Attachment/Mesh=null；PathConstraintInstance",
                $"parse={parse} att={att} runtime={runtime} req={data.RequiredAtlasRegions.Count}");

            // SKEL37B — PathSolver 弧长/采样表（open + closed）
            try
            {
                bool len = Near(PathSolver.ComputeLength(pa!, slot), 177.561398f, 0.05f) && Near(PathSolver.ComputeLength(pca!, cslot), 219.437434f, 0.05f)
                    && PathSolver.SubdivisionsPerSegment == 16;
                var openSamples = new (float s, float x, float y, float ang)[] {
                    (0f, 0f, 0f, 63.4349f), (24f, 14.1566f, 19.2695f, 42.1567f), (48f, 35.3713f, 29.6818f, 7.8457f), (64f, 51.1634f, 28.1279f, -18.7859f),
                    (96f, 75.3463f, 8.0746f, -56.4327f), (105.284367f, 80f, 0f, 18.4349f), (120f, 92.9984f, 6.7761f, 33.2012f), (140f, 109.2188f, 18.4832f, 37.0029f),
                    (160f, 125.3157f, 30.3595f, 35.2205f), (177.561398f, 140f, 40f, 30.9638f) };
                var closedSamples = new (float s, float x, float y, float ang)[] {
                    (0f, 0f, 0f, -90f), (24f, 14.7546f, -17.1758f, -23.0171f), (48f, 38.1347f, -22.2656f, -3.9334f), (109.718717f, 90f, 0f, 90f),
                    (201.477798f, 9.36f, 14.4f, -147.9946f), (225.477798f, 1.2711f, -5.8807f, -65.4791f), (249.477798f, 20.4579f, -19.2133f, -16.6143f),
                    (219.437434f, 0f, 0f, -90f) };
                bool okOpen = true, okClosed = true; string det = "";
                foreach (var sp in openSamples)
                {
                    var p = PathSolver.SamplePoint(pa!, slot, sp.s); var t = PathSolver.SampleTangent(pa!, slot, sp.s); var a = PathSolver.SampleAngle(pa!, slot, sp.s);
                    PathSolver.Sample(pa!, slot, sp.s, out var p2, out var t2);
                    bool m = NearV(p, new Vector2(sp.x, sp.y), 0.06f) && NearDeg(a, sp.ang, 0.02f) && Near(t.Length(), 1f, 2e-3f)
                        && NearV(p2, p, 1e-4f) && NearV(t2, t, 1e-4f) && Near(MathF.Atan2(t.Y, t.X), a, 1e-4f);
                    okOpen &= m; if (!m) det += $"open s={sp.s}: P=({p.X:F3},{p.Y:F3}) ang={ToDeg(a):F3}° (exp {sp.ang}) ";
                }
                foreach (var sp in closedSamples)
                {
                    var p = PathSolver.SamplePoint(pca!, cslot, sp.s); var a = PathSolver.SampleAngle(pca!, cslot, sp.s);
                    bool m = NearV(p, new Vector2(sp.x, sp.y), 0.06f) && NearDeg(a, sp.ang, 0.02f);
                    okClosed &= m; if (!m) det += $"closed s={sp.s}: P=({p.X:F3},{p.Y:F3}) ang={ToDeg(a):F3}° (exp {sp.ang}) ";
                }
                check(len && okOpen && okClosed, "SKEL37B PathSolver：ComputeLength open=177.561398 / closed=219.437434（K=16, SubdivisionsPerSegment=16）；采样表 10 个 open 点（含 s=105.284367 段边界取段1切线 18.4349°、s=177.56 端点 30.9638°）与 8 个 closed 点（含 wrap s=225.477798→6.040364、s=249.477798→30.040364、s=L→0/−90°）；SamplePoint/SampleTangent/SampleAngle/Sample 一致",
                    $"len={len} open={okOpen} closed={okClosed} {det}");

                // 世界控制点 + ComputeWorldVertices + 不渲染
                var wv = pa!.WorldVertices(slot); var cv = new Vector2[7]; bool cw = sk.ComputeWorldVertices(0, cv);
                bool world = wv.Length == 7 && NearV(wv[3], new Vector2(80f, 0f), 1e-5f) && NearV(wv[6], new Vector2(140f, 40f), 1e-5f)
                    && cw && NearV(cv[6], wv[6], 1e-5f) && NearV(cv[0], new Vector2(0f, 0f), 1e-5f);
                var atlas = SkeletonAtlasParser.Parse(HeroAtlasText(), "hero.atlas.skatlas");
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                bool noRender = input.DrawItemCount == 0 && input.MeshItemCount == 0 && fb.VertexCount == 0 && fb.IndexCount == 0 && fb.SegmentCount == 0;
                check(world && noRender, "SKEL37C Path 世界控制点/不渲染：PathAttachment.WorldVertices 7 点（(80,0)/(140,40)，slot.bone=root identity）；Skeleton.ComputeWorldVertices(path slot)=true 同值；builder 跳过 path → DrawItemCount=0、0 顶点/索引/段", $"world={world} noRender={noRender}");
            }
            catch (Exception ex) { check(false, "SKEL37B/C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL37D — base 求解 s=[0,24,48]；幂等/PoseVersion；SetToSetupPose 回 setup 再解
            try
            {
                var skD = PathSk(HeroPathJsonText());
                var b0 = skD.FindBone("b0")!; var b1 = skD.FindBone("b1")!; var b2 = skD.FindBone("b2")!;
                bool baseOk = NearPathBone(b0, 0f, 0f, 63.4349f) && NearPathBone(b1, 14.1566f, 19.2695f, 42.1567f) && NearPathBone(b2, 35.3713f, 29.6818f, 7.8457f)
                    && skD.PoseVersion == 1;
                skD.UpdateWorldTransform();
                bool idem = NearPathBone(b0, 0f, 0f, 63.4349f) && NearPathBone(b1, 14.1566f, 19.2695f, 42.1567f) && NearPathBone(b2, 35.3713f, 29.6818f, 7.8457f)
                    && skD.PoseVersion == 2;
                skD.UpdateWorldTransform();
                bool idem2 = NearPathBone(b2, 35.3713f, 29.6818f, 7.8457f) && skD.PoseVersion == 3;
                skD.SetToSetupPose();
                bool rawSetup = Near(b0.X, 0f) && Near(b0.Y, 0f) && Near(b0.Rotation, 0f) && Near(b1.Rotation, 0f) && Near(b2.Rotation, 0f) && Near(b1.ScaleX, 1f);
                skD.UpdateWorldTransform();
                bool again = NearPathBone(b0, 0f, 0f, 63.4349f) && NearPathBone(b1, 14.1566f, 19.2695f, 42.1567f) && NearPathBone(b2, 35.3713f, 29.6818f, 7.8457f);
                check(baseOk && idem && idem2 && rawSetup && again,
                    "SKEL37D hero_path base：s=[0,24,48] → b0=(0,0)/63.4349°、b1=(14.1566,19.2695)/42.1567°、b2=(35.3713,29.6818)/7.8457°（local=world，sx=sy=1）；两次 UpdateWorldTransform 幂等、PoseVersion 1→2→3；SetToSetupPose 骨回 (0,0)/0°；再 Update 回 base",
                    $"base={baseOk} idem={idem}/{idem2} setup={rawSetup} again={again}");
            }
            catch (Exception ex) { check(false, "SKEL37D 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL38 — Path 变体：positionMode fixed/percent、constantSpeed、4 spacingMode、3 rotateMode、rotateMix/translateMix、closed wrap。</summary>
        private static void PathVariantChecks(Action<bool, string, string> check)
        {
            string P(string a, string b) => HeroPathJsonText().Replace(a, b);
            string csInsert = " \"constantSpeed\": true,";
            string CsJson() { var j = HeroPathJsonText(); int i = j.IndexOf("\"type\": \"path\",", StringComparison.Ordinal); return j.Insert(i + "\"type\": \"path\",".Length, csInsert); }
            void Var(string id, string json, (float x, float y, float rot)[] exp, string what, float sx0 = 1f, float sx1 = 1f, float sx2 = 1f)
            {
                try
                {
                    var sk = PathSk(json); var b0 = sk.FindBone("b0")!; var b1 = sk.FindBone("b1")!; var b2 = sk.FindBone("b2")!;
                    bool ok = NearPathBone(b0, exp[0].x, exp[0].y, exp[0].rot, sx0) && NearPathBone(b1, exp[1].x, exp[1].y, exp[1].rot, sx1) && NearPathBone(b2, exp[2].x, exp[2].y, exp[2].rot, sx2);
                    check(ok, "SKEL38 " + id + " " + what,
                        $"b0=({b0.X:F3},{b0.Y:F3})/{ToDeg(b0.Rotation):F3}° sx{b0.ScaleX:F4} b1=({b1.X:F3},{b1.Y:F3})/{ToDeg(b1.Rotation):F3}° sx{b1.ScaleX:F4} b2=({b2.X:F3},{b2.Y:F3})/{ToDeg(b2.Rotation):F3}° sx{b2.ScaleX:F4}");
                }
                catch (Exception ex) { check(false, "SKEL38 " + id + " 异常", ex.GetType().Name + ": " + ex.Message); }
            }
            Var("A", P("\"positionMode\": \"percent\"", "\"positionMode\": \"fixed\"").Replace("\"rotation\": 0, \"position\": 0, \"spacing\": 24", "\"rotation\": 0, \"position\": 10, \"spacing\": 24"),
                new[] { (5.0611f, 8.6816f, 55.8252f), (22.2237f, 25.1456f, 29.55f), (45.3401f, 29.5762f, -9.047f) }, "positionMode=fixed position=10 → s=[10,34,58]");
            Var("B", P("\"rotation\": 0, \"position\": 0, \"spacing\": 24", "\"rotation\": 0, \"position\": 0.25, \"spacing\": 24"),
                new[] { (40f, 30f, 0f), (62.2732f, 22.2071f, -36.6485f), (77.7691f, 4.1558f, -60.0574f) }, "percent position=.25 cs=false → s0=52.642183（Bezier 参数→弧长插值）");
            Var("C", CsJson().Replace("\"rotation\": 0, \"position\": 0, \"spacing\": 24", "\"rotation\": 0, \"position\": 0.25, \"spacing\": 24"),
                new[] { (31.8369f, 29.0055f, 13.7921f), (55.2104f, 26.4814f, -25.4174f), (73.2553f, 11.0491f, -53.316f) }, "constantSpeed=true percent .25 → s0=44.39035（p*L）");
            Var("D", P("\"spacingMode\": \"length\"", "\"spacingMode\": \"fixed\""),
                new[] { (0f, 0f, 63.4349f), (46.503f, 29.3706f, -11.0062f), (91.6356f, 5.8975f, 32.3953f) }, "spacingMode=fixed → s=[0,L/3,2L/3]=[0,59.187133,118.374266]（忽略 spacing）");
            Var("E", P("\"spacingMode\": \"length\"", "\"spacingMode\": \"percent\"").Replace("\"spacing\": 24", "\"spacing\": 0.2"),
                new[] { (0f, 0f, 63.4349f), (23.5332f, 25.8567f, 27.4483f), (57.5532f, 25.2711f, -29.1931f) }, "spacingMode=percent spacing=.2 → s=[0,.2L,.4L]=[0,35.51228,71.024559]");
            Var("F", P("\"spacingMode\": \"length\"", "\"spacingMode\": \"proportional\"").Replace("\"spacing\": 24", "\"spacing\": 1.0"),
                new[] { (0f, 0f, 63.4349f), (11.3093f, 16.4862f, 46.4786f), (27.6447f, 27.6994f, 20.7524f) }, "spacingMode=proportional spacing=1 → s=[0,20,40]（len_k=20）");
            Var("G", P("\"rotateMode\": \"tangent\"", "\"rotateMode\": \"chain\""),
                new[] { (0f, 0f, 53.6966f), (14.1566f, 19.2695f, 26.1422f), (35.3713f, 29.6818f, 7.8457f) }, "rotateMode=chain → b0=angle(P1−P0)=53.6966°、b1=26.1422°、b2=tangent 7.8457°");
            Var("H", P("\"rotateMode\": \"tangent\"", "\"rotateMode\": \"chainScale\""),
                new[] { (0f, 0f, 53.6966f), (14.1566f, 19.2695f, 26.1422f), (35.3713f, 29.6818f, 7.8457f) }, "rotateMode=chainScale → 角度同 chain；b0.sx=1.195534、b1.sx=1.181613、b2.sx=1", 1.195534f, 1.181613f, 1f);
            Var("I", P("\"rotateMix\": 1, \"translateMix\": 1", "\"rotateMix\": 0, \"translateMix\": 1"),
                new[] { (0f, 0f, 0f), (14.1566f, 19.2695f, 0f), (35.3713f, 29.6818f, 0f) }, "rotateMix=0 → 只平移：pos=P、rot=0");
            Var("J", P("\"rotateMix\": 1, \"translateMix\": 1", "\"rotateMix\": 1, \"translateMix\": 0"),
                new[] { (0f, 0f, 63.4349f), (0f, 0f, 42.1567f), (0f, 0f, 7.8457f) }, "translateMix=0 → 只旋转：pos=(0,0)、rot=tangent");
            Var("K", P("\"rotateMix\": 1, \"translateMix\": 1", "\"rotateMix\": 0.5, \"translateMix\": 0.5"),
                new[] { (0f, 0f, 31.7175f), (7.0783f, 9.6347f, 21.0783f), (17.6857f, 14.8409f, 3.9228f) }, "rotateMix=.5 translateMix=.5 → pos=P*.5、rot=tan*.5");
            Var("L", P("\"rotateMix\": 1, \"translateMix\": 1", "\"rotateMix\": 1, \"translateMix\": 0.5"),
                new[] { (0f, 0f, 63.4349f), (7.0783f, 9.6347f, 42.1567f), (17.6857f, 14.8409f, 7.8457f) }, "translateMix=.5 rotateMix=1 → pos=P*.5、rot=tangent 全量");

            // closed 变体
            string closedBase = P("\"target\": \"track\"", "\"target\": \"track_closed\"");
            Var("M", closedBase,
                new[] { (0f, 0f, -90f), (14.7546f, -17.1758f, -23.0171f), (38.1347f, -22.2656f, -3.9334f) }, "closed target + position0 → s=[0,24,48]、rot −90/−23.0171/−3.9334°");
            Var("N", closedBase.Replace("\"rotation\": 0, \"position\": 0, \"spacing\": 24", "\"rotation\": 0, \"position\": 0.9, \"spacing\": 24"),
                new[] { (9.36f, 14.4f, -147.9946f), (1.2711f, -5.8807f, -65.4791f), (20.4579f, -19.2133f, -16.6143f) }, "closed position=.9 → s=[201.477798,225.477798→wrap 6.040364,249.477798→wrap 30.040364]");
            Var("O", closedBase.Replace("\"rotateMode\": \"tangent\"", "\"rotateMode\": \"chain\""),
                new[] { (0f, 0f, -49.3361f), (14.7546f, -17.1758f, -12.2817f), (38.1347f, -22.2656f, -3.9334f) }, "closed + chain + position0 → rot −49.3361/−12.2817/−3.9334°");
            Var("P", closedBase.Replace("\"rotateMode\": \"tangent\"", "\"rotateMode\": \"chain\"").Replace("\"rotation\": 0, \"position\": 0, \"spacing\": 24", "\"rotation\": 0, \"position\": 0.9, \"spacing\": 24"),
                new[] { (9.36f, 14.4f, -111.7443f), (1.2711f, -5.8807f, -34.795f), (20.4579f, -19.2133f, -16.6143f) }, "closed + chain + position=.9 → rot −111.7443/−34.7950/−16.6143°（README 已订正）");
        }

        /// <summary>SKEL39 — Path 附件/约束错误码 + 与 IK/Transform 的 order 排序共存 + 动画/SetSkin/SetToSetupPose。</summary>
        private static void PathErrorCoexistChecks(Action<bool, string, string> check)
        {
            string P(string a, string b) => HeroPathJsonText().Replace(a, b);
            ExpectSkelError(check, "SKEL39A path vertices 长度非 3N+1（+1 点 → 8）→ VALUE_OUT_OF_RANGE@...vertices",
                P("{ \"x\": 140, \"y\": 40 }\n            ]", "{ \"x\": 140, \"y\": 40 }, { \"x\": 150, \"y\": 45 }\n            ]"), "VALUE_OUT_OF_RANGE", "vertices");
            ExpectSkelError(check, "SKEL39B closed 末点≠首点（末点改 (1,0)）→ VALUE_OUT_OF_RANGE@...vertices[last]",
                P("{ \"x\": 0, \"y\": 30 }, { \"x\": 0, \"y\": 0 }", "{ \"x\": 0, \"y\": 30 }, { \"x\": 1, \"y\": 0 }"), "VALUE_OUT_OF_RANGE", "vertices[6]");
            ExpectSkelError(check, "SKEL39C path 顶点缺 y → MISSING_FIELD@...vertices[1].y", P("{ \"x\": 20, \"y\": 40 }", "{ \"x\": 20 }"), "MISSING_FIELD", "vertices[1].y");
            ExpectSkelError(check, "SKEL39D path 顶点未知字段 → UNKNOWN_FIELD", P("{ \"x\": 20, \"y\": 40 }", "{ \"x\": 20, \"y\": 40, \"z\": 1 }"), "UNKNOWN_FIELD", "vertices[1]");
            ExpectSkelError(check, "SKEL39E path 顶点非对象 → TYPE_MISMATCH", P("{ \"x\": 20, \"y\": 40 }", "5"), "TYPE_MISMATCH", "vertices[1]");
            ExpectSkelError(check, "SKEL39F closed 非 bool → TYPE_MISMATCH", P("\"closed\": true", "\"closed\": 1"), "TYPE_MISMATCH", "closed");
            ExpectSkelError(check, "SKEL39G path 附件缺 vertices → MISSING_FIELD@...vertices", FxDoc(FxBones0, "{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}", "\"s\":{\"body\":{\"type\":\"path\"}}"), "MISSING_FIELD", "vertices");
            ExpectSkelError(check, "SKEL39H path 约束 bones 空 → VALUE_OUT_OF_RANGE@constraints[0].bones", P("\"bones\": [ \"b0\", \"b1\", \"b2\" ]", "\"bones\": []"), "VALUE_OUT_OF_RANGE", "constraints[0].bones");
            ExpectSkelError(check, "SKEL39I path 约束 bones 重复 → VALUE_OUT_OF_RANGE@...bones[1]", P("\"bones\": [ \"b0\", \"b1\", \"b2\" ]", "\"bones\": [ \"b0\", \"b0\", \"b2\" ]"), "VALUE_OUT_OF_RANGE", "constraints[0].bones[1]");
            ExpectSkelError(check, "SKEL39J path target slot 不存在 → REF_NOT_FOUND@constraints[0].target", P("\"target\": \"track\"", "\"target\": \"nope\""), "REF_NOT_FOUND", "constraints[0].target");
            ExpectSkelError(check, "SKEL39K positionMode 非法 → VALUE_OUT_OF_RANGE", P("\"positionMode\": \"percent\"", "\"positionMode\": \"bogus\""), "VALUE_OUT_OF_RANGE", "positionMode");
            ExpectSkelError(check, "SKEL39L spacingMode 非法 → VALUE_OUT_OF_RANGE", P("\"spacingMode\": \"length\"", "\"spacingMode\": \"bogus\""), "VALUE_OUT_OF_RANGE", "spacingMode");
            ExpectSkelError(check, "SKEL39M rotateMode 非法 → VALUE_OUT_OF_RANGE", P("\"rotateMode\": \"tangent\"", "\"rotateMode\": \"bogus\""), "VALUE_OUT_OF_RANGE", "rotateMode");
            ExpectSkelError(check, "SKEL39N rotateMix=2 越界 → VALUE_OUT_OF_RANGE", P("\"rotateMix\": 1, \"translateMix\": 1", "\"rotateMix\": 2, \"translateMix\": 1"), "VALUE_OUT_OF_RANGE", "rotateMix");
            ExpectSkelError(check, "SKEL39O path 约束 skin:true → P2_NOT_SUPPORTED", P("\"type\": \"path\", \"name\": \"path_main\"", "\"type\": \"path\", \"name\": \"path_main\", \"skin\": true"), "P2_NOT_SUPPORTED", "skin");
            string regionDoc = FxDoc("{\"name\":\"root\"},{\"name\":\"b0\",\"parent\":\"root\",\"length\":20}", "{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}", "\"s\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}")
                .Replace("\"skins\":", "\"constraints\":[{\"type\":\"path\",\"name\":\"p\",\"bones\":[\"b0\"],\"target\":\"s\"}],\"skins\":");
            ExpectSkelError(check, "SKEL39P path target slot 的 setup 附件非 path（region）→ TYPE_MISMATCH@constraints[0].target", regionDoc, "TYPE_MISMATCH", "constraints[0].target");

            // SKEL39Q — order：path(0) → transform(5, source b0 → b1 local rotation) → ik(10, b0 → ik_target)
            try
            {
                string withBone = HeroPathJsonText().Replace("    { \"name\": \"b2\", \"parent\": \"root\", \"x\": 0, \"y\": 0, \"length\": 20 }\n",
                    "    { \"name\": \"b2\", \"parent\": \"root\", \"x\": 0, \"y\": 0, \"length\": 20 },\n    { \"name\": \"ik_target\", \"parent\": \"root\", \"x\": 100, \"y\": 60 }\n");
                string tail = "\"rotateMix\": 1, \"translateMix\": 1\n    }\n  ]\n}";
                string tf = ", { \"type\": \"transform\", \"name\": \"tf_after\", \"order\": 5, \"source\": \"b0\", \"bones\": [\"b1\"], \"local\": true, \"relative\": false, \"rotation\": 0, \"rotateMix\": 1, \"translateMix\": 0, \"scaleMix\": 0, \"shearMix\": 0 }";
                string ik10 = ", { \"type\": \"ik\", \"name\": \"ik_after\", \"order\": 10, \"bones\": [\"b0\"], \"target\": \"ik_target\", \"mix\": 1 }";
                string ikNeg = ", { \"type\": \"ik\", \"name\": \"ik_before\", \"order\": -1, \"bones\": [\"b0\"], \"target\": \"ik_target\", \"mix\": 1 }";
                string jAfter = withBone.Replace(tail, "\"rotateMix\": 1, \"translateMix\": 1\n    }" + tf + ik10 + "\n  ]\n}");
                string jBefore = withBone.Replace(tail, "\"rotateMix\": 1, \"translateMix\": 1\n    }" + tf + ikNeg + "\n  ]\n}");
                var skA = PathSk(jAfter); var skB = PathSk(jBefore);
                var a0 = skA.FindBone("b0")!; var a1 = skA.FindBone("b1")!; var a2 = skA.FindBone("b2")!;
                // path 0 → tf 5 (b1.Rotation=63.4349) → ik 10 (b0→30.9638)
                bool after = NearPathBone(a0, 0f, 0f, 30.9638f) && Near(a1.Rotation, Deg(63.4349f), Deg(0.02f)) && Near(a1.X, 14.1566f, 0.05f) && Near(a1.Y, 19.2695f, 0.05f)
                    && NearPathBone(a2, 35.3713f, 29.6818f, 7.8457f)
                    && skA.Constraints.Select(c => c.Name).SequenceEqual(new[] { "path_main", "tf_after", "ik_after" });
                var b0 = skB.FindBone("b0")!; var b1 = skB.FindBone("b1")!; var b2 = skB.FindBone("b2")!;
                // ik -1 先：b0 30.9638 → path 0 覆盖 b0=63.4349 → tf 5 b1=63.4349
                bool before = NearPathBone(b0, 0f, 0f, 63.4349f) && Near(b1.Rotation, Deg(63.4349f), Deg(0.02f)) && NearPathBone(b2, 35.3713f, 29.6818f, 7.8457f)
                    && skB.Constraints.Select(c => c.Name).SequenceEqual(new[] { "ik_before", "path_main", "tf_after" });
                check(after && before, "SKEL39Q Path 与 IK/Transform 的 order 共存：path(0)→transform(5: source b0 → b1 local rotation=63.4349°)→IK(10: b0→ik_target(100,60) 30.9638°) → b0=30.9638°、b1.Rotation=63.4349°（位置仍 P1）、b2=7.8457°；IK order −1 排最前 → 被 path 覆盖 → b0=63.4349°、b1=63.4349°、b2=7.8457°；约束实例按 (order,文件序)",
                    $"after={after} before={before} b0={ToDeg(a0.Rotation):F3} b1rot={ToDeg(a1.Rotation):F3} | b0={ToDeg(b0.Rotation):F3} b1rot={ToDeg(b1.Rotation):F3}");
            }
            catch (Exception ex) { check(false, "SKEL39Q 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL39R — 动画后 Path 生效 + SetSkin(default) + SetToSetupPose
            try
            {
                string j = HeroPathJsonText();
                string tail = "\"rotateMix\": 1, \"translateMix\": 1\n    }\n  ]\n}";
                string jAnim = j.Replace(tail, "\"rotateMix\": 1, \"translateMix\": 1\n    }\n  ],\n  \"animations\": {\"wiggle\": {\"bones\": {\"b0\": {\"rotate\": [{\"time\": 0, \"value\": 10}, {\"time\": 0.5, \"value\": 40}]}}}}\n}");
                var d = SkeletonJsonReader.Parse(jAnim, "hero_path.skel", "Characters/hero_path");
                var sk = new Skeleton(d);
                var st = new SkeletalAnimationState(d);
                st.SetAnimation(0, "wiggle", false); st.Seek(0.25); st.Apply(sk);
                var b0 = sk.FindBone("b0")!;
                bool animBefore = NearDeg(b0.Rotation, 25f, 0.05f); // setup 0 + raw 25
                sk.UpdateWorldTransform();
                bool pathWins = NearPathBone(b0, 0f, 0f, 63.4349f) && NearPathBone(sk.FindBone("b1")!, 14.1566f, 19.2695f, 42.1567f);
                bool skin = sk.SetSkin("default") && sk.ActiveSkinName == "default";
                sk.UpdateWorldTransform();
                bool afterSkin = NearPathBone(b0, 0f, 0f, 63.4349f);
                bool badSkin = !sk.SetSkin("ghost") && sk.ActiveSkinName == "default";
                sk.SetToSetupPose();
                bool setup = Near(b0.Rotation, 0f) && Near(b0.X, 0f);
                sk.UpdateWorldTransform();
                bool again = NearPathBone(b0, 0f, 0f, 63.4349f);
                check(animBefore && pathWins && skin && afterSkin && badSkin && setup && again,
                    "SKEL39R 动画/SetSkin/SetToSetupPose 与 Path 共存：wiggle 动画 Apply 后 b0.Rotation=25° → UpdateWorldTransform 后被 Path 覆盖为 63.4349°（pos=P0）；SetSkin(default) true、SetSkin(ghost) false 且 Path 仍生效；SetToSetupPose 回 setup 后 Update 重得 base",
                    $"animBefore={animBefore} pathWins={pathWins} skin={skin}/{afterSkin}/{badSkin} setup={setup} again={again}");
            }
            catch (Exception ex) { check(false, "SKEL39R 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        // ===== P3a-1：双色 dark / 四混合模式 / 存档 / 事件（SKEL40+） =====

        private static string HeroTopJsonText() => File.ReadAllText(FixturePath("hero_top.skel"));

        private static Color ColorAt3(double t, float[] v0, float[] v1, float[] v2, float alpha01 = -1f)
        {
            float[] lo, hi; double u;
            if (t <= 0) { lo = v0; hi = v0; u = 0; }
            else if (t < 0.5) { lo = v0; hi = v1; u = t / 0.5; }
            else if (t < 1) { lo = v1; hi = v2; u = (t - 0.5) / 0.5; }
            else { lo = v2; hi = v2; u = 0; }
            int n = lo.Length;
            float[] v = new float[n];
            for (int i = 0; i < n; i++) v[i] = lo[i] + (hi[i] - lo[i]) * (float)u;
            if (n == 3) return new Color((int)CByte(v[0]), (int)CByte(v[1]), (int)CByte(v[2]), (int)(alpha01 >= 0 ? CByte(alpha01) : (byte)255));
            return new Color((int)CByte(v[0]), (int)CByte(v[1]), (int)CByte(v[2]), (int)CByte(v[3]));
        }
        private static float AlphaAt3(double t, float[] a0, float[] a1, float[] a2)
        {
            float[] lo, hi; double u;
            if (t <= 0) { lo = a0; hi = a0; u = 0; }
            else if (t < 0.5) { lo = a0; hi = a1; u = t / 0.5; }
            else if (t < 1) { lo = a1; hi = a2; u = (t - 0.5) / 0.5; }
            else { lo = a2; hi = a2; u = 0; }
            return lo[0] + (hi[0] - lo[0]) * (float)u;
        }

        /// <summary>SKEL40 — dark/rgb2/rgba2：解析、验证、hero_top 五时刻字节、setup/skin、mix DarkColor 混合、错误码。</summary>
        private static void DarkColorChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroTopJsonText(), "hero_top.skel", "Characters/hero_top");
            var an = data.Animations["top"];
            var cols = an.Timelines.OfType<SlotColorTimeline>().ToList();
            bool parse = data.Bones.Count == 1 && data.Slots.Count == 4 && data.ConstraintCount == 0
                && data.Slots[0].Blend == SkeletalBlendMode.Normal && data.Slots[1].Blend == SkeletalBlendMode.Additive
                && data.Slots[2].Blend == SkeletalBlendMode.Multiply && data.Slots[3].Blend == SkeletalBlendMode.Screen
                && data.Slots[0].DarkColor == Color.White && data.Slots[1].DarkColor == new Color(255, 64, 64, 255)
                && data.Slots[2].DarkColor == new Color(32, 64, 128, 128) && data.Slots[3].DarkColor == Color.White
                && an.Duration == 1.0 && an.SlotColorTimelineCount == 5 && an.KeyframeCount == 15 && an.Timelines.Count == 5
                && cols.Count == 5
                && cols[0].SlotIndex == 1 && cols[0].Kind == SlotColorKind.Rgba && cols[0].ComponentCount == 4 && cols[0].KeyframeCount == 3
                && cols[1].SlotIndex == 1 && cols[1].Kind == SlotColorKind.Rgba2 && cols[1].ComponentCount == 4
                && cols[2].SlotIndex == 2 && cols[2].Kind == SlotColorKind.Rgb && cols[2].ComponentCount == 3
                && cols[3].SlotIndex == 2 && cols[3].Kind == SlotColorKind.Alpha && cols[3].ComponentCount == 1
                && cols[4].SlotIndex == 2 && cols[4].Kind == SlotColorKind.Rgb2 && cols[4].ComponentCount == 3
                && data.RequiredAtlasRegions.Count == 1 && data.RequiredAtlasRegions[0] == "badge";
            check(parse, "SKEL40A hero_top 解析：4 槽 blend=[normal,additive,multiply,screen]；dark：[白,ff4040ff,20408080,白]；动画 top Duration=1.0、SlotColorTimelineCount=5、KeyframeCount=15、Timelines=5；Kinds=[Rgba(s1),Rgba2(s1),Rgb(s2),Alpha(s2),Rgb2(s2)]；ComponentCount 4/4/3/1/3；RequiredAtlasRegions=[badge]",
                $"parse={parse} blends={string.Join(",", data.Slots.Select(s => s.Blend))} dark=[{string.Join(";", data.Slots.Select(s => s.DarkColor))}] cols={cols.Count}");

            try
            {
                float[][] aRgba = { new[] { 1f, 1f, 1f, 1f }, new[] { 1f, 0.5f, 0.5f, 1f }, new[] { 0.5f, 0.5f, 1f, 1f } };
                float[][] aRgba2 = { new[] { 1f, 0.25f, 0.25f, 1f }, new[] { 0.25f, 0.5f, 1f, 0.5f }, new[] { 0.25f, 0.25f, 0.25f, 1f } };
                float[][] mRgb = { new[] { 1f, 0.5f, 0.5f }, new[] { 0.5f, 1f, 0.5f }, new[] { 0.5f, 0.5f, 1f } };
                float[][] mRgb2 = { new[] { 0.25f, 0.5f, 0.75f }, new[] { 0.75f, 0.75f, 0.25f }, new[] { 0.5f, 0.25f, 0.5f } };
                float[] mAlpha = { 1f, 0.5f, 1f };
                bool all = true; string det = "";
                foreach (double t in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
                {
                    var sk = new Skeleton(data);
                    ApplyAnimAt(sk, data, "top", t);
                    var eAL = ColorAt3(t, aRgba[0], aRgba[1], aRgba[2]);
                    var eAD = ColorAt3(t, aRgba2[0], aRgba2[1], aRgba2[2]);
                    var aM = AlphaAt3(t, new[] { mAlpha[0] }, new[] { mAlpha[1] }, new[] { mAlpha[2] });
                    var eML = ColorAt3(t, mRgb[0], mRgb[1], mRgb[2], aM);
                    var eMD = ColorAt3(t, mRgb2[0], mRgb2[1], mRgb2[2], 128f / 255f);
                    bool ok = sk.Slots[0].Color == Color.White && sk.Slots[0].DarkColor == Color.White
                        && sk.Slots[1].Color == eAL && sk.Slots[1].DarkColor == eAD
                        && sk.Slots[2].Color == eML && sk.Slots[2].DarkColor == eMD
                        && sk.Slots[3].Color == Color.White && sk.Slots[3].DarkColor == Color.White;
                    all &= ok;
                    det += $"t{t}: aL={sk.Slots[1].Color}/aD={sk.Slots[1].DarkColor}/mL={sk.Slots[2].Color}/mD={sk.Slots[2].DarkColor} ";
                }
                var skReset = new Skeleton(data); ApplyAnimAt(skReset, data, "top", 0.5);
                skReset.SetToSetupPose();
                bool reset = skReset.Slots[1].DarkColor == new Color(255, 64, 64, 255) && skReset.Slots[2].DarkColor == new Color(32, 64, 128, 128)
                    && skReset.Slots[1].Color == Color.White && skReset.Slots[2].Color == Color.White && skReset.Slots[2].Blend == SkeletalBlendMode.Multiply;
                check(all && reset,
                    "SKEL40B hero_top 五时刻：additive light rgba→(255,255,255,255)/(255,191,191,255)/(255,128,128,255)/(191,128,191,255)/(128,128,255,255)；additive dark rgba2→(255,64,64,255)/(159,96,159,255)/(64,128,255,128)/(64,96,159,191)/(64,64,64,255)；multiply light rgb+alpha→(255,128,128,255)/(223,159,128,223)/(128,255,128,128)/(128,191,191,191)/(128,128,255,255)（独立线性插值+CByte）；multiply dark rgb2→t0(64,128,191,128)、t.5(191,191,64,128)、t1(128,64,128,128)（A 保持 setup 128）；normal/screen 保持白；SetToSetupPose 重置 DarkColor/Color/Blend",
                    det + $"reset={reset}");
            }
            catch (Exception ex) { check(false, "SKEL40B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL40C — SetSkin 不改 DarkColor（inline 多皮肤）
            try
            {
                const string msDoc = "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},\"bones\":[{\"name\":\"root\"}],\"slots\":[{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\",\"dark\":\"ff8040ff\"}],"
                    + "\"skins\":[{\"name\":\"alt\",\"attachments\":{\"s\":{\"body\":{\"type\":\"region\",\"path\":\"tip\",\"width\":8,\"height\":8}}}},{\"name\":\"default\",\"attachments\":{\"s\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}}}]}";
                var d = SkeletonJsonReader.Parse(msDoc, "ms.skel", "Ms");
                var sk = new Skeleton(d);
                var slot = sk.FindSlot("s")!;
                bool init = slot.DarkColor == new Color(255, 128, 64, 255) && slot.Color == Color.White;
                bool skinAlt = sk.SetSkin("alt") && sk.ActiveSkinName == "alt" && slot.DarkColor == new Color(255, 128, 64, 255)
                    && slot.CurrentAttachment is RegionAttachment r && r.Path == "tip";
                sk.SetToSetupPose();
                bool setup = slot.DarkColor == new Color(255, 128, 64, 255) && sk.ActiveSkinName == "alt";
                check(init && skinAlt && setup, "SKEL40C SetSkin/SetToSetupPose 与 dark：slot dark=ff8040ff；SetSkin(alt) 只换附件（path tip），DarkColor 保持 (255,128,64,255)；SetToSetupPose 后 DarkColor 仍 setup、ActiveSkin 仍 alt",
                    $"init={init} skin={skinAlt} setup={setup}");
            }
            catch (Exception ex) { check(false, "SKEL40C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL40D — multitrack DarkColor 混合（Replace alpha=.5）：dark P0(.25)=(191,0,64,255) → 目标 (0,0,255,255) → 半混
            try
            {
                string slots2 = "{\"name\":\"a\",\"bone\":\"root\",\"attachment\":\"body\",\"dark\":\"ff8040ff\"},{\"name\":\"b\",\"bone\":\"root\",\"attachment\":\"body\"}";
                string anims = "{\"d\":{\"slots\":{\"a\":{\"rgba\":[{\"time\":0,\"value\":[0,0,1,1]},{\"time\":1,\"value\":[0,0,1,1]}],\"rgba2\":[{\"time\":0,\"value\":[1,0,0,1]},{\"time\":1,\"value\":[0,0,1,1]}]},\"b\":{\"rgb2\":[{\"time\":0,\"value\":[1,0,0]},{\"time\":1,\"value\":[0,0,1]}]}}},"
                    + "\"e\":{\"slots\":{\"a\":{\"rgba2\":[{\"time\":0,\"value\":[0,0,1,1]},{\"time\":1,\"value\":[0,0,1,1]}]}}}}";
                var d = SkeletonJsonReader.Parse(FxDoc(FxBones0, slots2, FxSkin2, anims), "dm.skel", "Dm");
                var sk = new Skeleton(d); var st = new SkeletalAnimationState(d);
                st.SetAnimation(0, "d", true);
                var e = st.SetAnimation(1, "e", true);
                st.Update(0.25);
                e.Alpha = 0.5f; e.Blend = MixBlend.Replace;
                st.Apply(sk);
                // 按 float 分量插值后 CByte（与运行时同一取整公式）：P0=(191,0,64,255) → T=(0,0,255,255) a=.5
                int MixB(int p, int t, float a) { float pf = p / 255f, tf = t / 255f; return CByte(pf + (tf - pf) * a); }
                Color exp = new Color(MixB(191, 0, 0.5f), MixB(0, 0, 0.5f), MixB(64, 255, 0.5f), 255);
                bool darkMix = sk.Slots[0].DarkColor == exp && sk.Slots[0].Color == new Color(0, 0, 255, 255) // 光色仍 track0 的蓝
                    && sk.Slots[1].DarkColor == new Color(191, 0, 64, 255); // rgb2 0→1 线性 .25: [.75,0,.25] → (191,0,64,255)
                check(darkMix, "SKEL40D multitrack DarkColor 混合（Replace alpha=.5）：track0 d@.25 → a.dark=(191,0,64,255)、b.dark rgb2=(191,64,0,255)、a.light 蓝；track1 e(rgba2 目标 (0,0,255,255)) Replace .5 → a.dark = P0+.5*(T−P0) = (96,0,160,255)；光色仍蓝、b 不受影响",
                    $"aD={sk.Slots[0].DarkColor} aL={sk.Slots[0].Color} bD={sk.Slots[1].DarkColor}");
            }
            catch (Exception ex) { check(false, "SKEL40D 异常", ex.GetType().Name + ": " + ex.Message); }

            // 错误码
            ExpectSkelError(check, "SKEL40E rgba2 与 rgb2 混用 → DUPLICATE_CHANNEL@slots.a", ColorDoc("{\"a\":{\"rgba2\":[{\"time\":0,\"value\":[1,1,1,1]}],\"rgb2\":[{\"time\":0,\"value\":[1,1,1]}]}}"), "DUPLICATE_CHANNEL", "slots.a");
            ExpectSkelError(check, "SKEL40F rgba2 value 长度 3 → TYPE_MISMATCH@...value", ColorDoc("{\"a\":{\"rgba2\":[{\"time\":0,\"value\":[1,0,0]}]}}"), "TYPE_MISMATCH", "rgba2[0].value");
            ExpectSkelError(check, "SKEL40G rgba2 分量 1.2 → VALUE_OUT_OF_RANGE@...value[0]", ColorDoc("{\"a\":{\"rgba2\":[{\"time\":0,\"value\":[1.2,0,0,1]}]}}"), "VALUE_OUT_OF_RANGE", "rgba2[0].value[0]");
            ExpectSkelError(check, "SKEL40H rgb2 分量 1.5 → VALUE_OUT_OF_RANGE@...value[1]", ColorDoc("{\"a\":{\"rgb2\":[{\"time\":0,\"value\":[1,1.5,0]}]}}"), "VALUE_OUT_OF_RANGE", "rgb2[0].value[1]");
            ExpectSkelError(check, "SKEL40I alpha2 未知通道 → UNKNOWN_FIELD@slots.a.alpha2", ColorDoc("{\"a\":{\"alpha2\":[{\"time\":0,\"value\":1}]}}"), "UNKNOWN_FIELD", "alpha2");
            ExpectSkelError(check, "SKEL40J rgb3 未知通道 → UNKNOWN_FIELD", ColorDoc("{\"a\":{\"rgb3\":[{\"time\":0,\"value\":[1,1,1]}]}}"), "UNKNOWN_FIELD", "rgb3");
            ExpectSkelError(check, "SKEL40K slot.dark 非法色值 → VALUE_OUT_OF_RANGE", FxDoc(FxBones0, "{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\",\"dark\":\"zzzz\"}", "\"s\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}"), "VALUE_OUT_OF_RANGE", "dark");
            ExpectSkelError(check, "SKEL40L slot.dark 非字符串 → TYPE_MISMATCH", FxDoc(FxBones0, "{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\",\"dark\":5}", "\"s\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}}"), "TYPE_MISMATCH", "dark");
        }

        /// <summary>SKEL41 — 四混合模式：解析/未知错误、builder 全部输出（含 blend 分段）、非 Normal 不跳过、顶点映射（待 render 侧字段）。</summary>
        private static void BlendModeChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroTopJsonText(), "hero_top.skel", "Characters/hero_top");
            var atlas = SkeletonAtlasParser.Parse(HeroMeshAtlasText(), "hero_mesh.atlas.skatlas");
            var sk = new Skeleton(data, atlas);
            try
            {
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                bool items = input.DrawItemCount == 4 && input.MeshItemCount == 0
                    && string.Join(",", input.DrawItems.Take(4).Select(d => d.SlotName)) == "normal,additive,multiply,screen"
                    && input.DrawItems[0].Blend == SkeletalBlendMode.Normal && input.DrawItems[1].Blend == SkeletalBlendMode.Additive
                    && input.DrawItems[2].Blend == SkeletalBlendMode.Multiply && input.DrawItems[3].Blend == SkeletalBlendMode.Screen;
                bool segs = fb.VertexCount == 16 && fb.IndexCount == 24 && fb.TriangleCount == 8 && fb.SegmentCount == 4 && fb.SkippedItems == 0
                    && fb.SegmentArray[0].Blend == SkeletalBlendMode.Normal && fb.SegmentArray[1].Blend == SkeletalBlendMode.Additive
                    && fb.SegmentArray[2].Blend == SkeletalBlendMode.Multiply && fb.SegmentArray[3].Blend == SkeletalBlendMode.Screen
                    && fb.SegmentArray[0].VertexStart == 0 && fb.SegmentArray[1].VertexStart == 4 && fb.SegmentArray[2].VertexStart == 8 && fb.SegmentArray[3].VertexStart == 12
                    && fb.SegmentArray.Take(fb.SegmentCount).All(x => x.PageIndex == 0 && x.VertexCount == 4 && x.IndexCount == 6 && x.Sampler == SkeletalSamplerMode.LinearClamp);
                bool idx = true;
                for (int s = 0; s < 4; s++) idx &= fb.IndexArray[s * 6] == 0 && fb.IndexArray[s * 6 + 1] == 1 && fb.IndexArray[s * 6 + 2] == 2 && fb.IndexArray[s * 6 + 3] == 0 && fb.IndexArray[s * 6 + 4] == 2 && fb.IndexArray[s * 6 + 5] == 3;
                check(items && segs && idx,
                    "SKEL41A 四 blend 解析与 builder 分段：hero_top（4 槽同页 page0 LinearClamp）→ DrawItemCount=4、SlotName=[normal,additive,multiply,screen]、Blend 各对应；段键含 Blend → 4 段（每段 4v/6i、VertexStart 0/4/8/12、同页同采样不合并）；16v/24i/8tri；SkippedItems=0（非 Normal 不再跳过/不告警）",
                    $"items={items} segs={segs} idx={idx} v={fb.VertexCount}/{fb.IndexCount}/{fb.SegmentCount} skipped={fb.SkippedItems} "
                    + string.Join(" | ", fb.SegmentArray.Take(fb.SegmentCount).Select(x => $"blend={x.Blend} page={x.PageIndex} vs={x.VertexStart} vc={x.VertexCount} ic={x.IndexCount} smp={x.Sampler}")));
            }
            catch (Exception ex) { check(false, "SKEL41A 异常", ex.GetType().Name + ": " + ex.Message); }

            // 解析错误：未知 blend / 非字符串
            ExpectSkelError(check, "SKEL41B 未知 blend 值 → UNSUPPORTED_BLEND@slots[0].blend",
                HeroTopJsonText().Replace("\"blend\": \"normal\"", "\"blend\": \"bogus\""), "UNSUPPORTED_BLEND", "slots[0].blend");
            ExpectSkelError(check, "SKEL41C blend 非字符串 → TYPE_MISMATCH", HeroTopJsonText().Replace("\"blend\": \"normal\"", "\"blend\": 5"), "TYPE_MISMATCH", "blend");

            // 动画后（top t=.5）builder 的 Blend 与颜色/DarkColor
            try
            {
                var sk2 = new Skeleton(data, atlas);
                ApplyAnimAt(sk2, data, "top", 0.5);
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk2, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                bool colors = fb.SegmentCount == 4 && fb.VertexCount == 16
                    && fb.VertexArray[0].Color == Color.White
                    && fb.VertexArray[4].Color == new Color(255, 128, 128, 255)
                    && fb.VertexArray[8].Color == new Color(128, 255, 128, 128)
                    && fb.VertexArray[12].Color == Color.White;
                check(colors, "SKEL41D 动画后顶点 light 色：top@.5 → additive (255,128,128,255)、multiply (128,255,128,128)（alpha .5→128）、normal/screen 白；段仍 4", $"colors={colors} seg={fb.SegmentCount}");
            }
            catch (Exception ex) { check(false, "SKEL41D 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL41E — dark 顶点/DrawItem DarkColor/Tint 组合；SkeletalColorMath CPU 双色/混合参考；ResolveBlendState/GetShaderBlendMode。</summary>
        private static void BlendRenderChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroTopJsonText(), "hero_top.skel", "Characters/hero_top");
            var atlas = SkeletonAtlasParser.Parse(HeroMeshAtlasText(), "hero_mesh.atlas.skatlas");
            try
            {
                var sk = new Skeleton(data, atlas);
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                bool ok = input.DrawItems[0].DarkColor == Color.White && input.DrawItems[1].DarkColor == new Color(255, 64, 64, 255)
                    && input.DrawItems[2].DarkColor == new Color(32, 64, 128, 128) && input.DrawItems[3].DarkColor == Color.White
                    && fb.VertexArray[0].DarkColor == Color.White && fb.VertexArray[4].DarkColor == new Color(255, 64, 64, 255)
                    && fb.VertexArray[8].DarkColor == new Color(32, 64, 128, 128) && fb.VertexArray[12].DarkColor == Color.White
                    && fb.VertexArray[4].Color == Color.White && fb.VertexArray[8].Color == Color.White
                    && fb.VertexArray[0].Color == Color.White && fb.VertexArray[12].Color == Color.White;
                var sk5 = new Skeleton(data, atlas); ApplyAnimAt(sk5, data, "top", 0.5);
                var in5 = SkeletalRenderDataBuilder.BuildAssemblyInput(sk5, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb5 = SkeletalVertexAssembler.Build(in5);
                bool ok5 = in5.DrawItems[1].DarkColor == new Color(64, 128, 255, 128) && in5.DrawItems[2].DarkColor == new Color(191, 191, 64, 128)
                    && fb5.VertexArray[4].DarkColor == new Color(64, 128, 255, 128) && fb5.VertexArray[8].DarkColor == new Color(191, 191, 64, 128)
                    && fb5.VertexArray[4].Color == new Color(255, 128, 128, 255) && fb5.VertexArray[8].Color == new Color(128, 255, 128, 128)
                    && fb5.VertexArray[0].DarkColor == Color.White && fb5.VertexArray[12].DarkColor == Color.White;
                check(ok && ok5, "SKEL41E 顶点/DrawItem DarkColor：setup normal/screen 白、additive (255,64,64,255)、multiply (32,64,128,128)（顶点 DarkColor 同；light 全白）；top@.5 additive dark (64,128,255,128)、multiply dark (191,191,64,128)；light additive (255,128,128,255)/multiply (128,255,128,128) 与 41D 一致",
                    $"setup={ok} t.5={ok5}");

                // Tint：顶点 DarkColor = slot.DarkColor × Tint；白 dark 恒白（不因 Tint 变启用）；light = 旧式×Tint
                var tint = new Color(128, 128, 255, 255);
                var inT = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, tint, 1f, SkeletalFilter.Inherit);
                var fbT = SkeletalVertexAssembler.Build(inT);
                bool tintOk = inT.DrawItems[0].DarkColor == Color.White && inT.DrawItems[1].DarkColor == new Color(128, 32, 64, 255)
                    && inT.DrawItems[2].DarkColor == new Color(16, 32, 128, 128) && inT.DrawItems[3].DarkColor == Color.White
                    && fbT.VertexArray[4].DarkColor == new Color(128, 32, 64, 255) && fbT.VertexArray[8].DarkColor == new Color(16, 32, 128, 128)
                    && fbT.VertexArray[0].Color == tint && fbT.VertexArray[4].Color == tint && fbT.VertexArray[8].Color == tint
                    && SkeletalColorMath.IsDualColorEnabled(Color.White) == false && SkeletalColorMath.IsDualColorEnabled(new Color(255, 255, 255, 128)) == false
                    && SkeletalColorMath.IsDualColorEnabled(new Color(254, 255, 255, 255)) == true
                    && SkeletalColorMath.ComposeDarkColor(new Color(255, 255, 255, 128), tint) == Color.White
                    && SkeletalColorMath.ComposeDarkColor(new Color(255, 64, 64, 255), Color.White) == new Color(255, 64, 64, 255);
                check(tintOk, "SKEL41F 双色×Tint：Tint(128,128,255,255)（A=255）→ 顶点 DarkColor：additive (255,64,64,255)×Tint=(128,32,64,255)、multiply (32,64,128,128)×Tint=(16,32,128,128)；白 dark 保持白（Tint 不启用双色）；顶点 light=旧式×Tint=(128,128,255,255)；IsDualColorEnabled 白/白+A128=false、254=true；ComposeDarkColor 语义",
                    $"tintOk={tintOk}");
            }
            catch (Exception ex) { check(false, "SKEL41E/F 异常", ex.GetType().Name + ": " + ex.Message); }

            // CPU 双色参考样本（README：tex=(r,0.5,0.25)；additive@t.5 / multiply@t.5）
            try
            {
                var lightA = new Color(255, 128, 128, 255); var darkA = new Color(64, 128, 255, 128);
                var expA = new[] { new[] { 0f, 0.250980f, 0.250000f }, new[] { 0.109559f, 0.250980f, 0.218873f }, new[] { 0.312745f, 0.250980f, 0.187745f }, new[] { 0.609559f, 0.250980f, 0.156618f }, new[] { 1.000000f, 0.250980f, 0.125490f } };
                var byteA = new (int r, int g, int b)[] { (0, 64, 64), (28, 64, 56), (80, 64, 48), (155, 64, 40), (255, 64, 32) };
                float[] rs = { 0f, 0.25f, 0.5f, 0.75f, 1f };
                bool aOk = true; string det = "";
                for (int i = 0; i < rs.Length; i++)
                {
                    var st = SkeletalColorMath.StraightRgb(new Vector3(rs[i], 0.5f, 0.25f), rs[i], lightA, darkA);
                    bool m = Near(st.X, expA[i][0], 2e-4f) && Near(st.Y, expA[i][1], 2e-4f) && Near(st.Z, expA[i][2], 2e-4f)
                        && CByte(st.X) == byteA[i].r && CByte(st.Y) == byteA[i].g && CByte(st.Z) == byteA[i].b;
                    aOk &= m; if (!m) det += $"add r={rs[i]}: ({st.X:F5},{st.Y:F5},{st.Z:F5}) bytes=({CByte(st.X)},{CByte(st.Y)},{CByte(st.Z)}) ";
                }
                var lightM = new Color(128, 255, 128, 128); var darkM = new Color(191, 191, 64, 128);
                var expM = new[] { new[] { 0.000000f, 0.374510f, 0.062745f }, new[] { 0.171814f, 0.405882f, 0.078431f }, new[] { 0.312745f, 0.437255f, 0.094118f }, new[] { 0.422794f, 0.468627f, 0.109804f }, new[] { 0.501961f, 0.500000f, 0.125490f } };
                var byteM = new (int r, int g, int b)[] { (0, 96, 16), (44, 104, 20), (80, 112, 24), (108, 120, 28), (128, 128, 32) };
                bool mOk = true;
                for (int i = 0; i < rs.Length; i++)
                {
                    var st = SkeletalColorMath.StraightRgb(new Vector3(rs[i], 0.5f, 0.25f), rs[i], lightM, darkM);
                    bool m = Near(st.X, expM[i][0], 2e-4f) && Near(st.Y, expM[i][1], 2e-4f) && Near(st.Z, expM[i][2], 2e-4f)
                        && CByte(st.X) == byteM[i].r && CByte(st.Y) == byteM[i].g && CByte(st.Z) == byteM[i].b;
                    mOk &= m; if (!m) det += $"mul r={rs[i]}: ({st.X:F5},{st.Y:F5},{st.Z:F5}) bytes=({CByte(st.X)},{CByte(st.Y)},{CByte(st.Z)}) ";
                }
                // 旧路径：dark 白 → tex*light（additive t.5）
                var oldA = SkeletalColorMath.StraightRgb(new Vector3(0.5f, 0.5f, 0.25f), 0.5f, lightA, Color.White);
                bool oldOk = Near(oldA.X, 0.5f, 1e-5f) && Near(oldA.Y, 0.250980f, 2e-4f) && Near(oldA.Z, 0.125490f, 2e-4f) && CByte(oldA.X) == 128 && CByte(oldA.Y) == 64 && CByte(oldA.Z) == 32;
                check(aOk && mOk && oldOk, "SKEL41G CPU 双色参考（SkeletalColorMath.StraightRgb，tex=(r,.5,.25)，r=0/.25/.5/.75/1）：additive@t.5 light(255,128,128) dark(64,128,255) → straight/字节 (0,64,64)/(28,64,56)/(80,64,48)/(155,64,40)/(255,64,32)；multiply@t.5 light(128,255,128) dark(191,191,64) → (0,96,16)/(44,104,20)/(80,112,24)/(108,120,28)/(128,128,32)；dark 白走旧路径 tex×light（r=.5→(128,64,32)）",
                    $"a={aOk} m={mOk} old={oldOk} {det}");
            }
            catch (Exception ex) { check(false, "SKEL41G 异常", ex.GetType().Name + ": " + ex.Message); }

            // BlendState 映射 / GetShaderBlendMode / BlendReference
            try
            {
                bool modeMap = SkeletalMeshRenderer.GetShaderBlendMode(SkeletalBlendMode.Normal) == 0 && SkeletalMeshRenderer.GetShaderBlendMode(SkeletalBlendMode.Additive) == 1
                    && SkeletalMeshRenderer.GetShaderBlendMode(SkeletalBlendMode.Multiply) == 2 && SkeletalMeshRenderer.GetShaderBlendMode(SkeletalBlendMode.Screen) == 3;
                var bn = SkeletalMeshRenderer.ResolveBlendState(SkeletalBlendMode.Normal);
                var ba = SkeletalMeshRenderer.ResolveBlendState(SkeletalBlendMode.Additive);
                var bm = SkeletalMeshRenderer.ResolveBlendState(SkeletalBlendMode.Multiply);
                var bs = SkeletalMeshRenderer.ResolveBlendState(SkeletalBlendMode.Screen);
                bool normalSame = ReferenceEquals(bn, Microsoft.Xna.Framework.Graphics.BlendState.NonPremultiplied);
                bool addOk = ba.ColorSourceBlend == Microsoft.Xna.Framework.Graphics.Blend.One && ba.ColorDestinationBlend == Microsoft.Xna.Framework.Graphics.Blend.One
                    && ba.AlphaSourceBlend == Microsoft.Xna.Framework.Graphics.Blend.One && ba.AlphaDestinationBlend == Microsoft.Xna.Framework.Graphics.Blend.One;
                bool mulOk = bm.ColorSourceBlend == Microsoft.Xna.Framework.Graphics.Blend.DestinationColor && bm.ColorDestinationBlend == Microsoft.Xna.Framework.Graphics.Blend.InverseSourceAlpha
                    && bm.AlphaSourceBlend == Microsoft.Xna.Framework.Graphics.Blend.One && bm.AlphaDestinationBlend == Microsoft.Xna.Framework.Graphics.Blend.InverseSourceAlpha;
                bool scrOk = bs.ColorSourceBlend == Microsoft.Xna.Framework.Graphics.Blend.One && bs.ColorDestinationBlend == Microsoft.Xna.Framework.Graphics.Blend.InverseSourceColor
                    && bs.AlphaSourceBlend == Microsoft.Xna.Framework.Graphics.Blend.One && bs.AlphaDestinationBlend == Microsoft.Xna.Framework.Graphics.Blend.InverseSourceAlpha;
                bool common = ba.ColorBlendFunction == Microsoft.Xna.Framework.Graphics.BlendFunction.Add && ba.AlphaBlendFunction == Microsoft.Xna.Framework.Graphics.BlendFunction.Add
                    && bm.ColorBlendFunction == Microsoft.Xna.Framework.Graphics.BlendFunction.Add && bs.ColorBlendFunction == Microsoft.Xna.Framework.Graphics.BlendFunction.Add
                    && ba.ColorWriteChannels == Microsoft.Xna.Framework.Graphics.ColorWriteChannels.All && bm.ColorWriteChannels == Microsoft.Xna.Framework.Graphics.ColorWriteChannels.All
                    && !ReferenceEquals(ba, bm) && !ReferenceEquals(bm, bs);
                var dst = new Vector3(0.2f, 0.4f, 0.6f); var straight = new Vector3(0.5f, 0.25f, 1f); float a = 0.5f;
                var pn = SkeletalColorMath.BlendReference(SkeletalBlendMode.Normal, straight, a, dst);
                var pa = SkeletalColorMath.BlendReference(SkeletalBlendMode.Additive, straight, a, dst);
                var pm = SkeletalColorMath.BlendReference(SkeletalBlendMode.Multiply, straight, a, dst);
                var ps = SkeletalColorMath.BlendReference(SkeletalBlendMode.Screen, straight, a, dst);
                bool refOk = NearV3(pn, new Vector3(0.35f, 0.325f, 0.8f)) && NearV3(pa, new Vector3(0.45f, 0.525f, 1.1f))
                    && NearV3(pm, new Vector3(0.15f, 0.25f, 0.6f)) && NearV3(ps, new Vector3(0.4f, 0.475f, 0.8f))
                    && Near(SkeletalColorMath.BlendAlphaReference(SkeletalBlendMode.Normal, a, 0.3f), 0.65f, 1e-5f)
                    && Near(SkeletalColorMath.BlendAlphaReference(SkeletalBlendMode.Additive, a, 0.3f), 0.8f, 1e-5f)
                    && NearV3(SkeletalColorMath.ShaderOutputRgb(SkeletalBlendMode.Normal, straight, a), straight)
                    && NearV3(SkeletalColorMath.ShaderOutputRgb(SkeletalBlendMode.Screen, straight, a), straight * a);
                check(modeMap && normalSame && addOk && mulOk && scrOk && common && refOk,
                    "SKEL41H BlendState 映射/参考：GetShaderBlendMode 0/1/2/3；Normal→BlendState.NonPremultiplied（同对象）；Additive One/One/One/One；Multiply DestinationColor/InverseSourceAlpha/One/InverseSourceAlpha；Screen One/InverseSourceColor/One/InverseSourceAlpha；全部 Add/Add/All；BlendReference(dst(.2,.4,.6),straight(.5,.25,1),a=.5)：Normal(.35,.325,.8)、Add(.45,.525,1.1)、Multiply(.15,.25,.6)、Screen(.4,.475,.8)；alpha ref Normal .65/Add .8；ShaderOutputRgb：Normal=straight、其余×a",
                    $"mode={modeMap} normalSame={normalSame} add={addOk} mul={mulOk} scr={scrOk} common={common} ref={refOk}");
            }
            catch (Exception ex) { check(false, "SKEL41H 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        private static bool NearV3(Vector3 a, Vector3 b, float eps = 2e-4f)
            => MathF.Abs(a.X - b.X) < eps && MathF.Abs(a.Y - b.Y) < eps && MathF.Abs(a.Z - b.Z) < eps;

        /// <summary>SKEL42 — Save 参与者元数据/注册/模块依赖 + SkeletonRenderer Save/Load 往返（track/time/loop/scale/skin/attachment/color/dark）+ 未绑定安全。</summary>
        private static void SaveRoundTripChecks(Action<bool, string, string> check)
        {
            var p = new StoneEngine.Skeletal.Save.SkeletonRendererSaveParticipant();
            var parts = StoneEngine.Skeletal.Save.SkeletalSaveRegistration.CreateParticipants().ToList();
            var saveDeps = EngineModuleCatalog.Find("save")!.RequiredDependencies;
            bool meta = p.SaveTypeKey == "Skeletal.SkeletonRenderer" && p.SaveOrder == 170 && p.TargetType == typeof(SkeletonRenderer)
                && parts.Count == 1 && ReferenceEquals(parts[0].GetType(), typeof(StoneEngine.Skeletal.Save.SkeletonRendererSaveParticipant))
                && saveDeps.Contains("skeletal") && !EngineModuleCatalog.Find("skeletal")!.RequiredDependencies.Contains("save")
                && EngineModuleCatalog.ResolveEnabled(new[] { "save" }).Contains("skeletal") && EngineModuleCatalog.OptionalIds.Count == 11 && EngineModuleCatalog.AllIds.Count == 14;
            check(meta, "SKEL42A Save 参与者/模块：SaveTypeKey=Skeletal.SkeletonRenderer、SaveOrder=170、TargetType=SkeletonRenderer；SkeletalSaveRegistration.CreateParticipants() 1 个；Save.Dependencies 含 skeletal（EM06 已更新）、Skeletal 不反向依 Save；ResolveEnabled(save) 含 skeletal；模块 14/可选 11 不变",
                $"meta={meta} order={p.SaveOrder} deps=[{string.Join(",", saveDeps)}]");

            var data = SkeletonJsonReader.Parse(HeroTopJsonText(), "hero_top.skel", "Characters/hero_top");
            var atlas = SkeletonAtlasParser.Parse(HeroMeshAtlasText(), "hero_mesh.atlas.skatlas");
            try
            {
                var r1 = new SkeletonRenderer { AutoPlay = false, SkeletonAsset = "Characters/hero_top", SkinName = "default" };
                bool b1 = r1.BindData(data, atlas);
                var st = r1.AnimationState!;
                st.SetAnimation(0, "top", true); st.Seek(0, 0.25);
                st.SetAnimation(1, "top", false); st.Seek(1, 0.5); st.GetCurrent(1)!.TimeScale = 0.75f;
                r1.ApplyPose();
                var sk1 = r1.Skeleton!;
                sk1.FindSlot("normal")!.SetAttachment(null); // 附件清空覆盖
                sk1.FindSlot("additive")!.Color = new Color(10, 20, 30, 255);
                sk1.FindSlot("additive")!.DarkColor = new Color(40, 50, 60, 255);
                sk1.FindSlot("multiply")!.DarkColor = new Color(7, 8, 9, 10);

                byte[] bytes;
                using (var ms = new MemoryStream())
                {
                    using (var w = new StoneEngine.Save.SaveWriter(ms, true))
                    {
                        p.OnSave(r1, w, new SaveContext(SavePhase.Capturing));
                    }
                    bytes = ms.ToArray();
                }
                var r2 = new SkeletonRenderer { AutoPlay = false, SkeletonAsset = "Characters/hero_top", SkinName = "default" };
                r2.BindData(data, atlas);
                var ctx2 = new SaveContext(SavePhase.Applying);
                using (var rs = new MemoryStream(bytes))
                using (var rd = new StoneEngine.Save.SaveReader(rs, null, true))
                {
                    p.OnLoad(r2, rd, ctx2);
                }
                var s2 = r2.AnimationState!;
                var c0 = s2.GetCurrent(0); var c1 = s2.GetCurrent(1);
                bool tracks = c0 != null && c0.AnimationName == "top" && Near((float)c0.TrackTime, 0.25f, 1e-6f) && c0.Loop && Near(c0.TimeScale, 1f)
                    && c1 != null && c1.AnimationName == "top" && Near((float)c1.TrackTime, 0.5f, 1e-6f) && !c1.Loop && Near(c1.TimeScale, 0.75f)
                    && s2.GetCurrent(2) == null && s2.GetCurrent(0)!.MixingFrom == null;
                var sk2 = r2.Skeleton!;
                bool slots = sk2.FindSlot("normal")!.AttachmentName == null
                    && sk2.FindSlot("additive")!.Color == new Color(10, 20, 30, 255)
                    && sk2.FindSlot("additive")!.DarkColor == new Color(40, 50, 60, 255)
                    && sk2.FindSlot("multiply")!.DarkColor == new Color(7, 8, 9, 10)
                    && sk2.FindSlot("multiply")!.Color == new Color(128, 255, 128, 128)
                    && sk2.FindSlot("screen")!.DarkColor == Color.White
                    && r2.SkeletonAsset == "Characters/hero_top" && r2.SkinName == "default";
                check(tracks && slots && ctx2.Warnings.Count == 0,
                    "SKEL42B SkeletonRenderer Save/Load 往返：track0 top Loop TrackTime .25 TimeScale1；track1 top Loop=false TrackTime .5 TimeScale .75（仅非空 current，无 Next/MixingFrom）；ApplyPose 后套用覆盖：normal 附件清空、additive Color(10,20,30,255)/DarkColor(40,50,60,255)、multiply DarkColor(7,8,9,10)（与 setup 同值不存/恢复为白）；Skin/Asset；0 告警",
                    $"tracks={tracks} slots={slots} warn={ctx2.Warnings.Count} " + (tracks ? "" : $"c0={c0?.AnimationName}@{c0?.TrackTime} c1={c1?.AnimationName}@{c1?.TrackTime}/ts{c1?.TimeScale} "));
            }
            catch (Exception ex) { check(false, "SKEL42B 异常", ex.GetType().Name + ": " + ex.Message); }

            // 未绑定安全：OnSave 不抛/写空；OnLoad 无绑定 → warn + 跳过不抛；非 SkeletonRenderer 目标 → warn
            try
            {
                var p2 = new StoneEngine.Skeletal.Save.SkeletonRendererSaveParticipant();
                byte[] bytes;
                var ctxS = new SaveContext(SavePhase.Capturing);
                using (var ms = new MemoryStream())
                {
                    using (var w = new StoneEngine.Save.SaveWriter(ms, true)) { p2.OnSave(new SkeletonRenderer { AutoPlay = false }, w, ctxS); }
                    bytes = ms.ToArray();
                }
                bool saveSafe = bytes.Length > 0 && ctxS.Warnings.Count == 0;
                var rUn = new SkeletonRenderer { AutoPlay = false };
                var ctxL = new SaveContext(SavePhase.Applying);
                using (var rs = new MemoryStream(bytes)) using (var rd = new StoneEngine.Save.SaveReader(rs, null, true)) { p2.OnLoad(rUn, rd, ctxL); }
                bool loadSafe = rUn.Skeleton == null && rUn.IsBound == false && ctxL.Warnings.Count >= 1;
                var ctxBad = new SaveContext(SavePhase.Capturing);
                using (var ms2 = new MemoryStream()) using (var w2 = new StoneEngine.Save.SaveWriter(ms2, true)) { p2.OnSave("not a renderer", w2, ctxBad); }
                bool wrong = ctxBad.Warnings.Count == 1;
                check(saveSafe && loadSafe && wrong, "SKEL42C 未绑定/错目标安全：未绑定 SkeletonRenderer OnSave 不抛（空资产名+空轨道+空覆盖，0 告警）；OnLoad 到未绑定且无 IResourceManager → warn≥1 且跳过、不抛、仍不绑定；非 SkeletonRenderer 目标 → warn 并跳过",
                    $"saveSafe={saveSafe} loadSafe={loadSafe} warn={ctxL.Warnings.Count} wrong={wrong}");
            }
            catch (Exception ex) { check(false, "SKEL42C 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>SKEL43 — 事件端到端：SkeletonRenderer + MountNode + 六种 [EventCallback] 签名同帧；组件移除后不派发；重新绑定不重复派发。</summary>
        private static void EventEndToEndChecks(Action<bool, string, string> check)
        {
            const string evJson = "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},\"bones\":[{\"name\":\"root\"}],\"slots\":[],\"skins\":[{\"name\":\"default\",\"attachments\":{}}],"
                + "\"events\":{\"OnNoArg\":{},\"OnInt\":{\"int\":7},\"OnFloat\":{\"float\":1.5},\"OnString\":{\"string\":\"hi\"},\"OnNode\":{},\"OnAnimEvent\":{\"int\":3},\"OnUnknown\":{}},"
                + "\"animations\":{\"ev\":{\"events\":[{\"time\":0.1,\"name\":\"OnNoArg\"},{\"time\":0.1,\"name\":\"OnInt\"},{\"time\":0.1,\"name\":\"OnFloat\"},{\"time\":0.1,\"name\":\"OnString\"},{\"time\":0.1,\"name\":\"OnNode\"},{\"time\":0.1,\"name\":\"OnAnimEvent\"},{\"time\":0.1,\"name\":\"OnUnknown\"},"
                + "{\"time\":0.3,\"name\":\"OnNoArg\"},{\"time\":0.3,\"name\":\"OnInt\"},{\"time\":0.3,\"name\":\"OnFloat\"},{\"time\":0.3,\"name\":\"OnString\"},{\"time\":0.3,\"name\":\"OnNode\"},{\"time\":0.3,\"name\":\"OnAnimEvent\"},{\"time\":0.3,\"name\":\"OnUnknown\"}]}}}";
            var data = SkeletonJsonReader.Parse(evJson, "ev43.skel", "Ev43");
            var atlas = SkeletonAtlasParser.Parse(HeroAtlasText(), "hero.atlas.skatlas");
            try
            {
                var node = new Node("SkelEventE2E") { Enabled = true };
                var rr = node.AddComponent<SkeletonRenderer>();
                var probe = node.AddComponent<SkeletalEventProbe>();
                rr.Enabled = true; rr.AutoPlay = false;
                rr.BindData(data, atlas);
                var fired = new List<SkeletonEvent>();
                rr.EventTriggered += e => fired.Add(e);
                rr.Play("ev", false);
                rr.Update(0.11f);
                bool all7 = fired.Count == 7 && probe.NoArgCalls == 1 && probe.IntCalls == 1 && probe.IntValue == 7
                    && probe.FloatCalls == 1 && Near(probe.FloatValue, 1.5f, 1e-5f) && probe.StringCalls == 1 && probe.StringValue == "hi"
                    && probe.NodeCalls == 1 && ReferenceEquals(probe.NodeArg, node) && probe.AnimEventCalls == 1
                    && probe.LastAnimEvent.Name == "OnAnimEvent" && probe.LastAnimEvent.ArgumentKind == ScriptEventArgumentKind.Int && Equals(probe.LastAnimEvent.Argument, 3)
                    && probe.FootstepCalls == 0 && ReferenceEquals(rr.MountNode, node) && rr.AnimationState!.Events.Count == 0;
                check(all7, "SKEL43A 事件端到端（SkeletonRenderer+MountNode 同帧 7 事件 @.1）：EventTriggered 7；[EventCallback] 0 参/ int(7) / float(1.5) / string(\"hi\") / Node(=MountNode) / AnimationEvent(OnAnimEvent@.1,int=3) 各 1 次；无处理器 OnUnknown 不抛；队列清空；无 OnFootstep 误触",
                    $"fired={fired.Count} noArg={probe.NoArgCalls} int={probe.IntCalls}/{probe.IntValue} float={probe.FloatCalls}/{probe.FloatValue} str={probe.StringCalls}/{probe.StringValue} node={probe.NodeCalls} anim={probe.AnimEventCalls}");

                // 组件移除后：节点驱动 Update 不再派发 .3 的 7 个事件（也不泄漏）
                int firedBefore = fired.Count;
                bool removed = node.RemoveComponent<SkeletonRenderer>() != null;
                var gt = new Microsoft.Xna.Framework.GameTime(TimeSpan.FromSeconds(0.25), TimeSpan.FromSeconds(0.25));
                ((StoneEngine.Core.IUpdatableDriver)node).Update(gt);
                bool noDispatch = removed && fired.Count == firedBefore && probe.NoArgCalls == 1 && probe.IntCalls == 1
                    && probe.FloatCalls == 1 && probe.StringCalls == 1 && probe.NodeCalls == 1 && probe.AnimEventCalls == 1;
                check(noDispatch, "SKEL43B 组件移除后不派发/不泄漏：node.RemoveComponent<SkeletonRenderer>() 后节点 Update(.25) 跨 .3 → EventTriggered 不增（仍 7）、六签名调用均仍 1 次（移除前已 .11，未推进到 .3）",
                    $"removed={removed} fired={fired.Count}/{firedBefore} int={probe.IntCalls}");

                // 重新绑定（热重载近似）：BindData 再次调用后 Play+Update → 每个签名只再 +1（回调未重复注册）
                var node2 = new Node("SkelEventE2E2") { Enabled = true };
                var r2 = node2.AddComponent<SkeletonRenderer>(); var p2 = node2.AddComponent<SkeletalEventProbe>();
                r2.Enabled = true; r2.AutoPlay = false;
                r2.BindData(data, atlas); r2.Play("ev", false); r2.Update(0.11f);
                bool first7 = p2.IntCalls == 1 && p2.NoArgCalls == 1 && p2.AnimEventCalls == 1;
                r2.BindData(data, atlas); r2.Play("ev", false); r2.Update(0.11f);
                bool again7 = p2.IntCalls == 2 && p2.NoArgCalls == 2 && p2.FloatCalls == 2 && p2.StringCalls == 2 && p2.NodeCalls == 2 && p2.AnimEventCalls == 2
                    && p2.FootstepCalls == 0;
                check(first7 && again7, "SKEL43C 重新绑定（热重载近似）不重复派发：BindData 第二次 + Play + Update(.11) 后各签名计数 1→2（只 +1），EventTriggered 不重复、无泄漏",
                    $"first7={first7} again7={again7} int={p2.IntCalls} noArg={p2.NoArgCalls} anim={p2.AnimEventCalls}");
            }
            catch (Exception ex) { check(false, "SKEL43 异常", ex.GetType().Name + ": " + ex.Message); }
        }


        // ==================== P3a-2 Physics ====================
        private static string HeroPhysicsJsonText() => File.ReadAllText(FixturePath("hero_physics.skel"));

        private static void PhysicsParseChecks(Action<bool, string, string> check)
        {
            try
            {
                var data = SkeletonJsonReader.Parse(HeroPhysicsJsonText(), "hero_physics.skel", "Characters/hero_physics");
                var sk = new Skeleton(data);
                var ps = sk.Constraints[0] as PhysicsConstraintInstance;
                var pa = sk.Constraints[1] as PhysicsConstraintInstance;
                bool parse = data.Constraints.Count == 2 && data.SortedConstraints[0].Name == "sway" && data.SortedConstraints[1].Name == "arm_sway"
                    && data.Constraints[0] is PhysicsConstraintData && data.Constraints[0].Type == ConstraintType.Physics
                    && ps != null && pa != null && ps.Data.BoneName == "swing" && pa.Data.BoneName == "arm"
                    && ps.Data.X && ps.Data.Y && ps.Data.Rotate && !ps.Data.ScaleX && !ps.Data.ShearX
                    && Near(ps.Data.Strength, 100f, 1e-6f) && Near(ps.Data.Damping, 10f, 1e-6f) && Near(ps.Data.Inertia, 0f) && Near(ps.Data.Mass, 1f)
                    && Near(ps.Data.Mix, 1f) && Near(ps.Data.Limit, 60f) && Near(ps.Data.GravityX, 40f) && Near(ps.Data.GravityY, 0f)
                    && pa.Data.Rotate && !pa.Data.X && Near(pa.Data.Mix, 0.5f) && Near(pa.Data.Limit, 0.5f) && Near(pa.Data.WindX, 20f)
                    && ps.Bone == sk.FindBone("swing") && pa.Bone == sk.FindBone("arm")
                    && sk.TryGetConstraint("sway", out var got) && ReferenceEquals(got, ps)
                    && data.TryGetConstraint("arm_sway", out var got2) && got2 is PhysicsConstraintData;
                check(parse, "SKEL44A physics 解析/排序/运行时实例：order 0 sway→10 arm_sway；PhysicsConstraintData/Instance、Bone 绑定、全部字段默认与显式值、TryGetConstraint",
                    $"parse={parse} count={data.Constraints.Count}/{sk.Constraints.Count} sorted={data.SortedConstraints[0].Name},{data.SortedConstraints[1].Name}");
            }
            catch (Exception ex) { check(false, "SKEL44A 异常", ex.GetType().Name + ": " + ex.Message); }

            string B = "{\"name\":\"root\"},{\"name\":\"arm\",\"parent\":\"root\"}";
            ExpectSkelError(check, "SKEL44B physics 缺 bone → MISSING_FIELD@constraints[0]", ConstraintDoc(B, "{\"type\":\"physics\",\"name\":\"p\",\"x\":true}"), "MISSING_FIELD", "constraints[0]");
            ExpectSkelError(check, "SKEL44C physics 未知骨 → REF_NOT_FOUND@constraints[0].bone", ConstraintDoc(B, "{\"type\":\"physics\",\"name\":\"p\",\"bone\":\"ghost\",\"x\":true}"), "REF_NOT_FOUND", "constraints[0].bone");
            ExpectSkelError(check, "SKEL44D physics 无启用通道 → VALUE_OUT_OF_RANGE@constraints[0]", ConstraintDoc(B, "{\"type\":\"physics\",\"name\":\"p\",\"bone\":\"arm\"}"), "VALUE_OUT_OF_RANGE", "constraints[0]");
            ExpectSkelError(check, "SKEL44E physics gravity 非二元数组 → TYPE_MISMATCH@constraints[0].gravity", ConstraintDoc(B, "{\"type\":\"physics\",\"name\":\"p\",\"bone\":\"arm\",\"x\":true,\"gravity\":[1,2,3]}"), "TYPE_MISMATCH", "constraints[0].gravity");
            ExpectSkelError(check, "SKEL44F physics gravity[0] 越界 → VALUE_OUT_OF_RANGE@constraints[0].gravity[0]", ConstraintDoc(B, "{\"type\":\"physics\",\"name\":\"p\",\"bone\":\"arm\",\"x\":true,\"gravity\":[1000000,0]}"), "VALUE_OUT_OF_RANGE", "constraints[0].gravity[0]");
            ExpectSkelError(check, "SKEL44G physics strength<0 → VALUE_OUT_OF_RANGE@constraints[0].strength", ConstraintDoc(B, "{\"type\":\"physics\",\"name\":\"p\",\"bone\":\"arm\",\"x\":true,\"strength\":-1}"), "VALUE_OUT_OF_RANGE", "constraints[0].strength");
            ExpectSkelError(check, "SKEL44H physics x 非 bool → TYPE_MISMATCH@constraints[0].x", ConstraintDoc(B, "{\"type\":\"physics\",\"name\":\"p\",\"bone\":\"arm\",\"x\":1}"), "TYPE_MISMATCH", "constraints[0].x");
            ExpectSkelError(check, "SKEL44I physics 未知字段 → UNKNOWN_FIELD@constraints[0].foo", ConstraintDoc(B, "{\"type\":\"physics\",\"name\":\"p\",\"bone\":\"arm\",\"x\":true,\"foo\":1}"), "UNKNOWN_FIELD", "constraints[0].foo");
        }

        private static void PhysicsDeterminismChecks(Action<bool, string, string> check)
        {
            var data = SkeletonJsonReader.Parse(HeroPhysicsJsonText(), "hero_physics.skel", "Characters/hero_physics");
            double[] hz = { 30, 60, 144 };
            double ux0 = double.NaN, ur0 = double.NaN, ar0 = double.NaN;
            bool allSame = true, allCounts = true, allAcc = true; string det = "";
            try
            {
                foreach (double rate in hz)
                {
                    var sk = new Skeleton(data); sk.SetToSetupPose();
                    int frames = (int)Math.Round(rate); double dt = 1.0 / rate;
                    for (int i = 0; i < frames; i++) { sk.AdvancePhysics(dt); sk.UpdateWorldTransform(); }
                    var ps = (PhysicsConstraintInstance)sk.Constraints[0];
                    var pa = (PhysicsConstraintInstance)sk.Constraints[1];
                    double ux = ps.GetOffset(PhysicsChannel.X), ur = ps.GetOffset(PhysicsChannel.Rotate), ar = pa.GetOffset(PhysicsChannel.Rotate);
                    if (double.IsNaN(ux0)) { ux0 = ux; ur0 = ur; ar0 = ar; }
                    allSame &= Math.Abs(ux - ux0) < 1e-4 && Math.Abs(ur - ur0) < 1e-5 && Math.Abs(ar - ar0) < 1e-5;
                    allCounts &= sk.PhysicsStepCount == 120 && sk.PhysicsDroppedStepCount == 0;
                    allAcc &= Math.Abs(sk.PhysicsAccumulator) < 1e-9;
                    det += $"hz{rate}:ux={ux:F5},ur={ur:F5},ar={ar:F5},steps={sk.PhysicsStepCount},drop={sk.PhysicsDroppedStepCount} ";
                }
                bool golden = Near((float)ux0, 40.10361f, 2e-3f) && Near((float)ur0, 0.40104f, 2e-5f) && Near((float)ar0, 0.19789f, 2e-5f)
                    && Near(((PhysicsConstraintInstance)new Skeleton(data).Constraints[0]).GetOffset(PhysicsChannel.Y), 0f, 1e-6f);
                check(allSame && allCounts && allAcc && golden,
                    "SKEL45A Physics 固定子步确定性：hero_physics 的 sway/arm_sway 在 30/60/144Hz 下各 1.0s 均为 120 步、0 丢弃、累加器≈0；ux≈40.10361、rotate≈0.40104、arm rotate offset≈0.19789（arm 实际 Rotation=0.5×u≈0.09895；独立参考/README 值）",
                    det + $"golden={golden}");
            }
            catch (Exception ex) { check(false, "SKEL45A 异常", ex.GetType().Name + ": " + ex.Message); }

            // 单次 AdvancePhysics(1.0)：最多 8 步，其余丢弃并计数；结果 == 手工 8×h。
            try
            {
                var skCap = new Skeleton(data); skCap.SetToSetupPose(); skCap.AdvancePhysics(1.0); skCap.UpdateWorldTransform();
                var psCap = (PhysicsConstraintInstance)skCap.Constraints[0];
                var sk8 = new Skeleton(data); sk8.SetToSetupPose();
                for (int i = 0; i < 8; i++) { sk8.AdvancePhysics(1.0 / 120.0); sk8.UpdateWorldTransform(); }
                var ps8 = (PhysicsConstraintInstance)sk8.Constraints[0];
                bool ok = skCap.PhysicsStepCount == 8 && skCap.PhysicsDroppedStepCount == 112 && Math.Abs(skCap.PhysicsAccumulator) < 1e-9
                    && Near(psCap.GetOffset(PhysicsChannel.X), ps8.GetOffset(PhysicsChannel.X), 1e-6f)
                    && Near(psCap.GetOffset(PhysicsChannel.Rotate), ps8.GetOffset(PhysicsChannel.Rotate), 1e-7f)
                    && sk8.PhysicsStepCount == 8 && sk8.PhysicsDroppedStepCount == 0;
                check(ok, "SKEL45B Physics 最大步数/防死亡螺旋：单次 AdvancePhysics(1.0)→8 步+丢弃 112 步（累计120-8）+累加器≈0；偏移==手工 8×h；手工 8×h 无丢弃",
                    $"cap steps={skCap.PhysicsStepCount} drop={skCap.PhysicsDroppedStepCount} acc={skCap.PhysicsAccumulator:F8} ux={psCap.GetOffset(PhysicsChannel.X):F6}/{ps8.GetOffset(PhysicsChannel.X):F6}");
            }
            catch (Exception ex) { check(false, "SKEL45B 异常", ex.GetType().Name + ": " + ex.Message); }

            // dt≤0 / NaN / ∞ 不推进、不清状态
            try
            {
                var sk = new Skeleton(data); sk.SetToSetupPose();
                sk.AdvancePhysics(0.01); sk.UpdateWorldTransform(); int st = sk.PhysicsStepCount; float u0 = ((PhysicsConstraintInstance)sk.Constraints[0]).GetOffset(PhysicsChannel.X);
                sk.AdvancePhysics(0.0); sk.AdvancePhysics(-1.0); sk.AdvancePhysics(double.NaN); sk.AdvancePhysics(double.PositiveInfinity); sk.UpdateWorldTransform();
                bool ok = sk.PhysicsStepCount == st && Near(((PhysicsConstraintInstance)sk.Constraints[0]).GetOffset(PhysicsChannel.X), u0, 1e-7f);
                check(ok, "SKEL45C Physics 非法 dt：0/负/NaN/∞ 不推进、不改变偏移/步数", $"steps={st}->{sk.PhysicsStepCount} u={u0:F6}");
            }
            catch (Exception ex) { check(false, "SKEL45C 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        private static string PhysicsDoc(string cons) => ConstraintDoc("{\"name\":\"root\"},{\"name\":\"b\",\"parent\":\"root\",\"x\":10,\"y\":20}", cons);

        private static void PhysicsBehaviorChecks(Action<bool, string, string> check)
        {
            // limit + reset
            try
            {
                var d = SkeletonJsonReader.Parse(PhysicsDoc("{\"type\":\"physics\",\"name\":\"p\",\"bone\":\"b\",\"x\":true,\"strength\":100,\"damping\":10,\"gravity\":[1000,0],\"limit\":20}"), "lim.skel", "L");
                var sk = new Skeleton(d); sk.SetToSetupPose();
                for (int i = 0; i < 240; i++) { sk.AdvancePhysics(1.0 / 120.0); sk.UpdateWorldTransform(); }
                var p = (PhysicsConstraintInstance)sk.Constraints[0]; var b = sk.FindBone("b")!;
                bool clamped = Near(p.GetOffset(PhysicsChannel.X), 20f, 1e-4f) && Near(b.X, 30f, 1e-4f) && Near(p.GetVelocity(PhysicsChannel.X), 0f, 1e-6f);
                sk.ResetPhysicsState(); sk.UpdateWorldTransform();
                bool reset = Near(p.GetOffset(PhysicsChannel.X), 0f) && Near(b.X, 10f, 1e-5f) && sk.PhysicsStepCount == 0 && Math.Abs(sk.PhysicsAccumulator) < 1e-12;
                check(clamped && reset, "SKEL46A Physics limit 钳制/速度清零：gravity[1000,0]→target 1000，limit 20 → u=20、b.X=30、ω=0；ResetPhysicsState→u=0、b.X=10（base）、步数0", $"clamped={clamped} reset={reset} u={p.GetOffset(PhysicsChannel.X):F4} bx={b.X:F4}");
            }
            catch (Exception ex) { check(false, "SKEL46A 异常", ex.GetType().Name + ": " + ex.Message); }

            // mix=0.25：偏移仍按全量 u 积分，写回只加 mix×u。
            try
            {
                var d = SkeletonJsonReader.Parse(PhysicsDoc("{\"type\":\"physics\",\"name\":\"p\",\"bone\":\"b\",\"x\":true,\"strength\":100,\"damping\":10,\"gravity\":[100,0],\"mix\":0.25,\"limit\":1000}"), "mix.skel", "M");
                var sk = new Skeleton(d); sk.SetToSetupPose();
                for (int i = 0; i < 120; i++) { sk.AdvancePhysics(1.0 / 120.0); sk.UpdateWorldTransform(); }
                var p = (PhysicsConstraintInstance)sk.Constraints[0]; var b = sk.FindBone("b")!;
                bool ok = Near(p.GetOffset(PhysicsChannel.X), 100.25903f, 2e-3f) && Near(b.X, 35.06476f, 3e-3f);
                check(ok, "SKEL46B Physics mix：mix=0.25 时 u 仍按全量弹簧积分（≈100.25903），写回 b.X=10+0.25u≈35.06476", $"ux={p.GetOffset(PhysicsChannel.X):F5} bx={b.X:F5}");
            }
            catch (Exception ex) { check(false, "SKEL46B 异常", ex.GetType().Name + ": " + ex.Message); }

            // 幂等 + SetToSetupPose 保留 u/ω（每帧 state.Apply 兼容）
            try
            {
                var d = SkeletonJsonReader.Parse(PhysicsDoc("{\"type\":\"physics\",\"name\":\"p\",\"bone\":\"b\",\"x\":true,\"strength\":100,\"damping\":10,\"gravity\":[100,0],\"limit\":1000}"), "idem.skel", "I");
                var sk = new Skeleton(d); sk.SetToSetupPose();
                for (int i = 0; i < 12; i++) { sk.AdvancePhysics(1.0 / 120.0); sk.UpdateWorldTransform(); }
                var p = (PhysicsConstraintInstance)sk.Constraints[0]; var b = sk.FindBone("b")!;
                float u = p.GetOffset(PhysicsChannel.X); float x1 = b.X; int pv = sk.PoseVersion;
                sk.UpdateWorldTransform(); sk.UpdateWorldTransform();
                bool idem = Near(b.X, x1, 1e-6f) && Near(p.GetOffset(PhysicsChannel.X), u, 1e-6f) && sk.PoseVersion == pv + 2;
                sk.SetToSetupPose(); sk.UpdateWorldTransform();
                bool keep = Near(p.GetOffset(PhysicsChannel.X), u, 1e-6f) && Near(b.X, 10f + u, 1e-4f);
                check(idem && keep, "SKEL46C Physics 幂等/姿态重捕获：重复 UpdateWorldTransform 不叠加偏移；SetToSetupPose 保留 u/ω，重捕获 base 后 b.X=10+u", $"idem={idem} keep={keep} u={u:F5} x1={x1:F5} x2={b.X:F5}");
            }
            catch (Exception ex) { check(false, "SKEL46C 异常", ex.GetType().Name + ": " + ex.Message); }

            // 惯性：父骨突然平移 → 第2帧目标受 −父加速度×inertia/mass；无惯性对照为 0。
            try
            {
                string cons = "{\"type\":\"physics\",\"name\":\"p\",\"bone\":\"b\",\"x\":true,\"strength\":100,\"damping\":10,\"inertia\":1,\"mass\":1,\"limit\":20}";
                string cons0 = cons.Replace("\"inertia\":1", "\"inertia\":0");
                var d = SkeletonJsonReader.Parse(PhysicsDoc(cons), "iner.skel", "I");
                var d0 = SkeletonJsonReader.Parse(PhysicsDoc(cons0), "iner0.skel", "I0");
                var sk = new Skeleton(d); sk.SetToSetupPose(); var root = sk.FindBone("root")!; var b = sk.FindBone("b")!; var p = (PhysicsConstraintInstance)sk.Constraints[0];
                sk.AdvancePhysics(1.0 / 60.0); sk.UpdateWorldTransform();
                root.X = 100f; sk.AdvancePhysics(1.0 / 60.0); sk.UpdateWorldTransform();
                bool f2 = Near(p.GetOffset(PhysicsChannel.X), -20f, 1e-4f) && Near(b.X, -10f, 1e-4f);
                sk.AdvancePhysics(1.0 / 60.0); sk.UpdateWorldTransform();
                bool f3 = Near(p.GetOffset(PhysicsChannel.X), 20f, 1e-3f) && Near(b.X, 30f, 1e-3f);
                var sk0 = new Skeleton(d0); sk0.SetToSetupPose(); var root0 = sk0.FindBone("root")!; var b0 = sk0.FindBone("b")!; var p0 = (PhysicsConstraintInstance)sk0.Constraints[0];
                sk0.AdvancePhysics(1.0 / 60.0); sk0.UpdateWorldTransform(); root0.X = 100f; sk0.AdvancePhysics(1.0 / 60.0); sk0.UpdateWorldTransform(); sk0.AdvancePhysics(1.0 / 60.0); sk0.UpdateWorldTransform();
                bool ctrl = Near(p0.GetOffset(PhysicsChannel.X), 0f, 1e-6f) && Near(b0.X, 10f, 1e-5f);
                check(f2 && f3 && ctrl, "SKEL46D Physics 惯性：父骨位移 0→100→停 三帧，inertia=1/mass=1 时第2帧 u=-20、第3帧 u≈+20（受 limit 20）；inertia=0 对照 u=0、b.X=10", $"f2={f2} f3={f3} ctrl={ctrl} u2={p.GetOffset(PhysicsChannel.X):F3} bx={b.X:F3}");
            }
            catch (Exception ex) { check(false, "SKEL46D 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        // ==================== P3a-2b 约束 mix 时间轴 ====================
        private static string WithAnimations(string json, string animationsJson)
        {
            int i = json.LastIndexOf('}');
            return json.Substring(0, i).TrimEnd() + ",\"animations\":" + animationsJson + "}";
        }

        // ==================== 2026-12-21：atlas rotate:90 ====================
        private static void AtlasRotateChecks(Action<bool, string, string> check)
        {
            try
            {
                const string atlasText = "rotpage\nsize: 100, 100\nfilter: Linear,Linear\nrepeat: none\nrot\n  rotate: true\n  xy: 10, 20\n  size: 30, 40\n  orig: 30, 40\n  offset: 0, 0\n  index: -1\n";
                SkeletonAtlas atlas = SkeletonAtlasParser.Parse(atlasText, "rot.skatlas");
                bool regOk = atlas.TryGetRegion("rot", out StoneEngine.Skeletal.AtlasRegion? reg) && reg != null && reg.Rotate && reg.Width == 30 && reg.Height == 40;
                string doc = "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"rot.skatlas\"},\"bones\":[{\"name\":\"root\"}],\"slots\":[{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"body\"}],\"skins\":[{\"name\":\"default\",\"attachments\":{\"s\":{\"body\":{\"type\":\"region\",\"path\":\"rot\",\"width\":30,\"height\":40}}}}]}";
                SkeletonData d = SkeletonJsonReader.Parse(doc, "rot.skel", "rot");
                var sk = new Skeleton(d, atlas);
                var ra = sk.FindSlot("s")!.CurrentAttachment as RegionAttachment;
                var uv = ra?.UVs;
                bool uvOk = uv != null && uv.Count == 4
                    && Near(uv[0].X, 0.1f) && Near(uv[0].Y, 0.5f)
                    && Near(uv[1].X, 0.1f) && Near(uv[1].Y, 0.2f)
                    && Near(uv[2].X, 0.5f) && Near(uv[2].Y, 0.2f)
                    && Near(uv[3].X, 0.5f) && Near(uv[3].Y, 0.5f);
                check(regOk && uvOk, "SKEL51 atlas rotate 90：parser 接受 rotate:true（w30×h40，页面占位 h×w），RegionAttachment TL/TR/BR/BL 页 UV=(0.1,0.5)/(0.1,0.2)/(0.5,0.2)/(0.5,0.5)",
                    $"reg={regOk} uv={uvOk} TL=({uv?[0].X:F2},{uv?[0].Y:F2}) TR=({uv?[1].X:F2},{uv?[1].Y:F2}) BR=({uv?[2].X:F2},{uv?[2].Y:F2}) BL=({uv?[3].X:F2},{uv?[3].Y:F2})");
            }
            catch (Exception ex) { check(false, "SKEL51 atlas rotate 异常", ex.GetType().Name + ": " + ex.Message); }
        }

        private static void ConstraintTimelineChecks(Action<bool, string, string> check)
        {
            // SKEL47A — 1 骨 IK mix 时间轴：0→1→0 于 .5 到顶；mix 0.5 → rotation 10°。
            try
            {
                string doc = WithAnimations(Ik1Doc(40, 20), "{\"tmix\":{\"constraints\":{\"ik1\":{\"mix\":[{\"time\":0,\"value\":0},{\"time\":0.5,\"value\":1},{\"time\":1,\"value\":0}]}}}}");
                var d = SkeletonJsonReader.Parse(doc, "ikmix.skel", "M"); var an = d.Animations["tmix"];
                bool parse = an.ConstraintTimelineCount == 1 && an.Timelines.OfType<ConstraintMixTimeline>().Count() == 1 && an.Duration == 1.0 && an.KeyframeCount == 3
                    && an.Timelines.OfType<ConstraintMixTimeline>().First().ConstraintName == "ik1" && an.Timelines.OfType<ConstraintMixTimeline>().First().Channel == ConstraintMixChannel.Mix;
                var sk = new Skeleton(d); var st = new SkeletalAnimationState(d); st.SetAnimation("tmix", false); var aim = sk.FindBone("aim")!;
                st.Seek(0.0); st.Apply(sk); sk.UpdateWorldTransform(); float r0 = aim.Rotation;
                st.Seek(0.25); st.Apply(sk); sk.UpdateWorldTransform(); float r25 = aim.Rotation;
                st.Seek(0.5); st.Apply(sk); sk.UpdateWorldTransform(); float r50 = aim.Rotation;
                st.Seek(0.75); st.Apply(sk); sk.UpdateWorldTransform(); float r75 = aim.Rotation;
                st.Seek(1.0); st.Apply(sk); sk.UpdateWorldTransform(); float r100 = aim.Rotation;
                bool ok = NearDeg(r0, 20f) && NearDeg(r25, 10f) && NearDeg(r50, 0f) && NearDeg(r75, 10f) && NearDeg(r100, 20f)
                    && Near(sk.FindBone("aim")!.X, 10f) && Near(sk.FindBone("aim")!.Y, 20f);
                check(parse && ok, "SKEL47A IK mix 时间轴：ik1.mix 0→1→0（t=0/.5/1），ConstraintTimelineCount=1/Duration1/KeyFrame3；aim.Rotation 20/10/0/10/20°（mix .5 线性）", $"parse={parse} r=({ToDeg(r0):F2},{ToDeg(r25):F2},{ToDeg(r50):F2},{ToDeg(r75):F2},{ToDeg(r100):F2})");
            }
            catch (Exception ex) { check(false, "SKEL47A 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL47B — Transform 四 mix 时间轴：rotateMix/translateMix 0→1；x 偏移 20 → t=.5 Rotation=15°、X=10。
            try
            {
                string tf = "{\"type\":\"transform\",\"name\":\"tf\",\"source\":\"arm\",\"bones\":[\"hand\"],\"rotation\":30,\"x\":20,\"rotateMix\":0,\"translateMix\":0,\"scaleMix\":0,\"shearMix\":0,\"local\":true,\"relative\":false}";
                string an = "{\"t\":{\"constraints\":{\"tf\":{\"rotateMix\":[{\"time\":0,\"value\":0},{\"time\":1,\"value\":1}],\"translateMix\":[{\"time\":0,\"value\":0},{\"time\":1,\"value\":1}],\"scaleMix\":[{\"time\":0,\"value\":0}],\"shearMix\":[{\"time\":0,\"value\":0}]}}}}";
                var d = SkeletonJsonReader.Parse(WithAnimations(ConstraintDoc(IkBones, tf), an), "tfmix.skel", "T"); var a = d.Animations["t"];
                bool parse = a.ConstraintTimelineCount == 4 && a.Duration == 1.0 && a.KeyframeCount == 6;
                var sk = new Skeleton(d); var st = new SkeletalAnimationState(d); st.SetAnimation("t", false); var hand = sk.FindBone("hand")!;
                st.Seek(0.5); st.Apply(sk); sk.UpdateWorldTransform();
                bool ok = NearDeg(hand.Rotation, 15f, 2e-3f) && Near(hand.X, 30f, 2e-3f) && Near(hand.ScaleX, 1f, 1e-4f) && Near(hand.ShearY, 0f, 1e-4f);
                check(parse && ok, "SKEL47B Transform 四 mix 时间轴：ConstraintTimelineCount=4/Duration1/KeyFrame6；t=.5 rotateMix=.5→Rotation 15°，translateMix=.5（base hand.X=40, desired=20）→X=30；scale/shear mix=0 保留", $"parse={parse} rot={ToDeg(hand.Rotation):F2} x={hand.X:F2} sx={hand.ScaleX:F3}");
            }
            catch (Exception ex) { check(false, "SKEL47B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL47C — Path mix 时间轴：t=.5 translateMix=.25、rotateMix=.5；t=1 translate=.5/rotate=1。
            try
            {
                string an = "{\"p\":{\"constraints\":{\"path_main\":{\"rotateMix\":[{\"time\":0,\"value\":0},{\"time\":1,\"value\":1}],\"translateMix\":[{\"time\":0,\"value\":0},{\"time\":1,\"value\":0.5}]}}}}";
                var d = SkeletonJsonReader.Parse(WithAnimations(HeroPathJsonText(), an), "pathmix.skel", "P");
                var sk = new Skeleton(d); var st = new SkeletalAnimationState(d); st.SetAnimation("p", false);
                var b1 = sk.FindBone("b1")!; var b2 = sk.FindBone("b2")!;
                st.Seek(0.0); st.Apply(sk); sk.UpdateWorldTransform();
                bool zero = Near(b1.X, 0f, 1e-5f) && Near(b1.Y, 0f, 1e-5f) && NearDeg(b1.Rotation, 0f, 1e-4f);
                st.Seek(0.5); st.Apply(sk); sk.UpdateWorldTransform();
                bool half = Near(b1.X, 3.53915f, 2e-3f) && Near(b1.Y, 4.81738f, 2e-3f) && NearDeg(b1.Rotation, 21.07835f, 0.01f)
                    && Near(b2.X, 8.842825f, 2e-3f) && Near(b2.Y, 7.42045f, 2e-3f) && NearDeg(b2.Rotation, 3.92285f, 0.01f);
                st.Seek(1.0); st.Apply(sk); sk.UpdateWorldTransform();
                bool full = Near(b1.X, 7.0783f, 2e-3f) && Near(b1.Y, 9.63475f, 2e-3f) && NearDeg(b1.Rotation, 42.1567f, 0.01f);
                check(zero && half && full, "SKEL47C Path mix 时间轴：t=0 rotate/translate mix=0 → 骨全 setup；t=.5 translate=.25、rotate=.5 → b1=(3.53915,4.81738)/21.07835°，b2=(8.842825,7.42045)/3.92285°；t=1 translate=.5 → b1=(7.0783,9.63475)/42.1567°", $"zero={zero} half={half} full={full} b1=({b1.X:F4},{b1.Y:F4},{ToDeg(b1.Rotation):F2})");
            }
            catch (Exception ex) { check(false, "SKEL47C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL47D — Physics mix 时间轴：sway.mix=.5、arm_sway.mix=.25；一步后写回按 mix 比例。
            try
            {
                string an = "{\"p\":{\"constraints\":{\"sway\":{\"mix\":[{\"time\":0,\"value\":0.5}]},\"arm_sway\":{\"mix\":[{\"time\":0,\"value\":0.25}]}}}}";
                var d = SkeletonJsonReader.Parse(WithAnimations(HeroPhysicsJsonText(), an), "phymix.skel", "P");
                var sk = new Skeleton(d); var st = new SkeletalAnimationState(d); st.SetAnimation("p", false); st.Seek(0); st.Apply(sk);
                var p0 = (PhysicsConstraintInstance)sk.Constraints[0]; var p1 = (PhysicsConstraintInstance)sk.Constraints[1];
                sk.AdvancePhysics(1.0 / 120.0); sk.UpdateWorldTransform();
                bool mixv = Near(p0.GetEffectiveMix(ConstraintMixChannel.Mix), 0.5f, 1e-6f) && Near(p1.GetEffectiveMix(ConstraintMixChannel.Mix), 0.25f, 1e-6f)
                    && p0.GetMixOverride(ConstraintMixChannel.Mix) != null;
                bool ok = Near(sk.FindBone("swing")!.X, 50.138889f, 1e-3f) && Near(sk.FindBone("swing")!.Rotation, 0.001389f, 1e-5f)
                    && Near(sk.FindBone("arm")!.Rotation, 0.0001736f, 1e-5f);
                check(mixv && ok, "SKEL47D Physics mix 时间轴：sway.mix=.5/arm_sway.mix=.25；一步 uRot=.002778(sway)/.000694(arm)，写回 swing.X≈50.138889、swing.Rotation≈.001389、arm.Rotation≈.0001736", $"mixv={mixv} ok={ok} swingX={sk.FindBone("swing")!.X:F5} srot={sk.FindBone("swing")!.Rotation:F7} arot={sk.FindBone("arm")!.Rotation:F7} ux={p0.GetOffset(PhysicsChannel.Rotate):F6}/{p1.GetOffset(PhysicsChannel.Rotate):F6}");
            }
            catch (Exception ex) { check(false, "SKEL47D 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL47E — 多轨链：A(const mix0)→B(const mix1) 交叉淡化 .5 → effective mix .5、aim.Rotation=10°；纯 A 为 20°。
            try
            {
                string an = "{\"a\":{\"constraints\":{\"ik1\":{\"mix\":[{\"time\":0,\"value\":0}]}}},\"b\":{\"constraints\":{\"ik1\":{\"mix\":[{\"time\":0,\"value\":1}]}}}}";
                var d = SkeletonJsonReader.Parse(WithAnimations(Ik1Doc(40, 20), an), "conchain.skel", "C");
                var sk = new Skeleton(d); var st = new SkeletalAnimationState(d); var aim = sk.FindBone("aim")!; var inst = sk.Constraints[0];
                st.SetAnimation(0, "a", true); st.Seek(0); st.Apply(sk); sk.UpdateWorldTransform(); bool pureA = NearDeg(aim.Rotation, 20f);
                st.SetAnimation(0, "b", true, 1f); st.Update(0.5); st.Apply(sk); sk.UpdateWorldTransform();
                bool chain = Near(inst.GetEffectiveMix(ConstraintMixChannel.Mix), 0.5f, 1e-4f) && NearDeg(aim.Rotation, 10f, 0.02f);
                check(pureA && chain, "SKEL47E 约束 mix 多轨链：A(mix0) 纯放→aim20°；SetAnimation(0,B,true,mix1)+Update(.5)→effective mix=.5、aim.Rotation=10°（anchor 链式混合）", $"pureA={pureA} chain={chain} eff={inst.GetEffectiveMix(ConstraintMixChannel.Mix):F3} rot={ToDeg(aim.Rotation):F2}");
            }
            catch (Exception ex) { check(false, "SKEL47E 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL47J — 2026-12-21：IK 非 mix 属性时间轴（softness 数值 + bendPositive 离散 bool）。
            try
            {
                string ik2 = Ik2Doc(60, 0, ",\"bendPositive\":true,\"softness\":0");
                string an = "{\"t\":{\"constraints\":{\"ik2\":{\"bendPositive\":[{\"time\":0,\"value\":true},{\"time\":1,\"value\":false}],\"softness\":[{\"time\":0,\"value\":0},{\"time\":1,\"value\":100}]}}}}";
                var d = SkeletonJsonReader.Parse(WithAnimations(ik2, an), "ikprop.skel", "P");
                var anD = d.Animations["t"];
                bool parse = anD.ConstraintTimelineCount == 2 && anD.Timelines.OfType<ConstraintPropertyTimeline>().Count() == 2 && anD.Duration == 1.0 && anD.KeyframeCount == 4;
                var sk = new Skeleton(d); var st = new SkeletalAnimationState(d); st.SetAnimation("t", false);
                var inst = (IkConstraintInstance)sk.Constraints[0]; var arm = sk.FindBone("arm")!;
                st.Seek(0.5); st.Apply(sk); sk.UpdateWorldTransform();
                float s50 = inst.EffectiveSoftness; bool b50 = inst.EffectiveBendPositive; float rot50 = arm.Rotation;
                st.Seek(1.0); st.Apply(sk); sk.UpdateWorldTransform();
                float s100 = inst.EffectiveSoftness; bool b100 = inst.EffectiveBendPositive; float rot100 = arm.Rotation;
                bool ok = Near(s50, 50f, 1e-4f) && Near(s100, 100f, 1e-4f) && b50 && !b100 && rot50 > 0.001f && rot100 < -0.001f;
                check(parse && ok, "SKEL47J IK 非 mix 属性时间轴：softness 0→100 在 t=.5 为 50；bendPositive 离散 true→false（t=.5 true 手臂正角，t=1 false 手臂负角）；ConstraintTimelineCount=2/Duration1/KeyFrame4",
                    $"parse={parse} s50={s50:F2} s100={s100:F2} b50={b50} b100={b100} rot50={ToDeg(rot50):F2}° rot100={ToDeg(rot100):F2}°");
            }
            catch (Exception ex) { check(false, "SKEL47J 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL47K — 2026-12-21：Path position/spacing 时间轴与直接改 Data 值等价（求解器读取 override）。
            try
            {
                string basePath = HeroPathJsonText();
                string an = "{\"p\":{\"constraints\":{\"path_main\":{\"position\":[{\"time\":0,\"value\":0},{\"time\":1,\"value\":0.5}],\"spacing\":[{\"time\":0,\"value\":24},{\"time\":1,\"value\":0}]}}}}";
                var dT = SkeletonJsonReader.Parse(WithAnimations(basePath, an), "pathprop.skel", "P");
                var anD = dT.Animations["p"];
                bool parse = anD.ConstraintTimelineCount == 2 && anD.Timelines.OfType<ConstraintPropertyTimeline>().Count() == 2 && anD.Duration == 1.0 && anD.KeyframeCount == 4;
                var sk = new Skeleton(dT); var st = new SkeletalAnimationState(dT); st.SetAnimation("p", false); st.Seek(0.5); st.Apply(sk); sk.UpdateWorldTransform();
                var inst = (PathConstraintInstance)sk.Constraints[0];
                bool eff = Near(inst.EffectivePosition, 0.25f, 1e-5f) && Near(inst.EffectiveSpacing, 12f, 1e-5f);
                string baseCtl = basePath.Replace("\"position\": 0, \"spacing\": 24", "\"position\": 0.25, \"spacing\": 12");
                bool changed = baseCtl != basePath;
                var dC = SkeletonJsonReader.Parse(baseCtl, "pathctl.skel", "P");
                var skC = new Skeleton(dC); skC.SetToSetupPose(); skC.UpdateWorldTransform();
                bool same = true;
                foreach (string bn in new[] { "b0", "b1", "b2" })
                {
                    var a = sk.FindBone(bn)!; var b = skC.FindBone(bn)!;
                    same &= Near(a.X, b.X, 2e-4f) && Near(a.Y, b.Y, 2e-4f) && Near(a.Rotation, b.Rotation, 2e-5f);
                }
                check(parse && eff && changed && same, "SKEL47K Path position/spacing 时间轴：t=.5 position=.25、spacing=12（覆盖 Data 0/24）；b0/b1/b2 姿态与直接改 Data 值等价",
                    $"parse={parse} eff={eff} changed={changed} same={same} pos={inst.EffectivePosition} sp={inst.EffectiveSpacing}");
            }
            catch (Exception ex) { check(false, "SKEL47K 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL47F — 错误码
            string ikDoc = Ik1Doc(40, 20);
            ExpectSkelError(check, "SKEL47F IK 时间轴未知通道 rotateMix → UNKNOWN_FIELD@animations.a.constraints.ik1.rotateMix",
                WithAnimations(ikDoc, "{\"a\":{\"constraints\":{\"ik1\":{\"rotateMix\":[{\"time\":0,\"value\":0.5}]}}}}"), "UNKNOWN_FIELD", "animations.a.constraints.ik1.rotateMix");
            ExpectSkelError(check, "SKEL47G IK mix 值越界 1.5 → VALUE_OUT_OF_RANGE@animations.a.constraints.ik1.mix[0].value",
                WithAnimations(ikDoc, "{\"a\":{\"constraints\":{\"ik1\":{\"mix\":[{\"time\":0,\"value\":1.5}]}}}}"), "VALUE_OUT_OF_RANGE", "animations.a.constraints.ik1.mix[0].value");
            ExpectSkelError(check, "SKEL47H IK mix 非数组 → TYPE_MISMATCH@animations.a.constraints.ik1.mix",
                WithAnimations(ikDoc, "{\"a\":{\"constraints\":{\"ik1\":{\"mix\":5}}}}"), "TYPE_MISMATCH", "animations.a.constraints.ik1.mix");
            ExpectSkelError(check, "SKEL47I 动画 constraints 非对象 → TYPE_MISMATCH@animations.a.constraints",
                WithAnimations(ikDoc, "{\"a\":{\"constraints\":[]}}"), "TYPE_MISMATCH", "animations.a.constraints");
        }

        // ==================== P3a-2b LinkedMesh ====================
        private static void LinkedMeshChecks(Action<bool, string, string> check)
        {
            const string BaseMesh = "{\"type\":\"mesh\",\"path\":\"cloak\",\"uvs\":[0,0,0.5,0,0.5,1],\"triangles\":[0,1,2],\"vertices\":[{\"x\":0,\"y\":0},{\"x\":20,\"y\":0},{\"x\":10,\"y\":20}]}";
            string Doc(string mAtts) => "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero_mesh.atlas\"},\"bones\":[{\"name\":\"root\"}],"
                + "\"slots\":[{\"name\":\"m\",\"bone\":\"root\",\"attachment\":\"base\"}],\"skins\":[{\"name\":\"default\",\"attachments\":{\"m\":{" + mAtts + "}}}]}";
            try
            {
                string doc = "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero_mesh.atlas\"},\"bones\":[{\"name\":\"root\"}],"
                    + "\"slots\":[{\"name\":\"m\",\"bone\":\"root\",\"attachment\":\"base\"},{\"name\":\"s2\",\"bone\":\"root\",\"attachment\":\"far\"}],\"skins\":["
                    + "{\"name\":\"alt\",\"attachments\":{\"m\":{\"altlink\":{\"type\":\"linkedmesh\",\"path\":\"cloak_alt\",\"parentSlot\":\"m\",\"parentAttachment\":\"base\"}}}},"
                    + "{\"name\":\"default\",\"attachments\":{\"m\":{\"base\":" + BaseMesh + ",\"alias\":{\"type\":\"linkedmesh\",\"path\":\"cloak_alt\",\"parentSlot\":\"m\",\"parentAttachment\":\"base\",\"color\":\"ff8040ff\",\"width\":32,\"height\":32},\"alias2\":{\"type\":\"linkedmesh\",\"path\":\"badge\",\"parentAttachment\":\"alias\"}},"
                    + "\"s2\":{\"far\":{\"type\":\"linkedmesh\",\"path\":\"badge\",\"parentSlot\":\"m\",\"parentAttachment\":\"base\"}}}}"
                    + "]}";
                var d = SkeletonJsonReader.Parse(doc, "linked.skel", "L");
                var atlas = SkeletonAtlasParser.Parse(HeroMeshAtlasText(), "hero_mesh.atlas.skatlas");
                bool resolved = d.TryGetAttachmentData("m", "alias", out var adA) && adA is MeshAttachmentData alias
                    && alias.Path == "cloak_alt" && alias.Color == new Color(255, 128, 64, 255) && Near(alias.Width, 32f) && Near(alias.Height, 32f)
                    && alias.VertexCount == 3 && alias.Triangles.SequenceEqual(new[] { 0, 1, 2 }) && alias.Uvs.SequenceEqual(new[] { 0f, 0f, 0.5f, 0f, 0.5f, 1f });
                bool chain = d.TryGetAttachmentData("m", "alias2", out var adB) && adB is MeshAttachmentData a2 && a2.Path == "badge"
                    && a2.Color == new Color(255, 128, 64, 255) && a2.VertexCount == 3;
                bool far = d.TryGetAttachmentData("s2", "far", out var adF) && adF is MeshAttachmentData fa && fa.Path == "badge" && fa.Color == Color.White;
                bool alt = d.TryGetSkin("alt", out var altSkin) && altSkin.TryGetAttachmentData("m", "altlink", out var adL) && adL is MeshAttachmentData al && al.Path == "cloak_alt" && al.Color == Color.White;
                bool req = d.RequiredAtlasRegions.Contains("cloak_alt") && d.RequiredAtlasRegions.Contains("cloak") && d.RequiredAtlasRegions.Contains("badge");
                check(resolved && chain && far && alt && req, "SKEL48A LinkedMesh 解析/克隆：alias(父 base→cloak_alt,color ff8040ff,32×32)、alias2(链式父 alias→badge, 继承色)、far(跨 slot 父 m/base→badge)、alt.altlink(alt 先于 default 仍解析→cloak_alt/白)；几何/UV/tri 继承、RequiredAtlasRegions 含三区域", $"resolved={resolved} chain={chain} far={far} alt={alt} req={req}");

                var sk = new Skeleton(d, atlas); var m = sk.FindSlot("m")!; var s2 = sk.FindSlot("s2")!;
                var baseMesh = (MeshAttachment)m.CurrentAttachment!; var baseW = baseMesh.WorldVertices(m);
                m.SetAttachment("alias"); var aliasRt = (MeshAttachment)m.CurrentAttachment!; var aliasW = aliasRt.WorldVertices(m);
                bool sameVerts = aliasRt.VertexCount == 3 && NearV(aliasW[0], baseW[0], 1e-5f) && NearV(aliasW[1], baseW[1], 1e-5f) && NearV(aliasW[2], baseW[2], 1e-5f);
                bool rtOk = sameVerts && aliasRt.Path == "cloak_alt" && aliasRt.Color == new Color(255, 128, 64, 255);
                m.SetAttachment("alias2"); var a2Rt = (MeshAttachment)m.CurrentAttachment!; bool chainRt = a2Rt.Path == "badge" && a2Rt.VertexCount == 3 && NearV(a2Rt.WorldVertices(m)[2], baseW[2], 1e-5f);
                bool altSkinSet = sk.SetSkin("alt"); m.SetAttachment("altlink");
                bool altSet = altSkinSet && m.CurrentAttachment is MeshAttachment altRt && altRt.Path == "cloak_alt" && altRt.Color == Color.White && NearV(altRt.WorldVertices(m)[1], baseW[1], 1e-5f);
                check(rtOk && chainRt && altSet, "SKEL48B LinkedMesh 运行时：SetAttachment(alias/alias2/alt.altlink) 得 MeshAttachment，世界顶点与父 base 相同（同 slot/bone）、路径/颜色各自生效；链式 alias2 同；alt skin 解析成功", $"rt={rtOk} chainRt={chainRt} alt={altSet}");

                sk.SetSkin("default"); m.SetAttachment("alias"); var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                bool render = input.DrawItemCount == 2 && input.MeshItemCount == 2 && input.DrawItems[0].RegionName == "cloak_alt" && input.DrawItems[0].PageIndex == 1
                    && input.DrawItems[1].RegionName == "badge" && input.DrawItems[1].PageIndex == 0 && fb.VertexCount == 6 && fb.IndexCount == 6 && fb.TriangleCount == 2 && fb.SegmentCount == 2;
                check(render, "SKEL48C LinkedMesh 渲染：m(alias→cloak_alt page1) + s2(far→badge page0) → 2 mesh items / 6v / 6i / 2tri / 2 段（每段 3v/3i）", $"render={render} items={input.DrawItemCount} v={fb.VertexCount} i={fb.IndexCount} seg={fb.SegmentCount}");
            }
            catch (Exception ex) { check(false, "SKEL48 异常", ex.GetType().Name + ": " + ex.Message); }

            string L(string atts) => Doc("\"base\":" + BaseMesh + "," + atts);
            ExpectSkelError(check, "SKEL48D linkedmesh 缺 parentAttachment → MISSING_FIELD", L("\"bad\":{\"type\":\"linkedmesh\"}"), "MISSING_FIELD", "bad.parentAttachment");
            ExpectSkelError(check, "SKEL48E linkedmesh 父不存在 → REF_NOT_FOUND@...bad.parentAttachment", L("\"bad\":{\"type\":\"linkedmesh\",\"parentAttachment\":\"nope\"}"), "REF_NOT_FOUND", "bad.parentAttachment");
            ExpectSkelError(check, "SKEL48F linkedmesh 父不是 mesh → TYPE_MISMATCH@...bad.parentAttachment", L("\"reg\":{\"type\":\"region\",\"path\":\"badge\",\"width\":8,\"height\":8},\"bad\":{\"type\":\"linkedmesh\",\"parentAttachment\":\"reg\"}"), "TYPE_MISMATCH", "bad.parentAttachment");
            ExpectSkelError(check, "SKEL48G linkedmesh parentSlot 不存在 → REF_NOT_FOUND@...bad.parentSlot", L("\"bad\":{\"type\":\"linkedmesh\",\"parentSlot\":\"ghost\",\"parentAttachment\":\"base\"}"), "REF_NOT_FOUND", "bad.parentSlot");
            ExpectSkelError(check, "SKEL48H linkedmesh 循环引用 → VALUE_OUT_OF_RANGE@...a.parentAttachment", L("\"a\":{\"type\":\"linkedmesh\",\"parentAttachment\":\"b\"},\"b\":{\"type\":\"linkedmesh\",\"parentAttachment\":\"a\"}"), "VALUE_OUT_OF_RANGE", "a.parentAttachment");
            ExpectSkelError(check, "SKEL48I linkedmesh 未知字段 → UNKNOWN_FIELD@...bad.foo", L("\"bad\":{\"type\":\"linkedmesh\",\"parentAttachment\":\"base\",\"foo\":1}"), "UNKNOWN_FIELD", "bad.foo");
        }
        // ==================== P3a-2b Clipping ====================
        private const string ClipRegion = "{\"type\":\"region\",\"path\":\"body\",\"width\":8,\"height\":8}";
        private const string ClipQuad = "[{\"x\":0,\"y\":0},{\"x\":30,\"y\":0},{\"x\":30,\"y\":30},{\"x\":0,\"y\":30}]";
        private const string ClipMaskAtt = "{\"type\":\"clipping\",\"endSlot\":\"end\",\"vertices\":" + ClipQuad + "}";

        private static string ClipBaseDoc(string clipAttJson)
        {
            return "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},\"bones\":[{\"name\":\"root\"}],"
                + "\"slots\":[{\"name\":\"before\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"clip\",\"bone\":\"root\",\"attachment\":\"mask\"},{\"name\":\"in1\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"in2\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"end\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"after\",\"bone\":\"root\",\"attachment\":\"body\"}],"
                + "\"skins\":[{\"name\":\"default\",\"attachments\":{\"before\":{\"body\":" + ClipRegion + "},\"clip\":{\"mask\":" + clipAttJson + "},\"in1\":{\"body\":" + ClipRegion + "},\"in2\":{\"body\":" + ClipRegion + "},\"end\":{\"body\":" + ClipRegion + "},\"after\":{\"body\":" + ClipRegion + "}}}]}";
        }

        /// <summary>SKEL49 — Clipping：解析/Slot.Clipping/世界控制点；builder clip 范围（起点之后、endSlot 排除、省略到末尾、空/无效/嵌套）；clip 分段；mask 世界变换；凹多边形三角化；Stencil 回退谓词/状态。</summary>
        private static void ClippingChecks(Action<bool, string, string> check)
        {
            var atlas = SkeletonAtlasParser.Parse(HeroAtlasText(), "hero.atlas.skatlas");
            try
            {
                var d = SkeletonJsonReader.Parse(ClipBaseDoc(ClipMaskAtt), "clip.skel", "Clip");
                var sk = new Skeleton(d, atlas);
                bool att = d.TryGetAttachmentData("clip", "mask", out var ad0) && ad0 is ClippingAttachmentData cad && cad.EndSlot == "end" && cad.VertexCount == 4
                    && NearV(cad.Vertices[0], new Vector2(0f, 0f), 1e-6f) && NearV(cad.Vertices[2], new Vector2(30f, 30f), 1e-6f)
                    && cad.Color == Color.White && cad.Path == "mask" && d.RequiredAtlasRegions.Count == 1 && d.RequiredAtlasRegions[0] == "body";
                var cslot = sk.FindSlot("clip")!; var ca = cslot.Clipping;
                var wv = ca?.WorldVertices(cslot) ?? Array.Empty<Vector2>();
                var cwArr = new Vector2[4]; bool cw = sk.ComputeWorldVertices(1, cwArr);
                bool rt = ca != null && ca.EndSlot == "end" && ca.VertexCount == 4 && cslot.CurrentAttachment == ca && cslot.Attachment == null && cslot.Mesh == null
                    && wv.Length == 4 && NearV(wv[1], new Vector2(30f, 0f), 1e-5f) && NearV(wv[2], new Vector2(30f, 30f), 1e-5f)
                    && cw && NearV(cwArr[3], new Vector2(0f, 30f), 1e-5f) && d.Slots.Count == 6;
                var d2 = SkeletonJsonReader.Parse(ClipBaseDoc("{\"type\":\"clipping\",\"path\":\"cut\",\"color\":\"ff8040ff\",\"vertices\":" + ClipQuad + "}"), "clip2.skel", "Clip2");
                bool att2 = d2.TryGetAttachmentData("clip", "mask", out var ad2) && ad2 is ClippingAttachmentData c2 && c2.EndSlot == null && c2.Path == "cut" && c2.Color == new Color(255, 128, 64, 255);
                check(att && rt && att2,
                    "SKEL49A Clipping 解析/附件：type=clipping（endSlot=end、vertices 4 点、(0,0)/(30,30)、color 白、path 默认=key）；Slot.Clipping/CurrentAttachment 为 ClippingAttachment、Attachment/Mesh=null；世界控制点=顶点；Skeleton.ComputeWorldVertices(1)=true 同值；RequiredAtlasRegions=[body]（不含 clipping）；无 endSlot → null；path=cut/color=ff8040ff 生效",
                    $"att={att} rt={rt} att2={att2} req=[{string.Join(",", d.RequiredAtlasRegions)}]");
            }
            catch (Exception ex) { check(false, "SKEL49A 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL49B — 基础计划：before(-1), in1/in2(0), end/after(-1)；mask 扇 [0,1,2,0,2,3]；3 段（clip 断段）
            try
            {
                var d = SkeletonJsonReader.Parse(ClipBaseDoc(ClipMaskAtt), "clip.skel", "Clip");
                var sk = new Skeleton(d, atlas);
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                bool items = input.DrawItemCount == 5 && string.Join(",", input.DrawItems.Take(5).Select(x => x.SlotName)) == "before,in1,in2,end,after"
                    && input.DrawItems[0].ClipIndex == -1 && input.DrawItems[1].ClipIndex == 0 && input.DrawItems[2].ClipIndex == 0
                    && input.DrawItems[3].ClipIndex == -1 && input.DrawItems[4].ClipIndex == -1
                    && input.NestedClipsIgnored == 0 && input.InvalidClipRanges == 0;
                var m = input.ClipMaskCount == 1 ? input.ClipMasks[0] : default;
                bool mask = input.ClipMaskCount == 1 && m.SlotName == "clip" && m.EndSlot == "end" && m.VertexCount == 4 && m.TriangleCount == 2
                    && m.Triangles != null && m.Triangles.SequenceEqual(new[] { 0, 1, 2, 0, 2, 3 })
                    && m.WorldVertices != null && NearV(m.WorldVertices[0], new Vector2(0f, 0f), 1e-5f) && NearV(m.WorldVertices[1], new Vector2(30f, 0f), 1e-5f)
                    && NearV(m.WorldVertices[2], new Vector2(30f, 30f), 1e-5f) && NearV(m.WorldVertices[3], new Vector2(0f, 30f), 1e-5f);
                bool segs = fb.VertexCount == 20 && fb.IndexCount == 30 && fb.SegmentCount == 3 && fb.ClipCount == 1
                    && fb.SegmentArray[0].ClipIndex == -1 && fb.SegmentArray[0].VertexStart == 0 && fb.SegmentArray[0].VertexCount == 4 && fb.SegmentArray[0].IndexCount == 6
                    && fb.SegmentArray[1].ClipIndex == 0 && fb.SegmentArray[1].VertexStart == 4 && fb.SegmentArray[1].VertexCount == 8 && fb.SegmentArray[1].IndexCount == 12
                    && fb.SegmentArray[2].ClipIndex == -1 && fb.SegmentArray[2].VertexStart == 12 && fb.SegmentArray[2].VertexCount == 8 && fb.SegmentArray[2].IndexCount == 12
                    && fb.ClipMaskArray[0].FirstSegment == 1 && fb.ClipMaskArray[0].SegmentCount == 1
                    && fb.ClipMaskArray[0].VertexCount == 4 && fb.ClipMaskArray[0].WorldVertices != null && NearV(fb.ClipMaskArray[0].WorldVertices[2], new Vector2(30f, 30f), 1e-5f)
                    && fb.NestedClipsIgnored == 0 && fb.InvalidClipRanges == 0;
                check(items && mask && segs,
                    "SKEL49B 基础 clip 计划/分段：slots=[before,clip(mask),in1,in2,end,after] → DrawItems 5（clip 不生成 draw item）SlotName=[before,in1,in2,end,after]、ClipIndex=[-1,0,0,-1,-1]（clipping 之后起、endSlot 排除）；ClipMaskCount=1（SlotName=clip/EndSlot=end/4 点/2 三角 扇[0,1,2,0,2,3]）；fb：20v/30i/3 段 = [-1:4v] [0:8v] [-1:8v]（5 items × 4v；同页同 blend 同采样但 clip 边界拆段）；mask FirstSegment=1/SegmentCount=1",
                    $"items={items} mask={mask} segs={segs} v={fb.VertexCount}/{fb.IndexCount} seg={fb.SegmentCount} clip={fb.ClipCount}");
            }
            catch (Exception ex) { check(false, "SKEL49B 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL49C — endSlot 省略：到 draw order 末尾（in1,in2,end,after 全裁）；2 段
            try
            {
                var d = SkeletonJsonReader.Parse(ClipBaseDoc("{\"type\":\"clipping\",\"vertices\":" + ClipQuad + "}"), "clipopen.skel", "ClipO");
                var sk = new Skeleton(d, atlas);
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                bool ok = input.DrawItemCount == 5 && input.ClipMaskCount == 1 && input.ClipMasks[0].EndSlot == null
                    && input.DrawItems[0].ClipIndex == -1 && input.DrawItems[1].ClipIndex == 0 && input.DrawItems[2].ClipIndex == 0
                    && input.DrawItems[3].ClipIndex == 0 && input.DrawItems[4].ClipIndex == 0
                    && fb.SegmentCount == 2 && fb.SegmentArray[0].ClipIndex == -1 && fb.SegmentArray[0].VertexCount == 4
                    && fb.SegmentArray[1].ClipIndex == 0 && fb.SegmentArray[1].VertexStart == 4 && fb.SegmentArray[1].VertexCount == 16 && fb.SegmentArray[1].IndexCount == 24
                    && fb.ClipMaskArray[0].FirstSegment == 1 && fb.ClipMaskArray[0].SegmentCount == 1 && fb.VertexCount == 20;
                check(ok, "SKEL49C endSlot 省略 → 裁到 draw order 末尾：DrawItems 5、ClipIndex=[-1,0,0,0,0]（end/after 也被裁）、ClipMask[0].EndSlot=null；2 段 = [-1:4v] [0:16v]；20v/30i", $"ok={ok} seg={fb.SegmentCount} clip={input.ClipMaskCount}");
            }
            catch (Exception ex) { check(false, "SKEL49C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL49D — 无效范围/空范围
            try
            {
                var dInv = SkeletonJsonReader.Parse(ClipBaseDoc("{\"type\":\"clipping\",\"endSlot\":\"before\",\"vertices\":" + ClipQuad + "}"), "clipinv.skel", "ClipI");
                var skI = new Skeleton(dInv, atlas);
                var inI = SkeletalRenderDataBuilder.BuildAssemblyInput(skI, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fbI = SkeletalVertexAssembler.Build(inI);
                bool inv = inI.InvalidClipRanges == 1 && inI.NestedClipsIgnored == 0 && inI.ClipMaskCount == 0 && fbI.ClipCount == 0
                    && inI.DrawItems.Take(5).All(x => x.ClipIndex == -1) && fbI.SegmentCount == 1 && fbI.VertexCount == 20
                    && fbI.InvalidClipRanges == 1;
                var dSelf = SkeletonJsonReader.Parse(ClipBaseDoc("{\"type\":\"clipping\",\"endSlot\":\"clip\",\"vertices\":" + ClipQuad + "}"), "clipself.skel", "ClipS");
                var inS = SkeletalRenderDataBuilder.BuildAssemblyInput(new Skeleton(dSelf, atlas), atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                bool self = inS.InvalidClipRanges == 1 && inS.ClipMaskCount == 0;
                var dEmpty = SkeletonJsonReader.Parse(ClipBaseDoc("{\"type\":\"clipping\",\"endSlot\":\"in1\",\"vertices\":" + ClipQuad + "}"), "clipempty.skel", "ClipE");
                var skE = new Skeleton(dEmpty, atlas);
                var inE = SkeletalRenderDataBuilder.BuildAssemblyInput(skE, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fbE = SkeletalVertexAssembler.Build(inE);
                bool empty = inE.InvalidClipRanges == 0 && inE.ClipMaskCount == 0 && inE.DrawItems.Take(5).All(x => x.ClipIndex == -1)
                    && fbE.SegmentCount == 1 && fbE.VertexCount == 20 && fbE.InvalidClipRanges == 0;
                check(inv && self && empty,
                    "SKEL49D clip 范围无效/空：endSlot=before（在 clipping 之前）→ InvalidClipRanges=1、不裁剪（无 mask、全 ClipIndex -1、1 段 20v）；endSlot=clip（自身）→ 同样 Invalid=1；endSlot=in1（紧随 → 空范围）→ Invalid=0、无 mask、不裁剪、1 段 20v",
                    $"inv={inv} self={self} empty={empty} invCount={inI.InvalidClipRanges}/{inS.InvalidClipRanges}/{inE.InvalidClipRanges}");
            }
            catch (Exception ex) { check(false, "SKEL49D 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL49E — 嵌套：clip1 活动时遇到 clip2 → 忽略（NestedClipsIgnored=1）、保持 clip1；clip2 自身不生成 item
            try
            {
                string doc = "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},\"bones\":[{\"name\":\"root\"}],"
                    + "\"slots\":[{\"name\":\"before\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"clip\",\"bone\":\"root\",\"attachment\":\"mask\"},{\"name\":\"in1\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"clip2\",\"bone\":\"root\",\"attachment\":\"mask2\"},{\"name\":\"after\",\"bone\":\"root\",\"attachment\":\"body\"}],"
                    + "\"skins\":[{\"name\":\"default\",\"attachments\":{\"before\":{\"body\":" + ClipRegion + "},\"clip\":{\"mask\":{\"type\":\"clipping\",\"vertices\":" + ClipQuad + "}},\"in1\":{\"body\":" + ClipRegion + "},\"clip2\":{\"mask2\":{\"type\":\"clipping\",\"vertices\":[{\"x\":0,\"y\":0},{\"x\":5,\"y\":0},{\"x\":5,\"y\":5}]}},\"after\":{\"body\":" + ClipRegion + "}}}]}";
                var d = SkeletonJsonReader.Parse(doc, "clipnest.skel", "ClipN");
                var sk = new Skeleton(d, atlas);
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                bool ok = input.DrawItemCount == 3 && string.Join(",", input.DrawItems.Take(3).Select(x => x.SlotName)) == "before,in1,after"
                    && input.DrawItems[0].ClipIndex == -1 && input.DrawItems[1].ClipIndex == 0 && input.DrawItems[2].ClipIndex == 0
                    && input.NestedClipsIgnored == 1 && input.InvalidClipRanges == 0 && input.ClipMaskCount == 1 && input.ClipMasks[0].SlotName == "clip"
                    && fb.ClipCount == 1 && fb.NestedClipsIgnored == 1 && fb.SegmentCount == 2
                    && fb.SegmentArray[0].ClipIndex == -1 && fb.SegmentArray[1].ClipIndex == 0 && fb.SegmentArray[1].VertexCount == 8
                    && fb.ClipMaskArray[0].FirstSegment == 1 && fb.ClipMaskArray[0].SegmentCount == 1;
                check(ok, "SKEL49E 嵌套 clip 忽略：clip(无 endSlot) 活动期间遇 clip2 → NestedClipsIgnored=1、保持 clip1（ClipMaskCount=1 仅 mask）；clip2 不生成 item；DrawItems=[before(-1),in1(0),after(0)]；2 段 = [-1:4v] [0:8v]；fb.NestedClipsIgnored=1",
                    $"ok={ok} nested={input.NestedClipsIgnored} masks={input.ClipMaskCount} seg={fb.SegmentCount} items={input.DrawItemCount}");
            }
            catch (Exception ex) { check(false, "SKEL49E 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL49F — 两个顺序 clip：各自独立 mask/段；中间 endSlot 结束；clip 1 与 clip 0 不合并
            try
            {
                string doc = "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/hero.atlas\"},\"bones\":[{\"name\":\"root\"}],"
                    + "\"slots\":[{\"name\":\"pre\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"ca\",\"bone\":\"root\",\"attachment\":\"ma\"},{\"name\":\"x\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"mid\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"cb\",\"bone\":\"root\",\"attachment\":\"mb\"},{\"name\":\"y\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"tail\",\"bone\":\"root\",\"attachment\":\"body\"},{\"name\":\"post\",\"bone\":\"root\",\"attachment\":\"body\"}],"
                    + "\"skins\":[{\"name\":\"default\",\"attachments\":{"
                    + "\"pre\":{\"body\":" + ClipRegion + "},\"ca\":{\"ma\":{\"type\":\"clipping\",\"endSlot\":\"mid\",\"vertices\":" + ClipQuad + "}},\"x\":{\"body\":" + ClipRegion + "},\"mid\":{\"body\":" + ClipRegion + "},"
                    + "\"cb\":{\"mb\":{\"type\":\"clipping\",\"endSlot\":\"tail\",\"vertices\":[{\"x\":0,\"y\":0},{\"x\":10,\"y\":0},{\"x\":10,\"y\":10}]}},\"y\":{\"body\":" + ClipRegion + "},\"tail\":{\"body\":" + ClipRegion + "},\"post\":{\"body\":" + ClipRegion + "}}}]}";
                var d = SkeletonJsonReader.Parse(doc, "clip2.skel", "Clip2");
                var sk = new Skeleton(d, atlas);
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                bool ok = input.DrawItemCount == 6 && string.Join(",", input.DrawItems.Take(6).Select(x => x.SlotName)) == "pre,x,mid,y,tail,post"
                    && input.DrawItems[0].ClipIndex == -1 && input.DrawItems[1].ClipIndex == 0 && input.DrawItems[2].ClipIndex == -1
                    && input.DrawItems[3].ClipIndex == 1 && input.DrawItems[4].ClipIndex == -1 && input.DrawItems[5].ClipIndex == -1
                    && input.ClipMaskCount == 2 && input.ClipMasks[0].EndSlot == "mid" && input.ClipMasks[1].EndSlot == "tail"
                    && input.ClipMasks[1].VertexCount == 3 && input.ClipMasks[1].TriangleCount == 1 && input.ClipMasks[1].Triangles!.SequenceEqual(new[] { 0, 1, 2 })
                    && fb.ClipCount == 2 && fb.SegmentCount == 5
                    && fb.SegmentArray[0].ClipIndex == -1 && fb.SegmentArray[1].ClipIndex == 0 && fb.SegmentArray[2].ClipIndex == -1
                    && fb.SegmentArray[3].ClipIndex == 1 && fb.SegmentArray[4].ClipIndex == -1
                    && fb.SegmentArray[0].VertexStart == 0 && fb.SegmentArray[1].VertexStart == 4 && fb.SegmentArray[2].VertexStart == 8 && fb.SegmentArray[3].VertexStart == 12 && fb.SegmentArray[4].VertexStart == 16
                    && fb.SegmentArray[4].VertexCount == 8
                    && fb.ClipMaskArray[0].FirstSegment == 1 && fb.ClipMaskArray[0].SegmentCount == 1
                    && fb.ClipMaskArray[1].FirstSegment == 3 && fb.ClipMaskArray[1].SegmentCount == 1 && fb.VertexCount == 24;
                check(ok, "SKEL49F 两段顺序 clip：pre(-1),x(0),mid(-1),y(1),tail(-1),post(-1)；2 mask（endSlot mid/tail；第二 mask 3 点/1 三角）；fb 5 段 ClipIndex=[-1,0,-1,1,-1]，VertexStart 0/4/8/12/16，末段 8v；mask FirstSegment=1/3 SegmentCount=1/1；24v",
                    $"ok={ok} seg={fb.SegmentCount} masks={fb.ClipCount} items={input.DrawItemCount}");
            }
            catch (Exception ex) { check(false, "SKEL49F 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL49G — mask 世界变换：NodeWorld 平移(10,20)+FlipX → v'=(10−x, 20+y)；input 内仍 skeleton 空间
            try
            {
                var d = SkeletonJsonReader.Parse(ClipBaseDoc(ClipMaskAtt), "clip.skel", "Clip");
                var sk = new Skeleton(d, atlas);
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.CreateTranslation(10f, 20f, 0f), true, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                var mw = fb.ClipMaskArray[0].WorldVertices!;
                bool ok = input.ClipMasks[0].WorldVertices != null && NearV(input.ClipMasks[0].WorldVertices![1], new Vector2(30f, 0f), 1e-5f)
                    && fb.ClipCount == 1 && mw.Length == 4
                    && NearV(mw[0], new Vector2(10f, 20f), 1e-4f) && NearV(mw[1], new Vector2(-20f, 20f), 1e-4f)
                    && NearV(mw[2], new Vector2(-20f, 50f), 1e-4f) && NearV(mw[3], new Vector2(10f, 50f), 1e-4f)
                    && fb.ClipMaskArray[0].Triangles!.SequenceEqual(new[] { 0, 1, 2, 0, 2, 3 }) && fb.SegmentCount == 3;
                check(ok, "SKEL49G mask 世界变换：builder input.ClipMasks 保持 skeleton 空间 (30,0)；assembler 乘 root=FlipX×NodeWorld(平移10,20) → fb mask 顶点 (10,20),(−20,20),(−20,50),(10,50)（v'=(10−x,20+y)）；三角不变；段仍 3",
                    $"ok={ok} w=[{string.Join(";", mw.Take(4).Select(v => v.X + "," + v.Y))}]");
            }
            catch (Exception ex) { check(false, "SKEL49G 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL49H — SkeletalClipMath：凸/凹/退化；SignedArea2/IsConvex
            try
            {
                var q = new[] { new Vector2(0, 0), new Vector2(30, 0), new Vector2(30, 30), new Vector2(0, 30) };
                var cc = new[] { new Vector2(0, 0), new Vector2(40, 0), new Vector2(40, 40), new Vector2(20, 20), new Vector2(0, 40) };
                var col = new[] { new Vector2(0, 0), new Vector2(10, 0), new Vector2(20, 0) };
                var tq = SkeletalClipMath.TriangulatePolygon(q);
                var tc = SkeletalClipMath.TriangulatePolygon(cc);
                var tcol = SkeletalClipMath.TriangulatePolygon(col);
                bool areaOk = Near(SkeletalClipMath.SignedArea2(q), 1800f, 1e-3f) && Near(SkeletalClipMath.SignedArea2(cc), 2400f, 1e-3f)
                    && SkeletalClipMath.IsConvex(q) && !SkeletalClipMath.IsConvex(cc) && !SkeletalClipMath.IsConvex(col);
                bool baseOk = tq.SequenceEqual(new[] { 0, 1, 2, 0, 2, 3 }) && tc.Length == 9 && tc.All(i => i >= 0 && i < 5)
                    && tc.Distinct().OrderBy(i => i).SequenceEqual(new[] { 0, 1, 2, 3, 4 }) && tcol.Length == 3 && tcol.SequenceEqual(new[] { 0, 1, 2 });
                float triArea = 0f;
                for (int i = 0; i + 2 < tc.Length; i += 3)
                    triArea += MathF.Abs((cc[tc[i + 1]].X - cc[tc[i]].X) * (cc[tc[i + 2]].Y - cc[tc[i]].Y) - (cc[tc[i + 1]].Y - cc[tc[i]].Y) * (cc[tc[i + 2]].X - cc[tc[i]].X)) * 0.5f;
                bool areaSum = Near(triArea, 1200f, 1e-2f);
                check(areaOk && baseOk && areaSum, "SKEL49H SkeletalClipMath 三角化：凸四边形→扇 [0,1,2,0,2,3]（area2=1800）；凹 5 边形→ear clipping 3 三角（9 下标、覆盖 0..4、三角面积和=1200=area2/2）；共线 3 点→[0,1,2]；IsConvex 凸=true、凹/共线=false；SignedArea2 1800/2400",
                    $"area={areaOk} base={baseOk} sum={areaSum} tc=[{string.Join(",", tc)}]");
            }
            catch (Exception ex) { check(false, "SKEL49H 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL49I — Stencil 回退谓词 + 三态 DepthStencilState
            try
            {
                var gf = Microsoft.Xna.Framework.Graphics.DepthFormat.Depth24Stencil8;
                bool pred = SkeletalMeshRenderer.ShouldUseClipStencil(true, gf) && !SkeletalMeshRenderer.ShouldUseClipStencil(false, gf)
                    && !SkeletalMeshRenderer.ShouldUseClipStencil(true, Microsoft.Xna.Framework.Graphics.DepthFormat.None)
                    && !SkeletalMeshRenderer.ShouldUseClipStencil(true, Microsoft.Xna.Framework.Graphics.DepthFormat.Depth24);
                var sw = StoneEngine.Rendering.Compositing.StencilStates.For(StoneEngine.Rendering.Compositing.StencilMode.Write)!;
                var st = StoneEngine.Rendering.Compositing.StencilStates.For(StoneEngine.Rendering.Compositing.StencilMode.Test)!;
                var se = StoneEngine.Rendering.Compositing.StencilStates.For(StoneEngine.Rendering.Compositing.StencilMode.Erase)!;
                bool states = sw.StencilEnable && sw.StencilFunction == Microsoft.Xna.Framework.Graphics.CompareFunction.Always && sw.StencilPass == Microsoft.Xna.Framework.Graphics.StencilOperation.Replace && sw.ReferenceStencil == 1 && sw.StencilMask == 0xFF && sw.StencilWriteMask == 0xFF
                    && st.StencilEnable && st.StencilFunction == Microsoft.Xna.Framework.Graphics.CompareFunction.Equal && st.StencilPass == Microsoft.Xna.Framework.Graphics.StencilOperation.Keep && st.StencilWriteMask == 0 && st.ReferenceStencil == 1
                    && se.StencilEnable && se.StencilFunction == Microsoft.Xna.Framework.Graphics.CompareFunction.Always && se.StencilPass == Microsoft.Xna.Framework.Graphics.StencilOperation.Zero && se.StencilWriteMask == 0xFF
                    && StoneEngine.Rendering.Compositing.StencilStates.For(StoneEngine.Rendering.Compositing.StencilMode.Disabled) == null
                    && !sw.DepthBufferEnable && !st.DepthBufferEnable && !se.DepthBufferEnable;
                check(pred && states, "SKEL49I Stencil 回退/状态：ShouldUseClipStencil = StencilEnabled && RT Depth24Stencil8（true+Depth24Stencil8→true；false / None / Depth24 → false）；StencilStates：Write=Always/Replace/ref1/maskFF/writeFF、Test=Equal/Keep/writeMask0、Erase=Always/Zero/writeFF，均 Depth off；Disabled=null",
                    $"pred={pred} states={states}");
            }
            catch (Exception ex) { check(false, "SKEL49I 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL49J — 解析错误
            ExpectSkelError(check, "SKEL49J clipping 缺 vertices → MISSING_FIELD", ClipBaseDoc("{\"type\":\"clipping\"}"), "MISSING_FIELD", "mask.vertices");
            ExpectSkelError(check, "SKEL49K clipping vertices 仅 2 点 → VALUE_OUT_OF_RANGE@...vertices", ClipBaseDoc("{\"type\":\"clipping\",\"vertices\":[{\"x\":0,\"y\":0},{\"x\":1,\"y\":1}]}"), "VALUE_OUT_OF_RANGE", "vertices");
            ExpectSkelError(check, "SKEL49L clipping vertices 非数组 → TYPE_MISMATCH@...vertices", ClipBaseDoc("{\"type\":\"clipping\",\"vertices\":5}"), "TYPE_MISMATCH", "vertices");
            ExpectSkelError(check, "SKEL49M clipping 顶点非对象 → TYPE_MISMATCH@...vertices[0]", ClipBaseDoc("{\"type\":\"clipping\",\"vertices\":[5,{\"x\":1,\"y\":1},{\"x\":2,\"y\":2}]}"), "TYPE_MISMATCH", "vertices[0]");
            ExpectSkelError(check, "SKEL49N clipping 顶点缺 y → MISSING_FIELD@...vertices[0].y", ClipBaseDoc("{\"type\":\"clipping\",\"vertices\":[{\"x\":0},{\"x\":1,\"y\":1},{\"x\":2,\"y\":2}]}"), "MISSING_FIELD", "vertices[0].y");
            ExpectSkelError(check, "SKEL49O clipping 顶点 x 越界 → VALUE_OUT_OF_RANGE@...vertices[0].x", ClipBaseDoc("{\"type\":\"clipping\",\"vertices\":[{\"x\":20000000,\"y\":0},{\"x\":1,\"y\":1},{\"x\":2,\"y\":2}]}"), "VALUE_OUT_OF_RANGE", "vertices[0].x");
            ExpectSkelError(check, "SKEL49P clipping endSlot 不存在 → REF_NOT_FOUND@...endSlot", ClipBaseDoc("{\"type\":\"clipping\",\"endSlot\":\"nope\",\"vertices\":" + ClipQuad + "}"), "REF_NOT_FOUND", "endSlot");
            ExpectSkelError(check, "SKEL49Q clipping endSlot 非字符串 → TYPE_MISMATCH@...endSlot", ClipBaseDoc("{\"type\":\"clipping\",\"endSlot\":5,\"vertices\":" + ClipQuad + "}"), "TYPE_MISMATCH", "endSlot");
            ExpectSkelError(check, "SKEL49R clipping 未知字段 → UNKNOWN_FIELD@...foo", ClipBaseDoc("{\"type\":\"clipping\",\"vertices\":" + ClipQuad + ",\"foo\":1}"), "UNKNOWN_FIELD", "foo");
            ExpectSkelError(check, "SKEL49S clipping 顶点未知字段 → UNKNOWN_FIELD@...vertices[0].z", ClipBaseDoc("{\"type\":\"clipping\",\"vertices\":[{\"x\":0,\"y\":0,\"z\":1},{\"x\":1,\"y\":0},{\"x\":0,\"y\":1}]}"), "UNKNOWN_FIELD", "vertices[0].z");
        }

        private static string HeroClipJsonText() => File.ReadAllText(FixturePath("hero_clip.skel"));

        /// <summary>SKEL49T — hero_clip 夹具：arm 骨上的 clipA 世界 mask、root 的凹 5 边形 clipB、5 items/4 段、FirstSegment。</summary>
        private static void HeroClipChecks(Action<bool, string, string> check)
        {
            try
            {
                var atlas = SkeletonAtlasParser.Parse(HeroMeshAtlasText(), "hero_mesh.atlas.skatlas");
                var d = SkeletonJsonReader.Parse(HeroClipJsonText(), "hero_clip.skel", "Characters/hero_clip");
                var sk = new Skeleton(d, atlas);
                var ca = sk.FindSlot("clipA")!.Clipping; var cb = sk.FindSlot("clipB")!.Clipping;
                var wa = ca?.WorldVertices(sk.FindSlot("clipA")!) ?? Array.Empty<Vector2>();
                // arm: x=10,y=5,rot=15°（root identity）；世界 = (10 + x·cos15 − y·sin15, 5 + x·sin15 + y·cos15)
                var ea = new[] { new Vector2(-1.3137f, -14.5959f), new Vector2(52.7781f, -0.1021f), new Vector2(44.4959f, 30.8076f), new Vector2(-9.5959f, 16.3137f) };
                bool parse = d.Bones.Count == 2 && d.Slots.Count == 7 && d.Animations.Count == 0 && d.Constraints.Count == 0
                    && d.TryGetAttachmentData("clipA", "cut1", out var a0) && a0 is ClippingAttachmentData cad1 && cad1.EndSlot == "stop" && cad1.VertexCount == 4
                    && d.TryGetAttachmentData("clipB", "cut2", out var a1) && a1 is ClippingAttachmentData cad2 && cad2.EndSlot == null && cad2.VertexCount == 5
                    && ca != null && cb != null && ca.EndSlot == "stop" && cb.EndSlot == null
                    && wa.Length == 4 && NearV(wa[0], ea[0], 0.02f) && NearV(wa[1], ea[1], 0.02f) && NearV(wa[2], ea[2], 0.02f) && NearV(wa[3], ea[3], 0.02f);
                check(parse, "SKEL49T-A hero_clip 解析/world mask：2 骨（arm x10,y5,rot15°）/7 槽；clipA.cut1（endSlot=stop，4 点；世界顶点=arm 局部→世界 (−1.3137,−14.5959)/(52.7781,−0.1021)/(44.4959,30.8076)/(−9.5959,16.3137)）；clipB.cut2（无 endSlot，5 点凹多边形，root identity）；Slot.Clipping 非空",
                    $"parse={parse} wa=[{string.Join(";", wa.Take(4).Select(v => v.X.ToString("F3") + "," + v.Y.ToString("F3")))}]");

                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                var m0 = input.ClipMaskCount >= 1 ? input.ClipMasks[0] : default;
                var m1 = input.ClipMaskCount >= 2 ? input.ClipMasks[1] : default;
                bool items = input.DrawItemCount == 5 && string.Join(",", input.DrawItems.Take(5).Select(x => x.SlotName)) == "pre,in1,in2,stop,tail"
                    && input.DrawItems[0].ClipIndex == -1 && input.DrawItems[1].ClipIndex == 0 && input.DrawItems[2].ClipIndex == 0
                    && input.DrawItems[3].ClipIndex == -1 && input.DrawItems[4].ClipIndex == 1
                    && input.NestedClipsIgnored == 0 && input.InvalidClipRanges == 0 && input.ClipMaskCount == 2;
                bool masks = m0.SlotName == "clipA" && m0.EndSlot == "stop" && m0.VertexCount == 4 && m0.TriangleCount == 2
                    && m0.Triangles != null && m0.Triangles.SequenceEqual(new[] { 0, 1, 2, 0, 2, 3 })
                    && m0.WorldVertices != null && NearV(m0.WorldVertices[1], ea[1], 0.02f) && NearV(m0.WorldVertices[3], ea[3], 0.02f)
                    && m1.SlotName == "clipB" && m1.EndSlot == null && m1.VertexCount == 5 && m1.TriangleCount == 3
                    && m1.Triangles != null && m1.Triangles.SequenceEqual(new[] { 1, 2, 3, 0, 1, 3, 0, 3, 4 })
                    && m1.WorldVertices != null && NearV(m1.WorldVertices[3], new Vector2(65f, 35f), 1e-4f);
                float triArea = 0f;
                for (int i = 0; i + 2 < m1.Triangles!.Length; i += 3)
                {
                    var p0 = m1.WorldVertices![m1.Triangles[i]]; var p1 = m1.WorldVertices[m1.Triangles[i + 1]]; var p2 = m1.WorldVertices[m1.Triangles[i + 2]];
                    triArea += MathF.Abs((p1.X - p0.X) * (p2.Y - p0.Y) - (p1.Y - p0.Y) * (p2.X - p0.X)) * 0.5f;
                }
                float polyArea = MathF.Abs(SkeletalClipMath.SignedArea2(m1.WorldVertices!)) * 0.5f;
                bool concave = MathF.Abs(triArea - polyArea) < 0.01f;
                bool segs = fb.VertexCount == 20 && fb.IndexCount == 30 && fb.SegmentCount == 4 && fb.ClipCount == 2
                    && fb.SegmentArray[0].ClipIndex == -1 && fb.SegmentArray[0].VertexStart == 0 && fb.SegmentArray[0].VertexCount == 4
                    && fb.SegmentArray[1].ClipIndex == 0 && fb.SegmentArray[1].VertexStart == 4 && fb.SegmentArray[1].VertexCount == 8 && fb.SegmentArray[1].IndexCount == 12
                    && fb.SegmentArray[2].ClipIndex == -1 && fb.SegmentArray[2].VertexStart == 12 && fb.SegmentArray[2].VertexCount == 4
                    && fb.SegmentArray[3].ClipIndex == 1 && fb.SegmentArray[3].VertexStart == 16 && fb.SegmentArray[3].VertexCount == 4
                    && fb.ClipMaskArray[0].FirstSegment == 1 && fb.ClipMaskArray[0].SegmentCount == 1
                    && fb.ClipMaskArray[1].FirstSegment == 3 && fb.ClipMaskArray[1].SegmentCount == 1;
                check(items && masks && concave && segs,
                    "SKEL49T-B hero_clip 计划/分段：DrawItems=[pre(-1),in1(0),in2(0),stop(-1),tail(1)] 共 5；2 mask：clipA(4 点/2 三角扇, endSlot=stop, world 同 arm 解)、clipB(5 点凹→ear clipping 3 三角, 面积和=多边形面积, endSlot=null)；fb：20v/30i/4 段 ClipIndex=[-1,0,-1,1]，VertexStart 0/4/12/16，段1 8v/12i（in1+in2 同页同键合并，clip0）；mask0 FirstSegment=1/SegmentCount=1、mask1 FirstSegment=3/SegmentCount=1",
                    $"items={items} masks={masks} concave={concave} segs={segs} v={fb.VertexCount}/{fb.IndexCount} seg={fb.SegmentCount} triArea={triArea:F3}/{polyArea:F3}");
            }
            catch (Exception ex) { check(false, "SKEL49T 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL49T-C — root 变换：NodeWorld=Translate(100,50), FlipX → mask 世界=(−x+100,y+50)；三角形不变
            try
            {
                var atlas2 = SkeletonAtlasParser.Parse(HeroMeshAtlasText(), "hero_mesh.atlas.skatlas");
                var d = SkeletonJsonReader.Parse(HeroClipJsonText(), "hero_clip.skel", "Characters/hero_clip");
                var sk = new Skeleton(d, atlas2);
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas2, Matrix.CreateTranslation(100f, 50f, 0f), true, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                var w0 = fb.ClipMaskArray[0].WorldVertices!; var w1 = fb.ClipMaskArray[1].WorldVertices!;
                bool ok = input.ClipMasks[0].WorldVertices != null && NearV(input.ClipMasks[0].WorldVertices![0], new Vector2(-1.3137f, -14.5959f), 0.02f)
                    && NearV(w0[0], new Vector2(101.3137f, 35.4041f), 0.02f) && NearV(w0[1], new Vector2(47.2219f, 49.8979f), 0.02f)
                    && NearV(w1[0], new Vector2(50f, 70f), 1e-4f) && NearV(w1[3], new Vector2(35f, 85f), 1e-4f)
                    && fb.ClipMaskArray[0].Triangles!.SequenceEqual(new[] { 0, 1, 2, 0, 2, 3 })
                    && fb.ClipMaskArray[1].Triangles!.SequenceEqual(new[] { 1, 2, 3, 0, 1, 3, 0, 3, 4 })
                    && fb.SegmentCount == 4 && fb.ClipCount == 2;
                check(ok, "SKEL49T-C hero_clip root 变换：NodeWorld=Translate(100,50)+FlipX → mask 世界=(−x+100, y+50)（mask0[0]=(101.3137,35.4041)、mask0[1]=(47.2219,49.8979)；mask1[0]=(50,70)、mask1[3]=(35,85)）；builder input 仍 skeleton 空间 (−1.3137,−14.5959)；三角形不变",
                    $"ok={ok} m0[0]=({w0[0].X:F3},{w0[0].Y:F3}) m0[1]=({w0[1].X:F3},{w0[1].Y:F3})");
            }
            catch (Exception ex) { check(false, "SKEL49T-C 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL49T-D — 变体：去掉 clipA endSlot → clipA 到末尾，clipB 变嵌套忽略
            try
            {
                var atlas2 = SkeletonAtlasParser.Parse(HeroMeshAtlasText(), "hero_mesh.atlas.skatlas");
                string noEnd = HeroClipJsonText().Replace("\"endSlot\": \"stop\",", "");
                var d = SkeletonJsonReader.Parse(noEnd, "hero_clip_noend.skel", "Characters/hero_clip");
                var sk = new Skeleton(d, atlas2);
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas2, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                bool ok = input.NestedClipsIgnored == 1 && input.InvalidClipRanges == 0 && input.ClipMaskCount == 1 && input.ClipMasks[0].SlotName == "clipA"
                    && string.Join(",", input.DrawItems.Take(5).Select(x => x.ClipIndex)) == "-1,0,0,0,0"
                    && fb.NestedClipsIgnored == 1 && fb.ClipCount == 1 && fb.SegmentCount == 2
                    && fb.SegmentArray[0].ClipIndex == -1 && fb.SegmentArray[0].VertexCount == 4
                    && fb.SegmentArray[1].ClipIndex == 0 && fb.SegmentArray[1].VertexStart == 4 && fb.SegmentArray[1].VertexCount == 16 && fb.SegmentArray[1].IndexCount == 24
                    && fb.ClipMaskArray[0].FirstSegment == 1 && fb.ClipMaskArray[0].SegmentCount == 1;
                check(ok, "SKEL49T-D hero_clip 去 clipA endSlot：clipA 裁到末尾、clipB 落入活动 clip → NestedClipsIgnored=1、ClipMaskCount=1（仅 clipA）、ClipIndex=[-1,0,0,0,0]、2 段（pre 4v/6i clip−1 + in1/in2/stop/tail 16v/24i clip0，VertexStart=4）；fb.NestedClipsIgnored=1",
                    $"ok={ok} nested={input.NestedClipsIgnored} masks={input.ClipMaskCount} seg={fb.SegmentCount} clip=[{string.Join(",", input.DrawItems.Take(5).Select(x => x.ClipIndex))}]");
            }
            catch (Exception ex) { check(false, "SKEL49T-D 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKEL49T-E — 变体：clipA endSlot="pre" → 无效范围；clipB 仍裁 tail
            try
            {
                var atlas2 = SkeletonAtlasParser.Parse(HeroMeshAtlasText(), "hero_mesh.atlas.skatlas");
                string badEnd = HeroClipJsonText().Replace("\"endSlot\": \"stop\",", "\"endSlot\": \"pre\",");
                var d = SkeletonJsonReader.Parse(badEnd, "hero_clip_badend.skel", "Characters/hero_clip");
                var sk = new Skeleton(d, atlas2);
                var input = SkeletalRenderDataBuilder.BuildAssemblyInput(sk, atlas2, Matrix.Identity, false, false, Color.White, 1f, SkeletalFilter.Inherit);
                var fb = SkeletalVertexAssembler.Build(input);
                bool ok = input.InvalidClipRanges == 1 && input.NestedClipsIgnored == 0 && input.ClipMaskCount == 1 && input.ClipMasks[0].SlotName == "clipB"
                    && string.Join(",", input.DrawItems.Take(5).Select(x => x.ClipIndex)) == "-1,-1,-1,-1,0"
                    && fb.InvalidClipRanges == 1 && fb.ClipCount == 1 && fb.SegmentCount == 2
                    && fb.SegmentArray[0].ClipIndex == -1 && fb.SegmentArray[0].VertexCount == 16
                    && fb.SegmentArray[1].ClipIndex == 0 && fb.SegmentArray[1].VertexStart == 16 && fb.SegmentArray[1].VertexCount == 4
                    && fb.ClipMaskArray[0].FirstSegment == 1 && fb.ClipMaskArray[0].SegmentCount == 1;
                check(ok, "SKEL49T-E hero_clip clipA endSlot=pre：InvalidClipRanges=1；clipA 不裁剪不建 mask、ClipMaskCount=1（clipB）；ClipIndex=[-1,-1,-1,-1,0]；2 段（pre/in1/in2/stop 16v clip−1 + tail 4v clip0）；fb.InvalidClipRanges=1",
                    $"ok={ok} invalid={input.InvalidClipRanges} masks={input.ClipMaskCount} seg={fb.SegmentCount} clip=[{string.Join(",", input.DrawItems.Take(5).Select(x => x.ClipIndex))}]");
            }
            catch (Exception ex) { check(false, "SKEL49T-E 异常", ex.GetType().Name + ": " + ex.Message); }
        }


        // ==================== P4 Physics 渲染插值 ====================
        private static void PhysicsInterpolationChecks(Action<bool, string, string> check)
        {
            try
            {
                var d = SkeletonJsonReader.Parse(HeroPhysicsJsonText(), "phyinterp.skel", "P");
                var sk = new Skeleton(d); sk.SetToSetupPose();
                sk.PhysicsInterpolationEnabled = true;
                sk.AdvancePhysics(1.0 / 240.0); // 不足一步：acc=h/2，u=0
                bool frac0 = Near(sk.PhysicsAccumulatorFraction, 0.5f, 1e-4f) && Near(sk.PhysicsAccumulator, PhysicsSolver.FixedStep * 0.5, 1e-9);
                var p0 = (PhysicsConstraintInstance)sk.Constraints[0]; var p1 = (PhysicsConstraintInstance)sk.Constraints[1];
                sk.PhysicsInterpolationAlpha = 0.5f; sk.UpdateWorldTransform();
                bool zero = Near(sk.FindBone("swing")!.X, 50f) && Near(sk.FindBone("arm")!.Rotation, 0f);

                sk.AdvancePhysics(1.0 / 240.0); // 累加至一步：u=.277778/.000694；previous=0
                bool fracZero = Near(sk.PhysicsAccumulatorFraction, 0f, 1e-4f);
                sk.SetToSetupPose(); sk.PhysicsInterpolationAlpha = 0f; sk.UpdateWorldTransform();
                bool a0 = Near(sk.FindBone("swing")!.X, 50f, 1e-5f) && Near(sk.FindBone("swing")!.Rotation, 0f, 1e-6f) && Near(sk.FindBone("arm")!.Rotation, 0f, 1e-6f);
                sk.PhysicsInterpolationAlpha = 0.5f; sk.UpdateWorldTransform();
                bool a5 = Near(sk.FindBone("swing")!.X, 50.138889f, 1e-4f) && Near(sk.FindBone("swing")!.Rotation, 0.001389f, 5e-6f) && Near(sk.FindBone("arm")!.Rotation, 0.0001736f, 2e-6f);
                sk.PhysicsInterpolationAlpha = 1f; sk.UpdateWorldTransform();
                bool a1 = Near(sk.FindBone("swing")!.X, 50.277778f, 1e-4f) && Near(sk.FindBone("swing")!.Rotation, 0.002778f, 5e-6f) && Near(sk.FindBone("arm")!.Rotation, 0.0003472f, 2e-6f);
                bool prev = Near(p0.GetPreviousOffset(PhysicsChannel.X), 0f, 1e-6f) && Near(p0.GetOffset(PhysicsChannel.X), 0.277778f, 1e-5f)
                    && Near(p1.GetPreviousOffset(PhysicsChannel.Rotate), 0f, 1e-7f) && Near(p1.GetOffset(PhysicsChannel.Rotate), 0.0006944f, 1e-6f);
                check(frac0 && zero && fracZero && a0 && a5 && a1 && prev,
                    "SKEL50A Physics 插值：acc=h/2→fraction=.5 无步→0；一步 u=(.277778,.000694)，alpha 0/.5/1 → swing.X 50/50.138889/50.277778、swing.Rot 0/.001389/.002778、arm.Rot 0/.0001736/.0003472（mix .5）；GetPreviousOffset=0",
                    $"frac0={frac0} fracZero={fracZero} a0={a0} a5={a5} a1={a1} prev={prev}");

                // 默认关闭：即使 alpha=.5 也写当前步（P3a-2 旧行为）。
                sk.PhysicsInterpolationEnabled = false; sk.PhysicsInterpolationAlpha = 0.5f; sk.UpdateWorldTransform();
                bool off = Near(sk.FindBone("swing")!.X, 50.277778f, 1e-4f) && Near(sk.FindBone("swing")!.Rotation, 0.002778f, 5e-6f);
                // ResetPhysicsState 清 previous/current 与累加器；开启后 alpha=.5 → 0。
                sk.ResetPhysicsState(); sk.PhysicsInterpolationEnabled = true; sk.PhysicsInterpolationAlpha = 0.5f; sk.UpdateWorldTransform();
                bool reset = Near(sk.PhysicsAccumulatorFraction, 0f, 1e-7f) && Near(sk.FindBone("swing")!.X, 50f, 1e-6f) && Near(p0.GetPreviousOffset(PhysicsChannel.X), 0f, 1e-7f);
                check(off && reset, "SKEL50B Physics 插值默认关闭（alpha=.5 仍写当前步 50.277778）与 ResetPhysicsState 清 previous/current/累加器", $"off={off} reset={reset}");
            }
            catch (Exception ex) { check(false, "SKEL50 异常", ex.GetType().Name + ": " + ex.Message); }
        }
        // ==== P2A METHODS APPEND POINT ====
    }

    /// <summary>SKEL09/12 事件派发探针：覆盖 [EventCallback] 的 0 / int / float / string / Node / AnimationEvent 六种签名。</summary>
    internal sealed class SkeletalEventProbe : Component
    {
        public int FootstepCalls;
        public int FootstepValue;
        public int NoArgCalls;
        public int IntCalls;
        public int IntValue;
        public int FloatCalls;
        public float FloatValue;
        public int StringCalls;
        public string? StringValue;
        public int NodeCalls;
        public StoneEngine.Nodes.Node? NodeArg;
        public int AnimEventCalls;
        public AnimationEvent LastAnimEvent;

        [EventCallback] public void OnFootstep(int v) { FootstepCalls++; FootstepValue = v; }
        [EventCallback] public void OnNoArg() { NoArgCalls++; }
        [EventCallback] public void OnInt(int v) { IntCalls++; IntValue = v; }
        [EventCallback] public void OnFloat(float v) { FloatCalls++; FloatValue = v; }
        [EventCallback] public void OnString(string v) { StringCalls++; StringValue = v; }
        [EventCallback] public void OnNode(StoneEngine.Nodes.Node n) { NodeCalls++; NodeArg = n; }
        [EventCallback] public void OnAnimEvent(AnimationEvent e) { AnimEventCalls++; LastAnimEvent = e; }

        public void ResetCounts()
        {
            FootstepCalls = 0; FootstepValue = 0; NoArgCalls = 0; IntCalls = 0; IntValue = 0;
            FloatCalls = 0; FloatValue = 0f; StringCalls = 0; StringValue = null;
            NodeCalls = 0; NodeArg = null; AnimEventCalls = 0; LastAnimEvent = default;
        }
    }
}
