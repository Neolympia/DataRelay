using DataRelay.Engine.Validation;

namespace DataRelay.WebStudio.Stations;

// Unchecked names the procedures the database gave no signature for, in the
// order the station first calls them: every one when the provider offers no
// signatures (Offered false), those it did not answer about otherwise.
public sealed record SignatureCheckResult(
    IReadOnlyList<ConfigurationError> Errors,
    IReadOnlyList<ConfigurationError> Warnings,
    IReadOnlyList<string> Unchecked,
    bool Offered);
