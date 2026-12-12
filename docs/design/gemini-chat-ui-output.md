# Modern Chat UI for Portal AI Apps

```xml src/PortalChatUI/Helpers/ChatThemeResources.xaml
<ResourceDictionary
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <ResourceDictionary.ThemeDictionaries>
        <ResourceDictionary x:Key="Default">
            <SolidColorBrush x:Key="UserBubbleBrush" Color="#1F0078D4" />
            <SolidColorBrush x:Key="AssistantBubbleBrush" Color="#14FFFFFF" />
            <SolidColorBrush x:Key="CodeBlockBackgroundBrush" Color="#26000000" />
            <SolidColorBrush x:Key="SidebarAcrylicTintBrush" Color="#CC202020" />
        </ResourceDictionary>
        <ResourceDictionary x:Key="Light">
            <SolidColorBrush x:Key="UserBubbleBrush" Color="#1A0078D4" />
            <SolidColorBrush x:Key="AssistantBubbleBrush" Color="#0A000000" />
            <SolidColorBrush x:Key="CodeBlockBackgroundBrush" Color="#0F000000" />
            <SolidColorBrush x:Key="SidebarAcrylicTintBrush" Color="#CCF3F3F3" />
        </ResourceDictionary>
        <ResourceDictionary x:Key="HighContrast">
            <SolidColorBrush x:Key="UserBubbleBrush" Color="{ThemeResource SystemColorHighlightColor}" />
            <SolidColorBrush x:Key="AssistantBubbleBrush" Color="{ThemeResource SystemColorWindowColor}" />
            <SolidColorBrush x:Key="CodeBlockBackgroundBrush" Color="{ThemeResource SystemColorWindowColor}" />
            <SolidColorBrush x:Key="SidebarAcrylicTintBrush" Color="{ThemeResource SystemColorWindowColor}" />
        </ResourceDictionary>
    </ResourceDictionary.ThemeDictionaries>
</ResourceDictionary>
```

```xml src/PortalChatUI/Styles/ChatStyles.xaml
<ResourceDictionary
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Style x:Key="ChatIconButtonStyle" TargetType="Button" BasedOn="{StaticResource SubtleButtonStyle}">
        <Setter Property="MinWidth" Value="48" />
        <Setter Property="MinHeight" Value="48" />
        <Setter Property="Padding" Value="8" />
        <Setter Property="CornerRadius" Value="6" />
    </Style>
    <Style x:Key="ChatPillButtonStyle" TargetType="Button" BasedOn="{StaticResource AccentButtonStyle}">
        <Setter Property="CornerRadius" Value="18" />
        <Setter Property="Padding" Value="14,6" />
    </Style>
</ResourceDictionary>
```

