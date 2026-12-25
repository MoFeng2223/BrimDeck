using System.Globalization;
using System.Text;

namespace BrimDeck.Core;

// A number typed into a field: full-width digits, signs and points are read as their plain forms, and its unit may follow it.
public static class TypedNumber
{
    // Null when it is no number.
    public static double? Parse(string? typed, string unit = "")
    {
        string text = (typed ?? "").Normalize(NormalizationForm.FormKC).Trim().Replace('。', '.').Replace('−', '-').Replace('–', '-');
        if (unit.Length > 0 && text.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) text = text[..^unit.Length].TrimEnd();
        return double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number) ? number : null;
    }
}
