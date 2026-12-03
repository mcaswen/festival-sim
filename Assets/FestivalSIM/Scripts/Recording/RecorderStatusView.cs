using System.Globalization;
using System.Text;
using FestivalSIM.Recording.Core;
using UnityEngine;
using UnityEngine.UI;

namespace FestivalSIM.Recording
{
    /// <summary>
    /// 给操作员的桌面状态（IMGUI，只画在电脑窗口上，不进头显）和头显里给测试者的一行中文提示
    /// 只读 GestureRecorder 的状态；文字在状态变化时立即重建，计时和电平每秒刷新 4 次
    /// </summary>
    public sealed class RecorderStatusView : MonoBehaviour
    {
        const double RefreshInterval = 0.25;
        const int LevelBarLength = 20;

        [SerializeField]
        GestureRecorder _recorder;

        [SerializeField, Tooltip("头显里给测试者看的一行中文提示；UGUI 文字借用系统字体显示中文")]
        Text _headsetText;

        readonly StringBuilder _builder = new StringBuilder(2048);
        string _panelText = string.Empty;
        string _headsetLine = string.Empty;
        int _panelLines;
        bool _focusWarning;
        int _lastStatusVersion = -1;
        int _lastSaveVersion = -1;
        double _nextRefresh;
        GUIStyle _style;
        GUIStyle _warningStyle;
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
            bool changed = status.Version != _lastStatusVersion || saveVersion != _lastSaveVersion || _focusWarning == _recorder.Focused;
            if (!changed && now < _nextRefresh)
            {
                return;
            }

            _lastStatusVersion = status.Version;
            _lastSaveVersion = saveVersion;
            _focusWarning = !_recorder.Focused;
            _nextRefresh = now + RefreshInterval;
            BuildPanel(status, now);
            BuildHeadsetLine(status, now);
        }

        void OnGUI()
        {
            if (_panelText.Length == 0)
            {
                return;
            }

            EnsureStyles();
            float lineHeight = _style.lineHeight + 2;
            float top = 10;
            if (_focusWarning)
            {
                GUI.Label(new Rect(20, top, Screen.width - 40, lineHeight * 2), "窗口没有焦点：按键无效，先用鼠标点一下这个窗口", _warningStyle);
                top += lineHeight * 2;
            }

            Rect panel = new Rect(10, top, Screen.width - 20, lineHeight * (_panelLines + 3));
            GUI.Box(panel, GUIContent.none);
            GUI.Label(new Rect(panel.x + 10, panel.y + 5, panel.width - 20, panel.height), _panelText, _style);
        }

        void BuildPanel(RecorderStatus status, double now)
        {
            _builder.Clear();
            if (_recorder.IsPractice)
            {
                _builder.Append("【练习模式：不要求头显，录下的数据只用来练习】").AppendLine();
            }

            if (status.IsRecording)
            {
                _builder.Append("● 正在录制  ").Append(RecorderSession.DescribeLabel(status.Label))
                    .Append("  ").Append(FormatTime(status.Elapsed(now))).Append(" / ").Append(FormatTime(status.MaxDurationSeconds))
                    .Append("  已标记 ").Append(status.RepetitionCount).Append(" 次重复").AppendLine();
                _builder.Append("这一段：").Append(status.TakeName).AppendLine();
            }
            else
            {
                _builder.Append("○ 空闲  当前标签：").Append(RecorderSession.DescribeLabel(status.Label))
                    .Append("  本次已录 ").Append(status.CompletedTakes).Append(" 段").AppendLine();
            }

            _builder.Append("提示：").Append(status.Notice).AppendLine();
            _builder.Append("设备：头显 ").Append(YesNo(XrDeviceSampler.HasDevice(0)))
                .Append("  手部数据 ").Append(YesNo(_recorder.HandsRunning))
                .Append("  手柄（空手录制不用）左 ").Append(YesNo(XrDeviceSampler.HasDevice(1)))
                .Append(" 右 ").Append(YesNo(XrDeviceSampler.HasDevice(2))).AppendLine();
            AppendMicrophone(_recorder.MicrophoneCapture);
            AppendCamera(_recorder.HeadsetCamera);
            _builder.Append("保存位置：").Append(_recorder.RecordingsDirectory).Append("（").Append(_recorder.RecordingsSource).Append("）").AppendLine();
            AppendSaveState();
            AppendCheck();
            _builder.Append("标签表：").Append(_recorder.LabelsSource).AppendLine();
            _builder.AppendLine();
            _builder.Append("按键：R 开始/停止录制    1～9、0 选动作（只在空闲时）    空格 标记一次重复    M 换麦克风    C 换摄像头").AppendLine();
            AppendLabelKeys();

            _panelText = _builder.ToString();
            _panelLines = CountLines(_panelText);
        }

