using System;
using System.Collections.Generic;
using System.IO;
using FestivalSIM.Recording.Core;
using NUnit.Framework;

namespace FestivalSIM.Tests.EditMode
{
    public class TakeSummaryTests
    {
        const double Tolerance = 1e-9;

        [Test]
        public void TimingTrackingAudioAndVideo_MatchHandCalculation()
        {
            double[] deltaTimes = { 0.010, 0.011, 0.012, 0.013, 0.030, 0.011, 0.011, 0.011, 0.011, 0.011 };
            double[] leftTracked = { 1, 1, 0, 1, double.NaN, 1, 1, 1, 1, 1 };
            List<ColumnSpec> columns = new List<ColumnSpec>(FrameColumns.FixedFrameColumns)
            {
                new ColumnSpec("hmd.isTracked", ColumnValueType.Float),
                new ColumnSpec("left.isTracked", ColumnValueType.Float),
            };
            FrameTable frames = new FrameTable(columns);
            double time = 0;
            for (int i = 0; i < deltaTimes.Length; i++)
            {
                time = i == 0 ? 0 : time + deltaTimes[i];
                Span<double> row = frames.AppendRow();
                row[0] = time;
                row[1] = i;
                row[2] = deltaTimes[i];
                row[3] = i == deltaTimes.Length - 1 ? 0 : 1;
                row[4] = Math.Round(time * 1000) + (i >= 6 ? 200 : 0);
                row[5] = 0.1 * (i + 1);
                row[6] = 1;
                row[7] = leftTracked[i];
            }

            FrameTable video = new FrameTable(FrameColumns.VideoColumns);
            for (int i = 0; i < 5; i++)
            {
                Span<double> row = video.AppendRow();
                row[0] = i * 0.02;
                row[1] = i * 2;
                row[2] = i + 1;
            }

            TakeMeta meta = new TakeMeta();
            meta.Set(TakeMetaKeys.Label, "wave");
            meta.SetNumber(TakeMetaKeys.RefreshRate, 90);
            meta.SetInteger(TakeMetaKeys.VideoDropped, 1);
            TakeAudio audio = new TakeAudio(1000, 1);
            audio.AppendSilence(121);
            Take take = new Take(meta, frames, null, video, audio);
            take.AddEvent(0, TakeEventKind.Start, "wave");
            take.AddEvent(0.02, TakeEventKind.Repetition, "1");
            take.AddEvent(0.05, TakeEventKind.Repetition, "2");
            take.AddEvent(0.09, TakeEventKind.Repetition, "3");
            take.AddEvent(0.121, TakeEventKind.Stop, "manual");

            TakeSummary summary = TakeSummary.FromTake(take, "20261203-143005_wave_001", 2 * 1024 * 1024);

            Assert.That(summary.Label, Is.EqualTo("wave"));
            Assert.That(summary.FrameCount, Is.EqualTo(10));
            Assert.That(summary.RepetitionCount, Is.EqualTo(3));
            Assert.That(summary.DurationSeconds, Is.EqualTo(0.121).Within(Tolerance));
            Assert.That(summary.RefreshRate, Is.EqualTo(90));
            Assert.That(summary.DeltaTimeP50Ms, Is.EqualTo(11).Within(Tolerance));
            Assert.That(summary.DeltaTimeP95Ms, Is.EqualTo(22.35).Within(Tolerance));
            Assert.That(summary.DeltaTimeP99Ms, Is.EqualTo(28.47).Within(Tolerance));
            Assert.That(summary.DeltaTimeMaxMs, Is.EqualTo(30).Within(Tolerance));
            Assert.That(summary.DroppedFrameRatio, Is.EqualTo(0.1).Within(Tolerance));
            Assert.That(summary.HmdTrackingLossRatio, Is.EqualTo(0).Within(Tolerance));
            Assert.That(summary.LeftTrackingLossRatio, Is.EqualTo(0.2).Within(Tolerance));
            Assert.That(double.IsNaN(summary.RightTrackingLossRatio), Is.True);
            Assert.That(summary.UnfocusedRatio, Is.EqualTo(0.1).Within(Tolerance));
            Assert.That(summary.HasAudio, Is.True);
            Assert.That(summary.MicRmsP50, Is.EqualTo(0.55).Within(Tolerance));
            Assert.That(summary.MicRmsP95, Is.EqualTo(0.955).Within(Tolerance));
            Assert.That(summary.MicRmsMax, Is.EqualTo(1.0).Within(Tolerance));
            Assert.That(summary.MicJumpCount, Is.EqualTo(1));
            Assert.That(summary.HasVideo, Is.True);
            Assert.That(summary.VideoImageCount, Is.EqualTo(5));
            Assert.That(summary.VideoFps, Is.EqualTo(5 / 0.121).Within(1e-6));
            Assert.That(summary.VideoDroppedCount, Is.EqualTo(1));
            Assert.That(summary.VideoDropRatio, Is.EqualTo(1.0 / 6).Within(Tolerance));
            Assert.That(summary.HasHands, Is.False);
            Assert.That(double.IsNaN(summary.LeftWristDistanceSpread), Is.True);
            Assert.That(summary.FolderBytes, Is.EqualTo(2 * 1024 * 1024));
        }

