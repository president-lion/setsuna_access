using System.Collections.Generic;
using Setsuna;
using UnityEngine;

namespace SetsunaAccess
{
    /// <summary>
    /// Field exploration: place names on arrival, and a scanner over nearby people, chests,
    /// exits, save points and sparkle spots. Directions are screen-relative (up = away from
    /// the camera), matching W/A/S/D. An optional beacon beeps toward the selected object.
    /// </summary>
    internal static class Field
    {
        // Spot and Enemy are only ever selected by the objective finder (N), never listed by category.
        // Category order follows this enum up to Enemy; Spot is only for story objectives.
        private enum Kind { Person, Chest, Exit, SavePoint, Sparkle, Switch, Enemy, Spot }

        private sealed class Target
        {
            public Kind Kind;
            public Transform Transform;
            public string Name;
            public float Distance;
        }

        // Category 0 = everything, then one per Kind.
        private static readonly string[] Categories =
            { Strings.CatAll, Strings.CatPeople, Strings.CatChests, Strings.CatExits, Strings.CatSavePoints, Strings.CatSparkles, Strings.CatSwitches, Strings.CatEnemies };

        private const float MaxRange = 1000f;

        private static int _category;
        private static int _index = -1;
        private static Transform _selected;
        private static string _selectedName;
        private static Kind _selectedKind;
        private static string _lastTelop;

        private static int _hidden;
        private static bool _saidNoPath;
        private static float _nextBeep;

        // ---- place names ----------------------------------------------------------------

        public static void OnTelop(string text)
        {
            var s = TextClean.Clean(text);
            if (s.Length == 0) return;
            _lastTelop = s;
            Speech.Say(s, false);
        }

        public static void OnFloorReady(FloorDataInfo floor)
        {
            if (floor != null) NavLog.Line("map: " + TextClean.Clean(floor.mapName) + " (" + floor.id + ", scene " + Application.loadedLevelName + ")");
            _logCollidersAt = Time.unscaledTime + 3f; // objects the game spawns after the scene loads
            AutoWalk.Stop(null);
            CancelPendingPath();
            Guide.Clear();
            _selected = null;
            _index = -1;
            var name = floor == null ? "" : TextClean.Clean(floor.mapName);
            if (name.Length == 0) return;
            if (name == _lastTelop) { _lastTelop = null; return; }
            _lastTelop = null;
            Speech.Say(name, false);
        }

        public static void SayLocation()
        {
            if (!InField()) return;
            var name = TextClean.Clean(SceneManager.CurrentFloorInfo == null ? "" : SceneManager.CurrentFloorInfo.mapName);
            Speech.Say(name.Length > 0 ? name : Strings.UnknownPlace);
        }

        public static void SayParty()
        {
            if (!InField()) return;
            var m = FieldPartyManager.Member;
            if (m == null) return;
            var parts = new List<string>();
            foreach (var pc in m)
            {
                if (pc == null || pc.charaParam == null) continue;
                var p = pc.charaParam;
                parts.Add(TextClean.Clean(p.Name) + ", " + Strings.Hp(p.Hp, p.MaxHp) + ", " + Strings.Mp(p.Mp, p.MaxMp));
            }
            Speech.Say(string.Join(". ", parts.ToArray()));
        }

        // ---- scanner --------------------------------------------------------------------

        public static void NextCategory(int step)
        {
            if (!CanScan()) return;
            // Skip empty categories ("Save points, 0 things" over and over); Everything always stops.
            List<Target> list = null;
            for (var tries = 0; tries < Categories.Length; tries++)
            {
                _category = (_category + step + Categories.Length) % Categories.Length;
                list = Scan();
                if (list.Count > 0 || _hidden > 0 || _category == 0) break;
            }
            _index = -1;
            var line = Categories[_category] + ", " + Strings.Count(list.Count);
            if (_hidden > 0) line += ", " + Strings.HiddenUnreachable(_hidden);
            Speech.Say(line);
        }

        /// <summary>Shift+End: show or hide things there's no walkable way to.</summary>
        public static void ToggleReachFilter()
        {
            Settings.HideUnreachable = !Settings.HideUnreachable;
            Speech.Say(Settings.HideUnreachable ? Strings.FilterOn : Strings.FilterOff);
        }

        public static void Cycle(int step)
        {
            if (!CanScan()) return;
            var list = Scan();
            if (list.Count == 0)
            {
                var none = _category == 0 ? Strings.NothingHere : Strings.NothingNearby(Categories[_category]);
                if (_hidden > 0) none += " " + Strings.HiddenUnreachable(_hidden) + ".";
                Speech.Say(none);
                return;
            }
            // Keep the same object selected even if the distance order changed.
            var cur = _selected == null ? -1 : list.FindIndex(t => t.Transform == _selected);
            _index = cur < 0 ? (step > 0 ? 0 : list.Count - 1) : (cur + step + list.Count) % list.Count;
            var t0 = list[_index];
            Select(t0.Transform, t0.Name, t0.Kind);
            Speech.Say(Strings.Item(Describe(t0.Name, t0.Transform), _index, list.Count));
        }

        private static void Select(Transform t, string name, Kind kind)
        {
            // Objective and save point picks name things themselves: the player's own name wins, as in the scanner.
            var custom = Names.Get(NameKey(t, kind));
            if (custom != null) name = custom;
            var player = Player();
            NavLog.Line("select: " + name + " [" + kind + "] " + NavLog.P(t.position)
                        + (player == null ? "" : ", player " + NavLog.P(player.position)));
            _selected = t;
            _selectedName = name;
            _selectedKind = kind;
            CancelPendingPath();
            if (!AutoWalk.Active) Guide.SetTarget(t, ArriveRadius(kind));
        }

