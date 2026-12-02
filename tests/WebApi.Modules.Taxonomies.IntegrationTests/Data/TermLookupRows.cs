using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Taxonomies.Core.SchemeAggregate;
using soft.square.net.WebApi.Modules.Taxonomies.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Taxonomies.Web.Lookups;

namespace soft.square.net.WebApi.Modules.Taxonomies.IntegrationTests.Data;

/// <summary>
/// The rows the <c>taxonomies.terms</c> and <c>taxonomies.term-tree</c> lookups read, on a real database: the shadow
/// scheme key is projected, the tenant filter holds, and the queries the host builds over them (a scheme filter, a
/// level of the tree, "has children") translate to SQL.
/// </summary>
public sealed class TermLookupRows : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);
    private readonly TaxonomiesDatabase _database = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private async Task SeedAsync()
    {
        await using (var acme = _database.For("acme"))
        {
            var sections = TaxonomyScheme.Create("sections", new SchemeValues("Sections"), "user-1", Now);
            sections.AddTerm(new TermValues("World", Code: "W"), null, Now);
            await new EfRepository<TaxonomyScheme>(acme).AddAsync(sections, Ct);
        }

        await using (var acme = _database.For("acme"))
        {
            var repository = new EfRepository<TaxonomyScheme>(acme);
            var sections = await acme.Schemes.Include(s => s.Terms).SingleAsync(s => s.Key == "sections", Ct);
            sections.AddTerm(new TermValues("Europe", ConceptId: 7, ConceptName: "Europe"), sections.Terms.Single().Id, Now);
            await repository.UpdateAsync(sections, Ct);

            var genres = TaxonomyScheme.Create("genres", new SchemeValues("Genres"), "user-1", Now);
            genres.AddTerm(new TermValues("Analysis"), null, Now);
            await repository.AddAsync(genres, Ct);
        }

        await using (var other = _database.For("other"))
        {
            var theirs = TaxonomyScheme.Create("sections", new SchemeValues("Their sections"), "user-9", Now);
            theirs.AddTerm(new TermValues("Not yours"), null, Now);
            await new EfRepository<TaxonomyScheme>(other).AddAsync(theirs, Ct);
        }
    }

    private static IServiceProvider Services(TaxonomiesDbContext context) =>
        new ServiceCollection().AddSingleton(context).BuildServiceProvider();

    [Fact]
    public async Task ListTheTenantsTermsWithTheirScheme()
    {
        await SeedAsync();
        await using var context = _database.For("acme");

        var rows = await TermLookupRow.Query(Services(context)).OrderBy(r => r.Name).ToListAsync(Ct);

        rows.Select(r => (r.Name, r.Scheme, r.SchemeName)).ShouldBe(
            [("Analysis", "genres", "Genres"), ("Europe", "sections", "Sections"), ("World", "sections", "Sections")]);
        rows.Single(r => r.Name == "Europe").ConceptId.ShouldBe(7);
        rows.Single(r => r.Name == "World").Code.ShouldBe("W");
    }

    [Fact]
    public async Task FilterByKeyAndWalkTheTree()
    {
        await SeedAsync();
        await using var context = _database.For("acme");
        var source = TermLookupRow.Query(Services(context));

        // A scheme filter and a level of the tree (parent == null: the top terms), with "has children" as a subquery,
        // as the host's lookup builds them.
        var roots = await source
            .Where(r => r.Scheme == "sections" && r.ParentId == null)
            .Select(r => new { r.Id, r.Name, HasChildren = source.Any(c => c.ParentId == r.Id) })
            .ToListAsync(Ct);

        roots.ShouldHaveSingleItem().Name.ShouldBe("World");
        roots[0].HasChildren.ShouldBeTrue();

        var children = await source.Where(r => r.ParentId == roots[0].Id).Select(r => r.Name).ToListAsync(Ct);
        children.ShouldBe(["Europe"]);
    }
}
