using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MysteryGame.Core.Llm;

namespace MysteryGame.Core.Agents
{
    /// <summary>Shared plumbing: one JSON call, parsed leniently; null when nothing usable came back.</summary>
    public abstract class LlmAgent
    {
        protected readonly LlmClient Client;
        protected readonly IJsonCodec JsonCodec;
        protected readonly string SystemPrompt;

        /// <summary>Why the last call fell back (for logs / KPIs).</summary>
        public string LastError { get; protected set; } = "";
        public string Label => Client.Label;

        protected LlmAgent(LlmClient client, IJsonCodec json, string systemPrompt)
        {
            Client = client ?? throw new ArgumentNullException(nameof(client));
            JsonCodec = json ?? throw new ArgumentNullException(nameof(json));
            if (string.IsNullOrWhiteSpace(systemPrompt)) throw new ArgumentException("missing system prompt", nameof(systemPrompt));
            SystemPrompt = systemPrompt;
        }

        protected async Task<T> Ask<T>(string user, int attempts = 1) where T : class
        {
            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                string text;
                try { text = await Client.Complete(SystemPrompt, user, true); }
                catch (LlmException e)
                {
                    LastError = e.Message;
                    if (!e.Retryable) return null;
                    continue;
                }
                try
                {
                    var r = JsonCodec.FromJson<T>(Json.ExtractObject(text));
                    if (r != null) return r;
                    LastError = "empty JSON";
                }
                catch (FormatException e) { LastError = "invalid JSON: " + e.Message; }
            }
            return null;
        }

