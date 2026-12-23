// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;
using System.Text.Json;
using static Endfield.CardGame.Core.Cards;

namespace Endfield.CardGame.Tests;

public class RulesTests
{
    [Theory]
    [InlineData("SJ", Kind.Single)]
    [InlineData("BJ", Kind.Single)]
    [InlineData("44", Kind.Pair)]
    [InlineData("888", Kind.Triple)]
    [InlineData("888A", Kind.TripleSingle)]
    [InlineData("88855", Kind.TriplePair)]
    [InlineData("34567", Kind.Straight)]
    [InlineData("10JQKA", Kind.Straight)]
    [InlineData("JJQQKK", Kind.Pairs)]
    [InlineData("333444", Kind.Plane)]
    [InlineData("33344455", Kind.PlaneSingles)]
    [InlineData("3334445566", Kind.PlanePairs)]
    [InlineData("333356", Kind.FourSingles)]
    [InlineData("333355", Kind.FourSingles)]
    [InlineData("33335566", Kind.FourPairs)]
    [InlineData("2222", Kind.Bomb)]
    [InlineData("小王 大王", Kind.Rocket)]
    public void LegalLeadAndParseAgree(string s, Kind kind)
    {
        var cards = Parse(s);
        Assert.Contains(Rules.Parse(cards), m => m.Kind == kind);
        var legal = Rules.Legal(cards, []);
        Assert.Contains(legal, m => m.Cards == cards);
        Assert.DoesNotContain(legal, m => m.Kind == Kind.Pass);
        Assert.Equal(cards.Count, cards.Tokens().Length);
    }

    [Theory]
    [InlineData("3456")]
    [InlineData("JQKA2")]
    [InlineData("AA22SJBJ")]
    [InlineData("7788")]
    [InlineData("KKAA22")]
    [InlineData("333555")]
    [InlineData("333444SJBJ")]
    [InlineData("33334444")]
    [InlineData("3333SJBJ")]
    [InlineData("3333456")]
    public void RejectMalformed(string s)
    {
        Assert.Empty(Rules.Parse(Parse(s)));
    }

    [Fact]
    public void MultipleInterpretations()
    {
        var moves = Rules.Parse(Parse("333444555666"));
        Assert.Contains(moves, m => m.Kind == Kind.Plane && m.Length == 4);
        Assert.Contains(moves, m => m.Kind == Kind.PlaneSingles && m.Length == 3);
    }

    [Theory]
    [InlineData("678910J", "78910JQ", true)]
    [InlineData("678910J", "8910JQ", false)]
    [InlineData("678910J", "78910JQK", false)]
    [InlineData("333A", "4443", true)]
    [InlineData("KKK33", "88822", false)]
    [InlineData("2222", "SJBJ", true)]
    [InlineData("SJBJ", "2222", false)]
    [InlineData("6666", "5555", false)]
    [InlineData("AA", "3333", true)]
    [InlineData("A", "2", true)]
    [InlineData("33", "66", true)]
    public void Comparison(string target, string hand, bool legal)
    {
        var moves = Rules.Legal(Parse(hand), Rules.Parse(Parse(target)));
        Assert.Contains(default(Move), moves);
        Assert.Equal(legal, moves.Any(m => m.Cards == Parse(hand)));
    }

    [Fact]
    public void PackDoesNotOverflowAnotherRank()
    {
        Assert.Equal(54, Deck.Count);
        Assert.Throws<ArgumentException>(() => Parse("33333"));
        Assert.Throws<ArgumentException>(() => Parse("BJBJ"));
        Assert.Throws<ArgumentException>(() => { _ = Parse("4") - Parse("3"); });
        Assert.Equal(Parse("22SJBJ"), Parse("32 大王,小王2") - Parse("3"));
    }

    [Fact]
    public void RandomHandsAlwaysReturnUniqueContainedMoves()
    {
        var rand = new Random(123);
        var deck = Deck.Ranks().ToArray();
        for (int i = 0; i < 50; i++)
        {
            rand.Shuffle(deck);
            var hand = From(deck[..20]);
            var moves = Rules.Legal(hand, []);
            Assert.Equal(moves.Length, moves.DistinctBy(m => m.Cards).Count());
            foreach (var m in moves)
            {
                Assert.True(hand.Contains(m.Cards));
                Assert.Contains(m, Rules.Parse(m.Cards));
            }
        }
    }
}

