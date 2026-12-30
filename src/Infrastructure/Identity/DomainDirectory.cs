// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Formats.Asn1;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Aftory.Domain.Time;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Aftory.Infrastructure.Identity;

public sealed record DomainController(string Host, int Port)
{
    public override string ToString() => $"{Host}:{Port}";
}

/// <summary>Settings under "Authentication:Domain": the Windows domain (Active Directory) whose accounts may sign in (PSCP-156).</summary>
public sealed class DomainOptions
{
    public const int LdapsPort = 636;

    /// <summary>The DNS name of the domain, for example firma.local. Empty: no domain.</summary>
    public string Name { get; init; } = "";

    /// <summary>Domain controllers in the order to try them. By default the domain's own name, which its DNS points at all of them.</summary>
    public IReadOnlyList<DomainController> Controllers { get; init; } = [];

    /// <summary>For one controller to connect and answer; the next one is tried after that.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>Tests only: an authority to trust instead of the system's.</summary>
    internal X509Certificate2? TrustedRoot { get; init; }

    public bool Enabled => Name.Length > 0;

    public static DomainOptions From(IConfiguration configuration)
    {
        var section = configuration.GetSection("Authentication:Domain");
        var name = section["Name"]?.Trim().TrimEnd('.').ToLowerInvariant() ?? "";
        if (name.Length == 0)
        {
            return new DomainOptions();
        }

        if (Uri.CheckHostName(name) != UriHostNameType.Dns)
        {
            throw new InvalidOperationException("Authentication:Domain:Name is not a domain name. Give its DNS name, for example firma.local.");
        }

        var controllers = (section["Controllers"] ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Controller).ToList();
        return new DomainOptions { Name = name, Controllers = controllers.Count > 0 ? controllers : [new DomainController(name, LdapsPort)] };
    }

    /// <summary>"dc1.firma.local", "dc1.firma.local:3269" or "ldaps://dc1.firma.local". Anything that would go without TLS is refused.</summary>
    private static DomainController Controller(string value)
    {
        var address = value.Contains("://", StringComparison.Ordinal) ? value : $"ldaps://{value}";
        return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == "ldaps" && uri.Host.Length > 0 && uri.AbsolutePath is "" or "/"
            ? new DomainController(uri.Host, uri.Port > 0 ? uri.Port : LdapsPort)
            : throw new InvalidOperationException($"Authentication:Domain:Controllers: \"{value}\" is not a server name. Aftory reaches the domain only over LDAPS.");
    }
}

/// <summary>A person the domain has just confirmed. <see cref="Id"/> is the account's objectGUID, which survives a new name or address.</summary>
public sealed record DomainPerson(Guid Id, string Account, string? DisplayName, string? Email, IReadOnlyList<string> Groups);

public enum DomainAnswer
{
    Confirmed,
    Refused,

    /// <summary>Too many wrong passwords for this name lately; the domain was not asked, so that it does not lock the account.</summary>
    Waiting,

    /// <summary>No domain controller answered properly. Says nothing about the password.</summary>
    Unavailable,
}

public sealed record DomainCheck(DomainAnswer Answer, DomainPerson? Person = null);

/// <summary>
/// Asks the Windows domain whether a name and password are right, and who that is. Aftory has no account of its own in the
/// domain: it signs in as the person, reads that person's entry and groups, and forgets the password (docs/105 §6).
/// </summary>
public sealed partial class DomainDirectory(DomainOptions options, IClock clock, ILogger<DomainDirectory> logger)
{
    /// <summary>"Member of, also through other groups" (LDAP_MATCHING_RULE_IN_CHAIN).</summary>
    private const string InChain = "1.2.840.113556.1.4.1941";

    private readonly DomainAttempts _attempts = new();

    public DomainOptions Options => options;

    public bool Enabled => options.Enabled;

    /// <summary>What to send to the domain for what the person typed: "jan", "jan@firma.local" or "FIRMA\jan". Null when it can be none of them.</summary>
    internal static string? BindName(string? login, string domain)
    {
        var value = login?.Trim();
        if (value is not { Length: > 0 and <= 256 } || value.Any(char.IsControl) || value.Count(c => c == '\\') > 1)
        {
            return null;
        }

        return value.Contains('@', StringComparison.Ordinal) || value.Contains('\\', StringComparison.Ordinal) ? value : $"{value}@{domain}";
    }

