using Hitbench.Core.Entities;
using Hitbench.Services;
using NAudio.Wave;

namespace Hitbench.Test.Services;

public sealed class WorkstationPlaybackSpeedTests
{
    private const int SampleRate = 44_100;

    [Test]
    public async Task QuarterSpeedMixesSongAndHitBeforeStretching()
    {
        using var project = new TestProjectFolder("hit.wav");
        var song = new float[2 * SampleRate];
        var hit = new float[2 * (SampleRate / 10)];
        for (var frame = 0; frame < song.Length / 2; frame++)
            song[frame * 2] = 0.25f * MathF.Sin(2 * MathF.PI * 440 * frame / SampleRate);
        for (var frame = 0; frame < hit.Length / 2; frame++)
            hit[frame * 2 + 1] = 0.5f * MathF.Sin(2 * MathF.PI * 660 * frame / SampleRate);
        var output = new StubAudioOutput();
        using var service = new WorkstationAudioService(path => OpenPcm(path.EndsWith("hit.wav", StringComparison.Ordinal) ? hit : song), () => output);
        service.Open("song.wav");
        await service.UpdateSamplesAsync(project.ProjectPath, [new SamplePlaybackEvent(1, "hit.wav", 250, 100)], default);
        service.SetPlaybackSpeed(0.25);
        service.Play();

        var mixedPcm = (float[])song.Clone();
        for (var frame = 0; frame < hit.Length / 2; frame++)
            mixedPcm[(SampleRate / 4 + frame) * 2 + 1] = hit[frame * 2 + 1];
        using var mixed = DecodedAudio.CopyFrom(mixedPcm);
        using var mixer = new ScheduledSampleMixer(mixed, 0);
        var expected = ReadAll(new TimeStretchSampleProvider(mixer, 0.25));

        var actual = ReadAll(output.Source!);

        Assert.That(actual, Is.EqualTo(expected));
        Assert.That(actual.Where((_, index) => index % 2 == 1).Any(value => Math.Abs(value) > 0.1f), Is.True);
    }

    [Test]
    public async Task NormalSpeedKeepsDirectMixer()
    {
        var output = new StubAudioOutput();
        using var service = await PrepareAsync(() => output);

        service.Play();

        Assert.That(service.GetSnapshot().Speed, Is.EqualTo(1.0));
        Assert.That(output.Source, Is.TypeOf<ScheduledSampleMixer>());
    }

    [Test]
    public async Task UsesPlayedFramesAndRestartsAtSameSongPosition()
    {
        var first = new StubAudioOutput();
        var second = new StubAudioOutput();
        var outputs = new Queue<StubAudioOutput>([first, second]);
        using var service = await PrepareAsync(outputs.Dequeue);
        service.SetPlaybackSpeed(0.25);
        service.Play();
        first.Source!.Read(new float[SampleRate * 4], 0, SampleRate * 4);
        first.PlayedFrames = SampleRate;
        Assert.That(first.RenderedFrames!(), Is.EqualTo(2 * SampleRate));
        Assert.That(service.GetSnapshot().Position, Is.EqualTo(TimeSpan.FromMilliseconds(250)));

        service.SetPlaybackSpeed(0.75);
        first.RaiseRetiredStopped();

        Assert.That(first.IsDisposed, Is.True);
        Assert.That(service.GetSnapshot().Position, Is.EqualTo(TimeSpan.FromMilliseconds(250)));
        second.PlayedFrames = SampleRate;
        var snapshot = service.GetSnapshot();
        Assert.That(snapshot.IsPlaying, Is.True);
        Assert.That(snapshot.Position, Is.EqualTo(TimeSpan.FromSeconds(1)));
        Assert.That(snapshot.Speed, Is.EqualTo(0.75));
    }

