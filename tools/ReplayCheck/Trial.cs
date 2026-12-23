// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Core;
using Endfield.CardGame.Cloud;

namespace ReplayCheck;

// Branch a responsive, in-memory table from each observed self turn. Do not
// substitute a neural choice into the recorded game's subsequent observations.
internal static class Trial
{
    public static async Task Run(IEnumerable<Observation> frames, string folder, int completedGames)
    {
        using var http = new HttpClient();
        using var policy = new Decisions(folder,http,_=>null);
        await policy.WarmUpAsync();
        await InspectMenus(frames,policy,completedGames);
        var tracker = new Tracker();
        VersionKey? last = null;
        int turns = 0, manual = 0, completed = 0;
        foreach (var frame in frames)
        {
            var p = tracker.Push(frame);
            if (!tracker.Ready || p == null || p.Version == last) continue;
            turns++;
            last = p.Version;
            if (!frame.Selected.Empty)
            {
                manual++;
                Console.WriteLine($"MANUAL {frame.Time.TotalSeconds:F2}: {frame.Selected} already selected");
                continue;
            }
            await Simulate(policy, p,frame);
            completed++;
        }
        Console.WriteLine($"Simulated turns {completed}/{turns}, manual {manual}, physical input disabled");
    }

    private static async Task InspectMenus(IEnumerable<Observation> frames, Decisions policy, int games)
    {
        // Follow the recorded player's decisions during play. Run AI bidding and
        // menu navigation against actual pixels, recording intents only.
        var options = new DecisionOptions(false,new("","",CloudProtocol.Responses));
        using var flow = new Assistant(policy,false);
        flow.StartSeries(games);
        int clicks = 0;
        TimeSpan? matchSent = null;
        bool waitingForRecordedQueue = false;
        foreach (var o in frames)
        {
            string? Output(ClickIntent intent)
            {
                if (intent.Kind is CommandKind.Pick or CommandKind.Submit or CommandKind.Pass)
                    throw new InvalidOperationException("Unexpected input during passive playback");
                if (intent.Kind == CommandKind.Match)
                {
                    if (matchSent.HasValue) throw new InvalidOperationException("Duplicate matchmaking intent");
                    matchSent = o.Time;
                }
                Console.WriteLine($"FLOW {o.Time.TotalSeconds:F2} {intent.Kind} #{intent.Attempt} @ {intent.Point.X:F3},{intent.Point.Y:F3}");
                clicks++;
                return null;
            }
            var result = flow.Observe(o,options,true,Output,suppressDecisions:true);
            if (result.BidDecision is { } b)
                Console.WriteLine($"AUCTION {o.Time.TotalSeconds:F2} {(b.Auction.Rebid?"rebid":"initial")} " +
                    $"visible={string.Join(',',b.Auction.Previous)} encoded={string.Join(',',b.ModelPrior!)} choice={b.ModelBid}");
            if (o.Entry == Entry.Matching || o.Stage == Stage.Dealing)
            {
                matchSent = null;
                if (waitingForRecordedQueue)
                {
                    Console.WriteLine($"FLOW {o.Time.TotalSeconds:F2} recorded queue visible, explicit resume");
                    waitingForRecordedQueue = false;
                    flow.Resume();
                    continue;
                }
            }
            if (result.Paused)
            {
                // In the long clip the player waits several seconds on the ready
                // page. A simulated click cannot advance a recording. Require a
                // real queue transition before resuming this branch.
                if (waitingForRecordedQueue) continue;
                if (o.Entry == Entry.Match && matchSent is { } sent &&
                    (o.Time - sent).TotalMilliseconds is >= 2400 and < 2650 &&
                    result.Alert == "页面未切换，请检查匹配状态后恢复")
                {
                    waitingForRecordedQueue = true;
                    Console.WriteLine($"FLOW {o.Time.TotalSeconds:F2} recorded match page timeout");
                    continue;
                }
                // The reference recording manually exits two unfinished games.
                // Model an explicit resume at the activity home page in those cases.
                if (o.Entry != Entry.Home || result.Alert != "本局未见结算，已暂停。恢复后继续剩余局数")
                    throw new InvalidOperationException($"{o.Time} {result.Alert}");
                Console.WriteLine($"FLOW {o.Time.TotalSeconds:F2} manual exit; resume at {flow.Series?.Finished}");
                flow.Resume();
            }
            if (result.Busy) await Task.Delay(45);
        }
        if (waitingForRecordedQueue || flow.Automatic || flow.Series?.Finished != games)
            throw new InvalidOperationException("Series did not stop at the expected settlement");
        Console.WriteLine($"FLOW {clicks} menu/bid intents, {flow.Series?.Finished} completed");
    }

