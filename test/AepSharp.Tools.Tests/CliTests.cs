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

    private static (int Exit, string Out, string Error) Aepdump(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(typeof(Cli).Assembly.Location);
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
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

    // Spectre.Console prints a bad option or a failed validation to stdout unless the app handles it.
    [Theory]
    [InlineData("scene", "--no-such-option")]
    [InlineData("rifx", "--format", "xml")]
    public void ABadArgumentIsReportedOnStderr(params string[] args)
    {
        var (exit, output, error) = Aepdump([.. args, Sample]);

        Assert.Equal(1, exit);
        Assert.Empty(output);
        Assert.NotEmpty(error.Trim());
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
        return (AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(text), Ansi = AnsiSupport.No }), text);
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
    // type and exits 2.
    [Fact]
    public void AnUnexpectedExceptionIsReportedAsAnInternalError()
    {
        var (console, text) = Captured();

        var exit = Cli.ReportException(new InvalidCastException("boom"), console);

        Assert.Equal(2, exit);
        Assert.Contains("aepdump: internal error (InvalidCastException): boom", Plain(text.ToString()));
    }

    [Fact]
    public void AnUnexpectedExceptionFromAReadIsNotTakenForAnUnreadableFile() =>
        Assert.Throws<InvalidCastException>(() =>
            InputFile.TryRead<object>(Sample, _ => throw new InvalidCastException(), Captured().Console, out _));
}
