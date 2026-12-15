using System;
using System.Collections.Generic;
using System.Linq;

namespace TaskbarSelect
{
    internal enum TaskbarIssue { None, Unverified, HidePaused, RestoreRefused }

    // A read-only view of the last controller pass. Neither drawing the map
    // nor selecting a display may query Explorer or spend a retry.
    internal sealed class DisplayTaskbarStatus
    {
        internal readonly bool? Visible;
        internal readonly SetupBar? AppliedMode;
        internal readonly string Caption, Summary, Description;
        internal readonly bool NeedsAttention;

        DisplayTaskbarStatus(bool? visible, string caption, string summary, string hint, bool attention = false, SetupBar? mode = null)
        {
            Visible = visible;
            AppliedMode = mode;
            Caption = caption;
            Summary = summary;
            Description = summary.Replace("  |  ", ". ") + ". " + hint;
            NeedsAttention = attention;
        }

        internal static DisplayTaskbarStatus Read(Display display, List<Display> displays, List<Bar> bars,
            Settings settings, bool enabled, bool layoutPending, bool exitPending,
            Dictionary<Bar, TaskbarIssue> issues, WorkAreas areas, bool movesPaused = false)
        {
            bool known = !String.IsNullOrEmpty(display.Identity) && displays.Count(d => d.Identity == display.Identity) == 1;
            bool hide = known && !display.Primary && settings.HiddenIdentities.Contains(display.Identity);
            bool ghostRequested = hide && settings.WindowShelfIdentities.Contains(display.Identity);
            string preference = display.Primary ? "Main display" : !known ? "Identity uncertain" :
                ghostRequested ? "Saved as Ghost Bar" : hide ? "Saved as hidden" : "Saved as visible";
            string choice = "  |  " + preference + (!enabled && !exitPending ? "  |  Paused" : "");
            if (exitPending || layoutPending)
                return new DisplayTaskbarStatus(null, "Recovering", "Taskbar unconfirmed" + choice,
                    exitPending ? "Use Retry exit to finish restoring Windows." :
                    "Recovery is pending. Use Refresh to check displays and retry restoration.", true);

            var matches = bars.Where(b => b.Device == display.Device && b.Primary == display.Primary).ToList();
            if (matches.Count == 0)
                return new DisplayTaskbarStatus(null, "Not detected", "Taskbar not detected" + choice,
                    display.Primary ? "Use Refresh to check Windows again." :
                    "Check Show my taskbar on all displays in Windows taskbar settings, then select Refresh.", true);
            Bar bar = matches[0];
            TaskbarIssue issue;
            issues.TryGetValue(bar, out issue);
            if (matches.Count != 1 || issue == TaskbarIssue.Unverified || !displays.Contains(display))
                return new DisplayTaskbarStatus(null, "Unconfirmed", "Taskbar unconfirmed" + choice,
                    "Windows has not confirmed which taskbar belongs to this display. Select Refresh.", true);

            string actual = bar.Visible ? "Taskbar visible" : "Taskbar hidden";
            if (issue == TaskbarIssue.RestoreRefused)
                return new DisplayTaskbarStatus(bar.Visible, "Restore failed", actual + choice + "  |  Restore failed",
                    "Windows declined the restore request. Wait a moment and select Refresh.", true);
            if (display.Primary || !known)
                return new DisplayTaskbarStatus(bar.Visible, display.Primary && bar.Visible ? "Main display" : actual, actual + choice,
                    display.Primary ? "Windows controls the main taskbar." :
                    "Taskbar Select leaves this display alone until Windows can identify it. Select Refresh to check again.", !display.Primary,
                    display.Primary && bar.Visible ? (SetupBar?)SetupBar.Windows : null);
            if (enabled && hide && bar.Visible) {
                bool stopped = issue == TaskbarIssue.HidePaused;
                return new DisplayTaskbarStatus(true, stopped ? "Hide paused" : "Still visible",
                    actual + choice + (stopped ? "  |  Hide paused" : "  |  Waiting for Windows"),
                    stopped ? "Windows has not confirmed the hide request. Refresh rechecks the taskbar without forcing another hide." :
                    "The taskbar will show as hidden only after Windows confirms the change.", stopped);
            }
            if (!bar.Visible && !bar.Managed)
                return new DisplayTaskbarStatus(false, "Unmanaged", actual + choice + "  |  Unmanaged",
                    "Taskbar Select cannot confirm it hid this taskbar. Check Windows taskbar settings, then select Refresh.", true);
            if ((!enabled || !hide) && bar.Managed)
                return new DisplayTaskbarStatus(bar.Visible, "Restoring", actual + choice + "  |  Restoring",
                    "Waiting for Windows to finish restoring the taskbar. If this persists, select Refresh.");
            if (bar.Visible)
                return new DisplayTaskbarStatus(true, enabled ? actual : "Visible (paused)", actual + choice,
                    enabled ? "Choose a taskbar for this display." : "Resume reapplies saved choices.", false, enabled ? (SetupBar?)SetupBar.Windows : null);

            // A hidden Windows taskbar alone does not prove that Ghost Bar is
            // active. Use the same policy as the shelf without querying the shell.
            bool ghost = Policy.Shelf(display, displays, settings, enabled, movesPaused);
            bool paused = movesPaused && ghostRequested;
            SetupBar? applied = paused ? (SetupBar?)null : ghost ? SetupBar.Ghost : SetupBar.Hidden;
            string caption = ghost ? "Ghost Bar" : paused ? "Bar paused" : "Hidden";
            if (paused) actual = "Ghost Bar paused";
            WorkAreas.Space space = areas.SpaceFor(display, bar);
            if (space == WorkAreas.Space.Reclaimed || space == WorkAreas.Space.Full)
                return new DisplayTaskbarStatus(false, caption, actual + choice +
                    (space == WorkAreas.Space.Reclaimed ? "  |  Space reclaimed" : "  |  Full work area"),
                    "Windows reports the space is available. Restore and maximize a window again if it still leaves a gap.", false, applied);
            bool checking = space == WorkAreas.Space.Checking;
            return new DisplayTaskbarStatus(false, caption,
                actual + choice + (checking ? "  |  Checking space" : "  |  Space unconfirmed"),
                checking ? "Waiting for the work area to settle." :
                "Refresh rechecks usable space. Taskbar Select leaves other reserved screen edges in place.", !checking, applied);
        }
    }

    internal sealed partial class Controller
    {
        readonly Dictionary<Bar, TaskbarIssue> taskbarIssues = new Dictionary<Bar, TaskbarIssue>();
        internal DisplayTaskbarStatus DisplayStatus(Display display)
        {
            return DisplayTaskbarStatus.Read(display, Displays, Bars, Settings, Enabled,
                LayoutRecoveryPending, ExitRecoveryPending, taskbarIssues, Areas, MovementPaused);
        }
        internal bool ExitRecoveryPending { get { return exitPreparing && !exitPrepared; } }
        string exitProblem;
        internal string ExitRecoveryReason
        {
            get { return exitProblem ?? "Windows has not confirmed the window layout was restored."; }
        }
        internal string ExitRecoveryMessage
        {
            get { return ExitRecoveryReason +
                " Taskbar Select is paused. Wait a moment, then choose Retry exit."; }
        }
    }
}
