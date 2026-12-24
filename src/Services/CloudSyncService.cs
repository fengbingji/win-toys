using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using WinToys.Models;

namespace WinToys.Services
{
    public class QrTicketResult
    {
        public bool Success { get; set; }
        public string Ticket { get; set; }
        public string Mode { get; set; }
        public string QrUrl { get; set; }
        public string QrPngBase64 { get; set; }
        public int ExpiresInSec { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class LoginPollResult
    {
        public string Status { get; set; } // pending | confirmed | expired | error
        public string Token { get; set; }
        public string Nickname { get; set; }
        public string OpenId { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class SyncResult
    {
        public bool Success { get; set; }
        public bool Unauthorized { get; set; }
        public int FavoritesCount { get; set; }
        public int ProfilesCount { get; set; }
        public bool HotkeyChanged { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class VersionCheckResult
    {
        public bool Success { get; set; }
        public string LatestVersion { get; set; }
        public string DownloadUrl { get; set; }
        public string ReleaseNotes { get; set; }
        public string ErrorMessage { get; set; }
    }

    public sealed class CloudSyncService : IDisposable
    {
        private readonly HttpClient _http;
        private readonly object _syncLock = new object();
        private bool _isSyncing;

        public CloudSyncService()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
            }

            _http = new HttpClient();
            _http.Timeout = TimeSpan.FromSeconds(15);
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("WinToys/2.0");
        }

        public static string NormalizeServerUrl(string raw)
        {
            string url = (raw ?? "").Trim().TrimEnd('/');
            if (url.Length == 0) return "http://127.0.0.1:3000";
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "https://" + url;
            }
            return url;
        }

        public async Task<QrTicketResult> CreateQrTicketAsync(string serverUrl)
        {
            QrTicketResult res = new QrTicketResult();
            try
            {
                string endpoint = NormalizeServerUrl(serverUrl) + "/api/auth/wechat/qr";
                HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, endpoint);
                req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                HttpResponseMessage resp = await _http.SendAsync(req).ConfigureAwait(false);
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);

                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> dict = ser.DeserializeObject(body) as Dictionary<string, object>;
                if (!resp.IsSuccessStatusCode || dict == null)
                {
                    res.ErrorMessage = GetString(dict, "error") ?? ("HTTP " + (int)resp.StatusCode);
                    return res;
                }

                res.Success = true;
                res.Ticket = GetString(dict, "ticket");
                res.Mode = GetString(dict, "mode");
                res.QrUrl = GetString(dict, "qrUrl");
                res.QrPngBase64 = GetString(dict, "qrPngBase64");
                res.ExpiresInSec = GetInt(dict, "expiresInSec", 300);
            }
            catch (Exception ex)
            {
                res.ErrorMessage = "无法连接服务器: " + ex.Message;
            }
            return res;
        }

        public async Task<LoginPollResult> PollLoginAsync(string serverUrl, string ticket)
        {
            LoginPollResult res = new LoginPollResult { Status = "pending" };
            try
            {
                string endpoint = NormalizeServerUrl(serverUrl) + "/api/auth/wechat/poll?ticket=" + Uri.EscapeDataString(ticket ?? "");
                HttpResponseMessage resp = await _http.GetAsync(endpoint).ConfigureAwait(false);
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);

                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> dict = ser.DeserializeObject(body) as Dictionary<string, object>;
                if (!resp.IsSuccessStatusCode || dict == null)
                {
                    res.Status = "error";
                    res.ErrorMessage = GetString(dict, "error") ?? ("HTTP " + (int)resp.StatusCode);
                    return res;
                }

                res.Status = GetString(dict, "status") ?? "pending";
                if (res.Status == "confirmed")
                {
                    res.Token = GetString(dict, "token");
                    Dictionary<string, object> user = dict.ContainsKey("user") ? dict["user"] as Dictionary<string, object> : null;
                    if (user != null)
                    {
                        res.Nickname = GetString(user, "nickname");
                        res.OpenId = GetString(user, "openid");
                    }
                }
            }
            catch (Exception ex)
            {
                res.Status = "error";
                res.ErrorMessage = ex.Message;
            }
            return res;
        }

