using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using DeskBox.Models;

namespace DeskBox.Services;

public class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static readonly string DefaultAppDataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DeskBox");

    public string AppDataDir { get; }
    public string ConfigPath { get; }
    public string HistoryPath { get; }

    public ConfigService()
    {
        AppDataDir = DefaultAppDataDir;
        Directory.CreateDirectory(AppDataDir);
        ConfigPath = Path.Combine(AppDataDir, "config.json");
        HistoryPath = Path.Combine(AppDataDir, "history.json");
    }

    public AppConfig Load()
    {
        if (File.Exists(ConfigPath))
        {
            try
            {
                var json = File.ReadAllText(ConfigPath);
                var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (config != null && config.Categories.Count > 0)
                {
                    if (string.IsNullOrWhiteSpace(config.RootFolder))
                        config.RootFolder = GetDefaultRootFolder();
                    Directory.CreateDirectory(config.RootFolder);

                    if (!config.Categories.Exists(c => c.IsFolderCategory || c.Id == "folders"))
                    {
                        config.MoveFolders = true;
                        config.Categories.Add(new CategoryConfig
                        {
                            Id = "folders",
                            Name = "桌面文件夹",
                            FolderName = "桌面文件夹",
                            IsFolderCategory = true,
                            AccentColor = "#FBBF24"
                        });
                    }

                    if (config.LayoutVersion < 3 && !config.Categories.Exists(c => c.Id == "games"))
                    {
                        config.Categories.Insert(Math.Min(1, config.Categories.Count), new CategoryConfig
                        {
                            Id = "games",
                            Name = "游戏与娱乐",
                            FolderName = "游戏与娱乐",
                            Keywords = CreateDefaultGameKeywords(),
                            AccentColor = "#FB7185"
                        });
                    }

                    EnsureFallbackCategory(config);
                    EnsureAccentColors(config);
                    config.BoxBackgroundColor = NormalizeHexColor(config.BoxBackgroundColor, "#14151A") ?? "#14151A";
                    config.BoxOpacity = ClampBoxOpacity(config.BoxOpacity);
                    if (config.HotkeyModifiers == 0 || config.HotkeyKey == 0)
                    {
                        config.HotkeyModifiers = HotkeyHelper.DefaultModifiers;
                        config.HotkeyKey = HotkeyHelper.DefaultKey;
                    }
                    if (!config.HasCompletedOnboarding)
                    {
                        // Existing config.json indicates an upgraded user; skip first-run onboarding.
                        config.HasCompletedOnboarding = true;
                    }
                    if (config.LayoutVersion < 3)
                    {
                        ApplyDefaultLayout(config);
                        config.LayoutVersion = 3;
                    }
                    if (config.LayoutVersion < 4)
                    {
                        if (Math.Abs(config.BoxOpacity - 0.78) < 0.001)
                            config.BoxOpacity = 0.58;
                        config.LayoutVersion = 4;
                    }
                    if (config.LayoutVersion < 5)
                    {
                        if (Math.Abs(config.BoxOpacity - 0.78) < 0.001 || Math.Abs(config.BoxOpacity - 0.58) < 0.001)
                            config.BoxOpacity = 0.48;
                        config.LayoutVersion = 5;
                        Save(config);
                    }

                    return config;
                }
            }
            catch (Exception ex)
            {
                LogService.Error("Failed to load config.json; backing up and recreating default config.", ex);
                try
                {
                    File.Copy(ConfigPath, ConfigPath + ".bak", overwrite: true);
                }
                catch (Exception bakEx)
                {
                    LogService.Warn("Failed to back up corrupted config.json.", bakEx);
                }
            }
        }

        var defaultConfig = CreateDefaultConfig();
        Save(defaultConfig);
        return defaultConfig;
    }

    public void Save(AppConfig config)
    {
        try
        {
            var json = JsonSerializer.Serialize(config, JsonOptions);
            var tmpPath = ConfigPath + ".tmp";
            File.WriteAllText(tmpPath, json);
            File.Move(tmpPath, ConfigPath, overwrite: true);
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to save config.json.", ex);
            throw;
        }
    }

    public static string GetDefaultRootFolder()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "DeskBox");
    }

    public static string? NormalizeHexColor(string? input, string? fallback)
    {
        if (string.IsNullOrWhiteSpace(input))
            return fallback;

        string s = input.Trim();
        if (!s.StartsWith('#'))
            s = "#" + s;

        if (s.Length == 4)
        {
            // Expand #RGB -> #RRGGBB
            char r = s[1], g = s[2], b = s[3];
            if (IsHexDigit(r) && IsHexDigit(g) && IsHexDigit(b))
                return $"#{char.ToUpperInvariant(r)}{char.ToUpperInvariant(r)}{char.ToUpperInvariant(g)}{char.ToUpperInvariant(g)}{char.ToUpperInvariant(b)}{char.ToUpperInvariant(b)}";
            return fallback;
        }

        if (s.Length == 7)
        {
            for (int i = 1; i < 7; i++)
            {
                if (!IsHexDigit(s[i]))
                    return fallback;
            }
            return s.ToUpperInvariant();
        }

        return fallback;
    }

    private static bool IsHexDigit(char c) =>
        (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

    public static double ClampBoxOpacity(double opacity)
    {
        if (double.IsNaN(opacity) || double.IsInfinity(opacity))
            return 0.48;
        return Math.Clamp(opacity, 0.25, 0.98);
    }

    public static List<string> GetDefaultIgnoredNames() => new()
    {
        "desktop.ini", "Thumbs.db", "DeskBox.lnk", "DeskBox.exe"
    };

    public static List<string> ParseExtensions(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new List<string>();

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = raw.Split(new[] { ',', ';', '；', '、', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var part in parts)
        {
            var cleaned = part.Trim().TrimStart('*').Trim().TrimStart('.');
            if (string.IsNullOrWhiteSpace(cleaned))
                continue;

            var normalized = "." + cleaned.ToLowerInvariant();
            if (seen.Add(normalized))
                result.Add(normalized);
        }

        return result;
    }

    public static List<string> ParseKeywords(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new List<string>();

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = raw.Split(new[] { ',', ';', '；', '、', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var part in parts)
        {
            var cleaned = part.Trim();
            if (string.IsNullOrWhiteSpace(cleaned))
                continue;

            if (seen.Add(cleaned))
                result.Add(cleaned);
        }

        return result;
    }

    public static List<string> ParseIgnoredNames(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new List<string>();

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = raw.Split(new[] { '\r', '\n', ',', ';', '；' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var part in parts)
        {
            var cleaned = part.Trim();
            if (string.IsNullOrWhiteSpace(cleaned))
                continue;

            if (seen.Add(cleaned))
                result.Add(cleaned);
        }

        return result;
    }

    public static string GenerateUniqueFolderName(
        string displayName,
        IEnumerable<CategoryConfig> existingCategories,
        string rootFolder)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var sanitized = new string(displayName.Trim().Select(ch => invalidChars.Contains(ch) ? '_' : ch).ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(sanitized) || sanitized is "." or "..")
            sanitized = "自定义分类";

        var usedNames = new HashSet<string>(
            existingCategories.Select(c => c.FolderName).Where(n => !string.IsNullOrWhiteSpace(n)),
            StringComparer.OrdinalIgnoreCase);

        string candidate = sanitized;
        int index = 1;
        while (usedNames.Contains(candidate) ||
               (!string.IsNullOrWhiteSpace(rootFolder) && Directory.Exists(Path.Combine(rootFolder, candidate))))
        {
            candidate = $"{sanitized} ({index++})";
        }

        return candidate;
    }

    public static void AssignNewCategoryPosition(CategoryConfig newCategory, IReadOnlyList<CategoryConfig> existingCategories)
    {
        var workArea = SystemParameters.WorkArea;
        const double defaultWidth = 280;
        const double defaultHeight = 320;
        const double screenMargin = 28;
        const double minGap = 12;
        const double step = 20;

        newCategory.Width = defaultWidth;
        newCategory.Height = defaultHeight;

        var occupied = existingCategories
            .Where(c => !ReferenceEquals(c, newCategory))
            .Select(c =>
            {
                double w = Math.Max(200, c.Width);
                double h = c.IsCollapsed ? 38 : Math.Max(140, c.Height);
                return new Rect(c.Left, c.Top, w, h);
            })
            .ToList();

        double minX = workArea.Left + screenMargin;
        double minY = workArea.Top + screenMargin;
        double maxX = Math.Max(minX, workArea.Right - screenMargin - defaultWidth);
        double maxY = Math.Max(minY, workArea.Bottom - screenMargin - defaultHeight);

        double bestX = minX;
        double bestY = minY;
        double minOverlapArea = double.MaxValue;

        for (double y = minY; y <= maxY + 0.5; y += step)
        {
            for (double x = minX; x <= maxX + 0.5; x += step)
            {
                double cx = Math.Min(maxX, x);
                double cy = Math.Min(maxY, y);
                var inflatedCandidate = new Rect(cx - minGap, cy - minGap, defaultWidth + minGap * 2, defaultHeight + minGap * 2);

                double overlapArea = 0;
                foreach (var rect in occupied)
                {
                    var inter = Rect.Intersect(inflatedCandidate, rect);
                    if (!inter.IsEmpty)
                        overlapArea += inter.Width * inter.Height;
                }

                if (overlapArea <= 0.01)
                {
                    newCategory.Left = Math.Round(cx);
                    newCategory.Top = Math.Round(cy);
                    return;
                }

                if (overlapArea < minOverlapArea)
                {
                    minOverlapArea = overlapArea;
                    bestX = cx;
                    bestY = cy;
                }
            }
        }

        newCategory.Left = Math.Round(bestX);
        newCategory.Top = Math.Round(bestY);
    }

    private static void EnsureFallbackCategory(AppConfig config)
    {
        if (config.Categories.Exists(c => c.IsFallback))
            return;

        var other = config.Categories.Find(c => c.Id == "other");
        if (other != null)
        {
            other.IsFallback = true;
            return;
        }

        var fallback = new CategoryConfig
        {
            Id = "other",
            Name = "其他文件",
            FolderName = "其他文件",
            IsFallback = true,
            AccentColor = "#94A3B8"
        };
        AssignNewCategoryPosition(fallback, config.Categories);
        config.Categories.Add(fallback);
    }

    public AppConfig CreateDefaultConfig()
    {
        var root = GetDefaultRootFolder();
        Directory.CreateDirectory(root);

        var config = new AppConfig
        {
            LayoutVersion = 5,
            RootFolder = root,
            AutoWatch = true,
            BoxesVisible = true,
            MoveFolders = true,
            IgnoredNames = GetDefaultIgnoredNames(),
            Categories = new List<CategoryConfig>
            {
                new()
                {
                    Id = "apps",
                    Name = "软件与快捷方式",
                    FolderName = "软件与快捷方式",
                    Extensions = new List<string> { ".lnk", ".url" }
                },
                new()
                {
                    Id = "games",
                    Name = "游戏与娱乐",
                    FolderName = "游戏与娱乐",
                    Keywords = CreateDefaultGameKeywords(),
                    AccentColor = "#FB7185"
                },
                new()
                {
                    Id = "docs",
                    Name = "文档资料",
                    FolderName = "文档资料",
                    Extensions = new List<string>
                    {
                        ".pdf", ".doc", ".docx", ".xls", ".xlsx",
                        ".ppt", ".pptx", ".txt", ".md", ".csv"
                    }
                },
                new()
                {
                    Id = "images",
                    Name = "图片与截图",
                    FolderName = "图片与截图",
                    Extensions = new List<string>
                    {
                        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".svg"
                    }
                },
                new()
                {
                    Id = "archives",
                    Name = "压缩包与安装包",
                    FolderName = "压缩包与安装包",
                    Extensions = new List<string>
                    {
                        ".zip", ".rar", ".7z", ".tar", ".gz", ".exe", ".msi"
                    }
                },
                new()
                {
                    Id = "other",
                    Name = "其他文件",
                    FolderName = "其他文件",
                    IsFallback = true
                },
                new()
                {
                    Id = "folders",
                    Name = "桌面文件夹",
                    FolderName = "桌面文件夹",
                    IsFolderCategory = true
                }
            }
        };

        ApplyDefaultLayout(config);
        return config;
    }

    private static List<string> CreateDefaultGameKeywords() => new()
    {
        "Steam", "Epic Games", "Battlestate", "暴雪战网", "EA", "Origin", "Ubisoft", "GOG",
        "WeGame", "PlayStation", "小黑盒", "UU加速器", "迅游加速器", "雷神加速器",
        "游戏异常修复", "Game Cheats", "BG3ModManager", "Vortex", "Brotato",
        "Castlevania", "博德之门", "影之刃", "潜行者", "Returnal", "PUBG",
        "Terraria", "Trine", "三位一体", "抖音", "喜马拉雅"
    };

    private static void EnsureAccentColors(AppConfig config)
    {
        foreach (var cat in config.Categories)
        {
            if (!string.IsNullOrWhiteSpace(cat.AccentColor))
                continue;

            cat.AccentColor = cat.Id switch
            {
                "apps" => "#60A5FA",
                "games" => "#FB7185",
                "folders" => "#FBBF24",
                "images" => "#F472B6",
                "docs" => "#34D399",
                "archives" => "#A78BFA",
                _ => "#94A3B8"
            };
        }
    }

    public void ApplyDefaultLayout(AppConfig config)
    {
        EnsureAccentColors(config);
        var workArea = SystemParameters.WorkArea;
        const double marginLeft = 28;
        const double margin = 28;
        const double gap = 14;

        // Occupy left ~56% of screen, keeping right side open for the wallpaper centerpiece
        double usableW = Math.Max(720, Math.Round((workArea.Width - marginLeft - margin) * 0.56));
        double usableH = Math.Max(500, workArea.Height - margin * 2);

        double col1W = Math.Round(usableW * 0.40);
        double col2W = Math.Round(usableW * 0.32);
        double col3W = usableW - col1W - col2W - gap * 2;

        double col1X = workArea.Left + marginLeft;
        double col2X = col1X + col1W + gap;
        double col3X = col2X + col2W + gap;
        double topY = workArea.Top + margin;

        double col1TopH = Math.Round(usableH * 0.65);
        double col2TopH = Math.Round(usableH * 0.56);
        double col3H1 = Math.Round((usableH - gap * 2) * 0.34);
        double col3H2 = Math.Round((usableH - gap * 2) * 0.33);

        var placed = new List<CategoryConfig>();
        var customCategories = new List<CategoryConfig>();

        foreach (var cat in config.Categories)
        {
            cat.IsCollapsed = false;
            switch (cat.Id)
            {
                case "apps":
                    cat.Left = col1X;
                    cat.Top = topY;
                    cat.Width = col1W;
                    cat.Height = col1TopH;
                    placed.Add(cat);
                    break;
                case "folders":
                    cat.Left = col1X;
                    cat.Top = topY + col1TopH + gap;
                    cat.Width = col1W;
                    cat.Height = usableH - col1TopH - gap;
                    placed.Add(cat);
                    break;
                case "games":
                    cat.Left = col2X;
                    cat.Top = topY;
                    cat.Width = col2W;
                    cat.Height = col2TopH;
                    placed.Add(cat);
                    break;
                case "images":
                    cat.Left = col2X;
                    cat.Top = topY + col2TopH + gap;
                    cat.Width = col2W;
                    cat.Height = usableH - col2TopH - gap;
                    placed.Add(cat);
                    break;
                case "docs":
                    cat.Left = col3X;
                    cat.Top = topY;
                    cat.Width = col3W;
                    cat.Height = col3H1;
                    placed.Add(cat);
                    break;
                case "archives":
                    cat.Left = col3X;
                    cat.Top = topY + col3H1 + gap;
                    cat.Width = col3W;
                    cat.Height = col3H2;
                    placed.Add(cat);
                    break;
                case "other":
                    cat.Left = col3X;
                    cat.Top = topY + col3H1 + col3H2 + gap * 2;
                    cat.Width = col3W;
                    cat.Height = usableH - col3H1 - col3H2 - gap * 2;
                    placed.Add(cat);
                    break;
                default:
                    customCategories.Add(cat);
                    break;
            }
        }

        foreach (var custom in customCategories)
        {
            AssignNewCategoryPosition(custom, placed);
            placed.Add(custom);
        }
    }
}
