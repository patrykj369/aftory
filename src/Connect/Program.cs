// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Connect;

/// <summary>
/// aftory-connect: run by a developer in the directory of their own product (docs/107). It changes nothing before a yes,
/// sends only to the Aftory named in the setup code, and never keeps a token on disk.
/// </summary>
internal static class ConnectProgram
{
    public static async Task<int> Main(string[] args)
    {
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        return await Cli.RunAsync(args, new ConsoleTerminal(), Environment.GetEnvironmentVariable, stop.Token);
    }
}
