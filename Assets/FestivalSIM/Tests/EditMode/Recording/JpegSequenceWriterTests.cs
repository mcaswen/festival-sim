using System;
using System.IO;
using FestivalSIM.Recording;
using NUnit.Framework;
using UnityEngine;

namespace FestivalSIM.Tests.EditMode
{
    public class JpegSequenceWriterTests
    {
        const int Width = 64;
        const int Height = 48;

        string _folder;

        [SetUp]
        public void CreateFolderPath()
        {
            _folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "FestivalSIM.Tests", Guid.NewGuid().ToString("N")));
        }

        [TearDown]
        public void DeleteFolder()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        [Test]
        public void SubmittedFrames_AreEncodedInTheBackgroundAndNumberedFromOne()
        {
            JpegSequenceWriter writer = new JpegSequenceWriter(_folder, Width, Height, 80, 2);
            int submitted = 0;
            int lastIndex = 0;
            for (int frame = 0; frame < 20; frame++)
            {
                Color32[] pixels;
                while (!writer.TryRent(out pixels))
                {
                    System.Threading.Thread.Sleep(1);
                }

                Fill(pixels, frame);
                lastIndex = writer.Submit(pixels);
                submitted++;
            }

            writer.Complete();
            Assert.That(writer.Wait(10000), Is.True, "后台线程没在 10 秒内写完");

            Assert.That(lastIndex, Is.EqualTo(submitted));
            Assert.That(writer.Written, Is.EqualTo(submitted));
            Assert.That(writer.Failed, Is.EqualTo(0), writer.LastError);
            for (int index = 1; index <= submitted; index++)
            {
                string path = Path.Combine(_folder, JpegSequenceWriter.ImageFileName(index));
                Assert.That(File.Exists(path), Is.True, path);
                Texture2D decoded = new Texture2D(2, 2);
                Assert.That(decoded.LoadImage(File.ReadAllBytes(path)), Is.True, path);
                Assert.That(decoded.width, Is.EqualTo(Width));
                Assert.That(decoded.height, Is.EqualTo(Height));
                UnityEngine.Object.DestroyImmediate(decoded);
            }
        }

        [Test]
        public void BuffersComeBackAfterEncoding()
        {
            JpegSequenceWriter writer = new JpegSequenceWriter(_folder, Width, Height, 80, 1);

            Assert.That(writer.TryRent(out Color32[] pixels), Is.True);
            Assert.That(writer.TryRent(out _), Is.False, "只有一个缓冲，借出后应当借不到");
            writer.Submit(pixels);
            writer.Complete();
            Assert.That(writer.Wait(10000), Is.True);

            Assert.That(writer.TryRent(out Color32[] returned), Is.True);
            Assert.That(returned, Is.SameAs(pixels));
            Assert.That(JpegSequenceWriter.ImageFileName(12), Is.EqualTo("000012.jpg"));
        }

        static void Fill(Color32[] pixels, int frame)
        {
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color32((byte)(i % 256), (byte)(frame * 10), (byte)(i / Width * 5), 255);
            }
        }
    }
}
