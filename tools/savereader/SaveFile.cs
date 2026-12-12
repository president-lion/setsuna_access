using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SaveReader
{
    /// <summary>
    /// One save slot (setsunaNN.dat), decoded the way SaveDataManager.Load(ref byte[]) reads it:
    /// a 192-byte plain header (SaveDataManager.Header), then AES-CBC over the rest; the plaintext ends
    /// with an MD5 of itself computed with those 16 bytes zeroed.
    /// </summary>
    public class SaveFile
    {
        public const int HeaderSize = 192;
        public const uint ExpectedVersion = 20160322;

        // header
        public DateTime HeaderTime;
        public int HeaderProgress;
        public int[] HeaderCharId = new int[3], HeaderCharLevel = new int[3];
        public string[] HeaderCharName = new string[3];

        // body, in read order
        public bool HashOk;
        public uint Version;
        public long GamePlayTime;
        public uint Money;
        public int EventProgression;
        public int[] EventFlag = new int[2500];
        public float[] EventVariable = new float[2500];
        public int CookingItemId, CookingContinuationCount;
        public string SaveFloor;
        public float[] SavePosition, SaveForward, AirShipPosition, AirShipForward;
        public float BgmVolume, SeVolume, VoiceVolume;
        public int CursorMemoryType;
        public bool AtbSetting, MessageSkip, PlayerVoice, BattleHelp;
        public uint[] Military = new uint[23];
        public uint[][] ShopSell = new uint[16][];
        public int BraveStoryBytes;   // size of the encyclopedia block (variable; skipped)
        public HaveItemInfo[] Items = new HaveItemInfo[4096];
        public CharacterStatus[] Chars = new CharacterStatus[7];
        public int[] PartyMember = new int[7], FieldMember = new int[3], Debuff = new int[7];
        public string[] CharacterName = new string[7];
        public string AirShipName;

        public static readonly string[] MilitaryNames =
        {
            "battleCount", "maxDamage", "setsunaCount", "sublimationCount", "searchPointCount", "mealCount", "saveCount",
            "commandSublimateCount", "passiveSublimateCount", "coopSetsunaSystemCount", "justKillCount", "overKillCount",
            "killFlag", "getItemBoxCount", "reserve2", "reserve3", "reserve4", "reserve5", "reserve6", "reserve7",
            "reserve8", "reserve9", "reserve10",
        };

        /// <summary>Reads the file without writing, moving or locking it (others may keep reading and writing it).</summary>
        public static byte[] ReadShared(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buf = new byte[fs.Length];
            int got = 0;
            while (got < buf.Length)
            {
                int n = fs.Read(buf, got, buf.Length - got);
                if (n <= 0) throw new EndOfStreamException("save file shrank while reading");
                got += n;
            }
            return buf;
        }

        public static SaveFile Parse(byte[] file)
        {
            var s = new SaveFile();
            s.ReadHeader(file);

            // LoadData.Initialize: RijndaelManaged defaults = AES-128 CBC, PKCS7.
            byte[] plain;
            using (var aes = Aes.Create())
            {
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = Encoding.UTF8.GetBytes("Ao2gH1hHIZo29kid");
                aes.IV = Encoding.UTF8.GetBytes("w6S7PEvZBz7kxOYv");
                using var dec = aes.CreateDecryptor();
                plain = dec.TransformFinalBlock(file, HeaderSize, file.Length - HeaderSize);
            }

            // Load(ref byte[]): MD5 over the plaintext with its last 16 bytes zeroed must equal those 16 bytes.
            var stored = new byte[16];
            Array.Copy(plain, plain.Length - 16, stored, 0, 16);
            var zeroed = (byte[])plain.Clone();
            for (int i = 0; i < 16; i++) zeroed[zeroed.Length - 16 + i] = 0;
            var hash = MD5.HashData(zeroed);
            s.HashOk = hash.AsSpan().SequenceEqual(stored);

            s.ReadBody(plain);
            return s;
        }

        private void ReadHeader(byte[] d)
        {
            var r = new Reader(d, 0);
            int y = r.Int(), mo = r.Int(), da = r.Int(), h = r.Int(), mi = r.Int();
            try { HeaderTime = new DateTime(y, mo, da, h, mi, 0); } catch { HeaderTime = DateTime.MinValue; }
            HeaderProgress = r.Int();
            for (int i = 0; i < 3; i++)
            {
                HeaderCharId[i] = r.Int();
                HeaderCharLevel[i] = r.Int();
                HeaderCharName[i] = r.Str(32);
            }
        }

        // Fixed sizes of the blocks after the variable-length BraveStoryData, so the tail can be found from the end.
        private const int ShiningPointSize = 300 * (4 + 2 + 8);
        private const int HaveItemSize = 2 + 2 + 4 + 10 * 4 + 48 + 1;
        private static readonly int[] SortLengths = { 256, 512, 4096, 512, 256, 32, 32, 32, 32, 32, 32, 32 };
        private const int CharSize = 20 + (4 + 2) + (2 + 2) + 12 * (2 + 2) + 4 + 4;

        private static int TailSize()
        {
            int sort = 0;
            foreach (var n in SortLengths) sort += n * 2;
            return ShiningPointSize + 4096 * HaveItemSize + sort + 7 * CharSize + 7 * 4 + 3 * 4 + 7 * 4 + 7 * 32 + 32 + 16;
        }

        private void ReadBody(byte[] d)
        {
            var r = new Reader(d, 0);
            Version = r.UInt();
            if (Version != ExpectedVersion)
                throw new InvalidDataException("save version " + Version + ", expected " + ExpectedVersion);
            GamePlayTime = r.Long();
            Money = r.UInt();
            EventProgression = r.Int();
            for (int k = 0; k < 2500; k++) EventFlag[k] = r.Int();
            for (int k = 0; k < 2500; k++) EventVariable[k] = r.Float();
            CookingItemId = r.Int();
            CookingContinuationCount = r.Int();
            SaveFloor = r.Str(10);
            SavePosition = r.Vec3();
            SaveForward = r.Vec3();
            AirShipPosition = r.Vec3();
            AirShipForward = r.Vec3();
            // OptionData
            BgmVolume = r.Float(); SeVolume = r.Float(); VoiceVolume = r.Float();
            CursorMemoryType = r.Int();
            AtbSetting = r.Bool(); MessageSkip = r.Bool(); PlayerVoice = r.Bool(); BattleHelp = r.Bool();
            for (int k = 0; k < 23; k++) Military[k] = r.UInt();
            for (int m = 0; m < 16; m++)
            {
                ShopSell[m] = new uint[512];
                for (int k = 0; k < 512; k++) ShopSell[m][k] = r.UInt();
            }

            // BraveStoryData: array lengths depend on the parameter tables (max(count, floor)); everything after it
            // has a fixed size, so read the rest from the end.
            int tailStart = d.Length - TailSize();
            BraveStoryBytes = tailStart - r.Pos;
            if (BraveStoryBytes < 0) throw new InvalidDataException("save too short for its fixed tail");
            r.Pos = tailStart;

            r.Pos += ShiningPointSize;  // ShiningPointRepopData x300: int, ushort, long (values discarded by the game too)
            for (int k = 0; k < 4096; k++)
            {
                var it = new HaveItemInfo();
                it.uniqueId = r.Short();
                it.haveNum = r.UShort();
                it.itemId = r.Int();
                for (int v = 0; v < 10; v++) it.values[v] = r.Int();
                it.itemName = r.Str(48);
                it.isNew = r.Bool();
                Items[k] = it;
            }
            foreach (var n in SortLengths) r.Pos += n * 2;   // menu sort orders
            for (int c = 0; c < 7; c++)
            {
                var st = new CharacterStatus();
                st.baseStatus = r.Marshal<CharacterLvParameter>();
                st.hp = r.Int();
                st.mp = r.Short();
                st.weaponUniqueItemId = r.Short();
                st.accessoryUniqueItemId = r.Short();
                for (int k = 0; k < 12; k++)
                {
                    st.materiaSlot[k].slotType = (SLOT_TYPE)r.Short();
                    st.materiaSlot[k].uniqueItemID = r.Short();
                }
                st.memberState = (MemberState)r.Int();
                st.exp = r.Int();
                Chars[c] = st;
            }
            for (int k = 0; k < 7; k++) PartyMember[k] = r.Int();
            for (int k = 0; k < 3; k++) FieldMember[k] = r.Int();
            for (int k = 0; k < 7; k++) Debuff[k] = r.Int();
            for (int k = 0; k < 7; k++) CharacterName[k] = r.Str(32);
            AirShipName = r.Str(32);
            if (r.Pos != d.Length - 16) throw new InvalidDataException("read ended at " + r.Pos + ", expected " + (d.Length - 16));
        }

        /// <summary>ItemManager.GetItemInfoFromUniqueId: unique ids are 1-based slots in the 4096-entry table.</summary>
        public HaveItemInfo ByUnique(short uniqueId)
        {
            if (uniqueId <= 0 || uniqueId > 4096) return null;
            return Items[uniqueId - 1];
        }

        /// <summary>A little-endian cursor mirroring LoadData.Get.</summary>
        public class Reader
        {
            private readonly byte[] d;
            public int Pos;
            public Reader(byte[] data, int pos) { d = data; Pos = pos; }
            public int Int() { var v = BitConverter.ToInt32(d, Pos); Pos += 4; return v; }
            public uint UInt() { var v = BitConverter.ToUInt32(d, Pos); Pos += 4; return v; }
            public short Short() { var v = BitConverter.ToInt16(d, Pos); Pos += 2; return v; }
            public ushort UShort() { var v = BitConverter.ToUInt16(d, Pos); Pos += 2; return v; }
            public long Long() { var v = BitConverter.ToInt64(d, Pos); Pos += 8; return v; }
            public float Float() { var v = BitConverter.ToSingle(d, Pos); Pos += 4; return v; }
            public bool Bool() { var v = d[Pos] != 0; Pos++; return v; }
            public float[] Vec3() { return new[] { Float(), Float(), Float() }; }

            /// <summary>LoadData.Get(ref string, size): UTF-8, NULs and line breaks removed.</summary>
            public string Str(int size)
            {
                var s = Encoding.UTF8.GetString(d, Pos, size);
                Pos += size;
                return s.Replace("\0", "").Replace("\n", "").Replace("\r", "");
            }

            public T Marshal<T>() where T : struct
            {
                int n = System.Runtime.InteropServices.Marshal.SizeOf<T>();
                IntPtr p = System.Runtime.InteropServices.Marshal.AllocHGlobal(n);
                try
                {
                    System.Runtime.InteropServices.Marshal.Copy(d, Pos, p, n);
                    Pos += n;
                    return System.Runtime.InteropServices.Marshal.PtrToStructure<T>(p);
                }
                finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(p); }
            }
        }
    }
}
