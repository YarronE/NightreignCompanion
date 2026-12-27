using System.Collections.Immutable;

namespace NightreignCompanion.Core;

/// <summary>Original synthetic examples. No game map, thresholds, damage, or drop rates are represented.</summary>
public static class SampleSession
{
    public static SessionDocument Create()
    {
        var sources = ImmutableDictionary<string, SourceReference>.Empty.Add("fixture", new()
        {
            Title = "合成测试数据；不是游戏参数或攻略结论", Kind = "synthetic",
            Location = "samples/novice-session.synthetic.json", Locator = "SampleSession.Create / synthetic fixture v1",
            BuildVersion = "synthetic-v1-not-game", Confidence = "high", ConfirmationStatus = "synthetic",
            NoviceApplicability = "仅用于验证软件过滤与比较；所有门槛、坐标与数值均为人为构造。"
        });
        var player = new PlayerReadiness { Level = 5, Upgrade = 1, Flasks = 2, MaxNoviceBurden = 3 };
        MapNode Node(string id, string name, double x, double y, double reward, double seconds = 20, EncounterRequirements? req = null) => new()
        {
            Id = id, Name = name, Position = new() { X = x, Y = y }, Day = 1,
            ClearanceSeconds = seconds, HasEncounter = req is not null, Requirements = req,
            Rewards = reward > 0 ? [Value("broad", "合成通用价值", reward)] : [], SourceIds = ["fixture"]
        };
        EncounterRequirements Easy() => new() { MinimumLevel = 3, MinimumUpgrade = 1, MinimumFlasks = 1, NoviceBurden = 2, ExpertOnly = false, SourceIds = ["fixture"] };
        MapEdge Edge(string from, string to, double seconds = 20) => new() { From = from, To = to, TravelSeconds = seconds, Confirmed = true, SourceIds = ["fixture"] };
        var nodes = new[]
        {
            Node("start", "合成当前位置", .12, .52, 0, 0) with { IsRewardStop = false },
            Node("church", "合成补给点", .28, .65, 10) with { Tags = ["church"] },
            Node("camp", "合成低负担营地", .46, .68, 20, 30, Easy()),
            Node("value", "合成高通用价值点", .65, .65, 25, 40, Easy()),
            Node("counter", "合成目标对策点", .37, .31, 4, 40, Easy()) with { CounterUtilities = [Value("holy", "合成对策覆盖", 12)] },
            Node("preferred", "合成偏好武器点", .25, .2, 4, 40, Easy()) with { WeaponUtilities = [Value("greatsword", "合成武器偏好", 12)] },
            Node("hard", "合成高收益难战陷阱", .78, .22, 1000, 40, Easy() with { MinimumLevel = 30, NoviceBurden = 9 }),
            Node("unknown", "合成条件未知战斗", .79, .42, 500, 40, Easy() with { MinimumUpgrade = null }),
            Node("expert", "合成高手专用分支", .56, .12, 400, 40, Easy() with { ExpertOnly = true }),
            Node("isolated", "合成未连通备选", .85, .81, 300),
            Node("matchup", "合成缺少当前对策的战斗", .61, .4, 600, 40, Easy() with { RequiredCounterTags = ["holy"] })
        };
        var current = Item("held-blade", "合成当前短剑", "dagger", 8, 4, 0, 0, 0) with
        {
            Position = EquipmentPosition.MainHand,
            Effects = [new() { Id = "old-carried", Name = "合成携带词条", Confirmed = true, Utility = 2, Scope = ActivationScope.Carried, Condition = ConditionState.Satisfied, Stacking = StackingMode.Unique, StackingKey = "carried-a", SourceIds = ["fixture"] }]
        };
        var inactive = Item("held-passive", "合成背包物品", "tool", 0, 0, 0, 0, 0) with
        {
            Position = EquipmentPosition.Carried,
            Effects = [new() { Id = "inactive-hand", Name = "合成需要手持的词条", Confirmed = true, Utility = 100, Scope = ActivationScope.InHand, Condition = ConditionState.Satisfied, Stacking = StackingMode.Unique, StackingKey = "inactive-a", SourceIds = ["fixture"] }]
        };
        var sword = Item("orb-sword", "合成球体大剑", "greatsword", 14, 8, 1, 2, 8) with
        {
            Effects = [new() { Id = "sword-hand", Name = "合成手持词条", Confirmed = true, Utility = 3, Scope = ActivationScope.InHand, Condition = ConditionState.Satisfied, Stacking = StackingMode.Unique, StackingKey = "hand-a", SourceIds = ["fixture"] }]
        };
        var bow = Item("orb-bow", "合成球体弓", "bow", 13, 0, 12, 6, 0);
        return new()
        {
            SourceMode = "synthetic", MapId = "synthetic-diagram-not-game-map", Day = 1, CurrentNodeId = "start", Player = player,
            Intent = new() { CharacterId = "近战角色A", TargetTag = "holy", PreferredWeaponFamily = "greatsword", Objective = PlanningObjective.OverallValue },
            TimeBudgetSeconds = 400, ReserveSeconds = 40, Nodes = [.. nodes], Sources = sources,
            Edges = [Edge("start", "church"), Edge("church", "camp"), Edge("camp", "value"), Edge("start", "counter", 40), Edge("counter", "church"), Edge("start", "preferred", 50), Edge("preferred", "church"), Edge("start", "hard"), Edge("start", "unknown"), Edge("start", "expert"), Edge("counter", "matchup")],
            Inventory = [current, inactive], InventoryCapacity = 8, InventoryCapacitySourceIds = ["fixture"],
            OrbCandidates = [sword, bow, Item("orb-unknown", "合成词条未知候选", "greatsword", 50, 20, 20, 10, 10) with
                { Effects = [new() { Id = "unknown-effect", Name = "合成叠加未知词条", Confirmed = true, Utility = 200, Scope = ActivationScope.InHand, Condition = ConditionState.Satisfied, Stacking = StackingMode.Unknown, StackingKey = "unknown-a", SourceIds = ["fixture"] }] },
                Item("pool-only", "合成掉落池占位", "greatsword", 9999, 999, 999, 999, 999) with { Confirmed = false, IsPoolOnly = true }]
        };
    }

