using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FestivalSIM.Recording.Core;
using UnityEditor;
using UnityEngine;

namespace FestivalSIM.Recording.EditorTools
{
    /// <summary>
    /// 对一个目录下的全部录制出数据概况表（CSV，一段一行）
    /// 批处理参数 -recordingsDir 目录 -summaryOut 文件；有读不回的录制或一段都没有时以退出码 1 结束
    /// </summary>
    public static class RecordingSummaryCommand
    {
        public const string OutputArgument = "-summaryOut";

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Recording.EditorTools.RecordingSummaryCommand.Run
        /// </summary>
        public static void Run()
        {
            int exitCode = 1;
            try
            {
                if (!RecordingLocations.TryGetArgument(RecordingLocations.RecordingsDirectoryArgument, out string directory)
                    || !RecordingLocations.TryGetArgument(OutputArgument, out string output))
                {
                    throw new ArgumentException("要给 " + RecordingLocations.RecordingsDirectoryArgument + " 和 " + OutputArgument);
                }

                exitCode = Summarize(Path.GetFullPath(directory), Path.GetFullPath(output)) ? 0 : 1;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                EditorApplication.Exit(exitCode);
            }
        }

        /// <summary>
        /// 找出目录下所有含 meta.csv 的文件夹，逐个读回、出概况，写进 output；全部读回且至少一段时返回 true
        /// </summary>
        public static bool Summarize(string recordingsDirectory, string output)
        {
            if (!Directory.Exists(recordingsDirectory))
            {
                throw new DirectoryNotFoundException("没有这个目录：" + recordingsDirectory);
            }

            List<TakeSummary> summaries = new List<TakeSummary>();
            int failed = 0;
            foreach (string folder in FindTakeFolders(recordingsDirectory))
            {
                try
                {
                    Take take = TakeReader.Read(folder);
                    summaries.Add(TakeSummary.FromTake(take, Path.GetFileName(folder), FolderBytes(folder)));
                }
                catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is FormatException)
                {
                    failed++;
                    Debug.LogError("[RecordingSummaryCommand] 读不回 " + folder + "：" + exception.Message);
                }
            }

            foreach (string folder in FindIncompleteFolders(recordingsDirectory))
            {
                failed++;
                Debug.LogError("[RecordingSummaryCommand] 没写完（缺 meta.csv）：" + folder);
            }

            string outputDirectory = Path.GetDirectoryName(output);
            if (!string.IsNullOrEmpty(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            using (StreamWriter writer = new StreamWriter(output, false, CsvFormat.Utf8WithBom))
            {
                writer.NewLine = "\r\n";
                TakeSummary.WriteTable(writer, summaries);
            }

            long totalBytes = summaries.Sum(summary => Math.Max(0, summary.FolderBytes));
            string byLabel = string.Join("、", summaries
                .GroupBy(summary => summary.Label)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => group.Key + " " + group.Count() + " 段"));
            Debug.Log("[RecordingSummaryCommand] 读回 " + summaries.Count + " 段，失败 " + failed + " 段；共 "
                + (totalBytes / (1024.0 * 1024.0)).ToString("0.0") + " MB；" + byLabel + "；概况表 " + output);
            return failed == 0 && summaries.Count > 0;
        }

        static IEnumerable<string> FindTakeFolders(string root)
        {
            return Directory.GetFiles(root, TakeWriter.MetaFileName, SearchOption.AllDirectories)
                .Select(file => Path.GetDirectoryName(file))
                .OrderBy(folder => folder, StringComparer.Ordinal);
        }

        // 有 frames.csv 或 video/ 却没有 meta.csv 的文件夹：写盘中途停了
        static IEnumerable<string> FindIncompleteFolders(string root)
        {
            return Directory.GetDirectories(root, "*", SearchOption.AllDirectories)
                .Where(folder => !File.Exists(Path.Combine(folder, TakeWriter.MetaFileName)))
                .Where(folder => File.Exists(Path.Combine(folder, TakeWriter.FramesFileName))
                    || (Directory.Exists(Path.Combine(folder, TakeWriter.VideoDirectoryName)) && Path.GetFileName(folder) != TakeWriter.VideoDirectoryName))
                .OrderBy(folder => folder, StringComparer.Ordinal);
        }

        static long FolderBytes(string folder)
        {
            return new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
        }
    }
}
