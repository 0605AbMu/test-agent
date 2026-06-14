namespace TestAgent;

public static class Config
{
    // Google AI Studio API key — CI build paytida avtomatik to'ldiriladi
    public static string GeminiApiKey = "GEMINI_API_KEY_PLACEHOLDER";

    // Ixtiyoriy — Chrome yo'li (bo'sh qolsa avtomatik topiladi)
    public const string ChromePath = "";

    // Ixtiyoriy — agent profili uchun maxsus papka
    public const string ChromeUserDataDir = "";

    // Qaysi domenni va path ni kuzatish
    public const string WatchDomain = "student.eutas.uz";
    public const string WatchPath   = "/dak-exam-student/";

    // Selectorlar (student.eutas.uz exam sahifasi uchun)
    public static string QuestionSelector   = ".exam-test-question-new";
    public static string OptionsSelector    = ".exam-test-variant-new";
    public static string NextButtonSelector = ".exam-test-nav-button-new:not(.ant-btn-background-ghost)";

    // Kechikishlar (ms)
    public const int DelayBeforeAnswer   = 800;
    public const int DelayBetweenActions = 500;
    public const int UrlPollInterval     = 500;
    public const int PageLoadWait        = 1500;
}
