namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 运行时交给 FrameColumns 的一个设备控件：角色、相对设备的控件路径、是否叶子、值类型和它读的那段状态
    /// 由 XrDeviceSampler 从 Input System 的控件取出，FrameColumns 据此选列和去重
    /// </summary>
    public readonly struct ControlDescriptor
    {
        public ControlDescriptor(
            string role,
            string path,
            bool isLeaf,
            bool isNumeric,
            ColumnValueType valueType,
            uint stateByteOffset,
            uint stateBitOffset,
            uint stateSizeInBits)
        {
            Role = role;
            Path = path;
            IsLeaf = isLeaf;
            IsNumeric = isNumeric;
            ValueType = valueType;
            StateByteOffset = stateByteOffset;
            StateBitOffset = stateBitOffset;
            StateSizeInBits = stateSizeInBits;
        }

        /// <summary>
        /// hmd、left 或 right，见 FrameColumns 的角色常量
        /// </summary>
        public string Role { get; }

        /// <summary>
        /// 相对设备的控件路径，例如 devicePosition/x
        /// </summary>
        public string Path { get; }

        public bool IsLeaf { get; }

        public bool IsNumeric { get; }

        public ColumnValueType ValueType { get; }

        public uint StateByteOffset { get; }

        public uint StateBitOffset { get; }

        public uint StateSizeInBits { get; }
    }
}
