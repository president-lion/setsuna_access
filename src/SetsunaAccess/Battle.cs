using System.Collections;
using System.Collections.Generic;
using System.Text;
using Setsuna;
using UnityEngine;
using UnityEngine.UI;

namespace SetsunaAccess
{
    /// <summary>
    /// ATB battles (UiBattleWindow). Whose turn it is with HP/MP, the command cursor, targets
    /// with HP and status, the skill/item grid with cost and description, damage pop-ups,
    /// skill names, Momentum and Singing Stone (Setsuna system) cues.
    /// BattleCharaList index == player index == UI status index, as the game itself uses it.
    /// </summary>
    internal static class Battle
    {
        private static int _announcedPlayer = -1;
        private static readonly Dictionary<int, int> _stock = new Dictionary<int, int>();
        private static readonly List<string> _hud = new List<string>();
        private static bool _pendingStart;
        private static string _enemySkill;  // named enemy attack, put before its damage report
        private static float _enemySkillAt;
        // A new turn's announcement waits a moment: the game moves the cursor itself in the next frames (remembered
        // command, combo partner), and each move interrupted the name and HP before they were heard.
        private static int _turnPending = -1;
        private static float _turnAt;
        private static UiBattleWindow _turnWin;
        private static readonly Dictionary<BattleCharacter, ELEMENT> _element = new Dictionary<BattleCharacter, ELEMENT>();

        // ---- lifecycle ------------------------------------------------------------------

        public static void OnInit(bool isFirst)
        {
            _announcedPlayer = -1;
            _stock.Clear();
            _hud.Clear();
            _element.Clear();
            _enemySkill = null;
            _turnPending = -1;
            if (!isFirst) _pendingStart = true;
        }

        public static void LateTick()
        {
            if (_pendingStart && BattleManager.NowBattleState == BATTLE_STATE.ACTIVE_TIME)
            {
                _pendingStart = false;
                var names = new List<string>();
                foreach (var c in BattleManager.BattleCharaList)
                    if (c != null && c.IsLiveEnemy) names.Add(Name(c));
                Speech.Say(Strings.BattleStart(string.Join(", ", names.ToArray())), false);
            }
            if (_turnPending >= 0 && Time.unscaledTime - _turnAt >= 0.15f)
            {
                var player = _turnPending;
                _turnPending = -1;
                var line = CommandLine(_turnWin, player);
                var c = Chara(player);
                if (line != null && c != null) Speech.Say(Name(c) + ", " + Vitals(c) + ". " + line);
            }
            if (_enemySkill != null && Time.unscaledTime - _enemySkillAt > 3f) _enemySkill = null; // its hit never popped up
            if (_hud.Count > 0)
            {
                var report = string.Join(", ", _hud.ToArray());
                if (_enemySkill != null) report = _enemySkill + ": " + report;
                // Always: a multi-hit tech pops the same "Muffy 12 damage" per hit, and the repeat filter ate them.
                Speech.SayAlways(report, false);
                _hud.Clear();
                _enemySkill = null;
            }
        }

        // ---- commands -------------------------------------------------------------------

        public static void OnCommandCursor(UiBattleWindow win)
        {
            var player = Reflect.Int(win, "nowPlayerIndex");
            if (player != _announcedPlayer || _turnPending == player)
            {
                // New turn: say who, then wherever the cursor has settled (LateTick).
                if (CommandLine(win, player) == null) return;
                _announcedPlayer = player;
                _turnPending = player;
                _turnAt = Time.unscaledTime;
                _turnWin = win;
                return;
            }
            var line = CommandLine(win, player);
            if (line != null) Speech.Say(line);
        }

