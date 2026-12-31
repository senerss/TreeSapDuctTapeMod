using System.Collections;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using RedLoader;
using SonsSdk;
using Endnight.Utilities;
using UnityEngine;
using TheForest.Utils;

namespace TreeSapDuctTapeMod;

// Gives Tree Sap when a tree is chopped down.
public static class TreeReward
{
    private static readonly System.Random Dice = new();

    // Trees that just paid, and when. Stops one tree from paying twice.
    private static readonly Dictionary<IntPtr, DateTime> Paid = new();

    private static bool _watching;

    // When Kelvin (the game calls him Robby) last felled a tree.
    private static DateTime _kelvinFelled = DateTime.MinValue;

    // Ask to be told after the game runs FellTree (the moment a tree is chopped down).
    public static void Watch(int sapId)
    {
        if (_watching) return;
        _sapId = sapId;

        var type = AccessTools.TypeByName("Sons.Gameplay.TreeCutting.TreeCutManager");
        var method = type == null ? null : AccessTools.GetDeclaredMethods(type).FirstOrDefault(m => m.Name == "FellTree");
        if (method == null) { RLog.Error("[TreeSapDuctTapeMod] FellTree not found, trees give no sap"); return; }

        var after = typeof(TreeReward).GetMethod(nameof(OnFell), BindingFlags.Static | BindingFlags.NonPublic);
        new HarmonyLib.Harmony("TreeSapDuctTapeMod.Trees").Patch(method, postfix: new HarmonyMethod(after));
        _watching = true;

        var robby = AccessTools.TypeByName("Sons.Gameplay.Robby");
        var kelvin = robby == null ? null : AccessTools.GetDeclaredMethods(robby)
            .FirstOrDefault(m => m.Name.EndsWith("IRobbyCallbacks_OnFellTree"));
        if (kelvin == null) RLog.Error("[TreeSapDuctTapeMod] Kelvin's tree method not found");
        else
        {
            var note = typeof(TreeReward).GetMethod(nameof(OnKelvinFelled), BindingFlags.Static | BindingFlags.NonPublic);
            new HarmonyLib.Harmony("TreeSapDuctTapeMod.Kelvin").Patch(kelvin, prefix: new HarmonyMethod(note));
        }
        RLog.Msg("[TreeSapDuctTapeMod] Watching for chopped trees");
    }

    private static int _sapId;

    private static void OnKelvinFelled()
    {
        _kelvinFelled = DateTime.UtcNow;
        RLog.Msg("[TreeSapDuctTapeMod] Kelvin felled a tree");
    }

    private static void OnFell(object __instance)
    {
        try
        {
            if (__instance is not Il2CppObjectBase tree) return;
            if (Paid.TryGetValue(tree.Pointer, out var when) && (DateTime.UtcNow - when).TotalSeconds < 60) return;
            Paid[tree.Pointer] = DateTime.UtcNow;

            RLog.Msg("[TreeSapDuctTapeMod] A tree fell");
            RewardSoon(DateTime.UtcNow).RunCoro();
        }
        catch (Exception e) { RLog.Error("[TreeSapDuctTapeMod] Tree reward failed: " + e); }
    }

    // Wait a moment, so we also hear about it if Kelvin did the chopping.
    private static IEnumerator RewardSoon(DateTime fellAt)
    {
        float until = Time.unscaledTime + 1f;
        while (Time.unscaledTime < until) yield return null;

        if (Math.Abs((_kelvinFelled - fellAt).TotalSeconds) < 1)
        {
            RLog.Msg("[TreeSapDuctTapeMod] Kelvin's tree, no sap");
            yield break;
        }

        // 1 sap, plus a 1 in 3 chance of 1 extra.
        int amount = Dice.Next(3) == 0 ? 2 : 1;

        var inventory = LocalPlayer.Inventory;
        int before = inventory.AmountOf(_sapId, false, false);
        inventory.AddItem(_sapId, amount);
        RLog.Msg($"[TreeSapDuctTapeMod] Tree chopped: rolled {amount}, sap {before} -> {inventory.AmountOf(_sapId, false, false)}");
    }
}
