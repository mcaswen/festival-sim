using System.Collections.Generic;
using System.IO;
using FestivalSIM.Recording.Core;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.OpenXR;

namespace FestivalSIM.Recording
{
    /// <summary>
    /// 开始录制时把运行环境写进元数据：包的 build_info、XR 是否初始化、OpenXR 运行时、刷新率、眼睛纹理、追踪原点
    /// 只在开始录制时调用，不在每帧路径上
    /// </summary>
    public static class RuntimeEnvironmentInfo
    {
        const string BuildInfoFileName = "build_info.txt";

        static string _buildInfo;

        public static void Fill(TakeMeta meta)
        {
            meta.Set(TakeMetaKeys.BuildInfo, ReadBuildInfo());
            meta.Set(TakeMetaKeys.ApplicationVersion, Application.unityVersion);

            XRDisplaySubsystem display = FindRunning<XRDisplaySubsystem>();
            meta.SetFlag(TakeMetaKeys.XrLoaderInitialized, display != null);
            meta.Set(TakeMetaKeys.XrLoaderName, XRSettings.loadedDeviceName ?? string.Empty);
            meta.Set(TakeMetaKeys.XrRuntimeName, OpenXRRuntime.name ?? string.Empty);
            meta.Set(TakeMetaKeys.XrRuntimeVersion, OpenXRRuntime.version ?? string.Empty);

            if (display != null && display.TryGetDisplayRefreshRate(out float refreshRate) && refreshRate > 0)
            {
                meta.SetNumber(TakeMetaKeys.RefreshRate, refreshRate);
            }

            meta.SetInteger(TakeMetaKeys.EyeTextureWidth, XRSettings.eyeTextureWidth);
            meta.SetInteger(TakeMetaKeys.EyeTextureHeight, XRSettings.eyeTextureHeight);

            XRInputSubsystem input = FindRunning<XRInputSubsystem>();
            meta.Set(TakeMetaKeys.XrTrackingOrigin, input == null ? "none" : input.GetTrackingOriginMode().ToString());
        }

        /// <summary>
        /// 包旁边 build_info.txt 的全文；Editor 里或没有这个文件时为 unknown
        /// </summary>
        public static string ReadBuildInfo()
        {
            if (_buildInfo != null)
            {
                return _buildInfo;
            }

            string path = Path.Combine(RecordingLocations.PackageFolder, BuildInfoFileName);
            _buildInfo = File.Exists(path) ? File.ReadAllText(path).Trim() : "unknown";
            return _buildInfo;
        }

        /// <summary>
        /// 正在运行的第一个某类 XR 子系统，没有时为 null
        /// </summary>
        public static T FindRunning<T>() where T : class, ISubsystem
        {
            List<T> subsystems = new List<T>();
            SubsystemManager.GetSubsystems(subsystems);
            foreach (T subsystem in subsystems)
            {
                if (subsystem.running)
                {
                    return subsystem;
                }
            }

            return null;
        }
    }
}
