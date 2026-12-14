using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace QuickLauncher;

/// <summary>
/// Intercepts global hotkeys (Win + Space and Alt + Space) using a low-level keyboard hook.
/// Prevents the Windows Start menu and Windows input language switcher from opening
/// by masking the Win key with a synthetic Ctrl event without sticking the Windows key down.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private const int VK_SPACE = 0x20;
    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12; // Alt
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    // Keep delegate reference alive to prevent garbage collection while hook is active
    private readonly LowLevelKeyboardProc _proc;
    private IntPtr _hookId = IntPtr.Zero;
    private bool _isHotkeyDown;
    private bool _winKeyUsedWithHotkey;
    private readonly Action _onHotkeyPressed;

    public GlobalHotkeyService(Action onHotkeyPressed)
    {
        _onHotkeyPressed = onHotkeyPressed ?? throw new ArgumentNullException(nameof(onHotkeyPressed));
        _proc = HookCallback;
        ReleaseStuckKeys();
        InstallHook();
    }

    private void InstallHook()
    {
        IntPtr hMod = GetModuleHandle(null);
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, hMod, 0);
        if (_hookId == IntPtr.Zero)
        {
            Debug.WriteLine($"SetWindowsHookEx failed with error: {Marshal.GetLastWin32Error()}");
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var msg = (int)wParam;
            var kb = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

            if (kb.vkCode == VK_SPACE)
            {
                bool winDown = (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
                bool altDown = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                bool ctrlDown = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
                bool shiftDown = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;

                // Match Win + Space or Alt + Space without other modifiers
                bool isWinSpace = winDown && !ctrlDown && !altDown && !shiftDown;
                bool isAltSpace = altDown && !ctrlDown && !winDown && !shiftDown;

                if (isWinSpace || isAltSpace)
                {
                    if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                    {
                        if (isWinSpace)
                        {
                            _winKeyUsedWithHotkey = true;
                            // Mask the Start menu by pulsing Ctrl
                            MaskStartMenu();
                        }

                        if (!_isHotkeyDown)
                        {
                            _isHotkeyDown = true;
                            _onHotkeyPressed();
                        }

                        return (IntPtr)1; // Swallow the space key down
                    }
                    else if (msg == WM_KEYUP || msg == WM_SYSKEYUP)
                    {
                        _isHotkeyDown = false;
                        return (IntPtr)1; // Swallow the space key up
                    }
                }
            }
            else if (kb.vkCode == VK_LWIN || kb.vkCode == VK_RWIN)
            {
                if (msg == WM_KEYUP || msg == WM_SYSKEYUP)
                {
                    _isHotkeyDown = false;

                    if (_winKeyUsedWithHotkey)
                    {
                        _winKeyUsedWithHotkey = false;
                        MaskStartMenu();
                        // IMPORTANT: Never swallow the Win key release!
                        // Swallowing Win-up causes Windows to leave the Windows key stuck down.
                    }
                }
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public static void ReleaseStuckKeys()
    {
        try
        {
            keybd_event((byte)VK_LWIN, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event((byte)VK_RWIN, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event((byte)VK_CONTROL, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event((byte)VK_MENU, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event((byte)VK_SHIFT, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
        catch { }
    }

    private static void MaskStartMenu()
    {
        try
        {
            keybd_event((byte)VK_CONTROL, 0, 0, UIntPtr.Zero);
            keybd_event((byte)VK_CONTROL, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
        catch { }
    }

    public void Dispose()
    {
        ReleaseStuckKeys();
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
}
