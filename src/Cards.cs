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
        public bool IsReverse;  // asks answer -> term (made from a term :: answer line)
        public bool TwoWay;     // the line was written "term ::: answer": always asked both ways
        public bool IsExplain;  // "Explain: question", answered by the text under it in the note
        public string Line;     // the note line the card comes from, trimmed (for editing); null for picture cards
        public PictureCardSet Pic;  // a picture card: the picture's boxes, and the one asked
        public PictureMask Mask;
        public bool IsPicture { get { return Pic != null; } }
        string key;
        public string Key
        {
            get
            {
                if (key != null) return key;
                if (IsPicture) return key = Subject.Id + "|pic|" + Mask.Id;
                if (IsExplain) return key = Subject.Id + "|explain|" + Cards.Normalize(Front);
                if (IsReverse) return key = Subject.Id + "|" + Cards.Normalize(Back) + "|rev";
                return key = Subject.Id + "|" + Cards.Normalize(Front) + (IsCloze ? "|" + Cards.Normalize(Back) : "");
            }
        }
    }

    public static class Cards
    {
        static readonly Regex ClozeRx = new Regex(@"\{\{(.+?)\}\}");
        public static readonly char[] BulletChars = { '-', '*', '•', '·', '●', '◦', '☐', '☑', '\u25B8', '\t', ' ' }; // ☐/☑: checklist boxes, ▸: a toggle
        static readonly Regex ExplainRx = new Regex(@"^explain( it)?\s*:\s*(.+)$", RegexOptions.IgnoreCase);

        /// A card forgotten this many times is a leech; Review warns then and every 4 lapses after.
        public const int LeechAt = 8;

        /// Set from Settings.ReverseCards: every term :: answer card is also asked backwards.
        public static bool ReverseAll;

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
        sealed class Parsed { public string Text; public Subject Subject; public List<Card> All, Shown; public bool ShownReverse; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Note, Parsed> parsed =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Note, Parsed>();

        /// Lines "front :: back" become cards; lines with {{hidden}} become fill-in-the-blank cards;
        /// "Explain: question" lines become explain cards.
        public static List<Card> Extract(AppData data, Subject only = null)
        {
            ReverseAll = data.Settings.ReverseCards;
            var list = new List<Card>();
            foreach (var s in data.Subjects)
            {
                if (only != null && s != only) continue;
                foreach (var n in s.Notes) list.AddRange(Of(s, n));
            }
            return list;
        }

        /// Parse the note's cards again next time (its picture cards changed).
        public static void Forget(Note n) { parsed.Remove(n); }

        /// The cards in one note (backwards ones only when ReverseAll or the line asks for them).
        public static List<Card> Of(Subject s, Note n)
        {
            string text = n.PlainText ?? "";
            Parsed p;
            if (parsed.TryGetValue(n, out p))
            {
                if (p.Subject == s && (ReferenceEquals(p.Text, text) || p.Text == text)) p.Text = text;
                else { parsed.Remove(n); p = null; }
            }
            if (p == null)
            {
                p = new Parsed { Text = text, Subject = s, All = Parse(s, n, text) };
                parsed.Add(n, p);
            }
            if (p.Shown == null || p.ShownReverse != ReverseAll)
            {
                p.Shown = p.All.Where(c => !c.IsReverse || c.TwoWay || ReverseAll).ToList();
                p.ShownReverse = ReverseAll;
            }
            return p.Shown;
        }

        static List<Card> Parse(Subject s, Note n, string text)
        {
            var list = new List<Card>();
            var seen = new HashSet<string>();
            var lines = text.Replace("\r", "").Split('\n');
            for (int li = 0; li < lines.Length; li++)
            {
                string raw = lines[li];
                string line = raw.Trim().TrimStart(BulletChars).Trim();
                if (line.Length == 0) continue;
                int i = line.IndexOf("::", StringComparison.Ordinal);
                if (i > 0 && i < line.Length - 2)
                {
                    bool two = line.Length > i + 2 && line[i + 2] == ':';
                    string f = StripLinks(StripCloze(line.Substring(0, i).Trim()));
                    string b = StripLinks(StripCloze(line.Substring(i + (two ? 3 : 2)).Trim()));
                    if (f.Length > 0 && b.Length > 0)
                    {
                        var c = new Card { Front = f, Back = b, Subject = s, Note = n, TwoWay = two, Line = raw.Trim() };
                        if (seen.Add(c.Key)) list.Add(c);
                        var r = new Card { Front = b, Back = f, Subject = s, Note = n, IsReverse = true, TwoWay = two, Line = raw.Trim() };
                        if (seen.Add(r.Key)) list.Add(r);
                    }
                    continue;
                }
                var ex = ExplainRx.Match(line);
                if (ex.Success)
                {
                    // the explanation is the text under the line, up to a blank line or the next card
                    var body = new List<string>();
                    for (int j = li + 1; j < lines.Length && body.Count < 15; j++)
                    {
                        string next = lines[j].Trim();
                        if (next.Length == 0 || next.Contains("::") || next.Contains("{{") || ExplainRx.IsMatch(next.TrimStart(BulletChars).Trim())) break;
                        body.Add(next);
                    }
                    var c = new Card
                    {
                        Front = StripLinks(ex.Groups[2].Value.Trim()), Back = body.Count > 0 ? StripLinks(string.Join("\n", body)) : "", Subject = s, Note = n,
                        IsExplain = true, Line = raw.Trim(),
                    };
                    if (c.Front.Length > 0 && seen.Add(c.Key)) list.Add(c);
                    continue;
                }
                if (line.IndexOf("{{", StringComparison.Ordinal) < 0) continue;
                foreach (Match m in ClozeRx.Matches(line))
                {
                    // blank out this cloze, reveal the others
                    string front = StripCloze(line.Substring(0, m.Index) + "_____" + line.Substring(m.Index + m.Length));
                    var c = new Card { Front = StripLinks(front), Back = StripLinks(m.Groups[1].Value.Trim()), Subject = s, Note = n, IsCloze = true, Line = raw.Trim() };
                    if (c.Back.Length > 0 && seen.Add(c.Key)) list.Add(c);
                }
            }
            if (n.PictureCards != null)
                foreach (var set in n.PictureCards)
                {
                    if (set.Missing || set.Masks == null) continue;
                    for (int mi = 0; mi < set.Masks.Count; mi++)
                    {
                        var m = set.Masks[mi];
                        if (string.IsNullOrEmpty(m.Id)) continue;
                        // the front names the picture, for the mistake journal and the card browser
                        var c = new Card { Front = "Picture in “" + n.Title + "”, box " + (mi + 1), Back = (m.Label ?? "").Trim(), Subject = s, Note = n, Pic = set, Mask = m };
                        if (seen.Add(c.Key)) list.Add(c);
                    }
                }
            return list;
        }

        /// Card text shows a link to a note as just the note's title.
        public static string StripLinks(string s) { return s.IndexOf("[[", StringComparison.Ordinal) < 0 ? s : MainForm.LinkRx.Replace(s, "$1"); }

        public static string StripCloze(string s) { return s.IndexOf("{{", StringComparison.Ordinal) < 0 ? s : ClozeRx.Replace(s, "$1"); }

        public static CardState State(AppData data, Card c, bool create)
        {
            return State(data, c.Key, create);
        }

        public static CardState State(AppData data, string k, bool create)
        {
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

        public static bool IsSuspended(AppData data, Card c) { var st = State(data, c, false); return st != null && st.Suspended; }

        public static bool IsBuried(AppData data, Card c)
        {
            var st = State(data, c, false);
            return st != null && !string.IsNullOrEmpty(st.BuriedUntil) && string.CompareOrdinal(st.BuriedUntil, Today()) > 0;
        }

        /// Not suspended or buried: the card can come up in Review, quizzes and exams.
        public static bool Active(AppData data, Card c)
        {
            var st = State(data, c, false);
            if (st == null) return true;
            return !st.Suspended && (string.IsNullOrEmpty(st.BuriedUntil) || string.CompareOrdinal(st.BuriedUntil, Today()) <= 0);
        }

        public static bool IsLeech(AppData data, Card c) { var st = State(data, c, false); return st != null && st.Lapses >= LeechAt; }

        public static bool IsDue(AppData data, Card c)
        {
            var st = State(data, c, false);
            if (st == null) return true; // new card
            if (st.Suspended || (!string.IsNullOrEmpty(st.BuriedUntil) && string.CompareOrdinal(st.BuriedUntil, Today()) > 0)) return false;
            if (string.IsNullOrEmpty(st.Due)) return true;
            return string.CompareOrdinal(st.Due, Today()) <= 0;
        }

        public static bool IsNew(AppData data, Card c) { var st = State(data, c, false); return st == null || st.Reps == 0 && st.Lapses == 0 && st.Interval == 0; }

        public static bool IsMastered(AppData data, Card c)
        {
            var st = State(data, c, false);
            return st != null && st.Interval >= 21;
        }

        /// New cards a day (Settings.NewCardsPerDay: 0 = 20, below 0 = no limit).
        public static int NewPerDay(AppData data)
        {
            int n = data.Settings.NewCardsPerDay;
            return n == 0 ? 20 : n < 0 ? int.MaxValue : n;
        }

        /// How many more new cards can be started today.
        public static int NewLeftToday(AppData data)
        {
            int limit = NewPerDay(data);
            return limit == int.MaxValue ? int.MaxValue : Math.Max(0, limit - data.Today().NewCards);
        }

        /// Cards to review now: due reviews, then new cards up to today's limit.
        public static int DueCount(AppData data, IEnumerable<Card> cards)
        {
            int reviews = 0, fresh = 0;
            foreach (var c in cards)
            {
                if (!IsDue(data, c)) continue;
                if (IsNew(data, c)) fresh++; else reviews++;
            }
            return reviews + Math.Min(fresh, NewLeftToday(data));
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
            st.BuriedUntil = null;
        }

        public static void Suspend(AppData data, Card c, bool on) { State(data, c, true).Suspended = on; }

        /// Leaves the card out until a later day (days = 1: until tomorrow); 0 unburies it.
        public static void Bury(AppData data, Card c, int days)
        {
            var st = State(data, c, days > 0);
            if (st != null) st.BuriedUntil = days > 0 ? DateTime.Today.AddDays(days).ToString("yyyy-MM-dd") : null;
        }

        /// Forgets everything about the card: it's new again.
        public static void Reset(AppData data, Card c)
        {
            var st = State(data, c, false);
            if (st == null) return;
            data.Cards.Remove(st);
            data.Index = null;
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

        static readonly HashSet<string> Stop = new HashSet<string>(
            ("about above across after again against also always another because been before being below between both came come could " +
             "does doing done down during each either even every from gets give given goes going have having here into kind like made " +
             "make makes many might more move moves much must need needs never often onto other part same says should since some such " +
             "take takes than that their them then there these they thing this those though through under until upon used uses using very " +
             "want were what when where which while will with within without would your " +
             "itself just more most only other over same should some such than that their them then there these they this those " +
             "through under until very were what when where which while will with would your").Split(' '));

        /// The key words of an explanation (4+ letters, not common words), and which the answer covers.
        /// A word counts when the answer has a word starting with the same 5 letters (cell/cells).
        public static void KeyWords(string answer, string explanation, out List<string> covered, out List<string> missing)
        {
            covered = new List<string>(); missing = new List<string>();
            var given = new HashSet<string>(Normalize(answer).Split(' ').Where(w => w.Length > 0).Select(Stem));
            foreach (var w in Normalize(explanation).Split(' ').Where(w => w.Length >= 4 && !Stop.Contains(w)).Distinct())
                if (given.Contains(Stem(w))) covered.Add(w); else missing.Add(w);
        }

        static string Stem(string w) { return w.Length > 5 ? w.Substring(0, 5) : w; }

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
