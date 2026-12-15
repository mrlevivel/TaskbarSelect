// Print only owned controls from a checked local Beta 23 executable. Requires a
// disposable Windows desktop with no shell bars. Do not run on an active desktop.
// Compile together with the candidate AssemblyInfo.cs. See docs/images/README.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

internal static class RenderDocs
{
    const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static Assembly app;
    static string output;
    static Type Model(string name) { return app.GetType("TaskbarSelect." + name, true); }
    static object New(string type, params object[] args)
    { return Activator.CreateInstance(Model(type), Instance, null, args, null); }
    static object Field(object entity, string name)
    { return entity.GetType().GetField(name, Instance).GetValue(entity); }
    static void Put(object entity, string name, object value)
    { entity.GetType().GetField(name, Instance).SetValue(entity, value); }
    static object Get(object entity, string name)
    { return entity.GetType().GetProperty(name, Instance).GetValue(entity, null); }
    static void Set(object entity, string name, object value)
    { entity.GetType().GetProperty(name, Instance).SetValue(entity, value, null); }
    static void Require(bool ok, string message)
    { if (!ok) throw new InvalidOperationException(message); }
    static void Pump(int delay)
    {
        var watch = Stopwatch.StartNew();
        do { Application.DoEvents(); Thread.Sleep(5); } while (watch.ElapsedMilliseconds < delay);
    }

