using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace JbsContracts.Api.Tests;

/// <summary>
/// D-149: Effective contracts past their end date with no renewal decision. One rule for the Contracts list's "Past end date" view (and
/// so its export), Renewals (shown as Ended, not a notice deadline long gone) and the Team page (past end date apart from notice passed).
/// Contracts continuing until replaced, evergreen, rolling on monthly or with a decision aren't past end; Confidential ones stay hidden.
/// </summary>
public sealed class PastEndTests(AppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..14];
    private static readonly DateOnly Today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Australia/Brisbane")));
    private static string D(int days) => Today.AddDays(days).ToString("yyyy-MM-dd");

    private async Task<(HttpClient Client, int Id)> PersonAsync(string name, bool owner = false, bool auditor = false)
    {
        var user = Unique("pe");
        var person = await app.AddPersonAsync(user, $"{name} {user[^4..]}", new { contractOwner = owner, legal = false, approver = false, groupHead = false, admin = false, auditor });
        return (app.ClientFor($@"TEST\{user}"), person.GetProperty("id").GetInt32());
    }

    private static async Task<int> RaiseAsync(HttpClient owner, object body)
    {
        var r = await owner.PostAsJsonAsync("/api/contracts", body, Ct);
        var text = await r.Content.ReadAsStringAsync(Ct);
        Assert.True(r.IsSuccessStatusCode, text);
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetInt32();
    }

    private static async Task<List<string>> TitlesAsync(HttpClient client, string url) =>
        (await client.GetFromJsonAsync<JsonElement>(url, Ct)).EnumerateArray().Select(r => r.GetProperty("title").GetString()!).ToList();

    [Fact]
    public async Task Past_end_date_with_no_decision_is_its_own_list_shows_as_ended_and_splits_the_Team_overdue()
    {
        var (owner, ownerId) = await PersonAsync("Pat Pastend", owner: true);
        var (other, _) = await PersonAsync("Oscar Other", owner: true);
        var (auditor, _) = await PersonAsync("Audrey Audit", auditor: true);
        var tag = Unique("PE");

        var pastEnd = await RaiseAsync(owner, new { title = $"{tag} ended", endDate = D(-40), noticePeriodDays = 30 });
        var noticePassed = await RaiseAsync(owner, new { title = $"{tag} notice", endDate = D(20), noticePeriodDays = 30 });
        var continuing = await RaiseAsync(owner, new { title = $"{tag} continuing", endDate = D(-40), continuesUntilReplaced = true });
        var evergreen = await RaiseAsync(owner, new { title = $"{tag} evergreen", isEvergreen = true });
        var decided = await RaiseAsync(owner, new { title = $"{tag} decided", endDate = D(-40) });
        var rolling = await RaiseAsync(owner, new { title = $"{tag} rolling", endDate = D(-3) });
        var draft = await RaiseAsync(owner, new { title = $"{tag} draft", endDate = D(-40) });
        var secret = await RaiseAsync(other, new { title = $"{tag} secret", endDate = D(-40), isConfidential = true });
        await using (var db = await app.OpenAsync())
        {
            await db.ExecuteAsync("UPDATE contracts.Contract SET Stage = N'Effective' WHERE Id IN @ids",
                new { ids = new[] { pastEnd, noticePassed, continuing, evergreen, decided, rolling, secret } });
            await db.ExecuteAsync("UPDATE contracts.Contract SET RenewalDecision = N'Renegotiate' WHERE Id = @decided", new { decided });
            await db.ExecuteAsync("UPDATE contracts.Contract SET AutoRenews = 1, RenewalTermMonths = 1 WHERE Id = @rolling", new { rolling });
        }

        // Contracts, Past end date: only the Effective one past its end date with no decision. The owner can't see the other owner's
        // Confidential one; an auditor can.
        var mine = (await TitlesAsync(owner, $"/api/contracts?view=pastend&q={tag}")).ToArray();
        Assert.Equal([$"{tag} ended"], mine);
        var audited = (await TitlesAsync(auditor, $"/api/contracts?view=pastend&q={tag}")).OrderBy(t => t).ToArray();
        Assert.Equal([$"{tag} ended", $"{tag} secret"], audited);
        Assert.DoesNotContain($"{tag} draft", audited);

        // Renewals: the past end one shows its end date as Ended, not the notice deadline 70 days ago.
        var renewals = (await owner.GetFromJsonAsync<JsonElement>("/api/renewals?days=90&mine=true", Ct)).GetProperty("items").EnumerateArray().ToList();
        var ended = renewals.Single(i => i.GetProperty("id").GetInt32() == pastEnd);
        Assert.Equal("Ended", ended.GetProperty("keyKind").GetString());
        Assert.Equal(D(-40), ended.GetProperty("keyDate").GetString());
        Assert.Equal(-40, ended.GetProperty("days").GetInt32());
        var notice = renewals.Single(i => i.GetProperty("id").GetInt32() == noticePassed);
        Assert.Equal("Notice", notice.GetProperty("keyKind").GetString());
        Assert.DoesNotContain(renewals, i => i.GetProperty("id").GetInt32() == decided || i.GetProperty("id").GetInt32() == rolling);

        // Team: past end date apart from notice passed; Overdue counts both.
        var team = await auditor.GetFromJsonAsync<JsonElement>("/api/team?days=90", Ct);
        var pat = team.GetProperty("people").EnumerateArray().Single(p => p.GetProperty("id").GetInt32() == ownerId);
        Assert.Equal(1, pat.GetProperty("pastEnd").GetInt32());
        Assert.Equal(1, pat.GetProperty("noticePassed").GetInt32());
        Assert.Equal(2, pat.GetProperty("overdue").GetInt32());
        var items = pat.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal("PastEnd", items[0].GetProperty("what").GetString());
        Assert.Equal(pastEnd, items[0].GetProperty("contractId").GetInt32());
        Assert.Equal("Overdue", items[1].GetProperty("what").GetString());
        Assert.Equal(noticePassed, items[1].GetProperty("contractId").GetInt32());
        var totals = team.GetProperty("totals");
        Assert.Equal(totals.GetProperty("overdue").GetInt32(), totals.GetProperty("pastEnd").GetInt32() + totals.GetProperty("noticePassed").GetInt32());

        // A decision takes it off the Past end date list.
        await using (var db = await app.OpenAsync())
            await db.ExecuteAsync("UPDATE contracts.Contract SET RenewalDecision = N'Renegotiate' WHERE Id = @pastEnd", new { pastEnd });
        Assert.Empty(await TitlesAsync(owner, $"/api/contracts?view=pastend&q={tag}"));
        _ = draft;
    }
}
