using System.Globalization;
using System.Text.RegularExpressions;

namespace Divi;

/// <param name="Asked">What was typed, with "=" behind it.</param>
/// <param name="Text">As it is shown, such as "3.1069 miles".</param>
/// <param name="Plain">As it is copied: only the number, so that it can be pasted into a sheet or another calculator.</param>
internal sealed record Answer(string Asked, string Text, string Plain);

/// <summary>Sums and units typed into Search. Everything is worked out here, so there are no currencies: those would need the internet.</summary>
internal static partial class Calculator
{
    private static readonly Dictionary<string, (string Kind, double Size, string Name)> Units = MakeUnits();

    private static Dictionary<string, (string, double, string)> MakeUnits()
    {
        var all = new Dictionary<string, (string, double, string)>();
        // The first name of each is the one that is shown.
        void Add(string kind, params (string Names, double Size)[] units)
        {
            foreach (var (names, size) in units)
            {
                var list = names.Split(' ');
                foreach (string name in list) all[name] = (kind, size, list[0]);
            }
        }
        Add("length", ("mm millimeter millimeters millimetre millimetres", 0.001), ("cm centimeter centimeters centimetre centimetres", 0.01), ("m meter meters metre metres", 1),
            ("km kilometer kilometers kilometre kilometres kms", 1000), ("inches inch in", 0.0254), ("feet foot ft", 0.3048), ("yards yard yd", 0.9144), ("miles mile mi", 1609.344));
        Add("weight", ("mg milligram milligrams", 0.001), ("g gram grams", 1), ("kg kilo kilos kilogram kilograms kgs", 1000), ("tonnes tonne", 1_000_000), ("ounces ounce oz", 28.349523125), ("pounds pound lb lbs", 453.59237));
        Add("volume", ("ml milliliter milliliters millilitre millilitres", 1), ("litres litre liters liter l", 1000), ("cups cup", 236.5882365), ("gallons gallon", 3785.411784));
        Add("area", ("m² m2 sqm", 1), ("ft² ft2 sqft", 0.09290304), ("acres acre", 4046.8564224), ("hectares hectare ha", 10_000));
        Add("speed", ("km/h kmh kph", 1), ("mph", 1.609344), ("m/s", 3.6));
        Add("time", ("ms milliseconds millisecond", 0.001), ("seconds second sec secs s", 1), ("minutes minute min mins", 60), ("hours hour hr hrs h", 3600), ("days day", 86400), ("weeks week", 604800));
        Add("data", ("KB kb", 1 / 1024.0), ("MB mb", 1), ("GB gb", 1024), ("TB tb", 1024 * 1024));
        Add("temperature", ("°C c celsius", 1), ("°F f fahrenheit", 2), ("K k kelvin", 3));
        return all;
    }

