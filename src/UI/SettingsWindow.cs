using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WinToys.Models;
using WinToys.Services;

namespace WinToys.UI
{
    public sealed class SettingsWindow : Window
    {
        private readonly AppSettings _workingSettings;
        private readonly HotkeyManager _hotkeyManager;
        private readonly AppIndexerService _indexer;
        private readonly FolderIndexerService _folderIndexer;
        private readonly AiChatService _aiChat;
        private readonly AiFavoritesService _aiFavorites;
        private readonly CloudSyncService _cloudSync;
        private readonly Action<AppSettings> _onSaved;

        private TextBox _serverUrlBox;
        private TextBlock _accountStatusText;
        private Button _wechatLoginBtn;
        private Button _syncNowBtn;
        private Button _logoutBtn;
        private CheckBox _autoSyncCheck;
        private CheckBox _syncKeysCheck;

        private TextBox _hotkeyBox;
        private TextBlock _hotkeyStatusText;
        private CheckBox _clipHubEnabledCheck;
        private TextBox _clipHotkeyBox;
        private Button _resetClipHkBtn;
        private TextBlock _clipHotkeyStatusText;
        private RadioButton _clipCloseDeactivateRadio;
        private RadioButton _clipCloseManualRadio;
        private CheckBox _autoStartCheck;
        private ComboBox _providerCombo;
        private StackPanel _customApiPanel;
        private TextBox _customUrlBox;
        private TextBox _customKeyBox;
        private TextBox _customModelBox;
        private ComboBox _aiProfileCombo;
        private Button _deleteAiProfileBtn;
        private TextBox _aiProfileNameBox;
        private ComboBox _aiProviderCombo;
        private StackPanel _aiCustomPanel;
        private TextBox _aiUrlBox;
        private TextBox _aiKeyBox;
        private TextBox _aiModelBox;
        private TextBlock _aiStatusText;
        private AiProfile _editingProfile;
        private bool _isSyncingAiUi;
        private TextBlock _indexStatusText;

        private uint _pendingModifiers;
        private uint _pendingVk;
        private uint _pendingClipModifiers;
        private uint _pendingClipVk;

        public SettingsWindow(
            AppSettings currentSettings,
            HotkeyManager hotkeyManager,
            AppIndexerService indexer,
            FolderIndexerService folderIndexer,
            AiChatService aiChat,
            AiFavoritesService aiFavorites,
            CloudSyncService cloudSync,
            Action<AppSettings> onSaved)
        {
            _workingSettings = currentSettings.Clone();
            _hotkeyManager = hotkeyManager;
            _indexer = indexer;
            _folderIndexer = folderIndexer;
            _aiChat = aiChat;
            _aiFavorites = aiFavorites;
            _cloudSync = cloudSync;
            _onSaved = onSaved;

            _pendingModifiers = _workingSettings.HotkeyModifiers;
            _pendingVk = _workingSettings.HotkeyVk;
            _pendingClipModifiers = _workingSettings.ClipboardHotkeyModifiers;
            _pendingClipVk = _workingSettings.ClipboardHotkeyVk;

            Title = "WinToys 设置";
            Width = 510;
            MaxHeight = 700;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(28, 28, 34));
            Foreground = new SolidColorBrush(Color.FromRgb(243, 244, 246));
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            UiThemeHelper.ApplyAppWindowIcon(this);
            UiThemeHelper.ApplyDarkTitleBar(this);
            UiThemeHelper.ApplyDarkScrollBarResource(this);

            BuildUi();
            UpdateHotkeyDisplay();
            UpdateClipboardHotkeyDisplay();
            Closed += delegate(object s, EventArgs e)
            {
                if (_hotkeyManager != null) _hotkeyManager.IsPaused = false;
            };
        }

        private void BuildUi()
        {
            StackPanel root = new StackPanel();
            root.Margin = new Thickness(22, 20, 22, 20);

            TextBlock header = new TextBlock();
            header.Text = "WinToys 快捷启动器设置";
            header.FontSize = 18;
            header.FontWeight = FontWeights.SemiBold;
            header.Foreground = Brushes.White;
            header.Margin = new Thickness(0, 0, 0, 16);
            root.Children.Add(header);

            // Section 0: WeChat Login & Cloud Sync
            Border cloudCard = CreateSectionCard();
            StackPanel cloudStack = new StackPanel();
            cloudStack.Children.Add(CreateLabel("微信账号与云端同步（宝塔服务端）", "免登录可正常本地使用；登录后自动在多台电脑间同步收藏与 AI 配置"));

            cloudStack.Children.Add(CreateSubLabel("同步服务器地址（如 https://api.yourdomain.com 或本地 http://127.0.0.1:3000）"));
            Grid srvGrid = new Grid();
            srvGrid.Margin = new Thickness(0, 4, 0, 8);
            srvGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            srvGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _serverUrlBox = CreateDarkTextBox();
            _serverUrlBox.Text = string.IsNullOrWhiteSpace(_workingSettings.ServerUrl) ? "http://127.0.0.1:3000" : _workingSettings.ServerUrl;
            Grid.SetColumn(_serverUrlBox, 0);
            srvGrid.Children.Add(_serverUrlBox);

            Button checkVerBtn = CreateSecondaryButton("检查更新");
            checkVerBtn.Margin = new Thickness(8, 0, 0, 0);
            checkVerBtn.Click += async delegate(object s, RoutedEventArgs e)
            {
                if (_cloudSync == null) return;
                checkVerBtn.IsEnabled = false;
                try
                {
                    VersionCheckResult vr = await _cloudSync.CheckVersionAsync(_serverUrlBox.Text);
                    if (vr.Success)
                    {
                        _accountStatusText.Text = string.Format("服务端最新版本: {0}（{1}）", vr.LatestVersion, vr.ReleaseNotes);
                        _accountStatusText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                    }
                    else
                    {
                        _accountStatusText.Text = "检查更新失败: " + vr.ErrorMessage;
                        _accountStatusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                    }
                }
                finally
                {
                    checkVerBtn.IsEnabled = true;
                }
            };
            Grid.SetColumn(checkVerBtn, 1);
            srvGrid.Children.Add(checkVerBtn);
            cloudStack.Children.Add(srvGrid);

            Grid authBar = new Grid();
            authBar.Margin = new Thickness(0, 2, 0, 8);
            authBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            authBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            authBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            authBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _accountStatusText = new TextBlock();
            _accountStatusText.FontSize = 12;
            _accountStatusText.TextWrapping = TextWrapping.Wrap;
            _accountStatusText.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_accountStatusText, 0);
            authBar.Children.Add(_accountStatusText);

            _wechatLoginBtn = CreatePrimaryButton("微信扫码登录");
            _wechatLoginBtn.Height = 30;
            _wechatLoginBtn.Padding = new Thickness(12, 0, 12, 0);
            _wechatLoginBtn.Background = new SolidColorBrush(Color.FromRgb(7, 193, 96));
            _wechatLoginBtn.Margin = new Thickness(8, 0, 0, 0);
            _wechatLoginBtn.Click += OnWeChatLoginClicked;
            Grid.SetColumn(_wechatLoginBtn, 1);
            authBar.Children.Add(_wechatLoginBtn);

            _syncNowBtn = CreatePrimaryButton("立即同步");
            _syncNowBtn.Height = 30;
            _syncNowBtn.Padding = new Thickness(12, 0, 12, 0);
            _syncNowBtn.Margin = new Thickness(8, 0, 0, 0);
            _syncNowBtn.Click += OnSyncNowClicked;
            Grid.SetColumn(_syncNowBtn, 2);
            authBar.Children.Add(_syncNowBtn);

