namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 录制状态的只读快照，给显示组件和自检读
    /// Version 在状态变化时加一，显示组件据此只在变化时刷新文字
    /// </summary>
    public readonly struct RecorderStatus
    {
        public RecorderStatus(
            RecorderState state,
            LabelEntry label,
            string takeName,
            double takeStartTime,
            int repetitionCount,
            int completedTakes,
            string notice,
            double maxDurationSeconds,
            int version)
        {
            State = state;
            Label = label;
            TakeName = takeName;
            TakeStartTime = takeStartTime;
            RepetitionCount = repetitionCount;
            CompletedTakes = completedTakes;
            Notice = notice;
            MaxDurationSeconds = maxDurationSeconds;
            Version = version;
        }

        public RecorderState State { get; }

        public LabelEntry Label { get; }

        /// <summary>
        /// 录制中是这一段的文件夹名，空闲时是上一段的，还没录过时为 null
        /// </summary>
        public string TakeName { get; }

        public double TakeStartTime { get; }

        public int RepetitionCount { get; }

        public int CompletedTakes { get; }

        /// <summary>
        /// 给操作员看的最近一条提示（中文），例如为什么没能开始
        /// </summary>
        public string Notice { get; }

        public double MaxDurationSeconds { get; }

        public int Version { get; }

        public bool IsRecording => State == RecorderState.Recording;

        /// <summary>
        /// 这一段录了多少秒；空闲时为 0
        /// </summary>
        public double Elapsed(double now)
        {
            return IsRecording ? now - TakeStartTime : 0;
        }
    }
}
