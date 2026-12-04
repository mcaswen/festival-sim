using System;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;

namespace FestivalSIM.Recording.EditorTools
{
    /// <summary>
    /// 生成录制场景 Scenes/Dev/GestureRecording.unity：XR Origin（不能移动）、地面、灯光、目标小球和录制物体
    /// 工具是场景的来源，场景出错时改这里重新生成，不在 Editor 里手改；不烘焙光照
    /// </summary>
    public static class GestureRecordingSceneBuilder
    {
        public const string ScenePath = "Assets/FestivalSIM/Scenes/Dev/GestureRecording.unity";

        // XRI Starter Assets 的 XR Origin (XR Rig) 预制体
        const string XrOriginPrefabGuid = "f6336ac4ac8b4d34bc5072418cdc62a0";

        static readonly Vector3 TargetPosition = new Vector3(0f, 1.2f, 0.6f);
        const float TargetDiameter = 0.12f;
        // 头显提示放在相机前 0.5 米，比 0.6 米外的目标小球近，不会被它挡住
        static readonly Vector3 HeadsetHintOffset = new Vector3(0f, -0.15f, 0.5f);

        // 头显提示的画布：1200×120 像素、缩放 0.0005，约 0.6 米宽；Unity 内置字体遇到中文会借用系统字体
        static readonly Vector2 HeadsetHintSize = new Vector2(1200f, 120f);
        const float HeadsetHintScale = 0.0005f;
        const int HeadsetHintFontSize = 48;
        const int HeadsetHintPadding = 24;
        static readonly Color HeadsetHintBackground = new Color(0f, 0f, 0f, 0.6f);
        const string BuiltinFontName = "LegacyRuntime.ttf";

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Recording.EditorTools.GestureRecordingSceneBuilder.BuildBatch
        /// </summary>
        public static void BuildBatch()
        {
            int exitCode = 1;
            try
            {
                Build();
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
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Material defaultMaterial = GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.defaultMaterial : null;

            CreateLight();
            CreatePrimitive(PrimitiveType.Plane, "Ground", Vector3.zero, new Vector3(2f, 1f, 2f), defaultMaterial);
            GameObject target = CreatePrimitive(PrimitiveType.Sphere, "Target", TargetPosition, Vector3.one * TargetDiameter, defaultMaterial);
            XROrigin origin = CreateXrOrigin(scene);
            new GameObject("XR Interaction Manager").AddComponent<XRInteractionManager>();
            Text hint = CreateHeadsetHint(origin.Camera.transform);
            CreateRecorder(target.transform, hint);

            EnsureFolder("Assets/FestivalSIM/Scenes");
            EnsureFolder("Assets/FestivalSIM/Scenes/Dev");
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                throw new InvalidOperationException("保存场景失败：" + ScenePath);
            }

            Debug.Log("[GestureRecordingSceneBuilder] 已生成 " + ScenePath);
        }

        static void CreateLight()
        {
            GameObject lightObject = new GameObject("Directional Light");
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.lightmapBakeType = LightmapBakeType.Realtime;
            light.shadows = LightShadows.Soft;
        }

        static GameObject CreatePrimitive(PrimitiveType type, string name, Vector3 position, Vector3 scale, Material material)
        {
            GameObject primitive = GameObject.CreatePrimitive(type);
            primitive.name = name;
            primitive.transform.position = position;
            primitive.transform.localScale = scale;
            if (material != null)
            {
                primitive.GetComponent<Renderer>().sharedMaterial = material;
            }

            return primitive;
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

            // VIVE 手柄的触控板默认绑着移动和转向，测试者一碰就会动；全部移动方式都关掉
            foreach (LocomotionProvider provider in instance.GetComponentsInChildren<LocomotionProvider>(true))
            {
                provider.enabled = false;
            }

            return origin;
        }

        static Text CreateHeadsetHint(Transform cameraTransform)
        {
            GameObject canvasObject = new GameObject("Headset Hint", typeof(RectTransform), typeof(Canvas));
            RectTransform canvasTransform = canvasObject.GetComponent<RectTransform>();
            canvasTransform.SetParent(cameraTransform, false);
            canvasTransform.localPosition = HeadsetHintOffset;
            canvasTransform.localScale = Vector3.one * HeadsetHintScale;
            canvasTransform.sizeDelta = HeadsetHintSize;
            canvasObject.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;

            // 文字下面垫一块随文字长短伸缩的深色半透明底：Gamma 色彩空间下地面很亮，黄字直接落在地面上看不清
            GameObject backgroundObject = new GameObject("Background", typeof(RectTransform));
            RectTransform backgroundTransform = backgroundObject.GetComponent<RectTransform>();
            backgroundTransform.SetParent(canvasTransform, false);
            Image background = backgroundObject.AddComponent<Image>();
            background.color = HeadsetHintBackground;
            background.raycastTarget = false;
            HorizontalLayoutGroup layout = backgroundObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(HeadsetHintPadding, HeadsetHintPadding, HeadsetHintPadding / 3, HeadsetHintPadding / 3);
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            ContentSizeFitter fitter = backgroundObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            GameObject textObject = new GameObject("Text", typeof(RectTransform));
            textObject.GetComponent<RectTransform>().SetParent(backgroundTransform, false);
            Text text = textObject.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>(BuiltinFontName);
            text.fontSize = HeadsetHintFontSize;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.color = new Color(1f, 0.9f, 0.3f);
            text.text = "准备好";
            return text;
        }

        static void CreateRecorder(Transform target, Text hint)
        {
            GameObject recorderObject = new GameObject("Gesture Recorder");
            MicrophoneCapture microphone = recorderObject.AddComponent<MicrophoneCapture>();
            HeadsetCameraCapture headsetCamera = recorderObject.AddComponent<HeadsetCameraCapture>();
            GestureRecorder recorder = recorderObject.AddComponent<GestureRecorder>();
            RecorderStatusView view = recorderObject.AddComponent<RecorderStatusView>();
            RecorderSelfTest selfTest = recorderObject.AddComponent<RecorderSelfTest>();

            SetReference(recorder, "_microphone", microphone);
            SetReference(recorder, "_camera", headsetCamera);
            SetReference(recorder, "_target", target);
            SetReference(view, "_recorder", recorder);
            SetReference(view, "_headsetText", hint);
            SetReference(selfTest, "_recorder", recorder);
        }

        static void SetReference(UnityEngine.Object owner, string field, UnityEngine.Object value)
        {
            SerializedObject serialized = new SerializedObject(owner);
            SerializedProperty property = serialized.FindProperty(field);
            if (property == null)
            {
                throw new InvalidOperationException(owner.GetType().Name + " 没有序列化字段 " + field);
            }

            property.objectReferenceValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            int slash = folder.LastIndexOf('/');
            AssetDatabase.CreateFolder(folder.Substring(0, slash), folder.Substring(slash + 1));
        }
    }
}
