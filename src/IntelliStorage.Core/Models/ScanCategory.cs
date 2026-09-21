namespace IntelliStorage.Core.Models;

[Flags]
public enum ScanCategory
{
    None = 0,
    Other = 1 << 0,
    Temp = 1 << 1,
    LargeFile = 1 << 2,
    StaleFile = 1 << 3,
    Duplicate = 1 << 4,
    Downloaded = 1 << 5,
}
