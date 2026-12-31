using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinToys.Models;
using WinToys.Services;

namespace WinToys.UI
{
    public sealed class LauncherWindow : Window
    {
        private readonly AppIndexerService _indexer;
        private readonly FolderIndexerService _folderIndexer;
        private readonly PowerActionService _powerActions;
        private readonly TranslatorService _translator;
        private readonly AiChatService _aiChat;
        private readonly AiFavoritesService _aiFavorites;
        private readonly Func<AppSettings> _getSettings;
        private readonly Action _openSettingsAction;

        private readonly ObservableCollection<SearchResultItem> _items = new ObservableCollection<SearchResultItem>();
        private TextBox _searchBox;
        private TextBlock _placeholderText;
        private Border _modePill;
        private TextBlock _modePillText;
        private Button _clearBtn;
        private Border _divider;
        private ListBox _resultsList;
        private Border _aiAnswerPanel;
        private TextBlock _aiMetaText;
        private RichTextBox _aiMarkdownBox;
        private Button _aiFavoriteBtn;
        private Button _aiCopyAllBtn;
        private string _currentAiQuestion;
        private string _currentAiAnswerRaw;
        private string _currentAiProviderLabel;
        private string _currentAiModelUsed;
        private DispatcherTimer _aiCopyFeedbackTimer;
        private bool _suppressSearchChanged;

        private DispatcherTimer _translateDebounceTimer;
        private CancellationTokenSource _translateCts;
        private TranslateQuery _pendingTranslateQuery;

        private CancellationTokenSource _aiCts;
        private bool _suppressDeactivate;
        private DateTime _shownAtUtc = DateTime.MinValue;
        private DispatcherTimer _outsideClickTimer;
        private bool _sawMouseUpSinceShow;
        private bool _hwndHookAttached;

        private const int WM_SYSCOMMAND = 0x0112;
        private const int SC_KEYMENU = 0xF100;
        private const int VK_LBUTTON = 0x01;
        private const int VK_RBUTTON = 0x02;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        public LauncherWindow(
            AppIndexerService indexer,
            FolderIndexerService folderIndexer,
            PowerActionService powerActions,
            TranslatorService translator,
            AiChatService aiChat,
            AiFavoritesService aiFavorites,
            Func<AppSettings> getSettings,
            Action openSettingsAction)
        {
            _indexer = indexer;
            _folderIndexer = folderIndexer;
            _powerActions = powerActions;
            _translator = translator;
            _aiChat = aiChat;
            _aiFavorites = aiFavorites;
            _getSettings = getSettings;
            _openSettingsAction = openSettingsAction;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            Width = 700;

            UiThemeHelper.ApplyAppWindowIcon(this);
            UiThemeHelper.ApplyDarkScrollBarResource(this);
            BuildUi();

            _translateDebounceTimer = new DispatcherTimer();
            _translateDebounceTimer.Interval = TimeSpan.FromMilliseconds(260);
            _translateDebounceTimer.Tick += OnTranslateDebounceTick;

            _aiCopyFeedbackTimer = new DispatcherTimer();
            _aiCopyFeedbackTimer.Interval = TimeSpan.FromMilliseconds(1500);
            _aiCopyFeedbackTimer.Tick += delegate(object s, EventArgs e)
            {
                _aiCopyFeedbackTimer.Stop();
                if (_aiCopyAllBtn != null) _aiCopyAllBtn.Content = "复制全文";
            };

            _outsideClickTimer = new DispatcherTimer();
            _outsideClickTimer.Interval = TimeSpan.FromMilliseconds(60);
            _outsideClickTimer.Tick += OnOutsideClickTimerTick;

            SourceInitialized += delegate(object s, EventArgs e)
            {
                AttachHwndHook();
            };

            Deactivated += delegate(object s, EventArgs e)
            {
                if (_suppressDeactivate)
                {
                    if ((DateTime.UtcNow - _shownAtUtc).TotalMilliseconds < 200)
                    {
                        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate()
                        {
                            if (IsVisible && _suppressDeactivate)
                            {
                                ForceForeground();
                            }
                        }));
                    }
                    return;
                }
                HideLauncher();
            };

