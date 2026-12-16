using HarmonyLib;
using RimWorld;
using Verse;

namespace TraderShips;

[HarmonyPatch(
    typeof(FactionDialogMaker),
    nameof(FactionDialogMaker.FactionDialogFor),
    typeof(Pawn),
    typeof(Faction)
)]
static class CommsShipRequestPatches {
    static void Postfix(DiaNode __result, Pawn negotiator, Faction faction) {
        CommsShipRequest.AppendAsSubmenu(__result, negotiator, faction);
    }
}
