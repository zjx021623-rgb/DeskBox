using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskBox.Services;

public static class IconHelper
{
    private const int MaxCacheEntries = 256;
    private const string DefaultDirectoryCacheKey = "dir:default";

    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;

    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x00000010;

    private static readonly HashSet<string> PerFileIconExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".lnk", ".ico", ".url"
    };

    private static readonly ConcurrentDictionary<string, ImageSource> IconCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly BlockingCollection<(Func<ImageSource?> Work, TaskCompletionSource<ImageSource?> Tcs)> StaQueue = new();
    private static readonly Thread StaThread = StartStaWorker();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbSizeFileInfo,
        uint uFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint ExtractIconExW(
        string lpszFile,
        int nIconIndex,
        out IntPtr phiconLarge,
        out IntPtr phiconSmall,
        uint nIcons);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImageW(
        IntPtr hInst,
        string name,
        uint type,
        int cx,
        int cy,
        uint fuLoad);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static Thread StartStaWorker()
    {
        var thread = new Thread(() =>
        {
            foreach (var (work, tcs) in StaQueue.GetConsumingEnumerable())
            {
                try
                {
                    tcs.TrySetResult(work());
                }
                catch (Exception ex)
                {
                    LogService.Warn("STA icon worker exception", ex);
                    tcs.TrySetResult(null);
                }
            }
        })
        {
            IsBackground = true,
            Name = "DeskBox-IconSTA"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread;
    }

    private static ImageSource? RunOnSta(Func<ImageSource?> work)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            return work();

        var tcs = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        StaQueue.Add((work, tcs));
        if (tcs.Task.Wait(TimeSpan.FromSeconds(3)))
            return tcs.Task.Result;

        LogService.Warn("STA icon extraction timed out.");
        return null;
    }

    public static void ClearCache()
    {
        IconCache.Clear();
    }

    public static void TrimForHibernation()
    {
        foreach (var key in IconCache.Keys)
        {
            if (key.Equals(DefaultDirectoryCacheKey, StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("ext:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            IconCache.TryRemove(key, out _);
        }

        if (IconCache.Count > 64)
            IconCache.Clear();
    }

    public static void Invalidate(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        string filePrefix = $"file:{path}|";
        string dirPrefix = $"dir:{path}|";
        foreach (var key in IconCache.Keys)
        {
            if (key.StartsWith(filePrefix, StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase))
            {
                IconCache.TryRemove(key, out _);
            }
        }
    }

    public static ImageSource? GetIcon(string path, bool isDirectory, long lastWriteTicks = 0)
    {
        string cacheKey;
        bool useDefaultDirectoryIcon = false;
        if (isDirectory)
        {
            if (HasCustomFolderIcon(path))
            {
                cacheKey = $"dir:{path}|{lastWriteTicks}";
            }
            else
            {
                cacheKey = DefaultDirectoryCacheKey;
                useDefaultDirectoryIcon = true;
            }
        }
        else
        {
            var ext = Path.GetExtension(path);
            cacheKey = (string.IsNullOrEmpty(ext) || PerFileIconExtensions.Contains(ext))
                ? $"file:{path}|{lastWriteTicks}"
                : $"ext:{ext}";
        }

        if (IconCache.TryGetValue(cacheKey, out var cached))
            return cached;

        var extracted = RunOnSta(() => ExtractIcon(path, isDirectory, useDefaultDirectoryIcon));
        if (extracted == null)
            return null; // Never cache null results

        if (IconCache.Count >= MaxCacheEntries)
            IconCache.Clear();

        IconCache.TryAdd(cacheKey, extracted);
        return extracted;
    }

    private static bool HasCustomFolderIcon(string dirPath)
    {
        try
        {
            return File.Exists(Path.Combine(dirPath, "desktop.ini"));
        }
        catch
        {
            return false;
        }
    }

    private static ImageSource? ExtractIcon(string path, bool isDirectory, bool useDefaultDirectoryIcon = false)
    {
        try
        {
            if (!isDirectory && string.Equals(Path.GetExtension(path), ".url", StringComparison.OrdinalIgnoreCase))
            {
                var urlIcon = ExtractUrlFileIcon(path);
                if (urlIcon != null)
                    return urlIcon;
            }

            var shinfo = new SHFILEINFO();
            uint flags = SHGFI_ICON | SHGFI_LARGEICON;
            uint attrs = isDirectory ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;

            IntPtr result;
            if (useDefaultDirectoryIcon)
            {
                result = SHGetFileInfo(
                    "folder",
                    FILE_ATTRIBUTE_DIRECTORY,
                    ref shinfo,
                    (uint)Marshal.SizeOf(shinfo),
                    flags | SHGFI_USEFILEATTRIBUTES);
            }
            else
            {
                result = SHGetFileInfo(path, attrs, ref shinfo, (uint)Marshal.SizeOf(shinfo), flags);
                if (result == IntPtr.Zero || shinfo.hIcon == IntPtr.Zero)
                {
                    result = SHGetFileInfo(
                        path,
                        attrs,
                        ref shinfo,
                        (uint)Marshal.SizeOf(shinfo),
                        flags | SHGFI_USEFILEATTRIBUTES);
                }
            }

            if (result == IntPtr.Zero || shinfo.hIcon == IntPtr.Zero)
                return null;

            return CreateFrozenBitmapFromHIcon(shinfo.hIcon, destroyHandle: true);
        }
        catch (Exception ex)
        {
            LogService.Warn($"ExtractIcon failed for '{path}'", ex);
            return null;
        }
    }

    private static ImageSource? ExtractUrlFileIcon(string urlPath)
    {
        try
        {
            if (!File.Exists(urlPath))
                return null;

            string? iconFile = null;
            int iconIndex = 0;

            foreach (var rawLine in File.ReadLines(urlPath))
            {
                var line = rawLine.Trim();
                if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
                {
                    iconFile = line["IconFile=".Length..].Trim().Trim('"');
                }
                else if (line.StartsWith("IconIndex=", StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(line["IconIndex=".Length..].Trim(), out iconIndex);
                }
            }

            if (string.IsNullOrWhiteSpace(iconFile))
                return null;

            iconFile = Environment.ExpandEnvironmentVariables(iconFile);
            if (!File.Exists(iconFile))
                return null;

            if (string.Equals(Path.GetExtension(iconFile), ".ico", StringComparison.OrdinalIgnoreCase))
            {
                IntPtr hIcon = LoadImageW(IntPtr.Zero, iconFile, IMAGE_ICON, 32, 32, LR_LOADFROMFILE);
                if (hIcon != IntPtr.Zero)
                    return CreateFrozenBitmapFromHIcon(hIcon, destroyHandle: true);
            }

            uint count = ExtractIconExW(iconFile, iconIndex, out IntPtr hLarge, out IntPtr hSmall, 1);
            if (count > 0)
            {
                IntPtr chosen = hLarge != IntPtr.Zero ? hLarge : hSmall;
                IntPtr other = hLarge != IntPtr.Zero ? hSmall : IntPtr.Zero;
                if (other != IntPtr.Zero) DestroyIcon(other);
                if (chosen != IntPtr.Zero)
                    return CreateFrozenBitmapFromHIcon(chosen, destroyHandle: true);
            }
        }
        catch (Exception ex)
        {
            LogService.Warn($"ExtractUrlFileIcon failed for '{urlPath}'", ex);
        }

        return null;
    }

    private static ImageSource? CreateFrozenBitmapFromHIcon(IntPtr hIcon, bool destroyHandle)
    {
        try
        {
            var imageSource = Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(32, 32));
            imageSource.Freeze();
            return imageSource;
        }
        finally
        {
            if (destroyHandle && hIcon != IntPtr.Zero)
                DestroyIcon(hIcon);
        }
    }
}
