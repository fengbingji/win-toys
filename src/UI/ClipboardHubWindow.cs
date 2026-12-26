using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using WinToys.Models;
using WinToys.Services;

namespace WinToys.UI
{
    public sealed class ClipboardHubWindow : Window
    {
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        private AppSettings _settings;
        private readonly ClipboardHistoryService _clipboard;
        private readonly SnippetService _snippets;
        private readonly Action _saveSettingsCallback;

        private IntPtr _previousForegroundHwnd = IntPtr.Zero;
        private DateTime _lastShownUtc = DateTime.MinValue;
        private bool _suppressServiceRefresh = false;
        private bool _clipboardDirty = true;
        private bool _randomDirty = true;
        private bool _snippetsDirty = true;
        private DispatcherTimer _clipSearchTimer;
        private DispatcherTimer _snipSearchTimer;
        private Border _pressedCard = null;
        private bool _isInitializing = true;
        private int _activeTabIndex = 0; // 0: Clipboard, 1: Random, 2: Snippets
        private string _editingSnippetId = null;

        private static readonly ControlTemplate CachedRoundedBtn4 = CreateRoundedButtonTemplate(4);
        private static readonly ControlTemplate CachedRoundedBtn6 = CreateRoundedButtonTemplate(6);
        private static readonly Style CachedDarkTextBoxStyle = CreateRoundedTextBoxStyle();

        // Top tab buttons
        private Button _tabClipboardBtn;
        private Button _tabRandomBtn;
        private Button _tabSnippetsBtn;
        private TextBlock _footerStatusText;
        private TextBlock _footerShortcutHintText;

        // Tab views
        private Grid _clipboardView;
        private Grid _randomView;
        private Grid _snippetsView;

        // Clipboard tab controls
        private TextBox _clipSearchBox;
        private StackPanel _clipListPanel;
        private TextBlock _clipCountText;

        // Random tab controls
        private ComboBox _randKindCombo;
        private TextBox _randLengthBox;
        private CheckBox _randDigitsCheck;
        private CheckBox _randLowerCheck;
        private CheckBox _randUpperCheck;
        private CheckBox _randSymbolsCheck;
        private CheckBox _randAmbiguousCheck;
        private TextBox _randExcludeBox;
        private StackPanel _randListPanel;

        // Snippets tab controls
        private TextBox _snipSearchBox;
        private Border _snipEditorPanel;
        private TextBlock _snipEditorHeader;
        private TextBox _snipTitleBox;
        private TextBox _snipNoteBox;
        private TextBox _snipContentBox;
        private StackPanel _snipListPanel;

        private static readonly Brush CardBgBrush = CreateFrozenBrush(0x1C, 0x1D, 0x24);
        private static readonly Brush CardBorderBrush = CreateFrozenBrush(0x36, 0x3A, 0x48);
        private static readonly Brush RowBgBrush = CreateFrozenBrush(0x23, 0x25, 0x2E);
        private static readonly Brush RowHoverBrush = CreateFrozenBrush(0x2C, 0x30, 0x3C);
        private static readonly Brush RowBorderBrush = CreateFrozenBrush(0x33, 0x37, 0x44);
        private static readonly Brush PinnedBorderBrush = CreateFrozenBrush(0x8A, 0x62, 0x18);
        private static readonly Brush AccentBlueBrush = CreateFrozenBrush(0x00, 0x78, 0xD4);
        private static readonly Brush AccentBlueHoverBrush = CreateFrozenBrush(0x14, 0x86, 0xE0);
        private static readonly Brush MutedTextBrush = CreateFrozenBrush(0x9C, 0xA3, 0xAF);
        private static readonly Brush PrimaryTextBrush = CreateFrozenBrush(0xF3, 0xF4, 0xF6);
        private static readonly Brush InputBgBrush = CreateFrozenBrush(0x15, 0x16, 0x1C);
        private static readonly Brush SubtleBtnBgBrush = CreateFrozenBrush(0x2D, 0x30, 0x3B);
        private static readonly Brush SubtleBtnHoverBrush = CreateFrozenBrush(0x3A, 0x3E, 0x4C);
        private static readonly Brush DangerSolidBgBrush = CreateFrozenBrush(0x7E, 0x3D, 0x42);
        private static readonly Brush DangerSolidHoverBrush = CreateFrozenBrush(0x97, 0x4A, 0x50);
        private static readonly Brush DangerSolidTextBrush = CreateFrozenBrush(0xFA, 0xEB, 0xEB);
        private static readonly Brush GoldTextBrush = CreateFrozenBrush(0xFB, 0xBF, 0x24);
        private static readonly Brush GreenTextBrush = CreateFrozenBrush(0x34, 0xD3, 0x99);

