namespace AepSharp.Tests;

public class ProjectTests
{
    [Theory]
    [InlineData("data/ExEn-js.aep", "javascript-1.0")]
    [InlineData("data/ExEn-es.aep", "extendscript")]
    public void ExpressionEngine_ParsedCorrectly(string path, string expected)
    {
        var project = AepProject.Open(path);
        Assert.Equal(expected, project.ExpressionEngine);
    }

    [Theory]
    [InlineData("data/BPC-8.aep", BitsPerChannel.Bpc8)]
    [InlineData("data/BPC-16.aep", BitsPerChannel.Bpc16)]
    [InlineData("data/BPC-32.aep", BitsPerChannel.Bpc32)]
    public void BitDepth_ParsedCorrectly(string path, BitsPerChannel expected)
    {
        var project = AepProject.Open(path);
        Assert.Equal(expected, project.Depth);
    }

    // Items is the parser's table, which Save never writes back: a caller must not be able to change it, even by
    // casting it back to a dictionary.
    [Fact]
    public void ItemsCannotBeChangedThroughACast()
    {
        var project = AepProject.Open("data/BPC-8.aep");
        var count = project.Items.Count;

        Assert.False(project.Items is Dictionary<uint, AepItem>);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<uint, AepItem>)project.Items).Clear());
        Assert.Equal(count, project.Items.Count);
    }
}
