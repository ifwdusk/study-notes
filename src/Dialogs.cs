using System;
using System.Drawing;
using System.Windows.Forms;

namespace StudyNotes
{
    public class BaseDialog : Form
    {
        protected FlowLayoutPanel Buttons;
        protected TableLayoutPanel Body;

        public BaseDialog(string title, int width)
        {
            SuspendLayout();
            Theme.Dpi(this);
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = Theme.UiFont(10f);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(14);

            var outer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, RowCount = 2 };
            Body = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Width = width, Dock = DockStyle.Top, MinimumSize = new Size(width, 0) };
            Buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(0, 10, 0, 0) };
            var ok = Theme.MakeButton("OK", true, 90); ok.DialogResult = DialogResult.OK;
            var cancel = Theme.MakeButton("Cancel", false, 90); cancel.DialogResult = DialogResult.Cancel;
            Buttons.Controls.Add(cancel); Buttons.Controls.Add(ok);
            AcceptButton = ok; CancelButton = cancel;
            outer.Controls.Add(Body, 0, 0);
            outer.Controls.Add(Buttons, 0, 1);
            Controls.Add(outer);
            Load += (s, e) => Theme.Apply(this);
        }

        protected void AddRow(string label, Control c)
        {
            var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 10, 4) };
            c.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            c.Margin = new Padding(0, 4, 0, 4);
            Body.Controls.Add(l);
            Body.Controls.Add(c);
        }
    }

    public class InputDialog : BaseDialog
    {
        readonly TextBox box;
        public string Value { get { return box.Text.Trim(); } }

        InputDialog(string title, string label, string initial) : base(title, 380)
        {
            box = new TextBox { Text = initial ?? "", Width = 260 };
            AddRow(label, TextField.Wrap(box));
            Shown += (s, e) => { box.Focus(); box.SelectAll(); };
            ResumeLayout(false);
        }

        /// apply (optional) gets the name while the card is closing, so the change shows as it goes.
        public static string Ask(IWin32Window owner, string title, string label, string initial = "", Action<string> apply = null)
        {
            using (var d = new InputDialog(title, label, initial))
            {
                Action<DialogResult> reveal = null;
                if (apply != null) reveal = r => { if (r == DialogResult.OK && d.Value.Length > 0) apply(d.Value); };
                return d.ShowInApp(owner, reveal) == DialogResult.OK && d.Value.Length > 0 ? d.Value : null;
            }
        }
    }

    public class PomodoroDialog : BaseDialog
    {
        /// Focus, short break and long break minutes for each preset; the last option is Custom.
        public static readonly int[][] Presets = { new[] { 25, 5, 15 }, new[] { 50, 10, 20 }, new[] { 90, 20, 30 }, new[] { 15, 3, 10 } };
        public static readonly string[] PresetNames = { "25 / 5", "50 / 10", "90 / 20", "15 / 3", "Custom" };

        readonly NumberBox focus, brk, longBrk, every;
        readonly Segmented preset;
        readonly CheckBox breaksAuto, focusAuto, sound;
        bool setting;

        public PomodoroDialog(Settings s) : base("Pomodoro timer", 380)
        {
            preset = new Segmented(PresetNames) { Width = 380, Height = 34 };
            focus = new NumberBox { Minimum = 1, Maximum = 240, Value = Clamp(s.FocusMinutes, 1, 240), Width = 130 };
            brk = new NumberBox { Minimum = 1, Maximum = 60, Value = Clamp(s.BreakMinutes, 1, 60), Width = 130 };
            longBrk = new NumberBox { Minimum = 1, Maximum = 120, Value = Clamp(s.LongBreakMinutes, 1, 120), Width = 130 };
            every = new NumberBox { Minimum = 1, Maximum = 12, Value = Clamp(s.LongBreakEvery > 0 ? s.LongBreakEvery : 4, 1, 12), Width = 130 };
            breaksAuto = new CheckBox { Text = "Start breaks automatically", Checked = !s.BreaksWait, AutoSize = true };
            focusAuto = new CheckBox { Text = "Start the next focus session when a break ends", Checked = s.AutoStartFocus, AutoSize = true };
            sound = new CheckBox { Text = "Play a sound when a session ends", Checked = !s.TimerSilent, AutoSize = true };

            var presetLabel = new Label { Text = "Quick pick (focus / break, minutes)", AutoSize = true, Margin = new Padding(0, 4, 0, 2), Tag = "sub" };
            Body.Controls.Add(presetLabel);
            Body.SetColumnSpan(presetLabel, 2);
            preset.Margin = new Padding(0, 2, 0, 10);
            Body.Controls.Add(preset);
            Body.SetColumnSpan(preset, 2);
            AddRow("Focus (minutes):", focus);
            AddRow("Short break (minutes):", brk);
            AddRow("Long break (minutes):", longBrk);
            AddRow("Long break after this many focus sessions:", every);
            foreach (var cb in new[] { breaksAuto, focusAuto, sound })
            {
                cb.Margin = new Padding(0, 6, 0, 2);
                Body.Controls.Add(cb);
                Body.SetColumnSpan(cb, 2);
            }

            ShowPreset();
            preset.Changed += (o, e) =>
            {
                if (setting || preset.SelectedIndex >= Presets.Length) return;
                var p = Presets[preset.SelectedIndex];
                setting = true;
                focus.Value = p[0]; brk.Value = p[1]; longBrk.Value = p[2];
                setting = false;
            };
            EventHandler typed = (o, e) => { if (!setting) ShowPreset(); };
            focus.ValueChanged += typed; brk.ValueChanged += typed; longBrk.ValueChanged += typed;
            ResumeLayout(false);
        }

        // highlights the preset that matches the numbers, or Custom
        void ShowPreset()
        {
            int idx = Presets.Length;
            for (int i = 0; i < Presets.Length; i++)
                if (Presets[i][0] == focus.Value && Presets[i][1] == brk.Value && Presets[i][2] == longBrk.Value) idx = i;
            setting = true;
            preset.SelectedIndex = idx;
            setting = false;
        }

        static decimal Clamp(int v, int lo, int hi) { return Math.Max(lo, Math.Min(hi, v)); }

        public void ApplyTo(Settings s)
        {
            s.FocusMinutes = (int)focus.Value;
            s.BreakMinutes = (int)brk.Value;
            s.LongBreakMinutes = (int)longBrk.Value;
            s.LongBreakEvery = (int)every.Value;
            s.BreaksWait = !breaksAuto.Checked;
            s.AutoStartFocus = focusAuto.Checked;
            s.TimerSilent = !sound.Checked;
        }
    }

    public class InfoDialog : Form
    {
        public InfoDialog(string title, string text)
        {
            SuspendLayout();
            Theme.Dpi(this);
            Text = title;
            StartPosition = FormStartPosition.CenterParent;
            Font = Theme.UiFont(10f);
            Size = new Size(620, 560);
            MinimizeBox = false;
            ShowInTaskbar = false;
            var box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Text = text, Font = Theme.UiFont(10.5f) };
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16) };
            pad.Controls.Add(box);
            var close = Theme.MakeButton("Close", true, 90); close.DialogResult = DialogResult.OK;
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 50, Padding = new Padding(8) };
            bar.Controls.Add(close);
            Controls.Add(pad);
            Controls.Add(bar);
            AcceptButton = close; CancelButton = close;
            Load += (s, e) => Theme.Apply(this);
            ResumeLayout(false);
        }
    }
}