    [Test]
    public async Task IdleRateChangePreservesSeekPositionAndStopRetainsRate()
    {
        using var service = await PrepareAsync(() => new StubAudioOutput());
        service.Play();
        service.Pause();
        service.Seek(TimeSpan.FromSeconds(1));

        service.SetPlaybackSpeed(0.5);

        Assert.That(service.GetSnapshot().IsPlaying, Is.False);
        Assert.That(service.GetSnapshot().Position, Is.EqualTo(TimeSpan.FromSeconds(1)));
        service.Stop();
        Assert.That(service.GetSnapshot().Position, Is.EqualTo(TimeSpan.Zero));
        Assert.That(service.GetSnapshot().Speed, Is.EqualTo(0.5));
    }

    [Test]
    public async Task EndOfStretchedOutputKeepsSongEndpointUntilRestart()
    {
        var output = new StubAudioOutput();
        var outputs = new Queue<StubAudioOutput>([output, new()]);
        using var service = await PrepareAsync(outputs.Dequeue);
        service.SetPlaybackSpeed(0.5);
        service.Seek(TimeSpan.FromMilliseconds(2990));
        service.Play();

        Assert.That(output.EndOfStream!(), Is.False);
        Assert.That(ReadAll(output.Source!), Has.Length.EqualTo(1764));
        Assert.That(output.RenderedFrames!(), Is.EqualTo(882));
        Assert.That(output.EndOfStream!(), Is.True);
        output.Complete();

        Assert.That(service.GetSnapshot().Position, Is.EqualTo(TimeSpan.FromSeconds(3)));
        Assert.That(service.GetSnapshot().IsPlaying, Is.False);
        service.Play();
        Assert.That(service.GetSnapshot().Position, Is.EqualTo(TimeSpan.Zero));
        Assert.That(service.GetSnapshot().Speed, Is.EqualTo(0.5));
    }

    [Test]
    public async Task FallbackUsesSelectedRate()
    {
        var fallback = new StubAudioOutput();
        using var project = new TestProjectFolder();
        using var service = new WorkstationAudioService(_ => OpenPcm(new float[SampleRate * 6]),
            () => new StubAudioOutput { FailInitialization = true }, () => fallback);
        service.Open("song.wav");
        await service.UpdateSamplesAsync(project.ProjectPath, [], default);
        service.SetPlaybackSpeed(0.25);
        service.Play();
        fallback.PlayedFrames = SampleRate;

        Assert.That(service.GetSnapshot().Warning, Is.Not.Null);
        Assert.That(service.GetSnapshot().Position, Is.EqualTo(TimeSpan.FromMilliseconds(250)));
    }

    [TestCase(0)]
    [TestCase(0.6)]
    [TestCase(double.NaN)]
    public void UnsupportedSpeedDoesNotChangeSelection(double speed)
    {
        using var service = new WorkstationAudioService(_ => throw new InvalidOperationException(), () => new StubAudioOutput());

        Assert.That(() => service.SetPlaybackSpeed(speed), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(service.GetSnapshot().Speed, Is.EqualTo(1.0));
    }

    private static async Task<WorkstationAudioService> PrepareAsync(Func<IAudioOutput> createOutput)
    {
        using var project = new TestProjectFolder();
        var service = new WorkstationAudioService(_ => OpenPcm(new float[SampleRate * 6]), createOutput);
        service.Open("song.wav");
        await service.UpdateSamplesAsync(project.ProjectPath, [], default);
        return service;
    }

    private static WaveStream OpenPcm(float[] pcm)
    {
        var bytes = new byte[pcm.Length * sizeof(float)];
        Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
        return new RawSourceWaveStream(new MemoryStream(bytes), WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2));
    }

    private static float[] ReadAll(ISampleProvider source)
    {
        var output = new List<float>();
        var buffer = new float[1024];
        for (int read; (read = source.Read(buffer, 0, buffer.Length)) > 0;)
        {
            output.AddRange(buffer.AsSpan(0, read));
            Assert.That(output.Count, Is.LessThan(SampleRate * 25));
        }
        return output.ToArray();
    }
}
