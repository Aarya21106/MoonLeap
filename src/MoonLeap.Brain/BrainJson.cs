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

internal sealed class WireMessage
{
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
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
internal sealed partial class BrainJsonContext : JsonSerializerContext;
