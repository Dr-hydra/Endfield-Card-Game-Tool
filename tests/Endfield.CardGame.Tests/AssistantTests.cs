// SPDX-License-Identifier: AGPL-3.0-only
using System.Net.Http.Json;
using System.Text.Json;
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;
using static Endfield.CardGame.Tests.ExecutionTests;

namespace Endfield.CardGame.Tests;

public sealed class AssistantTests
{
    private static readonly DecisionOptions Remote = new(true, new("https://mock.invalid/", "sample", CloudProtocol.ChatCompletions));
    private static readonly DecisionOptions Local = Remote with { Cloud = false };

    [Theory]
    [InlineData("greet")]
    [InlineData("urge")]
    [InlineData("react")]
    [InlineData("turn")]
    [InlineData("focus")]
    [InlineData("masked")]
    [InlineData("disabled")]
    [InlineData("manual")]
    [InlineData("replay")]
    public void EmotesUseConfirmedPanelAndYieldToPlay(string scenario)
    {
        using var http = new HttpClient();
        using var engine = new Decisions("missing",http,_=>null);
        using var flow = new Assistant(engine,scenario == "replay");
        flow.SetAutomatic(true);
        var game = new Deal(DealStart.New(Seat.Left,DealTests.Sample().Current.Hand - Cards.Parse("433"),Cards.Parse("667")));
        var options = new EmoteOptions(scenario is not ("urge" or "react" or "disabled"),
            scenario=="urge",scenario=="react",1,100,0);
        var button = new PointF(.30,.91);
        var target = new PointF(.39,.55);
        var choice = scenario switch { "urge" => Emote.Hurry, "react" => Emote.Impressive, _ => Emote.Hello };
        var closed = new EmoteView(button);
        var top = new EmoteView(button,EmotePage.Top,new Dictionary<Emote,PointF> { [choice] = target });
        var bottom = new EmoteView(button,EmotePage.Bottom,Scroll:new(.49,.58));
        int seq = 0;
        List<ClickIntent> actions = [];
        void Feed(EmoteView? view,int frames,bool own = false,bool focus = true)
        {
            for (int i=0;i<frames;i++)
            {
                var frame = See(game.Current,++seq) with { Emotes = view };
                if (view != closed) frame = frame with { Stage=Stage.Covered, Hand=null, Slots=[],
                    Counts=frame.Counts with { Self=-1 }, PlayVisible=own, Clock=own ? null : frame.Clock };
                flow.Observe(frame,Local,focus,c=>{actions.Add(c);return null;},emotes:options);
            }
        }
        Feed(closed,2);
        if (scenario=="react") game.Commit(Seat.Left,Cards.Parse("34567"),default,Evidence.Simulation);
        if (scenario=="manual") Feed(top,10);
        else Feed(closed,8);
        if (scenario is "disabled" or "replay" or "manual")
        {
            Assert.Empty(actions);
            return;
        }
        if (scenario=="urge")
        {
            Assert.Empty(actions);
            Feed(closed,8);
        }
        Assert.Equal(CommandKind.OpenEmotes,Assert.Single(actions).Kind);
        Assert.Equal(choice,actions[0].Emote);
        Assert.True(flow.TrackingPointer);
        if (scenario=="masked")
        {
            Feed(null,24);
            Assert.Equal([CommandKind.OpenEmotes,CommandKind.CloseEmotes],actions.Select(c=>c.Kind));
            Assert.Equal(button,actions.Last().Point);
            Assert.False(flow.TrackingPointer);
            Feed(closed,20);
            Assert.False(flow.Paused);
            Assert.Equal(2,actions.Count);
            return;
        }
        if (scenario is "turn" or "focus")
        {
            Feed(top,4,scenario=="turn",scenario!="focus");
            Assert.DoesNotContain(actions,c=>c.Kind==CommandKind.SendEmote);
            if (scenario=="turn") Assert.Equal(CommandKind.CloseEmotes,actions.Last().Kind);
            else { Assert.True(flow.Paused); Assert.Single(actions); }
            return;
        }
        if (scenario=="greet")
        {
            for (int i=0;i<2;i++)
            {
                var fade = See(game.Current,++seq) with { Stage=Stage.Dealing, Landlord=null };
                var state = flow.Observe(fade,Local,true,c=>{actions.Add(c);return null;},emotes:options);
                Assert.Equal(Stage.Covered,state.Frame.Stage);
                Assert.NotNull(state.Position);
            }
            Feed(null,3);
        }
        Feed(bottom,2);
        Assert.Equal(CommandKind.ScrollUp,actions.Last().Kind);
        Feed(top,1);
        Assert.Equal(2,actions.Count);
        Feed(top,2);
        var send = Assert.Single(actions,c=>c.Kind==CommandKind.SendEmote);
        Assert.Equal(target,send.Point);
        Feed(top,8); // Closing animation must not trigger another click.
        Feed(closed,30);
        Assert.Equal(3,actions.Count);
        Assert.False(flow.TrackingPointer);
        Assert.False(flow.Paused);
    }