    public async Task<DomainCheck> CheckAsync(string? login, string? password, CancellationToken ct)
    {
        if (!Enabled || BindName(login, options.Name) is not { } name || password is not { Length: > 0 and <= 512 })
        {
            return new DomainCheck(DomainAnswer.Refused);
        }

        var key = DomainAttempts.Key(name);
        if (!_attempts.Begin(key, clock.UtcNow))
        {
            return new DomainCheck(DomainAnswer.Waiting);
        }

        foreach (var controller in options.Controllers)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(options.Timeout);
            try
            {
                var asked = await AskAsync(controller, name, password, limit.Token);
                if (asked is not var (person, principalName))
                {
                    return new DomainCheck(DomainAnswer.Refused);
                }

                _attempts.Succeeded(key);
                foreach (var other in new[] { name, principalName })
                {
                    _attempts.Same(DomainAttempts.Key(other ?? name), DomainAttempts.Key(person.Account));
                }

                return new DomainCheck(DomainAnswer.Confirmed, person);
            }
            catch (Exception e) when (IsConnectionProblem(e) && !ct.IsCancellationRequested)
            {
                LogUnavailable(logger, controller, Explain(e));
            }
        }

        // Nobody looked at the password, so this was no wrong attempt.
        _attempts.TakeBack(key);
        return new DomainCheck(DomainAnswer.Unavailable);
    }

    /// <summary>For the operator (aftoryctl domain-check): whether each controller can be reached, trusted and serves this domain. Needs no password.</summary>
    public async Task<IReadOnlyList<(DomainController Controller, string? Problem)>> ProbeAsync(CancellationToken ct)
    {
        var results = new List<(DomainController, string?)>();
        foreach (var controller in options.Controllers)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(options.Timeout);
            try
            {
                await using var ldap = await LdapConnection.ConnectAsync(controller.Host, controller.Port, options.TrustedRoot, limit.Token);
                var root = await RootAsync(ldap, limit.Token);
                var served = DnsName(root.DomainName);
                results.Add((controller, served == options.Name ? null : $"serves the domain {served}, not {options.Name}"));
            }
            catch (Exception e) when (IsConnectionProblem(e) && !ct.IsCancellationRequested)
            {
                results.Add((controller, Explain(e)));
            }
        }

        return results;
    }

    private async Task<(DomainPerson Person, string? PrincipalName)?> AskAsync(DomainController controller, string name, string password, CancellationToken ct)
    {
        await using var ldap = await LdapConnection.ConnectAsync(controller.Host, controller.Port, options.TrustedRoot, ct);
        if (!await ldap.BindAsync(name, password, ct))
        {
            return null;
        }

        // Who this is comes from the domain, not from what was typed: two accounts can share the text of a login.
        var whoAmI = await ldap.WhoAmIAsync(ct);
        if (whoAmI is null || !whoAmI.StartsWith("u:", StringComparison.Ordinal) || whoAmI[2..].Split('\\') is not [{ Length: > 0 } netBios, { Length: > 0 } account])
        {
            throw new LdapException("The directory does not say who is signed in the way Active Directory does.");
        }

        var root = await RootAsync(ldap, ct);
        // A trusted domain's accounts can sign in at this controller too; the same short name here is somebody else.
        var own = await ldap.SearchAsync($"CN=Partitions,{root.Configuration}", wholeSubtree: true, LdapFilter.And(LdapFilter.Equal("nCName", root.DomainName),
            LdapFilter.Equal("nETBIOSName", netBios)), ["nETBIOSName"], 1, ct);
        if (own.Count == 0)
        {
            LogOtherDomain(logger, controller);
            return null;
        }

        var found = await ldap.SearchAsync(root.DomainName, wholeSubtree: true, LdapFilter.And(LdapFilter.Equal("objectClass", "user"), LdapFilter.Equal("sAMAccountName", account)),
            ["objectGUID", "displayName", "mail", "userPrincipalName"], 2, ct);
        if (found is not [var entry] || entry.Bytes("objectGUID") is not { Length: 16 } guid)
        {
            throw new LdapException("The directory does not show the person their own entry.");
        }

        var groups = await ldap.SearchAsync(root.DomainName, wholeSubtree: true, LdapFilter.And(LdapFilter.Equal("objectClass", "group"),
            LdapFilter.Matching(InChain, "member", entry.DistinguishedName)), ["sAMAccountName"], 1000, ct);
        return (new DomainPerson(new Guid(guid), $"{netBios}\\{account}", entry.Text("displayName"), entry.Text("mail"),
            [.. groups.Select(g => g.Text("sAMAccountName")).OfType<string>()]), entry.Text("userPrincipalName"));
    }

    private static async Task<(string DomainName, string Configuration)> RootAsync(LdapConnection ldap, CancellationToken ct)
    {
        var root = await ldap.ReadAsync("", ["defaultNamingContext", "configurationNamingContext"], ct);
        return root is [var entry] && entry.Text("defaultNamingContext") is { } domain && entry.Text("configurationNamingContext") is { } configuration
            ? (domain, configuration)
            : throw new LdapException("This server is not an Active Directory domain controller.");
    }

    /// <summary>"DC=firma,DC=local" as firma.local.</summary>
    private static string DnsName(string distinguishedName) =>
        string.Join('.', distinguishedName.Split(',').Select(p => p.Trim()).Where(p => p.StartsWith("DC=", StringComparison.OrdinalIgnoreCase)).Select(p => p[3..])).ToLowerInvariant();

    private static bool IsConnectionProblem(Exception e) =>
        e is SocketException or IOException or AuthenticationException or OperationCanceledException or LdapException or AsnContentException;

    private static string Explain(Exception e) => e switch
    {
        SocketException s => s.SocketErrorCode is SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData ? "the name is not known to DNS" : $"no connection ({s.SocketErrorCode})",
        AuthenticationException a => $"the certificate is not accepted: {a.Message}",
        OperationCanceledException => "no answer in time",
        AsnContentException => "malformed answer",
        _ => e.Message,
    };

    // The person's name stays out of the log (docs/07 §4); which server failed and why is what an operator needs.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Domain controller {Controller} could not check a sign-in: {Problem}")]
    private static partial void LogUnavailable(ILogger logger, DomainController controller, string problem);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in at domain controller {Controller} refused: the account belongs to another domain")]
    private static partial void LogOtherDomain(ILogger logger, DomainController controller);
}