    [GeneratedRegex(@"^(-?[\d.,]+)\s*([°a-z/²2]+)\s+(?:in|to|as|into)\s+([°a-z/²2]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Change();
    [GeneratedRegex(@"^\d{1,3}(,\d{2,3})*(\.\d+)?$|^\d*\.?\d+$|^\d+\.$")]
    private static partial Regex Number();
    [GeneratedRegex(@"\d[\d,]*\.?\d*|\.\d+")]
    private static partial Regex AnyNumber();

    /// <summary>Null for everything that isn't a sum: words, single numbers, names with numbers in them, dates.</summary>
    public static Answer? Of(string typed)
    {
        string text = typed.Trim().TrimEnd('=').TrimEnd();
        if (text.Length is 0 or > 200) return null;
        if (Change().Match(text) is { Success: true } m)
        {
            string plain = m.Groups[1].Value.TrimStart('-');
            if (!Number().IsMatch(plain) || Unit(m.Groups[2].Value) is not { } from || Unit(m.Groups[3].Value) is not { } to || from.Kind != to.Kind) return null;
            double value = double.Parse(m.Groups[1].Value.Replace(",", ""), CultureInfo.InvariantCulture);
            value = from.Kind == "temperature" ? Warmth(value, from.Size, to.Size) : value * from.Size / to.Size;
            return Show(value) is { } shown ? new($"{text} =", $"{shown} {to.Name}", shown.Replace(",", "")) : null;
        }
        return Sum(text) is { } sum && Show(sum) is { } answer ? new($"{text} =", answer, answer.Replace(",", "")) : null;
    }

    private static (string Kind, double Size, string Name)? Unit(string name) =>
        Units.TryGetValue(name, out var unit) || Units.TryGetValue(name.ToLowerInvariant(), out unit) ? unit : null;

    private static double Warmth(double value, double from, double to)
    {
        double celsius = from switch { 2 => (value - 32) * 5 / 9, 3 => value - 273.15, _ => value };
        return to switch { 2 => celsius * 9 / 5 + 32, 3 => celsius + 273.15, _ => celsius };
    }

    internal static string? Show(double value)
    {
        if (!double.IsFinite(value)) return null;
        double size = Math.Abs(value);
        if (size != 0 && size is >= 1e15 or < 1e-6 and > 0) return value.ToString("0.####e+0", CultureInfo.InvariantCulture);
        // Ten digits: past that, a sum like 0.1 + 0.2 shows how computers count.
        value = double.Parse(value.ToString("G10", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        string shown = value.ToString(size < 1 ? "#,0.########" : "#,0.####", CultureInfo.InvariantCulture);
        return shown == "-0" ? "0" : shown;
    }

    // ---- Sums ---------------------------------------------------------------

    private readonly record struct Part(double Value, bool Percent = false);

    private static double? Sum(string text)
    {
        // Every number by itself, so that "1,200" is one and "1,2" is none.
        foreach (Match number in AnyNumber().Matches(text)) if (!Number().IsMatch(number.Value)) return null;
        string s = text.Replace('×', '*').Replace('÷', '/').Replace('−', '-').Replace("**", "^").Replace(",", "");
        s = Regex.Replace(s, @"\bof\b", "*", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"(?<=[\d)%])\s*x\s*(?=[\d(.])", "*", RegexOptions.IgnoreCase);
        // "12 5" is not 125.
        if (Regex.IsMatch(s, @"[\d.)]\s+[\d.(]")) return null;
        s = Regex.Replace(s, @"\s+", "");
        if (s.Length < 3 || !Regex.IsMatch(s, @"^[\d.+\-*/()%^]+$") || !Regex.IsMatch(s[1..], @"[+\-*/%^]") || !s.Any(char.IsAsciiDigit)) return null;
        if (Regex.IsMatch(s, @"^[\d.]+%$")) return null;
        // Dates and telephone numbers are written like sums. Nobody wants them worked out.
        if (Regex.IsMatch(s, @"^\d{1,4}([-/.])\d{1,2}\1\d{1,4}$") || Regex.IsMatch(s, @"^\+?\d{2,}(-\d{3,}){1,}$")) return null;
        int at = 0, deep = 0;
        try
        {
            double value = Whole().Value;
            return at == s.Length ? value : null;
        }
        catch (FormatException) { return null; }

        bool Is(char c) => at < s.Length && s[at] == c;

        Part Whole()
        {
            if (++deep > 60) throw new FormatException();
            var left = Times();
            while (Is('+') || Is('-'))
            {
                bool plus = s[at++] == '+';
                var right = Times();
                // 1,200 + 18% means 18% of the 1,200.
                double more = right.Percent ? left.Value * right.Value : right.Value;
                left = new(plus ? left.Value + more : left.Value - more);
            }
            deep--;
            return left;
        }

        Part Times()
        {
            var left = Power();
            while (Is('*') || Is('/'))
            {
                bool times = s[at++] == '*';
                var right = Power();
                left = new(times ? left.Value * right.Value : left.Value / right.Value);
            }
            return left;
        }

        Part Power()
        {
            if (Is('-') || Is('+'))
            {
                if (++deep > 60) throw new FormatException();
                bool minus = s[at++] == '-';
                var after = Power();
                deep--;
                return minus ? after with { Value = -after.Value } : after;
            }
            var low = One();
            if (!Is('^')) return low;
            at++;
            if (++deep > 60) throw new FormatException();
            var high = Power();
            deep--;
            return new(Math.Pow(low.Value, high.Value));
        }

        Part One()
        {
            double value;
            if (Is('('))
            {
                at++;
                value = Whole().Value;
                if (!Is(')')) throw new FormatException();
                at++;
            }
            else
            {
                int from = at;
                while (at < s.Length && (char.IsAsciiDigit(s[at]) || s[at] == '.')) at++;
                if (!double.TryParse(s[from..at], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)) throw new FormatException();
            }
            if (!Is('%')) return new(value);
            at++;
            return new(value / 100, true);
        }
    }
}
