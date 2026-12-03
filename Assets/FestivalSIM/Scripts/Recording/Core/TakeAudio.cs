using System;
using System.Collections.Generic;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 一段录制的麦克风声音：多声道时按声道交错存放，按块扩容
    /// 第 i 个采样帧对应麦克风累计的第 i 个样本，帧表的 mic.pos 按这个计数
    /// </summary>
    public sealed class TakeAudio
    {
        const int ChunkLength = 1 << 18;

        readonly List<float[]> _chunks = new List<float[]>();
        long _sampleCount;

        public TakeAudio(int sampleRate, int channels)
        {
            if (sampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "采样率要大于 0");
            }

            if (channels <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(channels), channels, "声道数要大于 0");
            }

            SampleRate = sampleRate;
            Channels = channels;
        }

        public int SampleRate { get; }

        public int Channels { get; }

        /// <summary>
        /// 存了多少个值（交错计数，等于采样帧数乘声道数）
        /// </summary>
        public long SampleCount => _sampleCount;

        public long FrameCount => _sampleCount / Channels;

        public void Append(float[] source, int offset, int count)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            if (offset < 0 || count < 0 || offset + count > source.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "超出源数组范围");
            }

            int copied = 0;
            while (copied < count)
            {
                float[] chunk = ChunkForNextSample(out int positionInChunk);
                int length = Math.Min(count - copied, ChunkLength - positionInChunk);
                Array.Copy(source, offset + copied, chunk, positionInChunk, length);
                copied += length;
                _sampleCount += length;
            }
        }

        /// <summary>
        /// 补一段静音，用于麦克风缓冲被覆盖、样本已经取不回的时候
        /// </summary>
        public void AppendSilence(long count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "数目不能为负");
            }

            long written = 0;
            while (written < count)
            {
                float[] chunk = ChunkForNextSample(out int positionInChunk);
                int length = (int)Math.Min(count - written, ChunkLength - positionInChunk);
                Array.Clear(chunk, positionInChunk, length);
                written += length;
                _sampleCount += length;
            }
        }

        public float Get(long index)
        {
            if (index < 0 || index >= _sampleCount)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "样本序号超出范围");
            }

            return _chunks[(int)(index / ChunkLength)][index % ChunkLength];
        }

        /// <summary>
        /// 把全部样本复制成一个数组，写盘时在后台线程调用
        /// </summary>
        public float[] ToArray()
        {
            float[] samples = new float[_sampleCount];
            long copied = 0;
            for (int i = 0; i < _chunks.Count && copied < _sampleCount; i++)
            {
                int length = (int)Math.Min(ChunkLength, _sampleCount - copied);
                Array.Copy(_chunks[i], 0, samples, copied, length);
                copied += length;
            }

            return samples;
        }

        float[] ChunkForNextSample(out int positionInChunk)
        {
            int chunkIndex = (int)(_sampleCount / ChunkLength);
            positionInChunk = (int)(_sampleCount % ChunkLength);
            if (chunkIndex == _chunks.Count)
            {
                _chunks.Add(new float[ChunkLength]);
            }

            return _chunks[chunkIndex];
        }
    }
}
