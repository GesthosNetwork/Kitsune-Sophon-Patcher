using System.Globalization;

namespace SophonPatcher.Core;

internal static class Logger
{
    public static void Info(string message) => ProgressBar.WriteLine($"[INFO] {message}");
    public static void Warning(string message) => ProgressBar.WriteLine($"[WARNING] {message}");
    public static void Error(string message) => ProgressBar.WriteLine($"[ERROR] {message}");
}

internal static class ProgressBar
{
    private const int BarWidth = 36;
    private static readonly object Sync = new();
    private static bool _lineActive;
    private static int _lastLineLength;

    public static void Report(string stage, int completed, int total, string? detail = null, int decimalPlaces = 1)
    {
        double percent = total <= 0
            ? 100d
            : Math.Clamp(completed * 100d / total, 0d, 100d);

        ReportPercent(stage, percent, total <= 0 ? "Complete" : $"{completed:N0}/{total:N0}", decimalPlaces: decimalPlaces);
    }

    public static void ReportPercent(string stage, double percent, string? count = null, string? detail = null, int decimalPlaces = 1)
    {
        percent = Math.Clamp(percent, 0d, 100d);
        decimalPlaces = Math.Clamp(decimalPlaces, 0, 6);
        string formattedPercent = percent.ToString($"F{decimalPlaces}", CultureInfo.InvariantCulture)
            .PadLeft(decimalPlaces + 4);
        int filled = Math.Clamp((int)Math.Floor(BarWidth * percent / 100d), 0, BarWidth);
        string completed = new string('=', filled);
        bool showPointer = filled < BarWidth;
        string pointer = showPointer ? ">" : string.Empty;
        int remainingCount = BarWidth - filled - (showPointer ? 1 : 0);
        string remaining = new string('.', remainingCount);

        string bar = completed + pointer + remaining;
        string line = $"[{stage}] [{bar}] {formattedPercent}%";

        if (!string.IsNullOrWhiteSpace(count))
            line += $" ({count})";

        lock (Sync)
        {
            try
            {
                Console.Write('\r');
                Console.Write('[' + stage + "] [");
                Console.ForegroundColor = ConsoleColor.Green;
                Console.Write(completed + pointer);
                Console.ResetColor();
                Console.Write(remaining);
                Console.Write("] " + formattedPercent + "%");
                if (!string.IsNullOrWhiteSpace(count))
                    Console.Write($" ({count})");

                int padding = Math.Max(0, _lastLineLength - line.Length);
                if (padding > 0)
                    Console.Write(new string(' ', padding));
                _lastLineLength = line.Length;
                _lineActive = true;
            }
            catch {}
            finally
            {
                try { Console.ResetColor(); } catch {}
            }
        }

        global::Program.SetTitle($"{stage} {formattedPercent.Trim()}%");
    }

    public static void WriteLine(string message = "")
    {
        lock (Sync)
        {
            try
            {
                if (_lineActive)
                {
                    Console.WriteLine();
                    _lineActive = false;
                    _lastLineLength = 0;
                }

                Console.WriteLine(message);
            }
            catch {}
        }
    }

    public static void End()
    {
        lock (Sync)
        {
            if (!_lineActive)
                return;

            try { Console.WriteLine(); }
            catch {}
            _lineActive = false;
            _lastLineLength = 0;
        }
    }
}
