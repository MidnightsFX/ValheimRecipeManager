using Jotunn.Managers;
using System.Collections.Generic;
using UnityEngine;
using static RecipeManager.Common.DataObjects;
using Logger = RecipeManager.Common.Logger;
using Object = UnityEngine.Object;

namespace RecipeManager
{
    /// <summary>
    /// Makes something the world saves that is not a piece, such as a berry bush or a rock, into one when a Modify puts it
    /// in a tool, so the tool builds the game's own prefab. What gets built is the same thing that grows in the wild, so
    /// it stays when the entry or the mod is gone, and a player without the entry sees it as usual. Every wild one is a
    /// piece too, which the hammer can remove. The Piece stays on the prefab for the session: taking the entry out takes
    /// it out of its tool on the next reload, and only a restart takes the Piece away. An Add that copies one makes the
    /// copy a piece instead, leaving the world's own alone.
    /// </summary>
    internal static class WorldPieces
    {
        /// <summary>The prefabs given a Piece this session, by prefab name.</summary>
        private static readonly HashSet<string> Made = new HashSet<string>();

        /// <summary>
        /// Those of them with colliders on the item layer, by prefab name, with the entry that made each. Small things such
        /// as mushrooms and flowers have every collider there, and the hammer's ray passes through it, so the WorldPieceReach
        /// patch lets it find them. Kept for the session, as the Piece is.
        /// </summary>
        private static readonly Dictionary<string, string> OnItemLayer = new Dictionary<string, string>();

        /// <summary>The entries that made a piece the hammer needs the WorldPieceReach patch to aim at.</summary>
        internal static IEnumerable<string> ItemLayerUsers() { return OnItemLayer.Values; }

        /// <summary>Whether the piece is one of those made here that the hammer cannot aim at on its own.</summary>
        internal static bool IsOnItemLayer(Piece piece)
        {
            return OnItemLayer.Count > 0 && piece != null && OnItemLayer.ContainsKey(Utils.GetPrefabName(piece.gameObject));
        }

        /// <summary>
        /// Gives the prefab a Modify changes a Piece when it has none and the entry puts it in a tool. Run before every
        /// entry is tracked. False when it is not a piece and cannot be made one, which is logged, so the entry is skipped.
        /// </summary>
        internal static bool Prepare(string key, PieceModification def)
        {
            if (def.action != PieceAction.Modify || string.IsNullOrEmpty(def.prefab)) { return true; }
            GameObject prefab = PrefabManager.Instance.GetPrefab(def.prefab);
            // A prefab that is missing is reported when the entry is tracked
            if (prefab == null) { return true; }
            Piece piece = prefab.GetComponent<Piece>();
            if (piece == null) { return Make(key, def, prefab); }
            // The tool was not found when it was made
            if (Made.Contains(prefab.name) && !piece.m_placeEffect.HasEffects()) { piece.m_placeEffect = PlaceEffectOf(def.pieceTable); }
            return true;
        }

        private static bool Make(string key, PieceModification def, GameObject prefab)
        {
            if (string.IsNullOrEmpty(def.pieceTable))
            {
                Logger.LogWarning($"Piece modification '{key}' changes {prefab.name}, which is not a piece. Set pieceTable to the tool that builds it, such as Cultivator, to make it one. It will be skipped.");
                return false;
            }
            string notBuildable = WhyNotBuildable(prefab);
            if (notBuildable != null)
            {
                Logger.LogWarning($"Piece modification '{key}' changes {prefab.name}, which {notBuildable}. It will be skipped.");
                return false;
            }
            ItemDrop picked = PickedItem(prefab);
            Sprite icon = PieceUpdater.IconOf(prefab.name, FirstIcon(picked), prefab);
            if (icon == null)
            {
                Logger.LogWarning($"Piece modification '{key}' makes {prefab.name} a piece, but it has no model to draw an icon from, and a piece needs one to be built. Put one at Textures/{prefab.name}/icon.png. It will be skipped.");
                return false;
            }

            // The entry's own settings are applied over these, and a revert comes back to them
            Piece piece = AddPiece(prefab, NameOf(prefab, picked), icon, def.pieceTable);
            // Set where it is aimed, as the game's saplings are, since what grows in the wild stands on its own origin
            piece.m_clipGround = true;
            Made.Add(prefab.name);
            Logger.LogInfo($"Piece modification '{key}' made {prefab.name} a piece so a tool can build it. Every {prefab.name} in the world is one now, and the hammer can remove them.");
            if (HasItemLayerCollider(prefab))
            {
                OnItemLayer[prefab.name] = key;
                Common.PatchManager.Refresh();
            }
            return true;
        }

