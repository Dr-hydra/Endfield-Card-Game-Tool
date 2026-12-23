// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;
using static Endfield.CardGame.Core.Cards;

namespace Endfield.CardGame.Tests;

public class ExecutionTests
{
    internal static Observation See(Position p, long id, Cards selected = default)
    {
        var left = selected;
        var slots = new List<CardSlot>();
        foreach (var r in p.Hand.Ranks(true))
        {
            bool up = left[r] > 0;
            if (up) left -= Of(r);
            var center = new PointF(.22 + slots.Count * .023, up ? .61 : .64);
            slots.Add(new(r,up,center,center,.94));
        }
        Desk[] desk = new Desk[3];
        if (p.Leader is { } s)
        {
            desk[(int)s] = new(DeskKind.Cards,p.ToBeat,.9);
            if (p.Passes > 0) desk[(int)s.Next()] = new(DeskKind.Pass,default,.9);
        }
        return new(id,TimeSpan.FromMilliseconds(90*id),Stage.Playing)
        {
            Landlord = p.Landlord, Bottom = p.Start.Bottom, Hand = p.Hand, Slots = slots.ToArray(),
            Counts = p.Counts, Desks = desk, Clock = p.Active, Seconds = 18, Confidence = .9,
            PlayVisible = p.Active == Seat.Self, PlayLit = !selected.Empty,
            PlayPoint = new(.87,.91), PassPoint = new(.10,.91),
            Pass = p.Leader.HasValue ? PassButton.Skip : PassButton.Absent
        };
    }

    private static TurnExecution Plan(Position p, string move) =>
        new(p, new(p.Version, p.Legal().Single(m => m.Cards == Parse(move)), "test", default));

    [Theory]
    [InlineData("334455")]
    [InlineData("QQQ4")]
    [InlineData("SJ")]
    [InlineData("9988", true)]
    public void SelectOneAtATimeAndSubmitOnlyOnce(string chosen, bool invalid = false)
    {
        var game = DealTests.Sample();
        var p = game.Current;
        if (invalid)
        {
            Assert.Throws<InvalidOperationException>(() => new TurnExecution(p,
                new(p.Version,new(Parse(chosen),Kind.Pairs,6,2),"test", default)));
            return;
        }
        var tx = Plan(p, chosen);
        Cards picked = default;
        long frame = 1;
        while (picked != Parse(chosen))
        {
            var o = See(p,frame++,picked);
            var click = tx.Next(o,p,true,true)!.Value;
            Assert.Equal(CommandKind.Pick, click.Kind);
            var slot = o.Slots.Single(s => s.Click == click.Point);
            Assert.False(slot.Raised);
            Assert.Null(tx.Next(o,p,true,true));
            Assert.Null(tx.Next(See(p,frame++,picked),p,true,true));
            Assert.Null(tx.Next(See(p,frame++,picked) with { Hand = null, Slots = [] },p,false,true));
            picked += Of(slot.Rank);
            Assert.Null(tx.Next(See(p,frame++,picked),p,false,true));
        }
        Assert.Equal(CommandKind.Submit, tx.Next(See(p,frame++,picked),p,true,true)!.Value.Kind);
        for (int n = 0; n < 4; n++) Assert.Null(tx.Next(See(p,frame++,picked),p,true,true));
        Assert.Empty(game.Current.History);
        game.Commit(Seat.Self,picked,default,Evidence.Simulation);
        Assert.Null(tx.Next(See(game.Current,frame++),game.Current,false,true));
        Assert.True(tx.Done);
        Assert.Null(tx.Fault);
    }

    [Theory]
    [InlineData("8888", "8888", true)]
    [InlineData("108888", "8888", false)]
    [InlineData("BJSJ3", "BJSJ", true)]
    [InlineData("9876543", "98765", true)]
    public void AnimationDoesNotResubmitOrDoubleCount(string handText, string moveText, bool readableHand)
    {
        var hand = Parse(handText);
        var move = Parse(moveText);
        bool finalBomb = handText == "8888";
        var start = new DealStart(Seat.Self,hand,Parse("AK10"),new(hand.Count,11,8),Seat.Self,
            finalBomb ? new Play(Seat.Left,["Q"]) : null,Full:false,Passes:finalBomb ? 1 : 0);
        var tracker = new Tracker();
        tracker.Revise(start,[]);
        var before = tracker.Current!;
        var tx = Plan(before,moveText);
        long id = 0;
        Cards picked = default;
        while (picked != move)
        {
            var click = tx.Next(See(before,++id,picked),before,true,true);
            Assert.Equal(CommandKind.Pick,click?.Kind);
            picked += Of(click!.Value.Rank!.Value);
        }
        Assert.Equal(CommandKind.Submit,tx.Next(See(before,++id,picked),before,true,true)?.Kind);
        // Both logged 8888 plays took about 2.83 s to expose the full desk.
        for (int i=1;i<=35;i++)
        {
            var o = See(before,++id) with
            {
                Hand = readableHand || i >= 31 ? hand - move : null,
                Counts = new(hand.Count-move.Count,11,8), Clock = null, PlayVisible = false,
                Pass = PassButton.Absent
            };
            o.Desks[0] = i >= 31 ? new(DeskKind.Cards,move,.95) : new(DeskKind.Unclear);
            tracker.Push(o);
            Assert.Null(tx.Next(o,tracker.Current,tracker.Ready,true));
            Assert.Null(tx.Fault);
            if (i == 25) Assert.Equal(readableHand,tx.Done);
        }
        Assert.True(tx.Done);
        var turn = Assert.Single(tracker.Current!.History);
        Assert.Equal(move,turn.Cards);
        Assert.Equal(readableHand ? Evidence.HandDelta : Evidence.Vision,turn.Source);
        Assert.Equal(move == hand,tracker.Current.Finished);
    }

