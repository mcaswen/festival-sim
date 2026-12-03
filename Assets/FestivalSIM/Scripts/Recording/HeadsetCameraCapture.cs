using System;
using System.Collections.Generic;
using FestivalSIM.Recording.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace FestivalSIM.Recording
{
    /// <summary>
    /// 头显前置摄像头：按名字找到并打开（WebCamTexture），空闲时也开着，开始录制没有延迟
    /// 录制中每当有新画面，读进复用的像素缓冲交给 JpegSequenceWriter；后台来不及时丢帧并计数
    /// </summary>
    public sealed class HeadsetCameraCapture : MonoBehaviour
    {
        static readonly string[] HeadsetKeywords = { "VIVE", "HTC" };

        [SerializeField, Tooltip("请求的画面宽度，实际按设备支持的最接近值；命令行 -cameraWidth 可覆盖")]
        int _requestedWidth = 1280;

        [SerializeField, Tooltip("请求的画面高度；命令行 -cameraHeight 可覆盖")]
        int _requestedHeight = 960;

        [SerializeField, Tooltip("请求的帧率；命令行 -cameraFps 可覆盖")]
        int _requestedFps = 60;

        [SerializeField, Tooltip("录制时最多每秒存几张，0 为不限；命令行 -cameraMaxFps 可覆盖")]
        int _maxCaptureFps;

        [SerializeField, Tooltip("JPEG 质量 1～100；命令行 -jpegQuality 可覆盖")]
        int _jpegQuality = 75;

        [SerializeField, Tooltip("预先分配的像素缓冲个数，都在编码时新画面就丢掉")]
        int _bufferCount = 4;

        WebCamDevice[] _devices = new WebCamDevice[0];
        int _deviceIndex = -1;
        WebCamTexture _texture;
        JpegSequenceWriter _writer;
        double _lastCaptureTime;
        long _dropped;
        int _framesThisSecond;
        double _secondStart;
        float _measuredFps;
        string _status = "没有摄像头";

        public bool IsAvailable => _texture != null && _texture.isPlaying && _texture.width > 16;

        public string DeviceName => _deviceIndex >= 0 ? _devices[_deviceIndex].name : null;

        public int Width => IsAvailable ? _texture.width : 0;

        public int Height => IsAvailable ? _texture.height : 0;

        /// <summary>
        /// 最近一秒摄像头实际送来的新画面数
        /// </summary>
        public float MeasuredFps => _measuredFps;

        public string Status => _status;

        /// <summary>
        /// 读命令行覆盖值，列出摄像头，自动选名字带 VIVE 或 HTC 的那个；没有图形设备时不开
        /// </summary>
        public void Open()
        {
            ApplyArgument("-cameraWidth", ref _requestedWidth);
            ApplyArgument("-cameraHeight", ref _requestedHeight);
            ApplyArgument("-cameraFps", ref _requestedFps);
            ApplyArgument("-cameraMaxFps", ref _maxCaptureFps);
            ApplyArgument("-jpegQuality", ref _jpegQuality);
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                _status = "没有图形设备，不开摄像头";
                return;
            }

            _devices = WebCamTexture.devices;
            _deviceIndex = FindHeadsetCamera(_devices);
            if (_deviceIndex < 0)
            {
                _status = _devices.Length == 0 ? "没有摄像头" : "没找到头显摄像头，按 C 换摄像头";
                return;
            }

            StartDevice();
        }

        /// <summary>
        /// 按顺序换到下一个摄像头，最后一个之后是"不用摄像头"；只在空闲时调用
        /// </summary>
        public void SelectNext()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                return;
            }

            StopDevice();
            _devices = WebCamTexture.devices;
            _deviceIndex++;
            if (_deviceIndex >= _devices.Length)
            {
                _deviceIndex = -1;
                _status = "不用摄像头（按 C 换回）";
                return;
            }

            StartDevice();
        }

        /// <summary>
        /// 每帧调用：统计摄像头实际帧率
        /// </summary>
        public void Tick(double now)
        {
            if (!IsAvailable)
            {
                return;
            }

            if (_texture.didUpdateThisFrame)
            {
                _framesThisSecond++;
            }

            if (now - _secondStart >= 1.0)
            {
                _measuredFps = (float)(_framesThisSecond / (now - _secondStart));
                _framesThisSecond = 0;
                _secondStart = now;
            }
        }

        /// <summary>
        /// 开始一段：建编码器和视频索引表；摄像头不可用时返回 null
        /// </summary>
        public FrameTable BeginTake(string takeFolder)
        {
            if (!IsAvailable)
            {
                return null;
            }

            string directory = System.IO.Path.Combine(takeFolder, TakeWriter.VideoDirectoryName);
            _writer = new JpegSequenceWriter(directory, _texture.width, _texture.height, _jpegQuality, _bufferCount);
            _dropped = 0;
            _lastCaptureTime = double.NegativeInfinity;
            return new FrameTable(FrameColumns.VideoColumns);
        }

        /// <summary>
        /// 每帧调用：摄像头有新画面时读出像素交给编码器，在视频索引表里记一行
        /// </summary>
        public void Sample(FrameTable video, double time, int frame, double now)
        {
            if (_writer == null || !IsAvailable || !_texture.didUpdateThisFrame)
            {
                return;
            }

            if (_maxCaptureFps > 0 && now - _lastCaptureTime < 1.0 / _maxCaptureFps)
            {
                return;
            }

            if (_texture.width != _writer.Width || _texture.height != _writer.Height || !_writer.TryRent(out Color32[] pixels))
            {
                _dropped++;
                return;
            }

            _texture.GetPixels32(pixels);
            int image = _writer.Submit(pixels);
            _lastCaptureTime = now;
            Span<double> row = video.AppendRow();
            row[0] = time;
            row[1] = frame;
            row[2] = image;
        }

        /// <summary>
        /// 结束一段：交出编码器（由保存任务等它写完）和丢掉的画面数
        /// </summary>
        public JpegSequenceWriter EndTake(out long dropped)
        {
            JpegSequenceWriter writer = _writer;
            dropped = _dropped;
            _writer = null;
            writer?.Complete();
            return writer;
        }

        public void FillMeta(TakeMeta meta)
        {
            meta.Set(TakeMetaKeys.CameraStatus, IsAvailable ? "ok" : _status);
            meta.Set(TakeMetaKeys.CameraDevice, DeviceName ?? string.Empty);
            meta.SetInteger(TakeMetaKeys.CameraWidth, Width);
            meta.SetInteger(TakeMetaKeys.CameraHeight, Height);
            meta.Set(TakeMetaKeys.CameraRequested, _requestedWidth + "x" + _requestedHeight + "@" + _requestedFps);
            meta.SetInteger(TakeMetaKeys.CameraMaxCaptureFps, _maxCaptureFps);
            meta.SetNumber(TakeMetaKeys.CameraMeasuredFps, _measuredFps);
            meta.SetInteger(TakeMetaKeys.CameraJpegQuality, _jpegQuality);
            meta.SetFlag(TakeMetaKeys.CameraVerticallyMirrored, IsAvailable && _texture.videoVerticallyMirrored);
            List<string> names = new List<string>(_devices.Length);
            foreach (WebCamDevice device in _devices)
            {
                names.Add(device.name);
            }

            meta.Set(TakeMetaKeys.CameraAvailable, string.Join(" | ", names));
        }

        void OnDisable()
        {
            StopDevice();
        }

        void StartDevice()
        {
            _texture = new WebCamTexture(DeviceName, _requestedWidth, _requestedHeight, _requestedFps);
            _texture.Play();
            _measuredFps = 0;
            _framesThisSecond = 0;
            _secondStart = Time.realtimeSinceStartupAsDouble;
            _status = _texture.isPlaying ? DeviceName : "摄像头打不开：" + DeviceName;
        }

        void StopDevice()
        {
            if (_texture != null)
            {
                _texture.Stop();
                Destroy(_texture);
                _texture = null;
            }

            _measuredFps = 0;
        }

        static int FindHeadsetCamera(WebCamDevice[] devices)
        {
            for (int i = 0; i < devices.Length; i++)
            {
                foreach (string keyword in HeadsetKeywords)
                {
                    if (devices[i].name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        static void ApplyArgument(string name, ref int value)
        {
            if (RecordingLocations.TryGetIntArgument(name, out int parsed) && parsed >= 0)
            {
                value = parsed;
            }
        }
    }
}
