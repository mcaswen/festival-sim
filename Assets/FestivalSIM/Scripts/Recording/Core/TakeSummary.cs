using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 一段录制的数据概况：帧间隔与掉帧、追踪丢失、窗口焦点、麦克风、画面、手部数据
    /// 统计不了的项（没有这一列、没有数据）为 NaN，写表时留空；位姿统计跳过 NaN
    /// </summary>
    public sealed class TakeSummary
    {
        /// <summary>
        /// 帧间隔超过额定间隔的这个倍数算一次掉帧
        /// </summary>
        public const double DroppedFrameFactor = 1.5;

        /// <summary>
        /// 某帧 mic.pos 的增量折成秒，与这一帧的时间差相差超过这个值算一次跳变
        /// </summary>
        public const double MicJumpToleranceSeconds = 0.05;

        /// <summary>
        /// 手腕到手柄的距离少于这么多个样本时不算跨度
        /// </summary>
        public const int MinimumDistanceSamples = 10;

        static readonly string[] ColumnNameArray =
        {
            "take", "label", "self_test", "practice", "duration_s", "frames", "repetitions", "refresh_hz",
            "dt_p50_ms", "dt_p95_ms", "dt_p99_ms", "dt_max_ms", "dropped_ratio",
            "hmd_loss", "left_loss", "right_loss", "unfocused_ratio",
            "audio", "mic_rms_p50", "mic_rms_p95", "mic_rms_max", "mic_jumps",
            "video", "video_images", "video_fps", "video_dropped", "video_drop_ratio",
            "hands", "left_hand_tracked", "right_hand_tracked", "left_wrist_spread_m", "right_wrist_spread_m",
            "folder_mb",
        };

        TakeSummary()
        {
        }

        public static IReadOnlyList<string> ColumnNames => ColumnNameArray;

        public string TakeName { get; private set; }

        public string Label { get; private set; }

        public bool IsSelfTest { get; private set; }

        /// <summary>
        /// 练习模式录的（没有头显时演练操作流程），不是正式数据
        /// </summary>
        public bool IsPractice { get; private set; }

        public double DurationSeconds { get; private set; }

        public int FrameCount { get; private set; }

        public int RepetitionCount { get; private set; }

        /// <summary>
        /// meta.csv 里记的运行时刷新率（Hz），没有时为 NaN
        /// </summary>
        public double RefreshRate { get; private set; }

        /// <summary>
        /// 判断掉帧用的额定帧间隔（秒）：有刷新率时按刷新率，没有时取 dt 的中位数
        /// </summary>
        public double FrameIntervalSeconds { get; private set; }

        public double DeltaTimeP50Ms { get; private set; }

        public double DeltaTimeP95Ms { get; private set; }

        public double DeltaTimeP99Ms { get; private set; }

        public double DeltaTimeMaxMs { get; private set; }

        public double DroppedFrameRatio { get; private set; }

        /// <summary>
        /// isTracked 小于 0.5 或为 NaN（设备断开）的帧所占比例
        /// </summary>
        public double HmdTrackingLossRatio { get; private set; }

        public double LeftTrackingLossRatio { get; private set; }

        public double RightTrackingLossRatio { get; private set; }

        public double UnfocusedRatio { get; private set; }

        public bool HasAudio { get; private set; }

        public double MicRmsP50 { get; private set; }

        public double MicRmsP95 { get; private set; }

        public double MicRmsMax { get; private set; }

        public int MicJumpCount { get; private set; }

        public bool HasVideo { get; private set; }

        public int VideoImageCount { get; private set; }

        public double VideoFps { get; private set; }

        public long VideoDroppedCount { get; private set; }

        public double VideoDropRatio { get; private set; }

        public bool HasHands { get; private set; }

        public double LeftHandTrackedRatio { get; private set; }

        public double RightHandTrackedRatio { get; private set; }

        /// <summary>
        /// 左手腕关节到左手柄位置的距离，95 分位减 5 分位（米）；几乎不变说明关节是从手柄推出来的
        /// </summary>
        public double LeftWristDistanceSpread { get; private set; }

        public double RightWristDistanceSpread { get; private set; }

        /// <summary>
        /// 录制文件夹占的字节数，调用方不知道时为 -1
        /// </summary>
        public long FolderBytes { get; private set; }

        public static TakeSummary FromTake(Take take, string takeName, long folderBytes)
        {
            if (take == null)
            {
                throw new ArgumentNullException(nameof(take));
            }

            FrameTable frames = take.Frames;
            bool selfTest = take.Meta.TryGetFlag(TakeMetaKeys.SelfTest, out bool flag) && flag;
            bool practice = take.Meta.TryGetFlag(TakeMetaKeys.Practice, out bool practiceFlag) && practiceFlag;
            TakeSummary summary = new TakeSummary
            {
                TakeName = takeName ?? string.Empty,
                Label = take.Meta.GetOrDefault(TakeMetaKeys.Label, string.Empty),
                IsSelfTest = selfTest,
                IsPractice = practice,
                FrameCount = frames.RowCount,
                FolderBytes = folderBytes,
            };

            double[] times = CopyColumn(frames, FrameColumns.Time);
            summary.DurationSeconds = times == null ? double.NaN : (times.Length > 0 ? times[times.Length - 1] : 0);
            summary.RepetitionCount = CountEvents(take, TakeEventKind.Repetition);

            summary.FillFrameTiming(take, frames);
            summary.HmdTrackingLossRatio = LossRatio(frames, FrameColumns.ColumnName(FrameColumns.HmdRole, FrameColumns.IsTrackedControl));
            summary.LeftTrackingLossRatio = LossRatio(frames, FrameColumns.ColumnName(FrameColumns.LeftRole, FrameColumns.IsTrackedControl));
            summary.RightTrackingLossRatio = LossRatio(frames, FrameColumns.ColumnName(FrameColumns.RightRole, FrameColumns.IsTrackedControl));
            summary.UnfocusedRatio = LossRatio(frames, FrameColumns.AppFocused);
            summary.FillAudio(take, times);
            summary.FillVideo(take);
            summary.FillHands(take);
            return summary;
        }

        /// <summary>
        /// 线性插值的分位数，跳过 NaN；没有有效值时返回 NaN
        /// </summary>
        /// <param name="fraction">0 到 1，例如 0.95</param>
        public static double Percentile(IReadOnlyList<double> values, double fraction)
        {
            List<double> finite = new List<double>(values.Count);
            foreach (double value in values)
            {
                if (!double.IsNaN(value))
                {
                    finite.Add(value);
                }
            }

            if (finite.Count == 0)
            {
                return double.NaN;
            }

            finite.Sort();
            double position = Math.Max(0, Math.Min(1, fraction)) * (finite.Count - 1);
            int lower = (int)Math.Floor(position);
            int upper = (int)Math.Ceiling(position);
            return finite[lower] + (finite[upper] - finite[lower]) * (position - lower);
        }

        /// <summary>
        /// 概况表：表头加每段一行，CSV
        /// </summary>
        public static void WriteTable(TextWriter writer, IReadOnlyList<TakeSummary> summaries)
        {
            CsvFormat.WriteRecord(writer, ColumnNameArray);
            foreach (TakeSummary summary in summaries)
            {
                CsvFormat.WriteRecord(writer, summary.ToRow());
            }
        }

        public string[] ToRow()
        {
            return new[]
            {
                TakeName,
                Label,
                Flag(IsSelfTest),
                Flag(IsPractice),
                Number(DurationSeconds, "0.###"),
                FrameCount.ToString(CultureInfo.InvariantCulture),
                RepetitionCount.ToString(CultureInfo.InvariantCulture),
                Number(RefreshRate, "0.##"),
                Number(DeltaTimeP50Ms, "0.##"),
                Number(DeltaTimeP95Ms, "0.##"),
                Number(DeltaTimeP99Ms, "0.##"),
                Number(DeltaTimeMaxMs, "0.##"),
                Number(DroppedFrameRatio, "0.####"),
                Number(HmdTrackingLossRatio, "0.####"),
                Number(LeftTrackingLossRatio, "0.####"),
                Number(RightTrackingLossRatio, "0.####"),
                Number(UnfocusedRatio, "0.####"),
                Flag(HasAudio),
                Number(MicRmsP50, "0.#####"),
                Number(MicRmsP95, "0.#####"),
                Number(MicRmsMax, "0.#####"),
                HasAudio ? MicJumpCount.ToString(CultureInfo.InvariantCulture) : string.Empty,
                Flag(HasVideo),
                HasVideo ? VideoImageCount.ToString(CultureInfo.InvariantCulture) : string.Empty,
                Number(VideoFps, "0.##"),
                HasVideo ? VideoDroppedCount.ToString(CultureInfo.InvariantCulture) : string.Empty,
                Number(VideoDropRatio, "0.####"),
                Flag(HasHands),
                Number(LeftHandTrackedRatio, "0.####"),
                Number(RightHandTrackedRatio, "0.####"),
                Number(LeftWristDistanceSpread, "0.#####"),
                Number(RightWristDistanceSpread, "0.#####"),
                FolderBytes < 0 ? string.Empty : Number(FolderBytes / (1024.0 * 1024.0), "0.#"),
            };
        }

        void FillFrameTiming(Take take, FrameTable frames)
        {
            RefreshRate = take.Meta.TryGetNumber(TakeMetaKeys.RefreshRate, out double rate) && rate > 0 ? rate : double.NaN;

            double[] deltaTimes = CopyColumn(frames, FrameColumns.DeltaTime) ?? new double[0];
            double[] deltaMs = new double[deltaTimes.Length];
            for (int i = 0; i < deltaTimes.Length; i++)
            {
                deltaMs[i] = deltaTimes[i] * 1000.0;
            }

            DeltaTimeP50Ms = Percentile(deltaMs, 0.50);
            DeltaTimeP95Ms = Percentile(deltaMs, 0.95);
            DeltaTimeP99Ms = Percentile(deltaMs, 0.99);
            DeltaTimeMaxMs = Percentile(deltaMs, 1.0);
            FrameIntervalSeconds = double.IsNaN(RefreshRate) ? Percentile(deltaTimes, 0.5) : 1.0 / RefreshRate;

            int counted = 0;
            int dropped = 0;
            foreach (double deltaTime in deltaTimes)
            {
                if (double.IsNaN(deltaTime))
                {
                    continue;
                }

                counted++;
                if (deltaTime > DroppedFrameFactor * FrameIntervalSeconds)
                {
                    dropped++;
                }
            }

            DroppedFrameRatio = counted == 0 ? double.NaN : (double)dropped / counted;
        }

        void FillAudio(Take take, double[] times)
        {
            HasAudio = take.Audio != null;
            MicRmsP50 = double.NaN;
            MicRmsP95 = double.NaN;
            MicRmsMax = double.NaN;
            MicJumpCount = 0;
            if (!HasAudio)
            {
                return;
            }

            double[] rms = CopyColumn(take.Frames, FrameColumns.MicRms);
            if (rms != null)
            {
                MicRmsP50 = Percentile(rms, 0.50);
                MicRmsP95 = Percentile(rms, 0.95);
                MicRmsMax = Percentile(rms, 1.0);
            }

            double[] positions = CopyColumn(take.Frames, FrameColumns.MicPosition);
            if (positions == null || times == null)
            {
                return;
            }

            double sampleRate = take.Audio.SampleRate;
            for (int i = 1; i < positions.Length; i++)
            {
                if (double.IsNaN(positions[i]) || double.IsNaN(positions[i - 1]))
                {
                    continue;
                }

                double advanced = positions[i] - positions[i - 1];
                double elapsed = times[i] - times[i - 1];
                if (advanced < 0 || Math.Abs(advanced / sampleRate - elapsed) > MicJumpToleranceSeconds)
                {
                    MicJumpCount++;
                }
            }
        }

        void FillVideo(Take take)
        {
            HasVideo = take.Video != null;
            VideoImageCount = HasVideo ? take.Video.RowCount : 0;
            VideoFps = double.NaN;
            VideoDroppedCount = 0;
            VideoDropRatio = double.NaN;
            if (!HasVideo)
            {
                return;
            }

            if (DurationSeconds > 0)
            {
                VideoFps = VideoImageCount / DurationSeconds;
            }

            if (take.Meta.TryGetNumber(TakeMetaKeys.VideoDropped, out double dropped) && dropped > 0)
            {
                VideoDroppedCount = (long)dropped;
            }

            long offered = VideoImageCount + VideoDroppedCount;
            VideoDropRatio = offered == 0 ? double.NaN : (double)VideoDroppedCount / offered;
        }

        void FillHands(Take take)
        {
            HasHands = take.Hands != null;
            LeftHandTrackedRatio = double.NaN;
            RightHandTrackedRatio = double.NaN;
            LeftWristDistanceSpread = double.NaN;
            RightWristDistanceSpread = double.NaN;
            if (!HasHands)
            {
                return;
            }

            LeftHandTrackedRatio = TrackedRatio(take.Hands, FrameColumns.LeftRole + "." + FrameColumns.HandTracked);
            RightHandTrackedRatio = TrackedRatio(take.Hands, FrameColumns.RightRole + "." + FrameColumns.HandTracked);

            Dictionary<long, int> frameRows = FrameRowsByNumber(take.Frames);
            LeftWristDistanceSpread = WristDistanceSpread(take, frameRows, FrameColumns.LeftRole);
            RightWristDistanceSpread = WristDistanceSpread(take, frameRows, FrameColumns.RightRole);
        }

        /// <summary>
        /// 手部表与帧表按 frame 列对齐，算同一帧手腕关节到同侧手柄位置的距离
        /// </summary>
        static double WristDistanceSpread(Take take, Dictionary<long, int> frameRows, string side)
        {
            FrameTable hands = take.Hands;
            FrameTable frames = take.Frames;
            int handFrame = hands.IndexOf(FrameColumns.Frame);
            int wristTracked = hands.IndexOf(FrameColumns.HandJointColumn(side, FrameColumns.WristJoint, FrameColumns.HandTracked));
            int[] wrist = Indices(hands, side + "." + FrameColumns.WristJoint + ".", "px", "py", "pz");
            int[] controller = Indices(frames, FrameColumns.ColumnName(side, FrameColumns.DevicePositionControl) + ".", "x", "y", "z");
            if (handFrame < 0 || wristTracked < 0 || wrist == null || controller == null || frameRows == null)
            {
                return double.NaN;
            }

            List<double> distances = new List<double>(hands.RowCount);
            for (int row = 0; row < hands.RowCount; row++)
            {
                if (!(hands.Get(row, wristTracked) >= 0.5))
                {
                    continue;
                }

                double frameNumber = hands.Get(row, handFrame);
                if (double.IsNaN(frameNumber) || !frameRows.TryGetValue((long)frameNumber, out int frameRow))
                {
                    continue;
                }

                double dx = hands.Get(row, wrist[0]) - frames.Get(frameRow, controller[0]);
                double dy = hands.Get(row, wrist[1]) - frames.Get(frameRow, controller[1]);
                double dz = hands.Get(row, wrist[2]) - frames.Get(frameRow, controller[2]);
                double distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (!double.IsNaN(distance))
                {
                    distances.Add(distance);
                }
            }

            if (distances.Count < MinimumDistanceSamples)
            {
                return double.NaN;
            }

            return Percentile(distances, 0.95) - Percentile(distances, 0.05);
        }

        static Dictionary<long, int> FrameRowsByNumber(FrameTable frames)
        {
            int column = frames.IndexOf(FrameColumns.Frame);
            if (column < 0)
            {
                return null;
            }

            Dictionary<long, int> rows = new Dictionary<long, int>(frames.RowCount);
            for (int row = 0; row < frames.RowCount; row++)
            {
                double value = frames.Get(row, column);
                if (!double.IsNaN(value))
                {
                    rows[(long)value] = row;
                }
            }

            return rows;
        }

        static int[] Indices(FrameTable table, string prefix, params string[] suffixes)
        {
            int[] indices = new int[suffixes.Length];
            for (int i = 0; i < suffixes.Length; i++)
            {
                indices[i] = table.IndexOf(prefix + suffixes[i]);
                if (indices[i] < 0)
                {
                    return null;
                }
            }

            return indices;
        }

        /// <summary>
        /// 值不小于 0.5 以外的行（含 NaN）所占比例；没有这一列或没有行时为 NaN
        /// </summary>
        static double LossRatio(FrameTable table, string column)
        {
            double tracked = TrackedRatio(table, column);
            return double.IsNaN(tracked) ? double.NaN : 1.0 - tracked;
        }

        static double TrackedRatio(FrameTable table, string column)
        {
            int index = table.IndexOf(column);
            if (index < 0 || table.RowCount == 0)
            {
                return double.NaN;
            }

            int tracked = 0;
            for (int row = 0; row < table.RowCount; row++)
            {
                if (table.Get(row, index) >= 0.5)
                {
                    tracked++;
                }
            }

            return (double)tracked / table.RowCount;
        }

        static double[] CopyColumn(FrameTable table, string column)
        {
            int index = table.IndexOf(column);
            return index < 0 ? null : table.CopyColumn(index);
        }

        static int CountEvents(Take take, TakeEventKind kind)
        {
            int count = 0;
            foreach (TakeEvent takeEvent in take.Events)
            {
                if (takeEvent.Kind == kind)
                {
                    count++;
                }
            }

            return count;
        }

        static string Number(double value, string format)
        {
            return double.IsNaN(value) ? string.Empty : value.ToString(format, CultureInfo.InvariantCulture);
        }

        static string Flag(bool value)
        {
            return value ? "1" : "0";
        }
    }
}
