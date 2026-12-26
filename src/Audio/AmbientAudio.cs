using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NVorbis;

namespace NaturalLifeWallpaper;

internal sealed class AmbientAudio : ISampleProvider, IDisposable
{
    private static readonly string[] Names = ["rain", "wind", "waves", "birds", "city", "train", "fireplace", "coffee-shop", "storm", "summer-night", "stream", "owl", "window-rain", "blizzard", "leaves", "espresso", "factory", "near-traffic", "lofi"];
    private readonly Loop?[] readers = new Loop?[Names.Length];
    private readonly float[] gains = new float[Names.Length];
    private readonly object gate = new();
    private float[] scratch = [];
    private WaveOutEvent? output;
    private static readonly float[] Balance = [1.2f, .82f, 1f, 1.8f, .9f, 1.8f, 3.5f, .48f, .55f, 1.15f, 4f, 1.05f, .24f, .11f, 2f, .58f, 1.55f, .47f, 1f];
    private int[] levels = new int[Names.Length];
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

    private sealed class Loop : ISampleProvider, IDisposable
    {
        private readonly VorbisReader reader;
        public WaveFormat WaveFormat { get; }
        public ISampleProvider Source { get; }

        public Loop(string path)
        {
            reader = new VorbisReader(path);
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(reader.SampleRate, reader.Channels);
            ISampleProvider stereo = reader.Channels == 1 ? new MonoToStereoSampleProvider(this) : this;
            Source = reader.SampleRate == 44100 ? stereo : new WdlResamplingSampleProvider(stereo, 44100);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int filled = 0;
            while (filled < count)
            {
                int n = reader.ReadSamples(buffer, offset + filled, count - filled);
                if (n == 0)
                {
                    reader.SamplePosition = 0;
                    n = reader.ReadSamples(buffer, offset + filled, count - filled);
                    if (n == 0) break;
                }
                filled += n;
            }
            return filled;
        }

        public void Dispose() => reader.Dispose();
    }

    public void Play(int[] values)
    {
        if (output?.PlaybackState != PlaybackState.Playing) Dispose();
        SetLevels(values);
        if (output != null) return;
        output = new WaveOutEvent { DesiredLatency = 150 };
        output.Init(new SampleToWaveProvider16(this));
        output.Play();
    }

    internal void SetLevels(int[] values)
    {
        lock (gate)
        {
            for (int i = 0; i < Names.Length; i++)
                if (values[i] > 0)
                    readers[i] ??= new Loop(Path.Combine(AppContext.BaseDirectory, "Assets", Names[i] + ".ogg"));
            levels = values;
        }
    }

    public void Dispose()
    {
        if (output == null && readers.All(r => r == null)) return;
        output?.Dispose();
        output = null;
        lock (gate)
        {
            foreach (var reader in readers) reader?.Dispose();
            Array.Clear(readers);
            Array.Clear(gains);
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        lock (gate)
        {
            Array.Clear(buffer, offset, count);
            if (scratch.Length < count) scratch = new float[count];
            for (int i = 0; i < readers.Length; i++)
            {
                if (readers[i] is not { } reader) continue;
                float target = levels[i] * Balance[i] * .005f;
                if (target == 0 && gains[i] < .0001f)
                {
                    reader.Dispose();
                    readers[i] = null;
                    gains[i] = 0;
                    continue;
                }
                int filled = reader.Source.Read(scratch, 0, count);
                float gain = gains[i];
                for (int j = 0; j < filled; j++)
                {
                    gain += .0005f * (target - gain);
                    buffer[offset+j] += scratch[j] * gain;
                }
                gains[i] = gain;
            }
            for (int j = offset; j < offset + count; j++)
                buffer[j] = Math.Clamp(buffer[j], -1f, 1f);
            return count;
        }
    }
}
