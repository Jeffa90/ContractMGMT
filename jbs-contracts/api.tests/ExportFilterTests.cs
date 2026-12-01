using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;

namespace JbsContracts.Api.Tests;

/// <summary>D-146: Export to Excel on the Contracts page holds the contracts on screen (its view, search and filters), not every contract.</summary>
public sealed class ExportFilterTests(AppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<List<string>> TitlesAsync(HttpClient client, string url)
    {
        using var book = new XLWorkbook(await (await client.GetAsync(url, Ct)).Content.ReadAsStreamAsync(Ct));
        var sheet = book.Worksheet(1);
        var titleColumn = sheet.Row(1).CellsUsed().First(c => c.GetString() == "Title").Address.ColumnNumber;
        return sheet.RowsUsed().Skip(1).Select(r => r.Cell(titleColumn).GetString()).ToList();
    }

    [Fact]
    public async Task The_export_follows_the_search_on_screen()
    {
        var user = $"ef{Guid.NewGuid():N}"[..14];
        await app.AddPersonAsync(user, "Eve Exporter", new { contractOwner = true, legal = false, approver = false, groupHead = false, admin = false, auditor = false });
        using var owner = app.ClientFor($@"TEST\{user}");
        var word = $"Zebra{Guid.NewGuid():N}"[..12];
        foreach (var title in new[] { $"{word} cleaning", $"{word} catering", "Something else entirely" })
            Assert.True((await owner.PostAsJsonAsync("/api/contracts", new { title }, Ct)).IsSuccessStatusCode);

        // As on the page: search for the word, in all contracts.
        var found = await TitlesAsync(owner, $"/api/excel/contracts?view=all&q={word}");
        Assert.Equal([$"{word} catering", $"{word} cleaning"], found.OrderBy(t => t).ToArray());

        // The same search the list shows.
        var listed = (await owner.GetFromJsonAsync<JsonElement>($"/api/contracts?view=all&q={word}", Ct)).EnumerateArray().Select(r => r.GetProperty("title").GetString()).ToList();
        Assert.Equal(listed.OrderBy(t => t), found.OrderBy(t => t));

        // Without the page's view and search, it's everything (the import template), as before.
        Assert.Contains("Something else entirely", await TitlesAsync(owner, "/api/excel/contracts"));
    }
}
