// Stage Ready - Board Room: intelligent board members (local AI follow-up questions).
using System.Collections.Generic;
using UnityEngine;
using StageReady.AI;
using static StageReady.EditorTools.SRKit;

namespace StageReady.EditorTools
{
    public static partial class BoardRoomBuilder
    {
        struct P { public string name, role, shortRole, focus, manner; public bool female; public int rate; }

        // Seat order matches People(): odd seats on the left, even on the right, 09 = CEO. Genders match the avatars.
        static readonly P[] s_Personas =
        {
            new P { name = "Sarah Mitchell", role = "the Chief Financial Officer", shortRole = "CFO", female = true, rate = 0,
                    focus = "cost, margins, return on investment, cash flow and whether the numbers are realistic", manner = "precise, sceptical and numbers-driven" },
            new P { name = "David Chen", role = "the Chief Technology Officer", shortRole = "CTO", female = false, rate = 1,
                    focus = "technology, feasibility, scalability, security and technical risk", manner = "curious, analytical and detail-oriented" },
            new P { name = "James O'Connor", role = "the Chief Operating Officer", shortRole = "COO", female = false, rate = 0,
                    focus = "execution, timelines, resources, dependencies and who will deliver it", manner = "practical and to the point" },
            new P { name = "Priya Raman", role = "the Head of Marketing", shortRole = "Head of Marketing", female = true, rate = 1,
                    focus = "the target customer, market size, competitors, positioning and brand", manner = "energetic and customer-focused" },
            new P { name = "Elena Rossi", role = "the General Counsel, responsible for legal and risk", shortRole = "Legal & Risk", female = true, rate = -1,
                    focus = "legal, regulatory, privacy and reputational risk, and what could go wrong", manner = "calm, careful and probing" },
            new P { name = "Marcus Johnson", role = "the Head of Sales", shortRole = "Head of Sales", female = false, rate = 1,
                    focus = "revenue, pricing, the sales pipeline and how fast this turns into deals", manner = "direct and commercially minded" },
            new P { name = "Daniel Okafor", role = "the Director of Strategy", shortRole = "Strategy Director", female = false, rate = 0,
                    focus = "long-term strategy, alternatives, competitive advantage and how this fits the company's direction", manner = "thoughtful and big-picture" },
            new P { name = "Hannah Weber", role = "the Chief People Officer", shortRole = "Head of People", female = true, rate = 0,
                    focus = "the team, hiring, skills, workload and the impact on staff and culture", manner = "warm but thorough" },
            new P { name = "Richard Hale", role = "the Chief Executive Officer and chair of the board", shortRole = "CEO", female = false, rate = -1,
                    focus = "the overall business case, priorities, why now, and whether the board should back it", manner = "senior, composed and decisive" },
        };

        static void BuildAI()
        {
            var board = gMovers.Find("BoardMembers_Seated");
            if (!board) { Log.AppendLine("AI: no board members found."); return; }
            var list = new List<BoardMemberPersona>();
            for (int i = 0; i < s_Personas.Length; i++)
            {
                var t = board.Find(i == 8 ? "BoardMember_09_CEO" : $"BoardMember_{i + 1:00}");
                if (!t) continue;
                var d = s_Personas[i];
                var p = t.gameObject.AddComponent<BoardMemberPersona>();
                p.displayName = d.name; p.role = d.role; p.shortRole = d.shortRole; p.female = d.female;
                p.focus = d.focus; p.manner = d.manner; p.speechRate = d.rate; p.isCeo = i == 8;
                list.Add(p);
            }
            var go = new GameObject("BoardroomQA_LocalAI");
            go.transform.SetParent(gInteract, false);
            var qa = go.AddComponent<BoardroomQA>();
            qa.members = list.ToArray();
            qa.idle = board.GetComponent<AudienceIdle>();
            Log.AppendLine($"AI: {list.Count} board members with personas; BoardroomQA uses the Ollama server from Stage Ready > AI Server (Ollama), Whisper speech recognition and Windows voices.");
        }
    }
}
