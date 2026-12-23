using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PortalAIHost.Flyout.Tests;
using Xunit;

namespace Portal.AiHost.Core.Tests;

public sealed class WindowTestSessionGuardTests
{
    private const string ExpectedReason = "opens windows: run in the isolated test session";

    [Theory]
    [InlineData(1, 1u, "OwnerUser", ExpectedReason)]
    [InlineData(1, 1u, "TEST-PC\\OwnerUser", ExpectedReason)]
    [InlineData(1, 1u, "SpTest", ExpectedReason)]
    [InlineData(1, 1u, "TEST-PC\\SpTest", ExpectedReason)]
    [InlineData(2, 1u, "OwnerUser", ExpectedReason)]
    [InlineData(2, 1u, "TEST-PC\\OwnerUser", ExpectedReason)]
    [InlineData(2, 1u, "", ExpectedReason)]
    [InlineData(2, 1u, null, ExpectedReason)]
    [InlineData(2, 1u, "SpTest2", ExpectedReason)]
    [InlineData(2, 1u, "SpTest", null)]
    [InlineData(2, 1u, "sptest", null)]
    [InlineData(2, 1u, "TEST-PC\\SpTest", null)]
    public void Only_the_test_account_outside_the_console_session_may_open_windows(
        int currentSessionId,
        uint activeConsoleSessionId,
        string? currentUserName,
        string? expectedReason)
    {
        var actual = WindowTestSessionGuard.SkipReasonIfBlocked(
            currentSessionId,
            activeConsoleSessionId,
            currentUserName);

        Assert.Equal(expectedReason, actual);
    }

    [Fact]
    public void Flyout_tests_all_pass_through_WindowTestSessionGuard_before_starting_processes_or_windows()
    {
        var repoRoot = FindRepoRoot();
        var flyoutDir = Path.Combine(repoRoot, "tests", "PortalAIHost.Flyout.Tests");
        Assert.True(Directory.Exists(flyoutDir), $"Missing {flyoutDir}");

        var guardPath = Path.Combine(flyoutDir, "WindowTestSessionGuard.cs");
        Assert.True(File.Exists(guardPath), $"Missing {guardPath}");
        var guardSource = File.ReadAllText(guardPath);
        Assert.Contains("WTSGetActiveConsoleSessionId", guardSource, StringComparison.Ordinal);
        Assert.Contains(ExpectedReason, guardSource, StringComparison.Ordinal);
        Assert.DoesNotContain("owner-away.flag", guardSource, StringComparison.Ordinal);
        Assert.DoesNotContain("GetEnvironmentVariable", guardSource, StringComparison.Ordinal);
        Assert.DoesNotContain("File.", guardSource, StringComparison.Ordinal);

        var csFiles = Directory.EnumerateFiles(flyoutDir, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(Path.GetFullPath(p), Path.GetFullPath(guardPath), StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Assert.NotEmpty(csFiles);

        var testMethodCount = 0;

        foreach (var file in csFiles)
        {
            var text = File.ReadAllText(file);
            var rel = Path.GetRelativePath(repoRoot, file);

            Assert.DoesNotContain("PORTAL_OWNER_AWAY_FLAG", text, StringComparison.Ordinal);
            Assert.DoesNotContain("OwnerAwayFlagExists", text, StringComparison.Ordinal);
            Assert.DoesNotContain("owner-away.flag", text, StringComparison.Ordinal);

            if (text.Contains("void RunIfOwnerAway(", StringComparison.Ordinal))
            {
                var helperBody = ExtractMethodBody(text, "RunIfOwnerAway");
                var guardCall = helperBody.IndexOf("WindowTestSessionGuard.SkipIfBlocked(", StringComparison.Ordinal);
                Assert.True(guardCall >= 0, $"{rel}: RunIfOwnerAway must call WindowTestSessionGuard.SkipIfBlocked().");
                var mutexCall = helperBody.IndexOf("new Mutex", StringComparison.Ordinal);
                if (mutexCall >= 0)
                {
                    Assert.True(guardCall < mutexCall, $"{rel}: WindowTestSessionGuard.SkipIfBlocked() must run before Mutex/Thread.");
                }
            }

            if (Regex.IsMatch(text, @"\[(?:Fact|Theory)\b"))
            {
                Assert.True(
                    text.Contains("RunIfOwnerAway(", StringComparison.Ordinal) ||
                    text.Contains("WindowTestSessionGuard.SkipIfBlocked(", StringComparison.Ordinal),
                    $"{rel}: window-opening test class misses the session guard.");

                foreach (var body in ExtractTestMethodBodies(text))
                {
                    testMethodCount++;
                    var usesGuard = body.Contains("RunIfOwnerAway(", StringComparison.Ordinal) ||
                                    body.Contains("WindowTestSessionGuard.SkipIfBlocked(", StringComparison.Ordinal);
                    Assert.True(usesGuard, $"{rel}: a test method does not enter through WindowTestSessionGuard / RunIfOwnerAway.");
                }
            }
        }

        Assert.True(testMethodCount > 0, "Expected at least one test method in PortalAIHost.Flyout.Tests.");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PortalAIHost.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("PortalAIHost.slnx not found.");
    }

    private static string ExtractMethodBody(string source, string methodName)
    {
        var match = Regex.Match(source, $@"\b{Regex.Escape(methodName)}\s*\([^)]*\)\s*\{{");
        Assert.True(match.Success, $"Method {methodName} not found.");
        return SliceBalancedBraces(source, match.Index + match.Length - 1);
    }

    private static IEnumerable<string> ExtractTestMethodBodies(string source)
    {
        var matches = Regex.Matches(source, @"\[(?:Fact|Theory)[^\]]*\]\s*(?:\[[^\]]*\]\s*)*(?:public|internal|private)\s+(?:async\s+)?(?:Task|void)\s+\w+\s*\([^)]*\)\s*\{");
        foreach (Match match in matches)
        {
            yield return SliceBalancedBraces(source, match.Index + match.Length - 1);
        }
    }

    private static string SliceBalancedBraces(string source, int openBraceIndex)
    {
        var depth = 0;
        for (var i = openBraceIndex; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
            }
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return source[openBraceIndex..(i + 1)];
                }
            }
        }

        throw new InvalidOperationException("Unbalanced braces in source file.");
    }
}
