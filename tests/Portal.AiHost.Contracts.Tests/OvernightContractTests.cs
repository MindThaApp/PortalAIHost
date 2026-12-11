using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Contracts.Tests;

/// <summary>The overnight queue messages and file read and write the same snake_case JSON.</summary>
public class OvernightContractTests
{
    private static readonly AiHostJsonContext Ctx = AiHostJsonContext.Default;

    private static void RoundTrip<T>(string json, JsonTypeInfo<T> info)
    {
        var value = JsonSerializer.Deserialize(json, info);
        Assert.NotNull(value);
        var written = JsonSerializer.Serialize(value, info);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(written)),
            $"Round trip changed the JSON.\nExpected: {json}\nActual:   {written}");
    }

    [Fact]
    public void Report() => RoundTrip("""
        { "schedule": { "mode": "quiet_or_idle", "resume_mode": "quiet_or_idle", "quiet_start_local": "23:00", "quiet_end_local": "07:00",
            "idle_minutes": 10, "pause_on_battery": true, "pause_on_fullscreen": true, "pause_on_gpu_busy": true },
          "items": [ { "id": "ovn_1", "kind": "image_upscale", "title": "Upscale IMG_4021.png (2x)", "created_at": "2026-12-11T01:00:00+00:00",
            "status": "completed", "order_index": 0, "attempt_count": 1, "resume_count": 1, "service_job_id": "job_9",
            "output_path": "C:\\data\\generated\\images\\a.png", "started_at": "2026-12-11T01:00:00+00:00",
            "finished_at": "2026-12-11T01:02:00+00:00" } ],
          "last_morning_report": { "run_id": "run_1", "started_at": "2026-12-11T01:00:00+00:00", "finished_at": "2026-12-11T01:02:00+00:00",
            "completed_count": 1, "failed_count": 0, "skipped_count": 0, "total_runtime_seconds": 120,
            "output_folders": [ "C:\\data\\generated\\images" ],
            "items": [ { "id": "ovn_1", "kind": "image_upscale", "title": "Upscale IMG_4021.png (2x)", "status": "completed",
              "output_path": "C:\\data\\generated\\images\\a.png", "duration_seconds": 120 } ], "read": false },
          "state": "paused_gpu", "pause_reason": "fullscreen", "keeping_awake": false }
        """, Ctx.OvernightQueueReport);

    [Fact]
    public void Enqueue() => RoundTrip("""
        { "kind": "image_render", "title": "Render #3",
          "payload": { "owner_app_id": "com.example.app", "generation": { "prompt": "x", "steps": 8 } } }
        """, Ctx.OvernightEnqueueCommand);

    [Fact]
    public void SmallCommands()
    {
        RoundTrip("""{ "id": "ovn_1", "to_index": 2 }""", Ctx.OvernightReorderCommand);
        RoundTrip("""{ "id": "ovn_1" }""", Ctx.OvernightItemCommand);
        RoundTrip("""{ "stop_current": true }""", Ctx.OvernightPauseCommand);
    }

    [Fact]
    public void QueueFile_HasSchemaVersionAndPrivatePayloads() => RoundTrip("""
        { "schema_version": 1, "schedule": { "mode": "paused", "resume_mode": "idle_only", "quiet_start_local": "22:00",
            "quiet_end_local": "06:00", "idle_minutes": 15, "pause_on_battery": false, "pause_on_fullscreen": true, "pause_on_gpu_busy": true },
          "items": [ { "id": "ovn_2", "kind": "transcription", "title": "Lecture", "created_at": "2026-12-11T01:00:00+00:00",
            "status": "queued", "order_index": 3, "payload_ref": "pl_1", "attempt_count": 0, "resume_count": 0 } ],
          "payloads": { "pl_1": { "audio_path": "C:\\audio\\lecture.wav" } } }
        """, Ctx.OvernightQueueFile);

    [Fact]
    public void KindsAndStatuses()
    {
        Assert.True(OvernightJobKinds.IsKnown("video_upscale"));
        Assert.False(OvernightJobKinds.IsKnown("music"));
        Assert.True(OvernightItemStatuses.IsTerminal("skipped"));
        Assert.False(OvernightItemStatuses.IsTerminal("running"));
        Assert.True(OvernightScheduleModes.IsTrigger("idle_only"));
        Assert.False(OvernightScheduleModes.IsTrigger("run_now"));
    }
}
