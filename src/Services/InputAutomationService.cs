using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace WinToys.Services
{
    public static class InputAutomationService
    {
        private const int INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const ushort VK_SHIFT = 0x10;
        private const ushort VK_CONTROL = 0x11;
        private const ushort VK_MENU = 0x12;
        private const ushort VK_V = 0x56;
        private const ushort VK_LWIN = 0x5B;
        private const ushort VK_RWIN = 0x5C;

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public int type;
            public INPUTUNION u;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUTUNION
        {
            [FieldOffset(0)]
            public MOUSEINPUT mi;
            [FieldOffset(0)]
            public KEYBDINPUT ki;
            [FieldOffset(0)]
            public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        private static int _pasteSerial = 0;

        public static IntPtr CaptureExternalForegroundWindow()
        {
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return IntPtr.Zero;
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == (uint)Process.GetCurrentProcess().Id)
                {
                    return IntPtr.Zero;
                }
                return hwnd;
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        public static bool IsValidExternalWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
            try
            {
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                return pid != 0 && pid != (uint)Process.GetCurrentProcess().Id;
            }
            catch
            {
                return false;
            }
        }

        public static void RestoreAndSendCtrlVAsync(IntPtr targetHwnd)
        {
            RestoreAndSendCtrlVAsync(targetHwnd, null);
        }

        public static void RestoreAndSendCtrlVAsync(IntPtr targetHwnd, Func<bool> shouldAbort)
        {
            int serial = Interlocked.Increment(ref _pasteSerial);
            Task.Run(delegate()
            {
                try
                {
                    Thread.Sleep(18);
                    if (Volatile.Read(ref _pasteSerial) != serial) return;
                    if (shouldAbort != null && shouldAbort()) return;

                    if (targetHwnd != IntPtr.Zero && IsWindow(targetHwnd))
                    {
                        if (GetForegroundWindow() != targetHwnd)
                        {
                            SetForegroundWindow(targetHwnd);
                            if (GetForegroundWindow() != targetHwnd)
                            {
                                uint pid;
                                uint targetThread = GetWindowThreadProcessId(targetHwnd, out pid);
                                uint curThread = GetCurrentThreadId();
                                if (targetThread != 0 && targetThread != curThread)
                                {
                                    AttachThreadInput(targetThread, curThread, true);
                                    SetForegroundWindow(targetHwnd);
                                    AttachThreadInput(targetThread, curThread, false);
                                }
                            }
                            Thread.Sleep(20);
                        }
                    }

                    if (Volatile.Read(ref _pasteSerial) != serial) return;
                    if (shouldAbort != null && shouldAbort()) return;

                    // Release any held Win/Alt/Shift modifiers so Ctrl+V isn't polluted
                    ReleaseStuckModifiers();
                    SendCtrlV();
                }
                catch
                {
                }
            });
        }

        private static void ReleaseStuckModifiers()
        {
            ushort[] mods = new ushort[] { VK_LWIN, VK_RWIN, VK_MENU, VK_SHIFT };
            for (int i = 0; i < mods.Length; i++)
            {
                if ((GetAsyncKeyState(mods[i]) & 0x8000) != 0)
                {
                    SendKey(mods[i], true);
                }
            }
        }

        private static void SendCtrlV()
        {
            INPUT[] inputs = new INPUT[4];
            inputs[0] = CreateKeyInput(VK_CONTROL, false);
            inputs[1] = CreateKeyInput(VK_V, false);
            inputs[2] = CreateKeyInput(VK_V, true);
            inputs[3] = CreateKeyInput(VK_CONTROL, true);
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendKey(ushort vk, bool keyUp)
        {
            INPUT[] inputs = new INPUT[] { CreateKeyInput(vk, keyUp) };
            SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        private static INPUT CreateKeyInput(ushort vk, bool keyUp)
        {
            INPUT input = new INPUT();
            input.type = INPUT_KEYBOARD;
            input.u.ki.wVk = vk;
            input.u.ki.wScan = 0;
            input.u.ki.dwFlags = keyUp ? KEYEVENTF_KEYUP : 0;
            input.u.ki.time = 0;
            input.u.ki.dwExtraInfo = IntPtr.Zero;
            return input;
        }
    }
}
