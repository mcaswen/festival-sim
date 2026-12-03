namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// events.csv 里一条事件的种类
    /// </summary>
    public enum TakeEventKind
    {
        Start,
        Stop,
        Repetition,
        DeviceConnected,
        DeviceDisconnected,
        LayoutChanged,
        FocusChanged,
        Recenter,
    }
}
