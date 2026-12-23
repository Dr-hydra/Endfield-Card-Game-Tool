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
