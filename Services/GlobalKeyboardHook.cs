using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KeyCommandMouse.Services;

/// <summary>
/// Low-level global keyboard hook (WH_KEYBOARD_LL) that captures key presses
/// system-wide. Fires the KeyPressed event on every key-down, passing the
/// virtual key code.
/// </summary>
public sealed class GlobalKeyboardHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;

    private IntPtr _hookId = IntPtr.Zero;
    private readonly LowLevelKeyboardProc _proc;
    private bool _disposed;

    /// <summary>
    /// Fired when a key is pressed down (vkCode = Win32 virtual-key code).
    /// Handlers return true to BLOCK the key (prevent it reaching other apps).
    /// </summary>
    public event Func<int, bool>? KeyPressed;

    public GlobalKeyboardHook()
    {
        // Must store the delegate to prevent GC collection while the hook is active
        _proc = HookCallback;
    }

    /// <summary>Install the global hook. Must be called from a thread with a message pump.</summary>
    public void Install()
    {
        if (_hookId != IntPtr.Zero) return; // already installed

        using var process = Process.GetCurrentProcess();
        using var module = process.MainModule;
        if (module == null) return;

        _hookId = SetWindowsHookEx(
            WH_KEYBOARD_LL,
            _proc,
            GetModuleHandle(module.ModuleName),
            0);

        if (_hookId == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            DiagnosticLog.Write($"[GlobalKeyboardHook] SetWindowsHookEx failed: {error}");
        }
    }

    /// <summary>Uninstall the hook.</summary>
    public void Uninstall()
    {
        if (_hookId == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hookId);
        _hookId = IntPtr.Zero;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
            {
                // lParam points to KBDLLHOOKSTRUCT; vkCode is the first DWORD
                int vkCode = Marshal.ReadInt32(lParam);

                // If any handler returns true, block the key from other apps
                bool block = false;
                foreach (Func<int, bool> handler in KeyPressed?.GetInvocationList() ?? Array.Empty<Delegate>())
                {
                    if (handler(vkCode)) block = true;
                }

                if (block)
                    return new IntPtr(1); // non-zero = suppress this key event
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        Uninstall();
        _disposed = true;
    }

    // ── P/Invoke ──────────────────────────────────────────────

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn,
        IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);
}