public class DealTests
{
    internal static Deal Sample() => new(DealStart.New(Seat.Self,
        Parse("BJSJ22AKKQQQ9885544433"), Parse("2BJK")));

    [Theory]
    [InlineData(0, 25)]
    [InlineData(1, 16)]
    [InlineData(2, 46)]
    public void ReplayLedger(int index, int length)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "games.json")));
        var game = doc.RootElement.GetProperty("games")[index];
        Cards Read(JsonElement e) => e.ValueKind == JsonValueKind.String ? default :
            Parse(string.Join(' ',e.EnumerateArray().Select(i => i.GetString())));
        var deal = new Deal(DealStart.New(Enum.Parse<Seat>(game.GetProperty("landlord").GetString()!, true),
            Read(game.GetProperty("selfHandAtStart")), Read(game.GetProperty("bottom"))));
        var sounds = new TableSounds();
        var frame = new Observation(0,default,Stage.Playing);
        Assert.Null(sounds.Observe(frame,deal.Current));
        foreach (var item in game.GetProperty("events").EnumerateArray())
        {
            var seat = Enum.Parse<Seat>(item[1].GetString()!, true);
            var cards = Read(item[2]);
            if (seat == Seat.Self) Assert.Contains(deal.Current.Legal(), m => m.Cards == cards);
            frame = frame with { Frame = frame.Frame + 1, Time = TimeSpan.FromSeconds(item[0].GetDouble()) };
            deal.Commit(seat, cards, frame.Time, Evidence.Simulation, frame.Frame);
            var p = deal.Current;
            var cue = Assert.IsType<TableSound>(sounds.Observe(frame,p));
            Assert.Equal(seat,cue.Seat);
            Assert.Equal(cards.Empty ? "Pass" : TableSounds.VoiceKey(p.Target[0]),cue.Voice);
            Assert.Equal(cards.Empty ? null : p.Counts.Get(seat) switch { 1 => "Last1", 2 => "Last2", _ => null },cue.Reminder);
            Assert.Equal(p.Won switch { true => "Win", false => "Lose", _ => null },cue.Result);
            Assert.Null(sounds.Observe(frame,p));
            Assert.Equal(item[3].GetInt32(), p.Counts.Get(seat));
            Assert.Equal(p.Hand.Count, p.Counts.Self);
            Assert.Equal(54, p.Counts.Total() + p.Played.Count);
            Assert.Equal(p.Counts.Left + p.Counts.Right, p.Outside!.Value.Count);
        }
        Assert.Equal(length, deal.Current.History.Length);
        Assert.Equal(game.GetProperty("selfWon").GetBoolean(), deal.Current.Won);
        Assert.Empty(deal.Current.Legal());
    }

    [Fact]
    public void HistoryEditsAcceptMixedLanguagesAfterSwitching()
    {
        var deal = Sample();
        foreach (var entry in new[] { "You: SJ 大王", "左侧：过牌", "right  Pass" })
        {
            var line = entry;
            var seat = Seats.ReadPrefix(ref line);
            Assert.NotNull(seat);
            Assert.Equal(deal.Current.Active, seat);
            deal.Commit(seat.Value, Parse(line), default, Evidence.Manual);
        }
        Assert.Equal(Seat.Self, deal.Current.Active);
        Assert.True(Parse("Stand").Empty);
        Assert.True(Parse("Forfeit").Empty);
        Assert.Equal(Parse("SJ BJ"), deal.Current.Played);
        Assert.Equal(new[] { "BJ", "SJ" }, deal.Current.Played.Tokens());
    }

    [Fact]
    public void FailedCorrectionIsAtomic()
    {
        var deal = Sample();
        Assert.Throws<InvalidOperationException>(() => deal.Commit(Seat.Self, default, default, Evidence.Manual));
        deal.Commit(Seat.Self, Parse("9"), default, Evidence.Manual);
        var p = deal.Current;
        Assert.Throws<InvalidOperationException>(() => deal.Revise(p.Start,
            [p.History[0] with { Cards = Parse("8888") }]));
        Assert.Same(p, deal.Current);
        deal.Revise(p.Start, []);
        Assert.Empty(deal.Current.History);
        Assert.Single(deal.Revisions);
        Assert.NotEqual(p.Version, deal.Current.Version);
        Assert.Equal(20, deal.Current.Hand.Count);
    }
}

