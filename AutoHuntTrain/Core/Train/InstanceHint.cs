using Dalamud.Game.Text;

namespace AutoHuntTrain.Core.Train;

// What a flag's text says about the instance: a number, "same" for the one the conductor already named, or nothing,
// and apart from that the instance the game wrote into the map link, which is only where the poster stood.
internal readonly record struct InstanceHint(int Number, bool Same, int Linked)
{
    public bool NamesNumber => Number > 0;
}

internal static class InstanceHints
{
    private const char FirstCircledDigit = '①';
    private const char LastCircledDigit = '⑥';
    private const char FirstLinkGlyph = (char)SeIconChar.Instance1;
    private const char LastLinkGlyph = (char)SeIconChar.Instance9;
    private const char ShortPrefix = 'i';
    private const string LongWord = "instance";
    private const string ShortWord = "inst";
    private const string SameWord = "same";
    private const string ToWord = "to";
    private const string SwitchWord = "switch";
    private const string SwapWord = "swap";
    private const string MoveWord = "move";
    private const string GoWord = "go";
    private const string CorrectWord = "correct";
    private static readonly string[] ordinalSuffixes = ["st", "nd", "rd", "th"];
    private static readonly string[] numberWords = ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine"];
    private static readonly string[] ordinalWords = ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth"];
    // A conductor's instance call is a short line of its own; a longer one is chatter that happens to hold a number.
    private const int MaxStandaloneWords = 6;

    // The first instance the text names counts. Directives are read only from a line of their own, so a flag's
    // "i1 pull, move 2 min" names instance 1.
    public static InstanceHint Parse(string text)
    {
        text = NormalizeGameFont(text);
        var span = text.AsSpan();
        var number = 0;
        var same = false;
        var linked = 0;
        for (var index = 0; index < span.Length; index++)
        {
            if (TryReadLinkGlyph(span[index], out var glyphInstance))
            {
                if (linked == 0)
                {
                    linked = glyphInstance;
                }

                continue;
            }

            if (number > 0)
            {
                continue;
            }

            if (TryReadNamed(span, index, out var named, out var namedEnd))
            {
                number = named;
                // A glyph typed after "instance" is the number called, not the one the game wrote into the map link.
                index = namedEnd - 1;
                continue;
            }

            if (AtWordStart(span, index) && WholeWordEnd(span, index, SameWord) is not null)
            {
                same = true;
            }
        }

        return number > 0 ? new InstanceHint(number, false, linked) : new InstanceHint(0, same, linked);
    }

