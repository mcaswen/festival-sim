using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 把一段录制写进一个文件夹：各表、事件和声音先写，meta.csv 最后写，作为写完的标志
    /// 可以在后台线程调用；文件夹可以已存在（画面边录边写在 video/ 里），要写的文件已存在时报错
    /// </summary>
    public static class TakeWriter
    {
        public const int FormatVersion = 1;

        public const string MetaFileName = "meta.csv";
        public const string FramesFileName = "frames.csv";
        public const string HandsFileName = "hands.csv";
        public const string EventsFileName = "events.csv";
        public const string VideoIndexFileName = "video.csv";
        public const string AudioFileName = "audio.wav";
        public const string VideoDirectoryName = "video";

        public const string VersionKey = TakeMeta.FormatKeyPrefix + "version";
        public const string FilesKey = TakeMeta.FormatKeyPrefix + "files";
        public const string FramesTypesKey = TakeMeta.FormatKeyPrefix + "frames_types";
        public const string HandsTypesKey = TakeMeta.FormatKeyPrefix + "hands_types";
        public const string VideoTypesKey = TakeMeta.FormatKeyPrefix + "video_types";

        /// <summary>
        /// format.files 和 format.*_types 里各项之间的分隔符
        /// </summary>
        public const char ListSeparator = ';';

        static readonly string[] MetaHeader = { "key", "value" };
        static readonly string[] EventsHeader = { "t", "kind", "value" };

        public static void Write(Take take, string folder)
        {
            if (take == null)
            {
                throw new ArgumentNullException(nameof(take));
            }

            if (string.IsNullOrEmpty(folder))
            {
                throw new ArgumentException("文件夹路径不能为空", nameof(folder));
            }

            Directory.CreateDirectory(folder);
            List<string> files = new List<string>();
            List<KeyValuePair<string, string>> formatEntries = new List<KeyValuePair<string, string>>();

            WriteTable(take.Frames, Path.Combine(folder, FramesFileName));
            files.Add(FramesFileName);
            formatEntries.Add(new KeyValuePair<string, string>(FramesTypesKey, TypeList(take.Frames)));

            if (take.Hands != null)
            {
                WriteTable(take.Hands, Path.Combine(folder, HandsFileName));
                files.Add(HandsFileName);
                formatEntries.Add(new KeyValuePair<string, string>(HandsTypesKey, TypeList(take.Hands)));
            }

            if (take.Video != null)
            {
                WriteTable(take.Video, Path.Combine(folder, VideoIndexFileName));
                files.Add(VideoIndexFileName);
                formatEntries.Add(new KeyValuePair<string, string>(VideoTypesKey, TypeList(take.Video)));
            }

            WriteEvents(take.Events, Path.Combine(folder, EventsFileName));
            files.Add(EventsFileName);

            if (take.Audio != null)
            {
                using (FileStream stream = new FileStream(Path.Combine(folder, AudioFileName), FileMode.CreateNew, FileAccess.Write))
                {
                    WavFormat.Write(stream, take.Audio.ToArray(), take.Audio.SampleRate, take.Audio.Channels);
                }

                files.Add(AudioFileName);
            }

            WriteMeta(take.Meta, formatEntries, files, Path.Combine(folder, MetaFileName));
        }

        static void WriteTable(FrameTable table, string path)
        {
            using (StreamWriter writer = CsvFormat.CreateFile(path))
            {
                string[] header = new string[table.ColumnCount];
                for (int column = 0; column < table.ColumnCount; column++)
                {
                    header[column] = table.Columns[column].Name;
                }

                CsvFormat.WriteRecord(writer, header);
                for (int row = 0; row < table.RowCount; row++)
                {
                    for (int column = 0; column < table.ColumnCount; column++)
                    {
                        if (column > 0)
                        {
                            writer.Write(',');
                        }

                        writer.Write(CsvFormat.FormatNumber(table.Get(row, column), table.Columns[column].Type));
                    }

                    writer.WriteLine();
                }
            }
        }

        static void WriteEvents(IReadOnlyList<TakeEvent> events, string path)
        {
            using (StreamWriter writer = CsvFormat.CreateFile(path))
            {
                CsvFormat.WriteRecord(writer, EventsHeader);
                string[] fields = new string[3];
                foreach (TakeEvent takeEvent in events)
                {
                    fields[0] = CsvFormat.FormatDouble(takeEvent.Time);
                    fields[1] = TakeEvent.KindName(takeEvent.Kind);
                    fields[2] = takeEvent.Value;
                    CsvFormat.WriteRecord(writer, fields);
                }
            }
        }

        static void WriteMeta(TakeMeta meta, List<KeyValuePair<string, string>> formatEntries, List<string> files, string path)
        {
            using (StreamWriter writer = CsvFormat.CreateFile(path))
            {
                CsvFormat.WriteRecord(writer, MetaHeader);
                string[] fields = new string[2];
                WriteEntry(writer, fields, VersionKey, FormatVersion.ToString(CultureInfo.InvariantCulture));
                WriteEntry(writer, fields, FilesKey, string.Join(ListSeparator.ToString(), files));
                foreach (KeyValuePair<string, string> entry in formatEntries)
                {
                    WriteEntry(writer, fields, entry.Key, entry.Value);
                }

                foreach (KeyValuePair<string, string> entry in meta.Entries)
                {
                    WriteEntry(writer, fields, entry.Key, entry.Value);
                }
            }
        }

        static void WriteEntry(StreamWriter writer, string[] fields, string key, string value)
        {
            fields[0] = key;
            fields[1] = value;
            CsvFormat.WriteRecord(writer, fields);
        }

        static string TypeList(FrameTable table)
        {
            StringBuilder builder = new StringBuilder(table.ColumnCount * 6);
            for (int column = 0; column < table.ColumnCount; column++)
            {
                if (column > 0)
                {
                    builder.Append(ListSeparator);
                }

                builder.Append(ColumnSpec.TypeName(table.Columns[column].Type));
            }

            return builder.ToString();
        }
    }
}
