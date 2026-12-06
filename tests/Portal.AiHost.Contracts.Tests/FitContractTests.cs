using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;

namespace Portal.AiHost.Contracts.Tests;

public class FitContractTests
{
    private static readonly AiHostJsonContext Ctx = AiHostJsonContext.Default;

    private static JsonObject Row(ModelEntry e) =>
        JsonNode.Parse(JsonSerializer.Serialize(new ModelList { Data = [e] }, Ctx.ModelList))!["data"]![0]!.AsObject();

    [Fact]
    public void ModelEntryCarriesTheFitAsStrings()
    {
        var o = Row(new ModelEntry { Id = "m", FitsThisPc = FitLevels.Tight, FitsThisPcReason = FitReasons.VramShort });
        Assert.Equal("tight", (string?)o["fits_this_pc"]);
        Assert.Equal("vram_short", (string?)o["fits_this_pc_reason"]);
    }

    [Fact]
    public void OlderShapeIsUnchangedWhenTheFitIsNotSet()
    {
        var o = Row(new ModelEntry { Id = "m" });
        Assert.False(o.ContainsKey("fits_this_pc"));
        Assert.False(o.ContainsKey("fits_this_pc_reason"));
        Assert.Equal(["id", "object", "owned_by", "kind", "active", "loaded"], o.Select(p => p.Key).ToArray());
    }

    [Fact]
    public void RowsWithAnExistingBooleanKeepItAndAddTheLevelBesideIt()
    {
        var o = JsonNode.Parse(JsonSerializer.Serialize(
            new DeviceModelState { Id = "m", FitsThisPc = true, FitsThisPcLevel = FitLevels.Yes }, Ctx.DeviceModelState))!.AsObject();
        Assert.True((bool)o["fits_this_pc"]!);
        Assert.Equal("yes", (string?)o["fits_this_pc_level"]);
        Assert.False(o.ContainsKey("fits_this_pc_reason"));

        var old = JsonSerializer.Deserialize("""{ "id": "m", "fits_this_pc": false }""", Ctx.DeviceModelState)!;
        Assert.False(old.FitsThisPc);
        Assert.Null(old.FitsThisPcLevel);
    }

    [Fact]
    public void ImageAndVideoRowsKeepTheBooleanAndAddTheLevel()
    {
        var o = JsonNode.Parse(JsonSerializer.Serialize(
            new GenerationModelList { Data = [new GenerationModelInfo { Id = "m", FitsThisPc = false, FitsThisPcLevel = FitLevels.No, FitsThisPcReason = FitReasons.RamShort }] },
            Ctx.GenerationModelList))!["data"]![0]!.AsObject();
        Assert.False((bool)o["fits_this_pc"]!);
        Assert.Equal("no", (string?)o["fits_this_pc_level"]);
        Assert.Equal("ram_short", (string?)o["fits_this_pc_reason"]);
    }
}
