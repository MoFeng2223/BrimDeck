using System.Globalization;
using System.Windows.Controls;
using System.Windows.Media;

namespace BrimDeck;

// The linked InkCentredText.cs lines a band's words or a partner's up by MarkedLine.LetterMiddle, and the words of a control by LineMiddle, which measure the letters as
// the collapsed row does (CompactText); this project links neither. No test here gives a text a band or a partner, or sets Drawn, so the middle
// of the first line's ink serves.
internal static class MarkedLine
{
    internal static double Centred(double height, double middle, double pixels) => Math.Floor(Math.Round((height / 2 - middle) * pixels, 3) + .5) / pixels;
    internal static double LineMiddle(TextBlock block, double pixels) => LetterMiddle(block, pixels);

    internal static double LetterMiddle(TextBlock block, double pixels)
    {
        var face = new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch);
        var line = new FormattedText(block.Text.Length > 0 ? block.Text : "国", CultureInfo.CurrentUICulture, block.FlowDirection, face,
            block.FontSize, Brushes.Black, null, TextOptions.GetTextFormattingMode(block), pixels);
        return block.Padding.Top + line.Baseline + line.OverhangAfter - line.Extent / 2;
    }
}
