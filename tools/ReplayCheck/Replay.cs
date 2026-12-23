// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics;
using System.Text.Json;
using Endfield.CardGame.Core;
using Endfield.CardGame.Vision;
using Endfield.CardGame.Cloud;
using OpenCvSharp;

namespace ReplayCheck;

public static class Replay
{
    public static List<Position> Run(string path, double fps = 12, int width = 0, double start = 0, double stop = double.MaxValue, List<Observation>? frames = null)
    {
        using var source = new VideoReader(path);
        var tracker = new Endfield.CardGame.Core.Tracker();
        var reader = new Recognizer();
        var layout = new Layout();
        if (start > 0) source.Seek(TimeSpan.FromSeconds(start));
        long seq = 0;
        List<Position> results = [];
        List<double> latency = [];
        string? lastWarning = null;
        VersionKey? previous = null, offered = null;
        int ready = 0;
        for (var at = start; at < stop; at += 1 / fps)
        {
            using var raw = source.Read(TimeSpan.FromSeconds(at));
            if (raw == null) break;
            using var small = width > 0 ? raw.Resize(new Size(width,width*9/16),0,0,InterpolationFlags.Area) : null;
            var before = Stopwatch.GetTimestamp();
            var o = reader.Read(small ?? raw, ++seq, source.Time, layout);
            frames?.Add(o);
            var p = tracker.Push(o);
            latency.Add(Stopwatch.GetElapsedTime(before).TotalMilliseconds);
            if (tracker.Warning != null && lastWarning != tracker.Warning)
                Console.WriteLine($"{at:F2} !! {tracker.Warning} {o.Hand}, {o.Counts} [{string.Join(", ",o.Desks)}]");
            lastWarning = tracker.Warning;
            if (p is null) continue;
            if (p.Version != previous)
            {
                if (previous?.Id != p.Version.Id)
                {
                    Console.WriteLine($"{at:F2} start {p.Landlord} {p.Hand} bottom={p.Start.Bottom} full={p.Full}");
                    results.Add(p);
                }
                results[^1] = p;
                if (p.History.LastOrDefault() is { } turn)
                    Console.WriteLine($"{at:F2} #{turn.Number} {turn.Seat} {turn.Cards.Display("")} ({turn.Remaining}) {turn.Source} {p.Won}");
                previous = p.Version;
            }
            if (offered != p.Version && tracker.Ready)
            {
                Console.WriteLine($"{at:F2} ready {o.Seconds}s {o.Pass} +{o.Selected}");
                offered = p.Version;
                ready++;
            }
        }
        latency.Sort();
        if (seq > 0)
            Console.WriteLine($"Frames {seq}, ready {ready}, scan ms p50={latency[latency.Count/2]:F2} p95={latency[(int)(latency.Count*.95)]:F2}");
        return results;
    }

    public static void Check(List<Position> games, string file, string[] expected)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        if (expected.Length != games.Count) throw new InvalidDataException($"Found {games.Count} games, expected {expected.Length}");
        foreach (var (p,id) in games.Zip(expected))
        {
            if (id == "_") continue;
            var data = doc.RootElement.GetProperty("games").EnumerateArray().Single(g => g.GetProperty("id").GetString() == id);
            var events = data.GetProperty("events");
            Cards ReadCards(JsonElement a) => a.ValueKind == JsonValueKind.String ? default :
                Cards.Parse(string.Join(' ', a.EnumerateArray().Select(x => x.GetString())));
            if (!p.Full || p.Landlord.ToString().ToLowerInvariant() != data.GetProperty("landlord").GetString() ||
                p.Start.Hand != ReadCards(data.GetProperty("selfHandAtStart")) || p.Start.Bottom != ReadCards(data.GetProperty("bottom")))
                throw new InvalidDataException("Initial deal mismatch " + id);
            for (int i = 0; i < p.History.Length; i++)
            {
                var t = p.History[i];
                if (t.Seat.ToString().ToLowerInvariant() != events[i][1].GetString() ||
                    t.Cards != ReadCards(events[i][2]) || t.Remaining != events[i][3].GetInt32())
                    throw new InvalidDataException($"Game {id} turn {i+1} mismatch");
            }
            if (p.History.Length != events.GetArrayLength() || p.Won != data.GetProperty("selfWon").GetBoolean() ||
                !new[] { p.Counts.Self,p.Counts.Left,p.Counts.Right }.SequenceEqual(data.GetProperty("remainingAtEnd").EnumerateArray().Select(n => n.GetInt32())))
                throw new InvalidDataException($"Result mismatch {id}: {p.History.Length}/{events.GetArrayLength()}");
            Console.WriteLine($"PASS {id}: {p.History.Length} events");
        }
    }
}
