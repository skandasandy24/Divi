using System.IO;
using System.Text;
using Lucene.Net.Analysis.Ja;
using Lucene.Net.Analysis.Ja.TokenAttributes;
using Lucene.Net.Analysis.TokenAttributes;

namespace Divi;

/// <summary>
/// Writes Japanese the way it is sung, in English letters. Kanji have several readings, so a
/// dictionary (Kuromoji, built into Divi) finds the words first. It is only loaded when needed.
/// </summary>
internal static class Japanese
{
    private sealed record Word(string Text, string Sound, string Kind);

    private static readonly Lock Busy = new();
    private static JapaneseTokenizer? _dictionary;

    /// <summary>Where songs nearly always use another reading than the dictionary's first.</summary>
    private static readonly Dictionary<string, string> Usual = new() { ["明日"] = "アシタ", ["一人"] = "ヒトリ", ["二人"] = "フタリ", ["私"] = "ワタシ", ["行く"] = "イク" };
    /// <summary>These stand alone although the grammar ties them to the word before.</summary>
    private static readonly HashSet<string> Alone = ["だ", "です", "でし", "でしょ", "だっ", "だろ", "な", "なら", "じゃ", "で"];

    public static bool Is(char c) => c is >= 'ぁ' and <= 'ゖ' or >= 'ァ' and <= 'ヺ' or 'ー' or 'ヽ' or 'ゝ';

    /// <param name="text">Only kana and kanji, without spaces.</param>
    public static string Write(string text)
    {
        var words = Read(text);
        var result = new StringBuilder();
        var sound = new StringBuilder();
        for (int i = 0; i < words.Count; i++)
        {
            if (i > 0 && !Joins(words[i - 1], words[i])) Finish();
            sound.Append(words[i].Sound);
        }
        Finish();
        return result.ToString();

        void Finish()
        {
            if (result.Length > 0) result.Append(' ');
            result.Append(Letters(sound.ToString()));
            sound.Clear();
        }
    }

    private static List<Word> Read(string text)
    {
        var words = new List<Word>();
        lock (Busy)
        {
            _dictionary ??= new(new StringReader(""), null, false, JapaneseTokenizerMode.NORMAL);
            var (surface, reading, kind) = (_dictionary.GetAttribute<ICharTermAttribute>(), _dictionary.GetAttribute<IReadingAttribute>(), _dictionary.GetAttribute<IPartOfSpeechAttribute>());
            _dictionary.SetReader(new StringReader(text));
            try
            {
                _dictionary.Reset();
                while (_dictionary.IncrementToken())
                {
                    string word = surface.ToString()!;
                    words.Add(new(word, Usual.GetValueOrDefault(word) ?? Spoken(reading.GetReading(), reading.GetPronunciation()) ?? word, kind.GetPartOfSpeech() ?? ""));
                }
                _dictionary.End();
            }
            finally { _dictionary.Dispose(); } // Only ends this text; the tokenizer takes the next one.
        }
        for (int i = words.Count - 1; i > 0; i--)
        {
            var (before, now) = (words[i - 1], words[i]);
            if (now.Text == "人" && Usual.TryGetValue(before.Text + "人", out var people))
            {
                words[i - 1] = new(before.Text + "人", people, before.Kind);
                words.RemoveAt(i);
            }
            else if (before.Text == "何" && now.Text[0] is 'で' or 'だ' or 'の' or 'と' or 'な') words[i - 1] = before with { Sound = "ナン" };
        }
        return words;
    }

    /// <summary>は and へ are written "ha" and "he" but said "wa" and "e" between words.</summary>
    private static string? Spoken(string? reading, string? said)
    {
        if (reading is null || said is null || reading.Length != said.Length) return reading;
        var result = reading.ToCharArray();
        for (int i = 0; i < result.Length; i++)
            if (result[i] == 'ハ' && said[i] == 'ワ' || result[i] == 'ヘ' && said[i] == 'エ') result[i] = said[i];
        return new(result);
    }

