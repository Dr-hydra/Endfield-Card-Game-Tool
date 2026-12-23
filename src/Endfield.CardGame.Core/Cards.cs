// SPDX-License-Identifier: AGPL-3.0-only
using System.Numerics;
using System.Text.RegularExpressions;
using Endfield.CardGame.Cloud;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame.Core;

public static class Seats
{
    public static Seat Next(this Seat seat) => (Seat)(((int)seat + 1) % 3);
    public static Seat Previous(this Seat seat) => (Seat)(((int)seat + 2) % 3);
    public static string Label(this Seat seat) => seat.Label(English);
    private static string Label(this Seat seat, bool english) => seat switch
    {
        Seat.Self => english ? "You" : "本人",
        Seat.Left => english ? "Left" : "左侧",
        Seat.Right => english ? "Right" : "右侧",
        _ => english ? "Unknown" : "未知"
    };

    // An edit may have been started before the language changed.
    public static Seat? ReadPrefix(ref string line)
    {
        foreach (var seat in Enum.GetValues<Seat>())
        {
            foreach (var label in new[] { seat.Label(false), seat.Label(true), seat.ToString() })
            {
                if (!line.StartsWith(label, StringComparison.OrdinalIgnoreCase)) continue;
                line = line[label.Length..].TrimStart(' ', '：', ':', '\t');
                return seat;
            }
        }
        return null;
    }
}

// Each nibble holds one rank count in ascending order. Default is the empty set (pass).
public readonly record struct Cards
{
    public const int Small = 13, Big = 14;
    public static readonly string[] Names = ["3","4","5","6","7","8","9","10","J","Q","K","A","2","SJ","BJ"];
    private readonly ulong _data;
    private Cards(ulong data) => _data = data;
    public static readonly Cards Deck = new(0x114444444444444UL);
    public int this[int rank] => (int)((_data >> (4 * rank)) & 15);
    public bool Empty => _data == 0;
    public int Count => (int)((((_data & 0x0F0F0F0F0F0F0F0FUL) + ((_data >> 4) & 0x0F0F0F0F0F0F0F0FUL)) * 0x0101010101010101UL) >> 56);
    public int Highest => Empty ? -1 : BitOperations.Log2(_data) / 4;
    public static Cards Of(int rank, int count = 1)
    {
        if ((uint)rank >= 15 || count < 0 || count > Deck[rank]) throw new ArgumentOutOfRangeException(nameof(rank));
        return new((ulong)count << (rank * 4));
    }

    private const ulong Guards = 0x888888888888888UL;
    public bool Contains(Cards other) => (((_data | Guards) - other._data) & Guards) == Guards;
    public bool CanAdd(Cards other) => new Cards(Deck._data - _data).Contains(other);
    public static Cards operator +(Cards lhs, Cards rhs) => lhs.CanAdd(rhs)
        ? new(lhs._data + rhs._data) : throw new ArgumentException(Tr("相同点数超过一副牌的数量。", "Too many cards of the same rank."));
    public static Cards operator -(Cards lhs, Cards rhs) => lhs.Contains(rhs)
        ? new(lhs._data - rhs._data) : throw new ArgumentException(Tr("扣除的牌超出现有数量。", "Cannot remove more cards than available."));
    public IEnumerable<int> Ranks(bool descending = false)
    {
        for (var i = 0; i < 15; ++i)
        {
            int rank = descending ? 14 - i : i;
            for (int n = this[rank]; n > 0; --n) yield return rank;
        }
    }
    public string[] Tokens() => Ranks(true).Select(r => Names[r]).ToArray();
    public static string Label(int rank) => rank switch { Small => Tr("小王", "SJ"), Big => Tr("大王", "BJ"), _ => Names[rank] };
    public string Display(string separator = " ") => Empty ? Tr("过牌", "Pass") : string.Join(separator, Ranks(true).Select(Label));
    public override string ToString() => string.Join("", Tokens());

    public static Cards From(IEnumerable<int> ranks)
    {
        Cards result = default;
        foreach (var r in ranks) result += Of(r);
        return result;
    }
    public static Cards Parse(string text)
    {
        text = Regex.Replace(text.ToUpperInvariant(), @"[\s,，、]+", "").Replace("大王", "BJ").Replace("小王", "SJ");
        if (text is "" or "-" or "不出" or "放弃" or "过" or "过牌" or "PASS" or "STAND" or "FORFEIT") return default;
        Cards result = default;
        for (int i = 0; i < text.Length;)
        {
            var two = i + 1 < text.Length ? text.Substring(i, 2) : "";
            var token = two is "SJ" or "BJ" or "10" ? two : text[i].ToString();
            var rank = Array.IndexOf(Names, token == "T" ? "10" : token);
            if (rank < 0) throw new FormatException(English ? $"Unknown rank {token}." : $"不认识的点数 {token}。");
            result += Of(rank);
            i += token.Length;
        }
        return result;
    }
}
