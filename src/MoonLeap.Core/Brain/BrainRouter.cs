using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Brain;

/// <summary>A brain that may be asked, and where it runs (from its real address, not from the settings slot it sits in).</summary>
public sealed record BrainCandidate(BrainProvider Provider, BrainTier Tier);

/// <summary>The brains to try, in order. Empty Candidates means no brain may be used; Reason says why (for the notch and the console).</summary>
public sealed record BrainRoute(IReadOnlyList<BrainCandidate> Candidates, string Reason);

/// <summary>
/// Picks which brains may be asked for a task. Pure: the host tells it what is set up and how many cloud tokens are used today.
/// Every candidate whose real tier is Cloud must pass all the cloud rules (Allow cloud, budget left, no privacy app in front),
/// whichever slot it was chosen for, so a "local" slot pointed at a cloud address can never skip them.
/// </summary>
public static class BrainRouter
{
    /// <param name="isConfigured">The host's knowledge that the provider can be called (local server reachable, key saved; for the
    /// built-in brain: the runtime and the chosen model are installed).</param>
    public static BrainRoute Route(BrainSettings settings, BrainTask task, string? foregroundApp, int cloudTokensUsedToday, Func<BrainProvider, bool> isConfigured)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(isConfigured);
        if (!settings.Enabled) return None("Brains are off");

        var cloudBlock = CloudBlock(settings, foregroundApp, cloudTokensUsedToday);
        switch (settings.Mode)
        {
            case BrainMode.LocalOnly:
            {
                var p = settings.LocalProvider;
                if (Check(settings, p, isConfigured, out var tier) is { } why) return None(why);
                if (tier != BrainTier.Local) return None($"Local only, but {Name(p)} is not on this PC");
                return One(p, tier, $"Local only: {Name(p)}");
            }
            case BrainMode.CloudOnly:
            {
                // "Use the cloud" never quietly becomes local: if the cloud brain cannot be used, no brain is used.
                var p = settings.CloudProvider;
                if (Check(settings, p, isConfigured, out var tier) is { } why)
                    return None(tier == BrainTier.Cloud && MissingKey(settings, p, isConfigured)
                        ? $"Cloud only is on, but no {Name(p)} key is saved — add a key in Settings > Brains or switch Mode to Auto."
                        : why);
                if (cloudBlock is not null) return None($"Cloud only, but {cloudBlock}");
                return One(p, tier, $"Cloud only: {Name(p)}");
            }
            case BrainMode.Auto:
                return Auto(settings, task, cloudBlock, isConfigured);
            default:
                return None("Unknown brain mode");
        }
    }

    private static BrainRoute Auto(BrainSettings settings, BrainTask task, string? cloudBlock, Func<BrainProvider, bool> isConfigured)
    {
        // Agent work needs the stronger brain first; everything else tries the free, private one first.
        BrainProvider[] order = task == BrainTask.Agent
            ? [settings.CloudProvider, settings.LocalProvider]
            : [settings.LocalProvider, settings.CloudProvider];

        var picked = new List<BrainCandidate>();
        var skipped = new List<string>();
        foreach (var p in order.Distinct())
        {
            if (Check(settings, p, isConfigured, out var tier) is { } why) { skipped.Add(why); continue; }
            if (tier == BrainTier.Cloud && cloudBlock is not null) { skipped.Add($"{Name(p)}: {cloudBlock}"); continue; }
            picked.Add(new BrainCandidate(p, tier));
        }

        if (picked.Count == 0) return None(skipped.Count > 0 ? "No brain can be used: " + string.Join("; ", skipped) : "No brain is set up");
        var reason = string.Join(", then ", picked.Select(c => $"{Name(c.Provider)} ({(c.Tier == BrainTier.Local ? "local" : "cloud")})"));
        if (skipped.Count > 0) reason += " (skipped " + string.Join("; ", skipped) + ")";
        return new BrainRoute(picked, reason);
    }

    /// <summary>Why the provider cannot be called at all (unsafe or missing address, not set up), or null; and its real tier.</summary>
    private static string? Check(BrainSettings settings, BrainProvider p, Func<BrainProvider, bool> isConfigured, out BrainTier tier)
    {
        tier = BrainTier.Cloud;
        if (!Enum.IsDefined(p)) return "Unknown brain provider";
        if (p == BrainProvider.BuiltIn)
        {
            // MoonLeap's own brain has no address to check: it runs on this PC once its model is installed.
            tier = BrainTier.Local;
            if (LocalBrainCatalog.Find(settings.BuiltInModel) is null) return $"{Name(p)} has no model chosen";
            return isConfigured(p) ? null : $"{Name(p)} has no model installed";
        }
        if (BrainCatalog.Resolve(settings, p) is not { } resolved)
            return p == BrainProvider.Custom && string.IsNullOrWhiteSpace(Configured(settings, p)) ? $"{Name(p)} has no address" : $"{Name(p)} has an address that is not safe";
        tier = BrainCatalog.TierOf(p, resolved.BaseUrl);
        if (!isConfigured(p)) return tier == BrainTier.Local ? $"{Name(p)} is not running or not set up" : $"{Name(p)} has no key saved";
        return null;
    }

    /// <summary>The provider has a usable cloud address but no key saved (the one thing the user can fix in Settings).</summary>
    private static bool MissingKey(BrainSettings settings, BrainProvider p, Func<BrainProvider, bool> isConfigured) =>
        p != BrainProvider.BuiltIn && Enum.IsDefined(p) && BrainCatalog.Resolve(settings, p) is { } resolved
        && BrainCatalog.TierOf(p, resolved.BaseUrl) == BrainTier.Cloud && !isConfigured(p);

    private static string? Configured(BrainSettings settings, BrainProvider p) =>
        (settings.Providers ?? []).LastOrDefault(s => s is not null && s.Provider == p)?.BaseUrl;

    /// <summary>Why no cloud brain may be used right now, or null if the cloud is allowed.</summary>
    private static string? CloudBlock(BrainSettings settings, string? foregroundApp, int cloudTokensUsedToday)
    {
        if (!settings.AllowCloud) return "the cloud is not allowed";
        if (IsPrivacyApp(settings.PrivacyApps, foregroundApp)) return "a private app is in front";
        if (cloudTokensUsedToday >= settings.DailyCloudTokens) return "today's cloud budget is used up";
        return null;
    }

    /// <summary>Whether <paramref name="foregroundApp"/> is one of the privacy apps (Settings > Brains): no cloud brain, no screenshot.</summary>
    public static bool IsPrivacyApp(IEnumerable<string>? privacyApps, string? foregroundApp)
    {
        var app = AppName(foregroundApp);
        if (app.Length == 0 || privacyApps is null) return false;
        return privacyApps.Any(a => AppName(a).Equals(app, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>"C:\Program Files\1Password\1Password.EXE" and " 1password " are both "1password".</summary>
    private static string AppName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var n = name.Trim();
        int slash = n.LastIndexOfAny(['\\', '/']);
        if (slash >= 0) n = n[(slash + 1)..];
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        return n.Trim();
    }

    private static string Name(BrainProvider p) => BrainCatalog.DisplayName(p);
    private static BrainRoute None(string reason) => new([], reason);
    private static BrainRoute One(BrainProvider p, BrainTier tier, string reason) => new([new BrainCandidate(p, tier)], reason);
}