        /// <summary>Why something in the world cannot be built as a piece, worded to follow "which", or null when it can.</summary>
        internal static string WhyNotBuildable(GameObject prefab)
        {
            if (prefab.GetComponent<ItemDrop>() != null)
            {
                return $"is an item, not a piece. Use 'action: Add' with 'fromItem: {prefab.name}' to make a piece of it";
            }
            // Placed, it would be gone the next time its area loads, and the hammer only removes what the world saves
            ZNetView view = prefab.GetComponent<ZNetView>();
            if (view == null || !view.m_persistent) { return "is not a piece and is not saved with the world, so it cannot be built"; }
            return null;
        }

        /// <summary>A Piece for something in the world that has none, built with the sounds of <paramref name="tool"/>.</summary>
        internal static Piece AddPiece(GameObject prefab, string name, Sprite icon, string tool)
        {
            Piece piece = prefab.AddComponent<Piece>();
            piece.m_name = name;
            piece.m_icon = icon;
            piece.m_placeEffect = PlaceEffectOf(tool);
            return piece;
        }

        /// <summary>
        /// Makes a copy of something in the world a piece. What only suits the world's own goes: the loot it drops when
        /// broken, which would come back every time the copy is rebuilt, the physics that drops it to the ground, and its
        /// hover text, which becomes the piece's name and would hide a container.
        /// </summary>
        internal static void FromWorldObject(string key, GameObject clone, Sprite icon, string tool)
        {
            List<string> removed = new List<string>();
            string name = clone.name;
            HoverText label = clone.GetComponent<HoverText>();
            if (label != null)
            {
                if (!string.IsNullOrEmpty(label.m_text)) { name = label.m_text; }
                Object.DestroyImmediate(label);
                removed.Add("hover text");
            }
            foreach (DropOnDestroyed loot in clone.GetComponentsInChildren<DropOnDestroyed>(true))
            {
                Object.DestroyImmediate(loot);
                if (!removed.Contains("loot")) { removed.Add("loot"); }
            }
            StaticPhysics physics = clone.GetComponent<StaticPhysics>();
            if (physics != null)
            {
                Object.DestroyImmediate(physics);
                removed.Add("falling");
            }
            AddPiece(clone, name, icon, tool);
            Logger.LogInfo($"Piece '{key}' made {clone.name} a piece{(removed.Count > 0 ? $", without the world object's {string.Join(", ", removed)}" : "")}.");
        }

        private static bool HasItemLayerCollider(GameObject prefab)
        {
            int item = LayerMask.NameToLayer("item");
            foreach (Collider collider in prefab.GetComponentsInChildren<Collider>(true))
            {
                if (collider.gameObject.layer == item) { return true; }
            }
            return false;
        }

        /// <summary>What picking the prefab gives, such as a berry bush's berries. Null for one that cannot be picked.</summary>
        private static ItemDrop PickedItem(GameObject prefab)
        {
            Pickable pickable = prefab.GetComponent<Pickable>();
            return pickable != null && pickable.m_itemPrefab != null ? pickable.m_itemPrefab.GetComponent<ItemDrop>() : null;
        }

        private static Sprite FirstIcon(ItemDrop item)
        {
            Sprite[] icons = item != null ? item.m_itemData.m_shared.m_icons : null;
            return icons != null && icons.Length > 0 ? icons[0] : null;
        }

        /// <summary>The name the game shows when it is looked at, as Pickable.GetHoverName gives it, or its prefab name.</summary>
        private static string NameOf(GameObject prefab, ItemDrop picked)
        {
            Pickable pickable = prefab.GetComponent<Pickable>();
            if (pickable != null && !string.IsNullOrEmpty(pickable.m_overrideName)) { return pickable.m_overrideName; }
            return picked != null ? picked.m_itemData.m_shared.m_name : prefab.name;
        }

        /// <summary>
        /// The sounds and effects of building with the tool, copied from the first of its pieces that has any, so the piece
        /// is not built in silence. Empty when the tool is not found or none of its pieces has any.
        /// </summary>
        private static EffectList PlaceEffectOf(string tool)
        {
            PieceTable table = PieceTables.Loaded(tool);
            if (table != null && table.m_pieces != null)
            {
                foreach (GameObject prefab in table.m_pieces)
                {
                    Piece other = prefab != null ? prefab.GetComponent<Piece>() : null;
                    if (other == null || other.m_placeEffect == null || !other.m_placeEffect.HasEffects()) { continue; }
                    return new EffectList { m_effectPrefabs = (EffectList.EffectData[])other.m_placeEffect.m_effectPrefabs.Clone() };
                }
            }
            return new EffectList();
        }
    }
}
