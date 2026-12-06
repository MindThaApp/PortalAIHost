namespace PortalAIHost.App.Pages.Settings;

/// <summary>A Settings topic page. It can bring a part of itself into view when a link names one.</summary>
public interface ISettingsTopic
{
    /// <summary>Scrolls to the part of the page the anchor names (for example "performance"); ignores unknown anchors.</summary>
    void ShowAnchor(string? anchor);
}
