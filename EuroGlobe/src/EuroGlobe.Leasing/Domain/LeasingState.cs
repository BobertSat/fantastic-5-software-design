namespace EuroGlobe.Leasing.Domain;

/// <summary>Lifecycle of a leasing contract (ADR-L001). Serialized and stored by name.</summary>
public enum LeasingState
{
    Draft,
    Active,
    Rejected,
    Closed,
}
