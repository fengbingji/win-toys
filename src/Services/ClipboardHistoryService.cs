using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinToys.Models;

namespace WinToys.Services
{
    public enum ClipboardItemKind
    {
        Text,
        Image
    }

    public class ClipboardRecord
    {
        public string Id { get; set; }
        public ClipboardItemKind Kind { get; set; }
        public string TextContent { get; set; }
        public string ImageFileName { get; set; }
        public int ImageWidth { get; set; }
        public int ImageHeight { get; set; }
        public string ContentHash { get; set; }
        public bool IsPinned { get; set; }
        public bool IsUrl { get; set; }
        public string CreatedAt { get; set; }
        public long UpdatedAtMs { get; set; }

        [ScriptIgnore]
        public ImageSource Thumbnail { get; set; }

        public ClipboardRecord()
        {
            Id = "";
            Kind = ClipboardItemKind.Text;
            TextContent = "";
            ImageFileName = "";
            ContentHash = "";
            CreatedAt = "";
        }
    }

    public sealed class ClipboardHistoryService : IDisposable
    {
        private const int WM_CLIPBOARDUPDATE = 0x031D;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr hMem);

        private const uint CF_UNICODETEXT = 13;
        private const uint GMEM_MOVEABLE = 0x0002;

        private readonly string _historyFilePath;
        private readonly string _imagesDir;
        private readonly PinyinService _pinyin;
        private readonly object _lock = new object();
        private List<ClipboardRecord> _records = new List<ClipboardRecord>();
        private HwndSource _hwndSource;
        private DateTime _suppressUntilUtc = DateTime.MinValue;
        private int _maxUnpinnedCount = 100;
        private bool _disposed;

        public event Action HistoryChanged;

        public int MaxUnpinnedCount
        {
            get { return _maxUnpinnedCount; }
            set { _maxUnpinnedCount = Math.Max(10, value); }
        }

        public int Count
        {
            get
            {
                lock (_lock) { return _records.Count; }
            }
        }

        public ClipboardHistoryService(PinyinService pinyin)
            : this(
                pinyin,
                Path.Combine(SettingsService.SettingsDirectory, "clipboard_history.json"),
                Path.Combine(SettingsService.SettingsDirectory, "clipboard_images"))
        {
        }

        public ClipboardHistoryService(PinyinService pinyin, string historyFilePath, string imagesDir)
        {
            _pinyin = pinyin;
            _historyFilePath = historyFilePath;
            _imagesDir = imagesDir;
            Load();
        }

        public void StartListening()
        {
            if (_hwndSource != null) return;
            HwndSourceParameters p = new HwndSourceParameters("WinToysClipboardHost");
            p.Width = 0;
            p.Height = 0;
            p.WindowStyle = 0;
            _hwndSource = new HwndSource(p);
            _hwndSource.AddHook(WndProc);
            AddClipboardFormatListener(_hwndSource.Handle);
        }

