using System.Collections.Generic;
using Setsuna;
using UnityEngine;

namespace SetsunaAccess
{
    /// <summary>
    /// Wall radar for walking by hand: ten times a second it looks up, right, down and left on the screen (the
    /// W/A/S/D directions) and RadarLogic decides when a direction changed enough to sound: a knock for a wall
    /// close by, a rush of air for a way opening up, a chime for an exit. Silent in menus, events and walk-to.
    /// </summary>
    internal static class Radar
    {
        private static readonly RadarLogic _logic = new RadarLogic();
        private static float _nextLook;
        private static string _scene;
        private static Vector3 _last;
        private static bool _active;

        // Where the player was a moment ago, for which way they're walking.
        private static readonly Queue<KeyValuePair<float, Vector3>> _trail = new Queue<KeyValuePair<float, Vector3>>();

        private static readonly List<Vector3> _exits = new List<Vector3>();
        private static float _exitsAt = -100f;

        private const float Look = 3f;     // free walking measured up to this far
        private const float Doorstep = 1.5f; // an exit behind a house door: the door is solid, the way to it isn't

        public static void Toggle()
        {
            Settings.Radar = !Settings.Radar;
            Speech.Say(Settings.Radar ? Strings.RadarOn : Strings.RadarOff);
        }

        public static void Tick()
        {
            var now = Time.unscaledTime;
            if (now < _nextLook) return;
            _nextLook = now + 0.1f;
            Transform player;
            if (!Settings.Radar || AutoWalk.Active || !Ready(out player)) { Off(); return; }

            var pos = player.position;
            var scene = Application.loadedLevelName;
            if (!_active || scene != _scene || (pos - _last).sqrMagnitude > 9f)
            {
                _logic.Reset();
                _trail.Clear();
                _scene = scene;
                _active = true;
            }
            _last = pos;

            float[] free, exit;
            Vector3[] dirs;
            Measure(pos, out dirs, out free, out exit);
            var cues = _logic.Update(now, free, exit, MovingAway(now, pos, dirs));
            for (var i = 0; i < cues.Count; i++) Play(cues[i].Key, cues[i].Value, i * 0.09f);
        }

        /// <summary>Shift+R: the radar's picture right now, in words.</summary>
        public static void Describe()
        {
            Transform player;
            if (!Ready(out player)) return;
            float[] free, exit;
            Vector3[] dirs;
            Measure(player.position, out dirs, out free, out exit);
            List<string> walls = new List<string>(), open = new List<string>(), exits = new List<string>();
            for (var d = 0; d < 4; d++)
            {
                var name = Strings.Direction(d * 2);
                if (exit[d] <= RadarLogic.ExitWithin) exits.Add(name);
                else if (free[d] < RadarLogic.WallWithin) walls.Add(name);
                else if (free[d] >= RadarLogic.OpenFrom) open.Add(name);
            }
            Speech.Say(Strings.RadarReading(Strings.ListAnd(walls), Strings.ListAnd(open), Strings.ListAnd(exits)));
        }

        private static void Off()
        {
            _active = false;
        }

        private static bool Ready(out Transform player)
        {
            player = null;
            if (!Application.loadedLevelName.Contains("_")) return false;
            var gs = GameManager.NowGameState;
            if ((gs != GAME_STATE.FIELD && gs != GAME_STATE.WORLD) || EventManager.IsEvent || UiCampManager.IsShowing
                || GuiManager.IsShowingMessageWindow || UiShopManager.IsShowing || MainCameraControl.cameraTransform == null) return false;
            var m = FieldPartyManager.Member;
            if (m == null || m.Count == 0 || m[0] == null || m[0].isFallFromCliff) return false;
            player = m[0].transform;
            return true;
        }

        /// <summary>Up, right, down, left on the screen (the basis the game moves the player in).</summary>
        private static void Measure(Vector3 pos, out Vector3[] dirs, out float[] free, out float[] exit)
        {
            var right = MainCameraControl.cameraTransform.right; right.y = 0f; right.Normalize();
            var fwd = Vector3.Cross(right, Vector3.up).normalized;
            dirs = new[] { fwd, right, -fwd, -right };
            free = new float[4];
            exit = new float[4];
            for (var d = 0; d < 4; d++) { free[d] = Nav.FreeAhead(pos, dirs[d], Look); exit[d] = float.MaxValue; }

            var now = Time.unscaledTime;
            if (now - _exitsAt > 1f)
            {
                _exitsAt = now;
                _exits.Clear();
                foreach (var j in Object.FindObjectsOfType<MapJump>())
                    if (j.gameObject.activeInHierarchy) _exits.Add(j.transform.position);
            }
            foreach (var e in _exits)
            {
                var to = e - pos;
                if (Mathf.Abs(to.y) > 3f) continue;
                to.y = 0f;
                var dist = to.magnitude;
                if (dist > RadarLogic.ExitKeep) continue;
                // The direction whose quarter it's in, and a way to it that doesn't run into a wall first.
                var best = 0;
                for (var d = 1; d < 4; d++) if (Vector3.Dot(to, dirs[d]) > Vector3.Dot(to, dirs[best])) best = d;
                if (dist > 0.3f && Nav.FreeAhead(pos, to, dist) < dist - Doorstep) continue;
                exit[best] = Mathf.Min(exit[best], dist);
            }
        }

        /// <summary>The direction the player is walking away from, or -1 when standing about.</summary>
        private static int MovingAway(float now, Vector3 pos, Vector3[] dirs)
        {
            _trail.Enqueue(new KeyValuePair<float, Vector3>(now, pos));
            while (_trail.Count > 1 && now - _trail.Peek().Key > 0.35f) _trail.Dequeue();
            var first = _trail.Peek();
            var moved = pos - first.Value; moved.y = 0f;
            var dt = now - first.Key;
            if (dt < 0.2f || moved.magnitude / dt < 1f) return -1;
            moved.Normalize();
            for (var d = 0; d < 4; d++) if (Vector3.Dot(moved, dirs[d]) < -0.7f) return d;
            return -1;
        }

        private static void Play(int dir, RadarLogic.Reading r, float delay)
        {
            var name = r == RadarLogic.Reading.Wall ? Sounds.RadarWall : r == RadarLogic.Reading.Exit ? Sounds.RadarExit : Sounds.RadarOpen;
            var pan = dir == RadarLogic.Right ? 0.9f : dir == RadarLogic.Left ? -0.9f : 0f;
            var pitch = dir == RadarLogic.Down ? 0.8f : dir == RadarLogic.Up ? 1.1f : 1f;
            Tones.Cue(name, pan, pitch, 0.9f, delay);
        }
    }
}
