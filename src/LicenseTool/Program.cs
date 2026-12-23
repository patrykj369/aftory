// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.LicenseTool;

return Cli.Run(args, Console.Out, Console.Error, Cli.AskOnConsole, () => DateTimeOffset.UtcNow);
