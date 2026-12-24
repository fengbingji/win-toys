using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace WinToys.Services
{
    public sealed class HotkeyManager : IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID = 0x5754; // 'WT'
        private const uint MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private readonly HwndSource _source;
        private bool _isRegistered;
        private bool _disposed;

        public uint CurrentModifiers { get; private set; }
        public uint CurrentVk { get; private set; }
        public bool IsRegistered { get { return _isRegistered; } }
        public string LastError { get; private set; }

        public event Action HotkeyPressed;

        public HotkeyManager()
        {
            HwndSourceParameters parameters = new HwndSourceParameters("WinToysHotkeyHost");
            parameters.Width = 0;
            parameters.Height = 0;
            parameters.PositionX = 0;
            parameters.PositionY = 0;
            parameters.WindowStyle = 0;
            _source = new HwndSource(parameters);
            _source.AddHook(WndProc);
        }

        public bool Register(uint modifiers, uint vk, out string error)
        {
            error = null;
            Unregister();

            if (vk == 0)
            {
                error = "请选择有效的快捷键";
                LastError = error;
                return false;
            }

            bool ok = RegisterHotKey(_source.Handle, HOTKEY_ID, modifiers | MOD_NOREPEAT, vk);
            if (!ok)
            {
                int errCode = Marshal.GetLastWin32Error();
                if (errCode == 1409)
                {
                    error = "快捷键已被其他程序占用（如 PowerToys 或系统软件），请更换组合键";
                }
                else
                {
                    error = "注册快捷键失败: " + new Win32Exception(errCode).Message;
                }
                LastError = error;
                _isRegistered = false;
                return false;
            }

            CurrentModifiers = modifiers;
            CurrentVk = vk;
            _isRegistered = true;
            LastError = null;
            return true;
        }

        public void Unregister()
        {
            if (_isRegistered && _source != null && _source.Handle != IntPtr.Zero)
            {
                UnregisterHotKey(_source.Handle, HOTKEY_ID);
                _isRegistered = false;
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                handled = true;
                Action handler = HotkeyPressed;
                if (handler != null)
                {
                    handler();
                }
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Unregister();
            if (_source != null)
            {
                _source.RemoveHook(WndProc);
                _source.Dispose();
            }
        }
    }
}
