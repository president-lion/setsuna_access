using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SaveReader
{
    /// <summary>
    /// Builds the plain-text report: the same sections and wording as the mod's in-game dump (SaveDump.cs),
    /// plus a spritnite catalogue and slot plans for working out loadouts.
    /// </summary>
    public class Report
    {
        private readonly SaveFile s;
        private readonly GameData g;
        private readonly StringBuilder sb = new();

        /// <summary>Command skill lists per character index (CharacterParameter.commandSkillList after Load).</summary>
        private readonly List<(int skillId, short unique, bool coop)>[] techs = new List<(int, short, bool)>[7];

        public Report(SaveFile save, GameData data) { s = save; g = data; }

        private static string F(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);
        private static string V(float[] v) => "(" + F(v[0]) + ", " + F(v[1]) + ", " + F(v[2]) + ")";
        private void L(string line = "") => sb.AppendLine(line);

        private int CharId(int index) => s.Chars[index].baseStatus.id;

        /// <summary>CharacterParameter.Name: the player's name from the save, else the default.</summary>
        public string CharName(int charaId)
        {
            if (charaId >= 1 && charaId < 8 && !string.IsNullOrEmpty(s.CharacterName[charaId - 1])) return Text.Clean(s.CharacterName[charaId - 1]);
            return g.Players.TryGetValue(charaId, out var p) ? Text.Clean(p.DefaultName) : "character " + charaId;
        }

        private int IndexOfChara(int charaId)
        {
            for (int i = 0; i < 7; i++) if (CharId(i) == charaId) return i;
            return -1;
        }

        private Item ItemOfUnique(short unique)
        {
            var info = s.ByUnique(unique);
            if (info == null || info.itemId == 0) return null;
            return g.Items.TryGetValue(info.itemId, out var it) ? it : null;
        }

        private string ItemName(short unique)
        {
            if (unique <= 0) return "none";
            var info = s.ByUnique(unique);
            if (info == null || info.itemId == 0) return "item #" + unique;
            return g.ItemName(info.itemId);
        }

        private static string SlotName(SLOT_TYPE t) =>
            t == SLOT_TYPE.SLOT_TYPE_COMMAND ? "command" : t == SLOT_TYPE.SLOT_TYPE_PASSIVE ? "support" : t == SLOT_TYPE.SLOT_TYPE_MULTI ? "either" : t.ToString();

        /// <summary>CharacterParameter.UpdateCommandSkill, then Common.UpdateCoopSkill for party members.</summary>
        private void BuildTechs()
        {
            int[] attack = { 0, 30001, 31001, 32001, 33001, 34001, 35001, 36001 };
            for (int i = 0; i < 7; i++)
            {
                var st = s.Chars[i];
                int id = st.baseStatus.id;
                var list = new List<(int, short, bool)> { (id >= 1 && id <= 7 ? attack[id] : 37999, 0, false) };
                for (int k = 0; k < 12; k++)
                {
                    var u = st.materiaSlot[k].uniqueItemID;
                    var it = u > 0 ? ItemOfUnique(u) : null;
                    if (it != null && it.SlotType == SLOT_TYPE.SLOT_TYPE_COMMAND) list.Add((it.SkillId, u, false));
                }
                techs[i] = list;
            }
            bool IsParty(int id) => id != 0 && s.PartyMember.Contains(id);
            foreach (var pid in s.PartyMember)
            {
                if (pid <= 0) continue;
                int me = IndexOfChara(pid);
                if (me < 0) continue;
                var mine = techs[me];
                var own = mine.Where(t => !t.coop).ToList();
                foreach (var co in g.CoopSkills[pid < 8 ? pid : 0])
                {
                    var r = co.Raw;
                    int idx = -1;
                    if (co.UsedChara1 == pid) idx = own.FindIndex(t => t.skillId == r.needSkillId1);
                    else if (co.UsedChara2 == pid) idx = own.FindIndex(t => t.skillId == r.needSkillId2);
                    else if (co.UsedChara3 == pid) idx = own.FindIndex(t => t.skillId == r.needSkillId3);
                    if (idx < 0) continue;
                    bool ok = true;
                    foreach (var (other, need) in new[] { (co.UsedChara1, r.needSkillId1), (co.UsedChara2, r.needSkillId2), (co.UsedChara3, r.needSkillId3) })
                    {
                        if (other == 0 || other == pid) continue;
                        if (!IsParty(other)) { ok = false; break; }
                        int oi = IndexOfChara(other);
                        if (oi < 0 || techs[oi].FindIndex(t => t.skillId == need) < 0) { ok = false; break; }
                    }
                    if (ok) mine.Add((co.Id, 0, true));
                }
            }
        }

        public string Build(string savePath)
        {
            BuildTechs();
            L("I Am Setsuna - save file report");
            L("(Written offline by tools/savereader from " + savePath + "; nothing in the save was changed.)");
            L("Saved at: " + (s.HeaderTime == DateTime.MinValue ? "unknown" : s.HeaderTime.ToString("yyyy-MM-dd HH:mm")) +
              (s.HashOk ? " (checksum OK)" : " (CHECKSUM MISMATCH - the game would refuse this save)"));
            L();

            var secs = s.GamePlayTime;
            L("Play time: " + (secs / 3600) + ":" + (secs / 60 % 60).ToString("00") + ":" + (secs % 60).ToString("00"));
            L("Gold: " + s.Money);
            L("Story progress number: " + s.EventProgression);
            if (!string.IsNullOrEmpty(s.SaveFloor))
            {
                g.FloorNames.TryGetValue(s.SaveFloor, out var fname);
                L("Place stored in the save: " + (string.IsNullOrEmpty(fname) ? "unknown" : Text.Clean(fname)) + " (" + s.SaveFloor + "), position " + V(s.SavePosition));
            }
            if (!string.IsNullOrEmpty(s.AirShipName)) L("Airship name: " + s.AirShipName + ", airship position " + V(s.AirShipPosition));
            if (s.CookingItemId > 0)
                L("Meal in effect: " + g.ItemName(s.CookingItemId) + " (" + s.CookingContinuationCount + " battles left)");
            L();

            L("Active party: " + Members(s.FieldMember));
            L("All party members: " + Members(s.PartyMember));
            L();

            Characters();
            Spritnites();
            Inventory();
            Records();
            Flags();
            return sb.ToString();
        }

        private string Members(int[] ids)
        {
            var names = ids.Where(id => id > 0).Select(CharName).ToList();
            return names.Count > 0 ? string.Join(", ", names) : "none";
        }

        // ---------------------------------------------------------------- characters

        /// <summary>Who has the spritnite with this unique id in a slot, and which slot.</summary>
        private string EquippedBy(short unique)
        {
            for (int i = 0; i < 7; i++)
            {
                var slots = s.Chars[i].materiaSlot;
                for (int k = 0; k < 12; k++)
                    if (slots[k].slotType != SLOT_TYPE.SLOT_TYPE_NONE && slots[k].uniqueItemID == unique)
                        return CharName(CharId(i)) + ", slot " + (k + 1) + " (" + SlotName(slots[k].slotType) + ")";
            }
            return null;
        }

        private void Characters()
        {
            L("CHARACTERS");
            L("(Max HP and MP here are base values for the level, before weapon, talisman and spritnite bonuses, so current HP can be higher.)");
            for (int i = 0; i < 7; i++)
            {
                var st = s.Chars[i];
                var b = st.baseStatus;
                L();
                L(CharName(b.id) + " (character " + (i + 1) + ", " + st.memberState + ")");
                L("  Level " + b.lv + ", EXP " + st.exp + ", HP " + st.hp + " of " + b.maxHp + ", MP " + st.mp + " of " + b.maxMp);
                L("  Base stats: id " + b.id + ", needExp " + b.needExp + ", maxHp " + b.maxHp + ", lv " + b.lv + ", maxMp " + b.maxMp + ", power " + b.power + ", magic " + b.magic);
                L("  Weapon: " + ItemName(st.weaponUniqueItemId) + WeaponUpgrades(st.weaponUniqueItemId));
                L("  Talisman: " + ItemName(st.accessoryUniqueItemId));
                if (s.Debuff[i] != 0) L("  Status ailment bits (debuff mask): 0x" + s.Debuff[i].ToString("X"));

                var used = new List<string>();
                int cmd = 0, sup = 0, multi = 0, empty = 0;
                for (int k = 0; k < 12; k++)
                {
                    var sl = st.materiaSlot[k];
                    if (sl.slotType == SLOT_TYPE.SLOT_TYPE_NONE) continue;
                    if (sl.slotType == SLOT_TYPE.SLOT_TYPE_COMMAND) cmd++;
                    else if (sl.slotType == SLOT_TYPE.SLOT_TYPE_PASSIVE) sup++;
                    else if (sl.slotType == SLOT_TYPE.SLOT_TYPE_MULTI) multi++;
                    if (sl.uniqueItemID <= 0) empty++;
                    used.Add(SlotName(sl.slotType) + ": " + (sl.uniqueItemID > 0 ? ItemName(sl.uniqueItemID) : "empty") + (k >= 8 ? " (talisman slot)" : ""));
                }
                L("  Spritnite slots: " + (used.Count > 0 ? string.Join("; ", used) : "none"));
                L("  Slot types: " + (cmd + sup + multi) + " open (" + cmd + " command, " + sup + " support, " + multi + " either), " + empty + " empty");
                SlotPlan(b.id, b.lv);

                var t = techs[i].Select(x => g.SkillName(x.skillId) + (x.coop ? " (combo)" : "")).ToList();
                if (t.Count > 0) L("  Techs: " + string.Join(", ", t));
            }
            L();
        }

        /// <summary>PlayerCharacter.slotInfo as CharacterParameter.UpdateMateriaSlot uses it: when the next slots open or turn into "either".</summary>
        private void SlotPlan(int charaId, int lv)
        {
            if (!g.Players.TryGetValue(charaId, out var p)) return;
            var later = new List<string>();
            for (int k = 0; k < 8; k++)
            {
                var type = SlotName((SLOT_TYPE)p.Type[k]);
                if (p.OpenLv[k] > lv) later.Add("slot " + (k + 1) + " opens as " + type + " at level " + p.OpenLv[k]);
                if (p.EvoLv[k] > 0 && p.EvoLv[k] > lv) later.Add("slot " + (k + 1) + " becomes either at level " + p.EvoLv[k]);
            }
            if (later.Count > 0) L("  Coming slots: " + string.Join("; ", later));
        }

        private string WeaponUpgrades(short unique)
        {
            var info = s.ByUnique(unique);
            if (info == null || info.itemId == 0) return "";
            var f = Flux(info, ITEM_TYPE.WEAPON);
            return f.Length > 0 ? " (" + f + ")" : "";
        }

        // ---------------------------------------------------------------- spritnites

        private void Spritnites()
        {
            L("SPRITNITES (every one you own, with what it does and who has it)");
            L("Support spritnites go in a support or either slot of anyone. A command spritnite goes in a command or either slot of the one character it belongs to.");
            L("Flux on a command spritnite is a list of bonuses. Flux on a support spritnite copies other support spritnites: each copy adds a tenth of that one's effect.");
            var owned = s.Items.Where(it => it.itemId != 0 && it.haveNum > 0 && g.Items.TryGetValue(it.itemId, out var d) && d.Type == ITEM_TYPE.DUMMYSTONE)
                .GroupBy(it => it.itemId)
                .Select(grp => (item: g.Items[grp.Key], copies: grp.ToList()))
                .OrderBy(x => x.item.SlotType == SLOT_TYPE.SLOT_TYPE_COMMAND ? 0 : 1)
                .ThenBy(x => x.item.SlotType == SLOT_TYPE.SLOT_TYPE_COMMAND ? x.item.MateriaCharId : 0)
                .ThenBy(x => Text.Clean(x.item.Name), StringComparer.OrdinalIgnoreCase)
                .ToList();

            string section = null;
            foreach (var (item, copies) in owned)
            {
                string head = item.SlotType == SLOT_TYPE.SLOT_TYPE_COMMAND ? "Command spritnites for " + CharName(item.MateriaCharId)
                    : item.SlotType == SLOT_TYPE.SLOT_TYPE_PASSIVE ? "Support spritnites" : "Other spritnites";
                if (head != section) { L(); L(head + ":"); section = head; }

                int equipped = copies.Count(c => EquippedBy(c.uniqueId) != null);
                L();
                L("  " + Text.Clean(item.Name) + " - " + copies.Count + " owned, " + equipped + " equipped");
                var kind = item.SlotType == SLOT_TYPE.SLOT_TYPE_COMMAND ? "command (tech), only " + CharName(item.MateriaCharId) + " can equip it"
                    : item.SlotType == SLOT_TYPE.SLOT_TYPE_PASSIVE ? "support, anyone can equip it" : SlotName(item.SlotType);
                if (item.NeedLevel > 1) kind += ", needs level " + item.NeedLevel;
                L("    Kind: " + kind);
                L("    Does: " + Text.Clean(item.Desc));
                if (item.CanSublimation && item.FluxName != "No_Data" && Text.Clean(item.FluxName).Length > 0)
                {
                    var fd = Text.Clean(item.FluxDesc);
                    L("    Its Flux: " + Text.Clean(item.FluxName) + (fd.Length > 0 && fd != "No_Data" ? " - " + fd : ""));
                }
                int n = 1;
                foreach (var c in copies)
                {
                    var who = EquippedBy(c.uniqueId);
                    var flux = Flux(c, ITEM_TYPE.DUMMYSTONE);
                    var renamed = !string.IsNullOrEmpty(c.itemName) && Text.Clean(c.itemName) != Text.Clean(item.Name) ? " named \"" + Text.Clean(c.itemName) + "\"" : "";
                    L("    Copy " + n++ + renamed + ": " + (who != null ? "equipped by " + who : "not equipped") + (flux.Length > 0 ? "; " + flux : ""));
                }
            }
            L();
        }

        /// <summary>
        /// HaveItemInfo.values: on a weapon, upgrades (UpPhysicalAttack=0, UpPhysicalDefense=1, UpMagicAttack=2,
        /// UpMagicDefense=3); on a spritnite, the Flux (SublimationData) ids gained, one per slot of ten.
        /// </summary>
        private string Flux(HaveItemInfo it, ITEM_TYPE type)
        {
            if (type == ITEM_TYPE.WEAPON)
            {
                string[] names = { "attack", "defense", "magic attack", "magic defense" };
                var parts = new List<string>();
                for (int i = 0; i < it.values.Length; i++)
                    if (it.values[i] != 0) parts.Add((i < 4 ? names[i] : "value" + i) + " +" + it.values[i]);
                return parts.Count > 0 ? "upgrades " + string.Join(", ", parts) : "";
            }
            if (type == ITEM_TYPE.DUMMYSTONE)
            {
                var ids = it.values.Where(v => v > 0).ToList();
                if (ids.Count == 0) return "";
                // UiCampMateriaAbout.Setup_Sublimation: command spritnites hold SublimationData ids; support ones hold
                // the unique id of the support spritnite whose effect was copied (BattleManager.PassiveSublimate;
                // CalcParameter adds 0.1 x that spritnite's bonus).
                bool passive = g.Items.TryGetValue(it.itemId, out var me) && me.SlotType == SLOT_TYPE.SLOT_TYPE_PASSIVE;
                var parts = ids.Select(v =>
                {
                    if (passive)
                    {
                        var src = s.ByUnique((short)v);
                        return src != null && src.itemId != 0 ? g.ItemName(src.itemId) : "spritnite #" + v;
                    }
                    return g.Sublimations.TryGetValue(v, out var sub) ? Text.Clean(sub.Name) : "flux " + v;
                }).GroupBy(x => x).Select(grp => grp.Key + (grp.Count() > 1 ? " x" + grp.Count() : ""));
                return (passive ? "flux copies " : "flux ") + string.Join(", ", parts) + " (" + ids.Count + " of 10)";
            }
            var raw = new List<string>();
            for (int i = 0; i < it.values.Length; i++) if (it.values[i] != 0) raw.Add("value" + i + " " + it.values[i]);
            return raw.Count > 0 ? "flux " + string.Join(", ", raw) : "";
        }

        // ---------------------------------------------------------------- inventory

        private void Inventory()
        {
            L("INVENTORY");
            var byType = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var it in s.Items)
            {
                if (it.itemId <= 0 || it.haveNum == 0) continue;
                var known = g.Items.TryGetValue(it.itemId, out var data);
                var name = known ? Text.Clean(data.Name) : "item " + it.itemId;
                var type = known ? data.Type.ToString() : "UNKNOWN";
                var line = name + " x" + it.haveNum;
                var flux = Flux(it, known ? data.Type : ITEM_TYPE.NONE);
                if (flux.Length > 0) line += " (" + flux + ")";
                if (known && (data.Type == ITEM_TYPE.WEAPON || data.Type == ITEM_TYPE.ACCESSORY))
                {
                    var who = WhoWears(it.uniqueId, data.Type);
                    if (who != null) line += " - worn by " + who;
                    if (data.Type == ITEM_TYPE.WEAPON && data.EquipCharId > 0) line += " [" + CharName(data.EquipCharId) + "'s]";
                }
                if (!byType.TryGetValue(type, out var list)) byType[type] = list = new List<string>();
                list.Add(line);
            }
            foreach (var kv in byType)
            {
                L();
                L(kv.Key + " (" + kv.Value.Count + "):");
                foreach (var l in kv.Value) L("  " + l);
            }
            L();
        }

        private string WhoWears(short unique, ITEM_TYPE type)
        {
            for (int i = 0; i < 7; i++)
            {
                var st = s.Chars[i];
                if ((type == ITEM_TYPE.WEAPON ? st.weaponUniqueItemId : st.accessoryUniqueItemId) == unique) return CharName(CharId(i));
            }
            return null;
        }

        // ---------------------------------------------------------------- records and flags

        private void Records()
        {
            L("RECORDS (MilitaryServiceData)");
            var parts = new List<string>();
            for (int i = 0; i < s.Military.Length; i++)
                if (!SaveFile.MilitaryNames[i].StartsWith("reserve") || s.Military[i] != 0)
                    parts.Add(SaveFile.MilitaryNames[i] + " " + (SaveFile.MilitaryNames[i] == "killFlag" ? "0x" + s.Military[i].ToString("X") : s.Military[i].ToString()));
            L(string.Join(", ", parts));
            L("Options: BGM " + F(s.BgmVolume) + ", SE " + F(s.SeVolume) + ", voice " + F(s.VoiceVolume) + ", cursor memory " + s.CursorMemoryType +
              ", ATB " + (s.AtbSetting ? "on" : "off") + ", message skip " + (s.MessageSkip ? "on" : "off") +
              ", player voice " + (s.PlayerVoice ? "on" : "off") + ", battle help " + (s.BattleHelp ? "on" : "off"));
            L("Header (shown on the load screen): progress " + s.HeaderProgress + ", " +
              string.Join(", ", Enumerable.Range(0, 3).Where(i => s.HeaderCharId[i] > 0).Select(i => (string.IsNullOrEmpty(s.HeaderCharName[i]) ? CharName(s.HeaderCharId[i]) : s.HeaderCharName[i]) + " lv " + s.HeaderCharLevel[i])));
            L();
        }

        private void Flags()
        {
            L("STORY FLAGS (raw numbers)");
            var set = new List<string>();
            for (int i = 0; i < s.EventFlag.Length; i++) if (s.EventFlag[i] != 0) set.Add(i + "=" + s.EventFlag[i]);
            L("Non-zero event flag words (index=value), " + set.Count + " of " + s.EventFlag.Length + ":");
            L(string.Join(", ", set));
            var vars = new List<string>();
            for (int i = 0; i < s.EventVariable.Length; i++)
                if (s.EventVariable[i] != 0f) vars.Add(i + "=" + s.EventVariable[i].ToString(CultureInfo.InvariantCulture));
            L("Non-zero event variables (index=value), " + vars.Count + ":");
            L(string.Join(", ", vars));
        }
    }
}
