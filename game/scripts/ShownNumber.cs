using System;
using System.Globalization;

namespace Kontraband.Game;

// Čísla, ktoré hráč vidí, s desatinnou čiarkou. Výpočty ostávajú s bodkou, takže sa tu iba formátuje text.
public static class ShownNumber
{
    // Pevný formát (napr. "F1"); záporná nula sa zobrazí ako nula, aby sa nezdalo, že hodnota je záporná.
    public static string Fixed(double value, string format)
    {
        string text = value.ToString(format, CultureInfo.InvariantCulture);
        bool negativeZero = text.StartsWith('-') && text.TrimStart('-').Trim('0', '.').Length == 0;
        return (negativeZero ? text[1..] : text).Replace('.', ',');
    }

    // Najviac šesť platných číslic; nuly na konci sa vynechajú, takže 3.3636 je „3,3636“ a 0.3 je „0,3“.
    public static string Significant(double value)
    {
        if (!double.IsFinite(value))
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        if (value == 0)
        {
            return "0";
        }

        int magnitude = (int)Math.Floor(Math.Log10(Math.Abs(value)));
        int decimals = Math.Clamp(5 - magnitude, 0, 30);
        string text = value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        if (text.Contains('.'))
        {
            text = text.TrimEnd('0').TrimEnd('.');
        }

        if (text == "-0")
        {
            text = "0";
        }

        return text.Replace('.', ',');
    }
}
