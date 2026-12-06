using NAudio.Wave;
using SoundTouch;

namespace Hitbench.Services;

internal sealed class TimeStretchSampleProvider : ISampleProvider
{
    private readonly ScheduledSampleMixer source;
    private readonly SoundTouchProcessor processor;
    private readonly float[] input = new float[2048];
    private long renderedFrames;
    private bool flushed;
    private bool pendingRight;
    private float right;
    private volatile bool endOfStream;

    public TimeStretchSampleProvider(ScheduledSampleMixer source, double speed)
    {
        this.source = source;
        processor = new SoundTouchProcessor
        {
            SampleRate = WaveFormat.SampleRate,
            Channels = WaveFormat.Channels,
            Tempo = speed
        };
        if (speed == 0.25)
        {
            // Shorter sequences keep repeated attacks closer together at fourfold stretch.
            processor.SetSetting(SettingId.SequenceDurationMs, 30);
            processor.SetSetting(SettingId.SeekWindowDurationMs, 14);
            processor.SetSetting(SettingId.OverlapDurationMs, 13);
        }
    }

    public WaveFormat WaveFormat => source.WaveFormat;
    public long RenderedFrames => Volatile.Read(ref renderedFrames);
    public bool EndOfStream => endOfStream;

    public int Read(float[] buffer, int offset, int count)
    {
        var destination = buffer.AsSpan(offset, count);
        var written = 0;
        var carriedSample = pendingRight ? 1 : 0;
        if (pendingRight && count > 0)
        {
            destination[written++] = right;
            pendingRight = false;
        }

        Span<float> pair = stackalloc float[2];
        while (written < count)
        {
            FeedUntilReady();
            if (processor.AvailableSamples == 0) break;

            var frames = (count - written) / 2;
            if (frames > 0)
            {
                written += processor.ReceiveSamples(destination[written..], frames) * 2;
            }
            else
            {
                processor.ReceiveSamples(pair, 1);
                destination[written++] = pair[0];
                right = pair[1];
                pendingRight = true;
            }
        }

        Volatile.Write(ref renderedFrames, renderedFrames + (written + carriedSample) / 2);
        endOfStream = flushed && !pendingRight && processor.AvailableSamples == 0;
        return written;
    }

    private void FeedUntilReady()
    {
        while (!flushed && processor.AvailableSamples == 0)
        {
            var read = source.Read(input, 0, input.Length);
            if (source.Faulted) throw new InvalidOperationException("The workstation mix failed to render.");
            if (read > 0) processor.PutSamples(input, read / 2);
            if (read == 0 || source.EndOfStream)
            {
                processor.Flush();
                flushed = true;
            }
        }
    }
}
