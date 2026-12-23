using System.Globalization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Music;

public sealed partial class MusicService
{
    /// <summary>Stage order and progress shares (design section 6): the value only moves forward.</summary>
    private static readonly string[] StageOrder =
        [MusicStages.Loading, MusicStages.Preparing, MusicStages.Generating, MusicStages.Encoding, MusicStages.Saving];

    /// <summary>
    /// Maps a stage and a fraction into the job's overall progress: loading 0-0.10, preparing 0.10-0.15, generating or
    /// separating 0.15-0.85 (with several outputs each gets an equal slice), encoding 0.85-0.97, saving 0.97-1. Null for an
    /// unknown stage.
    /// </summary>
    internal static double? MapProgress(string stage, double fraction, int output, int count)
    {
        var f = double.IsNaN(fraction) ? 0 : Math.Clamp(fraction, 0, 1);
        (double Lo, double Hi)? share = stage switch
        {
            MusicStages.Loading => (0, 0.10),
            MusicStages.Preparing => (0.10, 0.15),
            MusicStages.Generating or MusicStages.Separating => (0.15, 0.85),
            MusicStages.Encoding => (0.85, 0.97),
            MusicStages.Saving => (0.97, 1),
            _ => null,
        };
        if (share is not { } s)
        {
            return null;
        }

        if (stage is MusicStages.Generating or MusicStages.Separating && count > 1)
        {
            f = (Math.Clamp(output, 0, count - 1) + f) / count;
        }

        return s.Lo + ((s.Hi - s.Lo) * f);
    }

    private static int StageIndex(string stage) =>
        Array.IndexOf(StageOrder, stage == MusicStages.Separating ? MusicStages.Generating : stage);

    /// <summary>Applies a report: the stage never goes back, the progress never goes down.</summary>
    private static void Report(Job job, string stage, double fraction, int output = 0)
    {
        var mapped = MapProgress(stage, fraction, output, job.Prepared.Roles.Count);
        if (mapped is not { } value)
        {
            return;
        }

        // A generation job never shows separating and a stems job never shows generating.
        var shown = stage is MusicStages.Generating or MusicStages.Separating
            ? (job.Prepared.Stems ? MusicStages.Separating : MusicStages.Generating)
            : stage;
        job.Update(j =>
        {
            if (j.State != GenerationJobStates.Running)
            {
                return;
            }

            if (j.Stage is null || StageIndex(shown) >= StageIndex(j.Stage))
            {
                j.Stage = shown;
            }

            j.Progress = Math.Max(j.Progress, value);
        });
    }

