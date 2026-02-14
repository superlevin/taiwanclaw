using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaiwanClaw.Channels.Line;

internal class LineWebhookPayload
{
    [JsonPropertyName("events")]
    public List<LineEvent> Events { get; set; } = new();
}

internal class LineEvent
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("replyToken")]
    public string ReplyToken { get; set; } = "";

    [JsonPropertyName("source")]
    public LineSource Source { get; set; } = new();

    [JsonPropertyName("message")]
    public JsonElement? Message { get; set; }

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; }
}

internal class LineSource
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("userId")]
    public string UserId { get; set; } = "";

    [JsonPropertyName("groupId")]
    public string GroupId { get; set; } = "";

    [JsonPropertyName("roomId")]
    public string RoomId { get; set; } = "";
}

internal class LineMessage
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("text")]
    public string Text { get; set; } = "";

    [JsonPropertyName("quoteToken")]
    public string QuoteToken { get; set; } = "";

    [JsonPropertyName("mention")]
    public LineMentionData? Mention { get; set; }
}

internal class LineMentionData
{
    [JsonPropertyName("mentionees")]
    public List<LineMentionee> Mentionees { get; set; } = new();
}

internal class LineMentionee
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("length")]
    public int Length { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("userId")]
    public string UserId { get; set; } = "";
}
