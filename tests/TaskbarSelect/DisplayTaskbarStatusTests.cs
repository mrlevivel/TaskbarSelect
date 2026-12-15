using System;
using System.Collections.Generic;

namespace TaskbarSelect
{
    // Only injected work areas and managed observations. These checks create
    // no forms, install no hooks and never contact Explorer.
    internal static class DisplayTaskbarStatusTests
    {
        static int checks;
        static void Check(bool pass, string description)
        {
            if (!pass) throw new Exception(description);
            checks++;
        }
        internal static void Run()
        {
            checks = 0;
            var fixture = new WorkAreaGuardTests.Fixture();
            var display = fixture.Display;
            var bar = fixture.Bar;
            var main = new Display { Device = "main", Identity = "main-id", Primary = true };
            var displays = new List<Display> { main, display };
            var bars = new List<Bar> { new Bar { Device = main.Device, Primary = true, Visible = true }, bar };
            var issues = new Dictionary<Bar, TaskbarIssue>();
            var settings = fixture.Settings;
            bool enabled = true, layout = false, exiting = false;
            Func<Display, DisplayTaskbarStatus> read = d => DisplayTaskbarStatus.Read(
                d, displays, bars, settings, enabled, layout, exiting, issues, fixture.Areas);

            settings.HiddenIdentities.Add(main.Identity);
            Check(read(main).Visible == true && read(main).Caption == "Main display",
                "A stale hide preference cannot override the observed main taskbar.");
            bar.Visible = false; bar.Managed = true;
            Check(read(display).AppliedMode == SetupBar.Hidden,
                "A hidden taskbar alone does not imply Ghost Bar.");
            settings.WindowShelfIdentities.Add(display.Identity);
            Check(read(display).AppliedMode == SetupBar.Ghost && read(display).Caption == "Ghost Bar",
                "The map confirms Ghost Bar only on a managed hidden taskbar.");
            var paused = DisplayTaskbarStatus.Read(display, displays, bars, settings, true, false, false, issues, fixture.Areas, true);
            Check(paused.AppliedMode == null && paused.Summary.Contains("paused"),
                "Pausing moves stops the Ghost Bar marker without changing its saved choice.");
            bar.Visible = true;
            Check(read(display).AppliedMode == null && read(display).Caption == "Still visible",
                "A pending hide cannot draw an active Ghost Bar marker.");
            settings.WindowShelfIdentities.Remove(display.Identity);
            bar.Visible = true;
            Check(read(display).Visible == true && read(display).Summary.Contains("Saved as hidden") &&
                read(display).Summary.Contains("Waiting for Windows"), "The map distinguishes a pending hide from observed visibility.");
            issues[bar] = TaskbarIssue.HidePaused;
            Check(read(display).Visible == true && read(display).Caption == "Hide paused" && read(display).NeedsAttention,
                "An exhausted request budget never looks like a successful hide.");
            issues[bar] = TaskbarIssue.Unverified;
            bar.Visible = false; bar.Managed = true;
            Check(!read(display).Visible.HasValue, "A stale or replaced shell window cannot confirm visibility.");
            issues.Clear();
            bar.Managed = false;
            Check(read(display).Visible == false && read(display).Summary.Contains("Unmanaged") && read(display).NeedsAttention,
                "An invisible native taskbar without an ownership marker is not claimed by the app.");
            enabled = false; bar.Visible = true;
            Check(read(display).Visible == true && read(display).Summary.Contains("Paused") &&
                read(display).Summary.Contains("Saved as hidden"), "Pause preserves the preference while reporting a restored taskbar.");
            bar.Visible = false; bar.Managed = true;
            Check(read(display).Caption == "Restoring", "A paused, still hidden taskbar reports pending restoration.");
            issues[bar] = TaskbarIssue.RestoreRefused;
            Check(read(display).Caption == "Restore failed" && read(display).Description.Contains("Refresh"),
                "A refused restore exposes a guarded retry.");
            layout = true;
            Check(!read(display).Visible.HasValue && read(display).Description.Contains("Refresh"),
                "A pending layout transition suppresses stale observations.");
            exiting = true;
            Check(!read(display).Visible.HasValue && read(display).Description.Contains("Retry exit"),
                "The retained exit takes precedence over other recovery instructions.");
            exiting = false; layout = false; enabled = true; issues.Clear();

            var extra = new Display { Identity = "other", Device = "other" };
            displays.Add(extra);
            Check(SettingsForm.SecondaryTaskbarsMissing(displays, bars) && read(extra).Caption == "Not detected" &&
                read(extra).Description.Contains("Show my taskbar on all displays"),
                "A taskbar on one secondary cannot mask a missing taskbar on another.");
            bars.Add(new Bar { Device = extra.Device, Visible = true });
            Check(!SettingsForm.SecondaryTaskbarsMissing(displays, bars), "The missing warning clears after all taskbars return.");
            extra.Identity = display.Identity;
            Check(read(display).Summary.Contains("Identity uncertain") && !read(display).Summary.Contains("Saved as hidden"),
                "An ambiguous identity cannot borrow another display's preference.");
            extra.Identity = "other";
            bars.Add(new Bar { Device = display.Device, Visible = true });
            Check(!read(display).Visible.HasValue, "Conflicting windows on one display stay unconfirmed.");
            bars.RemoveAt(bars.Count - 1);
            Check(fixture.Platform.MonitorReads == 0 && fixture.Platform.Sets.Count == 0 && fixture.Saved.Count == 0,
                "Reading the map cannot perform native observations, change a work area or persist settings.");

            fixture.Update();
            Check(read(display).Summary.Contains("Space reclaimed"), "Observed expansion is shown only after matched readback.");
            fixture.Platform.Info.Work = fixture.Original;
            fixture.Update();
            Check(read(display).Summary.Contains("Checking space"), "A changed work area loses its confirmed label during the stability wait.");
            fixture.Platform.Apply = false;
            for (int i = 0; i < 6; i++) { fixture.Clock += 1000; fixture.Update(); }
            Check(read(display).Summary.Contains("Space unconfirmed") && fixture.Platform.Sets.Count == 2,
                "An accepted but ignored retry is not confirmation.");
            int reads = fixture.Platform.MonitorReads;
            for (int i = 0; i < 100; i++) read(display);
            Check(fixture.Platform.Sets.Count == 2 && fixture.Platform.MonitorReads == reads && fixture.Saved.Count == 1,
                "Reading an unconfirmed claim never replenishes its retry allowance.");
            var full = new WorkAreaGuardTests.Fixture();
            full.Platform.Info.Work = full.Platform.Info.Monitor;
            full.Update();
            Check(full.Areas.SpaceFor(full.Display, full.Bar) == WorkAreas.Space.Full && full.Platform.Sets.Count == 0,
                "Already available space needs no expansion and is not credited as reclaimed.");
            fixture.Displays.Clear();
            var result = Recovery.Run(fixture.Areas.RestoreAll, delegate { });
            Check(!result.Success && fixture.Areas.RestoreWaitingForDisplay && result.ExitProblem(true).Contains("Reconnect") &&
                fixture.Records.Count == 1, "A disconnected display explains failed exit while keeping its recovery record.");
            result = Recovery.Run(delegate { }, delegate { throw new AggregateException(new Exception("private details")); });
            Check(!result.Success && result.ExitProblem(false).Contains("taskbar") && !result.ExitProblem(false).Contains("private"),
                "A taskbar failure has an actionable summary without internal error details.");
            result = Recovery.Run(delegate { throw new Exception("private path"); }, delegate { throw new Exception("taskbar"); });
            Check(!result.Success && result.ExitProblem(false).Contains("work areas") && result.ExitProblem(false).Contains("taskbars"),
                "Combined recovery errors identify both stages.");
            Console.WriteLine(checks + " display taskbar status checks passed.");
        }
    }
}
