using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;

namespace Portal.AiHost.Core.Tests.Api;

public class VisionValidationTests
{
    private static readonly byte[] PngHead = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D];

    private static string Png(int totalBytes = 64)
    {
        var bytes = new byte[totalBytes];
        PngHead.CopyTo(bytes, 0);
        return "data:image/png;base64," + Convert.ToBase64String(bytes);
    }

    private static ChatCompletionRequest Chat(string role, params string[] urls)
    {
        var parts = string.Join(",", urls.Select(u => "{\"type\":\"image_url\",\"image_url\":{\"url\":\"" + u + "\"}}"));
        var json = "{\"messages\":[{\"role\":\"" + role + "\",\"content\":[{\"type\":\"text\",\"text\":\"what is this?\"}," + parts + "]}]}";
        return JsonSerializer.Deserialize(json, AiHostJsonContext.Default.ChatCompletionRequest)!;
    }

    [Fact]
    public void A_base64_data_url_picture_passes()
    {
        var request = Chat("user", Png());
        RequestValidator.ValidateChat(request);
        Assert.Equal(1, request.Messages[0].Content!.ImageCount);
    }

    [Fact]
    public void Pictures_round_trip_to_the_engine_in_the_OpenAI_shape()
    {
        var request = Chat("user", Png());
        var json = JsonSerializer.Serialize(request, AiHostJsonContext.Default.ChatCompletionRequest);
        using var doc = JsonDocument.Parse(json);
        var part = doc.RootElement.GetProperty("messages")[0].GetProperty("content")[1];
        Assert.Equal("image_url", part.GetProperty("type").GetString());
        Assert.StartsWith("data:image/png;base64,", part.GetProperty("image_url").GetProperty("url").GetString());
    }

    [Theory]
    [InlineData("https://example.com/cat.png")]
    [InlineData("http://127.0.0.1/cat.png")]
    [InlineData("file:///C:/Users/me/cat.png")]
    [InlineData("C:/cat.png")]
    public void Web_addresses_and_paths_are_never_fetched(string url)
    {
        var ex = Assert.Throws<ApiException>(() => RequestValidator.ValidateChat(Chat("user", url)));
        Assert.Equal(ErrorCodes.InvalidRequest, ex.Code);
        Assert.Equal("messages[0].content[1].image_url", ex.Param);
    }

    [Fact]
    public void A_picture_whose_bytes_do_not_match_its_type_is_refused()
    {
        var notPng = "data:image/png;base64," + Convert.ToBase64String(new byte[64]);
        var ex = Assert.Throws<ApiException>(() => RequestValidator.ValidateChat(Chat("user", notPng)));
        Assert.Equal(ErrorCodes.InvalidRequest, ex.Code);
        var svg = "data:image/svg+xml;base64," + Convert.ToBase64String(new byte[64]);
        Assert.Throws<ApiException>(() => RequestValidator.ValidateChat(Chat("user", svg)));
    }

    [Fact]
    public void A_picture_over_the_size_limit_is_refused_with_request_too_large()
    {
        var big = Png(ApiLimits.MaxImageBytes + 1024);
        var ex = Assert.Throws<ApiException>(() => RequestValidator.ValidateChat(Chat("user", big)));
        Assert.Equal(ErrorCodes.RequestTooLarge, ex.Code);
    }

    [Fact]
    public void A_picture_at_the_limit_passes()
    {
        RequestValidator.ValidateChat(Chat("user", Png(ApiLimits.MaxImageBytes - 16)));
    }

    [Fact]
    public void Too_many_pictures_are_refused()
    {
        var urls = Enumerable.Repeat(Png(), ApiLimits.MaxImagesPerRequest + 1).ToArray();
        var ex = Assert.Throws<ApiException>(() => RequestValidator.ValidateChat(Chat("user", urls)));
        Assert.Equal(ErrorCodes.RequestTooLarge, ex.Code);
        RequestValidator.ValidateChat(Chat("user", urls.Take(ApiLimits.MaxImagesPerRequest).ToArray()));
    }

    [Fact]
    public void Only_user_messages_may_carry_pictures()
    {
        var ex = Assert.Throws<ApiException>(() => RequestValidator.ValidateChat(Chat("assistant", Png())));
        Assert.Equal(ErrorCodes.UnsupportedParameter, ex.Code);
    }

    [Fact]
    public void Chat_posts_get_the_larger_body_limit_and_everything_else_keeps_four_megabytes()
    {
        Assert.Equal(ApiLimits.MaxChatRequestBytes,
            ApiLimits.BodyLimitFor("POST", "/v1/chat/completions", ApiLimits.MaxRequestBytes, ApiLimits.MaxChatRequestBytes));
        Assert.Equal(ApiLimits.MaxRequestBytes,
            ApiLimits.BodyLimitFor("POST", "/v1/embeddings", ApiLimits.MaxRequestBytes, ApiLimits.MaxChatRequestBytes));
        Assert.Equal(ApiLimits.MaxRequestBytes,
            ApiLimits.BodyLimitFor("GET", "/v1/chat/completions", ApiLimits.MaxRequestBytes, ApiLimits.MaxChatRequestBytes));
        Assert.True(ApiLimits.MaxChatRequestBytes > ApiLimits.MaxImagesPerRequest * (ApiLimits.MaxImageBytes * 4L / 3));
    }
}
