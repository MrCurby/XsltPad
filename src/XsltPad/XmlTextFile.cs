using System.Text;
using System.Text.RegularExpressions;

namespace XsltPad;

/// <summary>Reads and writes XML files in the encoding that their XML declaration names.</summary>
public static partial class XmlTextFile
{
    public static async Task<string> ReadAsync(string path)
    {
        byte[] content = await File.ReadAllBytesAsync(path);
        // The declaration itself only has ASCII characters, so Latin-1 is enough to find it.
        string beginning = Encoding.Latin1.GetString(content, 0, Math.Min(content.Length, 200));
        Encoding encoding = DeclaredEncoding(beginning) ?? new UTF8Encoding(false, true);
        using var reader = new StreamReader(
            new MemoryStream(content),
            encoding,
            detectEncodingFromByteOrderMarks: true
        );
        return await reader.ReadToEndAsync();
    }

    /// <exception cref="EncoderFallbackException">The encoding lacks a character of the text.</exception>
    public static async Task WriteAsync(string path, string text)
    {
        Encoding encoding = DeclaredEncoding(text) ?? new UTF8Encoding(false, true);
        // Encoded completely before the file is touched, so a failure leaves the old file intact.
        byte[] content = [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];
        await File.WriteAllBytesAsync(path, content);
    }

    private static Encoding? DeclaredEncoding(string text)
    {
        Match match = EncodingDeclaration().Match(text);
        if (!match.Success)
        {
            return null;
        }

        string name = match.Groups["name"].Value;
        return name.Equals("utf-8", StringComparison.OrdinalIgnoreCase)
            ? new UTF8Encoding(false, true)
            : Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    [GeneratedRegex("""^(\u00EF\u00BB\u00BF)?<\?xml[^>]*?\sencoding\s*=\s*["'](?<name>[^"']+)["']""")]
    private static partial Regex EncodingDeclaration();
}
