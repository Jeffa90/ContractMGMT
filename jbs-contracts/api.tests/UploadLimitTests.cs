using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JbsContracts.Api.Features;

namespace JbsContracts.Api.Tests;

/// <summary>D-144: files up to 50 MB upload (it was 25 MB); a bigger one is refused in plain words.</summary>
public sealed class UploadLimitTests(AppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, int id, int bytes)
    {
        var content = new byte[bytes];
        "%PDF-1.4 "u8.CopyTo(content);
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(content), "file", "large-scan.pdf");
        form.Add(new StringContent("Draft"), "kind");
        return await client.PostAsync($"/api/contracts/{id}/documents", form, Ct);
    }

    [Fact]
    public async Task A_40_MB_file_uploads_and_one_over_50_MB_is_refused()
    {
        Assert.Equal(50L * 1024 * 1024, DocumentEndpoints.MaxBytes);
        var user = $"up{Guid.NewGuid():N}"[..14];
        await app.AddPersonAsync(user, "Ula Uploader", new { contractOwner = true, legal = false, approver = false, groupHead = false, admin = false, auditor = false });
        using var owner = app.ClientFor($@"TEST\{user}");
        var created = await owner.PostAsJsonAsync("/api/contracts", new { title = "Large scan" }, Ct);
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.Created, (await UploadAsync(owner, id, 40 * 1024 * 1024)).StatusCode);
        var tooBig = await UploadAsync(owner, id, 51 * 1024 * 1024);
        Assert.False(tooBig.IsSuccessStatusCode);
        Assert.Contains("over 50 MB", await tooBig.Content.ReadAsStringAsync(Ct));
    }
}
