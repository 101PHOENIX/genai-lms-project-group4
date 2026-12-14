using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MysteryGame.Core.Llm;

namespace MysteryGame.Core.Agents
{
    /// <summary>Writes a case's reaction bank (see Core/Reactions.cs). Never throws, never returns null.</summary>
    public interface IReactionWriter
    {
        /// <summary>
        /// Bakes the bank for <paramref name="requests"/>. <paramref name="onEvent"/> is called as each event's
        /// lines are ready, so the game can use them before the whole bank is done.
        /// </summary>
        Task<ReactionBank> Bake(List<ReactionRequest> requests, GameContext ctx, CaseFile c, Action<ReactionRequest, Dictionary<string, ReactionLine>> onEvent = null);
    }

    /// <summary>No model: the stance's offline variants.</summary>
    public sealed class OfflineReactions : IReactionWriter
    {
        public Task<ReactionBank> Bake(List<ReactionRequest> requests, GameContext ctx, CaseFile c, Action<ReactionRequest, Dictionary<string, ReactionLine>> onEvent = null)
        {
            var bank = Reactions.Offline(requests, ctx, c);
            return Task.FromResult(bank);
        }
    }

    /// <summary>
    /// LLM reactions (narrative/reaction_system_prompt.md): one batched call per event, checked by
    /// <see cref="Reactions.Check"/>. A failed event keeps its offline lines; reactors whose line was rejected
    /// get the stance's fallback. Runs in the background at case start, so the player never waits on it.
    /// </summary>
    public sealed class ReactionAgent : LlmAgent, IReactionWriter
    {
        /// <summary>Lines baked / lines that fell back, over the last bake (reaction KPI).</summary>
        public int LastTotal { get; private set; }
        public int LastFallbacks { get; private set; }
        public List<string> LastViolations { get; } = new List<string>();

        public ReactionAgent(LlmClient client, IJsonCodec json, string systemPrompt) : base(client, json, systemPrompt) { }

        public async Task<ReactionBank> Bake(List<ReactionRequest> requests, GameContext ctx, CaseFile c,
                                             Action<ReactionRequest, Dictionary<string, ReactionLine>> onEvent = null)
        {
            var bank = Reactions.Offline(requests, ctx, c);
            LastViolations.Clear();
            foreach (var req in requests)
            {
                Dictionary<string, ReactionLine> lines;
                try
                {
                    var parsed = await Ask<ReactionsOutput>(Reactions.RenderUserMessage(req));
                    if (parsed == null) { LastViolations.Add($"{req.Event}: no answer ({LastError})"); continue; } // keep the offline lines
                    var v = new List<string>();
                    lines = Reactions.Check(parsed, req, ctx, c, v);
                    LastViolations.AddRange(v);
                    // A rejected line falls back to the stance's single fallback: prefer the varied offline line.
                    var offline = Reactions.OfflineFor(req, ctx.NameOf(c.victim));
                    foreach (var r in req.Reactors)
                        if (lines[r.Ref].Fallback) lines[r.Ref] = new ReactionLine { Character = r.Character, Line = offline[r.Ref].Line, Emotion = lines[r.Ref].Emotion, Fallback = true };
                }
                catch (Exception e)
                {
                    LastViolations.Add($"{req.Event}: {e.Message}");
                    continue;
                }
                bank.Put(req, lines);
                onEvent?.Invoke(req, lines);
            }
            LastTotal = bank.Count;
            LastFallbacks = bank.Fallbacks;
            return bank;
        }
    }
}
