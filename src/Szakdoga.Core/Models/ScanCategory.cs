namespace Szakdoga.Core.Models;

[Flags]
public enum ScanCategory
{
    None = 0,
    Temp = 1 << 0,
    LargeFile = 1 << 1,
    StaleFile = 1 << 2,
    Other = 1 << 3,
}
