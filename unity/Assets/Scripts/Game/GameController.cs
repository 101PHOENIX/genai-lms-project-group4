using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MysteryGame.Art;
using MysteryGame.Audio;
using MysteryGame.Core;
using MysteryGame.Core.Agents;
using MysteryGame.Core.Llm;
using MysteryGame.Net;
using MysteryGame.UI;
using UnityEngine;

namespace MysteryGame
{
    public enum GameScreen { Title, CharacterSelect, Incident, Investigation, Trial, Verdict, Ending }

    public struct LogEntry
    {
        public string Speaker;     // npc id, detective id, "narrator" or "host"
        public string Text;
        public string Expression;
    }

    /// <summary>
    /// The game's state machine. Owns the run, talks to the infrastructure interfaces and tells
    /// the UI to refresh. Every player interaction is a public method here, so UI, tests and
    /// debug tools all drive the game the same way.
    /// </summary>
    public sealed class GameController : MonoBehaviour
    {
        public static GameController Instance { get; private set; }

        [Header("Data")]
        [Tooltip("Copy of narrative/game_context.json in Assets/Resources")]
        [SerializeField] private string contextResource = "Data/game_context";

        [Tooltip("System prompt of the case generator (copy of narrative/master_system_prompt.md)")]
        [SerializeField] private string casePromptResource = "Data/master_system_prompt";
        [Tooltip("System prompt for each Detective action (copy of narrative/action_system_prompt.md)")]
        [SerializeField] private string actionPromptResource = "Data/action_system_prompt";
        [Tooltip("Plot agent: story arc + ending (copy of narrative/plot_system_prompt.md)")]
        [SerializeField] private string plotPromptResource = "Data/plot_system_prompt";
        [Tooltip("Host agent: Host lines + trial debate (copy of narrative/host_system_prompt.md)")]
        [SerializeField] private string hostPromptResource = "Data/host_system_prompt";
        [Tooltip("Music agent (copy of narrative/music_system_prompt.md)")]
        [SerializeField] private string musicPromptResource = "Data/music_system_prompt";
        [Tooltip("Event reactions (copy of narrative/reaction_system_prompt.md); uses the host agent's model")]
        [SerializeField] private string reactionPromptResource = "Data/reaction_system_prompt";

        [Header("Game Master")]
        [Tooltip("Off = every agent offline (scripted). On = local Ollama from llm_config.json, with the offline version as automatic fallback.")]
        [SerializeField] private bool useLlm = true;
        [Tooltip("0 = random every run")]
        [SerializeField] private int seed = 0;
        [Tooltip("Fake latency of the offline Game Master (tests the loading screens)")]
        [SerializeField] private int mockLatencyMs = 1500;
        [Tooltip("Demo safety: fixed d6 sequence (empty = real random dice)")]
        [SerializeField] private int[] demoDice = new int[0];
        [Tooltip("Live images for the crime scene and key clues via Cloudflare FLUX.2 klein 4B; falls back to room art if unavailable")]
        [SerializeField] private bool useLiveImages = true;
        [Tooltip("Animal Crossing-style gibberish voices for every dialogue line (synthesised, no model or network)")]
        [SerializeField] private bool animaleseVoices = true;
        [Tooltip("Characters react on their own to events (body found, evidence in their room, trust +2/-2, accusation, verdict)")]
        [SerializeField] private bool eventReactions = true;

        // ---- infrastructure (swap these for the real LLM / image clients)
        public ICaseGenerator CaseGenerator { get; set; }
        public IGameMaster GameMaster { get; set; }
        public IImageSource Images { get; set; }
        public Func<IDice> DiceFactory { get; set; }
        /// <summary>Plot agent, story part: arc before case 1, final revelation after case 3.</summary>
        public IStoryTeller Story { get; set; }
        /// <summary>Second conversational agent: the Host's live lines and the trial debate.</summary>
        public IHostVoice HostVoice { get; set; }
        /// <summary>Music agent: picks the loop; RuleMusicDirector = fixed rules.</summary>
        public IMusicDirector MusicDirector { get; set; }
        /// <summary>Event reactions: bakes each case's reaction bank (LLM, or offline lines).</summary>
        public IReactionWriter ReactionWriter { get; set; } = new OfflineReactions();
        /// <summary>Shown on the title screen: one line per agent with its provider/model.</summary>
        public string GameMasterLabel { get; set; } = "Offline (scripted)";