    [Theory]
    [InlineData("manual")]
    [InlineData("covered")]
    [InlineData("wrongSeat")]
    [InlineData("unknownTimer")]
    [InlineData("shortTimer")]
    [InlineData("wrongHand")]
    [InlineData("noFocus")]
    [InlineData("lowScore")]
    [InlineData("noReply")]
    [InlineData("wrongCard")]
    public void StopWithoutBlindRetries(string situation)
    {
        var p = DealTests.Sample().Current;
        var tx = Plan(p, "334455");
        var start = See(p,1);
        var frame = situation switch
        {
            "manual" => See(p, 2, Parse("Q")),
            "covered" => start with { Stage = Stage.Covered },
            "wrongSeat" => start with { Clock = Seat.Left },
            "unknownTimer" => start with { Seconds = null },
            "shortTimer" => start with { Seconds = 2 },
            "wrongHand" => start with { Hand = Parse("QQQ") },
            "lowScore" => start with { Confidence = .2 },
            "noReply" => See(p, 30),
            "wrongCard" => See(p, 2, Parse("K")),
            _ => start
        };
        if (situation is "noReply" or "wrongCard")
            Assert.Equal(CommandKind.Pick,tx.Next(start,p,true,true)!.Value.Kind);
        Assert.Null(tx.Next(frame,p,true,situation != "noFocus"));
        Assert.NotNull(tx.Fault);
        Assert.Null(tx.Next(See(p,31),p,true,true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoMoveAndVoluntaryPassAreDifferent(bool canBeat)
    {
        var p = new Deal(new DealStart(Seat.Right, Parse("4466"), Parse("JQK"), new(4,10,10), Seat.Self,
            new Play(Seat.Right,canBeat ? ["3","3"] : ["A","A"]), false)).Current;
        var option = canBeat ? PassButton.Skip : PassButton.NoMove;
        var o = See(p,1) with { Pass = option, NoMoveBanner = !canBeat };
        var tx = Plan(p,"-");
        Assert.Equal(CommandKind.Pass, tx.Next(o,p,true,true)!.Value.Kind);
        Assert.Null(tx.Next(o with { Frame=2 },p,true,true));
        Assert.Null(tx.Next(o with { Frame=3, Time=TimeSpan.FromSeconds(4) },p,true,true));
        Assert.NotNull(tx.Fault);
        var wrong = Plan(p,"-");
        Assert.Null(wrong.Next(o with { Pass = canBeat ? PassButton.NoMove : PassButton.Skip }, p,true,true));
        Assert.NotNull(wrong.Fault);
    }

    [Fact]
    public void RepeatedFramesAndStalePassDoNotAdvanceTurn()
    {
        var t = new Tracker();
        var game = DealTests.Sample();
        var p = game.Current;
        long f = 1;
        for (;f<=4;f++) t.Push(See(p,f));
        Assert.True(t.Ready);
        game.Commit(Seat.Self, Parse("9"),default,Evidence.Simulation);
        game.Commit(Seat.Left, Parse("2"),default,Evidence.Simulation);
        game.Commit(Seat.Right, default,default,Evidence.Simulation);
        var afterNine = See(p,f) with
        {
            Clock = null, PlayVisible = false, Desks = [new(DeskKind.Cards,Parse("9"),.9), default,default],
            Counts = new(19,17,17), Hand = p.Hand - Parse("9")
        };
        for (int i = 0; i < 3; i++) t.Push(afterNine);
        Assert.Empty(t.Current!.History);
        t.Push(afterNine with { Frame=++f,Time=TimeSpan.FromSeconds(1) });
        for (int i = 0; i < 5; i++) t.Push(See(game.Current,++f) with { Time=TimeSpan.FromMilliseconds(1000+80*i) });
        Assert.Equal(3, t.Current!.History.Length);
        game.Commit(Seat.Self,Parse("SJ"),default,Evidence.Simulation);
        for (int i=0;i<4;i++)
            t.Push(See(game.Current,++f) with
            {
                Time=TimeSpan.FromMilliseconds(1500+80*i), Clock=null,
                Desks=[new(DeskKind.Cards,Parse("SJ"),.95),new(DeskKind.Pass),new(DeskKind.Pass)]
            });
        Assert.Equal(5,t.Current!.History.Length);
        Assert.Equal(Seat.Right,t.Current.Active);
    }
}
