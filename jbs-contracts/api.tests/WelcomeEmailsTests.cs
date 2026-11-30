using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using JbsContracts.Api.Infrastructure;

namespace JbsContracts.Api.Tests;

// The switch is shared by everyone who adds people, so this runs on its own.
[CollectionDefinition(nameof(WelcomeEmailsTests), DisableParallelization = true)]
public sealed class WelcomeEmailsAlone;

/// <summary>
/// D-142: an admin holds back the "You've been given access" email while loading people and old contracts, then sends it later
/// (to everyone waiting, or one person). Admins only; audited.
/// </summary>
[Collection(nameof(WelcomeEmailsTests))]
public sealed class WelcomeEmailsTests(AppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..14];

    private static async Task<JsonElement> OkAsync(Task<HttpResponseMessage> request)
    {
        var r = await request;
        var text = await r.Content.ReadAsStringAsync(Ct);
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement;
    }

    private static object Person(string account, string name) => new
    {
        account = $@"TEST\{account}", name, email = $"{account}@example.com",
        roles = new { contractOwner = true, legal = false, approver = false, groupHead = false, admin = false, auditor = false },
    };

    [Fact]
    public async Task Held_back_while_switched_off_then_sent_later_to_one_or_all()
    {
        using var admin = app.ClientFor(AppFixture.AdminAccount);
        await using var db = await app.OpenAsync();
        async Task<int> Welcomes(int id) => await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM contracts.EmailOutbox WHERE PersonId = @id AND Kind = N'access-granted'", new { id });

        // On to begin with: someone added is emailed straight away.
        Assert.True((await OkAsync(admin.GetAsync("/api/settings/welcome-emails", Ct))).GetProperty("on").GetBoolean());
        var straightAway = (await OkAsync(admin.PostAsJsonAsync("/api/people", Person(Unique("wa"), "Wanda Straightaway"), Ct))).GetProperty("id").GetInt32();
        Assert.Equal(1, await Welcomes(straightAway));

        // Only admins change it.
        var ownerAccount = Unique("wo");
        await app.AddPersonAsync(ownerAccount, "Otto Owner", new { contractOwner = true, legal = false, approver = false, groupHead = false, admin = false, auditor = false });
        using var owner = app.ClientFor($@"TEST\{ownerAccount}");
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PutAsJsonAsync("/api/settings/welcome-emails", new { on = false }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync("/api/people/welcome-emails", new { }, Ct)).StatusCode);

        await OkAsync(admin.PutAsJsonAsync("/api/settings/welcome-emails", new { on = false }, Ct));
        try
        {
            // Off: added one at a time or from Excel, nobody is emailed; they're marked as waiting.
            var first = await OkAsync(admin.PostAsJsonAsync("/api/people", Person(Unique("wb"), "Wes Waiting"), Ct));
            Assert.True(first.GetProperty("welcomePending").GetBoolean());
            var a = first.GetProperty("id").GetInt32();
            var b = (await OkAsync(admin.PostAsJsonAsync("/api/people", Person(Unique("wc"), "Wil Waiting"), Ct))).GetProperty("id").GetInt32();
            Assert.Equal(0, await Welcomes(a) + await Welcomes(b));
            Assert.True((await OkAsync(admin.GetAsync("/api/settings/welcome-emails", Ct))).GetProperty("pending").GetInt32() >= 2);

            // One person: sent, and no longer waiting. Asking again is refused.
            Assert.Equal(1, (await OkAsync(admin.PostAsJsonAsync("/api/people/welcome-emails", new { personId = a }, Ct))).GetProperty("sent").GetInt32());
            Assert.Equal(1, await Welcomes(a));
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/people/welcome-emails", new { personId = a }, Ct)).StatusCode);

            // Everyone still waiting.
            Assert.True((await OkAsync(admin.PostAsJsonAsync("/api/people/welcome-emails", new { }, Ct))).GetProperty("sent").GetInt32() >= 1);
            Assert.Equal(1, await Welcomes(b));
            Assert.Equal(0, (await OkAsync(admin.GetAsync("/api/settings/welcome-emails", Ct))).GetProperty("pending").GetInt32());
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM contracts.AuditEvent WHERE SubjectId = @b AND Action = N'person.welcome-sent'", new { b }));
        }
        finally
        {
            await OkAsync(admin.PutAsJsonAsync("/api/settings/welcome-emails", new { on = true }, Ct));
        }
        Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM contracts.AuditEvent WHERE Action = N'settings.welcome-emails'"));
        Assert.Null(await AuditLog.VerifyAsync(db));
    }
}
