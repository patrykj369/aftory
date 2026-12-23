// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Aftory.Domain.Licensing;
using Aftory.Infrastructure.Licensing;
using LicenseCli = Aftory.LicenseTool.Cli;

namespace Aftory.UnitTests;

/// <summary>PSCP-113 (docs/91): the licence key format, the limit with its 90 days, and the owner's issuing tool.</summary>
public sealed class LicenseTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aftory-license-");
    private readonly ECDsa _owner = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public void Dispose()
    {
        _owner.Dispose();
        _dir.Delete(recursive: true);
    }

    private string P(string name) => Path.Combine(_dir.FullName, name);

    private string OwnerPem => _owner.ExportSubjectPublicKeyInfoPem();

    private static LicenseTerms Terms(int installations = 50, string validUntil = "2028-03-09", string? number = null) =>
        new(number ?? LicenseKey.NewNumber(), "Przykładowa Firma sp. z o.o.", installations, DateOnly.Parse(validUntil, System.Globalization.CultureInfo.InvariantCulture), Now);

    [Fact]
    public void A_signed_key_gives_back_its_terms_also_after_an_e_mail_wrapped_it()
    {
        var terms = Terms();
        var key = LicenseKey.Sign(terms, _owner);

        Assert.True(LicenseKey.TryRead(key, [OwnerPem], out var read));
        Assert.Equal(terms, read);

        var wrapped = "  " + string.Join("\r\n ", key.Chunk(60).Select(c => new string(c))) + "\n";
        Assert.False(LicenseKey.TryRead(wrapped, [OwnerPem], out _));
        Assert.True(LicenseKey.TryRead(LicenseKey.Tidy(wrapped), [OwnerPem], out _));
    }

    [Fact]
    public void A_key_signed_by_somebody_else_or_changed_anywhere_is_not_a_key()
    {
        var key = LicenseKey.Sign(Terms(), _owner);
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.False(LicenseKey.TryRead(LicenseKey.Sign(Terms(), stranger), [OwnerPem], out _));
        Assert.False(LicenseKey.TryRead(key, [], out _));
        Assert.True(LicenseKey.TryRead(key, [stranger.ExportSubjectPublicKeyInfoPem(), OwnerPem], out _)); // while the owner replaces a key

        // More installations, with the old signature.
        var parts = key.Split('.');
        var more = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(parts[1])).Replace("\"installations\":50", "\"installations\":5000", StringComparison.Ordinal);
        Assert.Contains("5000", more, StringComparison.Ordinal);
        Assert.False(LicenseKey.TryRead($"{parts[0]}.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(more))}.{parts[2]}", [OwnerPem], out _));

        // Any single character. (The last one holds padding bits that say nothing.)
        for (var i = 0; i < key.Length - 1; i++)
        {
            Assert.False(LicenseKey.TryRead(key[..i] + (key[i] == 'A' ? 'B' : 'A') + key[(i + 1)..], [OwnerPem], out _));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("aftory-license-v1")]
    [InlineData("aftory-license-v1..")]
    [InlineData("aftory-license-v1.e30.e30")]
    [InlineData("aftory-license-v1.%%.%%")]
    [InlineData("aftory-license-v1.e30.e30.e30")]
    public void Text_that_is_no_key_is_refused(string? text) => Assert.False(LicenseKey.TryRead(text, [OwnerPem], out _));

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("""{"number":"AFT-0000-0000-0000-0000","company":"A","installations":0,"validUntil":"2028-01-01","issuedAt":"2027-01-01T00:00:00Z"}""")]
    [InlineData("""{"number":"1","company":"A","installations":5,"validUntil":"2028-01-01","issuedAt":"2027-01-01T00:00:00Z"}""")]
    [InlineData("""{"number":"AFT-0000-0000-0000-0000","installations":5,"validUntil":"2028-01-01","issuedAt":"2027-01-01T00:00:00Z"}""")]
    public void Even_the_owners_signature_does_not_make_nonsense_a_licence(string payload)
    {
        var signed = $"{LicenseKey.Prefix}.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payload))}";
        var signature = _owner.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        Assert.False(LicenseKey.TryRead($"{signed}.{Base64Url.EncodeToString(signature)}", [OwnerPem], out _));
    }

    [Fact]
    public void Terms_the_format_does_not_allow_are_not_signed()
    {
        Assert.Throws<ArgumentException>(() => LicenseKey.Sign(Terms(0), _owner));
        Assert.Throws<ArgumentException>(() => LicenseKey.Sign(Terms(number: "AFT-1"), _owner));
        Assert.Throws<ArgumentException>(() => LicenseKey.Sign(Terms() with { Company = " " }, _owner));
        Assert.Throws<ArgumentException>(() => LicenseKey.Sign(Terms() with { Company = "A\nB" }, _owner));
    }

    [Fact]
    public void Licence_numbers_are_random_and_readable()
    {
        var numbers = Enumerable.Range(0, 200).Select(_ => LicenseKey.NewNumber()).ToList();
        Assert.Equal(200, numbers.Distinct().Count());
        Assert.All(numbers, n => Assert.True(LicenseKey.IsNumber(n), n));
        Assert.False(LicenseKey.IsNumber("AFT-IIII-0000-0000-0000"));
    }

    [Fact]
    public void The_last_day_belongs_to_the_licence()
    {
        var terms = Terms(validUntil: "2027-03-31");
        Assert.False(terms.IsExpired(new(2027, 3, 31, 23, 59, 59, TimeSpan.Zero)));
        Assert.True(terms.IsExpired(new(2027, 4, 1, 0, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Without_a_key_ten_installations_are_covered_and_the_eleventh_starts_90_days()
    {
        LicenseStanding At(int active, int? daysOver = null) =>
            LicenseRules.Evaluate(true, null, false, active, daysOver is { } d ? Now.AddDays(-d) : null, Now);

        Assert.Equal((LicenseStatus.WithinLimit, (int?)10), (At(10).Status, At(10).Limit));
        Assert.Equal((LicenseStatus.OverLimit, (DateTimeOffset?)Now.AddDays(90)), (At(11).Status, At(11).BlocksAt));
        Assert.Equal(LicenseStatus.OverLimit, At(11, 89).Status);
        Assert.True(At(500, 89).AllowsAdding);
        Assert.Equal(LicenseStatus.Blocked, At(11, 90).Status);
        Assert.False(At(11, 90).AllowsAdding);
        // Back within the limit: the 90 days are forgotten.
        Assert.Equal((LicenseStatus.WithinLimit, (DateTimeOffset?)null), (At(10, 200).Status, At(10, 200).OverSince));
    }

    [Fact]
    public void A_key_raises_the_limit_until_its_last_day_and_then_the_free_limit_applies_again()
    {
        LicenseStanding At(LicenseTerms key, int active, DateTimeOffset now, DateTimeOffset? since = null) =>
            LicenseRules.Evaluate(true, key, false, active, since, now);
        var key = Terms(50, "2027-03-31");
        var after = key.EndsAt;

        Assert.Equal((LicenseStatus.WithinLimit, (int?)50, false), (At(key, 50, Now).Status, At(key, 50, Now).Limit, At(key, 50, Now).Expired));
        Assert.Equal(LicenseStatus.OverLimit, At(key, 51, Now).Status);
        Assert.Equal((LicenseStatus.WithinLimit, (int?)10, true), (At(key, 10, after).Status, At(key, 10, after).Limit, At(key, 10, after).Expired));
        Assert.Equal((LicenseStatus.OverLimit, (DateTimeOffset?)after.AddDays(90)), (At(key, 45, after).Status, At(key, 45, after).BlocksAt));
        Assert.Equal(LicenseStatus.Blocked, At(key, 45, after.AddDays(90), after).Status);
        // A small licence never covers less than the free terms.
        Assert.Equal(10, At(Terms(3), 5, Now).Limit);
    }

    [Fact]
    public void Non_commercial_use_and_a_build_that_cannot_check_have_no_limit()
    {
        var declared = LicenseRules.Evaluate(true, null, true, 5000, Now.AddDays(-400), Now);
        var unchecked_ = LicenseRules.Evaluate(false, null, false, 5000, Now.AddDays(-400), Now);

        Assert.Equal((LicenseStatus.NonCommercial, (int?)null, true), (declared.Status, declared.Limit, declared.AllowsAdding));
        Assert.Equal((LicenseStatus.NotChecked, (int?)null, true), (unchecked_.Status, unchecked_.Limit, unchecked_.AllowsAdding));
    }

    [Fact]
    public void What_this_build_trusts_is_usable()
    {
        foreach (var pem in LicenseTrust.ThisBuild.OwnerPublicKeys)
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(pem);
            Assert.Equal(256, key.KeySize);
            Assert.ThrowsAny<CryptographicException>(() => key.ExportPkcs8PrivateKey()); // the public half only
        }

        Assert.True(LicenseTrust.ThisBuild.RenewalUrl is null or { Scheme: "https", UserInfo: "", Query: "" });
    }

    private static (int Exit, string Output, string Error) Tool(string? passphrase, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        return (LicenseCli.Run(args, output, error, _ => passphrase, () => Now), output.ToString(), error.ToString());
    }

    private const string Passphrase = "synthetic words for a test";

    [Fact]
    public void The_owner_makes_a_key_pair_issues_a_licence_and_extends_it()
    {
        Assert.Equal(0, Tool(Passphrase, "keygen", "--out-private", P("owner.pem"), "--out-public", P("owner.pub.pem")).Exit);
        Assert.Contains("ENCRYPTED", File.ReadAllText(P("owner.pem")), StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(P("owner.pem")));
        }

        var pub = File.ReadAllText(P("owner.pub.pem"));
        string[] issue = ["issue", "--key", P("owner.pem"), "--company", "Firma A", "--installations", "200", "--valid-until", "2027-04-10"];
        var first = Tool(Passphrase, issue);
        Assert.Equal(0, first.Exit);
        Assert.True(LicenseKey.TryRead(first.Output.Trim(), [pub], out var terms));
        Assert.Equal(("Firma A", 200, new DateOnly(2027, 4, 10), Now), (terms.Company, terms.Installations, terms.ValidUntil, terms.IssuedAt));

        var next = Tool(Passphrase, [.. issue, "--number", terms.Number]);
        Assert.True(LicenseKey.TryRead(next.Output.Trim(), [pub], out var extended));
        Assert.Equal(terms.Number, extended.Number);

        File.WriteAllText(P("key.txt"), first.Output);
        var shown = Tool(null, "show", "--public", P("owner.pub.pem"), "--license", P("key.txt"));
        Assert.Equal(0, shown.Exit);
        Assert.Contains("Firma A", shown.Output, StringComparison.Ordinal);
        Assert.EndsWith("valid", shown.Output.Trim(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_tool_overwrites_nothing_and_says_what_it_refuses()
    {
        string[] keygen = ["keygen", "--out-private", P("owner.pem"), "--out-public", P("owner.pub.pem")];
        Assert.Equal(3, Tool("short", keygen).Exit);
        Assert.False(File.Exists(P("owner.pem")));
        Assert.Equal(0, Tool(Passphrase, keygen).Exit);
        var before = File.ReadAllText(P("owner.pem"));
        Assert.Equal(3, Tool(Passphrase, keygen).Exit);
        Assert.Equal(before, File.ReadAllText(P("owner.pem")));

        string[] Issue(string until, string installations = "50") =>
            ["issue", "--key", P("owner.pem"), "--company", "Firma A", "--installations", installations, "--valid-until", until];
        Assert.Equal((3, ""), (Tool("another passphrase", Issue("2028-01-01")).Exit, Tool("another passphrase", Issue("2028-01-01")).Output));
        Assert.Equal(3, Tool(Passphrase, Issue("2027-03-09")).Exit);
        Assert.Equal(3, Tool(Passphrase, Issue("2028-01-01", "0")).Exit);
        Assert.Equal(2, Tool(Passphrase, Issue("tomorrow")).Exit);
        Assert.Equal(2, Tool(Passphrase, "issue", "--key").Exit);
        Assert.Equal(2, Tool(Passphrase).Exit);

        File.WriteAllText(P("key.txt"), LicenseKey.Sign(Terms(), _owner)); // another owner's licence
        Assert.Equal(3, Tool(null, "show", "--public", P("owner.pub.pem"), "--license", P("key.txt")).Exit);
    }
}
