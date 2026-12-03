using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 从文件夹读回一段录制；画面 JPEG 不读，只读 video.csv 索引
    /// 缺必需的文件、格式版本不认识或内容不对时抛异常，信息里带出文件路径和行号
    /// </summary>
    public static class TakeReader
    {
        public static Take Read(string folder)
        {
            if (string.IsNullOrEmpty(folder))
            {
                throw new ArgumentException("文件夹路径不能为空", nameof(folder));
            }

            string metaPath = Path.Combine(folder, TakeWriter.MetaFileName);
            RequireFile(metaPath);
            Dictionary<string, string> format = new Dictionary<string, string>(StringComparer.Ordinal);
            TakeMeta meta = new TakeMeta();
            ReadMeta(metaPath, format, meta);

            string expectedVersion = TakeWriter.FormatVersion.ToString(CultureInfo.InvariantCulture);
            if (!format.TryGetValue(TakeWriter.VersionKey, out string version))
            {
                throw new InvalidDataException(metaPath + "：没有格式版本 " + TakeWriter.VersionKey);
            }

            if (version != expectedVersion)
            {
                throw new InvalidDataException(metaPath + "：不认识的格式版本 " + version + "，这个程序只认识 " + expectedVersion);
            }

            HashSet<string> files = new HashSet<string>(RequireFormatValue(format, TakeWriter.FilesKey, metaPath).Split(TakeWriter.ListSeparator), StringComparer.Ordinal);
            if (!files.Contains(TakeWriter.FramesFileName) || !files.Contains(TakeWriter.EventsFileName))
            {
                throw new InvalidDataException(metaPath + "：" + TakeWriter.FilesKey + " 里缺 frames.csv 或 events.csv");
            }

            FrameTable frames = ReadTable(Path.Combine(folder, TakeWriter.FramesFileName), RequireFormatValue(format, TakeWriter.FramesTypesKey, metaPath));
            FrameTable hands = null;
            if (files.Contains(TakeWriter.HandsFileName))
            {
                hands = ReadTable(Path.Combine(folder, TakeWriter.HandsFileName), RequireFormatValue(format, TakeWriter.HandsTypesKey, metaPath));
            }

            FrameTable video = null;
            if (files.Contains(TakeWriter.VideoIndexFileName))
            {
                video = ReadTable(Path.Combine(folder, TakeWriter.VideoIndexFileName), RequireFormatValue(format, TakeWriter.VideoTypesKey, metaPath));
            }

            TakeAudio audio = null;
            if (files.Contains(TakeWriter.AudioFileName))
            {
                audio = ReadAudio(Path.Combine(folder, TakeWriter.AudioFileName));
            }

            Take take = new Take(meta, frames, hands, video, audio);
            ReadEvents(Path.Combine(folder, TakeWriter.EventsFileName), take);
            return take;
        }

        static void ReadMeta(string path, Dictionary<string, string> format, TakeMeta meta)
        {
            ReadRecords(path, (fields, line, isHeader) =>
            {
                if (isHeader)
                {
                    RequireHeader(path, fields, "key", "value");
                    return;
                }

                if (fields.Count != 2)
                {
                    throw new InvalidDataException(path + " 第 " + line + " 行：应为 2 列，实际 " + fields.Count + " 列");
                }

                if (fields[0].StartsWith(TakeMeta.FormatKeyPrefix, StringComparison.Ordinal))
                {
                    format[fields[0]] = fields[1];
                }
                else if (fields[0].Length > 0)
                {
                    meta.Set(fields[0], fields[1]);
                }
            });
        }

        static FrameTable ReadTable(string path, string typeList)
        {
            RequireFile(path);
            string[] typeNames = typeList.Split(TakeWriter.ListSeparator);
            FrameTable table = null;
            ReadRecords(path, (fields, line, isHeader) =>
            {
                if (isHeader)
                {
                    table = CreateTable(path, fields, typeNames);
                    return;
                }

                if (fields.Count != table.ColumnCount)
                {
                    throw new InvalidDataException(path + " 第 " + line + " 行：应为 " + table.ColumnCount + " 列，实际 " + fields.Count + " 列");
                }

                Span<double> row = table.AppendRow();
                for (int column = 0; column < fields.Count; column++)
                {
                    if (!CsvFormat.TryParseNumber(fields[column], table.Columns[column].Type, out double value))
                    {
                        throw new InvalidDataException(path + " 第 " + line + " 行第 " + (column + 1) + " 列：不是数字 \"" + fields[column] + "\"");
                    }

                    row[column] = value;
                }
            });

            if (table == null)
            {
                throw new InvalidDataException(path + "：没有表头");
            }

            return table;
        }

        static FrameTable CreateTable(string path, List<string> header, string[] typeNames)
        {
            if (header.Count != typeNames.Length)
            {
                throw new InvalidDataException(path + "：表头有 " + header.Count + " 列，meta.csv 里记的值类型有 " + typeNames.Length + " 个");
            }

            ColumnSpec[] columns = new ColumnSpec[header.Count];
            for (int column = 0; column < header.Count; column++)
            {
                if (!ColumnSpec.TryParseTypeName(typeNames[column], out ColumnValueType type))
                {
                    throw new InvalidDataException(path + "：第 " + (column + 1) + " 列的值类型 \"" + typeNames[column] + "\" 不认识");
                }

                if (header[column].Length == 0)
                {
                    throw new InvalidDataException(path + "：第 " + (column + 1) + " 列没有列名");
                }

                columns[column] = new ColumnSpec(header[column], type);
            }

            try
            {
                return new FrameTable(columns);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException(path + "：" + exception.Message, exception);
            }
        }

        static void ReadEvents(string path, Take take)
        {
            RequireFile(path);
            ReadRecords(path, (fields, line, isHeader) =>
            {
                if (isHeader)
                {
                    RequireHeader(path, fields, "t", "kind", "value");
                    return;
                }

                if (fields.Count != 3)
                {
                    throw new InvalidDataException(path + " 第 " + line + " 行：应为 3 列，实际 " + fields.Count + " 列");
                }

                if (!CsvFormat.TryParseNumber(fields[0], out double time))
                {
                    throw new InvalidDataException(path + " 第 " + line + " 行：时刻不是数字 \"" + fields[0] + "\"");
                }

                if (!TakeEvent.TryParseKind(fields[1], out TakeEventKind kind))
                {
                    throw new InvalidDataException(path + " 第 " + line + " 行：不认识的事件种类 \"" + fields[1] + "\"");
                }

                take.AddEvent(time, kind, fields[2]);
            });
        }

        static TakeAudio ReadAudio(string path)
        {
            RequireFile(path);
            float[] samples;
            int sampleRate;
            int channels;
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read))
                {
                    WavFormat.Read(stream, out samples, out sampleRate, out channels);
                }
            }
            catch (Exception exception) when (exception is InvalidDataException || exception is EndOfStreamException)
            {
                throw new InvalidDataException(path + "：" + exception.Message, exception);
            }

            TakeAudio audio = new TakeAudio(sampleRate, channels);
            audio.Append(samples, 0, samples.Length);
            return audio;
        }

        /// <summary>
        /// 逐条读记录交给 handle：记录、行号（从 1 起）、是不是表头（第一条非空记录）
        /// 跳过空行；CSV 本身的格式错误补上文件路径
        /// </summary>
        static void ReadRecords(string path, Action<List<string>, int, bool> handle)
        {
            List<string> fields = new List<string>();
            StringBuilder buffer = new StringBuilder();
            int line = 0;
            bool headerSeen = false;
            using (StreamReader reader = CsvFormat.OpenFile(path))
            {
                while (true)
                {
                    bool hasRecord;
                    try
                    {
                        hasRecord = CsvFormat.ReadRecord(reader, fields, buffer);
                    }
                    catch (FormatException exception)
                    {
                        throw new InvalidDataException(path + " 第 " + (line + 1) + " 行：" + exception.Message, exception);
                    }

                    if (!hasRecord)
                    {
                        return;
                    }

                    line++;
                    if (fields.Count == 1 && fields[0].Length == 0)
                    {
                        continue;
                    }

                    handle(fields, line, !headerSeen);
                    headerSeen = true;
                }
            }
        }

        static void RequireHeader(string path, List<string> fields, params string[] expected)
        {
            bool matches = fields.Count == expected.Length;
            for (int i = 0; matches && i < expected.Length; i++)
            {
                matches = fields[i] == expected[i];
            }

            if (!matches)
            {
                throw new InvalidDataException(path + "：表头应为 " + string.Join(",", expected));
            }
        }

        static string RequireFormatValue(Dictionary<string, string> format, string key, string metaPath)
        {
            if (!format.TryGetValue(key, out string value))
            {
                throw new InvalidDataException(metaPath + "：缺 " + key);
            }

            return value;
        }

        static void RequireFile(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("录制文件夹里缺 " + Path.GetFileName(path) + "：" + path, path);
            }
        }
    }
}
