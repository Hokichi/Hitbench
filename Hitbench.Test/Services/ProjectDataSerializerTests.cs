using Hitbench.Core.Entities;
using Hitbench.Services.ProjectFiles;

namespace Hitbench.Test.Services;

public class ProjectDataSerializerTests
{
    [Test]
    public void OsuWarningDefaultsAndRoundTrips()
    {
        Assert.That(ProjectDataSerializer.Deserialize("{}").ShowOsuImportWarning, Is.True);
        var json = ProjectDataSerializer.Serialize(new ProjectData { ShowOsuImportWarning = false });
        Assert.That(ProjectDataSerializer.Deserialize(json).ShowOsuImportWarning, Is.False);
        Assert.That(ProjectDataSerializer.Deserialize("""{"showOsuImportWarning":false}""").ShowOsuImportWarning, Is.False);
    }

    [TestCase("""{"ShowOsuImportWarning":null}""")]
    [TestCase("""{"ShowOsuImportWarning":1}""")]
    [TestCase("""{"ShowOsuImportWarning":"false"}""")]
    [TestCase("""{"ShowOsuImportWarning":true,"showOsuImportWarning":false}""")]
    public void InvalidOsuWarningIsRejected(string json) =>
        Assert.Throws<InvalidDataException>(() => ProjectDataSerializer.Deserialize(json));

    [Test]
    public void InstrumentAutoPlayDefaultsAndRoundTrips()
    {
        var value = ProjectDataSerializer.Deserialize("{}");
        Assert.That(value.ShouldInstTracksAutoPlay, Is.False);
        value.ShouldInstTracksAutoPlay = true;
        Assert.That(ProjectDataSerializer.Deserialize(ProjectDataSerializer.Serialize(value)).ShouldInstTracksAutoPlay, Is.True);
        Assert.Throws<InvalidDataException>(() => ProjectDataSerializer.Deserialize("{\"ShouldInstTracksAutoPlay\":\"yes\"}"));
    }

    [Test]
    public void VariantCasingPreservesSamplesAndAddition()
    {
        var value = ProjectDataSerializer.Deserialize("""
            {"tracks":[{"addition":"Drum","name":"Kick","selectedsamplefilename":"Hit.WAV",
            "samples":[{"filename":"Hit.WAV","timestamp":125}]}]}
            """);
        var track = ProjectDataSerializer.Deserialize(ProjectDataSerializer.Serialize(value)).Tracks.Single();
        Assert.That((track.Name, track.Addition, track.SelectedSampleFileName), Is.EqualTo(("Kick", "Drum", "Hit.WAV")));
        Assert.That((track.Samples.Single().FileName, track.Samples.Single().Timestamp), Is.EqualTo(("Hit.WAV", 125)));
    }

    [TestCase("""{"samples":[{"path":"Old/Hit.WAV","timestamps":[125,625]}]}""")]
    [TestCase("""{"tracks":[{"samples":[{"filename":"Old/Hit.WAV","timestamps":[125,625]}]}]}""")]
    public void VariantLegacyFieldsExpandWithoutLoss(string json)
    {
        var track = ProjectDataSerializer.Deserialize(json).Tracks.Single();
        Assert.That(track.SelectedSampleFileName, Is.EqualTo("Old/Hit.WAV"));
        Assert.That(track.Samples.Select(s => (s.FileName, s.Timestamp)),
            Is.EqualTo(new[] { ("Old/Hit.WAV", 125), ("Old/Hit.WAV", 625) }));
    }

    [TestCase("""{"Tracks":[],"tracks":[]}""")]
    [TestCase("""{"Tracks":[{"Samples":[],"samples":[]}]}""")]
    [TestCase("""{"Tracks":[{"Addition":"Drum","addition":"Drum"}]}""")]
    [TestCase("""{"Tracks":[{"Samples":[{"Timestamp":125,"timestamp":125}]}]}""")]
    [TestCase("""{"Samples":[{"Path":"a.wav","path":"a.wav","Timestamps":[0]}]}""")]
    [TestCase("""{"Tracks":[{"Volume":70,"volume":70}]}""")]
    [TestCase("""{"BPMs":[120],"bpms":[120]}""")]
    public void AmbiguousMemberVariantsAreRejected(string json) =>
        Assert.Throws<InvalidDataException>(() => ProjectDataSerializer.Deserialize(json));

