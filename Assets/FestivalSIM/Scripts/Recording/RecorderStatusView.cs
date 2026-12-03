using System.Globalization;
using System.Text;
using FestivalSIM.Recording.Core;
using UnityEngine;
using UnityEngine.UI;

namespace FestivalSIM.Recording
{
    /// <summary>
    /// 给操作员的桌面状态（IMGUI，只画在电脑窗口上，不进头显）和头显里给测试者的一行中文提示
    /// 桌面分三块：顶部是在不在录和上一段检查，底部是设备状态和按键说明，中间留给画面
    /// 只读 GestureRecorder 的状态；文字在状态变化时立即重建，计时和电平每秒刷新 4 次
    /// </summary>
    public sealed class RecorderStatusView : MonoBehaviour
    {
        const double RefreshInterval = 0.25;
        const double NoticeSeconds = 6;
        const int LevelBarLength = 10;
        const float Margin = 16f;
        const float Padding = 12f;

        const string Green = "#5CE07A";
        const string Red = "#FF5A4F";
        const string Yellow = "#FFD54A";
        const string Grey = "#AEB6BF";

        const string KeysLine = "按键　R 开始 / 停止录制　　1～9、0 选动作（空闲时）　　空格 标记做完一次　　M 换麦克风　　C 换摄像头";

        [SerializeField]
        GestureRecorder _recorder;

        [SerializeField, Tooltip("头显里给测试者看的一行中文提示；UGUI 文字借用系统字体显示中文")]
        Text _headsetText;

        readonly StringBuilder _builder = new StringBuilder(1024);
        string _header = string.Empty;
        string _check = string.Empty;
        string _details = string.Empty;
        string _notice = string.Empty;
        string _devices = string.Empty;
        string _names = string.Empty;
        string _location = string.Empty;
        string _labels;
        string _headsetLine = string.Empty;
        bool _focusWarning;
        int _lastStatusVersion = -1;
        int _lastSaveVersion = -1;
        double _nextRefresh;
        double _noticeUntil;
        string _recentNotice = string.Empty;

        GUIStyle _bigStyle;
        GUIStyle _normalStyle;
        GUIStyle _smallStyle;
        GUIStyle _warningStyle;
        GUIStyle _panelStyle;
        Texture2D _panelTexture;
        int _styleScreenHeight;