        // ---- state the UI reads
        public GameContext Context { get; private set; }
        public GameRun Run { get; private set; }
        public CaseSession Session => Run?.Session;
        public GameScreen Screen { get; private set; } = GameScreen.Title;
        public bool Busy { get; private set; }
        public string CurrentLocation { get; private set; }
        public Dictionary<string, string> NpcLocations { get; private set; } = new Dictionary<string, string>();
        public RoundAllowance? LastRoll { get; private set; }
        public List<LogEntry> Log { get; } = new List<LogEntry>();
        public List<string> FoundOrder { get; } = new List<string>();   // clue ids in discovery order
        public bool? LastVerdictCorrect { get; private set; }
        public CaseFile LastJudgedCase { get; private set; }
        public string LastVote { get; private set; }
        /// <summary>The trial debate (host agent). Null while it is being written.</summary>
        public List<TrialStatement> TrialStatements { get; private set; }
        /// <summary>The Host's reaction to the last vote. Null until it arrives.</summary>
        public string VerdictHostLine { get; private set; }
        /// <summary>The final revelation (plot agent). Null while it is being written.</summary>
        public string EndingText { get; private set; }
        /// <summary>Why the music agent picked the current loop (debug overlay / logs).</summary>
        public string MusicReason { get; private set; }
        /// <summary>This case's reaction lines (offline until the model's lines arrive). Null with reactions off.</summary>
        public ReactionBank Reactions { get; private set; }
        /// <summary>What the characters say about the last vote (verdict screen), speaker first.</summary>
        public List<LogEntry> VerdictReactions { get; } = new List<LogEntry>();
        private readonly HashSet<string> _reacted = new HashSet<string>(); // "event:key" already shown this case

        /// <summary>Something changed: the UI redraws the current screen.</summary>
        public event Action Changed;
        /// <summary>A player-facing message (validation error, network problem).</summary>
        public event Action<string> Notice;
        /// <summary>A clue was found for the first time (play chime, flash the sidebar).</summary>
        public event Action<ClueView> ClueFound;

        private GameUI _ui;
        private System.Random _rng;
        // Bumped whenever the run is abandoned or a new case starts: async results from an older epoch are discarded.
        private int _epoch;

        public const string Host = "host";

        private void Awake()
        {
            QualitySettings.vSyncCount = 0; // Disables VSync so targetFrameRate takes effect
            Application.targetFrameRate = 60; // Caps the frame rate to 60 FPS
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;

            var json = Resources.Load<TextAsset>(contextResource);
            if (json == null) throw new InvalidOperationException($"Missing Resources/{contextResource}.json");
            Context = JsonUtility.FromJson<GameContext>(json.text);

            _rng = seed == 0 ? new System.Random() : new System.Random(seed);
            int? fixedSeed = seed == 0 ? (int?)null : seed;
            var mock = new MockGameMaster(fixedSeed, mockLatencyMs);
            CaseGenerator = mock;
            GameMaster = mock;
            Story = new OfflineStoryTeller(fixedSeed);
            HostVoice = new OfflineHost(fixedSeed);
            MusicDirector = new RuleMusicDirector();
            if (useLlm) ConnectLlm(new MockGameMaster(fixedSeed));
            DiceFactory = () => demoDice != null && demoDice.Length > 0 ? new ScriptedDice(demoDice) : (IDice)new RandomDice();
            Images = useLiveImages ? new LiveImageSource(gameObject.AddComponent<LiveImageQueue>()) : new PlaceholderImageSource();

            gameObject.AddComponent<GameAudio>();
            if (animaleseVoices) gameObject.AddComponent<Animalese>();
            _ui = new GameUI(this);
            SetScreen(GameScreen.Title);
        }

        /// <summary>
        /// Swap the offline agents for the LLM ones: plot, dialogue ("BuLLe"), host and music, each with its own
        /// provider/model from llm_config.json (see LlmBootstrap / Core/Agents/AgentFactory).
        /// </summary>
        private void ConnectLlm(MockGameMaster offline)
        {
            string Prompt(string resource)
            {
                var asset = Resources.Load<TextAsset>(resource);
                if (asset == null) Debug.LogError($"[LLM] Missing Resources/{resource}.txt: that agent plays offline.");
                return asset?.text;
            }
            var prompts = new AgentPrompts
            {
                Case = Prompt(casePromptResource),
                Action = Prompt(actionPromptResource),
                Plot = Prompt(plotPromptResource),
                Host = Prompt(hostPromptResource),
                Music = Prompt(musicPromptResource),
                Reactions = eventReactions ? Prompt(reactionPromptResource) : null,
            };
            var settings = LlmBootstrap.LoadSettings(out string source);
            var agents = LlmBootstrap.CreateAgents(settings, prompts, offline, seed == 0 ? (int?)null : seed);
            agents.Degraded += message => RaiseNotice(message);

            // Fully offline keeps the slower mock (it exercises the loading screens).
            if (!(agents.Cases is MockGameMaster)) CaseGenerator = agents.Cases;
            if (!(agents.Dialogue is MockGameMaster)) GameMaster = agents.Dialogue;
            Story = agents.Story;
            HostVoice = agents.Host;
            MusicDirector = agents.Music;
            ReactionWriter = agents.Reactions ?? new OfflineReactions();
            GameMasterLabel = agents.Summary().Replace(" | ", "\n");
            Debug.Log($"[LLM] Agents: {agents.Summary()} (config: {source})");
            _agents = agents;
            _ = agents.WarmUp(); // local models: load them and cache their system prompts while the player is on the title screen
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            _epoch++;
            _agents?.UnloadLocalModels();
            _ui?.Dispose();
        }

        // ================================================================== flow

        public void GoToCharacterSelect()
        {
            // Plot agent starts writing the story while the player picks a Detective (it doesn't need to know who).
            _arcTask = GenerateArcSafe(Context.Snapshot(Context.characters.Select(c => c.id), "", 1));
            SetScreen(GameScreen.CharacterSelect);
        }

        private Task<StoryArc> _arcTask;
        private AgentSet _agents;