        /// <summary>"Attack, 1 of 3" for the open command menu, or null when that player's menu isn't open.</summary>
        private static string CommandLine(UiBattleWindow win, int player)
        {
            if (win == null || Reflect.Int(win, "nowPlayerIndex") != player) return null;
            var command = Reflect.Int(win, "nowCommandIndex");
            var panel = Reflect.Get<UiBattlePlayerCommand>(win, "uiBattlePlayerCommand");
            if (panel == null || player < 0 || !panel.IsActive(player)) return null;

            var labels = new List<string>();
            var list = Reflect.Get<IList>(panel, "battleCommandList");
            if (list != null)
                foreach (var cmd in list)
                    if (Reflect.Get<bool>(cmd, "enable")) labels.Add(Ui.Read(Reflect.Get<Text>(cmd, "text")));
            var label = command >= 0 && command < labels.Count ? labels[command] : "";
            return Strings.Item(label, command, labels.Count);
        }

        public static void OnSetActiveCommand(UiBattleWindow win, int playerIndex, bool active)
        {
            if (!active)
            {
                if (playerIndex == _announcedPlayer) _announcedPlayer = -1;
                return;
            }
            // Someone else became ready while another character's menu is open.
            var now = Reflect.Int(win, "nowPlayerIndex");
            if (now >= 0 && now != playerIndex)
            {
                var c = Chara(playerIndex);
                if (c != null && Settings.ReadyAnnouncements) Speech.Say(Strings.Ready(Name(c)), false);
            }
        }

        // ---- targets --------------------------------------------------------------------

        public static void OnTargets(List<int> targets)
        {
            if (targets == null || targets.Count == 0) return;
            if (targets.Count == 1)
            {
                var c = Chara(targets[0]);
                if (c == null) return;
                var line = Name(c) + ", " + Vitals(c);
                var st = Statuses(c);
                if (st.Length > 0) line += ", " + st;
                Speech.Say(line);
                return;
            }
            var names = new List<string>();
            foreach (var i in targets)
            {
                var c = Chara(i);
                if (c != null) names.Add(Name(c) + ", " + Vitals(c));
            }
            Speech.Say(string.Join("; ", names.ToArray()));
        }

        // ---- skill / item grid ----------------------------------------------------------

        public static void OnScrollCursor(UiBattleScrollList list, int x, int y)
        {
            if (Reflect.Int(list, "nowScrollX") != x || Reflect.Int(list, "nowScrollY") != y) return;
            var rows = Reflect.Get<IList>(list, "activeItemList");
            if (rows == null || y >= rows.Count) return;

            int index = 0, count = 0;
            UiBattleScrollItem item = null;
            for (var r = 0; r < rows.Count; r++)
            {
                var row = rows[r] as IList;
                if (row == null) continue;
                if (r < y) index += row.Count;
                if (r == y && x < row.Count) { index += x; item = row[x] as UiBattleScrollItem; }
                count += row.Count;
            }
            if (item == null) return;

            var label = Ui.ReadAll(item.transform);
            // The first cursor call comes before the list is switched on: its texts are there but inactive.
            if (label.Length == 0) label = Ui.ReadAll(item.transform, true);
            var skill = default(SkillData);
            var isSkill = Reflect.Int(list, "listType") == (int)UiBattleScrollList.LIST_TYPE.SKILL && item.GetSkillData(out skill);
            // The row shows the spritnite's name, which some combos don't have: use the skill's own name.
            if (isSkill && label.Length == 0) label = TextClean.Clean(skill.name);
            var line = Strings.Item(label, index, count);
            // Greyed rows (not enough MP, a combo partner not ready): UiBattleScrollItem.Update's test.
            var user = Reflect.Get<BattleCharacter>(item, "skillUser");
            if (isSkill && user != null
                && !BattleCommon.IsAvailableSkill(user, skill.id, enableLog: false, ignoreActive: false, ignoreRes: false, ignoreChronoAccel: false, 100, isLook: true))
                line += ", " + Strings.Unavailable;
            if (Reflect.Int(list, "listType") == (int)UiBattleScrollList.LIST_TYPE.SKILL)
            {
                var res = Reflect.Get<UiBattleNeedResources>(GuiManager.BattleWindow, "uiBattleNeedRes");
                var cost = res != null && res.gameObject.activeInHierarchy ? Ui.ReadAll(res.transform) : "";
                if (cost.Length > 0) line += ". " + Strings.Cost(cost);
            }
            var desc = TextClean.Clean(item.GetDescription());
            if (desc.Length > 0) line += ". " + desc;
            Speech.Say(line);
        }

