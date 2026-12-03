using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.XR.OpenXR.Features;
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

        // Windows 平台要启用的非交互配置功能，按类型全名找，不引用提供它的包
        // 不按功能 ID 找：XR Hands 的手部追踪和 OpenXR 自带的 Microsoft Hand Interaction 用的是同一个 ID
        static readonly string[] StandaloneFeatureTypeNames =
        {
            HandTrackingFeatureTypeName,
        };

        /// <summary>
        /// XR Hands 包提供的手部追踪功能，录制手部关节要用
        /// </summary>
        public const string HandTrackingFeatureTypeName = "UnityEngine.XR.Hands.OpenXR.HandTracking";

        // 设置文件里登记了 OpenXR 设置的平台
        static readonly BuildTargetGroup[] ConfiguredGroups =
        {
            BuildTargetGroup.Standalone,
            BuildTargetGroup.Android,
            BuildTargetGroup.WSA,
            BuildTargetGroup.iOS,
        };

        // 设置文件按 YAML 文档切开；丢了脚本引用的对象在 Unity 的接口里读不到，只能按文本认
        static readonly Regex YamlDocumentStart = new Regex(@"^--- !u!", RegexOptions.Multiline);
        static readonly Regex MissingScriptLine = new Regex(@"^  m_Script: \{fileID: 0\}\r?$", RegexOptions.Multiline);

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
        /// 设置文件里丢了脚本引用（m_Script 为空）的对象个数
        /// 这类对象接口读不到，但 Unity 会按类名把它认回来，和正常的那份抢同一个位置
        /// </summary>
        public static int CountOrphanObjects()
        {
            string path = SettingsFilePath();
            if (path == null)
            {
                return 0;
            }

            return SplitYamlDocuments(File.ReadAllText(path)).Count(IsOrphanDocument);
        }

        /// <summary>
        /// 删掉设置文件里丢了脚本引用的对象、重复功能对象和没被引用的平台设置对象，再按 StandaloneInteractionProfiles 设好 Windows 平台的交互配置并保存
        /// 每组重复里保留当前生效设置引用的那一个；都没被引用时保留第一个
        /// </summary>
        public static void RepairSettings()
        {
            int orphans = RemoveOrphanObjects();

            // 新装的包带来的功能（例如 XR Hands 的手部追踪）要先让 OpenXR 建出对象，才能启用
            foreach (BuildTargetGroup group in ConfiguredGroups)
            {
                FeatureHelpers.RefreshFeatures(group);
            }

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
            ApplyStandaloneFeatures();

            EditorUtility.SetDirty(standalone);
            AssetDatabase.SaveAssets();
            Debug.Log("[OpenXRSetup] 删掉了 " + orphans + " 个丢了脚本引用的对象、" + removed + " 个重复或没被引用的对象；Windows 平台启用的交互配置："
                + string.Join("、", EnabledInteractionProfileNames(standalone))
                + "；手部追踪 " + (IsStandaloneFeatureEnabled(HandTrackingFeatureTypeName) ? "已启用" : "未启用"));

            if (CountOrphanObjects() != 0)
            {
                throw new InvalidOperationException("整理后设置文件里仍有丢了脚本引用的对象");
            }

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
        /// Windows 平台某个功能（按类型全名）是否已启用；没装提供它的包、找不到时为 false
        /// </summary>
        public static bool IsStandaloneFeatureEnabled(string typeName)
        {
            OpenXRFeature feature = FindStandaloneFeature(typeName);
            return feature != null && feature.enabled;
        }

        /// <summary>
        /// Windows 平台的 OpenXR 渲染方式是否是 Single Pass Instanced（一遍画两只眼）；拿不到设置时为 false
        /// 3DGS 插件按这种方式接入，改成左右眼各画一遍会让所有内容的绘制提交多一倍
        /// </summary>
        public static bool IsStandaloneSinglePassInstanced()
        {
            OpenXRSettings settings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            if (settings == null)
            {
                return false;
            }

            return settings.renderMode == OpenXRSettings.RenderMode.SinglePassInstanced;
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

        /// <summary>
        /// 按文本删掉丢了脚本引用的 YAML 文档，再让 Unity 重新导入设置文件；返回删掉的个数
        /// </summary>
        static int RemoveOrphanObjects()
        {
            string path = SettingsFilePath();
            if (path == null)
            {
                throw new InvalidOperationException("拿不到 Windows 平台的 OpenXR 设置");
            }

            List<string> documents = SplitYamlDocuments(File.ReadAllText(path));
            int orphans = documents.Count(IsOrphanDocument);
            if (orphans == 0)
            {
                return 0;
            }

            string kept = string.Concat(documents.Where(document => !IsOrphanDocument(document)));
            File.WriteAllText(path, kept, new UTF8Encoding(false));
            string assetPath = AssetDatabase.GetAssetPath(OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone));
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            return orphans;
        }

        static string SettingsFilePath()
        {
            OpenXRSettings standalone = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            if (standalone == null)
            {
                return null;
            }

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(projectRoot, AssetDatabase.GetAssetPath(standalone));
        }

        // 第一段是 %YAML 文件头，之后每段以 --- !u! 开头，拼回去与原文一致
        static List<string> SplitYamlDocuments(string text)
        {
            List<string> documents = new List<string>();
            int start = 0;
            foreach (Match match in YamlDocumentStart.Matches(text))
            {
                if (match.Index > start)
                {
                    documents.Add(text.Substring(start, match.Index - start));
                    start = match.Index;
                }
            }

            documents.Add(text.Substring(start));
            return documents;
        }

        static bool IsOrphanDocument(string document)
        {
            return document.StartsWith("--- !u!", StringComparison.Ordinal) && MissingScriptLine.IsMatch(document);
        }

        static OpenXRFeature FindStandaloneFeature(string typeName)
        {
            OpenXRSettings standalone = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            if (standalone == null)
            {
                return null;
            }

            return standalone.GetFeatures().FirstOrDefault(feature => feature != null && feature.GetType().FullName == typeName);
        }

        static void ApplyStandaloneFeatures()
        {
            foreach (string typeName in StandaloneFeatureTypeNames)
            {
                OpenXRFeature feature = FindStandaloneFeature(typeName);
                if (feature == null)
                {
                    Debug.LogWarning("[OpenXRSetup] 找不到功能 " + typeName + "，提供它的包可能没装");
                    continue;
                }

                if (!feature.enabled)
                {
                    feature.enabled = true;
                    EditorUtility.SetDirty(feature);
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
