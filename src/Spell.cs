using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text.RegularExpressions;

namespace StudyNotes
{
    /// Spell checking with Windows' own spell checker (Windows 8 and later), plus the words the
    /// user added to the app's dictionary (AppData.Dictionary, which travels with backups).
    /// Words the user adds aren't written to Windows' dictionary, so other apps aren't affected.
    public static class Spelling
    {
        [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISpellCheckerFactory
        {
            IEnumString SupportedLanguages { get; }
            int IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
            ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
        }

        [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISpellChecker
        {
            string LanguageTag { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
            IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
            IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
            void Add([MarshalAs(UnmanagedType.LPWStr)] string word);
            void Ignore([MarshalAs(UnmanagedType.LPWStr)] string word);
        }

        [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumSpellingError
        {
            [PreserveSig] int Next(out ISpellingError value);
        }

        [ComImport, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISpellingError
        {
            uint StartIndex { get; }
            uint Length { get; }
            int CorrectiveAction { get; }
        }

        static ISpellChecker checker;
        static bool tried;
        static readonly Dictionary<string, bool> cache = new Dictionary<string, bool>(StringComparer.Ordinal);
        static readonly HashSet<string> own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static bool Available { get { return Checker != null; } }

        static ISpellChecker Checker
        {
            get
            {
                if (tried) return checker;
                tried = true;
                try
                {
                    var type = Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC"), false);
                    if (type == null) return null;
                    var f = (ISpellCheckerFactory)Activator.CreateInstance(type);
                    foreach (var tag in new[] { CultureInfo.CurrentCulture.Name, CultureInfo.CurrentUICulture.Name, "en-US", "en-GB" })
                        if (!string.IsNullOrEmpty(tag) && f.IsSupported(tag) != 0) { checker = f.CreateSpellChecker(tag); break; }
                }
                catch { checker = null; }
                return checker;
            }
        }

        public static void SetDictionary(IEnumerable<string> words)
        {
            own.Clear();
            foreach (var w in words) if (!string.IsNullOrWhiteSpace(w)) own.Add(w.Trim());
        }

        public static bool IsWrong(string word)
        {
            if (own.Contains(word) || ignored.Contains(word)) return false;
            bool wrong;
            if (cache.TryGetValue(word, out wrong)) return wrong;
            wrong = false;
            var c = Checker;
            if (c != null)
            {
                try
                {
                    var errors = c.Check(word);
                    ISpellingError err;
                    while (errors.Next(out err) == 0)
                    {
                        if (err.CorrectiveAction != 3 /* delete: a repeated word */) wrong = true;
                        Marshal.ReleaseComObject(err);
                    }
                    Marshal.ReleaseComObject(errors);
                }
                catch { wrong = false; }
            }
            if (cache.Count > 20000) cache.Clear();
            cache[word] = wrong;
            return wrong;
        }

        public static List<string> Suggest(string word)
        {
            var list = new List<string>();
            var c = Checker;
            if (c == null) return list;
            try
            {
                var e = c.Suggest(word);
                var one = new string[1];
                while (list.Count < 8 && e.Next(1, one, IntPtr.Zero) == 0) list.Add(one[0]);
                Marshal.ReleaseComObject(e);
            }
            catch { }
            return list;
        }

        public static void Ignore(string word) { ignored.Add(word); }

        static readonly Regex WordRx = new Regex(@"[\p{L}][\p{L}'’]*[\p{L}]|[\p{L}]", RegexOptions.Compiled);

        /// The words worth checking in t[from..to): no tags, links, maths commands, numbers or
        /// all-capital abbreviations. Item1 = start, Item2 = end.
        public static IEnumerable<Tuple<int, int>> Words(string t, int from, int to)
        {
            from = Math.Max(0, from);
            to = Math.Min(t.Length, to);
            // widen to whole words
            while (from > 0 && !char.IsWhiteSpace(t[from - 1])) from--;
            while (to < t.Length && !char.IsWhiteSpace(t[to])) to++;
            if (to <= from) yield break;
            string part = t.Substring(from, to - from);
            foreach (Match m in WordRx.Matches(part))
            {
                int a = from + m.Index, b = a + m.Length;
                string w = m.Value;
                if (w.Length < 2) continue;
                char before = a > 0 ? t[a - 1] : ' ', after = b < t.Length ? t[b] : ' ';
                if (before == '#' || before == '@' || before == '\\' || before == '/' || before == '_' || char.IsDigit(before) || char.IsDigit(after) || after == '_') continue;
                if (after == '.' && b + 1 < t.Length && char.IsLetter(t[b + 1])) continue;     // a web address
                if (after == '/' || after == '@' || before == '.' && a >= 2 && char.IsLetter(t[a - 2])) continue;
                if (w.All(ch => !char.IsLower(ch))) continue;                                // NASA, DNA
                if (w.Skip(1).Any(char.IsUpper) && !w.Skip(1).All(char.IsUpper)) continue;    // iPhone, McDonald
                yield return Tuple.Create(a, b);
            }
        }
    }

    public partial class MainForm
    {
        void InitSpelling()
        {
            Spelling.SetDictionary(data.Dictionary);
        }

        bool SpellOn { get { return !data.Settings.NoSpellCheck && Spelling.Available; } }

        /// The misspelt word at a character position: start, end and the word; null if none.
        Tuple<int, int, string> MisspeltAt(int pos)
        {
            if (!SpellOn || curNote == null) return null;
            string t = EditorRaw;
            foreach (var w in Spelling.Words(t, pos, pos + 1))
            {
                if (pos < w.Item1 || pos > w.Item2) continue;
                string word = t.Substring(w.Item1, w.Item2 - w.Item1).Trim('\'', '’');
                if (Spelling.IsWrong(word)) return Tuple.Create(w.Item1, w.Item1 + word.Length, word);
            }
            return null;
        }

        void ReplaceWord(int a, int b, string with)
        {
            editor.Select(a, b - a);
            editor.SelectedText = with;
            MarkDirty();
        }

        void AddToDictionary(string word)
        {
            if (!data.Dictionary.Contains(word, StringComparer.OrdinalIgnoreCase)) data.Dictionary.Add(word);
            Spelling.SetDictionary(data.Dictionary);
            Storage.Save(data);
            editor.Invalidate();
        }

        void ToggleSpelling()
        {
            data.Settings.NoSpellCheck = !data.Settings.NoSpellCheck;
            Storage.Save(data);
            editor.Invalidate();
        }

        /// Wavy lines under the misspelt words on screen (not the one being typed).
        void PaintSpelling(Graphics g)
        {
            if (!SpellOn) return;
            string t = EditorRaw;
            if (t.Length == 0) return;
            int from = editor.FirstVisibleChar, to = Math.Min(t.Length, editor.LastVisibleChar + 1);
            int caret = editor.SelectionStart;
            float k = Theme.Scale(this);
            int drawn = 0;
            using (var pen = new Pen(Theme.Bad, Math.Max(1f, 1.1f * k)))
            {
                foreach (var w in Spelling.Words(t, from, to))
                {
                    if (caret >= w.Item1 && caret <= w.Item2 && editor.Focused) continue;
                    string word = t.Substring(w.Item1, w.Item2 - w.Item1).Trim('\'', '’');
                    if (!Spelling.IsWrong(word)) continue;
                    foreach (var r in RangeRects(w.Item1, w.Item1 + word.Length)) Squiggle(g, pen, r.Left + 1, r.Right - 2, r.Bottom - (int)(2 * k), k);
                    if (++drawn > 300) break;
                }
            }
        }

        static void Squiggle(Graphics g, Pen pen, int x1, int x2, int y, float k)
        {
            if (x2 <= x1) return;
            float step = 2.2f * k, amp = 1.3f * k;
            var pts = new List<PointF>();
            bool up = true;
            for (float x = x1; x <= x2; x += step) { pts.Add(new PointF(x, y + (up ? -amp : amp))); up = !up; }
            if (pts.Count >= 2) g.DrawLines(pen, pts.ToArray());
        }
    }
}