        // ---- events ---------------------------------------------------------------------

        public static void OnHud(UiBattleWindow win, Transform target, string value, UiBattleWindow.HUD_TXT_TYPE type)
        {
            var c = target == null ? null : target.GetComponentInParent<BattleCharacter>();
            var name = c == null ? "" : Name(c);
            if (type == UiBattleWindow.HUD_TXT_TYPE.MISS && string.IsNullOrEmpty(value))
                value = Reflect.Get<string>(win, "missStr");
            var element = "";
            ELEMENT e;
            if (c != null && (type == UiBattleWindow.HUD_TXT_TYPE.DAMAGE_HP || type == UiBattleWindow.HUD_TXT_TYPE.CRITICAL
                              || type == UiBattleWindow.HUD_TXT_TYPE.DAMAGE_MP) && _element.TryGetValue(c, out e))
            {
                element = ElementName(e);
                _element.Remove(c);
            }
            if (Settings.BattleEvents) _hud.Add(Strings.Hud(type.ToString(), name, TextClean.Clean(value), element));
        }

        public static void OnSkillName(string text, bool isEnemy)
        {
            var name = TextClean.Clean(text);
            Dialogue.Suppress(text);
            _announcedPlayer = -1; // after any action, the next command menu says whose turn it is again
            if (!isEnemy) { _enemySkill = null; Speech.Say(name, false); return; }
            // Interrupts: queued, the next menu arrow cut it off before it was heard.
            if (Settings.EnemyAttacks) Speech.Say(Strings.EnemySkill(name), true);
            _enemySkill = name;
            _enemySkillAt = Time.unscaledTime;
        }

        /// <summary>BattleCharacter.Damage runs just before the number pops up: remember the hit's element.</summary>
        public static void OnDamage(BattleCharacter target, ELEMENT element)
        {
            if (target != null) _element[target] = element;
        }

        /// <summary>The game's own element words, as the tech descriptions write them ([Fire], [Light], [Time]).</summary>
        private static string ElementName(ELEMENT e)
        {
            var parts = new List<string>();
            if ((e & ELEMENT.FIRE) != 0) parts.Add(Strings.ElementFire);
            if ((e & ELEMENT.WATER) != 0) parts.Add(Strings.ElementWater);
            if ((e & ELEMENT.HOLY) != 0) parts.Add(Strings.ElementLight);
            if ((e & ELEMENT.DARK) != 0) parts.Add(Strings.ElementDark);
            if ((e & ELEMENT.CHRONO) != 0) parts.Add(Strings.ElementTime);
            return string.Join(" ", parts.ToArray());
        }

        /// <summary>Postfix of UiBattleWindow.ShowAutoSetsunaSystemMessage: read from the data (the UI shows it a
        /// moment later, after any message still on screen, so reading the UI repeated the previous one).</summary>
        public static void OnAutoSetsuna(AutoSetsunaSystemData data)
        {
            if (data == null) return;
            var line = TextClean.Clean(data.name);
            var desc = TextClean.Clean(data.description);
            if (desc.Length > 0) line = line.Length > 0 ? line + ". " + desc : desc;
            if (line.Length > 0) Speech.Say(line, false);
        }

        public static void OnSkillMessage(string text)
        {
            Dialogue.Suppress(text);
            Speech.Say(TextClean.Clean(text), false);
        }

