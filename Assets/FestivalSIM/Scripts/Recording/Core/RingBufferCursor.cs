using System;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 麦克风环形缓冲的位置换算：由每帧看到的写入位置算出累计写入的样本数，再按块取出新样本
    /// 写入位置只在一圈之内有意义，跨了几圈按两次观察之间经过的时间判断
    /// </summary>
    public sealed class RingBufferCursor
    {
        int _basePosition;
        int _lastPosition;
        double _lastTime;
        long _totalWritten;
        long _totalRead;

        public RingBufferCursor(int bufferLength, int sampleRate)
        {
            if (bufferLength <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(bufferLength), bufferLength, "缓冲长度要大于 0");
            }

            if (sampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "采样率要大于 0");
            }

            BufferLength = bufferLength;
            SampleRate = sampleRate;
        }

        public int BufferLength { get; }

        public int SampleRate { get; }

        /// <summary>
        /// 从 Reset 起累计写入的样本数（采样帧），帧表的 mic.pos 记的就是它
        /// </summary>
        public long TotalWritten => _totalWritten;

        /// <summary>
        /// 从 Reset 起累计取走的样本数，含被覆盖、补了静音的部分
        /// </summary>
        public long TotalRead => _totalRead;

        public long Pending => _totalWritten - _totalRead;

        /// <summary>
        /// 从当前写入位置开始计数，之前缓冲里的样本都不要
        /// </summary>
        public void Reset(int writePosition, double time)
        {
            CheckPosition(writePosition);
            _basePosition = writePosition;
            _lastPosition = writePosition;
            _lastTime = time;
            _totalWritten = 0;
            _totalRead = 0;
        }

        /// <summary>
        /// 记下这一帧看到的写入位置，返回这次新写入的样本数
        /// 位置差加上整圈数；整圈数取让总数最接近"经过时间乘采样率"的那个
        /// </summary>
        public long Observe(int writePosition, double time)
        {
            CheckPosition(writePosition);
            int delta = writePosition - _lastPosition;
            if (delta < 0)
            {
                delta += BufferLength;
            }

            double elapsedSamples = (time - _lastTime) * SampleRate;
            long laps = (long)Math.Round((elapsedSamples - delta) / BufferLength);
            if (laps < 0)
            {
                laps = 0;
            }

            long written = delta + laps * BufferLength;
            _totalWritten += written;
            _lastPosition = writePosition;
            _lastTime = time;
            return written;
        }

        /// <summary>
        /// 取出最多 maxCount 个样本：返回个数，bufferStart 是它们在缓冲里的起点（可能回绕）
        /// 积压超过一整个缓冲时，最早的样本已被覆盖，个数放进 overwritten，调用方补静音
        /// </summary>
        public int Read(int maxCount, out int bufferStart, out long overwritten)
        {
            if (maxCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCount), maxCount, "个数不能为负");
            }

            overwritten = 0;
            long pending = Pending;
            if (pending > BufferLength)
            {
                overwritten = pending - BufferLength;
                _totalRead += overwritten;
                pending = BufferLength;
            }

            int count = (int)Math.Min(pending, maxCount);
            bufferStart = (int)((_basePosition + _totalRead) % BufferLength);
            _totalRead += count;
            return count;
        }

        void CheckPosition(int writePosition)
        {
            if (writePosition < 0 || writePosition >= BufferLength)
            {
                throw new ArgumentOutOfRangeException(nameof(writePosition), writePosition, "写入位置超出缓冲长度");
            }
        }
    }
}
