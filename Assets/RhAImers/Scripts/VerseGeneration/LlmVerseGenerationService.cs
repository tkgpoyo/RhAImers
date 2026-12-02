using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using RhAImers.Battle;

namespace RhAImers.VerseGeneration
{
    public class LlmVerseGenerationService : IVerseGenerationService
    {
        private readonly LlmClient _client;
        private readonly PromptBuilder _promptBuilder;

        public LlmVerseGenerationService(LlmClient client, PromptBuilder promptBuilder)
        {
            _client        = client        ?? throw new ArgumentNullException(nameof(client));
            _promptBuilder = promptBuilder ?? throw new ArgumentNullException(nameof(promptBuilder));
        }

        public async UniTask<Verse> GenerateOpponentVerseAsync(BattleContext context, CancellationToken ct = default)
        {
            var prompt   = _promptBuilder.BuildOpponentVersePrompt(context, out var words);
            var response = await _client.Request(prompt, ct);
            // Opponent highlights are not tracked — we don't know which words the LLM chose to rhyme.
            //return new Verse(response, Array.Empty<VerseHighlight>());
            return new Verse(response, VerseHighlightFinder.Find(response, words));
        }

        public async UniTask<Verse> GeneratePlayerVerseAsync(IReadOnlyList<string> rhymeWords, string opponentVerseText, string themeRhymeKey = null, CancellationToken ct = default)
        {
            var prompt     = _promptBuilder.BuildPlayerVersePrompt(rhymeWords, opponentVerseText);
            var response   = await _client.Request(prompt, ct);
            var highlights = VerseHighlightFinder.Find(response, rhymeWords);
            return new Verse(response, highlights);
        }
    }
}
