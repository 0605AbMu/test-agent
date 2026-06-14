using System.Diagnostics;
using System.Text.Json;
using PuppeteerSharp;

namespace TestAgent;

public sealed class ChromeManager : IAsyncDisposable
{
    private const int DebugPort = 9222;
    private const string BrowserUrl = "http://localhost:9222";

    private IBrowser? _browser;
    public IBrowser? Browser => _browser;

    public async Task LaunchAsync()
    {
        var chromePath = FindChrome()
            ?? throw new FileNotFoundException(
                "Chrome topilmadi. Config.cs da ChromePath ni to'ldiring.");

        var userDataDir = FindUserDataDir();

        Logger.Info($"Chrome:  {chromePath}");
        Logger.Info($"Profil:  {userDataDir}");

        // 1. Avval debug port orqali mavjud Chrome'ga ulanishga harakat
        if (!await TryConnectAsync())
        {
            // 2. Chrome ochiq bo'lsa — yopamiz
            KillChromeIfRunning();

            // 3. Chrome'ni debug port bilan ishga tushiramiz
            StartChromeProcess(chromePath, userDataDir, "");

            // 4. Debug port tayyor bo'lguncha kutamiz
            await WaitForDebugPortAsync();

            // 5. Ulanamiz
            _browser = await Puppeteer.ConnectAsync(new ConnectOptions
            {
                BrowserURL      = BrowserUrl,
                DefaultViewport = null   // viewport ni o'zgartirmasin — oyna o'lchami saqlansin
            });
        }

        Logger.Success("Chrome muvaffaqiyatli ishga tushdi");
    }

    // Mavjud Chrome'ga debug port orqali ulanish
    private async Task<bool> TryConnectAsync()
    {
        try
        {
            _browser = await Puppeteer.ConnectAsync(new ConnectOptions
            {
                BrowserURL      = BrowserUrl,
                DefaultViewport = null
            });
            Logger.Info("Mavjud Chrome'ga ulandi");
            return true;
        }
        catch
        {
            return false;
        }
    }

    // Chrome'ni to'g'ridan-to'g'ri binary orqali ishga tushiradi
    private static void StartChromeProcess(string chromePath, string userDataDir, string profileName)
    {
        Logger.Info("Chrome ishga tushirilmoqda...");

        var psi = new ProcessStartInfo
        {
            FileName               = chromePath,
            UseShellExecute        = false,
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
        };

        psi.ArgumentList.Add($"--remote-debugging-port={DebugPort}");
        // macOS: standart Chrome papkasida remote debugging ishlamaydi (Chrome cheklovi).
        // Shuning uchun agent uchun alohida papka ishlatiladi.
        psi.ArgumentList.Add($"--user-data-dir={userDataDir}");
        psi.ArgumentList.Add("--no-first-run");
        psi.ArgumentList.Add("--no-default-browser-check");

        var proc = Process.Start(psi)!;
        proc.OutputDataReceived += (_, _) => { };
        proc.ErrorDataReceived  += (_, _) => { };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
    }

    // Debug port 9222 da tayyor bo'lguncha kutadi (max 15 sekund)
    private static async Task WaitForDebugPortAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        var deadline = DateTime.UtcNow.AddSeconds(15);

        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var resp = await http.GetAsync($"{BrowserUrl}/json/version");
                if (resp.IsSuccessStatusCode)
                {
                    Logger.Info("Debug port tayyor");
                    return;
                }
            }
            catch { /* henuz tayyor emas */ }

            await Task.Delay(500);
        }

        throw new TimeoutException("Chrome debug porti 15 sekund ichida ochmadi.");
    }

    // Agent uchun alohida Chrome profil papkasini qaytaradi.
    // macOS Chrome cheklovi: standart ~/Library/.../Google/Chrome papkasida
    // --remote-debugging-port ISHLAMAYDI. Shuning uchun alohida papka zarur.
    // Birinchi marta saytga login kerak, keyin cookie saqlanib qoladi.
    private static string FindUserDataDir()
    {
        if (!string.IsNullOrWhiteSpace(Config.ChromeUserDataDir))
        {
            Directory.CreateDirectory(Config.ChromeUserDataDir);
            return Config.ChromeUserDataDir;
        }

        var dir = OperatingSystem.IsWindows()
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "TestAgent", "chrome-profile")
            : OperatingSystem.IsMacOS()
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "TestAgent", "chrome-profile")
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".config", "testagent", "chrome-profile");

        Directory.CreateDirectory(dir);
        return dir;
    }

    // Barcha Chrome jarayonlarini (main + helpers) to'xtatadi
    private static void KillChromeIfRunning()
    {
        Logger.Warning("Chrome yopilmoqda...");

        if (OperatingSystem.IsMacOS())
        {
            // -f bayrog'i: process argumentlarida shu yo'l bo'lgan BARCHA jarayonlarni o'ldiradi
            // Bu main "Google Chrome" va barcha "Google Chrome Helper" larni birga o'ldiradi
            var psi = new ProcessStartInfo { FileName = "/usr/bin/pkill", UseShellExecute = false };
            psi.ArgumentList.Add("-9");           // SIGKILL — darhol
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add("/Applications/Google Chrome.app");
            Process.Start(psi)?.WaitForExit(3000);
        }
        else
        {
            // Windows: chrome.exe va barcha child jarayonlar
            foreach (var p in Process.GetProcessesByName("chrome"))
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                p.Dispose();
            }
        }

        // Barcha jarayonlar to'liq tugaguncha kutamiz
        WaitUntilChromeExits();
    }

    // Chrome jarayonlari to'liq yo'qolguncha kutadi
    private static void WaitUntilChromeExits(int maxWaitMs = 8000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(maxWaitMs);
        while (DateTime.UtcNow < deadline)
        {
            var running = OperatingSystem.IsWindows()
                ? Process.GetProcessesByName("chrome").Length
                : CountMacChromeProcesses();

            if (running == 0) { Logger.Info("Chrome to'liq yopildi"); return; }
            Thread.Sleep(300);
        }
        Logger.Warning("Chrome jarayonlari hali ham bor, davom etilmoqda...");
    }

    private static int CountMacChromeProcesses()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName               = "/bin/pgrep",
                UseShellExecute        = false,
                RedirectStandardOutput = true,
            };
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add("/Applications/Google Chrome.app");
            var proc = Process.Start(psi)!;
            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();
            return string.IsNullOrWhiteSpace(output) ? 0 : output.Trim().Split('\n').Length;
        }
        catch { return 0; }
    }

    private static string? FindChrome()
    {
        if (!string.IsNullOrWhiteSpace(Config.ChromePath) && File.Exists(Config.ChromePath))
            return Config.ChromePath;

        string[] candidates = OperatingSystem.IsWindows()
            ? new[]
            {
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Google\Chrome\Application\chrome.exe")
            }
            : OperatingSystem.IsMacOS()
            ? new[]
            {
                "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
                "/Applications/Chromium.app/Contents/MacOS/Chromium"
            }
            : new[]
            {
                "/usr/bin/google-chrome",
                "/usr/bin/chromium-browser",
                "/usr/bin/chromium"
            };

        return Array.Find(candidates, File.Exists);
    }

    public async ValueTask DisposeAsync()
    {
        // ConnectAsync bilan ulangan bo'lsa Chrome yopilmaydi — faqat ulanish uziladi
        if (_browser is not null)
        {
            await _browser.CloseAsync();
            _browser.Dispose();
        }
    }
}
