// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;

namespace Aftory.Connect;

/// <summary>The person at the keyboard; tests put a script in its place.</summary>
internal interface ITerminal
{
    void Line(string text = "");

    /// <summary>Asks and returns the answer, or null when nobody can answer.</summary>
    string? Ask(string question);

    /// <summary>The same without showing what is typed or pasted.</summary>
    string? AskSecret(string question);
}

internal sealed class ConsoleTerminal : ITerminal
{
    public ConsoleTerminal() => Console.OutputEncoding = Encoding.UTF8;

    public void Line(string text = "") => Console.Out.WriteLine(text);

    public string? Ask(string question)
    {
        Console.Out.Write(question);
        return Console.In.ReadLine();
    }

    public string? AskSecret(string question)
    {
        Console.Out.Write(question);
        if (Console.IsInputRedirected)
        {
            return Console.In.ReadLine();
        }

        // Key by key: the Windows console cuts a line it reads itself at 254 characters, and a setup code is longer.
        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.Out.WriteLine();
                return text.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                text.Length = Math.Max(0, text.Length - 1);
            }
            else if (!char.IsControl(key.KeyChar))
            {
                text.Append(key.KeyChar);
            }
        }
    }
}

/// <summary>What the person reads, in the language of the screen the setup code came from.</summary>
internal sealed class Words(bool polish)
{
    public string this[string en, string pl] => polish ? pl : en;
}

/// <summary>Something the person can act on: shown without a stack trace. <see cref="ExitCode"/> as in docs/107.</summary>
internal sealed class ConnectException(string message, int exitCode = 3) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
}
