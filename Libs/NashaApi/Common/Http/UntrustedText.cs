/*
 * Module Name
 *
 *      UntrustedText.cs
 *
 * Abstract
 *
 *      Makes a caller-supplied string safe to put in a log line: no control
 *      characters, bounded length.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using System.Text;
using NashaLib.Settings;

namespace NashaApi.Helpers;

public static class UntrustedText
{
    [FixedLimit(
        FixedLimitArea.Requests,
        "Longest untrusted text written to a log line; longer text is cut",
        "characters"
    )]
    public const int MaxLogLength = 128;

    private const char Replacement = '?';
    private const string Ellipsis = "…";

    // Control characters (CR, LF, ESC and the rest) could forge or garble log
    // lines (security review finding 7).
    public static string ForLog(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        StringBuilder builder = new(
            Math.Min(text.Length, MaxLogLength) + Ellipsis.Length
        );
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (builder.Length + rune.Utf16SequenceLength > MaxLogLength)
            {
                return builder.Append(Ellipsis).ToString();
            }

            if (
                Rune.IsControl(rune)
                || Rune.GetUnicodeCategory(rune)
                    is UnicodeCategory.Format
                        or UnicodeCategory.LineSeparator
                        or UnicodeCategory.ParagraphSeparator
            )
            {
                builder.Append(Replacement);
            }
            else
            {
                builder.Append(rune.ToString());
            }
        }

        return builder.ToString();
    }
}
