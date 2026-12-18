using soft.square.net.Module.Taxonomies.Dialogs;
using soft.square.net.WebApi.Modules.Taxonomies.Client;

namespace soft.square.net.Module.Taxonomies.Tests;

/// <summary>The term picker's tree: rows under open terms, scheme groups, search, chosen counts and the keyboard.</summary>
public sealed class TermTreeTests
{
    private static readonly IReadOnlySet<int> None = new HashSet<int>();

    private static SchemeSummaryDto Scheme(string key, int terms) => new() { Key = key, Name = char.ToUpper(key[0]) + key[1..], TermCount = terms };

    private static TermDto Term(int id, string name, int? parent = null) => new() { Id = id, Name = name, ParentId = parent, Path = name };

    // World (1) › Africa (2) › Egypt (3); World › Asia (4); Sport (5).
    private static readonly TermDto[] Sections =
        [Term(1, "World"), Term(2, "Africa", 1), Term(3, "Egypt", 2), Term(4, "Asia", 1), Term(5, "Sport")];

    private static readonly TermDto[] Topics = [Term(10, "Politics"), Term(11, "Elections", 10)];

    private static TermTree One()
    {
        var tree = new TermTree([Scheme("sections", 5)]);
        tree.Load("sections", Sections);
        return tree;
    }

    private static string Show(IReadOnlyList<TermTree.Row> rows) =>
        string.Join(" ", rows.Select(r => new string('.', r.Level - 1) + r.Text + (r.HasChildren ? r.Open ? "-" : "+" : "")));

    [Fact]
    public void Narrower_terms_show_only_while_their_term_is_open()
    {
        var tree = One();

        Show(tree.Rows(None)).ShouldBe("World+ Sport");
        tree.Toggle(TermTree.TermRow(1));
        Show(tree.Rows(None)).ShouldBe("World- .Africa+ .Asia Sport");
        var africa = tree.Rows(None)[1];
        (africa.Level, africa.Position, africa.SetSize).ShouldBe((2, 1, 2));
        tree.ExpandAll();
        Show(tree.Rows(None)).ShouldBe("World- .Africa- ..Egypt .Asia Sport");
        tree.CollapseAll();
        Show(tree.Rows(None)).ShouldBe("World+ Sport");
    }

    [Fact]
    public void Several_schemes_are_groups_read_when_opened()
    {
        var tree = new TermTree([Scheme("sections", 5), Scheme("topics", 2), Scheme("empty", 0)]);

        Show(tree.Rows(None)).ShouldBe("Sections+ Topics+ Empty");
        tree.Wanted().ShouldBeEmpty();
        tree.Toggle(TermTree.SchemeRow("topics"));
        tree.Wanted().ShouldBe(["topics"]);
        tree.Load("topics", Topics);
        Show(tree.Rows(None)).ShouldBe("Sections+ Topics- .Politics+ Empty");

        tree.Only = "sections";
        tree.Wanted().ShouldBe(["sections"]); // one scheme shows without its group
        tree.Load("sections", Sections);
        Show(tree.Rows(None)).ShouldBe("World+ Sport");
    }

    [Fact]
    public void A_search_shows_the_matches_under_their_broader_terms_and_closes_on_demand()
    {
        var tree = new TermTree([Scheme("sections", 5), Scheme("topics", 2)]);
        tree.Load("sections", Sections);
        tree.Load("topics", Topics);

        tree.Search([3]);
        Show(tree.Rows(None)).ShouldBe("Sections- .World- ..Africa- ...Egypt");
        tree.Toggle(TermTree.TermRow(2));
        Show(tree.Rows(None)).ShouldBe("Sections- .World- ..Africa+");

        tree.Search(null); // browsing again, as it was before searching
        Show(tree.Rows(None)).ShouldBe("Sections+ Topics+");
        tree.Search([3]);
        Show(tree.Rows(None)).ShouldBe("Sections- .World- ..Africa- ...Egypt");
    }

    [Fact]
    public void Closed_rows_count_the_chosen_terms_under_them()
    {
        var tree = new TermTree([Scheme("sections", 5), Scheme("topics", 2)]);
        tree.Load("sections", Sections);
        var chosen = new HashSet<int> { 3, 4, 11 };

        tree.Rows(chosen).Select(r => (r.Text, r.ChosenInside)).ShouldBe([("Sections", 2), ("Topics", 0)]); // topics not read yet
        tree.Toggle(TermTree.SchemeRow("sections"));
        tree.Rows(chosen).Single(r => r.Text == "World").ChosenInside.ShouldBe(2);
        tree.Toggle(TermTree.TermRow(1));
        tree.Rows(chosen).Single(r => r.Text == "Africa").ChosenInside.ShouldBe(1);
        tree.Rows(chosen).Single(r => r.Text == "World").ChosenInside.ShouldBe(0);
    }

    [Fact]
    public void Chosen_terms_are_revealed_and_small_trees_start_open()
    {
        var tree = One();
        tree.ExpandIfSmall(4);
        Show(tree.Rows(None)).ShouldBe("World+ Sport");
        tree.Reveal(3);
        Show(tree.Rows(None)).ShouldBe("World- .Africa- ..Egypt .Asia Sport");

        var small = One();
        small.ExpandIfSmall(5);
        Show(small.Rows(None)).ShouldBe("World- .Africa- ..Egypt .Asia Sport");
    }

    [Theory]
    [InlineData(false, "ArrowRight", "ArrowLeft")]
    [InlineData(true, "ArrowLeft", "ArrowRight")]
    public void The_arrows_open_close_and_move_as_a_tree_does(bool rightToLeft, string into, string outOf)
    {
        var tree = One();
        string? active = null;
        void Press(string key) => active = tree.KeyPress(tree.Rows(None), active, key, rightToLeft).Row;
        string On() => tree.Rows(None).Single(r => r.Key == active).Text;

        Press("ArrowDown");
        On().ShouldBe("World"); // the first press takes the first row
        Press(into);
        On().ShouldBe("World");
        Show(tree.Rows(None)).ShouldBe("World- .Africa+ .Asia Sport");
        Press(into);
        On().ShouldBe("Africa");
        Press("ArrowDown");
        On().ShouldBe("Asia");
        Press(outOf);
        On().ShouldBe("World"); // a leaf goes to its broader term
        Press("End");
        On().ShouldBe("Sport");
        Press("Home");
        On().ShouldBe("World");
        Press(outOf);
        Show(tree.Rows(None)).ShouldBe("World+ Sport");
        tree.KeyPress(tree.Rows(None), active, "Enter", rightToLeft).ShouldBe((active, true));
        tree.KeyPress(tree.Rows(None), active, " ", rightToLeft).Act.ShouldBeTrue();
        tree.KeyPress([], active, "ArrowDown", rightToLeft).Row.ShouldBeNull();
    }
}
