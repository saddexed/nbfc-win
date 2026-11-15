namespace FanControl.Presentation.Tests;

public class ListFilterTests
{
    private static readonly string[] Configs =
    [
        "HP Pavilion Gaming Laptop 15-ec2xxx",
        "HP Envy x360 15",
        "Lenovo ThinkPad T440",
        "Acer Aspire 7",
    ];

    [Theory]
    [InlineData("", 4)]
    [InlineData("   ", 4)]
    [InlineData("hp", 2)]
    [InlineData("15 hp", 2)]          // words in any order
    [InlineData("pavilion ec2", 1)]
    [InlineData("hp thinkpad", 0)]     // every word must match
    [InlineData("ASPIRE", 1)]
    public void MatchesEveryWord(string query, int expected) => Assert.Equal(expected, ListFilter.Apply(Configs, query).Count);

    [Fact]
    public void NullQueryMatchesAll() => Assert.True(ListFilter.Matches("anything", null));
}