        /// <summary>How close a walkable spot must be for something to count as reachable.</summary>
        private static float ReachSlack(Kind kind)
        {
            switch (kind)
            {
                case Kind.Person: return 2.2f;
                case Kind.Chest: return 1.8f;
                case Kind.SavePoint: return 1.8f;
                case Kind.Sparkle: return 1.2f;
                case Kind.Switch: return 1.5f;
                case Kind.Exit: return 3f; // house exits sit behind solid doors
                default: return 2.5f;
            }
        }

        /// <summary>Stop where the game lets you interact; walk right into exits.</summary>
        private static float ArriveRadius(Kind kind)
        {
            switch (kind)
            {
                case Kind.Person: return 1.6f;
                case Kind.Chest: return 1.3f;
                case Kind.SavePoint: return 1.0f;
                case Kind.Sparkle: return 0.7f;
                case Kind.Switch: return 0.8f; // the game reacts within 1 m, facing it
                case Kind.Spot: return 0.3f;
                case Kind.Enemy: return 0.6f;
                default: return 0.2f;
            }
        }

        /// <summary>Home: straight-line direction and distance, then the walkable way there.</summary>
        public static void RepeatSelected()
        {
            if (!CanScan()) return;
            if (_selected == null || !_selected.gameObject.activeInHierarchy) { Speech.Say(Strings.NothingSelected); return; }
            var line = Describe(_selectedName, _selected);
            var player = Player();
            if (player != null)
            {
                Guide.SetTarget(_selected, ArriveRadius(_selectedKind));
                if (Guide.Complete(player.position, 30)) line += ". " + PathLine(player);
                else
                {
                    // Still searching: say the rest when it's done instead of freezing the game.
                    line += ". " + Strings.FindingWay;
                    if (!_pathPending) { _pathPending = true; Guide.Finished += SayPendingPath; }
                }
            }
            Speech.Say(line);
        }

        private static bool _pathPending;

        /// <summary>Forget an unfinished Home path search (new selection or new map), so it isn't spoken later.</summary>
        public static void CancelPendingPath()
        {
            if (!_pathPending) return;
            Guide.Finished -= SayPendingPath;
            _pathPending = false;
        }

        private static void SayPendingPath()
        {
            Guide.Finished -= SayPendingPath;
            _pathPending = false;
            var player = Player();
            if (player != null && _selected != null && Guide.Target == _selected) Speech.Say(PathLine(player), false);
        }

        private static string PathLine(Transform player)
        {
            Vector3 aim;
            float left;
            if (!Guide.Aim(player.position, out aim, out left)) return Strings.NoPath;
            var ahead = Guide.Ahead(player.position);
            if (ahead == null || ahead.Count < 2)
            {
                Vector2 screen;
                var leg = Relative(player.position, aim, out screen);
                return Strings.PathInfo(Mathf.RoundToInt(left), Strings.Direction(Octant(screen)), Mathf.RoundToInt(leg));
            }
            // The way as its main stretches: "Path 14 meters: up 5, then left 6, then up 3" (at most four).
            var pts = ScreenPoints(ahead);
            var legs = RouteShape.Legs(pts, RouteShape.Bends(pts, 0.6f), 1f);
            var words = new List<string>();
            for (var i = 0; i < legs.Count && i < 4; i++) words.Add(Strings.Leg(Strings.Direction(legs[i].Octant), Mathf.RoundToInt(legs[i].Length)));
            return Strings.PathLegs(Mathf.RoundToInt(left), words);
        }

        /// <summary>World points as screen-plane points (x right, y up the screen), for RouteShape.</summary>
        private static List<RouteShape.P> ScreenPoints(List<Vector3> world)
        {
            var right = MainCameraControl.cameraTransform.right; right.y = 0f; right.Normalize();
            var fwd = Vector3.Cross(right, Vector3.up).normalized;
            var pts = new List<RouteShape.P>(world.Count);
            foreach (var w in world) pts.Add(new RouteShape.P(Vector3.Dot(w, right), Vector3.Dot(w, fwd)));
            return pts;
        }

        // Spoken turns: the bend being walked toward, and the last one spoken (a re-plan mustn't say it twice).
        private static Vector3 _turnSaidAt = new Vector3(float.MaxValue, 0f, 0f);
        private static Transform _turnTarget;
        private static float _turnCheck;

        /// <summary>
        /// With the beacon guiding (not walk-to), say the new direction on reaching a bend in the way: within
        /// 1.5 m of a real bend whose next stretch goes another way for at least a metre.
        /// </summary>
        private static void TurnTick(Transform player, Transform target)
        {
            var now = Time.unscaledTime;
            if (now < _turnCheck) return;
            _turnCheck = now + 0.15f;
            if (target != _turnTarget) { _turnTarget = target; _turnSaidAt = new Vector3(float.MaxValue, 0f, 0f); }
            var ahead = Guide.Ahead(player.position);
            if (ahead == null || ahead.Count < 3) return;
            var pts = ScreenPoints(ahead);
            var bends = RouteShape.Bends(pts, 0.6f);
            if (bends.Count < 3) return;
            // bends[0] is the player; bends[1] the next bend, bends[2] where the stretch after it leads.
            var bend = ahead[bends[1]];
            var to = bend - player.position; to.y = 0f;
            if (to.magnitude > 1.5f) return;
            var saidGap = bend - _turnSaidAt; saidGap.y = 0f;
            if (saidGap.magnitude < 1.5f) return;
            var before = pts[bends[1]] - pts[bends[0]];
            var after = pts[bends[2]] - pts[bends[1]];
            if (after.Length < 1f) return;
            var newDir = RouteShape.Octant(after);
            // At the bend the stretch so far can be too short to show its direction: compare with the facing then.
            var oldDir = before.Length >= 0.5f ? RouteShape.Octant(before) : -1;
            if (oldDir == newDir) return;
            _turnSaidAt = bend;
            Speech.Say(Strings.TurnNow(Strings.Direction(newDir)), false);
        }

