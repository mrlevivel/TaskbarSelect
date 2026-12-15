using System;
using System.Collections.Generic;
using System.Drawing;

namespace TaskbarSelect
{
    internal enum FocusIndicatorMode { Off = 0, MutedFrame = 1, InsetEdge = 2 }
    internal enum FocusFrameFinish { MutedEdge = 0, AccentOutline = 1 }
    // Values are persisted and sent to the optional administrator helper.
    internal enum FocusLightingMode { None = 0, SubtleGlow = 1, Illuminated = 2, EnergyFlow = 3, Settle = 5, Corners = 6 }

    internal static class FocusAppearance
    {
        sealed class Palette
        {
            internal readonly string Name;
            internal readonly Color LightAccent, DarkAccent, LightFrame, DarkFrame;
            internal readonly Color LightHover, DarkHover, LightControl, DarkControl;
            internal readonly int Family, FamilyOrder;
            internal Palette(string name, int lightAccent, int darkAccent, int lightFrame, int darkFrame, int family, int familyOrder)
            {
                Name = name; LightAccent = Rgb(lightAccent); DarkAccent = Rgb(darkAccent);
                LightFrame = Rgb(lightFrame); DarkFrame = Rgb(darkFrame);
                Family = family; FamilyOrder = familyOrder;
                LightControl = LightAccent; DarkControl = DarkAccent;
                LightHover = AccentColors.Hover(LightAccent, false);
                DarkHover = AccentColors.Hover(DarkAccent, true);
            }
            internal Palette(int rgb)
            {
                Name = AccentColors.Hex(rgb);
                Family = -1;
                Color raw = Rgb(rgb);
                LightAccent = AccentColors.Custom(raw, false); DarkAccent = AccentColors.Custom(raw, true);
                LightControl = AccentColors.Controls(raw, false); DarkControl = AccentColors.Controls(raw, true);
                LightFrame = AccentColors.Mix(Neutral(false), LightAccent, .72);
                DarkFrame = AccentColors.Mix(Neutral(true), DarkAccent, .72);
                LightHover = AccentColors.Hover(LightAccent, false);
                DarkHover = AccentColors.Hover(DarkAccent, true);
            }
        }

        static readonly string[] families = { "Default", "Warm", "Greens", "Cool", "Neutrals" };
        static readonly Palette[] palettes = {
            // Original keeps the released app's accent exactly, rather than a mockup approximation.
            new Palette("Original", 0x007359, 0x5CDDB7, 0x83958F, 0x8BABA8, 2, 0),
            new Palette("Coral", 0xC36355, 0xF19080, 0xA9928C, 0xBD9A93, 1, 2),
            new Palette("Mint", 0x3B977A, 0xA1E5BC, 0x899B90, 0x9CB7A7, 2, 1),
            new Palette("Lavender", 0x8B6FB2, 0xC2A8E8, 0x988BAA, 0xAC9BBE, 3, 2),
            new Palette("Sky", 0x3A8DBA, 0x8BCDF0, 0x869AA8, 0x94AFBD, 3, 0),
            new Palette("Peach", 0xC47D50, 0xF0B58A, 0xAB9787, 0xBDA895, 1, 3),
            new Palette("Blaze Orange", 0xBD681F, 0xF58B38, 0xAB9582, 0xBB9C80, 1, 4),
            new Palette("Forest Green", 0x3F8656, 0x78BD86, 0x8D9C8D, 0x9CAF9C, 0, 0),
            new Palette("Rose", 0xA94C64, 0xD98A9D, 0xA58E95, 0xB39AA3, 1, 1),
            new Palette("Amber", 0xA06D23, 0xDBAC60, 0xA39780, 0xB8AA8B, 1, 5),
            new Palette("Olive", 0x738449, 0xA6B879, 0x939B83, 0xA6B28F, 2, 3),
            new Palette("Slate", 0x64768B, 0xA3B4C7, 0x8B95A2, 0x9EACBB, 4, 1),
            new Palette("Sand", 0x907B51, 0xCCB991, 0xA09582, 0xB5AA96, 4, 0),
            new Palette("Ruby", 0xB93950, 0xEE6677, 0xA8868F, 0xBA909B, 1, 0),
            new Palette("Cobalt", 0x245BCD, 0x6C9EFF, 0x8593AA, 0x92A6C2, 3, 1),
            new Palette("Violet", 0x7A45CB, 0xB780FF, 0x9885AC, 0xA894C3, 3, 3),
            new Palette("Lime", 0x6A8516, 0xBBD943, 0x959D76, 0xADB98B, 2, 2)
        };

