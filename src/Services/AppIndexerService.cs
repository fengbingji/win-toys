using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinToys.Models;

namespace WinToys.Services
{
    public sealed class AppIndexerService : IDisposable
    {
        private sealed class IndexedApp
        {
            public AppEntry Entry;
            public List<string[]> Units;
        }

        private readonly PinyinService _pinyin;
        private readonly object _lock = new object();
        private List<IndexedApp> _apps = new List<IndexedApp>();
        private readonly List<FileSystemWatcher> _watchers = new List<FileSystemWatcher>();
        private Timer _refreshDebounceTimer;
        private bool _isRefreshing;

        public event Action IndexUpdated;

        public int AppCount
        {
            get
            {
                lock (_lock) { return _apps.Count; }
            }
        }

        public AppIndexerService(PinyinService pinyin)
        {
            _pinyin = pinyin;
            SetupWatchers();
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
                List<IndexedApp> collected = new List<IndexedApp>();
                HashSet<string> seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // 1. User Desktop & Public Desktop (top-level shortcuts & executables)
                ScanDirectory(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    "桌面",
                    SearchOption.TopDirectoryOnly,
                    collected,
                    seenKeys);
                ScanDirectory(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                    "公共桌面",
                    SearchOption.TopDirectoryOnly,
                    collected,
                    seenKeys);

                // 2. User Start Menu & All Users Start Menu (recursive)
                ScanDirectory(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    "开始菜单",
                    SearchOption.AllDirectories,
                    collected,
                    seenKeys);
                ScanDirectory(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                    "开始菜单",
                    SearchOption.AllDirectories,
                    collected,
                    seenKeys);
                ScanDirectory(
                    Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                    "开始菜单",
                    SearchOption.TopDirectoryOnly,
                    collected,
                    seenKeys);
                ScanDirectory(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                    "开始菜单",
                    SearchOption.TopDirectoryOnly,
                    collected,
                    seenKeys);

                // 3. Windows 10+ Start Menu UWP / Store Apps (shell:AppsFolder)
                ScanAppsFolder(collected, seenKeys);

                lock (_lock)
                {
                    _apps = collected;
                }

                Action handler = IndexUpdated;
                if (handler != null) handler();
            }
            finally
            {
                lock (_lock) { _isRefreshing = false; }
            }
        }

        public List<SearchResultItem> Search(string query, int maxResults)
        {
            List<KeyValuePair<int, SearchResultItem>> scored = SearchScored(query, maxResults);
            List<SearchResultItem> results = new List<SearchResultItem>(scored.Count);
            for (int i = 0; i < scored.Count; i++)
            {
                results.Add(scored[i].Value);
            }
            return results;
        }

        public List<KeyValuePair<int, SearchResultItem>> SearchScored(string query, int maxResults)
        {
            List<KeyValuePair<int, SearchResultItem>> results = new List<KeyValuePair<int, SearchResultItem>>();
            if (string.IsNullOrWhiteSpace(query)) return results;

            List<IndexedApp> snapshot;
            lock (_lock)
            {
                snapshot = _apps;
            }

            List<KeyValuePair<int, IndexedApp>> scored = new List<KeyValuePair<int, IndexedApp>>();
            for (int i = 0; i < snapshot.Count; i++)
            {
                IndexedApp item = snapshot[i];
                int score = _pinyin.ComputeMatchScore(item.Entry, query, item.Units);
                if (score > 0)
                {
                    scored.Add(new KeyValuePair<int, IndexedApp>(score, item));
                }
            }

            scored.Sort(delegate(KeyValuePair<int, IndexedApp> a, KeyValuePair<int, IndexedApp> b)
            {
                int cmp = b.Key.CompareTo(a.Key);
                if (cmp != 0) return cmp;
                return string.Compare(a.Value.Entry.Name, b.Value.Entry.Name, StringComparison.CurrentCultureIgnoreCase);
            });

            int count = Math.Min(maxResults, scored.Count);
            for (int i = 0; i < count; i++)
            {
                AppEntry app = scored[i].Value.Entry;
                string sub = app.SourceLabel;
                if (!string.IsNullOrEmpty(app.TargetPath))
                {
                    sub = app.SourceLabel + " · " + app.TargetPath;
                }
                else if (app.IsUwp)
                {
                    sub = app.SourceLabel + " · Windows 应用";
                }

                results.Add(new KeyValuePair<int, SearchResultItem>(
                    scored[i].Key,
                    new SearchResultItem
                    {
                        Kind = ResultKind.App,
                        Title = app.Name,
                        Subtitle = sub,
                        BadgeText = app.SourceLabel,
                        Icon = app.Icon,
                        App = app
                    }));
            }

            return results;
        }

