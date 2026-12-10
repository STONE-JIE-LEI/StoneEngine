using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace StoneEngine.Save
{
    /// <summary>
    /// 存档参与者注册表：维护「稳定类型键 ↔ 数值 TypeId」的双向映射,
    /// 并把「被存档对象类型 → 参与者实例」关联起来，供序列化时按对象运行时类型查找参与者。
    /// <para>
    /// 参与者是无状态单例（<see cref="ISaveParticipant"/> 接口约定），故注册表只持有实例引用。
    /// 注册既可显式（<see cref="Register(ISaveParticipant)"/>），也可通过
    /// <see cref="ScanAssemblies"/> 自动发现（要求参与者为公开无参构造、实现
    /// <see cref="ISaveTargetProvider"/> 声明目标类型）。
    /// </para>
    /// </summary>
    public sealed class SaveRegistry
    {
        private readonly Dictionary<string, ushort> _keyToId = new(StringComparer.Ordinal);
        private readonly Dictionary<ushort, string> _idToKey = new();
        private readonly Dictionary<string, ISaveParticipant> _byKey = new(StringComparer.Ordinal);

        // 被存档对象类型 → 参与者实例
        private readonly Dictionary<Type, ISaveParticipant> _byTargetType = new();

        private ushort _nextId;

        /// <summary>已注册的参与者类型键集合（只读）。</summary>
        public IReadOnlyCollection<string> RegisteredKeys => _keyToId.Keys;

        /// <summary>
        /// 按 <b>TypeId 升序</b>排列的全部类型键（索引 == TypeId）。
        /// <para>
        /// 存档的 Type Table 必须按这个顺序写：读取器用「数组下标 == TypeId」重建映射，
        /// 只有这样文件里的 TypeId 才能落回正确的类型键。
        /// </para>
        /// </summary>
        public IReadOnlyList<string> KeysById
        {
            get
            {
                var list = new List<string>(_idToKey.Count);
                for (ushort i = 0; i < _nextId; i++)
                    list.Add(_idToKey.TryGetValue(i, out var k) ? k : string.Empty);
                return list;
            }
        }

        /// <summary>获取类型键对应的数值 Id。</summary>
        public bool TryGetId(string typeKey, out ushort id) => _keyToId.TryGetValue(typeKey, out id);

        /// <summary>获取数值 Id 对应的类型键。</summary>
        public string? GetKey(ushort id) => _idToKey.TryGetValue(id, out var k) ? k : null;

        /// <summary>注册一个参与者实例（重复键返回 false，不覆盖）。</summary>
        /// <param name="participant">无状态参与者实例。</param>
        public bool Register(ISaveParticipant participant)
        {
            if (participant == null) throw new ArgumentNullException(nameof(participant));
            string key = participant.SaveTypeKey;
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("[Save] 参与者的 SaveTypeKey 不能为空。");
            if (_keyToId.ContainsKey(key)) return false;

            ushort id = _nextId++;
            _keyToId[key] = id;
            _idToKey[id] = key;
            _byKey[key] = participant;

            if (participant is ISaveTargetProvider tp && tp.TargetType != null)
                _byTargetType[tp.TargetType] = participant;

            return true;
        }

        /// <summary>按类型键获取参与者实例。</summary>
        public ISaveParticipant? GetByKey(string typeKey)
            => _byKey.TryGetValue(typeKey, out var p) ? p : null;

        /// <summary>按数值 Id 获取参与者实例。</summary>
        public ISaveParticipant? GetById(ushort id)
            => _idToKey.TryGetValue(id, out var key) ? GetByKey(key) : null;

        /// <summary>
        /// 为一个「被存档对象」解析参与者实例（按运行时类型精确 / 沿继承链向上 / 接口匹配）。
        /// 找不到返回 null（该对象不参与存档）。
        /// </summary>
        /// <param name="target">被存档的对象。</param>
        public ISaveParticipant? ResolveFor(object target)
        {
            if (target == null) return null;
            Type t = target.GetType();

            for (Type? cur = t; cur != null && cur != typeof(object); cur = cur.BaseType)
            {
                if (_byTargetType.TryGetValue(cur, out var p)) return p;
            }

            foreach (var kv in _byTargetType)
            {
                if (kv.Key.IsAssignableFrom(t)) return kv.Value;
            }
            return null;
        }

        /// <summary>该对象是否可存档（存在对应参与者）。</summary>
        public bool CanSave(object target) => ResolveFor(target) != null;

        /// <summary>
        /// 扫描程序集，自动发现参与者：需为公开无参构造、实现 <see cref="ISaveParticipant"/>
        /// 且（通过 <see cref="ISaveTargetProvider"/>）声明目标类型。
        /// </summary>
        /// <param name="assemblies">待扫描程序集。</param>
        public void ScanAssemblies(params Assembly[] assemblies)
        {
            foreach (var asm in assemblies)
            {
                foreach (Type type in SafeGetTypes(asm))
                {
                    if (type.IsAbstract || type.IsInterface) continue;
                    if (!typeof(ISaveParticipant).IsAssignableFrom(type)) continue;
                    if (type.GetConstructor(Type.EmptyTypes) == null) continue;

                    ISaveParticipant? inst;
                    try { inst = (ISaveParticipant)Activator.CreateInstance(type)!; }
                    catch { continue; }

                    // 目标类型未声明则不自动注册（无法做类型关联）
                    if (inst is not ISaveTargetProvider tp || tp.TargetType == null) continue;

                    Register(inst);
                }
            }
        }

        private static IEnumerable<Type> SafeGetTypes(Assembly asm)
        {
            try { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null)!; }
        }
    }
}
