using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 动作标签表：程序旁边有 labels.csv 就读它，没有就用内置的默认表
    /// 改动作只改这个文件，不用重新打包；每段录制的 meta.csv 记下当时用的整张表
    /// </summary>
    public sealed class LabelTable
    {
        public const string FileName = "labels.csv";
        public const int MaxLabels = 10;

        static readonly string[] Header = { "key", "name", "description" };
        const string ValidKeys = "1234567890";

        readonly LabelEntry[] _entries;
        readonly ReadOnlyCollection<LabelEntry> _entriesView;

        LabelTable(LabelEntry[] entries)
        {
            _entries = entries;
            _entriesView = Array.AsReadOnly(entries);
        }

        public IReadOnlyList<LabelEntry> Entries => _entriesView;

        public static LabelTable CreateDefault()
        {
            // 空手录制用：左右手分开，0 是每次开录前的检查段
            return new LabelTable(new[]
            {
                new LabelEntry("1", "wave_right", "右手挥手"),
                new LabelEntry("2", "touch_right", "右手触碰"),
                new LabelEntry("3", "grab_right", "右手抓取捏合"),
                new LabelEntry("4", "wave_left", "左手挥手"),
                new LabelEntry("5", "touch_left", "左手触碰"),
                new LabelEntry("6", "grab_left", "左手抓取捏合"),
                new LabelEntry("7", "blow", "吹气"),
                new LabelEntry("8", "speech", "说话或环境噪声"),
                new LabelEntry("9", "other", "其他干扰动作"),
                new LabelEntry("0", "check", "检查段"),
            });
        }

        /// <summary>
        /// 文件存在就读它，不存在返回默认表；文件内容有错时抛 FormatException，信息写明文件和行号
        /// </summary>
        public static LabelTable LoadOrDefault(string path, out bool fromFile)
        {
            if (!File.Exists(path))
            {
                fromFile = false;
                return CreateDefault();
            }

            fromFile = true;
            return Parse(File.ReadAllText(path, Encoding.UTF8), path);
        }

        /// <summary>
        /// 解析 labels.csv 的文本：第一行是表头 key,name,description，之后每行一个标签
        /// </summary>
        public static LabelTable Parse(string csvText, string sourceName)
        {
            List<string[]> records;
            try
            {
                records = CsvFormat.ParseText(csvText);
            }
            catch (FormatException exception)
            {
                throw new FormatException(sourceName + "：" + exception.Message, exception);
            }

            List<LabelEntry> entries = new List<LabelEntry>();
            HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            bool headerSeen = false;
            for (int i = 0; i < records.Count; i++)
            {
                string[] fields = records[i];
                int line = i + 1;
                if (fields.Length == 1 && fields[0].Trim().Length == 0)
                {
                    continue;
                }

                if (!headerSeen)
                {
                    CheckHeader(fields, sourceName, line);
                    headerSeen = true;
                    continue;
                }

                if (fields.Length != Header.Length)
                {
                    throw Error(sourceName, line, "应为 3 列（按键、标签名、说明），实际 " + fields.Length + " 列");
                }

                string key = fields[0].Trim();
                string name = fields[1].Trim();
                if (!IsValidKey(key))
                {
                    throw Error(sourceName, line, "按键 \"" + key + "\" 不对，只能是 1～9 或 0 中的一个");
                }

                if (!IsValidName(name))
                {
                    throw Error(sourceName, line, "标签名 \"" + name + "\" 不对，只能用英文字母、数字、下划线和连字符，不能为空");
                }

                if (!keys.Add(key))
                {
                    throw Error(sourceName, line, "按键 " + key + " 重复");
                }

                if (!names.Add(name))
                {
                    throw Error(sourceName, line, "标签名 " + name + " 重复");
                }

                entries.Add(new LabelEntry(key, name, fields[2].Trim()));
            }

            if (entries.Count == 0)
            {
                throw new FormatException(sourceName + "：没有标签，至少要有一行");
            }

            return new LabelTable(entries.ToArray());
        }

        public static bool IsValidKey(string key)
        {
            return key != null && key.Length == 1 && ValidKeys.IndexOf(key[0]) >= 0;
        }

        /// <summary>
        /// 标签名会放进文件夹名，所以只允许英文字母、数字、下划线和连字符
        /// </summary>
        public static bool IsValidName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            foreach (char c in name)
            {
                bool allowed = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (!allowed)
                {
                    return false;
                }
            }

            return true;
        }

        public bool TryFindByKey(string key, out LabelEntry entry)
        {
            foreach (LabelEntry candidate in _entries)
            {
                if (candidate.Key == key)
                {
                    entry = candidate;
                    return true;
                }
            }

            entry = default;
            return false;
        }

        /// <summary>
        /// 整张表的 CSV 文本，格式与 labels.csv 相同，写进 meta.csv
        /// </summary>
        public string ToCsv()
        {
            List<IReadOnlyList<string>> records = new List<IReadOnlyList<string>>(_entries.Length + 1) { Header };
            foreach (LabelEntry entry in _entries)
            {
                records.Add(new[] { entry.Key, entry.Name, entry.Description });
            }

            return CsvFormat.ToText(records);
        }

        static void CheckHeader(string[] fields, string sourceName, int line)
        {
            bool matches = fields.Length == Header.Length;
            for (int i = 0; matches && i < Header.Length; i++)
            {
                matches = string.Equals(fields[i].Trim(), Header[i], StringComparison.OrdinalIgnoreCase);
            }

            if (!matches)
            {
                throw Error(sourceName, line, "第一行应是表头 key,name,description");
            }
        }

        static FormatException Error(string sourceName, int line, string message)
        {
            return new FormatException(sourceName + " 第 " + line + " 行：" + message);
        }
    }
}
