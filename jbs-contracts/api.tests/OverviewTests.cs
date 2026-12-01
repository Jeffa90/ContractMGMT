using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace JbsContracts.Api.Tests;

/// <summary>
/// D-147: Reports, Overview for the Group Head and executives: only for Reports people, only counting contracts the viewer may see,
/// overdue and coming up as on Renewals, a table by owner, and the owner link (Contracts list, owner=id).
/// </summary>
public sealed class OverviewTests(AppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..14];
    private static readonly DateOnly Today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Australia/Brisbane")));

    private static JsonElement Owner(JsonElement overview, int id) =>
        overview.GetProperty("owners").EnumerateArray().Single(o => o.GetProperty("id").GetInt32() == id);

    [Fact]
    public async Task The_overview_counts_value_risk_and_owners_and_only_for_reports_people()
    {
        var ownerUser = Unique("ov");
        var ownerId = (await app.AddPersonAsync(ownerUser, $"Olive Overview {ownerUser[^4..]}", new { contractOwner = true, legal = false, approver = false, groupHead = false, admin = false, auditor = false }))
            .GetProperty("id").GetInt32();
        using var owner = app.ClientFor($@"TEST\{ownerUser}");
        var readerUser = Unique("rd");
        await app.AddPersonAsync(readerUser, "Rex Reports", new { contractOwner = false, legal = false, approver = false, groupHead = false, admin = false, auditor = false, reports = true });
        using var reader = app.ClientFor($@"TEST\{readerUser}");

        // Only Reports people (and admins, auditors).
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/reports/overview", Ct)).StatusCode);

        async Task<int> Raise(object body) => (await (await owner.PostAsJsonAsync("/api/contracts", body, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetInt32();
        var overdue = await Raise(new { title = "Overdue one", endDate = Today.AddDays(-20).ToString("yyyy-MM-dd"), value = 100000 });
        var soon = await Raise(new { title = "Soon one", endDate = Today.AddDays(45).ToString("yyyy-MM-dd"), value = 50000 });
        var continuing = await Raise(new { title = "Continuing one", endDate = Today.AddDays(-20).ToString("yyyy-MM-dd"), continuesUntilReplaced = true, value = 7000 });
        var secret = await Raise(new { title = "Secret one", endDate = Today.AddDays(30).ToString("yyyy-MM-dd"), value = 900000, isConfidential = true });
        await Raise(new { title = "Still a draft" });
        await using var db = await app.OpenAsync();
        await db.ExecuteAsync("UPDATE contracts.Contract SET Stage = N'Effective' WHERE Id IN @ids", new { ids = new[] { overdue, soon, continuing, secret } });

        var view = await reader.GetFromJsonAsync<JsonElement>("/api/reports/overview", Ct);
        var row = Owner(view, ownerId);
        // The Confidential contract isn't counted for someone who can't see it; the continuing one isn't overdue.
        Assert.Equal(3, row.GetProperty("effective").GetInt32());
        Assert.Equal(157000m, row.GetProperty("value").GetDecimal());
        Assert.Equal(1, row.GetProperty("overdue").GetInt32());
        Assert.Equal(1, row.GetProperty("comingUp90").GetInt32());
        Assert.Equal(1, row.GetProperty("inProgress").GetInt32());
        Assert.Contains(view.GetProperty("howTheyRenew").EnumerateArray(), k => k.GetProperty("kind").GetString() == "Continues until replaced");

        // An admin sees the Confidential one too.
        using var admin = app.ClientFor(AppFixture.AdminAccount);
        var all = await admin.GetFromJsonAsync<JsonElement>("/api/reports/overview", Ct);
        Assert.Equal(4, Owner(all, ownerId).GetProperty("effective").GetInt32());

        // The owner link: that owner's contracts on the Contracts list (and so in its export).
        var listed = (await reader.GetFromJsonAsync<JsonElement>($"/api/contracts?view=all&owner={ownerId}", Ct)).EnumerateArray().Select(r => r.GetProperty("title").GetString()).ToList();
        Assert.Equal(["Continuing one", "Overdue one", "Soon one", "Still a draft"], listed.OrderBy(t => t).ToArray());
    }
}
