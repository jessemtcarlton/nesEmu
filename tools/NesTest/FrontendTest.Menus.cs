using NesCore;
using NesCore.Audio;
using NesCore.Display;
using NesCore.Pacing;

/// <summary>
/// The menu audit's step 1 pieces the three apps share: the master volume (NesCore.Audio.MasterVolume: the samples scaled,
/// mute and 0% give silence, the steps stop at both ends), the cycle hotkeys' lists (NesCore.Display.DisplayChoices: every
/// choice once and back to the first, both ways; every filter, signal and aspect listed once) and the Speed, Fast-forward and
/// Frameskip lists (NesCore.Pacing.SpeedChoices).
/// </summary>
static partial class FrontendTest
{
    static void MenuStepOne()
    {
        // the volume: a copy of a tone, scaled
        var tone = new float[64];
        for (int i = 0; i < tone.Length; i++) tone[i] = MathF.Sin(i * 0.3f) * 0.8f;
        float[] At(int volume, bool muted) { var b = (float[])tone.Clone(); MasterVolume.Apply(b, b.Length, MasterVolume.Gain(volume, muted)); return b; }
        Check("volume: 100% leaves the samples as they are", At(100, false).SequenceEqual(tone));
        var half = At(50, false);
        Check("volume: 50% halves every sample", half.Select((v, i) => Math.Abs(v - tone[i] * 0.5f) < 1e-6f).All(x => x));
        Check("volume: 30% scales every sample to 0.3", At(30, false).Select((v, i) => Math.Abs(v - tone[i] * 0.3f) < 1e-6f).All(x => x));
        Check("volume: mute gives silence", At(100, true).All(v => v == 0));
        Check("volume: 0% gives silence", At(0, false).All(v => v == 0));
        var part = (float[])tone.Clone();
        MasterVolume.Apply(part, 10, 0.5f);
        Check("volume: only the counted samples are scaled", Math.Abs(part[9] - tone[9] * 0.5f) < 1e-6f && part[10] == tone[10]);
        Eq("volume: up stops at 100%", MasterVolume.Up(95), 100);
        Eq("volume: down stops at 0%", MasterVolume.Down(5), 0);
        Eq("volume: one step down", MasterVolume.Down(100), 90);
        Eq("volume: the message", MasterVolume.Message(70, false), "Volume 70%");
        Eq("volume: the muted message", MasterVolume.Message(70, true), "Sound muted");
        Eq("volume: the menu label", MasterVolume.MenuLabel(70, true), "Volume (muted)");
        Check("volume: the menu's levels go from 100% to 0% in steps", MasterVolume.Choices[0] == 100 && MasterVolume.Choices[^1] == 0
              && MasterVolume.Choices.Zip(MasterVolume.Choices.Skip(1)).All(p => p.First - p.Second == MasterVolume.Step));

        // the cycle hotkeys: every choice once, back to the first; the other way too
        void Cycle<T>(string what, T[] list) where T : struct, Enum
        {
            foreach (int step in new[] { 1, -1 })
            {
                var now = list[0];
                var seen = new List<T>();
                for (int i = 0; i < list.Length; i++) { now = DisplayChoices.Next(list, now, step); seen.Add(now); }
                Check($"cycle: {what} {(step > 0 ? "next" : "previous")} visits every choice once and wraps", seen.Distinct().Count() == list.Length && EqualityComparer<T>.Default.Equals(now, list[0]),
                    string.Join(", ", seen));
            }
        }
        Cycle("filter", DisplayChoices.Filters);
        Cycle("video signal", DisplayChoices.Signals);
        Cycle("TV frame", DisplayChoices.TvFrames);
        Cycle("aspect", DisplayChoices.Aspects);
        Eq("cycle: a filter not in the list goes to the first", DisplayChoices.Next(DisplayChoices.Filters, (FilterMode)99, 1), DisplayChoices.Filters[0]);
        Eq("cycle: ... or the last, going back", DisplayChoices.Next(DisplayChoices.Filters, (FilterMode)99, -1), DisplayChoices.Filters[^1]);
        Check("cycle: every filter but the old composite one (the video signal now) is listed once",
              Enum.GetValues<FilterMode>().All(f => DisplayChoices.Filters.Count(x => x == f) == (f == FilterMode.Ntsc ? 0 : 1)), string.Join(", ", DisplayChoices.Filters));
        Check("cycle: every video signal and aspect is listed once", Enum.GetValues<SignalMode>().All(m => DisplayChoices.Signals.Count(x => x == m) == 1)
              && Enum.GetValues<AspectMode>().All(m => DisplayChoices.Aspects.Count(x => x == m) == 1));
        Check("cycle: the names differ", DisplayChoices.Filters.Select(DisplayChoices.FilterName).Distinct().Count() == DisplayChoices.Filters.Length
              && DisplayChoices.Signals.Select(DisplayChoices.SignalName).Distinct().Count() == DisplayChoices.Signals.Length
              && DisplayChoices.Aspects.Select(DisplayChoices.AspectName).Distinct().Count() == DisplayChoices.Aspects.Length);
        foreach (bool custom in new[] { false, true })
        {
            int n = custom ? Palettes.Custom + 1 : Palettes.Custom, id = 0;
            var seen = new HashSet<int>();
            for (int i = 0; i < n; i++) { id = DisplayChoices.NextPalette(id, 1, custom); seen.Add(id); }
            Check($"cycle: NES palette visits every palette once and wraps ({(custom ? "with" : "without")} a .pal file)", seen.Count == n && id == 0 && seen.Contains(Palettes.Custom) == custom);
            Eq($"cycle: previous NES palette from the first wraps to the last ({(custom ? "with" : "without")} a .pal file)", DisplayChoices.NextPalette(0, -1, custom), n - 1);
        }
        Eq("cycle: the message", DisplayChoices.Message("Filter", "Scanlines"), "Filter: Scanlines");

        // the speed lists of the three apps
        Check("speed: the lists hold 100%, slow motion, faster and unlimited", SpeedChoices.Speeds.Contains(100) && SpeedChoices.Speeds.Contains(50) && SpeedChoices.Speeds.Contains(200) && SpeedChoices.Speeds[^1] == 0);
        Eq("speed: 50% says slow motion", SpeedChoices.SpeedName(50), "50% (slow motion)");
        Eq("speed: 0 is unlimited", SpeedChoices.SpeedName(0), "Unlimited");
        Check("speed: fast-forward speeds are all faster than normal", SpeedChoices.FastForward.All(p => p == 0 || p > 100) && SpeedChoices.FastForwardName(200) == "2x");
        Check("speed: frameskip is Auto then 0 to 9", SpeedChoices.Frameskip.SequenceEqual(Enumerable.Range(-1, 11)) && SpeedChoices.FrameskipName(-1) == "Auto");
    }
}
