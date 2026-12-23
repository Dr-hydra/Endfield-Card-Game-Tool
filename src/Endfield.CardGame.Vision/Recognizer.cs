// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;
using OpenCvSharp;

namespace Endfield.CardGame.Vision;

public sealed class Recognizer
{
    // Diagnostic path for a desk crop or a reference with different controls.
    public Desk ReadDesk(Mat image, Layout layout, Seat seat)
    {
        using var frame = layout.Normalize(image);
        using var green = frame.ExtractChannel(1);
        return new CardReader(frame,green,layout).DeskFor(seat);
    }

    public Observation Read(Mat image, long frameId, TimeSpan time, Layout layout, bool readBidLabels = false)
    {
        using var frame = layout.Normalize(image);
        using var green = frame.ExtractChannel(1);
        using var red = frame.ExtractChannel(2);
        Scalar Mean(int x, int y, int w, int h)
        {
            using var roi = frame[new Rect(x,y,w,h)];
            return roi.Mean();
        }

        var noTable = new Observation(frameId, time, Stage.Lobby);
        Observation Menu(Entry entry, int x, int y) => noTable with
        {
            Stage = entry == Entry.Again ? Stage.Result : Stage.Lobby, Entry = entry,
            EntryPoint = layout.Map(Area.Frame,x,y)
        };
        // Separate the two "start" screens and the already-searching state.
        var footer = Mean(100,976,750,48);
        var team = Mean(1140,912,305,98);
        if (Yellow(Mean(1550,958,300,52)) && Yellow(Mean(120,102,1700,10)) &&
            footer.Val1 < 62 && Mean(1160,961,243,55).Val1 is > 74 and < 160)
            return Menu(Entry.Again,1692,983);
        if (team.Val0 > 155 && team.Val1 > 145 && team.Val1 - team.Val2 > 70 &&
            Yellow(Mean(1516,901,348,114)) && footer.Val1 < 210)
            return Menu(Entry.Home,1748,972);
        if (Yellow(Mean(1184,922,163,21)) && Yellow(Mean(1210,990,93,38)) && Yellow(Mean(1180,920,178,114)))
            return Menu(Entry.Matching,0,0);
        if (footer.Val1 > 217 && footer.Val2 > 217 && footer.Val0 > 217)
        {
            var selectedLeft = Yellow(Mean(970,825,341,20));
            var selectedRight = Yellow(Mean(1490,820,325,20));
            var mode = Mean(90,932,64,56);
            var training = Mean(1200,940,120,77);
            if (selectedLeft != selectedRight && Yellow(training)) return Menu(Entry.Matching,0,0);
            if (training.Val1 is > 63 and < 155 && Math.Abs(training.Val0-training.Val2) < 14 &&
                Yellow(Mean(1520,940,344,69)))
            {
                if (selectedLeft && !selectedRight && mode.Val0 > mode.Val1 + 13)
                    return Menu(Entry.ChooseMode,1630,664);
                if (selectedRight && !selectedLeft && mode.Val1 > mode.Val0 + 27 &&
                    Mean(860,70,250,120).Val1 > Mean(860,70,250,120).Val0 + 22)
                    return Menu(Entry.Match,1660,981);
            }
        }
        if (Bright(green, new(634,493,596,53)) > .63 && Mean(23,23,150,38).Val1 < 160)
            return noTable with { Stage = Stage.Covered, Warning = "开局、结算或确认面板" };

        var roles = new[] { Badge(Mean(885,861,48,39)), Badge(Mean(345,604,49,43)), Badge(Mean(1527,604,49,43)) };
        var counts = new CardCounts(
            GlyphReader.Number(green, new(997,862,43,37),871,19,160,out var mine),
            ReadSide(green, true, out var left),
            ReadSide(green, false, out var right));
        var cards = new CardReader(frame, green, layout);
        if (roles.Count(r => r == 1) != 1 || roles.Count(r => r == 0) != 2)
        {
            if (Bright(green,new(540,465,570,123)) > .38 && Mean(23,23,150,38).Val1 > 170)
                return noTable with { Stage = Stage.Covered, Warning = "手牌被面板遮挡" };
            if (counts.Self < 0)
                counts = counts with { Self = GlyphReader.Number(green,new(963,862,34,37),871,19,160,out _) };
            if (counts.Self < 0 || counts.Left < 0 || counts.Right < 0) return noTable;
            var bidding = counts is { Self: 17, Left: 17, Right: 17 };
            var dealt = bidding ? cards.Hand(17).Hand : null;
            var bidClock = Clock(red, out var timer);
            var claim = Mean(1439,950,469,68);
            var backs = Mean(924,72,56,98);
            bool buttons = dealt != null && bidClock == Seat.Self && timer > 0 &&
                backs.Val0 - backs.Val2 > 26 && claim.Val1 > 155 && claim.Val1 - claim.Val0 > 28 &&
                claim.Val1 - claim.Val2 > 15 && Bright(green,new(270,954,183,60),198) > .075 &&
                Bright(green,new(1450,954,158,60),199) > .075;
            int Prior(Seat seat, int x) => Yellow(Mean(x,370,221,41)) ? 1 :
                cards.HasPassLabel(seat) ? 0 : -1;
            bool collect = readBidLabels && bidding;
            bool claimed = bidding && !buttons && bidClock != Seat.Self && Yellow(Mean(850,567,221,43));
            int leftBid = buttons || collect ? Prior(Seat.Left,550) : -1;
            int rightBid = buttons || collect ? Prior(Seat.Right,1149) : -1;
            return new(frameId,time,bidding ? Stage.Bidding : Stage.Dealing)
            {
                Hand = dealt, Counts = counts, Clock = bidClock, Seconds = timer,
                SelfClaimVisible = claimed,
                BidLabels = collect ? (claimed ? 1 : cards.HasPassLabel(Seat.Self) ? 0 : -1, leftBid, rightBid) : null,
                Bid = buttons ? new Auction(dealt!.Value, leftBid,rightBid) : null,
                PlayPoint = layout.Map(Area.Play,1640,986), PassPoint = layout.Map(Area.Pass,293,986)
            };
        }

        var landlord = (Seat)Array.IndexOf(roles, 1);
        var bottom = cards.Bottom(out double bottomQuality);
        var clock = Clock(red, out var seconds);
        var desks = new[] { cards.DeskFor(Seat.Self), cards.DeskFor(Seat.Left), cards.DeskFor(Seat.Right) };
        var (hand, slots) = cards.Hand(counts.Self);

        bool panel = Bright(green,new(540,465,570,123)) > .38;
        var play = Mean(1450,958,25,56);
        bool playVisible = play.Val1 > 76 && play.Val1 - play.Val0 > 47 && Math.Abs(play.Val2 - play.Val1) < 28 &&
                           Mean(1475,966,41,39).Val1 < play.Val1 * .88;
        bool lit = playVisible && play.Val1 >= 180 && play.Val2 >= 185;
        bool banner = Yellow(Mean(817,816,286,3)) && Mean(807,781,81,26).Val1 < 102;
        PassButton pass = PassButton.Absent;
        if (playVisible)
        {
            var button = Mean(177,964,78,45);
            var icon = Mean(359,959,55,55);
            if (banner && button.Val2 > 169 && button.Val2 - button.Val0 > 60 && icon.Val0 > button.Val0 + 12)
                pass = PassButton.NoMove;
            else if (Math.Abs(button.Val0 - button.Val2) < 6 && button.Val1 is > 39 and < 173 &&
                     icon.Val1 > button.Val1 + 22 && Bright(green, new(269,975,64,33), 202) > .10)
                pass = PassButton.Skip;
        }

        var quality = new[] { mine, left, right, bottomQuality, slots.Select(s => s.Confidence).DefaultIfEmpty(1).Min() }.Min();
        string? warning = panel ? "手牌被面板遮挡" : bottom == null ? "等待确认三张底牌" :
            counts is { Self: < 0 } or { Left: < 0 } or { Right: < 0 } ? "余牌计数不清晰" :
            hand == null ? "等待手牌稳定" : null;
        return new(frameId,time,panel ? Stage.Covered : Stage.Playing)
        {
            Landlord = landlord, Bottom = bottom, Hand = hand, Counts = counts, Clock = clock, Seconds = seconds,
            Slots = slots, Desks = desks, Pass = pass, NoMoveBanner = banner, PlayVisible = playVisible, PlayLit = lit,
            PlayPoint = layout.Map(Area.Play,1680,987), PassPoint = layout.Map(Area.Pass,233,986),
            Confidence = warning == null ? quality : 0, Warning = warning
        };
    }

