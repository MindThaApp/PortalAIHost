# Music Portal — Core Implementation

```xml src/MusicPortal/MusicPortal.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0-windows10.0.22621.0</TargetFramework>
    <TargetPlatformMinVersion>10.0.19041.0</TargetPlatformMinVersion>
    <RootNamespace>MusicPortal</RootNamespace>
    <ApplicationManifest>app.manifest</ApplicationManifest>
    <Platforms>x64;ARM64</Platforms>
    <RuntimeIdentifiers>win-x64;win-arm64</RuntimeIdentifiers>
    <UseWinUI>true</UseWinUI>
    <EnableMsixTooling>true</EnableMsixTooling>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <LangVersion>13</LangVersion>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.WindowsAppSDK" Version="1.7.250401001" />
    <PackageReference Include="Microsoft.Windows.SDK.BuildTools" Version="10.0.26100.1742" />
    <PackageReference Include="CommunityToolkit.Mvvm" Version="8.4.0" />
    <PackageReference Include="Microsoft.Graphics.Win2D" Version="1.3.2" />
    <PackageReference Include="Microsoft.Data.Sqlite" Version="10.0.0" />
  </ItemGroup>

  <ItemGroup>
    <Content Include="Schema\create-tables.sql" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
```

```sql src/MusicPortal/Schema/create-tables.sql
PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS Pieces (
    Id TEXT PRIMARY KEY,
    Title TEXT NOT NULL,
    Composer TEXT NOT NULL DEFAULT '',
    InstrumentId TEXT NOT NULL,
    Difficulty INTEGER NOT NULL DEFAULT 1,
    MusicXmlPath TEXT,
    AudioPath TEXT,
    TempoBpm REAL NOT NULL DEFAULT 120.0,
    BestScore REAL NOT NULL DEFAULT 0.0,
    CreatedUtc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS PracticeSessions (
    Id TEXT PRIMARY KEY,
    PieceId TEXT NOT NULL,
    InstrumentId TEXT NOT NULL,
    StartedUtc TEXT NOT NULL,
    DurationSeconds INTEGER NOT NULL,
    AccuracyPercent REAL NOT NULL,
    PerfectNotes INTEGER NOT NULL DEFAULT 0,
    GoodNotes INTEGER NOT NULL DEFAULT 0,
    MissedNotes INTEGER NOT NULL DEFAULT 0,
    TempoScale REAL NOT NULL DEFAULT 1.0,
    FOREIGN KEY (PieceId) REFERENCES Pieces(Id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS IX_PracticeSessions_StartedUtc ON PracticeSessions(StartedUtc);
CREATE INDEX IF NOT EXISTS IX_PracticeSessions_InstrumentId ON PracticeSessions(InstrumentId);
```

```csharp src/MusicPortal/Models/Instrument.cs
namespace MusicPortal.Models;

/// <summary>
/// Supported musical instrument categories.
/// </summary>
public enum InstrumentKind
{
    Piano,
    Violin,
    Guitar
}

/// <summary>
/// Musical clef types supported by the sheet music renderer.
/// </summary>
public enum ClefKind
{
    Treble,
    Bass,
    GrandStaff
}

/// <summary>
/// Describes a musical instrument, its default notation settings, and tuning reference.
/// </summary>
public sealed record Instrument(
    string Id,
    string Name,
    InstrumentKind Kind,
    ClefKind DefaultClef,
    double ReferenceA4Hz = 440.0,
    int TranspositionSemitones = 0,
    int MinMidiNote = 21,
    int MaxMidiNote = 108)
{
    /// <summary>
    /// Built-in default instruments shipped with Music Portal.
    /// </summary>
    public static IReadOnlyList<Instrument> Defaults { get; } =
    [
        new("piano", "Piano", InstrumentKind.Piano, ClefKind.GrandStaff, 440.0, 0, 21, 108),
        new("violin", "Violin", InstrumentKind.Violin, ClefKind.Treble, 440.0, 0, 55, 103),
        new("guitar", "Guitar", InstrumentKind.Guitar, ClefKind.Treble, 440.0, -12, 40, 88)
    ];
}
```

```csharp src/MusicPortal/Models/Note.cs
namespace MusicPortal.Models;

/// <summary>
/// Standard rhythmic note durations from whole note to 32nd note.
/// </summary>
public enum NoteDuration
{
    Whole = 1,
    Half = 2,
    Quarter = 4,
    Eighth = 8,
    Sixteenth = 16,
    ThirtySecond = 32
}

/// <summary>
/// Represents a single musical note or rest inside a parsed score.
/// </summary>
public sealed record Note(
    int MidiPitch,
    string Step,
    int Octave,
    int Alter,
    NoteDuration Duration,
    double StartBeat,
    double DurationBeats,
    int MeasureNumber,
    int StaffNumber = 1,
    bool IsRest = false,
    bool IsTiedStart = false,
    bool IsTiedStop = false,
    bool IsSlurStart = false,
    bool IsSlurStop = false,
    string? Dynamic = null);
```

```csharp src/MusicPortal/Models/Score.cs
namespace MusicPortal.Models;

/// <summary>
/// Represents a time signature (e.g., 4/4, 3/4, 6/8).
/// </summary>
public sealed record TimeSignature(int Beats, int BeatType)
{
    public override string ToString() => $"{Beats}/{BeatType}";
}

/// <summary>
/// Represents a parsed MusicXML score ready for rendering and real-time grading.
/// </summary>
public sealed record Score(
    string Title,
    string Composer,
    ClefKind Clef,
    int KeySignatureFifths,
    TimeSignature TimeSignature,
    double TempoBpm,
    IReadOnlyList<Note> Notes)
{
    /// <summary>
    /// Total duration of the score in beats.
    /// </summary>
    public double TotalBeats => Notes.Count == 0 ? 0 : Notes.Max(n => n.StartBeat + n.DurationBeats);

    /// <summary>
    /// Converts a beat position to a timestamp in seconds at the score's tempo and playback speed.
    /// </summary>
    public double BeatToSeconds(double beat, double speedMultiplier = 1.0)
    {
        var effectiveBpm = Math.Max(1.0, TempoBpm * speedMultiplier);
        return (beat / effectiveBpm) * 60.0;
    }

    /// <summary>
    /// Converts a timestamp in seconds to a beat position.
    /// </summary>
    public double SecondsToBeat(double seconds, double speedMultiplier = 1.0)
    {
        var effectiveBpm = Math.Max(1.0, TempoBpm * speedMultiplier);
        return (seconds / 60.0) * effectiveBpm;
    }
}
```

```csharp src/MusicPortal/Models/Piece.cs
namespace MusicPortal.Models;

/// <summary>
/// Metadata for a musical piece stored in the user's library.
/// </summary>
public sealed record Piece(
    string Id,
    string Title,
    string Composer,
    string InstrumentId,
    int Difficulty,
    string? MusicXmlPath,
    string? AudioPath,
    double TempoBpm,
    double BestScore,
    DateTimeOffset CreatedUtc);
```

```csharp src/MusicPortal/Models/PracticeSession.cs
namespace MusicPortal.Models;

/// <summary>
/// Represents a completed practice session recorded in SQLite.
/// </summary>
public sealed record PracticeSession(
    string Id,
    string PieceId,
    string InstrumentId,
    DateTimeOffset StartedUtc,
    int DurationSeconds,
    double AccuracyPercent,
    int PerfectNotes,
    int GoodNotes,
    int MissedNotes,
    double TempoScale);
```

```csharp src/MusicPortal/Models/PitchResult.cs
namespace MusicPortal.Models;

/// <summary>
/// Grading outcome when comparing a detected pitch against an expected score note.
/// </summary>
public enum NoteGrade
{
    None,
    Perfect,
    Good,
    Early,
    Late,
    WrongNote
}

/// <summary>
/// Real-time pitch detection measurement from microphone audio.
/// </summary>
public sealed record PitchResult(
    double FrequencyHz,
    int MidiNote,
    string NoteName,
    double CentsDeviation,
    double Confidence,
    double RmsLevel,
    bool IsPitched);

/// <summary>
/// Result of grading a single performed note against the score.
/// </summary>
public sealed record GradeResult(
    NoteGrade Grade,
    Note? ExpectedNote,
    PitchResult Detected,
    double TimingErrorMs);
```

