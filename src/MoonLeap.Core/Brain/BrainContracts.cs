using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Brain;

/// <summary>Where a brain runs: on this PC (free, private, works offline) or with a cloud provider (the user's own key).</summary>
public enum BrainTier { Local, Cloud }

/// <summary>What a brain is asked to do; the router picks a cheaper or a stronger brain for it.</summary>
public enum BrainTask
{
    /// <summary>Turn a sentence the rules did not understand into one known command (a few tokens).</summary>
    Rewrite,
    /// <summary>A small yes/no or one-word decision.</summary>
    Decide,
    /// <summary>A free answer to a question ("--ask").</summary>
    Answer,
    /// <summary>Several steps on the screen (Phase 7).</summary>
    Agent,
}

/// <summary>One chat message. Role is "system", "user" or "assistant".</summary>
/// <param name="Images">Pictures sent with a user message (a screenshot for "what's on my screen"); only vision-capable models read them.</param>
public sealed record BrainMessage(string Role, string Content, IReadOnlyList<BrainImage>? Images = null);

/// <summary>An image for a vision model: PNG or JPEG bytes, already downscaled by the caller.</summary>
public sealed record BrainImage(string MediaType, byte[] Data)
{
    /// <summary>The most image bytes one request may carry (all images together). Clients refuse more; callers downscale first.</summary>
    public const int MaxBytes = 1_500_000;

    /// <summary>The picture types every vision API takes.</summary>
    public static bool IsSupportedType(string? mediaType) => mediaType is "image/jpeg" or "image/png" or "image/webp";
}

/// <param name="Think">Let a reasoning model think before it answers. Off for short replies: a local model such as Gemma would otherwise
/// spend the whole token budget thinking and reply with nothing.</param>
public sealed record BrainRequest(IReadOnlyList<BrainMessage> Messages, int MaxTokens = 256, double Temperature = 0, IReadOnlyList<string>? Stop = null, bool Think = false);

/// <summary>A finished reply, with what it cost.</summary>
public sealed record BrainReply(string Text, int InputTokens, int OutputTokens, TimeSpan Elapsed, BrainProvider Provider, string Model);

/// <summary>Why a brain call failed, in a form the router can act on (try the next brain, or stop).</summary>
public enum BrainFailure { NotConfigured, Unreachable, Unauthorized, RateLimited, BadResponse, Timeout, Refused }

public sealed class BrainException(BrainFailure failure, string message, Exception? inner = null) : Exception(MoonLeap.Core.Safety.LogScrubber.Scrub(message), inner)
{
    public BrainFailure Failure { get; } = failure;
}

/// <summary>A language model MoonLeap can ask. Implementations live in MoonLeap.Brain (HTTP clients).</summary>
public interface IBrain
{
    BrainProvider Provider { get; }
    string Model { get; }
    BrainTier Tier { get; }

    /// <summary>The whole reply. Throws <see cref="BrainException"/>; never returns partial text as if it were complete.</summary>
    Task<BrainReply> CompleteAsync(BrainRequest request, CancellationToken ct);

    /// <summary>The reply as it arrives, piece by piece (for line-by-line agent commands later).</summary>
    IAsyncEnumerable<string> StreamAsync(BrainRequest request, CancellationToken ct);
}