    [Test]
    public void InstrumentalDictionaryKeysAndAuthoredValuesArePreserved()
    {
        var project = ProjectDataSerializer.Deserialize("""
            {"tracks":[{"kind":"Instrumental","name":"Piano","keyfiles":{"C4":"Piano/Note.WAV"},
            "notes":[{"key":"C4","timestamp":125}]}]}
            """);
        var track = ProjectDataSerializer.Deserialize(ProjectDataSerializer.Serialize(project)).Tracks.Single();
        Assert.That(track, Is.TypeOf<InstrumentalTrack>());
        var instrument = (InstrumentalTrack)track;
        Assert.That(instrument.KeyFiles.Single(), Is.EqualTo(new KeyValuePair<string, string>("C4", "Piano/Note.WAV")));
        Assert.That((instrument.Notes.Single().Key, instrument.Notes.Single().Timestamp), Is.EqualTo(("C4", 125)));
    }

    [Test]
    public void TracksTakePrecedenceOverLegacySamples()
    {
        var track = ProjectDataSerializer.Deserialize("""
            {"tracks":[{"samples":[{"filename":"current.wav","timestamp":125}]}],
             "samples":[{"path":"old.wav","timestamps":[625]}]}
            """).Tracks.Single();
        Assert.That((track.Samples.Single().FileName, track.Samples.Single().Timestamp), Is.EqualTo(("current.wav", 125)));
    }

