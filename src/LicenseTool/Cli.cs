// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Aftory.Domain.Licensing;

namespace Aftory.LicenseTool;

/// <summary>
/// Command line of aftory-license, separate from Main so tests run it with their own passphrase, clock and output. The private
/// key exists only in the file the owner chose, encrypted with a passphrase that is asked for and never taken from arguments.
/// </summary>
public static class Cli
{
    public const string Usage = """
        usage:
          aftory-license keygen --out-private <file> --out-public <file>
          aftory-license issue --key <private.pem> --company <name> --installations <n> --valid-until <yyyy-mm-dd>
                               [--number <licence number to extend>]
          aftory-license show --public <public.pem> --license <key or file>
        keygen makes the owner's key pair: keep the private file outside the repository, with a copy in a second safe place.
        The public file goes into src/Infrastructure/Licensing/LicenseTrust.cs before a release.
        issue prints a licence key for one company. Without --number it is a new licence; with it, the next key of that one.
        show checks a key and prints what it says.
        exit codes: 0 done, 2 usage, 3 refused
        """;

    public const int MinPassphrase = 12;

    private static readonly PbeParameters Encryption = new(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000);

    public static int Run(string[] args, TextWriter output, TextWriter error, Func<string, string?> askPassphrase, Func<DateTimeOffset> clock)
    {
        var options = Options(args);
        try
        {
            switch (args.FirstOrDefault())
            {
                case "keygen" when Has(options, ["out-private", "out-public"]):
                    KeyGen(options!["out-private"], options["out-public"], askPassphrase);
                    output.WriteLine("Key pair written. Without the private file no licence can be issued or extended: copy it to a second safe place now.");
                    return 0;
                case "issue" when Has(options, ["key", "company", "installations", "valid-until"], "number")
                    && int.TryParse(options!["installations"], NumberStyles.None, CultureInfo.InvariantCulture, out var installations)
                    && DateOnly.TryParseExact(options["valid-until"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var validUntil):
                    var now = clock();
                    var terms = new LicenseTerms(options.GetValueOrDefault("number") ?? LicenseKey.NewNumber(), options["company"], installations, validUntil,
                        now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond)));
                    if (LicenseKey.Problem(terms) is { } problem)
                    {
                        throw new Refused(problem);
                    }

                    if (terms.IsExpired(now))
                    {
                        throw new Refused("The last day is already over.");
                    }

                    using (var key = PrivateKey(options["key"], askPassphrase))
                    {
                        Print(terms, error);
                        output.WriteLine(LicenseKey.Sign(terms, key));
                    }

                    return 0;
                case "show" when Has(options, ["public", "license"]):
                    var given = options!["license"];
                    var text = LicenseKey.Tidy(File.Exists(given) ? File.ReadAllText(given) : given);
                    if (!LicenseKey.TryRead(text, [PublicKey(options["public"])], out var read))
                    {
                        throw new Refused("Not a licence key signed with this key.");
                    }

                    Print(read, output);
                    output.WriteLine(read.IsExpired(clock()) ? "expired" : "valid");
                    return 0;
                default:
                    error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (Exception ex) when (ex is Refused or IOException or UnauthorizedAccessException)
        {
            error.WriteLine(ex.Message);
            return 3;
        }
    }

    /// <summary>Reads a passphrase without showing it; from a pipe when the input is redirected.</summary>
    public static string? AskOnConsole(string prompt)
    {
        if (Console.IsInputRedirected)
        {
            return Console.ReadLine();
        }

        Console.Error.Write(prompt);
        var typed = new StringBuilder();
        while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } key)
        {
            if (key.Key == ConsoleKey.Backspace)
            {
                typed.Length = Math.Max(0, typed.Length - 1);
            }
            else if (!char.IsControl(key.KeyChar))
            {
                typed.Append(key.KeyChar);
            }
        }

        Console.Error.WriteLine();
        return typed.ToString();
    }

    private static void KeyGen(string privateFile, string publicFile, Func<string, string?> ask)
    {
        // Look before asking and writing: half a pair, or a key written over the only copy of another one, cannot be repaired.
        if (File.Exists(privateFile) || File.Exists(publicFile))
        {
            throw new Refused("One of the files exists already; nothing is overwritten.");
        }

        var passphrase = ask("New passphrase: ") ?? "";
        if (passphrase.Length < MinPassphrase)
        {
            throw new Refused($"The passphrase must have at least {MinPassphrase} characters.");
        }

        if (ask("The same again: ") != passphrase)
        {
            throw new Refused("The two passphrases differ.");
        }

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        WriteNew(privateFile, key.ExportEncryptedPkcs8PrivateKeyPem(passphrase, Encryption), secret: true);
        WriteNew(publicFile, key.ExportSubjectPublicKeyInfoPem(), secret: false);
    }

    private static ECDsa PrivateKey(string file, Func<string, string?> ask)
    {
        var pem = File.ReadAllText(file);
        var key = ECDsa.Create();
        try
        {
            key.ImportFromEncryptedPem(pem, ask("Passphrase: ") ?? "");
            if (key.KeySize == 256)
            {
                return key;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            // Falls through to the same refusal: a wrong passphrase and a wrong file look alike.
        }

        key.Dispose();
        throw new Refused("The private key could not be opened: wrong passphrase, or not a file from keygen.");
    }

    private static string PublicKey(string file)
    {
        var pem = File.ReadAllText(file);
        try
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(pem);
            return key.ExportSubjectPublicKeyInfoPem();
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            throw new Refused("The public key file is not a public key in PEM.");
        }
    }

    private static void Print(LicenseTerms terms, TextWriter to) => to.WriteLine(string.Create(CultureInfo.InvariantCulture, $"""
        number:        {terms.Number}
        company:       {terms.Company}
        installations: {terms.Installations}
        valid until:   {terms.ValidUntil:yyyy-MM-dd}
        issued at:     {terms.IssuedAt.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC
        """));

    private static bool Has(Dictionary<string, string>? options, string[] required, params string[] optional) =>
        options is not null && required.All(options.ContainsKey) && options.Keys.All(k => required.Contains(k) || optional.Contains(k));

    private static Dictionary<string, string>? Options(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 1; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length || !options.TryAdd(args[i][2..], args[i + 1]))
            {
                return null;
            }
        }

        return options;
    }

    private static void WriteNew(string path, string text, bool secret)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (secret && !OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var stream = new FileStream(path, options);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(text + "\n");
    }

    private sealed class Refused(string message) : Exception(message);
}
