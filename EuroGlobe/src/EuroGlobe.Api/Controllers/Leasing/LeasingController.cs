using EuroGlobe.Leasing.Application;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Leasing;

[ApiController]
[Route("api/leasing")]
[LeasingExceptionFilter]
public sealed class LeasingController(ILeasingService leasing) : ControllerBase
{
    [HttpGet("vehicles")]
    [ProducesResponseType<IReadOnlyList<VehicleResponse>>(StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<VehicleResponse>> GetVehicles(CancellationToken cancellationToken) =>
        (await leasing.GetCatalogAsync(cancellationToken)).Select(VehicleResponse.From).ToList();

    [HttpPost]
    [ProducesResponseType<LeasingContractResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<LeasingContractResponse>> Create(CreateLeasingRequest request, CancellationToken cancellationToken)
    {
        var contract = await leasing.CreateQuoteAsync(request.ToQuote(), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = contract.Id }, LeasingContractResponse.From(contract));
    }

    [HttpPost("{id:guid}/approve")]
    [ProducesResponseType<ApprovalResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ApprovalResponse> Approve(Guid id, ApproveLeasingRequest request, CancellationToken cancellationToken) =>
        ApprovalResponse.From(await leasing.ApproveAsync(id, request.TotpCode ?? "", cancellationToken));

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<LeasingContractResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IReadOnlyList<LeasingContractResponse>> GetMine(CancellationToken cancellationToken) =>
        (await leasing.GetMyContractsAsync(cancellationToken)).Select(LeasingContractResponse.From).ToList();

    [HttpGet("{id:guid}")]
    [ProducesResponseType<LeasingContractResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<LeasingContractResponse> Get(Guid id, CancellationToken cancellationToken) =>
        LeasingContractResponse.From(await leasing.GetAsync(id, cancellationToken));
}