    // The AI/stand-in badge moves the adjacent card counter by about 28 px.
    // Locate the white deck icon first, so we never crop away a leading digit.
    private static int ReadSide(Mat green, bool left, out double quality)
    {
        int expected = left ? 237 : 1660;
        int shift = left ? -28 : 28;
        var search = left ? new Rect(194,620,72,36) : new Rect(1654,620,70,36);
        var icons = GlyphReader.Components(green, search, true, 160, 21, 25);
        if (icons.Any(b => b.Width is >= 16 and <= 28 && Math.Abs(b.X - expected - shift) <= 3 &&
            Math.Abs(b.Y - (left ? 631 : 629)) <= 2))
            expected += shift;
        var area = new Rect(expected + (left ? -55 : 28), 620, left ? 50 : 52, 36);
        return GlyphReader.Number(green, area, left ? 633 : 632, 17, 160, out quality);
    }

    private static bool Yellow(Scalar pixel) => pixel.Val1 > 169 && pixel.Val2 > 179 && pixel.Val0 < 126;

    private static double Bright(Mat plane, Rect area, int threshold = 183)
    {
        using var roi = plane[area];
        using var binary = roi.Threshold(threshold, 255, ThresholdTypes.Binary);
        return binary.CountNonZero() / (double)(area.Width * area.Height);
    }

