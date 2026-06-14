namespace TestAgent;

public static class Logger
{
    public static bool Verbose { get; set; } = false;

    private static readonly object _lock = new();

    public static void Info(string msg)    => Write("[INFO]", msg, ConsoleColor.Cyan);
    public static void Success(string msg) => Write("[OK]  ", msg, ConsoleColor.Green);
    public static void Warning(string msg) => Write("[WARN]", msg, ConsoleColor.Yellow);
    public static void Error(string msg)   => Write("[ERR] ", msg, ConsoleColor.Red);
    public static void Debug(string msg)   => Write("[DBG] ", msg, ConsoleColor.Gray);

    private static void Write(string prefix, string msg, ConsoleColor color)
    {
        if (!Verbose) return;
        lock (_lock)
        {
            try
            {
                var time = DateTime.Now.ToString("HH:mm:ss");
                Console.Write($"[{time}] ");
                var prev = Console.ForegroundColor;
                Console.ForegroundColor = color;
                Console.Write(prefix);
                Console.ForegroundColor = prev;
                Console.WriteLine($" {msg}");
            }
            catch { }
        }
    }
}
