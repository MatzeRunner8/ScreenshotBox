using System.IO;
using System.Media;

namespace ScreenshotBox;

/// <summary>Eigenes, synthetisch erzeugtes Auslösegeräusch (zwei kurze Rauschimpulse wie ein Verschluss) und Timer-Tick.</summary>
internal static class Sound
{
    private static readonly Lazy<byte[]> ShutterWav = new(() => Build(rate =>
    {
        var rnd = new Random(7);
        var n = (int)(rate * 0.16);
        var s = new float[n];
        void Burst(int start, double len, double gain, double decay)
        {
            var count = (int)(rate * len);
            double lp = 0;
            for (var i = 0; i < count && start + i < n; i++)
            {
                // Tiefpass-gefiltertes Rauschen klingt mechanischer als reines Rauschen.
                lp += 0.35 * (rnd.NextDouble() * 2 - 1 - lp);
                s[start + i] += (float)(lp * gain * Math.Exp(-i / (rate * decay)));
            }
        }
        Burst(0, 0.05, 1.0, 0.010);
        Burst((int)(rate * 0.065), 0.08, 0.8, 0.016);
        return s;
    }));

    private static readonly Lazy<byte[]> TickWav = new(() => Build(rate =>
    {
        var n = (int)(rate * 0.03);
        var s = new float[n];
        for (var i = 0; i < n; i++) s[i] = (float)(Math.Sin(2 * Math.PI * 1800 * i / rate) * 0.25 * Math.Exp(-i / (rate * 0.006)));
        return s;
    }));

    public static void Shutter() => Play(ShutterWav.Value);
    public static void Tick() => Play(TickWav.Value);

    private static void Play(byte[] wav)
    {
        try
        {
            var p = new SoundPlayer(new MemoryStream(wav));
            p.Play();
        }
        catch { }
    }

    private static byte[] Build(Func<int, float[]> synth)
    {
        const int rate = 44100;
        var samples = synth(rate);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + samples.Length * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(samples.Length * 2);
        foreach (var f in samples) w.Write((short)Math.Clamp(f * 32000, -32767, 32767));
        w.Flush();
        return ms.ToArray();
    }
}
