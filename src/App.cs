using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using WinToys.Models;
using WinToys.Services;
using WinToys.UI;
using Forms = System.Windows.Forms;

namespace WinToys
{
    public sealed class AppController : IDisposable
    {
        private AppSettings _settings;
        private PinyinService _pinyin;
        private AppIndexerService _indexer;
        private FolderIndexerService _folderIndexer;
        private PowerActionService _powerActions;
        private TranslatorService _translator;
        private AiChatService _aiChat;
        private AiFavoritesService _aiFavorites;
        private CloudSyncService _cloudSync;
        private ClipboardHistoryService _clipboardHistory;
        private SnippetService _snippets;
        private HotkeyManager _hotkeyManager;
        private LauncherWindow _launcher;
        private ClipboardHubWindow _clipboardHub;
        private SettingsWindow _settingsWindow;
        private Timer _autoSyncDebounceTimer;

        private Forms.NotifyIcon _trayIcon;
        private Forms.ToolStripMenuItem _openMenuItem;
        private Forms.ToolStripMenuItem _openClipboardMenuItem;
        private Forms.ToolStripMenuItem _autoStartMenuItem;
        private EventWaitHandle _wakeEvent;
        private Thread _wakeListenerThread;
        private volatile bool _exiting;

        public void Start(bool showImmediately)
        {
            _settings = SettingsService.Load();
            _pinyin = new PinyinService();
            _indexer = new AppIndexerService(_pinyin);
            _folderIndexer = new FolderIndexerService(_pinyin);
            _powerActions = new PowerActionService(_pinyin);
            _translator = new TranslatorService();
            _aiChat = new AiChatService();
            _aiFavorites = new AiFavoritesService(_pinyin);
            _cloudSync = new CloudSyncService();
            _clipboardHistory = new ClipboardHistoryService(_pinyin);
            _clipboardHistory.MaxUnpinnedCount = _settings.MaxClipboardHistory;
            _snippets = new SnippetService(_pinyin);
            _hotkeyManager = new HotkeyManager();

            _aiFavorites.FavoritesChanged += delegate()
            {
                if (_settings != null && _settings.IsLoggedIn && _settings.AutoSyncEnabled)
                {
                    ScheduleAutoSync(2500);
                }
            };

            _launcher = new LauncherWindow(
                _indexer,
                _folderIndexer,
                _powerActions,
                _translator,
                _aiChat,
                _aiFavorites,
                delegate() { return _settings; },
                OpenSettings);

            _clipboardHub = new ClipboardHubWindow(
                _settings,
                _clipboardHistory,
                _snippets,
                delegate() { SettingsService.Save(_settings); });

            _hotkeyManager.HotkeyPressed += delegate()
            {
                if (_launcher != null)
                {
                    _launcher.Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        if (_clipboardHub != null && _clipboardHub.IsVisible)
                        {
                            _clipboardHub.HideHub();
                        }
                        _launcher.ToggleVisibility();
                    }));
                }
            };

            _hotkeyManager.ClipboardHotkeyPressed += delegate()
            {
                if (_clipboardHub != null)
                {
                    _clipboardHub.Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        if (_launcher != null && _launcher.IsVisible)
                        {
                            _launcher.Hide();
                        }
                        _clipboardHub.ToggleVisibility();
                    }));
                }
            };

            string hkErr;
            bool hkOk = _hotkeyManager.Register(_settings.HotkeyModifiers, _settings.HotkeyVk, out hkErr);

            string clipHkErr = null;
            bool clipHkOk = true;
            if (_settings.ClipboardHubEnabled)
            {
                clipHkOk = _hotkeyManager.RegisterClipboardHotkey(_settings.ClipboardHotkeyModifiers, _settings.ClipboardHotkeyVk, out clipHkErr);
            }

            _clipboardHistory.StartListening();

            SetupTrayIcon();
            StartWakeListener();

            // Scan Desktop, Start Menu, and common folders asynchronously on startup
            _indexer.RefreshAsync();
            _folderIndexer.RefreshAsync();

            if (_settings.IsLoggedIn && _settings.AutoSyncEnabled)
            {
                ScheduleAutoSync(1500);
            }

            if (!hkOk || !clipHkOk)
            {
                string combinedErr = !hkOk ? hkErr : clipHkErr;
                _trayIcon.ShowBalloonTip(
                    4000,
                    "WinToys 快捷键冲突",
                    combinedErr ?? "无法注册全局快捷键，请右键托盘图标进入设置更换快捷键。",
                    Forms.ToolTipIcon.Warning);
            }
            else if (showImmediately)
            {
                _launcher.ShowLauncher();
            }
            else
            {
                string hkText = SettingsService.FormatHotkey(_settings.HotkeyModifiers, _settings.HotkeyVk);
                if (_settings.ClipboardHubEnabled)
                {
                    string clipHkText = SettingsService.FormatHotkey(_settings.ClipboardHotkeyModifiers, _settings.ClipboardHotkeyVk);
                    ToastWindow.ShowMessage("WinToys 已启动，按 " + hkText + " 调出输入框，" + clipHkText + " 调出剪贴板");
                }
                else
                {
                    ToastWindow.ShowMessage("WinToys 已启动，按 " + hkText + " 调出输入框");
                }
            }
        }

        private void SetupTrayIcon()
        {
            _trayIcon = new Forms.NotifyIcon();
            _trayIcon.Icon = LoadAppIcon();
            UpdateTrayTooltip();

            Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();

            _openMenuItem = new Forms.ToolStripMenuItem();
            _openMenuItem.Click += delegate(object s, EventArgs e)
            {
                _launcher.Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _launcher.ShowLauncher();
                }));
            };
            menu.Items.Add(_openMenuItem);

            _openClipboardMenuItem = new Forms.ToolStripMenuItem();
            _openClipboardMenuItem.Click += delegate(object s, EventArgs e)
            {
                if (_clipboardHub != null)
                {
                    _clipboardHub.Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        _clipboardHub.ShowHub();
                    }));
                }
            };
            menu.Items.Add(_openClipboardMenuItem);
            UpdateOpenMenuText();

            Forms.ToolStripMenuItem favMenuItem = new Forms.ToolStripMenuItem("AI 收藏夹 (??)");
            favMenuItem.Click += delegate(object s, EventArgs e)
            {
                _launcher.Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _launcher.ShowFavorites();
                }));
            };
            menu.Items.Add(favMenuItem);

            Forms.ToolStripMenuItem syncMenuItem = new Forms.ToolStripMenuItem("立即同步云端数据");
            syncMenuItem.Click += delegate(object s, EventArgs e)
            {
                if (!_settings.IsLoggedIn)
                {
                    ToastWindow.ShowMessage("请先在设置中扫码登录微信账号");
                    _launcher.Dispatcher.BeginInvoke(new Action(OpenSettings));
                    return;
                }
                ToastWindow.ShowMessage("正在同步云端数据...");
                RunSyncAsync(true);
            };
            menu.Items.Add(syncMenuItem);

            Forms.ToolStripMenuItem settingsItem = new Forms.ToolStripMenuItem("设置...");
            settingsItem.Click += delegate(object s, EventArgs e)
            {
                _launcher.Dispatcher.BeginInvoke(new Action(OpenSettings));
            };
            menu.Items.Add(settingsItem);

            Forms.ToolStripMenuItem refreshItem = new Forms.ToolStripMenuItem("刷新应用与文件夹索引");
            refreshItem.Click += delegate(object s, EventArgs e)
            {
                ToastWindow.ShowMessage("正在后台刷新应用与文件夹索引...");
                _indexer.RefreshAsync();
                _folderIndexer.RefreshAsync();
            };
            menu.Items.Add(refreshItem);

            _autoStartMenuItem = new Forms.ToolStripMenuItem("开机自动运行");
            _autoStartMenuItem.Checked = _settings.AutoStart;
            _autoStartMenuItem.Click += delegate(object s, EventArgs e)
            {
                bool next = !_autoStartMenuItem.Checked;
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                if (SettingsService.SetAutoStart(next, exePath))
                {
                    _settings.AutoStart = next;
                    _autoStartMenuItem.Checked = next;
                    SettingsService.Save(_settings);
                    ToastWindow.ShowMessage(next ? "已开启开机自动运行" : "已关闭开机自动运行");
                }
                else
                {
                    ToastWindow.ShowMessage("修改开机启动设置失败");
                }
            };
            menu.Items.Add(_autoStartMenuItem);

            Forms.ToolStripMenuItem powerMenu = new Forms.ToolStripMenuItem("系统电源");
            Forms.ToolStripMenuItem sleepItem = new Forms.ToolStripMenuItem("睡眠");
            sleepItem.Click += delegate(object s, EventArgs e)
            {
                PowerActionService.ExecuteAsync(PowerActionKind.Sleep, delegate(string err)
                {
                    ToastWindow.ShowMessage(err);
                });
            };
            Forms.ToolStripMenuItem hibernateItem = new Forms.ToolStripMenuItem("休眠");
            hibernateItem.Click += delegate(object s, EventArgs e)
            {
                PowerActionService.ExecuteAsync(PowerActionKind.Hibernate, delegate(string err)
                {
                    ToastWindow.ShowMessage(err);
                });
            };
            powerMenu.DropDownItems.Add(sleepItem);
            powerMenu.DropDownItems.Add(hibernateItem);
            menu.Items.Add(powerMenu);

            menu.Items.Add(new Forms.ToolStripSeparator());

            Forms.ToolStripMenuItem exitItem = new Forms.ToolStripMenuItem("退出");
            exitItem.Click += delegate(object s, EventArgs e)
            {
                ExitApplication();
            };
            menu.Items.Add(exitItem);

            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.MouseClick += delegate(object s, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left)
                {
                    _launcher.Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        _launcher.ToggleVisibility();
                    }));
                }
            };
            _trayIcon.Visible = true;
        }

        private void OpenSettings()
        {
            if (_settingsWindow != null && _settingsWindow.IsVisible)
            {
                _settingsWindow.Activate();
                return;
            }

            _settingsWindow = new SettingsWindow(
                _settings,
                _hotkeyManager,
                _indexer,
                _folderIndexer,
                _aiChat,
                _aiFavorites,
                _cloudSync,
                delegate(AppSettings updated)
                {
                    _settings = updated.Clone();
                    if (_clipboardHub != null)
                    {
                        _clipboardHub.UpdateSettings(_settings);
                    }
                    UpdateTrayTooltip();
                    UpdateOpenMenuText();
                    if (_autoStartMenuItem != null)
                    {
                        _autoStartMenuItem.Checked = _settings.AutoStart;
                    }
                    if (_settings.IsLoggedIn && _settings.AutoSyncEnabled)
                    {
                        ScheduleAutoSync(1200);
                    }
                });
            _settingsWindow.Closed += delegate(object s, EventArgs e)
            {
                _settingsWindow = null;
            };
            _settingsWindow.Show();
            _settingsWindow.Activate();
        }

        private void ScheduleAutoSync(int delayMs)
        {
            if (_exiting) return;
            if (_autoSyncDebounceTimer == null)
            {
                _autoSyncDebounceTimer = new Timer(delegate(object state)
                {
                    RunSyncAsync(false);
                }, null, delayMs, Timeout.Infinite);
            }
            else
            {
                _autoSyncDebounceTimer.Change(delayMs, Timeout.Infinite);
            }
        }

        private void RunSyncAsync(bool showToastOnResult)
        {
            if (_exiting || _cloudSync == null || _settings == null || !_settings.IsLoggedIn) return;
            AppSettings snapshot = _settings.Clone();

            System.Threading.Tasks.Task.Run(async delegate()
            {
                SyncResult res = await _cloudSync.SyncNowAsync(snapshot, _aiFavorites).ConfigureAwait(false);
                if (_exiting) return;

                if (res.Success)
                {
                    _launcher.Dispatcher.Invoke(new Action(delegate()
                    {
                        _settings = snapshot.Clone();
                        if (_clipboardHub != null)
                        {
                            _clipboardHub.UpdateSettings(_settings);
                        }
                        if (res.HotkeyChanged && _hotkeyManager != null)
                        {
                            string dummy;
                            _hotkeyManager.Register(_settings.HotkeyModifiers, _settings.HotkeyVk, out dummy);
                            UpdateTrayTooltip();
                            UpdateOpenMenuText();
                        }
                        if (showToastOnResult)
                        {
                            ToastWindow.ShowMessage(string.Format("云端同步完成：{0} 条收藏 · {1} 个 AI 配置", res.FavoritesCount, res.ProfilesCount));
                        }
                    }));
                }
                else if (res.Unauthorized)
                {
                    _launcher.Dispatcher.Invoke(new Action(delegate()
                    {
                        _settings.AuthToken = "";
                        SettingsService.Save(_settings);
                        ToastWindow.ShowMessage("微信登录状态已过期，请前往设置重新扫码登录");
                    }));
                }
                else if (showToastOnResult)
                {
                    ToastWindow.ShowMessage("同步失败: " + (res.ErrorMessage ?? "未知错误"));
                }
            });
        }

        private void UpdateTrayTooltip()
        {
            if (_trayIcon == null) return;
            string hk = SettingsService.FormatHotkey(_settings.HotkeyModifiers, _settings.HotkeyVk);
            string tip = "WinToys (" + hk + ")";
            _trayIcon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        }

        private void UpdateOpenMenuText()
        {
            if (_openMenuItem != null)
            {
                string hk = SettingsService.FormatHotkey(_settings.HotkeyModifiers, _settings.HotkeyVk);
                _openMenuItem.Text = "打开输入框 (" + hk + ")";
            }
            if (_openClipboardMenuItem != null)
            {
                if (_settings.ClipboardHubEnabled)
                {
                    string chk = SettingsService.FormatHotkey(_settings.ClipboardHotkeyModifiers, _settings.ClipboardHotkeyVk);
                    _openClipboardMenuItem.Text = "剪贴板中心 (" + chk + ")";
                }
                else
                {
                    _openClipboardMenuItem.Text = "剪贴板中心 (未接管快捷键)";
                }
            }
        }

        private void StartWakeListener()
        {
            try
            {
                _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.WakeEventName);
                _wakeListenerThread = new Thread(delegate()
                {
                    while (!_exiting)
                    {
                        try
                        {
                            if (_wakeEvent.WaitOne(500) && !_exiting)
                            {
                                _launcher.Dispatcher.BeginInvoke(new Action(delegate()
                                {
                                    _launcher.ShowLauncher();
                                }));
                            }
                        }
                        catch
                        {
                            if (_exiting) break;
                        }
                    }
                });
                _wakeListenerThread.IsBackground = true;
                _wakeListenerThread.Start();
            }
            catch
            {
            }
        }

        private static Icon LoadAppIcon()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string[] names = asm.GetManifestResourceNames();
                for (int i = 0; i < names.Length; i++)
                {
                    if (names[i].EndsWith("WinToys.ico", StringComparison.OrdinalIgnoreCase))
                    {
                        using (Stream stream = asm.GetManifestResourceStream(names[i]))
                        {
                            if (stream != null) return new Icon(stream);
                        }
                    }
                }

                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                Icon associated = Icon.ExtractAssociatedIcon(exePath);
                if (associated != null) return associated;
            }
            catch
            {
            }
            return SystemIcons.Application;
        }

        private void ExitApplication()
        {
            _exiting = true;
            Dispose();
            if (Application.Current != null)
            {
                Application.Current.Shutdown();
            }
        }

        public void Dispose()
        {
            _exiting = true;
            if (_wakeEvent != null)
            {
                try { _wakeEvent.Set(); } catch { }
                _wakeEvent.Dispose();
                _wakeEvent = null;
            }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            if (_clipboardHistory != null)
            {
                _clipboardHistory.Dispose();
                _clipboardHistory = null;
            }
            if (_hotkeyManager != null)
            {
                _hotkeyManager.Dispose();
                _hotkeyManager = null;
            }
            if (_indexer != null)
            {
                _indexer.Dispose();
                _indexer = null;
            }
            if (_translator != null)
            {
                _translator.Dispose();
                _translator = null;
            }
            if (_aiChat != null)
            {
                _aiChat.Dispose();
                _aiChat = null;
            }
            if (_autoSyncDebounceTimer != null)
            {
                _autoSyncDebounceTimer.Dispose();
                _autoSyncDebounceTimer = null;
            }
            if (_cloudSync != null)
            {
                _cloudSync.Dispose();
                _cloudSync = null;
            }
        }
    }

    public static class Program
    {
        public const string MutexName = "WinToys_SingleInstance_Mutex";
        public const string WakeEventName = "WinToys_ShowLauncher_Event";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [STAThread]
        public static void Main(string[] args)
        {
            EnableDpiAwareness();

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        using (EventWaitHandle ev = EventWaitHandle.OpenExisting(WakeEventName))
                        {
                            ev.Set();
                        }
                    }
                    catch
                    {
                    }
                    return;
                }

                bool showImmediately = false;
                if (args != null)
                {
                    for (int i = 0; i < args.Length; i++)
                    {
                        if (string.Equals(args[i], "--show", StringComparison.OrdinalIgnoreCase))
                        {
                            showImmediately = true;
                        }
                    }
                }

                Forms.Application.EnableVisualStyles();
                Forms.Application.SetCompatibleTextRenderingDefault(false);

                Application wpfApp = new Application();
                wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    try
                    {
                        Directory.CreateDirectory(SettingsService.SettingsDirectory);
                        File.AppendAllText(
                            Path.Combine(SettingsService.SettingsDirectory, "error.log"),
                            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + "[UnhandledException] " + e.ExceptionObject + Environment.NewLine);
                    }
                    catch { }
                };
                System.Threading.Tasks.TaskScheduler.UnobservedTaskException += delegate(object s, System.Threading.Tasks.UnobservedTaskExceptionEventArgs e)
                {
                    try
                    {
                        Directory.CreateDirectory(SettingsService.SettingsDirectory);
                        File.AppendAllText(
                            Path.Combine(SettingsService.SettingsDirectory, "error.log"),
                            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + "[UnobservedTask] " + e.Exception + Environment.NewLine);
                    }
                    catch { }
                    e.SetObserved();
                };
                wpfApp.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
                {
                    try
                    {
                        Directory.CreateDirectory(SettingsService.SettingsDirectory);
                        File.AppendAllText(
                            Path.Combine(SettingsService.SettingsDirectory, "error.log"),
                            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + e.Exception + Environment.NewLine);
                    }
                    catch { }
                    e.Handled = true;
                };

                AppController controller = new AppController();
                wpfApp.Exit += delegate(object s, ExitEventArgs e)
                {
                    controller.Dispose();
                };

                controller.Start(showImmediately);
                wpfApp.Run();
            }
        }

        private static void EnableDpiAwareness()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
                SetProcessDpiAwarenessContext(new IntPtr(-4));
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }
    }
}