```csharp src/MusicPortal/Helpers/MusicTheory.cs
namespace MusicPortal.Helpers;

/// <summary>
/// Music theory conversions between frequencies, MIDI note numbers, note names, and cents deviation.
/// </summary>
public static class MusicTheory
{
    private static readonly string[] SharpNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
    private static readonly string[] FlatNames = ["C", "Db", "D", "Eb", "E", "F", "Gb", "G", "Ab", "A", "Bb", "B"];

    /// <summary>
    /// Converts a frequency in Hertz to a continuous MIDI note number.
    /// </summary>
    public static double FrequencyToMidi(double frequencyHz, double a4Hz = 440.0)
    {
        if (frequencyHz <= 0 || a4Hz <= 0)
        {
            return 0;
        }

        return 69.0 + 12.0 * Math.Log2(frequencyHz / a4Hz);
    }

    /// <summary>
    /// Converts a MIDI note number to a frequency in Hertz.
    /// </summary>
    public static double MidiToFrequency(int midiNote, double a4Hz = 440.0)
        => a4Hz * Math.Pow(2.0, (midiNote - 69) / 12.0);

    /// <summary>
    /// Returns the nearest MIDI note number and cents deviation (-50 to +50) for a given frequency.
    /// </summary>
    public static (int MidiNote, double CentsDeviation) FrequencyToNearestMidi(double frequencyHz, double a4Hz = 440.0)
    {
        var exactMidi = FrequencyToMidi(frequencyHz, a4Hz);
        var nearest = (int)Math.Round(exactMidi);
        var cents = (exactMidi - nearest) * 100.0;
        return (nearest, cents);
    }

    /// <summary>
    /// Formats a MIDI note number as a pitch name such as <c>C4</c> or <c>A#3</c>.
    /// </summary>
    public static string MidiToNoteName(int midiNote, bool preferFlats = false)
    {
        var names = preferFlats ? FlatNames : SharpNames;
        var pitchClass = ((midiNote % 12) + 12) % 12;
        var octave = (midiNote / 12) - 1;
        return $"{names[pitchClass]}{octave}";
    }

    /// <summary>
    /// Converts a MusicXML step (<c>C</c>..<c>B</c>), alteration (-1, 0, +1), and octave to a MIDI note number.
    /// </summary>
    public static int StepToMidi(string step, int alter, int octave)
    {
        var baseOffset = step.ToUpperInvariant() switch
        {
            "C" => 0,
            "D" => 2,
            "E" => 4,
            "F" => 5,
            "G" => 7,
            "A" => 9,
            "B" => 11,
            _ => 0
        };

        return ((octave + 1) * 12) + baseOffset + alter;
    }
}
```

```csharp src/MusicPortal/Helpers/AudioMath.cs
namespace MusicPortal.Helpers;

/// <summary>
/// Digital signal processing utilities for pitch detection and waveform analysis.
/// </summary>
public static class AudioMath
{
    /// <summary>
    /// Computes the Root Mean Square (RMS) amplitude of an audio buffer.
    /// </summary>
    public static double ComputeRms(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
        {
            return 0;
        }

        double sum = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            double s = samples[i];
            sum += s * s;
        }

        return Math.Sqrt(sum / samples.Length);
    }

    /// <summary>
    /// Applies a Hann window in-place to reduce spectral leakage.
    /// </summary>
    public static void ApplyHannWindow(Span<float> samples)
    {
        int n = samples.Length;
        if (n <= 1)
        {
            return;
        }

        double factor = 2.0 * Math.PI / (n - 1);
        for (int i = 0; i < n; i++)
        {
            double w = 0.5 * (1.0 - Math.Cos(factor * i));
            samples[i] = (float)(samples[i] * w);
        }
    }

    /// <summary>
    /// Estimates the fundamental frequency using normalised autocorrelation with parabolic interpolation.
    /// </summary>
    public static (double FrequencyHz, double Confidence) DetectPitchAutocorrelation(
        ReadOnlySpan<float> samples,
        int sampleRate,
        double minFreqHz = 50.0,
        double maxFreqHz = 2100.0)
    {
        int n = samples.Length;
        if (n < 64 || sampleRate <= 0)
        {
            return (0, 0);
        }

        int minLag = Math.Max(2, (int)(sampleRate / maxFreqHz));
        int maxLag = Math.Min(n / 2, (int)(sampleRate / minFreqHz));
        if (maxLag <= minLag)
        {
            return (0, 0);
        }

        // Remove DC offset
        double mean = 0;
        for (int i = 0; i < n; i++) mean += samples[i];
        mean /= n;

        var centered = new float[n];
        double zeroLagEnergy = 0;
        for (int i = 0; i < n; i++)
        {
            float v = (float)(samples[i] - mean);
            centered[i] = v;
            zeroLagEnergy += v * v;
        }

        if (zeroLagEnergy < 1e-7)
        {
            return (0, 0);
        }

        var corr = new double[maxLag + 1];
        int bestLag = -1;
        double bestCorr = 0;

        for (int lag = minLag; lag <= maxLag; lag++)
        {
            double sum = 0;
            int limit = n - lag;
            for (int i = 0; i < limit; i++)
            {
                sum += centered[i] * centered[i + lag];
            }

            double normalized = sum / zeroLagEnergy;
            corr[lag] = normalized;
            if (normalized > bestCorr)
            {
                bestCorr = normalized;
                bestLag = lag;
            }
        }

        if (bestLag <= minLag || bestLag >= maxLag || bestCorr < 0.25)
        {
            return (0, bestCorr);
        }

        // Parabolic interpolation around bestLag for sub-sample accuracy
        double y0 = corr[bestLag - 1];
        double y1 = corr[bestLag];
        double y2 = corr[bestLag + 1];
        double denom = (2.0 * y1) - y0 - y2;
        double shift = Math.Abs(denom) > 1e-9 ? 0.5 * (y2 - y0) / denom : 0;
        double refinedLag = bestLag + Math.Clamp(shift, -0.5, 0.5);

        return (sampleRate / refinedLag, Math.Clamp(bestCorr, 0, 1));
    }
}
```

```csharp src/MusicPortal/Services/AudioPlaybackService.cs
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace MusicPortal.Services;

/// <summary>
/// Audio playback engine backed by Windows <see cref="MediaPlayer"/> with A/B looping and pitch-preserving speed control.
/// </summary>
public sealed class AudioPlaybackService : IDisposable
{
    private readonly MediaPlayer _player = new();
    private readonly Timer _loopTimer;
    private TimeSpan? _loopStart;
    private TimeSpan? _loopEnd;
    private bool _disposed;

    public AudioPlaybackService()
    {
        _player.PlaybackSession.PlaybackStateChanged += (_, _) =>
            PlaybackStateChanged?.Invoke(this, _player.PlaybackSession.PlaybackState);

        _loopTimer = new Timer(OnLoopTick, null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>
    /// Raised when playback position updates during active playback.
    /// </summary>
    public event EventHandler<TimeSpan>? PositionChanged;

    /// <summary>
    /// Raised when the underlying playback state changes.
    /// </summary>
    public event EventHandler<MediaPlaybackState>? PlaybackStateChanged;

    public TimeSpan Position => _player.PlaybackSession.Position;
    public TimeSpan Duration => _player.PlaybackSession.NaturalDuration;
    public bool IsPlaying => _player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing;

    /// <summary>
    /// Playback speed multiplier (0.25x to 2.0x) without pitch shift.
    /// </summary>
    public double PlaybackRate
    {
        get => _player.PlaybackSession.PlaybackRate;
        set => _player.PlaybackSession.PlaybackRate = Math.Clamp(value, 0.25, 2.0);
    }

    public TimeSpan? LoopStart => _loopStart;
    public TimeSpan? LoopEnd => _loopEnd;

    /// <summary>
    /// Loads a local audio file (MP3, WAV, FLAC, OGG) for playback.
    /// </summary>
    public async Task LoadFileAsync(string filePath)
    {
        var file = await StorageFile.GetFileFromPathAsync(filePath);
        _player.Source = MediaSource.CreateFromStorageFile(file);
        ClearAbLoop();
    }

    public void Play()
    {
        _player.Play();
        _loopTimer.Change(0, 33);
    }

    public void Pause()
    {
        _player.Pause();
        _loopTimer.Change(Timeout.Infinite, Timeout.Infinite);
    }

    public void Stop()
    {
        _player.Pause();
        _player.PlaybackSession.Position = TimeSpan.Zero;
        _loopTimer.Change(Timeout.Infinite, Timeout.Infinite);
        PositionChanged?.Invoke(this, TimeSpan.Zero);
    }

    public void Seek(TimeSpan position)
    {
        var clamped = TimeSpan.FromTicks(Math.Clamp(position.Ticks, 0, Math.Max(0, Duration.Ticks)));
        _player.PlaybackSession.Position = clamped;
        PositionChanged?.Invoke(this, clamped);
    }

    /// <summary>
    /// Sets an A/B loop region. Playback automatically seeks back to <paramref name="start"/> when reaching <paramref name="end"/>.
    /// </summary>
    public void SetAbLoop(TimeSpan start, TimeSpan end)
    {
        if (end <= start)
        {
            throw new ArgumentException("Loop end must be greater than loop start.");
        }

        _loopStart = start;
        _loopEnd = end;
    }

    public void ClearAbLoop()
    {
        _loopStart = null;
        _loopEnd = null;
    }

    private void OnLoopTick(object? state)
    {
        if (_disposed || !IsPlaying)
        {
            return;
        }

        var pos = _player.PlaybackSession.Position;
        if (_loopStart is { } a && _loopEnd is { } b && pos >= b)
        {
            _player.PlaybackSession.Position = a;
            pos = a;
        }

        PositionChanged?.Invoke(this, pos);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _loopTimer.Dispose();
        _player.Dispose();
    }
}
```

