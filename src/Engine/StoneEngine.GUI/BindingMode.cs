using System;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 绑定方向枚举，与 WPF/UWP BindingMode 对齐。
    /// </summary>
    public enum BindingMode
    {
        /// <summary>源 → 目标。源属性变更时更新目标，目标变更不回写。</summary>
        OneWay,

        /// <summary>源 ↔ 目标。双向同步：任一方变更都更新另一方。</summary>
        TwoWay,

        /// <summary>仅初始化时同步一次，之后不再更新。</summary>
        OneTime,

        /// <summary>目标 → 源。目标属性变更时回写源，源变更不推送。</summary>
        OneWayToSource
    }
}
