using System;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace TraderShips;

public class TraderShips : Mod {
    public static TraderShipsSettings settings;

    public TraderShips(ModContentPack pack) : base(pack) {
        settings = GetSettings<TraderShipsSettings>();

        try {
            var harmony = new Harmony("com.github.automatic1111.traderships");
            harmony.CreateClassProcessor(typeof(CommsShipRequestPatches)).Patch();
        }
        catch (Exception exception) {
            Log.Warning(
                $"[TraderShips] Could not patch FactionDialogMaker.FactionDialogFor for ship requests: {exception}"
            );
        }
    }

    public override void DoSettingsWindowContents(Rect inRect) {
        base.DoSettingsWindowContents(inRect);
        if (settings != null) { settings.DoSettingsWindowContents(inRect); }
    }

    public override string SettingsCategory() => "TraderShipsTitle".Translate();
}
