using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TaskbarSelect
{
    // The wizard owns a draft. Only its host can commit it to a controller.
    internal sealed class SetupWizard : TableLayoutPanel
    {
        readonly Dictionary<Display, SetupDisplay> choices = new Dictionary<Display, SetupDisplay>();
        readonly List<Display> displays, editable;
        readonly Panel content = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        readonly SetupScene intro = new SetupScene(true), practice = new SetupScene(false);
        readonly SetupMap map;
        readonly ThemedComboBox picker = new ThemedComboBox { AccessibleName = "Selected display" };
        readonly SetupAction[] modes = new SetupAction[3];
        readonly SetupAction skip, back, next, demonstrate;
        readonly Label instruction = Title("");
        string nextGesture = "start";
        readonly ToggleSwitch move, frame, keys, launch;
        readonly Label progress = Ui.Label(""), explanation = Caption(""), outcome = Caption("");
        readonly Label introHint = Caption("Projects is open on the right."), practiceHint = Caption("");
        readonly Control[] pages;
        readonly bool first;
        int step;
        internal event Action Finished, Skipped;
        internal bool DisplaysChanged { get { return choices.Values.Any(c => c.Choice != c.Original); } }
        internal bool LaunchAtStartup { get { return launch.Checked; } }

        internal Settings Build(Settings current, List<Display> connected)
        {
            return SetupDisplay.Build(current, connected, choices.Values, move.Checked, frame.Checked, keys.Checked);
        }

        internal SetupWizard(Settings current, List<Display> screens, List<Bar> bars, bool firstRun,
            string startupText, bool startupOn, bool startupAvailable)
        {
            SuspendLayout();
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            BackColor = Ui.Background; ForeColor = Ui.Text;
            DoubleBuffered = true;
            first = firstRun;
            displays = screens.ToList();
            editable = displays.Where(d => SetupDisplay.Editable(d, displays)).ToList();
            foreach (Display display in editable) choices.Add(display, new SetupDisplay(display, current));
            map = new SetupMap(displays, choices);
            // Recommend the demonstrated behavior in the first-run draft only.
            // Reopening setup must always reflect the user's saved choices.
            move = new ToggleSwitch("Move windows with a click") {
                Checked = current.MoveWindowsToClickedTaskbar || (firstRun && displays.Count > 1) };
            frame = new ToggleSwitch("Focus frame") {
                Checked = FocusAppearance.FrameStyle(current.FocusIndicatorStyle) != FocusIndicatorMode.Off };
            keys = new ToggleSwitch("Keyboard shortcuts") { Checked = current.KeyboardShortcutsEnabled };
            launch = new ToggleSwitch(startupText) { Checked = startupOn, Enabled = startupAvailable && AppProfile.AllowsStartup };
            skip = new SetupAction(first ? "Skip setup" : "Cancel", delegate { if (Skipped != null) Skipped(); });
            back = new SetupAction("Back", delegate { if (step > 0) Go(step - 1); });
            next = new SetupAction("Get started", delegate {
                if (step < 3) Go(step + 1);
                else if (Finished != null) Finished();
            }) { Primary = true };
            demonstrate = new SetupAction("Show me", delegate { Gesture(nextGesture, true); });
            ColumnCount = 1; ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            RowCount = 3;
            RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            RowStyles.Add(new RowStyle(SizeType.Absolute, 69));
            var header = Row(42, 0, 124);
            header.Padding = new Padding(20, 7, 18, 5);
            var logo = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(1, 5, 7, 5) };
            using (var icon = Branding.LoadAccentIcon(48, current.AccentPreset)) logo.Image = icon.ToBitmap();
            logo.Disposed += delegate { logo.Image.Dispose(); };
            var name = Ui.Label(AppProfile.IsTest ? "Taskbar Select     ·     ISOLATED TEST" : "Taskbar Select");
            name.Font = new Font("Segoe UI Semibold", 10);
            header.Controls.Add(logo, 0, 0); header.Controls.Add(name, 1, 0); header.Controls.Add(skip, 2, 0);
            var footer = Row(104, 0, 102, 148);
            footer.Padding = new Padding(22, 12, 18, 12);
            footer.Paint += delegate(object sender, PaintEventArgs e) {
                using (var line = new Pen(Ui.Line)) e.Graphics.DrawLine(line, 0, 0, footer.Width, 0);
            };
            progress.ForeColor = Ui.Muted;
            var steps = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            steps.Paint += delegate(object sender, PaintEventArgs e) {
                int unit = Math.Max(1, steps.Width / 4);
                for (int i = 0; i < 4; i++) {
                    using (var shape = NativeChrome.Rounded(new RectangleF(i * unit, steps.Height / 2 - unit * .08f, unit * .8f, unit * .16f), unit))
                    using (var brush = new SolidBrush(i <= step ? Ui.Accent : Ui.Line)) e.Graphics.FillPath(brush, shape);
                }
            };
            progress.TextChanged += delegate { steps.Invalidate(); };
            footer.Controls.Add(steps, 0, 0); footer.Controls.Add(progress, 1, 0);
            footer.Controls.Add(back, 2, 0); footer.Controls.Add(next, 3, 0);
            Controls.Add(header, 0, 0); Controls.Add(content, 0, 1); Controls.Add(footer, 0, 2);
            pages = new Control[] { Welcome(), Taskbars(current, bars), Options(), Practice() };
            foreach (Control page in pages) { page.Visible = false; content.Controls.Add(page); }
            NativeChrome.ApplyTheme(picker);
            Go(0);
            ResumeLayout(true);
        }

        internal void Start()
        {
            next.Select();
            if (Visible) intro.PlayIntro();
            else VisibleChanged += PlayOnFirstShow;
        }

        void PlayOnFirstShow(object sender, EventArgs e)
        {
            if (!Visible) return;
            VisibleChanged -= PlayOnFirstShow;
            if (step == 0) intro.PlayIntro();
        }

        void Go(int index)
        {
            if (step == 0) intro.SuspendIntro();
            if (step == 1) map.StopPreview();
            content.SuspendLayout();
            pages[step].Visible = false;
            step = index;
            pages[step].Visible = true;
            pages[step].BringToFront();
            back.Visible = step > 0;
            next.Text = step == 3 ? "Finish" : step == 0 ? "Get started" : "Continue";
            progress.Text = (step + 1) + " of 4";
            content.ResumeLayout(true);
            if (index == 0 && Visible && (IsHandleCreated || intro.IsHandleCreated)) intro.PlayIntro();
            if (index == 1) UpdateMode();
            if (index == 3) Gesture("start");
            if (Visible) next.Select();
        }

        Control Welcome()
        {
            var page = Stack(-15, 54, 38, -70, 34, 42, -15);
            Add(page, Title(first ? "Welcome to Taskbar Select" : "Quick setup"), 1);
            Add(page, Caption("Find a window, focus it, or bring it to your screen."), 2);
            Add(page, intro, 3);
            Add(page, introHint, 4);
            var playback = new SetupAction("Play demo", intro.ToggleIntro);
            Add(page, playback, 5);
            playback.Dock = DockStyle.None; playback.Anchor = AnchorStyles.None;
            playback.Size = new Size(134, 34);
            bool started = false;
            intro.ActionChanged += stepName => {
                bool manual = stepName == "left" || stepName == "right";
                started |= intro.IntroPlaying || manual;
                playback.Text = intro.IntroPlaying ? "Pause demo" : started ? "Resume demo" : "Play demo";
                switch (stepName) {
                    case "move": introHint.Text = "Left-click the folder icon to bring Projects to the left screen."; break;
                    case "find": introHint.Text = "Hover over the thumbnail to see where Projects is open."; break;
                    case "focus": introHint.Text = "Right-click the thumbnail to focus Projects without moving it."; break;
                    case "return": introHint.Text = "Left-click the icon on the right to bring Projects back."; break;
                    default: introHint.Text = "Projects is on the " + stepName + ". Click the other folder icon to move it back."; break;
                }
                intro.AccessibleDescription = introHint.Text;
            };
            return page;
        }

        Control Taskbars(Settings current, List<Bar> bars)
        {
            var page = Stack(-3, 44, 36, -94, 42, 48, 48, -3);
            Add(page, Title("Where do you want a taskbar?"), 1);
            string hint = "Select a screen to change its taskbar. Your main taskbar stays visible.";
            if (!displays.Any(d => !d.Primary)) hint = "Connect another screen, then reopen Quick setup from Displays.";
            else if (editable.Count == 0) hint = "Windows can’t identify the secondary displays yet. Try again from Displays.";
            else if (SettingsForm.SecondaryTaskbarsMissing(displays, bars))
                hint = "Missing taskbars? Check “Show my taskbar on all displays” in Windows Settings.";
            else if (editable.Count < displays.Count(d => !d.Primary))
                hint = "Only screens that Windows can identify individually can be changed.";
            Add(page, Caption(hint), 2);
            Add(page, map, 3);
            var select = Row(0, 128);
            picker.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            picker.BackColor = Ui.Surface; picker.ForeColor = Ui.Text;
            foreach (Display d in editable)
                picker.Items.Add(d.Device.Replace(@"\\.\DISPLAY", "Display ") + "  ·  " + current.DisplayName(d));
            picker.Enabled = editable.Count > 0;
            if (editable.Count == 0) { picker.Items.Add("No editable screen"); picker.SelectedIndex = 0; }
            var identify = new SetupAction("Identify", delegate { DisplayIdentifier.Show(displays); });
            identify.Enabled = displays.Count > 1;
            select.Controls.Add(picker, 0, 0); select.Controls.Add(identify, 1, 0);
            Add(page, select, 4);
            var group = Row(0, 0, 0);
            string[] names = { "Windows taskbar", "Ghost Bar", "Hidden" };
            for (int i = 0; i < names.Length; i++) {
                SetupBar bar = (SetupBar)i;
                modes[i] = new SetupAction(names[i], delegate {
                    if (map.Selected == null) return;
                    choices[map.Selected].Choice = bar;
                    UpdateMode();
                });
                group.Controls.Add(modes[i], i, 0);
            }
            Add(page, group, 5);
            Add(page, explanation, 6);
            map.SelectionChanged += delegate { UpdateMode(); };
            picker.SelectedIndexChanged += delegate {
                if (editable.Count > 0 && picker.SelectedIndex >= 0 && map.Selected != editable[picker.SelectedIndex])
                    map.Selected = editable[picker.SelectedIndex];
            };
            map.Selected = editable.FirstOrDefault();
            UpdateMode();
            return page;
        }

        void UpdateMode()
        {
            Display d = map.Selected;
            int selected = d == null ? -1 : (int)choices[d].Choice;
            if (d != null) picker.SelectedIndex = editable.IndexOf(d);
            for (int i = 0; i < modes.Length; i++) {
                modes[i].Enabled = d != null; modes[i].Mark(selected == i);
            }
            if (step == 1 && selected == (int)SetupBar.Ghost) map.PreviewGhost();
            else map.StopPreview();
            explanation.Text = selected < 0 ? "You can continue without changing any taskbars." :
                selected == (int)SetupBar.Windows ? "Keep the regular Windows taskbar on this screen." :
                selected == (int)SetupBar.Ghost ? "Hover at the bottom center to show your apps. Move away to hide them." :
                "Leave this screen clear of both the Windows taskbar and Ghost Bar.";
            map.Invalidate();
        }

        Control Options()
        {
            var page = Stack(-12, 52, 42, -20, -20, -20, -20, -12);
            Add(page, Title("Across all displays"), 1);
            Add(page, Caption("These choices apply to every screen. You can change them anytime."), 2);
            Add(page, Setting(move, "Bring a window to the screen where you click its Windows taskbar icon."), 3);
            Add(page, Setting(frame, "Outline the active window and highlight windows you preview."), 4);
            Add(page, Setting(keys, "Use shortcuts across apps. You can choose the keys in Shortcuts."), 5);
            Add(page, Setting(launch, AppProfile.IsTest ? "Your Windows startup settings stay unchanged during testing." :
                "Run Taskbar Select when you sign in."), 6);
            return page;
        }

        static Control Setting(ToggleSwitch toggle, string hint)
        {
            var row = Stack(-50, -50);
            row.Margin = new Padding(4, 0, 4, 0);
            toggle.Font = new Font("Segoe UI Semibold", 11);
            toggle.Margin = new Padding(4, 0, 4, 0);
            Add(row, toggle, 0);
            var help = Caption(hint);
            help.TextAlign = ContentAlignment.TopLeft;
            help.Padding = new Padding(54, 0, 0, 0);
            help.Margin = Padding.Empty;
            help.Font = new Font("Segoe UI", 9.5f);
            Add(row, help, 1);
            return row;
        }

        Control Practice()
        {
            var page = Stack(-7, 49, 37, -86, 42, 43, -7);
            Add(page, instruction, 1);
            Add(page, practiceHint, 2);
            Add(page, practice, 3);
            Add(page, outcome, 4);
            Add(page, demonstrate, 5);
            demonstrate.Dock = DockStyle.None; demonstrate.Anchor = AnchorStyles.None;
            demonstrate.Size = new Size(174, 36);
            practice.ActionChanged += action => Gesture(action);
            return page;
        }

        void Gesture(string action, bool example = false)
        {
            // The practice target is a Windows taskbar. If movement is off,
            // don't show a move the user won't get on their real desktop.
            if (action == "move" && !move.Checked) action = "focus";
            bool focusOnly = action == "focus" && !move.Checked;
            practice.ShowGesture(action, frame.Checked, focusOnly, example);
            string source = practice.ProjectsOnRight ? "right" : "left";
            string target = practice.ProjectsOnRight ? "left" : "right";
            // A move starts the next trip. Leaving a preview doesn't change sides.
            bool landed = practice.HasMoved && (action == "move" || action == "leave");
            if (focusOnly) {
                instruction.Text = "The window stayed on the " + source;
                practiceHint.Text = "Try again or choose Finish when you’re ready.";
                outcome.Text = "Click-to-move is off. Choose Back to turn it on.";
                nextGesture = "start";
            } else if (action == "focus") {
                instruction.Text = "Left-click the icon or thumbnail";
                practiceHint.Text = "Either one brings Projects to the " + target + " screen.";
                outcome.Text = "You can click the folder icon right away, even before the thumbnail appears.";
                nextGesture = "move";
            } else if (action == "peek" || (action == "open" && !frame.Checked)) {
                instruction.Text = "Right-click to focus in place";
                practiceHint.Text = "Right-click the preview on the " + target + ". Projects will stay on the " + source + ".";
                outcome.Text = !frame.Checked ? "Right-click keeps the window where it is." :
                    example ? "The pointer is on the thumbnail. The outline shows where Projects is open." :
                    practice.HasMoved ? "Move away to restore the green focus frame." :
                    "Move off the preview and the outline disappears.";
                // Leaving a real hover to reach the button mustn't change the button under the pointer.
                nextGesture = example || !frame.Checked ? "focus" : "peek";
            } else {
                instruction.Text = landed ? "Projects is on the " + source :
                    frame.Checked ? "Find the Projects window" : "Right-click to focus in place";
                practiceHint.Text = landed ? "Click the folder icon or its thumbnail on the " + target + " to bring it back." :
                    action == "open" ? "Move your pointer onto the small preview above the folder icon." :
                    "Hover over the highlighted folder icon on the " + target + " taskbar.";
                outcome.Text = landed ? "Keep practicing in either direction or choose Finish." :
                    action == "open" ? "The small preview above an app’s icon is called a thumbnail." :
                    "Try it here. Your real windows stay in place.";
                nextGesture = frame.Checked ? "peek" : "focus";
            }
            demonstrate.Text = focusOnly ? "Try again" : nextGesture == "peek" ? "Show me" :
                nextGesture == "focus" ? "Show right-click" : "Show left-click";
            practice.AccessibleDescription = instruction.Text + ". " + practiceHint.Text;
        }

        static Label Title(string text)
        {
            var label = Caption(text);
            label.ForeColor = Ui.Text; label.Font = new Font("Segoe UI", 22, FontStyle.Bold);
            return label;
        }
        static Label Caption(string text)
        {
            var label = Ui.Label(text);
            label.TextAlign = ContentAlignment.MiddleCenter; label.ForeColor = Ui.Muted;
            label.Margin = Padding.Empty; label.Font = new Font("Segoe UI", 11);
            return label;
        }
        static void Add(TableLayoutPanel parent, Control child, int row)
        {
            child.Dock = DockStyle.Fill;
            parent.Controls.Add(child, 0, row);
        }
        // Positive sizes are logical pixels. Negative sizes share the remaining space.
        static TableLayoutPanel Stack(params int[] heights)
        {
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = heights.Length, Margin = Padding.Empty };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int h in heights) grid.RowStyles.Add(new RowStyle(h > 0 ? SizeType.Absolute : SizeType.Percent, Math.Abs(h)));
            if (heights.Length > 2) grid.Resize += delegate {
                int inset = Math.Max(14 * grid.DeviceDpi / 96, (grid.ClientSize.Width - 620 * grid.DeviceDpi / 96) / 2);
                if (grid.Padding.Left != inset) grid.Padding = new Padding(inset, 0, inset, 0);
            };
            return grid;
        }
        static TableLayoutPanel Row(params int[] widths)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = widths.Length, RowCount = 1 };
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            foreach (int w in widths) row.ColumnStyles.Add(new ColumnStyle(w == 0 ? SizeType.Percent : SizeType.Absolute, w == 0 ? 100 : w));
            return row;
        }
    }

    internal sealed class SetupAction : Button
    {
        internal bool Primary;
        bool marked, hover;
        internal SetupAction(string title, Action action)
        {
            Text = title; Dock = DockStyle.Fill; Margin = new Padding(4, 3, 4, 3);
            Font = new Font("Segoe UI Semibold", 10);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Click += delegate { action(); };
        }
        internal void Mark(bool selected)
        {
            marked = selected; AccessibleDescription = selected ? "Selected" : null;
            Invalidate();
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent.BackColor);
            if (Width < 3 || Height < 3) return;
            bool high = SystemInformation.HighContrast;
            bool hot = hover && Enabled && !Primary;
            Color fill = Primary ? Ui.Accent : hot ? Ui.Hover : Ui.Surface;
            Color ink = !Enabled ? Ui.Muted : high && (Primary || hot) ? SystemColors.HighlightText :
                Primary ? (fill.GetBrightness() > .53f ? Color.FromArgb(12, 42, 31) : Color.White) :
                marked ? Ui.Accent : Ui.Text;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = NativeChrome.Rounded(new RectangleF(.75f, .75f, Width - 1.5f, Height - 1.5f), high ? 0 : 7 * DeviceDpi / 96f))
            using (var surface = new SolidBrush(fill))
            using (var border = new Pen(marked || Primary ? Ui.Accent : Ui.Line, marked ? 1.5f : 1)) {
                g.FillPath(surface, path); g.DrawPath(border, path);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, ink, TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4), ink, fill);
        }
    }
}
