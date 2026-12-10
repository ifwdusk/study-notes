using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace StudyNotes
{
    public class Card
    {
        public string Front;
        public string Back;
        public Subject Subject;
        public Note Note;
        public bool IsCloze;
        string key;
        public string Key { get { return key ?? (key = Subject.Id + "|" + Cards.Normalize(Front) + (IsCloze ? "|" + Cards.Normalize(Back) : "")); } }
    }

    public static class Cards
    {
        static readonly Regex ClozeRx = new Regex(@"\{\{(.+?)\}\}");
        static readonly char[] BulletChars = { '-', '*', '•', '·', '●', '◦', '\u2610', '\u2611', '\t', ' ' }; // \u2610/\u2611: checklist boxes

        public static string Normalize(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            foreach (char c in s.ToLowerInvariant())
                if (char.IsLetterOrDigit(c)) sb.Append(c);
                else if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
            return sb.ToString().Trim();
        }

        // Each note's cards, kept until its text or subject changes: the status bar and the
        // note's info line ask for them after every edit, and only one note changes at a time.
        sealed class Parsed { public string Text; public Subject Subject; public List<Card> Cards; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Note, Parsed> parsed =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Note, Parsed>();

        /// Lines "front :: back" become cards; lines with {{hidden}} become fill-in-the-blank cards.
        public static List<Card> Extract(AppData data, Subject only = null)
        {
            var list = new List<Card>();
            foreach (var s in data.Subjects)
            {
                if (only != null && s != only) continue;
                foreach (var n in s.Notes) list.AddRange(Of(s, n));
            }
            return list;
        }

        /// The cards in one note.
        public static List<Card> Of(Subject s, Note n)
        {
            string text = n.PlainText ?? "";
            Parsed p;
            if (parsed.TryGetValue(n, out p))
            {
                if (p.Subject == s && (ReferenceEquals(p.Text, text) || p.Text == text)) { p.Text = text; return p.Cards; }
                parsed.Remove(n);
            }
            p = new Parsed { Text = text, Subject = s, Cards = Parse(s, n, text) };
            parsed.Add(n, p);
            return p.Cards;
        }

        static List<Card> Parse(Subject s, Note n, string text)
        {
            var list = new List<Card>();
            var seen = new HashSet<string>();
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim().TrimStart(BulletChars).Trim();
                if (line.Length == 0) continue;
                int i = line.IndexOf("::", StringComparison.Ordinal);
                if (i > 0 && i < line.Length - 2)
                {
                    string f = StripCloze(line.Substring(0, i).Trim());
                    string b = StripCloze(line.Substring(i + 2).Trim());
                    if (f.Length > 0 && b.Length > 0)
                    {
                        var c = new Card { Front = f, Back = b, Subject = s, Note = n };
                        if (seen.Add(c.Key)) list.Add(c);
                    }
                    continue;
                }
                if (line.IndexOf("{{", StringComparison.Ordinal) < 0) continue;
                foreach (Match m in ClozeRx.Matches(line))
                {
                    // blank out this cloze, reveal the others
                    string front = StripCloze(line.Substring(0, m.Index) + "_____" + line.Substring(m.Index + m.Length));
                    var c = new Card { Front = front, Back = m.Groups[1].Value.Trim(), Subject = s, Note = n, IsCloze = true };
                    if (c.Back.Length > 0 && seen.Add(c.Key)) list.Add(c);
                }
            }
            return list;
        }

        public static string StripCloze(string s) { return s.IndexOf("{{", StringComparison.Ordinal) < 0 ? s : ClozeRx.Replace(s, "$1"); }

        public static CardState State(AppData data, Card c, bool create)
        {
            string k = c.Key;
            if (data.Index == null || data.Index.Count != data.Cards.Count)
            {
                data.Index = new Dictionary<string, CardState>();
                foreach (var x in data.Cards) if (x.Key != null) data.Index[x.Key] = x;
                if (data.Index.Count != data.Cards.Count) // drop duplicates
                {
                    data.Cards = data.Index.Values.ToList();
                }
            }
            CardState st;
            data.Index.TryGetValue(k, out st);
            if (st == null && create)
            {
                st = new CardState { Key = k, Ease = 2.5, Due = Today() };
                data.Cards.Add(st);
                data.Index[k] = st;
            }
            return st;
        }

        static DateTime todayDate;
        static string todayText;
        public static string Today()
        {
            var d = DateTime.Today;
            if (d != todayDate || todayText == null) { todayText = d.ToString("yyyy-MM-dd"); todayDate = d; }
            return todayText;
        }

        public static bool IsDue(AppData data, Card c)
        {
            var st = State(data, c, false);
            if (st == null || string.IsNullOrEmpty(st.Due)) return true; // new card
            return string.CompareOrdinal(st.Due, Today()) <= 0;
        }

        public static bool IsNew(AppData data, Card c) { var st = State(data, c, false); return st == null || st.Reps == 0 && st.Lapses == 0 && st.Interval == 0; }

        public static bool IsMastered(AppData data, Card c)
        {
            var st = State(data, c, false);
            return st != null && st.Interval >= 21;
        }

        /// grade: 0 = Again, 1 = Hard, 2 = Good, 3 = Easy  (SM-2 style)
        public static void Grade(AppData data, Card c, int grade)
        {
            var st = State(data, c, true);
            if (st.Ease < 1.3) st.Ease = 2.5;
            int q = grade == 0 ? 1 : grade == 1 ? 3 : grade == 2 ? 4 : 5;
            if (grade == 0)
            {
                st.Reps = 0;
                st.Lapses++;
                st.Interval = 0;
            }
            else
            {
                if (st.Reps == 0) st.Interval = grade == 3 ? 4 : grade == 1 ? 1 : 1;
                else if (st.Reps == 1) st.Interval = grade == 3 ? 7 : grade == 1 ? 2 : 3;
                else
                {
                    double mult = grade == 1 ? 1.2 : grade == 2 ? st.Ease : st.Ease * 1.3;
                    st.Interval = Math.Max(st.Interval + 1, (int)Math.Round(Math.Max(1, st.Interval) * mult));
                }
                st.Reps++;
            }
            st.Ease = Math.Max(1.3, st.Ease + (0.1 - (5 - q) * (0.08 + (5 - q) * 0.02)));
            st.Due = DateTime.Today.AddDays(st.Interval).ToString("yyyy-MM-dd");
        }

        public static string NextIntervalText(AppData data, Card c, int grade)
        {
            var st = State(data, c, false);
            var copy = st == null ? new CardState { Ease = 2.5 } : new CardState { Ease = st.Ease, Interval = st.Interval, Reps = st.Reps, Lapses = st.Lapses };
            var tmp = new AppData();
            var fake = new CardState { Key = c.Key, Ease = copy.Ease, Interval = copy.Interval, Reps = copy.Reps, Lapses = copy.Lapses };
            tmp.Cards.Add(fake);
            Grade(tmp, c, grade);
            int d = fake.Interval;
            if (d == 0) return "again soon";
            if (d == 1) return "1 day";
            if (d < 31) return d + " days";
            if (d < 365) return Math.Round(d / 30.0, 1).ToString(CultureInfo.InvariantCulture) + " months";
            return Math.Round(d / 365.0, 1).ToString(CultureInfo.InvariantCulture) + " years";
        }

        public static bool AnswerMatches(string given, string expected, out bool close)
        {
            close = false;
            string a = Normalize(given), b = Normalize(expected);
            if (a.Length == 0) return false;
            if (a == b) return true;
            int dist = Levenshtein(a, b);
            int allowed = Math.Max(1, b.Length / 6);
            if (dist <= allowed) { close = true; return true; }
            return false;
        }

        static int Levenshtein(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }
    }
}