            PreviewKeyDown += OnWindowPreviewKeyDown;
            PreviewKeyUp += delegate(object s, KeyEventArgs e)
            {
                Key key = (e.Key == Key.System) ? e.SystemKey : e.Key;
                if (key == Key.LeftAlt || key == Key.RightAlt)
                {
                    e.Handled = true;
                }
            };
        }

        private void BuildUi()
        {
            Border outerShadowBorder = new Border();
            outerShadowBorder.Margin = new Thickness(16);
            outerShadowBorder.Background = new SolidColorBrush(Color.FromArgb(245, 29, 30, 36));
            outerShadowBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(64, 67, 82));
            outerShadowBorder.BorderThickness = new Thickness(1);
            outerShadowBorder.CornerRadius = new CornerRadius(12);
            outerShadowBorder.Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 24,
                ShadowDepth = 6,
                Opacity = 0.65
            };

            StackPanel rootStack = new StackPanel();

            // Search Bar Row
            Grid searchGrid = new Grid();
            searchGrid.Height = 60;
            searchGrid.Margin = new Thickness(14, 0, 10, 0);
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left Icon / Mode Pill
            StackPanel leftSlot = new StackPanel();
            leftSlot.Orientation = Orientation.Horizontal;
            leftSlot.VerticalAlignment = VerticalAlignment.Center;
            leftSlot.Margin = new Thickness(0, 0, 10, 0);

            // Crisp Magnifier Path
            Path searchIcon = new Path();
            searchIcon.Data = Geometry.Parse("M 15.5,14 L 14.71,14 L 14.43,13.73 C 15.41,12.59 16,11.11 16,9.5 C 16,5.91 13.09,3 9.5,3 C 5.91,3 3,5.91 3,9.5 C 3,13.09 5.91,16 9.5,16 C 11.11,16 12.59,15.41 13.73,14.43 L 14,14.71 L 14,15.5 L 19,20.49 L 20.49,19 L 15.5,14 Z M 9.5,14 C 7.01,14 5,11.99 5,9.5 C 5,7.01 7.01,5 9.5,5 C 11.99,5 14,7.01 14,9.5 C 14,11.99 11.99,14 9.5,14 Z");
            searchIcon.Fill = new SolidColorBrush(Color.FromRgb(156, 163, 175));
            searchIcon.Width = 20;
            searchIcon.Height = 20;
            searchIcon.Stretch = Stretch.Uniform;
            searchIcon.VerticalAlignment = VerticalAlignment.Center;
            leftSlot.Children.Add(searchIcon);

            _modePill = new Border();
            _modePill.CornerRadius = new CornerRadius(6);
            _modePill.Padding = new Thickness(8, 3, 8, 3);
            _modePill.Margin = new Thickness(8, 0, 0, 0);
            _modePill.VerticalAlignment = VerticalAlignment.Center;
            _modePill.Visibility = Visibility.Collapsed;
            _modePillText = new TextBlock();
            _modePillText.FontSize = 11.5;
            _modePillText.FontWeight = FontWeights.SemiBold;
            _modePillText.Foreground = Brushes.White;
            _modePill.Child = _modePillText;
            leftSlot.Children.Add(_modePill);

            Grid.SetColumn(leftSlot, 0);
            searchGrid.Children.Add(leftSlot);

            // TextBox + Placeholder
            Grid inputContainer = new Grid();
            inputContainer.VerticalAlignment = VerticalAlignment.Center;

            _placeholderText = new TextBlock();
            _placeholderText.Text = "算式、应用名/拼音、> 文件夹、? 问AI、| 中文 / || 外文 翻译...";
            _placeholderText.FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            _placeholderText.FontSize = 18;
            _placeholderText.Foreground = new SolidColorBrush(Color.FromRgb(115, 120, 134));
            _placeholderText.VerticalAlignment = VerticalAlignment.Center;
            _placeholderText.IsHitTestVisible = false;
            inputContainer.Children.Add(_placeholderText);

            _searchBox = new TextBox();
            _searchBox.Background = Brushes.Transparent;
            _searchBox.BorderThickness = new Thickness(0);
            _searchBox.Foreground = new SolidColorBrush(Color.FromRgb(249, 250, 251));
            _searchBox.CaretBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            _searchBox.SelectionBrush = new SolidColorBrush(Color.FromRgb(0, 120, 212));
            _searchBox.FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            _searchBox.FontSize = 20;
            _searchBox.VerticalContentAlignment = VerticalAlignment.Center;
            _searchBox.Padding = new Thickness(0);
            _searchBox.TextChanged += OnSearchTextChanged;
            _searchBox.PreviewKeyDown += OnSearchBoxPreviewKeyDown;
            inputContainer.Children.Add(_searchBox);

            Grid.SetColumn(inputContainer, 1);
            searchGrid.Children.Add(inputContainer);

            // Clear button
            _clearBtn = CreateIconButton("✕", "清空");
            _clearBtn.Visibility = Visibility.Collapsed;
            _clearBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                _searchBox.Clear();
                _searchBox.Focus();
            };
            Grid.SetColumn(_clearBtn, 2);
            searchGrid.Children.Add(_clearBtn);

            // Favorites button (★ -> open saved AI Q&As)
            Button favEntryBtn = CreateIconButton("★", "AI 收藏夹 (??)");
            favEntryBtn.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
            favEntryBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                _searchBox.Text = "??";
                _searchBox.CaretIndex = _searchBox.Text.Length;
                _searchBox.Focus();
            };
            Grid.SetColumn(favEntryBtn, 3);
            searchGrid.Children.Add(favEntryBtn);

            // Settings button
            Button settingsBtn = CreateIconButton("⚙", "设置");
            settingsBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                _suppressDeactivate = true;
                HideLauncher();
                _suppressDeactivate = false;
                if (_openSettingsAction != null) _openSettingsAction();
            };
            Grid.SetColumn(settingsBtn, 4);
            searchGrid.Children.Add(settingsBtn);

            rootStack.Children.Add(searchGrid);

            // Divider
            _divider = new Border();
            _divider.Height = 1;
            _divider.Background = new SolidColorBrush(Color.FromRgb(50, 52, 64));
            _divider.Visibility = Visibility.Collapsed;
            rootStack.Children.Add(_divider);

            // Results ListBox
            _resultsList = new ListBox();
            _resultsList.ItemsSource = _items;
            _resultsList.Background = Brushes.Transparent;
            _resultsList.BorderThickness = new Thickness(0);
            _resultsList.MaxHeight = 430;
            _resultsList.Padding = new Thickness(6);
            _resultsList.Visibility = Visibility.Collapsed;
            _resultsList.Focusable = false;
            ScrollViewer.SetHorizontalScrollBarVisibility(_resultsList, ScrollBarVisibility.Disabled);
            _resultsList.ItemContainerStyle = CreateItemContainerStyle();
            _resultsList.ItemTemplate = CreateItemTemplate();
            _resultsList.PreviewMouseLeftButtonUp += OnResultsMouseLeftButtonUp;
            _resultsList.PreviewMouseRightButtonUp += OnResultsMouseRightButtonUp;
            rootStack.Children.Add(_resultsList);

            // Selectable Markdown AI Answer Panel (clicking inside does NOT close launcher)
            _aiAnswerPanel = new Border();
            _aiAnswerPanel.Visibility = Visibility.Collapsed;
            _aiAnswerPanel.Padding = new Thickness(14, 10, 14, 12);
            _aiAnswerPanel.Background = new SolidColorBrush(Color.FromArgb(180, 24, 25, 31));
            _aiAnswerPanel.CornerRadius = new CornerRadius(0, 0, 12, 12);

            StackPanel aiContentStack = new StackPanel();

            // Top Action Bar (Model Info + Favorite Toggle + Copy All Button)
            Grid aiTopBar = new Grid();
            aiTopBar.Margin = new Thickness(0, 0, 0, 8);
            aiTopBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            aiTopBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            aiTopBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _aiMetaText = new TextBlock();
            _aiMetaText.FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            _aiMetaText.FontSize = 11.5;
            _aiMetaText.Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175));
            _aiMetaText.VerticalAlignment = VerticalAlignment.Center;
            _aiMetaText.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(_aiMetaText, 0);
            aiTopBar.Children.Add(_aiMetaText);

            _aiFavoriteBtn = CreateActionPillButton("☆ 收藏");
            _aiFavoriteBtn.Margin = new Thickness(8, 0, 6, 0);
            _aiFavoriteBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                if (_aiFavorites == null || string.IsNullOrWhiteSpace(_currentAiQuestion) || string.IsNullOrWhiteSpace(_currentAiAnswerRaw))
                {
                    return;
                }
                bool isFav;
                _aiFavorites.ToggleFavorite(
                    _currentAiQuestion,
                    _currentAiAnswerRaw,
                    _currentAiProviderLabel,
                    _currentAiModelUsed,
                    out isFav);
                UpdateFavoriteButtonVisual(isFav);
                ToastWindow.ShowMessage(isFav ? "已收藏该 AI 问答（含问题与回答）" : "已取消收藏");
            };
            Grid.SetColumn(_aiFavoriteBtn, 1);
            aiTopBar.Children.Add(_aiFavoriteBtn);

            _aiCopyAllBtn = CreateActionPillButton("复制全文");
            _aiCopyAllBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                if (!string.IsNullOrEmpty(_currentAiAnswerRaw))
                {
                    CopyToClipboard(_currentAiAnswerRaw);
                    _aiCopyAllBtn.Content = "✓ 已复制";
                    _aiCopyFeedbackTimer.Stop();
                    _aiCopyFeedbackTimer.Start();
                    ToastWindow.ShowMessage("已复制完整 AI 回答");
                }
            };
            Grid.SetColumn(_aiCopyAllBtn, 2);
            aiTopBar.Children.Add(_aiCopyAllBtn);

            aiContentStack.Children.Add(aiTopBar);

            Border aiHeaderSep = new Border();
            aiHeaderSep.Height = 1;
            aiHeaderSep.Background = new SolidColorBrush(Color.FromRgb(46, 49, 62));
            aiHeaderSep.Margin = new Thickness(0, 0, 0, 6);
            aiContentStack.Children.Add(aiHeaderSep);

            _aiMarkdownBox = new RichTextBox();
            _aiMarkdownBox.IsReadOnly = true;
            _aiMarkdownBox.IsDocumentEnabled = true;
            _aiMarkdownBox.Background = Brushes.Transparent;
            _aiMarkdownBox.BorderThickness = new Thickness(0);
            _aiMarkdownBox.Foreground = new SolidColorBrush(Color.FromRgb(243, 244, 246));
            _aiMarkdownBox.SelectionBrush = new SolidColorBrush(Color.FromRgb(0, 120, 212));
            _aiMarkdownBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _aiMarkdownBox.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _aiMarkdownBox.MaxHeight = 400;
            _aiMarkdownBox.Padding = new Thickness(0, 2, 4, 2);
            _aiMarkdownBox.Cursor = Cursors.IBeam;
            aiContentStack.Children.Add(_aiMarkdownBox);

            _aiAnswerPanel.Child = aiContentStack;
            rootStack.Children.Add(_aiAnswerPanel);

            outerShadowBorder.Child = rootStack;
            Content = outerShadowBorder;
        }

        private static Button CreateActionPillButton(string text)
        {
            Button btn = new Button();
            btn.Content = text;
            btn.Height = 26;
            btn.Padding = new Thickness(12, 0, 12, 0);
            btn.FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            btn.FontSize = 12;
            btn.FontWeight = FontWeights.SemiBold;
            btn.Foreground = Brushes.White;
            btn.Background = new SolidColorBrush(Color.FromRgb(55, 58, 72));
            btn.BorderThickness = new Thickness(0);
            btn.Cursor = Cursors.Hand;
            btn.Template = (ControlTemplate)XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
                "  <Border x:Name='bd' Background='{TemplateBinding Background}' CornerRadius='6' Padding='{TemplateBinding Padding}'>" +
                "    <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>" +
                "  </Border>" +
                "  <ControlTemplate.Triggers>" +
                "    <Trigger Property='IsMouseOver' Value='True'>" +
                "      <Setter TargetName='bd' Property='Background' Value='#0078D4'/>" +
                "    </Trigger>" +
                "  </ControlTemplate.Triggers>" +
                "</ControlTemplate>");
            return btn;
        }

        private void UpdateFavoriteButtonVisual(bool isFavorited)
        {
            if (_aiFavoriteBtn == null) return;
            if (isFavorited)
            {
                _aiFavoriteBtn.Content = "★ 已收藏";
                _aiFavoriteBtn.Background = new SolidColorBrush(Color.FromRgb(180, 83, 9));
            }
            else
            {
                _aiFavoriteBtn.Content = "☆ 收藏";
                _aiFavoriteBtn.Background = new SolidColorBrush(Color.FromRgb(55, 58, 72));
            }
        }

        private static Button CreateIconButton(string glyph, string tooltip)
        {
            Button btn = new Button();
            btn.Content = glyph;
            btn.ToolTip = tooltip;
            btn.Width = 32;
            btn.Height = 32;
            btn.Margin = new Thickness(2, 0, 0, 0);
            btn.Background = Brushes.Transparent;
            btn.Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175));
            btn.BorderThickness = new Thickness(0);
            btn.FontSize = 14;
            btn.Cursor = Cursors.Hand;
            btn.Focusable = false;

            string tpl =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
                "  <Border x:Name='bd' Background='{TemplateBinding Background}' CornerRadius='6'>" +
                "    <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>" +
                "  </Border>" +
                "  <ControlTemplate.Triggers>" +
                "    <Trigger Property='IsMouseOver' Value='True'>" +
                "      <Setter TargetName='bd' Property='Background' Value='#383A46'/>" +
                "      <Setter Property='Foreground' Value='#FFFFFF'/>" +
                "    </Trigger>" +
                "  </ControlTemplate.Triggers>" +
                "</ControlTemplate>";
            btn.Template = (ControlTemplate)XamlReader.Parse(tpl);
            return btn;
        }

        private static Style CreateItemContainerStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ListBoxItem'>" +
                "  <Setter Property='Padding' Value='0'/>" +
                "  <Setter Property='Margin' Value='0,1'/>" +
                "  <Setter Property='HorizontalContentAlignment' Value='Stretch'/>" +
                "  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ListBoxItem'>" +
                "        <Border x:Name='RowBorder' Background='Transparent' CornerRadius='8' Padding='10,8'>" +
                "          <Grid>" +
                "            <Border x:Name='AccentBar' Width='3' Height='26' CornerRadius='1.5' Background='#38BDF8' HorizontalAlignment='Left' VerticalAlignment='Center' Visibility='Collapsed' Margin='-4,0,0,0'/>" +
                "            <ContentPresenter Margin='6,0,0,0'/>" +
                "          </Grid>" +
                "        </Border>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsMouseOver' Value='True'>" +
                "            <Setter TargetName='RowBorder' Property='Background' Value='#2D2F3B'/>" +
                "          </Trigger>" +
                "          <Trigger Property='IsSelected' Value='True'>" +
                "            <Setter TargetName='RowBorder' Property='Background' Value='#353848'/>" +
                "            <Setter TargetName='AccentBar' Property='Visibility' Value='Visible'/>" +
                "          </Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            return (Style)XamlReader.Parse(xaml);
        }

        private static DataTemplate CreateItemTemplate()
        {
            string xaml =
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>" +
                "  <Grid>" +
                "    <Grid.ColumnDefinitions>" +
                "      <ColumnDefinition Width='36'/>" +
                "      <ColumnDefinition Width='*'/>" +
                "      <ColumnDefinition Width='Auto'/>" +
                "    </Grid.ColumnDefinitions>" +
                "    <Grid Grid.Column='0' Width='32' Height='32' VerticalAlignment='Top' Margin='0,1,0,0' HorizontalAlignment='Left'>" +
                "      <Border Background='#2A2D3A' CornerRadius='7'/>" +
                "      <Image Source='{Binding Icon}' Width='26' Height='26' RenderOptions.BitmapScalingMode='HighQuality'/>" +
                "    </Grid>" +
                "    <StackPanel Grid.Column='1' VerticalAlignment='Center' Margin='8,0,10,0'>" +
                "      <TextBlock Text='{Binding Title}' TextWrapping='{Binding TitleWrapping}' FontFamily='Microsoft YaHei UI, Segoe UI' FontSize='14.5' FontWeight='SemiBold' Foreground='#F3F4F6' TextTrimming='CharacterEllipsis' LineHeight='21'/>" +
                "      <TextBlock Text='{Binding Subtitle}' FontFamily='Microsoft YaHei UI, Segoe UI' FontSize='11.5' Foreground='#9CA3AF' TextTrimming='CharacterEllipsis' Margin='0,3,0,0'/>" +
                "    </StackPanel>" +
                "    <Border Grid.Column='2' Background='#282A36' BorderBrush='#3E4254' BorderThickness='1' CornerRadius='5' Padding='7,2' VerticalAlignment='Top' Margin='0,4,0,0'>" +
                "      <TextBlock Text='{Binding BadgeText}' FontFamily='Microsoft YaHei UI, Segoe UI' FontSize='11' Foreground='#CBD5E1'/>" +
                "    </Border>" +
                "  </Grid>" +
                "</DataTemplate>";
            return (DataTemplate)XamlReader.Parse(xaml);
        }

        public void ToggleVisibility()
        {
            if (IsVisible)
            {
                HideLauncher();
            }
            else
            {
                ShowLauncher();
            }
        }

        public void ShowLauncher()
        {
            PositionOnCurrentMonitor();
            _searchBox.Text = "";
            ClearResults();
            UpdateModePill(null, null);
            ActivateAndFocusLauncher();
        }

        public void ShowFavorites()
        {
            PositionOnCurrentMonitor();
            ActivateAndFocusLauncher();
            _searchBox.Text = "??";
            _searchBox.CaretIndex = _searchBox.Text.Length;
        }

        private void ActivateAndFocusLauncher()
        {
            _suppressDeactivate = true;
            _shownAtUtc = DateTime.UtcNow;
            _sawMouseUpSinceShow = !IsMouseButtonPressed();

            try
            {
                Show();
                AttachHwndHook();
                ForceForeground();
                _searchBox.Focus();
                Keyboard.Focus(_searchBox);
                if (_outsideClickTimer != null) _outsideClickTimer.Start();
            }
            finally
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate()
                {
                    _suppressDeactivate = false;
                    if (IsVisible)
                    {
                        IntPtr hwnd = new WindowInteropHelper(this).Handle;
                        if (hwnd != IntPtr.Zero && GetForegroundWindow() != hwnd)
                        {
                            ForceForeground();
                        }
                        _searchBox.Focus();
                        Keyboard.Focus(_searchBox);
                    }
                }));
            }
        }

        public void HideLauncher()
        {
            if (_outsideClickTimer != null) _outsideClickTimer.Stop();
            _suppressDeactivate = false;
            CancelPendingTranslation();
            CancelPendingAi();
            Hide();
        }

        private void AttachHwndHook()
        {
            if (_hwndHookAttached) return;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            HwndSource src = HwndSource.FromHwnd(hwnd);
            if (src != null)
            {
                src.AddHook(LauncherWndProc);
                _hwndHookAttached = true;
            }
        }

        private IntPtr LauncherWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_SYSCOMMAND && (wParam.ToInt32() & 0xFFF0) == SC_KEYMENU)
            {
                // Prevent Alt key release after Alt+Space from toggling invisible Win32 menu mode
                handled = true;
                return IntPtr.Zero;
            }
            return IntPtr.Zero;
        }

        private static bool IsMouseButtonPressed()
        {
            return (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0 ||
                   (GetAsyncKeyState(VK_RBUTTON) & 0x8000) != 0;
        }

        private void OnOutsideClickTimerTick(object sender, EventArgs e)
        {
            if (!IsVisible)
            {
                _outsideClickTimer.Stop();
                return;
            }
            if (_suppressDeactivate || (DateTime.UtcNow - _shownAtUtc).TotalMilliseconds < 150)
            {
                return;
            }

            bool mouseDown = IsMouseButtonPressed();
            if (!mouseDown)
            {
                _sawMouseUpSinceShow = true;
                return;
            }
            if (!_sawMouseUpSinceShow) return;

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            POINT pt;
            RECT rc;
            if (GetCursorPos(out pt) && GetWindowRect(hwnd, out rc))
            {
                bool inside = pt.X >= rc.Left && pt.X <= rc.Right && pt.Y >= rc.Top && pt.Y <= rc.Bottom;
                if (!inside)
                {
                    HideLauncher();
                }
            }
        }

        private void PositionOnCurrentMonitor()
        {
            Rect work = SystemParameters.WorkArea;
            try
            {
                System.Drawing.Point cursor = System.Windows.Forms.Cursor.Position;
                System.Windows.Forms.Screen screen = System.Windows.Forms.Screen.FromPoint(cursor);
                System.Drawing.Rectangle b = screen.WorkingArea;
                PresentationSource source = PresentationSource.FromVisual(this);
                double scaleX = 1.0;
                double scaleY = 1.0;
                if (source != null && source.CompositionTarget != null)
                {
                    scaleX = source.CompositionTarget.TransformFromDevice.M11;
                    scaleY = source.CompositionTarget.TransformFromDevice.M22;
                }
                work = new Rect(b.Left * scaleX, b.Top * scaleY, b.Width * scaleX, b.Height * scaleY);
            }
            catch
            {
            }

            Left = work.Left + (work.Width - Width) / 2.0;
            Top = work.Top + Math.Max(60.0, work.Height * 0.18);
        }

        private void ForceForeground()
        {
            IntPtr hwnd = new WindowInteropHelper(this).EnsureHandle();
            IntPtr fgHwnd = GetForegroundWindow();
            if (fgHwnd != IntPtr.Zero && fgHwnd != hwnd)
            {
                SetForegroundWindow(hwnd);
                if (GetForegroundWindow() != hwnd)
                {
                    uint pid;
                    uint fgThread = GetWindowThreadProcessId(fgHwnd, out pid);
                    uint curThread = GetCurrentThreadId();
                    if (fgThread != 0 && fgThread != curThread)
                    {
                        AttachThreadInput(fgThread, curThread, true);
                        BringWindowToTop(hwnd);
                        SetForegroundWindow(hwnd);
                        AttachThreadInput(fgThread, curThread, false);
                    }
                    else
                    {
                        BringWindowToTop(hwnd);
                        SetForegroundWindow(hwnd);
                    }
                }
            }
            else
            {
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
            }
            Activate();
        }

        private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressSearchChanged) return;

            string raw = _searchBox.Text ?? "";
            bool hasText = raw.Length > 0;
            _placeholderText.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
            _clearBtn.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;

            CancelPendingTranslation();
            CancelPendingAi();

            if (string.IsNullOrWhiteSpace(raw))
            {
                UpdateModePill(null, null);
                ClearResults();
                return;
            }

            // -1. Check AI Favorites mode (?? or ？？)
            string favQuery;
            if (AiFavoritesService.TryParseFavoritesInput(raw, out favQuery))
            {
                UpdateModePill("AI 收藏", Color.FromRgb(217, 119, 6));
                List<SearchResultItem> favItems = BuildFavoriteResultItems(favQuery, 15);
                if (favItems.Count == 0)
                {
                    SetResults(new List<SearchResultItem>
                    {
                        new SearchResultItem
                        {
                            Kind = ResultKind.Hint,
                            Title = string.IsNullOrWhiteSpace(favQuery) ? "暂无收藏的 AI 回答" : "未找到匹配的 AI 收藏",
                            Subtitle = "在 AI 回答顶部点击“☆ 收藏”后，可随时输入 ?? 或点击 ★ 打开回顾",
                            BadgeText = "收藏",
                            Icon = CreateGlyphBadge("★", Color.FromRgb(217, 119, 6))
                        }
                    });
                }
                else
                {
                    SetResults(favItems);
                }
                return;
            }

            // 0. Check AI Q&A prefix (? or ？)
            string aiQuestion;
            if (AiChatService.TryParseInput(raw, out aiQuestion))
            {
                UpdateModePill("问 AI", Color.FromRgb(139, 92, 246));
                if (string.IsNullOrWhiteSpace(aiQuestion))
                {
                    List<SearchResultItem> list = new List<SearchResultItem>
                    {
                        new SearchResultItem
                        {
                            Kind = ResultKind.Hint,
                            Title = "AI 问答模式",
                            Subtitle = "请输入问题（例如 ?什么是TCP协议），输入完成后按 Enter 提交；输入 ?? 专搜收藏",
                            BadgeText = "AI",
                            Icon = CreateGlyphBadge("AI", Color.FromRgb(139, 92, 246))
                        }
                    };
                    List<SearchResultItem> recentFavs = BuildFavoriteResultItems("", 6);
                    for (int i = 0; i < recentFavs.Count; i++)
                    {
                        list.Add(recentFavs[i]);
                    }
                    SetResults(list);
                    return;
                }

                AppSettings curSettings = _getSettings != null ? _getSettings() : new AppSettings();
                AiAnswerResponse cachedAi;
                if (_aiChat != null && _aiChat.TryGetCached(aiQuestion, curSettings, out cachedAi))
                {
                    ShowAiAnswerResult(cachedAi);
                    return;
                }

                AiProfile activeProfile = curSettings != null ? curSettings.GetActiveAiProfile() : null;
                string engineLabel;
                if (activeProfile != null)
                {
                    if (string.Equals(activeProfile.Provider, "custom", StringComparison.OrdinalIgnoreCase))
                    {
                        engineLabel = string.Format("{0} ({1})",
                            string.IsNullOrWhiteSpace(activeProfile.Name) ? "自定义 AI" : activeProfile.Name,
                            string.IsNullOrWhiteSpace(activeProfile.Model) ? "未设模型" : activeProfile.Model);
                    }
                    else
                    {
                        engineLabel = string.Format("{0} (无需 Key)",
                            string.IsNullOrWhiteSpace(activeProfile.Name) ? "免费内置 AI" : activeProfile.Name);
                    }
                }
                else
                {
                    engineLabel = "免费内置 AI (无需 Key)";
                }

                List<SearchResultItem> aiPromptList = new List<SearchResultItem>
                {
                    new SearchResultItem
                    {
                        Kind = ResultKind.AiPrompt,
                        Title = "向 AI 提问：" + aiQuestion,
                        Subtitle = string.Format("引擎: {0} · 按 Enter 提交提问", engineLabel),
                        BadgeText = "按 Enter 提交",
                        Icon = CreateGlyphBadge("AI", Color.FromRgb(139, 92, 246)),
                        AiQuestionText = aiQuestion
                    }
                };
                List<SearchResultItem> matchedFavs = BuildFavoriteResultItems(aiQuestion, 3);
                for (int i = 0; i < matchedFavs.Count; i++)
                {
                    aiPromptList.Add(matchedFavs[i]);
                }
                SetResults(aiPromptList);
                return;
            }

            // 1. Check Translation prefix (|| foreign->zh or | zh->en)
            TranslateQuery tq = TranslatorService.ParseInput(raw);
            if (tq != null)
            {
                if (tq.Direction == TranslateDirection.ToEnglish)
                {
                    UpdateModePill("中 → 英", Color.FromRgb(16, 185, 129));
                }
                else
                {
                    UpdateModePill("外 → 中", Color.FromRgb(245, 158, 11));
                }

                if (string.IsNullOrWhiteSpace(tq.Text))
                {
                    SetResults(new List<SearchResultItem>
                    {
                        new SearchResultItem
                        {
                            Kind = ResultKind.Hint,
                            Title = tq.Direction == TranslateDirection.ToEnglish ? "中译英模式" : "外译中模式",
                            Subtitle = tq.Direction == TranslateDirection.ToEnglish ? "继续输入需要翻译的中文内容..." : "继续输入需要翻译的外文内容...",
                            BadgeText = "翻译",
                            Icon = CreateGlyphBadge("译", Color.FromRgb(16, 185, 129))
                        }
                    });
                    return;
                }

                _pendingTranslateQuery = tq;
                SetResults(new List<SearchResultItem>
                {
                    new SearchResultItem
                    {
                        Kind = ResultKind.Hint,
                        Title = "正在翻译...",
                        Subtitle = tq.Text,
                        BadgeText = tq.Direction == TranslateDirection.ToEnglish ? "中 → 英" : "外 → 中",
                        Icon = CreateGlyphBadge("译", Color.FromRgb(56, 189, 248))
                    }
                });
                _translateDebounceTimer.Stop();
                _translateDebounceTimer.Start();
                return;
            }

            // 2. Check Folder Search prefix (> / ＞ / 》)
            string folderQuery;
            if (FolderIndexerService.TryParseInput(raw, out folderQuery))
            {
                UpdateModePill("文件夹", Color.FromRgb(217, 119, 6));
                List<SearchResultItem> folderResults = _folderIndexer != null
                    ? _folderIndexer.Search(folderQuery, 8)
                    : new List<SearchResultItem>();

                if (folderResults.Count == 0)
                {
                    SetResults(new List<SearchResultItem>
                    {
                        new SearchResultItem
                        {
                            Kind = ResultKind.Hint,
                            Title = "未找到匹配的文件夹",
                            Subtitle = "可输入文件夹名、拼音/简拼，或输入路径（如 D:\\AI\\）浏览目录",
                            BadgeText = "提示",
                            Icon = CreateGlyphBadge("?", Color.FromRgb(107, 114, 128))
                        }
                    });
                }
                else
                {
                    SetResults(folderResults);
                }
                return;
            }

            // 3. Check Arithmetic Expression
            CalculationResult calc = CalculatorService.TryEvaluate(raw);
            if (calc != null)
            {
                UpdateModePill("计算", Color.FromRgb(14, 165, 233));
                SetResults(new List<SearchResultItem>
                {
                    new SearchResultItem
                    {
                        Kind = ResultKind.Calculator,
                        Title = "= " + calc.ResultText,
                        Subtitle = string.Format("按 Enter 复制结果「{0}」 · 点击此项复制「{1}」", calc.ResultText, calc.FullFormulaText),
                        BadgeText = "计算器",
                        Icon = CreateGlyphBadge("=", Color.FromRgb(14, 165, 233)),
                        CopyOnEnterText = calc.ResultText,
                        CopyOnClickText = calc.FullFormulaText
                    }
                });
                return;
            }

            // 4. App & System Power Actions Search (English / Pinyin / Name)
            List<KeyValuePair<int, SearchResultItem>> merged = _indexer.SearchScored(raw, 8);
            if (_powerActions != null)
            {
                List<KeyValuePair<int, SearchResultItem>> powerMatches = _powerActions.SearchScored(raw);
                for (int i = 0; i < powerMatches.Count; i++)
                {
                    merged.Add(powerMatches[i]);
                }
            }

            merged.Sort(delegate(KeyValuePair<int, SearchResultItem> a, KeyValuePair<int, SearchResultItem> b)
            {
                return b.Key.CompareTo(a.Key);
            });

            List<SearchResultItem> combinedResults = new List<SearchResultItem>();
            int limit = Math.Min(8, merged.Count);
            for (int i = 0; i < limit; i++)
            {
                combinedResults.Add(merged[i].Value);
            }

            if (combinedResults.Count == 0)
            {
                UpdateModePill("应用", Color.FromRgb(99, 102, 241));
                SetResults(new List<SearchResultItem>
                {
                    new SearchResultItem
                    {
                        Kind = ResultKind.Hint,
                        Title = "未找到匹配的应用或命令",
                        Subtitle = "可输入应用拼音/英文、睡眠/休眠、算式、> 文件夹，或 | / || 翻译",
                        BadgeText = "提示",
                        Icon = CreateGlyphBadge("?", Color.FromRgb(107, 114, 128))
                    }
                });
            }
            else
            {
                if (combinedResults[0].Kind == ResultKind.SystemAction)
                {
                    UpdateModePill("电源", Color.FromRgb(79, 70, 229));
                }
                else
                {
                    UpdateModePill("应用", Color.FromRgb(99, 102, 241));
                }
                SetResults(combinedResults);
            }
        }

        private async void OnTranslateDebounceTick(object sender, EventArgs e)
        {
            _translateDebounceTimer.Stop();
            TranslateQuery query = _pendingTranslateQuery;
            if (query == null || string.IsNullOrWhiteSpace(query.Text)) return;

            CancellationTokenSource cts = new CancellationTokenSource();
            _translateCts = cts;
            AppSettings settings = _getSettings != null ? _getSettings() : new AppSettings();

            try
            {
                TranslationResponse resp = await _translator.TranslateAsync(query, settings, cts.Token);
                if (cts.IsCancellationRequested) return;

                if (resp != null && resp.Candidates.Count > 0)
                {
                    List<SearchResultItem> list = new List<SearchResultItem>();
                    Color badgeColor = (query.Direction == TranslateDirection.ToEnglish)
                        ? Color.FromRgb(16, 185, 129)
                        : Color.FromRgb(245, 158, 11);

                    for (int i = 0; i < resp.Candidates.Count; i++)
                    {
                        TranslationCandidate c = resp.Candidates[i];
                        list.Add(new SearchResultItem
                        {
                            Kind = ResultKind.Translation,
                            Title = c.Text,
                            Subtitle = c.Detail,
                            BadgeText = resp.ProviderName ?? "翻译",
                            Icon = CreateGlyphBadge("译", badgeColor),
                            CopyOnEnterText = c.Text,
                            CopyOnClickText = c.Text
                        });
                    }
                    SetResults(list);
                }
                else
                {
                    SetResults(new List<SearchResultItem>
                    {
                        new SearchResultItem
                        {
                            Kind = ResultKind.Hint,
                            Title = "翻译失败",
                            Subtitle = (resp != null && !string.IsNullOrEmpty(resp.ErrorMessage)) ? resp.ErrorMessage : "未获取到翻译结果",
                            BadgeText = "错误",
                            Icon = CreateGlyphBadge("!", Color.FromRgb(239, 68, 68))
                        }
                    });
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!cts.IsCancellationRequested)
                {
                    SetResults(new List<SearchResultItem>
                    {
                        new SearchResultItem
                        {
                            Kind = ResultKind.Hint,
                            Title = "翻译异常",
                            Subtitle = ex.Message,
                            BadgeText = "错误",
                            Icon = CreateGlyphBadge("!", Color.FromRgb(239, 68, 68))
                        }
                    });
                }
            }
        }

        private void CancelPendingTranslation()
        {
            if (_translateDebounceTimer != null) _translateDebounceTimer.Stop();
            if (_translateCts != null)
            {
                _translateCts.Cancel();
                _translateCts.Dispose();
                _translateCts = null;
            }
        }

        private void CancelPendingAi()
        {
            if (_aiCts != null)
            {
                _aiCts.Cancel();
                _aiCts.Dispose();
                _aiCts = null;
            }
        }

        private async void TriggerAiAskAsync(string question)
        {
            if (_aiChat == null || string.IsNullOrWhiteSpace(question)) return;

            CancelPendingAi();
            CancellationTokenSource cts = new CancellationTokenSource();
            _aiCts = cts;
            AppSettings settings = _getSettings != null ? _getSettings() : new AppSettings();

            SetResults(new List<SearchResultItem>
            {
                new SearchResultItem
                {
                    Kind = ResultKind.Hint,
                    Title = "AI 正在思考...",
                    Subtitle = question,
                    BadgeText = "问 AI",
                    Icon = CreateGlyphBadge("AI", Color.FromRgb(139, 92, 246))
                }
            });

            try
            {
                AiAnswerResponse resp = await _aiChat.AskAsync(question, settings, cts.Token);
                if (cts.IsCancellationRequested) return;

                if (resp != null && resp.Success)
                {
                    ShowAiAnswerResult(resp);
                }
                else
                {
                    SetResults(new List<SearchResultItem>
                    {
                        new SearchResultItem
                        {
                            Kind = ResultKind.AiPrompt,
                            Title = "AI 回答失败（按 Enter 重试）",
                            Subtitle = (resp != null && !string.IsNullOrEmpty(resp.ErrorMessage)) ? resp.ErrorMessage : "未获取到有效回复，可按 Enter 重试或在设置中配置自定义 AI",
                            BadgeText = "重试",
                            Icon = CreateGlyphBadge("!", Color.FromRgb(239, 68, 68)),
                            AiQuestionText = question
                        }
                    });
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!cts.IsCancellationRequested)
                {
                    SetResults(new List<SearchResultItem>
                    {
                        new SearchResultItem
                        {
                            Kind = ResultKind.Hint,
                            Title = "AI 请求异常",
                            Subtitle = ex.Message,
                            BadgeText = "错误",
                            Icon = CreateGlyphBadge("!", Color.FromRgb(239, 68, 68))
                        }
                    });
                }
            }
        }

        private List<SearchResultItem> BuildFavoriteResultItems(string query, int maxResults)
        {
            List<SearchResultItem> list = new List<SearchResultItem>();
            if (_aiFavorites == null) return list;

            List<AiFavoriteItem> favs = _aiFavorites.Search(query, maxResults);
            for (int i = 0; i < favs.Count; i++)
            {
                AiFavoriteItem fav = favs[i];
                string preview = AiFavoritesService.BuildAnswerPreview(fav.AnswerMarkdown);
                string modelInfo = string.IsNullOrEmpty(fav.ModelUsed) ? fav.ProviderLabel : (fav.ProviderLabel + " · " + fav.ModelUsed);
                list.Add(new SearchResultItem
                {
                    Kind = ResultKind.AiFavorite,
                    Title = fav.Question,
                    Subtitle = string.Format("{0} | {1}  (Enter 打开 · Del 删除)", modelInfo, preview),
                    BadgeText = string.IsNullOrEmpty(fav.CreatedAt) ? "已收藏" : fav.CreatedAt,
                    Icon = CreateGlyphBadge("★", Color.FromRgb(217, 119, 6)),
                    Favorite = fav
                });
            }
            return list;
        }

        private void OpenSavedFavorite(AiFavoriteItem fav)
        {
            if (fav == null) return;

            _suppressSearchChanged = true;
            try
            {
                _searchBox.Text = "? " + fav.Question;
                _searchBox.CaretIndex = _searchBox.Text.Length;
                _placeholderText.Visibility = Visibility.Collapsed;
                _clearBtn.Visibility = Visibility.Visible;
            }
            finally
            {
                _suppressSearchChanged = false;
            }

            UpdateModePill("AI 收藏", Color.FromRgb(217, 119, 6));
            ShowAiAnswerResult(new AiAnswerResponse
            {
                Question = fav.Question,
                AnswerText = fav.AnswerMarkdown,
                ProviderLabel = fav.ProviderLabel,
                ModelUsed = fav.ModelUsed
            });
        }

        private void ShowAiAnswerResult(AiAnswerResponse resp)
        {
            if (resp == null || !resp.Success) return;

            _items.Clear();
            _resultsList.Visibility = Visibility.Collapsed;
            _divider.Visibility = Visibility.Visible;

            _currentAiQuestion = resp.Question ?? "";
            _currentAiAnswerRaw = resp.AnswerText;
            _currentAiProviderLabel = resp.ProviderLabel ?? "AI";
            _currentAiModelUsed = resp.ModelUsed ?? "";

            _aiMetaText.Text = string.Format("{0} ({1}) · 可鼠标划选局部复制，Esc 或点外部关闭",
                _currentAiProviderLabel,
                string.IsNullOrEmpty(_currentAiModelUsed) ? "默认模型" : _currentAiModelUsed);
            _aiCopyAllBtn.Content = "复制全文";

            bool alreadyFav = _aiFavorites != null && _aiFavorites.IsFavorited(_currentAiQuestion, _currentAiAnswerRaw);
            UpdateFavoriteButtonVisual(alreadyFav);

            _aiMarkdownBox.Document = MarkdownRenderer.Render(resp.AnswerText);
            _aiMarkdownBox.ScrollToHome();
            _aiAnswerPanel.Visibility = Visibility.Visible;
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                HideLauncher();
            }
        }

        private void OnSearchBoxPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Down)
            {
                if (_items.Count > 0)
                {
                    int next = _resultsList.SelectedIndex + 1;
                    if (next >= _items.Count) next = 0;
                    _resultsList.SelectedIndex = next;
                    _resultsList.ScrollIntoView(_resultsList.SelectedItem);
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Up)
            {
                if (_items.Count > 0)
                {
                    int prev = _resultsList.SelectedIndex - 1;
                    if (prev < 0) prev = _items.Count - 1;
                    _resultsList.SelectedIndex = prev;
                    _resultsList.ScrollIntoView(_resultsList.SelectedItem);
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Tab)
            {
                SearchResultItem selected = _resultsList.SelectedItem as SearchResultItem;
                if (selected != null && selected.Kind == ResultKind.Folder && selected.Folder != null)
                {
                    e.Handled = true;
                    string path = selected.Folder.FullPath;
                    if (!path.EndsWith("\\", StringComparison.Ordinal)) path += "\\";
                    _searchBox.Text = "> " + path;
                    _searchBox.CaretIndex = _searchBox.Text.Length;
                }
            }
            else if (e.Key == Key.Delete)
            {
                SearchResultItem selected = _resultsList.SelectedItem as SearchResultItem;
                if (selected != null && selected.Kind == ResultKind.AiFavorite && selected.Favorite != null && _aiFavorites != null)
                {
                    e.Handled = true;
                    _aiFavorites.RemoveById(selected.Favorite.Id);
                    ToastWindow.ShowMessage("已删除收藏");
                    OnSearchTextChanged(_searchBox, null);
                }
            }
            else if (e.Key == Key.Enter || e.Key == Key.Return)
            {
                e.Handled = true;
                bool isCtrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                ExecuteSelectedItem(false, isCtrl);
            }
        }

        private void OnResultsMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            SearchResultItem item = FindClickedResultItem(e.OriginalSource as DependencyObject);
            if (item == null) return;

            _resultsList.SelectedItem = item;
            ExecuteItem(item, true, false);
        }

        private void OnResultsMouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            SearchResultItem item = FindClickedResultItem(e.OriginalSource as DependencyObject);
            if (item == null) return;

            e.Handled = true;
            _resultsList.SelectedItem = item;
            ExecuteItem(item, true, true);
        }

        private static SearchResultItem FindClickedResultItem(DependencyObject dep)
        {
            while (dep != null && !(dep is ListBoxItem))
            {
                dep = VisualTreeHelper.GetParent(dep);
            }
            ListBoxItem itemContainer = dep as ListBoxItem;
            return itemContainer != null ? (itemContainer.DataContext as SearchResultItem) : null;
        }

        private void ExecuteSelectedItem(bool isMouseClick, bool isCopySecondary)
        {
            if (_items.Count == 0) return;
            SearchResultItem item = _resultsList.SelectedItem as SearchResultItem;
            if (item == null) item = _items[0];
            ExecuteItem(item, isMouseClick, isCopySecondary);
        }

        private void ExecuteItem(SearchResultItem item, bool isMouseClick, bool isCopySecondary)
        {
            if (item == null) return;

            if (item.Kind == ResultKind.Calculator)
            {
                string toCopy = isMouseClick ? item.CopyOnClickText : item.CopyOnEnterText;
                if (!string.IsNullOrEmpty(toCopy))
                {
                    CopyToClipboard(toCopy);
                    HideLauncher();
                    ToastWindow.ShowMessage(isMouseClick
                        ? ("已复制公式: " + toCopy)
                        : ("已复制结果: " + toCopy));
                }
            }
            else if (item.Kind == ResultKind.Translation)
            {
                string toCopy = isMouseClick ? item.CopyOnClickText : item.CopyOnEnterText;
                if (!string.IsNullOrEmpty(toCopy))
                {
                    CopyToClipboard(toCopy);
                    HideLauncher();
                    ToastWindow.ShowMessage("已复制译文: " + toCopy);
                }
            }
            else if (item.Kind == ResultKind.AiPrompt && !string.IsNullOrWhiteSpace(item.AiQuestionText))
            {
                if (!isCopySecondary)
                {
                    TriggerAiAskAsync(item.AiQuestionText);
                }
            }
            else if (item.Kind == ResultKind.AiFavorite && item.Favorite != null)
            {
                if (isCopySecondary)
                {
                    CopyToClipboard(item.Favorite.Question + "\n\n" + item.Favorite.AnswerMarkdown);
                    ToastWindow.ShowMessage("已复制收藏的问题与回答");
                }
                else
                {
                    OpenSavedFavorite(item.Favorite);
                }
            }
            else if (item.Kind == ResultKind.AiAnswer)
            {
                string toCopy = isMouseClick ? item.CopyOnClickText : item.CopyOnEnterText;
                if (!string.IsNullOrEmpty(toCopy))
                {
                    CopyToClipboard(toCopy);
                    HideLauncher();
                    ToastWindow.ShowMessage("已复制 AI 回答");
                }
            }
            else if (item.Kind == ResultKind.Folder && item.Folder != null)
            {
                if (isCopySecondary)
                {
                    CopyToClipboard(item.Folder.FullPath);
                    HideLauncher();
                    ToastWindow.ShowMessage("已复制路径: " + item.Folder.FullPath);
                }
                else
                {
                    HideLauncher();
                    string err;
                    if (!FolderIndexerService.OpenFolder(item.Folder, out err))
                    {
                        ToastWindow.ShowMessage("打开失败: " + (err ?? "未知错误"));
                    }
                }
            }
            else if (item.Kind == ResultKind.SystemAction && item.PowerAction.HasValue)
            {
                if (!isCopySecondary)
                {
                    HideLauncher();
                    PowerActionService.ExecuteAsync(item.PowerAction.Value, delegate(string err)
                    {
                        ToastWindow.ShowMessage(err);
                    });
                }
            }
            else if (item.Kind == ResultKind.App && item.App != null)
            {
                if (isCopySecondary && !string.IsNullOrEmpty(item.App.TargetPath))
                {
                    CopyToClipboard(item.App.TargetPath);
                    HideLauncher();
                    ToastWindow.ShowMessage("已复制路径: " + item.App.TargetPath);
                }
                else
                {
                    HideLauncher();
                    string err;
                    if (!AppIndexerService.LaunchApp(item.App, out err))
                    {
                        ToastWindow.ShowMessage("启动失败: " + (err ?? "未知错误"));
                    }
                }
            }
        }

        private static void CopyToClipboard(string text)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Clipboard.SetDataObject(text, true);
                    return;
                }
                catch
                {
                    Thread.Sleep(25);
                }
            }
        }

        private void SetResults(List<SearchResultItem> newItems)
        {
            _aiAnswerPanel.Visibility = Visibility.Collapsed;
            _currentAiAnswerRaw = null;

            _items.Clear();
            for (int i = 0; i < newItems.Count; i++)
            {
                _items.Add(newItems[i]);
            }

            if (_items.Count > 0)
            {
                _divider.Visibility = Visibility.Visible;
                _resultsList.Visibility = Visibility.Visible;
                _resultsList.SelectedIndex = 0;
            }
            else
            {
                _divider.Visibility = Visibility.Collapsed;
                _resultsList.Visibility = Visibility.Collapsed;
            }
        }

        private void ClearResults()
        {
            _aiAnswerPanel.Visibility = Visibility.Collapsed;
            _currentAiAnswerRaw = null;
            _items.Clear();
            _divider.Visibility = Visibility.Collapsed;
            _resultsList.Visibility = Visibility.Collapsed;
        }

        private void UpdateModePill(string text, Color? color)
        {
            if (string.IsNullOrEmpty(text) || !color.HasValue)
            {
                _modePill.Visibility = Visibility.Collapsed;
            }
            else
            {
                _modePillText.Text = text;
                _modePill.Background = new SolidColorBrush(color.Value);
                _modePill.Visibility = Visibility.Visible;
            }
        }

        private static readonly Dictionary<string, ImageSource> _glyphCache = new Dictionary<string, ImageSource>();

        private static ImageSource CreateGlyphBadge(string glyph, Color bgColor)
        {
            string key = glyph + "|" + bgColor.ToString();
            ImageSource cached;
            if (_glyphCache.TryGetValue(key, out cached)) return cached;

            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(bgColor), null, new Rect(0, 0, 26, 26), 6, 6);
                FormattedText ft = new FormattedText(
                    glyph,
                    System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Microsoft YaHei UI, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                    14,
                    Brushes.White,
                    1.0);
                double x = (26.0 - ft.Width) / 2.0;
                double y = (26.0 - ft.Height) / 2.0;
                dc.DrawText(ft, new Point(x, y));
            }
            System.Windows.Media.Imaging.RenderTargetBitmap rtb =
                new System.Windows.Media.Imaging.RenderTargetBitmap(26, 26, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            _glyphCache[key] = rtb;
            return rtb;
        }
    }
}
