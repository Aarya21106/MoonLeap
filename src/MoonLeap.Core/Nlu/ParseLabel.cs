namespace MoonLeap.Core.Nlu;

/// <summary>
/// What the parser makes of a transcript, written the way the labeled datasets write it (data/commands/*.jsonl): an intent name and its slots.
/// A suggestion for a human labeler, and the one place that maps parser results to dataset labels so the baseline test and the labeling tool agree.
/// </summary>
public static class ParseLabel
{
    public static (string Intent, Dictionary<string, object?> Slots) Of(string text)
    {
        switch (IntentParser.Parse(text))
        {
            case null: return ("none", []);
            case DesktopIntent d:
                return ("desktop", new()
                {
                    ["action"] = d.Action.ToString().ToLowerInvariant(), ["where"] = d.Target.Where.ToString().ToLowerInvariant(),
                    ["number"] = d.Target.Number, ["app"] = d.App,
                });
            case ShowDesktopIntent: return ("show_desktop", []);
            case FilesIntent f:
                return ("files", new()
                {
                    ["action"] = f.Action.ToString().ToLowerInvariant(), ["place"] = f.Place.Kind.ToString().ToLowerInvariant(), ["child"] = f.Place.Child,
                    ["tool"] = f.Action == FileAction.OpenIn ? (f.Tool == FileTool.App ? f.App : f.Tool.ToString().ToLowerInvariant()) : null,
                    ["name"] = f.Name, ["folder"] = f.Action == FileAction.Create ? f.Folder : null,
                });
            case SystemSettingsIntent s: return ("settings", new() { ["name"] = s.Target.Name, ["close"] = s.Close });
            case WebSearchIntent w: return ("web_search", new() { ["query"] = w.Query });
            case WhatsAppMessageIntent m: return ("whatsapp_message", new() { ["contact"] = m.Contact, ["body"] = m.Text });
            case WhatsAppCallIntent c: return ("whatsapp_call", new() { ["contact"] = c.Contact, ["video"] = c.Video });
            case WhatsAppGroupIntent g: return ("whatsapp_group", new() { ["group"] = g.Group, ["body"] = g.Text });
            case WhatsAppComposeIntent k: return ("whatsapp_compose", new() { ["contact"] = k.Contact });
            case WhatsAppSearchIntent q: return ("whatsapp_search", new() { ["query"] = q.Query });
            case WhatsAppChatIntent h: return ("whatsapp_chat", new() { ["contact"] = h.Contact });
            case WhatsAppLooseIntent l: return ("whatsapp_loose", new() { ["words"] = l.Words });
            case AppIntent a:
                var c2 = a.Command;
                bool window = ParsedCommand.IsWindowVerb(c2.Verb);
                var verb = c2.Verb switch { CommandVerb.ForceClose => "force close", CommandVerb.FullScreen => "fullscreen", var v => v.ToString().ToLowerInvariant() };
                var target = CommandParser.IsForegroundReference(c2.Target) ? null : c2.Target;
                return window
                    ? ("window", new() { ["verb"] = verb, ["target"] = target })
                    : ("app", new() { ["verb"] = verb, ["target"] = c2.Target, ["all"] = c2.All, ["then"] = c2.Then?.ToString().ToLowerInvariant() });
            default: return ("none", []);
        }
    }
}
