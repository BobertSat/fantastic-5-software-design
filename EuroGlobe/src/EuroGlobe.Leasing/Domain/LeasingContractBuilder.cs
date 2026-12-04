using System.Globalization;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Leasing.Domain.Insurance;

namespace EuroGlobe.Leasing.Domain;

/// <summary>
/// Builder pattern (spec 6.4, Fig. 9): the lease is configured step by step, and <see cref="Build"/>
/// validates the whole configuration at once, prices it and returns a Draft contract.
/// </summary>
internal sealed class LeasingContractBuilder(LeasingOptions options, PaymentCalculator calculator, IClock clock)
{
    private Vehicle? _vehicle;
    private int? _termMonths;
    private int? _annualKm;
    private bool _insuranceSet;
    private BaseInsuranceType? _baseInsurance;
    private InsuranceAddOn[] _addOns = [];
    private decimal _downPayment;
    private Guid? _userId;
    private Guid? _accountId;

    public LeasingContractBuilder SetCar(Vehicle vehicle)
    {
        _vehicle = vehicle;
        return this;
    }

    public LeasingContractBuilder SetDurationMonths(int months)
    {
        _termMonths = months;
        return this;
    }

    public LeasingContractBuilder SetAnnualMileageLimit(int km)
    {
        _annualKm = km;
        return this;
    }

    public LeasingContractBuilder SetInsuranceOption(BaseInsuranceType? baseInsurance, params InsuranceAddOn[] addOns)
    {
        _insuranceSet = true;
        _baseInsurance = baseInsurance;
        _addOns = addOns ?? [];
        return this;
    }

    public LeasingContractBuilder SetDownPayment(decimal amount)
    {
        _downPayment = amount;
        return this;
    }

    public LeasingContractBuilder SetCustomer(Guid userId, Guid accountId)
    {
        _userId = userId;
        _accountId = accountId;
        return this;
    }

    public LeasingContract Build()
    {
        var errors = new Dictionary<string, List<string>>();

        if (_vehicle is null)
        {
            Add(errors, "vehicleId", "A car is required.");
        }

        var termOk = CheckAllowed(errors, "termMonths", _termMonths, options.AllowedTermMonths, "months");
        var kmOk = CheckAllowed(errors, "annualKm", _annualKm, options.AllowedAnnualKm, "km a year");

        if (!_insuranceSet || _baseInsurance is null)
        {
            Add(errors, "insurance", "Base insurance (FullKasko or Franchise) is mandatory.");
        }
        else if (!Enum.IsDefined(_baseInsurance.Value))
        {
            Add(errors, "insurance", $"Unknown base insurance '{_baseInsurance}'.");
        }

        if (_addOns.Any(a => !Enum.IsDefined(a)))
        {
            Add(errors, "insurance", "Unknown insurance add-on.");
        }

        CheckDownPayment(errors, termOk && kmOk);

        if (_userId is null || _accountId is null || _userId == Guid.Empty || _accountId == Guid.Empty)
        {
            Add(errors, "customer", "A customer and the account to pay from are required.");
        }

        if (errors.Count > 0)
        {
            throw new LeasingValidationException(errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));
        }

        var vehicle = _vehicle!;
        var term = _termMonths!.Value;
        var km = _annualKm!.Value;
        var addOns = _addOns.Distinct().ToHashSet();
        var insurance = ComposeInsurance(_baseInsurance!.Value, addOns);

        return new LeasingContract(
            _userId!.Value,
            _accountId!.Value,
            vehicle.Id,
            term,
            km,
            vehicle.Price,
            _downPayment,
            calculator.ResidualValue(vehicle.Price, term, km),
            _baseInsurance.Value,
            addOns.Contains(InsuranceAddOn.ExtendedWarranty),
            addOns.Contains(InsuranceAddOn.TravelCoverage),
            insurance.MonthlyPrice(),
            calculator.MonthlyFee(vehicle.Price, _downPayment, term, km, insurance),
            clock.UtcNow);
    }

    private IInsurancePackage ComposeInsurance(BaseInsuranceType baseInsurance, HashSet<InsuranceAddOn> addOns)
    {
        IInsurancePackage package = new BaseInsurance(baseInsurance, options.InsurancePrices);
        if (addOns.Contains(InsuranceAddOn.ExtendedWarranty))
        {
            package = new ExtendedWarranty(package, options.InsurancePrices);
        }

        if (addOns.Contains(InsuranceAddOn.TravelCoverage))
        {
            package = new TravelCoverage(package, options.InsurancePrices);
        }

        return package;
    }

    private void CheckDownPayment(Dictionary<string, List<string>> errors, bool canPrice)
    {
        if (_downPayment < 0)
        {
            Add(errors, "downPayment", "Down payment must not be negative.");
            return;
        }

        if (decimal.Round(_downPayment, 2) != _downPayment)
        {
            Add(errors, "downPayment", "Down payment must not have more than 2 decimal places.");
            return;
        }

        if (_vehicle is null)
        {
            return;
        }

        // Without a valid term and mileage there is no residual yet, so only the price is a known limit.
        var max = canPrice
            ? _vehicle.Price - calculator.ResidualValue(_vehicle.Price, _termMonths!.Value, _annualKm!.Value)
            : _vehicle.Price;
        if (_downPayment > max)
        {
            Add(errors, "downPayment", canPrice
                ? $"Down payment must be between 0 and {Money(max)} (vehicle price minus residual value)."
                : $"Down payment must be between 0 and {Money(max)} (vehicle price).");
        }
    }

    private static bool CheckAllowed(Dictionary<string, List<string>> errors, string key, int? value, List<int> allowed, string unit)
    {
        if (value is null)
        {
            Add(errors, key, "Required.");
            return false;
        }

        if (!allowed.Contains(value.Value))
        {
            Add(errors, key, $"Must be one of {string.Join(", ", allowed)} {unit}.");
            return false;
        }

        return true;
    }

    private static void Add(Dictionary<string, List<string>> errors, string key, string message)
    {
        if (!errors.TryGetValue(key, out var list))
        {
            errors[key] = list = [];
        }

        list.Add(message);
    }

    private static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}
