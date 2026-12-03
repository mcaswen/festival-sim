namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 一段录制为什么结束，写进 events.csv 的 stop 事件和 meta.csv
    /// </summary>
    public enum StopReason
    {
        Manual,
        MaxDuration,
        LayoutChanged,
        Quit,
        SelfTest,
    }
}
