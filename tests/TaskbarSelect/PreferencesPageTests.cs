using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal static class PreferencesPageTests
    {
        internal static void StartupLabels(Action<bool, string> check)
        {
            using (var tips = new ToolTip())
            using (var font = new Font("Segoe UI", 10))
            using (var page = new PreferencesPage(tips) { Width = 670, Font = font }) {
                var toggle = page.Startup;
                page.PerformLayout();
                int original = toggle.Height;
                foreach (var caption in new[] { "Start with Windows (blocked by Windows)", "Startup status unavailable", "Start with Windows" }) {
                    toggle.Text = caption;
                    page.PerformLayout();
                    var bounds = toggle.TextBounds;
                    var measured = TextRenderer.MeasureText(toggle.Text, toggle.Font,
                        new Size(bounds.Width, Int32.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.WordBreak);
                    check(measured.Height <= bounds.Height && measured.Width <= bounds.Width && toggle.Parent.ClientRectangle.Contains(toggle.Bounds),
                        "The full startup state fits next to the right-hand switch: " + caption);
                    check(page.StartupApps.Bottom <= toggle.Top && toggle.Bottom < page.StartMinimized.Top &&
                        page.StartMinimized.Bottom <= toggle.Parent.ClientSize.Height, "Startup options keep distinct targets: " + caption);
                }
                check(toggle.Height == original, "Startup layout shrinks when a blocked state clears");
            }
        }

        internal static void Run(Action<bool, string> check)
        {
            StartupLabels(check);
            using (var tips = new ToolTip())
            using (var font = new Font("Segoe UI", 10))
            using (var page = new PreferencesPage(tips) { Width = 866, Font = font }) {
                page.ShowAdministratorState("Off", AdministratorPermissionSwitch.Explanation, true);
                int edits = 0;
                foreach (var row in new[] { page.ActivationWidth, page.ActivationHeight, page.HoverDelay }) {
                    row.Committed += delegate { edits++; };
                    check(row.Slider.AccessibleRole == AccessibleRole.Slider && row.Slider.TabStop &&
                        row.Slider.AccessibleName == row.Input.AccessibleName + " slider" && !String.IsNullOrEmpty(row.Slider.AccessibleDescription),
                        "A named, keyboard-accessible slider accompanies " + row.Input.AccessibleName);
                }
                foreach (int width in new[] { 866, 752, 668, 630, 580, 520, 866 }) {
                    page.Width = width; page.PerformLayout();
                    foreach (Control card in page.Controls)
                        check(page.ClientRectangle.Contains(card.Bounds), "Settings group fits at width " + width + ": " + card.AccessibleName);
                    foreach (var row in new[] { page.ActivationWidth, page.ActivationHeight, page.HoverDelay }) {
                        row.PerformLayout();
                        var field = row.Input.Parent;
                        check(!row.Slider.Bounds.IntersectsWith(field.Bounds) && row.Slider.Width > 48 &&
                            row.ClientRectangle.Contains(row.Slider.Bounds) && row.ClientRectangle.Contains(field.Bounds),
                            "Slider and spinner remain independent at width " + width + ": " + row.Input.AccessibleName);
                    }
                    check(page.Preview.Parent.ClientRectangle.Contains(page.Preview.Bounds) &&
                        !page.Preview.Bounds.IntersectsWith(page.ActivationWidth.Bounds), "Sample fits beside or above fields at width " + width);
                }
                check(edits == 0 && !page.Preview.Running, "Layout and help do not start the sample or save preferences");
                var initial = page.Preview.Band;
                page.ActivationWidth.Input.Value = WindowShelfPolicy.MaxActivationWidth;
                page.ActivationHeight.Input.Value = WindowShelfPolicy.MaxActivationHeight;
                var maximum = page.Preview.Band;
                check(edits == 2 && maximum.Width > initial.Width && maximum.Height > initial.Height &&
                    initial.Bottom == maximum.Bottom && Math.Abs(maximum.Left + maximum.Right - initial.Left - initial.Right) <= 1,
                    "The sample activation area grows around a fixed bottom center");
                page.HoverDelay.Input.Value = 923;
                check(edits == 3 && page.Preview.Band == maximum && page.Preview.AccessibleDescription.Contains("923 ms") &&
                    !page.Preview.Running, "An exact delay updates accessible help without resizing the band or running a timer");
                var slider = page.ActivationWidth.Slider;
                Action<Keys> press = delegate(Keys key) {
                    typeof(SensitivitySlider).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(slider, new object[] { new KeyEventArgs(key) });
                };
                press(Keys.Right);
                check(edits == 3, "A key at the slider limit is a no-op");
                press(Keys.Left);
                check(edits == 4 && page.ActivationWidth.Input.Value == 959 && slider.AccessibilityObject.Value == "959",
                    "Arrow keys move by one pixel and synchronize the native editor and accessible value");
                press(Keys.Home);
                check(edits == 5 && page.ActivationWidth.Input.Value == WindowShelfPolicy.MinActivationWidth, "Home sets the lower bound");
                press(Keys.PageUp);
                check(edits == 6 && page.ActivationWidth.Input.Value == WindowShelfPolicy.MinActivationWidth + page.ActivationWidth.Input.Increment,
                    "Page Up uses the native editor step");
                press(Keys.End);
                check(edits == 7 && page.ActivationWidth.Input.Value == WindowShelfPolicy.MaxActivationWidth, "End sets the upper bound");
            }
        }
    }
}
