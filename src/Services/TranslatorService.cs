using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using WinToys.Models;

namespace WinToys.Services
{
    public enum TranslateDirection
    {
        None,
        ToEnglish,
        ToChinese
    }

    public class TranslateQuery
    {
        public TranslateDirection Direction { get; set; }
        public string Text { get; set; }
    }

    public class TranslationCandidate
    {
        public string Text { get; set; }
        public string Detail { get; set; }
    }

    public class TranslationResponse
    {
        public string SourceText { get; set; }
        public TranslateDirection Direction { get; set; }
        public string DetectedLanguage { get; set; }
        public string ProviderName { get; set; }
        public List<TranslationCandidate> Candidates { get; set; }
        public string ErrorMessage { get; set; }

        public TranslationResponse()
        {
            Candidates = new List<TranslationCandidate>();
        }
    }

    public sealed class TranslatorService : IDisposable
    {
        private readonly HttpClient _http;
        private readonly Dictionary<string, TranslationResponse> _cache = new Dictionary<string, TranslationResponse>();
        private readonly object _cacheLock = new object();

        public TranslatorService()
        {
            // Ensure TLS 1.2 is enabled on .NET Framework 4.x
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
            }

            _http = new HttpClient();
            _http.Timeout = TimeSpan.FromSeconds(8);
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) WinToys/1.0");
        }

        public static TranslateQuery ParseInput(string rawInput)
        {
            if (string.IsNullOrEmpty(rawInput)) return null;
            string trimmed = rawInput.TrimStart();
            if (trimmed.StartsWith("||", StringComparison.Ordinal) || trimmed.StartsWith("｜｜", StringComparison.Ordinal))
            {
                string text = trimmed.Substring(2).Trim();
                return new TranslateQuery { Direction = TranslateDirection.ToChinese, Text = text };
            }
            if (trimmed.StartsWith("|", StringComparison.Ordinal) || trimmed.StartsWith("｜", StringComparison.Ordinal))
            {
                string text = trimmed.Substring(1).Trim();
                return new TranslateQuery { Direction = TranslateDirection.ToEnglish, Text = text };
            }
            return null;
        }

        public async Task<TranslationResponse> TranslateAsync(
            TranslateQuery query,
            AppSettings settings,
            CancellationToken ct)
        {
            if (query == null || query.Direction == TranslateDirection.None || string.IsNullOrWhiteSpace(query.Text))
            {
                return new TranslationResponse();
            }

            string provider = (settings != null && !string.IsNullOrEmpty(settings.TranslateProvider))
                ? settings.TranslateProvider.ToLowerInvariant()
                : "auto";

            string cacheKey = provider + "|" + query.Direction.ToString() + "|" + query.Text;
            lock (_cacheLock)
            {
                TranslationResponse cached;
                if (_cache.TryGetValue(cacheKey, out cached))
                {
                    return cached;
                }
            }

            TranslationResponse response = null;

            if (provider == "custom" && settings != null && !string.IsNullOrWhiteSpace(settings.CustomApiUrl))
            {
                response = await TranslateWithCustomOpenAiAsync(query, settings, ct).ConfigureAwait(false);
            }
            else if (provider == "google")
            {
                response = await TranslateWithGoogleAsync(query, ct).ConfigureAwait(false);
            }
            else if (provider == "mymemory")
            {
                response = await TranslateWithMyMemoryAsync(query, ct).ConfigureAwait(false);
            }
            else
            {
                // Auto mode: MyMemory -> Google -> Youdao
                response = await TranslateWithMyMemoryAsync(query, ct).ConfigureAwait(false);
                if (response == null || response.Candidates.Count == 0)
                {
                    TranslationResponse gResp = await TranslateWithGoogleAsync(query, ct).ConfigureAwait(false);
                    if (gResp != null && gResp.Candidates.Count > 0)
                    {
                        response = gResp;
                    }
                    else
                    {
                        TranslationResponse yResp = await TranslateWithYoudaoAsync(query, ct).ConfigureAwait(false);
                        if (yResp != null && yResp.Candidates.Count > 0)
                        {
                            response = yResp;
                        }
                    }
                }
            }

            if (response == null)
            {
                response = new TranslationResponse
                {
                    SourceText = query.Text,
                    Direction = query.Direction,
                    ErrorMessage = "翻译请求失败，请检查网络连接"
                };
            }

            if (response.Candidates.Count > 0)
            {
                lock (_cacheLock)
                {
                    if (_cache.Count > 200) _cache.Clear();
                    _cache[cacheKey] = response;
                }
            }

            return response;
        }

        private async Task<TranslationResponse> TranslateWithMyMemoryAsync(TranslateQuery query, CancellationToken ct)
        {
            TranslationResponse result = new TranslationResponse
            {
                SourceText = query.Text,
                Direction = query.Direction,
                ProviderName = "MyMemory"
            };

            try
            {
                string langPair;
                if (query.Direction == TranslateDirection.ToEnglish)
                {
                    langPair = "zh-CN|en";
                }
                else
                {
                    langPair = IsLikelyAsciiEnglish(query.Text) ? "en|zh-CN" : "Autodetect|zh-CN";
                }
                string url = "https://api.mymemory.translated.net/get?q=" +
                             Uri.EscapeDataString(query.Text) +
                             "&langpair=" + Uri.EscapeDataString(langPair);

                HttpResponseMessage httpResp = await _http.GetAsync(url, ct).ConfigureAwait(false);
                if (!httpResp.IsSuccessStatusCode)
                {
                    result.ErrorMessage = "HTTP " + (int)httpResp.StatusCode;
                    return result;
                }

                string json = await httpResp.Content.ReadAsStringAsync().ConfigureAwait(false);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> root = ser.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return result;

                Dictionary<string, object> respData = root.ContainsKey("responseData")
                    ? root["responseData"] as Dictionary<string, object>
                    : null;

                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                if (respData != null)
                {
                    string mainText = GetString(respData, "translatedText");
                    string detected = GetString(respData, "detectedLanguage");
                    result.DetectedLanguage = detected;

                    if (!string.IsNullOrWhiteSpace(mainText) && !IsMyMemoryWarning(mainText))
                    {
                        mainText = WebUtility.HtmlDecode(mainText).Trim();
                        if (seen.Add(mainText))
                        {
                            string detail = (query.Direction == TranslateDirection.ToEnglish)
                                ? "中 → 英 · 回车或点击复制"
                                : FormatForeignToZhDetail(detected);
                            result.Candidates.Add(new TranslationCandidate { Text = mainText, Detail = detail });
                        }
                    }
                }

                object matchesObj;
                if (root.TryGetValue("matches", out matchesObj) && matchesObj is object[])
                {
                    object[] matches = (object[])matchesObj;
                    for (int i = 0; i < matches.Length && result.Candidates.Count < 4; i++)
                    {
                        Dictionary<string, object> m = matches[i] as Dictionary<string, object>;
                        if (m == null) continue;
                        string trans = GetString(m, "translation");
                        if (string.IsNullOrWhiteSpace(trans) || IsMyMemoryWarning(trans)) continue;
                        trans = WebUtility.HtmlDecode(trans).Trim();
                        if (seen.Add(trans))
                        {
                            result.Candidates.Add(new TranslationCandidate
                            {
                                Text = trans,
                                Detail = "备选译文 · 回车或点击复制"
                            });
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
            }

            return result;
        }

        private async Task<TranslationResponse> TranslateWithGoogleAsync(TranslateQuery query, CancellationToken ct)
        {
            TranslationResponse result = new TranslationResponse
            {
                SourceText = query.Text,
                Direction = query.Direction,
                ProviderName = "Google"
            };

            try
            {
                string sl = (query.Direction == TranslateDirection.ToEnglish) ? "zh-CN" : "auto";
                string tl = (query.Direction == TranslateDirection.ToEnglish) ? "en" : "zh-CN";
                string url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=" +
                             sl + "&tl=" + tl + "&dt=t&q=" + Uri.EscapeDataString(query.Text);

                HttpResponseMessage httpResp = await _http.GetAsync(url, ct).ConfigureAwait(false);
                if (!httpResp.IsSuccessStatusCode)
                {
                    result.ErrorMessage = "HTTP " + (int)httpResp.StatusCode;
                    return result;
                }

                string json = await httpResp.Content.ReadAsStringAsync().ConfigureAwait(false);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                object[] arr = ser.DeserializeObject(json) as object[];
                if (arr != null && arr.Length > 0 && arr[0] is object[])
                {
                    object[] segments = (object[])arr[0];
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < segments.Length; i++)
                    {
                        object[] seg = segments[i] as object[];
                        if (seg != null && seg.Length > 0 && seg[0] != null)
                        {
                            sb.Append(seg[0].ToString());
                        }
                    }
                    string translated = sb.ToString().Trim();
                    string detected = (arr.Length > 2 && arr[2] != null) ? arr[2].ToString() : "";
                    result.DetectedLanguage = detected;
                    if (!string.IsNullOrEmpty(translated))
                    {
                        string detail = (query.Direction == TranslateDirection.ToEnglish)
                            ? "中 → 英 (Google) · 回车或点击复制"
                            : FormatForeignToZhDetail(detected);
                        result.Candidates.Add(new TranslationCandidate { Text = translated, Detail = detail });
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
            }

            return result;
        }

        private async Task<TranslationResponse> TranslateWithYoudaoAsync(TranslateQuery query, CancellationToken ct)
        {
            TranslationResponse result = new TranslationResponse
            {
                SourceText = query.Text,
                Direction = query.Direction,
                ProviderName = "Youdao"
            };

            try
            {
                string url = "https://dict.youdao.com/jsonapi?q=" + Uri.EscapeDataString(query.Text);
                HttpResponseMessage httpResp = await _http.GetAsync(url, ct).ConfigureAwait(false);
                if (!httpResp.IsSuccessStatusCode)
                {
                    result.ErrorMessage = "HTTP " + (int)httpResp.StatusCode;
                    return result;
                }

                string json = await httpResp.Content.ReadAsStringAsync().ConfigureAwait(false);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> root = ser.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return result;

                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // fanyi block
                Dictionary<string, object> fanyi = GetDict(root, "fanyi");
                if (fanyi != null)
                {
                    string tran = GetString(fanyi, "tran");
                    if (!string.IsNullOrWhiteSpace(tran) && seen.Add(tran.Trim()))
                    {
                        result.Candidates.Add(new TranslationCandidate
                        {
                            Text = tran.Trim(),
                            Detail = "有道翻译 · 回车或点击复制"
                        });
                    }
                }

                // web_trans fallback
                Dictionary<string, object> webTrans = GetDict(root, "web_trans");
                if (webTrans != null && webTrans.ContainsKey("web-translation"))
                {
                    object[] wtArr = webTrans["web-translation"] as object[];
                    if (wtArr != null && wtArr.Length > 0)
                    {
                        Dictionary<string, object> first = wtArr[0] as Dictionary<string, object>;
                        object[] transArr = (first != null && first.ContainsKey("trans")) ? first["trans"] as object[] : null;
                        if (transArr != null)
                        {
                            for (int i = 0; i < transArr.Length && result.Candidates.Count < 3; i++)
                            {
                                Dictionary<string, object> t = transArr[i] as Dictionary<string, object>;
                                string val = GetString(t, "value");
                                if (!string.IsNullOrWhiteSpace(val))
                                {
                                    string clean = StripHtml(val).Trim();
                                    if (!string.IsNullOrEmpty(clean) && seen.Add(clean))
                                    {
                                        result.Candidates.Add(new TranslationCandidate
                                        {
                                            Text = clean,
                                            Detail = "有道词典 · 回车或点击复制"
                                        });
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
            }

            return result;
        }

        private async Task<TranslationResponse> TranslateWithCustomOpenAiAsync(
            TranslateQuery query,
            AppSettings settings,
            CancellationToken ct)
        {
            TranslationResponse result = new TranslationResponse
            {
                SourceText = query.Text,
                Direction = query.Direction,
                ProviderName = "Custom API"
            };

            try
            {
                string endpoint = settings.CustomApiUrl.Trim().TrimEnd('/');
                if (!endpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
                {
                    endpoint += "/chat/completions";
                }

                string sysPrompt = (query.Direction == TranslateDirection.ToEnglish)
                    ? "Translate the user's Chinese text into natural, accurate English. Output ONLY the translated English text without explanations or quotes."
                    : "Translate the user's foreign text into natural, accurate Simplified Chinese. Output ONLY the translated Chinese text without explanations or quotes.";

                Dictionary<string, object> payload = new Dictionary<string, object>();
                payload["model"] = string.IsNullOrWhiteSpace(settings.CustomModel) ? "gpt-4o-mini" : settings.CustomModel.Trim();
                payload["temperature"] = 0.2;
                payload["messages"] = new object[]
                {
                    new Dictionary<string, object> { { "role", "system" }, { "content", sysPrompt } },
                    new Dictionary<string, object> { { "role", "user" }, { "content", query.Text } }
                };

                JavaScriptSerializer ser = new JavaScriptSerializer();
                string bodyJson = ser.Serialize(payload);

                HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, endpoint);
                req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
                if (!string.IsNullOrWhiteSpace(settings.CustomApiKey))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.CustomApiKey.Trim());
                }

                HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    result.ErrorMessage = "HTTP " + (int)resp.StatusCode;
                    return result;
                }

                string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                Dictionary<string, object> root = ser.DeserializeObject(json) as Dictionary<string, object>;
                object[] choices = (root != null && root.ContainsKey("choices")) ? root["choices"] as object[] : null;
                if (choices != null && choices.Length > 0)
                {
                    Dictionary<string, object> c0 = choices[0] as Dictionary<string, object>;
                    Dictionary<string, object> msg = GetDict(c0, "message");
                    string content = GetString(msg, "content");
                    if (!string.IsNullOrWhiteSpace(content))
                    {
                        result.Candidates.Add(new TranslationCandidate
                        {
                            Text = content.Trim(),
                            Detail = "自定义 API 译文 · 回车或点击复制"
                        });
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
            }

            return result;
        }

        private static string FormatForeignToZhDetail(string detectedLang)
        {
            if (!string.IsNullOrEmpty(detectedLang))
            {
                return detectedLang.ToUpperInvariant() + " → 中文 · 回车或点击复制";
            }
            return "外 → 中 · 回车或点击复制";
        }

        private static bool IsMyMemoryWarning(string text)
        {
            return text.IndexOf("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("PLEASE SELECT TWO DISTINCT LANGUAGES", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> parent, string key)
        {
            if (parent == null || !parent.ContainsKey(key)) return null;
            return parent[key] as Dictionary<string, object>;
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return null;
            return dict[key].ToString();
        }

        private static string StripHtml(string input)
        {
            return Regex.Replace(input, "<.*?>", string.Empty);
        }

        private static bool IsLikelyAsciiEnglish(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] > 127) return false;
            }
            return true;
        }

        public void Dispose()
        {
            _http.Dispose();
        }
    }
}