    public static SessionDocument CreateManualTemplate() => new()
    {
        SourceMode = "manual", MapId = "manual-map-unconfirmed", Day = 1, CurrentNodeId = "current",
        Intent = new() { CharacterId = "未选择" }, Player = new(), TimeBudgetSeconds = null, ReserveSeconds = null,
        Nodes = [new() { Id = "current", Name = "当前位置待确认", IsRewardStop = false, SourceIds = ["manual-input"] }],
        Sources = ImmutableDictionary<string, SourceReference>.Empty.Add("manual-input", new()
        {
            Title = "空白人工确认模板", Kind = "manual", Location = "manual-session-template.json",
            Locator = "尚未录入位置、连接、时间或背包", BuildVersion = null, Confidence = "unknown",
            ConfirmationStatus = "unconfirmed", NoviceApplicability = "必须先确认真实状态与来源；此模板不提供任何游戏结论。"
        })
    };

    private static SourcedValue Value(string key, string label, double value) => new() { Key = key, Label = label, Value = value, SourceIds = ["fixture"] };

    private static EquipmentItem Item(string id, string name, string family, double basis, double melee, double ranged, double counter, double preferred) => new()
    {
        Id = id, Name = name, WeaponFamily = family, Confirmed = true, BaseUtility = basis, SourceIds = ["fixture"],
        CharacterUtilities = [Value("近战角色A", "合成近战角色适性", melee), Value("远程角色B", "合成远程角色适性", ranged)],
        CounterUtilities = [Value("holy", "合成对策覆盖", counter)], WeaponUtilities = [Value("greatsword", "合成武器偏好", preferred)],
        Tactics = [new() { CharacterId = "近战角色A", Text = "等待目标动作结束后再出手，完成一轮攻击就观察退路。", Conditions = "目标动作已结束，周围有可退出的空间。", Condition = ConditionState.Satisfied, SourceIds = ["fixture"] },
            new() { CharacterId = "远程角色B", Text = "先保持视野和退路，再在目标动作结束后尝试一次攻击。", Conditions = "已保持目标视野，身后有可用的退路。", Condition = ConditionState.Satisfied, SourceIds = ["fixture"] }]
    };
}
