using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Skeletal;

namespace StoneEngine.ConsoleVerify
{
    /// <summary>
    /// P4 .skelb 二进制容器 v1（task-47）：STSK + version/flags + payloadLength + CRC32 + UTF-8 Stone JSON payload。
    /// v1 仅为封装（payload 与源 .skel 文本逐字节相同；非紧凑编码/不压缩）；全部现有夹具 roundtrip、字节稳定、
    /// 错误码、文件/加载器按魔数分流。
    /// </summary>
    internal static class SkeletalBinaryVerification
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static string FxDir => Path.Combine(AppContext.BaseDirectory, "TestAssets", "Skeletal");

        private static string F(float v) => v.ToString("R", Inv);
        private static string D(double v) => v.ToString("R", Inv);
        private static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", "");

        /// <summary>公共 API 结构指纹（用于 .skel 与 .skelb 解析结果字段一致断言；不依赖内部字段）。</summary>
        private static string Signature(SkeletonData d)
        {
            var sb = new StringBuilder(4096);
            sb.Append("N=").Append(d.Name).Append(";A=").Append(d.AtlasName).Append(";X=").Append(F(d.X)).Append(";Y=").Append(F(d.Y))
              .Append(";W=").Append(F(d.Width)).Append(";H=").Append(F(d.Height)).Append(";FPS=").Append(F(d.Fps)).Append(";HASH=").Append(d.Hash ?? "-")
              .Append(";REQ=").Append(string.Join(",", d.RequiredAtlasRegions));
            sb.Append("|BONES=").Append(d.Bones.Count);
            foreach (BoneData b in d.Bones)
                sb.Append('|').Append(b.Name).Append(',').Append(b.Index).Append(',').Append(b.ParentIndex).Append(',').Append(F(b.Length))
                  .Append(',').Append(F(b.X)).Append(',').Append(F(b.Y)).Append(',').Append(F(b.Rotation)).Append(',').Append(F(b.ScaleX)).Append(',').Append(F(b.ScaleY))
                  .Append(',').Append(F(b.ShearX)).Append(',').Append(F(b.ShearY)).Append(',').Append(b.Inherit);
            sb.Append("|SLOTS=").Append(d.Slots.Count);
            foreach (SlotData s in d.Slots)
                sb.Append('|').Append(s.Name).Append(',').Append(s.Index).Append(',').Append(s.BoneIndex).Append(',').Append(s.BoneName).Append(',')
                  .Append(s.AttachmentName ?? "-").Append(',').Append(s.Color.PackedValue).Append(',').Append(s.DarkColor.PackedValue).Append(',').Append(s.Blend);
            sb.Append("|SKINS=").Append(d.Skins.Count);
            foreach (SkinData sk in d.Skins)
            {
                sb.Append('|').Append(sk.Name).Append(':').Append(sk.AttachmentCount);
                foreach (var slotKv in sk.Attachments.OrderBy(k => k.Key, StringComparer.Ordinal))
                    foreach (var attKv in slotKv.Value.OrderBy(k => k.Key, StringComparer.Ordinal))
                    {
                        AttachmentData a = attKv.Value;
                        sb.Append('/').Append(slotKv.Key).Append('>').Append(attKv.Key).Append('=').Append(a.Key).Append(',').Append(a.Path).Append(',').Append(a.Color.PackedValue).Append(',').Append(a.GetType().Name);
                        if (a is RegionAttachmentData r)
                            sb.Append(',').Append(F(r.X)).Append(',').Append(F(r.Y)).Append(',').Append(F(r.Rotation)).Append(',').Append(F(r.ScaleX)).Append(',').Append(F(r.ScaleY)).Append(',').Append(F(r.Width)).Append(',').Append(F(r.Height));
                        else if (a is MeshAttachmentData m)
                            sb.Append(',').Append(m.Weighted).Append(',').Append(m.VertexCount).Append(',').Append(m.Triangles.Count).Append(',').Append(m.Uvs.Count).Append(',').Append(m.Hull.Count);
                        else if (a is PointAttachmentData p)
                            sb.Append(',').Append(F(p.X)).Append(',').Append(F(p.Y)).Append(',').Append(F(p.Rotation));
                        else if (a is BoundingBoxAttachmentData bb)
                            sb.Append(',').Append(bb.VertexCount);
                        else if (a is PathAttachmentData pa)
                            sb.Append(',').Append(pa.Closed).Append(',').Append(pa.ConstantSpeed).Append(',').Append(pa.ControlPointCount);
                        else if (a is ClippingAttachmentData ca)
                            sb.Append(',').Append(ca.VertexCount).Append(',').Append(ca.EndSlot ?? "-");
                    }
            }
            sb.Append("|CONSTRAINTS=").Append(d.Constraints.Count);
            foreach (ConstraintData c in d.Constraints)
                sb.Append('|').Append(c.Name).Append(',').Append(c.Type).Append(',').Append(c.Order).Append(',').Append(c.DataIndex);
            sb.Append("|SORTED=").Append(string.Join(",", d.SortedConstraints.Select(c => c.Name)));
            sb.Append("|EVENTS=").Append(d.Events.Count);
            foreach (EventData e in d.Events)
                sb.Append('|').Append(e.Name).Append(',').Append(e.IntValue).Append(',').Append(F(e.FloatValue)).Append(',').Append(e.StringValue);
            sb.Append("|ANIMS=").Append(d.AnimationList.Count);
            foreach (AnimationData a in d.AnimationList)
                sb.Append('|').Append(a.Name).Append(',').Append(D(a.Duration)).Append(',').Append(a.KeyframeCount).Append(',').Append(a.Timelines.Count).Append(',')
                  .Append(a.BoneTimelineCount).Append(',').Append(a.AttachmentTimelineCount).Append(',').Append(a.SlotColorTimelineCount).Append(',').Append(a.InheritTimelineCount).Append(',')
                  .Append(a.DeformTimelineCount).Append(',').Append(a.DrawOrderTimelineCount).Append(',').Append(a.ConstraintTimelineCount).Append(',').Append(a.EventTimeline == null ? 0 : a.EventTimeline.KeyframeCount);
            return sb.ToString();
        }

