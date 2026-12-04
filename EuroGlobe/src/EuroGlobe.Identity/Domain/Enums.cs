namespace EuroGlobe.Identity.Domain;

/// <summary>The three registration tracks (spec §2.1 Must 1, SCR-01A/B/C; Fig. 15 <c>User.legal_type</c>).</summary>
public enum LegalType
{
    Local,
    Foreign,
    Business,
}

/// <summary>
/// Fig. 15 <c>User.kyc_status</c>. Registration leaves a user <see cref="Pending"/> (Table 8.1); finishing the
/// 2FA setup (SCR-02) makes them <see cref="Verified"/> (ADR-S003).
/// </summary>
public enum KycStatus
{
    Pending,
    Verified,
    Rejected,
}

public enum DocumentType
{
    IdCard,
    Passport,
    ResidencePermit,
    RegistryExtract,
}

/// <summary>SCR-01B: "( ) Erasmus Student ( ) Resident".</summary>
public enum ResidentStatus
{
    ErasmusStudent,
    Resident,
}
