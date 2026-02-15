using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TaiwanClaw.Bus;
using TaiwanClaw.Config;

namespace TaiwanClaw.Channels.Line;

public class LineChannel : BaseChannel
{
    private const string LineApiBase = "https://api.line.me/v2/bot";
    private const string ReplyEndpoint = LineApiBase + "/message/reply";
    private const string PushEndpoint = LineApiBase + "/message/push";
    private const string BotInfoEndpoint = LineApiBase + "/info";
    private const string LoadingEndpoint = LineApiBase + "/chat/loading/start";

    private static readonly TimeSpan ReplyTokenMaxAge = TimeSpan.FromSeconds(25);

    private readonly LineChannelConfig _config;
    private readonly HttpClient _httpClient;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;

    private string _botUserId = "";
    private string _botDisplayName = "";

    private readonly ConcurrentDictionary<string, (string token, DateTimeOffset ts)> _replyTokens = new();
    private readonly ConcurrentDictionary<string, string> _quoteTokens = new();

    public LineChannel(LineChannelConfig config, MessageBus bus)
        : base("line", bus, config.AllowFrom)
    {
        _config = config;
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {config.ChannelAccessToken}");
    }

    public override async Task StartAsync(CancellationToken ct)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        await FetchBotInfoAsync();

        var path = string.IsNullOrEmpty(_config.WebhookPath) ? "/webhook/line" : _config.WebhookPath;
        if (!path.StartsWith('/')) path = "/" + path;
        if (!path.EndsWith('/')) path += "/";

        var prefix = $"http://{_config.WebhookHost}:{_config.WebhookPort}{path}";
        _listener = new HttpListener();
        _listener.Prefixes.Add(prefix);

        try
        {
            _listener.Start();
        }
        catch (HttpListenerException ex)
        {
            Console.Error.WriteLine($"[line] HttpListener failed to start: {ex.Message}");
            Console.Error.WriteLine($"[line] If binding to non-localhost, run as admin or: netsh http add urlacl url={prefix} user=Everyone");
            throw;
        }

