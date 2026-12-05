using System.Text;

namespace AepSharp;

/// <summary>A name or comment as the file stores it: UTF-8, ended by its length or a NUL.</summary>
internal static class StoredText
{
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// The text's UTF-8 bytes. A NUL would end the text early when it is read, and half of a surrogate pair has no
    /// UTF-8 form (it would be written as U+FFFD while the model kept the original), so both are refused.
    /// </summary>
    /// <exception cref="ArgumentException">The text holds a NUL character or half of a surrogate pair.</exception>
    public static byte[] Encode(string text, string parameter, string what)
    {
        if (text.Contains('\0'))
            throw new ArgumentException($"{what} cannot hold a NUL character", parameter);
        try
        {
            return Strict.GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException($"{what} holds half of a surrogate pair", parameter);
        }
    }
}
