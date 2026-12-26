// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.Json;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame.Core;

// A folder is referenced in place. Only local media files are indexed, never playlists or URLs.
public sealed class SoundPack
{
    private readonly Dictionary<string,List<string>> _clips = new(StringComparer.OrdinalIgnoreCase);
    public int Count => _clips.Values.Sum(list => list.Count);
    public string? Warning { get; private set; }
    public IEnumerable<string> Keys => _clips.Keys.Order(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string,string> Aliases = BuildAliases();
    private static readonly Dictionary<string,string> Groups = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Male"]="Male", ["男声"]="Male", ["Female"]="Female", ["女声"]="Female",
        ["Voice"]="Voice", ["通用"]="Voice", ["Effects"]="Effects", ["特效"]="Effects",
        ["Music"]="Music", ["音乐"]="Music"
    };

    public static bool IsAudio(string? file) => file != null && Path.IsPathFullyQualified(file)
        && !file.StartsWith(@"\\") && !file.StartsWith("//")
        && Path.GetExtension(file).ToLowerInvariant() is ".mp3" or ".wav" or ".m4a" or ".wma";

    public string? Pick(string key) => _clips.TryGetValue(key,out var list)
        ? list[key.StartsWith("Music.",StringComparison.OrdinalIgnoreCase) ? 0 : Random.Shared.Next(list.Count)] : null;

    public string? Voice(string? cue, int speaker) => cue == null ? null : speaker switch
    {
        1 => Pick("Male."+cue) ?? Pick("Voice."+cue),
        2 => Pick("Female."+cue) ?? Pick("Voice."+cue),
        3 => null,
        _ => Pick("Voice."+cue) ?? Pick("Male."+cue) ?? Pick("Female."+cue)
    };

    // A generic custom recording also takes precedence over downloaded voices.
    public void FillMissing(SoundPack fallback)
    {
        foreach (var (key, files) in fallback._clips)
        {
            var pair = key.Split('.');
            if (pair[0] is "Male" or "Female" && _clips.ContainsKey("Voice."+pair[1])) continue;
            _clips.TryAdd(key, files);
        }
    }

    private static Dictionary<string,string> BuildAliases()
    {
        var a = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        void Add(string key, params string[] aliases)
        {
            a[key] = key;
            foreach (var s in aliases) a[s] = key;
        }
        for (int r = 0; r < Cards.Names.Length; r++)
        {
            var n = Cards.Names[r];
            var cn = r switch { Cards.Small => "小王", Cards.Big => "大王", _ => "三四五六七八九十JQKA二"[r].ToString() };
            Add("Single_"+n,n,cn,"单"+n);
            if (r >= Cards.Small) continue;
            Add("Pair_"+n,"对"+n,"对"+cn);
            Add("Triple_"+n,"三个"+n,"三个"+cn);
        }
        Add("Pass","不要","要不起","过","不出","过牌");
        Add("Bid","叫地主"); Add("NoBid","不叫"); Add("Raise","抢地主"); Add("NoRaise","不抢");
        Add("TripleSingle","三带一"); Add("TriplePair","三带二","三带一对");
        Add("Straight","顺子"); Add("Pairs","连对"); Add("Plane","飞机");
        Add("FourSingles","四带二"); Add("FourPairs","四带两对");
        Add("Bomb","炸弹"); Add("Rocket","火箭","王炸"); Add("Last1","剩一张"); Add("Last2","剩两张");
        Add("Play","出牌"); Add("Deal","发牌"); Add("Win","胜利"); Add("Lose","失败");
        Add("Chat","闲聊","随意语音"); Add("Spring","春天"); Add("BGM","背景音乐");
        Add("Tense","紧张对局","紧张对局音乐");
        Add("Lobby","主菜单界面","大厅音乐");
        Add("Regular","常规对局背景音乐","普通对局");
        Add("LowCards","一张牌_两张牌警告音乐","余牌警告");
        return a;
    }

    private void AddClip(string key, string file)
    {
        if (!_clips.TryGetValue(key,out var clips)) _clips[key] = clips = [];
        clips.Add(file);
    }

    // Resolve per file, not per cue: a single pass or chat may have several variants.
    public static SoundPack ReadBoard(string bundled, string cache)
    {
        var pack = new SoundPack();
        foreach (var (id,key) in Soundboard.Numbered)
            if (Soundboard.Locate(id,bundled,cache) is { } path) pack.AddClip(key,path);
        return pack;
    }

