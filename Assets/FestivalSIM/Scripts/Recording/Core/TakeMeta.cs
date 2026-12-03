using System;
using System.Collections.Generic;
using System.Globalization;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 一段录制的元数据：按插入顺序排列的键值对，写进 meta.csv
    /// 以 format. 开头的键归 TakeWriter 和 TakeReader 管，这里不接受
    /// </summary>
    public sealed class TakeMeta
    {
        public const string FormatKeyPrefix = "format.";

        readonly List<KeyValuePair<string, string>> _entries = new List<KeyValuePair<string, string>>();
        readonly Dictionary<string, int> _indexByKey = new Dictionary<string, int>(StringComparer.Ordinal);

        public IReadOnlyList<KeyValuePair<string, string>> Entries => _entries;

        public int Count => _entries.Count;

        /// <summary>
        /// 设一个键的值；键已存在时原位替换，保持原来的顺序
        /// </summary>
        public void Set(string key, string value)
        {
            if (string.IsNullOrEmpty(key))
            {
                throw new ArgumentException("元数据的键不能为空", nameof(key));
            }

            if (key.StartsWith(FormatKeyPrefix, StringComparison.Ordinal))
            {
                throw new ArgumentException("format. 开头的键由读写器管理：" + key, nameof(key));
            }

            KeyValuePair<string, string> entry = new KeyValuePair<string, string>(key, value ?? string.Empty);
            if (_indexByKey.TryGetValue(key, out int index))
            {
                _entries[index] = entry;
            }
            else
            {
                _indexByKey.Add(key, _entries.Count);
                _entries.Add(entry);
            }
        }

        public void SetNumber(string key, double value)
        {
            Set(key, CsvFormat.FormatDouble(value));
        }

        public void SetInteger(string key, long value)
        {
            Set(key, value.ToString(CultureInfo.InvariantCulture));
        }

        public void SetFlag(string key, bool value)
        {
            Set(key, value ? "true" : "false");
        }

        public bool TryGet(string key, out string value)
        {
            if (key != null && _indexByKey.TryGetValue(key, out int index))
            {
                value = _entries[index].Value;
                return true;
            }

            value = null;
            return false;
        }

        public string GetOrDefault(string key, string fallback)
        {
            return TryGet(key, out string value) ? value : fallback;
        }

        /// <summary>
        /// 按数字读一个键；没有这个键或不是数字时返回 false
        /// </summary>
        public bool TryGetNumber(string key, out double value)
        {
            if (TryGet(key, out string text) && CsvFormat.TryParseNumber(text, out value))
            {
                return true;
            }

            value = double.NaN;
            return false;
        }

        public bool TryGetFlag(string key, out bool value)
        {
            if (TryGet(key, out string text))
            {
                if (text == "true")
                {
                    value = true;
                    return true;
                }

                if (text == "false")
                {
                    value = false;
                    return true;
                }
            }

            value = false;
            return false;
        }
    }
}
