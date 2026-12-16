using System.Text;

namespace Divi;

/// <summary>
/// Writes other scripts in English letters, the way people type them in chats rather than the way
/// scholars do. It changes letters only, never the meaning. Everything happens on this PC.
/// </summary>
public static class Romanize
{
    private const int Devanagari = 0x900, Bengali = 0x980, Gurmukhi = 0xA00, Gujarati = 0xA80, Tamil = 0xB80, Malayalam = 0xD00;
    /// <summary>A consonant keeps its built-in "a", or has no vowel after it.</summary>
    private const int Plain = 0, Silent = -1;

    /// <summary>One letter group: a consonant (or none), its vowel, and a nasal sound after it.</summary>
    private sealed class Sound
    {
        public int Letter, Vowel;
        public bool Dotted, Nasal, Breath;
    }

    public static string Line(string text)
    {
        text = text.Normalize(NormalizationForm.FormC);
        var result = new StringBuilder();
        bool changed = false;
        for (int i = 0; i < text.Length;)
        {
            int kind = Kind(text[i]), end = i + 1;
            while (end < text.Length && (Kind(text[end]) == kind || kind is >= Devanagari and < 0xE00 && text[end] is '‌' or '‍')) end++;
            string part = text[i..end];
            i = end;
            changed |= kind != 0;
            result.Append(kind switch
            {
                0 => part,
                0xAC00 => Korean(part),
                0x400 => Cyrillic(part),
                _ => Indic(part, kind),
            });
        }
        if (!changed) return text;
        for (int i = 0; i < result.Length; i++)
        {
            if (!char.IsLetter(result[i])) continue;
            result[i] = char.ToUpperInvariant(result[i]);
            break;
        }
        return result.ToString();
    }

    /// <summary>How much of the text is in letters that English readers know, 0 to 1.</summary>
    public static double EnglishPart(string text)
    {
        int all = 0, known = 0;
        foreach (char c in text)
        {
            if (!char.IsLetter(c)) continue;
            all++;
            if (c < 0x250) known++;
        }
        return all == 0 ? 1 : (double)known / all;
    }

    private static int Kind(char c) => c switch
    {
        '।' or '॥' => 0,
        >= 'ऀ' and < '඀' => c & ~0x7F,
        >= '가' and <= '힣' => 0xAC00,
        >= 'Ѐ' and < 'Ԁ' => 0x400,
        _ => 0,
    };

    // ---- Indian scripts -----------------------------------------------------

    // Unicode gives all of them the same order, so one table does.
    private static readonly Dictionary<int, string> Letters = new()
    {
        [0x15] = "k", [0x16] = "kh", [0x17] = "g", [0x18] = "gh", [0x19] = "ng", [0x1A] = "ch", [0x1B] = "chh", [0x1C] = "j", [0x1D] = "jh", [0x1E] = "ny",
        [0x1F] = "t", [0x20] = "th", [0x21] = "d", [0x22] = "dh", [0x23] = "n", [0x24] = "t", [0x25] = "th", [0x26] = "d", [0x27] = "dh", [0x28] = "n", [0x29] = "n",
        [0x2A] = "p", [0x2B] = "ph", [0x2C] = "b", [0x2D] = "bh", [0x2E] = "m", [0x2F] = "y", [0x30] = "r", [0x31] = "r", [0x32] = "l", [0x33] = "l", [0x34] = "zh",
        [0x35] = "v", [0x36] = "sh", [0x37] = "sh", [0x38] = "s", [0x39] = "h",
    };
    private static readonly Dictionary<int, string> Dotted = new()
    {
        [0x15] = "q", [0x16] = "kh", [0x17] = "g", [0x1C] = "z", [0x21] = "d", [0x22] = "dh", [0x2B] = "f", [0x2F] = "y",
    };
    private static readonly Dictionary<string, string> HindiWords = new()
    {
        ["में"] = "mein", ["नहीं"] = "nahi", ["यह"] = "yeh", ["वह"] = "woh", ["कुछ"] = "kuch", ["क्यों"] = "kyun", ["वो"] = "wo",
    };

