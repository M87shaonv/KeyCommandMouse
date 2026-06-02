using System.Text.Json.Serialization;

namespace KeyCommandMouse.Models;

/// <summary>
/// Represents a single key-to-mouse-click mapping.
/// </summary>
public class KeyMapping
{
    /// <summary>Virtual key code (Win32 VK_*).</summary>
    public int KeyCode { get; set; }

    /// <summary>Human-readable key name for display.</summary>
    public string KeyName { get; set; } = string.Empty;

    /// <summary>Absolute screen X coordinate for the click target.</summary>
    public int X { get; set; }

    /// <summary>Absolute screen Y coordinate for the click target.</summary>
    public int Y { get; set; }

    /// <summary>Whether this individual mapping is enabled.</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>Optional user-defined label for this mapping.</summary>
    public string Label { get; set; } = string.Empty;

    [JsonIgnore]
    public string DisplayPosition => $"({X}, {Y})";

    [JsonIgnore]
    public string DisplayLabel => string.IsNullOrWhiteSpace(Label) ? KeyName : $"{Label} ({KeyName})";
}