```csharp src/MusicPortal/Services/AudioCaptureService.cs
using System.Runtime.InteropServices;
using Windows.Devices.Enumeration;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Media.Render;

namespace MusicPortal.Services;

/// <summary>
/// Captures real-time microphone audio frames via <see cref="AudioGraph"/> and <see cref="AudioDeviceInputNode"/>.
/// </summary>
public sealed class AudioCaptureService : IDisposable
{
    private AudioGraph? _graph;
    private AudioDeviceInputNode? _inputNode;
    private AudioFrameOutputNode? _frameOutputNode;
    private bool _isCapturing;

    /// <summary>
    /// Raised on the audio quantum callback with mono float PCM samples and sample rate.
    /// </summary>
    public event EventHandler<(float[] Samples, int SampleRate)>? SamplesCaptured;

    public int SampleRate { get; private set; } = 48000;
    public bool IsCapturing => _isCapturing;

    /// <summary>
    /// Initialises and starts microphone capture for the given optional device ID.
    /// </summary>
    public async Task StartAsync(string? deviceId = null)
    {
        if (_isCapturing) return;

        var settings = new AudioGraphSettings(AudioRenderCategory.Media)
        {
            QuantumSizeSelectionMode = QuantumSizeSelectionMode.LowestLatency
        };

        var graphResult = await AudioGraph.CreateAsync(settings);
        if (graphResult.Status != AudioGraphCreationStatus.Success)
        {
            throw new InvalidOperationException($"Failed to create AudioGraph: {graphResult.Status}");
        }

        _graph = graphResult.Graph;
        SampleRate = (int)_graph.EncodingProperties.SampleRate;

        DeviceInformation? device = string.IsNullOrEmpty(deviceId)
            ? null
            : await DeviceInformation.CreateFromIdAsync(deviceId);

        var inputProps = AudioEncodingProperties.CreatePcm((uint)SampleRate, 1, 32);
        inputProps.Subtype = MediaEncodingSubtypes.Float;

        var inputResult = device is null
            ? await _graph.CreateDeviceInputNodeAsync(MediaCategory.Other, inputProps)
            : await _graph.CreateDeviceInputNodeAsync(MediaCategory.Other, inputProps, device);

        if (inputResult.Status != AudioDeviceNodeCreationStatus.Success)
        {
            throw new InvalidOperationException($"Failed to create microphone input node: {inputResult.Status}");
        }

        _inputNode = inputResult.DeviceInputNode;
        _frameOutputNode = _graph.CreateFrameOutputNode(inputProps);
        _inputNode.AddOutgoingConnection(_frameOutputNode);

        _graph.QuantumStarted += OnQuantumStarted;
        _graph.Start();
        _isCapturing = true;
    }

    public void Stop()
    {
        if (!_isCapturing) return;
        _isCapturing = false;
        if (_graph is not null)
        {
            _graph.QuantumStarted -= OnQuantumStarted;
            _graph.Stop();
        }
    }

    private unsafe void OnQuantumStarted(AudioGraph sender, object args)
    {
        if (_frameOutputNode is null) return;

        using var frame = _frameOutputNode.GetFrame();
        using var buffer = frame.LockBuffer(AudioBufferAccessMode.Read);
        using var reference = buffer.CreateReference();

        if (reference is not IMemoryBufferByteAccess byteAccess)
        {
            return;
        }

        byteAccess.GetBuffer(out byte* dataPtr, out uint capacity);
        int floatCount = (int)(capacity / sizeof(float));
        if (floatCount <= 0) return;

        var samples = new float[floatCount];
        Marshal.Copy((IntPtr)dataPtr, samples, 0, floatCount);
        SamplesCaptured?.Invoke(this, (samples, SampleRate));
    }

    public void Dispose()
    {
        Stop();
        _frameOutputNode?.Dispose();
        _inputNode?.Dispose();
        _graph?.Dispose();
    }

    [ComImport]
    [Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private unsafe interface IMemoryBufferByteAccess
    {
        void GetBuffer(out byte* buffer, out uint capacity);
    }
}
```

```csharp src/MusicPortal/Services/PitchDetectionService.cs
using MusicPortal.Helpers;
using MusicPortal.Models;

namespace MusicPortal.Services;

/// <summary>
/// Real-time autocorrelation pitch detector with sliding ring buffer and noise gate.
/// </summary>
public sealed class PitchDetectionService
{
    private readonly float[] _windowBuffer;
    private int _writeIndex;

    public PitchDetectionService(int windowSize = 2048)
    {
        _windowBuffer = new float[windowSize];
    }

    /// <summary>
    /// Minimum RMS amplitude required before attempting pitch detection.
    /// </summary>
    public double NoiseGateRms { get; set; } = 0.015;

    /// <summary>
    /// Reference frequency for A4 (default 440 Hz).
    /// </summary>
    public double ReferenceA4Hz { get; set; } = 440.0;

    /// <summary>
    /// Feeds new PCM samples into the analysis buffer and returns the latest <see cref="PitchResult"/>.
    /// </summary>
    public PitchResult ProcessSamples(ReadOnlySpan<float> samples, int sampleRate)
    {
        for (int i = 0; i < samples.Length; i++)
        {
            _windowBuffer[_writeIndex] = samples[i];
            _writeIndex = (_writeIndex + 1) % _windowBuffer.Length;
        }

        var ordered = new float[_windowBuffer.Length];
        int tail = _windowBuffer.Length - _writeIndex;
        Array.Copy(_windowBuffer, _writeIndex, ordered, 0, tail);
        Array.Copy(_windowBuffer, 0, ordered, tail, _writeIndex);

        double rms = AudioMath.ComputeRms(ordered);
        if (rms < NoiseGateRms)
        {
            return new PitchResult(0, 0, "--", 0, 0, rms, false);
        }

        var (freq, confidence) = AudioMath.DetectPitchAutocorrelation(ordered, sampleRate);
        if (freq <= 0 || confidence < 0.35)
        {
            return new PitchResult(0, 0, "--", 0, confidence, rms, false);
        }

        var (midi, cents) = MusicTheory.FrequencyToNearestMidi(freq, ReferenceA4Hz);
        var noteName = MusicTheory.MidiToNoteName(midi);
        return new PitchResult(freq, midi, noteName, cents, confidence, rms, true);
    }
}
```

```csharp src/MusicPortal/Services/GradingService.cs
using MusicPortal.Models;

namespace MusicPortal.Services;

/// <summary>
/// Compares real-time detected pitches against the active score notes and computes accuracy grades.
/// </summary>
public sealed class GradingService
{
    private int _perfectCount;
    private int _goodCount;
    private int _missedCount;

    public double PerfectCentsThreshold { get; set; } = 15.0;
    public double GoodCentsThreshold { get; set; } = 35.0;
    public double TimingToleranceMs { get; set; } = 180.0;

    public int PerfectCount => _perfectCount;
    public int GoodCount => _goodCount;
    public int MissedCount => _missedCount;

    public double AccuracyPercent
    {
        get
        {
            int total = _perfectCount + _goodCount + _missedCount;
            if (total == 0) return 0;
            return ((_perfectCount + (_goodCount * 0.75)) / total) * 100.0;
        }
    }

    public void Reset()
    {
        _perfectCount = 0;
        _goodCount = 0;
        _missedCount = 0;
    }

    /// <summary>
    /// Grades a detected pitch at the given playback beat position against the score.
    /// </summary>
    public GradeResult Grade(Score score, double currentBeat, PitchResult detected, double speedMultiplier = 1.0)
    {
        if (!detected.IsPitched)
        {
            return new GradeResult(NoteGrade.None, null, detected, 0);
        }

        var expected = score.Notes
            .Where(n => !n.IsRest && currentBeat >= n.StartBeat - 0.5 && currentBeat <= n.StartBeat + n.DurationBeats + 0.5)
            .OrderBy(n => Math.Abs(currentBeat - n.StartBeat))
            .FirstOrDefault();

        if (expected is null)
        {
            return new GradeResult(NoteGrade.None, null, detected, 0);
        }

        double beatDelta = currentBeat - expected.StartBeat;
        double timingErrorMs = score.BeatToSeconds(beatDelta, speedMultiplier) * 1000.0;

        if (detected.MidiNote != expected.MidiPitch)
        {
            _missedCount++;
            return new GradeResult(NoteGrade.WrongNote, expected, detected, timingErrorMs);
        }

        if (timingErrorMs < -TimingToleranceMs)
        {
            _goodCount++;
            return new GradeResult(NoteGrade.Early, expected, detected, timingErrorMs);
        }

        if (timingErrorMs > TimingToleranceMs)
        {
            _goodCount++;
            return new GradeResult(NoteGrade.Late, expected, detected, timingErrorMs);
        }

        if (Math.Abs(detected.CentsDeviation) <= PerfectCentsThreshold)
        {
            _perfectCount++;
            return new GradeResult(NoteGrade.Perfect, expected, detected, timingErrorMs);
        }

        if (Math.Abs(detected.CentsDeviation) <= GoodCentsThreshold)
        {
            _goodCount++;
            return new GradeResult(NoteGrade.Good, expected, detected, timingErrorMs);
        }

        _missedCount++;
        return new GradeResult(NoteGrade.WrongNote, expected, detected, timingErrorMs);
    }
}
```

