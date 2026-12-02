using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Lookups;
using soft.square.net.WebApi.Modules.Taxonomies.Core.SchemeAggregate;
using soft.square.net.WebApi.Modules.Taxonomies.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Taxonomies.Web.Lookups;

/// <summary>
/// The module's lookups, served by the host under <c>/api/taxonomies/lookups/{name}</c> from the tenant's database, for
/// other modules' pickers, filters and server-side checks (a DynamicFields Lookup property, a Content filter). All need
/// <c>taxonomies.read</c>, like the module's own term search.
/// <list type="bullet">
/// <item><c>taxonomies.schemes</c>: the tenant's schemes, key = the scheme key (<c>news-sections</c>), text = its name.</item>
/// <item><c>taxonomies.terms</c>: every term of every scheme, flat, for an autocomplete or a filtered picker: key = the
/// term id, text = its name, searched on the name, slug and code. Filter <c>Scheme</c> (eq or in, values from
/// <c>taxonomies.schemes</c>) keeps one scheme; columns give the scheme, slug, code, parent and linked concept.</item>
/// <item><c>taxonomies.term-tree</c>: the same terms as a tree (<c>ParentId</c>), for a cascade: without <c>?parent=</c>
/// it lists the top terms, with it the terms under one term; each item says whether it has children. Filter <c>Scheme</c>
/// keeps one scheme's tree. Ordered as in the scheme editor.</item>
/// </list>
/// The <c>Module.Taxonomies/pick-terms</c> dialog (<c>picker:term</c>) is the richer way to choose terms in a form; these
/// lookups are for the platform's generic lookup controls and for checks on the server.
/// </summary>
public sealed class TaxonomiesLookups : ILookupModule
{
    public const string Schemes = "schemes";
    public const string Terms = "terms";
    public const string TermTree = "term-tree";

    public void Register(ILookupBuilder lookups)
    {
        lookups.For<TaxonomyScheme>(Schemes)
            .Label("Taxonomy schemes", "The tenant's classification schemes (sections, genres, categories).")
            .Permission(TaxonomiesPermissions.Read)
            .Source(services => Db(services).Schemes.AsNoTracking())
            .Key(s => s.Key)
            .Text(s => s.Name)
            .SearchOn(nameof(TaxonomyScheme.Name), nameof(TaxonomyScheme.Key))
            .OrderBy(s => s.Name)
            .Columns(nameof(TaxonomyScheme.Language));

        lookups.For<TermLookupRow>(Terms)
            .Label("Terms", "Every term of the tenant's taxonomies; filter by scheme.")
            .Permission(TaxonomiesPermissions.Read)
            .Source(TermLookupRow.Query)
            .Key(t => t.Id)
            .Text(t => t.Name)
            .SearchOn(nameof(TermLookupRow.Name), nameof(TermLookupRow.Slug), nameof(TermLookupRow.Code))
            .FilterOn(nameof(TermLookupRow.Scheme), "Scheme", valueLookup: $"taxonomies.{Schemes}")
            .FilterOn(nameof(TermLookupRow.ConceptId), "Concept")
            .OrderBy(t => t.Name)
            .Columns(nameof(TermLookupRow.Scheme), nameof(TermLookupRow.SchemeName), nameof(TermLookupRow.Slug),
                nameof(TermLookupRow.Code), nameof(TermLookupRow.ParentId), nameof(TermLookupRow.ConceptId), nameof(TermLookupRow.ConceptName));

        lookups.For<TermLookupRow>(TermTree)
            .Label("Term tree", "The tenant's taxonomies as trees, a level at a time; filter by scheme.")
            .Permission(TaxonomiesPermissions.Read)
            .Source(TermLookupRow.Query)
            .Key(t => t.Id)
            .Text(t => t.Name)
            .SearchOn(nameof(TermLookupRow.Name), nameof(TermLookupRow.Slug), nameof(TermLookupRow.Code))
            .Hierarchy(nameof(TermLookupRow.ParentId))
            .FilterOn(nameof(TermLookupRow.Scheme), "Scheme", valueLookup: $"taxonomies.{Schemes}")
            .OrderBy(t => t.Position)
            .Columns(nameof(TermLookupRow.Scheme), nameof(TermLookupRow.Slug), nameof(TermLookupRow.Code), nameof(TermLookupRow.ConceptId));
    }

    internal static TaxonomiesDbContext Db(IServiceProvider services) => services.GetRequiredService<TaxonomiesDbContext>();
}

/// <summary>
/// One row of <c>taxonomies.terms</c> and <c>taxonomies.term-tree</c>: a term with its scheme's key and name. A
/// projection, because the term's scheme is a shadow foreign key (<c>SchemeId</c>) that a lookup cannot name.
/// </summary>
public sealed class TermLookupRow
{
    public int Id { get; set; }
    public int? ParentId { get; set; }
    public int Position { get; set; }
    public string Name { get; set; } = "";
    public string Slug { get; set; } = "";
    public string? Code { get; set; }
    public int? ConceptId { get; set; }
    public string? ConceptName { get; set; }

    /// <summary>The scheme's key (<c>news-sections</c>): what the <c>Scheme</c> filter compares.</summary>
    public string Scheme { get; set; } = "";

    public string SchemeName { get; set; } = "";

    public static IQueryable<TermLookupRow> Query(IServiceProvider services)
    {
        var db = TaxonomiesLookups.Db(services);
        var schemes = db.Schemes.AsNoTracking();
        return db.Set<Term>().AsNoTracking()
            .Join(schemes, t => EF.Property<int>(t, "SchemeId"), s => s.Id, (t, s) => new TermLookupRow
            {
                Id = t.Id,
                ParentId = t.ParentId,
                Position = t.Position,
                Name = t.Name,
                Slug = t.Slug,
                Code = t.Code,
                ConceptId = t.ConceptId,
                ConceptName = t.ConceptName,
                Scheme = s.Key,
                SchemeName = s.Name
            });
    }
}
