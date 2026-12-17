using System;
using System.Collections.Generic;
using System.Linq;
using AssetKind = StoneEngine.Editor.Data.AssetCatalog.AssetKind;

namespace StoneEngine.Editor.Data;

/// <summary>
/// <b>资产种类单一注册表</b>：扩展名 → 种类 → 运行时注册类型 / 清单类型 / 是否参与扫描。
/// <para>
/// ★ 为什么必须收口：此前扩展名在 `AssetCatalog`（分类）、`AssetImporter`（白名单）、资产编辑器注册
/// 三处各写一份，`.sntpl` 就出现过"分类有、白名单无 ⇒ 编辑器正常、F5 报模板缺失"的事故。
/// 新增资产类型只改这一处，三处自动一致。
/// </para>
/// </summary>
public static class AssetKindRegistry
{
    /// <summary>种类 → 运行时注册类型（ResourceManager 的 type）。</summary>
    public static Type RuntimeType(AssetKind kind) => kind switch
    {
        AssetKind.Texture => typeof(Microsoft.Xna.Framework.Graphics.Texture2D),
        AssetKind.Json or AssetKind.Gui or AssetKind.CompositeControl
            or AssetKind.Theme or AssetKind.NodeTemplate or AssetKind.LevelCatalog => typeof(string),
        // AI 资产（.ainav / .aifsm）：运行时按原始 UTF-8 字节装载（SceneAIBinder 走 IResourceManager.Load<byte[]> 再交 AI 资产 IO 解析）
        AssetKind.NavGrid or AssetKind.AIStateMachine => typeof(byte[]),
        _ => typeof(byte[]),
    };

    /// <summary>种类 → <c>assets.json</c> 里写的类型名。</summary>
    public static string ManifestType(AssetKind kind) => kind switch
    {
        AssetKind.Texture => "Texture2D",
        AssetKind.Json or AssetKind.Gui or AssetKind.CompositeControl
            or AssetKind.Theme or AssetKind.NodeTemplate or AssetKind.LevelCatalog => "string",
        AssetKind.Audio => "AudioClip",
        AssetKind.Shader => "Shader",
        // AI 资产（.ainav / .aifsm）：清单类型与运行时注册类型同源 = byte[]
        AssetKind.NavGrid or AssetKind.AIStateMachine => "byte[]",
        _ => "byte[]",
    };

    /// <summary>扩展名 → 种类（未知 = <see cref="AssetKind.Other"/>）。</summary>
    public static AssetKind Classify(string ext)
        => ext != null && _byExtension.TryGetValue(ext.ToLowerInvariant(), out AssetKind kind)
            ? kind
            : AssetKind.Other;

    /// <summary>参与 Content 扫描 / 外部导入的扩展名（顺序稳定，供 UI 显示）。</summary>
    public static IReadOnlyList<string> SupportedExtensions => _extensionOrder;

    /// <summary>按扩展名取运行时注册类型。</summary>
    public static Type RuntimeTypeForExtension(string ext) => RuntimeType(Classify(ext));

    // 扩展名 → 种类（唯一事实源；新增类型只改这里）
    private static readonly Dictionary<string, AssetKind> _byExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = AssetKind.Texture,
        [".jpg"] = AssetKind.Texture,
        [".jpeg"] = AssetKind.Texture,
        [".wav"] = AssetKind.Audio,
        [".ogg"] = AssetKind.Audio,
        [".mp3"] = AssetKind.Audio,
        [".setmx"] = AssetKind.TileMap,
        [".json"] = AssetKind.Json,
        [".gui"] = AssetKind.Gui,
        [".comc"] = AssetKind.CompositeControl,
        [".ttf"] = AssetKind.Font,
        [".otf"] = AssetKind.Font,
        [".anim"] = AssetKind.Animation,
        [".asm"] = AssetKind.StateMachine,
        [".ppef"] = AssetKind.PostProcessEffect,
        [".sepa"] = AssetKind.Sepa,
        [".sepps"] = AssetKind.Other,   // 粒子预设：扫描进 Catalog，但不属于运行时按类型加载的资产
        [".fx"] = AssetKind.Shader,
        [".uith"] = AssetKind.Theme,
        [".cvsh"] = AssetKind.CanvasShape,
        [".sntpl"] = AssetKind.NodeTemplate,
        [".lvlset"] = AssetKind.LevelCatalog,
        // AI 资产：.ainav = 导航网格（NavGrid），.aifsm = AI 状态机（与动画状态机 .asm 独立）
        [".ainav"] = AssetKind.NavGrid,
        [".aifsm"] = AssetKind.AIStateMachine,
        // MSDF 字体描述（BMFont JSON，图集 PNG 同名页）；与 .ttf/.otf 同属字体类资源
        [".msdf"] = AssetKind.Font,
    };

    // 与上面字典一一对应的稳定顺序（UI/导入过滤用；新增扩展名时两处一起加）
    private static readonly string[] _extensionOrder =
    {
        ".png", ".jpg", ".jpeg",
        ".json", ".gui", ".comc",
        ".wav", ".ogg", ".mp3",
        ".setmx",
        ".ttf", ".otf",
        ".anim", ".sepa", ".sepps", ".sntpl", ".lvlset",
        ".asm", ".ppef", ".cvsh", ".uith", ".fx",
        ".msdf",
        ".ainav", ".aifsm",
    };

    /// <summary>自检：字典与顺序表是否一一对应（漏加一处会静默丢扩展名）。</summary>
    public static IReadOnlyList<string> ValidateConsistency()
    {
        var issues = new List<string>();
        foreach (string ext in _extensionOrder)
            if (!_byExtension.ContainsKey(ext)) issues.Add($"{ext} 在顺序表但不在映射表");
        foreach (string ext in _byExtension.Keys)
            if (!_extensionOrder.Contains(ext, StringComparer.OrdinalIgnoreCase)) issues.Add($"{ext} 在映射表但不在顺序表");
        return issues;
    }
}
