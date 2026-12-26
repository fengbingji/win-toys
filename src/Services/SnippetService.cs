using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using WinToys.Models;

namespace WinToys.Services
{
    public class SnippetItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Note { get; set; }
        public string Content { get; set; }
        public string CreatedAt { get; set; }
        public long UpdatedAtMs { get; set; }

        public SnippetItem()
        {
            Id = "";
            Title = "";
            Note = "";
            Content = "";
            CreatedAt = "";
        }
    }

    public sealed class SnippetService
    {
        private readonly string _filePath;
        private readonly PinyinService _pinyin;
        private readonly object _lock = new object();
        private List<SnippetItem> _items = new List<SnippetItem>();

        public event Action SnippetsChanged;

        public SnippetService(PinyinService pinyin)
            : this(pinyin, Path.Combine(SettingsService.SettingsDirectory, "snippets.json"))
        {
        }

        public SnippetService(PinyinService pinyin, string filePath)
        {
            _pinyin = pinyin;
            _filePath = filePath;
            Load();
        }

        public int Count
        {
            get
            {
                lock (_lock) { return _items.Count; }
            }
        }

        public List<SnippetItem> GetAll(string filter)
        {
            List<SnippetItem> snapshot;
            lock (_lock)
            {
                snapshot = new List<SnippetItem>(_items);
            }

            string q = (filter ?? "").Trim();
            if (q.Length == 0) return snapshot;

            List<SnippetItem> filtered = new List<SnippetItem>();
            for (int i = 0; i < snapshot.Count; i++)
            {
                SnippetItem item = snapshot[i];
                if (Matches(item, q)) filtered.Add(item);
            }
            return filtered;
        }

        public SnippetItem Add(string title, string content)
        {
            return Add(title, content, "");
        }

        public SnippetItem Add(string title, string content, string note)
        {
            if (string.IsNullOrWhiteSpace(content)) return null;
            string cleanTitle = string.IsNullOrWhiteSpace(title) ? BuildAutoTitle(content) : title.Trim();
            string cleanNote = note == null ? "" : note.Trim();

            SnippetItem item = new SnippetItem
            {
                Id = Guid.NewGuid().ToString("N").Substring(0, 12),
                Title = cleanTitle,
                Note = cleanNote,
                Content = content,
                CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                UpdatedAtMs = SettingsService.NowUnixMs()
            };

            lock (_lock)
            {
                _items.Insert(0, item);
                SaveLocked();
            }

            NotifyChanged();
            return item;
        }

        public SnippetItem AddFromClipboardText(string content)
        {
            if (string.IsNullOrWhiteSpace(content)) return null;

            lock (_lock)
            {
                // Avoid duplicate snippet with identical content; return existing if found
                for (int i = 0; i < _items.Count; i++)
                {
                    if (string.Equals(_items[i].Content, content, StringComparison.Ordinal))
                    {
                        return _items[i];
                    }
                }
            }

            return Add(BuildAutoTitle(content), content);
        }

        public bool Update(string id, string title, string content)
        {
            return Update(id, title, content, null);
        }

        public bool Update(string id, string title, string content, string note)
        {
            if (string.IsNullOrEmpty(id) || string.IsNullOrWhiteSpace(content)) return false;
            bool updated = false;
            lock (_lock)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (string.Equals(_items[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        _items[i].Title = string.IsNullOrWhiteSpace(title) ? BuildAutoTitle(content) : title.Trim();
                        if (note != null) _items[i].Note = note.Trim();
                        _items[i].Content = content;
                        _items[i].UpdatedAtMs = SettingsService.NowUnixMs();
                        SaveLocked();
                        updated = true;
                        break;
                    }
                }
            }
            if (updated) NotifyChanged();
            return updated;
        }

        public bool Delete(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            bool removed = false;
            lock (_lock)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (string.Equals(_items[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        _items.RemoveAt(i);
                        SaveLocked();
                        removed = true;
                        break;
                    }
                }
            }
            if (removed) NotifyChanged();
            return removed;
        }

        public bool MoveUp(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            bool moved = false;
            lock (_lock)
            {
                for (int i = 1; i < _items.Count; i++)
                {
                    if (string.Equals(_items[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        SnippetItem tmp = _items[i - 1];
                        _items[i - 1] = _items[i];
                        _items[i] = tmp;
                        SaveLocked();
                        moved = true;
                        break;
                    }
                }
            }
            if (moved) NotifyChanged();
            return moved;
        }

        public bool MoveDown(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            bool moved = false;
            lock (_lock)
            {
                for (int i = 0; i < _items.Count - 1; i++)
                {
                    if (string.Equals(_items[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        SnippetItem tmp = _items[i + 1];
                        _items[i + 1] = _items[i];
                        _items[i] = tmp;
                        SaveLocked();
                        moved = true;
                        break;
                    }
                }
            }
            if (moved) NotifyChanged();
            return moved;
        }

        public bool MoveToTop(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            bool moved = false;
            lock (_lock)
            {
                for (int i = 1; i < _items.Count; i++)
                {
                    if (string.Equals(_items[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        SnippetItem target = _items[i];
                        _items.RemoveAt(i);
                        _items.Insert(0, target);
                        SaveLocked();
                        moved = true;
                        break;
                    }
                }
            }
            if (moved) NotifyChanged();
            return moved;
        }

        public static string BuildAutoTitle(string content)
        {
            if (string.IsNullOrWhiteSpace(content)) return "常用语";
            string[] lines = content.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length > 0)
                {
                    return line.Length > 24 ? (line.Substring(0, 24) + "...") : line;
                }
            }
            return "常用语";
        }

        private bool Matches(SnippetItem item, string query)
        {
            string title = item.Title ?? "";
            string note = item.Note ?? "";
            string content = item.Content ?? "";
            if (title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (note.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (content.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (_pinyin != null)
            {
                if (title.Length > 0 && MatchesPinyinField(title, query)) return true;
                if (note.Length > 0 && MatchesPinyinField(note, query)) return true;
            }
            return false;
        }

        private bool MatchesPinyinField(string text, string query)
        {
            List<string[]> units = _pinyin.ExtractUnits(text);
            string eng = PinyinService.ExtractEnglishInitials(text);
            return _pinyin.ComputeTextMatchScore(text, null, eng, query, units) > 0;
        }

        private void Load()
        {
            lock (_lock)
            {
                _items = new List<SnippetItem>();
                try
                {
                    if (!File.Exists(_filePath)) return;
                    string json = File.ReadAllText(_filePath, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 16 * 1024 * 1024;
                    List<SnippetItem> loaded = ser.Deserialize<List<SnippetItem>>(json);
                    if (loaded != null)
                    {
                        for (int i = 0; i < loaded.Count; i++)
                        {
                            SnippetItem s = loaded[i];
                            if (s != null && !string.IsNullOrWhiteSpace(s.Content))
                            {
                                if (string.IsNullOrEmpty(s.Id)) s.Id = Guid.NewGuid().ToString("N").Substring(0, 12);
                                if (string.IsNullOrEmpty(s.Title)) s.Title = BuildAutoTitle(s.Content);
                                if (s.Note == null) s.Note = "";
                                _items.Add(s);
                            }
                        }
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
                string dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                string json = ser.Serialize(_items);
                File.WriteAllText(_filePath, json, Encoding.UTF8);
            }
            catch
            {
            }
        }

        private void NotifyChanged()
        {
            Action h = SnippetsChanged;
            if (h != null) h();
        }
    }
}
