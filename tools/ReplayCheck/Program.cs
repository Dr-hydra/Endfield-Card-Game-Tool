// SPDX-License-Identifier: AGPL-3.0-only
using ReplayCheck;
using Endfield.CardGame.Vision;
using OpenCvSharp;

if (args is ["bid",var modelFolder,var handText,var left,var right])
{
    var hand = Endfield.CardGame.Core.Cards.Parse(handText);
    int Side(string value) => value switch { "?" => -1, "0" => 0, "1" => 1, _ => throw new ArgumentException(value) };
    if (hand.Count != 17) throw new ArgumentException("Expected 17 cards.");
    using var network = new Endfield.CardGame.Core.HyperDouPolicy(Path.Combine(modelFolder,"hyperdou.onnx"));
    foreach (bool repeat in new[] { false,true })
    {
        var b = network.Bid(new(hand,Side(left),Side(right),repeat));
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
        {
            repeat, b.Take, b.ModelPrior, b.LegalBids, b.Logits, b.ModelBid
        }));
    }
    return;
}

if (args is ["desk",var sample,var seat,..])
{
    using var picture = Cv2.ImRead(sample);
    var layout = new Layout();
    if (args.Length == 7)
        layout.Overrides[Area.Frame] = new(double.Parse(args[3])/picture.Width,double.Parse(args[4])/picture.Height,
            double.Parse(args[5])/picture.Width,double.Parse(args[6])/picture.Height);
    var d = new Recognizer().ReadDesk(picture,layout,Enum.Parse<Endfield.CardGame.Cloud.Seat>(seat,true));
    Console.WriteLine($"{d.Kind} {d.Cards.Display()} {d.Confidence:F3} {d.CandidateRows}");
    return;
}

if (args is ["image", var screenshot])
{
    using var picture = Cv2.ImRead(screenshot);
    var o = new Recognizer().Read(picture, 1, TimeSpan.Zero, new());
    Console.WriteLine($"{o.Stage} {o.Landlord} {o.Bottom} {o.Counts} h{o.Hand} s{o.Selected} {o.Clock?.ToString() ?? "."}:{o.Seconds} {o.Desks[0]} {o.Desks[1]} {o.Desks[2]} {(o.PlayLit ? "ON" : o.PlayVisible ? "off" : ".")} {o.Pass} {o.Confidence:F2} {o.Warning}");
    return;
}

if (args is ["scan", var video, var start, var duration, var fps, ..])
{
    using var source = new VideoReader(video);
    var from = TimeSpan.FromSeconds(double.Parse(start));
    if (from > TimeSpan.Zero) source.Seek(from);
    var reader = new Recognizer();
    var mapping = new Layout();
    long seq = 0;
    for (var at = from; at < from + TimeSpan.FromSeconds(double.Parse(duration)); at += TimeSpan.FromSeconds(1/double.Parse(fps)))
    {
        using var picture = source.Read(at);
        if (picture == null) break;
        using var small = args.Length > 5 ? picture.Resize(new Size(int.Parse(args[5]),int.Parse(args[5])*9/16),0,0,InterpolationFlags.Area) : null;
        var o = reader.Read(small ?? picture, ++seq, source.Time, mapping);
        Console.WriteLine($"{o.Time.TotalSeconds:F3} {o.Stage} {o.Entry} {(o.Bid != null ? "BID" : ".")} {o.Landlord} {o.Bottom} {o.Counts.Self}/{o.Counts.Left}/{o.Counts.Right} h{o.Hand} s{o.Selected} {o.Clock?.ToString() ?? "."}:{o.Seconds} {o.Desks[0]} {o.Desks[1]} {o.Desks[2]} {(o.PlayLit ? "ON" : o.PlayVisible ? "off" : ".")} {o.Pass} {o.Confidence:F2} {o.Warning}");
    }
    return;
}

if (args is ["verify", var movie, var rate, var width, ..])
{
    var frames = new List<Endfield.CardGame.Core.Observation>();
    var states = Replay.Run(movie, double.Parse(rate), int.Parse(width), frames: frames);
    if (args.Length > 5)
    {
        int trial = Array.IndexOf(args,"--simulate");
        Replay.Check(states, args[4], args[5..(trial < 0 ? args.Length : trial)]);
        if (trial > 0) await Trial.Run(frames, args[trial+1], Math.Max(1,states.Count(g=>g.Finished)));
        Report.Samples(frames,args[4],args[5]);
    }
    return;
}
if (args is ["frame", var path, var second, var dest])
{
    using var reader = new VideoReader(path);
    var when = TimeSpan.FromSeconds(double.Parse(second));
    reader.Seek(when);
    using var image = reader.Read(when);
    if (image == null) throw new EndOfStreamException();
    Console.WriteLine($"{path} {reader.Duration} {reader.Width}x{reader.Height} @ {reader.Time}");
    Cv2.ImWrite(dest, image);
    return;
}

if (args is ["capture", var file])
{
    var win = GameWindow.Enumerate().First(w => w.Preferred);
    Console.WriteLine($"{win} {win.Geometry()} active={win.Active} targetElevated={win.IsElevated?.ToString() ?? "unknown"} selfElevated={GameWindow.AssistantElevated} inputPrivilegeMismatch={win.InputPrivilegeMismatch}");
    using var capture = new WindowCapture(win);
    for (int i = 0; i < 80; ++i)
    {
        await Task.Delay(60);
        using var shot = await capture.ReadAsync();
        if (shot == null) continue;
        Console.WriteLine($"{shot.Timestamp} {shot.Image.Size()}");
        Cv2.ImWrite(file, shot.Image);
        return;
    }
    throw new TimeoutException();
}


if (args is ["policies", var models, var count, ..])
    PolicyCheck.Run(models, int.Parse(count), args.ElementAtOrDefault(3));
else
{
    Console.Error.WriteLine("""
        scan <video> <start seconds> <duration seconds> <frames per second> [width]
        verify <video> <frames per second> <width or 0> [labels.json gameIds... [--simulate models]]
        image <frame.png>
        desk <frame.png> <Self|Left|Right> [x y width height]
        frame <video> <time seconds> <frame.png>
        capture <frame.png>
        bid <model-folder> <17 cards> <left 1|0|?> <right 1|0|?>
        policies <model-folder> <deals> [trace.jsonl]
        """);
    Environment.ExitCode = 2;
}