        public static void OnSetsunaGauge(int playerIndex, int stock)
        {
            int old;
            var known = _stock.TryGetValue(playerIndex, out old);
            _stock[playerIndex] = stock;
            if (known && stock > old)
            {
                var c = Chara(playerIndex);
                if (c != null) Speech.Say(Strings.MomentumCharged(Name(c), stock), false);
            }
        }

        // ---- T: whose turn ---------------------------------------------------------------

        /// <summary>T in battle: whose command is being chosen, then who else is ready (or everyone's ATB fill).</summary>
        public static void SayTurn()
        {
            if (GameManager.NowGameState != GAME_STATE.BATTLE) return;
            var win = GuiManager.BattleWindow;
            var list = BattleManager.BattleCharaList;
            if (win == null || list == null) return;
            var now = Reflect.Int(win, "nowPlayerIndex");
            var parts = new List<string>();
            var ready = new List<string>();
            foreach (var c in list)
            {
                if (c == null || !c.IsPlayer || !c.IsLive) continue;
                if (c.battleCharaIndex != now && c.IsActivePlayer) ready.Add(Name(c));
            }
            var cur = now >= 0 ? Chara(now) : null;
            if (cur != null)
            {
                var line = Strings.Selecting(Name(cur)) + ", " + Vitals(cur);
                var stock = cur.atParam.setsunaGaugeStock;
                if (stock > 0) line += ", " + Strings.MomentumStock(stock);
                parts.Add(line);
                if (ready.Count > 0) parts.Add(Strings.AlsoReady(string.Join(", ", ready.ToArray())));
            }
            else
            {
                parts.Add(Strings.NobodyReady);
                foreach (var c in list)
                {
                    if (c == null || !c.IsPlayer) continue;
                    if (!c.IsLive) { parts.Add(Name(c) + " " + Strings.KnockedOut); continue; }
                    var speed = c.charaParam.ActiveSpeed;
                    var pct = speed > 0f ? Mathf.Clamp(Mathf.RoundToInt(c.atParam.countTime / speed * 100f), 0, 100) : 0;
                    parts.Add(Strings.AtbFill(Name(c), pct));
                }
            }
            Speech.Say(string.Join(". ", parts.ToArray()));
        }

        // ---- helpers --------------------------------------------------------------------

        private static BattleCharacter Chara(int index)
        {
            var list = BattleManager.BattleCharaList;
            return list != null && index >= 0 && index < list.Count ? list[index] : null;
        }

        /// <summary>The character's name; enemies that share a name get a number by their place in the battle
        /// list (Muffy 1, Muffy 2), which stays the same as others fall.</summary>
        private static string Name(BattleCharacter c)
        {
            var name = TextClean.Clean(c.charaParam.Name);
            if (!c.IsEnemy) return name;
            var list = BattleManager.BattleCharaList;
            if (list == null) return name;
            int number = 0, count = 0;
            foreach (var o in list)
            {
                if (o == null || !o.IsEnemy || TextClean.Clean(o.charaParam.Name) != name) continue;
                count++;
                if (ReferenceEquals(o, c)) number = count;
            }
            return count > 1 && number > 0 ? Strings.EnemyNumber(name, number) : name;
        }

        private static string Vitals(BattleCharacter c)
        {
            var p = c.charaParam;
            var s = Strings.Hp(p.Hp, p.MaxHp);
            if (c.IsPlayer) s += ", " + Strings.Mp(p.Mp, p.MaxMp);
            if (!c.IsLive) s += ", " + Strings.KnockedOut;
            return s;
        }

        private static string Statuses(BattleCharacter c)
        {
            var sb = new StringBuilder();
            var st = c.charaParam.charaStatus;
            if (st.buffList != null)
                foreach (var b in st.buffList) Add(sb, b.displayName);
            if (st.debuffList != null)
                foreach (var d in st.debuffList) Add(sb, d.displayName);
            return sb.ToString();
        }

        private static void Add(StringBuilder sb, string s)
        {
            s = TextClean.Clean(s);
            if (s.Length == 0) return;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(s);
        }
    }
}
