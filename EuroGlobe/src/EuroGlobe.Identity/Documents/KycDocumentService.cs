using System.Security.Cryptography;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Identity.Domain;
using EuroGlobe.Identity.Persistence;
using EuroGlobe.Identity.Security;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Identity.Documents;

public sealed class KycDocumentView
{
    public required Guid Id { get; init; }

    public required KycDocumentKind Kind { get; init; }

    public required string FileName { get; init; }

    public required string ContentType { get; init; }

    public required long SizeBytes { get; init; }

    public required string Sha256 { get; init; }

    public required DateTimeOffset UploadedAt { get; init; }
}

public sealed record KycDocumentFile(string FileName, string ContentType, byte[] Content);

/// <summary>404: no such document for this user (another user's document looks the same).</summary>
public sealed class KycDocumentNotFoundException(Guid documentId)
    : IdentityException("DOCUMENT_NOT_FOUND", $"Document {documentId} was not found.");

/// <summary>KYC file upload and download for the signed-in user (SCR-01A/B/C; ADR-S007).</summary>
public interface IKycDocumentService
{
    /// <summary>Stores a JPG, PNG or PDF of at most 5 MB. The type is detected from the file itself.</summary>
    Task<KycDocumentView> UploadAsync(Guid userId, KycDocumentKind? kind, string? fileName, Stream content, CancellationToken cancellationToken);

    Task<IReadOnlyList<KycDocumentView>> ListAsync(Guid userId, CancellationToken cancellationToken);

    Task<KycDocumentFile> DownloadAsync(Guid userId, Guid documentId, CancellationToken cancellationToken);
}

internal sealed class KycDocumentService(IdentityDbContext db, IFieldEncryptor encryptor, IAuditLog audit, IClock clock) : IKycDocumentService
{
    public const long MaxBytes = 5 * 1024 * 1024;
    internal const string UploadedAuditAction = "KYC_DOCUMENT_UPLOADED";

    private static readonly (string ContentType, byte[] Signature)[] AllowedTypes =
    [
        ("application/pdf", "%PDF-"u8.ToArray()),
        ("image/jpeg", [0xFF, 0xD8, 0xFF]),
        ("image/png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
    ];

    public async Task<KycDocumentView> UploadAsync(Guid userId, KycDocumentKind? kind, string? fileName, Stream content, CancellationToken cancellationToken)
    {
        var bytes = await ReadAtMostAsync(content, MaxBytes + 1, cancellationToken);
        var errors = new Dictionary<string, string[]>();
        if (kind is null)
        {
            errors["kind"] = ["Choose IdentityDocument, StudentCertificate, RegistryExtract or ProofOfAddress."];
        }

        var contentType = AllowedTypes.FirstOrDefault(t => bytes.AsSpan().StartsWith(t.Signature)).ContentType;
        if (bytes.Length == 0 || bytes.Length > MaxBytes)
        {
            errors["file"] = ["Upload a file of at most 5 MB."];
        }
        else if (contentType is null)
        {
            errors["file"] = ["Only PDF, JPG and PNG files are accepted."];
        }

        if (errors.Count > 0)
        {
            throw new IdentityValidationException(errors);
        }

        var document = new KycDocument
        {
            UserId = userId,
            Kind = kind!.Value,
            FileName = SafeFileName(fileName),
            ContentType = contentType!,
            SizeBytes = bytes.Length,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            UploadedAt = clock.UtcNow,
        };
        document.Content = encryptor.Encrypt(bytes, EncryptionPurpose.DocumentContent(document.Id));

        db.KycDocuments.Add(document);
        await db.SaveChangesAsync(cancellationToken);
        await audit.LogAsync(userId, UploadedAuditAction, "KycDocument", document.Id.ToString(),
            $"{document.Kind} {document.ContentType} {document.SizeBytes} bytes", cancellationToken);

        return ToView(document);
    }

    public async Task<IReadOnlyList<KycDocumentView>> ListAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.KycDocuments.AsNoTracking()
            .Where(d => d.UserId == userId)
            .OrderByDescending(d => d.UploadedAt)
            .Select(d => new KycDocumentView
            {
                Id = d.Id,
                Kind = d.Kind,
                FileName = d.FileName,
                ContentType = d.ContentType,
                SizeBytes = d.SizeBytes,
                Sha256 = d.Sha256,
                UploadedAt = d.UploadedAt,
            })
            .ToListAsync(cancellationToken);

    public async Task<KycDocumentFile> DownloadAsync(Guid userId, Guid documentId, CancellationToken cancellationToken)
    {
        var document = await db.KycDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId && d.UserId == userId, cancellationToken)
            ?? throw new KycDocumentNotFoundException(documentId);

        return new KycDocumentFile(document.FileName, document.ContentType,
            encryptor.Decrypt(document.Content, EncryptionPurpose.DocumentContent(document.Id)));
    }

    /// <summary>Keeps only the name part and drops characters that could break a download header or a path.</summary>
    internal static string SafeFileName(string? fileName)
    {
        var name = Path.GetFileName((fileName ?? "").Replace('\\', '/'));
        var safe = new string(name.Where(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' or ' ').ToArray()).Trim();
        return string.IsNullOrEmpty(safe) ? "document" : safe.Length > 200 ? safe[^200..] : safe;
    }

    private static async Task<byte[]> ReadAtMostAsync(Stream content, long limit, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, cancellationToken)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length >= limit)
            {
                break;
            }
        }

        return buffer.ToArray();
    }

    private static KycDocumentView ToView(KycDocument d) => new()
    {
        Id = d.Id,
        Kind = d.Kind,
        FileName = d.FileName,
        ContentType = d.ContentType,
        SizeBytes = d.SizeBytes,
        Sha256 = d.Sha256,
        UploadedAt = d.UploadedAt,
    };
}
