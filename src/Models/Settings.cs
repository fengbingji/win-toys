using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Input;
using Microsoft.Win32;

namespace WinToys.Models
{
    public class AiProfile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Provider { get; set; }
        public string ApiUrl { get; set; }
        public string ApiKey { get; set; }
        public string Model { get; set; }
        public long UpdatedAtMs { get; set; }
        public long DeletedAtMs { get; set; }

        public AiProfile()
        {
            Id = "";
            Name = "新 AI 配置";
            Provider = "custom";
            ApiUrl = "";
            ApiKey = "";
            Model = "deepseek-chat";
            UpdatedAtMs = 0;
            DeletedAtMs = 0;
        }

        public AiProfile Clone()
        {
            AiProfile copy = new AiProfile();
            copy.Id = this.Id;
            copy.Name = this.Name;
            copy.Provider = this.Provider;
            copy.ApiUrl = this.ApiUrl;
            copy.ApiKey = this.ApiKey;
            copy.Model = this.Model;
            copy.UpdatedAtMs = this.UpdatedAtMs;
            copy.DeletedAtMs = this.DeletedAtMs;
            return copy;
        }
    }

    public class AppSettings
    {
        public uint HotkeyModifiers { get; set; }
        public uint HotkeyVk { get; set; }
        public bool AutoStart { get; set; }
        public string TranslateProvider { get; set; }
        public string CustomApiUrl { get; set; }
        public string CustomApiKey { get; set; }
        public string CustomModel { get; set; }
        public string AiProvider { get; set; }
        public string AiApiUrl { get; set; }
        public string AiApiKey { get; set; }
        public string AiModel { get; set; }
        public string ActiveAiProfileId { get; set; }
        public List<AiProfile> AiProfiles { get; set; }

        // Cloud Sync & WeChat Account Settings
        public string ServerUrl { get; set; }
        public string AuthToken { get; set; }
        public string UserNickname { get; set; }
        public string UserOpenId { get; set; }
        public bool AutoSyncEnabled { get; set; }
        public bool SyncIncludeApiKeys { get; set; }
        public string LastSyncTimeText { get; set; }
        public long SettingsUpdatedAtMs { get; set; }

        // Clipboard Hub & Randomizer Settings
        public bool ClipboardHubEnabled { get; set; }
        public bool ClipboardCloseOnDeactivate { get; set; }
        public uint ClipboardHotkeyModifiers { get; set; }
        public uint ClipboardHotkeyVk { get; set; }
        public int MaxClipboardHistory { get; set; }
        public string RandomKindName { get; set; }
        public int RandomLength { get; set; }
        public bool RandomDigits { get; set; }
        public bool RandomLower { get; set; }
        public bool RandomUpper { get; set; }
        public bool RandomSymbols { get; set; }
        public bool RandomExcludeAmbiguous { get; set; }
        public string RandomCustomExcluded { get; set; }

        public AppSettings()
        {
            HotkeyModifiers = 0x0001; // MOD_ALT
            HotkeyVk = 0x20;          // VK_SPACE
            ClipboardHubEnabled = true;
            ClipboardCloseOnDeactivate = true;
            ClipboardHotkeyModifiers = 0x0008; // MOD_WIN
            ClipboardHotkeyVk = 0x56;          // VK_V
            MaxClipboardHistory = 100;
            RandomKindName = "CustomString";
            RandomLength = 16;
            RandomDigits = true;
            RandomLower = true;
            RandomUpper = true;
            RandomSymbols = false;
            RandomExcludeAmbiguous = true;
            RandomCustomExcluded = "";
            AutoStart = false;
            TranslateProvider = "auto";
            CustomApiUrl = "";
            CustomApiKey = "";
            CustomModel = "gpt-4o-mini";
            AiProvider = "free";
            AiApiUrl = "";
            AiApiKey = "";
            AiModel = "deepseek-chat";
            ActiveAiProfileId = "free-default";
            AiProfiles = new List<AiProfile>();
            ServerUrl = "http://127.0.0.1:3000";
            AuthToken = "";
            UserNickname = "";
            UserOpenId = "";
            AutoSyncEnabled = true;
            SyncIncludeApiKeys = true;
            LastSyncTimeText = "";
            SettingsUpdatedAtMs = 0;
            EnsureAiProfilesInitialized();
        }

        public bool IsLoggedIn
        {
            get { return !string.IsNullOrWhiteSpace(AuthToken); }
        }

        public AppSettings Clone()
        {
            AppSettings copy = new AppSettings();
            copy.HotkeyModifiers = this.HotkeyModifiers;
            copy.HotkeyVk = this.HotkeyVk;
            copy.AutoStart = this.AutoStart;
            copy.TranslateProvider = this.TranslateProvider;
            copy.CustomApiUrl = this.CustomApiUrl;
            copy.CustomApiKey = this.CustomApiKey;
            copy.CustomModel = this.CustomModel;
            copy.AiProvider = this.AiProvider;
            copy.AiApiUrl = this.AiApiUrl;
            copy.AiApiKey = this.AiApiKey;
            copy.AiModel = this.AiModel;
            copy.ActiveAiProfileId = this.ActiveAiProfileId;
            copy.ServerUrl = this.ServerUrl;
            copy.AuthToken = this.AuthToken;
            copy.UserNickname = this.UserNickname;
            copy.UserOpenId = this.UserOpenId;
            copy.AutoSyncEnabled = this.AutoSyncEnabled;
            copy.SyncIncludeApiKeys = this.SyncIncludeApiKeys;
            copy.LastSyncTimeText = this.LastSyncTimeText;
            copy.SettingsUpdatedAtMs = this.SettingsUpdatedAtMs;
            copy.ClipboardHubEnabled = this.ClipboardHubEnabled;
            copy.ClipboardCloseOnDeactivate = this.ClipboardCloseOnDeactivate;
            copy.ClipboardHotkeyModifiers = this.ClipboardHotkeyModifiers;
            copy.ClipboardHotkeyVk = this.ClipboardHotkeyVk;
            copy.MaxClipboardHistory = this.MaxClipboardHistory;
            copy.RandomKindName = this.RandomKindName;
            copy.RandomLength = this.RandomLength;
            copy.RandomDigits = this.RandomDigits;
            copy.RandomLower = this.RandomLower;
            copy.RandomUpper = this.RandomUpper;
            copy.RandomSymbols = this.RandomSymbols;
            copy.RandomExcludeAmbiguous = this.RandomExcludeAmbiguous;
            copy.RandomCustomExcluded = this.RandomCustomExcluded;
            copy.AiProfiles = new List<AiProfile>();
            if (this.AiProfiles != null)
            {
                for (int i = 0; i < this.AiProfiles.Count; i++)
                {
                    if (this.AiProfiles[i] != null)
                    {
                        copy.AiProfiles.Add(this.AiProfiles[i].Clone());
                    }
                }
            }
            copy.EnsureAiProfilesInitialized();
            return copy;
        }

        public void EnsureAiProfilesInitialized()
        {
            if (AiProfiles == null)
            {
                AiProfiles = new List<AiProfile>();
            }

            List<AiProfile> visible = GetVisibleAiProfiles();
            if (visible.Count == 0)
            {
                AiProfile freeProfile = new AiProfile();
                freeProfile.Id = "free-default";
                freeProfile.Name = "免费内置 AI";
                freeProfile.Provider = "free";
                freeProfile.ApiUrl = "";
                freeProfile.ApiKey = "";
                freeProfile.Model = "";
                freeProfile.UpdatedAtMs = SettingsService.NowUnixMs();
                AiProfiles.Add(freeProfile);

                bool hadLegacyCustom = string.Equals(AiProvider, "custom", StringComparison.OrdinalIgnoreCase) ||
                                       !string.IsNullOrWhiteSpace(AiApiUrl);
                if (hadLegacyCustom)
                {
                    AiProfile migrated = new AiProfile();
                    migrated.Id = "custom-migrated";
                    migrated.Name = "自定义 AI";
                    migrated.Provider = "custom";
                    migrated.ApiUrl = AiApiUrl ?? "";
                    migrated.ApiKey = AiApiKey ?? "";
                    migrated.Model = string.IsNullOrWhiteSpace(AiModel) ? "deepseek-chat" : AiModel;
                    migrated.UpdatedAtMs = SettingsService.NowUnixMs();
                    AiProfiles.Add(migrated);
                    if (string.Equals(AiProvider, "custom", StringComparison.OrdinalIgnoreCase))
                    {
                        ActiveAiProfileId = migrated.Id;
                    }
                }
            }

            for (int i = 0; i < AiProfiles.Count; i++)
            {
                AiProfile p = AiProfiles[i];
                if (string.IsNullOrWhiteSpace(p.Id)) p.Id = "profile-" + (i + 1);
                if (string.IsNullOrWhiteSpace(p.Name)) p.Name = "AI 配置 " + (i + 1);
                if (string.IsNullOrWhiteSpace(p.Provider)) p.Provider = "free";
                if (p.UpdatedAtMs <= 0) p.UpdatedAtMs = 1;
            }

            SyncActiveAiProfileToLegacy();
        }

        public List<AiProfile> GetVisibleAiProfiles()
        {
            List<AiProfile> list = new List<AiProfile>();
            if (AiProfiles == null) return list;
            for (int i = 0; i < AiProfiles.Count; i++)
            {
                if (AiProfiles[i] != null && AiProfiles[i].DeletedAtMs <= 0)
                {
                    list.Add(AiProfiles[i]);
                }
            }
            return list;
        }

        public AiProfile GetActiveAiProfile()
        {
            List<AiProfile> visible = GetVisibleAiProfiles();
            if (visible.Count > 0)
            {
                for (int i = 0; i < visible.Count; i++)
                {
                    if (string.Equals(visible[i].Id, ActiveAiProfileId, StringComparison.OrdinalIgnoreCase))
                    {
                        return visible[i];
                    }
                }
                return visible[0];
            }
            return null;
        }

        public void SyncActiveAiProfileToLegacy()
        {
            AiProfile active = GetActiveAiProfile();
            if (active == null) return;
            ActiveAiProfileId = active.Id;
            AiProvider = active.Provider;
            AiApiUrl = active.ApiUrl ?? "";
            AiApiKey = active.ApiKey ?? "";
            AiModel = active.Model ?? "";
        }
    }

    public static class SettingsService
    {
        private const string RunRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRegistryName = "WinToys";
        private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static long NowUnixMs()
        {
            return (long)(DateTime.UtcNow - UnixEpoch).TotalMilliseconds;
        }

        public static string SettingsDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "WinToys");
            }
        }

        public static string SettingsFilePath
        {
            get { return Path.Combine(SettingsDirectory, "settings.json"); }
        }

        public static AppSettings Load()
        {
            AppSettings settings = new AppSettings();
            try
            {
                if (File.Exists(SettingsFilePath))
                {
                    string json = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
                    JavaScriptSerializer serializer = new JavaScriptSerializer();
                    AppSettings loaded = serializer.Deserialize<AppSettings>(json);
                    if (loaded != null)
                    {
                        settings = loaded;
                    }
                }
            }
            catch
            {
                // Fall back to defaults on corrupted config
            }

            if (settings.HotkeyVk == 0)
            {
                settings.HotkeyModifiers = 0x0001;
                settings.HotkeyVk = 0x20;
            }
            if (settings.ClipboardHotkeyVk == 0)
            {
                settings.ClipboardHotkeyModifiers = 0x0008;
                settings.ClipboardHotkeyVk = 0x56;
            }
            if (settings.MaxClipboardHistory <= 0)
            {
                settings.MaxClipboardHistory = 100;
            }
            if (string.IsNullOrEmpty(settings.RandomKindName))
            {
                settings.RandomKindName = "CustomString";
            }
            if (settings.RandomLength <= 0)
            {
                settings.RandomLength = 16;
            }
            if (string.IsNullOrEmpty(settings.TranslateProvider))
            {
                settings.TranslateProvider = "auto";
            }
            if (string.IsNullOrEmpty(settings.AiProvider))
            {
                settings.AiProvider = "free";
            }
            if (string.IsNullOrWhiteSpace(settings.ServerUrl))
            {
                settings.ServerUrl = "http://127.0.0.1:3000";
            }
            settings.EnsureAiProfilesInitialized();

            settings.AutoStart = IsAutoStartEnabled();
            return settings;
        }

        public static void Save(AppSettings settings)
        {
            if (settings == null) return;
            settings.EnsureAiProfilesInitialized();
            Directory.CreateDirectory(SettingsDirectory);
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            string json = serializer.Serialize(settings);
            File.WriteAllText(SettingsFilePath, json, Encoding.UTF8);
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppRegistryName);
                    return val != null && !string.IsNullOrWhiteSpace(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SetAutoStart(bool enabled, string exePath)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, true))
                {
                    if (key == null) return false;
                    if (enabled)
                    {
                        key.SetValue(AppRegistryName, "\"" + exePath + "\"");
                    }
                    else
                    {
                        if (key.GetValue(AppRegistryName) != null)
                        {
                            key.DeleteValue(AppRegistryName, false);
                        }
                    }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public static string FormatHotkey(uint modifiers, uint vk)
        {
            List<string> parts = new List<string>();
            if ((modifiers & 0x0002) != 0) parts.Add("Ctrl");
            if ((modifiers & 0x0001) != 0) parts.Add("Alt");
            if ((modifiers & 0x0004) != 0) parts.Add("Shift");
            if ((modifiers & 0x0008) != 0) parts.Add("Win");

            Key key = KeyInterop.KeyFromVirtualKey((int)vk);
            parts.Add(FormatKeyName(key, vk));
            return string.Join(" + ", parts.ToArray());
        }

        private static string FormatKeyName(Key key, uint vk)
        {
            if (key == Key.Space) return "Space";
            if (key == Key.Return) return "Enter";
            if (key == Key.Escape) return "Esc";
            if (key == Key.OemTilde || key == Key.Oem3) return "`";
            if (key == Key.OemQuestion) return "/";
            if (key == Key.OemPeriod) return ".";
            if (key == Key.OemComma) return ",";
            if (key == Key.OemMinus) return "-";
            if (key == Key.OemPlus) return "=";
            if (key >= Key.D0 && key <= Key.D9) return ((char)('0' + (key - Key.D0))).ToString();
            if (key >= Key.A && key <= Key.Z) return key.ToString();
            if (key == Key.None) return "VK_" + vk.ToString("X2");
            return key.ToString();
        }
    }
}