        public async Task<VersionCheckResult> CheckVersionAsync(string serverUrl)
        {
            VersionCheckResult res = new VersionCheckResult();
            try
            {
                string endpoint = NormalizeServerUrl(serverUrl) + "/api/app/version";
                HttpResponseMessage resp = await _http.GetAsync(endpoint).ConfigureAwait(false);
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> dict = ser.DeserializeObject(body) as Dictionary<string, object>;
                if (!resp.IsSuccessStatusCode || dict == null)
                {
                    res.ErrorMessage = "HTTP " + (int)resp.StatusCode;
                    return res;
                }
                res.Success = true;
                res.LatestVersion = GetString(dict, "version") ?? "";
                res.DownloadUrl = GetString(dict, "downloadUrl") ?? "";
                res.ReleaseNotes = GetString(dict, "releaseNotes") ?? "";
            }
            catch (Exception ex)
            {
                res.ErrorMessage = ex.Message;
            }
            return res;
        }

        public async Task<SyncResult> SyncNowAsync(AppSettings settings, AiFavoritesService favoritesService)
        {
            SyncResult res = new SyncResult();
            if (settings == null || !settings.IsLoggedIn)
            {
                res.ErrorMessage = "未登录微信账号";
                return res;
            }

            lock (_syncLock)
            {
                if (_isSyncing)
                {
                    res.ErrorMessage = "正在同步中";
                    return res;
                }
                _isSyncing = true;
            }

            try
            {
                string endpoint = NormalizeServerUrl(settings.ServerUrl) + "/api/sync/pull-push";
                bool includeKeys = settings.SyncIncludeApiKeys;

                List<AiFavoriteItem> localFavs = favoritesService != null
                    ? favoritesService.ExportAllForSync()
                    : new List<AiFavoriteItem>();

                List<Dictionary<string, object>> favPayload = new List<Dictionary<string, object>>(localFavs.Count);
                for (int i = 0; i < localFavs.Count; i++)
                {
                    AiFavoriteItem f = localFavs[i];
                    Dictionary<string, object> obj = new Dictionary<string, object>();
                    obj["id"] = f.Id;
                    obj["question"] = f.Question;
                    obj["answerMarkdown"] = f.AnswerMarkdown;
                    obj["providerLabel"] = f.ProviderLabel ?? "";
                    obj["modelUsed"] = f.ModelUsed ?? "";
                    obj["createdAt"] = f.CreatedAt ?? "";
                    obj["updatedAtMs"] = f.UpdatedAtMs;
                    if (f.DeletedAtMs > 0) obj["deletedAtMs"] = f.DeletedAtMs;
                    else obj["deletedAtMs"] = null;
                    favPayload.Add(obj);
                }

                settings.EnsureAiProfilesInitialized();
                List<Dictionary<string, object>> profilePayload = new List<Dictionary<string, object>>();
                for (int i = 0; i < settings.AiProfiles.Count; i++)
                {
                    AiProfile p = settings.AiProfiles[i];
                    Dictionary<string, object> obj = new Dictionary<string, object>();
                    obj["id"] = p.Id;
                    obj["name"] = p.Name;
                    obj["provider"] = p.Provider;
                    obj["apiUrl"] = p.ApiUrl ?? "";
                    obj["apiKey"] = includeKeys ? (p.ApiKey ?? "") : "";
                    obj["model"] = p.Model ?? "";
                    obj["updatedAtMs"] = p.UpdatedAtMs;
                    if (p.DeletedAtMs > 0) obj["deletedAtMs"] = p.DeletedAtMs;
                    else obj["deletedAtMs"] = null;
                    profilePayload.Add(obj);
                }

                Dictionary<string, object> settingsPayload = new Dictionary<string, object>();
                settingsPayload["hotkeyModifiers"] = settings.HotkeyModifiers;
                settingsPayload["hotkeyVk"] = settings.HotkeyVk;
                settingsPayload["translateProvider"] = settings.TranslateProvider ?? "auto";
                settingsPayload["customApiUrl"] = settings.CustomApiUrl ?? "";
                settingsPayload["customApiKey"] = includeKeys ? (settings.CustomApiKey ?? "") : "";
                settingsPayload["customModel"] = settings.CustomModel ?? "gpt-4o-mini";
                settingsPayload["activeAiProfileId"] = settings.ActiveAiProfileId ?? "free-default";
                settingsPayload["updatedAtMs"] = settings.SettingsUpdatedAtMs > 0 ? settings.SettingsUpdatedAtMs : 1;

                Dictionary<string, object> rootPayload = new Dictionary<string, object>();
                rootPayload["includeApiKeys"] = includeKeys;
                rootPayload["favorites"] = favPayload;
                rootPayload["profiles"] = profilePayload;
                rootPayload["settings"] = settingsPayload;

                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                string bodyJson = ser.Serialize(rootPayload);

                HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, endpoint);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.AuthToken.Trim());
                req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");

