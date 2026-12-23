// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Core;
using OpenCvSharp;

namespace Endfield.CardGame.Vision;

public readonly record struct Region(double X, double Y, double Width, double Height)
{
    public static Region Frame => new(0,0,1,1);
    public bool Valid => X >= 0 && Y >= 0 && Width > 0 && Height > 0 && X + Width <= 1.00001 && Y + Height <= 1.00001;
    public Region Within(Region outer) => new(outer.X + X * outer.Width, outer.Y + Y * outer.Height,
        Width * outer.Width, Height * outer.Height);

    public Rect Pixels(int width, int height)
    {
        int left = (int)Math.Round(X * width), top = (int)Math.Round(Y * height);
        return new(left, top, Math.Max(1, (int)Math.Round((X + Width) * width) - left),
            Math.Max(1, (int)Math.Round((Y + Height) * height) - top));
    }
}

public enum Area { Frame, Bottom, LeftInfo, RightInfo, SelfInfo, Left, Right, Self, Hand, Pass, Play }

public sealed record Layout
{
    public static readonly IReadOnlyDictionary<Area, (string Name, Rect Box)> Zones =
        new Dictionary<Area, (string, Rect)>
        {
            [Area.Frame] = ("整幅牌桌", new(0,0,1920,1080)),
            [Area.Bottom] = ("顶部三张底牌", new(842,65,334,133)),
            [Area.LeftInfo] = ("左侧身份和余数", new(136,568,274,92)),
            [Area.RightInfo] = ("右侧身份和余数", new(1510,568,274,92)),
            [Area.SelfInfo] = ("本人身份和余数", new(875,851,170,62)),
            [Area.Left] = ("左侧出牌和时钟", new(460,310,500,184)),
            [Area.Right] = ("右侧出牌和时钟", new(960,310,500,184)),
            [Area.Self] = ("本人出牌和时钟", new(470,499,980,148)),
            [Area.Hand] = ("本人手牌", new(428,647,1064,204)),
            [Area.Pass] = ("左下过牌按钮", new(0,942,492,96)),
            [Area.Play] = ("右下出牌按钮", new(1435,942,485,96))
        };

    // Overrides are always stored in fractions of the uncropped capture.
    public Dictionary<Area, Region> Overrides { get; init; } = [];
    public Region Get(Area area)
    {
        if (Overrides.TryGetValue(area, out var region) && region.Valid) return region;
        if (area == Area.Frame) return Region.Frame;
        var rect = Zones[area].Box;
        return new Region(rect.X/1920d, rect.Y/1080d, rect.Width/1920d, rect.Height/1080d).Within(Get(Area.Frame));
    }

    public PointF Map(Area area, double x, double y)
    {
        var r = Get(area);
        var zone = Zones[area].Box;
        return new(r.X + (x - zone.X) * r.Width / zone.Width, r.Y + (y - zone.Y) * r.Height / zone.Height);
    }

    public Mat Normalize(Mat frame)
    {
        using var source = frame[Get(Area.Frame).Pixels(frame.Width, frame.Height)];
        var result = source.Resize(new Size(1920,1080));
        foreach (var (area, box) in Overrides)
        {
            if (area == Area.Frame || !box.Valid || !Zones.TryGetValue(area, out var zone)) continue;
            using var crop = frame[box.Pixels(frame.Width, frame.Height)];
            using var dest = result[zone.Box];
            Cv2.Resize(crop, dest, dest.Size());
        }
        return result;
    }
}