        private static byte[] MakeContainer(byte[] payload, ushort version = 1, ushort flags = 0, uint? crcOverride = null, uint? lenOverride = null)
        {
            var r = new byte[16 + payload.Length];
            r[0] = (byte)'S'; r[1] = (byte)'T'; r[2] = (byte)'S'; r[3] = (byte)'K';
            BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4, 2), version);
            BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(6, 2), flags);
            BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(8, 4), lenOverride ?? (uint)payload.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(12, 4), crcOverride ?? SkeletalBinaryCodec.ComputeCrc32(payload));
            Array.Copy(payload, 0, r, 16, payload.Length);
            return r;
        }

        private static void ExpectCode(Action<bool, string, string> check, string label, byte[] raw, string code, string? pathHint = null)
        {
            try
            {
                SkeletalBinaryCodec.Read(raw, "t.skelb", "T");
                check(false, label, "no exception; expected " + code);
            }
            catch (SkeletonLoadException ex)
            {
                bool ok = ex.Code == code && ex.File == "t.skelb" && (pathHint == null || ex.Path == pathHint);
                check(ok, label, "code=" + ex.Code + " file=" + ex.File + " path=" + ex.Path);
            }
            catch (Exception ex) { check(false, label, ex.GetType().Name + ": " + ex.Message); }
        }

        public static void Run(Action<bool, string, string> check)
        {
            string heroPath = Path.Combine(FxDir, "hero.skel");
            byte[] heroJson = File.ReadAllBytes(heroPath);
            SkeletonData hero = SkeletonJsonReader.Parse(heroJson, "hero.skel", "Characters/hero");
            byte[] heroBin = SkeletalBinaryCodec.Write(hero);

            // SKELBIN01 — 容器布局 / 魔数 / 小端头 / payload=原样 UTF-8 JSON / CRC / 稳定写 / 非压缩
            try
            {
                bool layout = heroBin.Length == 16 + heroJson.Length
                    && SkeletalBinaryCodec.IsBinary(heroBin) && !SkeletalBinaryCodec.IsBinary(heroJson)
                    && heroBin[0] == (byte)'S' && heroBin[1] == (byte)'T' && heroBin[2] == (byte)'S' && heroBin[3] == (byte)'K'
                    && BinaryPrimitives.ReadUInt16LittleEndian(heroBin.AsSpan(4, 2)) == 1
                    && BinaryPrimitives.ReadUInt16LittleEndian(heroBin.AsSpan(6, 2)) == 0
                    && BinaryPrimitives.ReadUInt32LittleEndian(heroBin.AsSpan(8, 4)) == (uint)heroJson.Length
                    && BinaryPrimitives.ReadUInt32LittleEndian(heroBin.AsSpan(12, 4)) == SkeletalBinaryCodec.ComputeCrc32(heroJson)
                    && heroBin.AsSpan(16).SequenceEqual(heroJson);
                bool crcVec = SkeletalBinaryCodec.ComputeCrc32(Encoding.ASCII.GetBytes("123456789")) == 0xCBF43926u
                    && SkeletalBinaryCodec.ComputeCrc32(Array.Empty<byte>()) == 0u;
                bool stable = heroBin.SequenceEqual(SkeletalBinaryCodec.Write(hero)) && heroBin.SequenceEqual(SkeletalBinaryCodec.Write(SkeletalBinaryCodec.Read(heroBin, "hero.skelb", "Characters/hero")));
                bool notCompact = heroBin.AsSpan(16).SequenceEqual(heroJson) && Encoding.UTF8.GetString(heroBin, 16, heroBin.Length - 16).TrimStart().StartsWith("{", StringComparison.Ordinal);
                check(layout && crcVec && stable && notCompact,
                    "SKELBIN01 容器 v1：16B 头『STSK』+version=1(LE)+flags=0+payloadLength+CRC32；payload==原样 UTF-8 JSON（非紧凑/不压缩）；CRC 向量 123456789→0xCBF43926；两次 Write / Read 后再 Write 逐字节一致",
                    $"layout={layout} crcVec={crcVec} stable={stable} notCompact={notCompact} len={heroBin.Length} crc=0x{BinaryPrimitives.ReadUInt32LittleEndian(heroBin.AsSpan(12, 4)):X8}");
            }
            catch (Exception ex) { check(false, "SKELBIN01 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKELBIN02 — 全部现有 .skel 夹具 roundtrip：字段指纹一致、payload 一致、写稳定
            try
            {
                string[] files = Directory.GetFiles(FxDir, "*.skel").OrderBy(p => p, StringComparer.Ordinal).ToArray();
                int okCount = 0; var fails = new List<string>();
                foreach (string path in files)
                {
                    string fn = Path.GetFileName(path);
                    string asset = "Characters/" + Path.GetFileNameWithoutExtension(fn);
                    try
                    {
                        byte[] json = File.ReadAllBytes(path);
                        int bom = (json.Length >= 3 && json[0] == 0xEF && json[1] == 0xBB && json[2] == 0xBF) ? 3 : 0;
                        SkeletonData dA = SkeletonJsonReader.Parse(json, fn, asset);
                        byte[] bin = SkeletalBinaryCodec.Write(dA);
                        SkeletonData dB = SkeletalBinaryCodec.Read(bin, fn + ".skelb", asset);
                        bool payloadSame = bin.AsSpan(16).SequenceEqual(new ReadOnlySpan<byte>(json, bom, json.Length - bom));
                        bool sigSame = Signature(dA) == Signature(dB);
                        bool stable = bin.SequenceEqual(SkeletalBinaryCodec.Write(dA)) && bin.SequenceEqual(SkeletalBinaryCodec.Write(dB));
                        bool countsSame = dA.Bones.Count == dB.Bones.Count && dA.Slots.Count == dB.Slots.Count && dA.Skins.Count == dB.Skins.Count
                            && dA.Constraints.Count == dB.Constraints.Count && dA.AnimationList.Count == dB.AnimationList.Count && dA.Events.Count == dB.Events.Count
                            && dA.RequiredAtlasRegions.SequenceEqual(dB.RequiredAtlasRegions);
                        bool ok = payloadSame && sigSame && stable && countsSame;
                        if (ok) okCount++; else fails.Add(fn + $"[pay={payloadSame},sig={sigSame},stable={stable},cnt={countsSame}]");
                        check(ok, "SKELBIN02 roundtrip " + fn + "：bytes=" + json.Length + " → skelb=" + bin.Length + "；字段指纹/payload/写稳定一致",
                            $"pay={payloadSame} sig={sigSame} stable={stable} cnt={countsSame}");
                    }
                    catch (Exception ex) { fails.Add(fn + "[" + ex.GetType().Name + ": " + ex.Message + "]"); check(false, "SKELBIN02 " + fn + " 异常", ex.GetType().Name + ": " + ex.Message); }
                }
                check(files.Length >= 8 && okCount == files.Length,
                    "SKELBIN02 全部现有夹具 roundtrip（≥8 个 .skel，含 P1/P2-A/P2-B/P2-C1/P2-C2/P3）：骨/slot/皮肤/附件/约束/动画/事件/RequiredAtlasRegions/各 TimelineCount 指纹一致；同内容 .skel 与 .skelb 解析一致",
                    $"files={files.Length} ok={okCount} fails={string.Join(";", fails)}");
            }
            catch (Exception ex) { check(false, "SKELBIN02 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKELBIN03 — 篡改/截断/坏魔数/版本/flags/超限/尾部/CRC/无效 JSON payload / TryRead / IsBinary
            try
            {
                ExpectCode(check, "SKELBIN03A 坏魔数 → BAD_MAGIC", Mutate(heroBin, b => b[0] = (byte)'X'), "BAD_MAGIC", "magic");
                ExpectCode(check, "SKELBIN03B 版本≠1 → UNSUPPORTED_VERSION", Mutate(heroBin, b => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4, 2), 2)), "UNSUPPORTED_VERSION", "version");
                ExpectCode(check, "SKELBIN03C flags≠0 → UNSUPPORTED_FLAGS", Mutate(heroBin, b => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(6, 2), 1)), "UNSUPPORTED_FLAGS", "flags");
                ExpectCode(check, "SKELBIN03D CRC 篡改（payload 末字节）→ CRC_MISMATCH", Mutate(heroBin, b => b[b.Length - 1] ^= 0x01), "CRC_MISMATCH", "crc");
                ExpectCode(check, "SKELBIN03E CRC 字段篡改 → CRC_MISMATCH", Mutate(heroBin, b => b[12] ^= 0x01), "CRC_MISMATCH", "crc");
                ExpectCode(check, "SKELBIN03F 头不足（16→10 字节）→ TRUNCATED", heroBin.Take(10).ToArray(), "TRUNCATED", "header");
                ExpectCode(check, "SKELBIN03G <4 字节 → TRUNCATED", heroBin.Take(2).ToArray(), "TRUNCATED", "header");
                ExpectCode(check, "SKELBIN03H payload 截断（删末 1 字节）→ TRUNCATED", heroBin.Take(heroBin.Length - 1).ToArray(), "TRUNCATED", "payload");
                ExpectCode(check, "SKELBIN03I 尾部多余 1 字节 → TRAILING_BYTES", heroBin.Concat(new byte[] { 0 }).ToArray(), "TRAILING_BYTES", "payload");
                ExpectCode(check, "SKELBIN03J payloadLength > 上限 → LIMIT_EXCEEDED",
                    Mutate(heroBin, b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8, 4), (uint)(SkeletalBinaryCodec.MaxPayloadBytes + 1))), "LIMIT_EXCEEDED", "payloadLength");
                ExpectCode(check, "SKELBIN03K 声明长度大于可用 → TRUNCATED",
                    Mutate(heroBin, b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8, 4), (uint)(heroBin.Length - 16 + 5))), "TRUNCATED", "payload");
                byte[] badJson = MakeContainer(Encoding.UTF8.GetBytes("{"));
                ExpectCode(check, "SKELBIN03L payload 非法 JSON（CRC 正确）→ 沿用 INVALID_JSON", badJson, "INVALID_JSON");
                bool isBin = SkeletalBinaryCodec.IsBinary(heroBin) && !SkeletalBinaryCodec.IsBinary(heroJson) && !SkeletalBinaryCodec.IsBinary((byte[]?)null) && !SkeletalBinaryCodec.IsBinary(Array.Empty<byte>());
                bool tryOk = SkeletalBinaryCodec.TryRead(heroBin, out SkeletonData? td, out string? terr) && td != null && terr == null && td.Bones.Count == hero.Bones.Count;
                bool tryBad = !SkeletalBinaryCodec.TryRead(Mutate(heroBin, b => b[b.Length - 1] ^= 0x01), out SkeletonData? bd, out string? berr) && bd == null && berr != null && berr.Contains("CRC_MISMATCH", StringComparison.Ordinal);
                bool empty = false; try { SkeletalBinaryCodec.Read(Array.Empty<byte>(), "t.skelb", "T"); } catch (SkeletonLoadException ex) { empty = ex.Code == "TRUNCATED"; }
                check(isBin && tryOk && tryBad && empty,
                    "SKELBIN03M IsBinary / TryRead / 空输入：STSK→true、JSON→false、null/空→false；TryRead 成功 data/error=null，失败 data=null 且 error 含 CRC_MISMATCH；Read(空)→TRUNCATED",
                    $"isBin={isBin} tryOk={tryOk} tryBad={tryBad} empty={empty}");
            }
            catch (Exception ex) { check(false, "SKELBIN03 异常", ex.GetType().Name + ": " + ex.Message); }

            // SKELBIN04 — 文件读写 + SkeletonDataLoader 按魔数分流（.skelb / .skel / 坏 .skelb）
            string tmpDir = Path.Combine(Path.GetTempPath(), "stone-skelb-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tmpDir);
                string tmpFile = Path.Combine(tmpDir, "hero.skelb");
                SkeletalBinaryCodec.WriteFile(tmpFile, hero);
                byte[] fromDisk = File.ReadAllBytes(tmpFile);
                bool fileBytes = fromDisk.SequenceEqual(heroBin);
                SkeletonData byFile = SkeletalBinaryCodec.ReadFile(tmpFile, "Characters/hero");
                bool fileRead = fileBytes && Signature(byFile) == Signature(hero);
                SkeletonData byFileDefaultName = SkeletalBinaryCodec.ReadFile(tmpFile);
                bool defaultName = byFileDefaultName.Name == "hero";
                check(fileRead && defaultName, "SKELBIN04A WriteFile/ReadFile：磁盘字节==Write；ReadFile 字段一致；assetName 缺省由 hero.skelb 去扩展名 → Name=hero",
                    $"fileBytes={fileBytes} fileRead={fileRead} defaultName={defaultName}");

                var loader = new SkeletonDataLoader();
                var ctxBin = new ResourceContext { Uri = "Characters/hero.skelb", BaseDirectory = "" };
                var ctxJson = new ResourceContext { Uri = "Characters/hero.skel", BaseDirectory = "" };
                SkeletonData lBin = loader.Construct(fromDisk, ctxBin);
                SkeletonData lMagicSkel = loader.Construct(heroBin, ctxJson); // .skel 名字但 STSK 魔数 → 按魔数走 binary
                SkeletonData lJson = loader.Construct(heroJson, ctxJson);
                var heroNamed = SkeletonJsonReader.Parse(heroJson, "hero.skel", "hero"); // loader 用 Uri 去扩展名作 assetName → Name=hero（与 "Characters/hero" 指纹只差 Name）
                bool loaderOk = Signature(lBin) == Signature(heroNamed) && Signature(lMagicSkel) == Signature(heroNamed) && Signature(lJson) == Signature(heroNamed) && lJson.Name == "hero" && lBin.Name == "hero" && lMagicSkel.Name == "hero";
                string badExtCode = "";
                try { loader.Construct(heroJson, ctxBin); } catch (SkeletonLoadException ex) { badExtCode = ex.Code; }
                check(loaderOk && badExtCode == "BAD_MAGIC",
                    "SKELBIN04B SkeletonDataLoader 按魔数分流：.skelb 文件→binary；.skel 名字但 STSK 魔数→binary；普通 .skel→JSON；.skelb 扩展名但 JSON 内容→BAD_MAGIC",
                    $"loaderOk={loaderOk} badExtCode={badExtCode}");
            }
            catch (Exception ex) { check(false, "SKELBIN04 异常", ex.GetType().Name + ": " + ex.Message); }
            finally { try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { } }
        }

        private static byte[] Mutate(byte[] src, Action<byte[]> act)
        {
            var b = (byte[])src.Clone();
            act(b);
            return b;
        }
    }
}
