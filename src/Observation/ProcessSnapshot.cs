// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Observation;

/// <summary>One managed module of a running process, with the MVID read from the process memory, not from the file.</summary>
public sealed record LoadedAssembly(string Path, Guid? Mvid);

/// <summary>What the process reader saw in one look at a process.</summary>
public sealed record ProcessSnapshot(
    int ProcessId,
    DateTimeOffset StartedAt,
    string Runtime,
    IReadOnlyList<string> RuntimeDirectories,
    IReadOnlyList<string> ApplicationDirectories,
    IReadOnlyList<LoadedAssembly> Assemblies,
    int InMemoryModules);

/// <summary>Reads the managed modules of a running process. Implementations only read; they never change the process.</summary>
public interface IProcessReader
{
    /// <exception cref="MeasurementException">The process could not be read; nothing about it is known.</exception>
    ProcessSnapshot Read(int processId);
}

/// <summary>The measurement did not happen. No event is written: missing access never turns into a guessed state (FR-073).</summary>
public sealed class MeasurementException : Exception
{
    public MeasurementException()
    {
    }

    public MeasurementException(string message) : base(message)
    {
    }

    public MeasurementException(string message, Exception inner) : base(message, inner)
    {
    }
}
