using PuppeteerSharp;

namespace TestAgent;

public sealed class TestSolver
{
    private readonly IPage        _page;
    private readonly GeminiClient _gemini;

    public TestSolver(IPage page, GeminiClient gemini)
    {
        _page   = page;
        _gemini = gemini;
    }

    public async Task SolveCurrentPageAsync(CancellationToken ct = default)
    {
        try { await _page.WaitForSelectorAsync(Config.QuestionSelector, new WaitForSelectorOptions { Timeout = 3000 }); }
        catch { /* selector topilmasa — davom etamiz */ }

        var questions = await _page.QuerySelectorAllAsync(Config.QuestionSelector);
        if (questions.Length == 0)
        {
            Logger.Warning("Sahifada savol topilmadi");
            return;
        }

        Logger.Info($"{questions.Length} ta savol topildi");

        foreach (var q in questions)
        {
            ct.ThrowIfCancellationRequested();
            await MarkQuestionAsync(q, ct);
        }
    }

    private async Task MarkQuestionAsync(IElementHandle questionEl, CancellationToken ct)
    {
        // Savol matni
        var textEl = await questionEl.QuerySelectorAsync(".exam-test-question-text-new");
        var text = textEl != null
            ? await textEl.EvaluateFunctionAsync<string>("el => el.innerText || el.textContent || ''")
            : await questionEl.EvaluateFunctionAsync<string>("el => el.innerText || el.textContent || ''");
        text = text?.Trim() ?? "";

        if (string.IsNullOrEmpty(text))
        {
            Logger.Warning("Savol matni bo'sh, o'tkazildi");
            return;
        }

        Logger.Info($"Savol: {Truncate(text, 90)}");

        await MarkVariantsAsync(questionEl, text, ct);
    }

    private async Task MarkVariantsAsync(IElementHandle questionEl, string questionText, CancellationToken ct)
    {
        // Avval savol ichida, topilmasa — butun sahifada qidirish
        var options = await questionEl.QuerySelectorAllAsync(Config.OptionsSelector);
        if (options.Length == 0)
            options = await _page.QuerySelectorAllAsync(Config.OptionsSelector);

        if (options.Length == 0)
        {
            Logger.Warning("Variantlar topilmadi");
            return;
        }

        // Har bir variantning matn elementini va matnini yig'ish
        var textEls  = new IElementHandle?[options.Length];
        var rawTexts = new string[options.Length];

        for (int i = 0; i < options.Length; i++)
        {
            textEls[i] = await options[i].QuerySelectorAsync(".exam-test-variant-new-text");
            var el = textEls[i] ?? options[i];
            rawTexts[i] = (await el.EvaluateFunctionAsync<string>(
                "el => el.innerText || el.textContent || ''"))?.Trim() ?? "";
        }

        Logger.Debug($"Variantlar: {string.Join(" | ", rawTexts)}");

        // AI ga yuborishdan oldin matnlarni tozalash:
        //   - oxiridagi ";" / " ;" belgilari
        //   - boshidagi "A)", "B)", "1.", "2." kabi prefixlar
        var cleanTexts = rawTexts.Select(t =>
        {
            var s = t.TrimEnd().TrimEnd(';').TrimEnd();
            // "A) matn", "1. matn", "a) matn" kabi prefixlarni olib tashlash
            if (s.Length > 3 && s[1] is ')' or '.' && (char.IsLetter(s[0]) || char.IsDigit(s[0])))
                s = s[2..].TrimStart();
            return s;
        }).ToList();

        // AI dan to'g'ri javob raqamini olish
        var answer = await _gemini.AskAsync(questionText, cleanTexts, ct);

        if (!int.TryParse(answer.Trim(), out var correctIdx) || correctIdx < 1 || correctIdx > options.Length)
        {
            Logger.Warning($"Yaroqsiz AI javobi ({answer}) — variant belgilanmadi");
            return;
        }
        Logger.Success($"AI javobi: {correctIdx}-variant");

        // Barcha variantlardan OLDINGI belgilarni tozalash (double-marking oldini olish)
        await _page.EvaluateExpressionAsync(@"
            document.getElementById('__ta_s')?.remove();
            document.querySelectorAll('[data-ta]').forEach(e => e.removeAttribute('data-ta'));
            document.querySelectorAll('.exam-test-variant-new-text').forEach(el => {
                let t = (el.innerText || el.textContent || '').trimEnd();
                if      (t.endsWith(' ; ✅')) el.innerText = t.slice(0, -5).trimEnd();
                else if (t.endsWith(' ✅'))   el.innerText = t.slice(0, -2).trimEnd();
                else if (t.endsWith('✅'))    el.innerText = t.slice(0, -1).trimEnd();
                else if (t.endsWith(' ;'))        el.innerText = t.slice(0, -2).trimEnd();
                else if (t.endsWith(';'))         el.innerText = t.slice(0, -1).trimEnd();
            });
        ");

        // Faqat to'g'ri variantga belgi qo'shamiz
        var correctEl = textEls[correctIdx - 1] ?? options[correctIdx - 1];

#if DEBUG
        const bool isDebug = true;
#else
        const bool isDebug = false;
#endif

        await correctEl.EvaluateFunctionAsync<object>(
            @"(el, debug) => {
                let cur = (el.innerText || el.textContent || '').trimEnd();
                // Avvalgi barcha belgilarni tozalash
                if (cur.endsWith(' ; ✅')) cur = cur.slice(0, -5).trimEnd();
                if (cur.endsWith(' ✅'))   cur = cur.slice(0, -2).trimEnd();
                if (cur.endsWith('✅'))    cur = cur.slice(0, -1).trimEnd();
                if (cur.endsWith(' ;'))    cur = cur.slice(0, -2).trimEnd();
                if (cur.endsWith(';'))     cur = cur.slice(0, -1).trimEnd();
                // To'g'ri belgi qo'shish
                el.innerText = debug ? cur + ' ; ✅' : cur + ' ;';
            }",
            isDebug);

        var marker = isDebug ? " ; ✅" : " ;";
        Logger.Success($"{correctIdx}-variant belgilandi → oxiriga '{marker}' qo'shildi");

#if DEBUG
        // Debug modeda: to'g'ri variantni avtomatik bosib, keyingi testga o'tamiz
        try
        {
            // Outer container (.exam-test-variant-new) ni bosish — React selection triggeri
            await options[correctIdx - 1].ClickAsync();
            Logger.Info($"Debug: {correctIdx}-variant bosildi");
            await Task.Delay(Config.DelayBetweenActions, ct);
        }
        catch (Exception ex)
        {
            Logger.Warning($"Variant click xato: {ex.Message[..Math.Min(60, ex.Message.Length)]}");
        }

        await ClickNextAsync(ct);
#endif
    }

#if DEBUG
    private async Task ClickNextAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(Config.DelayBetweenActions, ct);
            var btn = await _page.QuerySelectorAsync(Config.NextButtonSelector);
            if (btn == null)
            {
                Logger.Warning($"Keyingi tugma topilmadi ('{Config.NextButtonSelector}')");
                return;
            }
            await btn.ClickAsync();
            Logger.Info("Keyingi testga o'tildi");
        }
        catch (Exception ex)
        {
            Logger.Warning($"Next click xato: {ex.Message[..Math.Min(60, ex.Message.Length)]}");
        }
    }
#endif

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "...";
}
