using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.Group;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using KamiLib.Extensions;
using Lumina.Excel.Sheets;
using Mappy.Classes;
using Mappy.Extensions;
using BattleNpcSubKind = Dalamud.Game.ClientState.Objects.Enums.BattleNpcSubKind;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace Mappy.MapRenderer;

public partial class MapRenderer
{
    private unsafe void DrawGameObjects()
    {
        if (AgentMap.Instance()->SelectedMapId != AgentMap.Instance()->CurrentMapId) return;

        if (Service.ObjectTable is not { LocalPlayer: { } player }) return;

        if (System.SystemConfig.ShowRadar) {
            if ((Service.Condition.IsBoundByDuty() && System.SystemConfig.ShowRadarInDuties) || !Service.Condition.IsBoundByDuty()) {
                DrawRadar(player);
            }
        }

        var localCompanyTag = player.CompanyTag.TextValue;
        var localHomeWorld = player.HomeWorld.RowId;

        foreach (var obj in Service.ObjectTable.Reverse()) {
            if (!obj.IsTargetable) continue;
            if (GroupManager.Instance()->MainGroup.IsEntityIdInParty(obj.EntityId)) continue;
            if (GroupManager.Instance()->MainGroup.IsEntityIdInAlliance(obj.EntityId)) continue;
            if (Vector3.Distance(obj.Position, player.Position) >= 150.0f) continue;

            var relation = obj is IPlayerCharacter pc && pc.Address != player.Address && System.SystemConfig.ShowPlayers
                ? GetPlayerRelation(pc, localCompanyTag, localHomeWorld)
                : PlayerRelation.None;

            var marker = new MarkerInfo
            {
                Position = (obj.GetMapPosition() -
                            DrawHelpers.GetMapOffsetVector() +
                            DrawHelpers.GetMapCenterOffsetVector()) * Scale,
                Offset = DrawPosition,
                Scale = Scale,
                IconId = obj.ObjectKind switch
                {
                    ObjectKind.Pc when GroupManager.Instance()->MainGroup.MemberCount is 0 && System.SystemConfig.ShowPlayers => 60421,
                    ObjectKind.Pc when System.SystemConfig.ShowPlayers => 60444,
                    ObjectKind.BattleNpc when IsBoss(obj) && obj.TargetObject is null => 60402,
                    ObjectKind.BattleNpc when IsBoss(obj) && obj.TargetObject is not null => 60401,
                    ObjectKind.BattleNpc when obj is { SubKind: (int)BattleNpcSubKind.Combatant, TargetObject: not null } => 60422,
                    ObjectKind.BattleNpc when obj is { SubKind: (int)BattleNpcSubKind.Combatant, TargetObject: null } => 60424,
                    ObjectKind.BattleNpc when obj.SubKind == (int)BattleNpcSubKind.Pet => 60961,
                    ObjectKind.Treasure => 60003,
                    ObjectKind.GatheringPoint => System.GatheringPointIconCache.GetValue(obj.BaseId),
                    ObjectKind.EventObj when IsAetherCurrent(obj) => 60653,
                    _ => 0
                },
                PrimaryText = () => relation switch
                {
                    PlayerRelation.Friend => $"{GetTooltipForGameObject(obj)} (Friend)",
                    PlayerRelation.FcMember => $"{GetTooltipForGameObject(obj)} (FC)",
                    _ => GetTooltipForGameObject(obj),
                },
                HighlightColor = relation switch
                {
                    PlayerRelation.Friend => System.SystemConfig.FriendHighlightColor,
                    PlayerRelation.FcMember => System.SystemConfig.FcMemberHighlightColor,
                    _ => null,
                },
            };

            if (relation is PlayerRelation.None) {
                DrawHelpers.DrawMapMarker(marker);
            }
            else {
                highlightedMarkers.Add(marker);
            }
        }

        foreach (var marker in highlightedMarkers) {
            DrawHelpers.DrawMapMarker(marker);
        }

        highlightedMarkers.Clear();
    }

    private readonly List<MarkerInfo> highlightedMarkers = [];

    private enum PlayerRelation
    {
        None,
        Friend,
        FcMember,
    }

    private static unsafe PlayerRelation GetPlayerRelation(IPlayerCharacter pc, string localCompanyTag, uint localHomeWorld)
    {
        if (System.SystemConfig.HighlightFriends && ((Character*)pc.Address)->IsFriend) return PlayerRelation.Friend;

        if (System.SystemConfig.HighlightFcMembers &&
            localCompanyTag.Length > 0 &&
            pc.HomeWorld.RowId == localHomeWorld &&
            pc.CompanyTag.TextValue == localCompanyTag) return PlayerRelation.FcMember;

        return PlayerRelation.None;
    }

    private void DrawRadar(IPlayerCharacter gameObjectCenter)
    {
        var position = ImGui.GetWindowPos() +
                       DrawPosition +
                       (gameObjectCenter.GetMapPosition() -
                        DrawHelpers.GetMapOffsetVector() +
                        DrawHelpers.GetMapCenterOffsetVector()) * Scale;

        ImGui.GetWindowDrawList().AddCircleFilled(position, 150.0f * Scale, ImGui.GetColorU32(System.SystemConfig.RadarColor));
        ImGui.GetWindowDrawList().AddCircle(position, 150.0f * Scale, ImGui.GetColorU32(System.SystemConfig.RadarOutlineColor));
    }

    private string GetTooltipForGameObject(IGameObject obj)
    {
        return obj switch
        {
            IBattleNpc { Level: > 0 } battleNpc => $"Lv. {battleNpc.Level} {battleNpc.Name}",
            IPlayerCharacter { Level: > 0 } playerCharacter => $"Lv. {playerCharacter.Level} {playerCharacter.Name}",
            _ => obj.ObjectKind switch
            {
                ObjectKind.GatheringPoint => System.GatheringPointNameCache.GetValue((obj.BaseId, obj.Name.ToString())) ?? string.Empty,
                ObjectKind.Treasure => obj.Name.ToString(),
                ObjectKind.EventObj when IsAetherCurrent(obj) => obj.Name.ToString(),
                _ => string.Empty
            },
        };
    }

    private unsafe bool IsAetherCurrent(IGameObject gameObject)
    {
        if (gameObject.ObjectKind is not ObjectKind.EventObj) return false;

        var csEventObject = (GameObject*)gameObject.Address;
        if (csEventObject is null) return false;

        if (csEventObject->EventHandler is null) return false;
        return csEventObject->EventHandler->Info.EventId.ContentId == EventHandlerContent.AetherCurrent;
    }

    private bool IsBoss(IGameObject chara) => Service.DataManager.GetExcelSheet<BNpcBase>().GetRow(chara.BaseId).Rank is 2 or 6;
}