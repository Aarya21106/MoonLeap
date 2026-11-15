using System.ComponentModel;
using System.Runtime.CompilerServices;
using Daxon.Core.Nlu;

namespace Daxon.Settings.ViewModels;

/// <summary>One command in the guide. <see cref="IsOff"/> is true when its switch on the Commands page is off.</summary>
public sealed record GuideItem(string Title, string Description, string Group, IReadOnlyList<string> Examples, string AlsoSay, bool IsOff, bool ShowGroup, bool ShowDivider)
{
    public bool HasAlso => AlsoSay.Length > 0;
}

public sealed record GuideSection(string Title, IReadOnlyList<GuideItem> Items);

/// <summary>The searchable list of everything Daxon understands. Browsing groups it; typing ranks it.</summary>
public sealed class GuideViewModel : INotifyPropertyChanged
{
    public const string AllGroups = "All commands";

    public static readonly IReadOnlyList<string> GroupChoices = [AllGroups, .. CommandCatalog.Groups];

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
            Sections = hits.Count == 0 ? [] : [new GuideSection("Best matches", Items(hits, showGroup: true))];
            Summary = hits.Count == 0 ? "" : $"{hits.Count} {(hits.Count == 1 ? "match" : "matches")} for “{query}”";
        }
        else
        {
            Sections = hits.GroupBy(e => e.Group).OrderBy(g => CommandCatalog.Groups.ToList().IndexOf(g.Key))
                .Select(g => new GuideSection(g.Key, Items(g.ToList(), showGroup: false))).ToList();
            Summary = $"{hits.Count} things you can say";
        }
    }

    private IReadOnlyList<GuideItem> Items(IReadOnlyList<CatalogEntry> entries, bool showGroup) =>
        entries.Select((e, i) => new GuideItem(e.Title, e.Description, e.Group, e.Examples.Take(4).ToList(),
            e.Aliases.Count == 0 ? "" : "Also: " + string.Join(" · ", e.Aliases.Take(5)),
            !_isEnabled(e.Feature), showGroup, i > 0)).ToList();

    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
