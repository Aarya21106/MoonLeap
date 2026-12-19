using System.ComponentModel;
using System.Runtime.CompilerServices;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Settings.ViewModels;

/// <summary>One command in the guide: a single line that opens to show the description, every phrase, and how to try it. <see cref="IsOff"/> is true when its switch on the Commands page is off.</summary>
public sealed record GuideItem(string Title, string Description, string Group, IReadOnlyList<string> Examples, string AlsoSay, string TryIt, bool IsOff, bool ShowGroup, bool Expanded)
{
    public bool HasAlso => AlsoSay.Length > 0;
    /// <summary>The one phrase shown on the collapsed line.</summary>
    public string Preview => Examples.Count > 0 ? Examples[0] : "";
}

public sealed record GuideSection(string Title, string Glyph, IReadOnlyList<GuideItem> Items)
{
    public int Count => Items.Count;
}

/// <summary>An example phrase in a guide section, with the "try it" hint.</summary>
public sealed record GuideExampleItem(string Say, string TryIt);

/// <summary>A guide section in plain words. <see cref="Full"/> shows the whole text; otherwise a short card with "Read more".</summary>
public sealed record GuideTopicItem(string Id, string Title, string Glyph, string Summary, string Body, IReadOnlyList<GuideExampleItem> Examples, IReadOnlyList<string> Notes, bool Full)
{
    public bool HasExamples => Examples.Count > 0;
    public bool HasNotes => Notes.Count > 0;
    public bool IsCompact => !Full;
    /// <summary>The first two phrases, for the short card.</summary>
    public string Teaser => string.Join("   ·   ", Examples.Take(2).Select(e => e.Say));
    public bool HasTeaser => Examples.Count > 0;
}

/// <summary>
/// The guide: sections in plain words (<see cref="GuideTopics"/>) and the searchable list of everything MoonLeap understands
/// (<see cref="CommandCatalog"/>). The tabs pick a section; typing searches both.
/// </summary>
public sealed class GuideViewModel : INotifyPropertyChanged
{
    public const string AllGroups = "Everything";

    // Catalog groups not covered by a section get a tab of their own.
    private static readonly string[] ExtraGroups = CommandCatalog.Groups.Where(g => !GuideTopics.All.Any(t => t.Groups.Contains(g))).ToArray();

    /// <summary>The tabs: Everything, each guide section, then the remaining command groups.</summary>
    public static readonly IReadOnlyList<string> GroupChoices = [AllGroups, .. GuideTopics.All.Select(t => t.Id), .. ExtraGroups];

    /// <summary>Segoe Fluent Icons glyph per tab, shown in section headers.</summary>
    public static string GlyphFor(string tab) => tab switch
    {
        GuideTopics.Talk => "\uE720",
        GuideTopics.Dictate => "\uE765",
        GuideTopics.Apps => "\uE71D",
        GuideTopics.Browser => "\uE774",
        GuideTopics.Editing => "\uE70F",
        GuideTopics.Music => "\uE8D6",
        GuideTopics.Screen => "\uE7B3",
        GuideTopics.Agent => "\uE99A",
        GuideTopics.Brains => "\uEA80",
        GuideTopics.Privacy => "\uEA18",
        CommandCatalog.GroupWeb => "\uE8BD",
        CommandCatalog.GroupTools => "\uE90F",
        CommandCatalog.GroupPages => "\uE713",
        CommandCatalog.GroupSecurity => "\uEA18",
        _ => "\uE721",
    };

    /// <summary>The guide tab a command is listed under: a section that names it or its group, else its own group.</summary>
    public static string TabOf(CatalogEntry e) =>
        GuideTopics.All.FirstOrDefault(t => t.Titles.Contains(e.Title))?.Id
        ?? GuideTopics.All.FirstOrDefault(t => t.Groups.Contains(e.Group))?.Id
        ?? e.Group;

    /// <summary>How to try a command from this tab right now.</summary>
    public static string TryItFor(string tab) => tab switch
    {
        GuideTopics.Dictate => "Hold Ctrl+Win and say it, or click in a text box, hold Right Alt and just speak the words.",
        GuideTopics.Browser => "Open your browser, then hold Ctrl+Win, say it, let go.",
        GuideTopics.Editing => "Click in a document or text box, then hold Ctrl+Win and say it.",
        GuideTopics.Screen => "Hold Ctrl+Win and ask while the window is in front.",
        GuideTopics.Agent => "Hold Ctrl+Win and describe the task. Press Esc twice to stop it.",
        GuideTopics.Talk => "Answer out loud when MoonLeap asks, or press Y or N.",
        _ => "Hold Ctrl+Win, say it, let go.",
    };

    private static readonly CommandSearchIndex Index = new(CommandCatalog.All);
    private static readonly HashSet<string> StopWords = ["a", "an", "the", "to", "of", "and", "or", "i", "it", "my", "is", "in", "on", "for", "me", "do", "can", "you"];

    private readonly Func<CommandFeature, bool> _isEnabled;
    private string _query = "";
    private string _group = AllGroups;
    private IReadOnlyList<GuideSection> _sections = [];
    private IReadOnlyList<GuideTopicItem> _topics = [];
    private string _summary = "";

