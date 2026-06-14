using System.Text.RegularExpressions;
using Google.GenAI;
using Google.GenAI.Types;

namespace TestAgent;

public sealed class GeminiClient : IDisposable
{
    private const string ModelName = "gemini-3.5-flash";

    private const string SystemPromptText =
        "Siz O'zbekiston bo'yicha mutaxassis yordamchisiz. " +
        "Savollarga aniq va to'g'ri javob bering. " +
        "Faqat bitta harf javob bering: A, B, C yoki D. Boshqa hech narsa yozmang.";

    private static readonly GenerateContentConfig DefaultConfig = new()
    {
        SystemInstruction = new Content { Parts = [new Part { Text = SystemPromptText }] },
        Temperature       = 0.1f,
        MaxOutputTokens   = 5,
        CandidateCount    = 1
    };

    private readonly Models _models;

    public GeminiClient()
    {
        _models = new Client(apiKey: Config.GeminiApiKey).Models;
    }

    public async Task<string> AskAsync(string question, List<string> options, CancellationToken ct = default)
    {
        var letters = new[] { "A", "B", "C", "D" };
        var opts    = string.Join("\n", options.Select((o, i) => $"{letters[i]}) {o}"));
        var prompt  = $"{question}\n\n{opts}\n\nJavob (A/B/C/D):";

        var raw = await SendAsync(prompt, ct);
        var ans = ParseAnswer(raw, options.Count);
        Logger.Debug($"AI raw='{raw.Trim()}' → {ans}-variant");
        return ans;
    }

    public async Task<string> AskOpenAsync(string question, CancellationToken ct = default)
    {
        return await SendAsync(question, ct);
    }

    private async Task<string> SendAsync(string prompt, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var response = await _models.GenerateContentAsync(ModelName, prompt, DefaultConfig, ct);
                return response.Text ?? "";
            }
            catch (OperationCanceledException) { throw; }
            catch (ClientError ex) when (ex.Message.Contains("429") || ex.Message.Contains("RATE_LIMIT") || ex.Message.Contains("quota"))
            {
                Logger.Warning("Gemini 429 — 60s kutilmoqda...");
                await Task.Delay(60_000, ct);
            }
            catch (ServerError ex)
            {
                Logger.Warning($"Gemini server xato — 5s kutilmoqda... ({ex.Message[..Math.Min(80, ex.Message.Length)]})");
                await Task.Delay(5_000, ct);
            }
            catch (Exception ex)
            {
                Logger.Warning($"Gemini xato — 5s kutilmoqda... ({ex.Message[..Math.Min(80, ex.Message.Length)]})");
                await Task.Delay(5_000, ct);
            }
        }
    }

    public static string ParseAnswer(string raw, int optionCount)
    {
        var s = raw.Trim();

        var m = Regex.Match(s, @"\b([A-Da-d])\b");
        if (m.Success)
        {
            int idx = char.ToUpper(m.Groups[1].Value[0]) - 'A' + 1;
            if (idx >= 1 && idx <= optionCount) return idx.ToString();
        }

        var dm = Regex.Matches(s, $@"\b([1-{optionCount}])\b");
        if (dm.Count > 0) return dm[^1].Groups[1].Value;

        var am = Regex.Match(s, @"[A-Da-d]");
        if (am.Success)
        {
            int idx = char.ToUpper(am.Value[0]) - 'A' + 1;
            if (idx >= 1 && idx <= optionCount) return idx.ToString();
        }

        Logger.Warning($"Javob ajratilmadi ('{s[..Math.Min(30, s.Length)]}') — 1 tanlanadi");
        return "1";
    }

    public void Dispose() { }
}
