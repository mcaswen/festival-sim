using System;
using System.Collections.Generic;
using System.Globalization;
using FestivalSIM.Recording.Core;
using NUnit.Framework;

namespace FestivalSIM.Tests.EditMode
{
    public class CsvFormatTests
    {
        [Test]
        public void TrickyFields_RoundTripThroughText()
        {
            string[][] records =
            {
                new[] { "plain", "with,comma", "with \"quote\"", "line1\r\nline2", "line1\nline2" },
                new[] { string.Empty, "中文，全角逗号", " leading and trailing ", "\"", "," },
            };

            string text = CsvFormat.ToText(records);
            List<string[]> parsed = CsvFormat.ParseText(text);

            Assert.That(parsed, Is.EqualTo(records));
        }

        [Test]
        public void Parse_AcceptsBomLfAndCrlf()
        {
            List<string[]> parsed = CsvFormat.ParseText("﻿a,b\nc,\"d\r\ne\"\r\nf,g");

            Assert.That(parsed.Count, Is.EqualTo(3));
            Assert.That(parsed[0], Is.EqualTo(new[] { "a", "b" }));
            Assert.That(parsed[1], Is.EqualTo(new[] { "c", "d\r\ne" }));
            Assert.That(parsed[2], Is.EqualTo(new[] { "f", "g" }));
        }

        [Test]
        public void UnclosedQuote_Throws()
        {
            Assert.Throws<FormatException>(() => CsvFormat.ParseText("a,\"b\nc"));
        }

        [Test]
        public void FloatsAndDoubles_FormatRoundTrips()
        {
            System.Random random = new System.Random(42);
            for (int i = 0; i < 20000; i++)
            {
                float single = BitConverter.ToSingle(BitConverter.GetBytes(random.Next()), 0);
                if (!float.IsNaN(single) && !float.IsInfinity(single))
                {
                    string text = CsvFormat.FormatFloat(single);
                    if (float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture) != single)
                    {
                        Assert.Fail("float 没能往返：" + text);
                    }
                }

                double value = BitConverter.Int64BitsToDouble(((long)random.Next() << 32) | (uint)random.Next());
                if (!double.IsNaN(value) && !double.IsInfinity(value))
                {
                    string text = CsvFormat.FormatDouble(value);
                    if (double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture) != value)
                    {
                        Assert.Fail("double 没能往返：" + text);
                    }
                }
            }
        }

        [Test]
        public void FormatNumber_FollowsColumnType()
        {
            Assert.That(CsvFormat.FormatNumber(123, ColumnValueType.Int), Is.EqualTo("123"));
            Assert.That(CsvFormat.FormatNumber(-4, ColumnValueType.Int), Is.EqualTo("-4"));
            Assert.That(CsvFormat.FormatNumber(1.5, ColumnValueType.Int), Is.EqualTo("1.5"));
            Assert.That(CsvFormat.FormatNumber(double.NaN, ColumnValueType.Float), Is.EqualTo("NaN"));
            Assert.That(CsvFormat.FormatNumber(0.25, ColumnValueType.Float), Is.EqualTo("0.25"));
            Assert.That(CsvFormat.TryParseNumber("NaN", out double nan) && double.IsNaN(nan), Is.True);
            Assert.That(CsvFormat.TryParseNumber("abc", out _), Is.False);
        }
    }
}