    public GuideViewModel(Func<CommandFeature, bool> isEnabled)
    {
        _isEnabled = isEnabled;
        Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Query { get => _query; set { if (_query != value) { _query = value ?? ""; Raise(); Refresh(); } } }
    public string GroupFilter { get => _group; set { if (_group != value) { _group = value ?? AllGroups; Raise(); Refresh(); } } }
    public IReadOnlyList<GuideSection> Sections { get => _sections; private set { _sections = value; Raise(); Raise(nameof(HasResults)); Raise(nameof(NoResults)); Raise(nameof(HasSections)); } }
    public IReadOnlyList<GuideTopicItem> Topics { get => _topics; private set { _topics = value; Raise(); Raise(nameof(HasTopics)); Raise(nameof(NoResults)); Raise(nameof(ShowTopicGrid)); Raise(nameof(ShowTopicFull)); } }
    public string Summary { get => _summary; private set { _summary = value; Raise(); } }
    public bool HasResults => _sections.Count > 0 || _topics.Count > 0;
    public bool NoResults => _sections.Count == 0 && _topics.Count == 0;
    public bool HasSections => _sections.Count > 0;
    public bool HasTopics => _topics.Count > 0;
    /// <summary>Short cards in a grid (Everything, or search results), or one section in full (a section's tab).</summary>
    public bool ShowTopicGrid => _topics.Count > 0 && !_topics[0].Full;
    public bool ShowTopicFull => _topics.Count > 0 && _topics[0].Full;
    public bool Searching => _query.Trim().Length > 0;

    /// <summary>Opens a section from a "Learn more" link or a "Read more" card: the search is cleared so the whole section shows.</summary>
    public void OpenTopic(string? tab)
    {
        _query = "";
        Raise(nameof(Query));
        _group = tab is not null && GroupChoices.Contains(tab) ? tab : AllGroups;
        Raise(nameof(GroupFilter));
        Refresh();
    }

    /// <summary>Recomputes the list, for a new query or tab, or after a switch on the Commands page changed.</summary>
    public void Refresh()
    {
        var query = _query.Trim();
        var tab = _group;
        IEnumerable<CatalogEntry> hits = Index.Search(query);
        if (tab != AllGroups) hits = hits.Where(e => TabOf(e) == tab);
        var list = hits.ToList();
        Raise(nameof(Searching));

        if (query.Length > 0)
        {
            Topics = MatchTopics(query).Where(t => tab == AllGroups || t.Id == tab).Select(t => Topic(t, full: false)).ToList();
            Sections = list.Count == 0 ? [] : [new GuideSection("Best matches", GlyphFor(""), Items(list, showGroup: true))];
            var count = list.Count + _topics.Count;
            Summary = count == 0 ? "" : $"{count} {(count == 1 ? "match" : "matches")} for “{query}”";
        }
        else if (tab == AllGroups)
        {
            Topics = GuideTopics.All.Select(t => Topic(t, full: false)).ToList();
            Sections = list.GroupBy(TabOf).OrderBy(g => IndexOf(g.Key))
                .Select(g => new GuideSection(g.Key, GlyphFor(g.Key), Items(g.ToList(), showGroup: false))).ToList();
            Summary = $"{list.Count} things you can say";
        }
        else
        {
            Topics = GuideTopics.Find(tab) is { } topic ? [Topic(topic, full: true)] : [];
            Sections = list.Count == 0 ? [] : [new GuideSection(_topics.Count > 0 ? "Everything you can say" : tab, GlyphFor(tab), Items(list, showGroup: false))];
            Summary = list.Count == 0 ? "" : $"{list.Count} things you can say";
        }
    }

    private static int IndexOf(string tab) => GroupChoices.ToList().IndexOf(tab) is var i and >= 0 ? i : int.MaxValue;

    private static GuideTopicItem Topic(GuideTopic t, bool full) =>
        new(t.Id, t.Title, GlyphFor(t.Id), t.Summary, t.Body, t.Examples.Select(e => new GuideExampleItem($"“{e.Say}”", e.TryIt)).ToList(), t.Notes, full);

    /// <summary>Sections whose text holds every word of the query (small words ignored).</summary>
    private static IEnumerable<GuideTopic> MatchTopics(string query)
    {
        var words = query.ToLowerInvariant().Split([' ', ',', '.', '?', '!', '“', '”', '"', '\''], StringSplitOptions.RemoveEmptyEntries);
        var meaningful = words.Where(w => !StopWords.Contains(w)).ToArray();
        if (meaningful.Length == 0) meaningful = words;
        return GuideTopics.All.Where(t =>
        {
            var text = string.Join(' ', [t.Title, t.Summary, t.Body, .. t.Notes, .. t.Examples.Select(e => e.Say)]).ToLowerInvariant();
            return meaningful.All(text.Contains);
        });
    }

    private IReadOnlyList<GuideItem> Items(IReadOnlyList<CatalogEntry> entries, bool showGroup) =>
        // While searching, the best match opens by itself; when browsing, every line starts closed so the list stays short.
        entries.Select((e, i) => new GuideItem(e.Title, e.Description, TabOf(e), e.Examples.Select(x => $"“{x}”").ToList(),
            string.Join(" · ", e.Aliases), TryItFor(TabOf(e)), !_isEnabled(e.Feature), showGroup, Expanded: showGroup && i == 0)).ToList();

    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
