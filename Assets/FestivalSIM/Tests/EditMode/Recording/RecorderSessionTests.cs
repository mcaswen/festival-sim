using System;
using FestivalSIM.Recording.Core;
using NUnit.Framework;

namespace FestivalSIM.Tests.EditMode
{
    public class RecorderSessionTests
    {
        static readonly DateTime Clock = new DateTime(2026, 12, 3, 14, 30, 5);

        [Test]
        public void MissingHeadset_RejectsStart()
        {
            RecorderSession session = NewSession(true);

            RecorderCommand command = session.PressRecord(1, Clock, false);

            Assert.That(command.Kind, Is.EqualTo(RecorderCommandKind.Rejected));
            Assert.That(session.Status.State, Is.EqualTo(RecorderState.Idle));
            StringAssert.Contains("头显", session.Status.Notice);
            Assert.That(session.Status.NoticeNeedsAttention, Is.True);
        }

        [Test]
        public void HeadsetAlone_IsEnoughToStart()
        {
            RecorderSession session = NewSession(true);

            RecorderCommand command = session.PressRecord(1, Clock, true);

            Assert.That(command.Kind, Is.EqualTo(RecorderCommandKind.StartTake));
            Assert.That(session.Status.NoticeNeedsAttention, Is.False);
        }

        [Test]
        public void WithoutDeviceRequirement_StartsWithNoDevices()
        {
            RecorderSession session = NewSession(false);

            RecorderCommand command = session.PressRecord(1, Clock, false);

            Assert.That(command.Kind, Is.EqualTo(RecorderCommandKind.StartTake));
            Assert.That(session.Status.IsRecording, Is.True);
        }

        [Test]
        public void Start_NamesFolderByTimeLabelAndSequence()
        {
            RecorderSession session = NewSession(true);

            RecorderCommand command = session.PressRecord(2.5, Clock, true);

            Assert.That(command.Kind, Is.EqualTo(RecorderCommandKind.StartTake));
            Assert.That(command.TakeName, Is.EqualTo("20261203-143005_wave_right_001"));
            Assert.That(command.Time, Is.EqualTo(2.5));
            Assert.That(session.Status.TakeName, Is.EqualTo(command.TakeName));
            Assert.That(session.Status.TakeStartTime, Is.EqualTo(2.5));
        }

        [Test]
        public void TwoTakesInTheSameSecond_GetDifferentNames()
        {
            RecorderSession session = NewSession(true);

            string first = session.PressRecord(0, Clock, true).TakeName;
            session.PressRecord(0.2, Clock, true);
            string second = session.PressRecord(0.4, Clock, true).TakeName;
            session.PressRecord(0.6, Clock, true);
            session.PressLabel("2");
            string third = session.PressRecord(0.8, Clock, true).TakeName;

            Assert.That(first, Is.EqualTo("20261203-143005_wave_right_001"));
            Assert.That(second, Is.EqualTo("20261203-143005_wave_right_002"));
            Assert.That(third, Is.EqualTo("20261203-143005_touch_right_001"));
        }

        [Test]
        public void WhileRecording_LabelMicrophoneAndCameraKeysAreRejected()
        {
            RecorderSession session = NewSession(true);
            session.PressRecord(0, Clock, true);

            Assert.That(session.PressLabel("2").Kind, Is.EqualTo(RecorderCommandKind.Rejected));
            Assert.That(session.Status.Label.Name, Is.EqualTo("wave_right"));
            Assert.That(session.PressNextMicrophone().Kind, Is.EqualTo(RecorderCommandKind.Rejected));
            StringAssert.Contains("麦克风", session.Status.Notice);
            Assert.That(session.PressNextCamera().Kind, Is.EqualTo(RecorderCommandKind.Rejected));
            StringAssert.Contains("摄像头", session.Status.Notice);
            Assert.That(session.Status.IsRecording, Is.True);
        }

