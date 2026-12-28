using System.Text.RegularExpressions;

namespace Tasklark.Agents;

/// <summary>How the person pays, or does not: with the account of an app they have, with a key, or with nothing because it runs on this PC.</summary>
public enum AiWay { App, Key, Here }

/// <summary>The three forms in which a model on the network takes a conversation with tools.</summary>
public enum AiForm { Chat, Responses, Messages }

/// <summary>One AI that can do big jobs. `App` is the program that works with the person's account; `Address` is where a key is good.</summary>
public sealed record AiMaker(string Id, string Name, string Company)
{
    public string App { get; init; } = "";
    /// <summary>What the person knows the program as, and where they get it.</summary>
    public string AppName { get; init; } = "";
    public string AppPage { get; init; } = "";
    /// <summary>What to type in a terminal to sign in.</summary>
    public string SignIn { get; init; } = "";
    public string Address { get; init; } = "";
    public AiForm Form { get; init; }
    public string KeyPage { get; init; } = "";
    /// <summary>Which model to begin with: the first pattern that fits, and of those that fit it the highest number. New models need no new Tasklark.</summary>
    public string[] Prefers { get; init; } = [];
    /// <summary>What else people call it.</summary>
    public string[] AlsoCalled { get; init; } = [];
    /// <summary>What its keys look like, where they look like nobody else's.</summary>
    public string KeyForm { get; init; } = "";
    /// <summary>What its keys look like, where they have no mark of their own: whether one is, only the company can tell.</summary>
    public string MayBe { get; init; } = "";
    /// <summary>It has no button until it is connected; its key is enough to find it.</summary>
    public bool IsMore { get; init; }
    /// <summary>One sentence for the page, where there is something to know.</summary>
    public string About { get; init; } = "";

    public bool HasApp => App.Length > 0;
    public bool TakesKey => Address.Length > 0 || Id == AiCatalog.Other;
}

public static partial class AiCatalog
{
    public const string Claude = "claude", Here = "here", Other = "other";

    /// <summary>What to begin with at a company that has the models of many.</summary>
    private static readonly string[] OpenModels =
    [
        @"(?:^|/)qwen-?(\d+(?:\.\d+)?)-max$", @"(?:^|/)glm-(\d+(?:\.\d+)?)$", @"(?:^|/)kimi-k(\d+(?:\.\d+)?)-pro$", @"(?:^|/)deepseek-v(\d+(?:\.\d+)?)-pro$",
        @"(?:^|/)minimax-m(\d+(?:\.\d+)?)$", @"^command-a-(\d+)-\d{4}$", @"(?:^|/)nemotron-(\d+(?:\.\d+)?)-ultra", "(?:^|/)gpt-oss-120b$", @"(?:^|/)llama-(\d+(?:\.\d+)?)-70b",
    ];

