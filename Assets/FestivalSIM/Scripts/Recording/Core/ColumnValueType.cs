namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 数值表里一列的值类型，决定写盘时用哪种数字格式
    /// 内存里不论哪种类型都存 double
    /// </summary>
    public enum ColumnValueType
    {
        Float,
        Int,
        Double,
    }
}
