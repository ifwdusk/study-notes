using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StudyNotes
{
    /// Draws emoji in colour. GDI and GDI+ only draw emoji in black and white, so this draws them
    /// with Direct2D (D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT) into a bitmap, cached by emoji, size
    /// and background. If Direct2D isn't there, it falls back to black-and-white GDI text.
    public static class ColorEmoji
    {
        [DllImport("d2d1.dll")] static extern int D2D1CreateFactory(int type, ref Guid riid, IntPtr opts, out IntPtr factory);
        [DllImport("dwrite.dll")] static extern int DWriteCreateFactory(int type, ref Guid riid, out IntPtr factory);

        [StructLayout(LayoutKind.Sequential)] struct RTProps { public int type, format, alpha; public float dpiX, dpiY; public int usage, minLevel; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int l, t, r, b; }
        [StructLayout(LayoutKind.Sequential)] struct RectF { public float l, t, r, b; }
        [StructLayout(LayoutKind.Sequential)] struct ColorF { public float r, g, b, a; }

        // vtable slots: ID2D1Factory 16 CreateDCRenderTarget; ID2D1RenderTarget 8 CreateSolidColorBrush,
        // 27 DrawText, 47 Clear, 48 BeginDraw, 49 EndDraw; ID2D1DCRenderTarget 57 BindDC;
        // IDWriteFactory 15 CreateTextFormat; IDWriteTextFormat 3 SetTextAlignment, 4 SetParagraphAlignment
        delegate int CreateDCRT(IntPtr self, ref RTProps p, out IntPtr rt);
        delegate int BindDCFn(IntPtr self, IntPtr hdc, ref RECT rc);
        delegate void BeginDrawFn(IntPtr self);
        delegate int EndDrawFn(IntPtr self, IntPtr t1, IntPtr t2);
        delegate void ClearFn(IntPtr self, ref ColorF c);
        delegate int CreateBrushFn(IntPtr self, ref ColorF c, IntPtr props, out IntPtr brush);
        delegate void DrawTextFn(IntPtr self, [MarshalAs(UnmanagedType.LPWStr)] string s, int len, IntPtr fmt, ref RectF rc, IntPtr brush, int options, int measuring);
        delegate int CreateTextFormatFn(IntPtr self, [MarshalAs(UnmanagedType.LPWStr)] string family, IntPtr coll, int weight, int style, int stretch, float size, [MarshalAs(UnmanagedType.LPWStr)] string locale, out IntPtr fmt);
        delegate int SetAlignFn(IntPtr self, int a);
        delegate uint ReleaseFn(IntPtr self);

        static T Fn<T>(IntPtr obj, int slot) where T : class
        {
            IntPtr vt = Marshal.ReadIntPtr(obj);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, slot * IntPtr.Size), typeof(T));
        }

        static IntPtr d2d, dw, rt;
        static bool failed;
        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();
        static readonly Dictionary<int, IntPtr> formats = new Dictionary<int, IntPtr>();

        static void Release(IntPtr p) { if (p != IntPtr.Zero) Fn<ReleaseFn>(p, 2)(p); }

        static bool Init()
        {
            if (rt != IntPtr.Zero) return true;
            if (failed) return false;
            try
            {
                var g1 = new Guid("06152247-6f50-465a-9245-118bfd3b6007");
                var g2 = new Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
                var p = new RTProps { format = 87 /* B8G8R8A8 */, alpha = 1 /* premultiplied */ };
                if (D2D1CreateFactory(0, ref g1, IntPtr.Zero, out d2d) != 0 || DWriteCreateFactory(0, ref g2, out dw) != 0
                    || Fn<CreateDCRT>(d2d, 16)(d2d, ref p, out rt) != 0) { failed = true; rt = IntPtr.Zero; return false; }
                return true;
            }
            catch { failed = true; rt = IntPtr.Zero; return false; }
        }

        static IntPtr Format(int px)
        {
            IntPtr f;
            if (formats.TryGetValue(px, out f)) return f;
            if (Fn<CreateTextFormatFn>(dw, 15)(dw, "Segoe UI Emoji", IntPtr.Zero, 400, 0, 5, px * 0.78f, "en-us", out f) != 0) return IntPtr.Zero;
            Fn<SetAlignFn>(f, 3)(f, 2);
            Fn<SetAlignFn>(f, 4)(f, 2);
            formats[px] = f;
            return f;
        }

        /// The emoji drawn in a px by px square, on a transparent background.
        public static Bitmap Render(string emoji, int px)
        {
            if (string.IsNullOrEmpty(emoji) || px < 4) return null;
            string key = emoji + "|" + px;
            Bitmap bmp;
            if (cache.TryGetValue(key, out bmp)) return bmp;
            if (cache.Count > 600) { foreach (var b in cache.Values) b.Dispose(); cache.Clear(); }
            // Direct2D draws into a GDI device context, which has no alpha: draw on black and on white
            // and work out each pixel's alpha from the difference.
            using (var black = Solid(emoji, px, Color.Black))
            using (var white = Solid(emoji, px, Color.White))
            {
                bmp = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                var rect = new Rectangle(0, 0, px, px);
                var fmt = System.Drawing.Imaging.PixelFormat.Format32bppArgb;
                var db = black.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, fmt);
                var dw = white.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, fmt);
                var dd = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.WriteOnly, fmt);
                int n = px * px * 4;
                var pb = new byte[n]; var pw = new byte[n]; var po = new byte[n];
                Marshal.Copy(db.Scan0, pb, 0, n);
                Marshal.Copy(dw.Scan0, pw, 0, n);
                for (int i = 0; i < n; i += 4)
                {
                    // alpha = 1 - (white - black), the same for every channel; use green, the most precise
                    int a = 255 - (pw[i + 1] - pb[i + 1]);
                    if (a <= 0) continue;
                    if (a > 255) a = 255;
                    po[i] = (byte)Math.Min(255, pb[i] * 255 / a);
                    po[i + 1] = (byte)Math.Min(255, pb[i + 1] * 255 / a);
                    po[i + 2] = (byte)Math.Min(255, pb[i + 2] * 255 / a);
                    po[i + 3] = (byte)a;
                }
                Marshal.Copy(po, 0, dd.Scan0, n);
                black.UnlockBits(db); white.UnlockBits(dw); bmp.UnlockBits(dd);
            }
            cache[key] = bmp;
            return bmp;
        }

        static Bitmap Solid(string emoji, int px, Color back)
        {
            var bmp = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(back);
                if (!DrawD2D(g, emoji, px, back))
                {
                    g.Clear(back);
                    using (var f = new Font("Segoe UI Emoji", px * 0.5f, GraphicsUnit.Pixel))
                        TextRenderer.DrawText(g, emoji, f, new Rectangle(0, 0, px, px), back == Color.Black ? Color.White : Color.Black, back,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                }
            }
            return bmp;
        }

        static bool DrawD2D(Graphics g, string emoji, int px, Color back)
        {
            if (!Init()) return false;
            try
            {
                IntPtr fmt = Format(px);
                if (fmt == IntPtr.Zero) return false;
                IntPtr hdc = g.GetHdc();
                try
                {
                    var rc = new RECT { l = 0, t = 0, r = px, b = px };
                    if (Fn<BindDCFn>(rt, 57)(rt, hdc, ref rc) != 0) return false;
                    Fn<BeginDrawFn>(rt, 48)(rt);
                    var bc = new ColorF { r = back.R / 255f, g = back.G / 255f, b = back.B / 255f, a = 1 };
                    Fn<ClearFn>(rt, 47)(rt, ref bc);
                    float o = back.R > 128 ? 0f : 1f;
                    var tc = new ColorF { r = o, g = o, b = o, a = 1 };
                    IntPtr brush;
                    if (Fn<CreateBrushFn>(rt, 8)(rt, ref tc, IntPtr.Zero, out brush) != 0) { Fn<EndDrawFn>(rt, 49)(rt, IntPtr.Zero, IntPtr.Zero); return false; }
                    var box = new RectF { l = 0, t = 0, r = px, b = px };
                    Fn<DrawTextFn>(rt, 27)(rt, emoji, emoji.Length, fmt, ref box, brush, 4 /* ENABLE_COLOR_FONT */, 0);
                    int hr = Fn<EndDrawFn>(rt, 49)(rt, IntPtr.Zero, IntPtr.Zero);
                    Release(brush);
                    return hr == 0;
                }
                finally { g.ReleaseHdc(hdc); }
            }
            catch { failed = true; return false; }
        }

        /// Draws the emoji centred in r (a square of r's smaller side).
        public static void Draw(Graphics g, string emoji, Rectangle r)
        {
            int px = Math.Min(r.Width, r.Height);
            var bmp = Render(emoji, px);
            if (bmp == null) return;
            g.DrawImageUnscaled(bmp, r.Left + (r.Width - px) / 2, r.Top + (r.Height - px) / 2);
        }

    }

    /// The emoji a page icon can be, in groups, each with words to search by.
    public static class EmojiList
    {
        public sealed class Item { public string Emoji, Words, Group; }

        static List<Item> all;

        static readonly string[][] Groups =
        {
            new[] { "Study",
                "📚 books library study|📖 open book read|📝 memo notes write|✏️ pencil|🖊️ pen|📓 notebook|📒 ledger|📔 notebook decorated|📕 red book|📗 green book|📘 blue book|📙 orange book|🎓 graduation cap school|🏫 school|🎒 backpack bag|📎 paperclip|📌 pin|📍 location pin|🗂️ dividers folders|📁 folder|📂 open folder|🗃️ card box|📋 clipboard|📅 calendar date|🗓️ calendar spiral|⏰ alarm clock|⏳ hourglass time|✅ check done|☑️ checkbox|🧠 brain think|💡 idea light bulb|🔖 bookmark|🏷️ tag label|🗒️ notepad|📑 tabs|📜 scroll history|🖇️ paperclips|✂️ scissors|📐 triangle ruler geometry|📏 ruler" },
            new[] { "Science",
                "🧪 test tube chemistry|⚗️ alembic chemistry|🔬 microscope biology|🔭 telescope astronomy|🧬 dna genetics biology|🦠 microbe bacteria|🧫 petri dish|⚛️ atom physics|🧲 magnet physics|💊 pill medicine|🩺 stethoscope medicine|🫀 heart anatomy|🫁 lungs anatomy|🦴 bone anatomy|🌡️ thermometer|⚡ lightning electricity|🔋 battery|🌋 volcano geology|🪐 planet space|🌍 earth globe geography|🌙 moon|☀️ sun|🌌 galaxy space|🚀 rocket space|🛰️ satellite|🌱 seedling plant|🍃 leaf|🌳 tree|🐸 frog|🦋 butterfly|🐝 bee|🦕 dinosaur fossil|💧 droplet water|🔥 fire|❄️ snowflake|🌊 wave ocean" },
            new[] { "Maths and tech",
                "➕ plus add maths|➖ minus|✖️ multiply|➗ divide|🟰 equals|🔢 numbers|📊 bar chart statistics|📈 chart up graph|📉 chart down|🧮 abacus maths|💯 hundred|♾️ infinity|🔣 symbols|💻 laptop computer|🖥️ desktop computer|⌨️ keyboard|🖱️ mouse|🤖 robot ai|🧑‍💻 coder programming|🕹️ joystick game|📱 phone|💾 floppy disk save|🔌 plug|⚙️ gear settings|🔧 wrench|🛠️ tools|🔩 nut bolt|🧩 puzzle|🎲 dice probability|🧭 compass" },
            new[] { "Languages and arts",
                "🗣️ speaking language|💬 speech bubble|🔤 abc letters|🔡 lowercase letters|🌐 globe languages|🥐 croissant french|💃 dancer spanish|🥨 pretzel german|🍝 pasta italian|🗾 japan japanese|🏮 lantern chinese|☕ tea english|🗽 statue liberty american|🎨 palette art|🖌️ paintbrush|🖼️ picture frame|🎭 theatre drama|🎬 film|📷 camera photo|🎵 music note|🎶 music notes|🎹 piano|🎸 guitar|🎻 violin|🥁 drum|🎤 microphone|🎧 headphones|📰 newspaper|✒️ fountain pen|🏛️ classical building history|🗿 statue|⚖️ scales law|🏺 amphora history|👑 crown|⚔️ swords war" },
            new[] { "Life",
                "🏃 running sport|⚽ football soccer|🏀 basketball|🎾 tennis|🏊 swimming|🚴 cycling|🧘 yoga calm|💪 strong|🏆 trophy win|🥇 gold medal|🎯 target goal|🍎 apple|🍕 pizza|☕ coffee|🍵 tea|🧁 cupcake|🍪 cookie|🥗 salad|🍳 cooking|💰 money|💳 card|🏦 bank|🛒 shopping cart|✈️ plane travel|🚗 car|🏠 house home|🛏️ bed sleep|💼 briefcase work|🧳 luggage|🎁 gift|🎉 party celebrate|🎈 balloon|❤️ heart love|⭐ star|🌟 glowing star|✨ sparkles|🔑 key|🔒 lock|🔔 bell|📣 megaphone" },
            new[] { "Faces",
                "😀 grinning happy|😊 smiling|😎 cool sunglasses|🤓 nerd|🤔 thinking|😴 sleeping|😅 sweat|😬 grimace|🥳 party face|😤 determined|🤯 mind blown|😇 angel|🙂 slight smile|🙃 upside down|😐 neutral|😢 crying|😱 scream|🥶 cold|🤩 star struck|🫡 salute|👍 thumbs up|👏 clapping|🙌 raised hands|✋ hand|👀 eyes|🧑‍🎓 student|🧑‍🏫 teacher|🧑‍🔬 scientist|🦉 owl wise|🐱 cat|🐶 dog|🐼 panda|🦊 fox|🐢 turtle slow|🦁 lion" },
            new[] { "Symbols",
                "🔴 red circle|🟠 orange circle|🟡 yellow circle|🟢 green circle|🔵 blue circle|🟣 purple circle|⚫ black circle|⚪ white circle|🟥 red square|🟧 orange square|🟨 yellow square|🟩 green square|🟦 blue square|🟪 purple square|❗ exclamation important|❓ question|⚠️ warning|🚫 prohibited|⛔ no entry|♻️ recycle|✔️ check mark|❌ cross wrong|⭕ circle|🔺 red triangle|🔷 blue diamond|💠 diamond|🔶 orange diamond|➡️ right arrow|⬅️ left arrow|⬆️ up arrow|⬇️ down arrow|🔁 repeat|🔄 refresh|🆕 new|🆗 ok|🔝 top|🏁 finish flag|🚩 red flag|🎌 flags" },
        };

        public static List<Item> All
        {
            get
            {
                if (all != null) return all;
                all = new List<Item>();
                foreach (var g in Groups)
                    foreach (var part in g[1].Split('|'))
                    {
                        int sp = part.IndexOf(' ');
                        all.Add(new Item { Group = g[0], Emoji = part.Substring(0, sp), Words = part.Substring(sp + 1) });
                    }
                return all;
            }
        }

        public static string[] GroupNames { get { return Groups.Select(g => g[0]).ToArray(); } }

        static readonly Random rnd = new Random();
        /// A random study-ish emoji, for "Add icon".
        public static string Random()
        {
            var pool = All.Where(i => i.Group == "Study" || i.Group == "Science").ToList();
            return pool[rnd.Next(pool.Count)].Emoji;
        }

        public static List<Item> Search(string q)
        {
            q = (q ?? "").Trim().ToLowerInvariant();
            if (q.Length == 0) return All;
            var words = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return All.Where(i => words.All(w => i.Words.Split(' ').Any(x => x.StartsWith(w, StringComparison.Ordinal)))).ToList();
        }
    }

    /// The emoji picker: a search box above a grid of emoji in groups, plus Random and Remove.
    public sealed class EmojiPicker : ToolStripDropDown
    {
        readonly Panel body;
        readonly TextBox search;
        readonly EmojiGrid grid;
        public event Action<string> Picked;   // null = remove the icon

        public EmojiPicker(bool canRemove)
        {
            float k = Theme.Scale(null);
            Func<int, int> px = v => (int)Math.Round(v * k);
            body = new Panel { Size = new Size(px(372), px(392)), Tag = "drop", Padding = new Padding(px(10)) };
            var top = new Panel { Dock = DockStyle.Top, Height = px(40), Tag = "drop" };
            search = new TextBox { BorderStyle = BorderStyle.None, Font = Theme.UiFont(10f), Location = new Point(0, px(2)), Width = px(352) - (canRemove ? px(150) : px(76)) };
            var field = TextField.Wrap(search);
            search.HandleCreated += (s, e) => Cue(search, "Search emoji");
            top.Controls.Add(field);
            int inner = body.Width - body.Padding.Horizontal, bw = px(76), gap = px(6);
            int right = inner;
            if (canRemove)
            {
                var remove = Theme.MakeButton("Remove", false);
                remove.Size = new Size(bw, field.Height);
                remove.Location = new Point(right - bw, field.Top);
                remove.Click += (s, e) => Pick(null);
                top.Controls.Add(remove);
                right -= bw + gap;
            }
            var random = Theme.MakeButton("Random", false);
            random.Size = new Size(bw, field.Height);
            random.Location = new Point(right - bw, field.Top);
            random.Click += (s, e) => Pick(EmojiList.Random());
            top.Controls.Add(random);
            field.Width = random.Left - gap - field.Left;
            grid = new EmojiGrid { Dock = DockStyle.Fill };
            grid.Picked += Pick;
            body.Controls.Add(grid);
            body.Controls.Add(top);
            search.TextChanged += (s, e) => grid.Show(EmojiList.Search(search.Text), search.Text.Trim().Length == 0);
            search.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; var f = grid.First; if (f != null) Pick(f); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Close(ToolStripDropDownCloseReason.Keyboard); }
            };
            var host = new ToolStripControlHost(body) { AutoSize = false, Size = body.Size, Margin = Padding.Empty, Padding = Padding.Empty };
            Padding = Padding.Empty;
            AutoSize = false;
            Size = body.Size;
            Items.Add(host);
            Theme.Apply(body);
            Theme.StylePopup(this);
            grid.Show(EmojiList.All, true);
            Opened += (s, e) => search.Focus();
            Closed += (s, e) => BeginInvoke((Action)Dispose);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        internal static void Cue(TextBox tb, string text) { try { SendMessage(tb.Handle, 0x1501 /* EM_SETCUEBANNER */, (IntPtr)1, text); } catch { } }

        void Pick(string emoji)
        {
            Close(ToolStripDropDownCloseReason.ItemClicked);
            var h = Picked; if (h != null) h(emoji);
        }

        /// The painted grid of emoji, with group headings, scrolled with the wheel.
        sealed class EmojiGrid : Control
        {
            List<EmojiList.Item> items = new List<EmojiList.Item>();
            bool grouped;
            int scroll, hover = -1, contentH;
            readonly List<KeyValuePair<Rectangle, int>> cells = new List<KeyValuePair<Rectangle, int>>();
            public event Action<string> Picked;
            public string First { get { return items.Count > 0 ? items[0].Emoji : null; } }

            public EmojiGrid()
            {
                DoubleBuffered = true;
                SetStyle(ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                Tag = "drop";
            }

            public void Show(List<EmojiList.Item> list, bool groups)
            {
                items = list; grouped = groups; scroll = 0; hover = -1;
                Invalidate();
            }

            int Px(float v) { return (int)Math.Round(v * Theme.Scale(this)); }

            void Arrange(Graphics g)
            {
                cells.Clear();
                int cell = Px(38), cols = Math.Max(1, ClientSize.Width / cell);
                int x = 0, y = 0;
                string group = null;
                for (int i = 0; i < items.Count; i++)
                {
                    if (grouped && items[i].Group != group)
                    {
                        group = items[i].Group;
                        if (x > 0) { x = 0; y += cell; }
                        y += Px(26);
                    }
                    cells.Add(new KeyValuePair<Rectangle, int>(new Rectangle(x * cell, y, cell, cell), i));
                    if (++x >= cols) { x = 0; y += cell; }
                }
                contentH = y + (x > 0 ? cell : 0) + Px(6);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                var back = Theme.DropBack;
                g.Clear(back);
                Arrange(g);
                scroll = Math.Max(0, Math.Min(scroll, contentH - ClientSize.Height));
                if (items.Count == 0)
                {
                    TextRenderer.DrawText(g, "No emoji match", Theme.PaintFont(9.75f), ClientRectangle, Theme.SubText, back, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top);
                    return;
                }
                string group = null;
                int cellPad = Px(5);
                for (int c = 0; c < cells.Count; c++)
                {
                    var r = cells[c].Key; r.Offset(0, -scroll);
                    var it = items[cells[c].Value];
                    if (grouped && it.Group != group)
                    {
                        group = it.Group;
                        var hr = new Rectangle(0, r.Top - Px(26), ClientSize.Width, Px(26));
                        if (hr.Bottom > 0 && hr.Top < ClientSize.Height)
                            TextRenderer.DrawText(g, group, Theme.PaintFont(8.5f, FontStyle.Bold), new Rectangle(Px(4), hr.Top, hr.Width, hr.Height), Theme.SubText, back, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }
                    if (r.Bottom < 0 || r.Top > ClientSize.Height) continue;
                    var b = back;
                    if (c == hover) { b = Theme.HoverOn(back); Theme.FillRound(g, r, Px(6), b); }
                    ColorEmoji.Draw(g, it.Emoji, Rectangle.Inflate(r, -cellPad, -cellPad));
                }
            }

            int Hit(Point p)
            {
                p.Offset(0, scroll);
                for (int c = 0; c < cells.Count; c++) if (cells[c].Key.Contains(p)) return c;
                return -1;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int h = Hit(e.Location);
                if (h != hover) { hover = h; Invalidate(); }
                Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            }

            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                int h = Hit(e.Location);
                if (e.Button == MouseButtons.Left && h >= 0 && Picked != null) Picked(items[cells[h].Value].Emoji);
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                scroll = Math.Max(0, Math.Min(scroll - e.Delta * Px(38) * 2 / 120, contentH - ClientSize.Height));
                hover = Hit(e.Location);
                Invalidate();
            }
        }
    }
}
