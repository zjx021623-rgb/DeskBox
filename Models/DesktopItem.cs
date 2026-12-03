using System;
using System.Windows.Media;

namespace DeskBox.Models;

public class DesktopItem : IEquatable<DesktopItem>
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public bool IsDirectory { get; set; }
    public long LastWriteTicks { get; set; }
    public string TooltipText { get; set; } = string.Empty;
    public ImageSource? Icon { get; set; }

    public bool Equals(DesktopItem? other)
    {
        if (other is null) return false;
        return string.Equals(FullPath, other.FullPath, StringComparison.OrdinalIgnoreCase)
               && LastWriteTicks == other.LastWriteTicks
               && Name == other.Name;
    }

    public override bool Equals(object? obj) => Equals(obj as DesktopItem);
    public override int GetHashCode() => HashCode.Combine(FullPath.ToLowerInvariant(), LastWriteTicks);
}
