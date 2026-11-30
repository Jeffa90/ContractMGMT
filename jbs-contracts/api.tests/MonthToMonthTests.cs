using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using JbsContracts.Api.Features;
using Microsoft.Extensions.DependencyInjection;

namespace JbsContracts.Api.Tests;

/// <summary>
/// D-140: "Go month to month", a renewal decision for a fixed-term contract. Its notice and end-date reminders stop, the morning job
/// doesn't end it, and past its end date it isn't overdue. Letting it end afterwards asks for the date it really ends. Renewing a
/// month at a time automatically always rolls on, whatever the notice period. Runs the morning job, so it's in the serial collection.
/// </summary>
[Collection(nameof(DemoDataTests))]
public sealed class MonthToMonthTests(AppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..14];
    private static readonly DateOnly Today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Australia/Brisbane")));
    private static string D(int days) => Today.AddDays(days).ToString("yyyy-MM-dd");

    private static async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(Task<HttpResponseMessage> request)
    {
        var r = await request;
        var text = await r.Content.ReadAsStringAsync(Ct);
        return (r.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement);
    }

    private static async Task<JsonElement> OkAsync(Task<HttpResponseMessage> request)
    {
        var (status, body) = await SendAsync(request);
        Assert.True((int)status is >= 200 and < 300, $"{(int)status}: {body}");
        return body;
    }

    private static async Task<JsonElement> DetailAsync(HttpClient client, int id) => await OkAsync(client.GetAsync($"/api/contracts/{id}", Ct));

    private static async Task<(HttpStatusCode, JsonElement)> DecideAsync(HttpClient client, int id, string decision, string? date = null)
    {
        var rv = (await DetailAsync(client, id)).GetProperty("contract").GetProperty("rowVersion").GetString();
        return await SendAsync(client.PostAsJsonAsync($"/api/contracts/{id}/renewal-decision", new { rowVersion = rv, decision, date }, Ct));
    }

    private static List<string> Actions(JsonElement detail) => detail.GetProperty("actions").EnumerateArray().Select(a => a.GetString()!).ToList();

    [Fact]
    public async Task A_fixed_term_contract_goes_month_to_month_quietly_and_is_never_overdue()
    {
        var u = Unique("m");
        var user = Unique("mm");
        await app.AddPersonAsync(user, $"Mona Monthly {u[^4..]}", new { contractOwner = true, legal = false, approver = false, groupHead = false, admin = false, auditor = false });
        using var owner = app.ClientFor($@"TEST\{user}");
        // Notice deadline 10 days ago (end in 20, 30 days' notice): it's urgent until a decision is recorded.
        var fixedTerm = (await OkAsync(owner.PostAsJsonAsync("/api/contracts", new { title = $"Fixed {u}", endDate = D(20), noticePeriodDays = 30 }, Ct))).GetProperty("id").GetInt32();
        var renews = (await OkAsync(owner.PostAsJsonAsync("/api/contracts", new { title = $"Renews {u}", endDate = D(20), noticePeriodDays = 30, autoRenews = true, renewalTermMonths = 12 }, Ct))).GetProperty("id").GetInt32();
        var evergreen = (await OkAsync(owner.PostAsJsonAsync("/api/contracts", new { title = $"Evergreen {u}", isEvergreen = true }, Ct))).GetProperty("id").GetInt32();
        await using var db = await app.OpenAsync();
        await db.ExecuteAsync("UPDATE contracts.Contract SET Stage = N'Effective' WHERE Id IN @ids", new { ids = new[] { fixedTerm, renews, evergreen } });

        // D-141: off to begin with: not offered, and refused.
        using var admin = app.ClientFor(AppFixture.AdminAccount);
        Assert.False((await OkAsync(admin.GetAsync("/api/layout", Ct))).GetProperty("monthToMonth").GetBoolean());
        Assert.DoesNotContain("monthToMonth", Actions(await DetailAsync(owner, fixedTerm)));
        var (offStatus, offBody) = await DecideAsync(owner, fixedTerm, "MonthToMonth");
        Assert.Equal(HttpStatusCode.BadRequest, offStatus);
        Assert.Contains("isn't switched on", offBody.GetProperty("message").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(owner.PutAsJsonAsync("/api/settings/month-to-month", new { on = true }, Ct))).Status);
        await OkAsync(admin.PutAsJsonAsync("/api/settings/month-to-month", new { on = true }, Ct));
        try
        {
            Assert.True((await OkAsync(admin.GetAsync("/api/layout", Ct))).GetProperty("monthToMonth").GetBoolean());
            Assert.Contains("switched on Go month to month", await db.ExecuteScalarAsync<string>("SELECT TOP (1) Summary FROM contracts.AuditEvent WHERE Action = N'settings.month-to-month' ORDER BY Id DESC"));

            // Offered only for a fixed-term contract; the server refuses it for the others.
            Assert.Contains("monthToMonth", Actions(await DetailAsync(owner, fixedTerm)));
            Assert.DoesNotContain("monthToMonth", Actions(await DetailAsync(owner, renews)));
            Assert.DoesNotContain("monthToMonth", Actions(await DetailAsync(owner, evergreen)));
            Assert.Equal(HttpStatusCode.BadRequest, (await DecideAsync(owner, renews, "MonthToMonth")).Item1);
            Assert.Equal(HttpStatusCode.BadRequest, (await DecideAsync(owner, evergreen, "MonthToMonth")).Item1);

            var urgent = (await OkAsync(owner.GetAsync("/api/home", Ct))).GetProperty("urgent").EnumerateArray().Select(x => x.GetProperty("id").GetInt32()).ToList();
            Assert.Contains(fixedTerm, urgent);
            var (decided, decidedBody) = await DecideAsync(owner, fixedTerm, "MonthToMonth");
            Assert.True(decided == HttpStatusCode.OK, $"{(int)decided}: {decidedBody}");
            var renewal = (await DetailAsync(owner, fixedTerm)).GetProperty("renewal");
            Assert.Equal(("MonthToMonth", "Month to month"), (renewal.GetProperty("decision").GetString(), renewal.GetProperty("decisionName").GetString()));
            Assert.Contains("month to month", await db.ExecuteScalarAsync<string>(
                "SELECT TOP (1) Summary FROM contracts.AuditEvent WHERE ContractId = @fixedTerm AND Action = N'contract.renewal-decision' ORDER BY Id DESC", new { fixedTerm }));
            urgent = (await OkAsync(owner.GetAsync("/api/home", Ct))).GetProperty("urgent").EnumerateArray().Select(x => x.GetProperty("id").GetInt32()).ToList();
            Assert.DoesNotContain(fixedTerm, urgent);

            // The morning job sends it no notice or end-date reminders, and doesn't end it once its end date has passed.
            await app.Factory.Services.GetRequiredService<ReminderJob>().RunAsync(Today, Ct);
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM contracts.Reminder WHERE ContractId = @fixedTerm AND Kind IN (N'Notice', N'Escalation', N'End')", new { fixedTerm }));
            await db.ExecuteAsync("UPDATE contracts.Contract SET EndDate = @end WHERE Id = @fixedTerm", new { end = Today.AddDays(-15).ToDateTime(TimeOnly.MinValue), fixedTerm });
            await app.Factory.Services.GetRequiredService<ReminderJob>().RunAsync(Today, Ct);
            Assert.Equal("Effective", (await DetailAsync(owner, fixedTerm)).GetProperty("contract").GetProperty("stage").GetString());

            // Past its end date: not overdue on Renewals or Home.
            var renewals = (await OkAsync(owner.GetAsync("/api/renewals?days=180&mine=true", Ct))).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt32()).ToList();
            Assert.DoesNotContain(fixedTerm, renewals);
            urgent = (await OkAsync(owner.GetAsync("/api/home", Ct))).GetProperty("urgent").EnumerateArray().Select(x => x.GetProperty("id").GetInt32()).ToList();
            Assert.DoesNotContain(fixedTerm, urgent);

            // Letting it end now asks for the date it really ends (its end date has gone); End early may be after the original end date.
            var (status, body) = await DecideAsync(owner, fixedTerm, "LetItEnd");
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.True(body.GetProperty("fields").TryGetProperty("date", out _));
            var rv = (await DetailAsync(owner, fixedTerm)).GetProperty("contract").GetProperty("rowVersion").GetString();
            await OkAsync(owner.PostAsJsonAsync($"/api/contracts/{fixedTerm}/end", new { rowVersion = rv, note = "Supplier given a month's notice.", date = D(30) }, Ct));
            Assert.Equal(D(30), (await DetailAsync(owner, fixedTerm)).GetProperty("renewal").GetProperty("plannedEndDate").GetString());
        }
        finally
        {
            await OkAsync(admin.PutAsJsonAsync("/api/settings/month-to-month", new { on = false }, Ct));
        }
    }

    [Fact]
    public async Task Renewing_a_month_at_a_time_rolls_on_whatever_the_notice()
    {
        // D-140: monthly with no notice period (Medius's Auto Extension - Monthly): no notice deadline and no end-date reminders either.
        var u = Unique("n");
        var user = Unique("nn");
        await app.AddPersonAsync(user, $"Nell Notice {u[^4..]}", new { contractOwner = true, legal = false, approver = false, groupHead = false, admin = false, auditor = false });
        using var owner = app.ClientFor($@"TEST\{user}");
        var monthly = (await OkAsync(owner.PostAsJsonAsync("/api/contracts", new { title = $"Monthly {u}", endDate = D(10), autoRenews = true, renewalTermMonths = 1 }, Ct))).GetProperty("id").GetInt32();
        var shortNotice = (await OkAsync(owner.PostAsJsonAsync("/api/contracts", new { title = $"Short {u}", endDate = D(10), noticePeriodDays = 14, autoRenews = true, renewalTermMonths = 1 }, Ct))).GetProperty("id").GetInt32();
        await using var db = await app.OpenAsync();
        await db.ExecuteAsync("UPDATE contracts.Contract SET Stage = N'Effective' WHERE Id IN @ids", new { ids = new[] { monthly, shortNotice } });

        foreach (var id in new[] { monthly, shortNotice })
        {
            var k = (await DetailAsync(owner, id)).GetProperty("contract");
            Assert.True(k.GetProperty("rollsOn").GetBoolean());
            Assert.Equal(JsonValueKind.Null, k.GetProperty("noticeDeadline").ValueKind);
        }
        Assert.True(RenewalEndpoints.RollsOn(true, 1, null));
        Assert.False(RenewalEndpoints.RollsOn(true, 12, 30));

        await app.Factory.Services.GetRequiredService<ReminderJob>().RunAsync(Today, Ct);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM contracts.Reminder WHERE ContractId IN @ids AND Kind IN (N'Notice', N'Escalation', N'End')", new { ids = new[] { monthly, shortNotice } }));
    }
}
