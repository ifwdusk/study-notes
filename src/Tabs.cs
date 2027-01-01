using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// The row of tabs above a pane's page bar (2.0 beta 7). It only paints and reports clicks and drags:
    /// the pane's tab list lives in MainForm (Pane.Tabs).
    public sealed class TabStrip : Control
    {
        public Func<int> Count = () => 0;
        public Func<int, string> TitleAt = i => "";
        public Func<int, string> IconAt = i => null;
        public Func<int> Current = () => -1;
        public int RightReserve;

        public event Action<int> Picked, Closed;
        public event Action<int, int> Moved;
        public event Action<int, Point> Dropped;     // a tab pulled out of the strip and let go (screen point)
        public event Action<int, Point> MenuAt;      // right-click on a tab (screen point)
        public event Action PlusClicked;

        int hover = -1, down = -1;
        bool hoverClose, hoverPlus, dragging, detached;
        Point downAt;

        public TabStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Top;
            Height = Px(38);
        }

        int Px(float v) { return (int)Math.Round(v * Theme.Scale(this)); }

        int Left0 { get { return Px(10); } }

        int TabWidth
        {
            get
            {
                int n = Math.Max(1, Count());
                int room = Width - Left0 - Px(40) - RightReserve;
                return Math.Max(Px(56), Math.Min(Px(220), room / n));
            }
        }

        Rectangle TabRect(int i) { int w = TabWidth; return new Rectangle(Left0 + i * w, Px(6), w, Height - Px(6)); }

        Rectangle CloseRect(int i)
        {
            var r = TabRect(i);
            int s = Px(20);
            return new Rectangle(r.Right - s - Px(8), r.Top + (r.Height - s) / 2, s, s);
        }

        Rectangle PlusRect { get { int s = Px(26); var last = TabRect(Count()); return new Rectangle(last.Left + Px(4), last.Top + (last.Height - s) / 2, s, s); } }

        int TabAt(Point p)
        {
            for (int i = 0; i < Count(); i++) if (TabRect(i).Contains(p)) return i;
            return -1;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color strip = Theme.Blend(Theme.Border, Theme.Back, Theme.Dark ? 0.35 : 0.45);
            g.Clear(strip);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int n = Count(), cur = Current();
            var font = Theme.PaintFont(9.5f);
            for (int i = 0; i < n; i++)
            {
                var r = TabRect(i);
                bool on = i == cur, hot = i == hover && !on;
                if (on || hot)
                {
                    var box = new RectangleF(r.X + 1, r.Y, r.Width - 2, r.Height + Px(10));
                    using (var path = Theme.Round(box, Px(8)))
                    using (var b = new SolidBrush(on ? Theme.Input : Theme.Blend(Theme.Input, strip, 0.5)))
                        g.FillPath(b, path);
                }
                else if (i + 1 != cur && i + 1 < n)
                {
                    using (var pen = new Pen(Theme.Blend(Theme.SubText, strip, 0.35)))
                        g.DrawLine(pen, r.Right, r.Top + Px(8), r.Right, r.Bottom - Px(8));
                }
                int x = r.X + Px(12);
                string icon = IconAt(i);
                if (!string.IsNullOrEmpty(icon))
                {
                    int s = Px(16);
                    ColorEmoji.Draw(g, icon, new Rectangle(x, r.Y + (r.Height - s) / 2, s, s));
                    x += s + Px(7);
                }
                bool showClose = on || i == hover;
                var text = new Rectangle(x, r.Y, (showClose ? CloseRect(i).Left - Px(2) : r.Right - Px(10)) - x, r.Height);
                TextRenderer.DrawText(g, TitleAt(i), font, text, on ? Theme.Text : Theme.SubText,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                if (showClose)
                {
                    var c = CloseRect(i);
                    if (i == hover && hoverClose)
                        using (var b = new SolidBrush(Theme.Blend(Theme.SubText, on ? Theme.Input : strip, 0.18))) g.FillEllipse(b, c);
                    int m = Px(6);
                    using (var pen = new Pen(on ? Theme.Text : Theme.SubText, Math.Max(1.2f, Px(1.4f))))
                    {
                        g.DrawLine(pen, c.Left + m, c.Top + m, c.Right - m - 1, c.Bottom - m - 1);
                        g.DrawLine(pen, c.Right - m - 1, c.Top + m, c.Left + m, c.Bottom - m - 1);
                    }
                }
            }
            var p = PlusRect;
            if (hoverPlus) using (var b = new SolidBrush(Theme.Blend(Theme.Input, strip, 0.5))) g.FillEllipse(b, p);
            using (var pen = new Pen(Theme.SubText, Math.Max(1.2f, Px(1.4f))))
            {
                int m = Px(8);
                g.DrawLine(pen, p.Left + m, p.Top + p.Height / 2, p.Right - m, p.Top + p.Height / 2);
                g.DrawLine(pen, p.Left + p.Width / 2, p.Top + m, p.Left + p.Width / 2, p.Bottom - m);
            }
            g.SmoothingMode = SmoothingMode.None;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (down >= 0 && e.Button == MouseButtons.Left)
            {
                if (!dragging && (Math.Abs(e.X - downAt.X) > Px(6) || Math.Abs(e.Y - downAt.Y) > Px(6))) dragging = true;
                if (!dragging) return;
                detached = e.Y < -Px(30) || e.Y > Height + Px(30);
                Cursor = detached ? Cursors.SizeAll : Cursors.Default;
                if (!detached)
                {
                    int to = Math.Max(0, Math.Min(Count() - 1, (e.X - Left0) / Math.Max(1, TabWidth)));
                    if (to != down && Moved != null) { Moved(down, to); down = to; hover = to; Invalidate(); }
                }
                return;
            }
            int h = TabAt(e.Location);
            bool hc = h >= 0 && CloseRect(h).Contains(e.Location), hp = PlusRect.Contains(e.Location);
            if (h != hover || hc != hoverClose || hp != hoverPlus) { hover = h; hoverClose = hc; hoverPlus = hp; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (down >= 0) return;
            hover = -1; hoverClose = hoverPlus = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = TabAt(e.Location);
            if (e.Button != MouseButtons.Left || i < 0) return;
            if (CloseRect(i).Contains(e.Location)) return;   // closes on mouse up
            down = i; downAt = e.Location; dragging = detached = false;
            if (i != Current() && Picked != null) Picked(i);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int i = TabAt(e.Location);
            if (e.Button == MouseButtons.Left)
            {
                int was = down;
                bool drop = dragging && detached;
                down = -1; dragging = detached = false;
                Cursor = Cursors.Default;
                if (drop) { if (Dropped != null) Dropped(was, PointToScreen(e.Location)); }
                else if (was < 0 && i >= 0 && CloseRect(i).Contains(e.Location)) { if (Closed != null) Closed(i); }
                else if (was < 0 && PlusRect.Contains(e.Location)) { if (PlusClicked != null) PlusClicked(); }
            }
            else if (e.Button == MouseButtons.Middle && i >= 0) { if (Closed != null) Closed(i); }
            else if (e.Button == MouseButtons.Right && i >= 0) { if (MenuAt != null) MenuAt(i, PointToScreen(e.Location)); }
            Invalidate();
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left && TabAt(e.Location) < 0 && !PlusRect.Contains(e.Location) && PlusClicked != null) PlusClicked();
        }
    }

    // Tabs and pop-out windows (2.0 beta 7). Each pane keeps a list of open notes (Pane.Tabs); the pane still has one
    // editor, and switching tabs loads the note into it (remembering where you were: tabView). A note opens in one
    // place only: a tab of one pane, or a window of its own. A popped-out note is an ordinary Pane hosted in a
    // NoteWindow, so everything that works on the active pane (editor, titleBox, crumbs...) works there too.
    public partial class MainForm
    {
        readonly List<Pane> pops = new List<Pane>();
        readonly List<string> closedTabs = new List<string>();
        readonly Dictionary<string, TabView> tabView = new Dictionary<string, TabView>();
        bool newTabNext;      // the next GoToNote opens a tab (Ctrl+click on a link, the strip's +)
        ContextMenuStrip tabMenu;

        struct TabView { public int Start, Length; public Point Scroll; }

        IEnumerable<Pane> AllPanes
        {
            get
            {
                if (paneA != null) yield return paneA;
                if (paneB != null) yield return paneB;
                foreach (var p in pops) yield return p;
            }
        }

        bool PaneShown(Pane p) { return p != null && (p == paneA || p == paneB && SplitOpen || pops.Contains(p)); }

        IEnumerable<Pane> ShownPanes { get { return AllPanes.Where(PaneShown); } }

        /// The shown pane, other than the active one, that has n open as its note or as one of its tabs.
        Pane TabOwner(Note n)
        {
            if (n == null) return null;
            var a = Active;
            return ShownPanes.FirstOrDefault(p => p != a && (p.Note == n || p.Tabs.Contains(n)));
        }

        /// Makes a pane active and brings its window to the front.
        void GoToPane(Pane p)
        {
            Activate(p);
            var w = p.Window ?? (Form)this;
            if (w.WindowState == FormWindowState.Minimized) w.WindowState = FormWindowState.Normal;
            if (Form.ActiveForm != w && !OffScreen) w.Activate();
        }

        /// True for the off-screen test harnesses: new windows then stay off-screen too and never take the focus.
        bool OffScreen { get { return !Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(Bounds)); } }

        /// Commands from the sidebar and Home work in the main window, not a popped-out note.
        void MainPaneFirst()
        {
            if (Active.Window != null) Activate(paneA);
        }

        void BuildTabStrip(Pane p)
        {
            p.Strip = new TabStrip { Visible = false };
            p.Strip.Count = () => p.Tabs.Count;
            p.Strip.TitleAt = i => i < p.Tabs.Count ? p.Tabs[i].Title : "";
            p.Strip.IconAt = i => i < p.Tabs.Count ? p.Tabs[i].Icon : null;
            p.Strip.Current = () => { var n = NoteOf(p); return n == null ? -1 : p.Tabs.IndexOf(n); };
            p.Strip.Picked += i => SwitchTab(p, i);
            p.Strip.Closed += i => { if (i < p.Tabs.Count) RemoveTab(p, i, true); };
            p.Strip.Moved += (from, to) => MoveTab(p, from, to);
            p.Strip.Dropped += (i, pt) => { if (i >= 0 && i < p.Tabs.Count) DropTab(p, i, pt); };
            p.Strip.MenuAt += (i, pt) => ShowTabMenu(p, i, pt);
            p.Strip.PlusClicked += () => { Activate(p); newTabNext = true; QuickOpen(); newTabNext = false; };
        }

        /// The strip shows when a pane has two or more tabs.
        void SyncTabs(Pane p)
        {
            if (p == null || p.Strip == null) return;
            bool show = p.Window == null && p.Tabs.Count >= 2;
            if (p.Strip.Visible != show) p.Strip.Visible = show;
            p.Strip.Invalidate();
        }

        /// Called by LoadNote: the note becomes the pane's current tab (it takes over the current tab's place
        /// when it isn't a tab already, like following a link in a browser).
        void TakeTab(Pane p, Note n)
        {
            if (n == null || p.Window != null) return;
            int i = p.Tabs.IndexOf(n);
            if (i >= 0) { p.Cur = i; return; }
            if (p.Cur >= 0 && p.Cur < p.Tabs.Count) p.Tabs[p.Cur] = n;
            else
            {
                int at = p.Slot >= 0 ? Math.Min(p.Slot, p.Tabs.Count) : p.Tabs.Count;
                p.Tabs.Insert(at, n);
                p.Cur = at;
            }
            p.Slot = -1;
        }

        void OpenInNewTab(Note n)
        {
            if (n == null || data.SubjectOf(n) == null) return;
            var owner = TabOwner(n);
            if (owner != null) { GoToPane(owner); if (curNote != n) SelectNote(n); return; }
            MainPaneFirst();
            var p = Active;
            if (n == curNote && !OnHome) { editor.Focus(); return; }
            SaveCurrent();
            if (!p.Tabs.Contains(n))
            {
                if (p.Tabs.Count == 0 && curNote != null) p.Tabs.Add(curNote);
                int cur = curNote == null ? -1 : p.Tabs.IndexOf(curNote);
                int at = cur >= 0 ? cur + 1 : p.Tabs.Count;
                p.Tabs.Insert(Math.Min(at, p.Tabs.Count), n);
            }
            if (OnHome) Pages.Crossfade(this, () => SelectNote(n)); else Pages.Swap(this, () => SelectNote(n));
            editor.Focus();
        }

        void SwitchTab(Pane p, int i)
        {
            if (i < 0 || i >= p.Tabs.Count) return;
            if (p != Active) Activate(p);
            var n = p.Tabs[i];
            if (n == curNote && !OnHome) return;
            SaveCurrent();
            if (OnHome) Pages.Crossfade(this, () => SelectNote(n)); else Pages.Swap(this, () => SelectNote(n));
        }

        void CycleTab(int dir)
        {
            var p = Active;
            if (p.Window != null || p.Tabs.Count < 2) return;
            int i = curNote == null ? -1 : p.Tabs.IndexOf(curNote);
            if (i < 0) i = dir > 0 ? -1 : 0;
            SwitchTab(p, ((i + dir) % p.Tabs.Count + p.Tabs.Count) % p.Tabs.Count);
        }

        void MoveTab(Pane p, int from, int to)
        {
            if (from == to || from < 0 || to < 0 || from >= p.Tabs.Count || to >= p.Tabs.Count) return;
            var n = p.Tabs[from];
            var cur = p.Cur >= 0 && p.Cur < p.Tabs.Count ? p.Tabs[p.Cur] : null;
            p.Tabs.RemoveAt(from);
            p.Tabs.Insert(to, n);
            if (cur != null) p.Cur = p.Tabs.IndexOf(cur);
            p.Strip.Invalidate();
        }

        /// Closes a tab. When it's the note on screen, the tab next to it opens (or the pane empties; the right
        /// pane of split view closes). remember: Ctrl+Shift+T can bring it back.
        void RemoveTab(Pane p, int i, bool remember)
        {
            if (i < 0 || i >= p.Tabs.Count) return;
            var n = p.Tabs[i];
            if (remember) RememberClosed(n);
            if (NoteOf(p) != n)
            {
                p.Tabs.RemoveAt(i);
                if (p.Cur > i) p.Cur--; else if (p.Cur == i) p.Cur = -1;
                SyncTabs(p);
                return;
            }
            if (p != Active) Activate(p);
            SaveCurrent();
            CommitRename();
            p.Tabs.RemoveAt(i);
            p.Cur = -1;
            if (p.Tabs.Count > 0)
            {
                var next = p.Tabs[Math.Min(i, p.Tabs.Count - 1)];
                Pages.Swap(this, () => SelectNote(next));
            }
            else if (p == paneB) CloseSplit();
            else Pages.Swap(this, () => { LoadNote(null); SyncTabs(p); });
        }

        void RememberClosed(Note n)
        {
            closedTabs.Remove(n.Id);
            closedTabs.Add(n.Id);
            if (closedTabs.Count > 25) closedTabs.RemoveAt(0);
        }

        /// Ctrl+W: closes the current tab, or the popped-out window.
        void CloseCurrentTab()
        {
            var p = Active;
            if (p.Window != null) { p.Window.Close(); return; }
            int i = curNote == null ? -1 : p.Tabs.IndexOf(curNote);
            if (i >= 0) RemoveTab(p, i, true);
            else if (p == paneB) CloseSplit();
        }

        /// Ctrl+Shift+T: opens the tab closed last.
        void ReopenTab()
        {
            while (closedTabs.Count > 0)
            {
                string id = closedTabs[closedTabs.Count - 1];
                closedTabs.RemoveAt(closedTabs.Count - 1);
                var n = FindNote(id);
                if (n != null) { OpenInNewTab(n); return; }
            }
        }

        Note FindNote(string id)
        {
            if (id == null) return null;
            foreach (var s in data.Subjects)
                foreach (var n in s.Notes)
                    if (n.Id == id) return n;
            return null;
        }

        void CloseOtherTabs(Pane p, int keep)
        {
            if (keep < 0 || keep >= p.Tabs.Count) return;
            var k = p.Tabs[keep];
            if (NoteOf(p) != k) SwitchTab(p, keep);
            foreach (var n in p.Tabs.Where(x => x != k).ToList()) RememberClosed(n);
            p.Tabs.RemoveAll(x => x != k);
            p.Cur = 0;
            SyncTabs(p);
        }

        /// A tab let go outside its strip: onto the other side of split view, the right part of the editor (opens
        /// split view with it) or outside the window (pops it out).
        void DropTab(Pane src, int i, Point screen)
        {
            var n = src.Tabs[i];
            if (SplitOpen)
            {
                var dst = src == paneA ? paneB : paneA;
                if (dst.Host.RectangleToScreen(dst.Host.ClientRectangle).Contains(screen)) { MoveTabTo(src, i, dst); return; }
            }
            else if (src == paneA && src.Tabs.Count > 1)
            {
                var eh = editorHost.RectangleToScreen(editorHost.ClientRectangle);
                if (eh.Contains(screen) && screen.X > eh.Left + eh.Width * 2 / 3) { MoveTabTo(src, i, null); return; }
            }
            if (!RectangleToScreen(ClientRectangle).Contains(screen)) PopOut(n, screen);
        }

        /// Moves a tab to another pane; dst null opens split view with it.
        void MoveTabTo(Pane src, int i, Pane dst)
        {
            var n = src.Tabs[i];
            RemoveTab(src, i, false);
            if (dst == null || dst == paneB && !SplitOpen) { OpenSplit(n); return; }
            Activate(dst);
            OpenInNewTab(n);
        }

        void ShowTabMenu(Pane p, int i, Point screen)
        {
            if (i < 0 || i >= p.Tabs.Count) return;
            var n = p.Tabs[i];
            DisposeMenu(tabMenu);
            tabMenu = new ContextMenuStrip();
            tabMenu.Items.Add(MenuItem("Close tab", () => RemoveTab(p, p.Tabs.IndexOf(n), true), "Ctrl+W", true, ""));
            tabMenu.Items.Add(MenuItem("Close other tabs", () => CloseOtherTabs(p, p.Tabs.IndexOf(n)), null, p.Tabs.Count > 1, ""));
            tabMenu.Items.Add(MenuItem("Reopen closed tab", ReopenTab, "Ctrl+Shift+T", closedTabs.Count > 0, ""));
            tabMenu.Items.Add(new ToolStripSeparator());
            if (SplitOpen)
                tabMenu.Items.Add(MenuItem(p == paneA ? "Move to the right side" : "Move to the left side", () => { int k = p.Tabs.IndexOf(n); if (k >= 0) MoveTabTo(p, k, p == paneA ? paneB : paneA); }, null, true, ""));
            else
                tabMenu.Items.Add(MenuItem("Open in split view", () => { int k = p.Tabs.IndexOf(n); if (k >= 0) MoveTabTo(p, k, null); }, null, p.Tabs.Count > 1, ""));
            tabMenu.Items.Add(MenuItem("Open in new window", () => PopOut(n, Point.Empty), "Ctrl+Shift+W", true, ""));
            Theme.Apply(tabMenu);
            GiveIcons(tabMenu);
            tabMenu.Show(screen);
        }

        // ── remembering where you were in each note ──

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref Point p);

        void RememberView()
        {
            if (curNote == null || loading || !editor.IsHandleCreated || !editor.Visible) return;
            var pt = Point.Empty;
            SendMessage(editor.Handle, 0x4DD /* EM_GETSCROLLPOS */, IntPtr.Zero, ref pt);
            tabView[curNote.Id] = new TabView { Start = editor.SelectionStart, Length = editor.SelectionLength, Scroll = pt };
        }

        void RestoreView(Note n)
        {
            TabView v;
            if (n == null || !tabView.TryGetValue(n.Id, out v) || !editor.IsHandleCreated) return;
            int len = editor.TextLength;
            if (v.Start > len) return;
            editor.Select(v.Start, Math.Min(v.Length, len - v.Start));
            var pt = v.Scroll;
            SendMessage(editor.Handle, 0x4DE /* EM_SETSCROLLPOS */, IntPtr.Zero, ref pt);
        }

        // ── keeping tabs across restarts ──

        void RestoreTabs()
        {
            var ids = data.Settings.Tabs;
            if (ids == null || ids.Count < 2) return;
            var notes = ids.Select(FindNote).Where(n => n != null).Distinct().ToList();
            if (notes.Count < 2) return;
            paneA.Tabs.Clear();
            paneA.Tabs.AddRange(notes);
            paneA.Cur = -1;
        }

        void SaveTabs()
        {
            data.Settings.Tabs = paneA != null && paneA.Tabs.Count > 1 ? paneA.Tabs.Select(n => n.Id).ToList() : null;
        }

        /// Restore and reset replace every note: tabs and windows let go of the old ones.
        void ForgetAllTabs()
        {
            MainPaneFirst();
            foreach (var p in pops.ToList()) { p.Note = null; p.Window.Close(); }
            CloseSplit();
            paneA.Tabs.Clear();
            paneA.Cur = -1;
            paneA.Slot = -1;
            closedTabs.Clear();
            tabView.Clear();
            SyncTabs(paneA);
        }

        /// A note was deleted: every tab and window lets go of it.
        void ForgetInPanes(Note n)
        {
            closedTabs.Remove(n.Id);
            tabView.Remove(n.Id);
            foreach (var p in AllPanes.ToList())
            {
                int i = p.Tabs.IndexOf(n);
                if (i >= 0)
                {
                    p.Tabs.RemoveAt(i);
                    if (p.Cur == i) { p.Cur = -1; p.Slot = i; }
                    else if (p.Cur > i) p.Cur--;
                    SyncTabs(p);
                }
                if (p.Window != null && NoteOf(p) == n)
                {
                    var pop = p;
                    if (pop == Active) { dirty = false; curNote = null; }
                    pop.Note = null;
                    if (pop == Active) Activate(paneA);
                    BeginInvoke((Action)(() => { if (!pop.Window.IsDisposed) pop.Window.Close(); }));
                }
                else if (p == paneB && SplitOpen && p != Active && p.Note == n)
                {
                    p.Note = null; loading = true; p.Editor.Clear(); loading = false; ShowEmpty(p);
                }
            }
        }

        // ── pop-out windows ──

        /// Opens a note in a window of its own. at: where the window goes (a dropped tab), or empty.
        void PopOut(Note n, Point at)
        {
            if (n == null || data.SubjectOf(n) == null) return;
            var shown = pops.FirstOrDefault(x => NoteOf(x) == n);
            if (shown != null) { GoToPane(shown); return; }
            // take it out of the tab or pane it's in first
            foreach (var p in new[] { paneA, paneB })
            {
                if (p == null) continue;
                int i = p.Tabs.IndexOf(n);
                if (i >= 0) RemoveTab(p, i, false);
                else if (NoteOf(p) == n && PaneShown(p))
                {
                    if (p == paneB) CloseSplit();
                    else { if (p != Active) Activate(p); SaveCurrent(); Pages.Swap(this, () => LoadNote(null)); }
                }
            }
            SaveCurrent();
            var pane = CreatePane();
            var w = new NoteWindow(this, pane);
            pane.Window = w;
            pops.Add(pane);
            float k = Theme.Scale(this);
            var size = new Size((int)(880 * k), Math.Min(Height, (int)(920 * k)));
            var wa = Screen.FromPoint(at == Point.Empty ? Location : at).WorkingArea;
            var loc = at == Point.Empty ? new Point(Left + (int)(60 * k), Top + (int)(40 * k)) : new Point(at.X - size.Width / 2, at.Y - (int)(20 * k));
            if (!OffScreen)
            {
                loc.X = Math.Max(wa.Left, Math.Min(loc.X, wa.Right - size.Width));
                loc.Y = Math.Max(wa.Top, Math.Min(loc.Y, wa.Bottom - size.Height));
            }
            w.Bounds = new Rectangle(loc, size);
            w.Controls.Add(pane.Host);
            Theme.Apply(w);
            pane.Host.Padding = new Padding(0, (int)(12 * k), 0, 0);
            pane.Note = n;
            w.Show();
            Activate(pane);
            curNote = null;          // nothing to remember or save yet: LoadNote fills the new editor
            LoadNote(n);
            LayoutPane(pane, pane.Host.ClientSize.Width);
            editor.Focus();
        }

        void PopOutCurrent()
        {
            if (curNote != null && Active.Window == null) PopOut(curNote, Point.Empty);
        }

        void ClosingPop(Pane p)
        {
            if (Active == p) Activate(paneA);
            p.Note = null;
            pops.Remove(p);
            // shared controls that may sit in the window go back before it's disposed
            if (find != null && find.Parent == p.Host) p.Host.Controls.Remove(find);
            if (blockBar != null && blockBar.Parent == p.Host) { p.Host.Controls.Remove(blockBar); blockBar.Visible = false; }
            if (tools.Parent == p.Crumbs) { p.Crumbs.Controls.Remove(tools); Active.Crumbs.Tools = tools; }
        }

        /// Keys pressed in a popped-out window run the main window's menu commands.
        bool RouteKey(Keys k)
        {
            if (Pages.Busy) return false;
            var it = FindShortcut(menu.Items, k);
            if (it != null) { if (it.Enabled) it.PerformClick(); return true; }
            if (k == (Keys.Control | Keys.Shift | Keys.G)) { OpenFind(true); return true; }
            return false;
        }

        static ToolStripMenuItem FindShortcut(ToolStripItemCollection items, Keys k)
        {
            foreach (ToolStripItem i in items)
            {
                var mi = i as ToolStripMenuItem;
                if (mi == null) continue;
                if (mi.ShortcutKeys == k) return mi;
                var sub = FindShortcut(mi.DropDownItems, k);
                if (sub != null) return sub;
            }
            return null;
        }

        /// A note in a window of its own: the one exception to "no separate windows".
        sealed class NoteWindow : Form
        {
            readonly MainForm main;
            readonly Pane pane;

            protected override bool ShowWithoutActivation { get { return main.OffScreen; } }

            public NoteWindow(MainForm main, Pane pane)
            {
                this.main = main;
                this.pane = pane;
                Text = "Study Notes";
                Icon = main.Icon;
                StartPosition = FormStartPosition.Manual;
                MinimumSize = new Size(420, 320);
                KeyPreview = false;
                Activated += (s, e) => { if (!Pages.Busy && main.pops.Contains(pane)) main.Activate(pane); };
                FormClosing += (s, e) => main.ClosingPop(pane);
                Resize += (s, e) => { if (main.pops.Contains(pane)) main.LayoutPane(pane, pane.Host.ClientSize.Width); };
                HandleCreated += (s, e) => Theme.StyleWindow(this);
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (main.RouteKey(keyData)) return true;
                return base.ProcessCmdKey(ref msg, keyData);
            }
        }

        void UpdatePopTitle()
        {
            var p = Active;
            if (p.Window != null && curNote != null) p.Window.Text = curNote.Title + " - Study Notes";
        }
    }
}
