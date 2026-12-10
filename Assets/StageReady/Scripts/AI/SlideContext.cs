using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace StageReady.AI
{
    /// <summary>
    /// What the audience has seen of your deck so far, for the AI's questions: the titles of the slides you've shown
    /// and the text of the slide you're on. On the headset there is no speech recognition, so this is what the
    /// questions are about there; on the PC it adds to what you said.
    /// </summary>
    public static class SlideContext
    {
        public static string SoFar(int maxChars = 1500)
        {
            var titles = SlideLibrary.Titles;
            var texts = SlideLibrary.Texts;
            if (titles == null || titles.Length == 0) return "";
            int cur = Mathf.Clamp(SRQuestionBank.SlideIndex, 0, titles.Length - 1);
            var sb = new StringBuilder();
            sb.Append($"The presenter is on slide {cur + 1} of {titles.Length}.\n");
            for (int i = 0; i < cur; i++)
            {
                string t = Clean(titles[i]);
                string body = Snip(texts, i, 140);
                if (t.Length + body.Length > 0) sb.Append($"Slide {i + 1}: {t}{(body.Length > 0 ? " - " + body : "")}\n");
            }
            sb.Append($"Current slide {cur + 1}: {Clean(titles[cur])}\n");
            string now = Snip(texts, cur, 700);
            if (now.Length > 0) sb.Append(now).Append('\n');
            string s = sb.ToString();
            // keep the most recent slides when the deck is long
            return s.Length <= maxChars ? s : "..." + s.Substring(s.Length - maxChars);
        }

        static string Snip(string[] texts, int i, int max)
        {
            if (texts == null || i < 0 || i >= texts.Length) return "";
            string s = Clean(texts[i]);
            return s.Length <= max ? s : s.Substring(0, max).TrimEnd() + "...";
        }

        static string Clean(string s) => string.IsNullOrEmpty(s) ? "" : Regex.Replace(s, @"\s+", " ").Trim();
    }
}
