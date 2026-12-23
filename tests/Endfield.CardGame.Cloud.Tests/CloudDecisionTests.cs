// SPDX-License-Identifier: AGPL-3.0-only
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Endfield.CardGame.Cloud.Tests;

public class CloudDecisionTests
{
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) =>
            respond(r, ct);
    }

    private static DecisionRequest Sample() => new(Guid.NewGuid(),
        new(Seat.Self, ["BJ", "2", "2", "A", "K", "K"], ["2", "BJ", "K"],
            new(6, 14, 15), new(Seat.Right, ["A", "A"]), [], false),
        [["2", "2"], []]);

    private static HttpResponseMessage Chat(string content, string finish = "stop", string? refusal = null) =>
        new() { Content = JsonContent.Create(new { choices = new[] {
            new { finish_reason = finish, message = new { role = "assistant", content, refusal } } } }) };

    private static HttpResponseMessage Responses(string text, string status = "completed", string type = "output_text") =>
        new() { Content = JsonContent.Create(new { status, output = new object[] {
            new { type = "reasoning" },
            new { type = "message", role = "assistant", status = "completed", content = new[] { new { type, text } } }
        } }) };

    [Theory]
    [InlineData(CloudProtocol.ChatCompletions, "https://example.invalid", "/v1/chat/completions")]
    [InlineData(CloudProtocol.Responses, "https://example.invalid/gateway/v1/", "/gateway/v1/responses")]
    [InlineData(CloudProtocol.Responses, "https://example.invalid/v1/responses", "/v1/responses")]
    public async Task SendsStrictSchemaAndUsesOriginalCandidates(CloudProtocol protocol, string url, string path)
    {
        var request = Sample();
        bool chat = protocol == CloudProtocol.ChatCompletions;
        using var http = new HttpClient(new Handler(async (message, ct) =>
        {
            Assert.Equal(HttpMethod.Post, message.Method);
            Assert.Equal(path, message.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer dummy", message.Headers.Authorization?.ToString());
            var json = await message.Content!.ReadAsStringAsync(ct);
            Assert.DoesNotContain("dummy", json);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            Assert.False(root.GetProperty("store").GetBoolean());
            var format = chat ? root.GetProperty("response_format") : root.GetProperty("text").GetProperty("format");
            Assert.Equal("json_schema", format.GetProperty("type").GetString());
            var config = chat ? format.GetProperty("json_schema") : format;
            Assert.True(config.GetProperty("strict").GetBoolean());
            var schema = config.GetProperty("schema");
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
            Assert.Equal("action_id", schema.GetProperty("required")[0].GetString());
            var input = chat ? root.GetProperty("messages")[1].GetProperty("content") : root.GetProperty("input");
            using var state = JsonDocument.Parse(input.GetString()!);
            Assert.Equal("Self", state.RootElement.GetProperty("table").GetProperty("landlord").GetString());
            Assert.Equal(2, state.RootElement.GetProperty("legalMoves")[1].GetProperty("id").GetInt32());
            request.LegalMoves[0][0] = "3";
            return chat ? Chat("""{"action_id":1}""") : Responses("""{"action_id":2}""");
        }));
        var client = new CloudDecisionClient(http, new Uri(url), protocol, "test");
        var result = await client.DecideAsync(request, "dummy", TimeSpan.FromSeconds(5));
        Assert.Equal(request.Id, result.RequestId);
        if (chat) Assert.Equal(new[] { "2", "2" }, result.Cards);
        else Assert.Empty(result.Cards);
    }

    [Theory]
    [InlineData("""{"action_id":0}""")]
    [InlineData("""{"action_id":3}""")]
    [InlineData("""{"action_id":"1"}""")]
    [InlineData("""{"action_id":1,"action_id":2}""")]
    [InlineData("""{"action_id":1,"extra":true}""")]
    [InlineData("not JSON")]
    public async Task RejectsInvalidDecisions(string text)
    {
        await Reject(CloudProtocol.ChatCompletions, Chat(text));
        await Reject(CloudProtocol.Responses, Responses(text));
    }

    [Fact]
    public async Task RejectsIncompleteOrRefusedEvenWithValidLookingText()
    {
        const string text = """{"action_id":1}""";
        await Reject(CloudProtocol.ChatCompletions, Chat(text, "length"));
        await Reject(CloudProtocol.ChatCompletions, Chat(text, refusal: "refused"));
        await Reject(CloudProtocol.Responses, Responses(text, "incomplete"));
        await Reject(CloudProtocol.Responses, Responses(text, type: "refusal"));
    }

    private static async Task Reject(CloudProtocol protocol, HttpResponseMessage response)
    {
        using var http = new HttpClient(new Handler((_, _) => Task.FromResult(response)));
        var client = new CloudDecisionClient(http, new Uri("https://example.invalid"), protocol, "test");
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DecideAsync(Sample(), null, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task RespectsDeadlineAndCallerCancellation()
    {
        using var http = new HttpClient(new Handler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        var client = new CloudDecisionClient(http, new Uri("https://example.invalid"), CloudProtocol.Responses, "test");
        await Assert.ThrowsAsync<TimeoutException>(() => client.DecideAsync(Sample(), null, TimeSpan.FromMilliseconds(40)));
        using var cancel = new CancellationTokenSource();
        var pending = client.DecideAsync(Sample(), null, TimeSpan.FromSeconds(5), cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }
}
