using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

/// <summary>
/// Covers feedback payload building, redaction, opt-in example inclusion, opt-out rules,
/// window-only screenshot wiring, and the local per-result feedback store (temp dirs only, no network).
/// </summary>
public class FeedbackTests
{
    private sealed class FakeFeedbackSender : IFeedbackSender
    {
        public bool IsAvailable { get; set; } = true;
        public bool IsEnabled { get; set; } = true;
        public FeedbackSendStatus NextStatus { get; set; } = FeedbackSendStatus.Sent;
        public List<(FeedbackPayload Payload, byte[]? Screenshot)> Sent { get; } = [];

        public Task<FeedbackSendStatus> SendAsync(FeedbackPayload payload, byte[]? screenshotPng, CancellationToken ct = default)
        {
            if (!IsAvailable) return Task.FromResult(FeedbackSendStatus.Unavailable);
            if (!IsEnabled) return Task.FromResult(FeedbackSendStatus.OptedOut);
            Sent.Add((payload, screenshotPng));
            return Task.FromResult(NextStatus);
        }
    }

    private sealed class FakeWindowCapturer(FeedbackScreenshot? shot) : IWindowScreenshotCapturer
    {
        public int Calls { get; private set; }

        public Task<FeedbackScreenshot?> CaptureOwnWindowAsync(CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(shot);
        }
    }

    [Fact]
    public void Redactor_removes_paths_model_files_urls_emails_ips_and_names()
    {
        var raw = @"Failed loading C:\Users\Alice\Models\qwen3-8b.gguf from \\nas\models\flux.safetensors or /home/alice/a.onnx; see https://example.test/x mail alice@example.com ip 192.168.1.42 on WORKSTATION99 by AliceUser";
        var scrubbed = FeedbackRedactor.Scrub(raw, userName: "AliceUser", machineName: "WORKSTATION99");

        Assert.DoesNotContain(@"C:\Users\Alice", scrubbed);
        Assert.DoesNotContain("qwen3-8b.gguf", scrubbed);
        Assert.DoesNotContain("flux.safetensors", scrubbed);
        Assert.DoesNotContain("a.onnx", scrubbed);
        Assert.DoesNotContain("https://example.test", scrubbed);
        Assert.DoesNotContain("alice@example.com", scrubbed);
        Assert.DoesNotContain("192.168.1.42", scrubbed);
        Assert.DoesNotContain("WORKSTATION99", scrubbed);
        Assert.DoesNotContain("AliceUser", scrubbed);
        Assert.Contains(FeedbackRedactor.PathMark, scrubbed);
    }