        void Update()
        {
            if (_recorder == null || !_recorder.IsReady)
            {
                return;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            RecorderStatus status = _recorder.Status;
            int saveVersion = _recorder.SaveVersion;
            bool statusChanged = status.Version != _lastStatusVersion;
            bool changed = statusChanged || saveVersion != _lastSaveVersion || _focusWarning == _recorder.Focused;
            if (!changed && now < _nextRefresh)
            {
                return;
            }

            // 只有要留意的提示（被拒绝、自动结束）才显示，普通确认和顶部那一行重复
            if (statusChanged)
            {
                _recentNotice = status.NoticeNeedsAttention ? status.Notice ?? string.Empty : string.Empty;
                _noticeUntil = now + NoticeSeconds;
            }

            _lastStatusVersion = status.Version;
            _lastSaveVersion = saveVersion;
            _focusWarning = !_recorder.Focused;
            _nextRefresh = now + RefreshInterval;
            BuildTexts(status, now);
            BuildHeadsetLine(status, now);
        }

        void OnDestroy()
        {
            if (_panelTexture != null)
            {
                Destroy(_panelTexture);
            }
        }

        void OnGUI()
        {
            if (_header.Length == 0)
            {
                return;
            }

            EnsureStyles();
            float width = Screen.width - 2 * Margin;
            float y = Margin;
            if (_focusWarning)
            {
                GUI.Label(new Rect(Margin, y, width, _warningStyle.lineHeight + 4), "窗口没有焦点：按键无效，先用鼠标点一下这个窗口", _warningStyle);
                y += _warningStyle.lineHeight + 8;
            }

            // 顶部：在不在录、上一段检查
            float topHeight = 2 * Padding + LineHeight(_bigStyle) + LineHeight(_normalStyle) + (_details.Length > 0 ? LineHeight(_smallStyle) : 0);
            Rect top = new Rect(Margin, y, width, topHeight);
            GUI.Box(top, GUIContent.none, _panelStyle);
            float lineY = top.y + Padding;
            lineY = DrawLine(top, lineY, _header, _bigStyle);
            lineY = DrawLine(top, lineY, _check, _normalStyle);
            if (_details.Length > 0)
            {
                DrawLine(top, lineY, _details, _smallStyle);
            }

            y += topHeight + 8;

            if (_notice.Length > 0)
            {
                Rect notice = new Rect(Margin, y, width, 2 * Padding + LineHeight(_normalStyle));
                GUI.Box(notice, GUIContent.none, _panelStyle);
                DrawLine(notice, notice.y + Padding, _notice, _normalStyle);
            }

            // 底部：设备状态和按键说明
            float bottomHeight = 2 * Padding + LineHeight(_normalStyle) + 4 * LineHeight(_smallStyle);
            Rect bottom = new Rect(Margin, Screen.height - Margin - bottomHeight, width, bottomHeight);
            GUI.Box(bottom, GUIContent.none, _panelStyle);
            lineY = bottom.y + Padding;
            lineY = DrawLine(bottom, lineY, _devices, _normalStyle);
            lineY = DrawLine(bottom, lineY, _names, _smallStyle);
            lineY = DrawLine(bottom, lineY, _location, _smallStyle);
            lineY = DrawLine(bottom, lineY, _labels, _smallStyle);
            DrawLine(bottom, lineY, KeysLine, _smallStyle);
        }

        void BuildTexts(RecorderStatus status, double now)
        {
            _header = BuildHeader(status, now);
            BuildCheck();
            _devices = BuildDevices();
            _names = BuildNames();
            _location = BuildLocation();
            _notice = BuildNotice(now);
            if (_labels == null)
            {
                _labels = BuildLabels();
            }
        }

        string BuildHeader(RecorderStatus status, double now)
        {
            _builder.Clear();
            if (status.IsRecording)
            {
                _builder.Append(Color(Red, "● 正在录制")).Append("　<b>").Append(status.Label.Description).Append("</b>　")
                    .Append(FormatTime(status.Elapsed(now))).Append(" / ").Append(FormatTime(status.MaxDurationSeconds))
                    .Append("　已标记 ").Append(status.RepetitionCount).Append(" 次");
            }
            else
            {
                _builder.Append(Color(Green, "○ 空闲")).Append("　当前动作：<b>").Append(status.Label.Description).Append("</b>")
                    .Append("　本次已录 ").Append(status.CompletedTakes).Append(" 段");
            }

            if (_recorder.IsPractice)
            {
                _builder.Append("　<size=").Append(SmallFontSize()).Append('>')
                    .Append(Color(Yellow, "练习模式（不要求头显，数据只用来练习）")).Append("</size>");
            }

            return _builder.ToString();
        }

        void BuildCheck()
        {
            TakeCheck check = _recorder.LastCheck;
            int pending = _recorder.PendingSaves;
            _builder.Clear();
            if (pending > 0)
            {
                _builder.Append(Color(Yellow, "正在保存 " + pending + " 段……")).Append("　");
            }

            if (check == null)
            {
                _builder.Append(Color(Grey, "上一段：还没有录过"));
                _check = _builder.ToString();
                _details = string.Empty;
                return;
            }

            if (check.Passed)
            {
                _builder.Append(Color(Green, "✔ 上一段合格"));
                if (check.Notes.Count > 0)
                {
                    _builder.Append("　").Append(Color(Yellow, "注意：" + string.Join("；", check.Notes)));
                }
            }
            else
            {
                _builder.Append(Color(Red, "✘ 上一段不合格：" + string.Join("；", check.Problems)));
            }

            _builder.Append("　").Append(Color(Grey, _recorder.LastCheckTake));
            _check = _builder.ToString();
            _details = Color(Grey, check.Details);
        }

        string BuildDevices()
        {
            MicrophoneCapture microphone = _recorder.MicrophoneCapture;
            HeadsetCameraCapture headsetCamera = _recorder.HeadsetCamera;
            _builder.Clear();
            _builder.Append("头显 ").Append(Mark(XrDeviceSampler.HasDevice(0)));
            _builder.Append("　　手部关节 ").Append(Mark(_recorder.HandsRunning));
            _builder.Append("　　麦克风 ").Append(Mark(microphone.IsAvailable));
            if (microphone.IsAvailable && !float.IsNaN(microphone.Rms))
            {
                int filled = Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(microphone.Rms) * LevelBarLength), 0, LevelBarLength);
                _builder.Append(' ').Append(Color(Green, new string('■', filled))).Append(Color(Grey, new string('□', LevelBarLength - filled)));
            }

            _builder.Append("　　摄像头 ").Append(Mark(headsetCamera.IsAvailable));
            if (headsetCamera.IsAvailable)
            {
                _builder.Append(' ').Append(headsetCamera.MeasuredFps.ToString("0.0", CultureInfo.InvariantCulture)).Append(" 张/秒");
            }
            else
            {
                _builder.Append(Color(Grey, "（按 C 换）"));
            }

            return _builder.ToString();
        }

        string BuildNames()
        {
            _builder.Clear();
            _builder.Append("麦克风：").Append(_recorder.MicrophoneCapture.Status);
            _builder.Append("　　摄像头：").Append(_recorder.HeadsetCamera.Status);
            return Color(Grey, _builder.ToString());
        }

