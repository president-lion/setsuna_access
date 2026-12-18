using System.Collections.Generic;
using System.Threading;
using Setsuna;
using UnityEngine;

namespace SetsunaAccess
{
    /// <summary>
    /// Keeps a walkable map (WalkGrid) of the floor the party is on. When a field is ready it collects every solid
    /// collider as it stands right now: the floor's own meshes, and what the game placed at run time (doors,
    /// bridges and their decks, barriers, ship decks, chests). It turns them into triangles, then builds the map
    /// on a background thread, so the game never stalls. Every two seconds it checks whether the solid colliders
    /// changed (a door opened, a bridge turned, a story change), and once they've held still it builds again.
    /// Until a map is ready, and if anything at all goes wrong, Nav simply keeps probing the way it always did.
    /// People and monsters are left out: they move, and Nav checks them live.
    /// </summary>
    internal static class WalkMap
    {
        private static volatile WalkGrid _ready;   // set by the builder thread
        private static volatile string _readyError;
        private static WalkGrid _grid;
        private static string _gridScene, _buildScene;
        private static Thread _thread;
        private static int _builtSig, _seenSig, _buildSig, _failedSig;
        private static float _nextCheck, _sceneSeenAt = -1f, _lastBuildAt = -100f;
        private static string _scene;
        private static bool _rebuild;
        private static System.Diagnostics.Stopwatch _clock;

        /// <summary>Goes up each time a new map is in use (Nav forgets what it worked out from the old one).</summary>
        public static int Version { get; private set; }

        /// <summary>The map of the floor the party is on now, or null while there's none.</summary>
        public static WalkGrid Current
        {
            get { return _grid != null && !_suspended && _gridScene == Application.loadedLevelName ? _grid : null; }
        }

        // A gimmick moved: the old map is wrong somewhere (a door that just opened), so Nav probes live until the new one.
        private static bool _suspended;

        /// <summary>Something the mod knows changed the ground (a gimmick moved): build again once it settles.</summary>
        public static void RequestRebuild()
        {
            _rebuild = true;
            _nextCheck = Time.unscaledTime + 1.5f;
            if (_grid != null && !_suspended) { _suspended = true; Version++; Nav.OnMapChanged(); }
        }

        public static void Tick()
        {
            var scene = Application.loadedLevelName;
            if (scene != _scene)
            {
                _scene = scene;
                _sceneSeenAt = Time.unscaledTime;
                _builtSig = _seenSig = _failedSig = 0;
                _suspended = false;
                if (_grid != null && _gridScene != scene) { _grid = null; Version++; }
            }

            // A finished build: put it in use.
            var done = _ready;
            if (done != null || _readyError != null)
            {
                _ready = null;
                if (_readyError != null)
                {
                    NavLog.Line("walk map for " + _buildScene + " failed: " + _readyError + "; probing as before");
                    _readyError = null;
                    // Don't try again until something on the floor changes, and not often: each try gathers on this thread.
                    if (_buildScene == scene) { _failedSig = _buildSig; _nextCheck = Time.unscaledTime + 30f; _suspended = false; }
                }
                else if (_buildScene == scene)
                {
                    _grid = done;
                    _gridScene = scene;
                    _builtSig = _buildSig;
                    _suspended = false;
                    Version++;
                    NavLog.Line("walk map for " + scene + ": " + done.Stats + " (built in " + _clock.ElapsedMilliseconds + " ms in all)");
                    Nav.OnMapChanged();
                }
                _thread = null;
            }

            if (!scene.Contains("_") || !SceneManager.IsReadyField) return;
            if (_thread != null) return;                     // one build at a time
            var now = Time.unscaledTime;
            if (now < _nextCheck || now - _sceneSeenAt < 1f) return; // let the floor finish placing its objects
            _nextCheck = now + 2f;

            List<Collider> solids;
            var sig = Signature(out solids);
            // Build when there's no map for this floor yet, or the solids changed and then held still for a check.
            if (sig == _failedSig && !_rebuild) return;
            var stale = Current == null || sig != _builtSig || _rebuild;
            if (!stale) { _seenSig = sig; return; }
            if (Current != null && sig != _seenSig) { _seenSig = sig; return; } // still moving: wait for it to settle
            _seenSig = sig;
            // Something that never stops moving (a turning wheel with a collider) mustn't keep a build running.
            if (Current != null && !_rebuild && now - _lastBuildAt < 8f) return;
            _rebuild = false;
            _lastBuildAt = now;
            Start(scene, sig, solids);
        }

        private static int _playerLayer = -1, _npcLayer, _enemyLayer, _groundLayer = -2, _wallLayer = -2;

