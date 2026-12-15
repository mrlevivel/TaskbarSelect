using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal static class QuickSetupTests
    {
        internal static void Run(Action<bool, string> check)
        {
            Display main = Screen(1, "one", true), side = Screen(2, "two", false);
            var displays = new List<Display> { main, side };
            var original = Settings.CreateFresh();
            original.MonitorAliases.Add("two", "Portrait");
            original.HiddenIdentities.Add("disconnected");
            original.WindowShelfIdentities.Add("disconnected");
            original.FocusIndicatorStyle = (int)FocusIndicatorMode.MutedFrame;
            var choice = new SetupDisplay(side, original);
            check(!SetupDisplay.Editable(main, displays) && SetupDisplay.Editable(side, displays) &&
                !SetupDisplay.Editable(Screen(3, null, false), displays) && choice.Original == SetupBar.Windows,
                "Quick setup only offers identified secondary displays");
            choice.Choice = SetupBar.Ghost;
            Settings ghost = SetupDisplay.Build(original, displays, new[] { choice }, true, true, true);
            check(ghost.HiddenIdentities.SequenceEqual(new[] { "disconnected", "two" }) &&
                ghost.WindowShelfIdentities.SequenceEqual(ghost.HiddenIdentities) && ghost.MoveWindowsToClickedTaskbar &&
                ghost.KeyboardShortcutsEnabled && ghost.MonitorAliases["two"] == "Portrait" &&
                ghost.FocusIndicatorStyle == (int)FocusIndicatorMode.MutedFrame &&
                !original.MoveWindowsToClickedTaskbar && !original.KeyboardShortcutsEnabled && original.HiddenIdentities.Count == 1,
                "Quick setup stages edits and keeps appearance, nicknames and disconnected monitors");
            Settings hidden = SetupDisplay.Build(ghost, displays, new[] { new SetupDisplay(side, ghost) { Choice = SetupBar.Hidden } },
                false, false, false);
            check(hidden.HiddenIdentities.Contains("two") && !hidden.WindowShelfIdentities.Contains("two") &&
                !hidden.KeyboardShortcutsEnabled && !hidden.MoveWindowsToClickedTaskbar && hidden.FocusIndicatorStyle == 0,
                "Hide only removes Ghost Bar on that display");
            Settings visible = SetupDisplay.Build(hidden, displays, new[] { new SetupDisplay(side, hidden) { Choice = SetupBar.Windows } },
                true, true, false);
            var bars = new List<Bar> { new Bar { Device = side.Device, Visible = true } };
            hidden.MoveWindowsToClickedTaskbar = true;
            check(SetupDisplay.CanPractice(main.Device, displays, bars, ghost) &&
                SetupDisplay.CanPractice(main.Device, displays, bars, visible) &&
                !SetupDisplay.CanPractice(main.Device, displays, bars, hidden) &&
                !SetupDisplay.CanPractice(main.Device, displays, new List<Bar>(), visible) &&
                !SetupDisplay.CanPractice(side.Device, displays, bars, visible),
                "Practice requires a different display with an available taskbar or a configured Ghost Bar");
            check(!visible.HiddenIdentities.Contains("two") && visible.FocusIndicatorStyle == (int)FocusIndicatorMode.InsetEdge,
                "Windows taskbar removes the hide request and the frame can be enabled again");
            foreach (List<Display> stale in new[] {
                new List<Display> { main }, new List<Display> { main, side, Screen(3, "two", false) },
                new List<Display> { main, Screen(2, "replacement", false) }, new List<Display> { Screen(2, "two", true) },
                new List<Display> { main, Screen(3, "two", false) } }) {
                bool rejected = false;
                try { SetupDisplay.Build(original, stale, new[] { choice }, true, true, true); }
                catch (InvalidOperationException) { rejected = true; }
                check(rejected && original.HiddenIdentities.Count == 1, "Quick setup rejects a stale display before saving");
            }
            using (var controller = new Controller(false) { Settings = original, Displays = displays })
            using (var form = new SettingsForm(controller)) {
                form.ShowQuickSetup();
                form.ShowQuickSetup();
                var controls = Children(form).ToArray();
                check(controls.OfType<SetupWizard>().Count() == 1 &&
                    controls.OfType<ThemedComboBox>().Count(c => c.AccessibleName == "Selected display" && c.Text.Contains("Portrait")) == 1 &&
                    controls.OfType<Button>().Any(b => b.Text == "Quick setup") &&
                    controls.OfType<Button>().Any(b => b.Text == "Skip setup" || b.Text == "Cancel"),
                    "Quick setup can be reopened, skipped and shown only once at a time");
                check(!AppProfile.IsTest || controls.OfType<ToggleSwitch>().Any(c => c.Text == "Startup disabled in local test" && !c.Enabled),
                    "Isolated setup cannot enable Windows startup");
            }
            var third = Screen(3, "three", false);
            third.X = -third.Width;
            third.Y = 300;
            displays.Add(third);
            using (var host = new Panel { Width = 800, Height = 660 })
            using (var tour = new SetupWizard(original, displays, bars, true, "Start with Windows", false, false)) {
                host.Controls.Add(tour);
                int finishes = 0, skips = 0;
                tour.Finished += delegate { finishes++; };
                tour.Skipped += delegate { skips++; };
                var all = Children(tour).ToArray();
                Action<string> click = name => all.OfType<Button>().Single(b => b.Visible && b.Text == name).PerformClick();
                var map = all.OfType<SetupMap>().Single();
                var picker = all.OfType<ThemedComboBox>().Single();
                click("Get started");
                check(map.Visible && map.Selected == side && picker.Items.Count == 2 && picker.SelectedIndex == 0,
                    "Setup starts on an editable screen and omits the main screen from the selector");
                map.Selected = main;
                check(map.Selected == side, "The main taskbar stays locked");
                click("Ghost Bar");
                check(map.Visible && map.IsPreviewing && map.Selected == side &&
                    !all.OfType<Button>().Any(b => b.Text == "Preview Ghost Bar" || b.Text == "Back to layout"),
                    "Choosing Ghost Bar starts its preview directly on the selected display");
                var accessibleMap = map.AccessibilityObject;
                check(accessibleMap.Role == AccessibleRole.List && accessibleMap.GetChildCount() == displays.Count &&
                    accessibleMap.GetSelected().Name.StartsWith("Display 2, ", StringComparison.Ordinal),
                    "The display map retains all accessible tiles and the selection during playback");
                var otherDisplay = Enumerable.Range(0, accessibleMap.GetChildCount()).Select(accessibleMap.GetChild)
                    .Single(tile => tile.Name.StartsWith("Display 3, ", StringComparison.Ordinal));
                otherDisplay.DoDefaultAction();
                check(map.Selected == third && !map.IsPreviewing && picker.SelectedIndex == 1,
                    "Selecting another monitor through accessibility shows its own mode and stops the old preview");
                click("Hidden");
                picker.SelectedIndex = 0;
                check(map.Selected == side && map.IsPreviewing,
                    "Choosing the Ghost Bar display from the selector restarts its preview");
                click("Windows taskbar");
                check(!map.IsPreviewing && map.Selected == side,
                    "Changing modes stops the preview without changing the selected display");
                click("Ghost Bar"); click("Continue");
                var movement = all.OfType<ToggleSwitch>().Single(c => c.Text == "Move windows with a click");
                var frame = all.OfType<ToggleSwitch>().Single(c => c.Text == "Focus frame");
                check(!map.IsPreviewing, "Continuing to options stops the Ghost Bar preview immediately");
                check(movement.Checked && frame.Checked &&
                    !all.OfType<ToggleSwitch>().Single(c => c.Text == "Keyboard shortcuts").Checked &&
                    !original.MoveWindowsToClickedTaskbar, "The first-run draft demonstrates movement and focus without registering shortcuts");
                click("Back");
                check(map.Visible && map.Selected == side && map.IsPreviewing,
                    "Returning to the layout resumes the selected display's Ghost Bar preview");
                click("Continue"); click("Continue");
                Func<string, bool> instruction = expected => all.OfType<Label>().Any(c => c.Visible && c.Text == expected);
                check(instruction("Find the Projects window"), "Practice starts with one hover instruction");
                click("Show me");
                check(instruction("Right-click to focus in place"), "Hover advances to focus in place");
                click("Show right-click");
                check(instruction("Left-click the icon or thumbnail") &&
                    instruction("Either one brings Projects to the left screen."), "Focus offers both ways to move left");
                click("Show left-click");
                check(instruction("Projects is on the left") &&
                    instruction("Click the folder icon or its thumbnail on the right to bring it back.") &&
                    !all.OfType<Button>().Any(b => b.Visible && b.Text == "Try again"),
                    "Moving changes the practice target to the opposite taskbar without a reset");
                click("Show me");
                check(instruction("Right-click the preview on the right. Projects will stay on the left."),
                    "The guided example previews from the opposite taskbar");
                click("Show right-click");
                check(instruction("Left-click the icon or thumbnail") &&
                    instruction("Either one brings Projects to the right screen."), "Focus offers both ways to move right");
                click("Show left-click");
                check(instruction("Projects is on the right") &&
                    instruction("Click the folder icon or its thumbnail on the left to bring it back."),
                    "The return move immediately offers the left taskbar again");
                click("Back"); movement.Checked = false; frame.Checked = false; click("Continue");
                check(instruction("Right-click to focus in place"), "Practice skips hover when the focus frame is off");
                click("Show right-click");
                check(instruction("The window stayed on the right"), "Practice never promises click-to-move when it is off");
                click("Back"); movement.Checked = true; frame.Checked = true; click("Continue");
                Settings draft = tour.Build(original, displays);
                check(draft.HiddenIdentities.Contains("two") && draft.HiddenIdentities.Contains("three") &&
                    draft.WindowShelfIdentities.Contains("two") && !draft.WindowShelfIdentities.Contains("three") &&
                    draft.MoveWindowsToClickedTaskbar && !original.MoveWindowsToClickedTaskbar &&
                    original.HiddenIdentities.Count == 1 && finishes == 0 && skips == 0,
                    "Navigation and practice preserve distinct choices and leave the original settings intact");
                click("Finish");
                check(finishes == 1 && skips == 0, "Finish invokes the host exactly once");
                click("Skip setup");
                check(finishes == 1 && skips == 1 && original.HiddenIdentities.Count == 1, "Skip never applies a draft");
            }
            using (var reopened = new SetupWizard(original, displays, bars, false, "Start with Windows", false, true)) {
                check(!reopened.Build(original, displays).MoveWindowsToClickedTaskbar, "Reopening setup respects movement being turned off");
            }
            using (var single = new SetupWizard(original, new List<Display> { main }, new List<Bar>(), true, "Start with Windows", false, true)) {
                check(!single.Build(original, new List<Display> { main }).MoveWindowsToClickedTaskbar,
                    "Single-monitor setup leaves movement off on first launch");
                Children(single).OfType<Button>().Single(b => b.Text == "Get started").PerformClick();
                check(Children(single).OfType<SetupMap>().Single().Selected == null && !Children(single).OfType<ThemedComboBox>().Single().Enabled &&
                    !single.DisplaysChanged && Children(single).OfType<Button>().Any(b => b.Visible && b.Text == "Continue" && b.Enabled),
                    "Single-monitor setup can continue without editing a taskbar");
            }
        }

        static Display Screen(int number, string id, bool main)
        {
            return new Display { Device = @"\\.\DISPLAY" + number, Identity = id, Primary = main, Name = "Screen " + number,
                Width = 1920, Height = 1080, X = (number - 1) * 1920 };
        }
        static IEnumerable<Control> Children(Control root)
        {
            foreach (Control child in root.Controls) {
                yield return child;
                foreach (Control nested in Children(child)) yield return nested;
            }
        }
    }
}
