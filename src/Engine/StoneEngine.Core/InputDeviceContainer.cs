using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Core
{
    /// <summary>
    /// 输入设备集合容器。按名称索引访问已注册的 <see cref="IInputDevice"/>。
    /// <para>
    /// ★ 2026-12-02（B4）：继承 <see cref="EngineCollection{T}"/>，获得
    /// <c>Added / Removed / Replaced / Cleared</c> 四个变更事件 —— 设备注册/注销会影响
    /// 输入路由与 UI 焦点，变更从此可观测；<c>ValidateInsert</c> 拒绝空设备与无名称设备。
    /// </para>
    /// <para>
    /// <b>类型与属性都保持 public</b>：<c>Input.Devices</c> / <c>InputSystem.Devices</c> /
    /// <c>IInputSystem.Devices</c> 是对外的设备查询入口（<c>Input.Devices["Keyboard"]</c>），
    /// 属于公开契约而非内部结构，收口等于删掉查询 API。
    /// </para>
    /// <para>
    /// 注意：<c>IsReadOnly</c> 现由基类给出（恒为 false）。旧实现恒返回 true 是历史遗留——
    /// 该容器一直允许 Add/Remove，返回值与行为不符，且无调用方依赖。
    /// </para>
    /// </summary>
    public class InputDeviceContainer : EngineCollection<IInputDevice>
    {
        /// <summary>按设备名称取设备（区分大小写）；未找到返回 null。</summary>
        /// <param name="deviceName">设备名称。</param>
        /// <returns>匹配设备，不存在时为 null。</returns>
        public IInputDevice? this[string deviceName]
            => string.IsNullOrEmpty(deviceName)
                ? null
                : this.FirstOrDefault(device => string.Equals(device.Name, deviceName, StringComparison.Ordinal));

        /// <summary>插入前校验：拒绝空设备与无名称设备（按名称索引的容器，无名设备无法被检索）。</summary>
        /// <param name="item">待注册设备。</param>
        protected override void ValidateInsert(IInputDevice item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            if (string.IsNullOrWhiteSpace(item.Name))
                throw new ArgumentException("[InputDeviceContainer] 输入设备必须有非空 Name（按名称索引）。", nameof(item));
        }
    }
}
