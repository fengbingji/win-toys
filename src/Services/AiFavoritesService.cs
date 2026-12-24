using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using WinToys.Models;

namespace WinToys.Services
{
    public class AiFavoriteItem
    {
        public string Id { get; set; }
        public string Question { get; set; }
        public string AnswerMarkdown { get; set; }
        public string ProviderLabel { get; set; }
        public string ModelUsed { get; set; }
        public string CreatedAt { get; set; }

        public AiFavoriteItem()
        {
            Id = "";
            Question = "";
            AnswerMarkdown = "";
            ProviderLabel = "";
            ModelUsed = "";
            CreatedAt = "";
        }
    }

    public sealed class AiFavoritesService
    {
        private readonly string _filePath;
        private readonly PinyinService _pinyin;
        private readonly object _lock = new object();
        private List<AiFavoriteItem> _items = new List<AiFavoriteItem>();

        public AiFavoritesService(PinyinService pinyin)
            : this(pinyin, Path.Combine(SettingsService.SettingsDirectory, "ai_favorites.json"))
        {
        }

        public AiFavoritesService(PinyinService pinyin, string filePath)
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

        public static bool TryParseFavoritesInput(string rawInput, out string query)
        {
            query = null;
            if (string.IsNullOrEmpty(rawInput)) return false;
            string trimmed = rawInput.TrimStart();
            if (trimmed.StartsWith("??", StringComparison.Ordinal) ||
                trimmed.StartsWith("？？", StringComparison.Ordinal) ||
                trimmed.StartsWith("?？", StringComparison.Ordinal) ||
                trimmed.StartsWith("？?", StringComparison.Ordinal))
            {
                query = trimmed.Substring(2).Trim();
                return true;
            }
            return false;
        }

        public void Load()
        {
            lock (_lock)
            {
                _items = new List<AiFavoriteItem>();
                try
                {
                    if (!File.Exists(_filePath)) return;
                    string json = File.ReadAllText(_filePath, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 16 * 1024 * 1024;
                    List<AiFavoriteItem> loaded = ser.Deserialize<List<AiFavoriteItem>>(json);
                    if (loaded != null)
                    {
                        for (int i = 0; i < loaded.Count; i++)
                        {
                            AiFavoriteItem item = loaded[i];
                            if (item != null && !string.IsNullOrWhiteSpace(item.Question) && !string.IsNullOrWhiteSpace(item.AnswerMarkdown))
                            {
                                if (string.IsNullOrEmpty(item.Id))
                                {
                                    item.Id = Guid.NewGuid().ToString("N").Substring(0, 10);
                                }
                                _items.Add(item);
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

        public List<AiFavoriteItem> GetAll()
        {
            lock (_lock)
            {
                return new List<AiFavoriteItem>(_items);
            }
        }

        public AiFavoriteItem FindExact(string question, string answerMarkdown)
        {
            if (string.IsNullOrWhiteSpace(question) || string.IsNullOrWhiteSpace(answerMarkdown)) return null;
            string q = question.Trim();
            string a = answerMarkdown.Trim();
            lock (_lock)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (string.Equals((_items[i].Question ?? "").Trim(), q, StringComparison.Ordinal) &&
                        string.Equals((_items[i].AnswerMarkdown ?? "").Trim(), a, StringComparison.Ordinal))
                    {
                        return _items[i];
                    }
                }
            }
            return null;
        }

        public bool IsFavorited(string question, string answerMarkdown)
        {
            return FindExact(question, answerMarkdown) != null;
        }

        public AiFavoriteItem ToggleFavorite(
            string question,
            string answerMarkdown,
            string providerLabel,
            string modelUsed,
            out bool isNowFavorited)
        {
            isNowFavorited = false;
            if (string.IsNullOrWhiteSpace(question) || string.IsNullOrWhiteSpace(answerMarkdown)) return null;

            string q = question.Trim();
            string a = answerMarkdown.Trim();

            lock (_lock)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (string.Equals((_items[i].Question ?? "").Trim(), q, StringComparison.Ordinal) &&
                        string.Equals((_items[i].AnswerMarkdown ?? "").Trim(), a, StringComparison.Ordinal))
                    {
                        _items.RemoveAt(i);
                        SaveLocked();
                        isNowFavorited = false;
                        return null;
                    }
                }

                AiFavoriteItem added = new AiFavoriteItem
                {
                    Id = Guid.NewGuid().ToString("N").Substring(0, 10),
                    Question = q,
                    AnswerMarkdown = a,
                    ProviderLabel = providerLabel ?? "AI",
                    ModelUsed = modelUsed ?? "",
                    CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
                };
                _items.Insert(0, added);
                SaveLocked();
                isNowFavorited = true;
                return added;
            }
        }

        public bool RemoveById(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            lock (_lock)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (string.Equals(_items[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        _items.RemoveAt(i);
                        SaveLocked();
                        return true;
                    }
                }
            }
            return false;
        }

        public List<AiFavoriteItem> Search(string rawQuery, int maxResults)
        {
            List<AiFavoriteItem> snapshot;
            lock (_lock)
            {
                snapshot = new List<AiFavoriteItem>(_items);
            }

            string query = (rawQuery ?? "").Trim();
            if (query.Length == 0)
            {
                if (snapshot.Count > maxResults) return snapshot.GetRange(0, maxResults);
                return snapshot;
            }

            List<KeyValuePair<int, AiFavoriteItem>> scored = new List<KeyValuePair<int, AiFavoriteItem>>();
            for (int i = 0; i < snapshot.Count; i++)
            {
                AiFavoriteItem fav = snapshot[i];
                int score = 0;

                if (_pinyin != null)
                {
                    List<string[]> units = _pinyin.ExtractUnits(fav.Question);
                    string engInit = PinyinService.ExtractEnglishInitials(fav.Question);
                    score = _pinyin.ComputeTextMatchScore(fav.Question, null, engInit, query, units);
                }
                else if (fav.Question.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    score = 900;
                }

                if (score == 0 && !string.IsNullOrEmpty(fav.AnswerMarkdown))
                {
                    if (fav.AnswerMarkdown.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        score = 620;
                    }
                }

                if (score > 0)
                {
                    scored.Add(new KeyValuePair<int, AiFavoriteItem>(score, fav));
                }
            }

            scored.Sort(delegate(KeyValuePair<int, AiFavoriteItem> a, KeyValuePair<int, AiFavoriteItem> b)
            {
                return b.Key.CompareTo(a.Key);
            });

            List<AiFavoriteItem> results = new List<AiFavoriteItem>();
            int count = Math.Min(maxResults, scored.Count);
            for (int i = 0; i < count; i++)
            {
                results.Add(scored[i].Value);
            }
            return results;
        }

        public static string BuildAnswerPreview(string markdown)
        {
            if (string.IsNullOrWhiteSpace(markdown)) return "";
            string collapsed = markdown.Replace("\r", " ").Replace("\n", " ").Replace("#", "").Replace("`", "").Trim();
            while (collapsed.Contains("  "))
            {
                collapsed = collapsed.Replace("  ", " ");
            }
            return collapsed.Length > 70 ? (collapsed.Substring(0, 70) + "...") : collapsed;
        }
    }
}
