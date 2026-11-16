using FgoPet.Core.Dialogue;

namespace FgoPet.Infrastructure.Providers;

public sealed class ProviderCatalog
{
    public const string OpenAiKind = "openai";
    public const string DeepSeekKind = "deepseek";
    public const string CompatibleKind = "custom-openai-compatible";

    private static readonly IReadOnlyList<ProviderDescriptor> Definitions =
    [
        new(OpenAiKind, "OpenAI", "https://api.openai.com/v1"),
        new(DeepSeekKind, "DeepSeek", "https://api.deepseek.com/v1"),
        new(CompatibleKind, "自定义 OpenAI-compatible", "http://127.0.0.1:1234/v1"),
    ];

    private static readonly IReadOnlyList<ProviderPresetDescriptor> PresetDefinitions =
    [
        // 官方厂商 (Official)
        new("openai", OpenAiKind, "official", "OpenAI", "https://api.openai.com/v1", "gpt-4o-mini"),
        new("deepseek", DeepSeekKind, "official", "DeepSeek", "https://api.deepseek.com/v1", "deepseek-chat"),
        new("gemini", CompatibleKind, "official", "Google Gemini（OpenAI 兼容）", "https://generativelanguage.googleapis.com/v1beta/openai", "gemini-2.5-flash"),
        new("moonshot", CompatibleKind, "official", "Moonshot / Kimi", "https://api.moonshot.cn/v1", "kimi-k2-0711-preview"),
        new("zhipu", CompatibleKind, "official", "智谱 GLM", "https://open.bigmodel.cn/api/paas/v4", "glm-4.5"),
        new("dashscope", CompatibleKind, "official", "阿里云百炼（通义）", "https://dashscope.aliyuncs.com/compatible-mode/v1", "qwen-plus"),
        new("volcengine-ark", CompatibleKind, "official", "火山方舟（豆包）", "https://ark.cn-beijing.volces.com/api/v3", "", supportsModelList: false),
        new("minimax", CompatibleKind, "official", "MiniMax（海螺）", "https://api.minimaxi.com/v1", "MiniMax-Text-01"),
        new("baichuan", CompatibleKind, "official", "百川智能", "https://api.baichuan-ai.com/v1", "Baichuan4"),
        new("stepfun", CompatibleKind, "official", "阶跃星辰（StepFun）", "https://api.stepfun.com/v1", "step-2-16k"),
        new("lingyi", CompatibleKind, "official", "零一万物（01.AI）", "https://api.lingyiwanwu.com/v1", "yi-lightning"),
        new("qianfan", CompatibleKind, "official", "百度千帆", "https://qianfan.baidubce.com/v2", "ernie-4.0-turbo-8k"),
        new("hunyuan", CompatibleKind, "official", "腾讯混元", "https://api.hunyuan.cloud.tencent.com/v1", "hunyuan-standard"),
        new("mistral", CompatibleKind, "official", "Mistral", "https://api.mistral.ai/v1", "mistral-small-latest"),
        new("xai", CompatibleKind, "official", "xAI Grok", "https://api.x.ai/v1", "grok-3-mini"),
        new("groq", CompatibleKind, "official", "Groq", "https://api.groq.com/openai/v1", "llama-3.3-70b-versatile"),

        // 聚合平台与网关 (Aggregators & Gateways)
        new("siliconflow", CompatibleKind, "aggregator", "硅基流动", "https://api.siliconflow.cn/v1", "deepseek-ai/DeepSeek-V3"),
        new("openrouter", CompatibleKind, "aggregator", "OpenRouter", "https://openrouter.ai/api/v1", "openai/gpt-4o-mini",
            defaultHeaders: new Dictionary<string, string> { ["HTTP-Referer"] = "https://fgo-pet.app", ["X-Title"] = "FGO Pet" }),
        new("together", CompatibleKind, "aggregator", "Together AI", "https://api.together.xyz/v1", "meta-llama/Llama-3.3-70B-Instruct-Turbo"),
        new("deepinfra", CompatibleKind, "aggregator", "DeepInfra", "https://api.deepinfra.com/v1/openai", "deepseek-ai/DeepSeek-V3"),
        new("cloudflare", CompatibleKind, "aggregator", "Cloudflare AI Gateway", "https://gateway.ai.cloudflare.com/v1/account-id/gateway-name/openai", "gpt-4o-mini"),
        new("oneapi", CompatibleKind, "aggregator", "OneAPI / NewAPI", "http://localhost:3000/v1", "gpt-4o-mini"),

        // 本地推理服务 (Local Services)
        new("ollama", CompatibleKind, "local", "Ollama", "http://127.0.0.1:11434/v1", "qwen2.5:7b", keyOptional: true),
        new("lmstudio", CompatibleKind, "local", "LM Studio", "http://127.0.0.1:1234/v1", "", keyOptional: true),
        new("vllm", CompatibleKind, "local", "vLLM / 本地服务", "http://127.0.0.1:8000/v1", "", keyOptional: true),
        new("localai", CompatibleKind, "local", "LocalAI", "http://127.0.0.1:8080/v1", "lunademo", keyOptional: true),
        new("jan", CompatibleKind, "local", "Jan", "http://127.0.0.1:1337/v1", "mistral-ins-7b-q4", keyOptional: true),

        // 自定义 (Custom)
        new("custom", CompatibleKind, "custom", "自定义 OpenAI-compatible", "http://127.0.0.1:1234/v1", "gpt-4o-mini"),
    ];

    private readonly IReadOnlyDictionary<string, ProviderDescriptor> _byId =
        Definitions.ToDictionary(item => item.ProviderId, StringComparer.Ordinal);

    private readonly IReadOnlyDictionary<string, ProviderPresetDescriptor> _presetsById =
        PresetDefinitions.ToDictionary(item => item.PresetId, StringComparer.Ordinal);

    public IReadOnlyList<ProviderDescriptor> Providers => Definitions;

    public IReadOnlyList<ProviderPresetDescriptor> Presets => PresetDefinitions;

    public ProviderDescriptor Get(string providerId) =>
        _byId.TryGetValue(providerId, out var descriptor)
            ? descriptor
            : throw new KeyNotFoundException($"Unknown provider '{providerId}'.");

    public ProviderPresetDescriptor GetPreset(string presetId) =>
        _presetsById.TryGetValue(presetId, out var preset)
            ? preset
            : throw new KeyNotFoundException($"Unknown provider preset '{presetId}'.");

    public ProviderPresetDescriptor? FindPreset(string? presetId) =>
        !string.IsNullOrWhiteSpace(presetId) && _presetsById.TryGetValue(presetId.Trim(), out var preset)
            ? preset
            : null;

    /// <summary>
    /// True only when the preset is marked local (<see cref="ProviderPresetDescriptor.KeyOptional"/>) AND the
    /// endpoint host is a loopback address (<c>127.0.0.1</c>, <c>::1</c>, <c>localhost</c>).
    /// </summary>
    public bool IsKeyOptional(string? presetId, Uri? baseUri) =>
        baseUri is { IsAbsoluteUri: true, IsLoopback: true }
        && FindPreset(presetId) is { KeyOptional: true };

    public bool IsKeyOptional(string? presetId, string? baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && IsKeyOptional(presetId, uri);
}
