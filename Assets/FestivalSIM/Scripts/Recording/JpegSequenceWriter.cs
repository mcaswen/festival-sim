using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace FestivalSIM.Recording
{
    /// <summary>
    /// 一段录制的画面编码器：固定个数的像素缓冲轮流用，后台线程编码 JPEG，按序号写进 video/
    /// 主线程拿不到空缓冲时由调用方丢掉这一帧，不等后台，免得卡住画面
    /// </summary>
    public sealed class JpegSequenceWriter
    {
        readonly string _directory;
        readonly uint _width;
        readonly uint _height;
        readonly int _quality;
        readonly ConcurrentQueue<Color32[]> _free = new ConcurrentQueue<Color32[]>();
        readonly BlockingCollection<Job> _jobs = new BlockingCollection<Job>(new ConcurrentQueue<Job>());
        readonly Thread _thread;
        int _nextIndex;
        long _written;
        long _failed;
        string _lastError;

        /// <summary>
        /// 一张待编码的画面：像素缓冲和画面序号
        /// </summary>
        readonly struct Job
        {
            public Job(Color32[] pixels, int index)
            {
                Pixels = pixels;
                Index = index;
            }

            public Color32[] Pixels { get; }

            public int Index { get; }
        }

        public JpegSequenceWriter(string directory, int width, int height, int quality, int bufferCount)
        {
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "画面尺寸要大于 0");
            }

            _directory = directory;
            _width = (uint)width;
            _height = (uint)height;
            _quality = Mathf.Clamp(quality, 1, 100);
            Directory.CreateDirectory(directory);
            for (int i = 0; i < Math.Max(1, bufferCount); i++)
            {
                _free.Enqueue(new Color32[width * height]);
            }

            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "FestivalSIM JPEG",
            };
            _thread.Start();
        }

        public int Width => (int)_width;

        public int Height => (int)_height;

        public long Written => Interlocked.Read(ref _written);

        public long Failed => Interlocked.Read(ref _failed);

        public string LastError => Volatile.Read(ref _lastError);

        /// <summary>
        /// 画面序号从 1 起，文件名 000001.jpg
        /// </summary>
        public static string ImageFileName(int index)
        {
            return index.ToString("000000", CultureInfo.InvariantCulture) + ".jpg";
        }

        public bool TryRent(out Color32[] pixels)
        {
            return _free.TryDequeue(out pixels);
        }

        /// <summary>
        /// 交出填好的缓冲，返回这张画面的序号；编码完缓冲自动归还
        /// </summary>
        public int Submit(Color32[] pixels)
        {
            _nextIndex++;
            _jobs.Add(new Job(pixels, _nextIndex));
            return _nextIndex;
        }

        /// <summary>
        /// 不再交新画面；之后用 Wait 等后台写完
        /// </summary>
        public void Complete()
        {
            _jobs.CompleteAdding();
        }

        public bool Wait(int millisecondsTimeout)
        {
            return _thread.Join(millisecondsTimeout);
        }

        void Run()
        {
            foreach (Job job in _jobs.GetConsumingEnumerable())
            {
                try
                {
                    // EncodeArrayToJPG 可以在后台线程调用；像素按 Unity 纹理的行序（最下一行在前）
                    byte[] jpeg = ImageConversion.EncodeArrayToJPG(job.Pixels, GraphicsFormat.R8G8B8A8_SRGB, _width, _height, 0, _quality);
                    File.WriteAllBytes(Path.Combine(_directory, ImageFileName(job.Index)), jpeg);
                    Interlocked.Increment(ref _written);
                }
                catch (Exception exception)
                {
                    Interlocked.Increment(ref _failed);
                    Volatile.Write(ref _lastError, exception.Message);
                }
                finally
                {
                    _free.Enqueue(job.Pixels);
                }
            }
        }
    }
}
