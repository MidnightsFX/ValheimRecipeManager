using Jotunn.Managers;
using System.Collections.Generic;
using UnityEngine;
using static RecipeManager.Common.DataObjects;
using Logger = RecipeManager.Common.Logger;
using Object = UnityEngine.Object;

namespace RecipeManager
{
    /// <summary>
    /// Makes a piece out of an item's model. The piece is a copy of an item stand with the stand's own model taken away
    /// and the item's put where the stand would hold it, so it keeps the stand's health, sounds and the small collider
    /// that rests it against a wall or the ground, which is what it is supported by. An item stand's model is posed the
    /// way the stand shows it. A model ItemModels made from the item on the ground has no such pose, and is moved back
    /// onto the wall or ground the stand rests on. Its cost is the item, refunded, which is what gives the item back
    /// when the piece is removed or destroyed.
    /// </summary>
    internal static class ItemPieces
    {
        private const string WallStand = "itemstand";
        private const string FloorStand = "itemstandh";

        /// <summary>Whether the entry sets anything that only a piece made from an item uses, apart from fromItem.</summary>
        internal static bool SetsModelSettings(PieceModification def)
        {
            return def.mount.HasValue || def.modelRotation != null || def.modelScale.HasValue || def.modelOffset != null;
        }

        /// <summary>
        /// The prepared copy, not yet registered, and the stand it was copied from, which decides the tool it is built
        /// with when the entry sets none. Null when it cannot be made, which is logged.
        /// </summary>
        internal static GameObject Build(string key, PieceModification def, out GameObject source)
        {
            string standName = def.mount == ItemMount.Floor ? FloorStand : WallStand;
            source = PrefabManager.Instance.GetPrefab(standName);
            ItemStand sourceStand = source != null ? source.GetComponent<ItemStand>() : null;
            if (sourceStand == null || sourceStand.m_attachOther == null || source.GetComponent<Piece>() == null)
            {
                Logger.LogError($"Piece '{key}' is made from an item, which needs the game's {standName} to copy, and it could not be found. Skipping.");
                return null;
            }
            GameObject itemPrefab = PrefabManager.Instance.GetPrefab(def.fromItem);
            ItemDrop item = itemPrefab != null ? itemPrefab.GetComponent<ItemDrop>() : null;
            if (item == null)
            {
                Logger.LogError($"Piece '{key}' is made from {def.fromItem}, which {(itemPrefab == null ? "does not exist" : "is not an item")}. Skipping.");
                return null;
            }
            GameObject attachPrefab = ItemModels.OwnAttach(itemPrefab);
            GameObject made = attachPrefab == null ? ItemModels.Make(itemPrefab) : null;
            if (attachPrefab == null && made == null)
            {
                Logger.LogError($"Piece '{key}' is made from {def.fromItem}, which has no model to show, neither on an item stand nor on the ground. Skipping.");
                return null;
            }
            ItemDrop.ItemData data = item.m_itemData;
            Sprite[] icons = data.m_shared.m_icons;
            Sprite icon = PieceUpdater.IconOf(def.prefab, icons != null && icons.Length > 0 ? icons[0] : null, attachPrefab ?? made);
            if (icon == null)
            {
                if (made != null) { Object.DestroyImmediate(made); }
                Logger.LogError($"Piece '{key}' is made from {def.fromItem}, which has no icon or model to draw one from, and a piece needs one to be built. Put one at Textures/{def.prefab}/icon.png. Skipping.");
                return null;
            }
            if (data.m_shared.m_maxQuality > 1 || data.m_shared.m_useDurability)
            {
                Logger.LogWarning($"Piece '{key}' is made from {def.fromItem}, which has upgrade levels or durability. Removing the piece gives back a new one at level 1.");
            }

            GameObject clone = PrefabManager.Instance.CreateClonedPrefab(def.prefab, source);
            ItemStand stand = clone.GetComponent<ItemStand>();
            Transform holder = stand.m_attachOther;
            BoxCollider rest = clone.GetComponentInChildren<BoxCollider>(true);
            // The pose is the first one the stand would show the item in, read before the stand is taken off
            List<ItemStand.OrientationSettings> poses = new List<ItemStand.OrientationSettings>();
            stand.GetOrientationSettings(data, ref poses);
            ItemStand.OrientationSettings pose = poses[0];

            // The stand's model goes, but not the objects holding it, the wear states switch them and none can be missing
            foreach (Renderer renderer in clone.GetComponentsInChildren<Renderer>(true)) { Object.DestroyImmediate(renderer); }
            foreach (MeshFilter filter in clone.GetComponentsInChildren<MeshFilter>(true)) { Object.DestroyImmediate(filter); }
            LODGroup lod = clone.GetComponent<LODGroup>();
            if (lod != null) { Object.DestroyImmediate(lod); }
            Object.DestroyImmediate(stand);

            // Placed the way ItemStand.SetVisualItem places it
            Transform layout = (attachPrefab ?? made).transform;
            Vector3 position = layout.localPosition, scale = layout.localScale;
            Quaternion rotation = layout.localRotation;
            GameObject model = made;
            if (model != null) { model.transform.SetParent(holder, false); }
            else { model = Object.Instantiate(ItemStand.GetAttachGameObject(attachPrefab), holder); }
            model.name = itemPrefab.name;
            model.transform.localPosition = position + pose.m_position;
            model.transform.localRotation = rotation * Quaternion.Euler(pose.m_rotation);
            model.transform.localScale = Vector3.Scale(Vector3.Scale(scale, data.GetScale(1f)), pose.m_scale);
            Turn(key, def, clone.transform, model.transform);
            float surface = rest != null ? Surface(holder, rest) : 0f;
            if (made != null && rest != null) { Rest(model.transform, holder, surface); }
            // An item's colliders are on the item layer, which the hammer cannot aim at. Not solid, so big trophies do not
            // get in the way, and the stand's own collider still does the supporting.
            int nonSolid = LayerMask.NameToLayer("piece_nonsolid");
            bool moved = Offset(key, def, out Vector3 offset);
            if (moved)
            {
                // A stand's model can reach past the stand's collider, as a trophy on the floor does, and the piece then
                // rests on it. Its colliders stay where it was, so the piece is still set down where it would be unmoved.
                if (made == null) { KeepColliders(model, holder, nonSolid); }
                model.transform.position += clone.transform.rotation * offset;
            }
            if (rest != null && (made != null || moved)) { Fit(model, holder, surface, nonSolid); }
            foreach (Collider collider in model.GetComponentsInChildren<Collider>(true)) { collider.gameObject.layer = nonSolid; }

            // The entry's own settings are applied over these with the modifications, and a revert comes back to them
            Piece piece = clone.GetComponent<Piece>();
            piece.m_name = data.m_shared.m_name;
            piece.m_description = data.m_shared.m_description;
            piece.m_icon = icon;
            piece.m_resources = new[] { Refunded(item) };
            return clone;
        }

