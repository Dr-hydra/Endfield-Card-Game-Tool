// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Core;
using Endfield.CardGame.Cloud;

namespace Endfield.CardGame;

internal sealed record TableDisplay(AssistantState? State, Preferences Options)
{
    public Observation? Frame => State?.Frame;
    public Position? Position => State?.Position;
    public Position? Playing => State?.Outside == false || Position?.Finished == true && Frame?.Stage == Stage.Result ? Position : null;
    public Selection? Pick => State?.Suggestion;
    public string Mode => State?.Automatic is true ? State.Series?.Label ?? "本局自动" : "仅提示";
    public string Engine => Options.AI.Cloud ? "云端" : "本地 · CPU";
    public string Timer => Frame?.Seconds is { } seconds ? $"{seconds:00} s" : "";
    public string Title => State?.Paused == true ? "已暂停" : State?.Status ?? "等待读取";
    public string Proposal => Pick == null ? Title : Pick.Move.Cards.Empty ? Frame?.Pass == PassButton.NoMove ? "放弃" : "不出"
        : Pick.Move.Cards.Display(Pick.Move.Cards.Count > 8 ? "" : " ");
    public string Why => State?.Alert ?? (Pick != null && Position != null ? $"{Pick.Move.Name}  /  {Pick.Explanation(Position)}" :
        Frame?.Stage switch
        {
            Stage.Lobby => State?.Series is { Complete:false } ? "连打中，正在核对匹配入口。" : "可手动进入对局，或填写局数后开始连打。",
            Stage.Dealing => "等手牌整理完毕后开始记牌。",
            Stage.Bidding => State?.Automatic == true ? "等待本人夺权按钮，AI 将选择争夺或放弃。" : "开启本局自动后，AI 将处理叫抢。",
            Stage.Covered => "等待遮挡消失，期间停止输入。",
            _ when Playing?.Finished == true => $"本局结束，共记录 {Playing.History.Length} 次行动。",
            _ when Playing is { Full: false } => "中途接入，先前记录不完整。",
            _ when State != null => Target == "—" ? "正在核对牌面和各方余数。" : $"待压  /  {Target}",
            _ => "连接后，轮到你出牌时会显示建议。"
        });
    public string Target => Playing?.Leader is { } lead ? $"{lead.Label()}  {Playing.ToBeat.Display()}" :
        Playing is { Finished: false } ? "自由领出" : "—";
    public string Hand => (Playing?.Hand ?? Frame?.Hand) is { } cards ? cards.Empty ? "已出完" : cards.Display() : "—";
    public string Bottom => (Playing?.Start.Bottom ?? Frame?.Bottom)?.Display() ?? "—";
    public string Role(Seat seat)
    {
        var landlord = Playing?.Landlord ?? Frame?.Landlord;
        return seat.Label() + (landlord.HasValue ? landlord.Value == seat ? " · 军阀" : " · 拓荒者" : "");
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
