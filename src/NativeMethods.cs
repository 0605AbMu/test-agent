using System.Runtime.InteropServices;

namespace TestAgent;

internal static class NativeMethods
{
    [DllImport("kernel32.dll")]
    internal static extern IntPtr GetConsoleWindow();

    [DllImport("user32.dll")]
    internal static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    // Hozirgi console ga biriktirilgan jarayonlar sonini qaytaradi.
    // > 1 bo'lsa, CMD/PowerShell dan ishga tushirilgan (uning consolini yashirmaslik kerak).
    [DllImport("kernel32.dll")]
    internal static extern uint GetConsoleProcessList(uint[] processList, uint processCount);
}
