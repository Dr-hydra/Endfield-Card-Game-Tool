// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Cloud;

namespace Endfield.CardGame.Core;

public enum Stage { Lobby, Dealing, Bidding, Playing, Covered, Result }
public enum Entry { None, Home, ChooseMode, Match, Matching, Again }
public readonly record struct Auction(Cards Hand, int Left, int Right, bool Rebid = false)
{
    // Prior seats in turn order. Unknown seats have not acted yet.
    public int[] Previous => new[] { Left, Right }.Where(n => n >= 0).ToArray();
    // Once our first claim has been seen on the table, this is a new
    // yes/no challenge against the current claimant. Two visible claims
    // are not evidence of two consecutive numeric raises.
    public int[] ModelPrior => Rebid && Left == 1 && Right == 1 ? [1] : Previous;
}
public enum DeskKind { Empty, Cards, Pass, Unclear }
public enum PassButton { Absent, Skip, NoMove }

public readonly record struct PointF(double X, double Y);
public readonly record struct CardSlot(int Rank, bool Raised, PointF Center, PointF Click, double Confidence);
public readonly record struct Desk(DeskKind Kind, Cards Cards = default, double Confidence = 0)
{
    public string? CandidateRows { get; init; }
    public bool HasMove => Kind is DeskKind.Cards or DeskKind.Pass;
    public override string ToString() => Kind switch
    {
        DeskKind.Cards => Cards.ToString(), DeskKind.Pass => "-", DeskKind.Unclear => "?", _ => "."
    };
}

// Points are fractions of the current client image, never absolute desktop coordinates.
public sealed record Observation(long Frame, TimeSpan Time, Stage Stage)
{
    public Entry Entry { get; init; }
    public PointF EntryPoint { get; init; }
    public Auction? Bid { get; init; }
    public bool SelfClaimVisible { get; init; }
    // Visible auction labels. A missing label conveys no choice.
    public (int Self, int Left, int Right)? BidLabels { get; init; }
    public Seat? Landlord { get; init; }
    public Cards? Bottom { get; init; }
    public CardCounts Counts { get; init; } = new(-1, -1, -1);
    public Cards? Hand { get; init; }
    public CardSlot[] Slots { get; init; } = [];
    public Cards Selected => Cards.From(Slots.Where(s => s.Raised).Select(s => s.Rank));
    public Desk[] Desks { get; init; } = new Desk[3];
    public Desk At(Seat seat) => Desks[(int)seat];
    public Seat? Clock { get; init; }
    public int? Seconds { get; init; }
    public bool PlayVisible { get; init; }
    public bool PlayLit { get; init; }
    public PassButton Pass { get; init; }
    public PointF PlayPoint { get; init; }
    public PointF PassPoint { get; init; }
    public EmoteView? Emotes { get; init; }
    public bool NoMoveBanner { get; init; }
    public double Confidence { get; init; }
    public string? Warning { get; init; }
    public bool Complete => Stage == Stage.Playing && Landlord != null && Hand != null && Bottom != null &&
                            Counts.Self == Hand.Value.Count && Counts.Left >= 0 && Counts.Right >= 0;
}
