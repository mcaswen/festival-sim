using UnityEditor;

namespace FestivalSIM.Build.EditorTools
{
    /// <summary>
    /// 一份打包配置：构建名、要打进包的场景和打包选项
    /// 项目里全部打包配置都列在这里，BuildCommands 按名字取用
    /// </summary>
    public sealed class BuildProfile
    {
        /// <summary>
        /// 只含模板 BasicScene（XR Origin、地面、灯光）的包，用来验证打包流程和 VR 机器上的 OpenXR 运行
        /// 不用 SampleScene：它带烘焙光照，批处理打包时 GPU 光照合成在开发机上崩溃
        /// </summary>
        public static readonly BuildProfile TemplateDemo = new BuildProfile(
            "TemplateDemo",
            new[] { "Assets/Scenes/BasicScene.unity" },
            BuildOptions.None);

        /// <summary>
        /// 手势录制用的包：只含 GestureRecordingSceneBuilder 生成的录制场景，不用 Development Build
        /// </summary>
        public static readonly BuildProfile GestureRecorder = new BuildProfile(
            "GestureRecorder",
            new[] { "Assets/FestivalSIM/Scenes/Dev/GestureRecording.unity" },
            BuildOptions.None);

        public BuildProfile(string name, string[] scenes, BuildOptions options)
        {
            Name = name;
            Scenes = scenes;
            Options = options;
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
    }
}
