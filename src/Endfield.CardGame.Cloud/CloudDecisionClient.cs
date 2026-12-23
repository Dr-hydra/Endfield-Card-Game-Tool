// SPDX-License-Identifier: AGPL-3.0-only
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame.Cloud;

public enum CloudProtocol { ChatCompletions, Responses }

[JsonConverter(typeof(JsonStringEnumConverter<Seat>))]
public enum Seat { Self, Left, Right }

public sealed record Play(Seat Seat, string[] Cards);
public sealed record CardCounts(int Self, int Left, int Right);
public sealed record TableView(Seat Landlord, string[] Hand, string[] Bottom,
    CardCounts Remaining, Play? ToBeat, Play[] History, bool HistoryComplete);

// Use a fresh ID on every attempt. The caller checks it again before acting.
public sealed record DecisionRequest(Guid Id, TableView Table, string[][] LegalMoves);
public sealed record Decision(Guid RequestId, int ActionId, IReadOnlyList<string> Cards);

public sealed class CloudDecisionClient(HttpClient http, Uri apiBase, CloudProtocol protocol, string model)
{
    private const string Instructions = """
        你为标准三人斗地主中当前行动的 Self 选牌，以本方获胜为目标。
        顺序 Self → Left → Right → Self。landlord 指地主座位，其他两座为农民队友。
        SJ 为小王，BJ 为大王。toBeat 为 null 时领出。空牌数组表示过牌。
        historyComplete 为 false 时历史不完整。其他玩家手牌未知。
        只从 legalMoves 中选一个动作，返回 JSON 对象，action_id 为对应整数 id。
        """;

    private static readonly object Schema = new
    {
        type = "object",
        properties = new { action_id = new { type = "integer" } },
        required = new[] { "action_id" },
        additionalProperties = false
    };

    public async Task<bool> BidAsync(string[] hand, int[] prior, string? apiKey, TimeSpan budget, CancellationToken token, bool rebid = false)
    {
        const string prompt = "标准三人斗地主，当前由你决定是否争夺地主。hand 是本人 17 张牌，SJ 小王，BJ 大王。previous 表示已观察到的其他人选择，1 是争夺，0 是放弃。rebid 为 true 表示你已成功参与过争夺，现在轮到你再次选择。其他人的争夺没有叫分数值，请根据手牌和公开选择重新评估。底牌未知，以获胜为目标。只返回 action_id，1 表示争夺，2 表示放弃。";
        string input = JsonSerializer.Serialize(new { hand, previous = prior, rebid });
        return await SendAsync(input,prompt,2,apiKey,budget,token).ConfigureAwait(false) == 1;
    }

    public async Task<Decision> DecideAsync(DecisionRequest request, string? apiKey,
        TimeSpan budget, CancellationToken cancellationToken = default)
    {
        if (budget <= TimeSpan.Zero) throw new TimeoutException(Tr("没有剩余决策时间。", "No time left to decide."));
        if (request.LegalMoves.Length == 0) throw new ArgumentException(Tr("缺少合法动作。", "No legal moves provided."), nameof(request));

        // Freeze the mapping before dispatch. Never index a newer hand with a previous reply.
        var moves = request.LegalMoves.Select((cards, i) => new { id = i + 1, cards = cards.ToArray() }).ToArray();
        var input = JsonSerializer.Serialize(new { request.Table, legalMoves = moves }, JsonSerializerOptions.Web);
        var id = await SendAsync(input,Instructions,moves.Length,apiKey,budget,cancellationToken).ConfigureAwait(false);
        return new Decision(request.Id, id, Array.AsReadOnly(moves[id - 1].cards));
    }

