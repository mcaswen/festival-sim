namespace FestivalSIM.Recording.Core
{
    /// <summary>
    /// 一个动作标签：按键（1～9、0）、标签名（写进文件夹名和 meta.csv）、给操作员看的中文说明
    /// </summary>
    public readonly struct LabelEntry
    {
        public LabelEntry(string key, string name, string description)
        {
            Key = key;
            Name = name;
            Description = description ?? string.Empty;
        }

        public string Key { get; }

        public string Name { get; }

        public string Description { get; }
    }
}
