using System;
using System.Drawing;
using System.Globalization;

namespace TaskbarSelect
{
    // Custom colors are opaque sRGB. Store the original choice, then derive
    // theme-specific paint colors without ever changing the user's hex value.
    internal static class AccentColors
    {
        internal static bool TryRgb(string value, out int rgb)
        {
            rgb = 0;
            if (value == null || value.Length != 7 || value[0] != '#') return false;
            int result = 0;
            for (int i = 1; i < value.Length; i++) {
                char c = value[i];
                int digit;
                if (c >= '0' && c <= '9') digit = c - '0';
                else if (c >= 'a' && c <= 'f') digit = c - 'a' + 10;
                else if (c >= 'A' && c <= 'F') digit = c - 'A' + 10;
                else return false;
                result = result * 16 + digit;
            }
            rgb = result;
            return true;
        }

        internal static string Hex(int rgb)
        { return "#" + (rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture); }

        internal static string FromInput(string value)
        {
            string text = (value ?? "").Trim();
            if (text.Length == 6) text = "#" + text;
            int rgb;
            return TryRgb(text, out rgb) ? Hex(rgb) : null;
        }

        static int Channel(double value)
        { return Math.Min(255, Math.Max(0, (int)(value + .5))); }
        internal static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb(Channel(a.R + (b.R - a.R) * t),
                Channel(a.G + (b.G - a.G) * t), Channel(a.B + (b.B - a.B) * t));
        }
        static double Linear(byte channel)
        {
            double c = channel / 255.0;
            return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
        }
        internal static double Luminance(Color color)
        { return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B); }

        // Adjust just enough to keep an edge visible on the selected theme.
        // The quiet frame mixes in neutral gray, so measure that result too.
        // The palette caches these calculations, outside the animation loop.
        static Color Balance(Color color, bool dark, double limit, bool muted)
        {
            Color end = dark ? Color.White : Color.Black;
            Color neutral = FocusAppearance.Neutral(dark);
            int low = -1, high = 256;
            Color accepted = end;
            while (high - low > 1) {
                int amount = low < 0 ? 0 : (low + high) / 2;
                Color candidate = Mix(color, end, amount / 256.0);
                double luminance = Luminance(muted ? Mix(neutral, candidate, dark ? .62 : .81) : candidate);
                if (dark ? luminance >= limit : luminance <= limit) { high = amount; accepted = candidate; }
                else low = amount;
            }
            return accepted;
        }

        internal static Color Custom(Color color, bool dark)
        { return Balance(color, dark, dark ? .13 : .248, true); }
        internal static Color Controls(Color color, bool dark)
        { return Balance(color, dark, dark ? .27 : .16, false); }

        internal static Color Hover(Color focus, bool dark)
        {
            int low = Math.Min(focus.R, Math.Min(focus.G, focus.B));
            int high = Math.Max(focus.R, Math.Max(focus.G, focus.B));
            int span = high - low;
            Color hover;
            if (span < 22) {
                // Grays have no reliable opposite hue. Use a distinct warm
                // or cool cue instead of reflecting gray back into gray.
                bool warm = focus.B > focus.R || (focus.B == focus.R && Luminance(focus) > .28);
                hover = dark ? (warm ? Color.FromArgb(255, 158, 56) : Color.FromArgb(77, 204, 255)) :
                    (warm ? Color.FromArgb(162, 68, 4) : Color.FromArgb(7, 99, 181));
            } else {
                int sum = low + high;
                hover = Color.FromArgb(sum - focus.R, sum - focus.G, sum - focus.B);
                if (span < 77) {
                    double boost = Math.Min(1, (77 - span) / 38.0);
                    var vivid = Color.FromArgb(35 + (hover.R - low) * 203 / span,
                        35 + (hover.G - low) * 203 / span, 35 + (hover.B - low) * 203 / span);
                    hover = Mix(hover, vivid, boost);
                    if (dark) hover = Mix(hover, Color.White, .15 * boost);
                }
            }
            return Balance(hover, dark, dark ? .17 : .244, true);
        }
    }
}