        /// <summary>One of the item, given back when the piece is removed or destroyed.</summary>
        internal static Piece.Requirement Refunded(ItemDrop item)
        {
            return new Piece.Requirement { m_resItem = item, m_amount = 1, m_recover = true };
        }

        /// <summary>The entry's own turn about the piece's axes, which stay put however the model is posed, and its size.</summary>
        private static void Turn(string key, PieceModification def, Transform piece, Transform model)
        {
            if (def.modelRotation != null)
            {
                if (PieceSnapPoints.TryParse(def.modelRotation, out Vector3 angles))
                {
                    model.rotation = piece.rotation * Quaternion.Euler(angles) * Quaternion.Inverse(piece.rotation) * model.rotation;
                }
                else
                {
                    Logger.LogWarning($"Piece '{key}' sets modelRotation to '{def.modelRotation}', which is not three angles. Write it as x, y, z in degrees, such as -90, 0, 0. It is left out.");
                }
            }
            if (def.modelScale.HasValue)
            {
                if (def.modelScale.Value > 0f) { model.localScale *= def.modelScale.Value; }
                else { Logger.LogWarning($"Piece '{key}' sets modelScale to {def.modelScale.Value}, and it has to be above 0. It is left out."); }
            }
        }

        /// <summary>The entry's own move along the piece's axes, in metres, made after the model is posed and set down.</summary>
        private static bool Offset(string key, PieceModification def, out Vector3 offset)
        {
            offset = Vector3.zero;
            if (def.modelOffset == null) { return false; }
            if (PieceSnapPoints.TryParse(def.modelOffset, out offset)) { return true; }
            Logger.LogWarning($"Piece '{key}' sets modelOffset to '{def.modelOffset}', which is not three distances. Write it as x, y, z in metres, such as 0, 0.5, 0. It is left out.");
            return false;
        }

