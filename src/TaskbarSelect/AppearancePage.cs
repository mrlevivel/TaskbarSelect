using System;
using System.Drawing;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed class AppearancePage : Panel
    {
        internal readonly ToggleSwitch FocusFrame = new ToggleSwitch("Off");
        internal readonly AppearanceChoiceGrid FinishChoices, LightingChoices, AccentChoices;
        internal readonly AppearancePreview CombinedPreview = new AppearancePreview();
        readonly SettingsCard frame = Card("Focus frame", 0), palette = Card("Accent color", 1);
        readonly Label title = new SettingsHeading("\uE9A6") { Text = "Focus frame" };
        readonly Label colorTitle = new SettingsHeading("\uE790") { Text = "Accent color" };
        readonly Label finishTitle = new SectionHeader("Frame style") { Dock = DockStyle.None };
        readonly Label lightingTitle = new SectionHeader("Lighting") { Dock = DockStyle.None };
        readonly Label caption = Ui.Label(""), hint = Ui.Label("Click a window to switch focus");
        readonly Label usage = Ui.Label("");
        readonly AccentPair pair = new AccentPair();
        internal CustomAccentEditor Editor { get; private set; }
        internal event Action<string> AccentChanged;
        string selected = "Original", lastCustom, previewPreset;
        int dpi = 96;
        bool ready, layingOut, reading;
        Control viewport;

        static SettingsCard Card(string name, int index)
        {
            return new SettingsCard { AccessibleName = name, TabIndex = index, Dock = DockStyle.None,
                Padding = Padding.Empty, Margin = Padding.Empty };
        }
        internal AppearancePage()
        {
            Dock = DockStyle.Top; AutoSize = false; TabStop = false;
            Margin = Padding.Empty; AccessibleRole = AccessibleRole.Grouping; AccessibleName = "Appearance";
            FocusFrame.SwitchOnRight = true; FocusFrame.Dock = DockStyle.None; FocusFrame.Margin = Padding.Empty;
            FocusFrame.AccessibleName = "Focus frame"; FocusFrame.AccessibleRole = AccessibleRole.CheckButton;
            FocusFrame.TabIndex = 0;
            FocusFrame.AccessibleDescription = "Show a frame around the active window. Turning it off keeps your style and lighting choices.";
            CombinedPreview.TabIndex = 1;
            pair.TabIndex = 2;
            pair.Changed += SynchronizePreview;
            FinishChoices = new AppearanceChoiceGrid(FocusAppearance.FinishLabels, new[] {
                "A muted two-pixel frame.", "A one-pixel line in your accent color." }, AppearanceChoiceKind.Finish);
            FinishChoices.AccessibleName = "Frame style"; FinishChoices.TabIndex = 3;
            LightingChoices = new AppearanceChoiceGrid(FocusAppearance.LightingLabels, new[] {
                "A plain frame.", "A gentle halo around the frame.", "A brighter frame with a steady glow.",
                "A broad highlight travels continuously around the edge.",
                "Two highlights meet and fade to a quiet line.", "Brighter corners with a thin line between them." }, AppearanceChoiceKind.Lighting);
            LightingChoices.AccessibleName = "Frame lighting"; LightingChoices.TabIndex = 4;
            string[] colors = FocusAppearance.Presets;
            AccentChoices = new AppearanceChoiceGrid(colors, Array.ConvertAll(colors, c =>
                FocusAppearance.AccentLabel(c) + " accent for Taskbar Select, Ghost Bar, search and the focus frame."), AppearanceChoiceKind.Accent);
            AccentChoices.AccessibleName = "Accent color"; AccentChoices.TabIndex = 0;
            foreach (Label label in new[] { caption, hint, usage }) {
                label.Dock = DockStyle.None; label.AutoEllipsis = false; label.TabStop = false;
            }
            caption.TextAlign = ContentAlignment.MiddleRight; caption.AccessibleName = "Selected appearance";
            hint.TextAlign = ContentAlignment.MiddleCenter;
            frame.Controls.AddRange(new Control[] { title, FocusFrame, CombinedPreview, pair, hint, finishTitle, FinishChoices, lightingTitle, LightingChoices });
            usage.TextAlign = ContentAlignment.MiddleLeft;
            palette.Controls.AddRange(new Control[] { colorTitle, caption, AccentChoices, usage });
            Controls.Add(frame); Controls.Add(palette);
            foreach (var item in AccentChoices.Cards) {
                item.MouseEnter += delegate {
                    if (Editor == null) PreviewPreset(item.PresetName);
                    else caption.Text = item.Text;
                };
                item.MouseLeave += delegate {
                    if (previewPreset == item.PresetName) PreviewPreset(null);
                    else UpdateCaption();
                };
                item.Click += delegate { if (Editor != null && item.Checked) EndEdit(false); };
            }
            FinishChoices.SelectedIndex = 0; LightingChoices.SelectedIndex = 0;
            FocusFrame.CheckedChanged += delegate { SynchronizePreview(); };
            FinishChoices.SelectedIndexChanged += delegate { SynchronizePreview(); };
            LightingChoices.SelectedIndexChanged += delegate { SynchronizePreview(); };
            AccentChoices.SelectedIndexChanged += delegate {
                if (!reading && AccentChoices.SelectedItem != null) Choose(AccentChoices.SelectedItem);
            };
            AccentChoices.CustomButton.Click += delegate {
                if (Editor != null) EndEdit(true);
                else BeginEdit();
            };
            AccentChoices.CustomButton.MouseEnter += delegate { caption.Text = "Custom color"; };
            AccentChoices.CustomButton.MouseLeave += delegate { UpdateCaption(); };
            ready = true;
            SynchronizePreview(); PerformLayout();
        }
        internal void SelectAccent(string preset, string remembered)
        {
            string color = FocusAppearance.NormalizeAccent(preset);
            bool changed = color != selected;
            selected = color;
            lastCustom = color[0] == '#' ? color : remembered;
            reading = true;
            try {
                AccentChoices.SelectedIndex = Array.IndexOf(AccentChoices.Items, color);
                AccentChoices.CustomButton.ShowSelection(color[0] == '#' ? color : null);
            } finally { reading = false; }
            if (changed && Editor != null) EndEdit(false);
            SynchronizePreview();
        }
        void Choose(string color)
        {
            if (Editor != null) EndEdit(color[0] == '#');
            if (color == selected) return;
            if (AccentChanged != null) AccentChanged(color);
            else SelectAccent(color, lastCustom);
        }
        void BeginEdit()
        {
            previewPreset = null;
            pair.ResetView();
            Editor = new CustomAccentEditor { TabIndex = 3 };
            Editor.PreviewChanged += SynchronizePreview;
            Editor.Applied += Choose;
            Editor.Canceled += delegate { EndEdit(true); };
            frame.Controls.Add(Editor);
            ShowStyles(false);
            Ui.Theme(Editor);
            PerformLayout();
            Editor.BeginEdit(lastCustom ?? AccentColors.Hex(FocusAppearance.Accent(selected, Ui.Dark).ToArgb()));
            var scroll = viewport as ScrollableControl;
            if (scroll != null) scroll.ScrollControlIntoView(Editor);
        }
        void ShowStyles(bool visible)
        {
            finishTitle.Visible = FinishChoices.Visible = lightingTitle.Visible = LightingChoices.Visible = visible;
        }
        void EndEdit(bool returnFocus)
        {
            var previous = Editor;
            Editor = null;
            if (returnFocus) AccentChoices.CustomButton.Focus();
            previous.Dispose();
            ShowStyles(true);
            PerformLayout();
            SynchronizePreview();
        }
        void UpdateCaption()
        {
            caption.Text = previewPreset != null && previewPreset != selected ?
                "Preview \u00b7 " + FocusAppearance.AccentLabel(previewPreset) :
                (Editor == null ? "" : "Saved \u00b7 ") + FocusAppearance.AccentLabel(selected);
        }
        internal void PreviewPreset(string name)
        {
            if (previewPreset == name || Editor != null || !ready) return;
            previewPreset = name;
            SynchronizePreview();
        }
        internal void SynchronizePreview()
        {
            bool enabled = FocusFrame.Checked;
            FocusFrame.Text = enabled ? "On" : "Off";
            var style = enabled ? FocusIndicatorMode.InsetEdge : FocusIndicatorMode.Off;
            var light = FocusAppearance.LightingAt(LightingChoices.SelectedIndex);
            string color = Editor == null ? previewPreset ?? selected : Editor.PreviewColor ?? selected;
            bool comparing = previewPreset != null || Editor != null;
            bool hover = previewPreset == null && pair.ShowHover;
            hint.Text = !enabled ? "Turn on Focus frame to preview borders" :
                !comparing ? "Click a window to switch focus" :
                hover ? "Thumbnail hover in front, focus behind" : "Focus in front, thumbnail hover behind";
            usage.Text = Editor == null ? "Hover to preview a color. Click to save it, or use + to mix your own." :
                "Apply saves your custom color. Cancel keeps your current color.";
            int finish = (int)FocusAppearance.NormalizeFinish(FinishChoices.SelectedIndex);
            FinishChoices.Enabled = LightingChoices.Enabled = enabled;
            if (Editor == null) foreach (var card in FinishChoices.Cards) card.SetAccent(color);
            UpdateCaption();
            caption.ForeColor = SystemInformation.HighContrast ? Ui.Text : FocusAppearance.ControlAccent(previewPreset ?? selected, Ui.Dark);
            hint.ForeColor = usage.ForeColor = Ui.Muted;
            pair.Enabled = enabled;
            pair.SetColor(color, hover);
            CombinedPreview.SetPreview(style, light, color, finish, hover, comparing);
        }
        int D(int value) { return Ui.Pixels(value, dpi); }
        static int TextHeight(Label label, int width)
        {
            return TextRenderer.MeasureText(label.Text, label.Font, new Size(Math.Max(1, width), Int32.MaxValue),
                TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak).Height;
        }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            dpi = Math.Max(1, (int)Math.Round(dpi * factor.Width));
            base.ScaleControl(factor, specified);
        }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); if (ready) PerformLayout(); }
        protected override void OnParentChanged(EventArgs e)
        {
            BindViewport(Parent);
            base.OnParentChanged(e);
            if (ready) PerformLayout();
        }
        void BindViewport(Control next)
        {
            if (viewport != null) {
                viewport.ClientSizeChanged -= ViewportChanged;
                viewport.VisibleChanged -= ViewportVisibility;
            }
            viewport = next;
            if (next != null) {
                next.ClientSizeChanged += ViewportChanged;
                next.VisibleChanged += ViewportVisibility;
            }
        }
        // TabControl can hide its page without notifying the child button.
        // A completed one-shot effect has no timer left to observe that change.
        void ViewportVisibility(object sender, EventArgs e)
        {
            if (!ready || Visible) return;
            PreviewPreset(null);
            CombinedPreview.SuspendPreview();
        }
        void ViewportChanged(object sender, EventArgs e) { if (ready) PerformLayout(); }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (!ready || layingOut || ClientSize.Width < D(140)) return;
            layingOut = true;
            try {
                int inset = D(16), gap = D(12), top = D(12), small = D(6);
                int width = ClientSize.Width - inset * 2, inner = width - inset * 2;
                int header = Math.Max(D(30), Font.Height + D(9));
                int toggle = Math.Max(D(83), TextRenderer.MeasureText("Off", FocusFrame.Font).Width + D(54));
                title.SetBounds(inset, top, Math.Max(1, inner - toggle), header);
                FocusFrame.SetBounds(inset + inner - toggle, top, toggle, header);
                bool split = inner >= D(560);
                int rail = split ? Math.Max(D(256), (int)((inner - inset) * .45)) : inner;
                int scene = split ? inner - inset - rail : inner;
                int editor = inset + inner - rail, y = header + top + gap;
                int group = Math.Max(D(21), Math.Max(finishTitle.Font.Height, lightingTitle.Font.Height) + D(3));
                int options = FinishChoices.GetPreferredSize(new Size(rail, 0)).Height;
                int lights = LightingChoices.GetPreferredSize(new Size(rail, 0)).Height;
                int stack = group * 2 + small * 2 + options + gap + lights;
                int hintHeight = Math.Max(D(20), TextRenderer.MeasureText("Thumbnail hover in front, focus behind", hint.Font,
                    new Size(Math.Max(1, scene), Int32.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak).Height);
                int pairHeight = Math.Max(D(36), Font.Height + D(12));
                int captionSpace = pairHeight + hintHeight + small * 2;
                if (Editor != null) {
                    Editor.Arrange(editor, y, rail, dpi, stack);
                    stack = Editor.Height;
                }
                int desk = split ? stack - captionSpace : D(195);
                // The two sample windows are one keyboard target. Both must
                // fit when the containing tab scrolls it into view.
                if (viewport != null && viewport.ClientSize.Height > 0)
                    desk = Math.Min(desk, Math.Max(D(38), viewport.ClientSize.Height - 2 * small));
                CombinedPreview.SetBounds(inset, y, scene, Math.Max(1, desk));
                pair.Arrange(inset, CombinedPreview.Bottom + small, scene, pairHeight, dpi);
                pair.SetColor(CombinedPreview.AccentPreset, previewPreset == null && pair.ShowHover);
                hint.SetBounds(inset, pair.Bottom + small, scene, hintHeight);
                if (!split) y = hint.Bottom + gap;
                if (Editor == null) {
                    finishTitle.SetBounds(editor, y, rail, group);
                    FinishChoices.SetBounds(editor, finishTitle.Bottom + small, rail, options);
                    lightingTitle.SetBounds(editor, FinishChoices.Bottom + gap, rail, group);
                    LightingChoices.SetBounds(editor, lightingTitle.Bottom + small, rail, lights);
                } else if (!split) Editor.Top = y;
                frame.SetBounds(inset, top, width, Math.Max(hint.Bottom, y + stack) + inset);
                int headWidth = Math.Max(1, inner / 2);
                colorTitle.SetBounds(inset, top, headWidth, header);
                caption.SetBounds(inset + headWidth, top, inner - headWidth, header);
                AccentChoices.SetBounds(inset, caption.Bottom + small, inner, AccentChoices.GetPreferredSize(new Size(inner, 0)).Height);
                int sampleHeight = Math.Max(D(22), TextHeight(usage, inner));
                usage.SetBounds(inset, AccentChoices.Bottom + small, inner, sampleHeight);
                palette.SetBounds(inset, frame.Bottom + gap, width, usage.Bottom + top);
                int height = palette.Bottom + top;
                if (height != Height) Height = height;
            } finally { layingOut = false; }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && ready) {
                ready = false;
                BindViewport(null);
                finishTitle.Font.Dispose(); lightingTitle.Font.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
