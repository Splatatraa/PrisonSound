using SoundPrison.Core;

namespace SoundPrison.Audio;

public record BeatMap(double Bpm, double Confidence, MusicalMark[] Marks, float[] Waveform, float[]? Bass = null);

public static class BeatAnalysis
{
    private const int Hop = 480;
    private const int HopsPerSecond = Music.SampleRate / Hop;

    public static BeatMap Analyze(float[] signal)
    {
        int hops = signal.Length / (2 * Hop);
        if (hops < HopsPerSecond * 2)
            return new(0, 0, [], []);
        var onsets = new double[hops];
        var wave = new float[hops];
        var energy = new float[hops];
        double low = 0, oldBass = 0, oldHigh = 0;
        for (int h = 0; h < hops; h++)
        {
            double bass = 0, high = 0;
            for (int i = h * Hop; i < (h + 1) * Hop; i++)
            {
                double mono = (signal[i * 2] + signal[i * 2 + 1]) / 2.0;
                low += (mono - low) * 0.028;
                bass += low * low;
                high += (mono - low) * (mono - low);
                wave[h] = Math.Max(wave[h], (float)Math.Abs(mono));
            }
            double a = Math.Log(1 + bass * 4), b = Math.Log(1 + high * 4);
            energy[h] = (float)Math.Sqrt(bass / Hop);
            onsets[h] = Math.Max(0, a - oldBass) + 0.55 * Math.Max(0, b - oldHigh);
            oldBass = a;
            oldHigh = b;
        }
        int lag = 50;
        double best = 0, norm = onsets.Sum(value => value * value);
        for (int interval = 32; interval <= 86; interval++)
        {
            double sum = 0;
            for (int i = interval; i < hops; i++)
                sum += onsets[i] * onsets[i - interval];
            double weight = 1 - Math.Abs(50 - interval) / 130.0;
            if (sum * weight > best)
                (best, lag) = (sum * weight, interval);
        }
        int phase = 0;
        double phaseScore = -1;
        for (int candidate = 0; candidate < lag; candidate++)
        {
            double score = 0;
            for (int h = candidate; h < hops; h += lag)
                score += onsets[h];
            if (score > phaseScore)
                (phaseScore, phase) = (score, candidate);
        }
        var marks = new List<MusicalMark>();
        for (int h = phase; h < hops; h += lag)
        {
            int strength = marks.Count % 16 == 0 ? 3 : marks.Count % 4 == 0 ? 2 : 1;
            marks.Add(new(h / (double)HopsPerSecond, strength, strength == 3 ? "section" : strength == 2 ? "measure" : "beat"));
        }
        var sorted = energy.ToArray();
        Array.Sort(sorted);
        float reference = Math.Max(sorted[(int)((hops - 1) * 0.94)], 0.00001f);
        float smoothed = 0;
        for (int h = 0; h < hops; h++)
        {
            float target = Math.Clamp(energy[h] / reference, 0, 1);
            smoothed += (target - smoothed) * (target > smoothed ? 0.24f : 0.075f);
            energy[h] = smoothed;
        }
        return new(60.0 * HopsPerSecond / lag, norm > 0 ? Math.Clamp(best / norm, 0, 1) : 0, marks.ToArray(), wave, energy);
    }
}
