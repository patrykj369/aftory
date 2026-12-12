// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Reflection;

namespace Aftory.Infrastructure.Platform;

/// <summary>
/// The version this build carries (PSCP-081). A release build gets it from the bundle: scripts/release.sh passes the
/// release version and commit to the image build, which publishes with them; a development build shows the version of
/// Directory.Build.props. Nothing asks the internet which version is current.
/// </summary>
public static class AftoryVersion
{
    private static readonly string Informational =
        typeof(AftoryVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    /// <summary>Semantic version without build metadata, for example 0.2.0 or 0.2.0-rc.1.</summary>
    public static string Current { get; } = Truncate(Informational.Split('+')[0]);

    /// <summary>The source commit (short or full hash) when the build knew it; null otherwise.</summary>
    public static string? Revision { get; } = Informational.Split('+') is [_, var rev, ..] && rev.Length > 0 ? Truncate(rev) : null;

    private static string Truncate(string value) => value.Length <= 64 ? value : value[..64];
}