```csharp src/MusicPortal/Services/MusicXmlParser.cs
using System.Xml.Linq;
using MusicPortal.Helpers;
using MusicPortal.Models;

namespace MusicPortal.Services;

/// <summary>
/// Parses uncompressed MusicXML (<c>.xml</c> / <c>.musicxml</c>) files into an internal <see cref="Score"/>.
/// </summary>
public sealed class MusicXmlParser
{
    /// <summary>
    /// Parses a MusicXML file from disk.
    /// </summary>
    public async Task<Score> ParseFileAsync(string filePath, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(filePath);
        return await ParseStreamAsync(stream, ct);
    }

    /// <summary>
    /// Parses a MusicXML stream into a <see cref="Score"/>.
    /// </summary>
    public async Task<Score> ParseStreamAsync(Stream stream, CancellationToken ct = default)
    {
        var doc = await XDocument.LoadAsync(stream, LoadOptions.None, ct);
        var root = doc.Root ?? throw new InvalidDataException("Empty MusicXML document.");

        var title = root.Element("work")?.Element("work-title")?.Value
            ?? root.Element("movement-title")?.Value
            ?? "Untitled Piece";

        var composer = root.Element("identification")?
            .Elements("creator")
            .FirstOrDefault(e => e.Attribute("type")?.Value == "composer")?.Value
            ?? string.Empty;

        var part = root.Element("part") ?? throw new InvalidDataException("MusicXML contains no <part>.");

        int divisions = 1;
        int fifths = 0;
        var timeSig = new TimeSignature(4, 4);
        var clef = ClefKind.Treble;
        double tempoBpm = 120.0;
        double currentBeat = 0;
        var notes = new List<Note>();

        int measureNumber = 0;
        foreach (var measure in part.Elements("measure"))
        {
            measureNumber++;
            var attr = measure.Element("attributes");
            if (attr is not null)
            {
                if (int.TryParse(attr.Element("divisions")?.Value, out var div) && div > 0)
                {
                    divisions = div;
                }

                if (int.TryParse(attr.Element("key")?.Element("fifths")?.Value, out var f))
                {
                    fifths = f;
                }

                var timeEl = attr.Element("time");
                if (timeEl is not null &&
                    int.TryParse(timeEl.Element("beats")?.Value, out var beats) &&
                    int.TryParse(timeEl.Element("beat-type")?.Value, out var beatType))
                {
                    timeSig = new TimeSignature(beats, beatType);
                }

                if (int.TryParse(attr.Element("staves")?.Value, out var staves) && staves >= 2)
                {
                    clef = ClefKind.GrandStaff;
                }
                else
                {
                    var sign = attr.Element("clef")?.Element("sign")?.Value;
                    if (sign == "F") clef = ClefKind.Bass;
                }
            }

            foreach (var direction in measure.Elements("direction"))
            {
                var soundTempo = direction.Element("sound")?.Attribute("tempo")?.Value;
                if (double.TryParse(soundTempo, out var bpm) && bpm > 0)
                {
                    tempoBpm = bpm;
                }
            }

            foreach (var noteEl in measure.Elements("note"))
            {
                bool isChord = noteEl.Element("chord") is not null;
                bool isRest = noteEl.Element("rest") is not null;
                int durUnits = int.TryParse(noteEl.Element("duration")?.Value, out var d) ? d : divisions;
                double durBeats = (double)durUnits / divisions;
                int staff = int.TryParse(noteEl.Element("staff")?.Value, out var st) ? st : 1;

                var typeStr = noteEl.Element("type")?.Value;
                var duration = MapDuration(typeStr, durBeats);

                string step = "C";
                int octave = 4;
                int alter = 0;
                int midi = 60;

                if (!isRest && noteEl.Element("pitch") is { } pitchEl)
                {
                    step = pitchEl.Element("step")?.Value ?? "C";
                    int.TryParse(pitchEl.Element("octave")?.Value, out octave);
                    int.TryParse(pitchEl.Element("alter")?.Value, out alter);
                    midi = MusicTheory.StepToMidi(step, alter, octave);
                }

                var notations = noteEl.Element("notations");
                bool tieStart = notations?.Elements("tied").Any(t => t.Attribute("type")?.Value == "start") ?? false;
                bool tieStop = notations?.Elements("tied").Any(t => t.Attribute("type")?.Value == "stop") ?? false;
                bool slurStart = notations?.Elements("slur").Any(s => s.Attribute("type")?.Value == "start") ?? false;
                bool slurStop = notations?.Elements("slur").Any(s => s.Attribute("type")?.Value == "stop") ?? false;
                var dynamicMark = notations?.Element("dynamics")?.Elements().FirstOrDefault()?.Name.LocalName;

                double startBeat = isChord ? Math.Max(0, currentBeat - durBeats) : currentBeat;
                notes.Add(new Note(
                    MidiPitch: midi,
                    Step: step,
                    Octave: octave,
                    Alter: alter,
                    Duration: duration,
                    StartBeat: startBeat,
                    DurationBeats: durBeats,
                    MeasureNumber: measureNumber,
                    StaffNumber: staff,
                    IsRest: isRest,
                    IsTiedStart: tieStart,
                    IsTiedStop: tieStop,
                    IsSlurStart: slurStart,
                    IsSlurStop: slurStop,
                    Dynamic: dynamicMark));

                if (!isChord)
                {
                    currentBeat += durBeats;
                }
            }
        }

        return new Score(title, composer, clef, fifths, timeSig, tempoBpm, notes);
    }

    private static NoteDuration MapDuration(string? typeStr, double beats) => typeStr?.ToLowerInvariant() switch
    {
        "whole" => NoteDuration.Whole,
        "half" => NoteDuration.Half,
        "quarter" => NoteDuration.Quarter,
        "eighth" => NoteDuration.Eighth,
        "16th" => NoteDuration.Sixteenth,
        "32nd" => NoteDuration.ThirtySecond,
        _ => beats >= 3.5 ? NoteDuration.Whole
            : beats >= 1.75 ? NoteDuration.Half
            : beats >= 0.75 ? NoteDuration.Quarter
            : beats >= 0.375 ? NoteDuration.Eighth
            : NoteDuration.Sixteenth
    };
}
```

