namespace EuroGlobe.Leasing.Domain.Insurance;

/// <summary>
/// Decorator pattern (spec traceability table, supplemental insurance): an add-on wraps any package
/// and adds its own price and description, so add-ons combine freely without a class per combination.
/// </summary>
internal abstract class InsuranceDecorator(IInsurancePackage inner) : IInsurancePackage
{
    protected IInsurancePackage Inner { get; } = inner ?? throw new ArgumentNullException(nameof(inner));

    public virtual decimal MonthlyPrice() => Inner.MonthlyPrice();

    public virtual string Describe() => Inner.Describe();
}
