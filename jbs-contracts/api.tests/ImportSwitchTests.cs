using System.Net;
using System.Net.Http.Json;
using Dapper;
using JbsContracts.Api.Infrastructure;

namespace JbsContracts.Api.Tests;

// The switch is shared by every import, so this runs on its own, after the others.
[CollectionDefinition(nameof(ImportSwitchTests), DisableParallelization = true)]
public sealed class ImportSwitchAlone;

/// <summary>D-137: an admin switches the import of old contracts (and their files) off once the move is done, and back on; audited.</summary>
[Collection(nameof(ImportSwitchTests))]
public sealed class ImportSwitchTests(AppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Once_switched_off_the_import_refuses_until_switched_back_on()
    {
        using var admin = app.ClientFor(AppFixture.AdminAccount);
        MultipartFormDataContent Form() => new() { { new ByteArrayContent("Agreement No,Agreement Name\r\nX,Y\r\n"u8.ToArray()), "file", "old.csv" } };
        Assert.True((await (await admin.GetAsync("/api/import/legacy/status", Ct)).Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(Ct)).GetProperty("on").GetBoolean());
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/import/legacy/status", new { on = false }, Ct)).StatusCode);
            var refused = await admin.PostAsync("/api/import/legacy/columns", Form(), Ct);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Contains("switched off", await refused.Content.ReadAsStringAsync(Ct));
            Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync("/api/import/files/preview", Form(), Ct)).StatusCode);
        }
        finally
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/import/legacy/status", new { on = true }, Ct)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/import/legacy/columns", Form(), Ct)).StatusCode);
        await using var db = await app.OpenAsync();
        Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM contracts.AuditEvent WHERE Action = N'import.switched'"));
        Assert.Null(await AuditLog.VerifyAsync(db));
    }
}
