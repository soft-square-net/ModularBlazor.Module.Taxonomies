using soft.square.net.WebApi.Modules.Taxonomies.Client;

namespace soft.square.net.Module.Taxonomies.Dialogs;

/// <summary>
/// The tree the term picker shows, apart from the screen (so it is tested without a browser): each term under its broader
/// term in the scheme's order, and each scheme a group of its own when there is more than one. Only the narrower terms of
/// open rows show. While searching, only the matches and the terms above them show, open unless closed.
/// </summary>
public sealed class TermTree
{
    /// <summary>A row: a scheme's group (<see cref="Term"/> null) or a term, with what a tree item says about itself.</summary>
    public sealed record Row(string Key, string SchemeKey, TermDto? Term, string Text, int Level, bool HasChildren, bool Open,
        int Position, int SetSize, int ChosenInside);

    private sealed class Scheme(string key, string name, int count)
    {
        public string Key { get; } = key;
        public string Name { get; } = name;
        public int Count { get; set; } = count;
        public IReadOnlyList<TermDto>? Terms { get; set; }
        public ILookup<int, TermDto> Narrower { get; set; } = Enumerable.Empty<TermDto>().ToLookup(t => 0);
        public Dictionary<int, TermDto> ById { get; set; } = [];
    }

    private readonly List<Scheme> _schemes;
    private readonly HashSet<string> _open = new(StringComparer.Ordinal);
    private readonly HashSet<string> _closed = new(StringComparer.Ordinal); // while searching
    private HashSet<int>? _matches;

    public TermTree(IEnumerable<SchemeSummaryDto> schemes) =>
        _schemes = [.. schemes.Select(s => new Scheme(s.Key, s.Name, s.TermCount))];

    /// <summary>Shows one scheme only (null: all).</summary>
    public string? Only { get; set; }

    public bool Searching => _matches is not null;

    private IEnumerable<Scheme> Shown => _schemes.Where(s => Only is null || s.Key == Only);

    public static string SchemeRow(string scheme) => $"s:{scheme}";
    public static string TermRow(int id) => $"t:{id}";

    public bool IsLoaded(string scheme) => _schemes.Any(s => s.Key == scheme && s.Terms is not null);

    /// <summary>Schemes whose group is open (or shown without one) but whose terms were not read yet.</summary>
    public IReadOnlyList<string> Wanted()
    {
        var shown = Shown.ToList();
        return [.. shown.Where(s => s.Terms is null && s.Count > 0 && (shown.Count == 1 || IsOpen(SchemeRow(s.Key)))).Select(s => s.Key)];
    }

    /// <summary>The scheme's terms, in tree order.</summary>
    public void Load(string scheme, IEnumerable<TermDto> terms)
    {
        if (_schemes.FirstOrDefault(s => s.Key == scheme) is not { } group) return;
        var list = terms.ToList();
        group.Terms = list;
        group.Count = list.Count;
        group.ById = list.ToDictionary(t => t.Id);
        // A term whose broader term is not there counts as a top term rather than vanishing.
        group.Narrower = list.ToLookup(t => t.ParentId is { } parent && group.ById.ContainsKey(parent) ? parent : 0);
    }

    /// <summary>Searching shows <paramref name="matches"/> and what is above them; null: browsing again.</summary>
    public void Search(IEnumerable<int>? matches)
    {
        _matches = matches is null ? null : [.. matches];
        _closed.Clear();
    }

    public bool IsOpen(string row) => _matches is null ? _open.Contains(row) : !_closed.Contains(row);

    public void Set(string row, bool open)
    {
        if (_matches is null)
        {
            if (open) _open.Add(row);
            else _open.Remove(row);
        }
        else if (open) _closed.Remove(row);
        else _closed.Add(row);
    }

    public void Toggle(string row) => Set(row, !IsOpen(row));

    /// <summary>Opens every group and term that is read (the schemes not read yet open once they are).</summary>
    public void ExpandAll()
    {
        foreach (var s in Shown)
        {
            Set(SchemeRow(s.Key), true);
            foreach (var parent in s.Narrower.Where(g => g.Key != 0)) Set(TermRow(parent.Key), true);
        }
    }

    public void CollapseAll()
    {
        foreach (var s in Shown)
        {
            Set(SchemeRow(s.Key), false);
            foreach (var parent in s.Narrower.Where(g => g.Key != 0)) Set(TermRow(parent.Key), false);
        }
    }

    /// <summary>Opens everything when the trees read are small enough to take in at once.</summary>
    public void ExpandIfSmall(int most)
    {
        if (Shown.Sum(s => s.Count) <= most) ExpandAll();
    }

    /// <summary>Opens the groups and broader terms above a term, so it shows.</summary>
    public void Reveal(int id)
    {
        foreach (var s in _schemes)
        {
            if (!s.ById.TryGetValue(id, out var term)) continue;
            Set(SchemeRow(s.Key), true);
            for (var seen = 0; term.ParentId is { } parent && s.ById.TryGetValue(parent, out term) && seen++ < s.ById.Count;)
                Set(TermRow(parent), true);
            return;
        }
    }

