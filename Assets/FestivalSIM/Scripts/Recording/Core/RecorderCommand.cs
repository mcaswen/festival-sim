namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// RecorderSession 对一次按键或一次检查的答复：要做什么，以及做这件事需要的信息
    /// 运行时照它做事，不自己判断规则；拒绝的原因在 RecorderStatus.Notice 里
    /// </summary>
    public readonly struct RecorderCommand
    {
        public RecorderCommand(RecorderCommandKind kind, StopReason stopReason, string takeName, LabelEntry label, int repetition, double time)
        {
            Kind = kind;
            StopReason = stopReason;
            TakeName = takeName;
            Label = label;
            Repetition = repetition;
            Time = time;
        }

        public RecorderCommandKind Kind { get; }

        /// <summary>
        /// 只在 StopTake 时有意义
        /// </summary>
        public StopReason StopReason { get; }

        /// <summary>
        /// StartTake、StopTake 时是这一段的文件夹名
        /// </summary>
        public string TakeName { get; }

        public LabelEntry Label { get; }

        /// <summary>
        /// RepetitionMarked 时是这一段里的第几次重复，从 1 起
        /// </summary>
        public int Repetition { get; }

        /// <summary>
        /// 开始、停止或标记的时刻，与传进来的时刻同一时间轴（秒）
        /// </summary>
        public double Time { get; }

        public static RecorderCommand None => new RecorderCommand(RecorderCommandKind.None, StopReason.Manual, null, default, 0, 0);
    }
}
