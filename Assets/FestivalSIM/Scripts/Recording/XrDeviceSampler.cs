using System;
using System.Collections.Generic;
using FestivalSIM.Recording.Core;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.XR;

namespace FestivalSIM.Recording
{
    /// <summary>
    /// 按角色找头显和两只手柄，把它们的全部数值控件录进帧表
    /// 开始录制时按 FrameColumns 的规则定列；之后每帧检查设备断开、重连和 layout 变化，再按列取值
    /// </summary>
    public sealed class XrDeviceSampler
    {
        static readonly string[] Roles = { FrameColumns.HmdRole, FrameColumns.LeftRole, FrameColumns.RightRole };

        readonly InputDevice[] _boundDevices = new InputDevice[Roles.Length];
        readonly string[] _startLayouts = new string[Roles.Length];
        readonly List<ColumnBinding> _columns = new List<ColumnBinding>();
        int _firstColumn;

        /// <summary>
        /// 一列对应的控件：角色序号、相对设备的路径，以及当前绑定的控件（设备不在时为 null）
        /// </summary>
        sealed class ColumnBinding
        {
            public int Role;
            public string Path;
            public AxisControl Axis;
            public IntegerControl Integer;
        }

        /// <summary>
        /// 这一帧设备的变化，GestureRecorder 据此记事件、结束录制
        /// </summary>
        public enum Change
        {
            None,
            Disconnected,
            Reconnected,
            LayoutChanged,
        }

        public static IReadOnlyList<string> RoleNames => Roles;

        public static InputDevice FindDevice(int role)
        {
            switch (role)
            {
                case 0:
                    return InputSystem.GetDevice<XRHMD>();
                case 1:
                    return XRController.leftHand;
                case 2:
                    return XRController.rightHand;
                default:
                    return null;
            }
        }

        public static bool HasDevice(int role)
        {
            InputDevice device = FindDevice(role);
            return device != null && device.added;
        }

        /// <summary>
        /// 开始一段录制：记下各设备的 layout、产品名，选好列，返回帧表的全部列（固定列在前）
        /// </summary>
        public List<ColumnSpec> BeginTake(TakeMeta meta)
        {
            List<ControlDescriptor> descriptors = new List<ControlDescriptor>();
            List<InputControl> controls = new List<InputControl>();
            for (int role = 0; role < Roles.Length; role++)
            {
                InputDevice device = FindDevice(role);
                _boundDevices[role] = device;
                _startLayouts[role] = device?.layout;
                WriteDeviceMeta(meta, Roles[role], device);
                if (device == null)
                {
                    continue;
                }

                foreach (InputControl control in device.allControls)
                {
                    descriptors.Add(Describe(Roles[role], device, control));
                    controls.Add(control);
                }
            }

            List<int> selected = FrameColumns.SelectDeviceControls(descriptors);
            _columns.Clear();
            foreach (int index in selected)
            {
                ColumnBinding binding = new ColumnBinding
                {
                    Role = RoleIndex(descriptors[index].Role),
                    Path = descriptors[index].Path,
                };
                Bind(binding, controls[index]);
                _columns.Add(binding);
            }

            _firstColumn = FrameColumns.FixedFrameColumns.Count;
            return FrameColumns.BuildFrameColumns(descriptors, selected);
        }

        /// <summary>
        /// 每帧在取值之前调用，最多报告一个角色的变化；roleName 是发生变化的角色
        /// layout 变了就是交互配置变了，这一段应当结束
        /// </summary>
        public Change CheckDevices(out string roleName)
        {
            for (int role = 0; role < Roles.Length; role++)
            {
                InputDevice current = FindDevice(role);
                if (current != null && !current.added)
                {
                    current = null;
                }

                InputDevice bound = _boundDevices[role];
                if (current == bound)
                {
                    continue;
                }

                roleName = Roles[role];
                if (current == null)
                {
                    _boundDevices[role] = null;
                    UnbindRole(role);
                    return Change.Disconnected;
                }

                if (_startLayouts[role] != null && current.layout != _startLayouts[role])
                {
                    _boundDevices[role] = current;
                    UnbindRole(role);
                    return Change.LayoutChanged;
                }

                _boundDevices[role] = current;
                _startLayouts[role] = current.layout;
                RebindRole(role, current);
                return Change.Reconnected;
            }

            roleName = null;
            return Change.None;
        }

        /// <summary>
        /// 把这一帧的控件值写进帧表的一行；设备不在的列保持 NaN
        /// </summary>
        public void Sample(Span<double> row)
        {
            for (int i = 0; i < _columns.Count; i++)
            {
                ColumnBinding binding = _columns[i];
                if (binding.Axis != null)
                {
                    row[_firstColumn + i] = binding.Axis.ReadValue();
                }
                else if (binding.Integer != null)
                {
                    row[_firstColumn + i] = binding.Integer.ReadValue();
                }
            }
        }

        public void EndTake()
        {
            _columns.Clear();
            Array.Clear(_boundDevices, 0, _boundDevices.Length);
            Array.Clear(_startLayouts, 0, _startLayouts.Length);
        }

        static ControlDescriptor Describe(string role, InputDevice device, InputControl control)
        {
            bool isInteger = control is IntegerControl;
            bool isNumeric = isInteger || control is AxisControl;
            return new ControlDescriptor(
                role,
                RelativePath(device, control),
                control.children.Count == 0,
                isNumeric,
                isInteger ? ColumnValueType.Int : ColumnValueType.Float,
                control.stateBlock.byteOffset,
                control.stateBlock.bitOffset,
                control.stateBlock.sizeInBits);
        }

        static string RelativePath(InputDevice device, InputControl control)
        {
            string prefix = device.path + "/";
            return control.path.StartsWith(prefix, StringComparison.Ordinal) ? control.path.Substring(prefix.Length) : control.name;
        }

        static void Bind(ColumnBinding binding, InputControl control)
        {
            binding.Integer = control as IntegerControl;
            binding.Axis = binding.Integer == null ? control as AxisControl : null;
        }

        void UnbindRole(int role)
        {
            foreach (ColumnBinding binding in _columns)
            {
                if (binding.Role == role)
                {
                    binding.Axis = null;
                    binding.Integer = null;
                }
            }
        }

        void RebindRole(int role, InputDevice device)
        {
            foreach (ColumnBinding binding in _columns)
            {
                if (binding.Role == role)
                {
                    Bind(binding, device.TryGetChildControl(binding.Path));
                }
            }
        }

        static int RoleIndex(string role)
        {
            return Array.IndexOf(Roles, role);
        }

        static void WriteDeviceMeta(TakeMeta meta, string role, InputDevice device)
        {
            string prefix = TakeMetaKeys.DevicePrefix + role;
            meta.Set(prefix + TakeMetaKeys.DeviceLayoutSuffix, device == null ? "missing" : device.layout);
            meta.Set(prefix + TakeMetaKeys.DeviceProductSuffix, device == null ? string.Empty : device.description.product ?? string.Empty);
            meta.Set(prefix + TakeMetaKeys.DeviceInterfaceSuffix, device == null ? string.Empty : device.description.interfaceName ?? string.Empty);
        }
    }
}
