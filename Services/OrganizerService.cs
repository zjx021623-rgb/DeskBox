using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using DeskBox.Models;
using Microsoft.VisualBasic.FileIO;

namespace DeskBox.Services;

public class OrganizerService : IDisposable
{
    private static readonly HashSet<string> TempExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tmp", ".crdownload", ".part", ".download", ".opdownload"
    };

    private static readonly HashSet<string> AutoOrganizeDedupExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".lnk", ".url", ".exe"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly int[] RetryDelaysMs = { 1500, 3000, 6000 };

    private readonly ConfigService _configService;
    private readonly AppConfig _config;
    private readonly string _desktopPath;
    private readonly string _publicDesktopPath;
    private readonly List<FileSystemWatcher> _desktopWatchers = new();
    private readonly List<FileSystemWatcher> _categoryWatchers = new();
    private readonly System.Threading.Timer _desktopDebounceTimer;
    private readonly System.Threading.Timer _desktopRetryTimer;
    private readonly System.Threading.Timer _categoryDebounceTimer;
    private readonly object _timerLock = new();
    private readonly object _organizeLock = new();
    private int _desktopRetryAttempt;
    private volatile bool _disposed;
    private volatile bool _suppressCategoryWatcher;
    private volatile bool _isHibernating;
    private volatile bool _desktopDirtyWhileHibernating;
    private volatile bool _categoryDirtyWhileHibernating;

    public event Action? CategoriesUpdated;

    public OrganizerService(ConfigService configService, AppConfig config)
    {
        _configService = configService;
        _config = config;
        _desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        _publicDesktopPath = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

        _desktopDebounceTimer = new System.Threading.Timer(_ =>
        {
            if (_disposed || !_config.AutoWatch) return;
            if (_isHibernating)
            {
                _desktopDirtyWhileHibernating = true;
                return;
            }
            OrganizeDesktopNow();
        }, null, Timeout.Infinite, Timeout.Infinite);

        _desktopRetryTimer = new System.Threading.Timer(_ =>
        {
            if (_disposed || !_config.AutoWatch) return;
            if (_isHibernating)
            {
                _desktopDirtyWhileHibernating = true;
                return;
            }
            OrganizeDesktopNow();
        }, null, Timeout.Infinite, Timeout.Infinite);

        _categoryDebounceTimer = new System.Threading.Timer(_ =>
        {
            if (_disposed) return;
            if (_isHibernating)
            {
                _categoryDirtyWhileHibernating = true;
                return;
            }
            CategoriesUpdated?.Invoke();
        }, null, Timeout.Infinite, Timeout.Infinite);

        EnsureCategoryFolders();
    }

    public void SetHibernating(bool hibernating)
    {
        if (_disposed) return;

        if (hibernating)
        {
            _isHibernating = true;
            lock (_timerLock)
            {
                if (!_disposed)
                {
                    _desktopDebounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
                    _desktopRetryTimer.Change(Timeout.Infinite, Timeout.Infinite);
                    _categoryDebounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
                }
            }
            return;
        }

        _isHibernating = false;
        bool desktopDirty = _desktopDirtyWhileHibernating;
        bool categoryDirty = _categoryDirtyWhileHibernating;
        _desktopDirtyWhileHibernating = false;
        _categoryDirtyWhileHibernating = false;

        if (desktopDirty && _config.AutoWatch)
            ScheduleDesktopOrganize();
        if (categoryDirty)
            ScheduleCategoryRefresh();
    }

    public void EnsureCategoryFolders()
    {
        Directory.CreateDirectory(_config.RootFolder);
        foreach (var cat in _config.Categories)
        {
            Directory.CreateDirectory(GetCategoryFolder(cat));
        }
    }

    public string GetCategoryFolder(CategoryConfig category)
    {
        return Path.Combine(_config.RootFolder, category.FolderName);
    }

    public int CountItemsForCategory(CategoryConfig category)
    {
        var folder = GetCategoryFolder(category);
        if (!Directory.Exists(folder))
            return 0;

        int count = 0;
        try
        {
            var dirInfo = new DirectoryInfo(folder);
            foreach (var entry in dirInfo.EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.Hidden) != 0 ||
                    (entry.Attributes & FileAttributes.System) != 0)
                    continue;
                count++;
            }
        }
        catch (Exception ex)
        {
            LogService.Warn($"CountItemsForCategory failed for '{folder}'", ex);
        }
        return count;
    }

    public List<DesktopItem> GetItemsForCategory(CategoryConfig category)
    {
        var folder = GetCategoryFolder(category);
        if (!Directory.Exists(folder))
            return new List<DesktopItem>();

        var items = new List<DesktopItem>();

        try
        {
            var dirInfo = new DirectoryInfo(folder);
            foreach (var entry in dirInfo.EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.Hidden) != 0 ||
                    (entry.Attributes & FileAttributes.System) != 0)
                    continue;

                bool isDir = entry is DirectoryInfo;
                long ticks = entry.LastWriteTimeUtc.Ticks;

                string displayName = entry.Name;
                if (!isDir)
                {
                    var ext = entry.Extension;
                    if (string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(ext, ".url", StringComparison.OrdinalIgnoreCase))
                    {
                        displayName = Path.GetFileNameWithoutExtension(entry.Name);
                    }
                }

                string tooltip = isDir
                    ? $"{entry.Name}\n文件夹 · 修改于 {entry.LastWriteTime:yyyy-MM-dd HH:mm}"
                    : $"{entry.Name}\n{FormatSize(((FileInfo)entry).Length)} · {entry.LastWriteTime:yyyy-MM-dd HH:mm}";

                items.Add(new DesktopItem
                {
                    Name = displayName,
                    FullPath = entry.FullName,
                    IsDirectory = isDir,
                    LastWriteTicks = ticks,
                    TooltipText = tooltip,
                    Icon = IconHelper.GetIcon(entry.FullName, isDir, ticks)
                });
            }
        }
        catch (Exception ex)
        {
            LogService.Warn($"GetItemsForCategory enumeration failed for '{folder}'", ex);
        }

        IOrderedEnumerable<DesktopItem> ordered = items.OrderByDescending(i => i.IsDirectory);
        return category.SortMode switch
        {
            "name_desc" => ordered.ThenByDescending(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            "time_desc" => ordered.ThenByDescending(i => i.LastWriteTicks).ToList(),
            "time_asc" => ordered.ThenBy(i => i.LastWriteTicks).ToList(),
            _ => ordered.ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList()
        };
    }

    public void StartWatching()
    {
        if (_disposed) return;
        StopWatching();
        EnsureCategoryFolders();

        if (_config.AutoWatch)
        {
            AddDesktopWatcher(_desktopPath);
            if (!string.Equals(_publicDesktopPath, _desktopPath, StringComparison.OrdinalIgnoreCase))
                AddDesktopWatcher(_publicDesktopPath);
        }

        foreach (var cat in _config.Categories)
        {
            var folder = GetCategoryFolder(cat);
            if (!Directory.Exists(folder)) continue;

            try
            {
                var watcher = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
                };
                watcher.Created += (_, _) => ScheduleCategoryRefresh();
                watcher.Deleted += (_, _) => ScheduleCategoryRefresh();
                watcher.Renamed += (_, _) => ScheduleCategoryRefresh();
                watcher.Error += (_, _) => ScheduleCategoryRefresh();
                watcher.EnableRaisingEvents = true;
                _categoryWatchers.Add(watcher);
            }
            catch (Exception ex)
            {
                LogService.Warn($"Failed to start category watcher for '{folder}'", ex);
            }
        }
    }

    private void AddDesktopWatcher(string path)
    {
        if (!Directory.Exists(path)) return;
        try
        {
            var watcher = new FileSystemWatcher(path)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite
            };
            watcher.Created += (_, _) => ScheduleDesktopOrganize();
            watcher.Changed += (_, _) => ScheduleDesktopOrganize();
            watcher.Renamed += (_, _) => ScheduleDesktopOrganize();
            watcher.Error += (_, _) => ScheduleDesktopOrganize();
            watcher.EnableRaisingEvents = true;
            _desktopWatchers.Add(watcher);
        }
        catch (Exception ex)
        {
            LogService.Warn($"Failed to start desktop watcher for '{path}'", ex);
        }
    }

    public void StopWatching()
    {
        lock (_timerLock)
        {
            _desktopDebounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
            _desktopRetryTimer.Change(Timeout.Infinite, Timeout.Infinite);
            _desktopRetryAttempt = 0;
            _categoryDebounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        foreach (var w in _desktopWatchers)
            w.Dispose();
        _desktopWatchers.Clear();

        foreach (var w in _categoryWatchers)
            w.Dispose();
        _categoryWatchers.Clear();
    }

    private void ScheduleDesktopOrganize()
    {
        if (_disposed || !_config.AutoWatch) return;
        if (_isHibernating)
        {
            _desktopDirtyWhileHibernating = true;
            return;
        }
        lock (_timerLock)
        {
            if (!_disposed)
            {
                _desktopRetryAttempt = 0;
                _desktopRetryTimer.Change(Timeout.Infinite, Timeout.Infinite);
                _desktopDebounceTimer.Change(900, Timeout.Infinite);
            }
        }
    }

    private void ScheduleDesktopRetry()
    {
        if (_disposed || !_config.AutoWatch) return;
        if (_isHibernating)
        {
            _desktopDirtyWhileHibernating = true;
            return;
        }
        lock (_timerLock)
        {
            if (_disposed || _desktopRetryAttempt >= RetryDelaysMs.Length)
                return;

            int delay = RetryDelaysMs[_desktopRetryAttempt++];
            _desktopRetryTimer.Change(delay, Timeout.Infinite);
        }
    }

    private void ResetDesktopRetry()
    {
        lock (_timerLock)
        {
            _desktopRetryAttempt = 0;
            if (!_disposed)
                _desktopRetryTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    private void ScheduleCategoryRefresh()
    {
        if (_disposed || _suppressCategoryWatcher) return;
        if (_isHibernating)
        {
            _categoryDirtyWhileHibernating = true;
            return;
        }
        lock (_timerLock)
        {
            if (!_disposed)
                _categoryDebounceTimer.Change(280, Timeout.Infinite);
        }
    }

    public int OrganizeDesktopNow()
    {
        if (_disposed) return 0;
        lock (_organizeLock)
        {
            EnsureCategoryFolders();
            var batchId = Guid.NewGuid();
            var records = new List<MoveRecord>();

            bool hasRetryableSkipped = false;
            int cleanedDuplicates = 0;
            _suppressCategoryWatcher = true;
            try
            {
                hasRetryableSkipped |= OrganizeSourceDirectory(_desktopPath, batchId, records, ref cleanedDuplicates);
                if (!string.Equals(_publicDesktopPath, _desktopPath, StringComparison.OrdinalIgnoreCase))
                    hasRetryableSkipped |= OrganizeSourceDirectory(_publicDesktopPath, batchId, records, ref cleanedDuplicates);
            }
            finally
            {
                _suppressCategoryWatcher = false;
            }

            if (records.Count > 0)
            {
                AppendHistory(records);
                DesktopIconService.RefreshDesktopShell();
                CategoriesUpdated?.Invoke();
            }
            else if (cleanedDuplicates > 0)
            {
                DesktopIconService.RefreshDesktopShell();
            }

            if (hasRetryableSkipped)
                ScheduleDesktopRetry();
            else
                ResetDesktopRetry();

            return records.Count;
        }
    }

    private bool OrganizeSourceDirectory(string sourceDir, Guid batchId, List<MoveRecord> records, ref int cleanedDuplicates)
    {
        if (!Directory.Exists(sourceDir))
            return false;

        bool hasRetryableSkipped = false;
        try
        {
            foreach (var file in Directory.GetFiles(sourceDir))
            {
                if (!ShouldProcessEntry(file))
                    continue;

                var ext = Path.GetExtension(file);
                if (TempExtensions.Contains(ext))
                    continue;

                if (!IsFileReadyForOrganize(file))
                {
                    hasRetryableSkipped = true;
                    continue;
                }

                var targetCat = MatchCategory(file);
                if (targetCat == null)
                    continue;

                long fileSize = TryGetFileLength(file);
                LogService.Info($"Auto-organizing file: '{file}' ({fileSize} bytes) -> '{targetCat.Name}'");

                var movedPath = SafeMoveFile(
                    file,
                    GetCategoryFolder(targetCat),
                    out bool isRetryable,
                    out bool skippedDuplicate,
                    deduplicateAutoOrganize: true);
                if (movedPath != null)
                    records.Add(CreateRecord(batchId, file, movedPath));
                else if (skippedDuplicate)
                    cleanedDuplicates++;
                else if (isRetryable)
                    hasRetryableSkipped = true;
            }

            if (_config.MoveFolders)
            {
                var folderTarget = _config.Categories.FirstOrDefault(c => c.IsFolderCategory)
                                   ?? _config.Categories.FirstOrDefault(c => c.IsFallback)
                                   ?? _config.Categories.LastOrDefault();
                if (folderTarget != null)
                {
                    var destDir = GetCategoryFolder(folderTarget);
                    foreach (var dir in Directory.GetDirectories(sourceDir))
                    {
                        if (!ShouldProcessEntry(dir))
                            continue;
                        if (string.Equals(dir.TrimEnd('\\'), _config.RootFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                            continue;

                        var movedPath = SafeMoveDirectory(dir, destDir, out bool isRetryable);
                        if (movedPath != null)
                            records.Add(CreateRecord(batchId, dir, movedPath));
                        else if (isRetryable)
                            hasRetryableSkipped = true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Warn($"OrganizeSourceDirectory failed for '{sourceDir}'", ex);
        }

        return hasRetryableSkipped;
    }

    public int MovePathsToCategory(IEnumerable<string> paths, CategoryConfig targetCategory)
    {
        if (_disposed) return 0;
        lock (_organizeLock)
        {
            var destDir = GetCategoryFolder(targetCategory);
            Directory.CreateDirectory(destDir);
            var batchId = Guid.NewGuid();
            var records = new List<MoveRecord>();

            _suppressCategoryWatcher = true;
            try
            {
                foreach (var path in paths)
                {
                    if (string.IsNullOrWhiteSpace(path)) continue;

                    var currentDir = Path.GetDirectoryName(path);
                    if (string.Equals(currentDir?.TrimEnd('\\'), destDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (File.Exists(path))
                    {
                        var moved = SafeMoveFile(path, destDir);
                        if (moved != null)
                            records.Add(CreateRecord(batchId, path, moved));
                    }
                    else if (Directory.Exists(path))
                    {
                        if (string.Equals(path.TrimEnd('\\'), destDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                            continue;

                        var moved = SafeMoveDirectory(path, destDir);
                        if (moved != null)
                            records.Add(CreateRecord(batchId, path, moved));
                    }
                }
            }
            finally
            {
                _suppressCategoryWatcher = false;
            }

            if (records.Count > 0)
            {
                AppendHistory(records);
                DesktopIconService.RefreshDesktopShell();
                CategoriesUpdated?.Invoke();
            }

            return records.Count;
        }
    }

    public bool ReturnItemToDesktop(DesktopItem item)
    {
        lock (_organizeLock)
        {
            try
            {
                var fileName = Path.GetFileName(item.FullPath);
                if (!_config.IgnoredNames.Contains(fileName, StringComparer.OrdinalIgnoreCase))
                {
                    _config.IgnoredNames.Add(fileName);
                    _configService.Save(_config);
                }

                _suppressCategoryWatcher = true;
                try
                {
                    string? moved = item.IsDirectory
                        ? SafeMoveDirectory(item.FullPath, _desktopPath)
                        : SafeMoveFile(item.FullPath, _desktopPath);

                    if (moved != null)
                    {
                        CategoriesUpdated?.Invoke();
                        return true;
                    }
                }
                finally
                {
                    _suppressCategoryWatcher = false;
                }
            }
            catch (Exception ex)
            {
                LogService.Warn($"ReturnItemToDesktop failed for '{item.FullPath}'", ex);
            }

            return false;
        }
    }

    public bool DeleteToRecycleBin(DesktopItem item)
    {
        lock (_organizeLock)
        {
            _suppressCategoryWatcher = true;
            try
            {
                if (item.IsDirectory)
                {
                    FileSystem.DeleteDirectory(
                        item.FullPath,
                        UIOption.OnlyErrorDialogs,
                        RecycleOption.SendToRecycleBin);
                }
                else
                {
                    FileSystem.DeleteFile(
                        item.FullPath,
                        UIOption.OnlyErrorDialogs,
                        RecycleOption.SendToRecycleBin);
                }

                CategoriesUpdated?.Invoke();
                return true;
            }
            catch (Exception ex)
            {
                LogService.Warn($"DeleteToRecycleBin failed for '{item.FullPath}'", ex);
                return false;
            }
            finally
            {
                _suppressCategoryWatcher = false;
            }
        }
    }

    public bool RenameItem(DesktopItem item, string newInputName, out string? errorMessage)
    {
        errorMessage = null;
        string trimmed = newInputName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed is "." or "..")
        {
            errorMessage = "名称不能为空或为保留名称。";
            return false;
        }

        if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            errorMessage = "名称包含非法字符（\\ / : * ? \" < > | 等）。";
            return false;
        }

        string? parentDir = Path.GetDirectoryName(item.FullPath);
        if (string.IsNullOrEmpty(parentDir))
        {
            errorMessage = "无法定位文件所在目录。";
            return false;
        }

        string targetFileName = trimmed;
        if (!item.IsDirectory)
        {
            string ext = Path.GetExtension(item.FullPath);
            if ((string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(ext, ".url", StringComparison.OrdinalIgnoreCase)) &&
                !targetFileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                targetFileName += ext;
            }
        }

        string newPath = Path.Combine(parentDir, targetFileName);
        if (string.Equals(item.FullPath, newPath, StringComparison.Ordinal))
            return true;

        bool caseOnlyChange = string.Equals(item.FullPath, newPath, StringComparison.OrdinalIgnoreCase);
        if (!caseOnlyChange && (File.Exists(newPath) || Directory.Exists(newPath)))
        {
            errorMessage = $"已存在名为 \"{targetFileName}\" 的项目。";
            return false;
        }

        lock (_organizeLock)
        {
            _suppressCategoryWatcher = true;
            try
            {
                if (item.IsDirectory)
                {
                    if (caseOnlyChange)
                    {
                        string tempPath = Path.Combine(parentDir, $".deskbox_tmp_{Guid.NewGuid():N}");
                        Directory.Move(item.FullPath, tempPath);
                        Directory.Move(tempPath, newPath);
                    }
                    else
                    {
                        Directory.Move(item.FullPath, newPath);
                    }
                }
                else
                {
                    if (caseOnlyChange)
                    {
                        string tempPath = Path.Combine(parentDir, $".deskbox_tmp_{Guid.NewGuid():N}");
                        File.Move(item.FullPath, tempPath);
                        File.Move(tempPath, newPath);
                    }
                    else
                    {
                        File.Move(item.FullPath, newPath);
                    }
                }

                LogService.Info($"Renamed item: '{item.FullPath}' -> '{newPath}'");
                CategoriesUpdated?.Invoke();
                return true;
            }
            catch (Exception ex)
            {
                LogService.Warn($"RenameItem failed: '{item.FullPath}' -> '{newPath}'", ex);
                errorMessage = ex.Message;
                return false;
            }
            finally
            {
                _suppressCategoryWatcher = false;
            }
        }
    }

    public int UndoLastBatch()
    {
        lock (_organizeLock)
        {
            var history = LoadHistory();
            if (history.Count == 0)
                return 0;

            var lastBatchId = history[^1].BatchId;
            var batchRecords = history.Where(r => r.BatchId == lastBatchId).ToList();
            var remaining = history.Where(r => r.BatchId != lastBatchId).ToList();
            var failedRecords = new List<MoveRecord>();

            int restored = 0;
            _suppressCategoryWatcher = true;
            try
            {
                foreach (var rec in batchRecords.AsEnumerable().Reverse())
                {
                    var targetDir = Path.GetDirectoryName(rec.SourcePath);
                    if (string.IsNullOrWhiteSpace(targetDir))
                        continue;

                    Directory.CreateDirectory(targetDir);
                    bool handled = false;

                    if (File.Exists(rec.DestinationPath))
                    {
                        handled = SafeMoveFile(rec.DestinationPath, targetDir, Path.GetFileName(rec.SourcePath)) != null;
                    }
                    else if (Directory.Exists(rec.DestinationPath))
                    {
                        handled = SafeMoveDirectory(rec.DestinationPath, targetDir, Path.GetFileName(rec.SourcePath)) != null;
                    }
                    else
                    {
                        // Already removed or moved elsewhere; don't block history cleanup
                        continue;
                    }

                    if (handled)
                        restored++;
                    else
                        failedRecords.Add(rec);
                }
            }
            finally
            {
                _suppressCategoryWatcher = false;
            }

            if (failedRecords.Count > 0)
                remaining.AddRange(failedRecords);

            SaveHistory(remaining);
            if (restored > 0)
            {
                DesktopIconService.RefreshDesktopShell();
                CategoriesUpdated?.Invoke();
            }

            return restored;
        }
    }

    public int CountOrganizedItems() => _config.Categories.Sum(CountItemsForCategory);

    public int RestoreAllToDesktop(out int skippedCount)
    {
        skippedCount = 0;
        lock (_organizeLock)
        {
            var history = LoadHistory();

            // Trace multi-hop moves (A -> B -> C) back to earliest source path A
            var originByCurrent = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rec in history)
            {
                if (string.IsNullOrWhiteSpace(rec.SourcePath) || string.IsNullOrWhiteSpace(rec.DestinationPath))
                    continue;

                if (originByCurrent.TryGetValue(rec.SourcePath, out var earlierOrigin))
                {
                    originByCurrent.Remove(rec.SourcePath);
                    originByCurrent[rec.DestinationPath] = earlierOrigin;
                }
                else
                {
                    originByCurrent[rec.DestinationPath] = rec.SourcePath;
                }
            }

            int restored = 0;
            var failedDestinationPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            _suppressCategoryWatcher = true;
            try
            {
                foreach (var cat in _config.Categories)
                {
                    var folder = GetCategoryFolder(cat);
                    if (!Directory.Exists(folder))
                        continue;

                    FileSystemInfo[] entries;
                    try
                    {
                        entries = new DirectoryInfo(folder).GetFileSystemInfos();
                    }
                    catch (Exception ex)
                    {
                        LogService.Warn($"RestoreAllToDesktop enumeration failed for '{folder}'", ex);
                        continue;
                    }

                    foreach (var entry in entries)
                    {
                        if ((entry.Attributes & FileAttributes.Hidden) != 0 ||
                            (entry.Attributes & FileAttributes.System) != 0)
                            continue;

                        bool isDir = entry is DirectoryInfo;
                        string targetDir = _desktopPath;
                        string targetName = entry.Name;

                        if (originByCurrent.TryGetValue(entry.FullName, out var origPath))
                        {
                            var origParent = Path.GetDirectoryName(origPath);
                            var origName = Path.GetFileName(origPath);
                            if (!string.IsNullOrWhiteSpace(origParent))
                                targetDir = origParent;
                            if (!string.IsNullOrWhiteSpace(origName))
                                targetName = origName;
                        }

                        string? moved = MoveEntryWithDesktopFallback(entry.FullName, isDir, targetDir, targetName);
                        if (moved != null)
                        {
                            restored++;
                        }
                        else
                        {
                            skippedCount++;
                            failedDestinationPaths.Add(entry.FullName);
                        }
                    }
                }
            }
            finally
            {
                _suppressCategoryWatcher = false;
            }

            var remainingHistory = history
                .Where(r => failedDestinationPaths.Contains(r.DestinationPath))
                .ToList();
            SaveHistory(remainingHistory);

            DesktopIconService.RefreshDesktopShell();
            if (restored > 0)
                CategoriesUpdated?.Invoke();

            LogService.Info($"RestoreAllToDesktop finished: restored={restored}, skipped={skippedCount}");
            return restored;
        }
    }

    private string? MoveEntryWithDesktopFallback(string sourcePath, bool isDir, string preferredDir, string targetName)
    {
        try
        {
            Directory.CreateDirectory(preferredDir);
        }
        catch
        {
            preferredDir = _desktopPath;
        }

        string? moved = isDir
            ? SafeMoveDirectory(sourcePath, preferredDir, targetName)
            : SafeMoveFile(sourcePath, preferredDir, targetName);

        if (moved != null)
            return moved;

        // Fallback to current user's desktop if Public\Desktop failed (e.g., UnauthorizedAccessException)
        if (!string.Equals(preferredDir.TrimEnd('\\'), _desktopPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            return isDir
                ? SafeMoveDirectory(sourcePath, _desktopPath, targetName)
                : SafeMoveFile(sourcePath, _desktopPath, targetName);
        }

        return null;
    }

    private static bool IsFileReadyForOrganize(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists || info.Length == 0)
                return false;

            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool ShouldProcessEntry(string path)
    {
        var name = Path.GetFileName(path);
        if (string.Equals(name, "DeskBox.lnk", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "DeskBox.exe", StringComparison.OrdinalIgnoreCase))
            return false;

        if (_config.IgnoredNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            return false;

        try
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.Hidden) != 0 || (attrs & FileAttributes.System) != 0)
                return false;
        }
        catch
        {
            return false;
        }

        return true;
    }

    private CategoryConfig? MatchCategory(string filePath)
    {
        var extension = Path.GetExtension(filePath);
        var fileName = Path.GetFileNameWithoutExtension(filePath);

        if (string.Equals(extension, ".url", StringComparison.OrdinalIgnoreCase))
        {
            var url = ReadUrlShortcutTarget(filePath);
            if (!string.IsNullOrEmpty(url))
            {
                if (IsGameUrlProtocol(url))
                {
                    var gamesCat = _config.Categories.FirstOrDefault(c => c.Id == "games");
                    if (gamesCat != null) return gamesCat;
                }
                else if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                         url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    var docsCat = _config.Categories.FirstOrDefault(c => c.Id == "docs");
                    if (docsCat != null) return docsCat;
                }
            }
        }

        // Match keyword-based categories (e.g. games & entertainment) before generic .lnk/.exe
        foreach (var cat in _config.Categories)
        {
            if (cat.Keywords.Count > 0 &&
                cat.Keywords.Any(k => !string.IsNullOrWhiteSpace(k) &&
                                      fileName.Contains(k, StringComparison.OrdinalIgnoreCase)))
            {
                return cat;
            }
        }

        if (!string.IsNullOrEmpty(extension))
        {
            foreach (var cat in _config.Categories)
            {
                if (cat.Extensions.Any(e => string.Equals(e, extension, StringComparison.OrdinalIgnoreCase)))
                    return cat;
            }
        }

        return _config.Categories.FirstOrDefault(c => c.IsFallback)
               ?? _config.Categories.LastOrDefault();
    }

    private static bool IsGameUrlProtocol(string url) =>
        url.StartsWith("steam://", StringComparison.OrdinalIgnoreCase) ||
        url.StartsWith("com.epicgames.launcher://", StringComparison.OrdinalIgnoreCase) ||
        url.StartsWith("uplay://", StringComparison.OrdinalIgnoreCase) ||
        url.StartsWith("battlenet://", StringComparison.OrdinalIgnoreCase) ||
        url.StartsWith("ea://", StringComparison.OrdinalIgnoreCase);

    private static string? ReadUrlShortcutTarget(string filePath)
    {
        try
        {
            foreach (var line in File.ReadLines(filePath))
            {
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                    return line.Substring(4).Trim();
            }
        }
        catch
        {
            // Fall back to default .url handling
        }
        return null;
    }

    private static MoveRecord CreateRecord(Guid batchId, string source, string destination) => new()
    {
        BatchId = batchId,
        SourcePath = source,
        DestinationPath = destination,
        MovedAt = DateTime.Now
    };

    private static string? SafeMoveFile(string sourceFile, string targetDirectory, string? targetFileName = null)
        => SafeMoveFile(sourceFile, targetDirectory, out _, out _, targetFileName, deduplicateAutoOrganize: false);

    private static string? SafeMoveFile(
        string sourceFile,
        string targetDirectory,
        out bool isRetryable,
        out bool skippedDuplicate,
        string? targetFileName = null,
        bool deduplicateAutoOrganize = false)
    {
        isRetryable = false;
        skippedDuplicate = false;
        string? targetPath = null;
        bool copiedAcrossVolume = false;
        try
        {
            var fileName = targetFileName ?? Path.GetFileName(sourceFile);
            var desiredPath = Path.Combine(targetDirectory, fileName);

            if (deduplicateAutoOrganize &&
                AutoOrganizeDedupExtensions.Contains(Path.GetExtension(fileName)) &&
                File.Exists(desiredPath) &&
                AreFilesEquivalentForDedup(sourceFile, desiredPath))
            {
                File.Delete(sourceFile);
                skippedDuplicate = true;
                LogService.Info($"Auto-organize skipped duplicate and cleaned source: '{sourceFile}' (matched '{desiredPath}')");
                return null;
            }

            targetPath = GetUniqueEntryPath(desiredPath, isDirectory: false);
            var srcRoot = Path.GetPathRoot(sourceFile);
            var dstRoot = Path.GetPathRoot(targetPath);

            if (string.Equals(srcRoot, dstRoot, StringComparison.OrdinalIgnoreCase))
            {
                File.Move(sourceFile, targetPath);
            }
            else
            {
                DateTime ctime = File.GetCreationTimeUtc(sourceFile);
                DateTime mtime = File.GetLastWriteTimeUtc(sourceFile);
                File.Copy(sourceFile, targetPath, overwrite: false);
                copiedAcrossVolume = true;
                try
                {
                    File.SetCreationTimeUtc(targetPath, ctime);
                    File.SetLastWriteTimeUtc(targetPath, mtime);
                }
                catch
                {
                    // Non-fatal if timestamp preservation fails
                }
                File.Delete(sourceFile);
            }
            DesktopIconService.NotifyShellItemMoved(sourceFile, targetPath, isDirectory: false);
            return targetPath;
        }
        catch (Exception ex)
        {
            isRetryable = ex is IOException;
            bool rolledBack = false;
            if (copiedAcrossVolume && targetPath != null && File.Exists(targetPath) && File.Exists(sourceFile))
            {
                rolledBack = TryDeleteFileForce(targetPath);
            }

            LogService.Warn(
                $"SafeMoveFile failed (rolledBack={rolledBack}): '{sourceFile}' -> '{targetPath ?? targetDirectory}'",
                ex);
            return null;
        }
    }

    private static long TryGetFileLength(string filePath)
    {
        try
        {
            return new FileInfo(filePath).Length;
        }
        catch
        {
            return -1;
        }
    }

    private static bool AreFilesEquivalentForDedup(string sourceFile, string existingFile)
    {
        try
        {
            var srcInfo = new FileInfo(sourceFile);
            var dstInfo = new FileInfo(existingFile);
            if (!srcInfo.Exists || !dstInfo.Exists || srcInfo.Length != dstInfo.Length)
                return false;

            long length = srcInfo.Length;
            if (length == 0)
                return true;

            const int bufferSize = 64 * 1024;
            const long fullCompareLimit = 32L * 1024 * 1024;

            using var srcStream = new FileStream(sourceFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var dstStream = new FileStream(existingFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            byte[] srcBuf = new byte[bufferSize];
            byte[] dstBuf = new byte[bufferSize];

            if (length <= fullCompareLimit)
            {
                long remaining = length;
                while (remaining > 0)
                {
                    int toRead = (int)Math.Min(bufferSize, remaining);
                    int srcRead = ReadExact(srcStream, srcBuf, toRead);
                    int dstRead = ReadExact(dstStream, dstBuf, toRead);
                    if (srcRead != dstRead || !srcBuf.AsSpan(0, srcRead).SequenceEqual(dstBuf.AsSpan(0, dstRead)))
                        return false;
                    remaining -= srcRead;
                    if (srcRead == 0)
                        break;
                }
                return remaining == 0;
            }

            // For large executables (>32 MB): compare head 64KB + tail 64KB in addition to exact size.
            int headReadSrc = ReadExact(srcStream, srcBuf, bufferSize);
            int headReadDst = ReadExact(dstStream, dstBuf, bufferSize);
            if (headReadSrc != headReadDst || !srcBuf.AsSpan(0, headReadSrc).SequenceEqual(dstBuf.AsSpan(0, headReadDst)))
                return false;

            srcStream.Seek(-bufferSize, SeekOrigin.End);
            dstStream.Seek(-bufferSize, SeekOrigin.End);
            int tailReadSrc = ReadExact(srcStream, srcBuf, bufferSize);
            int tailReadDst = ReadExact(dstStream, dstBuf, bufferSize);
            return tailReadSrc == tailReadDst && srcBuf.AsSpan(0, tailReadSrc).SequenceEqual(dstBuf.AsSpan(0, tailReadDst));
        }
        catch (Exception ex)
        {
            LogService.Warn($"AreFilesEquivalentForDedup failed for '{sourceFile}' vs '{existingFile}'", ex);
            return false;
        }
    }

    private static int ReadExact(Stream stream, byte[] buffer, int count)
    {
        int total = 0;
        while (total < count)
        {
            int read = stream.Read(buffer, total, count - total);
            if (read <= 0)
                break;
            total += read;
        }
        return total;
    }

    private static string? SafeMoveDirectory(string sourceDir, string targetDirectory, string? targetDirName = null)
        => SafeMoveDirectory(sourceDir, targetDirectory, out _, targetDirName);

    private static string? SafeMoveDirectory(string sourceDir, string targetDirectory, out bool isRetryable, string? targetDirName = null)
    {
        isRetryable = false;
        string? targetPath = null;
        bool copiedAcrossVolume = false;
        try
        {
            var dirName = targetDirName ?? Path.GetFileName(sourceDir);
            targetPath = GetUniqueEntryPath(Path.Combine(targetDirectory, dirName), isDirectory: true);
            var srcRoot = Path.GetPathRoot(sourceDir);
            var dstRoot = Path.GetPathRoot(targetPath);

            if (string.Equals(srcRoot, dstRoot, StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(sourceDir, targetPath);
            }
            else
            {
                copiedAcrossVolume = true;
                CopyDirectoryRecursive(sourceDir, targetPath);
                Directory.Delete(sourceDir, recursive: true);
            }
            DesktopIconService.NotifyShellItemMoved(sourceDir, targetPath, isDirectory: true);
            return targetPath;
        }
        catch (Exception ex)
        {
            isRetryable = ex is IOException;
            bool rolledBack = false;
            if (copiedAcrossVolume && targetPath != null && Directory.Exists(targetPath) && Directory.Exists(sourceDir))
            {
                rolledBack = TryDeleteDirectoryForce(targetPath);
            }

            LogService.Warn(
                $"SafeMoveDirectory failed (rolledBack={rolledBack}): '{sourceDir}' -> '{targetPath ?? targetDirectory}'",
                ex);
            return null;
        }
    }

    private static bool TryDeleteFileForce(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            File.Delete(path);
            return true;
        }
        catch (Exception ex)
        {
            LogService.Warn($"Rollback delete file failed: '{path}'", ex);
            return false;
        }
    }

    private static bool TryDeleteDirectoryForce(string path)
    {
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(path, "*", System.IO.SearchOption.AllDirectories))
            {
                try
                {
                    var attrs = File.GetAttributes(entry);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(entry, attrs & ~FileAttributes.ReadOnly);
                }
                catch
                {
                    // Best effort attribute cleanup before rollback deletion
                }
            }
            Directory.Delete(path, recursive: true);
            return true;
        }
        catch (Exception ex)
        {
            LogService.Warn($"Rollback delete directory failed: '{path}'", ex);
            return false;
        }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var destFile = Path.Combine(targetDir, Path.GetFileName(file));
            File.Copy(file, destFile, overwrite: false);
        }
        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            var destSubDir = Path.Combine(targetDir, Path.GetFileName(subDir));
            CopyDirectoryRecursive(subDir, destSubDir);
        }
    }

    private static string GetUniqueEntryPath(string desiredPath, bool isDirectory)
    {
        bool Exists(string p) => isDirectory ? Directory.Exists(p) : File.Exists(p);
        if (!Exists(desiredPath))
            return desiredPath;

        var parent = Path.GetDirectoryName(desiredPath) ?? string.Empty;
        var baseName = isDirectory
            ? Path.GetFileName(desiredPath)
            : Path.GetFileNameWithoutExtension(desiredPath);
        var ext = isDirectory ? string.Empty : Path.GetExtension(desiredPath);

        int count = 1;
        string candidate;
        do
        {
            candidate = Path.Combine(parent, $"{baseName} ({count}){ext}");
            count++;
        } while (Exists(candidate));

        return candidate;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F1} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }

    private List<MoveRecord> LoadHistory()
    {
        if (!File.Exists(_configService.HistoryPath))
            return new List<MoveRecord>();

        try
        {
            var json = File.ReadAllText(_configService.HistoryPath);
            return JsonSerializer.Deserialize<List<MoveRecord>>(json, JsonOptions) ?? new List<MoveRecord>();
        }
        catch (Exception ex)
        {
            LogService.Warn($"LoadHistory failed for '{_configService.HistoryPath}'", ex);
            return new List<MoveRecord>();
        }
    }

    private void AppendHistory(List<MoveRecord> newRecords)
    {
        var history = LoadHistory();
        history.AddRange(newRecords);
        if (history.Count > 500)
            history = history.Skip(history.Count - 500).ToList();
        SaveHistory(history);
    }

    private void SaveHistory(List<MoveRecord> history)
    {
        var json = JsonSerializer.Serialize(history, JsonOptions);
        var tmpPath = _configService.HistoryPath + ".tmp";
        File.WriteAllText(tmpPath, json);
        File.Move(tmpPath, _configService.HistoryPath, overwrite: true);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopWatching();
        _desktopDebounceTimer.Dispose();
        _desktopRetryTimer.Dispose();
        _categoryDebounceTimer.Dispose();
    }
}
