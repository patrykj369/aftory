// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Infrastructure.Licensing;

/// <summary>
/// Whom this build believes about licences and where it asks for a newer key (docs/91 §4). Part of the build and not a
/// setting: an operator cannot point it elsewhere by accident, and nobody can by changing the environment.
/// </summary>
/// <param name="OwnerPublicKeys">Public keys of the owner of Aftory in PEM. More than one while a key is being replaced.</param>
/// <param name="RenewalUrl">The one HTTPS address the daily renewal asks; null when this build knows none.</param>
public sealed record LicenseTrust(IReadOnlyList<string> OwnerPublicKeys, Uri? RenewalUrl)
{
    /// <summary>
    /// The owner makes the key pair with <c>aftory-license keygen</c> and puts the public half here before the first release.
    /// Until then keys cannot be checked, so nothing is limited either. The address comes with the renewal service (PSCP-114).
    /// </summary>
    public static readonly LicenseTrust ThisBuild = new([], null);

    /// <summary>A build without an owner key cannot tell a licence from a forgery, so it must not limit anyone.</summary>
    public bool CanCheck => OwnerPublicKeys.Count > 0;
}
