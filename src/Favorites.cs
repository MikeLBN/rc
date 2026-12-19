// rc.exe - Send To favorites: shortcuts in the Send To folder that start rc.exe -copy/-move/-backup/-link <folder>.
// The shortcuts themselves are the list - there is no second copy that could get out of step.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Rc
{
    public class Favorite
    {
        public string Name = "";           // the shortcut's name = what Send To shows
        public JobMode Mode = JobMode.Copy;
        public string Destination = "";    // as typed (may hold %VARIABLES%); "" when Pick
        public bool Pick;                  // choose the folder each time
        public string Extra = "";          // other options in the shortcut (-mx 9, -zip, ...), kept as they are
        public string File;                // the .lnk it was read from (null = new)

        public static readonly JobMode[] Modes = { JobMode.Copy, JobMode.Move, JobMode.Backup, JobMode.Link };
        public static readonly string[] ModeNames = { "Copy", "Move", "Archive", "Create links" };

        public static string ModeName(JobMode m) { return ModeNames[Array.IndexOf(Modes, m)]; }

        public string Arguments()
        {
            var sb = new StringBuilder("-" + (Mode == JobMode.Backup ? "archive" : Mode.ToString().ToLowerInvariant()) + " ");
            sb.Append(Pick ? "?" : "\"" + Destination.Trim().Trim('"') + "\"");
            if (Extra.Trim().Length > 0) sb.Append(' ').Append(Extra.Trim());
            return sb.ToString();
        }

        /// <summary>"Copy to \\server\movies" / "Move - choose the folder each time".</summary>
        public string Describe()
        {
            string what = Mode == JobMode.Backup ? "Archive to " : Mode == JobMode.Link ? "Create links in " : ModeName(Mode) + " to ";
            string s = Pick ? what + "a folder you choose each time" : what + Destination;
            if (Extra.Trim().Length > 0) s += "   (" + Extra.Trim() + ")";
            return s;
        }

        public Favorite Clone() { return (Favorite)MemberwiseClone(); }

        /// <summary>Reads the arguments of an rc shortcut. Null if they aren't an rc job.</summary>
        public static Favorite FromArguments(string name, string args)
        {
            var t = CommandLine.Tokenize(args ?? "");
            var f = new Favorite { Name = name };
            var extra = new List<string>();
            bool found = false;
            for (int i = 0; i < t.Count; i++)
            {
                string a = t[i], o = a.ToLowerInvariant();
                if (!found && (o == "-copy" || o == "-move" || o == "-backup" || o == "-archive" || o == "-link"))
                {
                    found = true;
                    f.Mode = o == "-copy" ? JobMode.Copy : o == "-move" ? JobMode.Move : o == "-backup" || o == "-archive" ? JobMode.Backup : JobMode.Link;
                    if (i + 1 < t.Count)
                    {
                        string d = t[i + 1];
                        if (d == "?" || d == "*" || d.Equals("-pick", StringComparison.OrdinalIgnoreCase)) { f.Pick = true; i++; }
                        else if (!d.StartsWith("-") && !d.StartsWith("@")) { f.Destination = d; i++; }
                    }
                    continue;
                }
                if (o == "-pick") { f.Pick = true; continue; }
                extra.Add(a.IndexOf(' ') >= 0 ? "\"" + a + "\"" : a);
            }
            if (!found || (!f.Pick && f.Destination.Length == 0)) return null;
            f.Extra = string.Join(" ", extra);
            return f;
        }

        static readonly char[] BadChars = { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };

        /// <summary>Why a name can't be a shortcut name, or null.</summary>
        public static string NameProblem(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Give the favorite a name - it's what Send To shows.";
            if (name.IndexOfAny(BadChars) >= 0 || name.Any(ch => ch < ' ')) return "A name can't contain any of these:  \\ / : * ? \" < > |";
            if (name.Trim() != name || name.EndsWith(".")) return "A name can't start or end with a space, or end with a dot.";
            return null;
        }
    }

    public static class Favorites
    {
        public const string PickerCopy = "RC Copy to\u2026", PickerMove = "RC Move to\u2026";

        public static string Folder { get { return Environment.GetFolderPath(Environment.SpecialFolder.SendTo); } }

        static bool IsRcExe(string target)
        {
            return !string.IsNullOrEmpty(target) && string.Equals(Path.GetFileName(target), "rc.exe", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>All rc shortcuts in the folder, sorted by name like the Send To menu.</summary>
        public static List<Favorite> Load(string folder)
        {
            var list = new List<Favorite>();
            try
            {
                if (!Directory.Exists(folder)) return list;
                foreach (var lnk in Directory.GetFiles(folder, "*.lnk"))
                {
                    string target, args;
                    if (!ShellLink.Read(lnk, out target, out args) || !IsRcExe(target)) continue;
                    var f = Favorite.FromArguments(Path.GetFileNameWithoutExtension(lnk), args);
                    if (f == null) continue;
                    f.File = lnk;
                    list.Add(f);
                }
            }
            catch { }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        public static int Count(string folder) { return Load(folder).Count; }

        public static string PathFor(string folder, string name) { return Path.Combine(folder, name + ".lnk"); }

        public static void Write(string folder, Favorite f, string exe)
        {
            Directory.CreateDirectory(folder);
            ShellLink.Write(PathFor(folder, f.Name), exe, f.Arguments(), Path.GetDirectoryName(exe), f.Describe() + " with rc");
            f.File = PathFor(folder, f.Name);
        }

        /// <summary>Checks the whole list before anything is written: names valid, not used twice, not taken by another program's shortcut.</summary>
        public static string Problem(string folder, List<Favorite> desired, List<Favorite> original)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ours = new HashSet<string>(original.Where(o => o.File != null).Select(o => o.File), StringComparer.OrdinalIgnoreCase);
            foreach (var f in desired)
            {
                string p = Favorite.NameProblem(f.Name);
                if (p != null) return f.Name + ": " + p;
                if (!seen.Add(f.Name)) return "Two favorites are called \"" + f.Name + "\". Send To needs a different name for each.";
                string lnk = PathFor(folder, f.Name);
                if (System.IO.File.Exists(lnk) && !ours.Contains(lnk)) return "Send To already has another shortcut called \"" + f.Name + "\". Pick another name.";
                if (!f.Pick && f.Destination.Trim().Trim('"').Length == 0) return f.Name + ": choose the folder it sends to.";
            }
            return null;
        }

        /// <summary>Makes the Send To folder hold exactly <paramref name="desired"/>: removed favorites are deleted, renamed ones
        /// move to their new name, and every one is (re)written to point at <paramref name="exe"/>.</summary>
        public static void Save(string folder, List<Favorite> desired, List<Favorite> original, string exe)
        {
            string problem = Problem(folder, desired, original);
            if (problem != null) throw new InvalidOperationException(problem);
            var keep = new HashSet<string>(desired.Select(f => PathFor(folder, f.Name)), StringComparer.OrdinalIgnoreCase);
            foreach (var o in original)
                if (o.File != null && !keep.Contains(o.File)) { try { System.IO.File.Delete(o.File); } catch { } }
            var before = original.Where(o => o.File != null).ToDictionary(o => o.File, StringComparer.OrdinalIgnoreCase);
            foreach (var f in desired)
            {
                // leave shortcuts that didn't change alone (a hand-made one keeps its own description and target)
                Favorite o;
                string lnk = PathFor(folder, f.Name);
                if (f.File != null && string.Equals(f.File, lnk, StringComparison.OrdinalIgnoreCase) && before.TryGetValue(lnk, out o) && o.Arguments() == f.Arguments() && System.IO.File.Exists(lnk)) continue;
                Write(folder, f, exe);
            }
        }

        /// <summary>Points every rc shortcut at <paramref name="exe"/> (after installing to another folder). Returns how many changed.</summary>
        public static int Repoint(string folder, string exe)
        {
            int n = 0;
            foreach (var f in Load(folder))
            {
                string target, args;
                if (ShellLink.Read(f.File, out target, out args) && !Installer.SameDir(target, exe))
                {
                    try { ShellLink.Write(f.File, exe, args, Path.GetDirectoryName(exe), f.Describe() + " with rc"); n++; } catch { }
                }
            }
            return n;
        }

        /// <summary>The "choose the folder each time" entries Setup can add, one per action.</summary>
        public static readonly JobMode[] PickerModes = { JobMode.Copy, JobMode.Move, JobMode.Backup, JobMode.Link };
        public static string PickerName(JobMode m)
        {
            switch (m)
            {
                case JobMode.Move: return PickerMove;
                case JobMode.Backup: return "RC Archive to\u2026";
                case JobMode.Link: return "RC Link in\u2026";
                default: return PickerCopy;
            }
        }

        const string OldArchivePicker = "RC Back up to\u2026";   // its name before "Back up" became "Archive"

        public static bool PickerInstalled(string folder, JobMode m)
        {
            string n = PickerName(m);
            return Load(folder).Any(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase) || (m == JobMode.Backup && f.Name == OldArchivePicker));
        }

        public static bool PickersInstalled(string folder)
        {
            var names = PickerModes.Select(PickerName).ToList();
            return Load(folder).Any(f => names.Contains(f.Name, StringComparer.OrdinalIgnoreCase));
        }

        public static void AddPicker(string folder, JobMode m, string exe)
        {
            if (m == JobMode.Backup) foreach (var f in Load(folder)) if (f.Name == OldArchivePicker) { try { System.IO.File.Delete(f.File); } catch { } }
            if (!PickerInstalled(folder, m)) Write(folder, new Favorite { Name = PickerName(m), Mode = m, Pick = true }, exe);
        }

        public static void RemovePicker(string folder, JobMode m)
        {
            string n = PickerName(m);
            foreach (var f in Load(folder))
                if (string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase) || (m == JobMode.Backup && f.Name == OldArchivePicker)) { try { System.IO.File.Delete(f.File); } catch { } }
        }

        /// <summary>RC Copy to… and RC Move to….</summary>
        public static void AddPickers(string folder, string exe) { AddPicker(folder, JobMode.Copy, exe); AddPicker(folder, JobMode.Move, exe); }

        public static void RemovePickers(string folder) { foreach (var m in PickerModes) RemovePicker(folder, m); }

        public static int RemoveAll(string folder)
        {
            int n = 0;
            foreach (var f in Load(folder)) { try { System.IO.File.Delete(f.File); n++; } catch { } }
            return n;
        }
    }
}