    public static readonly AiMaker[] All =
    [
        new(Claude, "Claude", "Anthropic")
        {
            App = "claude", AppName = "Claude Code", AppPage = "https://claude.com/claude-code", SignIn = "claude",
            Address = "https://api.anthropic.com/v1", Form = AiForm.Messages, KeyPage = "https://platform.claude.com/settings/keys",
            Prefers = [@"^claude-opus-(\d+(?:-\d{1,2})?)$", @"^claude-sonnet-(\d+(?:-\d{1,2})?)$"], AlsoCalled = ["claude code"], KeyForm = "^sk-ant-",
        },
        new("chatgpt", "ChatGPT", "OpenAI")
        {
            App = "codex", AppName = "Codex", AppPage = "https://developers.openai.com/codex/cli", SignIn = "codex login",
            Address = "https://api.openai.com/v1", Form = AiForm.Responses, KeyPage = "https://platform.openai.com/api-keys",
            Prefers = [@"^gpt-(\d+(?:\.\d+)?)-sol$", @"^gpt-(\d+(?:\.\d+)?)$"], AlsoCalled = ["chat gpt", "gpt", "open ai", "openai"], KeyForm = "^sk-(?:proj|svcacct|admin)-|T3BlbkFJ",
        },
        new("codex", "Codex", "OpenAI")
        {
            App = "codex", AppName = "Codex", AppPage = "https://developers.openai.com/codex/cli", SignIn = "codex login", AlsoCalled = ["open ai codex"],
        },
        new("gemini", "Gemini", "Google")
        {
            Address = "https://generativelanguage.googleapis.com/v1beta/openai", KeyPage = "https://aistudio.google.com/apikey",
            Prefers = [@"^gemini-(\d+(?:\.\d+)?)-flash$", @"^gemini-(\d+(?:\.\d+)?)-flash-lite$", @"^gemini-(\d+(?:\.\d+)?)-hydrogen$", @"^gemini-(\d+(?:\.\d+)?)-pro$"], AlsoCalled = ["google gemini"], KeyForm = @"^AIza|^AQ\.",
            About = "Gemini works with a key. Google's own app for its monthly plans can't be held to Tasklark's tools only, so Tasklark does not use it.",
        },
        new("grok", "Grok", "xAI")
        {
            App = "grok", AppName = "Grok Build", AppPage = "https://x.ai/cli", SignIn = "grok login",
            Address = "https://api.x.ai/v1", Form = AiForm.Responses, KeyPage = "https://console.x.ai",
            Prefers = [@"^grok-(\d+(?:\.\d{1,2})?)$"], AlsoCalled = ["grock", "groc"], KeyForm = "^xai-",
        },
        new("kiro", "Kiro", "Amazon")
        {
            App = "kiro-cli", AppName = "Kiro CLI", AppPage = "https://kiro.dev/cli/", SignIn = "kiro-cli login", AlsoCalled = ["kero", "kyro"],
            About = "Kiro works through its own app for the terminal, Kiro CLI. The Kiro editor alone is not enough.",
        },
        new("deepseek", "DeepSeek", "DeepSeek")
        {
            Address = "https://api.deepseek.com", MayBe = @"^sk-[0-9a-f]{32}$", KeyPage = "https://platform.deepseek.com/api_keys", Prefers = ["^deepseek-flash$", @"^deepseek-v(\d+(?:\.\d+)?)-pro$"], AlsoCalled = ["deep seek"],
        },
        new("mistral", "Mistral", "Mistral AI")
        {
            Address = "https://api.mistral.ai/v1", MayBe = @"^[A-Za-z0-9]{32}$", KeyPage = "https://console.mistral.ai/api-keys", Prefers = ["^mistral-large-latest$", "^mistral-medium-latest$"],
        },
        new("kimi", "Kimi", "Moonshot AI")
        {
            Address = "https://api.moonshot.ai/v1", MayBe = @"^sk-[A-Za-z0-9]{40,60}$", KeyPage = "https://platform.kimi.ai/console/api-keys", Prefers = [@"^kimi-k(\d+(?:\.\d+)?)-pro$", @"^kimi-k(\d+(?:\.\d+)?)$"], AlsoCalled = ["kimmy"],
        },
        new("openrouter", "OpenRouter", "OpenRouter")
        {
            Address = "https://openrouter.ai/api/v1", KeyPage = "https://openrouter.ai/keys", AlsoCalled = ["open router"], KeyForm = "^sk-or-",
            Prefers = [@"^openai/gpt-(\d+(?:\.\d+)?)-sol$", @"^google/gemini-(\d+(?:\.\d+)?)-hydrogen$"],
            About = "One key for hundreds of models of many companies: Qwen, GLM, Llama and others too.",
        },
        new("otari", "Otari", "Otari") { IsMore = true, Address = "https://api.otari.ai/api/v1", KeyPage = "https://otari.ai/dashboard#/keys", KeyForm = "^otk_(?!v1_eu_)", Prefers = [@"^alibaba/qwen(\d+(?:\.\d+)?)-flash$", .. OpenModels] },
        new("otarieu", "Otari EU", "Otari") { IsMore = true, Address = "https://eu.api.otari.ai/api/v1", KeyPage = "https://otari.ai/dashboard#/keys", KeyForm = "^otk_v1_eu_", Prefers = [@"^alibaba/qwen(\d+(?:\.\d+)?)-flash$", .. OpenModels] },
        new("groq", "Groq", "Groq") { IsMore = true, Address = "https://api.groq.com/openai/v1", KeyPage = "https://console.groq.com/keys", Prefers = OpenModels, KeyForm = @"^gsk_" },
        new("qwen", "Qwen", "Alibaba Cloud") { IsMore = true, Address = "https://dashscope-intl.aliyuncs.com/compatible-mode/v1", MayBe = @"^sk-[0-9a-f]{32}$|^sk-ws-", KeyPage = "https://modelstudio.console.alibabacloud.com/", Prefers = OpenModels, AlsoCalled = ["alibaba"] },
        new("glm", "GLM", "Z.ai") { IsMore = true, Address = "https://api.z.ai/api/paas/v4", KeyPage = "https://z.ai/manage-apikey/apikey-list", Prefers = OpenModels, KeyForm = @"^[0-9a-f]{32}\.\w{16}$", AlsoCalled = ["zhipu"] },
        new("minimax", "MiniMax", "MiniMax") { IsMore = true, Address = "https://api.minimax.io/v1", MayBe = @"^eyJ|^sk-(?:cp|api)-", KeyPage = "https://platform.minimax.io", Prefers = OpenModels, AlsoCalled = ["mini max"] },
        new("cohere", "Cohere", "Cohere") { IsMore = true, Address = "https://api.cohere.ai/compatibility/v1", MayBe = @"^(?:co_)?[A-Za-z0-9]{40}$", KeyPage = "https://dashboard.cohere.com/api-keys", Prefers = OpenModels },
        new("together", "Together AI", "Together AI") { IsMore = true, Address = "https://api.together.xyz/v1", KeyPage = "https://api.together.ai/settings/api-keys", Prefers = OpenModels, KeyForm = @"^tgp_v1_" },
        new("fireworks", "Fireworks AI", "Fireworks AI") { IsMore = true, Address = "https://api.fireworks.ai/inference/v1", KeyPage = "https://app.fireworks.ai/settings/users/api-keys", Prefers = OpenModels, KeyForm = @"^fw_" },
        new("nvidia", "NVIDIA", "NVIDIA") { IsMore = true, Address = "https://integrate.api.nvidia.com/v1", KeyPage = "https://build.nvidia.com/settings/api-keys", Prefers = OpenModels, KeyForm = @"^nvapi-" },
        new("huggingface", "Hugging Face", "Hugging Face") { IsMore = true, Address = "https://router.huggingface.co/v1", KeyPage = "https://huggingface.co/settings/tokens", Prefers = OpenModels, KeyForm = @"^hf_" },
        new("cerebras", "Cerebras", "Cerebras") { IsMore = true, Address = "https://api.cerebras.ai/v1", KeyPage = "https://cloud.cerebras.ai", Prefers = OpenModels, KeyForm = @"^csk-" },
        new("sambanova", "SambaNova", "SambaNova") { IsMore = true, Address = "https://api.sambanova.ai/v1", MayBe = @"^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$", KeyPage = "https://cloud.sambanova.ai/apis", Prefers = OpenModels },
        new("vercel", "Vercel AI Gateway", "Vercel") { IsMore = true, Address = "https://ai-gateway.vercel.sh/v1", KeyPage = "https://vercel.com/ai-gateway", Prefers = [@"^openai/gpt-(\d+(?:\.\d+)?)-sol$", .. OpenModels], KeyForm = @"^vck_" },
        new(Here, "On this PC", "") { AlsoCalled = ["my own ai", "ollama", "lm studio", "the local model", "local ai"], About = "A model that runs here, in Ollama, LM Studio or a program like them. It costs nothing, and nothing leaves this PC. It needs a strong PC, and small models fail at long jobs." },
        new(Other, "Another AI", "") { About = "Paste its key and press Connect. Tasklark finds out the rest." },
    ];

