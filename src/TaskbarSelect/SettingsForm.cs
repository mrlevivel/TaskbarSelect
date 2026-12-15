using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed partial class SettingsForm : Form
    {
        internal const string WindowSizingHelp = "Keep window size retains pixel dimensions where they fit. Relative sizing preserves a floating window's shape as it scales between the monitors' usable work areas. Apps can set their own minimum size or DPI behavior.";
        internal const string GhostBarWidthHelp = "Width of the activation area at each screen's bottom-center edge, in physical pixels. A narrower area reduces accidental openings. Range: 80 to 960 px; default: 480 px. Focus activation width or height to preview the effective area on every enabled Ghost Bar; leave both fields to dismiss the preview.";
        internal const string GhostBarHeightHelp = "Height of the activation area inside each enabled Ghost Bar monitor's bottom edge, in physical pixels. Range: 1 to 96 px; default: 6 px. A shallower area reduces accidental openings near playback controls. With stacked monitors, passing into a lower monitor does not open the upper Ghost Bar; hold the pointer inside its activation band. Focus activation width or height to preview the effective area; leave both fields to dismiss the preview.";
        internal const string GhostBarDelayHelp = "How long the pointer must stay in the activation area before the Ghost Bar opens. A longer delay reduces accidental openings. Range: 100 to 1500 ms; default: 100 ms. App-preview and full-size peek timing stay the same.";
        internal const string FocusIndicatorLightingHelp = "None keeps the plain frame. Soft glow and Illuminated add steady light. Energy flow travels continuously. Settle fades to a quiet line. Corners emphasizes the corners. Reduced motion keeps the frame still.";
        readonly Controller controller;
        readonly DisplayMap map = new DisplayMap();
        readonly Label monitorName = Ui.Label(""), monitorDetail = Ui.Label(""), status = Ui.Label(""), saved = Ui.Label("");
        readonly FlowLayoutPanel setupRow;
        readonly Label setupMessage;
        readonly Button taskbarSettings;
        Button refreshDisplays;
        internal event Action RetryExitRequested;
        readonly RowStyle setupRowStyle;
        readonly TextBox nickname = new TextBox { BorderStyle = BorderStyle.None, MaxLength = 48 };
        readonly ToggleSwitch moveWindows = new ToggleSwitch("Bring windows to the taskbar I click") { SwitchOnRight = true }, startup;
        readonly ToggleSwitch startMinimized;
        readonly PreferencesPage preferences;
        readonly ComboBox windowSizing = new ThemedComboBox();
        readonly AppearancePage appearancePage = new AppearancePage();
        ToggleSwitch focusIndicator { get { return appearancePage.FocusFrame; } }
        AppearanceChoiceGrid focusIndicatorFinish { get { return appearancePage.FinishChoices; } }
        AppearanceChoiceGrid focusIndicatorLighting { get { return appearancePage.LightingChoices; } }
        AppearanceChoiceGrid accentPreset { get { return appearancePage.AccentChoices; } }
        readonly NumericUpDown shelfActivationWidth, shelfActivationHeight, shelfHoverDelay;
        readonly AppsPage appsPage;
        readonly ToolTip tips = new ToolTip();
        readonly Button undoMove, pauseMove, pauseAll;
        readonly Label pauseAllHelp;
        readonly ToggleSwitch administratorSupport;
        bool administratorReading;
        const string AdministratorHelp = "Control administrator windows such as Task Manager. Turning on remembers approval for this build.\nTurning off stops support and removes saved approval. Windows may ask for permission.\nApps opened through search keep normal permissions.";
        const string UndoHelp = "Undo the latest window move, layout or minimize performed with the minimize shortcut.";
        Icon windowIcon;
        string windowIconPreset;
        Color windowIconAccent;
        AppUpdateForm updateForm;
        int revision = -1;
        Color renderedAccent = Ui.Accent;
        bool reading, active, activationPreviewUpdatePending;
        internal bool TaskbarIdentityReady { get; private set; }
        IntPtr taskbarIdentityWindow;
        static IntPtr settingsTaskbarWindow;
        NativeRestore nativeRestore;

        sealed class NativeRestore
        {
            internal Rectangle Normal;
            internal bool Maximized;
            internal Native.MonitorInfo Source, Destination;
            internal Action Finish;
            internal bool PositionChecked;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WindowPosition
        {
            internal IntPtr Window, InsertAfter;
            internal int X, Y, Width, Height;
            internal uint Flags;
        }

        internal void ExpectNativeRestore(Rectangle normal, bool maximized, Native.MonitorInfo source, Native.MonitorInfo destination, Action finish)
        {
            var expected = new NativeRestore { Normal = normal, Maximized = maximized, Source = source, Destination = destination, Finish = finish };
            nativeRestore = expected;
            // The restore messages precede the next posted UI callback. Expire the
            // override if Windows abandons the restore without committing a position.
            BeginInvoke(new MethodInvoker(delegate { if (nativeRestore == expected) FinishNativeRestore(); }));
        }

        void FinishNativeRestore()
        {
            var expected = nativeRestore;
            nativeRestore = null;
            expected.Finish();
        }

        void AdjustNativeRestore(IntPtr data)
        {
            var expected = nativeRestore;
            if (expected.PositionChecked || data == IntPtr.Zero || WindowStateNative.IsMinimized(Handle)) return;
            var pos = (WindowPosition)Marshal.PtrToStructure(data, typeof(WindowPosition));
            if (pos.Window != Handle || (pos.Flags & 3) != 0 || pos.Width <= 0 || pos.Height <= 0) return;
            expected.PositionChecked = true;
            // Explorer can compute its first visible rectangle before WM_QUERYOPEN.
            // Correct only a proposal still on the original screen.
            if (Screen.FromRectangle(new Rectangle(pos.X, pos.Y, pos.Width, pos.Height)).DeviceName != expected.Source.Device) return;
            if (expected.Maximized) {
                var from = expected.Source.Work;
                var to = expected.Destination.Work;
                pos.X += to.Left - from.Left; pos.Y += to.Top - from.Top;
                pos.Width += (to.Right - to.Left) - (from.Right - from.Left);
                pos.Height += (to.Bottom - to.Top) - (from.Bottom - from.Top);
            } else {
                pos.X = expected.Normal.Left; pos.Y = expected.Normal.Top;
                pos.Width = expected.Normal.Width; pos.Height = expected.Normal.Height;
            }
            Marshal.StructureToPtr(pos, data, false);
        }

        internal static bool IsSettingsWindow(IntPtr window)
        {
            return window != IntPtr.Zero && window == System.Threading.Interlocked.CompareExchange(
                ref settingsTaskbarWindow, IntPtr.Zero, IntPtr.Zero);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            taskbarIdentityWindow = Handle;
            TaskbarIdentityReady = SettingsTaskbarIdentity.Apply(taskbarIdentityWindow, SettingsTaskbarIdentity.CurrentId);
            System.Threading.Interlocked.Exchange(ref settingsTaskbarWindow, taskbarIdentityWindow);
            base.OnHandleCreated(e);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            nativeRestore = null;
            // Release the shell property while this HWND is still owned by us;
            // recreation installs the same profile identity on the new handle.
            System.Threading.Interlocked.CompareExchange(ref settingsTaskbarWindow, IntPtr.Zero, taskbarIdentityWindow);
            if (TaskbarIdentityReady) SettingsTaskbarIdentity.Clear(taskbarIdentityWindow);
            TaskbarIdentityReady = false;
            taskbarIdentityWindow = IntPtr.Zero;
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message message)
        {
            IntPtr destination;
            if (message.Msg == 0x0013 && controller != null &&
                controller.Mover.TryTakeSettingsRestoreTarget(message.HWnd, out destination))
                controller.Mover.StageSettingsRestore(this, destination);
            // Our own move/size loop shares the UI thread with the indicator.
            // Remove its surface before entering that loop rather than waiting
            // for the low-priority timer or queued accessibility events.
            if (message.Msg == 0x0231) ObserveFocusMoveSize(true);
            base.WndProc(ref message);
            if (message.Msg == 0x0046 && nativeRestore != null) AdjustNativeRestore(message.LParam);
            if (message.Msg == 0x0047 && nativeRestore != null && nativeRestore.PositionChecked &&
                !WindowStateNative.IsMinimized(Handle)) FinishNativeRestore();
            if (message.Msg == 0x0232) ObserveFocusMoveSize(false);
        }
        protected override void OnSystemColorsChanged(EventArgs e)
        {
            base.OnSystemColorsChanged(e);
            if (controller == null || Disposing || IsDisposed || undoMove == null) return;
            RefreshTheme(); map.RefreshAppearance(); Invalidate(true);
        }
        void RefreshTheme()
        {
            Ui.Theme(this);
            foreach (Control child in Controls.Cast<Control>().SelectMany(AllControls)) {
                if (child.AccessibleName == "Application subtitle" || child.AccessibleName == "Profile badge") child.ForeColor = Ui.Muted;
            }
            SetDisplayColors(); saved.ForeColor = Ui.Muted;
            if (appsPage != null) appsPage.RefreshColors();
            SetShortcutColors();
            appearancePage.SynchronizePreview();
            if (preferences != null) preferences.RefreshColors();
        }
        static IEnumerable<Control> AllControls(Control root)
        {
            yield return root;
            foreach (Control child in root.Controls) foreach (Control descendant in AllControls(child)) yield return descendant;
        }
        void ObserveFocusMoveSize(bool moving)
        {
            try {
                if (controller != null && controller.FocusFrame != null)
                    controller.FocusFrame.ObserveMoveSize(Handle, moving);
            } catch (Exception) {
                // Optional decoration must never interrupt moving Settings.
                if (controller != null && controller.FocusFrame != null) controller.FocusFrame.Hide();
            }
        }

        internal SettingsForm(Controller state)
        {
            controller = state; RefreshAccentIcon(); Text = AppProfile.Title;
            map.Tips = tips;
            map.ReadStatus = controller.DisplayStatus;
            Font = new Font("Segoe UI", 10); AutoScaleMode = AutoScaleMode.Dpi;
            ConfigureHelp(tips);
            ClientSize = new Size(920, 860); MinimumSize = new Size(740, 540); StartPosition = FormStartPosition.CenterScreen;
            var root = settingsRoot = Table(1); root.Padding = new Padding(20, 14, 20, 12);
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            setupRowStyle = new RowStyle(SizeType.Absolute, 0);
            root.RowStyles.Add(setupRowStyle);
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            var heading = Table(2); heading.ColumnStyles.Clear();
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
            heading.RowCount = 1; heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var brand = Table(1); brand.RowCount = 2; brand.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            brand.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            var title = Ui.Label("Taskbar Select"); title.Font = new Font(Font.FontFamily, 20, FontStyle.Bold);
            title.AccessibleName = "Application title"; title.Margin = Padding.Empty;
            var subtitle = Ui.Label("Windows, displays & shortcuts"); subtitle.AccessibleName = "Application subtitle";
            subtitle.Margin = Padding.Empty; brand.Controls.Add(title, 0, 0); brand.Controls.Add(subtitle, 0, 1);
            heading.Controls.Add(brand, 0, 0);
            var profileBadge = Ui.Label(AppProfile.IsTest ? "ISOLATED TEST" : "");
            profileBadge.AccessibleName = "Profile badge"; profileBadge.TextAlign = ContentAlignment.MiddleRight;
            profileBadge.Font = new Font(Font.FontFamily, 8.5f, FontStyle.Bold); profileBadge.Margin = Padding.Empty;
            profileBadge.Visible = AppProfile.IsTest;
            heading.Controls.Add(profileBadge, 1, 0);
            root.Controls.Add(heading, 0, 0);
            var tabs = new ThemedTabControl { Dock = DockStyle.Fill, AccessibleName = "Sections" };
            var displays = new TabPage("Displays") { UseVisualStyleBackColor = false, AutoScroll = true };
            var apps = new TabPage("Apps") { UseVisualStyleBackColor = false, AutoScroll = true };
            var settings = new TabPage("Settings") { UseVisualStyleBackColor = false };
            var appearance = new TabPage("Appearance") { UseVisualStyleBackColor = false, AutoScroll = true };
            var shortcutsTab = new TabPage("Shortcuts") { UseVisualStyleBackColor = false, AutoScroll = true };
            tabs.TabPages.AddRange(new[] { displays, apps, shortcutsTab, appearance, settings }); root.Controls.Add(tabs, 0, 1);
            appearance.Controls.Add(appearancePage);
            shortcutsTab.Controls.Add(BuildShortcutPage());
            if (AppProfile.IsTest) {
                var arguments = Environment.GetCommandLineArgs();
                if (arguments.Contains("--show-settings")) tabs.SelectedTab = settings;
                else if (arguments.Contains("--show-apps")) tabs.SelectedTab = apps;
                else if (arguments.Contains("--show-appearance")) tabs.SelectedTab = appearance;
                else if (arguments.Contains("--show-shortcuts")) tabs.SelectedTab = shortcutsTab;
            }
            displays.Controls.Add(BuildDisplayPage(displays));

            appsPage = new AppsPage(tips, delegate(ExclusionApp app, bool exclude) {
                Change(s => AppExclusions.Set(s.ExcludedApps, app, exclude), "App exclusion");
            });
            apps.AutoScrollMinSize = appsPage.MinimumSize;
            appsPage.SizeChanged += delegate {
                if (apps.AutoScrollMinSize != appsPage.MinimumSize) apps.AutoScrollMinSize = appsPage.MinimumSize;
            };
            apps.Controls.Add(appsPage);

            settings.AutoScroll = true;
            preferences = new PreferencesPage(tips);
            settings.Controls.Add(preferences);
            startup = preferences.Startup;
            startMinimized = preferences.StartMinimized;
            administratorSupport = preferences.Administrator;
            shelfActivationWidth = preferences.ActivationWidth.Input;
            shelfActivationHeight = preferences.ActivationHeight.Input;
            shelfHoverDelay = preferences.HoverDelay.Input;
            var startupApps = preferences.StartupApps;
            startupApps.Click += delegate { Run(delegate { System.Diagnostics.Process.Start("ms-settings:startupapps"); }); };
            Describe(startup, "Launch quietly when you sign in and apply your saved taskbar choices.");
            startupApps.Enabled = !AppProfile.IsTest;
            Describe(startupApps, "Open Windows Startup apps to enable or disable Taskbar Select at sign-in.");
            const string startMinimizedHelp = "When Taskbar Select is closed, opening it manually starts it in the system tray. Open Settings from its tray icon or from Start again.";
            Describe(startMinimized, startMinimizedHelp);
            Describe(administratorSupport, "Turn on to control administrator windows and remember approval for this build. Turn off to stop support now and remove saved approval. Windows may ask for permission.");
            administratorSupport.CheckedChanged += delegate {
                if (administratorReading) return;
                var permissions = controller.AdministratorPermissions;
                if (!controller.DesktopRuntime || permissions == null || permissions.Busy) { UpdateAdministratorStatus(); return; }
                bool requested = administratorSupport.Checked;
                administratorSupport.Busy = true;
                Run(delegate { permissions.Request(requested); UpdateAdministratorStatus(); });
            };
            Describe(shelfActivationWidth, GhostBarWidthHelp); Describe(shelfActivationHeight, GhostBarHeightHelp); Describe(shelfHoverDelay, GhostBarDelayHelp);
            focusIndicator.AccessibleName = "Focus frame";
            const string focusHelp = "Show a thin frame around the focused eligible app window. The frame follows it without moving or resizing it. Turning it off keeps your frame style, lighting and color choices.";
            Describe(focusIndicator, focusHelp);
            focusIndicatorFinish.AccessibleName = "Frame style";
            Describe(focusIndicatorFinish, "Muted edge keeps the restrained two-pixel frame. Accent outline uses a crisp one-pixel line in your accent color. Both can be used with any frame lighting.");
            focusIndicatorLighting.AccessibleName = "Frame lighting";
            Describe(focusIndicatorLighting, FocusIndicatorLightingHelp);
            accentPreset.AccessibleName = "Accent color";
            const string accentHelp = "Choose an accent or use + to pick a custom color. The thumbnail color adjusts automatically. Forest Green is the default for new profiles. Windows and other apps keep their own colors.";
            Describe(accentPreset, accentHelp);
            var checkForUpdates = preferences.CheckUpdates;
            checkForUpdates.Click += delegate { ShowUpdates(); };
            checkForUpdates.AccessibleName = "Check for updates";
            Describe(checkForUpdates, "Check official GitHub releases for a newer version. Updates are checked only when you ask.");
            var windowsTaskbar = preferences.Windows;
            windowsTaskbar.Click += delegate { Run(delegate { System.Diagnostics.Process.Start("ms-settings:taskbar"); }); };
            Describe(windowsTaskbar, "Enable 'Show my taskbar on all displays' so Taskbar Select can manage secondary taskbars.");
            preferences.GitHub.Click += delegate { Run(delegate { System.Diagnostics.Process.Start(AppUpdatePolicy.Repository); }); };
            Describe(preferences.GitHub, "Open the Taskbar Select repository on GitHub.");
            var copyDiagnostics = preferences.Diagnostics;
            copyDiagnostics.Click += delegate { Run(delegate { Clipboard.SetText(Diagnostics.Create(controller)); saved.Text = "Diagnostics copied"; }); };
            Describe(copyDiagnostics, "Copy a support summary without app paths, nicknames, or monitor serial numbers.");
            saved.Margin = Padding.Empty; saved.AccessibleName = "Save status";
            const string automatic = "Settings save automatically", colorTip = "Preset colors save automatically. Use Apply for custom colors.";
            saved.Text = tabs.SelectedTab == appearance ? colorTip : automatic;
            tabs.SelectedIndexChanged += delegate {
                if (saved.Text == automatic || saved.Text == colorTip)
                    saved.Text = tabs.SelectedTab == appearance ? colorTip : automatic;
            };
            root.Controls.Add(saved, 0, 2);
            setupRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty, Visible = false };
            setupMessage = new Label { AutoSize = true, Margin = new Padding(0, 10, 8, 0), UseMnemonic = false };
            setupRow.Controls.Add(setupMessage);
            taskbarSettings = Ui.Button("Taskbar settings", null, delegate { Run(delegate { System.Diagnostics.Process.Start("ms-settings:taskbar"); }); });
            Describe(taskbarSettings, "Check Windows' 'Show my taskbar on all displays' setting.");
            setupRow.Controls.Add(taskbarSettings);
            root.Controls.Add(setupRow, 0, 3);
            var footer = Table(2); footer.Padding = new Padding(0, 6, 0, 0); footer.ColumnStyles.Clear(); footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            status.AccessibleName = "Taskbar status"; status.TextAlign = ContentAlignment.MiddleLeft;
            footer.Controls.Add(status, 0, 0);
            var footerTools = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Dock = DockStyle.Fill };
            undoMove = Ui.Button("Undo", "undo-2", delegate { Run(delegate { if (!controller.LayoutRecoveryPending) controller.Mover.Undo(); saved.Text = controller.Mover.LastStatus; }); });
            pauseMove = Ui.Button("Pause moves", "pause", delegate { Run(delegate { controller.ToggleMovementPause(); }); });
            pauseAll = Ui.Button("Pause all", null, delegate {
                if (controller.ExitRecoveryPending) {
                    var retry = RetryExitRequested;
                    if (retry != null) retry();
                    return;
                }
                Run(delegate {
                    if (!controller.LayoutRecoveryPending || controller.Enabled) controller.Enabled = !controller.Enabled;
                    controller.Refresh(true);
                    controller.Revision++;
                });
            });
            pauseAllHelp = CreateInfoMarker("Pause all", "Show all taskbars temporarily. Your saved choices are kept.");
            footerTools.Controls.Add(undoMove); footerTools.Controls.Add(pauseMove); footerTools.Controls.Add(pauseAll);
            footerTools.Controls.Add(pauseAllHelp); footer.Controls.Add(footerTools, 1, 0); root.Controls.Add(footer, 0, 4);
            Describe(undoMove, UndoHelp);
            Describe(pauseMove, "Pause window movement while keeping taskbar visibility choices.");
            Controls.Add(root); Ui.Theme(this); map.BackColor = Ui.Surface; windowSizing.BackColor = Ui.Surface;
            subtitle.ForeColor = Ui.Muted; profileBadge.ForeColor = Ui.Muted;
            appsPage.RefreshColors();
            SetShortcutColors();
            preferences.RefreshColors();
            SetDisplayColors(); saved.ForeColor = Ui.Muted;
            map.SelectionChanged += delegate { ReadSelected(); };
            nickname.Leave += delegate { SaveAlias(); };
            nickname.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { SaveAlias(); e.SuppressKeyPress = true; } };
            moveWindows.CheckedChanged += delegate { if (!reading) Change(s => s.MoveWindowsToClickedTaskbar = moveWindows.Checked, "Window movement"); };
            windowSizing.SelectedIndexChanged += delegate { if (!reading) Change(s => s.ScaleWindowSizeToMonitor = windowSizing.SelectedIndex == 1, "Window sizing"); };
            focusIndicator.CheckedChanged += delegate {
                if (!reading)
                    Change(s => s.FocusIndicatorStyle = focusIndicator.Checked ? (int)FocusIndicatorMode.InsetEdge : (int)FocusIndicatorMode.Off, "Focus frame");
            };
            focusIndicatorFinish.SelectedIndexChanged += delegate {
                if (!reading && focusIndicatorFinish.Enabled && focusIndicatorFinish.SelectedIndex >= 0)
                    Change(s => s.FocusIndicatorFinish = (int)FocusAppearance.NormalizeFinish(focusIndicatorFinish.SelectedIndex), "Frame style");
            };
            focusIndicatorLighting.SelectedIndexChanged += delegate {
                if (!reading && focusIndicatorLighting.Enabled && focusIndicatorLighting.SelectedIndex >= 0)
                    Change(s => {
                        s.FocusIndicatorLighting = (int)FocusAppearance.LightingAt(focusIndicatorLighting.SelectedIndex);
                        s.FocusIndicatorGlow = s.FocusIndicatorLighting == (int)FocusLightingMode.SubtleGlow;
                    }, "Frame lighting");
            };
            appearancePage.AccentChanged += delegate(string color) {
                if (!reading) Change(s => {
                    s.AccentPreset = color;
                    if (color[0] == '#') s.LastCustomAccent = color;
                }, "Accent color");
            };
            preferences.ActivationWidth.Committed += delegate {
                if (!reading) Change(s => s.WindowShelfActivationWidth = (int)shelfActivationWidth.Value, "Ghost Bar activation width");
                QueueActivationPreviewUpdate();
            };
            preferences.ActivationHeight.Committed += delegate {
                if (!reading) Change(s => s.WindowShelfActivationHeight = (int)shelfActivationHeight.Value, "Ghost Bar activation height");
                QueueActivationPreviewUpdate();
            };
            preferences.HoverDelay.Committed += delegate {
                if (!reading) Change(s => s.WindowShelfHoverDelayMs = (int)shelfHoverDelay.Value, "Ghost Bar hover delay");
            };
            preferences.Reset.Click += delegate {
                if (reading || (shelfActivationWidth.Value == WindowShelfPolicy.DefaultActivationWidth &&
                    shelfActivationHeight.Value == WindowShelfPolicy.DefaultActivationHeight &&
                    shelfHoverDelay.Value == WindowShelfPolicy.DefaultHoverDelayMs)) return;
                Change(s => {
                    s.WindowShelfActivationWidth = WindowShelfPolicy.DefaultActivationWidth;
                    s.WindowShelfActivationHeight = WindowShelfPolicy.DefaultActivationHeight;
                    s.WindowShelfHoverDelayMs = WindowShelfPolicy.DefaultHoverDelayMs;
                }, "Ghost Bar sensitivity");
            };
            shelfActivationWidth.Enter += delegate { QueueActivationPreviewUpdate(); };
            shelfActivationWidth.Leave += delegate { QueueActivationPreviewUpdate(); };
            shelfActivationHeight.Enter += delegate { QueueActivationPreviewUpdate(); };
            shelfActivationHeight.Leave += delegate { QueueActivationPreviewUpdate(); };
            shelfActivationWidth.VisibleChanged += delegate { UpdateActivationPreview(); };
            shelfActivationHeight.VisibleChanged += delegate { UpdateActivationPreview(); };
            Action syncApps = delegate {
                appsPage.SetActive(Visible && WindowState != FormWindowState.Minimized && tabs.SelectedTab == apps);
            };
            tabs.SelectedIndexChanged += delegate {
                syncApps();
                preferences.SuspendPreview();
                controller.PreviewShelfActivation(false); QueueActivationPreviewUpdate();
            };
            Resize += delegate {
                syncApps();
                if (WindowState == FormWindowState.Minimized) preferences.SuspendPreview();
            };
            VisibleChanged += delegate {
                syncApps();
                UpdateActivationPreview();
                if (!Visible && updateForm != null && !updateForm.IsDisposed) updateForm.Close();
            };
            Deactivate += delegate { active = false; controller.PreviewShelfActivation(false); };
            startup.CheckedChanged += delegate { if (!reading) Run(delegate { controller.ChangeStartup(startup.Checked); saved.Text = "Saved"; }); };
            startMinimized.CheckedChanged += delegate { if (!reading) Change(s => s.StartMinimizedToTray = startMinimized.Checked, "Start minimized to tray"); };
            Activated += delegate { active = true; ReadStartup(); UpdateStatus(); UpdateActivationPreview(); };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (e.CloseReason == CloseReason.UserClosing) { SaveAlias(); e.Cancel = true; Hide(); }
            };
            Populate();
        }
        void ShowUpdates()
        {
            Run(delegate {
                if (updateForm != null && !updateForm.IsDisposed) {
                    if (updateForm.WindowState == FormWindowState.Minimized) updateForm.WindowState = FormWindowState.Normal;
                    updateForm.Activate(); return;
                }
                var form = new AppUpdateForm(controller);
                updateForm = form;
                form.FormClosed += delegate { if (Object.ReferenceEquals(updateForm, form)) updateForm = null; };
                try { form.Show(this); }
                catch { form.Dispose(); if (Object.ReferenceEquals(updateForm, form)) updateForm = null; throw; }
            });
        }
        static TableLayoutPanel Table(int columns)
        {
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = columns, Margin = Padding.Empty };
            for (int index = 0; index < columns; index++) table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
            return table;
        }
        internal static TableLayoutPanel WindowSizingRow(ComboBox selector, Control info)
        {
            selector.AccessibleName = "Window sizing";
            return BoundedFieldRow("Window sizing", info, selector, 144, 320);
        }
        internal static SensitivityRow GhostBarSensitivityRow(NumericUpDown input, Control info, bool width)
        {
            input.Minimum = width ? WindowShelfPolicy.MinActivationWidth : WindowShelfPolicy.MinHoverDelayMs;
            input.Maximum = width ? WindowShelfPolicy.MaxActivationWidth : WindowShelfPolicy.MaxHoverDelayMs;
            input.Increment = width ? 40 : 50;
            input.Value = width ? WindowShelfPolicy.DefaultActivationWidth : WindowShelfPolicy.DefaultHoverDelayMs;
            input.BorderStyle = BorderStyle.None; input.DecimalPlaces = 0; input.ThousandsSeparator = false;
            input.AccessibleName = width ? "Ghost Bar activation width" : "Ghost Bar hover delay";
            return new SensitivityRow(width ? "Activation width" : "Hover delay", width ? "px" : "ms", info, input);
        }
        internal static SensitivityRow GhostBarActivationHeightRow(NumericUpDown input, Control info)
        {
            input.Minimum = WindowShelfPolicy.MinActivationHeight; input.Maximum = WindowShelfPolicy.MaxActivationHeight;
            input.Increment = 1; input.Value = WindowShelfPolicy.DefaultActivationHeight;
            input.BorderStyle = BorderStyle.None; input.DecimalPlaces = 0; input.ThousandsSeparator = false;
            input.AccessibleName = "Ghost Bar activation height";
            return new SensitivityRow("Activation height", "px", info, input);
        }
        internal static TableLayoutPanel BoundedFieldRow(string label, Control info, Control input, int labelWidth, int maxWidth)
        {
            var row = Table(2);
            row.ColumnStyles.Clear();
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, labelWidth));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.Controls.Add(InlineHelpLabel(label, info), 0, 0);
            var frame = new FieldFrame(input) { Margin = new Padding(0, 4, 0, 0) };
            row.Controls.Add(frame, 1, 0);
            row.Layout += delegate {
                int available = Math.Max(1, row.GetColumnWidths()[1] - frame.Margin.Horizontal);
                int width = BoundedFieldWidth(available, maxWidth, row.DeviceDpi);
                if (frame.Width != width) frame.Width = width;
            };
            return row;
        }
        internal static int BoundedFieldWidth(int available, int maxWidth, int dpi)
        {
            return Math.Max(1, Math.Min(available, (int)Math.Ceiling(maxWidth * dpi / 96f)));
        }
        internal static Size TabItemSize(int dpi)
        {
            return new Size((int)Math.Ceiling(120 * dpi / 96f), (int)Math.Ceiling(40 * dpi / 96f));
        }
        static FlowLayoutPanel InlineHelpLabel(string label, Control info)
        {
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            row.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 10, 2, 0) });
            row.Controls.Add(info);
            return row;
        }
        void Describe(Control control, string description, string tooltip = null)
        {
            tooltip = tooltip ?? description ?? "";
            if (tips.GetToolTip(control) != tooltip) tips.SetToolTip(control, tooltip);
            if (control.AccessibleDescription != description) control.AccessibleDescription = description;
        }
        Label CreateInfoMarker(string name, string description)
        {
            return CreateInfoMarker(name, description, tips);
        }
        internal static Label CreateInfoMarker(string name, string description, ToolTip hoverTips)
        {
            var marker = new Label {
                AutoSize = false, Size = new Size(24, 24), Margin = new Padding(2, 8, 0, 0),
                Padding = Padding.Empty, Image = Ui.LoadToolbarIcon("info", 14),
                ImageAlign = ContentAlignment.MiddleCenter, BackColor = Ui.Background,
                TabStop = false, AccessibleRole = AccessibleRole.Graphic,
                AccessibleName = name + " information", AccessibleDescription = description
            };
            marker.Disposed += delegate { if (marker.Image != null) marker.Image.Dispose(); };
            hoverTips.SetToolTip(marker, description);
            return marker;
        }
        internal static void ConfigureHelp(ToolTip help)
        {
            help.OwnerDraw = true;
            help.Popup += delegate(object sender, PopupEventArgs e) {
                Control control = e.AssociatedControl;
                if (control == null) return;
                e.ToolTipSize = MeasureHelp(help.GetToolTip(control), control.Font, control.DeviceDpi, Screen.GetWorkingArea(control).Size);
            };
            help.Draw += delegate(object sender, DrawToolTipEventArgs e) {
                Control control = e.AssociatedControl;
                int dpi = control == null ? 96 : control.DeviceDpi;
                int padding = HelpPadding(dpi);
                using (var fill = new SolidBrush(Ui.Surface)) e.Graphics.FillRectangle(fill, e.Bounds);
                using (var border = new Pen(Ui.Line)) e.Graphics.DrawRectangle(border, e.Bounds.Left, e.Bounds.Top, e.Bounds.Width - 1, e.Bounds.Height - 1);
                Rectangle textBounds = Rectangle.Inflate(e.Bounds, -padding, -padding);
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, control == null ? Control.DefaultFont : control.Font, textBounds, Ui.Text,
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            };
        }
        static int HelpPadding(int dpi) { return (int)Math.Ceiling(10 * dpi / 96f); }
        internal static Size MeasureHelp(string text, Font font, int dpi, Size workArea)
        {
            int padding = HelpPadding(dpi);
            int maxWidth = Math.Max(1, Math.Min((int)Math.Ceiling(360 * dpi / 96f), workArea.Width - 24 - padding * 2));
            int lineWidth = TextRenderer.MeasureText(text, font, new Size(Int32.MaxValue, Int32.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
            int width = Math.Min(maxWidth, lineWidth);
            Size content = TextRenderer.MeasureText(text, font, new Size(width, Int32.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            return new Size(Math.Min(workArea.Width, width + padding * 2),
                Math.Min(workArea.Height, content.Height + padding * 2));
        }
        void Run(Action action)
        {
            try { action(); Populate(); }
            catch (Exception exception) { saved.Text = "Change could not be completed"; MessageBox.Show(this, exception.Message, "Taskbar Select", MessageBoxButtons.OK, MessageBoxIcon.Warning); Populate(); }
        }
        void Change(Action<Settings> action, string label)
        {
            Run(delegate { var next = controller.Settings.Copy(); action(next); controller.Change(next, label); saved.Text = "Saved"; });
        }
        void SaveAlias()
        {
            if (reading || map.Selected == null || !nickname.Enabled) return;
            string id = map.Selected.Identity, value = nickname.Text.Trim(), previous;
            controller.Settings.MonitorAliases.TryGetValue(id, out previous);
            if ((previous ?? "") == value) return;
            Change(s => { if (value.Length == 0) s.MonitorAliases.Remove(id); else s.MonitorAliases[id] = value; }, "Monitor nickname");
        }
        void Populate()
        {
            reading = true; preferences.SuspendPreview(); map.Render(controller.Displays, controller.Settings);
            moveWindows.Checked = controller.Settings.MoveWindowsToClickedTaskbar; moveWindows.Enabled = controller.Mover.Available;
            windowSizing.SelectedIndex = controller.Settings.ScaleWindowSizeToMonitor ? 1 : 0;
            focusIndicator.Checked = FocusAppearance.FrameStyle(controller.Settings.FocusIndicatorStyle) != FocusIndicatorMode.Off;
            focusIndicatorFinish.SelectedIndex = (int)FocusAppearance.NormalizeFinish(controller.Settings.FocusIndicatorFinish);
            focusIndicatorFinish.Enabled = focusIndicator.Checked;
            focusIndicatorLighting.SelectedIndex = FocusAppearance.LightingIndex(
                FocusAppearance.ResolveLighting(controller.Settings.FocusIndicatorLighting, controller.Settings.FocusIndicatorGlow));
            focusIndicatorLighting.Enabled = focusIndicator.Checked;
            appearancePage.SelectAccent(controller.Settings.AccentPreset, controller.Settings.LastCustomAccent);
            shelfActivationWidth.Value = controller.Settings.WindowShelfActivationWidth;
            shelfActivationHeight.Value = controller.Settings.WindowShelfActivationHeight;
            shelfHoverDelay.Value = controller.Settings.WindowShelfHoverDelayMs;
            startMinimized.Checked = controller.Settings.StartMinimizedToTray;
            ReadStartup();
            appsPage.SetRules(controller.Settings.ExcludedApps);
            revision = controller.Revision; reading = false; ReadSelected(); UpdateStatus();
        }
        internal void UpdateStatus()
        {
            if (controller.ExitRecoveryPending && setup != null) CloseSetup();
            RefreshAccentIcon();
            UpdateAdministratorStatus();
            if (updateForm != null) updateForm.RefreshAdministratorStatus();
            // Hook registration can finish after the initial form population.
            // Refresh availability without repopulating controls or moving focus.
            moveWindows.Enabled = controller.Mover.Available;
            if (renderedAccent != Ui.Accent) {
                renderedAccent = Ui.Accent; preferences.RefreshColors(); map.RefreshAppearance(); Invalidate(true);
            }
            if (revision != controller.Revision && !nickname.Focused) { Populate(); return; }
            map.RefreshStatus();
            UpdateDisplayStatus();
            UpdateShortcuts();
            Describe(undoMove, UndoHelp + (controller.UndoShortcut.Current == Keys.None ? "" : " (" + GlobalShortcut.Format(controller.UndoShortcut.Current) + ")"));
            bool exitPending = controller.ExitRecoveryPending;
            bool recovery = controller.LayoutRecoveryPending;
            refreshDisplays.Enabled = !exitPending;
            undoMove.Enabled = !exitPending && !recovery && controller.Mover.CanUndo;
            pauseMove.Enabled = (controller.Settings.HasWindowMovement || controller.OwnedSnapPrototypeEnabled) && controller.EffectiveEnabled;
            windowSizing.Enabled = controller.Enabled && controller.Settings.HasWindowMovement;
            pauseMove.Text = controller.MovementPaused ? "Resume moves" : "Pause moves";
            Ui.SetIcon(pauseMove, controller.MovementPaused ? "play" : "pause");
            Describe(pauseMove, controller.MovementPaused ? "Resume taskbar-click movement, monitor shortcuts and enabled Ghost Bars." :
                "Stop moving app windows while keeping your taskbar visibility choices.");
            pauseAll.Text = exitPending ? "Retry exit" : controller.Enabled ? "Pause all" : recovery ? "Retry restore" : "Resume";
            Describe(pauseAll, exitPending ? controller.ExitRecoveryMessage :
                controller.Enabled ? "Show all taskbars temporarily. Your saved choices are kept." :
                recovery ? "Retry restoring the taskbars and window layout while staying paused." :
                "Reapply your saved taskbar visibility choices.");
            Describe(pauseAllHelp, tips.GetToolTip(pauseAll));
            bool missing = SecondaryTaskbarsMissing(controller.Displays, controller.Bars);
            bool disconnected = controller.Areas.WaitingForDisplay(controller.Displays);
            var attention = controller.Displays.FirstOrDefault(d => controller.DisplayStatus(d).NeedsAttention);
            int number = MonitorShortcutPolicy.DisplayNumber(attention);
            string check = number > 0 ? "Check Display " + number : "Check Displays";
            status.Text = exitPending ? "Paused | Exit incomplete" : recovery ? "Recovery pending" :
                (attention != null || controller.TaskbarRecoveryError != null ? (controller.Enabled ? check : "Paused | " + check) :
                    TaskbarStatus(controller.Enabled, controller.Bars, controller.Displays, controller.Settings)) +
                (controller.MovementPaused && controller.Enabled ? " | Moves paused" : "");
            Describe(status, controller.TaskbarRecoveryError ?? (attention == null ? status.Text : controller.DisplayStatus(attention).Description));
            preferences.Error.Text = controller.TaskbarRecoveryError ?? controller.FocusIndicatorError ??
                (controller.Administrator != null && !String.IsNullOrEmpty(controller.Administrator.LastError) ? controller.Administrator.LastError : null) ?? controller.Mover.LastStatus;
            setupMessage.Text = exitPending ? controller.ExitRecoveryReason :
                disconnected ? "To recover the work area, reconnect the display and select Refresh." :
                recovery ? "Waiting for Windows. Select Refresh in Displays to retry recovery." :
                "A secondary taskbar is missing.";
            taskbarSettings.Visible = missing && !exitPending && !recovery && !disconnected;
            bool showNotice = exitPending || disconnected || recovery || missing;
            setupRow.Visible = showNotice;
            int setupHeight = showNotice ? SetupRowHeight(setupRow, DeviceDpi) : 0;
            if (setupRowStyle.Height != setupHeight) setupRowStyle.Height = setupHeight;
        }
        void UpdateAdministratorStatus()
        {
            var permissions = controller.AdministratorPermissions;
            if (permissions == null) PresentAdministratorSupport(false, false, "Off", AdministratorHelp);
            else PresentAdministratorSupport(permissions.Checked, permissions.Busy, permissions.Status, permissions.Detail);
        }
        // Render the coordinator's snapshot without inferring permission state
        // from a preference or triggering a new request during synchronization.
        internal void PresentAdministratorSupport(bool selected, bool busy, string supportStatus, string detail)
        {
            administratorReading = true;
            try {
                administratorSupport.Checked = selected;
                administratorSupport.Busy = busy;
                administratorSupport.Enabled = controller.DesktopRuntime && controller.AdministratorPermissions != null;
            } finally { administratorReading = false; }
            string statusText = String.IsNullOrEmpty(supportStatus) ? "Off" : supportStatus;
            bool ordinary = !busy && statusText == (selected ? "On" : "Off") &&
                (detail == AdministratorHelp || detail == AdministratorPermissionSwitch.Explanation);
            preferences.ShowAdministratorState(statusText, detail ?? "", ordinary);
            Describe(preferences.Status, preferences.Status.Text);
            Describe(preferences.Detail, preferences.Detail.Text);
        }
        void UpdateActivationPreview()
        {
            controller.PreviewShelfActivation(ActivationPreviewRequested(active, Visible, ContainsFocus,
                shelfActivationWidth.Visible, shelfActivationWidth.ContainsFocus, shelfActivationHeight.Visible, shelfActivationHeight.ContainsFocus));
            if (controller.ActivationPreviewError != null) saved.Text = controller.ActivationPreviewError;
        }
        internal static bool ActivationPreviewRequested(bool active, bool visible, bool formContainsFocus,
            bool widthVisible, bool widthContainsFocus, bool heightVisible, bool heightContainsFocus)
        {
            return active && visible && formContainsFocus &&
                ((widthVisible && widthContainsFocus) || (heightVisible && heightContainsFocus));
        }
        void QueueActivationPreviewUpdate()
        {
            if (IsDisposed || Disposing || activationPreviewUpdatePending) return;
            if (!IsHandleCreated) { UpdateActivationPreview(); return; }
            // Enter/Leave can precede the child editor/spinner focus transition.
            // Read both ContainsFocus values once the transition has completed.
            activationPreviewUpdatePending = true;
            try {
                BeginInvoke((MethodInvoker)delegate {
                    activationPreviewUpdatePending = false;
                    if (!IsDisposed && !Disposing) UpdateActivationPreview();
                });
            } catch (InvalidOperationException) {
                activationPreviewUpdatePending = false; controller.PreviewShelfActivation(false);
            }
        }

        internal static int SetupRowHeight(Control row, int dpi)
        {
            return Math.Max(row.GetPreferredSize(Size.Empty).Height, (int)Math.Ceiling(40 * dpi / 96f));
        }

        internal static string TaskbarStatus(bool enabled, List<Bar> bars, List<Display> displays, Settings settings)
        {
            if (!enabled) return "Paused";
            int hidden = bars.Count(bar => !bar.Primary && !bar.Visible && bar.Managed);
            bool applying = bars.Any(bar => Policy.Hide(bar, displays, settings) && (bar.Visible || !bar.Managed));
            if (applying) return hidden == 0 ? "Applying taskbar choices" : hidden + " hidden | Applying";
            return hidden + (hidden == 1 ? " taskbar hidden" : " taskbars hidden");
        }

        internal static bool SecondaryTaskbarsMissing(List<Display> displays, List<Bar> bars)
        {
            return displays.Any(display => !display.Primary && !bars.Any(bar => !bar.Primary && bar.Device == display.Device));
        }

        void ReadStartup()
        {
            bool previous = reading; reading = true;
            if (AppProfile.IsTest) { startup.Checked = false; startup.Enabled = false; startup.Text = "Startup disabled in local test"; reading = previous; return; }
            try {
                var state = Startup.ReadState();
                startup.Checked = state.Enabled; startup.Enabled = state.CanChange;
                startup.Text = state.WindowsBlocked ? "Start with Windows (blocked by Windows)" : "Start with Windows";
            } catch (System.Security.SecurityException) { startup.Enabled = false; startup.Text = "Startup status unavailable"; }
            catch (UnauthorizedAccessException) { startup.Enabled = false; startup.Text = "Startup status unavailable"; }
            finally { reading = previous; }
        }
        void RefreshAccentIcon()
        {
            if (controller == null || controller.Settings == null || Disposing || IsDisposed) return;
            string preset = FocusAppearance.NormalizeAccent(controller.Settings.AccentPreset);
            Color accent = Branding.AccentIconColor(preset);
            if (windowIcon != null && windowIconPreset == preset && windowIconAccent == accent) return;
            Icon next = Branding.LoadAccentIcon(32, preset);
            try { Icon = next; }
            catch { next.Dispose(); throw; }
            Icon previous = windowIcon;
            windowIcon = next; windowIconPreset = preset; windowIconAccent = accent;
            if (previous != null) previous.Dispose();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                if (updateForm != null) { updateForm.Dispose(); updateForm = null; }
                controller.PreviewShelfActivation(false); tips.Dispose();
                if (windowIcon != null) { Icon = null; windowIcon.Dispose(); windowIcon = null; }
            }
            base.Dispose(disposing);
        }
    }
}