        public static bool LaunchApp(AppEntry app, out string error)
        {
            error = null;
            if (app == null)
            {
                error = "无效的应用条目";
                return false;
            }

            try
            {
                if (app.IsUwp && !string.IsNullOrEmpty(app.AppUserModelId))
                {
                    ProcessStartInfo uwpPsi = new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + app.AppUserModelId);
                    uwpPsi.UseShellExecute = true;
                    Process.Start(uwpPsi);
                    return true;
                }

                string launchTarget = !string.IsNullOrEmpty(app.ShortcutPath) && File.Exists(app.ShortcutPath)
                    ? app.ShortcutPath
                    : app.TargetPath;

                if (string.IsNullOrEmpty(launchTarget))
                {
                    error = "应用路径不存在";
                    return false;
                }

                ProcessStartInfo psi = new ProcessStartInfo(launchTarget);
                psi.UseShellExecute = true;
                if (string.IsNullOrEmpty(app.ShortcutPath) && !string.IsNullOrEmpty(app.Arguments))
                {
                    psi.Arguments = app.Arguments;
                }
                if (!string.IsNullOrEmpty(app.WorkingDirectory) && Directory.Exists(app.WorkingDirectory))
                {
                    psi.WorkingDirectory = app.WorkingDirectory;
                }
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private void ScanDirectory(
            string dir,
            string sourceLabel,
            SearchOption option,
            List<IndexedApp> collected,
            HashSet<string> seenKeys)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

            try
            {
                string[] files = Directory.GetFiles(dir, "*.*", option);
                object wshShell = null;
                Type wshType = Type.GetTypeFromProgID("WScript.Shell");
                if (wshType != null)
                {
                    try { wshShell = Activator.CreateInstance(wshType); }
                    catch { wshShell = null; }
                }

                for (int i = 0; i < files.Length; i++)
                {
                    string file = files[i];
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext != ".lnk" && ext != ".url" && ext != ".exe" && ext != ".appref-ms") continue;

                    string name = Path.GetFileNameWithoutExtension(file);
                    if (IsNoiseShortcut(name)) continue;

                    AppEntry entry = new AppEntry();
                    entry.Name = name;
                    entry.ShortcutPath = file;
                    entry.SourceLabel = sourceLabel;

                    if (ext == ".lnk" && wshShell != null)
                    {
                        ResolveLnk(wshShell, file, entry);
                    }
                    else if (ext == ".url")
                    {
                        ResolveUrl(file, entry);
                    }
                    else
                    {
                        entry.TargetPath = file;
                    }

                    if (!string.IsNullOrEmpty(entry.TargetPath))
                    {
                        string tName = Path.GetFileNameWithoutExtension(entry.TargetPath);
                        if (IsNoiseTarget(tName)) continue;
                        entry.TargetExeName = tName;
                    }

                    string dedupKey = (name + "|" + (entry.TargetPath ?? file)).ToLowerInvariant();
                    string nameKey = "name|" + name.ToLowerInvariant();
                    if (seenKeys.Contains(dedupKey) || seenKeys.Contains(nameKey)) continue;
                    seenKeys.Add(dedupKey);
                    seenKeys.Add(nameKey);

                    entry.EnglishInitials = PinyinService.ExtractEnglishInitials(entry.Name);
                    entry.Icon = ExtractIconForFile(file, entry.TargetPath);

                    IndexedApp indexed = new IndexedApp();
                    indexed.Entry = entry;
                    indexed.Units = _pinyin.ExtractUnits(entry.Name);
                    collected.Add(indexed);
                }

                if (wshShell != null && Marshal.IsComObject(wshShell))
                {
                    Marshal.FinalReleaseComObject(wshShell);
                }
            }
            catch
            {
                // Ignore inaccessible subfolders
            }
        }

        private void ScanAppsFolder(List<IndexedApp> collected, HashSet<string> seenKeys)
        {
            // Shell.Application must run in STA or handle COM gracefully
            Thread staThread = new Thread(delegate()
            {
                object shellApp = null;
                object folder = null;
                object items = null;
                try
                {
                    Type shellType = Type.GetTypeFromProgID("Shell.Application");
                    if (shellType == null) return;
                    shellApp = Activator.CreateInstance(shellType);
                    folder = shellType.InvokeMember("NameSpace", BindingFlags.InvokeMethod, null, shellApp, new object[] { "shell:AppsFolder" });
                    if (folder == null) return;

                    items = folder.GetType().InvokeMember("Items", BindingFlags.InvokeMethod, null, folder, null);
                    if (items == null) return;

                    int count = (int)items.GetType().InvokeMember("Count", BindingFlags.GetProperty, null, items, null);
                    for (int i = 0; i < count; i++)
                    {
                        object item = null;
                        try
                        {
                            item = items.GetType().InvokeMember("Item", BindingFlags.InvokeMethod, null, items, new object[] { i });
                            if (item == null) continue;
                            string name = (string)item.GetType().InvokeMember("Name", BindingFlags.GetProperty, null, item, null);
                            string path = (string)item.GetType().InvokeMember("Path", BindingFlags.GetProperty, null, item, null);
                            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
                            if (IsNoiseShortcut(name)) continue;

                            // Prioritize keeping Desktop/Start Menu .lnk if already indexed by same name
                            string nameKey = "name|" + name.ToLowerInvariant();
                            if (seenKeys.Contains(nameKey)) continue;

                            // Only include UWP / Store / Start apps (identified by '!' in AUMID or GUID/shell paths)
                            bool isUwp = path.IndexOf('!') >= 0 || path.StartsWith("::", StringComparison.Ordinal) || path.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase);
                            if (!isUwp && !File.Exists(path)) continue;

                            seenKeys.Add(nameKey);

                            AppEntry entry = new AppEntry();
                            entry.Name = name.Trim();
                            entry.IsUwp = true;
                            entry.AppUserModelId = path;
                            entry.TargetPath = isUwp ? "" : path;
                            entry.TargetExeName = !isUwp ? Path.GetFileNameWithoutExtension(path) : "";
                            entry.SourceLabel = "开始菜单";
                            entry.EnglishInitials = PinyinService.ExtractEnglishInitials(entry.Name);
                            entry.Icon = ExtractUwpIcon(path);

                            IndexedApp indexed = new IndexedApp();
                            indexed.Entry = entry;
                            indexed.Units = _pinyin.ExtractUnits(entry.Name);
                            collected.Add(indexed);
                        }
                        catch
                        {
                            // Skip problematic AppsFolder entry
                        }
                        finally
                        {
                            if (item != null && Marshal.IsComObject(item))
                            {
                                Marshal.FinalReleaseComObject(item);
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore Shell.Application errors
                }
                finally
                {
                    if (items != null && Marshal.IsComObject(items)) Marshal.FinalReleaseComObject(items);
                    if (folder != null && Marshal.IsComObject(folder)) Marshal.FinalReleaseComObject(folder);
                    if (shellApp != null && Marshal.IsComObject(shellApp)) Marshal.FinalReleaseComObject(shellApp);
                }
            });
            staThread.SetApartmentState(ApartmentState.STA);
            staThread.IsBackground = true;
            staThread.Start();
            staThread.Join(5000);
        }

        private static void ResolveLnk(object wshShell, string lnkPath, AppEntry entry)
        {
            object shortcut = null;
            try
            {
                shortcut = wshShell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, wshShell, new object[] { lnkPath });
                if (shortcut == null) return;
                Type st = shortcut.GetType();
                entry.TargetPath = (string)st.InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null);
                entry.Arguments = (string)st.InvokeMember("Arguments", BindingFlags.GetProperty, null, shortcut, null);
                entry.WorkingDirectory = (string)st.InvokeMember("WorkingDirectory", BindingFlags.GetProperty, null, shortcut, null);
            }
            catch
            {
                entry.TargetPath = lnkPath;
            }
            finally
            {
                if (shortcut != null && Marshal.IsComObject(shortcut))
                {
                    Marshal.FinalReleaseComObject(shortcut);
                }
            }
        }

        private static void ResolveUrl(string urlPath, AppEntry entry)
        {
            try
            {
                string[] lines = File.ReadAllLines(urlPath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                    {
                        entry.TargetPath = line.Substring(4).Trim();
                        break;
                    }
                }
            }
            catch
            {
                entry.TargetPath = urlPath;
            }
        }

        private static bool IsNoiseShortcut(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string n = name.Trim().ToLowerInvariant();
            if (n.StartsWith("uninstall", StringComparison.Ordinal) ||
                n.EndsWith("uninstall", StringComparison.Ordinal) ||
                n.Contains("卸载") ||
                n.Contains("readme") ||
                n.Contains("自述") ||
                n == "help" ||
                n == "帮助" ||
                n == "desktop")
            {
                return true;
            }
            return false;
        }

        private static bool IsNoiseTarget(string targetExeName)
        {
            if (string.IsNullOrEmpty(targetExeName)) return false;
            string t = targetExeName.ToLowerInvariant();
            return t.StartsWith("unins", StringComparison.Ordinal) || t == "uninstall";
        }

        private void SetupWatchers()
        {
            string[] dirs = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
            };

            for (int i = 0; i < dirs.Length; i++)
            {
                string dir = dirs[i];
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                try
                {
                    FileSystemWatcher watcher = new FileSystemWatcher(dir);
                    watcher.IncludeSubdirectories = (i >= 2);
                    watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite;
                    watcher.Created += OnDirectoryChanged;
                    watcher.Deleted += OnDirectoryChanged;
                    watcher.Renamed += OnDirectoryRenamed;
                    watcher.EnableRaisingEvents = true;
                    _watchers.Add(watcher);
                }
                catch
                {
                    // Ignore watcher errors on restricted folders
                }
            }
        }

        private void OnDirectoryChanged(object sender, FileSystemEventArgs e)
        {
            ScheduleDebouncedRefresh();
        }

        private void OnDirectoryRenamed(object sender, RenamedEventArgs e)
        {
            ScheduleDebouncedRefresh();
        }

        private void ScheduleDebouncedRefresh()
        {
            if (_refreshDebounceTimer == null)
            {
                _refreshDebounceTimer = new Timer(delegate(object state)
                {
                    RefreshAsync();
                }, null, 2000, Timeout.Infinite);
            }
            else
            {
                _refreshDebounceTimer.Change(2000, Timeout.Infinite);
            }
        }

        #region Native Icon Extraction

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

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
        private interface IShellItemImageFactory
        {
            void GetImage(
                [In, MarshalAs(UnmanagedType.Struct)] SIZE size,
                [In] int flags,
                [Out] out IntPtr phbm);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int cx;
            public int cy;
        }

        private static ImageSource ExtractIconForFile(string shortcutPath, string targetPath)
        {
            string probe = !string.IsNullOrEmpty(shortcutPath) && File.Exists(shortcutPath)
                ? shortcutPath
                : targetPath;
            if (string.IsNullOrEmpty(probe)) return null;

            try
            {
                SHFILEINFO shinfo = new SHFILEINFO();
                IntPtr res = SHGetFileInfo(probe, 0, ref shinfo, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), SHGFI_ICON | SHGFI_LARGEICON);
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
                // Fallback below
            }

            try
            {
                if (!string.IsNullOrEmpty(targetPath) && File.Exists(targetPath))
                {
                    using (Icon ico = Icon.ExtractAssociatedIcon(targetPath))
                    {
                        if (ico != null)
                        {
                            BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                                ico.Handle,
                                Int32Rect.Empty,
                                BitmapSizeOptions.FromEmptyOptions());
                            src.Freeze();
                            return src;
                        }
                    }
                }
            }
            catch
            {
                // Ignore icon extraction errors
            }
            return null;
        }

        private static ImageSource ExtractUwpIcon(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return null;
            IShellItemImageFactory factory = null;
            IntPtr hBitmap = IntPtr.Zero;
            try
            {
                Guid guid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
                SHCreateItemFromParsingName("shell:AppsFolder\\" + aumid, IntPtr.Zero, guid, out factory);
                if (factory == null) return null;
                SIZE sz = new SIZE { cx = 32, cy = 32 };
                factory.GetImage(sz, 0, out hBitmap);
                if (hBitmap != IntPtr.Zero)
                {
                    BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(
                        hBitmap,
                        IntPtr.Zero,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
            }
            catch
            {
                // Ignore UWP icon error
            }
            finally
            {
                if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                if (factory != null && Marshal.IsComObject(factory)) Marshal.FinalReleaseComObject(factory);
            }
            return null;
        }

        #endregion

        public void Dispose()
        {
            if (_refreshDebounceTimer != null)
            {
                _refreshDebounceTimer.Dispose();
                _refreshDebounceTimer = null;
            }
            for (int i = 0; i < _watchers.Count; i++)
            {
                _watchers[i].Dispose();
            }
            _watchers.Clear();
        }
    }
}
