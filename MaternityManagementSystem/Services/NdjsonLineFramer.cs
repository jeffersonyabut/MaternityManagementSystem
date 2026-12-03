using System.Text;

namespace MaternityManagementSystem.Services;

public sealed record NdjsonFramingResult(
    IReadOnlyList<string> Lines,
    IReadOnlyList<string> Errors);

/// <summary>Frames bounded UTF-8 NDJSON lines across arbitrary serial read chunks.</summary>
public sealed class NdjsonLineFramer
{
    public const int DefaultMaximumLineBytes = 64 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly List<byte> _line = new();
    private readonly int _maximumLineBytes;
    private bool _discardUntilNewLine;

    public NdjsonLineFramer(int maximumLineBytes = DefaultMaximumLineBytes)
    {
        if (maximumLineBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumLineBytes));
        }

        _maximumLineBytes = maximumLineBytes;
    }

    public NdjsonFramingResult Append(ReadOnlySpan<byte> chunk)
    {
        var lines = new List<string>();
        var errors = new List<string>();

        foreach (byte value in chunk)
        {
            if (_discardUntilNewLine)
            {
                if (value == (byte)'\n')
                {
                    _discardUntilNewLine = false;
                }

                continue;
            }

            if (value == (byte)'\n')
            {
                int length = _line.Count;
                if (length > 0 && _line[length - 1] == (byte)'\r')
                {
                    --length;
                }

                if (length > 0)
                {
                    try
                    {
                        lines.Add(StrictUtf8.GetString(_line.ToArray(), 0, length));
                    }
                    catch (DecoderFallbackException)
                    {
                        errors.Add("A complete serial line contained invalid UTF-8.");
                    }
                }

                _line.Clear();
                continue;
            }

            if (_line.Count >= _maximumLineBytes)
            {
                _line.Clear();
                _discardUntilNewLine = true;
                errors.Add($"A serial line exceeded {_maximumLineBytes} bytes and was discarded.");
                continue;
            }

            _line.Add(value);
        }

        return new NdjsonFramingResult(lines, errors);
    }

    public void Reset()
    {
        _line.Clear();
        _discardUntilNewLine = false;
    }
}
