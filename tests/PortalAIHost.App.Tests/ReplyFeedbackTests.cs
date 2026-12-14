using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

/// <summary>Every model answer on the Try it page carries a Feedback button that reuses the existing mail link.</summary>
public class ReplyFeedbackTests
{
    [Fact]
    public void Reply_feedback_link_is_a_mail_link_with_only_a_subject()
    {
        Assert.StartsWith("mailto:", Links.ReplyFeedbackUrl);
        Assert.Contains("subject=", Links.ReplyFeedbackUrl);
        Assert.DoesNotContain("body=", Links.ReplyFeedbackUrl);
        Assert.Equal(new Uri(Links.FeedbackUrl).AbsolutePath, new Uri(Links.ReplyFeedbackUrl).AbsolutePath);
    }

    [Fact]
    public void A_message_only_offers_feedback_once_it_has_text()
    {
        var m = new TryItMessage(false);
        Assert.False(m.HasText);
        var raised = false;
        m.PropertyChanged += (_, e) => raised |= e.PropertyName == nameof(TryItMessage.HasText);
        m.Text = "Hello";
        Assert.True(m.HasText);
        Assert.True(raised);
    }
}
