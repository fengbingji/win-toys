using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace WinToys.Services
{
    public sealed class HotkeyManager : IDisposable
    {
        public const int LauncherSlotId = 0x5754;   // 'WT'
        public const int ClipboardSlotId = 0x5755;  // 'WU'

        private const int WM_HOTKEY = 0x0312;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint MOD_WIN = 0x0008;
        private const uint MOD_NOREPEAT = 0x4000;

        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;

        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;
        private const int VK_LWIN = 0x5B;
        private const int VK_RWIN = 0x5C;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint LLKHF_INJECTED = 0x00000010;

        private sealed class HotkeySlot
        {
            public int Id;
            public uint Modifiers;
            public uint Vk;
            public bool UsingLowLevelHook;
            public bool IsRegistered;
            public string LastError;
            public Action Callback;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        private readonly HwndSource _source;
        private readonly Dictionary<int, HotkeySlot> _slots = new Dictionary<int, HotkeySlot>();
        private LowLevelKeyboardProc _llHookDelegate;
        private IntPtr _llHookHandle = IntPtr.Zero;
        private uint _swallowedVk = 0;
        private bool _disposed;

        public bool IsPaused { get; set; }

        public uint CurrentModifiers
        {
            get
            {
                HotkeySlot slot;
                return _slots.TryGetValue(LauncherSlotId, out slot) ? slot.Modifiers : 0;
            }
        }

        public uint CurrentVk
        {
            get
            {
                HotkeySlot slot;
                return _slots.TryGetValue(LauncherSlotId, out slot) ? slot.Vk : 0;
            }
        }

        public bool IsRegistered
        {
            get
            {
                HotkeySlot slot;
                return _slots.TryGetValue(LauncherSlotId, out slot) && slot.IsRegistered;
            }
        }

        public string LastError
        {
            get
            {
                HotkeySlot slot;
                return _slots.TryGetValue(LauncherSlotId, out slot) ? slot.LastError : null;
            }
        }

        public event Action HotkeyPressed;
        public event Action ClipboardHotkeyPressed;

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
            return RegisterSlot(LauncherSlotId, modifiers, vk, delegate()
            {
                Action h = HotkeyPressed;
                if (h != null) h();
            }, out error);
        }

        public void Unregister()
        {
            UnregisterSlot(LauncherSlotId);
        }

        public bool RegisterClipboardHotkey(uint modifiers, uint vk, out string error)
        {
            return RegisterSlot(ClipboardSlotId, modifiers, vk, delegate()
            {
                Action h = ClipboardHotkeyPressed;
                if (h != null) h();
            }, out error);
        }

        public void UnregisterClipboardHotkey()
        {
            UnregisterSlot(ClipboardSlotId);
        }

        public bool IsSlotRegistered(int slotId, uint modifiers, uint vk)
        {
            HotkeySlot slot;
            if (!_slots.TryGetValue(slotId, out slot)) return false;
            return slot.IsRegistered && slot.Modifiers == modifiers && slot.Vk == vk;
        }

        public string GetSlotLastError(int slotId)
        {
            HotkeySlot slot;
            return _slots.TryGetValue(slotId, out slot) ? slot.LastError : null;
        }

        private bool RegisterSlot(int slotId, uint modifiers, uint vk, Action callback, out string error)
        {
            error = null;
            UnregisterSlot(slotId);

            HotkeySlot slot = new HotkeySlot
            {
                Id = slotId,
                Modifiers = modifiers,
                Vk = vk,
                Callback = callback
            };
            _slots[slotId] = slot;

            if (vk == 0)
            {
                error = "请选择有效的快捷键";
                slot.LastError = error;
                return false;
            }

            bool ok = RegisterHotKey(_source.Handle, slotId, modifiers | MOD_NOREPEAT, vk);
            if (!ok)
            {
                int errCode = Marshal.GetLastWin32Error();
                // Windows Shell reserves Win+V (and other Win+key combos), returning 1409.
                // Fall back to WH_KEYBOARD_LL hook when MOD_WIN is used so Win+V can be intercepted cleanly.
                if (errCode == 1409 && (modifiers & MOD_WIN) != 0)
                {
                    if (EnsureLowLevelHook())
                    {
                        slot.UsingLowLevelHook = true;
                        slot.IsRegistered = true;
                        slot.LastError = null;
                        return true;
                    }
                }

                if (errCode == 1409)
                {
                    error = "快捷键已被其他程序占用（如 PowerToys 或系统软件），请更换组合键";
                }
                else
                {
                    error = "注册快捷键失败: " + new Win32Exception(errCode).Message;
                }
                slot.LastError = error;
                slot.IsRegistered = false;
                return false;
            }

            slot.IsRegistered = true;
            slot.LastError = null;
            return true;
        }

        private void UnregisterSlot(int slotId)
        {
            HotkeySlot slot;
            if (_slots.TryGetValue(slotId, out slot))
            {
                if (slot.IsRegistered && !slot.UsingLowLevelHook && _source != null && _source.Handle != IntPtr.Zero)
                {
                    UnregisterHotKey(_source.Handle, slotId);
                }
                slot.IsRegistered = false;
                slot.UsingLowLevelHook = false;
            }
            UpdateLowLevelHookState();
        }

        private bool EnsureLowLevelHook()
        {
            if (_llHookHandle != IntPtr.Zero) return true;
            try
            {
                _llHookDelegate = LowLevelHookCallback;
                using (Process curProcess = Process.GetCurrentProcess())
                using (ProcessModule curModule = curProcess.MainModule)
                {
                    IntPtr hMod = GetModuleHandle(curModule.ModuleName);
                    _llHookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, _llHookDelegate, hMod, 0);
                }
                return _llHookHandle != IntPtr.Zero;
            }
            catch
            {
                _llHookHandle = IntPtr.Zero;
                return false;
            }
        }

        private void UpdateLowLevelHookState()
        {
            bool anyNeedHook = false;
            foreach (KeyValuePair<int, HotkeySlot> kv in _slots)
            {
                if (kv.Value.IsRegistered && kv.Value.UsingLowLevelHook)
                {
                    anyNeedHook = true;
                    break;
                }
            }
            if (!anyNeedHook && _llHookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_llHookHandle);
                _llHookHandle = IntPtr.Zero;
            }
        }

        private IntPtr LowLevelHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && !IsPaused)
            {
                int msg = wParam.ToInt32();
                KBDLLHOOKSTRUCT info = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                if ((info.flags & LLKHF_INJECTED) != 0)
                {
                    return CallNextHookEx(_llHookHandle, nCode, wParam, lParam);
                }

                if ((msg == WM_KEYUP || msg == WM_SYSKEYUP) && _swallowedVk != 0 && info.vkCode == _swallowedVk)
                {
                    _swallowedVk = 0;
                    return (IntPtr)1;
                }

                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                {
                    uint currentMods = GetCurrentModifiersMask();
                    foreach (KeyValuePair<int, HotkeySlot> kv in _slots)
                    {
                        HotkeySlot slot = kv.Value;
                        if (!slot.IsRegistered || !slot.UsingLowLevelHook) continue;
                        if (info.vkCode == slot.Vk && currentMods == slot.Modifiers)
                        {
                            // Suppress Start Menu pop-up on subsequent LWin/RWin release
                            keybd_event(0xFF, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                            _swallowedVk = info.vkCode;

                            Action cb = slot.Callback;
                            if (cb != null && _source != null)
                            {
                                _source.Dispatcher.BeginInvoke(cb);
                            }
                            return (IntPtr)1;
                        }
                    }
                }
            }
            return CallNextHookEx(_llHookHandle, nCode, wParam, lParam);
        }

        private static uint GetCurrentModifiersMask()
        {
            uint mods = 0;
            if ((GetAsyncKeyState(VK_MENU) & 0x8000) != 0) mods |= MOD_ALT;
            if ((GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0) mods |= MOD_CONTROL;
            if ((GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0) mods |= MOD_SHIFT;
            if (((GetAsyncKeyState(VK_LWIN) & 0x8000) != 0) || ((GetAsyncKeyState(VK_RWIN) & 0x8000) != 0))
            {
                mods |= MOD_WIN;
            }
            return mods;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && !IsPaused)
            {
                int id = wParam.ToInt32();
                HotkeySlot slot;
                if (_slots.TryGetValue(id, out slot) && slot.IsRegistered && !slot.UsingLowLevelHook)
                {
                    handled = true;
                    if (slot.Callback != null)
                    {
                        slot.Callback();
                    }
                }
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            List<int> ids = new List<int>(_slots.Keys);
            for (int i = 0; i < ids.Count; i++)
            {
                UnregisterSlot(ids[i]);
            }
            _slots.Clear();

            if (_llHookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_llHookHandle);
                _llHookHandle = IntPtr.Zero;
            }

            if (_source != null)
            {
                _source.RemoveHook(WndProc);
                _source.Dispose();
            }
        }
    }
}
