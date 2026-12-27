using NightreignCompanion.Core;

internal static class RelicChecks
{
    internal static void Run(Action<string,Action> check)
    {
        void Require(bool value) { if (!value) throw new Exception("Relic recommendation differed from expected."); }
        check("native plain relic stats normalize without negative or conditional guesses",()=>
        {
            Require(OpeningRelicAdvisor.Read("生命力＋１","追踪者","稳健").Category=="health");
            Require(OpeningRelicAdvisor.Read("耐力＋２","追踪者","稳健").Category=="stamina");
            Require(OpeningRelicAdvisor.Read("降低生命力＋１","追踪者","稳健").Drawback);
            Require(OpeningRelicAdvisor.Read("生命力＋１，受到伤害增加","追踪者","稳健").Category=="unknown");
        });
        var hp = new OwnedRelic("a","测试红石",RelicColor.Red,["提升血量上限"]);
        check("unconfirmed elemental weapon and item prerequisites remain known with no assumed benefit", () =>
        {
            foreach (var caption in new[] { "提升魔力属性攻击力＋２", "提升火属性攻击力", "提升雷属性攻击力", "提升圣属性攻击力＋２",
                "出击时，会持有“坚盾油脂”", "涂抹油脂类道具时，能额外提升物理攻击力", "道具效用能扩及我方人物",
                "提升投掷小刀的攻击力", "以重刺剑攻击时，恢复血量" })
            {
                var reading = OpeningRelicAdvisor.Read(caption,"守护者","稳健");
                Require(reading.Category != "unknown" && !reading.Drawback && reading.Priority == 0);
                Require(OpeningRelicAdvisor.Read(caption + "，降低生命力","守护者","稳健").Drawback);
            }
        });
        check("shop utility never overrides a weapon-art replacement or unknown caption", () =>
        {
            var discount = "在出击期间，减少于商店购物时所需的卢恩";
            var item = hp with { Effects = ["以重刺剑攻击时，恢复血量", "提升投掷小刀的攻击力", discount] };
            var state = new OpeningRelics { Slots = [RelicColor.Red,RelicColor.Blue,RelicColor.Yellow], Owned = [item] };
            Require(OpeningRelicAdvisor.Recommend(state).Slots[0]?.Id == item.Id);
            var replacement = "出击时，武器战技改为“寒气冻雾”※仅限能使用的武器类别";
            Require(OpeningRelicAdvisor.Read(replacement,"守护者","稳健").Drawback);
            Require(OpeningRelicAdvisor.Recommend(state with { Owned=[item with { Effects=[discount,replacement] }] }).Slots.All(r => r is null));
            Require(OpeningRelicAdvisor.Recommend(state with { Owned=[item with { Effects=[discount,"测试未解释词条"] }] }).Slots.All(r => r is null));
        });
        check("verified passive recovery cooldown and elemental defense captions have bounded readings", () =>
        {
            foreach (var caption in new[] { "持续恢复血量", "提升精力恢复速度", "自然累积绝招量表＋３", "缩短技艺的冷却时间＋２",
                "攻击命中时，能恢复精力＋１", "提升魔力属性减伤率＋２", "提升火属性减伤率", "提升雷属性减伤率", "提升圣属性减伤率" })
            {
                var reading = OpeningRelicAdvisor.Read(caption, "铁眼", "稳健");
                Require(reading.Priority > 0 && !reading.Drawback && reading.Category != "unknown");
                Require(OpeningRelicAdvisor.Read(caption + "，但降低生命力", "铁眼", "稳健").Drawback);
            }
        });
        check("conditional effects retain prerequisites and weapon-art replacement is reviewed", () =>
        {
            Require(OpeningRelicAdvisor.Read("防御成功时，能累积绝招量表", "铁眼", "稳健").Priority == 0);
            Require(OpeningRelicAdvisor.Read("防御成功时，能累积绝招量表", "铁眼", "防御反击").Priority > 0);
            Require(OpeningRelicAdvisor.Read("灵巧＋３", "铁眼", "稳健").Priority == 0);
            Require(OpeningRelicAdvisor.Read("出击时，会持有“雷油脂”", "铁眼", "稳健").Category == "starting-lightning-grease");
            Require(OpeningRelicAdvisor.Read("出击时，武器战技改为“忍耐”\n※仅限能使用的武器类别", "铁眼", "稳健").Drawback);
            Require(OpeningRelicAdvisor.Read("未知条件下，提升火属性减伤率", "铁眼", "稳健").Category == "unknown");
        });
        check("a harmless attribute clause no longer excludes an otherwise supported relic", () =>
        {
            var relic = hp with { Effects = ["灵巧＋３", "自然累积绝招量表＋３"] };
            var supported = new OpeningRelics { Slots = [RelicColor.Red, RelicColor.Blue, RelicColor.Green], Owned = [relic] };
            Require(OpeningRelicAdvisor.Recommend(supported).Slots[0]?.Id == relic.Id);
            Require(OpeningRelicAdvisor.Recommend(supported with { Owned = [relic with { Effects = ["自然累积绝招量表＋３", "未知词条"] }] }).Slots.All(item => item is null));
        });
        var stamina = new OwnedRelic("b","测试蓝石",RelicColor.Blue,["提升精力上限"]);
        var jump = new OwnedRelic("c","测试绿石",RelicColor.Green,["强化跳跃攻击"]);
        var state = new OpeningRelics {Style="跳跃攻击",Slots=[RelicColor.Red,RelicColor.Blue,RelicColor.Universal],Owned=[hp,stamina,jump]};
        check("relic colors, universal slot and real physical identity",()=>
        { var plan=OpeningRelicAdvisor.Recommend(state); Require(plan.Ready && plan.Slots.Select(r=>r?.Id).SequenceEqual(new[]{"a","b","c"})); });
        check("unknown vessel withholds concrete combination",()=>Require(!OpeningRelicAdvisor.Recommend(state with {Slots=[RelicColor.Unknown,RelicColor.Blue,RelicColor.Green]}).Ready));
        check("one physical relic cannot fill repeated or universal slots",()=>Require(OpeningRelicAdvisor.Recommend(state with {Owned=[hp],Slots=[RelicColor.Red,RelicColor.Universal,RelicColor.Red]}).Slots.Count(r=>r is not null)==1));
        check("duplicate effects cannot masquerade as additive damage or utility",()=>Require(OpeningRelicAdvisor.Recommend(state with {Owned=[hp,hp with {Id="b"},hp with {Id="c"}],Slots=[RelicColor.Red,RelicColor.Red,RelicColor.Red]}).Slots.Count(r=>r is not null)==1));
        check("different-character exclusives and unmatched playstyle have no priority",()=>Require(OpeningRelicAdvisor.Read("【追踪者】技艺的使用次数＋１","铁眼","稳健").Priority==0 && OpeningRelicAdvisor.Read("强化跳跃攻击","追踪者","稳健").Priority==0));
        check("negative conditional and unknown effects do not become health bonuses",()=>
        { foreach(var text in new[]{"降低血量上限","每次打倒大教堂的强敌，能提升血量上限","未知效果","提升血量上限但降低防御"}) Require(OpeningRelicAdvisor.Read(text,"追踪者","稳健").Priority==0); });
        check("unknown or drawback clauses prevent automatic equipping",()=>
        { foreach(var text in new[]{"未知效果","降低血量上限"}) Require(OpeningRelicAdvisor.Recommend(state with {Owned=[hp with {Effects=["提升精力上限",text]}]}).Slots.All(r=>r is null)); });
        check("role action requires matching family and keeps captions normalized",()=>Require(OpeningRelicAdvisor.Read("【追踪者】发动技艺时，轻攻击能使出\n　缠绕火焰的追加攻击（仅限大剑）","追踪者","大剑").Priority>0 && OpeningRelicAdvisor.Read("【追踪者】技艺的使用次数＋１","追踪者","稳健").Priority>0));
        check("color incompatibility cannot recommend an owned item",()=>Require(OpeningRelicAdvisor.Recommend(state with {Slots=[RelicColor.Yellow,RelicColor.Yellow,RelicColor.Yellow]}).Slots.All(r=>r is null)));
        check("malformed duplicate identities rejected",()=>
        { bool rejected=false; try {OpeningRelicAdvisor.Validate(state with {Owned=[hp,hp]});} catch(ArgumentException) {rejected=true;} Require(rejected); });
        check("style changes rerank actual owned choices",()=>
        { var shared=state with {Owned=[hp,jump],Slots=[RelicColor.Universal,RelicColor.Blue,RelicColor.Blue]}; Require(OpeningRelicAdvisor.Recommend(shared).Slots[0]?.Id=="a"); var caster=hp with {Id="fp",Effects=["提升专注值上限","强化魔法"]}; Require(OpeningRelicAdvisor.Recommend(shared with {Style="施法",Owned=[hp,caster]}).Slots[0]?.Id=="fp"); });
    }
}
