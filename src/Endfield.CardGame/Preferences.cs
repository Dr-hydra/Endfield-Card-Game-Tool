// SPDX-License-Identifier: AGPL-3.0-only
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;
using Endfield.CardGame.Vision;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

internal sealed record Preferences
{
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Dr-hydra", "EndfieldCardGame");
    private static readonly string FileName = Path.Combine(Folder,"settings.json");
    internal static readonly string SoundboardFolder = Path.Combine(Folder,"Soundboard");
    public DecisionOptions AI { get; init; } = new(false,
        new("https://api.openai.com/v1", "", CloudProtocol.Responses));
    public Layout Layout { get; init; } = new();
    public bool UseEnglish { get; init; } = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "zh";
    public int Games { get; init; } = 3;
    public bool Dark { get; init; } = true;
    public bool Compact { get; init; }
    public bool Topmost { get; init; } = true;
    public bool UseScreen { get; init; }
    public bool RecordOverlay { get; init; }
    public EmoteOptions Emotes { get; init; } = new();
    // An explicitly saved mute always wins over this first-run default.
    public SoundOptions Sound { get; init; } = new() { Enabled = Soundboard.HasClips(SoundboardFolder) };
    public bool ShowUnplayed { get; init; }
    public bool LogEnabled { get; init; } = true;
    public double Opacity { get; init; } = .96;
    public double BarX { get; init; } = .5;
    public double BarY { get; init; } = .913;
    public bool Motion { get; init; } = true;

    public static Preferences Read()
    {
        try
        {
            if (!File.Exists(FileName)) return new();
            var prefs = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName));
            return prefs is { AI.Remote: not null, Layout.Overrides: not null, Opacity: >= .3 and <= 1 }
                ? prefs with { Sound = prefs.Sound ?? new(), Emotes = prefs.Emotes ?? new() } : new();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        string temp = FileName + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, FileName, true);
    }

    public static void Log(string kind, object data)
    {
        try
        {
            var now = DateTime.Now;
            var file = Path.Combine(Folder, $"session-{now:yyyy-MM-dd}.jsonl");
            Directory.CreateDirectory(Folder);
            File.AppendAllText(file, JsonSerializer.Serialize(new { now, kind, data }) + Environment.NewLine);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

// Generic local Windows credential. Do not include the secret in serialized options or diagnostics.
internal static class KeyStore
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        public string Target;
        public nint Comment;
        public long Modified;
        public uint Size;
        public nint Blob;
        public uint Persist, Count;
        public nint Attributes, Alias;
        public string User;
    }

    private static string Target(CloudOptions remote) => "Dr-hydra/EndfieldCardGame/" + remote.Endpoint.Trim().TrimEnd('/');

    public static string? Read(CloudOptions remote)
    {
        if (!CredReadW(Target(remote), 1, 0, out var data)) return null;
        try
        {
            var item = Marshal.PtrToStructure<Credential>(data);
            return Marshal.PtrToStringUni(item.Blob, (int)item.Size / 2);
        }
        finally { CredFree(data); }
    }

    public static void Store(CloudOptions remote, string value)
    {
        if (value.Length == 0)
        {
            if (!CredDeleteW(Target(remote), 1, 0) && Marshal.GetLastWin32Error() != 1168)
                throw new IOException(Tr("系统未能清除本地密钥。", "Windows could not remove the saved key."));
            return;
        }
        var data = new Credential { Type = 1, Target = Target(remote), Persist = 2, User = "API",
            Size = checked((uint)value.Length * 2), Blob = Marshal.StringToCoTaskMemUni(value) };
        try
        {
            if (!CredWriteW(ref data, 0)) throw new IOException(Tr("系统未能保存本地密钥。", "Windows could not save the key."));
        }
        finally { Marshal.ZeroFreeCoTaskMemUnicode(data.Blob); }
    }

    [DllImport("advapi32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CredWriteW(ref Credential data, uint flags);
    [DllImport("advapi32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CredReadW(string name, uint type, uint flags, out nint ptr);
    [DllImport("advapi32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CredDeleteW(string name, uint type, uint flags);
    [DllImport("advapi32")] private static extern void CredFree(nint ptr);
}
