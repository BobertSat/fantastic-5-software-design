using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Documents;
using EuroGlobe.Identity.Domain;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Identity;

/// <summary>KYC document upload for the signed-in user (SCR-01A/B/C "Upload ID / Passport"; ADR-S007).</summary>
[Route("api/users/me/documents")]
public sealed class DocumentsController(ICurrentUser currentUser, IKycDocumentService documents) : IdentityControllerBase
{
    /// <summary>
    /// <c>multipart/form-data</c> with <c>kind</c> and <c>file</c> (PDF, JPG or PNG, at most 5 MB). The type is
    /// checked from the file's content; the file is stored encrypted.
    /// </summary>
    [HttpPost]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [ProducesResponseType<KycDocumentView>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Upload([FromForm] KycDocumentKind? kind, IFormFile? file, CancellationToken cancellationToken)
    {
        var userId = RequireUser();
        await using var content = file?.OpenReadStream() ?? Stream.Null;
        var document = await documents.UploadAsync(userId, kind, file?.FileName, content, cancellationToken);
        return CreatedAtAction(nameof(Download), new { id = document.Id }, document);
    }

    /// <summary>The caller's documents (metadata only), newest first.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<KycDocumentView>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<IReadOnlyList<KycDocumentView>> List(CancellationToken cancellationToken) => documents.ListAsync(RequireUser(), cancellationToken);

    /// <summary>Downloads one of the caller's files, decrypted.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Download(Guid id, CancellationToken cancellationToken)
    {
        var file = await documents.DownloadAsync(RequireUser(), id, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    private Guid RequireUser() => currentUser.UserId ?? throw new IdentityUnauthenticatedException();
}
