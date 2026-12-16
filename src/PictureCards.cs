using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace StudyNotes
{
    // Picture cards (image occlusion): boxes drawn over the labels of a diagram in a note. Each box
    // is a card: Review shows the picture with that box covered and asks what's under it. The boxes
    // are stored on the note (Note.PictureCards) and find their picture by a hash of its bytes.

    [DataContract]
    public class PictureCardSet
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Pic;                 // MathRender.KeyOf the picture's PNG or JPEG bytes
        [DataMember] public bool HideAll;               // cover every box while asking (else only the one asked)
        [DataMember] public bool Missing;               // the picture isn't in the note any more (checked when it's saved)
        [DataMember] public List<PictureMask> Masks;
    }

    [DataContract]
    public class PictureMask
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public double X, Y, W, H;          // 0..1 of the picture's width and height
        [DataMember] public string Label;               // the answer: what's under the box ("" = say it yourself)

        public PictureMask Copy() { return new PictureMask { Id = Id, X = X, Y = Y, W = W, H = H, Label = Label }; }
    }

    public static class PicCards
    {
        static readonly Regex BlipRx = new Regex(@"\\(?:pngblip|jpegblip)[^ \r\n]*[ \r\n]+([0-9a-fA-F\s]+)\}", RegexOptions.Compiled);
        static readonly Dictionary<string, Image> images = new Dictionary<string, Image>();

        /// The bytes of each PNG or JPEG picture in a piece of RTF.
        public static List<byte[]> Blips(string rtf)
        {
            var list = new List<byte[]>();
            if (string.IsNullOrEmpty(rtf) || rtf.IndexOf("blip", StringComparison.Ordinal) < 0) return list;
            foreach (Match m in BlipRx.Matches(rtf))
            {
                var b = Hex(m.Groups[1].Value);
                if (b != null) list.Add(b);
            }
            return list;
        }

        static byte[] Hex(string s)
        {
            var bytes = new List<byte>(s.Length / 2);
            int hi = -1;
            foreach (char c in s)
            {
                int v = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
                if (v < 0) continue;
                if (hi < 0) hi = v; else { bytes.Add((byte)(hi * 16 + v)); hi = -1; }
            }
            return bytes.Count < 8 ? null : bytes.ToArray();
        }

        public static Image Load(byte[] blip)
        {
            try
            {
                using (var ms = new MemoryStream(blip))
                using (var img = Image.FromStream(ms))
                    return new Bitmap(img);
            }
            catch (Exception) { return null; }
        }

        /// The picture with this key in a note, or null. Pictures are kept for the session; don't dispose them.
        public static Image ImageOf(Note n, string key)
        {
            Image img;
            if (key == null) return null;
            if (images.TryGetValue(key, out img)) return img;
            foreach (var b in Blips(n.Rtf))
                if (MathRender.KeyOf(b) == key)
                {
                    img = Load(b);
                    if (img != null) images[key] = img;
                    return img;
                }
            return null;
        }

        /// Marks the sets whose picture is gone from the note's RTF (and unmarks those that are back).
        /// True when something changed, so the note's cards need parsing again.
        public static bool CheckMissing(Note n)
        {
            if (n.PictureCards == null || n.PictureCards.Count == 0) return false;
            var keys = new HashSet<string>(Blips(n.Rtf).Select(MathRender.KeyOf));
            bool changed = false;
            foreach (var set in n.PictureCards)
            {
                bool missing = !keys.Contains(set.Pic ?? "");
                if (missing != set.Missing) { set.Missing = missing; changed = true; }
            }
            return changed;
        }

        /// Where a picture of this size goes in an area: as big as fits (at most twice its size), centred.
        public static Rectangle Fit(Size img, Rectangle area)
        {
            if (img.Width <= 0 || img.Height <= 0 || area.Width <= 0 || area.Height <= 0) return Rectangle.Empty;
            double k = Math.Min(2.0, Math.Min(area.Width / (double)img.Width, area.Height / (double)img.Height));
            int w = Math.Max(1, (int)(img.Width * k)), h = Math.Max(1, (int)(img.Height * k));
            return new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        }

        public static RectangleF On(PictureMask m, Rectangle pic)
        {
            return new RectangleF(pic.X + (float)(m.X * pic.Width), pic.Y + (float)(m.Y * pic.Height), (float)(m.W * pic.Width), (float)(m.H * pic.Height));
        }

        public static void FillMask(Graphics g, RectangleF r, Color c, float k)
        {
            Theme.FillRound(g, r, Math.Min(5 * k, Math.Min(r.Width, r.Height) / 2), c);
        }
    }

    /// The picture of a picture card in Review: the asked box covered (accent, with "?"), the others
    /// covered too with HideAll, and the asked box outlined once the answer is shown.
    public sealed class PictureView : Control
    {
        Image img;
        PictureCardSet set;
        PictureMask target;
        bool revealed;

        public PictureView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Tag = "input";
        }

        public void ShowCard(Image picture, PictureCardSet s, PictureMask m)
        {
            img = picture; set = s; target = m; revealed = false;
            Invalidate();
        }

        public bool Revealed { get { return revealed; } set { revealed = value; Invalidate(); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Theme.Scale(this);
            g.Clear(Theme.Input);
            if (img == null) return;
            var pic = PicCards.Fit(img.Size, Rectangle.Inflate(ClientRectangle, -(int)(8 * k), -(int)(8 * k)));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.FillRectangle(Brushes.White, pic);
            g.DrawImage(img, pic);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var m in set.Masks)
            {
                var r = PicCards.On(m, pic);
                if (m == target)
                {
                    if (revealed)
                        using (var pen = new Pen(Theme.Accent, Math.Max(2f, 2.5f * k)))
                            g.DrawRectangle(pen, r.X - 2 * k, r.Y - 2 * k, r.Width + 4 * k, r.Height + 4 * k);
                    else
                    {
                        PicCards.FillMask(g, r, Theme.Accent, k);
                        var f = Theme.PaintFont(Math.Max(7f, Math.Min(16f, r.Height / k * 0.55f)), FontStyle.Bold);
                        TextRenderer.DrawText(g, "?", f, Rectangle.Round(r), Theme.AccentText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    }
                }
                else if (set.HideAll)
                    PicCards.FillMask(g, r, Color.FromArgb(150, 156, 168), k);
            }
        }
    }

    /// Where boxes are drawn over a picture: drag on the picture for a new box, drag a box to move
    /// it, click one to pick it, Delete removes it.
    public sealed class MaskCanvas : Control
    {
        public Image Picture;
        public List<PictureMask> Masks = new List<PictureMask>();
        public int Selected = -1;
        public event Action SelectionChanged, MasksChanged;
        Point down;
        bool creating;
        RectangleF drawing = RectangleF.Empty;
        int moving = -1;
        PictureMask movingFrom;

        public MaskCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Cross;
            Tag = "input";
        }

        float K { get { return Theme.Scale(this); } }
        Rectangle Pic { get { return Picture == null ? Rectangle.Empty : PicCards.Fit(Picture.Size, Rectangle.Inflate(ClientRectangle, -(int)(10 * K), -(int)(10 * K))); } }

        int MaskAt(Point p)
        {
            var pic = Pic;
            for (int i = Masks.Count - 1; i >= 0; i--)
                if (PicCards.On(Masks[i], pic).Contains(p)) return i;
            return -1;
        }

        public void Select(int i)
        {
            Selected = i;
            Invalidate();
            var h = SelectionChanged; if (h != null) h();
        }

        void Changed() { Invalidate(); var h = MasksChanged; if (h != null) h(); }

        public void DeleteSelected()
        {
            if (Selected < 0 || Selected >= Masks.Count) return;
            Masks.RemoveAt(Selected);
            Select(Math.Min(Selected, Masks.Count - 1));
            Changed();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button != MouseButtons.Left || Picture == null) return;
            down = e.Location;
            int i = MaskAt(e.Location);
            if (i >= 0) { moving = i; movingFrom = Masks[i].Copy(); Select(i); Capture = true; return; }
            if (!Pic.Contains(e.Location)) return;
            drawing = RectangleF.Empty;
            creating = true;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var pic = Pic;
            if (moving >= 0 && e.Button == MouseButtons.Left)
            {
                var m = Masks[moving];
                m.X = Math.Max(0, Math.Min(1 - m.W, movingFrom.X + (e.X - down.X) / (double)pic.Width));
                m.Y = Math.Max(0, Math.Min(1 - m.H, movingFrom.Y + (e.Y - down.Y) / (double)pic.Height));
                Invalidate();
                return;
            }
            if (creating)
            {
                int x = Math.Max(pic.Left, Math.Min(pic.Right, e.X)), y = Math.Max(pic.Top, Math.Min(pic.Bottom, e.Y));
                drawing = RectangleF.FromLTRB(Math.Min(down.X, x), Math.Min(down.Y, y), Math.Max(down.X, x), Math.Max(down.Y, y));
                Invalidate();
                return;
            }
            Cursor = MaskAt(e.Location) >= 0 ? Cursors.SizeAll : Cursors.Cross;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            Capture = false;
            if (moving >= 0)
            {
                moving = -1;
                Changed();
                return;
            }
            var pic = Pic;
            bool made = creating;
            creating = false;
            if (made && drawing.Width >= 6 * K && drawing.Height >= 6 * K && pic.Width > 0)
            {
                Masks.Add(new PictureMask
                {
                    X = (drawing.X - pic.X) / pic.Width, Y = (drawing.Y - pic.Y) / pic.Height,
                    W = drawing.Width / pic.Width, H = drawing.Height / pic.Height, Label = "",
                });
                drawing = RectangleF.Empty;
                Select(Masks.Count - 1);
                Changed();
                return;
            }
            drawing = RectangleF.Empty;
            Select(-1);
        }

        protected override bool IsInputKey(Keys keyData) { return keyData == Keys.Delete || keyData == Keys.Back || base.IsInputKey(keyData); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back) { DeleteSelected(); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = K;
            g.Clear(Theme.Input);
            if (Picture == null) return;
            var pic = Pic;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.FillRectangle(Brushes.White, pic);
            g.DrawImage(Picture, pic);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < Masks.Count; i++)
            {
                var r = PicCards.On(Masks[i], pic);
                bool sel = i == Selected;
                // see-through, so the box can be lined up with what it hides
                PicCards.FillMask(g, r, Color.FromArgb(sel ? 150 : 110, Theme.Accent), k);
                using (var pen = new Pen(Theme.Accent, Math.Max(1f, 1.5f * k)))
                    g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                if (sel)
                    using (var pen = new Pen(Theme.Text, Math.Max(1.5f, 2f * k)) { DashStyle = DashStyle.Dash })
                        g.DrawRectangle(pen, r.X - 3 * k, r.Y - 3 * k, r.Width + 6 * k, r.Height + 6 * k);
            }
            // each box's number and answer on a tag above it (below it at the top edge)
            var tagFont = Theme.PaintFont(8.5f, FontStyle.Bold);
            for (int i = 0; i < Masks.Count; i++)
            {
                var r = PicCards.On(Masks[i], pic);
                string text = (i + 1) + (string.IsNullOrWhiteSpace(Masks[i].Label) ? "" : "  " + Masks[i].Label);
                var size = TextRenderer.MeasureText(text, tagFont, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                int tw = Math.Min(size.Width + (int)(10 * k), (int)(220 * k)), th = size.Height + (int)(4 * k);
                float ty = r.Y - th - 4 * k * (i == Selected ? 1.5f : 0.5f);
                if (ty < 0) ty = r.Bottom + 3 * k;
                var tag = new Rectangle((int)r.X, (int)ty, tw, th);
                Theme.FillRound(g, tag, 4 * k, i == Selected ? Theme.Accent : Color.FromArgb(230, 40, 44, 52));
                TextRenderer.DrawText(g, text, tagFont, tag, i == Selected ? Theme.AccentText : Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            if (!drawing.IsEmpty)
                using (var pen = new Pen(Theme.Accent, Math.Max(1.5f, 2f * k)) { DashStyle = DashStyle.Dash })
                using (var fill = new SolidBrush(Color.FromArgb(60, Theme.Accent)))
                {
                    g.FillRectangle(fill, drawing);
                    g.DrawRectangle(pen, drawing.X, drawing.Y, drawing.Width, drawing.Height);
                }
            if (Masks.Count == 0 && drawing.IsEmpty)
            {
                var hint = new Rectangle(pic.X, pic.Bottom - (int)(34 * k), pic.Width, (int)(28 * k));
                var size = TextRenderer.MeasureText("Drag over a label to hide it", Theme.PaintFont(10f));
                var pill = new Rectangle(hint.X + (hint.Width - size.Width - (int)(24 * k)) / 2, hint.Y, size.Width + (int)(24 * k), hint.Height);
                Theme.FillRound(g, pill, pill.Height / 2f, Color.FromArgb(225, 30, 30, 30));
                TextRenderer.DrawText(g, "Drag over a label to hide it", Theme.PaintFont(10f), pill, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    /// The page for making a picture's cards: boxes over its labels, each with its answer.
    public sealed class PictureCardForm : Form
    {
        readonly MaskCanvas canvas;
        readonly TextBox labelBox;
        readonly Label count;
        readonly CheckBox hideBox;
        readonly Button findBtn, deleteBtn;
        bool syncing;

        public List<PictureMask> Masks { get { return canvas.Masks; } }
        public bool HideAll { get { return hideBox.Checked; } }

        public PictureCardForm(Image picture, PictureCardSet set)
        {
            Theme.Dpi(this);
            Text = "Picture cards";
            FormBorderStyle = FormBorderStyle.Sizable;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = MaximizeBox = false;
            ShowInTaskbar = false;
            KeyPreview = true;
            Font = Theme.UiFont(10f);
            ClientSize = new Size(940, 680);
            MinimumSize = new Size(560, 460);
            Padding = new Padding(18);

            var help = new Label
            {
                Dock = DockStyle.Top, Height = 46, Tag = "sub",
                Text = "Drag a box over each label you want to learn. Each box becomes a flashcard: Review covers it and you say what's under it. Type the answer for a box below it, or let Find labels read them.",
            };
            var tools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, WrapContents = false, Padding = new Padding(0, 2, 0, 6) };
            findBtn = new Button { Text = "Find labels", Width = 130, Height = 34, Margin = new Padding(0, 0, 8, 0) };
            deleteBtn = new Button { Text = "Delete box", Width = 110, Height = 34, Margin = new Padding(0, 0, 14, 0), Enabled = false };
            hideBox = new CheckBox { Text = "Cover every box while asking", AutoSize = true, Checked = set != null && set.HideAll, Margin = new Padding(0, 8, 14, 0) };
            count = new Label { AutoSize = true, Tag = "sub", Margin = new Padding(0, 9, 0, 0) };
            tools.Controls.AddRange(new Control[] { findBtn, deleteBtn, hideBox, count });
            var tips = new ToolTip();
            FormClosed += (s, e) => tips.Dispose();
            tips.SetToolTip(findBtn, "Reads the words in the picture and puts a box over each one");
            tips.SetToolTip(hideBox, "On: every box is covered and you're asked one of them. Off: only the box you're asked is covered.");

            canvas = new MaskCanvas { Dock = DockStyle.Fill, Picture = picture };
            if (set != null && set.Masks != null) canvas.Masks.AddRange(set.Masks.Select(m => m.Copy()));

            var labelRow = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(0, 10, 0, 0) };
            var labelText = new Label { Dock = DockStyle.Left, Width = 190, Text = "Answer for the picked box:", TextAlign = ContentAlignment.MiddleLeft };
            labelBox = new TextBox { Font = Theme.UiFont(11f), Enabled = false };
            var labelField = TextField.Wrap(labelBox);
            labelField.Dock = DockStyle.Fill;
            labelRow.Controls.Add(labelField);
            labelRow.Controls.Add(labelText);

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 12, 0, 0) };
            var ok = new Button { Text = "Save cards", Width = 120, Height = 34, Tag = "accent", DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Cancel", Width = 90, Height = 34, DialogResult = DialogResult.Cancel };
            bottom.Controls.Add(ok);
            bottom.Controls.Add(cancel);
            CancelButton = cancel;

            Controls.Add(canvas);
            Controls.Add(labelRow);
            Controls.Add(bottom);
            Controls.Add(tools);
            Controls.Add(help);

            canvas.SelectionChanged += Picked;
            canvas.MasksChanged += UpdateCount;
            deleteBtn.Click += (s, e) => { canvas.DeleteSelected(); canvas.Focus(); };
            findBtn.Click += (s, e) => FindLabels();
            labelBox.TextChanged += (s, e) =>
            {
                if (syncing || canvas.Selected < 0) return;
                canvas.Masks[canvas.Selected].Label = labelBox.Text.Trim();
                canvas.Invalidate();
            };
            labelBox.KeyDown += (s, e) =>
            {
                // Enter goes to the next box, so a whole diagram can be labelled from the keyboard
                if (e.KeyCode != Keys.Enter || canvas.Masks.Count == 0) return;
                e.SuppressKeyPress = true;
                canvas.Select((canvas.Selected + 1) % canvas.Masks.Count);
                labelBox.Focus();
                labelBox.SelectAll();
            };
            Theme.Apply(this);
            UpdateCount();
            Shown += (s, e) => canvas.Focus();
        }

        void Picked()
        {
            syncing = true;
            bool any = canvas.Selected >= 0 && canvas.Selected < canvas.Masks.Count;
            labelBox.Enabled = deleteBtn.Enabled = any;
            labelBox.Text = any ? canvas.Masks[canvas.Selected].Label ?? "" : "";
            syncing = false;
            if (any && !canvas.Focused) { labelBox.SelectAll(); }
        }

        void UpdateCount()
        {
            int n = canvas.Masks.Count;
            count.Text = n == 0 ? "No boxes yet" : n + (n == 1 ? " box = 1 card" : " boxes = " + n + " cards");
        }

        async void FindLabels()
        {
            string why = Ocr.Unavailable();
            if (why != null) { Msg.Show(this, why, "Find labels", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            findBtn.Enabled = false;
            string old = findBtn.Text;
            findBtn.Text = "Reading...";
            try
            {
                var found = await Ocr.ReadBoxesAsync(canvas.Picture);
                if (IsDisposed) return;
                int added = AddFound(found);
                if (added == 0)
                    Msg.Show(this, found.Count == 0 ? "No words were found in this picture." : "Every label found already has a box.", "Find labels");
            }
            catch (Exception ex)
            {
                if (!IsDisposed) Msg.Show(this, "The labels couldn't be read.\n\n" + ex.Message, "Find labels", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                if (!IsDisposed) { findBtn.Text = old; findBtn.Enabled = true; }
            }
        }

        /// Adds a box for each label found that no box covers yet. Returns how many were added.
        public int AddFound(List<KeyValuePair<string, RectangleF>> found)
        {
            int added = 0;
            foreach (var f in found)
            {
                var r = f.Value;
                if (f.Key.Trim().Length == 0) continue;
                // a little bigger than the words, so the edges of the letters don't show
                double padX = r.Height * 0.25, padY = r.Height * 0.2;
                var m = new PictureMask
                {
                    X = Math.Max(0, r.X - padX), Y = Math.Max(0, r.Y - padY), Label = f.Key.Trim(),
                };
                m.W = Math.Min(1 - m.X, r.Width + 2 * padX);
                m.H = Math.Min(1 - m.Y, r.Height + 2 * padY);
                if (canvas.Masks.Any(x => Overlap(x, m) > 0.5)) continue;
                canvas.Masks.Add(m);
                added++;
            }
            if (added > 0)
            {
                canvas.Select(canvas.Masks.Count - added);
                canvas.Invalidate();
                UpdateCount();
            }
            return added;
        }

        /// How much of the smaller box the two boxes share (0..1).
        static double Overlap(PictureMask a, PictureMask b)
        {
            double w = Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X), h = Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y);
            if (w <= 0 || h <= 0) return 0;
            return w * h / Math.Max(1e-9, Math.Min(a.W * a.H, b.W * b.H));
        }
    }

    public partial class MainForm
    {
        /// The picture at or just before idx (a right-click on its right half gives the next position).
        int PictureNear(int idx)
        {
            string t = EditorRaw;
            if (idx >= 0 && idx < t.Length && t[idx] == '￼') return idx;
            if (idx > 0 && idx - 1 < t.Length && t[idx - 1] == '￼') return idx - 1;
            return -1;
        }

        /// The picture's bytes, or null for an equation or a picture that isn't PNG or JPEG.
        byte[] PictureBytes(int at)
        {
            int s = editor.SelectionStart, l = editor.SelectionLength;
            editor.Select(at, 1);
            string rtf = editor.SelectedRtf;
            editor.Select(s, l);
            var blips = PicCards.Blips(rtf);
            if (blips.Count != 1) return null;
            string key = MathRender.KeyOf(blips[0]);
            if (curNote.Equations != null && curNote.Equations.Any(x => x.StartsWith(key + "|", StringComparison.Ordinal))) return null;
            return blips[0];
        }

        void AddPictureItems(ContextMenuStrip m, int idx)
        {
            int at = PictureNear(idx);
            if (at < 0) return;
            var bytes = PictureBytes(at);
            if (bytes == null) return;
            string key = MathRender.KeyOf(bytes);
            var set = curNote.PictureCards == null ? null : curNote.PictureCards.FirstOrDefault(p => p.Pic == key);
            int n = set == null || set.Masks == null ? 0 : set.Masks.Count;
            m.Items.Add(MenuItem(n > 0 ? "Picture cards (" + n + ")..." : "Make picture cards...", () => OpenPictureCards(at), null, true, ""));
            m.Items.Add(new ToolStripSeparator());
        }

        void OpenPictureCards(int at)
        {
            if (!CanFormat || PictureNear(at) != at) return;
            var bytes = PictureBytes(at);
            if (bytes == null) return;
            string key = MathRender.KeyOf(bytes);
            var set = curNote.PictureCards == null ? null : curNote.PictureCards.FirstOrDefault(p => p.Pic == key);
            List<PictureMask> masks;
            bool hideAll;
            using (var img = PicCards.Load(bytes))
            {
                if (img == null) { Msg.Show(this, "This picture couldn't be opened.", AppName); return; }
                using (var f = new PictureCardForm(img, set))
                {
                    if (f.ShowInApp(this) != DialogResult.OK) return;
                    masks = f.Masks.ToList();
                    hideAll = f.HideAll;
                }
            }
            SavePictureCards(curNote, key, masks, hideAll);
        }

        void SavePictureCards(Note n, string key, List<PictureMask> masks, bool hideAll)
        {
            if (n.PictureCards == null) n.PictureCards = new List<PictureCardSet>();
            var set = n.PictureCards.FirstOrDefault(p => p.Pic == key);
            if (set == null)
            {
                if (masks.Count == 0) return;
                set = new PictureCardSet { Pic = key };
                n.PictureCards.Add(set);
            }
            set.Masks = masks;
            set.HideAll = hideAll;
            set.Missing = false;
            if (masks.Count == 0) n.PictureCards.Remove(set);
            Cards.Forget(n);
            Storage.Save(data);
            UpdateMeta();
            UpdateStatus();
        }
    }
}
