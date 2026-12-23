// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.Json;
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;

namespace ReplayCheck;

public static class Report
{
    // All frames have already been decoded and tracked before reading labels.
    public static void Samples(List<Observation> frames, string file, string firstId)
    {
        if (firstId == "_") return;
        using var json = JsonDocument.Parse(File.ReadAllBytes(file));
        var game = json.RootElement.GetProperty("games").EnumerateArray().Single(g => g.GetProperty("id").GetString() == firstId);
        var metrics = new Dictionary<string, int[]>();
        Observation Frame(double at) => frames.MinBy(o => Math.Abs(o.Time.TotalSeconds - at))!;
        void Count(string name, Observation o, bool? correct)
        {
            if (!metrics.TryGetValue(name, out var counts)) metrics[name] = counts = new int[3];
            counts[correct switch { true => 0, false => 1, null => 2 }]++;
            if (correct != true)
                Console.WriteLine($"  {(correct.HasValue ? "incorrect" : "unknown")} {name} @ {o.Time.TotalSeconds:F3}, {o.Hand} / {o.Counts} / {string.Join(' ',o.Desks)} / {o.Pass} {o.PlayLit} {o.Selected}");
        }
        static Cards Read(JsonElement a) => a.ValueKind == JsonValueKind.String ? default :
            Cards.Parse(string.Join(' ', a.EnumerateArray().Select(x => x.GetString())));
        var landlord = Enum.Parse<Seat>(game.GetProperty("landlord").GetString()!,true);
        var bottom = Read(game.GetProperty("bottom"));
        var deal = new Deal(DealStart.New(landlord, Read(game.GetProperty("selfHandAtStart")),bottom));
        void Compare(Observation o)
        {
            var p = deal.Current;
            Count("role",o,o.Landlord == null ? null : o.Landlord == landlord);
            Count("bottom",o,o.Bottom == null ? null : o.Bottom == bottom);
            Count("hand",o,o.Hand == null ? null : o.Hand == p.Hand);
            foreach (var seat in Enum.GetValues<Seat>())
                Count("count",o,o.Counts.Get(seat) < 0 ? null : o.Counts.Get(seat) == p.Counts.Get(seat));
        }
        Compare(Frame(game.GetProperty("startSampleSec").GetDouble()));
        foreach (var item in game.GetProperty("events").EnumerateArray())
        {
            var o = Frame(item[0].GetDouble());
            var seat = Enum.Parse<Seat>(item[1].GetString()!,true);
            var move = Read(item[2]);
            deal.Commit(seat,move,o.Time,Evidence.Simulation);
            Compare(o);
            var desk = o.At(seat);
            Count("desk",o, !desk.HasMove ? null : desk.Cards == move);
        }
        if (game.TryGetProperty("coveredSamples", out var covered))
            foreach (var sample in covered.EnumerateArray())
            {
                var o = Frame(sample.GetDouble());
                if (o.Stage != Stage.Covered || o.Hand != null || o.Slots.Length != 0)
                    throw new InvalidDataException($"Expected an obscured hand at {o.Time.TotalSeconds:F3}");
            }
        if (game.TryGetProperty("buttons",out var controls))
            foreach (var b in controls.EnumerateArray())
            {
                var o = Frame(b[0].GetDouble());
                var pass = Enum.Parse<PassButton>(b[1].GetString()!);
                Count("pass",o,!o.PlayVisible ? null : o.Pass == pass && o.NoMoveBanner == (pass == PassButton.NoMove));
                Count("play",o,!o.PlayVisible ? null : o.PlayLit == b[2].GetBoolean());
                Count("raised",o,o.Hand == null ? null : o.Selected == Cards.Parse(b[3].GetString()!));
            }
        foreach (var (field,counts) in metrics)
            Console.WriteLine($"{field} correct={counts[0]} wrong={counts[1]} unknown={counts[2]} n={counts.Sum()}");
    }
}
