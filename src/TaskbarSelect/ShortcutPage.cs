using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed partial class SettingsForm
    {
        const string KeyboardHelp = "These shortcuts work across apps. Turning them off keeps your key choices and stops experimental snapping. Mouse controls and the Undo button still work.";
        readonly ToggleSwitch keyboardShortcuts = new ToggleSwitch("Enable keyboard shortcuts") { SwitchOnRight = true };
        readonly ToggleSwitch allowFullscreen = new ToggleSwitch("Allow moving fullscreen apps") { SwitchOnRight = true };
        readonly ToggleSwitch ownedSnapPrototype = new ToggleSwitch("Experimental snapping") { SwitchOnRight = true, AccessibleName = "Use experimental snapping" };
        readonly Label keyboardSummary = Ui.Label(""), ownedSnapPrototypeStatus = Ui.Label("");
        readonly Dictionary<int, ShortcutRow> monitorShortcutEditors = new Dictionary<int, ShortcutRow>();
        readonly ShortcutRow[] actionShortcuts = new ShortcutRow[ActionShortcutPolicy.Count];
        readonly ShortcutRow[] navigationShortcuts = new ShortcutRow[5];
        ShortcutRow undoShortcut;
        ShortcutOverview shortcutPage;

        Control BuildShortcutPage()
        {
            keyboardSummary.AccessibleName = "Keyboard shortcuts help";
            ownedSnapPrototypeStatus.AccessibleName = "Experimental snapping status";
            Describe(keyboardShortcuts, KeyboardHelp);
            Describe(allowFullscreen, "Ghost Bar and shortcuts can move fullscreen apps. Some games may change display mode or refuse to move. Undo is still available.");
            Describe(ownedSnapPrototype, "Windows+Left or Right fills half the screen, then cycles through displays. Windows Snap groups and suggestions may differ. Pause moves suspends this mode. It starts off each launch.");
            keyboardShortcuts.CheckedChanged += delegate {
                if (!reading) Change(s => s.KeyboardShortcutsEnabled = keyboardShortcuts.Checked, "Keyboard shortcuts");
            };
            allowFullscreen.CheckedChanged += delegate {
                if (!reading) Change(s => s.AllowMovingFullscreenApps = allowFullscreen.Checked, "Fullscreen movement");
            };
            ownedSnapPrototype.CheckedChanged += delegate {
                if (!reading) { controller.SetOwnedSnapPrototype(ownedSnapPrototype.Checked); UpdateStatus(); }
            };
            var page = shortcutPage = new ShortcutOverview(keyboardShortcuts, keyboardSummary, allowFullscreen,
                ownedSnapPrototype, ownedSnapPrototypeStatus, CreateInfoMarker);
            undoShortcut = new ShortcutRow("Undo shortcut", "Undo last action", "\uE7A7", UndoHelp, GlobalShortcut.Default);
            undoShortcut.Binding.Click += delegate {
                EditShortcut(undoShortcut, choice => {
                    var next = controller.Settings.Copy(); next.UndoMoveShortcut = (int)choice;
                    controller.Change(next, "Undo shortcut", true);
                });
            };
            string[] actionLabels = ActionShortcutPolicy.Labels;
            string[] captions = { "Close window", "Search apps", "Minimize window", "Keep on top" };
            string[] glyphs = { "\uE8BB", "\uE721", "\uE921", "\uE718" };
            string[] help = {
                "Ask the active window to close. The app may prompt you to save. Pause moves leaves this shortcut available.",
                "Find and open an app on the last display you used. Pause moves disables search.",
                "Minimize the active window. Undo brings it back. Administrator windows need Administrator support.",
                "Keep the active window above other windows. Press again to unpin. Administrator windows need Administrator support."
            };
            int[] defaults = ActionShortcutPolicy.Defaults();
            for (int i = 0; i < actionShortcuts.Length; i++) {
                int slot = i;
                var row = actionShortcuts[i] = new ShortcutRow(actionLabels[i] + " shortcut", captions[i], glyphs[i], help[i], (Keys)defaults[i]);
                row.Binding.Click += delegate {
                    EditShortcut(row, choice => {
                        var next = controller.Settings.Copy();
                        ActionShortcutPolicy.Set(next, slot, (int)choice);
                        controller.Change(next, row.Title, retryAction: slot);
                    });
                };
            }
            string[] directions = { "Left", "Right", "Up", "Down" };
            string[] arrows = { "\uE72B", "\uE72A", "\uE74A", "\uE74B" };
            int[] focusDefaults = NavigationShortcutPolicy.Defaults();
            for (int i = 0; i < navigationShortcuts.Length; i++) {
                int slot = i;
                var row = navigationShortcuts[i] = i < 4 ?
                    new ShortcutRow("Focus " + directions[i].ToLowerInvariant() + " shortcut", directions[i], arrows[i],
                        "Focus the nearest window in this direction, even on another display. Minimized windows and excluded apps are skipped.",
                        (Keys)focusDefaults[i]) :
                    new ShortcutRow("Tiling picker shortcut", "Layout picker", "\uECA5",
                        "Choose a layout for the active window. Use arrows to select, Enter to apply, and Esc to cancel. Undo restores its position.",
                        NavigationShortcutPolicy.TileDefault);
                row.Binding.Click += delegate {
                    EditShortcut(row, choice => {
                        var next = controller.Settings.Copy();
                        if (slot < 4) next.FocusWindowShortcuts[slot] = (int)choice; else next.TileWindowShortcut = (int)choice;
                        controller.Change(next, row.Title, retryNavigation: slot);
                    });
                };
            }
            page.AddRows(navigationShortcuts.Take(4).ToArray(),
                new[] { undoShortcut, navigationShortcuts[4], actionShortcuts[1], actionShortcuts[3], actionShortcuts[2], actionShortcuts[0] });
            return page;
        }

        void EditShortcut(ShortcutRow row, Action<Keys> apply)
        {
            if (!controller.Settings.KeyboardShortcutsEnabled) return;
            var displays = row.Number > 0 ? MonitorShortcutPolicy.ConnectedDisplays(controller.Displays) : null;
            Display target = row.Number > 0 ? MonitorShortcutPolicy.Target(displays, row.Number) : null;
            string help = target == null ? row.Help : "Move the active window to " + row.Binding.Caption + ".";
            using (var dialog = new ShortcutDialog(row.Title, row.Choice, apply, row.Suggested)) {
                dialog.DescribeAction(row.Number > 0 ? "Move to Display " + row.Number :
                    row.Title.StartsWith("Focus ", StringComparison.Ordinal) ? "Focus " + row.Binding.Caption.ToLowerInvariant() : row.Binding.Caption,
                    help, row.Failure, keys => MonitorShortcutPolicy.Assignment(controller.Settings, keys), displays, target);
                // Route our own registered combinations through the editor while
                // it has focus. Never give up ownership of the user's hotkeys.
                controller.ShortcutEditorInput = dialog.HandleRegisteredShortcut;
                try {
                    if (dialog.ShowDialog(this) == DialogResult.OK) { saved.Text = "Saved"; Populate(); }
                } finally { controller.ShortcutEditorInput = null; }
            }
        }

        ShortcutRow CreateMonitorShortcut(int number)
        {
            Keys suggestion = number <= 9 ? Keys.Control | Keys.Shift | (Keys)((int)Keys.D0 + number) : Keys.None;
            string name = "Move to Display " + number;
            var row = new ShortcutRow(name + " shortcut", name, number.ToString(), "Move the active window to Display " + number + ".", suggestion, number);
            row.Binding.Click += delegate {
                var display = MonitorShortcutPolicy.Target(controller.Displays, number);
                if (display == null) { UpdateShortcuts(); return; }
                string identity = display.Identity;
                EditShortcut(row, choice => {
                    // The popup can outlive a display change. Never apply a
                    // shortcut to a different monitor that inherited its number.
                    var current = MonitorShortcutPolicy.Target(controller.Displays, number);
                    if (current == null || !String.Equals(identity, current.Identity, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Your displays changed. Cancel and select the display again.");
                    controller.ChangeMonitorShortcut(number, choice);
                });
            };
            if (IsHandleCreated && DeviceDpi != 96) row.Scale(new SizeF(DeviceDpi / 96f, DeviceDpi / 96f));
            return row;
        }

        void SetShortcutColors()
        {
            keyboardSummary.ForeColor = controller.Settings.KeyboardShortcutsEnabled && controller.ShortcutRegistrationFailed ?
                ShortcutKeys.Warning : Ui.Muted;
            ownedSnapPrototypeStatus.ForeColor = Ui.Muted;
            foreach (var row in shortcutPage.Rows) row.SetColors();
        }

        bool UpdateBinding(ShortcutRow row, int choice, string state, bool paused)
        {
            bool changed = row.UpdateBinding(controller.Settings.KeyboardShortcutsEnabled, (Keys)choice, state, paused);
            if (changed) {
                string help = (row.Number > 0 ? row.Binding.Caption + ". " : "") + row.Help;
                Describe(row.Binding, row.Binding.Text + ". " + row.Status.Text + ". " + help, help);
                Describe(row.Status, row.Status.Text, row.Failure ?? "");
            }
            return changed;
        }

        void UpdateShortcuts()
        {
            var settings = controller.Settings;
            bool enabled = settings.KeyboardShortcutsEnabled;
            bool wasReading = reading;
            reading = true;
            try {
                keyboardShortcuts.Checked = enabled;
                keyboardShortcuts.Text = enabled ? "On" : "Off";
                allowFullscreen.Checked = settings.AllowMovingFullscreenApps;
                ownedSnapPrototype.Enabled = enabled;
                ownedSnapPrototype.Checked = controller.OwnedSnapPrototypeEnabled;
            } finally { reading = wasReading; }
            string summary = !enabled ? "Your keys are saved. Mouse controls and Undo still work." :
                controller.ShortcutRegistrationFailed ? "Some shortcuts are unavailable. Select a highlighted row to change or retry its keys." :
                "Select a shortcut to edit.";
            string snap = controller.OwnedSnapPrototypeStatus ?? "";
            bool changed = keyboardSummary.Text != summary || ownedSnapPrototypeStatus.Text != snap;
            keyboardSummary.Text = summary;
            ownedSnapPrototypeStatus.Text = snap;
            bool paused = !controller.Enabled || controller.MovementPaused;
            var displays = MonitorShortcutPolicy.ConnectedDisplays(controller.Displays);
            int[] numbers = displays.Select(MonitorShortcutPolicy.DisplayNumber).ToArray();
            if (monitorShortcutEditors.Count != numbers.Length || numbers.Any(n => !monitorShortcutEditors.ContainsKey(n))) {
                foreach (int absent in monitorShortcutEditors.Keys.Except(numbers).ToArray()) {
                    monitorShortcutEditors[absent].Dispose();
                    monitorShortcutEditors.Remove(absent);
                }
                foreach (int n in numbers) if (!monitorShortcutEditors.ContainsKey(n))
                    monitorShortcutEditors.Add(n, CreateMonitorShortcut(n));
                shortcutPage.SetMonitors(numbers.Select(n => monitorShortcutEditors[n]).ToArray());
                changed = true;
            }
            for (int i = 0; i < displays.Count; i++) {
                int n = numbers[i];
                var row = monitorShortcutEditors[n];
                string name = settings.DisplayName(displays[i]);
                row.Binding.Caption = String.IsNullOrWhiteSpace(name) ? "Display " + n : name;
                changed |= UpdateBinding(row, MonitorShortcutPolicy.Choice(settings, n), controller.MonitorShortcutStatus(n), paused);
            }
            int[] actions = ActionShortcutPolicy.Choices(settings);
            for (int i = 0; i < actions.Length; i++)
                changed |= UpdateBinding(actionShortcuts[i], actions[i], controller.ActionShortcutErrors[i] ??
                    (controller.ActionShortcuts[i].Current == Keys.None ? "Shortcut off" : "Shortcut active"),
                    !controller.Enabled || (i == 1 && controller.MovementPaused));
            int[] navigation = NavigationShortcutPolicy.Choices(settings);
            for (int i = 0; i < navigation.Length; i++)
                changed |= UpdateBinding(navigationShortcuts[i], navigation[i], controller.NavigationShortcutErrors[i] ??
                    (controller.NavigationShortcuts[i].Current == Keys.None ? "Shortcut off" : "Shortcut active"), paused);
            changed |= UpdateBinding(undoShortcut, settings.UndoMoveShortcut, controller.ShortcutError ??
                (controller.UndoShortcut.Current == Keys.None ? "Shortcut off" : "Shortcut active"), false);
            if (changed) { SetShortcutColors(); shortcutPage.PerformLayout(); }
        }
    }
}
