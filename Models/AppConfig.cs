using System.Collections.Generic;

namespace DeskBox.Models;

public class CategoryConfig
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string FolderName { get; set; } = string.Empty;
    public List<string> Extensions { get; set; } = new();
    public List<string> Keywords { get; set; } = new();
    public bool IsFallback { get; set; }
    public bool IsFolderCategory { get; set; }
    public string AccentColor { get; set; } = "#60A5FA";
    public double Left { get; set; } = 60;
    public double Top { get; set; } = 60;
    public double Width { get; set; } = 280;
    public double Height { get; set; } = 320;
    public bool IsCollapsed { get; set; }
    public string SortMode { get; set; } = "name_asc";
    public string? BackgroundColor { get; set; }
    public double? BackgroundOpacity { get; set; }
}

public class AppConfig
{
    public int LayoutVersion { get; set; } = 3;
    public string RootFolder { get; set; } = string.Empty;
    public bool AutoWatch { get; set; } = true;
    public bool BoxesVisible { get; set; } = true;
    public bool MoveFolders { get; set; } = true;
    public bool LockLayout { get; set; } = false;
    public bool HasCompletedOnboarding { get; set; } = false;
    public string BoxBackgroundColor { get; set; } = "#14151A";
    public double BoxOpacity { get; set; } = 0.48;
    public bool EnableHotkey { get; set; } = true;
    public uint HotkeyModifiers { get; set; } = 0x0001; // MOD_ALT
    public uint HotkeyKey { get; set; } = 0x20;       // VK_SPACE
    public List<string> IgnoredNames { get; set; } = new() { "desktop.ini", "Thumbs.db", "DeskBox.lnk", "DeskBox.exe" };
    public List<CategoryConfig> Categories { get; set; } = new();
}
