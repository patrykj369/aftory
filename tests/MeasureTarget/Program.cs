// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

// Stands in for a vendor's application in the measurement tests: says it is ready, then answers every line on stdin, so
// a test can show the process kept running, unsuspended and unrestarted, while it was measured.

Console.WriteLine($"ready {Environment.ProcessId}");
while (Console.ReadLine() is { } line)
{
    Console.WriteLine($"echo {line}");
}
