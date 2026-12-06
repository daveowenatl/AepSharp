using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>
/// Editing a project in place and saving it: names, static property values and marker comments are written
/// into the chunks they were read from, and nothing else in the file changes.
/// </summary>
public class EditTests
{
    public static TheoryData<string> Fixtures() => new(Directory.GetFiles("data", "*.aep").Select(Path.GetFileName)!);

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void AnUneditedProjectSavesAsItWasRead(string file)
    {
        var bytes = File.ReadAllBytes(Fixture(file));

        Assert.Equal(bytes, Saved(AepProject.FromStream(new MemoryStream(bytes))));
    }

    [Fact]
    public void RenamedItemsAndLayersReadBack()
    {
        var project = AepProject.Open(Fixture("Layer-01.aep"));
        var comp = project.Items.Values.First(i => i.ItemType == ItemType.Composition);
        var layer = comp.CompositionLayers[0];

        comp.Rename("Hero Comp ✓");
        layer.Rename("Headline");
        var reread = Reopen(project);

        Assert.Equal("Hero Comp ✓", reread.Items[comp.Id].Name);
        Assert.Equal("Headline", reread.Items[comp.Id].CompositionLayers[0].Name);
    }

    // The header's copy of the layer's name (ldta bytes 64-95): its first 31 bytes and NUL padding, cut before a
    // character it cannot hold whole.
    [Theory]
    [InlineData("Headline", "Headline")]
    [InlineData("A name longer than thirty-one bytes", "A name longer than thirty-one b")]
    [InlineData("Thirty bytes, then an accent: é", "Thirty bytes, then an accent: ")]
    public void ARenameWritesTheHeadersCopyOfTheName(string name, string copy)
    {
        var project = AepProject.Open(Fixture("Layer-01.aep"));
        var comp = project.Items.Values.First(i => i.ItemType == ItemType.Composition);
        comp.CompositionLayers[0].Rename(name);

        var header = Reopen(project).Items[comp.Id].CompositionLayers[0].HeaderBlock!.GetBytes();
        var expected = new byte[32];
        System.Text.Encoding.UTF8.GetBytes(copy).CopyTo(expected, 0);
        Assert.Equal(expected, header.AsSpan(64, 32).ToArray());
    }

    // Every named layer of the corpus and of the private set renamed to its own name: the file is unchanged, the
    // header's copy included.
    [SkippableFact]
    public void RenamingEveryNamedLayerToItsOwnNameKeepsTheFile()
    {
        var files = CorpusAndPrivateFiles();

        var renamed = 0;
        foreach (var file in files)
        {
            var original = File.ReadAllBytes(file);
            var project = AepProject.FromStream(new MemoryStream(original));
            foreach (var layer in Layers(project).Where(l => l.NameBlock?.GetBytes().Length > 0))
            {
                layer.Rename(layer.Name);
                renamed++;
            }
            Assert.Equal(original, Saved(project));
        }
        Assert.True(renamed > 100);
    }

    [Fact]
    public void RenamingBackRestoresTheOriginalBytes()
    {
        var bytes = File.ReadAllBytes(Fixture("Layer-01.aep"));
        var project = AepProject.FromStream(new MemoryStream(bytes));
        var comp = project.Items.Values.First(i => i.ItemType == ItemType.Composition);
        var name = comp.Name;

        comp.Rename("Something much longer than the original name");
        Assert.NotEqual(bytes, Saved(project));
        comp.Rename(name);

        Assert.Equal(bytes, Saved(project));
    }

    private static IEnumerable<AepProperty> EffectParameters(AepProject project) =>
        Layers(project).SelectMany(l => l.Effects.SelectMany(Descendants));

    [Fact]
    public void ObjectsWithoutAValueOrNameAreRefused()
    {
        var project = AepProject.Open(Fixture("Property-01.aep"));
        var layer = Layers(project).First(l => l.Effects.Count > 0);

        Assert.Throws<InvalidOperationException>(() => layer.Effects[0].SetValue(1));
        Assert.Throws<ArgumentException>(() => layer.Rename(""));
        Assert.Throws<InvalidOperationException>(() => project.RootFolder.Rename("x"));
    }

