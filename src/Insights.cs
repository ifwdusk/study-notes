using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;

namespace StudyNotes
{
    /// How well a group of flashcards (a note, a subject) is known.
    public class Mastery
    {
        public int Cards, Studied, Mastered, Due;
        public double Score;                       // 0..1, cards never studied count as 0
        public bool Started { get { return Studied > 0; } }
        public int Percent { get { return (int)Math.Round(Score * 100); } }
    }

    /// How ready a subject is for one exam.
    public class Readiness
    {
        public Subject Subject;
        public Exam Exam;
        public bool Known;                         // false when there are no cards and no review sessions yet
        public int Percent;
        public Mastery Cards;
        public int SessionsDone, SessionsDue;
    }

    /// Study totals per hour of the day over recent days.
    public class HourStats
    {
        public int[] Minutes = new int[24], Answers = new int[24], Correct = new int[24];
        public bool Any { get { return Minutes.Sum() > 0 || Answers.Sum() > 0; } }
    }

    /// Mastery, exam readiness and time-of-day figures for the Stats window, Calendar and status bar.
    public static class Insights
    {
        public const double Weak = 0.40, Strong = 0.75;

        /// 0..1 for how well a card is known, or null if it has never been studied.
        /// A card is fully known at a 21-day interval; overdue cards fade, a lapsed card counts 0.
        public static double? Strength(AppData d, Card c)
        {
            var st = global::StudyNotes.Cards.State(d, c, false);
            if (st == null || (st.Reps == 0 && st.Lapses == 0 && st.Interval == 0)) return null;
            if (st.Reps == 0) return 0;
            double s = Math.Min(1.0, st.Interval / 21.0);
            DateTime due;
            if (DateTime.TryParseExact(st.Due, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out due) && due < DateTime.Today)
            {
                int late = (DateTime.Today - due).Days;
                s *= Math.Max(0.5, 1 - late / (double)Math.Max(7, st.Interval * 2));
            }
            return s;
        }

        public static Mastery Of(AppData d, IEnumerable<Card> cards)
        {
            var m = new Mastery();
            double sum = 0;
            foreach (var c in cards)
            {
                m.Cards++;
                var s = Strength(d, c);
                if (s.HasValue) { m.Studied++; sum += s.Value; }
                if (global::StudyNotes.Cards.IsMastered(d, c)) m.Mastered++;
                if (global::StudyNotes.Cards.IsDue(d, c)) m.Due++;
            }
            m.Score = m.Cards == 0 ? 0 : sum / m.Cards;
            return m;
        }

        public static string Level(Mastery m)
        {
            if (!m.Started) return "Not started";
            return m.Score < Weak ? "Weak" : m.Score < Strong ? "Getting there" : "Strong";
        }

        /// Red, yellow or green for a mastery score; grey when nothing has been studied.
        public static Color Heat(Mastery m) { return m.Started ? Heat(m.Score) : Theme.Blend(Theme.Border, Theme.SubText, 0.7); }

        public static Color Heat(double score)
        {
            Color c = score < Weak ? Color.FromArgb(224, 86, 74) : score < Strong ? Color.FromArgb(236, 182, 48) : Color.FromArgb(64, 170, 104);
            return Theme.Dark ? Theme.Blend(c, Theme.Back, 0.8) : c;
        }

        // ── exam readiness ──

        /// Combines card mastery (75%) and review sessions done so far (25%), then takes off up to a
        /// quarter for cards waiting to be reviewed. Sessions from before the exam was added don't count.
        public static Readiness For(AppData d, Subject s, Exam e, List<Card> allCards)
        {
            var r = new Readiness { Subject = s, Exam = e, Cards = Of(d, allCards.Where(c => c.Subject == s)) };
            var added = Exam.ParseDay(e.Added) ?? DateTime.Today.AddDays(-7);
            foreach (var p in Planner.For(d, s, e))
            {
                if (p.Date < added) continue;
                bool counts = p.Date < DateTime.Today || (p.Date == DateTime.Today && p.Done);
                if (!counts) continue;
                r.SessionsDue++;
                if (p.Done) r.SessionsDone++;
            }
            bool hasCards = r.Cards.Cards > 0, hasPlan = r.SessionsDue > 0;
            r.Known = hasCards || hasPlan;
            if (!r.Known) return r;
            double plan = hasPlan ? r.SessionsDone / (double)r.SessionsDue : 0;
            double score = hasCards && hasPlan ? 0.75 * r.Cards.Score + 0.25 * plan : hasCards ? r.Cards.Score : plan;
            if (hasCards) score *= 1 - 0.25 * r.Cards.Due / (double)r.Cards.Cards;
            r.Percent = (int)Math.Round(Math.Max(0, Math.Min(1, score)) * 100);
            return r;
        }

