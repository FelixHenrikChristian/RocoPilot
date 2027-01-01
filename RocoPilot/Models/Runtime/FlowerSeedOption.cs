namespace RocoPilot.Models.Runtime;

public sealed record FlowerSeedOption(int Number, string Name, bool IsLocked = false)
{
    public string DisplayName
    {
        get
        {
            var name = string.IsNullOrWhiteSpace(Name) ? "未识别名称" : Name;
            return IsLocked ? $"{Number}. {name}（未解锁）" : $"{Number}. {name}";
        }
    }
}