```csharp src/MusicPortal/Services/SheetMusicRenderer.cs
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI;
using MusicPortal.Models;
using Windows.UI;

namespace MusicPortal.Services;

/// <summary>
/// Renders a <see cref="Score"/> onto a Win2D <see cref="CanvasDrawingSession"/> with playback highlighting and auto-scroll.
/// </summary>
public sealed class SheetMusicRenderer
{
    private const float StaffLineSpacing = 12f;
    private const float PixelsPerBeat = 64f;
    private const float LeftMargin = 88f;

    /// <summary>
    /// Draws the score, staff lines, clef, key/time signatures, notes, rests, and active playhead highlight.
    /// </summary>
    public void Render(
        CanvasDrawingSession ds,
        Score score,
        float width,
        float height,
        double currentBeat,
        NoteGrade lastGrade,
        Color foreground,
        Color accent)
    {
        float scrollX = Math.Max(0, (float)(currentBeat * PixelsPerBeat) - (width * 0.3f));
        float trebleTopY = score.Clef == ClefKind.GrandStaff ? 60f : (height * 0.5f) - (StaffLineSpacing * 2f);
        float bassTopY = trebleTopY + 110f;

        // Draw staff lines
        DrawStaffLines(ds, trebleTopY, width, foreground);
        if (score.Clef == ClefKind.GrandStaff)
        {
            DrawStaffLines(ds, bassTopY, width, foreground);
            ds.DrawLine(20f, trebleTopY, 20f, bassTopY + (StaffLineSpacing * 4f), foreground, 2.5f);
        }

        // Draw clef & time signature
        using var headerFormat = new CanvasTextFormat { FontSize = 22f, FontFamily = "Segoe UI Variable" };
        ds.DrawText(score.Clef == ClefKind.Bass ? "𝄢" : "𝄞", 28f, trebleTopY - 8f, foreground, headerFormat);
        ds.DrawText($"{score.TimeSignature.Beats}\n{score.TimeSignature.BeatType}", 56f, trebleTopY - 2f, foreground, headerFormat);

        // Draw notes
        foreach (var note in score.Notes)
        {
            float x = LeftMargin + (float)(note.StartBeat * PixelsPerBeat) - scrollX;
            if (x < LeftMargin - 20f || x > width + 40f)
            {
                continue;
            }

            bool isActive = currentBeat >= note.StartBeat && currentBeat < note.StartBeat + note.DurationBeats;
            var noteColor = isActive
                ? (lastGrade == NoteGrade.WrongNote ? Colors.IndianRed : accent)
                : foreground;

            float staffTop = (score.Clef == ClefKind.GrandStaff && note.StaffNumber == 2) ? bassTopY : trebleTopY;
            if (note.IsRest)
            {
                ds.DrawText("𝄽", x - 4f, staffTop + 4f, noteColor, headerFormat);
                continue;
            }

            float y = MidiToStaffY(note.MidiPitch, staffTop, note.StaffNumber == 2 || score.Clef == ClefKind.Bass);
            bool filled = note.Duration >= NoteDuration.Quarter;

            if (filled)
            {
                ds.FillEllipse(x, y, 6.5f, 4.8f, noteColor);
            }
            else
            {
                ds.DrawEllipse(x, y, 6.5f, 4.8f, noteColor, 1.8f);
            }

            // Stem for half notes and shorter
            if (note.Duration >= NoteDuration.Half)
            {
                float stemX = x + 6f;
                ds.DrawLine(stemX, y, stemX, y - 34f, noteColor, 1.6f);
            }

            // Dynamic marking
            if (!string.IsNullOrEmpty(note.Dynamic))
            {
                using var dynFormat = new CanvasTextFormat { FontSize = 13f, FontStyle = Windows.UI.Text.FontStyle.Italic };
                ds.DrawText(note.Dynamic, x - 6f, staffTop + (StaffLineSpacing * 5.2f), foreground, dynFormat);
            }
        }

        // Playhead line
        float playheadX = LeftMargin + (float)(currentBeat * PixelsPerBeat) - scrollX;
        if (playheadX >= LeftMargin && playheadX <= width)
        {
            ds.DrawLine(playheadX, trebleTopY - 16f, playheadX, (score.Clef == ClefKind.GrandStaff ? bassTopY : trebleTopY) + (StaffLineSpacing * 4f) + 16f, accent, 2f);
        }
    }

    private static void DrawStaffLines(CanvasDrawingSession ds, float topY, float width, Color color)
    {
        for (int i = 0; i < 5; i++)
        {
            float y = topY + (i * StaffLineSpacing);
            ds.DrawLine(20f, y, width - 20f, y, color, 1f);
        }
    }

    private static float MidiToStaffY(int midiPitch, float staffTopY, bool isBass)
    {
        // Reference: Treble top line F5 (MIDI 77), Bass top line A3 (MIDI 57)
        int topLineMidi = isBass ? 57 : 77;
        float semitoneSteps = (topLineMidi - midiPitch) * 0.58f;
        return staffTopY + (semitoneSteps * (StaffLineSpacing * 0.5f));
    }
}
```

```csharp src/MusicPortal/Services/MetronomeService.cs
using System.Runtime.InteropServices;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.MediaProperties;
using Windows.Media.Render;

namespace MusicPortal.Services;

/// <summary>
/// Synthesized audio + visual metronome powered by <see cref="AudioGraph"/> and <see cref="AudioFrameInputNode"/>.
/// </summary>
public sealed class MetronomeService : IDisposable
{
    private AudioGraph? _graph;
    private AudioFrameInputNode? _frameInputNode;
    private AudioDeviceOutputNode? _outputNode;
    private Timer? _timer;
    private int _currentStep;
    private bool _isRunning;

    public event EventHandler<(int Beat, bool IsAccent)>? BeatTicked;

    public int Bpm { get; set; } = 120;
    public int BeatsPerMeasure { get; set; } = 4;
    public int Subdivisions { get; set; } = 1; // 1 = quarter, 2 = eighth, 3 = triplet
    public bool IsRunning => _isRunning;

    public async Task StartAsync()
    {
        if (_isRunning) return;

        var settings = new AudioGraphSettings(AudioRenderCategory.Media);
        var result = await AudioGraph.CreateAsync(settings);
        if (result.Status != AudioGraphCreationStatus.Success)
        {
            throw new InvalidOperationException($"AudioGraph init failed: {result.Status}");
        }

        _graph = result.Graph;
        var outResult = await _graph.CreateDeviceOutputNodeAsync();
        if (outResult.Status != AudioDeviceNodeCreationStatus.Success)
        {
            throw new InvalidOperationException($"Audio output init failed: {outResult.Status}");
        }

        _outputNode = outResult.DeviceOutputNode;
        var props = AudioEncodingProperties.CreatePcm(_graph.EncodingProperties.SampleRate, 1, 32);
        props.Subtype = MediaEncodingSubtypes.Float;

        _frameInputNode = _graph.CreateFrameInputNode(props);
        _frameInputNode.AddOutgoingConnection(_outputNode);
        _graph.Start();

        _currentStep = 0;
        _isRunning = true;

        int intervalMs = Math.Max(40, (int)Math.Round(60000.0 / (Math.Clamp(Bpm, 20, 300) * Math.Max(1, Subdivisions))));
        _timer = new Timer(OnTick, null, 0, intervalMs);
    }

    public void Stop()
    {
        _isRunning = false;
        _timer?.Dispose();
        _timer = null;
        _graph?.Stop();
    }

    private void OnTick(object? state)
    {
        if (!_isRunning || _frameInputNode is null || _graph is null) return;

        int totalSteps = BeatsPerMeasure * Math.Max(1, Subdivisions);
        bool isAccent = _currentStep == 0;
        bool isMainBeat = _currentStep % Math.Max(1, Subdivisions) == 0;
        int beatNumber = (_currentStep / Math.Max(1, Subdivisions)) + 1;

        double freq = isAccent ? 1200.0 : (isMainBeat ? 880.0 : 660.0);
        EnqueueClickFrame((int)_graph.EncodingProperties.SampleRate, freq, isAccent ? 0.65f : 0.4f);

        BeatTicked?.Invoke(this, (beatNumber, isAccent));
        _currentStep = (_currentStep + 1) % totalSteps;
    }

    private unsafe void EnqueueClickFrame(int sampleRate, double frequencyHz, float amplitude)
    {
        if (_frameInputNode is null) return;

        int sampleCount = sampleRate / 40; // 25 ms click
        var frame = new AudioFrame((uint)(sampleCount * sizeof(float)));
        using (var buffer = frame.LockBuffer(AudioBufferAccessMode.Write))
        using (var reference = buffer.CreateReference())
        {
            if (reference is IMemoryBufferByteAccess access)
            {
                access.GetBuffer(out byte* ptr, out _);
                float* samples = (float*)ptr;
                for (int i = 0; i < sampleCount; i++)
                {
                    double env = 1.0 - ((double)i / sampleCount);
                    samples[i] = (float)(Math.Sin(2.0 * Math.PI * frequencyHz * i / sampleRate) * amplitude * env);
                }
            }
        }

        _frameInputNode.AddFrame(frame);
    }

    public void Dispose()
    {
        Stop();
        _frameInputNode?.Dispose();
        _outputNode?.Dispose();
        _graph?.Dispose();
    }

    [ComImport]
    [Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private unsafe interface IMemoryBufferByteAccess
    {
        void GetBuffer(out byte* buffer, out uint capacity);
    }
}
```

