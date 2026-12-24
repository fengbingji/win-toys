using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinToys.Services;

namespace WinToys.UI
{
    public sealed class WeChatLoginWindow : Window
    {
        private readonly CloudSyncService _syncService;
        private readonly string _serverUrl;

        private Image _qrImage;
        private TextBlock _statusText;
        private Button _openBrowserBtn;
        private Button _refreshBtn;
        private DispatcherTimer _pollTimer;
        private string _currentTicket;
        private string _currentQrUrl;
        private bool _isPolling;

        public string LoggedInToken { get; private set; }
        public string LoggedInNickname { get; private set; }
        public string LoggedInOpenId { get; private set; }

        public WeChatLoginWindow(CloudSyncService syncService, string serverUrl)
        {
            _syncService = syncService;
            _serverUrl = CloudSyncService.NormalizeServerUrl(serverUrl);

            Title = "微信扫码登录 WinToys";
            Width = 370;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(Color.FromRgb(28, 28, 34));
            Foreground = new SolidColorBrush(Color.FromRgb(243, 244, 246));
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            UiThemeHelper.ApplyAppWindowIcon(this);
            UiThemeHelper.ApplyDarkTitleBar(this);

            BuildUi();

            _pollTimer = new DispatcherTimer();
            _pollTimer.Interval = TimeSpan.FromMilliseconds(1500);
            _pollTimer.Tick += OnPollTick;

            Loaded += delegate(object s, RoutedEventArgs e)
            {
                LoadQrCodeAsync();
            };

            Closed += delegate(object s, EventArgs e)
            {
                if (_pollTimer != null) _pollTimer.Stop();
            };
        }

        private void BuildUi()
        {
            StackPanel root = new StackPanel();
            root.Margin = new Thickness(24, 20, 24, 22);
            root.HorizontalAlignment = HorizontalAlignment.Center;

            TextBlock title = new TextBlock();
            title.Text = "微信扫码登录";
            title.FontSize = 18;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = Brushes.White;
            title.HorizontalAlignment = HorizontalAlignment.Center;
            root.Children.Add(title);

            TextBlock sub = new TextBlock();
            sub.Text = "登录后自动同步 AI 收藏夹与配置方案";
            sub.FontSize = 12;
            sub.Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175));
            sub.Margin = new Thickness(0, 4, 0, 14);
            sub.HorizontalAlignment = HorizontalAlignment.Center;
            root.Children.Add(sub);

            Border qrFrame = new Border();
            qrFrame.Width = 220;
            qrFrame.Height = 220;
            qrFrame.Background = Brushes.White;
            qrFrame.CornerRadius = new CornerRadius(10);
            qrFrame.Padding = new Thickness(10);
            qrFrame.HorizontalAlignment = HorizontalAlignment.Center;

            _qrImage = new Image();
            _qrImage.Stretch = Stretch.Uniform;
            qrFrame.Child = _qrImage;
            root.Children.Add(qrFrame);