public class SoundTests
{
    [Fact]
    public void CustomClipsOverrideBoardBySpeakerAndGenericClipsCoverBoth()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var cache = root.CreateSubdirectory("cache");
            foreach (var name in new[] { "v0685", "v0565", "v0754", "v0571", "v0090", "v0001" })
                File.WriteAllBytes(Path.Combine(cache.FullName,name+".mp3"),[]);
            var bundled = root.CreateSubdirectory("bundled");
            foreach (var name in new[] { "v0754", "v0090", "v0720" })
                File.WriteAllBytes(Path.Combine(bundled.FullName,name+".mp3"),[]);
            var board = SoundPack.ReadBoard(bundled.FullName,cache.FullName);
            Assert.Equal(7,board.Count);
            Assert.Equal(Path.Combine(bundled.FullName,"v0754.mp3"),board.Voice("Rocket",1));
            Assert.EndsWith("v0571.mp3",board.Voice("Rocket",2));
            Assert.EndsWith("v0090.mp3",board.Voice("Chat",1));
            Assert.EndsWith("v0720.mp3",board.Voice("Pass",1));
            Assert.EndsWith("v0001.mp3",board.Voice("Chat",2));
            foreach (var name in new[] { "女声_三.wav", "男声_小王.wav", "Female_Pair_K.wav", "王炸.mp3", "背景音乐.mp3", "chat1.wav",
                "m006.mp3", "m007.mp3", "m004.mp3", "紧张对局#2.wav" })
                File.WriteAllBytes(Path.Combine(root.FullName,name),[]);
            File.WriteAllText(Path.Combine(root.FullName,"pack.json"),
                """{"Male.Chat":["chat1.wav","../outside.mp3"]}""");
            var pack = SoundPack.Read(root.FullName);
            Assert.NotNull(pack.Warning);
            pack.FillMissing(board);
            Assert.EndsWith("女声_三.wav",pack.Voice("Single_3",2));
            Assert.EndsWith("男声_小王.wav",pack.Voice("Single_SJ",1));
            Assert.EndsWith("Female_Pair_K.wav",pack.Voice("Pair_K",2));
            Assert.EndsWith("v0685.mp3",pack.Voice("Single_3",1));
            Assert.EndsWith("王炸.mp3",pack.Voice("Rocket",1));
            Assert.EndsWith("王炸.mp3",pack.Voice("Rocket",2));
            Assert.Null(pack.Voice("Rocket",3));
            Assert.EndsWith("chat1.wav",pack.Voice("Chat",1));
            Assert.EndsWith("背景音乐.mp3",pack.Pick("Music.BGM"));
            Assert.EndsWith("m006.mp3",pack.Pick("Music.Tense"));
            Assert.EndsWith("m007.mp3",pack.Pick("Music.Win"));
            Assert.EndsWith("m004.mp3",pack.Pick("Music.Lose"));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void StableBidsAreAnnouncedOnceAndManualEditsStaySilent()
    {
        var sounds = new TableSounds();
        var deal = DealTests.Sample();
        var hand = deal.Current.Hand - deal.Current.Start.Bottom;
        long frame = 0;
        TableSound? Bid(int self,int left) => sounds.Observe(new(++frame,default,Stage.Bidding)
            { Hand = hand, BidLabels = (self,left,-1) },null);
        Assert.Null(Bid(-1,-1));
        Assert.Equal("Deal",Bid(-1,-1)?.Effect);
        Assert.Null(Bid(1,-1));
        Assert.Equal("Bid",Bid(1,-1)?.Voice);
        Assert.Null(Bid(1,-1));
        Assert.Null(Bid(1,1));
        Assert.Equal(new TableSound(Seat.Left,"Raise",null,Bidding:true),Bid(1,1));
        Assert.Null(sounds.Observe(new(++frame,default,Stage.Playing),deal.Current));
        deal.Commit(Seat.Self,Parse("9"),default,Evidence.Manual,++frame);
        Assert.Null(sounds.Observe(new(frame,default,Stage.Playing),deal.Current));
    }
}
