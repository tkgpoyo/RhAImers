using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using RhAImers.Battle;

namespace RhAImers.VerseGeneration
{
    public class MultipleLlmVerseGenerationService : IVerseGenerationService
    {
        private readonly LlmClient _client;
        private readonly PromptBuilder _promptBuilder;
        private readonly IRhymeDictionary _rhymeDictionary;

        // 1段階目に渡すライム候補の最低数
        private const int MinRhymeCandidateCount = 4;

        public MultipleLlmVerseGenerationService(LlmClient client, PromptBuilder promptBuilder, IRhymeDictionary rhymeDictionary)
        {
            _client          = client          ?? throw new ArgumentNullException(nameof(client));
            _promptBuilder   = promptBuilder   ?? throw new ArgumentNullException(nameof(promptBuilder));
            _rhymeDictionary = rhymeDictionary ?? throw new ArgumentNullException(nameof(rhymeDictionary));
        }

        public async UniTask<Verse> GenerateOpponentVerseAsync(BattleContext context, CancellationToken ct = default)
        {
            // 1段階目：ライムの選択（辞書から取得したものをそのまま使い，削減は行わない）
            var rhymeWords = _promptBuilder.SelectOpponentRhymes();
            var selectedRhymesLine = string.Join("/", rhymeWords);
            var prompt2 = _promptBuilder.BuildOpponentVersePrompt_2(selectedRhymesLine);
            var baseVerse = await _client.Request(prompt2, ct);
            var prompt3 = _promptBuilder.BuildOpponentVersePrompt_3(selectedRhymesLine, baseVerse);
            baseVerse = await _client.Request(prompt3, ct);
            var prompt4 = _promptBuilder.BuildOpponentVersePrompt_4(selectedRhymesLine, baseVerse);
            var generatedVerse = await _client.Request(prompt4, ct);

            var highlights = VerseHighlightFinder.Find(generatedVerse, rhymeWords);
            return new Verse(generatedVerse, highlights);
        }

        public async UniTask<Verse> GeneratePlayerVerseAsync(IReadOnlyList<string> rhymeWords, string opponentVerseText, string themeRhymeKey = null, CancellationToken ct = default)
        {
            // 1段階目：ライムの選択（プレイヤーの入力が4つ未満ならお題と同じ韻の単語を辞書から補う）
            var rhymeWordsAdded = AddRhymesFromDictionary(rhymeWords, themeRhymeKey, MinRhymeCandidateCount);
            var prompt1 = _promptBuilder.BuildPlayerVersePrompt_1(rhymeWordsAdded);
            var selectedRhymesLine = await _client.Request(prompt1, ct);
            var prompt2 = _promptBuilder.BuildPlayerVersePrompt_2(selectedRhymesLine);
            var baseVerse = await _client.Request(prompt2, ct);
            var prompt3 = _promptBuilder.BuildPlayerVersePrompt_3(selectedRhymesLine, baseVerse);
            baseVerse = await _client.Request(prompt3, ct);
            var prompt4 = _promptBuilder.BuildPlayerVersePrompt_4(selectedRhymesLine, baseVerse);
            var generatedVerse = await _client.Request(prompt4, ct);

            var highlights = VerseHighlightFinder.Find(generatedVerse, rhymeWords);
            return new Verse(generatedVerse, highlights);
        }

        /// <summary>
        /// <paramref name="rhymeWords"/> が <paramref name="minCount"/> 個未満なら，
        /// ライム辞書の <paramref name="rhymeKey"/> の単語から重複しないものをランダムに追加する．
        /// 辞書の単語が足りなければ，追加できた分だけ返す．
        /// </summary>
        private List<string> AddRhymesFromDictionary(IReadOnlyList<string> rhymeWords, string rhymeKey, int minCount)
        {
            var result = rhymeWords != null ? new List<string>(rhymeWords) : new List<string>();
            if (result.Count >= minCount || string.IsNullOrEmpty(rhymeKey))
                return result;

            var candidates = _rhymeDictionary.GetWords(rhymeKey)
                .Where(word => !result.Contains(word))
                .ToList();

            while (result.Count < minCount && candidates.Count > 0)
            {
                var index = UnityEngine.Random.Range(0, candidates.Count);
                result.Add(candidates[index]);
                candidates.RemoveAt(index);
            }

            return result;
        }
    }
}
