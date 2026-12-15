using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MysteryGame.Core
{
    // ---------------------------------------------------------------------------------
    // Infrastructure contracts. The game only talks to these interfaces.
    // Served by Llm.LlmGameMaster (Gemini / Groq / Pollinations) with MockGameMaster as the
    // offline fallback; tests use MockGameMaster directly.
    // ---------------------------------------------------------------------------------

    /// <summary>Generates the hidden Case File at the start of each case (master_system_prompt.md).</summary>
    public interface ICaseGenerator
    {
        Task<CaseFile> GenerateCase(GameContext context);
    }

    /// <summary>Answers one Detective action (inspect a room or talk to an NPC).</summary>
    public interface IGameMaster
    {
        Task<ActionResult> ResolveAction(ActionRequest request);
    }

    /// <summary>Everything the LLM needs to answer one action. Built by the game, never by the player.</summary>
    public sealed class ActionRequest
    {
        public CaseFile Case;
        public GameContext Context;
        public string DetectiveId;
        public string DetectiveSkill;
        public string Location;          // where the Detective is standing
        public string TargetNpc;         // null = inspect the room
        public string NpcSkill;          // skill of TargetNpc (if any)
        public string Text;              // the player's words, already word-limited
        public bool UsesOwnSkill;
        public bool AsksNpcSkill;
        public int TrustBefore;          // TargetNpc's trust (-2..+2)
        public int Round;
        public string Tier;              // dice tier this round: Basic | Targeted | Master
        public ICollection<string> FoundClues = new List<string>();
        public List<string> RecentDialogue = new List<string>(); // "Name: line", oldest first (LLM continuity)
    }

    /// <summary>The JSON the LLM must return for an action.</summary>
    [Serializable]
    public class ActionResult
    {
        public string speaker;                    // npc id, or "narrator"
        public string reply;                      // what the player reads
        public int trust_change;                  // -1, 0, +1
        public List<string> revealed_clues = new List<string>(); // ids from the Case File (k*, m*, f*)
        public string expression = "neutral";    // neutral | angry | sad | nervous (sprite to show; missing art -> neutral)

        public const string Narrator = "narrator";
    }

    // =================================================================================
    // The other AI agents (Core/Agents). Each has an LLM version and an offline one; the game
    // never waits on them longer than their timeout and never trusts their output unchecked.
    // =================================================================================

    /// <summary>Plot agent, part 2: the story of the whole playthrough (part 1 is the ICaseGenerator).</summary>
    public interface IStoryTeller
    {
        /// <summary>Once per run, before case 1: why the students are locked in and how the 3 cases connect.</summary>
        Task<StoryArc> GenerateArc(GameContext context);
        /// <summary>After the third verdict: the final revelation, built on the cases that were actually solved.</summary>
        Task<string> WriteEnding(StoryArc arc, GameContext context, IReadOnlyList<CaseFile> solved, IReadOnlyList<string> survivors);
    }

    /// <summary>The overarching plot. Hidden fields are only shown at the ending.</summary>
    [Serializable]
    public class StoryArc
    {
        public string title;                                     // shown on the ending screen
        public string premise;                                   // public: what the students are told when they wake up locked in
        public string opening;                                   // the Host's welcome speech (case 1)
        public string host_motive;                               // HIDDEN: what the Host really wants
        public List<string> case_threads = new List<string>();   // HIDDEN: one per case, guides the case generator
        public string final_twist;                               // HIDDEN: why they were really locked in

        /// <summary>The thread for case 1..3 ("" if missing).</summary>
        public string ThreadFor(int caseNumber) =>
            case_threads != null && caseNumber >= 1 && caseNumber <= case_threads.Count ? case_threads[caseNumber - 1] ?? "" : "";
    }

    public enum HostEvent { InvestigationStart, DiceRoll, LostTurn, LastRound, TrialStart, VerdictCorrect, VerdictWrong }

    /// <summary>What the Host may know: public facts only (never the culprit).</summary>
    public sealed class HostRequest
    {
        public HostEvent Event;
        public GameContext Context;
        public CaseFile Case;            // used for public facts and the leak check, never sent whole
        public StoryArc Arc;
        public string DetectiveId;
        public int Round;
        public int Roll;
        public int CluesFound;
        public List<string> RecentDialogue = new List<string>();
    }

    public sealed class TrialRequest
    {
        public CaseFile Case;
        public GameContext Context;
        public string DetectiveId;
        public List<string> Suspects = new List<string>();
        public List<string> FoundClues = new List<string>();   // ids the Detective has
    }

    [Serializable]
    public class TrialStatement
    {
        public string speaker;               // npc id
        public string statement;
        public string expression = "neutral";
    }

    /// <summary>The second conversational agent: the Host's live lines and the trial debate.</summary>
    public interface IHostVoice
    {
        /// <summary>One or two sentences, or null to stay silent.</summary>
        Task<string> Line(HostRequest request);
        /// <summary>One statement per suspect for the class trial (never null; falls back to the alibis).</summary>
        Task<List<TrialStatement>> TrialStatements(TrialRequest request);
    }

    /// <summary>Music agent input: the moment of the game, and the loops it may choose from.</summary>
    [Serializable]
    public class MusicState
    {
        public string screen;                 // title | incident | investigation | trial
        public int case_number;
        public int round, rounds_left;
        public int clues_found, key_clues_found, key_clues_total;
        public int lowest_trust;              // -2..+2 among the suspects
        public string last_event;             // e.g. "rolled a 1 (few actions)", "found key clue", "entered the trial"
        public string current_track;
        public List<string> allowed = new List<string>();
    }

    [Serializable]
    public class MusicChoice
    {
        public string track;
        public string reason;
    }

    /// <summary>Music agent: picks the loop for the moment. Null = keep what is playing.</summary>
    public interface IMusicDirector
    {
        Task<MusicChoice> Choose(MusicState state);
    }

    /// <summary>Music ids = file names in Resources/Audio/Music (see GameAudio).</summary>
    public static class MusicTracks
    {
        public const string Exploration = "exploration";
        public const string CrimeDiscovery = "crime_discovery";
        public const string Investigation = "investigation";
        public const string InvestigationLate = "investigation_late";
        public const string Trial = "trial";
        public const string Victory = "victory";
        public const string GameOver = "game_over";

        /// <summary>The loops the music agent may pick on each screen (stingers are never its call).</summary>
        public static List<string> AllowedOn(string screen)
        {
            switch (screen)
            {
                case "incident": return new List<string> { CrimeDiscovery, Exploration };
                case "investigation": return new List<string> { Investigation, InvestigationLate, CrimeDiscovery, Exploration };
                case "trial": return new List<string> { Trial, InvestigationLate };
                default: return new List<string> { Exploration };
            }
        }

        /// <summary>The rule-based choice: what plays at once, and the offline music director.</summary>
        public static string ByRules(MusicState s)
        {
            switch (s?.screen)
            {
                case "incident": return CrimeDiscovery;
                case "investigation": return s.round > 0 && s.rounds_left <= 1 ? InvestigationLate : Investigation;
                case "trial": return Trial;
                default: return Exploration;
            }
        }
    }
}
