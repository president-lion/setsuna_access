using System;
using System.IO;
using System.Text;

namespace SaveReader
{
    public static class Program
    {
        private const string DefaultOut = @"E:\modgames\setsuna\save_report.txt";

        public static int Main(string[] args)
        {
            string savePath = null, outPath = null, paramDir = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--params" && i + 1 < args.Length) { paramDir = args[++i]; continue; }
                if (args[i] == "-h" || args[i] == "--help") { Usage(); return 0; }
                if (savePath == null) savePath = args[i];
                else if (outPath == null) outPath = args[i];
                else { Usage(); return 2; }
            }
            savePath ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Steam\CODEX\441830\remote\setsuna00.dat");
            outPath ??= DefaultOut;
            paramDir ??= FindParams();

            if (string.Equals(Path.GetFileName(outPath), "setsuna_save.txt", StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("Refusing to overwrite setsuna_save.txt (that is the mod's in-game dump). Pick another output path.");
                return 2;
            }
            if (Path.GetFullPath(outPath).Equals(Path.GetFullPath(savePath), StringComparison.OrdinalIgnoreCase) ||
                outPath.EndsWith(".dat", StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("Refusing to write the report over a save file.");
                return 2;
            }
            if (paramDir == null || !Directory.Exists(paramDir))
            {
                Console.Error.WriteLine("Parameter files not found. Pass --params <dir> (research\\params, extracted by tools\\cpk.py).");
                return 2;
            }

            byte[] bytes = SaveFile.ReadShared(savePath);   // read-only, shared; the save is never written
            var save = SaveFile.Parse(bytes);
            var data = new GameData(paramDir);
            var text = new Report(save, data).Build(savePath);
            File.WriteAllText(outPath, text, new UTF8Encoding(false));
            Console.WriteLine("Read " + savePath + " (" + bytes.Length + " bytes, checksum " + (save.HashOk ? "OK" : "MISMATCH") + ")");
            Console.WriteLine("Wrote " + outPath);
            return save.HashOk ? 0 : 1;
        }

        /// <summary>research\params next to this tool's repo, found by walking up from the working folder and the exe.</summary>
        private static string FindParams()
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var d = new DirectoryInfo(start);
                while (d != null)
                {
                    var p = Path.Combine(d.FullName, "research", "params");
                    if (File.Exists(Path.Combine(p, "Materia"))) return p;
                    d = d.Parent;
                }
            }
            var fixedPath = @"E:\modgames\setsuna\mod\research\params";
            return Directory.Exists(fixedPath) ? fixedPath : null;
        }

        private static void Usage()
        {
            Console.WriteLine("savereader [save.dat] [report.txt] [--params <dir>]");
            Console.WriteLine("  save.dat    default %APPDATA%\\Steam\\CODEX\\441830\\remote\\setsuna00.dat (opened read-only)");
            Console.WriteLine("  report.txt  default " + DefaultOut);
            Console.WriteLine("  --params    the decrypted-on-the-fly parameter files (default: research\\params of the repo)");
        }
    }
}
