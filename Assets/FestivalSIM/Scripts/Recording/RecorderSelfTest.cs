using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FestivalSIM.Recording.Core;
using UnityEngine;

namespace FestivalSIM.Recording
{
    /// <summary>
    /// 不接头显的自检：命令行带 -recorderSelfTest 秒数时，帧率设 90，自动录一段、等写完、读回核对，按结果退出
    /// 再带 -selfTestScreenshots 目录时，在空闲、录制中、存盘后各截一张整个窗口，用来核对桌面状态和画面
    /// 没带 -recorderSelfTest 时什么也不做
    /// </summary>
    public sealed class RecorderSelfTest : MonoBehaviour
    {
        public const string Argument = "-recorderSelfTest";
        public const string ScreenshotArgument = "-selfTestScreenshots";

        const int TargetFrameRate = 90;
        const float WarmupSeconds = 1f;
        const float SaveTimeoutSeconds = 60f;
        const double FrameTolerance = 0.1;

        // 存盘后等显示组件刷新文字（它每 0.25 秒刷新一次）再截图
        const float ViewRefreshSeconds = 0.6f;

        [SerializeField]
        GestureRecorder _recorder;

        float _seconds;
        string _screenshotDirectory;

        void Awake()
        {
            if (!RecordingLocations.TryGetArgument(Argument, out string text)
                || !float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _seconds)
                || _seconds <= 0)
            {
                enabled = false;
                return;
            }

            // 要在 GestureRecorder.Start 建状态机之前说明不要求设备
            _recorder.PrepareForSelfTest();
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = TargetFrameRate;
            if (RecordingLocations.TryGetArgument(ScreenshotArgument, out string directory))
            {
                _screenshotDirectory = Path.GetFullPath(directory);
                Directory.CreateDirectory(_screenshotDirectory);
            }
        }

        IEnumerator Start()
        {
            yield return new WaitForSecondsRealtime(WarmupSeconds);
            yield return Capture("1-idle");
            if (!_recorder.StartTakeForSelfTest())
            {
                Finish(false, "开始不了：" + _recorder.Status.Notice + " " + _recorder.LastSaveError);
                yield break;
            }

            string folder = _recorder.CurrentTakeFolder;
            yield return new WaitForSecondsRealtime(_seconds / 2);
            yield return Capture("2-recording");
            yield return new WaitForSecondsRealtime(_seconds / 2);
            _recorder.StopTakeForSelfTest();

            float deadline = Time.realtimeSinceStartup + SaveTimeoutSeconds;
            while (_recorder.PendingSaves > 0 && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            if (_recorder.PendingSaves > 0)
            {
                Finish(false, "等写盘超时：" + folder);
                yield break;
            }

            if (_recorder.LastSaveError != null)
            {
                Finish(false, _recorder.LastSaveError);
                yield break;
            }

            if (_screenshotDirectory != null)
            {
                yield return new WaitForSecondsRealtime(ViewRefreshSeconds);
                yield return Capture("3-saved");
            }

            Verify(folder);
        }

        // 截图在这一帧画完时才写文件，等两帧再往下走
        IEnumerator Capture(string name)
        {
            if (_screenshotDirectory == null)
            {
                yield break;
            }

            string path = Path.Combine(_screenshotDirectory, name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            yield return null;
            yield return null;
            Debug.Log("[RecorderSelfTest] 截图 " + path);
        }

        void Verify(string folder)
        {
            Take take;
            try
            {
                take = TakeReader.Read(folder);
            }
            catch (Exception exception)
            {
                Finish(false, "读不回：" + exception.Message);
                return;
            }

            int expected = Mathf.RoundToInt(_seconds * TargetFrameRate);
            int frames = take.Frames.RowCount;
            bool framesOk = Math.Abs(frames - expected) <= expected * FrameTolerance;
            string message = "文件夹 " + folder
                + "；帧数 " + frames + "（期望约 " + expected + "）"
                + "；列数 " + take.Frames.ColumnCount
                + "；XR 初始化 " + take.Meta.GetOrDefault(TakeMetaKeys.XrLoaderInitialized, "?")
                + "；麦克风 " + take.Meta.GetOrDefault(TakeMetaKeys.MicStatus, "?")
                + "；声音 " + (take.Audio == null ? "无" : take.Audio.FrameCount + " 个样本")
                + "；摄像头 " + take.Meta.GetOrDefault(TakeMetaKeys.CameraStatus, "?")
                + "；画面 " + (take.Video == null ? "无" : take.Video.RowCount + " 张")
                + "；手部数据 " + take.Meta.GetOrDefault(TakeMetaKeys.HandsStatus, "?");
            Finish(framesOk, message);
        }

        static void Finish(bool passed, string message)
        {
            if (passed)
            {
                Debug.Log("[RecorderSelfTest] 通过：" + message);
            }
            else
            {
                Debug.LogError("[RecorderSelfTest] 失败：" + message);
            }

            Application.Quit(passed ? 0 : 1);
        }
    }
}
