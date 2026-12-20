using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using DeskBox.Models;

namespace DeskBox.Services;

public sealed record LayoutTemplateInfo(
    string Id,
    string Name,
    string MenuLabel,
    string Subtitle);

public static class LayoutTemplateService
{
    public const string DualSplitId = "dual_split";
    public const string FrameCenterId = "frame_center";
    public const string LeftWingId = "left_wing";
    public const string DualPanoramaId = "dual_panorama";

    private const double OuterMargin = 20.0;
    private const double BoxGap = 12.0;
    private const double MinBoxWidth = 200.0;
    private const double MinBoxHeight = 150.0;

    // BoxWindow item tile is 72px width + 2px left/right margin = 76px per column;
    // Horizontal chrome: 2px root border + 16px ScrollViewer padding + 6px scrollbar breathing room = 24px.
    private const double IconTileStep = 76.0;
    private const double BoxHorizontalChrome = 24.0;
    private const double WeightSmoothingBase = 3.0;

    private enum CategoryRole
    {
        Software,
        Folders,
        Games,
        Images,
        Docs,
        Archives,
        Others,
        Custom
    }

    public static IReadOnlyList<LayoutTemplateInfo> Templates { get; } = new[]
    {
        new LayoutTemplateInfo(
            DualSplitId,
            "双屏动静分离",
            "双屏动静分离（推荐）",
            "主屏左侧高频留壁纸 · 副屏资料"),
        new LayoutTemplateInfo(
            FrameCenterId,
            "主屏左右画框",
            "主屏左右画框",
            "左右对称留中央视觉 · 副屏齐排"),
        new LayoutTemplateInfo(
            LeftWingId,
            "主屏左翼三列",
            "主屏左翼三列",
            "全收主屏左半边 · 副屏完整留空"),
        new LayoutTemplateInfo(
            DualPanoramaId,
            "双屏大屏全景",
            "双屏大屏全景",
            "主屏加宽少滚动 · 副屏 2×2 网格")
    };

    public static LayoutTemplateInfo? GetTemplateById(string? templateId) =>
        Templates.FirstOrDefault(t => string.Equals(t.Id, templateId, StringComparison.OrdinalIgnoreCase));