        private static bool Solid(Collider c, bool culled = false)
        {
            if (c == null || c.isTrigger || !c.enabled) return false;
            if (culled ? !c.gameObject.activeSelf : !c.gameObject.activeInHierarchy) return false;
            var layer = c.gameObject.layer;
            if (layer == _playerLayer || layer == _npcLayer || layer == _enemyLayer) return false;
            // The ground and wall layers always (the game's movement code casts rays against them); anything else only
            // if the party's body bumps into it (the layer collision matrix).
            if (layer == _groundLayer || layer == _wallLayer) return true;
            return _playerLayer < 0 || !Physics.GetIgnoreLayerCollision(_playerLayer, layer);
        }

        /// <summary>A number that changes when any solid collider appears, goes, or moves more than 5 cm.</summary>
        private static int Signature(out List<Collider> solids)
        {
            if (_playerLayer == -1)
            {
                _playerLayer = LayerMask.NameToLayer("Player");
                _npcLayer = LayerMask.NameToLayer("NPC");
                _enemyLayer = LayerMask.NameToLayer("Enemy");
                _groundLayer = LayerMask.NameToLayer("HitGround");
                _wallLayer = LayerMask.NameToLayer("HitWall");
            }
            solids = new List<Collider>();
            // The world map's ground and walls are 20 tiles under StaticObjectGroup, which switches each tile off while
            // it's off camera (StaticObjectGroup.Update, RenderCameraMain.TestPlanesAABB): only about 100 m around the
            // party is ever switched on. Take the tiles whether on or off (their meshes stay loaded), so the map covers
            // the whole world and doesn't change as the camera turns. The walk tester found this: every world map exit
            // past the camera's view had no route.
            var culled = new HashSet<Collider>();
            foreach (var grp in Object.FindObjectsOfType<StaticObjectGroup>())
                foreach (var c in grp.GetComponentsInChildren<Collider>(true))
                    if (Solid(c, true)) culled.Add(c);
            unchecked
            {
                var sig = 17;
                foreach (var c in culled)
                {
                    solids.Add(c);
                    sig += c.GetInstanceID() * 40503; // order-free, and the same switched on or off
                }
                foreach (var c in Object.FindObjectsOfType<Collider>())
                {
                    if (culled.Contains(c) || !Solid(c)) continue;
                    solids.Add(c);
                    var b = c.bounds;
                    sig = sig * 31 + Mathf.RoundToInt(b.center.x * 20f);
                    sig = sig * 31 + Mathf.RoundToInt(b.center.y * 20f);
                    sig = sig * 31 + Mathf.RoundToInt(b.center.z * 20f);
                    sig = sig * 31 + Mathf.RoundToInt(b.size.x * 20f) + Mathf.RoundToInt(b.size.z * 20f) * 7;
                }
                return sig == 0 ? 1 : sig;
            }
        }