    private static string Indic(string word, int script)
    {
        if (script == Devanagari && HindiWords.TryGetValue(word, out var known)) return known;
        // These drop the "a" at the end of words, the southern languages don't.
        bool north = script is Devanagari or Bengali or Gurmukhi or Gujarati;
        var sounds = new List<Sound>();
        var result = new StringBuilder();
        bool twice = false;

        foreach (char c in word)
        {
            int o = c - script;
            var last = sounds.Count > 0 ? sounds[^1] : null;
            if (o is >= 0x15 and <= 0x39)
            {
                if (twice) sounds.Add(new() { Letter = o, Vowel = Silent });
                twice = false;
                sounds.Add(new() { Letter = o });
            }
            else if (o is >= 0x05 and <= 0x14) sounds.Add(new() { Vowel = o });
            else if (o is >= 0x3E and <= 0x4C) { if (last is not null) last.Vowel = o - 0x38; }
            else if (o == 0x57) { if (last is not null) last.Vowel = 0x14; }
            else if (o == 0x4D) { if (last is not null) last.Vowel = Silent; }
            else if (o == 0x3C) { if (last is not null) last.Dotted = true; }
            else if (script == Gurmukhi && o == 0x71) twice = true;
            else if (o is 0x01 or 0x02 || script == Gurmukhi && o == 0x70) { if (last is not null) last.Nasal = true; }
            else if (o == 0x03) { if (script == Tamil) sounds.Add(new() { Letter = 0x03, Vowel = Silent }); else if (last is not null) last.Breath = true; }
            else if (script == Malayalam && o is >= 0x7A and <= 0x7F)
                sounds.Add(new() { Letter = o switch { 0x7A => 0x23, 0x7B => 0x28, 0x7C => 0x30, 0x7D => 0x32, 0x7E => 0x33, _ => 0x15 }, Vowel = Silent });
            else if (o is >= 0x58 and <= 0x5F && script is Devanagari or Gurmukhi or Bengali)
                sounds.Add(new() { Letter = o switch { 0x58 => 0x15, 0x59 => 0x16, 0x5A => 0x17, 0x5B => 0x1C, 0x5C => 0x21, 0x5D => 0x22, 0x5E => 0x2B, _ => 0x2F }, Dotted = true });
            else if (o is >= 0x66 and <= 0x6F) { Write(); result.Append((char)('0' + o - 0x66)); }
        }
        Write();
        return result.ToString();

        void Write()
        {
            if (sounds.Count == 0) return;
            if (script is Devanagari or Gurmukhi or Gujarati) DropSilent(sounds);
            // Malayalam words that end without a vowel are spoken with a short "u".
            if (script == Malayalam && word[^1] - script == 0x4D) sounds[^1].Vowel = 0x09;
            for (int i = 0; i < sounds.Count; i++)
            {
                var (sound, before, after) = (sounds[i], i > 0 ? sounds[i - 1] : null, i + 1 < sounds.Count ? sounds[i + 1] : null);
                if (sound.Letter != 0) result.Append(script == Tamil ? TamilLetter(sound, before, after) : Letter(sound, before, after, north, script));
                result.Append(Vowel(sound.Vowel, north, after is null && !sound.Nasal, sound.Letter != 0));
                if (sound.Nasal) result.Append(after?.Letter is >= 0x2A and <= 0x2E || after is null && !north ? "m" : "n");
                if (sound.Breath) result.Append('h');
            }
            sounds.Clear();
        }
    }

    /// <summary>Hindi writes "ladakee" and says "ladkee": the built-in "a" goes at the end, and between two spoken vowels.</summary>
    private static void DropSilent(List<Sound> sounds)
    {
        int last = sounds.Count - 1;
        if (last < 1) return;
        var end = sounds[last];
        bool cluster = sounds[last - 1].Vowel == Silent && end.Letter is 0x2F or 0x30 or 0x32 or 0x35;
        if (end is { Letter: not 0, Vowel: Plain, Nasal: false, Breath: false } && !cluster) end.Vowel = Silent;
        for (int i = last - 1; i > 0; i--)
        {
            var (sound, before, after) = (sounds[i], sounds[i - 1], sounds[i + 1]);
            if (sound is { Letter: not 0, Vowel: Plain, Nasal: false } && before is { Vowel: not Silent, Nasal: false } && after is { Letter: not 0, Vowel: not Silent }) sound.Vowel = Silent;
        }
    }

    private static string Vowel(int vowel, bool north, bool last, bool afterLetter) => vowel switch
    {
        Plain or 0x05 => "a",
        Silent => "",
        0x06 => north && last && afterLetter ? "a" : "aa",
        0x07 => "i", 0x08 => north && last && afterLetter ? "i" : "ee",
        0x09 => "u", 0x0A => north && last && afterLetter ? "u" : "oo",
        0x0B or 0x0C => north ? "ri" : "ru",
        0x0D or 0x0E or 0x0F => "e", 0x10 => "ai",
        0x11 or 0x12 or 0x13 => "o", 0x14 => "au",
        _ => "",
    };

    private static string Letter(Sound sound, Sound? before, Sound? after, bool north, int script)
    {
        int letter = sound.Letter;
        bool joins = sound.Vowel == Silent && after is { Letter: not 0 };
        // "jny" is said "gy" in the north and "gn" in the south.
        if (letter == 0x1C && joins && after!.Letter == 0x1E) return "g";
        if (letter == 0x1E && before is { Letter: 0x1C, Vowel: Silent }) return north ? "y" : "n";
        if (script == Malayalam && letter == 0x31 && (joins && after!.Letter == 0x31 || before is { Letter: 0x31 or 0x28, Vowel: Silent })) return "t";

        string text = sound.Dotted && Dotted.TryGetValue(letter, out var dotted) ? dotted : Letters[letter];
        if (!north && letter == 0x24) text = "th";
        if (letter == 0x1E && joins && after!.Letter is >= 0x1A and <= 0x1D) text = "n";
        if (letter == 0x19 && joins && after!.Letter is >= 0x15 and <= 0x18) text = "n";
        // Doubled: "tth" instead of "thth", and only "ch" in the south, as in "machaan".
        if (joins && letter == 0x1A && (after!.Letter == 0x1B || !north && after.Letter == 0x1A)) return "";
        if (joins && after!.Letter == letter && text.Length > 1) return text[..1];
        return text;
    }