        string BuildLocation()
        {
            _builder.Clear();
            _builder.Append("保存到：");
            if (_recorder.RecordingsSource == "程序旁边")
            {
                _builder.Append("程序旁边的 Recordings 文件夹");
            }
            else
            {
                _builder.Append(_recorder.RecordingsDirectory).Append("（").Append(_recorder.RecordingsSource).Append("）");
            }

            if (_recorder.LabelsSource == LabelTable.FileName)
            {
                _builder.Append("　　标签表：labels.csv");
            }

            return Color(Grey, _builder.ToString());
        }

        // 保存出错、标签表有错一直显示；其他提示（例如"开始不了"）出现后显示几秒
        string BuildNotice(double now)
        {
            string error = _recorder.LastSaveError;
            if (error != null)
            {
                return Color(Red, "保存出错：" + error);
            }

            if (_recorder.LabelsSource.StartsWith(LabelTable.FileName + " 有错", System.StringComparison.Ordinal))
            {
                return Color(Red, _recorder.LabelsSource);
            }

            if (now < _noticeUntil && _recentNotice.Length > 0)
            {
                return Color(Yellow, _recentNotice);
            }

            return string.Empty;
        }

        string BuildLabels()
        {
            _builder.Clear();
            _builder.Append("动作");
            foreach (LabelEntry entry in _recorder.Labels.Entries)
            {
                _builder.Append("　　").Append(entry.Key).Append(' ').Append(entry.Description);
            }

            return _builder.ToString();
        }

        void BuildHeadsetLine(RecorderStatus status, double now)
        {
            if (_headsetText == null)
            {
                return;
            }

            _builder.Clear();
            if (status.IsRecording)
            {
                _builder.Append("录制中　").Append(status.Label.Description).Append("　").Append(FormatTime(status.Elapsed(now)))
                    .Append("　第 ").Append(status.RepetitionCount + 1).Append(" 次");
            }
            else
            {
                _builder.Append("准备好：").Append(status.Label.Description);
            }

            string line = _builder.ToString();
            if (line != _headsetLine)
            {
                _headsetLine = line;
                _headsetText.text = line;
            }
        }

        static float DrawLine(Rect panel, float y, string text, GUIStyle style)
        {
            float height = LineHeight(style);
            GUI.Label(new Rect(panel.x + Padding, y, panel.width - 2 * Padding, height), text, style);
            return y + height;
        }

        static float LineHeight(GUIStyle style)
        {
            return style.lineHeight + 6;
        }

        void EnsureStyles()
        {
            if (_bigStyle != null && _styleScreenHeight == Screen.height)
            {
                return;
            }

            _styleScreenHeight = Screen.height;
            _bigStyle = CreateStyle(FontSize(26, 20), FontStyle.Normal, UnityEngine.Color.white);
            _normalStyle = CreateStyle(FontSize(40, 15), FontStyle.Normal, UnityEngine.Color.white);
            _smallStyle = CreateStyle(SmallFontSize(), FontStyle.Normal, UnityEngine.Color.white);
            _warningStyle = CreateStyle(FontSize(32, 18), FontStyle.Bold, new UnityEngine.Color(1f, 0.35f, 0.3f));

            if (_panelTexture == null)
            {
                _panelTexture = new Texture2D(1, 1);
                _panelTexture.SetPixel(0, 0, new UnityEngine.Color(0.08f, 0.09f, 0.11f, 0.78f));
                _panelTexture.Apply();
            }

            _panelStyle = new GUIStyle();
            _panelStyle.normal.background = _panelTexture;
        }

        // 字号按窗口高度缩放：大字约 1/26、正文 1/40、小字 1/56，窗口太小时有下限
        static int FontSize(int divisor, int minimum)
        {
            return Mathf.Max(minimum, Mathf.Max(480, Screen.height) / divisor);
        }

        static int SmallFontSize()
        {
            return FontSize(56, 12);
        }

        // 只在 OnGUI 里调用：GUI.skin 在 OnGUI 外不能用
        static GUIStyle CreateStyle(int fontSize, FontStyle fontStyle, UnityEngine.Color color)
        {
            GUIStyle style = new GUIStyle(GUI.skin.label)
            {
                fontSize = fontSize,
                fontStyle = fontStyle,
                richText = true,
                wordWrap = false,
                clipping = TextClipping.Clip,
            };
            style.normal.textColor = color;
            return style;
        }

        static string Color(string hex, string text)
        {
            return "<color=" + hex + ">" + text + "</color>";
        }

        static string Mark(bool ok)
        {
            return ok ? Color(Green, "✔") : Color(Red, "✘");
        }

        static string FormatTime(double seconds)
        {
            int total = Mathf.Max(0, (int)seconds);
            return (total / 60).ToString(CultureInfo.InvariantCulture) + ":" + (total % 60).ToString("00", CultureInfo.InvariantCulture);
        }
    }
}