    // A line with no map link that is an instance call of its own: "i2", "instance TWO", "swap to 2". A bare number,
    // digit or word, counts only right after a directive and at the end of a clause, so "move 2 min" calls nothing.
    // A directive outranks a plain mention and the later call wins, so "i1 done, swap to i2" calls instance 2.
    public static int ParseStandalone(string text)
    {
        text = NormalizeGameFont(text);
        var line = text.AsSpan().Trim();
        if (line.IsEmpty || line.Length > 512)
        {
            return 0;
        }
        var shortLine = CountWords(line) <= MaxStandaloneWords;
        if (!shortLine && !System.Text.RegularExpressions.Regex.IsMatch(text, @"\bINSTANCE\s+ALERT\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            return 0;

        var named = 0;
        var directed = 0;
        for (var index = 0; index < line.Length; index++)
        {
            if (TryReadLinkGlyph(line[index], out var number) || TryReadNamed(line, index, out number, out _))
            {
                named = number;
                continue;
            }

            if (shortLine && TryReadDirected(line, index, out number))
            {
                directed = number;
            }
        }

        return directed > 0 ? directed : named;
    }

    // A circled digit anywhere, or "iN", "inst N", "instance N" (or a one-letter typo of it) or "Nth instance" starting a word.
    private static bool TryReadNamed(ReadOnlySpan<char> text, int index, out int number, out int end)
    {
        var character = text[index];
        end = index + 1;
        if (TryReadCircledDigit(character, out number))
        {
            return true;
        }

        if (!AtWordStart(text, index))
        {
            return false;
        }

        if (TryReadOrdinalInstance(text, index, out number, out end))
        {
            return true;
        }

        if (char.ToLowerInvariant(character) == ShortPrefix && TryReadAfterPrefix(text, index, out number, out end))
        {
            return true;
        }

        return MisspelledWordEnd(text, index) is { } misspelledEnd && TryReadNumberAfterWord(text, misspelledEnd, out number, out end);
    }

    private static bool TryReadAfterPrefix(ReadOnlySpan<char> text, int index, out int number, out int end)
    {
        var afterWord = WordEnd(text, index, LongWord) ?? WordEnd(text, index, ShortWord);
        var cursor = afterWord ?? index + 1;
        if (TryReadNumber(text, cursor, out number, out end) || TryReadGlyph(text, cursor, out number, out end))
        {
            return true;
        }

        // A bare "i" takes no number word, or "I one-shot it" would call instance 1.
        return afterWord is { } wordEnd && TryReadWord(text, SkipWhitespace(text, wordEnd), numberWords, out number, out end);
    }

    private static bool TryReadNumberAfterWord(ReadOnlySpan<char> text, int wordEnd, out int number, out int end)
        => TryReadNumber(text, wordEnd, out number, out end)
        || TryReadGlyph(text, wordEnd, out number, out end)
        || TryReadWord(text, SkipWhitespace(text, wordEnd), numberWords, out number, out end);

    // "2nd instance", "second inst": the number comes first, as an ordinal, and the word follows.
    private static bool TryReadOrdinalInstance(ReadOnlySpan<char> text, int index, out int number, out int end)
    {
        end = index;
        if (!TryReadOrdinal(text, index, out number, out var ordinalEnd))
        {
            return false;
        }

        var word = SkipWhitespace(text, ordinalEnd);
        if ((WholeWordEnd(text, word, LongWord) ?? WholeWordEnd(text, word, ShortWord) ?? MisspelledWordEnd(text, word)) is not { } wordEnd)
        {
            number = 0;
            return false;
        }

        end = wordEnd;
        return true;
    }

    // A conductor's macro may carry a typo, as in "INSTACE 2": a word one letter added, dropped or changed away from
    // "instance" still names one, while "instant", "instead" and "distance" are two or more away.
    private static int? MisspelledWordEnd(ReadOnlySpan<char> text, int start)
    {
        var end = start;
        while (end < text.Length && char.IsAsciiLetter(text[end]))
        {
            end++;
        }

        return end > start && WithinOneEdit(text[start..end], LongWord) ? end : null;
    }

    private static bool WithinOneEdit(ReadOnlySpan<char> word, string target)
    {
        var lengthGap = word.Length - target.Length;
        if (lengthGap is < -1 or > 1)
        {
            return false;
        }

        var wordIndex = 0;
        var targetIndex = 0;
        var edits = 0;
        while (wordIndex < word.Length && targetIndex < target.Length)
        {
            if (char.ToLowerInvariant(word[wordIndex]) == target[targetIndex])
            {
                wordIndex++;
                targetIndex++;
                continue;
            }

            edits++;
            if (edits > 1)
            {
                return false;
            }

            if (lengthGap >= 0)
            {
                wordIndex++;
            }

            if (lengthGap <= 0)
            {
                targetIndex++;
            }
        }

        return edits + (word.Length - wordIndex) + (target.Length - targetIndex) <= 1;
    }

    private static bool TryReadOrdinal(ReadOnlySpan<char> text, int index, out int number, out int end)
    {
        if (TryReadNumber(text, index, out number, out var suffixStart) && TryReadOrdinalSuffix(text, suffixStart, out end))
        {
            return true;
        }

        return TryReadWord(text, index, ordinalWords, out number, out end);
    }

    private static bool TryReadWord(ReadOnlySpan<char> text, int start, string[] words, out int number, out int end)
    {
        number = 0;
        end = start;
        if (!AtWordStart(text, start))
        {
            return false;
        }

        for (var wordIndex = 0; wordIndex < words.Length; wordIndex++)
        {
            if (WholeWordEnd(text, start, words[wordIndex]) is { } wordEnd)
            {
                number = wordIndex + 1;
                end = wordEnd;
                return true;
            }
        }

        return false;
    }

    // Conductors also type the game's instance glyph after the word, as in "instance ②" beside a map link.
    private static bool TryReadGlyph(ReadOnlySpan<char> text, int start, out int number, out int end)
    {
        var index = SkipWhitespace(text, start);
        number = 0;
        end = index + 1;
        return index < text.Length && (TryReadLinkGlyph(text[index], out number) || TryReadCircledDigit(text[index], out number));
    }

    private static bool TryReadOrdinalSuffix(ReadOnlySpan<char> text, int start, out int end)
    {
        for (var suffixIndex = 0; suffixIndex < ordinalSuffixes.Length; suffixIndex++)
        {
            if (WholeWordEnd(text, start, ordinalSuffixes[suffixIndex]) is { } suffixEnd)
            {
                end = suffixEnd;
                return true;
            }
        }

        end = start;
        return false;
    }

    private static bool TryReadDirected(ReadOnlySpan<char> line, int index, out int number)
    {
        number = 0;
        if (!AtWordStart(line, index) || DirectiveEnd(line, index) is not { } directiveEnd)
        {
            return false;
        }

        var cursor = SkipWhitespace(line, directiveEnd);
        if (WholeWordEnd(line, cursor, ToWord) is { } toEnd)
        {
            cursor = SkipWhitespace(line, toEnd);
        }

        if (cursor >= line.Length)
        {
            return false;
        }

        if (TryReadLinkGlyph(line[cursor], out number) || TryReadNamed(line, cursor, out number, out _))
        {
            return true;
        }

        var bare = TryReadNumber(line, cursor, out number, out var numberEnd) || TryReadWord(line, cursor, numberWords, out number, out numberEnd);
        return bare && EndsClause(line, numberEnd);
    }

    private static int? DirectiveEnd(ReadOnlySpan<char> line, int index)
        => WholeWordEnd(line, index, SwitchWord)
        ?? WholeWordEnd(line, index, SwapWord)
        ?? WholeWordEnd(line, index, MoveWord)
        ?? WholeWordEnd(line, index, GoWord)
        ?? WholeWordEnd(line, index, CorrectWord);

    // Only the end of the line or punctuation may follow a bare number; "2 min" and "2:30" are no instance.
    private static bool EndsClause(ReadOnlySpan<char> line, int index)
    {
        var cursor = SkipWhitespace(line, index);
        if (cursor >= line.Length)
        {
            return true;
        }

        return char.IsPunctuation(line[cursor]) && (cursor + 1 >= line.Length || !char.IsAsciiDigit(line[cursor + 1]));
    }

    private static bool TryReadCircledDigit(char character, out int number)
    {
        if (character is >= FirstCircledDigit and <= LastCircledDigit)
        {
            number = character - FirstCircledDigit + 1;
            return true;
        }

        number = 0;
        return false;
    }

    private static bool TryReadLinkGlyph(char character, out int instance)
    {
        if (character is >= FirstLinkGlyph and <= LastLinkGlyph)
        {
            instance = character - FirstLinkGlyph + 1;
            return true;
        }

        instance = 0;
        return false;
    }

    private static bool AtWordStart(ReadOnlySpan<char> text, int index)
        => index == 0 || !char.IsLetterOrDigit(text[index - 1]);

    private static int? WordEnd(ReadOnlySpan<char> text, int start, string word)
        => start <= text.Length && text[start..].StartsWith(word, StringComparison.OrdinalIgnoreCase) ? start + word.Length : null;

    private static int? WholeWordEnd(ReadOnlySpan<char> text, int start, string word)
        => WordEnd(text, start, word) is { } end && (end == text.Length || !char.IsLetterOrDigit(text[end])) ? end : null;

    private static int SkipWhitespace(ReadOnlySpan<char> text, int start)
    {
        var index = start;
        while (index < text.Length && (char.IsWhiteSpace(text[index]) || text[index] is ':' or '[' or ']'))
        {
            index++;
        }

        return index;
    }

    // Dalamud SeIconChar defines boxed A-Z at E071-E08A and boxed 0-9 at
    // E08F-E098. Conductors commonly spell GO/TO with boxed zero as O.
    // Only these verified glyphs are decoded; map-link instance glyphs stay intact.
    private static string NormalizeGameFont(string text)
    {
        if (!text.Any(c => c is >= '\uE071' and <= '\uE098'))
            return text;
        var decoded = new string(text.Select(c => c is >= '\uE071' and <= '\uE08A'
            ? (char)('A' + c - '\uE071')
            : c is >= '\uE08F' and <= '\uE098' ? (char)('0' + c - '\uE08F') : c).ToArray());
        return System.Text.RegularExpressions.Regex.Replace(decoded, @"\b(G|T)0\b", "$1O",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    // One digit, so "i 20" and "instance 12" name no instance.
    private static bool TryReadNumber(ReadOnlySpan<char> text, int start, out int number, out int end)
    {
        number = 0;
        var index = SkipWhitespace(text, start);
        end = index;
        if (index >= text.Length || text[index] is < '1' or > '9')
        {
            return false;
        }

        if (index + 1 < text.Length && char.IsAsciiDigit(text[index + 1]))
        {
            return false;
        }

        number = text[index] - '0';
        end = index + 1;
        return true;
    }

    private static int CountWords(ReadOnlySpan<char> text)
    {
        var count = 0;
        var inWord = false;
        for (var index = 0; index < text.Length; index++)
        {
            var wordCharacter = char.IsLetterOrDigit(text[index]);
            if (wordCharacter && !inWord)
            {
                count++;
            }

            inWord = wordCharacter;
        }

        return count;
    }
}
