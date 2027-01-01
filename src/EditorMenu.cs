using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace StudyNotes
{
    // The editor's right-click menu, inserting blocks (tables, callouts, dates), table rows,
    // paste as plain text, superscript/subscript and maths typing.
    public partial class MainForm
    {
        ContextMenuStrip editorMenu;
        string rawCache;    // editor.Raw, cleared when the text changes

        string EditorRaw { get { return rawCache ?? (rawCache = editor.Raw); } }

        /// One-time setup of the 1.7 editor features (each pane's editor is wired in CreatePane).
        void InitEditorFeatures()
        {
            InitSpelling();
            InitOutline();
        }

        void OnEditorTextChanged()
        {
            rawCache = null;
            if (loading) return;
            FindTextChanged();
            SlashTextChanged();
            ScheduleHeadingScan();
        }

        // ───────────── right-click menu ─────────────

        ToolStripMenuItem MenuItem(string text, Action act, string keys = null, bool enabled = true, string glyph = null)
        {
            var mi = new ToolStripMenuItem(text) { Enabled = enabled, ShortcutKeyDisplayString = keys };
            if (glyph != null && Theme.HasIcons) mi.Tag = glyph;
            mi.Click += (s, e) => { act(); if (curNote != null && editor.Visible && !Pages.Busy) editor.Focus(); };
            return mi;
        }

        /// Draws each item's Tag glyph as its icon, in the theme's text colour.
        void GiveIcons(ToolStrip strip)
        {
            int px = (int)Math.Round(16 * Theme.Scale(this));
            strip.ImageScalingSize = new Size(px, px);
            foreach (ToolStripItem it in strip.Items)
            {
                var g = it.Tag as string;
                if (g != null && it.Image == null) it.Image = Theme.Glyph(g, Theme.Text, px);
                var mi = it as ToolStripMenuItem;
                if (mi != null && mi.HasDropDownItems) GiveIcons(mi.DropDown);
            }
        }

        static void DisposeMenu(ToolStrip m)
        {
            if (m == null) return;
            foreach (ToolStripItem it in m.Items.Cast<ToolStripItem>().ToList())
            {
                var mi = it as ToolStripMenuItem;
                if (mi != null && mi.HasDropDownItems) DisposeMenu(mi.DropDown);
                if (it.Image != null) it.Image.Dispose();
            }
            m.Dispose();
        }

        void ShowEditorMenu(Point at)
        {
            if (!CanFormat) return;
            CloseSlash();
            // like other editors, a right-click outside the selection moves the caret there
            int idx = editor.GetCharIndexFromPosition(at);
            if (at.X >= editor.TextLeft - 2 && (editor.SelectionLength == 0 || idx < editor.SelectionStart || idx >= editor.SelectionStart + editor.SelectionLength))
                editor.Select(idx, 0);

            DisposeMenu(editorMenu);
            var m = editorMenu = new ContextMenuStrip();
            bool sel = editor.SelectionLength > 0;
            string selText = sel ? editor.SelectedText.Trim() : "";

            // spelling
            var miss = MisspeltAt(idx);
            if (miss != null)
            {
                var sugg = Spelling.Suggest(miss.Item3);
                foreach (var s in sugg.Take(5))
                {
                    var word = s;
                    var mi = MenuItem(word, () => ReplaceWord(miss.Item1, miss.Item2, word));
                    mi.Font = new Font(m.Font, FontStyle.Bold);
                    m.Items.Add(mi);
                }
                if (sugg.Count == 0) m.Items.Add(new ToolStripMenuItem("No suggestions") { Enabled = false });
                m.Items.Add(MenuItem("Add \"" + miss.Item3 + "\" to dictionary", () => AddToDictionary(miss.Item3), null, true, ""));
                m.Items.Add(MenuItem("Ignore", () => { Spelling.Ignore(miss.Item3); editor.Invalidate(); }));
                m.Items.Add(new ToolStripSeparator());
            }

            AddLinkItems(m, idx);
            AddPictureItems(m, idx);

            // tables
            int rs, re;
            if (TableRowAt(editor.SelectionStart, out rs, out re))
            {
                m.Items.Add(MenuItem("Add row below", () => AddTableRow(false), null, true, ""));
                m.Items.Add(MenuItem("Add row above", () => AddTableRow(true)));
                m.Items.Add(MenuItem("Delete row", DeleteTableRow, null, true, ""));
                m.Items.Add(MenuItem("Delete table or box", DeleteTable));
                m.Items.Add(new ToolStripSeparator());
            }

            m.Items.Add(MenuItem("Cut", () => editor.Cut(), "Ctrl+X", sel, ""));
            m.Items.Add(MenuItem("Copy", () => editor.Copy(), "Ctrl+C", sel, ""));
            m.Items.Add(MenuItem("Paste", PasteAny, "Ctrl+V", Clipboard.ContainsText() || Clipboard.ContainsImage() || editor.CanPaste(DataFormats.GetFormat(DataFormats.Rtf)), ""));
            m.Items.Add(MenuItem("Paste as plain text", PastePlain, "Ctrl+Shift+V", Clipboard.ContainsText()));
            m.Items.Add(MenuItem("Select all", () => editor.SelectAll(), "Ctrl+A", editor.TextLength > 0, ""));
            m.Items.Add(new ToolStripSeparator());

            var format = new ToolStripMenuItem("Format") { Tag = Theme.HasIcons ? "" : null };
            format.DropDownItems.AddRange(new ToolStripItem[]
            {
                MenuItem("Bold", () => ToggleStyle(FontStyle.Bold), "Ctrl+B", true, ""),
                MenuItem("Italic", () => ToggleStyle(FontStyle.Italic), "Ctrl+I", true, ""),
                MenuItem("Underline", () => ToggleStyle(FontStyle.Underline), "Ctrl+U", true, ""),
                MenuItem("Strikethrough", () => ToggleStyle(FontStyle.Strikeout)),
                MenuItem("Superscript  (x²)", () => SetScript(1)),
                MenuItem("Subscript  (H₂O)", () => SetScript(-1)),
                new ToolStripSeparator(),
                MenuItem("Heading 1", () => SetBlock(1), "Ctrl+1"),
                MenuItem("Heading 2", () => SetBlock(2), "Ctrl+2"),
                MenuItem("Heading 3", () => SetBlock(3), "Ctrl+3"),
                MenuItem("Normal text", () => SetBlock(0), "Ctrl+0"),
                new ToolStripSeparator(),
                MenuItem("Bullet list", ToggleBullet, "Ctrl+Shift+L", true, ""),
                MenuItem("Checklist", ToggleChecklist, "Ctrl+Shift+K", true, ""),
                new ToolStripSeparator(),
                MenuItem("Clear formatting", ClearFormatting, null, true, ""),
            });
            m.Items.Add(format);
            var colours = new ToolStripMenuItem("Text colour") { Tag = Theme.HasIcons ? "" : null };
            colours.DropDownItems.Add(MenuItem("Automatic", () => SetTextColor(-1)));
            for (int i = 0; i < Theme.TextColorNames.Length; i++)
            {
                int k = i;
                colours.DropDownItems.Add(ColorItem(Theme.TextColorNames[i], Theme.TextColor(i), false, () => PickTextColor(k)));
            }
            m.Items.Add(colours);
            var hi = new ToolStripMenuItem("Highlight") { Tag = Theme.HasIcons ? "" : null };
            for (int i = 0; i < Theme.HighlightNames.Length; i++)
            {
                int k = i;
                hi.DropDownItems.Add(ColorItem(Theme.HighlightNames[i], Theme.HighlightColor(i), false, () => PickHighlight(k)));
            }
            hi.DropDownItems.Add(new ToolStripSeparator());
            hi.DropDownItems.Add(MenuItem("No highlight", () => SetHighlight(-1)));
            m.Items.Add(hi);
            m.Items.Add(MenuItem("Add comment...", AddComment, "Ctrl+Shift+M", true, ""));
            m.Items.Add(new ToolStripSeparator());

            m.Items.Add(InsertMenu());
            m.Items.Add(MenuItem(sel && !selText.Contains("\n") && !selText.Contains("::") ? "Make a flashcard from \"" + Short(selText) + "\"" : "Insert flashcard line", sel && !selText.Contains("\n") && !selText.Contains("::") ? (Action)MakeCardFromSelection : InsertCardTemplate, "Ctrl+Shift+F", true, ""));
            m.Items.Add(MenuItem("Hide for self-test  {{ }}", WrapCloze, "Ctrl+Shift+B", true, ""));

            if (sel && selText.Length > 0 && selText.Length < 120 && !selText.Contains("\n"))
            {
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add(MenuItem("Search notes for \"" + Short(selText) + "\"", () => { searchBox.Text = selText; searchBox.Focus(); }, null, true, ""));
                m.Items.Add(MenuItem("Look up \"" + Short(selText) + "\" online", () => { try { Process.Start("https://www.google.com/search?q=" + Uri.EscapeDataString(selText)); } catch { } }, null, true, ""));
            }

            m.Items.Add(new ToolStripSeparator());
            int h = HeadingAtLine(editor.SelectionStart);
            if (h >= 0) m.Items.Add(MenuItem(IsFolded(headings[h]) ? "Unfold this section" : "Fold this section", () => ToggleFold(h), null, true, ""));
            if (headings.Count > 0)
            {
                m.Items.Add(MenuItem("Fold all sections", () => FoldAll(true)));
                m.Items.Add(MenuItem("Unfold all sections", () => FoldAll(false)));
            }
            var outl = MenuItem("Outline", ToggleOutline, "Ctrl+Shift+O", true, "");
            outl.Checked = data.Settings.ShowOutline;
            m.Items.Add(outl);
            m.Items.Add(MenuItem("Version history...", OpenHistory, null, true, ""));

            Theme.Apply(m);
            GiveIcons(m);
            m.Show(editor, at);
        }

        static string Short(string s) { s = s.Replace("\n", " ").Trim(); return s.Length > 28 ? s.Substring(0, 26) + "…" : s; }

        ToolStripMenuItem InsertMenu()
        {
            var ins = new ToolStripMenuItem("Insert") { Tag = Theme.HasIcons ? "" : null };
            var table = new ToolStripMenuItem("Table") { Tag = Theme.HasIcons ? "" : null };
            for (int c = 2; c <= 4; c++)
            {
                int cols = c;
                table.DropDownItems.Add(MenuItem(c + " columns", () => InsertTable(cols, 3)));
            }
            ins.DropDownItems.Add(table);
            var box = new ToolStripMenuItem("Callout box") { Tag = Theme.HasIcons ? "" : null };
            for (int i = 0; i < Blocks.CalloutNames.Length; i++)
            {
                int k = i;
                box.DropDownItems.Add(ColorItem(Blocks.CalloutNames[i], Theme.BlockDisplay(Blocks.Bar(i)), false, () => InsertCallout(k)));
            }
            ins.DropDownItems.Add(box);
            ins.DropDownItems.Add(MenuItem("Equation...", InsertEquation, null, true, ""));
            ins.DropDownItems.Add(MenuItem("Picture...", InsertPictureFromFile, "Ctrl+Shift+P", true, ""));
            ins.DropDownItems.Add(MenuItem("Today's date", InsertDate, null, true, ""));
            ins.DropDownItems.Add(MenuItem("Divider line", InsertDivider));
            return ins;
        }

        readonly List<Tuple<ToolStripMenuItem, Func<bool>>> checkItems = new List<Tuple<ToolStripMenuItem, Func<bool>>>();

        /// A menu item with a tick that shows whether something is on.
        ToolStripMenuItem CheckItem(string text, Keys keys, Func<bool> on, Action toggle, string keyText = null)
        {
            var mi = Item(text, keys, toggle, keyText);
            checkItems.Add(Tuple.Create(mi, on));
            return mi;
        }

        void RefreshChecks() { foreach (var c in checkItems) c.Item1.Checked = c.Item2(); }

        ToolStripMenuItem CalloutMenu()
        {
            var m = new ToolStripMenuItem("Insert callout box");
            for (int i = 0; i < Blocks.CalloutNames.Length; i++)
            {
                int k = i;
                m.DropDownItems.Add(Item(Blocks.CalloutNames[i], Keys.None, () => InsertCallout(k)));
            }
            return m;
        }

        // ───────────── clipboard ─────────────

        void PasteAny()
        {
            if (!CanFormat) return;
            if (Clipboard.ContainsImage()) { using (var img = Clipboard.GetImage()) if (img != null) InsertPicture(img); return; }
            int start = editor.SelectionStart;
            editor.Paste();
            int end = editor.SelectionStart;
            if (end > start) { FixTextColors(start, end - start); editor.Select(end, 0); }
            MarkDirty();
        }

        void PastePlain()
        {
            if (!CanFormat || !Clipboard.ContainsText()) return;
            string t = Clipboard.GetText().Replace("\r\n", "\n").Replace('\r', '\n');
            editor.SelectedText = t;
            MarkDirty();
        }

        // ───────────── formatting ─────────────

        /// 1 = superscript, -1 = subscript; again on the same kind turns it off.
        void SetScript(int dir)
        {
            if (!CanFormat) return;
            var f = editor.SelectionFont ?? BodyFont;
            int off = editor.SelectionCharOffset;
            bool off_ = dir > 0 ? off > 0 : off < 0;
            int px = (int)Math.Round(BodyFont.Height * 0.35);
            editor.SelectionCharOffset = off_ ? 0 : dir * px;
            float size = off_ ? BodyFont.Size : Math.Max(6f, (off == 0 ? f.Size : BodyFont.Size) * 0.7f);
            editor.SelectionFont = new Font(f.FontFamily, size, f.Style);
            MarkDirty();
        }

        void ClearFormatting()
        {
            if (!CanFormat) return;
            int s = editor.SelectionStart, l = editor.SelectionLength;
            if (l == 0)
            {
                // the current line
                string t = EditorRaw;
                s = LineStartAt(t, s);
                l = LineEndAt(t, s) - s;
            }
            editor.Select(s, l);
            editor.SelectionFont = BodyFont;
            editor.SelectionColor = Theme.Text;
            editor.SelectionBackColor = Theme.Input;
            editor.SelectionCharOffset = 0;
            editor.Select(s + l, 0);
            MarkDirty();
        }

        // ───────────── blocks ─────────────

        /// The width of an editor's text column in twips, for tables and boxes.
        int TwipsOf(NoteEditor ed, int px)
        {
            float k = Theme.Scale(this) * Math.Max(0.5f, ed.ZoomFactor);
            return (int)(px / k * 15) - 160;
        }

        /// The width for a new table or box. In split view it's the width it would have with one
        /// note open: FitTables shows it narrower for now, and it's full width again afterwards.
        int TextWidthTwips()
        {
            int px = SplitOpen ? Math.Max(TextColumn(editorHost.ClientSize.Width), editor.TextRight - editor.TextLeft) : editor.TextRight - editor.TextLeft;
            return Math.Max(2400, Math.Min(11000, TwipsOf(editor, Math.Max(200, px))));
        }

        readonly Timer fitTimer = new Timer { Interval = 60 };

        /// Fits the tables once a resize has settled.
        void ScheduleFit()
        {
            fitTimer.Stop();
            fitTimer.Start();
        }

        void FitAllTables()
        {
            fitTimer.Stop();
            FitTables(paneA == null ? null : paneA.Editor);
            foreach (var p in ShownPanes) if (p != paneA) FitTables(p.Editor);
        }

        /// Shows tables wider than the text column narrower. The saved note keeps their own widths.
        void FitTables(NoteEditor ed)
        {
            if (ed == null || !ed.IsHandleCreated || ed.TextRight - ed.TextLeft < 120) return;
            bool was = loading;
            loading = true;     // it isn't an edit
            try { ed.FitTables(Math.Max(900, TwipsOf(ed, ed.TextRight - ed.TextLeft))); }
            finally { loading = was; }
        }

        /// Inserts block RTF (a table or box) on its own line at the caret. Returns where it starts.
        int InsertBlock(string rtf)
        {
            string t = EditorRaw;
            int p = editor.SelectionStart;
            int ls = LineStartAt(t, p), le = LineEndAt(t, p);
            bool insideTable = t.IndexOf('￹', ls, Math.Max(0, le - ls)) >= 0 || t.IndexOf('\u0007', ls, Math.Max(0, le - ls)) >= 0;
            if (insideTable) { int rs, re; if (TableRowAt(p, out rs, out re)) { ls = le = TableEnd(re); } }
            else if (t.Substring(ls, le - ls).Trim().Length > 0)
            {
                editor.Select(le, 0);
                editor.SelectedText = "\n";
                ls = le + 1;
            }
            editor.Select(ls, 0);
            editor.SelectionBullet = false;
            editor.SelectedRtf = rtf;
            FitTables(editor);
            MarkDirty();
            return ls;
        }

        void InsertTable(int cols, int rows)
        {
            if (!CanFormat) return;
            var head = new string[cols];
            for (int i = 0; i < cols; i++) head[i] = "Column " + (i + 1);
            int start = InsertBlock(Blocks.Table(cols, rows, TextWidthTwips(), new List<string[]> { head }));
            editor.Select(start + 2, head[0].Length); // the first heading, ready to type over
        }

        void InsertCallout(int kind)
        {
            if (!CanFormat) return;
            int s0 = editor.SelectionStart, l0 = editor.SelectionLength;
            string body = l0 > 0 ? editor.SelectedText.Trim() : "";
            if (l0 > 0) { editor.SelectedText = ""; editor.Select(s0, 0); }
            int start = InsertBlock(Blocks.Callout(kind, body, TextWidthTwips()));
            int caret = start + 2 + Blocks.CalloutNames[kind].Length + 1;
            editor.Select(caret + body.Length, 0);
        }

        void InsertDate()
        {
            if (!CanFormat) return;
            editor.SelectedText = DateTime.Today.ToString("dddd d MMMM yyyy");
            MarkDirty();
        }

        /// A divider is a one-row table with only a bottom border.
        void InsertDivider()
        {
            if (!CanFormat) return;
            int start = InsertBlock(Blocks.Divider(TextWidthTwips()));
            int end = TableEnd(start + 1);
            editor.Select(Math.Min(editor.TextLength, end), 0);
            editor.SelectionFont = BodyFont;
        }

        // ───────────── tables ─────────────

        /// The table row around pos: from its U+FFF9 to its U+FFFB.
        bool TableRowAt(int pos, out int rowStart, out int rowEnd)
        {
            rowStart = rowEnd = -1;
            string t = EditorRaw;
            if (t.Length == 0) return false;
            int p = Math.Min(pos, t.Length - 1);
            int a = t.LastIndexOf('￹', p);
            if (a < 0) return false;
            int closed = t.LastIndexOf('￻', Math.Max(0, p - 1));
            if (closed > a && closed < p) return false;
            int b = t.IndexOf('￻', a);
            if (b < 0 || b < p - 1) return false;
            rowStart = a;
            rowEnd = b;
            return true;
        }

        /// The position just after the table that has a row ending at rowEnd.
        int TableEnd(int rowEnd)
        {
            string t = EditorRaw;
            int p = rowEnd;
            while (true)
            {
                int next = p + 2; // past U+FFFB and its paragraph end
                if (next < t.Length && t[next] == '￹') { int e = t.IndexOf('￻', next); if (e < 0) break; p = e; continue; }
                break;
            }
            return Math.Min(t.Length, p + 2);
        }

        int TableStart(int rowStart)
        {
            string t = EditorRaw;
            int p = rowStart;
            while (p >= 2 && t[p - 1] == '\n' && t[p - 2] == '￻')
            {
                int a = t.LastIndexOf('￹', p - 2);
                if (a < 0) break;
                p = a;
            }
            return p;
        }

        void AddTableRow(bool above)
        {
            int rs, re;
            if (!TableRowAt(editor.SelectionStart, out rs, out re)) return;
            int at = above ? rs : Math.Min(editor.TextLength, re + 2);
            if (!editor.AddRowLike(rs, at)) return;
            editor.Select(at + 2, 0);
            MarkDirty();
        }

        void DeleteTableRow()
        {
            int rs, re;
            if (!TableRowAt(editor.SelectionStart, out rs, out re)) return;
            editor.Select(rs, re + 2 - rs);
            editor.SelectedText = "";
            MarkDirty();
        }

        void DeleteTable()
        {
            int rs, re;
            if (!TableRowAt(editor.SelectionStart, out rs, out re)) return;
            int a = TableStart(rs), b = TableEnd(re);
            editor.Select(a, b - a);
            editor.SelectedText = "";
            MarkDirty();
        }

        // ───────────── flashcards ─────────────

        void MakeCardFromSelection()
        {
            if (!CanFormat || editor.SelectionLength == 0) return;
            string sel = editor.SelectedText.Trim();
            editor.SelectedText = sel + " :: ";
            MarkDirty();
        }

        // ───────────── maths as you type ─────────────

        static readonly Dictionary<string, string> MathSymbols = new Dictionary<string, string>
        {
            { "alpha", "α" }, { "beta", "β" }, { "gamma", "γ" }, { "Gamma", "Γ" }, { "delta", "δ" }, { "Delta", "Δ" },
            { "epsilon", "ε" }, { "zeta", "ζ" }, { "eta", "η" }, { "theta", "θ" }, { "Theta", "Θ" }, { "lambda", "λ" },
            { "Lambda", "Λ" }, { "mu", "μ" }, { "nu", "ν" }, { "xi", "ξ" }, { "pi", "π" }, { "Pi", "Π" }, { "rho", "ρ" },
            { "sigma", "σ" }, { "Sigma", "Σ" }, { "tau", "τ" }, { "phi", "φ" }, { "Phi", "Φ" }, { "chi", "χ" },
            { "psi", "ψ" }, { "Psi", "Ψ" }, { "omega", "ω" }, { "Omega", "Ω" },
            { "times", "×" }, { "div", "÷" }, { "pm", "±" }, { "mp", "∓" }, { "cdot", "·" },
            { "le", "≤" }, { "leq", "≤" }, { "ge", "≥" }, { "geq", "≥" }, { "ne", "≠" }, { "neq", "≠" },
            { "approx", "≈" }, { "equiv", "≡" }, { "sim", "∼" }, { "propto", "∝" }, { "infty", "∞" },
            { "sqrt", "√" }, { "sum", "∑" }, { "prod", "∏" }, { "int", "∫" }, { "partial", "∂" }, { "nabla", "∇" },
            { "to", "→" }, { "rightarrow", "→" }, { "leftarrow", "←" }, { "Rightarrow", "⇒" }, { "Leftarrow", "⇐" },
            { "iff", "⇔" }, { "leftrightarrow", "↔" }, { "uparrow", "↑" }, { "downarrow", "↓" },
            { "deg", "°" }, { "degree", "°" }, { "in", "∈" }, { "notin", "∉" }, { "subset", "⊂" }, { "subseteq", "⊆" },
            { "cup", "∪" }, { "cap", "∩" }, { "emptyset", "∅" }, { "forall", "∀" }, { "exists", "∃" },
            { "therefore", "∴" }, { "because", "∵" }, { "angle", "∠" }, { "perp", "⊥" }, { "parallel", "∥" },
            { "neg", "¬" }, { "land", "∧" }, { "lor", "∨" }, { "hbar", "ℏ" }, { "ell", "ℓ" }, { "prime", "′" },
        };

        static readonly Regex SupRx = new Regex(@"\^(\{[^{}]+\}|[+\-−]?\d+|[A-Za-z](?![A-Za-z])|[+\-])");
        static readonly Regex SubRx = new Regex(@"(?<=[A-Za-z0-9\)\]])_(\{[^{}]+\}|\d+|[A-Za-z](?![A-Za-z]))");

        /// On a space after a word: \name becomes its symbol, ^2 a superscript and _2 a subscript.
        bool MathTyping()
        {
            if (data.Settings.NoMathTyping || editor.SelectionLength > 0) return false;
            string t = EditorRaw;
            int p = editor.SelectionStart;
            int ls = LineStartAt(t, p);
            int ws = p;
            while (ws > ls && !char.IsWhiteSpace(t[ws - 1])) ws--;
            if (p - ws < 2) return false;
            string word = t.Substring(ws, p - ws);
            if (word.Contains("://") || word.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) return false;

            var sym = Regex.Match(word, @"\\([A-Za-z]+)$");
            if (sym.Success && MathSymbols.ContainsKey(sym.Groups[1].Value))
            {
                editor.Select(ws + sym.Index, sym.Length);
                editor.SelectedText = MathSymbols[sym.Groups[1].Value];
                MarkDirty();
                return true;
            }
            var hits = new List<Tuple<int, Match>>();
            foreach (Match m in SupRx.Matches(word)) if (m.Index > 0) hits.Add(Tuple.Create(1, m));
            foreach (Match m in SubRx.Matches(word)) hits.Add(Tuple.Create(-1, m));
            if (hits.Count == 0) return false;
            loading = true;
            try
            {
                foreach (var h in hits.OrderByDescending(x => x.Item2.Index))
                {
                    var m = h.Item2;
                    string inner = m.Groups[1].Value;
                    if (inner.StartsWith("{")) inner = inner.Substring(1, inner.Length - 2);
                    int at = ws + m.Index;
                    editor.Select(at, m.Length);
                    var f = editor.SelectionFont ?? BodyFont;
                    editor.SelectedText = inner;
                    editor.Select(at, inner.Length);
                    editor.SelectionCharOffset = h.Item1 * (int)Math.Round(BodyFont.Height * 0.35);
                    editor.SelectionFont = new Font(f.FontFamily, Math.Max(6f, f.Size * 0.7f), f.Style);
                }
            }
            finally { loading = false; }
            // back to normal text for what's typed next
            string nt = editor.Raw;
            int end = ws;
            int wordEnd = ws;
            while (wordEnd < nt.Length && !char.IsWhiteSpace(nt[wordEnd])) wordEnd++;
            end = wordEnd;
            editor.Select(end, 0);
            editor.SelectionCharOffset = 0;
            var bf = editor.SelectionFont ?? BodyFont;
            editor.SelectionFont = new Font(bf.FontFamily, BodyFont.Size, bf.Style);
            MarkDirty();
            return true;
        }

        public static bool MathSymbol(string name, out string symbol)
        {
            if (name == "circ") { symbol = "∘"; return true; }
            return MathSymbols.TryGetValue(name, out symbol);
        }

        // ───────────── equations ─────────────

        void InsertEquation() { EditEquation(null, -1); }

        /// Opens the equation card. With at >= 0, the equation picture there is replaced.
        void EditEquation(string latex, int at)
        {
            if (!CanFormat) return;
            int s0 = editor.SelectionStart, l0 = editor.SelectionLength;
            string start = latex ?? (l0 > 0 && at < 0 && !editor.SelectedText.Contains("\n") ? editor.SelectedText.Trim() : null);
            string result;
            using (var d = new EquationDialog(start))
            {
                if (d.ShowInApp(this) != DialogResult.OK || d.Latex.Length == 0) { editor.Focus(); return; }
                result = d.Latex;
            }
            string key;
            string rtf = MathRender.ToRtf(result, out key);
            if (rtf == null) return;
            if (at >= 0) editor.Select(at, 1); else editor.Select(s0, l0);
            editor.SelectedRtf = rtf;
            if (curNote.Equations == null) curNote.Equations = new List<string>();
            curNote.Equations.RemoveAll(x => x.StartsWith(key + "|", StringComparison.Ordinal));
            curNote.Equations.Add(key + "|" + result);
            MarkDirty();
            editor.Focus();
        }

        /// A double-click on an equation picture edits it.
        void EditorDoubleClick(object sender, MouseEventArgs e)
        {
            if (!CanFormat || curNote.Equations == null || editor.SelectionLength != 1) return;
            int at = editor.SelectionStart;
            string raw = EditorRaw;
            if (at >= raw.Length || raw[at] != '￼') return;
            string key = MathRender.KeyOfRtf(editor.SelectedRtf);
            if (key == null) return;
            var entry = curNote.Equations.LastOrDefault(x => x.StartsWith(key + "|", StringComparison.Ordinal));
            if (entry == null) return;
            BeginInvoke((Action)(() => EditEquation(entry.Substring(key.Length + 1), at)));
        }

        void EditorKeyPress(object sender, KeyPressEventArgs e)
        {
            if (!CanFormat) return;
            if (TypingKey(e.KeyChar)) { e.Handled = true; return; }
            if (e.KeyChar == ' ')
            {
                if (HashHeading()) { e.Handled = true; return; }
                MathTyping();
            }
            else if (e.KeyChar == '/') SlashTyped();
            else if (e.KeyChar == '[') LinkTyped();
            else if (e.KeyChar == '@') MentionTyped();
        }

        /// Enter at the end of a heading starts a line of normal text instead of another heading.
        bool HeadingEnter()
        {
            if (editor.SelectionLength > 0) return false;
            string t = EditorRaw;
            int p = editor.SelectionStart;
            if (p == 0 || p > t.Length || (p < t.Length && t[p] != '\n') || t[p - 1] == '\n') return false;
            var f = editor.SelectionFont;
            if (f == null || f.SizeInPoints < Theme.H3Font.SizeInPoints - 0.5f) return false;
            editor.SelectedText = "\n";
            editor.SelectionFont = BodyFont;
            editor.SelectionBullet = false;
            MarkDirty();
            return true;
        }

        /// "#", "##" or "###" typed at the start of a line, then a space: the line becomes a big,
        /// medium or small heading and the hashes go. True when it did that (the space is dropped).
        bool HashHeading()
        {
            if (editor.SelectionLength > 0) return false;
            string t = EditorRaw;
            int p = editor.SelectionStart;
            if (p <= 0 || p > t.Length) return false;
            int start = p;
            while (start > 0 && t[start - 1] == '#') start--;
            int level = p - start;
            if (level < 1 || level > 3) return false;
            if (start > 0 && t[start - 1] != '\n') return false; // only at the very start of a line
            editor.Select(start, level);
            editor.SelectedText = "";
            SetBlock(level);
            return true;
        }
    }
}
