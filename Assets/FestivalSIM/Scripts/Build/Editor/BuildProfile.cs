using System;
using System.Collections.Generic;
using UnityEditor;

namespace FestivalSIM.Build.EditorTools
{
    /// <summary>
    /// 一份打包配置：构建名、要打进包的场景、打包选项、随包的手册，以及写进包目录和写在包目录旁边的附带文件
    /// 项目里全部打包配置都列在这里，BuildCommands 按名字取用
    /// </summary>
    public sealed class BuildProfile
    {
        const string VrTestHandbook = "docs/manuals/vr_test_handbook.md";

        /// <summary>
        /// 只含模板 BasicScene（XR Origin、地面、灯光）的包，用来验证打包流程和 VR 机器上的 OpenXR 运行
        /// 不用 SampleScene：它带烘焙光照，批处理打包时 GPU 光照合成在开发机上崩溃
        /// </summary>
        public static readonly BuildProfile TemplateDemo = new BuildProfile(
            "TemplateDemo",
            new[] { "Assets/Scenes/BasicScene.unity" },
            BuildOptions.None,
            VrTestHandbook);

        /// <summary>
        /// 手势录制用的包：只含 GestureRecordingSceneBuilder 生成的录制场景，不用 Development Build
        /// 附带一个用较低摄像头分辨率启动的批处理，摄像头帧率不够时测试人员双击它重开
        /// 包目录旁边放一个练习模式的批处理，给没有头显的开发机演练流程，不随包交出
        /// </summary>
        public static readonly BuildProfile GestureRecorder = new BuildProfile(
            "GestureRecorder",
            new[] { "Assets/FestivalSIM/Scenes/Dev/GestureRecording.unity" },
            BuildOptions.None,
            VrTestHandbook,
            new[]
            {
                new KeyValuePair<string, string>(
                    "LowResCamera.bat",
                    "@echo off\r\nstart \"\" \"%~dp0FestivalSIM.exe\" -cameraWidth 640 -cameraHeight 480 -cameraFps 30\r\n"),
            },
            new[]
            {
                new KeyValuePair<string, string>(
                    "GestureRecorder-practice.bat",
                    "@echo off\r\nstart \"\" \"%~dp0GestureRecorder\\FestivalSIM.exe\" -practice -recordingsDir \"%~dp0GestureRecorder-practice-recordings\"\r\n"),
            });

        /// <summary>
        /// 3DGS 查看包：只含 SplatViewerSceneBuilder 生成的查看场景，不用 Development Build，帧耗时才和正式包可比
        /// 打包前要把 GaussianSplats/ 导入好，场景按 GUID 引用里面的资产
        /// </summary>
        public static readonly BuildProfile SplatViewer = new BuildProfile(
            "SplatViewer",
            new[] { "Assets/FestivalSIM/Scenes/Dev/SplatViewer.unity" },
            BuildOptions.None,
            "docs/manuals/splat_viewer_handbook.md");

        public BuildProfile(
            string name,
            string[] scenes,
            BuildOptions options,
            string handbookPath,
            IReadOnlyList<KeyValuePair<string, string>> extraFiles = null,
            IReadOnlyList<KeyValuePair<string, string>> siblingFiles = null)
        {
            Name = name;
            Scenes = scenes;
            Options = options;
            HandbookPath = handbookPath;
            ExtraFiles = extraFiles ?? Array.Empty<KeyValuePair<string, string>>();
            SiblingFiles = siblingFiles ?? Array.Empty<KeyValuePair<string, string>>();
        }

        /// <summary>
        /// 构建名，也是 Builds/ 下的输出目录名
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// 场景路径，按顺序打进包，第一个是启动场景
        /// </summary>
        public string[] Scenes { get; }

        public BuildOptions Options { get; }

        /// <summary>
        /// 随包的手册（项目根下的相对路径，Markdown），打包后拷成包目录里的 HANDBOOK.txt
        /// </summary>
        public string HandbookPath { get; }

        /// <summary>
        /// 打包后写在包目录里的文件：文件名和内容（不带 BOM 的 UTF-8）
        /// </summary>
        public IReadOnlyList<KeyValuePair<string, string>> ExtraFiles { get; }

        /// <summary>
        /// 打包后写在 Builds/ 下、包目录旁边的文件：只给开发机用，拷包时不会被带走
        /// </summary>
        public IReadOnlyList<KeyValuePair<string, string>> SiblingFiles { get; }
    }
}
