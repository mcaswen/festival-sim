using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace FestivalSIM.Build.EditorTools
{
    /// <summary>
    /// 打包的批处理入口：检查 OpenXR 和渲染设置，按打包配置打 Windows 64 位包，写手册和附带文件
    /// 产物在项目根的 Builds/&lt;构建名&gt;/，可执行文件统一叫 FestivalSIM.exe
    /// </summary>
    public static class BuildCommands
    {
        const string ExecutableName = "FestivalSIM.exe";
        const string BuildInfoFileName = "build_info.txt";
        const string HandbookFileName = "HANDBOOK.txt";
        const string DebugDirectorySuffix = "-debug";

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Build.EditorTools.BuildCommands.BuildTemplateDemo
        /// </summary>
        public static void BuildTemplateDemo()
        {
            RunBatch(BuildProfile.TemplateDemo);
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Build.EditorTools.BuildCommands.BuildGestureRecorder
        /// </summary>
        public static void BuildGestureRecorder()
        {
            RunBatch(BuildProfile.GestureRecorder);
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Build.EditorTools.BuildCommands.BuildSplatViewer
        /// </summary>
        public static void BuildSplatViewer()
        {
            RunBatch(BuildProfile.SplatViewer);
        }

        /// <summary>
        /// 按打包配置打包；场景或手册不在、OpenXR 或渲染设置不对、打包失败时返回 false，原因写进日志
        /// </summary>
        public static bool Build(BuildProfile profile)
        {
            foreach (string scene in profile.Scenes)
            {
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scene) == null)
                {
                    Debug.LogError("[BuildCommands] 找不到场景 " + scene + "；由工具生成的场景要先运行生成工具");
                    return false;
                }
            }

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            if (!File.Exists(Path.Combine(projectRoot, profile.HandbookPath)))
            {
                Debug.LogError("[BuildCommands] 找不到手册 " + profile.HandbookPath);
                return false;
            }

            if (!OpenXRSetup.IsViveProfileEnabled())
            {
                Debug.LogError("[BuildCommands] Windows 平台没有启用 HTC Vive 交互配置，先运行 OpenXRSetup.RepairSettingsBatch");
                return false;
            }

            // 设置文件里有重复的功能对象时，OpenXR 打包会随机挑一个，启用状态没法保证
            int duplicateGroups = OpenXRSetup.CountDuplicateFeatureGroups();
            if (duplicateGroups > 0)
            {
                Debug.LogError("[BuildCommands] OpenXR 设置里有 " + duplicateGroups + " 组重复的功能对象，先运行 OpenXRSetup.RepairSettingsBatch");
                return false;
            }

            // 丢了脚本引用的对象会被 Unity 按类名认回来，和正常的那份抢同一个位置，结果同样不确定
            int orphans = OpenXRSetup.CountOrphanObjects();
            if (orphans > 0)
            {
                Debug.LogError("[BuildCommands] OpenXR 设置里有 " + orphans + " 个丢了脚本引用的对象，先运行 OpenXRSetup.RepairSettingsBatch");
                return false;
            }

            // 3DGS 插件按一遍画两只眼接入；换成左右眼各画一遍，所有内容的绘制提交会多一倍
            if (!OpenXRSetup.IsStandaloneSinglePassInstanced())
            {
                Debug.LogError("[BuildCommands] Windows 平台的 OpenXR 渲染方式不是 Single Pass Instanced");
                return false;
            }

            // 渲染设置缺了任何一项，3DGS 插件都画不出高斯，而且不报错
            List<string> renderingProblems = RenderingSetup.Check();
            if (renderingProblems.Count > 0)
            {
                foreach (string problem in renderingProblems)
                {
                    Debug.LogError("[BuildCommands] " + problem);
                }

                Debug.LogError("[BuildCommands] 渲染设置不合格，先运行 RenderingSetup.ApplyBatch");
                return false;
            }

            string outputDirectory = Path.Combine(projectRoot, "Builds", profile.Name);
            string debugDirectory = outputDirectory + DebugDirectorySuffix;

            // 整个删掉上一次的产物，免得旧文件混进新包；只删 Builds/ 下这个构建名的两个目录
            foreach (string directory in new[] { outputDirectory, debugDirectory })
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }

            BuildPlayerOptions options = new BuildPlayerOptions
            {
                scenes = profile.Scenes,
                locationPathName = Path.Combine(outputDirectory, ExecutableName),
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = profile.Options,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            Debug.Log(string.Format(
                CultureInfo.InvariantCulture,
                "[BuildCommands] {0}：结果 {1}，耗时 {2:F0} 秒，大小 {3} 字节，错误 {4} 个，警告 {5} 个",
                profile.Name,
                summary.result,
                summary.totalTime.TotalSeconds,
                summary.totalSize,
                summary.totalErrors,
                summary.totalWarnings));

            if (summary.result != BuildResult.Succeeded)
            {
                return false;
            }

            // OpenXR 的打包预处理会按功能类型重新挑选设置里的功能对象，打完再查一次
            if (!OpenXRSetup.IsViveProfileEnabled())
            {
                Debug.LogError("[BuildCommands] 打包后 Windows 平台的 HTC Vive 交互配置变成了未启用，这个包不能用");
                return false;
            }

            MoveDebugFolders(outputDirectory, debugDirectory);
            WriteBuildInfo(outputDirectory, profile, projectRoot);
            CopyHandbook(outputDirectory, projectRoot, profile.HandbookPath);
            WriteExtraFiles(outputDirectory, profile);
            return true;
        }

        // IL2CPP 和 Burst 会在包旁边生成调试用的目录（名字带 DoNotShip、DontShip），占几百 MB
        // 移到 Builds/<构建名>-debug/，包目录可以整个拷给测试人员
        static void MoveDebugFolders(string outputDirectory, string debugDirectory)
        {
            foreach (string directory in Directory.GetDirectories(outputDirectory))
            {
                string name = Path.GetFileName(directory);
                bool isDebugOnly = name.EndsWith("_DoNotShip", StringComparison.Ordinal)
                    || name.EndsWith("_ButDontShipItWithYourGame", StringComparison.Ordinal);
                if (!isDebugOnly)
                {
                    continue;
                }

                Directory.CreateDirectory(debugDirectory);
                Directory.Move(directory, Path.Combine(debugDirectory, name));
            }
        }

        static void WriteExtraFiles(string outputDirectory, BuildProfile profile)
        {
            foreach (KeyValuePair<string, string> file in profile.ExtraFiles)
            {
                File.WriteAllText(Path.Combine(outputDirectory, file.Key), file.Value, new UTF8Encoding(false));
            }

            string buildsDirectory = Path.GetDirectoryName(outputDirectory);
            foreach (KeyValuePair<string, string> file in profile.SiblingFiles)
            {
                File.WriteAllText(Path.Combine(buildsDirectory, file.Key), file.Value, new UTF8Encoding(false));
            }
        }

        static void RunBatch(BuildProfile profile)
        {
            int exitCode = 1;
            try
            {
                if (Build(profile))
                {
                    exitCode = 0;
                }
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

        static void WriteBuildInfo(string outputDirectory, BuildProfile profile, string projectRoot)
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine("build=" + profile.Name);
            text.AppendLine("commit=" + ReadHeadCommit(projectRoot));
            text.AppendLine("built_at=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
            text.AppendLine("unity=" + Application.unityVersion);
            File.WriteAllText(Path.Combine(outputDirectory, BuildInfoFileName), text.ToString(), new UTF8Encoding(false));
        }

        // 直接读 .git 下的文件，不在 Unity 里起 git 进程；读不到时写 unknown，不让打包失败
        static string ReadHeadCommit(string projectRoot)
        {
            string gitDirectory = Path.Combine(projectRoot, ".git");
            string headPath = Path.Combine(gitDirectory, "HEAD");
            if (!File.Exists(headPath))
            {
                return "unknown";
            }

            string head = File.ReadAllText(headPath).Trim();
            const string RefPrefix = "ref: ";
            if (!head.StartsWith(RefPrefix, StringComparison.Ordinal))
            {
                return head;
            }

            string refName = head.Substring(RefPrefix.Length).Trim();
            string refPath = Path.Combine(gitDirectory, refName.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(refPath))
            {
                return File.ReadAllText(refPath).Trim();
            }

            // 引用被打包进 packed-refs 时，每行是"提交号 引用名"
            string packedRefsPath = Path.Combine(gitDirectory, "packed-refs");
            if (File.Exists(packedRefsPath))
            {
                foreach (string line in File.ReadAllLines(packedRefsPath))
                {
                    if (line.EndsWith(" " + refName, StringComparison.Ordinal))
                    {
                        return line.Substring(0, line.IndexOf(' '));
                    }
                }
            }

            return "unknown";
        }

        // 手册原文是 Markdown；加 BOM 后记事本能按 UTF-8 正确显示中文
        static void CopyHandbook(string outputDirectory, string projectRoot, string handbookPath)
        {
            string source = Path.Combine(projectRoot, handbookPath);
            if (!File.Exists(source))
            {
                throw new FileNotFoundException("找不到手册", source);
            }

            string handbook = File.ReadAllText(source, Encoding.UTF8);
            File.WriteAllText(Path.Combine(outputDirectory, HandbookFileName), handbook, new UTF8Encoding(true));
        }
    }
}
