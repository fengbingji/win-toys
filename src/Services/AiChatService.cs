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
    public class AiAnswerResponse
    {
        public string Question { get; set; }
        public string AnswerText { get; set; }
        public string ModelUsed { get; set; }
        public string ProviderLabel { get; set; }
        public string ErrorMessage { get; set; }
        public bool Success { get { return !string.IsNullOrWhiteSpace(AnswerText); } }
    }

    public sealed class AiChatService : IDisposable
    {
        private const string FreeOvhCompletionsUrl = "https://oai.endpoints.kepler.ai.cloud.ovh.net/v1/chat/completions";
        private static readonly string[] FreeModels = new string[]
        {
            "DeepSeek-V4.1-Flash-1017",
            "Meta-Llama-3_3-70B-Instruct",
            "Qwen3.8-27B",
            "gpt-oss-120b",
            "Mistral-Small-3.2-24B-Instruct-2506",
            "gpt-oss-20b",
            "gemma-4-26b-a4b",
            "nemotron3-nano-30b",
            "Qwen3.6-27B"
        };
        private int _freeModelIndex = 0;

        private const string DefaultSystemPrompt =
            "你是桌面快捷启动器 WinToys 内置的 AI 助手。请用简洁、清晰、准确的语言直接回答用户问题，默认使用与用户提问相同的语言，控制在精炼可读的篇幅内。";

        private readonly HttpClient _http;
        private readonly Dictionary<string, AiAnswerResponse> _cache = new Dictionary<string, AiAnswerResponse>();
        private readonly object _cacheLock = new object();

        public AiChatService()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
            }

            _http = new HttpClient();
            _http.Timeout = TimeSpan.FromSeconds(90);
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) WinToys/1.0");
        }

        public static bool TryParseInput(string rawInput, out string question)
        {
            question = null;
            if (string.IsNullOrEmpty(rawInput)) return false;
            string trimmed = rawInput.TrimStart();
            if (trimmed.StartsWith("?", StringComparison.Ordinal) ||
                trimmed.StartsWith("？", StringComparison.Ordinal))
            {
                question = trimmed.Substring(1).Trim();
                return true;
            }
            return false;
        }

        public bool TryGetCached(string question, AppSettings settings, out AiAnswerResponse cached)
        {
            cached = null;
            if (string.IsNullOrWhiteSpace(question)) return false;
            string key = BuildCacheKey(question, settings);
            lock (_cacheLock)
            {
                return _cache.TryGetValue(key, out cached);
            }
        }

        public async Task<AiAnswerResponse> AskAsync(string question, AppSettings settings, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(question))
            {
                return new AiAnswerResponse { Question = question, ErrorMessage = "请输入问题内容" };
            }

            string q = question.Trim();
            string cacheKey = BuildCacheKey(q, settings);
            lock (_cacheLock)
            {
                AiAnswerResponse cached;
                if (_cache.TryGetValue(cacheKey, out cached))
                {
                    return cached;
                }
            }

            AiProfile profile = ResolveEffectiveProfile(settings);
            bool useCustom = profile != null &&
                             string.Equals(profile.Provider, "custom", StringComparison.OrdinalIgnoreCase);

            AiAnswerResponse response;
            if (useCustom)
            {
                response = await AskCustomAsync(q, profile, ct).ConfigureAwait(false);
            }
            else
            {
                response = await AskFreePoolAsync(q, profile != null ? profile.Name : "免费内置 AI", ct).ConfigureAwait(false);
            }

            if (response != null && response.Success)
            {
                lock (_cacheLock)
                {
                    if (_cache.Count > 100) _cache.Clear();
                    _cache[cacheKey] = response;
                }
            }

            return response ?? new AiAnswerResponse { Question = q, ErrorMessage = "未获取到 AI 回复" };
        }

        private async Task<AiAnswerResponse> AskFreePoolAsync(string question, string label, CancellationToken ct)
        {
            string providerLabel = string.IsNullOrWhiteSpace(label) ? "免费内置 AI" : label;
            string lastError = "免费 AI 服务暂时繁忙，请稍候几秒重试，或在设置中配置免费接口/本地 Ollama";
            int startIdx = Math.Abs(Interlocked.Increment(ref _freeModelIndex) - 1) % FreeModels.Length;
            int maxAttempts = Math.Min(3, FreeModels.Length);
            bool sawRateLimit = false;

            for (int offset = 0; offset < maxAttempts; offset++)
            {
                ct.ThrowIfCancellationRequested();
                string model = FreeModels[(startIdx + offset) % FreeModels.Length];

                AiAnswerResponse res = await SendOpenAiChatAsync(
                    FreeOvhCompletionsUrl,
                    null,
                    model,
                    providerLabel,
                    question,
                    700,
                    ct).ConfigureAwait(false);

                if (res.Success)
                {
                    return res;
                }

                if (!string.IsNullOrEmpty(res.ErrorMessage))
                {
                    lastError = res.ErrorMessage;
                    if (res.ErrorMessage.IndexOf("429", StringComparison.Ordinal) >= 0)
                    {
                        sawRateLimit = true;
                    }
                }
            }

            return new AiAnswerResponse
            {
                Question = question,
                ProviderLabel = providerLabel,
                ErrorMessage = sawRateLimit
                    ? "免费内置 AI 触发频率限制（429），请稍等片刻再试，或在设置中配置免费 API / 本地 Ollama"
                    : lastError
            };
        }

        private async Task<AiAnswerResponse> AskCustomAsync(string question, AiProfile profile, CancellationToken ct)
        {
            string label = (profile != null && !string.IsNullOrWhiteSpace(profile.Name)) ? profile.Name : "自定义 AI";
            if (profile == null || string.IsNullOrWhiteSpace(profile.ApiUrl))
            {
                return new AiAnswerResponse
                {
                    Question = question,
                    ProviderLabel = label,
                    ErrorMessage = "未配置自定义 AI 接口地址，请前往设置填写 API Base URL"
                };
            }

            string endpoint = ResolveChatCompletionsUrl(profile.ApiUrl);
            string model = string.IsNullOrWhiteSpace(profile.Model) ? "gpt-4o-mini" : profile.Model.Trim();
            string apiKey = string.IsNullOrWhiteSpace(profile.ApiKey) ? null : profile.ApiKey.Trim();

            return await SendOpenAiChatAsync(
                endpoint,
                apiKey,
                model,
                label,
                question,
                2048,
                ct).ConfigureAwait(false);
        }

        private static AiProfile ResolveEffectiveProfile(AppSettings settings)
        {
            if (settings == null) return null;

            // Respect direct legacy field overrides (e.g. when caller didn't populate AiProfiles)
            if (string.Equals(settings.AiProvider, "custom", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(settings.AiApiUrl))
            {
                AiProfile active = settings.GetActiveAiProfile();
                if (active != null &&
                    string.Equals(active.Provider, settings.AiProvider, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(active.ApiUrl ?? "", settings.AiApiUrl ?? "", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(active.Model ?? "", settings.AiModel ?? "", StringComparison.OrdinalIgnoreCase))
                {
                    return active;
                }

                return new AiProfile
                {
                    Id = "legacy-inline",
                    Name = "自定义 AI",
                    Provider = "custom",
                    ApiUrl = settings.AiApiUrl,
                    ApiKey = settings.AiApiKey,
                    Model = settings.AiModel
                };
            }

            AiProfile activeProfile = settings.GetActiveAiProfile();
            if (activeProfile != null) return activeProfile;

            return new AiProfile
            {
                Id = "free-default",
                Name = "免费内置 AI",
                Provider = string.IsNullOrEmpty(settings.AiProvider) ? "free" : settings.AiProvider,
                ApiUrl = settings.AiApiUrl,
                ApiKey = settings.AiApiKey,
                Model = settings.AiModel
            };
        }

        public static string ResolveChatCompletionsUrl(string rawUrl)
        {
            string url = (rawUrl ?? "").Trim().TrimEnd('/');
            if (url.Length == 0) return url;
            if (url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            {
                return url;
            }
            if (Regex.IsMatch(url, "/v\\d+$", RegexOptions.IgnoreCase) ||
                url.EndsWith("/openai", StringComparison.OrdinalIgnoreCase))
            {
                return url + "/chat/completions";
            }
            return url + "/v1/chat/completions";
        }

        private async Task<AiAnswerResponse> SendOpenAiChatAsync(
            string endpointUrl,
            string apiKey,
            string model,
            string providerLabel,
            string question,
            int maxTokens,
            CancellationToken ct)
        {
            AiAnswerResponse result = new AiAnswerResponse
            {
                Question = question,
                ModelUsed = model,
                ProviderLabel = providerLabel
            };

            try
            {
                Dictionary<string, object> payload = new Dictionary<string, object>();
                payload["model"] = model;
                payload["temperature"] = 0.5;
                payload["max_tokens"] = maxTokens;
                payload["messages"] = new object[]
                {
                    new Dictionary<string, object> { { "role", "system" }, { "content", DefaultSystemPrompt } },
                    new Dictionary<string, object> { { "role", "user" }, { "content", question } }
                };

                JavaScriptSerializer ser = new JavaScriptSerializer();
                string bodyJson = ser.Serialize(payload);

                HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, endpointUrl);
                req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
                if (!string.IsNullOrEmpty(apiKey))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                }

                HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                string respBody = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);

                if (!resp.IsSuccessStatusCode)
                {
                    string apiErr = ExtractApiError(respBody);
                    result.ErrorMessage = string.Format("HTTP {0}{1}", (int)resp.StatusCode, string.IsNullOrEmpty(apiErr) ? "" : (": " + apiErr));
                    return result;
                }

                Dictionary<string, object> root = ser.DeserializeObject(respBody) as Dictionary<string, object>;
                if (root == null)
                {
                    result.ErrorMessage = "响应格式无效";
                    return result;
                }

                object choicesObj;
                if (!root.TryGetValue("choices", out choicesObj) || !(choicesObj is object[]))
                {
                    string apiErr = ExtractApiError(respBody);
                    result.ErrorMessage = string.IsNullOrEmpty(apiErr) ? "响应中无回答内容" : apiErr;
                    return result;
                }

                object[] choices = (object[])choicesObj;
                if (choices.Length > 0)
                {
                    Dictionary<string, object> c0 = choices[0] as Dictionary<string, object>;
                    Dictionary<string, object> msg = (c0 != null && c0.ContainsKey("message"))
                        ? c0["message"] as Dictionary<string, object>
                        : null;

                    if (msg != null)
                    {
                        string content = GetString(msg, "content");
                        if (!string.IsNullOrWhiteSpace(content))
                        {
                            result.AnswerText = content.Trim();
                            return result;
                        }
                    }
                }

                result.ErrorMessage = "模型返回为空";
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                result.ErrorMessage = "请求超时（超过 90 秒），请检查网络或模型响应速度";
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
            }

            return result;
        }

        private static string BuildCacheKey(string question, AppSettings settings)
        {
            AiProfile profile = ResolveEffectiveProfile(settings);
            if (profile == null) return "free|" + question.Trim();
            string provider = string.IsNullOrEmpty(profile.Provider) ? "free" : profile.Provider.ToLowerInvariant();
            if (provider == "custom")
            {
                return "custom|" + (profile.ApiUrl ?? "") + "|" + (profile.Model ?? "") + "|" + (profile.ApiKey ?? "") + "|" + question.Trim();
            }
            return "free|" + question.Trim();
        }

        private static string ExtractApiError(string json)
        {
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                object parsed = ser.DeserializeObject(json);
                Dictionary<string, object> root = parsed as Dictionary<string, object>;
                if (root == null && parsed is object[])
                {
                    object[] arr = (object[])parsed;
                    if (arr.Length > 0) root = arr[0] as Dictionary<string, object>;
                }
                if (root != null && root.ContainsKey("error"))
                {
                    Dictionary<string, object> errObj = root["error"] as Dictionary<string, object>;
                    if (errObj != null)
                    {
                        string msg = GetString(errObj, "message");
                        if (!string.IsNullOrWhiteSpace(msg)) return msg.Trim();
                    }
                    else if (root["error"] != null)
                    {
                        return root["error"].ToString();
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return null;
            return dict[key].ToString();
        }

        public void Dispose()
        {
            _http.Dispose();
        }
    }
}