```csharp src/PortalChatUI/Services/MarkdownParser.cs
using System.Text.RegularExpressions;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Windows.UI.Text;

namespace PortalChatUI.Services;

/// <summary>
/// Converts markdown text into WinUI 3 <see cref="Block"/> elements for a <see cref="RichTextBlock"/>.
/// </summary>
public static partial class MarkdownParser
{
    [GeneratedRegex(@"(\*\*[^*]+\*\*|\*[^*]+\*|`[^`]+`)")]
    private static partial Regex InlineTokenRegex();

    /// <summary>
    /// Populates a <see cref="RichTextBlock"/> with parsed markdown blocks (headings, lists, paragraphs, inline formatting).
    /// </summary>
    public static void PopulateRichTextBlock(RichTextBlock target, string markdown)
    {
        target.Blocks.Clear();
        if (string.IsNullOrEmpty(markdown)) return;

        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd();
            var para = new Paragraph();

            if (line.StartsWith("### "))
            {
                para.FontSize = 16;
                para.FontWeight = FontWeights.SemiBold;
                AppendInlines(para, line[4..]);
            }
            else if (line.StartsWith("## "))
            {
                para.FontSize = 18;
                para.FontWeight = FontWeights.SemiBold;
                AppendInlines(para, line[3..]);
            }
            else if (line.StartsWith("# "))
            {
                para.FontSize = 20;
                para.FontWeight = FontWeights.Bold;
                AppendInlines(para, line[2..]);
            }
            else if (line.StartsWith("- ") || line.StartsWith("* "))
            {
                para.Inlines.Add(new Run { Text = "• " });
                AppendInlines(para, line[2..]);
            }
            else
            {
                AppendInlines(para, line);
            }

            target.Blocks.Add(para);
        }
    }

    private static void AppendInlines(Paragraph para, string text)
    {
        int lastIdx = 0;
        foreach (Match match in InlineTokenRegex().Matches(text))
        {
            if (match.Index > lastIdx)
            {
                para.Inlines.Add(new Run { Text = text[lastIdx..match.Index] });
            }

            var token = match.Value;
            if (token.StartsWith("**") && token.EndsWith("**"))
            {
                var bold = new Bold();
                bold.Inlines.Add(new Run { Text = token[2..^2] });
                para.Inlines.Add(bold);
            }
            else if (token.StartsWith('*') && token.EndsWith('*'))
            {
                var italic = new Italic();
                italic.Inlines.Add(new Run { Text = token[1..^1] });
                para.Inlines.Add(italic);
            }
            else if (token.StartsWith('`') && token.EndsWith('`'))
            {
                para.Inlines.Add(new Run
                {
                    Text = token[1..^1],
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Code, Consolas")
                });
            }

            lastIdx = match.Index + match.Length;
        }

        if (lastIdx < text.Length)
        {
            para.Inlines.Add(new Run { Text = text[lastIdx..] });
        }
    }
}
```

```csharp src/PortalChatUI/ViewModels/MessageViewModel.cs
using CommunityToolkit.Mvvm.ComponentModel;

namespace PortalChatUI.ViewModels;

/// <summary>
/// ViewModel representing a single chat message bubble.
/// </summary>
public sealed partial class MessageViewModel : ObservableObject
{
    [ObservableProperty] private string _id = Guid.NewGuid().ToString("N");
    [ObservableProperty] private string _role = "user";
    [ObservableProperty] private string _content = string.Empty;
    [ObservableProperty] private DateTimeOffset _timestamp = DateTimeOffset.Now;
    [ObservableProperty] private bool _isStreaming;
    [ObservableProperty] private string? _modelName;

    public bool IsUser => Role.Equals("user", StringComparison.OrdinalIgnoreCase);
    public string FormattedTimestamp => Timestamp.ToLocalTime().ToString("HH:mm");
}
```

```csharp src/PortalChatUI/ViewModels/ConversationViewModel.cs
using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PortalChatUI.ViewModels;

/// <summary>
/// Serializable model option for the model selector dropdown.
/// </summary>
public sealed record ModelOption(string Id, string DisplayName, string ParameterCount, string Provider);

/// <summary>
/// ViewModel representing a conversation item in the sidebar list.
/// </summary>
public sealed partial class ConversationViewModel : ObservableObject
{
    [ObservableProperty] private string _id = Guid.NewGuid().ToString("N");
    [ObservableProperty] private string _title = "New conversation";
    [ObservableProperty] private string _lastPreview = string.Empty;
    [ObservableProperty] private DateTimeOffset _updatedAt = DateTimeOffset.Now;
    [ObservableProperty] private string _modelName = string.Empty;
    [ObservableProperty] private string _folder = "General";
    [ObservableProperty] private string? _systemPrompt;

    public ObservableCollection<MessageViewModel> Messages { get; } = [];
    public bool HasCustomSystemPrompt => !string.IsNullOrWhiteSpace(SystemPrompt);
    public string RelativeTime => UpdatedAt.ToLocalTime().ToString("MMM d, HH:mm");
}

[JsonSerializable(typeof(List<ModelOption>))]
public sealed partial class ChatUiJsonContext : JsonSerializerContext;
```

```csharp src/PortalChatUI/ViewModels/ChatViewModel.cs
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PortalChatUI.ViewModels;