        public void BackToTitle()
        {
            _epoch++;
            Busy = false;
            CaseFailed = false;
            Run = null;
            SetScreen(GameScreen.Title);
        }

        public async void ChooseDetective(string characterId)
        {
            if (Busy || Screen != GameScreen.CharacterSelect) return;
            Run = new GameRun(Context, characterId);
            await StartCase();
        }

        /// <summary>The last case generation failed: the incident screen offers Retry (the run and its survivors are kept).</summary>
        public bool CaseFailed { get; private set; }

        /// <summary>Try the failed case generation again, keeping the run (case number, survivors, story arc).</summary>
        public async void RetryCase()
        {
            if (Busy || !CaseFailed || Run == null) return;
            await StartCase();
        }

        private async Task StartCase()
        {
            int epoch = ++_epoch;
            _trialAnnounced = false;
            CaseFailed = false;
            var run = Run;
            Busy = true;
            bool ok = false;
            try
            {
                Log.Clear();
                FoundOrder.Clear();
                LastRoll = null;
                TrialStatements = null;
                VerdictHostLine = null;
                SetScreen(GameScreen.Incident); // alarm + fade play while the case is generated
                GameAudio.Play(Sfx.Alarm);

                if (epoch != _epoch) return; // a subscriber left during SetScreen
                bool needsArc = run.Arc == null;
                float caseFrom = needsArc ? 0.30f : 0f;
                if (needsArc)
                {
                    SetLoading("Writing the story of this school year...", 0f, caseFrom, 6f);
                    // Plot agent: the story of the whole run, before case 1 (its thread goes into every case prompt).
                    var early = _arcTask;
                    _arcTask = null;
                    run.Arc = early != null ? await early : await GenerateArcSafe(run.ContextForCurrentCase());
                    // The arc may share a local model with the dialogue: re-cache the dialogue prompt while the player reads the incident.
                    if (_agents != null) _ = _agents.WarmUp();
                    if (epoch != _epoch) return;
                    if (CaseGenerator is LlmGameMaster) Debug.Log($"[Plot agent] arc '{run.Arc.title}': {run.Arc.premise}");
                }
                SetLoading("Writing the case file...", caseFrom, 0.70f, CaseGenerator is LlmGameMaster ? 10f : 1f);
                var caseFile = await CaseGenerator.GenerateCase(run.ContextForCurrentCase());
                if (epoch != _epoch) return; // player left meanwhile
                if (caseFile == null) throw new InvalidOperationException("Case generator returned no case.");
                run.StartCase(caseFile, DiceFactory());
                if (CaseGenerator is LlmGameMaster llm) Debug.Log("[LLM] case " + run.CaseNumber + ":\n" + llm.LastCaseReport);
                Images.Prefetch(caseFile, run.ContextForCurrentCase(), _rng.Next());
                PrepareReactions(caseFile, run, epoch);
                // Show the generated crime scene (FLUX.2 klein 4B first) rather than the composite photo, but never
                // keep the player waiting too long: past crimeSceneWaitSeconds the fallback shows and the real one swaps in later.
                SetLoading("Drawing the crime scene...", 0.70f, 1f, 7f);
                float giveUpAt = Time.realtimeSinceStartup + crimeSceneWaitSeconds;
                while (!Images.IsSettled(ImageKeys.CrimeScene) && Time.realtimeSinceStartup < giveUpAt)
                {
                    await Task.Delay(100);
                    if (epoch != _epoch) return;
                }
                SetLoading("Ready", 1f, 1f, 1f);
                if (run.CaseNumber == 1 && !string.IsNullOrWhiteSpace(run.Arc?.opening)) AddLog(Host, run.Arc.opening);
                AddLog(Host, caseFile.host_announcement);
                ok = true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            finally
            {
                if (epoch == _epoch)
                {
                    Busy = false;
                    if (ok) RaiseChanged();
                    else
                    {
                        // Keep the run: losing cases already solved to one network error would end the game.
                        CaseFailed = true;
                        SetLoading("The Game Master could not create the case.", 0f, 0f, 1f);
                        RaiseNotice("The Game Master could not create the case. Press Retry.", epoch);
                        if (epoch == _epoch) RaiseChanged();
                    }
                }
            }
        }

        public void BeginInvestigation()
        {
            if (Session == null || Session.Phase != CasePhase.Incident) return;
            Session.BeginInvestigation();
            CurrentLocation = Session.Case.crime_location;
            ShuffleNpcs();
            GameAudio.Play(Sfx.Door);
            SetScreen(GameScreen.Investigation);
            // Everyone reacts to the body (liars are uneasy, the rest shocked), then the Host opens the investigation.
            foreach (var kv in Reactions?.All(ReactionEvents.BodyDiscovered) ?? Enumerable.Empty<KeyValuePair<string, ReactionLine>>())
                React(ReactionEvents.BodyDiscovered, kv.Key);
            RaiseChanged();
            HostSay(HostEvent.InvestigationStart);
        }

        // ================================================================== investigation

        // ================================================================== loading (incident screen bar)

        /// <summary>What is being prepared now ("Writing the case file..."), for the loading screen.</summary>
        public string LoadingStage { get; private set; } = "";
        /// <summary>The bar fills from LoadingFrom towards LoadingTo while the stage runs (expected LoadingSeconds).</summary>
        public float LoadingFrom { get; private set; }
        public float LoadingTo { get; private set; }
        public float LoadingSeconds { get; private set; } = 5f;
        public float LoadingStartedAt { get; private set; }

        [Tooltip("Longest wait for the generated crime scene before showing the fallback photo (it still swaps in later)")]
        [SerializeField] private float crimeSceneWaitSeconds = 10f;

        private void SetLoading(string stage, float from, float to, float expectedSeconds)
        {
            LoadingStage = stage;
            LoadingFrom = from;
            LoadingTo = to;
            LoadingSeconds = Mathf.Max(0.5f, expectedSeconds);
            LoadingStartedAt = Time.realtimeSinceStartup;
        }

        /// <summary>0..1 for the bar: eases towards the end of the current stage, never reaching it until the stage ends.</summary>
        public float LoadingProgress
        {
            get
            {
                float t = Time.realtimeSinceStartup - LoadingStartedAt;
                return LoadingFrom + (LoadingTo - LoadingFrom) * 0.95f * (1f - Mathf.Exp(-t / LoadingSeconds));
            }
        }

        public bool CanRoll => Session != null && Session.Phase == CasePhase.Investigation && Session.ActionsLeft == 0 && !Busy;

        /// <summary>The Detective still has points this round and may give them up.</summary>
        public bool CanEndRound => Session != null && Session.Phase == CasePhase.Investigation && Session.ActionsLeft > 0 && !Busy;

        /// <summary>Give up the points left this round. On the last round this ends the investigation.</summary>
        public void EndRoundEarly()
        {
            if (!CanEndRound) return;
            int left = Session.ActionsLeft;
            Session.EndRoundEarly();
            AddLog(ActionResult.Narrator, $"You end round {Session.Round} with {left} action point{(left == 1 ? "" : "s")} unused.");
            AfterTurn();
        }

        public void MoveTo(string location)
        {
            if (Busy || Session == null || Session.Phase != CasePhase.Investigation || !Run.Locations.Contains(location)) return;
            CurrentLocation = location;
            GameAudio.Play(Sfx.Footsteps);
            RaiseChanged();
        }

        /// <summary>Rolls for the round and returns the face (null if a roll is not allowed now). The UI animates the die.</summary>
        public int? RollDice(bool playSound = true)
        {
            if (!CanRoll) return null;
            var a = Session.RollForRound();
            LastRoll = a;
            if (playSound) GameAudio.Play(Sfx.Dice);
            // NPCs stay where they were placed at the start of the case (BeginInvestigation): no shuffle per round.
            AddLog(ActionResult.Narrator, $"Round {Session.Round}: you rolled a {a.Roll} ({Describe(a)}).");
            bool lost = a.Tier == ActionTier.LostTurn;
            bool trialNext = Session.Phase == CasePhase.Trial; // a lost last round goes straight to the trial
            if (!trialNext)
            {
                // Host agent reacts to the roll (the lost-turn assembly is its line); music agent re-reads the tension.
                HostSay(lost ? HostEvent.LostTurn : Session.RoundsRemaining == 0 ? HostEvent.LastRound : HostEvent.DiceRoll, a.Roll);
                UpdateMusic(lost ? "rolled a 1: the Host wasted the round" : $"rolled a {a.Roll} ({a.Tier})");
            }
            else if (lost) AddLog(Host, new OfflineHost().Pick(HostEvent.LostTurn));
            AfterTurn();
            return a.Roll;
        }

        /// <summary>Null if allowed, otherwise the reason to show next to the input.</summary>
        public string Validate(string text, string targetNpc, bool useOwnSkill, bool askNpcSkill)
        {
            if (Session == null) return "No case running.";
            if (askNpcSkill && targetNpc == null) return "Choose someone to ask for their skill.";
            if (useOwnSkill && !Context.Character(Run.DetectiveId).HasSkill) return "Your character has no Special Skill yet.";
            return Session.CheckAction(text, targetNpc, useOwnSkill, askNpcSkill);
        }

        public List<string> NpcsHere() => Run == null ? new List<string>() : Run.Suspects.Where(id => NpcLocations.TryGetValue(id, out var l) && l == CurrentLocation).ToList();

        /// <summary>Resolves one action. Returns true if it was consumed; false if it was refused or the Game Master
        /// gave no answer (the UI then gives the typed text back so the player can retry).</summary>
        public async Task<bool> SubmitAction(string text, string targetNpc, bool useOwnSkill, bool askNpcSkill)
        {
            if (Busy || Session == null) return false;
            if (targetNpc != null && NpcLocations.TryGetValue(targetNpc, out var where) && where != CurrentLocation)
            { RaiseNotice($"{Context.NameOf(targetNpc)} is not here."); return false; }

            string error = Validate(text, targetNpc, useOwnSkill, askNpcSkill);
            if (error != null) { GameAudio.Play(Sfx.Error); RaiseNotice(error); return false; }

            int epoch = _epoch;
            var run = Run;
            var session = run.Session;
            var request = new ActionRequest
            {
                Case = session.Case,
                Context = run.ContextForCurrentCase(),
                DetectiveId = run.DetectiveId,
                DetectiveSkill = Context.SkillOf(run.DetectiveId),
                Location = CurrentLocation,
                TargetNpc = targetNpc,
                NpcSkill = targetNpc != null ? Context.SkillOf(targetNpc) : null,
                Text = text,
                UsesOwnSkill = useOwnSkill,
                AsksNpcSkill = askNpcSkill,
                TrustBefore = targetNpc != null ? session.Trust.Get(targetNpc) : 0,
                Round = session.Round,
                Tier = session.Current.HasValue ? session.Current.Value.Tier.ToString() : "Basic",
                FoundClues = session.FoundClues.ToList(),
                RecentDialogue = Log.Skip(Math.Max(0, Log.Count - 6)) // enough for continuity; every line costs prompt time
                    .Where(e => e.Speaker != Host) // the Host's own lines taught small models to answer "HOST: HOST: ..."
                    .Select(e => (string.IsNullOrEmpty(SpeakerName(e.Speaker)) ? "Narrator" : SpeakerName(e.Speaker)) + ": " + e.Text).ToList(),
            };
            Busy = true;
            int before = Log.Count;
            AddLog(run.DetectiveId, text);
            int ownLine = Log.Count > before ? before : -1; // index of the player's line
            RaiseChanged();
            if (epoch != _epoch) return false; // a subscriber left the run

            ActionResult res = null;
            try
            {
                res = await GameMaster.ResolveAction(request);
            }
            catch (Exception e)
            {
                Debug.LogException(e); // network / parsing failure: handled below as "no answer"
            }

            if (epoch != _epoch) return false; // run abandoned while waiting: discard the answer

            if (res == null || string.IsNullOrEmpty(res.reply))
            {
                // Not consumed: the player can retry the same action. Take the unanswered line back out of the log
                // so it is neither shown twice nor sent to the LLM as dialogue on the retry.
                if (ownLine >= 0 && ownLine < Log.Count && Log[ownLine].Speaker == run.DetectiveId) Log.RemoveAt(ownLine);
                Busy = false;
                RaiseNotice("No answer from the Game Master. Try again.", epoch);
                if (epoch == _epoch) AfterTurn();
                return false;
            }

            // 1) commit all game state first...
            var revealed = (res.revealed_clues ?? new List<string>())
                .Where(id => session.Case.Find(id) != null && !session.FoundClues.Contains(id)).Distinct().ToList();
            // "Who is the killer?" never reaches the LLM and is always deflected (IsCheatQuestion): it costs nothing.
            bool free = revealed.Count == 0 && !useOwnSkill && !askNpcSkill && MockGameMaster.IsCheatQuestion(text);
            session.CompleteAction(targetNpc, res.trust_change, revealed, DiceRules.Cost(targetNpc != null, useOwnSkill, askNpcSkill), free);
            AddLog(string.IsNullOrEmpty(res.speaker) ? ActionResult.Narrator : res.speaker, res.reply, res.expression);
            if (free) AddLog(ActionResult.Narrator, "(No action points spent: nobody will just tell you who did it.)");
            if (targetNpc != null && res.trust_change != 0)
                AddLog(ActionResult.Narrator, $"{Context.NameOf(targetNpc)}'s trust {(res.trust_change > 0 ? "rises" : "drops")} ({session.Trust.Get(targetNpc):+0;-0;0}).");
            // Reactions: the owner of the room where key evidence turned up, and trust reaching +2 / -2.
            foreach (var id in revealed) React(ReactionEvents.KeyClueFound, id);
            if (targetNpc != null && res.trust_change != 0)
            {
                int t = session.Trust.Get(targetNpc);
                if (t >= TrustTracker.Max) React(ReactionEvents.TrustWarm, targetNpc);
                else if (t <= TrustTracker.Min) React(ReactionEvents.TrustCold, targetNpc);
            }
            FoundOrder.AddRange(revealed);
            Busy = false;

            // 2) ...then presentation (subscriber errors are logged, never break the game state)
            if (!Animalese.Active) GameAudio.Play(Sfx.Blip); // the voiced line replaces the blip
            foreach (var id in revealed)
            {
                if (epoch != _epoch) return true; // a subscriber left the run (e.g. BackToTitle)
                GameAudio.Play(Sfx.Clue);
                Raise(ClueFound, session.Case.Find(id), epoch);
            }
            if (epoch != _epoch) return true;
            bool keyClue = revealed.Any(id => session.Case.key_clues.Any(k => k.id == id));
            if (session.Phase == CasePhase.Investigation && (keyClue || res.trust_change < 0))
                UpdateMusic(keyClue ? "found a key clue" : $"{Context.NameOf(targetNpc)} turned hostile");
            AfterTurn();
            return true;
        }

        private void AfterTurn()
        {
            // The rounds are over: stay on the investigation so the player can read the last answer and their
            // notes, and go to the trial when ready (EnterTrial).
            if (TrialPending && !_trialAnnounced)
            {
                _trialAnnounced = true;
                GameAudio.Play(Sfx.Alarm);
                AddLog(ActionResult.Narrator, "The bell rings: the investigation is over. Read your notes, then go to the class trial.");
            }
            RaiseChanged();
        }

        private bool _trialAnnounced;

        /// <summary>The investigation is over and the player has not entered the trial yet.</summary>
        public bool TrialPending => Session != null && Session.Phase == CasePhase.Trial && Screen == GameScreen.Investigation;

        public void EnterTrial()
        {
            if (!TrialPending || Busy) return;
            _trialAnnounced = false;
            SetScreen(GameScreen.Trial);
            HostSay(HostEvent.TrialStart);
            LoadTrialDebate();
        }

        // UI callbacks must never corrupt game state: exceptions in subscribers are logged and swallowed.
        // Each subscriber runs in isolation: one failing UI handler can't block the others.
        private void RaiseChanged()
        {
            if (Changed == null) return;
            foreach (Action h in Changed.GetInvocationList())
            {
                try { h(); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }

        private void RaiseNotice(string message, int? epoch = null) => Raise(Notice, message, epoch);

        /// <summary>Invoke each subscriber in isolation. With <paramref name="epoch"/>, stop as soon as the run changes.</summary>
        private void Raise<TArg>(Action<TArg> evt, TArg arg, int? epoch = null)
        {
            if (evt == null) return;
            foreach (Action<TArg> h in evt.GetInvocationList())
            {
                if (epoch.HasValue && epoch.Value != _epoch) return;
                try { h(arg); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }

        private void ShuffleNpcs()
        {
            // Skill owners wait in the room of the key clue their skill opens, so every locked clue can be reached.
            var pins = Whereabouts.SkillOwnersAtClues(Session?.Case, Context, Run.Suspects, Session?.FoundClues);
            NpcLocations = Whereabouts.Place(Run.Suspects, Run.Locations, _rng, Context.dormitory_prefix, pins);
        }

        // ================================================================== trial

        public void Vote(string accusedId)
        {
            if (Session == null || Session.Phase != CasePhase.Trial) return;
            LastJudgedCase = Session.Case;
            LastVote = accusedId;
            LastVerdictCorrect = Run.ResolveTrial(accusedId);
            GameAudio.Play(LastVerdictCorrect == true ? Sfx.VerdictCorrect : Sfx.VerdictWrong);
            VerdictHostLine = null;
            CollectVerdictReactions(LastJudgedCase, accusedId, LastVerdictCorrect == true);
            SetScreen(GameScreen.Verdict);
            HostReactToVerdict(LastVerdictCorrect == true);
        }

        public async void ContinueAfterVerdict()
        {
            if (Busy || Screen != GameScreen.Verdict) return;
            if (Run == null) { BackToTitle(); return; }
            switch (Run.Phase)
            {
                case RunPhase.InCase: await StartCase(); break;
                case RunPhase.Victory:
                    EndingText = null;
                    SetScreen(GameScreen.Ending);
                    await WriteEnding();
                    break;
                default: BackToTitle(); break;
            }
        }

        // ================================================================== agents (plot / host / music)

        /// <summary>Plot agent arc; never throws (offline arc on any failure).</summary>
        private async Task<StoryArc> GenerateArcSafe(GameContext ctx)
        {
            try
            {
                var arc = await Story.GenerateArc(ctx);
                if (arc != null) return arc;
            }
            catch (Exception e) { Debug.LogException(e); }
            return new OfflineStoryTeller().Pick(ctx);
        }

        private async Task WriteEnding()
        {
            int epoch = _epoch;
            var run = Run;
            var ctx = run.ContextForCurrentCase();
            string text;
            try { text = await Story.WriteEnding(run.Arc ?? new OfflineStoryTeller().Pick(ctx), ctx, run.SolvedCases, run.Alive); }
            catch (Exception e)
            {
                Debug.LogException(e);
                text = OfflineStoryTeller.Ending(run.Arc, ctx, run.SolvedCases, run.Alive);
            }
            if (epoch != _epoch || Run != run) return;
            EndingText = text;
            RaiseChanged();
        }

        private HostRequest HostRequestFor(HostEvent e, int roll = 0)
        {
            var s = Session;
            return new HostRequest
            {
                Event = e,
                Context = Run.ContextForCurrentCase(),
                Case = s?.Case ?? LastJudgedCase,
                Arc = Run.Arc,
                DetectiveId = Run.DetectiveId,
                Round = s?.Round ?? 0,
                Roll = roll,
                CluesFound = FoundOrder.Count,
                RecentDialogue = RecentLines(4),
            };
        }

        /// <summary>The Host agent speaks into the dialogue log when its line arrives (never blocks the game).</summary>
        private async void HostSay(HostEvent e, int roll = 0)
        {
            if (HostVoice == null || Run == null) return;
            int epoch = _epoch;
            var shown = Screen;
            int? round = Session?.Round;
            string line;
            try { line = await HostVoice.Line(HostRequestFor(e, roll)); }
            catch (Exception ex) { Debug.LogException(ex); return; }
            if (epoch != _epoch || Screen != shown || string.IsNullOrWhiteSpace(line)) return;
            if (roll != 0 && (round != Session?.Round || TrialPending)) return;
            AddLog(Host, line);
            RaiseChanged();
        }

        private async void HostReactToVerdict(bool correct)
        {
            if (HostVoice == null || Run == null) return;
            int epoch = _epoch;
            string line;
            try { line = await HostVoice.Line(HostRequestFor(correct ? HostEvent.VerdictCorrect : HostEvent.VerdictWrong)); }
            catch (Exception ex) { Debug.LogException(ex); return; }
            if (epoch != _epoch || Screen != GameScreen.Verdict) return;
            VerdictHostLine = line;
            RaiseChanged();
        }

        /// <summary>Host agent writes the trial debate; the screen shows the alibis until it arrives.</summary>
        private async void LoadTrialDebate()
        {
            if (Session == null) return;
            int epoch = _epoch;
            var req = new TrialRequest
            {
                Case = Session.Case,
                Context = Run.ContextForCurrentCase(),
                DetectiveId = Run.DetectiveId,
                Suspects = Run.Suspects.ToList(),
                FoundClues = FoundOrder.ToList(),
            };
            TrialStatements = null;
            List<TrialStatement> debate;
            try { debate = await (HostVoice ?? new OfflineHost()).TrialStatements(req); }
            catch (Exception e) { Debug.LogException(e); debate = OfflineHost.Alibis(req); }
            if (epoch != _epoch || Screen != GameScreen.Trial) return;
            TrialStatements = debate ?? OfflineHost.Alibis(req);
            RaiseChanged();
        }

        private List<string> RecentLines(int n) =>
            Log.Where(e => e.Speaker != Host).Skip(Math.Max(0, Log.Count(e => e.Speaker != Host) - n))
               .Select(e => (string.IsNullOrEmpty(SpeakerName(e.Speaker)) ? "Narrator" : SpeakerName(e.Speaker)) + ": " + e.Text).ToList();

        private static string MusicScreen(GameScreen s) =>
            s == GameScreen.Incident ? "incident" : s == GameScreen.Investigation ? "investigation" : s == GameScreen.Trial ? "trial" : null;

        private MusicState MusicStateFor(string screen, string lastEvent)
        {
            var st = new MusicState
            {
                screen = screen,
                case_number = Run?.CaseNumber ?? 0,
                last_event = lastEvent ?? "",
                current_track = GameAudio.CurrentTrack ?? "",
                allowed = MusicTracks.AllowedOn(screen),
            };
            // The incident opens before StartCase replaces the previous case's session.
            if (screen == "incident")
            {
                st.rounds_left = CaseSession.RoundsPerCase;
                return st;
            }
            var s = Session;
            if (s != null)
            {
                st.round = s.Round;
                st.rounds_left = s.RoundsRemaining;
                st.clues_found = s.FoundClues.Count;
                st.key_clues_total = s.Case.key_clues.Count;
                st.key_clues_found = s.Case.key_clues.Count(k => s.FoundClues.Contains(k.id));
                st.lowest_trust = Run.Suspects.Select(id => s.Trust.Get(id)).DefaultIfEmpty(0).Min();
            }
            return st;
        }

        private int _musicAsk;

        /// <summary>
        /// The music agent picks the loop for this moment; until it answers (or if it fails / picks something not
        /// allowed) the fixed rules decide. Only the latest request is applied, and only if the screen is the same.
        /// </summary>
        private async void UpdateMusic(string lastEvent, bool rulesFirst = false)
        {
            string screen = MusicScreen(Screen);
            if (screen == null) return;
            var state = MusicStateFor(screen, lastEvent);
            string rules = MusicTracks.ByRules(state);
            int ask = ++_musicAsk, epoch = _epoch;
            MusicReason = null;
            if (rulesFirst || MusicDirector == null || MusicDirector is RuleMusicDirector) GameAudio.Music(rules);
            if (MusicDirector == null || MusicDirector is RuleMusicDirector) return;

            var shown = Screen;
            MusicChoice choice = null;
            try { choice = await MusicDirector.Choose(state); }
            catch (Exception e) { Debug.LogException(e); }
            if (ask != _musicAsk || epoch != _epoch || Screen != shown) return;
            if (choice == null || !state.allowed.Contains(choice.track))
            {
                GameAudio.Music(rules);
                return;
            }
            MusicReason = choice.reason;
            Debug.Log($"[Music agent] {choice.track}: {choice.reason}");
            GameAudio.Music(choice.track);
        }

        // ================================================================== event reactions

        /// <summary>Offline lines at once; the model's lines replace them event by event as they are baked.</summary>
        private void PrepareReactions(CaseFile caseFile, GameRun run, int epoch)
        {
            _reacted.Clear();
            VerdictReactions.Clear();
            if (!eventReactions) { Reactions = null; return; }
            var ctx = run.ContextForCurrentCase();
            List<ReactionRequest> requests;
            try { requests = Core.Reactions.BuildRequests(caseFile, ctx, run.DetectiveId); }
            catch (Exception e) { Debug.LogException(e); Reactions = null; return; }
            var bank = Core.Reactions.Offline(requests, ctx, caseFile);
            Reactions = bank;
            if (ReactionWriter is OfflineReactions) return;
            BakeReactions(requests, ctx, caseFile, bank, epoch);
        }

        private async void BakeReactions(List<ReactionRequest> requests, GameContext ctx, CaseFile caseFile, ReactionBank bank, int epoch)
        {
            try
            {
                // Each event goes live as soon as it is checked (the body reactions are needed first).
                await ReactionWriter.Bake(requests, ctx, caseFile, (req, lines) => { if (epoch == _epoch) bank.Put(req, lines); });
                if (ReactionWriter is ReactionAgent a)
                    Debug.Log($"[Reactions] case {caseFile.case_number}: {a.LastTotal} lines, {a.LastFallbacks} fell back" +
                              (a.LastViolations.Count > 0 ? ":\n  " + string.Join("\n  ", a.LastViolations) : ""));
            }
            catch (Exception e) { Debug.LogException(e); } // the offline lines stay
        }

        /// <summary>Shows one reaction in the dialogue log, once per case. Returns false if there is none.</summary>
        private bool React(string evt, string key)
        {
            var r = Reactions?.Get(evt, key);
            if (r == null || !_reacted.Add(evt + ":" + key)) return false;
            if (Run == null || !Run.Suspects.Contains(r.Character)) return false;
            AddLog(r.Character, r.Line, r.Emotion);
            return true;
        }

        /// <summary>The accused's reaction when the Detective points at them in front of the group (vote confirmation).</summary>
        public ReactionLine AccusedReaction(string accusedId)
        {
            var r = Reactions?.Get(ReactionEvents.Accused, accusedId);
            if (r != null) Animalese.Speak(r.Character, r.Line);
            return r;
        }

        private void CollectVerdictReactions(CaseFile c, string voted, bool correct)
        {
            VerdictReactions.Clear();
            if (Reactions == null || c == null) return;
            void Add(string evt, string id)
            {
                var r = Reactions.Get(evt, id);
                if (r != null && VerdictReactions.All(e => e.Speaker != r.Character))
                    VerdictReactions.Add(new LogEntry { Speaker = r.Character, Text = r.Line, Expression = r.Emotion });
            }
            if (correct)
            {
                // The culprit is exposed, then a couple of the others (the accomplice keeps quiet).
                if (!string.IsNullOrEmpty(c.killer)) Add(ReactionEvents.VerdictCorrect, c.killer);
                foreach (var kv in Reactions.All(ReactionEvents.VerdictCorrect)
                             .Where(kv => kv.Key != c.killer && kv.Key != c.accomplice).Take(c.IsSuicide ? 3 : 2))
                    Add(ReactionEvents.VerdictCorrect, kv.Key);
            }
            else
            {
                // The one wrongly voted for (unless the vote was "suicide"), then the culprit who got away with it.
                if (voted != CaseFile.SuicideVote) Add(ReactionEvents.VerdictWrong, voted);
                if (!string.IsNullOrEmpty(c.killer)) Add(ReactionEvents.VerdictWrong, c.killer);
            }
            if (VerdictReactions.Count > 0) Animalese.Speak(VerdictReactions[0].Speaker, VerdictReactions[0].Text);
        }

        // ================================================================== helpers

        public static string Describe(RoundAllowance a)
        {
            switch (a.Tier)
            {
                case ActionTier.LostTurn: return "Lost Turn";
                case ActionTier.Basic: return $"Basic: {a.Actions} action points, {a.WordLimit} words, no skills";
                case ActionTier.Targeted: return $"Targeted: {a.Actions} action points, {a.WordLimit} words, may ask an NPC's skill";
                default: return $"Master: {a.Actions} action points, {a.WordLimit} words, any skill";
            }
        }

        public string SpeakerName(string speaker)
        {
            if (speaker == Host) return "HOST";
            if (speaker == ActionResult.Narrator) return "";
            if (Run != null && speaker == Run.DetectiveId) return Context.NameOf(speaker) + " (you)";
            return Context.NameOf(speaker);
        }

        private void AddLog(string speaker, string text, string expression = "neutral")
        {
            if (speaker == Host) text = Core.Llm.SpeakerPrefix.Strip(text); // never "HOST: HOST: ..." in the log
            if (string.IsNullOrWhiteSpace(text)) return;
            Log.Add(new LogEntry { Speaker = speaker, Text = text, Expression = expression });
            // NPCs and the Host speak Animalese; the narrator and the player's own lines stay silent.
            if (speaker != ActionResult.Narrator && (Run == null || speaker != Run.DetectiveId))
                Animalese.Speak(speaker, text);
        }

        private void SetScreen(GameScreen s)
        {
            Screen = s;
            MusicReason = null;
            if (s == GameScreen.Title) Animalese.Stop();
            switch (s)
            {
                case GameScreen.Title: case GameScreen.CharacterSelect: GameAudio.Music(GameAudio.Exploration); break;
                // Screen changes need music at once: rules now, then the music agent may refine it.
                case GameScreen.Incident: UpdateMusic("the body was found", rulesFirst: true); break;
                case GameScreen.Investigation: UpdateMusic("the investigation begins", rulesFirst: true); break;
                case GameScreen.Trial: UpdateMusic("the class trial begins", rulesFirst: true); break;
                case GameScreen.Verdict:
                    // Run over: stinger. Case solved but more to come: silence until the next incident.
                    GameAudio.Music(Run == null ? null
                        : Run.Phase == RunPhase.GameOver ? GameAudio.GameOver
                        : Run.Phase == RunPhase.Victory ? GameAudio.Victory
                        : null);
                    break;
                case GameScreen.Ending: GameAudio.Music(GameAudio.Victory); break;
            }
            RaiseChanged();
        }
    }
}
