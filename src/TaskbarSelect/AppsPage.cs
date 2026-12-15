using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed class AppsPage : Panel
    {
        const int PageSize = 20;
        const string Hint = "Search for an installed app to exclude it without opening it.";
        readonly SettingsCard intro = new SettingsCard { AccessibleName = "App exclusions", Dock = DockStyle.None, Padding = Padding.Empty };
        readonly SettingsCard body = new SettingsCard { AccessibleName = "Find apps", Dock = DockStyle.None, Padding = Padding.Empty };
        readonly Label title = new SettingsHeading("\uE71C") { Text = "App exclusions" };
        readonly Label description = Ui.Label("Taskbar Select won’t move excluded apps or show them in Ghost Bar.");
        readonly Label heading = new SettingsHeading("");
        readonly Label counter = Ui.Label("");
        readonly Label note = Ui.Label(Hint);
        readonly SectionRule divider = new SectionRule();
        readonly SettingsLink restore = new SettingsLink("Restore exclusion", "\uE7A7");
        readonly SettingsLink more = new SettingsLink("Show more", "\uE70D") { Visible = false, AccessibleName = "Show more results" };
        readonly Font nameFont = new Font("Segoe UI", 10, FontStyle.Bold);
        readonly Font detailFont = new Font("Segoe UI", 9);
        readonly ToolTip tips;
        readonly Action<ExclusionApp, bool> edit;
        internal readonly Button RefreshButton = Ui.Button("Refresh", "refresh-cw", null);
        internal readonly AppSearchBox Search = new AppSearchBox();
        internal readonly Label Empty = Ui.Label("");
        internal readonly Panel Rows = new Panel { AutoScroll = true, TabStop = false, AccessibleName = "App exclusions list" };
        internal Func<Func<bool>, List<RunningApp>> ReadRunning = AppCatalog.Read;
        internal Func<Func<bool>, List<GhostApp>> ReadInstalled = GhostAppCatalog.Read;

        readonly Timer waiting = new Timer { Interval = 45 };
        readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        readonly List<AppSwitch> switches = new List<AppSwitch>();
        List<RunningApp> running = new List<RunningApp>();
        List<GhostApp> installed = new List<GhostApp>();
        List<AppRule> rules = new List<AppRule>();
        AppExclusions catalog;
        ExclusionApp removed;
        int limit = PageSize;
        Task<List<RunningApp>> windows;
        GhostSearchSession discovery;
        bool loadingInstalled, runningFailed, installedFailed, layingOut, readingIcons, ready, active;
        volatile int generation;
        bool Searching { get { return !String.IsNullOrWhiteSpace(Search.Input.Text); } }
        internal bool Reading { get { return windows != null || loadingInstalled || readingIcons; } }

        internal AppsPage(ToolTip tips, Action<ExclusionApp, bool> edit)
        {
            this.tips = tips;
            this.edit = edit;
            Dock = DockStyle.Fill;
            // Keep at least one result accessible when large type or a small
            // desktop constrains the form. The tab scrolls below this size.
            MinimumSize = new Size(0, 288);
            DoubleBuffered = true;
            TabStop = false;
            AccessibleName = "Apps";
            RefreshButton.AutoSize = false;
            RefreshButton.AccessibleName = "Refresh apps";
            RefreshButton.AccessibleDescription = "Check for newly opened and installed apps.";
            RefreshButton.Click += delegate { if (active) BeginRead(); };
            description.Dock = counter.Dock = note.Dock = Empty.Dock = divider.Dock = DockStyle.None;
            counter.TextAlign = ContentAlignment.MiddleRight;
            Empty.TextAlign = ContentAlignment.MiddleCenter;
            Empty.AutoEllipsis = false;
            Empty.AccessibleName = "No matching apps";
            Rows.AccessibleDescription = "Turn on a switch to exclude an app. Turn it off to remove the exclusion.";
            note.Font = counter.Font = detailFont;
            note.AccessibleName = "Exclusion status";
            restore.Visible = false;
            restore.AccessibleName = "Restore exclusion";
            restore.Click += delegate { if (removed != null) Commit(removed, true); };
            more.Click += delegate {
                int previous = switches.Count;
                limit += PageSize;
                ShowResults(false);
                var next = switches.Skip(previous).FirstOrDefault(row => row.Enabled);
                if (next != null) next.Focus();
                else if (previous < switches.Count) Rows.ScrollControlIntoView(switches[previous]);
            };
            intro.Controls.AddRange(new Control[] { title, description, RefreshButton });
            body.Controls.AddRange(new Control[] { Search, heading, counter, Rows, Empty, divider, note, restore, more });
            Controls.AddRange(new Control[] { intro, body });
            Search.TabIndex = 0; Rows.TabIndex = 1; restore.TabIndex = more.TabIndex = 2;
            Search.Input.TextChanged += delegate {
                if (active) RequestInstalled();
                ShowResults(true);
            };
            waiting.Tick += delegate { TakeResults(); };
            ready = true;
        }

        internal void SetRules(List<AppRule> value)
        {
            if (catalog != null && ReferenceEquals(rules, value)) return;
            rules = value;
            Rebuild();
        }

        internal void RefreshColors()
        {
            description.ForeColor = counter.ForeColor = Empty.ForeColor = note.ForeColor = Ui.Muted;
            Search.RefreshColors();
            Invalidate(true);
        }

        // TabControl doesn't reliably notify every child when switching tabs.
        // The owning form supplies both tab selection and window visibility.
        internal void SetActive(bool value)
        {
            if (!ready || Disposing || IsDisposed || active == value) return;
            active = value;
            if (active) BeginRead();
            else {
                StopRead();
                running = new List<RunningApp>(); installed = new List<GhostApp>();
                ClearIcons();
                Rebuild();
            }
        }
        void BeginRead()
        {
            StopRead();
            int ticket = generation;
            var read = ReadRunning;
            windows = Task.Run(delegate {
                try { return read(delegate { return ticket != generation; }); }
                catch (Exception) { return null; }
            });
            runningFailed = installedFailed = false;
            installed = new List<GhostApp>();
            RequestInstalled();
            Rebuild();
            waiting.Start();
        }
        // The installed catalog needs an STA. Reuse Ghost Bar's cancellable
        // reader once per search session, with no launcher or exclusion filter.
        void RequestInstalled()
        {
            if (!Searching || discovery != null) return;
            discovery = new GhostSearchSession();
            loadingInstalled = true;
            discovery.Read(ReadInstalled);
            waiting.Start();
        }
        void TakeResults()
        {
            bool changed = false;
            if (windows != null && windows.IsCompleted) {
                var result = windows.Result;
                runningFailed = result == null;
                running = result ?? new List<RunningApp>();
                windows = null; changed = true;
            }
            List<GhostApp> apps;
            if (loadingInstalled && discovery.Take(out apps, out installedFailed)) {
                installed = apps; loadingInstalled = false; changed = true;
            }
            if (windows == null && !loadingInstalled) waiting.Stop();
            if (changed) Rebuild(true);
        }
        void StopRead()
        {
            generation++;
            waiting.Stop(); windows = null;
            if (discovery != null) discovery.Dispose();
            discovery = null; loadingInstalled = false;
        }
        void Rebuild(bool keepRemoval = false)
        {
            catalog = new AppExclusions(running, installed, rules);
            ShowResults(false, keepRemoval);
        }
        void Commit(ExclusionApp app, bool exclude)
        {
            if (app == null || app.Key.Length == 0 || AppCatalog.Matches(rules, app.Key) == exclude) return;
            edit(app, exclude);
            // Read back the controller's committed snapshot. Its normal error
            // handling can roll the settings back if a save fails.
            if (AppCatalog.Matches(rules, app.Key) != exclude) { ShowResults(false); return; }
            bool disappeared = !exclude && !switches.Any(s => String.Equals(s.App.Key, app.Key, StringComparison.OrdinalIgnoreCase));
            removed = disappeared ? app : null;
            if (disappeared) more.Visible = false;
            restore.Visible = disappeared;
            ShowNote(exclude ? app.Name + (app.Running ? " excluded." : " will be excluded next time it opens.") :
                app.Name + " removed from exclusions.");
            if (disappeared) restore.Focus();
        }
        void RowClicked(object sender, EventArgs e)
        {
            var row = (AppSwitch)sender;
            Commit(row.App, !row.Checked);
        }
        void ShowNote(string text)
        {
            note.Text = text;
            tips.SetToolTip(note, text);
            PerformLayout();
        }
        void ShowResults(bool resetScroll, bool keepRemoval = false)
        {
            if (catalog == null || IsDisposed || Disposing) return;
            var matches = catalog.Find(Search.Input.Text);
            bool filtering = Searching;
            if (resetScroll) limit = PageSize;
            int count = filtering ? Math.Min(limit, matches.Count) : matches.Count;
            int scroll = resetScroll ? 0 : -Rows.AutoScrollPosition.Y;
            // Keep a switch paired with its app even while a background search
            // reorders results between pressing and releasing the mouse.
            var reusable = switches.Where(row => row.App.Key.Length > 0)
                .ToDictionary(row => row.App.Key, StringComparer.OrdinalIgnoreCase);
            Rows.SuspendLayout();
            try {
                var old = switches.ToArray();
                switches.Clear();
                for (int i = 0; i < count; i++) {
                    AppSwitch row;
                    if (!reusable.TryGetValue(matches[i].Key, out row)) {
                        row = new AppSwitch(nameFont, detailFont) { Height = D(58) };
                        row.Click += RowClicked;
                        Rows.Controls.Add(row);
                    }
                    else reusable.Remove(matches[i].Key);
                    row.TabIndex = i;
                    row.Bind(matches[i], filtering, tips);
                    switches.Add(row);
                }
                foreach (var row in old) {
                    if (row.App.Key.Length > 0 && !reusable.ContainsKey(row.App.Key)) continue;
                    tips.SetToolTip(row, null);
                    row.Click -= RowClicked;
                    row.Dispose();
                }
            } finally { Rows.ResumeLayout(false); }
            heading.Text = !filtering ? "Running and saved apps" : count < matches.Count ?
                "First " + count + " of " + matches.Count + " results" : count == 1 ? "1 result" : count + " results";
            counter.Text = catalog.ExcludedCount + (filtering ? " excluded in total" : " excluded");
            // A background result arriving after a quick removal must not
            // take the Restore action away from the user.
            if (!keepRemoval) { removed = null; restore.Visible = false; }
            more.Text = "Show " + Math.Min(PageSize, matches.Count - count) + " more";
            more.Visible = count < matches.Count && removed == null;
            bool busy = windows != null || (filtering && loadingInstalled);
            bool failed = runningFailed || (filtering && installedFailed);
            string status = busy ? (windows != null ? "Checking running apps…" : "Searching installed apps…") :
                failed ? (runningFailed ? "Couldn’t read running apps. Select Refresh to try again." :
                "Couldn’t read installed apps. Select Refresh to try again.") : "";
            Empty.Text = status.Length != 0 ? status : filtering ?
                "No matching apps.\r\nTry another name, or open the app and select Refresh." :
                "No running or saved apps.\r\nSearch for an installed app to exclude it.";
            Empty.Visible = count == 0; Rows.Visible = count > 0;
            if (removed == null)
                ShowNote(count > 0 && status.Length > 0 ? status : count < matches.Count ? "Type more of the app name to narrow the results." :
                    filtering ? "Each switch applies to all windows of that app." : Hint);
            else PerformLayout();
            Rows.AutoScrollPosition = new Point(0, scroll);
            BindIcons();
        }

        // Fetch only visible result-set icons, never all the installed icons.
        // Coalesce new searches while a batch is reading. No UI handles leave
        // the owning thread and each image has exactly one owner.
        void BindIcons()
        {
            if (icons.Count > Math.Max(96, switches.Count * 2)) {
                var inUse = new HashSet<string>(switches.Select(row => row.App.Path), StringComparer.OrdinalIgnoreCase);
                foreach (string path in icons.Keys.Where(key => !inUse.Contains(key)).ToArray()) {
                    if (icons[path] != null) icons[path].Dispose();
                    icons.Remove(path);
                }
            }
            foreach (var row in switches) {
                Bitmap image;
                row.AppIcon = row.App.Path != null && icons.TryGetValue(row.App.Path, out image) ? image : null;
                row.Invalidate();
            }
            if (active && !readingIcons) ReadIcons();
        }
        async void ReadIcons()
        {
            var paths = switches.Select(row => row.App.Path).Where(path => !String.IsNullOrEmpty(path) && !icons.ContainsKey(path))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(16).ToArray();
            if (paths.Length == 0) return;
            int ticket = generation;
            readingIcons = true;
            var images = await Task.Run(delegate {
                var result = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
                foreach (string path in paths) {
                    if (ticket != generation) break;
                    try { result[path] = WindowShelfCatalog.ReadExecutableIcon(path, 48); }
                    catch (Exception) { result[path] = null; }
                }
                return result;
            });
            readingIcons = false;
            foreach (var pair in images) {
                if (ticket == generation && !IsDisposed) icons.Add(pair.Key, pair.Value);
                else if (pair.Value != null) pair.Value.Dispose();
            }
            if (!IsDisposed && active) BindIcons();
        }
        void ClearIcons()
        {
            foreach (var row in switches) row.AppIcon = null;
            foreach (var icon in icons.Values) if (icon != null) icon.Dispose();
            icons.Clear();
        }

        protected override bool ProcessCmdKey(ref Message message, Keys key)
        {
            if (key == (Keys.Control | Keys.F)) { Search.Input.Focus(); Search.Input.SelectAll(); return true; }
            if (key == Keys.Escape && Search.Input.TextLength != 0) { Search.Input.Focus(); Search.Input.Clear(); return true; }
            if (key == Keys.Down && Search.Input.Focused) {
                var first = switches.FirstOrDefault(row => row.Enabled);
                if (first != null) return first.Focus();
            }
            if ((key == Keys.Up || key == Keys.Down) && Rows.ContainsFocus) {
                int step = key == Keys.Down ? 1 : -1;
                int i = switches.FindIndex(row => row.Focused) + step;
                while (i >= 0 && i < switches.Count) {
                    if (switches[i].Enabled) return switches[i].Focus();
                    i += step;
                }
                if (i < 0) Search.Input.Focus();
                else if (more.Visible) more.Focus();
                return true;
            }
            return base.ProcessCmdKey(ref message, key);
        }

        int D(int pixels) { return Ui.Pixels(pixels, DeviceDpi); }
        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); PerformLayout(); }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (!ready || layingOut) return;
            layingOut = true;
            try {
                int gap = D(ClientSize.Height < D(340) ? 8 : 12), pad = D(16), w = Math.Max(1, ClientSize.Width - gap * 2);
                int inner = Math.Max(1, w - pad * 2), head = Math.Max(D(22), title.Font.Height + 1);
                int button = Math.Max(D(100), RefreshButton.PreferredSize.Width);
                int copy = Math.Max(1, inner - button - gap);
                int lines = TextRenderer.MeasureText(description.Text, Font, new Size(copy, Int32.MaxValue), TextFormatFlags.WordBreak).Height;
                intro.SetBounds(gap, gap, w, gap * 2 + head + D(4) + lines);
                title.SetBounds(pad, gap, copy, head);
                description.SetBounds(pad - D(2), title.Bottom + D(4), copy, lines);
                int bh = Math.Max(D(35), RefreshButton.MinimumSize.Height);
                RefreshButton.SetBounds(w - pad - button, (intro.Height - bh) / 2, button, bh);
                int top = intro.Bottom + gap;
                body.SetBounds(gap, top, w, Math.Max(1, ClientSize.Height - gap - top));
                Search.SetBounds(pad, gap, inner, Math.Max(D(38), Search.Input.PreferredHeight + gap));
                int countWidth = D(145);
                heading.SetBounds(pad, Search.Bottom + D(8), Math.Max(1, inner - countWidth), head);
                counter.SetBounds(w - pad - countWidth, heading.Top, countWidth, head);
                int foot = Math.Max(D(32), detailFont.Height + D(10));
                divider.SetBounds(pad, body.Height - foot - D(7), inner, D(1));
                int rw = Math.Max(D(165), Math.Max(restore.PreferredWidth, more.PreferredWidth) + D(4));
                restore.SetBounds(w - pad - rw, divider.Bottom, rw, foot);
                more.Bounds = restore.Bounds;
                note.SetBounds(pad - D(2), divider.Bottom, Math.Max(1, inner - (removed != null || more.Visible ? rw + gap : 0)), foot);
                top = heading.Bottom + D(3);
                Empty.SetBounds(pad, top, inner, Math.Max(1, divider.Top - top - D(3)));
                Rows.SetBounds(pad, top, inner, Empty.Height);
                int height = Math.Max(D(58), nameFont.Height + detailFont.Height + gap);
                Rows.AutoScrollMinSize = new Size(0, height * switches.Count);
                int y = Rows.AutoScrollPosition.Y;
                int width = Math.Max(1, inner - (height * switches.Count > Rows.Height ? SystemInformation.VerticalScrollBarWidth + D(8) : 0));
                for (int i = 0; i < switches.Count; ++i) switches[i].SetBounds(0, y + i * height, width, height);
            } finally { layingOut = false; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && ready) {
                ready = false;
                StopRead(); waiting.Dispose(); ClearIcons();
                nameFont.Dispose(); detailFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