        // 只写按键和中文说明，分两行，免得一行太长从一个标签中间折行
        void AppendLabelKeys()
        {
            int count = _recorder.Labels.Entries.Count;
            int firstLine = (count + 1) / 2;
            _builder.Append("动作：");
            for (int i = 0; i < count; i++)
            {
                if (i == firstLine)
                {
                    _builder.AppendLine().Append("　　　");
                }

                LabelEntry entry = _recorder.Labels.Entries[i];
                _builder.Append(entry.Key).Append(' ').Append(entry.Description).Append("　　");
            }

            _builder.AppendLine();
        }

        void AppendMicrophone(MicrophoneCapture microphone)
        {
            _builder.Append("麦克风：").Append(microphone.Status);
            if (microphone.IsAvailable && !float.IsNaN(microphone.Rms))
            {
                int filled = Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(microphone.Rms) * LevelBarLength), 0, LevelBarLength);
                _builder.Append("  电平 [").Append('|', filled).Append('.', LevelBarLength - filled).Append(']');
            }

            _builder.AppendLine();
        }

        void AppendCamera(HeadsetCameraCapture camera)
        {
            _builder.Append("摄像头：").Append(camera.Status);
            if (camera.IsAvailable)
            {
                _builder.Append("  ").Append(camera.Width).Append('x').Append(camera.Height)
                    .Append("  每秒 ").Append(camera.MeasuredFps.ToString("0.0", CultureInfo.InvariantCulture)).Append(" 张");
            }

            _builder.AppendLine();
        }

        void AppendSaveState()
        {
            _builder.Append("保存：");
            int pending = _recorder.PendingSaves;
            string error = _recorder.LastSaveError;
            string saved = _recorder.LastSavedFolder;
            if (pending > 0)
            {
                _builder.Append("正在保存 ").Append(pending).Append(" 段  ");
            }

            if (error != null)
            {
                _builder.Append("出错：").Append(error);
            }
            else if (saved != null)
            {
                _builder.Append("上一段已保存 ").Append(System.IO.Path.GetFileName(saved));
            }
            else if (pending == 0)
            {
                _builder.Append("还没有录过");
            }

            _builder.AppendLine();
        }

        void AppendCheck()
        {
            TakeCheck check = _recorder.LastCheck;
            if (check == null)
            {
                return;
            }

            _builder.Append("上一段检查（").Append(_recorder.LastCheckTake).Append("）：");
            if (check.Passed)
            {
                _builder.Append("合格");
                if (check.Notes.Count > 0)
                {
                    _builder.Append("（注意：").Append(string.Join("；", check.Notes)).Append("）");
                }
            }
            else
            {
                _builder.Append("不合格——").Append(string.Join("；", check.Problems));
            }

            _builder.AppendLine();
            _builder.Append("　　").Append(check.Details).AppendLine();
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

        void EnsureStyles()
        {
            if (_style != null && _styleScreenHeight == Screen.height)
            {
                return;
            }

            _styleScreenHeight = Screen.height;
            int fontSize = Mathf.Max(14, Screen.height / 48);
            _style = new GUIStyle(GUI.skin.label)
            {
                fontSize = fontSize,
                wordWrap = true,
                richText = false,
            };
            _style.normal.textColor = Color.white;
            _warningStyle = new GUIStyle(_style)
            {
                fontSize = fontSize + 6,
                fontStyle = FontStyle.Bold,
            };
            _warningStyle.normal.textColor = new Color(1f, 0.35f, 0.3f);
        }

        static string YesNo(bool value)
        {
            return value ? "有" : "没有";
        }

        static string FormatTime(double seconds)
        {
            int total = Mathf.Max(0, (int)seconds);
            return (total / 60).ToString(CultureInfo.InvariantCulture) + ":" + (total % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        static int CountLines(string text)
        {
            int lines = 1;
            foreach (char c in text)
            {
                if (c == '\n')
                {
                    lines++;
                }
            }

            return lines;
        }
    }
}
