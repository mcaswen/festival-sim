using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FestivalSIM.Recording.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace FestivalSIM.Recording
{
    /// <summary>
    /// 录制场景的编排：读键盘交给 RecorderSession，照返回的命令开始、停止、标记、换设备
    /// 录制中每帧驱动设备、手部、麦克风和摄像头的采样；停止后交给后台任务写盘，退出程序时等写完
    /// </summary>
    [RequireComponent(typeof(MicrophoneCapture), typeof(HeadsetCameraCapture))]
    public sealed class GestureRecorder : MonoBehaviour
    {
        /// <summary>
        /// 练习模式的命令行开关：不要求头显也能录，给没有头显的电脑演练操作流程
        /// </summary>
        public const string PracticeArgument = "-practice";

        const int QuitSaveTimeoutMilliseconds = 60000;
        const int VideoWaitMilliseconds = 60000;

        static readonly Key[] DigitKeys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0 };
        static readonly Key[] NumpadKeys = { Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5, Key.Numpad6, Key.Numpad7, Key.Numpad8, Key.Numpad9, Key.Numpad0 };
        static readonly string[] LabelKeys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" };

        [SerializeField]
        MicrophoneCapture _microphone;

        [SerializeField]
        HeadsetCameraCapture _camera;

        [SerializeField, Tooltip("触碰和吹气用的目标物，开始录制时位姿写进 meta.csv")]
        Transform _target;

        [SerializeField, Tooltip("单段最长秒数，到了自动停止并保存")]
        float _maxTakeSeconds = (float)RecorderSession.DefaultMaxDurationSeconds;

        readonly XrDeviceSampler _devices = new XrDeviceSampler();
        readonly HandJointSampler _hands = new HandJointSampler();
        readonly List<XRInputSubsystem> _inputSubsystems = new List<XRInputSubsystem>();
        readonly object _saveLock = new object();

        RecorderSession _session;
        LabelTable _labels;
        string _labelsSource;
        string _recordingsDirectory;
        string _recordingsSource;
        bool _requireDevices = true;
        bool _selfTest;
        bool _practice;
        bool _focused = true;

        Take _take;
        string _takeFolder;
        double _takeStartTime;
        int _takeStartFrame;

        int _pendingSaves;
        string _lastSavedFolder;
        string _lastSaveError;
        TakeCheck _lastCheck;
        string _lastCheckTake;
        int _saveVersion;

        public bool IsReady => _session != null;

        /// <summary>
        /// 命令行带了 -practice：不要求头显，录下的每段在 meta.csv 里标成练习
        /// </summary>
        public bool IsPractice => _practice;

        public RecorderStatus Status => _session.Status;

        public LabelTable Labels => _labels;

        public string LabelsSource => _labelsSource;

        public string RecordingsDirectory => _recordingsDirectory;

        public string RecordingsSource => _recordingsSource;

        public MicrophoneCapture MicrophoneCapture => _microphone;

        public HeadsetCameraCapture HeadsetCamera => _camera;

        public bool HandsRunning => _hands.IsRunning;

        public bool Focused => _focused;

        /// <summary>
        /// 正在录的这一段的文件夹，没在录时为 null
        /// </summary>
        public string CurrentTakeFolder => _takeFolder;

        public int PendingSaves
        {
            get
            {
                lock (_saveLock)
                {
                    return _pendingSaves;
                }
            }
        }

        public string LastSavedFolder
        {
            get
            {
                lock (_saveLock)
                {
                    return _lastSavedFolder;
                }
            }
        }

        public string LastSaveError
        {
            get
            {
                lock (_saveLock)
                {
                    return _lastSaveError;
                }
            }
        }

        /// <summary>
        /// 上一段保存成功后的现场检查结果，还没录过时为 null
        /// </summary>
        public TakeCheck LastCheck
        {
            get
            {
                lock (_saveLock)
                {
                    return _lastCheck;
                }
            }
        }

        /// <summary>
        /// LastCheck 对应那一段的文件夹名
        /// </summary>
        public string LastCheckTake
        {
            get
            {
                lock (_saveLock)
                {
                    return _lastCheckTake;
                }
            }
        }

        /// <summary>
        /// 保存状态（正在保存几段、上一段、错误、检查结果）变化时加一，显示组件据此刷新
        /// </summary>
        public int SaveVersion
        {
            get
            {
                lock (_saveLock)
                {
                    return _saveVersion;
                }
            }
        }

        /// <summary>
        /// 自检用：不要求头显就能开始，录下的每段标成自检；要在 Start 之前（Awake 里）调用
        /// </summary>
        public void PrepareForSelfTest()
        {
            _selfTest = true;
            _requireDevices = false;
        }

        /// <summary>
        /// 自检用：开始一段，成功返回 true；规则与按 R 相同
        /// </summary>
        public bool StartTakeForSelfTest()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            Handle(_session.PressRecord(now, DateTime.Now, XrDeviceSampler.HasDevice(0)), now);
            return _take != null;
        }

        public void StopTakeForSelfTest()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            Handle(_session.ForceStop(StopReason.SelfTest, now), now);
        }

        void Start()
        {
            _labels = LoadLabels(out _labelsSource);
            _recordingsDirectory = RecordingLocations.ResolveRecordingsDirectory(out _recordingsSource);
            _practice = RecordingLocations.HasArgument(PracticeArgument);
            if (_practice)
            {
                _requireDevices = false;
            }

            _session = new RecorderSession(_labels, _maxTakeSeconds, _requireDevices);
            _microphone.Open();
            _camera.Open();
            _hands.Refresh();
            Debug.Log("[GestureRecorder] " + (_practice ? "练习模式；" : string.Empty) + "保存位置：" + _recordingsDirectory + "（" + _recordingsSource + "）；标签表：" + _labelsSource
                + "；麦克风：" + _microphone.Status + "；摄像头：" + _camera.Status + "；手部数据：" + _hands.Status);
        }

        void Update()
        {
            if (_session == null)
            {
                return;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            _microphone.Tick(now);
            _camera.Tick(now);
            ReadKeyboard(now);
            if (_take != null)
            {
                RecordFrame(now);
            }

            if (_take != null)
            {
                Handle(_session.Tick(now), now);
            }
        }

        void OnApplicationFocus(bool hasFocus)
        {
            _focused = hasFocus;
            if (_take != null)
            {
                _take.AddEvent(Time.realtimeSinceStartupAsDouble - _takeStartTime, TakeEventKind.FocusChanged, hasFocus ? "1" : "0");
            }
        }

        void OnApplicationQuit()
        {
            if (_session != null && _take != null)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                Handle(_session.ForceStop(StopReason.Quit, now), now);
            }

            // 退出前等后台写完，否则最后一段会丢
            int waited = 0;
            while (PendingSaves > 0 && waited < QuitSaveTimeoutMilliseconds)
            {
                Thread.Sleep(50);
                waited += 50;
            }
        }

        void OnDisable()
        {
            UnsubscribeRecenter();
        }

        void ReadKeyboard(double now)
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.rKey.wasPressedThisFrame)
            {
                Handle(_session.PressRecord(now, DateTime.Now, XrDeviceSampler.HasDevice(0)), now);
            }

            for (int i = 0; i < DigitKeys.Length; i++)
            {
                if (keyboard[DigitKeys[i]].wasPressedThisFrame || keyboard[NumpadKeys[i]].wasPressedThisFrame)
                {
                    Handle(_session.PressLabel(LabelKeys[i]), now);
                }
            }

            if (keyboard.spaceKey.wasPressedThisFrame)
            {
                Handle(_session.PressRepetition(now), now);
            }

            if (keyboard.mKey.wasPressedThisFrame)
            {
                Handle(_session.PressNextMicrophone(), now);
            }

            if (keyboard.cKey.wasPressedThisFrame)
            {
                Handle(_session.PressNextCamera(), now);
            }
        }

        void Handle(RecorderCommand command, double now)
        {
            switch (command.Kind)
            {
                case RecorderCommandKind.StartTake:
                    BeginTake(command, now);
                    break;
                case RecorderCommandKind.StopTake:
                    EndTake(command, now);
                    break;
                case RecorderCommandKind.RepetitionMarked:
                    _take?.AddEvent(command.Time - _takeStartTime, TakeEventKind.Repetition, command.Repetition.ToString(CultureInfo.InvariantCulture));
                    break;
                case RecorderCommandKind.SwitchMicrophone:
                    _microphone.SelectNext();
                    break;
                case RecorderCommandKind.SwitchCamera:
                    _camera.SelectNext();
                    break;
            }
        }

        void BeginTake(RecorderCommand command, double now)
        {
            string folder = Path.Combine(_recordingsDirectory, command.TakeName);
            try
            {
                if (Directory.Exists(folder))
                {
                    throw new IOException("文件夹已存在：" + folder);
                }

                Directory.CreateDirectory(folder);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                // 状态机已进入录制中，立刻结束；没有数据，不保存
                SetSaveResult(null, "建不了录制文件夹：" + exception.Message);
                _session.ForceStop(StopReason.Manual, now);
                return;
            }

            _takeFolder = folder;
            _takeStartTime = command.Time;
            _takeStartFrame = Time.frameCount;

            TakeMeta meta = new TakeMeta();
            meta.Set(TakeMetaKeys.TakeName, command.TakeName);
            meta.Set(TakeMetaKeys.Label, command.Label.Name);
            meta.Set(TakeMetaKeys.LabelDescription, command.Label.Description);
            meta.Set(TakeMetaKeys.LabelTable, _labels.ToCsv());
            meta.Set(TakeMetaKeys.StartedAt, DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture));
            meta.SetFlag(TakeMetaKeys.SelfTest, _selfTest);
            meta.SetFlag(TakeMetaKeys.Practice, _practice);
            RuntimeEnvironmentInfo.Fill(meta);

            List<ColumnSpec> frameColumns = _devices.BeginTake(meta);
            FrameTable hands = _hands.Refresh() ? new FrameTable(_hands.BuildColumns()) : null;
            meta.Set(TakeMetaKeys.HandsStatus, _hands.Status);
            TakeAudio audio = _microphone.BeginTake(now);
            _microphone.FillMeta(meta);
            FrameTable video = _camera.BeginTake(folder);
            _camera.FillMeta(meta);
            if (_target != null)
            {
                meta.Set(TakeMetaKeys.TargetPosition, FormatVector(_target.position.x, _target.position.y, _target.position.z));
                meta.Set(TakeMetaKeys.TargetRotation, FormatVector(_target.rotation.x, _target.rotation.y, _target.rotation.z, _target.rotation.w));
            }

            _take = new Take(meta, new FrameTable(frameColumns), hands, video, audio);
            _take.AddEvent(0, TakeEventKind.Start, command.Label.Name);
            SubscribeRecenter();
        }

        void RecordFrame(double now)
        {
            XrDeviceSampler.Change change = _devices.CheckDevices(out string role);
            if (change != XrDeviceSampler.Change.None)
            {
                RecordDeviceChange(change, role, now);
                if (change == XrDeviceSampler.Change.LayoutChanged)
                {
                    Handle(_session.ForceStop(StopReason.LayoutChanged, now), now);
                    return;
                }
            }

            double time = now - _takeStartTime;
            int frame = Time.frameCount - _takeStartFrame;
            Span<double> row = _take.Frames.AppendRow();
            row[0] = time;
            row[1] = frame;
            row[2] = Time.unscaledDeltaTime;
            row[3] = _focused ? 1 : 0;
            if (_microphone.HasTake)
            {
                row[4] = _microphone.Position;
                row[5] = _microphone.Rms;
            }

            _devices.Sample(row);

            if (_take.Hands != null)
            {
                Span<double> handRow = _take.Hands.AppendRow();
                handRow[0] = time;
                handRow[1] = frame;
                _hands.Sample(handRow);
            }

            if (_take.Video != null)
            {
                _camera.Sample(_take.Video, time, frame, now);
            }
        }

        void RecordDeviceChange(XrDeviceSampler.Change change, string role, double now)
        {
            TakeEventKind kind;
            switch (change)
            {
                case XrDeviceSampler.Change.Disconnected:
                    kind = TakeEventKind.DeviceDisconnected;
                    break;
                case XrDeviceSampler.Change.Reconnected:
                    kind = TakeEventKind.DeviceConnected;
                    break;
                default:
                    kind = TakeEventKind.LayoutChanged;
                    break;
            }

            _take.AddEvent(now - _takeStartTime, kind, role);
        }

        void EndTake(RecorderCommand command, double now)
        {
            if (_take == null)
            {
                return;
            }

            double duration = command.Time - _takeStartTime;
            _take.AddEvent(duration, TakeEventKind.Stop, RecorderSession.StopReasonName(command.StopReason));
            _take.Meta.Set(TakeMetaKeys.StopReason, RecorderSession.StopReasonName(command.StopReason));
            _take.Meta.SetNumber(TakeMetaKeys.Duration, duration);
            _take.Meta.SetInteger(TakeMetaKeys.Repetitions, command.Repetition);
            _microphone.EndTake(now, _take.Meta);
            JpegSequenceWriter writer = _camera.EndTake(out long dropped);
            _devices.EndTake();
            UnsubscribeRecenter();

            Take take = _take;
            string folder = _takeFolder;
            _take = null;
            _takeFolder = null;
            lock (_saveLock)
            {
                _pendingSaves++;
                _saveVersion++;
            }

            Task.Run(() => Save(take, folder, writer, dropped));
        }

        // 在后台线程运行：先等画面写完再补画面计数，再写 meta.csv 等文件，最后算现场检查结果
        void Save(Take take, string folder, JpegSequenceWriter writer, long dropped)
        {
            string error = null;
            TakeCheck check = null;
            try
            {
                if (writer != null)
                {
                    bool finished = writer.Wait(VideoWaitMilliseconds);
                    take.Meta.SetInteger(TakeMetaKeys.VideoWritten, writer.Written);
                    take.Meta.SetInteger(TakeMetaKeys.VideoDropped, dropped);
                    take.Meta.SetInteger(TakeMetaKeys.VideoFailed, writer.Failed + (finished ? 0 : 1));
                }

                TakeWriter.Write(take, folder);
            }
            catch (Exception exception)
            {
                error = Path.GetFileName(folder) + " 保存失败：" + exception.Message;
                Debug.LogException(exception);
            }

            if (error == null)
            {
                check = EvaluateCheck(take, folder);
            }

            lock (_saveLock)
            {
                _pendingSaves--;
                if (check != null)
                {
                    _lastCheck = check;
                    _lastCheckTake = Path.GetFileName(folder);
                }
            }

            SetSaveResult(error == null ? folder : null, error);
        }

        // 检查只是给操作员看的，算不出来也不影响已经存好的文件
        static TakeCheck EvaluateCheck(Take take, string folder)
        {
            try
            {
                return TakeCheck.Evaluate(TakeSummary.FromTake(take, Path.GetFileName(folder), -1));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return null;
            }
        }

        void SetSaveResult(string savedFolder, string error)
        {
            lock (_saveLock)
            {
                if (savedFolder != null)
                {
                    _lastSavedFolder = savedFolder;
                }

                _lastSaveError = error;
                _saveVersion++;
            }
        }

        void SubscribeRecenter()
        {
            UnsubscribeRecenter();
            SubsystemManager.GetSubsystems(_inputSubsystems);
            foreach (XRInputSubsystem subsystem in _inputSubsystems)
            {
                subsystem.trackingOriginUpdated += OnTrackingOriginUpdated;
            }
        }

        void UnsubscribeRecenter()
        {
            foreach (XRInputSubsystem subsystem in _inputSubsystems)
            {
                subsystem.trackingOriginUpdated -= OnTrackingOriginUpdated;
            }

            _inputSubsystems.Clear();
        }

        void OnTrackingOriginUpdated(XRInputSubsystem subsystem)
        {
            _take?.AddEvent(Time.realtimeSinceStartupAsDouble - _takeStartTime, TakeEventKind.Recenter, string.Empty);
        }

        static LabelTable LoadLabels(out string source)
        {
            string path = Path.Combine(RecordingLocations.PackageFolder, LabelTable.FileName);
            try
            {
                LabelTable table = LabelTable.LoadOrDefault(path, out bool fromFile);
                source = fromFile ? LabelTable.FileName : "内置默认表";
                return table;
            }
            catch (Exception exception) when (exception is FormatException || exception is IOException)
            {
                Debug.LogError("[GestureRecorder] " + exception.Message);
                source = "labels.csv 有错，已改用内置默认表：" + exception.Message;
                return LabelTable.CreateDefault();
            }
        }

        static string FormatVector(params float[] components)
        {
            string[] parts = new string[components.Length];
            for (int i = 0; i < components.Length; i++)
            {
                parts[i] = CsvFormat.FormatFloat(components[i]);
            }

            return string.Join(" ", parts);
        }
    }
}
