using System.Runtime.InteropServices;

// Struct layouts copied from the decompiled Assembly-CSharp (namespace Setsuna), same field order, types
// and packing, so Marshal.PtrToStructure reads the bytes exactly as the game does (x86 Mono; none of these
// hold pointers, so the layout is the same in a 64-bit process).
namespace SaveReader
{
    public enum SLOT_TYPE { SLOT_TYPE_NONE, SLOT_TYPE_COMMAND, SLOT_TYPE_PASSIVE, SLOT_TYPE_MULTI }

    public enum MemberState { FIXED, POSSIBLE, NOTIN }

    public enum ITEM_TYPE { NONE, CONSUM, MATERIAL, EVENT, WEAPON, ACCESSORY, DUMMYSTONE, INTENSIFY, COOKING }

    // ---- save data (SaveDataManager.LoadData) ----

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct CharacterLvParameter
    {
        public int id;
        public int needExp;
        public int maxHp;
        public short lv;
        public short maxMp;
        public short power;
        public short magic;
    }

    public struct MateriaSlot
    {
        public SLOT_TYPE slotType;
        public short uniqueItemID;
    }

    public class CharacterStatus
    {
        public CharacterLvParameter baseStatus;
        public int hp;          // FluctuateStatus.hp
        public short mp;        // FluctuateStatus.mp
        public short weaponUniqueItemId;     // CharacterEquip
        public short accessoryUniqueItemId;
        public MateriaSlot[] materiaSlot = new MateriaSlot[12];
        public MemberState memberState;
        public int exp;
    }

    public class HaveItemInfo
    {
        public short uniqueId;
        public ushort haveNum;
        public int itemId;
        public int[] values = new int[10];
        public string itemName;
        public bool isNew;
    }

    // ---- parameter files (ParameterManager) ----

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct MarshalItem
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 20)]
        public string releaseFlg;
        public int id;
        public int skillId;
        public int sellPrice;
        public int buyPrice;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct MarshalWeaponItem
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 20)]
        public string releaseFlg;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 12)]
        public string model;
        public int id;
        public int skillId;
        public int equipCharId;
        public int sellPrice;
        public int buyPrice;
        public int element;
        public short physicalAtk;
        public short magicAtk;
        public short physicalDef;
        public short magicDef;
        public short upPhysicalAtk;
        public short upMagicAtk;
        public short upPhysicalDef;
        public short upMagicDef;
        public short maxPhysicalAtk;
        public short maxMagicAtk;
        public short maxPhysicalDef;
        public short maxMagicDef;
        public short fireResist;
        public short waterResist;
        public short holyResist;
        public short darkResist;
        public short chronoResist;
        public short buffType;
        public short value;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct MarshalAccessoryItem
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 20)]
        public string releaseFlg;
        public int id;
        public int skillId;
        public int sellPrice;
        public int buyPrice;
        public short strength;
        public short sublimationType1;
        public short sublimationType2;
        public short sublimationType3;
        public short multiSlotNum;
        public short commandSlotNum;
        public short passiveSlotNum;
        public short buffType;
        public short value;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct MarshalMateria
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 20)]
        public string releaseFlg;
        public int id;
        public int skillId;
        public int sellPrice;
        public int equipCharId;
        public short type;
        public short sublimationType;
        public short needLv;
        public short buffType;
        public short value;
        public short buffType2;
        public short value2;
        public short buffType3;
        public short value3;
        public float attenuationRate;
        public float randValue;
        public bool canSublimation;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct MarshalIntensifyItem
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 20)]
        public string releaseFlg;
        public int id;
        public int sellPrice;
        public int buyPrice;
        public short upPhysicalAtk;
        public short upMagicAtk;
        public short upPhysicalDef;
        public short upMagicDef;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct MarshalSkillData
    {
        public int usedCharaId1;
        public int usedCharaId2;
        public int usedCharaId3;
        public int needSkillId1;
        public int needSkillId2;
        public int needSkillId3;
        public int id;
        public int setsunaId;
        public int ch1_SpendValue1;
        public int ch1_SpendValue2;
        public int ch2_SpendValue1;
        public int ch2_SpendValue2;
        public int ch3_SpendValue1;
        public int ch3_SpendValue2;
        public short usedPlace;
        public short target;
        public short detective;
        public short ch1_SpendRes1;
        public short ch1_SpendRes2;
        public short ch2_SpendRes1;
        public short ch2_SpendRes2;
        public short ch3_SpendRes1;
        public short ch3_SpendRes2;
        public short ch1_activeInitialValue;
        public short ch2_activeInitialValue;
        public short ch3_activeInitialValue;
        public short ch1_setsunaAdditionValue;
        public short ch2_setsunaAdditionValue;
        public short ch3_setsunaAdditionValue;
        public bool shadowAvoid;
        public bool magicReflection;
        public bool damageMultiHit;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct MarshalSublimationData
    {
        public int id;
        public short type;
        public short maxAdditionNum;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct MarshalFloorDataInfo
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16)]
        public string id;
        public int switchMinProgress;
        public int switchMaxProgress;
        public int messageId;
        public float aimPosX;
        public float aimPosY;
        public float aimPosZ;
        public float rotateX;
        public float rotateY;
        public float rotateZ;
        public float positionX;
        public float positionY;
        public float positionZ;
        public float fieldView;
        public float lookAtPosDistance;
        public short type;
        public short groundType;
        public short projectionType;
        public float reverb;
        public float farClip;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct MarshalPlayerCharacter
    {
        public int id;
        public float scale;
        public float moveSpeed;
        public float battleMoveSpeed;
        public short position;
        public short activeInitialValue;
        public short activeSpeed;
        public short critical;
        public short avoid;
        public short mass;
        public short fireResist;
        public short waterResist;
        public short holyResist;
        public short darkResist;
        public short chronoResist;
        public short slipResist;
        public short palsyResist;
        public short confuResist;
        public short stoneResist;
        public short freezeResist;
        public short stopResist;
        public short sealedResist;
        public short stunResist;
        public short deathResist;
        public short atkDownResist;
        public short defDownResist;
        public short spdDownResist;
        public short momentDownResist;
        public short setsunaGaugeSpeedDownResist;
        public short magicDefDownResist;
        public short fireResistDownResist;
        public short waterResistDownResist;
        public short holyResistDownResist;
        public short darkResistDownResist;
        public short chronoResistDownResist;
        public short allResistDownResist;
        public short allStatusDownResist;
        public short ignoreBuffResist;
        public short debuffResistDownResist;
        public short openLv1;
        public short openLv2;
        public short openLv3;
        public short openLv4;
        public short openLv5;
        public short openLv6;
        public short openLv7;
        public short openLv8;
        public short type1;
        public short type2;
        public short type3;
        public short type4;
        public short type5;
        public short type6;
        public short type7;
        public short type8;
        public short evoLv1;
        public short evoLv2;
        public short evoLv3;
        public short evoLv4;
        public short evoLv5;
        public short evoLv6;
        public short evoLv7;
        public short evoLv8;
    }
}