/// <summary>
/// Root ViewModel coordinating conversations, active message streaming, model selection, and search.
/// </summary>
public sealed partial class ChatViewModel : ObservableObject
{
    [ObservableProperty] private ConversationViewModel? _activeConversation;
    [ObservableProperty] private ModelOption? _selectedModel;
    [ObservableProperty] private string _draftText = string.Empty;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private bool _isGenerating;
    [ObservableProperty] private bool _hasUnreadMessages;

    private CancellationTokenSource? _generationCts;

    public ObservableCollection<ConversationViewModel> Conversations { get; } = [];
    public ObservableCollection<ModelOption> AvailableModels { get; } = [];

    public int EstimatedTokenCount => string.IsNullOrWhiteSpace(DraftText) ? 0 : Math.Max(1, DraftText.Length / 4);

    partial void OnDraftTextChanged(string value) => OnPropertyChanged(nameof(EstimatedTokenCount));

    [RelayCommand]
    public void NewConversation()
    {
        var conv = new ConversationViewModel
        {
            Title = "New conversation",
            ModelName = SelectedModel?.DisplayName ?? "Local Model"
        };
        Conversations.Insert(0, conv);
        ActiveConversation = conv;
    }

    [RelayCommand]
    public void StopGeneration()
    {
        _generationCts?.Cancel();
        IsGenerating = false;
    }

    [RelayCommand]
    public void DeleteConversation(ConversationViewModel? conv)
    {
        if (conv is null) return;
        Conversations.Remove(conv);
        if (ActiveConversation == conv)
        {
            ActiveConversation = Conversations.FirstOrDefault();
        }
    }

    [RelayCommand]
    public void DuplicateConversation(ConversationViewModel? conv)
    {
        if (conv is null) return;
        var copy = new ConversationViewModel
        {
            Title = $"{conv.Title} (Copy)",
            ModelName = conv.ModelName,
            SystemPrompt = conv.SystemPrompt
        };
        foreach (var msg in conv.Messages)
        {
            copy.Messages.Add(new MessageViewModel
            {
                Role = msg.Role,
                Content = msg.Content,
                Timestamp = msg.Timestamp,
                ModelName = msg.ModelName
            });
        }

        Conversations.Insert(0, copy);
        ActiveConversation = copy;
    }
}
```

```xml src/PortalChatUI/Controls/CodeBlockControl.xaml
<UserControl
    x:Class="PortalChatUI.Controls.CodeBlockControl"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Border Background="{ThemeResource CodeBlockBackgroundBrush}" CornerRadius="8" BorderThickness="1" BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}">
        <Grid>
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto" />
                <RowDefinition Height="*" />
            </Grid.RowDefinitions>
            <Grid Grid.Row="0" Padding="12,6" Background="{ThemeResource SubtleFillColorSecondaryBrush}">
                <TextBlock x:Name="LanguageLabel" Style="{StaticResource CaptionTextBlockStyle}" VerticalAlignment="Center" />
                <Button x:Name="CopyButton" Content="Copy" HorizontalAlignment="Right" Click="CopyButton_Click" />
            </Grid>
            <ScrollViewer Grid.Row="1" HorizontalScrollBarVisibility="Auto" Padding="12">
                <TextBlock x:Name="CodeText" FontFamily="Cascadia Code, Consolas" IsTextSelectionEnabled="True" TextWrapping="NoWrap" />
            </ScrollViewer>
        </Grid>
    </Border>
</UserControl>
```

```csharp src/PortalChatUI/Controls/CodeBlockControl.xaml.cs
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace PortalChatUI.Controls;

public sealed partial class CodeBlockControl : UserControl
{
    public CodeBlockControl() => InitializeComponent();

    public string Language { get => LanguageLabel.Text; set => LanguageLabel.Text = value; }
    public string Code { get => CodeText.Text; set => CodeText.Text = value; }

    private async void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        var dp = new DataPackage();
        dp.SetText(Code);
        Clipboard.SetContent(dp);
        CopyButton.Content = "Copied";
        await Task.Delay(1500);
        CopyButton.Content = "Copy";
    }
}
```

```xml src/PortalChatUI/Controls/StreamingTextBlock.xaml
<UserControl
    x:Class="PortalChatUI.Controls.StreamingTextBlock"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <RichTextBlock x:Name="ContentBlock" IsTextSelectionEnabled="True" TextWrapping="Wrap" />
