using IntelliStorage.Core.Formatting;

namespace IntelliStorage.Core.Tests;

public class ByteSizeFormatterTests
{
    [Theory]
    [InlineData(500, "500 B")]
    [InlineData(2048, "2 KB")]
    [InlineData(1_572_864, "1.5 MB")]
    public void Format_ProducesExpectedOutput(long bytes, string expected)
    {
        Assert.Equal(expected, ByteSizeFormatter.Format(bytes));
    }
}
