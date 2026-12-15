// Picks the SABnzbd category for an NZB file from the rules in rules.txt, next to the program.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

class Rule
{
    public int Line;
    public string Pattern, Category;
    public Regex Match;
}

class RuleSet
{
    public readonly List<Rule> Rules = new List<Rule>();
    public readonly List<string> Problems = new List<string>();

    // The first matching rule wins. Null if none matches: then SABnzbd decides as before.
    public Rule Find(string nzbFile)
    {
        var name = Path.GetFileNameWithoutExtension(nzbFile);
        foreach (var rule in Rules)
        {
            if (rule.Match.IsMatch(name)) return rule;
        }
        return null;
    }
}

static class Rules
{
    const string Separators = @"[\s._\-]+";

    public static string FilePath
    {
        get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rules.txt"); }
    }

    // Read again for every file, so that changes count without a restart.
    public static RuleSet Load()
    {
        if (!File.Exists(FilePath)) return new RuleSet();
        return Parse(File.ReadAllLines(FilePath, Encoding.UTF8));
    }

    // One rule per line: "patterns = category". Several patterns are separated by commas, # starts a comment line.
    public static RuleSet Parse(IList<string> lines)
    {
        var set = new RuleSet();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line == "" || line.StartsWith("#")) continue;
            var split = line.LastIndexOf('=');
            var category = split < 0 ? "" : line.Substring(split + 1).Trim();
            var patterns = split < 0 ? new string[0] : line.Substring(0, split).Split(',');
            var added = 0;
            foreach (var part in patterns)
            {
                var pattern = part.Trim();
                var match = pattern == "" ? null : ToRegex(pattern);
                if (match == null) continue;
                set.Rules.Add(new Rule { Line = i + 1, Pattern = pattern, Category = category, Match = match });
                added++;
            }
            if (category == "" || added == 0)
            {
                set.Rules.RemoveAll(r => r.Line == i + 1);
                set.Problems.Add(L.T("rules.txt line {0} ignored, expected \"pattern = category\"", i + 1));
            }
        }
        return set;
    }

    // "NSW" finds the word NSW, as in "Game_NSW-Group" or "Game.NSW.Update", but not inside "SNSWX".
    // Words in a pattern match whatever separates them in the name: space, dot, _ or -.
    // With * or ? the pattern has to cover the whole name.
    static Regex ToRegex(string pattern)
    {
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        if (pattern.IndexOf('*') >= 0 || pattern.IndexOf('?') >= 0)
            return new Regex("^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", options);
        var words = new List<string>();
        foreach (var word in Regex.Split(pattern, Separators))
        {
            if (word != "") words.Add(Regex.Escape(word));
        }
        if (words.Count == 0) return null;
        return new Regex(@"(?<![\p{L}\p{N}])" + string.Join(Separators, words) + @"(?![\p{L}\p{N}])", options);
    }

    // Creates rules.txt with an explanation if it doesn't exist yet.
    public static void EnsureFile()
    {
        if (File.Exists(FilePath)) return;
        File.WriteAllText(FilePath, L.IsGerman ? GermanTemplate : EnglishTemplate, new UTF8Encoding(false));
    }

    public static string[] Templates
    {
        get { return new[] { EnglishTemplate, GermanTemplate }; }
    }

    const string EnglishTemplate =
@"# Rules for SABnzbd categories
#
# One rule per line:   pattern = category
# If the name of the NZB file matches a pattern, it goes to SABnzbd with that category.
# The first matching rule wins. If none matches, SABnzbd decides by itself as before.
# The category has to exist in SABnzbd (Config -> Categories).
#
# Patterns:
#   Ubuntu           as a separate word in the name, as in ""Ubuntu_24.04-Desktop"", but not in ""Kubuntu""
#   Linux Mint       several words, separated in the name by space, dot, _ or -
#   *.S??E??.*       with * (any characters) and ? (one character), for the whole name
#   Ubuntu, Debian   several patterns for the same category, separated by commas
# Upper and lower case don't matter. Lines starting with # are ignored.
#
# Examples (remove the # at the start of a line to use it):
# Ubuntu, Debian, Linux Mint = software
# *.S??E??.* = tv
";

    const string GermanTemplate =
@"# Regeln für SABnzbd-Kategorien
#
# Eine Regel pro Zeile:   Muster = Kategorie
# Passt der Name der NZB-Datei zu einem Muster, geht sie mit dieser Kategorie an SABnzbd.
# Die erste passende Regel gewinnt. Passt keine, entscheidet SABnzbd wie bisher selbst.
# Die Kategorie muss es in SABnzbd geben (Config -> Categories).
#
# Muster:
#   Ubuntu           als eigenes Wort im Namen, wie in ""Ubuntu_24.04-Desktop"", aber nicht in ""Kubuntu""
#   Linux Mint       mehrere Wörter, im Namen getrennt durch Leerzeichen, Punkt, _ oder -
#   *.S??E??.*       mit * (beliebige Zeichen) und ? (ein Zeichen), für den ganzen Namen
#   Ubuntu, Debian   mehrere Muster für dieselbe Kategorie, durch Komma getrennt
# Groß- und Kleinschreibung spielt keine Rolle. Zeilen mit # am Anfang werden ignoriert.
#
# Beispiele (zum Verwenden das # am Zeilenanfang entfernen):
# Ubuntu, Debian, Linux Mint = software
# *.S??E??.* = tv
";
}
