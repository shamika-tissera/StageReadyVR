using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Questions for when the local AI isn't there (the headset build, or Ollama off): written per persona
    /// (student, investor, CFO, CTO...) and tied to the slide you are on, using the titles and text read from your
    /// .pptx ("On your “Pricing” slide, how confident are you in those numbers?"). With the sample slides or
    /// image slides they ask good general questions instead. Never asks the same question twice in a session.
    /// </summary>
    public static class SRQuestionBank
    {
        static readonly HashSet<string> s_Used = new HashSet<string>();
        static SlideCarousel s_Screen;
        static int s_LastScene = -1;

        static void ResetIfNewScene()
        {
            int id = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetHashCode();
            if (id == s_LastScene) return;
            s_LastScene = id; s_Used.Clear(); s_Screen = null;
        }

        /// <summary>The main slide screen in this scene (the one showing your deck).</summary>
        public static SlideCarousel Screen
        {
            get
            {
                ResetIfNewScene();
                if (!s_Screen)
                    s_Screen = Object.FindObjectsByType<SlideCarousel>(FindObjectsInactive.Exclude)
                        .OrderByDescending(c => c.useMySlides).ThenByDescending(c => c.screens != null ? c.screens.Length : 0).FirstOrDefault();
                return s_Screen;
            }
        }

        public static int SlideIndex => Screen ? Screen.CurrentIndex : 0;
        public static bool OnLastSlide => Screen && SlideLibrary.HasCustom && Screen.Count > 1 && Screen.CurrentIndex == Screen.Count - 1;

        /// <summary>A short name for what the current (or a recent) slide is about, or null.</summary>
        public static string SlideTopic()
        {
            var titles = SlideLibrary.Titles;
            if (titles == null || titles.Length == 0 || !Screen) return null;
            int i = Mathf.Clamp(SlideIndex, 0, titles.Length - 1);
            if (i == 0) return null;   // still on the cover: ask about the talk in general
            // the current slide, else the closest earlier one with a usable title (not the cover slide)
            for (int k = i; k >= 1; k--)
            {
                string t = Clean(titles[k]);
                if (t != null) return t;
                string b = FirstLine(SlideLibrary.Texts, k);
                if (b != null) return b;
            }
            return null;
        }

        static string FirstLine(string[] texts, int k)
        {
            if (texts == null || k >= texts.Length || string.IsNullOrEmpty(texts[k])) return null;
            foreach (var line in texts[k].Split('\n'))
            {
                string c = Clean(line);
                if (c != null) return c;
            }
            return null;
        }

        static string Clean(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = Regex.Replace(s, @"\s+", " ").Trim().Trim('.', ':', ';', ',', '-', '•', ' ');
            if (s.Length < 3 || Regex.IsMatch(s, @"^(slide|page)?\s*\d+$", RegexOptions.IgnoreCase)) return null;
            if (Regex.IsMatch(s, @"^(thank you|thanks|questions\??|q\s*&\s*a|agenda|the end)$", RegexOptions.IgnoreCase)) return null;
            var words = s.Split(' ');
            if (words.Length > 7) s = string.Join(" ", words.Take(7)) + "...";
            return s;
        }

        static string Pick(IList<string> options)
        {
            var fresh = options.Where(o => !s_Used.Contains(o)).ToList();
            var pool = fresh.Count > 0 ? fresh : options;
            string q = pool[Random.Range(0, pool.Count)];
            s_Used.Add(q);
            return q;
        }

        /// <summary>A question from an audience member with this label (Student, Engineer, Investor...).</summary>
        public static string ForAudience(string label, string spokenKeyword = null)
        {
            ResetIfNewScene();
            string b = (label ?? "").ToLowerInvariant();
            string topic = SlideTopic();
            string S = topic != null ? $"your \"{topic}\" slide" : null;
            string K = spokenKeyword;
            var withTopic = new List<string>();
            var general = new List<string>();

            if (b.Contains("student"))
            {
                if (S != null) withTopic.AddRange(new[] { $"Thanks for the talk. On {S}, how would a student like me get started with that?", $"Could you give a simple example of what you meant on {S}?", $"What do you wish you'd known earlier about the idea on {S}?" });
                general.AddRange(new[] { "Thanks for the talk. How would a student like me get started in this area?", "What's the one thing you wish you'd known when you started?", "What should we read or try next if we want to learn more?" });
            }
            else if (b.Contains("engineer"))
            {
                if (S != null) withTopic.AddRange(new[] { $"On {S}, how does that actually work under the hood?", $"What breaks first when the idea on {S} has to scale?", $"What tools would you use to build what you showed on {S}?" });
                general.AddRange(new[] { "What was the hardest technical problem you ran into?", "How would this hold up at ten times the scale?", "What would you build differently if you started again?" });
            }
            else if (b.Contains("invest"))
            {
                if (S != null) withTopic.AddRange(new[] { $"Going back to {S}, who actually pays for that?", $"How big is the market behind {S}, realistically?", $"What stops a bigger company copying what you showed on {S}?" });
                general.AddRange(new[] { "Who pays for this, and how much?", "What's your edge over the competition?", "What would you do with more funding?" });
            }
            else if (b.Contains("journal"))
            {
                if (S != null) withTopic.AddRange(new[] { $"What evidence backs up the claim on {S}?", $"Who could be hurt by what you described on {S}, and how do you prevent that?", $"What's the strongest criticism you've heard of the point on {S}?" });
                general.AddRange(new[] { "What's the strongest criticism you've heard of this, and how do you answer it?", "What evidence backs up your main claim?", "Who loses out if this succeeds?" });
            }
            else if (b.Contains("teach"))
            {
                if (S != null) withTopic.AddRange(new[] { $"How could I use what you showed on {S} with my students?", $"Is the idea on {S} accessible to people without a technical background?" });
                general.AddRange(new[] { "How would you explain this to a class of teenagers?", "What would a beginner find hardest here?", "Are there free resources my students could use?" });
            }
            else if (b.Contains("product"))
            {
                if (S != null) withTopic.AddRange(new[] { $"On {S}, how do you get people to actually adopt that?", $"What did users find hardest about what you showed on {S}?", $"How would you measure whether the idea on {S} is working?" });
                general.AddRange(new[] { "How do you know people actually want this?", "What's the one metric you'd watch after launch?", "What did your first users complain about?" });
            }
            else if (b.Contains("research"))
            {
                if (S != null) withTopic.AddRange(new[] { $"How did you validate what's on {S}? What was your sample?", $"What are the limits of the result on {S}?" });
                general.AddRange(new[] { "How did you test this, and what would change your mind?", "What are the main limitations of your approach?" });
            }
            else if (b.Contains("exec"))
            {
                if (S != null) withTopic.AddRange(new[] { $"What would it take to roll out what you showed on {S} across a large company?", $"What's the first-year return on what you showed on {S}?" });
                general.AddRange(new[] { "What's the cost, and how long until it pays back?", "What's the biggest risk if we adopt this?" });
            }
            if (S != null) withTopic.AddRange(new[] { $"Can you say a bit more about {S}?", $"What's the biggest challenge with what you showed on {S}?" });
            if (K != null) withTopic.Add($"You mentioned {K}. Can you say a bit more about that?");
            general.AddRange(new[] { "What's the biggest challenge you still face?", "Where do you see this in five years?", "What's the one thing you want us to remember from today?" });

            // mostly about your slides when there are any, sometimes a general one
            return withTopic.Count > 0 && Random.value < 0.75f ? Pick(withTopic) : Pick(general);
        }

        /// <summary>A board member's question for this role (CFO, CTO, CMO, COO, Legal, Sales, HR, CEO...).</summary>
        public static string ForBoard(string role, bool ceo, bool interruption, string spokenKeyword = null)
        {
            ResetIfNewScene();
            string r = (role ?? "").ToUpperInvariant();
            string topic = SlideTopic();
            string S = topic != null ? $"your \"{topic}\" slide" : null;
            var withTopic = new List<string>();
            var general = new List<string>();

            if (ceo)
            {
                if (S != null) withTopic.AddRange(new[] { $"Why is what you showed on {S} the right priority for us right now?", $"If we back the plan on {S}, what does success look like in a year?" });
                general.AddRange(new[] { "Why is this the right priority for us right now?", "If we back this, what does success look like in a year?", "What do you need from this board today?" });
            }
            else if (r.Contains("CFO") || r.Contains("FINANC"))
            {
                if (S != null) withTopic.AddRange(new[] { $"On {S}, what does that cost us in year one, and when do we break even?", $"How confident are you in the numbers on {S}?", $"What's the budget ask behind {S}?" });
                general.AddRange(new[] { "What will this cost us in the first year, and when do we break even?", "How confident are you in these numbers?", "What's the total budget you're asking for?" });
            }
            else if (r.Contains("CTO") || r.Contains("TECH"))
            {
                if (S != null) withTopic.AddRange(new[] { $"How does what you showed on {S} work technically, and will it scale?", $"What are the technical risks in what you showed on {S}?" });
                general.AddRange(new[] { "Can our current systems support this?", "What's the biggest technical risk here?", "Build or buy: why your choice?" });
            }
            else if (r.Contains("MARKET") || r.Contains("CMO"))
            {
                if (S != null) withTopic.AddRange(new[] { $"On {S}, who exactly is the customer?", $"How does what's on {S} set us apart from competitors?" });
                general.AddRange(new[] { "Who exactly is the customer, and how do we reach them?", "How is this different from what competitors offer?" });
            }
            else if (r.Contains("COO") || r.Contains("OPERAT"))
            {
                if (S != null) withTopic.AddRange(new[] { $"What's the timeline for the plan on {S}, and who delivers it?", $"What does the plan on {S} need from operations?" });
                general.AddRange(new[] { "What's the timeline, and who owns delivery?", "What does this need from operations?" });
            }
            else if (r.Contains("LEGAL") || r.Contains("RISK") || r.Contains("COUNSEL") || r.Contains("GC"))
            {
                if (S != null) withTopic.AddRange(new[] { $"What are the legal or compliance risks around what you showed on {S}?", $"What happens if the plan on {S} goes wrong?" });
                general.AddRange(new[] { "What are the legal or compliance risks here?", "What's our exposure if this goes wrong?" });
            }
            else if (r.Contains("SALES") || r.Contains("CRO") || r.Contains("REVENUE"))
            {
                if (S != null) withTopic.AddRange(new[] { $"How does what's on {S} turn into revenue, and how fast?", $"What will customers pay for what you showed on {S}?" });
                general.AddRange(new[] { "How will this turn into revenue, and how fast?", "What will customers pay for this?" });
            }
            else if (r.Contains("PEOPLE") || r.Contains("HR") || r.Contains("CHRO"))
            {
                if (S != null) withTopic.AddRange(new[] { $"Do we have the people for the plan on {S}, or do we need to hire?", $"How will the plan on {S} affect our teams?" });
                general.AddRange(new[] { "Do we have the right people for this, or do we need to hire?", "How will this affect our teams?" });
            }
            if (S != null) withTopic.AddRange(new[] { $"Can you go deeper on {S}? What evidence do you have?", $"What's the biggest risk in the plan on {S}?" });
            if (spokenKeyword != null) withTopic.Add($"You mentioned {spokenKeyword}. What evidence do you have that it works?");
            general.AddRange(new[] { "What's the biggest risk in this plan?", "What evidence do you have that this works?" });

            string q = withTopic.Count > 0 && Random.value < 0.75f ? Pick(withTopic) : Pick(general);
            if (interruption)
            {
                string lead = Pick(new[] { "Sorry to jump in. ", "Quick question. ", "Can I stop you there? ", "Before you move on, " });
                q = lead + (lead.EndsWith(", ") ? Lower(q) : q);
            }
            return q;
        }

        static string Lower(string q) => q.Length > 1 && char.IsUpper(q[0]) && !char.IsUpper(q[1]) ? char.ToLowerInvariant(q[0]) + q.Substring(1) : q;
    }
}
