using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal enum SetupBar { Windows, Ghost, Hidden }

    // Keep the display identity and device captured when the page was opened.
    // A display number can be assigned to a different screen after a reconnect.
    internal sealed class SetupDisplay
    {
        readonly string identity, device;
        internal readonly SetupBar Original;
        internal SetupBar Choice;

        internal static bool Editable(Display display, List<Display> displays)
        {
            return !display.Primary && !String.IsNullOrWhiteSpace(display.Identity) &&
                displays.Count(d => d.Identity == display.Identity) == 1;
        }

        internal SetupDisplay(Display display, Settings current)
        {
            identity = display.Identity;
            device = display.Device;
            Original = Choice = Mode(display, current);
        }

        internal static SetupBar Mode(Display display, Settings current)
        {
            return display.Primary || !current.HiddenIdentities.Contains(display.Identity) ? SetupBar.Windows :
                current.WindowShelfIdentities.Contains(display.Identity) ? SetupBar.Ghost : SetupBar.Hidden;
        }

        internal void Apply(Settings next, List<Display> displays)
        {
            if (Choice == Original) return; // Preserve dormant Ghost Bar preferences.
            Display current = displays.FirstOrDefault(d => d.Device == device && d.Identity == identity);
            if (current == null || !Editable(current, displays))
                throw new InvalidOperationException("The display layout changed. Choose Skip setup or Cancel, then reopen Quick setup from Displays to check the screens.");
            next.HiddenIdentities.RemoveAll(id => id == identity);
            next.WindowShelfIdentities.RemoveAll(id => id == identity);
            if (Choice != SetupBar.Windows) next.HiddenIdentities.Add(identity);
            if (Choice == SetupBar.Ghost) next.WindowShelfIdentities.Add(identity);
        }

        internal static Settings Build(Settings current, List<Display> displays, IEnumerable<SetupDisplay> rows,
            bool move, bool frame, bool shortcuts)
        {
            Settings next = current.Copy();
            foreach (SetupDisplay row in rows) row.Apply(next, displays);
            next.MoveWindowsToClickedTaskbar = move;
            next.KeyboardShortcutsEnabled = shortcuts;
            if (frame != (FocusAppearance.FrameStyle(current.FocusIndicatorStyle) != FocusIndicatorMode.Off))
                next.FocusIndicatorStyle = (int)(frame ? FocusIndicatorMode.InsetEdge : FocusIndicatorMode.Off);
            return next;
        }

        internal static bool CanPractice(string here, List<Display> displays, List<Bar> bars, Settings settings)
        {
            return settings.MoveWindowsToClickedTaskbar && displays.Any(d => d.Device != here &&
                bars.Any(b => b.Device == d.Device && (Policy.Hide(b, displays, settings) ?
                    Policy.Shelf(d, displays, settings, true, false) : b.Visible)));
        }
    }

    internal sealed partial class SettingsForm
    {
        readonly TableLayoutPanel settingsRoot;
        SetupWizard setup;

        internal void ShowQuickSetup()
        {
            if (setup != null || controller.ExitRecoveryPending) return;
            bool first = !File.Exists(Program.ConfigPath);
            ReadStartup();
            bool startupWasOn = startup.Checked;
            setup = new SetupWizard(controller.Settings, controller.Displays, controller.Bars, first,
                startup.Text, startupWasOn, startup.Enabled);
            setup.Skipped += delegate {
                Run(delegate {
                    if (first && !File.Exists(Program.ConfigPath)) Program.Save(controller.Settings);
                    CloseSetup();
                });
            };
            setup.Finished += delegate { Run(delegate { ApplySetup(startupWasOn); }); };
            settingsRoot.Visible = false;
            Controls.Add(setup);
            if (IsHandleCreated && DeviceDpi != 96) setup.Scale(new SizeF(DeviceDpi / 96f, DeviceDpi / 96f));
            setup.BringToFront();
            setup.Start();
        }

        void ApplySetup(bool startupWasOn)
        {
            if (controller.ExitRecoveryPending) { CloseSetup(); return; }
            if (setup.DisplaysChanged && (controller.LayoutRecoveryPending || controller.RefreshDisplayIdentity))
                throw new InvalidOperationException("Windows is updating your displays. Give it a moment, then try again.");
            Settings next = setup.Build(controller.Settings, controller.Displays);
            bool launch = setup.LaunchAtStartup;
            controller.Change(next, "Quick setup");
            if (AppProfile.AllowsStartup && startup.Enabled && launch != startupWasOn) {
                try { controller.ChangeStartup(launch); }
                catch (Exception error) {
                    CloseSetup();
                    throw new InvalidOperationException("Your other choices were saved. Start with Windows could not be changed. " + error.Message, error);
                }
            }
            bool practice = controller.EffectiveEnabled && !controller.MovementPaused && controller.Mover.Available &&
                SetupDisplay.CanPractice(Screen.FromControl(this).DeviceName, controller.Displays, controller.Bars, next);
            saved.Text = next.KeyboardShortcutsEnabled && controller.ShortcutRegistrationFailed ?
                "Saved. Check the Shortcuts tab for unavailable keys." : practice ?
                "Saved. Try clicking the Taskbar Select icon on another screen to bring this window there." : "Saved";
            CloseSetup();
        }

        void CloseSetup()
        {
            setup.Dispose(); setup = null;
            settingsRoot.Visible = true;
            settingsRoot.BringToFront();
        }
    }
}