    /// <summary>"aishite" and "wasurenai" are one word each, "kimi wa" are two.</summary>
    private static bool Joins(Word before, Word now)
    {
        string kind = now.Kind, text = now.Text;
        if (before.Kind.StartsWith("接頭詞")) return true;
        if (kind.StartsWith("助動詞")) return !Alone.Contains(text);
        if (kind.StartsWith("助詞-接続助詞")) return text is "て" or "で" or "ば" or "ちゃ" or "じゃ" or "たり" or "だり" or "ても";
        if (kind.StartsWith("動詞-接尾") || kind.StartsWith("名詞-接尾") || kind.StartsWith("形容詞-接尾")) return true;
        if (kind.StartsWith("動詞-非自立")) return text[0] is 'て' or 'で' or 'ち' or 'じ' or 'と';
        if (kind.StartsWith("名詞-非自立")) return text == "ん";
        return kind.StartsWith("名詞-数") && before.Kind.StartsWith("名詞-数");
    }

    // ---- Kana ---------------------------------------------------------------

    private const string Kana = "アイウエオカキクケコガギグゲゴサシスセソザジズゼゾタチツテトダヂヅデドナニヌネノハヒフヘホバビブベボパピプペポマミムメモヤユヨラリルレロワヰヱヲヴ";
    private static readonly string[] Said = ("a i u e o ka ki ku ke ko ga gi gu ge go sa shi su se so za ji zu ze zo ta chi tsu te to da ji zu de do na ni nu ne no ha hi fu he ho "
        + "ba bi bu be bo pa pi pu pe po ma mi mu me mo ya yu yo ra ri ru re ro wa i e o vu").Split(' ');

    internal static string Letters(string kana)
    {
        var result = new StringBuilder();
        bool twice = false;
        for (int i = 0; i < kana.Length; i++)
        {
            char c = Big(kana[i]), next = i + 1 < kana.Length ? Big(kana[i + 1]) : ' ';
            if (c == 'ッ') { twice = true; continue; }
            if (c == 'ン')
            {
                result.Append("ャュョアイウエオヤユヨ".Contains(next) && next != ' ' ? "n'" : "n");
                continue;
            }
            if (c == 'ー')
            {
                if (result.Length > 0 && "aiueo".Contains(result[^1])) result.Append(result[^1]);
                continue;
            }
            int small = "ァィゥェォ".IndexOf(c), at = Kana.IndexOf(c);
            string sound = small >= 0 ? "aiueo"[small].ToString() : "ャュョ".IndexOf(c) is >= 0 and var y ? new[] { "ya", "yu", "yo" }[y] : at >= 0 ? Said[at] : c.ToString();
            if (at >= 0 && "ャュョ".Contains(next) && sound.Length > 1 && sound[^1] is 'i' or 'e' or 'u')
            {
                sound = sound[..^1] + (sound is "shi" or "chi" or "ji" ? "" : "y") + "auo"["ャュョ".IndexOf(next)];
                i++;
            }
            else if (at >= 0 && "ァィゥェォ".IndexOf(next) is >= 0 and var other && "ウヴフテデトドシチジツクグ".Contains(c))
            {
                char vowel = "aiueo"[other];
                // "なぁ" only draws the vowel out, "ファ" makes a new sound.
                if (sound[^1] != vowel || c is 'ウ')
                {
                    sound = c switch { 'ウ' => "w", 'ク' => "kw", 'グ' => "gw", _ => sound[..^1] } + vowel;
                    i++;
                }
            }
            if (twice) result.Append(sound.StartsWith("ch") ? 't' : sound[0] is 'a' or 'i' or 'u' or 'e' or 'o' ? "" : sound[0]);
            twice = false;
            result.Append(sound);
        }
        return result.ToString();
    }

    /// <summary>Hiragana to katakana, so that one table does.</summary>
    private static char Big(char c) => c is >= 'ぁ' and <= 'ゖ' ? (char)(c + 0x60) : c;
}
