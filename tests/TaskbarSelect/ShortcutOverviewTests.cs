using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal static class ShortcutOverviewTests
    {
        // A normal row speaks its state through the button. Problems and pauses
        // need a second, fully visible line below the button.
        internal static Control StatusTarget(Label status)
        {
            if (status.Text == "Shortcut off" || status.Text == "Shortcut active")
                return ((ShortcutRow)status.Parent).Binding;
            return status;
        }

        internal static bool StatusFits(Label status)
        {
            var row = (ShortcutRow)status.Parent;
            var button = row.Binding;
            if (button.Height < 34 || !row.ClientRectangle.Contains(button.Bounds)) return false;
            if (StatusTarget(status) == button) {
                string spoken = button.AccessibleDescription ?? "";
                return !row.HasDetail && !status.Visible && status.Height == 0 && button.Text.Length != 0 &&
                    spoken.Contains(status.Text) && spoken.Contains(button.Text);
            }
            int height = TextRenderer.MeasureText(status.Text, status.Font, new Size(Math.Max(1, status.Width), Int32.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            return row.HasDetail && status.Text.Length > 0 && !status.AutoEllipsis && status.Top >= button.Bottom &&
                status.Height >= height && row.ClientRectangle.Contains(status.Bounds);
        }

        static IEnumerable<Control> Children(Control parent)
        {
            foreach (Control child in parent.Controls) {
                yield return child;
                foreach (Control nested in Children(child)) yield return nested;
            }
        }

        internal static void Run(Action<bool, string> check)
        {
            var settings = new Settings();
            var keys = settings.MonitorMoveShortcuts.Concat(new[] { settings.UndoMoveShortcut })
                .Concat(ActionShortcutPolicy.Choices(settings)).Concat(NavigationShortcutPolicy.Choices(settings)).ToArray();
            string[] names = keys.Select(k => MonitorShortcutPolicy.Assignment(settings, (Keys)k)).ToArray();
            check(names.Length == 14 && names.All(name => !String.IsNullOrWhiteSpace(name)) && names.Distinct().Count() == 14,
                "The editor identifies each default shortcut separately.");
            settings.AdditionalMonitorMoveShortcuts["8"] = (int)(Keys.Control | Keys.Shift | Keys.D8);
            check(MonitorShortcutPolicy.Assignment(settings, Keys.Control | Keys.Shift | Keys.D8) == "Display 8" &&
                MonitorShortcutPolicy.Assignment(settings, Keys.None) == null,
                "Stored display shortcuts remain reserved while disconnected and Off is always available.");
            string[] arrows = { "\u2190", "\u2192", "\u2191", "\u2193" };
            check(settings.FocusWindowShortcuts.Select(k => ShortcutKeys.Parts(GlobalShortcut.Format((Keys)k)).Last()).SequenceEqual(arrows),
                "The directional keycaps represent their actual shortcut keys.");

            Keys original = (Keys)settings.MonitorMoveShortcuts[2];
            Keys next;
            foreach (Keys available in GlobalShortcut.AvailableKeys())
                check(ShortcutDialog.ReadKey(original, available, out next) == null &&
                    next == (Keys.Control | Keys.Shift | available), "Typing " + available + " preserves the chosen modifiers.");
            Keys chord = Keys.Control | Keys.Alt | Keys.F9;
            check(ShortcutDialog.ReadKey(original, chord, out next) == null && next == chord,
                "Entering a full shortcut replaces the modifiers and the main key.");
            foreach (Keys invalid in new[] { Keys.None, Keys.F12, Keys.ControlKey, Keys.RMenu, Keys.LShiftKey, Keys.Escape, Keys.Tab,
                Keys.Shift | Keys.D5, Keys.Alt | Keys.X, Keys.Control | Keys.Left, Keys.Control | Keys.Alt | Keys.Return })
                check(ShortcutDialog.ReadKey(original, invalid, out next) != null && next == original,
                    "Unsupported input leaves the current draft untouched: " + invalid);
            bool applied = false;
            using (var dialog = new ShortcutDialog("Move to Display 3 shortcut", original, delegate { applied = true; }, original)) {
                dialog.DescribeAction("Move to Display 3", "Move a window.", null,
                    keysChosen => MonitorShortcutPolicy.Assignment(settings, keysChosen), null, null);
                var save = (Button)dialog.AcceptButton;
                var key = Children(dialog).OfType<ComboBox>().Single();
                var error = Children(dialog).OfType<Label>().Single(l => l.AccessibleName == "Shortcut availability");
                var shift = Children(dialog).OfType<CheckBox>().Single(c => c.Text == "Shift");
                check(!dialog.HandleRegisteredShortcut(chord) && !applied, "A hidden editor cannot intercept shortcuts.");
                check(!save.Enabled && error.Text.Length == 0, "An unchanged shortcut has nothing to save.");
                key.SelectedItem = "2";
                check(!save.Enabled && error.Text.Contains("Display 2"), "A duplicate explains exactly which display owns it.");
                key.SelectedItem = "5";
                check(save.Enabled && error.Text.Length == 0, "A free combination clears the conflict.");
                shift.Checked = false;
                check(!save.Enabled && error.Text.Contains("modifiers"), "A single modifier cannot be saved.");
                Children(dialog).OfType<ToggleSwitch>().Single().Checked = false;
                check(save.Enabled && !key.Enabled && error.Text.Length == 0 && !applied, "Switching off is valid and editing cannot apply a change by itself.");
            }
            using (var dialog = new ShortcutDialog(original, delegate { applied = true; })) {
                dialog.DescribeAction("Move", "Move a window.", "Keys already registered.", null, null, null);
                var save = (Button)dialog.AcceptButton;
                check(save.Text == "Retry" && save.Enabled && !applied, "A failed registration can be retried with the original keys.");
            }
        }
    }
}
