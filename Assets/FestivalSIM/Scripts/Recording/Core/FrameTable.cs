using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 按列命名的数值表，帧表、手部表和视频索引表都用它
    /// 值一律存 double，按块扩容：追加一行只在新开一块时分配内存
    /// </summary>
    public sealed class FrameTable
    {
        public const int DefaultChunkRows = 512;

        readonly ColumnSpec[] _columns;
        readonly ReadOnlyCollection<ColumnSpec> _columnsView;
        readonly Dictionary<string, int> _indexByName;
        readonly List<double[]> _chunks = new List<double[]>();
        readonly int _chunkRows;
        int _rowCount;

        public FrameTable(IReadOnlyList<ColumnSpec> columns, int chunkRows = DefaultChunkRows)
        {
            if (columns == null)
            {
                throw new ArgumentNullException(nameof(columns));
            }

            if (columns.Count == 0)
            {
                throw new ArgumentException("数值表至少要有一列", nameof(columns));
            }

            if (chunkRows <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(chunkRows), chunkRows, "每块行数要大于 0");
            }

            _columns = new ColumnSpec[columns.Count];
            _indexByName = new Dictionary<string, int>(columns.Count, StringComparer.Ordinal);
            for (int i = 0; i < columns.Count; i++)
            {
                ColumnSpec column = columns[i];
                if (column.Name == null)
                {
                    throw new ArgumentException("第 " + i + " 列没有列名", nameof(columns));
                }

                if (_indexByName.ContainsKey(column.Name))
                {
                    throw new ArgumentException("列名重复：" + column.Name, nameof(columns));
                }

                _columns[i] = column;
                _indexByName.Add(column.Name, i);
            }

            _columnsView = Array.AsReadOnly(_columns);
            _chunkRows = chunkRows;
        }

        public IReadOnlyList<ColumnSpec> Columns => _columnsView;

        public int ColumnCount => _columns.Length;

        public int RowCount => _rowCount;

        /// <summary>
        /// 列名对应的列号，没有这一列时返回 -1
        /// </summary>
        public int IndexOf(string name)
        {
            if (name != null && _indexByName.TryGetValue(name, out int index))
            {
                return index;
            }

            return -1;
        }

        /// <summary>
        /// 追加一行并返回它的存储，各列预填 NaN，调用方按列号写值
        /// 返回的 Span 只在下一次追加之前写
        /// </summary>
        public Span<double> AppendRow()
        {
            int chunkIndex = _rowCount / _chunkRows;
            int rowInChunk = _rowCount % _chunkRows;
            if (chunkIndex == _chunks.Count)
            {
                _chunks.Add(new double[_chunkRows * _columns.Length]);
            }

            Span<double> row = new Span<double>(_chunks[chunkIndex], rowInChunk * _columns.Length, _columns.Length);
            row.Fill(double.NaN);
            _rowCount++;
            return row;
        }

        public double Get(int row, int column)
        {
            CheckCell(row, column);
            return _chunks[row / _chunkRows][(row % _chunkRows) * _columns.Length + column];
        }

        public void Set(int row, int column, double value)
        {
            CheckCell(row, column);
            _chunks[row / _chunkRows][(row % _chunkRows) * _columns.Length + column] = value;
        }

        /// <summary>
        /// 把一列复制成新数组，给统计和测试用，不在每帧路径上调用
        /// </summary>
        public double[] CopyColumn(int column)
        {
            if (column < 0 || column >= _columns.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(column), column, "列号超出范围");
            }

            double[] values = new double[_rowCount];
            for (int row = 0; row < _rowCount; row++)
            {
                values[row] = _chunks[row / _chunkRows][(row % _chunkRows) * _columns.Length + column];
            }

            return values;
        }

        void CheckCell(int row, int column)
        {
            if (row < 0 || row >= _rowCount)
            {
                throw new ArgumentOutOfRangeException(nameof(row), row, "行号超出范围");
            }

            if (column < 0 || column >= _columns.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(column), column, "列号超出范围");
            }
        }
    }
}