        public static void WalkToSelected()
        {
            if (!CanScan()) return;
            if (!Settings.WalkTo) { if (AutoWalk.Active) AutoWalk.Stop(null); Speech.Say(Strings.WalkToDisabled); return; }
            if (AutoWalk.Active)
            {
                // A held Control+Home repeats; only a deliberate second press stops the walk.
                if (AutoWalk.Age > 1.5f) AutoWalk.Stop(Strings.WalkCancelled);
                return;
            }
            if (_selected == null || !_selected.gameObject.activeInHierarchy) { Speech.Say(Strings.NothingSelected); return; }
            var arrive = ArriveRadius(_selectedKind);
            Guide.SetTarget(_selected, arrive);
            AutoWalk.Start(_selected, _selectedName, arrive);
        }

        public static void ToggleBeacon()
        {
            Settings.Beacon = !Settings.Beacon;
            Speech.Say(Settings.Beacon ? Strings.BeaconOn : Strings.BeaconOff);
        }

        /// <summary>Times the leader pushed and didn't move (the walk tester counts them).</summary>
        public static int BumpCount;

        // Bump detection: the player is pushing a direction but the leader isn't moving.
        private static Vector3 _bumpPos;
        private static float _bumpSince = -1f, _nextBump;
        // One thud per wall: re-armed by letting go, pushing another way or moving on.
        private static bool _bumpArmed = true;
        private static Vector2 _bumpInput;
        private static Vector3 _bumpAt;

        private static void BumpTick()
        {
            if (!InField()) return;
            var gs = GameManager.NowGameState;
            if ((gs != GAME_STATE.FIELD && gs != GAME_STATE.WORLD) || EventManager.IsEvent || UiCampManager.IsShowing
                || GuiManager.IsShowingMessageWindow || UiShopManager.IsShowing)
            {
                _bumpSince = -1f;
                return;
            }
            var leader = Player();
            var pushing = InputManager.Horizontal != 0f || InputManager.Vertical != 0f;
            var members = FieldPartyManager.Member;
            Unstick.Tick(members != null && members.Count > 0 ? members[0] : null, pushing);
            // Mid-fall heights are on the parabola, not on ground: recording them made ledges look climbable.
            if (leader != null)
            {
                if (members[0].isFallFromCliff) Nav.BreakTrail();
                else Nav.TrackWalked(leader.position);
            }
            if (leader == null || !pushing) { _bumpSince = -1f; _bumpArmed = true; return; }
            var input = new Vector2(InputManager.Horizontal, InputManager.Vertical);
            // Pushing another way, or walking on from where it sounded: the next wall is a new one.
            if (!_bumpArmed && (Vector2.Angle(input, _bumpInput) > 45f || (leader.position - _bumpAt).magnitude > 0.3f)) _bumpArmed = true;

            var now = Time.unscaledTime;
            if (_bumpSince < 0f) { _bumpSince = now; _bumpPos = leader.position; return; }
            if (now - _bumpSince < 0.25f) return;

            var moved = leader.position - _bumpPos;
            moved.y = 0f;
            if (moved.magnitude < 0.08f && now >= _nextBump)
            {
                BumpCount++;
                if (Settings.BumpSound && _bumpArmed)
                {
                    // From the side pushed toward; a little lower pushing down the screen.
                    var dirIn = input.normalized;
                    Tones.Bump(Mathf.Clamp(dirIn.x, -1f, 1f) * 0.9f, dirIn.y < -0.5f ? 0.85f : 1f);
                    _bumpArmed = false;
                    _bumpInput = input;
                    _bumpAt = leader.position;
                }
                _nextBump = now + 0.55f;
                // Teach the route finder about whatever is here, so the beacon stops pointing into it.
                if (Guide.Target != null && !AutoWalk.Active)
                {
                    var right = MainCameraControl.cameraTransform.right; right.y = 0f; right.Normalize();
                    var fwd = Vector3.Cross(right, Vector3.up).normalized;
                    var push = right * InputManager.Horizontal + fwd * InputManager.Vertical;
                    NavLog.Line("bump at " + NavLog.P(leader.position) + " pushing " + NavLog.D(push));
                    Nav.LearnFromBump(leader.position, push);
                    Guide.Stuck(leader.position, push);
                }
            }
            _bumpSince = now;
            _bumpPos = leader.position;
        }

