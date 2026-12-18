namespace SetsunaAccess
{
    /// <summary>Every line the mod speaks in its own words. Game text is read as the game shows it.</summary>
    internal static class Strings
    {
        public const string Loaded = "Setsuna Access loaded.";
        public static string FrameCap(int fps) { return "Frame rate capped at " + fps + "."; }
        public const string FrameCapOff = "Frame rate: game default.";
        public const string KeysReset = "Key config reset to the default keys.";
        public const string UiDumped = "UI dump written.";
        public const string Delete = "Delete save data";
        public const string Locked = "unavailable";
        public const string Unassigned = "not assigned";
        public const string NoSaveData = "No save data.";

        public const string KnockedOut = "knocked out";
        public const string ScreenShakes = "The screen shakes.";
        public const string NarrationOn = "Scene descriptions on.", NarrationOff = "Scene descriptions off.";
        public static string Nearby(string names) { return "Nearby: " + names + "."; }
        public static string WalksUpTo(string who, string to) { return who + " walks up to " + to + "."; }
        public static string WalksAway(string who) { return who + " walks away."; }
        public static string Appears(string name) { return name + " appears."; }
        public static string Disappears(string name) { return name + " disappears."; }
        public static string FadesAway(string name) { return name + " fades away."; }
        public const string GameOver = "Game over.";

        // Field scanner.
        public const string CatAll = "Everything", CatPeople = "People", CatChests = "Chests", CatExits = "Exits",
                            CatSavePoints = "Save points", CatSparkles = "Sparkles";
        public const string CatSwitches = "Switches and doors";
        public const string CatEnemies = "Enemies";
        public const string Monster = "Monster";
        public const string Airship = "Airship";
        public const string Sign = "Sign";
        public static string SignNamed(string name) { return name + ", sign"; }
        public const string Door = "Door";
        public const string DoorOpen = "Door, open";
        public const string DoorLocked = "Door, locked, needs a key";
        public const string DoorLockedHaveKey = "Door, locked, you have the key";
        public const string DoorSwitch = "Door, opened by a switch";
        public const string SwitchName = "Switch";

        // Control M settings menu.
        public const string SettingsTitle = "Accessibility settings. Up and down choose, left, right or Enter change, H explains, Escape closes";
        public const string SettingsClosed = "Settings closed";
        public const string WalkToDisabled = "Walk to is turned off in the settings, Control M";
        public const string ObjectiveDisabled = "The story objective key is turned off in the settings, Control M";
        public const string OptWalkTo = "Walk to the selected object, Control Home";
        public const string OptWalkToHelp = "Control Home walks the party to whatever the scanner has selected, finding the way round walls. Off: you walk everywhere yourself; the scanner and beacon still work.";
        public const string OptObjective = "Story objective key, N";
        public const string OptObjectiveHelp = "N finds where the story goes next, on this map or through the exits, and selects it. Off: N does nothing.";
        public const string OptHints = "Objective puzzle hints";
        public const string OptHintsHelp = "When the way is cut off, N points you at a switch or teleporter that opens it. Off: N only says where to go, and you work out how.";
        public const string OptBeacon = "Beacon tone toward the selection, End";
        public const string OptBeaconHelp = "A repeating tone that pans and rises toward the selected object, following the walkable way. End also turns it on and off.";
        public const string OptHide = "Hide things you can't walk to, Shift End";
        public const string OptHideHelp = "The scanner leaves out things there's no walkable way to from where you stand. Off: everything nearby is listed.";
        public const string OptTrails = "Remember paths walked on the world map";
        public const string OptTrailsHelp = "Squares you walk on the world map are saved, so gaps you found by hand become routes for walk to. Off: nothing new is saved or loaded.";
        public const string OptBump = "Bump sound";
        public const string OptBumpHelp = "A low thud when you push into a wall and don't move, from the side you pushed toward. Once per wall: it sounds again after you move or push another way.";
        public const string OptRadar = "Wall radar, R";
        public const string OptRadarHelp = "While you walk, a sound for each of the four directions when what lies that way changes: a knock for a wall close by, a rush of air for an open way, a chime for an exit. Left and right are panned, down is lower. Quiet during walk to. R turns it on and off, Shift R says what is around you.";
        public const string OptTurns = "Spoken turns";
        public const string OptTurnsHelp = "With the beacon on, says which way to turn as you reach each bend in the way to the selected object.";
        public const string OptVolume = "Sound volume";
        public const string OptVolumeHelp = "Loudness of all the mod's sounds: beacon, radar, bumps and the Momentum beep. Left and right change it by 10 percent.";
        public const string OptDanger = "Spritnite-eaten monster warnings";
        public const string OptDangerHelp = "The scanner says Danger before the strong spritnite-eaten monsters and groups that include one.";
        public const string OptScenes = "Scene descriptions, V";
        public const string OptScenesHelp = "Describes what characters do in cutscenes: moving, appearing, effects. V also turns this on and off.";
        public const string OptBridges = "Bridge announcements";
        public const string OptBridgesHelp = "Says when a switch moves a bridge or walkway, and which way it is.";
        public const string OptMomentum = "Momentum tone";
        public const string OptMomentumHelp = "A high beep in battle when the Momentum button timing window opens.";
        public const string OptReady = "Battle ready announcements";
        public const string OptReadyHelp = "Says when another character becomes ready while you're choosing for someone.";
        public const string OptEnemyAttacks = "Enemy attack names, spoken at once";
        public const string OptEnemyAttacksHelp = "Says an enemy's named attack the moment it starts, cutting off whatever was being read. Off: the name is still put before that attack's damage report.";
        public const string OptHud = "Battle damage and healing reports";
        public const string OptHudHelp = "Reads the numbers that pop up in battle: damage with its element, like 99 water damage, healing, misses, status changes.";
        public const string OptPositions = "Menu positions";
        public const string OptPositionsHelp = "Says where you are in a menu, like 3 of 7.";
        public const string OptDescriptions = "Item and tech descriptions in menus";
        public const string OptDescriptionsHelp = "Reads an item's or tech's description after its name in the camp and shop menus.";
        public const string OptEquipped = "Who has it equipped";
        public const string OptEquippedHelp = "Spritnites and talismans say which character has them equipped.";
        public const string OptFrameCap = "Frame rate cap, F2";
        public const string OptFrameCapHelp = "Limits the frame rate to lower CPU use: 30, 45, 60, or the game's own setting. Applies at once.";
        public const string OptCpu = "CPU spin guard";
        public const string OptCpuHelp = "When the game's worker threads spin flat out, about two and a half minutes into a session, the mod moves them to two cores at low priority. Off only if you suspect it causes trouble.";
        public static string FrameCapValue(int fps) { return fps + " frames per second"; }
        public const string FrameCapGame = "game's own setting";
        public const string AncientSwitch = "Ancient switch";
        public const string BridgeMoved = "A bridge moved";
        public const string AncientSwitchUsed = "Ancient switch, used";
        public const string Teleporter = "Teleporter";
        public const string TeleportPad = "Teleporter pad";
        public const string NotWorkingYet = "not working yet";
        public const string ViaTeleporter = "You can't walk there; take this teleporter:";
        public static string TeleporterHere(string direction, int meters) { return "Teleporter, lands " + meters + " meters " + direction + " of it"; }
        public static string TeleporterTo(string place) { return "Teleporter to " + place; }
        public static string AreaOf(string name, int part) { return name + " area " + part; }
        public static string ObjectiveViaTeleporter(string what) { return what + ", but you can't walk there. Take this teleporter"; }
        public const string SwitchUsed = "Switch, used";
        public const string SwitchInactive = "Switch, not working yet";
        public static string LockedChest(string key, bool have)
        {
            if (have) return "Locked chest, you have the " + (key.Length > 0 ? key : "key");
            return key.Length > 0 ? "Locked chest, needs the " + key : "Locked chest, needs a key";
        }
        public const string Person = "Person", Chest = "Chest", OpenedChest = "Opened chest",
                            SavePointName = "Save point", Sparkle = "Sparkle";
        public const string NothingSelected = "Nothing selected.";
        public const string BeaconOn = "Beacon on.", BeaconOff = "Beacon off.";
        public const string UnknownPlace = "Unknown place.";
        public const string Help =
            "F1 help. Control M accessibility settings, to turn features on and off. F2 frame rate cap, to lower CPU use. Control F2 rename the selected scanner object. Z location. F3 repeat. Page up and page down, previous and next nearby object. " +
            "Control page up and page down, scanner category. Home, where is the selected object. " +
            "Control home, walk to it; any movement key stops. End, beacon tone toward it. Shift end, show or hide unreachable things. P party status. G gold. N story objective, and selects it. T in battle, whose turn it is. L nearest save point, and selects the way there. V scene descriptions on or off. R wall radar on or off, shift R what is around you. Control shift E twice, raise the whole party one level. F11 screen text dump.";
        public static string DefaultName(string name) { return "Default: " + name; }
        public static string Deleted(string text) { return "deleted " + text; }
        public static string NameChosen(string name) { return name + "."; }
        public static string GameKeys(string confirm, string cancel, string menu, string momentum,
                                      string up, string left, string down, string right)
        {
            return "Game keys: confirm Enter or " + confirm + ", cancel " + cancel + ", main menu " + menu +
                   ", Momentum " + momentum + ", move " + up + " " + left + " " + down + " " + right +
                   ". Escape asks to quit the game.";
        }
        public const string WalkCancelled = "Stopped.";
        public const string WalkLost = "Target gone.";
        public static string WalkingTo(string name) { return "Walking to " + name; }
        public static string Arrived(string name) { return "Arrived at " + name; }
        public static string Blocked(string name) { return "Blocked, can't reach " + name; }
        /// <summary>A walk failed on a floor with bridges, locked doors or flag walls (Field.FlagGated).</summary>
        public const string FlagBlocked = "This area is blocked with a story, switch, or other flag";

        private static readonly string[] Directions = { "up", "up right", "right", "down right", "down", "down left", "left", "up left" };
        public static string Direction(int octant) { return Directions[octant & 7]; }
        public static string Distance(int meters) { return meters <= 1 ? "close" : meters + " meters"; }
        public static string Count(int n) { return n == 1 ? "1 thing" : n + " things"; }
        public static string NothingNearby(string category) { return "No " + category.ToLowerInvariant() + " here."; }
        public const string FilterOn = "Hiding things you can't walk to.";
        public const string FilterOff = "Showing everything, reachable or not.";
        public static string HiddenUnreachable(int n) { return n + " unreachable hidden"; }
        public const string NoPath = "No walkable path found, pointing straight.";
        public static string Gold(uint n) { return n + " gold"; }
        public const string NoGameLoaded = "No game loaded.";
        public const string FindingWay = "Finding the way.";
        public static string PathInfo(int pathMeters, string direction, int legMeters)
        {
            return "Path " + pathMeters + " meters, head " + direction + " for " + System.Math.Max(1, legMeters) + " meters";
        }
        public const string RadarOn = "Radar on.", RadarOff = "Radar off.";
        public static string RadarReading(string walls, string open, string exits)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (walls.Length > 0) parts.Add("Wall " + walls);
            if (open.Length > 0) parts.Add("open " + open);
            if (exits.Length > 0) parts.Add("exit " + exits);
            return parts.Count == 0 ? "Nothing close." : string.Join(", ", parts.ToArray()) + ".";
        }
        public static string ListAnd(System.Collections.Generic.List<string> items)
        {
            if (items.Count == 0) return "";
            if (items.Count == 1) return items[0];
            return string.Join(", ", items.GetRange(0, items.Count - 1).ToArray()) + " and " + items[items.Count - 1];
        }
        /// <summary>Spoken at a bend in the guided way.</summary>
        public static string TurnNow(string direction) { return "Turn " + direction; }
        /// <summary>The way as legs: "Path 14 meters: up 5, then left 6, then up 3".</summary>
        public static string PathLegs(int pathMeters, System.Collections.Generic.List<string> legs)
        {
            return "Path " + pathMeters + " meters: " + string.Join(", then ", legs.ToArray());
        }
        public static string Leg(string direction, int meters) { return direction + " " + System.Math.Max(1, meters); }
        public const string SoundsReadme =
            "Setsuna Access sounds\n" +
            "=====================\n\n" +
            "Put your own WAV files in this folder to replace the mod's sounds. Name each one after the sound it replaces.\n" +
            "The mod notices a new or changed file within two seconds; no restart needed. Delete the file to get the original back.\n" +
            "Any WAV works: 8, 16, 24 or 32-bit, or float, any sample rate, mono or stereo (stereo is mixed to mono, because the mod pans each sound itself).\n" +
            "Keep them short and without silence at the start: radar sounds play as you walk, and a slow start sounds late.\n\n" +
            "beacon.wav      the beacon toward the selected object (End). Played higher when the way is up the screen, lower when down, panned left and right.\n" +
            "wall.wav        bumping into something you can't walk through. Panned toward the side you pushed.\n" +
            "momentum.wav    the Momentum timing window in battle.\n" +
            "radar_wall.wav  radar: a wall close by in that direction.\n" +
            "radar_open.wav  radar: the way opens up in that direction.\n" +
            "radar_exit.wav  radar: an exit of this area lies that way.\n\n" +
            "Radar sounds are panned left and right for those directions, played as they are for up, and a little lower for down.\n";
        public const string SaveFromMenuHere = "You can save from the menu here on the world map.";
        public const string NoSaveOnAirship = "You can't save on the airship. Land on the world map, then save from the menu.";
        public const string NothingHere = "Nothing here.";
        public const string LevelUpConfirm = "Raise the whole party one level? Press Control Shift E again.";
        public const string LevelUpFieldOnly = "Level up works only while walking around, not in battle, menus or scenes.";
        public static string LevelOf(string name, int level) { return name + " level " + level; }
        public static string LevelUpDone(string list) { return "Levelled up, fully healed. " + list + ". Save to keep it."; }
        public const string ComboDual = "Dual tech";
        public const string ComboTriple = "Triple tech";
        public static string SaveOnWorldMap(System.Collections.Generic.List<string> route)
        {
            var steps = route.Count == 1 ? "1 area away" : route.Count + " areas away";
            return "You can save from the menu on the world map, " + steps + ", through " + string.Join(", ", route.ToArray()) + ". Next:";
        }
        public const string ObjectiveSpot = "Objective: a spot to walk to";
        public const string ObjectiveUnknown = "No objective found here. Try talking to people or moving on.";
        public const string NextStep = "Next:";
        public static string ObjectiveTalk(string name) { return "Objective: talk to " + name; }
        public static string ObjectiveEnemy(string name)
        {
            return string.IsNullOrEmpty(name) ? "Objective: fight the monsters" : "Objective: fight " + name;
        }
        public static string ObjectiveGoTo(string place) { return "Objective: go to " + place; }
        public static string Through(System.Collections.Generic.List<string> route)
        {
            return "through " + string.Join(", ", route.ToArray());
        }
        public static string RenamePrompt(string current)
        {
            return "Rename " + current + ". Type a name and press Enter. Empty restores the original. Control F2 cancels.";
        }
        public static string Renamed(string name) { return "Named " + name + "."; }
        public const string RenameCleared = "Custom name removed.";
        public const string RenameCancelled = "Rename cancelled.";
        public const string Space = "space";
        public const string NoSavePointFound = "No save point found nearby.";
        public const string SavePointHere = "There's a save point in this area.";

        /// <summary>"Exit to Nive Village: Item Shop, Shopkeeper, Old Woman, save point".</summary>
        public static string ExitDetail(string exit, System.Collections.Generic.List<string> people, bool savePoint)
        {
            return ExitDetail(exit, new System.Collections.Generic.List<string>(), people, savePoint);
        }

        public static string ExitDetail(string exit, System.Collections.Generic.List<string> shops,
                                        System.Collections.Generic.List<string> people, bool savePoint)
        {
            var parts = new System.Collections.Generic.List<string>(shops);
            for (var i = 0; i < people.Count && i < 3; i++) parts.Add(people[i]);
            if (savePoint) parts.Add("save point");
            return parts.Count == 0 ? exit : exit + ": " + string.Join(", ", parts.ToArray());
        }

        public static string SavePointRoute(string destination, System.Collections.Generic.List<string> route)
        {
            var steps = route.Count == 1 ? "1 area away" : route.Count + " areas away";
            return "Nearest save point: " + destination + ", " + steps + ", through " + string.Join(", ", route.ToArray()) + ". Next:";
        }

        public static string Exit(string destination)
        {
            return string.IsNullOrEmpty(destination) ? "Exit" : "Exit to " + destination;
        }

        public static string Percent(int p) { return p + " percent"; }
        public static string Option(int index, int count) { return "option " + (index + 1) + " of " + count; }
        public static string WithShop(string person, string shop) { return person + ", " + shop; }
        public const string EquippedNow = "equipped";
        public const string SameStats = "same stats as equipped";
        public const string UpgradeTitle = "Upgrade.";
        public const string Upgraded = "Upgraded.";
        public static string Equipped(string name) { return "Equipped " + name; }
        private static readonly string[] StatNames = { "Attack", "Defense", "Magic attack", "Magic defense" };
        /// <summary>This weapon's value first, then how it compares with the equipped one ("Attack 27, down 12").</summary>
        public static string StatChange(int stat, int equipped, int value)
        {
            var diff = value - equipped;
            return StatNames[stat] + " " + value + ", " + (diff > 0 ? "up " + diff : "down " + (-diff));
        }
        public static string CountPrice(int count, string price) { return count + ", price " + price; }
        public static string Hp(int now, int max) { return "HP " + now + " of " + max; }
        public static string Mp(int now, int max) { return "MP " + now + " of " + max; }
        public static string Selecting(string name) { return "Choosing for " + name; }
        public static string AlsoReady(string names) { return "Also ready: " + names; }
        public const string NobodyReady = "Nobody is ready";
        public static string AtbFill(string name, int pct) { return name + " " + pct + " percent"; }
        public static string MomentumStock(int n) { return "Momentum " + n; }
        public static string Ready(string name) { return name + " ready"; }
        public static string Cost(string cost) { return "Cost " + cost; }
        public static string EnemySkill(string skill) { return "Enemy: " + skill; }
        public const string ElementFire = "fire", ElementWater = "water", ElementLight = "light", ElementDark = "dark", ElementTime = "time";
        public const string SaveDumped = "Game written to setsuna_save.txt in the game folder.";
        public const string SaveDumpNoGame = "Load a game first.";
        public static string EnemyNumber(string name, int number) { return name + " " + number; }
        // Character cards and the Change Party screen.
        public static string CharaCard(string name, int lv, int hp, int maxHp, int mp, int maxMp, int expToNext)
        {
            return name + ", level " + lv + ", HP " + hp + " of " + maxHp + ", MP " + mp + " of " + maxMp
                   + (expToNext < 0 ? ", max level" : ", " + expToNext + " EXP to next level");
        }
        public const string InBattleParty = "in battle party";
        public const string CantLeaveParty = "can't leave the battle party";
        public const string Chosen = "chosen";
        public const string Unavailable = "unavailable";
        public const string EmptySlot = "empty slot";
        public const string RemoveFromParty = "Remove from party";
        public const string Reserve = "Reserve";
        public const string SwapCancelled = "Cancelled";
        public static string BattleSlot(int n, int of) { return "Battle party " + n + " of " + of; }
        public static string PartyNow(string names) { return "Battle party now " + names; }
        public static string PickReserve(string who) { return who + " chosen. Now pick who to swap in from the reserve"; }
        public static string PickSlot(string who) { return who + " chosen. Pick a battle party slot to swap with"; }
        public static string SpritniteEaten(string name) { return "Danger, spritnite-eaten " + name; }
        public static string PageOf(int page, int max) { return "Page " + page + " of " + max; }
        public static string MomentumCharged(string name, int stock) { return name + " Momentum " + stock; }
        public static string BattleStart(string enemies)
        {
            return string.IsNullOrEmpty(enemies) ? "Battle." : "Battle: " + enemies + ".";
        }

        /// <summary>Damage pop-ups. type is UiBattleWindow.HUD_TXT_TYPE by name.</summary>
        public static string Hud(string type, string target, string value, string element = "")
        {
            string what;
            var el = string.IsNullOrEmpty(element) ? "" : element + " ";
            switch (type)
            {
                case "DAMAGE_HP": what = value + " " + el + "damage"; break;
                case "DAMAGE_MP": what = value + " " + el + "MP damage"; break;
                case "RECOVERY_HP": what = "recovers " + value + " HP"; break;
                case "RECOVERY_MP": what = "recovers " + value + " MP"; break;
                case "CRITICAL": what = "critical, " + value + " " + el + "damage"; break;
                case "KILL": what = string.IsNullOrEmpty(value) ? "defeated" : value; break;
                default: what = value; break; // MISS, BUFF, DEBUFF: the game's own word or status name
            }
            if (string.IsNullOrEmpty(what)) return target;
            return string.IsNullOrEmpty(target) ? what : target + " " + what;
        }

        public static string ObjectiveOtherPart(string what, string map, string via)
        {
            return what + ", in a part of " + map + " you can't walk to from here. It's entered from " + via + ". The way there";
        }
        public static string ObjectiveViaSwitch(string what) { return what + ", but you can't walk there yet. Try this switch"; }
        public const string Unstuck = "You were stuck inside the scenery. Moved you back a little.";
        public static string NoWorldRoute(string name) { return "No way to walk to " + name + " from here. It may be reached from somewhere else."; }
        public const string NoRouteTryingStraight = "No known path. Trying straight.";
        public const string On = "On", Off = "Off";
        public static string FluxSetting(bool on) { return on ? "set to On" : "set to Off"; }
        public static string FluxHelp(string confirmKey)
        {
            return "Up and down choose a Flux, left and right turn it off or on. " + confirmKey + " adds the ones left on.";
        }
        public static string TalismanSlots(int command, int support, int either)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (command > 0) parts.Add(command + " command");
            if (support > 0) parts.Add(support + " support");
            if (either > 0) parts.Add(either + " either kind");
            return parts.Count == 0 ? "No spritnite slots" : "Spritnite slots: " + string.Join(", ", parts.ToArray());
        }
        public static string TalismanEffect(string effect) { return "Effect: " + effect; }
        public static string TalismanFlux(string names) { return "Flux bonus: " + names; }
        public const string TalismanNoFlux = "No Flux bonus";
        public static string EquippedOn(string name) { return "Equipped on " + name; }
        public static string AlreadyHasKind(string name) { return "Can't choose: " + name + " already has this spritnite equipped"; }
        public const string AlreadyInSlot = "Already in this slot";
        public static string NeedsLevel(int level) { return "Can't choose: needs level " + level; }
        public const string CantChoose = "Can't choose this one";
        public const string NothingForSale = "Nothing for sale.";

        // Magic Consortium > Obtain Spritnite.
        public static string Owned(int n) { return "You have " + n; }
        public static string Needs(string list) { return "Needs " + list; }
        public static string MaterialProgress(string name, int sold, int need) { return name + " sold " + sold + " of " + need; }
        public static string MaterialRow(string name, int sold, int need, int have, int index, int count)
        {
            return name + ", sold " + sold + " of " + need + (sold >= need ? ", enough" : "") + ", you have " + have + ", " + index + " of " + count;
        }
        public static string MaterialsList(string confirmKey) { return "Materials needed. " + confirmKey + " sells the selected one."; }
        public static string SpritniteKeys(string circle, string triangle) { return circle + " shows the materials, " + triangle + " obtains."; }

        /// <summary>Unity KeyCode name as a person would say it: Alpha1 -> 1, LeftControl -> Left Control.</summary>
        public static string KeyName(string keyCode)
        {
            if (string.IsNullOrEmpty(keyCode) || keyCode == "None") return Unassigned;
            if (keyCode.StartsWith("Alpha") && keyCode.Length == 6) return keyCode.Substring(5);
            var sb = new System.Text.StringBuilder();
            for (var i = 0; i < keyCode.Length; i++)
            {
                if (i > 0 && char.IsUpper(keyCode[i]) && !char.IsUpper(keyCode[i - 1])) sb.Append(' ');
                sb.Append(keyCode[i]);
            }
            return sb.ToString();
        }

        // ---- scene narration (Narration.cs) ----
        // Gesture animations worth describing (one-shot or start-of-loop names only; talk and idle loops are skipped).
        public static readonly System.Collections.Generic.Dictionary<string, string> Gestures = new System.Collections.Generic.Dictionary<string, string>
        {
            { "s_yes", "nods" }, { "s_battleYes", "nods firmly" }, { "s_raiseYes", "nods" }, { "s_squatYes", "nods" },
            { "s_sitYes", "nods" }, { "s_raise2Yes", "nods" },
            { "s_no", "shakes their head" }, { "s_battleNo", "shakes their head firmly" }, { "s_squatNo", "shakes their head" },
            { "s_raiseNo", "shakes their head" }, { "s_raise2No", "shakes their head" },
            { "s_whyStart", "spreads their hands" }, { "s_whyLoop", "spreads their hands" },
            { "s_shoutStart", "shouts" }, { "s_thinkStart", "thinks" },
            { "s_squatStart", "kneels down" }, { "s_squatStart2", "kneels down" }, { "s_squatEnd", "stands up" },
            { "s_waistStart", "puts their hands on their hips" },
            { "s_handStart", "holds out a hand" },
            { "s_laugh", "laughs" },
            { "s_joyStart", "jumps for joy" }, { "s_frolicStart", "skips about happily" },
            { "s_guardStart", "braces themself" }, { "s_blockingStart", "blocks the way" },
            { "s_tiredStart", "slumps, exhausted" }, { "s_tiredStart2", "slumps, exhausted" }, { "s_battleTiredLoop", "is out of breath" },
            { "s_sitStart", "sits down" }, { "s_sitEnd", "gets up" },
            { "s_waveStart", "waves" },
            { "s_deathStart", "collapses" }, { "s_downStart", "falls down" }, { "s_faintLoop", "lies unconscious" },
            { "s_faint2Loop", "lies unconscious" },
            { "s_prayStart", "prays" }, { "s_angryStart", "gets angry" }, { "s_scaredStart", "cowers in fear" },
            { "s_hugStart", "hugs" }, { "s_poseStart", "strikes a pose" }, { "s_roar2Start", "roars" },
            { "s_takingStart", "reaches out" }, { "s_raiseStart", "raises a hand" }, { "s_raise2Start", "raises a hand" },
            { "f_backJumpStart", "jumps back" },
            { "b_idleStart", "readies for battle" }, { "b_enter", "readies for battle" },
            { "b_winStart", "strikes a victory pose" }, { "b_damage", "is hit" },
            { "b_attack_01", "attacks" }, { "b_attack_02", "attacks" }, { "b_attack_03", "attacks" }, { "b_attack_04", "attacks" },
            { "b_attackStart_01", "attacks" }, { "b_attackStart_02", "attacks" },
            { "b_magicStart_01", "casts a spell" }, { "b_magic_01", "casts a spell" }, { "b_magic_02", "casts a spell" },
            { "b_magic_03", "casts a spell" }, { "s_magicStart", "casts a spell" }, { "s_magicStart_01", "casts a spell" },
        };

        // CommonModule EMO_* effect ids: the bubble shown over a head.
        public static readonly System.Collections.Generic.Dictionary<string, string> Emotions = new System.Collections.Generic.Dictionary<string, string>
        {
            { "eff_ui_0004_01_01", "is startled" },
            { "eff_ui_0004_01_02", "looks puzzled" },
            { "eff_ui_0004_01_03", "chatters excitedly" },
            { "eff_ui_0004_01_04", "is delighted" },
            { "eff_ui_0004_01_05", "is flustered" },
            { "eff_ui_0004_01_06", "breaks into a nervous sweat" },
            { "eff_ui_0004_01_07", "is shocked" },
        };

        /// <summary>The Menu positions setting (wired up by Settings.Init; every "N of M" goes through Item).</summary>
        public static System.Func<bool> PositionsOn = () => true;

        /// <summary>"New Game, 1 of 2" (just the label with Menu positions off).</summary>
        public static string Item(string label, int index, int count)
        {
            if (!PositionsOn()) return label;
            return ItemAlways(label, index, count);
        }

        /// <summary>With the position whatever the setting (the settings menu itself).</summary>
        public static string ItemAlways(string label, int index, int count)
        {
            if (count <= 1) return label;
            return label + ", " + (index + 1) + " of " + count;
        }

        /// <summary>"Setsuna: Hello." - no prefix when the speaker is unknown.</summary>
        public static string Line(string speaker, string text)
        {
            if (string.IsNullOrEmpty(speaker)) return text;
            return speaker + ": " + text;
        }
    }
}
