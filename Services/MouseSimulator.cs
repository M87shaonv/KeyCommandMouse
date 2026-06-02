using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KeyCommandMouse.Services;

/// <summary>
/// Simulates mouse clicks at absolute screen coordinates using Win32 SendInput.
/// </summary>
public static class MouseSimulator
{
    private const int INPUT_MOUSE = 0;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    // ── Structs ───────────────────────────────────────────────
    // Must exactly match the native Win32 INPUT/MOUSEINPUT layout.
    // On x64: MOUSEINPUT=32, INPUT=40. On x86: MOUSEINPUT=24, INPUT=28.

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public MOUSEINPUT mi;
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
    private struct POINT
    {
        public int X;
        public int Y;
    }

    // ── P/Invoke ──────────────────────────────────────────────

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    // ── Computed size ─────────────────────────────────────────
    private static readonly int _inputSize = Marshal.SizeOf<INPUT>();

    static MouseSimulator()
    {
        // Validate struct size matches native expectations
        int expected = IntPtr.Size == 8 ? 40 : 28;
        if (_inputSize != expected)
        {
            DiagnosticLog.Write($"[MouseSimulator] WARNING: INPUT size is {_inputSize}, expected {expected}");
        }
    }

    // ── Public API ────────────────────────────────────────────

    /// <summary>
    /// Move cursor to (x, y), left-click, then restore cursor position.
    /// Uses a two-step approach: absolute move via SendInput, then relative click.
    /// </summary>
    public static void ClickAt(int x, int y)
    {
        GetCursorPos(out POINT originalPos);
        DiagnosticLog.Write($"[MouseSimulator] ClickAt({x}, {y}), original=({originalPos.X}, {originalPos.Y})");

        int vscreenLeft = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vscreenTop = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vscreenWidth = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int vscreenHeight = GetSystemMetrics(SM_CYVIRTUALSCREEN);

        // Step 1: Absolute cursor move via SendInput
        int normX = (int)(((long)(x - vscreenLeft) * 65535) / vscreenWidth);
        int normY = (int)(((long)(y - vscreenTop) * 65535) / vscreenHeight);

        var move = new INPUT
        {
            type = INPUT_MOUSE,
            mi = new MOUSEINPUT
            {
                dx = normX,
                dy = normY,
                dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE
            }
        };

        uint sentMove = SendInput(1, new[] { move }, _inputSize);
        if (sentMove == 0)
            DiagnosticLog.Write($"[MouseSimulator] Move SendInput FAILED. LastError={Marshal.GetLastWin32Error()}");

        // Give the system time to process cursor movement
        Thread.Sleep(20);

        // Step 2: Left click at current position (relative)
        var down = new INPUT
        {
            type = INPUT_MOUSE,
            mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTDOWN }
        };
        var up = new INPUT
        {
            type = INPUT_MOUSE,
            mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTUP }
        };

        uint sentClick = SendInput(2, new[] { down, up }, _inputSize);
        if (sentClick < 2)
            DiagnosticLog.Write($"[MouseSimulator] Click SendInput only sent {sentClick}/2. LastError={Marshal.GetLastWin32Error()}");

        // Let the click register
        Thread.Sleep(50);

        // Restore cursor
        SetCursorPos(originalPos.X, originalPos.Y);
        DiagnosticLog.Write($"[MouseSimulator] ClickAt complete, cursor restored");
    }

    public static (int X, int Y) GetCursorPosition()
    {
        GetCursorPos(out POINT pt);
        return (pt.X, pt.Y);
    }
}
