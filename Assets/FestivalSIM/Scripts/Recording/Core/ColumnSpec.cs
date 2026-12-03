using System;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 数值表的一列：列名和值类型
    /// 由 FrameColumns 生成，FrameTable 按它建表，TakeWriter 按值类型写数字
    /// </summary>
    public readonly struct ColumnSpec : IEquatable<ColumnSpec>
    {
        const string FloatTypeName = "float";
        const string IntTypeName = "int";
        const string DoubleTypeName = "double";

        public ColumnSpec(string name, ColumnValueType type)
        {
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException("列名不能为空", nameof(name));
            }

            Name = name;
            Type = type;
        }

        public string Name { get; }

        public ColumnValueType Type { get; }

        /// <summary>
        /// 值类型在 meta.csv 里的写法
        /// </summary>
        public static string TypeName(ColumnValueType type)
        {
            switch (type)
            {
                case ColumnValueType.Float:
                    return FloatTypeName;
                case ColumnValueType.Int:
                    return IntTypeName;
                case ColumnValueType.Double:
                    return DoubleTypeName;
                default:
                    throw new ArgumentOutOfRangeException(nameof(type), type, "未知的值类型");
            }
        }

        public static bool TryParseTypeName(string text, out ColumnValueType type)
        {
            switch (text)
            {
                case FloatTypeName:
                    type = ColumnValueType.Float;
                    return true;
                case IntTypeName:
                    type = ColumnValueType.Int;
                    return true;
                case DoubleTypeName:
                    type = ColumnValueType.Double;
                    return true;
                default:
                    type = ColumnValueType.Float;
                    return false;
            }
        }

        public bool Equals(ColumnSpec other)
        {
            return string.Equals(Name, other.Name, StringComparison.Ordinal) && Type == other.Type;
        }

        public override bool Equals(object obj)
        {
            return obj is ColumnSpec other && Equals(other);
        }

        public override int GetHashCode()
        {
            int nameHash = Name == null ? 0 : StringComparer.Ordinal.GetHashCode(Name);
            return unchecked(nameHash * 397) ^ (int)Type;
        }

        public override string ToString()
        {
            return Name + ":" + TypeName(Type);
        }
    }
}
