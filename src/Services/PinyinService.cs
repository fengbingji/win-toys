using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using WinToys.Models;

namespace WinToys.Services
{
    public sealed class PinyinService
    {
        private readonly Dictionary<char, string[]> _pinyinMap = new Dictionary<char, string[]>();

        public PinyinService()
        {
            LoadDictionary();
        }

        private void LoadDictionary()
        {
            Stream stream = null;
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string[] names = asm.GetManifestResourceNames();
                for (int i = 0; i < names.Length; i++)
                {
                    if (names[i].EndsWith("pinyin.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        stream = asm.GetManifestResourceStream(names[i]);
                        break;
                    }
                }

                if (stream == null)
                {
                    string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                    string candidate = Path.Combine(baseDir, "Resources", "pinyin.txt");
                    if (!File.Exists(candidate))
                    {
                        candidate = Path.Combine(baseDir, "pinyin.txt");
                    }
                    if (File.Exists(candidate))
                    {
                        stream = File.OpenRead(candidate);
                    }
                }

                if (stream == null) return;

                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        int colon = line.IndexOf(':');
                        if (colon <= 0) continue;
                        int codePoint;
                        if (!int.TryParse(line.Substring(0, colon), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out codePoint))
                        {
                            continue;
                        }
                        char ch = (char)codePoint;
                        string rawVals = line.Substring(colon + 1).Trim();
                        if (rawVals.Length == 0) continue;

                        string[] parts = rawVals.Split(',');
                        List<string> expanded = new List<string>(parts.Length);
                        for (int p = 0; p < parts.Length; p++)
                        {
                            string py = parts[p].Trim().ToLowerInvariant();
                            if (py.Length == 0) continue;
                            if (!expanded.Contains(py)) expanded.Add(py);
                            // Support typing 'u' in place of 'v' (e.g. lv/lu, nv/nu, lve/lue)
                            if (py.IndexOf('v') >= 0)
                            {
                                string uAlias = py.Replace('v', 'u');
                                if (!expanded.Contains(uAlias)) expanded.Add(uAlias);
                            }
                        }
                        if (expanded.Count > 0)
                        {
                            _pinyinMap[ch] = expanded.ToArray();
                        }
                    }
                }
            }
            catch
            {
                // Keep empty or partial dictionary if loading fails
            }
            finally
            {
                if (stream != null) stream.Dispose();
            }
        }

        public int DictionarySize { get { return _pinyinMap.Count; } }

        public List<string[]> ExtractUnits(string text)
        {
            List<string[]> units = new List<string[]>();
            if (string.IsNullOrEmpty(text)) return units;

            int i = 0;
            while (i < text.Length)
            {
                char ch = text[i];
                string[] pys;
                if (_pinyinMap.TryGetValue(ch, out pys))
                {
                    units.Add(pys);
                    i++;
                    continue;
                }

                if (char.IsLetterOrDigit(ch) && ch < 128)
                {
                    int start = i;
                    i++;
                    // Split ASCII into CamelCase / digit-boundary words for better acronym & word matching
                    while (i < text.Length && text[i] < 128 && char.IsLetterOrDigit(text[i]))
                    {
                        bool prevLower = char.IsLower(text[i - 1]);
                        bool curUpper = char.IsUpper(text[i]);
                        if (prevLower && curUpper) break;
                        i++;
                    }
                    string token = text.Substring(start, i - start).ToLowerInvariant();
                    units.Add(new string[] { token });
                    continue;
                }

                i++;
            }

            return units;
        }

        public static string ExtractEnglishInitials(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            StringBuilder sb = new StringBuilder();
            bool atWordStart = true;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c < 128 && char.IsLetterOrDigit(c))
                {
                    if (atWordStart || (i > 0 && char.IsLower(text[i - 1]) && char.IsUpper(c)))
                    {
                        sb.Append(char.ToLowerInvariant(c));
                    }
                    atWordStart = false;
                }
                else
                {
                    atWordStart = true;
                }
            }
            return sb.ToString();
        }

        public int ComputeMatchScore(AppEntry app, string rawQuery, List<string[]> cachedUnits)
        {
            if (app == null) return 0;
            int best = ComputeTextMatchScore(app.Name, app.TargetExeName, app.EnglishInitials, rawQuery, cachedUnits);
            if (best > 0 && !app.IsUwp)
            {
                best += 5;
            }
            return best;
        }

        public int ComputeTextMatchScore(
            string nameValue,
            string targetExeName,
            string englishInitials,
            string rawQuery,
            List<string[]> cachedUnits)
        {
            if (string.IsNullOrWhiteSpace(rawQuery)) return 0;

            string query = rawQuery.Trim();
            string lowerQuery = query.ToLowerInvariant();
            string compactQuery = RemoveSeparators(lowerQuery);
            if (compactQuery.Length == 0) compactQuery = lowerQuery;

            string name = nameValue ?? "";
            string lowerName = name.ToLowerInvariant();
            string compactName = RemoveSeparators(lowerName);
            string exeName = (targetExeName ?? "").ToLowerInvariant();

            int best = 0;

            // 1. Direct name / target exe match
            if (lowerName == lowerQuery) best = Math.Max(best, 1000);
            else if (lowerName.StartsWith(lowerQuery, StringComparison.Ordinal)) best = Math.Max(best, 960);
            else if (compactName.StartsWith(compactQuery, StringComparison.Ordinal)) best = Math.Max(best, 940);
            else
            {
                int idx = lowerName.IndexOf(lowerQuery, StringComparison.Ordinal);
                if (idx >= 0)
                {
                    best = Math.Max(best, 900 - Math.Min(idx * 2, 80));
                }
                else
                {
                    int cidx = compactName.IndexOf(compactQuery, StringComparison.Ordinal);
                    if (cidx >= 0)
                    {
                        best = Math.Max(best, 880 - Math.Min(cidx * 2, 80));
                    }
                }
            }

            if (exeName.Length > 0)
            {
                if (exeName == compactQuery) best = Math.Max(best, 930);
                else if (exeName.StartsWith(compactQuery, StringComparison.Ordinal)) best = Math.Max(best, 890);
                else
                {
                    int eidx = exeName.IndexOf(compactQuery, StringComparison.Ordinal);
                    if (eidx >= 0) best = Math.Max(best, 830 - Math.Min(eidx * 2, 60));
                }
            }

            // 2. English initials (e.g. vsc -> Visual Studio Code)
            if (!string.IsNullOrEmpty(englishInitials) && IsAsciiAlnum(compactQuery))
            {
                if (englishInitials == compactQuery) best = Math.Max(best, 895);
                else if (englishInitials.StartsWith(compactQuery, StringComparison.Ordinal)) best = Math.Max(best, 860);
                else if (englishInitials.IndexOf(compactQuery, StringComparison.Ordinal) >= 0) best = Math.Max(best, 780);
            }

            // 3. Pinyin full & initials match (polyphone-aware)
            if (IsAsciiAlnum(compactQuery) && cachedUnits != null && cachedUnits.Count > 0)
            {
                int pinyinScore = MatchUnits(cachedUnits, compactQuery);
                if (pinyinScore > best) best = pinyinScore;
            }

            // 4. Fuzzy subsequence fallback
            if (best == 0 && compactQuery.Length >= 2)
            {
                if (IsSubsequence(compactQuery, compactName))
                {
                    best = 520;
                }
                else if (exeName.Length > 0 && IsSubsequence(compactQuery, exeName))
                {
                    best = 480;
                }
            }

            return best;
        }

        private int MatchUnits(List<string[]> units, string query)
        {
            int best = 0;

            // Check full-pinyin / syllable-chain match starting at any unit index
            for (int start = 0; start < units.Count; start++)
            {
                if (MatchFullFrom(units, start, query, 0))
                {
                    int score = (start == 0) ? 920 : (840 - Math.Min(start * 8, 80));
                    if (score > best) best = score;
                    break;
                }
            }

            // Check initials (Jianpin) match starting at any unit index
            for (int start = 0; start < units.Count; start++)
            {
                if (MatchInitialsFrom(units, start, query, 0))
                {
                    int score = (start == 0) ? 885 : (790 - Math.Min(start * 8, 80));
                    if (score > best) best = score;
                    break;
                }
            }

            // Also allow mixed Jianpin + Quanpin? e.g. 'wx' covered above, 'jyz' covered above,
            // 'weix' covered by MatchFullFrom (prefix of last syllable!)
            return best;
        }

        private bool MatchFullFrom(List<string[]> units, int unitIdx, string query, int qPos)
        {
            if (qPos >= query.Length) return true;
            if (unitIdx >= units.Count) return false;

            string[] options = units[unitIdx];
            int remaining = query.Length - qPos;

            for (int i = 0; i < options.Length; i++)
            {
                string opt = options[i];
                if (opt.Length == 0) continue;

                if (remaining <= opt.Length)
                {
                    // Last part of query can be a prefix of this syllable/word
                    if (opt.StartsWith(query.Substring(qPos), StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
                else
                {
                    // Query continues past this unit: unit must match completely at qPos
                    if (string.Compare(query, qPos, opt, 0, opt.Length, StringComparison.Ordinal) == 0)
                    {
                        if (MatchFullFrom(units, unitIdx + 1, query, qPos + opt.Length))
                        {
                            return true;
                        }
                    }
                }

                // Also allow matching just the initial character of this unit if query continues
                // (e.g., "wy云" or "wyyinyue" mixed initials+pinyin)
                if (remaining > 1 && query[qPos] == opt[0])
                {
                    if (MatchFullFrom(units, unitIdx + 1, query, qPos + 1))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private bool MatchInitialsFrom(List<string[]> units, int unitIdx, string query, int qPos)
        {
            if (qPos >= query.Length) return true;
            if (unitIdx >= units.Count) return false;

            char qc = query[qPos];
            string[] options = units[unitIdx];
            for (int i = 0; i < options.Length; i++)
            {
                string opt = options[i];
                if (opt.Length > 0 && opt[0] == qc)
                {
                    if (MatchInitialsFrom(units, unitIdx + 1, query, qPos + 1))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static string RemoveSeparators(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c) || c >= 0x4E00)
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static bool IsAsciiAlnum(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))) return false;
            }
            return s.Length > 0;
        }

        private static bool IsSubsequence(string needle, string haystack)
        {
            if (needle.Length == 0 || haystack.Length < needle.Length) return false;
            int ni = 0;
            for (int hi = 0; hi < haystack.Length && ni < needle.Length; hi++)
            {
                if (haystack[hi] == needle[ni]) ni++;
            }
            return ni == needle.Length;
        }
    }
}