        public static void Tick()
        {
            BumpTick();
            if (InField()) GimmickTick();
            // While walking, the beacon points along the walk (one Guide target: two would reset each other's route).
            var target = AutoWalk.Active ? AutoWalk.Target : _selected;
            var arrive = AutoWalk.Active ? AutoWalk.ArriveRadius : ArriveRadius(_selectedKind);
            if (!Settings.Beacon || target == null) return;
            if (!InField() || !target.gameObject.activeInHierarchy) return;
            var gs = GameManager.NowGameState;
            if (gs != GAME_STATE.FIELD && gs != GAME_STATE.WORLD) return;
            // Quiet during dialogue, cutscenes, chest messages and menus, as in battle.
            if (EventManager.IsEvent || GuiManager.IsShowingMessageWindow || UiCampManager.IsShowing) return;

            var player = Player();
            if (player == null) return;
            Guide.SetTarget(target, arrive);
            Vector3 aim;
            float left;
            var routed = Guide.Aim(player.position, out aim, out left);
            if (routed && Settings.TurnPrompts && !AutoWalk.Active) TurnTick(player, target);
            if (Time.unscaledTime < _nextBeep) return;
            Vector2 toTarget;
            var straight = Relative(player.position, target.position, out toTarget);
            if (straight <= Mathf.Max(1.5f, arrive + 0.3f))
            {
                _nextBeep = Time.unscaledTime + 1.5f;
                Tones.Beacon(0f, 2f);
                return;
            }
            if (!routed && !Guide.Planning && !_saidNoPath) { _saidNoPath = true; Speech.Say(Strings.NoPath, false); }
            if (routed) _saidNoPath = false;
            // Toward the next point on the walkable route: pan left or right, higher pitch when up-screen.
            Vector2 screen;
            Relative(player.position, aim, out screen);
            var dir = screen.normalized;
            Tones.Beacon(Mathf.Clamp(dir.x, -1f, 1f), Mathf.Lerp(0.75f, 1.35f, (dir.y + 1f) / 2f), !routed && !Guide.Planning);
            _nextBeep = Time.unscaledTime + Mathf.Clamp(left / 12f, 0.25f, 1.2f);
        }

        // ---- helpers --------------------------------------------------------------------

        /// <summary>The scanner keys: on a field or the world map, not in battle (they read the map behind it).</summary>
        private static bool CanScan()
        {
            var gs = GameManager.NowGameState;
            return InField() && (gs == GAME_STATE.FIELD || gs == GAME_STATE.WORLD);
        }

        private static bool InField()
        {
            // Field maps are named like "ma_0001_01"; Boot, Logo, Title, Empty are not.
            return Application.loadedLevelName.Contains("_");
        }

        private static Transform Player()
        {
            var m = FieldPartyManager.Member;
            return m != null && m.Count > 0 && m[0] != null ? m[0].transform : null;
        }

        private static string Describe(string name, Transform t)
        {
            var player = Player();
            if (player == null) return name;
            Vector2 screen;
            var dist = Relative(player.position, t.position, out screen);
            return name + ", " + Strings.Direction(Octant(screen)) + ", " + Strings.Distance(Mathf.RoundToInt(dist));
        }

        /// <summary>Ground distance, and the offset in screen terms (x = right, y = up/away).</summary>
        private static float Relative(Vector3 from, Vector3 to, out Vector2 screen)
        {
            var d = to - from;
            d.y = 0f;
            // Same basis the game moves the player in (BaseObject.CreateMoveVec).
            var right = MainCameraControl.cameraTransform.right; right.y = 0f; right.Normalize();
            var fwd = Vector3.Cross(right, Vector3.up).normalized;
            screen = new Vector2(Vector3.Dot(d, right), Vector3.Dot(d, fwd));
            return d.magnitude;
        }

        /// <summary>0 = up, 1 = up right ... 7 = up left.</summary>
        private static int Octant(Vector2 v)
        {
            var angle = Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg; // 0 = up, 90 = right
            if (angle < 0) angle += 360f;
            return Mathf.RoundToInt(angle / 45f) % 8;
        }

        private static bool _noFilter;

        /// <summary>A scanner entry for the walk tester.</summary>
        internal sealed class TestTarget
        {
            public string Kind, Name;
            public Transform Transform;
            public float Arrive;
            public Nav.Reach Reach;
        }

        /// <summary>Everything the scanner lists here, reachable or not, monsters left out (the walk tester).</summary>
        internal static List<TestTarget> TestTargets()
        {
            var keep = _category;
            _category = 0;
            _noFilter = true;
            List<Target> list;
            try { list = Scan(); }
            finally { _category = keep; _noFilter = false; }
            var player = Player();
            var result = new List<TestTarget>();
            foreach (var t in list)
            {
                if (t.Kind == Kind.Enemy) continue;
                result.Add(new TestTarget
                {
                    Kind = t.Kind.ToString(), Name = t.Name, Transform = t.Transform, Arrive = ArriveRadius(t.Kind),
                    Reach = player == null ? Nav.Reach.Unknown : Nav.CanReach(player.position, t.Transform.position, ReachSlack(t.Kind), t.Kind == Kind.Exit)
                });
            }
            return result;
        }

