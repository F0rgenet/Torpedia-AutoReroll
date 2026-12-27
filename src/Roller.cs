using System;
using System.Diagnostics;
using Torpedia;
using Torpedia.Audio;
using Torpedia.Ui;

namespace AutoReroll;

/// <summary>
/// The loop behind the button: roll the game's own Persona.CreateNewPersona and swap the starting sailor in the
/// moment one matches. It works a few milliseconds a frame — the player's roll speed setting — so the crew card
/// visibly flickers through candidates and the screen stays live; rolls are quick, so there is no cap — the player
/// stops the search, and every way the panel closes stops it too. A match answers with the game's own soft toast
/// sound.
/// </summary>
internal static class Roller
{
    internal static bool Rolling { get; private set; }

    internal static long Done { get; private set; }

    /// <summary>The roll count that found the sailor, kept until the next search starts; 0 while none has.</summary>
    internal static long FoundAt { get; private set; }

    internal static void Start()
    {
        Done = 0;
        FoundAt = 0;
        Rolling = true;
    }

    internal static void Stop()
    {
        Rolling = false;
    }

    /// <summary>The crew screen went away (Next, Main Menu); drop the search rather than roll off-screen.</summary>
    internal static void Cancel()
    {
        Rolling = false;
    }

    /// <summary>A whole new game began; the last search and its result belong to the old one.</summary>
    internal static void FreshSession()
    {
        Rolling = false;
        Done = 0;
        FoundAt = 0;
    }

    /// <summary>One frame of the search. Runs where the game's crew screen draws, so the card updates as it rolls.</summary>
    internal static void Tick()
    {
        if (!Rolling)
        {
            return;
        }
        if (NewGameManager.StartingCharacters.Count == 0)
        {
            Rolling = false;
            return;
        }
        TimeSpan budget = TimeSpan.FromMilliseconds(Tuning.FrameBudgetMs);
        Stopwatch? watch = null;
        while (true)
        {
            Persona candidate = Persona.CreateNewPersona();
            Done++;
            if (Spec.Matches(candidate))
            {
                NewGameManager.StartingCharacters[0] = candidate;
                Rolling = false;
                FoundAt = Done;
                PlayMatchSound();
                return;
            }
            watch ??= Stopwatch.StartNew();
            if (watch.Elapsed >= budget)
            {
                return;
            }
        }
    }

    // The game's own quiet toast: nothing loud, just a soft pop that says the wait is over. Sound must never be
    // able to break the search.
    private static void PlayMatchSound()
    {
        try
        {
            GameAudio.PlayOneShot(SoundIds.ToastInfo, in SpatialAudio.TwoD);
        }
        catch
        {
        }
    }
}
