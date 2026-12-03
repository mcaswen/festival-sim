using System;
using System.Collections.Generic;
using System.IO;
using FestivalSIM.Recording.Core;
using NUnit.Framework;
using UnityEngine;

namespace FestivalSIM.Tests.EditMode
{
    public class TakeRoundTripTests
    {
        const double QuantizationStep = 1.0 / WavFormat.QuantizationScale;

        string _folder;

        [SetUp]
        public void CreateFolderPath()
        {
            // 放在项目的 Temp/ 下：Git 忽略，Unity 关闭时清掉
            _folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "FestivalSIM.Tests", Guid.NewGuid().ToString("N")));
        }

        [TearDown]
        public void DeleteFolder()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        [Test]
        public void FullTake_RoundTripsEveryPart()
        {
            Take take = BuildTake(50, true, true, 1);

            TakeWriter.Write(take, _folder);
            Take read = TakeReader.Read(_folder);

            AssertTakesEqual(take, read);
        }

        [Test]
        public void TextWithCommasQuotesNewlinesAndChinese_RoundTrips()
        {
            Take take = BuildTake(3, false, false, 0);
            take.Meta.Set("note", "a,b \"引号\"\r\n第二行，中文");
            take.Meta.Set("empty", string.Empty);
            take.AddEvent(0.25, TakeEventKind.DeviceDisconnected, "left, \"手柄\"\n断开");

            TakeWriter.Write(take, _folder);
            Take read = TakeReader.Read(_folder);

            AssertTakesEqual(take, read);
            Assert.That(read.Meta.GetOrDefault("note", null), Is.EqualTo("a,b \"引号\"\r\n第二行，中文"));
        }

        [Test]
        public void CsvFiles_StartWithUtf8Bom()
        {
            TakeWriter.Write(BuildTake(2, true, true, 0), _folder);

            foreach (string name in new[] { TakeWriter.MetaFileName, TakeWriter.FramesFileName, TakeWriter.HandsFileName, TakeWriter.EventsFileName, TakeWriter.VideoIndexFileName })
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(_folder, name));
                Assert.That(bytes.Length, Is.GreaterThanOrEqualTo(3), name);
                Assert.That(new[] { bytes[0], bytes[1], bytes[2] }, Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }), name);
            }
        }

        [Test]
        public void EmptyTake_RoundTrips()
        {
            Take take = BuildTake(0, false, false, 0);

            TakeWriter.Write(take, _folder);
            Take read = TakeReader.Read(_folder);

            AssertTakesEqual(take, read);
            Assert.That(read.Frames.RowCount, Is.EqualTo(0));
            Assert.That(read.Hands, Is.Null);
            Assert.That(read.Video, Is.Null);
            Assert.That(read.Audio, Is.Null);
        }

        [Test]
        public void SingleFrameWithoutAudioOrHands_RoundTrips()
        {
            Take take = BuildTake(1, false, true, 0);

            TakeWriter.Write(take, _folder);
            Take read = TakeReader.Read(_folder);

            AssertTakesEqual(take, read);
            Assert.That(File.Exists(Path.Combine(_folder, TakeWriter.AudioFileName)), Is.False);
            Assert.That(File.Exists(Path.Combine(_folder, TakeWriter.HandsFileName)), Is.False);
        }

        [Test]
        public void StereoAudio_RoundTripsWithinOneQuantizationStep()
        {
            Take take = BuildTake(5, false, false, 2);

            TakeWriter.Write(take, _folder);
            Take read = TakeReader.Read(_folder);

            AssertTakesEqual(take, read);
            Assert.That(read.Audio.Channels, Is.EqualTo(2));
        }

        [Test]
        public void Wav_LengthMatchesSampleRateAndChannels()
        {
            const int sampleRate = 48000;
            const int channels = 2;
            float[] samples = new float[sampleRate * 3 / 2 * channels];
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = (float)Math.Sin(i * 0.01) * 0.9f;
            }

            string path = Path.Combine(_folder, "test.wav");
            Directory.CreateDirectory(_folder);
            using (FileStream stream = new FileStream(path, FileMode.CreateNew))
            {
                WavFormat.Write(stream, samples, sampleRate, channels);
            }

            Assert.That(new FileInfo(path).Length, Is.EqualTo(44 + samples.Length * 2));
            using (FileStream stream = new FileStream(path, FileMode.Open))
            {
                WavFormat.Read(stream, out float[] read, out int readRate, out int readChannels);
                Assert.That(readRate, Is.EqualTo(sampleRate));
                Assert.That(readChannels, Is.EqualTo(channels));
                Assert.That(read.Length / readChannels / (double)readRate, Is.EqualTo(1.5).Within(1e-9));
                double maxError = 0;
                for (int i = 0; i < samples.Length; i++)
                {
                    maxError = Math.Max(maxError, Math.Abs(read[i] - samples[i]));
                }

                Assert.That(maxError, Is.LessThanOrEqualTo(QuantizationStep / 2 + 1e-7));
            }
        }

        [Test]
        public void ValuesOfEveryType_RoundTripExactly()
        {
            List<ColumnSpec> columns = new List<ColumnSpec>
            {
                new ColumnSpec("f", ColumnValueType.Float),
                new ColumnSpec("i", ColumnValueType.Int),
                new ColumnSpec("d", ColumnValueType.Double),
            };
            FrameTable frames = new FrameTable(columns, 7);
            float[] floats = { 0f, -0f, 1f / 3f, float.Epsilon, float.MaxValue, -float.MaxValue, 1e-30f, 123456.789f, float.NaN };
            double[] ints = { 0, -1, 2147483648.0, -9007199254740991.0, 1.5, double.NaN, 42, 7, 8 };
            double[] doubles = { 0, Math.PI, 1e-300, -1e300, 0.1, 1.0 / 90.0, double.NaN, double.Epsilon, 180.00000000000003 };
            System.Random random = new System.Random(20261203);
            int rows = floats.Length + 200;
            for (int row = 0; row < rows; row++)
            {
                Span<double> values = frames.AppendRow();
                bool fixedRow = row < floats.Length;
                values[0] = fixedRow ? floats[row] : (float)((random.NextDouble() - 0.5) * Math.Pow(10, random.Next(-20, 20)));
                values[1] = fixedRow ? ints[row] : random.Next(int.MinValue, int.MaxValue);
                values[2] = fixedRow ? doubles[row] : (random.NextDouble() - 0.5) * Math.Pow(10, random.Next(-200, 200));
            }

            Take take = new Take(new TakeMeta(), frames, null, null, null);
            TakeWriter.Write(take, _folder);
            Take read = TakeReader.Read(_folder);

            AssertTablesEqual(take.Frames, read.Frames, "frames");
        }

        [Test]
        public void ExistingFile_IsNotOverwritten()
        {
            Take take = BuildTake(2, false, false, 0);
            TakeWriter.Write(take, _folder);

            Assert.Throws<IOException>(() => TakeWriter.Write(take, _folder));
        }

        [Test]
        public void FolderWithVideoImages_IsAccepted()
        {
            Directory.CreateDirectory(Path.Combine(_folder, TakeWriter.VideoDirectoryName));
            File.WriteAllBytes(Path.Combine(_folder, TakeWriter.VideoDirectoryName, "000001.jpg"), new byte[] { 1, 2, 3 });
            Take take = BuildTake(4, false, true, 0);

            TakeWriter.Write(take, _folder);

            AssertTakesEqual(take, TakeReader.Read(_folder));
        }

        [Test]
        public void MissingMeta_ThrowsWithFileName()
        {
            TakeWriter.Write(BuildTake(2, false, false, 0), _folder);
            File.Delete(Path.Combine(_folder, TakeWriter.MetaFileName));

            FileNotFoundException exception = Assert.Throws<FileNotFoundException>(() => TakeReader.Read(_folder));
            StringAssert.Contains(TakeWriter.MetaFileName, exception.Message);
        }

        [Test]
        public void MissingListedFile_ThrowsWithFileName()
        {
            TakeWriter.Write(BuildTake(2, true, false, 1), _folder);
            File.Delete(Path.Combine(_folder, TakeWriter.HandsFileName));

            FileNotFoundException exception = Assert.Throws<FileNotFoundException>(() => TakeReader.Read(_folder));
            StringAssert.Contains(TakeWriter.HandsFileName, exception.Message);
        }

        [Test]
        public void UnknownFormatVersion_ThrowsWithFileName()
        {
            TakeWriter.Write(BuildTake(2, false, false, 0), _folder);
            string metaPath = Path.Combine(_folder, TakeWriter.MetaFileName);
            string text = File.ReadAllText(metaPath);
            File.WriteAllText(metaPath, text.Replace(TakeWriter.VersionKey + ",1", TakeWriter.VersionKey + ",99"), CsvFormat.Utf8WithBom);

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() => TakeReader.Read(_folder));
            StringAssert.Contains(TakeWriter.MetaFileName, exception.Message);
            StringAssert.Contains("99", exception.Message);
        }

        [Test]
        public void MalformedRow_ThrowsWithFileNameAndLine()
        {
            TakeWriter.Write(BuildTake(3, false, false, 0), _folder);
            string framesPath = Path.Combine(_folder, TakeWriter.FramesFileName);
            File.AppendAllText(framesPath, "1,2,3\r\n");

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() => TakeReader.Read(_folder));
            StringAssert.Contains(TakeWriter.FramesFileName, exception.Message);
            StringAssert.Contains("第 5 行", exception.Message);
        }

        [Test]
        public void FormatKeys_AreRejectedByTakeMeta()
        {
            TakeMeta meta = new TakeMeta();

            Assert.Throws<ArgumentException>(() => meta.Set(TakeWriter.VersionKey, "2"));
        }

        /// <summary>
        /// 造一段各部分都有数据的录制；frameCount 为 0 时是开始就停止的空录制，channels 为 0 时没有声音
        /// </summary>
        static Take BuildTake(int frameCount, bool withHands, bool withVideo, int channels)
        {
            TakeMeta meta = new TakeMeta();
            meta.Set(TakeMetaKeys.Label, "wave");
            meta.SetNumber(TakeMetaKeys.RefreshRate, 90);
            meta.SetFlag(TakeMetaKeys.SelfTest, false);
            meta.Set(TakeMetaKeys.LabelTable, LabelTable.CreateDefault().ToCsv());

            List<ColumnSpec> frameColumns = new List<ColumnSpec>(FrameColumns.FixedFrameColumns)
            {
                new ColumnSpec("right.trigger", ColumnValueType.Float),
                new ColumnSpec("right.trackingState", ColumnValueType.Int),
            };
            FrameTable frames = new FrameTable(frameColumns, 16);
            System.Random random = new System.Random(frameCount + 7);
            for (int i = 0; i < frameCount; i++)
            {
                Span<double> row = frames.AppendRow();
                row[0] = i / 90.0;
                row[1] = i;
                row[2] = (float)(1 / 90.0);
                row[3] = 1;
                row[4] = i * 533;
                row[5] = (float)random.NextDouble();
                row[6] = (float)random.NextDouble();
                row[7] = i % 4;
            }

            if (frameCount > 2)
            {
                frames.Set(1, 6, double.NaN);
            }

            FrameTable hands = null;
            if (withHands)
            {
                hands = new FrameTable(FrameColumns.BuildHandColumns(new[] { "Wrist", "IndexTip" }), 16);
                for (int i = 0; i < frameCount; i++)
                {
                    Span<double> row = hands.AppendRow();
                    row[0] = i / 90.0;
                    row[1] = i;
                    for (int column = 2; column < hands.ColumnCount; column++)
                    {
                        row[column] = hands.Columns[column].Type == ColumnValueType.Int ? i % 2 : (float)random.NextDouble();
                    }
                }
            }

            FrameTable video = null;
            if (withVideo)
            {
                video = new FrameTable(FrameColumns.VideoColumns, 16);
                for (int i = 0; i < frameCount; i += 3)
                {
                    Span<double> row = video.AppendRow();
                    row[0] = i / 90.0 + 0.001;
                    row[1] = i;
                    row[2] = i / 3 + 1;
                }
            }

            TakeAudio audio = null;
            if (channels > 0)
            {
                audio = new TakeAudio(48000, channels);
                float[] block = new float[533 * channels];
                for (int frame = 0; frame < frameCount; frame++)
                {
                    for (int i = 0; i < block.Length; i++)
                    {
                        block[i] = (float)Math.Sin((frame * block.Length + i) * 0.05) * 0.8f;
                    }

                    audio.Append(block, 0, block.Length);
                }
            }

            Take take = new Take(meta, frames, hands, video, audio);
            take.AddEvent(0, TakeEventKind.Start, "wave");
            if (frameCount > 0)
            {
                take.AddEvent(0.5, TakeEventKind.Repetition, "1");
                take.AddEvent(frameCount / 90.0, TakeEventKind.Stop, "manual");
            }

            return take;
        }

        static void AssertTakesEqual(Take expected, Take actual)
        {
            Assert.That(actual.Meta.Entries, Is.EqualTo(expected.Meta.Entries), "meta");
            AssertTablesEqual(expected.Frames, actual.Frames, "frames");
            AssertTablesEqual(expected.Hands, actual.Hands, "hands");
            AssertTablesEqual(expected.Video, actual.Video, "video");

            Assert.That(actual.Events.Count, Is.EqualTo(expected.Events.Count), "事件数");
            for (int i = 0; i < expected.Events.Count; i++)
            {
                Assert.That(actual.Events[i].Time, Is.EqualTo(expected.Events[i].Time), "事件时刻 " + i);
                Assert.That(actual.Events[i].Kind, Is.EqualTo(expected.Events[i].Kind), "事件种类 " + i);
                Assert.That(actual.Events[i].Value, Is.EqualTo(expected.Events[i].Value), "事件值 " + i);
            }

            if (expected.Audio == null)
            {
                Assert.That(actual.Audio, Is.Null, "audio");
                return;
            }

            Assert.That(actual.Audio, Is.Not.Null, "audio");
            Assert.That(actual.Audio.SampleRate, Is.EqualTo(expected.Audio.SampleRate));
            Assert.That(actual.Audio.Channels, Is.EqualTo(expected.Audio.Channels));
            Assert.That(actual.Audio.SampleCount, Is.EqualTo(expected.Audio.SampleCount));
            for (long i = 0; i < expected.Audio.SampleCount; i++)
            {
                double error = Math.Abs(actual.Audio.Get(i) - expected.Audio.Get(i));
                if (error > QuantizationStep)
                {
                    Assert.Fail("样本 " + i + " 的误差 " + error + " 超过一个量化步长");
                }
            }
        }

        static void AssertTablesEqual(FrameTable expected, FrameTable actual, string name)
        {
            if (expected == null)
            {
                Assert.That(actual, Is.Null, name);
                return;
            }

            Assert.That(actual, Is.Not.Null, name);
            Assert.That(actual.Columns, Is.EqualTo(expected.Columns), name + " 的列");
            Assert.That(actual.RowCount, Is.EqualTo(expected.RowCount), name + " 的行数");
            for (int row = 0; row < expected.RowCount; row++)
            {
                for (int column = 0; column < expected.ColumnCount; column++)
                {
                    double want = expected.Get(row, column);
                    double got = actual.Get(row, column);
                    bool same = double.IsNaN(want) ? double.IsNaN(got) : want.Equals(got);
                    if (!same)
                    {
                        Assert.Fail(name + " 第 " + row + " 行 " + expected.Columns[column].Name + "：写的是 " + want.ToString("R") + "，读回 " + got.ToString("R"));
                    }
                }
            }
        }
    }
}
