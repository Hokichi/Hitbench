using System.IO;
using Hitbench.Resources.DataModels;

namespace Hitbench.Services.FileSystem;

public sealed partial class OHsBeatmapImportReader
{
    private static IEnumerable<OHsBeatmapHitEvent> ReadEvents(string line, IReadOnlyList<OHsBeatmapTimingPoint> timing,
        decimal sliderMultiplier, CancellationToken token)
    {
        var fields = line.Split(',', 11, StringSplitOptions.TrimEntries);
        if (fields.Length < 5) throw Invalid("hit object");
        var start = Integer(fields[2], "hit timestamp", int.MinValue);
        var flags = Integer(fields[4], "hitsound flags");
        switch (Integer(fields[3], "hit object type") & (1 | 2 | 8 | 128))
        {
            case 1:
                yield return MakeEvent(start, flags, Rest(fields, 5));
                break;
            case 2:
                foreach (var edge in ReadSliderEdges(fields, start, flags, timing, sliderMultiplier, token))
                    yield return edge;
                break;
            case 8:
                if (fields.Length < 6) throw Invalid("spinner");
                var end = Integer(fields[5], "spinner finish", start);
                yield return MakeEvent(end, flags, Rest(fields, 6));
                break;
            case 128:
                if (fields.Length < 6) throw Invalid("hold");
                var hold = Rest(fields, 5).Split(':', 2);
                Integer(hold[0], "hold finish", start);
                yield return MakeEvent(start, flags, hold.Length == 2 ? hold[1] : "");
                break;
            default:
                throw Invalid("hit object type");
        }
    }

    private static IEnumerable<OHsBeatmapHitEvent> ReadSliderEdges(string[] fields, int start, int flags,
        IReadOnlyList<OHsBeatmapTimingPoint> timing, decimal multiplier, CancellationToken token)
    {
        if (fields.Length < 8 || fields[5].Length == 0) throw Invalid("slider");
        var spans = Integer(fields[6], "slider span count", 1, 9000);
        var length = Number(fields[7], "slider length");
        if (length < 0) throw Invalid("slider length");
        var startTiming = TimingAt(timing, start);
        var beatLength = startTiming?.BeatLength ?? 0;
        if (beatLength == 0)
            beatLength = timing.FirstOrDefault(p => p.BeatLength > 0).BeatLength;
        if (beatLength <= 0) throw Invalid("slider timing");
        var velocity = startTiming?.SliderVelocity ?? 1m;
        var spanNumerator = length * beatLength;
        var speed = 100 * multiplier * velocity;
        var sounds = fields.Length > 8 ? fields[8].Split('|') : [];
        var sets = fields.Length > 9 ? fields[9].Split('|') : [];
        var sample = MakeEvent(start, flags, Rest(fields, 10));
        for (var edge = 0; edge <= spans; edge++)
        {
            token.ThrowIfCancellationRequested();
            var timestamp = start + decimal.Round(edge * spanNumerator / speed, 0, MidpointRounding.AwayFromZero);
            if (timestamp is < int.MinValue or > int.MaxValue) throw Invalid("slider edge timestamp");
            var edgeFlags = OptionalInteger(sounds, edge, "slider edge hitsound flags", defaultValue: flags);
            var banks = edge < sets.Length ? sets[edge].Split(':') : [];
            yield return sample with
            {
                Timestamp = (int)timestamp,
                Flags = edgeFlags,
                NormalSet = OptionalInteger(banks, 0, "slider edge normal set", 0, 3, sample.NormalSet),
                AdditionSet = OptionalInteger(banks, 1, "slider edge addition set", 0, 3, sample.AdditionSet)
            };
        }
    }

    private static string Rest(string[] fields, int start) => string.Join(',', fields.Skip(start));

    private static OHsBeatmapHitEvent MakeEvent(int timestamp, int flags, string sample)
    {
        var fields = sample.Split(':', 5, StringSplitOptions.TrimEntries);
        return new(timestamp, flags, OptionalInteger(fields, 0, "normal sample set", 0, 3),
            OptionalInteger(fields, 1, "addition sample set", 0, 3), OptionalInteger(fields, 2, "sample index"),
            fields.Length > 4 ? fields[4] : "");
    }
}
