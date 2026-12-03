using System;
using System.IO;
using FestivalSIM.Recording.Core;
using NUnit.Framework;
using UnityEngine;

namespace FestivalSIM.Tests.EditMode
{
    public class LabelTableTests
    {
        const string Source = "labels.csv";

        [Test]
        public void Default_HasTenBareHandLabelsOnEveryKey()
        {
            LabelTable table = LabelTable.CreateDefault();

            Assert.That(table.Entries.Count, Is.EqualTo(LabelTable.MaxLabels));
            Assert.That(table.Entries[0].Key, Is.EqualTo("1"));
            Assert.That(table.Entries[0].Name, Is.EqualTo("wave_right"));
            Assert.That(table.TryFindByKey("4", out LabelEntry left) && left.Name == "wave_left", Is.True);
            Assert.That(table.TryFindByKey("7", out LabelEntry blow) && blow.Name == "blow", Is.True);
            Assert.That(table.TryFindByKey("0", out LabelEntry check) && check.Name == "check", Is.True);
            Assert.That(table.TryFindByKey("x", out _), Is.False);
        }

        [Test]
        public void Parse_ReadsBomCrlfAndChineseDescriptions()
        {
            LabelTable table = LabelTable.Parse("﻿key,name,description\r\n1,clap,拍手\r\n0,\"no-op\",\"什么也不做，站着\"\r\n\r\n", Source);

            Assert.That(table.Entries.Count, Is.EqualTo(2));
            Assert.That(table.Entries[1].Key, Is.EqualTo("0"));
            Assert.That(table.Entries[1].Name, Is.EqualTo("no-op"));
            Assert.That(table.Entries[1].Description, Is.EqualTo("什么也不做，站着"));
        }

        [Test]
        public void ToCsv_ParsesBackToTheSameTable()
        {
            LabelTable table = LabelTable.CreateDefault();

            LabelTable parsed = LabelTable.Parse(table.ToCsv(), Source);

            Assert.That(parsed.Entries, Is.EqualTo(table.Entries));
        }

        [Test]
        public void LoadOrDefault_WithoutFile_UsesDefault()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "FestivalSIM.Tests", Guid.NewGuid().ToString("N"), LabelTable.FileName));

            LabelTable table = LabelTable.LoadOrDefault(path, out bool fromFile);

            Assert.That(fromFile, Is.False);
            Assert.That(table.Entries.Count, Is.EqualTo(LabelTable.MaxLabels));
        }

        [TestCase("key,name,description\n1,wave,a\n1,touch,b\n", "第 3 行", "重复")]
        [TestCase("key,name,description\n1,wave,a\n2,wave,b\n", "第 3 行", "重复")]
        [TestCase("key,name,description\n11,wave,a\n", "第 2 行", "按键")]
        [TestCase("key,name,description\na,wave,a\n", "第 2 行", "按键")]
        [TestCase("key,name,description\n1,wave hand,a\n", "第 2 行", "标签名")]
        [TestCase("key,name,description\n1,挥手,a\n", "第 2 行", "标签名")]
        [TestCase("key,name,description\n1,,a\n", "第 2 行", "标签名")]
        [TestCase("key,name,description\n1,wave\n", "第 2 行", "3 列")]
        [TestCase("1,wave,a\n", "第 1 行", "表头")]
        [TestCase("key,name,description\n", "labels.csv", "没有标签")]
        public void InvalidTable_ThrowsWithSourceAndLine(string text, string where, string what)
        {
            FormatException exception = Assert.Throws<FormatException>(() => LabelTable.Parse(text, Source));

            StringAssert.Contains(Source, exception.Message);
            StringAssert.Contains(where, exception.Message);
            StringAssert.Contains(what, exception.Message);
        }
    }
}
