using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal static class KeyboardShortcutsTests
    {
        // No native hotkeys, hooks, controller refresh, or visible windows.
        sealed class Registrar : GlobalShortcut.IRegistrar
        {
            internal readonly Dictionary<Tuple<GlobalShortcut, int>, Keys> Active = new Dictionary<Tuple<GlobalShortcut, int>, Keys>();
            internal readonly HashSet<Keys> Blocked = new HashSet<Keys>();
            internal int Attempts;
            public void Register(GlobalShortcut owner, int id, Keys shortcut)
            {
                Attempts++;
                if (Blocked.Contains(shortcut) || Active.ContainsValue(shortcut))
                    throw new InvalidOperationException(GlobalShortcut.Format(shortcut) + " is already registered by another app.");
                Active.Add(Tuple.Create(owner, id), shortcut);
            }
            public void Unregister(GlobalShortcut owner, int id)
            {
                if (!Active.Remove(Tuple.Create(owner, id))) throw new InvalidOperationException("Unknown hotkey registration.");
            }
        }
        static IEnumerable<Control> Descendants(Control root)
        {
            foreach (Control child in root.Controls) {
                yield return child;
                foreach (var item in Descendants(child)) yield return item;
            }
        }
        static int[] Choices(Settings settings)
        {
            return new[] { settings.UndoMoveShortcut, MonitorShortcutPolicy.Choice(settings, 6) }
                .Concat(settings.MonitorMoveShortcuts).Concat(ActionShortcutPolicy.Choices(settings))
                .Concat(NavigationShortcutPolicy.Choices(settings)).ToArray();
        }
        static void SetMaster(Controller controller, bool enabled)
        {
            var next = controller.Settings.Copy();
            next.KeyboardShortcutsEnabled = enabled;
            controller.ApplyShortcutSettings(next, delegate {
                Program.Save(next); controller.Settings = next; controller.Revision++;
            });
        }
        static Action QueuedPress(Registrar registrar, GlobalShortcut owner)
        {
            // Invoke the managed receiver directly. No message is sent to Windows.
            var entry = registrar.Active.Single(item => item.Key.Item1 == owner);
            int detail = ((int)(entry.Value & Keys.KeyCode) << 16) | (int)GlobalShortcut.Modifiers(entry.Value);
            var message = Message.Create(IntPtr.Zero, 0x0312, new IntPtr(entry.Key.Item2), new IntPtr(detail));
            var receiver = typeof(GlobalShortcut).GetMethod("WndProc", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            return delegate { receiver.Invoke(owner, new object[] { message }); };
        }
        internal static void Run(Action<bool, string> check)
        {
            string originalDirectory = AppProfile.Directory;
            bool originalTest = AppProfile.IsTest;
            string directory = Path.Combine(Path.GetTempPath(), "TaskbarSelect.KeyboardShortcuts." + Guid.NewGuid().ToString("N"));
            var registrar = new Registrar();
            Controller controller = null;
            try {
                AppProfile.Initialize(new[] { "--test-profile", directory });
                var fresh = Program.Load();
                check(!fresh.KeyboardShortcutsEnabled && !fresh.HasWindowMovement && !File.Exists(Program.ConfigPath) &&
                    fresh.UndoMoveShortcut == (int)GlobalShortcut.Default && fresh.MonitorMoveShortcuts.SequenceEqual(MonitorShortcutPolicy.Defaults()),
                    "Fresh profiles keep the default keys available without activating or saving them");
                fresh.MoveWindowsToClickedTaskbar = true;
                check(fresh.HasWindowMovement, "Mouse movement remains available with keyboard shortcuts off");
                fresh.MoveWindowsToClickedTaskbar = false;
                fresh.WindowShelfIdentities.Add("owned-shelf");
                check(fresh.HasWindowMovement, "Ghost Bar movement remains available with keyboard shortcuts off");
                var displays = FeatureFixTests.ShortcutDisplays(2, 6);
                controller = new Controller(false, registrar) { Settings = fresh, Displays = displays };
                controller.InitializeShortcut();
                check(registrar.Attempts == 0 && !controller.ShortcutRegistrationFailed, "Fresh startup claims no keyboard shortcuts");

                int undo = (int)(Keys.Control | Keys.Alt | Keys.Back);
                int extra = (int)(Keys.Control | Keys.Alt | Keys.F20);
                Directory.CreateDirectory(directory);
                string legacy = "{\"HiddenIdentities\":[],\"MinimizeWindowShortcut\":0,\"UndoMoveShortcut\":" + undo +
                    ",\"AdditionalMonitorMoveShortcuts\":{\"6\":" + extra + "}}";
                File.WriteAllText(Program.ConfigPath, legacy);
                var settings = Program.Load();
                var saved = Choices(settings);
                controller.Settings = settings;
                controller.InitializeShortcut();
                var expected = new HashSet<Keys>(saved.Where(key => key != 0).Select(key => (Keys)key));
                foreach (int offline in new[] { 1, 3, 4 }) expected.Remove((Keys)MonitorShortcutPolicy.Choice(settings, offline));
                check(settings.KeyboardShortcutsEnabled && settings.UndoMoveShortcut == undo && settings.MinimizeWindowShortcut == 0 &&
                    expected.SetEquals(registrar.Active.Values) && File.ReadAllText(Program.ConfigPath) == legacy,
                    "Legacy startup activates saved choices only for connected displays and does not rewrite the profile");
                int presses = 0;
                controller.MonitorShortcutPressed += delegate(int number) { if (number == 2) presses++; };
                Action oldPress = QueuedPress(registrar, controller.MonitorShortcuts[1]);
                Keys captured = Keys.None;
                int beforeCapture = registrar.Attempts;
                controller.ShortcutEditorInput = shortcut => { captured = shortcut; return true; };
                oldPress();
                check(captured == controller.MonitorShortcuts[1].Current && presses == 0 && captured != Keys.None &&
                    registrar.Attempts == beforeCapture && expected.SetEquals(registrar.Active.Values),
                    "The editor receives an owned shortcut without running its action or re-registering it");
                controller.ShortcutEditorInput = null;
                oldPress();
                check(presses == 1, "Dispatch resumes after the editor closes");
                var off = settings.Copy(); off.KeyboardShortcutsEnabled = false;
                bool failed = false;
                try { controller.ApplyShortcutSettings(off, delegate { oldPress(); throw new IOException("Simulated failed save"); }); }
                catch (IOException) { failed = true; }
                check(failed && presses == 1 && controller.Settings.KeyboardShortcutsEnabled && expected.SetEquals(registrar.Active.Values),
                    "A failed master switch save retains the current registrations");
                SetMaster(controller, false);
                oldPress();
                check(presses == 1 && !Program.Load().KeyboardShortcutsEnabled && registrar.Active.Count == 0 &&
                    controller.MonitorShortcutStatus(6) == "Shortcut off" && saved.SequenceEqual(Choices(Program.Load())),
                    "Master off releases every registration and persists all custom and individual Off choices");
                int attempts = registrar.Attempts;
                controller.Displays = FeatureFixTests.ShortcutDisplays(1); controller.SyncMonitorShortcuts();
                controller.Displays = displays; controller.SyncMonitorShortcuts();
                var unrelated = controller.Settings.Copy(); unrelated.ScaleWindowSizeToMonitor = false;
                controller.ApplyShortcutSettings(unrelated, delegate { controller.Settings = unrelated; }, true, 2, 1, 3);
                check(registrar.Attempts == attempts && registrar.Active.Count == 0,
                    "A reconnect, unrelated edits and registration retries cannot reclaim keys while off");

                using (var form = new SettingsForm(controller)) {
                    var page = Descendants(form).OfType<TabPage>().Single(tab => tab.Text == "Shortcuts");
                    var toggle = Descendants(page).OfType<ToggleSwitch>().Single(t => t.AccessibleName == "Enable keyboard shortcuts");
                    var snap = Descendants(page).OfType<ToggleSwitch>().Single(t => t.AccessibleName == "Use experimental snapping");
                    var fullscreen = Descendants(page).OfType<ToggleSwitch>().Single(t => t.AccessibleName == "Allow moving fullscreen apps");
                    var editors = Descendants(page).OfType<Button>().Where(b => (b.AccessibleName ?? "").StartsWith("Change ")).ToArray();
                    var summary = Descendants(page).OfType<Label>().Single(label => label.AccessibleName == "Keyboard shortcuts help");
                    check(!form.Visible && toggle.Enabled && !toggle.Checked && !snap.Enabled && fullscreen.Enabled &&
                        editors.Length == 12 && editors.All(b => !b.Enabled) && editors.Any(b => b.Text == GlobalShortcut.Format((Keys)extra)),
                        "The disabled master shows saved bindings, disables only keyboard controls and leaves fullscreen available");
                    check(controller.Mover.TryBeginMinimizeAction(), "An owned pending Undo can be represented without moving any window");
                    form.UpdateStatus();
                    check(Descendants(form).OfType<Button>().Single(b => b.Text == "Undo").Enabled,
                        "The Undo button remains available with all keyboard shortcuts disabled");
                    controller.Mover.CompleteMinimizeAction(false);

                    registrar.Blocked.UnionWith(new[] { (Keys)undo, (Keys)extra, (Keys)settings.CloseWindowShortcut, (Keys)settings.TileWindowShortcut });
                    SetMaster(controller, true); form.UpdateStatus();
                    check(toggle.Checked && snap.Enabled && !snap.Checked && editors.All(b => b.Enabled) &&
                        summary.Text.Contains("unavailable") && controller.ShortcutRegistrationFailed && controller.ShortcutError != null &&
                        controller.MonitorShortcutStatus(6).Contains("already registered") && controller.ActionShortcutErrors[0] != null &&
                        controller.NavigationShortcutErrors[4] != null && expected.Except(registrar.Blocked).OrderBy(k => k).SequenceEqual(registrar.Active.Values.OrderBy(k => k)) &&
                        saved.SequenceEqual(Choices(Program.Load())),
                        "Re-enabling reports each busy binding and activates every available key without changing the profile's assignments");
                    SetMaster(controller, false); form.UpdateStatus();
                    check(!controller.ShortcutRegistrationFailed && !summary.Text.Contains("unavailable") && registrar.Active.Count == 0,
                        "Disabling releases successful registrations and clears obsolete conflicts");
                    registrar.Blocked.Clear();
                    SetMaster(controller, true); form.UpdateStatus();
                    oldPress();
                    QueuedPress(registrar, controller.MonitorShortcuts[1])();
                    check(presses == 2, "Re-enable accepts the new registration exactly once and ignores stale messages");
                    check(!controller.ShortcutRegistrationFailed && expected.SetEquals(registrar.Active.Values) &&
                        controller.ActionShortcuts[2].Current == Keys.None && saved.SequenceEqual(Choices(Program.Load())) && !form.Visible,
                        "A later enable retries recovered bindings and honors individually disabled shortcuts");
                }
                SetMaster(controller, false);
                controller.Settings.UndoMoveShortcut = 12345;
                SetMaster(controller, true);
                check(controller.ShortcutError != null && controller.UndoShortcut.Current == Keys.None &&
                    controller.Settings.UndoMoveShortcut == 12345, "An unsupported legacy Undo stays saved and inactive with an error");
                SetMaster(controller, false);
                check(registrar.Active.Count == 0 && controller.Settings.UndoMoveShortcut == 12345,
                    "An unsupported legacy Undo cannot prevent disabling the other shortcuts");
            } finally {
                if (controller != null) {
                    // Full controller disposal also runs Explorer recovery. Dispose
                    // only these owned fixture resources, including dynamic displays.
                    controller.Displays.Clear(); controller.SyncMonitorShortcuts();
                    controller.Mover.Dispose(); controller.UndoShortcut.Dispose();
                    foreach (var key in controller.MonitorShortcuts.Concat(controller.ActionShortcuts).Concat(controller.NavigationShortcuts)) key.Dispose();
                }
                AppProfile.Initialize(originalTest ? new[] { "--test-profile", originalDirectory } : new string[0]);
                string path = Path.Combine(directory, "settings.json");
                if (File.Exists(path)) File.Delete(path);
                if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
                if (Directory.Exists(directory)) Directory.Delete(directory);
            }
            check(registrar.Active.Count == 0 && AppProfile.IsTest == originalTest && AppProfile.Directory == originalDirectory,
                "Shortcut tests release their simulated keys and restore the previous profile");
        }
    }
}
