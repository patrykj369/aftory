// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Aftory.IntegrationTests;

/// <summary>
/// Stands in for an organisation's mail relay: a minimal SMTP server on 127.0.0.1 that records every message. A
/// recipient can be refused for good (550) or for a while (451, a number of times), so retries and fallbacks run. No
/// TLS: the test host sets Alerts:Smtp:StartTls=false, as an operator would for a relay inside their network.
/// </summary>
internal sealed class FakeSmtpServer : IDisposable
{
    public static readonly FakeSmtpServer Instance = new();

    public sealed record Mail(string From, IReadOnlyList<string> To, string Data);

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    private FakeSmtpServer()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptAsync);
    }

    public int Port { get; }

    /// <summary>Lives as long as the test process; disposing stops listening.</summary>
    public void Dispose() => _listener.Dispose();

    public ConcurrentQueue<Mail> Received { get; } = new();

    /// <summary>Recipients refused for good.</summary>
    public ConcurrentDictionary<string, bool> Refused { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Recipients refused with 451 this many more times.</summary>
    public ConcurrentDictionary<string, int> Busy { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<Mail> To(string address) => [.. Received.Where(m => m.To.Contains(address, StringComparer.OrdinalIgnoreCase))];

    private async Task AcceptAsync()
    {
        while (true)
        {
            var client = await _listener.AcceptTcpClientAsync();
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 relay.test ESMTP");
        string from = "";
        var to = new List<string>();
        while (await reader.ReadLineAsync() is { } line)
        {
            var verb = line.Split(' ', 2)[0].ToUpperInvariant();
            switch (verb)
            {
                case "EHLO":
                    await writer.WriteLineAsync("250-relay.test");
                    await writer.WriteLineAsync("250 8BITMIME");
                    break;
                case "HELO":
                    await writer.WriteLineAsync("250 relay.test");
                    break;
                case "MAIL":
                    from = Address(line);
                    to.Clear();
                    await writer.WriteLineAsync("250 OK");
                    break;
                case "RCPT":
                    var rcpt = Address(line);
                    if (Refused.ContainsKey(rcpt))
                    {
                        await writer.WriteLineAsync("550 5.1.1 No such mailbox");
                    }
                    else if (Busy.TryGetValue(rcpt, out var left) && left > 0)
                    {
                        Busy[rcpt] = left - 1;
                        await writer.WriteLineAsync("451 4.3.0 Try again later");
                    }
                    else
                    {
                        to.Add(rcpt);
                        await writer.WriteLineAsync("250 OK");
                    }

                    break;
                case "DATA":
                    await writer.WriteLineAsync("354 End with <CRLF>.<CRLF>");
                    var data = new StringBuilder();
                    while (await reader.ReadLineAsync() is { } d && d != ".")
                    {
                        data.Append(d.StartsWith("..", StringComparison.Ordinal) ? d[1..] : d).Append("\r\n");
                    }

                    Received.Enqueue(new Mail(from, [.. to], data.ToString()));
                    await writer.WriteLineAsync("250 Queued");
                    break;
                case "RSET":
                    to.Clear();
                    await writer.WriteLineAsync("250 OK");
                    break;
                case "QUIT":
                    await writer.WriteLineAsync("221 Bye");
                    return;
                default:
                    await writer.WriteLineAsync("250 OK");
                    break;
            }
        }
    }

    private static string Address(string line)
    {
        var start = line.IndexOf('<', StringComparison.Ordinal);
        var end = line.IndexOf('>', StringComparison.Ordinal);
        return start >= 0 && end > start ? line[(start + 1)..end] : "";
    }

    /// <summary>The text of a message: the body may be quoted-printable or base64 (System.Net.Mail picks by content).</summary>
    public static string Text(Mail mail)
    {
        var split = mail.Data.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        var headers = split < 0 ? mail.Data : mail.Data[..split];
        var body = split < 0 ? "" : mail.Data[(split + 4)..];
        var subject = headers.Split("\r\n").FirstOrDefault(h => h.StartsWith("Subject:", StringComparison.OrdinalIgnoreCase)) ?? "";
        if (headers.Contains("Content-Transfer-Encoding: base64", StringComparison.OrdinalIgnoreCase))
        {
            body = Encoding.UTF8.GetString(Convert.FromBase64String(string.Concat(body.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))));
        }
        else if (headers.Contains("Content-Transfer-Encoding: quoted-printable", StringComparison.OrdinalIgnoreCase))
        {
            body = QuotedPrintable(body);
        }

        return $"{Subject(subject)}\n{body}";
    }

    private static string Subject(string header)
    {
        var value = header.Length > 8 ? header[8..].Trim() : "";
        // =?utf-8?B?...?= words, possibly folded over several lines.
        return string.Concat(value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w =>
        {
            var parts = w.Split('?');
            if (parts.Length == 5 && parts[0] == "=" && parts[4] == "=")
            {
                return parts[2].Equals("B", StringComparison.OrdinalIgnoreCase)
                    ? Encoding.UTF8.GetString(Convert.FromBase64String(parts[3]))
                    : QuotedPrintable(parts[3].Replace('_', ' '));
            }

            return w + " ";
        }));
    }

    private static string QuotedPrintable(string text)
    {
        var bytes = new List<byte>();
        var s = text.Replace("=\r\n", "", StringComparison.Ordinal);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '=' && i + 2 < s.Length && Uri.IsHexDigit(s[i + 1]) && Uri.IsHexDigit(s[i + 2]))
            {
                bytes.Add(Convert.ToByte(s.Substring(i + 1, 2), 16));
                i += 2;
            }
            else
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(s[i].ToString()));
            }
        }

        return Encoding.UTF8.GetString([.. bytes]);
    }
}

/// <summary>
/// Stands in for an organisation's SMS gateway behind <c>AlertTransport</c>: records every request and answers a number
/// with the statuses a test queued (200 when none is left).
/// </summary>
internal sealed class FakeSmsGateway : HttpMessageHandler
{
    public const string Url = "https://sms.gateway.test/v1/messages";

    public const string Authorization = "Bearer sms-gateway-test-token";

    public static readonly FakeSmsGateway Instance = new();

    public sealed record Sms(string To, string Text, string? Authorization);

    public ConcurrentQueue<Sms> Received { get; } = new();

    public ConcurrentDictionary<string, ConcurrentQueue<HttpStatusCode>> Answers { get; } = new();

    public IReadOnlyList<Sms> To(string number) => [.. Received.Where(m => m.To == number)];

    public void Answer(string number, params HttpStatusCode[] statuses) => Answers[number] = new ConcurrentQueue<HttpStatusCode>(statuses);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
        var to = body["to"]!.GetValue<string>();
        var status = Answers.TryGetValue(to, out var queue) && queue.TryDequeue(out var s) ? s : HttpStatusCode.OK;
        if (status == HttpStatusCode.OK)
        {
            Received.Enqueue(new Sms(to, body["text"]!.GetValue<string>(), request.Headers.Authorization?.ToString()));
        }

        return new HttpResponseMessage(status) { Content = new StringContent("{}") };
    }
}
