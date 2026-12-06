using System;
using System.Collections.Generic;

namespace PortalAIHost.Services;

/// <summary>Strongly-typed local settings model with defaults and validation.</summary>
public sealed class PortalAppSettings
{
    private readonly Dictionary<string, object?> _store = new(StringComparer.Ordinal);

    public bool StartWithWindows { get => GetValue(nameof(StartWithWindows), false); set => SetValue(nameof(StartWithWindows), value); }
    public int MaxVramGb { get => GetValue(nameof(MaxVramGb), 0); set => SetValue(nameof(MaxVramGb), Math.Clamp(value, 0, 48)); }
    // Requires restart
    public string ListenAddress { get => GetValue(nameof(ListenAddress), "127.0.0.1"); set => SetValue(nameof(ListenAddress), value ?? string.Empty); }
    // Requires restart
    public int Port { get => GetValue(nameof(Port), 11434); set => SetValue(nameof(Port), Math.Clamp(value, 1, 65535)); }
    public bool EnableOllamaIntegration { get => GetValue(nameof(EnableOllamaIntegration), true); set => SetValue(nameof(EnableOllamaIntegration), value); }

    private T GetValue<T>(string key, T defaultValue) => _store.TryGetValue(key, out var obj) && obj is T val ? val : defaultValue;
    private void SetValue<T>(string key, T value) => _store[key] = value;
}