        public ClipboardHubWindow(
            AppSettings settings,
            ClipboardHistoryService clipboard,
            SnippetService snippets,
            Action saveSettingsCallback)
        {
            _settings = settings ?? new AppSettings();
            _clipboard = clipboard;
            _snippets = snippets;
            _saveSettingsCallback = saveSettingsCallback;

            Width = 600;
            Height = 560;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            Title = "WinToys 剪贴板中心";

            UiThemeHelper.ApplyAppWindowIcon(this);
            UiThemeHelper.ApplyDarkScrollBarResource(this);

            BuildUi();
            LoadRandomPreferencesToUi();
            _isInitializing = false;

            if (_clipboard != null)
            {
                _clipboard.HistoryChanged += OnServiceDataChanged;
            }
            if (_snippets != null)
            {
                _snippets.SnippetsChanged += OnServiceDataChanged;
            }

            PreviewKeyDown += OnWindowPreviewKeyDown;
            Deactivated += delegate(object sender, EventArgs e)
            {
                if (!IsVisible) return;
                if (_settings != null && !_settings.ClipboardCloseOnDeactivate)
                {
                    return;
                }
                double elapsedMs = (DateTime.UtcNow - _lastShownUtc).TotalMilliseconds;
                if (elapsedMs < 350)
                {
                    // Guard against instant Win+V focus bounce when LWin is released
                    Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        if (IsVisible &&
                            (_settings == null || _settings.ClipboardCloseOnDeactivate) &&
                            (DateTime.UtcNow - _lastShownUtc).TotalMilliseconds < 450)
                        {
                            ForceForeground();
                        }
                    }));
                    return;
                }
                HideHub();
            };

            SwitchTab(0);
        }

        public void UpdateSettings(AppSettings updated)
        {
            _settings = updated ?? new AppSettings();
            UpdateFooterCloseHint();
        }

        private void UpdateFooterCloseHint()
        {
            if (_footerShortcutHintText == null) return;
            bool closeOnDeactivate = _settings == null || _settings.ClipboardCloseOnDeactivate;
            _footerShortcutHintText.Text = closeOnDeactivate
                ? "Ctrl+1/2/3 切换 · 点外部或 Esc 关闭"
                : "Ctrl+1/2/3 切换 · 仅点 ✕ / Esc 关闭";
        }

        private void OnServiceDataChanged()
        {
            if (_suppressServiceRefresh) return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    OnServiceDataChanged();
                }));
                return;
            }
            _clipboardDirty = true;
            _snippetsDirty = true;
            if (!IsVisible) return;
            if (_activeTabIndex == 0) RefreshClipboardList();
            else if (_activeTabIndex == 2) RefreshSnippetsList();
        }

        private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        public void ToggleVisibility()
        {
            if (IsVisible)
            {
                HideHub();
            }
            else
            {
                ShowHub();
            }
        }

        public void ShowHub()
        {
            IntPtr extHwnd = InputAutomationService.CaptureExternalForegroundWindow();
            if (extHwnd != IntPtr.Zero)
            {
                _previousForegroundHwnd = extHwnd;
            }
            else if (!InputAutomationService.IsValidExternalWindow(_previousForegroundHwnd))
            {
                _previousForegroundHwnd = IntPtr.Zero;
            }
            _lastShownUtc = DateTime.UtcNow;

            if (_clipboard != null)
            {
                _suppressServiceRefresh = true;
                try
                {
                    _clipboard.CaptureCurrentClipboard();
                }
                finally
                {
                    _suppressServiceRefresh = false;
                }
            }

            _clipboardDirty = true;
            _snippetsDirty = true;
            if (_randListPanel != null && _randListPanel.Children.Count == 0)
            {
                _randomDirty = true;
            }

            PositionOnCurrentMonitor();
            RefreshActiveTabIfDirty();

            SetFooterStatus("点击任意条目即可复制并自动粘贴到上一个窗口");
            UpdateFooterCloseHint();
            Show();
            ForceForeground();
            _lastShownUtc = DateTime.UtcNow;
        }

        private void RefreshActiveTabIfDirty()
        {
            if (_activeTabIndex == 0 && _clipboardDirty) RefreshClipboardList();
            else if (_activeTabIndex == 1 && _randomDirty) RefreshRandomList();
            else if (_activeTabIndex == 2 && _snippetsDirty) RefreshSnippetsList();
        }

        public void HideHub()
        {
            _pressedCard = null;
            if (IsVisible)
            {
                Hide();
            }
        }

        private void ForceForeground()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).EnsureHandle();
                IntPtr fgHwnd = GetForegroundWindow();
                if (fgHwnd != IntPtr.Zero && fgHwnd != hwnd)
                {
                    uint pid;
                    uint fgThread = GetWindowThreadProcessId(fgHwnd, out pid);
                    uint curThread = GetCurrentThreadId();
                    if (fgThread != curThread)
                    {
                        AttachThreadInput(fgThread, curThread, true);
                        SetForegroundWindow(hwnd);
                        AttachThreadInput(fgThread, curThread, false);
                    }
                    else
                    {
                        SetForegroundWindow(hwnd);
                    }
                }
                Activate();
            }
            catch
            {
            }
        }

        private void PositionOnCurrentMonitor()
        {
            Rect workArea = SystemParameters.WorkArea;
            double cursorX = workArea.Left + workArea.Width / 2.0;
            double cursorY = workArea.Top + workArea.Height / 2.0;

            try
            {
                System.Drawing.Point cursor = System.Windows.Forms.Cursor.Position;
                System.Windows.Forms.Screen screen = System.Windows.Forms.Screen.FromPoint(cursor);
                System.Drawing.Rectangle b = screen.WorkingArea;
                PresentationSource src = PresentationSource.FromVisual(this);
                double scaleX = 1.0;
                double scaleY = 1.0;
                if (src != null && src.CompositionTarget != null)
                {
                    scaleX = src.CompositionTarget.TransformFromDevice.M11;
                    scaleY = src.CompositionTarget.TransformFromDevice.M22;
                }
                workArea = new Rect(b.Left * scaleX, b.Top * scaleY, b.Width * scaleX, b.Height * scaleY);
                cursorX = cursor.X * scaleX;
                cursorY = cursor.Y * scaleY;
            }
            catch
            {
            }

            double left = cursorX - Width / 2.0;
            double top = cursorY - 40.0;

            if (left < workArea.Left + 12) left = workArea.Left + 12;
            if (left + Width > workArea.Right - 12) left = workArea.Right - Width - 12;
            if (top < workArea.Top + 12) top = workArea.Top + 12;
            if (top + Height > workArea.Bottom - 12) top = workArea.Bottom - Height - 12;

            Left = left;
            Top = top;
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                HideHub();
                e.Handled = true;
                return;
            }
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (e.Key == Key.D1) { SwitchTab(0); e.Handled = true; }
                else if (e.Key == Key.D2) { SwitchTab(1); e.Handled = true; }
                else if (e.Key == Key.D3) { SwitchTab(2); e.Handled = true; }
            }
        }

        private void BuildUi()
        {
            // Lightweight layered border frame (avoids costly software DropShadowEffect blur over the whole ScrollViewer)
            Border outerRim = new Border
            {
                Margin = new Thickness(8),
                CornerRadius = new CornerRadius(13),
                Background = CreateFrozenBrush(0x0D, 0x0E, 0x12),
                BorderBrush = CreateFrozenBrush(0x28, 0x2B, 0x36),
                BorderThickness = new Thickness(2),
                Padding = new Thickness(0)
            };

            Border outerShell = new Border
            {
                CornerRadius = new CornerRadius(11),
                Background = CardBgBrush,
                BorderBrush = CreateFrozenBrush(0x42, 0x47, 0x5A),
                BorderThickness = new Thickness(1)
            };

            Grid rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header + Tabs
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

            // Header bar (draggable)
            Border headerBorder = new Border
            {
                Background = CreateFrozenBrush(0x16, 0x17, 0x1D),
                CornerRadius = new CornerRadius(12, 12, 0, 0),
                BorderBrush = CreateFrozenBrush(0x2B, 0x2E, 0x3A),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(14, 10, 12, 10)
            };
            headerBorder.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                }
            };

            Grid headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel brandPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            brandPanel.Children.Add(new TextBlock
            {
                Text = "剪贴板中心",
                Foreground = PrimaryTextBrush,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(brandPanel, 0);
            headerGrid.Children.Add(brandPanel);

            StackPanel tabPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _tabClipboardBtn = CreateTabButton("📋 剪贴板记录", 0);
            _tabRandomBtn = CreateTabButton("🎲 随机数生成", 1);
            _tabSnippetsBtn = CreateTabButton("⚡ 常用语", 2);
            tabPanel.Children.Add(_tabClipboardBtn);
            tabPanel.Children.Add(_tabRandomBtn);
            tabPanel.Children.Add(_tabSnippetsBtn);
            Grid.SetColumn(tabPanel, 1);
            headerGrid.Children.Add(tabPanel);

            Button closeBtn = CreateCompactActionButton("✕", MutedTextBrush, "关闭 (Esc)");
            closeBtn.Click += delegate(object s, RoutedEventArgs e) { HideHub(); };
            Grid.SetColumn(closeBtn, 2);
            headerGrid.Children.Add(closeBtn);

            headerBorder.Child = headerGrid;
            Grid.SetRow(headerBorder, 0);
            rootGrid.Children.Add(headerBorder);

            // Body container
            Grid bodyContainer = new Grid { Margin = new Thickness(12, 10, 12, 8) };
            _clipboardView = BuildClipboardTab();
            _randomView = BuildRandomTab();
            _snippetsView = BuildSnippetsTab();

            bodyContainer.Children.Add(_clipboardView);
            bodyContainer.Children.Add(_randomView);
            bodyContainer.Children.Add(_snippetsView);
            Grid.SetRow(bodyContainer, 1);
            rootGrid.Children.Add(bodyContainer);

            // Footer
            Border footerBorder = new Border
            {
                Background = CreateFrozenBrush(0x16, 0x17, 0x1D),
                CornerRadius = new CornerRadius(0, 0, 12, 12),
                BorderBrush = CreateFrozenBrush(0x2B, 0x2E, 0x3A),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(14, 6, 14, 7)
            };
            DockPanel footerDock = new DockPanel();
            _footerShortcutHintText = new TextBlock
            {
                Text = "Ctrl+1/2/3 切换 · 点外部或 Esc 关闭",
                Foreground = CreateFrozenBrush(0x6B, 0x72, 0x80),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(_footerShortcutHintText, Dock.Right);
            footerDock.Children.Add(_footerShortcutHintText);
            UpdateFooterCloseHint();

            _footerStatusText = new TextBlock
            {
                Text = "点击任意条目即可复制并自动粘贴到上一个窗口",
                Foreground = MutedTextBrush,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            footerDock.Children.Add(_footerStatusText);
            footerBorder.Child = footerDock;
            Grid.SetRow(footerBorder, 2);
            rootGrid.Children.Add(footerBorder);

            outerShell.Child = rootGrid;
            outerRim.Child = outerShell;
            Content = outerRim;
        }

        private Button CreateTabButton(string label, int tabIndex)
        {
            Button btn = new Button
            {
                Content = label,
                Margin = new Thickness(3, 0, 3, 0),
                Padding = new Thickness(11, 5, 11, 5),
                FontSize = 12.5,
                Cursor = Cursors.Hand,
                Foreground = PrimaryTextBrush,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0)
            };
            btn.Template = CachedRoundedBtn6;
            btn.Click += delegate(object s, RoutedEventArgs e)
            {
                SwitchTab(tabIndex);
            };
            return btn;
        }

        private void SwitchTab(int tabIndex)
        {
            _activeTabIndex = tabIndex;
            _clipboardView.Visibility = tabIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            _randomView.Visibility = tabIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            _snippetsView.Visibility = tabIndex == 2 ? Visibility.Visible : Visibility.Collapsed;

            UpdateTabButtonStyle(_tabClipboardBtn, tabIndex == 0);
            UpdateTabButtonStyle(_tabRandomBtn, tabIndex == 1);
            UpdateTabButtonStyle(_tabSnippetsBtn, tabIndex == 2);

            RefreshActiveTabIfDirty();
        }

        private void UpdateTabButtonStyle(Button btn, bool active)
        {
            if (btn == null) return;
            btn.Background = active ? AccentBlueBrush : Brushes.Transparent;
            btn.Foreground = active ? Brushes.White : MutedTextBrush;
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }

        private Grid BuildClipboardTab()
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid topBar = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _clipSearchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _clipSearchTimer.Tick += delegate(object s, EventArgs e)
            {
                _clipSearchTimer.Stop();
                RefreshClipboardList();
            };

            _clipSearchBox = CreateDarkTextBox("搜索剪贴板内容 / 拼音...");
            _clipSearchBox.TextChanged += delegate(object s, TextChangedEventArgs e)
            {
                _clipSearchTimer.Stop();
                _clipSearchTimer.Start();
            };
            Grid.SetColumn(_clipSearchBox, 0);
            topBar.Children.Add(_clipSearchBox);

            _clipCountText = new TextBlock
            {
                Foreground = MutedTextBrush,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 8, 0)
            };
            Grid.SetColumn(_clipCountText, 1);
            topBar.Children.Add(_clipCountText);

            Button clearBtn = CreatePillButton("清空非固定", SubtleBtnBgBrush, SubtleBtnHoverBrush, MutedTextBrush);
            clearBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                if (_clipboard != null)
                {
                    _clipboard.ClearUnpinned();
                    SetFooterStatus("已清空非固定剪贴板记录");
                }
            };
            Grid.SetColumn(clearBtn, 2);
            topBar.Children.Add(clearBtn);

            Grid.SetRow(topBar, 0);
            g.Children.Add(topBar);

            ScrollViewer sv = CreateDarkScrollViewer();
            _clipListPanel = new StackPanel();
            sv.Content = _clipListPanel;
            Grid.SetRow(sv, 1);
            g.Children.Add(sv);

            return g;
        }

        private void RefreshClipboardList()
        {
            _clipboardDirty = false;
            if (_clipListPanel == null) return;
            _clipListPanel.Children.Clear();

            if (_clipboard == null)
            {
                _clipListPanel.Children.Add(BuildEmptyHint("剪贴板服务未初始化"));
                return;
            }

            string filter = _clipSearchBox != null ? _clipSearchBox.Text : "";
            List<ClipboardRecord> items = _clipboard.GetDisplayItems(filter);

            if (_clipCountText != null)
            {
                _clipCountText.Text = string.Format("{0} 条", _clipboard.Count);
            }

            if (items.Count == 0)
            {
                _clipListPanel.Children.Add(BuildEmptyHint(
                    string.IsNullOrWhiteSpace(filter)
                        ? "暂无剪贴板记录，复制文本或截图后会在此自动出现"
                        : "未找到匹配的剪贴板记录"));
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                _clipListPanel.Children.Add(BuildClipboardItemRow(items[i]));
            }
        }

        private UIElement BuildClipboardItemRow(ClipboardRecord rec)
        {
            Border row = CreateInteractiveCard(rec.IsPinned ? PinnedBorderBrush : RowBorderBrush);
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel contentStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

            if (rec.Kind == ClipboardItemKind.Image)
            {
                StackPanel imgRow = new StackPanel { Orientation = Orientation.Horizontal };
                Border thumbBox = new Border
                {
                    Background = InputBgBrush,
                    BorderBrush = RowBorderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(2),
                    Margin = new Thickness(0, 0, 10, 0)
                };
                if (rec.Thumbnail != null)
                {
                    Image thumbImg = new Image
                    {
                        Source = rec.Thumbnail,
                        MaxWidth = 128,
                        MaxHeight = 56,
                        Stretch = Stretch.Uniform
                    };
                    RenderOptions.SetBitmapScalingMode(thumbImg, BitmapScalingMode.HighQuality);
                    thumbBox.Child = thumbImg;
                }
                else
                {
                    thumbBox.Child = new TextBlock
                    {
                        Text = "🖼️",
                        FontSize = 22,
                        Margin = new Thickness(8, 4, 8, 4),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }
                imgRow.Children.Add(thumbBox);

                StackPanel imgMeta = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                imgMeta.Children.Add(new TextBlock
                {
                    Text = rec.IsPinned ? "📌 图片截图（已固定）" : "🖼️ 剪贴板图片",
                    Foreground = PrimaryTextBrush,
                    FontSize = 13,
                    FontWeight = FontWeights.Medium
                });
                imgMeta.Children.Add(new TextBlock
                {
                    Text = string.Format("尺寸 {0} × {1} · {2}", rec.ImageWidth, rec.ImageHeight, rec.CreatedAt),
                    Foreground = MutedTextBrush,
                    FontSize = 11.5,
                    Margin = new Thickness(0, 3, 0, 0)
                });
                imgRow.Children.Add(imgMeta);
                contentStack.Children.Add(imgRow);
            }
            else
            {
                string display = (rec.TextContent ?? "").Trim();
                if (display.Length > 260) display = display.Substring(0, 260) + "...";

                TextBlock preview = new TextBlock
                {
                    Text = display,
                    Foreground = PrimaryTextBrush,
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 54,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                contentStack.Children.Add(preview);

                StackPanel metaPanel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(0, 4, 0, 0)
                };
                if (rec.IsPinned)
                {
                    metaPanel.Children.Add(new TextBlock
                    {
                        Text = "📌 已固定  ·  ",
                        Foreground = GoldTextBrush,
                        FontSize = 11
                    });
                }
                if (rec.IsUrl)
                {
                    metaPanel.Children.Add(new TextBlock
                    {
                        Text = "🔗 网址  ·  ",
                        Foreground = CreateFrozenBrush(0x60, 0xA5, 0xFA),
                        FontSize = 11
                    });
                }
                metaPanel.Children.Add(new TextBlock
                {
                    Text = string.Format("{0} 字符  ·  {1}", (rec.TextContent ?? "").Length, rec.CreatedAt),
                    Foreground = MutedTextBrush,
                    FontSize = 11
                });
                contentStack.Children.Add(metaPanel);
            }

            Grid.SetColumn(contentStack, 0);
            g.Children.Add(contentStack);

            StackPanel actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };

            if (rec.IsUrl)
            {
                Button visitBtn = CreateCompactActionButton("🌐 访问", CreateFrozenBrush(0x60, 0xA5, 0xFA), "在默认浏览器打开网址");
                visitBtn.Click += delegate(object s, RoutedEventArgs e)
                {
                    e.Handled = true;
                    OpenUrlSafe(rec.TextContent);
                };
                actions.Children.Add(visitBtn);
            }

            if (rec.Kind == ClipboardItemKind.Text)
            {
                Button toSnipBtn = CreateCompactActionButton("⭐ 转常用语", GreenTextBrush, "保存到常用语列表");
                toSnipBtn.Click += delegate(object s, RoutedEventArgs e)
                {
                    e.Handled = true;
                    if (_snippets != null)
                    {
                        _snippets.AddFromClipboardText(rec.TextContent);
                        SetFooterStatus("已添加到「常用语」");
                    }
                };
                actions.Children.Add(toSnipBtn);
            }

            Button pinBtn = CreateCompactActionButton(
                rec.IsPinned ? "📍" : "📌",
                rec.IsPinned ? GoldTextBrush : MutedTextBrush,
                rec.IsPinned ? "取消置顶" : "置顶固定");
            pinBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                e.Handled = true;
                if (_clipboard != null)
                {
                    _clipboard.TogglePin(rec.Id);
                }
            };
            actions.Children.Add(pinBtn);

            Button delBtn = CreateSolidDeleteButton("删除此记录");
            delBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                e.Handled = true;
                if (_clipboard != null)
                {
                    _clipboard.RemoveById(rec.Id);
                    SetFooterStatus("已删除剪贴板记录");
                }
            };
            actions.Children.Add(delBtn);

            Grid.SetColumn(actions, 1);
            g.Children.Add(actions);

            row.Child = g;
            AttachCardPasteHandler(row, delegate()
            {
                PasteRecordToPreviousWindow(rec);
            });
            return row;
        }

        private Grid BuildRandomTab()
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Border configCard = new Border
            {
                Background = CreateFrozenBrush(0x21, 0x23, 0x2B),
                BorderBrush = RowBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8)
            };

            StackPanel cfgStack = new StackPanel();

            // Row 1: Type + Length + quick length presets
            DockPanel row1 = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            row1.Children.Add(new TextBlock
            {
                Text = "类型:",
                Foreground = MutedTextBrush,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });

            _randKindCombo = new ComboBox
            {
                Width = 175,
                Height = 28,
                FontSize = 12.5,
                Margin = new Thickness(0, 0, 12, 0)
            };
            AddComboItem(_randKindCombo, "CustomString", "自定义随机字符串");
            AddComboItem(_randKindCombo, "MixedAll", "混合全部类型");
            AddComboItem(_randKindCombo, "Md5", "MD5 摘要 (32位)");
            AddComboItem(_randKindCombo, "Sha1", "SHA-1 摘要 (40位)");
            AddComboItem(_randKindCombo, "Sha256", "SHA-256 摘要 (64位)");
            AddComboItem(_randKindCombo, "Uuid", "UUID / GUID");
            AddComboItem(_randKindCombo, "Uniqid", "Uniqid (唯一ID)");
            AddComboItem(_randKindCombo, "NumericPin", "纯数字 PIN 码");
            UiThemeHelper.ApplyDarkComboBoxTheme(_randKindCombo);
            _randKindCombo.SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
            {
                OnRandomConfigChanged();
            };
            row1.Children.Add(_randKindCombo);

            row1.Children.Add(new TextBlock
            {
                Text = "长度:",
                Foreground = MutedTextBrush,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });

            _randLengthBox = CreateDarkTextBox("");
            _randLengthBox.Width = 48;
            _randLengthBox.Height = 28;
            _randLengthBox.Padding = new Thickness(6, 3, 6, 3);
            _randLengthBox.TextAlignment = TextAlignment.Center;
            _randLengthBox.TextChanged += delegate(object s, TextChangedEventArgs e)
            {
                OnRandomConfigChanged();
            };
            row1.Children.Add(_randLengthBox);

            int[] presets = new int[] { 8, 16, 32, 64 };
            for (int i = 0; i < presets.Length; i++)
            {
                int presetLen = presets[i];
                Button lenBtn = CreatePillButton(presetLen.ToString(), SubtleBtnBgBrush, SubtleBtnHoverBrush, MutedTextBrush);
                lenBtn.Margin = new Thickness(4, 0, 0, 0);
                lenBtn.Padding = new Thickness(8, 3, 8, 3);
                lenBtn.Click += delegate(object s, RoutedEventArgs e)
                {
                    _randLengthBox.Text = presetLen.ToString();
                };
                row1.Children.Add(lenBtn);
            }

            Button regenBtn = CreatePillButton("🎲 换一批", AccentBlueBrush, AccentBlueHoverBrush, Brushes.White);
            regenBtn.HorizontalAlignment = HorizontalAlignment.Right;
            regenBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                RefreshRandomList();
            };
            DockPanel.SetDock(regenBtn, Dock.Right);
            row1.Children.Add(regenBtn);
            cfgStack.Children.Add(row1);

            // Row 2: Checkboxes
            WrapPanel row2 = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            _randDigitsCheck = CreateDarkCheckBox("数字 0-9");
            _randLowerCheck = CreateDarkCheckBox("小写 a-z");
            _randUpperCheck = CreateDarkCheckBox("大写 A-Z");
            _randSymbolsCheck = CreateDarkCheckBox("符号 !@#...");
            _randAmbiguousCheck = CreateDarkCheckBox("屏蔽易混淆 (oO01lIi)");

            RoutedEventHandler checkChanged = delegate(object s, RoutedEventArgs e)
            {
                OnRandomConfigChanged();
            };
            _randDigitsCheck.Checked += checkChanged;
            _randDigitsCheck.Unchecked += checkChanged;
            _randLowerCheck.Checked += checkChanged;
            _randLowerCheck.Unchecked += checkChanged;
            _randUpperCheck.Checked += checkChanged;
            _randUpperCheck.Unchecked += checkChanged;
            _randSymbolsCheck.Checked += checkChanged;
            _randSymbolsCheck.Unchecked += checkChanged;
            _randAmbiguousCheck.Checked += checkChanged;
            _randAmbiguousCheck.Unchecked += checkChanged;

            row2.Children.Add(_randDigitsCheck);
            row2.Children.Add(_randLowerCheck);
            row2.Children.Add(_randUpperCheck);
            row2.Children.Add(_randSymbolsCheck);
            row2.Children.Add(_randAmbiguousCheck);
            cfgStack.Children.Add(row2);

            // Row 3: Custom exclude characters
            Grid row3 = new Grid();
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            TextBlock exclLbl = new TextBlock
            {
                Text = "额外屏蔽字符:",
                Foreground = MutedTextBrush,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(exclLbl, 0);
            row3.Children.Add(exclLbl);

            _randExcludeBox = CreateDarkTextBox("输入不想生成的字符，如: @#$B8");
            _randExcludeBox.Height = 28;
            _randExcludeBox.Padding = new Thickness(8, 4, 8, 4);
            _randExcludeBox.TextChanged += delegate(object s, TextChangedEventArgs e)
            {
                OnRandomConfigChanged();
            };
            Grid.SetColumn(_randExcludeBox, 1);
            row3.Children.Add(_randExcludeBox);
            cfgStack.Children.Add(row3);

            configCard.Child = cfgStack;
            Grid.SetRow(configCard, 0);
            g.Children.Add(configCard);

            ScrollViewer sv = CreateDarkScrollViewer();
            _randListPanel = new StackPanel();
            sv.Content = _randListPanel;
            Grid.SetRow(sv, 1);
            g.Children.Add(sv);

            return g;
        }

        private void AddComboItem(ComboBox combo, string tag, string text)
        {
            ComboBoxItem item = new ComboBoxItem
            {
                Tag = tag,
                Content = text
            };
            combo.Items.Add(item);
        }

        private void LoadRandomPreferencesToUi()
        {
            if (_randKindCombo == null) return;
            string kindName = _settings.RandomKindName ?? "CustomString";
            for (int i = 0; i < _randKindCombo.Items.Count; i++)
            {
                ComboBoxItem item = _randKindCombo.Items[i] as ComboBoxItem;
                if (item != null && string.Equals(item.Tag as string, kindName, StringComparison.OrdinalIgnoreCase))
                {
                    _randKindCombo.SelectedIndex = i;
                    break;
                }
            }
            if (_randKindCombo.SelectedIndex < 0) _randKindCombo.SelectedIndex = 0;

            _randLengthBox.Text = (_settings.RandomLength > 0 ? _settings.RandomLength : 16).ToString();
            _randDigitsCheck.IsChecked = _settings.RandomDigits;
            _randLowerCheck.IsChecked = _settings.RandomLower;
            _randUpperCheck.IsChecked = _settings.RandomUpper;
            _randSymbolsCheck.IsChecked = _settings.RandomSymbols;
            _randAmbiguousCheck.IsChecked = _settings.RandomExcludeAmbiguous;
            _randExcludeBox.Text = _settings.RandomCustomExcluded ?? "";
        }

        private RandomOptions ReadRandomOptionsFromUi()
        {
            RandomOptions opts = new RandomOptions();

            string kindStr = "CustomString";
            ComboBoxItem sel = _randKindCombo != null ? _randKindCombo.SelectedItem as ComboBoxItem : null;
            if (sel != null && sel.Tag is string)
            {
                kindStr = (string)sel.Tag;
            }
            try
            {
                opts.Kind = (RandomKind)Enum.Parse(typeof(RandomKind), kindStr, true);
            }
            catch
            {
                opts.Kind = RandomKind.CustomString;
            }

            int len = 16;
            if (_randLengthBox != null && int.TryParse(_randLengthBox.Text.Trim(), out len))
            {
                if (len < 4) len = 4;
                if (len > 256) len = 256;
            }
            else
            {
                len = 16;
            }

            opts.Length = len;
            opts.IncludeDigits = _randDigitsCheck != null && _randDigitsCheck.IsChecked == true;
            opts.IncludeLowercase = _randLowerCheck != null && _randLowerCheck.IsChecked == true;
            opts.IncludeUppercase = _randUpperCheck != null && _randUpperCheck.IsChecked == true;
            opts.IncludeSymbols = _randSymbolsCheck != null && _randSymbolsCheck.IsChecked == true;
            opts.ExcludeAmbiguous = _randAmbiguousCheck != null && _randAmbiguousCheck.IsChecked == true;
            opts.CustomExcludedChars = _randExcludeBox != null ? _randExcludeBox.Text : "";
            return opts;
        }

        private void OnRandomConfigChanged()
        {
            if (_isInitializing) return;
            RandomOptions opts = ReadRandomOptionsFromUi();

            _settings.RandomKindName = opts.Kind.ToString();
            _settings.RandomLength = opts.Length;
            _settings.RandomDigits = opts.IncludeDigits;
            _settings.RandomLower = opts.IncludeLowercase;
            _settings.RandomUpper = opts.IncludeUppercase;
            _settings.RandomSymbols = opts.IncludeSymbols;
            _settings.RandomExcludeAmbiguous = opts.ExcludeAmbiguous;
            _settings.RandomCustomExcluded = opts.CustomExcludedChars;

            if (_saveSettingsCallback != null)
            {
                _saveSettingsCallback();
            }
            RefreshRandomList();
        }

        private void RefreshRandomList()
        {
            _randomDirty = false;
            if (_randListPanel == null) return;
            _randListPanel.Children.Clear();

            RandomOptions opts = ReadRandomOptionsFromUi();
            List<RandomGeneratedItem> items = RandomGeneratorService.GenerateBatch(opts, 6);
            if (items.Count == 0)
            {
                _randListPanel.Children.Add(BuildEmptyHint("可用字符集为空，请放宽字符集勾选或减少屏蔽字符"));
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                RandomGeneratedItem item = items[i];
                _randListPanel.Children.Add(BuildRandomItemRow(item));
            }
        }

        private UIElement BuildRandomItemRow(RandomGeneratedItem item)
        {
            Border row = CreateInteractiveCard(RowBorderBrush);
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border badge = new Border
            {
                Background = CreateFrozenBrush(0x1C, 0x2F, 0x46),
                BorderBrush = CreateFrozenBrush(0x28, 0x52, 0x7A),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 3, 7, 3),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            badge.Child = new TextBlock
            {
                Text = item.Label ?? "",
                Foreground = CreateFrozenBrush(0x60, 0xA5, 0xFA),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold
            };
            Grid.SetColumn(badge, 0);
            g.Children.Add(badge);

            StackPanel mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            mid.Children.Add(new TextBlock
            {
                Text = item.Value ?? "",
                Foreground = PrimaryTextBrush,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13.5,
                TextWrapping = TextWrapping.Wrap
            });
            if (!string.IsNullOrEmpty(item.Detail))
            {
                mid.Children.Add(new TextBlock
                {
                    Text = item.Detail,
                    Foreground = MutedTextBrush,
                    FontSize = 11,
                    Margin = new Thickness(0, 3, 0, 0)
                });
            }
            Grid.SetColumn(mid, 1);
            g.Children.Add(mid);

            Button copyOnlyBtn = CreateCompactActionButton("📋", MutedTextBrush, "仅复制（不关闭窗口）");
            copyOnlyBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                e.Handled = true;
                if (_clipboard != null)
                {
                    _clipboard.WriteTextToClipboard(item.Value, true);
                }
                else
                {
                    try { Clipboard.SetDataObject(item.Value ?? "", true); } catch { }
                }
                SetFooterStatus("已复制: " + item.Label);
            };
            Grid.SetColumn(copyOnlyBtn, 2);
            g.Children.Add(copyOnlyBtn);

            row.Child = g;
            AttachCardPasteHandler(row, delegate()
            {
                PasteTextToPreviousWindow(item.Value, true);
            });
            return row;
        }

        private Grid BuildSnippetsTab()
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Search + Add
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Collapsible Editor
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // List

            Grid topBar = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _snipSearchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _snipSearchTimer.Tick += delegate(object s, EventArgs e)
            {
                _snipSearchTimer.Stop();
                RefreshSnippetsList();
            };

            _snipSearchBox = CreateDarkTextBox("搜索常用语（标题 / 备注 / 正文 / 拼音）...");
            _snipSearchBox.TextChanged += delegate(object s, TextChangedEventArgs e)
            {
                _snipSearchTimer.Stop();
                _snipSearchTimer.Start();
            };
            Grid.SetColumn(_snipSearchBox, 0);
            topBar.Children.Add(_snipSearchBox);

            Button addBtn = CreatePillButton("+ 新增常用语", AccentBlueBrush, AccentBlueHoverBrush, Brushes.White);
            addBtn.Margin = new Thickness(8, 0, 0, 0);
            addBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                OpenSnippetEditor(null);
            };
            Grid.SetColumn(addBtn, 1);
            topBar.Children.Add(addBtn);

            Grid.SetRow(topBar, 0);
            g.Children.Add(topBar);

            // Inline editor panel
            _snipEditorPanel = new Border
            {
                Background = CreateFrozenBrush(0x21, 0x23, 0x2B),
                BorderBrush = AccentBlueBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8),
                Visibility = Visibility.Collapsed
            };
            StackPanel editorStack = new StackPanel();
            _snipEditorHeader = new TextBlock
            {
                Text = "新增常用语",
                Foreground = PrimaryTextBrush,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 6)
            };
            editorStack.Children.Add(_snipEditorHeader);

            Grid metaGrid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });

            _snipTitleBox = CreateDarkTextBox("标题（可选，留空自动截取首行）");
            _snipTitleBox.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(_snipTitleBox, 0);
            metaGrid.Children.Add(_snipTitleBox);

            _snipNoteBox = CreateDarkTextBox("备注/用途（如：公司官网、客服话术）");
            Grid.SetColumn(_snipNoteBox, 1);
            metaGrid.Children.Add(_snipNoteBox);

            editorStack.Children.Add(metaGrid);

            _snipContentBox = CreateDarkTextBox("常用语内容（支持多行）");
            _snipContentBox.AcceptsReturn = true;
            _snipContentBox.TextWrapping = TextWrapping.Wrap;
            _snipContentBox.Height = 68;
            _snipContentBox.VerticalContentAlignment = VerticalAlignment.Top;
            _snipContentBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _snipContentBox.Margin = new Thickness(0, 0, 0, 8);
            editorStack.Children.Add(_snipContentBox);

            StackPanel btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Button cancelEditBtn = CreatePillButton("取消", SubtleBtnBgBrush, SubtleBtnHoverBrush, MutedTextBrush);
            cancelEditBtn.Margin = new Thickness(0, 0, 8, 0);
            cancelEditBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                _snipEditorPanel.Visibility = Visibility.Collapsed;
                _editingSnippetId = null;
            };
            btnRow.Children.Add(cancelEditBtn);

            Button saveEditBtn = CreatePillButton("保存常用语", AccentBlueBrush, AccentBlueHoverBrush, Brushes.White);
            saveEditBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                SaveSnippetEditor();
            };
            btnRow.Children.Add(saveEditBtn);
            editorStack.Children.Add(btnRow);

            _snipEditorPanel.Child = editorStack;
            Grid.SetRow(_snipEditorPanel, 1);
            g.Children.Add(_snipEditorPanel);

            ScrollViewer sv = CreateDarkScrollViewer();
            _snipListPanel = new StackPanel();
            sv.Content = _snipListPanel;
            Grid.SetRow(sv, 2);
            g.Children.Add(sv);

            return g;
        }

        private void OpenSnippetEditor(SnippetItem existing)
        {
            if (_snipEditorPanel == null) return;
            if (existing == null)
            {
                _editingSnippetId = null;
                _snipEditorHeader.Text = "新增常用语";
                _snipTitleBox.Text = "";
                _snipNoteBox.Text = "";
                _snipContentBox.Text = "";
            }
            else
            {
                _editingSnippetId = existing.Id;
                _snipEditorHeader.Text = "编辑常用语";
                _snipTitleBox.Text = existing.Title ?? "";
                _snipNoteBox.Text = existing.Note ?? "";
                _snipContentBox.Text = existing.Content ?? "";
            }
            _snipEditorPanel.Visibility = Visibility.Visible;
            _snipContentBox.Focus();
        }

        private void SaveSnippetEditor()
        {
            if (_snippets == null) return;
            string title = _snipTitleBox != null ? _snipTitleBox.Text : "";
            string note = _snipNoteBox != null ? _snipNoteBox.Text : "";
            string content = _snipContentBox != null ? _snipContentBox.Text : "";
            if (string.IsNullOrWhiteSpace(content))
            {
                SetFooterStatus("常用语正文不能为空");
                return;
            }

            if (string.IsNullOrEmpty(_editingSnippetId))
            {
                _snippets.Add(title, content, note);
                SetFooterStatus("已新增常用语");
            }
            else
            {
                _snippets.Update(_editingSnippetId, title, content, note);
                SetFooterStatus("已更新常用语");
            }

            _snipEditorPanel.Visibility = Visibility.Collapsed;
            _editingSnippetId = null;
            RefreshSnippetsList();
        }

        private void RefreshSnippetsList()
        {
            _snippetsDirty = false;
            if (_snipListPanel == null) return;
            _snipListPanel.Children.Clear();

            if (_snippets == null)
            {
                _snipListPanel.Children.Add(BuildEmptyHint("常用语服务未初始化"));
                return;
            }

            string filter = _snipSearchBox != null ? _snipSearchBox.Text : "";
            bool isFiltered = !string.IsNullOrWhiteSpace(filter);
            List<SnippetItem> list = _snippets.GetAll(filter);

            if (list.Count == 0)
            {
                _snipListPanel.Children.Add(BuildEmptyHint(
                    isFiltered
                        ? "未找到匹配的常用语"
                        : "暂无常用语，可点击「+ 新增常用语」或在剪贴板记录中点击「⭐ 转常用语」"));
                return;
            }

            for (int i = 0; i < list.Count; i++)
            {
                _snipListPanel.Children.Add(BuildSnippetRow(list[i], i, list.Count, isFiltered));
            }
        }

        private UIElement BuildSnippetRow(SnippetItem item, int index, int totalCount, bool isFiltered)
        {
            Border row = CreateInteractiveCard(RowBorderBrush);
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

            DockPanel titleLine = new DockPanel();
            if (!string.IsNullOrWhiteSpace(item.Note))
            {
                Border noteBadge = new Border
                {
                    Background = CreateFrozenBrush(0x1E, 0x31, 0x45),
                    BorderBrush = CreateFrozenBrush(0x2D, 0x52, 0x76),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxWidth = 180
                };
                noteBadge.Child = new TextBlock
                {
                    Text = item.Note.Trim(),
                    Foreground = CreateFrozenBrush(0x93, 0xC5, 0xFD),
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                DockPanel.SetDock(noteBadge, Dock.Right);
                titleLine.Children.Add(noteBadge);
            }
            titleLine.Children.Add(new TextBlock
            {
                Text = item.Title ?? "",
                Foreground = PrimaryTextBrush,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            left.Children.Add(titleLine);

            string previewText = (item.Content ?? "").Trim();
            if (previewText.Length > 200) previewText = previewText.Substring(0, 200) + "...";
            left.Children.Add(new TextBlock
            {
                Text = previewText,
                Foreground = MutedTextBrush,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 36,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 3, 0, 0)
            });

            Grid.SetColumn(left, 0);
            g.Children.Add(left);

            StackPanel actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };

            if (!isFiltered)
            {
                if (index > 0)
                {
                    Button topBtn = CreateCompactActionButton("置顶", GoldTextBrush, "移动到最顶部");
                    topBtn.Click += delegate(object s, RoutedEventArgs e)
                    {
                        e.Handled = true;
                        _snippets.MoveToTop(item.Id);
                    };
                    actions.Children.Add(topBtn);

                    Button upBtn = CreateCompactActionButton("↑", MutedTextBrush, "上移一位");
                    upBtn.Click += delegate(object s, RoutedEventArgs e)
                    {
                        e.Handled = true;
                        _snippets.MoveUp(item.Id);
                    };
                    actions.Children.Add(upBtn);
                }

                if (index < totalCount - 1)
                {
                    Button downBtn = CreateCompactActionButton("↓", MutedTextBrush, "下移一位");
                    downBtn.Click += delegate(object s, RoutedEventArgs e)
                    {
                        e.Handled = true;
                        _snippets.MoveDown(item.Id);
                    };
                    actions.Children.Add(downBtn);
                }
            }

            Button editBtn = CreateCompactActionButton("✏️", MutedTextBrush, "编辑常用语");
            editBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                e.Handled = true;
                OpenSnippetEditor(item);
            };
            actions.Children.Add(editBtn);

            Button delBtn = CreateSolidDeleteButton("删除常用语");
            delBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                e.Handled = true;
                _snippets.Delete(item.Id);
                SetFooterStatus("已删除常用语");
            };
            actions.Children.Add(delBtn);

            Grid.SetColumn(actions, 1);
            g.Children.Add(actions);

            row.Child = g;
            AttachCardPasteHandler(row, delegate()
            {
                PasteTextToPreviousWindow(item.Content, true);
            });
            return row;
        }

        private void PasteRecordToPreviousWindow(ClipboardRecord rec)
        {
            if (rec == null) return;
            if (_clipboard != null)
            {
                _clipboard.WriteRecordToClipboard(rec);
            }
            IntPtr target = _previousForegroundHwnd;
            HideHub();
            InputAutomationService.RestoreAndSendCtrlVAsync(target, delegate() { return IsVisible; });
        }

        private void PasteTextToPreviousWindow(string text, bool suppressHistoryCapture)
        {
            if (text == null) return;
            if (_clipboard != null)
            {
                _clipboard.WriteTextToClipboard(text, suppressHistoryCapture);
            }
            else
            {
                try { Clipboard.SetDataObject(text, false); } catch { }
            }
            IntPtr target = _previousForegroundHwnd;
            HideHub();
            InputAutomationService.RestoreAndSendCtrlVAsync(target, delegate() { return IsVisible; });
        }

        private void OpenUrlSafe(string rawUrl)
        {
            if (string.IsNullOrWhiteSpace(rawUrl)) return;
            string url = rawUrl.Trim();
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                HideHub();
            }
            catch (Exception ex)
            {
                SetFooterStatus("打开网址失败: " + ex.Message);
            }
        }

        private void SetFooterStatus(string text)
        {
            if (_footerStatusText != null)
            {
                _footerStatusText.Text = text ?? "";
            }
        }

        private void AttachCardPasteHandler(Border card, Action onPaste)
        {
            if (card == null || onPaste == null) return;
            card.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                _pressedCard = IsInsideButton(e.OriginalSource as DependencyObject) ? null : card;
            };
            card.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.Handled || _pressedCard != card)
                {
                    _pressedCard = null;
                    return;
                }
                _pressedCard = null;
                if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
                onPaste();
            };
        }

        private static bool IsInsideButton(DependencyObject source)
        {
            DependencyObject cur = source;
            while (cur != null)
            {
                if (cur is System.Windows.Controls.Primitives.ButtonBase) return true;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private Button CreateSolidDeleteButton(string tooltip)
        {
            Button btn = CreatePillButton("删除", DangerSolidBgBrush, DangerSolidHoverBrush, DangerSolidTextBrush);
            btn.Padding = new Thickness(9, 3, 9, 3);
            btn.Margin = new Thickness(5, 0, 0, 0);
            btn.FontSize = 11;
            btn.ToolTip = tooltip;
            return btn;
        }

        private Border CreateInteractiveCard(Brush borderBrush)
        {
            Border card = new Border
            {
                Background = RowBgBrush,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(11, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 6),
                Cursor = Cursors.Hand
            };
            card.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                card.Background = RowHoverBrush;
            };
            card.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                card.Background = RowBgBrush;
            };
            return card;
        }

        private ScrollViewer CreateDarkScrollViewer()
        {
            return new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = PanningMode.VerticalOnly
            };
        }

        private TextBox CreateDarkTextBox(string placeholder)
        {
            TextBox tb = new TextBox
            {
                Background = InputBgBrush,
                Foreground = PrimaryTextBrush,
                CaretBrush = PrimaryTextBrush,
                BorderBrush = CardBorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 5, 9, 5),
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center,
                Tag = placeholder ?? ""
            };
            tb.Style = CachedDarkTextBoxStyle;
            return tb;
        }

        private static Style CreateRoundedTextBoxStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='TextBox'>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='TextBox'>" +
                "        <Border x:Name='Bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' " +
                "                BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6'>" +
                "          <Grid>" +
                "            <ScrollViewer x:Name='PART_ContentHost' Margin='{TemplateBinding Padding}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>" +
                "            <TextBlock x:Name='Hint' Text='{TemplateBinding Tag}' Foreground='#6B7280' " +
                "                       Margin='{TemplateBinding Padding}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}' " +
                "                       IsHitTestVisible='False' Visibility='Collapsed'/>" +
                "          </Grid>" +
                "        </Border>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='Text' Value=''>" +
                "            <Setter TargetName='Hint' Property='Visibility' Value='Visible'/>" +
                "          </Trigger>" +
                "          <Trigger Property='IsKeyboardFocused' Value='True'>" +
                "            <Setter TargetName='Bd' Property='BorderBrush' Value='#0078D4'/>" +
                "          </Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            return (Style)XamlReader.Parse(xaml);
        }

        private CheckBox CreateDarkCheckBox(string text)
        {
            CheckBox cb = new CheckBox
            {
                Content = text,
                Foreground = PrimaryTextBrush,
                FontSize = 12,
                Margin = new Thickness(0, 2, 12, 2),
                VerticalContentAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand
            };
            return cb;
        }

        private Button CreatePillButton(string text, Brush normalBg, Brush hoverBg, Brush fg)
        {
            Button btn = new Button
            {
                Content = text,
                Background = normalBg,
                Foreground = fg,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(11, 5, 11, 5),
                FontSize = 12,
                Cursor = Cursors.Hand
            };
            btn.Template = CachedRoundedBtn6;
            btn.MouseEnter += delegate(object s, MouseEventArgs e) { btn.Background = hoverBg; };
            btn.MouseLeave += delegate(object s, MouseEventArgs e) { btn.Background = normalBg; };
            return btn;
        }

        private Button CreateCompactActionButton(string text, Brush fg, string tooltip)
        {
            Button btn = new Button
            {
                Content = text,
                Foreground = fg,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(6, 3, 6, 3),
                Margin = new Thickness(2, 0, 0, 0),
                FontSize = 11.5,
                Cursor = Cursors.Hand,
                ToolTip = tooltip
            };
            btn.Template = CachedRoundedBtn4;
            btn.MouseEnter += delegate(object s, MouseEventArgs e) { btn.Background = SubtleBtnHoverBrush; };
            btn.MouseLeave += delegate(object s, MouseEventArgs e) { btn.Background = Brushes.Transparent; };
            return btn;
        }

        private static ControlTemplate CreateRoundedButtonTemplate(int radius)
        {
            string xaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "                 TargetType='Button'>" +
                "  <Border Background='{TemplateBinding Background}' " +
                "          BorderBrush='{TemplateBinding BorderBrush}' " +
                "          BorderThickness='{TemplateBinding BorderThickness}' " +
                "          CornerRadius='" + radius + "' " +
                "          Padding='{TemplateBinding Padding}'>" +
                "    <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>" +
                "  </Border>" +
                "</ControlTemplate>";
            return (ControlTemplate)XamlReader.Parse(xaml);
        }

        private TextBlock BuildEmptyHint(string text)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = MutedTextBrush,
                FontSize = 12.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(20, 48, 20, 20)
            };
        }
    }
}