        /// <summary>Trim, collapse whitespace and cut at a sentence end before <paramref name="max"/> characters.</summary>
        public static string Clip(string s, int max)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            s = TextClean.ForUi(s);
            if (s.Length == 0) return "";
            s = Regex.Replace(s.Trim(), @"[ \t]+", " ");
            if (s.Length <= max) return s;
            string cut = s.Substring(0, max);
            int end = Math.Max(cut.LastIndexOf(". ", StringComparison.Ordinal), Math.Max(cut.LastIndexOf("! ", StringComparison.Ordinal), cut.LastIndexOf("? ", StringComparison.Ordinal)));
            return end > max / 2 ? cut.Substring(0, end + 1) : cut.TrimEnd() + "...";
        }
    }

    // ================================================================== plot agent (story arc + ending)

    /// <summary>
    /// Plot agent, story part (narrative/plot_system_prompt.md): the arc that ties the 3 cases together and
    /// the final revelation. The cases themselves come from the same model through LlmGameMaster.
    /// </summary>
    public sealed class StoryAgent : LlmAgent, IStoryTeller
    {
        private readonly OfflineStoryTeller _offline;
        private readonly Random _rng;
        public event Action<string> Degraded;

        public StoryAgent(LlmClient client, IJsonCodec json, string systemPrompt, OfflineStoryTeller offline = null, int? seed = null)
            : base(client, json, systemPrompt)
        {
            _offline = offline ?? new OfflineStoryTeller(seed);
            _rng = seed.HasValue ? new Random(seed.Value) : new Random();
        }

        public async Task<StoryArc> GenerateArc(GameContext ctx)
        {
            var input = new ArcInput
            {
                task = "arc",
                seed = _rng.Next(1, int.MaxValue),
                school_name = ctx.school_name,
                locations = ctx.locations,
                characters = ctx.characters.Select(c => new Prompts.CharacterBrief
                {
                    id = c.id, name = c.name, gender = c.gender, skill = c.skill, skill_detail = c.skill_detail, personality = c.personality,
                }).ToList(),
                detective = ctx.detective,
                total_cases = GameRun.TotalCases,
            };
            var arc = await Ask<StoryArc>(JsonCodec.ToJson(input), 2);
            if (arc == null || string.IsNullOrWhiteSpace(arc.premise) || string.IsNullOrWhiteSpace(arc.final_twist))
            {
                if (arc != null) LastError = "arc without premise or final twist";
                Degraded?.Invoke("The story was written offline.");
                return _offline.Pick(ctx);
            }
            return Repair(arc, ctx);
        }

        /// <summary>Fill gaps from an offline arc and cap the lengths (free tiers, small UI panels).</summary>
        public StoryArc Repair(StoryArc arc, GameContext ctx)
        {
            var spare = _offline.Pick(ctx);
            var threads = (arc.case_threads ?? new List<string>()).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => Clip(t, 300)).ToList();
            for (int i = threads.Count; i < GameRun.TotalCases; i++) threads.Add(spare.case_threads[i]);
            return new StoryArc
            {
                title = Clip(string.IsNullOrWhiteSpace(arc.title) ? spare.title : arc.title, 60),
                premise = Clip(arc.premise, 600),
                opening = Clip(string.IsNullOrWhiteSpace(arc.opening) ? spare.opening : arc.opening, 400),
                host_motive = Clip(arc.host_motive, 400),
                case_threads = threads.Take(GameRun.TotalCases).ToList(),
                final_twist = Clip(arc.final_twist, 900),
            };
        }

        public async Task<string> WriteEnding(StoryArc arc, GameContext ctx, IReadOnlyList<CaseFile> solved, IReadOnlyList<string> survivors)
        {
            var input = new EndingInput
            {
                task = "ending",
                school_name = ctx.school_name,
                arc = arc,
                detective = ctx.NameOf(ctx.detective),
                survivors = (survivors ?? new List<string>()).Select(ctx.NameOf).ToList(),
                solved_cases = (solved ?? new List<CaseFile>()).Select(c =>
                    $"Case {c.case_number} ({c.case_type}): {c.CanonicalTruthSummary(ctx)}").ToList(),
            };
            var r = await Ask<EndingOutput>(JsonCodec.ToJson(input), 2);
            if (r == null || string.IsNullOrWhiteSpace(r.ending))
            {
                Degraded?.Invoke("The final revelation was written offline.");
                return OfflineStoryTeller.Ending(arc, ctx, solved, survivors);
            }
            return Clip(r.ending, 1800);
        }

        [Serializable]
        public class ArcInput
        {
            public string task;
            public int seed;
            public string school_name;
            public List<string> locations;
            public List<Prompts.CharacterBrief> characters;
            public string detective;
            public int total_cases;
        }

        [Serializable]
        public class EndingInput
        {
            public string task;
            public string school_name;
            public StoryArc arc;
            public string detective;
            public List<string> survivors;
            public List<string> solved_cases;
        }

        [Serializable] public class EndingOutput { public string ending; }
    }

    // ================================================================== host + trial agent

    /// <summary>
    /// The second conversational agent (narrative/host_system_prompt.md): the Host's live lines and the class-trial
    /// debate. The Host never receives the culprit; trial statements go through the same leak check as NPC dialogue.
    /// </summary>
    public sealed class HostAgent : LlmAgent, IHostVoice
    {
        private readonly OfflineHost _offline;
        private static readonly string[] Expressions = { "neutral", "angry", "sad", "nervous" };

        public HostAgent(LlmClient client, IJsonCodec json, string systemPrompt, OfflineHost offline = null)
            : base(client, json, systemPrompt)
        {
            _offline = offline ?? new OfflineHost();
        }

        public async Task<string> Line(HostRequest req)
        {
            var ctx = req.Context;
            var c = req.Case;
            var a = c?.AutopsyOrDefault();
            var input = new LineInput
            {
                task = "line",
                @event = req.Event.ToString(),
                school = ctx?.school_name,
                premise = req.Arc?.premise,
                your_secret_motive = req.Arc?.host_motive,
                detective = ctx?.NameOf(req.DetectiveId),
                case_number = c?.case_number ?? 0,
                round = req.Round,
                rounds_total = CaseSession.RoundsPerCase,
                roll = req.Roll,
                clues_found = req.CluesFound,
                victim = c == null ? null : ctx?.NameOf(c.victim),
                crime_scene = c == null ? null : ctx?.DisplayLocation(c.crime_location),
                cause_of_death = a?.cause_of_death,
                students_alive = (ctx?.alive ?? new List<string>()).Select(id => ctx.NameOf(id)).ToList(),
                recent_dialogue = (req.RecentDialogue ?? new List<string>()).Skip(Math.Max(0, (req.RecentDialogue?.Count ?? 0) - 4)).ToList(),
            };
            var r = await Ask<LineOutput>(JsonCodec.ToJson(input));
            string line = Clip(SpeakerPrefix.Strip(r?.line), 280);
            if (string.IsNullOrEmpty(line)) return _offline.Pick(req.Event);
            if (c != null && LlmGameMaster.Leaks(line, new ActionRequest { Case = c, Context = ctx }))
            {
                LastError = "host line named the culprit";
                return _offline.Pick(req.Event);
            }
            var vocabulary = NameGuard.Vocabulary(ctx, c, req.Arc?.title, req.Arc?.premise, req.Arc?.opening, req.Arc?.host_motive);
            foreach (var l in req.RecentDialogue ?? new List<string>()) NameGuard.AddWords(vocabulary, l);
            var invented = NameGuard.Invented(line, vocabulary, ctx?.characters?.Select(ch => ch.name));
            if (invented.Count > 0)
            {
                LastError = "host line invented " + string.Join(", ", invented);
                return _offline.Pick(req.Event);
            }
            return line;
        }

        public async Task<List<TrialStatement>> TrialStatements(TrialRequest req)
        {
            var c = req.Case;
            var ctx = req.Context;
            if (c == null || ctx == null || req.Suspects == null || req.Suspects.Count == 0) return OfflineHost.Alibis(req);
            var a = c.AutopsyOrDefault();
            var input = new TrialInput
            {
                task = "trial",
                school = ctx.school_name,
                victim = ctx.NameOf(c.victim),
                crime_scene = ctx.DisplayLocation(c.crime_location),
                time_of_death_window = a.time_of_death_window,
                cause_of_death = a.cause_of_death,
                detective = ctx.NameOf(req.DetectiveId),
                evidence_on_the_table = (req.FoundClues ?? new List<string>()).Select(id => c.Find(id)).Where(v => v != null)
                    .Select(v => v.Title + ": " + v.Description).ToList(),
                suspects = req.Suspects.Select(id =>
                {
                    var ch = ctx.Character(id);
                    var s = c.npc_secrets.FirstOrDefault(x => x.character == id);
                    return new Suspect
                    {
                        id = id,
                        name = ctx.NameOf(id),
                        personality = ch?.personality,
                        role = c.IsSuicide ? "innocent" : id == c.killer ? "killer" : id == c.accomplice ? "accomplice" : "innocent",
                        alibi = s?.alibi ?? "",
                        is_lying = s != null && s.is_lying,
                        secret = s?.secret ?? "",
                    };
                }).ToList(),
            };
            var r = await Ask<TrialOutput>(JsonCodec.ToJson(input));
            return SanitizeTrial(r?.statements, req);
        }

        /// <summary>One statement per suspect, in suspect order; anything missing, too long or leaking -> the alibi.</summary>
        public List<TrialStatement> SanitizeTrial(List<TrialStatement> raw, TrialRequest req)
        {
            var result = new List<TrialStatement>();
            raw = raw ?? new List<TrialStatement>();
            var vocabulary = NameGuard.Vocabulary(req.Context, req.Case);
            foreach (var id in req.Suspects)
            {
                string name = req.Context.NameOf(id);
                var st = raw.FirstOrDefault(s => s != null && (string.Equals((s.speaker ?? "").Trim(), id, StringComparison.OrdinalIgnoreCase) ||
                                                               string.Equals((s.speaker ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase)));
                string text = Clip(SpeakerPrefix.Strip(st?.statement, name, id), 400);
                if (string.IsNullOrEmpty(text) || NameGuard.Invented(text, vocabulary, req.Context.characters?.Select(ch => ch.name)).Count > 0 ||
                    LlmGameMaster.Leaks(text, new ActionRequest { Case = req.Case, Context = req.Context, TargetNpc = id }))
                {
                    result.Add(OfflineHost.Alibi(req, id));
                    continue;
                }
                string expr = (st.expression ?? "").Trim().ToLowerInvariant();
                result.Add(new TrialStatement { speaker = id, statement = text, expression = Expressions.Contains(expr) ? expr : "neutral" });
            }
            return result;
        }

        [Serializable]
        public class LineInput
        {
            public string task, @event, school, premise, your_secret_motive, detective;
            public int case_number, round, rounds_total, roll, clues_found;
            public string victim, crime_scene, cause_of_death;
            public List<string> students_alive, recent_dialogue;
        }

        [Serializable] public class LineOutput { public string line; }

        [Serializable]
        public class TrialInput
        {
            public string task, school, victim, crime_scene, time_of_death_window, cause_of_death, detective;
            public List<string> evidence_on_the_table;
            public List<Suspect> suspects;
        }

        [Serializable]
        public class Suspect
        {
            public string id, name, personality, role, alibi;
            public bool is_lying;
            public string secret;
        }

        [Serializable] public class TrialOutput { public List<TrialStatement> statements; }
    }

    // ================================================================== music agent

    /// <summary>
    /// Music agent (narrative/music_system_prompt.md): picks the loop for the moment from a closed list.
    /// Anything outside <see cref="MusicState.allowed"/> is ignored, so it can only change the mood, never break the game.
    /// </summary>
    public sealed class MusicAgent : LlmAgent, IMusicDirector
    {
        public MusicAgent(LlmClient client, IJsonCodec json, string systemPrompt) : base(client, json, systemPrompt) { }

        public async Task<MusicChoice> Choose(MusicState state)
        {
            if (state?.allowed == null || state.allowed.Count == 0) return null;
            if (state.allowed.Count == 1) return new MusicChoice { track = state.allowed[0], reason = "only option" };
            var r = await Ask<MusicChoice>(JsonCodec.ToJson(state));
            string track = (r?.track ?? "").Trim().ToLowerInvariant();
            if (!state.allowed.Contains(track))
            {
                LastError = r == null ? LastError : $"track '{r.track}' is not allowed here";
                return null;
            }
            return new MusicChoice { track = track, reason = Clip(r.reason, 200) };
        }
    }
}
