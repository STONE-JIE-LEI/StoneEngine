using System;
using System.Collections.Generic;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// Host 实例持有的瞬态槽分桶：scope + 稳定目标 + 字段键。禁止用对象哈希/列表下标。
    /// 目标版本变化时整桶失效，避免外部 Undo 后仍回填旧文本。
    /// </summary>
    public sealed class FieldStateStore
    {
        private sealed class TargetBucket
        {
            public long Revision;
            public readonly Dictionary<string, FieldTransientState> Fields = new(StringComparer.Ordinal);
        }

        private readonly Dictionary<string, TargetBucket> _targets = new(StringComparer.Ordinal);

        public IFieldTransientState Get(
            string scopeKey,
            string targetStableId,
            string fieldKey,
            long revision = 0)
        {
            if (fieldKey == null) throw new ArgumentNullException(nameof(fieldKey));
            string targetKey = (scopeKey ?? string.Empty) + "\u001e" + (targetStableId ?? string.Empty);
            if (!_targets.TryGetValue(targetKey, out TargetBucket? bucket)
                || bucket.Revision != revision)
            {
                bucket = new TargetBucket { Revision = revision };
                _targets[targetKey] = bucket;
            }

            if (!bucket.Fields.TryGetValue(fieldKey, out FieldTransientState? state))
            {
                state = new FieldTransientState();
                bucket.Fields[fieldKey] = state;
            }
            return state;
        }

        public void ClearTarget(string scopeKey, string targetStableId)
        {
            string targetKey = (scopeKey ?? string.Empty) + "\u001e" + (targetStableId ?? string.Empty);
            _targets.Remove(targetKey);
        }

        public void ClearScope(string scopeKey)
        {
            string prefix = (scopeKey ?? string.Empty) + "\u001e";
            List<string>? keys = null;
            foreach (string key in _targets.Keys)
                if (key.StartsWith(prefix, StringComparison.Ordinal))
                    (keys ??= new List<string>()).Add(key);
            if (keys != null)
                foreach (string key in keys) _targets.Remove(key);
        }

        public void ClearAll() => _targets.Clear();

        /// <summary>诊断/测试用。</summary>
        public int TargetBucketCount => _targets.Count;
    }
}
