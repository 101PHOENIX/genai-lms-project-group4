using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace MysteryGame.Core.Agents
{
    // ---------------------------------------------------------------------------------
    // Offline versions of the plot, host and music agents: used when an agent has no
    // provider/key, and as the automatic fallback whenever an LLM answer is unusable.
    // ---------------------------------------------------------------------------------

    /// <summary>Hand-written story arcs (brief §2 "Victory Condition": the final plot twist).</summary>
    public sealed class OfflineStoryTeller : IStoryTeller
    {
        private readonly Random _rng;
        public OfflineStoryTeller(int? seed = null) { _rng = seed.HasValue ? new Random(seed.Value) : new Random(); }

        private static readonly Func<string, StoryArc>[] Arcs =
        {
            school => new StoryArc
            {
                title = "The Graduation Exam",
                premise = $"You wake up inside {school}. Steel plates cover every window and the gates are welded shut. A voice on the speakers says nobody leaves until the 'final exam' is over.",
                opening = $"Good morning, dear students of {school}! The doors are locked, the phones are dead, and class is in session. The only way out? Get away with it... or catch whoever doesn't.",
                host_motive = "The Host is an AI proctor built by the school's board to rank students under pressure.",
                case_threads = new List<string>
                {
                    "The victim had found an old exam sheet with all the students' names and a ranking on it.",
                    "A sealed staff room is mentioned; the motive is linked to the ranking the board keeps.",
                    "The last motive reveals that someone among the students was promised freedom by the Host.",
                },
                final_twist = "The board never meant to let anyone graduate: the 'exam' was a test of whether students would turn on each other. By solving every case without breaking, the survivors failed the test on purpose and shut the proctor down from its own control room.",
            },
            school => new StoryArc
            {
                title = "The Forgotten Night",
                premise = $"Everyone at {school} lost the memory of one night. Since then the school has been sealed, and the Host insists the answer is 'inside you'.",
                opening = "Welcome back, sleepyheads! You all forgot something very important, and I won't tell you what. But I'll give you a hint each time someone... leaves us.",
                host_motive = "The Host wants the students to remember the night they covered up an accident together.",
                case_threads = new List<string>
                {
                    "The victim had started to remember fragments of the forgotten night and kept notes.",
                    "The motive ties back to an old accident in the school that the students never talk about.",
                    "The last case reveals who erased everyone's memory and why.",
                },
                final_twist = "The forgotten night was a fire in the old wing that the whole class hid together. The Host is the recorded voice of the student who was left behind, programmed to keep the school sealed until the truth came out. Now it has.",
            },
            school => new StoryArc
            {
                title = "The Broadcast",
                premise = $"{school} has been turned into a live show. Cameras watch every corridor, and the Host says the outside world is voting on who survives.",
                opening = "Lights, camera, ACCUSATION! Millions are watching, my darlings. Give them a mystery worth streaming, or the ratings will decide your fate!",
                host_motive = "The Host is a showrunner who sells the students' despair as entertainment.",
                case_threads = new List<string>
                {
                    "The victim had found that one of the cameras records sound in the dorms.",
                    "A student received secret messages from 'the audience' promising a way out.",
                    "The motive reveals the broadcast was never live: someone inside is helping the Host.",
                },
                final_twist = "There was never an audience. The 'broadcast' was a closed loop, and the Host was a former student who wanted to prove friendship breaks under pressure. The survivors cut the feed and walk out of a school that was never truly locked: the last door only opened from the inside.",
            },
        };

        public StoryArc Pick(GameContext ctx) => Arcs[_rng.Next(Arcs.Length)](ctx?.school_name ?? "the school");

        public Task<StoryArc> GenerateArc(GameContext context) => Task.FromResult(Pick(context));

        public Task<string> WriteEnding(StoryArc arc, GameContext ctx, IReadOnlyList<CaseFile> solved, IReadOnlyList<string> survivors) =>
            Task.FromResult(Ending(arc, ctx, solved, survivors));

        public static string Ending(StoryArc arc, GameContext ctx, IReadOnlyList<CaseFile> solved, IReadOnlyList<string> survivors)
        {
            string names = survivors == null ? "" : string.Join(", ", survivors.Select(id => ctx?.NameOf(id) ?? id));
            string cases = solved == null ? "" : string.Join(" ", solved.Select(c =>
                $"{ctx?.NameOf(c.victim) ?? c.victim} {(c.IsSuicide ? "chose to leave alone" : "was avenged")}."));
            return $"{arc?.final_twist ?? "The truth of the school stays locked inside its walls."}\n\n{cases}\n\nSurvivors: {names}.";
        }
    }

    /// <summary>Canned Host lines and alibi-only trial statements.</summary>
    public sealed class OfflineHost : IHostVoice
    {
        private readonly Random _rng;
        public OfflineHost(int? seed = null) { _rng = seed.HasValue ? new Random(seed.Value) : new Random(); }

        private static readonly Dictionary<HostEvent, string[]> Lines = new Dictionary<HostEvent, string[]>
        {
            { HostEvent.InvestigationStart, new[] { "The investigation begins! Seven rounds, little detective. Use them well.", "Go on, sniff around. Somebody here is hoping you don't." } },
            { HostEvent.DiceRoll, new[] { "The dice have spoken!", "Roll, roll, roll... fate is such a fun teacher.", "Tick tock. The trial gets closer with every throw." } },
            { HostEvent.LostTurn, new[] { "Ding-dong! Assembly time! Oh, did that waste your round? How tragic.", "Ding-dong! Surprise inspection! No investigating for you this round." } },
            { HostEvent.LastRound, new[] { "Last round! I hope you were taking notes.", "This is your final chance. After this, we vote." } },
            { HostEvent.TrialStart, new[] { "All rise! The class trial is now in session!", "Time to argue, accuse and vote. Choose wrong, and it's game over for everyone!" } },
            { HostEvent.VerdictCorrect, new[] { "Correct! How boring... I mean, congratulations.", "You got it. The punishment will proceed as scheduled!" } },
            { HostEvent.VerdictWrong, new[] { "Wrong! Oh dear, oh dear. The real culprit thanks you.", "Bzzzt! Wrong answer. School's over... forever." } },
        };

        public string Pick(HostEvent e) => Lines.TryGetValue(e, out var l) ? l[_rng.Next(l.Length)] : null;

        public Task<string> Line(HostRequest request) => Task.FromResult(Pick(request?.Event ?? HostEvent.DiceRoll));

        public Task<List<TrialStatement>> TrialStatements(TrialRequest request) => Task.FromResult(Alibis(request));

        /// <summary>Each suspect repeats their alibi (the pre-agent trial).</summary>
        public static List<TrialStatement> Alibis(TrialRequest req) =>
            (req?.Suspects ?? new List<string>()).Select(id => Alibi(req, id)).ToList();

        public static TrialStatement Alibi(TrialRequest req, string id)
        {
            var s = req?.Case?.npc_secrets?.FirstOrDefault(x => x.character == id);
            return new TrialStatement { speaker = id, statement = s?.alibi ?? "I have nothing to add.", expression = "neutral" };
        }
    }

    /// <summary>The fixed rules (MusicTracks.ByRules).</summary>
    public sealed class RuleMusicDirector : IMusicDirector
    {
        public Task<MusicChoice> Choose(MusicState state) =>
            Task.FromResult(new MusicChoice { track = MusicTracks.ByRules(state), reason = "rules" });
    }
}
