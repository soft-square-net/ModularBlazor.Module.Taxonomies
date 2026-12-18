using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.Module.Taxonomies.Dialogs;

namespace soft.square.net.Module.Taxonomies.Tests;

/// <summary>
/// The "Module.Taxonomies/pick-terms" dialog: the tree of a vocabulary, what it answers with, search and the keyboard,
/// left to right and right to left.
/// </summary>
public sealed class PickTermsDialogTests : BunitContext
{
    /// <summary>The API: two schemes; sections is World (1) › Egypt (2), Sport (3).</summary>
    private sealed class Api : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery;
            Asked.Add(path);
            var json = path switch
            {
                "/api/taxonomies/schemes" => """
                    [{ "key": "sections", "name": "Sections", "language": "en", "termCount": 3 },
                     { "key": "topics", "name": "Topics", "language": "en", "termCount": 1 }]
                    """,
                "/api/taxonomies/schemes/sections" => """
                    { "key": "sections", "name": "Sections", "language": "en", "terms": [
                      { "id": 1, "name": "World", "path": "World", "childCount": 1 },
                      { "id": 2, "parentId": 1, "name": "Egypt", "path": "World / Egypt", "conceptId": 7, "conceptName": "Egypt (place)" },
                      { "id": 3, "name": "Sport", "path": "Sport" } ] }
                    """,
                "/api/taxonomies/schemes/topics" => """
                    { "key": "topics", "name": "Topics", "language": "en", "terms": [{ "id": 4, "name": "Economy", "path": "Economy" }] }
                    """,
                _ when path.StartsWith("/api/taxonomies/terms/lookup", StringComparison.Ordinal) => """
                    [{ "id": 2, "schemeKey": "sections", "schemeName": "Sections", "name": "Egypt", "path": "World / Egypt", "conceptId": 7, "language": "en" }]
                    """,
                _ when path.StartsWith("/api/taxonomies/terms?search=egy", StringComparison.Ordinal) => """
                    [{ "id": 2, "schemeKey": "sections", "name": "Egypt", "path": "World / Egypt" }]
                    """,
                _ when path.StartsWith("/api/taxonomies/terms?", StringComparison.Ordinal) => "[]",
                _ => null
            };
            return Task.FromResult(json is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    private sealed class Reference(object parameters) : IDialogReference
    {
        public JsonElement? Result { get; private set; }
        public bool Closed { get; private set; }

        public string Id => PickTermsDialog.PickTerms;
        public JsonElement? Parameters { get; } = JsonSerializer.SerializeToElement(parameters, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        public T? GetParameters<T>() => Parameters is { } p ? p.Deserialize<T>(new JsonSerializerOptions(JsonSerializerDefaults.Web)) : default;

        public void Close(object? data = null)
        {
            Closed = true;
            Result = JsonSerializer.SerializeToElement(data, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }

        public void Cancel() => Closed = true;
    }

    private readonly Api _api = new();

    public PickTermsDialogTests()
    {
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(_api, disposeHandler: false) { BaseAddress = new Uri("http://gateway/") });
        Services.AddLocalization();
        Services.AddSingleton(clients);
        Services.AddScoped<MudTailRuntime>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private (IRenderedComponent<PickTermsDialog> Cut, Reference Dialog) Open(object parameters)
    {
        var dialog = new Reference(parameters);
        var cut = Render<PickTermsDialog>(p => p.AddCascadingValue<IDialogReference>(dialog));
        cut.WaitForElement("[role=treeitem]");
        return (cut, dialog);
    }

    /// <summary>Each row as its level and its name.</summary>
    private static string[] Rows(IRenderedComponent<PickTermsDialog> cut) =>
        [.. cut.FindAll("[role=treeitem]").Select(li => $"{li.GetAttribute("aria-level")}:{li.QuerySelector("[dir=auto]")!.TextContent}")];

    private static string[] Ids(Reference dialog) =>
        [.. dialog.Result!.Value.GetProperty("ids").EnumerateArray().Select(e => e.GetString()!)];

    [Fact]
    public void One_vocabulary_shows_as_a_tree_and_a_click_chooses()
    {
        var (cut, dialog) = Open(new { scheme = "sections" });

        Rows(cut).ShouldBe(["1:World", "2:Egypt", "1:Sport"]); // small: open; only the vocabulary asked for
        cut.FindAll("select").ShouldBeEmpty();
        _api.Asked.ShouldNotContain("/api/taxonomies/schemes/topics");
        cut.Find("[role=tree]").GetAttribute("aria-multiselectable").ShouldBe("false");

        cut.FindAll("[role=treeitem]")[1].Click();

        dialog.Closed.ShouldBeTrue();
        Ids(dialog).ShouldBe(["2"]);
        var item = dialog.Result!.Value.GetProperty("items")[0];
        (item.GetProperty("text").GetString(), item.GetProperty("detail").GetString()).ShouldBe(("Egypt", "World / Egypt"));
        var term = dialog.Result!.Value.GetProperty("terms")[0];
        (term.GetProperty("scheme").GetString(), term.GetProperty("conceptId").GetString()).ShouldBe(("sections", "7"));
    }

    [Fact]
    public void Several_terms_are_checked_and_chosen_together()
    {
        var (cut, dialog) = Open(new { multiple = true, selected = new[] { "2" } });

        Rows(cut).ShouldBe(["1:Sections", "2:World", "3:Egypt", "2:Sport", "1:Topics", "2:Economy"]);
        cut.FindAll(".tx-chip bdi").Select(c => c.TextContent).ShouldBe(["Egypt"]);
        cut.FindAll("[role=treeitem][aria-selected=true]").ShouldHaveSingleItem().TextContent.ShouldContain("Egypt");

        cut.FindAll("[role=treeitem]").Single(li => li.TextContent.Contains("Sport")).Click();
        dialog.Closed.ShouldBeFalse();
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Choose (2)").Click();

        Ids(dialog).ShouldBe(["2", "3"]);
    }

    [Fact]
    public void Twisties_close_and_open_without_choosing()
    {
        var (cut, dialog) = Open(new { scheme = "sections" });

        cut.FindAll(".tx-twisty")[0].Click();
        Rows(cut).ShouldBe(["1:World", "1:Sport"]);
        cut.Find("[role=treeitem]").GetAttribute("aria-expanded").ShouldBe("false");
        dialog.Closed.ShouldBeFalse();

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Expand all").Click();
        Rows(cut).ShouldBe(["1:World", "2:Egypt", "1:Sport"]);
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Collapse all").Click();
        Rows(cut).ShouldBe(["1:World", "1:Sport"]);
    }

    [Fact]
    public void A_search_shows_the_matches_under_their_broader_terms()
    {
        var (cut, _) = Open(new { });

        cut.Find("input[type=search]").Input("egy");

        cut.WaitForAssertion(() => Rows(cut).ShouldBe(["1:Sections", "2:World", "3:Egypt"]));
        _api.Asked.ShouldContain("/api/taxonomies/terms?search=egy&limit=100");

        cut.Find("input[type=search]").Input("zzz");
        cut.WaitForAssertion(() => cut.FindAll("[role=treeitem]").ShouldBeEmpty());
        cut.Markup.ShouldContain("No term matches");
    }

    [Fact]
    public void The_keyboard_moves_in_the_tree_and_chooses()
    {
        var (cut, dialog) = Open(new { scheme = "sections" });
        var tree = () => cut.Find("[role=tree]");
        string Active() => cut.Find($"#{tree().GetAttribute("aria-activedescendant")}").QuerySelector("[dir=auto]")!.TextContent;

        Active().ShouldBe("World");
        tree().KeyDown("ArrowDown");
        Active().ShouldBe("Egypt");
        tree().KeyDown("Enter");

        Ids(dialog).ShouldBe(["2"]);
    }

    [Fact]
    public void In_Arabic_the_arrows_are_mirrored()
    {
        var culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        try
        {
            var (cut, _) = Open(new { scheme = "sections" });
            var tree = () => cut.Find("[role=tree]");

            tree().KeyDown("ArrowRight"); // closes the open "World"
            Rows(cut).ShouldBe(["1:World", "1:Sport"]);
            cut.Find(".tx-twisty").TextContent.Trim().ShouldBe("◂");
            tree().KeyDown("ArrowLeft"); // opens it again
            Rows(cut).ShouldBe(["1:World", "2:Egypt", "1:Sport"]);
        }
        finally
        {
            CultureInfo.CurrentUICulture = culture;
        }
    }

    [Fact]
    public void A_vocabulary_that_is_gone_is_said_so()
    {
        var dialog = new Reference(new { scheme = "old" });

        var cut = Render<PickTermsDialog>(p => p.AddCascadingValue<IDialogReference>(dialog));

        cut.WaitForAssertion(() => cut.Markup.ShouldContain("There is no scheme"));
        cut.FindAll("[role=tree]").ShouldBeEmpty();
    }
}
