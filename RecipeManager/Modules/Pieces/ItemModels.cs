using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RecipeManager
{
    /// <summary>
    /// The model an item is shown with on an item stand or as a piece made from it. The game keeps it in the item's
    /// attach child, which many items lack, such as spices, ores and hides, and some keep switched off, such as the
    /// vial and lanterns. For those it is made from the model the item has lying on the ground, centred and resting on
    /// its base, laid out the way an attach is.
    /// </summary>
    internal static class ItemModels
    {
        /// <summary>The made models item stands show, by item prefab, null for an item with no model at all.</summary>
        private static readonly Dictionary<GameObject, GameObject> ForStands = new Dictionary<GameObject, GameObject>();
        private static GameObject container;

        /// <summary>Inactive, so nothing on a copy wakes up and the copies stay out of the world.</summary>
        private static Transform Container
        {
            get
            {
                if (container == null)
                {
                    container = new GameObject("RecipeManager item models");
                    container.SetActive(false);
                    Object.DontDestroyOnLoad(container);
                }
                return container.transform;
            }
        }

        /// <summary>The item's own attach when something in it is drawn, otherwise null.</summary>
        internal static GameObject OwnAttach(GameObject itemPrefab)
        {
            // Not ItemStand.GetAttachPrefab, which the item stand patch makes return the models made here
            Transform attach = itemPrefab.transform.Find("attach");
            return attach != null && Draws(ItemStand.GetAttachGameObject(attach.gameObject)) ? attach.gameObject : null;
        }

        /// <summary>
        /// A new model laid out as an attach is, made from the one the item has on the ground, or from its attach with
        /// the parts the game keeps switched off turned on when that shows nothing. Null when there is neither.
        /// </summary>
        internal static GameObject Make(GameObject itemPrefab)
        {
            GameObject copy = Object.Instantiate(itemPrefab, Container);
            KeepOnlyTheModel(copy);
            if (!PieceSnapPoints.ModelBounds(copy, out _))
            {
                Object.DestroyImmediate(copy);
                Transform attach = itemPrefab.transform.Find("attach");
                if (attach == null) { return null; }
                copy = Object.Instantiate(ItemStand.GetAttachGameObject(attach.gameObject), Container);
                copy.SetActive(true);
                foreach (Renderer renderer in copy.GetComponentsInChildren<Renderer>(true))
                {
                    renderer.enabled = true;
                    for (Transform part = renderer.transform; part != copy.transform; part = part.parent) { part.gameObject.SetActive(true); }
                }
            }
            return Wrap(copy, itemPrefab);
        }

        /// <summary>What an item stand shows the item with: its own attach, or a model made once and kept.</summary>
        internal static GameObject ForStand(GameObject itemPrefab)
        {
            if (itemPrefab == null) { return null; }
            GameObject own = OwnAttach(itemPrefab);
            if (own != null) { return own; }
            if (!ForStands.TryGetValue(itemPrefab, out GameObject made))
            {
                made = Make(itemPrefab);
                ForStands[itemPrefab] = made;
            }
            return made;
        }

        /// <summary>Drops the models made for item stands, so ones made again show the items' current textures.</summary>
        internal static void Forget()
        {
            foreach (GameObject made in ForStands.Values)
            {
                if (made != null) { Object.DestroyImmediate(made); }
            }
            ForStands.Clear();
        }

        private static bool Draws(GameObject model)
        {
            if (!model.activeSelf) { return false; }
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.enabled && PieceSnapPoints.Shown(renderer.transform, model.transform)) { return true; }
            }
            return false;
        }

        /// <summary>
        /// Takes away all of a copied item that is not its model on the ground: the item itself, its pickup sparkles, which
        /// would also hide the build preview, and its worn mesh. What it holds for being cooked or carried stays, a few
        /// items show nothing else.
        /// </summary>
        private static void KeepOnlyTheModel(GameObject copy)
        {
            ItemDrop item = copy.GetComponent<ItemDrop>();
            List<GameObject> unwanted = new List<GameObject>();
            foreach (Transform child in copy.transform)
            {
                if (!child.gameObject.activeSelf || child.name == "attach_skin") { unwanted.Add(child.gameObject); }
            }
            if (item != null)
            {
                unwanted.Add(item.m_pieceDisabledObj);
                unwanted.Add(item.m_pieceEnableObj);
            }
            foreach (GameObject part in unwanted)
            {
                if (part != null) { Object.DestroyImmediate(part); }
            }
            // From the last, so a component goes before the ones it depends on
            Component[] components = copy.GetComponents<Component>();
            for (int i = components.Length - 1; i >= 0; i--)
            {
                Component component = components[i];
                if (component is Transform || component is MeshFilter || component is MeshRenderer || component is SkinnedMeshRenderer || component is LODGroup) { continue; }
                Object.DestroyImmediate(component);
            }
        }

        /// <summary>
        /// Puts the model under a root of its own, centred and with its base at the root, and gives it one box around what
        /// it shows in place of its own colliders, so it rests on what is seen and is easy to aim at however small it is.
        /// Null, with the model destroyed, when it shows nothing.
        /// </summary>
        private static GameObject Wrap(GameObject model, GameObject itemPrefab)
        {
            DestroyAll<Joint>(model);
            DestroyAll<Rigidbody>(model);
            DestroyAll<Collider>(model);
            GameObject root = new GameObject("attach") { layer = itemPrefab.layer };
            root.transform.SetParent(Container, false);
            model.name = itemPrefab.name;
            model.transform.SetParent(root.transform, false);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            if (!PieceSnapPoints.ModelBounds(root, out Bounds box))
            {
                Object.DestroyImmediate(root);
                return null;
            }
            model.transform.localPosition = new Vector3(-box.center.x, -box.min.y, -box.center.z);
            BoxCollider collider = root.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, box.size.y / 2f, 0f);
            // A flat model, such as feathers drawn on quads, would get a box with no depth
            collider.size = Vector3.Max(box.size, Vector3.one * 0.02f);
            return root;
        }

        private static void DestroyAll<T>(GameObject model) where T : Component
        {
            foreach (T component in model.GetComponentsInChildren<T>(true)) { Object.DestroyImmediate(component); }
        }
    }
}
