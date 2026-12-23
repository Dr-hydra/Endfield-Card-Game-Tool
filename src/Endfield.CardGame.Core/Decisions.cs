// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Cloud;
using System.Diagnostics;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame.Core;

public sealed record CloudOptions(string Endpoint, string Model, CloudProtocol Protocol, int TimeoutMs = 3500);
// Raw logits are diagnostic model outputs, not calibrated probabilities.
public sealed record BidDecision(Auction Auction, bool Take, string Engine, int[]? ModelPrior = null,
    int[]? LegalBids = null, float[]? Logits = null, int? ModelBid = null);

public sealed record DecisionOptions(bool Cloud, CloudOptions Remote, double ReserveSeconds = 2)
{
    public int MinDelayMs { get; init; } = 500;
    public int MaxDelayMs { get; init; } = 1500;

    public int SampleDelay()
    {
        int min = Math.Max(0,MinDelayMs), max = Math.Max(min,MaxDelayMs);
        return (int)Random.Shared.NextInt64(min,(long)max+1);
    }
}

public sealed class Decisions(string modelFolder, HttpClient http, Func<CloudOptions, string?> credential) : IDisposable
{
    private HyperDouPolicy? _local;
    private readonly object _sync = new();
    private bool _disposed;

    public async Task<Selection> PickAsync(Position p, DecisionOptions options, TimeSpan? remaining, CancellationToken cancel)
    {
        var start = Stopwatch.GetTimestamp();
        var moves = p.Legal();
        if (moves.Length == 0) throw new InvalidOperationException(Tr("当前无法出牌。", "Cannot play right now."));
        if (moves.Length == 1) return new(p.Version, moves[0], Tr("唯一可选", "Only legal move"), TimeSpan.Zero);

        Move move;
        string engine;
        if (options.Cloud)
        {
            var remote = options.Remote;
            var request = new DecisionRequest(Guid.NewGuid(), p.PublicView(), moves.Select(m => m.Cards.Tokens()).ToArray());
            var budget = TimeSpan.FromMilliseconds(remote.TimeoutMs);
            if (remaining.HasValue)
            {
                var available = remaining.Value - TimeSpan.FromMilliseconds(
                    TurnExecution.BudgetMs(moves.Max(m => m.Cards.Count), options.ReserveSeconds));
                if (available < budget) budget = available;
            }
            var answer = await Client(remote).DecideAsync(request, credential(remote), budget, cancel).ConfigureAwait(false);
            if (answer.RequestId != request.Id) throw new InvalidDataException(Tr("决策已过期。", "Decision expired."));
            move = moves[answer.ActionId - 1];
            engine = remote.Model;
        }
        else
        {
            lock (_sync)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                cancel.ThrowIfCancellationRequested();
                _local ??= Load();
                move = _local.Choose(p, moves, cancel);
                engine = _local.Name;
            }
        }
        cancel.ThrowIfCancellationRequested();
        if (!moves.Contains(move)) throw new InvalidDataException(Tr("无法匹配当前合法动作。", "No matching legal move."));
        return new(p.Version, move, engine, Stopwatch.GetElapsedTime(start));
    }

    // Loading the CPU session is expensive. Start on connection, before the first turn.
    // A cold-start error is reported on demand by PickAsync, so it never blocks cloud play.
    public Task WarmUpAsync() => Task.Run(() =>
    {
        lock (_sync)
        {
            if (_disposed || _local != null) return;
            try { _local = Load(); }
            catch (Exception ex) when (ex is FileNotFoundException or InvalidDataException) { }
        }
    });

    public async Task<BidDecision> BidAsync(Auction bid, DecisionOptions options, int seconds, CancellationToken token)
    {
        if (bid.Hand.Count != 17) throw new InvalidOperationException(Tr("争夺手牌不完整", "Incomplete bidding hand"));
        if (options.Cloud)
        {
            var remote = options.Remote;
            var budget = TimeSpan.FromMilliseconds(Math.Min(remote.TimeoutMs, (seconds - options.ReserveSeconds)*1000 - 400));
            bool take = await Client(remote).BidAsync(bid.Hand.Tokens(),bid.Previous,credential(remote),budget,token,bid.Rebid).ConfigureAwait(false);
            return new(bid,take,"Cloud");
        }
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed,this);
            token.ThrowIfCancellationRequested();
            return (_local ??= Load()).Bid(bid);
        }
    }

    private HyperDouPolicy Load()
    {
        try
        {
            var file = Path.Combine(modelFolder, "hyperdou.onnx");
            if (File.Exists(file)) return new HyperDouPolicy(file);
        }
        catch (Exception ex) { throw new InvalidDataException(Tr("本地模型无法载入，请修复安装。", "Cannot load the local model. Repair the installation."), ex); }
        throw new FileNotFoundException(Tr("未找到本地模型，请修复安装。", "Local model missing. Repair the installation."));
    }

    private CloudDecisionClient Client(CloudOptions remote)
    {
        if (!Uri.TryCreate(remote.Endpoint.Trim(), UriKind.Absolute, out var url) ||
            url.Scheme is not ("https" or "http") || !string.IsNullOrEmpty(url.UserInfo) ||
            string.IsNullOrWhiteSpace(remote.Model))
            throw new InvalidOperationException(Tr("请在设置中填写服务地址和模型名。", "Enter the API endpoint and model in Settings."));
        return new(http, url, remote.Protocol, remote.Model.Trim());
    }

    public async Task TestAsync(CloudOptions remote, string? apiKey, CancellationToken cancel)
    {
        var sample = new TableView(Seat.Self, ["BJ", "2", "2", "A", "K", "K"], ["2", "BJ", "K"],
            new(6,14,15), new(Seat.Right, ["A","A"]), [], false);
        await Client(remote).DecideAsync(new(Guid.NewGuid(), sample, [["2","2"],[]]), apiKey,
            TimeSpan.FromMilliseconds(remote.TimeoutMs), cancel);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
            _local?.Dispose();
        }
    }
}
