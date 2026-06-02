using System.Text.Json.Serialization;

namespace KeyCommandMouse.Models;

/// <summary>
/// A named collection of key-to-mouse-click mappings.
/// </summary>
public class MappingProfile
{
    public string Name { get; set; } = "默认";

    public List<KeyMapping> Mappings { get; set; } = new();

    [JsonIgnore]
    public string Summary => $"{Name} ({Mappings.Count} 个映射)";
}
