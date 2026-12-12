using System.Text;
using System.Text.RegularExpressions;

namespace SaveReader
{
    /// <summary>
    /// Plain-text form of game strings, same rules as the mod's TextClean: strip rich-text and game tags, turn the
    /// font-icon glyphs that mean something into words, drop the rest, tidy whitespace.
    /// </summary>
    public static class Text
    {
        private static readonly Regex Tags = new(@"[<＜]/?[A-Za-z_][^<>＜＞]*[>＞]");
        private static readonly Regex Spaces = new(@"[ \t　]+");
        private static readonly Regex Newlines = new(@"\s*\n\s*");
        private const char Multiply = (char)65508, Copyright = (char)65503, Registered = (char)65502, Trademark = (char)65501;
        private const char IconLow = (char)65500;
        private const char SkillTwo = (char)65520, SkillThree = (char)65519;

        public static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length);
            foreach (var c in text.Replace("\r", "").Replace("\0", ""))
            {
                if (c < IconLow) { sb.Append(c); continue; }
                if (c == Multiply) sb.Append(" x ");
                else if (c == Copyright) sb.Append('©');
                else if (c == Registered) sb.Append('®');
                else if (c == Trademark) sb.Append('™');
                else if (c == SkillTwo) sb.Append("Dual tech ");
                else if (c == SkillThree) sb.Append("Triple tech ");
            }
            var s = Tags.Replace(sb.ToString(), "");
            s = Newlines.Replace(s, " ");
            s = Spaces.Replace(s, " ");
            return s.Trim();
        }
    }
}
