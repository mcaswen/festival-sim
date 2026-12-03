using System;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 一段录制里的一条事件：时刻（与帧表同一时间轴，秒）、种类和附带的值
    /// 例如重复标记的值是第几次，设备断开的值是角色名
    /// </summary>
    public readonly struct TakeEvent
    {
        public TakeEvent(double time, TakeEventKind kind, string value)
        {
            Time = time;
            Kind = kind;
            Value = value ?? string.Empty;
        }

        public double Time { get; }

        public TakeEventKind Kind { get; }

        public string Value { get; }

        /// <summary>
        /// 种类在 events.csv 里的写法
        /// </summary>
        public static string KindName(TakeEventKind kind)
        {
            switch (kind)
            {
                case TakeEventKind.Start:
                    return "start";
                case TakeEventKind.Stop:
                    return "stop";
                case TakeEventKind.Repetition:
                    return "repetition";
                case TakeEventKind.DeviceConnected:
                    return "device_connected";
                case TakeEventKind.DeviceDisconnected:
                    return "device_disconnected";
                case TakeEventKind.LayoutChanged:
                    return "layout_changed";
                case TakeEventKind.FocusChanged:
                    return "focus_changed";
                case TakeEventKind.Recenter:
                    return "recenter";
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的事件种类");
            }
        }

        public static bool TryParseKind(string name, out TakeEventKind kind)
        {
            foreach (TakeEventKind candidate in (TakeEventKind[])Enum.GetValues(typeof(TakeEventKind)))
            {
                if (KindName(candidate) == name)
                {
                    kind = candidate;
                    return true;
                }
            }

            kind = TakeEventKind.Start;
            return false;
        }
    }
}