```csharp src/MusicPortal/Services/PracticeDataService.cs
using Microsoft.Data.Sqlite;
using MusicPortal.Models;

namespace MusicPortal.Services;

/// <summary>
/// Local SQLite persistence for pieces, practice sessions, streaks, and CSV export.
/// </summary>
public sealed class PracticeDataService
{
    private readonly string _connectionString;

    public PracticeDataService(string? dbPath = null)
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MusicPortal");
        Directory.CreateDirectory(folder);
        var path = dbPath ?? Path.Combine(folder, "musicportal.db");
        _connectionString = $"Data Source={path}";
    }

    public async Task InitializeAsync(string schemaSqlPath)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        var sql = await File.ReadAllTextAsync(schemaSqlPath);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task UpsertPieceAsync(Piece piece)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Pieces (Id, Title, Composer, InstrumentId, Difficulty, MusicXmlPath, AudioPath, TempoBpm, BestScore, CreatedUtc)
            VALUES ($id, $title, $composer, $inst, $diff, $xml, $audio, $bpm, $best, $created)
            ON CONFLICT(Id) DO UPDATE SET
                Title = excluded.Title,
                BestScore = MAX(Pieces.BestScore, excluded.BestScore);
            """;
        cmd.Parameters.AddWithValue("$id", piece.Id);
        cmd.Parameters.AddWithValue("$title", piece.Title);
        cmd.Parameters.AddWithValue("$composer", piece.Composer);
        cmd.Parameters.AddWithValue("$inst", piece.InstrumentId);
        cmd.Parameters.AddWithValue("$diff", piece.Difficulty);
        cmd.Parameters.AddWithValue("$xml", (object?)piece.MusicXmlPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$audio", (object?)piece.AudioPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$bpm", piece.TempoBpm);
        cmd.Parameters.AddWithValue("$best", piece.BestScore);
        cmd.Parameters.AddWithValue("$created", piece.CreatedUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task RecordSessionAsync(PracticeSession session)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO PracticeSessions (Id, PieceId, InstrumentId, StartedUtc, DurationSeconds, AccuracyPercent, PerfectNotes, GoodNotes, MissedNotes, TempoScale)
            VALUES ($id, $pieceId, $inst, $started, $dur, $acc, $perf, $good, $miss, $scale);
            UPDATE Pieces SET BestScore = MAX(BestScore, $acc) WHERE Id = $pieceId;
            """;
        cmd.Parameters.AddWithValue("$id", session.Id);
        cmd.Parameters.AddWithValue("$pieceId", session.PieceId);
        cmd.Parameters.AddWithValue("$inst", session.InstrumentId);
        cmd.Parameters.AddWithValue("$started", session.StartedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$dur", session.DurationSeconds);
        cmd.Parameters.AddWithValue("$acc", session.AccuracyPercent);
        cmd.Parameters.AddWithValue("$perf", session.PerfectNotes);
        cmd.Parameters.AddWithValue("$good", session.GoodNotes);
        cmd.Parameters.AddWithValue("$miss", session.MissedNotes);
        cmd.Parameters.AddWithValue("$scale", session.TempoScale);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<IReadOnlyList<Piece>> GetPiecesAsync()
    {
        var list = new List<Piece>();
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, Title, Composer, InstrumentId, Difficulty, MusicXmlPath, AudioPath, TempoBpm, BestScore, CreatedUtc FROM Pieces ORDER BY CreatedUtc DESC;";
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Piece(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt32(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.GetDouble(7),
                reader.GetDouble(8),
                DateTimeOffset.Parse(reader.GetString(9))));
        }

        return list;
    }

    public async Task<int> GetCurrentStreakDaysAsync()
    {
        var dates = new HashSet<DateOnly>();
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT StartedUtc FROM PracticeSessions;";
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            dates.Add(DateOnly.FromDateTime(DateTimeOffset.Parse(reader.GetString(0)).LocalDateTime));
        }

        int streak = 0;
        var day = DateOnly.FromDateTime(DateTime.Now);
        while (dates.Contains(day))
        {
            streak++;
            day = day.AddDays(-1);
        }

        return streak;
    }

    public async Task ExportHistoryCsvAsync(string destinationPath)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT StartedUtc, InstrumentId, PieceId, DurationSeconds, AccuracyPercent FROM PracticeSessions ORDER BY StartedUtc DESC;";
        await using var writer = new StreamWriter(destinationPath);
        await writer.WriteLineAsync("StartedUtc,InstrumentId,PieceId,DurationSeconds,AccuracyPercent");
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            await writer.WriteLineAsync($"{reader.GetString(0)},{reader.GetString(1)},{reader.GetString(2)},{reader.GetInt32(3)},{reader.GetDouble(4):F1}");
        }
    }
}
```

```csharp src/MusicPortal/Services/WaveformAnalyzer.cs
namespace MusicPortal.Services;

/// <summary>
/// Generates downsampled peak amplitude envelopes for Win2D waveform rendering.
/// </summary>
public sealed class WaveformAnalyzer
{
    /// <summary>
    /// Computes normalised peak amplitudes (0.0 to 1.0) across <paramref name="bucketCount"/> buckets from PCM samples.
    /// </summary>
    public float[] ComputePeaks(ReadOnlySpan<float> samples, int bucketCount = 1024)
    {
        if (samples.IsEmpty || bucketCount <= 0)
        {
            return [];
        }

        var peaks = new float[bucketCount];
        double samplesPerBucket = (double)samples.Length / bucketCount;

        for (int b = 0; b < bucketCount; b++)
        {
            int start = (int)(b * samplesPerBucket);
            int end = Math.Min(samples.Length, (int)((b + 1) * samplesPerBucket));
            float maxAmp = 0;
            for (int i = start; i < end; i++)
            {
                float abs = Math.Abs(samples[i]);
                if (abs > maxAmp) maxAmp = abs;
            }

            peaks[b] = Math.Clamp(maxAmp, 0f, 1f);
        }

        return peaks;
    }
}
```

```csharp src/MusicPortal/ViewModels/HomeViewModel.cs
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicPortal.Models;
using MusicPortal.Services;

namespace MusicPortal.ViewModels;

/// <summary>
/// ViewModel for the Home dashboard showing streak, recent pieces, and instrument quick start.
/// </summary>
public sealed partial class HomeViewModel(PracticeDataService dataService) : ObservableObject
{
    [ObservableProperty] private int _streakDays;
    [ObservableProperty] private Instrument _selectedInstrument = Instrument.Defaults[0];

    public IReadOnlyList<Instrument> Instruments { get; } = Instrument.Defaults;
    public ObservableCollection<Piece> RecentPieces { get; } = [];

    [RelayCommand]
    public async Task LoadAsync()
    {
        StreakDays = await dataService.GetCurrentStreakDaysAsync();
        RecentPieces.Clear();
        foreach (var piece in (await dataService.GetPiecesAsync()).Take(6))
        {
            RecentPieces.Add(piece);
        }
    }
}
```

```csharp src/MusicPortal/ViewModels/PracticeViewModel.cs
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicPortal.Models;
using MusicPortal.Services;

namespace MusicPortal.ViewModels;

/// <summary>
/// Main practice view model coordinating playback, microphone pitch detection, grading, and metronome.
/// </summary>
public sealed partial class PracticeViewModel : ObservableObject
{
    private readonly AudioPlaybackService _playback;
    private readonly AudioCaptureService _capture;
    private readonly PitchDetectionService _pitchDetector;
    private readonly GradingService _grading;
    private readonly MetronomeService _metronome;

    [ObservableProperty] private Score? _activeScore;
    [ObservableProperty] private double _currentBeat;
    [ObservableProperty] private double _playbackSpeed = 1.0;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _isListening;
    [ObservableProperty] private string _detectedNoteName = "--";
    [ObservableProperty] private double _centsDeviation;
    [ObservableProperty] private NoteGrade _lastGrade = NoteGrade.None;
    [ObservableProperty] private double _accuracyPercent;

    public PracticeViewModel(
        AudioPlaybackService playback,
        AudioCaptureService capture,
        PitchDetectionService pitchDetector,
        GradingService grading,
        MetronomeService metronome)
    {
        _playback = playback;
        _capture = capture;
        _pitchDetector = pitchDetector;
        _grading = grading;
        _metronome = metronome;

        _playback.PositionChanged += (_, pos) =>
        {
            if (ActiveScore is not null)
            {
                CurrentBeat = ActiveScore.SecondsToBeat(pos.TotalSeconds, PlaybackSpeed);
            }
        };

        _capture.SamplesCaptured += (_, args) =>
        {
            var pitch = _pitchDetector.ProcessSamples(args.Samples, args.SampleRate);
            DetectedNoteName = pitch.NoteName;
            CentsDeviation = pitch.CentsDeviation;

            if (ActiveScore is not null && pitch.IsPitched)
            {
                var grade = _grading.Grade(ActiveScore, CurrentBeat, pitch, PlaybackSpeed);
                LastGrade = grade.Grade;
                AccuracyPercent = _grading.AccuracyPercent;
            }
        };
    }

    partial void OnPlaybackSpeedChanged(double value) => _playback.PlaybackRate = value;

    [RelayCommand]
    public void TogglePlayback()
    {
        if (IsPlaying)
        {
            _playback.Pause();
            IsPlaying = false;
        }
        else
        {
            _playback.Play();
            IsPlaying = true;
        }
    }

    [RelayCommand]
    public async Task ToggleMicrophoneAsync()
    {
        if (IsListening)
        {
            _capture.Stop();
            IsListening = false;
        }
        else
        {
            await _capture.StartAsync();
            IsListening = true;
        }
    }
}
```

