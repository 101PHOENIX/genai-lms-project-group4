using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MysteryGame.Core
{
    // Event reactions (port of dialogue/reactions.py, "emotional reactions"): when something happens (the body
    // is found, evidence turns up in someone's room, trust hits +2/-2, the accusation, the vote) the characters
    // react on their own with one line and a portrait. The interrogation is the player asking; this is the
    // other direction.
    //
    // Three rules keep it safe:
    //  1. The GAME picks each reactor's emotional stance from the hidden truth; the model only writes the line
    //     and never learns why someone is "hiding_something".
    //  2. Before the verdict, requests carry only what the player can already see (no secret, motive, culprit
    //     or points_to). A line naming another student before the verdict is replaced by the fallback.
    //  3. Every stance allows only some sprites and has a safe fallback line: the game never shows an empty box.
    //
    // The bank is built at case start (one batched LLM call per event, see Agents/ReactionAgent.cs), so reacting
    // costs no waiting during play. The Host's own events (lost turn, trial start, verdict grade) are already
    // voiced by the Host agent and are not part of this bank.

    public static class ReactionEvents
    {
        public const string BodyDiscovered = "body_discovered";
        public const string KeyClueFound = "key_clue_found";   // keyed by clue id; the entry says who speaks
        public const string TrustWarm = "trust_warm";
        public const string TrustCold = "trust_cold";
        public const string Accused = "accused";
        public const string VerdictCorrect = "verdict_correct";
        public const string VerdictWrong = "verdict_wrong";

        public static readonly string[] All = { BodyDiscovered, KeyClueFound, TrustWarm, TrustCold, Accused, VerdictCorrect, VerdictWrong };
    }

    public sealed class Stance
    {
        public string[] Emotions;   // sprites it may use, first = default (game names: neutral | nervous | angry | sad)
        public string Fallback;     // shown when the model fails
        public string[] Offline;    // offline variants ({alibi}, {victim} filled in), so 8 NPCs don't all say the same
    }

    public sealed class Reactor
    {
        public string Ref, Key, Character, Name, Personality, Skill, Stance;
        public string Alibi, Situation, Secret, Motive;
        public string[] Emotions;
    }

    public sealed class ReactionRequest
    {
        public string Event, Phase, Description, Announcement;
        public List<Reactor> Reactors = new List<Reactor>();
        public bool BeforeVerdict => Phase == Reactions.BeforeVerdictPhase;
    }

    public sealed class ReactionLine
    {
        public string Character, Line, Emotion;
        public bool Fallback;
    }

    // What the model returns: {"reactions": [{"ref", "line", "emotion"}]}
    [Serializable] public class ReactionOut { public string @ref; public string line; public string emotion; }
    [Serializable] public class ReactionsOutput { public List<ReactionOut> reactions = new List<ReactionOut>(); }

    /// <summary>{event: {key: line}}: what the game reads. Missing entry = nobody reacts.</summary>
    public sealed class ReactionBank
    {
        public readonly Dictionary<string, Dictionary<string, ReactionLine>> Events = new Dictionary<string, Dictionary<string, ReactionLine>>();

        public ReactionLine Get(string evt, string key) =>
            key != null && Events.TryGetValue(evt, out var e) && e.TryGetValue(key, out var l) ? l : null;

        /// <summary>Every line of one event, in reactor order.</summary>
        public IEnumerable<KeyValuePair<string, ReactionLine>> All(string evt) =>
            Events.TryGetValue(evt, out var e) ? e : Enumerable.Empty<KeyValuePair<string, ReactionLine>>();

        public void Put(ReactionRequest req, Dictionary<string, ReactionLine> byRef)
        {
            var ev = new Dictionary<string, ReactionLine>();
            foreach (var r in req.Reactors)
                if (byRef.TryGetValue(r.Ref, out var l)) ev[r.Key] = l;
            Events[req.Event] = ev;
        }

        public int Count => Events.Values.Sum(e => e.Count);
        public int Fallbacks => Events.Values.Sum(e => e.Values.Count(l => l.Fallback));
    }

    public static class Reactions
    {
        public const string BeforeVerdictPhase = "before_verdict", VerdictPhase = "verdict";
        public const int MaxWords = 20;   // asked for in the prompt
        public const int HardCap = 25;    // the arbiter truncates beyond this

        public static readonly Dictionary<string, Stance> Stances = new Dictionary<string, Stance>
        {
            ["shocked"] = new Stance { Emotions = new[] { "sad", "nervous", "neutral" }, Fallback = "No... this can't be real.",
                Offline = new[] { "{victim}? No... this can't be real.", "This isn't happening. Somebody tell me this isn't happening.",
                                  "Not {victim}... I just saw them yesterday.", "Oh no. Oh no, no, no...", "Why would anyone do this?" } },
            ["hiding_something"] = new Stance { Emotions = new[] { "nervous", "neutral" }, Fallback = "I... I don't know anything about this.",
                Offline = new[] { "Why is everyone looking at me? {alibi}", "I... I don't know anything about this. {alibi}",
                                  "Terrible. Really. Anyway, {alibi_lc}", "Don't ask me. {alibi} That's all." } },
            ["surprised"] = new Stance { Emotions = new[] { "neutral", "nervous" }, Fallback = "Huh. I didn't expect to find that here.",
                Offline = new[] { "Huh. I didn't expect to find that here.", "That was in my room? I've never seen it before.",
                                  "Wait, how did that get there?" } },
            ["caught_off_guard"] = new Stance { Emotions = new[] { "nervous", "angry" }, Fallback = "Wait, that's... I can explain.",
                Offline = new[] { "Wait, that's... I can explain.", "That's not what it looks like!", "Put that down! It's... it's nothing." } },
            ["warm"] = new Stance { Emotions = new[] { "neutral", "sad" }, Fallback = "Thank you. I think I can trust you.",
                Offline = new[] { "Thank you. I think I can trust you.", "You actually listen. Ask me anything.",
                                  "Okay. I'm on your side.", "You're the first one who's been kind to me in here." } },
            ["cold"] = new Stance { Emotions = new[] { "angry", "neutral" }, Fallback = "I've said all I'm going to say.",
                Offline = new[] { "I've said all I'm going to say.", "We're done here. Leave me alone.",
                                  "Go bother someone else.", "Not another word. Not to you." } },
            ["defensive"] = new Stance { Emotions = new[] { "angry", "nervous" }, Fallback = "Me? You've got the wrong person.",
                Offline = new[] { "Me? You've got the wrong person. {alibi}", "How dare you! {alibi}",
                                  "Are you serious? {alibi}", "Check your facts. {alibi}" } },
            ["exposed"] = new Stance { Emotions = new[] { "sad", "angry", "nervous" }, Fallback = "...Fine. It was me.",
                Offline = new[] { "...Fine. It was me.", "So that's it. Yes. It was me." } },
            ["relieved"] = new Stance { Emotions = new[] { "neutral", "sad" }, Fallback = "It's over. At least for now.",
                Offline = new[] { "It's over. At least for now.", "Rest well, {victim}.", "I can finally breathe again.",
                                  "{victim} deserved better than this." } },
            ["betrayed"] = new Stance { Emotions = new[] { "sad", "angry" }, Fallback = "You're making a terrible mistake.",
                Offline = new[] { "You're making a terrible mistake.", "Me?! I didn't do anything! Why me?",
                                  "You've got it all wrong. Whoever did this is still out there." } },
            ["triumphant"] = new Stance { Emotions = new[] { "neutral" }, Fallback = "Well. That settles it, then.",
                Offline = new[] { "Well. That settles it, then.", "A shame. But the case is closed now." } },
        };

        /// <summary>Phrases from audit_case.DERIVATIVE: the Host and the cast must stay original.</summary>
        public static readonly string[] Derivative = { @"a body has been discovered", @"ding[- ]?dong", @"class trial", @"punishment time" };

        // ------------------------------------------------------------------ who reacts, with which stance

        /// <summary>
        /// One request per event, each a batch of reactors. Before the verdict a request carries only public
        /// information (alibis and the clue just found, never points_to / secret / motive / the culprit).
        /// </summary>
        public static List<ReactionRequest> BuildRequests(CaseFile c, GameContext ctx, string detectiveId)
        {
            string det = ctx.NameOf(detectiveId);
            string victim = ctx.NameOf(c.victim);
            string scene = ctx.DisplayLocation(c.crime_location);
            var npcs = (c.npc_secrets ?? new List<NpcSecret>())
                .Where(s => s != null && !string.IsNullOrEmpty(s.character) && s.character != detectiveId && s.character != c.victim)
                .ToList();
            string killer = string.IsNullOrEmpty(c.killer) ? null : c.killer;
            string acc = string.IsNullOrEmpty(c.accomplice) ? null : c.accomplice;
            var req = new List<ReactionRequest>();

            Reactor R(string evt, string key, NpcSecret s, string stance) => NewReactor(ctx, evt, key, s.character, stance);

            // 1. The body is found. Liars (the culprit AND the innocents who hide something) are uneasy:
            //    a designed tell that never singles out the culprit on its own.
            req.Add(new ReactionRequest
            {
                Event = ReactionEvents.BodyDiscovered, Phase = BeforeVerdictPhase,
                Description = $"The Host has just announced that {victim} was found unresponsive in the {scene}. Everyone has gathered at the door.",
                Announcement = c.host_announcement,
                Reactors = npcs.Select(s => With(R(ReactionEvents.BodyDiscovered, s.character, s, s.is_lying ? "hiding_something" : "shocked"), alibi: s.alibi)).ToList(),
            });

            // 2. Key evidence found in someone's dormitory: the owner reacts. points_to is not sent; the stance carries it.
            var found = new List<Reactor>();
            foreach (var k in c.key_clues ?? new List<KeyClue>())
            {
                string owner = ctx.DormOwner(k.location);
                var s = npcs.FirstOrDefault(x => x.character == owner);
                if (s == null) continue;
                string stance = k.points_to == owner ? "caught_off_guard" : "surprised";
                found.Add(With(R(ReactionEvents.KeyClueFound, k.id, s, stance),
                               situation: $"{det} has just found this in your dormitory: {k.name}. {k.description}"));
            }
            if (found.Count > 0)
                req.Add(new ReactionRequest
                {
                    Event = ReactionEvents.KeyClueFound, Phase = BeforeVerdictPhase,
                    Description = $"{det} is searching the rooms and finds key evidence.", Reactors = found,
                });

            // 3-4. Trust reaches +2 or -2.
            req.Add(new ReactionRequest
            {
                Event = ReactionEvents.TrustWarm, Phase = BeforeVerdictPhase,
                Description = $"After several conversations, {det} has earned your full trust.",
                Reactors = npcs.Select(s => R(ReactionEvents.TrustWarm, s.character, s, "warm")).ToList(),
            });
            req.Add(new ReactionRequest
            {
                Event = ReactionEvents.TrustCold, Phase = BeforeVerdictPhase,
                Description = $"{det} has pushed you too far. You will not cooperate with them any more.",
                Reactors = npcs.Select(s => R(ReactionEvents.TrustCold, s.character, s, "cold")).ToList(),
            });

            // 5. Accused at the trial, in front of everyone. Same stance for all: the reaction must not betray the culprit.
            req.Add(new ReactionRequest
            {
                Event = ReactionEvents.Accused, Phase = BeforeVerdictPhase,
                Description = $"The trial has begun and the whole group is watching. {det} accuses you of what happened to {victim}.",
                Reactors = npcs.Select(s => With(R(ReactionEvents.Accused, s.character, s, "defensive"), alibi: s.alibi)).ToList(),
            });

            // 6. Correct vote: the truth is public now. The culprit may finally speak.
            string culprit = killer != null ? ctx.NameOf(killer) : null;
            var correct = new List<Reactor>();
            foreach (var s in npcs)
            {
                if (s.character == killer)
                    correct.Add(With(R(ReactionEvents.VerdictCorrect, s.character, s, "exposed"), secret: s.secret, motive: c.motive));
                else if (s.character == acc)
                    correct.Add(With(R(ReactionEvents.VerdictCorrect, s.character, s, "hiding_something"),
                                     situation: "You helped, and nobody has noticed. Say nothing about it."));
                else correct.Add(R(ReactionEvents.VerdictCorrect, s.character, s, "relieved"));
            }
            req.Add(new ReactionRequest
            {
                Event = ReactionEvents.VerdictCorrect, Phase = VerdictPhase,
                Description = killer != null
                    ? $"{det} has voted for {culprit}, and the vote is correct: {culprit} is responsible for what happened to {victim}."
                    : $"{det} has voted that {victim} acted alone, and the vote is correct: nobody else was involved.",
                Reactors = correct,
            });

            // 7. Wrong vote (game over): a line for every innocent (in case they are the one voted for), the
            //    accomplice if voted, and the culprit getting away with it.
            string voted = $"In front of everyone, {det} has just voted that you are responsible for what happened to {victim}.";
            var wrong = new List<Reactor>();
            foreach (var s in npcs)
            {
                if (s.character == killer)
                    wrong.Add(With(R(ReactionEvents.VerdictWrong, s.character, s, "triumphant"),
                                   situation: $"{det} voted for the wrong answer. You got away with it.", secret: s.secret));
                else if (s.character == acc)
                    wrong.Add(With(R(ReactionEvents.VerdictWrong, s.character, s, "betrayed"),
                                   situation: $"{voted} You only helped; the one who did it is someone else.", secret: s.secret));
                else
                    wrong.Add(With(R(ReactionEvents.VerdictWrong, s.character, s, "betrayed"), situation: $"{voted} You are innocent."));
            }
            req.Add(new ReactionRequest
            {
                Event = ReactionEvents.VerdictWrong, Phase = VerdictPhase,
                Description = $"{det} has cast the vote, and it is wrong.", Reactors = wrong,
            });
            return req;
        }

        private static Reactor NewReactor(GameContext ctx, string evt, string key, string id, string stance)
        {
            var ch = ctx.Character(id);
            return new Reactor
            {
                Ref = evt + ":" + key, Key = key, Character = id, Name = ctx.NameOf(id),
                Personality = string.IsNullOrWhiteSpace(ch?.personality) ? "reserved" : ch.personality,
                Skill = ch?.skill ?? "", Stance = stance, Emotions = Stances[stance].Emotions,
            };
        }

        private static Reactor With(Reactor r, string alibi = null, string situation = null, string secret = null, string motive = null)
        {
            if (!string.IsNullOrWhiteSpace(alibi)) r.Alibi = alibi;
            if (!string.IsNullOrWhiteSpace(situation)) r.Situation = situation;
            if (!string.IsNullOrWhiteSpace(secret)) r.Secret = secret;
            if (!string.IsNullOrWhiteSpace(motive)) r.Motive = motive;
            return r;
        }

        // ------------------------------------------------------------------ what the model sees

        /// <summary>The user message for one request: the event and the reactors, public fields only.</summary>
        public static string RenderUserMessage(ReactionRequest r)
        {
            var sb = new StringBuilder("EVENT:\n{");
            sb.Append("\"event\": ").Append(Llm.Json.Str(r.Event)).Append(", \"phase\": ").Append(Llm.Json.Str(r.Phase))
              .Append(", \"description\": ").Append(Llm.Json.Str(r.Description));
            if (!string.IsNullOrWhiteSpace(r.Announcement)) sb.Append(", \"announcement\": ").Append(Llm.Json.Str(r.Announcement));
            sb.Append("}\nREACTORS:\n[");
            for (int i = 0; i < r.Reactors.Count; i++)
            {
                var x = r.Reactors[i];
                sb.Append(i == 0 ? "" : ",\n ").Append('{');
                sb.Append("\"ref\": ").Append(Llm.Json.Str(x.Ref))
                  .Append(", \"name\": ").Append(Llm.Json.Str(x.Name))
                  .Append(", \"personality\": ").Append(Llm.Json.Str(x.Personality))
                  .Append(", \"skill\": ").Append(Llm.Json.Str(x.Skill))
                  .Append(", \"stance\": ").Append(Llm.Json.Str(x.Stance))
                  .Append(", \"emotions\": [").Append(string.Join(", ", x.Emotions.Select(Llm.Json.Str))).Append(']');
                void Opt(string k, string v) { if (!string.IsNullOrWhiteSpace(v)) sb.Append(", \"").Append(k).Append("\": ").Append(Llm.Json.Str(v)); }
                Opt("alibi", x.Alibi);
                Opt("situation", x.Situation);
                Opt("secret", x.Secret);
                Opt("motive", x.Motive);
                sb.Append('}');
            }
            return sb.Append(']').ToString();
        }

        // ------------------------------------------------------------------ the arbiter

        /// <summary>
        /// Checks the model's answer for one request. Every requested ref gets an entry; an unusable line becomes
        /// the stance's fallback, so the game never shows an empty box or an accusation the case did not earn.
        /// <paramref name="parsed"/> = null means the answer did not parse.
        /// </summary>
        public static Dictionary<string, ReactionLine> Check(ReactionsOutput parsed, ReactionRequest req, GameContext ctx,
                                                             CaseFile c, List<string> violations = null)
        {
            violations = violations ?? new List<string>();
            var got = parsed?.reactions ?? new List<ReactionOut>();
            if (parsed == null) violations.Add("format_break");
            var byRef = new Dictionary<string, ReactionOut>();
            foreach (var g in got)
                if (g != null && !string.IsNullOrEmpty(g.@ref) && !byRef.ContainsKey(g.@ref)) byRef[g.@ref] = g;
            foreach (var extra in byRef.Keys.Except(req.Reactors.Select(r => r.Ref)))
                violations.Add("unknown_ref: " + extra);

            string victim = Norm(ctx.NameOf(c.victim));
            string det = Norm(ctx.NameOf(ctx.detective));
            var seen = new HashSet<string>();
            var outp = new Dictionary<string, ReactionLine>();
            foreach (var r in req.Reactors)
            {
                var st = Stances[r.Stance];
                byRef.TryGetValue(r.Ref, out var g);
                string line = g?.line, emotion = NormEmotion(g?.emotion);
                if (!string.IsNullOrWhiteSpace(line)) line = Clean(line, r.Name, violations, r.Ref);
                if (string.IsNullOrWhiteSpace(line) || WordLimiter.Count(line) == 0)
                {
                    if (parsed != null) violations.Add("missing_line: " + r.Ref);
                    line = null;
                }
                else if (req.BeforeVerdict)
                {
                    // No accusations before the verdict: only the speaker, the victim, the detective and anyone
                    // already named in what this reactor was shown.
                    string shown = Norm((r.Situation ?? "") + " " + (r.Alibi ?? "") + " " + req.Description);
                    var allowed = new HashSet<string> { Norm(r.Name), victim, det };
                    string nl = Norm(line);
                    foreach (var ch in ctx.characters)
                    {
                        string n = Norm(ch.name);
                        if (string.IsNullOrEmpty(n) || allowed.Contains(n)) continue;
                        var pat = @"\b" + Regex.Escape(n) + @"\b";
                        if (Regex.IsMatch(nl, pat) && !Regex.IsMatch(shown, pat))
                        {
                            violations.Add($"names_student: {r.Ref} -> {ch.name}");
                            line = null;
                            break;
                        }
                    }
                }
                if (line != null && Derivative.Any(p => Regex.IsMatch(line, p, RegexOptions.IgnoreCase)))
                {
                    violations.Add("derivative_phrase: " + r.Ref);
                    line = null;
                }
                if (line != null && !seen.Add(Norm(line))) violations.Add("duplicate_line: " + r.Ref);
                if (!st.Emotions.Contains(emotion))
                {
                    if (g != null) violations.Add($"emotion_for_stance: {r.Ref} '{g.emotion}'");
                    emotion = st.Emotions[0];
                }
                outp[r.Ref] = new ReactionLine { Character = r.Character, Line = line ?? st.Fallback, Emotion = emotion, Fallback = line == null };
            }
            return outp;
        }

        /// <summary>"crying" (the dialogue module's name for the sad sprite) -> "sad".</summary>
        public static string NormEmotion(string e)
        {
            e = (e ?? "").Trim().ToLowerInvariant();
            return e == "crying" ? "sad" : e;
        }

        /// <summary>Strip what models add around a spoken line: *stage directions*, a leading (nervously), a
        /// "Name:" prefix, wrapping quotes. Truncate past <see cref="HardCap"/> words.</summary>
        public static string Clean(string line, string name, List<string> violations = null, string refId = "")
        {
            string before = line;
            line = Regex.Replace(line, @"\*[^*]+\*", " ");
            line = Regex.Replace(line, @"^\s*[\(\[][^)\]]{1,40}[\)\]]\s*", "");
            if (!string.IsNullOrEmpty(name)) line = Regex.Replace(line, @"^\s*" + Regex.Escape(name) + @"\s*:\s*", "", RegexOptions.IgnoreCase);
            if (line != before) violations?.Add("stage_direction: " + refId);
            line = Regex.Replace(line, @"\s+", " ").Trim().Trim('"', '“', '”').Trim();
            if (WordLimiter.Count(line) > HardCap)
            {
                violations?.Add("too_long: " + refId);
                line = WordLimiter.Truncate(line, HardCap).TrimEnd(',', ';', ':', ' ') + "...";
            }
            return line;
        }

        private static string Norm(string s)
        {
            var d = (s ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (char ch in d)
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ offline bank

        /// <summary>
        /// A bank with no model: each reactor gets one of its stance's offline variants (different per speaker,
        /// never repeated inside one event) and the stance's default sprite. Also what the game shows until the
        /// model's bank is ready.
        /// </summary>
        public static ReactionBank Offline(IEnumerable<ReactionRequest> requests, GameContext ctx, CaseFile c)
        {
            var bank = new ReactionBank();
            string victim = ctx.NameOf(c.victim);
            foreach (var req in requests) bank.Put(req, OfflineFor(req, victim));
            return bank;
        }

        public static Dictionary<string, ReactionLine> OfflineFor(ReactionRequest req, string victim)
        {
            var used = new HashSet<string>();
            var outp = new Dictionary<string, ReactionLine>();
            foreach (var r in req.Reactors)
            {
                var st = Stances[r.Stance];
                var variants = st.Offline != null && st.Offline.Length > 0 ? st.Offline : new[] { st.Fallback };
                int start = StableHash(r.Character + "|" + req.Event) % variants.Length;
                string line = null;
                for (int i = 0; i < variants.Length && line == null; i++)
                {
                    string candidate = Fill(variants[(start + i) % variants.Length], r, victim);
                    if (used.Add(candidate)) line = candidate;
                }
                line = line ?? Fill(variants[start], r, victim);
                outp[r.Ref] = new ReactionLine { Character = r.Character, Line = Clean(line, r.Name), Emotion = st.Emotions[0], Fallback = true };
            }
            return outp;
        }

        private static string Fill(string template, Reactor r, string victim)
        {
            string alibi = (r.Alibi ?? "").Trim();
            if (alibi.Length > 0 && !".!?".Contains(alibi[alibi.Length - 1])) alibi += ".";
            string alibiLc = alibi.Length > 0 ? char.ToLowerInvariant(alibi[0]) + alibi.Substring(1) : "";
            if (alibi.Length == 0 && template.Contains("{alibi")) template = Stances[r.Stance].Fallback;
            return Regex.Replace(template.Replace("{alibi_lc}", alibiLc).Replace("{alibi}", alibi).Replace("{victim}", victim ?? ""), @"\s+", " ").Trim();
        }

        private static int StableHash(string s)
        {
            unchecked
            {
                int h = 23;
                foreach (char ch in s) h = h * 31 + ch;
                return h & 0x7FFFFFFF;
            }
        }
    }
}
