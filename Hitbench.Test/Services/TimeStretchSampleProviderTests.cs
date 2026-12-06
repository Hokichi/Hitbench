using Hitbench.Services;
using SoundTouch;

namespace Hitbench.Test.Services;

public sealed class TimeStretchSampleProviderTests
{
    private const int SampleRate = 44_100;

    [TestCase(0.25, 176_400)]
    [TestCase(0.5, 88_200)]
    [TestCase(0.75, 58_800)]
    public void StretchesStereoToneAtSelectedTempo(double speed, int expectedFrames)
    {
        var pcm = StereoTone(440, 660);
        using var song = DecodedAudio.CopyFrom(pcm);
        using var mixer = new ScheduledSampleMixer(song, 0);
        var provider = new TimeStretchSampleProvider(mixer, speed);

        var samples = ReadAll(provider, 1024);

        Assert.Multiple(() =>
        {
            Assert.That(provider.WaveFormat, Is.EqualTo(mixer.WaveFormat));
            Assert.That(samples.Length / 2, Is.EqualTo(expectedFrames).Within(1));
            Assert.That(Frequency(samples, 0), Is.EqualTo(440).Within(8.8));
            Assert.That(Frequency(samples, 1), Is.EqualTo(660).Within(13.2));
        });
    }

    [TestCase(1200, 264, 15_000, 229)]
    [TestCase(875, 352, 16_800, 517)]
    public void QuarterSpeedReducesSeparatedHits(int frequency, int pulseLength, int onset, int onsetStep)
    {
        var previousClusters = 0;
        var currentClusters = 0;
        var previousSpan = 0;
        var currentSpan = 0;
        var minimumPeak = float.MaxValue;
        for (var test = 0; test < 8; test++)
        {
            var pcm = Pulse(frequency, pulseLength, onset + test * onsetStep);
            var untuned = MeasurePulse(RenderUntuned(pcm, 0.25));
            var played = MeasurePulse(Render(pcm, 0.25));
            previousClusters += untuned.Clusters;
            currentClusters += played.Clusters;
            previousSpan += untuned.SpanFrames;
            currentSpan += played.SpanFrames;
            minimumPeak = Math.Min(minimumPeak, played.Peak);
        }

        Assert.Multiple(() =>
        {
            Assert.That(currentSpan, Is.LessThanOrEqualTo(previousSpan * 0.6), "Time span of repeated attacks");
            Assert.That(currentClusters, Is.LessThan(previousClusters), "Distinct attack clusters");
            Assert.That(minimumPeak, Is.GreaterThanOrEqualTo(0.85f), "Weakest hit peak");
        });
    }

    [Test]
    public void QuarterSpeedRetainsBassFundamentals()
    {
        var centered = Render(StereoTone(55, 55), 0.25);
        var stereo = Render(StereoTone(55, 82.5), 0.25);

        Assert.Multiple(() =>
        {
            Assert.That(Magnitude(centered, 0, 55), Is.GreaterThanOrEqualTo(0.45));
            Assert.That(Magnitude(stereo, 0, 55), Is.GreaterThanOrEqualTo(0.15));
            Assert.That(Magnitude(stereo, 1, 82.5), Is.GreaterThanOrEqualTo(0.07));
        });
    }

    [TestCase(0.5)]
    [TestCase(0.75)]
    public void OtherSlowSpeedsUseDefaultWindows(double speed)
    {
        var pcm = Pulse(1200, 264, 15_000);

        Assert.That(Render(pcm, speed), Is.EqualTo(RenderUntuned(pcm, speed)));
    }

    [Test]
    public void DrainsShortInputAcrossOddSampleReads()
    {
        using var song = DecodedAudio.CopyFrom(Enumerable.Repeat(0.25f, 1000).ToArray());
        using var alignedMixer = new ScheduledSampleMixer(song, 0);
        using var oddMixer = new ScheduledSampleMixer(song, 0);
        var aligned = new TimeStretchSampleProvider(alignedMixer, 0.25);
        var odd = new TimeStretchSampleProvider(oddMixer, 0.25);

        var expected = ReadAll(aligned, 256);
        var samples = ReadAll(odd, 31);

        Assert.Multiple(() =>
        {
            Assert.That(samples, Has.Length.EqualTo(4000));
            Assert.That(samples.Any(sample => MathF.Abs(sample) > 0.05f), Is.True);
            Assert.That(samples, Is.EqualTo(expected));
        });
    }

