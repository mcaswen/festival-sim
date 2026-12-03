using System;
using FestivalSIM.Recording.Core;
using NUnit.Framework;

namespace FestivalSIM.Tests.EditMode
{
    public class TakeCheckTests
    {
        const int Frames = 10;
        const double FrameInterval = 0.1;

        [Test]
        public void CameraFastEnough_PassesWithoutHands()
        {
            TakeCheck check = TakeCheck.Evaluate(Summarize(BuildTake(20, double.NaN, 0)));

            Assert.That(check.Passed, Is.True, string.Join("；", check.Problems));
            Assert.That(check.Notes.Count, Is.EqualTo(1));
            StringAssert.Contains("没有可用的手部关节", check.Notes[0]);
            StringAssert.Contains("掉帧", check.Details);
            StringAssert.Contains("摄像头每秒", check.Details);
        }

        [Test]
        public void HandsTrackedEnough_PassesWithoutCamera()
        {
            TakeCheck check = TakeCheck.Evaluate(Summarize(BuildTake(-1, 0.6, 0)));

            Assert.That(check.Passed, Is.True, string.Join("；", check.Problems));
            StringAssert.Contains("没有可用的摄像头画面", check.Notes[0]);
        }

        [Test]
        public void CameraAndHandsBoth_PassWithoutNotes()
        {
            TakeCheck check = TakeCheck.Evaluate(Summarize(BuildTake(20, 0.6, 0)));

            Assert.That(check.Passed, Is.True, string.Join("；", check.Problems));
            Assert.That(check.Notes.Count, Is.EqualTo(0));
        }

        [Test]
        public void SlowCameraAndFewHands_Fails()
        {
            TakeCheck check = TakeCheck.Evaluate(Summarize(BuildTake(10, 0.3, 0)));

            Assert.That(check.Passed, Is.False);
            Assert.That(check.Problems.Count, Is.EqualTo(1));
            StringAssert.Contains("摄像头和手部关节都不可用", check.Problems[0]);
        }

        [Test]
        public void LostFocus_FailsEvenWithCamera()
        {
            TakeCheck check = TakeCheck.Evaluate(Summarize(BuildTake(20, double.NaN, 1)));

            Assert.That(check.Passed, Is.False);
            StringAssert.Contains("焦点", check.Problems[0]);
        }

        static TakeSummary Summarize(Take take)
        {
            return TakeSummary.FromTake(take, "check", -1);
        }

        /// <summary>
        /// 10 帧、时长 0.9 秒的一段；videoImages 为负时没有摄像头，handTracked 为 NaN 时没有手部表
        /// </summary>
        static Take BuildTake(int videoImages, double handTracked, int unfocusedFrames)
        {
            FrameTable frames = new FrameTable(FrameColumns.FixedFrameColumns);
            for (int i = 0; i < Frames; i++)
            {
                Span<double> row = frames.AppendRow();
                row[0] = i * FrameInterval;
                row[1] = i;
                row[2] = FrameInterval;
                row[3] = i < unfocusedFrames ? 0 : 1;
            }

            FrameTable video = null;
            if (videoImages >= 0)
            {
                video = new FrameTable(FrameColumns.VideoColumns);
                for (int i = 0; i < videoImages; i++)
                {
                    Span<double> row = video.AppendRow();
                    row[0] = i * 0.9 / Math.Max(1, videoImages);
                    row[1] = i;
                    row[2] = i + 1;
                }
            }

            FrameTable hands = null;
            if (!double.IsNaN(handTracked))
            {
                hands = new FrameTable(FrameColumns.BuildHandColumns(new[] { "Wrist" }));
                int left = hands.IndexOf("left.tracked");
                int right = hands.IndexOf("right.tracked");
                for (int i = 0; i < Frames; i++)
                {
                    Span<double> row = hands.AppendRow();
                    row[0] = i * FrameInterval;
                    row[1] = i;
                    row[left] = i < handTracked * Frames ? 1 : 0;
                    row[right] = 0;
                }
            }

            return new Take(new TakeMeta(), frames, hands, video, null);
        }
    }
}
