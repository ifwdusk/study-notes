using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// Ready-made note layouts: Cornell notes, lab report, essay plan, vocabulary list, chapter summary.
    public static class Templates
    {
        public static readonly string[] Names = { "Cornell notes", "Lab report", "Essay plan", "Vocabulary list", "Chapter summary" };
        public static readonly string[] Hints =
        {
            "Cues on the left, notes on the right, summary below",
            "Aim, hypothesis, method, results table, conclusion",
            "Thesis and point, evidence, explain paragraphs",
            "Words and meanings that become flashcards",
            "Key ideas, key terms, questions and a summary",
        };

        const int Width = 9000;
        static readonly string Box = "☐ ";

        public static void Build(int which, NoteBuilder nb)
        {
            string today = DateTime.Today.ToString("d MMMM yyyy");
            switch (which)
            {
                case 0: // Cornell notes
                    nb.Paragraph("Topic:   ·   Date: " + today);
                    nb.Block(Blocks.Table(2, 7, Width, new List<string[]> { new[] { "Cues and questions", "Notes" } }, new[] { 0.33f, 0.67f }));
                    nb.Paragraph("Summary", NoteBuilder.Heading2);
                    nb.Block(Blocks.Callout(0, "Sum up the main ideas in two or three sentences, in your own words.", Width));
                    break;
                case 1: // Lab report
                    nb.Paragraph("Date: " + today);
                    nb.Paragraph("Aim", NoteBuilder.Heading2);
                    nb.Paragraph("What are you trying to find out?");
                    nb.Paragraph("Hypothesis", NoteBuilder.Heading2);
                    nb.Paragraph("What do you think will happen, and why?");
                    nb.Paragraph("Variables", NoteBuilder.Heading2);
                    nb.Paragraph("Independent (what you change): ", NoteBuilder.Bullet);
                    nb.Paragraph("Dependent (what you measure): ", NoteBuilder.Bullet);
                    nb.Paragraph("Controlled (what you keep the same): ", NoteBuilder.Bullet);
                    nb.Paragraph("Equipment", NoteBuilder.Heading2);
                    nb.Paragraph(Box + " ");
                    nb.Paragraph("Method", NoteBuilder.Heading2);
                    nb.Paragraph("1. ");
                    nb.Paragraph("2. ");
                    nb.Paragraph("3. ");
                    nb.Paragraph("Results", NoteBuilder.Heading2);
                    nb.Block(Blocks.Table(3, 5, Width, new List<string[]> { new[] { "Trial", "Measurement", "Notes" }, new[] { "1", "", "" }, new[] { "2", "", "" }, new[] { "3", "", "" } }));
                    nb.Paragraph("Analysis", NoteBuilder.Heading2);
                    nb.Paragraph("What pattern do the results show?");
                    nb.Paragraph("Conclusion", NoteBuilder.Heading2);
                    nb.Block(Blocks.Callout(2, "Say whether the results support your hypothesis, and suggest one way to improve the experiment.", Width));
                    break;
                case 2: // Essay plan
                    nb.Paragraph("Question", NoteBuilder.Heading2);
                    nb.Paragraph("Write the essay question here.");
                    nb.Paragraph("Thesis", NoteBuilder.Heading2);
                    nb.Block(Blocks.Callout(0, "Your answer to the question in one sentence.", Width));
                    for (int i = 1; i <= 3; i++)
                    {
                        nb.Paragraph("Paragraph " + i, NoteBuilder.Heading2);
                        nb.Paragraph("Point: ", NoteBuilder.Bullet);
                        nb.Paragraph("Evidence: ", NoteBuilder.Bullet);
                        nb.Paragraph("Explain: ", NoteBuilder.Bullet);
                        nb.Paragraph("Link back to the question: ", NoteBuilder.Bullet);
                    }
                    nb.Paragraph("Counter-argument", NoteBuilder.Heading2);
                    nb.Paragraph("What would someone who disagrees say, and why are they wrong?");
                    nb.Paragraph("Conclusion", NoteBuilder.Heading2);
                    nb.Paragraph("Restate the thesis and sum up the main points.");
                    nb.Block(Blocks.Callout(3, "Don't bring in new ideas in the conclusion.", Width));
                    break;
                case 3: // Vocabulary list
                    nb.Paragraph("Each line below is a flashcard: the word, two colons, then what it means. Press Ctrl+R to review them.");
                    nb.Paragraph("Words", NoteBuilder.Heading2);
                    nb.Paragraph("word :: meaning");
                    nb.Paragraph("word :: meaning");
                    nb.Paragraph("word :: meaning");
                    nb.Paragraph("Example sentences", NoteBuilder.Heading2);
                    nb.Paragraph(" ", NoteBuilder.Bullet);
                    break;
                default: // Chapter summary
                    nb.Paragraph("Chapter:   ·   Pages: ");
                    nb.Paragraph("Key ideas", NoteBuilder.Heading2);
                    nb.Paragraph(" ", NoteBuilder.Bullet);
                    nb.Paragraph(" ", NoteBuilder.Bullet);
                    nb.Paragraph(" ", NoteBuilder.Bullet);
                    nb.Paragraph("Key terms", NoteBuilder.Heading2);
                    nb.Paragraph("term :: definition");
                    nb.Paragraph("term :: definition");
                    nb.Block(Blocks.Callout(1, "The most important definition in this chapter.", Width));
                    nb.Paragraph("Questions I still have", NoteBuilder.Heading2);
                    nb.Paragraph(Box + " ");
                    nb.Paragraph("Summary", NoteBuilder.Heading2);
                    nb.Paragraph("Sum up the chapter in a few sentences.");
                    break;
            }
        }
    }

    public partial class MainForm
    {
        ToolStripMenuItem TemplateMenu(string text)
        {
            var m = new ToolStripMenuItem(text);
            for (int i = 0; i < Templates.Names.Length; i++)
            {
                int k = i;
                var mi = Item(Templates.Names[i], Keys.None, () => NewNoteFromTemplate(k));
                mi.ToolTipText = Templates.Hints[i];
                m.DropDownItems.Add(mi);
            }
            return m;
        }

        void NewNoteFromTemplate(int which)
        {
            SaveCurrent();
            if (curSubject == null)
            {
                if (data.Subjects.Count == 0) data.Subjects.Add(new Subject { Name = "General" });
                curSubject = data.Subjects[0];
                curTopic = null;
            }
            if (Filtering) { loading = true; searchBox.Text = ""; tagBox.SelectedIndex = 0; loading = false; }
            var n = new Note { Title = Templates.Names[which] };
            using (var nb = new NoteBuilder())
            {
                Templates.Build(which, nb);
                n.Rtf = nb.StoredRtf;
                n.PlainText = nb.PlainText;
            }
            if (curTopic != null && curSubject.Topics.Contains(curTopic)) n.TopicId = curTopic.Id;
            curSubject.Notes.Add(n);
            Storage.Save(data);
            if (home.Visible) Pages.Crossfade(this, () => SelectNote(n)); else SelectNote(n);
            titleBox.Focus();
            titleBox.SelectAll();
            RefreshTags();
            UpdateStatus();
        }
    }
}
