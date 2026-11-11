using HarmonyLib;
using RecipeManager.Common;
using System.Collections.Generic;
using UnityEngine;
using static RecipeManager.Common.DataObjects;

namespace RecipeManager.Patches
{
    /// <summary>
    /// A crafting station level needed to place a piece. The game only asks for the station itself, so the level is
    /// checked after it: a piece is unknown until a station of that level has been seen, and can only be placed near one.
    /// </summary>
    internal static class PieceStationLevel
    {
        /// <summary>The level each piece needs, by the piece prefab's own Piece component.</summary>
        internal static readonly Dictionary<Piece, int> Levels = new Dictionary<Piece, int>();

        internal static readonly PatchFeature Feature = new PatchFeature(
            "PieceStationLevel",
            "The station level needed to place a piece, set with a piece's minStationLevel.",
            true,
            Users,
            (AccessTools.Method(typeof(Player), nameof(Player.HaveRequirements), new[] { typeof(Piece), typeof(Player.RequirementMode) }), null,
                new HarmonyMethod(typeof(PieceStationLevel), nameof(HaveRequirementsPostfix))));

        private static IEnumerable<string> Users()
        {
            foreach (KeyValuePair<string, PieceModification> entry in PieceUpdater.PiecesToModify)
            {
                PieceModification def = entry.Value;
                if (def != null && (def.action == PieceAction.Modify || def.action == PieceAction.Add) && def.minStationLevel != null)
                {
                    yield return entry.Key;
                }
            }
        }

        private static void HaveRequirementsPostfix(Player __instance, Piece piece, Player.RequirementMode mode, ref bool __result)
        {
            if (!__result || piece == null || piece.m_craftingStation == null || Levels.Count == 0) { return; }
            if (!Levels.TryGetValue(piece, out int level) || level <= 1) { return; }
            string station = piece.m_craftingStation.m_name;
            if (mode == Player.RequirementMode.IsKnown || mode == Player.RequirementMode.CanAlmostBuild)
            {
                // The highest level of the station the player has seen
                __result = __instance.m_knownStations.TryGetValue(station, out int known) && known >= level;
                return;
            }
            if (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoWorkbench)) { return; }
            __result = StationInRange(station, __instance.transform.position, level);
        }

        /// <summary>Whether a station of that name and at least that level is close enough to build next to.</summary>
        private static bool StationInRange(string name, Vector3 point, int level)
        {
            foreach (CraftingStation station in CraftingStation.m_allStations)
            {
                if (station == null || station.m_name != name) { continue; }
                Vector3 at = point;
                at.y = station.transform.position.y;
                if (Vector3.Distance(station.transform.position, at) < station.GetStationBuildRange() && station.GetLevel() >= level) { return true; }
            }
            return false;
        }
    }

    /// <summary>
    /// The hammer finds what it removes, copies and repairs with one ray that passes through the item layer, where small
    /// things that grow, such as mushrooms and flowers, keep every collider. When that ray is aimed at one of them that
    /// WorldPieces made a piece, it is let through to the item layer for that one call, so everything else the hammer aims
    /// at is found as before. Moving their colliders to a layer the hammer sees would also make every wild one stop arrows
    /// and the swing of a weapon.
    /// </summary>
    internal static class WorldPieceReach
    {
        private static int itemMask;
        private static int ItemMask => itemMask != 0 ? itemMask : (itemMask = LayerMask.GetMask("item"));

        /// <summary>Set while the ray is let through, so a call that threw before putting it back is put right by the next.</summary>
        private static bool widened;

        internal static readonly PatchFeature Feature = new PatchFeature(
            "WorldPieceReach",
            "Lets the hammer remove things from the world made into pieces that it cannot otherwise aim at, such as mushrooms.",
            true,
            WorldPieces.ItemLayerUsers,
            (AccessTools.Method(typeof(Player), nameof(Player.RemovePiece)), new HarmonyMethod(typeof(WorldPieceReach), nameof(Prefix)),
                new HarmonyMethod(typeof(WorldPieceReach), nameof(Postfix))),
            (AccessTools.Method(typeof(Player), nameof(Player.CopyPiece)), new HarmonyMethod(typeof(WorldPieceReach), nameof(Prefix)),
                new HarmonyMethod(typeof(WorldPieceReach), nameof(Postfix))),
            (AccessTools.Method(typeof(Player), nameof(Player.UpdateWearNTearHover)), new HarmonyMethod(typeof(WorldPieceReach), nameof(Prefix)),
                new HarmonyMethod(typeof(WorldPieceReach), nameof(Postfix))));

        private static void Prefix(Player __instance)
        {
            PutBack(__instance);
            if (GameCamera.instance == null || !__instance.InPlaceMode()) { return; }
            int mask = __instance.m_removeRayMask;
            if ((mask & ItemMask) != 0) { return; }
            // The game's own ray with the item layer added, which only matters when the first thing it hits is on that layer
            Transform camera = GameCamera.instance.transform;
            if (!Physics.Raycast(camera.position, camera.forward, out RaycastHit hit, 50f, mask | ItemMask)) { return; }
            if (((1 << hit.collider.gameObject.layer) & ItemMask) == 0) { return; }
            if (!WorldPieces.IsOnItemLayer(hit.collider.GetComponentInParent<Piece>())) { return; }
            __instance.m_removeRayMask = mask | ItemMask;
            widened = true;
        }

        private static void Postfix(Player __instance) { PutBack(__instance); }

        private static void PutBack(Player player)
        {
            if (!widened) { return; }
            player.m_removeRayMask &= ~ItemMask;
            widened = false;
        }
    }
}
