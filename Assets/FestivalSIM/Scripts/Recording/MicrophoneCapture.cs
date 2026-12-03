using System;
using FestivalSIM.Recording.Core;
using UnityEngine;

namespace FestivalSIM.Recording
{
    /// <summary>
    /// 麦克风：打开循环缓冲、算电平、录制中按块取出新样本放进 TakeAudio
    /// 由 GestureRecorder 每帧调用 Tick，自己不写 Update；没有麦克风或打不开时如实给出状态，照常录别的
    /// </summary>
    public sealed class MicrophoneCapture : MonoBehaviour
    {
        [SerializeField, Tooltip("优先使用的采样率（Hz），设备不支持时取支持范围内最近的值")]
        int _preferredSampleRate = 48000;

        [SerializeField, Tooltip("循环缓冲的长度（秒）")]
        int _bufferSeconds = 2;

        [SerializeField, Tooltip("每次取出的样本数（每声道）")]
        int _blockFrames = 256;

        [SerializeField, Tooltip("电平取最近多少个样本的均方根（每声道）")]
        int _levelWindowFrames = 1024;

        string[] _devices = new string[0];
        int _deviceIndex = -1;
        AudioClip _clip;
        int _sampleRate;
        int _channels;
        float[] _block;
        float[] _levelBuffer;
        RingBufferCursor _cursor;
        TakeAudio _take;
        long _overwritten;
        float _rms = float.NaN;
        string _status = "没有麦克风";

        public bool IsAvailable => _clip != null && Microphone.IsRecording(DeviceName);

        public string DeviceName => _deviceIndex >= 0 ? _devices[_deviceIndex] : null;

        public int SampleRate => _sampleRate;

        public int Channels => _channels;

        /// <summary>
        /// 最近一小段声音的均方根，0 到 1；没有麦克风时为 NaN
        /// </summary>
        public float Rms => _rms;

        public bool HasTake => _take != null;

        /// <summary>
        /// 从这段开始累计收到的样本数（每声道），帧表的 mic.pos；没在录时为 0
        /// </summary>
        public long Position => _take != null ? _cursor.TotalWritten : 0;

        public string Status => _status;

        /// <summary>
        /// 列出麦克风并打开默认的一个：名字带 VIVE 的优先，否则第一个
        /// </summary>
        public void Open()
        {
            _devices = Microphone.devices;
            _deviceIndex = -1;
            for (int i = 0; i < _devices.Length; i++)
            {
                if (_devices[i].IndexOf("VIVE", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _deviceIndex = i;
                    break;
                }
            }

            if (_deviceIndex < 0 && _devices.Length > 0)
            {
                _deviceIndex = 0;
            }

            StartDevice();
        }

        /// <summary>
        /// 换下一个麦克风；只在空闲时调用（录制中换会改变采样率）
        /// </summary>
        public void SelectNext()
        {
            StopDevice();
            _devices = Microphone.devices;
            _deviceIndex = _devices.Length == 0 ? -1 : (_deviceIndex + 1) % _devices.Length;
            StartDevice();
        }

        /// <summary>
        /// 每帧调用：更新电平；录制中把新样本按块取进 TakeAudio
        /// </summary>
        public void Tick(double now)
        {
            if (_clip == null)
            {
                return;
            }

            int position = Microphone.GetPosition(DeviceName);
            UpdateLevel(position);
            if (_take == null)
            {
                return;
            }

            _cursor.Observe(position, now);
            while (_cursor.Pending >= _blockFrames)
            {
                ReadBlock(_blockFrames);
            }
        }

        /// <summary>
        /// 开始一段：从当前写入位置起计数；没有麦克风时返回 null
        /// </summary>
        public TakeAudio BeginTake(double now)
        {
            if (!IsAvailable)
            {
                return null;
            }

            _cursor = new RingBufferCursor(_clip.samples, _sampleRate);
            _cursor.Reset(Microphone.GetPosition(DeviceName), now);
            _overwritten = 0;
            _take = new TakeAudio(_sampleRate, _channels);
            return _take;
        }

        /// <summary>
        /// 结束一段：把剩下不足一块的样本也取完
        /// </summary>
        public void EndTake(double now, TakeMeta meta)
        {
            if (_take == null)
            {
                return;
            }

            if (Microphone.IsRecording(DeviceName))
            {
                _cursor.Observe(Microphone.GetPosition(DeviceName), now);
            }

            while (_cursor.Pending > 0)
            {
                ReadBlock(_blockFrames);
            }

            meta.SetInteger(TakeMetaKeys.MicSamplesOverwritten, _overwritten);
            _take = null;
        }

        public void FillMeta(TakeMeta meta)
        {
            meta.Set(TakeMetaKeys.MicStatus, IsAvailable ? "ok" : _status);
            meta.Set(TakeMetaKeys.MicDevice, DeviceName ?? string.Empty);
            meta.SetInteger(TakeMetaKeys.MicSampleRate, IsAvailable ? _sampleRate : 0);
            meta.SetInteger(TakeMetaKeys.MicChannels, IsAvailable ? _channels : 0);
            meta.Set(TakeMetaKeys.MicAvailable, string.Join(" | ", _devices));
        }

        void OnDisable()
        {
            StopDevice();
        }

        void StartDevice()
        {
            _rms = float.NaN;
            if (_deviceIndex < 0)
            {
                _status = "没有麦克风";
                return;
            }

            string device = DeviceName;
            Microphone.GetDeviceCaps(device, out int minRate, out int maxRate);
            _sampleRate = minRate == 0 && maxRate == 0 ? _preferredSampleRate : Mathf.Clamp(_preferredSampleRate, minRate, maxRate);
            _clip = Microphone.Start(device, true, Mathf.Max(1, _bufferSeconds), _sampleRate);
            if (_clip == null)
            {
                _status = "麦克风打不开：" + device;
                return;
            }

            _sampleRate = _clip.frequency;
            _channels = _clip.channels;
            _block = new float[_blockFrames * _channels];
            _levelBuffer = new float[_levelWindowFrames * _channels];
            _status = device + "，" + _sampleRate + " Hz";
        }

        void StopDevice()
        {
            if (_clip != null)
            {
                Microphone.End(DeviceName);
                Destroy(_clip);
                _clip = null;
            }

            _take = null;
        }

        // 读一块：被覆盖的样本补静音，所以 audio.wav 的下标始终对应累计样本数
        void ReadBlock(int maxFrames)
        {
            int count = _cursor.Read(maxFrames, out int start, out long overwritten);
            if (overwritten > 0)
            {
                _overwritten += overwritten;
                _take.AppendSilence(overwritten * _channels);
            }

            if (count == 0)
            {
                return;
            }

            // GetData 总是读满整块（越过末尾时从头接着读），只用前 count 个
            _clip.GetData(_block, start);
            _take.Append(_block, 0, count * _channels);
        }

        void UpdateLevel(int position)
        {
            int windowStart = position - _levelWindowFrames;
            if (windowStart < 0)
            {
                windowStart += _clip.samples;
            }

            _clip.GetData(_levelBuffer, windowStart);
            double sum = 0;
            for (int i = 0; i < _levelBuffer.Length; i++)
            {
                sum += _levelBuffer[i] * _levelBuffer[i];
            }

            _rms = (float)Math.Sqrt(sum / _levelBuffer.Length);
        }
    }
}
