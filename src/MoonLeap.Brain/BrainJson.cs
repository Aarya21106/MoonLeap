using System.Text.Json;
using System.Text.Json.Serialization;

namespace MoonLeap.Brain;

// Wire shapes for the two HTTP dialects. Serialized only through the source-generated BrainJsonContext (no reflection: AOT-safe).
// Response properties are nullable so a missing field can be told apart from an empty one (and fail closed).

internal sealed class OpenAiChatRequest
{
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("messages")] public List<WireMessage> Messages { get; set; } = [];
    [JsonPropertyName("max_tokens")] public int MaxTokens { get; set; }
    [JsonPropertyName("temperature")] public double Temperature { get; set; }
    [JsonPropertyName("stop")] public List<string>? Stop { get; set; }
    [JsonPropertyName("stream")] public bool Stream { get; set; }
    [JsonPropertyName("reasoning_effort")] public string? ReasoningEffort { get; set; }
}

/// <summary>
/// One chat turn on the wire. Text-only turns are written as <c>{"role":…,"content":"…"}</c> (the same bytes as always, so prompt
/// caches keep working); a turn with <see cref="Parts"/> writes "content" as an array of parts (vision). Written by
/// <see cref="WireMessageConverter"/>, which is AOT-safe (no reflection).
/// </summary>
[JsonConverter(typeof(WireMessageConverter))]
internal sealed class WireMessage
{
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    /// <summary>When set, "content" is this array of parts instead of the plain string.</summary>
    [JsonIgnore] public List<WirePart>? Parts { get; set; }
}

/// <summary>
/// One content part, for both dialects: OpenAI-compatible <c>{"type":"text","text"}</c> / <c>{"type":"image_url","image_url":{"url"}}</c>,
/// Anthropic <c>{"type":"text","text"}</c> / <c>{"type":"image","source":{"type":"base64","media_type","data"}}</c>. Null fields are not written.
/// </summary>
internal sealed class WirePart
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("text")] public string? Text { get; set; }
    [JsonPropertyName("image_url")] public WireImageUrl? ImageUrl { get; set; }
    [JsonPropertyName("source")] public WireImageSource? Source { get; set; }
}

internal sealed class WireImageUrl
{
    [JsonPropertyName("url")] public string Url { get; set; } = "";
}

internal sealed class WireImageSource
{
    [JsonPropertyName("type")] public string Type { get; set; } = "base64";
    [JsonPropertyName("media_type")] public string MediaType { get; set; } = "";
    [JsonPropertyName("data")] public string Data { get; set; } = "";
}

/// <summary>Writes a <see cref="WireMessage"/> with "content" as a string or as an array of parts. Requests only: reading is not supported.</summary>
internal sealed class WireMessageConverter : JsonConverter<WireMessage>
{
    public override WireMessage Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("WireMessage is only written.");

    public override void Write(Utf8JsonWriter writer, WireMessage value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("role", value.Role);
        writer.WritePropertyName("content");
        if (value.Parts is { Count: > 0 } parts) JsonSerializer.Serialize(writer, parts, BrainJsonContext.Default.ListWirePart);
        else writer.WriteStringValue(value.Content);
        writer.WriteEndObject();
    }
}

internal sealed class OpenAiChatResponse
{
    [JsonPropertyName("choices")] public List<OpenAiChoice>? Choices { get; set; }
    [JsonPropertyName("usage")] public OpenAiUsage? Usage { get; set; }
    [JsonPropertyName("error")] public JsonElement? Error { get; set; }
}

internal sealed class OpenAiChoice
{
    [JsonPropertyName("message")] public OpenAiContent? Message { get; set; }
    [JsonPropertyName("delta")] public OpenAiContent? Delta { get; set; }
    [JsonPropertyName("finish_reason")] public string? FinishReason { get; set; }
}

internal sealed class OpenAiContent
{
    [JsonPropertyName("content")] public string? Content { get; set; }
}

internal sealed class OpenAiUsage
{
    [JsonPropertyName("prompt_tokens")] public int? PromptTokens { get; set; }
    [JsonPropertyName("completion_tokens")] public int? CompletionTokens { get; set; }
}

internal sealed class ModelList
{
    [JsonPropertyName("data")] public List<ModelEntry>? Data { get; set; }
}

internal sealed class ModelEntry
{
    [JsonPropertyName("id")] public string? Id { get; set; }
}

internal sealed class AnthropicRequest
{
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("max_tokens")] public int MaxTokens { get; set; }
    [JsonPropertyName("temperature")] public double Temperature { get; set; }
    [JsonPropertyName("stop_sequences")] public List<string>? StopSequences { get; set; }
    [JsonPropertyName("system")] public string? System { get; set; }
    [JsonPropertyName("messages")] public List<WireMessage> Messages { get; set; } = [];
    [JsonPropertyName("stream")] public bool Stream { get; set; }
}

internal sealed class AnthropicResponse
{
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("content")] public List<AnthropicBlock>? Content { get; set; }
    [JsonPropertyName("usage")] public AnthropicUsage? Usage { get; set; }
    [JsonPropertyName("error")] public JsonElement? Error { get; set; }
}

internal sealed class AnthropicBlock
{
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("text")] public string? Text { get; set; }
}

internal sealed class AnthropicUsage
{
    [JsonPropertyName("input_tokens")] public int? InputTokens { get; set; }
    [JsonPropertyName("output_tokens")] public int? OutputTokens { get; set; }
}

/// <summary>One SSE event of the Messages API stream (message_start, content_block_delta, message_delta, message_stop, error, ping...).</summary>
internal sealed class AnthropicEvent
{
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("delta")] public AnthropicDelta? Delta { get; set; }
    [JsonPropertyName("error")] public JsonElement? Error { get; set; }
}

internal sealed class AnthropicDelta
{
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("text")] public string? Text { get; set; }
    [JsonPropertyName("stop_reason")] public string? StopReason { get; set; }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(OpenAiChatRequest))]
[JsonSerializable(typeof(OpenAiChatResponse))]
[JsonSerializable(typeof(ModelList))]
[JsonSerializable(typeof(AnthropicRequest))]
[JsonSerializable(typeof(AnthropicResponse))]
[JsonSerializable(typeof(AnthropicEvent))]
[JsonSerializable(typeof(List<WirePart>))]
internal sealed partial class BrainJsonContext : JsonSerializerContext;
