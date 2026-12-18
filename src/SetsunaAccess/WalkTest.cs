using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using MelonLoader;
using Setsuna;
using UnityEngine;

namespace SetsunaAccess
{
    /// <summary>
    /// The walk tester. Started only by tools/walktest.ps1 with the switch --setsuna-walktest. It then:
    ///  - stays out of sight: the game draws into a small window that is hidden (and kept hidden) as soon as it
    ///    exists, and keeps running without focus. (-batchmode can't be used: the game waits on WaitForEndOfFrame,
    ///    161 times, and Unity never ends a frame in batch mode, so it sat on the boot screen forever.)
    ///  - stays silent: no speech, the mod's sounds off, and the game's own sound muted twice over (the
    ///    process's Windows volume and every CRI bus);
    ///  - writes nothing of the player's: every save, config, delete and achievement write is refused at the game's
    ///    own functions, and the mod writes only to UserData\SetsunaAccess\walktest;
    ///  - loads save slot 0 the way Continue does (read only), then visits every floor through the game's own
    ///    scene change, and on each walks to every scanner entry with walk-to, starting each from the arrival point;
    ///  - blocks what would take it off course: exits (touching one counts as reaching it), story events and
    ///    battles;
    ///  - writes report.txt and results.tsv, then quits.
    /// Options: --walktest-floors=MA_0032_02,MA_0003_01  --walktest-targets=N (per floor)  --walktest-speed=2
    /// </summary>
    internal static class WalkTest
    {
        public static readonly bool Enabled = HasArg("--setsuna-walktest");

        private static bool HasArg(string name)
        {
            foreach (var a in Environment.GetCommandLineArgs()) if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string Arg(string prefix)
        {
            foreach (var a in Environment.GetCommandLineArgs())
                if (a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return a.Substring(prefix.Length);
            return null;
        }

        [DllImport("winmm.dll")] private static extern int waveOutSetVolume(IntPtr device, uint volume);
        private delegate bool EnumProc(IntPtr hwnd, IntPtr lp);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lp);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int cmd);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();

        private static readonly EnumProc HideProc = HideOne;
        private static uint _pid;
        private static float _nextHide;

        /// <summary>Hides every visible top-level window of this process (Unity can show its window again on a resolution change).</summary>
        private static void HideWindows()
        {
            if (_pid == 0) _pid = GetCurrentProcessId();
            try { EnumWindows(HideProc, IntPtr.Zero); } catch { }
        }

        private static bool HideOne(IntPtr hwnd, IntPtr lp)
        {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == _pid && IsWindowVisible(hwnd)) ShowWindowAsync(hwnd, 0); // SW_HIDE (async: never waits on the window thread)
            return true;
        }

        private static bool Resolution_Prefix()
        {
            Screen.SetResolution(320, 180, false);
            return false;
        }

        // ---- setup -----------------------------------------------------------------------------

        public static void Init(HarmonyLib.Harmony h)
        {
            var real = Log.Dir;
            var dir = Path.Combine(real, "walktest");
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            Log.Redirect(dir);
            // The world map's remembered trails are part of how walk-to finds its way there: use a copy.
            try
            {
                var trails = Path.Combine(real, "trails");
                if (Directory.Exists(trails))
                {
                    Directory.CreateDirectory(Path.Combine(dir, "trails"));
                    foreach (var f in Directory.GetFiles(trails, "*.txt")) File.Copy(f, Path.Combine(Path.Combine(dir, "trails"), Path.GetFileName(f)), true);
                }
            }
            catch (Exception ex) { Line("could not copy trails: " + ex.Message); }

            // On Windows Vista and later this sets this process's own audio session to silent: the game's CRI output
            // included, before CRI even starts.
            try { waveOutSetVolume(IntPtr.Zero, 0); } catch { }

            HideWindows();
            Application.runInBackground = true;
            // The game sets its resolution (full screen, if that's the player's setting) at boot: keep it a small window.
            foreach (var m in typeof(Common).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public))
                if (m.Name == "ChangeScreenResolution") h.Patch(m, prefix: new HarmonyMethod(typeof(WalkTest), nameof(Resolution_Prefix)));

