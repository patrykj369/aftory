// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Ai;

namespace Aftory.Infrastructure.Ai;

/// <summary>Adapter types (docs/72 §2). The wire names are what the operator writes in <c>Ai:Providers:n:Type</c>.</summary>
public static class AiProviderTypes
{
    public const string Synthetic = "synthetic";
    public const string Ollama = "ollama";
    public const string OpenAiCompatible = "openai_compatible";
    public const string OpenAi = "openai";
    public const string AzureOpenAi = "azure_openai";
    public const string Anthropic = "anthropic";
    public const string Gemini = "gemini";

    public static readonly string[] Http = [Ollama, OpenAiCompatible, OpenAi, AzureOpenAi, Anthropic, Gemini];

    /// <summary>Services that are always someone else's infrastructure.</summary>
    public static bool AlwaysExternal(string type) => type is OpenAi or AzureOpenAi or Anthropic or Gemini;

    /// <summary>
    /// What has been shown for each type (docs/67 §2: implemented, contract-verified, checked with a live service). Kept
    /// here, next to the code, and stated in docs/72 §5 with the versions and models it was checked with.
    /// </summary>
    public static string Support(string type) => type switch
    {
        Synthetic => "validated",
        Ollama => "validated",
        OpenAiCompatible => "validated_with_ollama",
        _ => "contract",
    };
}

/// <summary>
/// One adapter the operator of the installation offers (<c>Ai:Providers</c>). Organisations choose one by
/// <see cref="Name"/>; they never see or set the address or the key. Keys come from the environment, never from the UI.
/// </summary>
public sealed class AiProviderProfile
{
    /// <summary>What organisations choose, e.g. "ollama-qwen". Letters, digits, '-', '_' and '.'.</summary>
    public string Name { get; set; } = "";

    public string Type { get; set; } = "";

    /// <summary>Base address: Ollama "http://127.0.0.1:11434", OpenAI-compatible ".../v1", Azure "https://x.openai.azure.com".</summary>
    public string BaseUrl { get; set; } = "";

    /// <summary>Model (Ollama, OpenAI-compatible, OpenAI, Anthropic, Gemini) or deployment (Azure OpenAI).</summary>
    public string Model { get; set; } = "";

    /// <summary>Optional for Ollama and OpenAI-compatible servers; required for the external services.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Azure OpenAI: empty for the v1 API (/openai/v1, model in the body); a dated api-version for the older deployments path.</summary>
    public string? ApiVersion { get; set; }

    /// <summary>local (default for Ollama and OpenAI-compatible) or external. The external services are always external.</summary>
    public string? Location { get; set; }

    /// <summary>OpenAI-compatible servers: json_schema (default), json_object or none, for servers without structured output.</summary>
    public string? StructuredOutput { get; set; }

    /// <summary>Overrides <see cref="AiOptions.TimeoutSeconds"/> for this adapter, e.g. a slow CPU model.</summary>
    public int? TimeoutSeconds { get; set; }

    /// <summary>
    /// Most tokens the model may write (num_predict / max_tokens / maxOutputTokens). Without a value 1024 for a server of one's own
    /// and 8192 for the external services, whose models count what they think before they answer.
    /// </summary>
    public int? MaxOutputTokens { get; set; }

    public int EffectiveMaxOutputTokens => MaxOutputTokens ?? (EffectiveLocation == AiProviderLocation.External ? 8192 : 1024);

    /// <summary>Without a value 0 for a server of one's own; the external services are not sent any, because their newer models refuse it.</summary>
    public double? Temperature { get; set; }

    public double? EffectiveTemperature => Temperature ?? (EffectiveLocation == AiProviderLocation.External ? null : 0);

    public AiProviderLocation EffectiveLocation =>
        AiProviderTypes.AlwaysExternal(Type) || string.Equals(Location, "external", StringComparison.OrdinalIgnoreCase)
            ? AiProviderLocation.External
            : AiProviderLocation.Local;

    /// <summary>What is wrong with the profile, or null. A profile with a problem is not offered to anyone.</summary>
    public string? Problem()
    {
        if (Name.Length is 0 or > 40 || !Name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
        {
            return "name: 1-40 letters, digits, '-', '_' or '.'";
        }

        if (!AiProviderTypes.Http.Contains(Type))
        {
            return $"type: one of {string.Join(", ", AiProviderTypes.Http)}";
        }

        if (Location is not null && Location is not ("local" or "external"))
        {
            return "location: local or external";
        }

        if (AiProviderTypes.AlwaysExternal(Type) && string.Equals(Location, "local", StringComparison.Ordinal))
        {
            return "location: this service is always external";
        }

        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(url.UserInfo)
            || !string.IsNullOrEmpty(url.Query) || !string.IsNullOrEmpty(url.Fragment))
        {
            return "baseUrl: an absolute http(s) address without credentials, query or fragment";
        }

        // Plain HTTP only inside the operator's own network; anything external goes over TLS.
        if (url.Scheme == "http" && EffectiveLocation == AiProviderLocation.External)
        {
            return "baseUrl: external adapters need https";
        }

        if (string.IsNullOrWhiteSpace(Model) || Model.Length > 200)
        {
            return "model: required, at most 200 characters";
        }

        if (AiProviderTypes.AlwaysExternal(Type) && string.IsNullOrWhiteSpace(ApiKey))
        {
            return "apiKey: required for this service";
        }

        if (StructuredOutput is not null && StructuredOutput is not ("json_schema" or "json_object" or "none"))
        {
            return "structuredOutput: json_schema, json_object or none";
        }

        if (TimeoutSeconds is < 1 or > 600)
        {
            return "timeoutSeconds: 1-600";
        }

        return MaxOutputTokens is < 16 or > 32768 ? "maxOutputTokens: 16-32768" : null;
    }
}
