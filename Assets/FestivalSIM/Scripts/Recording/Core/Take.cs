using System;
using System.Collections.Generic;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 内存里的一段录制：元数据、帧表、手部表、视频索引表、事件和声音
    /// 录制中由主线程追加，停止后整个交给后台线程写盘，之后主线程不再碰它
    /// </summary>
    public sealed class Take
    {
        readonly List<TakeEvent> _events = new List<TakeEvent>();

        /// <param name="hands">没有手部数据时为 null</param>
        /// <param name="video">没有摄像头画面时为 null</param>
        /// <param name="audio">没有麦克风时为 null</param>
        public Take(TakeMeta meta, FrameTable frames, FrameTable hands, FrameTable video, TakeAudio audio)
        {
            Meta = meta ?? throw new ArgumentNullException(nameof(meta));
            Frames = frames ?? throw new ArgumentNullException(nameof(frames));
            Hands = hands;
            Video = video;
            Audio = audio;
        }

        public TakeMeta Meta { get; }

        public FrameTable Frames { get; }

        public FrameTable Hands { get; }

        public FrameTable Video { get; }

        public TakeAudio Audio { get; }

        public IReadOnlyList<TakeEvent> Events => _events;

        public void AddEvent(double time, TakeEventKind kind, string value)
        {
            _events.Add(new TakeEvent(time, kind, value));
        }
    }
}