    [SkippableFact]
    public void AnEffectParameterIsWrittenAndReadBack()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var slider = EffectParameters(project).First(p => p.MatchName == "ADBE Slider Control-0001" && p.ValueList is not null);
        var index = EffectParameters(project).ToList().IndexOf(slider);

        Assert.Throws<ArgumentException>(() => slider.SetValue(1, 2));
        slider.SetValue(42.5);

        Assert.Equal([42.5], EffectParameters(Reopen(project)).ElementAt(index).Value);
    }

    [SkippableFact]
    public void AValueEditChangesOnlyThatValuesBytes()
    {
        var bytes = File.ReadAllBytes(CorpusFile("effects.aep"));
        var project = AepProject.FromStream(new MemoryStream(bytes));
        var slider = EffectParameters(project).First(p => p.MatchName == "ADBE Slider Control-0001" && p.ValueList is not null);
        var cdat = slider.ValueList!.FindByType("cdat")!;
        var body = (Start: cdat.Offset + 8, End: cdat.Offset + 8 + cdat.Size);

        slider.SetValue(-7.25);
        var saved = Saved(project);

        Assert.Equal(bytes.Length, saved.Length);
        var changed = Enumerable.Range(0, bytes.Length).Where(i => bytes[i] != saved[i]).ToList();
        Assert.NotEmpty(changed);
        Assert.All(changed, i => Assert.InRange(i, body.Start, body.End - 1));
    }

    [SkippableFact]
    public void ATransformValueIsWrittenAndReadBack()
    {
        var project = AepProject.Open(CorpusFile("layers-comps.aep"));
        var layer = Layers(project).First(l => l.FindTransformProperty("ADBE Opacity")?.Value is not null);

        layer.FindTransformProperty("ADBE Opacity")!.SetValue(0.42);

        Assert.Equal([0.42], Layers(Reopen(project)).First(l => l.Id == layer.Id).FindTransformProperty("ADBE Opacity")!.Value);
    }

    [Fact]
    public void ARenamedSolidKeepsItsNameAndItsLayersFollow()
    {
        // Solid 78 "Null 1" names itself in opti; the layer "Null 1" has no name of its own and shows the solid's.
        var project = AepProject.Open(Fixture("Item-01.aep"));
        var solid = project.Items[78];
        var layer = Layers(project).Single(l => l.SourceId == 78);

        solid.Rename("Controller");

        Assert.Equal("Controller", layer.Name);
        var reread = Reopen(project);
        Assert.Equal("Controller", reread.Items[78].Name);
        Assert.Equal("Controller", Layers(reread).Single(l => l.SourceId == 78).Name);
    }

    [Fact]
    public void ALayerWhoseNameChunkHoldsOnlyANulFollowsItsSource()
    {
        // The parser treats a name that decodes to empty (here a lone NUL) as inherited, so a rename must too.
        var original = AepProject.Open(Fixture("Item-01.aep"));
        Layers(original).Single(l => l.SourceId == 78).NameBlock!.SetBytes([0]);
        var project = Reopen(original);
        var layer = Layers(project).Single(l => l.SourceId == 78);
        Assert.Equal("Null 1", layer.Name);

        project.Items[78].Rename("Controller");

        Assert.Equal("Controller", layer.Name);
    }

    [Fact]
    public void ARenamedSolidsNameIsCutToItsField()
    {
        var project = AepProject.Open(Fixture("Item-01.aep"));

        project.Items[74].Rename(new string('a', 400));   // the field holds 255 characters and a NUL

        Assert.Equal(new string('a', 255), Reopen(project).Items[74].Name);
        Assert.Equal(new string('a', 255), project.Items[74].Name);
        Assert.Throws<ArgumentException>(() => project.Items[74].Rename("Solid ✓"));
    }

    [Fact]
    public void RenamingAPlaceholderIsRefused()
    {
        var project = AepProject.Open(Fixture("Item-01.aep"));

        Assert.Throws<InvalidOperationException>(() => project.Items[71].Rename("x"));
        Assert.Equal("Missing Footage", project.Items[71].Name);
    }

    [Fact]
    public void ReferenceParametersAreRefused()
    {
        var project = AepProject.Open(Fixture("Property-01.aep"));
        var reference = EffectParameters(project).First(p => p.PropertyType is PropertyType.LayerSelect or PropertyType.Mask && p.ValueList is not null);

        Assert.Throws<InvalidOperationException>(() => reference.SetValue(1));
    }

    [Fact]
    public void NamesAndValuesThatCannotRoundTripAreRefused()
    {
        var project = AepProject.Open(Fixture("Layer-01.aep"));

        var before = Saved(project);
        // Half of a surrogate pair has no UTF-8 form: it would be saved as U+FFFD while the model kept it. Built here, as
        // InlineData would turn it into U+FFFD itself.
        var lone = "ABC" + (char)0xD800;

        Assert.Throws<ArgumentException>(() => Layers(project).First().Rename("a\0b"));
        Assert.Throws<ArgumentException>(() => Layers(project).First().Rename(lone));
        Assert.Throws<ArgumentException>(() => project.Items.Values.First(i => i.ItemType == ItemType.Composition).Rename(lone));
        Assert.Throws<ArgumentException>(() => project.Save(Path.Combine(Path.GetTempPath(), "x.AEPX")));
        Assert.Equal(before, Saved(project));
    }

    [Fact]
    public void SaveRefusesNothingToWriteAndNothingToWriteTo()
    {
        var project = AepProject.Open(Fixture("Layer-01.aep"));

        Assert.Throws<ArgumentNullException>(() => project.Save((Stream)null!));
        Assert.Throws<ArgumentNullException>(() => project.Save((string)null!));
        Assert.Throws<ArgumentException>(() => project.Save(""));
        Assert.Throws<InvalidOperationException>(() => new AepProject().Save(new MemoryStream()));
    }

    [Fact]
    public void AFailedSaveLeavesNoTemporaryFile()
    {
        var folder = Directory.CreateTempSubdirectory("aepsharp-fail-").FullName;
        try
        {
            var target = Path.Combine(folder, "project.aep");
            Directory.CreateDirectory(target);   // a folder where the file should go: the final move fails

            Assert.ThrowsAny<IOException>(() => AepProject.Open(Fixture("Layer-01.aep")).Save(target));
            Assert.Empty(Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void SavingOverAProjectKeepsItsPermissions()
    {
        var folder = Directory.CreateTempSubdirectory("aepsharp-acl-").FullName;
        try
        {
            var path = Path.Combine(folder, "project.aep");
            File.Copy(Fixture("Layer-01.aep"), path);
            if (OperatingSystem.IsWindows())
                AssertSavingKeepsAnAccessRule(path);
            else
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);

                AepProject.Open(path).Save(path);

                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            }
            Assert.Equal(["project.aep"], Directory.GetFiles(folder).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void AssertSavingKeepsAnAccessRule(string path)
    {
        var guests = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinGuestsSid, null);
        var acl = new FileInfo(path).GetAccessControl();
        acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(guests, System.Security.AccessControl.FileSystemRights.Read, System.Security.AccessControl.AccessControlType.Deny));
        new FileInfo(path).SetAccessControl(acl);

        AepProject.Open(path).Save(path);

        var rules = new FileInfo(path).GetAccessControl().GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier));
        Assert.Contains(rules.Cast<System.Security.AccessControl.FileSystemAccessRule>(),
            r => r.IdentityReference.Equals(guests) && r.AccessControlType == System.Security.AccessControl.AccessControlType.Deny);
    }

    [Fact]
    public void SavingToAPathReplacesTheFileAndLeavesNoTemporaryFile()
    {
        var folder = Directory.CreateTempSubdirectory("aepsharp-save-").FullName;
        try
        {
            var path = Path.Combine(folder, "project.aep");
            File.Copy(Fixture("Layer-01.aep"), path);
            var project = AepProject.Open(path);
            project.Items.Values.First(i => i.ItemType == ItemType.Composition).Rename("Saved");

            project.Save(path);

            Assert.Equal(["project.aep"], Directory.GetFiles(folder).Select(Path.GetFileName));
            Assert.Contains(AepProject.Open(path).Items.Values, i => i.Name == "Saved");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [SkippableFact]
    public void AnchorPointsAreWrittenInTheUnitsTheyAreReadIn()
    {
        var project = AepProject.Open(CorpusFile("layers-comps.aep"));
        var (layer, anchor) = Layers(project)
            .Select(l => (l, a: l.FindTransformProperty("ADBE Anchor Point")))
            .First(x => x.a?.ValueScale is not null && x.a.Value is not null);

        anchor!.SetValue(10, 20, 0);
        var reread = Layers(Reopen(project)).First(l => l.Id == layer.Id);

        var value = reread.FindTransformProperty("ADBE Anchor Point")!.Value!;
        Assert.Equal(10, value[0], 9);
        Assert.Equal(20, value[1], 9);
    }

    [SkippableFact]
    public void AnimatedValuesAreRefused()
    {
        var project = AepProject.Open(CorpusFile("keyframes.aep"));
        var keyed = Layers(project).SelectMany(l => Descendants(l.Transform)).First(p => p.KeyframeCount > 0);

        Assert.Throws<InvalidOperationException>(() => keyed.SetValue(keyed.Keyframes[0].Value!.ToArray()));
    }

    [SkippableFact]
    public void MarkerCommentsAreWrittenAndReadBack()
    {
        var project = AepProject.Open(CorpusFile("markers.aep"));
        var layer = Layers(project).First(l => l.Markers.Count > 0);
        var comp = project.Items.Values.First(i => i.Markers.Count > 0);

        layer.Markers[0].SetComment("Swap the product shot here");
        comp.Markers[^1].SetComment("");
        var reread = Reopen(project);

        Assert.Equal("Swap the product shot here", Layers(reread).First(l => l.Id == layer.Id).Markers[0].Comment);
        Assert.Equal("", reread.Items[comp.Id].Markers[^1].Comment);
        Assert.Equal(layer.Markers[0].Time, Layers(reread).First(l => l.Id == layer.Id).Markers[0].Time);
        Assert.Throws<ArgumentNullException>(() => layer.Markers[0].SetComment(null!));
        Assert.Throws<ArgumentException>(() => layer.Markers[0].SetComment("Before\0after"));
        Assert.Throws<ArgumentException>(() => layer.Markers[0].SetComment("Before" + (char)0xDC00));
        Assert.Equal("Swap the product shot here", layer.Markers[0].Comment);
    }

    [SkippableFact]
    public void ACommentEditLeavesTheMarkersOtherStringsAlone()
    {
        var project = AepProject.Open(CorpusFile("markers.aep"));
        var all = Layers(project).SelectMany(l => l.Markers).Concat(project.Items.Values.SelectMany(i => i.Markers)).ToList();
        var marker = all.First(m => m.Chapter.Length > 0 || m.Url.Length > 0 || m.Parameters.Count > 0);
        var index = all.IndexOf(marker);
        var (chapter, url, target, cue, parameters) = (marker.Chapter, marker.Url, marker.FrameTarget, marker.CuePointName, marker.Parameters.ToList());

        marker.SetComment("A much longer comment than the one the marker had before");
        var reread = Reopen(project);
        var after = Layers(reread).SelectMany(l => l.Markers).Concat(reread.Items.Values.SelectMany(i => i.Markers)).ElementAt(index);

        Assert.Equal("A much longer comment than the one the marker had before", after.Comment);
        Assert.Equal((chapter, url, target, cue), (after.Chapter, after.Url, after.FrameTarget, after.CuePointName));
        Assert.Equal(parameters, after.Parameters);
    }

    [SkippableFact]
    public void AnAepxSavesAsTheBinaryProject()
    {
        var aep = RifxReader.FromStream(File.OpenRead(CorpusFile("aepx-pair.aep")));
        var fromXml = RifxReader.FromStream(new MemoryStream(Saved(AepProject.Open(CorpusFile("aepx-pair.aepx")))));

        // The pair differs only in the save counter (head bytes 16-19) and the XMP packet.
        foreach (var root in new[] { aep, fromXml })
        {
            root.TrailingBytes = null;
            var head = root.FindByType("head")!;
            var bytes = head.GetBytes().ToArray();
            bytes.AsSpan(16, 4).Clear();
            head.Data = bytes;
        }
        Assert.Equal(RifxWriter.ToBytes(aep), RifxWriter.ToBytes(fromXml));
    }
}
