using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.Interactions;
using Object = UnityEngine.Object;

namespace FestivalSIM.Build.EditorTools
{
    /// <summary>
    /// 管理全工程的 OpenXR 设置：Windows 平台启用哪些手柄交互配置，以及设置文件里的重复功能对象
    /// 没启用 HTC Vive 配置时 SteamVR 会把 VIVE 手柄映射成别的手柄，控件名和含义都会变
    /// 经 OpenXR 的设置接口读写，不按设置文件里的对象名查找
    /// </summary>
    public static class OpenXRSetup
    {
        // 模板原来在 Windows 平台启用的五项，加上 HTC Vive；其余交互配置一律关闭
        static readonly Type[] StandaloneInteractionProfiles =
        {
            typeof(HTCViveControllerProfile),
            typeof(KHRSimpleControllerProfile),
            typeof(OculusTouchControllerProfile),
            typeof(ValveIndexControllerProfile),
            typeof(MicrosoftMotionControllerProfile),
            typeof(MetaQuestTouchPlusControllerProfile),
        };

        // 设置文件里登记了 OpenXR 设置的平台
        static readonly BuildTargetGroup[] ConfiguredGroups =
        {
            BuildTargetGroup.Standalone,
            BuildTargetGroup.Android,
            BuildTargetGroup.WSA,
            BuildTargetGroup.iOS,
        };

        /// <summary>
        /// Windows 平台的 HTC Vive 交互配置是否已启用；拿不到设置时视为未启用
        /// </summary>
        public static bool IsViveProfileEnabled()
        {
            OpenXRSettings settings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            if (settings == null)
            {
                return false;
            }

            HTCViveControllerProfile profile = settings.GetFeature<HTCViveControllerProfile>();
            if (profile == null)
            {
                return false;
            }

            return profile.enabled;
        }

        /// <summary>
        /// 设置文件里同一平台、同一种功能有不止一个对象的组数
        /// 有重复时 OpenXR 每次打包会随机挑一个，启用状态跟着变
        /// </summary>
        public static int CountDuplicateFeatureGroups()
        {
            int duplicates = 0;
            foreach (IGrouping<string, OpenXRFeature> group in LoadFeatureAssets().GroupBy(FeatureKey))
            {
                if (group.Count() > 1)
                {
                    duplicates++;
                }
            }

            return duplicates;
        }

        /// <summary>
        /// 删掉设置文件里的重复功能对象和没被引用的平台设置对象，再按 StandaloneInteractionProfiles 设好 Windows 平台的交互配置并保存
        /// 每组重复里保留当前生效设置引用的那一个；都没被引用时保留第一个
        /// </summary>
        public static void RepairSettings()
        {
            List<OpenXRSettings> activeSettings = new List<OpenXRSettings>();
            foreach (BuildTargetGroup group in ConfiguredGroups)
            {
                OpenXRSettings settings = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
                if (settings != null)
                {
                    activeSettings.Add(settings);
                }
            }

            OpenXRSettings standalone = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            if (standalone == null)
            {
                throw new InvalidOperationException("拿不到 Windows 平台的 OpenXR 设置");
            }

            HashSet<Object> referenced = new HashSet<Object>();
            foreach (OpenXRSettings settings in activeSettings)
            {
                foreach (OpenXRFeature feature in settings.GetFeatures())
                {
                    if (feature != null)
                    {
                        referenced.Add(feature);
                    }
                }
            }

            int removed = 0;
            foreach (IGrouping<string, OpenXRFeature> group in LoadFeatureAssets().GroupBy(FeatureKey))
            {
                OpenXRFeature keep = group.FirstOrDefault(referenced.Contains) ?? group.First();
                foreach (OpenXRFeature feature in group)
                {
                    if (feature != keep)
                    {
                        RemoveSubAsset(feature);
                        removed++;
                    }
                }
            }

            string path = AssetDatabase.GetAssetPath(standalone);
            foreach (OpenXRSettings settings in AssetDatabase.LoadAllAssetsAtPath(path).OfType<OpenXRSettings>().ToList())
            {
                if (!activeSettings.Contains(settings))
                {
                    RemoveSubAsset(settings);
                    removed++;
                }
            }

            ApplyStandaloneInteractionProfiles(standalone);

            EditorUtility.SetDirty(standalone);
            AssetDatabase.SaveAssets();
            Debug.Log("[OpenXRSetup] 删掉了 " + removed + " 个重复或没被引用的对象；Windows 平台启用的交互配置："
                + string.Join("、", EnabledInteractionProfileNames(standalone)));

            if (CountDuplicateFeatureGroups() != 0)
            {
                throw new InvalidOperationException("整理后设置文件里仍有重复的功能对象");
            }

            if (!IsViveProfileEnabled())
            {
                throw new InvalidOperationException("整理后 HTC Vive 交互配置仍未启用");
            }
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Build.EditorTools.OpenXRSetup.RepairSettingsBatch
        /// 成功以退出码 0 结束，失败以 1 结束
        /// </summary>
        public static void RepairSettingsBatch()
        {
            int exitCode = 1;
            try
            {
                RepairSettings();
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

        /// <summary>
        /// Windows 平台当前启用的交互配置名字，写日志和核对用
        /// </summary>
        public static IEnumerable<string> EnabledInteractionProfileNames(OpenXRSettings settings)
        {
            return settings.GetFeatures()
                .OfType<OpenXRInteractionFeature>()
                .Where(feature => feature.enabled)
                .Select(feature => feature.GetType().Name)
                .OrderBy(name => name, StringComparer.Ordinal);
        }

        static void ApplyStandaloneInteractionProfiles(OpenXRSettings standalone)
        {
            foreach (OpenXRInteractionFeature profile in standalone.GetFeatures().OfType<OpenXRInteractionFeature>())
            {
                bool shouldEnable = StandaloneInteractionProfiles.Contains(profile.GetType());
                if (profile.enabled != shouldEnable)
                {
                    profile.enabled = shouldEnable;
                    EditorUtility.SetDirty(profile);
                }
            }
        }

        static List<OpenXRFeature> LoadFeatureAssets()
        {
            OpenXRSettings standalone = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            if (standalone == null)
            {
                return new List<OpenXRFeature>();
            }

            string path = AssetDatabase.GetAssetPath(standalone);
            return AssetDatabase.LoadAllAssetsAtPath(path).OfType<OpenXRFeature>().ToList();
        }

        // OpenXR 打包时按"功能类型 + 对象名里的平台名"认对象，同名同类型的就是重复
        static string FeatureKey(OpenXRFeature feature)
        {
            return feature.GetType().FullName + "|" + feature.name;
        }

        static void RemoveSubAsset(Object asset)
        {
            AssetDatabase.RemoveObjectFromAsset(asset);
            Object.DestroyImmediate(asset, true);
        }
    }
}
