using System;
using System.IO;
using UnityEngine;

namespace FestivalSIM.Recording
{
    /// <summary>
    /// 录制用到的位置和命令行参数：包所在文件夹、录制保存目录
    /// 保存目录依次试命令行 -recordingsDir、包旁边的 Recordings/、LocalLow 下的 Recordings/，取第一个能写的
    /// </summary>
    public static class RecordingLocations
    {
        public const string RecordingsDirectoryArgument = "-recordingsDir";
        public const string RecordingsFolderName = "Recordings";

        /// <summary>
        /// 打包后是 FestivalSIM.exe 所在的文件夹，Editor 里是项目根
        /// </summary>
        public static string PackageFolder => Path.GetDirectoryName(Application.dataPath);

        /// <summary>
        /// 命令行里 name 后面紧跟的值；name 不区分大小写
        /// </summary>
        public static bool TryGetArgument(string name, out string value)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            for (int i = 0; i < arguments.Length - 1; i++)
            {
                if (string.Equals(arguments[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    value = arguments[i + 1];
                    return true;
                }
            }

            value = null;
            return false;
        }

        /// <summary>
        /// 命令行里有没有这个开关（不带值）；name 不区分大小写
        /// </summary>
        public static bool HasArgument(string name)
        {
            foreach (string argument in Environment.GetCommandLineArgs())
            {
                if (string.Equals(argument, name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool TryGetIntArgument(string name, out int value)
        {
            value = 0;
            return TryGetArgument(name, out string text) && int.TryParse(text, out value);
        }

        /// <summary>
        /// 选出能写的保存目录；source 说明是哪一种，给桌面状态和日志看
        /// </summary>
        public static string ResolveRecordingsDirectory(out string source)
        {
            if (TryGetArgument(RecordingsDirectoryArgument, out string requested))
            {
                string full = Path.GetFullPath(requested);
                if (IsWritable(full))
                {
                    source = "命令行 " + RecordingsDirectoryArgument;
                    return full;
                }

                Debug.LogWarning("[RecordingLocations] " + RecordingsDirectoryArgument + " 指定的目录写不进去：" + full);
            }

            string besidePackage = Path.Combine(PackageFolder, RecordingsFolderName);
            if (IsWritable(besidePackage))
            {
                source = "程序旁边";
                return besidePackage;
            }

            string fallback = Path.Combine(Application.persistentDataPath, RecordingsFolderName);
            Directory.CreateDirectory(fallback);
            source = "程序旁边写不进去，改存到用户目录";
            return fallback;
        }

        static bool IsWritable(string directory)
        {
            try
            {
                Directory.CreateDirectory(directory);
                string probe = Path.Combine(directory, ".write_probe");
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
