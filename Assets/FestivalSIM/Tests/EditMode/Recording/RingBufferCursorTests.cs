using FestivalSIM.Recording.Core;
using NUnit.Framework;

namespace FestivalSIM.Tests.EditMode
{
    public class RingBufferCursorTests
    {
        const int Rate = 48000;
        const int Length = 48000;

        [Test]
        public void NoNewSamples_AddsNothing()
        {
            RingBufferCursor cursor = new RingBufferCursor(Length, Rate);
            cursor.Reset(100, 0);

            Assert.That(cursor.Observe(100, 0.001), Is.EqualTo(0));
            Assert.That(cursor.TotalWritten, Is.EqualTo(0));
            Assert.That(cursor.Read(1024, out _, out long overwritten), Is.EqualTo(0));
            Assert.That(overwritten, Is.EqualTo(0));
        }

        [Test]
        public void NormalAdvance_ReadsFromLastPosition()
        {
            RingBufferCursor cursor = new RingBufferCursor(Length, Rate);
            cursor.Reset(1000, 0);

            Assert.That(cursor.Observe(1480, 0.01), Is.EqualTo(480));
            int count = cursor.Read(1024, out int start, out long overwritten);

            Assert.That(count, Is.EqualTo(480));
            Assert.That(start, Is.EqualTo(1000));
            Assert.That(overwritten, Is.EqualTo(0));
            Assert.That(cursor.TotalRead, Is.EqualTo(480));
        }

        [Test]
        public void Wraparound_CountsAcrossTheEnd()
        {
            RingBufferCursor cursor = new RingBufferCursor(Length, Rate);
            cursor.Reset(47900, 0);

            Assert.That(cursor.Observe(380, 0.01), Is.EqualTo(480));
            int count = cursor.Read(1024, out int start, out _);

            Assert.That(count, Is.EqualTo(480));
            Assert.That(start, Is.EqualTo(47900));
        }

        [Test]
        public void ExactlyOneLapAtSamePosition_IsDetectedFromElapsedTime()
        {
            RingBufferCursor cursor = new RingBufferCursor(Length, Rate);
            cursor.Reset(5, 0);

            Assert.That(cursor.Observe(5, 1.0), Is.EqualTo(Length));
        }

        [Test]
        public void SeveralLaps_ReportOverwrittenSamples()
        {
            RingBufferCursor cursor = new RingBufferCursor(Length, Rate);
            cursor.Reset(0, 0);

            Assert.That(cursor.Observe(1000, 2.0 + 1000.0 / Rate), Is.EqualTo(2 * Length + 1000));
            int count = cursor.Read(200000, out int start, out long overwritten);

            Assert.That(overwritten, Is.EqualTo(Length + 1000));
            Assert.That(count, Is.EqualTo(Length));
            Assert.That(start, Is.EqualTo(1000));
            Assert.That(cursor.TotalRead, Is.EqualTo(cursor.TotalWritten));
        }

        [Test]
        public void TimingJitter_DoesNotInventLaps()
        {
            RingBufferCursor cursor = new RingBufferCursor(Length, Rate);
            cursor.Reset(0, 0);

            Assert.That(cursor.Observe(960, 0.011), Is.EqualTo(960));
            Assert.That(cursor.Observe(1000, 0.030), Is.EqualTo(40));
        }

        [Test]
        public void ReadInBlocks_AdvancesStartAndLeavesRemainder()
        {
            RingBufferCursor cursor = new RingBufferCursor(Length, Rate);
            cursor.Reset(47800, 0);
            cursor.Observe(800, 1000.0 / Rate);

            Assert.That(cursor.Read(256, out int first, out _), Is.EqualTo(256));
            Assert.That(first, Is.EqualTo(47800));
            Assert.That(cursor.Read(256, out int second, out _), Is.EqualTo(256));
            Assert.That(second, Is.EqualTo(56));
            Assert.That(cursor.Pending, Is.EqualTo(488));
            Assert.That(cursor.Read(1024, out int third, out _), Is.EqualTo(488));
            Assert.That(third, Is.EqualTo(312));
            Assert.That(cursor.Read(1024, out _, out _), Is.EqualTo(0));
        }
    }
}
