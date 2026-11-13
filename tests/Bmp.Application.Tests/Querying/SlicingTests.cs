using Bmp.Application.Querying;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Tests.Querying;

/// <summary>B-19: a list is cut in SQL (a count and one page), the order is total so pages never overlap, and the paging survives shaping the rows.</summary>
public sealed class SlicingTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private ProbeContext _db = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new ProbeContext(new DbContextOptionsBuilder<ProbeContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        // Seven rows, five of them created at the very same moment: an order on the date alone cannot tell them apart.
        var moment = new DateTime(2026, 11, 13, 8, 0, 0, DateTimeKind.Utc);
        for (var i = 1; i <= 7; i++)
        {
            _db.Things.Add(new Thing { Id = Guid.NewGuid(), Name = $"T{i}", Created = i <= 5 ? moment : moment.AddMinutes(i) });
        }

        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private IOrderedQueryable<Thing> Ordered => _db.Things.AsNoTracking().OrderByDescending(t => t.Created).ThenByDescending(t => t.Id);

    [Fact]
    public async Task Without_a_page_every_row_comes_back_as_a_plain_list()
    {
        var slice = await Ordered.SliceAsync(null);

        var list = slice.Map(t => t.Name);

        list.Count.ShouldBe(7);
        list.ShouldNotBeOfType<PagedList<string>>();
    }

    [Fact]
    public async Task A_page_is_cut_in_the_query_and_knows_the_whole_count()
    {
        var slice = await Ordered.SliceAsync(new PageRequest(page: 2, pageSize: 3));

        var page = slice.Map(t => t.Name).ShouldBeOfType<PagedList<string>>();

        (page.Count, page.Page, page.PageSize, page.TotalCount).ShouldBe((3, 2, 3, 7));
    }

    [Fact]
    public async Task Pages_cover_every_row_once_even_when_the_dates_are_equal()
    {
        var seen = new List<string>();
        foreach (var number in new[] { 1, 2, 3 })
        {
            var slice = await Ordered.SliceAsync(new PageRequest(number, 3));
            seen.AddRange(slice.Map(t => t.Name));
        }

        seen.Count.ShouldBe(7);
        seen.Distinct().Count().ShouldBe(7); // no row twice, none skipped
        seen.Take(2).ShouldBe(["T7", "T6"]); // newest first
    }

    [Fact]
    public async Task A_page_past_the_end_is_empty_and_still_reports_the_total()
    {
        var page = (await Ordered.SliceAsync(new PageRequest(9, 3))).Map(t => t.Name).ShouldBeOfType<PagedList<string>>();

        (page.Count, page.TotalCount).ShouldBe((0, 7));
    }

    [Fact]
    public async Task An_empty_list_is_an_empty_page()
    {
        var page = (await _db.Things.Where(t => t.Name == "none").OrderBy(t => t.Id).SliceAsync(new PageRequest())).Map(t => t.Name).ShouldBeOfType<PagedList<string>>();

        (page.Count, page.TotalCount).ShouldBe((0, 0));
    }

    [Fact]
    public async Task A_projection_reads_only_the_page_and_the_shaped_rows_keep_the_paging()
    {
        var slice = await Ordered.SliceAsync(t => new { t.Name, Length = t.Name.Length }, new PageRequest(1, 2));

        slice.Rows.Count.ShouldBe(2);
        var shaped = slice.Wrap([.. slice.Rows.Select(r => r.Name + "!")]).ShouldBeOfType<PagedList<string>>();
        (shaped.TotalCount, shaped.Page, shaped.Count).ShouldBe((7, 1, 2));
    }

    [Fact]
    public void A_page_request_is_clamped_never_rejected()
    {
        var wild = new PageRequest(page: -4, pageSize: 5000);

        (wild.Page, wild.PageSize, wild.Skip).ShouldBe((1, PageRequest.MaxPageSize, 0));
        new PageRequest(3, 0).PageSize.ShouldBe(PageRequest.DefaultPageSize);
    }

    private sealed class Thing
    {
        public Guid Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public DateTime Created { get; set; }
    }

    private sealed class ProbeContext(DbContextOptions<ProbeContext> options) : DbContext(options)
    {
        public DbSet<Thing> Things => Set<Thing>();
    }
}