    private sealed class Service(Func<JsonElement, CancellationToken, Task<int>> choose) : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            using var doc = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(token));
            using var input = JsonDocument.Parse(doc.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
            int id = await choose(input.RootElement, token);
            var content = JsonSerializer.Serialize(new { action_id = id });
            return new() { Content = JsonContent.Create(new { choices = new[] {
                new { finish_reason = "stop", message = new { role="assistant", content } } } }) };
        }
    }

    private static Cards Read(JsonElement value) => value.ValueKind == JsonValueKind.String ? default :
        Cards.Parse(string.Join(' ',value.EnumerateArray().Select(x => x.GetString())));

    // The handler returns the recorded player's choice. The controller sees only
    // simulated screen observations. A click must pick an exposed, unraised slot.
    [Theory]
    [InlineData(0, 9, 20)]
    [InlineData(1, 5, 0)]
    public async Task ResponsiveTableCompletesEveryTurn(int index,int selfTurns,int picks)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"games.json")));
        var data = json.RootElement.GetProperty("games")[index];
        var events = data.GetProperty("events");
        var game = new Deal(DealStart.New(Enum.Parse<Seat>(data.GetProperty("landlord").GetString()!,true),
            Read(data.GetProperty("selfHandAtStart")),Read(data.GetProperty("bottom"))));
        var mock = new Service((input, _) =>
        {
            var expected = Read(events[input.GetProperty("table").GetProperty("history").GetArrayLength()][2]);
            var move = input.GetProperty("legalMoves").EnumerateArray().Single(m => Read(m.GetProperty("cards")) == expected);
            return Task.FromResult(move.GetProperty("id").GetInt32());
        });
        using var http = new HttpClient(mock);
        using var ai = new Decisions("missing", http, _ => null);
        using var assistant = new Assistant(ai,false);
        assistant.SetAutomatic(true);
        int seq=0, clicks=0, submissions=0;
        string? Unexpected(ClickIntent intent) => throw new InvalidOperationException($"unexpected {intent.Kind}");
        var init = See(game.Current,++seq) with { Stage=Stage.Bidding };
        assistant.Observe(init, Remote, true, Unexpected);
        Assert.True(assistant.Automatic);
        for (int i=0;i<2;i++)
            assistant.Observe(See(game.Current,++seq) with { Clock=null, PlayVisible=false },Remote,true,Unexpected);

        foreach (var item in events.EnumerateArray())
        {
            var before = game.Current;
            var move = Read(item[2]);
            if (before.Active == Seat.Self)
            {
                Cards selected = default;
                bool submitted = false;
                for (int step=0;step<500 && !submitted;step++)
                {
                    var frame = See(before,++seq,selected);
                    if (move.Empty && before.Legal().Length==1)
                        frame = frame with { Pass = PassButton.NoMove, NoMoveBanner=true };
                    string? OnClick(ClickIntent click)
                    {
                        if (click.Kind == CommandKind.Pick)
                        {
                            var slot = Assert.Single(frame.Slots,s => s.Click==click.Point);
                            Assert.False(slot.Raised);
                            Assert.Equal(slot.Rank,click.Rank);
                            selected += Cards.Of(slot.Rank);
                            Assert.True(move.Contains(selected));
                            clicks++;
                        }
                        else
                        {
                            Assert.Equal(move,selected);
                            Assert.Equal(move.Empty ? CommandKind.Pass : CommandKind.Submit, click.Kind);
                            Assert.Equal(move.Empty ? frame.PassPoint : frame.PlayPoint,click.Point);
                            submissions++;
                            submitted = true;
                        }
                        return null;
                    }
                    var status = assistant.Observe(frame,Remote,true,OnClick);
                    Assert.False(status.Paused,status.Alert);
                    if (status.Busy) await Task.Delay(2);
                }
                Assert.True(submitted);
                Assert.Equal(before.Hand, assistant.Position!.Hand);
            }
            game.Commit(before.Active,move,TimeSpan.Zero,Evidence.Simulation);
            var after = game.Current;
            for (int i=0; i<3; ++i)
            {
                var frame = See(after, ++seq) with { Clock = null, PlayVisible = false };
                frame.Desks[(int)before.Active] = new(move.Empty ? DeskKind.Pass : DeskKind.Cards,move,.94);
                assistant.Observe(frame,Remote,true,Unexpected);
            }
            Assert.Equal(after.Counts, assistant.Position!.Counts);
            Assert.Equal(after.History.Length,assistant.Position.History.Length);
        }
        Assert.Equal(picks,clicks);
        Assert.Equal(selfTurns,submissions);
        Assert.True(assistant.Position!.Finished);
        Assert.False(assistant.Automatic);
        Assert.False(assistant.Paused);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("focus")]
    [InlineData("reset")]
    [InlineData("edit")]
    [InlineData("covered")]
    [InlineData("animation")]
    [InlineData("mode")]
    public async Task LateDecisionCannotClick(string change)
    {
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allow = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mock = new Service((_,_) => { sent.TrySetResult(); return allow.Task; });
        using var http = new HttpClient(mock);
        using var engine = new Decisions("missing",http,_=>null);
        using var assistant = new Assistant(engine,false);
        var p = DealTests.Sample().Current;
        if (change == "animation")
        {
            var game = new Deal(new DealStart(Seat.Right,Cards.Parse("98765A"),Cards.Parse("AK10"),
                new(6,11,8),Seat.Right,Full:false));
            game.Commit(Seat.Right,Cards.Parse("76543"),default,Evidence.Vision);
            p = game.Current;
            assistant.Correct(p.Start,p.History);
        }
        int clicks = 0;
        string? Input(ClickIntent _) { clicks++; return null; }
        assistant.SetAutomatic(true);
        assistant.Observe(See(p,1), Remote, true, Input);
        Assert.True(assistant.Observe(See(p,2),Remote,true,Input).Busy);
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        switch (change)
        {
            case "pause": assistant.Pause(); break;
            case "focus": assistant.Observe(See(p,3),Remote,false,Input); break;
            case "reset": assistant.Reset(); break;
            case "edit": assistant.Correct(p.Start,[]); break;
            case "animation":
            case "covered": assistant.Observe(See(p,3) with { Stage=Stage.Covered },Remote,true,Input); break;
            case "mode": assistant.SetAutomatic(false); break;
        }
        allow.SetResult(1);
        await Task.Delay(10);
        if (change == "animation")
        {
            Assert.True(assistant.Automatic);
            Assert.False(assistant.Paused);
            Assert.False(assistant.Observe(See(p,4),Remote,true,Input).Ready);
            var resumed = assistant.Observe(See(p,5),Remote,true,Input);
            Assert.True(resumed.Ready && !resumed.Paused);
            Assert.True(resumed.Busy || resumed.Suggestion != null);
            Assert.Equal(0,clicks);
            return;
        }
        for (int i=4;i<9;i++) assistant.Observe(See(p,i),Local,true,Input);
        Assert.Equal(0,clicks);
        Assert.True(!assistant.Automatic || assistant.Paused);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadOnlyNeverClicks(bool replay)
    {
        var mock = new Service((_,_)=>Task.FromResult(1));
        using var http = new HttpClient(mock);
        using var engine = new Decisions("missing",http,_=>null);
        using var assistant = new Assistant(engine,replay);
        assistant.SetAutomatic(replay);
        int received = 0;
        var p = DealTests.Sample().Current;
        bool suggested = false;
        for(int i=1;i<=300 && !suggested;i++)
        {
            var state = assistant.Observe(See(p,i),Remote,true,_ => { received++; return null; });
            suggested = state.Suggestion != null;
            if (state.Busy) await Task.Delay(2);
        }
        Assert.True(suggested);
        Assert.Equal(1,mock.Calls);
        Assert.Equal(0,received);
    }

    [Fact]
    public async Task NoSilentFallbackOrLateRequest()
    {
        var mock = new Service((_,_)=>Task.FromResult(1));
        using var http = new HttpClient(mock);
        using var engine = new Decisions("missing",http,_=>null);
        var p = DealTests.Sample().Current;
        await Assert.ThrowsAsync<FileNotFoundException>(()=>engine.PickAsync(p,Local,null,default));
        await Assert.ThrowsAsync<TimeoutException>(()=>engine.PickAsync(p,Remote,TimeSpan.FromSeconds(1),default));
        Assert.Equal(0,mock.Calls);
        var choice = await engine.PickAsync(p,Remote,null,default);
        Assert.Equal(1,mock.Calls);
        Assert.Contains(choice.Move,p.Legal());
    }
    [Fact]
    public void SeriesCountsSettlementsOnlyAndNeverReplaysClicks()
    {
        using var http = new HttpClient();
        using var engine = new Decisions("missing",http,_ => null);
        using var flow = new Assistant(engine,false);
        var game = DealTests.Sample().Current;
        int seq = 0;
        List<CommandKind> actions = [];
        void Frames(Entry entry, Stage stage=Stage.Lobby)
        {
            for(int i=0;i<7;i++)
            {
                var frame = stage == Stage.Playing ? See(game,++seq) :
                    new Observation(++seq,TimeSpan.FromMilliseconds(seq*90),stage)
                    { Entry=entry,EntryPoint=new(.85,.90) };
                flow.Observe(frame,Local,true,c=>{actions.Add(c.Kind); return null;},true);
            }
        }
        flow.StartSeries(2);
        Frames(Entry.Home);
        Frames(Entry.ChooseMode);
        Frames(Entry.Match);
        Frames(Entry.Matching);
        Frames(Entry.None,Stage.Bidding);
        Frames(Entry.None,Stage.Playing);
        Frames(Entry.None,Stage.Covered);
        Assert.Equal(0,flow.Series!.Finished);
        flow.Pause();
        Frames(Entry.Again,Stage.Result);
        Assert.Equal(1,flow.Series.Finished);
        Assert.DoesNotContain(CommandKind.Again,actions);
        flow.Resume();
        Frames(Entry.Again,Stage.Result);
        Frames(Entry.Again,Stage.Result);
        Frames(Entry.None,Stage.Bidding);
        Frames(Entry.None,Stage.Playing);
        Frames(Entry.Again,Stage.Result);
        Frames(Entry.Home);
        Assert.Equal(2,flow.Series.Finished);
        Assert.False(flow.Automatic);
        Assert.Equal([CommandKind.OpenModes, CommandKind.ChooseCards, CommandKind.Match, CommandKind.Again],actions);
    }

    [Fact]
    public void SeriesWaitsForMenuFeedbackAndReplayCannotStartIt()
    {
        using var http = new HttpClient();
        using var engine = new Decisions("missing",http,_ => null);
        foreach (bool replay in new[]{false,true})
        {
            using var flow = new Assistant(engine,replay);
            flow.StartSeries(1);
            int attempts=0;
            for (int i=1;i<=75;i++)
            {
                var frame = new Observation(i,TimeSpan.FromMilliseconds(i*90),Stage.Result) { Entry=Entry.Again };
                flow.Observe(frame,Local,true,c=>{attempts++; return null;});
            }
            Assert.Equal(replay ? 0 : 1,attempts);
            Assert.Equal(!replay,flow.Paused);
            Assert.Equal(0,flow.Series?.Finished ?? 0);
        }
    }

    [Theory]
    [InlineData(1, CommandKind.Bid)]
    [InlineData(2, CommandKind.Decline)]
    public async Task BidRequiresOwnPromptAndDoesNotRepeatOnFrozenClock(int id, CommandKind choice)
    {
        var service = new Service((body,token) =>
        {
            Assert.Equal(17,body.GetProperty("hand").GetArrayLength());
            Assert.False(body.GetProperty("rebid").GetBoolean());
            Assert.Equal(1,body.GetProperty("previous")[0].GetInt32());
            Assert.False(body.TryGetProperty("bottom",out _));
            return Task.FromResult(id);
        });
        using var http = new HttpClient(service);
        using var engine = new Decisions("missing",http,_=>null);
        using var flow = new Assistant(engine,false);
        flow.SetAutomatic(true);
        var hand = Cards.Parse("2AAJ101099887765443");
        List<CommandKind> sent = [];
        for (int i=1;i<100;i++)
        {
            var o = new Observation(i,TimeSpan.FromMilliseconds(i*20),Stage.Bidding)
            {
                Hand=hand, Counts=new(17,17,17), Bid=new(hand,1,0),
                Clock = i < 6 ? Seat.Right : Seat.Self, Seconds = 14,
                PassPoint=new(.15,.91),PlayPoint=new(.85,.91)
            };
            var state = flow.Observe(o,Remote,true,c=>{sent.Add(c.Kind);return null;});
            if (i<6) Assert.Empty(sent);
            if (state.Busy) await Task.Delay(4);
        }
        Assert.Equal([choice],sent);
        Assert.Equal(1,service.Calls);
    }

    [Theory]
    [InlineData("confirmed",true)]
    [InlineData("one-frame",false)]
    [InlineData("new-hand",false)]
    [InlineData("new-deal",false)]
    public async Task RebidRequiresFreshEvidenceFromThisDeal(string situation,bool expected)
    {
        List<bool> requests=[];
        var service = new Service((body,token) =>
        {
            requests.Add(body.GetProperty("rebid").GetBoolean());
            if (requests.Count == 2)
                Assert.Equal(new[] {1,1}, body.GetProperty("previous").EnumerateArray().Select(v=>v.GetInt32()));
            return Task.FromResult(requests.Count == 1 ? 1 : 2);
        });
        using var http = new HttpClient(service);
        using var engine = new Decisions("missing",http,_=>null);
        using var flow = new Assistant(engine,false);
        flow.SetAutomatic(true);
        var hand = Cards.Parse("2AAJ101099887765443");
        List<BidDecision> decisions=[];
        List<CommandKind> clicks=[];
        int frame=0;
        async Task Observe(Seat seat, bool visible, int prior, Stage stage=Stage.Bidding)
        {
            var o = new Observation(++frame,TimeSpan.FromMilliseconds(frame*80),stage)
            {
                Hand=hand, Counts=new(17,17,17), Clock=seat, Seconds=14,
                Bid=seat==Seat.Self ? new(hand,prior,prior) : null, SelfClaimVisible=visible,
                PlayPoint=new(.85,.91),PassPoint=new(.15,.91)
            };
            var result=flow.Observe(o,Remote,true,c=>{clicks.Add(c.Kind);return null;});
            if (result.BidDecision is { } decision) decisions.Add(decision);
            if (result.Busy) await Task.Delay(3);
        }
        for (int i=0;i<100 && clicks.Count==0;i++) await Observe(Seat.Self,false,-1);
        await Observe(Seat.Left,true,-1);
        await Observe(Seat.Right,situation!="one-frame",-1);
        if (situation=="new-deal") await Observe(Seat.Left,false,-1,Stage.Dealing);
        if (situation=="new-hand") hand=Cards.Parse("AKQJJ999888776553");
        for (int i=0;i<100 && clicks.Count==1;i++) await Observe(Seat.Self,false,1);
        Assert.Equal([CommandKind.Bid,CommandKind.Decline],clicks);
        Assert.Equal([false,expected],requests);
        Assert.Equal(2,decisions.Count);
        Assert.Equal(expected,decisions[1].Auction.Rebid);
        Assert.Equal(expected ? new[]{1} : new[]{1,1},decisions[1].Auction.ModelPrior);
        Assert.Null(decisions[1].Logits);
        Assert.False(decisions[1].Take);
    }

    [Fact]
    public void MissedOpponentMoveReanchorsOnlyOnConfirmedSelfTurn()
    {
        var game = DealTests.Sample();
        var t = new Tracker();
        long seq=1;
        void Push(Position p,int count)
        {
            for (int n=0;n<count;n++) t.Push(See(p,seq++));
        }
        Push(game.Current,3);
        game.Commit(Seat.Self,Cards.Parse("3"),default,Evidence.Simulation);
        Push(game.Current,3);
        game.Commit(Seat.Left,Cards.Parse("5"),default,Evidence.Simulation);
        game.Commit(Seat.Right,Cards.Parse("6"),default,Evidence.Simulation);
        // The visible right play survives, but the left play is already gone.
        Push(game.Current,5);
        Assert.False(t.Ready);
        Assert.True(t.Current!.Full);
        Push(game.Current,16);
        Assert.True(t.Ready);
        Assert.False(t.Current!.Full);
        Assert.Null(t.Current.Outside);
        Assert.Equal(game.Current.Hand,t.Current.Hand);
        Assert.Equal(Cards.Parse("6"),t.Current.ToBeat);
        Assert.Equal(game.Current.Counts,t.Current.Counts);
    }
    [Fact]
    public void ModeSelectionWaitsForAnimationAndRetriesOnlyAnUnchangedScreen()
    {
        using var http = new HttpClient();
        using var engine = new Decisions("missing",http,_=>null);
        using var flow = new Assistant(engine,false);
        flow.StartSeries(3);
        var steps = new List<(ClickIntent Action,int At)>();
        int ms = 0;
        void Show(Entry menu, int samples)
        {
            for (int i=0;i<samples;i++)
            {
                ms += 80;
                var o = new Observation(ms,TimeSpan.FromMilliseconds(ms),Stage.Lobby)
                    {Entry=menu,EntryPoint=new(.85,.615)};
                flow.Observe(o,Local,true,intent=>
                {
                    steps.Add((intent,ms));
                    return steps.Count == 1 ? "未按下鼠标" : null;
                });
            }
        }
        Show(Entry.ChooseMode,5);
        Assert.Empty(steps);
        Show(Entry.ChooseMode,1);
        Assert.True(flow.Paused);
        flow.Resume();
        Show(Entry.ChooseMode,6);
        Assert.Equal(2,steps.Count);
        Assert.Equal(1,steps[1].Action.Attempt);
        Show(Entry.ChooseMode,7);
        Assert.Equal(3,steps.Count);
        Assert.Equal(2,steps[2].Action.Attempt);
        Assert.NotEqual(steps[1].Action.Point,steps[2].Action.Point);
        Show(Entry.Match,8);
        Show(Entry.Matching,34);
        Assert.Equal(4,steps.Count);
        Assert.Equal(CommandKind.Match,steps[3].Action.Kind);
        Assert.False(flow.Paused);
        Show(Entry.Home,6);
        int start = ms;
        Show(Entry.ChooseMode,40);
        Assert.True(flow.Paused);
        Assert.Equal([1,2,3],steps.Where(s=>s.At>start).Select(s=>s.Action.Attempt));
        Assert.InRange(steps.Last().At - start,1500,1850);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnconfirmedBidUsesTheSameDecisionAndStopsAfterThreeAttempts(bool accepted)
    {
        var service = new Service((_,_)=>Task.FromResult(1));
        using var http = new HttpClient(service);
        using var engine = new Decisions("missing",http,_=>null);
        using var flow = new Assistant(engine,false);
        flow.SetAutomatic(true);
        var hand = Cards.Parse("SJ222AK109988877653");
        List<ClickIntent> clicks = [];
        for (int ms=0;ms<4400;ms+=80)
        {
            bool responded = accepted && clicks.Count == 2;
            var o = new Observation(ms+1,TimeSpan.FromMilliseconds(ms),Stage.Bidding)
            {
                Hand=hand, Counts=new(17,17,17), Bid=responded ? null : new(hand,-1,-1),
                Clock=responded ? Seat.Left : Seat.Self, Seconds=13-ms/1000,
                PlayPoint=new(.854,.91),PassPoint=new(.15,.91)
            };
            var state = flow.Observe(o,Remote,true,c=>{clicks.Add(c);return null;});
            if (state.Busy) await Task.Delay(3);
        }
        Assert.Equal(1,service.Calls);
        Assert.All(clicks,c=>Assert.Equal(CommandKind.Bid,c.Kind));
        Assert.Equal(Enumerable.Range(1,accepted ? 2 : 3),clicks.Select(c=>c.Attempt));
        Assert.Equal(!accepted,flow.Paused);
    }

    [Theory]
    [InlineData("wait")]
    [InlineData("urgent")]
    [InlineData("cancel")]
    [InlineData("manual")]
    public async Task DelayIsSampledOnceAndRemainsInterruptible(string mode)
    {
        var service = new Service((_,_)=>Task.FromResult(1));
        using var http = new HttpClient(service);
        using var engine = new Decisions("missing",http,_=>null);
        using var flow = new Assistant(engine,false);
        flow.SetAutomatic(true);
        var p=DealTests.Sample().Current;
        int clicks=0, frame=0;
        var options=Remote with { MinDelayMs=680,MaxDelayMs=970 };
        AssistantState Observe(int seconds=18,Cards selected=default) =>
            flow.Observe(See(p,++frame,selected) with { Seconds=seconds },options,true,c=>{clicks++;return null;});
        var s=Observe();
        while(s.Suggestion == null && frame<200) { s=Observe(); if (s.Busy) await Task.Delay(2); }
        Assert.NotNull(s.Suggestion);
        Assert.InRange(s.DelayMs,680,970);
        Assert.Equal(0,clicks);
        if (mode=="cancel") flow.Pause();
        if (mode=="manual") Observe(18,Cards.Parse("Q"));
        if (mode=="urgent")
        {
            // The normal decision was already made. A new timer observation
            // removes the discretionary wait, without removing the safety reserve.
            Observe(4);
            Assert.Equal(1,clicks);
            return;
        }
        int i=0;
        while (clicks==0 && i++<16)
        {
            var now=Observe();
            if (mode=="wait") Assert.Equal(s.DelayMs,now.DelayMs);
        }
        if (mode=="wait")
        {
            Assert.Equal(1,clicks);
            Assert.InRange(i*90,s.DelayMs,s.DelayMs+89);
        }
        else { Assert.True(flow.Paused); Assert.Equal(0,clicks); }
    }
}