/// <summary>
/// Wrong passwords per name, so that guessing through Aftory cannot lock somebody's Windows account: four in a quarter of
/// an hour. A person can have two names in the domain, the short one and the one before the @. Until their first sign-in Aftory does
/// not know that both are theirs, and even then twice four stays below the domain policy's usual ten. Kept in memory: a restart
/// forgives, and the domain still counts itself.
/// </summary>
internal sealed class DomainAttempts
{
    public const int Limit = 4;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private const int MaxNames = 20_000;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, (int Count, DateTimeOffset Since)> _names = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _same = new(StringComparer.Ordinal);

    /// <summary>One person whichever way the login was written: jan, JAN@firma.local, FIRMA\jan.</summary>
    public static string Key(string bindName)
    {
        var name = bindName[(bindName.IndexOf('\\', StringComparison.Ordinal) + 1)..];
        var at = name.IndexOf('@', StringComparison.Ordinal);
        return (at > 0 ? name[..at] : name).ToLowerInvariant();
    }

    /// <summary>The domain has just shown that both names are one person's: from now on they share their attempts.</summary>
    public void Same(string name, string account)
    {
        lock (_lock)
        {
            if (name != account && (_same.Count < MaxNames || _same.ContainsKey(name)))
            {
                _same[name] = account;
            }
        }
    }

    private string One(string key) => _same.GetValueOrDefault(key, key);

    /// <summary>Counts an attempt before the domain is asked, so attempts sent at once cannot slip past the limit.</summary>
    public bool Begin(string key, DateTimeOffset now)
    {
        lock (_lock)
        {
            key = One(key);
            if (_names.Count >= MaxNames)
            {
                foreach (var old in _names.Where(n => now - n.Value.Since >= Window).Select(n => n.Key).ToList())
                {
                    _names.Remove(old);
                }
            }

            var entry = _names.TryGetValue(key, out var known) && now - known.Since < Window ? known : (Count: 0, Since: now);
            // Full of fresh names: somebody is trying many of them, so new ones wait as well.
            if (entry.Count >= Limit || (_names.Count >= MaxNames && !_names.ContainsKey(key)))
            {
                return false;
            }

            _names[key] = (entry.Count + 1, entry.Since);
            return true;
        }
    }

    public void TakeBack(string key)
    {
        lock (_lock)
        {
            key = One(key);
            if (_names.TryGetValue(key, out var entry))
            {
                _names[key] = (Math.Max(0, entry.Count - 1), entry.Since);
            }
        }
    }

    public void Succeeded(string key)
    {
        lock (_lock)
        {
            _names.Remove(One(key));
        }
    }
}