        [Test]
        public void WristToControllerSpread_SkipsNaNAndMatchesHandCalculation()
        {
            List<ColumnSpec> frameColumns = new List<ColumnSpec>(FrameColumns.FixedFrameColumns)
            {
                new ColumnSpec("left.devicePosition.x", ColumnValueType.Float),
                new ColumnSpec("left.devicePosition.y", ColumnValueType.Float),
                new ColumnSpec("left.devicePosition.z", ColumnValueType.Float),
            };
            FrameTable frames = new FrameTable(frameColumns);
            FrameTable hands = new FrameTable(FrameColumns.BuildHandColumns(new[] { "Wrist" }));
            int leftTracked = hands.IndexOf("left.tracked");
            int wristX = hands.IndexOf("left.wrist.px");
            int wristY = hands.IndexOf("left.wrist.py");
            int wristZ = hands.IndexOf("left.wrist.pz");
            int wristTracked = hands.IndexOf("left.wrist.tracked");
            int rightTracked = hands.IndexOf("right.tracked");
            for (int i = 0; i < 12; i++)
            {
                Span<double> frame = frames.AppendRow();
                frame[0] = i / 90.0;
                frame[1] = i;
                frame[2] = 1 / 90.0;
                frame[6] = i == 5 ? double.NaN : 0;
                frame[7] = 0;
                frame[8] = 0;

                Span<double> hand = hands.AppendRow();
                hand[0] = i / 90.0;
                hand[1] = i;
                hand[leftTracked] = i < 9 ? 1 : 0;
                hand[wristX] = 0.10 + 0.01 * i;
                hand[wristY] = 0;
                hand[wristZ] = 0;
                hand[wristTracked] = 1;
                hand[rightTracked] = 0;
            }

            Take take = new Take(new TakeMeta(), frames, hands, null, null);

            TakeSummary summary = TakeSummary.FromTake(take, "hands", -1);

            Assert.That(summary.HasHands, Is.True);
            Assert.That(summary.LeftHandTrackedRatio, Is.EqualTo(0.75).Within(Tolerance));
            Assert.That(summary.RightHandTrackedRatio, Is.EqualTo(0).Within(Tolerance));
            Assert.That(summary.LeftWristDistanceSpread, Is.EqualTo(0.100).Within(Tolerance));
            Assert.That(double.IsNaN(summary.RightWristDistanceSpread), Is.True);
        }

        [Test]
        public void WithoutRefreshRateOrAudio_UsesMedianIntervalAndLeavesAudioEmpty()
        {
            double[] deltaTimes = { 0.011, 0.011, 0.020, 0.011, 0.011 };
            FrameTable frames = new FrameTable(FrameColumns.FixedFrameColumns);
            double time = 0;
            for (int i = 0; i < deltaTimes.Length; i++)
            {
                time += deltaTimes[i];
                Span<double> row = frames.AppendRow();
                row[0] = time;
                row[1] = i;
                row[2] = deltaTimes[i];
                row[3] = 1;
            }

            TakeSummary summary = TakeSummary.FromTake(new Take(new TakeMeta(), frames, null, null, null), "plain", -1);

            Assert.That(double.IsNaN(summary.RefreshRate), Is.True);
            Assert.That(summary.FrameIntervalSeconds, Is.EqualTo(0.011).Within(Tolerance));
            Assert.That(summary.DroppedFrameRatio, Is.EqualTo(0.2).Within(Tolerance));
            Assert.That(summary.HasAudio, Is.False);
            Assert.That(double.IsNaN(summary.MicRmsP50), Is.True);
            Assert.That(double.IsNaN(summary.HmdTrackingLossRatio), Is.True);
            Assert.That(summary.UnfocusedRatio, Is.EqualTo(0).Within(Tolerance));
            Assert.That(summary.HasVideo, Is.False);
        }

        [Test]
        public void Percentile_InterpolatesAndSkipsNaN()
        {
            double[] values = { 3, 1, double.NaN, 2 };

            Assert.That(TakeSummary.Percentile(values, 0.5), Is.EqualTo(2).Within(Tolerance));
            Assert.That(TakeSummary.Percentile(values, 0.25), Is.EqualTo(1.5).Within(Tolerance));
            Assert.That(TakeSummary.Percentile(values, 0), Is.EqualTo(1).Within(Tolerance));
            Assert.That(TakeSummary.Percentile(values, 1), Is.EqualTo(3).Within(Tolerance));
            Assert.That(double.IsNaN(TakeSummary.Percentile(new[] { double.NaN }, 0.5)), Is.True);
            Assert.That(double.IsNaN(TakeSummary.Percentile(new double[0], 0.5)), Is.True);
        }

        [Test]
        public void Table_HasOneValuePerColumn()
        {
            FrameTable frames = new FrameTable(FrameColumns.FixedFrameColumns);
            TakeSummary summary = TakeSummary.FromTake(new Take(new TakeMeta(), frames, null, null, null), "empty", -1);
            StringWriter writer = new StringWriter();

            TakeSummary.WriteTable(writer, new[] { summary });
            List<string[]> records = CsvFormat.ParseText(writer.ToString());

            Assert.That(summary.ToRow().Length, Is.EqualTo(TakeSummary.ColumnNames.Count));
            Assert.That(records.Count, Is.EqualTo(2));
            Assert.That(records[0], Is.EqualTo(TakeSummary.ColumnNames));
            Assert.That(records[1][0], Is.EqualTo("empty"));
            Assert.That(summary.DurationSeconds, Is.EqualTo(0));
        }
    }
}