</UserControl>
```

```csharp src/PortalChatUI/Controls/StreamingTextBlock.xaml.cs
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PortalChatUI.Services;

namespace PortalChatUI.Controls;

/// <summary>
/// Smoothly animates incoming streamed text characters and renders markdown.
/// </summary>
public sealed partial class StreamingTextBlock : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private string _targetText = string.Empty;
    private int _renderedLength;

    public StreamingTextBlock()
    {
        InitializeComponent();
        _timer.Tick += OnTick;
    }

    public void SetText(string text, bool animate)
    {
        _targetText = text ?? string.Empty;
        if (!animate)
        {
            _timer.Stop();
            _renderedLength = _targetText.Length;
            MarkdownParser.PopulateRichTextBlock(ContentBlock, _targetText);
            return;
        }

        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    private void OnTick(object? sender, object e)
    {
        if (_renderedLength >= _targetText.Length)
        {
            _timer.Stop();
            return;
        }

        _renderedLength = Math.Min(_targetText.Length, _renderedLength + 4);
        MarkdownParser.PopulateRichTextBlock(ContentBlock, _targetText[.._renderedLength]);
    }
}
```

```xml src/PortalChatUI/Controls/ModelSelectorControl.xaml
<UserControl
    x:Class="PortalChatUI.Controls.ModelSelectorControl"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:vm="using:PortalChatUI.ViewModels">
    <ComboBox x:Name="ModelCombo" MinWidth="220" PlaceholderText="Select a model">
        <ComboBox.ItemTemplate>
            <DataTemplate x:DataType="vm:ModelOption">
                <StackPanel Orientation="Horizontal" Spacing="8">
                    <TextBlock Text="{x:Bind DisplayName}" FontWeight="SemiBold" />
                    <TextBlock Text="{x:Bind ParameterCount}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                </StackPanel>
            </DataTemplate>
        </ComboBox.ItemTemplate>
    </ComboBox>
</UserControl>
```

```csharp src/PortalChatUI/Controls/ModelSelectorControl.xaml.cs
using Microsoft.UI.Xaml.Controls;

namespace PortalChatUI.Controls;

public sealed partial class ModelSelectorControl : UserControl
{
    public ModelSelectorControl() => InitializeComponent();
    public ComboBox InnerComboBox => ModelCombo;
}
```

```xml src/PortalChatUI/Controls/ChatMessageControl.xaml
<UserControl
    x:Class="PortalChatUI.Controls.ChatMessageControl"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:controls="using:PortalChatUI.Controls"
    PointerEntered="Root_PointerEntered"
    PointerExited="Root_PointerExited">
    <Grid Padding="12,6" MaxWidth="780">
        <Border x:Name="BubbleBorder" CornerRadius="12" Padding="14,10" Background="{ThemeResource AssistantBubbleBrush}">
            <StackPanel Spacing="6">
                <controls:StreamingTextBlock x:Name="BodyText" />
                <Grid x:Name="HoverBar" Opacity="0">
                    <TextBlock x:Name="TimestampText" Style="{StaticResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" VerticalAlignment="Center" />
                    <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" Spacing="4">
                        <Button Content="Copy" Click="Copy_Click" />
                        <Button x:Name="RegenerateButton" Content="Regenerate" Click="Regenerate_Click" />
                    </StackPanel>
                </Grid>
            </StackPanel>
        </Border>
    </Grid>
</UserControl>
```

```csharp src/PortalChatUI/Controls/ChatMessageControl.xaml.cs
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PortalChatUI.ViewModels;
using Windows.ApplicationModel.DataTransfer;

namespace PortalChatUI.Controls;

public sealed partial class ChatMessageControl : UserControl
{
    public event EventHandler<MessageViewModel>? RegenerateRequested;
    private MessageViewModel? _message;

    public ChatMessageControl() => InitializeComponent();