        private static List<Target> Scan()
        {
            var list = new List<Target>();
            var player = Player();
            if (player == null) return list;
            var want = _category == 0 ? (Kind?)null : (Kind)(_category - 1);

            if (want == null || want == Kind.Person)
                foreach (var n in Object.FindObjectsOfType<NPCControl>())
                {
                    var nm = n.npcChara == null ? "" : TextClean.Clean(n.npcChara.name);
                    // Signboards are "NPCs" running the CommonSign script.
                    var sign = n.param != null && n.param.script == "CommonSign";
                    if (sign) nm = nm.Length == 0 ? Strings.Sign : Strings.SignNamed(nm);
                    if (nm.Length == 0) nm = Strings.Person;
                    var shop = MapData.ShopName(n.param.script);
                    Add(list, Kind.Person, n.transform, shop.Length > 0 ? Strings.WithShop(nm, shop) : nm, player);
                }
            if (want == null || want == Kind.Chest)
                foreach (var c in Object.FindObjectsOfType<ItemBox>())
                    Add(list, Kind.Chest, c.transform, ChestName(c), player);
            if (want == null || want == Kind.Exit)
                foreach (var e in ExitLabels())
                    Add(list, Kind.Exit, e.Key.transform, e.Value, player);
            if (want == null || want == Kind.SavePoint)
                foreach (var s in Object.FindObjectsOfType<SavePoint>())
                    Add(list, Kind.SavePoint, s.transform, Strings.SavePointName, player);
            if (want == null || want == Kind.Sparkle)
                foreach (var p in Object.FindObjectsOfType<ShiningPoint>())
                    if (Reflect.Get<bool>(p, "isPopItem") && !Reflect.Get<bool>(p, "isItemGet"))
                        Add(list, Kind.Sparkle, p.transform, Strings.Sparkle, player);

            // Switches and levers (GimmickSwitch): they lower bridges and open ways (Serendale's east side).
            // Doors (DoorControl) and the airship go with them.
            if (want == null || want == Kind.Switch)
            {
                foreach (var g in Object.FindObjectsOfType<GimmickSwitch>())
                    if (g.gameObject.activeInHierarchy) Add(list, Kind.Switch, g.transform, SwitchName(g), player);
                foreach (var d in Object.FindObjectsOfType<DoorControl>())
                    if (d.gameObject.activeInHierarchy) Add(list, Kind.Switch, d.transform, DoorName(d), player);
                foreach (var a in Object.FindObjectsOfType<AirShipControl>())
                    if (a.gameObject.activeInHierarchy) Add(list, Kind.Switch, a.transform, Strings.Airship, player);
            }
            // Monsters roaming the map (touching one starts a battle).
            if (want == null || want == Kind.Enemy)
                foreach (var e in Object.FindObjectsOfType<EnemyControl>())
                    if (e.gameObject.activeInHierarchy)
                    {
                        Add(list, Kind.Enemy, e.transform, EnemyName(e), player);
                    }

            // Drop what can't be walked to (one flood fill over the same grid the routes use). Generous
            // reach: shopkeepers talk across counters, exits sit past the walkable edge. Anything beyond the
            // area the fill covered stays listed.
            _hidden = 0;
            if (Settings.HideUnreachable && !_noFilter)
            {
                var kept = list.FindAll(t =>
                    Nav.CanReach(player.position, t.Transform.position, ReachSlack(t.Kind), t.Kind == Kind.Exit) != Nav.Reach.No);
                // All of them unreachable is more likely the probes being wrong (Twallusk Mountain hid every exit
                // and left the player stuck): keep the full list rather than say there's nothing.
                if (kept.Count > 0) { _hidden = list.Count - kept.Count; list = kept; }
            }

            list.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            return list;
        }

        /// <summary>
        /// A roaming monster: its kind (EnemyCharacter.name from enemyParam.id), with a warning when it or anyone in
        /// its group is spritnite-eaten. Those are the fourth of each family (id 10x0003, e.g. Jewelly 1060003;
        /// BraveStoryMonster entries 86-100, "eaten away at by spritnite"), far stronger than the rest.
        /// </summary>
        private static string EnemyName(EnemyControl e)
        {
            var id = EnemyId(e);
            EnemyCharacter data;
            var name = id > 0 && ParameterManager.GetEnemyCharacter(id, out data) && data != null ? TextClean.Clean(data.name) : "";
            if (name.Length == 0) name = Narration.Name(e);
            if (name.Length == 0) name = Strings.Monster;
            var eaten = IsSpritniteEaten(id);
            if (!eaten && e.group != null && e.group.partyMembers != null)
                foreach (var m in e.group.partyMembers)
                    if (m != null && IsSpritniteEaten(EnemyId(m))) { eaten = true; break; }
            return eaten && Settings.DangerWarnings ? Strings.SpritniteEaten(name) : name;
        }

        private static int EnemyId(EnemyControl e)
        {
            int id;
            return e != null && e.enemyParam != null && int.TryParse((e.enemyParam.id ?? "").Trim('\0', ' '), out id) ? id : 0;
        }

        private static bool IsSpritniteEaten(int id)
        {
            return id >= 1000000 && id < 1150000 && id % 10000 == 3;
        }

        /// <summary>"Switch", with whether it's been used or can't be used yet (GimmickSwitch isOn / isPower).</summary>
        /// <summary>Chests with trigger WITH_KEY need the key item in gimmickParam.argument1 (ItemBox.GetItemWithKey;
        /// the key is not used up). The only key in the game opens all of them.</summary>
        private static string ChestName(ItemBox c)
        {
            if (Reflect.Get<bool>(c, "isOn")) return Strings.OpenedChest;
            var gp = c.gimmickParam;
            if (gp == null || gp.trigger != GIMMICK_TRIGGER.WITH_KEY) return Strings.Chest;
            var keyId = Common.IntTryParse(gp.argument1);
            ItemData key;
            var keyName = ParameterManager.GetItemData(keyId, out key) && key != null ? TextClean.Clean(key.param.name) : "";
            return Strings.LockedChest(keyName, ItemManager.GetHaveItemNum(keyId) > 0);
        }

        private static string SwitchName(GimmickSwitch g)
        {
            var power = Reflect.Get<bool>(g, "isPower");
            // GimmickSwitch.switchType, from the model name (mg_swtc_01 lever, _02 ancient switch, _03 teleporter).
            var type = Reflect.Int(g, "switchType");
            if (type == 3)
            {
                var jump = TeleportJump(g);
                string name;
                Vector3 dest;
                if (jump == null) name = Strings.Teleporter;
                else if (TeleportDest(jump, out dest))
                {
                    Vector2 screen;
                    var dist = Relative(g.transform.position, dest, out screen);
                    name = Strings.TeleporterHere(Strings.Direction(Octant(screen)), Mathf.RoundToInt(dist));
                }
                else name = Strings.TeleporterTo(PartName(jump.mapJumpParam.jumpMapName));
                return power ? name : name + ", " + Strings.NotWorkingYet;
            }
            if (!power) return Strings.SwitchInactive;
            if (type == 2) return Reflect.Get<bool>(g, "isOn") ? Strings.AncientSwitchUsed : Strings.AncientSwitch;
            return Reflect.Get<bool>(g, "isOn") ? Strings.SwitchUsed : Strings.SwitchName;
        }

