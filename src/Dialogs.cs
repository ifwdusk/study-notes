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
            Font = new Font("Segoe UI", 10f);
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
            AddRow(label, box);
            Shown += (s, e) => { box.Focus(); box.SelectAll(); };
            ResumeLayout(false);
        }

        public static string Ask(IWin32Window owner, string title, string label, string initial = "")
        {
            using (var d = new InputDialog(title, label, initial))
                return d.ShowDialog(owner) == DialogResult.OK && d.Value.Length > 0 ? d.Value : null;
        }
    }

    public class ExamDialog : BaseDialog
    {
        readonly DateTimePicker picker;
        public DateTime Date { get { return picker.Value.Date; } }

        public ExamDialog(string subject, DateTime initial) : base("Exam date — " + subject, 360)
        {
            picker = new DateTimePicker { Format = DateTimePickerFormat.Long, Value = initial, Width = 240 };
            AddRow("Exam date:", picker);
            ResumeLayout(false);
        }
    }

    public class PomodoroDialog : BaseDialog
    {
        readonly NumericUpDown focus, brk, longBrk;
        public PomodoroDialog(Settings s) : base("Pomodoro timer settings", 340)
        {
            focus = new NumericUpDown { Minimum = 1, Maximum = 180, Value = Clamp(s.FocusMinutes, 1, 180), Width = 80 };
            brk = new NumericUpDown { Minimum = 1, Maximum = 60, Value = Clamp(s.BreakMinutes, 1, 60), Width = 80 };
            longBrk = new NumericUpDown { Minimum = 1, Maximum = 90, Value = Clamp(s.LongBreakMinutes, 1, 90), Width = 80 };
            AddRow("Focus (minutes):", focus);
            AddRow("Short break (minutes):", brk);
            AddRow("Long break, every 4th (minutes):", longBrk);
            ResumeLayout(false);
        }
        static decimal Clamp(int v, int lo, int hi) { return Math.Max(lo, Math.Min(hi, v)); }
        public void ApplyTo(Settings s)
        {
            s.FocusMinutes = (int)focus.Value;
            s.BreakMinutes = (int)brk.Value;
            s.LongBreakMinutes = (int)longBrk.Value;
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
            Font = new Font("Segoe UI", 10f);
            Size = new Size(620, 560);
            MinimizeBox = false;
            ShowInTaskbar = false;
            var box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Text = text, Font = new Font("Segoe UI", 10.5f) };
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
