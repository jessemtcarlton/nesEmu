using System.Text;
using System.Text.Json.Nodes;

namespace NesEmu.DebugServer;

/// <summary>
/// The Debug Adapter Protocol's framing over a stream: each message is "Content-Length: n" (and any other header lines), a blank
/// line, then n bytes of UTF-8 JSON (the protocol's "Base protocol" section). Reads are on one thread; writes may come from several
/// and are serialised. Messages over <see cref="MaxMessage"/> bytes or bad headers end the connection with <see cref="InvalidDataException"/>.
/// </summary>
public sealed class DapStream(Stream stream) : IDisposable
{
    /// <summary>The largest message accepted (a request is far smaller; a cap keeps a bad client from making us allocate).</summary>
    public const int MaxMessage = 16 << 20;

    readonly Stream _s = stream;
    readonly object _write = new();
    readonly byte[] _one = new byte[1];

    /// <summary>The next message, or null at the end of the stream.</summary>
    public JsonObject? Read()
    {
        int length = -1;
        var header = new StringBuilder();
        while (true)
        {
            string? line = ReadLine(header);
            if (line == null) return null;
            if (line.Length == 0)
            {
                if (length < 0) continue; // stray blank line between messages
                break;
            }
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(line[(colon + 1)..].Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out length)
                    || length < 0 || length > MaxMessage)
                    throw new InvalidDataException("bad Content-Length");
            }
        }
        var body = new byte[length];
        int got = 0;
        while (got < length)
        {
            int n = _s.Read(body, got, length - got);
            if (n <= 0) return null;
            got += n;
        }
        try
        {
            return JsonNode.Parse(body) as JsonObject ?? throw new InvalidDataException("a message is not a JSON object");
        }
        catch (System.Text.Json.JsonException ex) { throw new InvalidDataException("a message is not JSON: " + ex.Message, ex); }
    }

    string? ReadLine(StringBuilder sb)
    {
        sb.Clear();
        while (true)
        {
            int n = _s.Read(_one, 0, 1);
            if (n <= 0) return sb.Length == 0 ? null : sb.ToString();
            char c = (char)_one[0];
            if (c == '\n') return sb.ToString().TrimEnd('\r');
            if (sb.Length > 4096) throw new InvalidDataException("header line too long");
            sb.Append(c);
        }
    }

    /// <summary>Writes one message (any thread).</summary>
    public void Write(JsonObject message)
    {
        ArgumentNullException.ThrowIfNull(message);
        byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString());
        byte[] head = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        lock (_write)
        {
            _s.Write(head);
            _s.Write(body);
            _s.Flush();
        }
    }

    public void Dispose() => _s.Dispose();
}
