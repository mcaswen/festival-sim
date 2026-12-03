namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// meta.csv 里约定的键名，运行时写、概况和以后的读取方读，都用这里的常量
    /// 每台设备、每个摄像头的键按前缀拼出，例如 device.left.layout
    /// </summary>
    public static class TakeMetaKeys
    {
        public const string TakeName = "take_name";
        public const string Label = "label";
        public const string LabelDescription = "label_description";
        public const string LabelTable = "label_table";
        public const string StartedAt = "started_at";
        public const string StopReason = "stop_reason";
        public const string Duration = "duration";
        public const string Repetitions = "repetitions";
        public const string SelfTest = "self_test";
        public const string Practice = "practice";
        public const string BuildInfo = "build_info";
        public const string ApplicationVersion = "app.unity_version";

        public const string RefreshRate = "display.refresh_rate";
        public const string EyeTextureWidth = "display.eye_texture_width";
        public const string EyeTextureHeight = "display.eye_texture_height";

        public const string XrLoaderInitialized = "xr.loader_initialized";
        public const string XrLoaderName = "xr.loader";
        public const string XrRuntimeName = "xr.runtime_name";
        public const string XrRuntimeVersion = "xr.runtime_version";
        public const string XrTrackingOrigin = "xr.tracking_origin";

        public const string DevicePrefix = "device.";
        public const string DeviceLayoutSuffix = ".layout";
        public const string DeviceProductSuffix = ".product";
        public const string DeviceInterfaceSuffix = ".interface";

        public const string MicStatus = "mic.status";
        public const string MicDevice = "mic.device";
        public const string MicSampleRate = "mic.sample_rate";
        public const string MicChannels = "mic.channels";
        public const string MicAvailable = "mic.available";
        public const string MicSamplesOverwritten = "mic.overwritten";

        public const string CameraStatus = "camera.status";
        public const string CameraDevice = "camera.device";
        public const string CameraWidth = "camera.width";
        public const string CameraHeight = "camera.height";
        public const string CameraRequested = "camera.requested";
        public const string CameraMaxCaptureFps = "camera.max_capture_fps";
        public const string CameraMeasuredFps = "camera.measured_fps";
        public const string CameraVerticallyMirrored = "camera.vertically_mirrored";
        public const string CameraJpegQuality = "camera.jpeg_quality";
        public const string CameraAvailable = "camera.available";
        public const string VideoWritten = "video.written";
        public const string VideoDropped = "video.dropped";
        public const string VideoFailed = "video.failed";

        public const string HandsStatus = "hands.status";

        public const string TargetPosition = "target.position";
        public const string TargetRotation = "target.rotation";
    }
}
