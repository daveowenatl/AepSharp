using System.Text;
using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>
/// Levels' and Hue/Saturation's master values are kept in the effect's data, not in value records of their own: they
/// are read from it and a value is written into it, while keys and an expression are refused.
/// </summary>
public class EffectDataTests
{
    private static readonly string[] Levels =
        ["ADBE Easy Levels2-0003", "ADBE Easy Levels2-0004", "ADBE Easy Levels2-0005", "ADBE Easy Levels2-0006", "ADBE Easy Levels2-0007"];

    private static readonly string[] HueSaturation =
        ["ADBE HUE SATURATION-0004", "ADBE HUE SATURATION-0005", "ADBE HUE SATURATION-0006"];

    private static List<AepProperty> Effects(AepProject project, string matchName) =>
        Layers(project).SelectMany(l => l.Effects).Where(e => e.MatchName == matchName).ToList();

    private static double[] Values(AepProperty effect, string[] parameters) =>
        parameters.Select(n => effect.Properties.Single(p => p.MatchName == n).Value![0]).ToArray();

    private static AepProperty Parameter(AepProject project, string matchName) =>
        Layers(project).SelectMany(l => l.Effects).SelectMany(e => e.Properties).First(p => p.MatchName == matchName);

    // The values After Effects shows for the corpus's instances (EffectCraft's cases 444, 446 and 512, 514, 516).
    // The second and third Levels share the first's definitions, whose pard holds its Input Black of 0.1: before the
    // data was read, all three reported it.
    [SkippableFact]
    public void TheValuesAreReadFromTheEffectsData()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));

        var levels = Effects(project, "ADBE Easy Levels2");
        Assert.Equal([(double)0.1f, 1, 1, 0, 1], Values(levels[0], Levels));
        Assert.Equal([0.0, 1, 2, 0, 1], Values(levels[1], Levels));
        Assert.Equal([0.0, 1, 1, 0, (double)0.9f], Values(levels[2], Levels));

        var hueSaturation = Effects(project, "ADBE HUE SATURATION");
        Assert.Equal([90.0, 0, 0], Values(hueSaturation[0], HueSaturation));
        Assert.Equal([0.0, 0, -30], Values(hueSaturation[1], HueSaturation));
        Assert.Equal([0.0, 0, 0], Values(hueSaturation[2], HueSaturation));
    }

    // Every instance of the corpus and a private set reads its data, and passing each value back leaves the file.
    [SkippableFact]
    public void EveryInstanceReadsItsDataAndAValuePassedBackChangesNothing()
    {
        var bound = 0;
        foreach (var file in CorpusAndPrivateFiles())
        {
            var original = File.ReadAllBytes(file);
            var project = AepProject.FromStream(new MemoryStream(original));
            foreach (var parameter in Layers(project).SelectMany(l => l.Effects).SelectMany(e => e.Properties).Where(p => Levels.Contains(p.MatchName) || HueSaturation.Contains(p.MatchName)))
            {
                Assert.NotNull(parameter.DataSlot);
                parameter.SetValue(parameter.Value!.ToArray());
                bound++;
            }
            Assert.Equal(original, Saved(project));
        }
        Assert.True(bound > 0);
    }

    [SkippableTheory]
    [InlineData("ADBE Easy Levels2-0003", 0.25)]
    [InlineData("ADBE Easy Levels2-0004", 0.75)]
    [InlineData("ADBE Easy Levels2-0005", 1.8)]
    [InlineData("ADBE Easy Levels2-0006", 0.1)]
    [InlineData("ADBE Easy Levels2-0007", 0.95)]
    [InlineData("ADBE HUE SATURATION-0004", -45)]
    [InlineData("ADBE HUE SATURATION-0005", 20)]
    [InlineData("ADBE HUE SATURATION-0006", 15)]
    public void AValueIsWrittenIntoTheData(string matchName, double value)
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var parameter = Parameter(project, matchName);
        var definition = parameter.Definition!.GetBytes().ToArray();

        parameter.SetValue(value);

        // As stored: Levels keeps a 32-bit float.
        var expected = parameter.DataSlot!.Whole ? value : (float)value;
        Assert.Equal([expected], parameter.Value);
        var reread = Parameter(Reopen(project), matchName);
        Assert.Equal([expected], reread.Value);
        Assert.Null(reread.ValueList);
        Assert.Equal(definition, reread.Definition!.GetBytes());
    }

    [SkippableTheory]
    [InlineData("ADBE Easy Levels2-0003")]
    [InlineData("ADBE HUE SATURATION-0004")]
    public void KeysAndAnExpressionAreRefused(string matchName)
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var parameter = Parameter(project, matchName);
        var value = parameter.Value!.ToArray();

        AssertRefused<InvalidOperationException>(project, () => parameter.AddKeyframe(0, value));
        AssertRefused<InvalidOperationException>(project, () => parameter.SetExpression("value"));
    }

    [SkippableFact]
    public void AValueTheDataCannotHoldIsRefused()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));

        AssertRefused<ArgumentOutOfRangeException>(project, () => Parameter(project, "ADBE HUE SATURATION-0004").SetValue(12.5));
        AssertRefused<ArgumentOutOfRangeException>(project, () => Parameter(project, "ADBE Easy Levels2-0003").SetValue(1e39));
        AssertRefused<ArgumentException>(project, () => Parameter(project, "ADBE Easy Levels2-0003").SetValue(0.1, 0.2));
    }

    // Data of a form this library does not read binds nothing, and the parameter refuses every edit.
    [SkippableFact]
    public void WithoutItsDataAParameterRefusesEveryEdit()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var parameter = Parameter(project, "ADBE Easy Levels2-0003");
        parameter.DataSlot = null;

        AssertRefused<InvalidOperationException>(project, () => parameter.SetValue(0.5));
    }

    // Binds the first Levels of effects.aep again after a change to its data; its kept parameters unbound first.
    private static AepProperty Rebind(AepProject project, Action<RifxList, RifxList, RifxBlock> change)
    {
        var effect = Effects(project, "ADBE Easy Levels2")[0];
        var values = effect.Properties[0].EffectValues!;
        var i = values.Blocks.FindIndex(b => b.Type == "tdmn" && Encoding.ASCII.GetString((byte[])b.Data!).TrimEnd('\0') == "ADBE Easy Levels2-0002");
        var record = (RifxList)values.Blocks[i + 1].Data!;
        var aRbs = (RifxList)values.Blocks[i + 2].Data!;
        change(record, aRbs, aRbs.FindByType("aRbp")!);
        foreach (var parameter in effect.Properties.Where(p => Levels.Contains(p.MatchName)))
            parameter.DataSlot = null;
        EffectData.Bind(effect, values);
        return effect;
    }

    private static RifxBlock Chunk(string type, byte[] data) => new() { Type = type, Data = data, Size = (uint)data.Length };

    [SkippableFact]
    public void TheUnchangedDataBindsAgain()
    {
        var effect = Rebind(AepProject.Open(CorpusFile("effects.aep")), (_, _, _) => { });
        Assert.All(effect.Properties.Where(p => Levels.Contains(p.MatchName)), p => Assert.NotNull(p.DataSlot));
    }

    // Data of another length or without the Levels tag, keyed data (a key list or an aRbp per key) and data under an
    // expression bind nothing, and the parameters refuse a value rather than write into it.
    [SkippableTheory]
    [InlineData("short")]
    [InlineData("tag")]
    [InlineData("second aRbp")]
    [InlineData("key list")]
    [InlineData("expression")]
    public void DataOfAnotherShapeBindsNothing(string shape)
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var effect = Rebind(project, (record, aRbs, aRbp) =>
        {
            var bytes = aRbp.GetBytes();
            switch (shape)
            {
                case "short": aRbp.SetBytes(bytes[..100]); break;
                case "tag": bytes[3] ^= 1; break;
                case "second aRbp": aRbs.Blocks.Add(Chunk("aRbp", bytes.ToArray())); break;
                case "key list": record.Blocks.Add(new() { Type = "LIST", Data = new RifxList { Identifier = "list", Blocks = [] } }); break;
                case "expression": record.Blocks.Add(Chunk("Utf8", Encoding.UTF8.GetBytes("value"))); break;
            }
        });

        Assert.All(effect.Properties.Where(p => Levels.Contains(p.MatchName)), p => Assert.Null(p.DataSlot));
        Assert.Throws<InvalidOperationException>(() => effect.Properties.Single(p => p.MatchName == Levels[0]).SetValue(0.5));
    }

    // The values are the RGB channel's: with the Channel set to another one, After Effects may show that channel's.
    [SkippableTheory]
    [InlineData(1.0, true)]
    [InlineData(2.0, false)]
    public void TheDataIsBoundOnlyWhileTheChannelIsRgb(double channel, bool bound)
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var popup = Effects(project, "ADBE Easy Levels2")[0].Properties.Single(p => p.MatchName == "ADBE Easy Levels2-0001");
        var recorded = Layers(project).SelectMany(l => l.Effects).SelectMany(e => e.Properties).First(p => p.ValueList is not null && p.KeyframeCount == 0 && p.Expression is null);
        popup.MetadataList = recorded.MetadataList;
        popup.Value = [channel];

        var effect = Rebind(project, (_, _, _) => { });

        Assert.All(effect.Properties.Where(p => Levels.Contains(p.MatchName)), p => Assert.Equal(bound, p.DataSlot is not null));
    }

    // A record of its own is its value: the data does not replace it.
    [SkippableFact]
    public void AParameterWithARecordOfItsOwnIsNotBound()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var parameter = Effects(project, "ADBE Easy Levels2")[0].Properties.Single(p => p.MatchName == Levels[0]);
        var recorded = Layers(project).SelectMany(l => l.Effects).SelectMany(e => e.Properties).First(p => p.ValueList is not null && p.KeyframeCount == 0);
        parameter.ValueList = recorded.ValueList;
        parameter.MetadataList = recorded.MetadataList;
        parameter.Value = [0.25];

        var effect = Rebind(project, (_, _, _) => { });

        Assert.Null(parameter.DataSlot);
        Assert.Equal([0.25], parameter.Value);
        Assert.All(effect.Properties.Where(p => Levels.Skip(1).Contains(p.MatchName)), p => Assert.NotNull(p.DataSlot));
    }

    // The parameters beside them are ordinary: Hue/Saturation's Colorize and Levels' Clip To Output Black.
    [SkippableFact]
    public void TheirNeighboursTakeValues()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        Parameter(project, "ADBE HUE SATURATION-0007").SetValue(1);
        Parameter(project, "ADBE Easy Levels2-0008").SetValue(2);

        var reread = Reopen(project);
        Assert.Equal([1.0], Parameter(reread, "ADBE HUE SATURATION-0007").Value);
        Assert.Equal([2.0], Parameter(reread, "ADBE Easy Levels2-0008").Value);
    }

    // A record After Effects did write for one of them is its own: the refusal is for creating one.
    [SkippableFact]
    public void AParameterKeptInItsEffectsDataWithARecordIsNotRefusedForIt()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var parameter = Parameter(project, "ADBE Easy Levels2-0003");
        var recorded = Layers(project).SelectMany(l => l.Effects).SelectMany(e => e.Properties)
            .First(p => p.Definition is not null && p.PropertyType == PropertyType.OneD && p.ValueList is not null);
        parameter.ValueList = recorded.ValueList;
        parameter.MetadataList = recorded.MetadataList;

        parameter.RefuseEdit(AepProperty.Edit.Keys);
        parameter.RefuseEdit(AepProperty.Edit.Expression);
    }

    // Refused, and nothing written.
    private static void AssertRefused<T>(AepProject project, Action edit) where T : Exception
    {
        var before = Saved(project);
        Assert.ThrowsAny<T>(edit);
        Assert.Equal(before, Saved(project));
    }
}
