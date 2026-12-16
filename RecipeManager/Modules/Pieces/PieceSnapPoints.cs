using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using static RecipeManager.Common.DataObjects;
using Logger = RecipeManager.Common.Logger;
using Object = UnityEngine.Object;

namespace RecipeManager
{
    /// <summary>
    /// The points pieces snap together by. The game finds them as the children directly under a piece's root that carry
    /// the snappoint tag. The piece's own are untagged rather than destroyed, so a revert only tags them again, and the
    /// ones made here are destroyed. A change reaches pieces already built the next time their area loads.
    /// </summary>
    internal static class PieceSnapPoints
    {
        private const string Tag = "snappoint";
        /// <summary>The name the game's own unnamed snap points have.</summary>
        private const string DefaultName = "_snappoint";

        /// <summary>The game's own snap points this mod has untagged.</summary>
        private static readonly List<GameObject> Hidden = new List<GameObject>();
        private static readonly List<GameObject> Added = new List<GameObject>();
        /// <summary>The prefabs whose snap points have been listed in the log this session.</summary>
        private static readonly HashSet<string> Announced = new HashSet<string>();

        internal static void RevertAll()
        {
            foreach (GameObject point in Added)
            {
                // The game's prefabs come from asset bundles, which Unity refuses to change without this flag
                if (point != null) { Object.DestroyImmediate(point, true); }
            }
            Added.Clear();
            foreach (GameObject point in Hidden)
            {
                if (point != null) { point.tag = Tag; }
            }
            Hidden.Clear();
        }

        internal static void Apply(string key, GameObject prefab, SnapPointSettings s)
        {
            List<(string name, Vector3 position)> points = new List<(string name, Vector3 position)>();
            if (s.generate.HasValue) { points.AddRange(Generate(key, prefab, s.generate.Value)); }
            foreach (SnapPoint listed in s.points ?? new List<SnapPoint>())
            {
                if (listed == null) { continue; }
                if (!TryParse(listed.position, out Vector3 position))
                {
                    Logger.LogWarning($"Piece modification '{key}' gives {prefab.name} a snap point at '{listed.position}', which is not a position. Write it as x, y, z in metres from the piece's origin, such as 0, 1.5, 0. It is left out.");
                    continue;
                }
                points.Add((string.IsNullOrEmpty(listed.name) ? DefaultName : listed.name, position));
            }

            TakeAway(prefab);
            foreach ((string name, Vector3 position) in points)
            {
                GameObject point = new GameObject(name);
                point.SetActive(false);
                point.tag = Tag;
                point.layer = prefab.layer;
                point.transform.SetParent(prefab.transform, false);
                point.transform.localPosition = position;
                Added.Add(point);
            }

            string list = points.Count > 0 ? ": " + string.Join("; ", points.Select(p => $"{p.name} at {Format(p.position)}")) : ", it has none now";
            if (Announced.Add(prefab.name)) { Logger.LogInfo($"Piece modification '{key}' gave {prefab.name} {points.Count} snap point{(points.Count == 1 ? "" : "s")}{list}"); }
            else { Logger.LogDebug($"Gave {prefab.name} its snap points again{list}"); }
        }

        /// <summary>The piece's snap points as an entry would set them, null when it has none.</summary>
        internal static SnapPointSettings Describe(Piece piece)
        {
            List<Transform> found = new List<Transform>();
            piece.GetSnapPoints(found);
            if (found.Count == 0) { return null; }
            return new SnapPointSettings { points = found.Select(point => new SnapPoint { name = point.name, position = Format(point.localPosition) }).ToList() };
        }

        private static void TakeAway(GameObject prefab)
        {
            List<GameObject> current = new List<GameObject>();
            foreach (Transform child in prefab.transform)
            {
                if (child.CompareTag(Tag)) { current.Add(child.gameObject); }
            }
            foreach (GameObject point in current)
            {
                // A later entry for the same piece replaces what an earlier one made
                if (Added.Remove(point)) { Object.DestroyImmediate(point, true); }
                else
                {
                    point.tag = "Untagged";
                    Hidden.Add(point);
                }
            }
        }