        /// <summary>The map jump a teleporter switch sets off (GimmickSwitch.actionObj, tagged MapJump), or null.</summary>
        private static MapJump TeleportJump(GimmickSwitch g)
        {
            if (Reflect.Int(g, "switchType") != 3) return null;
            var prop = typeof(GimmickSwitch).GetProperty("actionObj", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var go = prop == null ? null : prop.GetValue(g, null) as GameObject;
            return go == null ? null : go.GetComponentInChildren<MapJump>();
        }

        /// <summary>Where a jump within this same map lands (its arrival point), for teleporters.</summary>
        private static bool TeleportDest(MapJump j, out Vector3 dest)
        {
            dest = Vector3.zero;
            var floor = SceneManager.CurrentFloorInfo;
            if (j == null || floor == null || !string.Equals(j.mapJumpParam.jumpMapName, floor.id, System.StringComparison.OrdinalIgnoreCase)) return false;
            foreach (var a in MapData.Jumps(floor.id, true))
                if (a.Id == j.mapJumpParam.jumpToTransform) { dest = a.Pos; return true; }
            return false;
        }

        /// <summary>
        /// A teleporter you can walk to whose landing spot is much nearer the target than you are: Archimell
        /// Ruins' far exit is only reached by teleporting. Null if none.
        /// </summary>
        public static GimmickSwitch TeleporterToward(Vector3 target)
        {
            var player = Player();
            if (player == null) return null;
            var here = target - player.position; here.y = 0f;
            GimmickSwitch best = null;
            var bestD = here.magnitude - 5f;
            foreach (var g in Object.FindObjectsOfType<GimmickSwitch>())
            {
                if (!g.gameObject.activeInHierarchy || !Reflect.Get<bool>(g, "isPower")) continue;
                Vector3 dest;
                if (!TeleportDest(TeleportJump(g), out dest)) continue;
                if (Nav.CanReach(player.position, g.transform.position, 1.5f) == Nav.Reach.No) continue;
                var d = target - dest; d.y = 0f;
                if (d.magnitude < bestD) { bestD = d.magnitude; best = g; }
            }
            if (best != null) NavLog.Line("teleporter toward " + NavLog.P(target) + ": " + best.name + " " + NavLog.P(best.transform.position));
            return best;
        }

        /// <summary>A map's name, with its area number when this map has several areas of that name (Archimell Ruins).</summary>
        private static string PartName(string floorId)
        {
            var name = MapData.FloorName(floorId);
            var floor = SceneManager.CurrentFloorInfo;
            var here = floor == null ? "" : TextClean.Clean(floor.mapName);
            int part;
            if (name.Length > 0 && name == here && floorId != null && floorId.Length >= 2 && int.TryParse(floorId.Substring(floorId.Length - 2), out part))
                return Strings.AreaOf(name, part);
            return name;
        }

        private static bool _gated;
        private static float _gatedAt = -99f;

        /// <summary>
        /// Whether this floor has something a switch, a key or story progress opens: a bridge (BridgeControl), a
        /// removable wall (AuroraControl), a solid invisible wall (InvisibleCollision), a locked or switch-worked door,
        /// or an unpowered switch. Then a failed walk says so (the walk tester's misses on such floors were all these).
        /// </summary>
        public static bool FlagGated()
        {
            if (Time.unscaledTime - _gatedAt < 2f) return _gated;
            _gatedAt = Time.unscaledTime;
            _gated = false;
            try
            {
                foreach (var b in Object.FindObjectsOfType<BridgeControl>()) if (b.gameObject.activeInHierarchy) return _gated = true;
                foreach (var a in Object.FindObjectsOfType<AuroraControl>()) if (a.gameObject.activeInHierarchy) return _gated = true;
                foreach (var w in Object.FindObjectsOfType<InvisibleCollision>())
                {
                    if (!w.gameObject.activeInHierarchy) continue;
                    foreach (var c in w.GetComponentsInChildren<Collider>()) if (c.enabled && !c.isTrigger) return _gated = true;
                }
                foreach (var d in Object.FindObjectsOfType<DoorControl>())
                {
                    if (!d.gameObject.activeInHierarchy || Reflect.Get<bool>(d, "isOn")) continue;
                    var t = d.gimmickParam.trigger;
                    if (t == GIMMICK_TRIGGER.WITH_KEY || t == GIMMICK_TRIGGER.SWITCH) return _gated = true;
                }
                foreach (var g in Object.FindObjectsOfType<GimmickSwitch>())
                    if (g.gameObject.activeInHierarchy && !Reflect.Get<bool>(g, "isPower")) return _gated = true;
            }
            catch (System.Exception ex) { Log.Once("Field.FlagGated", ex); }
            return _gated;
        }

        /// <summary>A door and how it opens: open, locked (with or without the key), or worked by a switch.</summary>
        private static string DoorName(DoorControl d)
        {
            if (Reflect.Get<bool>(d, "isOn")) return Strings.DoorOpen;
            switch (d.gimmickParam.trigger)
            {
                case GIMMICK_TRIGGER.WITH_KEY:
                    var key = Reflect.Int(d, "keyItemId");
                    return key > 0 && ItemManager.GetHaveItemNum(key) > 0 ? Strings.DoorLockedHaveKey : Strings.DoorLocked;
                case GIMMICK_TRIGGER.SWITCH: return Strings.DoorSwitch;
                default: return Strings.Door;
            }
        }

        // Bridges and ancient walkways (BridgeControl, e.g. Archimell Ruins' mg_arct_03) by instance: their last state.
        private static readonly Dictionary<int, bool> _bridges = new Dictionary<int, bool>();
        private static string _bridgeScene;

        /// <summary>A switch moved a bridge somewhere: say which way it is (the game only shows it).</summary>
        private static void AnnounceBridges(bool speak)
        {
            if (_bridgeScene != Application.loadedLevelName) { _bridges.Clear(); _bridgeScene = Application.loadedLevelName; speak = false; }
            foreach (var b in Object.FindObjectsOfType<BridgeControl>())
            {
                var on = Reflect.Get<bool>(b, "isOn");
                bool was;
                var known = _bridges.TryGetValue(b.GetInstanceID(), out was);
                _bridges[b.GetInstanceID()] = on;
                if (speak && known && was != on && Settings.BridgeAnnouncements) Speech.Say(Describe(Strings.BridgeMoved, b.transform), false);
            }
        }

        private static float _logCollidersAt = -1f;

        // Gimmicks (bridges, doors) change the walkable ground when they move: forget the probed grid then.
        private static int _gimmickSig;
        private static float _nextGimmickCheck;

        private static void GimmickTick()
        {
            if (Time.unscaledTime < _nextGimmickCheck) return;
            _nextGimmickCheck = Time.unscaledTime + 1f;
            var sig = 17;
            foreach (var g in Object.FindObjectsOfType<BaseGimmickObject>())
                sig = sig * 31 + (Reflect.Get<bool>(g, "isOn") ? 1 : 0) + (g.isGimmickPlaying ? 2 : 0) + (g.gameObject.activeInHierarchy ? 4 : 0);
            if (_logCollidersAt > 0f && Time.unscaledTime >= _logCollidersAt) { _logCollidersAt = -1f; Nav.LogExtraColliders(); }
            if (sig == _gimmickSig) return;
            AnnounceBridges(_gimmickSig != 0);
            if (_gimmickSig != 0)
            {
                NavLog.Line("gimmick changed: forgetting the walking grid");
                Nav.ForgetGeometry();
                WalkMap.RequestRebuild();
                _logCollidersAt = Time.unscaledTime + 3f; // and list what moved once it settles
            }
            _gimmickSig = sig;
        }

        /// <summary>
        /// Exits named by where they lead. Houses share their village's name, so when a name repeats
        /// (or is the place you're already in) the label adds who is there and any save point,
        /// read from the destination's placement data.
        /// </summary>
        private static List<KeyValuePair<MapJump, string>> ExitLabels()
        {
            var jumps = new List<MapJump>();
            foreach (var j in Object.FindObjectsOfType<MapJump>())
                if (j.gameObject.activeInHierarchy) jumps.Add(j);
            var here = SceneManager.CurrentFloorInfo == null ? "" : TextClean.Clean(SceneManager.CurrentFloorInfo.mapName);
            var names = new Dictionary<string, int>();
            foreach (var j in jumps)
            {
                var n = PartName(j.mapJumpParam.jumpMapName);
                int c; names.TryGetValue(n, out c); names[n] = c + 1;
            }
            var result = new List<KeyValuePair<MapJump, string>>();
            foreach (var j in jumps)
            {
                var id = j.mapJumpParam.jumpMapName;
                // A jump to this very map is a teleporter's landing pad (set off by its switch).
                var self = SceneManager.CurrentFloorInfo;
                if (self != null && string.Equals(id, self.id, System.StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(new KeyValuePair<MapJump, string>(j, Strings.TeleportPad));
                    continue;
                }
                var name = PartName(id);
                var label = Strings.Exit(name);
                if (name.Length > 0 && (Count(names, name) > 1 || name == here))
                {
                    var info = MapData.Contents(id);
                    label = Strings.ExitDetail(label, info.Shops, info.People, info.SavePoint);
                }
                result.Add(new KeyValuePair<MapJump, string>(j, label));
            }
            return result;
        }

        private static int Count(Dictionary<string, int> names, string name)
        {
            int c; names.TryGetValue(name, out c); return c;
        }

        /// <summary>
        /// The key a custom name is stored under: map, kind, object name, and for things that don't walk
        /// around a rounded position too (several chests can share a name).
        /// </summary>
        private static string NameKey(Transform t, Kind kind)
        {
            var floor = SceneManager.CurrentFloorInfo;
            var key = (floor == null ? Application.loadedLevelName : floor.id) + "|" + kind + "|" + t.name;
            if (kind != Kind.Person && kind != Kind.Enemy)
                key += "|" + Mathf.RoundToInt(t.position.x) + "," + Mathf.RoundToInt(t.position.z);
            return key;
        }

        /// <summary>Control F2: type your own name for the selected object (empty = back to the original).</summary>
        public static void RenameSelected()
        {
            if (!InField()) return;
            if (_selected == null || !_selected.gameObject.activeInHierarchy) { Speech.Say(Strings.NothingSelected); return; }
            AutoWalk.Stop(null);
            var key = NameKey(_selected, _selectedKind);
            var target = _selected;
            TextEntry.Begin(Strings.RenamePrompt(_selectedName), "", text =>
            {
                Names.Set(key, text);
                if (_selected == target && text.Length > 0) _selectedName = text;
                Speech.Say(text.Length > 0 ? Strings.Renamed(text) : Strings.RenameCleared);
            });
        }

        /// <summary>The objective finder selected something in this area: speak it and make it the scanner's selection.</summary>
        public static void SetObjective(Transform target, string name, bool walkInto)
        {
            Select(target, name, walkInto ? (name == Strings.ObjectiveSpot ? Kind.Spot : Kind.Enemy) : Kind.Person);
            Speech.Say(Describe(_selectedName, target));
        }

        /// <summary>The way on is a switch (a bridge or door it works): select it and say why.</summary>
        public static void SelectSwitch(GimmickSwitch g, string line)
        {
            Select(g.transform, SwitchName(g), Kind.Switch);
            Speech.Say(line + ". " + Describe(_selectedName, g.transform));
        }

        // Which entrance of a split map leads to the objective's part (set by Objective, used when on the
        // neighbouring map to pick that entrance over the others to the same map).
        private static string _preferFloor, _preferPoint;

        public static void PreferEntrance(string floorId, string arrivalPoint) { _preferFloor = floorId; _preferPoint = arrivalPoint; }

        /// <summary>The objective is on another map: select the first exit of the route there.</summary>
        public static void SelectRoute(List<string> path, string line)
        {
            var next = path[1];
            var player = Player();
            MapJump best = null;
            var bestD = float.MaxValue;
            var prefer = string.Equals(next, _preferFloor, System.StringComparison.OrdinalIgnoreCase) ? _preferPoint : null;
            foreach (var j in Object.FindObjectsOfType<MapJump>())
            {
                if (!j.gameObject.activeInHierarchy || !string.Equals(j.mapJumpParam.jumpMapName, next, System.StringComparison.OrdinalIgnoreCase)) continue;
                var d = player == null ? 0f : (j.transform.position - player.position).sqrMagnitude;
                if (prefer != null && j.mapJumpParam.jumpToTransform == prefer) d -= 1e8f; // the entrance to the right part
                if (player != null && Nav.CanReach(player.position, j.transform.position, 3f, true) == Nav.Reach.No) d += 1e7f; // can't walk to it
                if (d < bestD) { bestD = d; best = j; }
            }
            if (path.Count > 2)
            {
                var route = new List<string>();
                for (var i = 1; i < path.Count; i++) route.Add(MapData.FloorName(path[i]));
                line += ", " + Strings.Through(route);
            }
            if (best != null && player != null && Settings.ObjectiveHints && Nav.CanReach(player.position, best.transform.position, 3f, true) == Nav.Reach.No)
            {
                var tele = TeleporterToward(best.transform.position);
                if (tele != null)
                {
                    _category = 6; // switches
                    Select(tele.transform, SwitchName(tele), Kind.Switch);
                    Speech.Say(line + ". " + Strings.ViaTeleporter + " " + Describe(_selectedName, tele.transform));
                    return;
                }
            }
            if (best != null)
            {
                _category = 3; // exits
                Select(best.transform, Strings.Exit(PartName(next)), Kind.Exit);
                line += ". " + Strings.NextStep + " " + Describe(_selectedName, best.transform);
            }
            Speech.Say(line);
        }

        /// <summary>L: the closest save point, here or through the exits, and select the way there.</summary>
        public static void FindSavePoint()
        {
            if (!InField()) return;
            var floor = SceneManager.CurrentFloorInfo;
            if (floor == null) return;
            var path = MapData.PathToSavePoint(floor.id);
            if (path == null) { Speech.Say(Strings.NoSavePointFound); return; }
            var worldSave = MapData.IsWorldMap(path[path.Count - 1]) && !MapData.Contents(path[path.Count - 1]).SavePoint;
            if (path.Count == 1 && worldSave)
            {
                // The world map has no save point objects: you save from the menu (not on the airship).
                Speech.Say(FieldPartyManager.isAirShip ? Strings.NoSaveOnAirship : Strings.SaveFromMenuHere);
                return;
            }
            if (path.Count == 1)
            {
                _category = 4; // save points
                _selected = null;
                Speech.Say(Strings.SavePointHere);
                Cycle(1);
                return;
            }
            // Select the exit that starts the route, so Home and Control Home work on it.
            var next = path[1];
            var player = Player();
            MapJump best = null;
            var bestD = float.MaxValue;
            foreach (var j in Object.FindObjectsOfType<MapJump>())
            {
                if (!j.gameObject.activeInHierarchy || !string.Equals(j.mapJumpParam.jumpMapName, next, System.StringComparison.OrdinalIgnoreCase)) continue;
                var d = player == null ? 0f : (j.transform.position - player.position).sqrMagnitude;
                if (d < bestD) { bestD = d; best = j; }
            }
            var route = new List<string>();
            for (var i = 1; i < path.Count; i++) route.Add(MapData.FloorName(path[i]));
            var line = worldSave ? Strings.SaveOnWorldMap(route) : Strings.SavePointRoute(MapData.FloorName(path[path.Count - 1]), route);
            if (best != null)
            {
                _category = 3; // exits
                Select(best.transform, Strings.Exit(MapData.FloorName(next)), Kind.Exit);
                line += " " + Describe(_selectedName, best.transform);
            }
            Speech.Say(line);
        }

        private static void Add(List<Target> list, Kind kind, Transform t, string name, Transform player)
        {
            if (t == null || !t.gameObject.activeInHierarchy) return;
            var custom = Names.Get(NameKey(t, kind));
            if (custom != null) name = custom;
            var d = t.position - player.position;
            d.y = 0f;
            // The game parks characters it doesn't need yet far outside the map (seen: 14 km).
            if (d.magnitude > MaxRange) return;
            list.Add(new Target { Kind = kind, Transform = t, Name = name, Distance = d.magnitude });
        }
    }
}