        private static void Start(string scene, int sig, List<Collider> solids)
        {
            _clock = System.Diagnostics.Stopwatch.StartNew();
            float[] tris;
            bool[] ground;
            int fallbacks;
            try { Gather(solids, out tris, out ground, out fallbacks); }
            catch (System.Exception ex) { Log.Once("WalkMap.Gather", ex); _nextCheck = Time.unscaledTime + 30f; return; }
            var gatherMs = _clock.ElapsedMilliseconds;
            NavLog.Line("walk map: building " + scene + " from " + solids.Count + " colliders, " + ground.Length + " triangles"
                        + (fallbacks > 0 ? " (" + fallbacks + " as boxes)" : "") + ", gathered in " + gatherMs + " ms");
            _buildScene = scene;
            _buildSig = sig;
            var dump = MapFile(scene);
            _thread = new Thread(() =>
            {
                try
                {
                    var g = WalkGrid.Build(tris, ground);
                    if (g == null) { _readyError = "no ground in the colliders, or an area over " + WalkGrid.MaxSquares + " squares"; return; }
                    if (dump != null) WriteAscii(dump, g);
                    _ready = g;
                }
                catch (System.Exception ex) { _readyError = ex.GetType().Name + ": " + ex.Message; }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "SetsunaAccess walk map" };
            _thread.Start();
        }

        // ---- colliders to triangles ------------------------------------------------------------

        private static void Gather(List<Collider> solids, out float[] tris, out bool[] ground, out int fallbacks)
        {
            var t = new List<float>(65536);
            var g = new List<bool>(8192);
            fallbacks = 0;
            foreach (var c in solids)
            {
                var isGround = c.gameObject.layer == _groundLayer;
                var mesh = c as MeshCollider;
                var box = c as BoxCollider;
                if (mesh != null && mesh.sharedMesh != null)
                {
                    Vector3[] v = null;
                    int[] idx = null;
                    try { v = mesh.sharedMesh.vertices; idx = mesh.sharedMesh.triangles; } catch { }
                    if (v != null && idx != null && v.Length > 0 && idx.Length >= 3)
                    {
                        var m = c.transform.localToWorldMatrix;
                        var flip = Det3(m) < 0f; // mirrored: keep faces pointing the way they look
                        for (var i = 0; i + 2 < idx.Length; i += 3)
                        {
                            var a = m.MultiplyPoint3x4(v[idx[i]]);
                            var b = m.MultiplyPoint3x4(v[idx[i + (flip ? 2 : 1)]]);
                            var d = m.MultiplyPoint3x4(v[idx[i + (flip ? 1 : 2)]]);
                            Add(t, g, a, b, d, isGround);
                        }
                        continue;
                    }
                }
                if (box != null) { Box(t, g, c.transform.localToWorldMatrix, box.center, box.size, isGround); continue; }
                // Anything else (spheres, capsules, an unreadable mesh): its bounding box. A switched-off one has none.
                if (!c.gameObject.activeInHierarchy) continue;
                fallbacks++;
                var bb = c.bounds;
                Box(t, g, Matrix4x4.identity, bb.center, bb.size, isGround);
            }
            tris = t.ToArray();
            ground = g.ToArray();
        }

        private static float Det3(Matrix4x4 m)
        {
            return m.m00 * (m.m11 * m.m22 - m.m12 * m.m21) - m.m01 * (m.m10 * m.m22 - m.m12 * m.m20) + m.m02 * (m.m10 * m.m21 - m.m11 * m.m20);
        }

        private static void Add(List<float> t, List<bool> g, Vector3 a, Vector3 b, Vector3 c, bool ground)
        {
            t.Add(a.x); t.Add(a.y); t.Add(a.z);
            t.Add(b.x); t.Add(b.y); t.Add(b.z);
            t.Add(c.x); t.Add(c.y); t.Add(c.z);
            g.Add(ground);
        }

        // Box faces wound so their normals point out (Unity's clockwise-from-outside order).
        private static readonly int[] BoxFaces =
        {
            2, 3, 7, 2, 7, 6,   // top (+y)
            0, 4, 5, 0, 5, 1,   // bottom (-y)
            1, 5, 7, 1, 7, 3,   // +x
            0, 2, 6, 0, 6, 4,   // -x
            4, 6, 7, 4, 7, 5,   // +z
            0, 1, 3, 0, 3, 2    // -z
        };

        private static void Box(List<float> t, List<bool> g, Matrix4x4 m, Vector3 center, Vector3 size, bool ground)
        {
            var h = size * 0.5f;
            var p = new Vector3[8];
            for (var i = 0; i < 8; i++)
                p[i] = m.MultiplyPoint3x4(center + new Vector3((i & 1) != 0 ? h.x : -h.x, (i & 2) != 0 ? h.y : -h.y, (i & 4) != 0 ? h.z : -h.z));
            for (var f = 0; f < BoxFaces.Length; f += 3)
            {
                Vector3 a = p[BoxFaces[f]], b = p[BoxFaces[f + 1]], c = p[BoxFaces[f + 2]];
                // Whatever the transform did (a mirror, a turn upside down), keep each face pointing away from the box.
                var mid = (a + b + c) / 3f - m.MultiplyPoint3x4(center);
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), mid) < 0f) { var s = b; b = c; c = s; }
                Add(t, g, a, b, c, ground);
            }
        }

        // ---- a picture of the map for diagnosis --------------------------------------------------

        private static string MapFile(string scene)
        {
            if (string.IsNullOrEmpty(Log.Dir)) return null;
            return System.IO.Path.Combine(System.IO.Path.Combine(Log.Dir, "maps"), scene + ".txt");
        }

        /// <summary>
        /// UserData\SetsunaAccess\maps\&lt;scene&gt;.txt: one character per square, north at the top. '.' open ground,
        /// ',' ground within 0.5 m of a wall, ':' ground with another level above or below, '#' ground too
        /// cramped or steep to stand on, ' ' no ground. Read by me, not spoken.
        /// </summary>
        private static void WriteAscii(string path, WalkGrid g)
        {
            try
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                var sb = new System.Text.StringBuilder(g.NX * g.NZ + g.NZ * 2 + 200);
                sb.Append("square size 0.5 m; left column x square ").Append(g.X0).Append(", bottom row z square ").Append(g.Z0)
                  .Append("; ").Append(g.Stats).Append("\r\n");
                for (var z = g.NZ - 1; z >= 0; z--)
                {
                    for (var x = 0; x < g.NX; x++)
                    {
                        var c = z * g.NX + x;
                        int a = g.Start[c], b = g.Start[c + 1];
                        if (a == b) { sb.Append(' '); continue; }
                        var top = -1;
                        for (var i = b - 1; i >= a; i--) if ((g.Flags[i] & WalkGrid.Standable) != 0) { top = i; break; }
                        if (top < 0) sb.Append('#');
                        else if (b - a > 1) sb.Append(':');
                        else sb.Append(g.ClearG[top] >= 5 ? '.' : ',');
                    }
                    sb.Append("\r\n");
                }
                System.IO.File.WriteAllText(path, sb.ToString());
            }
            catch { /* only a picture */ }
        }
    }
}
