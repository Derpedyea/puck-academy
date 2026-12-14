// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PuckControl
{
    /// <summary>The game's own player, stick, puck, passer and cone, for the pieces that show one. Each is put together once from the
    /// game's prefabs (renderers only: no physics, scripts or network parts) and cloned from there, so nothing of the
    /// game's is shipped with the mod. Get gives null when the game has moved them; the drawn shapes step in then.</summary>
    internal static class Models
    {
        static readonly Dictionary<string, GameObject> made = new Dictionary<string, GameObject>();
        static readonly List<Material> mats = new List<Material>();
        static GameObject shelf;

        public static void Dispose()
        {
            if (shelf) Object.Destroy(shelf);
            foreach (var m in mats) if (m) Object.Destroy(m);
            made.Clear(); mats.Clear(); shelf = null;
        }

        /// <summary>A copy of "skater", "man", "puck", "passer" or "cone" under `parent`, named like the drawn ones.</summary>
        public static GameObject Get(string id, string name, Transform parent, Material all = null)
        {
            if (!made.TryGetValue(id, out var from) || !from)
            {
                if (!shelf)
                {
                    shelf = new GameObject("PC_Models");
                    shelf.SetActive(false);
                    Object.DontDestroyOnLoad(shelf);
                }
                from = null;
                try { from = Make(id); }
                catch (System.Exception e) { Debug.LogWarning($"[PuckControl] The game's {id} model can't be copied, drawing our own: {e.Message}"); }
                if (!from) { from = new GameObject(id); from.transform.SetParent(shelf.transform, false); }   // empty = don't try again
                made[id] = from;
            }
            if (from.transform.childCount == 0) return null;
            var go = Object.Instantiate(from, parent, false);
            go.name = name;
            if (all)
                foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
                {
                    var set = new Material[r.sharedMaterials.Length];
                    for (int i = 0; i < set.Length; i++) set[i] = all;
                    r.sharedMaterials = set;
                }
            return go;
        }

        static T Part<T>(object of, string field) where T : class => AccessTools.Field(of.GetType(), field)?.GetValue(of) as T;

        public static Vector3 Outlet(Prop prefab) =>
            prefab && prefab.TryGetComponent<PuckShooter>(out var ps) && ps.Muzzle
                ? Pack.Flat(prefab.transform.InverseTransformPoint(ps.Muzzle.position)) : Vector3.zero;

        static GameObject Make(string id)
        {
            var root = new GameObject(id);
            root.transform.SetParent(shelf.transform, false);
            if (id == "passer")
            {
                var passer = PropCatalog.GetPrefab(PropType.PuckShooter);
                if (passer) Copy(passer.transform, root.transform, -Outlet(passer), Quaternion.identity);
                return root;
            }
            if (id == "puck")
            {
                var puck = Game.PuckPrefab;
                if (!puck) return root;
                // The native puck's origin is halfway up the rubber.
                Copy(puck.transform, root.transform, Vector3.up * 0.05f, Quaternion.identity);
                return root;
            }
            if (id == "cone")
            {
                var cone = PropCatalog.GetPrefab(PropType.Cone);
                if (!cone) return root;
                Copy(cone.transform, root.transform, Vector3.zero, Quaternion.identity);
                return root;
            }

            var player = Part<Player>(Game.The<PlayerManager>(), "playerPrefab");
            var body = Part<PlayerBody>(player, "playerBodyAttackerPrefab");
            var stick = Part<Stick>(player, "stickAttackerPrefab");
            var team = id == "man" ? PlayerTeam.Red : PlayerTeam.Blue;
            var turn = Quaternion.Euler(0f, id == "man" ? 180f : 0f, 0f);   // the defender faces whoever is coming

            // awake (off to the side, gone again this same frame) so the game's own code can dress them
            var mesh = Object.Instantiate(body.PlayerMesh, Vector3.down * 100f, Quaternion.identity);
            try
            {
                mesh.SetJerseyID(2048, team);
                mesh.SetHeadgearID(512, PlayerRole.Attacker);
                mesh.SetMustacheID(-1); mesh.SetBeardID(-1); mesh.SetFlagID(-1);
                mesh.SetLegPadsActive(false);
                // how they carry themselves while skating, measured off a player in the game
                Part<Transform>(mesh, "torsoBone").localRotation = Quaternion.Euler(12f, 8f, 0f);
                Copy(mesh.transform, root.transform, Vector3.zero, turn);
            }
            finally { Object.DestroyImmediate(mesh.gameObject); }

            var held = Object.Instantiate(stick.StickMesh, Vector3.down * 100f, Quaternion.identity);
            try
            {
                held.SetSkinID(2560, team);
                held.SetShaftTapeID(-1); held.SetBladeTapeID(-1);
                Copy(held.transform, root.transform, turn * new Vector3(0.139f, 0.627f, 0.87f), turn * Quaternion.Euler(29.8f, 49.2f, 0f));
            }
            finally { Object.DestroyImmediate(held.gameObject); }
            return root;
        }

        static void Copy(Transform from, Transform to, Vector3 at, Quaternion turn)
        {
            var block = new MaterialPropertyBlock();
            foreach (var r in from.GetComponentsInChildren<MeshRenderer>(true))
            {
                bool on = r.enabled;
                for (var t = r.transform; t && t != from; t = t.parent) on &= t.gameObject.activeSelf;
                var mf = r.GetComponent<MeshFilter>();
                if (!on || !mf || !mf.sharedMesh || !r.sharedMaterial || !r.sharedMaterial.shader) continue;
                string shader = r.sharedMaterial.shader.name;
                if (shader.StartsWith("TextMeshPro") || shader.Contains("Shadow")) continue;   // puck has a 10 m height indicator

                var part = new GameObject(r.name).transform;
                part.SetParent(to, false);
                part.localPosition = at + turn * (Quaternion.Inverse(from.rotation) * (r.transform.position - from.position));
                part.localRotation = turn * Quaternion.Inverse(from.rotation) * r.transform.rotation;
                part.localScale = r.transform.lossyScale;
                part.gameObject.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;

                // the jersey sits in a property block; materials past the last submesh are the game's depth trick for first person
                var src = r.sharedMaterials;
                var set = new Material[Mathf.Min(src.Length, mf.sharedMesh.subMeshCount)];
                for (int i = 0; i < set.Length; i++)
                {
                    if (!src[i]) continue;
                    mats.Add(set[i] = new Material(src[i]));
                    r.GetPropertyBlock(block, i);
                    var skin = block.isEmpty ? null : block.GetTexture("_BaseMap");
                    if (skin) set[i].SetTexture("_BaseMap", skin);
                }
                part.gameObject.AddComponent<MeshRenderer>().sharedMaterials = set;
            }
        }
    }
}
