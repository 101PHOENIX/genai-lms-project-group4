using System;
using System.Collections.Generic;
using System.Linq;

namespace MysteryGame.Core
{
    public enum RunPhase { InCase, Victory, GameOver }

    /// <summary>
    /// One whole playthrough: 3 cases, survivors carried between them (brief §2 "Progression").
    /// Pure logic; the Unity layer drives it.
    /// </summary>
    public sealed class GameRun
    {
        public const int TotalCases = 3;

        public GameContext Context { get; }
        public string DetectiveId { get; }
        public List<string> Alive { get; }
        public int CaseNumber { get; private set; } = 1;
        public RunPhase Phase { get; private set; } = RunPhase.InCase;
        public CaseSession Session { get; private set; }
        public List<CaseFile> SolvedCases { get; } = new List<CaseFile>();
        /// <summary>The overarching story of this playthrough (plot agent). Null until generated.</summary>
        public StoryArc Arc { get; set; }

        public GameRun(GameContext context, string detectiveId)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
            if (context.Character(detectiveId) == null) throw new ArgumentException($"Unknown character '{detectiveId}'");
            DetectiveId = detectiveId;
            Alive = context.characters.Select(c => c.id).ToList();
        }

        /// <summary>The world state to send to the case generator for the current case.</summary>
        public GameContext ContextForCurrentCase()
        {
            var ctx = Context.Snapshot(Alive, DetectiveId, CaseNumber, SolvedCases.Select(c => c.case_type));
            if (Arc != null)
            {
                ctx.story_premise = Arc.premise ?? "";
                ctx.story_thread = Arc.ThreadFor(CaseNumber);
            }
            ctx.previous_cases = SolvedCases.Select(c =>
                $"Case {c.case_number} ({c.case_type}): {Context.NameOf(c.victim)} died in {Context.DisplayLocation(c.crime_location)}" +
                (c.IsSuicide ? " by their own hand" : $"; {Context.NameOf(c.killer)} was the killer") + $". Motive: {c.motive}").ToList();
            return ctx;
        }

        public CaseSession StartCase(CaseFile caseFile, IDice dice)
        {
            if (Phase != RunPhase.InCase) throw new InvalidOperationException($"Run is over ({Phase})");
            Session = new CaseSession(caseFile, DetectiveId, Alive, dice);
            return Session;
        }

        /// <summary>NPCs that can be questioned this case (alive, not the Detective, not the victim).</summary>
        public IEnumerable<string> Suspects =>
            Alive.Where(id => id != DetectiveId && (Session == null || id != Session.Case.victim));

        /// <summary>Every place that can be visited this case (common rooms + dorms of everyone alive, victim included).</summary>
        public List<string> Locations => Context.AllLocations(Alive);

        /// <summary>Cast the trial vote. Returns true if correct. Advances to the next case or ends the run.</summary>
        public bool ResolveTrial(string accusedId)
        {
            if (Session == null) throw new InvalidOperationException("No case running");
            bool correct = Session.Vote(accusedId);
            if (!correct) { Phase = RunPhase.GameOver; return false; }

            foreach (var id in Session.Eliminated()) Alive.Remove(id);
            SolvedCases.Add(Session.Case);
            if (CaseNumber >= TotalCases) Phase = RunPhase.Victory;
            else CaseNumber++;
            return true;
        }
    }

    /// <summary>Where each NPC is standing. Placed once when the investigation starts; they stay put for the whole case.</summary>
    public static class Whereabouts
    {
        /// <param name="pinned">NPCs that must stand in a given place (e.g. the owner of a skill that opens a key clue
        /// waits in that clue's room, so the clue can always be reached). Unknown NPCs / places are ignored.</param>
        public static Dictionary<string, string> Place(IEnumerable<string> npcIds, IReadOnlyList<string> locations, Random rng,
                                                       string dormPrefix = "dorm_", IReadOnlyDictionary<string, string> pinned = null)
        {
            var result = new Dictionary<string, string>();
            if (locations.Count == 0) return result;
            foreach (var id in npcIds)
            {
                if (pinned != null && pinned.TryGetValue(id, out var at) && locations.Contains(at)) { result[id] = at; continue; }
                // 1 in 3 chance the NPC is in their own dorm, otherwise any location.
                string own = dormPrefix + id;
                result[id] = locations.Contains(own) && rng.Next(3) == 0 ? own : locations[rng.Next(locations.Count)];
            }
            return result;
        }

        /// <summary>
        /// For every skill-locked key clue, the NPC (among <paramref name="npcIds"/>) who has that skill, pinned to the
        /// clue's room. First clue wins if one NPC opens two clues in different rooms.
        /// </summary>
        public static Dictionary<string, string> SkillOwnersAtClues(CaseFile c, GameContext ctx, IEnumerable<string> npcIds,
                                                                    IEnumerable<string> foundClues = null)
        {
            var pins = new Dictionary<string, string>();
            if (c?.key_clues == null || ctx == null) return pins;
            var found = new HashSet<string>(foundClues ?? Enumerable.Empty<string>());
            var npcs = npcIds.ToList();
            foreach (var k in c.key_clues)
            {
                if (string.IsNullOrEmpty(k.requires_skill) || found.Contains(k.id)) continue;
                var owner = npcs.FirstOrDefault(id => !pins.ContainsKey(id) && ctx.SkillOf(id) == k.requires_skill);
                if (owner != null) pins[owner] = k.location;
            }
            return pins;
        }
    }
}
