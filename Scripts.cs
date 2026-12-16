using System.Runtime.InteropServices;
using System.Text;

namespace Divi;

/// <summary>Chinese, Thai, Greek and the scripts that Windows itself can write in English letters. All of it works offline.</summary>
internal static class Scripts
{
    // ---- Built into Windows -------------------------------------------------

    /// <summary>The text in plain letters, or unchanged where Windows has no rules for it.</summary>
    public static string ByWindows(string text, string rules = "Any-Latin; Latin-ASCII")
    {
        try
        {
            var converter = Icu.utrans_openU(rules, -1, 0, 0, 0, 0, out int error);
            if (error > 0) return text;
            try
            {
                // Chinese needs the most room: one sign can become "zhuang ".
                var letters = new char[text.Length * 8 + 16];
                text.CopyTo(0, letters, 0, text.Length);
                int length = text.Length, limit = length;
                Icu.utrans_transUChars(converter, letters, ref length, letters.Length, 0, ref limit, out error);
                return error > 0 ? text : new string(letters, 0, length).Replace('ǝ', 'e').Replace("'", "").Replace("ʿ", "").Replace("ʾ", "");
            }
            finally { Icu.utrans_close(converter); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return text; }
    }

    private static List<string> Words(string text, string language)
    {
        var words = new List<string>();
        var memory = Marshal.StringToHGlobalUni(text); // Has to stay in place while Windows looks at it.
        try
        {
            var breaks = Icu.ubrk_open(1, language, memory, text.Length, out int error);
            if (error > 0) return [text];
            for (int from = 0, to = Icu.ubrk_next(breaks); to > from; from = to, to = Icu.ubrk_next(breaks)) words.Add(text[from..to]);
            Icu.ubrk_close(breaks);
            return words;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return [text]; }
        finally { Marshal.FreeHGlobal(memory); }
    }

    private static class Icu
    {
        private const string Dll = "icu.dll";
        [DllImport(Dll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr utrans_openU(string id, int length, int direction, IntPtr rules, int rulesLength, IntPtr where, out int error);
        [DllImport(Dll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        public static extern void utrans_transUChars(IntPtr converter, [In, Out] char[] text, ref int length, int room, int start, ref int limit, out int error);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void utrans_close(IntPtr converter);
        [DllImport(Dll, CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr ubrk_open(int kind, string language, IntPtr text, int length, out int error);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int ubrk_next(IntPtr breaks);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void ubrk_close(IntPtr breaks);
    }

    // ---- Chinese ------------------------------------------------------------

    /// <summary>Some signs have two readings. Windows always takes the first, so the words that need the other one are listed.</summary>
    private static readonly Dictionary<string, string> ChineseWords = Read("""
        音乐 yin yue|音樂 yin yue|乐队 yue dui|樂隊 yue dui|乐章 yue zhang|樂章 yue zhang|乐曲 yue qu|快乐 kuai le|快樂 kuai le|重新 chong xin|重逢 chong feng|重来 chong lai|重來 chong lai
        重复 chong fu|重複 chong fu|重叠 chong die|重疊 chong die|重演 chong yan|重重 chong chong|重要 zhong yao|银行 yin hang|銀行 yin hang|一行 yi hang|两行 liang hang|兩行 liang hang|行行 hang hang
        睡觉 shui jiao|睡覺 shui jiao|一觉 yi jiao|一覺 yi jiao|了解 liao jie|不了 bu liao|得了 de liao|了结 liao jie|了結 liao jie|了不起 liao bu qi|为了 wei le|為了 wei le|除了 chu le
        地方 di fang|大地 da di|土地 tu di|天地 tian di|地球 di qiu|地上 di shang|地下 di xia|地图 di tu|地圖 di tu|地铁 di tie|地鐵 di tie|原地 yuan di|各地 ge di|目的地 mu di di|目的 mu di|的确 di que|的確 di que
        地点 di dian|地點 di dian|地狱 di yu|地獄 di yu|地平线 di ping xian|地平線 di ping xian|墓地 mu di|草地 cao di|雪地 xue di|遍地 bian di|满地 man di|滿地 man di|一地 yi di|之地 zhi di|地老天荒 di lao tian huang|落地 luo di
        便宜 pian yi|弹琴 tan qin|彈琴 tan qin|弹奏 tan zou|彈奏 tan zou|弹着 tan zhe|彈著 tan zhe|弹吉他 tan ji ta|彈吉他 tan ji ta|还给 huan gei|還給 huan gei|归还 gui huan|歸還 gui huan|还你 huan ni|還你 huan ni|偿还 chang huan|償還 chang huan
        都市 du shi|首都 shou du|成都 cheng du|睡着 shui zhao|睡著 shui zhao|着急 zhao ji|著急 zhao ji|着迷 zhao mi|著迷 zhao mi|着火 zhao huo|沉着 chen zhuo|执着 zhi zhuo|執著 zhi zhuo|著名 zhu ming
        朝阳 zhao yang|朝陽 zhao yang|朝夕 zhao xi|朝朝 zhao zhao|朝暮 zhao mu|今朝 jin zhao|曲调 qu diao|曲調 qu diao|单调 dan diao|單調 dan diao|音调 yin diao|音調 yin diao|强调 qiang diao|強調 qiang diao
        角色 jue se|主角 zhu jue|配角 pei jue|模样 mu yang|模樣 mu yang|似的 shi de|沉没 chen mo|沉沒 chen mo|淹没 yan mo|淹沒 yan mo|埋没 mai mo|埋沒 mai mo|没收 mo shou|投降 tou xiang|暖和 nuan huo
        西藏 xi zang|宝藏 bao zang|寶藏 bao zang|成长 cheng zhang|成長 cheng zhang|长大 zhang da|長大 zhang da|长发 chang fa|長髮 chang fa|生长 sheng zhang|生長 sheng zhang|漫长 man chang|漫長 man chang|长夜 chang ye|長夜 chang ye|很长 hen chang|很長 hen chang|长久 chang jiu|長久 chang jiu|长长 chang chang|長長 chang chang|多长 duo chang|多長 duo chang|长路 chang lu|長路 chang lu
        传奇 chuan qi|傳奇 chuan qi|传说 chuan shuo|傳說 chuan shuo|自传 zi zhuan|自傳 zi zhuan|差别 cha bie|差別 cha bie|出差 chu chai|参差 cen ci|系上 ji shang|系着 ji zhe|校对 jiao dui|处处 chu chu|處處 chu chu|少年 shao nian
        """);
    private static readonly int LongestChinese = ChineseWords.Keys.Max(k => k.Length);

    private static Dictionary<string, string> Read(string list) =>
        list.Split(['|', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(w => w.Split(' ', 2)).ToDictionary(w => w[0], w => w[1]);

    public static string Chinese(string text)
    {
        var result = new StringBuilder();
        int plain = 0;
        for (int i = 0; i < text.Length;)
        {
            int length = Math.Min(LongestChinese, text.Length - i);
            while (length > 1 && !ChineseWords.ContainsKey(text.Substring(i, length))) length--;
            if (length < 2) { i++; continue; }
            Add(plain, i);
            Space().Append(ChineseWords[text.Substring(i, length)]);
            plain = i += length;
        }
        Add(plain, text.Length);
        return result.ToString();

        void Add(int from, int to) { if (to > from) Space().Append(ByWindows(text[from..to], "Han-Latin; Latin-ASCII").Trim()); }
        StringBuilder Space() => result.Length > 0 ? result.Append(' ') : result;
    }

    // ---- Greek --------------------------------------------------------------

    private static readonly Dictionary<char, string> GreekLetters = "α a|β v|γ g|δ d|ε e|ζ z|η i|θ th|ι i|κ k|λ l|μ m|ν n|ξ x|ο o|π p|ρ r|σ s|ς s|τ t|υ y|φ f|χ ch|ψ ps|ω o"
        .Split('|').ToDictionary(p => p[0], p => p[2..]);

    public static string Greek(string word)
    {
        // Without accents, but remembering them: "άι" are two sounds, "αι" is one.
        var letters = new StringBuilder();
        var apart = new HashSet<int>();
        foreach (char c in word.Normalize(NormalizationForm.FormD))
        {
            if (c is not (>= '\u0300' and <= '\u036F')) letters.Append(c);
            else if (c == '\u0301') apart.Add(letters.Length - 1); // The accent is on the first of the two,
            else if (c == '\u0308') apart.Add(letters.Length - 2); // or the second one has dots.
        }
        string plain = letters.ToString();
        string small = plain.ToLowerInvariant();
        var result = new StringBuilder();
        for (int i = 0; i < small.Length; i++)
        {
            string two = i + 1 < small.Length && !apart.Contains(i) ? small.Substring(i, 2) : "";
            char after = i + 2 < small.Length ? small[i + 2] : ' ';
            string sound = two switch
            {
                "ου" => "ou",
                "αυ" or "ευ" => (two[0] == 'α' ? "a" : "e") + ("θκξπσςτφχψ ".Contains(after) ? "f" : "v"),
                "ει" or "οι" => "i",
                "αι" => "e",
                "μπ" when i == 0 => "b",
                "ντ" when i == 0 => "d",
                "γγ" => "ng",
                "γκ" => i == 0 ? "g" : "ng",
                _ => "",
            };
            bool pair = sound != "";
            if (!pair) sound = GreekLetters.GetValueOrDefault(small[i], small[i].ToString());
            result.Append(char.IsUpper(plain[i]) ? char.ToUpperInvariant(sound[0]) + sound[1..] : sound);
            if (pair) i++;
        }
        return result.ToString();
    }

    // ---- Thai ---------------------------------------------------------------

    private static readonly Dictionary<char, string> ThaiStarts = ("ก k|ข kh|ฃ kh|ค kh|ฅ kh|ฆ kh|ง ng|จ ch|ฉ ch|ช ch|ซ s|ฌ ch|ญ y|ฎ d|ฏ t|ฐ th|ฑ th|ฒ th|ณ n|ด d|ต t|ถ th|ท th|ธ th|น n|บ b|ป p|ผ ph|ฝ f|พ ph|ฟ f|ภ ph|ม m|ย y|ร r|ล l|ว w|ศ s|ษ s|ส s|ห h|ฬ l|อ |ฮ h")
        .Split('|').ToDictionary(p => p[0], p => p[2..]);
    private static readonly Dictionary<string, string> ThaiWords = Read("""
        สวัสดี sawatdi|ถนน thanon|ขนม khanom|ตลอด talot|ตลก talok|สนุก sanuk|สบาย sabai|สบายดี sabai di|ตลาด talat|อร่อย aroi|อยู่ yu|อย่า ya|อยาก yak|อย่าง yang|ก็ ko|ณ na|จริง ching|จริงๆ ching ching|ทราบ sap|ทราย sai|สร้าง sang|เสมอ samoe
        แสดง sadaeng|ขณะ khana|ชนะ chana|เพราะ phro|ฤดู ruedu|ธรรมดา thammada|พรุ่งนี้ phrung ni|ผ่าน phan|หวาน wan|ความ khwam|กว่า kwa|น้ำ nam|เธอ thoe|ไหม mai|ชีวิต chiwit|ปรารถนา pratthana|เสน่ห์ sane|มนุษย์ manut|หัวใจ hua chai|ดวงใจ duang chai|โทรศัพท์ thorasap|ประโยค prayok|เหตุ het|เหตุผล hetphon|สามารถ samat|ขอบคุณ khop khun|สวย suai|รวย ruai|ด้วย duai|ช่วย chuai
        """);

    public static string Thai(string text) => string.Join(' ', Words(text, "th").Select(w => ThaiWords.GetValueOrDefault(w) ?? ThaiWord(w)).Where(w => w != ""));

    private static string ThaiWord(string word)
    {
        // Tone marks don't change the letters, and a letter with the silencing mark is not said.
        var clean = new StringBuilder();
        foreach (char c in word)
        {
            if (c == '\u0E4C')
            {
                if (clean.Length > 1 && clean[^1] is '\u0E34' or '\u0E38') clean.Length--;
                if (clean.Length > 0) clean.Length--;
            }
            else if (c is not (>= '\u0E48' and <= '\u0E4B') and not 'ๆ' and not 'ฯ') clean.Append(c);
        }
        string w = clean.ToString();
        var result = new StringBuilder();
        for (int i = 0; i < w.Length;) i = Syllable(i);
        return result.ToString();

        char At(int i) => i >= 0 && i < w.Length ? w[i] : ' ';
        bool Letter(int i) => At(i) is >= 'ก' and <= 'ฮ';
        bool Sign(int i) => At(i) is >= 'ะ' and <= '\u0E3A' or '\u0E47';
        // The last sound belongs to this syllable unless it starts the next one.
        bool Ends(int i) => Letter(i) && !Sign(i + 1);

        int Syllable(int i)
        {
            if (At(i) is >= '๐' and <= '๙') { result.Append((char)('0' + At(i) - '๐')); return i + 1; }
            char lead = At(i) is >= 'เ' and <= 'ไ' ? At(i++) : ' ';
            if (!Letter(i)) { if (lead == ' ') result.Append(At(i)); return i + 1; }
            string start = ThaiStarts[At(i)];
            bool onset = lead != ' ' ? Letter(i + 1) : Letter(i + 1) && (Sign(i + 2) || At(i + 2) == 'อ' || Letter(i + 2));
            if (onset && At(i) == 'ห' && "งญนมยรลว".Contains(At(i + 1)) && (lead == ' ' || Sign(i + 2) || i + 2 >= w.Length || Letter(i + 2)) && !(At(i + 1) == 'ว' && lead == ' ' && At(i + 2) == 'ง')) start = ThaiStarts[At(++i)];
            else if (onset && "กขคตปผพ".Contains(At(i)) && "รล".Contains(At(i + 1)) && !(At(i + 1) == 'ร' && At(i + 2) == 'ร') || onset && "กขค".Contains(At(i)) && At(i + 1) == 'ว' && (Sign(i + 2) || lead != ' ')) start += ThaiStarts[At(++i)];
            i++;
            result.Append(start);

            string vowel;
            switch (lead)
            {
                case 'ไ' or 'ใ':
                    result.Append("ai");
                    return At(i) == 'ย' ? i + 1 : i;
                case 'โ':
                    vowel = "o";
                    if (At(i) == 'ะ') i++;
                    break;
                case 'แ':
                    vowel = "ae";
                    if (At(i) is 'ะ' or '\u0E47') i++;
                    break;
                case 'เ':
                    if (At(i) == '\u0E35' && At(i + 1) == 'ย') { vowel = "ia"; i += 2; }
                    else if (At(i) == '\u0E37' && At(i + 1) == 'อ') { vowel = "uea"; i += 2; }
                    else if (At(i) == 'า') { result.Append(At(i + 1) == 'ะ' ? "o" : "ao"); return At(i + 1) == 'ะ' ? i + 2 : i + 1; }
                    else if (At(i) == 'อ') { vowel = "oe"; i++; }
                    else if (At(i) == '\u0E34') { vowel = "oe"; i++; }
                    else if (At(i) == 'ย' && !Sign(i + 1)) { result.Append("oei"); return i + 1; }
                    else { vowel = "e"; if (At(i) is 'ะ' or '\u0E47') i++; }
                    break;
                default:
                    if (At(i) == '\u0E31' && At(i + 1) == 'ว') { vowel = "ua"; i += 2; if (At(i) == 'ะ') i++; }
                    else if (At(i) == '\u0E31') { vowel = "a"; i++; }
                    else if (At(i) == 'ำ') { result.Append("am"); return i + 1; }
                    else if (At(i) == 'ะ') { result.Append('a'); return i + 1; }
                    else if (At(i) == 'า') { vowel = "a"; i++; }
                    else if (At(i) is '\u0E34' or '\u0E35') { vowel = "i"; i++; }
                    else if (At(i) is '\u0E36' or '\u0E37') { vowel = "ue"; i++; if (At(i) == 'อ') i++; }
                    else if (At(i) is '\u0E38' or '\u0E39') { vowel = "u"; i++; }
                    else if (At(i) == '\u0E47' && At(i + 1) == 'อ') { vowel = "o"; i += 2; }
                    else if (At(i) == '\u0E47') { vowel = "o"; i++; }
                    else if (At(i) == 'อ' && !Sign(i + 1)) { vowel = "o"; i++; }
                    else if (At(i) == 'ร' && At(i + 1) == 'ร') { vowel = Ends(i + 2) ? "a" : "an"; i += 2; }
                    else if (At(i) == 'ว' && Ends(i + 1)) { vowel = "ua"; i++; }
                    else if (Ends(i)) vowel = "o";
                    else { result.Append('a'); return i; }
                    break;
            }
            result.Append(vowel);
            if (!Ends(i) || At(i) == 'อ' || At(i) == 'ห') return i;
            result.Append(At(i) switch
            {
                'ก' or 'ข' or 'ค' or 'ฆ' => "k",
                'ง' => "ng",
                'น' or 'ณ' or 'ญ' or 'ร' or 'ล' or 'ฬ' => "n",
                'ม' => "m",
                'บ' or 'ป' or 'พ' or 'ฟ' or 'ภ' => "p",
                'ย' => "i",
                'ว' => "o",
                _ => "t",
            });
            return i + 1;
        }
    }
}
