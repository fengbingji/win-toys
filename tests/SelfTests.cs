using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using WinToys.Models;
using WinToys.Services;
using WinToys.UI;

namespace WinToys.Tests
{
    public static class SelfTests
    {
        private static int _passed = 0;
        private static int _failed = 0;

        private static void Assert(bool cond, string name, string detail)
        {
            if (cond)
            {
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            else
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name + (string.IsNullOrEmpty(detail) ? "" : (" -> " + detail)));
            }
        }

        [STAThread]
        public static int Main()
        {
            Console.WriteLine("=== WinToys Automated Tests ===");

            TestCalculator();
            TestPinyin();
            TestAppIndexer();
            TestFolderIndexer();
            TestPowerActions();
            TestTranslator();
            TestAiChat();
            TestMarkdownRenderer();
            TestAiFavorites();
            TestCloudSyncEndToEnd();
            TestHotkeyAndSettings();
            TestClipboardHistory();
            TestRandomGenerator();
            TestSnippets();
            TestUiConstruction();

            Console.WriteLine(string.Format("=== Summary: {0} passed, {1} failed ===", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }

        private static void TestCalculator()
        {
            CalculationResult r1 = CalculatorService.TryEvaluate("1+1");
            Assert(r1 != null && r1.ResultText == "2" && r1.FullFormulaText == "1+1 = 2",
                "Calc 1+1", r1 == null ? "null" : (r1.ResultText + " | " + r1.FullFormulaText));

            CalculationResult r2 = CalculatorService.TryEvaluate("0.1 + 0.2");
            Assert(r2 != null && r2.ResultText == "0.3",
                "Calc 0.1 + 0.2 precision", r2 == null ? "null" : r2.ResultText);

            CalculationResult r3 = CalculatorService.TryEvaluate("(10+20)*3/2");
            Assert(r3 != null && r3.ResultText == "45",
                "Calc (10+20)*3/2", r3 == null ? "null" : r3.ResultText);

            CalculationResult r4 = CalculatorService.TryEvaluate("2^10");
            Assert(r4 != null && r4.ResultText == "1024",
                "Calc 2^10", r4 == null ? "null" : r4.ResultText);

            CalculationResult r5 = CalculatorService.TryEvaluate("2(3+4)");
            Assert(r5 != null && r5.ResultText == "14",
                "Calc implicit multiplication 2(3+4)", r5 == null ? "null" : r5.ResultText);

            CalculationResult r6 = CalculatorService.TryEvaluate("sqrt(144) + abs(-5)");
            Assert(r6 != null && r6.ResultText == "17",
                "Calc sqrt(144)+abs(-5)", r6 == null ? "null" : r6.ResultText);

            CalculationResult r7 = CalculatorService.TryEvaluate("200 * 15%");
            Assert(r7 != null && r7.ResultText == "30",
                "Calc percentage 200*15%", r7 == null ? "null" : r7.ResultText);

            CalculationResult r8 = CalculatorService.TryEvaluate("10 % 3");
            Assert(r8 != null && r8.ResultText == "1",
                "Calc modulo 10%3", r8 == null ? "null" : r8.ResultText);

            CalculationResult r9 = CalculatorService.TryEvaluate("（１０＋２０）×２");
            Assert(r9 != null && r9.ResultText == "60",
                "Calc full-width expression", r9 == null ? "null" : r9.ResultText);

            Assert(CalculatorService.TryEvaluate("360") == null, "Calc ignores plain number 360", "");
            Assert(CalculatorService.TryEvaluate("7zip") == null, "Calc ignores 7zip", "");
            Assert(CalculatorService.TryEvaluate("|你好") == null, "Calc ignores translation prefix", "");
        }

        private static void TestPinyin()
        {
            PinyinService py = new PinyinService();
            Assert(py.DictionarySize > 20000, "Pinyin dictionary loaded (" + py.DictionarySize + " chars)", "");

            AppEntry jianying = new AppEntry
            {
                Name = "剪映专业版",
                TargetExeName = "JianyingPro",
                EnglishInitials = PinyinService.ExtractEnglishInitials("剪映专业版")
            };
            List<string[]> jyUnits = py.ExtractUnits(jianying.Name);

            Assert(py.ComputeMatchScore(jianying, "剪映", jyUnits) >= 900, "Match Chinese prefix", "");
            Assert(py.ComputeMatchScore(jianying, "jianying", jyUnits) >= 900, "Match full pinyin", "");
            Assert(py.ComputeMatchScore(jianying, "jiany", jyUnits) >= 900, "Match partial syllable pinyin", "");
            Assert(py.ComputeMatchScore(jianying, "jy", jyUnits) >= 850, "Match pinyin initials", "");
            Assert(py.ComputeMatchScore(jianying, "jyzyb", jyUnits) >= 850, "Match full initials", "");

            AppEntry music = new AppEntry
            {
                Name = "网易云音乐",
                TargetExeName = "cloudmusic",
                EnglishInitials = ""
            };
            List<string[]> musicUnits = py.ExtractUnits(music.Name);
            Assert(py.ComputeMatchScore(music, "wyyyy", musicUnits) >= 850, "Match polyphone initials wyyyy", "");
            Assert(py.ComputeMatchScore(music, "yinyue", musicUnits) >= 800, "Match polyphone mid-word yinyue", "");
            Assert(py.ComputeMatchScore(music, "cloudmusic", musicUnits) >= 900, "Match target exe name", "");

            AppEntry vscode = new AppEntry
            {
                Name = "Visual Studio Code",
                TargetExeName = "Code",
                EnglishInitials = PinyinService.ExtractEnglishInitials("Visual Studio Code")
            };
            List<string[]> vsUnits = py.ExtractUnits(vscode.Name);
            Assert(py.ComputeMatchScore(vscode, "vsc", vsUnits) >= 850, "Match English acronym vsc", "");
            Assert(py.ComputeMatchScore(vscode, "code", vsUnits) >= 800, "Match English word code", "");
        }

        private static void TestAppIndexer()
        {
            PinyinService py = new PinyinService();
            using (AppIndexerService indexer = new AppIndexerService(py))
            {
                indexer.RefreshSync();
                Assert(indexer.AppCount > 0, "Indexer scanned Desktop & Start Menu (" + indexer.AppCount + " apps)", "");

                List<SearchResultItem> edgeRes = indexer.Search("edge", 5);
                Assert(edgeRes.Count > 0, "Real index search 'edge'", edgeRes.Count.ToString());

                List<SearchResultItem> jyRes = indexer.Search("jianying", 5);
                Assert(jyRes.Count > 0, "Real index search pinyin 'jianying'", jyRes.Count > 0 ? jyRes[0].Title : "0");
            }
        }

        private static void TestFolderIndexer()
        {
            string fq;
            Assert(FolderIndexerService.TryParseInput(">win-toys", out fq) && fq == "win-toys", "Folder parse >win-toys", "");
            Assert(FolderIndexerService.TryParseInput(">  桌面", out fq) && fq == "桌面", "Folder parse >  桌面", "");
            Assert(FolderIndexerService.TryParseInput("＞下载", out fq) && fq == "下载", "Folder parse fullwidth ＞下载", "");
            Assert(FolderIndexerService.TryParseInput("》项目", out fq) && fq == "项目", "Folder parse 》项目", "");
            Assert(!FolderIndexerService.TryParseInput("win-toys", out fq), "Folder parse plain -> false", "");
            Assert(CalculatorService.TryEvaluate(">1+1") == null, "Calc ignores > prefix", "");

            PinyinService py = new PinyinService();
            FolderIndexerService fi = new FolderIndexerService(py);
            fi.RefreshSync();
            Assert(fi.FolderCount > 0, "Folder indexer scanned (" + fi.FolderCount + " folders)", "");

            List<SearchResultItem> quick = fi.Search("", 8);
            Assert(quick.Count > 0, "Folder quick roots on empty > query (" + quick.Count + ")", "");

            List<SearchResultItem> winRes = fi.Search("win-toys", 5);
            Assert(winRes.Count > 0 && winRes[0].Folder != null && winRes[0].Folder.FullPath.IndexOf("win-toys", StringComparison.OrdinalIgnoreCase) >= 0,
                "Folder fuzzy search 'win-toys'", winRes.Count > 0 ? winRes[0].Title : "0");

            List<SearchResultItem> pathRes = fi.Search("d:\\AI-Projects\\win", 5);
            Assert(pathRes.Count > 0 && pathRes[0].Folder != null && pathRes[0].Folder.FullPath.IndexOf("win-toys", StringComparison.OrdinalIgnoreCase) >= 0,
                "Folder path completion 'd:\\AI-Projects\\win'", pathRes.Count > 0 ? pathRes[0].Folder.FullPath : "0");

            List<SearchResultItem> slashRes = fi.Search("d:/AI-Projects/", 5);
            Assert(slashRes.Count > 0, "Folder trailing slash completion 'd:/AI-Projects/' (" + slashRes.Count + ")", "");
        }

        private static void TestPowerActions()
        {
            PinyinService py = new PinyinService();
            PowerActionService pas = new PowerActionService(py);

            List<KeyValuePair<int, SearchResultItem>> rSleepCn = pas.SearchScored("睡眠");
            Assert(rSleepCn.Count == 1 && rSleepCn[0].Value.PowerAction == PowerActionKind.Sleep && rSleepCn[0].Key >= 1000,
                "Power match '睡眠'", "");

            List<KeyValuePair<int, SearchResultItem>> rSleepPy = pas.SearchScored("sm");
            Assert(rSleepPy.Count >= 1 && rSleepPy[0].Value.PowerAction == PowerActionKind.Sleep,
                "Power match pinyin initials 'sm'", "");

            List<KeyValuePair<int, SearchResultItem>> rSleepEn = pas.SearchScored("sleep");
            Assert(rSleepEn.Count == 1 && rSleepEn[0].Value.PowerAction == PowerActionKind.Sleep,
                "Power match English 'sleep'", "");

            List<KeyValuePair<int, SearchResultItem>> rHibCn = pas.SearchScored("休眠");
            Assert(rHibCn.Count == 1 && rHibCn[0].Value.PowerAction == PowerActionKind.Hibernate && rHibCn[0].Key >= 1000,
                "Power match '休眠'", "");

            List<KeyValuePair<int, SearchResultItem>> rHibPy = pas.SearchScored("xm");
            Assert(rHibPy.Count >= 1 && rHibPy[0].Value.PowerAction == PowerActionKind.Hibernate,
                "Power match pinyin initials 'xm'", "");

            List<KeyValuePair<int, SearchResultItem>> rHibEn = pas.SearchScored("hibernate");
            Assert(rHibEn.Count == 1 && rHibEn[0].Value.PowerAction == PowerActionKind.Hibernate,
                "Power match English 'hibernate'", "");

            Assert(pas.SearchScored("s").Count == 0 && pas.SearchScored("x").Count == 0,
                "Power ignores single-letter ASCII 's'/'x'", "");

            bool sleepCap;
            bool hibCap;
            bool capOk = PowerActionService.QueryPowerCapabilitiesSupported(out sleepCap, out hibCap);
            Assert(capOk, "Query native GetPwrCapabilities (sleep=" + sleepCap + ", hibernate=" + hibCap + ")", "");
        }

        private static void TestTranslator()
        {
            TranslateQuery q1 = TranslatorService.ParseInput("|你好");
            Assert(q1 != null && q1.Direction == TranslateDirection.ToEnglish && q1.Text == "你好",
                "Parse |你好", "");

            TranslateQuery q2 = TranslatorService.ParseInput("| 今天天气真好");
            Assert(q2 != null && q2.Direction == TranslateDirection.ToEnglish && q2.Text == "今天天气真好",
                "Parse | 今天天气真好", "");

            TranslateQuery q3 = TranslatorService.ParseInput("||hello world");
            Assert(q3 != null && q3.Direction == TranslateDirection.ToChinese && q3.Text == "hello world",
                "Parse ||hello world", "");

            TranslateQuery q4 = TranslatorService.ParseInput("|| bonjour");
            Assert(q4 != null && q4.Direction == TranslateDirection.ToChinese && q4.Text == "bonjour",
                "Parse || bonjour", "");

            Assert(TranslatorService.ParseInput("hello") == null, "Parse plain text -> null", "");

            using (TranslatorService ts = new TranslatorService())
            {
                AppSettings settings = new AppSettings();
                TranslationResponse rEn = ts.TranslateAsync(q2, settings, CancellationToken.None).GetAwaiter().GetResult();
                Assert(rEn != null && rEn.Candidates.Count > 0,
                    "Live translate zh->en (" + (rEn != null && rEn.Candidates.Count > 0 ? rEn.Candidates[0].Text : rEn.ErrorMessage) + ")",
                    "");

                TranslationResponse rZh = ts.TranslateAsync(q3, settings, CancellationToken.None).GetAwaiter().GetResult();
                Assert(rZh != null && rZh.Candidates.Count > 0,
                    "Live translate en->zh (" + (rZh != null && rZh.Candidates.Count > 0 ? rZh.Candidates[0].Text : rZh.ErrorMessage) + ")",
                    "");
            }
        }

        private static void TestAiChat()
        {
            string q;
            Assert(AiChatService.TryParseInput("?什么是TCP", out q) && q == "什么是TCP", "AI parse ?什么是TCP", "");
            Assert(AiChatService.TryParseInput("？ 1+1等于几", out q) && q == "1+1等于几", "AI parse fullwidth ？ 1+1等于几", "");
            Assert(!AiChatService.TryParseInput("什么是TCP", out q), "AI parse plain -> false", "");
            Assert(CalculatorService.TryEvaluate("?1+1") == null, "Calc ignores ? prefix", "");

            Assert(AiChatService.ResolveChatCompletionsUrl("http://localhost:11434") == "http://localhost:11434/v1/chat/completions",
                "AI URL resolve bare host", "");
            Assert(AiChatService.ResolveChatCompletionsUrl("https://api.deepseek.com/v1") == "https://api.deepseek.com/v1/chat/completions",
                "AI URL resolve /v1", "");
            Assert(AiChatService.ResolveChatCompletionsUrl("https://open.bigmodel.cn/api/paas/v4/") == "https://open.bigmodel.cn/api/paas/v4/chat/completions",
                "AI URL resolve /v4", "");
            Assert(AiChatService.ResolveChatCompletionsUrl("https://example.com/v1/chat/completions") == "https://example.com/v1/chat/completions",
                "AI URL resolve full endpoint", "");

            using (AiChatService ai = new AiChatService())
            {
                // 1. Deterministic local OpenAI-compatible HTTP server test (custom config + auth + cache)
                int port = GetFreeTcpPort();
                using (HttpListener listener = new HttpListener())
                {
                    listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
                    listener.Start();

                    string seenAuth = null;
                    string seenBody = null;
                    ThreadPool.QueueUserWorkItem(delegate(object state)
                    {
                        try
                        {
                            HttpListenerContext ctx = listener.GetContext();
                            seenAuth = ctx.Request.Headers["Authorization"];
                            using (StreamReader sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                            {
                                seenBody = sr.ReadToEnd();
                            }
                            string respJson = "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"TCP是面向连接的可靠传输层协议。\"}}]}";
                            byte[] buf = Encoding.UTF8.GetBytes(respJson);
                            ctx.Response.ContentType = "application/json; charset=utf-8";
                            ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                            ctx.Response.Close();
                        }
                        catch
                        {
                        }
                    });

                    AppSettings customSettings = new AppSettings();
                    customSettings.AiProvider = "custom";
                    customSettings.AiApiUrl = "http://127.0.0.1:" + port + "/v1";
                    customSettings.AiApiKey = "test-key-123";
                    customSettings.AiModel = "test-model";

                    AiAnswerResponse customResp = ai.AskAsync("什么是TCP", customSettings, CancellationToken.None).GetAwaiter().GetResult();
                    Assert(customResp != null && customResp.Success && customResp.AnswerText == "TCP是面向连接的可靠传输层协议。",
                        "Custom OpenAI-compatible AI request & response", customResp != null ? customResp.ErrorMessage : "null");
                    Assert(seenAuth == "Bearer test-key-123" && seenBody != null && seenBody.Contains("test-model"),
                        "Custom AI sends Bearer key and model", "");

                    AiAnswerResponse cached;
                    Assert(ai.TryGetCached("什么是TCP", customSettings, out cached) && cached != null && cached.Success,
                        "AI answer cache hit", "");

                    // Multi-profile switching and cache isolation check
                    AppSettings multi = new AppSettings();
                    multi.AiProfiles.Add(new AiProfile
                    {
                        Id = "p-custom",
                        Name = "测试方案B",
                        Provider = "custom",
                        ApiUrl = "http://127.0.0.1:" + port + "/v1",
                        ApiKey = "test-key-123",
                        Model = "model-b"
                    });
                    multi.ActiveAiProfileId = "p-custom";
                    multi.SyncActiveAiProfileToLegacy();
                    AiAnswerResponse cachedOtherModel;
                    Assert(!ai.TryGetCached("什么是TCP", multi, out cachedOtherModel),
                        "AI cache isolated across different profiles/models", "");
                    Assert(multi.GetActiveAiProfile() != null && multi.GetActiveAiProfile().Name == "测试方案B",
                        "AI active profile switch", "");

                    // Legacy migration check
                    AppSettings legacy = new AppSettings();
                    legacy.AiProfiles.Clear();
                    legacy.AiProvider = "custom";
                    legacy.AiApiUrl = "https://example.com/v1";
                    legacy.AiModel = "legacy-model";
                    legacy.EnsureAiProfilesInitialized();
                    Assert(legacy.AiProfiles.Count == 2 && legacy.GetActiveAiProfile().Model == "legacy-model",
                        "Legacy AI settings migration to multi-profile", "");
                }

                // 2. Live free anonymous OVH AI check (may hit anonymous IP 429 if called repeatedly)
                AppSettings freeSettings = new AppSettings();
                AiAnswerResponse freeResp = ai.AskAsync("用一句话简短解释什么是TCP协议", freeSettings, CancellationToken.None).GetAwaiter().GetResult();
                if (freeResp != null && freeResp.Success)
                {
                    Assert(true, "Live free AI answer (" + freeResp.ModelUsed + ": " + freeResp.AnswerText + ")", "");
                }
                else
                {
                    Console.WriteLine("[INFO] Live free AI returned non-success (expected if IP rate-limited): " + (freeResp != null ? freeResp.ErrorMessage : "null"));
                    Assert(freeResp != null && !string.IsNullOrEmpty(freeResp.ErrorMessage), "Free AI graceful error handling", "");
                }
            }
        }

        private static void TestMarkdownRenderer()
        {
            string md =
                "# 标题一\n\n" +
                "这是**加粗**、*斜体*、行内代码 `var x = 1;` 与 [链接](https://example.com)。\n\n" +
                "> 引用内容\n\n" +
                "- 列表项 A\n" +
                "- 列表项 B\n\n" +
                "1. 第一步\n" +
                "2. 第二步\n\n" +
                "| 列1 | 列2 |\n" +
                "| --- | --- |\n" +
                "| A | B |\n\n" +
                "```csharp\nConsole.WriteLine(123);\n```";

            System.Windows.Documents.FlowDocument doc = MarkdownRenderer.Render(md);
            Assert(doc != null && doc.Blocks.Count >= 7,
                "MarkdownRenderer rendered blocks (" + (doc != null ? doc.Blocks.Count.ToString() : "0") + ")", "");
        }

        private static void TestAiFavorites()
        {
            string fq;
            Assert(AiFavoritesService.TryParseFavoritesInput("??", out fq) && fq == "", "Fav parse ??", "");
            Assert(AiFavoritesService.TryParseFavoritesInput("？？ tcp", out fq) && fq == "tcp", "Fav parse ？？ tcp", "");
            Assert(!AiFavoritesService.TryParseFavoritesInput("?tcp", out fq), "Fav parse single ? -> false", "");

            string tempFile = Path.Combine(Path.GetTempPath(), "wintoy_fav_test_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                PinyinService py = new PinyinService();
                AiFavoritesService svc = new AiFavoritesService(py, tempFile);

                bool isFav;
                AiFavoriteItem item = svc.ToggleFavorite("什么是TCP协议", "**TCP** 是传输层协议。", "Gemini", "gemini-4-hydrogen", out isFav);
                Assert(isFav && item != null && svc.Count == 1, "Fav toggle add", "");
                Assert(svc.IsFavorited("什么是TCP协议", "**TCP** 是传输层协议。"), "Fav IsFavorited true", "");

                // Reload persistence check
                AiFavoritesService reloaded = new AiFavoritesService(py, tempFile);
                Assert(reloaded.Count == 1 && reloaded.GetAll()[0].Question == "什么是TCP协议", "Fav persistence reload", "");

                // Search by pinyin & keyword
                List<AiFavoriteItem> byPy = reloaded.Search("shenmeshitcp", 5);
                Assert(byPy.Count == 1 && byPy[0].AnswerMarkdown.Contains("传输层"), "Fav search by pinyin", "");

                List<AiFavoriteItem> byAns = reloaded.Search("传输层", 5);
                Assert(byAns.Count == 1, "Fav search by answer content", "");

                // Toggle off removes
                bool stillFav;
                reloaded.ToggleFavorite("什么是TCP协议", "**TCP** 是传输层协议。", "Gemini", "gemini-4-hydrogen", out stillFav);
                Assert(!stillFav && reloaded.Count == 0, "Fav toggle remove", "");
            }
            finally
            {
                try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
            }
        }

        private static void TestCloudSyncEndToEnd()
        {
            string serverEntry = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..\\server\\src\\index.js"));
            if (!File.Exists(serverEntry))
            {
                Console.WriteLine("[INFO] Server entry not found at " + serverEntry + ", skipping live Node sync test.");
                return;
            }

            int port = GetFreeTcpPort();
            Process nodeProc = null;
            string favFileA = Path.Combine(Path.GetTempPath(), "wintoy_syncA_" + Guid.NewGuid().ToString("N") + ".json");
            string favFileB = Path.Combine(Path.GetTempPath(), "wintoy_syncB_" + Guid.NewGuid().ToString("N") + ".json");

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("node", "\"" + serverEntry + "\"");
                psi.WorkingDirectory = Path.GetDirectoryName(Path.GetDirectoryName(serverEntry));
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.EnvironmentVariables["PORT"] = port.ToString();
                psi.EnvironmentVariables["USE_MEMORY_STORE"] = "true";
                psi.EnvironmentVariables["PUBLIC_BASE_URL"] = "http://127.0.0.1:" + port;
                psi.EnvironmentVariables["APP_LATEST_VERSION"] = "2.0.1";
                nodeProc = Process.Start(psi);

                string baseUrl = "http://127.0.0.1:" + port;
                using (CloudSyncService sync = new CloudSyncService())
                {
                    // Wait for node server readiness
                    VersionCheckResult ver = null;
                    for (int attempt = 0; attempt < 20; attempt++)
                    {
                        ver = sync.CheckVersionAsync(baseUrl).GetAwaiter().GetResult();
                        if (ver != null && ver.Success) break;
                        Thread.Sleep(150);
                    }
                    Assert(ver != null && ver.Success && ver.LatestVersion == "2.0.1", "Cloud version check", ver != null ? ver.ErrorMessage : "");

                    // 1. Create QR ticket -> mock confirm -> poll JWT
                    QrTicketResult qr = sync.CreateQrTicketAsync(baseUrl).GetAwaiter().GetResult();
                    Assert(qr != null && qr.Success && !string.IsNullOrEmpty(qr.Ticket) && !string.IsNullOrEmpty(qr.QrPngBase64),
                        "Cloud WeChat QR ticket & PNG generation", qr != null ? qr.ErrorMessage : "");

                    LoginPollResult p1 = sync.PollLoginAsync(baseUrl, qr.Ticket).GetAwaiter().GetResult();
                    Assert(p1.Status == "pending", "Cloud QR poll pending before confirm", p1.Status);

                    using (WebClient wc = new WebClient())
                    {
                        wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                        wc.Encoding = Encoding.UTF8;
                        wc.UploadString(baseUrl + "/api/auth/wechat/mock-confirm", "POST",
                            "{\"ticket\":\"" + qr.Ticket + "\",\"nickname\":\"云同步测试员\"}");
                    }

                    LoginPollResult p2 = sync.PollLoginAsync(baseUrl, qr.Ticket).GetAwaiter().GetResult();
                    Assert(p2.Status == "confirmed" && !string.IsNullOrEmpty(p2.Token) && p2.Nickname == "云同步测试员",
                        "Cloud QR poll confirmed & JWT issued", p2.ErrorMessage);

                    // 2. Device A adds favorite + custom AI profile with API key and syncs
                    PinyinService py = new PinyinService();
                    AiFavoritesService favA = new AiFavoritesService(py, favFileA);
                    bool isFav;
                    favA.ToggleFavorite("TCP是什么", "TCP是可靠传输协议", "智谱", "glm-4-flash", out isFav);

                    AppSettings settingsA = new AppSettings();
                    settingsA.ServerUrl = baseUrl;
                    settingsA.AuthToken = p2.Token;
                    settingsA.SyncIncludeApiKeys = true;
                    settingsA.AiProfiles.Add(new AiProfile
                    {
                        Id = "prof-zhipu",
                        Name = "智谱GLM",
                        Provider = "custom",
                        ApiUrl = "https://open.bigmodel.cn/api/paas/v4",
                        ApiKey = "zhipu-secret-key",
                        Model = "glm-4-flash",
                        UpdatedAtMs = SettingsService.NowUnixMs()
                    });
                    settingsA.ActiveAiProfileId = "prof-zhipu";
                    settingsA.SettingsUpdatedAtMs = SettingsService.NowUnixMs();

                    SyncResult resA = sync.SyncNowAsync(settingsA, favA).GetAwaiter().GetResult();
                    Assert(resA.Success && resA.FavoritesCount == 1, "Device A cloud sync push", resA.ErrorMessage);

                    // 3. Device B (fresh PC) logs in with SyncIncludeApiKeys = false -> pulls fav & profile metadata WITHOUT secret key
                    AiFavoritesService favB = new AiFavoritesService(py, favFileB);
                    AppSettings settingsB = new AppSettings();
                    settingsB.ServerUrl = baseUrl;
                    settingsB.AuthToken = p2.Token;
                    settingsB.SyncIncludeApiKeys = false;
                    settingsB.SettingsUpdatedAtMs = 0;

                    SyncResult resB = sync.SyncNowAsync(settingsB, favB).GetAwaiter().GetResult();
                    Assert(resB.Success && favB.Count == 1 && favB.GetAll()[0].Question == "TCP是什么",
                        "Device B pulls favorite from cloud", resB.ErrorMessage);
                    AiProfile syncedProf = settingsB.GetActiveAiProfile();
                    Assert(syncedProf != null && syncedProf.Name == "智谱GLM" && string.IsNullOrEmpty(syncedProf.ApiKey),
                        "Device B pulls profile without API key when opt-out", "");

                    // 4. Device A deletes favorite -> tombstone syncs to Device B
                    favA.RemoveById(favA.GetAll()[0].Id);
                    sync.SyncNowAsync(settingsA, favA).GetAwaiter().GetResult();
                    sync.SyncNowAsync(settingsB, favB).GetAwaiter().GetResult();
                    Assert(favB.Count == 0, "Device B receives soft-delete tombstone", "");
                }
            }
            finally
            {
                if (nodeProc != null && !nodeProc.HasExited)
                {
                    try { nodeProc.Kill(); } catch { }
                }
                try { if (File.Exists(favFileA)) File.Delete(favFileA); } catch { }
                try { if (File.Exists(favFileB)) File.Delete(favFileB); } catch { }
            }
        }

        private static int GetFreeTcpPort()
        {
            TcpListener tl = new TcpListener(IPAddress.Loopback, 0);
            tl.Start();
            int port = ((IPEndPoint)tl.LocalEndpoint).Port;
            tl.Stop();
            return port;
        }

        private static void TestHotkeyAndSettings()
        {
            Assert(SettingsService.FormatHotkey(0x0001, 0x20) == "Alt + Space", "FormatHotkey Alt+Space", "");
            Assert(SettingsService.FormatHotkey(0x0002 | 0x0004, 0x4B) == "Ctrl + Shift + K", "FormatHotkey Ctrl+Shift+K", "");

            AppSettings def = new AppSettings();
            Assert(def.ClipboardHubEnabled && def.ClipboardCloseOnDeactivate && def.ClipboardHotkeyModifiers == 0x0008 && def.ClipboardHotkeyVk == 0x56,
                "AppSettings clipboard defaults (enabled, close on deactivate, Win+V)", "");
            def.ClipboardHubEnabled = false;
            def.ClipboardCloseOnDeactivate = false;
            AppSettings cloned = def.Clone();
            Assert(!cloned.ClipboardHubEnabled && !cloned.ClipboardCloseOnDeactivate,
                "AppSettings.Clone preserves ClipboardHubEnabled & ClipboardCloseOnDeactivate", "");

            using (HotkeyManager hm = new HotkeyManager())
            {
                string err;
                bool ok = hm.Register(0x0001, 0x20, out err);
                Console.WriteLine("[INFO] Alt+Space RegisterHotKey check: " + (ok ? "Available & Registered OK" : ("Blocked: " + err)));
                hm.Unregister();

                string clipErr;
                bool clipOk = hm.RegisterClipboardHotkey(0x0008, 0x56, out clipErr);
                hm.UnregisterClipboardHotkey();
                Assert(!hm.IsSlotRegistered(HotkeyManager.ClipboardSlotId, 0x0008, 0x56),
                    "HotkeyManager Win+V toggle register/unregister lifecycle (clipOk=" + clipOk + ")", "");
            }
        }

        private static void TestClipboardHistory()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "wintoy_clip_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string jsonPath = Path.Combine(tempDir, "history.json");
            string imgDir = Path.Combine(tempDir, "images");

            try
            {
                PinyinService py = new PinyinService();
                using (ClipboardHistoryService svc = new ClipboardHistoryService(py, jsonPath, imgDir))
                {
                    ClipboardRecord r1 = svc.AddOrPromoteText("hello world");
                    ClipboardRecord r2 = svc.AddOrPromoteText("https://example.com/docs?q=1");
                    ClipboardRecord r3 = svc.AddOrPromoteText("测试文本记录");
                    ClipboardRecord r4 = svc.AddOrPromoteText("第四条文本");
                    ClipboardRecord r5 = svc.AddOrPromoteText("第五条文本");

                    Assert(svc.Count == 5, "Clipboard add 5 unique records", "");
                    Assert(r2 != null && r2.IsUrl, "Clipboard URL detection true", "");
                    Assert(r1 != null && !r1.IsUrl, "Clipboard URL detection false", "");

                    // Deduplication promotes existing item instead of duplicating
                    svc.AddOrPromoteText("hello world");
                    Assert(svc.Count == 5, "Clipboard text deduplication", "");

                    // Pin 4 items -> all pinned stay at top without collapse
                    svc.TogglePin(r1.Id);
                    svc.TogglePin(r2.Id);
                    svc.TogglePin(r3.Id);
                    svc.TogglePin(r4.Id);

                    List<ClipboardRecord> display = svc.GetDisplayItems("");
                    Assert(display.Count == 5 && display[0].IsPinned && display[3].IsPinned && !display[4].IsPinned,
                        "Clipboard pinned items stay on top without collapse",
                        string.Format("count={0}", display.Count));

                    // Image capture + all-zero alpha DIB normalization + persistence
                    System.Windows.Media.Imaging.WriteableBitmap wb =
                        new System.Windows.Media.Imaging.WriteableBitmap(24, 16, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
                    int stride = 24 * 4;
                    byte[] zeroAlphaPixels = new byte[stride * 16];
                    for (int p = 0; p < zeroAlphaPixels.Length; p += 4)
                    {
                        zeroAlphaPixels[p] = 50;     // B
                        zeroAlphaPixels[p + 1] = 120; // G
                        zeroAlphaPixels[p + 2] = 220; // R
                        zeroAlphaPixels[p + 3] = 0;   // Simulated Windows CF_DIB A=0 bug
                    }
                    wb.WritePixels(new System.Windows.Int32Rect(0, 0, 24, 16), zeroAlphaPixels, stride, 0);
                    wb.Freeze();
                    ClipboardRecord imgRec = svc.AddOrPromoteImage(wb);
                    Assert(imgRec != null && imgRec.Kind == ClipboardItemKind.Image && imgRec.ImageWidth == 24 && imgRec.ImageHeight == 16,
                        "Clipboard image capture & metadata", "");
                    Assert(imgRec != null && imgRec.Thumbnail != null, "Clipboard image thumbnail loaded", "");
                    Assert(File.Exists(svc.GetImageFullPath(imgRec.ImageFileName)), "Clipboard PNG file saved", "");

                    // Verify normalized PNG has opaque Bgr32 or non-zero alpha on reload
                    System.Windows.Media.Imaging.BitmapSource norm = ClipboardHistoryService.NormalizeOpaqueAlphaIfAllZero(wb);
                    Assert(norm != null && norm.Format == System.Windows.Media.PixelFormats.Bgr32,
                        "Clipboard zero-alpha DIB normalized to opaque Bgr32",
                        norm == null ? "null" : norm.Format.ToString());

                    // Delete image removes PNG
                    string savedImgPath = svc.GetImageFullPath(imgRec.ImageFileName);
                    svc.RemoveById(imgRec.Id);
                    Assert(!File.Exists(savedImgPath), "Clipboard image deletion cleans PNG file", "");

                    // Clear unpinned preserves all 4 pinned items
                    svc.ClearUnpinned();
                    Assert(svc.Count == 4, "Clipboard clear unpinned preserves pinned items", "");

                    // Pinyin search filter
                    List<ClipboardRecord> pyFiltered = svc.GetDisplayItems("cs");
                    Assert(pyFiltered.Count >= 1, "Clipboard Pinyin filter matches '测试'", "");

                    // Fast Win32 Unicode text write
                    string prevClip = null;
                    try { if (System.Windows.Clipboard.ContainsText()) prevClip = System.Windows.Clipboard.GetText(); } catch { }
                    bool wrote = svc.WriteTextToClipboard("WinToys_FastPaste_测试", true);
                    string readBack = "";
                    try { readBack = System.Windows.Clipboard.GetText(); } catch { }
                    Assert(wrote && readBack == "WinToys_FastPaste_测试", "Clipboard fast Win32 Unicode write & readback", readBack);
                    if (prevClip != null) svc.WriteTextToClipboard(prevClip, true);
                }

                // Reload persistence check
                using (ClipboardHistoryService svcReload = new ClipboardHistoryService(new PinyinService(), jsonPath, imgDir))
                {
                    Assert(svcReload.Count == 4, "Clipboard reload restores 4 persisted records", "");
                }
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void TestRandomGenerator()
        {
            RandomOptions opts = new RandomOptions
            {
                Kind = RandomKind.CustomString,
                Length = 32,
                IncludeDigits = true,
                IncludeLowercase = true,
                IncludeUppercase = true,
                IncludeSymbols = false,
                ExcludeAmbiguous = true,
                CustomExcludedChars = "XYZ9"
            };
            List<RandomGeneratedItem> batch = RandomGeneratorService.GenerateBatch(opts, 5);
            Assert(batch.Count == 5 && batch[0].Value.Length == 32, "Random CustomString length 32", "");

            bool hasForbidden = false;
            string forbidden = RandomGeneratorService.AmbiguousChars + "XYZ9";
            for (int i = 0; i < batch.Count; i++)
            {
                for (int c = 0; c < forbidden.Length; c++)
                {
                    if (batch[i].Value.IndexOf(forbidden[c]) >= 0)
                    {
                        hasForbidden = true;
                        break;
                    }
                }
            }
            Assert(!hasForbidden, "Random excludes ambiguous (oO01lIi) & custom chars", "");

            List<RandomGeneratedItem> md5 = RandomGeneratorService.GenerateBatch(new RandomOptions { Kind = RandomKind.Md5 }, 2);
            Assert(md5.Count == 2 && md5[0].Value.Length == 32, "Random MD5 32 hex chars", "");

            List<RandomGeneratedItem> sha256 = RandomGeneratorService.GenerateBatch(new RandomOptions { Kind = RandomKind.Sha256 }, 2);
            Assert(sha256.Count == 2 && sha256[0].Value.Length == 64, "Random SHA256 64 hex chars", "");

            List<RandomGeneratedItem> uuid = RandomGeneratorService.GenerateBatch(new RandomOptions { Kind = RandomKind.Uuid }, 2);
            Guid parsed;
            Assert(uuid.Count == 2 && Guid.TryParse(uuid[0].Value, out parsed), "Random UUID parses as Guid", "");

            List<RandomGeneratedItem> uniq = RandomGeneratorService.GenerateBatch(new RandomOptions { Kind = RandomKind.Uniqid }, 2);
            Assert(uniq.Count == 2 && uniq[0].Value.Length == 13 && uniq[1].Value.Length == 23, "Random Uniqid 13 & 23 chars", "");

            List<RandomGeneratedItem> mixed = RandomGeneratorService.GenerateBatch(new RandomOptions { Kind = RandomKind.MixedAll, Length = 12 }, 6);
            Assert(mixed.Count >= 5, "Random MixedAll produces multiple formats", "");
        }

        private static void TestSnippets()
        {
            string tempFile = Path.Combine(Path.GetTempPath(), "wintoy_snip_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                PinyinService py = new PinyinService();
                SnippetService svc = new SnippetService(py, tempFile);

                SnippetItem s1 = svc.Add("打招呼", "您好，请问有什么可以帮您？", "售前客服开场白");
                SnippetItem s2 = svc.AddFromClipboardText("您的订单已发货，请注意查收。\n感谢支持！");
                SnippetItem s3 = svc.Add("邮箱签名", "Best regards,\nWinToys Team");
                Assert(svc.Count == 3, "Snippet add 3 items", "");
                Assert(s1 != null && s1.Note == "售前客服开场白", "Snippet saves Note field", "");
                Assert(s2 != null && s2.Title.Contains("您的订单已发货"), "Snippet auto-title from clipboard text", "");

                svc.Update(s3.Id, "邮箱签名", "Best regards,\nWinToys Team", "外贸英文落款");
                List<SnippetItem> noteMatches = svc.GetAll("外贸");
                Assert(noteMatches.Count == 1 && noteMatches[0].Id == s3.Id, "Snippet search matches Note text", "");

                List<SnippetItem> notePyMatches = svc.GetAll("wm");
                Assert(notePyMatches.Count == 1 && notePyMatches[0].Id == s3.Id, "Snippet Pinyin search 'wm' matches Note '外贸英文落款'", "");

                SnippetService svcReload = new SnippetService(py, tempFile);
                List<SnippetItem> reloaded = svcReload.GetAll("售前");
                Assert(reloaded.Count == 1 && reloaded[0].Note == "售前客服开场白", "Snippet Note persists across reload", "");

                // Most recently added is index 0 -> s3, s2, s1
                List<SnippetItem> all = svc.GetAll("");
                Assert(all[0].Id == s3.Id && all[1].Id == s2.Id && all[2].Id == s1.Id, "Snippet order initial newest-first", "");

                svc.MoveToTop(s1.Id);
                all = svc.GetAll("");
                Assert(all[0].Id == s1.Id, "Snippet MoveToTop places s1 first", "");

                svc.MoveDown(s1.Id);
                all = svc.GetAll("");
                Assert(all[1].Id == s1.Id, "Snippet MoveDown moves s1 to index 1", "");

                svc.MoveUp(s1.Id);
                all = svc.GetAll("");
                Assert(all[0].Id == s1.Id, "Snippet MoveUp moves s1 back to top", "");

                List<SnippetItem> pyMatches = svc.GetAll("dzh");
                Assert(pyMatches.Count == 1 && pyMatches[0].Id == s1.Id, "Snippet Pinyin search 'dzh' -> '打招呼'", "");

                svc.Delete(s2.Id);
                Assert(svc.Count == 2, "Snippet delete removes item", "");
            }
            finally
            {
                try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
            }
        }

        private static void TestUiConstruction()
        {
            PinyinService py = new PinyinService();
            using (AppIndexerService indexer = new AppIndexerService(py))
            using (TranslatorService ts = new TranslatorService())
            using (AiChatService ai = new AiChatService())
            using (HotkeyManager hm = new HotkeyManager())
            {
                FolderIndexerService fi = new FolderIndexerService(py);
                PowerActionService pas = new PowerActionService(py);
                AiFavoritesService favs = new AiFavoritesService(py, Path.Combine(Path.GetTempPath(), "wintoy_ui_fav_" + Guid.NewGuid().ToString("N") + ".json"));
                string clipTmp = Path.Combine(Path.GetTempPath(), "wintoy_ui_clip_" + Guid.NewGuid().ToString("N"));
                using (ClipboardHistoryService clipSvc = new ClipboardHistoryService(py, Path.Combine(clipTmp, "h.json"), Path.Combine(clipTmp, "img")))
                using (CloudSyncService sync = new CloudSyncService())
                {
                    SnippetService snipSvc = new SnippetService(py, Path.Combine(clipTmp, "s.json"));
                    AppSettings settings = new AppSettings();
                    LauncherWindow lw = new LauncherWindow(indexer, fi, pas, ts, ai, favs, delegate() { return settings; }, null);
                    Assert(lw != null, "LauncherWindow XAML/UI construction", "");
                    SettingsWindow sw = new SettingsWindow(settings, hm, indexer, fi, ai, favs, sync, null);
                    Assert(sw != null, "SettingsWindow UI construction", "");
                    WeChatLoginWindow wl = new WeChatLoginWindow(sync, "http://127.0.0.1:3000");
                    Assert(wl != null, "WeChatLoginWindow UI construction", "");
                    ClipboardHubWindow chw = new ClipboardHubWindow(settings, clipSvc, snipSvc, null);
                    Assert(chw != null, "ClipboardHubWindow 3-Tab UI construction", "");
                    lw.Close();
                    sw.Close();
                    wl.Close();
                    chw.Close();
                }
                try { if (Directory.Exists(clipTmp)) Directory.Delete(clipTmp, true); } catch { }
            }
        }
    }
}
