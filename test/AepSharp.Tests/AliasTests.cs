using System.Buffers.Binary;
using System.Text;
using AepSharp.Footage;
using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>
/// The path record (<c>alas</c>) a replaced source is stored with: compact JSON with sorted keys, the platform of the
/// path's style, the server and share of a UNC path (D7), and the relative counts After Effects falls back to, which
/// only <c>Save(path)</c> can compute and which go into the written file only (D5, D15·8). Layout per py-aep.
/// </summary>
public class AliasTests
{
    [Theory]
    [InlineData("/Volumes/media/cta.png",
        """{"ascendcount_base":0,"ascendcount_target":0,"fullpath":"/Volumes/media/cta.png","platform":2,"server_name":"","server_volume_name":"","target_is_folder":false}""")]
    [InlineData(@"D:\media\cta.png",
        """{"ascendcount_base":0,"ascendcount_target":0,"fullpath":"D:\\media\\cta.png","platform":1,"server_name":"","server_volume_name":"","target_is_folder":false}""")]
    [InlineData(@"\\render\jobs\a\cta.png",
        """{"ascendcount_base":0,"ascendcount_target":0,"fullpath":"\\\\render\\jobs\\a\\cta.png","platform":1,"server_name":"render","server_volume_name":"jobs","target_is_folder":false}""")]
    // Windows takes either slash in a UNC path: the share ends at the first of them.
    [InlineData(@"\\render\jobs/a/cta.png",
        """{"ascendcount_base":0,"ascendcount_target":0,"fullpath":"\\\\render\\jobs/a/cta.png","platform":1,"server_name":"render","server_volume_name":"jobs","target_is_folder":false}""")]
    public void TheRecordFollowsThePathsStyle(string path, string json) =>
        Assert.Equal(json, Encoding.UTF8.GetString(FootageSource.Alias(path, 0, 0)));

    [Fact]
    public void QuotesControlsAndNonAsciiAreWrittenAsJson()
    {
        var json = Encoding.UTF8.GetString(FootageSource.Alias("/a/\"b\"\tç.png", 2, 3));
        Assert.Contains("\"ascendcount_base\":2,\"ascendcount_target\":3,", json);
        Assert.Contains("\"fullpath\":\"/a/\\\"b\\\"\\tç.png\"", json);
        using var parsed = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal("/a/\"b\"\tç.png", parsed.RootElement.GetProperty("fullpath").GetString());
    }

    [Theory]
    // py-aep's measured example: the components below the deepest shared folder, each side.
    [InlineData(@"C:\U\me\git\proj\samples\models\item\proxy.aep", @"C:\U\me\git\proj\samples\assets\image_with_alpha.png", 3, 2)]
    [InlineData(@"c:\u\ME\p.aep", @"C:\U\me\a\x.png", 1, 2)] // a Windows path compares without case
    [InlineData("/Users/me/p.aep", "/Users/me/x.png", 1, 1)]
    [InlineData("/Users/me/p.aep", "/Users/Me/x.png", 2, 2)] // a macOS path keeps it
    [InlineData("/Volumes/A/p.aep", "/Volumes/B/x.png", 0, 0)] // another volume
    [InlineData("/Users/me/p.aep", "/Volumes/B/x.png", 0, 0)]
    [InlineData(@"C:\p.aep", @"D:\x.png", 0, 0)] // another drive
    [InlineData(@"\\s\one\p.aep", @"\\s\two\x.png", 0, 0)] // another share
    [InlineData(@"\\s\one\a\p.aep", @"\\S\ONE\b\x.png", 2, 2)]
    [InlineData("/Users/me/p.aep", @"C:\Users\me\x.png", 0, 0)] // another style
    [InlineData("/Volumes/Media/p.aep", "/./Volumes/Media/x.png", 1, 1)] // "." names the folder it's in, as in PurePath
    [InlineData(@"\\s\one\a\p.aep", @"\\s\one/b/x.png", 2, 2)]
    public void RelativeCounts(string project, string target, int toProject, int toTarget) =>
        Assert.Equal((toProject, toTarget), FootageSource.RelativeCounts(project, target));

    // ---- through a project ----

