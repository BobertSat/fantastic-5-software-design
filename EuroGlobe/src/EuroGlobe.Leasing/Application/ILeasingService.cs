namespace EuroGlobe.Leasing.Application;

public interface ILeasingService
{
    Task<IReadOnlyList<VehicleView>> GetCatalogAsync(CancellationToken cancellationToken = default);

    Task<LeasingContractView> CreateQuoteAsync(LeasingQuoteRequest request, CancellationToken cancellationToken = default);

    Task<ApprovalResultView> ApproveAsync(Guid contractId, string totpCode, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LeasingContractView>> GetMyContractsAsync(CancellationToken cancellationToken = default);

    Task<LeasingContractView> GetAsync(Guid contractId, CancellationToken cancellationToken = default);
}