        // Keep only the current custom palette on each rendering thread.
        [ThreadStatic] static Palette custom;
        static Color Rgb(int value) { return Color.FromArgb((value >> 16) & 255, (value >> 8) & 255, value & 255); }
        static Palette Find(string value)
        {
            string name = value == null ? "" : value.Trim();
            if (name.Length == 7 && name[0] == '#') {
                if (custom != null && name == custom.Name) return custom;
                int rgb;
                if (AccentColors.TryRgb(name, out rgb)) return custom = new Palette(rgb);
            }
            // Teal is the visible name. Original remains the stable storage ID
            // used by released profiles, history and palette metadata.
            if (String.Equals(name, "Teal", StringComparison.OrdinalIgnoreCase)) name = "Original";
            foreach (Palette palette in palettes)
                if (String.Equals(palette.Name, name, StringComparison.OrdinalIgnoreCase)) return palette;
            return palettes[0];
        }
        internal static string AccentStorageName(string value) { return Find(value).Name; }
        internal static string NormalizeAccent(string value) { return AccentStorageName(value); }
        internal static string AccentLabel(string value)
        { string stored = AccentStorageName(value); return stored == "Original" ? "Teal" : stored[0] == '#' ? "Custom " + stored : stored; }
        internal static string[] AccentLabels
        {
            get {
                var names = new string[palettes.Length];
                for (int index = 0; index < names.Length; index++) names[index] = AccentLabel(palettes[index].Name);
                return names;
            }
        }
        internal static string[] AccentFamilyLabels { get { return (string[])families.Clone(); } }
        internal static string AccentFamily(string preset)
        { int family = Find(preset).Family; return family < 0 ? "Custom" : families[family]; }
        internal static string[] AccentFamilyPresets(string family)
        {
            int familyIndex = Array.IndexOf(families, family);
            var members = new List<Palette>();
            foreach (Palette palette in palettes) if (palette.Family == familyIndex) members.Add(palette);
            members.Sort(delegate(Palette first, Palette second) { return first.FamilyOrder.CompareTo(second.FamilyOrder); });
            var names = new string[members.Count];
            for (int index = 0; index < names.Length; index++) names[index] = members[index].Name;
            return names;
        }
        internal static FocusIndicatorMode NormalizeStyle(int value)
        { return value == 1 ? FocusIndicatorMode.MutedFrame : value == 2 ? FocusIndicatorMode.InsetEdge : FocusIndicatorMode.Off; }
        // Keep old persisted values readable without rewriting a profile merely
        // by opening the app. Both former enabled choices use the single frame.
        internal static FocusIndicatorMode FrameStyle(int value)
        { return NormalizeStyle(value) == FocusIndicatorMode.Off ? FocusIndicatorMode.Off : FocusIndicatorMode.InsetEdge; }
        internal static string FrameLabel(int value)
        { return FrameStyle(value) == FocusIndicatorMode.Off ? "Off" : "Focus frame"; }
        internal static FocusFrameFinish NormalizeFinish(int value)
        { return value == 1 ? FocusFrameFinish.AccentOutline : FocusFrameFinish.MutedEdge; }
        internal static string[] FinishLabels { get { return new[] { "Muted edge", "Accent outline" }; } }
        internal static string FinishLabel(int value) { return FinishLabels[(int)NormalizeFinish(value)]; }
        internal static string[] Presets
        {
            get {
                var names = new string[palettes.Length];
                for (int index = 0; index < names.Length; index++) names[index] = palettes[index].Name;
                return names;
            }
        }
        internal static string[] Labels { get { return new[] { "Off", "Muted frame", "Inset edge" }; } }
        internal static string[] LightingLabels { get { return new[] { "None", "Soft glow", "Illuminated", "Energy flow", "Settle", "Corners" }; } }
        // Positions in the picker and persisted values intentionally differ.
        // Private tests 8 and 9 used ID 4 for Glide. Keep 5 and 6 stable.
        static readonly FocusLightingMode[] lights = { FocusLightingMode.None, FocusLightingMode.SubtleGlow,
            FocusLightingMode.Illuminated, FocusLightingMode.EnergyFlow, FocusLightingMode.Settle, FocusLightingMode.Corners };
        internal static FocusLightingMode LightingAt(int index)
        { return index >= 0 && index < lights.Length ? lights[index] : FocusLightingMode.None; }
        internal static int LightingIndex(FocusLightingMode mode)
        { return Math.Max(0, Array.IndexOf(lights, mode)); }
        internal static int NormalizeLighting(int value)
        {
            if (value == 4) return (int)FocusLightingMode.Settle;
            return value >= 0 && value <= (int)FocusLightingMode.Corners ? value : -1;
        }
        internal static bool UsesLightingRenderer(FocusLightingMode light)
        { return light >= FocusLightingMode.Illuminated && light <= FocusLightingMode.Corners; }
        internal static bool Travels(FocusLightingMode light)
        { return light == FocusLightingMode.EnergyFlow; }
        internal static FocusLightingMode ResolveLighting(int value, bool legacyGlow)
        {
            int normalized = NormalizeLighting(value);
            return normalized < 0 ? (legacyGlow ? FocusLightingMode.SubtleGlow : FocusLightingMode.None) : (FocusLightingMode)normalized;
        }
        internal static Color Accent(string preset, bool dark)
        { Palette palette = Find(preset); return dark ? palette.DarkAccent : palette.LightAccent; }
        internal static Color ControlAccent(string preset, bool dark)
        { Palette palette = Find(preset); return dark ? palette.DarkControl : palette.LightControl; }
        internal static Color Hover(string preset, bool dark)
        { Palette palette = Find(preset); return dark ? palette.DarkHover : palette.LightHover; }