            _logoutBtn = CreateSecondaryButton("退出");
            _logoutBtn.Height = 30;
            _logoutBtn.Padding = new Thickness(10, 0, 10, 0);
            _logoutBtn.Margin = new Thickness(6, 0, 0, 0);
            _logoutBtn.Click += OnLogoutClicked;
            Grid.SetColumn(_logoutBtn, 3);
            authBar.Children.Add(_logoutBtn);

            cloudStack.Children.Add(authBar);

            StackPanel syncOpts = new StackPanel();
            syncOpts.Orientation = Orientation.Horizontal;
            _autoSyncCheck = new CheckBox();
            _autoSyncCheck.IsChecked = _workingSettings.AutoSyncEnabled;
            _autoSyncCheck.Foreground = new SolidColorBrush(Color.FromRgb(229, 231, 235));
            _autoSyncCheck.FontSize = 12;
            _autoSyncCheck.Content = "启动及变更时自动同步";
            _autoSyncCheck.Margin = new Thickness(0, 0, 18, 0);
            syncOpts.Children.Add(_autoSyncCheck);

            _syncKeysCheck = new CheckBox();
            _syncKeysCheck.IsChecked = _workingSettings.SyncIncludeApiKeys;
            _syncKeysCheck.Foreground = new SolidColorBrush(Color.FromRgb(229, 231, 235));
            _syncKeysCheck.FontSize = 12;
            _syncKeysCheck.Content = "同步时包含 API Key（服务端加密存储）";
            syncOpts.Children.Add(_syncKeysCheck);
            cloudStack.Children.Add(syncOpts);

            cloudCard.Child = cloudStack;
            root.Children.Add(cloudCard);
            RefreshAccountStatusUi();

            // Section 1: Hotkey
            Border hotkeyCard = CreateSectionCard();
            StackPanel hkStack = new StackPanel();
            hkStack.Children.Add(CreateLabel("唤醒快捷键", "点击下方输入框并按下新的组合键（例如 Alt + Space 或 Ctrl + Space）"));

