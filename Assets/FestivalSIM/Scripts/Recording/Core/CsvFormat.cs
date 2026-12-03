using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 录制文件用的 CSV：RFC 4180 的子集，UTF-8 带 BOM，换行 CRLF
    /// 数字一律 InvariantCulture、可往返的格式，NaN 写作 NaN
    /// </summary>
    public static class CsvFormat
    {
        const int FileBufferSize = 1 << 16;
        const string NaNText = "NaN";

        static readonly char[] CharactersNeedingQuotes = { ',', '"', '\r', '\n' };

        /// <summary>
        /// 写文件用的编码：带 BOM，表格软件直接打开不乱码
        /// </summary>
        public static readonly Encoding Utf8WithBom = new UTF8Encoding(true);

        /// <summary>
        /// 新建一个 CSV 文件来写；文件已存在时抛 IOException，不覆盖
        /// </summary>
        public static StreamWriter CreateFile(string path)
        {
            FileStream stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, FileBufferSize);
            StreamWriter writer = new StreamWriter(stream, Utf8WithBom, FileBufferSize);
            writer.NewLine = "\r\n";
            return writer;
        }

        /// <summary>
        /// 打开一个 CSV 文件来读，有 BOM 时自动跳过
        /// </summary>
        public static StreamReader OpenFile(string path)
        {
            return new StreamReader(path, Encoding.UTF8, true, FileBufferSize);
        }

        public static bool NeedsQuoting(string field)
        {
            if (string.IsNullOrEmpty(field))
            {
                return false;
            }

            return field.IndexOfAny(CharactersNeedingQuotes) >= 0;
        }

        public static void WriteField(TextWriter writer, string field)
        {
            if (!NeedsQuoting(field))
            {
                writer.Write(field);
                return;
            }

            writer.Write('"');
            writer.Write(field.Replace("\"", "\"\""));
            writer.Write('"');
        }

        public static void WriteRecord(TextWriter writer, IReadOnlyList<string> fields)
        {
            for (int i = 0; i < fields.Count; i++)
            {
                if (i > 0)
                {
                    writer.Write(',');
                }

                WriteField(writer, fields[i]);
            }

            writer.WriteLine();
        }

        /// <summary>
        /// 读一条记录到 fields；到了文件末尾、没有记录时返回 false
        /// 引号里的逗号、换行和两个连写的引号按 RFC 4180 处理；空行读成只有一个空字段的记录
        /// </summary>
        public static bool ReadRecord(TextReader reader, List<string> fields, StringBuilder buffer)
        {
            fields.Clear();
            buffer.Clear();
            int c = reader.Read();
            if (c < 0)
            {
                return false;
            }

            bool inQuotes = false;
            while (true)
            {
                if (inQuotes)
                {
                    if (c < 0)
                    {
                        throw new FormatException("CSV 的引号没有闭合");
                    }

                    if (c == '"')
                    {
                        if (reader.Peek() == '"')
                        {
                            reader.Read();
                            buffer.Append('"');
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        buffer.Append((char)c);
                    }
                }
                else if (c < 0 || c == '\n')
                {
                    break;
                }
                else if (c == '\r')
                {
                    if (reader.Peek() == '\n')
                    {
                        reader.Read();
                    }

                    break;
                }
                else if (c == ',')
                {
                    fields.Add(buffer.ToString());
                    buffer.Clear();
                }
                else if (c == '"' && buffer.Length == 0)
                {
                    inQuotes = true;
                }
                else
                {
                    buffer.Append((char)c);
                }

                c = reader.Read();
            }

            fields.Add(buffer.ToString());
            return true;
        }

        /// <summary>
        /// 把一段 CSV 文本解析成记录列表，开头的 BOM 会被跳过；给小文件用（标签表、元数据里的值）
        /// </summary>
        public static List<string[]> ParseText(string text)
        {
            List<string[]> records = new List<string[]>();
            if (string.IsNullOrEmpty(text))
            {
                return records;
            }

            if (text[0] == '﻿')
            {
                text = text.Substring(1);
            }

            using (StringReader reader = new StringReader(text))
            {
                List<string> fields = new List<string>();
                StringBuilder buffer = new StringBuilder();
                while (ReadRecord(reader, fields, buffer))
                {
                    records.Add(fields.ToArray());
                }
            }

            return records;
        }

        public static string ToText(IEnumerable<IReadOnlyList<string>> records)
        {
            using (StringWriter writer = new StringWriter(CultureInfo.InvariantCulture))
            {
                writer.NewLine = "\r\n";
                foreach (IReadOnlyList<string> record in records)
                {
                    WriteRecord(writer, record);
                }

                return writer.ToString();
            }
        }

        /// <summary>
        /// 按列的值类型写数字：float 列写 float 的可往返格式；int 列写整数，不是整数的值照 double 写，不丢数据
        /// </summary>
        public static string FormatNumber(double value, ColumnValueType type)
        {
            if (double.IsNaN(value))
            {
                return NaNText;
            }

            switch (type)
            {
                case ColumnValueType.Int:
                    if (Math.Abs(value) < 9007199254740992.0 && value == Math.Floor(value))
                    {
                        return ((long)value).ToString(CultureInfo.InvariantCulture);
                    }

                    return FormatDouble(value);
                case ColumnValueType.Float:
                    return FormatFloat((float)value);
                default:
                    return FormatDouble(value);
            }
        }

        /// <summary>
        /// double 的可往返格式：先用 R，读回不等时改用 G17
        /// </summary>
        public static string FormatDouble(double value)
        {
            if (double.IsNaN(value))
            {
                return NaNText;
            }

            string text = value.ToString("R", CultureInfo.InvariantCulture);
            if (double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture) != value)
            {
                text = value.ToString("G17", CultureInfo.InvariantCulture);
            }

            return text;
        }

        /// <summary>
        /// float 的可往返格式：先用 R，读回不等时改用 G9
        /// </summary>
        public static string FormatFloat(float value)
        {
            if (float.IsNaN(value))
            {
                return NaNText;
            }

            string text = value.ToString("R", CultureInfo.InvariantCulture);
            if (float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture) != value)
            {
                text = value.ToString("G9", CultureInfo.InvariantCulture);
            }

            return text;
        }

        public static bool TryParseNumber(string text, out double value)
        {
            if (text == NaNText)
            {
                value = double.NaN;
                return true;
            }

            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>
        /// 按列的值类型读数字：float 列先按 float 解析再转 double，才能和写之前的值完全相等
        /// </summary>
        public static bool TryParseNumber(string text, ColumnValueType type, out double value)
        {
            if (type != ColumnValueType.Float || text == NaNText)
            {
                return TryParseNumber(text, out value);
            }

            bool parsed = float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float single);
            value = single;
            return parsed;
        }
    }
}
