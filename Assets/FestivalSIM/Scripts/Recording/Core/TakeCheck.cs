using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 一段录制在现场合不合格：头显摄像头或手部关节至少一样可用，整段窗口有焦点
    /// 只有其中一样可用时合格，但在 Notes 里提醒少了哪一样；掉帧、头显丢追踪、麦克风电平只放进 Details
    /// </summary>
    public sealed class TakeCheck
    {
        /// <summary>
        /// 摄像头每秒至少存下这么多张才算可用
        /// </summary>
        public const double MinimumVideoFps = 15;

        /// <summary>
        /// 一只手的关节追踪比例不低于这个值才算可用
        /// </summary>
        public const double MinimumHandTrackedRatio = 0.5;

        readonly ReadOnlyCollection<string> _problems;
        readonly ReadOnlyCollection<string> _notes;

        TakeCheck(List<string> problems, List<string> notes, string details)
        {
            _problems = problems.AsReadOnly();
            _notes = notes.AsReadOnly();
            Details = details;
        }

        public bool Passed => _problems.Count == 0;

        /// <summary>
        /// 不合格的原因（中文），合格时为空
        /// </summary>
        public IReadOnlyList<string> Problems => _problems;

        /// <summary>
        /// 不影响合格的提醒（中文），例如只有摄像头画面、没有手部关节
        /// </summary>
        public IReadOnlyList<string> Notes => _notes;

        /// <summary>
        /// 一行数字：掉帧、头显丢追踪、摄像头、手部关节、麦克风
        /// </summary>
        public string Details { get; }

        public static TakeCheck Evaluate(TakeSummary summary)
        {
            if (summary == null)
            {
                throw new ArgumentNullException(nameof(summary));
            }

            List<string> problems = new List<string>();
            List<string> notes = new List<string>();
            bool cameraUsable = summary.HasVideo && summary.VideoFps >= MinimumVideoFps;
            double bestHand = Max(summary.LeftHandTrackedRatio, summary.RightHandTrackedRatio);
            bool handsUsable = bestHand >= MinimumHandTrackedRatio;
            if (!cameraUsable && !handsUsable)
            {
                problems.Add("摄像头和手部关节都不可用（" + DescribeCamera(summary) + "；" + DescribeHands(summary) + "）");
            }
            else if (!handsUsable)
            {
                notes.Add("只有摄像头画面，没有可用的手部关节");
            }
            else if (!cameraUsable)
            {
                notes.Add("只有手部关节，没有可用的摄像头画面");
            }

            if (summary.UnfocusedRatio > 0)
            {
                problems.Add("录制中窗口失去过焦点，按键可能没起作用");
            }

            return new TakeCheck(problems, notes, BuildDetails(summary));
        }

        static string BuildDetails(TakeSummary summary)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append("掉帧 ").Append(Percent(summary.DroppedFrameRatio));
            builder.Append("　头显丢追踪 ").Append(Percent(summary.HmdTrackingLossRatio));
            builder.Append("　").Append(DescribeCamera(summary));
            if (summary.HasVideo)
            {
                builder.Append("、丢 ").Append(Percent(summary.VideoDropRatio));
            }

            builder.Append("　").Append(DescribeHands(summary));
            builder.Append("　麦克风");
            if (summary.HasAudio)
            {
                builder.Append("最大电平 ").Append(Number(summary.MicRmsMax, "0.000"));
            }
            else
            {
                builder.Append("没有");
            }

            return builder.ToString();
        }

        static string DescribeCamera(TakeSummary summary)
        {
            return summary.HasVideo ? "摄像头每秒 " + Number(summary.VideoFps, "0.0") + " 张" : "摄像头没有画面";
        }

        static string DescribeHands(TakeSummary summary)
        {
            if (!summary.HasHands)
            {
                return "手部关节没有";
            }

            return "手部关节追踪 左 " + Percent(summary.LeftHandTrackedRatio) + " 右 " + Percent(summary.RightHandTrackedRatio);
        }

        static double Max(double a, double b)
        {
            if (double.IsNaN(a))
            {
                return b;
            }

            if (double.IsNaN(b))
            {
                return a;
            }

            return Math.Max(a, b);
        }

        static string Percent(double ratio)
        {
            return double.IsNaN(ratio) ? "—" : (ratio * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";
        }

        static string Number(double value, string format)
        {
            return double.IsNaN(value) ? "—" : value.ToString(format, CultureInfo.InvariantCulture);
        }
    }
}
