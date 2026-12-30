using System.Diagnostics;
using System.Text;

namespace OnRecord.Infrastructure.Tests;

public sealed class PrivacyCheckScriptTests : IDisposable
{
    private static readonly string ScriptSource = Path.Combine(AppContext.BaseDirectory, "scripts", "privacy-check.sh");
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "onrecord-privacy-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _shell = FindPosixShell();

    public PrivacyCheckScriptTests()
    {
        Directory.CreateDirectory(Path.Combine(_repo, "scripts"));
        var lfScript = File.ReadAllText(ScriptSource).Replace("\r\n", "\n", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(_repo, "scripts", "privacy-check.sh"), lfScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        RunGit("init", "-q");
        RunGit("config", "user.email", "jordan@example.com");
        RunGit("config", "user.name", "Jordan Sample");
        // Explicitly enable Git's default pathname quoting so non-ASCII tests exercise quoted paths
        // even when the developer's global config disables core.quotePath.
        RunGit("config", "core.quotePath", "true");
        RunGit("add", "scripts/privacy-check.sh");
        RunGit("commit", "-q", "-m", "Add privacy check");
    }

    [Theory]
    [InlineData("projects/northwind-migration.md", "Northwind")]
    [InlineData("projects/northwind_migration.md", "Northwind")]
    [InlineData("projects/NorthwindMigration.md", "Northwind")]
    [InlineData("projects/northwind-traders.md", "Northwind Traders")]
    [InlineData("docs/northwind.example/notes.md", "northwind.example")]
    [InlineData("projects/Northwind notes.md", "Northwind")]
    [InlineData("examples/Northwind-résumé.txt", "Northwind")]
    [InlineData("docs/Northwind2027.md", "Northwind")]
    [InlineData("docs/2027northwind.md", "Northwind")]
    [InlineData("docs/jane_roe.md", "Jane-Roe")]
    [InlineData("docs/JaneRoe.md", "Jane-Roe")]
    public void Blocks_staged_and_tracked_paths_containing_a_deny_listed_term(string relativePath, string denylist)
    {
        WriteRepoFile(relativePath, "Clean content.\n");
        RunGit("add", "--", relativePath);

        var staged = RunPrivacyCheck(all: false, denylist);
        Assert.NotEqual(0, staged.ExitCode);
        Assert.Contains($"{relativePath}: file path contains a deny-listed term", staged.Stdout, StringComparison.Ordinal);

        RunGit("commit", "-q", "-m", "Commit file for --all check");

        var all = RunPrivacyCheck(all: true, denylist);
        Assert.NotEqual(0, all.ExitCode);
        Assert.Contains("a tracked file's path contains a deny-listed term; run this script locally to see which", all.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(relativePath, all.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(relativePath, all.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Blocks_binary_files_by_path_in_staged_and_all_modes()
    {
        var relativePath = "images/northwind.png";
        var fullPath = Path.Combine(_repo, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllBytes(fullPath, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D]);
        RunGit("add", "--", relativePath);

        var staged = RunPrivacyCheck(all: false, "Northwind");
        Assert.NotEqual(0, staged.ExitCode);
        Assert.Contains($"{relativePath}: file path contains a deny-listed term", staged.Stdout, StringComparison.Ordinal);

        RunGit("commit", "-q", "-m", "Commit binary file");

        var all = RunPrivacyCheck(all: true, "Northwind");
        Assert.NotEqual(0, all.ExitCode);
        Assert.Contains("a tracked file's path contains a deny-listed term; run this script locally to see which", all.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(relativePath, all.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void Omits_matching_path_from_content_and_secret_messages_in_all_mode()
    {
        var relativePath = "projects/northwind.md";
        var fakeSecret = "Account" + "Key=AAAAAAAAAAAAAAAAAAAA==";
        WriteRepoFile(relativePath, $"Notes for Northwind.\n{fakeSecret}\n");
        RunGit("add", "--", relativePath);

        var staged = RunPrivacyCheck(all: false, "Northwind");
        Assert.NotEqual(0, staged.ExitCode);
        Assert.Contains($"{relativePath}: file path contains a deny-listed term", staged.Stdout, StringComparison.Ordinal);
        Assert.Contains($"{relativePath}:1 contains a deny-listed term", staged.Stdout, StringComparison.Ordinal);
        Assert.Contains($"{relativePath}:2 looks like a secret or key", staged.Stdout, StringComparison.Ordinal);

        RunGit("commit", "-q", "-m", "Commit file matching path, content, and secret");

        var all = RunPrivacyCheck(all: true, "Northwind");
        Assert.NotEqual(0, all.ExitCode);
        Assert.Contains("a tracked file's path contains a deny-listed term; run this script locally to see which", all.Stdout, StringComparison.Ordinal);
        Assert.Contains("a tracked file (line 1) contains a deny-listed term", all.Stdout, StringComparison.Ordinal);
        Assert.Contains("a tracked file (line 2) looks like a secret or key", all.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("northwind", all.Stdout, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("northwind", all.Stderr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Scans_content_of_non_ascii_paths_in_staged_and_all_modes()
    {
        var relativePath = "examples/résumé.txt";
        WriteRepoFile(relativePath, "Worked at Northwind Traders.\n");
        RunGit("add", "--", relativePath);

        var staged = RunPrivacyCheck(all: false, "Northwind");
        Assert.NotEqual(0, staged.ExitCode);
        Assert.Contains($"{relativePath}:1 contains a deny-listed term", staged.Stdout, StringComparison.Ordinal);

        RunGit("commit", "-q", "-m", "Commit non-ASCII content file");

        var all = RunPrivacyCheck(all: true, "Northwind");
        Assert.NotEqual(0, all.ExitCode);
        Assert.Contains($"{relativePath}:1 contains a deny-listed term", all.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void Blocks_paths_matching_local_denylist_file()
    {
        WriteRepoFile(".privacy/denylist.txt", "# comment\nNorthwind\n");
        WriteRepoFile("projects/northwind.md", "Clean content.\n");
        RunGit("add", "--", "projects/northwind.md");

        var staged = RunPrivacyCheck(all: false, denylist: null);
        Assert.NotEqual(0, staged.ExitCode);
        Assert.Contains("projects/northwind.md: file path contains a deny-listed term", staged.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void Allows_clean_paths_unrelated_substrings_and_the_script_itself()
    {
        WriteRepoFile("src/Runtime/TimeTests.cs", "public class TimeTests {}\n");
        RunGit("add", "--", "src/Runtime/TimeTests.cs");

        var substringCheck = RunPrivacyCheck(all: false, "Tim");
        Assert.Equal(0, substringCheck.ExitCode);

        RunGit("commit", "-q", "-m", "Commit clean file");

        var cleanAll = RunPrivacyCheck(all: true, "Northwind");
        Assert.Equal(0, cleanAll.ExitCode);

        var selfExcluded = RunPrivacyCheck(all: true, "privacy");
        Assert.Equal(0, selfExcluded.ExitCode);

        var emptyStaged = RunPrivacyCheck(all: false, "Northwind");
        Assert.Equal(0, emptyStaged.ExitCode);
    }

    public void Dispose()
    {
        if (!Directory.Exists(_repo))
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            foreach (var file in Directory.EnumerateFiles(_repo, "*", SearchOption.AllDirectories))
            {
                if ((File.GetAttributes(file) & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
            }
        }

        Directory.Delete(_repo, recursive: true);
    }

    private void WriteRepoFile(string relativePath, string content)
    {
        var fullPath = Path.Combine(_repo, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private void RunGit(params string[] args)
    {
        var result = RunProcess("git", args, env: null);
        Assert.True(result.ExitCode == 0, $"git {string.Join(' ', args)} failed ({result.ExitCode}): {result.Stderr}");
    }

    private ProcessResult RunPrivacyCheck(bool all, string? denylist)
    {
        var args = all
            ? new[] { "scripts/privacy-check.sh", "--all" }
            : new[] { "scripts/privacy-check.sh" };
        return RunProcess(_shell, args, denylist);
    }

    private ProcessResult RunProcess(string fileName, string[] args, string? env)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = _repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment.Remove("PRIVACY_DENYLIST");
        if (env is not null)
        {
            psi.Environment["PRIVACY_DENYLIST"] = env;
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start '{fileName}'.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return new ProcessResult(process.ExitCode, stdoutTask.Result, stderrTask.Result);
    }

    private static string FindPosixShell()
    {
        if (!OperatingSystem.IsWindows())
        {
            return "/bin/sh";
        }

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var sh = Path.Combine(dir, "sh.exe");
            if (File.Exists(sh))
            {
                return sh;
            }

            var git = Path.Combine(dir, "git.exe");
            if (File.Exists(git))
            {
                var candidate = Path.GetFullPath(Path.Combine(dir, "..", "bin", "sh.exe"));
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        var defaultGitSh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "sh.exe");
        if (File.Exists(defaultGitSh))
        {
            return defaultGitSh;
        }

        throw new InvalidOperationException("Could not find sh.exe to test scripts/privacy-check.sh.");
    }

    private sealed record ProcessResult(int ExitCode, string Stdout, string Stderr);
}
