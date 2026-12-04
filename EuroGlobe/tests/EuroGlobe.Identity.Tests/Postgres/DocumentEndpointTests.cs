using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using EuroGlobe.Identity.Documents;
using EuroGlobe.Identity.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Identity.Tests.Postgres;

/// <summary>KYC document upload and download over HTTP on PostgreSQL (SCR-01A/B/C; ADR-S007).</summary>
[Collection(PostgresCollection.Name)]
public sealed class DocumentEndpointTests(PostgresFixture postgres)
{
    private const string Documents = "/api/users/me/documents";
    private static readonly byte[] Pdf = [.. "%PDF-1.7\n1 0 obj << /Type /Catalog >> endobj\n%%EOF"u8];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];

    private static async Task<(IdentityDbApi Api, HttpClient Client)> SignedInAsync(PostgresFixture postgres)
    {
        var api = new IdentityDbApi(await postgres.CreateDatabaseAsync());
        var login = await api.RegisterAndLoginAsync(TestSupport.Local()); // Pending users upload during onboarding
        return (api, api.ClientWithToken(login.Token));
    }

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] bytes, string fileName, string? kind = "IdentityDocument")
    {
        var form = new MultipartFormDataContent();
        if (kind is not null)
        {
            form.Add(new StringContent(kind), "kind");
        }

        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        return client.PostAsync(Documents, form);
    }

    private static async Task<KycDocumentView> UploadOkAsync(HttpClient client, byte[] bytes, string fileName)
    {
        var response = await UploadAsync(client, bytes, fileName);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<KycDocumentView>(IdentityDbApi.Json))!;
    }

    [Fact]
    public async Task Upload_Pdf_StoresItEncrypted_AndDownloadGivesTheSameBytesBack()
    {
        var (api, client) = await SignedInAsync(postgres);
        await using var _ = api;

        var document = await UploadOkAsync(client, Pdf, "id_card_front.pdf");

        Assert.Equal("application/pdf", document.ContentType);
        Assert.Equal(KycDocumentKind.IdentityDocument, document.Kind);
        Assert.Equal(Pdf.Length, document.SizeBytes);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Pdf)), document.Sha256);

        var stored = await api.WithDbAsync(async db => (await db.KycDocuments.SingleAsync()).Content);
        Assert.Equal(1, stored[0]); // encrypted format version
        Assert.False(stored.AsSpan().IndexOf("%PDF"u8) >= 0);

        var download = await client.GetAsync($"{Documents}/{document.Id}");
        Assert.Equal(Pdf, await download.Content.ReadAsByteArrayAsync());
        Assert.Equal("application/pdf", download.Content.Headers.ContentType!.MediaType);
        Assert.Equal("id_card_front.pdf", download.Content.Headers.ContentDisposition!.FileNameStar ?? download.Content.Headers.ContentDisposition.FileName);
        Assert.Contains(api.Audit.Entries, e => e.Action == KycDocumentService.UploadedAuditAction);
    }

    [Fact]
    public async Task Upload_TypeComesFromTheFileItself_NotTheName()
    {
        var (api, client) = await SignedInAsync(postgres);
        await using var _ = api;

        var document = await UploadOkAsync(client, Png, "../../scan.pdf");

        Assert.Equal("image/png", document.ContentType);
        Assert.Equal("scan.pdf", document.FileName);
    }

    [Fact]
    public async Task Upload_BadFiles_Return400()
    {
        var (api, client) = await SignedInAsync(postgres);
        await using var _ = api;

        var text = await UploadAsync(client, "just text"u8.ToArray(), "passport.pdf");
        var empty = await UploadAsync(client, [], "empty.pdf");
        var tooBig = await UploadAsync(client, [.. Pdf, .. new byte[KycDocumentService.MaxBytes]], "big.pdf");
        var noKind = await UploadAsync(client, Pdf, "a.pdf", kind: null);

        foreach (var (response, field) in new[] { (text, "file"), (empty, "file"), (tooBig, "file"), (noKind, "kind") })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(field, (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys);
        }

        Assert.Equal(0, await api.WithDbAsync(db => db.KycDocuments.CountAsync()));
    }

    [Fact]
    public async Task ListAndDownload_OnlyTheCallersOwnDocuments()
    {
        var (api, jonas) = await SignedInAsync(postgres);
        await using var _ = api;
        var carlos = api.ClientWithToken((await api.RegisterAndLoginAsync(TestSupport.Foreign())).Token);
        var first = await UploadOkAsync(jonas, Pdf, "a.pdf");
        api.Clock.UtcNow = api.Clock.UtcNow.AddMinutes(1);
        var second = await UploadOkAsync(jonas, Png, "b.png");
        var carlosDocument = await UploadOkAsync(carlos, Pdf, "c.pdf");

        var mine = await jonas.GetFromJsonAsync<List<KycDocumentView>>(Documents, IdentityDbApi.Json);
        var someoneElses = await jonas.GetAsync($"{Documents}/{carlosDocument.Id}");
        var anonymous = await api.CreateClient().GetAsync(Documents);

        Assert.Equal([second.Id, first.Id], mine!.Select(d => d.Id));
        Assert.Equal(HttpStatusCode.NotFound, someoneElses.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task Download_FileMovedToAnotherDocumentRow_CannotBeDecrypted()
    {
        var (api, client) = await SignedInAsync(postgres);
        await using var _ = api;
        var a = await UploadOkAsync(client, Pdf, "a.pdf");
        var b = await UploadOkAsync(client, Png, "b.png");

        // Someone with database access copies a's encrypted bytes into b's row.
        await api.WithDbAsync(db => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE identity.kyc_documents SET content = (SELECT content FROM identity.kyc_documents WHERE id = {a.Id}) WHERE id = {b.Id}"));

        var encryptor = TestSupport.Encryptor();
        var moved = await api.WithDbAsync(async db => (await db.KycDocuments.SingleAsync(d => d.Id == b.Id)).Content);
        Assert.ThrowsAny<CryptographicException>(() => encryptor.Decrypt(moved, EncryptionPurpose.DocumentContent(b.Id)));
    }

    [Theory]
    [InlineData("id_card.pdf", "id_card.pdf")]
    [InlineData("C:\\Users\\me\\passport scan.pdf", "passport scan.pdf")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("bad\"name;\r\n.pdf", "badname.pdf")]
    [InlineData("", "document")]
    [InlineData(null, "document")]
    public void SafeFileName_KeepsOnlyAHarmlessName(string? input, string expected)
    {
        Assert.Equal(expected, KycDocumentService.SafeFileName(input));
    }
}