    [TestCase("0")]
    [TestCase("\"obsolete\"")]
    public void LegacyNodeVolumesAreIgnoredAndTrackAndControlVolumesSurvive(string volume)
    {
        var json = "{\"Tracks\":[{\"Volume\":70,\"Samples\":[{\"FileName\":\"hit.wav\",\"Timestamp\":125,\"Volume\":" + volume + "}]},{\"Kind\":\"Instrumental\",\"Volume\":70,\"Notes\":[{\"Key\":\"C4\",\"Timestamp\":125,\"Volume\":" + volume + "}]}],\"ControlPoints\":[{\"Timestamp\":0,\"Volume\":40}]}";
        var saved = Newtonsoft.Json.Linq.JObject.Parse(ProjectDataSerializer.Serialize(ProjectDataSerializer.Deserialize(json)));
        Assert.That(saved.SelectTokens("Tracks[*].Samples[*].Volume"), Is.Empty);
        Assert.That(saved.SelectTokens("Tracks[*].Notes[*].Volume"), Is.Empty);
        Assert.That(saved.SelectTokens("Tracks[*].Volume").Select(t => (int)t), Is.All.EqualTo(70));
        Assert.That((int)saved["ControlPoints"]![0]!["Volume"]!, Is.EqualTo(40));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void SampleTypesRoundTrip(int type)
    {
        var original = new Track { SampleType = (Hitbench.Core.Enums.SampleType)type };
        var restored = ProjectDataSerializer.Deserialize(ProjectDataSerializer.Serialize(new ProjectData { Tracks = [original] })).Tracks.Single();
        Assert.That(restored.SampleType, Is.EqualTo(original.SampleType));
        Assert.That(ProjectDataSerializer.Deserialize("{\"Tracks\":[{\"SampleType\":null}]}").Tracks.Single().SampleType, Is.EqualTo(Hitbench.Core.Enums.SampleType.Normal));
    }

    [TestCase("99")]
    [TestCase("true")]
    public void InvalidSampleTypeIsRejected(string token) =>
        Assert.Throws<InvalidDataException>(() => ProjectDataSerializer.Deserialize("{\"Tracks\":[{\"SampleType\":" + token + "}]}"));

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void TrackFlagsRoundTripAllCombinations(bool muted, bool soloed)
    {
        var project = new ProjectData
        {
            Tracks = [new Track { IsTrackMuted = muted, IsTrackSoloed = soloed,
            Name = "Kick", Volume = 70, Samples = [new Sample { FileName = "kick.wav", Timestamp = 125 }] }]
        };
        var track = ProjectDataSerializer.Deserialize(ProjectDataSerializer.Serialize(project)).Tracks.Single();
        Assert.That(track.IsTrackMuted, Is.EqualTo(muted));
        Assert.That(track.IsTrackSoloed, Is.EqualTo(soloed));
        Assert.That(track.Name, Is.EqualTo("Kick"));
        Assert.That(track.Volume, Is.EqualTo(70));
        Assert.That(track.Samples.Single().Timestamp, Is.EqualTo(125));
    }

    [TestCase("{\"Tracks\":[{}]}", false, false)]
    [TestCase("{\"Tracks\":[{\"IsTrackMuted\":true}]}", true, false)]
    [TestCase("{\"Tracks\":[{\"IsTrackSoloed\":true}]}", false, true)]
    [TestCase("{\"Samples\":[{\"Path\":\"old.wav\",\"Timestamps\":[0]}]}", false, false)]
    public void OlderAndLegacyProjectsDefaultTrackFlagsToFalse(string json, bool muted, bool soloed)
    {
        var track = ProjectDataSerializer.Deserialize(json).Tracks.Single();
        Assert.That(track.IsTrackMuted, Is.EqualTo(muted));
        Assert.That(track.IsTrackSoloed, Is.EqualTo(soloed));
    }

    [TestCase("null")]
    [TestCase("\"true\"")]
    [TestCase("1")]
    [TestCase("[]")]
    [TestCase("{}")]
    public void TrackFlagsRejectNonBooleanJson(string token)
    {
        foreach (var property in new[] { "IsTrackMuted", "IsTrackSoloed", "isTrackMuted", "istracksoloed" })
            Assert.Throws<InvalidDataException>(() =>
                ProjectDataSerializer.Deserialize("{\"Tracks\":[{\"" + property + "\":" + token + "}]}"));
    }

    [TestCase("{\"Tracks\":[{}]}")]
    [TestCase("{\"Tracks\":[{\"Sampleset\":null,\"Addition\":null}]}")]
    [TestCase("{\"Samples\":[{\"Path\":\"old.wav\",\"Timestamps\":[0]}]}")]
    public void MetadataDefaultsForOldAndNullFields(string json)
    {
        var track = ProjectDataSerializer.Deserialize(json).Tracks.Single();
        Assert.That(track.Addition, Is.EqualTo("None"));
    }

    [TestCase("Normal", "None")]
    [TestCase("Soft", "Normal")]
    [TestCase("Drum", "Soft")]
    [TestCase("Normal", "Drum")]
    public void MetadataDefaultsAndRoundTripsAllChoices(string sampleset, string addition)
    {
        var project = new ProjectData
        {
            Tracks = [new Track { Addition = addition,
            Name = "Kick", SelectedSampleFileName = "kick.wav", Volume = 75,
            Samples = [new Sample { FileName = "kick.wav", Timestamp = 125}] }]
        };
        var track = ProjectDataSerializer.Deserialize(ProjectDataSerializer.Serialize(project)).Tracks.Single();
        Assert.That(track.Addition, Is.EqualTo(addition));
        Assert.That(track.Name, Is.EqualTo("Kick"));
        Assert.That(track.SelectedSampleFileName, Is.EqualTo("kick.wav"));
        Assert.That(track.Volume, Is.EqualTo(75));
        Assert.That(track.Samples.Single().Timestamp, Is.EqualTo(125));
    }

    [TestCase("\"None\"")]
    [TestCase("\"unknown\"")]
    [TestCase("123")]
    [TestCase("true")]
    [TestCase("{}")]
    [TestCase("[]")]
    public void MetadataRejectsMalformedValuesEvenWithoutSamples(string value)
    {
        if (value != "\"None\"")
            Assert.Throws<InvalidDataException>(() => ProjectDataSerializer.Deserialize("{\"Tracks\":[{\"Addition\":" + value + ",\"Samples\":[]}]}"));
    }

    [Test]
    public void TrackNamesDefaultEmptyAndRoundTripIndependentlyOfSample()
    {
        Assert.That(new Track().Name, Is.Empty);
        var name = "กลอง " + new string('a', 1024);
        var project = new ProjectData
        {
            Tracks = [new Track { Name = name, SelectedSampleFileName = "kick.wav" },
            new Track { Name = name }, new Track()]
        };
        var restored = ProjectDataSerializer.Deserialize(ProjectDataSerializer.Serialize(project));
        Assert.That(restored.Tracks.Select(track => track.Name), Is.EqualTo(new[] { name, name, "" }));
        Assert.That(restored.Tracks[0].SelectedSampleFileName, Is.EqualTo("kick.wav"));
    }

    [TestCase("{\"Tracks\":[{}]}")]
    [TestCase("{\"Tracks\":[{\"Name\":null}]}")]
    [TestCase("{\"Samples\":[{\"Path\":\"old.wav\",\"Timestamps\":[0]}]}")]
    public void OlderProjectsAndNullNamesLoadAsEmpty(string json) =>
        Assert.That(ProjectDataSerializer.Deserialize(json).Tracks.Single().Name, Is.Empty);

    [TestCase("123")]
    [TestCase("true")]
    [TestCase("{}")]
    [TestCase("[]")]
    public void RejectsNonStringTrackNames(string token)
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            ProjectDataSerializer.Deserialize("{\"Tracks\":[{\"Name\":" + token + "}]}"));
        Assert.That(error!.Message, Is.EqualTo("Track Name must be a string or null."));
    }

    [Test]
    public void RoundTripsTracksAndSamples()
    {
        var source = new ProjectData
        {
            BeatmapPath = "song",
            UninheritedPoints = TimingTestData.Points([125], [120]),
            Tracks = [new Track { Volume = 75, SelectedSampleFileName = "kick.wav", Samples = [new Sample { FileName = "kick.wav", Timestamp = 125 }] }]
        };
        var restored = ProjectDataSerializer.Deserialize(ProjectDataSerializer.Serialize(source));
        Assert.Multiple(() =>
        {
            Assert.That(restored.BeatmapPath, Is.EqualTo("song"));
            Assert.That(restored.UninheritedPoints.Select(p => p.Offset).ToArray(), Is.EqualTo(new[] { 125 }));
            Assert.That(restored.Tracks[0].Volume, Is.EqualTo(75));
            Assert.That(restored.Tracks[0].Samples[0].FileName, Is.EqualTo("kick.wav"));
            Assert.That(restored.Tracks[0].Samples[0].Timestamp, Is.EqualTo(125));
            Assert.That(restored.Tracks[0].SelectedSampleFileName, Is.EqualTo("kick.wav"));
        });
    }

    [Test]
    public void LegacySamplesBecomeTracksWithoutLosingPathOrTimestamps()
    {
        const string json = "{\"BeatmapPath\":\"song\",\"Samples\":[{\"Path\":\"old/kick.wav\",\"Volume\":42,\"Timestamps\":[125]}]}";
        var restored = ProjectDataSerializer.Deserialize(json);
        Assert.That(restored.Tracks, Has.Count.EqualTo(1));
        Assert.That(restored.Tracks[0].Samples[0].FileName, Is.EqualTo("old/kick.wav"));
        Assert.That(restored.Tracks[0].Samples[0].Timestamp, Is.EqualTo(125));
    }

    [Test]
    public void LegacyTrackTimestampArrayExpandsWithoutLosingPlacementOrder()
    {
        const string json = "{\"Tracks\":[{\"Volume\":75,\"Samples\":[{\"FileName\":\"a.wav\",\"Volume\":23,\"Timestamps\":[125,625]}]}]}";

        var restored = ProjectDataSerializer.Deserialize(json);

        Assert.That(restored.Tracks.Single().SelectedSampleFileName, Is.EqualTo("a.wav"));
        Assert.That(restored.Tracks.Single().Samples.Select(sample => sample.Timestamp), Is.EqualTo(new[] { 125, 625 }));
    }

    [Test]
    public void EmptyLegacyTimestampArrayKeepsSelectionWithoutInventingPlacement()
    {
        const string json = "{\"Tracks\":[{\"Samples\":[{\"FileName\":\"a.wav\",\"Timestamps\":[]}]}]}";
        var restored = ProjectDataSerializer.Deserialize(json);
        Assert.That(restored.Tracks.Single().SelectedSampleFileName, Is.EqualTo("a.wav"));
        Assert.That(restored.Tracks.Single().Samples, Is.Empty);
    }

    [Test]
    public void RejectsMalformedLegacyTimestampCollection()
    {
        const string json = "{\"Tracks\":[{\"Samples\":[{\"FileName\":\"a.wav\",\"Timestamps\":\"125\"}]}]}";
        Assert.Throws<InvalidDataException>(() => ProjectDataSerializer.Deserialize(json));
    }

    [TestCase("{\"Tracks\":{}}")]
    [TestCase("{\"Tracks\":[null]}")]
    [TestCase("{\"Tracks\":[{\"Samples\":null}]}")]
    [TestCase("{\"Tracks\":[{\"Samples\":[null]}]}")]
    public void RejectsInvalidTrackCollections(string json) =>
        Assert.Throws<InvalidDataException>(() => ProjectDataSerializer.Deserialize(json));
}