    [Fact]
    public void Payload_never_includes_prompt_output_or_model_when_include_example_is_false()
    {
        var example = new FeedbackExampleContext(
            ResultKind: "chat",
            ModelName: "Qwen 3 8B",
            Prompt: "Summarize my confidential medical report",
            Output: "Your confidential blood test results show...",
            Rating: "Negative",
            Reason: "Missed key date");

        var payload = FeedbackPayloadBuilder.Build(
            FeedbackKind.Problem,
            "The reply was cut off early.",
            "1.0.11",
            "Windows 11",
            screenshot: null,
            example: example,
            includeExample: false);

        Assert.False(payload.ExampleIncluded);
        Assert.Null(payload.RedactedExample);
        Assert.DoesNotContain("confidential", payload.PreviewText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("blood test", payload.PreviewText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Qwen 3 8B", payload.PreviewText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Example: Not included", payload.PreviewText);
        Assert.Equal(payload.PreviewText, payload.WireMessage);
    }

    [Fact]
    public void Payload_includes_redacted_example_only_when_explicitly_checked()
    {
        var example = new FeedbackExampleContext(
            ResultKind: "chat",
            ModelName: @"C:\Models\qwen3-8b.gguf",
            Prompt: "Check my file at D:\\Private\\tax.pdf",
            Output: "Found issue in /home/user/tax.pdf",
            Rating: "Negative",
            Reason: "Truncated");

        var payload = FeedbackPayloadBuilder.Build(
            FeedbackKind.Idea,
            "Please keep longer context.",
            "1.0.11",
            "Windows 11",
            screenshot: new FeedbackScreenshot([1, 2, 3, 4], 1100, 760),
            example: example,
            includeExample: true);

        Assert.True(payload.ExampleIncluded);
        Assert.True(payload.ScreenshotIncluded);
        Assert.Equal(1100, payload.ScreenshotWidth);
        Assert.Equal(760, payload.ScreenshotHeight);
        Assert.Contains("Example: Included (redacted)", payload.PreviewText);
        Assert.Contains("Screenshot: Window only (1100x760 PNG", payload.PreviewText);
        Assert.DoesNotContain(@"C:\Models", payload.PreviewText);
        Assert.DoesNotContain("qwen3-8b.gguf", payload.PreviewText);
        Assert.DoesNotContain(@"D:\Private", payload.PreviewText);
        Assert.DoesNotContain("/home/user/tax.pdf", payload.PreviewText);
    }

    [Fact]
    public async Task Dialog_respects_opt_out_and_blocks_sending()
    {
        var sender = new FakeFeedbackSender { IsAvailable = true, IsEnabled = false };
        var vm = new FeedbackDialogViewModel(new KeyStrings(), sender);
        vm.Message = "Great app!";

        Assert.True(vm.IsOptedOut);
        Assert.True(vm.ShowOptOutBanner);
        Assert.False(vm.CanSend);

        var status = await vm.SendAsync();
        Assert.Equal(FeedbackSendStatus.OptedOut, status);
        Assert.Empty(sender.Sent);
    }

    [Fact]
    public async Task Dialog_sends_with_selected_type_and_optional_window_screenshot()
    {
        var sender = new FakeFeedbackSender { IsAvailable = true, IsEnabled = true };
        var shot = new FeedbackScreenshot([0x89, 0x50, 0x4E, 0x47], 800, 600);
        var capturer = new FakeWindowCapturer(shot);
        var example = new FeedbackExampleContext("image", "Flux", "sunset", "generated image");
        var vm = new FeedbackDialogViewModel(new KeyStrings(), sender, capturer, example);

        // Example is OFF by default.
        Assert.False(vm.IncludeExample);
        vm.KindIndex = 2; // Praise
        vm.Message = "Fast local inference!";
        await vm.SetIncludeScreenshotAsync(true);

        Assert.Equal(1, capturer.Calls);
        Assert.True(vm.IncludeScreenshot);
        Assert.True(vm.CanSend);

        var status = await vm.SendAsync();
        Assert.Equal(FeedbackSendStatus.Sent, status);
        Assert.True(vm.SentSuccessfully);
        var sent = Assert.Single(sender.Sent);
        Assert.Equal(FeedbackKind.Praise, sent.Payload.Kind);
        Assert.True(sent.Payload.ScreenshotIncluded);
        Assert.False(sent.Payload.ExampleIncluded);
        Assert.Equal(shot.PngBytes, sent.Screenshot);
    }

    [Fact]
    public void Local_feedback_store_persists_updates_removes_and_clears_in_temp_dir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pah-local-feedback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new LocalFeedbackStore(dir);
            var changes = 0;
            store.Changed += () => changes++;

            Assert.Empty(store.Load());

            var saved = store.SaveOrUpdate(new LocalFeedbackEntry(
                Id: "item-1",
                CreatedUtc: DateTimeOffset.UtcNow,
                ResultKind: "chat",
                Rating: LocalFeedbackRating.Positive,
                Reason: "Clear and accurate",
                ModelName: "Qwen 3 8B",
                Snippet: "Here is the answer."));

            Assert.Equal("item-1", saved.Id);
            Assert.Equal(1, changes);

            // Reload from a fresh instance to verify disk persistence.
            var reloaded = new LocalFeedbackStore(dir).Load();
            var entry = Assert.Single(reloaded);
            Assert.Equal(LocalFeedbackRating.Positive, entry.Rating);
            Assert.Equal("Clear and accurate", entry.Reason);

            // Update same Id with new rating + reason.
            store.SaveOrUpdate(entry with { Rating = LocalFeedbackRating.Negative, Reason = "Too short" });
            var afterUpdate = store.Load();
            Assert.Single(afterUpdate);
            Assert.Equal(LocalFeedbackRating.Negative, afterUpdate[0].Rating);
            Assert.Equal("Too short", afterUpdate[0].Reason);

            // Add second item, remove first, then clear all.
            store.SaveOrUpdate(new LocalFeedbackEntry("item-2", DateTimeOffset.UtcNow, "image", LocalFeedbackRating.Positive, null, "SDXL", "Image output"));
            Assert.Equal(2, store.Load().Count);
            Assert.True(store.Remove("item-1"));
            Assert.Equal("item-2", Assert.Single(store.Load()).Id);

            store.Clear();
            Assert.Empty(store.Load());
            Assert.Empty(new LocalFeedbackStore(dir).Load());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Local_feedback_view_model_displays_and_clears_store_entries()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pah-local-fb-vm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new LocalFeedbackStore(dir);
            store.SaveOrUpdate(new LocalFeedbackEntry("a", DateTimeOffset.UtcNow, "chat", LocalFeedbackRating.Positive, "Helpful", "Qwen 3", "Answer A"));
            store.SaveOrUpdate(new LocalFeedbackEntry("b", DateTimeOffset.UtcNow, "image", LocalFeedbackRating.Negative, "Blurry", "Flux", "Image B"));

            using var vm = new LocalFeedbackViewModel(store, new InlineDispatcher(), new KeyStrings());
            Assert.True(vm.HasItems);
            Assert.Equal(2, vm.Items.Count);
            Assert.Equal("Vm_LocalFeedbackSummary:2|1|1", vm.SummaryText);

            vm.RemoveItemCommand.Execute("a");
            Assert.Single(vm.Items);

            vm.ClearAllCommand.Execute(null);
            Assert.Empty(vm.Items);
            Assert.False(vm.HasItems);
            Assert.Equal("Vm_LocalFeedbackEmpty", vm.SummaryText);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task TryIt_rating_saves_thumbs_and_optional_reason_locally()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pah-tryit-fb-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var rig = new Rig(FakeScenario.Loaded);
            await rig.Shell.RefreshAsync();
            var store = new LocalFeedbackStore(dir);
            var vm = new TryItViewModel(rig.Shell, rig.Ui, rig.Strings, store);

            vm.Prompt = "Hello";
            await vm.SendCommand.ExecuteAsync(null);

            var reply = Assert.Single(vm.Messages, m => m.IsAssistant);
            Assert.True(reply.CanRate);

            vm.RateMessage(reply, LocalFeedbackRating.Negative);
            Assert.True(reply.IsRatedNegative);
            Assert.True(reply.ShowReasonInput);
            Assert.Single(store.Load());

            reply.Reason = "Could be more concise";
            vm.SaveRatingReason(reply);
            Assert.False(reply.ShowReasonInput);
            var saved = Assert.Single(store.Load());
            Assert.Equal(LocalFeedbackRating.Negative, saved.Rating);
            Assert.Equal("Could be more concise", saved.Reason);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Settings_search_index_includes_feedback_and_learning()
    {
        Assert.Contains(SettingsSearchIndex.Entries, e => e.Page == SettingsSections.Privacy && e.Anchor == "feedback" && e.TitleUid == "SettingsFeedbackHeader");
        Assert.Contains(SettingsSearchIndex.Entries, e => e.Page == SettingsSections.Privacy && e.Anchor == "sendfeedback" && e.TitleUid == "SettingsSendFeedback");
        Assert.Equal((SettingsSections.Privacy, "feedback"), SettingsSections.Parse("feedback"));
    }
}