```csharp src/MusicPortal/ViewModels/LibraryViewModel.cs
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicPortal.Models;
using MusicPortal.Services;

namespace MusicPortal.ViewModels;

/// <summary>
/// ViewModel for browsing and importing MusicXML pieces.
/// </summary>
public sealed partial class LibraryViewModel(PracticeDataService dataService, MusicXmlParser parser) : ObservableObject
{
    public ObservableCollection<Piece> Pieces { get; } = [];

    [RelayCommand]
    public async Task LoadAsync()
    {
        Pieces.Clear();
        foreach (var p in await dataService.GetPiecesAsync())
        {
            Pieces.Add(p);
        }
    }

    public async Task ImportMusicXmlAsync(string filePath, string instrumentId)
    {
        var score = await parser.ParseFileAsync(filePath);
        var piece = new Piece(
            Guid.NewGuid().ToString("N"),
            score.Title,
            score.Composer,
            instrumentId,
            1,
            filePath,
            null,
            score.TempoBpm,
            0,
            DateTimeOffset.UtcNow);

        await dataService.UpsertPieceAsync(piece);
        Pieces.Insert(0, piece);
    }
}
```

```csharp src/MusicPortal/ViewModels/ProgressViewModel.cs
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicPortal.Services;

namespace MusicPortal.ViewModels;

/// <summary>
/// ViewModel for practice statistics, streaks, and CSV export.
/// </summary>
public sealed partial class ProgressViewModel(PracticeDataService dataService) : ObservableObject
{
    [ObservableProperty] private int _streakDays;
    [ObservableProperty] private int _totalPieces;

    [RelayCommand]
    public async Task LoadAsync()
    {
        StreakDays = await dataService.GetCurrentStreakDaysAsync();
        TotalPieces = (await dataService.GetPiecesAsync()).Count;
    }

    public Task ExportCsvAsync(string path) => dataService.ExportHistoryCsvAsync(path);
}
```

```xml src/MusicPortal/Controls/WaveformControl.xaml
<UserControl
    x:Class="MusicPortal.Controls.WaveformControl"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:canvas="using:Microsoft.Graphics.Canvas.UI.Xaml">
    <canvas:CanvasControl
        x:Name="WaveformCanvas"
        Height="96"
        Draw="WaveformCanvas_Draw"
        PointerPressed="WaveformCanvas_PointerPressed" />
</UserControl>
```

```csharp src/MusicPortal/Controls/WaveformControl.xaml.cs
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.UI;

namespace MusicPortal.Controls;

/// <summary>
/// Win2D waveform display with playhead, A/B loop highlight, zoom, and click-to-seek.
/// </summary>
public sealed partial class WaveformControl : UserControl
{
    public float[] Peaks { get; set; } = [];
    public double Progress { get; set; }
    public double? LoopStartRatio { get; set; }
    public double? LoopEndRatio { get; set; }
    public double ZoomFactor { get; set; } = 1.0;

    public event EventHandler<double>? SeekRequested;

    public WaveformControl() => InitializeComponent();

    public void Redraw() => WaveformCanvas.Invalidate();

    private void WaveformCanvas_Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        float w = (float)sender.ActualWidth;
        float h = (float)sender.ActualHeight;
        float midY = h * 0.5f;

        if (LoopStartRatio is { } a && LoopEndRatio is { } b)
        {
            float lx = (float)(a * w);
            float lw = (float)((b - a) * w);
            ds.FillRectangle(new Rect(lx, 0, Math.Max(0, lw), h), Color.FromArgb(40, 0, 120, 212));
        }

        if (Peaks.Length > 0)
        {
            float barW = Math.Max(1.5f, (w * (float)ZoomFactor) / Peaks.Length);
            for (int i = 0; i < Peaks.Length; i++)
            {
                float x = i * barW;
                if (x > w) break;
                float amp = Peaks[i] * (midY - 6f);
                bool played = (x / w) <= Progress;
                var color = played ? Color.FromArgb(255, 0, 120, 212) : Color.FromArgb(140, 140, 140, 140);
                ds.DrawLine(x, midY - amp, x, midY + amp, color, Math.Max(1f, barW - 1f));
            }
        }

        float playX = (float)(Progress * w);
        ds.DrawLine(playX, 0, playX, h, Colors.OrangeRed, 2f);
    }

    private void WaveformCanvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(WaveformCanvas).Position;
        if (WaveformCanvas.ActualWidth > 0)
        {
            SeekRequested?.Invoke(this, Math.Clamp(pt.X / WaveformCanvas.ActualWidth, 0, 1));
        }
    }
}
```

```xml src/MusicPortal/Controls/SheetMusicControl.xaml
<UserControl
    x:Class="MusicPortal.Controls.SheetMusicControl"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:canvas="using:Microsoft.Graphics.Canvas.UI.Xaml">
    <canvas:CanvasControl
        x:Name="ScoreCanvas"
        MinHeight="240"
        Draw="ScoreCanvas_Draw" />
</UserControl>
```

```csharp src/MusicPortal/Controls/SheetMusicControl.xaml.cs
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml.Controls;
using MusicPortal.Models;
using MusicPortal.Services;
using Windows.UI;

namespace MusicPortal.Controls;

/// <summary>
/// Win2D sheet music viewer control backed by <see cref="SheetMusicRenderer"/>.
/// </summary>
public sealed partial class SheetMusicControl : UserControl
{
    private readonly SheetMusicRenderer _renderer = new();

    public Score? Score { get; set; }
    public double CurrentBeat { get; set; }
    public NoteGrade LastGrade { get; set; } = NoteGrade.None;

    public SheetMusicControl() => InitializeComponent();

    public void Redraw() => ScoreCanvas.Invalidate();

    private void ScoreCanvas_Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (Score is null) return;
        _renderer.Render(
            args.DrawingSession,
            Score,
            (float)sender.ActualWidth,
            (float)sender.ActualHeight,
            CurrentBeat,
            LastGrade,
            Colors.White,
            Color.FromArgb(255, 0, 153, 188));
    }
}
```

```xml src/MusicPortal/Controls/TunerGaugeControl.xaml
<UserControl
    x:Class="MusicPortal.Controls.TunerGaugeControl"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Border Background="{ThemeResource CardBackgroundFillColorDefaultBrush}" CornerRadius="8" Padding="16">
        <StackPanel Spacing="6" HorizontalAlignment="Center">
            <TextBlock x:Name="NoteText" Text="--" FontSize="36" FontWeight="SemiBold" HorizontalAlignment="Center" />
            <ProgressBar x:Name="CentsBar" Minimum="-50" Maximum="50" Value="0" Width="180" />
            <TextBlock x:Name="CentsText" Text="0 cents" Style="{StaticResource CaptionTextBlockStyle}" HorizontalAlignment="Center" />
        </StackPanel>
    </Border>
</UserControl>
```

```csharp src/MusicPortal/Controls/TunerGaugeControl.xaml.cs
using Microsoft.UI.Xaml.Controls;

namespace MusicPortal.Controls;

/// <summary>
/// Displays the detected note name and cents deviation gauge.
/// </summary>
public sealed partial class TunerGaugeControl : UserControl
{
    public TunerGaugeControl() => InitializeComponent();

    public void Update(string noteName, double cents)
    {
        NoteText.Text = noteName;
        CentsBar.Value = Math.Clamp(cents, -50, 50);
        CentsText.Text = $"{cents:+0.0;-0.0;0.0} cents";
    }
}
```

```xml src/MusicPortal/Controls/MetronomeControl.xaml
<UserControl
    x:Class="MusicPortal.Controls.MetronomeControl"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <StackPanel Orientation="Horizontal" Spacing="12" VerticalAlignment="Center">
        <Ellipse x:Name="BeatIndicator" Width="14" Height="14" Fill="{ThemeResource SystemFillColorNeutralBrush}" />
        <NumberBox x:Name="BpmBox" Minimum="20" Maximum="300" Value="120" SpinButtonPlacementMode="Inline" Width="120" />
        <ToggleButton x:Name="ToggleBtn" Content="Metronome" Click="ToggleBtn_Click" />
    </StackPanel>
</UserControl>
```

```csharp src/MusicPortal/Controls/MetronomeControl.xaml.cs
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MusicPortal.Services;

namespace MusicPortal.Controls;

/// <summary>
/// Visual + audio metronome bar control.
/// </summary>
public sealed partial class MetronomeControl : UserControl
{
    private readonly MetronomeService _metronome = new();

    public MetronomeControl()
    {
        InitializeComponent();
        _metronome.BeatTicked += (_, args) =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                BeatIndicator.Fill = new SolidColorBrush(args.IsAccent ? Colors.Orange : Colors.MediumSeaGreen);
            });
        };
    }

    private async void ToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ToggleBtn.IsChecked == true)
        {
            _metronome.Bpm = (int)BpmBox.Value;
            await _metronome.StartAsync();
        }
        else
        {
            _metronome.Stop();
        }
    }
}
```

