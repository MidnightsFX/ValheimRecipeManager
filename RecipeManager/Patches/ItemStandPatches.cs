using HarmonyLib;
using RecipeManager.Common;
using System.Collections.Generic;
using UnityEngine;

namespace RecipeManager.Patches
{
    /// <summary>
    /// With ItemStandsHoldAnyItem on, the item stands players build take any item that has a model. A stand only takes
    /// the kinds of item it lists, and only shows the model in the item's attach child, which many items lack. The model
    /// ItemModels makes is only handed out while a stand sets up what it shows, because catapults and projectiles look
    /// up the same attach to decide what they take and show.
    /// </summary>
    internal static class ItemStandModels
    {
        /// <summary>Set while a stand that takes anything sets up what it shows.</summary>
        private static bool showing;

        internal static readonly PatchFeature Feature = new PatchFeature(
            "ItemStandModels",
            "Lets the item stands players build hold any item that has a model, set with ItemStandsHoldAnyItem.",
            true,
            Users,
            (AccessTools.Method(typeof(ItemStand), nameof(ItemStand.CanAttach)), null,
                new HarmonyMethod(typeof(ItemStandModels), nameof(CanAttachPostfix))),
            (AccessTools.Method(typeof(ItemStand), nameof(ItemStand.SetVisualItem)), new HarmonyMethod(typeof(ItemStandModels), nameof(ShowPrefix)),
                new HarmonyMethod(typeof(ItemStandModels), nameof(ShowPostfix))),
            (AccessTools.Method(typeof(ItemStand), nameof(ItemStand.GetAttachPrefab)), null,
                new HarmonyMethod(typeof(ItemStandModels), nameof(AttachPostfix))));

        private static IEnumerable<string> Users()
        {
            if (ValConfig.ItemStandsHoldAnyItem != null && ValConfig.ItemStandsHoldAnyItem.Value) { yield return "the ItemStandsHoldAnyItem setting"; }
        }

        /// <summary>
        /// The stands players build take weapons and trophies alike. Boss stones and the holders made for one item, such
        /// as the dragon egg cup, list no kinds at all.
        /// </summary>
        private static bool TakesAnything(ItemStand stand)
        {
            return stand.m_supportedTypes.Contains(ItemDrop.ItemData.ItemType.OneHandedWeapon) && stand.m_supportedTypes.Contains(ItemDrop.ItemData.ItemType.Trophy);
        }

        private static void CanAttachPostfix(ItemStand __instance, ItemDrop.ItemData item, ref bool __result)
        {
            if (__result || item == null || !TakesAnything(__instance) || __instance.IsUnsupported(item)) { return; }
            __result = ItemModels.ForStand(item.m_dropPrefab) != null;
        }

        private static void ShowPrefix(ItemStand __instance) { showing = TakesAnything(__instance); }

        private static void ShowPostfix() { showing = false; }

        private static void AttachPostfix(GameObject item, ref GameObject __result)
        {
            if (!showing || item == null) { return; }
            __result = ItemModels.ForStand(item) ?? __result;
        }
    }
}