    /// <summary>Tamil has one letter for k and g, for t and d and so on. The place in the word decides.</summary>
    private static string TamilLetter(Sound sound, Sound? before, Sound? after)
    {
        int letter = sound.Letter, stuck = before is { Vowel: Silent } ? before.Letter : 0;
        bool first = before is null, closed = sound.Vowel == Silent, doubledNext = closed && after?.Letter == letter, doubled = stuck == letter;
        bool soft = !first && stuck is 0 or 0x2F or 0x30 or 0x32 or 0x33 or 0x34; // After a vowel, y, r, l or zh.
        return letter switch
        {
            0x03 => "",
            0x15 => doubled || closed ? "k" : stuck == 0x19 || soft ? "g" : "k",
            0x1A => doubledNext ? "" : doubled ? "ch" : stuck == 0x1E ? "j" : stuck is 0x1F or 0x31 ? "ch" : "s",
            0x1F => doubled || closed || first ? "t" : "d",
            0x24 => doubledNext ? "t" : doubled || closed || first ? "th" : stuck == 0x28 || soft ? "dh" : "th",
            0x2A => stuck == 0x03 ? "f" : doubled || closed ? "p" : stuck == 0x2E || soft ? "b" : "p",
            0x31 => doubledNext ? "t" : stuck == 0x29 ? "dr" : "r",
            0x19 when closed && after?.Letter == 0x15 => "n",
            0x1E when closed && after?.Letter == 0x1A => "n",
            _ => Letters[letter],
        };
    }

    // ---- Korean and Cyrillic ------------------------------------------------

    private static readonly string[] Starts = ["g", "kk", "n", "d", "tt", "r", "m", "b", "pp", "s", "ss", "", "j", "jj", "ch", "k", "t", "p", "h"];
    private static readonly string[] Middles = ["a", "ae", "ya", "yae", "eo", "e", "yeo", "ye", "o", "wa", "wae", "oe", "yo", "u", "wo", "we", "wi", "yu", "eu", "ui", "i"];
    private static readonly string[] Ends = ["", "k", "k", "k", "n", "n", "n", "t", "l", "k", "m", "l", "l", "l", "p", "l", "m", "p", "p", "t", "t", "ng", "t", "t", "k", "t", "p", "t"];
    /// <summary>The same ends when the next syllable starts with a vowel and takes them over.</summary>
    private static readonly string[] Moved = ["", "g", "kk", "ks", "n", "nj", "n", "d", "r", "lg", "lm", "lb", "ls", "lt", "lp", "r", "m", "b", "ps", "s", "ss", "ng", "j", "ch", "k", "t", "p", ""];

    private static string Korean(string word)
    {
        var result = new StringBuilder();
        for (int i = 0; i < word.Length; i++)
        {
            int code = word[i] - 0xAC00, end = code % 28;
            int next = i + 1 < word.Length ? (word[i + 1] - 0xAC00) / 588 : -1;
            int came = i > 0 ? (word[i - 1] - 0xAC00) % 28 : 0;
            // After an l, the r of the next syllable is an l too.
            result.Append(code / 588 == 5 && came is 8 or 4 ? "l" : Starts[code / 588]).Append(Middles[code % 588 / 28]);
            string close = next == 11 ? Moved[end] : Ends[end];
            // Before n and m, hard ends turn into nasal ones.
            if (next is 2 or 6) close = close switch { "k" => "ng", "t" => "n", "p" => "m", _ => close };
            if (next == 5 && end == 4) close = "l";
            result.Append(close);
        }
        return result.ToString();
    }

    private static readonly Dictionary<char, string> Russian = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "yo", ['ж'] = "zh", ['з'] = "z", ['и'] = "i", ['й'] = "y", ['к'] = "k",
        ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ф'] = "f", ['х'] = "kh", ['ц'] = "ts",
        ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "shch", ['ъ'] = "", ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "yu", ['я'] = "ya", ['і'] = "i", ['ї'] = "yi", ['є'] = "ye", ['ґ'] = "g",
    };

    private static string Cyrillic(string word)
    {
        var result = new StringBuilder();
        foreach (char c in word)
        {
            string text = Russian.GetValueOrDefault(char.ToLowerInvariant(c), c.ToString());
            result.Append(char.IsUpper(c) && text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text);
        }
        return result.ToString();
    }
}
