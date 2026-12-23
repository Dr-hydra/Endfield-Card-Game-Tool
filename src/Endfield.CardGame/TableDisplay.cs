// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Core;
using Endfield.CardGame.Cloud;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

internal sealed record TableDisplay(AssistantState? State, Preferences Options)
{
    public Observation? Frame => State?.Frame;
    public Position? Position => State?.Position;
    public Position? Playing => State?.Outside == false || Position?.Finished == true && Frame?.Stage == Stage.Result ? Position : null;
    public Selection? Pick => State?.Suggestion;
    public string Mode => State?.Automatic is true ? State.Series?.Label ?? Tr("本局自动", "Auto") : Tr("仅提示", "Hints");
    public string Engine => Options.AI.Cloud ? Tr("云端", "Cloud") : Tr("本地 · CPU", "Local · CPU");
    public string Timer => Frame?.Seconds is { } seconds ? $"{seconds:00} s" : "";
    public string Title => State?.Paused == true ? Tr("已暂停", "Paused") : State?.Status ?? Tr("等待读取", "Waiting");
    public string Proposal => Pick == null ? Title : Pick.Move.Cards.Empty ? Frame?.Pass == PassButton.NoMove ? Tr("放弃", "Forfeit") : Tr("不出", "Stand")
        : Pick.Move.Cards.Display(Pick.Move.Cards.Count > 8 ? "" : " ");
    public string Why => State?.Alert ?? (Pick != null && Position != null ? $"{Pick.Move.Name}  /  {Pick.Explanation(Position)}" :
        Frame?.Stage switch
        {
            Stage.Lobby => State?.Series is { Complete:false } ? Tr("连打中，正在核对匹配入口。", "Checking matchmaking for the next game.") : Tr("可手动进入对局，或填写局数后开始连打。", "Join a game or enter a game count to start a series."),
            Stage.Dealing => Tr("等手牌整理完毕后开始记牌。", "Tracking begins when your hand settles."),
            Stage.Bidding => State?.Automatic == true ? Tr("等待本人夺权按钮，AI 将选择争夺或放弃。", "Waiting for the bid buttons. The AI will choose whether to bid.") : Tr("开启本局自动后，AI 将处理叫抢。", "Turn on auto play to let the AI bid."),
            Stage.Covered => Tr("等待遮挡消失，期间停止输入。", "Table blocked. Input is on hold."),
            _ when Playing?.Finished == true => (English ? $"Game over. Recorded {Playing.History.Length} moves." : $"本局结束，共记录 {Playing.History.Length} 次行动。"),
            _ when Playing is { Full: false } => Tr("中途接入，先前记录不完整。", "Joined mid-game. Earlier moves are missing."),
            _ when State != null => Target == "—" ? Tr("正在核对牌面和各方余数。", "Checking cards and remaining counts.") : (English ? $"To beat  /  {Target}" : $"待压  /  {Target}"),
            _ => Tr("连接后，轮到你出牌时会显示建议。", "Connect to see a suggestion on your turn.")
        });
    public string Target => Playing?.Leader is { } lead ? $"{lead.Label()}  {Playing.ToBeat.Display()}" :
        Playing is { Finished: false } ? Tr("自由领出", "Free lead") : "—";
    public string Hand => (Playing?.Hand ?? Frame?.Hand) is { } cards ? cards.Empty ? Tr("已出完", "No cards left") : cards.Display() : "—";
    public string Bottom => (Playing?.Start.Bottom ?? Frame?.Bottom)?.Display() ?? "—";
    public string Role(Seat seat)
    {
        var landlord = Playing?.Landlord ?? Frame?.Landlord;
        return seat.Label() + (landlord.HasValue ? landlord.Value == seat ? Tr(" · 军阀", " · Warlord") : Tr(" · 拓荒者", " · Pioneer") : "");
    }
    public string Count(Seat seat)
    {
        int? n = Playing?.Counts.Get(seat) ?? Frame?.Counts.Get(seat);
        return n is >= 0 ? n.Value.ToString() : "—";
    }
    public string? Total
    {
        get
        {
            if (Playing is not { } p) return null;
            return (Options.ShowUnplayed ? p.Counts.Total() : p.Counts.Left + p.Counts.Right).ToString();
        }
    }
}