                HttpResponseMessage resp = await _http.SendAsync(req).ConfigureAwait(false);
                string respBody = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);

                Dictionary<string, object> respDict = ser.DeserializeObject(respBody) as Dictionary<string, object>;
                if (resp.StatusCode == HttpStatusCode.Unauthorized)
                {
                    res.Unauthorized = true;
                    res.ErrorMessage = GetString(respDict, "error") ?? "登录已过期，请重新扫码登录";
                    return res;
                }
                if (!resp.IsSuccessStatusCode || respDict == null)
                {
                    res.ErrorMessage = GetString(respDict, "error") ?? ("HTTP " + (int)resp.StatusCode);
                    return res;
                }

                // 1. Apply merged favorites
                if (favoritesService != null && respDict.ContainsKey("favorites") && respDict["favorites"] is object[])
                {
                    object[] arr = (object[])respDict["favorites"];
                    List<AiFavoriteItem> mergedFavs = new List<AiFavoriteItem>();
                    for (int i = 0; i < arr.Length; i++)
                    {
                        Dictionary<string, object> fd = arr[i] as Dictionary<string, object>;
                        if (fd == null) continue;
                        AiFavoriteItem fi = new AiFavoriteItem
                        {
                            Id = GetString(fd, "id") ?? "",
                            Question = GetString(fd, "question") ?? "",
                            AnswerMarkdown = GetString(fd, "answerMarkdown") ?? "",
                            ProviderLabel = GetString(fd, "providerLabel") ?? "",
                            ModelUsed = GetString(fd, "modelUsed") ?? "",
                            CreatedAt = GetString(fd, "createdAt") ?? "",
                            UpdatedAtMs = GetLong(fd, "updatedAtMs", 1),
                            DeletedAtMs = GetLong(fd, "deletedAtMs", 0)
                        };
                        if (!string.IsNullOrEmpty(fi.Id)) mergedFavs.Add(fi);
                    }
                    favoritesService.ApplySyncedItems(mergedFavs);
                    res.FavoritesCount = favoritesService.Count;
                }

                // 2. Apply merged AI profiles (preserving local ApiKey if includeKeys == false)
                if (respDict.ContainsKey("profiles") && respDict["profiles"] is object[])
                {
                    Dictionary<string, string> localKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < settings.AiProfiles.Count; i++)
                    {
                        if (!string.IsNullOrEmpty(settings.AiProfiles[i].Id))
                        {
                            localKeys[settings.AiProfiles[i].Id] = settings.AiProfiles[i].ApiKey ?? "";
                        }
                    }

