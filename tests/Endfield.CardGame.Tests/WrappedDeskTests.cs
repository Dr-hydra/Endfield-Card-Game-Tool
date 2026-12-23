// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.Json;
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;
using Endfield.CardGame.Vision;
using OpenCvSharp;

namespace Endfield.CardGame.Tests;

public class WrappedDeskTests
{
    // Synthetic rank corners built from the shipped numerical features.
    // No game screenshots or player identifiers are required by this test.
    [Theory]
    [InlineData(Seat.Right,"KQJ1098","76",Kind.Straight)]
    [InlineData(Seat.Left,"KQJ10","9876",Kind.Straight)]
    [InlineData(Seat.Self,"KQJ1098","76543",Kind.Straight)]
    [InlineData(Seat.Right,"998877","66",Kind.Pairs)]
    [InlineData(Seat.Left,"999888","53",Kind.PlaneSingles)]
    [InlineData(Seat.Self,"666555","7744",Kind.PlanePairs)]
    public void CombinesBothRowsBeforeCheckingPattern(Seat seat,string top,string bottom,Kind pattern)
    {
        using var resource = typeof(Recognizer).Assembly.GetManifestResourceStream("Endfield.CardGame.Vision.Glyphs.json")!;
        var glyphs = JsonSerializer.Deserialize<Dictionary<string,byte[]>>(resource)!;
        using var image = new Mat(1080,1920,MatType.CV_8UC3,Scalar.All(40));
        int cx = seat switch { Seat.Right => 1152, Seat.Left => 768, _ => 960 };
        bool self = seat == Seat.Self;
        void Draw(string line,int y)
        {
            var ranks = Cards.Parse(line).Ranks(true).ToArray();
            int gap=self?38:35, x = cx-24-gap*(ranks.Length-1)/2;
            Cv2.Rectangle(image,new Rect(x-17,y-5,gap*(ranks.Length-1)+83,75),Scalar.All(245),-1);
            foreach (int r in ranks)
            {
                using var small = Mat.FromPixelData(11,9,MatType.CV_8UC1,glyphs["card"+(Cards.Names[r]=="10" ? "T" : Cards.Names[r])]);
                var size = new Size(self ? 25 : 22,self ? 26 : 22);
                using var letter = small.Resize(size,0,0,InterpolationFlags.Linear);
                using var dest = image[new Rect(x-size.Width/2,y,size.Width,size.Height)];
                using var binary = letter.Threshold(97,240,ThresholdTypes.BinaryInv);
                Cv2.CvtColor(binary,dest,ColorConversionCodes.GRAY2BGR);
                x += gap;
            }
        }
        Draw(top,self?518:355);
        Draw(bottom,self?560:390);
        var desk = new Recognizer().ReadDesk(image,new Layout(),seat);
        Assert.True(desk.Kind==DeskKind.Cards,desk.CandidateRows);
        Assert.Equal(Cards.Parse(top+bottom),desk.Cards);
        Assert.Contains(Rules.Parse(desk.Cards),m=>m.Kind==pattern);
    }

    [Fact]
    public void PassLabelsDistinguishBothScriptsFromIncompleteText()
    {
        using var image = new Mat(1080,1920,MatType.CV_8UC3,Scalar.All(45));
        var reader = new Recognizer();
        var layout = new Layout();
        void Glyph(int x, int width, int height) =>
            Cv2.Rectangle(image, new Rect(663+x,406-height,width,height),Scalar.All(245),-1);
        DeskKind Read() => reader.ReadDesk(image,layout,Seat.Left).Kind;

        // Bounding boxes for the seven letters in the English replay.
        Glyph(-57,17,25); Glyph(-37,19,18); Glyph(-13,11,18);
        Glyph(0,14,26); Glyph(16,17,18); Glyph(37,5,17);
        Assert.NotEqual(DeskKind.Pass, Read());
        Glyph(46,13,23);
        Assert.Equal(DeskKind.Pass, Read());

        image.SetTo(Scalar.All(45));
        Glyph(-35,31,30); Glyph(3,31,30);
        Assert.Equal(DeskKind.Pass, Read());
    }

    [Fact]
    public void PartialStraightCannotReplaceAnEightCardLead()
    {
        var tracker = new Endfield.CardGame.Core.Tracker();
        var before = new DealStart(Seat.Self,DealTests.Sample().Current.Hand - Cards.Parse("9"),Cards.Parse("2BJK"),
            new(19,8,15),Seat.Right,Full:false);
        tracker.Revise(before,[]);
        int seq=0;
        void Feed(string ranks,int n)
        {
            for(int i=0;i<n;i++)
            {
                var o = ExecutionTests.See(tracker.Current!,++seq) with
                {
                    Counts=new(19,8,7), Clock=Seat.Self, PlayVisible=true, Pass=PassButton.Skip,
                    Desks=[default,default,new(DeskKind.Cards,Cards.Parse(ranks),.9)]
                };
                tracker.Push(o);
            }
        }
        Feed("KQJ1098",20);
        Assert.False(tracker.Ready);
        Assert.Empty(tracker.Current!.History);
        Assert.Contains("8 张",tracker.Warning);
        Feed("KQJ109876",4);
        Assert.True(tracker.Ready);
        Assert.Equal(Cards.Parse("KQJ109876"),tracker.Current!.ToBeat);
        Assert.Equal(7,tracker.Current.Counts.Right);
        Assert.Single(tracker.Current.History);
    }
    [Fact]
    public void ConfirmedPairIsNotDowngradedByLaterSingleCorner()
    {
        var t = new Endfield.CardGame.Core.Tracker();
        var game = DealTests.Sample();
        foreach (var play in new[] {"33","77","1010"})
            game.Commit(game.Current.Active,Cards.Parse(play),default,Evidence.Vision);
        var p = game.Current;
        t.Revise(p.Start,p.History);
        for (int frame=1;frame<=22;frame++)
        {
            var o = ExecutionTests.See(p,frame);
            o.Desks[(int)Seat.Right] = new(DeskKind.Cards,Cards.Parse(frame<3?"1010":"10"),.9);
            t.Push(o);
        }
        Assert.True(t.Ready);
        Assert.True(t.Current!.Full);
        Assert.Equal(Cards.Parse("1010"),t.Current.ToBeat);
        Assert.DoesNotContain(t.Current.Legal(),m=>m.Kind==Kind.Single);
        Assert.Contains(t.Current.Legal(),m=>m.Cards==Cards.Parse("KK"));
        for (int frame=23;frame<=45;frame++)
        {
            var o = ExecutionTests.See(p,frame);
            o.Desks[(int)Seat.Right] = new(DeskKind.Cards,Cards.Parse("J"),.9);
            t.Push(o);
        }
        Assert.False(t.Ready);
        Assert.True(t.Current.Full);
        Assert.Equal(Cards.Parse("1010"),t.Current.ToBeat);
    }
}
