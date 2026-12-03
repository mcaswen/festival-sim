using System;
using System.IO;
using System.Text;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 16 位 PCM 的 WAV 读写；多声道按声道交错
    /// 样本是 -1 到 1 的 float，写的时候乘 32767 取整，读的时候除回去，误差在半个量化步长以内
    /// </summary>
    public static class WavFormat
    {
        public const float QuantizationScale = 32767f;

        const short PcmFormat = 1;
        const short BitsPerSample = 16;
        const int BytesPerSample = 2;
        const int HeaderBytesBeforeData = 36;
        const int BlockSamples = 4096;

        public static void Write(Stream stream, float[] samples, int sampleRate, int channels)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            if (samples == null)
            {
                throw new ArgumentNullException(nameof(samples));
            }

            if (sampleRate <= 0 || channels <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate), "采样率和声道数要大于 0");
            }

            if (samples.Length % channels != 0)
            {
                throw new ArgumentException("样本数不是声道数的整数倍", nameof(samples));
            }

            long dataBytes = (long)samples.Length * BytesPerSample;
            if (dataBytes > uint.MaxValue - HeaderBytesBeforeData)
            {
                throw new ArgumentException("声音太长，超出 WAV 的 4 GB 上限", nameof(samples));
            }

            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.ASCII, true))
            {
                WriteTag(writer, "RIFF");
                writer.Write((uint)(HeaderBytesBeforeData + dataBytes));
                WriteTag(writer, "WAVE");
                WriteTag(writer, "fmt ");
                writer.Write(16);
                writer.Write(PcmFormat);
                writer.Write((short)channels);
                writer.Write(sampleRate);
                writer.Write(sampleRate * channels * BytesPerSample);
                writer.Write((short)(channels * BytesPerSample));
                writer.Write(BitsPerSample);
                WriteTag(writer, "data");
                writer.Write((uint)dataBytes);

                byte[] block = new byte[BlockSamples * BytesPerSample];
                int offset = 0;
                while (offset < samples.Length)
                {
                    int count = Math.Min(BlockSamples, samples.Length - offset);
                    for (int i = 0; i < count; i++)
                    {
                        short value = Quantize(samples[offset + i]);
                        block[i * 2] = (byte)(value & 0xFF);
                        block[i * 2 + 1] = (byte)((value >> 8) & 0xFF);
                    }

                    writer.Write(block, 0, count * BytesPerSample);
                    offset += count;
                }
            }
        }

        /// <summary>
        /// 读 16 位 PCM 的 WAV；不是 RIFF/WAVE、不是 16 位 PCM 或缺数据块时抛 InvalidDataException
        /// </summary>
        public static void Read(Stream stream, out float[] samples, out int sampleRate, out int channels)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            using (BinaryReader reader = new BinaryReader(stream, Encoding.ASCII, true))
            {
                if (ReadTag(reader) != "RIFF")
                {
                    throw new InvalidDataException("不是 RIFF 文件");
                }

                reader.ReadUInt32();
                if (ReadTag(reader) != "WAVE")
                {
                    throw new InvalidDataException("不是 WAVE 文件");
                }

                sampleRate = 0;
                channels = 0;
                bool hasFormat = false;
                while (true)
                {
                    string tag = ReadTag(reader);
                    if (tag == null)
                    {
                        throw new InvalidDataException("没有找到 data 块");
                    }

                    uint size = reader.ReadUInt32();
                    if (tag == "fmt ")
                    {
                        if (size < 16)
                        {
                            throw new InvalidDataException("fmt 块太短");
                        }

                        short format = reader.ReadInt16();
                        channels = reader.ReadInt16();
                        sampleRate = reader.ReadInt32();
                        reader.ReadInt32();
                        reader.ReadInt16();
                        short bits = reader.ReadInt16();
                        if (format != PcmFormat || bits != BitsPerSample || channels <= 0 || sampleRate <= 0)
                        {
                            throw new InvalidDataException("只支持 16 位 PCM，这个文件的格式是 " + format + "、" + bits + " 位");
                        }

                        Skip(reader, size - 16 + (size & 1));
                        hasFormat = true;
                    }
                    else if (tag == "data")
                    {
                        if (!hasFormat)
                        {
                            throw new InvalidDataException("data 块出现在 fmt 块之前");
                        }

                        samples = ReadSamples(reader, size);
                        return;
                    }
                    else
                    {
                        Skip(reader, size + (size & 1));
                    }
                }
            }
        }

        public static short Quantize(float sample)
        {
            if (float.IsNaN(sample))
            {
                return 0;
            }

            float clamped = Math.Max(-1f, Math.Min(1f, sample));
            return (short)Math.Round(clamped * QuantizationScale, MidpointRounding.AwayFromZero);
        }

        public static float Dequantize(short value)
        {
            return value / QuantizationScale;
        }

        static float[] ReadSamples(BinaryReader reader, uint size)
        {
            int count = (int)(size / BytesPerSample);
            float[] samples = new float[count];
            byte[] block = new byte[BlockSamples * BytesPerSample];
            int offset = 0;
            while (offset < count)
            {
                int want = Math.Min(BlockSamples, count - offset);
                int read = reader.Read(block, 0, want * BytesPerSample);
                if (read < want * BytesPerSample)
                {
                    throw new InvalidDataException("data 块比声明的短");
                }

                for (int i = 0; i < want; i++)
                {
                    short value = (short)(block[i * 2] | (block[i * 2 + 1] << 8));
                    samples[offset + i] = Dequantize(value);
                }

                offset += want;
            }

            return samples;
        }

        static void WriteTag(BinaryWriter writer, string tag)
        {
            for (int i = 0; i < 4; i++)
            {
                writer.Write((byte)tag[i]);
            }
        }

        static string ReadTag(BinaryReader reader)
        {
            byte[] bytes = reader.ReadBytes(4);
            if (bytes.Length < 4)
            {
                return null;
            }

            return Encoding.ASCII.GetString(bytes);
        }

        static void Skip(BinaryReader reader, long count)
        {
            if (count <= 0)
            {
                return;
            }

            byte[] skipped = reader.ReadBytes((int)count);
            if (skipped.Length < count)
            {
                throw new InvalidDataException("块比声明的短");
            }
        }
    }
}