    [STAThread]
    public static int Main(string[] args)
    {
        try {
            Require(args.Length == 3, "Expected the candidate, its SHA-256 and an empty output directory.");
            string source = Path.GetFullPath(args[0]);
            using (var hash = SHA256.Create())
            using (var file = File.OpenRead(source))
                Require(BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "").Equals(args[1], StringComparison.OrdinalIgnoreCase),
                    "Source executable checksum mismatch.");
            output = Path.GetFullPath(args[2]);
            Directory.CreateDirectory(output);
            Require(!Directory.EnumerateFileSystemEntries(output).Any(), "Use an empty output directory.");
            app = Assembly.LoadFrom(source);
            var version = app.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false)
                .Cast<AssemblyInformationalVersionAttribute>().Single().InformationalVersion;
            Require(version == "1.0.0-beta.23" && Application.ProductVersion == version, "Use matching Beta 23 assemblies.");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var profile = Path.Combine(output, "unused-profile");
            Model("AppProfile").GetMethod("Initialize", Static).Invoke(null, new object[] { new[] { "--test-profile", profile } });
            NoShell();
            var keys = Activator.CreateInstance(Model("KeyboardShortcutsTests+Registrar"), true);
            var state = New("Controller", false, keys);
            try {
                Require(!(bool)Field(state, "DesktopRuntime"), "Expected a hook-free controller.");
                DisplayFixture(state);
                var labels = (IDictionary)Get(Field(state, "Settings"), "MonitorAliases");
                labels.Remove("sample-1");
                Setup(state);
                labels["sample-1"] = "Studio";
                using (var form = (Form)New("SettingsForm", state)) Capture(form);
                Shortcut(state);
            } finally {
                // Controller.Dispose would request global taskbar restoration.
                Model("AppPolishTests").GetMethod("Release", Static).Invoke(null, new[] { state });
            }
            Require(Directory.GetFiles(output, "*.png").Length == 7, "Missing a documentation image.");
            Require(!Directory.Exists(profile) && Application.OpenForms.Count == 0 &&
                ((IDictionary)Field(keys, "Active")).Count == 0, "Unexpected profile write, open form or remaining binding.");
            NoShell();
            Console.WriteLine("Verified " + version + " / " + args[1] + ". No open forms, profile writes or simulated registrations.");
            return 0;
        } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    static void NoShell()
    {
        Require(((IList)Model("Native").GetMethod("Bars", Static).Invoke(null, null)).Count == 0,
            "This fixture requires its own desktop without the Windows taskbar.");
    }

    static void DisplayFixture(object state)
    {
        Put(state, "RefreshDisplayIdentity", false);
        Put(state, "nextDiscovery", DateTime.MaxValue);
        var settings = Model("Settings").GetMethod("CreateFresh", Static).Invoke(null, null);
        Set(settings, "MoveWindowsToClickedTaskbar", true);
        Set(settings, "ScaleWindowSizeToMonitor", true);
        Set(settings, "KeyboardShortcutsEnabled", true);
        Set(settings, "AccentPreset", "Forest Green");
        Set(settings, "FocusIndicatorLighting", 6);
        Set(settings, "StartMinimizedToTray", true);
        Put(state, "Settings", settings);
        Set(state, "Enabled", true);
        Model("Ui").GetMethod("ApplyAccent", Static).Invoke(null, new[] { Get(settings, "AccentPreset") });
        var full = Field(Field(state, "Areas"), "fullWorkAreas");
        var geometry = new[] { new[] { 0, 0, 2560, 1440 }, new[] { 2560, 360, 1920, 1080 },
            new[] { -1080, -240, 1080, 1920 }, new[] { 320, -1080, 1920, 1080 } };
        string[] labels = { "Main", "Studio", "Portrait", "Reference" };
        string[] models = { "Desk monitor", "24-inch monitor", "Vertical monitor", "Upper monitor" };
        for (int i = 0; i < geometry.Length; i++) {
            string id = "sample-" + i, device = @"\\.\DISPLAY" + (i + 1);
            bool hidden = i == 1 || i == 3;
            var display = New("Display");
            Set(display, "Device", device); Set(display, "Identity", id);
            Set(display, "Primary", i == 0); Set(display, "Name", models[i]);
            ((IDictionary)Get(settings, "MonitorAliases"))[id] = labels[i];
            int j = 0;
            foreach (string field in new[] { "X", "Y", "Width", "Height" }) Set(display, field, geometry[i][j++]);
            Set(display, "WorkHeight", geometry[i][3] - (hidden ? 0 : 48));
            ((IList)Field(state, "Displays")).Add(display);
            var bar = New("Bar");
            Set(bar, "Device", device); Set(bar, "Primary", i == 0);
            Set(bar, "Visible", !hidden); Set(bar, "Managed", hidden);
            ((IList)Field(state, "Bars")).Add(bar);
            if (hidden) {
                ((IList)Get(settings, "HiddenIdentities")).Add(id);
                full.GetType().GetMethod("Add").Invoke(full, new[] { bar });
            }
            if (i == 1) ((IList)Get(settings, "WindowShelfIdentities")).Add(id);
        }
        state.GetType().GetMethod("InitializeShortcut", Instance).Invoke(state, null);
    }

    static void Setup(object state)
    {
        using (var host = new Form { ClientSize = new Size(820, 680), Font = new Font("Segoe UI", 10), ShowInTaskbar = false })
        using (var wizard = (Control)New("SetupWizard", Field(state, "Settings"), Field(state, "Displays"),
            Field(state, "Bars"), true, "Start with Windows", false, false)) {
            host.Controls.Add(wizard);
            host.Show();
            wizard.GetType().GetMethod("Start", Instance).Invoke(wizard, null);
            wizard.GetType().GetMethod("Go", Instance).Invoke(wizard, new object[] { 1 });
            Pump(1300);
            Shoot(wizard, "quick-setup", new Rectangle(66, 56, 688, 550));
        }
    }

    static void Shortcut(object state)
    {
        var keys = Keys.Control | Keys.Shift | Keys.D2;
        using (var dialog = (Form)New("ShortcutDialog", "Move to Display 2", keys, new Action<Keys>(delegate { }), keys)) {
            var displays = (IList)Field(state, "Displays");
            dialog.GetType().GetMethod("DescribeAction", Instance).Invoke(dialog, new object[] {
                "Move to Display 2", "Move the active window to Studio.", null, new Func<Keys, string>(delegate { return null; }),
                displays, displays[1] });
            dialog.Show();
            Pump(180);
            dialog.GetType().GetMethod("Listen", Instance).Invoke(dialog, new object[] { true });
            Pump(80);
            dialog.GetType().GetMethod("AcceptKeys", Instance).Invoke(dialog, new object[] { Keys.J });
            Pump(100);
            Shoot(dialog, "edit-shortcut", dialog.ClientRectangle);
        }
    }

    static void Capture(Form form)
    {
        var apps = Field(form, "appsPage");
        var tabs = Descendants(form).OfType<TabControl>().Single();
        var installed = Catalog("GhostApp", false);
        Supply(apps, "ReadRunning", Catalog("RunningApp", true));
        Supply(apps, "ReadInstalled", installed);
        form.ShowInTaskbar = false;
        form.Show();
        Pump(360);
        Require(form.DeviceDpi == 96 && tabs.Width == 874 && tabs.Height == 690, "Use 100% display scaling.");
        foreach (TabPage page in tabs.TabPages) {
            tabs.SelectedTab = page;
            Pump(290);
            switch (page.Text) {
                case "Displays":
                    Shoot(tabs, "displays", new Rectangle(0, 0, 874, 615));
                    break;
                case "Apps":
                    Wait(apps);
                    ((TextBox)Field(Field(apps, "Search"), "Input")).Text = "Paint";
                    Wait(apps);
                    var rules = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(Model("AppRule")));
                    var rule = New("AppRule");
                    Set(rule, "Key", Field(installed[installed.Count - 1], "AppKey"));
                    Set(rule, "Name", "Paint");
                    rules.Add(rule);
                    apps.GetType().GetMethod("SetRules", Instance).Invoke(apps, new object[] { rules });
                    Pump(140);
                    Shoot(tabs, "apps", new Rectangle(0, 0, 874, 307));
                    break;
                case "Shortcuts":
                    Shoot(tabs, "shortcuts", new Rectangle(0, 0, 874, 625));
                    break;
                case "Appearance":
                    var pane = Field(form, "appearancePage");
                    var button = Field(Field(pane, "AccentChoices"), "CustomButton");
                    button.GetType().GetMethod("OnClick", Instance).Invoke(button, new object[] { EventArgs.Empty });
                    Pump(180);
                    ((TextBox)Field(Get(pane, "Editor"), "Hex")).Text = "#49C5FF";
                    Pump(360);
                    Shoot(tabs, "appearance", new Rectangle(0, 0, 874, 576));
                    break;
                case "Settings":
                    Shoot(tabs, "settings", new Rectangle(8, 225, 858, 274));
                    break;
            }
        }
        form.Hide();
    }

    static IList Catalog(string model, bool running)
    {
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(Model(model)));
        string[] names = { "File Explorer", "Notepad", "Calculator", "Task Manager", "Windows PowerShell", "Paint" };
        string[] files = { "explorer.exe", "System32\\notepad.exe", "System32\\calc.exe", "System32\\taskmgr.exe",
            "System32\\WindowsPowerShell\\v1.0\\powershell.exe", "System32\\mspaint.exe" };
        for (int i = 0; i < names.Length - (running ? 1 : 0); i++) {
            object appEntry = New(model);
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), files[i]);
            Put(appEntry, "Name", names[i]);
            Put(appEntry, running ? "Key" : "AppKey", "exe:" + path.ToUpperInvariant());
            Put(appEntry, running ? "Path" : "TargetPath", path);
            if (!running) {
                Put(appEntry, "Id", "shortcut:" + path);
                Put(appEntry, "CatalogShortcut", true);
            }
            list.Add(appEntry);
        }
        return list;
    }

    static void Supply(object page, string field, IList list)
    {
        var type = page.GetType().GetField(field, Instance).FieldType;
        var source = typeof(IEnumerable<>).MakeGenericType(list.GetType().GetGenericArguments()[0]);
        var copy = Expression.New(list.GetType().GetConstructor(new[] { source }), Expression.Constant(list));
        Put(page, field, Expression.Lambda(type, copy, Expression.Parameter(typeof(Func<bool>))).Compile());
    }

    static void Wait(object page)
    {
        var timer = Stopwatch.StartNew();
        do {
            Pump(90);
            Require(timer.ElapsedMilliseconds < 15000, "App list timeout.");
        } while ((bool)Get(page, "Reading"));
    }

    static void Shoot(Control view, string slug, Rectangle crop)
    {
        view.PerformLayout();
        using (var bitmap = new Bitmap(view.ClientSize.Width, view.ClientSize.Height)) {
            if (view is Form) {
                var form = (Form)view;
                using (var framed = new Bitmap(form.Width, form.Height)) {
                    form.DrawToBitmap(framed, new Rectangle(Point.Empty, framed.Size));
                    using (var g = Graphics.FromImage(bitmap)) {
                        var origin = form.PointToScreen(Point.Empty);
                        g.DrawImageUnscaled(framed, form.Left - origin.X, form.Top - origin.Y);
                    }
                }
            } else view.DrawToBitmap(bitmap, view.ClientRectangle);
            // The parent WM_PRINT walk sometimes omits native combo-box values.
            using (var graphics = Graphics.FromImage(bitmap))
                foreach (var combo in Descendants(view).OfType<ComboBox>().Where(c => c.Visible)) {
                    var paint = combo.GetType().GetMethod("PaintClosed", Instance);
                    if (paint == null || combo.Width < 1 || combo.Height < 1) continue;
                    using (var printed = new Bitmap(combo.Width, combo.Height)) {
                        using (var field = Graphics.FromImage(printed)) paint.Invoke(combo, new object[] { field });
                        graphics.DrawImageUnscaled(printed, BoundsIn(combo, view).Location);
                    }
                }
            Require(view.ClientRectangle.Contains(crop), "Preview is outside the control.");
            using (var preview = bitmap.Clone(crop, PixelFormat.Format24bppRgb))
                preview.Save(Path.Combine(output, slug + ".png"), ImageFormat.Png);
            Console.WriteLine(slug + " " + crop.Width + " x " + crop.Height);
        }
    }
    static Rectangle BoundsIn(Control control, Control ancestor)
    {
        Rectangle bounds = control.Bounds;
        for (Control parent = control.Parent; parent != ancestor; parent = parent.Parent) {
            if (parent == null) throw new InvalidOperationException("Owned render control is outside its panel.");
            bounds.Offset(parent.Location);
        }
        return bounds;
    }
    static IEnumerable<Control> Descendants(Control root)
    {
        yield return root;
        foreach (Control child in root.Controls)
            foreach (Control value in Descendants(child)) yield return value;
    }
}
