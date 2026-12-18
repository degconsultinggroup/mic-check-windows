namespace MicCheck;

public readonly record struct Level(double Rms, double Peak, int Hot);
public record Advice(string Message, double? Target = null);

public static class Calibration
{
    public static double Percentile(IEnumerable<double> values, double fraction)
    {
        var sorted = values.Order().ToArray();
        return sorted[(int)Math.Round((sorted.Length - 1) * fraction)];
    }

    // Each observation covers 50 ms. Ignore pauses when estimating typical speech.
    public static Advice Evaluate(List<Level>[] runs, double gain, double min, double max, double step)
    {
        if (runs.Length != 4 || runs.Any(r => r.Count < 40))
            return new("Incomplete measurement. Please repeat the check.");
        var room = Percentile(runs[0].Select(x => x.Rms), .75);
        var speech = runs.Skip(1).Select(r => r.Where(x => x.Rms > Math.Max(-65, room + 9)).ToList()).ToArray();
        var peak = runs.Skip(1).SelectMany(r => r).Max(x => x.Peak);
        if (speech.Any(r => r.Count < 35))
            return new(peak >= -.3 ? "Near clipping. Lower the input and repeat all three speaking steps."
                : "Not enough speech above the room level. Check mute, move closer and repeat.");
        var normal = speech[0].Concat(speech[2]).ToArray();
        double typical = Percentile(normal.Select(x => x.Rms), .65);
        double loud = speech.Max(r => Percentile(r.Select(x => x.Peak), .95));
        string summary = $"Room {room:F1}   /   Voice {typical:F1}   /   Peak {peak:F1} dBFS";
        if (room < -100) summary = summary.Replace($"Room {room:F1}", "Room below −100");
        // Aim for -22 dBFS voice, -9 dBFS recurring peaks, and 4 dB transient margin.
        double delta = Math.Min(-22 - typical, Math.Min(-9 - loud, -4 - peak));
        if (peak >= -.3) delta = Math.Min(delta, -6);
        if (typical - room < 18 && delta >= 0)
            return new(summary + "\nMove closer or reduce room noise before increasing gain.");
        if (delta >= -2 && delta <= 3 && peak <= -3)
            return new(summary + "\nKeep your current level. There’s room for louder words.");
        if (!(step > 0 && max > min && double.IsFinite(gain)))
            return new(summary + (delta < 0 ? "\nLower the input on your device." : "\nMove closer or raise hardware gain."));
        double desired = gain + Math.Clamp(delta, -12, 6);
        double target = Math.Clamp(min + Math.Round((desired - min) / step) * step, min, max);
        if (Math.Abs(target - gain) < .1 || Math.Sign(target - gain) != Math.Sign(delta))
            return new(summary + (delta < 0 ? "\nLower hardware gain or move back." : "\nMove closer or raise hardware gain."));
        return new(summary + (peak >= -.3 ? "\nPossible clipping. Lower gain and retest."
            : "\nApply the suggested level, then repeat to verify."), target);
    }
}

// Keep only scalar summaries. Use the strongest channel to tolerate interfaces
// with unused inputs and stereo pairs with reversed polarity.
public sealed class Levels(int rate, int channels)
{
    readonly double[] energy = new double[channels];
    int frames, hot;
    double peak;
    static double Db(double linear) => 20 * Math.Log10(Math.Max(1e-6, linear));

    public void Read(ReadOnlySpan<float> samples, Action<Level> emit)
    {
        for (int i = 0; i + channels <= samples.Length; i += channels)
        {
            for (int c = 0; c < channels; c++)
            {
                double sample = Math.Abs(samples[i + c]);
                if (!double.IsFinite(sample)) continue;
                energy[c] += sample * sample;
                peak = Math.Max(peak, sample);
                if (sample >= .999) hot++;
            }
            if (++frames < rate / 20) continue;
            emit(new(Db(Math.Sqrt(energy.Max() / frames)), Db(peak), hot));
            frames = hot = 0;
            peak = 0;
            Array.Clear(energy);
        }
    }
}