        /// <summary>
        /// The height, in the holder's space, of the back of the stand's collider, which is what touches the wall or
        /// ground. The holder's y points out of that surface.
        /// </summary>
        private static float Surface(Transform holder, BoxCollider back)
        {
            Matrix4x4 toHolder = holder.worldToLocalMatrix * back.transform.localToWorldMatrix;
            float surface = float.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = back.center + Vector3.Scale(back.size / 2f, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                surface = Mathf.Min(surface, toHolder.MultiplyPoint3x4(corner).y);
            }
            return surface;
        }

        /// <summary>
        /// Centres the model on where the stand holds an item and sets it down on the surface. Without the stand, the
        /// stand's hold point would leave it in the air.
        /// </summary>
        private static void Rest(Transform model, Transform holder, float surface)
        {
            if (!PieceSnapPoints.ModelBounds(holder.gameObject, out Bounds box)) { return; }
            model.localPosition += new Vector3(-box.center.x, surface - box.min.y, -box.center.z);
        }

        /// <summary>A copy of the model with nothing but its colliders, left where the model is.</summary>
        private static void KeepColliders(GameObject model, Transform holder, int layer)
        {
            GameObject copy = Object.Instantiate(model, holder);
            copy.name = "model_colliders";
            // From the last, so a component goes before the ones it depends on
            Component[] parts = copy.GetComponentsInChildren<Component>(true);
            for (int i = parts.Length - 1; i >= 0; i--)
            {
                if (parts[i] is Collider collider) { collider.gameObject.layer = layer; }
                else if (!(parts[i] is Transform)) { Object.DestroyImmediate(parts[i]); }
            }
        }

        /// <summary>
        /// Swaps the model's colliders for one box around what it shows, cut off at the surface. The hammer sets a piece
        /// down on whichever of its colliders reaches furthest into the wall or ground, so a model moved into it, or the
        /// corner of a box turned with it, would lift the piece back out.
        /// </summary>
        private static void Fit(GameObject model, Transform holder, float surface, int layer)
        {
            foreach (Collider collider in model.GetComponentsInChildren<Collider>(true)) { Object.DestroyImmediate(collider); }
            if (!PieceSnapPoints.ModelBounds(holder.gameObject, out Bounds box) || box.max.y <= surface) { return; }
            float bottom = Mathf.Max(box.min.y, surface);
            GameObject outline = new GameObject("model_collider") { layer = layer };
            outline.transform.SetParent(holder, false);
            BoxCollider fitted = outline.AddComponent<BoxCollider>();
            // A flat model, such as feathers drawn on quads, would get a box with no depth
            Vector3 size = Vector3.Max(new Vector3(box.size.x, box.max.y - bottom, box.size.z), Vector3.one * 0.02f);
            fitted.center = new Vector3(box.center.x, bottom + size.y / 2f, box.center.z);
            fitted.size = size;
        }
    }
}