    private static float[] ReadAll(TimeStretchSampleProvider provider, int blockSize)
    {
        var result = new List<float>();
        var buffer = new float[blockSize + 3];
        for (int read; (read = provider.Read(buffer, 3, blockSize)) != 0;)
        {
            result.AddRange(buffer.AsSpan(3, read));
            Assert.That(provider.RenderedFrames, Is.EqualTo(result.Count / 2));
            Assert.That(result.Count, Is.LessThan(SampleRate * 10));
            if (provider.EndOfStream)
                Assert.That(provider.Read(buffer, 3, blockSize), Is.Zero);
        }
        Assert.That(provider.EndOfStream, Is.True);
        return result.ToArray();
    }

    private static float[] Render(float[] pcm, double speed)
    {
        using var song = DecodedAudio.CopyFrom(pcm);
        using var mixer = new ScheduledSampleMixer(song, 0);
        return ReadAll(new TimeStretchSampleProvider(mixer, speed), 1024);
    }

    private static float[] RenderUntuned(float[] pcm, double speed)
    {
        var processor = new SoundTouchProcessor { SampleRate = SampleRate, Channels = 2, Tempo = speed };
        var result = new List<float>();
        var output = new float[1024];
        void Drain()
        {
            for (int read; (read = processor.ReceiveSamples(output, output.Length / 2)) > 0;)
                result.AddRange(output.AsSpan(0, read * 2));
        }

        for (var offset = 0; offset < pcm.Length; offset += 2048)
        {
            var block = pcm.AsSpan(offset, Math.Min(pcm.Length - offset, 2048));
            processor.PutSamples(block, block.Length / 2);
            Drain();
        }
        processor.Flush();
        Drain();
        return result.ToArray();
    }

    private static float[] Pulse(int frequency, int length, int onset)
    {
        var pcm = new float[SampleRate * 2];
        for (var frame = 0; frame < length; frame++)
        {
            var envelope = Math.Sin(Math.PI * frame / length);
            var value = 0.9 * envelope * Math.Sin(2 * Math.PI * frequency * frame / SampleRate);
            pcm[2 * (onset + frame)] = pcm[2 * (onset + frame) + 1] = (float)value;
        }
        return pcm;
    }

    private static float[] StereoTone(double left, double right)
    {
        var pcm = new float[SampleRate * 2];
        for (var frame = 0; frame < SampleRate; frame++)
        {
            var radiansPerHertz = 2 * Math.PI * frame / SampleRate;
            pcm[frame * 2] = 0.5f * (float)Math.Sin(radiansPerHertz * left);
            pcm[frame * 2 + 1] = 0.5f * (float)Math.Sin(radiansPerHertz * right);
        }
        return pcm;
    }

    private static (int Clusters, int SpanFrames, float Peak) MeasurePulse(float[] pcm)
    {
        var first = -1;
        var last = -SampleRate;
        var clusters = 0;
        var peak = 0f;
        for (var frame = 0; frame < pcm.Length / 2; frame++)
        {
            var level = MathF.Abs(pcm[frame * 2]);
            peak = Math.Max(peak, level);
            if (level < 0.08f) continue;
            if (first < 0) first = frame;
            if (frame - last > SampleRate / 100) clusters++;
            last = frame;
        }
        return (clusters, first < 0 ? 0 : last - first, peak);
    }

    private static double Magnitude(float[] pcm, int channel, double frequency)
    {
        double cosineProjection = 0;
        double sineProjection = 0;
        for (var frame = SampleRate; frame < SampleRate * 3; frame++)
        {
            var angle = 2 * Math.PI * frequency * frame / SampleRate;
            var sample = pcm[frame * 2 + channel];
            cosineProjection += sample * Math.Cos(angle);
            sineProjection += sample * Math.Sin(angle);
        }
        return Math.Sqrt(cosineProjection * cosineProjection + sineProjection * sineProjection) / SampleRate;
    }

    private static double Frequency(float[] samples, int channel)
    {
        const int windowFrames = SampleRate / 2;
        var start = (samples.Length / 2 - windowFrames) / 2;
        var risingCrossings = 0;
        for (var frame = start; frame < start + windowFrames; frame++)
            if (samples[(frame - 1) * 2 + channel] <= 0 && samples[frame * 2 + channel] > 0)
                risingCrossings++;
        return risingCrossings * (double)SampleRate / windowFrames;
    }
}
