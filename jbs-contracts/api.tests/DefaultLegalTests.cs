using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using JbsContracts.Api.Infrastructure;

namespace JbsContracts.Api.Tests;

// The default is shared by every Send to Legal box, so this runs on its own.
[CollectionDefinition(nameof(DefaultLegalTests), DisableParallelization = true)]
public sealed class DefaultLegalAlone;

/// <summary>
/// D-143: an admin chooses the default Legal person; when nobody in Legal has a contract yet, the owner sends it to that person, someone
/// else in Legal, or anyone in Legal. Only the person chosen is emailed. Admins only for the setting; audited.
/// </summary>
[Collection(nameof(DefaultLegalTests))]
public sealed class DefaultLegalTests(AppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..14];

    private static object Roles(bool owner = false, bool legal = false) =>
        new { contractOwner = owner, legal, approver = false, groupHead = false, admin = false, auditor = false };

    private async Task<(HttpClient Client, int Id)> PersonAsync(string name, object roles)
    {
        var user = Unique("dl");
        var person = await app.AddPersonAsync(user, $"{name} {user[^4..]}", roles);
        return (app.ClientFor($@"TEST\{user}"), person.GetProperty("id").GetInt32());
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(Task<HttpResponseMessage> request)
    {
        var r = await request;
        var text = await r.Content.ReadAsStringAsync(Ct);
        return (r.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement);
    }

    private async Task<int> DraftAsync(HttpClient owner, HttpClient admin)
    {
        var category = (await SendAsync(admin.PostAsJsonAsync("/api/categories", new { name = Unique("Cat"), parentId = await app.FamilyAsync() }, Ct))).Body.GetProperty("id").GetInt32();
        var supplier = (await SendAsync(owner.PostAsJsonAsync("/api/suppliers", new { name = Unique("Supplier ") }, Ct))).Body.GetProperty("id").GetInt32();
        return (await SendAsync(owner.PostAsJsonAsync("/api/contracts", new { title = Unique("Legal default "), supplierId = supplier, categoryId = category }, Ct))).Body.GetProperty("id").GetInt32();
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> SendToLegalAsync(HttpClient owner, int id, int? personId)
    {
        var rv = (await SendAsync(owner.GetAsync($"/api/contracts/{id}", Ct))).Body.GetProperty("contract").GetProperty("rowVersion").GetString();
        return await SendAsync(owner.PostAsJsonAsync($"/api/contracts/{id}/send-to-legal", new { rowVersion = rv, personId }, Ct));
    }

    [Fact]
    public async Task Sent_to_the_default_or_chosen_Legal_person_and_only_they_are_emailed()
    {
        using var admin = app.ClientFor(AppFixture.AdminAccount);
        var (owner, _) = await PersonAsync("Ona Owner", Roles(owner: true));
        var (_, lena) = await PersonAsync("Lena Legal", Roles(legal: true));
        var (_, luke) = await PersonAsync("Luke Legal", Roles(legal: true));
        var (_, notLegal) = await PersonAsync("Nate NotLegal", Roles(owner: true));
        await using var db = await app.OpenAsync();

        // Only admins set it, and only to someone in Legal.
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(owner.PutAsJsonAsync("/api/settings/default-legal", new { personId = lena }, Ct))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(admin.PutAsJsonAsync("/api/settings/default-legal", new { personId = notLegal }, Ct))).Status);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(admin.PutAsJsonAsync("/api/settings/default-legal", new { personId = lena }, Ct))).Status);
        try
        {
            // Owners read it for the Send to Legal box, with everyone in Legal to choose from.
            var info = (await SendAsync(owner.GetAsync("/api/settings/default-legal", Ct))).Body;
            Assert.Equal(lena, info.GetProperty("personId").GetInt32());
            Assert.Contains(info.GetProperty("legal").EnumerateArray(), p => p.GetProperty("id").GetInt32() == luke);
            Assert.Contains("by default", await db.ExecuteScalarAsync<string>("SELECT TOP (1) Summary FROM contracts.AuditEvent WHERE Action = N'settings.default-legal' ORDER BY Id DESC"));

            // The owner picked someone else: it's Luke's, it's Legal's turn, and only Luke is emailed.
            var a = await DraftAsync(owner, admin);
            Assert.Equal(HttpStatusCode.OK, (await SendToLegalAsync(owner, a, luke)).Status);
            var legal = (await SendAsync(owner.GetAsync($"/api/contracts/{a}", Ct))).Body.GetProperty("legal");
            Assert.Equal((luke, "Legal"), (legal.GetProperty("legalPersonId").GetInt32(), legal.GetProperty("whoseTurn").GetString()!));
            var emailed = (await db.QueryAsync<(int PersonId, string Subject)>("SELECT PersonId, Subject FROM contracts.EmailOutbox WHERE ContractId = @a AND Kind = N'legal-sent'", new { a })).ToList();
            Assert.Equal(luke, Assert.Single(emailed).PersonId);
            Assert.Contains("is with you in Legal", emailed[0].Subject);

            // Someone not in Legal is refused.
            var b = await DraftAsync(owner, admin);
            Assert.Equal(HttpStatusCode.BadRequest, (await SendToLegalAsync(owner, b, notLegal)).Status);

            // Anyone in Legal: nobody has it, and everyone in Legal is emailed (as before).
            Assert.Equal(HttpStatusCode.OK, (await SendToLegalAsync(owner, b, null)).Status);
            Assert.Equal(JsonValueKind.Null, (await SendAsync(owner.GetAsync($"/api/contracts/{b}", Ct))).Body.GetProperty("legal").GetProperty("legalPersonId").ValueKind);
            var everyone = (await db.QueryAsync<int>("SELECT PersonId FROM contracts.EmailOutbox WHERE ContractId = @b AND Kind = N'legal-sent'", new { b })).ToList();
            Assert.Contains(lena, everyone);
            Assert.Contains(luke, everyone);
        }
        finally
        {
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(admin.PutAsJsonAsync("/api/settings/default-legal", new { personId = (int?)null }, Ct))).Status);
        }
        Assert.Null(await AuditLog.VerifyAsync(db));
    }
}
