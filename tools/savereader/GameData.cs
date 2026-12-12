using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SaveReader
{
    public class Message
    {
        public string Name = "No_Data", Desc = "No_Data", SublimationName = "No_Data", SublimationDesc = "No_Data";
    }

    public class Item
    {
        public int Id;
        public ITEM_TYPE Type;
        public int SkillId;
        public string Name, Desc, FluxName, FluxDesc;
        // weapons
        public int EquipCharId;
        public MarshalWeaponItem Weapon;
        // talismans
        public MarshalAccessoryItem Accessory;
        // spritnites (ItemParameter.Set(MarshalMateria))
        public SLOT_TYPE SlotType;
        public int MateriaCharId;       // EQUIP_CHARACTER = 1 << equipCharId; ToCharaId() gives equipCharId back
        public int NeedLevel;
        public int SublimationType;
        public bool CanSublimation;
    }

    public class Skill
    {
        public MarshalSkillData Raw;
        public int Id => Raw.id;
        public int UsedChara1, UsedChara2, UsedChara3;
        public string Name = "", Desc = "";
        public bool IsCoop => (Raw.needSkillId1 != 0 ? 1 : 0) + (Raw.needSkillId2 != 0 ? 1 : 0) + (Raw.needSkillId3 != 0 ? 1 : 0) >= 2;
    }

    public class PlayerChar
    {
        public int Id;
        public string DefaultName;
        public short[] OpenLv = new short[8], Type = new short[8], EvoLv = new short[8];
    }

    public class Sublimation
    {
        public int Id, Type, MaxAdditionNum;
        public string Name, Desc;
    }

    /// <summary>
    /// The parameter tables the report needs, read like ParameterManager does (English text: the game skips the
    /// JP string of each JP/EN pair when the language isn't JP).
    /// </summary>
    public class GameData
    {
        public Dictionary<int, Item> Items = new();
        public Dictionary<int, Skill> Skills = new();
        public List<Skill>[] CoopSkills = new List<Skill>[8];
        public Dictionary<int, PlayerChar> Players = new();
        public Dictionary<int, Sublimation> Sublimations = new();
        public Dictionary<string, string> FloorNames = new();
        private readonly string dir;

        public GameData(string paramDir)
        {
            dir = paramDir;
            for (int i = 0; i < 8; i++) CoopSkills[i] = new List<Skill>();
            LoadItems();
            LoadSkills();
            LoadPlayers();
            LoadSublimations();
            LoadFloors();
        }

        /// <summary>ParameterManager.DecryptParameter: RijndaelManaged defaults (AES-128 CBC, PKCS7).</summary>
        public byte[] Param(string name)
        {
            var data = File.ReadAllBytes(Path.Combine(dir, name));
            if (name == "EncryptionData" || name == "BraveStoryMessage" || name == "Parameter") return data;
            using var aes = Aes.Create();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = Encoding.UTF8.GetBytes("8xTD|EgD|b?07QDj");
            aes.IV = Encoding.UTF8.GetBytes("/]s@*CxLzM!9Qd%(");
            using var dec = aes.CreateDecryptor();
            return dec.TransformFinalBlock(data, 0, data.Length);
        }

        private static string U16(byte[] d, int pos, int len) => Encoding.Unicode.GetString(d, pos, len);

        /// <summary>ParameterManager.MakeMessageData, non-JP branch: each text is a JP/EN pair of length-prefixed UTF-16.</summary>
        public List<Message> Messages(string fileName)
        {
            var d = Param(fileName);
            var list = new List<Message>();
            int pos = 2;
            short count = BitConverter.ToInt16(d, pos); pos += 2;
            string Pair()
            {
                short n = BitConverter.ToInt16(d, pos); pos += 2;
                pos += n;                                   // JP
                n = BitConverter.ToInt16(d, pos); pos += 2;
                var s = U16(d, pos, n); pos += n;           // EN
                return s;
            }
            for (int i = 0; i < count; i++)
            {
                var m = new Message { Name = Pair(), Desc = Pair() };
                if (fileName == "MateriaMessage")
                {
                    m.SublimationName = Pair();
                    m.SublimationDesc = Pair();
                }
                list.Add(m);
            }
            return list;
        }

        private static T At<T>(byte[] d, int pos) where T : struct
        {
            int n = Marshal.SizeOf<T>();
            IntPtr p = Marshal.AllocHGlobal(n);
            try { Marshal.Copy(d, pos, p, n); return Marshal.PtrToStructure<T>(p); }
            finally { Marshal.FreeHGlobal(p); }
        }

        /// <summary>ParameterManager.MakeItemData.</summary>
        private void LoadItems()
        {
            string[] files = { "ConsumptionItem", "WeaponItem", "MaterialItem", "EventItem", "AccessoryItem", "Materia", "IntensifyItem", "CookingItem" };
            string[] msgs = { "ConsumptionItemMessage", "WeaponItemMessage", "MaterialItemMessage", "EventItemMessage", "AccessoryItemMessage", "MateriaMessage", "IntensifyMessage", "CookingItemMessage" };
            ITEM_TYPE[] types = { ITEM_TYPE.CONSUM, ITEM_TYPE.WEAPON, ITEM_TYPE.MATERIAL, ITEM_TYPE.EVENT, ITEM_TYPE.ACCESSORY, ITEM_TYPE.DUMMYSTONE, ITEM_TYPE.INTENSIFY, ITEM_TYPE.COOKING };
            for (int i = 0; i < files.Length; i++)
            {
                var d = Param(files[i]);
                var list = Messages(msgs[i]);
                int pos = 2;
                short count = BitConverter.ToInt16(d, pos); pos += 2;
                int size = types[i] switch
                {
                    ITEM_TYPE.WEAPON => Marshal.SizeOf<MarshalWeaponItem>(),
                    ITEM_TYPE.ACCESSORY => Marshal.SizeOf<MarshalAccessoryItem>(),
                    ITEM_TYPE.DUMMYSTONE => Marshal.SizeOf<MarshalMateria>(),
                    ITEM_TYPE.INTENSIFY => Marshal.SizeOf<MarshalIntensifyItem>(),
                    _ => Marshal.SizeOf<MarshalItem>(),
                };
                if (4 + count * size > d.Length) throw new InvalidDataException(files[i] + ": " + count + " records of " + size + " bytes don't fit in " + d.Length);
                for (short k = 0; k < count; k++)
                {
                    var it = new Item { Type = types[i] };
                    switch (types[i])
                    {
                        case ITEM_TYPE.WEAPON:
                            var w = At<MarshalWeaponItem>(d, pos);
                            it.Id = w.id; it.SkillId = w.skillId; it.EquipCharId = w.equipCharId; it.Weapon = w;
                            break;
                        case ITEM_TYPE.ACCESSORY:
                            var a = At<MarshalAccessoryItem>(d, pos);
                            it.Id = a.id; it.SkillId = a.skillId; it.Accessory = a;
                            break;
                        case ITEM_TYPE.DUMMYSTONE:
                            var m = At<MarshalMateria>(d, pos);
                            it.Id = m.id; it.SkillId = m.skillId; it.SlotType = (SLOT_TYPE)m.type; it.MateriaCharId = m.equipCharId;
                            it.NeedLevel = m.needLv; it.SublimationType = m.sublimationType; it.CanSublimation = m.canSublimation;
                            break;
                        case ITEM_TYPE.INTENSIFY:
                            it.Id = At<MarshalIntensifyItem>(d, pos).id;
                            break;
                        default:
                            var g = At<MarshalItem>(d, pos);
                            it.Id = g.id; it.SkillId = g.skillId;
                            break;
                    }
                    pos += size;
                    var msg = k < list.Count ? list[k] : new Message();
                    it.Name = msg.Name; it.Desc = msg.Desc; it.FluxName = msg.SublimationName; it.FluxDesc = msg.SublimationDesc;
                    if (!Items.ContainsKey(it.Id)) Items.Add(it.Id, it);
                }
            }
        }

        /// <summary>ParameterManager.MakeSkillData, including how combo techs are filed under each user (coopSkillParameter).</summary>
        private void LoadSkills()
        {
            (int chara, string data, string msg)[] files =
            {
                (1, "PlayerSkillData", "PlayerSkillDataMessage"), (2, "SetsunaSkillData", "SetsunaSkillDataMessage"),
                (3, "TsukushiSkillData", "TsukushiSkillDataMessage"), (4, "YomiSkillData", "YomiSkillDataMessage"),
                (5, "KishilSkillData", "KishilSkillDataMessage"), (6, "SionSkillData", "SionSkillDataMessage"),
                (7, "GrimreaperSkillData", "GrimreaperSkillDataMessage"),
                (0, "TwoPlayerCoopSkillData", "TwoPlayerCoopSkillDataMessage"), (0, "ThreePlayerCoopSkillData", "ThreePlayerCoopSkillDataMessage"),
                (0, "EnemySkillData", "EnemySkillDataMessage"), (0, "EnemyBossSkillData", "EnemyBossSkillDataMessage"),
                (0, "EnemyCoopSkillData", "EnemyCoopSkillDataMessage"), (0, "ItemSkillData", "ItemSkillDataMessage"),
                (0, "WeaponSkillData", "WeaponSkillDataMessage"), (0, "AccessorySkillData", "AccessorySkillDataMessage"),
                (0, "MateriaSkillData", ""), (0, "SetsunaSystemSkillData", ""),
            };
            int size = Marshal.SizeOf<MarshalSkillData>();
            foreach (var f in files)
            {
                var d = Param(f.data);
                var list = f.msg != "" ? Messages(f.msg) : new List<Message>();
                int pos = 2;
                short count = BitConverter.ToInt16(d, pos); pos += 2;
                for (short k = 0; k < count; k++)
                {
                    var raw = At<MarshalSkillData>(d, pos);
                    var s = new Skill { Raw = raw, UsedChara1 = raw.usedCharaId1, UsedChara2 = raw.usedCharaId2, UsedChara3 = raw.usedCharaId3 };
                    if (k < list.Count) { s.Name = list[k].Name; s.Desc = list[k].Desc; }
                    if (f.chara != 0) s.UsedChara1 = f.chara;
                    bool n1 = raw.needSkillId1 != 0, n2 = raw.needSkillId2 != 0, n3 = raw.needSkillId3 != 0;
                    void File(int c) { if (c != 0 && c < 8) CoopSkills[c].Add(s); }
                    if (n1 && n2 && n3) { File(s.UsedChara1); File(s.UsedChara2); File(s.UsedChara3); }
                    else if (n1 && n2) { File(s.UsedChara1); File(s.UsedChara2); }
                    else if (n1 && n3) { File(s.UsedChara1); File(s.UsedChara3); }
                    else if (n2 && n3) { File(s.UsedChara2); File(s.UsedChara3); }
                    pos += size;
                    short extra = BitConverter.ToInt16(d, pos); pos += 2;
                    pos += extra;
                    Skills[s.Id] = s;   // the game uses Dictionary.Add; ids are unique
                }
            }
        }

        /// <summary>ParameterManager.MakePlayerCharacter (PlayerSetParameter + PlayerSetParameterMessage).</summary>
        private void LoadPlayers()
        {
            var d = Param("PlayerSetParameter");
            if (BitConverter.ToInt16(d, 0) != 0) throw new InvalidDataException("PlayerSetParameter: not a player table");
            var list = Messages("PlayerSetParameterMessage");
            int pos = 2;
            int count = BitConverter.ToInt16(d, pos); pos += 2;
            int size = Marshal.SizeOf<MarshalPlayerCharacter>();
            for (int i = 0; i < count; i++)
            {
                var m = At<MarshalPlayerCharacter>(d, pos);
                pos += size;
                short extra = BitConverter.ToInt16(d, pos); pos += 2;
                pos += extra;
                var p = new PlayerChar { Id = m.id, DefaultName = i < list.Count ? list[i].Name : "No_Data" };
                p.OpenLv = new[] { m.openLv1, m.openLv2, m.openLv3, m.openLv4, m.openLv5, m.openLv6, m.openLv7, m.openLv8 };
                p.Type = new[] { m.type1, m.type2, m.type3, m.type4, m.type5, m.type6, m.type7, m.type8 };
                p.EvoLv = new[] { m.evoLv1, m.evoLv2, m.evoLv3, m.evoLv4, m.evoLv5, m.evoLv6, m.evoLv7, m.evoLv8 };
                Players[p.Id] = p;
            }
        }

        /// <summary>ParameterManager.MakeSublimationData (Flux kinds).</summary>
        private void LoadSublimations()
        {
            var d = Param("SublimationData");
            var list = Messages("SublimationDataMessage");
            int pos = 2;
            short count = BitConverter.ToInt16(d, pos); pos += 2;
            int size = Marshal.SizeOf<MarshalSublimationData>();
            for (int i = 0; i < count; i++)
            {
                var m = At<MarshalSublimationData>(d, pos);
                pos += size;
                Sublimations[m.id] = new Sublimation
                {
                    Id = m.id, Type = m.type, MaxAdditionNum = m.maxAdditionNum,
                    Name = i < list.Count ? list[i].Name : "No_Data", Desc = i < list.Count ? list[i].Desc : "No_Data",
                };
            }
        }

        /// <summary>ParameterManager.MakeFloorDataInfo + MakeFloorMessageData: floor id -> map name.</summary>
        private void LoadFloors()
        {
            var md = Param("FloorDataMessage");
            var names = new Dictionary<int, string>();
            int pos = 2;
            short count = BitConverter.ToInt16(md, pos); pos += 2;
            for (int i = 0; i < count; i++)
            {
                int key = BitConverter.ToInt32(md, pos); pos += 4;
                pos += 2;
                short n = BitConverter.ToInt16(md, pos); pos += 2;
                pos += n;
                n = BitConverter.ToInt16(md, pos); pos += 2;
                var text = U16(md, pos, n); pos += n;
                // Same branches as the game: >=30000 district names; >=20000 short name (whose else-branch also
                // sets name); >=10000 reading; and an existing entry keeps its first name.
                if (key >= 30000) continue;
                string name = "No_data";
                if (key >= 20000) key -= 20000;
                if (key >= 10000) key -= 10000;
                else name = text;
                if (names.TryGetValue(key, out var first)) name = first;
                names[key] = name;
            }

            var d = Param("FloorData");
            pos = 0;
            count = BitConverter.ToInt16(d, pos); pos += 2;
            int size = Marshal.SizeOf<MarshalFloorDataInfo>();
            for (int i = 0; i < count; i++)
            {
                var m = At<MarshalFloorDataInfo>(d, pos);
                pos += size;
                pos += 2;
                for (int s = 0; s < 4; s++) { short n = BitConverter.ToInt16(d, pos); pos += 2 + n; }
                if (m.id != null && names.TryGetValue(m.messageId, out var name)) FloorNames[m.id] = name;
            }
        }

        public string ItemName(int itemId) => Items.TryGetValue(itemId, out var it) ? Text.Clean(it.Name) : "item " + itemId;
        public string SkillName(int skillId) => Skills.TryGetValue(skillId, out var s) ? Text.Clean(s.Name) : "skill " + skillId;
    }
}