        public void SuppressNextCapture(int milliseconds)
        {
            _suppressUntilUtc = DateTime.UtcNow.AddMilliseconds(Math.Max(100, milliseconds));
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_CLIPBOARDUPDATE)
            {
                if (DateTime.UtcNow >= _suppressUntilUtc)
                {
                    CaptureCurrentClipboard();
                }
            }
            return IntPtr.Zero;
        }

        public void CaptureCurrentClipboard()
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
                    {
                        string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                        if (!string.IsNullOrEmpty(text) && !string.IsNullOrWhiteSpace(text))
                        {
                            AddOrPromoteText(text);
                        }
                        return;
                    }

                    BitmapSource captured = TryReadClipboardImageSafe();
                    if (captured != null)
                    {
                        AddOrPromoteImage(captured);
                    }
                    return;
                }
                catch
                {
                    Thread.Sleep(25);
                }
            }
        }

        private static BitmapSource TryReadClipboardImageSafe()
        {
            try
            {
                IDataObject dataObj = Clipboard.GetDataObject();
                if (dataObj != null && dataObj.GetDataPresent("PNG", false))
                {
                    object pngData = dataObj.GetData("PNG", false);
                    byte[] rawBytes = null;
                    MemoryStream msData = pngData as MemoryStream;
                    if (msData != null)
                    {
                        rawBytes = msData.ToArray();
                    }
                    else if (pngData is byte[])
                    {
                        rawBytes = (byte[])pngData;
                    }
                    if (rawBytes != null && rawBytes.Length > 0)
                    {
                        BitmapSource fromPng = DecodePngBytes(rawBytes);
                        if (fromPng != null) return NormalizeOpaqueAlphaIfAllZero(fromPng);
                    }
                }
            }
            catch
            {
            }

            try
            {
                if (System.Windows.Forms.Clipboard.ContainsImage())
                {
                    using (System.Drawing.Image gdipImg = System.Windows.Forms.Clipboard.GetImage())
                    {
                        if (gdipImg != null)
                        {
                            using (System.Drawing.Bitmap copyBmp = new System.Drawing.Bitmap(gdipImg))
                            using (MemoryStream ms = new MemoryStream())
                            {
                                copyBmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                                BitmapSource fromGdip = DecodePngBytes(ms.ToArray());
                                if (fromGdip != null) return NormalizeOpaqueAlphaIfAllZero(fromGdip);
                            }
                        }
                    }
                }
            }
            catch
            {
            }

            try
            {
                if (Clipboard.ContainsImage())
                {
                    BitmapSource wpfBmp = Clipboard.GetImage();
                    if (wpfBmp != null)
                    {
                        return NormalizeOpaqueAlphaIfAllZero(wpfBmp);
                    }
                }
            }
            catch
            {
            }

            return null;
        }

        private static BitmapSource DecodePngBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            using (MemoryStream ms = new MemoryStream(bytes))
            {
                BitmapImage img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = ms;
                img.EndInit();
                img.Freeze();
                return img;
            }
        }

        public static BitmapSource NormalizeOpaqueAlphaIfAllZero(BitmapSource source)
        {
            if (source == null) return null;
            try
            {
                BitmapSource src = source;
                if (src.Format == PixelFormats.Bgr32 || src.Format == PixelFormats.Bgr24 || src.Format == PixelFormats.Rgb24)
                {
                    return src;
                }

                BitmapSource bgra = src.Format == PixelFormats.Bgra32
                    ? src
                    : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);

                int width = bgra.PixelWidth;
                int height = bgra.PixelHeight;
                if (width <= 0 || height <= 0) return src;

                int stride = width * 4;
                byte[] pixels = new byte[stride * height];
                bgra.CopyPixels(pixels, stride, 0);

                bool hasNonZeroAlpha = false;
                for (int i = 3; i < pixels.Length; i += 4)
                {
                    if (pixels[i] != 0)
                    {
                        hasNonZeroAlpha = true;
                        break;
                    }
                }

                if (!hasNonZeroAlpha)
                {
                    FormatConvertedBitmap opaque = new FormatConvertedBitmap(bgra, PixelFormats.Bgr32, null, 0);
                    opaque.Freeze();
                    return opaque;
                }
            }
            catch
            {
            }
            return source;
        }

        public ClipboardRecord AddOrPromoteText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string hash = ComputeSha256(Encoding.UTF8.GetBytes(text));
            long nowMs = SettingsService.NowUnixMs();
            bool isUrl = DetectIsUrl(text);
            ClipboardRecord result;

            lock (_lock)
            {
                ClipboardRecord existing = FindByHashLocked(hash, ClipboardItemKind.Text);
                if (existing != null)
                {
                    existing.UpdatedAtMs = nowMs;
                    existing.CreatedAt = DateTime.Now.ToString("MM-dd HH:mm");
                    existing.IsUrl = isUrl;
                    PromoteInOrderLocked(existing);
                    SaveLocked();
                    result = existing;
                }
                else
                {
                    ClipboardRecord rec = new ClipboardRecord
                    {
                        Id = Guid.NewGuid().ToString("N").Substring(0, 12),
                        Kind = ClipboardItemKind.Text,
                        TextContent = text,
                        ContentHash = hash,
                        IsPinned = false,
                        IsUrl = isUrl,
                        CreatedAt = DateTime.Now.ToString("MM-dd HH:mm"),
                        UpdatedAtMs = nowMs
                    };
                    InsertSortedLocked(rec);
                    TrimExcessLocked();
                    SaveLocked();
                    result = rec;
                }
            }

            NotifyChanged();
            return result;
        }

        public ClipboardRecord AddOrPromoteImage(BitmapSource bmp)
        {
            if (bmp == null) return null;

            byte[] pngBytes = null;
            try
            {
                BitmapSource normalized = NormalizeOpaqueAlphaIfAllZero(bmp);
                PngBitmapEncoder encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(normalized));
                using (MemoryStream ms = new MemoryStream())
                {
                    encoder.Save(ms);
                    pngBytes = ms.ToArray();
                }
            }
            catch
            {
                return null;
            }
            if (pngBytes == null || pngBytes.Length == 0) return null;

            string hash = ComputeSha256(pngBytes);
            long nowMs = SettingsService.NowUnixMs();
            ClipboardRecord result;

            lock (_lock)
            {
                ClipboardRecord existing = FindByHashLocked(hash, ClipboardItemKind.Image);
                if (existing != null)
                {
                    existing.UpdatedAtMs = nowMs;
                    existing.CreatedAt = DateTime.Now.ToString("MM-dd HH:mm");
                    if (existing.Thumbnail == null)
                    {
                        existing.Thumbnail = LoadThumbnailFromFile(GetImageFullPath(existing.ImageFileName));
                    }
                    PromoteInOrderLocked(existing);
                    SaveLocked();
                    result = existing;
                }
                else
                {
                    Directory.CreateDirectory(_imagesDir);
                    string id = Guid.NewGuid().ToString("N").Substring(0, 12);
                    string fileName = id + ".png";
                    string fullPath = GetImageFullPath(fileName);
                    File.WriteAllBytes(fullPath, pngBytes);

                    ClipboardRecord rec = new ClipboardRecord
                    {
                        Id = id,
                        Kind = ClipboardItemKind.Image,
                        ImageFileName = fileName,
                        ImageWidth = bmp.PixelWidth,
                        ImageHeight = bmp.PixelHeight,
                        ContentHash = hash,
                        IsPinned = false,
                        IsUrl = false,
                        CreatedAt = DateTime.Now.ToString("MM-dd HH:mm"),
                        UpdatedAtMs = nowMs,
                        Thumbnail = LoadThumbnailFromBytes(pngBytes)
                    };
                    InsertSortedLocked(rec);
                    TrimExcessLocked();
                    SaveLocked();
                    result = rec;
                }
            }

            NotifyChanged();
            return result;
        }

        public bool TogglePin(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            bool changed = false;
            lock (_lock)
            {
                for (int i = 0; i < _records.Count; i++)
                {
                    if (string.Equals(_records[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        _records[i].IsPinned = !_records[i].IsPinned;
                        _records[i].UpdatedAtMs = SettingsService.NowUnixMs();
                        SortRecordsLocked();
                        SaveLocked();
                        changed = true;
                        break;
                    }
                }
            }
            if (changed) NotifyChanged();
            return changed;
        }

        public bool RemoveById(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            bool removed = false;
            lock (_lock)
            {
                for (int i = 0; i < _records.Count; i++)
                {
                    if (string.Equals(_records[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        DeleteImageFileSafe(_records[i].ImageFileName);
                        _records.RemoveAt(i);
                        SaveLocked();
                        removed = true;
                        break;
                    }
                }
            }
            if (removed) NotifyChanged();
            return removed;
        }

        public void ClearUnpinned()
        {
            bool changed = false;
            lock (_lock)
            {
                for (int i = _records.Count - 1; i >= 0; i--)
                {
                    if (!_records[i].IsPinned)
                    {
                        DeleteImageFileSafe(_records[i].ImageFileName);
                        _records.RemoveAt(i);
                        changed = true;
                    }
                }
                if (changed) SaveLocked();
            }
            if (changed) NotifyChanged();
        }

        public List<ClipboardRecord> GetDisplayItems(string filter)
        {
            List<ClipboardRecord> snapshot;
            lock (_lock)
            {
                snapshot = new List<ClipboardRecord>(_records);
            }

            string query = (filter ?? "").Trim();
            List<ClipboardRecord> pinned = new List<ClipboardRecord>();
            List<ClipboardRecord> unpinned = new List<ClipboardRecord>();

            for (int i = 0; i < snapshot.Count; i++)
            {
                ClipboardRecord r = snapshot[i];
                if (!MatchesFilter(r, query)) continue;
                if (r.IsPinned) pinned.Add(r);
                else unpinned.Add(r);
            }

            List<ClipboardRecord> output = new List<ClipboardRecord>(pinned.Count + unpinned.Count);
            for (int i = 0; i < pinned.Count; i++) output.Add(pinned[i]);
            for (int i = 0; i < unpinned.Count; i++) output.Add(unpinned[i]);
            return output;
        }

        public bool WriteRecordToClipboard(ClipboardRecord record)
        {
            if (record == null) return false;
            SuppressNextCapture(600);

            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (record.Kind == ClipboardItemKind.Image)
                    {
                        string path = GetImageFullPath(record.ImageFileName);
                        if (!File.Exists(path)) return false;
                        BitmapImage fullImg = new BitmapImage();
                        fullImg.BeginInit();
                        fullImg.CacheOption = BitmapCacheOption.OnLoad;
                        fullImg.UriSource = new Uri(path, UriKind.Absolute);
                        fullImg.EndInit();
                        fullImg.Freeze();
                        Clipboard.SetImage(NormalizeOpaqueAlphaIfAllZero(fullImg));
                        return true;
                    }
                    else
                    {
                        return WriteUnicodeTextFast(record.TextContent ?? "");
                    }
                }
                catch
                {
                    Thread.Sleep(5);
                }
            }
            return false;
        }

        public bool WriteTextToClipboard(string text, bool suppressCapture)
        {
            if (suppressCapture)
            {
                SuppressNextCapture(600);
            }
            return WriteUnicodeTextFast(text ?? "");
        }

        private static bool WriteUnicodeTextFast(string text)
        {
            if (text == null) text = "";
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (TrySetClipboardTextWin32(text))
                {
                    return true;
                }
                Thread.Sleep(4);
            }
            try
            {
                Clipboard.SetDataObject(text, false);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TrySetClipboardTextWin32(string text)
        {
            IntPtr hGlobal = IntPtr.Zero;
            bool opened = false;
            try
            {
                if (!OpenClipboard(IntPtr.Zero)) return false;
                opened = true;
                EmptyClipboard();

                byte[] bytes = Encoding.Unicode.GetBytes(text + "\0");
                hGlobal = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes.Length);
                if (hGlobal == IntPtr.Zero) return false;

                IntPtr target = GlobalLock(hGlobal);
                if (target == IntPtr.Zero) return false;
                try
                {
                    Marshal.Copy(bytes, 0, target, bytes.Length);
                }
                finally
                {
                    GlobalUnlock(hGlobal);
                }

                if (SetClipboardData(CF_UNICODETEXT, hGlobal) == IntPtr.Zero)
                {
                    return false;
                }

                // Ownership transferred to the system clipboard on success
                hGlobal = IntPtr.Zero;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (opened)
                {
                    try { CloseClipboard(); } catch { }
                }
                if (hGlobal != IntPtr.Zero)
                {
                    try { GlobalFree(hGlobal); } catch { }
                }
            }
        }

        public string GetImageFullPath(string imageFileName)
        {
            if (string.IsNullOrEmpty(imageFileName)) return "";
            return Path.Combine(_imagesDir, imageFileName);
        }

        public static bool DetectIsUrl(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            if (t.IndexOf('\n') >= 0 || t.IndexOf('\r') >= 0 || t.IndexOf(' ') >= 0) return false;
            Uri uri;
            return Uri.TryCreate(t, UriKind.Absolute, out uri) &&
                   (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }

        private bool MatchesFilter(ClipboardRecord r, string query)
        {
            if (string.IsNullOrEmpty(query)) return true;
            if (r.Kind == ClipboardItemKind.Image)
            {
                string imgDesc = string.Format("图片 png image screenshot jietu {0}x{1}", r.ImageWidth, r.ImageHeight);
                return imgDesc.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            string txt = r.TextContent ?? "";
            if (txt.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (_pinyin != null && txt.Length <= 120)
            {
                List<string[]> units = _pinyin.ExtractUnits(txt);
                string eng = PinyinService.ExtractEnglishInitials(txt);
                if (_pinyin.ComputeTextMatchScore(txt, null, eng, query, units) > 0) return true;
            }
            return false;
        }

        private void Load()
        {
            lock (_lock)
            {
                _records = new List<ClipboardRecord>();
                try
                {
                    if (!File.Exists(_historyFilePath)) return;
                    string json = File.ReadAllText(_historyFilePath, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 16 * 1024 * 1024;
                    List<ClipboardRecord> loaded = ser.Deserialize<List<ClipboardRecord>>(json);
                    if (loaded != null)
                    {
                        for (int i = 0; i < loaded.Count; i++)
                        {
                            ClipboardRecord rec = loaded[i];
                            if (rec == null) continue;
                            if (rec.Kind == ClipboardItemKind.Image)
                            {
                                string path = GetImageFullPath(rec.ImageFileName);
                                if (!File.Exists(path)) continue;
                                rec.Thumbnail = LoadThumbnailFromFile(path);
                            }
                            else if (string.IsNullOrWhiteSpace(rec.TextContent))
                            {
                                continue;
                            }
                            else
                            {
                                rec.IsUrl = DetectIsUrl(rec.TextContent);
                            }
                            _records.Add(rec);
                        }
                        SortRecordsLocked();
                    }
                }
                catch
                {
                }
            }
        }

        private void SaveLocked()
        {
            try
            {
                string dir = Path.GetDirectoryName(_historyFilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                string json = ser.Serialize(_records);
                File.WriteAllText(_historyFilePath, json, Encoding.UTF8);
            }
            catch
            {
            }
        }

        private ClipboardRecord FindByHashLocked(string hash, ClipboardItemKind kind)
        {
            for (int i = 0; i < _records.Count; i++)
            {
                if (_records[i].Kind == kind && string.Equals(_records[i].ContentHash, hash, StringComparison.Ordinal))
                {
                    return _records[i];
                }
            }
            return null;
        }

        private void PromoteInOrderLocked(ClipboardRecord existing)
        {
            _records.Remove(existing);
            InsertSortedLocked(existing);
        }

        private void InsertSortedLocked(ClipboardRecord rec)
        {
            _records.Insert(0, rec);
            SortRecordsLocked();
        }

        private void SortRecordsLocked()
        {
            _records.Sort(delegate(ClipboardRecord a, ClipboardRecord b)
            {
                if (a.IsPinned != b.IsPinned) return b.IsPinned.CompareTo(a.IsPinned);
                return b.UpdatedAtMs.CompareTo(a.UpdatedAtMs);
            });
        }

        private void TrimExcessLocked()
        {
            int unpinnedSeen = 0;
            for (int i = 0; i < _records.Count; i++)
            {
                if (!_records[i].IsPinned)
                {
                    unpinnedSeen++;
                    if (unpinnedSeen > _maxUnpinnedCount)
                    {
                        for (int j = _records.Count - 1; j >= i; j--)
                        {
                            if (!_records[j].IsPinned)
                            {
                                DeleteImageFileSafe(_records[j].ImageFileName);
                                _records.RemoveAt(j);
                            }
                        }
                        break;
                    }
                }
            }
        }

        private void DeleteImageFileSafe(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return;
            try
            {
                string path = GetImageFullPath(fileName);
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
            }
        }

        private static ImageSource LoadThumbnailFromFile(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                BitmapImage img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.DecodePixelHeight = 56;
                img.UriSource = new Uri(path, UriKind.Absolute);
                img.EndInit();
                img.Freeze();
                return NormalizeOpaqueAlphaIfAllZero(img);
            }
            catch
            {
                return null;
            }
        }

        private static ImageSource LoadThumbnailFromBytes(byte[] pngBytes)
        {
            try
            {
                using (MemoryStream ms = new MemoryStream(pngBytes))
                {
                    BitmapImage img = new BitmapImage();
                    img.BeginInit();
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.DecodePixelHeight = 56;
                    img.StreamSource = ms;
                    img.EndInit();
                    img.Freeze();
                    return NormalizeOpaqueAlphaIfAllZero(img);
                }
            }
            catch
            {
                return null;
            }
        }

        private static string ComputeSha256(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private void NotifyChanged()
        {
            Action h = HistoryChanged;
            if (h != null) h();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_hwndSource != null)
            {
                try { RemoveClipboardFormatListener(_hwndSource.Handle); } catch { }
                _hwndSource.RemoveHook(WndProc);
                _hwndSource.Dispose();
                _hwndSource = null;
            }
        }
    }
}