    public static SoundPack Read(string? root)
    {
        var pack = new SoundPack();
        if (string.IsNullOrWhiteSpace(root)) return pack;
        try
        {
            if (!Path.IsPathFullyQualified(root) || root.StartsWith(@"\\") || root.StartsWith("//") || !Directory.Exists(root))
                throw new InvalidDataException(Tr("找不到本地音效包目录。", "Local sound pack folder not found."));
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            void Scan(string directory, string group)
            {
                foreach (var file in Directory.EnumerateFiles(directory).Order(StringComparer.OrdinalIgnoreCase))
                {
                    if (!IsAudio(file) || File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) continue;
                    var name = Path.GetFileNameWithoutExtension(file).Split('#')[0];
                    var prefix = group;
                    int separator = name.IndexOf('_');
                    if (separator > 0 && Groups.TryGetValue(name[..separator],out var part))
                    {
                        prefix = part;
                        name = name[(separator+1)..];
                    }
                    // Music is local only. Keep these names out of the voice downloader.
                    string? key = name.ToLowerInvariant() switch
                    {
                        "m006" => "Music.Tense",
                        "m007" or "胜利音乐" => "Music.Win",
                        "m004" or "失败音乐" => "Music.Lose",
                        _ => Soundboard.Numbered.GetValueOrDefault(name)
                    };
                    if (key == null)
                    {
                        if (!Aliases.TryGetValue(name,out var cue)) continue;
                        if (cue is "BGM" or "Tense" or "Lobby" or "Regular" or "LowCards") prefix = "Music";
                        if (prefix == "Voice" && cue is "Deal" or "Play" or "Win" or "Lose" or "Spring") prefix = "Effects";
                        key = prefix+"."+cue;
                    }
                    pack.AddClip(key,file);
                }
            }
            Scan(root,"Voice");
            foreach (var dir in Directory.EnumerateDirectories(root))
                if (!File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))
                {
                    if (Groups.TryGetValue(Path.GetFileName(dir),out var group)) Scan(dir,group);
                    else if (Path.GetFileName(dir).Equals("audio", StringComparison.OrdinalIgnoreCase)) Scan(dir,"Voice");
                }

            var json = Path.Combine(root,"pack.json");
            if (!File.Exists(json)) return pack;
            var map = JsonSerializer.Deserialize<Dictionary<string,string[]>>(File.ReadAllText(json));
            if (map == null) throw new InvalidDataException(Tr("音效映射为空。", "The sound map is empty."));
            foreach (var (key, paths) in map)
            {
                var pair = key.Split('.');
                if (pair.Length != 2 || !Groups.TryGetValue(pair[0], out var group) ||
                    !Aliases.TryGetValue(pair[1],out var cue) || paths == null)
                {
                    pack.Warning = Tr("部分映射名称无效，已忽略。", "Some unknown clip names were ignored.");
                    continue;
                }
                List<string> files = [];
                foreach (var path in paths)
                {
                    if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains(':')) continue;
                    var file = Path.GetFullPath(path,root);
                    var parts = Path.GetRelativePath(root,file).Split(Path.DirectorySeparatorChar);
                    if (!IsAudio(file) || parts[0] == ".." || Path.IsPathRooted(parts[0])) continue;
                    string at = root;
                    bool valid = true;
                    foreach (var part in parts)
                    {
                        at = Path.Combine(at,part);
                        if (!Path.Exists(at) || File.GetAttributes(at).HasFlag(FileAttributes.ReparsePoint))
                        { valid = false; break; }
                    }
                    if (valid && File.Exists(file)) files.Add(file);
                }
                if (files.Count > 0) pack._clips[group+"."+cue] = files;
                if (files.Count != paths.Length) pack.Warning = Tr("部分音频缺失或路径无效，已跳过。", "Missing or invalid audio paths were skipped.");
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException
            or InvalidDataException or NotSupportedException or JsonException)
        {
            pack.Warning = ex is InvalidDataException ? ex.Message : Tr("部分素材未载入，请检查目录和 pack.json 格式。", "Some files could not load. Check the folder and pack.json.");
        }
        return pack;
    }
}