            Block(h, typeof(SteamManager), "WriteFile");
            Block(h, typeof(SteamManager), "DeleteFile");
            Block(h, typeof(SteamManager), "UnlockAchievement");
            Block(h, typeof(SaveDataManager), "Save");
            Block(h, typeof(SaveDataManager), "SaveConfig");
            Block(h, typeof(SaveDataManager), "DeleteSaveData");
            Hook(h, typeof(MapJump), "OnTriggerEnter", nameof(MapJump_Prefix));
            var upd = AccessTools.Method(typeof(InputManager), "Update");
            if (upd == null) { Line("HOOK MISSING InputManager.Update"); _fatal = true; }
            else h.Patch(upd, postfix: new HarmonyMethod(typeof(WalkTest), nameof(Input_Postfix)));
            Hook(h, typeof(EventManager), "CheckEvent", nameof(CheckEvent_Prefix));
            Hook(h, typeof(BattleManager), "StartEncount", nameof(Encount_Prefix));

            var speed = Arg("--walktest-speed=");
            float sp;
            if (speed != null && float.TryParse(speed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sp)) _speed = Mathf.Clamp(sp, 0.5f, 4f);
            var max = Arg("--walktest-targets=");
            int mx;
            if (max != null && int.TryParse(max, out mx)) _maxTargets = Math.Max(1, mx);
            var floors = Arg("--walktest-floors=");
            if (!string.IsNullOrEmpty(floors)) _only = new List<string>(floors.ToUpperInvariant().Split(','));
            Line("walk tester started; speed " + _speed + ", targets per floor " + (_maxTargets == int.MaxValue ? "all" : _maxTargets.ToString())
                 + (_only != null ? ", floors " + string.Join(",", _only.ToArray()) : ", every floor"));
        }

        private static void Block(HarmonyLib.Harmony h, Type t, string method)
        {
            Hook(h, t, method, nameof(Refuse_Prefix));
        }

        private static void Hook(HarmonyLib.Harmony h, Type t, string method, string prefix)
        {
            var m = AccessTools.Method(t, method);
            if (m == null) { Line("HOOK MISSING " + t.Name + "." + method + " - stopping, to be safe"); _fatal = true; return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(WalkTest), prefix));
        }

        private static bool Refuse_Prefix(System.Reflection.MethodBase __originalMethod)
        {
            Line("refused a write: " + __originalMethod.DeclaringType.Name + "." + __originalMethod.Name);
            return false;
        }

        private static Transform _touchedExit;

        private static bool MapJump_Prefix(MapJump __instance) { _touchedExit = __instance.transform; return false; }

        private static bool CheckEvent_Prefix(ref bool __result) { __result = false; return false; }

        private static bool Encount_Prefix() { _encounters++; return false; }

        // A message box ("It's locked...") waits for the confirm button, which nobody presses in a test run: it froze
        // the party for the last 29 floors of the first full run. Press it (Circle advances messages); a question
        // gets Cancel, so nothing is ever accepted.
        private static float _msgSince = -1f, _nextPress;
        private static FieldInfo _circle, _cross;
        private static int _dismissed;

        private static void Input_Postfix(InputManager __instance)
        {
            if (!GuiManager.IsWaitingMessage && !GuiManager.IsShowingMessageWindow) { _msgSince = -1f; return; }
            var now = Time.realtimeSinceStartup;
            if (_msgSince < 0f) { _msgSince = now; return; }
            if (now - _msgSince < 0.6f || now < _nextPress) return;
            _nextPress = now + 0.4f;
            if (_circle == null)
            {
                _circle = typeof(InputManager).GetField("isInputCircle", BindingFlags.Instance | BindingFlags.NonPublic);
                _cross = typeof(InputManager).GetField("isInputCross", BindingFlags.Instance | BindingFlags.NonPublic);
            }
            var win = Reflect.Get<object>(UnityEngine.Object.FindObjectOfType<GuiManager>(), "uiMsgWin");
            var prop = win == null ? null : win.GetType().GetProperty("IsShowingSelectMessage");
            var question = prop != null && (bool)prop.GetValue(win, null);
            var f = question ? _cross : _circle;
            if (f == null) return;
            f.SetValue(__instance, true);
            _dismissed++;
            Line("pressed " + (question ? "cancel on a question" : "confirm on a message") + ": " + Speech.Last);
        }

        // ---- the run ---------------------------------------------------------------------------

        private enum Phase { Boot, Loading, NextFloor, WaitFloor, WaitMap, NextTarget, Settle, Walking, Done }

        private static Phase _phase = Phase.Boot;
        private static float _phaseAt, _speed = 2f;
        private static int _maxTargets = int.MaxValue, _encounters;
        private static bool _fatal;
        private static List<string> _only, _floors;
        private static int _floorIndex = -1, _targetIndex;
        private static string _floor, _floorName;
        private static Vector3 _home, _homeRot;
        private static List<Field.TestTarget> _targets;
        private static Field.TestTarget _t;
        private static int _bumps0;
        private static float _walkStart, _straight;
        private static readonly StringBuilder _report = new StringBuilder();
        private static readonly StringBuilder _tsv = new StringBuilder("floor\tname\tkind\ttarget\tresult\tseconds\tstraight_m\twalked_m\tend_dist_m\tstuck\tbumps\treach\tend\n");
        private static readonly Dictionary<string, int> _totals = new Dictionary<string, int>();
        private static int _floorOk, _floorAll;

        private static void Go(Phase p) { _phase = p; _phaseAt = Time.realtimeSinceStartup; }
        private static float InPhase { get { return Time.realtimeSinceStartup - _phaseAt; } }

        private static void Line(string s)
        {
            Log.Append("walktest.log", s);
            MelonLogger.Msg("[walktest] " + s);
        }

        public static void Tick()
        {
            if (_fatal) { Finish("a safety hook could not be applied"); return; }
            if (Time.realtimeSinceStartup >= _nextHide)
            {
                _nextHide = Time.realtimeSinceStartup + 0.25f;
                HideWindows();
                if (!Application.runInBackground) Application.runInBackground = true;
            }
            if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
            if (Application.targetFrameRate != -1) Application.targetFrameRate = -1;
            MuteCri();
            switch (_phase)
            {
                case Phase.Boot:
                    // The boot screen's settings window waits for OK: close it (its config save is refused).
                    if (BootManager.IsBoot && GuiManager.IsShowingConfig)
                    {
                        var cw = UnityEngine.Object.FindObjectOfType<UiConfigWindow>();
                        if (cw != null && Reflect.Get<bool>(cw, "isOpen") && !Reflect.Get<bool>(cw, "isClosing")) { Line("closing the boot settings window"); cw.Close(); }
                    }
                    if (Application.loadedLevelName == "Title" && InPhase > 4f && UnityEngine.Object.FindObjectOfType<GameManager>() != null)
                    {
                        Line("title reached; loading save slot 0 (read only)");
                        MelonCoroutines.Start(GameManager.StartLoadGame(0));
                        Go(Phase.Loading);
                    }
                    else if (InPhase > 240f) Finish("the title screen never came (scene " + Application.loadedLevelName + ")");
                    break;
                case Phase.Loading:
                    if (FieldReady()) { Line("save loaded on " + Application.loadedLevelName); BuildFloorList(); Go(Phase.NextFloor); }
                    else if (InPhase > 180f) Finish("the save never reached the field");
                    break;
                case Phase.NextFloor: NextFloor(); break;
                case Phase.WaitFloor:
                    if (FieldReady() && Application.loadedLevelName.StartsWith("ma_") && InPhase > 1.5f) { Go(Phase.WaitMap); }
                    else if (InPhase > 90f) { FloorLine("did not load"); Go(Phase.NextFloor); }
                    break;
                case Phase.WaitMap:
                    if (WalkMap.Current != null || InPhase > 45f) StartFloor();
                    break;
                case Phase.NextTarget: NextTarget(); break;
                case Phase.Settle:
                    if (InPhase > 0.4f) StartWalk();
                    break;
                case Phase.Walking: Walking(); break;
            }
        }

        private static void MuteCri()
        {
            try
            {
                if (!CriAtomPlugin.isInitialized) return;
                for (var bus = 0; bus < 8; bus++) CriAtomExAsr.SetBusVolume(bus, 0f);
            }
            catch { }
        }

        private static bool FieldReady()
        {
            var gs = GameManager.NowGameState;
            var m = FieldPartyManager.Member;
            return SceneManager.IsReadyField && !SceneManager.IsChangingScene && (gs == GAME_STATE.FIELD || gs == GAME_STATE.WORLD)
                   && m != null && m.Count > 0 && m[0] != null;
        }

        private static void BuildFloorList()
        {
            _floors = new List<string>();
            var pm = UnityEngine.Object.FindObjectOfType<ParameterManager>();
            var table = Reflect.Get<Dictionary<string, FloorDataInfo>>(pm, "floorDataParameter");
            if (table == null) { Finish("no floor table"); return; }
            foreach (var kv in table)
            {
                if (kv.Value == null || string.IsNullOrEmpty(kv.Value.sceneName) || !kv.Value.sceneName.StartsWith("ma_")) continue;
                if (_only != null && !_only.Contains(kv.Key.ToUpperInvariant())) continue;
                if (MapData.Jumps(kv.Key, true).Count == 0) continue; // nowhere to arrive: entered only by events
                _floors.Add(kv.Key);
            }
            _floors.Sort(StringComparer.Ordinal);
            Line(_floors.Count + " floors to visit");
            _report.Append("Walk test, ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm")).Append(", ").Append(_floors.Count).Append(" floors\r\n\r\n");
        }

        private static void NextFloor()
        {
            AutoWalk.Stop(null);
            _floorIndex++;
            if (_floors == null || _floorIndex >= _floors.Count) { Finish(null); return; }
            _floor = _floors[_floorIndex];
            _floorName = MapData.FloorName(_floor);
            var arrival = MapData.Jumps(_floor, true)[0].Id;
            Line("floor " + (_floorIndex + 1) + "/" + _floors.Count + ": " + _floor + " " + _floorName + " at " + arrival);
            _touchedExit = null;
            SceneManager.ChangeScene(_floor, arrival);
            Go(Phase.WaitFloor);
        }

        private static void StartFloor()
        {
            Time.timeScale = 1f;
            // Monsters would wander into the walks: send them away (battles are refused anyway).
            foreach (var e in UnityEngine.Object.FindObjectsOfType<EnemyControl>()) if (e != null) e.gameObject.SetActive(false);
            DumpColliders();
            CheckGround();
            var leader = FieldPartyManager.Member[0].transform;
            _home = leader.position;
            _homeRot = leader.eulerAngles;
            _targets = Field.TestTargets();
            if (_targets.Count > _maxTargets) _targets = _targets.GetRange(0, _maxTargets);
            var map = WalkMap.Current;
            _report.Append(_floor).Append(" ").Append(_floorName).Append(" (scene ").Append(Application.loadedLevelName).Append("): ")
                   .Append(map == null ? "NO WALK MAP (probes only)" : "map " + map.Stats).Append("; ").Append(_targets.Count).Append(" places\r\n");
            _floorOk = _floorAll = 0;
            _targetIndex = -1;
            Go(Phase.NextTarget);
        }

        /// <summary>
        /// Rays straight down every metre across the walk map: each up-facing ground hit the map has no level for is a
        /// hole in the map (the party can stand there but routes go round it). Writes groundcheck_&lt;floor&gt;.txt.
        /// </summary>
        private static void CheckGround()
        {
            var g = WalkMap.Current;
            if (g == null) return;
            var mask = 1 << LayerMask.NameToLayer("HitGround");
            var sb = new StringBuilder();
            int rays = 0, hits = 0, missing = 0;
            var byCollider = new Dictionary<string, int>();
            for (var z = g.Z0; z < g.Z0 + g.NZ; z += 2)
                for (var x = g.X0; x < g.X0 + g.NX; x += 2)
                {
                    rays++;
                    var origin = new Vector3((x + 0.5f) * WalkGrid.Cell, 200f, (z + 0.5f) * WalkGrid.Cell);
                    foreach (var h in Physics.RaycastAll(origin, Vector3.down, 400f, mask))
                    {
                        if (h.normal.y < WalkGrid.Steep) continue;
                        hits++;
                        if (g.Near(x, z, h.point.y, 0.3f) >= 0) continue;
                        missing++;
                        var key = h.collider.name;
                        int n; byCollider.TryGetValue(key, out n); byCollider[key] = n + 1;
                        if (missing <= 60)
                            sb.Append("missing ").Append(NavLog.P(h.point)).Append(" normal y ").Append(h.normal.y.ToString("0.00"))
                              .Append(" tri ").Append(h.triangleIndex).Append(" on ").Append(h.collider.name)
                              .Append("; map levels here: ").Append(g.LevelCount(x, z)).Append("\r\n");
                    }
                }
            var head = new StringBuilder();
            head.Append(rays).Append(" rays, ").Append(hits).Append(" ground hits, ").Append(missing).Append(" not on the map");
            foreach (var kv in byCollider) head.Append("; ").Append(kv.Key).Append(" ").Append(kv.Value);
            Line("ground check: " + head);
            try { File.WriteAllText(Path.Combine(Log.Dir, "groundcheck_" + _floor + ".txt"), head + "\r\n" + sb); } catch { }
        }

        /// <summary>Every collider in the scene, active or not, and what switched off the inactive ones.</summary>
        private static void DumpColliders()
        {
            var sb = new StringBuilder();
            foreach (var c in Resources.FindObjectsOfTypeAll<Collider>())
            {
                if (c == null) continue;
                var path = c.name;
                Transform off = null;
                for (var t = c.transform; t != null; t = t.parent)
                {
                    if (t != c.transform) path = t.name + "/" + path;
                    if (!t.gameObject.activeSelf && off == null) off = t;
                }
                sb.Append(c.gameObject.activeInHierarchy ? "ACTIVE " : "off    ").Append(c.enabled ? "" : "(disabled) ").Append(c.isTrigger ? "(trigger) " : "")
                  .Append(LayerMask.LayerToName(c.gameObject.layer)).Append(' ').Append(c.GetType().Name).Append(' ').Append(path)
                  .Append(" bounds ").Append(c.bounds.center).Append(' ').Append(c.bounds.size);
                if (off != null)
                {
                    sb.Append(" | switched off at ").Append(off.name).Append(" [");
                    foreach (var m in off.GetComponents<Component>()) if (m != null) sb.Append(m.GetType().Name).Append(' ');
                    sb.Append(']');
                }
                sb.Append("\r\n");
            }
            try { File.WriteAllText(Path.Combine(Log.Dir, "colliders_" + _floor + ".txt"), sb.ToString()); } catch { }
        }

        private static void FloorLine(string what)
        {
            _report.Append(_floor).Append(" ").Append(_floorName).Append(": ").Append(what).Append("\r\n\r\n");
            Count(what.StartsWith("did not") ? "floor failed to load" : what);
        }

        private static void NextTarget()
        {
            _targetIndex++;
            while (_targetIndex < _targets.Count && (_targets[_targetIndex].Transform == null || !_targets[_targetIndex].Transform.gameObject.activeInHierarchy)) _targetIndex++;
            if (_targetIndex >= _targets.Count)
            {
                _report.Append("  ").Append(_floorOk).Append(" of ").Append(_floorAll).Append(" reached\r\n\r\n");
                Flush();
                Go(Phase.NextFloor);
                return;
            }
            _t = _targets[_targetIndex];
            _starts = Starts(_t.Transform.position);
            _startIdx = 0;
            Place(_starts[0]);
        }

        private static List<Vector3> _starts;
        private static int _startIdx;

        /// <summary>
        /// Where walks to this target start. Normally the floor's first arrival point. The world map is several land
        /// areas joined only through field and dungeon floors (the walk map shows no ground between them, and the
        /// player's own trails agree), so from Nive most exits really can't be walked to: there, start from the
        /// nearest other arrival points at least 20 m away (each exit has one beside it), trying up to three.
        /// </summary>
        private static List<Vector3> Starts(Vector3 target)
        {
            var list = new List<Vector3>();
            if (MapData.IsWorldMap(_floor))
            {
                var pts = new List<Vector3>();
                foreach (var j in MapData.Jumps(_floor, true)) if (Flat(j.Pos - target) >= 20f) pts.Add(j.Pos);
                pts.Sort((a, b) => Flat(a - target).CompareTo(Flat(b - target)));
                for (var i = 0; i < pts.Count && list.Count < 3; i++) list.Add(pts[i]);
            }
            if (list.Count == 0) list.Add(_home);
            return list;
        }

        /// <summary>Puts the party at a start point, the way the game places it after a map jump.</summary>
        private static void Place(Vector3 at)
        {
            var pos = at; var rot = _homeRot;
            FieldPartyManager.SetPartyPosition(ref pos, ref rot);
            var pc = FieldPartyManager.Member[0] as PlayerControl;
            if (pc != null) pc.ResetPosition(at);
            Nav.BreakTrail();
            _touchedExit = null;
            Go(Phase.Settle);
        }

        private static void StartWalk()
        {
            var leader = FieldPartyManager.Member[0].transform;
            var d = _t.Transform.position - leader.position; d.y = 0f;
            _straight = d.magnitude;
            _bumps0 = Field.BumpCount;
            _walkStart = Time.time;
            Time.timeScale = _speed;
            Guide.SetTarget(_t.Transform, _t.Arrive);
            AutoWalk.Start(_t.Transform, _t.Name, _t.Arrive);
            Go(Phase.Walking);
        }

        private static void Walking()
        {
            if (GameManager.NowGameState == GAME_STATE.BATTLE || EventManager.IsEvent)
            {
                if (InPhase > 30f) { AutoWalk.Stop("test: stuck in a battle or event"); }
            }
            if (AutoWalk.Active && _touchedExit != null && _touchedExit == _t.Transform) AutoWalk.Stop("test: exit trigger reached");
            if (AutoWalk.Active && Time.time - _walkStart > 120f) AutoWalk.Stop("test: timed out after 120 s");
            if (AutoWalk.Active) return;
            Time.timeScale = 1f;

            var leader = FieldPartyManager.Member[0].transform;
            var d = _t.Transform == null ? 0f : Flat(_t.Transform.position - leader.position);
            var end = AutoWalk.LastEnd ?? "";
            string result;
            if (end == "test: exit trigger reached" || end.StartsWith("Arrived")) result = "reached";
            else if (_t.Transform != null && d <= _t.Arrive + 1.2f) result = "reached";
            else if (end.StartsWith("Blocked") || end == Strings.FlagBlocked) result = "blocked";
            else if (end.StartsWith("test: timed out")) result = "timeout";
            else if (end.Length == 0) result = "ended";
            else result = "other";
            // On the world map "no way" can just mean a start on another land area: try the next start.
            if (result == "other" && _startIdx + 1 < _starts.Count)
            {
                Line("  no way from start " + (_startIdx + 1) + " to " + _t.Name + "; trying the next");
                _startIdx++;
                Place(_starts[_startIdx]);
                return;
            }
            _floorAll++;
            if (result == "reached") _floorOk++;
            Count(result + " " + _t.Kind);
            Count(result);
            var secs = Time.time - _walkStart;
            var bumps = Field.BumpCount - _bumps0;
            _report.Append("  ").Append(result == "reached" ? "ok  " : "FAIL").Append(" ").Append(_t.Kind).Append(" ").Append(_t.Name)
                   .Append(": ").Append(result).Append(", ").Append(secs.ToString("0")).Append(" s, ").Append(_straight.ToString("0")).Append(" m away, walked ")
                   .Append(AutoWalk.LastWalked.ToString("0")).Append(" m").Append(result == "reached" ? "" : ", ended " + d.ToString("0.0") + " m short")
                   .Append(AutoWalk.LastStuck > 0 ? ", stuck " + AutoWalk.LastStuck : "").Append(bumps > 0 ? ", bumps " + bumps : "")
                   .Append(_t.Reach == Nav.Reach.No ? " (scanner already called it unreachable)" : "")
                   .Append(_starts.Count > 1 || _starts[0] != _home ? " (from start " + (_startIdx + 1) + " of " + _starts.Count + ")" : "")
                   .Append(result == "reached" ? "" : " [" + end + "]").Append("\r\n");
            _tsv.Append(_floor).Append('\t').Append(_floorName).Append('\t').Append(_t.Kind).Append('\t').Append(_t.Name).Append('\t').Append(result)
                .Append('\t').Append(secs.ToString("0.0")).Append('\t').Append(_straight.ToString("0.0")).Append('\t').Append(AutoWalk.LastWalked.ToString("0.0"))
                .Append('\t').Append(d.ToString("0.0")).Append('\t').Append(AutoWalk.LastStuck).Append('\t').Append(bumps).Append('\t').Append(_t.Reach)
                .Append('\t').Append(end).Append('\n');
            Go(Phase.NextTarget);
        }

        private static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

        private static void Count(string key)
        {
            int n; _totals.TryGetValue(key, out n); _totals[key] = n + 1;
        }

        private static void Flush()
        {
            try
            {
                var sum = new StringBuilder();
                var keys = new List<string>(_totals.Keys);
                keys.Sort(StringComparer.Ordinal);
                sum.Append("Totals so far").Append(_encounters > 0 ? " (battles refused: " + _encounters + ")" : "").Append(":\r\n");
                foreach (var k in keys) sum.Append("  ").Append(k).Append(": ").Append(_totals[k]).Append("\r\n");
                File.WriteAllText(Path.Combine(Log.Dir, "report.txt"), sum + "\r\n" + _report);
                File.WriteAllText(Path.Combine(Log.Dir, "results.tsv"), _tsv.ToString());
            }
            catch (Exception ex) { Line("report write failed: " + ex.Message); }
        }

        private static void Finish(string why)
        {
            if (_phase == Phase.Done) return;
            _phase = Phase.Done;
            Time.timeScale = 1f;
            if (why != null) { Line("STOPPED: " + why); _report.Append("\r\nSTOPPED: ").Append(why).Append("\r\n"); }
            else Line("all floors done");
            Flush();
            File.WriteAllText(Path.Combine(Log.Dir, "done.txt"), why ?? "ok");
            Application.Quit();
        }
    }
}
