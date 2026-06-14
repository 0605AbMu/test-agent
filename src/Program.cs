using TestAgent;

Console.OutputEncoding = System.Text.Encoding.UTF8;

// --verbose bo'lsa loglar ko'rinadi, aks holda jimgina ishlaydi
Logger.Verbose = args.Contains("--verbose");

// Oynani boshqarish (faqat Windows)
if (OperatingSystem.IsWindows())
{
    if (Logger.Verbose)
    {
        // --verbose: oynani ko'rsatamiz (double-click bilan ochilgan bo'lsa ham)
        var hwnd = NativeMethods.GetConsoleWindow();
        if (hwnd != IntPtr.Zero)
            NativeMethods.ShowWindow(hwnd, 5); // SW_SHOW
    }
    else
    {
        // Normal: har doim oynani yashiramiz
        var hwnd = NativeMethods.GetConsoleWindow();
        if (hwnd != IntPtr.Zero)
            NativeMethods.ShowWindow(hwnd, 0); // SW_HIDE
    }
}

Logger.Info("TestAgent v1.0 — ishga tushdi");
Console.WriteLine();

if (string.IsNullOrWhiteSpace(Config.GeminiApiKey) || Config.GeminiApiKey == "YOUR_GEMINI_API_KEY")
{
    Logger.Error("Config.cs da GeminiApiKey ni to'ldiring! (https://aistudio.google.com/app/apikey)");
    Console.ReadKey();
    return;
}

// AI ulanishini tekshirish
Logger.Info("Gemini API tekshirilmoqda...");
using var geminiCheck = new GeminiClient();
try
{
    var testAnswer = await geminiCheck.AskAsync(
        "O'zbekistonning poytaxti qaysi shahar?",
        ["Samarqand", "Toshkent", "Buxoro", "Namangan"],
        CancellationToken.None);

    if (testAnswer is "1" or "2" or "3" or "4")
        Logger.Success($"Gemini API ishlayapdi ✓  (test javobi: {testAnswer}-variant)");
    else
    {
        Logger.Error($"Gemini API noto'g'ri javob qaytardi: '{testAnswer}'");
        Console.ReadKey();
        return;
    }
}
catch (Exception ex)
{
    Logger.Error($"Gemini API bilan ulanib bo'lmadi: {ex.Message}");
    Console.ReadKey();
    return;
}
Console.WriteLine();

await using var chrome = new ChromeManager();
try
{
    await chrome.LaunchAsync();
}
catch (FileNotFoundException ex)
{
    Logger.Error(ex.Message);
    Console.ReadKey();
    return;
}

var browser = chrome.Browser!;
var gemini  = new GeminiClient();

Console.WriteLine();
Logger.Info($"Kuzatilyapti: {Config.WatchDomain}{Config.WatchPath}*");
Logger.Info("Test sahifasiga o'ting — agent avtomatik boshlaydi.");
Logger.Info("Chiqish: Ctrl+C");
Console.WriteLine();

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

var tabFingerprints = new Dictionary<string, string>();
var bypassedTabs    = new HashSet<string>();
int tick            = 0;               // diagnostika uchun

while (!cts.Token.IsCancellationRequested)
{
    try
    {
        await Task.Delay(Config.UrlPollInterval, cts.Token);
        tick++;

        // Targets() — barcha tablarni qaytaradi (oldindan ochilganlar ham)
        PuppeteerSharp.ITarget[] targets;
        try { targets = browser.Targets(); }
        catch { continue; }

        // Har 5 sekundda barcha tab URL larini ko'rsatamiz
        if (tick % 10 == 0)
        {
            var urls = targets
                .Where(t => t.Type == PuppeteerSharp.TargetType.Page)
                .Select(t => t.Url)
                .ToArray();
            Logger.Debug($"Ochiq tablar ({urls.Length}): {string.Join(" | ", urls)}");
        }

        foreach (var target in targets)
        {
            if (target.Type != PuppeteerSharp.TargetType.Page) continue;

            var url = target.Url;
            if (string.IsNullOrEmpty(url)) continue;
            if (url.StartsWith("about:") || url.StartsWith("chrome:")) continue;

            if (!url.Contains(Config.WatchDomain, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!url.Contains(Config.WatchPath, StringComparison.OrdinalIgnoreCase))
            {
                Logger.Debug($"Domen topildi, path mos emas: {url}");
                continue;
            }

            PuppeteerSharp.IPage? page;
            try { page = await target.PageAsync(); }
            catch { continue; }
            if (page == null) continue;

            if (!bypassedTabs.Contains(url))
            {
                try
                {
                    await page.EvaluateExpressionAsync(
                        "Object.defineProperty(navigator,'webdriver',{get:()=>undefined})");
                    bypassedTabs.Add(url);
                }
                catch { }
            }

            await TrySolvePage(page, url, tabFingerprints, gemini, cts.Token);
        }
    }
    catch (OperationCanceledException) when (cts.Token.IsCancellationRequested) { break; }
    catch (Exception ex)
    {
        Logger.Error($"Monitor xato: {ex.Message}");
        await Task.Delay(2000);
    }
}

Console.WriteLine();
Logger.Info("TestAgent to'xtatildi.");

// ── Yordamchi funksiyalar ─────────────────────────────────

static async Task TrySolvePage(
    PuppeteerSharp.IPage page,
    string url,
    Dictionary<string, string> fingerprints,
    GeminiClient gemini,
    CancellationToken ct)
{
    try
    {
        var questions = await page.QuerySelectorAllAsync(Config.QuestionSelector);

        if (questions.Length == 0)
        {
            Logger.Debug($"URL mos, lekin '{Config.QuestionSelector}' topilmadi: {url}");
            return;
        }

        var firstText = await questions[0].EvaluateFunctionAsync<string>(
            "el => (el.querySelector('.exam-test-question-text-new') || el)" +
            "?.innerText?.trim()?.slice(0, 80) ?? ''");

        var fingerprint = $"{url}|{firstText}";

        if (fingerprints.TryGetValue(url, out var last) && last == fingerprint)
            return;

        fingerprints[url] = fingerprint;

        Logger.Info($"Test topildi → {url}");
        Logger.Info($"Savollar soni: {questions.Length}");

        var solver = new TestSolver(page, gemini);
        await solver.SolveCurrentPageAsync(ct);
    }
    catch (Exception ex) when (
        ex.Message.Contains("Target closed") ||
        ex.Message.Contains("Session closed") ||
        ex.Message.Contains("detached"))
    {
        // Tab yopildi — normal
    }
    catch (Exception ex)
    {
        Logger.Error($"Solve xato: {ex.Message}");
        await Task.Delay(2000);
    }
}