    /// <summary>Whose key this is, by the mark that it begins with. Null when it has none that is known.</summary>
    public static AiMaker? WhoseKey(string key) => All.FirstOrDefault(m => m.KeyForm.Length > 0 && Regex.IsMatch(key, m.KeyForm));

    /// <summary>Those whose keys look just like this one, seldom more than one. No other company is ever shown the key.</summary>
    public static IEnumerable<AiMaker> MayOwn(string key) => WhoseKey(key) is null ? All.Where(m => m.MayBe.Length > 0 && Regex.IsMatch(key, m.MayBe)) : [];

    public static AiMaker? Of(string id) => All.FirstOrDefault(m => m.Id == id);

    /// <summary>Where programs that run models on this PC answer.</summary>
    public static readonly (string Name, string Address)[] OnThisPc =
        [("Ollama", "http://127.0.0.1:11434/v1"), ("LM Studio", "http://127.0.0.1:1234/v1"), ("llama.cpp", "http://127.0.0.1:8080/v1"), ("Jan", "http://127.0.0.1:1337/v1")];

    [GeneratedRegex(@"embed|whisper|tts|audio|image|imagine|video|realtime|live|transcri|moderation|ocr|rerank|guard|dall-e|sora|veo|speech|banana|lyria|imagen|aqa|codex-mini|babbage|davinci|instruct$", RegexOptions.IgnoreCase)]
    private static partial Regex NoTalker();

    /// <summary>The models that can hold a conversation, the newest numbers first.</summary>
    public static List<string> Talkers(IEnumerable<string> models) =>
        [.. models.Select(m => m.StartsWith("models/", StringComparison.Ordinal) ? m[7..] : m).Where(m => m.Length is > 0 and < 200 && !NoTalker().IsMatch(m)).Distinct().Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The model to begin with; the first of the list when none is preferred, and empty when there is none.</summary>
    public static string Pick(AiMaker maker, IReadOnlyList<string> models) => Picks(maker, models).FirstOrDefault() ?? "";

    /// <summary>The models to begin with, the best first.</summary>
    public static IEnumerable<string> Picks(AiMaker maker, IReadOnlyList<string> models)
    {
        foreach (var pattern in maker.Prefers)
        {
            var best = models.Select(m => (Model: m, Match: Regex.Match(m, pattern, RegexOptions.IgnoreCase))).Where(m => m.Match.Success).OrderByDescending(m => Number(m.Match.Groups[1].Value)).Select(m => m.Model).FirstOrDefault();
            if (best is not null) yield return best;
        }
        if (models.Count > 0) yield return models[0];
    }

    /// <summary>"5-6" and "5.6" are the same, and both come before "5.10".</summary>
    private static Version Number(string text) => Version.TryParse(text.Replace('-', '.') is var dotted && dotted.Contains('.') ? dotted : dotted + ".0", out var version) ? version : new Version(0, 0);

    /// <summary>Who is meant by "Chat GPT" or "grok"; null for a name that is none of them.</summary>
    public static AiMaker? Called(string name)
    {
        var said = Text.Normalized(name);
        return said.Length == 0 ? null : All.FirstOrDefault(m => m.Id != Other && (Text.Normalized(m.Name) == said || m.AlsoCalled.Any(a => Text.Normalized(a) == said)));
    }
}
