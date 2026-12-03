namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// RecorderSession 要运行时做的事
    /// </summary>
    public enum RecorderCommandKind
    {
        None,
        StartTake,
        StopTake,
        LabelSelected,
        RepetitionMarked,
        SwitchMicrophone,
        SwitchCamera,
        Rejected,
    }
}
