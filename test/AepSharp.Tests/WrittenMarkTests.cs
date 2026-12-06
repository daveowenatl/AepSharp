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

    // Another value the property accepts: within a slider's valid range.
    private static double[] Changed(AepProperty p)
    {
        if (p.PropertyType == PropertyType.Boolean && p.Definition is not null)
            return [1 - p.Value![0]];
        var range = p.Definition is null ? null : AepProperty.ValidRange(p.Definition.GetBytes());
        return p.Value!.Select(v =>
        {
            var changed = v == 0 ? 0.5 : v / 2;
            return range is var (min, max) && (changed < min || changed > max) ? (v == min ? max : min) : changed;
        }).ToArray();
    }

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
        var passed = 0;
        foreach (var file in CorpusAndPrivateFiles())
        {
            var original = File.ReadAllBytes(file);
            var project = AepProject.FromStream(new MemoryStream(original));
            var properties = AllProperties(project);
            foreach (var i in AtDefault(properties))
            {
                properties[i].SetValue(properties[i].Value!.ToArray());
                passed++;
            }
            Assert.Equal(original, Saved(project));
        }
        Assert.True(passed > 0);
    }

    private static void MarkAtDefault(AepProperty p)
    {
        var tdsb = p.MetadataList!.FindByType("tdsb")!;
        var flags = tdsb.GetBytes().ToArray();
        flags[3] |= 2;
        tdsb.SetBytes(flags);
    }

    // A project saved before the mark was kept can hold an expression whose record is still marked at its default:
    // replacing the expression marks it written, and removing it afterwards does not put the mark back.
    [SkippableFact]
    public void AReplacedExpressionIsMarkedWritten()
    {
        var file = CorpusAndPrivateFiles().First(f => AllProperties(AepProject.Open(f)).Any(p => p.Expression is not null && p.MetadataList?.FindByType("tdsb") is not null));
        var project = AepProject.Open(file);
        var properties = AllProperties(project);
        var i = properties.FindIndex(p => p.Expression is not null && p.MetadataList?.FindByType("tdsb") is not null);
        MarkAtDefault(properties[i]);

        properties[i].SetExpression("value * 2");
        Assert.False(MarkedAtDefault(AllProperties(Reopen(project))[i]));

        properties[i].SetExpression(null);
        Assert.False(MarkedAtDefault(AllProperties(Reopen(project))[i]));
    }

    // A key added while the expression was on: removing the expression leaves the record written.
    [SkippableFact]
    public void AKeyAddedUnderAnExpressionStaysWrittenWhenTheExpressionIsRemoved()
    {
        var file = CorpusAndPrivateFiles().First(f => AtDefault(AllProperties(AepProject.Open(f))).Count > 0);
        var project = AepProject.Open(file);
        var properties = AllProperties(project);
        var i = AtDefault(properties)[0];

        properties[i].SetExpression("value");
        properties[i].AddKeyframe(0, Changed(properties[i]));
        properties[i].SetExpression(null);

        Assert.False(MarkedAtDefault(AllProperties(Reopen(project))[i]));
    }

    // A key changed (its value, its time) or removed while an expression added here was on: removing the expression
    // leaves the record written, even one a project saved before this was kept still marks at its default.
    [SkippableTheory]
    [InlineData("value")]
    [InlineData("time")]
    [InlineData("remove")]
    public void AKeyChangedUnderAnExpressionStaysWrittenWhenTheExpressionIsRemoved(string edit)
    {
        var file = CorpusAndPrivateFiles().First(f => AtDefault(AllProperties(AepProject.Open(f))).Count > 0);
        var project = AepProject.Open(file);
        var properties = AllProperties(project);
        var i = AtDefault(properties)[0];
        var keyed = properties[i];
        var original = keyed.Value!.ToArray();
        var changed = Changed(keyed);
        keyed.AddKeyframe(0, changed);
        keyed.AddKeyframe(1, changed);
        keyed = AllProperties(project = Reopen(project))[i];
        MarkAtDefault(keyed);

        keyed.SetExpression("value");
        var key = keyed.Keyframes[1];
        switch (edit)
        {
            case "value": key.SetValue(original); break;
            case "time": key.SetTime(key.Time + 0.5); break;
            default: keyed.RemoveKeyframe(key); break;
        }
        keyed.SetExpression(null);

        Assert.False(MarkedAtDefault(AllProperties(Reopen(project))[i]));
    }

    // A layer parameter given another layer is marked written, and stays so when an expression added before is removed.
    [Fact]
    public void AChangedLayerReferenceIsMarkedWritten()
    {
        var project = AepProject.Open(Fixture("Property-01.aep"));
        var properties = AllProperties(project);
        var i = properties.FindIndex(p => p.PropertyType == PropertyType.LayerSelect && p.KeyframeCount == 0);
        var control = properties[i];
        var other = control.LayerScope!.First(l => l.Id != 0 && l.Id != control.LayerReferenceId);
        MarkAtDefault(control);

        control.SetExpression("value");
        control.SetLayerReference(other);
        control.SetExpression(null);

        var read = AllProperties(Reopen(project))[i];
        Assert.False(MarkedAtDefault(read));
        Assert.Equal(other.Id, read.LayerReferenceId);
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