            _statusText = new TextBlock();
            _statusText.Text = "正在生成登录二维码...";
            _statusText.FontSize = 12.5;
            _statusText.Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250));
            _statusText.TextWrapping = TextWrapping.Wrap;
            _statusText.TextAlignment = TextAlignment.Center;
            _statusText.Margin = new Thickness(0, 12, 0, 14);
            _statusText.Width = 310;
            root.Children.Add(_statusText);

            _openBrowserBtn = new Button();
            _openBrowserBtn.Content = "在浏览器中打开授权页";
            _openBrowserBtn.Height = 34;
            _openBrowserBtn.Width = 220;
            _openBrowserBtn.Background = new SolidColorBrush(Color.FromRgb(7, 193, 96));
            _openBrowserBtn.Foreground = Brushes.White;
            _openBrowserBtn.BorderThickness = new Thickness(0);
            _openBrowserBtn.FontWeight = FontWeights.SemiBold;
            _openBrowserBtn.Cursor = Cursors.Hand;
            _openBrowserBtn.IsEnabled = false;
            _openBrowserBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                if (!string.IsNullOrEmpty(_currentQrUrl))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(_currentQrUrl) { UseShellExecute = true });
                    }
                    catch
                    {
                    }
                }
            };
            root.Children.Add(_openBrowserBtn);

            StackPanel bottomRow = new StackPanel();
            bottomRow.Orientation = Orientation.Horizontal;
            bottomRow.HorizontalAlignment = HorizontalAlignment.Center;
            bottomRow.Margin = new Thickness(0, 10, 0, 0);

            _refreshBtn = new Button();
            _refreshBtn.Content = "刷新二维码";
            _refreshBtn.Height = 30;
            _refreshBtn.Padding = new Thickness(14, 0, 14, 0);
            _refreshBtn.Background = new SolidColorBrush(Color.FromRgb(55, 58, 70));
            _refreshBtn.Foreground = Brushes.White;
            _refreshBtn.BorderBrush = new SolidColorBrush(Color.FromRgb(75, 80, 96));
            _refreshBtn.BorderThickness = new Thickness(1);
            _refreshBtn.Cursor = Cursors.Hand;
            _refreshBtn.Margin = new Thickness(0, 0, 8, 0);
            _refreshBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                LoadQrCodeAsync();
            };
            bottomRow.Children.Add(_refreshBtn);

            Button cancelBtn = new Button();
            cancelBtn.Content = "取消";
            cancelBtn.Height = 30;
            cancelBtn.Padding = new Thickness(14, 0, 14, 0);
            cancelBtn.Background = new SolidColorBrush(Color.FromRgb(42, 44, 54));
            cancelBtn.Foreground = new SolidColorBrush(Color.FromRgb(209, 213, 219));
            cancelBtn.BorderBrush = new SolidColorBrush(Color.FromRgb(64, 68, 82));
            cancelBtn.BorderThickness = new Thickness(1);
            cancelBtn.Cursor = Cursors.Hand;
            cancelBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                DialogResult = false;
                Close();
            };
            bottomRow.Children.Add(cancelBtn);

            root.Children.Add(bottomRow);
            Content = root;
        }

        private async void LoadQrCodeAsync()
        {
            _pollTimer.Stop();
            _refreshBtn.IsEnabled = false;
            _openBrowserBtn.IsEnabled = false;
            _statusText.Text = "正在连接服务器生成二维码...";
            _statusText.Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250));

            QrTicketResult qr = await _syncService.CreateQrTicketAsync(_serverUrl);
            _refreshBtn.IsEnabled = true;

            if (qr == null || !qr.Success)
            {
                _statusText.Text = "生成失败：" + (qr != null ? qr.ErrorMessage : "未知错误");
                _statusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                return;
            }

            _currentTicket = qr.Ticket;
            _currentQrUrl = qr.QrUrl;
            _openBrowserBtn.IsEnabled = !string.IsNullOrEmpty(_currentQrUrl);

            if (!string.IsNullOrEmpty(qr.QrPngBase64))
            {
                try
                {
                    byte[] bytes = Convert.FromBase64String(qr.QrPngBase64);
                    using (MemoryStream ms = new MemoryStream(bytes))
                    {
                        BitmapImage bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.StreamSource = ms;
                        bmp.EndInit();
                        bmp.Freeze();
                        _qrImage.Source = bmp;
                    }
                }
                catch
                {
                }
            }

            if (string.Equals(qr.Mode, "mock", StringComparison.OrdinalIgnoreCase))
            {
                _statusText.Text = "当前为模拟登录模式：可手机扫码或点击下方“在浏览器中打开授权页”确认登录";
            }
            else
            {
                _statusText.Text = "请使用微信扫一扫二维码确认登录";
            }
            _statusText.Foreground = new SolidColorBrush(Color.FromRgb(209, 213, 219));
            _pollTimer.Start();
        }

        private async void OnPollTick(object sender, EventArgs e)
        {
            if (_isPolling || string.IsNullOrEmpty(_currentTicket)) return;
            _isPolling = true;
            try
            {
                LoginPollResult res = await _syncService.PollLoginAsync(_serverUrl, _currentTicket);
                if (res.Status == "confirmed" && !string.IsNullOrEmpty(res.Token))
                {
                    _pollTimer.Stop();
                    LoggedInToken = res.Token;
                    LoggedInNickname = string.IsNullOrEmpty(res.Nickname) ? "微信用户" : res.Nickname;
                    LoggedInOpenId = res.OpenId ?? "";
                    DialogResult = true;
                    Close();
                }
                else if (res.Status == "expired")
                {
                    _pollTimer.Stop();
                    _statusText.Text = "二维码已过期，请点击“刷新二维码”重试";
                    _statusText.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
                }
            }
            finally
            {
                _isPolling = false;
            }
        }
    }
}
