using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinToys.Models;

namespace WinToys.Services
{
    public sealed class FolderIndexerService
    {
        private const int MaxIndexedFolders = 25000;

        private sealed class IndexedFolder
        {
            public FolderEntry Entry;
            public List<string[]> Units;
        }

        private static readonly HashSet<string> GlobalExcludedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "$recycle.bin",
            "system volume information",
            "recovery",
            "perflogs",
            "msocache",
            "config.msi",
            "appdata",
            "node_modules",
            ".git",
            ".svn",
            ".hg",
            ".vs",
            ".vscode",
            ".idea",
            "__pycache__",
            ".venv",
            "venv",
            "obj",
            "bin",
            ".cache",
            "cache",
            "code cache",
            "gpucache",
            "crashdumps",
            "windowsapps",
            "temp",
            "tmp"
        };

        private static readonly HashSet<string> SystemDriveExcludedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "windows",
            "programdata",
            "winsxs",
            "documents and settings"
        };

        private readonly PinyinService _pinyin;
        private readonly object _lock = new object();
        private List<IndexedFolder> _folders = new List<IndexedFolder>();
        private List<IndexedFolder> _quickRoots = new List<IndexedFolder>();
        private ImageSource _defaultFolderIcon;
        private bool _isRefreshing;

        public event Action IndexUpdated;

        public int FolderCount
        {
            get
            {
                lock (_lock) { return _folders.Count; }
            }
        }

        public FolderIndexerService(PinyinService pinyin)
        {
            _pinyin = pinyin;
        }

        public static bool TryParseInput(string rawInput, out string folderQuery)
        {
            folderQuery = null;
            if (string.IsNullOrEmpty(rawInput)) return false;
            string trimmed = rawInput.TrimStart();
            if (trimmed.StartsWith(">", StringComparison.Ordinal) ||
                trimmed.StartsWith("＞", StringComparison.Ordinal) ||
                trimmed.StartsWith("》", StringComparison.Ordinal))
            {
                folderQuery = trimmed.Substring(1).TrimStart();
                return true;
            }
            return false;
        }

        public void RefreshAsync()
        {
            Task.Run(new Action(RefreshSync));
        }

        public void RefreshSync()
        {
            lock (_lock)
            {
                if (_isRefreshing) return;
                _isRefreshing = true;
            }

            try
            {
                ImageSource defaultIcon = GetDefaultFolderIcon();
                List<IndexedFolder> collected = new List<IndexedFolder>();
                List<IndexedFolder> quickRoots = new List<IndexedFolder>();
                HashSet<string> seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // 1. Priority User Folders
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string downloads = !string.IsNullOrEmpty(userProfile) ? Path.Combine(userProfile, "Downloads") : "";

                AddPriorityRootAndScan(desktop, "桌面", 2, collected, quickRoots, seenPaths, defaultIcon);
                AddPriorityRootAndScan(documents, "文档", 3, collected, quickRoots, seenPaths, defaultIcon);
                AddPriorityRootAndScan(downloads, "下载", 2, collected, quickRoots, seenPaths, defaultIcon);
                AddPriorityRootAndScan(userProfile, "用户目录", 2, collected, quickRoots, seenPaths, defaultIcon);

                // 2. Fixed Drives (C/D/E... shallow scan 3-4 levels)
                string sysRootDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
                DriveInfo[] drives = DriveInfo.GetDrives();
                for (int i = 0; i < drives.Length; i++)
                {
                    DriveInfo d = drives[i];
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                        string rootPath = d.RootDirectory.FullName;
                        bool isSysDrive = string.Equals(rootPath, sysRootDrive, StringComparison.OrdinalIgnoreCase);
                        int maxDepth = isSysDrive ? 3 : 4;

                        string driveLabel = "磁盘 " + rootPath.TrimEnd('\\');
                        if (!string.IsNullOrEmpty(d.VolumeLabel))
                        {
                            driveLabel = d.VolumeLabel + " (" + rootPath.TrimEnd('\\') + ")";
                        }

                        IndexedFolder rootItem = CreateIndexedFolder(
                            driveLabel,
                            rootPath,
                            "本地磁盘",
                            0,
                            true,
                            ExtractFolderIconOrDefault(rootPath, defaultIcon));

                        if (seenPaths.Add(NormalizePathKey(rootPath)))
                        {
                            collected.Add(rootItem);
                        }
                        quickRoots.Add(rootItem);

                        ScanRecursive(rootPath, "本地磁盘", 1, maxDepth, isSysDrive, false, collected, seenPaths, defaultIcon);
                    }
                    catch
                    {
                        // Skip inaccessible drive
                    }
                }

                lock (_lock)
                {
                    _folders = collected;
                    _quickRoots = quickRoots;
                }

                Action handler = IndexUpdated;
                if (handler != null) handler();
            }
            finally
            {
                lock (_lock) { _isRefreshing = false; }
            }
        }

        public List<SearchResultItem> Search(string rawQuery, int maxResults)
        {
            List<SearchResultItem> results = new List<SearchResultItem>();

            string query = (rawQuery ?? "").Trim();
            if (query.Length == 0)
            {
                List<IndexedFolder> rootsSnapshot;
                lock (_lock) { rootsSnapshot = _quickRoots; }
                int qCount = Math.Min(maxResults, rootsSnapshot.Count);
                for (int i = 0; i < qCount; i++)
                {
                    results.Add(ToSearchResult(rootsSnapshot[i].Entry));
                }
                return results;
            }

            // Live Path Navigation / Completion Mode (e.g. D:\AI\win or ~/Downloads)
            if (IsPathLikeQuery(query))
            {
                List<SearchResultItem> pathResults = SearchByPath(query, maxResults);
                if (pathResults.Count > 0)
                {
                    return pathResults;
                }
            }

            List<IndexedFolder> snapshot;
            lock (_lock) { snapshot = _folders; }

            string[] tokens = query.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            List<KeyValuePair<int, IndexedFolder>> scored = new List<KeyValuePair<int, IndexedFolder>>();

            for (int i = 0; i < snapshot.Count; i++)
            {
                IndexedFolder item = snapshot[i];
                int score = ScoreFolder(item, query, tokens);
                if (score > 0)
                {
                    scored.Add(new KeyValuePair<int, IndexedFolder>(score, item));
                }
            }

            scored.Sort(delegate(KeyValuePair<int, IndexedFolder> a, KeyValuePair<int, IndexedFolder> b)
            {
                int cmp = b.Key.CompareTo(a.Key);
                if (cmp != 0) return cmp;
                int depthCmp = a.Value.Entry.Depth.CompareTo(b.Value.Entry.Depth);
                if (depthCmp != 0) return depthCmp;
                return string.Compare(a.Value.Entry.Name, b.Value.Entry.Name, StringComparison.CurrentCultureIgnoreCase);
            });

            int count = Math.Min(maxResults, scored.Count);
            for (int i = 0; i < count; i++)
            {
                results.Add(ToSearchResult(scored[i].Value.Entry));
            }
            return results;
        }

        public static bool OpenFolder(FolderEntry folder, out string error)
        {
            error = null;
            if (folder == null || string.IsNullOrWhiteSpace(folder.FullPath))
            {
                error = "无效的文件夹路径";
                return false;
            }

            if (!Directory.Exists(folder.FullPath))
            {
                error = "文件夹不存在: " + folder.FullPath;
                return false;
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "\"" + folder.FullPath + "\"");
                psi.UseShellExecute = true;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private int ScoreFolder(IndexedFolder item, string query, string[] tokens)
        {
            FolderEntry entry = item.Entry;
            int score = 0;

            if (tokens.Length <= 1)
            {
                score = _pinyin.ComputeTextMatchScore(entry.Name, null, entry.EnglishInitials, query, item.Units);
                if (score == 0 && query.Length >= 3)
                {
                    // Fallback: match against full path (e.g. searching parent+child fragment)
                    if (entry.FullPath.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        score = 420;
                    }
                }
            }
            else
            {
                // Multi-token query: all tokens must match either name or full path, last token prefers folder name
                string lastToken = tokens[tokens.Length - 1];
                int nameScore = _pinyin.ComputeTextMatchScore(entry.Name, null, entry.EnglishInitials, lastToken, item.Units);
                bool allMatch = true;
                for (int t = 0; t < tokens.Length; t++)
                {
                    string tok = tokens[t];
                    bool inPath = entry.FullPath.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool inName = (t == tokens.Length - 1 && nameScore > 0) ||
                                  (_pinyin.ComputeTextMatchScore(entry.Name, null, entry.EnglishInitials, tok, item.Units) > 0);
                    if (!inPath && !inName)
                    {
                        allMatch = false;
                        break;
                    }
                }

                if (allMatch)
                {
                    score = (nameScore > 0) ? nameScore : 500;
                }
            }

            if (score > 0)
            {
                if (entry.IsPriorityRoot) score += 25;
                score += Math.Max(0, 12 - entry.Depth * 2);
            }

            return score;
        }

        private List<SearchResultItem> SearchByPath(string rawQuery, int maxResults)
        {
            List<SearchResultItem> results = new List<SearchResultItem>();
            string normalized = rawQuery.Replace('/', '\\').Trim();

            if (normalized.StartsWith("~\\", StringComparison.Ordinal) || normalized == "~")
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                normalized = home + normalized.Substring(1);
            }
            else if (normalized.Length == 2 && char.IsLetter(normalized[0]) && normalized[1] == ':')
            {
                normalized += "\\";
            }

            string parentDir;
            string leafFilter;
            bool trailingSlash = normalized.EndsWith("\\", StringComparison.Ordinal);

            if (trailingSlash)
            {
                parentDir = normalized.Length > 3 ? normalized.TrimEnd('\\') : normalized;
                leafFilter = "";
            }
            else
            {
                try
                {
                    parentDir = Path.GetDirectoryName(normalized);
                    leafFilter = Path.GetFileName(normalized) ?? "";
                }
                catch
                {
                    return results;
                }
            }

            if (string.IsNullOrEmpty(parentDir) || !Directory.Exists(parentDir))
            {
                return results;
            }

            ImageSource defaultIcon = GetDefaultFolderIcon();
            List<KeyValuePair<int, FolderEntry>> matches = new List<KeyValuePair<int, FolderEntry>>();

            // If exact path exists without trailing slash, include it as top candidate
            if (!trailingSlash && Directory.Exists(normalized))
            {
                string exactName = Path.GetFileName(normalized);
                if (string.IsNullOrEmpty(exactName)) exactName = normalized;
                FolderEntry exactEntry = new FolderEntry
                {
                    Name = exactName,
                    FullPath = normalized,
                    SourceLabel = "精确路径",
                    Depth = 0,
                    IsPriorityRoot = true,
                    EnglishInitials = PinyinService.ExtractEnglishInitials(exactName),
                    Icon = defaultIcon
                };
                matches.Add(new KeyValuePair<int, FolderEntry>(1100, exactEntry));
            }

            try
            {
                string[] subDirs = Directory.GetDirectories(parentDir);
                bool allowHidden = leafFilter.StartsWith(".", StringComparison.Ordinal);

                for (int i = 0; i < subDirs.Length; i++)
                {
                    string sub = subDirs[i];
                    try
                    {
                        DirectoryInfo di = new DirectoryInfo(sub);
                        if ((di.Attributes & FileAttributes.System) != 0) continue;
                        if (!allowHidden && (di.Attributes & FileAttributes.Hidden) != 0) continue;

                        if (string.Equals(sub, normalized, StringComparison.OrdinalIgnoreCase)) continue;

                        int score = 800;
                        if (!string.IsNullOrEmpty(leafFilter))
                        {
                            List<string[]> units = _pinyin.ExtractUnits(di.Name);
                            string engInit = PinyinService.ExtractEnglishInitials(di.Name);
                            score = _pinyin.ComputeTextMatchScore(di.Name, null, engInit, leafFilter, units);
                            if (score <= 0) continue;
                        }

                        FolderEntry entry = new FolderEntry
                        {
                            Name = di.Name,
                            FullPath = di.FullName,
                            SourceLabel = "路径补全",
                            Depth = 0,
                            EnglishInitials = PinyinService.ExtractEnglishInitials(di.Name),
                            Icon = defaultIcon
                        };
                        matches.Add(new KeyValuePair<int, FolderEntry>(score, entry));
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
                return results;
            }

            matches.Sort(delegate(KeyValuePair<int, FolderEntry> a, KeyValuePair<int, FolderEntry> b)
            {
                int cmp = b.Key.CompareTo(a.Key);
                if (cmp != 0) return cmp;
                return string.Compare(a.Value.Name, b.Value.Name, StringComparison.CurrentCultureIgnoreCase);
            });

            // If user typed trailing slash (e.g. D:\AI\) and we have subfolders or empty folder, also allow opening current folder
            if (trailingSlash && matches.Count == 0 && Directory.Exists(parentDir))
            {
                string curName = Path.GetFileName(parentDir.TrimEnd('\\'));
                if (string.IsNullOrEmpty(curName)) curName = parentDir;
                results.Add(ToSearchResult(new FolderEntry
                {
                    Name = curName,
                    FullPath = parentDir,
                    SourceLabel = "当前目录",
                    Icon = defaultIcon
                }));
                return results;
            }

            int count = Math.Min(maxResults, matches.Count);
            for (int i = 0; i < count; i++)
            {
                results.Add(ToSearchResult(matches[i].Value));
            }
            return results;
        }

        private static bool IsPathLikeQuery(string query)
        {
            if (query.Length >= 2 && char.IsLetter(query[0]) && query[1] == ':') return true;
            if (query.StartsWith("~", StringComparison.Ordinal) ||
                query.StartsWith("\\", StringComparison.Ordinal) ||
                query.StartsWith("/", StringComparison.Ordinal))
            {
                return true;
            }
            return query.IndexOf('\\') >= 0 || query.IndexOf('/') >= 0;
        }

        private void AddPriorityRootAndScan(
            string path,
            string label,
            int maxDepth,
            List<IndexedFolder> collected,
            List<IndexedFolder> quickRoots,
            HashSet<string> seenPaths,
            ImageSource defaultIcon)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;

            string key = NormalizePathKey(path);
            string displayName = Path.GetFileName(path.TrimEnd('\\'));
            if (string.IsNullOrEmpty(displayName)) displayName = label;

            ImageSource icon = ExtractFolderIconOrDefault(path, defaultIcon);
            IndexedFolder rootItem = CreateIndexedFolder(displayName, path, label, 0, true, icon);

            if (seenPaths.Add(key))
            {
                collected.Add(rootItem);
            }
            quickRoots.Add(rootItem);

            ScanRecursive(path, label, 1, maxDepth, false, true, collected, seenPaths, defaultIcon);
        }

        private void ScanRecursive(
            string currentDir,
            string sourceLabel,
            int depth,
            int maxDepth,
            bool isSysDrive,
            bool isPriorityBranch,
            List<IndexedFolder> collected,
            HashSet<string> seenPaths,
            ImageSource defaultIcon)
        {
            if (depth > maxDepth || collected.Count >= MaxIndexedFolders) return;

            string[] subDirs;
            try
            {
                subDirs = Directory.GetDirectories(currentDir);
            }
            catch
            {
                return;
            }

            for (int i = 0; i < subDirs.Length; i++)
            {
                if (collected.Count >= MaxIndexedFolders) break;
                string sub = subDirs[i];
                try
                {
                    DirectoryInfo di = new DirectoryInfo(sub);
                    FileAttributes attrs = di.Attributes;
                    if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
                    if ((attrs & FileAttributes.System) != 0) continue;
                    if ((attrs & FileAttributes.Hidden) != 0) continue;

                    string name = di.Name;
                    if (GlobalExcludedNames.Contains(name)) continue;
                    if (isSysDrive && SystemDriveExcludedNames.Contains(name)) continue;

                    string key = NormalizePathKey(di.FullName);
                    if (seenPaths.Add(key))
                    {
                        collected.Add(CreateIndexedFolder(
                            name,
                            di.FullName,
                            sourceLabel,
                            depth,
                            isPriorityBranch && depth <= 1,
                            defaultIcon));
                    }

                    if (depth < maxDepth)
                    {
                        ScanRecursive(di.FullName, sourceLabel, depth + 1, maxDepth, isSysDrive, isPriorityBranch, collected, seenPaths, defaultIcon);
                    }
                }
                catch
                {
                    // Skip inaccessible directory
                }
            }
        }

        private IndexedFolder CreateIndexedFolder(
            string name,
            string fullPath,
            string sourceLabel,
            int depth,
            bool isPriorityRoot,
            ImageSource icon)
        {
            FolderEntry entry = new FolderEntry();
            entry.Name = name;
            entry.FullPath = fullPath;
            entry.SourceLabel = sourceLabel;
            entry.Depth = depth;
            entry.IsPriorityRoot = isPriorityRoot;
            entry.EnglishInitials = PinyinService.ExtractEnglishInitials(name);
            entry.Icon = icon;

            IndexedFolder indexed = new IndexedFolder();
            indexed.Entry = entry;
            indexed.Units = _pinyin.ExtractUnits(name);
            return indexed;
        }

        private static SearchResultItem ToSearchResult(FolderEntry folder)
        {
            return new SearchResultItem
            {
                Kind = ResultKind.Folder,
                Title = folder.Name,
                Subtitle = folder.FullPath + "  (Enter 打开 · Ctrl+Enter / 右键复制路径)",
                BadgeText = folder.SourceLabel ?? "文件夹",
                Icon = folder.Icon,
                Folder = folder,
                CopyOnClickText = folder.FullPath,
                CopyOnEnterText = folder.FullPath
            };
        }

        private static string NormalizePathKey(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            return path.Length > 3 ? path.TrimEnd('\\') : path;
        }

        #region Native Folder Icon Extraction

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

        private const uint SHGFI_ICON = 0x000000100;
        private const uint SHGFI_LARGEICON = 0x000000000;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private ImageSource GetDefaultFolderIcon()
        {
            if (_defaultFolderIcon != null) return _defaultFolderIcon;
            string probe = Environment.SystemDirectory;
            ImageSource extracted = ExtractFolderIcon(probe);
            if (extracted != null)
            {
                _defaultFolderIcon = extracted;
                return _defaultFolderIcon;
            }
            return null;
        }

        private static ImageSource ExtractFolderIconOrDefault(string path, ImageSource fallback)
        {
            ImageSource icon = ExtractFolderIcon(path);
            return icon ?? fallback;
        }

        private static ImageSource ExtractFolderIcon(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                SHFILEINFO shinfo = new SHFILEINFO();
                IntPtr res = SHGetFileInfo(path, 0, ref shinfo, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), SHGFI_ICON | SHGFI_LARGEICON);
                if (res != IntPtr.Zero && shinfo.hIcon != IntPtr.Zero)
                {
                    try
                    {
                        BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                            shinfo.hIcon,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
                    finally
                    {
                        DestroyIcon(shinfo.hIcon);
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        #endregion
    }
}
