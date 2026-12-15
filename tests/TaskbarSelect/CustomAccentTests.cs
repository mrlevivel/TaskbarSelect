using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal static class CustomAccentTests
    {
        internal static void Run(Action<bool, string> check)
        {
            check(AccentColors.FromInput("  0011ff ") == "#0011FF" && AccentColors.FromInput("#a1B2c3") == "#A1B2C3" &&
                new Settings { AccentPreset = "#ff0000" }.AccentPreset == "#FF0000",
                "The editor accepts optional #, preserves leading zeros and normalizes case");
            foreach (string input in new[] { null, "", "#", "#123", "12345", "#FA11ZZ", "#FFFFFF00", "##111111",
                "#100 25", "0xFFEEDD", "#FF01\0D", "#12\uFF11abc" }) {
                check(AccentColors.FromInput(input) == null && new Settings { LastCustomAccent = input }.LastCustomAccent == null,
                    "Invalid or non-RGB input cannot become a remembered color");
            }
            var stored = new Settings { AccentPreset = "#0f1d2f", LastCustomAccent = "#0f1d2f" };
            var next = stored.Copy();
            next.AccentPreset = "Slate";
            check(stored.AccentPreset == "#0F1D2F" && next.Copy().LastCustomAccent == "#0F1D2F" &&
                next.AccentPreset == "Slate" && FocusAppearance.AccentLabel(stored.AccentPreset) == "Custom #0F1D2F",
                "The active and most recently used custom color round trip separately");
            string[] names = FocusAppearance.Presets;
            check(names.Select((name, i) => FocusAppearance.AccentCode(name) == i &&
                FocusAppearance.ValidAccentCode(i) && FocusAppearance.AccentFromCode(i) == name).All(x => x),
                "Named colors keep all released helper codes");
            foreach (long invalid in new[] { -1L, names.Length, 0xFFFFFF, 0x2000000, Int32.MaxValue, 0x101000000L, Int64.MaxValue })
                check(!FocusAppearance.ValidAccentCode(invalid) &&
                    !AdministratorSupport.ValidFocus(new long[] { 2, invalid, 0, 1, 4, 1, 0 }),
                    "Helper rejects out-of-range or untagged RGB values");
            Picker(check);
            CheckColors(check, names);
            Editor(check);
        }

        static void Picker(Action<bool, string> check)
        {
            var seed = new AccentHsv(.65, .8, .6);
            bool exact = true;
            for (int r = 0; r <= 255; r += 17)
            for (int g = 0; g <= 255; g += 17)
            for (int b = 0; b <= 255; b += 17) {
                var color = Color.FromArgb(r, g, b);
                exact &= seed.FromColor(color).Rgb.ToArgb() == color.ToArgb();
            }
            check(exact, "All 4096 sampled RGB choices survive picker conversion exactly");
            check(seed.FromColor(Color.Black).Hue == seed.Hue && seed.FromColor(Color.Black).Saturation == seed.Saturation &&
                seed.FromColor(Color.Gray).Hue == seed.Hue && seed.FromColor(Color.White).Hue == seed.Hue,
                "Desaturating or darkening does not reset the hue");
            check(new AccentHsv(1, 1, 1).Rgb.ToArgb() == Color.Red.ToArgb() &&
                new AccentHsv(0, 1, 1).Rgb.ToArgb() == Color.Red.ToArgb() &&
                new AccentHsv(-1, 1.2, -1).Rgb.ToArgb() == Color.Black.ToArgb(), "Hue endpoints meet and drag values stay bounded");

            using (var sample = new AppearancePreview { Size = new Size(400, 225) })
            using (var image = new Bitmap(400, 225)) {
                var front = sample.WindowBounds(false);
                var rear = sample.WindowBounds(true);
                foreach (string accent in new[] { "Blaze Orange", "#FBAAA1", "#646464" })
                foreach (bool swap in new[] { false, true }) {
                    sample.SetPreview(FocusIndicatorMode.InsetEdge, FocusLightingMode.None, accent, 1, swap, true);
                    sample.DrawToBitmap(image, sample.ClientRectangle);
                    int focus = FocusAppearance.Accent(accent, Ui.Dark).ToArgb();
                    int hover = FocusAppearance.Hover(accent, Ui.Dark).ToArgb();
                    check(image.GetPixel(front.Right - 1, front.Top + 45).ToArgb() == (swap ? hover : focus) &&
                        image.GetPixel(rear.Left, rear.Top + 45).ToArgb() == (swap ? focus : hover) &&
                        image.GetPixel(rear.Right - 1, front.Top + 12).ToArgb() != (swap ? focus : hover) && !sample.AnimationRunning,
                        "The back edge is visible only behind the foreground illustration " + accent + "/" + swap);
                }
                sample.SetPreview(FocusIndicatorMode.Off, FocusLightingMode.None, "Blaze Orange", 1, false, true);
                sample.DrawToBitmap(image, sample.ClientRectangle);
                check(!sample.AnimationRunning &&
                    image.GetPixel(rear.Left, rear.Top + 45).ToArgb() != FocusAppearance.Hover("Blaze Orange", Ui.Dark).ToArgb(),
                    "Focus frame Off also removes the comparison border");
            }
        }

        static void CheckColors(Action<bool, string> check, string[] names)
        {
            var target = new FocusIndicatorTarget { Frame = new Rectangle(50, 50, 540, 260), Corner = 8, Dpi = 96,
                Monitors = new[] { new Rectangle(0, 0, 1000, 800) } };
            var custom = new[] { "#000000", "#FFFFFF", "#7F7F7F", "#797C7E", "#000001", "#FEFEFD", "#FD129A",
                "#0000FF", "#00FF00", "#00FFFF", "#FFFF00", "#FF0000", "#383735", "#EFEDCE", "#15152F" };
            foreach (string name in names.Concat(custom)) {
                int code = FocusAppearance.AccentCode(name);
                check(FocusAppearance.ValidAccentCode(code) && FocusAppearance.AccentFromCode(code) == name &&
                    AdministratorSupport.ValidFocus(new long[] { 2, code, 0, 1, 4, 1, 0 }),
                    "Color survives the helper round trip " + name);
                foreach (bool dark in new[] { false, true }) {
                    var focus = FocusAppearance.Accent(name, dark);
                    var hover = FocusAppearance.Hover(name, dark);
                    int delta = Math.Abs(hover.R - focus.R) + Math.Abs(hover.G - focus.G) + Math.Abs(hover.B - focus.B);
                    double y = AccentColors.Luminance(AccentColors.Mix(FocusAppearance.Neutral(dark), hover, dark ? .62 : .81));
                    check(delta >= 110 && hover.A == 255 && (dark ? y >= .17 : y <= .244),
                        "A distinct, theme-aware thumbnail edge " + name + "/" + dark);
                    if (name[0] == '#') {
                        double control = AccentColors.Luminance(FocusAppearance.ControlAccent(name, dark));
                        check(dark ? control >= .27 : control <= .16, "Custom control ink stays legible " + name + "/" + dark);
                    }
                    bool matches = true;
                    for (int finish = 0; finish < 2; finish++) foreach (FocusLightingMode mode in Enum.GetValues(typeof(FocusLightingMode))) {
                        int light = (int)mode;
                        var settings = new Settings { AccentPreset = name, FocusIndicatorStyle = 2,
                            FocusIndicatorFinish = finish, FocusIndicatorLighting = light };
                        var visual = ShelfPeek.CreatePreviewFrame(target, settings, dark, true);
                        var normal = FocusIndicatorVisual.Create(target, FocusIndicatorMode.InsetEdge, name, dark, false, light, finish);
                        matches &= visual != null && visual.Inner.ToArgb() == hover.ToArgb() && visual.AccentColor.ToArgb() == hover.ToArgb() &&
                            visual.SameShape(normal) && (finish == 1 ? visual.Outer.ToArgb() == hover.ToArgb() : visual.Outer == normal.Outer);
                    }
                    check(matches, "Hover keeps both finishes and all lighting geometries " + name + "/" + dark);
                }
            }
        }

        static void Editor(Action<bool, string> check)
        {
            using (var page = new AppearancePage { Width = 850 }) {
                int writes = 0;
                string remembered = null, saved = "Ruby";
                page.SelectAccent(saved, remembered);
                page.AccentChanged += delegate(string color) {
                    writes++;
                    saved = color;
                    if (color[0] == '#') remembered = color;
                    page.SelectAccent(saved, remembered);
                };
                var plus = page.AccentChoices.CustomButton;
                var pair = page.Controls.Cast<Control>().SelectMany(c => c.Controls.OfType<AccentPair>()).Single();
                check(pair.Width >= TextRenderer.MeasureText("Focused", pair.Font).Width +
                    TextRenderer.MeasureText("Thumbnail hover", pair.Font).Width + 50,
                    "The sample row has space for two full labels and both markers");
                page.PreviewPreset("Slate");
                check(page.CombinedPreview.AccentPreset == "Slate" && saved == "Ruby" && writes == 0,
                    "Hovering a preset previews it without choosing it");
                page.PreviewPreset(null);
                check(page.CombinedPreview.AccentPreset == saved && writes == 0, "Leaving the palette restores the saved preview");
                plus.PerformClick();
                var editor = page.Editor;
                check(editor != null, "The final + opens the custom editor");
                if (editor == null) return;
                check(editor.Field.TabStop && editor.Hue.TabStop && editor.Field.AccessibilityObject.Role == AccessibleRole.Slider &&
                    editor.Hue.AccessibilityObject.Role == AccessibleRole.Slider, "Both color controls are keyboard accessible");
                var previousColor = page.CombinedPreview.AccentPreset;
                editor.Hex.Text = "bad";
                editor.Apply.PerformClick();
                check(editor.Draft == null && !editor.Apply.Enabled && writes == 0 && page.Editor == editor &&
                    page.CombinedPreview.AccentPreset == previousColor,
                    "An incomplete draft cannot change the saved accent");
                editor.Hex.Text = "01cAfE";
                page.PreviewPreset("Slate");
                check(editor.Apply.Enabled && editor.Draft == "#01CAFE" && page.CombinedPreview.AccentPreset == editor.Draft &&
                    saved == "Ruby" && writes == 0,
                    "Editing only changes the preview");
                foreach (int width in new[] { 235, 360, 725 }) {
                    editor.Arrange(0, 0, width, 96);
                    var actions = editor.Controls.Cast<Control>().ToArray();
                    check(actions.All(c => editor.ClientRectangle.Contains(c.Bounds) && actions.All(other =>
                        c == other || !c.Bounds.IntersectsWith(other.Bounds))), "All custom editor controls fit at " + width);
                }
                editor.Cancel.PerformClick();
                check(page.Editor == null && editor.IsDisposed && writes == 0 && page.AccentChoices.SelectedItem == "Ruby",
                    "Cancel discards a valid draft without settings history");
                plus.PerformClick();
                page.Editor.Hex.Text = "01cAfE";
                page.Editor.Apply.PerformClick();
                check(saved == "#01CAFE" && writes == 1 && page.Editor == null && page.AccentChoices.SelectedIndex == -1 &&
                    plus.AccessibleName.Contains(saved), "Applying saves once and leaves the custom chip selected");
                page.AccentChoices.SelectedIndex = 0;
                plus.PerformClick();
                check(saved == "Original" && writes == 2 && page.Editor.Draft == "#01CAFE",
                    "A preset keeps the last applied custom color available");
                page.Editor.Hex.Text = "#ABCDEF";
                page.AccentChoices.SelectedIndex = 1;
                check(saved == "Coral" && writes == 3 && remembered == "#01CAFE" && page.Editor == null,
                    "Picking another preset dismisses a draft without saving it");
            }
        }
    }
}
