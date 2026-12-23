// SPDX-License-Identifier: AGPL-3.0-only
namespace Endfield.CardGame.Core;

public static class Soundboard
{
    private const string Source = "https://jarryherr.github.io/doudizhu-soundboard/audio/";
    public static int Count => Numbered.Count;
    public static readonly string BundledFolder = Path.Combine(AppContext.BaseDirectory,"Soundboard");
    public static bool HasClips(string cache) => Numbered.Keys.Any(id => Locate(id,BundledFolder,cache) != null);

    internal static string? Locate(string id, string bundled, string cache)
    {
        var file = Path.Combine(bundled,id + ".mp3");
        if (File.Exists(file)) return file;
        file = Path.Combine(cache,id + ".mp3");
        return File.Exists(file) ? file : null;
    }

    // Local filenames from JarryHerr/doudizhu-soundboard's audio-manifest.json.
    // IDs are split by rank (3 .. 2, then jokers). Only the listed voice and effect files are requested.
    internal static readonly Dictionary<string,string> Numbered = NumberedKeys();
    private static Dictionary<string,string> NumberedKeys()
    {
        var map = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        void Add(string key, params int[] codes)
        {
            foreach (int code in codes) map[$"v{code:0000}"] = key;
        }
        void Ranks(string key, params int[] codes)
        {
            for (int r=0;r<codes.Length;r++) Add(key+"_"+Cards.Names[r],codes[r]);
        }
        Ranks("Male.Single",685,670,653,692,703,659,656,655,700,701,661,667,699,652,706);
        Ranks("Male.Pair",733,758,765,722,774,788,725,764,770,784,755,753,746);
        Ranks("Male.Triple",745,769,729,749,718,717,782,716,724,713,736,759,789);
        Ranks("Female.Single",565,563,551,555,542,570,533,538,526,514,540,553,560,513,528);
        Ranks("Female.Pair",578,572,629,574,582,645,588,643,600,606,614,640,594);
        Ranks("Female.Triple",624,625,610,602,628,607,631,634,585,616,611,593,609);
        Add("Male.Pass",720,723,762,779,785); Add("Female.Pass",583,597,603,627,637);
        Add("Male.Raise",741,760,777); Add("Female.Raise",587,598,642);
        Add("Male.TriplePair",756,775); Add("Female.TriplePair",604,612);
        void Both(string cue, int m, int f) { Add("Male."+cue,m); Add("Female."+cue,f); }
        Both("Bid",786,577); Both("NoBid",766,638); Both("NoRaise",711,646);
        Both("Last1",743,619); Both("Last2",768,599); Both("TripleSingle",728,595);
        Both("Straight",767,584); Both("Pairs",787,632); Both("Plane",730,618);
        Both("FourSingles",712,573); Both("FourPairs",772,617);
        Both("Bomb",776,608); Both("Rocket",754,571);
        Add("Effects.Plane",187); Add("Effects.Spring",228); Add("Effects.Play",231);
        Add("Effects.Bomb",235); Add("Effects.Deal",236); Add("Effects.Win",245); Add("Effects.Lose",240);
        Add("Male.Chat",90,92,93,94,95,96,102,103,106,112,113,119,121,123,126,130);
        Add("Female.Chat",1,4,5,6,7,8,12,13,17,18,23,24,38,39,46,50);
        return map;
    }
    public static async Task<int> DownloadAsync(string directory, IProgress<int>? progress, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 2 * 1024 * 1024
        };
        int completed = 0, failed = 0;
        var options = new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = token };
        await Parallel.ForEachAsync(Numbered.Keys, options, async (id, ct) =>
        {
            var name = id + ".mp3";
            var path = Path.Combine(directory, name);
            if (Locate(id,BundledFolder,directory) == null)
            {
                try
                {
                    var data = await http.GetByteArrayAsync(Source + name, ct);
                    if (data.Length < 4 || !(data.AsSpan().StartsWith("ID3"u8) ||
                        data[0] == 0xff && (data[1] & 0xe0) == 0xe0))
                        throw new InvalidDataException();
                    var temp = path + "." + Guid.NewGuid().ToString("N");
                    try
                    {
                        await File.WriteAllBytesAsync(temp, data, ct);
                        File.Move(temp, path);
                    }
                    finally { File.Delete(temp); }
                }
                catch (Exception e) when (!ct.IsCancellationRequested &&
                    e is HttpRequestException or OperationCanceledException or InvalidDataException or IOException)
                {
                    Interlocked.Increment(ref failed);
                }
            }
            progress?.Report(Interlocked.Increment(ref completed));
        });
        return failed;
    }
}