    private async Task<int> SendAsync(string input, string prompt, int count, string? apiKey, TimeSpan budget, CancellationToken cancellationToken)
    {
        if (budget <= TimeSpan.Zero) throw new TimeoutException(Tr("没有剩余决策时间。", "No time left to decide."));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(budget);
        var token = deadline.Token;
        token.ThrowIfCancellationRequested();
        using var message = BuildRequest(input,prompt);
        if (!string.IsNullOrWhiteSpace(apiKey))
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        try
        {
            using var response = await http.SendAsync(message, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
            var output = protocol == CloudProtocol.ChatCompletions
                ? ReadChat(body.RootElement) : ReadResponses(body.RootElement);
            var id = ReadActionId(output, count);
            token.ThrowIfCancellationRequested();
            return id;
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(Tr("云端决策超时。", "Cloud request timed out."), ex);
        }
        catch (JsonException)
        {
            throw new InvalidDataException(Tr("云端返回的 JSON 无效。", "Invalid JSON from the cloud service."));
        }
    }

    private HttpRequestMessage BuildRequest(string input, string prompt)
    {
        var path = protocol switch
        {
            CloudProtocol.ChatCompletions => "/chat/completions",
            CloudProtocol.Responses => "/responses",
            _ => throw new ArgumentOutOfRangeException(nameof(protocol))
        };
        var uri = new UriBuilder(apiBase);
        uri.Path = uri.Path.TrimEnd('/');
        if (uri.Path.Length == 0 || uri.Path == "/") uri.Path = "/v1";
        if (!uri.Path.EndsWith(path, StringComparison.OrdinalIgnoreCase)) uri.Path += path;

        const string name = "play_decision";
        object payload = protocol == CloudProtocol.ChatCompletions
            ? new
            {
                model, stream = false, store = false,
                messages = new[] { new { role = "system", content = prompt }, new { role = "user", content = input } },
                response_format = new { type = "json_schema", json_schema = new { name, strict = true, schema = Schema } }
            }
            : new
            {
                model, stream = false, store = false, instructions = prompt, input,
                text = new { format = new { type = "json_schema", name, strict = true, schema = Schema } }
            };
        return new HttpRequestMessage(HttpMethod.Post, uri.Uri) { Content = JsonContent.Create(payload) };
    }

    private static string ReadChat(JsonElement root)
    {
        var choices = Field(root, "choices", JsonValueKind.Array);
        if (choices.GetArrayLength() != 1 || !Is(choices[0], "finish_reason", "stop"))
            throw new InvalidDataException(Tr("Chat 未返回唯一完整结果。", "Chat did not return one complete result."));
        var msg = Field(choices[0], "message", JsonValueKind.Object);
        if (!Is(msg, "role", "assistant") ||
            (msg.TryGetProperty("refusal", out var refusal) && refusal.ValueKind != JsonValueKind.Null))
            throw new InvalidDataException(Tr("模型拒答或回复角色无效。", "The model refused or returned an invalid role."));
        return Field(msg, "content", JsonValueKind.String).GetString()!;
    }

    private static string ReadResponses(JsonElement root)
    {
        if (!Is(root, "status", "completed")) throw new InvalidDataException(Tr("Responses 未完成。", "Responses request incomplete."));
        string? answer = null;
        foreach (var item in Field(root, "output", JsonValueKind.Array).EnumerateArray())
        {
            if (Is(item, "type", "reasoning")) continue;
            if (!Is(item, "type", "message") || !Is(item, "role", "assistant") ||
                !Is(item, "status", "completed") || answer != null)
                throw new InvalidDataException(Tr("Responses 消息异常。", "Invalid Responses message."));
            var content = Field(item, "content", JsonValueKind.Array);
            if (content.GetArrayLength() != 1 || !Is(content[0], "type", "output_text"))
                throw new InvalidDataException(Tr("模型拒答或未返回唯一文本。", "The model refused or returned multiple or missing text results."));
            answer = Field(content[0], "text", JsonValueKind.String).GetString();
        }
        return answer ?? throw new InvalidDataException(Tr("Responses 缺少结果。", "Missing Responses result."));
    }

    private static int ReadActionId(string output, int count)
    {
        using var doc = JsonDocument.Parse(output);
        var root = doc.RootElement;
        var value = Field(root, "action_id", JsonValueKind.Number);
        if (root.EnumerateObject().Count() != 1 || !value.TryGetInt32(out var id) || id < 1 || id > count)
            throw new InvalidDataException(Tr("动作编号与当前候选不符。", "Move ID does not match the current choices."));
        return id;
    }

    private static bool Is(JsonElement obj, string name, string expected) =>
        Field(obj, name, JsonValueKind.String).ValueEquals(expected);

    private static JsonElement Field(JsonElement obj, string name, JsonValueKind kind) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value) && value.ValueKind == kind
            ? value : throw new InvalidDataException(English ? $"Invalid response field {name}." : $"云端返回字段无效 {name}。");
}
