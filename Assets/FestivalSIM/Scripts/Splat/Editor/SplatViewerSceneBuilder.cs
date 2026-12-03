using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gsplat;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using Object = UnityEngine.Object;

namespace FestivalSIM.Splat.EditorTools
{
    /// <summary>
    /// 生成查看场景 Scenes/Dev/SplatViewer.unity：XR Origin（不能移动）和一前一后两朵花（风格化前 Flower 在前，风格化后 FlowerBlue 在身后）
    /// 两朵花用同一组训练相机，摆放按 Flower 算一次；工具是场景的来源，出错时改这里重新生成
    /// 要先用 SplatImportCommand 导入两朵花，Flower 带上 cameras.json
    /// </summary>
    public static class SplatViewerSceneBuilder
    {
        public const string ScenePath = "Assets/FestivalSIM/Scenes/Dev/SplatViewer.unity";
        public const string ReferenceSplat = "Flower";

        // 每份 3DGS 都是整片场景，并排会互相穿插；所以一前一后摆，焦点都在人眼前方 0.9 米、略低处，转身看另一朵
        public static readonly string[] SplatNames = { "Flower", "FlowerBlue" };
        static readonly Vector3[] FocusTargets = { new Vector3(0f, 1.3f, 0.9f), new Vector3(0f, 1.3f, -0.9f) };
        static readonly float[] FacingYaws = { 0f, 180f };

        // 平均相机到焦点的距离缩放成 0.8 米；焦点取正前方 10 度以内、不透明度不低于 0.5 的高斯
        const float TargetDistance = 0.8f;
        const float FocusConeDegrees = 10f;
        const float FocusMinOpacity = 0.5f;

        // XRI Starter Assets 的 XR Origin (XR Rig) 预制体，与录制场景用的同一个
        const string XrOriginPrefabGuid = "f6336ac4ac8b4d34bc5072418cdc62a0";
        const string AssetGuidProperty = "m_assetGuid";

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Splat.EditorTools.SplatViewerSceneBuilder.BuildBatch
        /// 成功打印 SPLAT_VIEWER_SCENE_DONE，以退出码 0 结束
        /// </summary>
        public static void BuildBatch()
        {
            int exitCode = 1;
            try
            {
                Build();
                Debug.Log("SPLAT_VIEWER_SCENE_DONE");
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

        public static void Build()
        {
            SplatPlacement.ViewFrame frame = ReferenceFrame(out float focusDepth);
            Debug.Log("[SplatViewer] 焦点深度 " + focusDepth + "，平均相机 " + frame.Position + "，上 " + frame.Up + "，前 " + frame.Forward);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            XROrigin origin = CreateXrOrigin(scene);

            // 3DGS 和 ReGS 都在黑色背景上训练、渲染，背景也用黑色
            Camera camera = origin.Camera;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;

            for (int i = 0; i < SplatNames.Length; i++)
            {
                GsplatAsset asset = AssetDatabase.LoadAssetAtPath<GsplatAsset>(SplatImportCommand.PlyPath(SplatNames[i]));
                if (asset == null)
                {
                    throw new InvalidOperationException("没有导入 " + SplatNames[i] + "；先运行 SplatImportCommand.ImportBatch");
                }

                SplatPlacement.Placement placement = SplatPlacement.Compute(frame, focusDepth, FocusTargets[i], TargetDistance, FacingYaws[i]);
                CreateSplat(scene, SplatNames[i], asset, placement);
                Debug.Log("[SplatViewer] " + SplatNames[i] + "：旋转 " + placement.Rotation.eulerAngles + "，缩放 " + placement.Scale + "，位置 " + placement.Position);
            }

            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                throw new IOException("场景保存失败：" + ScenePath);
            }
        }

        /// <summary>
        /// 按参考场景的训练相机和高斯算平均朝向和焦点深度，坐标换到导入后的约定
        /// </summary>
        static SplatPlacement.ViewFrame ReferenceFrame(out float focusDepth)
        {
            string camerasPath = SplatImportCommand.FullPath(SplatImportCommand.CamerasPath(ReferenceSplat));
            if (!File.Exists(camerasPath))
            {
                throw new FileNotFoundException("没有 " + ReferenceSplat + " 的相机文件；导入时要给 " + SplatImportCommand.CamerasArgument, camerasPath);
            }

            Vector3 signs = AxisSigns(SplatImportCommand.TrainingCoordinates);
            List<SplatPlacement.CameraPose> poses = SplatPlacement.ParseCameras(File.ReadAllText(camerasPath))
                .Select(pose => SplatPlacement.ConvertAxes(pose, signs))
                .ToList();
            SplatPlacement.ViewFrame frame = SplatPlacement.AverageFrame(poses);

            // 压缩后的资产读不出位置，另读一份不压缩的，用完就丢
            GsplatAssetUncompressed data = ScriptableObject.CreateInstance<GsplatAssetUncompressed>();
            try
            {
                data.LoadFromPly(SplatImportCommand.FullPath(SplatImportCommand.PlyPath(ReferenceSplat)), null, SplatImportCommand.TrainingCoordinates);
                float[] opacities = data.Colors.Select(color => color.w).ToArray();
                focusDepth = SplatPlacement.FocusDepth(data.Positions, opacities, frame, FocusConeDegrees, FocusMinOpacity);
            }
            finally
            {
                Object.DestroyImmediate(data);
            }

            return frame;
        }

        static Vector3 AxisSigns(SourceCoordinates coordinates)
        {
            (float x, float y, float z) = GsplatUtils.AxisSigns(coordinates);
            return new Vector3(x, y, z);
        }

        static void CreateSplat(Scene scene, string name, GsplatAsset asset, SplatPlacement.Placement placement)
        {
            GameObject splat = new GameObject(name);
            SceneManager.MoveGameObjectToScene(splat, scene);
            splat.transform.SetPositionAndRotation(placement.Position, placement.Rotation);
            splat.transform.localScale = Vector3.one * placement.Scale;

            GsplatRenderer renderer = splat.AddComponent<GsplatRenderer>();
            renderer.GsplatAsset = asset;
            renderer.SHDegree = 3;
            renderer.GammaToLinear = false;

            // 插件在 Inspector 里指定资产时记下它的 GUID，重新导入后靠它刷新；脚本赋值时照样记上
            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long _))
            {
                SerializedObject serialized = new SerializedObject(renderer);
                serialized.FindProperty(AssetGuidProperty).stringValue = guid;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        static XROrigin CreateXrOrigin(Scene scene)
        {
            string path = AssetDatabase.GUIDToAssetPath(XrOriginPrefabGuid);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                throw new InvalidOperationException("找不到 XR Origin 预制体，GUID " + XrOriginPrefabGuid);
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            XROrigin origin = instance.GetComponent<XROrigin>();
            origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;

            // 只看不走：VIVE 手柄的触控板默认绑着移动和转向，全部移动方式都关掉
            foreach (LocomotionProvider provider in instance.GetComponentsInChildren<LocomotionProvider>(true))
            {
                provider.enabled = false;
            }

            return origin;
        }
    }
}
