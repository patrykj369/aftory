// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Emitter;

// aftory-emit: the local emitter of the reference CI/CD contract (FR-072, docs/38). Every command does one thing,
// so a pipeline sends the manifest, the SBOM and each deployment as separate steps that can fail on their own.
//
// AFTORY_URL and AFTORY_TOKEN come from the environment (the token is a source credential, kind 'pipeline').

return await Cli.RunAsync(args, Console.Out, Console.Error, Environment.GetEnvironmentVariable, null, CancellationToken.None);
