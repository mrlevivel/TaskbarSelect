using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal static class AppExclusionTests
    {
        static GhostApp Shortcut(string name, string target, string args = "", string id = "")
        {
            return GhostAppCatalog.FromShortcut(name, @"C:\Neutral\Example.lnk", target, args, @"C:\Neutral", id, delegate { return true; });
        }

        internal static void Run(Action<bool, string> check)
        {
            var rules = new List<AppRule>();
            var running = new List<RunningApp>();
            var installed = new List<GhostApp>();
            Func<AppExclusions> index = () => new AppExclusions(running, installed, rules);
            const string exe = @"C:\Neutral\Brush.exe";
            const string package = "Example.Paint_123456789abcd!App";
            var paint = Shortcut("Paint Studio", exe);
            var other = Shortcut("Paint Studio", @"C:\Neutral\Second\Brush.exe");
            var store = new GhostApp { Name = "Modern Paint", PackageId = package, AppKey = "app:" + package, Id = "package:" + package };
            installed.AddRange(new[] { paint, store, Shortcut("Sketch", exe) });
            check(index().Find("").Count == 0 && index().Find("paint").Count == 2,
                "Idle Apps shows no installed-only entries. Typing also matches installed Store and desktop apps.");
            var hit = index().Find("brush.EXE").Single();
            check(!hit.Excluded && !hit.Running && hit.Key == "exe:" + exe && hit.Detail(true) == "Not running" &&
                index().Find("   Sketch   ").Single().Key == hit.Key, "Executable and shortcut aliases identify one app without launching it");
            check(index().Find("!!!").Count == 0 && index().Find(".exe").Count == 0 &&
                index().Find(new string('a', 257)).Count == 0 && index().Find("nothing matches").Count == 0,
                "Invalid, excessive and missing queries do not return unrelated applications");
            AppExclusions.Set(rules, hit, true);
            AppExclusions.Set(rules, hit, true);
            check(rules.Count == 1 && index().Find("").Single().Excluded && GhostAppCatalog.Excluded(rules, paint),
                "A closed app stays in the default list after clearing the query. Repeated adds do not duplicate its rule.");
            running.Add(new RunningApp { Key = "exe:" + exe.ToUpperInvariant(), Path = exe, Name = "Drawing tool" });
            var live = index().Find("Paint Studio").Single();
            check(live.Excluded && live.Running && index().Find("").Count == 1 && index().Find("drawing").Single().Excluded,
                "When the process starts, its live description, saved name and shortcut name refer to one excluded switch");
            installed.Add(other);
            check(!index().Find("Second").Any() && !GhostAppCatalog.Excluded(rules, other) &&
                index().Find("brush").Count == 2, "A second executable with the same name stays independent and directory names are not searched");
            running.Clear();
            var names = index().Find("Paint Studio");
            check(names.Count == 2 && names.All(n => n.DuplicateName && n.Detail(true).Contains(n.Identity)) &&
                names.Count(n => n.Excluded) == 1, "Two similarly named apps remain distinguishable when closed");
            installed.Remove(other);
            rules.Add(new AppRule { Name = "Stale alias", Key = live.Key });
            check(index().ExcludedCount == 1, "Previously duplicated keys count once");
            AppExclusions.Set(rules, live, false);
            check(rules.Count == 0 && index().Find("").Count == 0 && !index().Find("sketch").Single().Excluded,
                "Turning off a closed app removes all casing variants, but the installed result is still searchable");
            AppExclusions.Set(rules, index().Find("modern").Single(), true);
            check(rules.Single().Key == AppCatalog.IdentityKey(package, exe) && GhostAppCatalog.Excluded(rules, store),
                "A packaged app is saved with the package ID, independent of its installation folder");
            installed.Clear();
            check(index().Find("modern").Single().Excluded, "An uninstalled app's old rule remains removable");
            var update = Shortcut("Chat", @"C:\Neutral\Update.exe", "--processStart Chat.exe");
            var profile = Shortcut("Work browser", @"C:\Neutral\Browser.exe", "--profile work");
            var self = Shortcut("Taskbar Select", @"C:\Neutral\TaskbarSelect.exe");
            installed.AddRange(new[] { update, profile, self });
            foreach (var app in new [] { update, profile }) {
                var launch = index().Find(app.Name).Single();
                AppExclusions.Set(rules, launch, true);
                check(launch.Key == "" && rules.Count == 1, "A launcher or profile shortcut must never exclude the shared host");
            }
            check(!index().Find("Taskbar Select").Any(), "Taskbar Select cannot exclude its own private tester from search");
            var browser = Shortcut("Browser", @"C:\Neutral\chrome.exe", "--source-shortcut-location=start-menu", "Chrome");
            var regular = Shortcut("Editor", @"C:\Neutral\Editor.exe", "", "Grouping.Id");
            foreach (var item in new[] { browser, regular }) {
                string identity = AppCatalog.IdentityKey("", item.TargetPath);
                check(GhostAppCatalog.ExclusionKey(item) == identity && item.AppKey == "app:" + item.ShortcutAppId,
                    "A shortcut grouping ID is not silently substituted for a window's process key or changed for launch");
                check(GhostAppCatalog.Excluded(new List<AppRule> { new AppRule { Key = identity } }, item) &&
                    GhostAppCatalog.Excluded(new List<AppRule> { new AppRule { Key = item.AppKey } }, item),
                    "Both the window key and prior explicit search ID are honored before Ghost Bar launch");
            }
        }

        internal static void Layout(Action<bool, string> check)
        {
            foreach (int dpi in new[] { 96, 144, 192 }) {
                float scale = dpi / 96f;
                using (var tips = new ToolTip())
                using (var font = new Font("Segoe UI", 10 * scale))
                using (var page = new AppsPage(tips, delegate { throw new Exception("Layout cannot edit rules."); })) {
                    page.Font = font;
                    page.SetRules(new List<AppRule> { new AppRule { Key = "exe:owned", Name = "Example" } });
                    foreach (int width in new [] { 640, 820, 1080 }) {
                        page.Size = new Size((int)(width * scale), (int)(390 * scale));
                        page.PerformLayout();
                        var row = page.Rows.Controls.OfType<AppSwitch>().Single();
                        var search = page.Search;
                        check(page.RefreshButton.Parent.ClientRectangle.Contains(page.RefreshButton.Bounds) &&
                            page.RefreshButton.Width >= TextRenderer.MeasureText("Refresh", page.RefreshButton.Font).Width &&
                            search.Parent.ClientRectangle.Contains(search.Bounds) && search.Bottom <= page.Rows.Top,
                            "Search and refresh are reachable without overlap at width " + width + " and font DPI " + dpi);
                        check(row.Checked && row.App.Key == "exe:owned" && row.TextBounds.Right < row.Width &&
                            page.Rows.ClientRectangle.Contains(row.Bounds), "Resizing preserves the check and row at " + dpi);
                    }
                }
            }
        }
    }
}
