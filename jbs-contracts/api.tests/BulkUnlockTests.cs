using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using JbsContracts.Api.Infrastructure;

namespace JbsContracts.Api.Tests;

/// <summary>
/// D-145: an admin corrects locked (Effective) contracts from the contracts sheet as an emergency unlock with a reason: each one is
/// unlocked for the change and locked again, all audited. Without the tick (or for anyone else) they're still refused. Switching a
/// renewing contract to Continues until replaced needs only that column.
/// </summary>
public sealed class BulkUnlockTests(AppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..14];

    private static async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(HttpClient client, string step, byte[] file, bool unlock = false, string? reason = null)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(content, "file", "fix.xlsx");
        if (unlock) form.Add(new StringContent("true"), "unlock");
        if (reason is not null) form.Add(new StringContent(reason), "unlockReason");
        var response = await client.PostAsync($"/api/excel/contracts/{step}", form, Ct);
        return (response.StatusCode, JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement);
    }

    [Fact]
    public async Task An_admin_corrects_locked_contracts_from_Excel_as_an_emergency_unlock()
    {
        using var admin = app.ClientFor(AppFixture.AdminAccount);
        var user = Unique("bu");
        await app.AddPersonAsync(user, $"Bo Owner {user[^4..]}", new { contractOwner = true, legal = false, approver = false, groupHead = false, admin = false, auditor = false });
        using var owner = app.ClientFor($@"TEST\{user}");
        var id = (await (await owner.PostAsJsonAsync("/api/contracts", new { title = "Laundry services", endDate = "2023-12-31", autoRenews = true, renewalTermMonths = 12 }, Ct))
            .Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetInt32();
        await using var db = await app.OpenAsync();
        await db.ExecuteAsync("UPDATE contracts.Contract SET Stage = N'Effective' WHERE Id = @id", new { id });
        var reference = await db.ExecuteScalarAsync<string>("SELECT Reference FROM contracts.Contract WHERE Id = @id", new { id });
        // Only the Continues until replaced column changes; Renews automatically still says Yes, as the export has it.
        var sheet = ExcelTests.Sheet(["Reference", "Renews automatically", "Continues until replaced"], [reference, "Yes", "Yes"]);

        // Without the tick: refused, and the admin is told how.
        var (_, plain) = await PostAsync(admin, "preview", sheet);
        var refused = plain.GetProperty("rows")[0];
        Assert.Equal("refused", refused.GetProperty("action").GetString());
        Assert.Contains("tick Correct locked contracts as an emergency unlock", refused.GetProperty("notes")[0].GetString());

        // Only admins may tick it; and the import needs a reason.
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(owner, "preview", sheet, unlock: true)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(admin, "import", sheet, unlock: true)).Status);

        var (_, preview) = await PostAsync(admin, "preview", sheet, unlock: true);
        var row = preview.GetProperty("rows")[0];
        Assert.Equal("update", row.GetProperty("action").GetString());
        Assert.Contains("As an emergency unlock.", row.GetProperty("notes")[0].GetString());

        var (status, done) = await PostAsync(admin, "import", sheet, unlock: true, reason: "Medius import: these carry on until replaced");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(1, done.GetProperty("counts").GetProperty("updated").GetInt32());
        var k = await db.QuerySingleAsync<(bool AutoRenews, bool Continues, string Stage)>(
            "SELECT AutoRenews, ContinuesUntilReplaced, Stage FROM contracts.Contract WHERE Id = @id", new { id });
        Assert.Equal((false, true, "Effective"), k);

        // Unlocked for the change and locked again straight after, each step in its history with the reason.
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM contracts.Unlock WHERE ContractId = @id AND ClosedUtc IS NOT NULL AND Reason LIKE N'Medius import%'", new { id }));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM contracts.Unlock WHERE ContractId = @id AND ClosedUtc IS NULL", new { id }));
        var actions = (await db.QueryAsync<string>("SELECT Action FROM contracts.AuditEvent WHERE ContractId = @id ORDER BY Id", new { id })).ToList();
        Assert.Equal(["contract.unlocked", "contract.changed", "contract.relocked"], actions.SkipWhile(a => a != "contract.unlocked").Take(3).ToArray());
        Assert.Contains("emergency unlock", await db.ExecuteScalarAsync<string>(
            "SELECT TOP (1) Summary FROM contracts.AuditEvent WHERE ContractId = @id AND Action = N'contract.changed' ORDER BY Id DESC", new { id }));
        Assert.Null(await AuditLog.VerifyAsync(db));
    }
}
