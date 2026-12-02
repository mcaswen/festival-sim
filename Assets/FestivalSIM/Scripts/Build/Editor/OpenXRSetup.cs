using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;

namespace FestivalSIM.Build.EditorTools
{
    /// <summary>
    /// 管理 Windows 平台的 OpenXR 设置：确保启用 HTC Vive 手柄的交互配置
    /// 没启用时 SteamVR 会把 VIVE 手柄映射成别的手柄，控件名和含义都会变
    /// 经 OpenXR 的设置接口读写，不按设置文件里的对象名查找
    /// </summary>
    public static class OpenXRSetup
    {
        /// <summary>
        /// Windows 平台的 HTC Vive 交互配置是否已启用；拿不到设置时视为未启用
        /// </summary>
        public static bool IsViveProfileEnabled()
        {
            HTCViveControllerProfile profile = FindViveProfile();
            if (profile == null)
            {
                return false;
            }

            return profile.enabled;
        }

        /// <summary>
        /// 启用 Windows 平台的 HTC Vive 交互配置并保存；拿不到设置或启用后读回不是已启用时抛出异常
        /// </summary>
        public static void EnsureViveProfile()
        {
            OpenXRSettings settings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            if (settings == null)
            {
                throw new InvalidOperationException("拿不到 Windows 平台的 OpenXR 设置");
            }

            HTCViveControllerProfile profile = settings.GetFeature<HTCViveControllerProfile>();
            if (profile == null)
            {
                throw new InvalidOperationException("Windows 平台的 OpenXR 设置里没有 HTC Vive 交互配置");
            }

            if (profile.enabled)
            {
                Debug.Log("[OpenXRSetup] HTC Vive 交互配置已经是启用状态，不需要改");
                return;
            }

            profile.enabled = true;

            // 功能是设置资产的子资产，两者都标脏才会写回文件
            EditorUtility.SetDirty(profile);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();

            if (!IsViveProfileEnabled())
            {
                throw new InvalidOperationException("启用后读回 HTC Vive 交互配置仍未启用");
            }

            Debug.Log("[OpenXRSetup] 已启用 Windows 平台的 HTC Vive 交互配置");
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Build.EditorTools.OpenXRSetup.EnsureViveProfileBatch
        /// 成功以退出码 0 结束，失败以 1 结束
        /// </summary>
        public static void EnsureViveProfileBatch()
        {
            int exitCode = 1;
            try
            {
                EnsureViveProfile();
                exitCode = 0;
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

        static HTCViveControllerProfile FindViveProfile()
        {
            OpenXRSettings settings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            if (settings == null)
            {
                return null;
            }

            return settings.GetFeature<HTCViveControllerProfile>();
        }
    }
}