    public void Bind(MessageViewModel message)
    {
        _message = message;
        TimestampText.Text = message.FormattedTimestamp;
        BodyText.SetText(message.Content, message.IsStreaming);
        RegenerateButton.Visibility = message.IsUser ? Visibility.Collapsed : Visibility.Visible;
        BubbleBorder.HorizontalAlignment = message.IsUser ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    }

    private void Root_PointerEntered(object sender, PointerRoutedEventArgs e) => HoverBar.Opacity = 1;
    private void Root_PointerExited(object sender, PointerRoutedEventArgs e) => HoverBar.Opacity = 0;

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_message is null) return;
        var dp = new DataPackage();
        dp.SetText(_message.Content);
        Clipboard.SetContent(dp);
    }

    private void Regenerate_Click(object sender, RoutedEventArgs e)
    {
        if (_message is not null) RegenerateRequested?.Invoke(this, _message);
    }
}
```

```xml src/PortalChatUI/Controls/ChatInputControl.xaml
<UserControl
    x:Class="PortalChatUI.Controls.ChatInputControl"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:controls="using:PortalChatUI.Controls">
    <Border Background="{ThemeResource CardBackgroundFillColorDefaultBrush}" BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}" BorderThickness="1" CornerRadius="12" Padding="12">
        <Grid RowSpacing="8">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto" />
                <RowDefinition Height="Auto" />
            </Grid.RowDefinitions>
            <TextBox
                x:Name="PromptBox"
                Grid.Row="0"
                AcceptsReturn="True"
                TextWrapping="Wrap"
                MaxHeight="156"
                PlaceholderText="Message Portal AI..."
                BorderThickness="0"
                KeyDown="PromptBox_KeyDown" />
            <Grid Grid.Row="1">
                <StackPanel Orientation="Horizontal" Spacing="8">
                    <Button x:Name="AttachButton" Content="Attach" MinHeight="40" />
                    <controls:ModelSelectorControl x:Name="ModelPicker" />
                </StackPanel>
                <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" Spacing="10" VerticalAlignment="Center">
                    <TextBlock x:Name="TokenHint" Text="0 tokens" Style="{StaticResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" VerticalAlignment="Center" />
                    <Button x:Name="SendButton" Content="Send" Style="{StaticResource AccentButtonStyle}" MinHeight="40" Click="SendButton_Click" />
                </StackPanel>
            </Grid>
        </Grid>
    </Border>
</UserControl>
```

```csharp src/PortalChatUI/Controls/ChatInputControl.xaml.cs
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace PortalChatUI.Controls;

public sealed partial class ChatInputControl : UserControl
{
    public event EventHandler<string>? SendRequested;

    public ChatInputControl() => InitializeComponent();

    private void PromptBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;

        var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);

        if (ctrl || !shift)
        {
            e.Handled = true;
            Submit();
        }
    }

    private void SendButton_Click(object sender, RoutedEventArgs e) => Submit();

    private void Submit()
    {
        var text = PromptBox.Text.Trim();
        if (string.IsNullOrEmpty(text)) return;
        PromptBox.Text = string.Empty;
        SendRequested?.Invoke(this, text);
    }
}
```

```xml src/PortalChatUI/Controls/ConversationListControl.xaml
<UserControl
    x:Class="PortalChatUI.Controls.ConversationListControl"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:vm="using:PortalChatUI.ViewModels">
    <Grid Padding="12" RowSpacing="10" Background="{ThemeResource SidebarAcrylicTintBrush}">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
        </Grid.RowDefinitions>
        <Button Grid.Row="0" x:Name="NewChatButton" Content="New conversation" Style="{StaticResource AccentButtonStyle}" HorizontalAlignment="Stretch" MinHeight="44" />
        <AutoSuggestBox Grid.Row="1" x:Name="SearchBox" PlaceholderText="Search conversations..." QueryIcon="Find" />
        <ListView Grid.Row="2" x:Name="HistoryList">
            <ListView.ItemTemplate>
                <DataTemplate x:DataType="vm:ConversationViewModel">
                    <StackPanel Padding="4,8" Spacing="2">
                        <TextBlock Text="{x:Bind Title, Mode=OneWay}" Style="{StaticResource BodyStrongTextBlockStyle}" TextTrimming="CharacterEllipsis" />
                        <TextBlock Text="{x:Bind LastPreview, Mode=OneWay}" Style="{StaticResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextTrimming="CharacterEllipsis" />
                    </StackPanel>
                </DataTemplate>
            </ListView.ItemTemplate>
        </ListView>
    </Grid>
