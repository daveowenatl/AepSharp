using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AepSharp.Tests;

/// <summary>The EffectCraft CLI these checks were built against: its version and each platform's binary hash.</summary>
internal sealed record EffectCraftPin(string Version, IReadOnlyDictionary<string, string> Sha256ByPlatform)
{
    /// <summary>Reads <c>trial/effectcraft-pin.json</c> (<c>scripts/trial/effectcraft-pin.json</c>, copied to the test output).</summary>
    public static EffectCraftPin Load()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine("trial", "effectcraft-pin.json")));
        var root = doc.RootElement;
        var hashes = root.GetProperty("sha256").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        return new EffectCraftPin(root.GetProperty("version").GetString()!, hashes);
    }
}

/// <summary>
/// Finds, checks and runs the EffectCraft CLI named by <c>AEPSHARP_EFFECTCRAFT</c>. A test that needs it skips when the
/// variable is not set and fails when it is set but names no file or a binary other than the pinned one.
/// </summary>
internal static class EffectCraftCli
{
    private static readonly ConcurrentDictionary<string, Lazy<Exception?>> Verified = new();

    /// <summary>The CLI's path, verified against the pin once per test process.</summary>
    public static string Locate() => Locate(Environment.GetEnvironmentVariable("AEPSHARP_EFFECTCRAFT"));

    internal static string Locate(string? variable)
    {
        Skip.If(string.IsNullOrEmpty(variable), "AEPSHARP_EFFECTCRAFT not set");
        Assert.True(File.Exists(variable), $"AEPSHARP_EFFECTCRAFT names no file: {variable}");
        // The file that runs is the file whose hash was checked.
        var full = Path.GetFullPath(variable!);
        var failure = Verified.GetOrAdd(full, path => new Lazy<Exception?>(() =>
        {
            try { Verify(path, EffectCraftPin.Load()); return null; }
            catch (Exception e) { return e; }
        })).Value;
        if (failure is not null) throw failure;
        return full;
    }

    /// <summary>Throws unless the file's SHA-256 and <c>--version</c> match the pin for this platform.</summary>
    public static void Verify(string path, EffectCraftPin pin) => Verify(path, pin, CurrentPlatform());

    internal static void Verify(string path, EffectCraftPin pin, string platform)
    {
        if (!pin.Sha256ByPlatform.TryGetValue(platform, out var expected))
            throw new InvalidOperationException($"EffectCraft pin has no SHA-256 for platform {platform}");
        string actual;
        using (var stream = File.OpenRead(path))
            actual = Convert.ToHexStringLower(SHA256.HashData(stream));
        if (actual != expected)
            throw new InvalidOperationException($"{path}: SHA-256 is {actual}, the pin for {platform} expects {expected}");

        var version = Run(path, ["--version"], TimeSpan.FromSeconds(30)).Trim();
        if (version != $"effectcraft-cli {pin.Version}")
            throw new InvalidOperationException($"{path}: --version printed \"{version}\", the pin expects effectcraft-cli {pin.Version}");
    }

    /// <summary>Runs <paramref name="scriptText"/> with <c>effectcraft-cli script</c> and returns its standard output.</summary>
    public static string RunScript(string scriptText, TimeSpan timeout) => RunScript(Locate(), scriptText, timeout);

    internal static string RunScript(string cli, string scriptText, TimeSpan timeout)
    {
        var file = Path.Combine(Path.GetTempPath(), $"aepsharp-trial-{Guid.NewGuid():N}.jsx");
        File.WriteAllText(file, scriptText);
        try { return Run(cli, ["script", file], timeout); }
        finally
        {
            // A temp file that can't be removed must not hide the run's own result or error.
            try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string Run(string cli, string[] arguments, TimeSpan timeout)
    {
        // The CLI writes UTF-8; without this Windows decodes it with the console code page and garbles non-ASCII names.
        var info = new ProcessStartInfo(cli)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        var deadline = DateTime.UtcNow + timeout;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        string Command() => $"effectcraft-cli {string.Join(' ', arguments)}";
        // Output read after a kill or a timeout: what arrived within a few seconds, never an unbounded wait.
        static string Partial(Task<string> read) => read.Wait(TimeSpan.FromSeconds(5)) ? read.Result : "(output still open)";
        if (!process.WaitForExit(timeout))
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException($"{Command()} timed out after {timeout.TotalSeconds} s: {Partial(stderr)}");
        }
        // The process has exited, but a child it left behind can hold the output open: the reads share the deadline,
        // with a few seconds' grace so output that is merely still draining is not taken for a held pipe.
        var remaining = deadline - DateTime.UtcNow;
        var grace = TimeSpan.FromSeconds(5);
        if (!Task.WaitAll([stdout, stderr], remaining > grace ? remaining : grace))
            throw new InvalidOperationException($"{Command()} timed out after {timeout.TotalSeconds} s: it exited, but its output stayed open (a child process still holds it)");
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{Command()} exited {process.ExitCode}: {stderr.Result}{stdout.Result}");
        return stdout.Result;
    }

    internal static string CurrentPlatform() =>
        OperatingSystem.IsMacOS() ? "macos-universal"
        : OperatingSystem.IsWindows() && RuntimeInformation.OSArchitecture == Architecture.X64 ? "windows-x64"
        : $"{RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}";
}