```xml src/MusicPortal/Controls/PracticeStatsCard.xaml
<UserControl
    x:Class="MusicPortal.Controls.PracticeStatsCard"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Border Background="{ThemeResource CardBackgroundFillColorDefaultBrush}" CornerRadius="8" Padding="16">
        <StackPanel Spacing="4">
            <TextBlock x:Name="LabelText" Style="{StaticResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
            <TextBlock x:Name="ValueText" Style="{StaticResource TitleTextBlockStyle}" />
        </StackPanel>
    </Border>
</UserControl>
```

```csharp src/MusicPortal/Controls/PracticeStatsCard.xaml.cs
using Microsoft.UI.Xaml.Controls;

namespace MusicPortal.Controls;

/// <summary>
/// Dashboard stat card displaying a metric label and large value.
/// </summary>
public sealed partial class PracticeStatsCard : UserControl
{
    public PracticeStatsCard() => InitializeComponent();

    public string Label { get => LabelText.Text; set => LabelText.Text = value; }
    public string Value { get => ValueText.Text; set => ValueText.Text = value; }
}
```

```xml src/MusicPortal/Pages/HomePage.xaml
<Page
    x:Class="MusicPortal.Pages.HomePage"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:controls="using:MusicPortal.Controls">
    <StackPanel Padding="32" Spacing="20">
        <TextBlock Text="Music Portal" Style="{StaticResource TitleLargeTextBlockStyle}" />
        <controls:PracticeStatsCard x:Name="StreakCard" Label="Current Streak" Value="0 days" />
    </StackPanel>
</Page>
```

```csharp src/MusicPortal/Pages/HomePage.xaml.cs
using Microsoft.UI.Xaml.Controls;

namespace MusicPortal.Pages;

public sealed partial class HomePage : Page
{
    public HomePage() => InitializeComponent();
}
```

```xml src/MusicPortal/Pages/PracticePage.xaml
<Page
    x:Class="MusicPortal.Pages.PracticePage"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:controls="using:MusicPortal.Controls">
    <Grid Padding="24" RowSpacing="16">
        <Grid.RowDefinitions>
            <RowDefinition Height="*" />
            <RowDefinition Height="Auto" />
            <RowDefinition Height="Auto" />
        </Grid.RowDefinitions>
        <controls:SheetMusicControl x:Name="SheetViewer" Grid.Row="0" />
        <controls:WaveformControl x:Name="WaveformViewer" Grid.Row="1" />
        <StackPanel Grid.Row="2" Orientation="Horizontal" Spacing="24">
            <controls:TunerGaugeControl x:Name="Tuner" />
            <controls:MetronomeControl x:Name="Metronome" />
        </StackPanel>
    </Grid>
</Page>
```

```csharp src/MusicPortal/Pages/PracticePage.xaml.cs
using Microsoft.UI.Xaml.Controls;

namespace MusicPortal.Pages;

public sealed partial class PracticePage : Page
{
    public PracticePage() => InitializeComponent();
}
```

```xml src/MusicPortal/Pages/LibraryPage.xaml
<Page
    x:Class="MusicPortal.Pages.LibraryPage"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <StackPanel Padding="32" Spacing="16">
        <TextBlock Text="Library" Style="{StaticResource TitleTextBlockStyle}" />
        <Button Content="Import MusicXML" />
    </StackPanel>
</Page>
```

```csharp src/MusicPortal/Pages/LibraryPage.xaml.cs
using Microsoft.UI.Xaml.Controls;

namespace MusicPortal.Pages;

public sealed partial class LibraryPage : Page
{
    public LibraryPage() => InitializeComponent();
}
```

```xml src/MusicPortal/Pages/ProgressPage.xaml
<Page
    x:Class="MusicPortal.Pages.ProgressPage"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <StackPanel Padding="32" Spacing="16">
        <TextBlock Text="Practice Progress" Style="{StaticResource TitleTextBlockStyle}" />
        <Button Content="Export History (CSV)" />
    </StackPanel>
</Page>
```

```csharp src/MusicPortal/Pages/ProgressPage.xaml.cs
using Microsoft.UI.Xaml.Controls;

namespace MusicPortal.Pages;

public sealed partial class ProgressPage : Page
{
    public ProgressPage() => InitializeComponent();
}
```

```xml src/MusicPortal/Pages/SettingsPage.xaml
<Page
    x:Class="MusicPortal.Pages.SettingsPage"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <ScrollViewer Padding="32">
        <StackPanel Spacing="16" MaxWidth="720" HorizontalAlignment="Left">
            <TextBlock Text="Settings" Style="{StaticResource TitleTextBlockStyle}" />
            <ComboBox Header="Audio Input Device" Width="320" />
            <ComboBox Header="Audio Output Device" Width="320" />
            <Slider Header="Microphone Sensitivity" Minimum="0.005" Maximum="0.1" StepFrequency="0.005" Value="0.015" Width="320" />
            <ComboBox Header="Theme" SelectedIndex="0" Width="220">
                <ComboBoxItem Content="Follow System" />
                <ComboBoxItem Content="Light" />
                <ComboBoxItem Content="Dark" />
            </ComboBox>
            <ToggleSwitch Header="Daily Practice Reminder Notifications" />
        </StackPanel>
    </ScrollViewer>
</Page>
```

```csharp src/MusicPortal/Pages/SettingsPage.xaml.cs
using Microsoft.UI.Xaml.Controls;

namespace MusicPortal.Pages;

public sealed partial class SettingsPage : Page
{
    public SettingsPage() => InitializeComponent();
}
```

```xml src/MusicPortal/App.xaml
<Application
    x:Class="MusicPortal.App"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Application.Resources>
        <ResourceDictionary>
            <ResourceDictionary.MergedDictionaries>
                <XamlControlsResources xmlns="using:Microsoft.UI.Xaml.Controls" />
            </ResourceDictionary.MergedDictionaries>
        </ResourceDictionary>
    </Application.Resources>
</Application>
```

```csharp src/MusicPortal/App.xaml.cs
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using MusicPortal.Pages;

namespace MusicPortal;

public sealed partial class App : Application
{
    private Window? _window;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new Window
        {
            Title = "Music Portal",
            SystemBackdrop = new MicaBackdrop(),
            Content = new HomePage()
        };
        _window.Activate();
    }
}
```

```
=== GEMINI MUSIC PORTAL COMPLETE ===
Files output:
  - src/MusicPortal/MusicPortal.csproj
  - src/MusicPortal/Schema/create-tables.sql
  - src/MusicPortal/Models/Instrument.cs
  - src/MusicPortal/Models/Note.cs
  - src/MusicPortal/Models/Score.cs
  - src/MusicPortal/Models/Piece.cs
  - src/MusicPortal/Models/PracticeSession.cs
  - src/MusicPortal/Models/PitchResult.cs
  - src/MusicPortal/Helpers/MusicTheory.cs
  - src/MusicPortal/Helpers/AudioMath.cs
  - src/MusicPortal/Services/AudioPlaybackService.cs
  - src/MusicPortal/Services/AudioCaptureService.cs
  - src/MusicPortal/Services/PitchDetectionService.cs
  - src/MusicPortal/Services/GradingService.cs
  - src/MusicPortal/Services/MusicXmlParser.cs
  - src/MusicPortal/Services/SheetMusicRenderer.cs
  - src/MusicPortal/Services/MetronomeService.cs
  - src/MusicPortal/Services/PracticeDataService.cs
  - src/MusicPortal/Services/WaveformAnalyzer.cs
  - src/MusicPortal/ViewModels/HomeViewModel.cs
  - src/MusicPortal/ViewModels/PracticeViewModel.cs
  - src/MusicPortal/ViewModels/LibraryViewModel.cs
  - src/MusicPortal/ViewModels/ProgressViewModel.cs
  - src/MusicPortal/Controls/WaveformControl.xaml + .xaml.cs
  - src/MusicPortal/Controls/SheetMusicControl.xaml + .xaml.cs
  - src/MusicPortal/Controls/TunerGaugeControl.xaml + .xaml.cs
  - src/MusicPortal/Controls/MetronomeControl.xaml + .xaml.cs
  - src/MusicPortal/Controls/PracticeStatsCard.xaml + .xaml.cs
  - src/MusicPortal/Pages/HomePage.xaml + .xaml.cs
  - src/MusicPortal/Pages/PracticePage.xaml + .xaml.cs
  - src/MusicPortal/Pages/LibraryPage.xaml + .xaml.cs
  - src/MusicPortal/Pages/ProgressPage.xaml + .xaml.cs
  - src/MusicPortal/Pages/SettingsPage.xaml + .xaml.cs
  - src/MusicPortal/App.xaml + App.xaml.cs
Total lines: ~1400
Status: READY_FOR_REVIEW
```