        private static List<(string name, Vector3 position)> Generate(string key, GameObject prefab, SnapPointShape shape)
        {
            List<(string name, Vector3 position)> points = new List<(string name, Vector3 position)>();
            if (!ModelBounds(prefab, out Bounds box))
            {
                Logger.LogWarning($"Piece modification '{key}' works out snap points from the model of {prefab.name}, which shows nothing. List them under points instead.");
                return points;
            }
            Vector3 min = box.min, max = box.max, mid = box.center;
            switch (shape)
            {
                case SnapPointShape.Ends:
                    Vector3 size = box.size;
                    if (size.y >= size.x && size.y >= size.z)
                    {
                        points.Add(("$hud_snappoint_top", new Vector3(mid.x, max.y, mid.z)));
                        points.Add(("$hud_snappoint_bottom", new Vector3(mid.x, min.y, mid.z)));
                    }
                    else if (size.x >= size.z)
                    {
                        points.Add(("$hud_snappoint_end 1", new Vector3(min.x, mid.y, mid.z)));
                        points.Add(("$hud_snappoint_end 2", new Vector3(max.x, mid.y, mid.z)));
                    }
                    else
                    {
                        points.Add(("$hud_snappoint_end 1", new Vector3(mid.x, mid.y, min.z)));
                        points.Add(("$hud_snappoint_end 2", new Vector3(mid.x, mid.y, max.z)));
                    }
                    break;
                case SnapPointShape.Faces:
                    points.Add(("$hud_snappoint_top", new Vector3(mid.x, max.y, mid.z)));
                    points.Add(("$hud_snappoint_bottom", new Vector3(mid.x, min.y, mid.z)));
                    points.Add(("$hud_snappoint_edge 1", new Vector3(mid.x, mid.y, min.z)));
                    points.Add(("$hud_snappoint_edge 2", new Vector3(max.x, mid.y, mid.z)));
                    points.Add(("$hud_snappoint_edge 3", new Vector3(mid.x, mid.y, max.z)));
                    points.Add(("$hud_snappoint_edge 4", new Vector3(min.x, mid.y, mid.z)));
                    break;
                case SnapPointShape.Corners:
                    foreach ((string level, float y) in new[] { ("$hud_snappoint_top", max.y), ("$hud_snappoint_bottom", min.y) })
                    {
                        points.Add(($"{level} $hud_snappoint_corner 1", new Vector3(min.x, y, min.z)));
                        points.Add(($"{level} $hud_snappoint_corner 2", new Vector3(max.x, y, min.z)));
                        points.Add(($"{level} $hud_snappoint_corner 3", new Vector3(max.x, y, max.z)));
                        points.Add(($"{level} $hud_snappoint_corner 4", new Vector3(min.x, y, max.z)));
                    }
                    break;
            }
            return points;
        }

        /// <summary>
        /// The box around every mesh the piece shows, in the root's own space, which is the space snap points are placed
        /// in. Read from the meshes rather than Renderer.bounds, which is empty for a prefab that is not in the scene.
        /// Parts that are switched off, such as a piece's worn and broken looks or its snow, are left out.
        /// </summary>
        internal static bool ModelBounds(GameObject prefab, out Bounds box)
        {
            box = default;
            bool found = false;
            Transform root = prefab.transform;
            Matrix4x4 toRoot = root.worldToLocalMatrix;
            foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                Mesh mesh = MeshOf(renderer);
                if (mesh == null || !renderer.enabled || !Shown(renderer.transform, root)) { continue; }
                Matrix4x4 toPiece = toRoot * renderer.transform.localToWorldMatrix;
                Vector3 min = mesh.bounds.min, max = mesh.bounds.max;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = toPiece.MultiplyPoint3x4(new Vector3((i & 1) == 0 ? min.x : max.x, (i & 2) == 0 ? min.y : max.y, (i & 4) == 0 ? min.z : max.z));
                    if (found) { box.Encapsulate(corner); }
                    else
                    {
                        box = new Bounds(corner, Vector3.zero);
                        found = true;
                    }
                }
            }
            return found;
        }

        /// <summary>Particles, lines and trails have no fixed size and are left out.</summary>
        private static Mesh MeshOf(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned) { return skinned.sharedMesh; }
            if (!(renderer is MeshRenderer)) { return null; }
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            return filter != null ? filter.sharedMesh : null;
        }

        /// <summary>Switched on everywhere up to the root. The root's own state does not count, a prefab can be kept switched off.</summary>
        internal static bool Shown(Transform part, Transform root)
        {
            for (; part != null && part != root; part = part.parent)
            {
                if (!part.gameObject.activeSelf) { return false; }
            }
            return true;
        }

        internal static bool TryParse(string text, out Vector3 position)
        {
            position = Vector3.zero;
            string[] parts = (text ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3) { return false; }
            float[] values = new float[3];
            for (int i = 0; i < 3; i++)
            {
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])) { return false; }
            }
            position = new Vector3(values[0], values[1], values[2]);
            return true;
        }

        private static string Format(Vector3 position)
        {
            return $"{Format(position.x)}, {Format(position.y)}, {Format(position.z)}";
        }

        private static string Format(float value)
        {
            float rounded = (float)Math.Round(value, 3);
            // Without this a tiny negative value is written as -0
            if (rounded == 0f) { rounded = 0f; }
            return rounded.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