    public static bool ApplyTemplate(
        AppConfig config,
        string templateId,
        Func<CategoryConfig, int> countProvider,
        Visual? referenceVisual = null)
    {
        if (config.Categories.Count == 0)
            return false;

        var (primary, secondaries) = SnapHelper.GetPrimaryAndSecondaryWorkAreasDip(referenceVisual);
        Rect? secondary = secondaries.Count > 0 ? secondaries[0] : null;

        switch (templateId)
        {
            case DualSplitId:
                ApplyDualSplit(config.Categories, primary, secondary, countProvider);
                return true;
            case FrameCenterId:
                ApplyFrameCenter(config.Categories, primary, secondary, countProvider);
                return true;
            case LeftWingId:
                ApplyLeftWing(config.Categories, primary, countProvider);
                return true;
            case DualPanoramaId:
                ApplyDualPanorama(config.Categories, primary, secondary, countProvider);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// 1. dual_split (双屏动静分离):
    /// Primary left 2 columns: [Software + Folders], [Games]; right >= 55% kept clear for wallpaper.
    /// Secondary left 2 columns: [Images large box], [Docs + Archives + Others].
    /// Single-monitor fallback: splits cleanly on primary without leaving screen bounds.
    /// </summary>
    private static void ApplyDualSplit(
        List<CategoryConfig> categories,
        Rect primary,
        Rect? secondary,
        Func<CategoryConfig, int> countProvider)
    {
        var buckets = BucketizeCategories(categories);

        var primaryCol1 = new List<CategoryConfig>();
        primaryCol1.AddRange(buckets.Software);
        primaryCol1.AddRange(buckets.Folders);

        var primaryCol2 = new List<CategoryConfig>();
        primaryCol2.AddRange(buckets.Games);

        var secondaryCol1 = new List<CategoryConfig>();
        secondaryCol1.AddRange(buckets.Images);

        var secondaryCol2 = new List<CategoryConfig>();
        secondaryCol2.AddRange(buckets.Docs);
        secondaryCol2.AddRange(buckets.Archives);
        secondaryCol2.AddRange(buckets.Others);

        DistributeCustomCategories(buckets.Custom, secondaryCol2, secondaryCol1, primaryCol2, primaryCol1);
        RebalanceNonEmpty(primaryCol1, primaryCol2, secondaryCol1, secondaryCol2);

        var primaryCols = PruneEmptyColumns(primaryCol1, primaryCol2);
        var secondaryCols = PruneEmptyColumns(secondaryCol1, secondaryCol2);

        if (secondary.HasValue)
        {
            if (primaryCols.Count > 0)
            {
                // Leave >= 55% of primary width clear on the right for wallpaper
                double maxOccupied = Math.Floor(primary.Width * 0.45);
                double maxPerCol = (maxOccupied - OuterMargin - BoxGap * (primaryCols.Count - 1)) / primaryCols.Count;
                double colW = SnapWidthToIconColumns(maxPerCol, minCols: 3, maxCols: 4, maxAllowedWidth: maxPerCol);
                LayoutLeftAnchoredColumns(primaryCols, primary, colW, countProvider);
            }

            if (secondaryCols.Count > 0)
            {
                Rect sec = secondary.Value;
                double availPerCol = (sec.Width - 2 * OuterMargin - BoxGap * (secondaryCols.Count - 1)) / secondaryCols.Count;
                double target = Math.Min(availPerCol, WidthForIconColumns(4));
                double secColW = SnapWidthToIconColumns(target, minCols: 3, maxCols: 4, maxAllowedWidth: availPerCol);
                LayoutLeftAnchoredColumns(secondaryCols, sec, secColW, countProvider);
            }
            return;
        }

        // Single-screen fallback: keep high-freq on the left and archive zones on the right (or packed 3-col on narrow displays)
        if (secondaryCols.Count == 0)
        {
            double availPerCol = (primary.Width - 2 * OuterMargin - BoxGap * (primaryCols.Count - 1)) / Math.Max(1, primaryCols.Count);
            double colW = SnapWidthToIconColumns(WidthForIconColumns(4), minCols: 3, maxCols: 4, maxAllowedWidth: availPerCol);
            LayoutLeftAnchoredColumns(primaryCols, primary, colW, countProvider);
            return;
        }

        int totalCols = primaryCols.Count + secondaryCols.Count;
        double maxWidthForAll = (primary.Width - 2 * OuterMargin - BoxGap * (totalCols - 1)) / totalCols;
        if (maxWidthForAll >= WidthForIconColumns(3))
        {
            double colW = SnapWidthToIconColumns(Math.Min(maxWidthForAll, WidthForIconColumns(4)), minCols: 3, maxCols: 4, maxAllowedWidth: maxWidthForAll);
            LayoutLeftAnchoredColumns(primaryCols, primary, colW, countProvider);
            LayoutRightAnchoredColumns(secondaryCols, primary, colW, countProvider);
        }
        else
        {
            ApplyLeftWing(categories, primary, countProvider);
        }
    }

    /// <summary>
    /// 2. frame_center (主屏左右画框):
    /// Primary left: Software + Folders; Primary right: Games + Images; center >= 40% golden open area.
    /// Secondary left edge: vertical stack of Docs + Archives + Others.
    /// Single-monitor fallback: folds remaining categories into left & right frame columns.
    /// </summary>
    private static void ApplyFrameCenter(
        List<CategoryConfig> categories,
        Rect primary,
        Rect? secondary,
        Func<CategoryConfig, int> countProvider)
    {
        var buckets = BucketizeCategories(categories);

        var leftCol = new List<CategoryConfig>();
        leftCol.AddRange(buckets.Software);
        leftCol.AddRange(buckets.Folders);

        var rightCol = new List<CategoryConfig>();
        rightCol.AddRange(buckets.Games);
        rightCol.AddRange(buckets.Images);

        var secCol = new List<CategoryConfig>();
        secCol.AddRange(buckets.Docs);
        secCol.AddRange(buckets.Archives);
        secCol.AddRange(buckets.Others);

        if (secondary.HasValue)
        {
            DistributeCustomCategories(buckets.Custom, secCol, leftCol, rightCol);
            RebalancePairFromPool(leftCol, rightCol, secCol);

            // Guarantee >= 40% open center on primary monitor
            double maxPerSide = (primary.Width * 0.60 - 2 * OuterMargin) / 2.0;
            double targetSide = Math.Min(primary.Width * 0.24, maxPerSide);
            double sideColW = SnapWidthToIconColumns(targetSide, minCols: 3, maxCols: 6, maxAllowedWidth: maxPerSide);

            if (leftCol.Count > 0)
                LayoutColumn(leftCol, primary.Left + OuterMargin, sideColW, primary, countProvider);
            if (rightCol.Count > 0)
                LayoutColumn(rightCol, primary.Right - OuterMargin - sideColW, sideColW, primary, countProvider);

            if (secCol.Count > 0)
            {
                Rect sec = secondary.Value;
                double maxSecW = sec.Width - 2 * OuterMargin;
                double secTarget = Math.Min(sec.Width * 0.28, maxSecW);
                double secColW = SnapWidthToIconColumns(secTarget, minCols: 3, maxCols: 5, maxAllowedWidth: maxSecW);
                LayoutColumn(secCol, sec.Left + OuterMargin, secColW, sec, countProvider);
            }
            return;
        }

        // Single-screen fallback: distribute remaining categories across left & right frame columns
        DistributeCustomCategories(secCol.Concat(buckets.Custom), rightCol, leftCol);
        double singleMaxPerSide = (primary.Width * 0.60 - 2 * OuterMargin) / 2.0;
        double singleTargetSide = Math.Min(primary.Width * 0.24, singleMaxPerSide);
        double singleColW = SnapWidthToIconColumns(singleTargetSide, minCols: 3, maxCols: 5, maxAllowedWidth: singleMaxPerSide);

        if (leftCol.Count > 0)
            LayoutColumn(leftCol, primary.Left + OuterMargin, singleColW, primary, countProvider);
        if (rightCol.Count > 0)
            LayoutColumn(rightCol, primary.Right - OuterMargin - singleColW, singleColW, primary, countProvider);
    }

    /// <summary>
    /// 3. left_wing (主屏左翼三列):
    /// All categories packed cleanly into 3 left-aligned columns on primary left half;
    /// primary right kept open, secondary monitor completely empty.
    /// </summary>
    private static void ApplyLeftWing(
        List<CategoryConfig> categories,
        Rect primary,
        Func<CategoryConfig, int> countProvider)
    {
        var buckets = BucketizeCategories(categories);

        var col1 = new List<CategoryConfig>();
        col1.AddRange(buckets.Software);
        col1.AddRange(buckets.Folders);

        var col2 = new List<CategoryConfig>();
        col2.AddRange(buckets.Games);
        col2.AddRange(buckets.Images);

        var col3 = new List<CategoryConfig>();
        col3.AddRange(buckets.Docs);
        col3.AddRange(buckets.Archives);
        col3.AddRange(buckets.Others);

        DistributeCustomCategories(buckets.Custom, col2, col1, col3);

        var cols = PruneEmptyColumns(col1, col2, col3);
        if (cols.Count == 0)
            return;

        double maxHalfBudget = Math.Floor(primary.Width * 0.50);
        double maxHalfPerCol = (maxHalfBudget - OuterMargin - BoxGap * (cols.Count - 1)) / cols.Count;
        double hardMaxPerCol = (primary.Width - 2 * OuterMargin - BoxGap * (cols.Count - 1)) / cols.Count;

        double allowedPerCol = maxHalfPerCol >= MinBoxWidth ? maxHalfPerCol : Math.Min(hardMaxPerCol, Math.Max(MinBoxWidth, primary.Width * 0.65 / cols.Count));
        double colW = SnapWidthToIconColumns(allowedPerCol, minCols: 3, maxCols: 4, maxAllowedWidth: allowedPerCol);
        LayoutLeftAnchoredColumns(cols, primary, colW, countProvider);
    }

    /// <summary>
    /// 4. dual_panorama (双屏大屏全景):
    /// Primary: wider columns (4–5 icon columns) for high-frequency zones to reduce scrolling.
    /// Secondary: balanced 2x2 large grid covering secondary work area for the remaining 4+ zones.
    /// Single-monitor fallback: evenly spans primary screen in up to 4 columns.
    /// </summary>
    private static void ApplyDualPanorama(
        List<CategoryConfig> categories,
        Rect primary,
        Rect? secondary,
        Func<CategoryConfig, int> countProvider)
    {
        var buckets = BucketizeCategories(categories);

        var primaryCol1 = new List<CategoryConfig>();
        primaryCol1.AddRange(buckets.Software);
        primaryCol1.AddRange(buckets.Folders);

        var primaryCol2 = new List<CategoryConfig>();
        primaryCol2.AddRange(buckets.Games);

        var secCol1 = new List<CategoryConfig>();
        secCol1.AddRange(buckets.Images);
        secCol1.AddRange(buckets.Docs);

        var secCol2 = new List<CategoryConfig>();
        secCol2.AddRange(buckets.Archives);
        secCol2.AddRange(buckets.Others);

        DistributeCustomCategories(buckets.Custom, secCol1, secCol2, primaryCol2, primaryCol1);
        RebalanceNonEmpty(primaryCol1, primaryCol2, secCol1, secCol2);

        var primaryCols = PruneEmptyColumns(primaryCol1, primaryCol2);
        var secondaryCols = PruneEmptyColumns(secCol1, secCol2);

        if (secondary.HasValue)
        {
            if (primaryCols.Count > 0)
            {
                double maxBudget = Math.Floor(primary.Width * 0.55);
                double maxPerCol = (maxBudget - OuterMargin - BoxGap * (primaryCols.Count - 1)) / primaryCols.Count;
                double hardMax = (primary.Width - 2 * OuterMargin - BoxGap * (primaryCols.Count - 1)) / primaryCols.Count;
                double cap = Math.Min(hardMax, Math.Max(maxPerCol, WidthForIconColumns(4)));
                double colW = SnapWidthToIconColumns(WidthForIconColumns(5), minCols: 4, maxCols: 5, maxAllowedWidth: cap);
                LayoutLeftAnchoredColumns(primaryCols, primary, colW, countProvider);
            }

            if (secondaryCols.Count > 0)
            {
                Rect sec = secondary.Value;
                if (secondaryCols.Count == 1)
                {
                    double maxW = sec.Width - 2 * OuterMargin;
                    double singleW = SnapWidthToIconColumns(sec.Width * 0.45, minCols: 4, maxCols: 6, maxAllowedWidth: maxW);
                    LayoutColumn(secondaryCols[0], sec.Left + OuterMargin, singleW, sec, countProvider);
                }
                else
                {
                    double innerW = Math.Max(MinBoxWidth * 2 + BoxGap, Math.Round(sec.Width - 2 * OuterMargin));
                    double colW = Math.Floor((innerW - BoxGap * (secondaryCols.Count - 1)) / secondaryCols.Count);
                    colW = Math.Max(MinBoxWidth, colW);
                    LayoutLeftAnchoredColumns(secondaryCols, sec, colW, countProvider);
                }
            }
            return;
        }

        // Single-screen fallback: full-width panoramic columns inside primary
        var allCols = new List<List<CategoryConfig>>();
        allCols.AddRange(primaryCols);
        allCols.AddRange(secondaryCols);
        if (allCols.Count == 0)
            return;

        double availPerCol = Math.Floor((primary.Width - 2 * OuterMargin - BoxGap * (allCols.Count - 1)) / allCols.Count);
        if (availPerCol >= MinBoxWidth)
        {
            LayoutLeftAnchoredColumns(allCols, primary, availPerCol, countProvider);
        }
        else
        {
            ApplyLeftWing(categories, primary, countProvider);
        }
    }

    private static void LayoutLeftAnchoredColumns(
        List<List<CategoryConfig>> columns,
        Rect workArea,
        double columnWidth,
        Func<CategoryConfig, int> countProvider)
    {
        double w = Math.Round(Math.Max(MinBoxWidth, columnWidth));
        double currentX = Math.Round(workArea.Left + OuterMargin);
        for (int i = 0; i < columns.Count; i++)
        {
            LayoutColumn(columns[i], currentX, w, workArea, countProvider);
            currentX += w + BoxGap;
        }
    }

    private static void LayoutRightAnchoredColumns(
        List<List<CategoryConfig>> columns,
        Rect workArea,
        double columnWidth,
        Func<CategoryConfig, int> countProvider)
    {
        double w = Math.Round(Math.Max(MinBoxWidth, columnWidth));
        double totalWidth = columns.Count * w + (columns.Count - 1) * BoxGap;
        double currentX = Math.Round(workArea.Right - OuterMargin - totalWidth);
        for (int i = 0; i < columns.Count; i++)
        {
            LayoutColumn(columns[i], currentX, w, workArea, countProvider);
            currentX += w + BoxGap;
        }
    }

    private static void LayoutColumn(
        IReadOnlyList<CategoryConfig> items,
        double left,
        double width,
        Rect workArea,
        Func<CategoryConfig, int> countProvider)
    {
        if (items.Count == 0)
            return;

        double waLeft = Math.Round(workArea.Left);
        double waRight = Math.Round(workArea.Right);
        double colLeft = Math.Round(Math.Max(waLeft, left));
        double maxWidth = Math.Max(MinBoxWidth, waRight - colLeft);
        double colWidth = Math.Round(Math.Clamp(width, MinBoxWidth, maxWidth));

        double colTop = Math.Round(workArea.Top + OuterMargin);
        double colBottom = Math.Round(workArea.Bottom - OuterMargin);
        double totalSpan = Math.Max(MinBoxHeight, colBottom - colTop);

        int n = items.Count;
        double totalGaps = (n - 1) * BoxGap;
        double usableHeight = Math.Max(n * 80.0, totalSpan - totalGaps);
        double effectiveMin = Math.Min(MinBoxHeight, Math.Floor(usableHeight / n));
        double surplus = Math.Max(0.0, usableHeight - n * effectiveMin);

        var weights = new double[n];
        double totalWeight = 0.0;
        for (int i = 0; i < n; i++)
        {
            int count = SafeCount(items[i], countProvider);
            weights[i] = count + WeightSmoothingBase;
            totalWeight += weights[i];
        }

        double currentY = colTop;
        for (int i = 0; i < n; i++)
        {
            var cat = items[i];
            double h;
            if (i == n - 1)
            {
                h = Math.Round(Math.Max(effectiveMin, colBottom - currentY));
            }
            else
            {
                double share = totalWeight > 0 ? weights[i] / totalWeight : 1.0 / n;
                double rawH = effectiveMin + surplus * share;
                double maxAllowed = colBottom - currentY - (n - 1 - i) * (effectiveMin + BoxGap);
                h = Math.Round(Math.Clamp(rawH, effectiveMin, Math.Max(effectiveMin, maxAllowed)));
            }

            cat.Left = colLeft;
            cat.Top = Math.Round(currentY);
            cat.Width = colWidth;
            cat.Height = h;
            cat.IsCollapsed = false;

            currentY += h + BoxGap;
        }
    }

    private static double WidthForIconColumns(int iconCols) =>
        Math.Round(BoxHorizontalChrome + iconCols * IconTileStep);

    private static double SnapWidthToIconColumns(double targetWidth, int minCols, int maxCols, double maxAllowedWidth)
    {
        double ceiling = Math.Floor(Math.Min(targetWidth, maxAllowedWidth));
        for (int cols = maxCols; cols >= minCols; cols--)
        {
            double w = WidthForIconColumns(cols);
            if (w <= ceiling + 0.5)
                return w;
        }

        // If even minCols exceeds maxAllowedWidth on a very narrow screen, clamp safely inside screen bounds
        return Math.Round(Math.Max(MinBoxWidth, Math.Min(WidthForIconColumns(minCols), Math.Floor(maxAllowedWidth))));
    }

    private static int SafeCount(CategoryConfig cat, Func<CategoryConfig, int> countProvider)
    {
        try
        {
            return Math.Max(0, countProvider(cat));
        }
        catch
        {
            return 0;
        }
    }

    private sealed class RoleBuckets
    {
        public List<CategoryConfig> Software { get; } = new();
        public List<CategoryConfig> Folders { get; } = new();
        public List<CategoryConfig> Games { get; } = new();
        public List<CategoryConfig> Images { get; } = new();
        public List<CategoryConfig> Docs { get; } = new();
        public List<CategoryConfig> Archives { get; } = new();
        public List<CategoryConfig> Others { get; } = new();
        public List<CategoryConfig> Custom { get; } = new();
    }

    private static RoleBuckets BucketizeCategories(List<CategoryConfig> categories)
    {
        var b = new RoleBuckets();
        foreach (var cat in categories)
        {
            switch (ClassifyRole(cat))
            {
                case CategoryRole.Software: b.Software.Add(cat); break;
                case CategoryRole.Folders: b.Folders.Add(cat); break;
                case CategoryRole.Games: b.Games.Add(cat); break;
                case CategoryRole.Images: b.Images.Add(cat); break;
                case CategoryRole.Docs: b.Docs.Add(cat); break;
                case CategoryRole.Archives: b.Archives.Add(cat); break;
                case CategoryRole.Others: b.Others.Add(cat); break;
                default: b.Custom.Add(cat); break;
            }
        }
        return b;
    }

    private static CategoryRole ClassifyRole(CategoryConfig cat)
    {
        if (cat.IsFolderCategory)
            return CategoryRole.Folders;
        if (cat.IsFallback)
            return CategoryRole.Others;

        string id = cat.Id ?? string.Empty;
        string name = cat.Name ?? string.Empty;
        string folder = cat.FolderName ?? string.Empty;
        string combined = $"{id} {name} {folder}";

        if (ContainsAny(combined, "game", "games", "entertain", "游戏", "娱乐"))
            return CategoryRole.Games;

        if (ContainsAny(combined, "software", "apps", "app", "shortcut", "tool", "软件", "应用", "快捷", "程序"))
            return CategoryRole.Software;

        if (ContainsAny(combined, "image", "photo", "pic", "media", "video", "图片", "图像", "照片", "影音", "媒体", "视频"))
            return CategoryRole.Images;

        if (ContainsAny(combined, "archive", "zip", "compress", "install", "pkg", "压缩", "安装"))
            return CategoryRole.Archives;

        if (ContainsAny(combined, "doc", "office", "text", "note", "文档", "资料", "办公"))
            return CategoryRole.Docs;

        // Fallback to extension heuristics if user renamed the category freely
        if (cat.Extensions != null && cat.Extensions.Count > 0)
        {
            if (HasAnyExt(cat.Extensions, ".lnk", ".exe", ".msi"))
                return CategoryRole.Software;
            if (HasAnyExt(cat.Extensions, ".png", ".jpg", ".jpeg", ".webp", ".gif", ".mp4"))
                return CategoryRole.Images;
            if (HasAnyExt(cat.Extensions, ".zip", ".rar", ".7z", ".tar", ".gz"))
                return CategoryRole.Archives;
            if (HasAnyExt(cat.Extensions, ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".md"))
                return CategoryRole.Docs;
        }

        return CategoryRole.Custom;
    }

    private static bool ContainsAny(string text, params string[] needles)
    {
        foreach (var n in needles)
        {
            if (text.Contains(n, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool HasAnyExt(List<string> exts, params string[] targets)
    {
        foreach (var ext in exts)
        {
            foreach (var t in targets)
            {
                if (string.Equals(ext, t, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    private static void DistributeCustomCategories(IEnumerable<CategoryConfig> extras, params List<CategoryConfig>[] targets)
    {
        if (targets.Length == 0)
            return;

        foreach (var cat in extras)
        {
            var smallest = targets[0];
            for (int i = 1; i < targets.Length; i++)
            {
                if (targets[i].Count < smallest.Count)
                    smallest = targets[i];
            }
            smallest.Add(cat);
        }
    }

    private static void RebalanceNonEmpty(
        List<CategoryConfig> p1,
        List<CategoryConfig> p2,
        List<CategoryConfig> s1,
        List<CategoryConfig> s2)
    {
        if (p1.Count == 0 && s1.Count > 0)
        {
            p1.Add(s1[0]);
            s1.RemoveAt(0);
        }
        if (p2.Count == 0 && s2.Count > 1)
        {
            p2.Add(s2[0]);
            s2.RemoveAt(0);
        }
        if (s1.Count == 0 && s2.Count > 1)
        {
            s1.Add(s2[0]);
            s2.RemoveAt(0);
        }
    }

    private static void RebalancePairFromPool(
        List<CategoryConfig> left,
        List<CategoryConfig> right,
        List<CategoryConfig> pool)
    {
        if (left.Count == 0 && pool.Count > 0)
        {
            left.Add(pool[0]);
            pool.RemoveAt(0);
        }
        if (right.Count == 0 && pool.Count > 0)
        {
            right.Add(pool[0]);
            pool.RemoveAt(0);
        }
    }

    private static List<List<CategoryConfig>> PruneEmptyColumns(params List<CategoryConfig>[] cols)
    {
        var result = new List<List<CategoryConfig>>();
        foreach (var c in cols)
        {
            if (c.Count > 0)
                result.Add(c);
        }
        return result;
    }
}