    private async Task RunAsync(Job job)
    {
        CancellationTokenSource? cts = null;
        var ct = CancellationToken.None;
        var moved = new List<string>();
        Action? publish = null;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            // Inside the try: a job that starts after the service was disposed ends cancelled instead of staying queued.
            cts = CancellationTokenSource.CreateLinkedTokenSource(job.Cancel.Token, _lifetime.Token);
            ct = cts.Token;
            var queued = new Progress<QueueEvent>(e =>
            {
                if (e.Kind == QueueEventKind.Queued)
                {
                    job.Update(j => j.QueuePosition = e.Position);
                }
            });
            await using var lease = await _o.Scheduler.AcquireAsync(new SchedulingRequest
            {
                AppId = job.AppId,
                Kind = SchedulerKind,
                Priority = RequestPriority.Batch,
                Deadline = job.CreatedAt + _o.QueueDeadline,
            }, queued, ct).ConfigureAwait(false);

            var kind = job.Prepared.Stems ? MusicModelKinds.Stems : MusicModelKinds.Music;
            var state = RequireWorker(kind);
            if (!state.Of(kind).Any(m => m.Id == job.Prepared.Model.Id))
            {
                throw new ApiException(ErrorCodes.ModelNotInstalled, "That model is not installed on this PC any more.") { Details = MusicErrorDetails.Kind(kind) };
            }

            var worker = state.Worker!;
            job.Update(j =>
            {
                j.State = GenerationJobStates.Running;
                j.Stage = MusicStages.Loading;
                j.StartedAt = _o.Time.GetUtcNow();
                j.QueuePosition = null;
            });

            // The drive may have filled while the job waited: check again (every open job's claim, this one's included).
            EnsureFree(Interlocked.Read(ref _claimedBytes));
            if (!FitsMemory(job.Prepared.Model))
            {
                throw InsufficientMemory(job.Prepared.Model);
            }

            job.WorkDir ??= _o.Output.CreateWorkFolder(job.Id);
            if (job.Prepared.Source is { } source && job.SourceCopy is null)
            {
                // The worker only ever sees the Host's own copy in the job's work folder; the upload is only read.
                job.SourceCopy = await CopySourceAsync(source.Path, job.WorkDir, ct).ConfigureAwait(false);
            }

            var t = job.Prepared.Template;
            var request = new MusicWorkRequest
            {
                Op = t.Op,
                JobId = job.Id,
                WorkDir = job.WorkDir!,
                Model = t.Model,
                Prompt = t.Prompt,
                Lyrics = t.Lyrics,
                Instrumental = t.Instrumental,
                DurationS = t.DurationS,
                Bpm = t.Bpm,
                Key = t.Key,
                Seed = t.Seed,
                Count = t.Count,
                SourcePath = job.SourceCopy,
                Bars = t.Bars,
                Strength = t.Strength,
                Stems = t.Stems,
                Roles = t.Roles,
            };
            var progress = new SyncProgress<MusicWorkerProgress>(p => Report(job, p.Stage, p.Fraction, p.Output));
            var workStart = System.Diagnostics.Stopwatch.GetTimestamp();
            var outputs = await worker.RunAsync(request, progress, ct).ConfigureAwait(false);
            if (job.Prepared.NewSeconds > 0)
            {
                _o.Rates?.Record(job.Prepared.Model.Id, System.Diagnostics.Stopwatch.GetElapsedTime(workStart).TotalSeconds / job.Prepared.NewSeconds);
            }

            ct.ThrowIfCancellationRequested();

            // Every role asked for, each a plain file name of the job's own work folder.
            var made = new List<string>(job.Prepared.Roles.Count);
            foreach (var role in job.Prepared.Roles)
            {
                var o = outputs.FirstOrDefault(x => x.Role == role)
                    ?? throw new MusicWorkerException(ErrorCodes.EngineError, "The engine did not make every output.");
                var name = o.FileName;
                var path = Path.Combine(job.WorkDir!, name);
                if (name.Length == 0 || name != Path.GetFileName(name) || !File.Exists(path))
                {
                    throw new MusicWorkerException(ErrorCodes.EngineError, "The engine's output is missing.");
                }

                made.Add(path);
            }

            // Encoding: new files in the work folder only (a cancel here leaves nothing outside it).
            Report(job, MusicStages.Encoding, 0);
            var encoded = new List<string>(made.Count);
            var measured = new List<(double DurationS, List<float> Peaks)>(made.Count);
            var format = job.Prepared.Format;
            for (var i = 0; i < made.Count; i++)
            {
                var src = made[i];
                var n = (i + 1).ToString(CultureInfo.InvariantCulture);
                var dst = Path.Combine(job.WorkDir!, "enc_" + n + ".wav");
                var wavInfo = await Task.Run(() => MusicAudio.EncodePcm24(src, dst, -1.0, ct), ct).ConfigureAwait(false);
                var peaks = await Task.Run(() => MusicAudio.Peaks(dst, MusicAudio.PeakCount, ct), ct).ConfigureAwait(false);
                measured.Add((wavInfo.DurationS, peaks));
                if (format == MusicFormats.Wav)
                {
                    encoded.Add(dst);
                }
                else
                {
                    var media = _o.Media ?? throw new ApiException(ErrorCodes.AudioEncoderMissing, "The audio encoder for " + format + " is not installed.");
                    var packed = Path.Combine(job.WorkDir!, "enc_" + n + "." + format);
                    try
                    {
                        await media.EncodeAudioAsync(dst, packed, format, ct).ConfigureAwait(false);
                    }
                    catch (EngineException e) when (e.ErrorCode != ErrorCodes.EngineError)
                    {
                        throw new ApiException(e.ErrorCode, "The audio could not be encoded as " + format + ".");
                    }

                    encoded.Add(packed);
                }

                Report(job, MusicStages.Encoding, (double)(i + 1) / made.Count);
            }

            // Saving: only now do files leave the work folder, each under a new unique name.
            Report(job, MusicStages.Saving, 0);
            for (var i = 0; i < encoded.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                moved.Add(_o.Output.Publish(encoded[i], job.Prepared.Stems, job.Id, job.Prepared.Roles[i], job.Prepared.Format, job.CreatedAt));
                Report(job, MusicStages.Saving, (double)(i + 1) / encoded.Count);
                if (_o.AfterSaveStep is { } hook)
                {
                    await hook(i, ct).ConfigureAwait(false);
                }
            }

            ct.ThrowIfCancellationRequested();
            var results = moved.Select((path, i) =>
            {
                return new Saved(job.Prepared.Roles[i], path, measured[i].DurationS, new FileInfo(path).Length, ContentTypeOf(format), measured[i].Peaks);
            }).ToList();
            publish = () => job.Update(j =>
            {
                j.State = GenerationJobStates.Succeeded;
                j.Stage = null;
                j.Progress = 1;
                j.Outputs = results;
                j.FinishedAt = _o.Time.GetUtcNow();
            });
            _o.Log?.Invoke(string.Create(CultureInfo.InvariantCulture,
                $"Music job {job.Id} finished: {results.Count} output(s), {results.Sum(r => r.Bytes)} bytes, {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds:0.0} s."));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            RemoveMoved(moved);
            var byHost = !job.Cancel.IsCancellationRequested;
            publish = () => job.Update(j =>
            {
                j.State = GenerationJobStates.Cancelled;
                j.Stage = null;
                j.FinishedAt = _o.Time.GetUtcNow();
                j.Error = byHost ? Error(ErrorCodes.HostStopping, "Portal AI Host is quitting.") : null;
            });
        }
        catch (ObjectDisposedException) when (cts is null)
        {
            // The service was disposed before this job's task began: the Host is quitting.
            publish = () => job.Update(j =>
            {
                j.State = GenerationJobStates.Cancelled;
                j.Stage = null;
                j.FinishedAt = _o.Time.GetUtcNow();
                j.Error = Error(ErrorCodes.HostStopping, "Portal AI Host is quitting.");
            });
        }
        catch (ApiException e)
        {
            RemoveMoved(moved);
            publish = () => Fail(job, e.Code, e.Message);
        }
        catch (MusicWorkerException e)
        {
            RemoveMoved(moved);
            var code = WorkerCode(e.Code);
            _o.Log?.Invoke($"Music job {job.Id} failed: {code} ({Redact(e.Message)})");
            publish = () => Fail(job, code, e.ClientMessage ? e.Message : WorkerText(code));
        }
        catch (InvalidDataException)
        {
            RemoveMoved(moved);
            publish = () => Fail(job, ErrorCodes.EngineError, "The engine's output could not be read or held no usable audio.");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            RemoveMoved(moved);
            _o.Log?.Invoke("Music job failed: " + e.GetType().Name);
            publish = () => Fail(job, ErrorCodes.InternalError, "The job failed on this PC.");
        }
        finally
        {
            cts?.Dispose();

            // Removes the whole work folder, a partial source copy included (only the job's own folder, by its strict name).
            if (job.WorkDir is { } work)
            {
                Guard(() => _o.Output.CleanWorkFolder(work));
            }

            // The claim goes before the state is published, so a client that sees the end can queue its next job at once.
            ReleaseClaim(job);
            publish?.Invoke();
        }
    }

    /// <summary>
    /// Copies the source upload into the job's work folder: a new file (FileMode.CreateNew, never an existing one opened
    /// for writing), async and cancellable. A cancelled or failed copy leaves a partial file in the work folder, which the
    /// job removes with the folder. The upload itself is only read.
    /// </summary>
    private async Task<string> CopySourceAsync(string from, string workDir, CancellationToken ct)
    {
        var to = Path.Combine(workDir, "source" + Path.GetExtension(from).ToLowerInvariant());
        FileStream src;
        try
        {
            src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ApiException(ErrorCodes.NotFound, "The source upload is no longer on this PC.", "source");
        }

        await using (src.ConfigureAwait(false))
        {
            var dst = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
            await using (dst.ConfigureAwait(false))
            {
                var buffer = new byte[81920];
                var hook = _o.AfterSourceChunk;
                int read;
                try
                {
                    while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        if (hook is not null)
                        {
                            await dst.FlushAsync(ct).ConfigureAwait(false);
                            await hook(ct).ConfigureAwait(false);
                            hook = null;
                        }
                    }

                    await dst.FlushAsync(ct).ConfigureAwait(false);
                }
                catch (IOException e) when (e.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027))
                {
                    throw InsufficientStorage(Interlocked.Read(ref _claimedBytes) + _o.DiskReserveBytes);
                }
            }
        }

        return to;
    }

    /// <summary>A cancelled or failed job removes the result files it already moved: only those, by exact name.</summary>
    private void RemoveMoved(List<string> moved)
    {
        foreach (var path in moved)
        {
            Guard(() => _o.Output.DeleteResult(path));
        }

        moved.Clear();
    }

    private void Fail(Job job, string code, string message) => job.Update(j =>
    {
        j.State = GenerationJobStates.Failed;
        j.Stage = null;
        j.FinishedAt = _o.Time.GetUtcNow();
        j.Error = Error(code, message);
    });

    private static ApiErrorBody Error(string code, string message) =>
        new() { Code = code, Message = message, Type = ErrorCatalog.Get(code).Type };

    /// <summary>Reports on the calling thread, so progress is never reordered.</summary>
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private sealed record Saved(string Role, string Path, double DurationS, long Bytes, string ContentType, List<float>? Peaks = null);

    private static string ContentTypeOf(string format) => format switch
    {
        MusicFormats.Flac => "audio/flac",
        MusicFormats.Mp3 => "audio/mpeg",
        _ => "audio/wav",
    };

    private sealed class Job(string id, Prepared prepared, string appId, string deviceId, DateTimeOffset createdAt, int estimatedSeconds)
    {
        private static long _sequence;
        private readonly Lock _lock = new();

        public string Id { get; } = id;
        public Prepared Prepared { get; } = prepared;
        public string AppId { get; } = appId;
        public string DeviceId { get; } = deviceId;
        public DateTimeOffset CreatedAt { get; } = createdAt;
        public long Sequence { get; } = Interlocked.Increment(ref _sequence);
        public int EstimatedSeconds { get; } = estimatedSeconds;
        public CancellationTokenSource Cancel { get; } = new();
        public Task? Task { get; set; }
        public string? WorkDir { get; set; }
        public string? SourceCopy { get; set; }

        /// <summary>The disk space this job has claimed; read and cleared with Interlocked (see ReleaseClaim).</summary>
        public long ClaimBytes;

        // Guarded by _lock.
        public string State { get; set; } = GenerationJobStates.Queued;
        public string? Stage { get; set; }
        public double Progress { get; set; }
        public int? QueuePosition { get; set; }
        public DateTimeOffset? StartedAt { get; set; }
        public DateTimeOffset? FinishedAt { get; set; }
        public ApiErrorBody? Error { get; set; }
        public List<Saved> Outputs { get; set; } = [];

        public bool IsFinal => GenerationJobStates.IsFinal(SnapshotState());

        public string SnapshotState()
        {
            lock (_lock)
            {
                return State;
            }
        }

        public void Update(Action<Job> change)
        {
            lock (_lock)
            {
                if (!GenerationJobStates.IsFinal(State))
                {
                    change(this);
                }
            }
        }

        /// <summary>The output with that id (out_1...) of a succeeded job, or null.</summary>
        public Saved? Output(string outputId)
        {
            lock (_lock)
            {
                if (State != GenerationJobStates.Succeeded || !outputId.StartsWith("out_", StringComparison.Ordinal) ||
                    !int.TryParse(outputId.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1 || n > Outputs.Count)
                {
                    return null;
                }

                return Outputs[n - 1];
            }
        }

        public MusicJob Snapshot()
        {
            lock (_lock)
            {
                var root = RootOf(Prepared.Stems);
                return new MusicJob
                {
                    Id = Id,
                    Object = Prepared.Stems ? "generation.stems" : "generation.music",
                    State = State,
                    QueuePosition = State == GenerationJobStates.Queued ? QueuePosition ?? 1 : null,
                    Stage = State == GenerationJobStates.Running ? Stage : null,
                    Progress = Math.Round(Progress, 4),
                    Model = Prepared.Model.Id,
                    CreatedAt = CreatedAt,
                    StartedAt = StartedAt,
                    FinishedAt = FinishedAt,
                    EstimatedSeconds = GenerationJobStates.IsFinal(State) ? null : EstimatedSeconds,
                    Seed = Prepared.Stems ? null : Prepared.Template.Seed,
                    Error = Error,
                    Result = State == GenerationJobStates.Succeeded ? new MusicResult
                    {
                        Outputs = [.. Outputs.Select((o, i) =>
                        {
                            var outId = "out_" + (i + 1).ToString(CultureInfo.InvariantCulture);
                            return new MusicOutput
                            {
                                Id = outId,
                                Role = o.Role,
                                Url = $"{root}/{Id}/result/{outId}",
                                ContentType = o.ContentType,
                                DurationS = Math.Round(o.DurationS, 3),
                                Bytes = o.Bytes,
                                FileName = System.IO.Path.GetFileName(o.Path),
                                Peaks = o.Peaks,
                                Path = o.Path,
                            };
                        })],
                    } : null,
                };
            }
        }
    }
}
