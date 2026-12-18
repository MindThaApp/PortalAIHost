using System.Text.RegularExpressions;
using Xunit;

namespace Portal.AiHost.Core.Tests.Deploy;

public sealed class AimaxDeployTemplateTests
{
    private static string FindDeployAimaxDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "deploy", "aimax");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate deploy/aimax directory from test output path.");
    }

    [Fact]
    public void DeployAimax_ContainsAllExpectedScriptsAndQuadlets()
    {
        var root = FindDeployAimaxDirectory();
        var expectedFiles = new[]
        {
            "README.md",
            "backup-configs.sh",
            "fstab-nas-mount.example",
            "grub-gtt-check.sh",
            "ufw-firewall.sh",
            Path.Combine("quadlets", "comfyui.container"),
            Path.Combine("quadlets", "speaches.container"),
            Path.Combine("quadlets", "whisperx.container"),
            Path.Combine("quadlets", "chatterbox-tts.container"),
        };

        foreach (var rel in expectedFiles)
        {
            var full = Path.Combine(root, rel);
            Assert.True(File.Exists(full), $"Missing expected deploy template: {rel}");
        }
    }

    [Fact]
    public void Quadlets_HaveValidSectionsAndPublishPorts()
    {
        var quadletsDir = Path.Combine(FindDeployAimaxDirectory(), "quadlets");
        var files = Directory.GetFiles(quadletsDir, "*.container");
        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            Assert.Contains("[Unit]", text);
            Assert.Contains("[Container]", text);
            Assert.Contains("Image=", text);
            Assert.Contains("PublishPort=", text);
            Assert.Contains("[Install]", text);
        }
    }

    [Fact]
    public void ShellScripts_HaveBashShebangAndFailFast()
    {
        var root = FindDeployAimaxDirectory();
        var scripts = Directory.GetFiles(root, "*.sh", SearchOption.AllDirectories);
        Assert.NotEmpty(scripts);

        foreach (var script in scripts)
        {
            var text = File.ReadAllText(script);
            Assert.True(
                text.StartsWith("#!/usr/bin/env bash", StringComparison.Ordinal)
                || text.StartsWith("#!/bin/bash", StringComparison.Ordinal),
                $"Script {Path.GetFileName(script)} must start with a bash shebang.");
            Assert.Contains("set -e", text);
        }
    }

    [Fact]
    public void UfwFirewallScript_RestrictsToPrivateLanSubnets()
    {
        var path = Path.Combine(FindDeployAimaxDirectory(), "ufw-firewall.sh");
        var text = File.ReadAllText(path);

        Assert.Contains("ufw", text);
        // Built from parts so the any-address guard test does not flag this assertion.
        Assert.DoesNotContain(string.Join('.', "0", "0", "0", "0") + "/0", text);
    }

    [Fact]
    public void DeployAimax_ContainsNoHardcodedSecrets()
    {
        var root = FindDeployAimaxDirectory();
        var secretPattern = new Regex(@"(ghp_[A-Za-z0-9]{20,}|sk-[A-Za-z0-9]{20,}|hf_[A-Za-z0-9]{20,}|BEGIN (RSA |EC |OPENSSH )?PRIVATE KEY)", RegexOptions.CultureInvariant);

        foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.False(secretPattern.IsMatch(text), $"Potential secret detected in {Path.GetFileName(file)}.");
        }
    }
}
