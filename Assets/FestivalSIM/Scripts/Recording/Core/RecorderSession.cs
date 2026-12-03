using System;
using System.Collections.Generic;
using System.Globalization;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 录制的状态机：空闲与录制中、开始的前提、只能在空闲时做的事、单段时长上限、文件夹命名
    /// 运行时把按键、时刻和设备齐不齐交进来，照返回的 RecorderCommand 做事
    /// </summary>
    public sealed class RecorderSession
    {
        public const double DefaultMaxDurationSeconds = 180;

        readonly LabelTable _labels;
        readonly double _maxDurationSeconds;
        readonly bool _requireDevices;
        readonly Dictionary<string, int> _sequenceByLabel = new Dictionary<string, int>(StringComparer.Ordinal);

        RecorderState _state = RecorderState.Idle;
        LabelEntry _label;
        string _takeName;
        double _takeStartTime;
        int _repetitionCount;
        int _completedTakes;
        string _notice;
        int _version;

        /// <param name="requireDevices">为 true 时，头显和两只手柄都在才能开始；自检时为 false</param>
        public RecorderSession(LabelTable labels, double maxDurationSeconds, bool requireDevices)
        {
            _labels = labels ?? throw new ArgumentNullException(nameof(labels));
            if (maxDurationSeconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxDurationSeconds), maxDurationSeconds, "时长上限要大于 0");
            }

            _maxDurationSeconds = maxDurationSeconds;
            _requireDevices = requireDevices;
            _label = labels.Entries[0];
            _notice = "空闲：选好标签后按 R 开始录制";
        }

        public LabelTable Labels => _labels;

        public RecorderStatus Status => new RecorderStatus(
            _state,
            _label,
            _takeName,
            _takeStartTime,
            _repetitionCount,
            _completedTakes,
            _notice,
            _maxDurationSeconds,
            _version);

        /// <summary>
        /// R 键：空闲时开始，录制中停止
        /// </summary>
        /// <param name="now">与帧表同一时间轴的秒数</param>
        /// <param name="localTime">本地时间，只用于文件夹名</param>
        public RecorderCommand PressRecord(double now, DateTime localTime, bool hasHmd, bool hasLeftController, bool hasRightController)
        {
            if (_state == RecorderState.Recording)
            {
                return StopTake(StopReason.Manual, now);
            }

            if (_requireDevices)
            {
                string missing = DescribeMissing(hasHmd, hasLeftController, hasRightController);
                if (missing != null)
                {
                    return Reject("开始不了：没找到" + missing + "，看看 SteamVR 里这些设备是不是都亮着");
                }
            }

            int sequence = NextSequence(_label.Name);
            _takeName = FormatTakeName(localTime, _label.Name, sequence);
            _state = RecorderState.Recording;
            _takeStartTime = now;
            _repetitionCount = 0;
            Changed("正在录：" + DescribeLabel(_label) + "，第 " + sequence + " 段");
            return new RecorderCommand(RecorderCommandKind.StartTake, StopReason.Manual, _takeName, _label, 0, now);
        }

        /// <summary>
        /// 标签键 1～9、0：只在空闲时能换
        /// </summary>
        public RecorderCommand PressLabel(string key)
        {
            if (_state == RecorderState.Recording)
            {
                return Reject("录制中不能换标签，先按 R 停止");
            }

            if (!_labels.TryFindByKey(key, out LabelEntry entry))
            {
                return Reject("按键 " + key + " 没有对应的标签");
            }

            _label = entry;
            Changed("已选标签：" + DescribeLabel(entry));
            return new RecorderCommand(RecorderCommandKind.LabelSelected, StopReason.Manual, null, entry, 0, 0);
        }

        /// <summary>
        /// 空格：录制中标记一次重复
        /// </summary>
        public RecorderCommand PressRepetition(double now)
        {
            if (_state != RecorderState.Recording)
            {
                return Reject("没在录制，空格不起作用");
            }

            _repetitionCount++;
            Changed("正在录：" + DescribeLabel(_label) + "，已标记 " + _repetitionCount + " 次重复");
            return new RecorderCommand(RecorderCommandKind.RepetitionMarked, StopReason.Manual, _takeName, _label, _repetitionCount, now);
        }

        /// <summary>
        /// M 键：换下一个麦克风；录制中换会改变采样率，所以只在空闲时能换
        /// </summary>
        public RecorderCommand PressNextMicrophone()
        {
            if (_state == RecorderState.Recording)
            {
                return Reject("录制中不能换麦克风，先按 R 停止");
            }

            return new RecorderCommand(RecorderCommandKind.SwitchMicrophone, StopReason.Manual, null, _label, 0, 0);
        }

        /// <summary>
        /// C 键：换下一个摄像头，只在空闲时能换
        /// </summary>
        public RecorderCommand PressNextCamera()
        {
            if (_state == RecorderState.Recording)
            {
                return Reject("录制中不能换摄像头，先按 R 停止");
            }

            return new RecorderCommand(RecorderCommandKind.SwitchCamera, StopReason.Manual, null, _label, 0, 0);
        }

        /// <summary>
        /// 每帧调用：录制到时长上限时自动停止
        /// </summary>
        public RecorderCommand Tick(double now)
        {
            if (_state == RecorderState.Recording && now - _takeStartTime >= _maxDurationSeconds)
            {
                return StopTake(StopReason.MaxDuration, now);
            }

            return RecorderCommand.None;
        }

        /// <summary>
        /// 交互配置变了、程序退出或自检结束时结束这一段；空闲时什么也不做
        /// </summary>
        public RecorderCommand ForceStop(StopReason reason, double now)
        {
            if (_state != RecorderState.Recording)
            {
                return RecorderCommand.None;
            }

            return StopTake(reason, now);
        }

        /// <summary>
        /// 文件夹名：开始时间、标签名和三位序号，例如 20261203-143005_wave_002
        /// </summary>
        public static string FormatTakeName(DateTime localTime, string labelName, int sequence)
        {
            return localTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
                + "_" + labelName
                + "_" + sequence.ToString("000", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 结束原因在 events.csv 和 meta.csv 里的写法
        /// </summary>
        public static string StopReasonName(StopReason reason)
        {
            switch (reason)
            {
                case StopReason.Manual:
                    return "manual";
                case StopReason.MaxDuration:
                    return "max_duration";
                case StopReason.LayoutChanged:
                    return "layout_changed";
                case StopReason.Quit:
                    return "quit";
                case StopReason.SelfTest:
                    return "self_test";
                default:
                    throw new ArgumentOutOfRangeException(nameof(reason), reason, "未知的结束原因");
            }
        }

        public static string DescribeLabel(LabelEntry label)
        {
            if (string.IsNullOrEmpty(label.Description))
            {
                return label.Key + " " + label.Name;
            }

            return label.Key + " " + label.Name + "（" + label.Description + "）";
        }

        RecorderCommand StopTake(StopReason reason, double now)
        {
            int repetitions = _repetitionCount;
            _state = RecorderState.Idle;
            _completedTakes++;
            Changed(DescribeStop(reason) + "：" + _takeName);
            return new RecorderCommand(RecorderCommandKind.StopTake, reason, _takeName, _label, repetitions, now);
        }

        string DescribeStop(StopReason reason)
        {
            switch (reason)
            {
                case StopReason.MaxDuration:
                    return "已到单段上限 " + _maxDurationSeconds.ToString("0", CultureInfo.InvariantCulture) + " 秒，自动停止";
                case StopReason.LayoutChanged:
                    return "手柄配置变了，这一段自动结束";
                case StopReason.Quit:
                    return "程序退出，这一段结束";
                case StopReason.SelfTest:
                    return "自检录制结束";
                default:
                    return "已停止";
            }
        }

        RecorderCommand Reject(string notice)
        {
            Changed(notice);
            return new RecorderCommand(RecorderCommandKind.Rejected, StopReason.Manual, null, _label, 0, 0);
        }

        void Changed(string notice)
        {
            _notice = notice;
            _version++;
        }

        int NextSequence(string labelName)
        {
            _sequenceByLabel.TryGetValue(labelName, out int last);
            int next = last + 1;
            _sequenceByLabel[labelName] = next;
            return next;
        }

        static string DescribeMissing(bool hasHmd, bool hasLeftController, bool hasRightController)
        {
            List<string> missing = new List<string>(3);
            if (!hasHmd)
            {
                missing.Add("头显");
            }

            if (!hasLeftController)
            {
                missing.Add("左手柄");
            }

            if (!hasRightController)
            {
                missing.Add("右手柄");
            }

            return missing.Count == 0 ? null : string.Join("、", missing);
        }
    }
}