    private sealed class Scratch : IDisposable
    {
        public string Folder { get; } = Directory.CreateTempSubdirectory("aepsharp-alias-").FullName;
        public void Dispose() => Directory.Delete(Folder, recursive: true);
    }

    private static string CorpusFile(string name)
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_CORPUS not set");
        return Path.Combine(folder!, name);
    }

    private static string Alas(AepProject project, uint id) =>
        Encoding.UTF8.GetString(project.Items[id].SourcePin!.SublistFind("Als2")!.FindByType("alas")!.GetBytes());

    [SkippableFact]
    public void SaveToAPathWritesTheCountsIntoTheFileOnly()
    {
        var corpus = CorpusFile("footage-precomp.aep");
        using var scratch = new Scratch();
        var media = Path.Combine(scratch.Folder, "media", "cta.png");
        Directory.CreateDirectory(Path.GetDirectoryName(media)!);
        File.WriteAllBytes(media, MediaProbeTests.Png(16, 9, 8, 2));
        var project = AepProject.Open(corpus);
        var item = project.Items.Values.Single(i => i.Name == "still.tga");
        var untouched = project.Items.Values.Single(i => i.Name == "test8x8.png");
        var untouchedAlas = Alas(project, untouched.Id);

        item.ReplaceSource(media);
        var inTree = Alas(project, item.Id);
        Assert.Contains("\"ascendcount_base\":0,\"ascendcount_target\":0,", inTree);
        using (var json = System.Text.Json.JsonDocument.Parse(inTree))
            Assert.Equal(media, json.RootElement.GetProperty("fullpath").GetString());

        var saved = Path.Combine(scratch.Folder, "projects", "job.aep");
        Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
        project.Save(saved);

        var reread = AepProject.Open(saved);
        Assert.Contains("\"ascendcount_base\":2,\"ascendcount_target\":2,", Alas(reread, item.Id)); // projects/job.aep, media/cta.png
        Assert.Equal(media, reread.Items[item.Id].SourcePath);
        Assert.Equal(untouchedAlas, Alas(reread, untouched.Id)); // only replaced items are counted
        Assert.Equal(inTree, Alas(project, item.Id)); // the tree keeps 0/0

        using var stream = new MemoryStream();
        project.Save(stream);
        stream.Position = 0;
        Assert.Contains("\"ascendcount_base\":0,\"ascendcount_target\":0,", Alas(AepProject.FromStream(stream), item.Id));
    }

    [SkippableFact]
    public void AnotherMachinesPathIsCountedOnlyInItsOwnStyle()
    {
        var corpus = CorpusFile("footage-precomp.aep");
        using var scratch = new Scratch();
        var media = Path.Combine(scratch.Folder, "cta.png");
        File.WriteAllBytes(media, MediaProbeTests.Png(16, 9, 8, 2));
        var project = AepProject.Open(corpus);
        var item = project.Items.Values.Single(i => i.Name == "still.tga");
        item.ReplaceSource(@"\\render\jobs\cta.png", media);
        var saved = Path.Combine(scratch.Folder, "job.aep");
        project.Save(saved);
        var alas = Alas(AepProject.Open(saved), item.Id);
        Assert.Contains("\"ascendcount_base\":0,\"ascendcount_target\":0,", alas); // a macOS project, a UNC path
        Assert.Contains("\"server_name\":\"render\",\"server_volume_name\":\"jobs\"", alas);
    }

    [Fact]
    public void TheWriterSubstitutesBytesInTheOutputOnly()
    {
        var block = new RifxBlock { Type = "alas", Size = 2, Data = "{}"u8.ToArray() };
        var root = new RifxList { Identifier = "Egg!" };
        root.Blocks.Add(block);
        using var output = new MemoryStream();
        RifxWriter.Write(root, output, new Dictionary<RifxBlock, byte[]>(ReferenceEqualityComparer.Instance) { [block] = "{\"a\":1}"u8.ToArray() });
        Assert.Contains("{\"a\":1}", Encoding.ASCII.GetString(output.ToArray()));
        Assert.Equal("{}", Encoding.ASCII.GetString(block.GetBytes()));
        Assert.Equal((uint)output.Length - 8, BinaryPrimitives.ReadUInt32BigEndian(output.ToArray().AsSpan(4)));
    }
}