    private static int Badge(Scalar color)
    {
        if (color.Val1 - color.Val2 > 18 && color.Val1 - color.Val0 > 34 && color.Val1 > 81) return 1;
        if (color.Val1 - color.Val0 > 93 && color.Val2 > color.Val1 && color.Val1 > 116) return 0;
        return -1;
    }

    private static Seat? Clock(Mat red, out int? seconds)
    {
        seconds = null;
        foreach ((var seat, int x, int y, int radius) in Clocks)
        {
            // A visible caption or card is not a countdown. Require the bright outer
            // ring and a dark centre; use red for the last orange seconds as well.
            int ring = 0, dark = 0;
            foreach (var (cos, sin) in Directions)
            {
                if (red.At<byte>(y + (int)Math.Round(radius*sin),x + (int)Math.Round(radius*cos)) > 161) ++ring;
                if (red.At<byte>(y + (int)Math.Round(0.56*radius*sin),x + (int)Math.Round(0.56*radius*cos)) < 127) ++dark;
            }
            if (ring < 42 || dark < 25) continue;
            var digit = GlyphReader.Number(red,new(x - 24,y - 20,48,40), y - radius / 3,
                seat == Seat.Self ? 24 : 22, 181, out _);
            if (digit >= 0) seconds = digit;
            return seat;
        }
        return null;
    }

    private static readonly (Seat,int,int,int)[] Clocks = [(Seat.Self,960,601,38),(Seat.Left,663,404,34),(Seat.Right,1257,404,34)];
    private static readonly (double,double)[] Directions = Enumerable.Range(0,48).Select(i =>
        (Math.Cos(i*Math.PI/24),Math.Sin(i*Math.PI/24))).ToArray();
}
