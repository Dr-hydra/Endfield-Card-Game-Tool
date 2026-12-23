// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics;
using System.Text.Json;
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;

namespace ReplayCheck;

public static class PolicyCheck
{
    // A paired deal keeps the cards and reverses which team each engine controls.
    // Also run two pairs with a fixed partner to exercise individual farmer play.
    public static void Run(string folder, int deals, string? save)
    {
        using ILocalPolicy hyper = new HyperDouPolicy(Path.Combine(folder, "hyperdou.onnx"));
        using ILocalPolicy dou = new DouZeroPolicy(folder);
        using var output = save == null ? null : File.CreateText(save);
        var rand = new Random(122312);
        var latencies = new Dictionary<string, List<double>>();
        int[] wins = new int[6];
        for (int deal = 0; deal < deals; ++deal)
        {
            var deck = Cards.Deck.Ranks().ToArray();
            rand.Shuffle(deck);
            var bottom = Cards.From(deck[51..]);
            Cards[] initial = [Cards.From(deck[..17]) + bottom, Cards.From(deck[17..34]), Cards.From(deck[34..51])];
            for (int variant = 0; variant < wins.Length; variant++)
            {
                ILocalPolicy[] players = variant switch
                {
                    0 => [hyper, dou, dou], 1 => [dou, hyper, hyper],
                    2 => [dou, hyper, dou], 3 => [dou, dou, hyper],
                    4 => [hyper, dou, hyper], _ => [hyper, hyper, dou]
                };
                var views = initial.Select((h, i) => new Deal(DealStart.New((Seat)((3 - i) % 3), h, bottom))).ToArray();
                for (int n = 0; ; n++)
                {
                    int index = n % 3;
                    var pos = views[index].Current;
                    var legal = pos.Legal();
                    var engine = players[index];
                    var now = Stopwatch.GetTimestamp();
                    var selected = legal.Length == 1 ? legal[0] : engine.Choose(pos, legal, CancellationToken.None);
                    var ms = Stopwatch.GetElapsedTime(now).TotalMilliseconds;
                    if (legal.Length > 1)
                    {
                        var key = $"{engine.Name} / {index}";
                        if (!latencies.TryGetValue(key, out var times)) latencies[key] = times = [];
                        times.Add(ms);
                    }
                    if (!legal.Contains(selected)) throw new InvalidOperationException("Illegal move");
                    for (int i = 0; i < 3; i++)
                    {
                        var state = views[i].Current;
                        views[i].Commit(state.Active, selected.Cards, TimeSpan.FromSeconds(n), Evidence.Simulation);
                    }
                    if (views[index].Current.Finished)
                    {
                        if (views[0].Current.Won == (variant is 0 or 4 or 5)) wins[variant]++;
                        output?.WriteLine(JsonSerializer.Serialize(new
                        {
                            deck, players = players.Select(x => x.Name),
                            turns = views[0].Current.History.Select(t => t.Cards.Ranks())
                        }));
                        break;
                    }
                }
            }
            if ((deal+1) % 10 == 0) Console.WriteLine($"Deals {deal+1}, HyperDou wins by assignment: {string.Join(", ", wins)}");
        }
        Console.WriteLine($"Matched games {2 * deals}, HyperDou wins {wins[0] + wins[1]}. Solo farmer comparisons {string.Join(", ", wins[2..])}.");
        foreach (var (key, times) in latencies)
        {
            times.Sort();
            Console.WriteLine($"{key} n={times.Count} ms p50={times[times.Count / 2]:0.00} p95={times[(int)(times.Count*0.95)]:0.00}");
        }
    }
}
