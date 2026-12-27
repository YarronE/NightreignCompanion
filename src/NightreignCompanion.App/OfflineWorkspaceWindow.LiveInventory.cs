using System.Collections.Immutable;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

internal sealed partial class OfflineWorkspaceWindow
{
    private void ImportLiveInventory()
    {
        if (_session.SourceMode == "synthetic") { _status.Text = "合成演示不会混入真实观察。请先新建空白局。"; return; }
        var snapshot = _live?.ConfirmedOwnedSnapshot() ?? [];
        if (snapshot.IsEmpty) { _status.Text = "先在实机窗口查看实际背包，并明确确认主手、副手或携带位置。未定位的详情不会自动算作两件武器。"; return; }
        var form = new WorkspaceForm(this, "读取已确认的实机背包");
        form.Note("将合并下列实际观察，不会自动删除未展示的旧装备。请确认它们属于当前这一局；重名武器与未定位格子仍保留身份限制。");
        foreach (var item in snapshot) form.Note(item.Weapon.DisplayName + " · " + item.Position + " · " + item.Weapon.CapturedAt.ToLocalTime().ToString("HH:mm:ss"));
        form.Check("sameOuting", "这些物品属于当前局，所列持有位置仍正确");
        var revision = _controller.Revision;
        form.OnConfirm = () =>
        {
            if (!form.Checked("sameOuting")) throw new ArgumentException("请确认它们属于当前局且位置仍正确。");
            if (_controller.Revision != revision) throw new InvalidOperationException("工作台状态已变化，请重新读取。");
            var next = _session;
            var inventory = next.Inventory;
            foreach (var observed in snapshot)
            {
                if (observed.SlotId is null || !observed.Weapon.IsResolved) continue;
                // Preserve detail-only prefixes so a manual import cannot prove two physical hands.
                var id = observed.SlotId.StartsWith("detail:", StringComparison.Ordinal) ? observed.SlotId : "live-" + observed.SlotId;
                var sourceId = "live-evidence-" + Guid.NewGuid().ToString("N")[..12];
                next = next with { Sources = next.Sources.Add(sourceId, new() { Title = "实机背包观察，经玩家确认本局与位置", Kind = "manual", Location = "Windows.Graphics.Capture / local OCR", Locator = $"target {observed.Weapon.Target.TargetId}; generation {observed.Weapon.Target.Generation}; frame {observed.Weapon.FrameRevision}; slot {observed.SlotId}; catalog {observed.Weapon.CatalogId}", ObservedAt = observed.Weapon.CapturedAt.ToString("O"), Confidence = "unknown", ConfirmationStatus = "manual-confirmed", NoviceApplicability = "只覆盖已展示的物品；格子、未展示词条与当前版本适用性仍需核对。" }) };
                var position = observed.Position switch { "主手" => EquipmentPosition.MainHand, "副手" => EquipmentPosition.OffHand, _ => EquipmentPosition.Carried };
                var item = new EquipmentItem { Id = id, Name = observed.Weapon.DisplayName, WeaponFamily = observed.Weapon.WeaponFamily ?? "unknown", Confirmed = true, Position = position, SourceIds = [sourceId], Effects = [.. observed.Weapon.VisibleAffixes.Select(e => new RolledEffect { Id = "visible-" + e.CatalogId, Name = e.Name, Confirmed = true, Scope = ActivationScope.Unknown, Condition = ConditionState.Unknown, Stacking = StackingMode.Unknown, SourceIds = [sourceId] }), UnknownEffects(sourceId)] };
                inventory = [.. inventory.Where(old => old.Id != id).Select(old => old.Position == position && position is EquipmentPosition.MainHand or EquipmentPosition.OffHand ? old with { Position = EquipmentPosition.Carried } : old), item];
            }
            next = next with { Inventory = inventory }; ValidateOrThrow(next); Change(next, "已合并实际观察。原始画面时间与来源已保留，未展示的词条没有补齐。");
        }; form.ShowDialog();
    }
}
