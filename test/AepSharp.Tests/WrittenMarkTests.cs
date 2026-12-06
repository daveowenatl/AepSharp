namespace AepSharp.Tests;

/// <summary>
/// The mark After Effects keeps on a record still at its default (<c>tdsb</c> byte 3 bit 1): a changed value or an
/// added expression clears it, as After Effects saves every such record.
/// </summary>
public class WrittenMarkTests
{
    private static bool MarkedAtDefault(AepProperty p) => (p.MetadataList!.FindByType("tdsb")!.GetBytes()[3] & 2) != 0;

    // Every property of the project in a fixed order, so a property is found again in the project read back.
    private static List<AepProperty> AllProperties(AepProject project) =>
        Layers(project).SelectMany(l => Descendants(l.Transform).Concat(l.Effects.SelectMany(Descendants))
            .Concat(Descendants(l.Text)).Concat(Descendants(l.Contents))).ToList();

    // The static records still marked at their default that take a plain new value: a text selector's settings, an
    // anchor point, and an effect's checkboxes and sliders (not an integer slider, whose half may not be whole).
    private static List<int> AtDefault(List<AepProperty> properties) =>
        Enumerable.Range(0, properties.Count).Where(i => properties[i] is
        {
            KeyframeCount: 0, Expression: null, IsIgnored: false, Value: not null,
            MetadataList: { } list, ValueList: { } values,
        } p
            && list.FindByType("tdsb") is not null && values.FindByType("cdat") is not null && MarkedAtDefault(p)
            && (p.Definition is null
                ? p.MatchName.StartsWith("ADBE Text Percent") || p.MatchName is "ADBE Text Selector Smoothness" or "ADBE Anchor Point"
                : p.PropertyType == PropertyType.Boolean || (p.PropertyType == PropertyType.OneD && p.Definition.GetBytes()[15] != 1)))
            .ToList();

    private static double[] Changed(AepProperty p) =>
        p.PropertyType == PropertyType.Boolean && p.Definition is not null
            ? [1 - p.Value![0]]
            : p.Value!.Select(v => v == 0 ? 0.5 : v / 2).ToArray();

    [SkippableFact]
    public void AChangedValueIsMarkedWritten()
    {
        var changed = 0;
        foreach (var file in CorpusAndPrivateFiles())
        {
            var project = AepProject.Open(file);
            var properties = AllProperties(project);
            var targets = AtDefault(properties);
            foreach (var i in targets)
                properties[i].SetValue(Changed(properties[i]));

            var reread = AllProperties(Reopen(project));
            foreach (var i in targets)
            {
                Assert.False(MarkedAtDefault(reread[i]));
                Assert.Equal(properties[i].Value, reread[i].Value);
            }
            changed += targets.Count;
        }
        Assert.True(changed > 0);
    }

    // A value passed back as read changes no stored bit, so the record keeps its mark and the file is unchanged.
    [SkippableFact]
    public void AValuePassedBackAsReadKeepsTheMark()
    {
        foreach (var file in CorpusAndPrivateFiles())
        {
            var original = File.ReadAllBytes(file);
            var project = AepProject.FromStream(new MemoryStream(original));
            var properties = AllProperties(project);
            foreach (var i in AtDefault(properties))
                properties[i].SetValue(properties[i].Value!.ToArray());
            Assert.Equal(original, Saved(project));
        }
    }

    [SkippableFact]
    public void AnAddedExpressionMarksTheRecordWrittenAndRemovingItRestoresTheMark()
    {
        var added = 0;
        foreach (var file in CorpusAndPrivateFiles())
        {
            var original = File.ReadAllBytes(file);
            var project = AepProject.FromStream(new MemoryStream(original));
            var properties = AllProperties(project);
            var targets = AtDefault(properties);
            foreach (var i in targets)
                properties[i].SetExpression("value");

            var reread = AllProperties(Reopen(project));
            Assert.All(targets, i => Assert.False(MarkedAtDefault(reread[i])));

            foreach (var i in targets)
                properties[i].SetExpression(null);
            Assert.Equal(original, Saved(project));
            added += targets.Count;
        }
        Assert.True(added > 0);
    }

    // The value changed while the expression was on: removing the expression leaves the record written.
    [SkippableFact]
    public void AValueSetUnderAnExpressionStaysWrittenWhenTheExpressionIsRemoved()
    {
        var file = CorpusAndPrivateFiles().First(f => AtDefault(AllProperties(AepProject.Open(f))).Count > 0);
        var project = AepProject.Open(file);
        var properties = AllProperties(project);
        var i = AtDefault(properties)[0];

        properties[i].SetExpression("value");
        properties[i].SetValue(Changed(properties[i]));
        properties[i].SetExpression(null);

        Assert.False(MarkedAtDefault(AllProperties(Reopen(project))[i]));
    }
}