        /// Readiness for every exam from today on, soonest first.
        public static List<Readiness> Upcoming(AppData d, List<Card> allCards)
        {
            var list = new List<Readiness>();
            foreach (var s in d.Subjects)
                foreach (var e in s.Exams ?? new List<Exam>())
                    if (e.When().HasValue && e.When().Value >= DateTime.Today) list.Add(For(d, s, e, allCards));
            return list.OrderBy(r => r.Exam.When().Value).ThenBy(r => r.Subject.Name).ToList();
        }

        // ── time of day ──

        public static HourStats Hours(AppData d, int days)
        {
            var h = new HourStats();
            var from = DateTime.Today.AddDays(-(days - 1));
            foreach (var l in d.Log)
            {
                var day = Exam.ParseDay(l.Date);
                if (!day.HasValue || day.Value < from) continue;
                for (int i = 0; i < 24; i++)
                {
                    if (l.HourMinutes != null && l.HourMinutes.Length == 24) h.Minutes[i] += l.HourMinutes[i];
                    if (l.HourAnswers != null && l.HourAnswers.Length == 24) h.Answers[i] += l.HourAnswers[i];
                    if (l.HourCorrect != null && l.HourCorrect.Length == 24) h.Correct[i] += l.HourCorrect[i];
                }
            }
            return h;
        }

        public static readonly string[] PeriodNames = { "Morning", "Afternoon", "Evening", "Night" };
        public static readonly string[] PeriodHours = { "5 am to noon", "noon to 5 pm", "5 pm to 9 pm", "9 pm to 5 am" };

        public static int PeriodOf(int hour) { return hour >= 5 && hour < 12 ? 0 : hour >= 12 && hour < 17 ? 1 : hour >= 17 && hour < 21 ? 2 : 3; }

        /// Minutes, answers and right answers per period (morning, afternoon, evening, night).
        public static int[,] Periods(HourStats h)
        {
            var p = new int[4, 3];
            for (int i = 0; i < 24; i++)
            {
                int k = PeriodOf(i);
                p[k, 0] += h.Minutes[i]; p[k, 1] += h.Answers[i]; p[k, 2] += h.Correct[i];
            }
            return p;
        }

        public const int MinAnswers = 10; // fewer answers than this say nothing about accuracy

        /// One or two sentences about when the user studies most and best.
        public static string Summary(HourStats h)
        {
            if (!h.Any) return "Study times are recorded from version 1.5 on. Come back after a few study sessions or reviews.";
            var p = Periods(h);
            int most = Enumerable.Range(0, 4).OrderByDescending(k => p[k, 0]).First();
            int peak = Enumerable.Range(0, 24).Where(i => PeriodOf(i) == most).OrderByDescending(i => h.Minutes[i]).First();
            var parts = new List<string>();
            if (p[most, 0] > 0) parts.Add("You study most in the " + PeriodNames[most].ToLowerInvariant() + ", especially around " + HourText(peak) + ".");
            var scored = Enumerable.Range(0, 4).Where(k => p[k, 1] >= MinAnswers).ToList();
            if (scored.Count >= 2)
            {
                // compare only parts of the day with enough answers to mean something
                int total = scored.Sum(k => p[k, 1]), right = scored.Sum(k => p[k, 2]);
                int best = scored.OrderByDescending(k => p[k, 2] / (double)p[k, 1]).First();
                int pct = 100 * p[best, 2] / p[best, 1], overall = 100 * right / total;
                parts.Add(pct - overall >= 5
                    ? "Your answers are most accurate in the " + PeriodNames[best].ToLowerInvariant() + " (" + pct + "% right, against " + overall + "% overall), so that's a good time for hard topics."
                    : "Your accuracy is about the same at the times you study (" + overall + "% right).");
            }
            else parts.Add("After " + MinAnswers + " or more flashcard or quiz answers in at least two parts of the day, this shows when your answers are most accurate.");
            return string.Join(" ", parts);
        }

        public static string HourText(int hour)
        {
            int h12 = hour % 12 == 0 ? 12 : hour % 12;
            return h12 + (hour < 12 ? " am" : " pm");
        }
    }
}
