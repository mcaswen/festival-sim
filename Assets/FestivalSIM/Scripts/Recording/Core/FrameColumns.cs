using System;
using System.Collections.Generic;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 帧表、手部表和视频索引表的列约定：固定列名、由设备控件生成列名、选列和排序
    /// 采样器、TakeSummary 和以后的读取方都按这里的规则找列，不写死列号
    /// </summary>
    public static class FrameColumns
    {
        public const string Time = "t";
        public const string Frame = "frame";
        public const string DeltaTime = "dt";
        public const string AppFocused = "app.focused";
        public const string MicPosition = "mic.pos";
        public const string MicRms = "mic.rms";
        public const string VideoImage = "image";

        public const string HmdRole = "hmd";
        public const string LeftRole = "left";
        public const string RightRole = "right";

        public const string IsTrackedControl = "isTracked";
        public const string DevicePositionControl = "devicePosition";

        public const string HandTracked = "tracked";
        public const string WristJoint = "wrist";

        static readonly string[] PoseComponents = { "px", "py", "pz", "rx", "ry", "rz", "rw" };

        static readonly ColumnSpec[] FixedFrameColumnArray =
        {
            new ColumnSpec(Time, ColumnValueType.Double),
            new ColumnSpec(Frame, ColumnValueType.Int),
            new ColumnSpec(DeltaTime, ColumnValueType.Float),
            new ColumnSpec(AppFocused, ColumnValueType.Int),
            new ColumnSpec(MicPosition, ColumnValueType.Int),
            new ColumnSpec(MicRms, ColumnValueType.Float),
        };

        static readonly ColumnSpec[] VideoColumnArray =
        {
            new ColumnSpec(Time, ColumnValueType.Double),
            new ColumnSpec(Frame, ColumnValueType.Int),
            new ColumnSpec(VideoImage, ColumnValueType.Int),
        };

        /// <summary>
        /// 帧表开头的固定列，设备控件的列排在它们后面
        /// </summary>
        public static IReadOnlyList<ColumnSpec> FixedFrameColumns => FixedFrameColumnArray;

        public static IReadOnlyList<ColumnSpec> VideoColumns => VideoColumnArray;

        /// <summary>
        /// 角色加控件路径，路径里的 / 换成 .，例如 right 和 trackpad/y 得到 right.trackpad.y
        /// </summary>
        public static string ColumnName(string role, string controlPath)
        {
            if (string.IsNullOrEmpty(role))
            {
                throw new ArgumentException("角色不能为空", nameof(role));
            }

            if (string.IsNullOrEmpty(controlPath))
            {
                throw new ArgumentException("控件路径不能为空", nameof(controlPath));
            }

            return role + "." + controlPath.TrimStart('/').Replace('/', '.');
        }

        public static ColumnSpec ToColumnSpec(ControlDescriptor control)
        {
            return new ColumnSpec(ColumnName(control.Role, control.Path), control.ValueType);
        }

        /// <summary>
        /// 从设备的全部控件里选出要录的列，返回控件在输入里的序号，按列的顺序排好
        /// 只留叶子数值控件；读同一段状态的别名只留路径最短的；列名重复的只留一个
        /// </summary>
        public static List<int> SelectDeviceControls(IReadOnlyList<ControlDescriptor> controls)
        {
            if (controls == null)
            {
                throw new ArgumentNullException(nameof(controls));
            }

            // 同一角色、同一段状态（字节偏移、位偏移、位数）只留一个
            Dictionary<string, int> chosenByState = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < controls.Count; i++)
            {
                ControlDescriptor control = controls[i];
                if (!control.IsLeaf || !control.IsNumeric)
                {
                    continue;
                }

                string stateKey = control.Role + "|" + control.StateByteOffset + "|" + control.StateBitOffset + "|" + control.StateSizeInBits;
                if (!chosenByState.TryGetValue(stateKey, out int chosen) || PrefersPath(control.Path, controls[chosen].Path))
                {
                    chosenByState[stateKey] = i;
                }
            }

            List<int> selected = new List<int>(chosenByState.Values);
            selected.Sort((a, b) => CompareColumns(controls[a], controls[b]));

            // 不同的状态段生成了同一个列名时，按排序后的顺序留第一个
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            List<int> result = new List<int>(selected.Count);
            foreach (int index in selected)
            {
                if (names.Add(ColumnName(controls[index].Role, controls[index].Path)))
                {
                    result.Add(index);
                }
            }

            return result;
        }

        /// <summary>
        /// 帧表的全部列：固定列加上选中的设备控件列
        /// </summary>
        public static List<ColumnSpec> BuildFrameColumns(IReadOnlyList<ControlDescriptor> controls, IReadOnlyList<int> selected)
        {
            List<ColumnSpec> columns = new List<ColumnSpec>(FixedFrameColumnArray.Length + selected.Count);
            columns.AddRange(FixedFrameColumnArray);
            foreach (int index in selected)
            {
                columns.Add(ToColumnSpec(controls[index]));
            }

            return columns;
        }

        /// <summary>
        /// 手部表的列：t、frame，然后左右手各一列整手追踪状态，再按关节各 7 个位姿分量和 1 列追踪状态
        /// </summary>
        public static List<ColumnSpec> BuildHandColumns(IReadOnlyList<string> jointNames)
        {
            if (jointNames == null)
            {
                throw new ArgumentNullException(nameof(jointNames));
            }

            List<ColumnSpec> columns = new List<ColumnSpec>(2 + 2 * (1 + jointNames.Count * (PoseComponents.Length + 1)));
            columns.Add(new ColumnSpec(Time, ColumnValueType.Double));
            columns.Add(new ColumnSpec(Frame, ColumnValueType.Int));
            foreach (string hand in new[] { LeftRole, RightRole })
            {
                columns.Add(new ColumnSpec(hand + "." + HandTracked, ColumnValueType.Int));
                foreach (string joint in jointNames)
                {
                    foreach (string component in PoseComponents)
                    {
                        columns.Add(new ColumnSpec(HandJointColumn(hand, joint, component), ColumnValueType.Float));
                    }

                    columns.Add(new ColumnSpec(HandJointColumn(hand, joint, HandTracked), ColumnValueType.Int));
                }
            }

            return columns;
        }

        /// <summary>
        /// 手部关节的列名，关节名首字母转小写，例如 left、Wrist、px 得到 left.wrist.px
        /// </summary>
        public static string HandJointColumn(string hand, string jointName, string component)
        {
            if (string.IsNullOrEmpty(jointName))
            {
                throw new ArgumentException("关节名不能为空", nameof(jointName));
            }

            string joint = char.ToLowerInvariant(jointName[0]) + jointName.Substring(1);
            return hand + "." + joint + "." + component;
        }

        /// <summary>
        /// 位姿分量的后缀：位置 px、py、pz，旋转四元数 rx、ry、rz、rw
        /// </summary>
        public static IReadOnlyList<string> PoseComponentNames => PoseComponents;

        public static int RoleOrder(string role)
        {
            switch (role)
            {
                case HmdRole:
                    return 0;
                case LeftRole:
                    return 1;
                case RightRole:
                    return 2;
                default:
                    return 3;
            }
        }

        static bool PrefersPath(string candidate, string current)
        {
            if (candidate.Length != current.Length)
            {
                return candidate.Length < current.Length;
            }

            return string.CompareOrdinal(candidate, current) < 0;
        }

        static int CompareColumns(ControlDescriptor a, ControlDescriptor b)
        {
            int byRole = RoleOrder(a.Role).CompareTo(RoleOrder(b.Role));
            if (byRole != 0)
            {
                return byRole;
            }

            int byRoleName = string.CompareOrdinal(a.Role, b.Role);
            if (byRoleName != 0)
            {
                return byRoleName;
            }

            return string.CompareOrdinal(ColumnName(a.Role, a.Path), ColumnName(b.Role, b.Path));
        }
    }
}