        // Keep the original numeric preset IDs. A separate tag identifies
        // exactly three RGB bytes in the existing numeric accent field.
        const int CustomTag = 0x1000000;
        internal static int AccentCode(string preset)
        {
            Palette p = Find(preset);
            int rgb;
            return AccentColors.TryRgb(p.Name, out rgb) ? CustomTag | rgb : Array.IndexOf(palettes, p);
        }
        internal static bool ValidAccentCode(long code)
        { return (code >= 0 && code < palettes.Length) || (code >= CustomTag && code < 2 * CustomTag); }
        internal static string AccentFromCode(int code)
        {
            if (!ValidAccentCode(code)) throw new ArgumentOutOfRangeException("code");
            return code < CustomTag ? palettes[code].Name : AccentColors.Hex(code);
        }
        internal static Color Neutral(bool dark) { return dark ? Rgb(0x535B65) : Rgb(0xC8CDD4); }
        internal static Color Frame(string preset, bool dark)
        { Palette palette = Find(preset); return Blend(dark ? palette.DarkFrame : palette.LightFrame, Neutral(dark), 55); }
        internal static Color Inset(string preset, bool dark)
        { Palette palette = Find(preset); return Blend(dark ? palette.DarkFrame : palette.LightFrame, Neutral(dark), 75); }
        static Color Blend(Color tint, Color neutral, int percent)
        {
            return Color.FromArgb((tint.R * percent + neutral.R * (100 - percent) + 50) / 100,
                (tint.G * percent + neutral.G * (100 - percent) + 50) / 100,
                (tint.B * percent + neutral.B * (100 - percent) + 50) / 100);
        }
    }
}
