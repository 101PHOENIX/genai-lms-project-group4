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

    /// <summary>Where each NPC is standing during a round. Re-rolled every round so the school feels alive.</summary>
    public static class Whereabouts
    {
        public static Dictionary<string, string> Place(IEnumerable<string> npcIds, IReadOnlyList<string> locations, Random rng,
                                                       string dormPrefix = "dorm_")
        {
            var result = new Dictionary<string, string>();
            if (locations.Count == 0) return result;
            foreach (var id in npcIds)
            {
                // 1 in 3 chance the NPC is in their own dorm, otherwise any location.
                string own = dormPrefix + id;
                result[id] = locations.Contains(own) && rng.Next(3) == 0 ? own : locations[rng.Next(locations.Count)];
            }
            return result;
        }
    }
}