    private static async Task Simulate(Decisions engine, Position p, Observation first)
    {
        using var controller = new Assistant(engine,false);
        controller.Correct(p.Start,p.History);
        controller.SetAutomatic(true);
        var options = new DecisionOptions(false,new("","",CloudProtocol.Responses));
        var o = first;
        int picks = 0;
        Cards? submitted = null;
        TimeSpan? elapsed = null;
        for (int i=0;i<500;i++)
        {
            string? Output(ClickIntent intent)
            {
                if (submitted.HasValue) throw new InvalidOperationException("Repeated submission");
                if (intent.Kind == CommandKind.Pick)
                {
                    int index = Array.FindIndex(o.Slots, s => s.Click == intent.Point);
                    if (index == -1 || o.Slots[index].Raised || o.Slots[index].Rank != intent.Rank)
                        throw new InvalidOperationException("Invalid target");
                    var slots = o.Slots.ToArray();
                    slots[index] = slots[index] with { Raised=true };
                    o = o with { Slots=slots, PlayLit=p.Legal().Any(m => !m.Cards.Empty && m.Cards ==
                        Cards.From(slots.Where(s=>s.Raised).Select(s=>s.Rank))) };
                    picks++;
                }
                else
                {
                    bool pass = intent.Kind == CommandKind.Pass;
                    if (pass != o.Selected.Empty || intent.Point != (pass ? first.PassPoint : first.PlayPoint) ||
                        !p.Legal().Any(m=>m.Cards == o.Selected)) throw new InvalidOperationException("Invalid action");
                    submitted = o.Selected;
                    var desk = o.Desks.ToArray();
                    desk[0] = new(pass ? DeskKind.Pass : DeskKind.Cards, submitted.Value, .98);
                    o = o with
                    {
                        Hand=p.Hand-submitted.Value, Counts=p.Counts with { Self=p.Hand.Count-picks },
                        Desks=desk, Clock=null, PlayVisible=false, PlayLit=false, Pass=PassButton.Absent,
                        Slots=o.Slots.Where(s=>!s.Raised).ToArray()
                    };
                }
                return null;
            }
            var snapshot = controller.Observe(o,options,true,Output);
            elapsed ??= snapshot.Suggestion?.Elapsed;
            if (snapshot.Paused) throw new InvalidOperationException($"Turn {first.Time}: {snapshot.Alert}");
            if (submitted.HasValue && snapshot.Position!.History.Length == p.History.Length+1)
            {
                if (snapshot.Position.History.Last().Cards != submitted.Value)
                    throw new InvalidOperationException("Commit failed");
                Console.WriteLine($"TRIAL {first.Time.TotalSeconds:F2} {submitted.Value.Display()} | {picks} picks + 1 submit | decision {elapsed?.TotalMilliseconds:F1} ms");
                return;
            }
            if (snapshot.Busy) await Task.Delay(3);
            o = o with { Frame=o.Frame+1,Time=o.Time+TimeSpan.FromMilliseconds(85) };
        }
        throw new TimeoutException("No feedback");
    }
}
