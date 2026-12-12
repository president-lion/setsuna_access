using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace SetsunaAccess
{
    /// <summary>
    /// The player's own names for scanner objects. Keys identify an object on a map
    /// ("floorId|kind|objectName" plus a rounded position when the object can't move). Built-in names ship
    /// in the embedded CustomNames.txt (filled from players' names.txt files); the player's own
    /// UserData\SetsunaAccess\names.txt is loaded over them and is what renaming writes. Format: key TAB name.
    /// </summary>
    internal static class Names
    {
        // Built-ins and the player's own are kept apart, so renaming saves only the player's names: saving both
        // froze every built-in into names.txt, and later mod updates' name fixes never reached the player.
        private static Dictionary<string, string> _builtin, _mine;
        private static string File { get { return Path.Combine(Log.Dir, "names.txt"); } }

        public static string Get(string key)
        {
            Load();
            string n;
            if (key == null) return null;
            if (_mine.TryGetValue(key, out n)) return n.Length > 0 ? n : null;
            return _builtin.TryGetValue(key, out n) ? n : null;
        }

        /// <summary>Set (or with an empty name, remove) a custom name and save the player's file.</summary>
        public static void Set(string key, string name)
        {
            Load();
            name = Clean(name);
            if (string.IsNullOrEmpty(name)) _mine.Remove(key);
            else _mine[key] = name;
            Save();
        }

        /// <summary>Tabs and line breaks would break the key-tab-name file format.</summary>
        private static string Clean(string name)
        {
            if (name == null) return null;
            return name.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        private static void Load()
        {
            if (_mine != null) return;
            _builtin = new Dictionary<string, string>(StringComparer.Ordinal);
            _mine = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                foreach (var res in asm.GetManifestResourceNames())
                    if (res.EndsWith("CustomNames.txt"))
                        using (var r = new StreamReader(asm.GetManifestResourceStream(res))) Parse(r.ReadToEnd(), _builtin);
            }
            catch (Exception ex) { Log.Once("Names.builtin", ex); }
            try { if (System.IO.File.Exists(File)) Parse(System.IO.File.ReadAllText(File), _mine); }
            catch (Exception ex) { Log.Once("Names.load", ex); }
            // Older versions saved the built-ins into names.txt too: copies identical to a built-in aren't the player's.
            var same = new List<string>();
            foreach (var kv in _mine)
            {
                string b;
                if (_builtin.TryGetValue(kv.Key, out b) && b == kv.Value) same.Add(kv.Key);
            }
            foreach (var k in same) _mine.Remove(k);
        }

        private static void Parse(string text, Dictionary<string, string> into)
        {
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var tab = line.IndexOf('\t');
                if (line.Length == 0 || line[0] == '#' || tab <= 0) continue;
                into[line.Substring(0, tab)] = line.Substring(tab + 1);
            }
        }

        private static void Save()
        {
            try
            {
                var lines = new List<string> { "# Your names for scanner objects: key, a tab, then the name. Ctrl+F2 in game edits them." };
                var keys = new List<string>(_mine.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (var k in keys) lines.Add(k + "\t" + _mine[k]);
                System.IO.File.WriteAllText(File, string.Join("\r\n", lines.ToArray()) + "\r\n");
            }
            catch (Exception ex) { Log.Once("Names.save", ex); }
        }
    }
}
