using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Portal.AiHost.Contracts;

namespace Portal.AiHost.Contracts.Tests;

/// <summary>The caption and OCR bodies of docs/api-v1.md, read and written again (source-generated, NativeAOT-safe).</summary>
public class VisionContractTests
{
    private static readonly AiHostJsonContext Ctx = AiHostJsonContext.Default;

    private static void RoundTrip<T>(string json, JsonTypeInfo<T> info)
    {
        var value = JsonSerializer.Deserialize(json, info);
        Assert.NotNull(value);
        var written = JsonSerializer.Serialize(value, info);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(written)), $"Round trip changed the JSON.\nExpected: {json}\nActual:   {written}");
    }

    [Fact]
    public void CaptionRequest() => RoundTrip("""{ "upload_id": "upl_00000000000000000000000000000000", "style": "detailed", "language": "de-DE", "model": "m" }""", Ctx.CaptionRequest);

    [Fact]
    public void CaptionResponse() => RoundTrip("""{ "model": { "id": "m", "version": "1" }, "text": "A dog on a beach." }""", Ctx.CaptionResponse);

    [Fact]
    public void OcrRequest() => RoundTrip("""{ "upload_id": "upl_00000000000000000000000000000000", "languages": ["en", "de"], "model": "m" }""", Ctx.OcrRequest);

    [Fact]
    public void OcrResponse() => RoundTrip("""{ "model": { "id": "m", "version": "1" }, "text": "Invoice 42", "lines": [ { "text": "Invoice 42", "box": [10, 12, 200, 24] } ] }""", Ctx.OcrResponse);

    [Fact]
    public void VisionCapabilities() => RoundTrip("""
        { "caption": { "available": false, "detail": "no_model", "models": [] },
          "ocr": { "available": true, "detail": "ready", "models": [ { "id": "m", "version": "1", "task": "ocr", "licence_class": "commercial_ok", "source": "catalogue", "languages": ["en"] } ] } }
        """, Ctx.VisionCapabilities);

    [Fact]
    public void Capabilities_without_vision_still_read_as_before_and_the_field_is_additive()
    {
        var old = JsonSerializer.Deserialize("""{ "endpoints": ["chat.completions"] }""", Ctx.HostCapabilities)!;
        Assert.Null(old.Vision);
        Assert.DoesNotContain("\"vision\"", JsonSerializer.Serialize(old, Ctx.HostCapabilities));
        Assert.Equal("vision.caption", EndpointNames.VisionCaption);
        Assert.Equal("vision.ocr", EndpointNames.VisionOcr);
        Assert.Equal("/host/vision/caption", Routes.VisionCaption);
        Assert.Equal("/host/vision/ocr", Routes.VisionOcr);
    }
}
