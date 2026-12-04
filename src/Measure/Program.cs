// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Measure;

// aftory-measure: the reference operator measurement of FR-073 (docs/39). An authorised operator runs it once on the
// server, next to the application; it reads the process like a debugger would, writes one runtime event and exits.
// It has no network code, listens on nothing and accepts no commands: sending the event is a separate step.

return await Cli.RunAsync(args, Console.Out, Console.Error, new ClrProcessReader(), () => DateTimeOffset.UtcNow, CancellationToken.None);