    /// <summary>The rows that show now; <paramref name="chosen"/> are counted on the closed rows that hold them.</summary>
    public IReadOnlyList<Row> Rows(IReadOnlySet<int> chosen)
    {
        var rows = new List<Row>();
        var shown = Shown.ToList();
        var grouped = shown.Count > 1;
        if (!grouped)
        {
            if (shown is [var only]) Walk(rows, only, only.Narrower[0], 1, Visible(only), chosen);
            return rows;
        }

        var groups = shown.Select(s => (Scheme: s, Visible: Visible(s))).Where(g => g.Visible is not { Count: 0 }).ToList();
        for (var i = 0; i < groups.Count; i++)
        {
            var (scheme, visible) = groups[i];
            var key = SchemeRow(scheme.Key);
            var hasTerms = scheme.Count > 0;
            var open = hasTerms && IsOpen(key);
            var inside = open || scheme.Terms is null ? 0 : chosen.Count(scheme.ById.ContainsKey);
            rows.Add(new Row(key, scheme.Key, null, scheme.Name, 1, hasTerms, open, i + 1, groups.Count, inside));
            if (open) Walk(rows, scheme, scheme.Narrower[0], 2, visible, chosen);
        }
        return rows;
    }

    /// <summary>While searching, the ids that show in a scheme: the matches and everything above them (null: all).</summary>
    private HashSet<int>? Visible(Scheme s)
    {
        if (_matches is null) return null;
        var visible = new HashSet<int>();
        foreach (var id in _matches)
        {
            if (!s.ById.TryGetValue(id, out var term)) continue;
            visible.Add(id);
            while (term.ParentId is { } parent && s.ById.TryGetValue(parent, out term) && visible.Add(parent)) { }
        }
        return visible;
    }

    private void Walk(List<Row> rows, Scheme s, IEnumerable<TermDto> siblings, int level, HashSet<int>? visible, IReadOnlySet<int> chosen)
    {
        var shown = visible is null ? siblings.ToList() : siblings.Where(t => visible.Contains(t.Id)).ToList();
        for (var i = 0; i < shown.Count; i++)
        {
            var term = shown[i];
            var narrower = s.Narrower[term.Id];
            var hasChildren = visible is null ? narrower.Any() : narrower.Any(c => visible.Contains(c.Id));
            var key = TermRow(term.Id);
            var open = hasChildren && IsOpen(key);
            rows.Add(new Row(key, s.Key, term, term.Name, level, hasChildren, open, i + 1, shown.Count,
                hasChildren && !open ? Inside(s, term.Id, chosen) : 0));
            if (open && level < 32) Walk(rows, s, narrower, level + 1, visible, chosen);
        }
    }

    /// <summary>How many chosen terms are under a term.</summary>
    private static int Inside(Scheme s, int id, IReadOnlySet<int> chosen)
    {
        var count = 0;
        foreach (var picked in chosen)
        {
            if (!s.ById.TryGetValue(picked, out var term)) continue;
            for (var seen = 0; term.ParentId is { } parent && seen++ < s.ById.Count; )
            {
                if (parent == id) { count++; break; }
                if (!s.ById.TryGetValue(parent, out term)) break;
            }
        }
        return count;
    }

    /// <summary>
    /// What a key does on the row that has the focus, as the ARIA tree pattern has it: Up, Down, Home and End move; the
    /// arrow toward the narrower terms opens the row (then goes to its first narrower term), the other one closes it
    /// (then goes to the broader term); Enter and Space act on the row (<c>Act</c>). In right-to-left the two arrows swap.
    /// </summary>
    public (string? Row, bool Act) KeyPress(IReadOnlyList<Row> rows, string? active, string key, bool rightToLeft)
    {
        if (rows.Count == 0) return (null, false);
        var at = 0;
        while (at < rows.Count && rows[at].Key != active) at++;
        if (at == rows.Count) return (rows[0].Key, false);

        var row = rows[at];
        switch (key)
        {
            case "ArrowDown": return (rows[Math.Min(at + 1, rows.Count - 1)].Key, false);
            case "ArrowUp": return (rows[Math.Max(at - 1, 0)].Key, false);
            case "Home": return (rows[0].Key, false);
            case "End": return (rows[^1].Key, false);
            case "Enter" or " ": return (row.Key, true);
        }
        if (key == (rightToLeft ? "ArrowLeft" : "ArrowRight") && row.HasChildren)
        {
            if (row.Open) return (rows[Math.Min(at + 1, rows.Count - 1)].Key, false);
            Set(row.Key, true);
        }
        else if (key == (rightToLeft ? "ArrowRight" : "ArrowLeft"))
        {
            if (row.Open) Set(row.Key, false);
            else
                for (var above = at - 1; above >= 0; above--)
                    if (rows[above].Level < row.Level) return (rows[above].Key, false);
        }
        return (row.Key, false);
    }
}
