using System.Text.RegularExpressions;
using Xunit;

namespace Portal.AiHost.Core.Tests;

/// <summary>
/// Source-audit guard: gated tests (owner-away.flag, environment variables, missing tools/builds, or machine capabilities)
/// must call <c>Assert.Skip</c> / <c>Assert.SkipUnless</c> / <c>Assert.SkipWhen</c> rather than returning early and reporting PASSED.
/// </summary>
public sealed class NoSilentSkipGuardTests
{
    private static readonly Regex GatedCondition = new(
        @"OwnerAway|owner-away|GetEnvironmentVariable|File\.Exists|Directory\.Exists|ffmpeg|_ffmpeg|CreateSymbolicLink|OSSupportsIPv6",
        RegexOptions.Compiled);

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PortalAIHost.slnx")))
                return dir.FullName;
        }
        throw new InvalidOperationException("PortalAIHost.slnx not found above the test folder.");
    }

    [Fact]
    public void Gated_tests_skip_explicitly_and_never_return_silently()
    {
        var testsRoot = Path.Combine(RepoRoot(), "tests");
        var sep = Path.DirectorySeparatorChar;
        var files = Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}bin{sep}", StringComparison.OrdinalIgnoreCase)
                     && !f.Contains($"{sep}obj{sep}", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(Path.GetFileName(f), "NoSilentSkipGuardTests.cs", StringComparison.Ordinal))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Assert.NotEmpty(files);

        var offenders = new List<string>();
        foreach (var file in files)
        {
            var rel = Path.GetRelativePath(RepoRoot(), file).Replace('\\', '/');
            var lines = File.ReadAllLines(file);

            for (var i = 0; i < lines.Length; i++)
            {
                if (!Regex.IsMatch(lines[i], @"\bRunIfOwnerAway\s*\(") || !lines[i].Contains("Action", StringComparison.Ordinal))
                    continue;

                var body = SliceBraceBlock(lines, i);
                if (Regex.IsMatch(body, @"\breturn\s*;") && !body.Contains("Assert.Skip", StringComparison.Ordinal))
                    offenders.Add($"{rel}:{i + 1} RunIfOwnerAway returns silently without Assert.Skip");
            }

            for (var i = 0; i < lines.Length; i++)
            {
                if (!Regex.IsMatch(lines[i], @"^\s*\[(Fact|Theory)\b"))
                    continue;

                var sigIdx = i + 1;
                while (sigIdx < lines.Length && !lines[sigIdx].Contains('('))
                    sigIdx++;
                if (sigIdx >= lines.Length)
                    continue;

                var bodyStart = sigIdx;
                while (bodyStart < lines.Length && !lines[bodyStart].Contains('{') && !lines[bodyStart].Contains("=>"))
                    bodyStart++;
                if (bodyStart >= lines.Length || !lines[bodyStart].Contains('{'))
                    continue;

                var methodLines = SliceBraceBlockLines(lines, bodyStart);
                for (var j = 0; j < methodLines.Count; j++)
                {
                    var trimmed = methodLines[j].Trim();
                    if (!Regex.IsMatch(trimmed, @"^(?:return\s*;(\s*//.*)?$|\{\s*return\s*;\s*\})"))
                        continue;

                    var context = string.Join("\n", methodLines.Skip(Math.Max(0, j - 5)).Take(6));
                    if (GatedCondition.IsMatch(context) && !context.Contains("Assert.", StringComparison.Ordinal))
                        offenders.Add($"{rel}:{bodyStart + j + 1} gated early return without Assert.Skip");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Silent early returns found:\n" + string.Join('\n', offenders));
    }

    private static string SliceBraceBlock(string[] lines, int startLine) =>
        string.Join("\n", SliceBraceBlockLines(lines, startLine));

    private static List<string> SliceBraceBlockLines(string[] lines, int startLine)
    {
        var result = new List<string>();
        var depth = 0;
        var started = false;
        for (var i = startLine; i < lines.Length; i++)
        {
            var line = lines[i];
            result.Add(line);
            foreach (var ch in line)
            {
                if (ch == '{') { depth++; started = true; }
                else if (ch == '}') depth--;
            }
            if (started && depth <= 0)
                break;
        }
        return result;
    }
}
