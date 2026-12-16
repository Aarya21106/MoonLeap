using System.ComponentModel;
using System.Runtime.CompilerServices;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Settings.ViewModels;

/// <summary>One command in the guide: a single line that opens to show the description and every phrase. <see cref="IsOff"/> is true when its switch on the Commands page is off.</summary>
public sealed record GuideItem(string Title, string Description, string Group, IReadOnlyList<string> Examples, string AlsoSay, bool IsOff, bool ShowGroup, bool Expanded)
{
    public bool HasAlso => AlsoSay.Length > 0;
    /// <summary>The one phrase shown on the collapsed line.</summary>
    public string Preview => Examples.Count > 0 ? Examples[0] : "";
}

public sealed record GuideSection(string Title, string Glyph, IReadOnlyList<GuideItem> Items)
{
    public int Count => Items.Count;
}

/// <summary>The searchable list of everything MoonLeap understands. Browsing groups it; typing ranks it.</summary>
public sealed class GuideViewModel : INotifyPropertyChanged
{
    public const string AllGroups = "All commands";

    public static readonly IReadOnlyList<string> GroupChoices = [AllGroups, .. CommandCatalog.Groups];

    // Segoe Fluent Icons glyph per group, shown in the section header.
    private static string GlyphFor(string group) => group switch
    {
        CommandCatalog.GroupApps => "\uE71D",
        CommandCatalog.GroupWindows => "\uE7C4",
        CommandCatalog.GroupWeb => "\uE774",
        CommandCatalog.GroupTools => "\uE90F",
        CommandCatalog.GroupPages => "\uE713",
        CommandCatalog.GroupSecurity => "\uEA18",
        CommandCatalog.GroupAnswers => "\uE8BD",
        _ => "\uE721",
    };

    private static readonly CommandSearchIndex Index = new(CommandCatalog.All);

    private readonly Func<CommandFeature, bool> _isEnabled;
    private string _query = "";
    private string _group = AllGroups;
    private IReadOnlyList<GuideSection> _sections = [];
    private string _summary = "";

    public GuideViewModel(Func<CommandFeature, bool> isEnabled)
    {
        _isEnabled = isEnabled;
        Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Query { get => _query; set { if (_query != value) { _query = value ?? ""; Raise(); Refresh(); } } }
    public string GroupFilter { get => _group; set { if (_group != value) { _group = value ?? AllGroups; Raise(); Refresh(); } } }
    public IReadOnlyList<GuideSection> Sections { get => _sections; private set { _sections = value; Raise(); Raise(nameof(HasResults)); Raise(nameof(NoResults)); } }
    public string Summary { get => _summary; private set { _summary = value; Raise(); } }
    public bool HasResults => _sections.Count > 0;
    public bool NoResults => _sections.Count == 0;
    public bool Searching => _query.Trim().Length > 0;

    /// <summary>Recomputes the list, for a new query or after a switch on the Commands page changed.</summary>
    public void Refresh()
    {
        var query = _query.Trim();
        var group = _group == AllGroups ? null : _group;
        var hits = Index.Search(query, group);
        Raise(nameof(Searching));

        if (query.Length > 0)
        {
            Sections = hits.Count == 0 ? [] : [new GuideSection("Best matches", GlyphFor(""), Items(hits, showGroup: true))];
            Summary = hits.Count == 0 ? "" : $"{hits.Count} {(hits.Count == 1 ? "match" : "matches")} for “{query}”";
        }
        else
        {
            Sections = hits.GroupBy(e => e.Group).OrderBy(g => CommandCatalog.Groups.ToList().IndexOf(g.Key))
                .Select(g => new GuideSection(g.Key, GlyphFor(g.Key), Items(g.ToList(), showGroup: false))).ToList();
            Summary = $"{hits.Count} things you can say";
        }
    }

    private IReadOnlyList<GuideItem> Items(IReadOnlyList<CatalogEntry> entries, bool showGroup) =>
        // While searching, the best match opens by itself; when browsing, every line starts closed so the list stays short.
        entries.Select((e, i) => new GuideItem(e.Title, e.Description, e.Group, e.Examples.Select(x => $"“{x}”").ToList(),
            string.Join(" · ", e.Aliases), !_isEnabled(e.Feature), showGroup, Expanded: showGroup && i == 0)).ToList();

    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
