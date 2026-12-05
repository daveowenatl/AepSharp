using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Spectre.Console;

namespace AepSharp.Tools.Tests;

// aepdump as a process: its errors go to stderr with a non-zero exit code, and stdout (the scene JSON a renderer
// reads, often redirected to a file) holds only the output.
public class CliTests
{
    private static readonly string Sample = Path.GetFullPath(Path.Combine("data", "Property-01.aep"));

    // Spectre.Console colours its output where it detects a CI system (GitHub Actions among them), even when the
    // stream is redirected; the text is compared without the colour codes.
    private static string Plain(string text) => Regex.Replace(text, "\u001b\\[[0-9;]*m", "");

    // aepdump never reads stdin; a run that has not finished in a minute is a hang, and fails the test rather than
    // the CI job.
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

    private static (int Exit, string Out, string Error) Aepdump(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(typeof(Cli).Assembly.Location);
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(Timeout))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"aepdump {string.Join(' ', args)} did not finish within {Timeout}");
        }
        return (process.ExitCode, output.Result, Plain(error.Result));
    }

    [Theory]
    [InlineData("tree")]
    [InlineData("scene")]
    [InlineData("rifx")]
    public void AMissingFileIsReportedOnStderr(string command)
    {
        var (exit, output, error) = Aepdump(command, Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.aep"));

        Assert.Equal(1, exit);
        Assert.Empty(output);
        Assert.Contains("aepdump: file not found", error);
    }

    // Spectre.Console wraps text at the console's width, 80 columns where stderr is redirected, which would split a
    // long path across lines.
    [Fact]
    public void AnErrorIsReportedOnOneLine()
    {
        var path = Path.Combine(Path.GetTempPath(), new string('a', 150), "missing.aep");

        var (exit, _, error) = Aepdump("scene", path);

        Assert.Equal(1, exit);
        Assert.Equal($"aepdump: file not found: {path}", error.TrimEnd());
    }

    [Theory]
    [InlineData("tree")]
    [InlineData("scene")]
    [InlineData("rifx")]
    public void AFileThatIsNotAnAepIsReportedOnStderr(string command)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.aep");
        File.WriteAllText(path, "not an After Effects project");
        try
        {
            var (exit, output, error) = Aepdump(command, path);

            Assert.Equal(1, exit);
            Assert.Empty(output);
            Assert.Contains("aepdump: not a readable .aep/.aepx file", error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Spectre.Console prints a bad option or a failed validation to stdout unless the app handles it. An unknown
    // option after the file (a mistyped --bake) is refused too, rather than ignored: a renderer would otherwise get
    // a scene without the values it asked for, and exit 0.
    [Theory]
    [InlineData("Unknown option 'no-such-option'", "scene", "--no-such-option", "<sample>")]
    [InlineData("Unknown option 'bak'", "scene", "<sample>", "--bak")]
    [InlineData("aepdump: unknown format 'xml' (expected text|json)", "rifx", "--format", "xml", "<sample>")]
    public void ABadArgumentIsReportedOnStderr(string message, params string[] args)
    {
        var (exit, output, error) = Aepdump([.. args.Select(a => a == "<sample>" ? Sample : a)]);

        Assert.Equal(1, exit);
        Assert.Empty(output);
        Assert.Contains(message, error);
    }

    // A paragraph end in a layer's text is shown as \r, so the label (and the closing quote) stays on one line.
    [Fact]
    public void TheTreeShowsAParagraphEndInTheText()
    {
        var project = AepProject.Open(Sample);
        project.Items.Values.SelectMany(i => i.CompositionLayers).First(l => l.SourceText is not null)
            .SetSourceText("Price  \nOff\n");
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.aep");
        using (var file = File.Create(path))
            project.Save(file);
        try
        {
            var (exit, output, _) = Aepdump("tree", path);

            Assert.Equal(0, exit);
            Assert.Contains("\"Price  \\rOff\\r\"", output);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TheSceneIsWrittenToStdout()
    {
        var (exit, output, error) = Aepdump("scene", Sample);

        Assert.Equal(0, exit);
        Assert.Empty(error);
        Assert.Equal(2, JsonDocument.Parse(output).RootElement.GetProperty("schemaVersion").GetInt32());
    }

    private static (IAnsiConsole Console, StringWriter Text) Captured()
    {
        var text = new StringWriter();
        return (ErrorConsole.Create(text), text);
    }

    // A file that exists but cannot be read (locked, no permission) is reported, not thrown: the exceptions that
    // are hard to cause on every CI system are thrown here by the read itself.
    [Theory]
    [InlineData(typeof(IOException), "cannot read")]
    [InlineData(typeof(UnauthorizedAccessException), "cannot read")]
    [InlineData(typeof(InvalidDataException), "not a readable .aep/.aepx file")]
    [InlineData(typeof(EndOfStreamException), "not a readable .aep/.aepx file")]
    public void AnUnreadableFileIsReported(Type exception, string message)
    {
        var (console, text) = Captured();

        var read = InputFile.TryRead<object>(Sample, _ => throw (Exception)Activator.CreateInstance(exception, "why")!, console, out var result);

        Assert.False(read);
        Assert.Null(result);
        Assert.Contains($"aepdump: {message}", Plain(text.ToString()));
        Assert.Contains("why", Plain(text.ToString()));
    }

    // Any other exception is a bug in aepdump: it reaches the app's handler, which reports it on stderr with its
    // type, then the whole exception (stack trace and inner exceptions) for the bug report, and exits 2.
    [Fact]
    public void AnUnexpectedExceptionIsReportedAsAnInternalError()
    {
        var (console, text) = Captured();
        Exception thrown;
        try
        {
            throw new InvalidOperationException("boom", new InvalidCastException("the cause"));
        }
        catch (InvalidOperationException ex)
        {
            thrown = ex;
        }

        var exit = Cli.ReportException(thrown, console);

        Assert.Equal(2, exit);
        var report = Plain(text.ToString());
        Assert.StartsWith("aepdump: internal error (InvalidOperationException): boom", report);
        Assert.Contains("the cause", report);
        Assert.Contains(nameof(AnUnexpectedExceptionIsReportedAsAnInternalError), report);
    }

    [Fact]
    public void AnUnexpectedExceptionFromAReadIsNotTakenForAnUnreadableFile() =>
        Assert.Throws<InvalidCastException>(() =>
            InputFile.TryRead<object>(Sample, _ => throw new InvalidCastException(), Captured().Console, out _));
}