        SetRunning(true);
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token), _cts.Token);
        Console.Error.WriteLine($"[line] LINE webhook listening on {prefix}");
    }

    public override Task StopAsync(CancellationToken ct)
    {
        SetRunning(false);
        _cts?.Cancel();

        try { _listener?.Stop(); } catch { }
        try { _listener?.Close(); } catch { }

        Console.Error.WriteLine("[line] LINE channel stopped");
        return Task.CompletedTask;
    }

    public override async Task SendAsync(OutboundMessage msg, CancellationToken ct)
    {
        if (!IsRunning) return;

        _quoteTokens.TryRemove(msg.ChatID, out var quoteToken);

        if (_replyTokens.TryRemove(msg.ChatID, out var entry))
        {
            if (DateTimeOffset.UtcNow - entry.ts < ReplyTokenMaxAge)
            {
                if (await TrySendReplyAsync(entry.token, msg.Content, quoteToken, ct))
                    return;
                Console.Error.WriteLine("[line] Reply API failed, falling back to Push API");
            }
        }

        await SendPushAsync(msg.ChatID, msg.Content, quoteToken, ct);
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener != null && _listener.IsListening)
        {
            try
            {
                var context = await _listener.GetContextAsync().WaitAsync(ct);
                _ = Task.Run(() => HandleRequestAsync(context), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (HttpListenerException) { break; }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[line] Accept error: {ex.Message}");
            }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext context)
    {
        try
        {
            if (context.Request.HttpMethod != "POST")
            {
                context.Response.StatusCode = 405;
                context.Response.Close();
                return;
            }

            if (context.Request.ContentLength64 > 1_048_576)
            {
                context.Response.StatusCode = 413;
                context.Response.Close();
                return;
            }

            byte[] body;
            using (var ms = new MemoryStream())
            {
                await context.Request.InputStream.CopyToAsync(ms);
                body = ms.ToArray();
            }

            var signature = context.Request.Headers["X-Line-Signature"];
            if (!VerifySignature(body, signature))
            {
                Console.Error.WriteLine("[line] Invalid webhook signature");
                context.Response.StatusCode = 403;
                context.Response.Close();
                return;
            }

            var payload = JsonSerializer.Deserialize<LineWebhookPayload>(body);

            context.Response.StatusCode = 200;
            context.Response.Close();

            if (payload?.Events != null)
            {
                foreach (var evt in payload.Events)
                    _ = Task.Run(async () =>
                    {
                        try { await ProcessEventAsync(evt); }
                        catch (Exception ex) { Console.Error.WriteLine($"[line] Event processing error: {ex.Message}"); }
                    }, _cts?.Token ?? default);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[line] Request handling error: {ex.Message}");
            try
            {
                context.Response.StatusCode = 500;
                context.Response.Close();
            }
            catch { }
        }
    }

    private bool VerifySignature(byte[] body, string? signature)
    {
        if (string.IsNullOrEmpty(signature)) return false;

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_config.ChannelSecret));
        var hash = hmac.ComputeHash(body);
        var expected = Convert.ToBase64String(hash);

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected),
            Encoding.UTF8.GetBytes(signature));
    }

    private async Task ProcessEventAsync(LineEvent evt)
    {
        if (evt.Type != "message") return;

        var senderID = evt.Source.UserId;
        var chatID = ResolveChatId(evt.Source);
        var isGroup = evt.Source.Type is "group" or "room";

        if (evt.Message == null) return;

        LineMessage msg;
        try
        {
            msg = evt.Message.Value.Deserialize<LineMessage>() ?? new();
        }
        catch
        {
            Console.Error.WriteLine("[line] Failed to parse message");
            return;
        }

        if (isGroup && !IsBotMentioned(msg)) return;

        if (!string.IsNullOrEmpty(evt.ReplyToken))
            _replyTokens[chatID] = (evt.ReplyToken, DateTimeOffset.UtcNow);

        if (!string.IsNullOrEmpty(msg.QuoteToken))
            _quoteTokens[chatID] = msg.QuoteToken;

        var content = msg.Type switch
        {
            "text" => isGroup ? StripBotMention(msg.Text, msg) : msg.Text,
            "image" => "[image]",
            "audio" => "[audio]",
            "video" => "[video]",
            "file" => "[file]",
            "sticker" => "[sticker]",
            _ => $"[{msg.Type}]"
        };

        if (string.IsNullOrWhiteSpace(content)) return;

        var metadata = new Dictionary<string, string>
        {
            ["platform"] = "line",
            ["source_type"] = evt.Source.Type,
            ["message_id"] = msg.Id
        };

        Console.Error.WriteLine($"[line] Received: sender={senderID}, chat={chatID}, type={msg.Type}");

        _ = SendLoadingAsync(senderID);

        HandleMessage(senderID, chatID, content, null, metadata);
    }

    private bool IsBotMentioned(LineMessage msg)
    {
        if (msg.Mention?.Mentionees != null)
        {
            foreach (var m in msg.Mention.Mentionees)
            {
                if (m.Type == "all") return true;
                if (!string.IsNullOrEmpty(_botUserId) && m.UserId == _botUserId)
                    return true;

                if (!string.IsNullOrEmpty(_botDisplayName) && m.Index >= 0 && m.Length > 0)
                {
                    var runes = msg.Text.EnumerateRunes().ToArray();
                    var end = m.Index + m.Length;
                    if (end <= runes.Length)
                    {
                        var mentionText = string.Concat(runes[m.Index..end].Select(r => r.ToString()));
                        if (mentionText.Contains(_botDisplayName))
                            return true;
                    }
                }
            }
        }

        if (!string.IsNullOrEmpty(_botDisplayName) && msg.Text.Contains($"@{_botDisplayName}"))
            return true;

        return false;
    }

    private string StripBotMention(string text, LineMessage msg)
    {
        if (msg.Mention?.Mentionees != null)
        {
            var runes = text.EnumerateRunes().ToList();
            var stripped = false;

            for (int i = msg.Mention.Mentionees.Count - 1; i >= 0; i--)
            {
                var m = msg.Mention.Mentionees[i];
                var shouldStrip = false;

                if (!string.IsNullOrEmpty(_botUserId) && m.UserId == _botUserId)
                    shouldStrip = true;
                else if (!string.IsNullOrEmpty(_botDisplayName) && m.Index >= 0 && m.Length > 0)
                {
                    var end = m.Index + m.Length;
                    if (end <= runes.Count)
                    {
                        var mentionText = string.Concat(runes.GetRange(m.Index, m.Length).Select(r => r.ToString()));
                        if (mentionText.Contains(_botDisplayName))
                            shouldStrip = true;
                    }
                }

                if (shouldStrip && m.Index >= 0 && m.Index + m.Length <= runes.Count)
                {
                    runes.RemoveRange(m.Index, m.Length);
                    stripped = true;
                }
            }

            if (stripped)
                return string.Concat(runes.Select(r => r.ToString())).Trim();
        }

        if (!string.IsNullOrEmpty(_botDisplayName))
            text = text.Replace($"@{_botDisplayName}", "");

        return text.Trim();
    }

    private static string ResolveChatId(LineSource source) => source.Type switch
    {
        "group" => source.GroupId,
        "room" => source.RoomId,
        _ => source.UserId
    };

    private async Task FetchBotInfoAsync()
    {
        try
        {
            var req = new HttpRequestMessage(HttpMethod.Get, BotInfoEndpoint);
            var resp = await _httpClient.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"[line] Bot info API returned {(int)resp.StatusCode}");
                return;
            }

            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("userId", out var uid))
                _botUserId = uid.GetString() ?? "";
            if (root.TryGetProperty("displayName", out var dn))
                _botDisplayName = dn.GetString() ?? "";

            Console.Error.WriteLine($"[line] Bot info: userId={_botUserId}, displayName={_botDisplayName}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[line] Failed to fetch bot info (mention detection may not work): {ex.Message}");
        }
    }

    private async Task SendLoadingAsync(string chatId)
    {
        try
        {
            await CallLineApiAsync(LoadingEndpoint, new { chatId, loadingSeconds = 60 }, default);
        }
        catch { }
    }

    private async Task<bool> TrySendReplyAsync(string replyToken, string content, string? quoteToken, CancellationToken ct)
    {
        try
        {
            var message = BuildTextMessage(content, quoteToken);
            await CallLineApiAsync(ReplyEndpoint, new { replyToken, messages = new[] { message } }, ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task SendPushAsync(string to, string content, string? quoteToken, CancellationToken ct)
    {
        var message = BuildTextMessage(content, quoteToken);
        await CallLineApiAsync(PushEndpoint, new { to, messages = new[] { message } }, ct);
    }

    private static object BuildTextMessage(string content, string? quoteToken)
    {
        if (!string.IsNullOrEmpty(quoteToken))
            return new { type = "text", text = content, quoteToken };
        return new { type = "text", text = content };
    }

    private async Task CallLineApiAsync(string endpoint, object payload, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload);
        var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

        var resp = await _httpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"LINE API error ({(int)resp.StatusCode}): {body}");
        }
    }
}