                    object[] parr = (object[])respDict["profiles"];
                    List<AiProfile> mergedProfiles = new List<AiProfile>();
                    for (int i = 0; i < parr.Length; i++)
                    {
                        Dictionary<string, object> pd = parr[i] as Dictionary<string, object>;
                        if (pd == null) continue;
                        string pid = GetString(pd, "id") ?? "";
                        if (string.IsNullOrEmpty(pid)) continue;

                        string apiKey = GetString(pd, "apiKey") ?? "";
                        if (!includeKeys)
                        {
                            string existingKey;
                            if (localKeys.TryGetValue(pid, out existingKey))
                            {
                                apiKey = existingKey;
                            }
                        }

                        mergedProfiles.Add(new AiProfile
                        {
                            Id = pid,
                            Name = GetString(pd, "name") ?? "AI 配置",
                            Provider = GetString(pd, "provider") ?? "free",
                            ApiUrl = GetString(pd, "apiUrl") ?? "",
                            ApiKey = apiKey,
                            Model = GetString(pd, "model") ?? "",
                            UpdatedAtMs = GetLong(pd, "updatedAtMs", 1),
                            DeletedAtMs = GetLong(pd, "deletedAtMs", 0)
                        });
                    }

                    if (mergedProfiles.Count > 0)
                    {
                        settings.AiProfiles = mergedProfiles;
                    }
                    res.ProfilesCount = settings.GetVisibleAiProfiles().Count;
                }

                // 3. Apply merged scalar settings if server copy is newer
                Dictionary<string, object> srvSettings = respDict.ContainsKey("settings")
                    ? respDict["settings"] as Dictionary<string, object>
                    : null;
                if (srvSettings != null)
                {
                    long srvUpdated = GetLong(srvSettings, "updatedAtMs", 0);
                    if (srvUpdated > settings.SettingsUpdatedAtMs)
                    {
                        uint newMod = (uint)GetLong(srvSettings, "hotkeyModifiers", settings.HotkeyModifiers);
                        uint newVk = (uint)GetLong(srvSettings, "hotkeyVk", settings.HotkeyVk);
                        if (newVk != 0 && (newMod != settings.HotkeyModifiers || newVk != settings.HotkeyVk))
                        {
                            settings.HotkeyModifiers = newMod;
                            settings.HotkeyVk = newVk;
                            res.HotkeyChanged = true;
                        }
                        settings.TranslateProvider = GetString(srvSettings, "translateProvider") ?? settings.TranslateProvider;
                        settings.CustomApiUrl = GetString(srvSettings, "customApiUrl") ?? "";
                        if (includeKeys)
                        {
                            settings.CustomApiKey = GetString(srvSettings, "customApiKey") ?? "";
                        }
                        settings.CustomModel = GetString(srvSettings, "customModel") ?? "gpt-4o-mini";
                        string activeId = GetString(srvSettings, "activeAiProfileId");
                        if (!string.IsNullOrEmpty(activeId))
                        {
                            settings.ActiveAiProfileId = activeId;
                        }
                        settings.SettingsUpdatedAtMs = srvUpdated;
                    }
                }

                settings.EnsureAiProfilesInitialized();
                settings.LastSyncTimeText = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                SettingsService.Save(settings);
                res.Success = true;
            }
            catch (Exception ex)
            {
                res.ErrorMessage = ex.Message;
            }
            finally
            {
                lock (_syncLock) { _isSyncing = false; }
            }

            return res;
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return null;
            return dict[key].ToString();
        }

        private static int GetInt(Dictionary<string, object> dict, string key, int fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            int val;
            return int.TryParse(dict[key].ToString(), out val) ? val : fallback;
        }

        private static long GetLong(Dictionary<string, object> dict, string key, long fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            long val;
            return long.TryParse(dict[key].ToString(), out val) ? val : fallback;
        }

        public void Dispose()
        {
            _http.Dispose();
        }
    }
}