            Grid hkGrid = new Grid();
            hkGrid.Margin = new Thickness(0, 8, 0, 4);
            hkGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hkGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _hotkeyBox = CreateDarkTextBox();
            _hotkeyBox.IsReadOnly = true;
            _hotkeyBox.Cursor = Cursors.Hand;
            _hotkeyBox.FontWeight = FontWeights.SemiBold;
            _hotkeyBox.FontSize = 14;
            _hotkeyBox.PreviewKeyDown += OnHotkeyBoxPreviewKeyDown;
            _hotkeyBox.GotFocus += delegate(object s, RoutedEventArgs e)
            {
                if (_hotkeyManager != null) _hotkeyManager.IsPaused = true;
                _hotkeyBox.BorderBrush = new SolidColorBrush(Color.FromRgb(0, 120, 212));
                _hotkeyStatusText.Text = "请按下快捷键组合（至少包含 Alt / Ctrl / Shift / Win 之一）...";
                _hotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250));
            };
            _hotkeyBox.LostFocus += delegate(object s, RoutedEventArgs e)
            {
                if (_hotkeyManager != null) _hotkeyManager.IsPaused = false;
                _hotkeyBox.BorderBrush = new SolidColorBrush(Color.FromRgb(64, 68, 82));
                UpdateHotkeyDisplay();
            };
            Grid.SetColumn(_hotkeyBox, 0);
            hkGrid.Children.Add(_hotkeyBox);

            Button resetHkBtn = CreateSecondaryButton("恢复默认");
            resetHkBtn.Margin = new Thickness(8, 0, 0, 0);
            resetHkBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                _pendingModifiers = 0x0001;
                _pendingVk = 0x20;
                UpdateHotkeyDisplay();
            };
            Grid.SetColumn(resetHkBtn, 1);
            hkGrid.Children.Add(resetHkBtn);

            hkStack.Children.Add(hkGrid);

            _hotkeyStatusText = new TextBlock();
            _hotkeyStatusText.FontSize = 11.5;
            _hotkeyStatusText.Margin = new Thickness(0, 4, 0, 12);
            _hotkeyStatusText.TextWrapping = TextWrapping.Wrap;
            hkStack.Children.Add(_hotkeyStatusText);

            hkStack.Children.Add(CreateLabel("剪贴板中心", "可切换使用 WinToys 剪贴板中心（默认 Win + V）或系统原生剪贴板"));

            _clipHubEnabledCheck = new CheckBox();
            _clipHubEnabledCheck.IsChecked = _workingSettings.ClipboardHubEnabled;
            _clipHubEnabledCheck.Foreground = new SolidColorBrush(Color.FromRgb(243, 244, 246));
            _clipHubEnabledCheck.FontSize = 13;
            _clipHubEnabledCheck.Margin = new Thickness(0, 6, 0, 4);
            _clipHubEnabledCheck.Content = "开启剪贴板中心快捷键（取消勾选将恢复系统原生 Win + V）";
            _clipHubEnabledCheck.Checked += delegate(object s, RoutedEventArgs e)
            {
                UpdateClipboardHubControlsState();
                UpdateClipboardHotkeyDisplay();
            };
            _clipHubEnabledCheck.Unchecked += delegate(object s, RoutedEventArgs e)
            {
                UpdateClipboardHubControlsState();
                UpdateClipboardHotkeyDisplay();
            };
            hkStack.Children.Add(_clipHubEnabledCheck);

            Grid clipHkGrid = new Grid();
            clipHkGrid.Margin = new Thickness(0, 6, 0, 4);
            clipHkGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            clipHkGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _clipHotkeyBox = CreateDarkTextBox();
            _clipHotkeyBox.IsReadOnly = true;
            _clipHotkeyBox.Cursor = Cursors.Hand;
            _clipHotkeyBox.FontWeight = FontWeights.SemiBold;
            _clipHotkeyBox.FontSize = 14;
            _clipHotkeyBox.PreviewKeyDown += OnClipboardHotkeyBoxPreviewKeyDown;
            _clipHotkeyBox.GotFocus += delegate(object s, RoutedEventArgs e)
            {
                if (_hotkeyManager != null) _hotkeyManager.IsPaused = true;
                _clipHotkeyBox.BorderBrush = new SolidColorBrush(Color.FromRgb(0, 120, 212));
                _clipHotkeyStatusText.Text = "请按下新的剪贴板中心快捷键（至少包含 Alt / Ctrl / Shift / Win 之一）...";
                _clipHotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250));
            };
            _clipHotkeyBox.LostFocus += delegate(object s, RoutedEventArgs e)
            {
                if (_hotkeyManager != null) _hotkeyManager.IsPaused = false;
                _clipHotkeyBox.BorderBrush = new SolidColorBrush(Color.FromRgb(64, 68, 82));
                UpdateClipboardHotkeyDisplay();
            };
            Grid.SetColumn(_clipHotkeyBox, 0);
            clipHkGrid.Children.Add(_clipHotkeyBox);

            _resetClipHkBtn = CreateSecondaryButton("恢复默认");
            _resetClipHkBtn.Margin = new Thickness(8, 0, 0, 0);
            _resetClipHkBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                _pendingClipModifiers = 0x0008;
                _pendingClipVk = 0x56;
                UpdateClipboardHotkeyDisplay();
            };
            Grid.SetColumn(_resetClipHkBtn, 1);
            clipHkGrid.Children.Add(_resetClipHkBtn);

            hkStack.Children.Add(clipHkGrid);

            _clipHotkeyStatusText = new TextBlock();
            _clipHotkeyStatusText.FontSize = 11.5;
            _clipHotkeyStatusText.Margin = new Thickness(0, 4, 0, 10);
            _clipHotkeyStatusText.TextWrapping = TextWrapping.Wrap;
            hkStack.Children.Add(_clipHotkeyStatusText);

            TextBlock closeModeLbl = new TextBlock();
            closeModeLbl.Text = "剪贴板窗口关闭方式";
            closeModeLbl.FontSize = 12.5;
            closeModeLbl.FontWeight = FontWeights.Medium;
            closeModeLbl.Foreground = new SolidColorBrush(Color.FromRgb(209, 213, 219));
            closeModeLbl.Margin = new Thickness(0, 0, 0, 4);
            hkStack.Children.Add(closeModeLbl);

            _clipCloseDeactivateRadio = new RadioButton();
            _clipCloseDeactivateRadio.GroupName = "ClipboardCloseMode";
            _clipCloseDeactivateRadio.IsChecked = _workingSettings.ClipboardCloseOnDeactivate;
            _clipCloseDeactivateRadio.Foreground = new SolidColorBrush(Color.FromRgb(229, 231, 235));
            _clipCloseDeactivateRadio.FontSize = 12;
            _clipCloseDeactivateRadio.Margin = new Thickness(0, 2, 0, 4);
            _clipCloseDeactivateRadio.Content = "点击窗口外非区域自动消失（同时支持点 ✕ / Esc 关闭）";
            hkStack.Children.Add(_clipCloseDeactivateRadio);

            _clipCloseManualRadio = new RadioButton();
            _clipCloseManualRadio.GroupName = "ClipboardCloseMode";
            _clipCloseManualRadio.IsChecked = !_workingSettings.ClipboardCloseOnDeactivate;
            _clipCloseManualRadio.Foreground = new SolidColorBrush(Color.FromRgb(229, 231, 235));
            _clipCloseManualRadio.FontSize = 12;
            _clipCloseManualRadio.Margin = new Thickness(0, 0, 0, 2);
            _clipCloseManualRadio.Content = "仅点击关闭按钮（✕ / Esc）时消失，切出到其他窗口时保持显示";
            hkStack.Children.Add(_clipCloseManualRadio);

            UpdateClipboardHubControlsState();

            hotkeyCard.Child = hkStack;
            root.Children.Add(hotkeyCard);

            // Section 2: Startup
            Border startupCard = CreateSectionCard();
            StackPanel stStack = new StackPanel();
            _autoStartCheck = new CheckBox();
            _autoStartCheck.IsChecked = _workingSettings.AutoStart;
            _autoStartCheck.Foreground = new SolidColorBrush(Color.FromRgb(243, 244, 246));
            _autoStartCheck.FontSize = 13.5;
            _autoStartCheck.Content = "开机自动启动 WinToys";
            stStack.Children.Add(_autoStartCheck);

            TextBlock stHint = new TextBlock();
            stHint.Text = "开启后将在当前用户登录 Windows 时静默启动并驻留系统托盘。";
            stHint.FontSize = 11.5;
            stHint.Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175));
            stHint.Margin = new Thickness(22, 4, 0, 0);
            stStack.Children.Add(stHint);

            startupCard.Child = stStack;
            root.Children.Add(startupCard);

            // Section 3: Translation
            Border transCard = CreateSectionCard();
            StackPanel trStack = new StackPanel();
            trStack.Children.Add(CreateLabel("翻译服务", "输入框输入“| 中文”译为英文，“|| 外文”译为中文"));

            _providerCombo = new ComboBox();
            _providerCombo.Margin = new Thickness(0, 8, 0, 0);
            _providerCombo.Height = 34;
            _providerCombo.FontSize = 13;
            UiThemeHelper.ApplyDarkComboBoxTheme(_providerCombo);
            _providerCombo.Items.Add(new ComboBoxItem { Content = "自动（MyMemory 优先，Google / 有道回退）", Tag = "auto" });
            _providerCombo.Items.Add(new ComboBoxItem { Content = "MyMemory 翻译", Tag = "mymemory" });
            _providerCombo.Items.Add(new ComboBoxItem { Content = "Google 翻译", Tag = "google" });
            _providerCombo.Items.Add(new ComboBoxItem { Content = "自定义 OpenAI 兼容接口", Tag = "custom" });

            SelectTagInCombo(_providerCombo, _workingSettings.TranslateProvider, "auto");
            _providerCombo.SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
            {
                UpdateCustomApiVisibility();
            };
            trStack.Children.Add(_providerCombo);

            _customApiPanel = new StackPanel();
            _customApiPanel.Margin = new Thickness(0, 10, 0, 0);

            _customApiPanel.Children.Add(CreateSubLabel("API Base URL（例如 https://api.openai.com/v1）"));
            _customUrlBox = CreateDarkTextBox();
            _customUrlBox.Text = _workingSettings.CustomApiUrl ?? "";
            _customUrlBox.Margin = new Thickness(0, 4, 0, 8);
            _customApiPanel.Children.Add(_customUrlBox);

            _customApiPanel.Children.Add(CreateSubLabel("API Key"));
            _customKeyBox = CreateDarkTextBox();
            _customKeyBox.Text = _workingSettings.CustomApiKey ?? "";
            _customKeyBox.Margin = new Thickness(0, 4, 0, 8);
            _customApiPanel.Children.Add(_customKeyBox);

            _customApiPanel.Children.Add(CreateSubLabel("模型名称（Model）"));
            _customModelBox = CreateDarkTextBox();
            _customModelBox.Text = string.IsNullOrEmpty(_workingSettings.CustomModel) ? "gpt-4o-mini" : _workingSettings.CustomModel;
            _customModelBox.Margin = new Thickness(0, 4, 0, 0);
            _customApiPanel.Children.Add(_customModelBox);

            trStack.Children.Add(_customApiPanel);
            UpdateCustomApiVisibility();

            transCard.Child = trStack;
            root.Children.Add(transCard);

            // Section 3.5: AI Q&A (? / ？)
            Border aiCard = CreateSectionCard();
            StackPanel aiStack = new StackPanel();
            aiStack.Children.Add(CreateLabel("AI 问答（? / ？）", "可保存多套 AI 配置，随时下拉切换当前使用的配置"));

            // Active Profile Switcher + Add / Delete
            Grid profileBar = new Grid();
            profileBar.Margin = new Thickness(0, 8, 0, 0);
            profileBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            profileBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            profileBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _aiProfileCombo = new ComboBox();
            _aiProfileCombo.Height = 34;
            _aiProfileCombo.FontSize = 13;
            UiThemeHelper.ApplyDarkComboBoxTheme(_aiProfileCombo);
            _aiProfileCombo.SelectionChanged += OnAiProfileSelectionChanged;
            Grid.SetColumn(_aiProfileCombo, 0);
            profileBar.Children.Add(_aiProfileCombo);

            Button addProfileBtn = CreateSecondaryButton("+ 新建");
            addProfileBtn.Height = 34;
            addProfileBtn.Margin = new Thickness(8, 0, 0, 0);
            addProfileBtn.Click += OnAddAiProfileClicked;
            Grid.SetColumn(addProfileBtn, 1);
            profileBar.Children.Add(addProfileBtn);

            _deleteAiProfileBtn = CreateSecondaryButton("删除");
            _deleteAiProfileBtn.Height = 34;
            _deleteAiProfileBtn.Margin = new Thickness(6, 0, 0, 0);
            _deleteAiProfileBtn.Click += OnDeleteAiProfileClicked;
            Grid.SetColumn(_deleteAiProfileBtn, 2);
            profileBar.Children.Add(_deleteAiProfileBtn);

            aiStack.Children.Add(profileBar);

            // Profile Name & Provider Type
            Grid nameTypeGrid = new Grid();
            nameTypeGrid.Margin = new Thickness(0, 10, 0, 0);
            nameTypeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            nameTypeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12, GridUnitType.Pixel) });
            nameTypeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });

            StackPanel namePanel = new StackPanel();
            namePanel.Children.Add(CreateSubLabel("配置名称"));
            _aiProfileNameBox = CreateDarkTextBox();
            _aiProfileNameBox.Margin = new Thickness(0, 4, 0, 0);
            _aiProfileNameBox.TextChanged += delegate(object s, TextChangedEventArgs e)
            {
                if (_isSyncingAiUi || _editingProfile == null) return;
                _editingProfile.Name = (_aiProfileNameBox.Text ?? "").Trim();
                ComboBoxItem curItem = _aiProfileCombo.SelectedItem as ComboBoxItem;
                if (curItem != null)
                {
                    curItem.Content = FormatProfileDisplay(_editingProfile);
                }
            };
            namePanel.Children.Add(_aiProfileNameBox);
            Grid.SetColumn(namePanel, 0);
            nameTypeGrid.Children.Add(namePanel);

            StackPanel typePanel = new StackPanel();
            typePanel.Children.Add(CreateSubLabel("接口类型"));
            _aiProviderCombo = new ComboBox();
            _aiProviderCombo.Margin = new Thickness(0, 4, 0, 0);
            _aiProviderCombo.Height = 34;
            _aiProviderCombo.FontSize = 12.5;
            UiThemeHelper.ApplyDarkComboBoxTheme(_aiProviderCombo);
            _aiProviderCombo.Items.Add(new ComboBoxItem { Content = "免费内置 AI（无需 Key）", Tag = "free" });
            _aiProviderCombo.Items.Add(new ComboBoxItem { Content = "OpenAI 兼容接口（自定义）", Tag = "custom" });
            _aiProviderCombo.SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
            {
                if (!_isSyncingAiUi && _editingProfile != null)
                {
                    ComboBoxItem sel = _aiProviderCombo.SelectedItem as ComboBoxItem;
                    _editingProfile.Provider = sel != null ? (sel.Tag as string) : "free";
                    ComboBoxItem curItem = _aiProfileCombo.SelectedItem as ComboBoxItem;
                    if (curItem != null) curItem.Content = FormatProfileDisplay(_editingProfile);
                }
                UpdateAiCustomVisibility();
            };
            typePanel.Children.Add(_aiProviderCombo);
            Grid.SetColumn(typePanel, 2);
            nameTypeGrid.Children.Add(typePanel);

            aiStack.Children.Add(nameTypeGrid);

            _aiCustomPanel = new StackPanel();
            _aiCustomPanel.Margin = new Thickness(0, 10, 0, 0);

            WrapPanel presetBar = new WrapPanel();
            presetBar.Margin = new Thickness(0, 0, 0, 8);
            presetBar.Children.Add(CreateAiPresetButton("硅基流动(免费)", "https://api.siliconflow.cn/v1", "Qwen/Qwen2.5-7B-Instruct"));
            presetBar.Children.Add(CreateAiPresetButton("智谱GLM-Flash(免费)", "https://open.bigmodel.cn/api/paas/v4", "glm-4-flash"));
            presetBar.Children.Add(CreateAiPresetButton("Gemini(免费额度)", "https://generativelanguage.googleapis.com/v1beta/openai", "gemini-3.5-flash-lite"));
            presetBar.Children.Add(CreateAiPresetButton("Ollama本地(免Key)", "http://localhost:11434/v1", "qwen2.5:7b"));
            _aiCustomPanel.Children.Add(presetBar);

            _aiCustomPanel.Children.Add(CreateSubLabel("API Base URL（如 https://api.siliconflow.cn/v1 或 http://localhost:11434/v1）"));
            _aiUrlBox = CreateDarkTextBox();
            _aiUrlBox.Margin = new Thickness(0, 4, 0, 8);
            _aiCustomPanel.Children.Add(_aiUrlBox);

            _aiCustomPanel.Children.Add(CreateSubLabel("API Key（本地 Ollama 可留空）"));
            _aiKeyBox = CreateDarkTextBox();
            _aiKeyBox.Margin = new Thickness(0, 4, 0, 8);
            _aiCustomPanel.Children.Add(_aiKeyBox);

            _aiCustomPanel.Children.Add(CreateSubLabel("模型名称（如 gemini-4-hydrogen、glm-4-flash、deepseek-chat）"));
            _aiModelBox = CreateDarkTextBox();
            _aiModelBox.Margin = new Thickness(0, 4, 0, 0);
            _aiCustomPanel.Children.Add(_aiModelBox);

            aiStack.Children.Add(_aiCustomPanel);

            // Initialize profile list and editor from _workingSettings
            _workingSettings.EnsureAiProfilesInitialized();
            _editingProfile = _workingSettings.GetActiveAiProfile();
            RebuildAiProfileCombo(_editingProfile != null ? _editingProfile.Id : null);
            LoadProfileToEditor(_editingProfile);

            Grid aiTestGrid = new Grid();
            aiTestGrid.Margin = new Thickness(0, 8, 0, 0);
            aiTestGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            aiTestGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _aiStatusText = new TextBlock();
            _aiStatusText.FontSize = 11.5;
            _aiStatusText.Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175));
            _aiStatusText.TextWrapping = TextWrapping.Wrap;
            _aiStatusText.VerticalAlignment = VerticalAlignment.Center;
            _aiStatusText.Text = "可点击“+ 新建”保存多个配置，在下拉框切换后点击“保存并应用”。";
            Grid.SetColumn(_aiStatusText, 0);
            aiTestGrid.Children.Add(_aiStatusText);

            Button testAiBtn = CreateSecondaryButton("测试 AI 连接");
            testAiBtn.Height = 30;
            testAiBtn.Margin = new Thickness(8, 0, 0, 0);
            testAiBtn.Click += async delegate(object s, RoutedEventArgs e)
            {
                if (_aiChat == null) return;
                testAiBtn.IsEnabled = false;
                _aiStatusText.Text = "正在测试 AI 连接...";
                _aiStatusText.Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250));

                SaveEditorToProfile(_editingProfile);
                _workingSettings.SyncActiveAiProfileToLegacy();
                AppSettings testCfg = _workingSettings.Clone();

                try
                {
                    AiAnswerResponse resp = await _aiChat.AskAsync("请只回复：连接成功", testCfg, System.Threading.CancellationToken.None);
                    if (resp != null && resp.Success)
                    {
                        _aiStatusText.Text = string.Format("连接成功（{0} · {1}）", resp.ProviderLabel, resp.ModelUsed);
                        _aiStatusText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                    }
                    else
                    {
                        _aiStatusText.Text = "连接失败：" + ((resp != null && !string.IsNullOrEmpty(resp.ErrorMessage)) ? resp.ErrorMessage : "未知错误");
                        _aiStatusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                    }
                }
                catch (Exception ex)
                {
                    _aiStatusText.Text = "连接异常：" + ex.Message;
                    _aiStatusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                }
                finally
                {
                    testAiBtn.IsEnabled = true;
                }
            };
            Grid.SetColumn(testAiBtn, 1);
            aiTestGrid.Children.Add(testAiBtn);
            aiStack.Children.Add(aiTestGrid);

            aiCard.Child = aiStack;
            root.Children.Add(aiCard);

            // Section 4: App Index
            Border idxCard = CreateSectionCard();
            Grid idxGrid = new Grid();
            idxGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            idxGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel idxInfo = new StackPanel();
            idxInfo.Children.Add(CreateLabel("应用与文件夹索引", "自动扫描桌面、开始菜单应用及常见目录/磁盘浅层文件夹"));
            _indexStatusText = new TextBlock();
            int folderCnt = _folderIndexer != null ? _folderIndexer.FolderCount : 0;
            _indexStatusText.Text = string.Format("当前已索引 {0} 个应用 · {1} 个文件夹", _indexer.AppCount, folderCnt);
            _indexStatusText.FontSize = 12;
            _indexStatusText.Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175));
            _indexStatusText.Margin = new Thickness(0, 4, 0, 0);
            idxInfo.Children.Add(_indexStatusText);
            Grid.SetColumn(idxInfo, 0);
            idxGrid.Children.Add(idxInfo);

            Button refreshBtn = CreateSecondaryButton("刷新索引");
            refreshBtn.VerticalAlignment = VerticalAlignment.Center;
            refreshBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                refreshBtn.IsEnabled = false;
                _indexStatusText.Text = "正在扫描应用与文件夹...";
                System.Threading.Tasks.Task.Run(delegate()
                {
                    _indexer.RefreshSync();
                    if (_folderIndexer != null) _folderIndexer.RefreshSync();
                    Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        int fc = _folderIndexer != null ? _folderIndexer.FolderCount : 0;
                        _indexStatusText.Text = string.Format("当前已索引 {0} 个应用 · {1} 个文件夹（已刷新）", _indexer.AppCount, fc);
                        refreshBtn.IsEnabled = true;
                    }));
                });
            };
            Grid.SetColumn(refreshBtn, 1);
            idxGrid.Children.Add(refreshBtn);

            idxCard.Child = idxGrid;
            root.Children.Add(idxCard);

            // Bottom Action Bar
            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.HorizontalAlignment = HorizontalAlignment.Right;
            actions.Margin = new Thickness(0, 6, 0, 0);

            Button cancelBtn = CreateSecondaryButton("取消");
            cancelBtn.Width = 88;
            cancelBtn.Margin = new Thickness(0, 0, 10, 0);
            cancelBtn.Click += delegate(object s, RoutedEventArgs e) { Close(); };
            actions.Children.Add(cancelBtn);

            Button saveBtn = CreatePrimaryButton("保存并应用");
            saveBtn.Width = 112;
            saveBtn.Click += OnSaveClicked;
            actions.Children.Add(saveBtn);

            root.Children.Add(actions);

            ScrollViewer scroller = new ScrollViewer();
            scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroller.Content = root;
            Content = scroller;
        }

        private bool TryCaptureHotkey(KeyEventArgs e, out uint mods, out uint vk, out string error)
        {
            mods = 0;
            vk = 0;
            error = null;
            e.Handled = true;
            Key key = (e.Key == Key.System) ? e.SystemKey : e.Key;

            // Ignore bare modifier presses
            if (key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftCtrl || key == Key.RightCtrl ||
                key == Key.LeftShift || key == Key.RightShift ||
                key == Key.LWin || key == Key.RWin ||
                key == Key.None)
            {
                return false;
            }

            ModifierKeys pressedMods = Keyboard.Modifiers;
            if ((pressedMods & ModifierKeys.Alt) != 0) mods |= 0x0001;
            if ((pressedMods & ModifierKeys.Control) != 0) mods |= 0x0002;
            if ((pressedMods & ModifierKeys.Shift) != 0) mods |= 0x0004;
            if ((pressedMods & ModifierKeys.Windows) != 0 ||
                Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin))
            {
                mods |= 0x0008;
            }

            if (mods == 0)
            {
                error = "请至少搭配一个修饰键（Alt / Ctrl / Shift / Win）";
                return false;
            }

            vk = (uint)KeyInterop.VirtualKeyFromKey(key);
            return vk != 0;
        }

        private void OnHotkeyBoxPreviewKeyDown(object sender, KeyEventArgs e)
        {
            uint mods;
            uint vk;
            string err;
            if (!TryCaptureHotkey(e, out mods, out vk, out err))
            {
                if (!string.IsNullOrEmpty(err))
                {
                    _hotkeyStatusText.Text = err;
                    _hotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                }
                return;
            }

            _pendingModifiers = mods;
            _pendingVk = vk;
            UpdateHotkeyDisplay();
        }

        private void OnClipboardHotkeyBoxPreviewKeyDown(object sender, KeyEventArgs e)
        {
            uint mods;
            uint vk;
            string err;
            if (!TryCaptureHotkey(e, out mods, out vk, out err))
            {
                if (!string.IsNullOrEmpty(err))
                {
                    _clipHotkeyStatusText.Text = err;
                    _clipHotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                }
                return;
            }

            _pendingClipModifiers = mods;
            _pendingClipVk = vk;
            UpdateClipboardHotkeyDisplay();
        }

        private void UpdateHotkeyDisplay()
        {
            _hotkeyBox.Text = SettingsService.FormatHotkey(_pendingModifiers, _pendingVk);

            bool sameAsActive = _hotkeyManager.IsRegistered &&
                                _hotkeyManager.CurrentModifiers == _pendingModifiers &&
                                _hotkeyManager.CurrentVk == _pendingVk;
            if (sameAsActive)
            {
                _hotkeyStatusText.Text = "当前快捷键已生效";
                _hotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            }
            else if (!_hotkeyManager.IsRegistered && !string.IsNullOrEmpty(_hotkeyManager.LastError))
            {
                _hotkeyStatusText.Text = _hotkeyManager.LastError;
                _hotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
            }
            else
            {
                _hotkeyStatusText.Text = "点击“保存并应用”后生效";
                _hotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175));
            }
        }

        private void UpdateClipboardHubControlsState()
        {
            bool enabled = _clipHubEnabledCheck == null || _clipHubEnabledCheck.IsChecked == true;
            if (_clipHotkeyBox != null)
            {
                _clipHotkeyBox.IsEnabled = enabled;
                _clipHotkeyBox.Opacity = enabled ? 1.0 : 0.5;
            }
            if (_resetClipHkBtn != null)
            {
                _resetClipHkBtn.IsEnabled = enabled;
                _resetClipHkBtn.Opacity = enabled ? 1.0 : 0.5;
            }
        }

        private void UpdateClipboardHotkeyDisplay()
        {
            if (_clipHotkeyBox == null || _clipHotkeyStatusText == null) return;
            _clipHotkeyBox.Text = SettingsService.FormatHotkey(_pendingClipModifiers, _pendingClipVk);

            bool hubEnabled = _clipHubEnabledCheck == null || _clipHubEnabledCheck.IsChecked == true;
            if (!hubEnabled)
            {
                _clipHotkeyStatusText.Text = "已关闭 WinToys 剪贴板快捷键：保存后将恢复系统原生 Win + V";
                _clipHotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175));
                return;
            }

            bool sameAsActive = _hotkeyManager.IsSlotRegistered(HotkeyManager.ClipboardSlotId, _pendingClipModifiers, _pendingClipVk);
            string slotErr = _hotkeyManager.GetSlotLastError(HotkeyManager.ClipboardSlotId);
            if (sameAsActive)
            {
                _clipHotkeyStatusText.Text = "当前剪贴板快捷键已生效";
                _clipHotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            }
            else if (!string.IsNullOrEmpty(slotErr))
            {
                _clipHotkeyStatusText.Text = slotErr;
                _clipHotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
            }
            else
            {
                _clipHotkeyStatusText.Text = "点击“保存并应用”后生效";
                _clipHotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175));
            }
        }

        private static void SelectTagInCombo(ComboBox combo, string value, string defaultTag)
        {
            string target = string.IsNullOrEmpty(value) ? defaultTag : value.ToLowerInvariant();
            for (int i = 0; i < combo.Items.Count; i++)
            {
                ComboBoxItem item = combo.Items[i] as ComboBoxItem;
                if (item != null && string.Equals(item.Tag as string, target, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            combo.SelectedIndex = 0;
        }

        private void UpdateCustomApiVisibility()
        {
            ComboBoxItem item = _providerCombo.SelectedItem as ComboBoxItem;
            string tag = item != null ? (item.Tag as string) : "auto";
            _customApiPanel.Visibility = (tag == "custom") ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateAiCustomVisibility()
        {
            ComboBoxItem item = _aiProviderCombo.SelectedItem as ComboBoxItem;
            string tag = item != null ? (item.Tag as string) : "free";
            _aiCustomPanel.Visibility = (tag == "custom") ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string FormatProfileDisplay(AiProfile p)
        {
            if (p == null) return "";
            string name = string.IsNullOrWhiteSpace(p.Name) ? "未命名配置" : p.Name.Trim();
            if (string.Equals(p.Provider, "custom", StringComparison.OrdinalIgnoreCase))
            {
                string model = string.IsNullOrWhiteSpace(p.Model) ? "未设模型" : p.Model.Trim();
                return name + "  [" + model + "]";
            }
            return name + "  [免费内置]";
        }

        private void RebuildAiProfileCombo(string selectProfileId)
        {
            _isSyncingAiUi = true;
            try
            {
                _aiProfileCombo.Items.Clear();
                List<AiProfile> visible = _workingSettings.GetVisibleAiProfiles();
                int targetIdx = 0;
                for (int i = 0; i < visible.Count; i++)
                {
                    AiProfile p = visible[i];
                    _aiProfileCombo.Items.Add(new ComboBoxItem
                    {
                        Content = FormatProfileDisplay(p),
                        Tag = p.Id
                    });
                    if (!string.IsNullOrEmpty(selectProfileId) &&
                        string.Equals(p.Id, selectProfileId, StringComparison.OrdinalIgnoreCase))
                    {
                        targetIdx = i;
                    }
                }
                if (_aiProfileCombo.Items.Count > 0)
                {
                    _aiProfileCombo.SelectedIndex = targetIdx;
                }
                _deleteAiProfileBtn.IsEnabled = (visible.Count > 1);
            }
            finally
            {
                _isSyncingAiUi = false;
            }
        }

        private void SaveEditorToProfile(AiProfile profile)
        {
            if (profile == null) return;
            string name = (_aiProfileNameBox.Text ?? "").Trim();
            ComboBoxItem sel = _aiProviderCombo.SelectedItem as ComboBoxItem;
            string provider = sel != null ? (sel.Tag as string) : "free";
            string apiUrl = (_aiUrlBox.Text ?? "").Trim();
            string apiKey = (_aiKeyBox.Text ?? "").Trim();
            string model = (_aiModelBox.Text ?? "").Trim();

            bool changed = (!string.IsNullOrEmpty(name) && name != profile.Name) ||
                           provider != profile.Provider ||
                           apiUrl != (profile.ApiUrl ?? "") ||
                           apiKey != (profile.ApiKey ?? "") ||
                           model != (profile.Model ?? "");

            if (!string.IsNullOrEmpty(name))
            {
                profile.Name = name;
            }
            profile.Provider = provider;
            profile.ApiUrl = apiUrl;
            profile.ApiKey = apiKey;
            profile.Model = model;
            if (changed || profile.UpdatedAtMs <= 0)
            {
                profile.UpdatedAtMs = SettingsService.NowUnixMs();
            }
        }

        private void LoadProfileToEditor(AiProfile profile)
        {
            if (profile == null) return;
            _isSyncingAiUi = true;
            try
            {
                _aiProfileNameBox.Text = profile.Name ?? "";
                SelectTagInCombo(_aiProviderCombo, profile.Provider, "free");
                _aiUrlBox.Text = profile.ApiUrl ?? "";
                _aiKeyBox.Text = profile.ApiKey ?? "";
                _aiModelBox.Text = string.IsNullOrEmpty(profile.Model) ? "deepseek-chat" : profile.Model;
                UpdateAiCustomVisibility();
            }
            finally
            {
                _isSyncingAiUi = false;
            }
        }

        private void OnAiProfileSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSyncingAiUi) return;

            SaveEditorToProfile(_editingProfile);

            ComboBoxItem selItem = _aiProfileCombo.SelectedItem as ComboBoxItem;
            string targetId = selItem != null ? (selItem.Tag as string) : null;
            if (string.IsNullOrEmpty(targetId)) return;

            List<AiProfile> visible = _workingSettings.GetVisibleAiProfiles();
            for (int i = 0; i < visible.Count; i++)
            {
                if (string.Equals(visible[i].Id, targetId, StringComparison.OrdinalIgnoreCase))
                {
                    _editingProfile = visible[i];
                    _workingSettings.ActiveAiProfileId = _editingProfile.Id;
                    LoadProfileToEditor(_editingProfile);
                    break;
                }
            }

            // Refresh all combo item labels after editing previous profile
            _isSyncingAiUi = true;
            try
            {
                for (int i = 0; i < _aiProfileCombo.Items.Count && i < visible.Count; i++)
                {
                    ComboBoxItem item = _aiProfileCombo.Items[i] as ComboBoxItem;
                    if (item != null) item.Content = FormatProfileDisplay(visible[i]);
                }
            }
            finally
            {
                _isSyncingAiUi = false;
            }
        }

        private void OnAddAiProfileClicked(object sender, RoutedEventArgs e)
        {
            SaveEditorToProfile(_editingProfile);

            List<AiProfile> visible = _workingSettings.GetVisibleAiProfiles();
            AiProfile newProfile = new AiProfile();
            newProfile.Id = "ai-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            newProfile.Name = "新 AI 配置 " + (visible.Count + 1);
            newProfile.Provider = "custom";
            newProfile.ApiUrl = "";
            newProfile.ApiKey = "";
            newProfile.Model = "deepseek-chat";
            newProfile.UpdatedAtMs = SettingsService.NowUnixMs();

            _workingSettings.AiProfiles.Add(newProfile);
            _workingSettings.ActiveAiProfileId = newProfile.Id;
            _editingProfile = newProfile;

            RebuildAiProfileCombo(newProfile.Id);
            LoadProfileToEditor(newProfile);
            _aiProfileNameBox.Focus();
            _aiProfileNameBox.SelectAll();
            _aiStatusText.Text = "已新建配置，可选择预设模板或手动填写后点击保存。";
            _aiStatusText.Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250));
        }

        private void OnDeleteAiProfileClicked(object sender, RoutedEventArgs e)
        {
            List<AiProfile> visible = _workingSettings.GetVisibleAiProfiles();
            if (visible.Count <= 1 || _editingProfile == null) return;

            int removeIdx = visible.IndexOf(_editingProfile);
            if (removeIdx < 0) return;

            long nowMs = SettingsService.NowUnixMs();
            _editingProfile.DeletedAtMs = nowMs;
            _editingProfile.UpdatedAtMs = nowMs;

            List<AiProfile> remaining = _workingSettings.GetVisibleAiProfiles();
            int nextIdx = Math.Min(removeIdx, remaining.Count - 1);
            _editingProfile = remaining[nextIdx];
            _workingSettings.ActiveAiProfileId = _editingProfile.Id;

            RebuildAiProfileCombo(_editingProfile.Id);
            LoadProfileToEditor(_editingProfile);
            _aiStatusText.Text = "已删除所选配置（点击“保存并应用”后生效）。";
            _aiStatusText.Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175));
        }

        private void RefreshAccountStatusUi()
        {
            if (_workingSettings.IsLoggedIn)
            {
                string nick = string.IsNullOrEmpty(_workingSettings.UserNickname) ? "微信用户" : _workingSettings.UserNickname;
                string lastSync = string.IsNullOrEmpty(_workingSettings.LastSyncTimeText) ? "尚未同步" : _workingSettings.LastSyncTimeText;
                _accountStatusText.Text = string.Format("已登录: {0} · 上次同步: {1}", nick, lastSync);
                _accountStatusText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                _wechatLoginBtn.Visibility = Visibility.Collapsed;
                _syncNowBtn.Visibility = Visibility.Visible;
                _logoutBtn.Visibility = Visibility.Visible;
            }
            else
            {
                _accountStatusText.Text = "未登录（本地模式正常运行；登录后可云端同步收藏与配置）";
                _accountStatusText.Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175));
                _wechatLoginBtn.Visibility = Visibility.Visible;
                _syncNowBtn.Visibility = Visibility.Collapsed;
                _logoutBtn.Visibility = Visibility.Collapsed;
            }
        }

        private async void OnWeChatLoginClicked(object sender, RoutedEventArgs e)
        {
            if (_cloudSync == null) return;
            string srvUrl = CloudSyncService.NormalizeServerUrl(_serverUrlBox.Text);
            _workingSettings.ServerUrl = srvUrl;

            WeChatLoginWindow loginDlg = new WeChatLoginWindow(_cloudSync, srvUrl);
            loginDlg.Owner = this;
            if (loginDlg.ShowDialog() == true && !string.IsNullOrEmpty(loginDlg.LoggedInToken))
            {
                _workingSettings.AuthToken = loginDlg.LoggedInToken;
                _workingSettings.UserNickname = loginDlg.LoggedInNickname;
                _workingSettings.UserOpenId = loginDlg.LoggedInOpenId;
                _workingSettings.AutoSyncEnabled = (_autoSyncCheck.IsChecked == true);
                _workingSettings.SyncIncludeApiKeys = (_syncKeysCheck.IsChecked == true);
                SettingsService.Save(_workingSettings);
                RefreshAccountStatusUi();

                await PerformManualSyncAsync();
            }
        }

        private async void OnSyncNowClicked(object sender, RoutedEventArgs e)
        {
            await PerformManualSyncAsync();
        }

        private async System.Threading.Tasks.Task PerformManualSyncAsync()
        {
            if (_cloudSync == null || !_workingSettings.IsLoggedIn) return;
            _syncNowBtn.IsEnabled = false;
            _accountStatusText.Text = "正在同步云端数据...";
            _accountStatusText.Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250));

            _workingSettings.ServerUrl = CloudSyncService.NormalizeServerUrl(_serverUrlBox.Text);
            _workingSettings.AutoSyncEnabled = (_autoSyncCheck.IsChecked == true);
            _workingSettings.SyncIncludeApiKeys = (_syncKeysCheck.IsChecked == true);
            SaveEditorToProfile(_editingProfile);
            _workingSettings.SyncActiveAiProfileToLegacy();

            SyncResult res = await _cloudSync.SyncNowAsync(_workingSettings, _aiFavorites);
            _syncNowBtn.IsEnabled = true;

            if (res.Success)
            {
                _editingProfile = _workingSettings.GetActiveAiProfile();
                RebuildAiProfileCombo(_editingProfile != null ? _editingProfile.Id : null);
                LoadProfileToEditor(_editingProfile);
                if (res.HotkeyChanged)
                {
                    _pendingModifiers = _workingSettings.HotkeyModifiers;
                    _pendingVk = _workingSettings.HotkeyVk;
                    UpdateHotkeyDisplay();
                }
                if (_onSaved != null) _onSaved(_workingSettings);
                RefreshAccountStatusUi();
                ToastWindow.ShowMessage(string.Format("同步成功：{0} 条收藏 · {1} 个 AI 配置", res.FavoritesCount, res.ProfilesCount));
            }
            else
            {
                if (res.Unauthorized)
                {
                    _workingSettings.AuthToken = "";
                    SettingsService.Save(_workingSettings);
                    RefreshAccountStatusUi();
                }
                _accountStatusText.Text = "同步失败: " + (res.ErrorMessage ?? "未知错误");
                _accountStatusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
            }
        }

        private void OnLogoutClicked(object sender, RoutedEventArgs e)
        {
            _workingSettings.AuthToken = "";
            _workingSettings.UserNickname = "";
            _workingSettings.UserOpenId = "";
            SettingsService.Save(_workingSettings);
            if (_onSaved != null) _onSaved(_workingSettings);
            RefreshAccountStatusUi();
            ToastWindow.ShowMessage("已退出微信账号登录（本地数据保留）");
        }

        private void OnSaveClicked(object sender, RoutedEventArgs e)
        {
            bool wantClipHub = _clipHubEnabledCheck == null || _clipHubEnabledCheck.IsChecked == true;
            if (wantClipHub && _pendingModifiers == _pendingClipModifiers && _pendingVk == _pendingClipVk)
            {
                MessageBox.Show(this, "唤醒快捷键与剪贴板中心快捷键不能相同，请调整其中一个。", "WinToys", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            uint oldLauncherMods = _workingSettings.HotkeyModifiers;
            uint oldLauncherVk = _workingSettings.HotkeyVk;

            string regError;
            if (!_hotkeyManager.Register(_pendingModifiers, _pendingVk, out regError))
            {
                // Restore previous hotkey if registration of new one failed
                string dummy;
                if (oldLauncherVk != 0 &&
                    (oldLauncherMods != _pendingModifiers || oldLauncherVk != _pendingVk))
                {
                    _hotkeyManager.Register(oldLauncherMods, oldLauncherVk, out dummy);
                }

                _hotkeyStatusText.Text = regError ?? "快捷键注册失败";
                _hotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                MessageBox.Show(this, regError ?? "快捷键注册失败，请尝试其他组合键。", "WinToys", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (wantClipHub)
            {
                string clipRegErr;
                if (!_hotkeyManager.RegisterClipboardHotkey(_pendingClipModifiers, _pendingClipVk, out clipRegErr))
                {
                    string dummy;
                    if (_workingSettings.ClipboardHubEnabled && _workingSettings.ClipboardHotkeyVk != 0 &&
                        (_workingSettings.ClipboardHotkeyModifiers != _pendingClipModifiers || _workingSettings.ClipboardHotkeyVk != _pendingClipVk))
                    {
                        _hotkeyManager.RegisterClipboardHotkey(_workingSettings.ClipboardHotkeyModifiers, _workingSettings.ClipboardHotkeyVk, out dummy);
                    }
                    _hotkeyManager.Register(oldLauncherMods, oldLauncherVk, out dummy);

                    _clipHotkeyStatusText.Text = clipRegErr ?? "剪贴板快捷键注册失败";
                    _clipHotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                    MessageBox.Show(this, clipRegErr ?? "剪贴板快捷键注册失败，请尝试其他组合键。", "WinToys", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }
            else
            {
                _hotkeyManager.UnregisterClipboardHotkey();
            }

            _workingSettings.HotkeyModifiers = _pendingModifiers;
            _workingSettings.HotkeyVk = _pendingVk;
            _workingSettings.ClipboardHubEnabled = wantClipHub;
            _workingSettings.ClipboardCloseOnDeactivate = (_clipCloseDeactivateRadio == null || _clipCloseDeactivateRadio.IsChecked == true);
            _workingSettings.ClipboardHotkeyModifiers = _pendingClipModifiers;
            _workingSettings.ClipboardHotkeyVk = _pendingClipVk;

            bool wantAutoStart = (_autoStartCheck.IsChecked == true);
            string exePath = Process.GetCurrentProcess().MainModule.FileName;
            if (!SettingsService.SetAutoStart(wantAutoStart, exePath))
            {
                MessageBox.Show(this, "写入开机启动注册表失败，请检查权限。", "WinToys", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            _workingSettings.AutoStart = SettingsService.IsAutoStartEnabled();

            ComboBoxItem selItem = _providerCombo.SelectedItem as ComboBoxItem;
            _workingSettings.TranslateProvider = selItem != null ? (selItem.Tag as string) : "auto";
            _workingSettings.CustomApiUrl = (_customUrlBox.Text ?? "").Trim();
            _workingSettings.CustomApiKey = (_customKeyBox.Text ?? "").Trim();
            _workingSettings.CustomModel = (_customModelBox.Text ?? "").Trim();

            SaveEditorToProfile(_editingProfile);
            _workingSettings.SyncActiveAiProfileToLegacy();
            _workingSettings.ServerUrl = CloudSyncService.NormalizeServerUrl(_serverUrlBox.Text);
            _workingSettings.AutoSyncEnabled = (_autoSyncCheck.IsChecked == true);
            _workingSettings.SyncIncludeApiKeys = (_syncKeysCheck.IsChecked == true);
            _workingSettings.SettingsUpdatedAtMs = SettingsService.NowUnixMs();

            SettingsService.Save(_workingSettings);

            if (_onSaved != null)
            {
                _onSaved(_workingSettings);
            }

            ToastWindow.ShowMessage("设置已保存（快捷键: " + SettingsService.FormatHotkey(_workingSettings.HotkeyModifiers, _workingSettings.HotkeyVk) + "）");
            Close();
        }

        private Button CreateAiPresetButton(string label, string url, string model)
        {
            Button btn = new Button();
            btn.Content = label;
            btn.Height = 24;
            btn.Padding = new Thickness(8, 0, 8, 0);
            btn.Margin = new Thickness(0, 0, 6, 4);
            btn.FontSize = 11.5;
            btn.Background = new SolidColorBrush(Color.FromRgb(49, 52, 66));
            btn.Foreground = new SolidColorBrush(Color.FromRgb(209, 213, 219));
            btn.BorderBrush = new SolidColorBrush(Color.FromRgb(75, 80, 96));
            btn.BorderThickness = new Thickness(1);
            btn.Cursor = Cursors.Hand;
            btn.Click += delegate(object s, RoutedEventArgs e)
            {
                _aiUrlBox.Text = url;
                _aiModelBox.Text = model;
                string curName = (_aiProfileNameBox.Text ?? "").Trim();
                if (string.IsNullOrEmpty(curName) ||
                    curName.StartsWith("新 AI 配置", StringComparison.Ordinal) ||
                    curName == "自定义 AI")
                {
                    _aiProfileNameBox.Text = label;
                }
                if (_editingProfile != null)
                {
                    _editingProfile.ApiUrl = url;
                    _editingProfile.Model = model;
                    ComboBoxItem curItem = _aiProfileCombo.SelectedItem as ComboBoxItem;
                    if (curItem != null) curItem.Content = FormatProfileDisplay(_editingProfile);
                }
                _aiStatusText.Text = "已填入「" + label + "」模板，补充 API Key（Ollama 无需）后点击测试或保存";
                _aiStatusText.Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250));
            };
            return btn;
        }

        private static Border CreateSectionCard()
        {
            Border b = new Border();
            b.Background = new SolidColorBrush(Color.FromRgb(38, 39, 48));
            b.BorderBrush = new SolidColorBrush(Color.FromRgb(56, 58, 70));
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(8);
            b.Padding = new Thickness(14, 12, 14, 12);
            b.Margin = new Thickness(0, 0, 0, 12);
            return b;
        }

        private static StackPanel CreateLabel(string title, string desc)
        {
            StackPanel sp = new StackPanel();
            TextBlock t = new TextBlock();
            t.Text = title;
            t.FontSize = 14;
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = Brushes.White;
            sp.Children.Add(t);

            TextBlock d = new TextBlock();
            d.Text = desc;
            d.FontSize = 11.5;
            d.Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175));
            d.Margin = new Thickness(0, 2, 0, 0);
            sp.Children.Add(d);
            return sp;
        }

        private static TextBlock CreateSubLabel(string text)
        {
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontSize = 12;
            t.Foreground = new SolidColorBrush(Color.FromRgb(209, 213, 219));
            return t;
        }

        private static TextBox CreateDarkTextBox()
        {
            TextBox tb = new TextBox();
            tb.Background = new SolidColorBrush(Color.FromRgb(24, 24, 30));
            tb.Foreground = Brushes.White;
            tb.CaretBrush = Brushes.White;
            tb.BorderBrush = new SolidColorBrush(Color.FromRgb(64, 68, 82));
            tb.BorderThickness = new Thickness(1);
            tb.Padding = new Thickness(10, 6, 10, 6);
            tb.VerticalContentAlignment = VerticalAlignment.Center;
            tb.Height = 34;
            return tb;
        }

        private static Button CreatePrimaryButton(string text)
        {
            Button btn = new Button();
            btn.Content = text;
            btn.Height = 34;
            btn.Background = new SolidColorBrush(Color.FromRgb(0, 120, 212));
            btn.Foreground = Brushes.White;
            btn.BorderThickness = new Thickness(0);
            btn.FontWeight = FontWeights.SemiBold;
            btn.Cursor = Cursors.Hand;
            return btn;
        }

        private static Button CreateSecondaryButton(string text)
        {
            Button btn = new Button();
            btn.Content = text;
            btn.Height = 34;
            btn.Padding = new Thickness(14, 0, 14, 0);
            btn.Background = new SolidColorBrush(Color.FromRgb(55, 58, 70));
            btn.Foreground = Brushes.White;
            btn.BorderBrush = new SolidColorBrush(Color.FromRgb(75, 80, 96));
            btn.BorderThickness = new Thickness(1);
            btn.Cursor = Cursors.Hand;
            return btn;
        }
    }
}
