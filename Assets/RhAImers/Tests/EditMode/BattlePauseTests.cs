using System;
using System.Threading;
using NUnit.Framework;
using RhAImers.Core;
using RhAImers.Input;
using RhAImers.Scoring;
using UnityEngine;

public sealed class BattlePauseTests
{
    private float _timeScale;

    [SetUp]
    public void SetUp()
    {
        _timeScale = Time.timeScale;
        BattlePauseClock.Reset();
    }

    [TearDown]
    public void TearDown()
    {
        BattlePauseClock.Reset();
        Time.timeScale = _timeScale;
    }

    [Test]
    public void PauseRetainsTheTimeScaleRequestedByVersePresentation()
    {
        Time.timeScale = 0f;
        BattlePauseClock.Pause();
        BattlePauseClock.SetTimeScale(1f);
        Assert.That(Time.timeScale, Is.Zero);
        Assert.That(BattlePauseClock.DeltaTime, Is.Zero);
        BattlePauseClock.Resume();
        Assert.That(Time.timeScale, Is.EqualTo(1f));
        Assert.That(BattlePauseClock.IsPaused, Is.False);
    }

    [Test]
    public void PausedWaitCanBeCancelledWithoutResuming()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        BattlePauseClock.Pause();
        Assert.Throws<OperationCanceledException>(() => BattlePauseClock.WaitAsync(cts.Token).GetAwaiter().GetResult());
        Assert.That(BattlePauseClock.IsPaused, Is.True);
    }

    [Test]
    public void CancelledScoringDoesNotRequireAnLlmClient()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var hardness = new RhymeHardnessEvaluator(new VowelConverter());
        var relevance = new RelevanceEvaluator(null, null);
        Assert.Throws<OperationCanceledException>(() => hardness.EvaluateAsync(null, Array.Empty<string>(), cts.Token).GetAwaiter().GetResult());
        Assert.Throws<OperationCanceledException>(() => relevance.EvaluateAsync(Array.Empty<string>(), "", cts.Token).GetAwaiter().GetResult());
    }

    [Test]
    public void PausedInputKeepsRegisteredWordsAndBlocksChanges()
    {
        var go = new GameObject("PausedInputTest");
        try
        {
            var input = go.AddComponent<RhymeInputController>();
            input.UseVoiceInput = false;
            input.StartInput("未来");
            input.AddRhyme("期待");
            input.SetInputPaused(true);
            input.AddRhyme("時代");
            input.RemoveRhymeAt(0);
            input.SubmitInput();
            Assert.That(input.Rhymes, Is.EqualTo(new[] { "期待" }));
            Assert.That(input.IsInputActive, Is.True);
            input.SetInputPaused(false);
            input.AddRhyme("時代");
            Assert.That(input.Rhymes, Is.EqualTo(new[] { "期待", "時代" }));
            input.CancelInput();
            Assert.That(input.IsInputActive, Is.False);
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }
}
