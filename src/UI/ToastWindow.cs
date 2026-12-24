using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace WinToys.UI
{
    public sealed class ToastWindow : Window
    {
        private static ToastWindow _current;
        private readonly DispatcherTimer _timer;
        private readonly TextBlock _textBlock;

        private ToastWindow(string message)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Focusable = false;
            IsHitTestVisible = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;

            Border border = new Border();
            border.Background = new SolidColorBrush(Color.FromArgb(242, 32, 32, 38));
            border.BorderBrush = new SolidColorBrush(Color.FromRgb(64, 68, 82));
            border.BorderThickness = new Thickness(1);
            border.CornerRadius = new CornerRadius(18);
            border.Padding = new Thickness(16, 9, 18, 9);
            border.Margin = new Thickness(12);
            border.Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 16,
                ShadowDepth = 3,
                Opacity = 0.45
            };

            StackPanel panel = new StackPanel();
            panel.Orientation = Orientation.Horizontal;

            TextBlock check = new TextBlock();
            check.Text = "✓";
            check.Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            check.FontWeight = FontWeights.Bold;
            check.FontSize = 14;
            check.Margin = new Thickness(0, 0, 8, 0);
            check.VerticalAlignment = VerticalAlignment.Center;

            _textBlock = new TextBlock();
            _textBlock.Text = message;
            _textBlock.Foreground = new SolidColorBrush(Color.FromRgb(243, 244, 246));
            _textBlock.FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            _textBlock.FontSize = 13;
            _textBlock.MaxWidth = 460;
            _textBlock.TextTrimming = TextTrimming.CharacterEllipsis;
            _textBlock.VerticalAlignment = VerticalAlignment.Center;

            panel.Children.Add(check);
            panel.Children.Add(_textBlock);
            border.Child = panel;
            Content = border;

            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(1400);
            _timer.Tick += delegate(object s, EventArgs e)
            {
                _timer.Stop();
                Close();
            };

            Loaded += delegate(object s, RoutedEventArgs e)
            {
                Rect work = SystemParameters.WorkArea;
                Left = work.Left + (work.Width - ActualWidth) / 2.0;
                Top = work.Bottom - ActualHeight - 42.0;
            };
        }

        public static void ShowMessage(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            Application app = Application.Current;
            if (app == null) return;

            app.Dispatcher.BeginInvoke(new Action(delegate()
            {
                try
                {
                    if (_current != null)
                    {
                        _current._timer.Stop();
                        _current.Close();
                        _current = null;
                    }

                    ToastWindow toast = new ToastWindow(message);
                    _current = toast;
                    toast.Closed += delegate(object s, EventArgs e)
                    {
                        if (_current == toast) _current = null;
                    };
                    toast.Show();
                    toast._timer.Start();
                }
                catch
                {
                }
            }));
        }
    }
}
