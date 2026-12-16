using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using System.Collections.Generic;
using UnityEngine;
using static RecipeManager.Common.DataObjects;
using Logger = RecipeManager.Common.Logger;
using Object = UnityEngine.Object;

namespace RecipeManager
{
    /// <summary>
    /// Makes the pieces Pieces.yaml adds, by copying an existing piece or from an item's model. A piece has to be
    /// known to the game before a world loads, so they are made at the main menu, once for the whole session, and
    /// everything else an Add entry sets is applied with the modifications. Adding or removing one needs a restart.
    /// </summary>
    internal static class PieceCreator
    {
        /// <summary>Pieces made this session, by prefab name.</summary>
        internal static readonly HashSet<string> Created = new HashSet<string>();

        /// <summary>What a piece is built with when the entry and what it copies name no tool.</summary>
        private const string DefaultTool = "Hammer";

        /// <summary>Hooked to the main menu, after the local configs are loaded.</summary>
        internal static void CreateCustomPieces()
        {
            foreach (KeyValuePair<string, PieceModification> entry in PieceUpdater.PiecesToModify)
            {
                PieceModification def = entry.Value;
                if (def == null || def.action != PieceAction.Add) { continue; }
                if (string.IsNullOrEmpty(def.prefab) || Created.Contains(def.prefab)) { continue; }
                try { Create(entry.Key, def); }
                catch (System.Exception ex) { Logger.LogError($"Piece '{entry.Key}' could not be added. Error: {ex}"); }
            }
        }

        private static void Create(string key, PieceModification def)
        {
            if (PrefabManager.Instance.GetPrefab(def.prefab) != null)
            {
                Logger.LogError($"Piece '{key}' wants to add {def.prefab}, but a prefab with that name already exists. Pick a new name, or change it with 'action: Modify'. Skipping.");
                return;
            }
            bool fromItem = !string.IsNullOrEmpty(def.fromItem);
            if (fromItem && !string.IsNullOrEmpty(def.clonedFrom))
            {
                Logger.LogWarning($"Piece '{key}' sets both fromItem and clonedFrom. It is made from {def.fromItem}, and clonedFrom is ignored.");
            }
            if (!fromItem && ItemPieces.SetsModelSettings(def))
            {
                Logger.LogWarning($"Piece '{key}' sets mount, modelRotation, modelScale or modelOffset, which only apply to a piece made with fromItem. They are ignored.");
            }
            GameObject source;
            GameObject clone = fromItem ? ItemPieces.Build(key, def, out source) : Copy(key, def, out source);
            if (clone != null) { Register(key, def, clone, source, fromItem ? def.fromItem : def.clonedFrom); }
        }

        /// <summary>
        /// A copy of clonedFrom, not yet registered, or null when it cannot be made, which is logged. A copy of something
        /// in the world that is not a piece, such as a Dvergr crate, is made one.
        /// </summary>
        private static GameObject Copy(string key, PieceModification def, out GameObject source)
        {
            source = null;
            if (string.IsNullOrEmpty(def.clonedFrom))
            {
                Logger.LogError($"Piece '{key}' adds {def.prefab} but sets no clonedFrom, the piece to copy, or fromItem, the item to make it from. Skipping.");
                return null;
            }
            source = PrefabManager.Instance.GetPrefab(def.clonedFrom);
            if (source == null)
            {
                Logger.LogError($"Piece '{key}' copies {def.clonedFrom}, which does not exist. Skipping.");
                return null;
            }
            Piece sourcePiece = source.GetComponent<Piece>();
            string notBuildable = sourcePiece == null ? WorldPieces.WhyNotBuildable(source) : null;
            if (notBuildable != null)
            {
                Logger.LogError($"Piece '{key}' copies {def.clonedFrom}, which {notBuildable}. Skipping.");
                return null;
            }
            // The game only lists a piece with an icon
            Sprite icon = PieceUpdater.IconOf(def.prefab, sourcePiece != null ? sourcePiece.m_icon : null, source);
            if (icon == null)
            {
                Logger.LogError($"Piece '{key}' copies {def.clonedFrom}, which has no icon or model to draw one from, and a piece needs one to be built. Put one at Textures/{def.prefab}/icon.png. Skipping.");
                return null;
            }
            GameObject clone = PrefabManager.Instance.CreateClonedPrefab(def.prefab, source);
            if (sourcePiece != null)
            {
                clone.GetComponent<Piece>().m_icon = icon;
                return clone;
            }
            WorldPieces.FromWorldObject(key, clone, icon, PieceTables.CanonicalName(def.pieceTable) ?? DefaultTool);
            if (def.requirements == null)
            {
                Logger.LogWarning($"Piece '{key}' copies {def.clonedFrom}, which is not a piece, so it costs nothing to build. Set requirements to give it a cost.");
            }
            return clone;
        }

        /// <summary>Adds the copy to its tool. <paramref name="source"/> is what it was copied from, <paramref name="from"/> what the entry named.</summary>
        private static void Register(string key, PieceModification def, GameObject clone, GameObject source, string from)
        {
            // Jotunn looks the table up by its exact name when the world loads, and drops the piece for good if it cannot
            string table = PieceTables.CanonicalName(def.pieceTable);
            if (table == null && def.pieceTable != null)
            {
                Logger.LogWarning($"Piece '{key}' sets pieceTable to {def.pieceTable}, which is not a tool that builds pieces. Use the tool's prefab name, such as Hammer, Hoe or Cultivator.");
            }
            table = table ?? PieceTables.ToolOf(source) ?? PieceTables.TableNameOf(source);
            if (table == null)
            {
                table = DefaultTool;
                // A copy of something in the world is in no tool, so the Hammer is what it is expected to be built with
                if (source.GetComponent<Piece>() != null) { Logger.LogWarning($"{source.name} is in no tool, so {def.prefab} is built with the Hammer."); }
            }
            Piece piece = clone.GetComponent<Piece>();
            // The config's own Enabled and AllowedInDungeons would be written over the copy's
            PieceConfig config = new PieceConfig
            {
                PieceTable = table,
                Enabled = piece.m_enabled,
                AllowedInDungeons = piece.m_allowedInDungeons
            };
            if (!PieceManager.Instance.AddPiece(new CustomPiece(clone, false, config)))
            {
                Logger.LogError($"Piece '{key}' could not register {def.prefab}.");
                // Left behind, it would be found as a prefab that already exists the next time
                Object.Destroy(clone);
                return;
            }
            Created.Add(def.prefab);
            Logger.LogInfo($"Created piece {def.prefab} from {from}, built with {table}.");
        }
    }
}