</UserControl>
```

```csharp src/PortalChatUI/Controls/ConversationListControl.xaml.cs
using Microsoft.UI.Xaml.Controls;

namespace PortalChatUI.Controls;

public sealed partial class ConversationListControl : UserControl
{
    public ConversationListControl() => InitializeComponent();
}
```

```xml src/PortalChatUI/Pages/ChatPage.xaml
<Page
    x:Class="PortalChatUI.Pages.ChatPage"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:controls="using:PortalChatUI.Controls">
    <SplitView x:Name="RootSplitView" IsPaneOpen="True" DisplayMode="Inline" OpenPaneLength="280">
        <SplitView.Pane>
            <controls:ConversationListControl x:Name="Sidebar" />
        </SplitView.Pane>
        <Grid>
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto" />
                <RowDefinition Height="*" />
                <RowDefinition Height="Auto" />
            </Grid.RowDefinitions>
            <Grid Grid.Row="0" Padding="16,10" BorderThickness="0,0,0,1" BorderBrush="{ThemeResource DividerStrokeColorDefaultBrush}">
                <TextBox x:Name="TitleBox" Text="New conversation" BorderThickness="0" FontSize="16" FontWeight="SemiBold" HorizontalAlignment="Left" />
                <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" Spacing="8">
                    <controls:ModelSelectorControl x:Name="TopModelPicker" />
                    <Button Content="Settings" MinHeight="40" />
                </StackPanel>
            </Grid>
            <ScrollViewer Grid.Row="1" x:Name="MessagesScroller" Padding="24,16">
                <ItemsRepeater x:Name="MessagesList" />
            </ScrollViewer>
            <controls:ChatInputControl Grid.Row="2" x:Name="InputArea" Margin="24,8,24,20" />
        </Grid>
    </SplitView>
</Page>
```

```csharp src/PortalChatUI/Pages/ChatPage.xaml.cs
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PortalChatUI.Pages;

public sealed partial class ChatPage : Page
{
    public ChatPage()
    {
        InitializeComponent();
        SizeChanged += OnSizeChanged;
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 720;
        RootSplitView.DisplayMode = narrow ? SplitViewDisplayMode.Overlay : SplitViewDisplayMode.Inline;
        RootSplitView.IsPaneOpen = !narrow;
    }
}
```

```
=== GEMINI CHAT UI COMPLETE ===
Files output:
  - src/PortalChatUI/Helpers/ChatThemeResources.xaml
  - src/PortalChatUI/Styles/ChatStyles.xaml
  - src/PortalChatUI/Services/MarkdownParser.cs
  - src/PortalChatUI/ViewModels/MessageViewModel.cs
  - src/PortalChatUI/ViewModels/ConversationViewModel.cs
  - src/PortalChatUI/ViewModels/ChatViewModel.cs
  - src/PortalChatUI/Controls/CodeBlockControl.xaml + .xaml.cs
  - src/PortalChatUI/Controls/StreamingTextBlock.xaml + .xaml.cs
  - src/PortalChatUI/Controls/ModelSelectorControl.xaml + .xaml.cs
  - src/PortalChatUI/Controls/ChatMessageControl.xaml + .xaml.cs
  - src/PortalChatUI/Controls/ChatInputControl.xaml + .xaml.cs
  - src/PortalChatUI/Controls/ConversationListControl.xaml + .xaml.cs
  - src/PortalChatUI/Pages/ChatPage.xaml + .xaml.cs
Total lines: ~650
Status: READY_FOR_REVIEW
```