        [Test]
        public void WhileIdle_LabelMicrophoneAndCameraKeysWork()
        {
            RecorderSession session = NewSession(true);

            RecorderCommand label = session.PressLabel("3");

            Assert.That(label.Kind, Is.EqualTo(RecorderCommandKind.LabelSelected));
            Assert.That(session.Status.Label.Name, Is.EqualTo("grab_right"));
            Assert.That(session.PressNextMicrophone().Kind, Is.EqualTo(RecorderCommandKind.SwitchMicrophone));
            Assert.That(session.PressNextCamera().Kind, Is.EqualTo(RecorderCommandKind.SwitchCamera));
            Assert.That(session.PressLabel("x").Kind, Is.EqualTo(RecorderCommandKind.Rejected));
            Assert.That(session.Status.Label.Name, Is.EqualTo("grab_right"));
        }

        [Test]
        public void Repetition_OnlyCountsWhileRecording()
        {
            RecorderSession session = NewSession(true);

            Assert.That(session.PressRepetition(0).Kind, Is.EqualTo(RecorderCommandKind.Rejected));
            session.PressRecord(1, Clock, true);
            RecorderCommand first = session.PressRepetition(2);
            RecorderCommand second = session.PressRepetition(3);
            RecorderCommand stop = session.PressRecord(4, Clock, true);

            Assert.That(first.Kind, Is.EqualTo(RecorderCommandKind.RepetitionMarked));
            Assert.That(first.Repetition, Is.EqualTo(1));
            Assert.That(second.Repetition, Is.EqualTo(2));
            Assert.That(second.Time, Is.EqualTo(3));
            Assert.That(stop.Kind, Is.EqualTo(RecorderCommandKind.StopTake));
            Assert.That(stop.StopReason, Is.EqualTo(StopReason.Manual));
            Assert.That(stop.Repetition, Is.EqualTo(2));
            Assert.That(session.Status.CompletedTakes, Is.EqualTo(1));
        }

        [Test]
        public void ReachingMaxDuration_StopsAutomatically()
        {
            RecorderSession session = NewSession(true);
            session.PressRecord(10, Clock, true);

            Assert.That(session.Tick(10 + 179.9).Kind, Is.EqualTo(RecorderCommandKind.None));
            RecorderCommand command = session.Tick(10 + 180);

            Assert.That(command.Kind, Is.EqualTo(RecorderCommandKind.StopTake));
            Assert.That(command.StopReason, Is.EqualTo(StopReason.MaxDuration));
            Assert.That(session.Status.NoticeNeedsAttention, Is.True);
            Assert.That(session.Status.State, Is.EqualTo(RecorderState.Idle));
            Assert.That(session.Tick(10 + 400).Kind, Is.EqualTo(RecorderCommandKind.None));
        }

        [Test]
        public void LayoutChange_EndsTheTake()
        {
            RecorderSession session = NewSession(true);

            Assert.That(session.ForceStop(StopReason.LayoutChanged, 0).Kind, Is.EqualTo(RecorderCommandKind.None));
            session.PressRecord(1, Clock, true);
            RecorderCommand command = session.ForceStop(StopReason.LayoutChanged, 5);

            Assert.That(command.Kind, Is.EqualTo(RecorderCommandKind.StopTake));
            Assert.That(command.StopReason, Is.EqualTo(StopReason.LayoutChanged));
            Assert.That(command.TakeName, Is.EqualTo("20261203-143005_wave_right_001"));
            Assert.That(session.Status.IsRecording, Is.False);
        }

        [Test]
        public void Version_ChangesOnlyWhenStatusChanges()
        {
            RecorderSession session = NewSession(true);
            int before = session.Status.Version;

            session.PressNextMicrophone();
            session.Tick(1);
            Assert.That(session.Status.Version, Is.EqualTo(before));

            session.PressLabel("2");
            Assert.That(session.Status.Version, Is.GreaterThan(before));
        }

        [Test]
        public void StopReasonNames_AreDistinct()
        {
            Assert.That(RecorderSession.StopReasonName(StopReason.Manual), Is.EqualTo("manual"));
            Assert.That(RecorderSession.StopReasonName(StopReason.MaxDuration), Is.EqualTo("max_duration"));
            Assert.That(RecorderSession.StopReasonName(StopReason.LayoutChanged), Is.EqualTo("layout_changed"));
        }

        static RecorderSession NewSession(bool requireDevices)
        {
            return new RecorderSession(LabelTable.CreateDefault(), RecorderSession.DefaultMaxDurationSeconds, requireDevices);
        }
    }
}
