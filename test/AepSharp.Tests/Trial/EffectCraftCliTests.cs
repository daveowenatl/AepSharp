using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace AepSharp.Tests;

public class EffectCraftCliTests
{
    [Fact]
    public void PinLoadsVersionAndMacHash()
    {
        var pin = EffectCraftPin.Load();
        Assert.Equal("0.26.0", pin.Version);
        Assert.Equal("294e2c1807fe523c801d0e56bc8e7b230f8ba2df2fa2ff734194ff9cc5edf75b", pin.Sha256ByPlatform["macos-universal"]);
    }

    [Fact]
    public void VerifyRefusesAFileWhoseHashDiffers()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "not the cli");
            var e = Assert.Throws<InvalidOperationException>(() => EffectCraftCli.Verify(file, EffectCraftPin.Load(), "macos-universal"));
            Assert.Contains("SHA-256", e.Message);
        }
        finally { File.Delete(file); }
    }

    [SkippableFact, UnsupportedOSPlatform("windows")]
    public void VerifyRefusesAWrongVersion()
    {
        Skip.If(OperatingSystem.IsWindows(), "the fake CLI is a shell script");
        var file = Path.Combine(Path.GetTempPath(), $"fake-cli-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(file, "#!/bin/sh\necho effectcraft-cli 0.25.0\n");
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
            var pin = new EffectCraftPin("0.26.0", new Dictionary<string, string> { ["macos-universal"] = hash });
            var e = Assert.Throws<InvalidOperationException>(() => EffectCraftCli.Verify(file, pin, "macos-universal"));
            Assert.Contains("0.26.0", e.Message);
            Assert.Contains("0.25.0", e.Message);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void LocateFailsWhenTheVariableNamesNoFile()
    {
        var e = Record.Exception(() => EffectCraftCli.Locate("/nonexistent/effectcraft-cli"));
        Assert.NotNull(e);
        Assert.IsNotType<SkipException>(e);
    }

    [SkippableFact, Trait("Category", "EffectCraft")]
    public void RunScriptReturnsWhatTheScriptWrites() =>
        Assert.Equal("hello", EffectCraftCli.RunScript("writeLn('hello');", TimeSpan.FromSeconds(60)).Trim());

    [SkippableFact, UnsupportedOSPlatform("windows")]
    public void RunScriptTimesOutAHungScript()
    {
        // EffectCraft stops endless loops itself and $.sleep doesn't block, so a stand-in CLI that sleeps plays the hung run.
        Skip.If(OperatingSystem.IsWindows(), "the stand-in CLI is a shell script");
        var cli = Path.Combine(Path.GetTempPath(), $"hung-cli-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(cli, "#!/bin/sh\nsleep 30\n");
            File.SetUnixFileMode(cli, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var started = DateTime.UtcNow;
            var e = Assert.Throws<InvalidOperationException>(() => EffectCraftCli.RunScript(cli, "writeLn('x');", TimeSpan.FromSeconds(2)));
            Assert.Contains("timed out", e.Message);
            Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15), "the hung process was not killed");
        }
        finally { File.Delete(cli); }
    }

    // A CLI that exits but leaves a child holding its output must not hang the run past the timeout.
    [SkippableFact, UnsupportedOSPlatform("windows")]
    public void RunScriptTimesOutWhenAChildHoldsTheOutput()
    {
        Skip.If(OperatingSystem.IsWindows(), "the stand-in CLI is a shell script");
        var cli = Path.Combine(Path.GetTempPath(), $"leaky-cli-{Guid.NewGuid():N}");
        try
        {
            // The child outlives the 2 s timeout and the 5 s grace, then exits on its own.
            File.WriteAllText(cli, "#!/bin/sh\nsleep 12 &\necho started\n");
            File.SetUnixFileMode(cli, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var started = DateTime.UtcNow;
            var e = Assert.Throws<InvalidOperationException>(() => EffectCraftCli.RunScript(cli, "writeLn('x');", TimeSpan.FromSeconds(2)));
            Assert.Contains("timed out", e.Message);
            Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15), "reading the output waited on the child");
        }
        finally { File.Delete(cli); }
    }

    // The file that runs is the file whose hash was checked: a relative name comes back as that full path.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void LocateReturnsTheVerifiedFullPath()
    {
        var full = Path.GetFullPath(EffectCraftCli.Locate());
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, full);
        Assert.Equal(full, EffectCraftCli.Locate(relative));
    }

    [SkippableFact, Trait("Category", "EffectCraft")]
    public void RunScriptFailsWithTheScriptError()
    {
        var e = Assert.Throws<InvalidOperationException>(() => EffectCraftCli.RunScript("throw new Error('boom');", TimeSpan.FromSeconds(60)));
        Assert.Contains("boom", e.Message);
    }
}
